using System;

namespace SPEAR.Core
{
    public enum SeadAction
    {
        LoiterHold = 0,
        EngageStandoff = 1,
        PullBackOutsideWez = 2,
        RetreatWinchester = 3,
        RetreatBingo = 4,
        RetreatLoiterExpired = 5
    }

    public readonly struct SeadLoiterDecision
    {
        public readonly SeadAction Action;
        public readonly float DesiredStandoffNm;
        public readonly bool ShouldFireArm;

        public SeadLoiterDecision(SeadAction action, float desiredStandoffNm, bool shouldFireArm)
        {
            Action = action;
            DesiredStandoffNm = desiredStandoffNm;
            ShouldFireArm = shouldFireArm;
        }
    }

    public readonly struct EwAxisAssignment
    {
        public readonly int AxisIndex;
        public readonly int AxisCount;
        public readonly bool KeepPairedFormation;
        public readonly float BearingFromTargetDeg;

        public EwAxisAssignment(int axisIndex, int axisCount, bool keepPairedFormation, float bearingFromTargetDeg)
        {
            AxisIndex = axisIndex;
            AxisCount = axisCount;
            KeepPairedFormation = keepPairedFormation;
            BearingFromTargetDeg = bearingFromTargetDeg;
        }
    }

    /// <summary>
    /// Pure, zero-allocation math for standoff SEAD tactics, strike fighter escort sizing
    /// and screening geometry, standoff jammer arc spacing, line-circle intersection fixes,
    /// TMA uncertainty evaluation, offset AEW stationing, and AI tanker refueling triggers.
    /// </summary>
    public static class AiSupportAndStrikeMath
    {
        public const double DefaultSeadMaxLoiterSec = 300.0;
        public const float DefaultSeadStandoffBufferNm = 4.0f;
        public const float MinSeadStandoffNm = 18.0f;
        public const float DefaultSeadArmFireRangeFactor = 0.92f;
        public const float DefaultSeadArmDesiredRangeFactor = 0.85f;
        public const float DefaultMarginalArmPressInFactor = 0.88f;
        public const float DefaultSeadWezPullbackHysteresisNm = 2.0f;

        public const float DefaultJammerArcWideDeg = 120.0f;
        public const float DefaultJammerArcPairDeg = 60.0f;
        public const float MinJammerArcDeg = 10.0f;
        public const float MaxJammerArcDeg = 160.0f;

        public const float DefaultEwCollinearHalfSpanDeg = 35.0f;
        public const float MinEwAxisSeparationDeg = 30.0f;
        public const float MaxEwAxisSeparationDeg = 140.0f;
        public const float DefaultEwRacetrackWezBufferNm = DefaultSeadStandoffBufferNm;
        public const float DefaultEwRacetrackMaxCenterDriftNm = 12.0f;
        public const float DefaultEwRacetrackMaxBearingDriftDeg = 18.0f;

        public const float MetersToNmiFactor = 0.0005399568f;
        public const float DefaultTmaUncertaintyThresholdNm = 20.0f;
        public const float DefaultTmaSigmaMultiplier = 4.0f;

        public const float DefaultAewOffsetAngleDeg = 155.0f;
        public const float DefaultAewCapRadiusFraction = 0.30f;
        public const float MinAewOffsetRangeNm = 18.0f;
        public const float MaxAewOffsetRangeNm = 40.0f;

        public const float DefaultTankerCapRadiusFraction = 0.25f;
        public const float MinTankerOrbitRangeNm = 15.0f;
        public const float MaxTankerOrbitRangeNm = 35.0f;
        public const float DefaultPreBingoMarginFraction = 0.22f;
        public const float MinPreBingoMarginFraction = 0.20f;
        public const float MaxPreBingoMarginFraction = 0.25f;

        public const float DefaultEscortInterceptRangeNm = 45.0f;

