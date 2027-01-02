using System;

namespace SPEAR.Core
{
    public enum TewaInterceptGateResult
    {
        Pass = 0,
        OutOfRange = 1,
        KeepOutViolation = 2,
        LowCapabilityPk = 3
    }

    public struct TewaCandidateInput
    {
        public float MaxRangeUnity;
        public float MinRangeUnity;
        public float MissileSpeedUnity;
        public float MaxAttackVelocityKnots;
        public float SpeedPenaltyMultiplier;
        public float AttackAltMinUnity;
        public float AttackAltMaxUnity;
        public float OutOfAltitudePenalty;
        public float BaseKillProbability;
        public float GuidanceSystemPenalty;
        public float SizePenaltyMultiplier;
        public bool HasWarmUp;
        public float MagazineReloadTime;
        public float LauncherReadySeconds;
        public bool HasFreeLauncherAndDirector;
    }

    public struct TewaTargetInput
    {
        public float CurrentDistUnity;
        public float ClosingSpeedUnity;
        public float ProjectedFriendlyDistUnity;
        public float ProjectedClosingSpeedUnity;
        public float KeepOutDistUnity;
        public float TargetSpeedKnots;
        public float TargetAltOverClutterUnity;
        public bool IsPoppingUp;
        public bool IsSeaSkimmer;
        public bool IsMissile;
        public float SamDefenceBonus;
        public float TargetSizeFactor;
        public bool IsPlayerShooter;
    }

    public readonly struct TewaCandidateScore
    {
        public readonly TewaInterceptGateResult Gate;
        public readonly float EffectiveRangeUnity;
        public readonly float EstimatedPk;
        public readonly float TimeToInterceptSec;
        public readonly float KeepOutMarginSec;
        public readonly bool IsPreferredShortRangeTier;

        public TewaCandidateScore(
            TewaInterceptGateResult gate,
            float effectiveRangeUnity,
            float estimatedPk,
            float timeToInterceptSec,
            float keepOutMarginSec,
            bool isPreferredShortRangeTier)
        {
            Gate = gate;
            EffectiveRangeUnity = effectiveRangeUnity;
            EstimatedPk = estimatedPk;
            TimeToInterceptSec = timeToInterceptSec;
            KeepOutMarginSec = keepOutMarginSec;
            IsPreferredShortRangeTier = isPreferredShortRangeTier;
        }
    }

    /// <summary>
    /// Pure game-independent engagement, deconfliction, residual salvo, TEWA layered SAM
    /// selection, gun mount guard, telegraph clamp, and unit-aware alert propagation math.
    /// Zero allocations on all paths.
    /// </summary>
    public static class AiEngagementMath
    {
        private const float SaturationEpsilon = 1e-4f;
        private const float MaxSafeMarginSec = 9999f;

        public static bool IsSameTaskforce(int shooterTaskforceId, int weaponTaskforceId)
        {
            return shooterTaskforceId != 0 && shooterTaskforceId == weaponTaskforceId;
        }

        public static bool IsSaturationMet(float committedValue, float offset, float threshold)
        {
            if (!IsFinite(threshold) || threshold <= 0f)
                return false;

            float safeCommitted = IsFinite(committedValue) ? committedValue : 0f;
            float safeOffset = IsFinite(offset) ? offset : 0f;
            return (safeCommitted + safeOffset) >= (threshold - SaturationEpsilon);
        }

        public static int RemainingLauncherSalvoShots(int salvoFireAmount, int currentShotInSalvo)
        {
            if (salvoFireAmount <= 1)
                return 1;

            int safeCurrent = currentShotInSalvo > 0 ? currentShotInSalvo : 0;
            int remaining = salvoFireAmount - safeCurrent;
            return remaining > 1 ? remaining : 1;
        }

        public static int ComputeDefaultAirResidualSalvo(
            float missilesToSaturateValue,
            float committedSaturationValue,
            int maxChannelOrSalvoCap,
            int readyAmmoCount)
        {
            if (readyAmmoCount <= 0)
                return 0;

            float threshold = (IsFinite(missilesToSaturateValue) && missilesToSaturateValue > 0f)
                ? missilesToSaturateValue
                : 1f;
            float committed = (IsFinite(committedSaturationValue) && committedSaturationValue > 0f)
                ? committedSaturationValue
                : 0f;

            if (committed >= threshold - SaturationEpsilon)
                return 0;

            int desiredTotal = (int)Math.Ceiling(threshold);
            if (desiredTotal < 1)
                desiredTotal = 1;

            int residual = desiredTotal - (int)Math.Floor(committed + SaturationEpsilon);
            if (residual < 1)
                residual = 1;

            int cap = maxChannelOrSalvoCap > 0 ? maxChannelOrSalvoCap : 1;
            if (residual > cap)
                residual = cap;
            if (residual > readyAmmoCount)
                residual = readyAmmoCount;
            return residual;
        }

