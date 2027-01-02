#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Launch/recovery-aware automatic carrier wind-turns inside VesselStates.PerformingAirOps
    /// with Priority-0 safety yield (TorpedoEvasion, AvoidingCollision) and immediate
    /// player manual helm override preservation.
    /// </summary>
    [HarmonyPatch]
    internal static class DeckWindTurnPatch
    {
        private const float PreLaunchTurnLeadSec = 60f;
        private const float ReturnTurnDistanceNm = 15f;
        private const float ManualOverrideHeadingDeltaDeg = 3.0f;

        private struct SavedHelmState
        {
            public bool Valid;
            public ICourseCommand Course;
            public int Telegraph;
            public float SpeedKt;
            public bool HasSpeed;
        }

        internal static void Reset()
        {
            // All per-vessel wind-turn state lives in AirOpsDeckRuntimeState.
        }

        /// <summary>
        /// Explicit player button action ("↻ Wind" in Flight Deck status bar):
        /// clears any prior manual helm override and immediately aligns the carrier
        /// into the optimal launch/recovery wind heading.
        /// </summary>
        internal static void CommandExplicitTurnIntoWind(Vessel vessel)
        {
            if (vessel == null || vessel.IsDestroyed)
                return;
            FlightDeck deck = vessel._obp?._flightDeck;
            if (deck == null || !deck.AirOpsAllowed || deck.DisabledByMission)
                return;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(vessel);
            if (entry == null)
                return;

            entry.PlayerManualOverride = false;
            entry.ExplicitWindTurnRequested = true;
            entry.SuppressOnExitReset = false;

            EvaluateDemand(deck, out bool hasLaunch, out bool hasRecovery, out float reqLaunchWod, out bool isHeloOnlyActive);
            if (!hasLaunch && !hasRecovery)
                hasLaunch = true;

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            AirOpsRastSystemKind shipRast = AirOpsDeckGateService.GetShipRastSystem(deck, out _);
            bool hasRast = shipRast != AirOpsRastSystemKind.None;
            AirOpsDeckGateSnapshot snap = AirOpsDeckGateService.Evaluate(deck);
            float maxSpd = AirOpsDeckGateService.GetEffectiveMaxSpeedKt(vessel, seaState);

            AirOpsWindTurnCommand cmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
                in profile,
                vessel.Heading.Value,
                vessel._velocityInKnots,
                maxSpd,
                windOriginDeg,
                windSpeedKt,
                reqLaunchWod,
                hasLaunch,
                hasRecovery,
                isHeloOnlyActive,
                hasRast,
                snap.SeaStateTier);

            if (cmd.ShouldTurn)
            {
                ApplyWindTurnOrder(vessel, entry, cmd.TargetHeadingDeg, cmd.TargetSpeedKt);
                vessel._performingAirOps = true;
                entry.WindTurnActive = true;
            }
        }

        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.OnUpdate))]
        [HarmonyPostfix]
        private static void FlightDeckOnUpdatePostfix(FlightDeck __instance)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates)
                return;
            if (__instance == null || !(__instance._baseObject is Vessel vessel) || vessel.IsDestroyed)
                return;

            double now = GameTime.missionElapsedTime;
            AirOpsDeckGateService.UpdateVesselListSample(vessel, now);

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(vessel);
            if (entry == null)
                return;

            bool safetyYield = ShouldYieldForSafety(vessel);
            DetectPlayerManualOverride(vessel, entry);

            EvaluateDemand(__instance, out bool hasLaunch, out bool hasRecovery, out float reqLaunchWod, out bool isHeloOnlyActive);
            bool hasDemand = hasLaunch || hasRecovery || entry.ExplicitWindTurnRequested;

            if (!hasDemand)
            {
                // Reset manual override once the air-ops cycle finishes so the next cycle can auto-turn.
                entry.PlayerManualOverride = false;
                return;
            }

            // Do not fight deck closures caused by Red sea state, sustained list, or active fire.
            AirOpsDeckGateSnapshot snap = AirOpsDeckGateService.Evaluate(__instance);
            bool structurallyOpen = snap.CanLaunchFixedWing || snap.CanLaunchHelicopter;
            if (!structurallyOpen && !entry.ExplicitWindTurnRequested)
            {
                if (vessel._performingAirOps)
                {
                    entry.SuppressOnExitReset = entry.PlayerManualOverride;
                    vessel._performingAirOps = false;
                }
                return;
            }

            bool playerAllowed = !vessel.AcceptsOrdersFromPlayer ||
                                 entry.ExplicitWindTurnRequested ||
                                 (AirOpsPlugin.AutoTurnPlayerCarriersIntoWind && !entry.PlayerManualOverride);

            if (safetyYield || !playerAllowed)
            {
                if (vessel._performingAirOps)
                {
                    entry.SuppressOnExitReset = entry.PlayerManualOverride || safetyYield;
                    vessel._performingAirOps = false;
                }
                return;
            }

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(__instance);
            AirOpsRastSystemKind shipRast = AirOpsDeckGateService.GetShipRastSystem(__instance, out _);
            bool hasRast = shipRast != AirOpsRastSystemKind.None;
            float maxSpd = AirOpsDeckGateService.GetEffectiveMaxSpeedKt(vessel, seaState);

            AirOpsWindTurnCommand cmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
                in profile,
                vessel.Heading.Value,
                vessel._velocityInKnots,
                maxSpd,
                windOriginDeg,
                windSpeedKt,
                reqLaunchWod,
                hasLaunch || entry.ExplicitWindTurnRequested,
                hasRecovery,
                isHeloOnlyActive,
                hasRast,
                snap.SeaStateTier);

            if (cmd.ShouldTurn || entry.ExplicitWindTurnRequested)
            {
                vessel._performingAirOps = true;
            }
            else if (vessel._performingAirOps)
            {
                // Release Priority-0 PerformingAirOps when a helo escort is already inside its green wind envelope.
                entry.SuppressOnExitReset = true;
                vessel._performingAirOps = false;
            }
        }

        [HarmonyPatch(typeof(VesselStates.PerformingAirOps), nameof(VesselStates.PerformingAirOps.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool PerformingAirOpsOnFixedUpdatePrefix(VesselStates.PerformingAirOps __instance, Vessel ____vessel)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates)
                return true;
            if (____vessel == null || ____vessel.IsDestroyed)
                return true;

            FlightDeck deck = ____vessel._obp?._flightDeck;
            if (deck == null)
                return true;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(____vessel);
            if (entry == null)
                return true;

            DetectPlayerManualOverride(____vessel, entry);
            bool safetyYield = ShouldYieldForSafety(____vessel);
            bool playerAllowed = !____vessel.AcceptsOrdersFromPlayer ||
                                 entry.ExplicitWindTurnRequested ||
                                 (AirOpsPlugin.AutoTurnPlayerCarriersIntoWind && !entry.PlayerManualOverride);

            if (safetyYield || !playerAllowed)
            {
                entry.SuppressOnExitReset = entry.PlayerManualOverride || safetyYield;
                ____vessel._performingAirOps = false;
                return false;
            }

            EvaluateDemand(deck, out bool hasLaunch, out bool hasRecovery, out float reqLaunchWod, out bool isHeloOnlyActive);
            if (!hasLaunch && !hasRecovery && !entry.ExplicitWindTurnRequested)
                return false;

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            AirOpsRastSystemKind shipRast = AirOpsDeckGateService.GetShipRastSystem(deck, out _);
            bool hasRast = shipRast != AirOpsRastSystemKind.None;
            AirOpsDeckGateSnapshot snap = AirOpsDeckGateService.Evaluate(deck);
            float maxSpd = AirOpsDeckGateService.GetEffectiveMaxSpeedKt(____vessel, seaState);

            AirOpsWindTurnCommand cmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
                in profile,
                ____vessel.Heading.Value,
                ____vessel._velocityInKnots,
                maxSpd,
                windOriginDeg,
                windSpeedKt,
                reqLaunchWod,
                hasLaunch || entry.ExplicitWindTurnRequested,
                hasRecovery,
                isHeloOnlyActive,
                hasRast,
                snap.SeaStateTier);

            if (!cmd.ShouldTurn && !entry.ExplicitWindTurnRequested)
            {
                // Helo escort already in green wind envelope: exit Priority-0 PerformingAirOps cleanly.
                entry.SuppressOnExitReset = true;
                ____vessel._performingAirOps = false;
                return false;
            }

            ApplyWindTurnOrder(____vessel, entry, cmd.TargetHeadingDeg, cmd.TargetSpeedKt);
            entry.WindTurnActive = true;
            float deltaHeading = Utils.WrapAngle(cmd.TargetHeadingDeg - ____vessel.Heading.Value);
            ____vessel.SetRudderToHeading(deltaHeading);
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.PerformingAirOps), nameof(VesselStates.PerformingAirOps.onExit))]
        [HarmonyPrefix]
        private static void PerformingAirOpsOnExitPrefix(Vessel ____vessel, out SavedHelmState __state)
        {
            __state = default;
            if (!AirOpsPlugin.IsActive || ____vessel == null)
                return;

            if (AirOpsDeckRuntimeState.TryGet(____vessel, out DeckRuntimeEntry entry) && entry.SuppressOnExitReset)
            {
                __state = new SavedHelmState
                {
                    Valid = true,
                    Course = ____vessel.CourseCommand.Value,
                    Telegraph = ____vessel._telegraph,
                    SpeedKt = ____vessel.SpeedCommand.Value != null ? ____vessel.SpeedCommand.Value.SpeedInKnots : 0f,
                    HasSpeed = ____vessel.SpeedCommand.Value != null
                };
            }
        }

        [HarmonyPatch(typeof(VesselStates.PerformingAirOps), nameof(VesselStates.PerformingAirOps.onExit))]
        [HarmonyPostfix]
        private static void PerformingAirOpsOnExitPostfix(Vessel ____vessel, SavedHelmState __state)
        {
            if (____vessel == null)
                return;

            if (AirOpsDeckRuntimeState.TryGet(____vessel, out DeckRuntimeEntry entry))
            {
                entry.WindTurnActive = false;
                entry.ExplicitWindTurnRequested = false;
                entry.HasCommandedWindCourse = false;
                entry.LastCommandedCourseObj = null;
                entry.SuppressOnExitReset = false;
            }

            if (__state.Valid)
            {
                ____vessel.CourseCommand.Value = __state.Course;
                ____vessel._telegraph = __state.Telegraph;
                if (__state.HasSpeed)
                {
                    var restoreSpeed = new ConstantSpeed(__state.SpeedKt, ____vessel);
                    ____vessel.SetSpeedCommand(in restoreSpeed);
                }
            }
        }

        private static void ApplyWindTurnOrder(Vessel vessel, DeckRuntimeEntry entry, float targetHeadingDeg, float targetSpeedKt)
        {
            float normHdg = AirOpsWodAndWeatherMath.Normalize360(targetHeadingDeg);
            if (!entry.HasCommandedWindCourse ||
                entry.LastCommandedCourseObj == null ||
                Math.Abs(AirOpsWodAndWeatherMath.DeltaAngleDeg(entry.LastCommandedWindHeadingDeg, normHdg)) > 0.25f ||
                !ReferenceEquals(vessel.CourseCommand.Value, entry.LastCommandedCourseObj))
            {
                var setCourse = new SetCourse(normHdg);
                vessel.CourseCommand.Value = setCourse;
                entry.LastCommandedCourseObj = setCourse;
                entry.LastCommandedWindHeadingDeg = normHdg;
                entry.HasCommandedWindCourse = true;
            }

            if (Math.Abs(vessel.SpeedCommand.Value.SpeedInKnots - targetSpeedKt) > 0.2f)
            {
                var order = new ConstantSpeed(targetSpeedKt, vessel);
                vessel.SetSpeedCommand(in order);
            }
            entry.LastCommandedWindSpeedKt = targetSpeedKt;

            if (vessel.CommandPosition.HasValue)
            {
                entry.LastSeenCommandPos = vessel.CommandPosition.Value;
                entry.HasSeenCommandPos = true;
            }
            else
            {
                entry.HasSeenCommandPos = false;
            }
        }

        private static bool ShouldYieldForSafety(Vessel vessel)
        {
            if (vessel._playerCommandOverride)
                return true;
            if (Globals._testIsUnitDefenseActive && vessel.ThreatingTorpedo != null && (DM._subAIAppliesToPlayer || !vessel.IsPlayerObject))
                return true;
            if (Globals._collisionAvoidance && vessel.CollisionAvoidance != null && vessel.CollisionAvoidance.UnitToAvoid != null)
                return true;
            return false;
        }

        private static void DetectPlayerManualOverride(Vessel vessel, DeckRuntimeEntry entry)
        {
            if (!vessel.AcceptsOrdersFromPlayer || !entry.WindTurnActive || !entry.HasCommandedWindCourse)
                return;

            // Detect newly placed player waypoint.
            if (vessel.CommandPosition.HasValue)
            {
                GeoPosition curPos = vessel.CommandPosition.Value;
                if (!entry.HasSeenCommandPos ||
                    Math.Abs(curPos.Latitude - entry.LastSeenCommandPos.Latitude) > 1e-4 ||
                    Math.Abs(curPos.Longitude - entry.LastSeenCommandPos.Longitude) > 1e-4)
                {
                    entry.PlayerManualOverride = true;
                    entry.ExplicitWindTurnRequested = false;
                    entry.LastSeenCommandPos = curPos;
                    entry.HasSeenCommandPos = true;
                    return;
                }
            }

            ICourseCommand cmd = vessel.CourseCommand.Value;
            if (cmd != null && !ReferenceEquals(cmd, entry.LastCommandedCourseObj))
            {
                float demanded = cmd.GetDemandedCourse(vessel);
                if (Math.Abs(AirOpsWodAndWeatherMath.DeltaAngleDeg(entry.LastCommandedWindHeadingDeg, demanded)) > ManualOverrideHeadingDeltaDeg)
                {
                    entry.PlayerManualOverride = true;
                    entry.ExplicitWindTurnRequested = false;
                }
            }
        }

        private static void EvaluateDemand(
            FlightDeck deck,
            out bool hasLaunch,
            out bool hasRecovery,
            out float requiredLaunchWodKt,
            out bool isHeloOnlyActive)
        {
            hasLaunch = false;
            hasRecovery = false;
            requiredLaunchWodKt = 0f;
            bool sawFixedWing = false;
            bool sawHelo = false;

            if (deck.HifrReceiver != null && deck.AirOpsAllowed)
            {
                hasRecovery = true;
                sawHelo = true;
            }

            TrulyObservableCollection<FlightDeckTask> tasks = deck.FlightDeckTasks;
            if (tasks != null)
            {
                AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
                float timingMult = 1f;
                if (Singleton<OptionsManager>.InstanceExists() &&
                    Globals._multipliers.TryGetValue(Singleton<OptionsManager>.Instance.FlightDeckTimingsMode, out float m) && m > 0.01f)
                {
                    timingMult = m;
                }

                for (int i = 0; i < tasks.Count; i++)
                {
                    FlightDeckTask task = tasks[i];
                    if (task == null || task._isCancelled)
                        continue;

                    IState state = task._stateMachine?.CurrentState;
                    if (task is PendingLaunchTask plt)
                    {
                        if (!plt.launchAllowed)
                            continue;

                        bool launchImminent = state is HandlePendingLaunchTask;
                        if (!launchImminent && state is HandleReadyUpTask)
                        {
                            float crews = Math.Max(1f, plt.AssignedGroundCrew);
                            float remSec = plt._duration / (timingMult * crews);
                            launchImminent = remSec <= PreLaunchTurnLeadSec;
                        }

                        if (!launchImminent)
                            continue;

                        hasLaunch = true;
                        VehicleTypeOnBoard vtob = plt.VehicleType;
                        bool isHelo = vtob != null && vtob._type == VehicleType.Helicopter;
                        if (isHelo)
                        {
                            sawHelo = true;
                        }
                        else
                        {
                            sawFixedWing = true;
                            Loadout ld = vtob?.Loadouts != null && plt._loadoutIndex >= 0 && plt._loadoutIndex < vtob.Loadouts.Count
                                ? vtob.Loadouts[plt._loadoutIndex]
                                : null;
                            CachedLoadoutMassInfo mass = AirOpsDeckGateService.GetOrComputeLoadoutMass(vtob, ld);
                            float ratio = AirOpsWodAndWeatherMath.ComputeExternalMassRatio(mass.EmptyMassKg, mass.LoadoutMassKg, mass.LoadoutFuelKg);
                            AirOpsLoadoutWeightTier tier = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(
                                mass.EmptyMassKg, mass.LoadoutMassKg, mass.LoadoutFuelKg,
                                mass.HasSurfaceOrdnance,
                                vtob != null && vtob._isLarge,
                                vtob != null && vtob._isVeryLarge);
                            float req = AirOpsWodAndWeatherMath.GetRequiredLaunchWodKt(profile.DeckKind, false, tier, ratio);
                            if (req > requiredLaunchWodKt)
                                requiredLaunchWodKt = req;
                        }
                    }
                    else if (task is LaunchTask)
                    {
                        hasLaunch = true;
                        if (task.Vehicle is Helicopter)
                            sawHelo = true;
                        else
                            sawFixedWing = true;
                    }
                    else if (state is HoldingPattern)
                    {
                        hasRecovery = true;
                        if (task.Vehicle is Helicopter)
                            sawHelo = true;
                        else
                            sawFixedWing = true;
                    }
                    else if (task.Vehicle != null && task.CountsAsPerformingAirOps)
                    {
                        hasRecovery = true;
                        if (task.Vehicle is Helicopter)
                            sawHelo = true;
                        else
                            sawFixedWing = true;
                    }
                    else if (task is ReturnTask && task.Vehicle != null)
                    {
                        float distUnity = Vector3.Distance(task.Vehicle.transform.position, deck._baseObject.transform.position);
                        float distNm = distUnity * SpearUnits.NmiPerUnity;
                        if (distNm <= ReturnTurnDistanceNm)
                        {
                            hasRecovery = true;
                            if (task.Vehicle is Helicopter)
                                sawHelo = true;
                            else
                                sawFixedWing = true;
                        }
                    }
                }
            }

            isHeloOnlyActive = sawHelo && !sawFixedWing;
        }
    }
}
