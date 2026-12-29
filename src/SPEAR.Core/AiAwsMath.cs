using System;

namespace SPEAR.Core
{
    public enum AwsDoctrineMode
    {
        AutoSpecial = 0,
        AutoSemiAuto = 1,
        AutoSm = 2,
        Manual = 3
    }

    public enum SalvoFiringPolicy
    {
        Sls = 0,
        Ssl = 1,
        Sss = 2
    }

    public enum FezMezMode
    {
        JointFree = 0,
        MezFezSplit = 1,
        HoldOutsideMez = 2
    }

    public enum AirThreatClass
    {
        FastOrSeaSkimmer = 0,
        SubsonicAshm = 1,
        HostileAircraft = 2
    }

    public readonly struct AawcElectionInput
    {
        public readonly int UniqueId;
        public readonly bool IsAlive;
        public readonly bool IsVessel;
        public readonly bool IsC2Isolated;
        public readonly int DatalinkTier;
        /// <summary>0 = None/Tier0/Tier3, 1 = Tier2, 2 = Tier1 (highest).</summary>
        public readonly int CecRank;
        public readonly int AawCapability;
        public readonly int OperableDirectorChannels;
        public readonly int HullRoleScore;

        public AawcElectionInput(
            int uniqueId,
            bool isAlive,
            bool isVessel,
            bool isC2Isolated,
            int datalinkTier,
            int cecRank,
            int aawCapability,
            int operableDirectorChannels,
            int hullRoleScore)
        {
            UniqueId = uniqueId;
            IsAlive = isAlive;
            IsVessel = isVessel;
            IsC2Isolated = isC2Isolated;
            DatalinkTier = datalinkTier;
            CecRank = cecRank;
            AawCapability = aawCapability;
            OperableDirectorChannels = operableDirectorChannels;
            HullRoleScore = hullRoleScore;
        }
    }

    public readonly struct AawcConsortInput
    {
        public readonly int UniqueId;
        public readonly bool CanEngageTarget;
        public readonly bool HasFreeDirectorChannel;
        public readonly float RangeMarginFraction;
        public readonly float InterceptTimeSec;
        public readonly int CurrentAssignedCount;
        public readonly int SimultaneousCapacity;

        public AawcConsortInput(
            int uniqueId,
            bool canEngageTarget,
            bool hasFreeDirectorChannel,
            float rangeMarginFraction,
            float interceptTimeSec,
            int currentAssignedCount,
            int simultaneousCapacity)
        {
            UniqueId = uniqueId;
            CanEngageTarget = canEngageTarget;
            HasFreeDirectorChannel = hasFreeDirectorChannel;
            RangeMarginFraction = rangeMarginFraction;
            InterceptTimeSec = interceptTimeSec;
            CurrentAssignedCount = currentAssignedCount;
            SimultaneousCapacity = simultaneousCapacity;
        }
    }

    /// <summary>
    /// Pure game-independent math and doctrine rules for Air Defense / AWS mode gating,
    /// TAO semi-auto clearance, per-threat SLS/SSL/SSS wave cadence, FEZ/MEZ airspace
    /// deconfliction, friendly-fighter corridor safety, and Area-AAW Coordinator election
    /// and target allocation. Zero allocations on all hot paths.
    /// </summary>
    public static class AiAwsMath
    {
        public const int MezRadiusMinNm = 5;
        public const int MezRadiusMaxNm = 150;
        public const int MezRadiusDefaultNm = 30;

        public const float FastMissileSpeedKnots = 990f; // ~Mach 1.5 sea-level/low-alt
        public const float SeaSkimmerAltFeet = 150f;
        public const float NonClosingRangeMarginFrac = 0.85f;
        public const float SalvoResolutionBufferSec = 5.0f;

        public const float AutoSpecialAcquisitionMult = 0.5f;
        public const float AutoSpecialEngageDelayMult = 0.25f;
        public const float AutoSpecialEngageDelayFloorSec = 0.5f;

        public const float CorridorConeHalfAngleDeg = 5.0f;
        public const float CorridorRangeBufferNm = 1.5f;
        public const float CorridorCloseMergeNm = 1.0f;