        public static int ComputeDefaultAshmResidualSalvo(
            float missilesToSaturateValue,
            int committedAshmRounds,
            int readyAmmoCount,
            int maxRounds = 16)
        {
            if (readyAmmoCount <= 0 || maxRounds <= 0)
                return 0;

            float safeSat = IsFinite(missilesToSaturateValue) ? missilesToSaturateValue : 0f;
            int desiredTotal = safeSat >= 2f ? (int)Math.Ceiling(safeSat) : 1;
            if (desiredTotal > maxRounds)
                desiredTotal = maxRounds;

            int safeCommitted = committedAshmRounds > 0 ? committedAshmRounds : 0;
            int residual = desiredTotal - safeCommitted;
            if (residual <= 0)
                return 0;

            if (residual > readyAmmoCount)
                residual = readyAmmoCount;
            if (residual > maxRounds)
                residual = maxRounds;
            return residual;
        }

        public static int ComputeDefaultAshmResidualSalvo(
            float missilesToSaturateValue,
            float perMissileSaturationValue,
            float committedSaturationValue,
            int uncommittedReadyAmmoCount,
            int maxPerShipSalvo = 4,
            int maxTotalRounds = 16)
        {
            if (uncommittedReadyAmmoCount <= 0 || maxPerShipSalvo <= 0 || maxTotalRounds <= 0)
                return 0;

            float safeTargetSat = IsFinite(missilesToSaturateValue) ? missilesToSaturateValue : 0f;
            float safePerRoundSat = (IsFinite(perMissileSaturationValue) && perMissileSaturationValue > 0.1f)
                ? perMissileSaturationValue
                : 1f;
            float safeCommittedSat = (IsFinite(committedSaturationValue) && committedSaturationValue > 0f)
                ? committedSaturationValue
                : 0f;

            int desiredTotal = safeTargetSat >= 2f
                ? (int)Math.Ceiling(safeTargetSat / safePerRoundSat)
                : 1;
            if (desiredTotal < 1)
                desiredTotal = 1;
            if (desiredTotal > maxTotalRounds)
                desiredTotal = maxTotalRounds;

            float remainingSat = safeTargetSat >= 2f
                ? Math.Max(0f, safeTargetSat - safeCommittedSat)
                : (safeCommittedSat >= 1f - SaturationEpsilon ? 0f : 1f);
            if (remainingSat <= SaturationEpsilon)
                return 0;

            int residual = (int)Math.Ceiling((remainingSat - SaturationEpsilon) / safePerRoundSat);
            if (residual <= 0)
                return 0;
            if (residual > desiredTotal)
                residual = desiredTotal;
            if (residual > maxPerShipSalvo)
                residual = maxPerShipSalvo;
            if (residual > uncommittedReadyAmmoCount)
                residual = uncommittedReadyAmmoCount;
            return residual;
        }

        public static bool ShouldIncludeInLinkedFireShotLimit(
            bool isTorpedo,
            bool isVessel,
            bool isMissile,
            bool isAutoAttack,
            bool isAirTarget)
        {
            if (isTorpedo)
                return true;

            if (isVessel && isMissile)
            {
                if (isAirTarget)
                    return isAutoAttack;
                return true;
            }

            return false;
        }

        public static bool CanUnitDeconflict(
            bool isVessel,
            bool alwaysAllowDeconfliction,
            bool reactionTimeEnabled,
            int minDatalinkTier,
            int ownDatalinkTier,
            bool isC2Isolated)
        {
            if (!isVessel || alwaysAllowDeconfliction || !reactionTimeEnabled || minDatalinkTier <= 0)
                return true;

            if (isC2Isolated)
                return false;

            return ownDatalinkTier >= minDatalinkTier;
        }

