#nullable disable
using System;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Live sea-skimmer wave-crest strike hazard and modern digital radalt adaptive sea-state floor.
    /// Zero-GC per tick; dispatches LandAttackNavPatch from the shared Missile.OnFixedUpdate postfix.
    /// </summary>
    [HarmonyPatch(typeof(Missile), nameof(Missile.OnFixedUpdate))]
    internal static class SeaSkimmerWaveHazardPatch
    {
        private static readonly AccessTools.FieldRef<WeaponBase, bool> RefIsLaunched =
            AccessTools.FieldRefAccess<WeaponBase, bool>("_isLaunched");

        [HarmonyPostfix]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance.IsDestroyed || __instance._ap == null)
                return;

            if (RefIsLaunched != null && !RefIsLaunched(__instance))
                return;

            if (__instance._checkForWaterExit)
                return;

            WeaponBase.FlightStage stage = __instance._flightStage;
            if (stage == WeaponBase.FlightStage.None
                || stage == WeaponBase.FlightStage.Launch
                || stage == WeaponBase.FlightStage.GoToSurface
                || stage == WeaponBase.FlightStage.SurfaceWaterEntry
                || stage == WeaponBase.FlightStage.UnderwaterLaunch
                || stage == WeaponBase.FlightStage.AboveWaterLaunch
                || stage == WeaponBase.FlightStage.TorpedoAboveWaterPhase
                || stage == WeaponBase.FlightStage.AircraftDropLaunch
                || stage == WeaponBase.FlightStage.ASROCFlight
                || stage == WeaponBase.FlightStage.ASROCSeparation
                || stage == WeaponBase.FlightStage.DropFromAircraft
                || stage == WeaponBase.FlightStage.Debris
                || stage == WeaponBase.FlightStage.Terminated
                || stage == WeaponBase.FlightStage.SelfDestruct)
            {
                return;
            }

            LandAttackNavPatch.TickLandAttackNav(__instance);

            RadaltGuidanceTier tier = SeekerStateManager.ResolveRadaltTier(__instance._ap);
            if (tier == RadaltGuidanceTier.None)
                return;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            if (env.SeaState < 3)
            {
                if (SeekerStateManager.TryGetWaveHazardRecord(__instance.UniqueID, out var existingCalm))
                {
                    existingCalm.State.AdaptiveFloorApplied = false;
                    existingCalm.PrevRadaltLift = false;
                    existingCalm.PrevAtRisk = false;
                    existingCalm.LastEval = default;
                }
                return;
            }

            double now = GameTime.missionElapsedTime;
            float flightTimeSec = (float)(now - __instance._launchTime);
            Vector3 pos = __instance.transform.position;
            float altMeters = pos.y * SpearUnits.MetersPerUnity;

            bool hasExistingRec = SeekerStateManager.TryGetWaveHazardRecord(__instance.UniqueID, out SeekerStateManager.WaveHazardRecord existingRec);
            bool isOverWater;
            bool sampledWater = false;
            if (hasExistingRec && (now - existingRec.LastWaterCheckTime) < 0.25)
            {
                isOverWater = existingRec.LastIsOverWater;
            }
            else
            {
                isOverWater = TerrainUtils.GetHeightAt(__instance._geoPosition) <= 0.001f;
                sampledWater = true;
            }

            float horizDistMeters = -1f;
            ObjectBase target = __instance.CurrentTarget;
            if (target != null && !target.isAirTarget())
            {
                Vector3 tPos = target.transform.position;
                float dx = tPos.x - pos.x;
                float dz = tPos.z - pos.z;
                horizDistMeters = MathF.Sqrt(dx * dx + dz * dz) * SpearUnits.MetersPerUnity;
            }

            WaveCrestHazardEval eval = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(
                altMeters,
                __instance._velocityInKnots,
                __instance._currentPitch,
                env.SeaState,
                tier,
                isOverWater,
                horizDistMeters,
                flightTimeSec,
                __instance._poppingUp);

            if (!eval.IsAtRisk && !eval.AdaptiveFloorActive && !hasExistingRec)
                return;

            SeekerStateManager.WaveHazardRecord rec = hasExistingRec
                ? existingRec
                : SeekerStateManager.GetOrCreateWaveHazardRecord(__instance, tier);
            if (rec == null)
                return;

            if (sampledWater)
            {
                rec.LastWaterCheckTime = now;
                rec.LastIsOverWater = isOverWater;
            }

            rec.LastEval = eval;
            rec.LastEvalTime = GameTime.missionElapsedTime;
            rec.LastAltMeters = altMeters;

            if (eval.IsAtRisk && !rec.PrevAtRisk)
                SeekerStateManager.WaveCrestRiskEvents++;
            rec.PrevAtRisk = eval.IsAtRisk;
            if (env.SeaState < 4)
            {
                rec.State.AdaptiveFloorApplied = false;
                rec.PrevRadaltLift = false;
            }

            int launchBucket = (int)Math.Floor(__instance._launchTime);
            bool struck = SeaSkimmerHazardMath.StepHazardAccum(
                ref rec.State, in eval, GameTime.fixedDeltaTime, __instance.UniqueID, launchBucket);

            if (struck)
            {
                SeekerStateManager.WaveCrestStrikeEvents++;
                DM.Log(
                    $"{__instance.FullIDData()} ditched into wave crest (SS{env.SeaState}, alt {altMeters:0.1}m, Hs {env.SignificantWaveHeightMeters:0.1}m)",
                    DM.EventLogFilters.Destruction);
                if (SeekerConfig.VerboseLogging)
                {
                    SeekerPlugin.Log?.LogInfo(
                        $"[Seeker] Wave-crest strike: {__instance.FullIDData()} SS{env.SeaState} alt={altMeters:0.1}m Hs={env.SignificantWaveHeightMeters:0.1}m tier={tier}");
                }
                __instance.Destruction(new Vector3(pos.x, 0f, pos.z), __instance.transform.rotation, null, createBlastzone: false);
            }
        }
    }

    [HarmonyPatch(typeof(Missile), "SetMissileCourse", new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3), typeof(bool) })]
    internal static class SeaSkimmerAdaptiveRadaltPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Missile __instance, ref Vector3 goalPosition, ref Vector3 futurePosition, ref Vector3 groupPos)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance._ap == null || __instance._isTargetAirborne || __instance._poppingUp)
                return;

            WeaponBase.FlightStage stage = __instance._flightStage;
            if (stage == WeaponBase.FlightStage.None
                || stage == WeaponBase.FlightStage.Launch
                || stage == WeaponBase.FlightStage.GoToSurface
                || stage == WeaponBase.FlightStage.DropFromAircraft
                || stage == WeaponBase.FlightStage.AircraftDropLaunch
                || stage == WeaponBase.FlightStage.SurfaceWaterEntry
                || stage == WeaponBase.FlightStage.UnderwaterLaunch
                || stage == WeaponBase.FlightStage.AboveWaterLaunch
                || stage == WeaponBase.FlightStage.Debris
                || stage == WeaponBase.FlightStage.Terminated
                || stage == WeaponBase.FlightStage.SelfDestruct)
                return;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            if (env.SeaState < 4)
                return;

            RadaltGuidanceTier tier = SeekerStateManager.ResolveRadaltTier(__instance._ap);
            if (tier != RadaltGuidanceTier.ModernDigital)
                return;

            double now = GameTime.missionElapsedTime;
            float flightTimeSec = (float)(now - __instance._launchTime);
            if (flightTimeSec < 4.0f)
                return;

            bool hasRec = SeekerStateManager.TryGetWaveHazardRecord(__instance.UniqueID, out SeekerStateManager.WaveHazardRecord cachedRec);
            bool isOverWater;
            bool sampledWater = false;
            if (hasRec && (now - cachedRec.LastWaterCheckTime) < 0.25)
            {
                isOverWater = cachedRec.LastIsOverWater;
            }
            else
            {
                isOverWater = TerrainUtils.GetHeightAt(__instance._geoPosition) <= 0.001f;
                sampledWater = true;
            }
            if (hasRec && sampledWater)
            {
                cachedRec.LastWaterCheckTime = now;
                cachedRec.LastIsOverWater = isOverWater;
            }
            if (!isOverWater)
                return;

            ObjectBase target = __instance.CurrentTarget;
            if (target != null && !target.isAirTarget())
            {
                Vector3 pos = __instance.transform.position;
                Vector3 tPos = target.transform.position;
                float dx = tPos.x - pos.x;
                float dz = tPos.z - pos.z;
                if ((dx * dx + dz * dz) * (SpearUnits.MetersPerUnity * SpearUnits.MetersPerUnity) < 300f * 300f)
                    return;
            }

            float floorMeters = SeaSkimmerHazardMath.ComputeAdaptiveMinAltMeters(tier, env.SeaState);
            float floorU = floorMeters * SpearUnits.UnityPerMeter;
            if (floorU <= 0f)
                return;

            bool lifted = false;
            if (goalPosition.y >= 0f && goalPosition.y < floorU)
            {
                goalPosition.y = floorU;
                lifted = true;
            }
            if (futurePosition.y >= 0f && futurePosition.y < floorU)
            {
                futurePosition.y = floorU;
                lifted = true;
            }
            if (groupPos != Vector3.zero && groupPos.y >= 0f && groupPos.y < floorU)
            {
                groupPos.y = floorU;
                lifted = true;
            }

            if (lifted)
            {
                SeekerStateManager.WaveHazardRecord rec = SeekerStateManager.GetOrCreateWaveHazardRecord(__instance, tier);
                if (rec != null && !rec.PrevRadaltLift)
                {
                    rec.PrevRadaltLift = true;
                    rec.State.AdaptiveFloorApplied = true;
                    SeekerStateManager.AdaptiveRadaltLiftEvents++;
                }
            }
        }
    }
}