        /// <summary>
        /// Evaluates whether an emitter radar is actively radiating and eligible for honest ESM/RWR targeting.
        /// Never returns true for silent, inoperable, or destroyed radars.
        /// </summary>
        public static bool IsActivelyEmittingSamOrFcr(
            bool radarIsOn,
            bool isInoperable,
            bool isDestroyed,
            bool isTargetingOrFcr,
            bool hasSamRole)
        {
            if (!radarIsOn || isInoperable || isDestroyed)
                return false;

            return isTargetingOrFcr || hasSamRole;
        }

        /// <summary>
        /// Dual-role EW+ARM aircraft (e.g. EA-18G Growler, EA-6B SEADAdvanced) remain mission-capable
        /// after expending ARMs as long as an operable offensive/universal jamming pod remains.
        /// Pure SEAD aircraft without offensive jamming pods Winchester immediately at 0 ARMs.
        /// </summary>
        public static bool ShouldRetreatFromSeadWinchester(
            bool hasArmsRemaining,
            bool hasOperableOffensiveJammer)
        {
            return !hasArmsRemaining && !hasOperableOffensiveJammer;
        }

        /// <summary>
        /// Computes honest standoff SEAD action and bounded desired standoff range.
        /// Capped by Winchester (0 ARMs and no operable offensive jammer), Bingo/low fuel,
        /// and bounded loiter duration.
        /// </summary>
        public static SeadLoiterDecision ComputeSeadLoiterDecision(
            double elapsedLoiterSec,
            double maxLoiterSec,
            bool hasArmsRemaining,
            bool isBingoOrLowFuel,
            bool hasEmittingTarget,
            float distToEmitterNm,
            float estSamWezNm,
            float armMaxRangeNm,
            bool hasOperableOffensiveJammer = false)
        {
            if (ShouldRetreatFromSeadWinchester(hasArmsRemaining, hasOperableOffensiveJammer))
                return new SeadLoiterDecision(SeadAction.RetreatWinchester, 0f, false);

            if (isBingoOrLowFuel)
                return new SeadLoiterDecision(SeadAction.RetreatBingo, 0f, false);

            double safeMaxLoiter = (!double.IsNaN(maxLoiterSec) && !double.IsInfinity(maxLoiterSec) && maxLoiterSec > 0.0)
                ? maxLoiterSec
                : DefaultSeadMaxLoiterSec;
            double safeElapsed = (!double.IsNaN(elapsedLoiterSec) && !double.IsInfinity(elapsedLoiterSec) && elapsedLoiterSec >= 0.0)
                ? elapsedLoiterSec
                : 0.0;

            if (safeElapsed >= safeMaxLoiter)
                return new SeadLoiterDecision(SeadAction.RetreatLoiterExpired, 0f, false);

            float safeWez = (float.IsFinite(estSamWezNm) && estSamWezNm > 0f)
                ? Clamp(estSamWezNm, AiSignatureAndDefenseMath.MinStandoffWezNm, AiSignatureAndDefenseMath.MaxStandoffWezNm)
                : AiSignatureAndDefenseMath.DefaultShipWezFallbackNm;
            float safeFloorNm = MathF.Max(safeWez + DefaultSeadStandoffBufferNm, MinSeadStandoffNm);
            float safeArmMax = (float.IsFinite(armMaxRangeNm) && armMaxRangeNm > 0f) ? armMaxRangeNm : 0f;

            // Out of ARMs but retaining operable offensive jammer (Growler/Prowler): hold safe standoff EW orbit.
            if (!hasArmsRemaining && hasOperableOffensiveJammer)
            {
                float ewStandoff = safeFloorNm + 6.0f;
                float safeDistEw = (float.IsFinite(distToEmitterNm) && distToEmitterNm >= 0f) ? distToEmitterNm : ewStandoff;
                if (hasEmittingTarget && safeDistEw < safeFloorNm - DefaultSeadWezPullbackHysteresisNm)
                    return new SeadLoiterDecision(SeadAction.PullBackOutsideWez, ewStandoff, false);
                return new SeadLoiterDecision(SeadAction.LoiterHold, ewStandoff, false);
            }

            bool isMarginalViableArm = safeArmMax > 0f &&
                                       safeArmMax < safeFloorNm &&
                                       safeArmMax >= safeWez * AirOpsStrikePlanMath.MinArmStandoffRatioForHeavySam;
            float desiredStandoffNm;
            if (safeArmMax >= safeFloorNm)
            {
                float maxLaunchStandoff = safeArmMax * DefaultSeadArmFireRangeFactor;
                float nominal = safeArmMax * DefaultSeadArmDesiredRangeFactor;
                desiredStandoffNm = Clamp(nominal, safeFloorNm, MathF.Max(safeFloorNm, maxLaunchStandoff));
            }
            else if (isMarginalViableArm)
            {
                // Viable marginal ARM (e.g. 86 nmi Kh-58 vs 90 nmi SM-2): press in to outer ARM envelope to fire, then shoot-and-scoot egress.
                desiredStandoffNm = safeArmMax * DefaultMarginalArmPressInFactor;
            }
            else if (safeArmMax > 0f)
            {
                // Severely outranged by threat SAM: hold outside WEZ, never loiter inside lethal SAM envelope.
                desiredStandoffNm = safeFloorNm + 4.0f;
            }
            else
            {
                desiredStandoffNm = safeFloorNm + 4.0f;
            }

            if (!hasEmittingTarget)
                return new SeadLoiterDecision(SeadAction.LoiterHold, MathF.Max(desiredStandoffNm, safeFloorNm), false);

            float safeDist = (float.IsFinite(distToEmitterNm) && distToEmitterNm >= 0f)
                ? distToEmitterNm
                : desiredStandoffNm + 10.0f;

            // If inside estimated SAM WEZ and ARM cannot launch beyond WEZ safely, still take best shot if in ARM range while egressing.
            bool inArmEnvelope = safeArmMax > 0f && safeDist <= safeArmMax * 0.98f;
            if (isMarginalViableArm && !inArmEnvelope)
            {
                // Close from flank/entry offset into the outer ARM launch envelope rather than timing out outside range.
                return new SeadLoiterDecision(SeadAction.EngageStandoff, desiredStandoffNm, false);
            }

            if (safeDist < safeFloorNm - DefaultSeadWezPullbackHysteresisNm)
                return new SeadLoiterDecision(SeadAction.PullBackOutsideWez, MathF.Max(desiredStandoffNm, safeFloorNm), inArmEnvelope);

            if (inArmEnvelope)
                return new SeadLoiterDecision(SeadAction.EngageStandoff, desiredStandoffNm, true);

            return new SeadLoiterDecision(SeadAction.LoiterHold, desiredStandoffNm, false);
        }

