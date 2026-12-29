using System;

namespace SPEAR.Core
{
    public enum EwStandoffAction
    {
        Hold = 0,
        ShiftBack = 1,
        ShiftForward = 2,
        EmergencyPullback = 3
    }

    public readonly struct EwStandoffDecision
    {
        public readonly EwStandoffAction Action;
        public readonly float DesiredStandoffNm;
        public readonly bool UseTightPreset;

        public EwStandoffDecision(EwStandoffAction action, float desiredStandoffNm, bool useTightPreset)
        {
            Action = action;
            DesiredStandoffNm = desiredStandoffNm;
            UseTightPreset = useTightPreset;
        }
    }

    public readonly struct HeloEvadeCommand
    {
        public readonly float SafeAltMeters;
        public readonly float BreakCourseDeg;

        public HeloEvadeCommand(float safeAltMeters, float breakCourseDeg)
        {
            SafeAltMeters = safeAltMeters;
            BreakCourseDeg = breakCourseDeg;
        }
    }

    /// <summary>
    /// Pure, zero-allocation math for IR dry-thrust discipline, RCS stealth aspect &amp; bay-door
    /// discipline, threat-WEZ-aware EW standoff positioning, reactive anti-ARM blinking,
    /// surface ship chaff-seduction wind turns, and helicopter NOE missile evasion.
    /// </summary>
    public static class AiSignatureAndDefenseMath
    {
        public const float DefaultShipWezFallbackNm = 28.0f;
        public const float DefaultLandWezFallbackNm = 16.0f;
        public const float MinStandoffWezNm = 8.0f;
        public const float MaxStandoffWezNm = 220.0f;
        public const float DefaultFrontalAspectOffsetDeg = 25.0f;
        public const float DefaultBayOpenLeadFactor = 1.02f;
        public const float DefaultBayOpenMinLeadNm = 0.50f;
        public const float DefaultHeloSeaFloorMeters = 15.0f;
        public const float DefaultHeloLandFloorMeters = 25.0f;
        public const float DefaultHeloBreakOffsetDeg = 95.0f;
        public const float DefaultChaffWindHysteresisKt = 1.5f;

        public static bool ShouldClampToDryThrust(
            bool inEvasion,
            bool inActiveIntercept,
            bool isPlayerSpeedLocked)
        {
            return !inEvasion && !inActiveIntercept && !isPlayerSpeedLocked;
        }

        public static int ComputeClampedDryStep(int currentZeroBasedTelegraph, int maxDryStep)
        {
            int safeMax = maxDryStep > 0 ? maxDryStep : 0;
            int safeCur = currentZeroBasedTelegraph > 0 ? currentZeroBasedTelegraph : 0;
            return safeCur > safeMax ? safeMax : safeCur;
        }

        /// <summary>
        /// Biases heading to remain within +/- maxAspectOffsetDeg of bearingToThreatDeg,
        /// preserving the current heading when already inside the frontal cone to avoid oscillation.
        /// </summary>
        public static float ComputeFrontalAspectSteeringDeg(
            float currentHeadingDeg,
            float bearingToThreatDeg,
            float maxAspectOffsetDeg)
        {
            if (!float.IsFinite(bearingToThreatDeg))
                return float.IsFinite(currentHeadingDeg) ? Wrap360(currentHeadingDeg) : 0f;

            float safeCurrent = float.IsFinite(currentHeadingDeg) ? Wrap360(currentHeadingDeg) : Wrap360(bearingToThreatDeg);
            float safeMaxOffset = float.IsFinite(maxAspectOffsetDeg) ? Clamp(maxAspectOffsetDeg, 0f, 60f) : DefaultFrontalAspectOffsetDeg;
            float delta = WrapDelta180(safeCurrent - bearingToThreatDeg);
            if (MathF.Abs(delta) <= safeMaxOffset)
                return safeCurrent;

            float sign = delta >= 0f ? 1f : -1f;
            return Wrap360(bearingToThreatDeg + sign * safeMaxOffset);
        }