        public const float AawcDatalinkHorizonNm = 40.0f;
        public const double AawcHandoverDurationSec = 6.0;
        public const double AawcRefreshIntervalSec = 0.75;
        public const float SelfDefensePdRangeNm = 10.0f;
        public const float SelfDefenseTtiSec = 20.0f;
        public const float CapSelfDefenseRangeNm = 10.0f;
        public const double SemiAutoAlertCooldownSec = 15.0;

        public const string CoordinatorAutoValue = "Auto (Best AAWC)";
        public const string CoordinatorOffValue = "Off";

        // -----------------------------------------------------------------
        // Doctrine parsing & formatting
        // -----------------------------------------------------------------
        public static int ClampMezRadiusNm(int radiusNm)
        {
            if (radiusNm < MezRadiusMinNm) return MezRadiusMinNm;
            if (radiusNm > MezRadiusMaxNm) return MezRadiusMaxNm;
            return radiusNm;
        }

        public static AwsDoctrineMode ParseAwsMode(string value)
        {
            if (string.IsNullOrEmpty(value))
                return AwsDoctrineMode.AutoSpecial;

            if (string.Equals(value, "Auto-Semi-Auto", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "AutoSemiAuto", StringComparison.OrdinalIgnoreCase))
                return AwsDoctrineMode.AutoSemiAuto;

            if (string.Equals(value, "Auto-SM", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, "AutoSm", StringComparison.OrdinalIgnoreCase))
                return AwsDoctrineMode.AutoSm;

            if (string.Equals(value, "Manual", StringComparison.OrdinalIgnoreCase))
                return AwsDoctrineMode.Manual;

            return AwsDoctrineMode.AutoSpecial;
        }

        public static string FormatAwsMode(AwsDoctrineMode mode)
        {
            switch (mode)
            {
                case AwsDoctrineMode.AutoSemiAuto: return "Auto-Semi-Auto";
                case AwsDoctrineMode.AutoSm: return "Auto-SM";
                case AwsDoctrineMode.Manual: return "Manual";
                default: return "Auto-Special";
            }
        }

        public static SalvoFiringPolicy ParseSalvoPolicy(string value, SalvoFiringPolicy fallback)
        {
            if (string.IsNullOrEmpty(value))
                return fallback;

            if (value.StartsWith("SLS", StringComparison.OrdinalIgnoreCase))
                return SalvoFiringPolicy.Sls;
            if (value.StartsWith("SSL", StringComparison.OrdinalIgnoreCase))
                return SalvoFiringPolicy.Ssl;
            if (value.StartsWith("SSS", StringComparison.OrdinalIgnoreCase))
                return SalvoFiringPolicy.Sss;

            return fallback;
        }

        public static string FormatSalvoPolicy(SalvoFiringPolicy policy)
        {
            switch (policy)
            {
                case SalvoFiringPolicy.Ssl: return "SSL";
                case SalvoFiringPolicy.Sss: return "SSS";
                default: return "SLS";
            }
        }

        public static FezMezMode ParseFezMezMode(string value)
        {
            if (string.IsNullOrEmpty(value))
                return FezMezMode.MezFezSplit;

            if (value.StartsWith("Joint", StringComparison.OrdinalIgnoreCase))
                return FezMezMode.JointFree;
            if (value.StartsWith("Hold", StringComparison.OrdinalIgnoreCase))
                return FezMezMode.HoldOutsideMez;

            return FezMezMode.MezFezSplit;
        }

        public static string FormatFezMezMode(FezMezMode mode)
        {
            switch (mode)
            {
                case FezMezMode.JointFree: return "Joint (Free)";
                case FezMezMode.HoldOutsideMez: return "Hold Outside MEZ";
                default: return "MEZ / FEZ Split";
            }
        }

        public static long MakeTargetClearanceKey(int shipId, int targetId)
        {
            return ((long)shipId << 32) | (uint)targetId;
        }

        // -----------------------------------------------------------------
        // AWS Doctrine Mode gating & Tier 4-5 Act-phase hesitation
        // -----------------------------------------------------------------
        public static bool ShouldAutoPrepSam(AwsDoctrineMode mode, bool isAawSam)
        {
            if (!isAawSam)
                return true;

            return mode != AwsDoctrineMode.Manual;
        }

