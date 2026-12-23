#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.CIC
{
    /// <summary>
    /// Separate, zero-allocation orient lane for surface, subsurface, land, and torpedo contacts.
    /// Never consumes air-defense OrientSlots or HeldTrackCount capacity.
    /// </summary>
    internal static class CicSurfaceOrientLane
    {
        private const int ShipConcurrentSlots = 2;
        private const int AirConcurrentSlots = 1;
        private const double MemoryWindowSeconds = 300.0;

        private struct QueueEntry
        {
            public int TargetId;
            public ObjectBase Target;
            public double StartTime;
            public double SavedProgress;
            public float Cost;
            public bool Queued;
            public float SortKey;
        }

        private sealed class HostLane
        {
            public readonly Dictionary<int, double> Oriented = new Dictionary<int, double>(32);
            public readonly Dictionary<int, double> OwnHistory = new Dictionary<int, double>(32);
            public readonly List<QueueEntry> Queue = new List<QueueEntry>(16);
            public readonly HashSet<int> VisibleIds = new HashSet<int>(32);
            public readonly HashSet<int> QueueIds = new HashSet<int>(16);
            public readonly HashSet<int> OrderedIds = new HashSet<int>(8);
            public readonly List<int> RemoveScratch = new List<int>(16);

            public void Clear()
            {
                Oriented.Clear();
                OwnHistory.Clear();
                Queue.Clear();
                VisibleIds.Clear();
                QueueIds.Clear();
                OrderedIds.Clear();
                RemoveScratch.Clear();
            }
        }

        private static readonly Dictionary<int, HostLane> _lanes = new Dictionary<int, HostLane>(64);
        private static readonly Stack<HostLane> _pool = new Stack<HostLane>(32);
        private static readonly List<int> _deadHostScratch = new List<int>(16);
        private static double _lastTime = -1.0;

        internal static void Reset()
        {
            foreach (KeyValuePair<int, HostLane> kv in _lanes)
            {
                kv.Value.Clear();
                _pool.Push(kv.Value);
            }
            _lanes.Clear();
            _deadHostScratch.Clear();
            _lastTime = -1.0;
        }

        internal static bool IsPending(ObjectBase host, ObjectBase target)
        {
            if (host == null || target == null)
                return false;

            if (!_lanes.TryGetValue(host.GetInstanceID(), out HostLane lane))
                return false;

            return lane.QueueIds.Contains(target.GetInstanceID());
        }

        internal static void Update(ObjectBase host, AI ai)
        {
            if (host == null || host.IsDestroyed || ai == null)
                return;

            double now = GameTime.missionElapsedTime;
            if (now < _lastTime)
                Reset();
            _lastTime = now;

            if (!ReactionTime.OrientActive(host) || !ReactionTime.UsesOodaLoop(host))
            {
                ReleaseHost(host.GetInstanceID());
                return;
            }

            PlottingTable table = ReactionTime.UsesLocalPlotOnly(host)
                ? host.PlottingTable
                : host._taskforce?.PlottingTable;
            Dictionary<ObjectBase, Vehicle> vehicles = table?.LocalVehicles;
            if (vehicles == null)
                return;

            HostLane lane = GetOrCreateLane(host.GetInstanceID());
            lane.VisibleIds.Clear();
            CollectOrderedTargets(host, ai, lane.OrderedIds);

            float hostBase = ReactionTime.OrientBaseSeconds(host);
            int ownTier = CicDatalinkResolver.GetEffectiveDatalinkTier(host);

            foreach (KeyValuePair<ObjectBase, Vehicle> pair in vehicles)
            {
                ObjectBase obj = pair.Key;
                if (obj == null || obj.IsDestroyed || obj == host)
                    continue;

                if (obj._taskforce == host._taskforce || obj.isAirTarget())
                    continue;

                if (!obj.isUnit() && obj._type != ObjectBase.ObjectType.Torpedo)
                    continue;

                int id = obj.GetInstanceID();
                lane.VisibleIds.Add(id);

                if (lane.Oriented.ContainsKey(id) || lane.QueueIds.Contains(id))
                    continue;

                float cost = ComputeCost(host, obj, hostBase, ownTier, lane, now);
                if (cost <= 0f)
                {
                    MarkOriented(host, obj, id, now, lane);
                    continue;
                }

                lane.Queue.Add(new QueueEntry
                {
                    TargetId = id,
                    Target = obj,
                    StartTime = now,
                    SavedProgress = 0.0,
                    Cost = cost,
                    Queued = false,
                    SortKey = 0f
                });
                lane.QueueIds.Add(id);
            }

            PruneStale(lane, now);
            if (lane.Queue.Count == 0)
                return;

            int slots = host.IsAirUnit ? AirConcurrentSlots : ShipConcurrentSlots;
            UpdateSortKeysAndOrder(host, lane);

            int activeLimit = lane.Queue.Count < slots ? lane.Queue.Count : slots;
            for (int i = activeLimit; i < lane.Queue.Count; i++)
            {
                QueueEntry entry = lane.Queue[i];
                if (!entry.Queued)
                {
                    double elapsed = now - entry.StartTime;
                    if (elapsed > 0.0)
                        entry.SavedProgress = elapsed;
                    entry.Queued = true;
                }
                entry.StartTime = now;
                lane.Queue[i] = entry;
            }

            for (int i = 0; i < activeLimit; i++)
            {
                QueueEntry entry = lane.Queue[i];
                if (entry.Queued)
                {
                    entry.Queued = false;
                    entry.Cost = ComputeCost(host, entry.Target, hostBase, ownTier, lane, now);
                    entry.StartTime = now - entry.SavedProgress;
                    lane.Queue[i] = entry;
                }
            }

            for (int i = lane.Queue.Count - 1; i >= 0; i--)
            {
                QueueEntry entry = lane.Queue[i];
                if (i >= activeLimit)
                    continue;

                if (entry.Target == null || entry.Target.IsDestroyed || !lane.VisibleIds.Contains(entry.TargetId))
                {
                    lane.QueueIds.Remove(entry.TargetId);
                    lane.Queue.RemoveAt(i);
                    continue;
                }

                if (now - entry.StartTime >= entry.Cost)
                {
                    lane.QueueIds.Remove(entry.TargetId);
                    lane.Queue.RemoveAt(i);
                    MarkOriented(host, entry.Target, entry.TargetId, now, lane);
                }
            }
        }

        internal readonly struct SurfaceBoardEntry
        {
            public readonly ObjectBase Target;
            public readonly double EndTime;
            public readonly float Cost;
            public readonly bool Queued;
            public readonly float SortKey;

            public SurfaceBoardEntry(ObjectBase target, double endTime, float cost, bool queued, float sortKey)
            {
                Target = target;
                EndTime = endTime;
                Cost = cost;
                Queued = queued;
                SortKey = sortKey;
            }
        }

        internal static bool TryGetCounts(ObjectBase host, out int activeCount, out int queuedCount)
        {
            activeCount = 0;
            queuedCount = 0;
            if (host == null || !_lanes.TryGetValue(host.GetInstanceID(), out HostLane lane))
                return false;

            for (int i = 0; i < lane.Queue.Count; i++)
            {
                if (lane.Queue[i].Queued) queuedCount++;
                else activeCount++;
            }
            return activeCount > 0 || queuedCount > 0;
        }

        internal static void CopyBoardEntries(
            ObjectBase host,
            List<SurfaceBoardEntry> activeOut,
            List<SurfaceBoardEntry> queuedOut)
        {
            activeOut.Clear();
            queuedOut.Clear();
            if (host == null || !_lanes.TryGetValue(host.GetInstanceID(), out HostLane lane))
                return;

            for (int i = 0; i < lane.Queue.Count; i++)
            {
                QueueEntry entry = lane.Queue[i];
                if (entry.Target == null || entry.Target.IsDestroyed)
                    continue;

                var boardEntry = new SurfaceBoardEntry(
                    entry.Target,
                    entry.Queued ? -1.0 : entry.StartTime + entry.Cost,
                    entry.Cost,
                    entry.Queued,
                    entry.SortKey);

                if (entry.Queued) queuedOut.Add(boardEntry);
                else activeOut.Add(boardEntry);
            }
        }

        internal static void ExportHostState(
            ObjectBase host,
            double now,
            List<CicSavedAgeEntry> orientedOut,
            List<CicSavedOrientEntry> queueOut,
            List<CicSavedAgeEntry> historyOut)
        {
            orientedOut.Clear();
            queueOut.Clear();
            historyOut.Clear();
            if (host == null || !_lanes.TryGetValue(host.GetInstanceID(), out HostLane lane))
                return;

            // Map known instance IDs to UniqueIDs using active Queue + host/taskforce plotting tables.
            Dictionary<int, int> instanceToUid = new Dictionary<int, int>(32);
            CollectInstanceToUid(host, instanceToUid);
            for (int i = 0; i < lane.Queue.Count; i++)
            {
                QueueEntry entry = lane.Queue[i];
                if (entry.Target != null && !entry.Target.IsDestroyed)
                {
                    instanceToUid[entry.TargetId] = entry.Target.UniqueID;
                    float elapsed = entry.Queued
                        ? (float)Math.Max(0.0, entry.SavedProgress)
                        : (float)Math.Max(0.0, now - entry.StartTime);
                    queueOut.Add(new CicSavedOrientEntry(entry.Target.UniqueID, elapsed, entry.Cost, entry.Queued));
                }
            }

            foreach (KeyValuePair<int, double> kv in lane.Oriented)
            {
                if (instanceToUid.TryGetValue(kv.Key, out int uid))
                {
                    float age = (float)Math.Max(0.0, now - kv.Value);
                    if (age <= CicStateCodec.MaxSavedAgeSeconds)
                        orientedOut.Add(new CicSavedAgeEntry(uid, age));
                }
            }

            foreach (KeyValuePair<int, double> kv in lane.OwnHistory)
            {
                if (instanceToUid.TryGetValue(kv.Key, out int uid))
                {
                    float age = (float)Math.Max(0.0, now - kv.Value);
                    if (age <= CicStateCodec.MaxSavedAgeSeconds)
                        historyOut.Add(new CicSavedAgeEntry(uid, age));
                }
            }
        }

        internal static void ImportHostState(
            ObjectBase host,
            double now,
            List<CicSavedAgeEntry> orientedIn,
            List<CicSavedOrientEntry> queueIn,
            List<CicSavedAgeEntry> historyIn,
            Func<int, ObjectBase> findByUid)
        {
            if (host == null || findByUid == null)
                return;

            HostLane lane = GetOrCreateLane(host.GetInstanceID());
            lane.Clear();

            for (int i = 0; i < orientedIn.Count; i++)
            {
                ObjectBase target = findByUid(orientedIn[i].TargetUid);
                if (target != null && !target.IsDestroyed)
                    lane.Oriented[target.GetInstanceID()] = now - orientedIn[i].AgeSeconds;
            }

            for (int i = 0; i < historyIn.Count; i++)
            {
                ObjectBase target = findByUid(historyIn[i].TargetUid);
                if (target != null && !target.IsDestroyed)
                    lane.OwnHistory[target.GetInstanceID()] = now - historyIn[i].AgeSeconds;
            }

            for (int i = 0; i < queueIn.Count; i++)
            {
                CicSavedOrientEntry saved = queueIn[i];
                ObjectBase target = findByUid(saved.TargetUid);
                if (target == null || target.IsDestroyed || target == host || target._taskforce == host._taskforce || target.isAirTarget())
                    continue;

                int instId = target.GetInstanceID();
                if (lane.Oriented.ContainsKey(instId) || lane.QueueIds.Contains(instId))
                    continue;

                lane.Queue.Add(new QueueEntry
                {
                    TargetId = instId,
                    Target = target,
                    StartTime = saved.Queued ? now : now - saved.ElapsedSeconds,
                    SavedProgress = saved.Queued ? saved.ElapsedSeconds : 0.0,
                    Cost = saved.CostSeconds,
                    Queued = saved.Queued,
                    SortKey = 0f
                });
                lane.QueueIds.Add(instId);
            }
        }

        private static void CollectInstanceToUid(ObjectBase host, Dictionary<int, int> map)
        {
            AddTable(host.PlottingTable, map);
            if (host._taskforce != null)
                AddTable(host._taskforce.PlottingTable, map);
        }

        private static void AddTable(PlottingTable table, Dictionary<int, int> map)
        {
            if (table?.LocalVehicles == null)
                return;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase obj = kv.Key;
                if (obj != null && !obj.IsDestroyed)
                    map[obj.GetInstanceID()] = obj.UniqueID;
            }
        }

        internal static void PruneDeadHosts()
        {
            if (_lanes.Count == 0)
                return;

            _deadHostScratch.Clear();
            foreach (KeyValuePair<int, HostLane> kv in _lanes)
            {
                if (kv.Value.Oriented.Count == 0 && kv.Value.Queue.Count == 0 && kv.Value.OwnHistory.Count == 0)
                    _deadHostScratch.Add(kv.Key);
            }

            for (int i = 0; i < _deadHostScratch.Count; i++)
                ReleaseHost(_deadHostScratch[i]);
        }

        private static HostLane GetOrCreateLane(int hostId)
        {
            if (!_lanes.TryGetValue(hostId, out HostLane lane))
            {
                lane = _pool.Count > 0 ? _pool.Pop() : new HostLane();
                lane.Clear();
                _lanes[hostId] = lane;
            }
            return lane;
        }

        private static void ReleaseHost(int hostId)
        {
            if (_lanes.TryGetValue(hostId, out HostLane lane))
            {
                lane.Clear();
                _pool.Push(lane);
                _lanes.Remove(hostId);
            }
        }

        private static float ComputeCost(
            ObjectBase host,
            ObjectBase target,
            float hostBase,
            int ownTier,
            HostLane lane,
            double now)
        {
            bool isTorpedo = target._type == ObjectBase.ObjectType.Torpedo;
            bool ownRecent = lane.OwnHistory.TryGetValue(target.GetInstanceID(), out double prevTime)
                && (now - prevTime) < MemoryWindowSeconds;

            bool hasShared = false;
            int sourceTier = 0;
            if (host._taskforce != null && host._taskforce.TryGetOrientedContact(target, out sourceTier, out ObjectBase orienter))
            {
                hasShared = true;
                if (orienter == host)
                    ownRecent = true;
            }

            float baseSec = CicThreatMath.ComputeSurfaceOrientBaseSeconds(
                hostBase,
                isTorpedo,
                ownRecent,
                hasShared,
                sourceTier,
                ownTier);

            return ReactionTime.OrientDelay(baseSec, host);
        }

        private static void MarkOriented(ObjectBase host, ObjectBase target, int targetId, double now, HostLane lane)
        {
            lane.Oriented[targetId] = now;
            lane.OwnHistory[targetId] = now;
            if (target != null && !target.IsDestroyed)
                host._taskforce?.NotifyContactOriented(target, host);
        }

        private static void CollectOrderedTargets(ObjectBase host, AI ai, HashSet<int> orderedIds)
        {
            orderedIds.Clear();
            List<EngageTask> tasks = host._currentEngageTasks;
            if (tasks != null)
            {
                for (int i = 0; i < tasks.Count; i++)
                {
                    EngageTask task = tasks[i];
                    if (task?._targetObject != null && !host.IsAutomaticEngagement(task))
                        orderedIds.Add(task._targetObject.GetInstanceID());
                }
            }

            if (ai._objectToDestroy != null)
                orderedIds.Add(ai._objectToDestroy.GetInstanceID());

            List<ObjectBase> list = ai._objectsToDestroyList;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    ObjectBase target = list[i];
                    if (target != null)
                        orderedIds.Add(target.GetInstanceID());
                }
            }
        }

        private static void UpdateSortKeysAndOrder(ObjectBase host, HostLane lane)
        {
            UnityEngine.Vector3 hostPos = host.transform.position;
            for (int i = 0; i < lane.Queue.Count; i++)
            {
                QueueEntry entry = lane.Queue[i];
                float key = float.MaxValue;
                if (entry.Target != null && !entry.Target.IsDestroyed && entry.Target.transform != null)
                {
                    UnityEngine.Vector3 delta = entry.Target.transform.position - hostPos;
                    float dist = delta.magnitude;
                    if (entry.Target._type == ObjectBase.ObjectType.Torpedo)
                        key = dist;
                    else if (lane.OrderedIds.Contains(entry.TargetId))
                        key = CicThreatMath.OrderedTargetBandBase + dist;
                    else
                        key = CicThreatMath.RoutineBandBase + dist;
                }
                entry.SortKey = key;
                lane.Queue[i] = entry;
            }

            // Insertion sort: zero allocations, optimal for tiny per-ship queues.
            for (int i = 1; i < lane.Queue.Count; i++)
            {
                QueueEntry current = lane.Queue[i];
                int j = i - 1;
                while (j >= 0 && (lane.Queue[j].SortKey > current.SortKey
                    || (lane.Queue[j].SortKey == current.SortKey && lane.Queue[j].TargetId > current.TargetId)))
                {
                    lane.Queue[j + 1] = lane.Queue[j];
                    j--;
                }
                lane.Queue[j + 1] = current;
            }
        }

        private static void PruneStale(HostLane lane, double now)
        {
            lane.RemoveScratch.Clear();
            foreach (KeyValuePair<int, double> kv in lane.Oriented)
            {
                if (!lane.VisibleIds.Contains(kv.Key))
                    lane.RemoveScratch.Add(kv.Key);
            }
            for (int i = 0; i < lane.RemoveScratch.Count; i++)
                lane.Oriented.Remove(lane.RemoveScratch[i]);

            for (int i = lane.Queue.Count - 1; i >= 0; i--)
            {
                QueueEntry entry = lane.Queue[i];
                if (entry.Target == null || entry.Target.IsDestroyed || !lane.VisibleIds.Contains(entry.TargetId))
                {
                    lane.QueueIds.Remove(entry.TargetId);
                    lane.Queue.RemoveAt(i);
                }
            }

            if (lane.OwnHistory.Count > 64)
            {
                lane.RemoveScratch.Clear();
                foreach (KeyValuePair<int, double> kv in lane.OwnHistory)
                {
                    if (now - kv.Value > MemoryWindowSeconds)
                        lane.RemoveScratch.Add(kv.Key);
                }
                for (int i = 0; i < lane.RemoveScratch.Count; i++)
                    lane.OwnHistory.Remove(lane.RemoveScratch[i]);
            }
        }
    }
}
