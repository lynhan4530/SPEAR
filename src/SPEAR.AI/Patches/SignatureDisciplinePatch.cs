#nullable disable
using System;
using System.Collections.Generic;
using AircraftStates;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using DynamicRcsMod.Core;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Enforces IR dry-thrust discipline on transit/patrol/loiter/CAP/egress aircraft states
    /// and RCS stealth aspect + internal weapon bay-door discipline for low-RCS / internal-bay
    /// airframes via direct calls into SPEAR.RCS (no reflection). Zero allocations on hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class SignatureDisciplinePatch
    {
        private const double DisciplineCheckIntervalSec = 1.0;
        private const float StealthAspectMaxConeDeg = 25.0f;
        private const float StealthAspectEngageMaxOffTrackDeg = 65.0f;
        private const float StealthAspectMinDistToWpNm = 12.0f;
        private const float StealthAspectMinHeadingShiftDeg = 2.0f;

        private static readonly Dictionary<int, double> _lastCheckTime = new Dictionary<int, double>(64);
        private static double _lastGlobalTime = -1.0;

        internal static void Reset()
        {
            _lastCheckTime.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void RemoveUnit(int unitId)
        {
            _lastCheckTime.Remove(unitId);
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. Dry-thrust enforcement on patrol / loiter / CAP / AEW entries
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(CAP), nameof(CAP.onEnter))]
        [HarmonyPostfix]
        private static void CapOnEnterPostfix(CAP __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        [HarmonyPatch(typeof(CAP), nameof(CAP.onUpdate))]
        [HarmonyPostfix]
        private static void CapOnUpdatePostfix(CAP __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        [HarmonyPatch(typeof(CombatAirPatrol), nameof(CombatAirPatrol.onEnter))]
        [HarmonyPostfix]
        private static void CombatAirPatrolOnEnterPostfix(CombatAirPatrol __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        [HarmonyPatch(typeof(Loitering), nameof(Loitering.onEnter))]
        [HarmonyPostfix]
        private static void LoiteringOnEnterPostfix(Loitering __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        [HarmonyPatch(typeof(AirborneEarlyWarningOrbit), nameof(AirborneEarlyWarningOrbit.onEnter))]
        [HarmonyPostfix]
        private static void AewOrbitOnEnterPostfix(AirborneEarlyWarningOrbit __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        [HarmonyPatch(typeof(AirborneEarlyWarningLine), nameof(AirborneEarlyWarningLine.onEnter))]
        [HarmonyPostfix]
        private static void AewLineOnEnterPostfix(AirborneEarlyWarningLine __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol), nameof(AircraftStates.MaritimePatrol.onEnter))]
        [HarmonyPostfix]
        private static void MaritimePatrolOnEnterPostfix(AircraftStates.MaritimePatrol __instance)
        {
            EnforceDryThrustIfAllowed(__instance?._aircraft);
        }

        // -----------------------------------------------------------------
        // 2. Periodic dry-thrust & AI stealth frontal-aspect bias (1 Hz)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void AircraftOnFixedUpdatePostfix(Aircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.IsDestroyed || !__instance._isInFlight)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int uid = __instance.UniqueID;
            if (_lastCheckTime.TryGetValue(uid, out double last) && (now - last) < DisciplineCheckIntervalSec)
                return;
            _lastCheckTime[uid] = now;

            // Clamp AB down to dry MIL when in non-evasion, non-intercept states.
            EnforceDryThrustIfAllowed(__instance);

            // AI-only frontal-aspect ingress steering for low-RCS airframes (never fight manual player orders).
            if (!__instance.IsPlayerObject && !__instance.FollowingFormation)
            {
                TryApplyStealthAspectBias(__instance);
            }
        }

        internal static void EnforceDryThrustIfAllowed(Aircraft aircraft)
        {
            if (!AiPlugin.IsActive || aircraft == null || aircraft.IsDestroyed || !aircraft._isInFlight)
                return;

            if (aircraft.Ap == null || !aircraft.Ap._hasAfterburner ||
                aircraft.Ap._speedValuesInMach == null || aircraft.Ap._speedValuesInMach.Length == 0)
            {
                return;
            }

            IState current = aircraft.StateMachine?.CurrentState;
            if (current == null)
                return;

            bool inEvasion = current is AdvancedMissileEvasion;
            bool inActiveIntercept = IsActiveCombatSpeedState(current);
            bool isPlayerSpeedLocked = aircraft.IsPlayerObject && !aircraft.AllowCombatSpeedControl;

            if (!AiSignatureAndDefenseMath.ShouldClampToDryThrust(inEvasion, inActiveIntercept, isPlayerSpeedLocked))
                return;

            if (!IsNonCombatCruiseState(current))
                return;

            int maxDryStep = FuelPlanning.MaxDryStep(aircraft.Ap);
            if (aircraft._telegraph > maxDryStep)
            {
                int targetStep = AiSignatureAndDefenseMath.ComputeClampedDryStep(aircraft._telegraph, maxDryStep);
                aircraft.setTelegraph(AiEvasionMath.ToSetTelegraphArg(targetStep, maxDryStep));
            }
        }

        private static bool IsActiveCombatSpeedState(IState state)
        {
            return state is Intercept ||
                   state is EngageAirContact ||
                   state is MoveToEngage ||
                   state is MoveToEngagementPosition ||
                   state is DefendAgainstFighter ||
                   state is PressAfterShot ||
                   state is Separate ||
                   state is EngageSurfaceContact;
        }

        private static bool IsNonCombatCruiseState(IState state)
        {
            return state is CAP ||
                   state is CombatAirPatrol ||
                   state is Loitering ||
                   state is MovingInFormation ||
                   state is AirborneEarlyWarningOrbit ||
                   state is AirborneEarlyWarningLine ||
                   state is AircraftStates.ReturnToBase ||
                   state is BingoFuel ||
                   state is TankerAnchor ||
                   state is AircraftStates.Default ||
                   state is AircraftStates.MaritimePatrol ||
                   state is MPA ||
                   state is Winchester;
        }

        private static void TryApplyStealthAspectBias(Aircraft aircraft)
        {
            if (!DynamicRcsManager.TryGetProfile(aircraft.UniqueID, out UnitRcsProfile profile) ||
                profile == null || !profile.IsStealthAirframe)
            {
                return;
            }

            IState current = aircraft.StateMachine?.CurrentState;
            if (current is not MoveToEngage && current is not MoveToEngagementPosition && current is not Intercept)
                return;

            if (!aircraft.CommandPosition.HasValue || !aircraft.Position.HasValue)
                return;

            GeoPosition myGeo = aircraft.Position.Value;
            GeoPosition wpGeo = aircraft.CommandPosition.Value;
            (float cmdHeading, float wpDistMeters) = myGeo.HeadingRangeMeters(wpGeo);
            float wpDistNm = wpDistMeters / 1852.0f;
            if (!float.IsFinite(wpDistNm) || wpDistNm <= StealthAspectMinDistToWpNm)
                return;

            if (!AiObservationHelper.IsEwWarningActive)
                return;

            List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
            warnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(aircraft, warnings);
            if (warnings.Count == 0)
                return;

            // Strictly rank RWR threats using observable warning state and signal strength
            // (never peek hidden emitter transform.position for true range).
            bool foundThreat = false;
            float bestBearing = 0f;
            int bestRank = -1;
            float bestStrength = float.NegativeInfinity;

            for (int i = 0; i < warnings.Count; i++)
            {
                RadarWarningSnapshot snap = warnings[i];
                if (snap.State == WarningThreatState.None)
                    continue;

                float bearing = snap.TrueDisplayBearingDeg;
                if (!float.IsFinite(bearing))
                    continue;

                int rank = (int)snap.State;
                float strength = float.IsFinite(snap.Strength) ? snap.Strength : 0f;
                if (rank > bestRank || (rank == bestRank && strength > bestStrength))
                {
                    bestRank = rank;
                    bestStrength = strength;
                    bestBearing = bearing;
                    foundThreat = true;
                }
            }
            warnings.Clear();

            if (!foundThreat)
                return;

            float offTrack = MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(cmdHeading - bestBearing));
            if (offTrack > StealthAspectEngageMaxOffTrackDeg)
                return;

            float biasedHeading = AiSignatureAndDefenseMath.ComputeFrontalAspectSteeringDeg(
                cmdHeading, bestBearing, StealthAspectMaxConeDeg);
            if (MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(biasedHeading - cmdHeading)) < StealthAspectMinHeadingShiftDeg)
                return;

            GeoPosition biasedGeo = myGeo.GeoOffsetByDistanceOnHeading(wpDistNm, biasedHeading);
            biasedGeo._height = wpGeo._height;
            aircraft.CommandPosition = biasedGeo;
        }

        // -----------------------------------------------------------------
        // 3. Pre-launch internal bay-door hold for stealth / bay airframes
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(WeaponSystemHardpoint), nameof(WeaponSystemHardpoint.openSystem))]
        [HarmonyPrefix]
        private static bool HardpointOpenSystemPrefix(WeaponSystemHardpoint __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            if (__instance._baseObject is not Aircraft aircraft || aircraft.IsDestroyed || !aircraft._isInFlight)
                return true;

            if (aircraft._playerCommandOverride)
                return true;

            if (!DynamicRcsManager.TryGetProfile(aircraft.UniqueID, out UnitRcsProfile profile) ||
                profile == null || (!profile.IsStealthAirframe && profile.InternalBaySystems.Length == 0))
            {
                return true;
            }

            if (!DynamicRcsManager.IsInternalBay(__instance))
                return true;

            bool isLockedOrInSalvo =
                __instance._systemState == WeaponSystem.SystemState.OpeningSystem ||
                __instance._systemState == WeaponSystem.SystemState.SystemOpen ||
                __instance._engageState == WeaponSystem.EngageState.OnRailWarmup ||
                __instance._engageState == WeaponSystem.EngageState.PrelaunchSensorAlignment ||
                __instance._engageState == WeaponSystem.EngageState.PrelaunchSensorCheck;

            float maxRangeUnity = __instance._takenEngageTask != null ? __instance._takenEngageTask.MaxRange : 0f;
            float distNm = __instance._distanceToTarget * RacetrackAndShotCallerMath.UnityToNmi;
            float maxRangeNm = maxRangeUnity * RacetrackAndShotCallerMath.UnityToNmi;

            if (AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(distNm, maxRangeNm, isLockedOrInSalvo))
            {
                // Restore TargetTooFarToOpenSystem so DynamicRcsManager doesn't bloom RCS
                // from WeaponSystemHardpoint setting EngageState.OpeningSystem right before calling openSystem().
                __instance._engageState = WeaponSystem.EngageState.TargetTooFarToOpenSystem;
                __result = false;
                return false;
            }

            return true;
        }
    }
}
