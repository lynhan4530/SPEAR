using System;

namespace SPEAR.Core
{
    public readonly struct AirOpsReachInput
    {
        public readonly float TargetDistanceNm;
        public readonly float OrganicCombatRadiusNm;
        public readonly float StandoffWeaponNm;
        public readonly float TacticalMargin;
        public readonly bool ReceiverCanRefuel;
        public readonly bool AirborneTankerAvailable;
        public readonly bool EmbarkedTankerAvailable;
        public readonly float UsableTankerOffloadKg;
        public readonly float CruiseFuelKgPerNm;
        public readonly int PackageCount;
        public readonly float OneWayOrganicReachNm;
        public readonly float MaxTankerMultiplier;
        public readonly float RendezvousOverheadFraction;

        public AirOpsReachInput(
            float targetDistanceNm,
            float organicCombatRadiusNm,
            float standoffWeaponNm,
            bool receiverCanRefuel = false,
            bool airborneTankerAvailable = false,
            bool embarkedTankerAvailable = false,
            float usableTankerOffloadKg = 0f,
            float cruiseFuelKgPerNm = 0f,
            int packageCount = 1,
            float oneWayOrganicReachNm = 0f,
            float tacticalMargin = AirOpsReachMath.DefaultTacticalMarshalMargin,
            float maxTankerMultiplier = AirOpsReachMath.MaxSingleLegTankerMultiplier,
            float rendezvousOverheadFraction = AirOpsReachMath.DefaultRendezvousOverheadFraction)
        {
            TargetDistanceNm = targetDistanceNm;
            OrganicCombatRadiusNm = organicCombatRadiusNm;
            StandoffWeaponNm = standoffWeaponNm;
            TacticalMargin = tacticalMargin;
            ReceiverCanRefuel = receiverCanRefuel;
            AirborneTankerAvailable = airborneTankerAvailable;
            EmbarkedTankerAvailable = embarkedTankerAvailable;
            UsableTankerOffloadKg = usableTankerOffloadKg;
            CruiseFuelKgPerNm = cruiseFuelKgPerNm;
            PackageCount = packageCount;
            OneWayOrganicReachNm = oneWayOrganicReachNm;
            MaxTankerMultiplier = maxTankerMultiplier;
            RendezvousOverheadFraction = rendezvousOverheadFraction;
        }
    }

    public readonly struct AirOpsReachResult
    {
        public readonly bool IsReachable;
        public readonly bool RequiresTanker;
        public readonly bool NeedsEmbarkedTankerLaunch;
        public readonly float OrganicCombatRadiusNm;
        public readonly float UsableCombatRadiusNm;
        public readonly float StandoffWeaponNm;
        public readonly float OrganicStrikeReachNm;
        public readonly float TankerExtensionNm;
        public readonly float EffectiveReachNm;
        public readonly float TargetDistanceNm;

        public AirOpsReachResult(
            bool isReachable,
            bool requiresTanker,
            bool needsEmbarkedTankerLaunch,
            float organicCombatRadiusNm,
            float usableCombatRadiusNm,
            float standoffWeaponNm,
            float organicStrikeReachNm,
            float tankerExtensionNm,
            float effectiveReachNm,
            float targetDistanceNm)
        {
            IsReachable = isReachable;
            RequiresTanker = requiresTanker;
            NeedsEmbarkedTankerLaunch = needsEmbarkedTankerLaunch;
            OrganicCombatRadiusNm = organicCombatRadiusNm;
            UsableCombatRadiusNm = usableCombatRadiusNm;
            StandoffWeaponNm = standoffWeaponNm;
            OrganicStrikeReachNm = organicStrikeReachNm;
            TankerExtensionNm = tankerExtensionNm;
            EffectiveReachNm = effectiveReachNm;
            TargetDistanceNm = targetDistanceNm;
        }
    }

    /// <summary>
    /// Pure reach math combining native unrefueled combat radius, tactical/marshaling reserve
    /// margin, standoff weapon reach, and bounded single-leg egress tanker extension.
    /// </summary>
    public static class AirOpsReachMath
    {
        public const float UnityPerNmi = 27.559496f;
        public const float NmiPerUnity = 0.036285132f;
        public const float KmToNmi = 0.5399568f;
        public const float NmiToKm = 1.852f;
        public const float DefaultTacticalMarshalMargin = 0.85f;
        public const float MaxSingleLegTankerMultiplier = 1.55f;
        public const float DefaultRendezvousOverheadFraction = 0.08f;

        public static float SanitizePositive(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                return 0f;
            return value;
        }

        public static float ComputeUsableCombatRadiusNm(
            float organicCombatRadiusNm,
            float tacticalMargin = DefaultTacticalMarshalMargin)
        {
            float organic = SanitizePositive(organicCombatRadiusNm);
            if (organic <= 0f)
                return 0f;

            float margin = (float.IsNaN(tacticalMargin) || float.IsInfinity(tacticalMargin))
                ? DefaultTacticalMarshalMargin
                : Math.Clamp(tacticalMargin, 0.50f, 1.0f);

            return organic * margin;
        }

