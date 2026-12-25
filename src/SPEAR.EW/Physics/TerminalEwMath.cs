#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public enum TerminalSoftKillStage
    {
        None = 0,
        GateWalking = 1,
        LockBreakCoast = 2,
        SoftKilledWideMiss = 3
    }

    public static class TerminalEwMath
    {
        public const float UnityPerNmi = 27.559496f;
        public const float MetersPerUnity = 67.200066f;
        public const float SurfaceDeceptionMaxRangeNmi = 4.8f;
        public const float AirDeceptionMaxRangeNmi = 4.0f;
        public const float MinBurnThroughFloorNmi = 0.35f;

        public static float ComputeJammerDeceptionFactor(EcmArchitecture arch)
        {
            return arch switch
            {
                EcmArchitecture.Barrage => 0.55f,
                EcmArchitecture.Spot => 0.80f,
                EcmArchitecture.Deceptive => 1.10f,
                EcmArchitecture.MultiBeamAESA => 1.35f,
                _ => 0.80f
            };
        }

        public static float ComputeEffectiveAntiJammerBonus(float rawAntiJammerBonus, in MissileEwProfile profile)
        {
            if (float.IsNaN(rawAntiJammerBonus))
                return profile.DefaultAntiJammerBonus;

            // Missing INI AntiJammerBonus defaults to 1.0f in Sea Power -> replace with tier default.
            if (rawAntiJammerBonus > 0.999f && profile.WasMissingIniBonus)
                return profile.DefaultAntiJammerBonus;

            // Clamp extreme Workshop INI outliers (e.g. 1.30, 0.01, 0.05, 0.95) into the verified real-world seeker tier band.
            return profile.ClampAntiJammerBonus(rawAntiJammerBonus);
        }

        public static float ResolveRuntimeAntiJammerBonus(
            float rawAntiJammerBonus,
            in MissileEwProfile profile,
            bool normalizeEnabled)
        {
            if (normalizeEnabled)
                return ComputeEffectiveAntiJammerBonus(rawAntiJammerBonus, in profile);

            return float.IsNaN(rawAntiJammerBonus) ? profile.DefaultAntiJammerBonus : rawAntiJammerBonus;
        }

        public static bool ShouldEvaluateActiveDeception(bool isAntiRadiationOrDualModeArm, bool inPassiveHoj)
        {
            return !isAntiRadiationOrDualModeArm && !inPassiveHoj;
        }

        public static float ComputeWideMissSideSign(int missileUid)
        {
            unchecked
            {
                uint h = (uint)missileUid * 2654435761u;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                return (h & 1u) == 0u ? 1f : -1f;
            }
        }

        public static float ComputeHojWanderFrequencyRadPerSec(bool isAirborneTarget)
        {
            return isAirborneTarget ? 0.95f : 0.18f;
        }

        public static float ComputeWideMissRampDurationSeconds(float rangeNmi)
        {
            return rangeNmi > 2.2f ? 3.2f : 1.4f;
        }

        public static float ComputeSeekerBurnThroughMeters(
            double baseMaxRangeMeters,
            double jammedBaselineMeters,
            in MissileEwProfile seekerProfile,
            float effectiveAntiJammerBonus)
        {
            if (baseMaxRangeMeters <= 0.0)
                return 0f;

            if (jammedBaselineMeters >= baseMaxRangeMeters)
                return (float)baseMaxRangeMeters;

            if (effectiveAntiJammerBonus > 0.999f)
                return (float)baseMaxRangeMeters;

            double baseJammed = jammedBaselineMeters < 1.0 ? 1.0 : jammedBaselineMeters;
            double ajb = Clamp01(effectiveAntiJammerBonus);
            double tierScale = seekerProfile.BurnThroughFactor > 0.1f ? seekerProfile.BurnThroughFactor : 1.0;

            // Combine seeker architecture burn-through factor with anti-jammer processing gain.
            // Relative to EarlyMonopulse baseline (BurnThroughFactor=1.0, AJB=0.20):
            //   ConicalScan     (0.75, 0.00) -> ~0.68x burn-through range
            //   EarlyMonopulse  (1.00, 0.20) -> ~1.00x burn-through range
            //   ModernMonopulse (1.35, 0.45) -> ~1.52x burn-through range
            //   AESA_Imaging    (1.75, 0.72) -> ~2.21x burn-through range
            double ajbGain = 1.0 + (ajb - 0.20) * 0.50;
            if (ajbGain < 0.65) ajbGain = 0.65;

            double adjusted = baseJammed * tierScale * ajbGain;
            if (adjusted > baseMaxRangeMeters)
                adjusted = baseMaxRangeMeters;
            if (adjusted < 0.0)
                adjusted = 0.0;

            return (float)adjusted;
        }

        public static float ComputeDeceptionPullRatePerSecond(
            float jammerChance,
            EcmArchitecture jammerArch,
            in MissileEwProfile seekerProfile,
            float effectiveAntiJammerBonus,
            float rangeNmi,
            float maxEnvelopeNmi)
        {
            if (jammerChance <= 0f || effectiveAntiJammerBonus > 0.999f || maxEnvelopeNmi <= 0.1f)
                return 0f;

            if (rangeNmi <= 0.05f || rangeNmi > maxEnvelopeNmi)
                return 0f;

            // Soft-saturate raw Workshop JamChance outliers above 0.50 so high-power pods scale realistically.
            float clampedChance = Clamp(jammerChance, 0.05f, 0.95f);
            float effectiveChance = clampedChance <= 0.50f
                ? clampedChance
                : 0.50f + (clampedChance - 0.50f) * 0.65f;
            float jamAuthority = effectiveChance * ComputeJammerDeceptionFactor(jammerArch);

            // Coherent DRFM (MultiBeamAESA) partially counters modern monopulse/AESA ECCM discrimination.
            float drfmCounter = jammerArch == EcmArchitecture.MultiBeamAESA ? 0.80f : 1.0f;
            float ajb = Clamp01(effectiveAntiJammerBonus);
            float eccmResistance = Clamp01((0.55f * seekerProfile.BaseDeceptionResistance + 0.45f * ajb) * drfmCounter);

            // Range coupling inside tightened terminal envelope (4.8 nmi surface / 4.0 nmi air):
            // peaks across mid-terminal, tapers toward outer edge, and drops inside close-in burn-through.
            float rangeFactor;
            float burnFloorNmi = jammerArch == EcmArchitecture.MultiBeamAESA
                ? MinBurnThroughFloorNmi * 0.70f
                : MinBurnThroughFloorNmi;

            if (rangeNmi < burnFloorNmi)
            {
                rangeFactor = 0.15f * (rangeNmi / burnFloorNmi);
            }
            else if (rangeNmi < 0.95f)
            {
                float t = (rangeNmi - burnFloorNmi) / (0.95f - burnFloorNmi);
                rangeFactor = 0.35f + 0.65f * t;
            }
            else if (rangeNmi <= maxEnvelopeNmi * 0.70f)
            {
                rangeFactor = 1.0f;
            }
            else
            {
                float span = maxEnvelopeNmi * 0.30f;
                float t = span > 0.01f ? (maxEnvelopeNmi - rangeNmi) / span : 0f;
                rangeFactor = 0.25f + 0.75f * Clamp01(t);
            }

            // Real flight-time calibrated gate-walk rate (25s subsonic, 9s supersonic, 3.5s hypersonic).
            float advantage = jamAuthority / (0.24f + 1.75f * eccmResistance);
            float rate = 0.095f * advantage * rangeFactor;
            return rate < 0f ? 0f : rate;
        }

        public static float ComputeSoftKillHazardPerSecond(
            float jammerChance,
            EcmArchitecture jammerArch,
            in MissileEwProfile seekerProfile,
            float effectiveAntiJammerBonus,
            float rangeNmi,
            float maxEnvelopeNmi)
        {
            float pullRate = ComputeDeceptionPullRatePerSecond(
                jammerChance, jammerArch, in seekerProfile, effectiveAntiJammerBonus, rangeNmi, maxEnvelopeNmi);
            if (pullRate <= 0f)
                return 0f;

            // Real flight-time cumulative solo soft-kill targets (4.8 nmi surface envelope):
            //   AN/SLQ-32 (0.45, Deceptive):
            //     Styx (25s): ~74% | Exocet (25s): ~41% | Harpoon/YJ-83 (25s): ~20%
            //     SS-N-22/YJ-12 (9s): ~8-11% | LRASM (25s): ~11% | YJ-21 (3.5s): ~2%
            //   SLQ-32(V)7 (0.85, MultiBeamAESA DRFM):
            //     Harpoon/YJ-83 (25s): ~46% | YJ-12/SS-N-22 (9s): ~20-25%
            //     LRASM (25s): ~29% | YJ-21 (3.5s): ~5-8%
            float penCoeff = jammerArch == EcmArchitecture.MultiBeamAESA ? 0.58f : 0.72f;
            float eccmPen = 1.0f - penCoeff * Clamp01(seekerProfile.BaseDeceptionResistance);
            if (eccmPen < 0.18f) eccmPen = 0.18f;

            return pullRate * 0.415f * eccmPen;
        }

        public static float ComputeSoftKillCumulativeProbability(
            float jammerChance,
            EcmArchitecture jammerArch,
            in MissileEwProfile seekerProfile,
            float effectiveAntiJammerBonus,
            float exposureSeconds,
            float representativeRangeNmi = 2.4f,
            float maxEnvelopeNmi = SurfaceDeceptionMaxRangeNmi)
        {
            if (exposureSeconds <= 0f)
                return 0f;

            float hazard = ComputeSoftKillHazardPerSecond(
                jammerChance, jammerArch, in seekerProfile, effectiveAntiJammerBonus, representativeRangeNmi, maxEnvelopeNmi);
            if (hazard <= 0f)
                return 0f;

            double p = 1.0 - Math.Exp(-(double)hazard * (double)exposureSeconds);
            return Clamp((float)p, 0f, 0.95f);
        }

        public static float ComputeWideMissOffsetMeters(
            in MissileEwProfile seekerProfile,
            EcmArchitecture jammerArch,
            bool isTargetAirborne,
            float fuzeProximityMeters)
        {
            float archScale = jammerArch == EcmArchitecture.MultiBeamAESA ? 1.15f
                            : jammerArch == EcmArchitecture.Deceptive ? 1.05f
                            : 0.90f;

            float tierScale = seekerProfile.Tier switch
            {
                SeekerEccmTier.ConicalScan => 1.25f,
                SeekerEccmTier.EarlyMonopulse => 1.08f,
                SeekerEccmTier.ModernMonopulse => 0.92f,
                SeekerEccmTier.AESA_Imaging => 0.82f,
                _ => 1.0f
            };

            if (isTargetAirborne)
            {
                float minSafe = Math.Max(fuzeProximityMeters * 2.5f + 65f, 115f);
                float miss = minSafe * tierScale * archScale;
                return Clamp(miss, minSafe, 320f);
            }

            // Surface vessel: 215m - 440m horizontal lateral miss past hull (zero ocean plunge).
            float surfaceMiss = 290f * tierScale * archScale;
            return Clamp(surfaceMiss, 215f, 440f);
        }

        public static float ComputeWideMissOffsetMeters(
            in MissileEwProfile seekerProfile,
            EcmArchitecture jammerArch,
            bool isTargetAirborne,
            float fuzeProximityMeters,
            int missileUid)
        {
            float baseMiss = ComputeWideMissOffsetMeters(in seekerProfile, jammerArch, isTargetAirborne, fuzeProximityMeters);
            float spread01;
            unchecked
            {
                uint h = (uint)missileUid * 2246822519u ^ 0x9E3779B9u;
                h ^= h >> 15;
                h *= 0x2C1B3C6Du;
                h ^= h >> 12;
                spread01 = (h & 0xFFFFu) / 65535f;
            }

            float scaled = baseMiss * (0.85f + 0.50f * spread01);
            if (isTargetAirborne)
            {
                float minSafe = Math.Max(fuzeProximityMeters * 2.5f + 65f, 115f);
                return Clamp(scaled, minSafe, 320f);
            }
            return Clamp(scaled, 215f, 440f);
        }

        public static float ComputeLockBreakDurationSeconds(in MissileEwProfile seekerProfile, EcmArchitecture jammerArch)
        {
            float baseDur = seekerProfile.Tier switch
            {
                SeekerEccmTier.ConicalScan => 2.4f,
                SeekerEccmTier.EarlyMonopulse => 1.8f,
                SeekerEccmTier.ModernMonopulse => 1.25f,
                SeekerEccmTier.AESA_Imaging => 0.80f,
                _ => 1.4f
            };

            float archMult = jammerArch == EcmArchitecture.MultiBeamAESA ? 1.20f
                           : jammerArch == EcmArchitecture.Deceptive ? 1.05f
                           : 0.85f;

            return Clamp(baseDur * archMult, 0.5f, 3.2f);
        }

        public static bool IsLockBreakCoastAllowed(float rangeNmi)
        {
            return rangeNmi > 1.5f;
        }

        /// <summary>
        /// Advances terminal EW stage decay whenever the target jammer is off, out of envelope,
        /// in EMCON, or destroyed (e.g., burning floating wreck). Ensures LockBreakCoast always
        /// expires cleanly and GateWalking tapers back to zero offset while preserving any
        /// already-triggered SoftKilledWideMiss.
        /// </summary>
        public static void StepInactiveJammerTerminalDecay(
            ref TerminalSoftKillStage stage,
            ref float deceptionPullLevel,
            ref float currentMissOffsetUnity,
            ref bool hasCoastFrozenGeoPos,
            double nowSeconds,
            double lockBreakUntilSeconds,
            float rangeNmi,
            float dtSeconds)
        {
            if (dtSeconds <= 0f || stage == TerminalSoftKillStage.SoftKilledWideMiss)
                return;

            deceptionPullLevel -= 0.40f * dtSeconds;
            if (deceptionPullLevel < 0f)
                deceptionPullLevel = 0f;

            if (stage == TerminalSoftKillStage.LockBreakCoast)
            {
                if (nowSeconds >= lockBreakUntilSeconds || rangeNmi <= 1.25f)
                {
                    hasCoastFrozenGeoPos = false;
                    stage = deceptionPullLevel > 0.10f
                        ? TerminalSoftKillStage.GateWalking
                        : TerminalSoftKillStage.None;
                    if (stage == TerminalSoftKillStage.None)
                        currentMissOffsetUnity = 0f;
                }
            }
            else if (stage == TerminalSoftKillStage.GateWalking)
            {
                currentMissOffsetUnity -= 0.50f * dtSeconds;
                if (currentMissOffsetUnity < 0f)
                    currentMissOffsetUnity = 0f;

                if (deceptionPullLevel <= 0.05f)
                {
                    stage = TerminalSoftKillStage.None;
                    currentMissOffsetUnity = 0f;
                }
            }
            else
            {
                currentMissOffsetUnity = 0f;
            }
        }

        public static float ComputeGateWalkOffsetUnity(float deceptionPull, float rangeNmi, bool isAirborne)
        {
            if (deceptionPull <= 0f || rangeNmi <= 0.85f)
                return 0f;

            float pull = Clamp01(deceptionPull);
            float burnFade = Clamp01((rangeNmi - 0.85f) / 0.85f);
            float maxCap = isAirborne ? 0.12f : 0.08f;
            return pull * maxCap * burnFade;
        }

        public static float ComputeChaffSynergySpoofChance(
            float baseSpoofChance,
            float antiChaffBonus,
            float deceptionPullLevel,
            float noiseDegradationLevel,
            in MissileEwProfile seekerProfile,
            bool isPoweredDecoy)
        {
            if (antiChaffBonus > 0.999f)
                return 0f;

            float baseSpoof = Clamp(baseSpoofChance, 0.01f, 0.95f);
            float pull = Clamp01(deceptionPullLevel);
            float noise = Clamp01(noiseDegradationLevel);
            float susc = Clamp(seekerProfile.ChaffSusceptibility, 0.25f, 1.50f);

            // When active deceptive jamming walks the seeker range/angle gate off-target,
            // the seeker's anti-chaff rejection degrades and seduction transfers onto nearby chaff/Nulka.
            float antiChaffDegrade = 1.0f - 0.55f * pull - 0.20f * noise;
            if (antiChaffDegrade < 0.25f) antiChaffDegrade = 0.25f;

            float effectiveAntiChaff = Clamp01(antiChaffBonus) * antiChaffDegrade;
            float baseNet = baseSpoof - effectiveAntiChaff;

            float poweredMult = isPoweredDecoy ? 1.25f : 1.0f;
            float synergyBonus = (0.32f * pull + 0.12f * noise) * susc * poweredMult;

            // Even unjammed, ChaffSusceptibility gently differentiates ConicalScan vs AESA_Imaging.
            float unjammedTierBias = (susc - 1.0f) * 0.06f;

            float result = baseNet + synergyBonus + unjammedTierBias;
            return Clamp(result, 0.01f, 0.92f);
        }

        public static void ComputeEgChaffSynergyScales(
            float deceptionPullLevel,
            float noiseDegradationLevel,
            in MissileEwProfile seekerProfile,
            bool isPoweredDecoy,
            out float rcsMultiplier,
            out float spreadScale,
            out float antiCmRetention)
        {
            float pull = Clamp01(deceptionPullLevel);
            float noise = Clamp01(noiseDegradationLevel);
            if (pull <= 0.001f && noise <= 0.001f)
            {
                rcsMultiplier = 1.0f;
                spreadScale = 1.0f;
                antiCmRetention = 1.0f;
                return;
            }

            float susc = Clamp(seekerProfile.ChaffSusceptibility, 0.25f, 1.50f);
            float poweredMult = isPoweredDecoy ? 1.35f : 1.0f;

            // Boosts EG physical 3D chaff cloud RCS return & tightens effective range-cell spread while
            // active deceptive jamming walks the seeker gate, without touching unjammed baseline chaff.
            rcsMultiplier = Clamp(1.0f + (3.8f * pull + 1.4f * noise) * susc * poweredMult, 1.0f, 7.5f);
            spreadScale = Clamp(1.0f - 0.28f * pull - 0.10f * noise, 0.62f, 1.0f);
            antiCmRetention = Clamp(1.0f - 0.55f * pull - 0.20f * noise, 0.25f, 1.0f);
        }

        public static float ComputeHojAngularErrorDeg(
            in MissileEwProfile seekerProfile,
            float distanceNmi,
            bool isAirborneTarget)
        {
            // Passive Home-on-Jam provides bearing-only AOA without range or Doppler velocity.
            // Kept noticeably sloppy across all eras so players never need to micro-toggle jammers off.
            float baseDeg = 3.2f * Clamp(seekerProfile.HojJitterMultiplier, 0.75f, 2.50f);
            float airPenalty = isAirborneTarget ? 1.25f : 0.0f;
            float rangeFactor = distanceNmi > 1.5f
                ? 1.0f + Clamp((distanceNmi - 1.5f) * 0.04f, 0f, 0.35f)
                : 0.90f;

            return Clamp((baseDeg + airPenalty) * rangeFactor, 2.5f, 11.5f);
        }

        public static float ComputeHojAirborneHitRetention(in MissileEwProfile seekerProfile)
        {
            // Probability of retaining an airborne intercept hit while still in passive HOJ (no radar burn-through).
            return seekerProfile.Tier switch
            {
                SeekerEccmTier.ConicalScan => 0.18f,
                SeekerEccmTier.EarlyMonopulse => 0.25f,
                SeekerEccmTier.ModernMonopulse => 0.35f,
                SeekerEccmTier.AESA_Imaging => 0.45f,
                _ => 0.30f
            };
        }

        public static bool ShouldAutoShutoffDefensiveEcm(
            double nowSeconds,
            double lastThreatTimeSeconds,
            float shutoffDelaySeconds,
            bool isManuallyOverridden,
            bool hasOffensiveTask)
        {
            if (isManuallyOverridden || hasOffensiveTask)
                return false;

            float delay = shutoffDelaySeconds < 0.5f ? 0.5f : shutoffDelaySeconds;
            return (nowSeconds - lastThreatTimeSeconds) >= delay;
        }

        public static bool ShouldDisableEcmInEmcon(bool isOffensiveOrUniversal)
        {
            return !isOffensiveOrUniversal;
        }

        public static bool IsOffensiveEcmSilentStandby(
            bool strictEmconEnabled,
            bool isOffensiveOrUniversal,
            bool isActivelyOffensivelyJamming,
            bool hostInEmcon,
            bool markedStandby)
        {
            if (!strictEmconEnabled || !isOffensiveOrUniversal || isActivelyOffensivelyJamming)
                return false;

            return markedStandby || hostInEmcon;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