        /// <summary>
        /// Computes how far ahead of the parent strike target a supporting SEAD flight
        /// should stage along the ingress axis.
        /// </summary>
        public static float ComputeSeadLeadStandoffNm(float estSamWezNm, float armMaxRangeNm)
        {
            float safeWez = (float.IsFinite(estSamWezNm) && estSamWezNm > 0f)
                ? Clamp(estSamWezNm, AiSignatureAndDefenseMath.MinStandoffWezNm, AiSignatureAndDefenseMath.MaxStandoffWezNm)
                : AiSignatureAndDefenseMath.DefaultShipWezFallbackNm;
            float safeFloor = MathF.Max(safeWez + DefaultSeadStandoffBufferNm, MinSeadStandoffNm);
            if (float.IsFinite(armMaxRangeNm) && armMaxRangeNm >= safeFloor)
                return Clamp(armMaxRangeNm * DefaultSeadArmDesiredRangeFactor, safeFloor, armMaxRangeNm * DefaultSeadArmFireRangeFactor);
            if (float.IsFinite(armMaxRangeNm) && armMaxRangeNm > 0f && armMaxRangeNm >= safeWez * AirOpsStrikePlanMath.MinArmStandoffRatioForHeavySam)
                return armMaxRangeNm * DefaultMarginalArmPressInFactor;
            return safeFloor + 4.0f;
        }