        public static bool ShouldAutoLaunchSam(
            AwsDoctrineMode mode,
            bool isAawSam,
            bool isMissileTarget,
            bool hasTaoClearance,
            out bool holdForSemiAutoAuth)
        {
            holdForSemiAutoAuth = false;
            if (!isAawSam)
                return true;

            switch (mode)
            {
                case AwsDoctrineMode.AutoSpecial:
                    return true;
                case AwsDoctrineMode.AutoSm:
                    if (isMissileTarget || hasTaoClearance)
                        return true;
                    holdForSemiAutoAuth = true;
                    return false;
                case AwsDoctrineMode.AutoSemiAuto:
                    if (hasTaoClearance)
                        return true;
                    holdForSemiAutoAuth = true;
                    return false;
                case AwsDoctrineMode.Manual:
                default:
                    return false;
            }
        }

        public static bool ShouldApplyAutoSpecialDiscount(
            AwsDoctrineMode mode,
            int datalinkTier,
            bool isC2Isolated,
            bool isAirTarget,
            bool isMissileTarget)
        {
            if (!isAirTarget || isC2Isolated || datalinkTier < 4)
                return false;

            if (mode == AwsDoctrineMode.AutoSpecial)
                return true;

            if (mode == AwsDoctrineMode.AutoSm && isMissileTarget)
                return true;

            return false;
        }

        public static float ComputeAutoSpecialAcquisition(
            float vanillaAcquisitionSec,
            AwsDoctrineMode mode,
            int datalinkTier,
            bool isC2Isolated,
            bool isAirTarget,
            bool isMissileTarget)
        {
            if (!IsFinite(vanillaAcquisitionSec) || vanillaAcquisitionSec <= 0f)
                return 0f;

            if (!ShouldApplyAutoSpecialDiscount(mode, datalinkTier, isC2Isolated, isAirTarget, isMissileTarget))
                return vanillaAcquisitionSec;

            return vanillaAcquisitionSec * AutoSpecialAcquisitionMult;
        }

        public static float ComputeAutoSpecialEngageDelay(
            float rawDelaySec,
            AwsDoctrineMode mode,
            int datalinkTier,
            bool isC2Isolated,
            bool isAirTarget,
            bool isMissileTarget)
        {
            if (!IsFinite(rawDelaySec) || rawDelaySec <= 0f)
                return 0f;

            if (!ShouldApplyAutoSpecialDiscount(mode, datalinkTier, isC2Isolated, isAirTarget, isMissileTarget))
                return rawDelaySec;

            // Never increase a delay that is already below the 0.5 s floor.
            if (rawDelaySec <= AutoSpecialEngageDelayFloorSec)
                return rawDelaySec;

            float scaled = rawDelaySec * AutoSpecialEngageDelayMult;
            return scaled < AutoSpecialEngageDelayFloorSec ? AutoSpecialEngageDelayFloorSec : scaled;
        }

        // -----------------------------------------------------------------
        // Per-threat classification & SLS / SSL / SSS wave cadence
        // -----------------------------------------------------------------
        public static AirThreatClass ClassifyAirThreat(bool isMissileOrWeapon, float speedKnots, float altitudeFeet)
        {
            if (!isMissileOrWeapon)
                return AirThreatClass.HostileAircraft;

            bool isFast = IsFinite(speedKnots) && speedKnots >= FastMissileSpeedKnots;
            bool isSkimmer = IsFinite(altitudeFeet) && altitudeFeet <= SeaSkimmerAltFeet;
            return (isFast || isSkimmer)
                ? AirThreatClass.FastOrSeaSkimmer
                : AirThreatClass.SubsonicAshm;
        }

        public static SalvoFiringPolicy ResolveSalvoPolicyForThreat(
            AirThreatClass threatClass,
            SalvoFiringPolicy fastSkimmerPolicy,
            SalvoFiringPolicy subsonicAshmPolicy,
            SalvoFiringPolicy aircraftPolicy)
        {
            switch (threatClass)
            {
                case AirThreatClass.FastOrSeaSkimmer: return fastSkimmerPolicy;
                case AirThreatClass.SubsonicAshm: return subsonicAshmPolicy;
                default: return aircraftPolicy;
            }
        }

