using System;

namespace SPEAR.Core
{
    public enum AirOpsFlightProfileMode
    {
        StandoffHigh = 0,
        PenetratingHiLoLoHi = 1
    }

    public readonly struct AirOpsIngressProfileInput
    {
        public readonly AirOpsStrikeKind StrikeKind;
        public readonly float DistanceToTargetNm;
        public readonly float MaxRelevantWeaponRangeNm;
        public readonly float TargetAreaSamRangeNm;
        public readonly bool HasKnownSamThreat;
        public readonly float ClearanceOutsideNearestSamNm;
        public readonly float CruiseAltitudeFt;
        public readonly float LowPenetrationAltitudeFt;
        public readonly float WeaponMinLaunchAltFt;
        public readonly float WeaponMaxLaunchAltFt;
        public readonly float WeaponTypicalFiringAltFt;

        public AirOpsIngressProfileInput(
            AirOpsStrikeKind strikeKind,
            float distanceToTargetNm,
            float maxRelevantWeaponRangeNm,
            float targetAreaSamRangeNm,
            bool hasKnownSamThreat,
            float clearanceOutsideNearestSamNm,
            float cruiseAltitudeFt,
            float lowPenetrationAltitudeFt = AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
            float weaponMinLaunchAltFt = 0f,
            float weaponMaxLaunchAltFt = 0f,
            float weaponTypicalFiringAltFt = -1f)
        {
            StrikeKind = strikeKind;
            DistanceToTargetNm = distanceToTargetNm;
            MaxRelevantWeaponRangeNm = maxRelevantWeaponRangeNm;
            TargetAreaSamRangeNm = targetAreaSamRangeNm;
            HasKnownSamThreat = hasKnownSamThreat;
            ClearanceOutsideNearestSamNm = clearanceOutsideNearestSamNm;
            CruiseAltitudeFt = cruiseAltitudeFt;
            LowPenetrationAltitudeFt = lowPenetrationAltitudeFt;
            WeaponMinLaunchAltFt = weaponMinLaunchAltFt;
            WeaponMaxLaunchAltFt = weaponMaxLaunchAltFt;
            WeaponTypicalFiringAltFt = weaponTypicalFiringAltFt;
        }
    }

    public readonly struct AirOpsEgressProfileInput
    {
        public readonly bool HasKnownSamThreat;
        public readonly float ClearanceOutsideNearestSamNm;
        public readonly float CurrentAltitudeFt;
        public readonly float CruiseAltitudeFt;
        public readonly float LowPenetrationAltitudeFt;
        public readonly float ClearanceBufferNm;
        public readonly bool IsLowFuel;
        public readonly bool HomeBaseInsideThreat;
        public readonly float DistanceToNearestThreatNm;

        public bool IsLowCurrently => CurrentAltitudeFt < 5000f;

        public AirOpsEgressProfileInput(
            bool hasKnownSamThreat,
            float clearanceOutsideNearestSamNm,
            float currentAltitudeFt,
            float cruiseAltitudeFt,
            float lowPenetrationAltitudeFt = AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt,
            float clearanceBufferNm = AirOpsFlightProfileMath.DefaultEgressClearanceBufferNm,
            bool isLowFuel = false,
            bool homeBaseInsideThreat = false,
            float distanceToNearestThreatNm = 0f)
        {
            HasKnownSamThreat = hasKnownSamThreat;
            ClearanceOutsideNearestSamNm = clearanceOutsideNearestSamNm;
            CurrentAltitudeFt = currentAltitudeFt;
            CruiseAltitudeFt = cruiseAltitudeFt;
            LowPenetrationAltitudeFt = lowPenetrationAltitudeFt;
            ClearanceBufferNm = clearanceBufferNm;
            IsLowFuel = isLowFuel;
            HomeBaseInsideThreat = homeBaseInsideThreat;
            DistanceToNearestThreatNm = distanceToNearestThreatNm;
        }
    }

