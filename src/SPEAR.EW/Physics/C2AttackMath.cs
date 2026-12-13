#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public static class C2AttackMath
    {
        public const float LightThreshold = .35f, HeavyThreshold = .75f, SevereThreshold = 1.20f;
        public const float SaturationLoad = 1.80f, SatcomMaxLoad = .74f;
        public const float ReferenceAirborneErpKw = 420f, ReferenceStandoffKm = 100f;
        public const float MaxOrientDelayMult = 2.50f, MaxAcquisitionMult = 1.85f, MaxAutomaticMountAcqMult = 1.15f;
        public const float MinC2PowerScale = .50f, MaxC2PowerScale = 1.50f;

        public static float GetRadarEaPowerMultiplier(AirborneEaMode mode) =>
            mode == AirborneEaMode.C2Attack ? 0f : mode == AirborneEaMode.Hybrid ? .65f : 1f;

        public static float GetC2AttackModeMultiplier(AirborneEaMode mode) =>
            mode == AirborneEaMode.C2Attack ? 1f : mode == AirborneEaMode.Hybrid ? .65f : 0f;

        public static float GetCommsJamMultiplier(EcmCapabilities caps, AirborneEaMode mode, float c2PowerScale, bool isPrimaryC2Band)
        {
            if ((caps & EcmCapabilities.C2Attack) == 0 || mode == AirborneEaMode.RadarEa) return 1f;
            float scale = Math.Clamp(c2PowerScale, MinC2PowerScale, MaxC2PowerScale);
            return scale * (mode == AirborneEaMode.C2Attack
                ? (isPrimaryC2Band ? 2.2f : 1.35f) : (isPrimaryC2Band ? 1.4f : 1.15f));
        }

        public static float GetC2BandWeight(C2BandClass bandClass) => bandClass switch
        {
            C2BandClass.PrimaryCommsVhUhfL => 1f,
            C2BandClass.MidCommsS => .75f,
            C2BandClass.UpperCommsC => .60f,
            C2BandClass.HighRadarXKu => .25f,
            _ => 0f
        };

        public static float ComputeNormalizedErpFactor(float clampedPeakPowerKw, float gainFactor) =>
            clampedPeakPowerKw <= 0 || gainFactor <= 0 ? 0 :
            Math.Clamp((float)Math.Sqrt((double)clampedPeakPowerKw * gainFactor / ReferenceAirborneErpKw), .35f, 1.5f);

        public static float ComputeVictimResilience(DatalinkJamTier linkTier, int crewSkillTier, float cecHealthFactor)
        {
            float tier = linkTier switch
            {
                DatalinkJamTier.Tier0_SatcomImmune => 4f,
                DatalinkJamTier.Tier1_DirectionalLpi => 3.2f,
                DatalinkJamTier.Tier2_FhssTactical => .85f,
                _ => .25f
            };
            return tier * (.85f + .075f * Math.Clamp(crewSkillTier, 0, 4)) * (.5f + .5f * Math.Clamp(cecHealthFactor, 0f, 1f));
        }

        public static float ComputeJammerC2Contribution(float clampedPeakKw, float gainFactor, float c2PowerScale,
            float modeMult, float bandWeight, float bandPowerFactor, float combinedMult, float beamEmission,
            float rangeKm, float victimResilience)
        {
            if (clampedPeakKw <= 0 || gainFactor <= 0 || c2PowerScale <= 0 || modeMult <= 0 || bandWeight <= 0 ||
                bandPowerFactor <= 0 || combinedMult <= 0 || beamEmission <= 0 || victimResilience <= 1e-4f) return 0f;
            double range = ReferenceStandoffKm / Math.Max(1.0, rangeKm);
            double erp = ComputeNormalizedErpFactor(clampedPeakKw, gainFactor);
            return (float)(erp * Math.Clamp(c2PowerScale, MinC2PowerScale, MaxC2PowerScale) *
                modeMult * bandWeight * bandPowerFactor * combinedMult * beamEmission * (range * range) / victimResilience);
        }

        public static float ClampVictimC2Load(float rawLoad, bool isSatcom) =>
            rawLoad <= 0 ? 0 : isSatcom ? Math.Min(rawLoad, SatcomMaxLoad) : rawLoad;

        public static C2DisruptionLevel ClassifyDisruption(float c2Load) =>
            c2Load >= SevereThreshold ? C2DisruptionLevel.Severe :
            c2Load >= HeavyThreshold ? C2DisruptionLevel.Heavy :
            c2Load >= LightThreshold ? C2DisruptionLevel.Light : C2DisruptionLevel.None;

        private static float Lerp(float a, float b, float t) => a + (b - a) * t;

        private static float Delay(float load, float light, float heavy, float severe, float cap) =>
            load < LightThreshold ? 1f :
            load < HeavyThreshold ? Lerp(light, heavy, (load - LightThreshold) / .4f) :
            load < SevereThreshold ? Lerp(heavy, severe, (load - HeavyThreshold) / .45f) :
            load < SaturationLoad ? Lerp(severe, cap, (load - SevereThreshold) / .6f) : cap;

        public static float ComputeOrientDelayMultiplier(float c2Load) =>
            Delay(c2Load, 1.25f, 1.55f, 2.10f, MaxOrientDelayMult);

        public static float ComputeAcquisitionMultiplier(float c2Load, bool isAutomaticMount) =>
            Math.Min(isAutomaticMount ? MaxAutomaticMountAcqMult : MaxAcquisitionMult,
                Delay(c2Load, 1.1f, 1.25f, 1.55f, MaxAcquisitionMult));

        public static int ComputeDegradedOrientLimit(int baseLimit, C2DisruptionLevel level) =>
            baseLimit <= 1 ? baseLimit : level == C2DisruptionLevel.Severe ? baseLimit / 2 + baseLimit % 2 :
            level == C2DisruptionLevel.Heavy ? baseLimit - 1 : baseLimit;

        public static float ComputeCounterArmC2DelaySec(float c2Load) =>
            c2Load < LightThreshold ? 0f : Lerp(2f, 8f, Math.Clamp((c2Load - LightThreshold) / 1.45f, 0f, 1f));

        public static float ComputeAiLaunchThrottleSec(C2DisruptionLevel level) =>
            level == C2DisruptionLevel.Severe ? 45f : level == C2DisruptionLevel.Heavy ? 20f : 0f;

        public static float ComputeRaiseAlertDeferralSec(int crewSkillTier) => 30f - 3.75f * Math.Clamp(crewSkillTier, 0, 4);

        public static float ComputeRelativeAzimuthDeg(float fwdX, float fwdZ, float dx, float dz)
        {
            // Both dot products share the same normalization divisor, which cancels in atan2.
            if ((fwdX == 0 && fwdZ == 0) || (dx == 0 && dz == 0)) return 0;
            return (float)(Math.Atan2((double)fwdZ * dx - (double)fwdX * dz,
                (double)fwdX * dx + (double)fwdZ * dz) * (180.0 / Math.PI));
        }

        private static float Norm360(float a) => ((a % 360f) + 360f) % 360f;

        public static bool IsAngleInSector(float relAzDeg, float minDeg, float maxDeg)
        {
            float span = maxDeg - minDeg;
            if (span <= 0f) span = Norm360(span);
            return span >= 359.999f || Norm360(relAzDeg - minDeg) <= span + .001f;
        }
    }
}
