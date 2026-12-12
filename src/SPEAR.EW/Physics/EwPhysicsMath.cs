#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public static class EwPhysicsMath
    {
        public const double UnityToMeters = 67.200066;
        public const double UnityToMetersSq = 4515.8486;

        public static float ComputeEffectiveEccmResidual(float jamEffectiveness, float jamResistance)
        {
            if (jamEffectiveness <= 0f || jamResistance >= 0.999f)
                return 0f;
            float jr = Math.Max(0f, Math.Min(0.99f, jamResistance));
            double atten = Math.Pow(10.0, -3.2 * jr);
            return Math.Min(1.0f, (float)(jamEffectiveness * atten));
        }

        public static float ComputeJammerEraFactor(EcmArchitecture arch)
        {
            return arch switch
            {
                EcmArchitecture.Barrage => 0.25f,
                EcmArchitecture.Spot => 0.55f,
                EcmArchitecture.Deceptive => 0.75f,
                EcmArchitecture.MultiBeamAESA => 1.00f,
                _ => 0.50f
            };
        }

        public static float ComputeEffectiveEccmResidual(float jamEffectiveness, float jamResistance, EcmArchitecture jammerArch)
        {
            float baseRes = ComputeEffectiveEccmResidual(jamEffectiveness, jamResistance);
            if (baseRes <= 0f || jamResistance <= 0.01f)
                return baseRes;

            float eraFactor = ComputeJammerEraFactor(jammerArch);
            float blend = Math.Min(1.0f, jamResistance * 1.4f);
            float eraScale = 1.0f + (eraFactor - 1.0f) * blend;
            return Math.Min(1.0f, baseRes * eraScale);
        }

        public static float ComputeAngularAttenuation(float offAxisDeg, float beamWidthDeg, in RadarEwProfile profile)
        {
            float halfBeam = Math.Min(12.0f, Math.Max(0.5f, beamWidthDeg * 0.5f));
            float absAngle = offAxisDeg < 0f ? -offAxisDeg : offAxisDeg;

            if (absAngle <= halfBeam)
            {
                float ratio = absAngle / halfBeam;
                return (float)Math.Pow(10.0, -0.3 * ratio * ratio);
            }

            float firstSlDb = profile.FirstSidelobeDb - profile.AdaptiveNullingDb;
            float farSlDb = profile.FarSidelobeDb - profile.AdaptiveNullingDb;
            float transitionEnd = 4.0f * halfBeam;

            if (absAngle <= transitionEnd)
            {
                float t = (absAngle - halfBeam) / (3.0f * halfBeam);
                float db = -3.0f + t * (firstSlDb - (-3.0f));
                return (float)Math.Pow(10.0, db * 0.1);
            }

            float farEnd = 12.0f * halfBeam;
            if (absAngle >= farEnd)
            {
                return (float)Math.Pow(10.0, farSlDb * 0.1);
            }

            float tFar = (absAngle - transitionEnd) / (farEnd - transitionEnd);
            float dbFar = firstSlDb + tFar * (farSlDb - firstSlDb);
            return (float)Math.Pow(10.0, dbFar * 0.1);
        }

        public static float ComputeJammerOffBoresightEmission(float angleFromJammerAimDeg, float jamConeHalfFovDeg)
        {
            return ComputeJammerOffBoresightEmission(angleFromJammerAimDeg, jamConeHalfFovDeg, EcmArchitecture.Spot);
        }

        public static float ComputeJammerOffBoresightEmission(
            float angleFromJammerAimDeg,
            float jamConeHalfFovDeg,
            EcmArchitecture arch)
        {
            float absAngle = angleFromJammerAimDeg < 0f ? -angleFromJammerAimDeg : angleFromJammerAimDeg;
            float halfFov = jamConeHalfFovDeg > 1f ? jamConeHalfFovDeg : 15f;
            if (absAngle <= halfFov)
                return 1.0f;

            float shoulderDbStart;
            float flankDbStart;
            float rearDbStart;
            float rearDbEnd;

            switch (arch)
            {
                case EcmArchitecture.Barrage:
                    shoulderDbStart = -10.0f;
                    flankDbStart = -16.0f;
                    rearDbStart = -20.0f;
                    rearDbEnd = -22.0f;
                    break;
                case EcmArchitecture.MultiBeamAESA:
                    shoulderDbStart = -20.0f;
                    flankDbStart = -32.0f;
                    rearDbStart = -38.0f;
                    rearDbEnd = -42.0f;
                    break;
                case EcmArchitecture.Spot:
                case EcmArchitecture.Deceptive:
                default:
                    shoulderDbStart = -12.0f;
                    flankDbStart = -22.0f;
                    rearDbStart = -26.0f;
                    rearDbEnd = -30.0f;
                    break;
            }

            float shoulderEnd = halfFov + 25.0f;
            if (absAngle <= shoulderEnd)
            {
                float t = (absAngle - halfFov) / 25.0f;
                float db = shoulderDbStart + (flankDbStart - shoulderDbStart) * t;
                return (float)Math.Pow(10.0, db * 0.1);
            }

            if (absAngle <= 90.0f)
            {
                float span = 90.0f - shoulderEnd;
                float t = span > 1f ? (absAngle - shoulderEnd) / span : 1.0f;
                float db = flankDbStart + (rearDbStart - flankDbStart) * t;
                return (float)Math.Pow(10.0, db * 0.1);
            }

            float rearT = Math.Min(1.0f, (absAngle - 90.0f) / 90.0f);
            float rearDb = rearDbStart + (rearDbEnd - rearDbStart) * rearT;
            return (float)Math.Pow(10.0, rearDb * 0.1);
        }

        public static float ComputeFriendlyEmiTxCoupling(
            float angleFromJammerAimDeg,
            float jamConeHalfFovDeg,
            EcmArchitecture arch)
        {
            float absAngle = angleFromJammerAimDeg < 0f ? -angleFromJammerAimDeg : angleFromJammerAimDeg;
            float halfFov = jamConeHalfFovDeg > 1f ? jamConeHalfFovDeg : 15f;
            bool inBeam = absAngle <= halfFov;

            float pattern = ComputeJammerOffBoresightEmission(absAngle, halfFov, arch);
            float rflFactor;
            switch (arch)
            {
                case EcmArchitecture.Barrage:
                    rflFactor = inBeam ? 1.0f : 0.631f;
                    break;
                case EcmArchitecture.MultiBeamAESA:
                    rflFactor = inBeam ? 0.251f : 0.000035f; // -44.5 dB digital active RFL notching [Gameplay Estimate]
                    break;
                case EcmArchitecture.Spot:
                case EcmArchitecture.Deceptive:
                default:
                    rflFactor = inBeam ? 1.0f : 0.00035f; // -34.5 dB 1980s TEAMS/RFL guard-band notching [Gameplay Estimate]
                    break;
            }

            return pattern * rflFactor;
        }

        public static float ComputeBandPowerFactor(int totalActiveBands, in EcmEwProfile profile, JammerEnergyMode mode, bool isFocusedBand)
        {
            int bands = totalActiveBands < 1 ? 1 : totalActiveBands;
            float ratio = (float)profile.SimultaneousBands / bands;
            float baseDilution = ratio >= 1.0f ? 1.0f : Math.Max(0.35f, (float)Math.Sqrt(ratio));

            if (mode == JammerEnergyMode.Wide)
                return baseDilution;

            if (isFocusedBand)
                return Math.Min(1.0f, baseDilution * 2.2f);

            return baseDilution * 0.25f;
        }

        public static void ComputeRadarModeFactors(
            RadarEnergyMode requestedMode,
            in RadarEwProfile profile,
            bool targetInJamCorridor,
            out float signalPowerMult,
            out float maxRangeMult,
            out float esmPowerMult)
        {
            RadarEnergyMode effectiveMode = profile.CanElectronicSteer ? requestedMode : RadarEnergyMode.Balanced;

            switch (effectiveMode)
            {
                case RadarEnergyMode.BurnThrough:
                    if (profile.Tier == RadarEccmTier.PESA)
                    {
                        signalPowerMult = targetInJamCorridor ? 3.0f : 1.0f;
                        maxRangeMult = targetInJamCorridor ? 1.0f : 0.62f;
                        esmPowerMult = 2.60f;
                    }
                    else if (profile.Tier == RadarEccmTier.LPI)
                    {
                        signalPowerMult = targetInJamCorridor ? 3.5f : 1.0f;
                        maxRangeMult = targetInJamCorridor ? 1.0f : 0.80f;
                        esmPowerMult = 1.60f * Math.Min(1.0f, profile.BaselineEsmPowerMult);
                    }
                    else
                    {
                        signalPowerMult = targetInJamCorridor ? 3.5f : 1.0f;
                        maxRangeMult = targetInJamCorridor ? 1.0f : 0.78f;
                        esmPowerMult = 1.95f;
                    }
                    break;

                case RadarEnergyMode.Lpi:
                    signalPowerMult = 0.78f * 0.78f * 0.78f * 0.78f;
                    maxRangeMult = 0.78f;
                    esmPowerMult = 0.30f * Math.Min(1.0f, profile.BaselineEsmPowerMult);
                    break;

                case RadarEnergyMode.Balanced:
                default:
                    signalPowerMult = 1.0f;
                    maxRangeMult = 1.0f;
                    esmPowerMult = profile.BaselineEsmPowerMult;
                    break;
            }
        }

        public static double ComputeStandoffNoiseFactor(
            double jammerPeakPowerKw,
            double jammerGainFactor,
            double effectiveResidual,
            double bandPowerFactor,
            double angularAttenuation,
            double distSqUnity)
        {
            if (effectiveResidual <= 0.0 || bandPowerFactor <= 0.0 || angularAttenuation <= 0.0)
                return 0.0;

            double distSqM2 = distSqUnity * UnityToMetersSq;
            if (distSqM2 < 1.0)
                distSqM2 = 1.0;

            return (jammerPeakPowerKw * 1000.0 * jammerGainFactor * effectiveResidual * bandPowerFactor * angularAttenuation * 4.0 * Math.PI) / distSqM2;
        }

        public static double ComputeCombinedBurnThroughMeters(
            double supportNoiseFactor,
            double selfScreenNoisePower,
            double rcs,
            double peakPowerKw,
            double gainFactor,
            double jamToSignalBurnThroughRatio,
            double crewReduction,
            double baseMaxRangeMeters)
        {
            double ssjFactor = selfScreenNoisePower * 4.0 * Math.PI;
            if (supportNoiseFactor <= 0.0 && ssjFactor <= 0.0)
                return baseMaxRangeMeters;

            double signalFactor = jamToSignalBurnThroughRatio * (peakPowerKw * 1000.0) * gainFactor * rcs;
            double burnThroughMeters;

            if (supportNoiseFactor <= 0.0)
            {
                burnThroughMeters = Math.Sqrt(signalFactor / ssjFactor);
            }
            else
            {
                double discriminant = ssjFactor * ssjFactor + 4.0 * supportNoiseFactor * signalFactor;
                burnThroughMeters = Math.Sqrt((-ssjFactor + Math.Sqrt(discriminant)) / (2.0 * supportNoiseFactor));
            }

            burnThroughMeters *= crewReduction;
            return burnThroughMeters < baseMaxRangeMeters ? burnThroughMeters : baseMaxRangeMeters;
        }
    }
}
