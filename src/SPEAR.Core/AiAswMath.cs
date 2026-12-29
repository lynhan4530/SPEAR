using System;

namespace SPEAR.Core
{
    public readonly struct SurfaceTorpedoEvasionDecision
    {
        public readonly float RudderDeg;
        public readonly int Telegraph;
        public readonly bool ShouldAttemptNoisemaker;
        public readonly bool ShouldFinish;

        public SurfaceTorpedoEvasionDecision(
            float rudderDeg,
            int telegraph,
            bool shouldAttemptNoisemaker,
            bool shouldFinish)
        {
            RudderDeg = rudderDeg;
            Telegraph = telegraph;
            ShouldAttemptNoisemaker = shouldAttemptNoisemaker;
            ShouldFinish = shouldFinish;
        }
    }

    public readonly struct SubmarineTorpedoEvasionDecision
    {
        public readonly float RudderDeg;
        public readonly int Telegraph;
        public readonly bool PanicMode;
        public readonly bool UseDeepTestDepth;
        public readonly bool ShouldClampSeabed;
        public readonly float SafeTargetAltUnity;
        public readonly bool ShouldAttemptNoisemaker;
        public readonly bool ShouldFinish;

        public SubmarineTorpedoEvasionDecision(
            float rudderDeg,
            int telegraph,
            bool panicMode,
            bool useDeepTestDepth,
            bool shouldClampSeabed,
            float safeTargetAltUnity,
            bool shouldAttemptNoisemaker,
            bool shouldFinish)
        {
            RudderDeg = rudderDeg;
            Telegraph = telegraph;
            PanicMode = panicMode;
            UseDeepTestDepth = useDeepTestDepth;
            ShouldClampSeabed = shouldClampSeabed;
            SafeTargetAltUnity = safeTargetAltUnity;
            ShouldAttemptNoisemaker = shouldAttemptNoisemaker;
            ShouldFinish = shouldFinish;
        }
    }

    /// <summary>
    /// Pure, zero-allocation ASW movement, rudder, observable torpedo evasion,
    /// own-bathythermograph depth selection, and track-based launch visibility helpers.
    /// </summary>
    public static class AiAswMath
    {
        public const float FeetToUnity = 0.00453571f;
        public const float UnityToFeet = 220.47266f;
        public const float UnityPerNmi = 27.559496f;
        public const float UnityToNmi = 0.036285132f;
        public const float KnotsToUnityPerSec = 0.0076554087f;
        public const float SeabedClearanceFeet = 100f;
        public const float LaunchLikelySeenAirRangeNm = 50f;
        public const float LaunchLikelySeenVesselRangeNm = 25f;

        public static float WrapAngleDeg(float deg)
        {
            if (!IsFinite(deg))
                return 0f;

            float wrapped = deg % 360f;
            if (wrapped > 180f)
                wrapped -= 360f;
            else if (wrapped < -180f)
                wrapped += 360f;
            return wrapped;
        }

        public static float ComputeEstimatedSpeedKnots(float unitySpeed)
        {
            if (!IsFinite(unitySpeed) || unitySpeed <= 0f)
                return 0f;

            return unitySpeed / KnotsToUnityPerSec;
        }

        public static float ApplyRudderDeadbandClamp(float rawRudderDeg, float maxRudderDeg = 25f)
        {
            if (!IsFinite(rawRudderDeg) || !IsFinite(maxRudderDeg) || maxRudderDeg <= 0f)
                return 0f;

            float clamped = rawRudderDeg;
            if (clamped > maxRudderDeg)
                clamped = maxRudderDeg;
            else if (clamped < -maxRudderDeg)
                clamped = -maxRudderDeg;

            float abs = Math.Abs(clamped);
            if (abs > 0.25f && abs < 1f)
                clamped = clamped >= 0f ? 1f : -1f;

            return clamped;
        }

        /// <summary>
        /// Symmetric rudder controller fixing vanilla's missing Math.Abs() port-turn bug
        /// (which divided all negative heading errors by 8 regardless of turn magnitude).
        /// </summary>
        public static float ComputeSymmetricRudderDeg(
            float deltaHeadingDeg,
            float maxRudderDeg = 25f,
            float dampingThresholdDeg = 2f,
            float divisor = 4f,
            float dampingFactor = 8f)
        {
            if (!IsFinite(deltaHeadingDeg) || !IsFinite(maxRudderDeg) || maxRudderDeg <= 0f ||
                !IsFinite(divisor) || divisor <= 0f)
            {
                return 0f;
            }

            float rudder = deltaHeadingDeg / divisor;
            if (rudder > maxRudderDeg)
                rudder = maxRudderDeg;
            else if (rudder < -maxRudderDeg)
                rudder = -maxRudderDeg;

            if (IsFinite(dampingThresholdDeg) && dampingThresholdDeg > 0f &&
                IsFinite(dampingFactor) && dampingFactor > 0f &&
                Math.Abs(deltaHeadingDeg) < dampingThresholdDeg)
            {
                rudder /= dampingFactor;
            }

            float abs = Math.Abs(rudder);
            if (abs > 0.25f && abs < 1f)
                rudder = rudder >= 0f ? 1f : -1f;

            return rudder;
        }

