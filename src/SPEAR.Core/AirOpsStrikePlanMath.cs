using System;

namespace SPEAR.Core
{
    public enum AirOpsSamThreatTier
    {
        None = 0,
        PointDefense = 1,
        MediumAreaSam = 2,
        HeavyAreaSam = 3
    }

    public enum AirOpsStrikeKind
    {
        None = 0,
        Bomb = 1,
        Missile = 2,
        Sead = 3
    }

    public enum AirOpsTargetPriority
    {
        Low = 0,
        Auxiliary = 1,
        Escort = 2,
        MajorSurface = 3,
        HighValue = 4
    }

    public enum AirOpsCooldownTier
    {
        ScrubOrUnreachable = 0,
        SmallOrSead = 1,
        AlphaStrike = 2
    }

    public readonly struct AirOpsStrikePlanInput
    {
        public readonly AirOpsSamThreatTier TargetSamTier;
        public readonly float TargetMaxSamRangeNm;
        public readonly AirOpsTargetPriority TargetPriority;
        public readonly bool IsNavalTarget;
        public readonly bool HasViableBomb;
        public readonly bool HasViableMissile;
        public readonly float MaxMissileStandoffNm;
        public readonly bool HasViableArmLoadout;
        public readonly float MaxArmRangeNm;
        public readonly int AvailableSeadAircraft;
        public readonly bool AiPluginActive;
        public readonly bool CanAttachSeadAndJamSupport;
        public readonly bool FavorStandoffOnHighValue;
        public readonly float FlightDeckTimingsMultiplier;

        public AirOpsStrikePlanInput(
            AirOpsSamThreatTier targetSamTier,
            float targetMaxSamRangeNm,
            AirOpsTargetPriority targetPriority,
            bool isNavalTarget,
            bool hasViableBomb,
            bool hasViableMissile,
            float maxMissileStandoffNm,
            bool hasViableArmLoadout,
            float maxArmRangeNm,
            int availableSeadAircraft,
            bool aiPluginActive,
            bool canAttachSeadAndJamSupport = false,
            bool favorStandoffOnHighValue = false,
            float flightDeckTimingsMultiplier = 1f)
        {
            TargetSamTier = targetSamTier;
            TargetMaxSamRangeNm = targetMaxSamRangeNm;
            TargetPriority = targetPriority;
            IsNavalTarget = isNavalTarget;
            HasViableBomb = hasViableBomb;
            HasViableMissile = hasViableMissile;
            MaxMissileStandoffNm = maxMissileStandoffNm;
            HasViableArmLoadout = hasViableArmLoadout;
            MaxArmRangeNm = maxArmRangeNm;
            AvailableSeadAircraft = availableSeadAircraft;
            AiPluginActive = aiPluginActive;
            CanAttachSeadAndJamSupport = canAttachSeadAndJamSupport;
            FavorStandoffOnHighValue = favorStandoffOnHighValue;
            FlightDeckTimingsMultiplier = flightDeckTimingsMultiplier;
        }
    }

    public readonly struct AirOpsStrikePlanDecision
    {
        public readonly AirOpsStrikeKind SelectedKind;
        public readonly bool PreferSeadJamBomb;
        public readonly bool Scrubbed;
        public readonly AirOpsCooldownTier CooldownTier;
        public readonly float CooldownSeconds;
        public readonly string Reason;

        public AirOpsStrikePlanDecision(
            AirOpsStrikeKind selectedKind,
            bool preferSeadJamBomb,
            bool scrubbed,
            AirOpsCooldownTier cooldownTier,
            float cooldownSeconds,
            string reason)
        {
            SelectedKind = selectedKind;
            PreferSeadJamBomb = preferSeadJamBomb;
            Scrubbed = scrubbed;
            CooldownTier = cooldownTier;
            CooldownSeconds = cooldownSeconds;
            Reason = reason;
        }
    }

    /// <summary>
    /// Honest SAM threat tiering, ARM-vs-SAM SEAD viability gating, AShM conservation,
    /// danger-tier strike selection, suicide scrub, adaptive clustering, and dynamic cooldowns.
    /// </summary>
    public static class AirOpsStrikePlanMath
    {
        public const float PointDefenseMaxRangeNm = 10f;
        public const float MediumAreaSamMaxRangeNm = 35f;

        public const float MinClusterRadiusNm = 5f;
        public const float MaxClusterRadiusNm = 25f;
        public const float DefaultClusterRadiusNm = 10f;