        /// <summary>
        /// Computes desired fighter escort count for a strike package:
        /// 0 when no enemy air/carrier threat is plausible, 2 for &lt;6-aircraft strikes,
        /// and 4 for &gt;=6-aircraft strikes.
        /// </summary>
        public static int ComputeEscortPackageSize(
            int attackAircraftCount,
            bool enemyAirThreatPlausible,
            bool strikeEligibleForEscort = true)
        {
            if (!strikeEligibleForEscort || !enemyAirThreatPlausible || attackAircraftCount <= 0)
                return 0;

            return attackAircraftCount >= 6 ? 4 : 2;
        }

        /// <summary>
        /// Computes forward/flank screening offsets in nautical miles relative to the strike leader
        /// so escorts fly outside the bomber Vic formation.
        /// </summary>
        public static void ComputeEscortScreenOffsetNm(
            int escortIndex,
            out float forwardNm,
            out float lateralNm)
        {
            if (escortIndex < 0)
                escortIndex = 0;

            int pair = escortIndex / 2;
            float side = (escortIndex % 2 == 0) ? -1f : 1f;

            if (pair == 0)
            {
                forwardNm = 5.0f;
                lateralNm = side * 2.5f;
            }
            else if (pair == 1)
            {
                forwardNm = 2.0f;
                lateralNm = side * 5.0f;
            }
            else
            {
                forwardNm = MathF.Max(0.5f, 2.0f - (pair - 1) * 0.75f);
                lateralNm = side * (5.0f + (pair - 1) * 1.5f);
            }
        }

        /// <summary>
        /// Safe jammer arc bearing calculation fixing vanilla's _arcSize / (Count - 1)
        /// division-by-zero / Infinity bug when only 1 jammer is alive.
        /// </summary>
        public static float ComputeJammerArcBearingDeg(
            int index,
            int count,
            float approachHeadingDeg,
            float totalArcDeg = DefaultJammerArcWideDeg)
        {
            float safeHeading = float.IsFinite(approachHeadingDeg) ? approachHeadingDeg : 0f;
            if (count <= 1)
                return AiSignatureAndDefenseMath.Wrap360(safeHeading + 180f);

            float arc = (count == 2)
                ? DefaultJammerArcPairDeg
                : Clamp(float.IsFinite(totalArcDeg) ? totalArcDeg : DefaultJammerArcWideDeg, MinJammerArcDeg, MaxJammerArcDeg);

            int safeIdx = index < 0 ? 0 : (index >= count ? count - 1 : index);
            float startOffset = 180f + arc * 0.5f;
            float step = arc / (count - 1);
            return AiSignatureAndDefenseMath.Wrap360(safeHeading + startOffset - step * safeIdx);
        }

        /// <summary>
        /// Computes safe standoff orbit distance for JammerAttack reusing shared EW standoff math
        /// (eliminating the hardcoded 20 nmi suicide orbit).
        /// </summary>
        public static EwStandoffDecision ComputeJammerOrbitDecision(
            bool hasRwrLockOrLaunch,
            float distToThreatNm,
            float estSamWezNm,
            float jammerMaxRangeNm)
        {
            return AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
                hasRwrLockOrLaunch,
                distToThreatNm,
                estSamWezNm,
                jammerMaxRangeNm);
        }

        /// <summary>
        /// Computes desired standoff EW support aircraft count for a target's SAM threat tier.
        /// Undefended and PointDefense-only targets always return 0 even for high-value naval contacts.
        /// </summary>
        public static int ComputeDesiredEwSupportCount(
            AirOpsSamThreatTier targetSamTier,
            bool isHighValueDefendedNaval,
            int availableEwAircraft)
        {
            if (availableEwAircraft <= 0)
                return 0;

            int desiredCap;
            switch (targetSamTier)
            {
                case AirOpsSamThreatTier.MediumAreaSam:
                    desiredCap = isHighValueDefendedNaval ? 4 : 2;
                    break;
                case AirOpsSamThreatTier.HeavyAreaSam:
                    desiredCap = 4;
                    break;
                default:
                    return 0;
            }

            return availableEwAircraft < desiredCap ? availableEwAircraft : desiredCap;
        }