        public static float EstimateSamInterceptPk(
            in TewaCandidateInput candidate,
            in TewaTargetInput target,
            float interceptFloor = 0.05f)
        {
            float basePk = (IsFinite(candidate.BaseKillProbability) ? candidate.BaseKillProbability : 0.5f) -
                           (IsFinite(candidate.GuidanceSystemPenalty) ? candidate.GuidanceSystemPenalty : 0f);
            if (basePk <= 0f)
                return 0f;

            float sizeMult = IsFinite(candidate.SizePenaltyMultiplier) ? candidate.SizePenaltyMultiplier : 1f;
            float sizePen = Clamp(
                (IsFinite(target.TargetSizeFactor) ? target.TargetSizeFactor : 0f) * sizeMult * 0.05f,
                -0.25f,
                0.25f);

            float maxAtkVel = (IsFinite(candidate.MaxAttackVelocityKnots) && candidate.MaxAttackVelocityKnots > 1f)
                ? candidate.MaxAttackVelocityKnots
                : 670f;
            float speedThreshold = maxAtkVel * 0.5f;
            float targetSpeed = (IsFinite(target.TargetSpeedKnots) && target.TargetSpeedKnots > 0f)
                ? target.TargetSpeedKnots
                : 0f;
            float speedMult = IsFinite(candidate.SpeedPenaltyMultiplier) ? candidate.SpeedPenaltyMultiplier : 1f;

            float speedPen = 0f;
            if (targetSpeed > speedThreshold)
            {
                float capped = targetSpeed < maxAtkVel ? targetSpeed : maxAtkVel;
                speedPen = (capped - maxAtkVel * 0.5f) / (maxAtkVel * 2f);
                if (targetSpeed > maxAtkVel)
                    speedPen += (targetSpeed - maxAtkVel) / maxAtkVel;
                speedPen = Math.Min(0.5f, 0.5f * speedMult * speedPen);
            }

            float altPen = 0f;
            float outOfAlt = (IsFinite(candidate.OutOfAltitudePenalty) && candidate.OutOfAltitudePenalty >= 0f)
                ? candidate.OutOfAltitudePenalty
                : 0f;
            float alt = IsFinite(target.TargetAltOverClutterUnity) ? target.TargetAltOverClutterUnity : 0f;
            float altMin = IsFinite(candidate.AttackAltMinUnity) ? candidate.AttackAltMinUnity : 0f;
            float altMax = (IsFinite(candidate.AttackAltMaxUnity) && candidate.AttackAltMaxUnity > 0f)
                ? candidate.AttackAltMaxUnity
                : 10000f;

            if (altMin > 0f && alt < altMin)
            {
                float f = Math.Min((altMin - alt) / altMin, 1f);
                altPen = outOfAlt * Math.Min((float)Math.Sqrt(f) * 0.8f + 0.2f, 1f);
            }
            else if (alt > altMax)
            {
                float f = Math.Min((alt - altMax) * 10f / altMax, 1f);
                altPen = outOfAlt * (float)Math.Sqrt(f);
            }
            else if (altMin > 0f)
            {
                float lowBand = Math.Min(altMin * 3f, altMin + 0.907142f);
                if (alt < lowBand && lowBand > altMin)
                    altPen = (lowBand - alt) / (lowBand - altMin) * (0.2f * outOfAlt);
            }

            if (target.IsPoppingUp)
                altPen = outOfAlt;

            float samDef = Clamp(IsFinite(target.SamDefenceBonus) ? target.SamDefenceBonus : 0f, 0f, 0.95f);

            float pk = basePk
                       * Clamp(1f - 2f * speedPen, 0f, 1.5f)
                       * Clamp(1f - 2f * sizePen, 0.5f, 1.5f)
                       * Clamp(1f - 2f * altPen, 0f, 1.5f)
                       * (1f - samDef);

            float safeFloor = Clamp(IsFinite(interceptFloor) ? interceptFloor : 0f, 0f, 1f);
            if (pk < safeFloor)
                pk = safeFloor;
            return Clamp(pk, 0f, 1f);
        }