        public const float ScrubCooldownMinSec = 120f;
        public const float ScrubCooldownMaxSec = 180f;
        public const float SmallOrSeadCooldownMinSec = 600f;
        public const float SmallOrSeadCooldownMaxSec = 900f;
        public const float AlphaStrikeCooldownMinSec = 1500f;
        public const float AlphaStrikeCooldownMaxSec = 2400f;

        public const int MinSeadMassForHeavySam = 4;
        public const float MinArmStandoffRatioForHeavySam = 0.65f;
        public const float MinArmStandoffRatioForMediumSam = 0.55f;
        public const float HeavySamFallbackRangeNm = 45f;
        public const float MediumSamFallbackRangeNm = 20f;
        public const float MinMissileStandoffRatioForHeavySam = 0.50f;
        public const float MinMissileStandoffForMediumSamNm = 18f;
        public const float MinStandoffHoldThresholdNm = 30f;

        public static AirOpsSamThreatTier ClassifySamRangeNm(float maxSamRangeNm)
        {
            if (float.IsNaN(maxSamRangeNm) || float.IsInfinity(maxSamRangeNm) || maxSamRangeNm <= 0f)
                return AirOpsSamThreatTier.None;
            if (maxSamRangeNm <= PointDefenseMaxRangeNm)
                return AirOpsSamThreatTier.PointDefense;
            if (maxSamRangeNm <= MediumAreaSamMaxRangeNm)
                return AirOpsSamThreatTier.MediumAreaSam;
            return AirOpsSamThreatTier.HeavyAreaSam;
        }

        public static AirOpsSamThreatTier ClassifyContactSamTier(
            bool isIdentified,
            bool isClassified,
            bool isCivilianOrAuxiliary,
            float identifiedMaxSamRangeNm,
            bool esmReportsHeavySam = false,
            bool esmReportsMediumSam = false)
        {
            AirOpsSamThreatTier tier;
            if (isIdentified)
                tier = ClassifySamRangeNm(identifiedMaxSamRangeNm);
            else if (isClassified && !isCivilianOrAuxiliary)
                tier = AirOpsSamThreatTier.MediumAreaSam;
            else
                tier = AirOpsSamThreatTier.None;

            if (esmReportsHeavySam && tier < AirOpsSamThreatTier.HeavyAreaSam)
                tier = AirOpsSamThreatTier.HeavyAreaSam;
            else if (esmReportsMediumSam && tier < AirOpsSamThreatTier.MediumAreaSam)
                tier = AirOpsSamThreatTier.MediumAreaSam;

            return tier;
        }

