#nullable disable
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(Utils), nameof(Utils.GetInterceptionChance),
        new[] { typeof(ObjectBase), typeof(WeaponBase), typeof(Projectile), typeof(string) })]
    internal static class InterceptionChanceScopePatch
    {
        internal struct InterceptScopeState
        {
            public Missile PrevMissile;
            public ObjectBase PrevTarget;
        }

        [HarmonyPrefix]
        private static void Prefix(ObjectBase hitObject, WeaponBase weapon, out InterceptScopeState __state)
        {
            __state.PrevMissile = SeekerStateManager.InterceptMissile;
            __state.PrevTarget = SeekerStateManager.InterceptTarget;

            if (!SeekerPlugin.IsActive || !SeekerConfig.ReplaceStaticLowAltPenalty)
                return;

            if (weapon is Missile missile && hitObject != null && hitObject.isAirTarget() &&
                SeekerStateManager.IsPhase1RfMissile(missile))
            {
                SeekerStateManager.InterceptMissile = missile;
                SeekerStateManager.InterceptTarget = hitObject;
            }
            else
            {
                SeekerStateManager.InterceptMissile = null;
                SeekerStateManager.InterceptTarget = null;
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(InterceptScopeState __state)
        {
            SeekerStateManager.InterceptMissile = __state.PrevMissile;
            SeekerStateManager.InterceptTarget = __state.PrevTarget;
        }
    }

    [HarmonyPatch]
    internal static class InterceptionChanceCalibrationPatch
    {
        private static MethodBase TargetMethod()
        {
            return typeof(Utils).GetMethod(
                nameof(Utils.GetInterceptionChance),
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[]
                {
                    typeof(Utils.InterceptionTargetProfile).MakeByRefType(),
                    typeof(AmmunitionParameters),
                    typeof(bool),
                    typeof(bool)
                },
                null);
        }

        [HarmonyPrefix]
        private static void Prefix(
            ref Utils.InterceptionTargetProfile target,
            AmmunitionParameters ap,
            out float __state)
        {
            __state = target.AltitudeOverClutter;

            if (!SeekerPlugin.IsActive || !SeekerConfig.ReplaceStaticLowAltPenalty ||
                SeekerStateManager.InterceptMissile == null || ap == null)
                return;

            float adjusted = RfPropagationMath.ComputeAdjustedAltitudeOverClutter(
                target.AltitudeOverClutter,
                ap._attackAltitudesInUnity.x,
                ap._attackAltitudesInUnity.y,
                target.IsPoppingUp,
                out bool suppressed);

            if (suppressed)
            {
                target.AltitudeOverClutter = adjusted;
                SeekerStateManager.StaticLowAltReplacements++;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(
            ref Utils.InterceptionTargetProfile target,
            ref (float hitChance, Dictionary<string, float> factors) __result,
            float __state)
        {
            target.AltitudeOverClutter = __state;

            Missile missile = SeekerStateManager.InterceptMissile;
            ObjectBase hitObject = SeekerStateManager.InterceptTarget;
            if (!SeekerPlugin.IsActive || !SeekerConfig.ReplaceStaticLowAltPenalty ||
                missile == null || hitObject == null || missile._ap == null)
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            Vec3 sensorPos = SeekerStateManager.ToVec3(missile.transform.position);
            Vec3 sensorVel = SeekerStateManager.ToVec3(missile.UnityVelocityVector);
            Vec3? illumPos = null;

            bool isSarh = missile._seeker != null
                && missile._seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming;
            bool isCmd = missile._seeker != null
                && missile._seeker._guidanceType == AmmunitionParameters.GuidanceType.None
                && missile._ap._midCourseCorrection != null
                && missile._ap._midCourseCorrection.IsRadioCommand;

            SensorSystemRadar guidingRadar = missile._guidingRadarSystem;
            if ((isSarh || isCmd) && guidingRadar != null)
            {
                if (guidingRadar._radar?._rp != null &&
                    guidingRadar._radar._rp._waveLength > 0.001f)
                {
                    profile = profile.WithWavelengthOverride(guidingRadar._radar._rp._waveLength);
                }

                if (isSarh)
                {
                    illumPos = SeekerStateManager.ToVec3(guidingRadar.SensorPosition);
                }
                else
                {
                    sensorPos = SeekerStateManager.ToVec3(guidingRadar.SensorPosition);
                    ObjectBase radarHost = guidingRadar._baseObject != null ? guidingRadar._baseObject : missile._launchPlatform;
                    if (radarHost != null)
                        sensorVel = SeekerStateManager.ToVec3(radarHost.UnityVelocityVector);
                }
            }
            else if (isSarh && missile._launchPlatform != null)
            {
                illumPos = SeekerStateManager.ToVec3(missile._launchPlatform.transform.position);
            }

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            float terrainAltU = Utils.TerrainAltForHorizon(missile, hitObject);
            bool isOverLand = hitObject.TerrainHeightInUnity > 0f;
            float targetAltOverClutterM = hitObject.AltitudeOverClutter * SpearUnits.MetersPerUnity;

            RfSeekerEvalResult eval = RfPropagationMath.EvaluateFull(
                in profile,
                in env,
                sensorPos,
                illumPos,
                SeekerStateManager.ToVec3(hitObject.transform.position),
                hitObject.VisibleAltitude,
                targetAltOverClutterM,
                terrainAltU,
                SeekerStateManager.ToVec3(hitObject.UnityVelocityVector),
                sensorVel,
                isOverLand,
                isTargetAirborne: true,
                missile.UniqueID,
                hitObject.UniqueID,
                SeekerConfig.EnableLookdownAndDoppler,
                SeekerConfig.EnableSeaSkimmerMultipath,
                SeekerConfig.EnableWaveShadowing);

            SeekerStateManager.RecordEval(
                missile, hitObject, in profile, in eval, isBistatic: illumPos.HasValue, lockBlocked: eval.IsLockBlocked);

            if (eval.EffectiveHitRetention < 0.999f)
            {
                float scaled = __result.hitChance * eval.EffectiveHitRetention;
                if (scaled < Globals._missileInterceptChanceFloor)
                    scaled = Globals._missileInterceptChanceFloor;
                __result.hitChance = scaled;
            }

            if (__result.factors != null)
            {
                if (eval.ClutterHitFactor < 0.995f)
                    __result.factors["SeekerClutter"] = eval.ClutterHitFactor;
                if (eval.MultipathHitFactor < 0.995f)
                    __result.factors["SeekerMultipath"] = eval.MultipathHitFactor;
            }
        }
    }
}
