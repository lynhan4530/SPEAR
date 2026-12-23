#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Enforces historically verified daylight-only laser pod night limits and
    /// two-leg 1.064 um atmospheric/cloud-deck extinction across SensorSystemLaserDesignator
    /// and LaserSeeker (fixing the vanilla double-TransformPoint position bug and 0-range weapons).
    /// Leaves mission-script _isLasedByTrigger targets completely untouched.
    /// </summary>
    [HarmonyPatch(typeof(SensorSystemLaserDesignator), nameof(SensorSystemLaserDesignator.LoadFromInI))]
    internal static class LaserDesignatorAuditPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SensorSystemLaserDesignator __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;

            bool iniNight = __instance._nightCapable;
            bool effectiveNight = SeekerStateManager.OpticalClassifier.ResolveLaserPodNightCapable(
                __instance._systemName, iniNight);

            if (iniNight && !effectiveNight)
            {
                __instance._nightCapable = false;
                SeekerStateManager.LaserDayOnlyPodAuditedCount++;
                if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                {
                    SeekerPlugin.Log.LogInfo(
                        $"[Seeker] Audited daylight-only laser designator '{__instance._systemName}' on '{__instance._baseObject?.DisplayNameShort}': NightCapable true -> false");
                }
            }
        }
    }

    [HarmonyPatch(typeof(SensorSystemLaserDesignator), nameof(SensorSystemLaserDesignator.CanLaserHitTarget))]
    internal static class LaserDesignatorCanHitPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SensorSystemLaserDesignator __instance, ObjectBase targetObject, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || !__result || __instance == null || targetObject == null)
                return;

            if (targetObject._isLasedByTrigger)
                return;

            Vector3 desPos = __instance.SensorPosition;
            Vector3 targetPos = targetObject.transform.position;
            if (__instance._baseObject != null && !__instance._baseObject.isAirTarget())
                targetPos.y += 0.024f;

            float slantM = (targetPos - desPos).magnitude * SpearUnits.MetersPerUnity;
            float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();

            LaserLinkEvalResult eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                slantM, desAltM, tgtAltM, __instance._nightCapable, in env);

            if (!eval.Allowed)
            {
                __result = false;
                LaserSeekerHelpers.CountFailure(eval.Flags);
            }
        }
    }

    [HarmonyPatch(typeof(SensorSystemLaserDesignator), nameof(SensorSystemLaserDesignator.HasLaserDesignationSucceeded))]
    internal static class LaserDesignatorSucceedPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(
            SensorSystemLaserDesignator __instance,
            ObjectBase targetObject,
            WeaponBase guidingWeapon,
            ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || targetObject == null)
                return true;

            // Preserve mission triggers completely.
            if (targetObject._isLasedByTrigger)
                return true;

            // Let vanilla handle powered-off, inoperable, destroyed, or unassociated fast-fails.
            if (!__instance.IsOn.Value || __instance.Inoperable.Value || targetObject.IsDestroyed ||
                !__instance._associatedTargets.Contains(targetObject))
                return true;

            Vector3 desPos = __instance.SensorPosition;
            Vector3 targetPos = targetObject.transform.position;
            if (__instance._baseObject != null && !__instance._baseObject.isAirTarget())
                targetPos.y += 0.024f;

            float desSlantM = (targetPos - desPos).magnitude * SpearUnits.MetersPerUnity;
            float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();

            LaserLinkEvalResult eval;
            bool isBeamRider = guidingWeapon != null && guidingWeapon._ap != null &&
                               OpticalSeekerClassifier.IsBeamRiderAmmoId(guidingWeapon._ap._ammunitionFileName);

            if (guidingWeapon != null && !isBeamRider)
            {
                Vector3 seekerPos = guidingWeapon.getUnityPosition();
                float seekerSlantM = (targetPos - seekerPos).magnitude * SpearUnits.MetersPerUnity;
                float seekerAltM = Mathf.Max(0f, seekerPos.y * SpearUnits.MetersPerUnity);
                eval = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(
                    desSlantM, desAltM, tgtAltM, seekerSlantM, seekerAltM, __instance._nightCapable, in env);
            }
            else
            {
                eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    desSlantM, desAltM, tgtAltM, __instance._nightCapable, in env);
            }

            if (isBeamRider)
            {
                eval = new LaserLinkEvalResult(
                    eval.Allowed,
                    eval.DesignatorToTargetTransmittance,
                    eval.TargetToSeekerTransmittance,
                    eval.CombinedTransmittance,
                    eval.Flags | OpticalStatusFlags.BeamRider,
                    eval.WorstCloudRelation);
            }

            if (guidingWeapon != null)
            {
                LaserSeekerHelpers.RecordLaserTelemetry(
                    guidingWeapon,
                    targetObject.DisplayNameShort,
                    __instance._systemName,
                    desSlantM * (1f / SpearUnits.MetersPerNmi),
                    eval.CombinedTransmittance,
                    eval.Flags,
                    eval.Allowed);
            }

            if (!eval.Allowed)
            {
                LaserSeekerHelpers.CountFailure(eval.Flags);
                if (guidingWeapon != null)
                    guidingWeapon.ConnectionLost.Value = true;
                __result = false;
                return false;
            }

            return true;
        }
    }

    [HarmonyPatch(typeof(LaserSeeker), nameof(LaserSeeker.isInRange), new[] { typeof(Vector3) })]
    internal static class LaserSeekerIsInRangePatch
    {
        private static readonly AccessTools.FieldRef<LaserSeeker, ObjectBase> TargetObjectRef =
            AccessTools.FieldRefAccess<LaserSeeker, ObjectBase>("_targetObject");
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");
        private static readonly AccessTools.FieldRef<SeekerBase, AmmunitionParameters> ApRef =
            AccessTools.FieldRefAccess<SeekerBase, AmmunitionParameters>("_ap");
        private static readonly AccessTools.FieldRef<SeekerBase, GameObject> MountObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, GameObject>("_mountObject");

        [HarmonyPrefix]
        private static bool Prefix(LaserSeeker __instance, Vector3 targetPosition, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null ||
                TargetObjectRef == null || AmmoObjectRef == null || ApRef == null || MountObjectRef == null)
                return true;

            ObjectBase targetObj = TargetObjectRef(__instance);
            // Leave mission-script trigger lasing completely untouched.
            if (targetObj != null && targetObj._isLasedByTrigger)
                return true;

            WeaponBase ammoObj = AmmoObjectRef(__instance);
            AmmunitionParameters ap = ApRef(__instance);
            if (ammoObj == null || ap == null)
                return true;

            SensorSystemLaserDesignator des = __instance.GuidingDesignator?.Value;
            if (des == null || des.Inoperable.Value)
            {
                __result = false;
                return false;
            }

            GameObject mount = des._mountObject;
            MountObjectRef(__instance) = mount;
            if (mount == null)
            {
                __result = false;
                return false;
            }

            // Fix vanilla double-TransformPoint bug (was mount.TransformPoint(mount.localPosition)).
            Vector3 desPos = des.SensorPosition;
            Vector3 seekerPos = ammoObj.getUnityPosition();
            float desDistU = (targetPosition - desPos).magnitude;
            float seekerDistU = (targetPosition - seekerPos).magnitude;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveLaserProfile(ap, ammoObj);
            bool usedRangeFallback = ap._seekerPassiveRange <= 0.05f;
            float effSeekerRangeU = usedRangeFallback
                ? profile.FallbackPassiveRangeNm * SpearUnits.UnityPerNmi
                : ap._seekerPassiveRange;

            if (desDistU >= des._maxRange || seekerDistU >= effSeekerRangeU)
            {
                __result = false;
                return false;
            }

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            float desSlantM = desDistU * SpearUnits.MetersPerUnity;
            float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
            float tgtAltM = Mathf.Max(0f, targetPosition.y * SpearUnits.MetersPerUnity);
            float seekerSlantM = seekerDistU * SpearUnits.MetersPerUnity;
            float seekerAltM = Mathf.Max(0f, seekerPos.y * SpearUnits.MetersPerUnity);

            LaserLinkEvalResult eval = profile.IsBeamRider
                ? OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    desSlantM, desAltM, tgtAltM, des._nightCapable, in env)
                : OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(
                    desSlantM, desAltM, tgtAltM, seekerSlantM, seekerAltM, des._nightCapable, in env);

            OpticalStatusFlags flags = eval.Flags;
            if (profile.IsBeamRider) flags |= OpticalStatusFlags.BeamRider;
            if (usedRangeFallback) flags |= OpticalStatusFlags.RangeFallback;

            LaserSeekerHelpers.RecordLaserTelemetry(
                ammoObj,
                targetObj != null ? targetObj.DisplayNameShort : "Target",
                des._systemName,
                seekerSlantM * (1f / SpearUnits.MetersPerNmi),
                eval.CombinedTransmittance,
                flags,
                eval.Allowed);

            if (!eval.Allowed)
                LaserSeekerHelpers.CountFailure(flags);

            __result = eval.Allowed;
            return false;
        }
    }

    internal static class LaserSeekerHelpers
    {
        internal static void RecordLaserTelemetry(
            WeaponBase weapon,
            string targetName,
            string designatorName,
            float slantRangeNm,
            float transmittance,
            OpticalStatusFlags flags,
            bool allowed)
        {
            if (weapon == null || weapon._ap == null)
                return;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveLaserProfile(weapon._ap, weapon);
            var rec = SeekerStateManager.GetOrCreateOpticalRecord(weapon, in profile);
            if (rec == null)
                return;

            bool wasBlocked = rec.LastBlocked;
            rec.TargetName = targetName ?? string.Empty;
            rec.SourceName = designatorName ?? string.Empty;
            rec.SlantRangeNm = slantRangeNm;
            rec.Transmittance = transmittance;
            rec.Flags = flags;
            rec.LastBlocked = !allowed;
            rec.LastEvalTime = GameTime.missionElapsedTime;

            if (!wasBlocked && !allowed && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] Laser link blocked for '{rec.AmmoName}' ({designatorName}): flags={flags}, T={transmittance:F2}");
            }
        }

        internal static void CountFailure(OpticalStatusFlags flags)
        {
            if ((flags & OpticalStatusFlags.DayOnlyPodNight) != 0)
                SeekerStateManager.LaserDayOnlyBlockedEvents++;
            else if ((flags & OpticalStatusFlags.CloudBlocked) != 0)
                SeekerStateManager.LaserCloudBlockedEvents++;
            else if ((flags & OpticalStatusFlags.WeatherAttenuated) != 0)
                SeekerStateManager.LaserWeatherBlockedEvents++;
        }
    }
}