        public static bool IsMissileViableAgainstTier(
            AirOpsSamThreatTier tier,
            float targetMaxSamRangeNm,
            bool hasViableMissile,
            float maxMissileStandoffNm)
        {
            if (!hasViableMissile)
                return false;

            float missileNm = AirOpsReachMath.SanitizePositive(maxMissileStandoffNm);
            if (missileNm <= 0f)
                return false;

            float samNm = AirOpsReachMath.SanitizePositive(targetMaxSamRangeNm);
            switch (tier)
            {
                case AirOpsSamThreatTier.HeavyAreaSam:
                    {
                        float effSam = samNm > MediumAreaSamMaxRangeNm ? samNm : HeavySamFallbackRangeNm;
                        return missileNm >= Math.Max(30f, effSam * MinMissileStandoffRatioForHeavySam);
                    }
                case AirOpsSamThreatTier.MediumAreaSam:
                    return missileNm >= MinMissileStandoffForMediumSamNm;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Holds/scrubs short-range penetrating AShM wings (e.g. AS-13 at 21.6 nmi) against a
        /// MediumAreaSam or HeavyAreaSam cluster when a viable long-range standoff missile
        /// (e.g. Kh-22 at 250 nmi or AGM-84 at 65 nmi) is already available in the pooled package.
        /// </summary>
        public static bool ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier tier,
            float targetMaxSamRangeNm,
            float candidateMissileStandoffNm,
            bool packageHasViableStandoffMissile)
        {
            if (!packageHasViableStandoffMissile ||
                (tier != AirOpsSamThreatTier.MediumAreaSam && tier != AirOpsSamThreatTier.HeavyAreaSam))
            {
                return false;
            }

            float samNm = AirOpsReachMath.SanitizePositive(targetMaxSamRangeNm);
            float effSam = tier == AirOpsSamThreatTier.HeavyAreaSam
                ? (samNm > MediumAreaSamMaxRangeNm ? samNm : HeavySamFallbackRangeNm)
                : (samNm > PointDefenseMaxRangeNm ? samNm : MediumSamFallbackRangeNm);
            float holdThresholdNm = Math.Max(MinStandoffHoldThresholdNm, effSam);
            float wepNm = AirOpsReachMath.SanitizePositive(candidateMissileStandoffNm);
            return wepNm < holdThresholdNm;
        }

        public static bool IsSeadViable(
            AirOpsSamThreatTier tier,
            float targetMaxSamRangeNm,
            bool aiPluginActive,
            bool hasArmLoadout,
            float maxArmRangeNm,
            int availableSeadAircraft)
        {
            if (!aiPluginActive || !hasArmLoadout || availableSeadAircraft < 1)
                return false;

            float armNm = AirOpsReachMath.SanitizePositive(maxArmRangeNm);
            if (armNm <= 0f)
                return false;

            float samNm = AirOpsReachMath.SanitizePositive(targetMaxSamRangeNm);
            switch (tier)
            {
                case AirOpsSamThreatTier.HeavyAreaSam:
                    {
                        if (availableSeadAircraft < MinSeadMassForHeavySam)
                            return false;
                        float effSam = samNm > MediumAreaSamMaxRangeNm ? samNm : HeavySamFallbackRangeNm;
                        return armNm >= effSam * MinArmStandoffRatioForHeavySam;
                    }
                case AirOpsSamThreatTier.MediumAreaSam:
                    {
                        float effSam = samNm > PointDefenseMaxRangeNm ? samNm : MediumSamFallbackRangeNm;
                        return armNm >= effSam * MinArmStandoffRatioForMediumSam;
                    }
                default:
                    return true;
            }
        }

        public static AirOpsStrikePlanDecision SelectStrikePlan(in AirOpsStrikePlanInput input)
        {
            AirOpsSamThreatTier tier = input.TargetSamTier;
            bool missileViable = IsMissileViableAgainstTier(
                tier, input.TargetMaxSamRangeNm, input.HasViableMissile, input.MaxMissileStandoffNm);
            bool seadViable = IsSeadViable(
                tier, input.TargetMaxSamRangeNm, input.AiPluginActive,
                input.HasViableArmLoadout, input.MaxArmRangeNm, input.AvailableSeadAircraft);

            // Undefended, PointDefense (<= 10 nmi), or soft targets: conserve AShMs via Bomb when viable.
            if (tier == AirOpsSamThreatTier.None || tier == AirOpsSamThreatTier.PointDefense)
            {
                if (input.HasViableBomb && !(input.FavorStandoffOnHighValue && input.TargetPriority >= AirOpsTargetPriority.HighValue && missileViable))
                {
                    float cd = ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, input.FlightDeckTimingsMultiplier, 0, 2);
                    return new AirOpsStrikePlanDecision(
                        AirOpsStrikeKind.Bomb, false, false, AirOpsCooldownTier.AlphaStrike, cd,
                        "Bomb selected to conserve AShMs vs undefended/point-defense target");
                }
                if (missileViable)
                {
                    float cd = ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, input.FlightDeckTimingsMultiplier, 0, 2);
                    return new AirOpsStrikePlanDecision(
                        AirOpsStrikeKind.Missile, false, false, AirOpsCooldownTier.AlphaStrike, cd,
                        "Missile selected (no viable Bomb or high-value standoff preference)");
                }
                return Scrub("No viable Bomb or Missile loadout for target", input.FlightDeckTimingsMultiplier);
            }

            // MediumAreaSam (> 10-35 nmi) or HeavyAreaSam (> 35 nmi): prefer standoff Missile first.
            if (missileViable)
            {
                float cd = ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, input.FlightDeckTimingsMultiplier, 0, 4);
                return new AirOpsStrikePlanDecision(
                    AirOpsStrikeKind.Missile, false, false, AirOpsCooldownTier.AlphaStrike, cd,
                    tier == AirOpsSamThreatTier.HeavyAreaSam
                        ? "Standoff Missile selected vs HeavyAreaSam"
                        : "Standoff Missile selected vs MediumAreaSam");
            }

            // No viable standoff Missile: apply danger-tier SEAD split.
            if (tier == AirOpsSamThreatTier.HeavyAreaSam)
            {
                if (seadViable)
                {
                    float reEval = ComputeReevalCooldownSec(input.FlightDeckTimingsMultiplier);
                    return new AirOpsStrikePlanDecision(
                        AirOpsStrikeKind.Sead, false, false, AirOpsCooldownTier.ScrubOrUnreachable, reEval,
                        "Dedicated SEAD-first vs HeavyAreaSam (re-evaluate cluster after 120-180s)");
                }
                return Scrub("No viable standoff Missile or heavy-tier SEAD vs HeavyAreaSam", input.FlightDeckTimingsMultiplier);
            }

