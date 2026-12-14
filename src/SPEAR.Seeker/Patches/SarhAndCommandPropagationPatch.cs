#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(SemiActiveRadarSeeker), "TryToLockOnTarget")]
    internal static class SarhTryLockPropagationPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, SensorSystemRadar> RefGuidingRadar =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, SensorSystemRadar>("_guidingRadar");

        private static readonly AccessTools.FieldRef<SemiActiveRadarSeeker, ObjectBase> RefTargetObject =
            AccessTools.FieldRefAccess<SemiActiveRadarSeeker, ObjectBase>("_targetObject");

        [HarmonyPrefix]
        private static bool Prefix(SemiActiveRadarSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || RefSeekerAmmo == null || RefTargetObject == null)
                return true;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsPhase1RfMissile(missile))
                return true;

            ObjectBase target = RefTargetObject(__instance);
            if (target == null || target.IsDestroyed || !target.isAirTarget())
                return true;

            SensorSystemRadar guidingRadar = RefGuidingRadar != null ? RefGuidingRadar(__instance) : missile._guidingRadarSystem;
            if (guidingRadar == null)
                guidingRadar = missile._guidingRadarSystem;

            Vector3 illumPos = guidingRadar != null
                ? guidingRadar.SensorPosition
                : (missile._launchPlatform != null ? missile._launchPlatform.transform.position : missile.transform.position);

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            if (guidingRadar != null && guidingRadar._radar != null && guidingRadar._radar._rp != null &&
                guidingRadar._radar._rp._waveLength > 0.001f)
            {
                profile = profile.WithWavelengthOverride(guidingRadar._radar._rp._waveLength);
            }

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            float terrainAltU = Utils.TerrainAltForHorizon(missile, target);
            bool isOverLand = target.TerrainHeightInUnity > 0f;
            float targetAltOverClutterM = target.AltitudeOverClutter * SpearUnits.MetersPerUnity;

            RfSeekerEvalResult eval = RfPropagationMath.EvaluateFull(
                in profile,
                in env,
                SeekerStateManager.ToVec3(missile.transform.position),
                SeekerStateManager.ToVec3(illumPos),
                SeekerStateManager.ToVec3(target.transform.position),
                target.VisibleAltitude,
                targetAltOverClutterM,
                terrainAltU,
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                SeekerStateManager.ToVec3(missile.UnityVelocityVector),
                isOverLand,
                isTargetAirborne: true,
                missile.UniqueID,
                target.UniqueID,
                SeekerConfig.EnableLookdownAndDoppler,
                SeekerConfig.EnableSeaSkimmerMultipath,
                SeekerConfig.EnableWaveShadowing);

            float distU = (target.transform.position - missile.transform.position).magnitude;
            float seekerMaxU = missile._ap._seekerPassiveRange > 0f ? missile._ap._seekerPassiveRange : 550f;
            bool deepNotch = SeekerConfig.EnableLookdownAndDoppler
                && eval.Lookdown.IsNotched
                && eval.Lookdown.NotchDepth01 >= 0.70f;
            bool beyondDegradedRange = distU > seekerMaxU * eval.CombinedRangeMultiplier;
            bool blocked = eval.IsLockBlocked || deepNotch || beyondDegradedRange;

            SeekerStateManager.RecordEval(
                missile, target, in profile, in eval, isBistatic: true, lockBlocked: eval.IsLockBlocked);

            return !blocked;
        }
    }

    [HarmonyPatch(typeof(Missile), "CheckRadioConnection")]
    internal static class SarhAndCommandConnectionPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Missile __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || __instance.IsDestroyed || __instance.ConnectionLost.Value)
                return;

            if (__instance._seeker == null || __instance._ap == null)
                return;

            bool isSarh = __instance._seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming;
            bool isCmd = __instance._seeker._guidanceType == AmmunitionParameters.GuidanceType.None
                && __instance._ap._midCourseCorrection != null
                && __instance._ap._midCourseCorrection.IsRadioCommand;
            if (!isSarh && !isCmd)
                return;

            SensorSystemRadar guidingRadar = __instance._guidingRadarSystem;
            ObjectBase target = __instance.CurrentIntendedTargetObject;
            if (guidingRadar == null || guidingRadar._radar == null || guidingRadar._radar._rp == null ||
                target == null || target.IsDestroyed || !target.isAirTarget())
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance._ap);
            if (guidingRadar._radar._rp._waveLength > 0.001f)
                profile = profile.WithWavelengthOverride(guidingRadar._radar._rp._waveLength);

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            Vector3 radarPos = guidingRadar.SensorPosition;
            ObjectBase radarHost = guidingRadar._baseObject != null ? guidingRadar._baseObject : __instance._launchPlatform;
            float terrainAltU = radarHost != null ? Utils.TerrainAltForHorizon(radarHost, target) : 0f;
            bool isOverLand = target.TerrainHeightInUnity > 0f;
            float targetAltOverClutterM = target.AltitudeOverClutter * SpearUnits.MetersPerUnity;
            Vector3 hostVel = radarHost != null ? radarHost.UnityVelocityVector : Vector3.zero;

            RfSeekerEvalResult eval = RfPropagationMath.EvaluateFull(
                in profile,
                in env,
                SeekerStateManager.ToVec3(radarPos),
                illumPosU: null,
                SeekerStateManager.ToVec3(target.transform.position),
                target.VisibleAltitude,
                targetAltOverClutterM,
                terrainAltU,
                SeekerStateManager.ToVec3(target.UnityVelocityVector),
                SeekerStateManager.ToVec3(hostVel),
                isOverLand,
                isTargetAirborne: true,
                __instance.UniqueID,
                target.UniqueID,
                SeekerConfig.EnableLookdownAndDoppler,
                SeekerConfig.EnableSeaSkimmerMultipath,
                SeekerConfig.EnableWaveShadowing);

            if (isCmd)
            {
                SeekerStateManager.RecordEval(
                    __instance, target, in profile, in eval, isBistatic: false, lockBlocked: eval.IsLockBlocked);
            }

            float fcrMaxU = guidingRadar._radar._rp._maxRange;
            if (fcrMaxU <= 0f)
                return;

            float distU = (target.transform.position - radarPos).magnitude;
            bool deepNotch = SeekerConfig.EnableLookdownAndDoppler
                && eval.Lookdown.IsNotched
                && eval.Lookdown.NotchDepth01 >= 0.75f
                && distU > fcrMaxU * 0.25f;

            if (eval.IsLockBlocked || deepNotch || distU > fcrMaxU * eval.CombinedRangeMultiplier)
            {
                __instance.ConnectionLost.Value = true;
            }
        }
    }
}