        public static TewaCandidateScore EvaluateTewaCandidate(
            in TewaCandidateInput candidate,
            in TewaTargetInput target,
            float minAdequatePk = 0.35f,
            float minRangeSafetyMarginUnity = 0f,
            float keepOutBufferSec = 0f)
        {
            float maxRange = (IsFinite(candidate.MaxRangeUnity) && candidate.MaxRangeUnity > 0f)
                ? candidate.MaxRangeUnity
                : 0f;
            float minRange = (IsFinite(candidate.MinRangeUnity) && candidate.MinRangeUnity > 0f)
                ? candidate.MinRangeUnity
                : 0f;
            float margin = (IsFinite(minRangeSafetyMarginUnity) && minRangeSafetyMarginUnity > 0f)
                ? minRangeSafetyMarginUnity
                : 0f;
            float currentDist = (IsFinite(target.CurrentDistUnity) && target.CurrentDistUnity >= 0f)
                ? target.CurrentDistUnity
                : 0f;

            bool isShortTier = !candidate.HasWarmUp || candidate.MagazineReloadTime <= 15f;
            float pk = EstimateSamInterceptPk(in candidate, in target);

            if (maxRange <= 0f || currentDist > maxRange || currentDist < (minRange + margin))
            {
                return new TewaCandidateScore(
                    TewaInterceptGateResult.OutOfRange,
                    maxRange,
                    pk,
                    MaxSafeMarginSec,
                    -MaxSafeMarginSec,
                    isShortTier);
            }

            float missileSpeed = (IsFinite(candidate.MissileSpeedUnity) && candidate.MissileSpeedUnity > 1e-4f)
                ? candidate.MissileSpeedUnity
                : 1f;
            float closing = IsFinite(target.ClosingSpeedUnity) ? target.ClosingSpeedUnity : 0f;
            float effectiveClosing = missileSpeed + (closing > 0f ? closing : 0f);
            float tti = effectiveClosing > 1e-4f ? currentDist / effectiveClosing : MaxSafeMarginSec;
            if (!IsFinite(tti) || tti < 0f)
                tti = MaxSafeMarginSec;

            float ready = (IsFinite(candidate.LauncherReadySeconds) && candidate.LauncherReadySeconds > 0f)
                ? candidate.LauncherReadySeconds
                : 0f;
            float totalInterceptSec = ready + tti;

            float projClosing = IsFinite(target.ProjectedClosingSpeedUnity) ? target.ProjectedClosingSpeedUnity : 0f;
            float projDist = (IsFinite(target.ProjectedFriendlyDistUnity) && target.ProjectedFriendlyDistUnity > 0f)
                ? target.ProjectedFriendlyDistUnity
                : currentDist;
            float keepOut = (IsFinite(target.KeepOutDistUnity) && target.KeepOutDistUnity > 0f)
                ? target.KeepOutDistUnity
                : 0f;
            float buffer = (IsFinite(keepOutBufferSec) && keepOutBufferSec > 0f) ? keepOutBufferSec : 0f;

            float keepOutMarginSec = MaxSafeMarginSec;
            if (target.IsMissile && projClosing > 1e-4f)
            {
                float timeToKeepOut = (projDist - keepOut) / projClosing;
                keepOutMarginSec = timeToKeepOut - totalInterceptSec - buffer;
                if (!IsFinite(keepOutMarginSec))
                    keepOutMarginSec = -MaxSafeMarginSec;
            }

            float pkFloor = IsFinite(minAdequatePk) ? minAdequatePk : 0.35f;
            if (pk < pkFloor)
            {
                return new TewaCandidateScore(
                    TewaInterceptGateResult.LowCapabilityPk,
                    maxRange,
                    pk,
                    tti,
                    keepOutMarginSec,
                    isShortTier);
            }

            if (keepOutMarginSec < 0f)
            {
                return new TewaCandidateScore(
                    TewaInterceptGateResult.KeepOutViolation,
                    maxRange,
                    pk,
                    tti,
                    keepOutMarginSec,
                    isShortTier);
            }

            return new TewaCandidateScore(
                TewaInterceptGateResult.Pass,
                maxRange,
                pk,
                tti,
                keepOutMarginSec,
                isShortTier);
        }

