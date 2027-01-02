#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Fixes vanilla FlightDeckTask _launchCount miscounting globally (both AI and player),
    /// enforces Alert-5 reserve quotas and replenishment timers on AI airbases, removes
    /// MaintainAirDefence target/seeker FoW peeks, scales CAP in even 2-ship sections,
    /// launches 2-ship CAP/Intercept sections, and pairs wingmen cleanly onto carrier stations.
    /// </summary>
    [HarmonyPatch]
    internal static class CapAndAlertPatch
    {
        private const float PairLateralOffsetNm = 0.75f;
        private const float FeetToUnityY = 0.00453571f;
        private const float CloseThreatRadiusUnity = 826.78485f; // ~30 nmi

        private static readonly float[] CapSpreadOffsetsDeg = { 0f, 35f, -35f, 70f, -70f, 110f, -110f };

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<Spawn, FlightDeckTask> RefSpawnFlightDeckTask =
            CreateFieldRef<Spawn, FlightDeckTask>("_flightDeckTask");
        private static readonly AccessTools.FieldRef<Spawn, ObjectBase> RefSpawnAirbase =
            CreateFieldRef<Spawn, ObjectBase>("_airbase");
        private static readonly MethodInfo MiDirectedAirSkip =
            AccessTools.Method(typeof(AI), "DirectedAirSkip", new[] { typeof(ObjectBase) });
        private static readonly Func<AI, ObjectBase, bool> DelDirectedAirSkip =
            MiDirectedAirSkip != null ? AccessTools.MethodDelegate<Func<AI, ObjectBase, bool>>(MiDirectedAirSkip) : null;

        private static bool IsDirectedAirSkip(AI ai, ObjectBase target)
        {
            if (ai == null || target == null || DelDirectedAirSkip == null)
                return false;
            return DelDirectedAirSkip(ai, target);
        }

        private static readonly List<ObjectBase> _scratchRtb = new List<ObjectBase>(16);
        private static readonly List<ObjectBase> _scratchAirThreats = new List<ObjectBase>(16);
        private static readonly List<ObjectBase> _scratchMissileThreats = new List<ObjectBase>(16);
        private static readonly Dictionary<int, double> _capEscalationFirstSeen = new Dictionary<int, double>(16);
        private static readonly Dictionary<int, double> _capReduceFirstSeen = new Dictionary<int, double>(16);
        private static double _lastCapClock = -1.0;

        private static int _requestedCapLaunchCount = 1;
        private static int _requestedInterceptLaunchCount = 1;
        private static int _lastCapOrInterceptTaskLaunchedCount;

        internal static void Reset()
        {
            _capEscalationFirstSeen.Clear();
            _capReduceFirstSeen.Clear();
            _lastCapClock = -1.0;
            _requestedCapLaunchCount = 1;
            _requestedInterceptLaunchCount = 1;
            _lastCapOrInterceptTaskLaunchedCount = 0;
        }

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        /// <summary>
        /// Direct C# helper used by SPEAR.AI escorts to respect Alert-5 reserves before Wave 1B handoff.
        /// </summary>
        public static int GetAvailableRoutineFighters(ObjectBase airbase)
        {
            if (!AirOpsPlugin.IsActive || airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null)
                return int.MaxValue;
            if (airbase._taskforce == Globals._playerTaskforce)
                return int.MaxValue;

            double now = GameTime.missionElapsedTime;
            FlightDeck deck = airbase._obp._flightDeck;
            CountFighterInventory(airbase, deck, out int totalFighters, out int deckFighters, out _);
            int effectiveTotal = GetEffectiveAlert5TotalFighters(airbase, totalFighters, deckFighters, out bool coveredByOther);
            AirbaseAirOpsState state = AirOpsRuntimeState.GetOrCreateAirbaseState(airbase, now);
            AirOpsRuntimeState.TickAlert5Replenishment(state, now, coveredByOther ? 0 : effectiveTotal, deckFighters);
            return AirOpsCapAndAlertMath.ComputeAvailableForRoutine(deckFighters, state.ReadyAlert5Count);
        }

        /// <summary>
        /// Resolves the covering umbrella base within 50 nmi (CVN/CVL/CVS/Airfield with BVR
        /// fighters beats LHA/LHD). Fails over immediately if covering deck closes, sinks,
        /// or moves > 50 nmi away. CAP stations stay anchored on the covering base.
        /// </summary>
        internal static bool TryFindCoveringUmbrellaBase(
            ObjectBase airbase,
            out ObjectBase coveringBase,
            out int pooledUmbrellaFighters)
        {
            coveringBase = airbase;
            pooledUmbrellaFighters = 0;
            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null)
                return false;

            Taskforce tf = airbase._taskforce;
            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            int bestScore = int.MinValue;
            ObjectBase bestBase = null;
            int totalPooled = 0;
            int memberCount = 0;

            EvaluateUmbrellaCandidatesInList(tf._taskforceVessels, airbase, isDark, ref bestBase, ref bestScore, ref totalPooled, ref memberCount);
            EvaluateUmbrellaCandidatesInList(tf._taskforceLandUnits, airbase, isDark, ref bestBase, ref bestScore, ref totalPooled, ref memberCount);

            if (bestBase == null)
                return false;

            coveringBase = bestBase;
            pooledUmbrellaFighters = totalPooled;
            string summary = ReferenceEquals(bestBase, airbase)
                ? $"covering({memberCount} base(s), pool={totalPooled})"
                : $"covered_by:{bestBase.DisplayNameShort ?? bestBase.name}(pool={totalPooled})";
            AirOpsRuntimeState.SetUmbrellaSummary(airbase.UniqueID, summary);
            return true;
        }

        private static void EvaluateUmbrellaCandidatesInList(
            List<ObjectBase> list,
            ObjectBase anchorBase,
            bool isDark,
            ref ObjectBase bestBase,
            ref int bestScore,
            ref int totalPooled,
            ref int memberCount)
        {
            if (list == null)
                return;

            Vector3 anchorPos = anchorBase.transform.position;
            for (int i = 0; i < list.Count; i++)
            {
                ObjectBase cand = list[i];
                if (cand == null || cand.IsDestroyed || cand._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = cand._obp._flightDeck;
                if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing)
                    continue;

                float distNm = Vector3.Distance(anchorPos, cand.transform.position) * AirOpsReachMath.NmiPerUnity;
                if (!AirWingAllocatorMath.IsWithinCapUmbrella(distNm))
                    continue;

                CountFighterInventory(cand, deck, out int totalFighters, out int deckFighters, out _);
                if (totalFighters <= 0)
                    continue;

                totalPooled += totalFighters;
                memberCount++;

                bool isAmphib = cand.HasRole(ObjectBaseParameters.UnitRoles.Landing) &&
                                !cand.HasRole(ObjectBaseParameters.UnitRoles.Carrier) &&
                                !cand.HasRole(ObjectBaseParameters.UnitRoles.CVL) &&
                                !cand.HasRole(ObjectBaseParameters.UnitRoles.CVS);
                bool hasBvr = DeckHasBvrFighter(deck, isDark);
                bool canCover = deckFighters >= 2 || totalFighters >= 2;
                int score = (canCover ? 10000 : 0) +
                            (!isAmphib ? 2000 : 0) +
                            (hasBvr ? 1000 : 0) +
                            Mathf.Clamp(totalFighters, 0, 200);

                if (bestBase == null || score > bestScore ||
                    (score == bestScore && cand.UniqueID < bestBase.UniqueID))
                {
                    bestBase = cand;
                    bestScore = score;
                }
            }
        }

        private static bool DeckHasBvrFighter(FlightDeck deck, bool isDark)
        {
            if (deck?._vehiclesOnBoard == null)
                return false;

            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;
                if (!IsFighterCapEligible(vtob, ObjectBaseParameters.UnitRoles.None))
                    continue;

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1 || !ld._loadoutCapabilities.HasAAM)
                        continue;
                    if (!AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(true, ld.Name, allowMultiRoleFallback: true))
                        continue;
                    if (isDark && !IsNightCapableFit(vtob, ld))
                        continue;

                    float maxAamNm = ld._loadoutCapabilities._totalAAMRange * AirOpsReachMath.NmiPerUnity;
                    if (ld._loadoutCapabilities._hasMRAAM || ld._loadoutCapabilities._hasLRAAM ||
                        maxAamNm >= AirWingAllocatorMath.BvrEscortMinRangeNm)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        internal static int GetEffectiveLocalAlert5Quota(ObjectBase airbase, int localTotalFighters, int localDeckFighters)
        {
            int effectiveTotal = GetEffectiveAlert5TotalFighters(airbase, localTotalFighters, localDeckFighters, out bool coveredByOther);
            if (coveredByOther)
                return 0;

            return AirOpsCapAndAlertMath.ComputeAlert5Quota(effectiveTotal, localDeckFighters);
        }

        private static int GetEffectiveAlert5TotalFighters(
            ObjectBase airbase,
            int localTotalFighters,
            int localDeckFighters,
            out bool coveredByOther)
        {
            coveredByOther = false;
            if (!TryFindCoveringUmbrellaBase(airbase, out ObjectBase coveringBase, out int pooledFighters) || coveringBase == null)
                return localTotalFighters;

            if (ReferenceEquals(coveringBase, airbase))
                return pooledFighters > localTotalFighters ? pooledFighters : localTotalFighters;

            // Covered by a different operational base within 50 nmi that has ready fighters.
            FlightDeck covDeck = coveringBase._obp?._flightDeck;
            if (covDeck != null)
            {
                CountFighterInventory(coveringBase, covDeck, out int covTotal, out int covDeckFighters, out _);
                if (covDeckFighters >= 2 || covTotal >= 4)
                {
                    coveredByOther = true;
                    return 0;
                }
            }

            return localTotalFighters;
        }

        internal static bool TrySelectBestCapLoadoutForReservation(
            FlightDeck deck,
            bool isDark,
            out VehicleTypeOnBoard vtob,
            out Loadout loadout)
        {
            if (TrySelectBestFighterLoadout(deck, ObjectBaseParameters.UnitRoles.Fighter, isDark, requirePureAam: true, out vtob, out loadout, out _))
                return true;
            return TrySelectBestFighterLoadout(deck, ObjectBaseParameters.UnitRoles.Fighter, isDark, requirePureAam: false, out vtob, out loadout, out _);
        }

        // -----------------------------------------------------------------
        // 1. AI.CheckCAPLaunch (global _launchCount fix + AI threat-driven even scaling)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "CheckCAPLaunch")]
        [HarmonyPrefix]
        private static bool CheckCAPLaunchPrefix(AI __instance, ref int __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase airbase = RefAiBaseObject(__instance);
            if (airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null || airbase._taskforce == null)
                return true;

            FlightDeck deck = airbase._obp._flightDeck;
            bool isPlayer = airbase._taskforce == Globals._playerTaskforce;
            double now = GameTime.missionElapsedTime;

            int hostileAir = 0;
            int inboundMissiles = 0;
            bool hasCloseHostileAir = false;
            float emergencyRadius = deck._defenceZoneRadius > CloseThreatRadiusUnity
                ? deck._defenceZoneRadius
                : CloseThreatRadiusUnity;
            float emergencyRadiusSq = emergencyRadius * emergencyRadius;
            Vector3 basePos = airbase.transform.position;
            PlottingTable table = airbase._taskforce.PlottingTable;
            if (table?.LocalVehicles != null)
            {
                foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
                {
                    ObjectBase key = kv.Key;
                    Vehicle track = kv.Value;
                    if (key == null || key.IsDestroyed || track == null || track.IsDormant.Value)
                        continue;

                    if (key._type == ObjectBase.ObjectType.Aircraft || key._type == ObjectBase.ObjectType.Helicopter)
                    {
                        if (airbase._taskforce.RelationshipTo(key._taskforce) == RelationsState.Hostile &&
                            !IsNonRaiderAirContact(key, track))
                        {
                            hostileAir++;
                            if (!isPlayer && track.KnownUnityPosition.HasValue &&
                                (track.KnownUnityPosition.Value - basePos).sqrMagnitude <= emergencyRadiusSq)
                            {
                                hasCloseHostileAir = true;
                            }
                        }
                    }
                    else if (key is Missile m && m._taskforce != airbase._taskforce && m._ap != null &&
                             (m._ap._targetType == Ammunition.Target.ASuW || m._ap._secondaryTargetType == Ammunition.Target.ASuW))
                    {
                        inboundMissiles++;
                    }
                }
            }

            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            int currentCap = 0;
            _scratchRtb.Clear();

            if (airbase.Formation?.Stations != null)
            {
                for (int i = 0; i < airbase.Formation.Stations.Count; i++)
                {
                    Station st = airbase.Formation.Stations[i];
                    if (st == null || st.Role != StationRole.CAP || st.UnitObject == null || st.UnitObject.IsDestroyed)
                        continue;

                    if (isDark && !SensorUtils.HasNightCapableSensors(st.UnitObject, airTargets: true))
                    {
                        Order order = st.UnitObject.CurrentOrder.Value;
                        if (order == null || order.OrderType != Order.Type.ReturnToBase)
                            _scratchRtb.Add(st.UnitObject);
                    }
                    else
                    {
                        currentCap++;
                    }
                }
            }

            for (int i = 0; i < _scratchRtb.Count; i++)
                _scratchRtb[i].setOrder(Order.Type.ReturnToBase, airbase, displayOrderText: true);
            _scratchRtb.Clear();

            // Global _launchCount fix: count PendingLaunchTask.LaunchCount instead of 1 per task,
            // and never double-count a spawned LaunchTask whose aircraft is already in Formation.Stations.
            currentCap += CountPendingTasksForMission(airbase, deck, FlightDeckTask.MissionType.CAP);

            int desiredCap;
            if (isPlayer)
            {
                desiredCap = Mathf.Clamp(hostileAir + inboundMissiles, 2, Mathf.Max(2, hostileAir * 2));
                if (currentCap < desiredCap && !airbase.FlightDeckLaunchCAP(ObjectBaseParameters.UnitRoles.Fighter))
                    airbase.FlightDeckLaunchCAP();
                __result = currentCap;
                return false;
            }

            if (now < _lastCapClock)
            {
                _capEscalationFirstSeen.Clear();
                _capReduceFirstSeen.Clear();
            }
            _lastCapClock = now;

            CountFighterInventory(airbase, deck, out int totalFighters, out int deckFighters, out int airborneFighters);
            int effectiveAlertTotal = GetEffectiveAlert5TotalFighters(airbase, totalFighters, deckFighters, out bool coveredByOtherBase);
            AirbaseAirOpsState state = AirOpsRuntimeState.GetOrCreateAirbaseState(airbase, now);
            AirOpsRuntimeState.TickAlert5Replenishment(state, now, coveredByOtherBase ? 0 : effectiveAlertTotal, deckFighters);
            bool hasBaseline = state.LastCapPostureUpdateTime >= 0.0;
            if (!hasBaseline)
            {
                _capEscalationFirstSeen.Remove(airbase.UniqueID);
                _capReduceFirstSeen.Remove(airbase.UniqueID);
            }

            // If covered by a CVN umbrella within 50 nmi, skip launching redundant local peacetime CAP
            // on the LHA/sibling so its Harriers stay freed for ground-pound/beachhead doctrine.
            if (coveredByOtherBase && inboundMissiles == 0 && !hasCloseHostileAir)
            {
                __result = currentCap;
                return false;
            }

            int sustainableNonAlert5 = Mathf.Max(0, totalFighters - state.Alert5Quota);
            int basePeacetime = totalFighters >= 12 ? 4 : 2;
            bool deckHasNightFighter = !isDark || HasNightCapableFighterOnDeck(deck);

            int targetDesiredCap = AirOpsCapAndAlertMath.ComputeDesiredCap(
                hostileAir, inboundMissiles, sustainableNonAlert5, deckHasNightFighter, basePeacetime);

            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            bool hasInboundMissile = inboundMissiles > 0;
            int previousDesiredCap = state.DesiredCapCount;
            string actorName = airbase.DisplayNameShort ?? airbase.name;

            double incFirstSeen = -1.0;
            double redFirstSeen = -1.0;
            if (hasBaseline && targetDesiredCap > previousDesiredCap)
            {
                _capReduceFirstSeen.Remove(airbase.UniqueID);
                if (!_capEscalationFirstSeen.TryGetValue(airbase.UniqueID, out incFirstSeen))
                {
                    incFirstSeen = now;
                    _capEscalationFirstSeen[airbase.UniqueID] = incFirstSeen;
                }
            }
            else if (hasBaseline && targetDesiredCap < previousDesiredCap)
            {
                _capEscalationFirstSeen.Remove(airbase.UniqueID);
                if (!_capReduceFirstSeen.TryGetValue(airbase.UniqueID, out redFirstSeen))
                {
                    redFirstSeen = now;
                    _capReduceFirstSeen[airbase.UniqueID] = redFirstSeen;
                }
            }
            else
            {
                _capEscalationFirstSeen.Remove(airbase.UniqueID);
                _capReduceFirstSeen.Remove(airbase.UniqueID);
            }

            CapPostureAction capAction = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
                hasBaseline,
                previousDesiredCap,
                targetDesiredCap,
                hasInboundMissile,
                hasCloseHostileAir,
                now,
                state.LastCapPostureUpdateTime,
                incFirstSeen,
                redFirstSeen,
                cadenceSec,
                out desiredCap);

            if (capAction == CapPostureAction.Baseline)
            {
                state.DesiredCapCount = desiredCap;
                state.LastCapPostureUpdateTime = now;
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    airbase._taskforce, actorName, AiDecisionDomain.OperationalCap,
                    "CAP_BASELINE", actualLatencySec: -1.0, cadenceSec, difficulty,
                    $"Initial CAP posture {desiredCap} (hostileAir={hostileAir}, inboundMissiles={inboundMissiles})");
            }
            else if (capAction == CapPostureAction.EmergencyEscalate)
            {
                _capEscalationFirstSeen.Remove(airbase.UniqueID);
                state.DesiredCapCount = desiredCap;
                state.LastCapPostureUpdateTime = now;
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    airbase._taskforce, actorName, AiDecisionDomain.OperationalCap,
                    "CAP_EMERGENCY_ESCALATE", actualLatencySec: -1.0, cadenceSec, difficulty,
                    $"Immediate bypass {previousDesiredCap}->{desiredCap} (inboundMissiles={inboundMissiles}, closeAir={hasCloseHostileAir})");
            }
            else if (capAction == CapPostureAction.ScheduledIncrease)
            {
                _capEscalationFirstSeen.Remove(airbase.UniqueID);
                double waitElapsed = incFirstSeen >= 0.0 ? now - incFirstSeen : -1.0;
                state.DesiredCapCount = desiredCap;
                state.LastCapPostureUpdateTime = now;
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    airbase._taskforce, actorName, AiDecisionDomain.OperationalCap,
                    "CAP_POSTURE_INCREASE", waitElapsed, cadenceSec, difficulty,
                    $"Scaled CAP {previousDesiredCap}->{desiredCap} (hostileAir={hostileAir})");
            }
            else if (capAction == CapPostureAction.ScheduledReduce)
            {
                _capReduceFirstSeen.Remove(airbase.UniqueID);
                state.DesiredCapCount = desiredCap;
                state.LastCapPostureUpdateTime = now;
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    airbase._taskforce, actorName, AiDecisionDomain.OperationalCap,
                    "CAP_POSTURE_REDUCE", actualLatencySec: -1.0, cadenceSec, difficulty,
                    $"Reduced CAP {previousDesiredCap}->{desiredCap} (hostileAir={hostileAir})");
            }

            int needed = desiredCap - currentCap;
            if (needed > 0 && AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing)
            {
                int routineAvail = AirOpsCapAndAlertMath.ComputeAvailableForRoutine(deckFighters, state.ReadyAlert5Count);
                int sectionReq = AirOpsCapAndAlertMath.ComputeCapSectionSize(needed, routineAvail);
                if (sectionReq > 0)
                {
                    _requestedCapLaunchCount = sectionReq;
                    try
                    {
                        if (!airbase.FlightDeckLaunchCAP(ObjectBaseParameters.UnitRoles.Fighter))
                            airbase.FlightDeckLaunchCAP();
                    }
                    finally
                    {
                        _requestedCapLaunchCount = 1;
                    }
                }
            }

            __result = currentCap;
            return false;
        }

        // -----------------------------------------------------------------
        // 2. AI.CheckMPALaunch (global _launchCount fix)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "CheckMPALaunch")]
        [HarmonyPrefix]
        private static bool CheckMPALaunchPrefix(AI __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase airbase = RefAiBaseObject(__instance);
            if (airbase == null || airbase.IsDestroyed || !airbase.FlightDeckHasUnit(ObjectBase.ObjectType.Any, ObjectBaseParameters.UnitRoles.MPA))
                return false;

            int desired = 1;
            int count = 0;
            if (airbase.Formation?.Stations != null)
            {
                for (int i = 0; i < airbase.Formation.Stations.Count; i++)
                {
                    Station st = airbase.Formation.Stations[i];
                    if (st?.UnitObject == null || st.UnitObject.IsDestroyed)
                        continue;
                    if (st.Role == StationRole.MPA && st.UnitObject is Aircraft)
                        count++;

                    FlightDeck fd = st.UnitObject._obp?._flightDeck;
                    if (fd?.FlightDeckTasks == null)
                        continue;
                    for (int t = 0; t < fd.FlightDeckTasks.Count; t++)
                    {
                        FlightDeckTask task = fd.FlightDeckTasks[t];
                        if (task?._ltp != null && task._ltp._missionType == FlightDeckTask.MissionType.MPA &&
                            task.VehicleType != null && task.VehicleType._type != VehicleType.Helicopter)
                        {
                            if (task is LaunchTask && task.Vehicle != null && airbase?.Formation?.GetStationForUnit(task.Vehicle) != null)
                                continue;

                            count += AirOpsCapAndAlertMath.CountTaskAircraft(
                                task is PendingLaunchTask,
                                task is PendingLaunchTask plt ? plt.LaunchCount : 1);
                        }
                    }
                }
            }

            if (count < desired)
                airbase.FlightDeckLaunchUnit(ObjectBase.ObjectType.Aircraft, "Default", ObjectBaseParameters.UnitRoles.MPA, FlightDeckTask.MissionType.MPA);
            return false;
        }

        // -----------------------------------------------------------------
        // 3. AI.MaintainAirDefence (global _launchCount + AI honest kinematics + Alert-5 unlock)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "MaintainAirDefence")]
        [HarmonyPrefix]
        private static bool MaintainAirDefencePrefix(AI __instance, int assignedCAP)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase airbase = RefAiBaseObject(__instance);
            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null || airbase._obp?._flightDeck == null)
                return true;

            bool isPlayer = airbase._taskforce == Globals._playerTaskforce;
            FlightDeck deck = airbase._obp._flightDeck;
            PlottingTable table = airbase._taskforce.PlottingTable;
            if (table?.LocalVehicles == null)
                return false;

            _scratchAirThreats.Clear();
            _scratchMissileThreats.Clear();
            float defenseRadius = deck._defenceZoneRadius;
            Vector3 basePos = airbase.transform.position;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase key = kv.Key;
                Vehicle track = kv.Value;
                if (key == null || key.IsDestroyed || !key.HasControl || track == null || track.IsDormant.Value)
                    continue;

                if (!isPlayer && !track.KnownUnityPosition.HasValue)
                    continue;

                Vector3 threatPos = track.KnownUnityPosition ?? key.transform.position;
                Vector3 toBase = basePos - threatPos;
                float dist = toBase.magnitude;

                if (key._type == ObjectBase.ObjectType.Aircraft || key._type == ObjectBase.ObjectType.Helicopter)
                {
                    bool isHostile = airbase._taskforce.RelationshipTo(key._taskforce) == RelationsState.Hostile;
                    bool isHelo = key._type == ObjectBase.ObjectType.Helicopter;
                    bool isSupport = IsSupportAirRole(key, track);
                    bool isRecon = IsReconLoadout(key, track);
                    float noseAngle = Vector3.Angle(toBase, key.transform.forward);
                    if (AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(
                        isHostile, isHelo, isSupport, isRecon,
                        dist, defenseRadius, CloseThreatRadiusUnity, noseAngle, 60f))
                    {
                        _scratchAirThreats.Add(key);
                    }
                }
                else if (key is Missile missile && missile._taskforce != airbase._taskforce && missile._ap != null &&
                         (missile._ap._targetType == Ammunition.Target.ASuW || missile._ap._secondaryTargetType == Ammunition.Target.ASuW))
                {
                    if (isPlayer)
                    {
                        if (missile.CurrentIntendedTargetObject == airbase ||
                            (missile._seeker != null && missile._seeker.isInSensorFOV(missile._geoPosition, missile.transform.forward, airbase._geoPosition)))
                        {
                            _scratchMissileThreats.Add(key);
                        }
                    }
                    else
                    {
                        // Honest kinematics only for AI: NO CurrentIntendedTargetObject / _seeker.isInSensorFOV peeks.
                        float noseAngle = Vector3.Angle(toBase, missile.transform.forward);
                        if (AirOpsCapAndAlertMath.IsKinematicsThreatInbound(dist, defenseRadius, CloseThreatRadiusUnity * 0.5f, noseAngle, 45f))
                            _scratchMissileThreats.Add(key);
                    }
                }
            }

            bool hasAirThreats = _scratchAirThreats.Count > 0;
            List<ObjectBase> threats = hasAirThreats ? _scratchAirThreats : _scratchMissileThreats;
            if (threats.Count == 0)
            {
                _scratchAirThreats.Clear();
                _scratchMissileThreats.Clear();
                return false;
            }

            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            int interceptCount = 0;
            _scratchRtb.Clear();

            if (airbase.Formation?.Stations != null)
            {
                for (int i = 0; i < airbase.Formation.Stations.Count; i++)
                {
                    Station st = airbase.Formation.Stations[i];
                    if (st?.UnitObject == null || st.UnitObject.IsDestroyed)
                        continue;

                    if (st.Role == StationRole.Intercept)
                    {
                        if (isDark && !SensorUtils.HasNightCapableSensors(st.UnitObject, airTargets: true))
                        {
                            Order ord = st.UnitObject.CurrentOrder.Value;
                            if (ord == null || ord.OrderType != Order.Type.ReturnToBase)
                                _scratchRtb.Add(st.UnitObject);
                        }
                        else
                        {
                            interceptCount++;
                        }
                    }

                    if ((st.Role == StationRole.CAP || st.Role == StationRole.Intercept) &&
                        (!isDark || SensorUtils.HasNightCapableSensors(st.UnitObject, airTargets: true)) &&
                        st.UnitObject._ai != null)
                    {
                        for (int t = 0; t < threats.Count; t++)
                        {
                            ObjectBase thr = threats[t];
                            if (!IsDirectedAirSkip(st.UnitObject._ai, thr) && !st.UnitObject._ai._objectsToDestroyList.Contains(thr))
                                st.UnitObject._ai._objectsToDestroyList.Add(thr);
                        }
                    }
                }
            }

            for (int i = 0; i < _scratchRtb.Count; i++)
                _scratchRtb[i].setOrder(Order.Type.ReturnToBase, airbase, displayOrderText: true);
            _scratchRtb.Clear();

            interceptCount += CountPendingTasksForMission(airbase, deck, FlightDeckTask.MissionType.Intercept);

            float threatScore = 0f;
            if (hasAirThreats)
            {
                for (int i = 0; i < threats.Count; i++)
                    threatScore += GetAirCombatScore(threats[i]);
            }

            if (threatScore > 0f)
            {
                // Taskforce-shared defense accounting: pool airborne + queued CAP/Intercept fighters
                // across ALL sibling carriers/bases so Vilnius & Riga never double-scramble against the same raid.
                float friendlyScore = 0f;
                int sharedDefenders = 0;
                if (isPlayer)
                {
                    if (airbase.Formation?.Stations != null)
                    {
                        for (int i = 0; i < airbase.Formation.Stations.Count; i++)
                        {
                            Station st = airbase.Formation.Stations[i];
                            if (st?.UnitObject != null && !st.UnitObject.IsDestroyed &&
                                (st.Role == StationRole.CAP || st.Role == StationRole.Intercept) &&
                                (!isDark || SensorUtils.HasNightCapableSensors(st.UnitObject, airTargets: true)))
                            {
                                friendlyScore += GetAirCombatScore(st.UnitObject);
                                sharedDefenders++;
                            }
                        }
                    }
                    friendlyScore += SumPendingTaskAirCombatScore(airbase, deck);
                    sharedDefenders = Math.Max(sharedDefenders, assignedCAP) + interceptCount;
                }
                else
                {
                    ComputeTaskforceAirDefenseBudget(
                        airbase._taskforce, isDark, out sharedDefenders, out friendlyScore);
                }

                CountFighterInventory(airbase, deck, out _, out int deckFighters, out _);
                int minDefenders = (threats.Count + 1) / 2;
                int unmatched = Math.Max(0, threats.Count - sharedDefenders);
                int burstCap = isPlayer
                    ? 4
                    : AirOpsCapAndAlertMath.ComputeInterceptBurstCap(
                        Math.Max(unmatched, friendlyScore < threatScore ? 2 : 0),
                        deckFighters,
                        AirOpsCapAndAlertMath.DefaultMaxInterceptBurstPerTrigger);

                int launchedThisPass = 0;
                while ((friendlyScore < threatScore || sharedDefenders < minDefenders) &&
                       sharedDefenders < threats.Count * 2 &&
                       launchedThisPass < burstCap)
                {
                    int needed = Mathf.Max(1, Math.Min(burstCap - launchedThisPass, (threats.Count * 2) - sharedDefenders));
                    _requestedInterceptLaunchCount = isPlayer ? 1 : (needed >= 2 ? 2 : 1);
                    _lastCapOrInterceptTaskLaunchedCount = 0;
                    VehicleTypeOnBoard launchedVtob;
                    try
                    {
                        launchedVtob = airbase.FlightDeckLaunchInterceptor();
                    }
                    finally
                    {
                        _requestedInterceptLaunchCount = 1;
                    }

                    if (launchedVtob == null)
                        break;

                    int actualLaunched = _lastCapOrInterceptTaskLaunchedCount > 0 ? _lastCapOrInterceptTaskLaunchedCount : 1;
                    launchedThisPass += actualLaunched;
                    interceptCount += actualLaunched;
                    sharedDefenders += actualLaunched;
                    float unitScore = Utils.GetSOP("aircraft", launchedVtob._fileName)?._airCombatScore ?? 0f;
                    friendlyScore += unitScore * actualLaunched;
                    if (unitScore <= 0f && sharedDefenders >= minDefenders)
                        break;
                }
            }
            else
            {
                int sharedDefenders = assignedCAP + interceptCount;
                if (!isPlayer)
                    ComputeTaskforceAirDefenseBudget(airbase._taskforce, isDark, out sharedDefenders, out _);

                float ratio = 1.5f;
                if (airbase._obp._objectIniName == "wp_takr_kiev" || airbase._obp._objectIniName == "wp_ms_roro_b")
                    ratio = 1f;

                int deficit = threats.Count - Mathf.CeilToInt(sharedDefenders * ratio);
                if (deficit > 0)
                {
                    int remainingToLaunch = isPlayer
                        ? 1 + deficit / 2
                        : Math.Min(AirOpsCapAndAlertMath.DefaultMaxInterceptBurstPerTrigger, 1 + deficit / 2);
                    while (remainingToLaunch > 0)
                    {
                        _requestedInterceptLaunchCount = isPlayer ? 1 : (remainingToLaunch >= 2 ? 2 : 1);
                        _lastCapOrInterceptTaskLaunchedCount = 0;
                        VehicleTypeOnBoard launchedVtob;
                        try
                        {
                            launchedVtob = airbase.FlightDeckLaunchInterceptor();
                        }
                        finally
                        {
                            _requestedInterceptLaunchCount = 1;
                        }

                        if (launchedVtob == null)
                            break;

                        remainingToLaunch -= _lastCapOrInterceptTaskLaunchedCount > 0 ? _lastCapOrInterceptTaskLaunchedCount : 1;
                    }
                }
            }

            _scratchAirThreats.Clear();
            _scratchMissileThreats.Clear();
            return false;
        }

        // -----------------------------------------------------------------
        // 4. ObjectBase.FlightDeckLaunchCAP (AI Alert-5 protection + 2-ship sections)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.FlightDeckLaunchCAP))]
        [HarmonyPrefix]
        private static bool FlightDeckLaunchCapPrefix(ObjectBase __instance, ObjectBaseParameters.UnitRoles role, ref bool __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._obp?._flightDeck == null)
                return true;
            if (__instance._taskforce == Globals._playerTaskforce)
                return true;

            FlightDeck deck = __instance._obp._flightDeck;
            if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing || deck.TotalVehiclesOnBoard() < 1)
            {
                __result = false;
                return false;
            }

            double now = GameTime.missionElapsedTime;
            CountFighterInventory(__instance, deck, out int totalFighters, out int deckFighters, out _);
            int effectiveAlertTotal = GetEffectiveAlert5TotalFighters(__instance, totalFighters, deckFighters, out bool coveredByOtherBase);
            AirbaseAirOpsState state = AirOpsRuntimeState.GetOrCreateAirbaseState(__instance, now);
            AirOpsRuntimeState.TickAlert5Replenishment(state, now, coveredByOtherBase ? 0 : effectiveAlertTotal, deckFighters);

            int routineAvail = AirOpsCapAndAlertMath.ComputeAvailableForRoutine(deckFighters, state.ReadyAlert5Count);
            if (routineAvail <= 0)
            {
                __result = false;
                return false;
            }

            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            if (!TrySelectBestFighterLoadout(deck, role, isDark, requirePureAam: true, out VehicleTypeOnBoard vtob, out Loadout loadout, out Squadron sq) &&
                !TrySelectBestFighterLoadout(deck, role, isDark, requirePureAam: false, out vtob, out loadout, out sq))
            {
                __result = false;
                return false;
            }

            int desired = Mathf.Max(1, _requestedCapLaunchCount);
            int launchCount = Mathf.Min(desired, routineAvail);
            launchCount = Mathf.Min(launchCount, Mathf.Min(vtob.Numbers, Mathf.Min(sq.Numbers, loadout.Available.Value)));
            while (launchCount > 1 && !deck.CanLaunchVehicle(loadout, launchCount))
                launchCount--;
            if (launchCount < 1)
            {
                __result = false;
                return false;
            }

            var ltp = new LaunchTaskParameters
            {
                _missionType = FlightDeckTask.MissionType.CAP,
                _launchCount = launchCount
            };

            PendingLaunchTask task = deck.createLaunchTask(vtob, loadout, sq, sq.Callsigns[0], ltp);
            if (task == null)
            {
                __result = false;
                return false;
            }

            _lastCapOrInterceptTaskLaunchedCount = launchCount;
            AirOpsPlugin.Log?.LogInfo($"[AirOps] {__instance.getUIDAndName()}: launched {launchCount}-ship CAP ({vtob.DisplayName}).");
            __result = true;
            return false;
        }

        // -----------------------------------------------------------------
        // 5. ObjectBase.FlightDeckLaunchInterceptor (AI Alert-5 unlock, priority & <= 300s readiness)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.FlightDeckLaunchInterceptor))]
        [HarmonyPrefix]
        private static bool FlightDeckLaunchInterceptorPrefix(ObjectBase __instance, ObjectBaseParameters.UnitRoles role, ref VehicleTypeOnBoard __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._obp?._flightDeck == null)
                return true;
            if (__instance._taskforce == Globals._playerTaskforce)
                return true;

            FlightDeck deck = __instance._obp._flightDeck;
            if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing || deck.TotalVehiclesOnBoard() < 1)
            {
                __result = null;
                return false;
            }

            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            if (!TrySelectBestFighterLoadout(deck, role, isDark, requirePureAam: false, out VehicleTypeOnBoard vtob, out Loadout loadout, out Squadron sq))
            {
                __result = null;
                return false;
            }
            if (AirOpsPlugin.EnableDeckPhysicsGates &&
                !AirOpsDeckGateService.EvaluateLoadoutLaunch(deck, vtob, loadout, out _, out _, out _))
            {
                __result = null;
                return false;
            }

            int desired = Mathf.Max(1, _requestedInterceptLaunchCount);
            int launchCount = Mathf.Min(desired, Mathf.Min(vtob.Numbers, Mathf.Min(sq.Numbers, loadout.Available.Value)));
            while (launchCount > 1 && !deck.CanLaunchVehicle(loadout, launchCount))
                launchCount--;
            if (launchCount < 1)
            {
                __result = null;
                return false;
            }

            double now = GameTime.missionElapsedTime;
            CountFighterInventory(__instance, deck, out int totalFighters, out int deckFighters, out _);
            int effectiveAlertTotal = GetEffectiveAlert5TotalFighters(__instance, totalFighters, deckFighters, out bool coveredByOtherBase);
            AirbaseAirOpsState state = AirOpsRuntimeState.GetOrCreateAirbaseState(__instance, now);
            AirOpsRuntimeState.TickAlert5Replenishment(state, now, coveredByOtherBase ? 0 : effectiveAlertTotal, deckFighters);

            float vanillaPreparedPerUnit = PeekVanillaAiPreparedDurationPerUnit(deck, vtob, loadout, launchCount);

            var ltp = new LaunchTaskParameters
            {
                _missionType = FlightDeckTask.MissionType.Intercept,
                _launchCount = launchCount
            };

            PendingLaunchTask task = deck.createLaunchTask(vtob, loadout, sq, sq.Callsigns[0], ltp);
            if (task == null)
            {
                __result = null;
                return false;
            }

            int alert5Used = AirOpsRuntimeState.ConsumeAlert5ForScramble(
                state, launchCount, now, AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier());

            if (alert5Used > 0)
            {
                // Alert-5 readiness: Min(300s, vanillaAiPreparedDuration) per Alert-5 slot, honoring _aiPreparationData first.
                float alertDuration = AirOpsCapAndAlertMath.ComputeAlert5ReadyUpSec(vanillaPreparedPerUnit);
                float fullDuration = vanillaPreparedPerUnit > 0f ? vanillaPreparedPerUnit : loadout._readyUpDuration;
                float targetTotal = alert5Used * alertDuration + (launchCount - alert5Used) * Mathf.Max(0f, fullDuration);
                if (task._duration > targetTotal)
                    task._duration = targetTotal;

                deck._flightDeckTasksToPrioritise.Add(task);
                AirOpsPlugin.Log?.LogInfo(
                    $"[AirOps] {__instance.getUIDAndName()}: Alert-5 scramble {launchCount}-ship {vtob.DisplayName} " +
                    $"(alertSlots={alert5Used}, ready={state.ReadyAlert5Count}/{state.Alert5Quota}, dur={task._duration:0}s).");
            }

            _lastCapOrInterceptTaskLaunchedCount = launchCount;
            __result = vtob;
            return false;
        }

        // -----------------------------------------------------------------
        // 6. Spawn.SetupCAPLaunch / SetupInterceptLaunch / onExit wingman pairing
        //    + mirrored strike-escort bypass (independent of [AI] toggle)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Spawn), "SetupCAPLaunch")]
        [HarmonyPrefix]
        private static bool SpawnSetupCapLaunchPrefix(Spawn __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefSpawnFlightDeckTask == null)
                return true;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(__instance);
            if (fdt?._ltp == null)
                return true;

            // Mirror strike-escort bypass so disabling [AI] never pulls escorts into carrier CAP.
            if (fdt._ltp._airStrike != null)
                return false;

            ObjectBase unit = fdt.Vehicle;
            ObjectBase airbase = RefSpawnAirbase != null ? RefSpawnAirbase(__instance) : fdt._flightDeck?._baseObject;
            if (unit != null && airbase != null)
            {
                if (AirOpsRuntimeState.TryGetPairedLead(fdt._ltp, out PairedSectionMember ltpPairInfo) &&
                    ltpPairInfo.LeadUid != unit.UniqueID)
                {
                    AssignPairedWingmanStation(unit, airbase, ltpPairInfo);
                    return false;
                }
                if (AirOpsRuntimeState.TryConsumePairedSection(unit.UniqueID, out PairedSectionMember pairInfo))
                {
                    AssignPairedWingmanStation(unit, airbase, pairInfo);
                    return false;
                }
            }

            if (unit != null && airbase != null && unit.Formation != null &&
                unit.Formation.Pattern == UnitFormation.FormationPattern.Vic &&
                !unit.IsFormationWingman && unit.Formation.Stations != null && unit.Formation.Stations.Count >= 2)
            {
                float altUnity = (unit is Aircraft ac && ac.Ap != null ? ac.Ap._cruiseAltitudeFeet : 25000f) * FeetToUnityY;
                float baseBearing = fdt._flightDeck._threatBearing <= 360f ? fdt._flightDeck._threatBearing : 0f;
                float baseRange = fdt._flightDeck._baseObject is LandUnit && fdt._flightDeck._threatBearing > 360f
                    ? 275.59497f
                    : Globals._mpaRangeFractionOfCAP * fdt._flightDeck._currentCAPRadius;
                bool rotates = fdt._flightDeck._threatBearing > 360f;
                AirOpsRuntimeState.RegisterPairedSection(unit.Formation, unit.UniqueID, StationRole.CAP, baseBearing, baseRange, altUnity, rotates);
            }
            return true;
        }

        [HarmonyPatch(typeof(Spawn), "SetupInterceptLaunch")]
        [HarmonyPrefix]
        private static bool SpawnSetupInterceptLaunchPrefix(Spawn __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefSpawnFlightDeckTask == null)
                return true;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(__instance);
            ObjectBase unit = fdt?.Vehicle;
            ObjectBase airbase = RefSpawnAirbase != null ? RefSpawnAirbase(__instance) : fdt?._flightDeck?._baseObject;
            if (unit != null && airbase != null)
            {
                if (AirOpsRuntimeState.TryGetPairedLead(fdt._ltp, out PairedSectionMember ltpPairInfo) &&
                    ltpPairInfo.LeadUid != unit.UniqueID)
                {
                    AssignPairedWingmanStation(unit, airbase, ltpPairInfo);
                    return false;
                }
                if (AirOpsRuntimeState.TryConsumePairedSection(unit.UniqueID, out PairedSectionMember pairInfo))
                {
                    AssignPairedWingmanStation(unit, airbase, pairInfo);
                    return false;
                }
            }

            if (unit != null && unit.Formation != null &&
                unit.Formation.Pattern == UnitFormation.FormationPattern.Vic &&
                !unit.IsFormationWingman && unit.Formation.Stations != null && unit.Formation.Stations.Count >= 2)
            {
                float altUnity = (unit is Aircraft ac && ac.Ap != null ? ac.Ap._cruiseAltitudeFeet : 25000f) * FeetToUnityY;
                AirOpsRuntimeState.RegisterPairedSection(unit.Formation, unit.UniqueID, StationRole.Intercept, 0f, 0f, altUnity, rotatesWithLeader: false);
            }
            return true;
        }

        [HarmonyPatch(typeof(Spawn), "SetupCAPLaunch")]
        [HarmonyPostfix]
        private static void SpawnSetupCapLaunchPostfix(Spawn __instance)
        {
            RecordLeadForMultiShipLtp(__instance, StationRole.CAP);
            PairAlreadyAirborneWingmen(__instance);
        }

        [HarmonyPatch(typeof(Spawn), "SetupInterceptLaunch")]
        [HarmonyPostfix]
        private static void SpawnSetupInterceptLaunchPostfix(Spawn __instance)
        {
            RecordLeadForMultiShipLtp(__instance, StationRole.Intercept);
            PairAlreadyAirborneWingmen(__instance);
        }

        private static void RecordLeadForMultiShipLtp(Spawn spawn, StationRole role)
        {
            if (!AirOpsPlugin.IsActive || spawn == null || RefSpawnFlightDeckTask == null)
                return;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(spawn);
            if (fdt?._ltp == null || fdt._ltp._airStrike != null || fdt._ltp._launchCount < 2 || fdt.Vehicle == null)
                return;

            if (AirOpsRuntimeState.TryGetPairedLead(fdt._ltp, out _))
                return;

            ObjectBase unit = fdt.Vehicle;
            ObjectBase airbase = RefSpawnAirbase != null ? RefSpawnAirbase(spawn) : fdt._flightDeck?._baseObject;
            if (airbase?.Formation == null)
                return;

            Station leadStation = airbase.Formation.GetStationForUnit(unit);
            if (leadStation == null)
                return;

            float baseBearing = fdt._flightDeck != null && fdt._flightDeck._threatBearing <= 360f ? fdt._flightDeck._threatBearing : 0f;
            float baseRange = fdt._flightDeck != null
                ? (fdt._flightDeck._baseObject is LandUnit && fdt._flightDeck._threatBearing > 360f
                    ? 275.59497f
                    : Globals._mpaRangeFractionOfCAP * fdt._flightDeck._currentCAPRadius)
                : 0f;
            float altUnity = leadStation.StationPosition.y > 0f
                ? leadStation.StationPosition.y
                : (unit is Aircraft ac && ac.Ap != null ? ac.Ap._cruiseAltitudeFeet : 25000f) * FeetToUnityY;

            AirOpsRuntimeState.RegisterPairedLead(fdt._ltp, new PairedSectionMember
            {
                LeadUid = unit.UniqueID,
                Role = role,
                BaseBearingDeg = baseBearing,
                BaseRangeUnity = baseRange,
                AltUnity = altUnity,
                RotatesWithLeader = leadStation.rotationOverride.rotates
            });
        }

        private static void PairAlreadyAirborneWingmen(Spawn spawn)
        {
            if (!AirOpsPlugin.IsActive || spawn == null || RefSpawnFlightDeckTask == null)
                return;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(spawn);
            ObjectBase airbase = RefSpawnAirbase != null ? RefSpawnAirbase(spawn) : fdt?._flightDeck?._baseObject;
            if (airbase == null || airbase.IsDestroyed || airbase._taskforce?._taskforceAircraft == null)
                return;

            List<ObjectBase> list = airbase._taskforce._taskforceAircraft;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Aircraft ac && !ac.IsDestroyed && ac._isInFlight &&
                    AirOpsRuntimeState.TryConsumePairedSection(ac.UniqueID, out PairedSectionMember info))
                {
                    AssignPairedWingmanStation(ac, airbase, info);
                }
            }
        }

        [HarmonyPatch(typeof(Spawn), nameof(Spawn.onExit))]
        [HarmonyPostfix]
        private static void SpawnOnExitPairingPostfix(Spawn __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefSpawnFlightDeckTask == null)
                return;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(__instance);
            if (fdt?._ltp == null || fdt.Vehicle == null || fdt._ltp._airStrike != null)
                return;
            if (fdt._ltp._missionType != FlightDeckTask.MissionType.CAP &&
                fdt._ltp._missionType != FlightDeckTask.MissionType.Intercept)
                return;

            ObjectBase unit = fdt.Vehicle;
            ObjectBase airbase = RefSpawnAirbase != null ? RefSpawnAirbase(__instance) : fdt._flightDeck?._baseObject;
            if (airbase == null || airbase.IsDestroyed)
                return;

            if (AirOpsRuntimeState.TryGetPairedLead(fdt._ltp, out PairedSectionMember ltpInfo) &&
                ltpInfo.LeadUid != unit.UniqueID &&
                airbase.Formation?.GetStationForUnit(unit) == null)
            {
                AssignPairedWingmanStation(unit, airbase, ltpInfo);
                return;
            }

            if (!AirOpsRuntimeState.TryConsumePairedSection(unit.UniqueID, out PairedSectionMember info))
                return;

            AssignPairedWingmanStation(unit, airbase, info);
        }

        private static void AssignPairedWingmanStation(ObjectBase unit, ObjectBase airbase, in PairedSectionMember info)
        {
            if (airbase.Formation == null)
            {
                var fp = new UnitFormationParameters
                {
                    _name = airbase.DisplayNameFull + " Formation",
                    _leaderObject = airbase,
                    _pattern = UnitFormation.FormationPattern.Battlegroup
                };
                new UnitFormation(fp);
            }

            airbase.Formation.AddUnit(unit);
            Station wingStation = airbase.Formation.GetStationForUnit(unit);
            if (wingStation == null)
                return;

            wingStation.Role = info.Role;
            Vector3 leadPos = Vector3.zero;
            Station leadStation = FindStationByUnitUid(airbase.Formation, info.LeadUid);
            if (leadStation != null)
            {
                leadPos = leadStation.StationPosition;
                wingStation.rotationOverride = leadStation.rotationOverride;
                if (leadStation.UnitObject?._ai?._objectsToDestroyList != null && unit._ai != null)
                {
                    for (int i = 0; i < leadStation.UnitObject._ai._objectsToDestroyList.Count; i++)
                    {
                        ObjectBase t = leadStation.UnitObject._ai._objectsToDestroyList[i];
                        if (t != null && !t.IsDestroyed && !unit._ai._objectsToDestroyList.Contains(t))
                            unit._ai._objectsToDestroyList.Add(t);
                    }
                }
            }
            else if (info.Role == StationRole.CAP)
            {
                leadPos = Quaternion.AngleAxis(info.BaseBearingDeg, Vector3.up) * new Vector3(0f, 0f, info.BaseRangeUnity);
                leadPos.y = info.AltUnity;
                wingStation.rotationOverride = info.RotatesWithLeader ? (true, true) : (true, false);
            }
            else if (info.Role == StationRole.Intercept && leadStation == null)
            {
                // Intercept stations orbit overhead the carrier (0, y, 0) while chasing dynamic targets.
                leadPos = new Vector3(0f, info.AltUnity, 0f);
                wingStation.rotationOverride = (true, true);
            }

            // Ensure a CAP station never accidentally lands at (0, 0) if the leader station had not yet
            // been positioned by SetThreatBearingStationPosition (e.g. after save/reload).
            if (info.Role == StationRole.CAP && Math.Abs(leadPos.x) < 0.01f && Math.Abs(leadPos.z) < 0.01f)
            {
                float fallbackRange = info.BaseRangeUnity > 1f
                    ? info.BaseRangeUnity
                    : (airbase._obp?._flightDeck != null
                        ? Globals._mpaRangeFractionOfCAP * airbase._obp._flightDeck._currentCAPRadius
                        : 55f * AirOpsReachMath.UnityPerNmi);
                if (fallbackRange < 10f * AirOpsReachMath.UnityPerNmi)
                    fallbackRange = 40f * AirOpsReachMath.UnityPerNmi;
                leadPos = Quaternion.AngleAxis(info.BaseBearingDeg, Vector3.up) * new Vector3(0f, 0f, fallbackRange);
                leadPos.y = info.AltUnity;
                wingStation.rotationOverride = info.RotatesWithLeader ? (true, true) : (true, false);
            }

            // Place wingman at tight 0.75 nmi lateral/echelon offset at the exact same altitude.
            float lateralUnity = PairLateralOffsetNm * AirOpsReachMath.UnityPerNmi;
            Vector3 sideOffset = Quaternion.AngleAxis(info.BaseBearingDeg + 90f, Vector3.up) * new Vector3(0f, 0f, lateralUnity);
            Vector3 pairedPos = new Vector3(leadPos.x + sideOffset.x, leadPos.y > 0f ? leadPos.y : info.AltUnity, leadPos.z + sideOffset.z);
            airbase.Formation.ChangeStationPosition(wingStation, pairedPos, setStationHeight: true);
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------
        private static Station FindStationByUnitUid(UnitFormation formation, int unitUid)
        {
            if (formation?.Stations == null)
                return null;
            for (int i = 0; i < formation.Stations.Count; i++)
            {
                Station st = formation.Stations[i];
                if (st?.UnitObject != null && st.UnitObject.UniqueID == unitUid)
                    return st;
            }
            return null;
        }

        private static int CountPendingTasksForMission(ObjectBase airbase, FlightDeck deck, FlightDeckTask.MissionType missionType)
        {
            if (deck?.FlightDeckTasks == null)
                return 0;

            int total = 0;
            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask task = deck.FlightDeckTasks[i];
                if (task?._ltp == null || task._isCancelled || task._isRTB)
                    continue;
                if (task._ltp._missionType != missionType || task._ltp._airStrike != null)
                    continue;

                // Never double-count a LaunchTask whose spawned aircraft is already counted in Formation.Stations.
                if (task is LaunchTask && task.Vehicle != null && airbase?.Formation?.GetStationForUnit(task.Vehicle) != null)
                    continue;

                total += AirOpsCapAndAlertMath.CountTaskAircraft(
                    task is PendingLaunchTask,
                    task is PendingLaunchTask plt ? plt.LaunchCount : 1);
            }
            return total;
        }

        private static float SumPendingTaskAirCombatScore(ObjectBase airbase, FlightDeck deck)
        {
            if (deck?.FlightDeckTasks == null)
                return 0f;

            float score = 0f;
            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask task = deck.FlightDeckTasks[i];
                if (task?._ltp == null || task._isCancelled || task._isRTB || task.VehicleType == null)
                    continue;
                if (task._ltp._airStrike != null ||
                    (task._ltp._missionType != FlightDeckTask.MissionType.CAP &&
                     task._ltp._missionType != FlightDeckTask.MissionType.Intercept))
                    continue;
                if (task is LaunchTask && task.Vehicle != null && airbase?.Formation?.GetStationForUnit(task.Vehicle) != null)
                    continue;

                SimpleObjectParameters sop = Utils.GetSOP("aircraft", task.VehicleType._fileName);
                if (sop == null)
                    continue;

                int count = AirOpsCapAndAlertMath.CountTaskAircraft(
                    task is PendingLaunchTask,
                    task is PendingLaunchTask plt ? plt.LaunchCount : 1);
                score += sop._airCombatScore * count;
            }
            return score;
        }

        private static void CountFighterInventory(
            ObjectBase airbase,
            FlightDeck deck,
            out int totalFighters,
            out int deckFighters,
            out int airborneFighters)
        {
            deckFighters = 0;
            if (deck?._vehiclesOnBoard != null)
            {
                for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1)
                        continue;
                    if (!IsFighterCapEligible(vtob, ObjectBaseParameters.UnitRoles.None))
                        continue;
                    if (HasAnyAamLoadout(vtob))
                        deckFighters += vtob.Numbers;
                }
            }

            airborneFighters = 0;
            if (airbase.Formation?.Stations != null)
            {
                for (int i = 0; i < airbase.Formation.Stations.Count; i++)
                {
                    Station st = airbase.Formation.Stations[i];
                    if (st?.UnitObject != null && !st.UnitObject.IsDestroyed &&
                        (st.Role == StationRole.CAP || st.Role == StationRole.Intercept))
                    {
                        airborneFighters++;
                    }
                }
            }

            int pending = CountPendingTasksForMission(airbase, deck, FlightDeckTask.MissionType.CAP) +
                          CountPendingTasksForMission(airbase, deck, FlightDeckTask.MissionType.Intercept);
            totalFighters = deckFighters + airborneFighters + pending;
        }

        private static bool HasNightCapableFighterOnDeck(FlightDeck deck)
        {
            if (deck?._vehiclesOnBoard == null)
                return false;
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;
                if (!IsFighterCapEligible(vtob, ObjectBaseParameters.UnitRoles.None))
                    continue;
                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld != null && ld.Available.Value >= 1 &&
                        AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(true, ld.Name) &&
                        ld._loadoutCapabilities.HasAAM && IsNightCapableFit(vtob, ld))
                        return true;
                }
            }
            return false;
        }

        private static bool HasAnyAamLoadout(VehicleTypeOnBoard vtob)
        {
            if (vtob?.Loadouts == null)
                return false;
            bool hasFighterRole = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter);
            if (!hasFighterRole)
                return false;
            for (int l = 0; l < vtob.Loadouts.Count; l++)
            {
                Loadout ld = vtob.Loadouts[l];
                if (ld != null && AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(true, ld.Name) &&
                    ld._loadoutCapabilities.HasAAM)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsFighterCapEligible(VehicleTypeOnBoard vtob, ObjectBaseParameters.UnitRoles role)
        {
            if (vtob._permittedUsages != null && vtob._permittedUsages.Count > 0 &&
                (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None) ||
                 (!vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) &&
                  !vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.CAP))))
            {
                return false;
            }
            // Strictly require UnitRoles.Fighter so Bomber/SEAD aircraft (e.g., wp_taifun carrying Recon pods)
            // never enter CAP, Alert-5, or fighter inventory pools.
            if (vtob._unitRoles == null || !vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter))
                return false;
            if (role != ObjectBaseParameters.UnitRoles.None && !vtob._unitRoles.Contains(role))
                return false;
            return true;
        }

        private static bool IsNightCapableFit(VehicleTypeOnBoard vehicle, Loadout loadout)
        {
            return LoadoutSummary.HasNightCapableSensors(
                loadout.OwnerIni ?? Utils.GetSOP("aircraft", vehicle._fileName)?._ini, loadout.Name, airTargets: true);
        }

        private static bool TrySelectBestFighterLoadout(
            FlightDeck deck,
            ObjectBaseParameters.UnitRoles role,
            bool isDark,
            bool requirePureAam,
            out VehicleTypeOnBoard bestVtob,
            out Loadout bestLoadout,
            out Squadron bestSq)
        {
            bestVtob = null;
            bestLoadout = null;
            bestSq = null;
            float bestRange = -1f;
            bool bestPure = false;

            if (deck?._vehiclesOnBoard == null)
                return false;

            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;
                if (!IsFighterCapEligible(vtob, role))
                    continue;

                Squadron sq = AirOpsFuelAndReachHelper.FindAvailableSquadron(vtob);
                if (sq == null)
                    continue;

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1 ||
                        !AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(true, ld.Name, allowMultiRoleFallback: !requirePureAam) ||
                        !ld._loadoutCapabilities.HasAAM)
                        continue;
                    if (isDark && !IsNightCapableFit(vtob, ld))
                        continue;

                    bool pure = !ld._loadoutCapabilities.CanStrike && !ld._loadoutCapabilities.HasAGM &&
                                !ld._loadoutCapabilities._hasBombs && !ld._loadoutCapabilities._hasCluster;
                    if (requirePureAam && !pure)
                        continue;

                    float score = ld._loadoutCapabilities._totalAAMRange;
                    if (bestLoadout == null || (pure && !bestPure) || (pure == bestPure && score > bestRange))
                    {
                        bestVtob = vtob;
                        bestLoadout = ld;
                        bestSq = sq;
                        bestRange = score;
                        bestPure = pure;
                    }
                }
            }

            return bestLoadout != null;
        }

        private static float PeekVanillaAiPreparedDurationPerUnit(
            FlightDeck deck,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            int launchCount)
        {
            if (deck == null || loadout == null)
                return 300f;

            float bestPrepared = float.PositiveInfinity;
            if (deck._aiPreparationData != null)
            {
                for (int i = 0; i < deck._aiPreparationData.Count; i++)
                {
                    FlightDeckAIPreparationData prep = deck._aiPreparationData[i];
                    if (prep != null && prep._vehicle == vtob && prep._loadout == loadout && prep._launchCount > 0)
                    {
                        if (prep._readyUpTime < bestPrepared)
                            bestPrepared = prep._readyUpTime;
                    }
                }
            }

            float fallback = Mathf.Max(0f, loadout._readyUpDuration - deck._activeTime);
            return float.IsPositiveInfinity(bestPrepared) ? fallback : Mathf.Max(0f, bestPrepared);
        }

        private static float GetAirCombatScore(ObjectBase unit)
        {
            if (unit?._obp == null)
                return 0f;
            return Utils.GetSOP(unit._obp._objectIniFolder, unit._obp._objectIniName)?._airCombatScore ?? 0f;
        }

        private static bool IsNonRaiderAirContact(ObjectBase key, Vehicle track)
        {
            if (key == null)
                return true;
            if (key._type == ObjectBase.ObjectType.Helicopter)
                return true;
            return IsSupportAirRole(key, track) || IsReconLoadout(key, track);
        }

        private static bool IsSupportAirRole(ObjectBase key, Vehicle track)
        {
            // Strict Fog-of-War: inspect role flags only once track is identified.
            if (track == null || !track.Identified.Value || key?._obp?._unitRoles == null)
                return false;

            List<ObjectBaseParameters.UnitRoles> roles = key._obp._unitRoles;
            bool isCombatant = roles.Contains(ObjectBaseParameters.UnitRoles.Fighter) ||
                               roles.Contains(ObjectBaseParameters.UnitRoles.Bomber) ||
                               roles.Contains(ObjectBaseParameters.UnitRoles.HeavyBomber) ||
                               roles.Contains(ObjectBaseParameters.UnitRoles.Attack) ||
                               roles.Contains(ObjectBaseParameters.UnitRoles.SEAD);
            if (isCombatant)
                return false;

            return roles.Contains(ObjectBaseParameters.UnitRoles.AEW) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.Tanker) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.MPA) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.EW) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.ESM) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.Recon) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.Transport) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.Airliner) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.SAR) ||
                   roles.Contains(ObjectBaseParameters.UnitRoles.Targeting);
        }

        private static bool IsReconLoadout(ObjectBase key, Vehicle track)
        {
            if (track == null || !track.Identified.Value || key?._obp == null)
                return false;
            string loadout = key._obp._loadoutVariant;
            return !string.IsNullOrEmpty(loadout) &&
                   loadout.IndexOf("Recon", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ComputeTaskforceAirDefenseBudget(
            Taskforce tf,
            bool isDark,
            out int totalDefenders,
            out float totalScore)
        {
            totalDefenders = 0;
            totalScore = 0f;
            if (tf == null)
                return;

            AccumulateBaseDefenseBudget(tf._taskforceVessels, isDark, ref totalDefenders, ref totalScore);
            AccumulateBaseDefenseBudget(tf._taskforceLandUnits, isDark, ref totalDefenders, ref totalScore);
        }

        private static void AccumulateBaseDefenseBudget(
            List<ObjectBase> bases,
            bool isDark,
            ref int totalDefenders,
            ref float totalScore)
        {
            if (bases == null)
                return;

            for (int b = 0; b < bases.Count; b++)
            {
                ObjectBase ab = bases[b];
                if (ab == null || ab.IsDestroyed || ab._obp?._flightDeck == null)
                    continue;

                if (ab.Formation?.Stations != null)
                {
                    for (int i = 0; i < ab.Formation.Stations.Count; i++)
                    {
                        Station st = ab.Formation.Stations[i];
                        if (st?.UnitObject == null || st.UnitObject.IsDestroyed)
                            continue;
                        if (st.Role != StationRole.CAP && st.Role != StationRole.Intercept)
                            continue;
                        if (isDark && !SensorUtils.HasNightCapableSensors(st.UnitObject, airTargets: true))
                            continue;

                        totalDefenders++;
                        totalScore += GetAirCombatScore(st.UnitObject);
                    }
                }

                FlightDeck fd = ab._obp._flightDeck;
                totalDefenders += CountPendingTasksForMission(ab, fd, FlightDeckTask.MissionType.CAP);
                totalDefenders += CountPendingTasksForMission(ab, fd, FlightDeckTask.MissionType.Intercept);
                totalScore += SumPendingTaskAirCombatScore(ab, fd);
            }
        }
    }
}
