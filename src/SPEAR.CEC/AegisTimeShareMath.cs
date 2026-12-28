#nullable disable
using System;

namespace SPEAR.CEC
{
    public enum AegisGuidanceMode
    {
        None = 0,
        MidCourse = 1,
        WaitingForIlluminator = 2,
        SlewingToTarget = 3,
        Illuminating = 4
    }

    public enum AegisWaitReason : byte
    {
        None = 0,
        DishesBusy = 1,
        TargetMasked = 2,
        NoOperableDish = 3
    }

    public struct AegisJobInput
    {
        public int TargetId;
        public float MinTtiSeconds;
        public uint EligibleDishMask;
        public int CurrentDishIndex;
    }

    public struct AegisDishInput
    {
        public int CurrentTargetId;
        public bool IsBusyForeign;
        public bool IsOperable;
    }

    /// <summary>
    /// Pure, game-independent, zero-allocation kinematics and per-dish CW illuminator
    /// scheduling kernel for native own-ship phased-array mid-course datalink handoff
    /// (SPY-1 / SPY-6 / SPY-7) to time-shared X-band CW terminal dishes (SPG-62).
    /// </summary>
    public static class AegisTimeShareMath
    {
        public const float DefaultMinIllumWindowSeconds = 5.5f;
        public const float DefaultMaxIllumWindowSeconds = 10.0f;
        public const float ClosingSpeedWindowScale = 0.002f;
        public const float ShortRangeMinWindowSeconds = 4.5f;
        public const float ShortRangeThresholdMeters = 8000f;
        public const float AlignedAngleToleranceDeg = 2.0f;
        public const float SlewSettleSeconds = 0.5f;
        public const float MaxSlewMarginSeconds = 4.0f;
        public const float MaxSlewReadyDelaySeconds = 5.0f;
        public const float CommitFinalSeconds = 1.5f;
        public const float PreemptionMarginSeconds = 1.5f;
        public const float UnilluminatedCommitMissDistMeters = 275f;
        public const float TransientLossHoldGraceSeconds = 2.0f;
        public const int MaxBitmaskDishes = 32;

        /// <summary>
        /// True while own-ship Aegis guidance (SPY-1/6/7 mid-course array or SPG-62 CW dish)
        /// should keep ownership of a managed missile and suppress consort CEC handoff.
        /// Yields immediately when the guiding radar is inoperable/off, the host is in air-radar
        /// EMCON, no own-ship dish can illuminate (<paramref name="needsConsortFallback"/>), or
        /// guidance is lost forever; holds across brief transient EW/chaff connection flickers up
        /// to <see cref="TransientLossHoldGraceSeconds"/> so consorts do not prematurely steal
        /// healthy own-ship engagements.
        /// </summary>
        public static bool ShouldHoldOwnShipGuidance(
            bool guidingRadarHealthy,
            bool hostInAirRadarEmcon,
            bool needsConsortFallback,
            bool connectionLost,
            bool connectionLostForever,
            double nowSeconds,
            double lostGuidanceTimeSeconds)
        {
            if (!guidingRadarHealthy || hostInAirRadarEmcon || needsConsortFallback || connectionLostForever)
                return false;

            if (!connectionLost)
                return true;

            if (double.IsNaN(nowSeconds) || double.IsInfinity(nowSeconds)
                || double.IsNaN(lostGuidanceTimeSeconds) || double.IsInfinity(lostGuidanceTimeSeconds))
            {
                return false;
            }

            double elapsedLoss = nowSeconds - lostGuidanceTimeSeconds;
            if (elapsedLoss < 0.0)
                return false;

            return elapsedLoss < TransientLossHoldGraceSeconds;
        }

        /// <summary>
        /// Classifies why a terminal-window Aegis missile could not be assigned an own-ship CW dish.
        /// </summary>
        public static AegisWaitReason ClassifyWaitReason(
            bool hasEligibleDish,
            bool hasAnyOperableDish,
            bool hasAnyOperableNonForeignDish)
        {
            if (hasEligibleDish)
                return AegisWaitReason.DishesBusy;
            if (!hasAnyOperableDish)
                return AegisWaitReason.NoOperableDish;
            if (!hasAnyOperableNonForeignDish)
                return AegisWaitReason.DishesBusy;
            return AegisWaitReason.TargetMasked;
        }

        public static string FormatWaitLabel(AegisWaitReason reason)
        {
            switch (reason)
            {
                case AegisWaitReason.NoOperableDish:
                    return "No CW Dish";
                case AegisWaitReason.TargetMasked:
                    return "No CW LOS";
                default:
                    return "Wait CW";
            }
        }

        /// <summary>
        /// True when a SARH missile still lacks settled X-band CW illumination inside the
        /// final commitment distance where acquisition/terminal steering is no longer possible.
        /// </summary>
        public static bool ShouldForceUnilluminatedMiss(float distanceMeters, bool isBlockedFromCwLock)
        {
            return isBlockedFromCwLock && !float.IsNaN(distanceMeters) && distanceMeters <= UnilluminatedCommitMissDistMeters;
        }

