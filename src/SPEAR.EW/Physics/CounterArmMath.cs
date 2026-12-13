#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public enum CounterArmTriageDecision
    {
        Standby = 0,
        GoDark = 1,
        HoldActiveSamCompletion = 2,
        HoldActiveArmIntercept = 3,
        HoldActiveSelfDefense = 4,
        HoldProtectedByUmbrella = 5
    }

    public enum ObservedMissileThreatKind
    {
        None = 0,
        ProbableArm = 1,
        NonArmStrike = 2
    }

    public enum BlinkTransmitterThreatAction
    {
        Continue = 0,
        EarlyHandoff = 1,
        EmergencyAbortToDark = 2
    }

    /// <summary>
    /// Pure, zero-GC math and doctrine helpers for Epic #2 Part A:
    /// Crew-delayed Counter-ARM radar shutoff, 2-site radar blinking, and SAM self-defense triage
    /// for Land SAM sites and Ground Radars, plus 3-generation ARM seeker physics.
    /// </summary>
    public static class CounterArmMath
    {
        public const float UnityPerNmi = 27.559496f;

        // [Gameplay Estimate] Gen 3 terminal active MMW seeker envelope (4-6 nmi typical).
        public const float MmwTerminalRangeNm = 5.0f;
        public const float MmwBasketRadiusNm = 2.5f;
        public const float MmwFovHalfDeg = 30.0f;

        // [Gameplay Estimate] 2-site radar blinking partner separation & seduction bounds.
        public const float BlinkingPartnerMinNm = 0.25f;
        public const float BlinkingPartnerMaxNm = 8.0f;
        public const float IndependentTargetBearingToleranceDeg = 3.0f;
        public const float BlinkTransmitterEmergencyAbortNm = 12.0f;
        public const float Gen1BlinkSeduceMaxOffBoresightDeg = 45.0f;
        public const float Gen1MissOffsetNm = 1.6f;
        public const float Gen1MissRampSec = 1.5f;
        public const float Gen2RelockMaxOffBoresightDeg = 12.0f;
        public const float Gen2RelockMaxOffsetFromLastPosNm = 3.0f;

        // [Gameplay Estimate] Land SAM self-defense & active-engagement triage thresholds.
        public const float LandSamImminentOverrideRangeNm = 8.0f;
        public const float AntiMissileSamMinVelocityKt = 1350.0f;
        public const float CloseAttackerDefenseRangeNm = 14.0f;
        public const float CloseAttackerArmAbortRangeNm = 6.0f;
        public const float ArmInterceptMinRangeNm = 1.5f;
        public const float ArmInterceptMaxRangeCapNm = 25.0f;
        public const float UmbrellaHardwiredRangeNm = 5.0f;
        public const float UmbrellaLeakerAbortGuidedNm = 8.0f;
        public const float UmbrellaLeakerAbortUnguidedNm = 10.0f;

        // [Gameplay Estimate] Strict observable-kinematics "Probable ARM" thresholds (zero peeking before positive ID).
        public const float ProbableArmMinSpeedKnots = 750.0f;
        public const float ProbableArmMaxBearingErrorDeg = 18.0f;
        public const float ProbableArmMinCruiseAltFeet = 1000.0f;
        public const float ProbableArmTerminalDiveRangeNm = 8.0f;
        public const float ProbableArmMaxRangeNm = 45.0f;
        public const float NonArmStrikeMaxRangeNm = 30.0f;
        public const float NonArmStrikeMaxBearingErrorDeg = 22.0f;
        public const float UnityToFeet = 220.47266f;

        /// <summary>
        /// Deterministic hash in [0, 1] from unitSeed for intra-band crew variance.
        /// </summary>
        private static float UnitVariance01(int unitSeed)
        {
            unchecked
            {
                uint h = (uint)unitSeed;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return (h & 0xFFFFu) / 65535.0f;
            }
        }

        /// <summary>
        /// [Gameplay Estimate] Human CIC reaction delay in [4.0, 10.0] s scaled by CrewSkill tier (0..4).
        /// </summary>
        public static float ComputeReactionDelaySec(int crewSkillTier, int unitSeed)
        {
            float minSec;
            float maxSec;
            switch (crewSkillTier)
            {
                case 0: // Green
                    minSec = 8.0f;
                    maxSec = 10.0f;
                    break;
                case 1: // Trained
                    minSec = 6.5f;
                    maxSec = 8.5f;
                    break;
                case 2: // Seasoned
                    minSec = 5.5f;
                    maxSec = 7.2f;
                    break;
                case 3: // Veterans
                    minSec = 4.5f;
                    maxSec = 6.0f;
                    break;
                default: // Ultra (4+)
                    minSec = 4.0f;
                    maxSec = 5.0f;
                    break;
            }

            float v = UnitVariance01(unitSeed);
            return minSec + (maxSec - minSec) * v;
        }

        /// <summary>
        /// [Gameplay Estimate] Dark window duration in [20.0, 45.0] s before re-evaluating emission.
        /// </summary>
        public static float ComputeDarkWindowSec(int crewSkillTier, int unitSeed)
        {
            float minSec;
            float maxSec;
            if (crewSkillTier >= 3)
            {
                minSec = 22.0f;
                maxSec = 34.0f;
            }
            else if (crewSkillTier <= 0)
            {
                minSec = 30.0f;
                maxSec = 45.0f;
            }
            else
            {
                minSec = 25.0f;
                maxSec = 40.0f;
            }

            float v = UnitVariance01(unitSeed ^ 0x51A7);
            float raw = minSec + (maxSec - minSec) * v;
            if (raw < 20.0f) return 20.0f;
            if (raw > 45.0f) return 45.0f;
            return raw;
        }

        /// <summary>
        /// [Gameplay Estimate] Human-paced 2-site blink transmit cadence in [14.0, 18.0] s.
        /// </summary>
        public static float ComputeBlinkTransmitSec(int unitSeed)
        {
            float v = UnitVariance01(unitSeed ^ 0x2B9D);
            return 14.0f + 4.0f * v;
        }

        public static bool IsBlinkPairSaturatedByDualArms(bool siteAHasArm, int siteANearestArmUid,
            bool siteBHasArm, int siteBNearestArmUid)
        {
            return siteAHasArm && siteBHasArm && siteANearestArmUid != 0 && siteBNearestArmUid != 0 &&
                   siteANearestArmUid != siteBNearestArmUid;
        }

        public static bool IsArmIndependentlyTargetingSite(float angleToSiteDeg, float angleToPartnerDeg)
        {
            return angleToSiteDeg <= angleToPartnerDeg + IndependentTargetBearingToleranceDeg;
        }

        public static bool IsBlinkPairSaturatedByDualArms(
            bool siteAHasArm, int siteANearestArmUid, float armAAngleToADeg, float armAAngleToBDeg,
            bool siteBHasArm, int siteBNearestArmUid, float armBAngleToBDeg, float armBAngleToADeg)
        {
            return IsBlinkPairSaturatedByDualArms(siteAHasArm, siteANearestArmUid, siteBHasArm, siteBNearestArmUid) &&
                   IsArmIndependentlyTargetingSite(armAAngleToADeg, armAAngleToBDeg) &&
                   IsArmIndependentlyTargetingSite(armBAngleToBDeg, armBAngleToADeg);
        }

        public static BlinkTransmitterThreatAction EvaluateBlinkTransmitterThreat(
            bool txHasArm, float txNearestArmDistNm, int txNearestArmUid, int darkLastArmUid, bool darkIsWarmingUp)
        {
            if (!txHasArm)
                return BlinkTransmitterThreatAction.Continue;
            if (txNearestArmDistNm <= BlinkTransmitterEmergencyAbortNm)
                return BlinkTransmitterThreatAction.EmergencyAbortToDark;

            bool isNewDistinctArm = txNearestArmUid != 0 && txNearestArmUid != darkLastArmUid;
            if (isNewDistinctArm && !darkIsWarmingUp)
                return BlinkTransmitterThreatAction.EarlyHandoff;

            return BlinkTransmitterThreatAction.Continue;
        }

        // [Gameplay estimates] Coordination, power-up and interference delays in mission seconds.
        public static float ComputeDualArmSaturationDelaySec(int crewSkillTier, int unitSeed)
        {
            float v = UnitVariance01(unitSeed);
            return crewSkillTier switch
            {
                0 => 2.5f + 0.5f * v,
                1 => 2.1f + 0.5f * v,
                2 => 1.8f + 0.5f * v,
                3 => 1.6f + 0.4f * v,
                _ => 1.5f + 0.3f * v
            };
        }

        public static float ComputeRadarWarmupDelaySec(RadarEccmTier tier, float jamResistance,
            int crewSkillTier, int unitSeed)
        {
            float v = UnitVariance01(unitSeed ^ 0x6D3B);
            float seconds = tier switch
            {
                RadarEccmTier.LegacyMechanical when jamResistance <= 0.15f => 6f + 3f * v,
                RadarEccmTier.PESA => 1.5f + 1.5f * v,
                RadarEccmTier.AESA or RadarEccmTier.LPI => 0.8f + 0.7f * v,
                _ => 3.5f + 2f * v
            };
            float crewFactor = crewSkillTier switch
            {
                0 => 1.15f,
                1 => 1.05f,
                2 => 1f,
                3 => 0.90f,
                _ => 0.85f
            };
            return Math.Max(0.6f, seconds * crewFactor);
        }

        public static float ComputeJammedReactionPenaltySec(float worstCorridorLossPct)
        {
            if (worstCorridorLossPct <= 20f) return 0f;
            return Math.Min(5f, (worstCorridorLossPct - 20f) / 13f);
        }

        public static float ComputeDatalinkJammedBlinkPenaltySec(bool peerLinkJammed, int unitSeed)
        {
            return peerLinkJammed ? 3f + 3f * UnitVariance01(unitSeed ^ 0x41C9) : 0f;
        }

        public static bool EvaluateUmbrellaCoverage(bool hasInboundArm, float nearestArmDistNm,
            bool hasLandProtectorInEnvelope, bool protectorActivelyGuidingAgainstArm, bool linkHealthy)
        {
            float floor = protectorActivelyGuidingAgainstArm ? UmbrellaLeakerAbortGuidedNm : UmbrellaLeakerAbortUnguidedNm;
            return hasInboundArm && hasLandProtectorInEnvelope && linkHealthy && nearestArmDistNm > floor;
        }

        /// <summary>
        /// Strict real-world observability classifier for tracked inbound missiles:
        /// - Positively identified contacts use their known type.
        /// - Unidentified contacts NEVER peek at hidden weapon definitions or intended targets;
        ///   instead, "Probable ARM" is inferred strictly from active-seeker silence, supersonic speed,
        ///   tight direct bearing onto an emitting radar, and non-sea-skimming altitude profile.
        /// </summary>
        public static ObservedMissileThreatKind ClassifyObservedMissileThreat(
            bool isPositivelyIdentified,
            bool identifiedIsArm,
            bool siteCurrentlyEmittingOrDarkFromArm,
            float distNm,
            float headingAlignmentDeg,
            float speedKnots,
            float altitudeFeet,
            bool activeRadarSeekerEmitting)
        {
            if (distNm < 0f || distNm > ProbableArmMaxRangeNm || headingAlignmentDeg > 25.0f)
                return ObservedMissileThreatKind.None;

            if (isPositivelyIdentified)
            {
                if (identifiedIsArm)
                    return ObservedMissileThreatKind.ProbableArm;

                return (distNm <= NonArmStrikeMaxRangeNm && headingAlignmentDeg <= NonArmStrikeMaxBearingErrorDeg)
                    ? ObservedMissileThreatKind.NonArmStrike
                    : ObservedMissileThreatKind.None;
            }

            // Active RF seeker emission heard on passive ESM/RWR disqualifies a pure passive ARM.
            if (activeRadarSeekerEmitting)
            {
                return (distNm <= NonArmStrikeMaxRangeNm && headingAlignmentDeg <= NonArmStrikeMaxBearingErrorDeg)
                    ? ObservedMissileThreatKind.NonArmStrike
                    : ObservedMissileThreatKind.None;
            }

            if (siteCurrentlyEmittingOrDarkFromArm &&
                speedKnots >= ProbableArmMinSpeedKnots &&
                headingAlignmentDeg <= ProbableArmMaxBearingErrorDeg &&
                (altitudeFeet >= ProbableArmMinCruiseAltFeet || distNm <= ProbableArmTerminalDiveRangeNm))
            {
                return ObservedMissileThreatKind.ProbableArm;
            }

            if (distNm <= NonArmStrikeMaxRangeNm && headingAlignmentDeg <= NonArmStrikeMaxBearingErrorDeg)
                return ObservedMissileThreatKind.NonArmStrike;

            return ObservedMissileThreatKind.None;
        }

        /// <summary>
        /// Land SAM / Ground Radar triage:
        /// - Pure ground radars, Winchester SAMs, and Weapons-Hold sites go dark / blink.
        /// - Armed SAMs hold radars ON to intercept inbound ARMs (if anti-missile capable),
        ///   defend against non-ARM strike weapons or close strikers, or finish an active SAM shot.
        /// </summary>
        public static CounterArmTriageDecision EvaluateLandSiteTriage(
            bool hasInboundArm,
            float nearestArmDistNm,
            bool hasAawAmmo,
            bool weaponsFreeOrTight,
            bool canInterceptArm,
            float samMaxRangeNm,
            bool hasInboundNonArmStrike,
            bool hasCloseAttackingAircraft,
            bool hasImminentOutgoingSam,
            bool isGuidingAgainstArm)
        {
            if (!hasInboundArm)
                return CounterArmTriageDecision.Standby;

            if (isGuidingAgainstArm)
                return CounterArmTriageDecision.HoldActiveArmIntercept;

            if (hasAawAmmo && weaponsFreeOrTight)
            {
                if (hasInboundNonArmStrike)
                    return CounterArmTriageDecision.HoldActiveSelfDefense;

                float effectiveInterceptCap = samMaxRangeNm < ArmInterceptMaxRangeCapNm
                    ? samMaxRangeNm
                    : ArmInterceptMaxRangeCapNm;
                if (canInterceptArm &&
                    nearestArmDistNm >= ArmInterceptMinRangeNm &&
                    nearestArmDistNm <= effectiveInterceptCap)
                {
                    return CounterArmTriageDecision.HoldActiveArmIntercept;
                }

                if (hasCloseAttackingAircraft && nearestArmDistNm > CloseAttackerArmAbortRangeNm)
                    return CounterArmTriageDecision.HoldActiveSelfDefense;
            }

            if (hasImminentOutgoingSam && nearestArmDistNm > LandSamImminentOverrideRangeNm)
                return CounterArmTriageDecision.HoldActiveSamCompletion;

            return CounterArmTriageDecision.GoDark;
        }

        public static CounterArmTriageDecision EvaluateLandSiteTriage(
            bool hasInboundArm, float nearestArmDistNm, bool hasAawAmmo, bool weaponsFreeOrTight,
            bool canInterceptArm, float samMaxRangeNm, bool hasInboundNonArmStrike,
            bool hasCloseAttackingAircraft, bool hasImminentOutgoingSam, bool isGuidingAgainstArm,
            bool coveredByLandUmbrella)
        {
            var decision = EvaluateLandSiteTriage(hasInboundArm, nearestArmDistNm, hasAawAmmo,
                weaponsFreeOrTight, canInterceptArm, samMaxRangeNm, hasInboundNonArmStrike,
                hasCloseAttackingAircraft, hasImminentOutgoingSam, isGuidingAgainstArm);
            return coveredByLandUmbrella && decision == CounterArmTriageDecision.GoDark
                ? CounterArmTriageDecision.HoldProtectedByUmbrella : decision;
        }

        /// <summary>
        /// Determines whether an alternate emitting radar can seduce a dark ARM via 2-site blinking.
        /// </summary>
        public static bool CanBlinkSeduce(ArmGeneration gen, float offBoresightDeg, float distFromLastKnownNm)
        {
            switch (gen)
            {
                case ArmGeneration.Gen1NoMemory:
                    return offBoresightDeg <= Gen1BlinkSeduceMaxOffBoresightDeg &&
                           distFromLastKnownNm <= BlinkingPartnerMaxNm;
                case ArmGeneration.Gen2InsMemory:
                    return offBoresightDeg <= Gen2RelockMaxOffBoresightDeg &&
                           distFromLastKnownNm <= Gen2RelockMaxOffsetFromLastPosNm;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Gen 3 dual-mode ARMs activate terminal MMW active radar within 5 nmi of last known target basket.
        /// </summary>
        public static bool ShouldActivateGen3Mmw(ArmGeneration gen, float distToLastKnownNm, bool isSpoofed)
        {
            return gen == ArmGeneration.Gen3DualModeMmw &&
                   !isSpoofed &&
                   distToLastKnownNm >= 0f &&
                   distToLastKnownNm <= MmwTerminalRangeNm;
        }

        /// <summary>
        /// [Gameplay Estimate] Gen 1 no-memory lateral miss displacement once target goes dark,
        /// with extra oscillation penalty when seduced back and forth by 2-site blinking.
        /// </summary>
        public static float ComputeGen1MissOffsetNm(float secondsWithoutLock, int blinkSwitchCount)
        {
            if (secondsWithoutLock <= 0f)
                return 0f;

            float ramp = secondsWithoutLock >= Gen1MissRampSec
                ? 1.0f
                : (secondsWithoutLock / Gen1MissRampSec);

            float extraBlink = blinkSwitchCount >= 2 ? 0.35f * (blinkSwitchCount - 1) : 0f;
            float offset = Gen1MissOffsetNm * ramp + extraBlink;
            return offset > 2.4f ? 2.4f : offset;
        }

        public static float NormalizeDeg360(float deg)
        {
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        public static float DeltaDeg180(float a, float b)
        {
            float d = Math.Abs(NormalizeDeg360(a) - NormalizeDeg360(b));
            return d > 180f ? 360f - d : d;
        }
    }
}