        /// <summary>
        /// Returns true when enough rounds are already in flight to complete one wave before holding
        /// for kill assessment: SLS waits after 1 round, SSL waits after 2 rounds, SSS never waits.
        /// </summary>
        public static bool HasCompletedSalvoWave(SalvoFiringPolicy policy, int committedRounds)
        {
            if (policy == SalvoFiringPolicy.Sss || committedRounds <= 0)
                return false;

            int requiredWaveRounds = policy == SalvoFiringPolicy.Ssl ? 2 : 1;
            return committedRounds >= requiredWaveRounds;
        }

        /// <summary>
        /// Computes the per-wave shot cap under the active firing policy.
        /// WRA Count / HitProbability (or MissilesToSaturateValue) continues to govern the total ceiling.
        /// </summary>
        public static int ComputeWaveShotCap(SalvoFiringPolicy policy, int fullResidualOrCeiling, int channelCap)
        {
            if (fullResidualOrCeiling <= 0)
                return 0;

            int cap;
            switch (policy)
            {
                case SalvoFiringPolicy.Sls:
                    cap = 1;
                    break;
                case SalvoFiringPolicy.Ssl:
                    cap = 2;
                    break;
                case SalvoFiringPolicy.Sss:
                default:
                    cap = fullResidualOrCeiling;
                    break;
            }

            if (cap > fullResidualOrCeiling)
                cap = fullResidualOrCeiling;
            if (channelCap > 0 && cap > channelCap)
                cap = channelCap;
            return cap < 1 ? 1 : cap;
        }

        /// <summary>
        /// Determines whether the firing ship should hold follow-up fire while a live friendly
        /// surface interceptor is in flight toward a closing missile or closing aircraft.
        /// </summary>
        public static bool ShouldHoldForClosingSalvoResolution(
            SalvoFiringPolicy policy,
            bool hasLiveSurfaceInterceptor,
            float targetTtiSec,
            float interceptResolutionSec,
            float fastestLauncherReadySec,
            float nextFlyoutSec,
            float bufferSec = SalvoResolutionBufferSec)
        {
            if (policy == SalvoFiringPolicy.Sss || !hasLiveSurfaceInterceptor)
                return false;

            if (!IsFinite(targetTtiSec) || !IsFinite(interceptResolutionSec) ||
                targetTtiSec <= 0f || interceptResolutionSec < 0f)
                return false;

            float ready = (IsFinite(fastestLauncherReadySec) && fastestLauncherReadySec > 0f) ? fastestLauncherReadySec : 0f;
            float nextFly = (IsFinite(nextFlyoutSec) && nextFlyoutSec > 0f) ? nextFlyoutSec : 0f;
            float buf = (IsFinite(bufferSec) && bufferSec > 0f) ? bufferSec : SalvoResolutionBufferSec;

            return targetTtiSec > (interceptResolutionSec + ready + nextFly + buf);
        }

        /// <summary>
        /// Determines whether the firing ship should hold follow-up fire against a non-closing,
        /// orbiting, or receding aircraft: hold only while projected position remains inside 85%
        /// of effective SAM max range after kill assessment completes.
        /// </summary>
        public static bool ShouldHoldForNonClosingAircraftResolution(
            SalvoFiringPolicy policy,
            bool hasLiveSurfaceInterceptor,
            float projectedDistAtResolutionNm,
            float effectiveSamMaxRangeNm)
        {
            if (policy == SalvoFiringPolicy.Sss || !hasLiveSurfaceInterceptor)
                return false;

            if (!IsFinite(projectedDistAtResolutionNm) || !IsFinite(effectiveSamMaxRangeNm) ||
                projectedDistAtResolutionNm < 0f || effectiveSamMaxRangeNm <= 0f)
                return false;

            return projectedDistAtResolutionNm <= effectiveSamMaxRangeNm * NonClosingRangeMarginFrac;
        }

        // -----------------------------------------------------------------
        // FEZ / MEZ airspace deconfliction & friendly-fighter corridor guard
        // -----------------------------------------------------------------
        public static float ComputeEffectiveMezRadiusNm(
            float configuredMezRadiusNm,
            float formationMaxOperableWraSamRangeNm)
        {
            if (!IsFinite(configuredMezRadiusNm) || configuredMezRadiusNm <= 0f)
                return 0f;
            if (!IsFinite(formationMaxOperableWraSamRangeNm) || formationMaxOperableWraSamRangeNm <= 0f)
                return 0f;

            return configuredMezRadiusNm < formationMaxOperableWraSamRangeNm
                ? configuredMezRadiusNm
                : formationMaxOperableWraSamRangeNm;
        }

