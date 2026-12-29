#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Replaces omniscient enemy-torpedo peeks in VesselStates.TorpedoEvasion and
    /// SubmarineStates.TorpedoEvasion with strictly observable PlottingTable / acoustic cues:
    /// - Zero reads of _seeker._strongestSensorEcho, _contactsInRange, _onWire, _ap._seekerFOV,
    ///   _ap._maxDepthUnity, enemy torpedo depth/layer, or torpedo.UnityVelocityVector.
    /// - Fixes the dead _onWire exit branch in VesselStates.TorpedoEvasion.
    /// - Own-bathythermograph depth selection (preset 5 if above layer, else preset 6) with
    ///   100 ft seabed clearance clamp for submarines.
    /// - ReactionTime.SoftKillReadyAfter OODA gating + 30 s cooldown + _testIsUnitDefenseActive
    ///   on noisemakers in both surface and submarine evasion.
    /// - Fixes empty SubmarineStates.TorpedoEvasion.onExit() to clear CurrentOrderText,
    ///   reset _panicMode, and release AiAswRuntimeState tracking.
    /// </summary>
    [HarmonyPatch]
    internal static class AswTorpedoEvasionPatch
    {
        private const double TrendSampleIntervalSec = 1.0;

        private static readonly AccessTools.FieldRef<VesselStates.TorpedoEvasion, Vessel> RefVessel =
            AccessTools.FieldRefAccess<VesselStates.TorpedoEvasion, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.TorpedoEvasion, Torpedo> RefVesselTorp =
            AccessTools.FieldRefAccess<VesselStates.TorpedoEvasion, Torpedo>("_torpedoToEvade");
        private static readonly AccessTools.FieldRef<VesselStates.TorpedoEvasion, double> RefVesselEvadedTime =
            AccessTools.FieldRefAccess<VesselStates.TorpedoEvasion, double>("_torpedoEvadedTime");
        private static readonly AccessTools.FieldRef<VesselStates.TorpedoEvasion, double> RefVesselNmTime =
            AccessTools.FieldRefAccess<VesselStates.TorpedoEvasion, double>("_noisemakerLaunchedTime");
        private static readonly AccessTools.FieldRef<VesselStates.TorpedoEvasion, float> RefVesselNmInterval =
            AccessTools.FieldRefAccess<VesselStates.TorpedoEvasion, float>("_noisemakerLaunchInterval");
        private static readonly AccessTools.FieldRef<VesselStates.TorpedoEvasion, float> RefVesselEvBearing =
            AccessTools.FieldRefAccess<VesselStates.TorpedoEvasion, float>("_evasionBearing");
        private static readonly Action<VesselStates.TorpedoEvasion, bool> SetVesselFinished =
            CreateFinishedSetter<VesselStates.TorpedoEvasion>();

        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, Submarine> RefSub =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, Submarine>("_submarine");
        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, Torpedo> RefSubTorp =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, Torpedo>("_torpedoToEvade");
        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, double> RefSubEvadedTime =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, double>("_torpedoEvadedTime");
        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, double> RefSubNmTime =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, double>("_noisemakerLaunchedTime");
        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, double> RefSubNmInterval =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, double>("_noisemakerLaunchInterval");
        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, float> RefSubTurnBias =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, float>("_noisemakerTurnBias");
        private static readonly AccessTools.FieldRef<SubmarineStates.TorpedoEvasion, bool> RefSubDeepDive =
            AccessTools.FieldRefAccess<SubmarineStates.TorpedoEvasion, bool>("_deepDiveEvasion");
        private static readonly Action<SubmarineStates.TorpedoEvasion, bool> SetSubFinished =
            CreateFinishedSetter<SubmarineStates.TorpedoEvasion>();

        private static Action<TState, bool> CreateFinishedSetter<TState>()
        {
            MethodInfo setter = AccessTools.PropertySetter(typeof(TState), "IsFinished");
            if (setter == null)
                return null;
            return (Action<TState, bool>)Delegate.CreateDelegate(typeof(Action<TState, bool>), setter);
        }

        /// <summary>
        /// Observable underwater active sonar emission check (matches Torpedo.updateSonarSound).
        /// Active acoustic pings are audible in water; passive seekers and wire state are not.
        /// </summary>
        internal static bool IsTorpedoAudiblyActivePinging(Torpedo torpedo)
        {
            if (torpedo == null || torpedo.IsDestroyed || torpedo._seeker == null)
                return false;

            if (torpedo.transform.position.y >= 0f)
                return false;

            if (torpedo._seeker is ActiveSonarSeeker activeSeeker)
                return activeSeeker.isActive();

            if (torpedo._seeker is ActivePassiveSonarSeeker apSeeker)
                return apSeeker.isActive() && apSeeker.ActiveMode.Value;

            return false;
        }

        private static bool TryObserveTorpedoThreat(
            ObjectBase unit,
            Torpedo torpedo,
            ref AiAswRuntimeState.TorpedoEvasionObs obs,
            double now,
            out float bearingOffBowDeg,
            out float estimatedRangeNm,
            out bool isClosing,
            out bool isActivePing,
            out float nonClosingElapsedSec,
            out float bearingRateDegPerSec)
        {
            bearingOffBowDeg = 0f;
            estimatedRangeNm = float.NaN;
            isClosing = false;
            isActivePing = false;
            nonClosingElapsedSec = 0f;
            bearingRateDegPerSec = 0f;

            if (unit == null || torpedo == null || torpedo.IsDestroyed)
                return false;

            if (obs.TorpedoId != torpedo.UniqueID)
            {
                // Preserve FirstObservedTime (crew is already alerted); reset range/bearing/depth latch for new threat.
                obs.TorpedoId = torpedo.UniqueID;
                obs.HasLastRange = false;
                obs.LastRangeNm = -1f;
                obs.LastRangeSampleTime = now;
                obs.LastIsClosing = true;
                obs.HasLastBearing = false;
                obs.LastBearingSampleTime = now;
                obs.LastBearingRateDegPerSec = 0f;
                obs.NonClosingSinceTime = now;
                obs.HasEntryAlt = false;
            }

            isActivePing = IsTorpedoAudiblyActivePinging(torpedo);
            obs.LastActivePing = isActivePing;

            Vector3 ownPos = unit.transform.position;
            Vector3 ownFwd = unit.transform.forward;

            Vehicle vehicle = unit._taskforce?.PlottingTable?.VehicleForObject(torpedo);
            bool hasTrack = false;

            if (vehicle != null && vehicle.KnownUnityPosition.HasValue)
            {
                hasTrack = true;
                Vector3 estPos = vehicle.KnownUnityPosition.Value;
                bearingOffBowDeg = 0f - Utils.calculateYawToTarget(ownFwd, ownPos, estPos);

                float dx = estPos.x - ownPos.x;
                float dz = estPos.z - ownPos.z;
                estimatedRangeNm = Mathf.Sqrt(dx * dx + dz * dz) * AiAswMath.UnityToNmi;
                obs.LastEstimatedRangeNm = estimatedRangeNm;

                if (!obs.HasLastRange)
                {
                    obs.HasLastRange = true;
                    obs.LastRangeNm = estimatedRangeNm;
                    obs.LastRangeSampleTime = now;
                    obs.LastIsClosing = true;
                }
                else if (now - obs.LastRangeSampleTime >= TrendSampleIntervalSec)
                {
                    obs.LastIsClosing = AiAswMath.EvaluateClosingTrend(
                        obs.LastRangeNm, estimatedRangeNm, obs.LastIsClosing, 0.01f);
                    obs.LastRangeNm = estimatedRangeNm;
                    obs.LastRangeSampleTime = now;
                }

                isClosing = obs.LastIsClosing;
            }
            else if (unit.ThreatingTorpedo == torpedo)
            {
                // Bearing-only acoustic alert already surfaced by sensor-gated CIC:
                // normalize to a horizontal unit vector so raw range/depth/velocity are never read.
                Vector3 rawDelta = torpedo.transform.position - ownPos;
                float horizLen = Mathf.Sqrt(rawDelta.x * rawDelta.x + rawDelta.z * rawDelta.z);
                if (horizLen > 1e-4f)
                {
                    hasTrack = true;
                    Vector3 unitBearingTarget = new Vector3(
                        ownPos.x + rawDelta.x / horizLen,
                        ownPos.y,
                        ownPos.z + rawDelta.z / horizLen);
                    bearingOffBowDeg = 0f - Utils.calculateYawToTarget(ownFwd, ownPos, unitBearingTarget);
                    estimatedRangeNm = float.NaN;
                    obs.LastEstimatedRangeNm = -1f;
                    isClosing = true;
                }
            }
            else
            {
                obs.LastEstimatedRangeNm = -1f;
            }

            if (hasTrack)
            {
                if (!obs.HasLastBearing)
                {
                    obs.HasLastBearing = true;
                    obs.LastBearingOffBowDeg = bearingOffBowDeg;
                    obs.LastBearingSampleTime = now;
                    obs.LastBearingRateDegPerSec = 0f;
                }
                else if (now - obs.LastBearingSampleTime >= TrendSampleIntervalSec)
                {
                    float dt = (float)(now - obs.LastBearingSampleTime);
                    if (dt > 1e-3f)
                    {
                        obs.LastBearingRateDegPerSec =
                            AiAswMath.WrapAngleDeg(bearingOffBowDeg - obs.LastBearingOffBowDeg) / dt;
                    }
                    obs.LastBearingOffBowDeg = bearingOffBowDeg;
                    obs.LastBearingSampleTime = now;
                }
                bearingRateDegPerSec = obs.LastBearingRateDegPerSec;
            }

            if (!hasTrack || (!isClosing && !isActivePing))
            {
                nonClosingElapsedSec = (float)Math.Max(0.0, now - obs.NonClosingSinceTime);
            }
            else
            {
                obs.NonClosingSinceTime = now;
                nonClosingElapsedSec = 0f;
            }

            return hasTrack;
        }

        // -----------------------------------------------------------------
        // 1. VesselStates.TorpedoEvasion
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(VesselStates.TorpedoEvasion), nameof(VesselStates.TorpedoEvasion.onEnter))]
        [HarmonyPrefix]
        private static bool VesselTorpedoEvasionOnEnterPrefix(VesselStates.TorpedoEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVessel == null || SetVesselFinished == null)
                return true;

            Vessel vessel = RefVessel(__instance);
            if (vessel == null)
                return false;

            DM.I($"{vessel.getUIDAndName()}: TorpedoEvasion ({GameTime.missionElapsedTime:0})");
            vessel.CurrentOrderText.Value = Singleton<LanguageResourceHandler>.Instance.getText("Status", "TorpedoEvasion");
            SetVesselFinished(__instance, false);

            Torpedo torp = vessel.ThreatingTorpedo;
            if (RefVesselTorp != null)
                RefVesselTorp(__instance) = torp;

            double now = GameTime.missionElapsedTime;
            if (RefVesselEvadedTime != null)
                RefVesselEvadedTime(__instance) = now;
            // Do not bypass ReactionTime.SoftKillReadyAfter with an instant 0 s launch on entry.
            if (RefVesselNmTime != null)
                RefVesselNmTime(__instance) = now - 1000.0;

            AiAswRuntimeState.BeginTorpedoEvasion(vessel.UniqueID, torp != null ? torp.UniqueID : -1, now);
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.TorpedoEvasion), nameof(VesselStates.TorpedoEvasion.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool VesselTorpedoEvasionFixedUpdatePrefix(VesselStates.TorpedoEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVessel == null || SetVesselFinished == null)
                return true;

            Vessel vessel = RefVessel(__instance);
            if (vessel == null)
                return false;

            if (!Globals._testIsUnitDefenseActive)
            {
                SetVesselFinished(__instance, true);
                return false;
            }

            Torpedo torp = RefVesselTorp != null ? RefVesselTorp(__instance) : null;
            if (vessel.ThreatingTorpedo != null && !vessel.ThreatingTorpedo.IsDestroyed)
            {
                torp = vessel.ThreatingTorpedo;
                if (RefVesselTorp != null)
                    RefVesselTorp(__instance) = torp;
            }

            if (torp == null || torp.IsDestroyed)
            {
                SetVesselFinished(__instance, true);
                return false;
            }

            double now = GameTime.missionElapsedTime;
            AiAswRuntimeState.CheckClockReset(now);
            if (!AiAswRuntimeState.TryGetTorpedoEvasion(vessel.UniqueID, out AiAswRuntimeState.TorpedoEvasionObs obs) || !obs.Active)
            {
                AiAswRuntimeState.BeginTorpedoEvasion(vessel.UniqueID, torp.UniqueID, now);
                AiAswRuntimeState.TryGetTorpedoEvasion(vessel.UniqueID, out obs);
            }

            bool hasTrack = TryObserveTorpedoThreat(
                vessel, torp, ref obs, now,
                out float bearingOffBowDeg,
                out float estimatedRangeNm,
                out bool isClosing,
                out bool isActivePing,
                out float nonClosingElapsedSec,
                out float bearingRateDegPerSec);

            if (RefVesselEvadedTime != null)
                RefVesselEvadedTime(__instance) = obs.NonClosingSinceTime;

            float evasionBearing = RefVesselEvBearing != null ? RefVesselEvBearing(__instance) : 100f;
            SurfaceTorpedoEvasionDecision decision = AiAswMath.EvaluateSurfaceTorpedoEvasion(
                hasTrack: hasTrack,
                bearingOffBowDeg: bearingOffBowDeg,
                estimatedRangeNm: estimatedRangeNm,
                isClosing: isClosing,
                isActivePing: isActivePing,
                nonClosingElapsedSec: nonClosingElapsedSec,
                crossingBearingRateDegPerSec: bearingRateDegPerSec,
                evasionBearingDeg: evasionBearing,
                safeExitRangeNm: 3.0f,
                sustainedExitSec: 120f);

            float nmInterval = RefVesselNmInterval != null && RefVesselNmInterval(__instance) > 0f
                ? RefVesselNmInterval(__instance)
                : 30f;

            if (decision.ShouldAttemptNoisemaker &&
                Globals._testIsUnitDefenseActive &&
                now - obs.LastNoisemakerTime >= (double)nmInterval &&
                ReactionTime.SoftKillReadyAfter((float)Math.Max(0.0, now - obs.FirstObservedTime), vessel))
            {
                obs.LastNoisemakerTime = now;
                if (RefVesselNmTime != null)
                    RefVesselNmTime(__instance) = now;
                vessel.launchNoisemaker();
            }

            vessel.setTelegraph(decision.Telegraph);
            vessel.setRudderAngle(decision.RudderDeg);

            AiAswRuntimeState.SetTorpedoEvasion(vessel.UniqueID, in obs);

            if (decision.ShouldFinish)
                SetVesselFinished(__instance, true);

            return false;
        }

        [HarmonyPatch(typeof(VesselStates.TorpedoEvasion), nameof(VesselStates.TorpedoEvasion.onExit))]
        [HarmonyPostfix]
        private static void VesselTorpedoEvasionOnExitPostfix(VesselStates.TorpedoEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVessel == null)
                return;

            Vessel vessel = RefVessel(__instance);
            if (vessel != null)
                AiAswRuntimeState.ClearTorpedoEvasion(vessel.UniqueID);
        }

        // -----------------------------------------------------------------
        // 2. SubmarineStates.TorpedoEvasion
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(SubmarineStates.TorpedoEvasion), nameof(SubmarineStates.TorpedoEvasion.onEnter))]
        [HarmonyPrefix]
        private static bool SubmarineTorpedoEvasionOnEnterPrefix(SubmarineStates.TorpedoEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSub == null || SetSubFinished == null)
                return true;

            Submarine sub = RefSub(__instance);
            if (sub == null)
                return false;

            DM.I($"{sub.getUIDAndName()}: TorpedoEvasion ({GameTime.missionElapsedTime:0})");
            SetSubFinished(__instance, false);
            if (RefSubDeepDive != null)
                RefSubDeepDive(__instance) = false;
            if (RefSubTurnBias != null)
                RefSubTurnBias(__instance) = 0f;
            __instance._panicMode = false;

            Torpedo torp = sub.ThreatingTorpedo;
            if (RefSubTorp != null)
                RefSubTorp(__instance) = torp;

            double now = GameTime.missionElapsedTime;
            if (RefSubEvadedTime != null)
                RefSubEvadedTime(__instance) = now;
            if (RefSubNmTime != null)
                RefSubNmTime(__instance) = now - 1000.0;

            sub.CurrentOrderText.Value = Singleton<LanguageResourceHandler>.Instance.getText("BottomRow", "Status_TorpedoEvasion");

            AiAswRuntimeState.BeginTorpedoEvasion(sub.UniqueID, torp != null ? torp.UniqueID : -1, now);
            if (AiAswRuntimeState.TryGetTorpedoEvasion(sub.UniqueID, out AiAswRuntimeState.TorpedoEvasionObs obs))
            {
                obs.HasEntryAlt = true;
                obs.EntryAltUnity = sub.transform.position.y;
                AiAswRuntimeState.SetTorpedoEvasion(sub.UniqueID, in obs);
            }

            return false;
        }

        [HarmonyPatch(typeof(SubmarineStates.TorpedoEvasion), nameof(SubmarineStates.TorpedoEvasion.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool SubmarineTorpedoEvasionFixedUpdatePrefix(SubmarineStates.TorpedoEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSub == null || SetSubFinished == null)
                return true;

            Submarine sub = RefSub(__instance);
            if (sub == null)
                return false;

            if (!Globals._testIsUnitDefenseActive)
            {
                SetSubFinished(__instance, true);
                return false;
            }

            Torpedo torp = RefSubTorp != null ? RefSubTorp(__instance) : null;
            if (sub.ThreatingTorpedo != null && !sub.ThreatingTorpedo.IsDestroyed)
            {
                torp = sub.ThreatingTorpedo;
                if (RefSubTorp != null)
                    RefSubTorp(__instance) = torp;
            }

            if (torp == null || torp.IsDestroyed)
            {
                SetSubFinished(__instance, true);
                return false;
            }

            double now = GameTime.missionElapsedTime;
            AiAswRuntimeState.CheckClockReset(now);
            if (!AiAswRuntimeState.TryGetTorpedoEvasion(sub.UniqueID, out AiAswRuntimeState.TorpedoEvasionObs obs) || !obs.Active)
            {
                AiAswRuntimeState.BeginTorpedoEvasion(sub.UniqueID, torp.UniqueID, now);
                AiAswRuntimeState.TryGetTorpedoEvasion(sub.UniqueID, out obs);
            }

            bool hasTrack = TryObserveTorpedoThreat(
                sub, torp, ref obs, now,
                out float bearingOffBowDeg,
                out float estimatedRangeNm,
                out bool isClosing,
                out bool isActivePing,
                out float nonClosingElapsedSec,
                out _);

            if (!obs.HasEntryAlt)
            {
                obs.HasEntryAlt = true;
                obs.EntryAltUnity = sub.transform.position.y;
            }

            if (RefSubEvadedTime != null)
                RefSubEvadedTime(__instance) = obs.NonClosingSinceTime;

            // Strictly own bathythermograph + own seabed height (never torpedo depth/layer/crush depth).
            float ownLayerHeight = Singleton<SeaPower.Environment>.Instance != null
                ? Singleton<SeaPower.Environment>.Instance.getLayerHeight(sub._geoPosition)
                : 0f;
            float seabedHeight = TerrainUtils.GetHeightAt(sub._geoPosition);
            float preset5Feet = sub.GetPresetDepthFeet(5);
            float preset6Feet = sub.GetPresetDepthFeet(6);

            SubmarineTorpedoEvasionDecision decision = AiAswMath.EvaluateSubmarineTorpedoEvasion(
                hasTrack: hasTrack,
                bearingOffBowDeg: bearingOffBowDeg,
                estimatedRangeNm: estimatedRangeNm,
                isClosing: isClosing,
                isActivePing: isActivePing,
                nonClosingElapsedSec: nonClosingElapsedSec,
                noisemakerTurnBiasDeg: obs.TurnBiasDeg,
                ownAltUnity: obs.EntryAltUnity,
                ownLayerHeightUnity: ownLayerHeight,
                presetDepth5Feet: preset5Feet,
                presetDepth6Feet: preset6Feet,
                seabedHeightUnity: seabedHeight,
                closeRangeNm: 2.0f,
                sustainedExitSec: 60f);

            double nmInterval = RefSubNmInterval != null && RefSubNmInterval(__instance) > 0.0
                ? RefSubNmInterval(__instance)
                : 30.0;

            if (decision.ShouldAttemptNoisemaker &&
                Globals._testIsUnitDefenseActive &&
                now - obs.LastNoisemakerTime >= nmInterval &&
                ReactionTime.SoftKillReadyAfter((float)Math.Max(0.0, now - obs.FirstObservedTime), sub))
            {
                obs.LastNoisemakerTime = now;
                if (RefSubNmTime != null)
                    RefSubNmTime(__instance) = now;
                sub.launchNoisemaker();
                obs.TurnBiasDeg = obs.TurnBiasDeg > 0f ? -20f : 20f;
                if (RefSubTurnBias != null)
                    RefSubTurnBias(__instance) = obs.TurnBiasDeg;
            }

            if (RefSubDeepDive != null)
                RefSubDeepDive(__instance) = decision.UseDeepTestDepth;

            __instance._panicMode = decision.PanicMode;
            obs.PanicMode = decision.PanicMode;
            obs.UseDeepTestDepth = decision.UseDeepTestDepth;
            obs.SeabedClamped = decision.ShouldClampSeabed;

            if (decision.ShouldClampSeabed)
                sub.setDepth(0f - decision.SafeTargetAltUnity);
            else
                sub.setPresetDepth(decision.UseDeepTestDepth ? 6 : 5);

            sub.setTelegraph(decision.Telegraph);
            sub.setRudderAngle(decision.RudderDeg);

            AiAswRuntimeState.SetTorpedoEvasion(sub.UniqueID, in obs);

            if (decision.ShouldFinish)
                SetSubFinished(__instance, true);

            return false;
        }

        [HarmonyPatch(typeof(SubmarineStates.TorpedoEvasion), nameof(SubmarineStates.TorpedoEvasion.onExit))]
        [HarmonyPrefix]
        private static bool SubmarineTorpedoEvasionOnExitPrefix(SubmarineStates.TorpedoEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSub == null)
                return true;

            __instance._panicMode = false;
            Submarine sub = RefSub(__instance);
            if (sub != null)
            {
                sub.CurrentOrderText.Value = "";
                AiAswRuntimeState.ClearTorpedoEvasion(sub.UniqueID);
            }
            return false;
        }
    }
}