        /// <summary>
        /// Evaluates closing trend from successive observable track ranges using a minimum
        /// sample window and small hysteresis band to avoid noise-flipping.
        /// </summary>
        public static bool EvaluateClosingTrend(
            float prevRangeNm,
            float currentRangeNm,
            bool previousIsClosing,
            float hysteresisNm = 0.01f)
        {
            if (!IsFinite(prevRangeNm) || !IsFinite(currentRangeNm) || prevRangeNm < 0f || currentRangeNm < 0f)
                return previousIsClosing;

            float h = IsFinite(hysteresisNm) && hysteresisNm >= 0f ? hysteresisNm : 0.01f;
            float delta = currentRangeNm - prevRangeNm;
            if (delta < -h)
                return true;
            if (delta > h)
                return false;

            return previousIsClosing;
        }

        /// <summary>
        /// Strictly observable surface vessel torpedo evasion decision using own-side
        /// PlottingTable / acoustic cues only (zero enemy seeker/wire/FOV peeks).
        /// </summary>
        public static SurfaceTorpedoEvasionDecision EvaluateSurfaceTorpedoEvasion(
            bool hasTrack,
            float bearingOffBowDeg,
            float estimatedRangeNm,
            bool isClosing,
            bool isActivePing,
            float nonClosingElapsedSec,
            float crossingBearingRateDegPerSec = 0f,
            float evasionBearingDeg = 100f,
            float safeExitRangeNm = 3.0f,
            float sustainedExitSec = 120f)
        {
            float safeElapsed = IsFinite(nonClosingElapsedSec) && nonClosingElapsedSec > 0f ? nonClosingElapsedSec : 0f;
            float exitSec = IsFinite(sustainedExitSec) && sustainedExitSec > 0f ? sustainedExitSec : 120f;

            if (!hasTrack)
            {
                return new SurfaceTorpedoEvasionDecision(
                    rudderDeg: 0f,
                    telegraph: 3,
                    shouldAttemptNoisemaker: false,
                    shouldFinish: safeElapsed >= exitSec);
            }

            float safeBearing = WrapAngleDeg(bearingOffBowDeg);
            float baseEvasion = IsFinite(evasionBearingDeg) ? Math.Abs(evasionBearingDeg) : 100f;
            if (baseEvasion < 90f) baseEvasion = 90f;
            if (baseEvasion > 170f) baseEvasion = 170f;

            float safeExitRange = IsFinite(safeExitRangeNm) && safeExitRangeNm > 0f ? safeExitRangeNm : 3.0f;
            bool hasValidRange = IsFinite(estimatedRangeNm) && estimatedRangeNm >= 0f;
            bool insideThreatRange = !hasValidRange || estimatedRangeNm <= safeExitRange;
            bool closeOrActive = isActivePing || !hasValidRange || estimatedRangeNm <= 1.5f;

            // Place torpedo aft-quarter (100..145 deg off bow), pulling further aft when close or active-pinged.
            float targetOffBow = closeOrActive ? Math.Max(baseEvasion, 140f) : baseEvasion;
            if (targetOffBow > 150f)
                targetOffBow = 150f;

            // Choose turn side away from torpedo bearing; near dead-ahead, bias away from crossing rate.
            float turnSide;
            if (Math.Abs(safeBearing) < 10f && IsFinite(crossingBearingRateDegPerSec) && Math.Abs(crossingBearingRateDegPerSec) > 0.15f)
            {
                // Bearing moving starboard (+rate) => turn port (-1) to open crossing angle; vice versa.
                turnSide = crossingBearingRateDegPerSec > 0f ? 1f : -1f;
            }
            else
            {
                turnSide = safeBearing >= 0f ? 1f : -1f;
            }

            // If torpedo is to starboard (+1), turn port (bearing - targetOffBow); if port (-1), turn starboard (bearing + targetOffBow).
            float rawRudder = WrapAngleDeg(safeBearing - turnSide * targetOffBow);
            float rudder = ApplyRudderDeadbandClamp(rawRudder, 25f);

            bool highThreat = isClosing || insideThreatRange || isActivePing;
            int telegraph = highThreat ? 5 : 3;
            bool shouldNoisemaker = insideThreatRange || isActivePing;
            bool shouldFinish = !highThreat && safeElapsed >= exitSec;

            return new SurfaceTorpedoEvasionDecision(rudder, telegraph, shouldNoisemaker, shouldFinish);
        }

