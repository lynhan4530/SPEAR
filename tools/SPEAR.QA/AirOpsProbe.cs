using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;

namespace SPEAR.QA
{
    internal sealed class AirOpsEvalPayload
    {
        public string UnitName { get; set; }
        public int? UnitId { get; set; }
        public bool ResetStrikeCooldown { get; set; }
        public bool RunStrikeCheck { get; set; }
        public bool RunCapCheck { get; set; }
        public bool RunAirDefenceCheck { get; set; }
        public int? AssignedCapOverride { get; set; }
        public bool TestLaunchPlayerCap { get; set; }
    }

    internal static class AirOpsProbe
    {
        private const float UnityPerNmi = 27.559496f;
        private const float UnityYToFeet = 220.47265625f;

        internal static object RunDetails(UnitQueryPayload payload)
        {
            Assembly asm = ProbeHelpers.FindSpearGameAssembly();
            Type pluginType = asm?.GetType("SPEAR.AirOps.AirOpsPlugin");
            Type stateType = asm?.GetType("SPEAR.AirOps.AirOpsRuntimeState");
            Type fuelType = asm?.GetType("SPEAR.AirOps.AirOpsFuelAndReachHelper");
            Type deckGateType = asm?.GetType("SPEAR.AirOps.AirOpsDeckGateService");

            bool active = pluginType != null && ProbeHelpers.GetStaticBool(pluginType, "IsActive");
            string snapshotJson = pluginType?.GetMethod("GetQaSnapshotJson", ProbeHelpers.AnyFlags)?.Invoke(null, null) as string;

            var patchErrors = new List<string>();
            if (pluginType != null && ProbeHelpers.GetStaticMember(pluginType, "PatchErrors") is IEnumerable errs)
            {
                foreach (object e in errs)
                    if (e != null) patchErrors.Add(e.ToString());
            }

            var cleanupCounts = new Dictionary<string, int>
            {
                ["airbases"] = CountDict(stateType, "_airbases"),
                ["strikeTagsById"] = CountDict(stateType, "_strikeTagsById"),
                ["pairedByUnitUid"] = CountDict(stateType, "_pairedByUnitUid"),
                ["ammoParamCache"] = CountDict(fuelType, "_ammoParamCache")
            };

            var airbases = new List<object>();
            var strikes = new List<object>();
            var seenStrikeIds = new HashSet<int>();

            ObjectBase targetFilter = null;
            if (payload != null && (payload.UnitId.HasValue || !string.IsNullOrWhiteSpace(payload.UnitName)))
            {
                targetFilter = ProbeHelpers.FindUnit(payload.UnitId, payload.UnitName);
            }

