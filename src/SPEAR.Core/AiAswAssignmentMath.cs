using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Priority-ordered ASW asset classes used for taskforce- and formation-scoped
    /// submarine contact assignment: Helicopter -> MPA -> Screen Vessel -> Submarine.
    /// Lower numeric value means higher assignment priority.
    /// </summary>
    public enum AswAssetClass
    {
        None = 0,
        Helicopter = 1,
        MpaAircraft = 2,
        ScreenVessel = 3,
        Submarine = 4
    }

    public enum SonobuoySelection
    {
        None = 0,
        Passive = 1,
        Active = 2
    }

    public readonly struct AswCandidateFacts
    {
        public readonly int UnitId;
        public readonly bool IsHelicopter;
        public readonly bool IsAircraft;
        public readonly bool IsVessel;
        public readonly bool IsSubmarine;

        public readonly bool IsAlive;
        public readonly bool HasControl;
        public readonly bool IsPlayerObject;
        public readonly bool IsPlayerOverride;
        public readonly bool IsAirborne;
        public readonly bool IsEvading;
        public readonly bool IsRtbOrBingo;
        public readonly bool IsBusyHigherPriority;
        public readonly bool AlreadyInvestigating;

        public readonly bool IsCarrierOrHighValueRole;
        public readonly bool IsAewRole;
        public readonly bool IsTankerRole;
        public readonly bool IsFighterOrCapRole;
        public readonly bool IsMpaOrAswRole;
        public readonly bool IsMpaRole;
        public readonly bool IsAttackSubRole;
        public readonly bool HasActiveStrikeLoadout;

        public readonly bool HasSonar;
        public readonly bool HasDippingOrTowedSonar;
        public readonly bool HasSonobuoys;
        public readonly bool HasAswOrdnance;

        public readonly float DistanceSqUnity;

        public AswCandidateFacts(
            int unitId,
            bool isHelicopter,
            bool isAircraft,
            bool isVessel,
            bool isSubmarine,
            bool isAlive,
            bool hasControl,
            bool isPlayerObject,
            bool isPlayerOverride,
            bool isAirborne,
            bool isEvading,
            bool isRtbOrBingo,
            bool isBusyHigherPriority,
            bool alreadyInvestigating,
            bool isCarrierOrHighValueRole,
            bool isAewRole,
            bool isTankerRole,
            bool isFighterOrCapRole,
            bool isMpaOrAswRole,
            bool isMpaRole,
            bool isAttackSubRole,
            bool hasActiveStrikeLoadout,
            bool hasSonar,
            bool hasDippingOrTowedSonar,
            bool hasSonobuoys,
            bool hasAswOrdnance,
            float distanceSqUnity)
        {
            UnitId = unitId;
            IsHelicopter = isHelicopter;
            IsAircraft = isAircraft;
            IsVessel = isVessel;
            IsSubmarine = isSubmarine;
            IsAlive = isAlive;
            HasControl = hasControl;
            IsPlayerObject = isPlayerObject;
            IsPlayerOverride = isPlayerOverride;
            IsAirborne = isAirborne;
            IsEvading = isEvading;
            IsRtbOrBingo = isRtbOrBingo;
            IsBusyHigherPriority = isBusyHigherPriority;
            AlreadyInvestigating = alreadyInvestigating;
            IsCarrierOrHighValueRole = isCarrierOrHighValueRole;
            IsAewRole = isAewRole;
            IsTankerRole = isTankerRole;
            IsFighterOrCapRole = isFighterOrCapRole;
            IsMpaOrAswRole = isMpaOrAswRole;
            IsMpaRole = isMpaRole;
            IsAttackSubRole = isAttackSubRole;
            HasActiveStrikeLoadout = hasActiveStrikeLoadout;
            HasSonar = hasSonar;
            HasDippingOrTowedSonar = hasDippingOrTowedSonar;
            HasSonobuoys = hasSonobuoys;
            HasAswOrdnance = hasAswOrdnance;
            DistanceSqUnity = distanceSqUnity;
        }
    }

    /// <summary>
    /// Pure, zero-allocation helpers for taskforce-scoped ASW contact assignment,
    /// Helo/MPA MaritimePatrol gating, sonobuoy passive/active selection, and
    /// safe drop-speed/altitude clamping.
    /// </summary>
    public static class AiAswAssignmentMath
    {
        public const int MinInvestigatorsPerTrack = 1;
        public const int MaxInvestigatorsPerTrack = 2;
        public const float DefaultDropSpeedKnots = 150f;
        public const float MaxAirframeDropSpeedFraction = 0.90f;
        public const float FixedWingMinDropSpeedKnots = 60f;
        public const float FixedWingStallMargin = 1.15f;
        public const float MinSonobuoyCooldownSec = 60f;
        public const float FormationAswMaxRangeNm = 30f;

        /// <summary>
        /// Classifies an ASW candidate into its priority tier, or <see cref="AswAssetClass.None"/>
        /// when ineligible (non-ASW, carrier/CVS/CVL/ASuW_VLR, AEW, tanker, fighter/CAP,
        /// active strike-loaded non-MPA aircraft, evading, RTB/Bingo, PlayerOverride, or player-owned).
        /// </summary>
        public static AswAssetClass ClassifyCandidate(in AswCandidateFacts f)
        {
            if (!f.IsAlive || !f.HasControl || f.IsPlayerObject || f.IsPlayerOverride)
                return AswAssetClass.None;

            if (f.IsEvading || f.IsRtbOrBingo || f.IsBusyHigherPriority || f.AlreadyInvestigating)
                return AswAssetClass.None;

            if (f.IsCarrierOrHighValueRole || f.IsAewRole || f.IsTankerRole || f.IsFighterOrCapRole)
                return AswAssetClass.None;

            if (!IsFinite(f.DistanceSqUnity) || f.DistanceSqUnity < 0f)
                return AswAssetClass.None;

            if (f.IsHelicopter)
            {
                if (!f.IsAirborne)
                    return AswAssetClass.None;
                // Exclude strike-loaded helicopters unless carrying dedicated ASW buoys/ordnance.
                if (f.HasActiveStrikeLoadout && !f.HasSonobuoys && !f.HasAswOrdnance)
                    return AswAssetClass.None;
                if (f.HasSonar || f.HasDippingOrTowedSonar || f.HasSonobuoys || f.HasAswOrdnance)
                    return AswAssetClass.Helicopter;
                return AswAssetClass.None;
            }

            if (f.IsAircraft)
            {
                if (!f.IsAirborne)
                    return AswAssetClass.None;
                if (f.HasActiveStrikeLoadout && !f.IsMpaRole)
                    return AswAssetClass.None;
                // Require actual ASW equipment (buoys, torpedoes/depth charges, or dipping/towed sonar)
                // so an unarmed/ferry or pure-AShM MPA cannot outrank an armed ASW screen vessel.
                bool hasAswKit = f.HasSonobuoys || f.HasAswOrdnance || f.HasDippingOrTowedSonar;
                if (hasAswKit && (f.IsMpaRole || f.IsMpaOrAswRole || f.HasSonobuoys))
                    return AswAssetClass.MpaAircraft;
                return AswAssetClass.None;
            }

            if (f.IsVessel)
            {
                if (!f.HasSonar)
                    return AswAssetClass.None;
                return AswAssetClass.ScreenVessel;
            }

            if (f.IsSubmarine)
            {
                if (!f.IsAttackSubRole || !f.HasSonar)
                    return AswAssetClass.None;
                return AswAssetClass.Submarine;
            }

            return AswAssetClass.None;
        }

        /// <summary>
        /// Returns true when candidate A strictly outranks candidate B:
        /// 1. Higher asset-class priority (Helo &lt; MPA &lt; Screen Vessel &lt; Sub).
        /// 2. Shorter plotted distance squared.
        /// 3. Deterministic lower UnitId tie-break.
        /// </summary>
        public static bool Outranks(
            AswAssetClass classA, float distSqA, int unitIdA,
            AswAssetClass classB, float distSqB, int unitIdB)
        {
            if (classA == AswAssetClass.None)
                return false;
            if (classB == AswAssetClass.None)
                return true;

            if (classA != classB)
                return (int)classA < (int)classB;

            if (distSqA != distSqB)
                return distSqA < distSqB;

            return unitIdA < unitIdB;
        }

        /// <summary>
        /// Computes the taskforce-scoped investigator cap for a submarine contact (always 1..2).
        /// Assigns a second investigator only when the contact is confirmed hostile and extra
        /// idle ASW assets exist in the taskforce.
        /// </summary>
        public static int ComputeInvestigatorCap(bool isConfirmedHostile, bool hasExtraIdleAssets)
        {
            if (isConfirmedHostile && hasExtraIdleAssets)
                return MaxInvestigatorsPerTrack;
            return MinInvestigatorsPerTrack;
        }

        public static bool CanAssignMoreInvestigators(int currentTaskforceInvestigators, bool isConfirmedHostile, bool hasExtraIdleAssets)
        {
            if (currentTaskforceInvestigators < 0)
                return true;
            int cap = ComputeInvestigatorCap(isConfirmedHostile, hasExtraIdleAssets);
            return currentTaskforceInvestigators < cap;
        }

        /// <summary>
        /// Selects passive sonobuoys first; falls back to active sonobuoys only when no passive
        /// buoys remain and EMCON is off. Never drops under Weapons Hold or PlayerOverride.
        /// </summary>
        public static SonobuoySelection SelectSonobuoy(
            bool hasPassive,
            int passiveAmmo,
            bool hasActive,
            int activeAmmo,
            bool emconActive,
            bool weaponsHold,
            bool playerOverride)
        {
            if (weaponsHold || playerOverride)
                return SonobuoySelection.None;

            if (hasPassive && passiveAmmo > 0)
                return SonobuoySelection.Passive;

            if (hasActive && activeAmmo > 0 && !emconActive)
                return SonobuoySelection.Active;

            return SonobuoySelection.None;
        }

        public static bool ShouldEnableSurfaceSearchRadar(
            bool emconActive,
            bool excludeFromAiRadarRoutine,
            bool playerOverride)
        {
            return !emconActive && !excludeFromAiRadarRoutine && !playerOverride;
        }

        public static bool ShouldEnterAiMpaMaritimePatrol(
            bool isPlayerObject,
            bool hasControl,
            bool playerOverride,
            bool isMpaRole,
            float distToWaypointUnity,
            float orbitRadiusUnity)
        {
            return ShouldEnterAiMpaMaritimePatrol(
                isPlayerObject,
                hasControl,
                playerOverride,
                isMpaRole,
                isExcludedRole: false,
                isRtbOrRefuelOrAttack: false,
                distToWaypointUnity,
                orbitRadiusUnity);
        }

        public static bool ShouldEnterAiMpaMaritimePatrol(
            bool isPlayerObject,
            bool hasControl,
            bool playerOverride,
            bool isMpaRole,
            bool isExcludedRole,
            bool isRtbOrRefuelOrAttack,
            float distToWaypointUnity,
            float orbitRadiusUnity)
        {
            if (isPlayerObject || !hasControl || playerOverride || !isMpaRole || isExcludedRole || isRtbOrRefuelOrAttack)
                return false;
            if (!IsFinite(distToWaypointUnity) || !IsFinite(orbitRadiusUnity) || orbitRadiusUnity <= 0f)
                return false;
            return distToWaypointUnity >= 0f && distToWaypointUnity < 1.1f * orbitRadiusUnity;
        }

        /// <summary>
        /// Clamps sonobuoy drop airspeed to a safe airframe envelope instead of hardcoding 150 kt.
        /// </summary>
        public static float ClampSonobuoyDropSpeedKnots(
            float desiredKnots,
            float stallSpeedKnots,
            float maxSpeedKnots,
            bool isHelicopter)
        {
            float target = IsFinite(desiredKnots) && desiredKnots > 0f
                ? desiredKnots
                : DefaultDropSpeedKnots;

            float maxSafe = IsFinite(maxSpeedKnots) && maxSpeedKnots > 0f
                ? maxSpeedKnots * MaxAirframeDropSpeedFraction
                : target;

            float minSafe;
            if (isHelicopter)
            {
                minSafe = 0f;
            }
            else
            {
                float stallFloor = IsFinite(stallSpeedKnots) && stallSpeedKnots > 0f
                    ? stallSpeedKnots * FixedWingStallMargin
                    : 0f;
                minSafe = stallFloor > FixedWingMinDropSpeedKnots ? stallFloor : FixedWingMinDropSpeedKnots;
            }

            if (minSafe > maxSafe)
                return maxSafe;

            if (target < minSafe)
                return minSafe;
            if (target > maxSafe)
                return maxSafe;
            return target;
        }

        /// <summary>
        /// Clamps sonobuoy launch altitude to a valid finite band within [minSafeAltUnity, maxCeilingUnity].
        /// </summary>
        public static float ClampSonobuoyDropAltitudeUnity(
            float minLaunchAltUnity,
            float maxLaunchAltUnity,
            float minSafeAltUnity,
            float fallbackAltUnity,
            float maxCeilingUnity = 0f)
        {
            float floor = IsFinite(minSafeAltUnity) && minSafeAltUnity > 0f ? minSafeAltUnity : 0f;
            float hasCeil = IsFinite(maxCeilingUnity) && maxCeilingUnity > 0f ? 1f : 0f;
            float ceil = hasCeil > 0f ? maxCeilingUnity * 0.90f : 0f;
            if (hasCeil > 0f && ceil < floor)
                ceil = floor;

            float fallback = IsFinite(fallbackAltUnity) && fallbackAltUnity > floor ? fallbackAltUnity : floor;

            bool minValid = IsFinite(minLaunchAltUnity) && minLaunchAltUnity > 0f;
            bool maxValid = IsFinite(maxLaunchAltUnity) && maxLaunchAltUnity > 0f;

            float alt;
            if (minValid && maxValid)
            {
                float lo = minLaunchAltUnity <= maxLaunchAltUnity ? minLaunchAltUnity : maxLaunchAltUnity;
                float hi = minLaunchAltUnity <= maxLaunchAltUnity ? maxLaunchAltUnity : minLaunchAltUnity;
                alt = 0.5f * (lo + hi);
            }
            else if (minValid)
            {
                alt = minLaunchAltUnity;
            }
            else if (maxValid)
            {
                alt = maxLaunchAltUnity;
            }
            else
            {
                alt = fallback;
            }

            if (alt < floor)
                alt = floor;
            if (hasCeil > 0f && alt > ceil)
                alt = ceil;
            return alt;
        }

        public static float ComputeSonobuoyCooldownSec(float ammoLifeTimeSec, float defaultIntervalSec)
        {
            bool lifeValid = IsFinite(ammoLifeTimeSec) && ammoLifeTimeSec > 0f;
            bool defaultValid = IsFinite(defaultIntervalSec) && defaultIntervalSec > 0f;

            float interval;
            if (lifeValid && defaultValid)
                interval = ammoLifeTimeSec < defaultIntervalSec ? ammoLifeTimeSec : defaultIntervalSec;
            else if (lifeValid)
                interval = ammoLifeTimeSec;
            else if (defaultValid)
                interval = defaultIntervalSec;
            else
                interval = MinSonobuoyCooldownSec;

            return interval < MinSonobuoyCooldownSec ? MinSonobuoyCooldownSec : interval;
        }

        public static int ComputeSafeSalvoUpperBound(int ammoCount, int minSalvo = 3, int maxSalvo = 5)
        {
            if (ammoCount <= 0)
                return 0;

            int minS = minSalvo < 1 ? 1 : minSalvo;
            int maxS = maxSalvo < minS ? minS : maxSalvo;
            if (ammoCount <= minS)
                return ammoCount;

            return ammoCount < maxS ? ammoCount : maxS;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
