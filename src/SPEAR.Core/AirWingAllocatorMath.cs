using System;

namespace SPEAR.Core
{
    [Flags]
    public enum AirWingRoleFlags
    {
        None = 0,
        CapAlert = 1 << 0,
        Escort = 1 << 1,
        Tanker = 1 << 2,
        EwJam = 1 << 3,
        Sead = 1 << 4,
        AntiShip = 1 << 5,
        LandAttack = 1 << 6,
        GroundPound = 1 << 7
    }

    public enum AirOpsTargetDomain
    {
        Naval = 0,
        Land = 1
    }

    public readonly struct AirWingCandidateInfo
    {
        public readonly int BaseIndex;
        public readonly int VtobIndex;
        public readonly int SquadronIndex;
        public readonly int LoadoutIndex;
        public readonly bool IsHelicopter;
        public readonly bool IsDedicatedTanker;
        public readonly bool IsDedicatedFighter;
        public readonly bool IsNightCapable;
        public readonly bool IsDeckLaunchSupported;
        public readonly AirWingRoleFlags RoleFlags;
        public readonly int ArmCount;
        public readonly float MaxArmRangeNm;
        public readonly int AntiShipMissileCount;
        public readonly float MaxAntiShipMissileRangeNm;
        public readonly int LandAttackMissileCount;
        public readonly float MaxLandAttackMissileRangeNm;
        public readonly float MaxAamRangeNm;
        public readonly float OrganicCombatRadiusNm;
        public readonly float SpotSec;
        public readonly float AmmoPointsCost;

        public AirWingCandidateInfo(
            int baseIndex,
            int vtobIndex,
            int squadronIndex,
            int loadoutIndex,
            bool isHelicopter,
            bool isDedicatedTanker,
            bool isDedicatedFighter,
            bool isNightCapable,
            bool isDeckLaunchSupported,
            AirWingRoleFlags roleFlags,
            int armCount,
            float maxArmRangeNm,
            int antiShipMissileCount,
            float maxAntiShipMissileRangeNm,
            int landAttackMissileCount,
            float maxLandAttackMissileRangeNm,
            float maxAamRangeNm,
            float organicCombatRadiusNm,
            float spotSec,
            float ammoPointsCost)
        {
            BaseIndex = baseIndex;
            VtobIndex = vtobIndex;
            SquadronIndex = squadronIndex;
            LoadoutIndex = loadoutIndex;
            IsHelicopter = isHelicopter;
            IsDedicatedTanker = isDedicatedTanker;
            IsDedicatedFighter = isDedicatedFighter;
            IsNightCapable = isNightCapable;
            IsDeckLaunchSupported = isDeckLaunchSupported;
            RoleFlags = roleFlags;
            ArmCount = armCount;
            MaxArmRangeNm = maxArmRangeNm;
            AntiShipMissileCount = antiShipMissileCount;
            MaxAntiShipMissileRangeNm = maxAntiShipMissileRangeNm;
            LandAttackMissileCount = landAttackMissileCount;
            MaxLandAttackMissileRangeNm = maxLandAttackMissileRangeNm;
            MaxAamRangeNm = maxAamRangeNm;
            OrganicCombatRadiusNm = organicCombatRadiusNm;
            SpotSec = spotSec;
            AmmoPointsCost = ammoPointsCost;
        }
    }

    public readonly struct AirWingDemand
    {
        public readonly int NeedAntiShip;
        public readonly int NeedLandStrike;
        public readonly float NeedSeadWeight;
        public readonly int NeedEwCount;
        public readonly float NeedEscortCredit;
        public readonly int NeedTanker;

        public AirWingDemand(
            int needAntiShip,
            int needLandStrike,
            float needSeadWeight,
            int needEwCount,
            float needEscortCredit,
            int needTanker)
        {
            NeedAntiShip = needAntiShip;
            NeedLandStrike = needLandStrike;
            NeedSeadWeight = needSeadWeight;
            NeedEwCount = needEwCount;
            NeedEscortCredit = needEscortCredit;
            NeedTanker = needTanker;
        }
    }