        /// <summary>
        /// Keeps internal weapon bay doors closed while outside the launch envelope (with small lead margin),
        /// unless a weapon is already locked/in-salvo or inputs are invalid (fail-open to never deadlock firing).
        /// </summary>
        public static bool ShouldHoldBayDoorsClosed(
            float distNm,
            float launchEnvelopeMaxNm,
            bool isWeaponLockedOrInSalvo,
            float leadMarginFactor = DefaultBayOpenLeadFactor,
            float minLeadNm = DefaultBayOpenMinLeadNm)
        {
            if (isWeaponLockedOrInSalvo)
                return false;
            if (!float.IsFinite(distNm) || !float.IsFinite(launchEnvelopeMaxNm) || launchEnvelopeMaxNm <= 0f)
                return false;

            float safeLead = (float.IsFinite(leadMarginFactor) && leadMarginFactor >= 1.0f)
                ? leadMarginFactor
                : DefaultBayOpenLeadFactor;
            float safeMinLeadNm = (float.IsFinite(minLeadNm) && minLeadNm >= 0f)
                ? minLeadNm
                : DefaultBayOpenMinLeadNm;

            float openThresholdNm = MathF.Max(launchEnvelopeMaxNm * safeLead, launchEnvelopeMaxNm + safeMinLeadNm);
            return distNm > openThresholdNm;
        }

        /// <summary>
        /// Estimates SAM threat WEZ strictly from PlottingTable-identified platform metadata,
        /// falling back to conservative domain defaults when unidentified. Never reads hidden ammo counts.
        /// </summary>
        public static float ComputeStandoffWezEstimateNm(
            bool isIdentified,
            bool isVessel,
            float catalogSamMaxRangeNm,
            float fallbackShipNm = DefaultShipWezFallbackNm,
            float fallbackLandNm = DefaultLandWezFallbackNm)
        {
            if (isIdentified && float.IsFinite(catalogSamMaxRangeNm) && catalogSamMaxRangeNm > 0f)
                return Clamp(catalogSamMaxRangeNm, MinStandoffWezNm, MaxStandoffWezNm);

            float fallback = isVessel ? fallbackShipNm : fallbackLandNm;
            if (!float.IsFinite(fallback) || fallback <= 0f)
                fallback = isVessel ? DefaultShipWezFallbackNm : DefaultLandWezFallbackNm;
            return Clamp(fallback, MinStandoffWezNm, MaxStandoffWezNm);
        }

        public static EwStandoffDecision ComputeEwStandoffDecision(
            bool hasRwrLockOrLaunch,
            float distToThreatNm,
            float estWezNm,
            float jammerMaxRangeNm)
        {
            float safeWez = float.IsFinite(estWezNm) && estWezNm > 0f
                ? Clamp(estWezNm, MinStandoffWezNm, MaxStandoffWezNm)
                : DefaultShipWezFallbackNm;
            float safeJamMax = float.IsFinite(jammerMaxRangeNm) && jammerMaxRangeNm > 0f
                ? jammerMaxRangeNm
                : 60.0f;
            float safeDist = float.IsFinite(distToThreatNm) && distToThreatNm >= 0f
                ? distToThreatNm
                : safeWez + 10.0f;

            float safeFloor = MathF.Max(safeWez + 6.0f, 22.0f);
            float safeCeil = MathF.Max(safeJamMax * 0.85f, safeFloor);
            float nominal = Clamp(safeJamMax * 0.55f, safeFloor, safeCeil);
            bool tightPreset = safeJamMax < 45.0f || nominal < 28.0f;

            // Active RWR lock/launch inside or near estimated WEZ forces pullback to a bounded standoff target
            // (never ratchet outward by safeDist + 8 forever on repeated ticks).
            if (hasRwrLockOrLaunch && safeDist <= safeWez * 1.15f)
            {
                float targetPullbackNm = safeWez + 10.0f;
                if (safeDist < targetPullbackNm - 1.0f)
                    return new EwStandoffDecision(EwStandoffAction.EmergencyPullback, targetPullbackNm, tightPreset);
                return new EwStandoffDecision(EwStandoffAction.Hold, targetPullbackNm, tightPreset);
            }

            if (safeDist < nominal - 8.0f)
                return new EwStandoffDecision(EwStandoffAction.ShiftBack, nominal, tightPreset);

            if (safeDist > safeJamMax * 0.90f && safeDist > safeFloor + 6.0f)
                return new EwStandoffDecision(EwStandoffAction.ShiftForward, nominal, tightPreset);

            return new EwStandoffDecision(EwStandoffAction.Hold, nominal, tightPreset);
        }

