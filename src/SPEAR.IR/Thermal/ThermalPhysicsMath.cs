#nullable disable
using System;

namespace DynamicIrMod.Thermal
{
    /// <summary>
    /// Pure, zero-allocation infrared physics equations shared by IRST/FLIR sensors,
    /// vanilla IR seekers, and ExtendedGuidance IR/IIR seekers ("IR Missile Synergy").
    /// </summary>
    internal static class ThermalPhysicsMath
    {
        public const float UnityToNM = 0.036285132f;
        public const float NMToUnity = 27.559496f;
        public const float UnityToMeters = 67.20007f;
        public const float UnityToFeet = 220.47266f;
        public const float KnotsToMps = 0.514444f;
        public const float IrstBaseScaleNM = 44.0f;

        // Reference target: 4th-gen fighter (F-15C) dry Mach 0.85, 85% thrust, tail 180 deg at 20,000 ft (6096 m).
        private const float SeekerRefMwir = 0.771f;
        private const float SeekerRefLwir = 0.447f;

        private const float RadToDeg = 57.2957795f;
        private const float Pi = 3.14159265f;

        public static ThermalBreakdown EvaluateAircraft(
            in TargetThermalProfile profile,
            float mach,
            float altMeters,
            float thrustPercent,
            bool isAfterburner,
            bool engineOn,
            float cosAspect,
            float sinElevation,
            float abIntensity = -1f,
            float nozzleResidualHeat = 0f)
        {
            float clampedCos = Clamp(cosAspect, -1f, 1f);
            float clampedSin = Clamp(sinElevation, -1f, 1f);
            float aspectDeg = (float)Math.Acos(clampedCos) * RadToDeg;
            float elevDeg = (float)Math.Asin(clampedSin) * RadToDeg;

            float effBeamShield = profile.BeamShield;
            float effTailShield = profile.TailDryShield;
            if (profile.HasDorsalExhaust && elevDeg > 5f)
            {
                float dorsalFactor = Clamp01((elevDeg - 5f) / 25f);
                effBeamShield = Lerp(profile.BeamShield, 0.12f, dorsalFactor);
                effTailShield = Lerp(profile.TailDryShield, 0.16f, dorsalFactor);
            }

            float noseDry = 0.16f * profile.NoseShield;
            float beamDry = 0.42f * effBeamShield;
            float tailDry = 1.00f * effTailShield;
            float dryAspect = CosineAspectInterp(aspectDeg, noseDry, beamDry, tailDry);

            float dryLoad = engineOn
                ? (float)Math.Pow(Clamp(thrustPercent, 0.15f, 1.0f), 1.6)
                : 0.04f;
            float dryMwir = profile.EngineScale * dryLoad * dryAspect;

            float effAbIntensity = abIntensity >= 0f
                ? (engineOn ? Clamp01(abIntensity) : 0f)
                : (isAfterburner && engineOn
                    ? (thrustPercent > 1.0f ? Clamp((thrustPercent - 1.0f) / 0.5f, 0.70f, 1.0f) : 0.90f)
                    : 0f);

            float abMwir = 0f;
            if (effAbIntensity > 0.005f)
            {
                float abAspect = CosineAspectInterp(aspectDeg, 0.35f, 0.85f, 1.00f);
                abMwir = profile.EngineScale * effAbIntensity * (profile.WetDryRatio * 1.15f) * abAspect * profile.AbShield;
            }

            float residualMwir = 0f;
            if (nozzleResidualHeat > 0.005f)
            {
                float residualAspect = CosineAspectInterp(
                    aspectDeg,
                    0.08f * profile.NoseShield,
                    0.35f * effBeamShield,
                    1.00f * effTailShield);
                residualMwir = profile.EngineScale * 0.55f * Clamp01(nozzleResidualHeat) * residualAspect;
            }

            float mwir = dryMwir + abMwir + residualMwir;

            float safeAltM = Max(0f, altMeters);
            float altSkinFactor = Clamp(1.0f / (1.0f + Max(0f, safeAltM - 18000f) / 25000f), 0.15f, 1.0f);
            float baseSkin = 0.18f * profile.SizeFactor * profile.SkinEmissivity;
            float machExcess = Max(0f, mach - 0.55f);
            // Aerodynamic stagnation heating scales with airframe size and speed;
            // LO coatings reduce base emissivity slightly, but cannot prevent Mach 1.5+ skin heating.
            float aeroEmissivity = Lerp(profile.SkinEmissivity, 0.90f, Clamp01((mach - 1.0f) / 0.6f));
            float aeroHeat = 0.72f * profile.SizeFactor * aeroEmissivity
                           * (float)Math.Pow(machExcess, 2.2) * altSkinFactor;
            float lwir = baseSkin + aeroHeat + 0.28f * mwir;

            float seekerScale = Max(0.15f, 5.5f * (0.68f * mwir + 0.32f * lwir));

            return new ThermalBreakdown(
                mwir,
                lwir,
                seekerScale,
                aspectDeg,
                elevDeg,
                mach,
                thrustPercent,
                effAbIntensity > 0.10f,
                false,
                profile.StealthTier,
                true);
        }