            ObjectsManager om = Singleton<ObjectsManager>.Instance;
            if (om?._listOfAllObjects != null)
            {
                for (int i = 0; i < om._listOfAllObjects.Count; i++)
                {
                    ObjectBase obj = om._listOfAllObjects[i];
                    if (obj == null || obj.IsDestroyed || obj._obp?._flightDeck == null)
                        continue;
                    if (targetFilter != null && obj != targetFilter)
                        continue;

                    FlightDeck deck = obj._obp._flightDeck;
                    var pending = new List<object>();
                    if (deck.FlightDeckTasks != null)
                    {
                        for (int t = 0; t < deck.FlightDeckTasks.Count; t++)
                        {
                            FlightDeckTask task = deck.FlightDeckTasks[t];
                            if (task == null) continue;
                            var plt = task as PendingLaunchTask;
                            string loadoutName = string.Empty;
                            int li = plt != null ? plt._loadoutIndex : (task._ltp != null ? task._ltp._loadoutIndex : -1);
                            if (li >= 0 && task.VehicleType?.Loadouts != null && li < task.VehicleType.Loadouts.Count)
                                loadoutName = task.VehicleType.Loadouts[li]?.Name ?? string.Empty;

                            pending.Add(new
                            {
                                taskType = task.GetType().Name,
                                missionType = task._ltp != null ? task._ltp._missionType.ToString() : "None",
                                launchCount = plt != null ? plt.LaunchCount : 1,
                                durationSec = Math.Round(task._duration, 1),
                                vehicleType = task.VehicleType?._fileName ?? string.Empty,
                                loadout = loadoutName,
                                airStrikeId = task._ltp?._airStrike?._id ?? -1,
                                isCancelled = task._isCancelled,
                                isRtb = task._isRTB,
                                queueIndex = t
                            });
                        }
                    }

                    var capStations = new List<object>();
                    int airborneCap = 0;
                    int airborneIntercept = 0;
                    if (obj.Formation?.Stations != null)
                    {
                        for (int s = 0; s < obj.Formation.Stations.Count; s++)
                        {
                            Station st = obj.Formation.Stations[s];
                            if (st?.UnitObject == null || st.UnitObject.IsDestroyed) continue;
                            if (st.Role != StationRole.CAP && st.Role != StationRole.Intercept) continue;
                            if (st.Role == StationRole.CAP) airborneCap++;
                            if (st.Role == StationRole.Intercept) airborneIntercept++;

                            capStations.Add(new
                            {
                                unitId = st.UnitObject.UniqueID,
                                name = st.UnitObject.DisplayNameShort ?? st.UnitObject.name,
                                role = st.Role.ToString(),
                                isWingman = st.UnitObject.IsFormationWingman,
                                stXNm = Math.Round(st.StationPosition.x / UnityPerNmi, 2),
                                stZNm = Math.Round(st.StationPosition.z / UnityPerNmi, 2),
                                stAltFt = Math.Round(st.StationPosition.y * UnityYToFeet, 0),
                                liveAltFt = Math.Round(st.UnitObject.transform.position.y * UnityYToFeet, 0),
                                order = st.UnitObject.CurrentOrder.Value?.OrderType.ToString() ?? "None"
                            });
                        }
                    }

                    int rollingLaunchPoints = 0;
                    if (deck._launchPoints != null)
                    {
                        for (int lp = 0; lp < deck._launchPoints.Count; lp++)
                        {
                            if (deck._launchPoints[lp] != null && FlightDeck.IsRollingLaunch(deck._launchPoints[lp]))
                                rollingLaunchPoints++;
                        }
                    }

                    // Pull per-airbase runtime state from AirOpsRuntimeState._airbases via reflection.
                    object baseStateInfo = ReadAirbaseState(stateType, obj.UniqueID);
                    double nextStrikeTime = 0.0;
                    if (obj._ai != null)
                    {
                        FieldInfo fi = typeof(AI).GetField("_airstrikeAllowedTime", ProbeHelpers.AnyFlags);
                        if (fi != null && fi.GetValue(obj._ai) is double d)
                            nextStrikeTime = Math.Round(d, 1);
                    }

                    object gateInfo = null;
                    if (deckGateType != null)
                    {
                        MethodInfo ev = deckGateType.GetMethod("Evaluate", ProbeHelpers.AnyFlags);
                        object snap = ev?.Invoke(null, new object[] { deck });
                        if (snap != null)
                        {
                            gateInfo = new
                            {
                                canLaunchFixedWing = ProbeHelpers.GetMember(snap, "CanLaunchFixedWing"),
                                canLaunchHelicopter = ProbeHelpers.GetMember(snap, "CanLaunchHelicopter"),
                                closureReason = ProbeHelpers.GetMember(snap, "ClosureReason")?.ToString()
                            };
                        }
                    }

                    var plottedHostiles = new List<object>();
                    if (obj._taskforce?.PlottingTable?.LocalVehicles != null)
                    {
                        foreach (KeyValuePair<ObjectBase, Vehicle> kv in obj._taskforce.PlottingTable.LocalVehicles)
                        {
                            ObjectBase k = kv.Key;
                            Vehicle v = kv.Value;
                            if (k == null || k.IsDestroyed || v == null || v.IsDormant.Value) continue;
                            if (obj._taskforce.RelationshipTo(k._taskforce) != RelationsState.Hostile) continue;
                            float distNm = v.KnownUnityPosition.HasValue
                                ? (v.KnownUnityPosition.Value - obj.transform.position).magnitude / UnityPerNmi
                                : -1f;
                            plottedHostiles.Add(new
                            {
                                id = k.UniqueID,
                                name = k.DisplayNameShort ?? k.name,
                                type = k._type.ToString(),
                                isClassified = v.IsClassified,
                                isIdentified = v.Identified.Value,
                                hasKnownPos = v.KnownUnityPosition.HasValue,
                                distNm = Math.Round(distNm, 1)
                            });
                        }
                    }

                    airbases.Add(new
                    {
                        unitId = obj.UniqueID,
                        name = obj.DisplayNameShort ?? obj.name,
                        ini = obj._obp._objectIniName ?? string.Empty,
                        isPlayer = obj._taskforce == Globals._playerTaskforce,
                        totalLaunchPoints = deck._launchPoints?.Count ?? 0,
                        rollingLaunchPoints,
                        deckGate = gateInfo,
                        nextStrikeAllowedTime = nextStrikeTime,
                        runtimeState = baseStateInfo,
                        airborneCap,
                        airborneIntercept,
                        pendingTaskCount = pending.Count,
                        pendingTasks = pending,
                        capStations,
                        plottedHostileCount = plottedHostiles.Count,
                        plottedHostiles
                    });

                    if (obj._taskforce?._airStrikes != null)
                    {
                        for (int a = 0; a < obj._taskforce._airStrikes.Count; a++)
                        {
                            AirStrike s = obj._taskforce._airStrikes[a];
                            if (s == null || !seenStrikeIds.Add(s._id)) continue;

                            bool isScripted = InvokeStaticBool(stateType, "IsScriptedStrike", s);
                            bool isAto = InvokeStaticBool(stateType, "IsAtoPlannedStrike", s);
                            bool reqTanker = InvokeStaticBool(stateType, "StrikeRequiresTanker", s);

                            var targetIds = new List<int>();
                            if (s._initialTargets != null)
                            {
                                for (int ti = 0; ti < s._initialTargets.Count; ti++)
                                    if (s._initialTargets[ti] != null) targetIds.Add(s._initialTargets[ti].UniqueID);
                            }

                            strikes.Add(new
                            {
                                id = s._id,
                                type = s._type.ToString(),
                                state = s.StateMachine?.CurrentStateName ?? string.Empty,
                                isFinished = s._isFinished,
                                retreating = s._retreating,
                                isScripted,
                                isAtoPlanned = isAto,
                                requiresTanker = reqTanker,
                                attackAircraft = s._attackAircraft?.Count ?? 0,
                                attackAircraftToLaunch = s._attackAircraftToLaunch,
                                escortFighters = s._escortFighters?.Count ?? 0,
                                escortFightersToLaunch = s._escortFightersToLaunch,
                                airstrikeRadiusNm = Math.Round(s._airstrikeRadius / UnityPerNmi, 1),
                                targetIds
                            });
                        }
                    }
                }
            }