        public static int SelectBestTewaCandidate(
            TewaCandidateScore[] scores,
            TewaCandidateInput[] candidates,
            int count)
        {
            if (scores == null || candidates == null || count <= 0)
                return -1;

            int limit = Math.Min(count, Math.Min(scores.Length, candidates.Length));

            // First choice: shortest-range adequate SAM passing all gates with a free launcher/director.
            int bestPass = -1;
            for (int i = 0; i < limit; i++)
            {
                if (!candidates[i].HasFreeLauncherAndDirector || scores[i].Gate != TewaInterceptGateResult.Pass)
                    continue;

                if (bestPass < 0)
                {
                    bestPass = i;
                    continue;
                }

                float candRange = candidates[i].MaxRangeUnity;
                float bestRange = candidates[bestPass].MaxRangeUnity;
                if (candRange < bestRange - 1e-2f)
                {
                    bestPass = i;
                }
                else if (Math.Abs(candRange - bestRange) <= 1e-2f)
                {
                    if (scores[i].EstimatedPk > scores[bestPass].EstimatedPk + 1e-3f)
                    {
                        bestPass = i;
                    }
                    else if (Math.Abs(scores[i].EstimatedPk - scores[bestPass].EstimatedPk) <= 1e-3f &&
                             candidates[i].LauncherReadySeconds < candidates[bestPass].LauncherReadySeconds)
                    {
                        bestPass = i;
                    }
                }
            }

            if (bestPass >= 0)
                return bestPass;

            // Emergency fallback: fastest-reacting / highest-Pk usable SAM that can physically engage.
            int bestFallback = -1;
            for (int i = 0; i < limit; i++)
            {
                if (!candidates[i].HasFreeLauncherAndDirector || scores[i].Gate == TewaInterceptGateResult.OutOfRange)
                    continue;

                if (bestFallback < 0)
                {
                    bestFallback = i;
                    continue;
                }

                bool candAdequatePk = scores[i].Gate == TewaInterceptGateResult.KeepOutViolation;
                bool bestAdequatePk = scores[bestFallback].Gate == TewaInterceptGateResult.KeepOutViolation;
                if (candAdequatePk && !bestAdequatePk)
                {
                    bestFallback = i;
                    continue;
                }
                if (!candAdequatePk && bestAdequatePk)
                    continue;

                float candTotal = candidates[i].LauncherReadySeconds + scores[i].TimeToInterceptSec;
                float bestTotal = candidates[bestFallback].LauncherReadySeconds + scores[bestFallback].TimeToInterceptSec;
                if (candTotal < bestTotal - 0.1f)
                {
                    bestFallback = i;
                }
                else if (Math.Abs(candTotal - bestTotal) <= 0.1f &&
                         scores[i].EstimatedPk > scores[bestFallback].EstimatedPk)
                {
                    bestFallback = i;
                }
            }

            return bestFallback;
        }

        public static bool ShouldOverwriteGunMount(
            bool isInoperable,
            bool isOffline,
            bool incomingIsAutoAttack,
            bool mountIsExecuting,
            bool mountIsDifferentTarget,
            bool mountIsAutoEngaging,
            int mountTaskPriority,
            int incomingTaskPriority)
        {
            if (isInoperable || isOffline)
                return false;

            if (!mountIsExecuting)
                return true;

            if (incomingIsAutoAttack && !mountIsAutoEngaging)
                return false;

            if (mountIsDifferentTarget && mountTaskPriority < incomingTaskPriority)
                return false;

            return true;
        }

        public static int ClampTelegraph(int value)
        {
            if (value < 0)
                return 0;
            if (value > 5)
                return 5;
            return value;
        }

        public static bool IsUnitWithinAlertCommsReach(
            bool sameFormation,
            float distUnity,
            float maxCommsDistUnity,
            bool hasTier3PlusDatalinkLink)
        {
            if (sameFormation || hasTier3PlusDatalinkLink)
                return true;

            if (!IsFinite(distUnity) || !IsFinite(maxCommsDistUnity) || maxCommsDistUnity <= 0f)
                return false;

            return distUnity <= maxCommsDistUnity;
        }

        public static bool ShouldAlertEnableUnitSensors(
            bool isPlayerTaskforce,
            bool isDestroyed,
            bool isC2Isolated,
            bool ewSuppressRadar,
            bool isSubmarine,
            bool isUnarmedAuxiliary,
            bool isForcedEmcon,
            bool hasObservedIdentifiedInboundWeapon,
            bool withinCommsReach)
        {
            if (isPlayerTaskforce || isDestroyed || ewSuppressRadar)
                return false;

            if (hasObservedIdentifiedInboundWeapon)
                return true;

            if (!withinCommsReach || isC2Isolated || isSubmarine || isUnarmedAuxiliary || isForcedEmcon)
                return false;

            return true;
        }

        /// <summary>
        /// Determines whether an alert may escalate an AI unit from <c>WeaponsTight</c> to <c>WeaponsFree</c>.
        /// Only an observed, identified inbound weapon justifies dropping out of <c>WeaponsTight</c> for immediate
        /// self-defense; distant hostile contacts or formation/taskforce alerts must preserve <c>WeaponsTight</c>.
        /// <c>isC2Isolated</c> and <c>withinCommsReach</c> are retained for API compatibility and continue to govern
        /// sensor activation and alert propagation.
        /// </summary>
        public static bool ShouldAlertEscalateWeaponsFree(
            bool isPlayerTaskforce,
            bool isDestroyed,
            bool isC2Isolated,
            bool isWeaponsHold,
            bool isWeaponsTight,
            bool isUnarmedAuxiliary,
            bool withinCommsReach,
            bool hasObservedIdentifiedInboundWeapon)
        {
            if (isPlayerTaskforce || isDestroyed || isWeaponsHold || !isWeaponsTight || isUnarmedAuxiliary)
                return false;

            return hasObservedIdentifiedInboundWeapon;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }
    }
}
