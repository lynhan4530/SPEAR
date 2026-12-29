using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Pure helpers for FlightDeckTask launch-count accounting, Alert-5 reserve quotas,
    /// replenishment discipline, threat-driven even-section CAP scaling, honest intercept
    /// kinematics, and 2-ship vs 4-ship section sizing.
    /// </summary>
    public static class AirOpsCapAndAlertMath
    {
        public const int MinTotalFightersForAlert5 = 6;
        public const int MinAlert5Quota = 2;
        public const int MaxAlert5Quota = 4;
        public const float MaxAlert5ReadyUpSec = 300f;
        public const float MinAlert5ReplenishSec = 1200f;
        public const float MaxAlert5ReplenishSec = 1800f;
        public const float DefaultAlert5ReplenishSec = 1500f;

        public static int CountTaskAircraft(bool isPendingLaunchTask, int pendingLaunchCount)
        {
            if (!isPendingLaunchTask)
                return 1;
            return pendingLaunchCount > 1 ? pendingLaunchCount : 1;
        }

        /// <summary>
        /// Alert-5 reserve quota for both carriers and land airbases:
        /// totalFighters >= 6 => even floor of Clamp(Floor(totalFighters * 0.25), 2, 4) (2 or 4),
        /// capped by available deck/pad fighters and leaving at least 2 fighters for airborne CAP when totalFighters == 6.
        /// </summary>
        public static int ComputeAlert5Quota(int totalFighters, int availableDeckOrPadFighters)
        {
            if (totalFighters < MinTotalFightersForAlert5 || availableDeckOrPadFighters <= 0)
                return 0;

            int raw = (int)Math.Floor(totalFighters * 0.25);
            int clamped = Math.Clamp(raw, MinAlert5Quota, MaxAlert5Quota);
            int evenQuota = clamped >= 4 ? 4 : 2;

            // Never lock out a 6-fighter deck from holding at least 1 airborne 2-ship CAP section.
            int maxKeepingReliefCap = Math.Max(0, totalFighters - 2);
            if (evenQuota > maxKeepingReliefCap)
                evenQuota = (maxKeepingReliefCap / 2) * 2;

            int cappedByDeck = Math.Min(evenQuota, availableDeckOrPadFighters);
            if (cappedByDeck < 2)
                return 0;
            return (cappedByDeck / 2) * 2;
        }

        public static int ComputeAvailableForRoutine(int onDeckFighters, int currentReadyAlert5Count)
        {
            int deck = Math.Max(0, onDeckFighters);
            int reserved = Math.Max(0, currentReadyAlert5Count);
            return Math.Max(0, deck - reserved);
        }

        public static float ComputeAlert5ReadyUpSec(float vanillaAiPreparedDurationSec)
        {
            if (float.IsNaN(vanillaAiPreparedDurationSec) || float.IsInfinity(vanillaAiPreparedDurationSec))
                return MaxAlert5ReadyUpSec;
            if (vanillaAiPreparedDurationSec <= 0f)
                return 0f;
            return Math.Min(MaxAlert5ReadyUpSec, vanillaAiPreparedDurationSec);
        }

        public static float ComputeAlert5ReplenishSec(
            float baseCycleSec = DefaultAlert5ReplenishSec,
            float flightDeckTimingsMultiplier = 1f)
        {
            float clampedBase = (float.IsNaN(baseCycleSec) || float.IsInfinity(baseCycleSec))
                ? DefaultAlert5ReplenishSec
                : Math.Clamp(baseCycleSec, MinAlert5ReplenishSec, MaxAlert5ReplenishSec);

            float mult = AirOpsStrikePlanMath.SanitizeTimingsMultiplier(flightDeckTimingsMultiplier);
            if (mult >= 1000f)
                return 10f;

            return Math.Max(60f, clampedBase / mult);
        }

        public static int CeilToEven(int value)
        {
            if (value <= 0)
                return 0;
            return (value & 1) == 0 ? value : value + 1;
        }

        public static int FloorToEven(int value)
        {
            if (value <= 1)
                return 0;
            return (value / 2) * 2;
        }

        /// <summary>
        /// Threat-driven even-section CAP sizing. Fixes vanilla's bug where
        /// hostileAir == 0 &amp;&amp; inboundMissiles &gt; 0 clamped desired CAP down to 2.
        /// </summary>
        public static int ComputeDesiredCap(
            int hostileAirCount,
            int inboundMissileCount,
            int sustainableNonAlert5Cap,
            bool isNightCapable,
            int basePeacetimeCap = 2)
        {
            if (!isNightCapable || sustainableNonAlert5Cap <= 0)
                return 0;

            int air = Math.Max(0, hostileAirCount);
            int msl = Math.Max(0, inboundMissileCount);
            int baseline = Math.Max(0, basePeacetimeCap);

            int threatDemand = air * 2 + (msl > 0 ? Math.Max(2, CeilToEven(msl)) : 0);
            int rawDesired = Math.Max(CeilToEven(baseline), CeilToEven(threatDemand));

            int maxEven = FloorToEven(sustainableNonAlert5Cap);
            if (maxEven >= 2)
                return Math.Clamp(rawDesired, 0, maxEven);

            return rawDesired > 0 ? Math.Min(sustainableNonAlert5Cap, 1) : 0;
        }

        /// <summary>
        /// Sizes dynamic launch sections: 2-ship cap on decks with &lt;= 2 launch points/catapults,
        /// 4-ship division when &gt;= 4 identical ready aircraft exist and deck has &gt; 2 launch points.
        /// Odd remainder of 3 launches as 3 on large decks (or 2 then 1 on smaller decks).
        /// </summary>
        public static int ComputeStrikeSectionSize(
            int remainingToLaunch,
            int identicalReadyOnDeck,
            int deckLaunchPointCount)
        {
            int remaining = Math.Max(0, remainingToLaunch);
            int ready = Math.Max(0, identicalReadyOnDeck);
            int available = Math.Min(remaining, ready);
            if (available <= 0)
                return 0;

            if (deckLaunchPointCount > 2)
            {
                if (available >= 4)
                    return 4;
                if (available == 3)
                    return 3;
                if (available == 2)
                    return 2;
                return 1;
            }

            return available >= 2 ? 2 : 1;
        }

        public static int ComputeCapSectionSize(int neededFighters, int availableFighters)
        {
            int n = Math.Min(Math.Max(0, neededFighters), Math.Max(0, availableFighters));
            if (n >= 2)
                return 2;
            return n == 1 ? 1 : 0;
        }

        /// <summary>
        /// Honest kinematics-only inbound check (zero target-object or seeker-FOV peeks).
        /// </summary>
        public static bool IsKinematicsThreatInbound(
            float distanceUnity,
            float defenseZoneRadiusUnity,
            float closeThreatRadiusUnity,
            float noseOffAngleDeg,
            float maxInboundAngleDeg = 60f)
        {
            if (float.IsNaN(distanceUnity) || float.IsInfinity(distanceUnity) || distanceUnity < 0f)
                return false;
            if (float.IsNaN(defenseZoneRadiusUnity) || float.IsInfinity(defenseZoneRadiusUnity) || defenseZoneRadiusUnity <= 0f)
                return false;
            if (distanceUnity > defenseZoneRadiusUnity)
                return false;

            float closeR = (float.IsNaN(closeThreatRadiusUnity) || float.IsInfinity(closeThreatRadiusUnity) || closeThreatRadiusUnity < 0f)
                ? 0f
                : closeThreatRadiusUnity;
            if (distanceUnity <= closeR)
                return true;

            if (float.IsNaN(noseOffAngleDeg) || float.IsInfinity(noseOffAngleDeg))
                return false;

            return noseOffAngleDeg <= Math.Clamp(maxInboundAngleDeg, 5f, 120f);
        }
    }
}