    /// <summary>
    /// Threat-based Hi-Lo-Lo-Hi ingress/egress altitude profile math (zero-GC, FoW-safe).
    /// Aircraft cruise high at fuel-optimal altitude outside the known enemy SAM envelope.
    /// Penetrating strikers descend low just outside the SAM edge to break shipboard
    /// fire-control/illuminator horizon (note: low altitude does not hide from enemy AEW
    /// such as E-2C). True standoff missiles and SEAD stay high near cruise/typical firing
    /// altitude without diving.
    /// </summary>
    public static class AirOpsFlightProfileMath
    {
        public const float DefaultCruiseAltitudeFt = 25000f;
        public const float DefaultLowPenetrationAltitudeFt = 200f;
        public const float DefaultEgressClearanceBufferNm = 5f;
        public const float DefaultMaxLowEgressDistFromThreatNm = 60f;
        public const float MinDescentLeadNm = 10f;
        public const float MaxDescentLeadNm = 24f;
        public const float StandoffHighMinLaunchAltThresholdFt = 5000f;
        public const float StandoffRangeRatioThreshold = 1.0f;
        public const float StandoffGlideBombMinRangeNm = 15f;
        public const float LongRangeStandoffMinRangeNm = 60f;
        public const float LongRangeStandoffTypicalAltThresholdFt = 10000f;
        public const float LongRangeCruiseHoldBufferNm = 30f;

        public static AirOpsFlightProfileMode ClassifyProfileMode(
            AirOpsStrikeKind strikeKind,
            float maxRelevantWeaponRangeNm,
            float targetAreaSamRangeNm,
            float weaponMinLaunchAltFt,
            float weaponMaxLaunchAltFt = 0f,
            float weaponTypicalFiringAltFt = -1f)
        {
            if (strikeKind == AirOpsStrikeKind.Sead)
                return AirOpsFlightProfileMode.StandoffHigh;

            float wepNm = SanitizeNonNegative(maxRelevantWeaponRangeNm);
            float samNm = SanitizeNonNegative(targetAreaSamRangeNm);

            if (strikeKind == AirOpsStrikeKind.Bomb)
            {
                // Standoff glide bombs (JSOW/JDAM-ER/SDB) whose launch range clears the SAM bubble
                // stay high instead of forcing a 200 ft penetration; dumb/short-range bombs stay low.
                if (wepNm >= StandoffGlideBombMinRangeNm)
                {
                    if (samNm > 0f && wepNm >= samNm * StandoffRangeRatioThreshold)
                        return AirOpsFlightProfileMode.StandoffHigh;
                    if (samNm <= 0f && wepNm >= 40f)
                        return AirOpsFlightProfileMode.StandoffHigh;
                }
                return AirOpsFlightProfileMode.PenetratingHiLoLoHi;
            }

            if (strikeKind == AirOpsStrikeKind.Missile)
            {
                float minAltFt = SanitizeNonNegative(weaponMinLaunchAltFt);
                float maxAltFt = SanitizeNonNegative(weaponMaxLaunchAltFt);
                float typicalAltFt = IsFinite(weaponTypicalFiringAltFt) && weaponTypicalFiringAltFt > 0f
                    ? weaponTypicalFiringAltFt
                    : -1f;

                if (minAltFt >= StandoffHighMinLaunchAltThresholdFt)
                    return AirOpsFlightProfileMode.StandoffHigh;

                if (samNm > 0f && wepNm >= samNm * StandoffRangeRatioThreshold)
                    return AirOpsFlightProfileMode.StandoffHigh;

                if (samNm <= 0f && wepNm >= 40f)
                    return AirOpsFlightProfileMode.StandoffHigh;

                // Long-range standoff cruise missiles (e.g., JSM 150 nmi, TypicalFiringAlt=30,000 ft,
                // MaxLaunchAlt=60,000 ft) launch from high/medium altitude even against ultra-long-range
                // SAM umbrellas rather than dashing at 350 ft sea level into fuel starvation.
                if (wepNm >= LongRangeStandoffMinRangeNm &&
                    typicalAltFt >= LongRangeStandoffTypicalAltThresholdFt &&
                    (maxAltFt <= 0f || maxAltFt >= typicalAltFt))
                {
                    return AirOpsFlightProfileMode.StandoffHigh;
                }
            }

            return AirOpsFlightProfileMode.PenetratingHiLoLoHi;
        }

