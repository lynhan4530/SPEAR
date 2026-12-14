using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    // All timings and thresholds are gameplay estimates. Distances are nautical miles.
    public static class AutoEwMath
    {
        public const float ThermalCutoff = 0.85f;

        private static float Delay(float orient) => orient > 1f ? Math.Min(3.5f, orient) : 1f;
        private static int Tier(int skill) => Math.Min(4, Math.Max(0, skill));

        public static float ComputeDecisionIntervalSec(int crewTier, int unitId, int decisionStep, float c2OrientMult = 1f)
        {
            uint hash = unchecked((uint)unitId * 2654435761u + (uint)decisionStep * 2246822519u);
            hash = unchecked((hash ^ (hash >> 16)) * 3266489917u);
            float jitter = ((hash ^ (hash >> 16)) & 65535u) * (3f / 65535f) - 1.5f;
            return (30f - 4f * Tier(crewTier) + jitter) * Delay(c2OrientMult);
        }

        public static float ComputeUrgentIntervalSec(int crewTier, float c2OrientMult = 1f) =>
            (8f - Tier(crewTier)) * Delay(c2OrientMult);

        public static RadarEnergyMode EvaluateRadarPosture(bool hasHostileContact, bool hasRwrWarning,
            bool isJammed, float worstRangeLossPct, bool hasProbableInboundArm,
            bool hasOffCorridorThreat, bool isBurnThroughCappedByJamBus)
        {
            if (!hasHostileContact && !isJammed && !hasRwrWarning) return RadarEnergyMode.Lpi;
            return isJammed && worstRangeLossPct >= 25f && !hasProbableInboundArm &&
                !hasOffCorridorThreat && !isBurnThroughCappedByJamBus
                ? RadarEnergyMode.BurnThrough : RadarEnergyMode.Balanced;
        }

        public static (bool noChange, JammerEnergyMode mode, JammerFocusBand band) EvaluateJammerFocusAndMode(
            bool isPureC2AttackMode, bool shotCallerControlsBand, bool hasInboundRfMissileSalvo,
            float nearestInboundMissileNm, bool hasActiveFcrOrSamThreat, bool isRadiating)
        {
            // Prepare the allocation even in standby. Only Surge requires a live transmission.
            if (isPureC2AttackMode || (shotCallerControlsBand &&
                !(hasInboundRfMissileSalvo && nearestInboundMissileNm <= 12f)))
                return (true, default, default);
            if (hasInboundRfMissileSalvo && nearestInboundMissileNm <= 25f)
                return (false, JammerEnergyMode.Spot, JammerFocusBand.MissileSeekers);
            if (hasActiveFcrOrSamThreat)
                return (false, JammerEnergyMode.Spot, JammerFocusBand.FireControl);
            return (false, JammerEnergyMode.Wide, JammerFocusBand.Auto);
        }

        public static AirbornePodStrategy EvaluatePodStrategy(bool isActivelyJamming, float nearestHostileSamNm,
            int screenedFriendlyCount, int threatBearingCount, int totalOffensivePods)
        {
            if (!isActivelyJamming) return AirbornePodStrategy.EcoLoiter;
            if (threatBearingCount >= 2 && totalOffensivePods >= 2) return AirbornePodStrategy.AutoSplit;
            return screenedFriendlyCount > 0 || nearestHostileSamNm <= 55f
                ? AirbornePodStrategy.FullCorridor : AirbornePodStrategy.AutoSplit;
        }

        // null means leave every radar untouched, including any pending restoration.
        public static bool? EvaluateQuietJamming(bool isTacticalFighterBus, bool isActivelyJamming,
            float nearestHostileAirNm, bool isStrictEmcon) =>
            isTacticalFighterBus && !isStrictEmcon ? isActivelyJamming && nearestHostileAirNm > 15f : (bool?)null;

        public static bool EvaluateJammerSurge(bool isRadiating, bool isSurging, bool isOverheated,
            float heat, bool hasInboundRfMissileSalvo, float nearestInboundMissileNm,
            int screenedFriendlyCount, float nearestHostileSamNm, bool isPureC2AttackMode)
        {
            bool highStakes = (hasInboundRfMissileSalvo && nearestInboundMissileNm <= 25f) ||
                (!isPureC2AttackMode && screenedFriendlyCount > 0 && nearestHostileSamNm <= 55f);
            return isRadiating && !isOverheated && heat < ThermalCutoff && highStakes &&
                (isSurging || heat <= 0.40f);
        }
    }
}