        public static bool ShouldCountFriendlyAamInJointMode(FezMezMode mode, bool canDeconflictTargets)
        {
            return mode == FezMezMode.JointFree && canDeconflictTargets;
        }

        public static bool ShouldShipHoldAircraftForFezMez(
            FezMezMode mode,
            bool isMissileOrWeapon,
            float targetDistFromMezAnchorNm,
            float configuredMezRadiusNm,
            bool hasFriendlyCapCovering)
        {
            // Vampires / incoming missiles are ALWAYS exempt from FEZ/MEZ holds.
            if (isMissileOrWeapon)
                return false;

            if (!IsFinite(targetDistFromMezAnchorNm) || !IsFinite(configuredMezRadiusNm))
                return false;

            bool outsideMez = targetDistFromMezAnchorNm > configuredMezRadiusNm;
            if (!outsideMez)
                return false;

            switch (mode)
            {
                case FezMezMode.HoldOutsideMez:
                    return true;
                case FezMezMode.MezFezSplit:
                    return hasFriendlyCapCovering;
                case FezMezMode.JointFree:
                default:
                    return false;
            }
        }

        public static bool ShouldCapAvoidInsideMez(
            FezMezMode mode,
            bool isManualOrder,
            bool isSelfDefense,
            float targetDistFromMezAnchorNm,
            float effectiveMezRadiusNm)
        {
            if (isManualOrder || isSelfDefense)
                return false;

            if (mode != FezMezMode.MezFezSplit && mode != FezMezMode.HoldOutsideMez)
                return false;

            if (!IsFinite(targetDistFromMezAnchorNm) || !IsFinite(effectiveMezRadiusNm) || effectiveMezRadiusNm <= 0f)
                return false;

            return targetDistFromMezAnchorNm <= effectiveMezRadiusNm;
        }

        /// <summary>
        /// Friendly-fighter corridor safety guard for SARH/ARH SAM engagements vs hostile aircraft.
        /// Vampires/incoming missiles are always exempt. Returns true if a friendly aircraft lies
        /// within a 5 deg bearing cone closer than targetRange + 1.5 nm, OR within 1.0 nm close-merge
        /// radius of the target.
        /// </summary>
        public static bool IsFriendlyAircraftInSamCorridor(
            bool isMissileOrWeapon,
            bool isRadarGuidedSam,
            float shooterToTargetXNm,
            float shooterToTargetZNm,
            float shooterToFriendlyXNm,
            float shooterToFriendlyZNm)
        {
            if (isMissileOrWeapon || !isRadarGuidedSam)
                return false;

            if (!IsFinite(shooterToTargetXNm) || !IsFinite(shooterToTargetZNm) ||
                !IsFinite(shooterToFriendlyXNm) || !IsFinite(shooterToFriendlyZNm))
                return false;

            float dx = shooterToFriendlyXNm - shooterToTargetXNm;
            float dz = shooterToFriendlyZNm - shooterToTargetZNm;
            float mergeDistSq = dx * dx + dz * dz;
            if (mergeDistSq <= CorridorCloseMergeNm * CorridorCloseMergeNm)
                return true;

            float targetRange = (float)Math.Sqrt(shooterToTargetXNm * shooterToTargetXNm + shooterToTargetZNm * shooterToTargetZNm);
            float friendlyRange = (float)Math.Sqrt(shooterToFriendlyXNm * shooterToFriendlyXNm + shooterToFriendlyZNm * shooterToFriendlyZNm);
            if (targetRange <= 1e-4f || friendlyRange <= 1e-4f)
                return false;

            if (friendlyRange > targetRange + CorridorRangeBufferNm)
                return false;

            float dot = (shooterToTargetXNm * shooterToFriendlyXNm + shooterToTargetZNm * shooterToFriendlyZNm) /
                        (targetRange * friendlyRange);
            if (dot > 1f) dot = 1f;
            if (dot < -1f) dot = -1f;

            // cos(5 deg) = 0.9961947f
            const float cosHalfCone = 0.9961947f;
            return dot >= cosHalfCone;
        }

