#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Handles threat-WEZ-aware EW aircraft standoff positioning (taking over from
    /// RacetrackOrbitPatch via DelegateJammerPositioningToAi) and AI-only reactive blinking
    /// of non-essential air-search radars on unprotected picket ships and airborne AEW aircraft
    /// facing an identified ARM launch. Leaves SPEAR.EW's LandUnit EwCounterArmManager untouched.
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class EwStandoffAndAntiArmPatch
    {
        private const double JammerEvalIntervalSec = 1.5;
        private const double AntiArmEvalIntervalSec = 1.0;
        private const float BlinkOffSeconds = 12.0f;
        private const float BlinkOnSeconds = 5.0f;
        private const float BlinkMaxWindowSeconds = 45.0f;
        private const float NormalShiftDeltaNm = 6.0f;
        private const float PullbackShiftDeltaNm = 4.0f;
        private const double MinShiftCooldownSec = 6.0;
        private const float AntiArmDetectRangeNm = 85.0f;
        private const float AntiArmSelfDefenseRangeNm = 25.0f;

        private sealed class AntiArmBlinkState
        {
            public bool Active;
            public double CycleStartTime;
            public double LastArmSeenTime;
            public readonly List<SensorSystemRadar> DisabledByUs = new List<SensorSystemRadar>(4);
        }

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, double> RefAiJammerPosCheckTime =
            CreateFieldRef<AI, double>("_jammerPosCheckTime");

        private static readonly Dictionary<int, AntiArmBlinkState> _blinkStates = new Dictionary<int, AntiArmBlinkState>(32);
        private static readonly Dictionary<int, double> _lastAntiArmCheckTime = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _lastStandoffShiftTime = new Dictionary<int, double>(32);
        private static readonly List<AntiArmBlinkState> _statePool = new List<AntiArmBlinkState>(16);
        private static double _lastGlobalTime = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            foreach (KeyValuePair<int, AntiArmBlinkState> kv in _blinkStates)
            {
                AntiArmBlinkState s = kv.Value;
                if (s != null)
                {
                    s.Active = false;
                    s.DisabledByUs.Clear();
                    _statePool.Add(s);
                }
            }
            _blinkStates.Clear();
            _lastAntiArmCheckTime.Clear();
            _lastStandoffShiftTime.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void RemoveUnit(int unitId)
        {
            _lastAntiArmCheckTime.Remove(unitId);
            _lastStandoffShiftTime.Remove(unitId);
            if (_blinkStates.TryGetValue(unitId, out AntiArmBlinkState s))
            {
                _blinkStates.Remove(unitId);
                if (s != null)
                {
                    s.Active = false;
                    s.DisabledByUs.Clear();
                    _statePool.Add(s);
                }
            }
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. Threat-WEZ-aware EW aircraft standoff positioning (non-player)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "UpdateJammerPositioning")]
        [HarmonyPrefix]
        private static bool AiUpdateJammerPositioningPrefix(AI __instance)
        {
            if (!AiPlugin.IsActive || !EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit || !EwConfig.EnableEnemyAiEwRacetrack)
                return true;

            if (__instance == null || RefAiBaseObject == null || RefAiJammerPosCheckTime == null)
                return true;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            RefAiJammerPosCheckTime(__instance) = now + JammerEvalIntervalSec;

            ObjectBase owner = RefAiBaseObject(__instance);
            if (owner == null || owner.IsDestroyed || owner._taskforce == Globals._playerTaskforce)
                return true;

            if (DcmEwBridge.ShouldYieldPositioning(owner, count: true))
                return false;

            if (!(owner is Aircraft ac) || !ac._isInFlight || !owner.HasRole(ObjectBaseParameters.UnitRoles.EW))
                return true;

            SensorSystemECM primaryEcm = FindPrimaryOffensiveEcm(owner);
            if (primaryEcm == null)
                return false;

            float maxRangeNm = primaryEcm._ecm._ep._maxRange * RacetrackAndShotCallerMath.UnityToNmi;

            // Strict fog-of-war parity: live PlottingTable tracks only (never hidden enemy ammo counts).
            bool hasLiveTrack = TryFindClosestLiveEnemySamThreat(
                owner,
                out ObjectBase closestThreat,
                out Vector3 closestKnownPos,
                out bool closestIsIdentified,
                out float closestDistNm);

            bool hasRwrLockOrLaunch = HasActiveRwrLockOrLaunch(
                ac,
                out bool rwrHasKnownPos,
                out Vector3 rwrKnownPos,
                out bool rwrIdentified,
                out float rwrCatalogRangeNm,
                out bool rwrIsVessel,
                out float rwrDistNm,
                out float rwrBearingDeg);

            if (!hasLiveTrack && !hasRwrLockOrLaunch)
                return false;

            float estSamWezNm;
            Vector3 anchorThreatPos;
            float evalDistNm;
            bool useBearingOnlyPullback = false;

            if (hasRwrLockOrLaunch && !rwrHasKnownPos)
            {
                // Bearing-only RWR lock/launch (no plotted track yet): pull back opposite the RWR bearing
                // using conservative fallback WEZ — never peek hidden emitter coordinates.
                estSamWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(false, isVessel: true, 0f);
                evalDistNm = hasLiveTrack ? closestDistNm : estSamWezNm * 0.75f;
                float toThreatRad = AiSignatureAndDefenseMath.Wrap360(rwrBearingDeg) * Mathf.Deg2Rad;
                Vector3 myPosNow = ac.transform.position;
                anchorThreatPos = new Vector3(
                    myPosNow.x + Mathf.Sin(toThreatRad) * (estSamWezNm * RacetrackAndShotCallerMath.NmiToUnity),
                    myPosNow.y,
                    myPosNow.z + Mathf.Cos(toThreatRad) * (estSamWezNm * RacetrackAndShotCallerMath.NmiToUnity));
                useBearingOnlyPullback = true;
            }
            else if (hasRwrLockOrLaunch && (!hasLiveTrack || rwrDistNm < closestDistNm))
            {
                estSamWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(
                    rwrIdentified, rwrIsVessel, rwrCatalogRangeNm);
                anchorThreatPos = rwrKnownPos;
                evalDistNm = rwrDistNm;
            }
            else
            {
                float catalogSamRangeNm = closestIsIdentified ? ReadStaticSamMaxRangeNm(closestThreat) : 0f;
                estSamWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(
                    closestIsIdentified, closestThreat is Vessel, catalogSamRangeNm);
                anchorThreatPos = closestKnownPos;
                evalDistNm = closestDistNm;
            }

            EwStandoffDecision decision = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
                hasRwrLockOrLaunch,
                evalDistNm,
                estSamWezNm,
                maxRangeNm);

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(ac);
            if (cfg == null)
                return false;

            cfg.EnabledAtLastWaypoint = true;
            cfg.Preset = decision.UseTightPreset ? RacetrackSizePreset.Tight : RacetrackSizePreset.Standard;
            cfg.OrientationMode = RacetrackOrientationMode.Auto;

            Vector3 myPos = ac.transform.position;
            float dx = myPos.x - anchorThreatPos.x;
            float dz = myPos.z - anchorThreatPos.z;
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            float dirX = len > 0.01f ? dx / len : 0f;
            float dirZ = len > 0.01f ? dz / len : 1f;

            float desiredUnity = decision.DesiredStandoffNm * RacetrackAndShotCallerMath.NmiToUnity;
            Vector3 desiredAnchor = new Vector3(
                anchorThreatPos.x + dirX * desiredUnity,
                Mathf.Max(ac.DesiredAltitude.Value, 22000f * RacetrackAndShotCallerMath.FeetToUnityY),
                anchorThreatPos.z + dirZ * desiredUnity);

            if (!cfg.IsGroupActiveInRacetrack && ac.GetNumberOfWaypoints() == 0 && !useBearingOnlyPullback)
            {
                cfg.CenterUnity = desiredAnchor;
                cfg.AnchorAltitudeUnity = desiredAnchor.y;
                cfg.HasLiveCenter = true;
            }
            else if (decision.Action == EwStandoffAction.EmergencyPullback ||
                     decision.Action == EwStandoffAction.ShiftBack ||
                     decision.Action == EwStandoffAction.ShiftForward)
            {
                bool shiftReady = !_lastStandoffShiftTime.TryGetValue(ac.UniqueID, out double lastShift) ||
                                  (now - lastShift) >= MinShiftCooldownSec;
                float minDelta = decision.Action == EwStandoffAction.EmergencyPullback
                    ? PullbackShiftDeltaNm
                    : NormalShiftDeltaNm;
                float deltaCenterNm = Vector3.Distance(cfg.CenterUnity, desiredAnchor) * RacetrackAndShotCallerMath.UnityToNmi;
                if (shiftReady && deltaCenterNm >= minDelta)
                {
                    GeoPosition anchorGeo = Utils.worldPositionFromUnityToLongLat(desiredAnchor, Globals._currentCenterTile);
                    anchorGeo._height = desiredAnchor.y;
                    cfg.CenterUnity = desiredAnchor;
                    cfg.AnchorAltitudeUnity = desiredAnchor.y;
                    cfg.HasLiveCenter = true;
                    _lastStandoffShiftTime[ac.UniqueID] = now;

                    EwRacetrackManager.OnExitRacetrack(ac, isPermanentExit: false);
                    // Replace stale shift waypoints instead of appending unboundedly.
                    ac.RemoveWaypoints();
                    ac.setWaypointTask(anchorGeo, "EwAiStandoffShift", WaypointData.WaypointHeightState.Number);
                }
            }

            if (hasLiveTrack && owner._weaponStatus != ObjectBase.WeaponStatus.Hold && closestDistNm <= maxRangeNm * 1.05f)
            {
                if (!primaryEcm.IsOn.Value)
                    primaryEcm.IsOn.Value = true;
                if (primaryEcm._associatedTarget == null && !primaryEcm._geoPositionTargeted)
                {
                    primaryEcm._associatedTarget = closestThreat;
                    primaryEcm.Jams.Value = true;
                }
            }

            return false;
        }

        // -----------------------------------------------------------------
        // 2. AI-only reactive anti-ARM air-search blinking (picket ships & AEW)
        //    LandUnit Counter-ARM remains exclusively owned by SPEAR.EW.
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Vessel), nameof(Vessel.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void VesselOnFixedUpdatePostfix(Vessel __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.IsDestroyed || __instance.IsPlayerObject)
                return;

            TickAntiArmForAiUnit(__instance, isAirborneAew: false);
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void AircraftOnFixedUpdatePostfix(Aircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.IsDestroyed ||
                __instance.IsPlayerObject || !__instance._isInFlight)
            {
                return;
            }

            if (!__instance.HasRole(ObjectBaseParameters.UnitRoles.AEW))
                return;

            TickAntiArmForAiUnit(__instance, isAirborneAew: true);
        }

        private static void TickAntiArmForAiUnit(ObjectBase unit, bool isAirborneAew)
        {
            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int uid = unit.UniqueID;
            if (_lastAntiArmCheckTime.TryGetValue(uid, out double lastCheck) &&
                (now - lastCheck) < AntiArmEvalIntervalSec)
            {
                return;
            }
            _lastAntiArmCheckTime[uid] = now;

            bool isProtectedAawOrCapital = !isAirborneAew &&
                (unit.HasRole(ObjectBaseParameters.UnitRoles.AAW) ||
                 unit.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                 unit.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                 unit.HasRole(ObjectBaseParameters.UnitRoles.CVL));

            ScanObservableMissileThreats(
                unit,
                out bool hasIdentifiedArmLaunch,
                out bool hasNonArmOrUnknownThreat);

            bool allowBlink = AiSignatureAndDefenseMath.ShouldBlinkRadarForArm(
                isProtectedAawOrCapital,
                hasNonArmOrUnknownThreat,
                hasIdentifiedArmLaunch,
                isAirborneAew);

            bool hasActiveState = _blinkStates.TryGetValue(uid, out AntiArmBlinkState state) && state != null && state.Active;
            if (!allowBlink)
            {
                if (hasActiveState)
                    RestoreRadarsAndClearState(uid, state);
                return;
            }

            if (!hasActiveState)
            {
                state = AcquireBlinkState(uid);
                state.Active = true;
                state.CycleStartTime = now;
                state.LastArmSeenTime = now;
                state.DisabledByUs.Clear();
            }
            else if (hasIdentifiedArmLaunch)
            {
                state.LastArmSeenTime = now;
            }

            AiSignatureAndDefenseMath.ComputeAntiArmBlinkPhase(
                now,
                state.CycleStartTime,
                BlinkOffSeconds,
                BlinkOnSeconds,
                BlinkMaxWindowSeconds,
                out bool shouldBeOff,
                out bool windowExpired);

            if (windowExpired)
            {
                RestoreRadarsAndClearState(uid, state);
                return;
            }

            if (shouldBeOff)
                DisableNonEssentialAirSearchRadars(unit, state);
            else
                ReenableOurDisabledRadars(state);
        }

        private static AntiArmBlinkState AcquireBlinkState(int uid)
        {
            if (_blinkStates.TryGetValue(uid, out AntiArmBlinkState existing) && existing != null)
                return existing;

            AntiArmBlinkState s;
            if (_statePool.Count > 0)
            {
                int last = _statePool.Count - 1;
                s = _statePool[last];
                _statePool.RemoveAt(last);
            }
            else
            {
                s = new AntiArmBlinkState();
            }
            _blinkStates[uid] = s;
            return s;
        }

        private static void DisableNonEssentialAirSearchRadars(ObjectBase unit, AntiArmBlinkState state)
        {
            // Strictly target native _airSearchRadars (RadarType.Search / DirectedSearch with Air or
            // SurfaceAndAir role; excludes Targeting FCRs such as Cross_Sword and Kite_Screech). Do not
            // filter on _associatedWeaponSystemParameters because ObjectBaseLoader adds AssociatedSearchSensors
            // (e.g. Strut_Pair, Top_Plate) to that list as well.
            List<SensorSystemRadar> airSearch = unit._obp?._airSearchRadars;
            if (airSearch == null || airSearch.Count == 0)
                return;

            for (int i = 0; i < airSearch.Count; i++)
            {
                SensorSystemRadar radar = airSearch[i];
                if (radar == null || radar.Inoperable.Value || !radar.IsOn.Value)
                    continue;
                if (radar._isGuiding || radar._isTargetTrackingSystem || radar._preLaunchTargetObject != null ||
                    (radar._associatedTargets != null && radar._associatedTargets.Count > 0))
                {
                    continue;
                }

                radar.Disable(allowMessage: false);
                if (!state.DisabledByUs.Contains(radar))
                    state.DisabledByUs.Add(radar);
            }
        }

        private static void ReenableOurDisabledRadars(AntiArmBlinkState state)
        {
            for (int i = 0; i < state.DisabledByUs.Count; i++)
            {
                SensorSystemRadar radar = state.DisabledByUs[i];
                if (radar == null || radar.Inoperable.Value)
                    continue;
                ObjectBase host = radar._baseObject;
                if (host != null && !host.IsDestroyed && !host.Emcon.Value && !radar.IsOn.Value)
                {
                    radar.Enable(allowMessage: false, turnOffAfterEngage: false);
                }
            }
        }

        private static void RestoreRadarsAndClearState(int uid, AntiArmBlinkState state)
        {
            ReenableOurDisabledRadars(state);
            state.Active = false;
            state.DisabledByUs.Clear();
            _blinkStates.Remove(uid);
            _statePool.Add(state);
        }

        private static void ScanObservableMissileThreats(
            ObjectBase unit,
            out bool hasIdentifiedArmLaunch,
            out bool hasNonArmOrUnknownThreat)
        {
            hasIdentifiedArmLaunch = false;
            hasNonArmOrUnknownThreat = false;

            List<Missile> dangerous = unit._dangerousMissiles;
            if (dangerous != null)
            {
                for (int i = 0; i < dangerous.Count; i++)
                {
                    Missile m = dangerous[i];
                    if (m == null || m.IsDestroyed || !AiObservationHelper.IsMissileObservable(unit, m))
                        continue;

                    ClassifyForAntiArm(unit, m, ref hasIdentifiedArmLaunch, ref hasNonArmOrUnknownThreat);
                    if (hasNonArmOrUnknownThreat)
                        return;
                }
            }

            List<ObjectBase> threats = unit._threats;
            if (threats != null)
            {
                for (int i = 0; i < threats.Count; i++)
                {
                    if (threats[i] is not Missile m || m.IsDestroyed || !AiObservationHelper.IsMissileObservable(unit, m))
                        continue;

                    ClassifyForAntiArm(unit, m, ref hasIdentifiedArmLaunch, ref hasNonArmOrUnknownThreat);
                    if (hasNonArmOrUnknownThreat)
                        return;
                }
            }
        }

        private static void ClassifyForAntiArm(
            ObjectBase unit,
            Missile missile,
            ref bool hasIdentifiedArmLaunch,
            ref bool hasNonArmOrUnknownThreat)
        {
            if (unit == null || missile == null || !unit.Position.HasValue || !missile.Position.HasValue)
                return;

            (_, float distMeters) = unit.Position.Value.HeadingRangeMeters(missile.Position.Value);
            float distNm = distMeters / 1852.0f;

            Vehicle plot = unit._taskforce != null ? missile.GetMapVehicle(unit._taskforce) : null;
            bool isIdentified = plot != null && plot.Identified.Value;
            if (isIdentified && missile._ap != null &&
                missile._ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming)
            {
                if (AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(distNm, AntiArmDetectRangeNm))
                    hasIdentifiedArmLaunch = true;
            }
            else if (AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(distNm, AntiArmSelfDefenseRangeNm))
            {
                // Any non-ARM or unidentified inbound missile within self-defense range prevents blinking
                // so we never blind close defense, while unrelated missiles far away at other ships do not.
                hasNonArmOrUnknownThreat = true;
            }
        }

        private static bool HasActiveRwrLockOrLaunch(
            Aircraft ac,
            out bool hasKnownPos,
            out Vector3 knownPos,
            out bool isIdentified,
            out float catalogRangeNm,
            out bool isVessel,
            out float distNm,
            out float bearingDeg)
        {
            hasKnownPos = false;
            knownPos = Vector3.zero;
            isIdentified = false;
            catalogRangeNm = 0f;
            isVessel = true;
            distNm = float.PositiveInfinity;
            bearingDeg = 0f;
            if (!AiObservationHelper.IsEwWarningActive)
                return false;

            List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
            warnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(ac, warnings);

            Vector3 myPos = ac.transform.position;
            bool found = false;
            int bestRank = -1;
            float bestStrength = float.NegativeInfinity;

            for (int i = 0; i < warnings.Count; i++)
            {
                RadarWarningSnapshot snap = warnings[i];
                if (snap.State != WarningThreatState.Lock &&
                    snap.State != WarningThreatState.Launch &&
                    snap.State != WarningThreatState.Pitbull)
                {
                    continue;
                }

                // Only read emitter position from own taskforce PlottingTable — never peek unplotted enemy coordinates.
                ObjectBase src = snap.SourceRadar?._baseObject;
                Vehicle plot = (src != null && !src.IsDestroyed && ac._taskforce != null)
                    ? src.GetMapVehicle(ac._taskforce)
                    : null;

                bool plotted = plot != null && plot.HasLiveTrack && plot.KnownUnityPosition.HasValue;
                if (plotted)
                {
                    Vector3 p = plot.KnownUnityPosition.Value;
                    float dNm = Vector3.Distance(myPos, p) * RacetrackAndShotCallerMath.UnityToNmi;
                    int rank = (int)snap.State;
                    if (!hasKnownPos || rank > bestRank || (rank == bestRank && dNm < distNm))
                    {
                        hasKnownPos = true;
                        knownPos = p;
                        distNm = dNm;
                        isVessel = src is Vessel;
                        isIdentified = plot.Identified.Value;
                        catalogRangeNm = isIdentified ? ReadStaticSamMaxRangeNm(src) : 0f;
                        bearingDeg = snap.TrueDisplayBearingDeg;
                        bestRank = rank;
                        bestStrength = snap.Strength;
                        found = true;
                    }
                }
                else if (!hasKnownPos && float.IsFinite(snap.TrueDisplayBearingDeg))
                {
                    int rank = (int)snap.State;
                    if (rank > bestRank || (rank == bestRank && snap.Strength > bestStrength))
                    {
                        bearingDeg = snap.TrueDisplayBearingDeg;
                        bestRank = rank;
                        bestStrength = snap.Strength;
                        found = true;
                    }
                }
            }
            warnings.Clear();
            return found;
        }

        private static SensorSystemECM FindPrimaryOffensiveEcm(ObjectBase owner)
        {
            var ecms = owner?._obp?._ecmSystems;
            if (ecms == null)
                return null;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && !e.IsDestroyed && !e.Inoperable.Value && e._ecm?._ep != null)
                {
                    var t = e._ecm._ep._type;
                    if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                        return e;
                }
            }
            return null;
        }

        private static bool IsIdentifiedOnPlottingTable(ObjectBase observer, ObjectBase target)
        {
            if (observer?._taskforce == null || target == null)
                return false;
            Vehicle v = target.GetMapVehicle(observer._taskforce);
            return v != null && v.Identified.Value;
        }

        private static bool TryFindClosestLiveEnemySamThreat(
            ObjectBase owner,
            out ObjectBase closest,
            out Vector3 closestKnownPos,
            out bool closestIdentified,
            out float closestDistNm)
        {
            closest = null;
            closestKnownPos = Vector3.zero;
            closestIdentified = false;
            closestDistNm = float.MaxValue;
            var vehicles = owner?._taskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return false;

            Vector3 myPos = owner.transform.position;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle v = kv.Value;
                if (candidate == null || candidate.IsDestroyed || candidate._taskforce == owner._taskforce ||
                    v == null || !v.HasLiveTrack || !v.KnownUnityPosition.HasValue)
                {
                    continue;
                }
                if (!(candidate is Vessel) && !(candidate is LandUnit))
                    continue;

                Vector3 p = v.KnownUnityPosition.Value;
                float dx = p.x - myPos.x;
                float dz = p.z - myPos.z;
                float distNm = Mathf.Sqrt(dx * dx + dz * dz) * RacetrackAndShotCallerMath.UnityToNmi;
                if (distNm < closestDistNm)
                {
                    closestDistNm = distNm;
                    closest = candidate;
                    closestKnownPos = p;
                    closestIdentified = v.Identified.Value;
                }
            }
            return closest != null;
        }

        /// <summary>
        /// Reads only static catalog missile launch range metadata for an identified platform;
        /// never inspects remaining magazine/container ammo counts.
        /// </summary>
        private static float ReadStaticSamMaxRangeNm(ObjectBase identifiedTarget)
        {
            var launchers = identifiedTarget?._obp?._launcherWeapons;
            if (launchers == null)
                return 0f;

            float maxNm = 0f;
            for (int i = 0; i < launchers.Count; i++)
            {
                WeaponSystemLauncher launcher = launchers[i];
                AmmunitionParameters ap = launcher?._ammunitionOnWeapon?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;

                bool isSam = ap._targetType == Ammunition.Target.AAW ||
                             (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
                if (!isSam)
                    continue;

                float rangeNm = ap._maxLaunchRangeInMiles;
                if (float.IsFinite(rangeNm) && rangeNm > maxNm)
                    maxNm = rangeNm;
            }
            return maxNm;
        }
    }
}