        public static float EstimateTimeToInterceptSeconds(
            float distance,
            float closingSpeed,
            float missileSpeed,
            float maxTimeSeconds = 300f)
        {
            if (distance <= 0f)
                return 0f;

            float effectiveSpeed = closingSpeed;
            if (effectiveSpeed < 1e-3f)
            {
                if (missileSpeed > 1e-3f)
                    effectiveSpeed = missileSpeed;
                else
                    return maxTimeSeconds;
            }

            float tti = distance / effectiveSpeed;
            if (float.IsNaN(tti) || float.IsInfinity(tti))
                return maxTimeSeconds;

            if (tti < 0f) return 0f;
            if (tti > maxTimeSeconds) return maxTimeSeconds;
            return tti;
        }

        public static float ComputeSlewReadyDelaySeconds(float slewAngleDeg, float dishSlewDegPerSec)
        {
            if (float.IsNaN(slewAngleDeg) || slewAngleDeg <= AlignedAngleToleranceDeg)
                return 0f;

            float angle = slewAngleDeg > 180f ? 180f : slewAngleDeg;
            float rotateSec = dishSlewDegPerSec > 0.1f ? angle / dishSlewDegPerSec : 0f;
            float total = rotateSec + SlewSettleSeconds;
            if (total < SlewSettleSeconds) return SlewSettleSeconds;
            if (total > MaxSlewReadyDelaySeconds) return MaxSlewReadyDelaySeconds;
            return total;
        }

        public static float ComputeTerminalWindowSeconds(
            float distanceMeters,
            float closingSpeedMps,
            float slewAngleDeg,
            float dishSlewDegPerSec)
        {
            float baseWindow = DefaultMinIllumWindowSeconds + Math.Max(0f, closingSpeedMps) * ClosingSpeedWindowScale;
            if (baseWindow > DefaultMaxIllumWindowSeconds)
                baseWindow = DefaultMaxIllumWindowSeconds;

            if (distanceMeters > 0f && distanceMeters < ShortRangeThresholdMeters && baseWindow > ShortRangeMinWindowSeconds)
            {
                float frac = distanceMeters / ShortRangeThresholdMeters;
                baseWindow = ShortRangeMinWindowSeconds + (baseWindow - ShortRangeMinWindowSeconds) * frac;
            }

            float slewMargin = ComputeSlewReadyDelaySeconds(slewAngleDeg, dishSlewDegPerSec);
            if (slewMargin < 0.25f)
                slewMargin = 0.25f;
            else if (slewMargin > MaxSlewMarginSeconds)
                slewMargin = MaxSlewMarginSeconds;

            return baseWindow + slewMargin;
        }

