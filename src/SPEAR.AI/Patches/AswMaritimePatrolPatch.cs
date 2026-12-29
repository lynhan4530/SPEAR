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
    /// Wave 5B MaritimePatrol &amp; Contact-ID patches:
    /// 1. Selectively enables AI-only AircraftStates.MaritimePatrol for UnitRoles.MPA aircraft
    ///    without flipping Globals.useExperimentalAircraftAI globally.
    /// 2. Guards _surfaceSearchRadars enable on both AircraftStates.MaritimePatrol.onEnter()
    ///    and HelicopterStates.MaritimePatrol.onEnter() against Emcon / _excludeFromAIRadarRoutine
    ///    / PlayerOverride.
    /// 3. Replaces AircraftStates.MaritimePatrol.InitStates() with zero-GC transitions and
    ///    passive-first / active-fallback sonobuoy deployment (honoring Emcon, WeaponStatus.Hold,
    ///    ammo count, cooldown, safe airspeed/altitude clamps, and AP gain snapshot restore).
    /// 4. Enables HelicopterStates.MaritimePatrol for standalone and sonobuoy-only ASW helos
    ///    (wiring SpiralSearch + LaySonobouys, relaxing Formation == null abort, null-guarding
    ///    Formation/LeaderStation across all sub-states, clamping speed safely, and null-guarding
    ///    SelectWeaponForEngagement / GetSalvoSize).
    /// 5. Fixes AircraftStates.IdentifySubSurfaceContact and IdentifySurfaceContact null-target
    ///    fallthrough crashes and replaces raw _target.transform.position fly-to with
    ///    Vehicle.KnownUnityPosition.
    /// </summary>
    [HarmonyPatch]
    internal static class AswMaritimePatrolPatch
    {
        private const float SonobuoySpacingUnity = 31.749971f;
        private const float SonobuoyRunInUnity = 29.761875f;
        private const float DefaultMpaOrbitRadiusUnity = 55f;
        private const float MinMpaAltUnity = 0.87f; // ~192 ft fallback floor

        private static readonly AccessTools.FieldRef<StateMachine, Dictionary<IState, List<StateMachine.Transition>>> RefTransitions =
            AccessTools.FieldRefAccess<StateMachine, Dictionary<IState, List<StateMachine.Transition>>>("_transitions");

        private static readonly AccessTools.FieldRef<Aircraft, AircraftStates.Default> RefAcStateDefault =
            AccessTools.FieldRefAccess<Aircraft, AircraftStates.Default>("state_default");
        private static readonly AccessTools.FieldRef<Helicopter, HelicopterStates.Default> RefHeloStateDefault =
            AccessTools.FieldRefAccess<Helicopter, HelicopterStates.Default>("state_default");

        private static readonly AccessTools.FieldRef<AircraftStates.StateTemplate, Aircraft> RefAcStateAircraft =
            AccessTools.FieldRefAccess<AircraftStates.StateTemplate, Aircraft>("_aircraft");
        private static readonly AccessTools.FieldRef<HelicopterStates.StateTemplate, Helicopter> RefHeloStateHelicopter =
            AccessTools.FieldRefAccess<HelicopterStates.StateTemplate, Helicopter>("_helicopter");

        private static readonly AccessTools.FieldRef<AircraftStates.MaritimePatrol, double> RefAcMpaTimeEntered =
            AccessTools.FieldRefAccess<AircraftStates.MaritimePatrol, double>("_timeEnteredState");
        private static readonly AccessTools.FieldRef<AircraftStates.MaritimePatrol.LaySonobouys, AircraftStates.MaritimePatrol> RefAcLayParent =
            AccessTools.FieldRefAccess<AircraftStates.MaritimePatrol.LaySonobouys, AircraftStates.MaritimePatrol>("_parentState");
        private static readonly AccessTools.FieldRef<AircraftStates.MaritimePatrol.LaySonobouys, string> RefAcLayBuoyType =
            AccessTools.FieldRefAccess<AircraftStates.MaritimePatrol.LaySonobouys, string>("_sonobouyType");
        private static readonly AccessTools.FieldRef<AircraftStates.MaritimePatrol.LaySonobouys, Ammunition> RefAcLayAmmo =
            AccessTools.FieldRefAccess<AircraftStates.MaritimePatrol.LaySonobouys, Ammunition>("_ammunition");
        private static readonly AccessTools.FieldRef<AircraftStates.MaritimePatrol.LaySonobouys, GeoPosition> RefAcLayInitialPoint =
            AccessTools.FieldRefAccess<AircraftStates.MaritimePatrol.LaySonobouys, GeoPosition>("_initialPoint");
        private static readonly AccessTools.FieldRef<AircraftStates.MaritimePatrol.LaySonobouys, bool> RefAcLayReachedIp =
            AccessTools.FieldRefAccess<AircraftStates.MaritimePatrol.LaySonobouys, bool>("_reachedInitialPoint");

        private static readonly AccessTools.FieldRef<HelicopterStates.MaritimePatrol, double> RefHeloMpaTimeEntered =
            AccessTools.FieldRefAccess<HelicopterStates.MaritimePatrol, double>("_timeEnteredState");
        private static readonly AccessTools.FieldRef<HelicopterStates.MaritimePatrol.LaySonobouys, HelicopterStates.MaritimePatrol> RefHeloLayParent =
            AccessTools.FieldRefAccess<HelicopterStates.MaritimePatrol.LaySonobouys, HelicopterStates.MaritimePatrol>("_parentState");
        private static readonly AccessTools.FieldRef<HelicopterStates.MaritimePatrol.LaySonobouys, string> RefHeloLayBuoyType =
            AccessTools.FieldRefAccess<HelicopterStates.MaritimePatrol.LaySonobouys, string>("_sonobouyType");
        private static readonly AccessTools.FieldRef<HelicopterStates.MaritimePatrol.LaySonobouys, Ammunition> RefHeloLayAmmo =
            AccessTools.FieldRefAccess<HelicopterStates.MaritimePatrol.LaySonobouys, Ammunition>("_ammunition");
        private static readonly AccessTools.FieldRef<HelicopterStates.MaritimePatrol.LaySonobouys, GeoPosition> RefHeloLayInitialPoint =
            AccessTools.FieldRefAccess<HelicopterStates.MaritimePatrol.LaySonobouys, GeoPosition>("_initialPoint");
        private static readonly AccessTools.FieldRef<HelicopterStates.MaritimePatrol.LaySonobouys, bool> RefHeloLayReachedIp =
            AccessTools.FieldRefAccess<HelicopterStates.MaritimePatrol.LaySonobouys, bool>("_reachedInitialPoint");

        private static readonly AccessTools.FieldRef<AircraftStates.IdentifySubSurfaceContact, IState> RefIdSubParent =
            AccessTools.FieldRefAccess<AircraftStates.IdentifySubSurfaceContact, IState>("_parentState");
        private static readonly AccessTools.FieldRef<AircraftStates.IdentifySubSurfaceContact, Vehicle> RefIdSubVehicle =
            AccessTools.FieldRefAccess<AircraftStates.IdentifySubSurfaceContact, Vehicle>("_vehicle");
        private static readonly AccessTools.FieldRef<AircraftStates.IdentifySubSurfaceContact, ObjectBase> RefIdSubTarget =
            AccessTools.FieldRefAccess<AircraftStates.IdentifySubSurfaceContact, ObjectBase>("_target");

        private static readonly AccessTools.FieldRef<AircraftStates.IdentifySurfaceContact, IState> RefIdSurfParent =
            AccessTools.FieldRefAccess<AircraftStates.IdentifySurfaceContact, IState>("_parentState");
        private static readonly AccessTools.FieldRef<AircraftStates.IdentifySurfaceContact, Vehicle> RefIdSurfVehicle =
            AccessTools.FieldRefAccess<AircraftStates.IdentifySurfaceContact, Vehicle>("_vehicle");
        private static readonly AccessTools.FieldRef<AircraftStates.IdentifySurfaceContact, ObjectBase> RefIdSurfTarget =
            AccessTools.FieldRefAccess<AircraftStates.IdentifySurfaceContact, ObjectBase>("_target");

        // -----------------------------------------------------------------
        // 1. Selective AI-only Aircraft MaritimePatrol transitions
        //    (Globals.useExperimentalAircraftAI stays false)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), "initStates")]
        [HarmonyPostfix]
        private static void AircraftInitStatesPostfix(Aircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.StateMachine == null || RefTransitions == null)
                return;

            Dictionary<IState, List<StateMachine.Transition>> transitions = RefTransitions(__instance.StateMachine);
            if (transitions == null)
                return;

            AircraftStates.Default stateDefault = RefAcStateDefault != null ? RefAcStateDefault(__instance) : null;
            AircraftStates.MovingInFormation movingInFormation = null;
            AircraftStates.Loitering loitering = null;
            AircraftStates.MaritimePatrol maritimePatrol = null;

            foreach (KeyValuePair<IState, List<StateMachine.Transition>> kv in transitions)
            {
                if (kv.Key is AircraftStates.MovingInFormation mf) movingInFormation = mf;
                else if (kv.Key != null && kv.Key.GetType() == typeof(AircraftStates.Loitering)) loitering = (AircraftStates.Loitering)kv.Key;
                else if (kv.Key is AircraftStates.MaritimePatrol mp) maritimePatrol = mp;

                List<StateMachine.Transition> list = kv.Value;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    IState to = list[i]?.To;
                    if (to is AircraftStates.MovingInFormation mf2) movingInFormation = mf2;
                    else if (to != null && to.GetType() == typeof(AircraftStates.Loitering)) loitering = (AircraftStates.Loitering)to;
                    else if (to is AircraftStates.MaritimePatrol mp2) maritimePatrol = mp2;
                }
            }

            if (stateDefault == null || maritimePatrol == null)
                return;

            Aircraft aircraft = __instance;

            // Default -> MaritimePatrol for AI MPA arriving at waypoint or executing an ASW assignment.
            aircraft.StateMachine.addTransition(
                stateDefault,
                maritimePatrol,
                () => CanEnterAiAircraftMaritimePatrol(aircraft));

            // Exact-type Loitering -> MaritimePatrol (excludes AEW/Orbit subclasses).
            // Vanilla transitions MPAs to Loitering upon reaching their station/waypoint.
            if (loitering != null)
            {
                aircraft.StateMachine.addTransition(
                    loitering,
                    maritimePatrol,
                    () => CanEnterAiAircraftMaritimePatrol(aircraft));
            }

            if (movingInFormation != null)
            {
                aircraft.StateMachine.addTransition(
                    movingInFormation,
                    maritimePatrol,
                    () => aircraft.Formation != null &&
                          aircraft.FormationStation != null &&
                          aircraft.FormationStation.Role == StationRole.MPA &&
                          CanEnterAiAircraftMaritimePatrol(aircraft));
            }
        }

        private static bool CanEnterAiAircraftMaritimePatrol(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.IsDestroyed || !aircraft._isInFlight || aircraft._obp == null)
                return false;

            var roles = aircraft.Ap?._unitRoles;
            bool isMpaRole = roles != null && roles.Contains(ObjectBaseParameters.UnitRoles.MPA);
            bool isExcludedRole = roles != null &&
                                  (roles.Contains(ObjectBaseParameters.UnitRoles.AEW) ||
                                   roles.Contains(ObjectBaseParameters.UnitRoles.Tanker) ||
                                   roles.Contains(ObjectBaseParameters.UnitRoles.Fighter));

            Order.Type orderType = aircraft.CurrentOrder?.Value != null
                ? aircraft.CurrentOrder.Value.OrderType
                : Order.Type.None;
            bool isRtbOrRefuelOrAttack =
                Order.IsFlightDeckRecoveryOrder(orderType) ||
                orderType == Order.Type.Refuel ||
                orderType == Order.Type.Attack ||
                aircraft.ActiveRefuelTask != null;

            float orbitRadius = (aircraft.Ap != null && aircraft.Ap._wingSpan > 0f && !float.IsNaN(aircraft.Ap._wingSpan))
                ? 150f * aircraft.Ap._wingSpan * 0.0148809375f
                : DefaultMpaOrbitRadiusUnity;

            float dist;
            if (aircraft.GetNumberOfWaypoints() > 0)
            {
                dist = aircraft.GetDistToCurrentActiveWaypoint();
            }
            else if (AiAswRuntimeState.IsUnitAssignedToAsw(aircraft.UniqueID) ||
                     (aircraft.StateMachine?.CurrentState != null &&
                      aircraft.StateMachine.CurrentState.GetType() == typeof(AircraftStates.Loitering) &&
                      aircraft.LoiterPosition.HasValue))
            {
                dist = 0f;
            }
            else
            {
                dist = float.MaxValue;
            }

            return AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(
                aircraft.IsPlayerObject,
                aircraft.HasControl,
                aircraft._playerCommandOverride,
                isMpaRole,
                isExcludedRole,
                isRtbOrRefuelOrAttack,
                dist,
                orbitRadius);
        }

        // -----------------------------------------------------------------
        // 2. AircraftStates.MaritimePatrol enter/update/exit + LaySonobouys
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol), nameof(AircraftStates.MaritimePatrol.onEnter))]
        [HarmonyPrefix]
        private static bool AircraftMaritimePatrolOnEnterPrefix(AircraftStates.MaritimePatrol __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft.IsDestroyed)
            {
                __instance.IsFinished = true;
                return false;
            }

            __instance.IsFinished = false;
            __instance.mpaStateMachine = new StateMachine();
            BuildAircraftMpaStates(__instance, aircraft);
            aircraft.setTelegraph(GetPatrolTelegraph(aircraft, isHelicopter: false));
            EnableSurfaceSearchRadarsIfAllowed(aircraft);
            aircraft._lastBaseState = __instance;
            AiAswRuntimeState.SetPatrolSubState(aircraft.UniqueID, __instance.mpaStateMachine.CurrentStateName);
            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol), nameof(AircraftStates.MaritimePatrol.onUpdate))]
        [HarmonyPostfix]
        private static void AircraftMaritimePatrolOnUpdatePostfix(AircraftStates.MaritimePatrol __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null)
                return;

            if (aircraft._playerCommandOverride || aircraft.IsDestroyed || !aircraft._isInFlight)
            {
                __instance.IsFinished = true;
                return;
            }

            AiAswRuntimeState.SetPatrolSubState(aircraft.UniqueID, __instance.mpaStateMachine?.CurrentStateName);
        }

        private static void BuildAircraftMpaStates(AircraftStates.MaritimePatrol parent, Aircraft aircraft)
        {
            var sm = parent.mpaStateMachine;
            var search = new AircraftStates.MaritimePatrol.Search(parent, aircraft, 5);
            float orbitRadius = (aircraft.Ap != null && aircraft.Ap._wingSpan > 0f && !float.IsNaN(aircraft.Ap._wingSpan))
                ? 150f * aircraft.Ap._wingSpan
                : DefaultMpaOrbitRadiusUnity / 0.0148809375f;
            var orbitSearch = new AircraftStates.MaritimePatrol.OrbitSearch(parent, aircraft, 5, orbitRadius);
            var spiralSearch = new AircraftStates.MaritimePatrol.SpiralSearch(parent, aircraft, 5);
            var creepingLineSearch = new AircraftStates.MaritimePatrol.CreepingLineSearch(parent, aircraft, 5);

            sm.addTransition(
                search,
                creepingLineSearch,
                () => aircraft.InFormation.Value &&
                      !aircraft.IsFormationLeader &&
                      aircraft.Formation?.LeaderStation?.UnitObject != null &&
                      aircraft.Formation.LeaderStation.UnitObject._type == ObjectBase.ObjectType.Vessel &&
                      aircraft.GetDistToCurrentActiveWaypointInMiles() < 1f);

            sm.addTransition(
                search,
                spiralSearch,
                () => (!aircraft.InFormation.Value || aircraft.Formation?.LeaderStation?.UnitObject == null) &&
                      aircraft.GetDistToCurrentActiveWaypointInMiles() < 1f);

            var identifySurface = new AircraftStates.IdentifySurfaceContact(parent, aircraft, 4);
            Func<bool> surfaceCondition = () =>
                GameTime.missionElapsedTime - (RefAcMpaTimeEntered != null ? RefAcMpaTimeEntered(parent) : 0.0) >= 60.0 &&
                HasUnknownPlottedContact(aircraft._taskforce, ObjectBase.ObjectType.Vessel);
            sm.addTransition(search, identifySurface, surfaceCondition);
            sm.addTransition(orbitSearch, identifySurface, surfaceCondition);
            sm.addTransition(spiralSearch, identifySurface, surfaceCondition);
            sm.addTransition(creepingLineSearch, identifySurface, surfaceCondition);
            sm.addTransition(identifySurface, search, () => identifySurface.IsFinished);

            var identifySub = new AircraftStates.IdentifySubSurfaceContact(parent, aircraft, 4);
            Func<bool> subCondition = () =>
                GameTime.missionElapsedTime - (RefAcMpaTimeEntered != null ? RefAcMpaTimeEntered(parent) : 0.0) >= 60.0 &&
                HasUnknownPlottedContact(aircraft._taskforce, ObjectBase.ObjectType.Submarine);
            sm.addTransition(search, identifySub, subCondition);
            sm.addTransition(orbitSearch, identifySub, subCondition);
            sm.addTransition(spiralSearch, identifySub, subCondition);
            sm.addTransition(creepingLineSearch, identifySub, subCondition);
            sm.addTransition(identifySub, search, () => identifySub.IsFinished);

            FindSonobuoyReferences(aircraft, out string passiveRef, out string activeRef);
            bool hasPassive = !string.IsNullOrEmpty(passiveRef);
            bool hasActive = !string.IsNullOrEmpty(activeRef);

            if (hasPassive)
            {
                var layPassive = new AircraftStates.MaritimePatrol.LaySonobouys(parent, aircraft, 3, passiveRef);
                Ammunition passiveAmmoObj = aircraft.getAmmunitionByName(passiveRef);
                layPassive.dropInterval = AiAswAssignmentMath.ComputeSonobuoyCooldownSec(
                    passiveAmmoObj?._ap != null ? passiveAmmoObj._ap._lifeTime : 0f,
                    0f);
                layPassive.lastDropTime = -layPassive.dropInterval;

                Func<bool> passiveCondition = () =>
                {
                    if (sm.CurrentState == null || sm.CurrentState.Priority <= layPassive.Priority)
                        return false;
                    // Persisted cooldown prevents Aligning -> Default -> MaritimePatrol re-entry spam.
                    if (!AiAswRuntimeState.IsSonobuoyCooldownElapsed(aircraft.UniqueID, isActive: false, GameTime.missionElapsedTime, layPassive.dropInterval))
                        return false;
                    int pCount = aircraft.getAmmunitionAmountByName(passiveRef);
                    int aCount = hasActive ? aircraft.getAmmunitionAmountByName(activeRef) : 0;
                    return AiAswAssignmentMath.SelectSonobuoy(
                        hasPassive, pCount, hasActive, aCount,
                        aircraft.Emcon != null && aircraft.Emcon.Value,
                        aircraft._weaponStatus == ObjectBase.WeaponStatus.Hold,
                        aircraft._playerCommandOverride) == SonobuoySelection.Passive;
                };

                sm.addTransition(search, layPassive, passiveCondition);
                sm.addTransition(orbitSearch, layPassive, passiveCondition);
                sm.addTransition(spiralSearch, layPassive, passiveCondition);
                sm.addTransition(creepingLineSearch, layPassive, passiveCondition);
                sm.addTransition(layPassive, search, () => layPassive.IsFinished);
            }

            if (hasActive)
            {
                var layActive = new AircraftStates.MaritimePatrol.LaySonobouys(parent, aircraft, 3, activeRef);
                Ammunition activeAmmoObj = aircraft.getAmmunitionByName(activeRef);
                layActive.dropInterval = AiAswAssignmentMath.ComputeSonobuoyCooldownSec(
                    activeAmmoObj?._ap != null ? activeAmmoObj._ap._lifeTime : 0f,
                    0f);
                layActive.lastDropTime = -layActive.dropInterval;

                Func<bool> activeCondition = () =>
                {
                    if (sm.CurrentState == null || sm.CurrentState.Priority <= layActive.Priority)
                        return false;
                    if (!AiAswRuntimeState.IsSonobuoyCooldownElapsed(aircraft.UniqueID, isActive: true, GameTime.missionElapsedTime, layActive.dropInterval))
                        return false;
                    int pCount = hasPassive ? aircraft.getAmmunitionAmountByName(passiveRef) : 0;
                    int aCount = aircraft.getAmmunitionAmountByName(activeRef);
                    return AiAswAssignmentMath.SelectSonobuoy(
                        hasPassive, pCount, hasActive, aCount,
                        aircraft.Emcon != null && aircraft.Emcon.Value,
                        aircraft._weaponStatus == ObjectBase.WeaponStatus.Hold,
                        aircraft._playerCommandOverride) == SonobuoySelection.Active;
                };

                sm.addTransition(search, layActive, activeCondition);
                sm.addTransition(orbitSearch, layActive, activeCondition);
                sm.addTransition(spiralSearch, layActive, activeCondition);
                sm.addTransition(creepingLineSearch, layActive, activeCondition);
                sm.addTransition(layActive, search, () => layActive.IsFinished);
            }

            if (RefAcMpaTimeEntered != null)
                RefAcMpaTimeEntered(parent) = GameTime.missionElapsedTime;
            sm.setState(search);
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.LaySonobouys), nameof(AircraftStates.MaritimePatrol.LaySonobouys.onEnter))]
        [HarmonyPrefix]
        private static bool AircraftLaySonobouysOnEnterPrefix(AircraftStates.MaritimePatrol.LaySonobouys __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft.IsDestroyed || aircraft._weaponStatus == ObjectBase.WeaponStatus.Hold || aircraft._playerCommandOverride)
            {
                __instance.IsFinished = true;
                return false;
            }

            string buoyType = RefAcLayBuoyType != null ? RefAcLayBuoyType(__instance) : null;
            Ammunition ammo = RefAcLayAmmo != null ? RefAcLayAmmo(__instance) : null;
            if (ammo == null && !string.IsNullOrEmpty(buoyType))
            {
                ammo = aircraft.getAmmunitionByName(buoyType);
                if (RefAcLayAmmo != null)
                    RefAcLayAmmo(__instance) = ammo;
            }

            if (ammo?._ap == null || string.IsNullOrEmpty(buoyType))
            {
                __instance.IsFinished = true;
                return false;
            }

            bool isActiveBuoy = ammo._ap._isActiveSonobuoy;
            if (isActiveBuoy && aircraft.Emcon != null && aircraft.Emcon.Value)
            {
                __instance.IsFinished = true;
                return false;
            }

            int ammoCount = aircraft.getAmmunitionAmountByName(buoyType);
            int maxSalvo = AiAswAssignmentMath.ComputeSafeSalvoUpperBound(ammoCount, 3, 5);
            if (maxSalvo <= 0)
            {
                __instance.IsFinished = true;
                return false;
            }
            int salvoSize = ammoCount <= 3 ? ammoCount : UnityEngine.Random.Range(3, maxSalvo + 1);
            if (salvoSize > ammoCount)
                salvoSize = ammoCount;

            // Snapshot AP gains before entry so any mutation (legacy or third-party) cannot compound across drops.
            if (aircraft.Ap != null)
            {
                AiAswRuntimeState.SaveApGainSnapshot(aircraft.UniqueID, aircraft.Ap._headingGain, aircraft.Ap._bankGain);
            }

            AircraftStates.MaritimePatrol parent = RefAcLayParent != null ? RefAcLayParent(__instance) : null;
            if (parent != null)
            {
                parent.weaponName = ammo._ap._displayedName;
                parent.salvoSize = salvoSize;
            }

            float dropSpeed = AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(
                AiAswAssignmentMath.DefaultDropSpeedKnots,
                aircraft.Ap != null ? aircraft.Ap._stallSpeed : 0f,
                aircraft.Ap != null ? aircraft.Ap._maxSpeedSeaLevel : 0f,
                isHelicopter: false);
            ConstantSpeed order = new ConstantSpeed(dropSpeed, aircraft);
            aircraft.SetSpeedCommand(in order);

            float minFloor = (aircraft.Ap?._presetAltitudes != null && aircraft.Ap._presetAltitudes.Length > 0)
                ? aircraft.Ap._presetAltitudes[0]
                : MinMpaAltUnity;
            float maxCeiling = aircraft.Ap != null ? aircraft.Ap._ceiling : 0f;
            aircraft.DesiredAltitude.Value = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(
                ammo._ap._launchAltitudesInUnity.x,
                ammo._ap._launchAltitudesInUnity.y,
                minFloor,
                aircraft.DesiredAltitude.Value,
                maxCeiling);

            Vector3 dropAxis = GetSafeDropAxis(aircraft);
            float offset = -0.5f * SonobuoySpacingUnity * salvoSize;
            GeoPosition dropCenterGeo = aircraft.GetNumberOfWaypoints() > 0
                ? aircraft.GetCurrentActiveWaypointGeoPos()
                : aircraft.getGeoPosition();
            Vector3 dropCenter = Utils.longLatToLocalV3(dropCenterGeo, Globals._currentCenterTile);

            for (int i = 0; i < salvoSize; i++)
            {
                Vector3 targetPosition = offset * dropAxis + dropCenter;
                targetPosition.y = 0f;
                EngageTask engageTask = new EngageTask(buoyType, targetPosition, aircraft, 1);
                aircraft.AddEngageTask(engageTask);
                offset += SonobuoySpacingUnity;
            }

            AiAswRuntimeState.RecordSonobuoyDrop(
                aircraft.UniqueID,
                ammo._ap._ammunitionFileName ?? buoyType,
                isActiveBuoy,
                salvoSize,
                GameTime.missionElapsedTime);

            GeoPosition ip = Utils.worldPositionFromUnityToLongLat(
                (-SonobuoyRunInUnity - 0.5f * SonobuoySpacingUnity * salvoSize) * dropAxis + dropCenter,
                Globals._currentCenterTile);
            if (RefAcLayInitialPoint != null)
                RefAcLayInitialPoint(__instance) = ip;
            if (RefAcLayReachedIp != null)
                RefAcLayReachedIp(__instance) = false;

            if (aircraft.Motioncontroller != null)
            {
                aircraft.Motioncontroller.commandPositionOverride = true;
                __instance._previousDirectPointState = aircraft.Motioncontroller._directPoint;
                if (aircraft._alignmentTasks != null &&
                    aircraft._alignmentTasks.Count > 0 &&
                    aircraft._alignmentTasks[aircraft._alignmentTasks.Count - 1]._verticalAlignmentRequired)
                {
                    aircraft.Motioncontroller._directPoint = true;
                }
            }

            __instance.IsFinished = false;
            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.LaySonobouys), nameof(AircraftStates.MaritimePatrol.LaySonobouys.onExit))]
        [HarmonyPostfix]
        private static void AircraftLaySonobouysOnExitPostfix(AircraftStates.MaritimePatrol.LaySonobouys __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft?.Ap != null &&
                AiAswRuntimeState.TryConsumeApGainSnapshot(aircraft.UniqueID, out AiAswRuntimeState.ApGainSnapshot snap))
            {
                aircraft.Ap._headingGain = snap.HeadingGain;
                aircraft.Ap._bankGain = snap.BankGain;
            }
        }

        // Null-guards for Aircraft Search, OrbitSearch & CreepingLineSearch formation/empty-waypoint dereferences.
        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.Search), nameof(AircraftStates.MaritimePatrol.Search.onEnter))]
        [HarmonyPrefix]
        private static bool AircraftSearchOnEnterPrefix(AircraftStates.MaritimePatrol.Search __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;
            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            if ((aircraft.InFormation.Value && (aircraft.Formation == null || aircraft.FormationStation == null)) ||
                (!aircraft.InFormation.Value && aircraft.GetNumberOfWaypoints() == 0))
            {
                GeoPosition fallback = aircraft.GetNumberOfWaypoints() > 0
                    ? aircraft.GetCurrentActiveWaypointGeoPos()
                    : (aircraft.LoiterPosition.HasValue ? aircraft.LoiterPosition.Value : aircraft.getGeoPosition());
                aircraft.RemoveWaypoints();
                aircraft.setWaypointTask(fallback, "tmp", WaypointData.WaypointHeightState.Current);
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.OrbitSearch), nameof(AircraftStates.MaritimePatrol.OrbitSearch.onEnter))]
        [HarmonyPrefix]
        private static bool AircraftOrbitSearchOnEnterPrefix(AircraftStates.MaritimePatrol.OrbitSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;
            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft.Motioncontroller == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            if (aircraft.Formation != null && (aircraft.Formation.LeaderStation?.UnitObject == null || aircraft.FormationStation == null))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.OrbitSearch), nameof(AircraftStates.MaritimePatrol.OrbitSearch.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool AircraftOrbitSearchOnFixedUpdatePrefix(AircraftStates.MaritimePatrol.OrbitSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;
            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft.Motioncontroller == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            if (aircraft.Formation != null && (aircraft.Formation.LeaderStation?.UnitObject == null || aircraft.FormationStation == null))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.CreepingLineSearch), nameof(AircraftStates.MaritimePatrol.CreepingLineSearch.onEnter))]
        [HarmonyPrefix]
        private static bool AircraftCreepingLineOnEnterPrefix(AircraftStates.MaritimePatrol.CreepingLineSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;
            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft.Formation == null || aircraft.FormationStation == null || aircraft.Formation.LeaderStation?.UnitObject == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(AircraftStates.MaritimePatrol.CreepingLineSearch), nameof(AircraftStates.MaritimePatrol.CreepingLineSearch.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool AircraftCreepingLineOnFixedUpdatePrefix(AircraftStates.MaritimePatrol.CreepingLineSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;
            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft.Formation == null || aircraft.FormationStation == null || aircraft.Formation.LeaderStation?.UnitObject == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        // -----------------------------------------------------------------
        // 3. HelicopterStates.MaritimePatrol (standalone + sonobuoy-only)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Helicopter), "initStates")]
        [HarmonyPostfix]
        private static void HelicopterInitStatesPostfix(Helicopter __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.StateMachine == null || RefTransitions == null)
                return;

            Dictionary<IState, List<StateMachine.Transition>> transitions = RefTransitions(__instance.StateMachine);
            if (transitions == null)
                return;

            HelicopterStates.Default stateDefault = RefHeloStateDefault != null ? RefHeloStateDefault(__instance) : null;
            HelicopterStates.MaritimePatrol maritimePatrol = null;

            foreach (KeyValuePair<IState, List<StateMachine.Transition>> kv in transitions)
            {
                if (kv.Key is HelicopterStates.MaritimePatrol mp) maritimePatrol = mp;
                List<StateMachine.Transition> list = kv.Value;
                if (list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i]?.To is HelicopterStates.MaritimePatrol mp2)
                        maritimePatrol = mp2;
                }
            }

            if (stateDefault == null || maritimePatrol == null)
                return;

            Helicopter helo = __instance;
            helo.StateMachine.addTransition(
                stateDefault,
                maritimePatrol,
                () => !helo.IsPlayerObject &&
                      helo.HasControl &&
                      !helo._playerCommandOverride &&
                      !helo.IsDestroyed &&
                      helo._isInFlight &&
                      (helo.HasTowedSonar() || HasAnySonobuoy(helo)) &&
                      (AiAswRuntimeState.IsUnitAssignedToAsw(helo.UniqueID) ||
                       (helo._ai != null && helo._ai._contactsToInvestigate != null && helo._ai._contactsToInvestigate.Count > 0)));
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol), nameof(HelicopterStates.MaritimePatrol.onEnter))]
        [HarmonyPrefix]
        private static bool HelicopterMaritimePatrolOnEnterPrefix(HelicopterStates.MaritimePatrol __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;

            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || helo.IsDestroyed || !helo._isInFlight)
            {
                __instance.IsFinished = true;
                return false;
            }

            __instance.IsFinished = false;
            __instance._hasTowedSonar = helo.HasTowedSonar();
            __instance.mpaStateMachine = new StateMachine();
            BuildHelicopterMpaStates(__instance, helo);
            helo.setTelegraph(GetPatrolTelegraph(helo, isHelicopter: true));
            EnableSurfaceSearchRadarsIfAllowed(helo);
            helo._lastBaseState = __instance;
            AiAswRuntimeState.SetPatrolSubState(helo.UniqueID, __instance.mpaStateMachine.CurrentStateName);
            return false;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol), nameof(HelicopterStates.MaritimePatrol.onUpdate))]
        [HarmonyPrefix]
        private static bool HelicopterMaritimePatrolOnUpdatePrefix(HelicopterStates.MaritimePatrol __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;

            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || helo.IsDestroyed || !helo._isInFlight || helo._playerCommandOverride)
            {
                __instance.IsFinished = true;
                return false;
            }

            // Relax vanilla Formation == null immediate abort so standalone ASW helos can patrol and drop buoys.
            __instance.mpaStateMachine?.OnUpdate();
            UpdateHelicopterOrderText(__instance, helo);
            AiAswRuntimeState.SetPatrolSubState(helo.UniqueID, __instance.mpaStateMachine?.CurrentStateName);
            return false;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol), nameof(HelicopterStates.MaritimePatrol.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool HelicopterMaritimePatrolOnFixedUpdatePrefix(HelicopterStates.MaritimePatrol __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;

            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || helo.IsDestroyed || !helo._isInFlight || helo._playerCommandOverride)
            {
                __instance.IsFinished = true;
                return false;
            }

            __instance.mpaStateMachine?.OnFixedUpdate();
            return false;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol), nameof(HelicopterStates.MaritimePatrol.onExit))]
        [HarmonyPostfix]
        private static void HelicopterMaritimePatrolOnExitPostfix(HelicopterStates.MaritimePatrol __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo != null)
                AiAswRuntimeState.SetPatrolSubState(helo.UniqueID, null);
        }

        private static void BuildHelicopterMpaStates(HelicopterStates.MaritimePatrol parent, Helicopter helo)
        {
            var sm = parent.mpaStateMachine;
            var moveToStation = new HelicopterStates.MaritimePatrol.MoveToStation(parent, helo, 5);
            var searchLow = new HelicopterStates.MaritimePatrol.SearchLow(parent, helo, 5);
            var searchHigh = new HelicopterStates.MaritimePatrol.SearchHigh(parent, helo, 5);
            var spiralSearch = new HelicopterStates.MaritimePatrol.SpiralSearch(parent, helo, 5);

            // Formation ASW helicopter with dipping/towed sonar runs SearchLow <-> SearchHigh.
            sm.addTransition(
                moveToStation,
                searchLow,
                () => moveToStation.IsFinished &&
                      parent._hasTowedSonar &&
                      HasValidFormationAswStation(helo));
            sm.addTransition(
                searchLow,
                searchHigh,
                () => searchLow.IsFinished && HasValidFormationAswStation(helo));
            sm.addTransition(
                searchLow,
                spiralSearch,
                () => searchLow.IsFinished && !HasValidFormationAswStation(helo));
            sm.addTransition(
                searchHigh,
                searchLow,
                () => searchHigh.IsFinished && HasValidFormationAswStation(helo));
            sm.addTransition(
                searchHigh,
                spiralSearch,
                () => searchHigh.IsFinished && !HasValidFormationAswStation(helo));

            // Standalone or sonobuoy-only helicopter runs SpiralSearch so it actively searches and seeds buoys.
            sm.addTransition(
                moveToStation,
                spiralSearch,
                () => moveToStation.IsFinished &&
                      (!parent._hasTowedSonar || !HasValidFormationAswStation(helo)));

            FindSonobuoyReferences(helo, out string passiveRef, out string activeRef);
            bool hasPassive = !string.IsNullOrEmpty(passiveRef);
            bool hasActive = !string.IsNullOrEmpty(activeRef);

            if (hasPassive)
            {
                var layPassive = new HelicopterStates.MaritimePatrol.LaySonobouys(parent, helo, 3, passiveRef);
                Ammunition pAmmo = helo.getAmmunitionByName(passiveRef);
                float cooldown = AiAswAssignmentMath.ComputeSonobuoyCooldownSec(
                    pAmmo?._ap != null ? pAmmo._ap._lifeTime : 0f,
                    parent.dropInterval);
                parent.dropInterval = cooldown;

                Func<bool> pCond = () =>
                {
                    if (sm.CurrentState == null || sm.CurrentState.Priority <= layPassive.Priority)
                        return false;
                    if (!AiAswRuntimeState.IsSonobuoyCooldownElapsed(helo.UniqueID, isActive: false, GameTime.missionElapsedTime, cooldown))
                        return false;
                    int pCount = helo.getAmmunitionAmountByName(passiveRef);
                    int aCount = hasActive ? helo.getAmmunitionAmountByName(activeRef) : 0;
                    return AiAswAssignmentMath.SelectSonobuoy(
                        hasPassive, pCount, hasActive, aCount,
                        helo.Emcon != null && helo.Emcon.Value,
                        helo._weaponStatus == ObjectBase.WeaponStatus.Hold,
                        helo._playerCommandOverride) == SonobuoySelection.Passive;
                };

                sm.addTransition(moveToStation, layPassive, () => moveToStation.IsFinished && pCond());
                sm.addTransition(searchLow, layPassive, pCond);
                sm.addTransition(searchHigh, layPassive, pCond);
                sm.addTransition(spiralSearch, layPassive, pCond);
                sm.addTransition(layPassive, spiralSearch, () => layPassive.IsFinished && (!parent._hasTowedSonar || !HasValidFormationAswStation(helo)));
                sm.addTransition(layPassive, searchLow, () => layPassive.IsFinished && parent._hasTowedSonar && HasValidFormationAswStation(helo));
            }

            if (hasActive)
            {
                var layActive = new HelicopterStates.MaritimePatrol.LaySonobouys(parent, helo, 3, activeRef);
                Ammunition aAmmo = helo.getAmmunitionByName(activeRef);
                float cooldown = AiAswAssignmentMath.ComputeSonobuoyCooldownSec(
                    aAmmo?._ap != null ? aAmmo._ap._lifeTime : 0f,
                    parent.dropInterval);

                Func<bool> aCond = () =>
                {
                    if (sm.CurrentState == null || sm.CurrentState.Priority <= layActive.Priority)
                        return false;
                    if (!AiAswRuntimeState.IsSonobuoyCooldownElapsed(helo.UniqueID, isActive: true, GameTime.missionElapsedTime, cooldown))
                        return false;
                    int pCount = hasPassive ? helo.getAmmunitionAmountByName(passiveRef) : 0;
                    int aCount = helo.getAmmunitionAmountByName(activeRef);
                    return AiAswAssignmentMath.SelectSonobuoy(
                        hasPassive, pCount, hasActive, aCount,
                        helo.Emcon != null && helo.Emcon.Value,
                        helo._weaponStatus == ObjectBase.WeaponStatus.Hold,
                        helo._playerCommandOverride) == SonobuoySelection.Active;
                };

                sm.addTransition(moveToStation, layActive, () => moveToStation.IsFinished && aCond());
                sm.addTransition(searchLow, layActive, aCond);
                sm.addTransition(searchHigh, layActive, aCond);
                sm.addTransition(spiralSearch, layActive, aCond);
                sm.addTransition(layActive, spiralSearch, () => layActive.IsFinished && (!parent._hasTowedSonar || !HasValidFormationAswStation(helo)));
                sm.addTransition(layActive, searchLow, () => layActive.IsFinished && parent._hasTowedSonar && HasValidFormationAswStation(helo));
            }

            if (RefHeloMpaTimeEntered != null)
                RefHeloMpaTimeEntered(parent) = GameTime.missionElapsedTime;
            sm.setState(moveToStation);
        }

        private static void UpdateHelicopterOrderText(HelicopterStates.MaritimePatrol parent, Helicopter helo)
        {
            if (helo == null || parent == null)
                return;
            try
            {
                string template = Singleton<LanguageResourceHandler>.Instance.getText("Status", "MaritimePatrol");
                string action = Singleton<LanguageResourceHandler>.Instance.getText("Status", "Action_" + parent.mpaStateMachine?.CurrentStateName);
                if (!string.IsNullOrEmpty(template))
                {
                    helo.CurrentOrderText.Value = template
                        .Replace("${actionType}", action ?? string.Empty)
                        .Replace("${TrackId}", parent.targetId ?? string.Empty)
                        .Replace("${WeaponName}", parent.weaponName ?? string.Empty)
                        .Replace("${salvoSize}", parent.salvoSize.ToString());
                }
            }
            catch
            {
                // Ignore missing localization key edge cases during scene teardown.
            }
        }

        // Null-guards for Helicopter MaritimePatrol sub-states.
        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.MoveToStation), nameof(HelicopterStates.MaritimePatrol.MoveToStation.onEnter))]
        [HarmonyPrefix]
        private static bool HeloMoveToStationOnEnterPrefix(HelicopterStates.MaritimePatrol.MoveToStation __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            if ((helo.InFormation.Value && (helo.Formation == null || helo.FormationStation == null)) ||
                (!helo.InFormation.Value && helo.GetNumberOfWaypoints() == 0))
            {
                GeoPosition fallback = helo.GetNumberOfWaypoints() > 0
                    ? helo.GetCurrentActiveWaypointGeoPos()
                    : helo.getGeoPosition();
                helo.DesiredAltitude.Value = 4.53571f;
                helo.RemoveWaypoints();
                helo.setWaypointTask(fallback, "tmp", WaypointData.WaypointHeightState.Current);
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.Search), nameof(HelicopterStates.MaritimePatrol.Search.onEnter))]
        [HarmonyPrefix]
        private static bool HeloSearchOnEnterPrefix(HelicopterStates.MaritimePatrol.Search __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null)
            {
                __instance.IsFinished = true;
                return false;
            }
            if ((helo.InFormation.Value && (helo.Formation == null || helo.FormationStation == null)) ||
                (!helo.InFormation.Value && helo.GetNumberOfWaypoints() == 0))
            {
                GeoPosition fallback = helo.GetNumberOfWaypoints() > 0
                    ? helo.GetCurrentActiveWaypointGeoPos()
                    : helo.getGeoPosition();
                helo.RemoveWaypoints();
                helo.setWaypointTask(fallback, "tmp", WaypointData.WaypointHeightState.Current);
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.SearchLow), nameof(HelicopterStates.MaritimePatrol.SearchLow.onEnter))]
        [HarmonyPrefix]
        private static bool HeloSearchLowOnEnterPrefix(HelicopterStates.MaritimePatrol.SearchLow __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || !HasValidFormationLeader(helo))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.SearchHigh), nameof(HelicopterStates.MaritimePatrol.SearchHigh.onEnter))]
        [HarmonyPrefix]
        private static bool HeloSearchHighOnEnterPrefix(HelicopterStates.MaritimePatrol.SearchHigh __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || !HasValidFormationLeader(helo))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.OrbitSearch), nameof(HelicopterStates.MaritimePatrol.OrbitSearch.onEnter))]
        [HarmonyPrefix]
        private static bool HeloOrbitSearchOnEnterPrefix(HelicopterStates.MaritimePatrol.OrbitSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || helo.Motioncontroller == null || (helo.Formation != null && !HasValidFormationLeader(helo)))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.OrbitSearch), nameof(HelicopterStates.MaritimePatrol.OrbitSearch.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool HeloOrbitSearchOnFixedUpdatePrefix(HelicopterStates.MaritimePatrol.OrbitSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || helo.Motioncontroller == null || (helo.Formation != null && !HasValidFormationLeader(helo)))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.CreepingLineSearch), nameof(HelicopterStates.MaritimePatrol.CreepingLineSearch.onEnter))]
        [HarmonyPrefix]
        private static bool HeloCreepingLineOnEnterPrefix(HelicopterStates.MaritimePatrol.CreepingLineSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || !HasValidFormationLeader(helo))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.CreepingLineSearch), nameof(HelicopterStates.MaritimePatrol.CreepingLineSearch.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool HeloCreepingLineOnFixedUpdatePrefix(HelicopterStates.MaritimePatrol.CreepingLineSearch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;
            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || !HasValidFormationLeader(helo))
            {
                __instance.IsFinished = true;
                return false;
            }
            return true;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.LaySonobouys), "SelectWeaponForEngagement")]
        [HarmonyPrefix]
        private static bool HeloLaySelectWeaponPrefix(ObjectBase aircraft, string weaponReference, ref Ammunition __result)
        {
            if (!AiPlugin.IsActive)
                return true;
            __result = null;
            if (aircraft == null || string.IsNullOrEmpty(weaponReference) || aircraft.AmmunitionNameToAmmunitionDictionary == null)
                return false;
            aircraft.AmmunitionNameToAmmunitionDictionary.TryGetValue(weaponReference, out __result);
            return false;
        }

        [HarmonyPatch(typeof(HelicopterStates.MaritimePatrol.LaySonobouys), nameof(HelicopterStates.MaritimePatrol.LaySonobouys.onEnter))]
        [HarmonyPrefix]
        private static bool HeloLaySonobouysOnEnterPrefix(HelicopterStates.MaritimePatrol.LaySonobouys __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHeloStateHelicopter == null)
                return true;

            Helicopter helo = RefHeloStateHelicopter(__instance);
            if (helo == null || helo.IsDestroyed || !helo._isInFlight ||
                helo._weaponStatus == ObjectBase.WeaponStatus.Hold || helo._playerCommandOverride)
            {
                __instance.IsFinished = true;
                return false;
            }

            string buoyType = RefHeloLayBuoyType != null ? RefHeloLayBuoyType(__instance) : null;
            Ammunition ammo = RefHeloLayAmmo != null ? RefHeloLayAmmo(__instance) : null;
            if (ammo == null && !string.IsNullOrEmpty(buoyType))
            {
                ammo = helo.getAmmunitionByName(buoyType);
                if (RefHeloLayAmmo != null)
                    RefHeloLayAmmo(__instance) = ammo;
            }

            if (ammo?._ap == null || string.IsNullOrEmpty(buoyType))
            {
                __instance.IsFinished = true;
                return false;
            }

            bool isActiveBuoy = ammo._ap._isActiveSonobuoy;
            if (isActiveBuoy && helo.Emcon != null && helo.Emcon.Value)
            {
                __instance.IsFinished = true;
                return false;
            }

            int ammoCount = helo.getAmmunitionAmountByName(buoyType);
            int maxSalvo = AiAswAssignmentMath.ComputeSafeSalvoUpperBound(ammoCount, 3, 5);
            if (maxSalvo <= 0)
            {
                __instance.IsFinished = true;
                return false;
            }
            int salvoSize = ammoCount <= 3 ? ammoCount : Globals._rnd.Next(3, maxSalvo + 1);
            if (salvoSize > ammoCount)
                salvoSize = ammoCount;

            HelicopterStates.MaritimePatrol parent = RefHeloLayParent != null ? RefHeloLayParent(__instance) : null;
            if (parent != null)
            {
                parent.weaponName = ammo._ap._displayedName;
                parent.salvoSize = salvoSize;
                parent.lastDropTime = GameTime.missionElapsedTime;
            }

            float maxSpeedKt = helo._hp != null ? helo._hp._maxSpeedSeaLevel : helo._maxSpeedSeaLevel;
            float dropSpeed = AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(
                AiAswAssignmentMath.DefaultDropSpeedKnots,
                0f,
                maxSpeedKt,
                isHelicopter: true);
            ConstantSpeed order = new ConstantSpeed(dropSpeed, helo);
            helo.SetSpeedCommand(in order);

            float minFloor = (helo._hp?._presetAltitudes != null && helo._hp._presetAltitudes.Length > 0)
                ? helo._hp._presetAltitudes[0]
                : 0.1814284f;
            float maxCeiling = helo._hp != null ? helo._hp._ceiling : helo._ceiling;
            helo.DesiredAltitude.Value = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(
                ammo._ap._launchAltitudesInUnity.x,
                ammo._ap._launchAltitudesInUnity.y,
                minFloor,
                helo.DesiredAltitude.Value,
                maxCeiling);

            Vector3 dropAxis = GetSafeDropAxis(helo);
            float offset = -0.5f * SonobuoySpacingUnity * salvoSize;
            GeoPosition dropCenterGeo = helo.GetNumberOfWaypoints() > 0
                ? helo.GetCurrentActiveWaypointGeoPos()
                : helo.getGeoPosition();
            Vector3 dropCenter = Utils.longLatToLocalV3(dropCenterGeo, Globals._currentCenterTile);

            for (int i = 0; i < salvoSize; i++)
            {
                Vector3 targetPosition = offset * dropAxis + dropCenter;
                targetPosition.y = 0f;
                EngageTask engageTask = new EngageTask(buoyType, targetPosition, helo, 1);
                helo.AddEngageTask(engageTask);
                offset += SonobuoySpacingUnity;
            }

            AiAswRuntimeState.RecordSonobuoyDrop(
                helo.UniqueID,
                ammo._ap._ammunitionFileName ?? buoyType,
                isActiveBuoy,
                salvoSize,
                GameTime.missionElapsedTime);

            GeoPosition ip = Utils.worldPositionFromUnityToLongLat(
                (-SonobuoyRunInUnity - 0.5f * SonobuoySpacingUnity * salvoSize) * dropAxis + dropCenter,
                Globals._currentCenterTile);
            if (RefHeloLayInitialPoint != null)
                RefHeloLayInitialPoint(__instance) = ip;
            if (RefHeloLayReachedIp != null)
                RefHeloLayReachedIp(__instance) = false;

            if (helo.Motioncontroller != null)
            {
                helo.Motioncontroller.commandPositionOverride = true;
                __instance._previousDirectPointState = helo.Motioncontroller._directPoint;
                if (helo._alignmentTasks != null &&
                    helo._alignmentTasks.Count > 0 &&
                    helo._alignmentTasks[0]._verticalAlignmentRequired)
                {
                    helo.Motioncontroller._directPoint = true;
                }
            }

            __instance.IsFinished = false;
            return false;
        }

        // -----------------------------------------------------------------
        // 4. IdentifySubSurfaceContact & IdentifySurfaceContact crash +
        //    plotted-position fixes (zero _target.transform.position reads)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AircraftStates.IdentifySubSurfaceContact), nameof(AircraftStates.IdentifySubSurfaceContact.onEnter))]
        [HarmonyPrefix]
        private static bool IdentifySubSurfaceOnEnterPrefix(AircraftStates.IdentifySubSurfaceContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft._ai == null || aircraft._taskforce?.PlottingTable == null)
            {
                __instance.IsFinished = true;
                return false;
            }

            ObjectBase target = aircraft._ai._objectToClassify ?? aircraft._ai._objectToIdentify;
            if (RefIdSubTarget != null)
                RefIdSubTarget(__instance) = target;

            if (target == null || target.IsDestroyed)
            {
                __instance.IsFinished = true;
                return false;
            }

            Vehicle vehicle = aircraft._taskforce.PlottingTable.VehicleForObject(target);
            if (RefIdSubVehicle != null)
                RefIdSubVehicle(__instance) = vehicle;

            if (vehicle == null || !vehicle.KnownUnityPosition.HasValue)
            {
                __instance.IsFinished = true;
                return false;
            }

            aircraft.CurrentOrder?.Value?.SetOrderValue(Order.Type.Identify, target, aircraft._defaultOrderGeoPosition);

            IState parent = RefIdSubParent != null ? RefIdSubParent(__instance) : null;
            if (parent == null)
            {
                aircraft.CurrentOrderText.Value = Singleton<LanguageResourceHandler>.Instance
                    .getText("Status", "Status_IdentifySubSurfaceContact")
                    .Replace("${TrackId}", vehicle.Id.ToString());
                aircraft._lastBaseState = __instance;
            }
            else if (parent is AircraftStates.MaritimePatrol mpa)
            {
                mpa.targetId = vehicle.Id.ToString();
            }

            if (aircraft.Motioncontroller != null)
                aircraft.Motioncontroller.commandPositionOverride = true;
            if (aircraft.Ap?._presetAltitudes != null && aircraft.Ap._presetAltitudes.Length > 0)
                aircraft.DesiredAltitude.Value = aircraft.Ap._presetAltitudes[0];

            if (!aircraft._ai._contactsToInvestigate.Contains(target))
                aircraft._ai._contactsToInvestigate.Add(target);
            AiAswRuntimeState.TryAssignInvestigator(aircraft._taskforce, target.UniqueID, aircraft.UniqueID);
            __instance.IsFinished = false;
            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.IdentifySubSurfaceContact), nameof(AircraftStates.IdentifySubSurfaceContact.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool IdentifySubSurfaceOnFixedUpdatePrefix(AircraftStates.IdentifySubSurfaceContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            Vehicle vehicle = RefIdSubVehicle != null ? RefIdSubVehicle(__instance) : null;
            ObjectBase target = RefIdSubTarget != null ? RefIdSubTarget(__instance) : null;

            if (aircraft == null || vehicle == null || target == null || target.IsDestroyed ||
                aircraft.CurrentOrder?.Value == null ||
                aircraft.CurrentOrder.Value.OrderType != Order.Type.Identify ||
                vehicle.CurrentRelationship() != RelationsState.Unknown ||
                !vehicle.KnownUnityPosition.HasValue)
            {
                __instance.IsFinished = true;
                return false;
            }

            // Strictly plotted position — never peek _target.transform.position.
            if (aircraft.Motioncontroller != null && vehicle.KnownUnityPosition.HasValue)
                aircraft.Motioncontroller.CommandPosition = vehicle.KnownUnityPosition.Value;

            if (aircraft.HasControl)
                aircraft.setRudderBasedOnCourse();
            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.IdentifySubSurfaceContact), nameof(AircraftStates.IdentifySubSurfaceContact.onExit))]
        [HarmonyPrefix]
        private static bool IdentifySubSurfaceOnExitPrefix(AircraftStates.IdentifySubSurfaceContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            ObjectBase target = RefIdSubTarget != null ? RefIdSubTarget(__instance) : null;

            if (aircraft != null)
            {
                if (aircraft.CurrentOrder?.Value != null && aircraft.CurrentOrder.Value.OrderType == Order.Type.Identify)
                    aircraft.setOrder(Order.Type.None, null, displayOrderText: false);
                if (aircraft._ai != null)
                {
                    if (aircraft._ai._objectToIdentify == target)
                        aircraft._ai._objectToIdentify = null;
                    if (aircraft._ai._objectToClassify == target)
                        aircraft._ai._objectToClassify = null;
                    if (target != null)
                        aircraft._ai._contactsToInvestigate.Remove(target);
                }
                if (aircraft.Motioncontroller != null)
                    aircraft.Motioncontroller.commandPositionOverride = false;
                AiAswRuntimeState.ClearUnitAswAssignment(aircraft.UniqueID);
            }

            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.IdentifySurfaceContact), nameof(AircraftStates.IdentifySurfaceContact.onEnter))]
        [HarmonyPrefix]
        private static bool IdentifySurfaceOnEnterPrefix(AircraftStates.IdentifySurfaceContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            if (aircraft == null || aircraft._ai == null || aircraft._taskforce?.PlottingTable == null)
            {
                __instance.IsFinished = true;
                return false;
            }

            ObjectBase target = aircraft._ai._objectToClassify ?? aircraft._ai._objectToIdentify;
            if (RefIdSurfTarget != null)
                RefIdSurfTarget(__instance) = target;

            if (target == null || target.IsDestroyed)
            {
                __instance.IsFinished = true;
                return false;
            }

            Vehicle vehicle = aircraft._taskforce.PlottingTable.VehicleForObject(target);
            if (RefIdSurfVehicle != null)
                RefIdSurfVehicle(__instance) = vehicle;

            if (vehicle == null || !vehicle.KnownUnityPosition.HasValue)
            {
                __instance.IsFinished = true;
                return false;
            }

            aircraft.CurrentOrder?.Value?.SetOrderValue(Order.Type.Identify, target, aircraft._defaultOrderGeoPosition);

            IState parent = RefIdSurfParent != null ? RefIdSurfParent(__instance) : null;
            if (parent == null)
            {
                aircraft.CurrentOrderText.Value = Singleton<LanguageResourceHandler>.Instance
                    .getText("Status", "Status_IdentifySurfaceContact")
                    .Replace("${TrackId}", vehicle.Id.ToString());
                aircraft._lastBaseState = __instance;
            }
            else if (parent is AircraftStates.MaritimePatrol mpa)
            {
                mpa.targetId = vehicle.Id.ToString();
            }

            if (aircraft.Motioncontroller != null)
                aircraft.Motioncontroller.commandPositionOverride = true;
            if (aircraft.Ap?._presetAltitudes != null && aircraft.Ap._presetAltitudes.Length > 1)
                aircraft.DesiredAltitude.Value = aircraft.Ap._presetAltitudes[1];
            else if (aircraft.Ap?._presetAltitudes != null && aircraft.Ap._presetAltitudes.Length > 0)
                aircraft.DesiredAltitude.Value = aircraft.Ap._presetAltitudes[0];

            if (!aircraft._ai._contactsToInvestigate.Contains(target))
                aircraft._ai._contactsToInvestigate.Add(target);
            if (target._ai != null && !target._ai._enemiesInvestigatingThisUnit.Contains(aircraft))
                target._ai._enemiesInvestigatingThisUnit.Add(aircraft);

            __instance.IsFinished = false;
            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.IdentifySurfaceContact), nameof(AircraftStates.IdentifySurfaceContact.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool IdentifySurfaceOnFixedUpdatePrefix(AircraftStates.IdentifySurfaceContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            Vehicle vehicle = RefIdSurfVehicle != null ? RefIdSurfVehicle(__instance) : null;
            ObjectBase target = RefIdSurfTarget != null ? RefIdSurfTarget(__instance) : null;

            if (aircraft == null || vehicle == null || target == null || target.IsDestroyed ||
                aircraft.CurrentOrder?.Value == null ||
                aircraft.CurrentOrder.Value.OrderType != Order.Type.Identify ||
                vehicle.CurrentRelationship() != RelationsState.Unknown ||
                !vehicle.KnownUnityPosition.HasValue)
            {
                __instance.IsFinished = true;
                return false;
            }

            // Strictly plotted position — never peek _target.transform.position.
            if (aircraft.Motioncontroller != null && vehicle.KnownUnityPosition.HasValue)
                aircraft.Motioncontroller.CommandPosition = vehicle.KnownUnityPosition.Value;

            if (aircraft.HasControl)
                aircraft.setRudderBasedOnCourse();
            return false;
        }

        [HarmonyPatch(typeof(AircraftStates.IdentifySurfaceContact), nameof(AircraftStates.IdentifySurfaceContact.onExit))]
        [HarmonyPrefix]
        private static bool IdentifySurfaceOnExitPrefix(AircraftStates.IdentifySurfaceContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAcStateAircraft == null)
                return true;

            Aircraft aircraft = RefAcStateAircraft(__instance);
            ObjectBase target = RefIdSurfTarget != null ? RefIdSurfTarget(__instance) : null;

            if (aircraft != null)
            {
                if (aircraft.CurrentOrder?.Value != null && aircraft.CurrentOrder.Value.OrderType == Order.Type.Identify)
                    aircraft.setOrder(Order.Type.None, null, displayOrderText: false);
                if (aircraft._ai != null)
                {
                    if (aircraft._ai._objectToIdentify == target)
                        aircraft._ai._objectToIdentify = null;
                    if (aircraft._ai._objectToClassify == target)
                        aircraft._ai._objectToClassify = null;
                    if (target != null)
                        aircraft._ai._contactsToInvestigate.Remove(target);
                }
                if (aircraft.Motioncontroller != null)
                    aircraft.Motioncontroller.commandPositionOverride = false;
            }

            if (target?._ai != null && aircraft != null)
                target._ai._enemiesInvestigatingThisUnit.Remove(aircraft);

            return false;
        }

        // -----------------------------------------------------------------
        // Zero-GC helpers
        // -----------------------------------------------------------------
        private static int GetPatrolTelegraph(ObjectBase unit, bool isHelicopter)
        {
            int fallback = 2;
            if (unit?.TacticalDoctrine == null)
                return fallback;

            int resolved = isHelicopter
                ? unit.TacticalDoctrine.HelicopterLoiterTelegraph.ResolvedValue
                : unit.TacticalDoctrine.AircraftLoiterTelegraph.ResolvedValue;

            if (resolved < 0 || resolved > 3)
                return fallback;
            return resolved;
        }

        private static void EnableSurfaceSearchRadarsIfAllowed(ObjectBase unit)
        {
            if (unit?._obp?._surfaceSearchRadars == null || unit._obp._surfaceSearchRadars.Count == 0)
                return;

            bool emcon = unit.Emcon != null && unit.Emcon.Value;
            bool exclude = unit._ai != null && unit._ai._excludeFromAIRadarRoutine;
            if (!AiAswAssignmentMath.ShouldEnableSurfaceSearchRadar(emcon, exclude, unit._playerCommandOverride))
                return;

            for (int i = 0; i < unit._obp._surfaceSearchRadars.Count; i++)
            {
                SensorSystemRadar radar = unit._obp._surfaceSearchRadars[i];
                if (radar != null && !radar.Inoperable.Value)
                    radar.Enable();
            }
        }

        private static bool HasValidFormationLeader(ObjectBase unit)
        {
            return unit?.Formation != null &&
                   unit.FormationStation != null &&
                   unit.Formation.LeaderStation?.UnitObject != null &&
                   unit.Formation.LeaderStation.UnitObject.Position.HasValue;
        }

        private static bool HasValidFormationAswStation(Helicopter helo)
        {
            if (!helo.InFormation.Value || !HasValidFormationLeader(helo))
                return false;
            Station st = helo.FormationStation;
            return st.Role == StationRole.HeloASW && !st.UnitActsIndependently.Value;
        }

        private static Vector3 GetSafeDropAxis(ObjectBase unit)
        {
            if (unit.InFormation.Value && unit.Formation?.LeaderStation?.UnitObject != null)
            {
                Vector3 delta = unit.transform.position - unit.Formation.LeaderStation.UnitObject.transform.position;
                Vector3 axis = Vector3.Cross(delta, Vector3.up);
                if (axis.sqrMagnitude > 1e-4f)
                    return axis.normalized;
            }
            Vector3 fwdAxis = Vector3.Cross(unit.transform.forward, Vector3.up);
            return fwdAxis.sqrMagnitude > 1e-4f ? fwdAxis.normalized : Vector3.right;
        }

        private static bool HasUnknownPlottedContact(Taskforce tf, ObjectBase.ObjectType objectType)
        {
            PlottingTable table = tf?.PlottingTable;
            if (table?.Vehicles == null)
                return false;

            var vehicles = table.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                Vehicle veh = vehicles[i];
                if (veh?.BaseObject == null || veh.BaseObject.IsDestroyed)
                    continue;
                if (veh.BaseObject._type == objectType && veh.CurrentRelationship() == RelationsState.Unknown)
                    return true;
            }
            return false;
        }

        internal static void FindSonobuoyReferences(ObjectBase unit, out string passiveRef, out string activeRef)
        {
            passiveRef = null;
            activeRef = null;
            if (unit?.AmmunitionNameToAmmunitionDictionary == null)
                return;

            foreach (KeyValuePair<string, Ammunition> kv in unit.AmmunitionNameToAmmunitionDictionary)
            {
                AmmunitionParameters ap = kv.Value?._ap;
                if (ap == null || ap._subType != Ammunition.Type.Sonobuoy)
                    continue;
                if (!ap._isActiveSonobuoy)
                {
                    if (passiveRef == null || unit.getAmmunitionAmountByName(kv.Key) > 0)
                        passiveRef = kv.Key;
                }
                else
                {
                    if (activeRef == null || unit.getAmmunitionAmountByName(kv.Key) > 0)
                        activeRef = kv.Key;
                }
            }
        }

        internal static bool HasAnySonobuoy(ObjectBase unit)
        {
            FindSonobuoyReferences(unit, out string passiveRef, out string activeRef);
            if (!string.IsNullOrEmpty(passiveRef) && unit.getAmmunitionAmountByName(passiveRef) > 0)
                return true;
            if (!string.IsNullOrEmpty(activeRef) && unit.getAmmunitionAmountByName(activeRef) > 0)
                return true;
            return false;
        }
    }
}
