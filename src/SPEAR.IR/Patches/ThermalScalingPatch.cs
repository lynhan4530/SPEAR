#nullable disable
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Feeds the unified Target Thermal Engine into:
    /// 1) Pre-launch IR missile seeker limits (ObjectBase.GetWeaponSeekerLimit)
    /// 2) Untargeted LOBL IR missile preview range (ObjectBase.UnboundedSensorRange)
    /// 3) Vanilla in-flight seeker lock checks (IRSeeker.isInRange)
    /// 4) SensorUtils.CalculateIRScalingFactor for non-air targets and EG signal intensity
    /// </summary>
    internal static class ThermalScalingPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        internal static float ComputeCalibratedAirSeekerRangeUnity(
            AmmunitionParameters ap,
            Vector3 observerPos,
            ObjectBase targetObject)
        {
            IrSeekerProfile seeker = ThermalProfileCatalog.GetOrCreateSeekerProfile(ap);

            // Dual-mode passive RF + IIR point-defense SAMs (RIM-116, HQ-10) acquire active-radar
            // sea-skimmers at full seeker range via RF ESM while stealth/silent targets use pure IIR.
            if (seeker.HasPassiveRfAntiMissileMode
                && targetObject is Missile tgtMissile
                && tgtMissile._ap != null
                && tgtMissile._ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming)
            {
                return ap._seekerPassiveRange;
            }

            ThermalBreakdown breakdown = TargetThermalEngine.EvaluateTarget(targetObject, observerPos);
            float observerAltM = Mathf.Max(0f, observerPos.y * ThermalPhysicsMath.UnityToMeters);
            Vector3 targetPos = targetObject.getUnityPosition();
            float targetAltM = Mathf.Max(0f, targetPos.y * ThermalPhysicsMath.UnityToMeters);
            float slantDistM = (targetPos - observerPos).magnitude * ThermalPhysicsMath.UnityToMeters;

            float baseNM = ap._seekerPassiveRange * ThermalPhysicsMath.UnityToNM;
            float maxLaunchNM = ap._maxLaunchRangeInMiles > 0f ? ap._maxLaunchRangeInMiles : baseNM * 2f;

            float sunlight = 0.85f;
            float cosSunAngle = -1f;
            bool sunObscured = false;
            if (DynamicIrConfig.EnableEnvironmentalEffects)
            {
                TargetThermalEngine.SampleIrEnvironment(observerPos, targetPos, out sunlight, out cosSunAngle, out sunObscured);
            }

            float rawNM = ThermalPhysicsMath.ComputeIrSeekerRangeNM(
                in seeker,
                in breakdown,
                baseNM,
                maxLaunchNM,
                observerAltM,
                targetAltM,
                slantDistM,
                sunlight,
                cosSunAngle,
                sunObscured);

            float effectiveNM = rawNM;
            if (Singleton<Environment>.Instance != null)
            {
                TargetThermalEngine.SampleIrSeekerWeather(
                    observerPos,
                    targetPos,
                    out IrCloudRelation cloudRelation,
                    out bool isRaining,
                    out bool isSnowing,
                    out bool isFog);

                bool isHotPlume = breakdown.IsAfterburner
                    || (targetObject is Missile && breakdown.IsMotorBurning);

                effectiveNM = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(
                    rawNM,
                    baseNM,
                    cloudRelation,
                    isRaining,
                    isSnowing,
                    isFog,
                    isHotPlume);
            }

            return effectiveNM * ThermalPhysicsMath.NMToUnity;
        }

        [HarmonyPatch(typeof(ObjectBase), "GetWeaponSeekerLimit")]
        private static class GetWeaponSeekerLimitPatch
        {
            [HarmonyPriority(Priority.High)]
            private static bool Prefix(
                ObjectBase __instance,
                ObjectBase targetObject,
                Ammunition ammo,
                AmmunitionParameters.GuidanceType guidanceType,
                ref float __result)
            {
                if (!DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableSeekerSynergy)
                    return true;

                if (guidanceType != AmmunitionParameters.GuidanceType.IRHoming
                    || __instance == null
                    || targetObject == null
                    || !targetObject.isAirTarget()
                    || ammo == null
                    || ammo._ap == null)
                {
                    return true;
                }

                AmmunitionParameters ap = ammo._ap;
                if (ap._type != Ammunition.Type.Missile
                    || !ap._targetRequired
                    || (ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance)
                    || ap._seekerPassiveRange <= 0f
                    || ap._maxLaunchRangeInMiles > 80f
                    || !ThermalProfileCatalog.IsCoveredTarget(targetObject))
                {
                    return true;
                }

                __result = ComputeCalibratedAirSeekerRangeUnity(ap, __instance.transform.position, targetObject);
                return false;
            }
        }

        [HarmonyPatch(typeof(ObjectBase), "UnboundedSensorRange")]
        private static class UnboundedSensorRangePatch
        {
            private static void Postfix(
                ObjectBase targetObject,
                Ammunition ammo,
                ref ObjectBase.EstimatedSensorRangeData __result)
            {
                if (!DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableSeekerSynergy)
                    return;

                if (targetObject != null || ammo == null || ammo._ap == null)
                    return;

                if (!ThermalProfileCatalog.IsLoblAirIrMissile(ammo._ap))
                    return;

                __result.WeaponSensorLimit = ammo._ap._seekerPassiveRange;
                __result.UnscreenedWeaponSensorLimit = ammo._ap._seekerPassiveRange;
            }
        }

        [HarmonyPatch(typeof(SensorUtils), nameof(SensorUtils.CalculateIRScalingFactor))]
        private static class CalculateIrScalingFactorPatch
        {
            private static bool Prefix(ObjectBase obj, Vector3 ownPosition, ref float __result)
            {
                if (!DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableSeekerSynergy)
                    return true;

                if (!ThermalProfileCatalog.IsCoveredTarget(obj))
                    return true;

                ThermalBreakdown breakdown = TargetThermalEngine.EvaluateTarget(obj, ownPosition);
                __result = breakdown.SeekerScaling;
                return false;
            }
        }

        [HarmonyPatch(typeof(IRSeeker), nameof(IRSeeker.isInRange))]
        private static class IrSeekerIsInRangePatch
        {
            private static bool Prefix(IRSeeker __instance, ObjectBase targetObject, ref bool __result)
            {
                if (!DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableSeekerSynergy)
                    return true;

                if (__instance == null || targetObject == null || __instance._ap == null)
                    return true;

                WeaponBase ammo = AmmoObjectRef(__instance);
                if (ammo == null)
                    return true;

                Vector3 targetPos = targetObject._geoPosition.ToUnity();
                Vector3 seekerPos = ammo.getUnityPosition();
                float dist = (targetPos - seekerPos).magnitude;

                if (dist > __instance._ap._seekerPassiveRange * 15f)
                {
                    __result = false;
                    return false;
                }

                Vector3 observerPos = __instance._mountObject != null
                    ? __instance._mountObject.transform.position
                    : seekerPos;

                if (targetObject.isAirTarget()
                    && __instance._ap._type == Ammunition.Type.Missile
                    && __instance._ap._seekerPassiveRange > 0f
                    && __instance._ap._maxLaunchRangeInMiles <= 80f
                    && ThermalProfileCatalog.IsCoveredTarget(targetObject))
                {
                    float maxRangeUnity = ComputeCalibratedAirSeekerRangeUnity(__instance._ap, observerPos, targetObject);
                    __result = dist < maxRangeUnity;
                    return false;
                }

                float scaling = SensorUtils.CalculateIRScalingFactor(targetObject, observerPos);
                __result = dist < __instance._ap._seekerPassiveRange * scaling;
                return false;
            }
        }
    }
}