            return new
            {
                active,
                missionTime = Math.Round(GameTime.missionElapsedTime, 1),
                patchErrors,
                cleanupCounts,
                snapshotJson,
                airbases,
                strikes
            };
        }

        internal static object RunEval(AirOpsEvalPayload payload)
        {
            if (payload == null)
                return new { ok = false, error = "Missing payload" };

            ObjectBase unit = ProbeHelpers.FindUnit(payload.UnitId, payload.UnitName);
            if (unit == null)
                return new { ok = false, error = $"Unit not found: {payload.UnitName ?? payload.UnitId?.ToString()}" };
            if (unit._ai == null || unit._obp?._flightDeck == null)
                return new { ok = false, error = "Unit has no AI or FlightDeck" };

            var actions = new List<string>();
            if (payload.ResetStrikeCooldown)
            {
                FieldInfo fi = typeof(AI).GetField("_airstrikeAllowedTime", ProbeHelpers.AnyFlags);
                fi?.SetValue(unit._ai, 0.0);
                actions.Add("reset_airstrike_cooldown");
            }

            if (payload.RunStrikeCheck)
            {
                MethodInfo mi = typeof(AI).GetMethod("CheckAirstrikeLaunch", ProbeHelpers.AnyFlags);
                mi?.Invoke(unit._ai, null);
                actions.Add("check_airstrike_launch");
            }