        /// <summary>
        /// Authorizes reactive anti-ARM air-search radar blinking only for non-AAW picket ships
        /// and airborne AEW aircraft facing an identified ARM launch with no inbound AShM/missile threat.
        /// Never blinds AAW vessels actively defending against inbound missiles.
        /// </summary>
        public static bool ShouldBlinkRadarForArm(
            bool isProtectedAawVessel,
            bool hasInboundAshmThreat,
            bool isIdentifiedArmLaunch,
            bool isAirborneAew)
        {
            if (!isIdentifiedArmLaunch)
                return false;
            if (hasInboundAshmThreat)
                return false;
            if (isProtectedAawVessel && !isAirborneAew)
                return false;
            return true;
        }

        public static void ComputeAntiArmBlinkPhase(
            double nowSec,
            double cycleStartSec,
            float offSeconds,
            float onSeconds,
            float maxTotalWindowSec,
            out bool shouldBeOff,
            out bool windowExpired)
        {
            double elapsed = (double.IsFinite(nowSec) && double.IsFinite(cycleStartSec) && nowSec >= cycleStartSec)
                ? (nowSec - cycleStartSec)
                : 0.0;
            float safeOff = float.IsFinite(offSeconds) && offSeconds > 1.0f ? offSeconds : 12.0f;
            float safeOn = float.IsFinite(onSeconds) && onSeconds > 0.5f ? onSeconds : 5.0f;
            float safeWindow = float.IsFinite(maxTotalWindowSec) && maxTotalWindowSec > safeOff
                ? maxTotalWindowSec
                : 45.0f;

            if (elapsed >= safeWindow)
            {
                shouldBeOff = false;
                windowExpired = true;
                return;
            }

            windowExpired = false;
            double period = safeOff + safeOn;
            double phase = elapsed % period;
            shouldBeOff = phase < safeOff;
        }

        /// <summary>
        /// Computes a broadside chaff-seduction course relative to the inbound RF missile bearing,
        /// choosing the turn direction whose relative wind carries the chaff bloom across the seeker
        /// line-of-sight (maximizing lateral drift separation). Falls back to smallest turn from
        /// currentCourseDeg in calm/symmetric wind to prevent ping-ponging.
        /// </summary>
        public static float ComputeShipChaffSeductionCourseDeg(
            float missileBearingDeg,
            float trueWindFromDeg,
            float windSpeedKt,
            float shipSpeedKt,
            float currentCourseDeg)
        {
            if (!float.IsFinite(missileBearingDeg))
                return float.IsFinite(currentCourseDeg) ? Wrap360(currentCourseDeg) : 0f;

            float safeCurrent = float.IsFinite(currentCourseDeg) ? Wrap360(currentCourseDeg) : Wrap360(missileBearingDeg + 90f);
            float safeWindFrom = float.IsFinite(trueWindFromDeg) ? Wrap360(trueWindFromDeg) : 0f;
            float safeWindSpd = float.IsFinite(windSpeedKt) && windSpeedKt > 0f ? windSpeedKt : 0f;
            float safeShipSpd = float.IsFinite(shipSpeedKt) && shipSpeedKt > 0f ? shipSpeedKt : 0f;

            float candA = Wrap360(missileBearingDeg + 90f);
            float candB = Wrap360(missileBearingDeg - 90f);

            // Chaff drifts toward wind-TO direction = (wind-FROM + 180) deg.
            const float DegToRad = MathF.PI / 180f;
            float windToRad = Wrap360(safeWindFrom + 180f) * DegToRad;
            float windX = MathF.Sin(windToRad) * safeWindSpd;
            float windZ = MathF.Cos(windToRad) * safeWindSpd;

            float losRad = Wrap360(missileBearingDeg) * DegToRad;
            float losX = MathF.Sin(losRad);
            float losZ = MathF.Cos(losRad);

            // Evaluate cross-LOS magnitude of relative wind (V_wind_to - V_ship) on each broadside candidate.
            float scoreA = ComputeCrossLosRelativeWind(candA, safeShipSpd, windX, windZ, losX, losZ, DegToRad);
            float scoreB = ComputeCrossLosRelativeWind(candB, safeShipSpd, windX, windZ, losX, losZ, DegToRad);

            float turnA = MathF.Abs(WrapDelta180(candA - safeCurrent));
            float turnB = MathF.Abs(WrapDelta180(candB - safeCurrent));

            // Hysteresis against side-flipping when cross-wind separation is nearly tied.
            if (MathF.Abs(scoreA - scoreB) <= DefaultChaffWindHysteresisKt)
                return turnA <= turnB ? candA : candB;

            return scoreA > scoreB ? candA : candB;
        }