    public readonly struct BdaThreatMemoryResult
    {
        public readonly AirOpsSamThreatTier Tier;
        public readonly float SamRangeNm;
        public readonly bool Expired;

        public BdaThreatMemoryResult(AirOpsSamThreatTier tier, float samRangeNm, bool expired)
        {
            Tier = tier;
            SamRangeNm = samRangeNm;
            Expired = expired;
        }
    }

    /// <summary>
    /// Pure zero-GC math for dynamic multi-role air-wing allocation, shared-magazine dry-run
    /// deduction, dual-hatted EW+SEAD ARM credit, swing-role BVR escort credit, cyclical
    /// turnaround lookahead with monotonic deadline, emergency override, strict FoW BDA
    /// stale-track decay, 50 nmi CAP umbrella proximity, and amphibious LHA/LHD restraint.
    /// </summary>
    public static class AirWingAllocatorMath
    {
        public const float BvrEscortMinRangeNm = 25f;
        public const float MaxSwingEscortCreditFraction = 0.50f;
        public const float CapUmbrellaRadiusNm = 50f;
        public const float MaxLookaheadWaitSec = 900f;
        public const float EmergencyThreatFloorNm = 80f;
        public const float EmergencyThreatAshmMarginNm = 20f;
        public const float EscapingTargetReachFraction = 0.92f;
        public const float BdaStaleTrackMemorySec = 1200f;
        public const float AmphibiousArgSelfDefenseCapNm = 60f;
        public const float DualHattedFullArmBaseline = 4.0f;
        public const float MinDualHattedSeadCredit = 0.25f;
        public const float SwingEscortCreditPerAircraft = 0.50f;

        // Centralized opportunity-cost penalty weights (tuned so Wave 1 preserves scarce
        // specialists while Wave 2 naturally promotes surviving multi-role airframes).
        public const float ScarceRolePenalty = 35f;
        public const float DeficitRolePenalty = 55f;
        public const float LastProviderPenalty = 120f;

        public static float ComputeDualHattedSeadCredit(
            bool hasJammer,
            int armCount,
            float maxArmRangeNm,
            AirOpsSamThreatTier tier,
            float targetMaxSamRangeNm,
            float safeEwOrbitRangeNm)
        {
            if (!hasJammer || armCount <= 0)
                return 0f;

            float armNm = AirOpsReachMath.SanitizePositive(maxArmRangeNm);
            if (armNm <= 0f)
                return 0f;

            float orbitNm = AirOpsReachMath.SanitizePositive(safeEwOrbitRangeNm);
            if (orbitNm > 0f && armNm < orbitNm)
                return 0f;

            if (tier >= AirOpsSamThreatTier.HeavyAreaSam)
            {
                float samNm = AirOpsReachMath.SanitizePositive(targetMaxSamRangeNm);
                float effSam = samNm > AirOpsStrikePlanMath.MediumAreaSamMaxRangeNm
                    ? samNm
                    : AirOpsStrikePlanMath.HeavySamFallbackRangeNm;
                if (orbitNm <= 0f && armNm < effSam)
                    return 0f;
            }

            float raw = armCount / DualHattedFullArmBaseline;
            return Math.Clamp(raw, MinDualHattedSeadCredit, 1.0f);
        }

        public static float ComputeSwingRoleEscortCredit(
            float maxAamRangeNm,
            bool isDedicatedFighter,
            bool isBuddyTanker)
        {
            if (isBuddyTanker)
                return 0f;
            if (isDedicatedFighter)
                return 1.0f;

            float aamNm = AirOpsReachMath.SanitizePositive(maxAamRangeNm);
            if (aamNm >= BvrEscortMinRangeNm)
                return SwingEscortCreditPerAircraft;

            return 0f;
        }

