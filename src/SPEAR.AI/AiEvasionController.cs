#nullable disable
using System;
using AircraftStates;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;
using SPEAR.Core;
using SPEAR.Radar.State;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Ai
{
    /// <summary>
    /// Seeker-aware AdvancedMissileEvasion controller for Sea Power [stable].
    /// Strictly sensor-gated (RWR Pitbull/Launch warnings or own-taskforce PlottingTable
    /// Identified tracks; MAWS/visual-only defaults to IR defense; unidentified RF defaults
    /// to kinematic cold/drag), enforces terrain/sea and stall/corner-speed floors, fixes
    /// [stable]'s IR evasion afterburner bug (setTelegraph(MaxDryStep + 1)), and coordinates
    /// native-cooldown LaunchChaffAgainst triggers. Zero allocations on all hot paths.
    /// </summary>
    internal static class AiEvasionController
    {
        private const double TacticEvalIntervalSec = 0.5;
        private const double TimeoutCheckIntervalSec = 1.0;
        private const float TimeoutShare = 1.3f;
        private const float EvasionDiveDeg = 30.0f;
        private const float SteerLookAheadMeters = 10000.0f;
        private const float TerrainSampleCloseNmi = 0.3f;
        private const float TerrainSampleNearNmi = 0.8f;
        private const float TerrainSampleFarNmi = 1.6f;

        internal static void InitializeOnEnter(AdvancedMissileEvasion instance, Missile missile)
        {
            if (instance == null || instance._aircraft == null)
                return;

            Aircraft aircraft = instance._aircraft;
            int uid = aircraft.UniqueID;
            double now = GameTime.missionElapsedTime;

            float safeFloorM = SampleSafeFloorMeters(aircraft);
            float safeCornerKt = ComputeSafeCornerFloorKnots(aircraft);

            var state = new AiRuntimeState.EvasionTacticState
            {
                Mode = EvasionTacticMode.None,
                ThreatKind = ObservedThreatKind.Unknown,
                LastFeasibility = DopplerNotchFeasibility.NotCapable(safeFloorM),
                BeamSign = 1f,
                LastEvalTime = -1000.0,
                LastModeChangeTime = now,
                NextTimeoutCheckTime = 0.0,
                TimeoutSec = float.MaxValue,
                MissileId = missile != null ? missile.UniqueID : 0,
                NotchCmFiredForMissileId = 0,
                EndgameCmFiredForMissileId = 0,
                SafeFloorMeters = safeFloorM,
                CommandedAltMeters = MathF.Max(safeFloorM, GetCurrentAltMeters(aircraft)),
                SafeCornerFloorKnots = safeCornerKt,
                OverrodeTelegraph = false
            };

            // Keep initial altitude safely clamped above terrain/sea floor.
            aircraft.DesiredAltitude.Value = state.CommandedAltMeters * SpearUnits.UnityPerMeter;

            if (aircraft.Motioncontroller != null)
                aircraft.Motioncontroller.commandPositionOverride = true;

            AiRuntimeState.SetEvasionTactic(uid, in state);

            // Evaluate immediately so IR threats drop to dry/idle on frame 0 (never AB).
            if (missile != null && !missile.IsDestroyed)
            {
                EvaluateAndApply(aircraft, missile, ref state, now);
                AiRuntimeState.SetEvasionTactic(uid, in state);
            }
        }

        internal static void ApplyIrEntryGuard(Aircraft aircraft, Missile missile)
        {
            if (aircraft == null || aircraft.Ap == null)
                return;

            // Replaces [stable]'s buggy setTelegraph(FuelPlanning.MaxDryStep(ap) + 1) call,
            // which left AB aircraft at 100% MIL (or AB when coupled with ThrustPercent > 1.02).
            float safeFloorM = SampleSafeFloorMeters(aircraft);
            float safeCornerKt = ComputeSafeCornerFloorKnots(aircraft);
            float currentAltM = GetCurrentAltMeters(aircraft);
            float currentSpeedKt = GetCurrentSpeedKnots(aircraft);
            int maxDryStep = FuelPlanning.MaxDryStep(aircraft.Ap);
            int desiredStep = currentSpeedKt > safeCornerKt ? 0 : Math.Min(2, Math.Max(0, maxDryStep));
            int clampedStep = AiEvasionMath.ClampIrEvasionTelegraph(
                desiredStep, maxDryStep, currentSpeedKt, safeCornerKt, currentAltM, safeFloorM);

            ApplyTelegraphIfAllowed(aircraft, clampedStep, maxDryStep);
        }

        internal static void Tick(AdvancedMissileEvasion instance, Missile missile)
        {
            if (instance == null || instance._aircraft == null || missile == null || missile.IsDestroyed)
                return;

            Aircraft aircraft = instance._aircraft;
            if (aircraft.Motioncontroller == null)
                return;

            int uid = aircraft.UniqueID;
            double now = GameTime.missionElapsedTime;
            bool hasState = AiRuntimeState.TryGetEvasionTactic(uid, out AiRuntimeState.EvasionTacticState state);
            if (!hasState)
            {
                InitializeOnEnter(instance, missile);
                if (!AiRuntimeState.TryGetEvasionTactic(uid, out state))
                    return;
            }

            // Timeout check (1 Hz): prevents evading spent ballistic corpses indefinitely.
            if (now >= state.NextTimeoutCheckTime)
            {
                state.NextTimeoutCheckTime = now + TimeoutCheckIntervalSec;
                state.TimeoutSec = EstimateTimeoutSeconds(missile, aircraft._velocityVecInUnity);
            }

            if (now - missile._launchTime > state.TimeoutSec)
            {
                aircraft.IgnoreSpentMissile(missile);
                instance.IsFinished = true;
                AiRuntimeState.SetEvasionTactic(uid, in state);
                return;
            }

            bool missileChanged = state.MissileId != missile.UniqueID;
            if (missileChanged || state.Mode == EvasionTacticMode.None || (now - state.LastEvalTime) >= TacticEvalIntervalSec)
            {
                EvaluateAndApply(aircraft, missile, ref state, now);
            }

            float ttiSec = ComputeTimeToImpact(aircraft, missile);
            if (aircraft.Motioncontroller is FixedWingFlightPhysics fw)
            {
                fw.maxDivePitchDeg = EvasionDiveDeg;
                fw.EnergyLimitedTurns = ttiSec > AiEvasionMath.DefaultIrEndgameSec;
            }

            aircraft.Motioncontroller.commandPositionOverride = true;
            float safeFloorM = state.SafeFloorMeters > 0f ? state.SafeFloorMeters : AiEvasionMath.DefaultSeaFloorMarginMeters;
            float cmdAltM = MathF.Max(safeFloorM, state.CommandedAltMeters);
            aircraft.DesiredAltitude.Value = cmdAltM * SpearUnits.UnityPerMeter;

            ApplySteeringCommand(aircraft, missile, state.Mode, state.BeamSign, state.HasSensorRefPos, state.SensorRefPos);
            AiRuntimeState.SetEvasionTactic(uid, in state);
        }

        private static void EvaluateAndApply(
            Aircraft aircraft,
            Missile missile,
            ref AiRuntimeState.EvasionTacticState state,
            double now)
        {
            bool isNewMissile = state.MissileId != missile.UniqueID;
            if (isNewMissile)
                state.MissileId = missile.UniqueID;

            state.LastEvalTime = now;

            // Sample terrain & safety floors strictly on the 0.5 s cadence (zero lock contention per frame).
            float safeFloorM = SampleSafeFloorMeters(aircraft);
            float safeCornerKt = ComputeSafeCornerFloorKnots(aircraft);
            float currentAltM = GetCurrentAltMeters(aircraft);
            float currentSpeedKt = GetCurrentSpeedKnots(aircraft);
            float ttiSec = ComputeTimeToImpact(aircraft, missile);

            state.SafeFloorMeters = safeFloorM;
            state.SafeCornerFloorKnots = safeCornerKt;

            double firstSeen = AiRuntimeState.GetOrSetEvasionFirstSeen(aircraft.UniqueID, now);
            bool reactionReady = ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), aircraft);

            ObservedThreatKind threatKind = ResolveObservedThreat(
                aircraft, missile, safeFloorM, out DopplerNotchFeasibility feasibility, out bool hasSensorRef, out Vector3 sensorRefPos);
            state.ThreatKind = threatKind;
            state.LastFeasibility = feasibility;
            state.HasSensorRefPos = hasSensorRef;
            state.SensorRefPos = sensorRefPos;

            float preferredSign = ComputePreferredBeamSign(aircraft, missile, threatKind, hasSensorRef, sensorRefPos);
            int maxDryStep = aircraft.Ap != null ? FuelPlanning.MaxDryStep(aircraft.Ap) : 3;

            EvasionTacticMode prevMode = state.Mode;
            double secInMode = now >= state.LastModeChangeTime ? (now - state.LastModeChangeTime) : 0.0;
            bool notchCmFired = state.NotchCmFiredForMissileId == missile.UniqueID;
            bool endgameCmFired = state.EndgameCmFiredForMissileId == missile.UniqueID;

            EvasionDecision decision = AiEvasionMath.SelectEvasionTactic(
                threatKind,
                in feasibility,
                ttiSec,
                currentAltM,
                safeFloorM,
                currentSpeedKt,
                safeCornerKt,
                maxDryStep,
                prevMode,
                secInMode,
                reactionReady,
                isNewMissile,
                notchCmFired,
                endgameCmFired,
                state.BeamSign,
                preferredSign);

            if (decision.Mode != prevMode || isNewMissile)
            {
                state.Mode = decision.Mode;
                state.LastModeChangeTime = now;
            }

            state.BeamSign = decision.BeamSign < 0f ? -1f : 1f;
            state.CommandedAltMeters = MathF.Max(safeFloorM, decision.CommandDiveToAltMeters);

            // Throttle / afterburner sync (honors player speed lock and mid-evasion manual edits).
            if (decision.OverrideTelegraph)
            {
                ApplyTelegraphIfAllowed(aircraft, decision.DesiredTelegraph, maxDryStep);
                state.OverrodeTelegraph = true;
            }
            else if (decision.UseAfterburner)
            {
                if (prevMode != decision.Mode || isNewMissile || IsIrMode(prevMode) || state.OverrodeTelegraph)
                {
                    ApplyAfterburnerIfAllowed(aircraft);
                    state.OverrodeTelegraph = true;
                }
            }

            // Coordinated native-cooldown CM triggers (CountermeasureGatingPatch enforces budget, Hold & SoftKillReadyAfter).
            // Only latch per-missile ID after a round actually dispenses, so out-of-range / pre-reaction calls don't burn the trigger.
            if (decision.TriggerCountermeasure && Globals._testIsUnitDefenseActive)
            {
                if (decision.Mode == EvasionTacticMode.NotchBeam && state.NotchCmFiredForMissileId != missile.UniqueID)
                {
                    if (TryDispenseCountermeasure(aircraft, missile))
                        state.NotchCmFiredForMissileId = missile.UniqueID;
                }
                else if (decision.Mode == EvasionTacticMode.IrEndgameTurn && state.EndgameCmFiredForMissileId != missile.UniqueID)
                {
                    if (TryDispenseCountermeasure(aircraft, missile))
                        state.EndgameCmFiredForMissileId = missile.UniqueID;
                }
            }
        }

        private static bool TryDispenseCountermeasure(Aircraft aircraft, Missile missile)
        {
            int before = CountTotalDecoyRounds(aircraft);
            aircraft.LaunchChaffAgainst(missile);
            int after = CountTotalDecoyRounds(aircraft);
            return after < before;
        }

        private static int CountTotalDecoyRounds(Aircraft aircraft)
        {
            var list = aircraft?._obp?._chaffWeapons;
            if (list == null)
                return 0;

            int total = 0;
            for (int i = 0; i < list.Count; i++)
            {
                WeaponSystemChaff ws = list[i];
                if (ws == null)
                    continue;
                total += ws.RoundsLeft(DecoyBand.Chaff) + ws.RoundsLeft(DecoyBand.Flare);
            }
            return total;
        }

        private static ObservedThreatKind ResolveObservedThreat(
            Aircraft aircraft,
            Missile missile,
            float safeFloorM,
            out DopplerNotchFeasibility feasibility,
            out bool hasSensorRef,
            out Vector3 sensorRefPos)
        {
            feasibility = DopplerNotchFeasibility.NotCapable(safeFloorM);
            hasSensorRef = false;
            sensorRefPos = Vector3.zero;
            if (aircraft == null || missile == null || missile.IsDestroyed)
                return ObservedThreatKind.Unknown;

            Vehicle plot = aircraft._taskforce != null ? missile.GetMapVehicle(aircraft._taskforce) : null;
            bool isIdentified = plot != null && plot.Identified.Value;

            if (AiObservationHelper.IsEwWarningActive)
            {
                bool hasUrgentEw = EwWarningManager.TryGetMostUrgentMissileThreat(
                    aircraft, out Missile ewMissile, out WarningThreatState ewState, out _, out _);

                if (hasUrgentEw && ewState == WarningThreatState.Pitbull)
                {
                    Missile activeMissile = (ewMissile != null && !ewMissile.IsDestroyed) ? ewMissile : missile;
                    Vehicle activePlot = aircraft._taskforce != null ? activeMissile.GetMapVehicle(aircraft._taskforce) : null;
                    bool activeIdentified = activePlot != null && activePlot.Identified.Value;
                    bool hasRwrActive = EwWarningManager.IsActiveSeekerDetectedByUnit(aircraft, activeMissile);

                    if (activeIdentified || hasRwrActive)
                    {
                        if (SeekerStateManager.TryEvaluateNotchFeasibility(activeMissile, aircraft, safeFloorM, out feasibility))
                        {
                            hasSensorRef = true;
                            sensorRefPos = activeMissile.transform.position;
                            RfSeekerProfile seekerProfile = SeekerStateManager.ResolveProfile(activeMissile._ap);
                            return seekerProfile.HasDoppler
                                ? ObservedThreatKind.RfPulseDoppler
                                : ObservedThreatKind.RfNonDopplerOrCw;
                        }
                    }

                    return ObservedThreatKind.RfUnidentified;
                }

                if (hasUrgentEw && ewState == WarningThreatState.Launch)
                {
                    if (TryEvaluateFromLiveLaunchRadar(aircraft, safeFloorM, out ObservedThreatKind radarThreat, out feasibility, out sensorRefPos))
                    {
                        hasSensorRef = true;
                        return radarThreat;
                    }

                    if (isIdentified && TryEvaluateFromIdentifiedMissile(missile, aircraft, safeFloorM, out ObservedThreatKind idThreat, out feasibility))
                    {
                        hasSensorRef = true;
                        sensorRefPos = missile.transform.position;
                        return idThreat;
                    }

                    return ObservedThreatKind.RfUnidentified;
                }

                // Even if MAWS plume fired first, verify no live radar Launch warning exists before assuming IR-only.
                if (TryEvaluateFromLiveLaunchRadar(aircraft, safeFloorM, out ObservedThreatKind liveLaunchThreat, out feasibility, out sensorRefPos))
                {
                    hasSensorRef = true;
                    return liveLaunchThreat;
                }

                if (hasUrgentEw && ewState == WarningThreatState.MawsPlume)
                {
                    return ObservedThreatKind.IrOrMawsOnly;
                }
            }

            if (isIdentified && TryEvaluateFromIdentifiedMissile(missile, aircraft, safeFloorM, out ObservedThreatKind plottedThreat, out feasibility))
            {
                hasSensorRef = true;
                sensorRefPos = missile.transform.position;
                return plottedThreat;
            }

            if (AiObservationHelper.IsWithinDaylightVisualLookout(aircraft, missile))
                return ObservedThreatKind.IrOrMawsOnly;

            return ObservedThreatKind.RfUnidentified;
        }

        private static bool TryEvaluateFromLiveLaunchRadar(
            Aircraft aircraft,
            float safeFloorM,
            out ObservedThreatKind threatKind,
            out DopplerNotchFeasibility feasibility,
            out Vector3 sensorRefPos)
        {
            threatKind = ObservedThreatKind.RfUnidentified;
            feasibility = DopplerNotchFeasibility.NotCapable(safeFloorM);
            sensorRefPos = Vector3.zero;

            var warnings = AiRuntimeState.ScratchRadarWarnings;
            EwWarningManager.CopyLiveRadarWarnings(aircraft, warnings);
            try
            {
                for (int i = 0; i < warnings.Count; i++)
                {
                    RadarWarningSnapshot snap = warnings[i];
                    if (snap.State != WarningThreatState.Launch || snap.SourceRadar == null)
                        continue;

                    if (RadarStateManager.TryEvaluateNotchFeasibility(snap.SourceRadar, aircraft, safeFloorM, out feasibility))
                    {
                        sensorRefPos = snap.SourceRadar._baseObject.transform.position;
                        RadarProfile profile = RadarStateManager.ResolveProfile(snap.SourceRadar);
                        threatKind = profile.HasDopplerNotch
                            ? ObservedThreatKind.RfPulseDoppler
                            : ObservedThreatKind.RfNonDopplerOrCw;
                        return true;
                    }
                }
            }
            finally
            {
                warnings.Clear();
            }

            return false;
        }

        private static bool TryEvaluateFromIdentifiedMissile(
            Missile missile,
            Aircraft aircraft,
            float safeFloorM,
            out ObservedThreatKind threatKind,
            out DopplerNotchFeasibility feasibility)
        {
            threatKind = ObservedThreatKind.Unknown;
            feasibility = DopplerNotchFeasibility.NotCapable(safeFloorM);
            if (missile == null || missile._ap == null)
                return false;

            switch (missile._ap._guidanceType)
            {
                case AmmunitionParameters.GuidanceType.IRHoming:
                    threatKind = ObservedThreatKind.IrOrMawsOnly;
                    return true;
                case AmmunitionParameters.GuidanceType.TVHoming:
                case AmmunitionParameters.GuidanceType.LaserHoming:
                case AmmunitionParameters.GuidanceType.AntiRadiationHoming:
                    threatKind = ObservedThreatKind.OpticalOrArm;
                    return true;
                case AmmunitionParameters.GuidanceType.ActiveRadarHoming:
                case AmmunitionParameters.GuidanceType.SemiActiveRadarHoming:
                case AmmunitionParameters.GuidanceType.None:
                    if (SeekerStateManager.TryEvaluateNotchFeasibility(missile, aircraft, safeFloorM, out feasibility))
                    {
                        RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
                        threatKind = profile.HasDoppler
                            ? ObservedThreatKind.RfPulseDoppler
                            : ObservedThreatKind.RfNonDopplerOrCw;
                        return true;
                    }
                    threatKind = ObservedThreatKind.RfUnidentified;
                    return true;
                default:
                    return false;
            }
        }

        private static void ApplyTelegraphIfAllowed(Aircraft aircraft, int zeroBasedStep, int maxDryStep)
        {
            if (aircraft == null || aircraft.Ap == null ||
                aircraft.Ap._speedValuesInMach == null || aircraft.Ap._speedValuesInMach.Length == 0)
            {
                return;
            }

            SpeedRequest currentReq = aircraft.Speed != null ? aircraft.Speed.Request : default;
            if (!AiSafetyMath.ShouldAllowStateSpeedChange(aircraft.IsPlayerObject, !aircraft.AllowCombatSpeedControl))
                return;
            if (!AiRuntimeState.CanControllerOverrideEvasionSpeed(aircraft.UniqueID, in currentReq))
                return;

            int originalTelegraph = aircraft._telegraph;
            int clampedStep = Math.Clamp(zeroBasedStep, 0, Math.Max(0, maxDryStep));
            int setArg = AiEvasionMath.ToSetTelegraphArg(clampedStep, maxDryStep);
            aircraft.setTelegraph(setArg);
            aircraft._telegraph = clampedStep;

            SpeedRequest newReq = aircraft.Speed != null ? aircraft.Speed.Request : default;
            AiRuntimeState.RecordControllerSpeedCommand(
                aircraft.UniqueID, in currentReq, originalTelegraph, in newReq, clampedStep, overrodeTelegraph: true);
        }

        private static void ApplyAfterburnerIfAllowed(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.Ap == null || aircraft.Ap._speedValuesInMach == null ||
                aircraft.Ap._speedValuesInMach.Length == 0)
            {
                return;
            }

            SpeedRequest currentReq = aircraft.Speed != null ? aircraft.Speed.Request : default;
            if (!AiSafetyMath.ShouldAllowStateSpeedChange(aircraft.IsPlayerObject, !aircraft.AllowCombatSpeedControl))
                return;
            if (!AiRuntimeState.CanControllerOverrideEvasionSpeed(aircraft.UniqueID, in currentReq))
                return;

            int originalTelegraph = aircraft._telegraph;
            int topIdx = aircraft.Ap._speedValuesInMach.Length - 1;
            ConstantMach order = new ConstantMach(aircraft.Ap._speedValuesInMach[topIdx], aircraft);
            aircraft.SetSpeedCommand(in order);
            aircraft._telegraph = topIdx;

            SpeedRequest newReq = aircraft.Speed != null ? aircraft.Speed.Request : order.ToRequest();
            AiRuntimeState.RecordControllerSpeedCommand(
                aircraft.UniqueID, in currentReq, originalTelegraph, in newReq, topIdx, overrodeTelegraph: true);
        }

        private static void ApplySteeringCommand(
            Aircraft aircraft,
            Missile missile,
            EvasionTacticMode mode,
            float beamSign,
            bool hasSensorRef,
            Vector3 sensorRefPos)
        {
            Vector3 acPos = aircraft.transform.position;
            Vector3 mPos = missile.transform.position;
            float lookAheadU = SteerLookAheadMeters * SpearUnits.UnityPerMeter;

            if (mode == EvasionTacticMode.IrEndgameTurn)
            {
                Vector3 endgamePos = mPos;
                endgamePos.y = acPos.y;
                aircraft.Motioncontroller.CommandPosition = endgamePos;
                return;
            }

            if (mode == EvasionTacticMode.NotchBeam)
            {
                // Beam perpendicular to the active seeker/illuminator LOS to collapse radial velocity into the Doppler notch.
                Vector3 refDir = Vector3.zero;
                if (hasSensorRef)
                    refDir = Vector3.ProjectOnPlane(sensorRefPos - acPos, Vector3.up);
                if (refDir.sqrMagnitude < 1e-4f)
                    refDir = Vector3.ProjectOnPlane(mPos - acPos, Vector3.up);
                if (refDir.sqrMagnitude < 1e-4f)
                    refDir = Vector3.ProjectOnPlane(missile._velocityVecInUnity, Vector3.up);

                if (refDir.sqrMagnitude > 1e-6f)
                {
                    Vector3 beamDir = Vector3.Cross(Vector3.up, refDir.normalized) * (beamSign < 0f ? -1f : 1f);
                    aircraft.Motioncontroller.CommandPosition = acPos + beamDir * lookAheadU;
                }
                return;
            }

            if (mode == EvasionTacticMode.IrIdleBreak)
            {
                Vector3 launchLine = Vector3.ProjectOnPlane(missile._launchPosition.ToUnity() - acPos, Vector3.up);
                if (launchLine.sqrMagnitude < 1e-6f)
                    launchLine = Vector3.ProjectOnPlane(mPos - acPos, Vector3.up);
                if (launchLine.sqrMagnitude > 1e-6f)
                {
                    Vector3 perp = Vector3.Cross(Vector3.up, -launchLine.normalized) * (beamSign < 0f ? -1f : 1f);
                    aircraft.Motioncontroller.CommandPosition = acPos + perp * lookAheadU;
                }
                return;
            }

            // DragToClutter / KinematicCold: turn cold away from missile.
            Vector3 away = Vector3.ProjectOnPlane(acPos - mPos, Vector3.up);
            if (away.sqrMagnitude > 1e-4f)
            {
                aircraft.Motioncontroller.CommandPosition = acPos + away.normalized * lookAheadU;
            }
        }

        private static float ComputePreferredBeamSign(
            Aircraft aircraft,
            Missile missile,
            ObservedThreatKind threatKind,
            bool hasSensorRef,
            Vector3 sensorRefPos)
        {
            Vector3 acPos = aircraft.transform.position;
            Vector3 fwd = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
            Vector3 perp;

            if (threatKind == ObservedThreatKind.IrOrMawsOnly)
            {
                Vector3 launchLine = Vector3.ProjectOnPlane(missile._launchPosition.ToUnity() - acPos, Vector3.up);
                if (launchLine.sqrMagnitude < 1e-6f)
                    launchLine = Vector3.ProjectOnPlane(missile.transform.position - acPos, Vector3.up);
                perp = Vector3.Cross(Vector3.up, -launchLine.normalized);
            }
            else
            {
                Vector3 refDir = hasSensorRef
                    ? Vector3.ProjectOnPlane(sensorRefPos - acPos, Vector3.up)
                    : Vector3.zero;
                if (refDir.sqrMagnitude < 1e-4f)
                    refDir = Vector3.ProjectOnPlane(missile.transform.position - acPos, Vector3.up);
                if (refDir.sqrMagnitude < 1e-4f)
                    refDir = Vector3.ProjectOnPlane(missile._velocityVecInUnity, Vector3.up);
                perp = Vector3.Cross(Vector3.up, refDir.normalized);
            }

            return Vector3.Dot(fwd, perp) >= 0f ? 1f : -1f;
        }

        private static float SampleSafeFloorMeters(Aircraft aircraft)
        {
            float maxTerrainU = 0f;
            float hereU = TerrainUtils.GetHeightAt(aircraft._geoPosition, log: false, isCalledFromJob: false, demPeak: true);
            if (float.IsFinite(hereU) && hereU > maxTerrainU)
                maxTerrainU = hereU;

            Vector3 fwd = Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up);
            if (fwd.sqrMagnitude > 1e-4f)
            {
                float headingDeg = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
                float closeU = TerrainUtils.GetHeightAt(
                    aircraft._geoPosition.GeoOffsetByDistanceOnHeading(TerrainSampleCloseNmi, headingDeg),
                    log: false, isCalledFromJob: false, demPeak: true);
                if (float.IsFinite(closeU) && closeU > maxTerrainU)
                    maxTerrainU = closeU;

                float nearU = TerrainUtils.GetHeightAt(
                    aircraft._geoPosition.GeoOffsetByDistanceOnHeading(TerrainSampleNearNmi, headingDeg),
                    log: false, isCalledFromJob: false, demPeak: true);
                if (float.IsFinite(nearU) && nearU > maxTerrainU)
                    maxTerrainU = nearU;

                float farU = TerrainUtils.GetHeightAt(
                    aircraft._geoPosition.GeoOffsetByDistanceOnHeading(TerrainSampleFarNmi, headingDeg),
                    log: false, isCalledFromJob: false, demPeak: true);
                if (float.IsFinite(farU) && farU > maxTerrainU)
                    maxTerrainU = farU;
            }

            float maxTerrainM = maxTerrainU * SpearUnits.MetersPerUnity;
            float llFloorM = float.IsFinite(aircraft.LowLevelFloorAGLHere) && aircraft.LowLevelFloorAGLHere > 0f
                ? aircraft.LowLevelFloorAGLHere * SpearUnits.MetersPerUnity
                : 0f;
            float seaMarginM = MathF.Max(AiEvasionMath.DefaultSeaFloorMarginMeters, llFloorM);
            float landMarginM = MathF.Max(AiEvasionMath.DefaultLandFloorMarginMeters, llFloorM);
            return AiEvasionMath.ComputeSafeTerrainFloorMeters(maxTerrainM, seaMarginM, landMarginM);
        }

        private static float ComputeSafeCornerFloorKnots(Aircraft aircraft)
        {
            bool hasAb = aircraft.Ap != null && aircraft.Ap._hasAfterburner;
            float baseMin = hasAb ? AiEvasionMath.MinCornerFloorKnots : 120.0f;
            if (aircraft.Motioncontroller is FixedWingFlightPhysics fw)
            {
                // Use 1G stall speed (NOT load-factor-scaled MinSafeSpeed) so hard break turns never feed back into forcing MIL thrust.
                float stallKt = fw.StallSpeed * SpearUnits.KnotsPerMps;
                float mult = hasAb ? 1.65f : 1.45f;
                float dynamicFloor = stallKt * mult;
                if (float.IsFinite(dynamicFloor) && dynamicFloor > baseMin)
                    return dynamicFloor;
            }
            return baseMin;
        }

        private static float GetCurrentAltMeters(Aircraft aircraft)
        {
            float y = aircraft.transform.position.y;
            return float.IsFinite(y) && y > 0f ? y * SpearUnits.MetersPerUnity : 0f;
        }

        private static float GetCurrentSpeedKnots(Aircraft aircraft)
        {
            float kts = aircraft._velocityInKnots;
            return float.IsFinite(kts) && kts > 0f ? kts : 0f;
        }

        private static float ComputeTimeToImpact(Aircraft aircraft, Missile missile)
        {
            Vector3 rel = aircraft.transform.position - missile.transform.position;
            float dist = rel.magnitude;
            if (!float.IsFinite(dist) || dist <= 1e-4f)
                return float.MaxValue;

            float closing = Vector3.Dot(missile._velocityVecInUnity - aircraft._velocityVecInUnity, rel / dist);
            if (!float.IsFinite(closing) || closing <= 0.5f)
                return float.MaxValue;

            return dist / closing;
        }

        private static float EstimateTimeoutSeconds(Missile missile, Vector3 ownVelocityU)
        {
            if (missile == null || missile._ap == null)
                return float.MaxValue;

            float tof = missile.TimeOfFlightAgainst(ownVelocityU);
            if (float.IsFinite(tof) && tof > 0f)
                return TimeoutShare * tof;

            if (missile.PredictedTimeOfFlight > 0f)
                return float.MaxValue;

            return missile._ap._maxFlightTime > 0f ? missile._ap._maxFlightTime : float.MaxValue;
        }

        private static bool IsIrMode(EvasionTacticMode m) =>
            m == EvasionTacticMode.IrIdleBreak || m == EvasionTacticMode.IrEndgameTurn;
    }
}
