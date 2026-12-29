using System;

namespace SPEAR.Core
{
    public enum ObservedThreatKind
    {
        Unknown = 0,
        RfPulseDoppler = 1,
        RfNonDopplerOrCw = 2,
        RfUnidentified = 3,
        IrOrMawsOnly = 4,
        OpticalOrArm = 5
    }

    public enum EvasionTacticMode
    {
        None = 0,
        DragToClutter = 1,
        NotchBeam = 2,
        KinematicCold = 3,
        IrIdleBreak = 4,
        IrEndgameTurn = 5
    }

    public readonly struct DopplerNotchFeasibility
    {
        public readonly bool IsNotchCapable;
        public readonly bool HasClutterNow;
        public readonly bool CanDiveIntoClutter;
        public readonly float RecommendedAltMeters;
        public readonly float NotchHalfWidthKt;
        public readonly float RecommendedBeamDeg;
        public readonly float CurrentNotchDepth01;

        public DopplerNotchFeasibility(
            bool isNotchCapable,
            bool hasClutterNow,
            bool canDiveIntoClutter,
            float recommendedAltMeters,
            float notchHalfWidthKt,
            float recommendedBeamDeg,
            float currentNotchDepth01)
        {
            IsNotchCapable = isNotchCapable;
            HasClutterNow = hasClutterNow;
            CanDiveIntoClutter = canDiveIntoClutter;
            RecommendedAltMeters = recommendedAltMeters;
            NotchHalfWidthKt = notchHalfWidthKt;
            RecommendedBeamDeg = recommendedBeamDeg;
            CurrentNotchDepth01 = currentNotchDepth01;
        }

        public static DopplerNotchFeasibility NotCapable(float fallbackAltMeters) =>
            new DopplerNotchFeasibility(
                isNotchCapable: false,
                hasClutterNow: false,
                canDiveIntoClutter: false,
                recommendedAltMeters: SanitizeNonNegative(fallbackAltMeters),
                notchHalfWidthKt: 0f,
                recommendedBeamDeg: 0f,
                currentNotchDepth01: 0f);

        private static float SanitizeNonNegative(float v) => float.IsFinite(v) && v > 0f ? v : 0f;
    }

    public readonly struct EvasionDecision
    {
        public readonly EvasionTacticMode Mode;
        public readonly float CommandDiveToAltMeters;
        public readonly int DesiredTelegraph;
        public readonly bool UseAfterburner;
        public readonly bool OverrideTelegraph;
        public readonly bool TriggerCountermeasure;
        public readonly float BeamSign;

        public EvasionDecision(
            EvasionTacticMode mode,
            float commandDiveToAltMeters,
            int desiredTelegraph,
            bool useAfterburner,
            bool overrideTelegraph,
            bool triggerCountermeasure,
            float beamSign)
        {
            Mode = mode;
            CommandDiveToAltMeters = commandDiveToAltMeters;
            DesiredTelegraph = desiredTelegraph;
            UseAfterburner = useAfterburner;
            OverrideTelegraph = overrideTelegraph;
            TriggerCountermeasure = triggerCountermeasure;
            BeamSign = beamSign;
        }
    }

    /// <summary>
    /// Pure zero-GC math for Doppler-notch feasibility, terrain/altitude floors,
    /// dry-clamped IR evasion telegraph, and hysteretic evasion tactic selection.
    /// </summary>
    public static class AiEvasionMath
    {
        public const float DefaultMinHoldSec = 2.0f;
        public const float DefaultNotchThresholdSec = 12.0f;
        public const float DefaultNotchExitHysteresisSec = 4.0f;
        public const float DefaultIrEndgameSec = 6.0f;
        public const float ClutterWeightThreshold = 0.25f;
        public const float DefaultSeaFloorMarginMeters = 60.0f;
        public const float DefaultLandFloorMarginMeters = 150.0f;
        public const float MinCornerFloorKnots = 180.0f;

        public static float ComputeSafeTerrainFloorMeters(float terrainAltM, float seaMarginM, float landMarginM)
        {
            float safeTerrain = float.IsFinite(terrainAltM) ? terrainAltM : 0f;
            float safeSea = float.IsFinite(seaMarginM) && seaMarginM > 0f ? seaMarginM : 0f;
            float safeLand = float.IsFinite(landMarginM) && landMarginM > 0f ? landMarginM : 0f;
            return safeTerrain > 0.05f ? safeTerrain + safeLand : safeSea;
        }