        /// <summary>
        /// Computes how EW support aircraft split across 1 or 2 jamming azimuth axes and whether
        /// each axis retains a paired formation. For 4+ aircraft, both axes stay paired and sum to
        /// <paramref name="jammerCount"/> (2 + 2 for 4 aircraft) so no aircraft is dropped.
        /// </summary>
        public static void ComputeEwAxisPairingLayout(
            int jammerCount,
            bool isMultiAxisOrHeavySam,
            out int axisCount,
            out int firstAxisSize,
            out int secondAxisSize,
            out bool firstAxisPaired,
            out bool secondAxisPaired)
        {
            if (jammerCount <= 0)
            {
                axisCount = 0;
                firstAxisSize = 0;
                secondAxisSize = 0;
                firstAxisPaired = false;
                secondAxisPaired = false;
                return;
            }

            if (jammerCount == 1)
            {
                axisCount = 1;
                firstAxisSize = 1;
                secondAxisSize = 0;
                firstAxisPaired = false;
                secondAxisPaired = false;
                return;
            }

            if (jammerCount == 2)
            {
                if (isMultiAxisOrHeavySam)
                {
                    axisCount = 2;
                    firstAxisSize = 1;
                    secondAxisSize = 1;
                    firstAxisPaired = false;
                    secondAxisPaired = false;
                }
                else
                {
                    axisCount = 1;
                    firstAxisSize = 2;
                    secondAxisSize = 0;
                    firstAxisPaired = true;
                    secondAxisPaired = false;
                }
                return;
            }

            if (jammerCount == 3)
            {
                axisCount = 2;
                firstAxisSize = 2;
                secondAxisSize = 1;
                firstAxisPaired = true;
                secondAxisPaired = false;
                return;
            }

            axisCount = 2;
            firstAxisSize = (jammerCount + 1) / 2;
            secondAxisSize = jammerCount / 2;
            firstAxisPaired = true;
            secondAxisPaired = true;
        }

        /// <summary>
        /// Computes 1 or 2 standoff jamming axis bearings from live friendly bearings relative to
        /// the target using circular mean vector summation (exact across North 350..10 deg) and
        /// minimal signed arc offsets. Two-axis separation is clamped to [30, 140] deg with a
        /// +/-35 deg fallback for single-bearing, collinear, empty, or antipodal inputs.
        /// Guarantees finite output bearings in [0, 360).
        /// </summary>
        public static void ComputeFriendlySpanAxisBearings(
            ReadOnlySpan<float> friendlyBearingsFromTargetDeg,
            float fallbackApproachHeadingDeg,
            int axisCount,
            out float axis0BearingDeg,
            out float axis1BearingDeg)
        {
            const float DegToRad = MathF.PI / 180f;
            const float RadToDeg = 180f / MathF.PI;
            const float MinMeanVectorLenSq = 1e-8f;
            const float CollinearSpanEpsilonDeg = 1e-3f;

            float sumSin = 0f;
            float sumCos = 0f;
            int validCount = 0;
            for (int i = 0; i < friendlyBearingsFromTargetDeg.Length; i++)
            {
                float b = friendlyBearingsFromTargetDeg[i];
                if (!float.IsFinite(b))
                    continue;
                float rad = b * DegToRad;
                sumSin += MathF.Sin(rad);
                sumCos += MathF.Cos(rad);
                validCount++;
            }

            float centerDeg;
            bool usedFallback = false;
            if (validCount > 0)
            {
                float invCount = 1f / validCount;
                float meanSin = sumSin * invCount;
                float meanCos = sumCos * invCount;
                if (meanSin * meanSin + meanCos * meanCos > MinMeanVectorLenSq)
                {
                    centerDeg = WrapBearing360(MathF.Atan2(meanSin, meanCos) * RadToDeg);
                }
                else
                {
                    float safeHeading = float.IsFinite(fallbackApproachHeadingDeg) ? fallbackApproachHeadingDeg : 0f;
                    centerDeg = WrapBearing360(safeHeading + 180f);
                    usedFallback = true;
                }
            }
            else
            {
                float safeHeading = float.IsFinite(fallbackApproachHeadingDeg) ? fallbackApproachHeadingDeg : 0f;
                centerDeg = WrapBearing360(safeHeading + 180f);
                usedFallback = true;
            }

            if (axisCount <= 1)
            {
                axis0BearingDeg = centerDeg;
                axis1BearingDeg = centerDeg;
                return;
            }

            if (usedFallback || validCount == 1)
            {
                axis0BearingDeg = WrapBearing360(centerDeg - DefaultEwCollinearHalfSpanDeg);
                axis1BearingDeg = WrapBearing360(centerDeg + DefaultEwCollinearHalfSpanDeg);
                return;
            }

            float minOffset = 0f;
            float maxOffset = 0f;
            bool hasOffset = false;
            for (int i = 0; i < friendlyBearingsFromTargetDeg.Length; i++)
            {
                float b = friendlyBearingsFromTargetDeg[i];
                if (!float.IsFinite(b))
                    continue;
                float delta = AiSignatureAndDefenseMath.WrapDelta180(b - centerDeg);
                if (!hasOffset)
                {
                    minOffset = delta;
                    maxOffset = delta;
                    hasOffset = true;
                }
                else
                {
                    if (delta < minOffset) minOffset = delta;
                    if (delta > maxOffset) maxOffset = delta;
                }
            }

            float rawSpan = maxOffset - minOffset;
            float halfSpan;
            float arcCenter = centerDeg;
            if (!hasOffset || rawSpan < CollinearSpanEpsilonDeg)
            {
                halfSpan = DefaultEwCollinearHalfSpanDeg;
            }
            else
            {
                arcCenter = WrapBearing360(centerDeg + (minOffset + maxOffset) * 0.5f);
                halfSpan = Clamp(rawSpan * 0.5f, MinEwAxisSeparationDeg * 0.5f, MaxEwAxisSeparationDeg * 0.5f);
            }

            axis0BearingDeg = WrapBearing360(arcCenter - halfSpan);
            axis1BearingDeg = WrapBearing360(arcCenter + halfSpan);
        }

