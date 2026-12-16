#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Seeker.State
{
    internal sealed class ChaffCloudEntry
    {
        internal int CloudUid;
        internal ChaffCloud Cloud;
        internal string AmmoId = string.Empty;
        internal ChaffCloudPhysicsState State;
        internal float LastEffectiveRcsSqm;

        internal void Reset()
        {
            CloudUid = 0;
            Cloud = null;
            AmmoId = string.Empty;
            State = default;
            LastEffectiveRcsSqm = 0f;
        }
    }

    /// <summary>
    /// Zero-GC registry and world-space physics stepper for active chaff and RF decoy clouds.
    /// Keeps a flat list for allocation-free iteration inside RF seeker evaluation loops.
    /// </summary>
    internal static class ChaffCloudManager
    {
        private static readonly Dictionary<int, ChaffCloudEntry> _byUid =
            new Dictionary<int, ChaffCloudEntry>(64);

        private static readonly List<ChaffCloudEntry> _activeList =
            new List<ChaffCloudEntry>(64);

        private static readonly Stack<ChaffCloudEntry> _pool =
            new Stack<ChaffCloudEntry>(64);

        internal static int ActiveCloudCount => _activeList.Count;
        internal static IReadOnlyList<ChaffCloudEntry> ActiveClouds => _activeList;

        internal static void ClearAll()
        {
            for (int i = 0; i < _activeList.Count; i++)
            {
                ChaffCloudEntry entry = _activeList[i];
                entry.Reset();
                if (_pool.Count < 128)
                    _pool.Push(entry);
            }
            _activeList.Clear();
            _byUid.Clear();
        }

        internal static void RegisterLaunch(ChaffCloud cloud)
        {
            if (cloud == null || cloud._ap == null)
                return;

            int uid = cloud.UniqueID;
            if (_byUid.ContainsKey(uid))
                Remove(uid);

            ObjectBase launcher = cloud._launchPlatform;
            bool isAirborne = launcher != null &&
                (launcher._type == ObjectBase.ObjectType.Aircraft || launcher._type == ObjectBase.ObjectType.Helicopter);

            string ammoId = cloud._ap._ammunitionFileName ?? string.Empty;
            SeekerStateManager.GetCountermeasureIniFlags(ammoId, out bool isAirDecoyFlag, out bool matchLauncherFlag);

            float rawMaxRcs = cloud._sensorData != null ? cloud._sensorData._maxRCS : 1f;
            RfCountermeasureProfile profile = SeekerStateManager.Countermeasures.Resolve(
                ammoId,
                isAirborne,
                isAirDecoyFlag,
                matchLauncherFlag,
                cloud._ap._defensiveEffectTime,
                rawMaxRcs);

            float launcherRefRcs = isAirborne ? 15f : 8000f;
            if (launcher != null && launcher._sensorData != null && launcher._sensorData._maxRCS > 0.01f)
            {
                launcherRefRcs = launcher._sensorData._maxRCS;
            }

            // Deterministic port/starboard off-beam direction so ship salvos bloom cleanly away from the hull.
            Vector3 rightDir = launcher != null ? launcher.transform.right : cloud.transform.right;
            float sideSign = (uid & 1) == 0 ? 1f : -1f;
            Vec3 offBeamDir = new Vec3(rightDir.x * sideSign, 0f, rightDir.z * sideSign);

            Vector3 spawnPos = cloud.transform.position;
            Vector3 launcherVel = launcher != null ? launcher.UnityVelocityVector : Vector3.zero;
            double now = GameTime.missionElapsedTime;
            float lifeSec = cloud._ap._defensiveEffectTime > 0.5f ? cloud._ap._defensiveEffectTime : 60f;

            ChaffCloudEntry entry = _pool.Count > 0 ? _pool.Pop() : new ChaffCloudEntry();
            entry.Reset();
            entry.CloudUid = uid;
            entry.Cloud = cloud;
            entry.AmmoId = ammoId;
            entry.State.Initialize(
                now,
                SeekerStateManager.ToVec3(spawnPos),
                SeekerStateManager.ToVec3(launcherVel),
                in offBeamDir,
                launcherRefRcs,
                lifeSec,
                launcher != null ? launcher.UniqueID : 0,
                isAirborne,
                in profile);
            entry.LastEffectiveRcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, 0f);

            _byUid[uid] = entry;
            _activeList.Add(entry);
        }

        internal static void StepCloud(ChaffCloud cloud)
        {
            if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                return;

            if (!_byUid.TryGetValue(cloud.UniqueID, out ChaffCloudEntry entry))
            {
                RegisterLaunch(cloud);
                if (!_byUid.TryGetValue(cloud.UniqueID, out entry))
                    return;
            }

            double now = GameTime.missionElapsedTime;
            double dtDouble = now - entry.State.LastUpdateTime;
            if (dtDouble <= 0.0005)
                return;

            entry.State.LastUpdateTime = now;
            float dt = (float)dtDouble;
            float ageSec = (float)Math.Max(0.0, now - entry.State.LaunchTime);

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            Vec3 windVelU = env.GetWindVelocityUnityPerSec();

            if (entry.State.Profile.HasRfReturn)
            {
                ChaffPhysicsMath.StepCloudKinematics(ref entry.State, dt, in windVelU, seaSurfaceY: 0f);
                Vector3 pos = SeekerStateManager.ToVector3(in entry.State.PositionU);
                cloud.transform.position = pos;
                cloud.setGeoPosition(Utils.worldPositionFromUnityToLongLat(pos, Globals._currentCenterTile));
                entry.LastEffectiveRcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, ageSec);
            }
            else
            {
                entry.State.PositionU = SeekerStateManager.ToVec3(cloud.transform.position);
                entry.LastEffectiveRcsSqm = 0f;
            }
        }

        internal static bool TryGetEntry(int cloudUid, out ChaffCloudEntry entry)
        {
            return _byUid.TryGetValue(cloudUid, out entry);
        }

        internal static void ApplyRelocation(int cloudUid, Vector3 deltaPos)
        {
            if (_byUid.TryGetValue(cloudUid, out ChaffCloudEntry entry))
            {
                Vec3 delta = SeekerStateManager.ToVec3(deltaPos);
                entry.State.ApplyRelocation(in delta);
            }
        }

        internal static void Remove(int cloudUid)
        {
            if (!_byUid.TryGetValue(cloudUid, out ChaffCloudEntry entry))
                return;

            _byUid.Remove(cloudUid);
            for (int i = _activeList.Count - 1; i >= 0; i--)
            {
                if (_activeList[i].CloudUid == cloudUid)
                {
                    int last = _activeList.Count - 1;
                    _activeList[i] = _activeList[last];
                    _activeList.RemoveAt(last);
                    break;
                }
            }

            entry.Reset();
            if (_pool.Count < 128)
                _pool.Push(entry);
        }

        internal static void PruneDead()
        {
            for (int i = _activeList.Count - 1; i >= 0; i--)
            {
                ChaffCloudEntry entry = _activeList[i];
                if (entry.Cloud == null || entry.Cloud.IsDestroyed || !entry.Cloud.isLaunched())
                {
                    int uid = entry.CloudUid;
                    _byUid.Remove(uid);
                    int last = _activeList.Count - 1;
                    _activeList[i] = _activeList[last];
                    _activeList.RemoveAt(last);
                    entry.Reset();
                    if (_pool.Count < 128)
                        _pool.Push(entry);
                }
            }
        }
    }

    [HarmonyPatch(typeof(ChaffCloud), nameof(ChaffCloud.launchChaffEffect))]
    internal static class ChaffCloudLaunchPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ChaffCloud __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;
            ChaffCloudManager.RegisterLaunch(__instance);
        }
    }

    [HarmonyPatch(typeof(ChaffCloud), nameof(ChaffCloud.OnUpdateEveryFrame))]
    internal static class ChaffCloudUpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ChaffCloud __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;
            ChaffCloudManager.StepCloud(__instance);
        }
    }

    [HarmonyPatch(typeof(ChaffCloud), nameof(ChaffCloud.destroyObject))]
    internal static class ChaffCloudDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ChaffCloud __instance)
        {
            if (__instance != null)
                ChaffCloudManager.Remove(__instance.UniqueID);
        }
    }

    [HarmonyPatch(typeof(WeaponBase), nameof(WeaponBase.onRelocate))]
    internal static class ChaffCloudRelocatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(WeaponBase __instance, Vector3 deltaPos)
        {
            if (__instance is ChaffCloud chaff)
                ChaffCloudManager.ApplyRelocation(chaff.UniqueID, deltaPos);
        }
    }
}
