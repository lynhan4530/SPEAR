#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Radar;
using SPEAR.Seeker;
using SPEAR.Seeker.State;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SPEAR.Game.Chaff
{
    internal sealed class SharedChaffEntry
    {
        internal int CloudUid;
        internal ChaffCloud Cloud;
        internal string AmmoId = string.Empty;
        internal ChaffCloudPhysicsState State;
        internal float LastEffectiveRcsSqm;
        internal bool VanillaBurstAnchored;
        internal bool IsPassiveEligible;
        internal int PassiveSnapshotIndex = -1;

        internal void Reset()
        {
            CloudUid = 0;
            Cloud = null;
            AmmoId = string.Empty;
            State = default;
            LastEffectiveRcsSqm = 0f;
            VanillaBurstAnchored = false;
            IsPassiveEligible = false;
            PassiveSnapshotIndex = -1;
        }
    }

    /// <summary>
    /// Shared zero-GC passive chaff and countermeasure cloud registry owned by SPEAR.Game.
    /// Active whenever Radar or Seeker is active so both pillars share one canonical cloud state
    /// and Harmony lifecycle hook set without double-patching or double-stepping.
    /// </summary>
    internal static class ChaffCloudRegistry
    {
        internal const string OwnerId = "com.spear.seapower.chaff";

        internal static readonly RfCountermeasureCatalog Countermeasures = new RfCountermeasureCatalog();

        private readonly struct CountermeasureIniFlags
        {
            internal readonly bool IsAirDecoy;
            internal readonly bool MatchLauncherRcs;

            internal CountermeasureIniFlags(bool isAirDecoy, bool matchLauncherRcs)
            {
                IsAirDecoy = isAirDecoy;
                MatchLauncherRcs = matchLauncherRcs;
            }
        }

        private static readonly Dictionary<string, CountermeasureIniFlags> _cmIniFlagsByAmmoName =
            new Dictionary<string, CountermeasureIniFlags>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<int, SharedChaffEntry> _byUid =
            new Dictionary<int, SharedChaffEntry>(64);

        private static readonly List<SharedChaffEntry> _activeList =
            new List<SharedChaffEntry>(64);

        private static readonly Stack<SharedChaffEntry> _pool =
            new Stack<SharedChaffEntry>(64);

        private static PassiveChaffCloudSnapshot[] _passiveSnapshots = new PassiveChaffCloudSnapshot[128];
        private static int[] _passiveSnapshotOwnerUids = new int[128];
        private static int _passiveSnapshotCount;

        private static readonly AccessTools.FieldRef<ChaffCloud, int> RefLaunchNumber =
            AccessTools.FieldRefAccess<ChaffCloud, int>("_launchNumber");

        private static readonly AccessTools.FieldRef<ChaffCloud, int> RefNumberOfEffects =
            AccessTools.FieldRefAccess<ChaffCloud, int>("_numberOfEffects");

        private static readonly List<string> _patchErrors = new List<string>();
        private static Harmony _harmony;
        private static bool _sceneHooked;
        private static double _cachedWindTime = double.NegativeInfinity;
        private static Vec3 _cachedWindVelU;
        private static double _lastPruneTime = double.NegativeInfinity;

        internal static bool IsActive => RadarPlugin.IsActive || SeekerPlugin.IsActive;
        internal static int ActiveCloudCount => _activeList.Count;
        internal static PassiveChaffCloudSnapshot[] PassiveSnapshots => _passiveSnapshots;
        internal static int PassiveSnapshotCount => _passiveSnapshotCount;

        internal static bool EnableChaffClutter =>
            _enableChaffClutterEntry?.Value ?? RadarConfig.EnableChaffClutter;

        private static ConfigEntry<bool> _enableChaffClutterEntry;

        internal static void PreloadCatalog(ManualLogSource logger)
        {
            if (Countermeasures.BuiltInCount == 0)
                LoadEmbeddedCatalog(logger);
        }

        internal static void BindSharedConfig(ConfigEntry<bool> enableChaffClutterEntry)
        {
            _enableChaffClutterEntry = enableChaffClutterEntry;
        }

        internal static void Initialize(ManualLogSource logger)
        {
            if (_harmony != null)
                return;

            PreloadCatalog(logger);
            _harmony = PillarHooks.Install("Chaff", OwnerId, typeof(ChaffCloudRegistry), logger, _patchErrors);
            if (_harmony == null)
                return;

            if (!_sceneHooked)
            {
                SceneManager.sceneUnloaded += OnSceneUnloaded;
                _sceneHooked = true;
            }
            PillarHooks.ReportActive("Chaff", _harmony, logger);
        }

        internal static void Shutdown()
        {
            if (_sceneHooked)
            {
                SceneManager.sceneUnloaded -= OnSceneUnloaded;
                _sceneHooked = false;
            }

            ClearAll();
            _cmIniFlagsByAmmoName.Clear();
            Countermeasures.Clear();
            _cachedWindTime = double.NegativeInfinity;
            _cachedWindVelU = default;
            _lastPruneTime = double.NegativeInfinity;
            _enableChaffClutterEntry = null;

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            ClearAll();
        }

        private static void LoadEmbeddedCatalog(ManualLogSource logger)
        {
            try
            {
                using Stream stream = typeof(ChaffCloudRegistry).Assembly
                    .GetManifestResourceStream("SPEAR.Seeker.Data.07_Countermeasures.csv");
                if (stream == null)
                    return;
                using var reader = new StreamReader(stream);
                int count = Countermeasures.LoadCsv(reader);
                if (count > 0)
                    logger?.LogInfo($"[Chaff] Loaded {count} shared countermeasure catalog entries.");
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Chaff] Failed to load shared countermeasure catalog: {ex.Message}");
            }
        }

        internal static void RecordCountermeasureIniFlags(string id, bool isAirDecoy, bool matchLauncherRcs)
        {
            if (string.IsNullOrEmpty(id))
                return;
            if (!isAirDecoy && !matchLauncherRcs)
                _cmIniFlagsByAmmoName.Remove(id);
            else
                _cmIniFlagsByAmmoName[id] = new CountermeasureIniFlags(isAirDecoy, matchLauncherRcs);
        }

        internal static void GetCountermeasureIniFlags(string id, out bool isAirDecoy, out bool matchLauncherRcs)
        {
            if (!string.IsNullOrEmpty(id) && _cmIniFlagsByAmmoName.TryGetValue(id, out var flags))
            {
                isAirDecoy = flags.IsAirDecoy;
                matchLauncherRcs = flags.MatchLauncherRcs;
                return;
            }
            isAirDecoy = false;
            matchLauncherRcs = false;
        }

        internal static void ClearAll()
        {
            for (int i = 0; i < _activeList.Count; i++)
            {
                SharedChaffEntry entry = _activeList[i];
                entry.Reset();
                if (_pool.Count < 128)
                    _pool.Push(entry);
            }
            _activeList.Clear();
            _byUid.Clear();
            _passiveSnapshotCount = 0;
            _cachedWindTime = double.NegativeInfinity;
            _cachedWindVelU = default;
            _lastPruneTime = double.NegativeInfinity;

            if (SeekerPlugin.IsActive)
                ChaffCloudManager.ClearEntriesOnly();
        }

        internal static void ClearIniFlags()
        {
            _cmIniFlagsByAmmoName.Clear();
        }

        internal static void EnsurePruned()
        {
            if (_activeList.Count == 0)
                return;
            double now = GameTime.missionElapsedTime;
            if (!double.IsNegativeInfinity(_lastPruneTime) && now >= _lastPruneTime && (now - _lastPruneTime) < 1.0)
                return;
            _lastPruneTime = now;
            PruneDead();
        }

        internal static void RegisterLaunch(ChaffCloud cloud)
        {
            if (cloud == null || cloud.IsDestroyed || cloud._ap == null)
                return;

            int uid = cloud.UniqueID;
            if (_byUid.ContainsKey(uid))
                Remove(uid);

            ObjectBase launcher = cloud._launchPlatform;
            bool isAirborne = launcher != null &&
                (launcher._type == ObjectBase.ObjectType.Aircraft || launcher._type == ObjectBase.ObjectType.Helicopter);

            string ammoId = cloud._ap._ammunitionFileName ?? string.Empty;
            GetCountermeasureIniFlags(ammoId, out bool isAirDecoyFlag, out bool matchLauncherFlag);

            float rawMaxRcs = cloud._sensorData != null ? cloud._sensorData._maxRCS : 1f;
            RfCountermeasureProfile profile = Countermeasures.Resolve(
                ammoId,
                isAirborne,
                isAirDecoyFlag,
                matchLauncherFlag,
                cloud._ap._defensiveEffectTime,
                rawMaxRcs);

            float launcherRefRcs = isAirborne ? 15f : 2500f;
            if (launcher != null && launcher._sensorData != null && float.IsFinite(launcher._sensorData._maxRCS) && launcher._sensorData._maxRCS > 0.01f)
            {
                float rawLauncherRcs = launcher._sensorData._maxRCS;
                launcherRefRcs = isAirborne
                    ? rawLauncherRcs
                    : ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(rawLauncherRcs, rawLauncherRcs);
            }

            // Deterministic port/starboard off-beam direction so ship salvos bloom cleanly away from the hull.
            Vector3 rightDir = launcher != null ? launcher.transform.right : cloud.transform.right;
            float sideSign = (uid & 1) == 0 ? 1f : -1f;
            Vec3 offBeamDir = SanitizeVec3(rightDir.x * sideSign, 0f, rightDir.z * sideSign);

            Vector3 spawnPos = launcher != null
                ? launcher.transform.position
                : cloud.transform.position;
            if (!IsFinitePos(spawnPos) || spawnPos.y < -100f)
                spawnPos = launcher != null && IsFinitePos(launcher.transform.position) ? launcher.transform.position : Vector3.zero;

            Vector3 launcherVel = launcher != null ? launcher.UnityVelocityVector : Vector3.zero;
            double now = GameTime.missionElapsedTime;
            float defTime = cloud._ap._defensiveEffectTime;
            float lifeSec = float.IsFinite(defTime) && defTime > 0.5f ? defTime : 60f;
            Vec3 spawnPosU = SanitizeVec3(spawnPos.x, Math.Max(0f, spawnPos.y), spawnPos.z);
            Vec3 launcherVelU = SanitizeVec3(launcherVel.x, launcherVel.y, launcherVel.z);

            SharedChaffEntry entry = _pool.Count > 0 ? _pool.Pop() : new SharedChaffEntry();
            entry.Reset();
            entry.CloudUid = uid;
            entry.Cloud = cloud;
            entry.AmmoId = ammoId;
            entry.VanillaBurstAnchored = profile.IsActiveRepeater || !profile.HasRfReturn;
            entry.IsPassiveEligible = RadarChaffMath.IsPassiveChaffKind(profile.Kind) && profile.HasRfReturn;
            entry.State.Initialize(
                now,
                in spawnPosU,
                in launcherVelU,
                in offBeamDir,
                launcherRefRcs,
                lifeSec,
                launcher != null ? launcher.UniqueID : 0,
                isAirborne,
                in profile);
            entry.LastEffectiveRcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, 0f);

            _byUid[uid] = entry;
            _activeList.Add(entry);

            // Delay passive radar snapshot publication until burst-center anchoring so a pre-burst
            // launcher-origin cloud (d_c = 0 m) never self-blinds own-ship radar for 0.0..0.6 s.
            if (entry.VanillaBurstAnchored)
                UpsertPassiveSnapshot(entry, ageSec: 0f);

            if (SeekerPlugin.IsActive)
            {
                ChaffCloudManager.OnSharedLaunch(
                    cloud, ammoId, in entry.State, entry.LastEffectiveRcsSqm, entry.VanillaBurstAnchored,
                    in spawnPosU, in launcherVelU, in offBeamDir);
            }
        }

        internal static void OnRoundSpawned(ChaffCloud cloud)
        {
            if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                return;

            if (!_byUid.TryGetValue(cloud.UniqueID, out SharedChaffEntry entry))
            {
                RegisterLaunch(cloud);
                if (!_byUid.TryGetValue(cloud.UniqueID, out entry))
                    return;
            }

            if (!entry.State.Profile.HasRfReturn || entry.State.Profile.IsActiveRepeater)
                return;

            // Leave vanilla's 3D chaff spawn & ParticleSystem FX 100% untouched.
            // Anchor SPEAR's logical RF radar cloud to vanilla's exact burst center.
            // Guard against PoolManager's (0, -10000, 0) initial position when _numberOfEffects <= 2.
            int launchNum = RefLaunchNumber != null ? RefLaunchNumber(cloud) : 1;
            int totalEffects = RefNumberOfEffects != null ? RefNumberOfEffects(cloud) : 1;
            int midRound = Math.Max(1, (totalEffects - 1) / 2);

            if (launchNum == midRound || totalEffects <= 2)
            {
                Vector3 centerPos = cloud.transform.position;
                if (!IsFinitePos(centerPos) || centerPos.y < -100f)
                {
                    if (cloud._launchPlatform != null && IsFinitePos(cloud._launchPlatform.transform.position))
                        centerPos = cloud._launchPlatform.transform.position;
                    else
                        return;
                }

                cloud.setGeoPosition(Utils.worldPositionFromUnityToLongLat(centerPos, Globals._currentCenterTile));
                Vec3 centerPosU = SanitizeVec3(centerPos.x, Math.Max(0f, centerPos.y), centerPos.z);
                entry.State.PositionU = centerPosU;
                entry.State.LastUpdateTime = GameTime.missionElapsedTime;
                entry.VanillaBurstAnchored = true;
                float ageSec = (float)Math.Max(0.0, entry.State.LastUpdateTime - entry.State.LaunchTime);
                UpsertPassiveSnapshot(entry, ageSec);

                if (SeekerPlugin.IsActive)
                    ChaffCloudManager.OnSharedBurstAnchored(cloud.UniqueID, in centerPosU, entry.State.LastUpdateTime);
            }
        }

        internal static void StepCloud(ChaffCloud cloud)
        {
            if (cloud == null || cloud.IsDestroyed || !cloud.isLaunched())
                return;

            if (!_byUid.TryGetValue(cloud.UniqueID, out SharedChaffEntry entry))
            {
                RegisterLaunch(cloud);
                if (!_byUid.TryGetValue(cloud.UniqueID, out entry))
                    return;
            }

            double now = GameTime.missionElapsedTime;
            if ((!double.IsNegativeInfinity(_cachedWindTime) && now < _cachedWindTime - 1e-4)
                || now < entry.State.LaunchTime - 1e-4)
            {
                ClearAll();
                return;
            }

            double dtDouble = now - entry.State.LastUpdateTime;
            if (dtDouble <= 0.0005)
                return;

            Vec3 windVelU = CaptureWindVelocityUnityPerSec(now);
            entry.State.LastUpdateTime = now;
            float dt = (float)Math.Min(dtDouble, 0.5);
            float ageSec = (float)Math.Max(0.0, now - entry.State.LaunchTime);

            bool stepped = false;
            if (entry.State.Profile.HasRfReturn)
            {
                if (!entry.VanillaBurstAnchored)
                {
                    if (ageSec >= 0.6f)
                    {
                        Vector3 p = cloud.transform.position;
                        if (!IsFinitePos(p) || p.y < -100f)
                        {
                            p = cloud._launchPlatform != null && IsFinitePos(cloud._launchPlatform.transform.position)
                                ? cloud._launchPlatform.transform.position
                                : new Vector3(entry.State.PositionU.X, entry.State.PositionU.Y, entry.State.PositionU.Z);
                        }
                        entry.State.PositionU = SanitizeVec3(p.x, Math.Max(0f, p.y), p.z);
                        entry.VanillaBurstAnchored = true;
                    }
                    else
                    {
                        entry.LastEffectiveRcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, ageSec);
                        if (SeekerPlugin.IsActive)
                        {
                            ChaffCloudManager.OnSharedPreAnchorTick(
                                cloud.UniqueID, in entry.State, entry.LastEffectiveRcsSqm, ageSec, dt, in windVelU);
                        }
                        return;
                    }
                }

                ChaffPhysicsMath.StepCloudKinematics(ref entry.State, dt, in windVelU, seaSurfaceY: 0f);
                Vector3 pos = new Vector3(entry.State.PositionU.X, entry.State.PositionU.Y, entry.State.PositionU.Z);
                cloud.transform.position = pos;
                cloud.setGeoPosition(Utils.worldPositionFromUnityToLongLat(pos, Globals._currentCenterTile));
                entry.LastEffectiveRcsSqm = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in entry.State, ageSec);
                stepped = true;
            }
            else
            {
                Vector3 p = cloud.transform.position;
                if (IsFinitePos(p) && p.y >= -100f)
                    entry.State.PositionU = new Vec3(p.x, p.y, p.z);
                entry.LastEffectiveRcsSqm = 0f;
            }

            UpsertPassiveSnapshot(entry, ageSec);

            if (SeekerPlugin.IsActive)
            {
                ChaffCloudManager.OnSharedStepped(
                    cloud.UniqueID, in entry.State, entry.LastEffectiveRcsSqm, entry.VanillaBurstAnchored,
                    ageSec, dt, in windVelU, stepped);
            }
        }

        internal static void ApplyRelocationAll(Vector3 deltaPos)
        {
            if (!IsFinitePos(deltaPos))
                return;

            Vec3 delta = new Vec3(deltaPos.x, deltaPos.y, deltaPos.z);
            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < _activeList.Count; i++)
            {
                SharedChaffEntry entry = _activeList[i];
                if (entry.VanillaBurstAnchored && entry.Cloud != null && !entry.Cloud.IsDestroyed)
                {
                    Vector3 p = entry.Cloud.transform.position;
                    if (IsFinitePos(p) && p.y >= -100f)
                        entry.State.PositionU = new Vec3(p.x, p.y, p.z);
                    else
                        entry.State.ApplyRelocation(in delta);
                }
                else
                {
                    entry.State.ApplyRelocation(in delta);
                }

                if (entry.VanillaBurstAnchored)
                {
                    float ageSec = (float)Math.Max(0.0, now - entry.State.LaunchTime);
                    UpsertPassiveSnapshot(entry, ageSec);
                }
            }

            if (SeekerPlugin.IsActive)
                ChaffCloudManager.OnSharedRelocated(deltaPos);
        }

        internal static void Remove(int cloudUid)
        {
            if (!_byUid.TryGetValue(cloudUid, out SharedChaffEntry entry))
            {
                if (SeekerPlugin.IsActive)
                    ChaffCloudManager.RemoveEntryOnly(cloudUid);
                return;
            }

            RemovePassiveSnapshot(entry);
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

            if (SeekerPlugin.IsActive)
                ChaffCloudManager.RemoveEntryOnly(cloudUid);
        }

        internal static void PruneDead()
        {
            for (int i = _activeList.Count - 1; i >= 0; i--)
            {
                SharedChaffEntry entry = _activeList[i];
                if (entry.Cloud == null || entry.Cloud.IsDestroyed || !entry.Cloud.isLaunched())
                {
                    int uid = entry.CloudUid;
                    RemovePassiveSnapshot(entry);
                    _byUid.Remove(uid);
                    int last = _activeList.Count - 1;
                    _activeList[i] = _activeList[last];
                    _activeList.RemoveAt(last);
                    entry.Reset();
                    if (_pool.Count < 128)
                        _pool.Push(entry);

                    if (SeekerPlugin.IsActive)
                        ChaffCloudManager.RemoveEntryOnly(uid);
                }
            }
        }

        private static void UpsertPassiveSnapshot(SharedChaffEntry entry, float ageSec)
        {
            if (!entry.IsPassiveEligible || !entry.VanillaBurstAnchored || entry.LastEffectiveRcsSqm <= 0.01f)
            {
                if (entry.PassiveSnapshotIndex >= 0)
                    RemovePassiveSnapshot(entry);
                return;
            }

            RadarChaffMath.ComputeCloudSemiAxesMeters(
                entry.State.Profile.Kind,
                ageSec,
                entry.State.Profile.BloomSec,
                out float rH,
                out float rV);

            PassiveChaffCloudSnapshot snap = new PassiveChaffCloudSnapshot(
                entry.CloudUid,
                entry.State.PositionU,
                entry.State.VelocityU,
                entry.LastEffectiveRcsSqm,
                entry.State.Profile.PeakRcsSqm,
                rH,
                rV,
                ageSec,
                entry.State.Profile.Kind);

            if (entry.PassiveSnapshotIndex >= 0
                && entry.PassiveSnapshotIndex < _passiveSnapshotCount
                && _passiveSnapshotOwnerUids[entry.PassiveSnapshotIndex] == entry.CloudUid)
            {
                _passiveSnapshots[entry.PassiveSnapshotIndex] = snap;
                return;
            }

            if (_passiveSnapshotCount >= _passiveSnapshots.Length)
            {
                int newLen = _passiveSnapshots.Length * 2;
                Array.Resize(ref _passiveSnapshots, newLen);
                Array.Resize(ref _passiveSnapshotOwnerUids, newLen);
            }

            int idx = _passiveSnapshotCount++;
            _passiveSnapshots[idx] = snap;
            _passiveSnapshotOwnerUids[idx] = entry.CloudUid;
            entry.PassiveSnapshotIndex = idx;
        }

        private static void RemovePassiveSnapshot(SharedChaffEntry entry)
        {
            int idx = entry.PassiveSnapshotIndex;
            if (idx < 0 || idx >= _passiveSnapshotCount || _passiveSnapshotOwnerUids[idx] != entry.CloudUid)
            {
                entry.PassiveSnapshotIndex = -1;
                return;
            }

            int last = _passiveSnapshotCount - 1;
            if (idx != last)
            {
                _passiveSnapshots[idx] = _passiveSnapshots[last];
                int movedUid = _passiveSnapshotOwnerUids[last];
                _passiveSnapshotOwnerUids[idx] = movedUid;
                if (_byUid.TryGetValue(movedUid, out SharedChaffEntry movedEntry))
                    movedEntry.PassiveSnapshotIndex = idx;
            }
            _passiveSnapshots[last] = default;
            _passiveSnapshotOwnerUids[last] = 0;
            _passiveSnapshotCount = last;
            entry.PassiveSnapshotIndex = -1;
        }

        private static Vec3 CaptureWindVelocityUnityPerSec(double now)
        {
            if (!double.IsNegativeInfinity(_cachedWindTime) && Math.Abs(now - _cachedWindTime) < 1e-6)
                return _cachedWindVelU;

            float windKnots = 0f;
            float windDirX = 1f;
            float windDirZ = 0f;
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudsManager cm = Singleton<CloudsManager>.Instance;
                float rawKt = cm.GetWindSpeedInKnots();
                windKnots = float.IsFinite(rawKt) ? Math.Max(0f, rawKt) : 0f;
                Vector3 wd = cm.GetWindDirectionVector();
                if (float.IsFinite(wd.x) && float.IsFinite(wd.z))
                {
                    windDirX = wd.x;
                    windDirZ = wd.z;
                }
            }

            float len = Mathf.Sqrt(windDirX * windDirX + windDirZ * windDirZ);
            if (float.IsFinite(len) && len > 1e-4f)
            {
                windDirX /= len;
                windDirZ /= len;
            }
            else
            {
                windDirX = 1f;
                windDirZ = 0f;
            }

            float speedU = windKnots * SpearUnits.UnityPerSecPerKnot;
            _cachedWindVelU = new Vec3(windDirX * speedU, 0f, windDirZ * speedU);
            _cachedWindTime = now;
            return _cachedWindVelU;
        }

        private static bool IsFinitePos(Vector3 v) =>
            float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        private static Vec3 SanitizeVec3(float x, float y, float z) =>
            new Vec3(float.IsFinite(x) ? x : 0f, float.IsFinite(y) ? y : 0f, float.IsFinite(z) ? z : 0f);

        [HarmonyPatch(typeof(AmmunitionParameters), "loadWeaponParameters", new[] { typeof(IniHandler) })]
        internal static class CountermeasureIniFlagsPatch
        {
            [HarmonyPostfix]
            private static void Postfix(AmmunitionParameters __instance, IniHandler ini)
            {
                if (!IsActive || __instance == null || ini == null)
                    return;
                if (__instance._type != Ammunition.Type.Chaff && __instance._type != Ammunition.Type.Noisemaker)
                    return;

                bool isAirDecoy = ini.readValue("AirDecoy", "IsAirDecoy", false)
                    || ini.readValue("ECM", "IsAirDecoy", false);
                bool matchLauncherRcs = ini.readValue("AirDecoy", "MatchLauncherRCS", false)
                    || ini.readValue("ECM", "MatchLauncherRCS", false);
                RecordCountermeasureIniFlags(__instance._ammunitionFileName, isAirDecoy, matchLauncherRcs);
            }
        }

        [HarmonyPatch(typeof(ChaffCloud), nameof(ChaffCloud.launchChaffEffect))]
        internal static class ChaffCloudLaunchPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ChaffCloud __instance)
            {
                if (!IsActive || __instance == null)
                    return;
                RegisterLaunch(__instance);
            }
        }

        [HarmonyPatch(typeof(ChaffCloud), "instantiateChaffRound")]
        internal static class ChaffCloudRoundSpawnPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ChaffCloud __instance)
            {
                if (!IsActive || __instance == null)
                    return;
                OnRoundSpawned(__instance);
            }
        }

        [HarmonyPatch(typeof(ChaffCloud), nameof(ChaffCloud.OnUpdateEveryFrame))]
        internal static class ChaffCloudUpdatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(ChaffCloud __instance)
            {
                if (!IsActive || __instance == null)
                    return;
                StepCloud(__instance);
            }
        }

        [HarmonyPatch(typeof(ChaffCloud), nameof(ChaffCloud.destroyObject))]
        internal static class ChaffCloudDestroyPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ChaffCloud __instance)
            {
                if (__instance != null)
                    Remove(__instance.UniqueID);
            }
        }

        [HarmonyPatch(typeof(RelocationHandler), nameof(RelocationHandler.relocate))]
        internal static class ChaffCloudRelocatePatch
        {
            [HarmonyPostfix]
            private static void Postfix(Vector3 deltaPos)
            {
                if (!IsActive)
                    return;
                ApplyRelocationAll(deltaPos);
            }
        }
    }
}
