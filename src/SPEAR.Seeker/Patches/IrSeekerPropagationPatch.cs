#nullable disable
using DynamicIrMod;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;
using CoreIrCloudRelation = SPEAR.Core.IrCloudRelation;
using CoreIrSeekerProfile = SPEAR.Core.IrSeekerProfile;
using IrModCloudRelation = DynamicIrMod.Thermal.IrCloudRelation;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Feeds unified dual-band target thermal physics, weather extinction, sea-state clutter,
    /// and dual-mode PassiveRF+IIR rules into:
    /// 1) Pre-launch IR missile seeker limits (ObjectBase.GetWeaponSeekerLimit)
    /// 2) Untargeted LOBL IR missile preview range (ObjectBase.UnboundedSensorRange)
    /// 3) In-flight IR seeker range checks (IRSeeker.isInRange) using live seeker position
    /// Strictly respects ExcludedNonThermal exclusions and yields when standalone DynamicIR is active.
    /// </summary>
    internal static class IrSeekerPropagationPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        internal static CoreIrCloudRelation MapCloudRelation(IrModCloudRelation rel) => rel switch
        {
            IrModCloudRelation.Scattered => CoreIrCloudRelation.Scattered,
            IrModCloudRelation.BrokenInside => CoreIrCloudRelation.BrokenInside,
            IrModCloudRelation.BrokenAcross => CoreIrCloudRelation.BrokenAcross,
            IrModCloudRelation.OvercastInside => CoreIrCloudRelation.OvercastInside,
            IrModCloudRelation.OvercastAcross => CoreIrCloudRelation.OvercastAcross,
            _ => CoreIrCloudRelation.Clear
        };

        internal static float ComputeCalibratedAirSeekerRangeUnity(
            AmmunitionParameters ap,
            Vector3 observerPos,
            ObjectBase targetObject)
        {
            return ComputeCalibratedAirSeekerRangeUnity(ap, observerPos, targetObject, out _, out _);
        }

        internal static float ComputeCalibratedAirSeekerRangeUnity(
            AmmunitionParameters ap,
            Vector3 observerPos,
            ObjectBase targetObject,
            out IrLockReasonFlags reasonFlags,
            out float aspectDeg)
        {
            reasonFlags = IrLockReasonFlags.None;
            aspectDeg = 90f;
            if (ap == null || targetObject == null)
                return 0f;

            aspectDeg = Utils.GetShotAspect(observerPos, targetObject);
            if (aspectDeg > 180f)
                aspectDeg = 360f - aspectDeg;

            if (ap._isRearAspectOnly && targetObject is Aircraft && ap._targetRearCone > 0f
                && (180f - aspectDeg) >= ap._targetRearCone * 0.5f)
            {
                reasonFlags |= IrLockReasonFlags.OutsideRearCone;
            }

            CoreIrSeekerProfile seeker = SeekerStateManager.ResolveIrProfile(ap);
            if (seeker.IsExcludedNonThermal)
                return ap._seekerPassiveRange;

            // Dual-mode passive RF + IIR point-defense SAMs (RIM-116, HQ-10) acquire active-radar
            // sea-skimmers at full seeker range via RF ESM while silent targets use pure IIR.
            if (seeker.HasPassiveRfMode
                && targetObject is Missile tgtMissile
                && tgtMissile._ap != null
                && tgtMissile._ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming)
            {
                reasonFlags |= IrLockReasonFlags.PassiveRfHome;
                return ap._seekerPassiveRange;
            }

            ThermalBreakdown breakdown = TargetThermalEngine.EvaluateTarget(targetObject, observerPos);
            if (breakdown.IsAfterburner)
                reasonFlags |= IrLockReasonFlags.Afterburner;
            else if (targetObject is Missile)
                reasonFlags |= breakdown.IsMotorBurning ? IrLockReasonFlags.MotorBurning : IrLockReasonFlags.MotorCoast;
            else if (targetObject is Helicopter)
                reasonFlags |= IrLockReasonFlags.Helicopter;

            if (breakdown.StealthTier == IrStealthTier.Stealth5thGen
                || breakdown.StealthTier == IrStealthTier.FlyingWingDorsal)
            {
                reasonFlags |= IrLockReasonFlags.Stealth;
            }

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

            float rawNM = IrSeekerPhysicsMath.ComputeIrSeekerRangeNM(
                seeker.MwirWeight,
                seeker.LwirWeight,
                seeker.BackgroundRejection,
                seeker.HotCapMultiplier,
                breakdown.MwirIntensity,
                breakdown.LwirIntensity,
                baseNM,
                maxLaunchNM,
                observerAltM,
                targetAltM,
                slantDistM,
                out bool isLookDown,
                out bool isSunGlare,
                out bool isHotCapped,
                sunlight,
                cosSunAngle,
                sunObscured);

            if (isLookDown) reasonFlags |= IrLockReasonFlags.LookDown;
            if (isSunGlare) reasonFlags |= IrLockReasonFlags.SunGlare;
            if (isHotCapped) reasonFlags |= IrLockReasonFlags.HotCap;

            float effectiveNM = rawNM;
            if (Singleton<SeaPower.Environment>.Instance != null)
            {
                TargetThermalEngine.SampleIrSeekerWeather(
                    observerPos,
                    targetPos,
                    out IrModCloudRelation cloudRelRaw,
                    out bool isRaining,
                    out bool isSnowing,
                    out bool isFog);

                CoreIrCloudRelation cloudRel = MapCloudRelation(cloudRelRaw);
                if (cloudRel == CoreIrCloudRelation.OvercastInside || cloudRel == CoreIrCloudRelation.OvercastAcross)
                    reasonFlags |= IrLockReasonFlags.Overcast;
                else if (cloudRel == CoreIrCloudRelation.BrokenInside || cloudRel == CoreIrCloudRelation.BrokenAcross)
                    reasonFlags |= IrLockReasonFlags.BrokenClouds;
                else if (cloudRel == CoreIrCloudRelation.Scattered)
                    reasonFlags |= IrLockReasonFlags.ScatteredClouds;

                if (isRaining) reasonFlags |= IrLockReasonFlags.Rain;
                if (isSnowing) reasonFlags |= IrLockReasonFlags.Snow;
                if (isFog) reasonFlags |= IrLockReasonFlags.Fog;

                bool isHotPlume = breakdown.IsAfterburner
                    || (targetObject is Missile && breakdown.IsMotorBurning);

                effectiveNM = IrSeekerPhysicsMath.ApplyIrSeekerWeatherNM(
                    rawNM,
                    baseNM,
                    cloudRel,
                    isRaining,
                    isSnowing,
                    isFog,
                    isHotPlume);
            }

            return effectiveNM * ThermalPhysicsMath.NMToUnity;
        }

        internal static float ComputeCalibratedSurfaceSeekerRangeUnity(
            AmmunitionParameters ap,
            in CoreIrSeekerProfile seeker,
            Vector3 seekerPos,
            ObjectBase targetObject,
            out float weatherFactor,
            out float seaClutterFactor,
            out bool usingPassiveRfMode)
        {
            weatherFactor = 1f;
            seaClutterFactor = 1f;
            usingPassiveRfMode = false;

            if (ap == null || targetObject == null)
                return 0f;

            if (seeker.IsExcludedNonThermal)
                return ap._seekerPassiveRange;

            // Dual-mode ESM + IIR anti-ship missiles (LRASM) acquire emitting warships through fog/clouds via passive RF ESM.
            if (seeker.HasPassiveRfMode && IsTargetActivelyEmittingRadar(targetObject))
            {
                usingPassiveRfMode = true;
                return ap._seekerPassiveRange;
            }

            ThermalBreakdown breakdown = TargetThermalEngine.EvaluateTarget(targetObject, seekerPos);
            float baseNM = ap._seekerPassiveRange * ThermalPhysicsMath.UnityToNM;
            float maxLaunchNM = ap._maxLaunchRangeInMiles > 0f ? ap._maxLaunchRangeInMiles : baseNM * 2f;
            float obsAltM = Mathf.Max(0f, seekerPos.y * ThermalPhysicsMath.UnityToMeters);
            Vector3 tgtPos = targetObject.getUnityPosition();
            float tgtAltM = Mathf.Max(0f, tgtPos.y * ThermalPhysicsMath.UnityToMeters);
            float slantM = (tgtPos - seekerPos).magnitude * ThermalPhysicsMath.UnityToMeters;

            float rawNM = IrSeekerPhysicsMath.ComputeIrSeekerRangeNM(
                seeker.MwirWeight,
                seeker.LwirWeight,
                seeker.BackgroundRejection,
                seeker.HotCapMultiplier,
                breakdown.MwirIntensity,
                breakdown.LwirIntensity,
                baseNM,
                maxLaunchNM,
                obsAltM,
                tgtAltM,
                slantM);

            float effNM = rawNM;
            if (Singleton<SeaPower.Environment>.Instance != null)
            {
                TargetThermalEngine.SampleIrSeekerWeather(
                    seekerPos,
                    tgtPos,
                    out IrModCloudRelation cloudRelRaw,
                    out bool isRaining,
                    out bool isSnowing,
                    out bool isFog);

                CoreIrCloudRelation cloudRel = MapCloudRelation(cloudRelRaw);
                weatherFactor = IrSeekerPhysicsMath.ComputeIrSeekerWeatherFactor(cloudRel, isRaining, isSnowing, isFog);
                effNM = IrSeekerPhysicsMath.ApplyIrSeekerWeatherNM(
                    rawNM, baseNM, cloudRel, isRaining, isSnowing, isFog, isHotPlume: breakdown.FireUnits >= 0.25f);

                int seaState = Singleton<SeaPower.Environment>.Instance.SeaState;
                bool lowIrVessel = breakdown.StealthTier == IrStealthTier.VesselNuclear
                    || breakdown.StealthTier == IrStealthTier.VesselStealthIr;
                seaClutterFactor = IrSeekerPhysicsMath.ComputeAsuwSeaClutterFactor(in seeker, seaState, lowIrVessel);
                effNM *= seaClutterFactor;
            }

            float minFloorNM = Mathf.Min(0.35f, baseNM * 0.20f);
            effNM = Mathf.Clamp(effNM, minFloorNM, baseNM * seeker.HotCapMultiplier);
            return effNM * ThermalPhysicsMath.NMToUnity;
        }

        private static bool IsTargetActivelyEmittingRadar(ObjectBase target)
        {
            if (target == null || target._obp == null)
                return false;

            if (target._obp._searchRadarSystems != null)
            {
                for (int i = 0; i < target._obp._searchRadarSystems.Count; i++)
                {
                    var r = target._obp._searchRadarSystems[i];
                    if (r != null && r.IsOn.Value && !r.Inoperable.Value)
                        return true;
                }
            }

            if (target._obp._targetingRadarSystems != null)
            {
                for (int i = 0; i < target._obp._targetingRadarSystems.Count; i++)
                {
                    var r = target._obp._targetingRadarSystems[i];
                    if (r != null && r.IsOn.Value && !r.Inoperable.Value)
                        return true;
                }
            }

            return false;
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
                if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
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

                CoreIrSeekerProfile profile = SeekerStateManager.ResolveIrProfile(ap);
                if (profile.IsExcludedNonThermal)
                    return true;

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
                if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                    return;

                if (targetObject != null || ammo == null || ammo._ap == null)
                    return;

                if (!SeekerStateManager.IsLoblAirIrMissile(ammo._ap))
                    return;

                if (SeekerStateManager.ResolveIrProfile(ammo._ap).IsExcludedNonThermal)
                    return;

                __result.WeaponSensorLimit = ammo._ap._seekerPassiveRange;
                __result.UnscreenedWeaponSensorLimit = ammo._ap._seekerPassiveRange;
            }
        }

        [HarmonyPatch(typeof(IRSeeker), nameof(IRSeeker.isInRange))]
        private static class IrSeekerIsInRangePatch
        {
            private static bool Prefix(IRSeeker __instance, ObjectBase targetObject, ref bool __result)
            {
                if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                    return true;

                if (__instance == null || targetObject == null || __instance._ap == null)
                    return true;

                WeaponBase ammo = AmmoObjectRef(__instance);
                if (ammo == null)
                    return true;

                if (ammo is Missile torpedoMissile && SeekerStateManager.IsTorpedoDeliveryShot(torpedoMissile))
                {
                    __result = false;
                    return false;
                }

                CoreIrSeekerProfile profile = SeekerStateManager.ResolveIrProfile(__instance._ap);
                if (profile.IsExcludedNonThermal)
                    return true;

                Vector3 targetPos = targetObject._geoPosition.ToUnity();
                Vector3 seekerPos = ammo.getUnityPosition();
                float dist = (targetPos - seekerPos).magnitude;

                if (dist > __instance._ap._seekerPassiveRange * 15f)
                {
                    __result = false;
                    return false;
                }

                // Always use live mounted object or live missile seeker position (fixes vanilla _launchPosition bug).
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

                // True ASuW/Land thermal contrast & IIR weather/sea-state extinction
                // (wp_ss-n-14b stays active when attacking Vessel targets).
                if ((targetObject is Vessel || targetObject is Submarine sub && !sub.isSubmerged() || targetObject is LandUnit)
                    && __instance._ap._seekerPassiveRange > 0f)
                {
                    float maxSurfaceRangeUnity = ComputeCalibratedSurfaceSeekerRangeUnity(
                        __instance._ap, in profile, observerPos, targetObject,
                        out float wxFactor, out float seaClutter, out bool usingPassiveRf);

                    if (ammo is Missile m && SeekerStateManager.TryGetIrRecord(m.UniqueID, out var irRec))
                    {
                        irRec.WeatherFactor = wxFactor;
                        irRec.SeaClutterFactor = seaClutter;
                        irRec.WeatherDegraded = !usingPassiveRf && (wxFactor < 0.85f || seaClutter < 0.85f);
                        irRec.UsingPassiveRfMode = usingPassiveRf;
                    }

                    __result = dist < maxSurfaceRangeUnity;
                    return false;
                }

                float scaling = SensorUtils.CalculateIRScalingFactor(targetObject, observerPos);
                __result = dist < __instance._ap._seekerPassiveRange * scaling;
                return false;
            }
        }
    }
}