        /// <summary>
        /// Hysteresis gate deciding whether an active EW racetrack remains valid without rebuilding
        /// waypoints. Fails closed (false) on inactivity, RWR lock/launch, WEZ intrusion, excessive
        /// center or bearing drift, or non-finite/negative inputs.
        /// </summary>
        public static bool ShouldKeepExistingEwRacetrack(
            bool isActiveInRacetrack,
            bool hasRwrLockOrLaunch,
            float currentDistToThreatNm,
            float estSamWezNm,
            float currentCenterDistToDesiredNm,
            float currentBearingErrorDeg,
            float maxCenterDriftNm = DefaultEwRacetrackMaxCenterDriftNm,
            float maxBearingDriftDeg = DefaultEwRacetrackMaxBearingDriftDeg)
        {
            if (!isActiveInRacetrack || hasRwrLockOrLaunch)
                return false;

            if (!float.IsFinite(currentDistToThreatNm) ||
                !float.IsFinite(estSamWezNm) ||
                !float.IsFinite(currentCenterDistToDesiredNm) ||
                !float.IsFinite(currentBearingErrorDeg) ||
                !float.IsFinite(maxCenterDriftNm) ||
                !float.IsFinite(maxBearingDriftDeg))
                return false;

            if (currentDistToThreatNm < 0f ||
                estSamWezNm < 0f ||
                currentCenterDistToDesiredNm < 0f ||
                maxCenterDriftNm < 0f ||
                maxBearingDriftDeg < 0f)
                return false;

            if (currentDistToThreatNm < estSamWezNm + DefaultEwRacetrackWezBufferNm)
                return false;

            return currentCenterDistToDesiredNm <= maxCenterDriftNm &&
                   MathF.Abs(currentBearingErrorDeg) <= maxBearingDriftDeg;
        }

