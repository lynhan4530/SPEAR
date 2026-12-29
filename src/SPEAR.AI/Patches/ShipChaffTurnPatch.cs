#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;
using VesselStates;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// AI-only ship chaff-seduction wind turn state at Vessel Priority 3.
    /// Yields to PerformingAirOps (0), PlayerOverride (1), CounterLaunch (1),
    /// TorpedoEvasion (2), and AvoidingCollision (3).
    /// Places ship broadside with relative-wind bias so chaff bloom drifts across the
    /// inbound RF seeker line-of-sight. Zero allocations on fixed updates.
    /// </summary>
    internal sealed class ShipChaffSeductionTurn : VesselStates.StateTemplate
    {
        private const double EvalIntervalSec = 0.5;
        private const float CoastSec = 4.0f;
        private const float BroadsideToleranceDeg = 28.0f;
        private const float EmergencyChaffRangeNm = 2.0f;

        private readonly SetCourse _courseOrder = new SetCourse(0f);
        private double _lastEvalTime = -1000.0;
        private double _lastThreatSeenTime = -1000.0;
        private float _targetCourseDeg;
        private bool _hasTargetCourse;
        private int _missileId;
        private int _chaffTriggeredForMissileId;
        private bool _ownsCourseCommand;

        public ShipChaffSeductionTurn(Vessel vessel, int priority)
            : base(vessel, priority)
        {
        }

        public override void onEnter()
        {
            base.IsFinished = false;
            _lastEvalTime = -1000.0;
            _lastThreatSeenTime = GameTime.missionElapsedTime;
            _hasTargetCourse = false;
            _ownsCourseCommand = false;
            _chaffTriggeredForMissileId = 0;

            Missile threat = ShipChaffTurnPatch.FindUrgentRfOrUnknownMissile(_vessel);
            _missileId = threat != null ? threat.UniqueID : 0;
            if (threat != null)
                UpdateCourseAndChaff(threat, GameTime.missionElapsedTime);
        }

        public override void onFixedUpdate()
        {
            if (!AiPlugin.IsActive || _vessel == null || _vessel.IsDestroyed ||
                _vessel.IsPlayerObject || _vessel._performingAirOps || _vessel._playerCommandOverride ||
                _vessel.ThreatingTorpedo != null ||
                (Globals._collisionAvoidance && _vessel.CollisionAvoidance?.UnitToAvoid != null) ||
                !Globals._testIsUnitDefenseActive || _vessel._weaponStatus == ObjectBase.WeaponStatus.Hold)
            {
                base.IsFinished = true;
                return;
            }

            double now = GameTime.missionElapsedTime;
            if (now - _lastEvalTime >= EvalIntervalSec)
            {
                _lastEvalTime = now;

                Missile threat = ShipChaffTurnPatch.FindUrgentRfOrUnknownMissile(_vessel);
                if (threat == null)
                {
                    if (now - _lastThreatSeenTime >= CoastSec)
                    {
                        base.IsFinished = true;
                        return;
                    }
                }
                else
                {
                    _lastThreatSeenTime = now;
                    if (_missileId != threat.UniqueID)
                        _missileId = threat.UniqueID;

                    UpdateCourseAndChaff(threat, now);
                }
            }

            // Apply proportional rudder directly every fixed tick (Vessel.OnFixedUpdate does not
            // drive CourseCommand on custom states; matches VesselStates.TorpedoEvasion).
            if (_hasTargetCourse)
                ApplyRudderToward(_targetCourseDeg);
        }

        public override void onExit()
        {
            if (_vessel != null)
            {
                _vessel.setRudderAngle(0f);
                if (_ownsCourseCommand && ReferenceEquals(_vessel.CourseCommand.Value, _courseOrder))
                    _vessel.CourseCommand.Value = null;
            }
            _hasTargetCourse = false;
            _ownsCourseCommand = false;
            _missileId = 0;
            base.onExit();
        }

        private void ApplyRudderToward(float desiredCourseDeg)
        {
            float err = AiSignatureAndDefenseMath.WrapDelta180(desiredCourseDeg - _vessel.Heading.Value);
            float rudder = Mathf.Clamp(err, -25f, 25f);
            float abs = MathF.Abs(rudder);
            if (abs < 0.25f)
                rudder = 0f;
            else if (abs < 1f)
                rudder = MathF.Sign(rudder);
            _vessel.setRudderAngle(rudder);
        }

        private void UpdateCourseAndChaff(Missile missile, double now)
        {
            if (_vessel == null || missile == null || !_vessel.Position.HasValue || !missile.Position.HasValue)
                return;

            (float missileBearingDeg, float missileDistMeters) = _vessel.Position.Value.HeadingRangeMeters(missile.Position.Value);
            float missileDistNm = missileDistMeters / 1852.0f;
            float windFromDeg = 0f;
            float windSpeedKt = 0f;
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudsManager cm = Singleton<CloudsManager>.Instance;
                windFromDeg = cm.GetWindOriginAzimuth();
                windSpeedKt = cm.GetWindSpeedInKnots();
            }

            float targetCourseDeg = AiSignatureAndDefenseMath.ComputeShipChaffSeductionCourseDeg(
                missileBearingDeg,
                windFromDeg,
                windSpeedKt,
                _vessel._velocityInKnots,
                _vessel.Heading.Value);

            _targetCourseDeg = targetCourseDeg;
            _hasTargetCourse = true;
            _courseOrder.Course.Value = targetCourseDeg;
            if (!ReferenceEquals(_vessel.CourseCommand.Value, _courseOrder))
            {
                _vessel.CourseCommand.Value = _courseOrder;
                _ownsCourseCommand = true;
            }
            ApplyRudderToward(targetCourseDeg);

            // Trigger ship chaff once per missile ID once approaching broadside (or immediately inside 2 nm),
            // and only latch after confirming a dispenser is ready so reload/cooldown windows don't burn the trigger.
            if (_chaffTriggeredForMissileId != missile.UniqueID)
            {
                float headingErr = MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(_vessel.Heading.Value - targetCourseDeg));
                if ((headingErr <= BroadsideToleranceDeg || missileDistNm <= EmergencyChaffRangeNm) &&
                    ShipChaffTurnPatch.HasReadyRfChaffDispenser(_vessel))
                {
                    double firstSeen = AiRuntimeState.GetOrSetEvasionFirstSeen(_vessel.UniqueID, now);
                    if (ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), _vessel))
                    {
                        _vessel.LaunchChaffAgainst(missile);
                        _chaffTriggeredForMissileId = missile.UniqueID;
                    }
                }
            }
        }
    }

    [HarmonyPatch]
    internal static class ShipChaffTurnPatch
    {
        private const int ChaffTurnPriority = 3;
        private const float MaxChaffTurnRangeNm = 18.0f;
        private const float AlwaysAcceptChaffRangeNm = 3.0f;
        private const float MinChaffAspectDot = 0.25f;

        private static readonly AccessTools.FieldRef<Vessel, VesselStates.Default> RefVesselDefault =
            AccessTools.FieldRefAccess<Vessel, VesselStates.Default>("state_default");

        [HarmonyPatch(typeof(Vessel), "initStates")]
        [HarmonyPostfix]
        private static void VesselInitStatesPostfix(Vessel __instance)
        {
            if (__instance == null || __instance.StateMachine == null || RefVesselDefault == null)
                return;

            VesselStates.Default defaultState = RefVesselDefault(__instance);
            if (defaultState == null)
                return;

            var chaffState = new ShipChaffSeductionTurn(__instance, ChaffTurnPriority);
            __instance.StateMachine.addAnyTransition(chaffState, () =>
                AiPlugin.IsActive &&
                __instance.StateMachine.CurrentState != chaffState &&
                __instance.StateMachine.CurrentState != null &&
                __instance.StateMachine.CurrentState.Priority > ChaffTurnPriority &&
                ShouldEnterChaffTurn(__instance));

            __instance.StateMachine.addTransition(chaffState, defaultState, () => chaffState.IsFinished);
        }

        private static bool ShouldEnterChaffTurn(Vessel vessel)
        {
            if (vessel == null || vessel.IsDestroyed || vessel.IsPlayerObject)
                return false;

            if (vessel._performingAirOps || vessel._playerCommandOverride ||
                vessel.ThreatingTorpedo != null ||
                (Globals._collisionAvoidance && vessel.CollisionAvoidance?.UnitToAvoid != null) ||
                !Globals._testIsUnitDefenseActive || vessel._weaponStatus == ObjectBase.WeaponStatus.Hold)
            {
                return false;
            }

            if (!HasReadyRfChaffDispenser(vessel))
                return false;

            Missile threat = FindUrgentRfOrUnknownMissile(vessel);
            if (threat == null)
                return false;

            double now = GameTime.missionElapsedTime;
            double firstSeen = AiRuntimeState.GetOrSetEvasionFirstSeen(vessel.UniqueID, now);
            return ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), vessel);
        }

        internal static Missile FindUrgentRfOrUnknownMissile(Vessel vessel)
        {
            if (vessel == null)
                return null;

            Missile best = null;
            float bestDistSq = float.PositiveInfinity;
            Vector3 myPos = vessel.transform.position;

            if (vessel.ThreateningMissile is Missile tm && !tm.IsDestroyed &&
                AiObservationHelper.IsMissileObservable(vessel, tm) &&
                IsEligibleRfOrUnknownThreat(vessel, tm) &&
                IsWithinChaffTurnEnvelope(vessel, tm))
            {
                best = tm;
                bestDistSq = (tm.transform.position - myPos).sqrMagnitude;
            }

            List<Missile> dangerous = vessel._dangerousMissiles;
            if (dangerous != null)
            {
                for (int i = 0; i < dangerous.Count; i++)
                {
                    Missile m = dangerous[i];
                    if (m == null || m.IsDestroyed)
                        continue;
                    if (!AiObservationHelper.IsMissileObservable(vessel, m))
                        continue;
                    if (!IsEligibleRfOrUnknownThreat(vessel, m))
                        continue;
                    if (!IsWithinChaffTurnEnvelope(vessel, m))
                        continue;

                    float distSq = (m.transform.position - myPos).sqrMagnitude;
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        best = m;
                    }
                }
            }

            return best;
        }

        private static bool IsWithinChaffTurnEnvelope(Vessel vessel, Missile missile)
        {
            if (vessel == null || missile == null || !vessel.Position.HasValue || !missile.Position.HasValue)
                return false;

            (_, float distMeters) = vessel.Position.Value.HeadingRangeMeters(missile.Position.Value);
            float distNm = distMeters / 1852.0f;
            float dot = 1.0f;
            if (distNm > AlwaysAcceptChaffRangeNm)
            {
                Vector3 toShip = vessel.transform.position - missile.transform.position;
                float sqrMag = toShip.sqrMagnitude;
                if (sqrMag > 1e-4f)
                    dot = Vector3.Dot(missile.transform.forward, toShip / Mathf.Sqrt(sqrMag));
            }

            return AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(
                distNm,
                MaxChaffTurnRangeNm,
                checkAspect: true,
                headingToTargetDot: dot,
                minAspectDot: MinChaffAspectDot,
                alwaysAcceptRangeNm: AlwaysAcceptChaffRangeNm);
        }

        private static bool IsEligibleRfOrUnknownThreat(Vessel vessel, Missile missile)
        {
            ThreatGuidanceClass cls = AiObservationHelper.ClassifyMissileThreat(vessel, missile);
            return cls == ThreatGuidanceClass.Rf || cls == ThreatGuidanceClass.Unknown;
        }

        internal static bool HasReadyRfChaffDispenser(Vessel vessel)
        {
            List<WeaponSystemChaff> chaffs = vessel._obp?._chaffWeapons;
            if (chaffs == null || chaffs.Count == 0)
                return false;

            for (int i = 0; i < chaffs.Count; i++)
            {
                WeaponSystemChaff ws = chaffs[i];
                if (ws == null || ws.Inoperable.Value || ws._ammoInUse?._ap == null)
                    continue;

                CountermeasureKind kind = AiObservationHelper.ClassifyDispenser(ws._ammoInUse._ap, isAirborneLauncher: false);
                if (kind == CountermeasureKind.ChaffOnly || kind == CountermeasureKind.Combined || kind == CountermeasureKind.Unknown)
                {
                    if (ws.ReadyToLaunch(DecoyBand.Chaff) || ws.ReadyToLaunch(DecoyBand.Both))
                        return true;
                }
            }
            return false;
        }
    }
}
