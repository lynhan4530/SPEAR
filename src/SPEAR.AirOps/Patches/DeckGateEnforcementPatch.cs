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
    /// Enforces deck-physics hard gates dynamically without mutating vanilla
    /// save-serialized FlightDeck fields:
    /// - Upfront rejection in FlightDeck.createLaunchTask on Red sea state, sustained list,
    ///   Moderate/Severe fire, unachievable WOD, or Amber heavy-loadout cap.
    /// - 3-tier sea-state + embedded RAST catalog overrides on FlightDeck sea-state methods.
    /// - Live WOD/crosswind and Amber quiescent-lull hold gates inside takeoff states.
    /// - Recovery gating and AI auto-divert on structural closure in HoldingPattern.TryGetRecoveryPoint.
    /// - Structural closure filtering in ObjectBase.CanAcceptAircraft.
    /// </summary>
    [HarmonyPatch]
    internal static class DeckGateEnforcementPatch
    {
        private const double AlertThrottleSec = 30.0;
        private static readonly System.Reflection.MethodInfo _cancelReleaseMethod =
            AccessTools.Method("SeaPower.FlightDeckRecoveryCancellation:Release", new[] { typeof(FlightDeckTask), typeof(bool) });

        // -----------------------------------------------------------------
        // 1. FlightDeck.createLaunchTask (upfront structural/achievable rejection)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.createLaunchTask))]
        [HarmonyPrefix]
        private static bool CreateLaunchTaskPrefix(
            FlightDeck __instance,
            VehicleTypeOnBoard vehicle,
            Loadout loadout,
            bool missionPreparation,
            ref PendingLaunchTask __result)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || missionPreparation)
                return true;
            if (__instance == null || __instance._baseObject == null || __instance._baseObject is LandUnit)
                return true;

            if (!AirOpsDeckGateService.EvaluateLoadoutLaunch(
                    __instance, vehicle, loadout, out AirOpsDeckClosureFlags blockFlags, out float reqWod, out _))
            {
                RaiseThrottledDeckAlert(
                    __instance._baseObject,
                    FormatClosureAlert(blockFlags, reqWod),
                    playUnableVoice: true);
                __result = null;
                return false;
            }

            return true;
        }

        // -----------------------------------------------------------------
        // 2. Sea-state & RAST overrides (never mutate serialized INI fields)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.CanOperateHelicopterInCurrentSeaState))]
        [HarmonyPrefix]
        private static bool CanOperateHeloSeaStatePrefix(FlightDeck __instance, VehicleTypeOnBoard vehicle, ref bool __result)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || !AirOpsPlugin.EnableSeaStateAndRastLimits)
                return true;
            if (__instance == null || __instance._baseObject == null || __instance._baseObject is LandUnit || vehicle == null)
                return true;
            if (vehicle._type != VehicleType.Helicopter)
            {
                __result = true;
                return false;
            }

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out _, out _, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(__instance);
            AirOpsSeaStateResult res = AirOpsDeckGateService.EvaluateDeckSeaStateForVehicle(__instance, in profile, true, seaState, vehicle);
            __result = res.Tier != AirOpsSeaStateTier.Red;
            return false;
        }

        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.CanRecoverHelicopterInCurrentSeaState))]
        [HarmonyPrefix]
        private static bool CanRecoverHeloSeaStatePrefix(FlightDeck __instance, ObjectBase vehicle, ref bool __result)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || !AirOpsPlugin.EnableSeaStateAndRastLimits)
                return true;
            if (__instance == null || __instance._baseObject == null || __instance._baseObject is LandUnit)
                return true;
            if (!(vehicle is Helicopter helo))
            {
                __result = true;
                return false;
            }
            if (__instance.HifrReceiver == helo)
            {
                // Active HIFR hover refuel is exempt from touchdown landing sea-state gates.
                __result = true;
                return false;
            }

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out _, out _, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(__instance);
            AirOpsRastSystemKind shipRast = AirOpsDeckGateService.GetShipRastSystem(__instance, out _);
            bool compat = AirOpsDeckGateService.IsHeloRastCompatible(
                __instance, helo._obp?._objectIniName, helo._hp?._assistedLandingSeaStates, out _);
            int iniMax = helo._hp != null ? Math.Min(__instance._maxLandingSeaState, helo._hp._maxLandingSeaState) : __instance._maxLandingSeaState;

            AirOpsSeaStateResult res = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, true, seaState,
                iniMax, __instance._recoveryAssistMaxLandingSeaState,
                shipRast, compat, SPEAR.Game.CrewAdapter.GetSkillTier(__instance._baseObject));

            __result = res.Tier != AirOpsSeaStateTier.Red;
            return false;
        }

        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.GetEffectiveMaxLandingSeaState), new[] { typeof(VehicleTypeOnBoard) })]
        [HarmonyPrefix]
        private static bool GetEffectiveMaxSsVtobPrefix(FlightDeck __instance, VehicleTypeOnBoard vehicle, ref int __result)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || !AirOpsPlugin.EnableSeaStateAndRastLimits)
                return true;
            if (__instance == null || __instance._baseObject == null || __instance._baseObject is LandUnit || vehicle == null)
                return true;

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out _, out _, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(__instance);
            bool isHelo = vehicle._type == VehicleType.Helicopter;
            AirOpsSeaStateResult res = AirOpsDeckGateService.EvaluateDeckSeaStateForVehicle(__instance, in profile, isHelo, seaState, vehicle);
            __result = res.AmberMaxSs;
            return false;
        }

        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.GetEffectiveMaxLandingSeaState), new[] { typeof(ObjectBase) })]
        [HarmonyPrefix]
        private static bool GetEffectiveMaxSsObjPrefix(FlightDeck __instance, ObjectBase vehicle, ref int __result)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || !AirOpsPlugin.EnableSeaStateAndRastLimits)
                return true;
            if (__instance == null || __instance._baseObject == null || __instance._baseObject is LandUnit)
                return true;

            bool isHelo = vehicle is Helicopter;
            AirOpsDeckGateService.ReadEnvironment(out int seaState, out _, out _, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(__instance);
            AirOpsRastSystemKind shipRast = isHelo ? AirOpsDeckGateService.GetShipRastSystem(__instance, out _) : AirOpsRastSystemKind.None;
            bool compat = isHelo && vehicle is Helicopter h &&
                          AirOpsDeckGateService.IsHeloRastCompatible(__instance, h._obp?._objectIniName, h._hp?._assistedLandingSeaStates, out _);
            int iniMax = isHelo && vehicle is Helicopter hh && hh._hp != null
                ? Math.Min(__instance._maxLandingSeaState, hh._hp._maxLandingSeaState)
                : __instance._maxLandingSeaState;

            AirOpsSeaStateResult res = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, isHelo, seaState,
                iniMax, __instance._recoveryAssistMaxLandingSeaState,
                shipRast, compat, SPEAR.Game.CrewAdapter.GetSkillTier(__instance._baseObject));

            __result = res.AmberMaxSs;
            return false;
        }

        // -----------------------------------------------------------------
        // 3. Takeoff shot-release hold gates (live WOD, crosswind, Amber lull)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(PlaneTakeOff), nameof(PlaneTakeOff.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool PlaneTakeOffOnFixedUpdatePrefix(PlaneTakeOff __instance, out bool __state)
        {
            __state = false;
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || __instance == null)
                return true;

            FlightDeckTask task = __instance._flightDeckTask;
            FlightDeck deck = task?._flightDeck;
            MotionController mc = __instance._motionController;
            if (deck == null || mc == null || mc.CommandVelocity != 0f)
                return true;

            if (!AirOpsDeckGateService.EvaluateLiveTakeoffRelease(deck, task.Vehicle, out _) ||
                !CatapultAndSimultaneousOpsPatch.CanReleaseTakeoff(deck, task, task.Vehicle, allowPairedStaggered: true))
            {
                // Keep _startTime intact so engine warm-up finishes on the catapult while waiting for WOD.
                task._takeOffStartTime = GameTime.missionElapsedTime;
                return false;
            }

            __state = true; // was at CommandVelocity == 0f before this tick
            return true;
        }

        [HarmonyPatch(typeof(PlaneTakeOff), nameof(PlaneTakeOff.onFixedUpdate))]
        [HarmonyPostfix]
        private static void PlaneTakeOffOnFixedUpdatePostfix(PlaneTakeOff __instance, bool __state)
        {
            if (!__state || __instance?._motionController == null || __instance._motionController.CommandVelocity == 0f)
                return;

            FlightDeck deck = __instance._flightDeckTask?._flightDeck;
            if (deck?._baseObject != null && AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry))
                entry.LastLaunchReleaseTime = GameTime.missionElapsedTime;
        }

        [HarmonyPatch(typeof(STOLTakeOff), nameof(STOLTakeOff.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool StolTakeOffOnFixedUpdatePrefix(FlightDeckTask ____flightDeckTask, Aircraft ____aircraft, out bool __state)
        {
            __state = false;
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || ____flightDeckTask == null || ____aircraft == null)
                return true;

            FlightDeck deck = ____flightDeckTask._flightDeck;
            MotionController mc = ____aircraft.Motioncontroller;
            if (deck == null || mc == null || mc.CommandVelocity != 0f)
                return true;

            if (!AirOpsDeckGateService.EvaluateLiveTakeoffRelease(deck, ____aircraft, out _) ||
                !CatapultAndSimultaneousOpsPatch.CanReleaseTakeoff(deck, ____flightDeckTask, ____aircraft, allowPairedStaggered: true))
            {
                // Keep _startTime intact so engine warm-up finishes while waiting for WOD.
                ____flightDeckTask._takeOffStartTime = GameTime.missionElapsedTime;
                return false;
            }

            __state = true;
            return true;
        }

        [HarmonyPatch(typeof(STOLTakeOff), nameof(STOLTakeOff.onFixedUpdate))]
        [HarmonyPostfix]
        private static void StolTakeOffOnFixedUpdatePostfix(FlightDeckTask ____flightDeckTask, Aircraft ____aircraft, bool __state)
        {
            if (!__state || ____aircraft?.Motioncontroller == null || ____aircraft.Motioncontroller.CommandVelocity == 0f)
                return;

            FlightDeck deck = ____flightDeckTask?._flightDeck;
            if (deck?._baseObject != null && AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry))
                entry.LastLaunchReleaseTime = GameTime.missionElapsedTime;
        }

        [HarmonyPatch(typeof(VTOLTakeOff), nameof(VTOLTakeOff.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool VtolTakeOffOnFixedUpdatePrefix(
            FlightDeckTask ____flightDeckTask,
            ObjectBase ____airVehicle,
            ref double ____startTime,
            bool ____ignoreLaunchDelay,
            bool ____reachedHover,
            out bool __state)
        {
            __state = false;
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || ____flightDeckTask == null || ____airVehicle == null)
                return true;

            // Critical: VTOLTakeOff resets CommandVelocity = 0f at the top of every tick.
            // Gate on !_ignoreLaunchDelay && !_reachedHover instead of CommandVelocity == 0f.
            if (____ignoreLaunchDelay || ____reachedHover)
                return true;

            FlightDeck deck = ____flightDeckTask._flightDeck;
            if (deck == null)
                return true;

            if (!AirOpsDeckGateService.EvaluateLiveTakeoffRelease(deck, ____airVehicle, out _) ||
                !CatapultAndSimultaneousOpsPatch.CanReleaseTakeoff(deck, ____flightDeckTask, ____airVehicle, allowPairedStaggered: true))
            {
                return false;
            }

            __state = true;
            return true;
        }

        [HarmonyPatch(typeof(VTOLTakeOff), nameof(VTOLTakeOff.onFixedUpdate))]
        [HarmonyPostfix]
        private static void VtolTakeOffOnFixedUpdatePostfix(FlightDeckTask ____flightDeckTask, bool ____ignoreLaunchDelay, bool __state)
        {
            if (!__state || !____ignoreLaunchDelay)
                return;

            FlightDeck deck = ____flightDeckTask?._flightDeck;
            if (deck?._baseObject != null && AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry))
                entry.LastLaunchReleaseTime = GameTime.missionElapsedTime;
        }

        [HarmonyPatch(typeof(HelicopterTakeOff), nameof(HelicopterTakeOff.onUpdate))]
        [HarmonyPrefix]
        private static bool HeloTakeOffOnUpdatePrefix(
            HelicopterTakeOff __instance,
            FlightDeckTask ____flightDeckTask,
            Helicopter ____helicopter,
            double ____startTime,
            bool ____rotorsSpinning,
            out bool __state)
        {
            __state = false;
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || __instance == null || __instance._isFinished)
                return true;
            if (____flightDeckTask == null || ____helicopter == null || ____helicopter._hp == null || !____rotorsSpinning)
                return true;

            float readyElapsed = (float)(GameTime.missionElapsedTime - ____startTime - ____helicopter._hp._engineWarmUpTime - ____helicopter._hp._rotorsSpinUpTime);
            if (readyElapsed <= 0f)
                return true;

            FlightDeck deck = ____flightDeckTask._flightDeck;
            if (deck == null)
                return true;

            if (!AirOpsDeckGateService.EvaluateLiveTakeoffRelease(deck, ____helicopter, out _) ||
                !CatapultAndSimultaneousOpsPatch.CanReleaseTakeoff(deck, ____flightDeckTask, ____helicopter, allowPairedStaggered: true))
                return false;

            __state = true;
            return true;
        }

        [HarmonyPatch(typeof(HelicopterTakeOff), nameof(HelicopterTakeOff.onUpdate))]
        [HarmonyPostfix]
        private static void HeloTakeOffOnUpdatePostfix(HelicopterTakeOff __instance, FlightDeckTask ____flightDeckTask, bool __state)
        {
            if (!__state || __instance == null || !__instance._isFinished)
                return;

            FlightDeck deck = ____flightDeckTask?._flightDeck;
            if (deck?._baseObject != null && AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry))
                entry.LastLaunchReleaseTime = GameTime.missionElapsedTime;
        }

        // -----------------------------------------------------------------
        // 4. HoldingPattern.TryGetRecoveryPoint (live hold + AI auto-divert)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(HoldingPattern), "TryGetRecoveryPoint")]
        [HarmonyPrefix]
        private static bool TryGetRecoveryPointPrefix(
            FlightDeck ____flightDeck,
            FlightDeckTask ____flightDeckTask,
            ObjectBase objectToReturn,
            out bool __state)
        {
            __state = false;
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || ____flightDeck == null || objectToReturn == null)
                return true;
            if (____flightDeck._baseObject == null || ____flightDeck._baseObject is LandUnit)
                return true;

            if (!AirOpsDeckGateService.EvaluateRecoveryGate(
                    ____flightDeck, objectToReturn, isHifrHover: false, out AirOpsDeckClosureFlags blockFlags, out bool isStructural))
            {
                if (isStructural)
                {
                    RaiseThrottledDeckAlert(
                        ____flightDeck._baseObject,
                        "Recovery closed: " + FormatClosureShort(blockFlags),
                        playUnableVoice: false);

                    if (!objectToReturn.AcceptsOrdersFromPlayer)
                        TryAutoDivertAiAircraft(____flightDeck, ____flightDeckTask, ____flightDeck._baseObject, objectToReturn);
                }
                return false;
            }

            if (!CatapultAndSimultaneousOpsPatch.CanStartRecovery(____flightDeck, objectToReturn))
                return false;

            __state = ____flightDeckTask != null && ____flightDeckTask._recoveryPoint == null;
            return true;
        }

        [HarmonyPatch(typeof(HoldingPattern), "TryGetRecoveryPoint")]
        [HarmonyPostfix]
        private static void TryGetRecoveryPointPostfix(
            FlightDeck ____flightDeck,
            FlightDeckTask ____flightDeckTask,
            bool __state)
        {
            if (!__state || ____flightDeckTask == null || ____flightDeckTask._recoveryPoint == null)
                return;

            if (____flightDeck?._baseObject != null && AirOpsDeckRuntimeState.TryGet(____flightDeck._baseObject, out DeckRuntimeEntry entry))
                entry.LastRecoveryReleaseTime = GameTime.missionElapsedTime;
        }

        // -----------------------------------------------------------------
        // 5. ObjectBase.CanAcceptAircraft (exclude structurally closed ship decks)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.CanAcceptAircraft))]
        [HarmonyPostfix]
        private static void CanAcceptAircraftPostfix(ObjectBase __instance, ObjectBase vehicle, ref bool __result)
        {
            if (!__result || !AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates)
                return;
            if (__instance == null || __instance is LandUnit || __instance._obp?._flightDeck == null)
                return;

            if (!AirOpsDeckGateService.EvaluateRecoveryGate(
                    __instance._obp._flightDeck, vehicle, isHifrHover: false, out _, out bool isStructural) &&
                isStructural)
            {
                __result = false;
            }
        }

        private static void TryAutoDivertAiAircraft(FlightDeck closedDeck, FlightDeckTask flightDeckTask, ObjectBase closedBase, ObjectBase aircraft)
        {
            Taskforce tf = closedBase?._taskforce;
            if (tf == null || aircraft == null || aircraft.IsDestroyed)
                return;

            ObjectBase bestDivert = FindBestDivertBase(tf, closedBase, aircraft);
            if (bestDivert == null)
                return;

            try
            {
                if (flightDeckTask != null)
                {
                    if (_cancelReleaseMethod != null)
                        _cancelReleaseMethod.Invoke(null, new object[] { flightDeckTask, false });
                    else
                        flightDeckTask._recoveryPoint?.Release(aircraft);
                    flightDeckTask._isCancelled = true;
                }
                if (closedDeck != null)
                {
                    closedDeck._holdingQueue.Remove(aircraft);
                    closedDeck._landingQueue.Remove(aircraft);
                }
                aircraft.RemoveWaypoints();
                aircraft.Rebase(bestDivert);
                aircraft.CurrentOrder.Value.SetOrderValue(Order.Type.ReturnToBase, bestDivert, default(GeoPosition));
                AirOpsPlugin.Log?.LogInfo(
                    $"[AirOps] Diverted AI aircraft {aircraft.getUIDAndName()} from closed deck {closedBase.getUIDAndName()} to {bestDivert.getUIDAndName()}.");
            }
            catch (Exception ex)
            {
                AirOpsPlugin.Log?.LogWarning("[AirOps] Divert failed: " + ex.Message);
            }
        }

        private static ObjectBase FindBestDivertBase(Taskforce tf, ObjectBase closedBase, ObjectBase aircraft)
        {
            ObjectBase best = null;
            float bestScore = float.MaxValue;

            EvaluateDivertList(tf._taskforceLandUnits, closedBase, aircraft, ref best, ref bestScore, landBonus: 0.7f);
            EvaluateDivertList(tf._taskforceVessels, closedBase, aircraft, ref best, ref bestScore, landBonus: 1.0f);
            return best;
        }

        private static void EvaluateDivertList(
            List<ObjectBase> candidates,
            ObjectBase closedBase,
            ObjectBase aircraft,
            ref ObjectBase best,
            ref float bestScore,
            float landBonus)
        {
            if (candidates == null)
                return;

            for (int i = 0; i < candidates.Count; i++)
            {
                ObjectBase cand = candidates[i];
                if (cand == null || cand == closedBase || cand.IsDestroyed || cand._obp?._flightDeck == null)
                    continue;
                if (!cand.CanAcceptAircraft(aircraft, message: false, checkDistance: true, logging: false))
                    continue;

                float dist = Vector3.Distance(aircraft.transform.position, cand.transform.position) * landBonus;
                if (dist < bestScore)
                {
                    bestScore = dist;
                    best = cand;
                }
            }
        }

        private static void RaiseThrottledDeckAlert(ObjectBase owner, string message, bool playUnableVoice)
        {
            if (owner == null || !owner.AcceptsOrdersFromPlayer || Globals._mainGameViewModel == null)
                return;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(owner);
            double now = GameTime.missionElapsedTime;
            if (entry != null && now >= entry.LastAlertTime && (now - entry.LastAlertTime) < AlertThrottleSec)
                return;

            if (entry != null)
                entry.LastAlertTime = now;

            Globals._mainGameViewModel.RaiseAlert(owner, message);
            if (playUnableVoice &&
                Singleton<RenderPosition>.InstanceExists() &&
                owner == Singleton<RenderPosition>.Instance.getSelectedObject() &&
                Singleton<VoiceMessage>.InstanceExists())
            {
                Singleton<VoiceMessage>.Instance.PlayVoiceMessage("UnableToComply", owner);
            }
        }

        internal static string FormatClosureAlert(AirOpsDeckClosureFlags flags, float reqWodKt)
        {
            if ((flags & AirOpsDeckClosureFlags.ActiveDeckFire) != 0)
                return "Flight deck closed: active fire.";
            if ((flags & AirOpsDeckClosureFlags.SustainedList) != 0)
                return "Flight deck closed: excessive ship list.";
            if ((flags & AirOpsDeckClosureFlags.SeaStateRed) != 0)
                return "Flight deck closed: sea state exceeds deck limit.";
            if ((flags & AirOpsDeckClosureFlags.AmberHeavyCap) != 0)
                return "Heavy loadout prohibited in marginal heavy seas (Amber).";
            if ((flags & AirOpsDeckClosureFlags.UnachievableWod) != 0)
                return $"Insufficient Wind-Over-Deck achievable (need {reqWodKt:0} kt).";
            if ((flags & AirOpsDeckClosureFlags.InsufficientStovlRun) != 0)
                return "Insufficient deck run length for selected STOVL loadout.";
            return "Flight deck temporarily unavailable.";
        }

        internal static string FormatClosureShort(AirOpsDeckClosureFlags flags)
        {
            if ((flags & AirOpsDeckClosureFlags.ActiveDeckFire) != 0) return "FIRE";
            if ((flags & AirOpsDeckClosureFlags.SustainedList) != 0) return "LIST";
            if ((flags & AirOpsDeckClosureFlags.SeaStateRed) != 0) return "SEA";
            if ((flags & AirOpsDeckClosureFlags.AmberHeavyCap) != 0) return "HVY/SS";
            if ((flags & AirOpsDeckClosureFlags.UnachievableWod) != 0) return "MAX WOD";
            if ((flags & AirOpsDeckClosureFlags.InsufficientStovlRun) != 0) return "DECK RUN";
            if ((flags & AirOpsDeckClosureFlags.LiveTailwind) != 0) return "TWIND";
            if ((flags & AirOpsDeckClosureFlags.LiveCrosswind) != 0) return "XWIND";
            if ((flags & AirOpsDeckClosureFlags.LiveLowWod) != 0) return "WOD";
            return "HOLD";
        }
    }
}
