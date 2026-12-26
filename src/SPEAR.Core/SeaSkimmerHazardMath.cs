using System;

namespace SPEAR.Core
{
    public enum RadaltGuidanceTier
    {
        None = 0,
        LegacyAnalog = 1,
        ModernDigital = 2
    }

    public readonly struct WaveCrestHazardEval
    {
        public readonly float HazardRatePerSec;
        public readonly float TenSecStrikeProb;
        public readonly float AdaptiveFloorMeters;
        public readonly float SignificantWaveHeightMeters;
        public readonly bool IsAtRisk;
        public readonly bool AdaptiveFloorActive;

        public WaveCrestHazardEval(
            float hazardRatePerSec,
            float adaptiveFloorMeters,
            float significantWaveHeightMeters,
            bool adaptiveFloorActive)
        {
            HazardRatePerSec = hazardRatePerSec;
            TenSecStrikeProb = hazardRatePerSec > 0f ? 1f - MathF.Exp(-hazardRatePerSec * 10f) : 0f;
            AdaptiveFloorMeters = adaptiveFloorMeters;
            SignificantWaveHeightMeters = significantWaveHeightMeters;
            IsAtRisk = hazardRatePerSec >= 0.001f;
            AdaptiveFloorActive = adaptiveFloorActive;
        }
    }

    public struct WaveCrestRiskState
    {
        public float SurvivalBudget;
        public float HazardAccum;
        public float LastHazardRatePerSec;
        public float LastTenSecStrikeProb;
        public bool Initialized;
        public bool StruckWave;
        public bool AdaptiveFloorApplied;

        public void Reset()
        {
            this = default;
        }
    }

    /// <summary>
    /// Zero-GC sea-skimming wave-crest strike hazard physics using a Rayleigh/Forristall
    /// crest exceedance model and an inhomogeneous Cox survival accumulator.
    /// </summary>
    public static class SeaSkimmerHazardMath
    {
        private const float FeetToMeters = 0.3048f;
        private const float MaxSeaSkimAltFt = 150.0f;
        private const float MinFlightTimeSec = 4.0f;
        private const float MaxPitchDeg = 15.0f;
        private const float HullImpactGuardMeters = 220.0f;
        private const float CrestScaleStokesForristall = 0.58f;
        private const float LegacyAvoidanceFactor = 0.045f;
        private const float ModernAvoidanceFactor = 0.012f;

        private static readonly string[] ModernDigitalRadaltPatterns =
        {
            // Exocet Block 3 & SM40 (NOT Block 1/2!)
            "mm-40_b3", "mm40_b3", "mm40b3", "mm-40_block3", "mm40_block3", "sm40", "sm-40",
            // NSM / JSM / LRASM / 3SM
            "nsm", "jsm", "rgm_184", "rgm-184", "lrasm", "agm-158c", "rgm_158c", "rgm-158c", "3sm_tyrfing",
            // RBS-15 Mk3/4, Marte ER, Sea Venom, MANSUP
            "rbs15_mk3", "rbs15_mk4", "rbs-15_mk3", "rbs-15_mk4", "marte_er", "marte_mk2", "sea_venom", "mansup",
            // Russian / Chinese / Asian modern digital skimmers
            "kh-35", "kh35", "3m24", "oniks", "brahmos", "p-800",
            "ss-n-26", "ss_n_26", "3m55", "ss-n-27", "ss_n_27",
            "kalibr", "3m-54", "3m54", "ss_n_30", "ss-n-30", "r_360_neptune",
            "yj-18", "yj_18", "yj-83", "yj83", "yj_82", "yj-12", "cj-10", "cj_10", "cj10",
            "asm-2", "asm-3", "12ssm", "type12", "type_12", "type17", "type25",
            "ssm-700k", "ssm-750k", "hf-2_blk2", "hf-3",
            // Harpoon Block II & Tactical Tomahawk / Kh-555 & underscore/NATO Workshop variants
            "harpoon_b2", "agm-84l", "agm84l", "rgm-84l", "ugm-84l",
            "rgm-109e", "rgm_109e", "rgm-109m", "ugm-109e", "ugm_109e", "kh-555", "kh555",
            "agm_158c", "jassm", "as-20", "as_20", "ss_n_25", "ss-n-25", "blk2_mod2", "antiship_2"
        };

