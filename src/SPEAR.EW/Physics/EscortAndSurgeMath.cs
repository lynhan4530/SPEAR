#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public static class EscortAndSurgeMath
    {
        public const float UnityPerNmi = 27.559496f;
        public const float TightFormationRadiusNm = 1.2f;
        public const float SurgeDurationSeconds = 45.0f;
        public const float CooldownDurationSeconds = 35.0f;
        public const float OverheatClearThreshold = 0.35f;

        public const float SurgePowerMultiplier = 1.85f;
        public const float OverheatedPowerMultiplier = 0.70f;
        public const float SurgeEsmMultiplier = 1.85f;
        public const float OverheatedEsmMultiplier = 0.80f;
        public const float SurgeDeceptionBoost = 1.20f;
        public const float OverheatedDeceptionScale = 0.75f;

        public static float ComputeEscortCoupling(float targetToEscortDistNm, float coverRangeNm)
        {
            if (coverRangeNm <= 0.1f || targetToEscortDistNm >= coverRangeNm)
                return 0f;

            if (targetToEscortDistNm <= 0f)
                return 1.0f;

            float r = targetToEscortDistNm / coverRangeNm;
            if (r >= 1.0f)
                return 0f;

            double inside = 1.0 - (double)r * r;
            return inside > 0.0 ? (float)Math.Pow(inside, 0.75) : 0f;
        }

        public static float ComputeTightFormationCoupling(float targetToEscortDistNm)
        {
            return ComputeEscortCoupling(targetToEscortDistNm, TightFormationRadiusNm);
        }

        public static float ComputeEffectiveEscortAngularAtten(
            float baseAngularAtten,
            float tightCoupling,
            float sidelobeCoupling,
            in RadarEwProfile radarProfile,
            float surgePowerMult)
        {
            float eff = baseAngularAtten;

            if (tightCoupling > 0.001f)
            {
                float scale = surgePowerMult > 1.01f ? 0.90f : 0.78f;
                float tightFloor = tightCoupling * scale;
                if (tightFloor > 0.95f) tightFloor = 0.95f;
                if (tightFloor > eff) eff = tightFloor;
            }

            if (sidelobeCoupling > 0.001f)
            {
                float slDb = radarProfile.FirstSidelobeDb - radarProfile.AdaptiveNullingDb;
                float firstSlLinear = (float)Math.Pow(10.0, slDb * 0.1);
                float surgeScale = surgePowerMult > 1.01f ? 1.50f : 1.0f;
                float sidelobeFloor = sidelobeCoupling * firstSlLinear * surgeScale;
                if (sidelobeFloor > eff) eff = sidelobeFloor;
            }

            return eff;
        }

        public static float ComputeEscortSelfScreenEquivalentPower(
            float escortPeakPowerKw,
            float escortGainFactor,
            float effectiveResidual,
            float bandPowerFactor,
            float tightCoupling,
            float surgePowerMult)
        {
            if (tightCoupling <= 0.001f || escortPeakPowerKw <= 0f || effectiveResidual <= 0f || bandPowerFactor <= 0f)
                return 0f;

            return 0.55f
                * tightCoupling
                * escortPeakPowerKw
                * 1000.0f
                * escortGainFactor
                * effectiveResidual
                * bandPowerFactor
                * surgePowerMult;
        }

        public static uint SelectPriorityBandsBitmask(
            uint tier1FcrSeekerMask,
            uint tier2SearchMask,
            int maxFocusSlots)
        {
            if (maxFocusSlots <= 0)
                return 0u;

            uint selected = 0u;
            int count = 0;

            for (int bit = 0; bit < 16 && count < maxFocusSlots; bit++)
            {
                uint mask = 1u << bit;
                if ((tier1FcrSeekerMask & mask) != 0u)
                {
                    selected |= mask;
                    count++;
                }
            }

            for (int bit = 0; bit < 16 && count < maxFocusSlots; bit++)
            {
                uint mask = 1u << bit;
                if ((tier2SearchMask & mask) != 0u && (selected & mask) == 0u)
                {
                    selected |= mask;
                    count++;
                }
            }

            return selected;
        }

        public static int CountBits(uint mask)
        {
            int count = 0;
            while (mask != 0u)
            {
                mask &= mask - 1u;
                count++;
            }
            return count;
        }

        public static float ComputeSmartBandPowerFactor(
            int totalActiveBands,
            int combinedSimultaneousBands,
            int podsAssignedToCorridor,
            in EcmEwProfile profile,
            JammerEnergyMode mode,
            bool isFocusedBand,
            int activeThreatBandCount)
        {
            int bands = totalActiveBands < 1 ? 1 : totalActiveBands;
            int effSim = combinedSimultaneousBands > profile.SimultaneousBands
                ? combinedSimultaneousBands
                : profile.SimultaneousBands;
            if (effSim < 1) effSim = 1;

            float ratio = (float)effSim / bands;
            float baseDilution = ratio >= 1.0f ? 1.0f : Math.Max(0.35f, (float)Math.Sqrt(ratio));

            if (mode == JammerEnergyMode.Wide)
            {
                return baseDilution > 1.0f ? 1.0f : baseDilution;
            }

            if (isFocusedBand)
            {
                if (activeThreatBandCount > 0 && activeThreatBandCount <= effSim)
                {
                    return 1.0f;
                }

                float focused = Math.Min(1.0f, baseDilution * 2.2f);
                return focused > 1.0f ? 1.0f : focused;
            }

            return baseDilution * 0.25f;
        }

        public static void GetSurgeThermalProfile(
            EcmArchitecture arch,
            out float surgeDurationSec,
            out float cooldownDurationSec,
            out float overheatThrottleMult)
        {
            switch (arch)
            {
                case EcmArchitecture.Barrage:
                    surgeDurationSec = 30.0f;
                    cooldownDurationSec = 45.0f;
                    overheatThrottleMult = 0.60f;
                    break;
                case EcmArchitecture.MultiBeamAESA:
                    surgeDurationSec = 65.0f;
                    cooldownDurationSec = 22.0f;
                    overheatThrottleMult = 0.82f;
                    break;
                case EcmArchitecture.Spot:
                case EcmArchitecture.Deceptive:
                default:
                    surgeDurationSec = SurgeDurationSeconds;
                    cooldownDurationSec = CooldownDurationSeconds;
                    overheatThrottleMult = OverheatedPowerMultiplier;
                    break;
            }
        }

        public static void StepThermalState(
            ref float heat,
            ref bool isSurging,
            ref bool isOverheated,
            bool isRadiating,
            float dtSeconds)
        {
            StepThermalState(ref heat, ref isSurging, ref isOverheated, isRadiating, dtSeconds, EcmArchitecture.Spot, 1.0f, 1.0f);
        }

        public static void StepThermalState(
            ref float heat,
            ref bool isSurging,
            ref bool isOverheated,
            bool isRadiating,
            float dtSeconds,
            EcmArchitecture arch,
            float heatRiseMult,
            float cooldownRateMult)
        {
            if (dtSeconds <= 0f)
                return;

            GetSurgeThermalProfile(arch, out float surgeDur, out float coolDur, out _);
            float riseRate = (heatRiseMult > 0.1f ? heatRiseMult : 1.0f) / surgeDur;
            float coolRate = (cooldownRateMult > 0.1f ? cooldownRateMult : 1.0f) / coolDur;

            if (isSurging && isRadiating && !isOverheated)
            {
                heat += dtSeconds * riseRate;
                if (heat >= 1.0f)
                {
                    heat = 1.0f;
                    isSurging = false;
                    isOverheated = true;
                }
                return;
            }

            if (isSurging && (!isRadiating || isOverheated))
            {
                isSurging = false;
            }

            if (heat > 0f)
            {
                heat -= dtSeconds * coolRate;
                if (heat <= 0f)
                {
                    heat = 0f;
                    isOverheated = false;
                }
                else if (isOverheated && heat <= OverheatClearThreshold)
                {
                    isOverheated = false;
                }
            }
            else
            {
                heat = 0f;
                isOverheated = false;
            }
        }

        public static float GetThermalPowerMultiplier(bool isSurging, bool isOverheated)
        {
            if (isOverheated) return OverheatedPowerMultiplier;
            if (isSurging) return SurgePowerMultiplier;
            return 1.0f;
        }

        public static float GetThermalPowerMultiplier(bool isSurging, bool isOverheated, EcmArchitecture arch)
        {
            if (isOverheated)
            {
                GetSurgeThermalProfile(arch, out _, out _, out float throttle);
                return throttle;
            }
            if (isSurging) return SurgePowerMultiplier;
            return 1.0f;
        }

        public static float GetThermalEsmMultiplier(bool isSurging, bool isOverheated)
        {
            if (isOverheated) return OverheatedEsmMultiplier;
            if (isSurging) return SurgeEsmMultiplier;
            return 1.0f;
        }

        public static float GetThermalDeceptionMultiplier(bool isSurging, bool isOverheated)
        {
            if (isOverheated) return OverheatedDeceptionScale;
            if (isSurging) return SurgeDeceptionBoost;
            return 1.0f;
        }
    }
}