        /// <summary>
        /// Computes the closest line-circle intersection distance when intersections are already
        /// expressed relative to ownPosition (FindLineCircleIntersections with useOriginForIntersection = true).
        /// Fixes vanilla's double-subtraction of ownPosition.
        /// </summary>
        public static float ComputeClosestIntersectionDistance(
            int intersectionCount,
            float i1xRel,
            float i1zRel,
            float i2xRel,
            float i2zRel)
        {
            if (intersectionCount <= 0)
                return -1f;

            float sqr1 = i1xRel * i1xRel + i1zRel * i1zRel;
            if (intersectionCount == 1)
                return float.IsFinite(sqr1) ? MathF.Sqrt(MathF.Max(0f, sqr1)) : -1f;

            float sqr2 = i2xRel * i2xRel + i2zRel * i2zRel;
            float chosenSqr;
            if (!float.IsFinite(sqr1))
                chosenSqr = sqr2;
            else if (!float.IsFinite(sqr2))
                chosenSqr = sqr1;
            else
                chosenSqr = sqr1 < sqr2 ? sqr1 : sqr2;

            return float.IsFinite(chosenSqr) ? MathF.Sqrt(MathF.Max(0f, chosenSqr)) : -1f;
        }

        /// <summary>
        /// Computes the 4-sigma scaled TMA position uncertainty radius in nautical miles,
        /// matching BombingRun.cs: sqrt(majorStdDev^2 * kFieldData) * 4 * 0.0005399568.
        /// </summary>
        public static float EvaluateTmaPositionUncertaintyNm(double majorStdDev, float kFieldData)
        {
            if (double.IsNaN(majorStdDev) || double.IsInfinity(majorStdDev))
                return float.PositiveInfinity;
            if (!float.IsFinite(kFieldData) || kFieldData < 0f)
                return float.PositiveInfinity;

            float stdF = (float)majorStdDev;
            float varScaled = stdF * stdF * kFieldData;
            if (!float.IsFinite(varScaled) || varScaled < 0f)
                return float.PositiveInfinity;

            return MathF.Sqrt(varScaled) * DefaultTmaSigmaMultiplier * MetersToNmiFactor;
        }

        /// <summary>
        /// Computes aft/lateral offset AEW station relative to threat bearing so high-value
        /// radar aircraft remain behind the CAP screen while preserving radar horizon coverage.
        /// </summary>
        public static void ComputeOffsetAewStation(
            float threatBearingDeg,
            float capRadiusNm,
            out float stationBearingDeg,
            out float stationRangeNm,
            float offsetAngleDeg = DefaultAewOffsetAngleDeg)
        {
            float safeCapNm = (float.IsFinite(capRadiusNm) && capRadiusNm > 0f) ? capRadiusNm : 60f;
            float safeOffset = float.IsFinite(offsetAngleDeg) ? Clamp(offsetAngleDeg, 135f, 180f) : DefaultAewOffsetAngleDeg;

            stationRangeNm = Clamp(safeCapNm * DefaultAewCapRadiusFraction, MinAewOffsetRangeNm, MaxAewOffsetRangeNm);
            if (!float.IsFinite(threatBearingDeg) || threatBearingDeg > 360f)
            {
                stationBearingDeg = 180f;
                return;
            }

            stationBearingDeg = AiSignatureAndDefenseMath.Wrap360(threatBearingDeg + safeOffset);
        }

        /// <summary>
        /// Computes safe tanker holding orbit aft of the fleet/threat axis.
        /// </summary>
        public static void ComputeTankerOrbitOffsetNm(
            float threatBearingDeg,
            float capRadiusNm,
            out float orbitBearingDeg,
            out float orbitRangeNm)
        {
            float safeCapNm = (float.IsFinite(capRadiusNm) && capRadiusNm > 0f) ? capRadiusNm : 60f;
            orbitRangeNm = Clamp(safeCapNm * DefaultTankerCapRadiusFraction, MinTankerOrbitRangeNm, MaxTankerOrbitRangeNm);
            if (!float.IsFinite(threatBearingDeg) || threatBearingDeg > 360f)
            {
                orbitBearingDeg = 180f;
                return;
            }

            orbitBearingDeg = AiSignatureAndDefenseMath.Wrap360(threatBearingDeg + 180f);
        }