        /// <summary>
        /// Clamps IR defensive telegraph to 0..maxDryStep (0-indexed, matching FuelPlanning.MaxDryStep
        /// and SpeedRequest.Telegraph) so afterburner is never commanded during IR missile defense,
        /// while protecting stall/corner-speed and terrain/sea clearance floors.
        /// </summary>
        public static int ClampIrEvasionTelegraph(
            int desiredTelegraph,
            int maxDryStep,
            float currentSpeedKt,
            float safeFloorKt,
            float aglMeters,
            float safeAltFloorM)
        {
            int safeMaxDry = maxDryStep > 0 ? maxDryStep : 0;
            if (safeMaxDry == 0)
                return 0;

            if (!float.IsFinite(currentSpeedKt) || !float.IsFinite(safeFloorKt) ||
                !float.IsFinite(aglMeters) || !float.IsFinite(safeAltFloorM))
            {
                return Math.Min(1, safeMaxDry);
            }

            int step = Math.Clamp(desiredTelegraph, 0, safeMaxDry);
            float floorKt = safeFloorKt > 0f ? safeFloorKt : 0f;
            float altFloor = safeAltFloorM > 0f ? safeAltFloorM : 0f;

            if (floorKt > 0f && currentSpeedKt < floorKt * 0.85f)
            {
                step = safeMaxDry;
            }
            else if (floorKt > 0f && currentSpeedKt < floorKt)
            {
                step = Math.Max(step, Math.Min(2, safeMaxDry));
            }

            if (altFloor > 0f && aglMeters < altFloor)
            {
                step = Math.Max(step, Math.Min(2, safeMaxDry));
            }

            return Math.Clamp(step, 0, safeMaxDry);
        }

        /// <summary>
        /// Converts a 0-indexed aircraft telegraph step (0..maxDryStep) to the 1-indexed argument
        /// expected by Sea Power's Aircraft.setTelegraph(int).
        /// For 0-indexed step 0, returns 0 (sets _telegraph = 0 and SpeedRequest.Telegraph(0)).
        /// For step >= 1, returns step + 1 (sets _telegraph = step and SpeedRequest.Telegraph(step)).
        /// </summary>
        public static int ToSetTelegraphArg(int zeroBasedStep, int maxDryStep)
        {
            int safeMaxDry = maxDryStep > 0 ? maxDryStep : 0;
            int clamped = Math.Clamp(zeroBasedStep, 0, safeMaxDry);
            return clamped == 0 ? 0 : clamped + 1;
        }

        public static DopplerNotchFeasibility EvaluateDopplerNotchFeasibility(
            bool hasDoppler,
            float notchHalfWidthKt,
            float sensorAltM,
            float targetAltM,
            float terrainAltM,
            float horizDistM,
            bool isOverLand,
            float seaState,
            float minSafeDiveAltM,
            float currentRadialSpeedKt = 0f,
            bool useRadarGeometry = false)
        {
            float safeMinDive = float.IsFinite(minSafeDiveAltM) && minSafeDiveAltM > 0f ? minSafeDiveAltM : 0f;
            float safeTargetAltM = float.IsFinite(targetAltM) && targetAltM > 0f ? targetAltM : 0f;
            if (!hasDoppler || !float.IsFinite(notchHalfWidthKt) || notchHalfWidthKt <= 0.1f)
                return DopplerNotchFeasibility.NotCapable(safeMinDive);

            float safeSensorAltM = float.IsFinite(sensorAltM) && sensorAltM > 0f ? sensorAltM : 0f;
            float safeTerrainM = isOverLand && float.IsFinite(terrainAltM) && terrainAltM > 0f ? terrainAltM : 0f;
            float safeDistM = float.IsFinite(horizDistM) && horizDistM > 1f ? horizDistM : 1f;
            float safeRadKt = float.IsFinite(currentRadialSpeedKt) ? MathF.Abs(currentRadialSpeedKt) : 0f;
            _ = SeaStateTable.ClampSeaState(float.IsFinite(seaState) ? (int)MathF.Round(seaState) : 0);

            float targetAglNowM = MathF.Max(0f, safeTargetAltM - safeTerrainM);
            float sensorAltU = safeSensorAltM * SpearUnits.UnityPerMeter;
            float targetAltU = safeTargetAltM * SpearUnits.UnityPerMeter;
            float terrainAltU = safeTerrainM * SpearUnits.UnityPerMeter;
            float horizDistU = safeDistM * SpearUnits.UnityPerMeter;

            LookdownGeometry geomNow = useRadarGeometry
                ? RadarPropagationMath.EvaluateRadarLookdownGeometry(
                    sensorAltU, targetAltU, targetAglNowM, terrainAltU, horizDistU, isOverLand)
                : RfPropagationMath.EvaluateLookdownGeometry(
                    sensorAltU, targetAltU, targetAglNowM, terrainAltU, horizDistU, isOverLand);

            bool hasClutterNow = geomNow.EffectiveClutterWeight > ClutterWeightThreshold;

            float diveAltM = MathF.Max(safeMinDive, safeTerrainM + (isOverLand ? 30f : 15f));
            bool canDiveIntoClutter = hasClutterNow;
            if (!canDiveIntoClutter && diveAltM < safeTargetAltM)
            {
                float diveAglM = MathF.Max(0f, diveAltM - safeTerrainM);
                float diveAltU = diveAltM * SpearUnits.UnityPerMeter;
                LookdownGeometry geomDive = useRadarGeometry
                    ? RadarPropagationMath.EvaluateRadarLookdownGeometry(
                        sensorAltU, diveAltU, diveAglM, terrainAltU, horizDistU, isOverLand)
                    : RfPropagationMath.EvaluateLookdownGeometry(
                        sensorAltU, diveAltU, diveAglM, terrainAltU, horizDistU, isOverLand);

                canDiveIntoClutter = geomDive.EffectiveClutterWeight > ClutterWeightThreshold;
            }

            float notchDepth = 0f;
            if (hasClutterNow)
            {
                float u = safeRadKt / notchHalfWidthKt;
                if (u <= 0.35f)
                    notchDepth = 1f;
                else if (u < 1.35f)
                    notchDepth = 0.5f * (1f + MathF.Cos(MathF.PI * (u - 0.35f)));
            }

            bool isCapable = hasClutterNow || canDiveIntoClutter;
            float recAltM = isCapable
                ? diveAltM
                : MathF.Max(safeMinDive, safeTargetAltM);

            return new DopplerNotchFeasibility(
                isNotchCapable: isCapable,
                hasClutterNow: hasClutterNow,
                canDiveIntoClutter: canDiveIntoClutter,
                recommendedAltMeters: recAltM,
                notchHalfWidthKt: notchHalfWidthKt,
                recommendedBeamDeg: isCapable ? 90f : 0f,
                currentNotchDepth01: notchDepth);
        }