            // MediumAreaSam: prefer SEAD+Jam+Bomb when support is available, otherwise SEAD-first.
            if (seadViable)
            {
                if (input.HasViableBomb && input.CanAttachSeadAndJamSupport)
                {
                    float cd = ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, input.FlightDeckTimingsMultiplier, 0, 4);
                    return new AirOpsStrikePlanDecision(
                        AirOpsStrikeKind.Bomb, true, false, AirOpsCooldownTier.AlphaStrike, cd,
                        "SEAD+Jam+Bomb selected vs MediumAreaSam");
                }

                float reEval = ComputeReevalCooldownSec(input.FlightDeckTimingsMultiplier);
                return new AirOpsStrikePlanDecision(
                    AirOpsStrikeKind.Sead, false, false, AirOpsCooldownTier.ScrubOrUnreachable, reEval,
                    "Dedicated SEAD-first vs MediumAreaSam (re-evaluate cluster after 120-180s)");
            }

            return Scrub("No viable standoff Missile or SEAD vs MediumAreaSam", input.FlightDeckTimingsMultiplier);
        }

        /// <summary>
        /// Domain-aware strike selection that enforces standoff-exhausted DEAD-only fallback:
        /// when standoff missiles are exhausted against an intact Medium/Heavy area-SAM screen,
        /// never downgrade to unescorted bombs — launch dedicated SEAD if viable, else scrub.
        /// </summary>
        public static AirOpsStrikePlanDecision SelectStrikePlanForDomain(
            in AirOpsStrikePlanInput input,
            AirOpsTargetDomain domain,
            bool standoffExhausted)
        {
            bool isNaval = domain == AirOpsTargetDomain.Naval;
            if (standoffExhausted && input.TargetSamTier >= AirOpsSamThreatTier.MediumAreaSam)
            {
                bool seadViable = IsSeadViable(
                    input.TargetSamTier,
                    input.TargetMaxSamRangeNm,
                    input.AiPluginActive,
                    input.HasViableArmLoadout,
                    input.MaxArmRangeNm,
                    input.AvailableSeadAircraft);

                if (seadViable)
                {
                    float reEval = ComputeReevalCooldownSec(input.FlightDeckTimingsMultiplier);
                    return new AirOpsStrikePlanDecision(
                        AirOpsStrikeKind.Sead,
                        preferSeadJamBomb: false,
                        scrubbed: false,
                        cooldownTier: AirOpsCooldownTier.ScrubOrUnreachable,
                        cooldownSeconds: reEval,
                        reason: "DEAD_ONLY_FALLBACK: standoff exhausted vs intact area-SAM");
                }

                return Scrub("Standoff exhausted and no viable SEAD vs intact area-SAM", input.FlightDeckTimingsMultiplier);
            }

            if (input.IsNavalTarget != isNaval)
            {
                var adjusted = new AirOpsStrikePlanInput(
                    input.TargetSamTier,
                    input.TargetMaxSamRangeNm,
                    input.TargetPriority,
                    isNavalTarget: isNaval,
                    hasViableBomb: input.HasViableBomb,
                    hasViableMissile: input.HasViableMissile,
                    maxMissileStandoffNm: input.MaxMissileStandoffNm,
                    hasViableArmLoadout: input.HasViableArmLoadout,
                    maxArmRangeNm: input.MaxArmRangeNm,
                    availableSeadAircraft: input.AvailableSeadAircraft,
                    aiPluginActive: input.AiPluginActive,
                    canAttachSeadAndJamSupport: input.CanAttachSeadAndJamSupport,
                    favorStandoffOnHighValue: input.FavorStandoffOnHighValue,
                    flightDeckTimingsMultiplier: input.FlightDeckTimingsMultiplier);
                return SelectStrikePlan(in adjusted);
            }

            return SelectStrikePlan(in input);
        }

        private static AirOpsStrikePlanDecision Scrub(string reason, float timingsMultiplier)
        {
            return new AirOpsStrikePlanDecision(
                AirOpsStrikeKind.None,
                preferSeadJamBomb: false,
                scrubbed: true,
                cooldownTier: AirOpsCooldownTier.ScrubOrUnreachable,
                cooldownSeconds: ComputeReevalCooldownSec(timingsMultiplier),
                reason: reason);
        }

        public static float ComputeReevalCooldownSec(float flightDeckTimingsMultiplier = 1f)
        {
            float mult = SanitizeTimingsMultiplier(flightDeckTimingsMultiplier);
            float baseSec = mult >= 10f ? ScrubCooldownMinSec : 150f;
            return Math.Clamp(baseSec, ScrubCooldownMinSec, ScrubCooldownMaxSec);
        }

        public static float ComputeClusterRadiusNm(float maxSiblingDistanceNm, int clusterSize)
        {
            if (clusterSize <= 1 || float.IsNaN(maxSiblingDistanceNm) || float.IsInfinity(maxSiblingDistanceNm) || maxSiblingDistanceNm <= 0f)
                return MinClusterRadiusNm;

            float padded = maxSiblingDistanceNm + 3.0f;
            return Math.Clamp(padded, MinClusterRadiusNm, MaxClusterRadiusNm);
        }

        public static float ComputeDynamicCooldownSec(
            AirOpsCooldownTier tier,
            float flightDeckTimingsMultiplier = 1f,
            int remainingReadyStrikeAircraft = 0,
            int plannedLaunchCount = 1)
        {
            float mult = SanitizeTimingsMultiplier(flightDeckTimingsMultiplier);
            if (tier == AirOpsCooldownTier.ScrubOrUnreachable)
                return ComputeReevalCooldownSec(mult);

            float minSec;
            float maxSec;
            if (tier == AirOpsCooldownTier.SmallOrSead)
            {
                minSec = SmallOrSeadCooldownMinSec;
                maxSec = SmallOrSeadCooldownMaxSec;
            }
            else
            {
                minSec = AlphaStrikeCooldownMinSec;
                maxSec = AlphaStrikeCooldownMaxSec;
            }

            int ready = Math.Max(0, remainingReadyStrikeAircraft);
            int launched = Math.Max(1, plannedLaunchCount);
            float readinessRatio = ready <= 0 ? 0f : Math.Clamp((float)ready / (launched * 2f), 0f, 1f);
            float baseSec = maxSec - (maxSec - minSec) * readinessRatio;

            if (mult >= 1000f)
                return minSec;
            if (mult > 1f)
            {
                float speedScale = Math.Clamp(1.0f / (float)Math.Sqrt(mult), 0.35f, 1.0f);
                baseSec = Math.Max(minSec, baseSec * speedScale);
            }

            return Math.Clamp(baseSec, minSec, maxSec);
        }

        public static float SanitizeTimingsMultiplier(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier) || multiplier <= 0f)
                return 1f;
            return multiplier;
        }

        /// <summary>
        /// Sizes an ATO-planned ASuW missile strike wing realistically (4-8 missile-carriers
        /// against Medium/Heavy area-SAM clusters or carriers/capital ships) instead of vanilla's
        /// 1 jet/ship (+1 if >4000 t) 2-ship trickle, while conserving AShMs against light targets
        /// and respecting available airframes.
        /// </summary>
        public static int ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier samTier,
            int targetVesselCount,
            bool hasCarrierOrCapitalTarget,
            int vanillaRequestedCount,
            int availableMissileAircraft,
            int mainWingCount,
            int maxVehiclesCap)
        {
            int vessels = Math.Max(1, targetVesselCount);
            int vanilla = Math.Max(1, vanillaRequestedCount);
            int wings = Math.Max(1, mainWingCount);
            int cap = Math.Clamp(maxVehiclesCap, 1, 36);

            int packageDesired;
            if (samTier == AirOpsSamThreatTier.HeavyAreaSam)
                packageDesired = (vessels >= 3 || hasCarrierOrCapitalTarget) ? 8 : 6;
            else if (samTier == AirOpsSamThreatTier.MediumAreaSam)
                packageDesired = (vessels >= 3 || hasCarrierOrCapitalTarget) ? 6 : 4;
            else if (hasCarrierOrCapitalTarget)
                packageDesired = 4;
            else
                packageDesired = vanilla;

            int perWingDesired = (packageDesired + wings - 1) / wings;
            bool highThreatOrCapital = samTier >= AirOpsSamThreatTier.MediumAreaSam || hasCarrierOrCapitalTarget;
            if (highThreatOrCapital && packageDesired >= 4 && perWingDesired < 4)
                perWingDesired = 4;

            int desired = vanilla > 8
                ? Math.Max(vanilla, perWingDesired)
                : Math.Min(8, perWingDesired);

            if (availableMissileAircraft > 0)
                desired = Math.Min(desired, availableMissileAircraft);

            return Math.Clamp(desired, 1, cap);
        }
    }
}