            int capResult = -1;
            if (payload.RunCapCheck)
            {
                MethodInfo mi = typeof(AI).GetMethod("CheckCAPLaunch", ProbeHelpers.AnyFlags);
                object r = mi?.Invoke(unit._ai, null);
                if (r is int i) capResult = i;
                actions.Add($"check_cap_launch({capResult})");
            }

            if (payload.RunAirDefenceCheck)
            {
                int assigned = payload.AssignedCapOverride ?? Math.Max(0, capResult);
                MethodInfo mi = typeof(AI).GetMethod("MaintainAirDefence", ProbeHelpers.AnyFlags);
                mi?.Invoke(unit._ai, new object[] { assigned });
                actions.Add($"maintain_air_defence({assigned})");
            }

            bool playerCapLaunched = false;
            if (payload.TestLaunchPlayerCap)
            {
                playerCapLaunched = unit.FlightDeckLaunchCAP(ObjectBaseParameters.UnitRoles.Fighter);
                actions.Add($"player_cap_launch({playerCapLaunched})");
            }

            return new
            {
                ok = true,
                unitId = unit.UniqueID,
                name = unit.DisplayNameShort ?? unit.name,
                actions,
                capResult,
                playerCapLaunched
            };
        }

        private static object ReadAirbaseState(Type stateType, int unitId)
        {
            if (stateType == null) return null;
            FieldInfo fi = stateType.GetField("_airbases", ProbeHelpers.AnyFlags);
            if (!(fi?.GetValue(null) is IDictionary dict) || !dict.Contains(unitId))
                return null;

            object s = dict[unitId];
            if (s == null) return null;
            int replenishing = 0;
            if (ProbeHelpers.GetMember(s, "ReplenishReadyTimes") is IList lst)
                replenishing = lst.Count;

            return new
            {
                initialized = ProbeHelpers.GetMember(s, "Initialized"),
                alert5Quota = ProbeHelpers.GetInt(s, "Alert5Quota"),
                readyAlert5 = ProbeHelpers.GetInt(s, "ReadyAlert5Count"),
                replenishing,
                desiredCap = ProbeHelpers.GetInt(s, "DesiredCapCount"),
                scrubCount = ProbeHelpers.GetInt(s, "ScrubCount"),
                lastScrubReason = ProbeHelpers.GetMember(s, "LastScrubReason")?.ToString() ?? string.Empty,
                lastStrikeKind = ProbeHelpers.GetMember(s, "LastStrikeKind")?.ToString() ?? string.Empty,
                lastTankerRequestTime = Math.Round(ProbeHelpers.GetDouble(s, "LastTankerRequestTime"), 1)
            };
        }

        private static int CountDict(Type type, string fieldName)
        {
            if (type == null) return -1;
            FieldInfo fi = type.GetField(fieldName, ProbeHelpers.AnyFlags);
            if (fi?.GetValue(null) is IDictionary dict)
                return dict.Count;
            return -1;
        }

        private static bool InvokeStaticBool(Type type, string methodName, object arg)
        {
            if (type == null || arg == null) return false;
            MethodInfo mi = type.GetMethod(methodName, ProbeHelpers.AnyFlags);
            return mi?.Invoke(null, new[] { arg }) is bool b && b;
        }
    }
}
