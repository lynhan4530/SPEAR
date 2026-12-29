#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using HelicopterStates;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Helicopter missile evasion state at Helicopter Priority 1 (AI + player when auto-defense
    /// is active and not player-overridden). Yields to Destroyed (-2), grounded Default (-1),
    /// BingoFuel (1), and _playerCommandOverride.
    /// Drops to safe NOE/terrain-mask floor, executes a hard lateral break turn, and triggers
    /// LaunchChaffAgainst honoring SoftKillReadyAfter and WeaponStatus.Hold.
    /// </summary>
    internal sealed class HeloMissileEvasion : HelicopterStates.StateTemplate
    {
        private const double EvalIntervalSec = 0.5;
        private const float CoastSec = 4.0f;
        private const float BreakLookAheadNm = 2.0f;
        private const float TerrainSampleNearNmi = 0.15f;
        private const float TerrainSampleFarNmi = 0.40f;
        private const int MaxHeloTelegraphStep = 4;

        private double _lastEvalTime = -1000.0;
        private double _lastThreatSeenTime = -1000.0;
        private int _missileId;
        private int _cmFiredForMissileId;

        private bool _savedAltValid;
        private float _savedAltUnity;
        private bool _savedCmdPosValid;
        private GeoPosition _savedCmdPos;
        private GeoPosition _lastIssuedCmdPos;
        private bool _savedSpeedValid;
        private SpeedRequest _savedSpeed;
        private SpeedRequest _lastIssuedSpeed;

        public HeloMissileEvasion(Helicopter helicopter, int priority)
            : base(helicopter, priority)
        {
        }

        public override void onEnter()
        {
            base.IsFinished = false;
            _lastEvalTime = -1000.0;
            _lastThreatSeenTime = GameTime.missionElapsedTime;
            _cmFiredForMissileId = 0;

            _savedAltValid = _helicopter != null;
            _savedAltUnity = _helicopter != null ? _helicopter.DesiredAltitude.Value : 0f;
            _savedCmdPosValid = _helicopter != null && _helicopter.CommandPosition.HasValue;
            _savedCmdPos = _savedCmdPosValid ? _helicopter.CommandPosition.Value : default;
            _lastIssuedCmdPos = _savedCmdPos;
            _savedSpeedValid = false;

            Missile threat = HeloMissileEvasionPatch.FindUrgentObservableMissile(_helicopter);
            _missileId = threat != null ? threat.UniqueID : 0;
            if (threat != null)
                UpdateEvasion(threat, GameTime.missionElapsedTime);
        }

        public override void onFixedUpdate()
        {
            if (!AiPlugin.IsActive || _helicopter == null || _helicopter.IsDestroyed ||
                !_helicopter._isInFlight || _helicopter._playerCommandOverride ||
                !Globals._testIsUnitDefenseActive)
            {
                base.IsFinished = true;
                return;
            }

            double now = GameTime.missionElapsedTime;
            if (now - _lastEvalTime < EvalIntervalSec)
                return;
            _lastEvalTime = now;

            Missile threat = HeloMissileEvasionPatch.FindUrgentObservableMissile(_helicopter);
            if (threat == null)
            {
                if (now - _lastThreatSeenTime >= CoastSec)
                    base.IsFinished = true;
                return;
            }

            _lastThreatSeenTime = now;
            if (_missileId != threat.UniqueID)
                _missileId = threat.UniqueID;

            UpdateEvasion(threat, now);
        }

        public override void onExit()
        {
            if (_helicopter != null && !_helicopter.IsDestroyed)
            {
                if (_savedAltValid)
                    _helicopter.DesiredAltitude.Value = _savedAltUnity;

                // Restore CommandPosition only if player didn't issue a new position mid-evasion.
                if (_helicopter.CommandPosition.HasValue &&
                    GeoApproxEqual(_helicopter.CommandPosition.Value, _lastIssuedCmdPos))
                {
                    _helicopter.CommandPosition = _savedCmdPosValid ? _savedCmdPos : (GeoPosition?)null;
                }

                // Restore speed command only if player didn't change speed mid-evasion.
                if (_savedSpeedValid && _helicopter.Speed != null && _helicopter.Speed.Request.Equals(_lastIssuedSpeed))
                {
                    if (_savedSpeed.Kind != SpeedKind.None)
                        _helicopter.SetSpeedCommand(in _savedSpeed);
                }
            }

            _savedAltValid = false;
            _savedCmdPosValid = false;
            _savedSpeedValid = false;
            _missileId = 0;
            base.onExit();
        }

        private void UpdateEvasion(Missile missile, double now)
        {
            if (_helicopter == null || missile == null || !_helicopter.Position.HasValue || !missile.Position.HasValue)
                return;

            GeoPosition myGeo = _helicopter.Position.Value;
            (float missileBearingDeg, _) = myGeo.HeadingRangeMeters(missile.Position.Value);

            // Sample terrain along both current heading and chosen break direction so a hard turn
            // toward elevated terrain/coastline never dives below the safe AGL/ASL floor.
            float terrainAltM = SampleMaxTerrainMeters(myGeo, _helicopter.Heading.Value, 0f, sampleBreak: false);
            float currentAltM = MathF.Max(0f, _helicopter.getHeightInMeters());

            HeloEvadeCommand cmd = AiSignatureAndDefenseMath.ComputeHeloEvadeAltAndCourse(
                missileBearingDeg,
                terrainAltM,
                currentAltM,
                _helicopter.Heading.Value,
                AiSignatureAndDefenseMath.DefaultHeloSeaFloorMeters,
                AiSignatureAndDefenseMath.DefaultHeloLandFloorMeters);

            float breakTerrainM = SampleMaxTerrainMeters(myGeo, _helicopter.Heading.Value, cmd.BreakCourseDeg, sampleBreak: true);
            if (breakTerrainM > terrainAltM)
            {
                cmd = AiSignatureAndDefenseMath.ComputeHeloEvadeAltAndCourse(
                    missileBearingDeg,
                    breakTerrainM,
                    currentAltM,
                    _helicopter.Heading.Value,
                    AiSignatureAndDefenseMath.DefaultHeloSeaFloorMeters,
                    AiSignatureAndDefenseMath.DefaultHeloLandFloorMeters);
            }

            // Command NOE/terrain-mask floor (never below safe AGL/ASL clearance).
            float cmdAltUnity = cmd.SafeAltMeters * SpearUnits.UnityPerMeter;
            _helicopter.DesiredAltitude.Value = cmdAltUnity;

            // Hard lateral break turn via CommandPosition without wiping player waypoints.
            GeoPosition breakPos = myGeo.GeoOffsetByDistanceOnHeading(BreakLookAheadNm, cmd.BreakCourseDeg);
            breakPos._height = cmdAltUnity;
            _helicopter.CommandPosition = breakPos;
            _lastIssuedCmdPos = breakPos;

            // Dash speed if allowed (honors player speed lock on player helicopters).
            if (AiSafetyMath.ShouldAllowStateSpeedChange(_helicopter.IsPlayerObject, !_helicopter.AllowCombatSpeedControl))
            {
                if (!_savedSpeedValid && _helicopter.Speed != null)
                {
                    _savedSpeed = _helicopter.Speed.Request;
                    _savedSpeedValid = true;
                }
                _helicopter.setTelegraph(MaxHeloTelegraphStep);
                if (_helicopter.Speed != null)
                    _lastIssuedSpeed = _helicopter.Speed.Request;
            }

            // Coordinated CM trigger: only latch per-missile ID when a suitable dispenser is actually ready
            // so cooldown/reload windows or mismatched bands never burn the one-shot dispense trigger.
            if (_cmFiredForMissileId != missile.UniqueID &&
                _helicopter._weaponStatus != ObjectBase.WeaponStatus.Hold &&
                HasReadySuitableDispenser(_helicopter, missile))
            {
                double firstSeen = AiRuntimeState.GetOrSetEvasionFirstSeen(_helicopter.UniqueID, now);
                if (ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), _helicopter))
                {
                    _helicopter.LaunchChaffAgainst(missile);
                    _cmFiredForMissileId = missile.UniqueID;
                }
            }
        }

        private static bool HasReadySuitableDispenser(Helicopter helo, Missile missile)
        {
            List<WeaponSystemChaff> chaffs = helo?._obp?._chaffWeapons;
            if (chaffs == null || chaffs.Count == 0)
                return false;

            ThreatGuidanceClass threatClass = AiObservationHelper.ClassifyMissileThreat(helo, missile);
            DecoyBand band = threatClass == ThreatGuidanceClass.Rf
                ? DecoyBand.Chaff
                : threatClass == ThreatGuidanceClass.Ir
                    ? DecoyBand.Flare
                    : DecoyBand.Both;

            for (int i = 0; i < chaffs.Count; i++)
            {
                WeaponSystemChaff ws = chaffs[i];
                if (ws == null || ws.Inoperable.Value || ws._ammoInUse?._ap == null)
                    continue;
                CountermeasureKind kind = AiObservationHelper.ClassifyDispenser(ws._ammoInUse._ap, isAirborneLauncher: true);
                if (!AiSafetyMath.IsDispenserSuitableForThreat(kind, threatClass))
                    continue;
                if (ws.ReadyToLaunch(band))
                    return true;
            }
            return false;
        }

        private static float SampleMaxTerrainMeters(GeoPosition myGeo, float headingDeg, float breakHeadingDeg, bool sampleBreak)
        {
            float maxU = 0f;
            float hereU = TerrainUtils.GetHeightAt(myGeo, log: false, isCalledFromJob: false, demPeak: true);
            if (float.IsFinite(hereU) && hereU > maxU)
                maxU = hereU;

            float dirDeg = sampleBreak ? breakHeadingDeg : headingDeg;
            if (float.IsFinite(dirDeg))
            {
                float nearU = TerrainUtils.GetHeightAt(
                    myGeo.GeoOffsetByDistanceOnHeading(TerrainSampleNearNmi, dirDeg),
                    log: false, isCalledFromJob: false, demPeak: true);
                if (float.IsFinite(nearU) && nearU > maxU)
                    maxU = nearU;

                float farU = TerrainUtils.GetHeightAt(
                    myGeo.GeoOffsetByDistanceOnHeading(TerrainSampleFarNmi, dirDeg),
                    log: false, isCalledFromJob: false, demPeak: true);
                if (float.IsFinite(farU) && farU > maxU)
                    maxU = farU;
            }

            return maxU / SpearUnits.UnityPerMeter;
        }

        private static bool GeoApproxEqual(GeoPosition a, GeoPosition b)
        {
            return Math.Abs(a._latitude - b._latitude) < 1e-5 &&
                   Math.Abs(a._longitude - b._longitude) < 1e-5;
        }
    }

    [HarmonyPatch]
    internal static class HeloMissileEvasionPatch
    {
        private const int HeloEvasionPriority = 1;

        private static readonly AccessTools.FieldRef<Helicopter, HelicopterStates.Default> RefHeloDefault =
            AccessTools.FieldRefAccess<Helicopter, HelicopterStates.Default>("state_default");

        [HarmonyPatch(typeof(Helicopter), "initStates")]
        [HarmonyPostfix]
        private static void HelicopterInitStatesPostfix(Helicopter __instance)
        {
            if (__instance == null || __instance.StateMachine == null || RefHeloDefault == null)
                return;

            HelicopterStates.Default defaultState = RefHeloDefault(__instance);
            if (defaultState == null)
                return;

            var evadeState = new HeloMissileEvasion(__instance, HeloEvasionPriority);
            __instance.StateMachine.addAnyTransition(evadeState, () =>
                AiPlugin.IsActive &&
                __instance.StateMachine.CurrentState != evadeState &&
                __instance.StateMachine.CurrentState != null &&
                __instance.StateMachine.CurrentState.Priority > HeloEvasionPriority &&
                ShouldEnterHeloEvasion(__instance));

            __instance.StateMachine.addTransition(evadeState, defaultState, () => evadeState.IsFinished);
        }

        private static bool ShouldEnterHeloEvasion(Helicopter helo)
        {
            if (helo == null || helo.IsDestroyed || !helo._isInFlight ||
                helo._playerCommandOverride || !Globals._testIsUnitDefenseActive)
            {
                return false;
            }

            Missile threat = FindUrgentObservableMissile(helo);
            if (threat == null)
                return false;

            double now = GameTime.missionElapsedTime;
            double firstSeen = AiRuntimeState.GetOrSetEvasionFirstSeen(helo.UniqueID, now);
            return ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), helo);
        }

        internal static Missile FindUrgentObservableMissile(Helicopter helo)
        {
            if (helo == null)
                return null;

            Missile best = null;
            float bestDistSq = float.PositiveInfinity;
            Vector3 myPos = helo.transform.position;

            if (AiObservationHelper.IsEwWarningActive &&
                EwWarningManager.TryGetMostUrgentMissileThreat(helo, out Missile ewMissile, out _, out _, out _) &&
                ewMissile != null && !ewMissile.IsDestroyed)
            {
                best = ewMissile;
                bestDistSq = (ewMissile.transform.position - myPos).sqrMagnitude;
            }

            if (helo.ThreateningMissile is Missile tm && !tm.IsDestroyed &&
                AiObservationHelper.IsMissileObservable(helo, tm))
            {
                float dSq = (tm.transform.position - myPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    best = tm;
                    bestDistSq = dSq;
                }
            }

            List<Missile> dangerous = helo._dangerousMissiles;
            if (dangerous != null)
            {
                for (int i = 0; i < dangerous.Count; i++)
                {
                    Missile m = dangerous[i];
                    if (m == null || m.IsDestroyed)
                        continue;
                    if (!AiObservationHelper.IsMissileObservable(helo, m))
                        continue;

                    float dSq = (m.transform.position - myPos).sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        best = m;
                        bestDistSq = dSq;
                    }
                }
            }

            return best;
        }
    }
}