        public static float ComputeSingleLegTankerBonusNm(
            float usableCombatRadiusNm,
            float usableTankerOffloadKg,
            float cruiseFuelKgPerNm,
            int packageCount,
            float maxTankerMultiplier = MaxSingleLegTankerMultiplier,
            float rendezvousOverheadFraction = DefaultRendezvousOverheadFraction)
        {
            float usableRadius = SanitizePositive(usableCombatRadiusNm);
            float offloadKg = SanitizePositive(usableTankerOffloadKg);
            float burnPerNm = SanitizePositive(cruiseFuelKgPerNm);
            if (usableRadius <= 0f || offloadKg <= 0f || burnPerNm <= 0f || packageCount < 1)
                return 0f;

            float multiplier = (float.IsNaN(maxTankerMultiplier) || float.IsInfinity(maxTankerMultiplier))
                ? MaxSingleLegTankerMultiplier
                : Math.Clamp(maxTankerMultiplier, 1.0f, MaxSingleLegTankerMultiplier);

            float overhead = (float.IsNaN(rendezvousOverheadFraction) || float.IsInfinity(rendezvousOverheadFraction) || rendezvousOverheadFraction < 0f)
                ? DefaultRendezvousOverheadFraction
                : Math.Min(rendezvousOverheadFraction, 0.50f);

            float maxBonusByCap = usableRadius * (multiplier - 1.0f);
            float effectiveRoundTripFuelPerNm = 2.0f * burnPerNm * (1.0f + overhead) * packageCount;
            if (effectiveRoundTripFuelPerNm <= 0f || float.IsInfinity(effectiveRoundTripFuelPerNm))
                return 0f;

            float bonusByFuel = offloadKg / effectiveRoundTripFuelPerNm;
            if (float.IsNaN(bonusByFuel) || float.IsInfinity(bonusByFuel) || bonusByFuel <= 0f)
                return 0f;

            return Math.Min(maxBonusByCap, bonusByFuel);
        }

        public static AirOpsReachResult EvaluateStrikeReach(in AirOpsReachInput input)
        {
            float targetNm = SanitizePositive(input.TargetDistanceNm);
            if (float.IsNaN(input.TargetDistanceNm) || float.IsInfinity(input.TargetDistanceNm) || input.TargetDistanceNm < 0f)
            {
                return new AirOpsReachResult(false, false, false, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            }

            float organicNm = SanitizePositive(input.OrganicCombatRadiusNm);
            float usableNm = ComputeUsableCombatRadiusNm(organicNm, input.TacticalMargin);
            float standoffNm = SanitizePositive(input.StandoffWeaponNm);
            float organicStrikeReachNm = usableNm + standoffNm;

            if (organicNm <= 0f && standoffNm <= 0f)
            {
                return new AirOpsReachResult(false, false, false, 0f, 0f, 0f, 0f, 0f, 0f, targetNm);
            }

            if (targetNm <= organicStrikeReachNm)
            {
                return new AirOpsReachResult(
                    isReachable: true,
                    requiresTanker: false,
                    needsEmbarkedTankerLaunch: false,
                    organicCombatRadiusNm: organicNm,
                    usableCombatRadiusNm: usableNm,
                    standoffWeaponNm: standoffNm,
                    organicStrikeReachNm: organicStrikeReachNm,
                    tankerExtensionNm: 0f,
                    effectiveReachNm: organicStrikeReachNm,
                    targetDistanceNm: targetNm);
            }

            bool hasTanker = input.AirborneTankerAvailable || input.EmbarkedTankerAvailable;
            if (!input.ReceiverCanRefuel || !hasTanker || usableNm <= 0f)
            {
                return new AirOpsReachResult(
                    isReachable: false,
                    requiresTanker: false,
                    needsEmbarkedTankerLaunch: false,
                    organicCombatRadiusNm: organicNm,
                    usableCombatRadiusNm: usableNm,
                    standoffWeaponNm: standoffNm,
                    organicStrikeReachNm: organicStrikeReachNm,
                    tankerExtensionNm: 0f,
                    effectiveReachNm: organicStrikeReachNm,
                    targetDistanceNm: targetNm);
            }

            float bonusNm = ComputeSingleLegTankerBonusNm(
                usableNm,
                input.UsableTankerOffloadKg,
                input.CruiseFuelKgPerNm,
                input.PackageCount,
                input.MaxTankerMultiplier,
                input.RendezvousOverheadFraction);

            float maxMultiplier = (float.IsNaN(input.MaxTankerMultiplier) || float.IsInfinity(input.MaxTankerMultiplier))
                ? MaxSingleLegTankerMultiplier
                : Math.Clamp(input.MaxTankerMultiplier, 1.0f, MaxSingleLegTankerMultiplier);

            float oneWayOrganicNm = SanitizePositive(input.OneWayOrganicReachNm);
            if (oneWayOrganicNm <= 0f)
                oneWayOrganicNm = usableNm * maxMultiplier;

            float requiredFlyDistanceNm = Math.Max(0f, targetNm - standoffNm);
            float effectiveReachNm = Math.Min(organicStrikeReachNm + bonusNm, oneWayOrganicNm + standoffNm);
            bool reachable = bonusNm > 0f && requiredFlyDistanceNm <= oneWayOrganicNm && targetNm <= effectiveReachNm;

            return new AirOpsReachResult(
                isReachable: reachable,
                requiresTanker: reachable,
                needsEmbarkedTankerLaunch: reachable && !input.AirborneTankerAvailable && input.EmbarkedTankerAvailable,
                organicCombatRadiusNm: organicNm,
                usableCombatRadiusNm: usableNm,
                standoffWeaponNm: standoffNm,
                organicStrikeReachNm: organicStrikeReachNm,
                tankerExtensionNm: Math.Max(0f, effectiveReachNm - organicStrikeReachNm),
                effectiveReachNm: effectiveReachNm,
                targetDistanceNm: targetNm);
        }
    }
}