        public static RadaltGuidanceTier ClassifyRadaltTier(
            string? ammoId,
            float seaSkimAltFt,
            float terminalAltFt,
            float finalAltFt,
            int iocYear,
            bool isModernSeeker,
            bool isAswSubmunition = false)
        {
            if (isAswSubmunition)
                return RadaltGuidanceTier.None;

            float minPositiveFt = float.MaxValue;
            if (seaSkimAltFt > 0f && seaSkimAltFt < minPositiveFt) minPositiveFt = seaSkimAltFt;
            if (terminalAltFt > 0f && terminalAltFt < minPositiveFt) minPositiveFt = terminalAltFt;
            if (finalAltFt > 0f && finalAltFt < minPositiveFt) minPositiveFt = finalAltFt;

            if (minPositiveFt == float.MaxValue || minPositiveFt > MaxSeaSkimAltFt)
                return RadaltGuidanceTier.None;

            if (!string.IsNullOrEmpty(ammoId))
            {
                string id = ammoId!;
                for (int i = 0; i < ModernDigitalRadaltPatterns.Length; i++)
                {
                    if (id.IndexOf(ModernDigitalRadaltPatterns[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        return RadaltGuidanceTier.ModernDigital;
                }
            }

            if (isModernSeeker && iocYear >= 2000)
                return RadaltGuidanceTier.ModernDigital;

            return RadaltGuidanceTier.LegacyAnalog;
        }

        public static float ComputeAdaptiveMinAltMeters(RadaltGuidanceTier tier, int seaState)
        {
            int clamped = SeaStateTable.ClampSeaState(seaState);
            if (tier != RadaltGuidanceTier.ModernDigital || clamped < 4)
                return 0f;

            return 0.85f * SeaStateTable.GetSignificantWaveHeightMeters(clamped) + 1.5f;
        }

        public static WaveCrestHazardEval EvaluateWaveStrikeHazard(
            float altMeters,
            float speedKnots,
            float pitchDeg,
            int seaState,
            RadaltGuidanceTier tier,
            bool isOverWater,
            float horizontalDistToTargetMeters,
            float flightTimeSec,
            bool isPoppingUp)
        {
            int clampedSs = SeaStateTable.ClampSeaState(seaState);
            float hs = SeaStateTable.GetSignificantWaveHeightMeters(clampedSs);
            float adaptiveFloor = ComputeAdaptiveMinAltMeters(tier, clampedSs);
            bool adaptiveFloorActive = adaptiveFloor > 0f;

            if (tier == RadaltGuidanceTier.None
                || !isOverWater
                || clampedSs < 3
                || isPoppingUp
                || !float.IsFinite(altMeters)
                || !float.IsFinite(speedKnots)
                || !float.IsFinite(pitchDeg)
                || !float.IsFinite(flightTimeSec)
                || !float.IsFinite(horizontalDistToTargetMeters)
                || flightTimeSec < MinFlightTimeSec
                || MathF.Abs(pitchDeg) > MaxPitchDeg
                || (horizontalDistToTargetMeters >= 0f && horizontalDistToTargetMeters < HullImpactGuardMeters)
                || altMeters <= 0f)
            {
                return new WaveCrestHazardEval(0f, adaptiveFloor, hs, adaptiveFloorActive);
            }

            if (altMeters > 1.35f * hs + 1.5f)
                return new WaveCrestHazardEval(0f, adaptiveFloor, hs, adaptiveFloorActive);

            float tp = SeaStateTable.GetWavePeriodSeconds(clampedSs);
            float lw = MathF.Max(15.0f, 1.56f * tp * tp);
            float cw = 1.56f * tp;
            float vMps = MathF.Max(10.0f, speedKnots * SpearUnits.MpsPerKnot);
            float fEnc = Math.Clamp((vMps + 0.5f * cw) / lw, 0.1f, 15.0f);

            float ratio = altMeters / MathF.Max(0.1f, CrestScaleStokesForristall * hs);
            float pCrest = MathF.Exp(-2.0f * ratio * ratio);

            float kAvoid = tier == RadaltGuidanceTier.ModernDigital
                ? ModernAvoidanceFactor
                : LegacyAvoidanceFactor;

            if (speedKnots > 700f)
                kAvoid *= 1.0f + Math.Clamp((speedKnots - 700f) / 900f, 0f, 1.2f);

            float lambda = Math.Clamp(fEnc * pCrest * kAvoid, 0f, 2.0f);
            if (lambda < 1e-5f)
                lambda = 0f;

            return new WaveCrestHazardEval(lambda, adaptiveFloor, hs, adaptiveFloorActive);
        }

        public static float ComputeSurvivalBudget(int missileUid, int launchBucket)
        {
            ulong x = ((ulong)(uint)missileUid << 32) | (uint)launchBucket;
            x = SplitMix64(x);
            double u = (x >> 11) * (1.0 / (1UL << 53));
            if (u < 1e-6) u = 1e-6;
            if (u > 1.0 - 1e-6) u = 1.0 - 1e-6;
            return -MathF.Log((float)u);
        }

        public static bool StepHazardAccum(
            ref WaveCrestRiskState state,
            in WaveCrestHazardEval eval,
            float dtSec,
            int missileUid,
            int launchBucket)
        {
            if (!state.Initialized)
            {
                state.SurvivalBudget = ComputeSurvivalBudget(missileUid, launchBucket);
                state.Initialized = true;
            }

            state.LastHazardRatePerSec = eval.HazardRatePerSec;
            state.LastTenSecStrikeProb = eval.TenSecStrikeProb;

            float safeDt = float.IsFinite(dtSec) ? Math.Clamp(dtSec, 0f, 1.0f) : 0f;
            if (safeDt > 0f && eval.HazardRatePerSec > 0f)
                state.HazardAccum += eval.HazardRatePerSec * safeDt;

            if (!state.StruckWave && state.HazardAccum >= state.SurvivalBudget)
            {
                state.StruckWave = true;
                return true;
            }

            return false;
        }

        public static float FeetToMetersConv(float feet) => feet * FeetToMeters;

        internal static ulong SplitMix64(ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
            x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
            return x ^ (x >> 31);
        }
    }
}
