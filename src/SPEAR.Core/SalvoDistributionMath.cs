using System;

namespace SPEAR.Core
{
    public readonly struct SalvoCandidate
    {
        public readonly int TargetUid;
        public readonly double SignalValue;
        public readonly float ObservedRcs;
        public readonly float RangeU;
        public readonly float SignedBearingOffsetDeg;
        public readonly bool IsSinking;

        public SalvoCandidate(
            int targetUid,
            double signalValue,
            float observedRcs,
            float rangeU,
            float signedBearingOffsetDeg,
            bool isSinking)
        {
            TargetUid = targetUid;
            SignalValue = signalValue;
            ObservedRcs = observedRcs;
            RangeU = rangeU;
            SignedBearingOffsetDeg = signedBearingOffsetDeg;
            IsSinking = isSinking;
        }
    }

    /// <summary>
    /// Zero-GC anti-ship salvo selection math.
    /// - Conventional AShMs (Harpoon/Exocet/YJ-83/Kh-35): BOL-only pre-launch search-box stagger
    ///   (zero mid-flight sibling communication, zero sinking-hull discrimination).
    /// - Verified collaborative swarm weapons (AGM-158C LRASM): observed-RCS soft caps + ATR
    ///   sinking-wreck deprioritization (zero hidden displacement peeking).
    /// </summary>
    public static class SalvoDistributionMath
    {
        /// <summary>
        /// Pre-launch fire-control search-box stagger for Bearing-Only (BOL) conventional AShM salvos.
        /// Slot pattern (mod 5): 0=Center, 1=Port (+35%), 2=Starboard (+35%), 3=Near (+35%), 4=Far (+35%).
        /// Returns index into <paramref name="candidates"/>, or -1 if empty.
        /// </summary>
        public static int SelectBolStaggerTarget(ReadOnlySpan<SalvoCandidate> candidates, int salvoSlotIndex)
        {
            int count = candidates.Length;
            if (count <= 0) return -1;
            if (count == 1) return 0;

            int pattern = ((salvoSlotIndex % 5) + 5) % 5;

            float sumBearing = 0f;
            float sumRange = 0f;
            for (int i = 0; i < count; i++)
            {
                sumBearing += candidates[i].SignedBearingOffsetDeg;
                sumRange += candidates[i].RangeU;
            }
            float avgBearing = sumBearing / count;
            float avgRange = sumRange / count;

            int bestIdx = 0;
            double bestScore = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                ref readonly SalvoCandidate c = ref candidates[i];
                double score = c.SignalValue > 0.0 ? c.SignalValue : 1e-12;

                switch (pattern)
                {
                    case 1: // Port-biased search gate
                        if (c.SignedBearingOffsetDeg < avgBearing - 0.5f)
                            score *= 1.35;
                        break;
                    case 2: // Starboard-biased search gate
                        if (c.SignedBearingOffsetDeg > avgBearing + 0.5f)
                            score *= 1.35;
                        break;
                    case 3: // Near-range search gate
                        if (c.RangeU < avgRange * 0.98f)
                            score *= 1.35;
                        break;
                    case 4: // Far-range search gate
                        if (c.RangeU > avgRange * 1.02f)
                            score *= 1.35;
                        break;
                    case 0:
                    default:
                        break;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        /// <summary>
        /// Verified Weapon Data Link collaborative swarm selection (AGM-158C LRASM only).
        /// Uses strictly observed radar RCS (never hidden displacement) to compute soft saturation caps
        /// and applies a 0.15x ATR penalty to sinking wrecks when an intact ship is in-cone.
        /// </summary>
        public static int SelectCollaborativeSwarmTarget(
            ReadOnlySpan<SalvoCandidate> candidates,
            ReadOnlySpan<int> siblingCounts,
            int stickyTargetUid)
        {
            int count = candidates.Length;
            if (count <= 0) return -1;
            if (count == 1) return 0;

            float maxRcs = 0f;
            bool anyIntact = false;
            for (int i = 0; i < count; i++)
            {
                if (candidates[i].ObservedRcs > maxRcs)
                    maxRcs = candidates[i].ObservedRcs;
                if (!candidates[i].IsSinking)
                    anyIntact = true;
            }
            if (maxRcs < 1f) maxRcs = 1f;

            // Preserve sticky target if it is still intact (or no intact ships remain) and under soft cap.
            if (stickyTargetUid != 0)
            {
                for (int i = 0; i < count; i++)
                {
                    ref readonly SalvoCandidate c = ref candidates[i];
                    if (c.TargetUid != stickyTargetUid) continue;
                    if (anyIntact && c.IsSinking) break;
                    int sibs = i < siblingCounts.Length ? siblingCounts[i] : 0;
                    int cap = ComputeObservedRcsSoftCap(c.ObservedRcs, maxRcs);
                    if (sibs < cap)
                        return i;
                    break;
                }
            }

            int bestIdx = 0;
            double bestScore = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                ref readonly SalvoCandidate c = ref candidates[i];
                double score = c.SignalValue > 0.0 ? c.SignalValue : 1e-12;
                int sibs = i < siblingCounts.Length ? siblingCounts[i] : 0;
                int cap = ComputeObservedRcsSoftCap(c.ObservedRcs, maxRcs);

                if (sibs >= cap)
                {
                    // Strongly overflow to under-cap ships
                    score *= 0.08 / (1 + (sibs - cap));
                }
                else if (sibs > 0)
                {
                    // Gentle spread bias as sibling count approaches cap
                    score *= 1.0 / (1.0 + 0.35 * sibs);
                }

                if (anyIntact && c.IsSinking)
                    score *= 0.15;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        public static int ComputeObservedRcsSoftCap(float observedRcs, float maxObservedRcs)
        {
            float rel = maxObservedRcs > 1f ? observedRcs / maxObservedRcs : 1f;
            if (observedRcs >= 5000f || (observedRcs >= 1500f && rel >= 0.75f))
                return 5;
            if (observedRcs >= 300f)
                return 3;
            return 2;
        }
    }
}