        public static float ComputeDescentLeadNm(float cruiseAltFt, float lowAltFt)
        {
            float cruise = SanitizeNonNegative(cruiseAltFt);
            float low = SanitizeNonNegative(lowAltFt);
            float delta = Math.Max(0f, cruise - low);
            return Math.Clamp(delta / 1500f + 5f, MinDescentLeadNm, MaxDescentLeadNm);
        }

        public static float ComputeWeaponSafeLaunchAltFt(
            float desiredAltFt,
            float minLaunchAltFt,
            float maxLaunchAltFt,
            float typicalFiringAltFt,
            bool preferHigh)
        {
            float alt = IsFinite(desiredAltFt) && desiredAltFt > 0f ? desiredAltFt : DefaultCruiseAltitudeFt;
            float minAlt = SanitizeNonNegative(minLaunchAltFt);
            float maxAlt = SanitizeNonNegative(maxLaunchAltFt);
            float typicalAlt = IsFinite(typicalFiringAltFt) && typicalFiringAltFt > 0f ? typicalFiringAltFt : -1f;

            if (preferHigh && typicalAlt > 0f)
            {
                if (maxAlt > 0f && typicalAlt < maxAlt)
                    alt = Math.Max(alt, Math.Min(typicalAlt, maxAlt));
                else if (typicalAlt < alt)
                    alt = typicalAlt;
            }

            if (maxAlt > 0f && maxAlt > minAlt)
            {
                float band = maxAlt - minAlt;
                float margin = (preferHigh || band > 2000f) ? Math.Min(500f, band * 0.20f) : Math.Min(150f, band * 0.20f);
                float safeMin = minAlt + margin;
                float safeMax = maxAlt - margin;
                if (safeMin > safeMax)
                {
                    safeMin = minAlt;
                    safeMax = maxAlt;
                }
                alt = Math.Clamp(alt, safeMin, safeMax);
            }
            else if (minAlt > 0f)
            {
                float margin = preferHigh ? 500f : 150f;
                alt = Math.Max(alt, minAlt + margin);
            }

            return Math.Max(50f, alt);
        }

        public static float ComputeIngressAltitudeFt(
            in AirOpsIngressProfileInput input,
            out AirOpsFlightProfileMode mode)
        {
            float cruiseAltFt = IsFinite(input.CruiseAltitudeFt) && input.CruiseAltitudeFt >= 1000f
                ? input.CruiseAltitudeFt
                : DefaultCruiseAltitudeFt;
            float lowAltFt = IsFinite(input.LowPenetrationAltitudeFt) && input.LowPenetrationAltitudeFt >= 50f
                ? input.LowPenetrationAltitudeFt
                : DefaultLowPenetrationAltitudeFt;
            float distNm = SanitizeNonNegative(input.DistanceToTargetNm);
            float wepNm = SanitizeNonNegative(input.MaxRelevantWeaponRangeNm);
            float samNm = SanitizeNonNegative(input.TargetAreaSamRangeNm);

            mode = ClassifyProfileMode(
                input.StrikeKind,
                wepNm,
                samNm,
                input.WeaponMinLaunchAltFt,
                input.WeaponMaxLaunchAltFt,
                input.WeaponTypicalFiringAltFt);
            if (mode == AirOpsFlightProfileMode.StandoffHigh)
            {
                float safeLaunchAltFt = ComputeWeaponSafeLaunchAltFt(
                    cruiseAltFt,
                    input.WeaponMinLaunchAltFt,
                    input.WeaponMaxLaunchAltFt,
                    input.WeaponTypicalFiringAltFt,
                    preferHigh: true);

                // If a standoff weapon has a low MaxLaunchAltitude (e.g. sea-skimming launch ceiling),
                // cruise fuel-optimally high while outside the release corridor and descend only near release.
                if (safeLaunchAltFt < cruiseAltFt - 1000f)
                {
                    float descendStartNm = wepNm + ComputeDescentLeadNm(cruiseAltFt, safeLaunchAltFt);
                    if (distNm > descendStartNm)
                        return cruiseAltFt;
                }

                return safeLaunchAltFt;
            }

            // Penetrating Hi-Lo-Lo-Hi profile: raise low floor inside weapon release envelope
            // so missiles with a minimum launch altitude (e.g., Kh-29T 650 ft) fire reliably.
            float penLowFt = lowAltFt;
            if (input.StrikeKind == AirOpsStrikeKind.Missile && distNm <= wepNm + 6f)
            {
                float minAlt = SanitizeNonNegative(input.WeaponMinLaunchAltFt);
                float maxAlt = SanitizeNonNegative(input.WeaponMaxLaunchAltFt);
                penLowFt = Math.Max(penLowFt, minAlt + 150f);
                if (maxAlt > 0f)
                {
                    float upper = Math.Max(50f, maxAlt - 200f);
                    if (penLowFt > upper)
                        penLowFt = upper;
                }
            }

            if (input.HasKnownSamThreat)
            {
                // Long-range missiles without explicit TypicalFiringAlt (e.g., AGM-84N 118 nmi vs
                // 265 nmi HHQ-9C) must not dive to 200-350 ft 100+ nmi before weapon release.
                if (input.StrikeKind == AirOpsStrikeKind.Missile &&
                    wepNm >= LongRangeStandoffMinRangeNm &&
                    distNm > wepNm + LongRangeCruiseHoldBufferNm)
                {
                    return cruiseAltFt;
                }

                float clearance = IsFinite(input.ClearanceOutsideNearestSamNm) ? input.ClearanceOutsideNearestSamNm : 0f;
                float descentLeadNm = ComputeDescentLeadNm(cruiseAltFt, penLowFt);
                return clearance > descentLeadNm ? cruiseAltFt : penLowFt;
            }

            // No known SAM threat: stay fuel-optimal high until approach range.
            float approachNm = Math.Max(25f, wepNm + 15f);
            if (distNm > approachNm)
                return cruiseAltFt;

            if (input.StrikeKind == AirOpsStrikeKind.Bomb)
                return penLowFt;

            return ComputeWeaponSafeLaunchAltFt(
                cruiseAltFt,
                input.WeaponMinLaunchAltFt,
                input.WeaponMaxLaunchAltFt,
                input.WeaponTypicalFiringAltFt,
                preferHigh: false);
        }