        /// <summary>
        /// Strictly observable submarine torpedo evasion decision using own bathythermograph
        /// layer depth + seabed clearance margin + observable acoustic/track cues only.
        /// </summary>
        public static SubmarineTorpedoEvasionDecision EvaluateSubmarineTorpedoEvasion(
            bool hasTrack,
            float bearingOffBowDeg,
            float estimatedRangeNm,
            bool isClosing,
            bool isActivePing,
            float nonClosingElapsedSec,
            float noisemakerTurnBiasDeg,
            float ownAltUnity,
            float ownLayerHeightUnity,
            float presetDepth5Feet,
            float presetDepth6Feet,
            float seabedHeightUnity,
            float closeRangeNm = 2.0f,
            float sustainedExitSec = 60f)
        {
            // Own bathythermograph depth doctrine:
            // - Valid layer (< 0) and currently above layer => preset 5 (below layer).
            // - No layer or already below layer => preset 6 (safe deep/test depth).
            // Always clamped >= seabed + 100 ft clearance margin.
            bool hasLayer = IsFinite(ownLayerHeightUnity) && ownLayerHeightUnity < 0f;
            bool aboveLayer = hasLayer && IsFinite(ownAltUnity) && ownAltUnity > ownLayerHeightUnity;
            bool useDeepTestDepth = !aboveLayer;

            float presetFeet = useDeepTestDepth ? presetDepth6Feet : presetDepth5Feet;
            if (!IsFinite(presetFeet) || presetFeet < 0f)
                presetFeet = 0f;

            float rawTargetAltUnity = -presetFeet * FeetToUnity;
            float seabedFloorUnity = IsFinite(seabedHeightUnity)
                ? seabedHeightUnity + SeabedClearanceFeet * FeetToUnity
                : float.NegativeInfinity;

            bool shouldClampSeabed = rawTargetAltUnity < seabedFloorUnity;
            float safeTargetAltUnity = shouldClampSeabed ? seabedFloorUnity : rawTargetAltUnity;
            if (safeTargetAltUnity > 0f)
                safeTargetAltUnity = 0f;

            float safeElapsed = IsFinite(nonClosingElapsedSec) && nonClosingElapsedSec > 0f ? nonClosingElapsedSec : 0f;
            float exitSec = IsFinite(sustainedExitSec) && sustainedExitSec > 0f ? sustainedExitSec : 60f;
            float safeBias = IsFinite(noisemakerTurnBiasDeg) ? noisemakerTurnBiasDeg : 0f;

            if (!hasTrack)
            {
                return new SubmarineTorpedoEvasionDecision(
                    rudderDeg: 0f,
                    telegraph: 4,
                    panicMode: false,
                    useDeepTestDepth: useDeepTestDepth,
                    shouldClampSeabed: shouldClampSeabed,
                    safeTargetAltUnity: safeTargetAltUnity,
                    shouldAttemptNoisemaker: false,
                    shouldFinish: safeElapsed >= exitSec);
            }

            float safeBearing = WrapAngleDeg(bearingOffBowDeg);
            float safeCloseRange = IsFinite(closeRangeNm) && closeRangeNm > 0f ? closeRangeNm : 2.0f;
            bool hasValidRange = IsFinite(estimatedRangeNm) && estimatedRangeNm >= 0f;
            bool insideCloseRange = !hasValidRange || estimatedRangeNm <= safeCloseRange;
            bool highThreat = isClosing || insideCloseRange || isActivePing;

            float rawTurn;
            int telegraph;
            bool panicMode;
            bool shouldNoisemaker;
            bool shouldFinish;

            if (highThreat)
            {
                rawTurn = WrapAngleDeg(safeBearing + 180f + safeBias);
                telegraph = 5;
                panicMode = true;
                shouldNoisemaker = insideCloseRange || isActivePing;
                shouldFinish = false;
            }
            else
            {
                float sign = safeBearing >= 0f ? 1f : -1f;
                rawTurn = WrapAngleDeg(safeBearing - sign * 90f + safeBias);
                telegraph = 4;
                panicMode = false;
                shouldNoisemaker = false;
                shouldFinish = safeElapsed >= exitSec;
            }

            float rudder = ApplyRudderDeadbandClamp(rawTurn, 25f);
            return new SubmarineTorpedoEvasionDecision(
                rudderDeg: rudder,
                telegraph: telegraph,
                panicMode: panicMode,
                useDeepTestDepth: useDeepTestDepth,
                shouldClampSeabed: shouldClampSeabed,
                safeTargetAltUnity: safeTargetAltUnity,
                shouldAttemptNoisemaker: shouldNoisemaker,
                shouldFinish: shouldFinish);
        }

        /// <summary>
        /// Checks whether a detected/plotted hostile track is close enough to observe a
        /// submarine missile launch (&lt; 50 nmi for aircraft/helicopters, &lt; 25 nmi for vessels).
        /// </summary>
        public static bool IsLaunchLikelySeenFromTrack(bool isAirUnit, float rangeNm)
        {
            if (!IsFinite(rangeNm) || rangeNm < 0f)
                return false;

            return isAirUnit
                ? rangeNm < LaunchLikelySeenAirRangeNm
                : rangeNm < LaunchLikelySeenVesselRangeNm;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