        private static float ComputeCrossLosRelativeWind(
            float courseDeg,
            float shipSpeedKt,
            float windToX,
            float windToZ,
            float losX,
            float losZ,
            float degToRad)
        {
            float rad = courseDeg * degToRad;
            float relX = windToX - MathF.Sin(rad) * shipSpeedKt;
            float relZ = windToZ - MathF.Cos(rad) * shipSpeedKt;
            // 2D cross product magnitude gives wind component perpendicular to seeker LOS.
            return MathF.Abs(relX * losZ - relZ * losX);
        }

        /// <summary>
        /// Computes helicopter safe NOE/terrain-mask floor altitude and hard lateral break turn
        /// away from the inbound missile bearing.
        /// </summary>
        public static HeloEvadeCommand ComputeHeloEvadeAltAndCourse(
            float missileBearingDeg,
            float terrainAltM,
            float currentAltM,
            float currentHeadingDeg,
            float seaMarginM = DefaultHeloSeaFloorMeters,
            float landMarginM = DefaultHeloLandFloorMeters)
        {
            float safeTerrain = float.IsFinite(terrainAltM) ? terrainAltM : 0f;
            float safeSea = float.IsFinite(seaMarginM) && seaMarginM > 0f ? seaMarginM : DefaultHeloSeaFloorMeters;
            float safeLand = float.IsFinite(landMarginM) && landMarginM > 0f ? landMarginM : DefaultHeloLandFloorMeters;
            float floorM = AiEvasionMath.ComputeSafeTerrainFloorMeters(safeTerrain, safeSea, safeLand);

            // Never climb when diving to NOE; if already below safe floor, immediately climb to floor.
            float targetAltM = floorM;
            if (float.IsFinite(currentAltM) && currentAltM < floorM)
                targetAltM = floorM;

            float safeBearing = float.IsFinite(missileBearingDeg) ? Wrap360(missileBearingDeg) : 0f;
            float safeHeading = float.IsFinite(currentHeadingDeg) ? Wrap360(currentHeadingDeg) : safeBearing;

            float breakA = Wrap360(safeBearing + DefaultHeloBreakOffsetDeg);
            float breakB = Wrap360(safeBearing - DefaultHeloBreakOffsetDeg);
            float turnA = MathF.Abs(WrapDelta180(breakA - safeHeading));
            float turnB = MathF.Abs(WrapDelta180(breakB - safeHeading));
            float chosenCourse = turnA <= turnB ? breakA : breakB;

            return new HeloEvadeCommand(targetAltM, chosenCourse);
        }

        /// <summary>
        /// Checks whether an observable taskforce-datalink missile lies within a ship's local
        /// defensive envelope (range + optional closing-aspect check beyond point-blank range).
        /// Rejects non-finite values so distant/unrelated missiles aimed at other ships never
        /// trigger spurious chaff turns or suppress anti-ARM radar blinking.
        /// </summary>
        public static bool IsMissileWithinDefenseEnvelope(
            float distNm,
            float maxRangeNm,
            bool checkAspect = false,
            float headingToTargetDot = 1.0f,
            float minAspectDot = 0.25f,
            float alwaysAcceptRangeNm = 3.0f)
        {
            if (!float.IsFinite(distNm) || distNm < 0f)
                return false;
            if (!float.IsFinite(maxRangeNm) || maxRangeNm <= 0f)
                return false;
            if (distNm > maxRangeNm)
                return false;
            if (!checkAspect)
                return true;

            float safeAlways = float.IsFinite(alwaysAcceptRangeNm) && alwaysAcceptRangeNm >= 0f
                ? alwaysAcceptRangeNm
                : 0f;
            if (distNm <= safeAlways)
                return true;

            if (!float.IsFinite(headingToTargetDot))
                return false;
            float safeMinDot = float.IsFinite(minAspectDot) ? minAspectDot : 0.25f;
            return headingToTargetDot > safeMinDot;
        }

        public static float Wrap360(float deg)
        {
            if (!float.IsFinite(deg))
                return 0f;
            float r = deg % 360f;
            return r < 0f ? r + 360f : r;
        }

        public static float WrapDelta180(float deg)
        {
            if (!float.IsFinite(deg))
                return 0f;
            float r = (deg + 180f) % 360f;
            if (r < 0f) r += 360f;
            return r - 180f;
        }

        private static float Clamp(float v, float min, float max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }
}