        /// <summary>
        /// Checks whether an AI aircraft should proactively divert to a compatible airborne tanker
        /// with ~20%-25% reserve fuel margin before hitting BingoFuel.
        /// Never hijacks player units or interrupts active missile evasion.
        /// </summary>
        public static bool ShouldTriggerPreBingoRefuel(
            float currentFuelKg,
            float reserveFuelKg,
            float maxFuelKg,
            bool isInFlight,
            bool isUnlimitedFuel,
            bool isPlayerObject,
            bool isEvading,
            bool isRefueling,
            bool hasCompatibleTanker,
            float marginFraction = DefaultPreBingoMarginFraction)
        {
            if (isPlayerObject || isEvading || isRefueling || !isInFlight || isUnlimitedFuel || !hasCompatibleTanker)
                return false;

            if (!float.IsFinite(currentFuelKg) || !float.IsFinite(maxFuelKg) || maxFuelKg <= 0f)
                return false;

            float safeReserve = (float.IsFinite(reserveFuelKg) && reserveFuelKg > 0f) ? reserveFuelKg : 0f;
            float clampedMargin = float.IsFinite(marginFraction)
                ? Clamp(marginFraction, MinPreBingoMarginFraction, MaxPreBingoMarginFraction)
                : DefaultPreBingoMarginFraction;

            float thresholdKg;
            if (safeReserve > 0f && maxFuelKg > safeReserve)
                thresholdKg = safeReserve + (maxFuelKg - safeReserve) * clampedMargin;
            else if (safeReserve > 0f)
                thresholdKg = safeReserve * (1f + clampedMargin);
            else
                thresholdKg = maxFuelKg * clampedMargin;

            return currentFuelKg <= thresholdKg && currentFuelKg > safeReserve * 0.1f;
        }

        /// <summary>
        /// Auto-launches at most 1 AI tanker when a taskforce has active AirStrike/CAP aircraft,
        /// no airborne tanker, no pending tanker launch, and an embarked tanker loadout.
        /// </summary>
        public static bool ShouldLaunchAiTanker(
            int activeStrikeOrCapCount,
            int airborneFriendlyTankerCount,
            int pendingTankerLaunchCount,
            bool hasEmbarkedTankerLoadout)
        {
            return activeStrikeOrCapCount > 0 &&
                   airborneFriendlyTankerCount == 0 &&
                   pendingTankerLaunchCount == 0 &&
                   hasEmbarkedTankerLoadout;
        }

        /// <summary>
        /// Computes transferable offload (kg) for an authored RefuelSystem using
        /// UseLoadoutFuelAsCargo=True when RecoveryFuelReserve is 0 (external-tank-only offload).
        /// Mirrors vanilla ObjectBaseLoader (which sets SupplySystem._fuelCapacity = obp._loadoutFuel
        /// on spawn) when FuelCapacity is omitted (<= 0), while respecting an explicit positive
        /// FuelCapacity cap if authored. Returns 0 for invalid or non-positive inputs.
        /// </summary>
        public static float ComputeExternalCargoOffloadKg(
            bool useLoadoutFuelAsCargo,
            float authoredFuelCapacityKg,
            float authoredRecoveryReserveKg,
            float loadoutFuelKg)
        {
            if (!useLoadoutFuelAsCargo)
                return 0f;
            if (!float.IsFinite(loadoutFuelKg) || loadoutFuelKg <= 0f)
                return 0f;
            if (!float.IsFinite(authoredRecoveryReserveKg) || authoredRecoveryReserveKg > 0f)
                return 0f;

            float cap = (float.IsFinite(authoredFuelCapacityKg) && authoredFuelCapacityKg > 0f)
                ? authoredFuelCapacityKg
                : 0f;

            return cap > 0f ? (loadoutFuelKg < cap ? loadoutFuelKg : cap) : loadoutFuelKg;
        }

        private static float WrapBearing360(float deg)
        {
            float wrapped = AiSignatureAndDefenseMath.Wrap360(deg);
            return wrapped >= 360f ? 0f : wrapped;
        }

        private static float Clamp(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }
}