        /// <summary>
        /// Assigns terminal-window target illumination jobs to available X-band CW dishes.
        /// Rules:
        /// - One dish illuminates one target at a time (multiple missiles at the same target share one job).
        /// - Dishes busy with non-managed weapons (e.g., Home-All-The-Way SM-1) are never preempted.
        /// - Jobs already lit inside the final <see cref="CommitFinalSeconds"/> window lock their dish.
        /// - Unassigned jobs are prioritized shortest-TTI first (deterministic TargetId tie-break).
        /// - Idle eligible dishes are chosen by minimum slew angle before considering preemption.
        /// - Preemption requires beating the least-urgent soft-held holder by <see cref="PreemptionMarginSeconds"/>.
        /// Zero allocations; caller provides scratch buffers.
        /// </summary>
        public static void AssignDishes(
            int jobCount,
            AegisJobInput[] jobs,
            int dishCount,
            AegisDishInput[] dishes,
            float[] slewDegMatrix,
            int[] sortedJobIndicesScratch,
            int[] dishHolderJobScratch,
            bool[] dishLockedScratch,
            int[] assignedDishByJobOut,
            int[] dishTargetByDishOut)
        {
            if (jobCount <= 0 || dishCount <= 0)
            {
                for (int d = 0; d < dishCount; d++)
                    dishTargetByDishOut[d] = dishes[d].IsBusyForeign ? dishes[d].CurrentTargetId : 0;
                for (int j = 0; j < jobCount; j++)
                    assignedDishByJobOut[j] = -1;
                return;
            }

            int cappedDishes = dishCount > MaxBitmaskDishes ? MaxBitmaskDishes : dishCount;

            for (int d = 0; d < dishCount; d++)
            {
                dishHolderJobScratch[d] = -1;
                dishLockedScratch[d] = !dishes[d].IsOperable || dishes[d].IsBusyForeign;
                dishTargetByDishOut[d] = dishes[d].IsBusyForeign ? dishes[d].CurrentTargetId : 0;
            }

            for (int j = 0; j < jobCount; j++)
            {
                assignedDishByJobOut[j] = -1;
                sortedJobIndicesScratch[j] = j;
            }

            // Deterministic zero-GC insertion sort: shortest TTI first, then lowest TargetId.
            for (int i = 1; i < jobCount; i++)
            {
                int keyIdx = sortedJobIndicesScratch[i];
                AegisJobInput keyJob = jobs[keyIdx];
                int k = i - 1;
                while (k >= 0)
                {
                    int prevIdx = sortedJobIndicesScratch[k];
                    AegisJobInput prevJob = jobs[prevIdx];
                    if (prevJob.MinTtiSeconds < keyJob.MinTtiSeconds
                        || (prevJob.MinTtiSeconds == keyJob.MinTtiSeconds && prevJob.TargetId <= keyJob.TargetId))
                    {
                        break;
                    }
                    sortedJobIndicesScratch[k + 1] = prevIdx;
                    k--;
                }
                sortedJobIndicesScratch[k + 1] = keyIdx;
            }

            // Pass 1: Lock jobs already holding an eligible dish inside CommitFinalSeconds.
            for (int i = 0; i < jobCount; i++)
            {
                int j = sortedJobIndicesScratch[i];
                int curDish = jobs[j].CurrentDishIndex;
                if (curDish < 0 || curDish >= cappedDishes)
                    continue;
                if (dishLockedScratch[curDish])
                    continue;
                if ((jobs[j].EligibleDishMask & (1u << curDish)) == 0u)
                    continue;
                if (jobs[j].MinTtiSeconds > CommitFinalSeconds)
                    continue;

                dishHolderJobScratch[curDish] = j;
                dishLockedScratch[curDish] = true;
                assignedDishByJobOut[j] = curDish;
            }

            // Pass 2: Reserve remaining soft-held eligible dishes for continuity (can still be preempted).
            for (int i = 0; i < jobCount; i++)
            {
                int j = sortedJobIndicesScratch[i];
                if (assignedDishByJobOut[j] >= 0)
                    continue;
                int curDish = jobs[j].CurrentDishIndex;
                if (curDish < 0 || curDish >= cappedDishes)
                    continue;
                if (dishLockedScratch[curDish] || dishHolderJobScratch[curDish] >= 0)
                    continue;
                if ((jobs[j].EligibleDishMask & (1u << curDish)) == 0u)
                    continue;

                dishHolderJobScratch[curDish] = j;
                assignedDishByJobOut[j] = curDish;
            }

            // Pass 3: Assign unassigned jobs shortest-TTI first.
            for (int i = 0; i < jobCount; i++)
            {
                int j = sortedJobIndicesScratch[i];
                if (assignedDishByJobOut[j] >= 0)
                    continue;

                uint mask = jobs[j].EligibleDishMask;
                if (mask == 0u)
                    continue;

                // 3a. Prefer an idle eligible dish with the smallest slew angle.
                int bestIdleDish = -1;
                float bestSlew = float.MaxValue;
                for (int d = 0; d < cappedDishes; d++)
                {
                    if (dishLockedScratch[d] || dishHolderJobScratch[d] >= 0)
                        continue;
                    if ((mask & (1u << d)) == 0u)
                        continue;

                    float slew = slewDegMatrix != null ? slewDegMatrix[j * dishCount + d] : 0f;
                    if (float.IsNaN(slew) || float.IsInfinity(slew))
                        slew = 180f;
                    if (bestIdleDish < 0 || slew < bestSlew)
                    {
                        bestSlew = slew;
                        bestIdleDish = d;
                    }
                }

                if (bestIdleDish >= 0)
                {
                    dishHolderJobScratch[bestIdleDish] = j;
                    assignedDishByJobOut[j] = bestIdleDish;
                    continue;
                }

                // 3b. No idle dish: preempt the least-urgent soft-held eligible dish if margin is met.
                int victimDish = -1;
                float worstHolderTti = -1f;
                int worstHolderTargetId = int.MinValue;
                for (int d = 0; d < cappedDishes; d++)
                {
                    if (dishLockedScratch[d])
                        continue;
                    if ((mask & (1u << d)) == 0u)
                        continue;

                    int holder = dishHolderJobScratch[d];
                    if (holder < 0)
                        continue;

                    float holderTti = jobs[holder].MinTtiSeconds;
                    if (jobs[j].MinTtiSeconds + PreemptionMarginSeconds >= holderTti)
                        continue;

                    int holderTargetId = jobs[holder].TargetId;
                    if (holderTti > worstHolderTti
                        || (holderTti == worstHolderTti && holderTargetId > worstHolderTargetId))
                    {
                        worstHolderTti = holderTti;
                        worstHolderTargetId = holderTargetId;
                        victimDish = d;
                    }
                }

                if (victimDish >= 0)
                {
                    int displaced = dishHolderJobScratch[victimDish];
                    assignedDishByJobOut[displaced] = -1;
                    dishHolderJobScratch[victimDish] = j;
                    assignedDishByJobOut[j] = victimDish;
                }
            }

            for (int d = 0; d < cappedDishes; d++)
            {
                if (dishes[d].IsBusyForeign)
                    continue;

                int holder = dishHolderJobScratch[d];
                dishTargetByDishOut[d] = holder >= 0 ? jobs[holder].TargetId : 0;
            }
        }
    }
}
