#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Positions AEW stations aft/lateral (~155 deg off threat bearing, clamped 18-40 nm)
    /// instead of directly down threat bearing at 0.67 * _currentCAPRadius; lifts the player-only
    /// gate in Aircraft.TryStartEmergencyRefuel(); adds proactive pre-bingo top-off (~22% reserve
    /// margin) for compatible AI aircraft; and auto-launches 1 AI tanker when a taskforce has
    /// active AirStrike/CAP aircraft and an embarked tanker loadout. Zero allocations on hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class AewAndTankerSupportPatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float FeetToUnityY = 0.00453571f;
        private const double PreBingoCheckIntervalSec = 5.0;
        private const double PreBingoOrderCooldownSec = 30.0;
        private const float TankerOrbitAltFt = 22000f;

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<Aircraft, float> RefReserveFuelKg =
            CreateFieldRef<Aircraft, float>("_reserveFuelKg");
        private static readonly AccessTools.FieldRef<Aircraft, float> RefFuelPerKmCruise =
            CreateFieldRef<Aircraft, float>("_fuelPerKmCruise");

        private static readonly Dictionary<int, double> _lastPreBingoCheckTime = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _lastPreBingoOrderTime = new Dictionary<int, double>(64);
        private static double _lastGlobalTime = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _lastPreBingoCheckTime.Clear();
            _lastPreBingoOrderTime.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void RemoveUnit(int unitId)
        {
            _lastPreBingoCheckTime.Remove(unitId);
            _lastPreBingoOrderTime.Remove(unitId);
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. Offset AEW Station Positioning
        //    Covers both AI.UpdateAirStations() and Spawn.SetupAEWLaunch().
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.SetThreatBearingStationPosition))]
        [HarmonyPrefix]
        private static bool SetThreatBearingStationPositionPrefix(FlightDeck __instance, ObjectBase unit, float range)
        {
            if (!AiPlugin.IsActive || __instance == null || unit == null || __instance._baseObject?.Formation == null)
                return true;

            Station station = __instance._baseObject.Formation.GetStationForUnit(unit);
            if (station == null || station.Role != StationRole.AEW)
                return true;

            float capRadiusNm = __instance._currentCAPRadius / UnityPerNmi;
            AiSupportAndStrikeMath.ComputeOffsetAewStation(
                __instance._threatBearing,
                capRadiusNm,
                out float aewBearingDeg,
                out float aewRangeNm);

            float aewRangeUnity = (__instance._baseObject is LandUnit && __instance._threatBearing > 360f)
                ? Mathf.Max(275.59497f, aewRangeNm * UnityPerNmi)
                : aewRangeNm * UnityPerNmi;

            station.rotationOverride = __instance._threatBearing > 360f ? (true, true) : (true, false);

            Vector3 offset = new Vector3(0f, 0f, aewRangeUnity);
            offset = Quaternion.AngleAxis(aewBearingDeg, Vector3.up) * offset;

            if (unit is Aircraft aircraft && aircraft.Ap != null)
            {
                // Preserve high-altitude AEW horizon (typically 25-30 kft) without exceeding cruise ceiling.
                float cruiseFt = aircraft.Ap._cruiseAltitudeFeet;
                offset.y = (cruiseFt > 0f ? cruiseFt : 25000f) * FeetToUnityY;
            }
            else if (unit is Helicopter)
            {
                offset.y = 13.60713f;
            }

            __instance._baseObject.Formation.ChangeStationPosition(station, offset, setStationHeight: true);
            MarkUnitTasksReachable(unit);
            return false;
        }

        private static void MarkUnitTasksReachable(ObjectBase unit)
        {
            if (unit._userRoot?.TaskViewModels == null)
                return;

            for (int i = 0; i < unit._userRoot.TaskViewModels.Count; i++)
            {
                var task = unit._userRoot.TaskViewModels[i]?.Task;
                if (task is GoToWaypointTask goToWp)
                    goToWp._isReachable = true;
                else if (task is GoToRelativePoint goToRel)
                    goToRel._isReachable = true;
                else if (task is GoToRelativeToStationPoint goToRelStation)
                    goToRelStation._isReachable = true;
            }
        }

        // -----------------------------------------------------------------
        // 2. Lift !IsPlayerObject gate in Aircraft.TryStartEmergencyRefuel()
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), "TryStartEmergencyRefuel")]
        [HarmonyPrefix]
        private static bool TryStartEmergencyRefuelPrefix(Aircraft __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            if (__instance.ActiveRefuelTask != null)
            {
                __result = true;
                return false;
            }

            Order currentOrder = __instance.CurrentOrder.Value;
            if (currentOrder != null && currentOrder.OrderType == Order.Type.Refuel &&
                currentOrder.TargetUnit is Aircraft existingTanker &&
                __instance._userRoot?.GetRefuelTask(existingTanker) != null)
            {
                __result = true;
                return false;
            }

            if (__instance._taskforce == null || __instance.IsDestroyed || !__instance._isInFlight)
            {
                __result = false;
                return false;
            }

            // Never interrupt active missile evasion or override manual player orders.
            if (__instance.StateMachine?.CurrentState is AdvancedMissileEvasion)
            {
                __result = false;
                return false;
            }

            Aircraft bestTanker = FindBestReachableCompatibleTanker(__instance);
            if (bestTanker == null)
            {
                __result = false;
                return false;
            }

            __instance.setOrder(Order.Type.Refuel, bestTanker, displayOrderText: false);
            bool started = __instance._userRoot?.GetRefuelTask(bestTanker) != null;
            if (started && __instance.IsPlayerObject && Globals._mainGameViewModel != null)
            {
                string alertText = Singleton<LanguageResourceHandler>.Instance.getText("OrderLog", "JokerFuel");
                if (!string.IsNullOrEmpty(alertText) && alertText != "MISSING TEXT")
                    Globals._mainGameViewModel.RaiseAlert(__instance, bestTanker, alertText);
            }

            __result = started;
            return false;
        }

        // -----------------------------------------------------------------
        // 3. Proactive AI pre-bingo top-off (~22% reserve margin)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void AircraftPreBingoRefuelPostfix(Aircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.IsDestroyed || !__instance._isInFlight)
                return;

            // Never hijack player units, landed/landing aircraft, or overridden orders.
            if (__instance.IsPlayerObject || __instance._playerCommandOverride || __instance.isLanding || __instance._unlimitedFuel)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int uid = __instance.UniqueID;
            if (_lastPreBingoCheckTime.TryGetValue(uid, out double lastCheck) && (now - lastCheck) < PreBingoCheckIntervalSec)
                return;
            _lastPreBingoCheckTime[uid] = now;

            if (__instance.ActiveRefuelTask != null || __instance.Ap == null || __instance._taskforce == null)
                return;
            // Never pull an active tanker serving receivers away to daisy-chain refuel another tanker.
            if (__instance.IsTankerRefueling || __instance.TankerHasInbound)
                return;

            if (_lastPreBingoOrderTime.TryGetValue(uid, out double lastOrder) && (now - lastOrder) < PreBingoOrderCooldownSec)
                return;

            IState curState = __instance.StateMachine?.CurrentState;
            if (curState is AdvancedMissileEvasion || curState is BingoFuel || curState is AircraftStates.ReturnToBase)
                return;

            Order order = __instance.CurrentOrder.Value;
            if (order != null && (order.OrderType == Order.Type.Refuel || order.OrderType == Order.Type.ReturnToBase || order.OrderType == Order.Type.Land))
                return;

            float maxFuelKg = __instance.Ap._maxFuel;
            float curFuelKg = __instance.Ap._currentFuelMass;
            float reserveKg = RefReserveFuelKg != null ? RefReserveFuelKg(__instance) : __instance.ReserveFuelKg;

            // Fast threshold check before scanning friendly tankers.
            if (!AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(
                curFuelKg, reserveKg, maxFuelKg,
                isInFlight: true,
                isUnlimitedFuel: false,
                isPlayerObject: false,
                isEvading: false,
                isRefueling: false,
                hasCompatibleTanker: true))
            {
                return;
            }

            Aircraft tanker = FindBestReachableCompatibleTanker(__instance);
            if (tanker == null)
                return;

            __instance.setOrder(Order.Type.Refuel, tanker, displayOrderText: false);
            if (__instance._userRoot?.GetRefuelTask(tanker) != null)
            {
                _lastPreBingoOrderTime[uid] = now;
                if (AiPlugin.Log != null)
                    AiPlugin.Log.LogInfo($"[AI] {__instance.getUIDAndName()}: proactive pre-bingo divert to tanker {tanker.getUIDAndName()}.");
            }
        }

        // -----------------------------------------------------------------
        // 4. Auto-launch 1 AI tanker when taskforce has active AirStrike/CAP
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "CheckAEWLaunch")]
        [HarmonyPostfix]
        private static void CheckTankerLaunchPostfix(AI __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return;

            ObjectBase airbase = RefAiBaseObject(__instance);
            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null || airbase._obp?._flightDeck == null)
                return;

            // Only AI taskforces auto-launch tankers.
            if (airbase._taskforce == Globals._playerTaskforce)
                return;

            FlightDeck deck = airbase._obp._flightDeck;
            if (deck.TotalVehiclesOnBoard() < 1)
                return;

            int activeStrikeOrCap = CountActiveStrikeOrCapAircraft(airbase._taskforce);
            int airborneTankers = CountAirborneFriendlyTankers(airbase._taskforce);
            int pendingTankers = CountPendingTankerLaunches(deck);

            if (activeStrikeOrCap == 0 || airborneTankers > 0 || pendingTankers > 0)
                return;

            if (!TryFindBestTankerLoadout(deck, out VehicleTypeOnBoard vtob, out Loadout loadout, out Squadron squadron))
                return;

            if (!AiSupportAndStrikeMath.ShouldLaunchAiTanker(activeStrikeOrCap, airborneTankers, pendingTankers, true))
                return;

            float capRadiusNm = deck._currentCAPRadius / UnityPerNmi;
            AiSupportAndStrikeMath.ComputeTankerOrbitOffsetNm(
                deck._threatBearing, capRadiusNm, out float orbitBearingDeg, out float orbitRangeNm);

            GeoPosition orbitPos = airbase._geoPosition.GeoOffsetByDistanceOnHeading(orbitRangeNm, orbitBearingDeg);
            orbitPos._height = TankerOrbitAltFt * FeetToUnityY;

            var ltp = new LaunchTaskParameters
            {
                _missionType = FlightDeckTask.MissionType.None
            };
            ltp._waypoints.Add(orbitPos);

            PendingLaunchTask task = deck.createLaunchTask(vtob, loadout, squadron, squadron.Callsigns[0], ltp);
            if (task != null && AiPlugin.Log != null)
            {
                AiPlugin.Log.LogInfo(
                    $"[AI] {airbase.getUIDAndName()}: auto-launched tanker {vtob.DisplayName} ({loadout.Name}) to aft orbit {orbitBearingDeg:0} deg / {orbitRangeNm:0.0} nm.");
            }
        }

        // -----------------------------------------------------------------
        // Helpers (zero-GC)
        // -----------------------------------------------------------------
        private static Aircraft FindBestReachableCompatibleTanker(Aircraft receiver)
        {
            if (receiver?._taskforce?._taskforceAircraft == null)
                return null;

            List<ObjectBase> list = receiver._taskforce._taskforceAircraft;
            Aircraft best = null;
            float bestDistSq = float.MaxValue;
            float fuelPerKm = RefFuelPerKmCruise != null ? RefFuelPerKmCruise(receiver) : 0f;
            float maxReachKm = fuelPerKm > 1e-6f ? (receiver.UsableFuelKg / fuelPerKm) * 0.9f : float.PositiveInfinity;

            Vector3 myPos = receiver.transform.position;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Aircraft tanker) || tanker == receiver || tanker.IsDestroyed || !tanker._isInFlight || tanker._obp == null)
                    continue;
                if (tanker._taskforce != receiver._taskforce)
                    continue;
                if (!AerialRefuelingEquipment.TryGetCompatibleSystem(tanker, receiver, out _))
                    continue;

                SupplySystem supply = SupplySystem.FindAerialRefuelSystem(tanker);
                if (supply == null || supply.CheckAerialRefuel(receiver, out _) != AerialRefuelBlock.None)
                    continue;

                float distSq = (tanker.transform.position - myPos).sqrMagnitude;
                float distKm = Mathf.Sqrt(distSq) * 67.200066f / 1000f;
                if (distKm <= maxReachKm && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = tanker;
                }
            }
            return best;
        }

        private static int CountActiveStrikeOrCapAircraft(Taskforce tf)
        {
            int count = 0;
            if (tf._airStrikes != null)
            {
                for (int i = 0; i < tf._airStrikes.Count; i++)
                {
                    AirStrike s = tf._airStrikes[i];
                    if (s != null && !s._isFinished && !s._retreating)
                        count += (s._attackAircraft != null ? s._attackAircraft.Count : 0);
                }
            }

            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    if (!(tf._taskforceAircraft[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight)
                        continue;
                    if (ac._obp?._aerialRefuelingEquipment == null || !ac._obp._aerialRefuelingEquipment.CanReceive)
                        continue;
                    if (ac.FormationStation != null &&
                        (ac.FormationStation.Role == StationRole.CAP || ac.FormationStation.Role == StationRole.Intercept))
                    {
                        count++;
                    }
                }
            }
            return count;
        }

        private static int CountAirborneFriendlyTankers(Taskforce tf)
        {
            if (tf._taskforceAircraft == null)
                return 0;

            int count = 0;
            for (int i = 0; i < tf._taskforceAircraft.Count; i++)
            {
                if (!(tf._taskforceAircraft[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight)
                    continue;
                if (ac._obp?._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanTanker &&
                    SupplySystem.FindAerialRefuelSystem(ac) != null)
                {
                    count++;
                }
            }
            return count;
        }

        private static int CountPendingTankerLaunches(FlightDeck deck)
        {
            if (deck.FlightDeckTasks == null)
                return 0;

            int count = 0;
            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask task = deck.FlightDeckTasks[i];
                if (task == null || task._isCancelled || task._isRTB || task.VehicleType == null)
                    continue;

                if (task.VehicleType._unitRoles != null && task.VehicleType._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker))
                {
                    count++;
                    continue;
                }

                int li = task is PendingLaunchTask plt ? plt._loadoutIndex : (task._ltp != null ? task._ltp._loadoutIndex : -1);
                string loadoutName = (li >= 0 && task.VehicleType.Loadouts != null && li < task.VehicleType.Loadouts.Count)
                    ? task.VehicleType.Loadouts[li]?.Name ?? ""
                    : "";
                if (!string.IsNullOrEmpty(loadoutName) &&
                    AerialRefuelingCapability.ForAircraft(task.VehicleType._fileName, loadoutName).CanTank)
                {
                    count++;
                }
            }
            return count;
        }

        private static bool TryFindBestTankerLoadout(
            FlightDeck deck,
            out VehicleTypeOnBoard bestVtob,
            out Loadout bestLoadout,
            out Squadron bestSquadron)
        {
            bestVtob = null;
            bestLoadout = null;
            bestSquadron = null;
            bool bestDedicated = false;

            if (deck._vehiclesOnBoard == null)
                return false;

            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;

                Squadron sq = null;
                if (vtob.Squadrons != null)
                {
                    for (int s = 0; s < vtob.Squadrons.Count; s++)
                    {
                        if (vtob.Squadrons[s] != null && vtob.Squadrons[s].Numbers >= 1 &&
                            vtob.Squadrons[s].Callsigns != null && vtob.Squadrons[s].Callsigns.Count > 0)
                        {
                            sq = vtob.Squadrons[s];
                            break;
                        }
                    }
                }
                if (sq == null)
                    continue;

                bool isDedicated = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker);

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout loadout = vtob.Loadouts[l];
                    if (loadout == null || loadout.Available.Value < 1)
                        continue;

                    AerialRefuelingCapability cap = AerialRefuelingCapability.ForAircraft(vtob._fileName, loadout.Name);
                    if (!cap.CanTank)
                        continue;

                    if (bestVtob == null || (isDedicated && !bestDedicated))
                    {
                        bestVtob = vtob;
                        bestLoadout = loadout;
                        bestSquadron = sq;
                        bestDedicated = isDedicated;
                        if (isDedicated)
                            return true;
                    }
                }
            }

            return bestVtob != null;
        }
    }
}