        public static float ComputeCappedSwingEscortCredit(
            float requiredEscortCredit,
            float dedicatedEscortCredit,
            float rawSwingEscortCredit)
        {
            float req = AirOpsReachMath.SanitizePositive(requiredEscortCredit);
            if (req <= 0f)
                return 0f;

            float dedicated = AirOpsReachMath.SanitizePositive(dedicatedEscortCredit);
            float deficit = req - dedicated;
            if (deficit <= 0f)
                return 0f;

            float rawSwing = AirOpsReachMath.SanitizePositive(rawSwingEscortCredit);
            float cap = req * MaxSwingEscortCreditFraction;
            float capped = rawSwing < cap ? rawSwing : cap;
            return capped < deficit ? capped : deficit;
        }

        public static float ComputeOpportunityCostScore(
            float baseRoleFit,
            int remainingProvidersOfOtherRole,
            int neededProvidersOfOtherRole,
            bool wouldEliminateLastProvider)
        {
            float fit = (float.IsNaN(baseRoleFit) || float.IsInfinity(baseRoleFit)) ? 0f : baseRoleFit;
            if (neededProvidersOfOtherRole <= 0)
                return fit;

            float penalty = 0f;
            if (wouldEliminateLastProvider)
                penalty += LastProviderPenalty;

            if (remainingProvidersOfOtherRole <= neededProvidersOfOtherRole)
                penalty += DeficitRolePenalty;
            else if (remainingProvidersOfOtherRole == neededProvidersOfOtherRole + 1)
                penalty += ScarceRolePenalty;

            return fit - penalty;
        }

        public static bool CanDeductAmmo(
            float currentAmmoPoints,
            float costPerUnit,
            int count,
            int[] availableAccountable,
            int[] costAccountable)
        {
            if (count <= 0)
                return false;
            if (float.IsNaN(currentAmmoPoints) || float.IsInfinity(currentAmmoPoints) || currentAmmoPoints < 0f)
                return false;
            if (float.IsNaN(costPerUnit) || float.IsInfinity(costPerUnit) || costPerUnit < 0f)
                return false;

            double totalPts = (double)costPerUnit * count;
            if (double.IsNaN(totalPts) || double.IsInfinity(totalPts) || currentAmmoPoints + 1e-4 < totalPts)
                return false;

            if (costAccountable != null && costAccountable.Length > 0)
            {
                if (availableAccountable == null || availableAccountable.Length < costAccountable.Length)
                    return false;

                for (int i = 0; i < costAccountable.Length; i++)
                {
                    int unitCost = costAccountable[i];
                    if (unitCost < 0)
                        return false;
                    if (unitCost == 0)
                        continue;

                    long need = (long)unitCost * count;
                    if (availableAccountable[i] < 0 || availableAccountable[i] < need)
                        return false;
                }
            }

            return true;
        }

        public static void DeductAmmo(
            ref float currentAmmoPoints,
            float costPerUnit,
            int count,
            int[] availableAccountable,
            int[] costAccountable)
        {
            if (count <= 0)
                return;

            if (!float.IsNaN(costPerUnit) && !float.IsInfinity(costPerUnit) && costPerUnit > 0f)
            {
                float nextPts = currentAmmoPoints - costPerUnit * count;
                currentAmmoPoints = (float.IsNaN(nextPts) || float.IsInfinity(nextPts) || nextPts < 0f) ? 0f : nextPts;
            }

            if (availableAccountable == null || costAccountable == null)
                return;

            int len = availableAccountable.Length < costAccountable.Length
                ? availableAccountable.Length
                : costAccountable.Length;
            for (int i = 0; i < len; i++)
            {
                int unitCost = costAccountable[i];
                if (unitCost <= 0)
                    continue;

                long rem = (long)availableAccountable[i] - (long)unitCost * count;
                availableAccountable[i] = rem <= 0L ? 0 : (rem > int.MaxValue ? int.MaxValue : (int)rem);
            }
        }