        public static EvasionDecision SelectEvasionTactic(
            ObservedThreatKind threatKind,
            in DopplerNotchFeasibility notch,
            float ttiSec,
            float currentAltM,
            float safeAltFloorM,
            float currentSpeedKt,
            float safeCornerFloorKt,
            int maxDryStep,
            EvasionTacticMode currentMode,
            double secondsInCurrentMode,
            bool isInitialReactionReady,
            bool isNewMissile,
            bool notchCmAlreadyFired,
            bool endgameCmAlreadyFired,
            float currentBeamSign,
            float preferredBeamSign,
            float minHoldSec = DefaultMinHoldSec,
            float notchThresholdSec = DefaultNotchThresholdSec,
            float irEndgameSec = DefaultIrEndgameSec)
        {
            float safeAltM = float.IsFinite(currentAltM) && currentAltM > 0f ? currentAltM : 0f;
            float safeFloorM = float.IsFinite(safeAltFloorM) && safeAltFloorM > 0f ? safeAltFloorM : 0f;
            float safeTti = float.IsFinite(ttiSec) && ttiSec > 0f ? ttiSec : float.MaxValue;
            float safeHold = float.IsFinite(minHoldSec) && minHoldSec > 0f ? minHoldSec : 0f;
            float safeNotchTti = float.IsFinite(notchThresholdSec) && notchThresholdSec > 0f ? notchThresholdSec : DefaultNotchThresholdSec;
            float safeIrEnd = float.IsFinite(irEndgameSec) && irEndgameSec > 0f ? irEndgameSec : DefaultIrEndgameSec;
            double safeElapsed = double.IsFinite(secondsInCurrentMode) && secondsInCurrentMode > 0.0 ? secondsInCurrentMode : 0.0;
            float prefSign = preferredBeamSign < 0f ? -1f : 1f;
            float heldSign = currentBeamSign < 0f ? -1f : (currentBeamSign > 0f ? 1f : prefSign);

            // Before CrewSnapshot/ReactionTime elapses on an unclassified entry, react conservatively without AB waste or premature notch CM.
            if (!isInitialReactionReady && currentMode == EvasionTacticMode.None)
            {
                if (threatKind == ObservedThreatKind.IrOrMawsOnly)
                {
                    int dryStep = ClampIrEvasionTelegraph(
                        desiredTelegraph: Math.Min(1, Math.Max(0, maxDryStep)),
                        maxDryStep: maxDryStep,
                        currentSpeedKt: currentSpeedKt,
                        safeFloorKt: safeCornerFloorKt,
                        aglMeters: safeAltM,
                        safeAltFloorM: safeFloorM);
                    return new EvasionDecision(
                        EvasionTacticMode.IrIdleBreak,
                        MathF.Max(safeFloorM, safeAltM),
                        dryStep,
                        useAfterburner: false,
                        overrideTelegraph: true,
                        triggerCountermeasure: false,
                        beamSign: prefSign);
                }

                return new EvasionDecision(
                    EvasionTacticMode.KinematicCold,
                    MathF.Max(safeFloorM, safeAltM),
                    desiredTelegraph: -1,
                    useAfterburner: true,
                    overrideTelegraph: false,
                    triggerCountermeasure: false,
                    beamSign: prefSign);
            }

            bool holdActive = !isNewMissile && currentMode != EvasionTacticMode.None && safeElapsed < safeHold;

            if (threatKind == ObservedThreatKind.IrOrMawsOnly)
            {
                EvasionTacticMode desired = safeTti <= safeIrEnd
                    ? EvasionTacticMode.IrEndgameTurn
                    : EvasionTacticMode.IrIdleBreak;

                // Never delay endgame break turn behind hysteresis hold.
                if (holdActive && desired != EvasionTacticMode.IrEndgameTurn && IsIrMode(currentMode))
                    desired = currentMode;

                int rawDesired = (float.IsFinite(currentSpeedKt) && float.IsFinite(safeCornerFloorKt) && currentSpeedKt > safeCornerFloorKt)
                    ? 0
                    : Math.Min(2, Math.Max(0, maxDryStep));
                int clampedDry = ClampIrEvasionTelegraph(
                    rawDesired,
                    maxDryStep,
                    currentSpeedKt,
                    safeCornerFloorKt,
                    safeAltM,
                    safeFloorM);

                bool fireCm = desired == EvasionTacticMode.IrEndgameTurn && !endgameCmAlreadyFired;
                float outSign = (desired == currentMode || (IsIrMode(currentMode) && !isNewMissile)) ? heldSign : prefSign;

                return new EvasionDecision(
                    desired,
                    MathF.Max(safeFloorM, safeAltM),
                    clampedDry,
                    useAfterburner: false,
                    overrideTelegraph: true,
                    triggerCountermeasure: fireCm,
                    beamSign: outSign);
            }

            if (threatKind == ObservedThreatKind.RfPulseDoppler)
            {
                if (!notch.IsNotchCapable)
                {
                    // Pure look-up sky with no reachable clutter: never beam fruitlessly.
                    return new EvasionDecision(
                        EvasionTacticMode.KinematicCold,
                        safeFloorM,
                        desiredTelegraph: -1,
                        useAfterburner: true,
                        overrideTelegraph: false,
                        triggerCountermeasure: false,
                        beamSign: prefSign);
                }

                EvasionTacticMode desired;
                if (currentMode == EvasionTacticMode.NotchBeam && !isNewMissile)
                {
                    desired = safeTti > safeNotchTti + DefaultNotchExitHysteresisSec
                        ? EvasionTacticMode.DragToClutter
                        : EvasionTacticMode.NotchBeam;
                }
                else
                {
                    desired = safeTti <= safeNotchTti
                        ? EvasionTacticMode.NotchBeam
                        : EvasionTacticMode.DragToClutter;
                }

                if (holdActive && desired != currentMode && IsRfMode(currentMode))
                    desired = currentMode;

                float cmdAltM = MathF.Max(safeFloorM, notch.RecommendedAltMeters);
                float outSign = (desired == EvasionTacticMode.NotchBeam && currentMode == EvasionTacticMode.NotchBeam && !isNewMissile)
                    ? heldSign
                    : prefSign;
                bool fireCm = desired == EvasionTacticMode.NotchBeam && !notchCmAlreadyFired;

                return new EvasionDecision(
                    desired,
                    cmdAltM,
                    desiredTelegraph: -1,
                    useAfterburner: true,
                    overrideTelegraph: false,
                    triggerCountermeasure: fireCm,
                    beamSign: outSign);
            }

            // RfNonDopplerOrCw, RfUnidentified, OpticalOrArm, Unknown: conservative kinetic cold/drag.
            EvasionTacticMode fallbackMode = EvasionTacticMode.KinematicCold;
            if (holdActive && currentMode == EvasionTacticMode.DragToClutter)
                fallbackMode = currentMode;

            return new EvasionDecision(
                fallbackMode,
                safeFloorM,
                desiredTelegraph: -1,
                useAfterburner: true,
                overrideTelegraph: false,
                triggerCountermeasure: false,
                beamSign: prefSign);
        }

        private static bool IsIrMode(EvasionTacticMode m) =>
            m == EvasionTacticMode.IrIdleBreak || m == EvasionTacticMode.IrEndgameTurn;

        private static bool IsRfMode(EvasionTacticMode m) =>
            m == EvasionTacticMode.DragToClutter || m == EvasionTacticMode.NotchBeam || m == EvasionTacticMode.KinematicCold;
    }
}