        // -----------------------------------------------------------------
        // Area-AAW Coordinator (AAWC) election, scoring & handover
        // -----------------------------------------------------------------
        public static int GetHullRoleScore(string typeAbbr)
        {
            if (string.IsNullOrEmpty(typeAbbr))
                return 0;

            string s = typeAbbr.Trim();
            if (s.StartsWith("CG", StringComparison.OrdinalIgnoreCase)) return 40;
            if (s.StartsWith("DDG", StringComparison.OrdinalIgnoreCase)) return 30;
            if (s.StartsWith("FFG", StringComparison.OrdinalIgnoreCase)) return 20;
            if (s.StartsWith("DD", StringComparison.OrdinalIgnoreCase)) return 15;
            if (s.StartsWith("FF", StringComparison.OrdinalIgnoreCase)) return 10;
            if (s.StartsWith("CV", StringComparison.OrdinalIgnoreCase)) return 5;
            return 0;
        }

        public static bool IsEligibleForAawc(in AawcElectionInput candidate)
        {
            return candidate.IsAlive &&
                   candidate.IsVessel &&
                   !candidate.IsC2Isolated &&
                   candidate.DatalinkTier >= 4;
        }

        public static int ComputeAawcElectionScore(in AawcElectionInput candidate)
        {
            if (!IsEligibleForAawc(in candidate))
                return int.MinValue;

            int cecWeight = candidate.CecRank * 1000;
            int aawCapWeight = (candidate.AawCapability > 0 ? candidate.AawCapability : 0) * 10;
            int dirWeight = (candidate.OperableDirectorChannels > 0 ? candidate.OperableDirectorChannels : 0) * 15;
            return cecWeight + aawCapWeight + dirWeight + candidate.HullRoleScore;
        }

        public static bool IsHandoverComplete(double handoverStartSec, double nowSec, double handoverDurationSec = AawcHandoverDurationSec)
        {
            if (handoverStartSec < 0.0 || nowSec < handoverStartSec)
                return false;

            return (nowSec - handoverStartSec) >= handoverDurationSec;
        }

        public static float ComputeConsortAssignmentScore(in AawcConsortInput consort)
        {
            if (!consort.CanEngageTarget)
                return float.NegativeInfinity;

            float freeDirBonus = consort.HasFreeDirectorChannel ? 40f : -60f;
            float rangeScore = Clamp(IsFinite(consort.RangeMarginFraction) ? consort.RangeMarginFraction : 0f, 0f, 1f) * 35f;
            float ttiPenalty = Clamp(IsFinite(consort.InterceptTimeSec) ? consort.InterceptTimeSec : 120f, 0f, 120f) * 0.25f;
            float loadPenalty = (consort.CurrentAssignedCount > 0 ? consort.CurrentAssignedCount : 0) * 18f;
            return freeDirBonus + rangeScore - ttiPenalty - loadPenalty;
        }

        public static bool NeedsSecondaryConsort(int requiredSaturationOrWave, int primarySimultaneousCapacity)
        {
            if (requiredSaturationOrWave <= 1)
                return false;

            int safeCap = primarySimultaneousCapacity > 0 ? primarySimultaneousCapacity : 1;
            return requiredSaturationOrWave > safeCap;
        }

        public static bool ShouldConsortYieldToAawc(
            bool hasActiveAawcAssignment,
            bool isOwnUnitAssigned,
            bool isWithinOwnSelfDefenseEnvelope,
            bool isAssignedShooterUnavailableOrFailed)
        {
            if (!hasActiveAawcAssignment || isOwnUnitAssigned)
                return false;

            if (isWithinOwnSelfDefenseEnvelope || isAssignedShooterUnavailableOrFailed)
                return false;

            return true;
        }

        public static bool IsWithinSelfDefenseEnvelope(
            bool isClosingOnOwnShip,
            float distToOwnShipNm,
            float ttiToOwnShipSec)
        {
            if (!isClosingOnOwnShip)
                return false;

            if (IsFinite(distToOwnShipNm) && distToOwnShipNm >= 0f && distToOwnShipNm <= SelfDefensePdRangeNm)
                return true;

            if (IsFinite(ttiToOwnShipSec) && ttiToOwnShipSec >= 0f && ttiToOwnShipSec <= SelfDefenseTtiSec)
                return true;

            return false;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
