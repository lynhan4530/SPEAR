#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using HarmonyLib;
using SeaPower;
using SPEAR.AirOps;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Positions AEW stations aft/lateral (~155 deg off threat bearing, clamped 18-40 nm)
    /// instead of directly down threat bearing at 0.67 * _currentCAPRadius; lifts the player-only
    /// gate in Aircraft.TryStartEmergencyRefuel(); adds proactive pre-bingo top-off (~22% reserve
    /// margin) for compatible AI aircraft; coordinates aft CAP tankers with SPEAR.AirOps forward
    /// strike tankers without double-launching; and recalls finished forward tankers aft.
    /// Zero allocations on hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class AewAndTankerSupportPatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float FeetToUnityY = 0.00453571f;
        private const double PreBingoCheckIntervalSec = 5.0;
        private const double PreBingoOrderCooldownSec = 30.0;
        private const float TankerOrbitAltFt = 22000f;
        private const float TankerSelfDefenseRangeNm = 15f;
        private const double RelocateEpsilonNm = 2.0;

        private struct ForwardTankerAssignment
        {
            public int PackageId;
            public int HomeAirbaseUid;
            public bool IsLoneTanker;
            public GeoPosition AftOrbitPos;
            public bool HasAftOrbitPos;
        }

        private struct PendingForwardTankerEntry
        {
            public LaunchTaskParameters Ltp;
            public ForwardTankerAssignment Assignment;
        }

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<Aircraft, float> RefReserveFuelKg =
            CreateFieldRef<Aircraft, float>("_reserveFuelKg");
        private static readonly AccessTools.FieldRef<Aircraft, float> RefFuelPerKmCruise =
            CreateFieldRef<Aircraft, float>("_fuelPerKmCruise");
        private static readonly AccessTools.FieldRef<Spawn, FlightDeckTask> RefSpawnFlightDeckTask =
            CreateFieldRef<Spawn, FlightDeckTask>("_flightDeckTask");

        private static readonly Dictionary<int, double> _lastPreBingoCheckTime = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _lastPreBingoOrderTime = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, ForwardTankerAssignment> _forwardTankerAssignments =
            new Dictionary<int, ForwardTankerAssignment>(8);
        private static readonly List<PendingForwardTankerEntry> _pendingForwardTankers =
            new List<PendingForwardTankerEntry>(8);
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
            _forwardTankerAssignments.Clear();
            _pendingForwardTankers.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void SyncMissionClockWithoutReset(double now)
        {
            if (!double.IsNaN(now) && !double.IsInfinity(now))
                _lastGlobalTime = now;
        }

        internal static void RemoveUnit(int unitId)
        {
            _lastPreBingoCheckTime.Remove(unitId);
            _lastPreBingoOrderTime.Remove(unitId);
            _forwardTankerAssignments.Remove(unitId);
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

            if (__instance._baseObject._taskforce != null &&
                __instance._baseObject._taskforce != Globals._playerTaskforce)
            {
                GeoPosition rawAew = __instance._baseObject._geoPosition.GeoOffsetByDistanceOnHeading(
                    aewRangeUnity / UnityPerNmi, aewBearingDeg);
                GeoPosition safeAew = SPEAR.AirOps.Patches.AirOpsFlightProfilePatch.ProjectPointOutsideKnownSamBubbles(
                    __instance._baseObject._taskforce, rawAew, __instance._baseObject._geoPosition,
                    AirOpsThreatRoutingMath.DefaultThreatMarginNm);
                float safeDistNm = (float)__instance._baseObject._geoPosition.GetDistance(safeAew) / UnityPerNmi;
                float safeBrg = __instance._baseObject._geoPosition.HeadingToPosition(safeAew);
                if (safeDistNm > 0.1f && float.IsFinite(safeDistNm) && float.IsFinite(safeBrg))
                {
                    offset = Quaternion.AngleAxis(safeBrg, Vector3.up) * new Vector3(0f, 0f, safeDistNm * UnityPerNmi);
                }
            }

            if (unit is Aircraft aircraft && aircraft.Ap != null)
            {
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
        // 3. Proactive AI pre-bingo top-off (~22% reserve margin) + forward tanker recall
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

            // Doctrine guard: AI buddy/dedicated tankers carrying fuel (e.g., F/A-18E Tanker with
            // Workshop-mounted AIM-260/AIM-9X) must never break station for offensive BVR pursuit
            // or snipe datalinked AWACS. Run before the 5s pre-bingo throttle so SceneCreator,
            // FlightDeck launch, or alert transitions to WeaponStatus.Free are caught immediately.
            EnforceActiveTankerWeaponDiscipline(__instance);

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int uid = __instance.UniqueID;
            if (_lastPreBingoCheckTime.TryGetValue(uid, out double lastCheck) && (now - lastCheck) < PreBingoCheckIntervalSec)
                return;
            _lastPreBingoCheckTime[uid] = now;

            if (__instance.ActiveRefuelTask != null || __instance.Ap == null || __instance._taskforce == null)
                return;

            IState curState = __instance.StateMachine?.CurrentState;
            if (curState is AdvancedMissileEvasion || curState is BingoFuel || curState is AircraftStates.ReturnToBase)
                return;

            Order order = __instance.CurrentOrder.Value;
            if (order != null && (order.OrderType == Order.Type.Refuel || order.OrderType == Order.Type.ReturnToBase || order.OrderType == Order.Type.Land))
                return;

            // Recall finished forward tankers once no receiver is plugged in or inbound.
            if (_forwardTankerAssignments.TryGetValue(uid, out ForwardTankerAssignment assignment))
            {
                if (!__instance.IsTankerRefueling && !__instance.TankerHasInbound &&
                    !IsPackageActiveInTaskforce(__instance._taskforce, assignment.PackageId))
                {
                    ObjectBase homeBase = FindUnitByUidInTaskforce(__instance._taskforce, assignment.HomeAirbaseUid);
                    bool recalled = TryRecallTankerToAftOrbit(
                        __instance, homeBase, assignment.AftOrbitPos, assignment.HasAftOrbitPos);
                    if (recalled)
                    {
                        _forwardTankerAssignments.Remove(uid);
                        float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty);
                        AiEfficiencyTelemetry.RecordOperationalDecision(
                            __instance._taskforce,
                            __instance.DisplayNameShort ?? __instance.name,
                            AiDecisionDomain.OperationalTanker,
                            assignment.IsLoneTanker ? "TANKER_LONE_RECALL_AFT" : "TANKER_FORWARD_RECALL_AFT",
                            actualLatencySec: -1.0,
                            targetBudgetSec: cadenceSec,
                            Globals._currentDificulty,
                            $"Package {assignment.PackageId} finished; returning tanker to aft orbit");
                        AiPlugin.Log?.LogInfo(
                            $"[AI] {__instance.getUIDAndName()}: package {assignment.PackageId} complete — returning tanker to aft orbit.");
                    }
                }
            }

            // Never pull an active tanker serving receivers away to daisy-chain refuel another tanker.
            if (__instance.IsTankerRefueling || __instance.TankerHasInbound)
                return;

            if (_lastPreBingoOrderTime.TryGetValue(uid, out double lastOrder) && (now - lastOrder) < PreBingoOrderCooldownSec)
                return;

            float maxFuelKg = __instance.Ap._maxFuel;
            float curFuelKg = __instance.Ap._currentFuelMass;
            float reserveKg = RefReserveFuelKg != null ? RefReserveFuelKg(__instance) : __instance.ReserveFuelKg;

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
        // 4. Promote spawned forward tanker launch tasks into active tracking
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Spawn), nameof(Spawn.onExit))]
        [HarmonyPostfix]
        private static void SpawnOnExitForwardTankerPostfix(Spawn __instance)
        {
            if (!AiPlugin.IsActive || _pendingForwardTankers.Count == 0 || __instance == null || RefSpawnFlightDeckTask == null)
                return;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(__instance);
            if (fdt?._ltp == null || !(fdt.Vehicle is Aircraft ac))
                return;

            for (int i = _pendingForwardTankers.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_pendingForwardTankers[i].Ltp, fdt._ltp))
                {
                    _forwardTankerAssignments[ac.UniqueID] = _pendingForwardTankers[i].Assignment;
                    _pendingForwardTankers.RemoveAt(i);
                    return;
                }
            }
        }

        // -----------------------------------------------------------------
        // 5. Auto-launch 1 aft AI CAP tanker without double-launching
        //    against AirOps dedicated forward strike tankers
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

            if (airbase._taskforce == Globals._playerTaskforce)
                return;

            FlightDeck deck = airbase._obp._flightDeck;
            if (deck.TotalVehiclesOnBoard() < 1)
                return;

            Taskforce tf = airbase._taskforce;
            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int activeStrikeOrCap = CountActiveStrikeOrCapAircraft(tf);
            if (activeStrikeOrCap == 0)
                return;

            // Keep 1 aft CAP tanker separate from AirOps forward strike tankers when 2+ tankers exist.
            int airborneAftTankers = CountAirborneFriendlyTankers(tf, excludeForwardAssigned: true);
            int pendingAftTankers = CountPendingTankerLaunchesInTaskforce(tf, excludeForwardPending: true);
            if (airborneAftTankers > 0 || pendingAftTankers > 0)
                return;

            // 1-tanker vs 2-tanker coordination: CreatePendingLaunchTask decrements vtob.Numbers/sq.Numbers
            // immediately, so TryFindBestTankerLoadout naturally returns false when no unqueued tanker remains.
            if (!TryFindBestTankerLoadout(deck, out VehicleTypeOnBoard vtob, out Loadout loadout, out Squadron squadron))
                return;

            if (!AiSupportAndStrikeMath.ShouldLaunchAiTanker(activeStrikeOrCap, airborneAftTankers, pendingAftTankers, true))
                return;

            GeoPosition orbitPos = ComputeAftOrbitPos(airbase, out float orbitBearingDeg, out float orbitRangeNm);
            var ltp = new LaunchTaskParameters
            {
                _missionType = FlightDeckTask.MissionType.None
            };
            ltp._waypoints.Add(orbitPos);

            PendingLaunchTask task = deck.createLaunchTask(vtob, loadout, squadron, squadron.Callsigns[0], ltp);
            if (task != null)
            {
                AiEfficiencyTelemetry.RecordOrderIssued(tf, airbase.UniqueID, now, isReplacementOrCancel: false);
                if (AiPlugin.Log != null)
                {
                    AiPlugin.Log.LogInfo(
                        $"[AI] {airbase.getUIDAndName()}: auto-launched aft tanker {vtob.DisplayName} ({loadout.Name}) to orbit {orbitBearingDeg:0} deg / {orbitRangeNm:0.0} nm.");
                }
            }
        }

        // -----------------------------------------------------------------
        // Cross-pillar coordination helpers for SPEAR.AirOps (internal, zero-GC)
        // -----------------------------------------------------------------
        internal static int CountAvailableCompatibleTankers(Taskforce tf, AerialRefuelingEquipment receiverEq = null)
        {
            if (tf == null)
                return 0;

            int total = CountAirborneCompatibleTankers(tf, receiverEq);
            total += CountDeckCompatibleTankersForList(tf._taskforceVessels, receiverEq);
            total += CountDeckCompatibleTankersForList(tf._taskforceLandUnits, receiverEq);
            return total;
        }

        internal static Aircraft FindBestAirborneCompatibleTanker(
            Taskforce tf,
            AerialRefuelingEquipment receiverEq,
            bool preferNonForward = false,
            int excludeTankerUid = 0)
        {
            if (tf?._taskforceAircraft == null)
                return null;

            Aircraft best = null;
            float bestUnclaimed = 0f;
            bool bestIsFree = false;
            List<ObjectBase> list = tf._taskforceAircraft;

            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Aircraft tanker) || tanker.IsDestroyed || !tanker._isInFlight || tanker._obp == null)
                    continue;
                if (excludeTankerUid > 0 && tanker.UniqueID == excludeTankerUid)
                    continue;

                AerialRefuelingEquipment tankerEq = tanker._obp._aerialRefuelingEquipment;
                if (tankerEq == null || !tankerEq.CanTanker)
                    continue;
                if (receiverEq != null && !AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                    continue;

                SupplySystem supply = SupplySystem.FindAerialRefuelSystem(tanker);
                float unclaimed = supply?.Budget != null ? supply.Budget.UnclaimedKg : 0f;
                if (unclaimed <= 0f)
                    continue;

                bool isFree = !_forwardTankerAssignments.ContainsKey(tanker.UniqueID);
                if (preferNonForward && !isFree && bestIsFree)
                    continue;

                if (best == null || (preferNonForward && isFree && !bestIsFree) || unclaimed > bestUnclaimed)
                {
                    best = tanker;
                    bestUnclaimed = unclaimed;
                    bestIsFree = isFree;
                }
            }
            return best;
        }

        internal static bool TryFindEmbarkedCompatibleTanker(
            Taskforce tf,
            AerialRefuelingEquipment receiverEq,
            out ObjectBase bestBase,
            out VehicleTypeOnBoard bestVtob,
            out Loadout bestLoadout,
            out Squadron bestSquadron)
        {
            bestBase = null;
            bestVtob = null;
            bestLoadout = null;
            bestSquadron = null;
            if (tf == null)
                return false;

            if (TryFindEmbarkedTankerInList(tf._taskforceVessels, receiverEq, ref bestBase, ref bestVtob, ref bestLoadout, ref bestSquadron))
                return true;
            return TryFindEmbarkedTankerInList(tf._taskforceLandUnits, receiverEq, ref bestBase, ref bestVtob, ref bestLoadout, ref bestSquadron);
        }

        internal static bool IsTankerAssignedForward(int tankerUid)
        {
            return tankerUid > 0 && _forwardTankerAssignments.ContainsKey(tankerUid);
        }

        internal static void RegisterPendingForwardTanker(
            LaunchTaskParameters ltp,
            int packageId,
            int homeAirbaseUid,
            bool isLoneTanker,
            GeoPosition aftOrbitPos)
        {
            if (ltp == null || packageId <= 0)
                return;

            var assignment = new ForwardTankerAssignment
            {
                PackageId = packageId,
                HomeAirbaseUid = homeAirbaseUid,
                IsLoneTanker = isLoneTanker,
                AftOrbitPos = aftOrbitPos,
                HasAftOrbitPos = true
            };

            for (int i = 0; i < _pendingForwardTankers.Count; i++)
            {
                if (ReferenceEquals(_pendingForwardTankers[i].Ltp, ltp))
                {
                    _pendingForwardTankers[i] = new PendingForwardTankerEntry { Ltp = ltp, Assignment = assignment };
                    return;
                }
            }
            _pendingForwardTankers.Add(new PendingForwardTankerEntry { Ltp = ltp, Assignment = assignment });
        }

        internal static void RegisterActiveForwardTanker(
            int tankerUid,
            int packageId,
            int homeAirbaseUid,
            bool isLoneTanker,
            GeoPosition aftOrbitPos)
        {
            if (tankerUid <= 0 || packageId <= 0)
                return;

            _forwardTankerAssignments[tankerUid] = new ForwardTankerAssignment
            {
                PackageId = packageId,
                HomeAirbaseUid = homeAirbaseUid,
                IsLoneTanker = isLoneTanker,
                AftOrbitPos = aftOrbitPos,
                HasAftOrbitPos = true
            };
        }

        internal static bool IsAnyFriendlyCapOrRecoveryNearJoker(Taskforce tf)
        {
            if (tf?._taskforceAircraft == null)
                return false;

            List<ObjectBase> list = tf._taskforceAircraft;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac._unlimitedFuel || ac.Ap == null)
                    continue;
                if (ac._obp?._aerialRefuelingEquipment == null || !ac._obp._aerialRefuelingEquipment.CanReceive)
                    continue;

                bool isCap = ac.FormationStation != null &&
                             (ac.FormationStation.Role == StationRole.CAP || ac.FormationStation.Role == StationRole.Intercept);
                Order order = ac.CurrentOrder.Value;
                bool isRecovering = ac.isLanding || ac.ActiveRefuelTask != null ||
                                    (order != null && (order.OrderType == Order.Type.ReturnToBase || order.OrderType == Order.Type.Land));
                bool isBingoState = ac.StateMachine?.CurrentState is BingoFuel;

                if (!isCap && !isRecovering && !isBingoState)
                    continue;
                if (isBingoState)
                    return true;

                float maxFuelKg = ac.Ap._maxFuel;
                float curFuelKg = ac.Ap._currentFuelMass;
                float reserveKg = RefReserveFuelKg != null ? RefReserveFuelKg(ac) : ac.ReserveFuelKg;

                if (reserveKg > 0f && curFuelKg <= reserveKg * 1.25f)
                    return true;

                if (AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(
                    curFuelKg, reserveKg, maxFuelKg,
                    isInFlight: true,
                    isUnlimitedFuel: false,
                    isPlayerObject: false,
                    isEvading: false,
                    isRefueling: false,
                    hasCompatibleTanker: true))
                {
                    return true;
                }
            }
            return false;
        }

        internal static GeoPosition ComputeAftOrbitPos(ObjectBase airbase)
        {
            return ComputeAftOrbitPos(airbase, out _, out _);
        }

        internal static GeoPosition ComputeAftOrbitPos(ObjectBase airbase, out float orbitBearingDeg, out float orbitRangeNm)
        {
            FlightDeck deck = airbase?._obp?._flightDeck;
            float threatBearing = deck != null ? deck._threatBearing : 361f;
            float capRadiusNm = deck != null ? deck._currentCAPRadius / UnityPerNmi : 60f;
            AiSupportAndStrikeMath.ComputeTankerOrbitOffsetNm(threatBearing, capRadiusNm, out orbitBearingDeg, out orbitRangeNm);

            GeoPosition orbitPos = airbase != null
                ? airbase._geoPosition.GeoOffsetByDistanceOnHeading(orbitRangeNm, orbitBearingDeg)
                : GeoPosition.zero;
            if (airbase?._taskforce != null && airbase._taskforce != Globals._playerTaskforce)
            {
                orbitPos = SPEAR.AirOps.Patches.AirOpsFlightProfilePatch.ProjectPointOutsideKnownSamBubbles(
                    airbase._taskforce, orbitPos, airbase._geoPosition, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
            }
            orbitPos._height = TankerOrbitAltFt * FeetToUnityY;
            return orbitPos;
        }

        internal static bool TryRelocateTankerOrbit(Aircraft tanker, GeoPosition orbitPos)
        {
            if (tanker == null || tanker.IsDestroyed || !tanker._isInFlight)
                return false;
            if (tanker.IsPlayerObject || tanker._playerCommandOverride || tanker.isLanding)
                return false;
            if (tanker.IsTankerRefueling || tanker.TankerHasInbound)
                return false;

            IState curState = tanker.StateMachine?.CurrentState;
            if (curState is AdvancedMissileEvasion || curState is BingoFuel || curState is AircraftStates.ReturnToBase)
                return false;

            Order order = tanker.CurrentOrder.Value;
            if (order != null && (order.OrderType == Order.Type.ReturnToBase ||
                                  order.OrderType == Order.Type.Land ||
                                  order.OrderType == Order.Type.Refuel))
            {
                return false;
            }

            if (tanker.CommandPosition.HasValue &&
                (tanker.CommandPosition.Value.GetDistance(orbitPos) / UnityPerNmi) <= RelocateEpsilonNm)
            {
                return true;
            }

            if (!SPEAR.AirOps.Patches.AirOpsFlightProfilePatch.TryApplyThreatDetourWaypoints(
                tanker, tanker._taskforce, orbitPos,
                "WP_Tanker_Detour", "WP_Tanker_Orbit", (float)orbitPos._height,
                allowGoalInsideBubble: false, AirOpsThreatRoutingMath.DefaultThreatMarginNm))
            {
                tanker.RemoveWaypoints();
                tanker.setWaypointTask(orbitPos, "WP_Tanker_Orbit");
            }
            AiEfficiencyTelemetry.RecordOrderIssued(
                tanker._taskforce, tanker.UniqueID, GameTime.missionElapsedTime, isReplacementOrCancel: false);
            return true;
        }

        internal static bool TryRecallTankerToAftOrbit(
            Aircraft tanker,
            ObjectBase homeAirbase,
            GeoPosition fallbackAftOrbitPos,
            bool hasFallbackAftOrbit)
        {
            if (tanker == null || tanker.IsDestroyed || !tanker._isInFlight)
                return false;

            GeoPosition aftPos;
            if (homeAirbase != null && !homeAirbase.IsDestroyed && homeAirbase._obp?._flightDeck != null)
                aftPos = ComputeAftOrbitPos(homeAirbase);
            else if (hasFallbackAftOrbit)
                aftPos = fallbackAftOrbitPos;
            else
                return false;

            return TryRelocateTankerOrbit(tanker, aftPos);
        }

        // -----------------------------------------------------------------
        // Private helpers (zero-GC)
        // -----------------------------------------------------------------
        private static bool IsPackageActiveInTaskforce(Taskforce tf, int packageId)
        {
            if (tf?._airStrikes == null || packageId <= 0)
                return false;

            for (int i = 0; i < tf._airStrikes.Count; i++)
            {
                AirStrike s = tf._airStrikes[i];
                if (s == null || s._isFinished || s._retreating)
                    continue;
                if (AirOpsRuntimeState.TryGetPackageForStrike(s, out AtoPackageState pkg) &&
                    pkg != null && pkg.PackageId == packageId)
                {
                    return true;
                }
            }
            return false;
        }

        private static ObjectBase FindUnitByUidInTaskforce(Taskforce tf, int uid)
        {
            if (tf == null || uid <= 0)
                return null;
            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                {
                    ObjectBase v = tf._taskforceVessels[i];
                    if (v != null && v.UniqueID == uid)
                        return v;
                }
            }
            if (tf._taskforceLandUnits != null)
            {
                for (int i = 0; i < tf._taskforceLandUnits.Count; i++)
                {
                    ObjectBase lu = tf._taskforceLandUnits[i];
                    if (lu != null && lu.UniqueID == uid)
                        return lu;
                }
            }
            return null;
        }

        private static bool IsLtpTrackedAsForwardPending(LaunchTaskParameters ltp)
        {
            if (ltp == null || _pendingForwardTankers.Count == 0)
                return false;

            for (int i = 0; i < _pendingForwardTankers.Count; i++)
            {
                if (ReferenceEquals(_pendingForwardTankers[i].Ltp, ltp))
                    return true;
            }
            return false;
        }

        private static void EnforceActiveTankerWeaponDiscipline(Aircraft ac)
        {
            if (ac._taskforce == null || ac._taskforce == Globals._playerTaskforce || ac.IsPlayerObject || ac._playerCommandOverride)
                return;

            SupplySystem refuelSys = SupplySystem.FindAerialRefuelSystem(ac);
            if (refuelSys == null)
                return;

            bool isActiveTanker = ac.IsTankerRefueling ||
                                  (refuelSys.Budget != null && (refuelSys.Budget.HasClaims || refuelSys.Budget.UnclaimedKg > 0f)) ||
                                  ac.HasRole(ObjectBaseParameters.UnitRoles.Tanker);
            if (!isActiveTanker)
                return;

            if (ac._weaponStatus != ObjectBase.WeaponStatus.Hold)
                ac.SetWeaponStatus(ObjectBase.WeaponStatus.Hold);

            float selfDefMaxSq = (TankerSelfDefenseRangeNm * UnityPerNmi) * (TankerSelfDefenseRangeNm * UnityPerNmi);
            Vector3 myPos = ac.transform.position;

            if (ac._ai != null && ac._ai._objectToDestroy != null)
            {
                ObjectBase tgt = ac._ai._objectToDestroy;
                if (tgt.IsDestroyed || (tgt.transform.position - myPos).sqrMagnitude > selfDefMaxSq)
                {
                    ac._ai._objectToDestroy = null;
                    if (ac.CurrentOrder.Value != null &&
                        ac.CurrentOrder.Value.OrderType == Order.Type.Attack)
                    {
                        ac.CurrentOrder.Value = null;
                    }
                }
            }

            if (ac._currentEngageTasks != null && ac._currentEngageTasks.Count > 0)
            {
                for (int i = ac._currentEngageTasks.Count - 1; i >= 0; i--)
                {
                    EngageTask task = ac._currentEngageTasks[i];
                    if (task == null || !task._isAutoAttack)
                        continue;
                    ObjectBase tgt = task._targetObject;
                    if (tgt == null || tgt.IsDestroyed || (tgt.transform.position - myPos).sqrMagnitude > selfDefMaxSq)
                        ac._currentEngageTasks.RemoveAt(i);
                }
            }
        }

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

        private static int CountAirborneFriendlyTankers(Taskforce tf, bool excludeForwardAssigned)
        {
            if (tf._taskforceAircraft == null)
                return 0;

            int count = 0;
            for (int i = 0; i < tf._taskforceAircraft.Count; i++)
            {
                if (!(tf._taskforceAircraft[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight)
                    continue;
                if (excludeForwardAssigned && _forwardTankerAssignments.ContainsKey(ac.UniqueID))
                    continue;
                if (ac._obp?._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanTanker &&
                    SupplySystem.FindAerialRefuelSystem(ac) != null)
                {
                    count++;
                }
            }
            return count;
        }

        private static int CountAirborneCompatibleTankers(Taskforce tf, AerialRefuelingEquipment receiverEq)
        {
            if (tf._taskforceAircraft == null)
                return 0;

            int count = 0;
            for (int i = 0; i < tf._taskforceAircraft.Count; i++)
            {
                if (!(tf._taskforceAircraft[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight)
                    continue;
                AerialRefuelingEquipment tankerEq = ac._obp?._aerialRefuelingEquipment;
                if (tankerEq == null || !tankerEq.CanTanker)
                    continue;
                if (receiverEq != null && !AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                    continue;
                SupplySystem supply = SupplySystem.FindAerialRefuelSystem(ac);
                if (supply?.Budget != null && supply.Budget.UnclaimedKg > 0f)
                    count++;
            }
            return count;
        }

        private static int CountDeckCompatibleTankersForList(List<ObjectBase> bases, AerialRefuelingEquipment receiverEq)
        {
            if (bases == null)
                return 0;

            int total = 0;
            for (int i = 0; i < bases.Count; i++)
            {
                ObjectBase ab = bases[i];
                if (ab == null || ab.IsDestroyed || ab._obp?._flightDeck == null)
                    continue;
                FlightDeck deck = ab._obp._flightDeck;
                if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing)
                    continue;

                // CreatePendingLaunchTask decrements vtob.Numbers immediately, so unqueued embarked and pending are disjoint.
                int embarked = CountEmbarkedCompatibleTankersOnBase(ab, receiverEq);
                int pending = CountPendingTankerLaunchesOnDeck(deck, receiverEq, excludeForwardPending: false);
                total += embarked + pending;
            }
            return total;
        }

        private static int CountPendingTankerLaunchesInTaskforce(Taskforce tf, bool excludeForwardPending)
        {
            if (tf == null)
                return 0;

            int total = 0;
            total += CountPendingTankersInBaseList(tf._taskforceVessels, excludeForwardPending);
            total += CountPendingTankersInBaseList(tf._taskforceLandUnits, excludeForwardPending);
            return total;
        }

        private static int CountPendingTankersInBaseList(List<ObjectBase> bases, bool excludeForwardPending)
        {
            if (bases == null)
                return 0;

            int total = 0;
            for (int i = 0; i < bases.Count; i++)
            {
                FlightDeck deck = bases[i]?._obp?._flightDeck;
                if (deck != null)
                    total += CountPendingTankerLaunchesOnDeck(deck, receiverEq: null, excludeForwardPending);
            }
            return total;
        }

        private static int CountPendingTankerLaunchesOnDeck(
            FlightDeck deck,
            AerialRefuelingEquipment receiverEq,
            bool excludeForwardPending)
        {
            if (deck == null)
                return 0;

            return CountPendingTankerLaunchesInList(deck.FlightDeckTasks, receiverEq, excludeForwardPending) +
                   CountPendingTankerLaunchesInList(deck._flightDeckTasksToAdd, receiverEq, excludeForwardPending);
        }

        private static int CountPendingTankerLaunchesInList(
            IList<FlightDeckTask> tasks,
            AerialRefuelingEquipment receiverEq,
            bool excludeForwardPending)
        {
            if (tasks == null)
                return 0;

            int count = 0;
            for (int i = 0; i < tasks.Count; i++)
            {
                FlightDeckTask task = tasks[i];
                if (task == null || task._isCancelled || task._isRTB || task.VehicleType == null)
                    continue;
                if (excludeForwardPending && IsLtpTrackedAsForwardPending(task._ltp))
                    continue;

                int li = task is PendingLaunchTask plt ? plt._loadoutIndex : (task._ltp != null ? task._ltp._loadoutIndex : -1);
                string loadoutName = (li >= 0 && task.VehicleType.Loadouts != null && li < task.VehicleType.Loadouts.Count)
                    ? task.VehicleType.Loadouts[li]?.Name ?? string.Empty
                    : string.Empty;

                bool isTankerTask = (task.VehicleType._unitRoles != null &&
                                     task.VehicleType._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker)) ||
                                    (!string.IsNullOrEmpty(loadoutName) &&
                                     AerialRefuelingCapability.ForAircraft(task.VehicleType._fileName, loadoutName).CanTank);
                if (!isTankerTask)
                    continue;

                if (receiverEq != null)
                {
                    IniHandler tankerIni = (li >= 0 && task.VehicleType.Loadouts != null && li < task.VehicleType.Loadouts.Count)
                        ? (task.VehicleType.Loadouts[li]?.OwnerIni ?? Utils.GetSOP("aircraft", task.VehicleType._fileName)?._ini)
                        : Utils.GetSOP("aircraft", task.VehicleType._fileName)?._ini;
                    if (tankerIni == null)
                        continue;
                    AerialRefuelingEquipment tankerEq = AerialRefuelingEquipment.LoadFromIni(tankerIni, loadoutName);
                    if (tankerEq == null || !tankerEq.CanTanker ||
                        !AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                    {
                        continue;
                    }
                }

                count += task is PendingLaunchTask pendingTask ? Mathf.Max(1, pendingTask.LaunchCount) : 1;
            }
            return count;
        }

        private static int CountEmbarkedCompatibleTankersOnBase(ObjectBase airbase, AerialRefuelingEquipment receiverEq)
        {
            FlightDeck deck = airbase?._obp?._flightDeck;
            if (deck?._vehiclesOnBoard == null)
                return 0;

            int count = 0;
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;

                int sqNumbers = 0;
                if (vtob.Squadrons != null)
                {
                    for (int s = 0; s < vtob.Squadrons.Count; s++)
                    {
                        Squadron sq = vtob.Squadrons[s];
                        if (sq != null && sq.Numbers > 0 && sq.Callsigns != null && sq.Callsigns.Count > 0)
                            sqNumbers += sq.Numbers;
                    }
                }
                if (sqNumbers < 1)
                    continue;

                int loadoutAvail = 0;
                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1)
                        continue;
                    if (!AerialRefuelingCapability.ForAircraft(vtob._fileName, ld.Name).CanTank)
                        continue;

                    if (receiverEq != null)
                    {
                        IniHandler tankerIni = ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                        if (tankerIni == null)
                            continue;
                        AerialRefuelingEquipment tankerEq = AerialRefuelingEquipment.LoadFromIni(tankerIni, ld.Name);
                        if (tankerEq == null || !tankerEq.CanTanker ||
                            !AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                        {
                            continue;
                        }
                    }

                    loadoutAvail += ld.Available.Value;
                }

                if (loadoutAvail > 0)
                    count += Mathf.Min(vtob.Numbers, Mathf.Min(sqNumbers, loadoutAvail));
            }
            return count;
        }

        private static bool HasAnyCriticalLowFuelAirborne(Taskforce tf)
        {
            if (tf?._taskforceAircraft == null)
                return false;

            for (int i = 0; i < tf._taskforceAircraft.Count; i++)
            {
                if (!(tf._taskforceAircraft[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac.Ap == null)
                    continue;

                if (ac.StateMachine?.CurrentState is BingoFuel)
                    return true;

                float reserveKg = RefReserveFuelKg != null ? RefReserveFuelKg(ac) : ac.ReserveFuelKg;
                if (reserveKg > 0f && ac.Ap._currentFuelMass <= reserveKg * 1.15f)
                    return true;
            }
            return false;
        }

        private static bool TryFindEmbarkedTankerInList(
            List<ObjectBase> bases,
            AerialRefuelingEquipment receiverEq,
            ref ObjectBase bestBase,
            ref VehicleTypeOnBoard bestVtob,
            ref Loadout bestLoadout,
            ref Squadron bestSquadron)
        {
            if (bases == null)
                return false;

            bool checkedCriticalFuel = false;
            bool anyCriticalLowFuel = false;

            for (int i = 0; i < bases.Count; i++)
            {
                ObjectBase ab = bases[i];
                if (ab == null || ab.IsDestroyed || ab._obp?._flightDeck == null)
                    continue;
                FlightDeck deck = ab._obp._flightDeck;
                if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing || deck._vehiclesOnBoard == null)
                    continue;

                bool bestDedicated = false;
                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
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
                    if (!isDedicated && AirOpsPlugin.IsActive)
                    {
                        if (!checkedCriticalFuel)
                        {
                            checkedCriticalFuel = true;
                            anyCriticalLowFuel = HasAnyCriticalLowFuelAirborne(ab._taskforce);
                        }
                        if (!AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(ab._taskforce, deck, vtob, anyCriticalLowFuel))
                            continue;
                    }

                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1)
                            continue;
                        if (!AerialRefuelingCapability.ForAircraft(vtob._fileName, ld.Name).CanTank)
                            continue;

                        if (receiverEq != null)
                        {
                            IniHandler tankerIni = ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                            if (tankerIni == null)
                                continue;
                            AerialRefuelingEquipment tankerEq = AerialRefuelingEquipment.LoadFromIni(tankerIni, ld.Name);
                            if (tankerEq == null || !tankerEq.CanTanker ||
                                !AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                            {
                                continue;
                            }
                        }

                        if (bestVtob == null || (isDedicated && !bestDedicated))
                        {
                            bestBase = ab;
                            bestVtob = vtob;
                            bestLoadout = ld;
                            bestSquadron = sq;
                            bestDedicated = isDedicated;
                            if (isDedicated)
                                return true;
                        }
                    }
                }
            }
            return bestVtob != null;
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
                if (!isDedicated && AirOpsPlugin.IsActive)
                {
                    Taskforce tf = deck._baseObject?._taskforce;
                    bool anyCriticalLowFuel = HasAnyCriticalLowFuelAirborne(tf);
                    if (!AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(tf, deck, vtob, anyCriticalLowFuel))
                        continue;
                }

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
