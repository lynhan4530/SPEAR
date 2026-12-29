#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Fixes ASW movement and baffle-clearing state machine bugs:
    /// 1. 8x slower port turns in VesselStates.FormationSprint, FormationDrift, and
    ///    FormationClearBafflesListening (missing Math.Abs on negative heading errors).
    /// 2. Wires standalone Vessel sprint/drift through ClearBafflesTurningBack ->
    ///    ClearBafflesListening -> SelectMovementType (fixing vanilla's discarded instance).
    /// 3. Guards shared VesselStates.ClearBafflesTurningBack transitions explicitly with
    ///    FollowingFormation / !FollowingFormation, adds missing abort transitions, null-guards
    ///    CourseCommand reads, initializes _deltaHeading on entry, and clears owned
    ///    CourseCommand on every exit without ever clobbering foreign/player CourseCommand.
    /// 4. Preserves SubmarineStates.ClearBafflesTurningBack owned CourseCommand into
    ///    ClearBafflesListening while clearing it on any abort/non-listening transition.
    /// </summary>
    [HarmonyPatch]
    internal static class AswMovementAndBafflePatch
    {
        private static readonly AccessTools.FieldRef<Vessel, VesselStates.Default> RefVesselStateDefault =
            AccessTools.FieldRefAccess<Vessel, VesselStates.Default>("state_default");
        private static readonly AccessTools.FieldRef<StateMachine, Dictionary<IState, List<StateMachine.Transition>>> RefTransitions =
            AccessTools.FieldRefAccess<StateMachine, Dictionary<IState, List<StateMachine.Transition>>>("_transitions");

        private static readonly AccessTools.FieldRef<VesselStates.FormationSprint, Vessel> RefFormSprintVessel =
            AccessTools.FieldRefAccess<VesselStates.FormationSprint, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.FormationSprint, double> RefFormSprintStart =
            AccessTools.FieldRefAccess<VesselStates.FormationSprint, double>("_startTime");

        private static readonly AccessTools.FieldRef<VesselStates.FormationDrift, Vessel> RefFormDriftVessel =
            AccessTools.FieldRefAccess<VesselStates.FormationDrift, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.FormationDrift, float> RefFormDriftDist =
            AccessTools.FieldRefAccess<VesselStates.FormationDrift, float>("_driftDistanceInMiles");

        private static readonly AccessTools.FieldRef<VesselStates.FormationClearBafflesListening, Vessel> RefFormListenVessel =
            AccessTools.FieldRefAccess<VesselStates.FormationClearBafflesListening, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.FormationClearBafflesListening, double> RefFormListenStart =
            AccessTools.FieldRefAccess<VesselStates.FormationClearBafflesListening, double>("_startTime");
        private static readonly AccessTools.FieldRef<VesselStates.FormationClearBafflesListening, float> RefFormListenDuration =
            AccessTools.FieldRefAccess<VesselStates.FormationClearBafflesListening, float>("_duration");
        private static readonly AccessTools.FieldRef<VesselStates.FormationClearBafflesListening, float> RefFormListenDriftDist =
            AccessTools.FieldRefAccess<VesselStates.FormationClearBafflesListening, float>("_driftDistanceInMiles");
        private static readonly AccessTools.FieldRef<VesselStates.FormationClearBafflesListening, float> RefFormListenTargetHeading =
            AccessTools.FieldRefAccess<VesselStates.FormationClearBafflesListening, float>("_targetHeading");
        private static readonly AccessTools.FieldRef<VesselStates.FormationClearBafflesListening, bool> RefFormListenHasTowed =
            AccessTools.FieldRefAccess<VesselStates.FormationClearBafflesListening, bool>("_hasTowedSonar");

        private static readonly AccessTools.FieldRef<VesselStates.ClearBafflesTurningBack, Vessel> RefVesselTurnVessel =
            AccessTools.FieldRefAccess<VesselStates.ClearBafflesTurningBack, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.ClearBafflesTurningBack, float> RefVesselTurnDelta =
            AccessTools.FieldRefAccess<VesselStates.ClearBafflesTurningBack, float>("_deltaHeading");

        private static readonly AccessTools.FieldRef<VesselStates.ClearBafflesListening, Vessel> RefVesselListenVessel =
            AccessTools.FieldRefAccess<VesselStates.ClearBafflesListening, Vessel>("_vessel");

        private static readonly AccessTools.FieldRef<SubmarineStates.ClearBafflesTurningBack, Submarine> RefSubTurnSub =
            AccessTools.FieldRefAccess<SubmarineStates.ClearBafflesTurningBack, Submarine>("_submarine");
        private static readonly AccessTools.FieldRef<SubmarineStates.ClearBafflesTurningBack, float> RefSubTurnDelta =
            AccessTools.FieldRefAccess<SubmarineStates.ClearBafflesTurningBack, float>("_deltaHeading");

        private static readonly AccessTools.FieldRef<SubmarineStates.ClearBafflesListening, Submarine> RefSubListenSub =
            AccessTools.FieldRefAccess<SubmarineStates.ClearBafflesListening, Submarine>("_submarine");

        // -----------------------------------------------------------------
        // 1. Symmetric rudder damping fixes (8x slow port turns)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(VesselStates.FormationSprint), "setRudderBasedOnCourse")]
        [HarmonyPrefix]
        private static bool FormationSprintSetRudderPrefix(VesselStates.FormationSprint __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefFormSprintVessel == null)
                return true;

            Vessel vessel = RefFormSprintVessel(__instance);
            if (vessel == null)
                return false;

            double startTime = RefFormSprintStart != null ? RefFormSprintStart(__instance) : 0.0;
            if (GameTime.missionElapsedTime - startTime < 2.0 || !vessel.CommandPosition.HasValue)
                return false;

            (float heading, float rangeMeters) = vessel.Position.Value.HeadingRangeMeters(vessel.CommandPosition.Value);
            float delta = Utils.WrapAngle(heading - vessel.transform.eulerAngles.y);
            if (rangeMeters * 0.0005399568f < 0.5f)
                __instance.IsFinished = true;

            float rudder = AiAswMath.ComputeSymmetricRudderDeg(delta, 25f, 4f, 4f, 8f);
            vessel.setRudderAngle(rudder);
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.FormationDrift), "setRudderBasedOnCourse")]
        [HarmonyPrefix]
        private static bool FormationDriftSetRudderPrefix(VesselStates.FormationDrift __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefFormDriftVessel == null)
                return true;

            Vessel vessel = RefFormDriftVessel(__instance);
            if (vessel == null)
                return false;

            vessel.IsLoitering = false;
            if (!vessel.CommandPosition.HasValue)
            {
                __instance.IsAborted = true;
                return false;
            }

            (float heading, float rangeMeters) = vessel.Position.Value.HeadingRangeMeters(vessel.CommandPosition.Value);
            float delta = Utils.WrapAngle(heading - vessel.transform.eulerAngles.y);
            float rangeNm = rangeMeters * 0.0005399568f;
            float absDelta = Mathf.Abs(delta);
            float driftDistNm = RefFormDriftDist != null ? RefFormDriftDist(__instance) : 0f;

            if (rangeNm > driftDistNm)
            {
                if (absDelta > 30f)
                    __instance.IsAborted = true;
                else
                    __instance.IsFinished = true;
            }
            else if (rangeNm < 0.2f)
            {
                vessel.setTelegraph(0);
            }
            else if (rangeNm < 0.8f && absDelta > 90f)
            {
                vessel.setTelegraph(0);
            }
            else
            {
                vessel.setTelegraph(1);
            }

            float rudder = AiAswMath.ComputeSymmetricRudderDeg(delta, 25f, 2f, 4f, 8f);
            vessel.setRudderAngle(rudder);
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.FormationClearBafflesListening), nameof(VesselStates.FormationClearBafflesListening.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool FormationClearBafflesListeningFixedUpdatePrefix(VesselStates.FormationClearBafflesListening __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefFormListenVessel == null)
                return true;

            Vessel vessel = RefFormListenVessel(__instance);
            if (vessel == null)
                return false;

            if (vessel.Formation == null || vessel.IsFormationLeader ||
                (vessel.FormationStation != null && vessel.FormationStation.UnitActsIndependently.Value))
            {
                __instance.IsAborted = true;
            }

            double startTime = RefFormListenStart != null ? RefFormListenStart(__instance) : 0.0;
            if (__instance.IsAborted || GameTime.missionElapsedTime - startTime < 2.0)
                return false;

            float duration = RefFormListenDuration != null ? RefFormListenDuration(__instance) : 180f;
            if (GameTime.missionElapsedTime - startTime > (double)duration)
                __instance.IsFinished = true;

            if (vessel.GetNumberOfWaypoints() < 1)
                __instance.IsFinished = true;

            if (!__instance.IsFinished)
            {
                bool hasTowed = RefFormListenHasTowed == null || RefFormListenHasTowed(__instance);
                float targetHeading = RefFormListenTargetHeading != null ? RefFormListenTargetHeading(__instance) : vessel.Heading.Value;
                float driftDistNm = RefFormListenDriftDist != null ? RefFormListenDriftDist(__instance) : 0f;

                float desiredHeading;
                if (vessel.CommandPosition.HasValue)
                {
                    (float heading, float rangeMeters) = vessel.Position.Value.HeadingRangeMeters(vessel.CommandPosition.Value);
                    desiredHeading = hasTowed ? heading : targetHeading;
                    if (rangeMeters * 0.0005399568f > driftDistNm)
                        __instance.IsFinished = true;
                }
                else
                {
                    if (hasTowed)
                    {
                        __instance.IsFinished = true;
                        return false;
                    }
                    desiredHeading = targetHeading;
                }

                float delta = Utils.WrapAngle(desiredHeading - vessel.transform.eulerAngles.y);
                vessel.setTelegraph(1);
                float rudder = AiAswMath.ComputeSymmetricRudderDeg(delta, 25f, 2f, 4f, 8f);
                vessel.setRudderAngle(rudder);
            }

            return false;
        }

        [HarmonyPatch(typeof(VesselStates.FormationClearBafflesListening), nameof(VesselStates.FormationClearBafflesListening.onExit))]
        [HarmonyPostfix]
        private static void FormationClearBafflesListeningOnExitPostfix(VesselStates.FormationClearBafflesListening __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefFormListenVessel == null)
                return;

            Vessel vessel = RefFormListenVessel(__instance);
            AiAswRuntimeState.ClearOwnedBaffleCourse(vessel);
        }

        // -----------------------------------------------------------------
        // 2. Standalone Vessel baffle clearing & shared ClearBafflesTurningBack hygiene
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Vessel), "initStates")]
        [HarmonyPostfix]
        private static void VesselInitStatesPostfix(Vessel __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.StateMachine == null || RefTransitions == null)
                return;

            Dictionary<IState, List<StateMachine.Transition>> transitions = RefTransitions(__instance.StateMachine);
            if (transitions == null)
                return;

            VesselStates.Default stateDefault = RefVesselStateDefault != null ? RefVesselStateDefault(__instance) : null;
            VesselStates.SelectMovementType selectMovement = __instance._state_selectMovementType;
            VesselStates.Drift drift = null;
            VesselStates.ClearBafflesTurningBack clearBafflesTurningBack = null;
            VesselStates.FormationClearBafflesListening formationClearBafflesListening = null;
            VesselStates.MovingInFormation movingInFormation = null;

            foreach (KeyValuePair<IState, List<StateMachine.Transition>> kv in transitions)
            {
                if (kv.Key is VesselStates.Drift d) drift = d;
                else if (kv.Key is VesselStates.ClearBafflesTurningBack tb) clearBafflesTurningBack = tb;
                else if (kv.Key is VesselStates.FormationClearBafflesListening fl) formationClearBafflesListening = fl;
                else if (kv.Key is VesselStates.MovingInFormation mf) movingInFormation = mf;

                List<StateMachine.Transition> list = kv.Value;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    IState to = list[i]?.To;
                    if (to is VesselStates.Drift d2) drift = d2;
                    else if (to is VesselStates.ClearBafflesTurningBack tb2) clearBafflesTurningBack = tb2;
                    else if (to is VesselStates.FormationClearBafflesListening fl2) formationClearBafflesListening = fl2;
                    else if (to is VesselStates.MovingInFormation mf2) movingInFormation = mf2;
                }
            }

            if (stateDefault == null || selectMovement == null || drift == null ||
                clearBafflesTurningBack == null || formationClearBafflesListening == null || movingInFormation == null)
            {
                AiPlugin.Log?.LogWarning($"[AI] Vessel.initStates missing expected ASW states on {__instance.getUIDAndName()}; standalone baffle-clear wiring skipped.");
                return;
            }

            Vessel vessel = __instance;
            var clearBafflesListening = new VesselStates.ClearBafflesListening(vessel, 9);

            // Rewire Drift -> ClearBafflesTurningBack (standalone) instead of skipping straight to SelectMovementType.
            if (transitions.TryGetValue(drift, out List<StateMachine.Transition> driftTransitions) && driftTransitions != null)
            {
                for (int i = driftTransitions.Count - 1; i >= 0; i--)
                {
                    if (driftTransitions[i]?.To == selectMovement)
                        driftTransitions.RemoveAt(i);
                }
            }

            vessel.StateMachine.addTransition(
                drift,
                clearBafflesTurningBack,
                () => !vessel.FollowingFormation &&
                      vessel.SprintAndDriftDoctrine.Value &&
                      !AiAswRuntimeState.HasForeignCourseCommand(vessel) &&
                      vessel.CommandPosition.HasValue &&
                      drift.IsFinished);

            // Rebuild ClearBafflesTurningBack outgoing transitions with explicit aborts BEFORE completion.
            if (transitions.TryGetValue(clearBafflesTurningBack, out List<StateMachine.Transition> turnTransitions) && turnTransitions != null)
            {
                turnTransitions.Clear();
            }

            // Formation abort: lost formation, became leader, acting independently, or leader too fast for sprint-drift.
            vessel.StateMachine.addTransition(
                clearBafflesTurningBack,
                movingInFormation,
                () => vessel.FollowingFormation &&
                      (vessel.Formation == null ||
                       vessel.IsFormationLeader ||
                       (vessel.FormationStation != null && vessel.FormationStation.UnitActsIndependently.Value) ||
                       (vessel.Formation.LeaderStation?.UnitObject != null &&
                        vessel.VP._telegraphVelocities[5] - vessel.Formation.LeaderStation.UnitObject._velocityInKnots < 5f)));

            // Standalone / lost-formation abort back to Default.
            vessel.StateMachine.addTransition(
                clearBafflesTurningBack,
                stateDefault,
                () => !vessel.FollowingFormation &&
                      (!vessel.SprintAndDriftDoctrine.Value ||
                       !vessel.CommandPosition.HasValue ||
                       AiAswRuntimeState.HasForeignCourseCommand(vessel)));

            // Formation completion -> FormationClearBafflesListening.
            vessel.StateMachine.addTransition(
                clearBafflesTurningBack,
                formationClearBafflesListening,
                () => vessel.FollowingFormation && clearBafflesTurningBack.IsFinished);

            // Standalone completion -> ClearBafflesListening.
            vessel.StateMachine.addTransition(
                clearBafflesTurningBack,
                clearBafflesListening,
                () => !vessel.FollowingFormation &&
                      vessel.SprintAndDriftDoctrine.Value &&
                      vessel.CommandPosition.HasValue &&
                      !AiAswRuntimeState.HasForeignCourseCommand(vessel) &&
                      clearBafflesTurningBack.IsFinished);

            // Standalone ClearBafflesListening abort -> Default.
            vessel.StateMachine.addTransition(
                clearBafflesListening,
                stateDefault,
                () => vessel.FollowingFormation ||
                      !vessel.SprintAndDriftDoctrine.Value ||
                      !vessel.CommandPosition.HasValue ||
                      AiAswRuntimeState.HasForeignCourseCommand(vessel));

            // Standalone ClearBafflesListening completion -> SelectMovementType.
            vessel.StateMachine.addTransition(
                clearBafflesListening,
                selectMovement,
                () => !vessel.FollowingFormation &&
                      vessel.SprintAndDriftDoctrine.Value &&
                      vessel.CommandPosition.HasValue &&
                      !AiAswRuntimeState.HasForeignCourseCommand(vessel) &&
                      clearBafflesListening.IsFinished);

            // Clean owned CourseCommand whenever leaving ClearBafflesTurningBack to any non-listening state,
            // or leaving either listening state.
            StateMachine sm = vessel.StateMachine;
            AiAswRuntimeState.RegisterStateMachineHook(vessel.UniqueID, sm, (_, args) =>
            {
                if (vessel == null || vessel.IsDestroyed)
                    return;

                IState prev = sm.PreviousState;
                if (prev is VesselStates.ClearBafflesTurningBack)
                {
                    // Standalone ClearBafflesListening reads CourseCommand; FormationClearBafflesListening
                    // captures _targetHeading on enter and never reads CourseCommand, so clear on all
                    // transitions except into standalone ClearBafflesListening.
                    if (args?.newState != typeof(VesselStates.ClearBafflesListening))
                    {
                        AiAswRuntimeState.ClearOwnedBaffleCourse(vessel);
                    }
                }
                else if (prev is VesselStates.ClearBafflesListening ||
                         prev is VesselStates.FormationClearBafflesListening)
                {
                    AiAswRuntimeState.ClearOwnedBaffleCourse(vessel);
                }
            });
        }

        [HarmonyPatch(typeof(VesselStates.ClearBafflesTurningBack), nameof(VesselStates.ClearBafflesTurningBack.onEnter))]
        [HarmonyPostfix]
        private static void VesselClearBafflesTurningBackOnEnterPostfix(VesselStates.ClearBafflesTurningBack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVesselTurnVessel == null)
                return;

            Vessel vessel = RefVesselTurnVessel(__instance);
            if (vessel == null)
                return;

            if (vessel.CourseCommand?.Value is SetCourse sc)
                AiAswRuntimeState.RecordOwnedBaffleCourse(vessel.UniqueID, sc, !vessel.FollowingFormation);

            // Initialize _deltaHeading immediately on entry so IsFinished is not stale (< 2 deg)
            // from initialization or a previous baffle-clearing cycle before the first onFixedUpdate.
            if (RefVesselTurnDelta != null)
            {
                float demanded = vessel.CourseCommand?.Value != null
                    ? vessel.CourseCommand.Value.GetDemandedCourse(vessel)
                    : vessel.transform.eulerAngles.y;
                RefVesselTurnDelta(__instance) = Utils.WrapAngle(demanded - vessel.transform.eulerAngles.y);
            }
        }

        [HarmonyPatch(typeof(VesselStates.ClearBafflesTurningBack), nameof(VesselStates.ClearBafflesTurningBack.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool VesselClearBafflesTurningBackFixedUpdatePrefix(VesselStates.ClearBafflesTurningBack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVesselTurnVessel == null)
                return true;

            Vessel vessel = RefVesselTurnVessel(__instance);
            if (vessel == null)
                return false;

            ICourseCommand cmd = vessel.CourseCommand?.Value;
            if (cmd == null)
            {
                if (RefVesselTurnDelta != null)
                    RefVesselTurnDelta(__instance) = 0f;
                return false;
            }

            float delta = Utils.WrapAngle(cmd.GetDemandedCourse(vessel) - vessel.transform.eulerAngles.y);
            if (RefVesselTurnDelta != null)
                RefVesselTurnDelta(__instance) = delta;

            float rudder = AiAswMath.ApplyRudderDeadbandClamp(delta / 4f, 25f);
            vessel.setRudderAngle((int)rudder);
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.ClearBafflesListening), nameof(VesselStates.ClearBafflesListening.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool VesselClearBafflesListeningFixedUpdatePrefix(VesselStates.ClearBafflesListening __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVesselListenVessel == null)
                return true;

            Vessel vessel = RefVesselListenVessel(__instance);
            if (vessel == null)
                return false;

            float delta = 0f;
            ICourseCommand cmd = vessel.CourseCommand?.Value;
            if (cmd != null)
            {
                delta = Utils.WrapAngle(cmd.GetDemandedCourse(vessel) - vessel.transform.eulerAngles.y);
            }
            else if (vessel.CommandPosition.HasValue)
            {
                float heading = vessel.Position.Value.HeadingRangeMeters(vessel.CommandPosition.Value).heading;
                delta = Utils.WrapAngle(heading - vessel.transform.eulerAngles.y);
            }

            float rudder = AiAswMath.ApplyRudderDeadbandClamp(delta / 4f, 5f);
            vessel.setRudderAngle((int)rudder);
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.ClearBafflesListening), nameof(VesselStates.ClearBafflesListening.onExit))]
        [HarmonyPrefix]
        private static bool VesselClearBafflesListeningOnExitPrefix(VesselStates.ClearBafflesListening __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVesselListenVessel == null)
                return true;

            Vessel vessel = RefVesselListenVessel(__instance);
            // Clear only our owned baffle SetCourse; never clobber a foreign/player CourseCommand.
            AiAswRuntimeState.ClearOwnedBaffleCourse(vessel);
            return false;
        }

        // -----------------------------------------------------------------
        // 3. Submarine ClearBafflesTurningBack course preservation & ownership
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Submarine), "initStates")]
        [HarmonyPostfix]
        private static void SubmarineInitStatesPostfix(Submarine __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.StateMachine == null)
                return;

            Submarine sub = __instance;
            StateMachine sm = sub.StateMachine;
            AiAswRuntimeState.RegisterStateMachineHook(sub.UniqueID, sm, (_, args) =>
            {
                if (sub == null || sub.IsDestroyed)
                    return;

                IState prev = sm.PreviousState;
                if (prev is SubmarineStates.ClearBafflesTurningBack)
                {
                    if (args?.newState != typeof(SubmarineStates.ClearBafflesListening))
                        AiAswRuntimeState.ClearOwnedBaffleCourse(sub);
                }
                else if (prev is SubmarineStates.ClearBafflesListening)
                {
                    AiAswRuntimeState.ClearOwnedBaffleCourse(sub);
                }
            });
        }

        [HarmonyPatch(typeof(SubmarineStates.ClearBafflesTurningBack), nameof(SubmarineStates.ClearBafflesTurningBack.onEnter))]
        [HarmonyPostfix]
        private static void SubmarineClearBafflesTurningBackOnEnterPostfix(SubmarineStates.ClearBafflesTurningBack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSubTurnSub == null)
                return;

            Submarine sub = RefSubTurnSub(__instance);
            if (sub == null)
                return;

            if (sub.CourseCommand?.Value is SetCourse sc)
                AiAswRuntimeState.RecordOwnedBaffleCourse(sub.UniqueID, sc, isStandalone: true);

            // Initialize _deltaHeading on entry so hull-only submarines don't skip the 180-deg turn.
            if (RefSubTurnDelta != null)
            {
                float demanded = sub.CourseCommand?.Value != null
                    ? sub.CourseCommand.Value.GetDemandedCourse(sub)
                    : sub.transform.eulerAngles.y;
                RefSubTurnDelta(__instance) = Utils.WrapAngle(demanded - sub.transform.eulerAngles.y);
            }
        }

        [HarmonyPatch(typeof(SubmarineStates.ClearBafflesTurningBack), nameof(SubmarineStates.ClearBafflesTurningBack.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool SubmarineClearBafflesTurningBackFixedUpdatePrefix(SubmarineStates.ClearBafflesTurningBack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSubTurnSub == null)
                return true;

            Submarine sub = RefSubTurnSub(__instance);
            if (sub == null)
                return false;

            ICourseCommand cmd = sub.CourseCommand?.Value;
            if (cmd == null)
            {
                if (RefSubTurnDelta != null)
                    RefSubTurnDelta(__instance) = 0f;
                return false;
            }

            float delta = Utils.WrapAngle(cmd.GetDemandedCourse(sub) - sub.transform.eulerAngles.y);
            if (RefSubTurnDelta != null)
                RefSubTurnDelta(__instance) = delta;

            float rudder = AiAswMath.ApplyRudderDeadbandClamp(delta / 4f, 25f);
            sub.setRudderAngle((int)rudder);
            return false;
        }

        [HarmonyPatch(typeof(SubmarineStates.ClearBafflesTurningBack), nameof(SubmarineStates.ClearBafflesTurningBack.onExit))]
        [HarmonyPrefix]
        private static bool SubmarineClearBafflesTurningBackOnExitPrefix(SubmarineStates.ClearBafflesTurningBack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            // Skip vanilla's unconditional CourseCommand.Value = null so ClearBafflesListening
            // inherits the reciprocal/towed-array listening course. Non-listening exits are cleaned
            // up via the StateMachine.OnStateChanged hook registered in SubmarineInitStatesPostfix.
            return false;
        }

        [HarmonyPatch(typeof(SubmarineStates.ClearBafflesListening), nameof(SubmarineStates.ClearBafflesListening.onExit))]
        [HarmonyPrefix]
        private static bool SubmarineClearBafflesListeningOnExitPrefix(SubmarineStates.ClearBafflesListening __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSubListenSub == null)
                return true;

            Submarine sub = RefSubListenSub(__instance);
            if (sub != null)
            {
                AiAswRuntimeState.ClearOwnedBaffleCourse(sub);
                sub._lastBaffleClearTime = GameTime.missionElapsedTime;
            }
            return false;
        }
    }
}
