#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Ai.Patches;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Threat-based Hi-Lo-Lo-Hi ingress/egress altitude profile, lateral known-SAM threat-bubble
    /// avoidance (+15 nmi margin), threat-aware standoff release & turn-away corridors,
    /// airborne IP hold / TOT speed pacing, synchronized salvo release gate, penetrating-striker
    /// radar EMCON gating, and escort altitude synchronization.
    /// Strict Fog-of-War: uses PlottingTable.LocalVehicles + static catalog SAM range only —
    /// never hidden live enemy positions or remaining ammo counts.
    /// Note: low penetration (~200 ft) breaks shipboard illuminator horizon, not enemy AEW (e.g. E-2C).
    /// </summary>
    [HarmonyPatch]
    internal static class AirOpsFlightProfilePatch
    {
        private const float FeetToUnityY = 0.00453571f;
        private const float UnityYToFeet = 1f / FeetToUnityY;
        private const float HeloNoeCruiseAltFt = 700f;
        private const float HeloNoeMinAltFt = 500f;
        private const float HeloNoeMaxAltFt = 1000f;
        private const double RtbAltCheckIntervalSec = 5.0;
        private const double TargetRefreshIntervalSec = 10.0;
        private const float MinCruiseAltFt = 5000f;
        private const float MaxCruiseAltFt = 45000f;
        private const float RtbCruiseThresholdMarginFt = 1500f;
        private const int MaxSamBubbles = 32;
        private const int MaxDetourPts = 4;

        private static readonly AccessTools.FieldRef<Transition, AirStrike> RefTransitionAirStrike =
            CreateFieldRef<Transition, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<Transition, float> RefTransitionAttackRange =
            CreateFieldRef<Transition, float>("_attackRange");
        private static readonly AccessTools.FieldRef<MissileAttack, AirStrike> RefMissileAirStrike =
            CreateFieldRef<MissileAttack, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<MissileAttack, bool> RefMissileAttackHasStarted =
            CreateFieldRef<MissileAttack, bool>("_attackHasStarted");
        private static readonly AccessTools.FieldRef<MissileAttack, double> RefMissileUpdateTime =
            CreateFieldRef<MissileAttack, double>("_updateTime");
        private static readonly AccessTools.FieldRef<MissileAttack, List<ObjectBase>> RefMissilePossibleTargets =
            CreateFieldRef<MissileAttack, List<ObjectBase>>("_possibleTargets");
        private static readonly AccessTools.FieldRef<BombingRun, AirStrike> RefBombAirStrike =
            CreateFieldRef<BombingRun, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, FlightDeck> RefRtbFlightDeck =
            CreateFieldRef<SeaPower.ReturnToBase, FlightDeck>("_flightDeck");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, ObjectBase> RefRtbObject =
            CreateFieldRef<SeaPower.ReturnToBase, ObjectBase>("_objectToReturn");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, bool> RefRtbAltSet =
            CreateFieldRef<SeaPower.ReturnToBase, bool>("_returnAltitudeSet");
        private static readonly AccessTools.FieldRef<SeaPower.ReturnToBase, float> RefRtbHoldEnterDist =
            CreateFieldRef<SeaPower.ReturnToBase, float>("_holdEnterDistance");
        private static readonly Action<MissileAttack> InvokeBeginAttack = CreateBeginAttackDelegate();

        private static readonly Dictionary<int, double> _lastRtbAltCheckByUnitId = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _lastTargetRefreshByStrikeId = new Dictionary<int, double>(32);
        private static readonly HashSet<int> _rtbDetouredUnitIds = new HashSet<int>();
        private static readonly HashSet<int> _ipHoldActiveStrikeIds = new HashSet<int>();

        // Zero-GC static scratch buffers for threat-bubble geometry.
        private static readonly ThreatBubble2D[] _bubbleScratch = new ThreatBubble2D[MaxSamBubbles];
        private static readonly float[] _detourXScratch = new float[MaxDetourPts];
        private static readonly float[] _detourZScratch = new float[MaxDetourPts];
        private static double _lastClockSec = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        private static Action<MissileAttack> CreateBeginAttackDelegate()
        {
            MethodInfo mi = AccessTools.Method(typeof(MissileAttack), "BeginAttack");
            if (mi == null)
                return null;
            return (Action<MissileAttack>)Delegate.CreateDelegate(typeof(Action<MissileAttack>), mi);
        }

        internal static void Reset()
        {
            _lastRtbAltCheckByUnitId.Clear();
            _lastTargetRefreshByStrikeId.Clear();
            _rtbDetouredUnitIds.Clear();
            _ipHoldActiveStrikeIds.Clear();
            _lastClockSec = -1.0;
        }

        private static bool IsHelicopterStrike(AirStrike strike)
        {
            if (strike == null)
                return false;
            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            return tag != null && tag.IsHelicopterWing;
        }

        private static float ComputeHeloNoeAltUnity(Helicopter helo)
        {
            float targetFt = HeloNoeCruiseAltFt;
            if (helo?._hp != null)
            {
                if (helo._hp._presetAltitudes != null && helo._hp._presetAltitudes.Length > 0)
                {
                    float presetFt = helo._hp._presetAltitudes[0] * UnityYToFeet;
                    if (float.IsFinite(presetFt) && presetFt > 50f)
                        targetFt = Mathf.Clamp(presetFt, HeloNoeMinAltFt, HeloNoeMaxAltFt);
                }
                if (helo._hp._ceiling > 0f && float.IsFinite(helo._hp._ceiling))
                {
                    float ceilFt = helo._hp._ceiling * UnityYToFeet;
                    if (ceilFt > 50f && targetFt > ceilFt)
                        targetFt = ceilFt;
                }
            }
            return targetFt * FeetToUnityY;
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastClockSec)
                Reset();
            _lastClockSec = now;
        }

        // -----------------------------------------------------------------
        // Public internal helpers shared with SPEAR.AI (SEAD/EW/Tanker/AEW)
        // -----------------------------------------------------------------
        internal static float GetEscortAltitudeFt(AirStrike strike, ObjectBase leader)
        {
            if (!AirOpsPlugin.IsActive || strike == null || leader == null || leader.IsDestroyed)
                return 22000f;

            if (strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return 22000f;

            IState st = strike.StateMachine?.CurrentState;
            if (st is Transition || st is MissileAttack || st is BombingRun)
            {
                float desiredFt = leader.DesiredAltitude.Value * UnityYToFeet;
                if (float.IsFinite(desiredFt) && desiredFt >= 100f)
                    return Mathf.Clamp(desiredFt, AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt, MaxCruiseAltFt);
            }

            return 22000f;
        }

        internal static GeoPosition ProjectPointOutsideKnownSamBubbles(
            Taskforce ownTf,
            GeoPosition candidate,
            GeoPosition fallbackOrigin,
            float marginNm = AirOpsThreatRoutingMath.DefaultThreatMarginNm)
        {
            if (!AirOpsPlugin.IsActive || ownTf == null || ownTf == Globals._playerTaskforce)
                return candidate;

            int bubbleCount = CollectKnownSamBubbles(ownTf, fallbackOrigin, _bubbleScratch, MaxSamBubbles);
            if (bubbleCount <= 0)
                return candidate;

            GeoToLocalNm(fallbackOrigin, candidate, out float ptX, out float ptZ);
            if (!AirOpsThreatRoutingMath.PushPointOutsideBubbles(
                ref ptX, ref ptZ, ptX, ptZ, _bubbleScratch, bubbleCount, marginNm))
            {
                return candidate;
            }

            GeoPosition result = LocalNmToGeo(fallbackOrigin, ptX, ptZ);
            result._height = candidate._height;
            return result;
        }

        internal static bool TryApplyThreatDetourWaypoints(
            ObjectBase unit,
            Taskforce ownTf,
            GeoPosition goalGeo,
            string detourWpPrefix,
            string goalWpName,
            float goalAltUnity,
            bool allowGoalInsideBubble,
            float marginNm = AirOpsThreatRoutingMath.DefaultThreatMarginNm)
        {
            if (!AirOpsPlugin.IsActive || unit == null || unit.IsDestroyed || ownTf == null || ownTf == Globals._playerTaskforce)
                return false;

            GeoPosition startGeo = unit._geoPosition;
            int bubbleCount = CollectKnownSamBubbles(ownTf, startGeo, _bubbleScratch, MaxSamBubbles);
            if (bubbleCount <= 0)
                return false;

            GeoToLocalNm(startGeo, goalGeo, out float gx, out float gz);
            int detCount = AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
                0f, 0f, gx, gz, _bubbleScratch, bubbleCount, marginNm, allowGoalInsideBubble,
                _detourXScratch, _detourZScratch, MaxDetourPts);
            if (detCount <= 0)
                return false;

            float cruiseAltUnity = unit is Aircraft ac
                ? ResolveCruiseAltitudeFt(ac) * FeetToUnityY
                : goalAltUnity;
            unit.RemoveWaypoints();
            for (int i = 0; i < detCount; i++)
            {
                GeoPosition wp = LocalNmToGeo(startGeo, _detourXScratch[i], _detourZScratch[i]);
                wp._height = cruiseAltUnity;
                unit.setWaypointTask(wp, detourWpPrefix, WaypointData.WaypointHeightState.Current);
            }
            GeoPosition endWp = goalGeo;
            endWp._height = goalAltUnity;
            unit.setWaypointTask(endWp, goalWpName, WaypointData.WaypointHeightState.Current);
            return true;
        }

        internal static bool TryRefreshTargetGeoFromPlottingTable(AirStrike strike, out GeoPosition latestGeo, out float errorNm)
        {
            latestGeo = strike != null ? strike._targetGeoPos : default;
            errorNm = float.PositiveInfinity;
            if (strike?._ownTaskforce?.PlottingTable?.LocalVehicles == null)
                return false;

            PlottingTable table = strike._ownTaskforce.PlottingTable;
            // Prefer primary initial target if still alive and plotted.
            if (strike._initialTargets != null)
            {
                for (int i = 0; i < strike._initialTargets.Count; i++)
                {
                    ObjectBase t = strike._initialTargets[i];
                    if (t == null || t.IsDestroyed)
                        continue;
                    if (!table.LocalVehicles.TryGetValue(t, out Vehicle track) || track == null || track.IsDormant.Value)
                        continue;
                    if (TryExtractPlottedGeo(track, out GeoPosition geo, out float errNm))
                    {
                        latestGeo = geo;
                        errorNm = errNm;
                        return true;
                    }
                }
            }

            // Fallback: any hostile track inside the strike radius.
            float searchNm = Math.Max(25f, strike._airstrikeRadius * AirOpsReachMath.NmiPerUnity);
            float bestErr = float.MaxValue;
            bool found = false;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle tr = kv.Value;
                if (c == null || c.IsDestroyed || tr == null || tr.IsDormant.Value || !tr.IsClassified)
                    continue;
                if (!(c is Vessel) && !(c is LandUnit))
                    continue;
                if (c._taskforce == null || c._taskforce == strike._ownTaskforce ||
                    strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                    continue;
                if (!TryExtractPlottedGeo(tr, out GeoPosition geo, out float errNm))
                    continue;
                float distNm = (float)geo.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= searchNm && errNm < bestErr)
                {
                    bestErr = errNm;
                    latestGeo = geo;
                    errorNm = errNm;
                    found = true;
                }
            }
            return found;
        }

        // -----------------------------------------------------------------
        // 1. AirStrike.BuildTransitionRoute — replace blind 25 nm / 1000 ft
        //    and route laterally around intervening known SAM bubbles (+15 nm)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.BuildTransitionRoute))]
        [HarmonyPostfix]
        private static void BuildTransitionRoutePostfix(
            AirStrike __instance,
            GeoPosition startGeopos,
            float endDistanceFromTargetNM,
            ref List<WaypointData> __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || __result == null)
                return;
            if (__instance._ownTaskforce == null || __instance._ownTaskforce == Globals._playerTaskforce)
                return;

            // Refresh target coordinate strictly from PlottingTable so moving targets aren't stale.
            if (TryRefreshTargetGeoFromPlottingTable(__instance, out GeoPosition liveTargetGeo, out _))
                __instance._targetGeoPos = liveTargetGeo;

            GeoPosition targetGeo = __instance._targetGeoPos;
            // Near-side bearing points FROM target BACK toward launch base (exact inverse of base->target).
            // Fixes vanilla AirStrike.cs:446 which offset from base->target and placed WP_Transition_End
            // on the far/opposite side of the target.
            float targetToBaseHeading = targetGeo.HeadingToPosition(startGeopos);
            float approachHeading = AirOpsThreatRoutingMath.ComputeNearSideApproachBearingDeg(
                targetToBaseHeading, __instance._airstrikeBearingOffset);

            InspectStrikeWeaponEnvelope(
                __instance, out float maxWepRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);
            if (maxWepRangeNm <= 0f && __instance._maxRelevantWeaponRangeNM > 0f)
                maxWepRangeNm = __instance._maxRelevantWeaponRangeNM;

            EvaluateKnownSamClearanceNm(
                __instance._ownTaskforce, startGeopos, targetGeo,
                out bool hasKnownSam, out float minClearanceNm, out float targetAreaSamNm);

            AirOpsFlightProfileMode mode = AirOpsFlightProfileMath.ClassifyProfileMode(
                ToFlightStrikeKind(__instance._type), maxWepRangeNm, targetAreaSamNm, minLaunchAltFt,
                maxLaunchAltFt, typicalFiringAltFt);
            bool isStandoffHigh = mode == AirOpsFlightProfileMode.StandoffHigh || __instance._type == AirStrike.Type.Jam;

            float endDistNm = endDistanceFromTargetNM;
            bool holdJammerCurrentPos = false;
            if (__instance._type == AirStrike.Type.Jam)
            {
                float currentDistNm = (float)startGeopos.GetDistance(targetGeo) * AirOpsReachMath.NmiPerUnity;
                endDistNm = AirOpsThreatRoutingMath.ComputeJammerStandoffDistanceNm(
                    currentDistNm,
                    targetAreaSamNm,
                    minClearanceNm,
                    hasKnownSam,
                    out holdJammerCurrentPos,
                    AirOpsThreatRoutingMath.DefaultThreatMarginNm,
                    minStandoffNm: 50f);
            }
            else if (__instance._type == AirStrike.Type.Missile || __instance._type == AirStrike.Type.SEAD)
            {
                endDistNm = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(
                    maxWepRangeNm, targetAreaSamNm, isStandoffHigh, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                __instance._transitionEndFromTargetNM = endDistNm;
            }

            Aircraft leaderAc = __instance._attackFormation?.LeaderStation?.UnitObject as Aircraft;
            float cruiseAltFt = leaderAc != null ? ResolveCruiseAltitudeFt(leaderAc) : AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;
            float endAltFt = isStandoffHigh
                ? AirOpsFlightProfileMath.ComputeWeaponSafeLaunchAltFt(
                    cruiseAltFt, minLaunchAltFt, maxLaunchAltFt, typicalFiringAltFt, preferHigh: true)
                : AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt;
            float endAltUnity = endAltFt * FeetToUnityY;
            float cruiseAltUnity = cruiseAltFt * FeetToUnityY;

            GeoPosition endGeo;
            if (__instance._type == AirStrike.Type.Jam)
            {
                if (holdJammerCurrentPos)
                {
                    endGeo = startGeopos;
                }
                else
                {
                    // Anchor strictly on the jammer's own launch/current side (never opposite-side
                    // parent._participatingAirBases[0]), aligning with a sibling main wing only if
                    // it lies in the same hemisphere (|DeltaAngle| <= 90 deg).
                    float jamCorridorBearing = ResolveJammerCorridorBearing(__instance, targetGeo, targetToBaseHeading);
                    endGeo = targetGeo.GeoOffsetByDistanceOnHeading(endDistNm, jamCorridorBearing);
                    endGeo = ProjectPointOutsideKnownSamBubbles(
                        __instance._ownTaskforce, endGeo, startGeopos, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                }
            }
            else
            {
                endGeo = targetGeo.GeoOffsetByDistanceOnHeading(endDistNm, approachHeading);
                // If endGeo still lands inside a DIFFERENT ship's SAM bubble (e.g. screen ship between
                // carrier and HVU), nudge it out along the safe side — but never past weapon max launch range.
                if (isStandoffHigh)
                {
                    GeoPosition nudged = ProjectPointOutsideKnownSamBubbles(
                        __instance._ownTaskforce, endGeo, startGeopos, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                    float nudgedDistNm = (float)nudged.GetDistance(targetGeo) * AirOpsReachMath.NmiPerUnity;
                    if (maxWepRangeNm <= 0f || nudgedDistNm <= maxWepRangeNm * 0.94f)
                        endGeo = nudged;
                }
            }
            endGeo._height = endAltUnity;

            // Compute lateral detour waypoints around intervening known SAM bubbles (+15 nmi margin).
            int bubbleCount = CollectKnownSamBubbles(__instance._ownTaskforce, startGeopos, _bubbleScratch, MaxSamBubbles);
            GeoToLocalNm(startGeopos, endGeo, out float goalX, out float goalZ);
            int detCount = bubbleCount > 0
                ? AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
                    0f, 0f, goalX, goalZ, _bubbleScratch, bubbleCount,
                    AirOpsThreatRoutingMath.DefaultThreatMarginNm,
                    allowGoalInsideBubble: !isStandoffHigh,
                    _detourXScratch, _detourZScratch, MaxDetourPts)
                : 0;

            var rebuilt = new List<WaypointData>(detCount + 2);
            for (int i = 0; i < detCount; i++)
            {
                GeoPosition wpGeo = LocalNmToGeo(startGeopos, _detourXScratch[i], _detourZScratch[i]);
                wpGeo._height = cruiseAltUnity;
                rebuilt.Add(new WaypointData
                {
                    _geoposition = wpGeo,
                    _heightState = WaypointData.WaypointHeightState.Current,
                    wpName = $"WP_Transition_Detour_{i + 1}"
                });
            }

            rebuilt.Add(new WaypointData
            {
                _geoposition = endGeo,
                _heightState = WaypointData.WaypointHeightState.Current,
                wpName = __instance._type == AirStrike.Type.Jam ? "WP_Transition_JammerWP" : "WP_Transition_End"
            });

            __result = rebuilt;
        }

        // -----------------------------------------------------------------
        // 2. Transition.AltitudeForRange — threat-based Hi-Lo-Lo-Hi profile
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Transition), nameof(Transition.AltitudeForRange))]
        [HarmonyPrefix]
        private static bool TransitionAltitudeForRangePrefix(Transition __instance, float distance, ref float __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return true;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return true;
            if (strike._type == AirStrike.Type.Jam)
                return true;

            ObjectBase leaderObj = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leaderObj is Helicopter || IsHelicopterStrike(strike))
            {
                __result = ComputeHeloNoeAltUnity(leaderObj as Helicopter);
                return false;
            }

            float distNm = distance * AirOpsReachMath.NmiPerUnity;
            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            GeoPosition unitPos = leader != null ? leader._geoPosition : strike._targetGeoPos;

            float altFt = ComputeStrikeIngressAltFt(strike, unitPos, distNm, out _);
            __result = altFt * FeetToUnityY;
            return false;
        }

        // -----------------------------------------------------------------
        // 3. Transition.onEnter & onUpdate — climb immediately, sync escorts,
        //    refresh plotted target, pace speed & hold airborne IP for TOT
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Transition), nameof(Transition.onEnter))]
        [HarmonyPostfix]
        private static void TransitionOnEnterPostfix(Transition __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;
            if (strike._type == AirStrike.Type.Jam)
                return;

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed || leader._playerCommandOverride)
                return;

            float distUnity = (float)leader._geoPosition.GetDistance(strike._targetGeoPos);
            float altUnity = __instance.AltitudeForRange(distUnity);
            leader.DesiredAltitude.Value = altUnity;
            SyncEscortAltitudes(strike, altUnity);

            if ((strike._type == AirStrike.Type.Missile || strike._type == AirStrike.Type.SEAD) &&
                !(leader is Helicopter) && !IsHelicopterStrike(strike))
            {
                InspectStrikeWeaponEnvelope(
                    strike, out float maxWepRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);
                if (maxWepRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                    maxWepRangeNm = strike._maxRelevantWeaponRangeNM;

                if (maxWepRangeNm > 0f)
                {
                    EvaluateKnownSamClearanceNm(
                        strike._ownTaskforce, leader._geoPosition, strike._targetGeoPos,
                        out _, out _, out float targetAreaSamNm);
                    AirOpsFlightProfileMode mode = AirOpsFlightProfileMath.ClassifyProfileMode(
                        ToFlightStrikeKind(strike._type), maxWepRangeNm, targetAreaSamNm,
                        minLaunchAltFt, maxLaunchAltFt, typicalFiringAltFt);
                    float releaseDistNm = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(
                        maxWepRangeNm, targetAreaSamNm, mode == AirOpsFlightProfileMode.StandoffHigh,
                        AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                    strike._transitionEndFromTargetNM = releaseDistNm;
                    if (RefTransitionAttackRange != null)
                        RefTransitionAttackRange(__instance) = releaseDistNm * AirOpsReachMath.UnityPerNmi;
                }
            }
        }

        [HarmonyPatch(typeof(Transition), nameof(Transition.onUpdate))]
        [HarmonyPostfix]
        private static void TransitionOnUpdatePacingPostfix(Transition __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed || leader._playerCommandOverride)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            // Sync escort altitude immediately whenever leader updates Hi-Lo-Lo-Hi profile.
            if (strike._type != AirStrike.Type.Jam)
                SyncEscortAltitudes(strike, leader.DesiredAltitude.Value);

            // Refresh stale moving target coordinate from PlottingTable periodically.
            if (!_lastTargetRefreshByStrikeId.TryGetValue(strike._id, out double lastRef) ||
                (now - lastRef) >= TargetRefreshIntervalSec)
            {
                _lastTargetRefreshByStrikeId[strike._id] = now;
                if (TryRefreshTargetGeoFromPlottingTable(strike, out GeoPosition liveTargetGeo, out _))
                    strike._targetGeoPos = liveTargetGeo;
            }

            if (!AirOpsRuntimeState.IsAtoPlannedStrike(strike) || !(leader is Aircraft ac) || ac.Ap?._speedValuesInMach == null || ac.Ap._speedValuesInMach.Length < 3)
                return;

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            if (tag == null || tag.LockedTotSec <= 0.0 || (tag.NeedsOutboundRefuelLeg && !tag.OutboundRefuelCompleted))
                return;

            double arrivalLeadSec = tag.ElementKind switch
            {
                AirOpsPackageElementKind.Jam => AirOpsTotAndMarshalMath.JamLeadBeforeTotSec,
                AirOpsPackageElementKind.Sead => AirOpsTotAndMarshalMath.SeadLeadBeforeTotSec,
                _ => 0.0
            };
            double targetReleaseTimeSec = tag.LockedTotSec - arrivalLeadSec - Math.Max(0f, tag.PlannedWeaponFlightSec);
            float distToTargetNm = (float)leader._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            float releaseNm = tag.PlannedStandoffNm > 0f ? tag.PlannedStandoffNm : Math.Max(0f, strike._transitionEndFromTargetNM);
            float remainingDistNm = Math.Max(0f, distToTargetNm - releaseNm);

            EvaluateKnownSamClearanceNm(
                strike._ownTaskforce, leader._geoPosition, strike._targetGeoPos,
                out bool hasKnownSam, out float minClearanceNm, out float targetAreaSamNm);

            InspectStrikeWeaponEnvelope(
                strike, out float wepRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);
            if (wepRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                wepRangeNm = strike._maxRelevantWeaponRangeNM;

            AirOpsFlightProfileMode transitMode = AirOpsFlightProfileMath.ClassifyProfileMode(
                ToFlightStrikeKind(strike._type), wepRangeNm, targetAreaSamNm,
                minLaunchAltFt, maxLaunchAltFt, typicalFiringAltFt);
            float liveReleaseDistNm = (strike._type == AirStrike.Type.Missile || strike._type == AirStrike.Type.SEAD) && wepRangeNm > 0f
                ? AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(
                    wepRangeNm, targetAreaSamNm, transitMode == AirOpsFlightProfileMode.StandoffHigh,
                    AirOpsThreatRoutingMath.DefaultThreatMarginNm)
                : releaseNm;

            if (liveReleaseDistNm > 0f && (strike._type == AirStrike.Type.Missile || strike._type == AirStrike.Type.SEAD))
            {
                if (Math.Abs(strike._transitionEndFromTargetNM - liveReleaseDistNm) > 0.5f)
                    strike._transitionEndFromTargetNM = liveReleaseDistNm;
                if (RefTransitionAttackRange != null)
                    RefTransitionAttackRange(__instance) = liveReleaseDistNm * AirOpsReachMath.UnityPerNmi;
                remainingDistNm = Math.Max(0f, distToTargetNm - liveReleaseDistNm);
            }

            // Mid-transit RequiredSupportFailed discipline (strict Fog-of-War): abort penetrating
            // Bomb / short-range AShM wings still outside the known SAM envelope if all required
            // SEAD/EW support failed; let committed wings and standoff missile wings press on.
            if (!strike._isSupportingAirstrike &&
                strike._type != AirStrike.Type.Jam &&
                strike._type != AirStrike.Type.SEAD)
            {
                AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState transitPkg);
                bool supFailed = tag.RequiredSupportFailed ||
                                 CsgPackageAndTotPatch.HasRequiredPackageSupportFailed(strike, tag, transitPkg);
                if (supFailed)
                {
                    tag.RequiredSupportFailed = true;
                    AirOpsSamThreatTier tier = transitPkg != null ? transitPkg.SamTier : tag.PlannedSamTier;
                    if (AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(
                        ToFlightStrikeKind(strike._type), tier, supFailed,
                        wepRangeNm, targetAreaSamNm, hasKnownSam, minClearanceNm))
                    {
                        CsgPackageAndTotPatch.AbortMidTransitSupportFailure(strike, tag, transitPkg, now, minClearanceNm, wepRangeNm, targetAreaSamNm);
                        __instance.IsFinished = true;
                        return;
                    }
                }
            }

            float cruiseKt = tag.PlannedCruiseSpeedKt > 50f ? tag.PlannedCruiseSpeedKt : 420f;
            TotPacingCommand pace = AirOpsThreatRoutingMath.EvaluateTotPacing(
                remainingDistNm, now, targetReleaseTimeSec, cruiseKt, minClearanceNm, hasKnownSam,
                AirOpsThreatRoutingMath.DefaultThreatMarginNm);

            float[] machs = ac.Ap._speedValuesInMach;
            int last = machs.Length - 1;
            int machIdx = pace switch
            {
                TotPacingCommand.HoldIp => Math.Min(1, last),
                TotPacingCommand.Loiter => Math.Min(1, last),
                TotPacingCommand.Cruise => Math.Min(2, last),
                TotPacingCommand.Fast => Math.Min(3, last),
                _ => last
            };

            // Never burn afterburner (machIdx >= 4) below 65% fuel, and never dash at Fast/Max
            // sea level below 55% fuel — running dry before release achieves zero weapons fired.
            float currentAltFt = ac.getHeightInMeters() * 3.28084f;
            float fuelFrac = ac.Ap._maxFuel > 0f ? ac.Ap._currentFuelMass / ac.Ap._maxFuel : 1f;
            if (machIdx > 3 && fuelFrac < 0.65f)
                machIdx = 3;
            if (machIdx > 2 && currentAltFt < 5000f && fuelFrac < 0.55f)
                machIdx = 2;

            if (ac.UsesThrottleSpeedSteps)
            {
                ac.setTelegraph(machIdx + 1);
            }
            else
            {
                ConstantMach speedCmd = new ConstantMach(machs[machIdx], ac);
                ac.SetSpeedCommand(in speedCmd);
            }

            bool critFuel = IsWingCriticalFuel(ac);
            if (pace == TotPacingCommand.HoldIp &&
                strike._type != AirStrike.Type.Jam &&
                !strike._isSupportingAirstrike &&
                !critFuel)
            {
                // Keep Transition open and orbit outside +15 nmi SAM edge until push window opens.
                __instance.IsFinished = false;
                if (!_ipHoldActiveStrikeIds.Contains(strike._id))
                {
                    _ipHoldActiveStrikeIds.Add(strike._id);
                    float awayBrg = strike._targetGeoPos.HeadingToPosition(leader._geoPosition);
                    float safeIpDistNm = Math.Max(liveReleaseDistNm + 10f, minClearanceNm > 0f ? distToTargetNm : distToTargetNm + 15f);
                    GeoPosition ipGeo = strike._targetGeoPos.GeoOffsetByDistanceOnHeading(safeIpDistNm, awayBrg);
                    ipGeo = ProjectPointOutsideKnownSamBubbles(
                        strike._ownTaskforce, ipGeo, leader._geoPosition, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                    float ipAltUnity = ResolveCruiseAltitudeFt(ac) * FeetToUnityY;
                    ipGeo._height = ipAltUnity;
                    leader.DesiredAltitude.Value = ipAltUnity;
                    SyncEscortAltitudes(strike, ipAltUnity);
                    leader.RemoveWaypoints();
                    leader.setWaypointTask(ipGeo, "WP_IP_Hold");
                    AirOpsPlugin.Log?.LogInfo(
                        $"[AirOps] AirStrike {strike._id}: holding airborne IP outside SAM edge until TOT window (rel={targetReleaseTimeSec:0}s, now={now:0}s).");
                }
            }
            else
            {
                if (_ipHoldActiveStrikeIds.Remove(strike._id))
                {
                    // Push window reopened: rebuild threat-aware transition route to live target.
                    leader.RemoveWaypoints();
                    List<WaypointData> route = strike.BuildTransitionRoute(leader._geoPosition, strike._transitionEndFromTargetNM);
                    if (route != null)
                    {
                        for (int i = 0; i < route.Count; i++)
                            leader.SetWaypointTask(route[i]);
                    }
                }

                // Release cleanly into MissileAttack / SEAD once inside live standoff launch range
                // (or on critical fuel inside 96% max range) so wings never fly 20-35 nmi past release
                // toward a stale WP_Transition_End.
                if ((strike._type == AirStrike.Type.Missile || strike._type == AirStrike.Type.SEAD) &&
                    wepRangeNm > 0f &&
                    (distToTargetNm <= Math.Max(5f, liveReleaseDistNm) ||
                     (critFuel && distToTargetNm <= wepRangeNm * 0.96f)))
                {
                    __instance.IsFinished = true;
                }
            }
        }

        // -----------------------------------------------------------------
        // 4. MissileAttack.onEnter — replace blind over-target 1000 ft WP
        //    with threat-aware standoff release point using live plotted track
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(MissileAttack), nameof(MissileAttack.onEnter))]
        [HarmonyPrefix]
        private static bool MissileAttackOnEnterPrefix(MissileAttack __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefMissileAirStrike == null)
                return true;

            AirStrike strike = RefMissileAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return true;

            if (strike._loadedFromSave)
            {
                strike._loadedFromSave = false;
                return false;
            }

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed || leader._playerCommandOverride)
                return true;

            if (TryRefreshTargetGeoFromPlottingTable(strike, out GeoPosition liveTargetGeo, out _))
                strike._targetGeoPos = liveTargetGeo;

            InspectStrikeWeaponEnvelope(
                strike, out float maxWepRangeNm, out float minLaunchAltFt, out _, out _);
            if (maxWepRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                maxWepRangeNm = strike._maxRelevantWeaponRangeNM;

            float effStartRangeNm = Math.Max(5f, maxWepRangeNm);
            __instance._attackStartRange = effStartRangeNm * AirOpsReachMath.UnityPerNmi;

            float distNm = (float)leader._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            AirOpsFlightProfileMode mode = AirOpsFlightProfileMode.PenetratingHiLoLoHi;
            float altFt = (leader is Helicopter h || IsHelicopterStrike(strike))
                ? ComputeHeloNoeAltUnity(leader as Helicopter) * UnityYToFeet
                : ComputeStrikeIngressAltFt(strike, leader._geoPosition, distNm, out mode);
            float altUnity = altFt * FeetToUnityY;
            leader.DesiredAltitude.Value = altUnity;
            SyncEscortAltitudes(strike, altUnity);

            EvaluateKnownSamClearanceNm(
                strike._ownTaskforce, leader._geoPosition, strike._targetGeoPos,
                out _, out _, out float targetAreaSamNm);

            float releaseDistNm = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(
                maxWepRangeNm, targetAreaSamNm, mode == AirOpsFlightProfileMode.StandoffHigh,
                AirOpsThreatRoutingMath.DefaultThreatMarginNm);
            // If already comfortably inside standoff weapon range, hold at current standoff distance
            // instead of turning backward or diving deeper toward the target before BeginAttack().
            float wpDistNm = (mode == AirOpsFlightProfileMode.StandoffHigh && maxWepRangeNm > 0f && distNm <= maxWepRangeNm * 0.94f)
                ? Math.Max(releaseDistNm, distNm)
                : releaseDistNm;
            float targetToUnitBrg = strike._targetGeoPos.HeadingToPosition(leader._geoPosition);
            GeoPosition releaseGeo = strike._targetGeoPos.GeoOffsetByDistanceOnHeading(wpDistNm, targetToUnitBrg);
            if (mode == AirOpsFlightProfileMode.StandoffHigh)
            {
                GeoPosition nudged = ProjectPointOutsideKnownSamBubbles(
                    strike._ownTaskforce, releaseGeo, leader._geoPosition, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                float nudgedDistNm = (float)nudged.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                if (maxWepRangeNm <= 0f || nudgedDistNm <= maxWepRangeNm * 0.94f)
                    releaseGeo = nudged;
            }
            releaseGeo._height = altUnity;

            if (!TryApplyThreatDetourWaypoints(
                leader, strike._ownTaskforce, releaseGeo,
                "WP_Attack_Detour", "WP_Attack_Release", altUnity,
                allowGoalInsideBubble: mode != AirOpsFlightProfileMode.StandoffHigh,
                AirOpsThreatRoutingMath.DefaultThreatMarginNm))
            {
                leader.RemoveWaypoints();
                leader.setWaypointTask(releaseGeo, "WP_Attack_Release");
            }
            return false;
        }

        // -----------------------------------------------------------------
        // 5. MissileAttack.onUpdate — radar EMCON gate & synchronized TOT
        //    salvo release gate (with safety timeout so wings never hang)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(MissileAttack), nameof(MissileAttack.onUpdate))]
        [HarmonyPrefix]
        private static bool MissileAttackOnUpdatePrefix(MissileAttack __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefMissileAirStrike == null)
                return true;

            if (RefMissileAttackHasStarted != null && RefMissileAttackHasStarted(__instance))
                return true;

            AirStrike strike = RefMissileAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return true;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            if (RefMissileUpdateTime != null)
            {
                if (now < RefMissileUpdateTime(__instance))
                    return false;
                RefMissileUpdateTime(__instance) = now + 10.0;
            }

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed)
                return false;

            bool hasLiveTrack = TryRefreshTargetGeoFromPlottingTable(strike, out GeoPosition liveTargetGeo, out float trackErrorNm);
            if (hasLiveTrack)
                strike._targetGeoPos = liveTargetGeo;

            float distToTargetNm = (float)leader._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            InspectStrikeWeaponEnvelope(strike, out float maxWepRangeNm, out _, out _, out _);
            if (maxWepRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                maxWepRangeNm = strike._maxRelevantWeaponRangeNM;

            // Check any valid live-tracked hostile Vessel/LandUnit inside the strike cluster so
            // short-range attacks engage the nearest threat ship (e.g. escort Kidd) instead of
            // flying straight past it toward the HVU (e.g. Bunker Hill).
            bool hasNearestClusterTarget = TryFindNearestValidClusterTarget(
                strike, leader._geoPosition, out float nearestClusterDistNm, out float nearestClusterErrNm);
            float effectiveDistNm = hasNearestClusterTarget && nearestClusterDistNm < distToTargetNm
                ? nearestClusterDistNm
                : distToTargetNm;
            bool usableTrack = (hasLiveTrack && trackErrorNm <= AirOpsThreatRoutingMath.ValidTrackMaxErrorNm) ||
                               hasNearestClusterTarget;
            float effectiveTrackErrorNm = hasNearestClusterTarget && nearestClusterDistNm < distToTargetNm
                ? nearestClusterErrNm
                : trackErrorNm;

            EvaluateKnownSamClearanceNm(
                strike._ownTaskforce, leader._geoPosition, strike._targetGeoPos,
                out bool hasKnownSam, out float minClearanceNm, out _);

            AirOpsFlightProfileMode mode = AirOpsFlightProfileMode.PenetratingHiLoLoHi;
            float altFt = (leader is Helicopter || IsHelicopterStrike(strike))
                ? ComputeHeloNoeAltUnity(leader as Helicopter) * UnityYToFeet
                : ComputeStrikeIngressAltFt(strike, leader._geoPosition, effectiveDistNm, out mode);
            float altUnity = altFt * FeetToUnityY;
            if (!leader._playerCommandOverride)
            {
                leader.DesiredAltitude.Value = altUnity;
                SyncEscortAltitudes(strike, altUnity);
            }

            bool insideReleaseRange = effectiveDistNm <= Math.Max(5f, maxWepRangeNm);
            bool insideSamEnvelope = hasKnownSam && minClearanceNm <= 0f;

            // Synchronized salvo release gate on locked package TOT (with safety bailout for low fuel/timeout).
            bool holdingForTot = false;
            if (AirOpsRuntimeState.IsAtoPlannedStrike(strike) &&
                !strike._isSupportingAirstrike &&
                !(leader is Aircraft lac && IsWingCriticalFuel(lac)))
            {
                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                if (tag != null && tag.LockedTotSec > 0.0)
                {
                    holdingForTot = AirOpsThreatRoutingMath.ShouldHoldSalvoForTotWindow(
                        now, tag.LockedTotSec, tag.PlannedWeaponFlightSec,
                        releaseLeadWindowSec: 15f, maxWaitPastTotSec: 300f);
                }
            }

            if (insideReleaseRange && usableTrack && !holdingForTot && InvokeBeginAttack != null)
            {
                // Populate vanilla _possibleTargets so BeginAttack() distributes missiles identically to vanilla.
                List<ObjectBase> possible = RefMissilePossibleTargets != null ? RefMissilePossibleTargets(__instance) : null;
                if (possible != null)
                {
                    PopulatePossibleTargetsFoW(strike, possible);
                }
                InvokeBeginAttack(__instance);
                return false;
            }

            // Strict radar EMCON gate: do NOT turn on striker radar while outside weapon range,
            // holding for TOT, or already holding a valid Link/ESM/plotted track inside a SAM envelope.
            bool keepSilent = holdingForTot || AirOpsThreatRoutingMath.ShouldKeepStrikerRadarSilent(
                effectiveDistNm, maxWepRangeNm, usableTrack, effectiveTrackErrorNm, insideSamEnvelope);

            if (!keepSilent && insideReleaseRange && strike._attackAircraft != null)
            {
                if (mode == AirOpsFlightProfileMode.PenetratingHiLoLoHi && !leader._playerCommandOverride)
                {
                    float popUpUnity = 1000f * FeetToUnityY;
                    leader.DesiredAltitude.Value = popUpUnity;
                    SyncEscortAltitudes(strike, popUpUnity);
                }
                for (int i = 0; i < strike._attackAircraft.Count; i++)
                {
                    ObjectBase ac = strike._attackAircraft[i];
                    if (ac != null && !ac.IsDestroyed)
                        ac.EnableRadarsForSurfaceSearch();
                }
            }

            if (!holdingForTot && !insideReleaseRange && leader.GetNumberOfWaypoints() < 1)
                __instance.IsFinished = true;

            return false;
        }

        // -----------------------------------------------------------------
        // 6. MissileAttack.BeginAttack — threat-aware turn-away corridor +
        //    lateral egress detour around known SAM bubbles (+15 nmi margin)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(MissileAttack), "BeginAttack")]
        [HarmonyPostfix]
        private static void MissileAttackBeginAttackPostfix(MissileAttack __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefMissileAirStrike == null)
                return;

            AirStrike strike = RefMissileAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;
            if (strike._attackAircraft == null)
                return;

            InspectStrikeWeaponEnvelope(
                strike, out float maxRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);

            float firstAttackAltUnity = -1f;
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                if (!(strike._attackAircraft[i] is Aircraft ac) || ac.IsDestroyed || ac._playerCommandOverride)
                    continue;

                EvaluateKnownSamClearanceNm(
                    strike._ownTaskforce, ac._geoPosition, strike._targetGeoPos,
                    out bool hasKnownSam, out float minClearanceNm, out float targetAreaSamNm);

                float cruiseAltFt = ResolveCruiseAltitudeFt(ac);
                float distNm = (float)ac._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                var input = new AirOpsIngressProfileInput(
                    ToFlightStrikeKind(strike._type),
                    distNm,
                    maxRangeNm,
                    targetAreaSamNm,
                    hasKnownSam,
                    minClearanceNm,
                    cruiseAltFt,
                    AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
                    minLaunchAltFt,
                    maxLaunchAltFt,
                    typicalFiringAltFt);

                float attackAltFt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in input, out AirOpsFlightProfileMode mode);
                float attackAltUnity = attackAltFt * FeetToUnityY;
                ac.DesiredAltitude.Value = attackAltUnity;
                if (firstAttackAltUnity < 0f)
                    firstAttackAltUnity = attackAltUnity;

                float retreatAltUnity = (mode == AirOpsFlightProfileMode.StandoffHigh
                    ? cruiseAltFt
                    : AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt) * FeetToUnityY;
                float homeAltUnity = cruiseAltFt * FeetToUnityY;

                float inboundHdg = Utils.UnityYawToTrueHeading(ac.Heading.Value, ac._geoPosition);
                float threatBrg = ac._geoPosition.HeadingToPosition(strike._targetGeoPos);
                float awayHdg = AirOpsThreatRoutingMath.ComputeTurnAwayHeadingDeg(
                    inboundHdg, threatBrg, (i & 1) == 0 ? 1f : -1f);
                GeoPosition retreatWp = ac._geoPosition.GeoOffsetByDistanceOnHeading(
                    AirOpsThreatRoutingMath.DefaultRetreatLegNm, awayHdg);
                retreatWp._height = retreatAltUnity;

                GeoPosition homeWp = ac._homeBase != null ? ac._homeBase._geoPosition : retreatWp;
                homeWp._height = homeAltUnity;

                ac.RemoveWaypoints();
                ac.setWaypointTask(retreatWp, "WP_Retreat", WaypointData.WaypointHeightState.Current);

                // Insert lateral detour waypoints around intervening known SAM bubbles between retreatWp and homeWp.
                int bubbleCount = CollectKnownSamBubbles(strike._ownTaskforce, retreatWp, _bubbleScratch, MaxSamBubbles);
                if (bubbleCount > 0 && ac._homeBase != null)
                {
                    GeoToLocalNm(retreatWp, homeWp, out float hx, out float hz);
                    int detCount = AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
                        0f, 0f, hx, hz, _bubbleScratch, bubbleCount,
                        AirOpsThreatRoutingMath.DefaultThreatMarginNm, allowGoalInsideBubble: false,
                        _detourXScratch, _detourZScratch, MaxDetourPts);
                    for (int d = 0; d < detCount; d++)
                    {
                        GeoPosition det = LocalNmToGeo(retreatWp, _detourXScratch[d], _detourZScratch[d]);
                        det._height = homeAltUnity;
                        ac.setWaypointTask(det, $"WP_Egress_Detour_{d + 1}", WaypointData.WaypointHeightState.Current);
                    }
                }
                ac.setWaypointTask(homeWp, "WP_Homebase", WaypointData.WaypointHeightState.Current);
            }

            if (firstAttackAltUnity >= 0f)
                SyncEscortAltitudes(strike, firstAttackAltUnity);
        }

        // -----------------------------------------------------------------
        // 7. BombingRun.BeginAttack — raise WP_Homebase height & detour egress
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(BombingRun), "BeginAttack")]
        [HarmonyPostfix]
        private static void BombingRunBeginAttackPostfix(BombingRun __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefBombAirStrike == null)
                return;

            AirStrike strike = RefBombAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;
            if (strike._attackAircraft == null)
                return;

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                if (!(strike._attackAircraft[i] is Aircraft ac) || ac.IsDestroyed || ac._playerCommandOverride)
                    continue;

                float cruiseAltUnity = ResolveCruiseAltitudeFt(ac) * FeetToUnityY;
                UpdateWaypointHeights(ac, retreatAltUnity: -1f, homeAltUnity: cruiseAltUnity);

                if (ac._homeBase != null && !ac._homeBase.IsDestroyed)
                {
                    float inboundHdg = Utils.UnityYawToTrueHeading(ac.Heading.Value, ac._geoPosition);
                    float threatBrg = ac._geoPosition.HeadingToPosition(strike._targetGeoPos);
                    float awayHdg = AirOpsThreatRoutingMath.ComputeTurnAwayHeadingDeg(
                        inboundHdg, threatBrg, (i & 1) == 0 ? 1f : -1f);
                    GeoPosition retreatWp = ac._geoPosition.GeoOffsetByDistanceOnHeading(
                        AirOpsThreatRoutingMath.DefaultRetreatLegNm, awayHdg);
                    retreatWp._height = AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt * FeetToUnityY;
                    GeoPosition homeWp = ac._homeBase._geoPosition;
                    homeWp._height = cruiseAltUnity;

                    ac.RemoveWaypoints();
                    ac.setWaypointTask(retreatWp, "WP_Retreat", WaypointData.WaypointHeightState.Current);

                    int bubbleCount = CollectKnownSamBubbles(strike._ownTaskforce, retreatWp, _bubbleScratch, MaxSamBubbles);
                    if (bubbleCount > 0)
                    {
                        GeoToLocalNm(retreatWp, homeWp, out float hx, out float hz);
                        int detCount = AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
                            0f, 0f, hx, hz, _bubbleScratch, bubbleCount,
                            AirOpsThreatRoutingMath.DefaultThreatMarginNm, allowGoalInsideBubble: false,
                            _detourXScratch, _detourZScratch, MaxDetourPts);
                        for (int d = 0; d < detCount; d++)
                        {
                            GeoPosition det = LocalNmToGeo(retreatWp, _detourXScratch[d], _detourZScratch[d]);
                            det._height = cruiseAltUnity;
                            ac.setWaypointTask(det, $"WP_Egress_Detour_{d + 1}", WaypointData.WaypointHeightState.Current);
                        }
                    }
                    ac.setWaypointTask(homeWp, "WP_Homebase", WaypointData.WaypointHeightState.Current);
                }
            }
        }

        // -----------------------------------------------------------------
        // 8. SeaPower.ReturnToBase.onFixedUpdate — egress low in SAM bubble,
        //    climb back to cruise outside, and detour RTB around SAM bubbles
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(SeaPower.ReturnToBase), nameof(SeaPower.ReturnToBase.onFixedUpdate))]
        [HarmonyPostfix]
        private static void ReturnToBaseOnFixedUpdatePostfix(SeaPower.ReturnToBase __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null ||
                RefRtbObject == null || RefRtbFlightDeck == null || RefRtbAltSet == null || RefRtbHoldEnterDist == null)
            {
                return;
            }

            if (__instance.IsFinished || __instance.IsCancelled || RefRtbAltSet(__instance))
                return;

            if (!(RefRtbObject(__instance) is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac._playerCommandOverride)
                return;
            if (ac._taskforce == null || ac._taskforce == Globals._playerTaskforce)
                return;
            if (ac.ActiveRefuelTask != null || ac.StateMachine?.CurrentState is AdvancedMissileEvasion)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            int uid = ac.UniqueID;
            if (_lastRtbAltCheckByUnitId.TryGetValue(uid, out double lastCheck) && (now - lastCheck) < RtbAltCheckIntervalSec)
                return;
            _lastRtbAltCheckByUnitId[uid] = now;

            FlightDeck deck = RefRtbFlightDeck(__instance);
            ObjectBase baseObj = deck?._baseObject;
            if (baseObj == null || baseObj.IsDestroyed)
                return;

            Vector3 basePos = baseObj.transform.position;
            basePos.y = ac.transform.position.y;
            float holdDist = RefRtbHoldEnterDist(__instance);
            if ((ac.transform.position - basePos).magnitude < 3.5f * holdDist)
            {
                _rtbDetouredUnitIds.Remove(uid);
                return;
            }

            float cruiseAltFt = ResolveCruiseAltitudeFt(ac);
            if (_rtbDetouredUnitIds.Add(uid))
            {
                TryApplyThreatDetourWaypoints(
                    ac, ac._taskforce, baseObj._geoPosition,
                    "WP_RTB_Detour", "WP_Homebase", cruiseAltFt * FeetToUnityY,
                    allowGoalInsideBubble: false, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
            }

            // Always step returning aircraft down from max-dry/afterburner (telegraph > 2) to cruise
            // even while holding low egress — leaving RTB jets at telegraph 3 (99.9% thrust / ~600 kt
            // at 200 ft) causes ~6.4x fuel burn. AdvancedMissileEvasion is already excluded above.
            if (ac._telegraph > 2)
                ac.setTelegraph(3);

            EvaluateRtbSamContextNm(
                ac._taskforce, ac._geoPosition, baseObj._geoPosition,
                AirOpsFlightProfileMath.DefaultEgressClearanceBufferNm,
                out bool hasKnownSam, out float minClearanceNm,
                out float nearestThreatDistNm, out bool homeBaseCoversAllLowThreats);

            float distToBaseKm = (float)ac._geoPosition.GetDistance(baseObj._geoPosition) *
                                 AirOpsReachMath.NmiPerUnity * AirOpsReachMath.NmiToKm;
            bool isLowFuel = (ac.StateMachine?.CurrentState is BingoFuel) ||
                             (ac.Ap != null && ac.Ap._maxFuel > 0f && ac.Ap._currentFuelMass <= ac.Ap._maxFuel * 0.45f) ||
                             (ac.ActualRangeInKm.Value > 0f && distToBaseKm > 0f && ac.ActualRangeInKm.Value < distToBaseKm * 1.4f);

            float currentAltFt = ac.getHeightInMeters() * 3.28084f;
            var input = new AirOpsEgressProfileInput(
                hasKnownSam,
                minClearanceNm,
                currentAltFt,
                cruiseAltFt,
                AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
                AirOpsFlightProfileMath.DefaultEgressClearanceBufferNm,
                isLowFuel,
                homeBaseCoversAllLowThreats,
                nearestThreatDistNm);

            float desiredAltFt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in input, out bool shouldClimbToCruise);
            if (!shouldClimbToCruise)
            {
                ac.DesiredAltitude.Value = desiredAltFt * FeetToUnityY;
                return;
            }

            if (ac.DesiredAltitude.Value < (cruiseAltFt - RtbCruiseThresholdMarginFt) * FeetToUnityY)
            {
                float peakAltUnity = ac.PeakEfficiencyAltitude();
                if (peakAltUnity >= 0f)
                    ac.OrderPeakEfficiencyAltitude();
                else
                    ac.DesiredAltitude.Value = cruiseAltFt * FeetToUnityY;
            }
        }

        // -----------------------------------------------------------------
        // Shared FoW & weapon helpers (zero-GC)
        // -----------------------------------------------------------------
        private static void SyncEscortAltitudes(AirStrike strike, float altUnity)
        {
            if (strike?._escortFighters == null || !float.IsFinite(altUnity) || altUnity <= 0f)
                return;

            for (int i = 0; i < strike._escortFighters.Count; i++)
            {
                ObjectBase escort = strike._escortFighters[i];
                if (escort == null || escort.IsDestroyed || escort._playerCommandOverride)
                    continue;
                if (escort is Aircraft ac &&
                    (ac.StateMachine?.CurrentState is AdvancedMissileEvasion ||
                     ac.StateMachine?.CurrentState is BingoFuel ||
                     ac.StateMachine?.CurrentState is AircraftStates.ReturnToBase))
                {
                    continue;
                }
                if (escort._currentEngageTasks.Count > 0 || escort._ai?._objectToDestroy != null)
                    continue;

                escort.DesiredAltitude.Value = altUnity;
            }
        }

        private static float ResolveJammerCorridorBearing(
            AirStrike jamStrike,
            GeoPosition targetGeo,
            float fallbackTargetToBaseBearing)
        {
            if (jamStrike == null)
                return fallbackTargetToBaseBearing;

            // Anchor strictly on the jammer's own launch/current side (fallbackTargetToBaseBearing
            // comes from targetGeo -> startGeopos, the jammer's current position near launch).
            // Never fall back to parent._participatingAirBases[0], which may be a distant opposite-side airbase.
            float anchorBrg = fallbackTargetToBaseBearing;
            float bestDiff = float.MaxValue;
            float bestBrg = anchorBrg;
            bool foundSameHemisphere = false;

            if (AirOpsRuntimeState.TryGetPackageForStrike(jamStrike, out AtoPackageState pkg) && pkg != null)
            {
                for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
                {
                    if (!AirOpsRuntimeState.TryGetStrikeById(pkg.MainWingStrikeIds[i], out AirStrike main) ||
                        main?._participatingAirBases == null || main._participatingAirBases.Count == 0)
                    {
                        continue;
                    }
                    ObjectBase mb = main._participatingAirBases[0];
                    if (mb == null || mb.IsDestroyed)
                        continue;
                    float brg = targetGeo.HeadingToPosition(mb._geoPosition);
                    float diff = Math.Abs(Mathf.DeltaAngle(brg, anchorBrg));
                    if (diff <= 90f && diff < bestDiff)
                    {
                        bestDiff = diff;
                        bestBrg = brg;
                        foundSameHemisphere = true;
                    }
                }
            }

            return AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
                anchorBrg, bestBrg, foundSameHemisphere, maxHemisphereOffsetDeg: 90f);
        }

        private static bool TryFindNearestValidClusterTarget(
            AirStrike strike,
            GeoPosition leaderGeo,
            out float nearestDistNm,
            out float nearestErrorNm)
        {
            nearestDistNm = float.MaxValue;
            nearestErrorNm = float.PositiveInfinity;
            PlottingTable table = strike?._ownTaskforce?.PlottingTable;
            if (table?.LocalVehicles == null)
                return false;

            float radiusNm = Math.Max(25f, strike._airstrikeRadius * AirOpsReachMath.NmiPerUnity);
            bool found = false;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle tr = kv.Value;
                if (c == null || tr == null)
                    continue;

                bool isHostile = c._taskforce != null && c._taskforce != strike._ownTaskforce &&
                                 strike._ownTaskforce.RelationshipTo(c._taskforce) == RelationsState.Hostile;
                if (!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
                    c is Vessel, c is LandUnit, c.IsDestroyed, tr.IsDormant.Value, tr.IsClassified, isHostile))
                {
                    continue;
                }

                if (!TryExtractPlottedGeo(tr, out GeoPosition geo, out float errNm) ||
                    errNm > AirOpsThreatRoutingMath.ValidTrackMaxErrorNm)
                {
                    continue;
                }

                bool inCluster = (strike._initialTargets != null && strike._initialTargets.Contains(c)) ||
                                 ((float)strike._targetGeoPos.GetDistance(geo) * AirOpsReachMath.NmiPerUnity <= radiusNm);
                if (!inCluster)
                    continue;

                float distNm = (float)leaderGeo.GetDistance(geo) * AirOpsReachMath.NmiPerUnity;
                if (distNm < nearestDistNm)
                {
                    nearestDistNm = distNm;
                    nearestErrorNm = errNm;
                    found = true;
                }
            }

            return found;
        }

        private static bool IsWingCriticalFuel(Aircraft ac)
        {
            if (ac == null || ac.IsDestroyed || ac._unlimitedFuel || ac.Ap == null)
                return false;
            if (ac.StateMachine?.CurrentState is BingoFuel)
                return true;
            return ac.Ap._maxFuel > 0f && ac.Ap._currentFuelMass <= Math.Max(ac.ReserveFuelKg * 1.15f, ac.Ap._maxFuel * 0.25f);
        }

        private static void PopulatePossibleTargetsFoW(AirStrike strike, List<ObjectBase> possibleTargets)
        {
            possibleTargets.Clear();
            if (strike._initialTargets != null)
            {
                for (int i = 0; i < strike._initialTargets.Count; i++)
                {
                    ObjectBase t = strike._initialTargets[i];
                    if (t != null && !t.IsDestroyed)
                        possibleTargets.Add(t);
                }
            }

            PlottingTable table = strike._ownTaskforce?.PlottingTable;
            if (table?.LocalVehicles == null)
                return;

            float radiusNm = Math.Max(25f, strike._airstrikeRadius * AirOpsReachMath.NmiPerUnity);
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle tr = kv.Value;
                if (c == null || c.IsDestroyed || tr == null || tr.IsDormant.Value || !tr.IsClassified)
                    continue;
                if (!(c is Vessel) && !(c is LandUnit))
                    continue;
                if (c._taskforce == null || c._taskforce == strike._ownTaskforce ||
                    strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                    continue;
                if (!TryExtractPlottedGeo(tr, out GeoPosition geo, out _))
                    continue;
                float distNm = (float)strike._targetGeoPos.GetDistance(geo) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= radiusNm && !possibleTargets.Contains(c))
                    possibleTargets.Add(c);
            }
        }

        private static int CollectKnownSamBubbles(
            Taskforce ownTf,
            GeoPosition originGeo,
            ThreatBubble2D[] buffer,
            int maxCount)
        {
            int count = 0;
            PlottingTable table = ownTf?.PlottingTable;
            if (table?.LocalVehicles == null || buffer == null || maxCount <= 0)
                return 0;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                if (count >= maxCount)
                    break;
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || track == null)
                    continue;
                bool isHostile = candidate._taskforce != null && candidate._taskforce != ownTf &&
                                 ownTf.RelationshipTo(candidate._taskforce) == RelationsState.Hostile;
                if (!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
                    candidate is Vessel, candidate is LandUnit, candidate.IsDestroyed, track.IsDormant.Value, track.IsClassified, isHostile))
                {
                    continue;
                }

                float samRangeNm = 0f;
                if (track.Identified.Value)
                {
                    samRangeNm = SeadAndEscortPatch.ReadStaticSamMaxRangeNm(candidate);
                }
                else if (candidate is LandUnit || (candidate is Vessel v && !(v.VP != null && v.VP._isCivilian)))
                {
                    samRangeNm = AirOpsStrikePlanMath.MediumSamFallbackRangeNm;
                }

                if (samRangeNm <= 0f || !float.IsFinite(samRangeNm))
                    continue;

                if (!TryExtractPlottedGeo(track, out GeoPosition knownPos, out _))
                    continue;

                GeoToLocalNm(originGeo, knownPos, out float xNm, out float zNm);
                buffer[count++] = new ThreatBubble2D(xNm, zNm, samRangeNm);
            }
            return count;
        }

        private static bool TryExtractPlottedGeo(Vehicle track, out GeoPosition geo, out float errorNm)
        {
            geo = default;
            errorNm = float.PositiveInfinity;
            if (track == null)
                return false;

            if (track.Position.HasValue)
                geo = track.Position.Value;
            else if (track.KnownUnityPosition.HasValue)
                geo = Utils.worldPositionFromUnityToLongLat(track.KnownUnityPosition.Value, Globals._currentCenterTile);
            else
                return false;

            if (track.PositionEstimate.HasValue && !double.IsNaN(track.PositionEstimate.Value.Item2.MajorStdDev))
                errorNm = (float)track.PositionEstimate.Value.Item2.MajorStdDev * 0.0005399568f;
            else
                errorNm = 5f;
            return true;
        }

        private static void GeoToLocalNm(GeoPosition origin, GeoPosition pt, out float xNm, out float zNm)
        {
            double dLat = pt._latitude - origin._latitude;
            double dLon = pt._longitude - origin._longitude;
            double cosLat = Math.Cos(origin._latitude * (Math.PI / 180.0));
            if (Math.Abs(cosLat) < 0.01) cosLat = 0.01;
            zNm = (float)(dLat * 60.0);
            xNm = (float)(dLon * 60.0 * cosLat);
        }

        private static GeoPosition LocalNmToGeo(GeoPosition origin, float xNm, float zNm)
        {
            double cosLat = Math.Cos(origin._latitude * (Math.PI / 180.0));
            if (Math.Abs(cosLat) < 0.01) cosLat = 0.01;
            double lat = origin._latitude + zNm / 60.0;
            double lon = origin._longitude + xNm / (60.0 * cosLat);
            return new GeoPosition(lat, lon, origin._height);
        }

        private static float ComputeStrikeIngressAltFt(
            AirStrike strike,
            GeoPosition unitPos,
            float distNm,
            out AirOpsFlightProfileMode mode)
        {
            Aircraft leaderAc = strike._attackFormation?.LeaderStation?.UnitObject as Aircraft;
            float cruiseAltFt = leaderAc != null ? ResolveCruiseAltitudeFt(leaderAc) : AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;

            InspectStrikeWeaponEnvelope(
                strike, out float maxRangeNm, out float minLaunchAltFt, out float maxLaunchAltFt, out float typicalFiringAltFt);
            if (maxRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                maxRangeNm = strike._maxRelevantWeaponRangeNM;

            EvaluateKnownSamClearanceNm(
                strike._ownTaskforce, unitPos, strike._targetGeoPos,
                out bool hasKnownSam, out float minClearanceNm, out float targetAreaSamNm);

            var input = new AirOpsIngressProfileInput(
                ToFlightStrikeKind(strike._type),
                distNm,
                maxRangeNm,
                targetAreaSamNm,
                hasKnownSam,
                minClearanceNm,
                cruiseAltFt,
                AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
                minLaunchAltFt,
                maxLaunchAltFt,
                typicalFiringAltFt);

            return AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in input, out mode);
        }

        internal static void EvaluateKnownSamClearanceNm(
            Taskforce ownTf,
            GeoPosition unitPos,
            GeoPosition targetPos,
            out bool hasKnownSam,
            out float minClearanceNm,
            out float targetAreaSamNm)
        {
            EvaluateSamGeometryInternal(
                ownTf, unitPos, targetPos, checkHomeBase: false, 0f,
                out hasKnownSam, out minClearanceNm, out targetAreaSamNm, out _, out _);
        }

        private static void EvaluateRtbSamContextNm(
            Taskforce ownTf,
            GeoPosition unitPos,
            GeoPosition homeBasePos,
            float clearanceBufferNm,
            out bool hasKnownSam,
            out float minClearanceNm,
            out float nearestLowThreatDistNm,
            out bool homeBaseCoversAllLowThreats)
        {
            EvaluateSamGeometryInternal(
                ownTf, unitPos, homeBasePos, checkHomeBase: true, clearanceBufferNm,
                out hasKnownSam, out minClearanceNm, out _,
                out nearestLowThreatDistNm, out homeBaseCoversAllLowThreats);
        }

        private static void EvaluateSamGeometryInternal(
            Taskforce ownTf,
            GeoPosition unitPos,
            GeoPosition targetOrHomePos,
            bool checkHomeBase,
            float clearanceBufferNm,
            out bool hasKnownSam,
            out float minClearanceNm,
            out float targetAreaSamNm,
            out float nearestLowThreatDistNm,
            out bool homeBaseCoversAllLowThreats)
        {
            hasKnownSam = false;
            minClearanceNm = float.MaxValue;
            targetAreaSamNm = 0f;
            nearestLowThreatDistNm = float.MaxValue;
            homeBaseCoversAllLowThreats = true;

            bool anyBlockingLowThreat = false;
            PlottingTable table = ownTf?.PlottingTable;
            if (table?.LocalVehicles == null)
            {
                homeBaseCoversAllLowThreats = false;
                return;
            }

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || track == null)
                    continue;
                bool isHostile = candidate._taskforce != null && candidate._taskforce != ownTf &&
                                 ownTf.RelationshipTo(candidate._taskforce) == RelationsState.Hostile;
                if (!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
                    candidate is Vessel, candidate is LandUnit, candidate.IsDestroyed, track.IsDormant.Value, track.IsClassified, isHostile))
                {
                    continue;
                }

                float samRangeNm = 0f;
                if (track.Identified.Value)
                {
                    samRangeNm = SeadAndEscortPatch.ReadStaticSamMaxRangeNm(candidate);
                }
                else if (candidate is LandUnit || (candidate is Vessel v && !(v.VP != null && v.VP._isCivilian)))
                {
                    samRangeNm = AirOpsStrikePlanMath.MediumSamFallbackRangeNm;
                }

                if (samRangeNm <= 0f || !float.IsFinite(samRangeNm))
                    continue;

                if (!TryExtractPlottedGeo(track, out GeoPosition knownPos, out _))
                    continue;

                hasKnownSam = true;
                float distToUnitNm = (float)unitPos.GetDistance(knownPos) * AirOpsReachMath.NmiPerUnity;
                float clearance = distToUnitNm - samRangeNm;
                if (clearance < minClearanceNm)
                    minClearanceNm = clearance;

                float distToRefNm = (float)knownPos.GetDistance(targetOrHomePos) * AirOpsReachMath.NmiPerUnity;
                if (distToRefNm <= samRangeNm && samRangeNm > targetAreaSamNm)
                    targetAreaSamNm = samRangeNm;

                if (checkHomeBase && clearance < clearanceBufferNm)
                {
                    anyBlockingLowThreat = true;
                    if (distToUnitNm < nearestLowThreatDistNm)
                        nearestLowThreatDistNm = distToUnitNm;

                    bool homeInsideThisSam = distToRefNm <= samRangeNm;
                    if (!homeInsideThisSam)
                        homeBaseCoversAllLowThreats = false;
                }
            }

            if (!anyBlockingLowThreat)
            {
                nearestLowThreatDistNm = 0f;
                homeBaseCoversAllLowThreats = false;
            }
        }

        internal static void InspectStrikeWeaponEnvelope(
            AirStrike strike,
            out float maxRangeNm,
            out float minLaunchAltFt,
            out float maxLaunchAltFt,
            out float typicalFiringAltFt)
        {
            maxRangeNm = 0f;
            minLaunchAltFt = 0f;
            maxLaunchAltFt = 0f;
            typicalFiringAltFt = -1f;

            if (strike?._attackAircraft == null)
                return;

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase ac = strike._attackAircraft[i];
                if (ac == null || ac.IsDestroyed || ac.AmmunitionAmountDictionary == null)
                    continue;

                foreach (KeyValuePair<string, int> kv in ac.AmmunitionAmountDictionary)
                {
                    if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                        continue;

                    Ammunition ammo = ac.getAmmunitionByName(kv.Key);
                    AmmunitionParameters ap = ammo?._ap;
                    if (ap == null || !IsRelevantWeaponForStrikeType(strike._type, ap))
                        continue;

                    float rangeNm = ap._launchRangesInUnity.y * AirOpsReachMath.NmiPerUnity;
                    if (rangeNm > maxRangeNm)
                    {
                        maxRangeNm = rangeNm;
                        minLaunchAltFt = Math.Max(0f, ap._launchAltitudesInUnity.x * UnityYToFeet);
                        maxLaunchAltFt = Math.Max(0f, ap._launchAltitudesInUnity.y * UnityYToFeet);
                        typicalFiringAltFt = ap._typicalFiringAlt;
                    }
                }
            }
        }

        private static bool IsRelevantWeaponForStrikeType(AirStrike.Type type, AmmunitionParameters ap)
        {
            if (ap._subType == Ammunition.Type.Fueltank)
                return false;

            if (type == AirStrike.Type.Bomb)
                return ap._type == Ammunition.Type.Bomb;

            if (type == AirStrike.Type.Missile)
            {
                if (ap._type != Ammunition.Type.Missile)
                    return false;
                bool isAsuw = ap._targetType == Ammunition.Target.ASuW || ap._secondaryTargetType == Ammunition.Target.ASuW;
                bool isLandAttack = ap._landAttack != null && ap._landAttack.Count > 0 &&
                                    !(ap._landAttack.Count == 1 && ap._landAttack[0] == Ammunition.LandAttack.None);
                return isAsuw || isLandAttack;
            }

            if (type == AirStrike.Type.SEAD)
            {
                return ap._type == Ammunition.Type.Missile &&
                       (ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                        ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                        ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming);
            }

            return false;
        }

        private static float ResolveCruiseAltitudeFt(Aircraft ac)
        {
            if (ac == null)
                return AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;

            float peakUnity = ac.PeakEfficiencyAltitude();
            float altFt = peakUnity > 0f ? peakUnity * UnityYToFeet : 0f;
            if (altFt <= 0f && ac.Ap != null)
                altFt = ac.Ap._cruiseAltitudeFeet;
            if (float.IsNaN(altFt) || float.IsInfinity(altFt) || altFt <= 0f)
                altFt = AirOpsFlightProfileMath.DefaultCruiseAltitudeFt;

            return Mathf.Clamp(altFt, MinCruiseAltFt, MaxCruiseAltFt);
        }

        internal static AirOpsStrikeKind ToFlightStrikeKind(AirStrike.Type type)
        {
            switch (type)
            {
                case AirStrike.Type.Missile:
                    return AirOpsStrikeKind.Missile;
                case AirStrike.Type.SEAD:
                    return AirOpsStrikeKind.Sead;
                default:
                    return AirOpsStrikeKind.Bomb;
            }
        }

        private static void UpdateWaypointHeights(Aircraft ac, float retreatAltUnity, float homeAltUnity)
        {
            if (ac?._userRoot?.TaskViewModels == null)
                return;

            for (int i = 0; i < ac._userRoot.TaskViewModels.Count; i++)
            {
                var task = ac._userRoot.TaskViewModels[i]?.Task;
                if (!(task is GoToWaypointTask wpTask))
                    continue;

                string name = wpTask.wpName?.value;
                if (retreatAltUnity >= 0f && string.Equals(name, "WP_Retreat", StringComparison.Ordinal))
                {
                    GeoPosition wp = wpTask.WaypointPosition;
                    wp._height = retreatAltUnity;
                    wpTask.WaypointPosition = wp;
                }
                else if (homeAltUnity >= 0f && string.Equals(name, "WP_Homebase", StringComparison.Ordinal))
                {
                    GeoPosition wp = wpTask.WaypointPosition;
                    wp._height = homeAltUnity;
                    wpTask.WaypointPosition = wp;
                }
            }
        }
    }
}