        public static float ComputeEmergencySurfaceThreatRadiusNm(float enemyMaxStaticAshmRangeNm)
        {
            float ashmNm = AirOpsReachMath.SanitizePositive(enemyMaxStaticAshmRangeNm);
            float candidate = ashmNm + EmergencyThreatAshmMarginNm;
            return candidate > EmergencyThreatFloorNm ? candidate : EmergencyThreatFloorNm;
        }

        public static bool ShouldEmergencyLaunch(
            float nearestHostileSurfaceNm,
            float enemyMaxStaticAshmRangeNm,
            float targetDistNm,
            float maxPackageReachNm,
            bool targetOpeningRange)
        {
            if (!float.IsNaN(nearestHostileSurfaceNm) && !float.IsInfinity(nearestHostileSurfaceNm) &&
                nearestHostileSurfaceNm > 0f)
            {
                float threshold = ComputeEmergencySurfaceThreatRadiusNm(enemyMaxStaticAshmRangeNm);
                if (nearestHostileSurfaceNm <= threshold)
                    return true;
            }

            if (targetOpeningRange &&
                !float.IsNaN(maxPackageReachNm) && !float.IsInfinity(maxPackageReachNm) && maxPackageReachNm > 0f &&
                !float.IsNaN(targetDistNm) && !float.IsInfinity(targetDistNm) &&
                targetDistNm >= maxPackageReachNm * EscapingTargetReachFraction)
            {
                return true;
            }

            return false;
        }

        public static float ComputeEffectiveLookaheadWaitSec(float maxWaitSec, float timingsMultiplier)
        {
            float baseWait = AirOpsReachMath.SanitizePositive(maxWaitSec);
            if (baseWait <= 0f)
                return 0f;

            float mult = AirOpsStrikePlanMath.SanitizeTimingsMultiplier(timingsMultiplier);
            if (mult >= 1000f)
                return Math.Min(10f, baseWait);

            float minFloor = baseWait < 60f ? baseWait : 60f;
            return Math.Clamp(baseWait / mult, minFloor, baseWait);
        }

        public static bool CanUpdateLookaheadHold(
            double firstHoldTimeSec,
            double nowSec,
            float maxWaitSec,
            float timingsMultiplier,
            bool hasPostCooldownAmmo,
            bool turningAroundMakesViable)
        {
            if (!hasPostCooldownAmmo || !turningAroundMakesViable)
                return false;
            if (double.IsNaN(firstHoldTimeSec) || double.IsInfinity(firstHoldTimeSec) ||
                double.IsNaN(nowSec) || double.IsInfinity(nowSec))
            {
                return false;
            }
            if (nowSec < firstHoldTimeSec)
                return false;

            float effectiveMaxWait = ComputeEffectiveLookaheadWaitSec(maxWaitSec, timingsMultiplier);
            if (effectiveMaxWait <= 0f)
                return false;

            return (nowSec - firstHoldTimeSec) < effectiveMaxWait;
        }

        public static bool CanLaunchConcurrentSecondary(
            bool primaryHoldingLookahead,
            bool remainingAfterPrimaryPassesDryRun)
        {
            return !primaryHoldingLookahead || remainingAfterPrimaryPassesDryRun;
        }

        public static BdaThreatMemoryResult EvaluateBdaThreatMemory(
            bool isConfirmedSunk,
            bool hasLiveTrack,
            double lastLiveTrackSec,
            double nowSec,
            AirOpsSamThreatTier rememberedTier,
            float rememberedSamNm)
        {
            if (isConfirmedSunk)
                return new BdaThreatMemoryResult(AirOpsSamThreatTier.None, 0f, expired: true);

            float safeSamNm = AirOpsReachMath.SanitizePositive(rememberedSamNm);
            if (hasLiveTrack)
                return new BdaThreatMemoryResult(rememberedTier, safeSamNm, expired: false);

            if (double.IsNaN(lastLiveTrackSec) || double.IsInfinity(lastLiveTrackSec) ||
                double.IsNaN(nowSec) || double.IsInfinity(nowSec))
            {
                return new BdaThreatMemoryResult(AirOpsSamThreatTier.None, 0f, expired: true);
            }

            double elapsed = nowSec - lastLiveTrackSec;
            if (elapsed < 0.0 || elapsed > BdaStaleTrackMemorySec)
                return new BdaThreatMemoryResult(AirOpsSamThreatTier.None, 0f, expired: true);

            return new BdaThreatMemoryResult(rememberedTier, safeSamNm, expired: false);
        }