        public static void StepThermalInertia(
            ref float smoothedDry,
            ref float abPlume,
            ref float nozzleHeat,
            float targetDry,
            bool targetAb,
            float dtSec)
        {
            if (dtSec <= 0f)
                return;

            float dryTau = targetDry > smoothedDry ? 0.9f : 2.2f;
            float dryAlpha = 1f - (float)Math.Exp(-dtSec / dryTau);
            smoothedDry += (Clamp01(targetDry) - smoothedDry) * dryAlpha;
            if (smoothedDry < 0.002f) smoothedDry = 0f;

            float abTarget = targetAb ? 1f : 0f;
            float abTau = targetAb ? 0.85f : 0.50f;
            float abAlpha = 1f - (float)Math.Exp(-dtSec / abTau);
            abPlume += (abTarget - abPlume) * abAlpha;
            if (abPlume < 0.002f) abPlume = 0f;

            float nozzleTau = targetAb ? 1.00f : 3.00f;
            float nozzleAlpha = 1f - (float)Math.Exp(-dtSec / nozzleTau);
            nozzleHeat += (abTarget - nozzleHeat) * nozzleAlpha;
            if (nozzleHeat < 0.002f) nozzleHeat = 0f;
        }

        public static ThermalBreakdown EvaluateMissile(
            in TargetThermalProfile profile,
            float mach,
            float altMeters,
            bool isMotorBurning,
            bool isRocketBooster,
            float cosAspect,
            float sinElevation)
        {
            float clampedCos = Clamp(cosAspect, -1f, 1f);
            float clampedSin = Clamp(sinElevation, -1f, 1f);
            float aspectDeg = (float)Math.Acos(clampedCos) * RadToDeg;
            float elevDeg = (float)Math.Asin(clampedSin) * RadToDeg;
            float aspectNorm = aspectDeg / 180f;

            float safeAltM = Max(0f, altMeters);
            float altSkinFactor = Clamp(1.0f / (1.0f + Max(0f, safeAltM - 18000f) / 25000f), 0.15f, 1.0f);
            float machExcess = Max(0f, mach - 0.55f);
            float aeroHeat = 0.72f * profile.SizeFactor * (float)Math.Pow(machExcess, 2.2) * altSkinFactor * 0.55f;

            float mwir;
            float lwir;

            if (profile.IsStealthCruiseMissile && mach < 1.25f)
            {
                mwir = (isMotorBurning ? 0.012f : 0.005f) * Lerp(0.55f, 1.35f, aspectNorm);
                lwir = 0.012f * (profile.SizeFactor / 0.25f) + 0.25f * mwir;
            }
            else if (isMotorBurning)
            {
                if (mach >= 1.15f || isRocketBooster)
                {
                    mwir = 0.85f * profile.MissileScale * Lerp(0.65f, 1.05f, aspectNorm);
                }
                else
                {
                    mwir = 0.06f * profile.MissileScale * Lerp(0.50f, 1.40f, aspectNorm);
                }
                lwir = 0.05f * profile.MissileScale + aeroHeat + 0.30f * mwir;
            }
            else
            {
                mwir = 0.025f * profile.MissileScale * Lerp(0.40f, 1.00f, aspectNorm);
                lwir = 0.025f * profile.MissileScale + aeroHeat + 0.25f * mwir;
            }

            float seekerScale = Max(0.15f, 5.5f * (0.68f * mwir + 0.32f * lwir));

            return new ThermalBreakdown(
                mwir,
                lwir,
                seekerScale,
                aspectDeg,
                elevDeg,
                mach,
                isMotorBurning ? 1.0f : 0f,
                false,
                isMotorBurning,
                profile.StealthTier,
                true);
        }

