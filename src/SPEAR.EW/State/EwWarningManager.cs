#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using HarmonyLib;
using SeaPower;
using SPEAR.CEC;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal struct MapWedgeSnapshot
    {
        internal double CenterLat;
        internal double CenterLon;
        internal float TrueDisplayBearingDeg;
        internal float HalfErrorDeg;
        internal WarningThreatState State;
        internal bool IsSelectedUnit;
    }

    internal struct RadarWarningSnapshot
    {
        internal SensorSystemRadar SourceRadar;
        internal int SourceId;
        internal WarningSourceKind SourceKind;
        internal WarningThreatState State;
        internal float TrueDisplayBearingDeg;
        internal float AngularResolutionDeg;
        internal Globals.Frequency Band;
        internal float Strength;
        internal double LastSeenTime;
        internal double ExpiresAt;
        internal int PlatformKey;
        internal string ReporterName;
    }

    internal struct TracklessWarningSnapshot
    {
        internal object SourceObject;
        internal int SourceId;
        internal WarningSourceKind SourceKind;
        internal WarningThreatState State;
        internal float TrueDisplayBearingDeg;
        internal float HalfErrorDeg;
        internal Globals.Frequency Band;
        internal float Strength;
        internal double LastSeenTime;
        internal double ExpiresAt;
        internal int PlatformKey;
        internal string ReporterName;
    }

    /// <summary>
    /// Unified player + AI RWR, passive ESM, and equipment-gated MAWS warning engine.
    /// Never calls Missile.IsGivingRWRWarning (recursion guard) and never calls
    /// EgBridge.IsTerminalIlluminationDue without checking EgBridge.IsActive first.
    /// </summary>
    internal static class EwWarningManager
    {
        internal const float TickIntervalSeconds = 0.30f;
        internal const int MaxTotalMapWedges = 96;
        internal const int MaxMapWedgesPerUnit = 6;

        private sealed class EmitterToken
        {
            internal readonly int Key;
            internal EmitterToken(int key) { Key = key; }
        }

        private sealed class WarningEntry
        {
            internal int EmitterKey;
            internal object SourceKey;
            internal ObjectBase EmitterUnit;
            internal SensorSystemRadar SourceRadar;
            internal Missile SourceMissile;
            internal WarningSourceKind SourceKind;
            internal WarningThreatState State;
            internal float UnityBearingDeg;
            internal float TrueDisplayBearingDeg;
            internal float HalfErrorDeg;
            internal float AngularResolutionDeg;
            internal Globals.Frequency Band;
            internal float Strength;
            internal double LastSeenTime;
            internal double ExpiresAt;
            internal double LastAlertTime = double.NegativeInfinity;
            internal WarningThreatState LastAlertState = WarningThreatState.None;
            internal ulong LastTickStamp;
        }

        private sealed class UnitWarningState
        {
            internal readonly List<WarningEntry> Entries = new(16);
            internal readonly Dictionary<int, WarningEntry> ByKey = new(16);
            internal readonly List<Missile> AssociatedMissiles = new(8);
            internal float BestAngularResolutionDeg = 25f;
            internal ReceiverTier BestTier = ReceiverTier.Analog;
            internal bool HasActiveRfReceiver;
            internal bool HasActiveMaws;
            internal double LastUpdatedTime = double.NegativeInfinity;
        }

        private struct ActiveRadarEmitter
        {
            internal SensorSystemRadar Radar;
            internal ObjectBase Host;
            internal Vector3 Position;
            internal GeoPosition GeoPos;
            internal Globals.Frequency Band;
            internal float BeamWidthDeg;
            internal float MaxRangeUnity;
            internal RadarEccmTier Tier;
            internal bool IsLpi;
            internal bool IsDatalinkGuidance;
            internal bool IsTargeting;
            internal bool IsGuiding;
            internal bool HasAssociatedTargets;
            internal bool UseMountForward;
            internal bool MountForwardIs3D;
            internal Vector3 MountForward;
            internal bool HasAnyRadioCommand;
            internal bool HasAnyHatwSarh;
            internal bool HasAnyTerminalDatalinkSarh;
        }

        private struct ActiveMissileEmitter
        {
            internal Missile Missile;
            internal ObjectBase Host;
            internal Vector3 Position;
            internal GeoPosition GeoPos;
            internal Vector3 Forward;
            internal ObjectBase LockedTarget;
            internal bool FlattenPitch;
            internal bool IsArhActive;
            internal bool IsMotorBurning;
            internal float ActiveRangeUnity;
            internal float NarrowFovDeg;
            internal float WideFovDeg;
            internal Globals.Frequency Band;
        }

        private static readonly AccessTools.FieldRef<VoiceMessage, bool> RefSimultaneousVoiceovers =
            CreateSimultaneousVoiceoversRef();
        private static readonly AccessTools.FieldRef<SensorSystem, SensorSystem.State> RefSensorState =
            CreateSensorStateRef();
        private static readonly Func<ObjectBase, Missile, bool> CallIgnoresMissile =
            CreateIgnoresMissileDelegate();

        private static AccessTools.FieldRef<VoiceMessage, bool> CreateSimultaneousVoiceoversRef()
        {
            try
            {
                return AccessTools.FieldRefAccess<VoiceMessage, bool>("_simultaneousVoiceovers");
            }
            catch
            {
                return null;
            }
        }

        private static Func<ObjectBase, Missile, bool> CreateIgnoresMissileDelegate()
        {
            try
            {
                MethodInfo mi = AccessTools.Method(typeof(ObjectBase), "IgnoresMissile", new[] { typeof(Missile) });
                return mi != null ? AccessTools.MethodDelegate<Func<ObjectBase, Missile, bool>>(mi, virtualCall: true) : null;
            }
            catch
            {
                return null;
            }
        }

        private static AccessTools.FieldRef<SensorSystem, SensorSystem.State> CreateSensorStateRef()
        {
            try
            {
                return AccessTools.FieldRefAccess<SensorSystem, SensorSystem.State>("_state");
            }
            catch
            {
                return null;
            }
        }

        private static bool IsSubmarineMastRunning(SensorSystem sensor)
        {
            if (sensor == null)
                return false;
            return RefSensorState != null && RefSensorState(sensor) == SensorSystem.State.Run;
        }

        private struct ActiveReceiverInfo
        {
            internal SensorSystemESM Sensor;
            internal uint EffectiveBandMask;
            internal float AngularResolutionDeg;
            internal ReceiverTier Tier;
            internal float OverHorizonMultiplier;
        }

        private static int _nextEmitterKey = 1;
        private static ConditionalWeakTable<object, EmitterToken> _emitterTokens = new();
        private static ConditionalWeakTable<ObjectBase, UnitWarningState> _unitStates = new();
        private static readonly List<ObjectBase> _playerUnits = new(64);
        private static readonly List<ActiveRadarEmitter> _activeRadars = new(128);
        private static readonly List<ActiveMissileEmitter> _activeMissiles = new(128);
        private static readonly List<ActiveReceiverInfo> _activeReceivers = new(8);
        private static readonly List<WarningEntry> _wedgeScratch = new(16);
        private static readonly Dictionary<Globals.Frequency, float> _receptionCache = new(16);
        private static readonly List<ObjectBase> _radarTargetScratch = new(8);

        private static double _lastTickMissionTime = double.NegativeInfinity;
        private static double _lastTickUnscaledTime = double.NegativeInfinity;
        private static double _lastCrossUnitLockVoiceTime = double.NegativeInfinity;
        private static ulong _tickStamp;
        private static uint _dataVersion;
        private static bool _hasAnyPlayerPulsing;
        private static bool _isSyncingNativeFields;

        internal static bool HasAnyActivePulsingWedge => _hasAnyPlayerPulsing;
        internal static uint DataVersion => _dataVersion;

        internal static void ResetMission()
        {
            _emitterTokens = new();
            _unitStates = new();
            _playerUnits.Clear();
            _activeRadars.Clear();
            _activeMissiles.Clear();
            _activeReceivers.Clear();
            _wedgeScratch.Clear();
            _receptionCache.Clear();
            _radarTargetScratch.Clear();
            _nextEmitterKey = 1;
            _lastTickMissionTime = double.NegativeInfinity;
            _lastTickUnscaledTime = double.NegativeInfinity;
            _lastCrossUnitLockVoiceTime = double.NegativeInfinity;
            _tickStamp = 0;
            unchecked { _dataVersion++; }
            _hasAnyPlayerPulsing = false;
            _isSyncingNativeFields = false;
            MawsEquipmentResolver.ResetMission();
        }

        internal static void Tick(double missionTime, double unscaledTime)
        {
            if (!EwConfig.EnableMod)
                return;

            ObjectsManager om = Singleton<ObjectsManager>.Instance;
            if (om == null || om._listOfAllObjects == null)
                return;

            if (missionTime < _lastTickMissionTime - 0.5)
                ResetMission();

            if (!double.IsNegativeInfinity(_lastTickUnscaledTime) &&
                unscaledTime >= _lastTickUnscaledTime &&
                unscaledTime - _lastTickUnscaledTime < TickIntervalSeconds)
            {
                return;
            }

            _lastTickMissionTime = missionTime;
            _lastTickUnscaledTime = unscaledTime;
            _tickStamp++;

            long timeWindow = WarningPhysicsMath.ComputeTimeWindow(missionTime);
            CollectActiveEmitters(om._listOfAllObjects);

            _playerUnits.Clear();
            bool anyPulsing = false;
            List<ObjectBase> all = om._listOfAllObjects;
            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase unit = all[i];
                if (unit == null || unit.IsDestroyed || !unit.isUnit() || unit._obp == null)
                    continue;
                if (unit._obp._unitRoles != null &&
                    (unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                     unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)))
                    continue;

                if (unit.IsPlayerObject)
                    _playerUnits.Add(unit);

                bool unitHasPulsing = EvaluateUnit(unit, missionTime, timeWindow);
                if (unit.IsPlayerObject && unitHasPulsing)
                    anyPulsing = true;
            }

            _hasAnyPlayerPulsing = anyPulsing;
            unchecked { _dataVersion++; }
        }

        private static void CollectActiveEmitters(List<ObjectBase> allObjects)
        {
            _activeRadars.Clear();
            _activeMissiles.Clear();

            bool egActive = EgBridge.IsActive;

            for (int i = 0; i < allObjects.Count; i++)
            {
                ObjectBase obj = allObjects[i];
                if (obj == null || obj.IsDestroyed || !obj._hasControl)
                    continue;

                if (obj is Missile m)
                {
                    if (m._ap == null)
                        continue;

                    // Do NOT skip m.ConnectionLostForever.Value here: LocalTerminalOnly=True missiles (e.g. AIM-120D3)
                    // sever the launcher datalink upon entering TerminalApproach (Missile.cs:925-931) while continuing
                    // autonomous terminal homing on their own active seeker and/or burning motor plume.
                    SeekerBase seeker = m._seeker;
                    bool isArhActive = seeker != null &&
                                       seeker._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming &&
                                       seeker.isActive() &&
                                       !m._seekerMalfunction.Value;
                    bool motorBurning = m.IsMotorBurning;

                    // Include all alive non-lost missiles so dual-band EODAS/IRST can detect post-burnout glide
                    // as well as boosting plumes and active ARH seekers (including BOL / null CurrentIntendedTargetObject).
                    bool flattenPitch = m._poppingUp || m._hasPoppedUp;
                    ObjectBase lockedTarget = isArhActive ? seeker._lockedOnTarget : null;
                    _activeMissiles.Add(new ActiveMissileEmitter
                    {
                        Missile = m,
                        Host = m,
                        Position = m.transform.position,
                        GeoPos = m._geoPosition,
                        Forward = m.transform.forward,
                        LockedTarget = lockedTarget,
                        FlattenPitch = flattenPitch,
                        IsArhActive = isArhActive,
                        IsMotorBurning = motorBurning,
                        ActiveRangeUnity = Math.Max(m._ap._seekerActiveRange, 10f),
                        NarrowFovDeg = m._ap._narrowSeekerFOV,
                        WideFovDeg = m._ap._wideSeekerFOV,
                        Band = m._ap._frequency
                    });
                    continue;
                }

                if (!obj.isUnit() || obj._obp == null)
                    continue;

                AddActiveRadarsFromList(obj, obj._obp._searchRadarSystems, isTargetingList: false, egActive);
                AddActiveRadarsFromList(obj, obj._obp._targetingRadarSystems, isTargetingList: true, egActive);
            }
        }

        private static void AddActiveRadarsFromList(ObjectBase host, List<SensorSystemRadar> radars, bool isTargetingList, bool egActive)
        {
            if (radars == null)
                return;

            for (int i = 0; i < radars.Count; i++)
            {
                SensorSystemRadar r = radars[i];
                if (r == null || r.IsDestroyed || r.Inoperable.Value || !r.IsOn.Value || r._radar?._rp == null)
                    continue;
                if (host is Submarine && r._isSubmarineSensor && !IsSubmarineMastRunning(r))
                    continue;

                RadarParameters rp = r._radar._rp;
                if (rp._maxRange <= 0f)
                    continue;

                bool isTargeting = isTargetingList || r._type == SensorSystemRadar.RadarType.Targeting;
                bool isDatalinkGuidance = r._isDatalinkGuidance
                    || (!egActive && AegisTimeShareManager.IsActiveAegisMidCourseRadar(r));
                CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, isTargeting);
                RadarEccmTier tier = meta != null ? meta.Profile.Tier : RadarEccmTier.Monopulse;
                bool isLpi = meta != null &&
                             EwUnitStateManager.GetEffectiveRadarMode(host, r, in meta.Profile) == RadarEnergyMode.Lpi;

                bool hasRadioCmd = false;
                bool hasHatwSarh = false;
                bool hasTerminalDatalinkSarh = false;

                if (!isDatalinkGuidance && r._associatedWeapons != null)
                {
                    for (int w = 0; w < r._associatedWeapons.Count; w++)
                    {
                        if (r._associatedWeapons[w] is not Missile wm || wm.IsDestroyed || wm._ap == null)
                            continue;
                        if (wm.ConnectionLost.Value || wm.ConnectionLostForever.Value)
                            continue;

                        var mcc = wm._ap._midCourseCorrection;
                        if (mcc != null && mcc.IsRadioCommand)
                        {
                            hasRadioCmd = true;
                        }
                        else if (wm._seeker != null &&
                                 wm._seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
                        {
                            if (mcc == null || !mcc.IsDatalink)
                            {
                                hasHatwSarh = true;
                            }
                            else
                            {
                                // Critical invariant: guard EgBridge.IsTerminalIlluminationDue with EgBridge.IsActive.
                                // When native own-ship Aegis CW time-sharing owns this missile, fire LAUNCH warning
                                // as soon as the SPG-62 dish settles onto the target (even before TerminalApproachDist)
                                // and suppress it while still mid-course or slewing.
                                bool terminalDue = egActive
                                    ? EgBridge.IsTerminalIlluminationDue(wm)
                                    : (AegisTimeShareManager.IsManagedMissile(wm)
                                        ? AegisTimeShareManager.IsActivelyIlluminating(wm)
                                        : wm.getFlightStage() == WeaponBase.FlightStage.TerminalApproach);
                                if (terminalDue)
                                    hasTerminalDatalinkSarh = true;
                            }
                        }
                    }
                }

                int targetCount = r._associatedTargets != null ? r._associatedTargets.Count : 0;
                bool useMountForward = isTargeting &&
                                       r._type == SensorSystemRadar.RadarType.Targeting &&
                                       !isDatalinkGuidance &&
                                       targetCount <= 1 &&
                                       r._mountObject != null;
                bool mountIs3D = useMountForward && r._sensorObject != null;
                Vector3 mountFwd = useMountForward
                    ? (mountIs3D ? r._sensorObject.transform.forward : r._mountObject.transform.forward)
                    : Vector3.forward;

                _activeRadars.Add(new ActiveRadarEmitter
                {
                    Radar = r,
                    Host = host,
                    Position = r.SensorPosition,
                    GeoPos = host._geoPosition,
                    Band = rp._frequency,
                    BeamWidthDeg = rp._beamWidth > 0f ? rp._beamWidth : 2.0f,
                    MaxRangeUnity = rp._maxRange,
                    Tier = tier,
                    IsLpi = isLpi,
                    IsDatalinkGuidance = isDatalinkGuidance,
                    IsTargeting = isTargeting,
                    IsGuiding = r._isGuiding,
                    HasAssociatedTargets = targetCount > 0,
                    UseMountForward = useMountForward,
                    MountForwardIs3D = mountIs3D,
                    MountForward = mountFwd,
                    HasAnyRadioCommand = hasRadioCmd,
                    HasAnyHatwSarh = hasHatwSarh,
                    HasAnyTerminalDatalinkSarh = hasTerminalDatalinkSarh
                });
            }
        }

        private static bool EvaluateUnit(ObjectBase unit, double missionTime, long timeWindow)
        {
            _activeReceivers.Clear();
            _receptionCache.Clear();

            float bestResolution = 25f;
            float bestHorizonMult = 1f;
            ReceiverTier bestTier = ReceiverTier.Analog;
            float sensorHeight = unit.transform.position.y;
            bool isSub = unit is Submarine;
            bool isSubmerged = isSub && unit.isSubmerged();

            List<SensorSystemESM> esmList = unit._obp._esmSystems;
            if (esmList != null)
            {
                for (int i = 0; i < esmList.Count; i++)
                {
                    SensorSystemESM s = esmList[i];
                    if (s == null || s.IsDestroyed || s.Inoperable.Value || !s.IsOn.Value || s._esm?._ep == null)
                        continue;
                    if (s._esm._ep._isTargeting)
                        continue;
                    // Do not use IsSensorEffectivelyOn; require raised submarine mast (State.Run).
                    if (isSub && ((s._isSubmarineSensor && !IsSubmarineMastRunning(s)) || (isSubmerged && !s._isSubmarineSensor)))
                        continue;

                    ESMParameters ep = s._esm._ep;
                    ReceiverTier tier = EwTableDatabase.ReceiverProfile(ep._systemName, unit._obp._objectIniName);
                    float res = ep._angularResolutionDegrees > 0f ? ep._angularResolutionDegrees : 25f;
                    uint bandMask = 0u;
                    List<Globals.Frequency> freqs = ep._frequencies;
                    if (freqs != null)
                    {
                        for (int f = 0; f < freqs.Count; f++)
                            bandMask |= (uint)freqs[f];
                    }
                    if (WarningPhysicsMath.IsGenericPlaceholderRwr(ep._systemName))
                        bandMask |= WarningPhysicsMath.GenericPlaceholderBandMask;

                    _activeReceivers.Add(new ActiveReceiverInfo
                    {
                        Sensor = s,
                        EffectiveBandMask = bandMask,
                        AngularResolutionDeg = res,
                        Tier = tier,
                        OverHorizonMultiplier = ep._overHorizonMultiplier
                    });
                    if (_activeReceivers.Count == 1 || res < bestResolution)
                    {
                        bestResolution = res;
                        sensorHeight = s.SensorPosition.y;
                    }
                    if (tier > bestTier)
                        bestTier = tier;
                    if (ep._overHorizonMultiplier > bestHorizonMult)
                        bestHorizonMult = ep._overHorizonMultiplier;
                }
            }

            bool hasActiveMaws = MawsEquipmentResolver.TryGetActiveMaws(unit, out bool hasDualBandMaws);
            bool hasActiveRf = _activeReceivers.Count > 0;

            if (!hasActiveRf && !hasActiveMaws)
            {
                if (_unitStates.TryGetValue(unit, out UnitWarningState emptyState))
                {
                    emptyState.HasActiveRfReceiver = false;
                    emptyState.HasActiveMaws = false;
                    PruneExpired(emptyState, missionTime);
                    SyncNativeFields(unit, emptyState);
                }
                return false;
            }

            UnitWarningState state = _unitStates.GetValue(unit, static _ => new UnitWarningState());
            state.HasActiveRfReceiver = hasActiveRf;
            state.HasActiveMaws = hasActiveMaws;
            state.BestAngularResolutionDeg = bestResolution;
            state.BestTier = bestTier;
            state.LastUpdatedTime = missionTime;

            Vector3 unitPos = unit.transform.position;
            GeoPosition unitGeo = unit._geoPosition;
            UnitSensorCache losCache = Singleton<UnitSensorCache>.Instance;

            // 1. Evaluate hostile radar illumination & command beams.
            if (hasActiveRf)
            {
                for (int i = 0; i < _activeRadars.Count; i++)
                {
                    ActiveRadarEmitter em = _activeRadars[i];
                    if (em.Host == null || em.Host == unit || em.Host._taskforce == unit._taskforce)
                        continue;

                    // Cheap filters first: band coverage -> reception -> range -> beam angle -> cached LOS.
                    if (!AnyReceiverCoversBand(em.Band, out float rxRes, out ReceiverTier rxTier, out float rxHorizon))
                        continue;

                    if (!TryGetReception(unit, rxTier, em.Band, out float reception) || reception <= 0.08f)
                        continue;

                    Vector3 delta = unitPos - em.Position;
                    float distUnity = delta.magnitude;
                    float maxEsmRange = em.MaxRangeUnity * 1.45f;
                    if (distUnity > maxEsmRange || distUnity < 0.01f)
                        continue;

                    float rangeNm = distUnity / WarningPhysicsMath.UnityPerNmi;
                    Vector3 dirToVictim = delta / distUnity;
                    bool isAssignedToUnit = em.Radar._associatedTargets != null && em.Radar._associatedTargets.Contains(unit);
                    bool hasAnyActiveMissile = !em.IsDatalinkGuidance &&
                                               (em.HasAnyRadioCommand || em.HasAnyHatwSarh || em.HasAnyTerminalDatalinkSarh);

                    // Idle single-dish targeting illuminators (e.g. parked SPG-62) do not sweep or radiate.
                    if (em.IsTargeting && !em.IsGuiding && !em.HasAssociatedTargets && !hasAnyActiveMissile)
                        continue;

                    bool isTargetingOwn = isAssignedToUnit && em.IsGuiding;
                    bool inRadioCmdBeam = false;
                    bool inHatwBeam = false;
                    bool inTerminalDlBeam = false;
                    bool inLockBeam = false;

                    bool withinFov;
                    if (em.UseMountForward)
                    {
                        float offAxis = em.MountForwardIs3D
                            ? Vector3.Angle(em.MountForward, dirToVictim)
                            : Vector3.Angle(new Vector3(em.MountForward.x, 0f, em.MountForward.z),
                                            new Vector3(dirToVictim.x, 0f, dirToVictim.z));
                        withinFov = WarningPhysicsMath.EvaluateRadarIlluminationAngle(isTargetingOwn, offAxis, em.BeamWidthDeg, rangeNm);
                        if (withinFov)
                        {
                            inLockBeam = em.IsGuiding && em.HasAssociatedTargets;
                            if (hasAnyActiveMissile)
                                EvaluateWeaponBeamsOnVictim(in em, unit, dirToVictim, rangeNm, out inRadioCmdBeam, out inHatwBeam, out inTerminalDlBeam);
                        }
                    }
                    else
                    {
                        withinFov = IsWithinRadarFovArc(em.Radar, unitPos);
                        if (withinFov)
                        {
                            // For DirectedSearch/Search radars (e.g. APG-65, Fan Song) that ALSO guide missiles or lock targets,
                            // gate LOCK/LAUNCH strictly to each guided target's narrow beam cone — NEVER the wide search FOV!
                            if (hasAnyActiveMissile)
                                EvaluateWeaponBeamsOnVictim(in em, unit, dirToVictim, rangeNm, out inRadioCmdBeam, out inHatwBeam, out inTerminalDlBeam);

                            if (em.IsTargeting || (em.IsGuiding && em.HasAssociatedTargets))
                                inLockBeam = IsWithinAnyGuidedTargetCone(em, unit, unitPos, dirToVictim, rangeNm, isTargetingOwn);

                            // Pure targeting radars without an illuminated/locked beam do not show as Search.
                            if (em.IsTargeting && !inLockBeam && !inRadioCmdBeam && !inHatwBeam && !inTerminalDlBeam)
                                withinFov = false;
                        }
                    }

                    if (!withinFov)
                        continue;

                    if (losCache != null)
                    {
                        LineOfSightResult los = losCache.UnitsHaveRadarlLOS(unit, em.Host, sensorHeight, distUnity, rxHorizon);
                        if (!los._isValid || !los._withinHorizon || !los._los)
                            continue;
                    }

                    WarningThreatState threat = WarningPhysicsMath.ClassifyRadarWarningState(
                        em.IsDatalinkGuidance,
                        em.IsTargeting || (inLockBeam && !em.IsDatalinkGuidance),
                        inLockBeam || inRadioCmdBeam || inHatwBeam || inTerminalDlBeam,
                        inLockBeam || inRadioCmdBeam || inHatwBeam || inTerminalDlBeam,
                        inRadioCmdBeam,
                        inHatwBeam,
                        inTerminalDlBeam,
                        isAssignedToUnit,
                        rxTier,
                        em.Tier,
                        em.IsLpi);
                    if (threat == WarningThreatState.None)
                        continue;

                    WarningSourceKind sourceKind = inRadioCmdBeam && threat == WarningThreatState.Launch
                        ? WarningSourceKind.CommandBeam
                        : WarningSourceKind.Radar;

                    float unityBrg = unitGeo.HeadingRangeMeters(em.GeoPos).heading;
                    float trueBrg = EwUnitStateManager.UnityYawToDisplayTrueBearing(unityBrg, unitGeo);
                    int emitterKey = GetEmitterKey(em.Radar);
                    float qBrg = WarningPhysicsMath.QuantizeBearing(trueBrg, rxRes, rxTier, emitterKey, timeWindow, out float halfErr);
                    float strength = Mathf.Clamp01(reception * (1.15f - distUnity / Math.Max(maxEsmRange, 1f)));

                    double hold = threat >= WarningThreatState.Lock
                        ? WarningPhysicsMath.WarningHoldSeconds
                        : WarningPhysicsMath.SearchHoldSeconds;

                    UpsertEntry(unit, state, emitterKey, em.Radar, em.Host, em.Radar, null, sourceKind, threat,
                        unityBrg, qBrg, halfErr, rxRes, em.Band, strength, missionTime, missionTime + hold,
                        dispatchAlert: unit.IsPlayerObject);
                }
            }

            // 2. Evaluate hostile missiles (active ARH Pitbull + equipment-gated MAWS IR/UV plume).
            float maxPlumeNm = hasDualBandMaws
                ? WarningPhysicsMath.DefaultDualBandPlumeRangeNm
                : WarningPhysicsMath.DefaultPlumeRangeNm;
            float maxGlideNm = hasDualBandMaws ? WarningPhysicsMath.DefaultDualBandGlideRangeNm : 0f;

            float maxMawsCheckU = Math.Max(maxPlumeNm, maxGlideNm) * WarningPhysicsMath.UnityPerNmi;

            for (int i = 0; i < _activeMissiles.Count; i++)
            {
                ActiveMissileEmitter me = _activeMissiles[i];
                if (me.Missile == null || me.Missile.IsDestroyed || me.Missile._taskforce == unit._taskforce)
                    continue;

                bool canCheckArh = hasActiveRf && me.IsArhActive;
                if (!hasActiveMaws && !canCheckArh)
                    continue;

                float maxCheckU = hasActiveMaws ? maxMawsCheckU : 0f;
                if (canCheckArh)
                {
                    float arhMaxU = Math.Max(me.ActiveRangeUnity * 1.35f, 150f);
                    if (arhMaxU > maxCheckU)
                        maxCheckU = arhMaxU;
                }

                Vector3 delta = unitPos - me.Position;
                float distSq = delta.sqrMagnitude;
                if (distSq < 1e-4f || distSq > maxCheckU * maxCheckU)
                    continue;
                float distUnity = Mathf.Sqrt(distSq);
                float rangeNm = distUnity / WarningPhysicsMath.UnityPerNmi;

                bool checkedLos = false;
                bool hasLos = false;

                // 2a. Active ARH seeker Pitbull (independent of CurrentIntendedTargetObject for BOL shots).
                if (hasActiveRf && me.IsArhActive && distUnity <= Math.Max(me.ActiveRangeUnity * 1.35f, 150f))
                {
                    if (AnyReceiverCoversBand(me.Band, out float rxRes, out ReceiverTier rxTier, out float rxHorizon) &&
                        TryGetReception(unit, rxTier, me.Band, out float reception) && reception > 0.08f)
                    {
                        // When locked, an AESA/gimbaled ARH seeker steers its beam at LockedTarget — not the fuselage forward axis
                        // (e.g. AIM-260 tracking 30+ deg off-boresight during lead pursuit or high-G turn).
                        bool inSeekerBeam = false;
                        if (me.LockedTarget != null && !me.LockedTarget.IsDestroyed)
                        {
                            if (me.LockedTarget == unit)
                            {
                                inSeekerBeam = true;
                            }
                            else
                            {
                                Vector3 beamDir = me.LockedTarget.transform.position - me.Position;
                                Vector3 toUnit = delta / distUnity;
                                if (me.FlattenPitch)
                                {
                                    beamDir.y = 0f;
                                    toUnit.y = 0f;
                                }
                                if (beamDir.sqrMagnitude > 1e-5f && toUnit.sqrMagnitude > 1e-5f)
                                {
                                    float offAxis = Vector3.Angle(beamDir, toUnit);
                                    inSeekerBeam = WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(true, me.NarrowFovDeg, me.WideFovDeg, offAxis);
                                }
                            }
                        }
                        else
                        {
                            Vector3 seekerFwd = me.Forward;
                            Vector3 toUnit = delta / distUnity;
                            if (me.FlattenPitch)
                            {
                                seekerFwd.y = 0f;
                                toUnit.y = 0f;
                            }
                            if (seekerFwd.sqrMagnitude > 1e-5f && toUnit.sqrMagnitude > 1e-5f)
                            {
                                float offAxis = Vector3.Angle(seekerFwd, toUnit);
                                inSeekerBeam = WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(false, me.NarrowFovDeg, me.WideFovDeg, offAxis);
                            }
                        }

                        if (inSeekerBeam)
                        {
                                if (losCache != null)
                                {
                                    LineOfSightResult los = losCache.UnitsHaveRadarlLOS(unit, me.Missile, sensorHeight, distUnity, rxHorizon);
                                    checkedLos = true;
                                    hasLos = los._isValid && los._withinHorizon && los._los;
                                }
                                else
                                {
                                    checkedLos = true;
                                    hasLos = true;
                                }

                                if (hasLos)
                                {
                                    float unityBrg = unitGeo.HeadingRangeMeters(me.GeoPos).heading;
                                    float trueBrg = EwUnitStateManager.UnityYawToDisplayTrueBearing(unityBrg, unitGeo);
                                    int mKey = GetEmitterKey(me.Missile);
                                    float qBrg = WarningPhysicsMath.QuantizeBearing(trueBrg, rxRes, rxTier, mKey, timeWindow, out float halfErr);
                                    float strength = Mathf.Clamp01(reception * (1.2f - distUnity / Math.Max(me.ActiveRangeUnity * 1.35f, 150f)));

                                    UpsertEntry(unit, state, mKey, me.Missile, me.Missile, null, me.Missile,
                                        WarningSourceKind.ActiveSeeker, WarningThreatState.Pitbull,
                                        unityBrg, qBrg, halfErr, rxRes, me.Band, strength,
                                        missionTime, missionTime + WarningPhysicsMath.WarningHoldSeconds,
                                        dispatchAlert: unit.IsPlayerObject);
                                    continue;
                                }
                        }
                    }
                }

                // 2b. Equipment-gated passive IR/UV MAWS plume detection.
                if (hasActiveMaws && rangeNm <= Math.Max(maxPlumeNm, maxGlideNm))
                {
                    if (!checkedLos)
                    {
                        if (losCache != null)
                        {
                            LineOfSightResult los = losCache.UnitsHaveRadarlLOS(unit, me.Missile, sensorHeight, distUnity, 1.0f);
                            hasLos = los._isValid && los._withinHorizon && los._los;
                        }
                        else
                        {
                            hasLos = true;
                        }
                    }

                    if (WarningPhysicsMath.EvaluateMawsDetection(true, me.IsMotorBurning, hasDualBandMaws, rangeNm, maxPlumeNm, maxGlideNm, hasLos))
                    {
                        float unityBrg = unitGeo.HeadingRangeMeters(me.GeoPos).heading;
                        float trueBrg = EwUnitStateManager.UnityYawToDisplayTrueBearing(unityBrg, unitGeo);
                        int mKey = GetEmitterKey(me.Missile);
                        float mawsRes = 25f;
                        float qBrg = WarningPhysicsMath.QuantizeBearing(trueBrg, mawsRes, ReceiverTier.EarlyDigital, mKey, timeWindow, out float halfErr);
                        float maxR = me.IsMotorBurning ? maxPlumeNm : maxGlideNm;
                        float strength = Mathf.Clamp01(1.1f - rangeNm / Math.Max(maxR, 1f));

                        UpsertEntry(unit, state, mKey, me.Missile, me.Missile, null, me.Missile,
                            WarningSourceKind.MawsPlume, WarningThreatState.MawsPlume,
                            unityBrg, qBrg, halfErr, mawsRes, Globals.Frequency.Undefined, strength,
                            missionTime, missionTime + WarningPhysicsMath.WarningHoldSeconds,
                            dispatchAlert: unit.IsPlayerObject);
                    }
                }
            }

            PruneExpired(state, missionTime);
            SyncNativeFields(unit, state);

            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningThreatState st = state.Entries[i].State;
                if (st == WarningThreatState.Launch || st == WarningThreatState.Pitbull || st == WarningThreatState.MawsPlume)
                    return true;
            }
            return false;
        }

        private static void EvaluateWeaponBeamsOnVictim(
            in ActiveRadarEmitter em,
            ObjectBase victim,
            Vector3 dirToVictim,
            float rangeNm,
            out bool inRadioCmdBeam,
            out bool inHatwBeam,
            out bool inTerminalDlBeam)
        {
            inRadioCmdBeam = false;
            inHatwBeam = false;
            inTerminalDlBeam = false;

            if (em.IsDatalinkGuidance || em.Radar?._associatedWeapons == null)
                return;

            bool egActive = EgBridge.IsActive;
            List<ObjectBase> weapons = em.Radar._associatedWeapons;
            for (int w = 0; w < weapons.Count; w++)
            {
                if (weapons[w] is not Missile wm || wm.IsDestroyed || wm._ap == null)
                    continue;
                if (wm.ConnectionLost.Value || wm.ConnectionLostForever.Value)
                    continue;

                ObjectBase wt = wm.CurrentIntendedTargetObject ?? wm.CurrentTarget ?? em.Radar._targetObject;
                if (wt == null || wt.IsDestroyed)
                    continue;

                bool inThisBeam;
                if (wt == victim)
                {
                    inThisBeam = true;
                }
                else
                {
                    Vector3 toTarget = wt.transform.position - em.Position;
                    if (toTarget.sqrMagnitude < 1e-4f)
                        continue;
                    float offAxis = Vector3.Angle(toTarget, dirToVictim);
                    inThisBeam = WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, offAxis, em.BeamWidthDeg, rangeNm);
                }

                if (!inThisBeam)
                    continue;

                var mcc = wm._ap._midCourseCorrection;
                if (mcc != null && mcc.IsRadioCommand)
                {
                    inRadioCmdBeam = true;
                }
                else if (wm._seeker != null &&
                         wm._seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
                {
                    if (mcc == null || !mcc.IsDatalink)
                    {
                        inHatwBeam = true;
                    }
                    else
                    {
                        bool terminalDue = egActive
                            ? EgBridge.IsTerminalIlluminationDue(wm)
                            : (AegisTimeShareManager.IsManagedMissile(wm)
                                ? AegisTimeShareManager.IsActivelyIlluminating(wm)
                                : wm.getFlightStage() == WeaponBase.FlightStage.TerminalApproach);
                        if (terminalDue)
                            inTerminalDlBeam = true;
                    }
                }
            }
        }

        private static bool IsWithinAnyGuidedTargetCone(
            in ActiveRadarEmitter em,
            ObjectBase victim,
            Vector3 victimPos,
            Vector3 dirToVictim,
            float rangeNm,
            bool isTargetingOwn)
        {
            List<ObjectBase> targets = em.Radar._associatedTargets;
            if (targets == null || targets.Count == 0)
                return false;

            if (!IsWithinRadarFovArc(em.Radar, victimPos))
                return false;

            for (int i = 0; i < targets.Count; i++)
            {
                ObjectBase t = targets[i];
                if (t == null || t.IsDestroyed)
                    continue;
                if (t == victim)
                    return true;

                Vector3 toTarget = t.transform.position - em.Position;
                if (toTarget.sqrMagnitude < 1e-4f)
                    continue;
                float offAxis = Vector3.Angle(toTarget, dirToVictim);
                if (WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, offAxis, em.BeamWidthDeg, rangeNm))
                    return true;
            }

            return isTargetingOwn;
        }

        private static bool IsWithinRadarFovArc(SensorSystemRadar radar, Vector3 targetPos)
        {
            if (radar == null || radar._mountObject == null)
                return true;

            float hx = radar._horizontalViewArc.x;
            float hy = radar._horizontalViewArc.y;
            if (hx <= -179f && hy >= 179f)
                return true;

            Vector3 local = radar._mountObject.transform.InverseTransformDirection(targetPos - radar.SensorPosition);
            float az = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            return az >= hx - 5f && az <= hy + 5f;
        }

        private static bool AnyReceiverCoversBand(
            Globals.Frequency band,
            out float bestRes,
            out ReceiverTier bestTier,
            out float bestHorizon)
        {
            bool found = false;
            bestRes = 180f;
            bestTier = ReceiverTier.Analog;
            bestHorizon = 1f;

            for (int i = 0; i < _activeReceivers.Count; i++)
            {
                ActiveReceiverInfo rx = _activeReceivers[i];
                if (!WarningPhysicsMath.EvaluateBandCoverage(band, rx.EffectiveBandMask, isGenericPlaceholder: false))
                    continue;

                if (!found || rx.AngularResolutionDeg < bestRes)
                {
                    bestRes = rx.AngularResolutionDeg;
                    found = true;
                }
                if (rx.Tier > bestTier)
                    bestTier = rx.Tier;
                if (rx.OverHorizonMultiplier > bestHorizon)
                    bestHorizon = rx.OverHorizonMultiplier;
            }

            return found;
        }

        private static bool TryGetReception(ObjectBase unit, ReceiverTier tier, Globals.Frequency band, out float reception)
        {
            if (!_receptionCache.TryGetValue(band, out reception))
            {
                reception = EwReceiverModel.Reception(unit, tier, band);
                _receptionCache[band] = reception;
            }
            return true;
        }

        private static void UpsertEntry(
            ObjectBase victim,
            UnitWarningState state,
            int emitterKey,
            object sourceKey,
            ObjectBase emitterUnit,
            SensorSystemRadar sourceRadar,
            Missile sourceMissile,
            WarningSourceKind sourceKind,
            WarningThreatState newState,
            float unityBrg,
            float trueDisplayBrg,
            float halfErrorDeg,
            float angularResolutionDeg,
            Globals.Frequency band,
            float strength,
            double now,
            double expiresAt,
            bool dispatchAlert)
        {
            if (!state.ByKey.TryGetValue(emitterKey, out WarningEntry entry))
            {
                entry = new WarningEntry
                {
                    EmitterKey = emitterKey,
                    SourceKey = sourceKey
                };
                state.ByKey[emitterKey] = entry;
                state.Entries.Add(entry);
            }
            else if (entry.LastTickStamp == _tickStamp && WarningPhysicsMath.DisplayPriority(entry.State) > WarningPhysicsMath.DisplayPriority(newState))
            {
                return;
            }

            entry.EmitterUnit = emitterUnit;
            entry.SourceRadar = sourceRadar;
            entry.SourceMissile = sourceMissile;
            entry.SourceKind = sourceKind;
            entry.State = newState;
            entry.UnityBearingDeg = unityBrg;
            entry.TrueDisplayBearingDeg = trueDisplayBrg;
            entry.HalfErrorDeg = halfErrorDeg;
            entry.AngularResolutionDeg = angularResolutionDeg;
            entry.Band = band;
            entry.Strength = strength;
            entry.LastSeenTime = now;
            entry.ExpiresAt = expiresAt;
            entry.LastTickStamp = _tickStamp;

            if (dispatchAlert && WarningPhysicsMath.IsActionableAlert(newState))
            {
                float cooldown = newState == WarningThreatState.Lock
                    ? WarningPhysicsMath.DefaultLockAlertCooldownSeconds
                    : WarningPhysicsMath.DefaultLaunchAlertCooldownSeconds;
                if (WarningPhysicsMath.ShouldFireAlert(now, entry.LastAlertTime, entry.LastAlertState, newState, cooldown))
                {
                    entry.LastAlertTime = now;
                    entry.LastAlertState = newState;
                    DispatchPlayerAlert(victim, entry, now);
                }
            }
        }

        private static void DispatchPlayerAlert(ObjectBase victim, WarningEntry entry, double now)
        {
            if (victim == null || victim.IsDestroyed || !victim.IsPlayerObject)
                return;

            string bearingText = WarningPhysicsMath.FormatSectorBearing(entry.TrueDisplayBearingDeg, entry.AngularResolutionDeg);
            int voiceBearing = WarningPhysicsMath.RoundBearingForDisplay(entry.TrueDisplayBearingDeg, entry.AngularResolutionDeg);

            string alertText;
            string voiceKey;
            bool includeVoiceBearing = true;
            switch (entry.State)
            {
                case WarningThreatState.Lock:
                    string template = Singleton<LanguageResourceHandler>.Instance?.getText("OrderLog", "TargetedByRadar");
                    alertText = !string.IsNullOrEmpty(template) && template.Contains("${Bearing}")
                        ? template.Replace("${Bearing}", bearingText)
                        : $"Emergency Racket, bearing {bearingText}!";
                    voiceKey = "TargetedByRadar";
                    break;
                case WarningThreatState.Launch:
                    alertText = $"Missile launch (illumination), bearing {bearingText}!";
                    voiceKey = victim is Aircraft || victim is Helicopter ? "MissileIncoming_Sam" : "MissileIncoming_Surface";
                    includeVoiceBearing = victim is Vessel;
                    break;
                case WarningThreatState.Pitbull:
                    alertText = $"Active seeker (Pitbull), bearing {bearingText}!";
                    voiceKey = victim is Aircraft || victim is Helicopter ? "MissileIncoming" : "MissileIncoming_Surface";
                    includeVoiceBearing = victim is Vessel;
                    break;
                case WarningThreatState.MawsPlume:
                    alertText = $"Missile launch (MAWS plume), bearing {bearingText}!";
                    voiceKey = victim is Aircraft || victim is Helicopter ? "MissileIncoming_Sam" : "MissileIncoming_Surface";
                    includeVoiceBearing = victim is Vessel;
                    break;
                default:
                    return;
            }

            try
            {
                Globals._mainGameViewModel?.RaiseAlert(victim, alertText);
            }
            catch
            {
            }

            if (!EwConfig.EnableNativeWarningVoice)
                return;

            OptionsManager opts = Singleton<OptionsManager>.Instance;
            VoiceMessage vm = Singleton<VoiceMessage>.Instance;
            if (opts == null || vm == null || !opts.ContactVO)
                return;

            bool simultaneous = false;
            try
            {
                if (RefSimultaneousVoiceovers != null)
                    simultaneous = RefSimultaneousVoiceovers(vm);
            }
            catch
            {
            }

            if (!WarningPhysicsMath.ShouldPlayVoice(now, _lastCrossUnitLockVoiceTime, entry.State, simultaneous))
                return;

            if (entry.State == WarningThreatState.Lock)
                _lastCrossUnitLockVoiceTime = now;

            try
            {
                if (includeVoiceBearing)
                    vm.PlayVoiceSequence(voiceKey, victim, voiceBearing);
                else
                    vm.PlayVoiceMessage(voiceKey, victim);
            }
            catch
            {
            }
        }

        private static void PruneExpired(UnitWarningState state, double now)
        {
            for (int i = state.Entries.Count - 1; i >= 0; i--)
            {
                WarningEntry e = state.Entries[i];
                bool deadSource = (e.SourceRadar != null && (e.SourceRadar.IsDestroyed || !e.SourceRadar.IsOn.Value)) ||
                                  (e.SourceMissile != null && e.SourceMissile.IsDestroyed);
                if (now > e.ExpiresAt || deadSource)
                {
                    state.ByKey.Remove(e.EmitterKey);
                    state.Entries.RemoveAt(i);
                }
            }
        }

        internal static void SyncNativeFields(ObjectBase unit)
        {
            if (unit == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return;
            SyncNativeFields(unit, state);
        }

        private static void SyncNativeFields(ObjectBase unit, UnitWarningState state)
        {
            if (unit == null || state == null || _isSyncingNativeFields)
                return;

            _isSyncingNativeFields = true;
            try
            {
                SyncRwrBearings(unit, state);

                state.AssociatedMissiles.Clear();
                for (int i = 0; i < state.Entries.Count; i++)
                {
                    WarningEntry e = state.Entries[i];
                    if (e.SourceMissile != null && !e.SourceMissile.IsDestroyed &&
                        (e.State == WarningThreatState.Pitbull || e.State == WarningThreatState.MawsPlume))
                    {
                        if (!state.AssociatedMissiles.Contains(e.SourceMissile))
                            state.AssociatedMissiles.Add(e.SourceMissile);
                    }
                    else if (e.SourceRadar != null && e.State == WarningThreatState.Launch &&
                             e.SourceRadar._associatedWeapons != null)
                    {
                        for (int w = 0; w < e.SourceRadar._associatedWeapons.Count; w++)
                        {
                            if (e.SourceRadar._associatedWeapons[w] is Missile wm && !wm.IsDestroyed &&
                                !wm.ConnectionLost.Value && !wm.ConnectionLostForever.Value &&
                                (e.SourceRadar._associatedWeapons.Count <= 1 ||
                                 wm.CurrentIntendedTargetObject == unit ||
                                 wm.CurrentTarget == unit) &&
                                !state.AssociatedMissiles.Contains(wm))
                            {
                                state.AssociatedMissiles.Add(wm);
                            }
                        }
                    }
                }

                // Keep legitimate visual/sensor missile tracks (_threats) and add physically warned missiles.
                if (unit._dangerousMissiles != null)
                {
                    for (int i = unit._dangerousMissiles.Count - 1; i >= 0; i--)
                    {
                        Missile dm = unit._dangerousMissiles[i];
                        if (dm == null || dm.IsDestroyed)
                        {
                            unit._dangerousMissiles.RemoveAt(i);
                            continue;
                        }
                        if (!state.AssociatedMissiles.Contains(dm) && (unit._threats == null || !unit._threats.Contains(dm)))
                            unit._dangerousMissiles.RemoveAt(i);
                    }

                    for (int i = 0; i < state.AssociatedMissiles.Count; i++)
                    {
                        Missile am = state.AssociatedMissiles[i];
                        if (!unit._dangerousMissiles.Contains(am))
                            unit._dangerousMissiles.Add(am);
                    }
                }
            }
            finally
            {
                _isSyncingNativeFields = false;
            }
        }

        private static bool IsAutonomousSeekerGuidance(AmmunitionParameters.GuidanceType guidance)
        {
            switch (guidance)
            {
                case AmmunitionParameters.GuidanceType.ActiveRadarHoming:
                case AmmunitionParameters.GuidanceType.IRHoming:
                case AmmunitionParameters.GuidanceType.AntiRadiationHoming:
                case AmmunitionParameters.GuidanceType.TVHoming:
                case AmmunitionParameters.GuidanceType.ActiveSonarHoming:
                case AmmunitionParameters.GuidanceType.ActivePassiveSonarHoming:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Vanilla ObjectBase.CheckForThreateningMissile (ObjectBase.cs:7450) filters out every missile with
        /// ConnectionLostForever == true, which drops LocalTerminalOnly=True autonomous ARH/IR missiles (e.g. AIM-120D3)
        /// the moment they go Pitbull and sever launcher datalink. Re-evaluates ThreateningMissile with vanilla's exact
        /// priority/distance ordering only when a warned missile in _dangerousMissiles has ConnectionLostForever == true.
        /// </summary>
        internal static void ReconcileAutonomousThreateningMissile(ObjectBase unit)
        {
            if (unit == null || unit._dangerousMissiles == null || unit._dangerousMissiles.Count == 0)
                return;

            List<Missile> dangerous = unit._dangerousMissiles;
            bool hasAutonomousLostLink = false;
            for (int i = 0; i < dangerous.Count; i++)
            {
                Missile m = dangerous[i];
                if (m != null && !m.IsDestroyed && m.ConnectionLostForever.Value && IsEligibleThreat(m))
                {
                    hasAutonomousLostLink = true;
                    break;
                }
            }

            if (!hasAutonomousLostLink)
                return;

            Vector3 unitPos = unit.transform.position;
            Missile best = null;
            int bestRank = int.MaxValue;
            float bestDistSq = float.PositiveInfinity;

            for (int i = 0; i < dangerous.Count; i++)
            {
                Missile m = dangerous[i];
                if (m == null || !IsEligibleThreat(m))
                    continue;

                bool ignores = CallIgnoresMissile != null && CallIgnoresMissile(unit, m);
                int rank = ignores ? 1 : 0;
                float distSq = (unitPos - m.transform.position).sqrMagnitude;

                if (best == null || rank < bestRank || (rank == bestRank && distSq < bestDistSq))
                {
                    best = m;
                    bestRank = rank;
                    bestDistSq = distSq;
                }
            }

            unit.ThreateningMissile = best;
        }

        internal static bool IsEligibleAutonomousThreat(Missile m)
        {
            return m != null && !m.IsDestroyed && m.ConnectionLostForever.Value && IsEligibleThreat(m);
        }

        private static bool IsEligibleThreat(Missile m)
        {
            SeekerBase seeker = m._seeker;
            return WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: m.IsDestroyed,
                hasControl: m._hasControl,
                connectionLostForever: m.ConnectionLostForever.Value,
                isLocalTerminalOnly: m._ap != null && m._ap._localTerminalOnly,
                isAutonomousSeeker: seeker != null && IsAutonomousSeekerGuidance(seeker._guidanceType),
                isSeekerActive: seeker != null && seeker.isActive(),
                seekerMalfunction: m._seekerMalfunction.Value,
                targetLost: m._targetLost);
        }

        internal static void SyncRwrBearingsForUnit(ObjectBase unit)
        {
            if (unit == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return;
            SyncRwrBearings(unit, state);
        }

        private static void SyncRwrBearings(ObjectBase unit, UnitWarningState state)
        {
            if (unit._rwrBearings == null)
                return;
            unit._rwrBearings.Clear();
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (!WarningPhysicsMath.IsActionableAlert(e.State))
                    continue;
                bool dup = false;
                for (int j = 0; j < unit._rwrBearings.Count; j++)
                {
                    if (WarningPhysicsMath.AngularDifferenceDeg(unit._rwrBearings[j], e.UnityBearingDeg) < Math.Max(e.AngularResolutionDeg * 0.5f, 4f))
                    {
                        dup = true;
                        break;
                    }
                }
                if (!dup)
                    unit._rwrBearings.Add(e.UnityBearingDeg);
            }
        }

        internal static bool IsMissileDetectedByUnit(ObjectBase unit, Missile missile)
        {
            if (unit == null || missile == null || missile.IsDestroyed)
                return false;
            if (!_unitStates.TryGetValue(unit, out UnitWarningState state))
                return false;

            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now > e.ExpiresAt)
                    continue;
                if (e.SourceMissile == missile &&
                    (e.State == WarningThreatState.Pitbull || e.State == WarningThreatState.MawsPlume))
                    return true;
                if (e.SourceRadar != null && e.State == WarningThreatState.Launch &&
                    e.SourceRadar._associatedWeapons != null && e.SourceRadar._associatedWeapons.Contains(missile))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Strictly true ONLY when an active RF seeker (Pitbull) emission from <paramref name="missile"/>
        /// is currently detected by <paramref name="unit"/>. Never true for MAWS plumes or CW illuminator launches.
        /// </summary>
        internal static bool IsActiveSeekerDetectedByUnit(ObjectBase unit, Missile missile)
        {
            if (unit == null || missile == null || missile.IsDestroyed)
                return false;
            if (!_unitStates.TryGetValue(unit, out UnitWarningState state))
                return false;

            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now <= e.ExpiresAt &&
                    e.SourceKind == WarningSourceKind.ActiveSeeker &&
                    e.State == WarningThreatState.Pitbull &&
                    e.SourceMissile == missile)
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool TryGetWarningState(ObjectBase unit, SensorSystemRadar radar, out WarningThreatState warningState)
        {
            return TryGetRadarWarning(unit, radar, out _, out _, out warningState);
        }

        internal static bool TryGetRadarWarning(
            ObjectBase unit,
            SensorSystemRadar radar,
            out float trueDisplayBearingDeg,
            out float angularResolutionDeg,
            out WarningThreatState warningState)
        {
            trueDisplayBearingDeg = 0f;
            angularResolutionDeg = 25f;
            warningState = WarningThreatState.None;
            if (unit == null || radar == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return false;

            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now <= e.ExpiresAt && e.SourceRadar == radar)
                {
                    trueDisplayBearingDeg = e.TrueDisplayBearingDeg;
                    angularResolutionDeg = e.AngularResolutionDeg;
                    warningState = e.State;
                    return true;
                }
            }
            return false;
        }

        internal static void CopyLiveRadarWarnings(ObjectBase unit, List<RadarWarningSnapshot> into)
        {
            into.Clear();
            if (unit == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return;

            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now > e.ExpiresAt || e.SourceRadar == null)
                    continue;
                if (e.State != WarningThreatState.Search &&
                    e.State != WarningThreatState.Track &&
                    e.State != WarningThreatState.Lock &&
                    e.State != WarningThreatState.Launch)
                    continue;

                into.Add(new RadarWarningSnapshot
                {
                    SourceRadar = e.SourceRadar,
                    SourceId = e.EmitterKey,
                    SourceKind = e.SourceKind,
                    State = e.State,
                    TrueDisplayBearingDeg = e.TrueDisplayBearingDeg,
                    AngularResolutionDeg = e.AngularResolutionDeg,
                    Band = e.Band,
                    Strength = e.Strength,
                    LastSeenTime = e.LastSeenTime,
                    ExpiresAt = e.ExpiresAt,
                    PlatformKey = e.EmitterUnit != null ? e.EmitterUnit.UniqueID : -e.EmitterKey,
                    ReporterName = unit.DisplayNameShort
                });
            }
        }

        internal static WarningThreatState GetHighestSelectedUnitState(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || !unit.IsPlayerObject)
                return WarningThreatState.None;

            return GetHighestThreatState(unit);
        }

        internal static WarningThreatState GetHighestThreatState(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return WarningThreatState.None;

            double now = GameTime.missionElapsedTime;
            WarningThreatState best = WarningThreatState.None;
            int bestPrio = 0;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now > e.ExpiresAt)
                    continue;
                int prio = WarningPhysicsMath.DisplayPriority(e.State);
                if (prio > bestPrio)
                {
                    bestPrio = prio;
                    best = e.State;
                }
            }
            return best;
        }

        internal static bool TryGetMostUrgentMissileThreat(
            ObjectBase unit,
            out Missile missile,
            out WarningThreatState state,
            out float trueBearingDeg,
            out Globals.Frequency band)
        {
            missile = null;
            state = WarningThreatState.None;
            trueBearingDeg = 0f;
            band = Globals.Frequency.Undefined;

            if (unit == null || unit.IsDestroyed || !_unitStates.TryGetValue(unit, out UnitWarningState unitState))
                return false;

            double now = GameTime.missionElapsedTime;
            int bestPrio = 0;
            float bestStrength = -1f;
            bool found = false;

            for (int i = 0; i < unitState.Entries.Count; i++)
            {
                WarningEntry e = unitState.Entries[i];
                if (now > e.ExpiresAt)
                    continue;

                WarningThreatState st = e.State;
                if (st != WarningThreatState.Pitbull &&
                    st != WarningThreatState.MawsPlume &&
                    st != WarningThreatState.Launch)
                {
                    continue;
                }

                if (e.SourceMissile != null && e.SourceMissile.IsDestroyed)
                    continue;

                int prio = WarningPhysicsMath.DisplayPriority(st);
                if (!found || prio > bestPrio || (prio == bestPrio && e.Strength > bestStrength))
                {
                    found = true;
                    bestPrio = prio;
                    bestStrength = e.Strength;
                    missile = e.SourceMissile;
                    state = st;
                    trueBearingDeg = e.TrueDisplayBearingDeg;
                    band = e.Band;
                }
            }

            return found;
        }

        internal static void CountLiveTracklessWarnings(ObjectBase unit, out int pitbulls, out int maws)
        {
            pitbulls = 0;
            maws = 0;
            if (unit == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return;
            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now > e.ExpiresAt)
                    continue;
                if (e.State == WarningThreatState.Pitbull) pitbulls++;
                else if (e.State == WarningThreatState.MawsPlume) maws++;
            }
        }

        internal static bool HasLiveTracklessWarnings(ObjectBase unit)
        {
            if (unit == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return false;
            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now <= e.ExpiresAt && (e.State == WarningThreatState.Pitbull || e.State == WarningThreatState.MawsPlume))
                    return true;
            }
            return false;
        }

        internal static void CopyLiveTracklessWarnings(ObjectBase unit, List<TracklessWarningSnapshot> into)
        {
            into.Clear();
            if (unit == null || !_unitStates.TryGetValue(unit, out UnitWarningState state))
                return;

            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now > e.ExpiresAt || (e.State != WarningThreatState.Pitbull && e.State != WarningThreatState.MawsPlume))
                    continue;

                into.Add(new TracklessWarningSnapshot
                {
                    SourceObject = e.SourceKey,
                    SourceId = e.EmitterKey,
                    SourceKind = e.SourceKind,
                    State = e.State,
                    TrueDisplayBearingDeg = e.TrueDisplayBearingDeg,
                    HalfErrorDeg = e.HalfErrorDeg,
                    Band = e.Band,
                    Strength = e.Strength,
                    LastSeenTime = e.LastSeenTime,
                    ExpiresAt = e.ExpiresAt,
                    PlatformKey = e.EmitterUnit != null ? e.EmitterUnit.UniqueID : -e.EmitterKey,
                    ReporterName = unit.DisplayNameShort
                });
            }
        }

        internal static void CopyPlayerMapWedges(ObjectBase selected, List<MapWedgeSnapshot> into, out bool hasPulsing)
        {
            into.Clear();
            hasPulsing = false;
            if (!EwConfig.EnableMod || !EwConfig.EnableMapWarningWedges)
                return;

            double now = GameTime.missionElapsedTime;

            // Selected unit goes first so it never gets dropped by the fleet wedge cap.
            if (selected != null && !selected.IsDestroyed && selected.IsPlayerObject)
                AppendUnitWedges(selected, isSelected: true, now, into, ref hasPulsing);

            for (int i = 0; i < _playerUnits.Count && into.Count < MaxTotalMapWedges; i++)
            {
                ObjectBase u = _playerUnits[i];
                if (u == null || u.IsDestroyed || u == selected)
                    continue;
                AppendUnitWedges(u, isSelected: false, now, into, ref hasPulsing);
            }
        }

        private static void AppendUnitWedges(ObjectBase unit, bool isSelected, double now, List<MapWedgeSnapshot> into, ref bool hasPulsing)
        {
            if (!_unitStates.TryGetValue(unit, out UnitWarningState state) || state.Entries.Count == 0)
                return;

            GeoPosition pos = unit.Position.Value;
            if (pos.IsInvalid())
                return;

            _wedgeScratch.Clear();
            for (int i = 0; i < state.Entries.Count; i++)
            {
                WarningEntry e = state.Entries[i];
                if (now > e.ExpiresAt || !WarningPhysicsMath.IsActionableAlert(e.State))
                    continue;
                _wedgeScratch.Add(e);
            }

            if (_wedgeScratch.Count == 0)
                return;

            // Sort descending by visual priority: Pitbull > MawsPlume > Launch > Lock.
            _wedgeScratch.Sort(static (a, b) =>
                WarningPhysicsMath.DisplayPriority(b.State).CompareTo(WarningPhysicsMath.DisplayPriority(a.State)));

            int addedForUnit = 0;
            int startCount = into.Count;
            for (int i = 0; i < _wedgeScratch.Count && addedForUnit < MaxMapWedgesPerUnit && into.Count < MaxTotalMapWedges; i++)
            {
                WarningEntry e = _wedgeScratch[i];
                float coalesceDeg = Math.Max(e.AngularResolutionDeg * 0.5f, 8f);
                bool coalesced = false;
                for (int j = startCount; j < into.Count; j++)
                {
                    MapWedgeSnapshot existing = into[j];
                    if (existing.State == e.State &&
                        WarningPhysicsMath.AngularDifferenceDeg(existing.TrueDisplayBearingDeg, e.TrueDisplayBearingDeg) <= coalesceDeg)
                    {
                        coalesced = true;
                        break;
                    }
                }
                if (coalesced)
                    continue;

                if (e.State == WarningThreatState.Launch || e.State == WarningThreatState.Pitbull || e.State == WarningThreatState.MawsPlume)
                    hasPulsing = true;

                into.Add(new MapWedgeSnapshot
                {
                    CenterLat = pos._latitude,
                    CenterLon = pos._longitude,
                    TrueDisplayBearingDeg = e.TrueDisplayBearingDeg,
                    HalfErrorDeg = Math.Max(2f, e.HalfErrorDeg),
                    State = e.State,
                    IsSelectedUnit = isSelected
                });
                addedForUnit++;
            }
        }

        private static int GetEmitterKey(object source)
        {
            if (source == null)
                return 0;
            if (_emitterTokens.TryGetValue(source, out EmitterToken existing))
                return existing.Key;
            return _emitterTokens.GetValue(source, _ => new EmitterToken(_nextEmitterKey++)).Key;
        }
    }
}
