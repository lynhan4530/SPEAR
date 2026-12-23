#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.CIC
{
    /// <summary>
    /// Persists and restores per-unit CIC processed contacts, active orient queues,
    /// recent contact memory, and the separate surface/subsurface orient lane across save/load.
    /// Uses deferred post-load resolution so unit load order never drops contacts.
    /// </summary>
    internal static class CicPersistenceManager
    {
        private const string KeyProcessed = "SPEAR_CIC_Processed";
        private const string KeyAutoOnly = "SPEAR_CIC_AutoOnly";
        private const string KeyOrientQueue = "SPEAR_CIC_OrientQueue";
        private const string KeyOwnHistory = "SPEAR_CIC_OwnHistory";
        private const string KeySurfaceOriented = "SPEAR_CIC_SurfaceOriented";
        private const string KeySurfaceQueue = "SPEAR_CIC_SurfaceQueue";
        private const string KeySurfaceHistory = "SPEAR_CIC_SurfaceHistory";

        private static readonly AccessTools.FieldRef<AI, Dictionary<int, float>> AiOrientCosts =
            AccessTools.FieldRefAccess<AI, Dictionary<int, float>>("_orientCosts");
        private static readonly AccessTools.FieldRef<AI, Dictionary<int, double>> AiOrientProgress =
            AccessTools.FieldRefAccess<AI, Dictionary<int, double>>("_orientProgress");
        private static readonly AccessTools.FieldRef<AI, HashSet<int>> AiOrientQueued =
            AccessTools.FieldRefAccess<AI, HashSet<int>>("_orientQueued");
        private static readonly AccessTools.FieldRef<AI, Dictionary<ObjectBase, double>> AiOwnOriented =
            AccessTools.FieldRefAccess<AI, Dictionary<ObjectBase, double>>("_ownOrientedContacts");

        private sealed class PendingRestore
        {
            public readonly List<int> Processed = new List<int>();
            public readonly List<int> AutoOnly = new List<int>();
            public readonly List<CicSavedOrientEntry> OrientQueue = new List<CicSavedOrientEntry>();
            public readonly List<CicSavedAgeEntry> OwnHistory = new List<CicSavedAgeEntry>();
            public readonly List<CicSavedAgeEntry> SurfaceOriented = new List<CicSavedAgeEntry>();
            public readonly List<CicSavedOrientEntry> SurfaceQueue = new List<CicSavedOrientEntry>();
            public readonly List<CicSavedAgeEntry> SurfaceHistory = new List<CicSavedAgeEntry>();

            public bool HasAny =>
                Processed.Count > 0 || AutoOnly.Count > 0 || OrientQueue.Count > 0 || OwnHistory.Count > 0
                || SurfaceOriented.Count > 0 || SurfaceQueue.Count > 0 || SurfaceHistory.Count > 0;
        }

        private static readonly Dictionary<int, PendingRestore> _pendingRestores = new Dictionary<int, PendingRestore>(64);
        private static readonly List<int> _idScratch = new List<int>(64);
        private static readonly List<CicSavedOrientEntry> _orientScratch = new List<CicSavedOrientEntry>(32);
        private static readonly List<CicSavedAgeEntry> _ageScratch = new List<CicSavedAgeEntry>(32);
        private static readonly List<CicSavedAgeEntry> _surfaceOrientedScratch = new List<CicSavedAgeEntry>(32);
        private static readonly List<CicSavedOrientEntry> _surfaceQueueScratch = new List<CicSavedOrientEntry>(16);
        private static readonly List<CicSavedAgeEntry> _surfaceHistoryScratch = new List<CicSavedAgeEntry>(32);

        internal static void Reset()
        {
            _pendingRestores.Clear();
        }

        internal static void Save(ObjectBase host, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (isCampaignStateSave || host == null || host.IsDestroyed || host._ai == null || ini == null || string.IsNullOrEmpty(sectionName))
                return;

            AI ai = host._ai;
            double now = GameTime.missionElapsedTime;

            // Processed contacts
            _idScratch.Clear();
            if (ai._processedObjects != null)
            {
                for (int i = 0; i < ai._processedObjects.Count; i++)
                {
                    ObjectBase obj = ai._processedObjects[i];
                    if (obj != null && !obj.IsDestroyed && !_idScratch.Contains(obj.UniqueID))
                        _idScratch.Add(obj.UniqueID);
                }
            }
            WriteIfNotEmpty(ini, sectionName, KeyProcessed, CicStateCodec.FormatIntList(_idScratch));

            // Automatic-only contacts
            _idScratch.Clear();
            if (ai._automaticOnlyTargets != null)
            {
                foreach (int uid in ai._automaticOnlyTargets)
                    _idScratch.Add(uid);
            }
            WriteIfNotEmpty(ini, sectionName, KeyAutoOnly, CicStateCodec.FormatIntList(_idScratch));

            // Air orient queue + saved progress
            _orientScratch.Clear();
            Dictionary<int, float> costs = AiOrientCosts(ai);
            Dictionary<int, double> progress = AiOrientProgress(ai);
            HashSet<int> queued = AiOrientQueued(ai);
            if (ai._objectsBeingProcessed != null)
            {
                for (int i = 0; i < ai._objectsBeingProcessed.Count; i++)
                {
                    var item = ai._objectsBeingProcessed[i];
                    if (item.obj == null || item.obj.IsDestroyed)
                        continue;

                    int uid = item.obj.UniqueID;
                    bool isQueued = queued != null && queued.Contains(uid);
                    float elapsed;
                    if (isQueued && progress != null && progress.TryGetValue(uid, out double savedProg))
                        elapsed = (float)Math.Max(0.0, savedProg);
                    else
                        elapsed = (float)Math.Max(0.0, now - item.startTime);

                    float cost = costs != null && costs.TryGetValue(uid, out float c) ? c : 0f;
                    _orientScratch.Add(new CicSavedOrientEntry(uid, elapsed, cost, isQueued));
                }
            }
            WriteIfNotEmpty(ini, sectionName, KeyOrientQueue, CicStateCodec.FormatOrientEntries(_orientScratch));

            // Own oriented contact memory
            _ageScratch.Clear();
            Dictionary<ObjectBase, double> ownOriented = AiOwnOriented(ai);
            if (ownOriented != null)
            {
                foreach (KeyValuePair<ObjectBase, double> kv in ownOriented)
                {
                    if (kv.Key == null || kv.Key.IsDestroyed)
                        continue;
                    float age = (float)Math.Max(0.0, now - kv.Value);
                    if (age <= CicStateCodec.MaxSavedAgeSeconds)
                        _ageScratch.Add(new CicSavedAgeEntry(kv.Key.UniqueID, age));
                }
            }
            WriteIfNotEmpty(ini, sectionName, KeyOwnHistory, CicStateCodec.FormatAgeEntries(_ageScratch));

            // Separate surface / subsurface / torpedo lane
            CicSurfaceOrientLane.ExportHostState(
                host, now, _surfaceOrientedScratch, _surfaceQueueScratch, _surfaceHistoryScratch);
            WriteIfNotEmpty(ini, sectionName, KeySurfaceOriented, CicStateCodec.FormatAgeEntries(_surfaceOrientedScratch));
            WriteIfNotEmpty(ini, sectionName, KeySurfaceQueue, CicStateCodec.FormatOrientEntries(_surfaceQueueScratch));
            WriteIfNotEmpty(ini, sectionName, KeySurfaceHistory, CicStateCodec.FormatAgeEntries(_surfaceHistoryScratch));
        }

        internal static void StageLoad(ObjectBase host, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (isCampaignStateSave || host == null || ini == null || string.IsNullOrEmpty(sectionName))
                return;

            var pending = new PendingRestore();
            if (ini.doesKeyExist(sectionName, KeyProcessed))
                CicStateCodec.ParseIntList(ini.readValue(sectionName, KeyProcessed, ""), pending.Processed);
            if (ini.doesKeyExist(sectionName, KeyAutoOnly))
                CicStateCodec.ParseIntList(ini.readValue(sectionName, KeyAutoOnly, ""), pending.AutoOnly);
            if (ini.doesKeyExist(sectionName, KeyOrientQueue))
                CicStateCodec.ParseOrientEntries(ini.readValue(sectionName, KeyOrientQueue, ""), pending.OrientQueue);
            if (ini.doesKeyExist(sectionName, KeyOwnHistory))
                CicStateCodec.ParseAgeEntries(ini.readValue(sectionName, KeyOwnHistory, ""), pending.OwnHistory);
            if (ini.doesKeyExist(sectionName, KeySurfaceOriented))
                CicStateCodec.ParseAgeEntries(ini.readValue(sectionName, KeySurfaceOriented, ""), pending.SurfaceOriented);
            if (ini.doesKeyExist(sectionName, KeySurfaceQueue))
                CicStateCodec.ParseOrientEntries(ini.readValue(sectionName, KeySurfaceQueue, ""), pending.SurfaceQueue);
            if (ini.doesKeyExist(sectionName, KeySurfaceHistory))
                CicStateCodec.ParseAgeEntries(ini.readValue(sectionName, KeySurfaceHistory, ""), pending.SurfaceHistory);

            if (pending.HasAny)
                _pendingRestores[host.GetInstanceID()] = pending;
        }

        internal static void TryApplyPending(ObjectBase host, AI ai)
        {
            if (_pendingRestores.Count == 0 || host == null || ai == null || SaveLoadManager._saveLoadInProgress)
                return;

            int instId = host.GetInstanceID();
            if (!_pendingRestores.TryGetValue(instId, out PendingRestore pending))
                return;

            _pendingRestores.Remove(instId);
            if (!Singleton<SceneCreator>.InstanceExists())
                return;

            SceneCreator creator = Singleton<SceneCreator>.Instance;
            double now = GameTime.missionElapsedTime;

            if (pending.Processed.Count > 0 && ai._processedObjects != null)
            {
                for (int i = 0; i < pending.Processed.Count; i++)
                {
                    ObjectBase target = creator.FindObjectById(pending.Processed[i]);
                    if (target != null && !target.IsDestroyed && !ai._processedObjects.Contains(target))
                        ai._processedObjects.Add(target);
                }
            }

            if (pending.AutoOnly.Count > 0 && ai._automaticOnlyTargets != null)
            {
                for (int i = 0; i < pending.AutoOnly.Count; i++)
                {
                    ObjectBase target = creator.FindObjectById(pending.AutoOnly[i]);
                    if (target != null && !target.IsDestroyed)
                        ai._automaticOnlyTargets.Add(target.UniqueID);
                }
            }

            if (pending.OrientQueue.Count > 0 && ai._objectsBeingProcessed != null)
            {
                Dictionary<int, float> costs = AiOrientCosts(ai);
                Dictionary<int, double> progress = AiOrientProgress(ai);
                HashSet<int> queued = AiOrientQueued(ai);

                for (int i = 0; i < pending.OrientQueue.Count; i++)
                {
                    CicSavedOrientEntry saved = pending.OrientQueue[i];
                    ObjectBase target = creator.FindObjectById(saved.TargetUid);
                    if (target == null || target.IsDestroyed)
                        continue;

                    if (!ContainsInQueue(ai._objectsBeingProcessed, target))
                    {
                        double startTime = saved.Queued ? now : now - saved.ElapsedSeconds;
                        ai._objectsBeingProcessed.Add((target, startTime));
                    }

                    if (costs != null && saved.CostSeconds > 0f)
                        costs[saved.TargetUid] = saved.CostSeconds;
                    if (saved.Queued)
                    {
                        if (progress != null) progress[saved.TargetUid] = saved.ElapsedSeconds;
                        if (queued != null) queued.Add(saved.TargetUid);
                    }
                }
            }

            if (pending.OwnHistory.Count > 0)
            {
                Dictionary<ObjectBase, double> ownOriented = AiOwnOriented(ai);
                if (ownOriented != null)
                {
                    for (int i = 0; i < pending.OwnHistory.Count; i++)
                    {
                        ObjectBase target = creator.FindObjectById(pending.OwnHistory[i].TargetUid);
                        if (target != null && !target.IsDestroyed)
                            ownOriented[target] = now - pending.OwnHistory[i].AgeSeconds;
                    }
                }
            }

            if (pending.SurfaceOriented.Count > 0 || pending.SurfaceQueue.Count > 0 || pending.SurfaceHistory.Count > 0)
            {
                CicSurfaceOrientLane.ImportHostState(
                    host,
                    now,
                    pending.SurfaceOriented,
                    pending.SurfaceQueue,
                    pending.SurfaceHistory,
                    creator.FindObjectById);
            }
        }

        private static bool ContainsInQueue(List<(ObjectBase obj, double startTime)> queue, ObjectBase target)
        {
            for (int i = 0; i < queue.Count; i++)
                if (queue[i].obj == target) return true;
            return false;
        }

        private static void WriteIfNotEmpty(IniHandler ini, string section, string key, string value)
        {
            if (!string.IsNullOrEmpty(value))
                ini.writeValue(section, key, value);
        }
    }
}