        public static ThermalBreakdown EvaluateHelicopter(
            in TargetThermalProfile profile,
            float speedKnots,
            float maxSpeedKnots,
            bool isInFlight,
            float cosAspect,
            float sinElevation)
        {
            float clampedCos = Clamp(cosAspect, -1f, 1f);
            float clampedSin = Clamp(sinElevation, -1f, 1f);
            float aspectDeg = (float)Math.Acos(clampedCos) * RadToDeg;
            float elevDeg = (float)Math.Asin(clampedSin) * RadToDeg;

            float speedFrac = Clamp01(speedKnots / Max(100f, maxSpeedKnots));
            float powerLoad = !isInFlight ? 0.10f : (0.78f + 0.22f * speedFrac);
            float aspectCurve = CosineAspectInterp(aspectDeg, 0.25f, 0.85f, 1.00f);

            float mwir = 0.22f * profile.SizeFactor * powerLoad * aspectCurve * profile.TailDryShield;
            float lwir = 0.045f * profile.SizeFactor * profile.SkinEmissivity + 0.30f * mwir;
            float seekerScale = Max(0.15f, 5.5f * (0.68f * mwir + 0.32f * lwir));

            return new ThermalBreakdown(
                mwir,
                lwir,
                seekerScale,
                aspectDeg,
                elevDeg,
                speedKnots / 661.47f,
                powerLoad,
                false,
                false,
                profile.StealthTier,
                true);
        }

        public static ThermalBreakdown EvaluateVessel(
            in TargetThermalProfile profile,
            float speedKnots,
            int telegraph,
            float fireUnits,
            float cosAspect,
            float sinElevation)
        {
            float clampedCos = Clamp(cosAspect, -1f, 1f);
            float clampedSin = Clamp(sinElevation, -1f, 1f);
            float aspectDeg = (float)Math.Acos(clampedCos) * RadToDeg;
            float elevDeg = (float)Math.Asin(clampedSin) * RadToDeg;

            float absKnots = speedKnots < 0f ? -speedKnots : speedKnots;
            float load;
            if (absKnots < 1.5f && telegraph <= 0)
            {
                load = 0.30f;
            }
            else
            {
                float absTele = telegraph < 0 ? -telegraph : telegraph;
                float teleLoad = Clamp01(absTele / 5.0f);
                float speedLoad = Clamp01(absKnots / 30.0f);
                load = 0.35f + 0.65f * Max(teleLoad, speedLoad);
            }

            float aspectHull = CosineAspectInterp(aspectDeg, 0.60f, 1.00f, 0.65f);
            float stackMwir = 0.35f * profile.SizeFactor * profile.PlantMwirFactor * load * profile.TailDryShield;
            float hullLwir = 0.48f * profile.SizeFactor * aspectHull * profile.SkinEmissivity;

            float safeFire = Max(0f, fireUnits);
            float fireMwir = 0.90f * safeFire;
            float fireLwir = 0.45f * safeFire;

            float mwir = stackMwir + fireMwir;
            float lwir = hullLwir + 0.25f * stackMwir + fireLwir;

            float seekerScale = Clamp(2.8f * (0.65f * mwir + 0.35f * lwir), 0.30f, 8.0f);

            return new ThermalBreakdown(
                mwir,
                lwir,
                seekerScale,
                aspectDeg,
                elevDeg,
                absKnots / 661.47f,
                load,
                false,
                safeFire >= 0.25f,
                profile.StealthTier,
                true,
                safeFire);
        }

        public static float ComputeIrEnvironmentFactor(
            float backgroundRejection,
            float mwirWeight,
            float sunlightIntensity,
            bool isLookDown,
            float lookDownSin,
            float cosSunAngle,
            bool sunObscuredByClouds,
            out bool sunGlareActive,
            bool isMissileSeeker = false)
        {
            float sun = Clamp01(sunlightIntensity);
            float bgRej = Clamp01(backgroundRejection);
            float mwir = Clamp01(mwirWeight);

            // Cold dark night sky improves thermal background contrast compared to bright midday sky.
            float skyFactor = Lerp(1.06f, 0.98f - 0.03f * mwir, sun);

            float lookDownFactor = 1.0f;
            if (isLookDown)
            {
                float depression = Clamp01((lookDownSin - 0.03f) / 0.40f);
                float lookStrength = Max(0.35f, depression);
                float glint = sunObscuredByClouds ? 0.25f * sun : sun;
                float clutterSeverity = 0.24f + 0.26f * glint * (0.50f + 0.50f * mwir);
                lookDownFactor = 1.0f - lookStrength * (1.0f - bgRej) * clutterSeverity;
            }

            sunGlareActive = false;
            float sunGlareFactor = 1.0f;
            if (!sunObscuredByClouds && sun > 0.20f && cosSunAngle > 0.90f)
            {
                float sunAngleDeg = (float)Math.Acos(Clamp(cosSunAngle, -1f, 1f)) * RadToDeg;
                float coneDeg = Lerp(20f, 6f, bgRej);
                float minGlare = isMissileSeeker ? Lerp(0.72f, 0.86f, bgRej) : Lerp(0.25f, 0.62f, bgRej);
                if (sunAngleDeg < coneDeg)
                {
                    float glareT = Clamp01((coneDeg - sunAngleDeg) / Max(1f, coneDeg - 2f));
                    float dayScale = Clamp01((sun - 0.20f) / 0.50f);
                    sunGlareFactor = Lerp(1.0f, minGlare, glareT * glareT * dayScale);
                    sunGlareActive = sunGlareFactor < 0.95f;
                }
            }

            return Clamp(skyFactor * lookDownFactor * sunGlareFactor, 0.20f, 1.15f);
        }