        public static float ComputeEgressAltitudeFt(
            in AirOpsEgressProfileInput input,
            out bool shouldClimbToCruise)
        {
            float cruiseAltFt = IsFinite(input.CruiseAltitudeFt) && input.CruiseAltitudeFt >= 1000f
                ? input.CruiseAltitudeFt
                : DefaultCruiseAltitudeFt;
            float lowAltFt = IsFinite(input.LowPenetrationAltitudeFt) && input.LowPenetrationAltitudeFt >= 50f
                ? input.LowPenetrationAltitudeFt
                : DefaultLowPenetrationAltitudeFt;
            float bufferNm = IsFinite(input.ClearanceBufferNm) && input.ClearanceBufferNm >= 0f
                ? input.ClearanceBufferNm
                : DefaultEgressClearanceBufferNm;

            if (!input.IsLowCurrently)
            {
                shouldClimbToCruise = true;
                return cruiseAltFt;
            }

            // Never pin a Bingo / low-fuel RTB aircraft at 200 ft burning 3-6x cruise fuel.
            if (input.IsLowFuel)
            {
                shouldClimbToCruise = true;
                return cruiseAltFt;
            }

            if (input.HasKnownSamThreat)
            {
                float clearance = IsFinite(input.ClearanceOutsideNearestSamNm) ? input.ClearanceOutsideNearestSamNm : 0f;
                if (clearance < bufferNm)
                {
                    // When an ultra-long-range SAM (e.g., 265 nmi HHQ-9C) covers home base itself,
                    // climb back to fuel-efficient cruise once past close shipboard engagement range
                    // instead of crawling 200+ nmi back to the carrier on the deck.
                    if (input.HomeBaseInsideThreat &&
                        IsFinite(input.DistanceToNearestThreatNm) &&
                        input.DistanceToNearestThreatNm >= DefaultMaxLowEgressDistFromThreatNm)
                    {
                        shouldClimbToCruise = true;
                        return cruiseAltFt;
                    }

                    shouldClimbToCruise = false;
                    return lowAltFt;
                }
            }

            shouldClimbToCruise = true;
            return cruiseAltFt;
        }

        private static float SanitizeNonNegative(float value)
        {
            return (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) ? 0f : value;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