        public static bool IsAmphibiousTargetAllowed(
            bool isAmphibiousWithoutStandoff,
            bool isLandTarget,
            AirOpsSamThreatTier targetSamTier,
            float targetDistNm,
            float maxReachNm,
            bool isClosingInsideArgRange)
        {
            if (!isAmphibiousWithoutStandoff)
                return true;

            if (targetSamTier >= AirOpsSamThreatTier.MediumAreaSam)
                return false;

            if (isLandTarget)
                return true;

            if (!isClosingInsideArgRange)
                return false;

            if (float.IsNaN(targetDistNm) || float.IsInfinity(targetDistNm) || targetDistNm < 0f)
                return false;

            float reach = AirOpsReachMath.SanitizePositive(maxReachNm);
            float limit = reach < AmphibiousArgSelfDefenseCapNm ? reach : AmphibiousArgSelfDefenseCapNm;
            return targetDistNm <= limit;
        }

        public static bool IsAttackHeloEligible(
            bool isHelicopter,
            bool hasDirectAttackOrRocketOrAgmOrAshm,
            bool isAswOnly)
        {
            return isHelicopter && hasDirectAttackOrRocketOrAgmOrAshm && !isAswOnly;
        }

        public static bool IsLaunchDriftViable(
            int viableStrikers,
            int requestedStrikers,
            bool requiredSupportIntact,
            AirOpsSamThreatTier tier,
            bool isStandoffMissile = false)
        {
            if (viableStrikers <= 0)
                return false;

            int req = requestedStrikers > 0 ? requestedStrikers : 1;
            bool strikerCountOk = viableStrikers >= 2 || (long)viableStrikers * 2L >= req;
            if (!strikerCountOk)
                return false;

            if (requiredSupportIntact || tier <= AirOpsSamThreatTier.PointDefense)
                return true;

            return isStandoffMissile && viableStrikers >= 2;
        }

        public static bool IsWithinCapUmbrella(float distNm)
        {
            if (float.IsNaN(distNm) || float.IsInfinity(distNm) || distNm < 0f)
                return false;

            return distNm <= CapUmbrellaRadiusNm;
        }

        /// <summary>
        /// Scores per-aircraft missile salvo density so area-SAM strikes maximize standoff
        /// missiles per sortie (e.g., 4x AShM AntiShipHeavy over 2x AShM AntiShip) to
        /// saturate enemy SAM channels even without EW jamming.
        /// </summary>
        public static float ComputeSalvoWeightBonus(
            AirWingRoleFlags requiredFlag,
            int antiShipMissileCount,
            int landAttackMissileCount,
            int armCount,
            AirOpsSamThreatTier samTier)
        {
            bool areaSam = samTier >= AirOpsSamThreatTier.MediumAreaSam;
            if (requiredFlag == AirWingRoleFlags.AntiShip && antiShipMissileCount > 0)
            {
                int capped = antiShipMissileCount > 8 ? 8 : antiShipMissileCount;
                return capped * (areaSam ? 30f : 14f);
            }
            if (requiredFlag == AirWingRoleFlags.LandAttack && landAttackMissileCount > 0)
            {
                int capped = landAttackMissileCount > 8 ? 8 : landAttackMissileCount;
                return capped * (areaSam ? 25f : 12f);
            }
            if (requiredFlag == AirWingRoleFlags.Sead && armCount > 0)
            {
                int capped = armCount > 6 ? 6 : armCount;
                return capped * 18f;
            }
            return 0f;
        }
    }
}