        public static float ComputeSunSpoofBuildRate(
            in IrSeekerProfile seeker,
            float sunOffBoresightDeg,
            float sunOffLookDeg,
            float seekerGimbalHalfDeg,
            float sunlightIntensity,
            float sunVisibility,
            bool hasActiveTargetLock,
            bool targetInAfterburner,
            float targetDistanceNM)
        {
            if (seeker.SunCaptureConeDeg <= 0.01f)
                return -2.0f;

            if (sunVisibility <= 0.15f || sunlightIntensity <= 0.20f)
                return -2.0f;

            float effectiveGimbal = seekerGimbalHalfDeg > 1f ? seekerGimbalHalfDeg : 28f;
            if (sunOffBoresightDeg > effectiveGimbal)
                return -2.0f;

            float cone = hasActiveTargetLock
                ? seeker.SunCaptureConeDeg
                : Math.Min(effectiveGimbal, seeker.SunCaptureConeDeg * 1.25f);
            if (sunOffLookDeg > cone)
                return -2.0f;

            float angT = Clamp01(1.0f - sunOffLookDeg / Max(0.5f, cone));
            float angularFactor = 0.35f + 0.65f * angT;
            float sunStrength = Clamp01((sunlightIntensity - 0.15f) / 0.55f) * Clamp01(sunVisibility);

            float resist = 0f;
            if (hasActiveTargetLock)
            {
                if (targetInAfterburner && seeker.SunResistanceFactor > 0.01f)
                {
                    if (seeker.SunResistanceFactor >= 0.70f && targetDistanceNM < 2.0f && sunOffLookDeg > 1.8f)
                        return -1.0f;

                    float closeAbGuard = targetDistanceNM < 1.5f ? 0.85f : (targetDistanceNM < 3.5f ? 0.55f : 0.25f);
                    resist = seeker.SunResistanceFactor * closeAbGuard;
                }
                else if (!targetInAfterburner)
                {
                    resist = 0.15f * seeker.SunResistanceFactor;
                }
            }

            float baseRate = 1.0f / Max(0.15f, seeker.SunDwellSeconds);
            return baseRate * angularFactor * sunStrength * Max(0.05f, 1.0f - resist);
        }

        public static float ComputeIrstRangeNM(
            in IrSensorProfile sensor,
            in ThermalBreakdown target,
            float observerAltM,
            float targetAltM)
        {
            float weightedIntensity = sensor.MwirWeight * target.MwirIntensity
                                    + sensor.LwirWeight * target.LwirIntensity;
            float meanAltM = 0.5f * (Max(0f, observerAltM) + Max(0f, targetAltM));
            float atmoFactor = Lerp(0.76f, 1.02f, Clamp01(meanAltM / 9000f));
            float rangeNM = IrstBaseScaleNM * sensor.SensitivityFactor
                          * (float)Math.Sqrt(Max(0f, weightedIntensity)) * atmoFactor;
            return Clamp(rangeNM, 0.5f, 95.0f);
        }

        public static float ComputeIrstRangeNM(
            in IrSensorProfile sensor,
            in ThermalBreakdown target,
            float observerAltM,
            float targetAltM,
            float envFactor)
        {
            float weightedIntensity = sensor.MwirWeight * target.MwirIntensity
                                    + sensor.LwirWeight * target.LwirIntensity;
            float meanAltM = 0.5f * (Max(0f, observerAltM) + Max(0f, targetAltM));
            float atmoFactor = Lerp(0.76f, 1.02f, Clamp01(meanAltM / 9000f));
            float rangeNM = IrstBaseScaleNM * sensor.SensitivityFactor
                          * (float)Math.Sqrt(Max(0f, weightedIntensity)) * atmoFactor * envFactor;
            return Clamp(rangeNM, 0.35f, 95.0f);
        }

