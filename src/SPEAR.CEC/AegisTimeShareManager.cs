#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    /// <summary>
    /// Native own-ship phased-array mid-course datalink manager (SPY-1 / SPY-6 / SPY-7)
    /// with per-dish SPG-62 X-band CW terminal illumination time-sharing.
    /// Runs independently of legacy ExtendedGuidance (dormant when EgBridge.IsActive is true).
    /// Zero allocations on the steady-state tick path.
    /// </summary>
    internal static class AegisTimeShareManager
    {
        private const float MetersPerUnityUnit = 67.200066f;
        private const double TickIntervalSeconds = 0.05;
        private const int MaxDishesPerHost = 16;
        private const int MaxJobsPerHost = 64;

        private const float ExitHysteresisSeconds = 1.0f;

        private static readonly AccessTools.FieldRef<SensorSystem, float> RestHorizontalAngleRef =
            AccessTools.FieldRefAccess<SensorSystem, float>("_restHorizontalAngle");

        private static readonly AccessTools.FieldRef<SensorSystem, SensorSystem.State> SensorStateRef =
            AccessTools.FieldRefAccess<SensorSystem, SensorSystem.State>("_state");

        private static readonly AccessTools.FieldRef<SensorSystem, bool> RequestEnableRef =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestEnable");

        private static readonly AccessTools.FieldRef<SensorSystem, bool> RequestDisableRef =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestDisable");

        private static readonly AccessTools.FieldRef<SensorSystem, bool> ShutDownRequestRef =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_shutDownRequest");

        private struct MissileState
        {
            public AegisGuidanceMode Mode;
            public AegisWaitReason WaitReason;
            public int HostId;
            public int TargetId;
            public double SlewReadyTime;
            public bool NeedsConsortFallback;
        }

        private sealed class HostState
        {
            public ObjectBase Host;
            public SensorSystemRadar MidCourseArray;
            public readonly List<SensorSystemRadar> Dishes = new List<SensorSystemRadar>(8);
            public readonly List<int> DishTargetIds = new List<int>(8);
            public readonly List<double> DishSlewReadyTimes = new List<double>(8);
            public readonly List<Missile> Missiles = new List<Missile>(32);

            // Per-tick scratch buffers (zero GC)
            public readonly Dictionary<int, int> TargetIdToJob = new Dictionary<int, int>(32);
            public readonly List<ObjectBase> JobTargets = new List<ObjectBase>(32);
            public readonly AegisJobInput[] Jobs = new AegisJobInput[MaxJobsPerHost];
            public readonly AegisDishInput[] DishInputs = new AegisDishInput[MaxDishesPerHost];
            public readonly float[] SlewMatrix = new float[MaxJobsPerHost * MaxDishesPerHost];
            public readonly int[] SortedJobIndices = new int[MaxJobsPerHost];
            public readonly int[] DishHolderJob = new int[MaxDishesPerHost];
            public readonly bool[] DishLocked = new bool[MaxDishesPerHost];
            public readonly int[] AssignedDishByJob = new int[MaxJobsPerHost];
            public readonly int[] DishTargetOut = new int[MaxDishesPerHost];
            public readonly HashSet<int> ManagedMissileIds = new HashSet<int>(32);
            public readonly HashSet<int> ActiveTargetIds = new HashSet<int>(32);
            public readonly HashSet<int> TerminalWindowMissileIds = new HashSet<int>(32);

            public void Clear()
            {
                Host = null;
                MidCourseArray = null;
                Dishes.Clear();
                DishTargetIds.Clear();
                DishSlewReadyTimes.Clear();
                Missiles.Clear();
                TargetIdToJob.Clear();
                JobTargets.Clear();
                ManagedMissileIds.Clear();
                ActiveTargetIds.Clear();
                TerminalWindowMissileIds.Clear();
            }
        }

        private static readonly Dictionary<int, HostState> _hosts = new Dictionary<int, HostState>(16);
        private static readonly Dictionary<int, MissileState> _missileStates = new Dictionary<int, MissileState>(128);
        private static readonly Stack<HostState> _hostPool = new Stack<HostState>(16);
        private static readonly List<int> _deadHostIds = new List<int>(8);
        private static readonly List<int> _deadMissileIds = new List<int>(32);

        private static double _lastTickTime = -1.0;
        private static double _lastDiscoveryTime = -1.0;

        internal static void Reset()
        {
            foreach (KeyValuePair<int, HostState> kv in _hosts)
            {
                kv.Value.Clear();
                _hostPool.Push(kv.Value);
            }
            _hosts.Clear();
            _missileStates.Clear();
            _deadHostIds.Clear();
            _deadMissileIds.Clear();
            _lastTickTime = -1.0;
            _lastDiscoveryTime = -1.0;
        }

        internal static bool IsQualifyingMissile(AmmunitionParameters ap)
        {
            if (ap == null)
                return false;
            return CecCapability.IsSarhMissile(ap)
                && ap._midCourseCorrection != null
                && ap._midCourseCorrection.IsDatalink;
        }

        internal static bool IsAegisMidCourseArray(SensorSystemRadar r)
        {
            if (r == null || r.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null)
                return false;
            if (r._radar._rp._role == RadarParameters.Role.Surface)
                return false;
            if (r._radar._rp._frequency == Globals.Frequency.X_Band)
                return false;
            RadarProfile prof = CecCapability.GetRadarProfile(r);
            if (!prof.IsMfr)
                return false;
            // Exclude non-US/NATO direct-illuminating MFRs (e.g. PLAN Type 346 / LJG-346 for HHQ-9 TVM).
            if (prof.SarhIllumFamily != SarhIllumFamily.None
                && prof.SarhIllumFamily != SarhIllumFamily.UsNatoXBandCw)
            {
                return false;
            }
            // Accept both vanilla DatalinkGuidance=True arrays (SPY-1A) and Workshop S/C-band Aegis MFRs
            // (eu_SPY-1D, eu_SPY-6(V1), eu_SPY-7(V1)) that predate the 0.9.3 DatalinkGuidance flag;
            // pairing with an operable SPG-62 CW dish is still enforced by TryFindOwnShipAegisPair.
            return r._isDatalinkGuidance || !CecCapability.IsSyntheticDatalinkSensor(r);
        }

        /// <summary>
        /// True when <paramref name="r"/> is currently acting as the mid-course phased-array uplink
        /// for an active own-ship Aegis time-sharing host (safe for EwWarningManager without affecting
        /// non-Aegis MFRs like Type 346, 5P20K Poliment, or SAMPSON).
        /// </summary>
        internal static bool IsActiveAegisMidCourseRadar(SensorSystemRadar r)
        {
            if (EgBridge.IsActive || r == null || r._baseObject == null || _hosts.Count == 0)
                return false;

            if (_hosts.TryGetValue(r._baseObject.GetInstanceID(), out HostState hs))
                return ReferenceEquals(hs.MidCourseArray, r);

            return false;
        }

        internal static bool IsAegisTerminalDish(SensorSystemRadar r, AmmunitionParameters ap, ObjectBase host)
        {
            if (r == null || r.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null)
                return false;
            if (!CecCapability.IsPureCwDishIlluminator(r._systemName))
                return false;
            if (r._type != SensorSystemRadar.RadarType.Targeting || r._mode != SensorSystemRadar.Mode.Illuminate)
                return false;
            if (CecCapability.GetSarhFamily(r) != SarhIllumFamily.UsNatoXBandCw)
                return false;
            return CecCapability.CanRadarIlluminateSarh(r, ap, host);
        }

        internal static bool TryFindOwnShipAegisPair(
            ObjectBase host,
            WeaponSystem ws,
            AmmunitionParameters ap,
            bool requireArrayOn,
            out SensorSystemRadar midCourseArray,
            out bool hasOperableDish)
        {
            midCourseArray = null;
            hasOperableDish = false;

            if (host == null || host.IsDestroyed || !IsQualifyingMissile(ap))
                return false;

            IList<SensorSystem> sensors = ws?._vwp?._associatedSensors != null
                ? (IList<SensorSystem>)ws._vwp._associatedSensors
                : host._obp?._sensorSystems;
            if (sensors == null || sensors.Count == 0)
                return false;

            SensorSystemRadar offFallbackArray = null;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (!(sensors[i] is SensorSystemRadar r) || r._baseObject != host)
                    continue;

                if (IsAegisMidCourseArray(r) && r.CanGuideAmmo(ap))
                {
                    if (r.IsOn.Value)
                    {
                        midCourseArray = r;
                    }
                    else if (!requireArrayOn && offFallbackArray == null)
                    {
                        offFallbackArray = r;
                    }
                }
                else if (!hasOperableDish && IsAegisTerminalDish(r, ap, host) && (r.IsOn.Value || r._allowTurnOn) && r.CanGuideAmmo(ap))
                {
                    hasOperableDish = true;
                }
            }

            // Workshop Aegis vessels sometimes associate only SPG-62 dishes with the VLS while keeping
            // SPY-1D / SPY-6 / SPY-7 on the hull sensor list. Fall back to host sensors when needed.
            if (midCourseArray == null && hasOperableDish && ws?._vwp?._associatedSensors != null && host._obp?._sensorSystems != null)
            {
                var hostSensors = host._obp._sensorSystems;
                for (int i = 0; i < hostSensors.Count; i++)
                {
                    if (!(hostSensors[i] is SensorSystemRadar r) || r._baseObject != host)
                        continue;
                    if (!IsAegisMidCourseArray(r) || !r.CanGuideAmmo(ap))
                        continue;

                    if (r.IsOn.Value)
                    {
                        midCourseArray = r;
                        break;
                    }
                    if (!requireArrayOn && offFallbackArray == null)
                        offFallbackArray = r;
                }
            }

            if (midCourseArray == null)
                midCourseArray = offFallbackArray;

            return midCourseArray != null && hasOperableDish;
        }

        internal static void RegisterLaunchOnMidCourse(ObjectBase host, Missile missile, SensorSystemRadar midCourseArray)
        {
            if (host == null || missile == null || midCourseArray == null)
                return;

            int hostId = host.GetInstanceID();
            HostState state = GetOrCreateHost(host, hostId, midCourseArray);
            if (!state.Missiles.Contains(missile))
                state.Missiles.Add(missile);

            _missileStates[missile.GetInstanceID()] = new MissileState
            {
                Mode = AegisGuidanceMode.MidCourse,
                HostId = hostId,
                TargetId = missile.CurrentIntendedTargetObject != null
                    ? missile.CurrentIntendedTargetObject.GetInstanceID()
                    : 0,
                SlewReadyTime = 0.0
            };
        }

        /// <summary>
        /// Strict X-band SARH physics guard: an SM-2/ESSM SARH seeker cannot home on S-band
        /// SPY-1/SPY-6 mid-course uplink energy or on an SPG-62 dish that is still slewing/settling.
        /// Never blocks non-Aegis MFRs (e.g., PLAN Type 346 / HHQ-9) or consort Forward Pass illuminators.
        /// </summary>
        internal static bool ShouldBlockSarhSeeker(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || missile.IsDestroyed)
                return false;

            if (!IsQualifyingMissile(missile._ap))
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            if (_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
            {
                // If a consort ship has already taken over via Forward Pass, never block the consort's illuminator.
                if (current != null && current._baseObject != null && current._baseObject.GetInstanceID() != ms.HostId)
                    return false;

                if (ms.Mode == AegisGuidanceMode.MidCourse
                    || ms.Mode == AegisGuidanceMode.WaitingForIlluminator)
                {
                    return true;
                }

                if (ms.Mode == AegisGuidanceMode.SlewingToTarget
                    && GameTime.missionElapsedTime < ms.SlewReadyTime)
                {
                    return true;
                }

                return current != null && IsActiveAegisMidCourseRadar(current);
            }

            // Fallback before 1s post-save/load rediscovery: only block explicit vanilla DatalinkGuidance=True
            // S/C-band Aegis arrays (e.g. SPY-1A), never foreign direct-illuminating MFRs.
            return current != null && current._isDatalinkGuidance && IsAegisMidCourseArray(current);
        }

        /// <summary>
        /// True when <paramref name="missile"/> was just registered on its own-ship Aegis MFR
        /// mid-course datalink and should not be immediately stolen onto an SPG-62 dish by
        /// <see cref="Patches.LaunchTimeCecPatch"/>.
        /// </summary>
        internal static bool IsManagedOnMidCourse(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || missile.IsDestroyed)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            if (ms.Mode != AegisGuidanceMode.MidCourse)
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            return current != null
                && current._baseObject == missile._launchPlatform
                && IsAegisMidCourseArray(current)
                && current.IsOn.Value;
        }

        /// <summary>
        /// True when <paramref name="missile"/> is managed by own-ship Aegis time-sharing
        /// and an SPG-62 X-band CW dish has settled onto its target (active CW illumination).
        /// </summary>
        internal static bool IsActivelyIlluminating(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || missile.IsDestroyed)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            if (current != null && current._baseObject != null && current._baseObject.GetInstanceID() != ms.HostId)
                return false;

            if (ms.Mode == AegisGuidanceMode.Illuminating)
                return true;

            return ms.Mode == AegisGuidanceMode.SlewingToTarget
                && GameTime.missionElapsedTime >= ms.SlewReadyTime;
        }

        internal static bool IsManagedMissile(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || _missileStates.Count == 0)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            if (current != null && current._baseObject != null && current._baseObject.GetInstanceID() != ms.HostId)
                return false;

            return true;
        }

        internal static bool IsMidCourseOrWaiting(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || missile.IsDestroyed)
                return false;

            if (missile.ConnectionLost.Value || missile.ConnectionLostForever.Value || missile._targetLost || missile._ignoreCollisions)
                return false;

            if (missile.CurrentIntendedTargetObject == null || missile.CurrentIntendedTargetObject.IsDestroyed)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            if (current != null && current._baseObject != null && current._baseObject.GetInstanceID() != ms.HostId)
                return false;

            if (ms.Mode != AegisGuidanceMode.MidCourse
                && ms.Mode != AegisGuidanceMode.WaitingForIlluminator
                && ms.Mode != AegisGuidanceMode.SlewingToTarget)
            {
                return false;
            }

            return current != null && !current.IsDestroyed && !current.Inoperable.Value && current.IsOn.Value;
        }

        /// <summary>
        /// Prevents HandoffPatch from stealing a missile onto a consort ship while own-ship
        /// Aegis mid-course array or SPG-62 dish scheduling is actively managing it.
        /// Yields immediately when no own-ship dish is operable or has LOS (NeedsConsortFallback),
        /// when the guiding radar is off/inoperable/destroyed or host is in EMCON, or when
        /// guidance is lost forever; tolerates brief transient EW/chaff flickers up to
        /// <see cref="AegisTimeShareMath.TransientLossHoldGraceSeconds"/> before yielding.
        /// </summary>
        internal static bool ShouldSuppressConsortHandoff(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || missile.IsDestroyed)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            if (!_hosts.TryGetValue(ms.HostId, out HostState hostState) || hostState.Host == null || hostState.Host.IsDestroyed)
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            bool guidingRadarHealthy = false;
            if (ms.Mode == AegisGuidanceMode.Illuminating || ms.Mode == AegisGuidanceMode.SlewingToTarget)
            {
                guidingRadarHealthy = current != null
                    && current._baseObject == hostState.Host
                    && !current.IsDestroyed
                    && !current.Inoperable.Value
                    && current.IsOn.Value;
            }
            else
            {
                SensorSystemRadar array = hostState.MidCourseArray;
                guidingRadarHealthy = array != null
                    && !array.IsDestroyed
                    && !array.Inoperable.Value
                    && array.IsOn.Value
                    && current == array;
            }

            bool hostInAirRadarEmcon = CecCapability.IsPlatformInAirRadarEmcon(hostState.Host);

            return AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                guidingRadarHealthy,
                hostInAirRadarEmcon,
                ms.NeedsConsortFallback,
                missile.ConnectionLost.Value,
                missile.ConnectionLostForever.Value,
                GameTime.missionElapsedTime,
                missile._lostGuidanceTime);
        }

        internal static bool NeedsConsortFallback(Missile missile)
        {
            if (EgBridge.IsActive || missile == null || missile.IsDestroyed)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            if (current != null && current._baseObject != null && current._baseObject.GetInstanceID() != ms.HostId)
                return false;

            return ms.Mode == AegisGuidanceMode.WaitingForIlluminator && ms.NeedsConsortFallback;
        }

        internal static bool TryGetStatusLabel(Missile missile, out string label)
        {
            label = null;
            if (EgBridge.IsActive || missile == null)
                return false;

            if (!_missileStates.TryGetValue(missile.GetInstanceID(), out MissileState ms))
                return false;

            SensorSystemRadar current = missile._guidingRadarSystem;
            if (current != null && current._baseObject != null && current._baseObject.GetInstanceID() != ms.HostId)
                return false;

            switch (ms.Mode)
            {
                case AegisGuidanceMode.MidCourse:
                    label = "Mid-Course";
                    return true;
                case AegisGuidanceMode.WaitingForIlluminator:
                    label = AegisTimeShareMath.FormatWaitLabel(ms.WaitReason);
                    return true;
                case AegisGuidanceMode.SlewingToTarget:
                    label = GameTime.missionElapsedTime < ms.SlewReadyTime ? "CW Slew" : "CW Illum";
                    return true;
                case AegisGuidanceMode.Illuminating:
                    label = "CW Illum";
                    return true;
                default:
                    return false;
            }
        }

        internal static void TickIfNeeded(double now)
        {
            if (EgBridge.IsActive || !CecPlugin.IsLoaded)
                return;

            if (now < _lastTickTime)
            {
                Reset();
            }

            if (_lastTickTime >= 0.0 && now - _lastTickTime < TickIntervalSeconds)
                return;

            _lastTickTime = now;

            // Periodically rediscover Aegis missiles after save/load without custom save keys.
            if (_lastDiscoveryTime < 0.0 || now - _lastDiscoveryTime >= 1.0)
            {
                _lastDiscoveryTime = now;
                DiscoverActiveAegisMissiles();
            }

            if (_hosts.Count == 0)
                return;

            _deadHostIds.Clear();
            foreach (KeyValuePair<int, HostState> kv in _hosts)
            {
                HostState hs = kv.Value;
                if (hs.Host == null || hs.Host.IsDestroyed)
                {
                    _deadHostIds.Add(kv.Key);
                    continue;
                }

                UpdateHost(hs, now);

                if (hs.Missiles.Count == 0)
                    _deadHostIds.Add(kv.Key);
            }

            for (int i = 0; i < _deadHostIds.Count; i++)
            {
                int id = _deadHostIds[i];
                if (_hosts.TryGetValue(id, out HostState dead))
                {
                    // Immediately purge missile states owned by a sunk/finished host so a consort
                    // Forward Pass rescue is never blocked by a stale MidCourse/Wait entry.
                    for (int mIdx = 0; mIdx < dead.Missiles.Count; mIdx++)
                    {
                        Missile dm = dead.Missiles[mIdx];
                        if (dm != null)
                            _missileStates.Remove(dm.GetInstanceID());
                    }
                    ReleaseHostDishes(dead);
                    dead.Clear();
                    _hostPool.Push(dead);
                    _hosts.Remove(id);
                }
            }

            if (_deadHostIds.Count > 0 && _missileStates.Count > 0)
            {
                _deadMissileIds.Clear();
                foreach (KeyValuePair<int, MissileState> kv in _missileStates)
                {
                    if (!_hosts.ContainsKey(kv.Value.HostId))
                        _deadMissileIds.Add(kv.Key);
                }
                for (int i = 0; i < _deadMissileIds.Count; i++)
                    _missileStates.Remove(_deadMissileIds[i]);
            }
        }

        private static void DiscoverActiveAegisMissiles()
        {
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null)
                return;

            for (int i = 0; i < all.Count; i++)
            {
                if (!(all[i] is Missile m) || m == null || m.IsDestroyed || !m._requiresExternalGuidance)
                    continue;
                if (m.ConnectionLostForever.Value || m._targetLost || m._ignoreCollisions || m.CurrentIntendedTargetObject == null || m.CurrentIntendedTargetObject.IsDestroyed)
                    continue;
                if (!IsQualifyingMissile(m._ap))
                    continue;

                ObjectBase host = m._launchPlatform;
                if (host == null || host.IsDestroyed)
                    continue;

                int mId = m.GetInstanceID();
                if (_missileStates.ContainsKey(mId))
                    continue;

                SensorSystemRadar current = m._guidingRadarSystem;
                if (current == null || current._baseObject != host)
                    continue;

                if (!IsAegisMidCourseArray(current) && !IsAegisTerminalDish(current, m._ap, host))
                    continue;

                if (TryFindOwnShipAegisPair(host, m._weaponSystem, m._ap, requireArrayOn: true, out SensorSystemRadar array, out _))
                {
                    CecCapability.EnsureMidCourseChannels(array);
                    HostState hs = GetOrCreateHost(host, host.GetInstanceID(), array);
                    if (!hs.Missiles.Contains(m))
                        hs.Missiles.Add(m);

                    bool onDish = IsAegisTerminalDish(current, m._ap, host);
                    int tid = m.CurrentIntendedTargetObject.GetInstanceID();
                    if (onDish)
                    {
                        RefreshDishes(hs);
                        int dIdx = hs.Dishes.IndexOf(current);
                        if (dIdx >= 0 && hs.DishTargetIds[dIdx] == 0)
                        {
                            hs.DishTargetIds[dIdx] = tid;
                            hs.DishSlewReadyTimes[dIdx] = 0.0;
                        }
                    }

                    _missileStates[mId] = new MissileState
                    {
                        Mode = onDish ? AegisGuidanceMode.Illuminating : AegisGuidanceMode.MidCourse,
                        HostId = host.GetInstanceID(),
                        TargetId = tid,
                        SlewReadyTime = 0.0
                    };
                }
            }
        }

        private static void UpdateHost(HostState hs, double now)
        {
            ObjectBase host = hs.Host;
            int hostId = host.GetInstanceID();

            // Refresh mid-course array if destroyed or replaced.
            if (hs.MidCourseArray == null || hs.MidCourseArray.IsDestroyed || hs.MidCourseArray.Inoperable.Value)
            {
                hs.MidCourseArray = FindOperableArray(host);
            }

            // Refresh operable dishes list (preserve dish target assignments by instance reference).
            RefreshDishes(hs);

            // Prune finished / destroyed / handed-off missiles.
            hs.ManagedMissileIds.Clear();
            hs.ActiveTargetIds.Clear();
            for (int i = hs.Missiles.Count - 1; i >= 0; i--)
            {
                Missile m = hs.Missiles[i];
                if (m == null
                    || m.IsDestroyed
                    || !m._requiresExternalGuidance
                    || m.ConnectionLostForever.Value
                    || m._targetLost
                    || m._ignoreCollisions
                    || m.getFlightStage() == WeaponBase.FlightStage.Debris
                    || m.getFlightStage() == WeaponBase.FlightStage.Terminated
                    || m.CurrentIntendedTargetObject == null
                    || m.CurrentIntendedTargetObject.IsDestroyed
                    || (m._guidingRadarSystem != null && m._guidingRadarSystem._baseObject != host))
                {
                    if (m != null)
                    {
                        if (m._guidingRadarSystem != null && hs.Dishes.Contains(m._guidingRadarSystem))
                            m._guidingRadarSystem.FreeChannels(m.CurrentIntendedTargetObject, m);
                        _missileStates.Remove(m.GetInstanceID());
                    }
                    hs.Missiles.RemoveAt(i);
                    continue;
                }

                hs.ManagedMissileIds.Add(m.GetInstanceID());
                hs.ActiveTargetIds.Add(m.CurrentIntendedTargetObject.GetInstanceID());
            }

            if (hs.Missiles.Count == 0)
                return;

            SensorSystemRadar array = hs.MidCourseArray;
            bool arrayAlive = array != null && !array.IsDestroyed && !array.Inoperable.Value && array.IsOn.Value;
            if (!arrayAlive)
            {
                // SPY-1/SPY-6/SPY-7 is off or destroyed: drop missiles still relying on mid-course uplink
                // so HandoffPatch can try a consort rescue, while keeping missiles ALREADY being illuminated
                // by an operable SPG-62 dish so they complete intercept and cleanly release their dish.
                for (int i = hs.Missiles.Count - 1; i >= 0; i--)
                {
                    Missile m = hs.Missiles[i];
                    if (m == null)
                    {
                        hs.Missiles.RemoveAt(i);
                        continue;
                    }

                    bool onOperableDish = m._guidingRadarSystem != null
                        && hs.Dishes.Contains(m._guidingRadarSystem)
                        && !m._guidingRadarSystem.IsDestroyed
                        && !m._guidingRadarSystem.Inoperable.Value
                        && m._guidingRadarSystem.IsOn.Value;
                    if (!onOperableDish)
                    {
                        int mId = m.GetInstanceID();
                        _missileStates.Remove(mId);
                        hs.ManagedMissileIds.Remove(mId);
                        hs.Missiles.RemoveAt(i);
                    }
                }

                hs.ActiveTargetIds.Clear();
                for (int i = 0; i < hs.Missiles.Count; i++)
                {
                    ObjectBase t = hs.Missiles[i]?.CurrentIntendedTargetObject;
                    if (t != null)
                        hs.ActiveTargetIds.Add(t.GetInstanceID());
                }

                if (hs.Missiles.Count == 0)
                    return;
            }

            int dishCount = hs.Dishes.Count;
            if (dishCount > MaxDishesPerHost)
                dishCount = MaxDishesPerHost;

            // Prepare dish inputs & detect foreign-busy dishes (e.g., SM-1 HATW occupying SPG-62).
            for (int d = 0; d < dishCount; d++)
            {
                SensorSystemRadar dish = hs.Dishes[d];
                bool operable = dish != null
                    && !dish.IsDestroyed
                    && !dish.Inoperable.Value
                    && (dish.IsOn.Value || dish._allowTurnOn)
                    && dish._radar?._rp != null;
                bool foreignBusy = false;
                int foreignTargetId = 0;

                if (operable && dish._associatedWeapons != null)
                {
                    for (int w = dish._associatedWeapons.Count - 1; w >= 0; w--)
                    {
                        ObjectBase wep = dish._associatedWeapons[w];
                        if (wep == null || wep.IsDestroyed)
                            continue;
                        if (wep is WeaponBase wbCheck
                            && (wbCheck.ConnectionLostForever.Value
                                || wbCheck.getFlightStage() == WeaponBase.FlightStage.Debris
                                || wbCheck.getFlightStage() == WeaponBase.FlightStage.Terminated))
                        {
                            continue;
                        }
                        if (!hs.ManagedMissileIds.Contains(wep.GetInstanceID()))
                        {
                            foreignBusy = true;
                            if (wep is WeaponBase wb && wb.CurrentIntendedTargetObject != null)
                                foreignTargetId = wb.CurrentIntendedTargetObject.GetInstanceID();
                            break;
                        }
                    }
                }

                int prevTid = hs.DishTargetIds[d];
                if (!foreignBusy && prevTid != 0 && !hs.ActiveTargetIds.Contains(prevTid))
                    prevTid = 0;

                hs.DishInputs[d] = new AegisDishInput
                {
                    CurrentTargetId = foreignBusy ? foreignTargetId : prevTid,
                    IsBusyForeign = foreignBusy,
                    IsOperable = operable
                };
            }

            // Build terminal-window illumination jobs grouped by target.
            hs.TargetIdToJob.Clear();
            hs.JobTargets.Clear();
            hs.TerminalWindowMissileIds.Clear();
            int jobCount = 0;

            for (int i = 0; i < hs.Missiles.Count; i++)
            {
                Missile m = hs.Missiles[i];
                ObjectBase target = m.CurrentIntendedTargetObject;
                if (target == null || target.IsDestroyed || m.transform == null || target.transform == null)
                    continue;

                Vector3 toTarget = target.transform.position - m.transform.position;
                float distU = toTarget.magnitude;
                float distM = distU * MetersPerUnityUnit;

                Vector3 relVelU = m.UnityVelocityVector - target.UnityVelocityVector;
                float closingU = distU > 1e-4f ? Vector3.Dot(relVelU, toTarget / distU) : 0f;
                float missileSpdU = m._velocityInUnity > 0.01f ? m._velocityInUnity : m.UnityVelocityVector.magnitude;
                float tti = AegisTimeShareMath.EstimateTimeToInterceptSeconds(distU, closingU, missileSpdU);
                float closingMps = Math.Max(0f, closingU) * MetersPerUnityUnit;

                float bestSlewDeg = FindMinSlewAngleForTarget(hs, dishCount, target);
                float avgDishSlewRate = GetNominalDishSlewRate(hs, dishCount);
                float termWindow = AegisTimeShareMath.ComputeTerminalWindowSeconds(distM, closingMps, bestSlewDeg, avgDishSlewRate);

                // Keep a target inside the job pool once inside terminal window (with 1s exit hysteresis
                // so slight TTI jitter near the boundary never flickers, while trailing salvo missiles far
                // from intercept cleanly fall back to SPY-1/SPY-6 mid-course).
                // When the mid-course array is down (!arrayAlive), missiles already riding an operable SPG-62
                // have no mid-course array to return to and must remain in the terminal dish pool.
                int tid = target.GetInstanceID();
                bool alreadyLit = FindDishHoldingTarget(hs, dishCount, tid) >= 0;
                float exitWindow = alreadyLit ? termWindow + ExitHysteresisSeconds : termWindow;
                if (arrayAlive && tti > exitWindow)
                {
                    // Mid-course phase: ensure missile stays on SPY-1/SPY-6, NOT an SPG-62 dish,
                    // and keep the X-band SARH seeker silent until terminal illumination begins.
                    if (m._guidingRadarSystem != array)
                        AssignMissileToRadar(m, target, array, isTerminalDish: false, now);
                    SilenceSarhSeeker(m);

                    _missileStates[m.GetInstanceID()] = new MissileState
                    {
                        Mode = AegisGuidanceMode.MidCourse,
                        HostId = hostId,
                        TargetId = tid,
                        SlewReadyTime = 0.0,
                        NeedsConsortFallback = false
                    };
                    continue;
                }

                hs.TerminalWindowMissileIds.Add(m.GetInstanceID());

                if (!hs.TargetIdToJob.TryGetValue(tid, out int jobIdx))
                {
                    if (jobCount >= MaxJobsPerHost)
                        continue;

                    jobIdx = jobCount++;
                    hs.TargetIdToJob[tid] = jobIdx;
                    hs.JobTargets.Add(target);

                    uint eligibleMask = 0u;
                    for (int d = 0; d < dishCount; d++)
                    {
                        float slew = 0f;
                        if (!hs.DishInputs[d].IsBusyForeign
                            && hs.DishInputs[d].IsOperable
                            && CanDishIlluminateTarget(hs.Dishes[d], m._ap, host, target, out slew))
                        {
                            eligibleMask |= (1u << d);
                        }
                        hs.SlewMatrix[jobIdx * dishCount + d] = slew;
                    }

                    hs.Jobs[jobIdx] = new AegisJobInput
                    {
                        TargetId = tid,
                        MinTtiSeconds = tti,
                        EligibleDishMask = eligibleMask,
                        CurrentDishIndex = FindDishHoldingTarget(hs, dishCount, tid)
                    };
                }
                else if (tti < hs.Jobs[jobIdx].MinTtiSeconds)
                {
                    AegisJobInput existing = hs.Jobs[jobIdx];
                    existing.MinTtiSeconds = tti;
                    hs.Jobs[jobIdx] = existing;
                }
            }

            if (jobCount > 0 && dishCount > 0)
            {
                AegisTimeShareMath.AssignDishes(
                    jobCount,
                    hs.Jobs,
                    dishCount,
                    hs.DishInputs,
                    hs.SlewMatrix,
                    hs.SortedJobIndices,
                    hs.DishHolderJob,
                    hs.DishLocked,
                    hs.AssignedDishByJob,
                    hs.DishTargetOut);
            }
            else
            {
                for (int d = 0; d < dishCount; d++)
                    hs.DishTargetOut[d] = hs.DishInputs[d].IsBusyForeign ? hs.DishInputs[d].CurrentTargetId : 0;
            }

            // Update dish target ownership & slew-ready clocks.
            for (int d = 0; d < dishCount; d++)
            {
                if (hs.DishInputs[d].IsBusyForeign)
                {
                    hs.DishTargetIds[d] = hs.DishInputs[d].CurrentTargetId;
                    continue;
                }

                int newTid = hs.DishTargetOut[d];
                int oldTid = hs.DishTargetIds[d];
                if (newTid != oldTid)
                {
                    SensorSystemRadar dish = hs.Dishes[d];
                    if (oldTid != 0 && dish != null)
                        ReleaseManagedTargetFromDish(dish, oldTid, newTid, hs.ManagedMissileIds);

                    hs.DishTargetIds[d] = newTid;
                    if (newTid != 0 && dish != null && hs.TargetIdToJob.TryGetValue(newTid, out int jIdx))
                    {
                        float slewDeg = hs.SlewMatrix[jIdx * dishCount + d];
                        float delay = AegisTimeShareMath.ComputeSlewReadyDelaySeconds(slewDeg, dish._degreesPerSecond);
                        hs.DishSlewReadyTimes[d] = now + delay;
                    }
                    else
                    {
                        hs.DishSlewReadyTimes[d] = 0.0;
                    }
                }
            }

            // Apply final per-missile assignments for terminal-window missiles only
            // (trailing salvo missiles still outside their terminal window remain on SPY-1/6 mid-course).
            for (int i = 0; i < hs.Missiles.Count; i++)
            {
                Missile m = hs.Missiles[i];
                if (!hs.TerminalWindowMissileIds.Contains(m.GetInstanceID()))
                    continue;

                ObjectBase target = m.CurrentIntendedTargetObject;
                if (target == null)
                    continue;

                int tid = target.GetInstanceID();
                if (!hs.TargetIdToJob.TryGetValue(tid, out int jobIdx))
                    continue;

                int assignedDishIdx = hs.AssignedDishByJob[jobIdx];
                if (assignedDishIdx >= 0 && assignedDishIdx < dishCount)
                {
                    SensorSystemRadar dish = hs.Dishes[assignedDishIdx];
                    double readyTime = hs.DishSlewReadyTimes[assignedDishIdx];
                    AssignMissileToRadar(m, target, dish, isTerminalDish: true, now);

                    bool settled = now >= readyTime;
                    // Update _missileStates BEFORE calling setActive(true) so
                    // BlockSarhSeekerActivationWithoutCw sees Illuminating instead of stale MidCourse/Wait.
                    _missileStates[m.GetInstanceID()] = new MissileState
                    {
                        Mode = settled ? AegisGuidanceMode.Illuminating : AegisGuidanceMode.SlewingToTarget,
                        HostId = hostId,
                        TargetId = tid,
                        SlewReadyTime = readyTime,
                        NeedsConsortFallback = false
                    };

                    if (!settled)
                    {
                        SilenceSarhSeeker(m);
                        ApplyUnilluminatedCommitMissIfNeeded(m, target);
                    }
                    else if (m._seeker != null && !m._seeker.IsOn.Value)
                    {
                        m._seeker.setActive(true);
                    }
                }
                else
                {
                    // All SPG-62 dishes busy with higher-priority targets: hold on SPY-1/6 mid-course.
                    // If no own-ship dish is operable or has LOS/horizon to the target, allow HandoffPatch
                    // to try a forward CEC consort ship (Forward Pass).
                    bool noOwnDishEligible = dishCount == 0 || hs.Jobs[jobIdx].EligibleDishMask == 0u;
                    AegisWaitReason waitReason = AegisWaitReason.DishesBusy;
                    if (noOwnDishEligible)
                    {
                        bool anyOperable = false;
                        bool anyOperableNonForeign = false;
                        for (int d = 0; d < dishCount; d++)
                        {
                            if (!hs.DishInputs[d].IsOperable)
                                continue;
                            anyOperable = true;
                            if (!hs.DishInputs[d].IsBusyForeign)
                                anyOperableNonForeign = true;
                        }
                        waitReason = AegisTimeShareMath.ClassifyWaitReason(
                            hasEligibleDish: false,
                            hasAnyOperableDish: anyOperable,
                            hasAnyOperableNonForeignDish: anyOperableNonForeign);
                    }
                    if (!arrayAlive)
                    {
                        // Mid-course array is down and no own-ship dish is available: hand back to HandoffPatch.
                        _missileStates.Remove(m.GetInstanceID());
                        continue;
                    }
                    if (m._guidingRadarSystem != array)
                        AssignMissileToRadar(m, target, array, isTerminalDish: false, now);

                    _missileStates[m.GetInstanceID()] = new MissileState
                    {
                        Mode = AegisGuidanceMode.WaitingForIlluminator,
                        WaitReason = waitReason,
                        HostId = hostId,
                        TargetId = tid,
                        SlewReadyTime = 0.0,
                        NeedsConsortFallback = noOwnDishEligible
                    };

                    SilenceSarhSeeker(m);
                    ApplyUnilluminatedCommitMissIfNeeded(m, target);
                }
            }
        }

        internal static void ApplyUnilluminatedCommitMissIfNeeded(Missile missile, ObjectBase target)
        {
            if (missile == null || target == null || target.IsDestroyed || missile.transform == null || target.transform == null)
                return;

            float distM = (target.transform.position - missile.transform.position).magnitude * MetersPerUnityUnit;
            if (!AegisTimeShareMath.ShouldForceUnilluminatedMiss(distM, isBlockedFromCwLock: true))
                return;

            missile._ignoreCollisions = true;
            if (missile._isTargetAirborne
                && target._type != ObjectBase.ObjectType.Chaff
                && !missile._interceptionData.ContainsKey(target))
            {
                missile._interceptionData[target] = false;
            }
        }

        private static void SilenceSarhSeeker(Missile missile)
        {
            if (missile?._seeker == null)
                return;

            if (missile._seeker.IsOn.Value)
                missile._seeker.setActive(false);
            missile._seeker._strongestSensorEcho = null;
            missile._seeker._lockedOnTarget = null;
            missile._seeker._lockedOnCountermeasure = null;
            missile._seeker._potentialContacts?.Clear();
            missile._seeker._contactsInRange?.Clear();
        }

        private static void EnsureTerminalDishActive(SensorSystemRadar dish)
        {
            if (dish == null || dish.IsDestroyed || dish.Inoperable.Value)
                return;

            if (!dish.IsOn.Value)
                CecCapability.ForceEnableRadarSynchronous(dish);

            // Cancel any pending Disable/WaitForCloseReadyness transition queued by ObjectBase._sensorsToTurnOff
            // so SensorSystem.OnUpdate cannot shut the dish off mid-illumination on the next frame.
            if (!dish._isSubmarineSensor && dish.IsOn.Value)
            {
                bool wasDisabling = RequestDisableRef(dish) || ShutDownRequestRef(dish);
                RequestDisableRef(dish) = false;
                RequestEnableRef(dish) = false;
                ShutDownRequestRef(dish) = false;
                dish._wasSetOn = true;
                if (SensorStateRef(dish) != SensorSystem.State.Destroyed)
                    SensorStateRef(dish) = SensorSystem.State.Run;
                if (wasDisabling
                    && dish._baseObject?._sensorsToTurnOff != null
                    && !dish._baseObject._sensorsToTurnOff.Contains(dish))
                {
                    dish._baseObject._sensorsToTurnOff.Add(dish);
                }
            }
        }

        private static void AssignMissileToRadar(
            Missile missile,
            ObjectBase target,
            SensorSystemRadar newRadar,
            bool isTerminalDish,
            double now)
        {
            if (missile == null || target == null || newRadar == null)
                return;

            SensorSystemRadar oldRadar = missile._guidingRadarSystem;
            if (isTerminalDish)
                EnsureTerminalDishActive(newRadar);

            if (!isTerminalDish)
                CecCapability.EnsureMidCourseChannels(newRadar);

            // Add directly so multiple SM-2 missiles in a salvo share one SPG-62 beam onto the same target
            // without being blocked by vanilla's clamped EffectiveWeaponChannels = 1.
            if (newRadar._associatedTargets != null && !newRadar._associatedTargets.Contains(target))
                newRadar._associatedTargets.Add(target);
            if (newRadar._associatedWeapons != null && !newRadar._associatedWeapons.Contains(missile))
                newRadar._associatedWeapons.Add(missile);

            if (oldRadar != null && oldRadar != newRadar)
                oldRadar.FreeChannels(target, missile);

            missile._guidingRadarSystem = newRadar;
            newRadar._isGuiding = true;
            newRadar._restPositionReached = false;
            newRadar._preLaunchTargetObject = null;
            newRadar.setTargetObject((isTerminalDish || newRadar.getMode() == SensorSystemRadar.Mode.Illuminate) ? target : (ObjectBase)missile);

            missile._seeker?.setGuidingSystem(newRadar);
            missile._seeker?.setCurrentTarget(target);

            if (oldRadar != newRadar)
            {
                missile.ConnectionLost.Value = false;
                missile.ConnectionLostForever.Value = false;
                missile._lostGuidanceTime = now;
            }
        }

        private static void ReleaseManagedTargetFromDish(SensorSystemRadar dish, int oldTargetId, int keepTargetId, HashSet<int> managedMissileIds)
        {
            if (dish._associatedWeapons != null)
            {
                for (int i = dish._associatedWeapons.Count - 1; i >= 0; i--)
                {
                    ObjectBase wep = dish._associatedWeapons[i];
                    if (wep != null && managedMissileIds.Contains(wep.GetInstanceID()))
                    {
                        int curTid = (wep is WeaponBase wb && wb.CurrentIntendedTargetObject != null)
                            ? wb.CurrentIntendedTargetObject.GetInstanceID()
                            : 0;
                        if (curTid != keepTargetId || curTid == oldTargetId)
                        {
                            dish._associatedWeapons.RemoveAt(i);
                        }
                    }
                }
            }

            if (dish._associatedTargets != null)
            {
                for (int i = dish._associatedTargets.Count - 1; i >= 0; i--)
                {
                    ObjectBase t = dish._associatedTargets[i];
                    if (t != null && t.GetInstanceID() == oldTargetId)
                        dish._associatedTargets.RemoveAt(i);
                }
            }

            if ((dish._associatedTargets == null || dish._associatedTargets.Count == 0)
                && (dish._associatedWeapons == null || dish._associatedWeapons.Count == 0))
            {
                dish.ClearGuiding();
            }
        }

        private static void ReleaseHostDishes(HostState hs)
        {
            for (int d = 0; d < hs.Dishes.Count; d++)
            {
                SensorSystemRadar dish = hs.Dishes[d];
                int tid = hs.DishTargetIds[d];
                if (dish != null && tid != 0)
                    ReleaseManagedTargetFromDish(dish, tid, keepTargetId: 0, hs.ManagedMissileIds);
            }
        }

        private static SensorSystemRadar FindOperableArray(ObjectBase host)
        {
            var sensors = host?._obp?._sensorSystems;
            if (sensors == null)
                return null;

            for (int i = 0; i < sensors.Count; i++)
            {
                if (sensors[i] is SensorSystemRadar r && IsAegisMidCourseArray(r) && r.IsOn.Value)
                    return r;
            }
            return null;
        }

        private static void RefreshDishes(HostState hs)
        {
            var sensors = hs.Host?._obp?._sensorSystems;
            if (sensors == null)
                return;

            // Remove destroyed/inoperable dishes first.
            for (int d = hs.Dishes.Count - 1; d >= 0; d--)
            {
                SensorSystemRadar existing = hs.Dishes[d];
                if (existing == null || existing.IsDestroyed || existing.Inoperable.Value)
                {
                    hs.Dishes.RemoveAt(d);
                    hs.DishTargetIds.RemoveAt(d);
                    hs.DishSlewReadyTimes.RemoveAt(d);
                }
            }

            for (int i = 0; i < sensors.Count && hs.Dishes.Count < MaxDishesPerHost; i++)
            {
                if (!(sensors[i] is SensorSystemRadar r))
                    continue;
                if (!CecCapability.IsPureCwDishIlluminator(r._systemName))
                    continue;
                if (r._type != SensorSystemRadar.RadarType.Targeting || r._mode != SensorSystemRadar.Mode.Illuminate)
                    continue;
                if (CecCapability.GetSarhFamily(r) != SarhIllumFamily.UsNatoXBandCw)
                    continue;
                if (r.IsDestroyed || r.Inoperable.Value)
                    continue;
                if (!hs.Dishes.Contains(r))
                {
                    hs.Dishes.Add(r);
                    hs.DishTargetIds.Add(0);
                    hs.DishSlewReadyTimes.Add(0.0);
                }
            }
        }

        private static int FindDishHoldingTarget(HostState hs, int dishCount, int targetId)
        {
            for (int d = 0; d < dishCount; d++)
            {
                if (!hs.DishInputs[d].IsBusyForeign && hs.DishTargetIds[d] == targetId)
                    return d;
            }
            return -1;
        }

        private static float GetNominalDishSlewRate(HostState hs, int dishCount)
        {
            for (int d = 0; d < dishCount; d++)
            {
                SensorSystemRadar dish = hs.Dishes[d];
                if (dish != null && dish._degreesPerSecond > 0.1f)
                    return dish._degreesPerSecond;
            }
            return 360f;
        }

        private static float FindMinSlewAngleForTarget(HostState hs, int dishCount, ObjectBase target)
        {
            float bestIdle = 0f;
            bool anyIdle = false;
            float bestAny = 0f;
            bool any = false;
            for (int d = 0; d < dishCount; d++)
            {
                if (hs.DishInputs[d].IsBusyForeign || !hs.DishInputs[d].IsOperable)
                    continue;
                float angle = ComputeDishSlewAngleDeg(hs.Dishes[d], target);
                if (hs.DishInputs[d].CurrentTargetId == 0)
                {
                    if (!anyIdle || angle < bestIdle)
                    {
                        bestIdle = angle;
                        anyIdle = true;
                    }
                }
                if (!any || angle < bestAny)
                {
                    bestAny = angle;
                    any = true;
                }
            }
            if (anyIdle)
                return bestIdle;
            return any ? bestAny : 0f;
        }

        private static float ComputeDishSlewAngleDeg(SensorSystemRadar dish, ObjectBase target)
        {
            if (dish == null || target == null || target.transform == null)
                return 0f;

            Transform mount = dish._mountObject != null ? dish._mountObject.transform : dish._baseObject?.transform;
            if (mount == null)
                return 0f;

            Vector3 toTarget = target.transform.position - dish.SensorPosition;
            if (toTarget.sqrMagnitude < 1e-6f)
                return 0f;

            Vector3 currentDir;
            if (dish._sensorObject != null && dish._radar?._rp != null && dish._radar._rp._radarRotatable)
            {
                // True 3D dish boresight (azimuth + elevation) when the dish head rotates in elevation.
                currentDir = dish._sensorObject.transform.forward;
            }
            else if (dish._mountObject != null && dish._radar?._rp != null && dish._radar._rp._mountRotatable)
            {
                // Azimuth mount boresight when only horizontal rotation is modeled.
                currentDir = mount.forward;
            }
            else if (dish._targetObject != null && dish._targetObject.transform != null)
            {
                currentDir = dish._targetObject.transform.position - dish.SensorPosition;
            }
            else
            {
                currentDir = mount.forward;
            }
            if (currentDir.sqrMagnitude < 1e-6f)
                currentDir = mount.forward;

            return Vector3.Angle(currentDir, toTarget);
        }

        private static bool CanDishIlluminateTarget(
            SensorSystemRadar dish,
            AmmunitionParameters ap,
            ObjectBase host,
            ObjectBase target,
            out float slewDeg)
        {
            slewDeg = 0f;
            if (dish == null || target == null || dish._radar?._rp == null || !dish.CanGuideAmmo(ap))
                return false;

            RadarParameters rp = dish._radar._rp;
            Vector3 sensorPos = dish.SensorPosition;
            Vector3 targetPos = target.transform.position;
            float dx = targetPos.x - sensorPos.x;
            float dz = targetPos.z - sensorPos.z;
            float horizDist = Mathf.Sqrt(dx * dx + dz * dz);

            if (horizDist < rp._minRange || horizDist > rp._maxRange)
                return false;

            float targetAlt = Mathf.Max(0f, target.VisibleAltitude);
            if (rp._maxAltitude > 0f && targetAlt > rp._maxAltitude)
                return false;

            if (host?.transform != null && dish._mountObject != null)
            {
                float restAngle = RestHorizontalAngleRef(dish);
                Vector3 refForward = Mathf.Abs(restAngle) > 0.01f
                    ? Quaternion.AngleAxis(restAngle, Vector3.up) * host.transform.forward
                    : host.transform.forward;
                if (!dish.IsObjectInFOV(sensorPos, refForward, targetPos))
                    return false;
            }

            float horizon = RadarCalculator.getRadarHorizon(
                sensorPos.y,
                targetAlt,
                visual: false,
                Utils.TerrainAltForHorizon(host, target));
            if (horizDist > horizon)
                return false;

            slewDeg = ComputeDishSlewAngleDeg(dish, target);
            return true;
        }

        private static HostState GetOrCreateHost(ObjectBase host, int hostId, SensorSystemRadar array)
        {
            if (!_hosts.TryGetValue(hostId, out HostState state))
            {
                state = _hostPool.Count > 0 ? _hostPool.Pop() : new HostState();
                state.Clear();
                state.Host = host;
                state.MidCourseArray = array;
                _hosts[hostId] = state;
            }
            else
            {
                state.Host = host;
                if (array != null)
                    state.MidCourseArray = array;
            }
            return state;
        }
    }
}
