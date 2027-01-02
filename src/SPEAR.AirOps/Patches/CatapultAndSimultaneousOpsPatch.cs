#nullable disable
using System;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Zero-GC geometric catapult-pair interlocks, angled-deck simultaneous launch+recovery
    /// (Cat 1 only on 4-cat CVNs), loadout-driven STOVL deck-run spot gating, and small-deck
    /// fixed-wing/helicopter operation separation.
    /// Zero hardcoded ship names; zero serialized FlightDeck INI field mutations.
    /// </summary>
    [HarmonyPatch]
    internal static class CatapultAndSimultaneousOpsPatch
    {
        internal static bool IsFixedWingRecoveryActive(FlightDeck deck)
        {
            if (deck == null)
                return false;

            if (deck._recoveryPoints != null)
            {
                for (int i = 0; i < deck._recoveryPoints.Count; i++)
                {
                    RecoveryPoint rp = deck._recoveryPoints[i];
                    if (rp != null && rp._isArrested && rp._allowedTypes != null &&
                        (rp._allowedTypes.Contains(VehicleType.Plane) || rp._allowedTypes.Contains(VehicleType.STOL)))
                    {
                        if (rp._incomingObjects != null && rp._incomingObjects.Count > 0)
                            return true;
                        if (rp.OccupyingObject != null)
                            return true;
                    }
                }
            }

            if (deck.FlightDeckTasks != null)
            {
                for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
                {
                    FlightDeckTask task = deck.FlightDeckTasks[i];
                    if (task == null || task.Vehicle is Helicopter)
                        continue;
                    if (task is RecoveryTask)
                        return true;
                    if (task is ReturnTask && task._recoveryPoint != null && task._recoveryPoint._isArrested)
                        return true;
                    if (task._stateMachine != null && task._stateMachine.CurrentState is Circuit)
                        return true;
                }
            }

            return false;
        }

        internal static void GetActiveDomainOps(FlightDeck deck, FlightDeckTask excludeTask, out bool fixedWingActive, out bool heloActive)
        {
            fixedWingActive = false;
            heloActive = false;
            if (deck?.FlightDeckTasks == null)
                return;

            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask task = deck.FlightDeckTasks[i];
                if (task == null || ReferenceEquals(task, excludeTask))
                    continue;

                bool isActiveDeckOp =
                    task is LaunchTask ||
                    task is RecoveryTask ||
                    (task is ReturnTask && task._recoveryPoint != null) ||
                    (task._stateMachine != null && (task._stateMachine.CurrentState is Circuit || task._stateMachine.CurrentState is HelicopterLanding));

                if (!isActiveDeckOp)
                    continue;

                if (task.Vehicle is Helicopter || task.VehicleType?._type == VehicleType.Helicopter)
                    heloActive = true;
                else
                    fixedWingActive = true;

                if (fixedWingActive && heloActive)
                    return;
            }
        }

        private static bool IsTaskRollingOrSpoolingForShot(FlightDeckTask task)
        {
            if (!(task is LaunchTask))
                return false;
            if (task.Vehicle is Aircraft ac && ac.Motioncontroller != null && ac.Motioncontroller.CommandVelocity > 0f)
                return true;
            if (task._stateMachine != null)
            {
                if (task._stateMachine.CurrentState is PlaneTakeOff pt && !pt._resetTakeOffStartTime)
                    return true;
                if (task._stateMachine.CurrentState is STOLTakeOff st && !st._resetTakeOffStartTime)
                    return true;
            }
            return false;
        }

        internal static bool HasActiveRollingConflictingCatapult(
            FlightDeck deck,
            AirOpsDeckConflictMatrix matrix,
            FlightDeckTask myTask,
            int myIdx,
            bool allowPairedStaggered)
        {
            if (deck?.FlightDeckTasks == null)
                return false;

            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask other = deck.FlightDeckTasks[i];
                if (other == null || ReferenceEquals(other, myTask) || !IsTaskRollingOrSpoolingForShot(other))
                    continue;

                if (!allowPairedStaggered)
                    return true;

                int otherIdx = AirOpsDeckGateService.FindLaunchPointIndex(deck, other._launchPoint);
                if (otherIdx >= 0 && myIdx >= 0 && matrix.AreLaunchPointsConflicting(myIdx, otherIdx))
                    return true;
            }

            return false;
        }

        internal static bool HasActiveRollingRecoveryFoulingCatapult(FlightDeck deck, AirOpsDeckConflictMatrix matrix)
        {
            if (deck?.FlightDeckTasks == null)
                return false;

            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask task = deck.FlightDeckTasks[i];
                if (task == null || !IsTaskRollingOrSpoolingForShot(task))
                    continue;

                int idx = AirOpsDeckGateService.FindLaunchPointIndex(deck, task._launchPoint);
                if (idx >= 0 && !matrix.AllowLaunchDuringRecovery(idx))
                    return true;
            }

            return false;
        }

        internal static bool CanReleaseTakeoff(FlightDeck deck, FlightDeckTask task, ObjectBase vehicle, bool allowPairedStaggered)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            bool isHelo = vehicle is Helicopter;

            if (profile.IsSmallMixedDeck)
            {
                GetActiveDomainOps(deck, task, out bool fwActive, out bool heloActive);
                if (AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in profile, isHelo, fwActive, heloActive))
                    return false;
            }

            if (!isHelo && profile.HasArrestedRecovery)
            {
                AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(deck);
                int myIdx = AirOpsDeckGateService.FindLaunchPointIndex(deck, task?._launchPoint);

                // If a waist/encroaching jet was already spotted when recovery started, hold shot release cleanly.
                if (myIdx >= 0 && IsFixedWingRecoveryActive(deck) && !matrix.AllowLaunchDuringRecovery(myIdx))
                    return false;

                if (HasActiveRollingConflictingCatapult(deck, matrix, task, myIdx, allowPairedStaggered))
                    return false;
            }

            return true;
        }

        internal static bool CanStartRecovery(FlightDeck deck, ObjectBase vehicle)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            bool isHelo = vehicle is Helicopter;

            if (profile.IsSmallMixedDeck)
            {
                GetActiveDomainOps(deck, excludeTask: null, out bool fwActive, out bool heloActive);
                if (AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in profile, isHelo, fwActive, heloActive))
                    return false;
            }

            if (!isHelo && profile.HasArrestedRecovery)
            {
                AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(deck);
                if (HasActiveRollingRecoveryFoulingCatapult(deck, matrix))
                    return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(FlightDeckPoint), nameof(FlightDeckPoint.IsBlockedByPoint), MethodType.Getter)]
        [HarmonyPostfix]
        private static void IsBlockedByPointPostfix(FlightDeckPoint __instance, ref bool __result)
        {
            if (__result || !AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || __instance == null)
                return;

            FlightDeck deck = __instance._flightDeck;
            if (deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return;

            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            if (!profile.HasArrestedRecovery)
                return;

            if (__instance is LaunchPoint lp && lp._allowedTypes != null &&
                (lp._allowedTypes.Contains(VehicleType.Plane) || lp._allowedTypes.Contains(VehicleType.STOL)))
            {
                if (!IsFixedWingRecoveryActive(deck))
                    return;

                AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(deck);
                int idx = AirOpsDeckGateService.FindLaunchPointIndex(deck, lp);
                if (idx >= 0 && !matrix.AllowLaunchDuringRecovery(idx))
                    __result = true;
            }
            else if (__instance is RecoveryPoint rp && rp._isArrested)
            {
                AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(deck);
                if (HasActiveRollingRecoveryFoulingCatapult(deck, matrix))
                    __result = true;
            }
        }

        [HarmonyPatch(typeof(HandlePendingLaunchTask), nameof(HandlePendingLaunchTask.onUpdate))]
        [HarmonyPrefix]
        private static bool HandlePendingLaunchTaskOnUpdatePrefix(FlightDeck ____flightDeck, PendingLaunchTask ____launchTask)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || ____flightDeck == null || ____launchTask == null)
                return true;
            if (____flightDeck._baseObject == null || ____flightDeck._baseObject is LandUnit || ____launchTask.LaunchCount < 1)
                return true;

            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(____flightDeck);
            bool isHelo = ____launchTask.VehicleType != null && ____launchTask.VehicleType._type == VehicleType.Helicopter;

            if (profile.IsSmallMixedDeck)
            {
                GetActiveDomainOps(____flightDeck, ____launchTask, out bool fwActive, out bool heloActive);
                if (AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in profile, isHelo, fwActive, heloActive))
                    return false;
            }

            // On angled-deck carriers during active fixed-wing recovery, do not spawn a jet onto an elevator
            // whose only served catapults are fouled by the landing corridor (prevents jamming Elevator2 on CVNs).
            if (!isHelo && profile.HasArrestedRecovery && IsFixedWingRecoveryActive(____flightDeck))
            {
                AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(____flightDeck);
                if (!matrix.HasAnySimultaneousRecoveryCatapult)
                    return false;

                bool anyFreeSimultaneousElevator = false;
                VehicleTypeOnBoard vtob = ____launchTask.VehicleType;
                string vtolLoadout = string.Empty;
                if (vtob != null && vtob._type == VehicleType.VTOL && vtob._loadouts != null &&
                    ____launchTask._loadoutIndex >= 0 && ____launchTask._loadoutIndex < vtob._loadouts.Count)
                {
                    vtolLoadout = vtob._loadouts[____launchTask._loadoutIndex]?.Name ?? string.Empty;
                }

                if (vtob != null && ____flightDeck._elevators != null && ____flightDeck._launchPoints != null)
                {
                    for (int e = 0; e < ____flightDeck._elevators.Count; e++)
                    {
                        Elevator elev = ____flightDeck._elevators[e];
                        if (elev == null || elev.IsBusy || elev.IsBlockedByPoint || elev._launchPoints == null)
                            continue;
                        if (!elev.CheckSupport(vtob._fileName, vtob._unitRoles, vtob._isLarge, vtob._isVeryLarge, vtolLoadout))
                            continue;

                        for (int k = 0; k < elev._launchPoints.Count; k++)
                        {
                            int lpNum = elev._launchPoints[k];
                            int lpIdx = lpNum - 1;
                            if (lpIdx < 0 || lpIdx >= ____flightDeck._launchPoints.Count)
                                continue;
                            LaunchPoint lp = ____flightDeck._launchPoints[lpIdx];
                            if (lp == null || !matrix.AllowLaunchDuringRecovery(lpIdx))
                                continue;
                            if (lp._allowedTypes != null && lp._allowedTypes.Contains(vtob._type) &&
                                lp.CheckSupport(vtob._fileName, vtob._unitRoles, vtob._isLarge, vtob._isVeryLarge, vtolLoadout))
                            {
                                anyFreeSimultaneousElevator = true;
                                break;
                            }
                        }
                        if (anyFreeSimultaneousElevator)
                            break;
                    }
                }

                if (!anyFreeSimultaneousElevator)
                    return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Elevator), nameof(Elevator.getLaunchPoint))]
        [HarmonyPrefix]
        private static bool GetLaunchPointPrefix(
            Elevator __instance,
            VehicleTypeOnBoard vehicle,
            bool allowWaitingLine,
            int loadoutIndex,
            ref LaunchPoint __result)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || __instance == null || vehicle == null)
                return true;

            FlightDeck deck = __instance._flightDeck;
            if (deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            bool isHelo = vehicle._type == VehicleType.Helicopter;

            if (profile.IsSmallMixedDeck)
            {
                GetActiveDomainOps(deck, excludeTask: null, out bool fwActive, out bool heloActive);
                if (AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in profile, isHelo, fwActive, heloActive))
                {
                    __result = null;
                    return false;
                }
            }

            AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(deck);
            bool fwRecoveryActive = !isHelo && profile.HasArrestedRecovery && IsFixedWingRecoveryActive(deck);

            string vtolLoadout = string.Empty;
            Loadout loadedObj = null;
            if (vehicle._type == VehicleType.VTOL && vehicle._loadouts != null && loadoutIndex >= 0 && loadoutIndex < vehicle._loadouts.Count)
            {
                loadedObj = vehicle._loadouts[loadoutIndex];
                vtolLoadout = loadedObj?.Name ?? string.Empty;
            }

            bool isStovlVtol = profile.DeckKind == AirOpsDeckKind.Stovl && vehicle._type == VehicleType.VTOL;
            float requiredRunFt = 0f;
            if (isStovlVtol)
            {
                AirOpsDeckGateService.ReadEnvironment(out _, out float windOriginDeg, out float windSpeedKt, out _);
                AirOpsRelativeWind bowWind = AirOpsWodAndWeatherMath.ComputeRelativeWind(
                    deck._baseObject.Heading.Value, deck._baseObject._velocityInKnots, windOriginDeg, windSpeedKt, 0f);
                CachedLoadoutMassInfo mass = AirOpsDeckGateService.GetOrComputeLoadoutMass(vehicle, loadedObj);
                AirOpsLoadoutWeightTier tier = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(
                    mass.EmptyMassKg, mass.LoadoutMassKg, mass.LoadoutFuelKg,
                    mass.HasSurfaceOrdnance, vehicle._isLarge, vehicle._isVeryLarge);
                requiredRunFt = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(tier, bowWind.HeadwindKt);
            }

            if (isStovlVtol)
            {
                if (requiredRunFt <= 0f)
                {
                    // Light tier: prefer rolling launch to preserve full fuel (avoid _vtolRangeMultiplier); fall back to vertical spot.
                    LaunchPoint rolling = SelectLaunchPoint(__instance, deck, matrix, vehicle, vtolLoadout, allowWaitingLine, fwRecoveryActive, requireRolling: true, minRunFt: 0f);
                    __result = rolling ?? SelectLaunchPoint(__instance, deck, matrix, vehicle, vtolLoadout, allowWaitingLine, fwRecoveryActive, requireRolling: false, minRunFt: 0f);
                    return false;
                }

                // Medium/Heavy tier: require geometric forward deck run length; fall back to VTOL-only spots when no rolling lane exists.
                bool requireRolling = matrix.HasAnyRollingVtolPoint;
                __result = SelectLaunchPoint(__instance, deck, matrix, vehicle, vtolLoadout, allowWaitingLine, fwRecoveryActive, requireRolling, requiredRunFt);
                return false;
            }

            bool vanillaRolling = deck.LaunchesRolling(vehicle, vtolLoadout);
            __result = SelectLaunchPoint(__instance, deck, matrix, vehicle, vtolLoadout, allowWaitingLine, fwRecoveryActive, vanillaRolling, minRunFt: 0f);
            return false;
        }

        private static LaunchPoint SelectLaunchPoint(
            Elevator elevator,
            FlightDeck deck,
            AirOpsDeckConflictMatrix matrix,
            VehicleTypeOnBoard vehicle,
            string vtolLoadout,
            bool allowWaitingLine,
            bool fwRecoveryActive,
            bool requireRolling,
            float minRunFt)
        {
            if (elevator._launchPoints == null || deck._launchPoints == null)
                return null;

            LaunchPoint best = null;
            double bestLastAssigned = double.MaxValue;

            for (int k = 0; k < elevator._launchPoints.Count; k++)
            {
                int lpIdx = elevator._launchPoints[k] - 1;
                if (lpIdx < 0 || lpIdx >= deck._launchPoints.Count)
                    continue;

                LaunchPoint lp = deck._launchPoints[lpIdx];
                if (lp == null)
                    continue;

                if (fwRecoveryActive && !matrix.AllowLaunchDuringRecovery(lpIdx))
                    continue;

                if (minRunFt > 0f && matrix.GetAvailableRunFeet(lpIdx) < minRunFt)
                    continue;

                if (lp._allowedTypes == null || !lp._allowedTypes.Contains(vehicle._type))
                    continue;

                if (requireRolling && !FlightDeck.IsRollingLaunch(lp))
                    continue;

                if (allowWaitingLine)
                {
                    if ((deck.DeckParking != null && lp.IsBusy) || lp.IsBlockedByPoint)
                        continue;
                }
                else
                {
                    if ((lp.IsBusy && (!(deck._baseObject is Vessel) || !deck.RouteAllowsTaxiQueue(elevator, lp))) || lp.IsBlockedByPoint)
                        continue;
                }

                if (!lp.CheckSupport(vehicle._fileName, vehicle._unitRoles, vehicle._isLarge, vehicle._isVeryLarge, vtolLoadout))
                    continue;

                if (allowWaitingLine)
                {
                    if (lp._lastAssigned < bestLastAssigned)
                    {
                        bestLastAssigned = lp._lastAssigned;
                        best = lp;
                    }
                }
                else
                {
                    return lp;
                }
            }

            return best;
        }
    }
}