        public static float ComputeIrSeekerRangeNM(
            in IrSeekerProfile seeker,
            in ThermalBreakdown target,
            float baseSeekerRangeNM,
            float maxLaunchRangeNM,
            float observerAltM,
            float targetAltM,
            float slantDistanceM,
            float sunlightIntensity = 0.85f,
            float cosSunAngle = -1f,
            bool sunObscuredByClouds = false)
        {
            if (baseSeekerRangeNM <= 0.01f)
                return 0f;

            float refWeighted = seeker.MwirWeight * SeekerRefMwir + seeker.LwirWeight * SeekerRefLwir;
            float targetWeighted = seeker.MwirWeight * target.MwirIntensity + seeker.LwirWeight * target.LwirIntensity;
            float thermalScale = (float)Math.Sqrt(Max(0f, targetWeighted) / Max(0.01f, refWeighted));

            float meanAltM = 0.5f * (Max(0f, observerAltM) + Max(0f, targetAltM));
            float atmoFactor = meanAltM <= 6096f
                ? Lerp(0.86f, 1.00f, meanAltM / 6096f)
                : Lerp(1.00f, 1.12f, Clamp01((meanAltM - 6096f) / 6096f));

            float sinLookDown = 0f;
            bool isLookDown = false;
            if (observerAltM > targetAltM + 500f)
            {
                sinLookDown = Clamp01((observerAltM - targetAltM) / Max(500f, slantDistanceM));
                isLookDown = sinLookDown > 0.05f;
            }

            float envFactor = ComputeIrEnvironmentFactor(
                seeker.BackgroundRejection,
                seeker.MwirWeight,
                sunlightIntensity,
                isLookDown,
                sinLookDown,
                cosSunAngle,
                sunObscuredByClouds,
                out _,
                isMissileSeeker: true);

            float rangeNM = baseSeekerRangeNM * thermalScale * atmoFactor * envFactor;
            float minFloorNM = Math.Min(0.35f, baseSeekerRangeNM * 0.20f);
            float hotCapNM = baseSeekerRangeNM * seeker.HotCapMultiplier;
            if (maxLaunchRangeNM > baseSeekerRangeNM)
            {
                hotCapNM = Math.Min(hotCapNM, maxLaunchRangeNM);
            }

            return Clamp(rangeNM, minFloorNM, hotCapNM);
        }

        public static float ComputeIrSeekerWeatherFactor(
            IrCloudRelation cloudRelation,
            bool isRaining,
            bool isSnowing,
            bool isFog)
        {
            float cloudFactor = cloudRelation switch
            {
                IrCloudRelation.Scattered => 0.82f,
                IrCloudRelation.BrokenInside => 0.62f,
                IrCloudRelation.BrokenAcross => 0.48f,
                IrCloudRelation.OvercastInside => 0.42f,
                IrCloudRelation.OvercastAcross => 0.28f,
                _ => 1.00f
            };

            float precipFactor = 1.00f;
            if (isRaining)
                precipFactor *= 0.82f;
            if (isSnowing)
                precipFactor *= 0.68f;
            if (isFog)
                precipFactor *= 0.55f;

            return Clamp(cloudFactor * precipFactor, 0.22f, 1.00f);
        }

        public static float ApplyIrSeekerWeatherNM(
            float clearRangeNM,
            float baseSeekerRangeNM,
            IrCloudRelation cloudRelation,
            bool isRaining,
            bool isSnowing,
            bool isFog,
            bool isHotPlume = false)
        {
            if (clearRangeNM <= 0f)
                return 0f;

            float weatherFactor = ComputeIrSeekerWeatherFactor(cloudRelation, isRaining, isSnowing, isFog);
            if (weatherFactor >= 0.999f)
                return clearRangeNM;

            float clearFloorNM = Math.Min(0.35f, baseSeekerRangeNM * 0.20f);
            float burnThroughNM = isHotPlume ? 1.15f : 0.80f;
            float cappedBurnThroughNM = Math.Min(burnThroughNM, Math.Min(baseSeekerRangeNM * 0.35f, clearRangeNM * 0.50f));
            float effectiveFloorNM = Math.Max(clearFloorNM, cappedBurnThroughNM);

            return Clamp(clearRangeNM * weatherFactor, effectiveFloorNM, clearRangeNM);
        }

        private static float CosineAspectInterp(float aspectDeg, float val0, float val90, float val180)
        {
            if (aspectDeg <= 90f)
            {
                float t = 0.5f * (1f - (float)Math.Cos((aspectDeg / 90f) * Pi));
                return Lerp(val0, val90, t);
            }
            else
            {
                float t = 0.5f * (1f - (float)Math.Cos(((aspectDeg - 90f) / 90f) * Pi));
                return Lerp(val90, val180, t);
            }
        }

        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Max(float a, float b) => a > b ? a : b;
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}
