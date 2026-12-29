using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;

namespace SPEAR.QA
{
    internal sealed class AuthorizeSemiAutoPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public bool Formation { get; set; }
        public bool All { get; set; }
    }

    internal sealed class SetSpeedLockPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public bool AllowCombatSpeedControl { get; set; }
    }

    internal static class AiProbe
    {
        private const double HandoverDurationSec = 6.0;
        private const float UnityToFeet = 67.200066f * 3.28084f;

        internal static object RunReport(UnitQueryPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "AI report");
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            if (game == null)
            {
                return new
                {
                    unitId = unit.UniqueID,
                    unitName = unit.DisplayNameFull ?? unit.DisplayNameShort ?? string.Empty,
                    aiActive = false,
                    patchErrors = 0,
                    weaponStatus = unit._weaponStatus.ToString()
                };
            }

            Type aiPlugin = game.GetType("SPEAR.Ai.AiPlugin", false);
            bool aiActive = ProbeHelpers.GetStaticBool(aiPlugin, "IsActive");
            int patchErrors = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(aiPlugin, "PatchErrors"));

            bool canDeconflict = false;
            int datalinkTier = 0;
            try
            {
                canDeconflict = ReactionTime.CanDeconflictTargets(unit);
                datalinkTier = ReactionTime.DatalinkTier(unit);
            }
            catch
            {
                // Ignore if unit lacks reaction state.
            }

            Type aawcType = game.GetType("SPEAR.Ai.AiAawcCoordinator", false);
            bool isC2Isolated = false;
            MethodInfo isIsoMethod = ProbeHelpers.FindStaticMethod(aawcType, "IsUnitC2Isolated", 1);
            if (isIsoMethod != null)
            {
                try
                {
                    isC2Isolated = isIsoMethod.Invoke(null, new object[] { unit }) is bool b && b;
                }
                catch { }
            }

            bool isOnAlert = unit._taskforce != null && unit._taskforce._isOnAlert;
            bool alertSuppressed = false;
            Type ewCounterArm = game.GetType("DynamicEwMod.State.EwCounterArmManager", false);
            MethodInfo suppressMethod = ProbeHelpers.FindStaticMethod(ewCounterArm, "ShouldSuppressRaiseAlertRadarEnable", 1);
            if (suppressMethod != null)
            {
                try
                {
                    alertSuppressed = suppressMethod.Invoke(null, new object[] { unit }) is bool s && s;
                }
                catch { }
            }

            int? lastSatTargetId = null;
            int? lastSatCommitted = null;
            float? lastSatMissileVal = null;
            float? lastSatTorpedoVal = null;
            ReadLastSaturation(game, unit.UniqueID, ref lastSatTargetId, ref lastSatCommitted, ref lastSatMissileVal, ref lastSatTorpedoVal);

            // AWS doctrine snapshot
            string awsMode = null;
            string fastSkimmerPolicy = null;
            string subsonicAshmPolicy = null;
            string aircraftPolicy = null;
            string fezMezMode = null;
            float? mezRadiusNm = null;
            string aawCoordinator = null;
            Type doctrineMgr = game.GetType("SPEAR.Ai.Doctrine.SpearAwsDoctrineManager", false);
            MethodInfo resolveMethod = FindResolveMethod(doctrineMgr, typeof(ObjectBase));
            if (resolveMethod != null)
            {
                object snap = resolveMethod.Invoke(null, new object[] { unit });
                if (snap != null)
                {
                    awsMode = ProbeHelpers.GetString(snap, "AwsMode");
                    fastSkimmerPolicy = ProbeHelpers.GetString(snap, "FastSkimmerPolicy");
                    subsonicAshmPolicy = ProbeHelpers.GetString(snap, "SubsonicAshmPolicy");
                    aircraftPolicy = ProbeHelpers.GetString(snap, "AircraftPolicy");
                    fezMezMode = ProbeHelpers.GetString(snap, "FezMezMode");
                    mezRadiusNm = ProbeHelpers.GetFloat(snap, "MezRadiusNm");
                    aawCoordinator = ProbeHelpers.GetString(snap, "CoordinatorSetting");
                }
            }

            // AAWC & effective MEZ state
            float? effectiveMezRadiusNm = null;
            string activeAawcName = null;
            float? handoverRemainingSec = null;
            List<string> assignedTargets = new List<string>();
            ReadAawcState(aawcType, unit, ref effectiveMezRadiusNm, ref activeAawcName, ref handoverRemainingSec, assignedTargets);

            // Pending Semi-Auto threats for this unit
            List<string> pendingTargets = new List<string>();
            ReadPendingSemiAuto(game, unit.UniqueID, pendingTargets);

            // Evasion tactic, IR thermal, speed-lock, SpeedRequest & CM telemetry
            object evasion = BuildEvasionTelemetry(game, unit);
            object evasionStateCounts = BuildEvasionStateCounts(game);

            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameFull ?? unit.DisplayNameShort ?? string.Empty,
                aiActive,
                patchErrors,
                canDeconflictTargets = canDeconflict,
                datalinkTier,
                isC2Isolated,
                isOnAlert,
                alertSuppressedByEw = alertSuppressed,
                weaponStatus = unit._weaponStatus.ToString(),
                lastSaturationTargetId = lastSatTargetId,
                lastSaturationCommitted = lastSatCommitted,
                lastSaturationMissileValue = lastSatMissileVal,
                lastSaturationTorpedoValue = lastSatTorpedoVal,
                awsMode,
                fastSkimmerPolicy,
                subsonicAshmPolicy,
                aircraftPolicy,
                fezMezMode,
                mezRadiusNm,
                effectiveMezRadiusNm,
                aawCoordinator,
                activeAawcName,
                aawcHandoverRemainingSec = handoverRemainingSec,
                assignedAawcTargets = assignedTargets,
                pendingSemiAutoCount = pendingTargets.Count,
                pendingSemiAutoTargets = pendingTargets,
                evasion,
                evasionStateCounts
            };
        }

        internal static object RunSetSpeedLock(SetSpeedLockPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_speed_lock");
            bool allow = req != null && req.AllowCombatSpeedControl;
            FieldInfo fi = typeof(ObjectBase).GetField("_speedSetByPlayer", ProbeHelpers.AnyFlags);
            if (fi != null)
                fi.SetValue(unit, !allow);
            SpeedRequest sr = unit.Speed != null ? unit.Speed.Request : default;
            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameFull ?? unit.DisplayNameShort ?? string.Empty,
                allowCombatSpeedControl = unit.AllowCombatSpeedControl,
                speedSetByPlayer = fi != null && fi.GetValue(unit) is bool b && b,
                telegraph = unit is Aircraft ac ? ac._telegraph : unit.getTelegraph(),
                speedRequestKind = sr.Kind.ToString(),
                speedRequestValue = sr.Value,
                speedRequestStep = sr.Step
            };
        }

        internal static object RunAuthorizeSemiAuto(AuthorizeSemiAutoPayload req)
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type awsState = game?.GetType("SPEAR.Ai.AiAwsRuntimeState", false);
            if (awsState == null)
            {
                return new
                {
                    authorizedCount = 0,
                    authorizedTargets = new List<string>(),
                    message = "SPEAR.Ai.AiAwsRuntimeState not found."
                };
            }

            ObjectBase targetUnit = null;
            if (req != null && !req.All && (req.UnitId.HasValue || !string.IsNullOrWhiteSpace(req.UnitName)))
                targetUnit = ProbeHelpers.FindUnitOrThrow(req.UnitId, req.UnitName, "authorize_semi_auto");

            IDictionary pending = ProbeHelpers.GetStaticMember(awsState, "PendingThreats") as IDictionary;
            IDictionary authorized = ProbeHelpers.GetStaticMember(awsState, "AuthorizedTargets") as IDictionary;
            Type authEntryType = game.GetType("SPEAR.Ai.AuthorizedClearanceEntry", false);

            var grantedNames = new List<string>();
            var removeKeys = new List<object>();
            int granted = 0;

            if (pending != null && authorized != null && authEntryType != null)
            {
                FieldInfo shipField = authEntryType.GetField("Ship", ProbeHelpers.AnyFlags);
                FieldInfo tgtField = authEntryType.GetField("Target", ProbeHelpers.AnyFlags);
                UnitFormation targetFm = (req != null && req.Formation) ? targetUnit?.Formation : null;
                Taskforce playerTf = Globals._playerTaskforce;

                foreach (DictionaryEntry de in pending)
                {
                    object val = de.Value;
                    if (val == null) continue;
                    ObjectBase ship = ProbeHelpers.GetMember(val, "Ship") as ObjectBase;
                    ObjectBase tgt = ProbeHelpers.GetMember(val, "Target") as ObjectBase;
                    if (ship == null || tgt == null || ship.IsDestroyed || tgt.IsDestroyed)
                    {
                        removeKeys.Add(de.Key);
                        continue;
                    }

                    bool inScope;
                    if (req == null || req.All || targetUnit == null)
                        inScope = ship._taskforce == playerTf;
                    else if (targetFm != null)
                        inScope = ReferenceEquals(ship.Formation, targetFm);
                    else
                        inScope = ReferenceEquals(ship, targetUnit);

                    if (!inScope)
                        continue;

                    if (!authorized.Contains(de.Key))
                    {
                        object entry = Activator.CreateInstance(authEntryType);
                        shipField?.SetValue(entry, ship);
                        tgtField?.SetValue(entry, tgt);
                        authorized[de.Key] = entry;
                        granted++;
                        string tLabel = $"{ship.DisplayNameFull}->{tgt.DisplayNameFull}#{tgt.UniqueID}";
                        grantedNames.Add(tLabel);
                    }
                    removeKeys.Add(de.Key);
                }

                for (int i = 0; i < removeKeys.Count; i++)
                    pending.Remove(removeKeys[i]);
            }

            string scope = (req != null && req.All) || targetUnit == null
                ? "player taskforce"
                : (req.Formation && targetUnit.Formation != null
                    ? (targetUnit.Formation.Name ?? "formation")
                    : targetUnit.DisplayNameFull);

            return new
            {
                authorizedCount = granted,
                authorizedTargets = grantedNames,
                message = $"Authorized {granted} pending Semi-Auto SAM engagement(s) on {scope}."
            };
        }

        private static MethodInfo FindResolveMethod(Type type, Type paramType)
        {
            if (type == null) return null;
            MethodInfo[] methods = type.GetMethods(ProbeHelpers.AnyFlags);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name != "Resolve") continue;
                ParameterInfo[] ps = methods[i].GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType == paramType)
                    return methods[i];
            }
            return null;
        }

        private static void ReadLastSaturation(
            Assembly game,
            int unitId,
            ref int? targetId,
            ref int? committed,
            ref float? missileVal,
            ref float? torpedoVal)
        {
            Type rt = game.GetType("SPEAR.Ai.AiRuntimeState", false);
            IDictionary dict = ProbeHelpers.GetStaticMember(rt, "_lastSaturation") as IDictionary;
            if (dict == null || !dict.Contains(unitId))
                return;

            object snap = dict[unitId];
            if (snap == null || !ProbeHelpers.GetBool(snap, "Valid"))
                return;

            targetId = ProbeHelpers.GetInt(snap, "TargetId");
            committed = ProbeHelpers.GetInt(snap, "CommittedRounds");
            missileVal = ProbeHelpers.GetFloat(snap, "CommittedMissileValue");
            torpedoVal = ProbeHelpers.GetFloat(snap, "CommittedTorpedoValue");
        }

        private static void ReadAawcState(
            Type aawcType,
            ObjectBase unit,
            ref float? effectiveMezRadiusNm,
            ref string activeAawcName,
            ref float? handoverRemainingSec,
            List<string> assignedTargets)
        {
            if (aawcType == null || unit?._taskforce == null)
                return;

            // Ensure cache is freshly populated even if queried while paused.
            MethodInfo ensureMethod = ProbeHelpers.FindStaticMethod(aawcType, "EnsureRefreshed", 1);
            object cache = null;
            if (ensureMethod != null)
            {
                try
                {
                    cache = ensureMethod.Invoke(null, new object[] { unit._taskforce });
                }
                catch { }
            }
            if (cache == null)
            {
                IDictionary caches = ProbeHelpers.GetStaticMember(aawcType, "Caches") as IDictionary;
                if (caches != null && caches.Contains(unit._taskforce))
                    cache = caches[unit._taskforce];
            }
            if (cache == null)
                return;

            // Effective MEZ radius for this unit's formation (or standalone ship).
            if (ProbeHelpers.GetMember(cache, "ActiveMezZones") is IList zones)
            {
                for (int i = 0; i < zones.Count; i++)
                {
                    object z = zones[i];
                    if (z == null) continue;
                    UnitFormation zFm = ProbeHelpers.GetMember(z, "Formation") as UnitFormation;
                    int zShipId = ProbeHelpers.GetInt(z, "StandaloneShipId");
                    if ((unit.Formation != null && ReferenceEquals(zFm, unit.Formation)) ||
                        (unit.Formation == null && zShipId == unit.UniqueID))
                    {
                        effectiveMezRadiusNm = ProbeHelpers.GetFloat(z, "EffectiveRadiusNm");
                        break;
                    }
                }
            }

            IDictionary memberToGroup = ProbeHelpers.GetMember(cache, "MemberToGroup") as IDictionary;
            if (memberToGroup == null || !memberToGroup.Contains(unit.UniqueID))
                return;

            object plan = memberToGroup[unit.UniqueID];
            if (plan == null)
                return;

            ObjectBase aawc = ProbeHelpers.GetMember(plan, "ActiveAawc") as ObjectBase;
            activeAawcName = aawc != null ? (aawc.DisplayNameFull ?? aawc.DisplayNameShort) : null;

            bool inHandover = ProbeHelpers.GetBool(plan, "InHandover");
            if (inHandover)
            {
                double start = Convert.ToDouble(ProbeHelpers.GetMember(plan, "HandoverStartTime") ?? -1.0);
                double rem = start >= 0.0 ? Math.Max(0.0, HandoverDurationSec - (GameTime.missionElapsedTime - start)) : 0.0;
                handoverRemainingSec = (float)rem;
            }
            else
            {
                handoverRemainingSec = 0f;
            }

            if (ProbeHelpers.GetMember(plan, "Assignments") is IDictionary assignments)
            {
                foreach (DictionaryEntry de in assignments)
                {
                    object a = de.Value;
                    if (a == null) continue;
                    int pId = ProbeHelpers.GetInt(a, "PrimaryShooterId");
                    int sId = ProbeHelpers.GetInt(a, "SecondaryShooterId");
                    int tId = ProbeHelpers.GetInt(a, "TargetId");
                    if (pId == unit.UniqueID)
                        assignedTargets.Add($"{tId}:Primary");
                    else if (sId == unit.UniqueID)
                        assignedTargets.Add($"{tId}:Secondary");
                }
            }
        }

        private static void ReadPendingSemiAuto(Assembly game, int unitId, List<string> pendingTargets)
        {
            Type awsState = game.GetType("SPEAR.Ai.AiAwsRuntimeState", false);
            IDictionary pending = ProbeHelpers.GetStaticMember(awsState, "PendingThreats") as IDictionary;
            if (pending == null)
                return;

            foreach (DictionaryEntry de in pending)
            {
                object val = de.Value;
                if (val == null) continue;
                int shipId = ProbeHelpers.GetInt(val, "ShipId");
                if (shipId != unitId) continue;

                ObjectBase tgt = ProbeHelpers.GetMember(val, "Target") as ObjectBase;
                string ammo = ProbeHelpers.GetString(val, "AmmoDisplayName");
                string tName = tgt != null ? (tgt.DisplayNameFull ?? tgt.DisplayNameShort) : "Unknown";
                int tId = ProbeHelpers.GetInt(val, "TargetId");
                pendingTargets.Add($"{tName}#{tId} ({ammo})");
            }
        }

        private static object BuildEvasionTelemetry(Assembly game, ObjectBase unit)
        {
            Aircraft ac = unit as Aircraft;
            SpeedRequest sr = unit.Speed != null ? unit.Speed.Request : default;

            int? maxDryStep = null;
            bool? hasAfterburner = null;
            if (ac != null && ac.Ap != null)
            {
                try { maxDryStep = FuelPlanning.MaxDryStep(ac.Ap); } catch { }
                hasAfterburner = ac.Ap._hasAfterburner;
            }

            float? thrustPercent = null;
            if (ac != null && ac.Motioncontroller != null)
            {
                thrustPercent = ac.Motioncontroller.ThrustPercent;
            }

            // SPEAR.IR thermal inertia snapshot (safe when SPEAR.IR is disabled or absent).
            float? irSmoothedDry = null;
            float? irAbPlume = null;
            float? irNozzleHeat = null;
            Type thermalType = game.GetType("DynamicIrMod.Thermal.TargetThermalEngine", false);
            IDictionary thermalStates = ProbeHelpers.GetStaticMember(thermalType, "_aircraftStates") as IDictionary;
            if (thermalStates != null && thermalStates.Contains(unit.UniqueID))
            {
                object ts = thermalStates[unit.UniqueID];
                if (ts != null)
                {
                    irSmoothedDry = ProbeHelpers.GetFloat(ts, "SmoothedDry");
                    irAbPlume = ProbeHelpers.GetFloat(ts, "AbPlume");
                    irNozzleHeat = ProbeHelpers.GetFloat(ts, "NozzleHeat");
                }
            }

            // AiRuntimeState evasion tactic + speed snapshot + coast timestamps.
            Type rt = game.GetType("SPEAR.Ai.AiRuntimeState", false);
            object tacticObj = null;
            IDictionary tactics = ProbeHelpers.GetStaticMember(rt, "_evasionTactics") as IDictionary;
            if (tactics != null && tactics.Contains(unit.UniqueID))
            {
                object t = tactics[unit.UniqueID];
                if (t != null)
                {
                    object feas = ProbeHelpers.GetMember(t, "LastFeasibility");
                    object feasOut = feas != null ? new
                    {
                        isNotchCapable = ProbeHelpers.GetBool(feas, "IsNotchCapable"),
                        hasClutterNow = ProbeHelpers.GetBool(feas, "HasClutterNow"),
                        canDiveIntoClutter = ProbeHelpers.GetBool(feas, "CanDiveIntoClutter"),
                        recommendedAltMeters = ProbeHelpers.GetFloat(feas, "RecommendedAltMeters"),
                        notchHalfWidthKt = ProbeHelpers.GetFloat(feas, "NotchHalfWidthKt"),
                        currentNotchDepth01 = ProbeHelpers.GetFloat(feas, "CurrentNotchDepth01")
                    } : null;

                    tacticObj = new
                    {
                        mode = ProbeHelpers.GetString(t, "Mode"),
                        threatKind = ProbeHelpers.GetString(t, "ThreatKind"),
                        beamSign = ProbeHelpers.GetFloat(t, "BeamSign"),
                        missileId = ProbeHelpers.GetInt(t, "MissileId"),
                        notchCmFiredForMissileId = ProbeHelpers.GetInt(t, "NotchCmFiredForMissileId"),
                        endgameCmFiredForMissileId = ProbeHelpers.GetInt(t, "EndgameCmFiredForMissileId"),
                        safeFloorMeters = ProbeHelpers.GetFloat(t, "SafeFloorMeters"),
                        commandedAltMeters = ProbeHelpers.GetFloat(t, "CommandedAltMeters"),
                        safeCornerFloorKnots = ProbeHelpers.GetFloat(t, "SafeCornerFloorKnots"),
                        overrodeTelegraph = ProbeHelpers.GetBool(t, "OverrodeTelegraph"),
                        lastEvalTime = Convert.ToDouble(ProbeHelpers.GetMember(t, "LastEvalTime") ?? -1000.0),
                        lastModeChangeTime = Convert.ToDouble(ProbeHelpers.GetMember(t, "LastModeChangeTime") ?? -1.0),
                        timeoutSec = ProbeHelpers.GetFloat(t, "TimeoutSec"),
                        notchFeasibility = feasOut
                    };
                }
            }

            object speedSnapObj = null;
            IDictionary speedSnaps = ProbeHelpers.GetStaticMember(rt, "_evasionSpeeds") as IDictionary;
            if (speedSnaps != null && speedSnaps.Contains(unit.UniqueID))
            {
                object s = speedSnaps[unit.UniqueID];
                if (s != null)
                {
                    object orig = ProbeHelpers.GetMember(s, "OriginalRequest");
                    object cmd = ProbeHelpers.GetMember(s, "CommandedRequest");
                    speedSnapObj = new
                    {
                        hasEntry = ProbeHelpers.GetBool(s, "HasEntry"),
                        overrodeSpeed = ProbeHelpers.GetBool(s, "OverrodeSpeed"),
                        originalKind = orig != null ? ProbeHelpers.GetString(orig, "Kind") : null,
                        originalValue = orig != null ? ProbeHelpers.GetFloat(orig, "Value") : 0f,
                        originalStep = orig != null ? ProbeHelpers.GetInt(orig, "Step") : 0,
                        commandedKind = cmd != null ? ProbeHelpers.GetString(cmd, "Kind") : null,
                        commandedValue = cmd != null ? ProbeHelpers.GetFloat(cmd, "Value") : 0f,
                        commandedStep = cmd != null ? ProbeHelpers.GetInt(cmd, "Step") : 0,
                        originalTelegraph = ProbeHelpers.GetInt(s, "OriginalTelegraph"),
                        commandedTelegraph = ProbeHelpers.GetInt(s, "CommandedTelegraph"),
                        overrodeTelegraph = ProbeHelpers.GetBool(s, "OverrodeTelegraph")
                    };
                }
            }

            double? threatLastSeen = TryGetDictDouble(ProbeHelpers.GetStaticMember(rt, "_evasionThreatLastSeen") as IDictionary, unit.UniqueID);
            double? entryFirstSeen = TryGetDictDouble(ProbeHelpers.GetStaticMember(rt, "_evasionEntryFirstSeen") as IDictionary, unit.UniqueID);

            // Auto-flare budget entries for this unit across mounts.
            int autoFlaresFired = 0;
            Type cmPatch = game.GetType("SPEAR.Ai.Patches.CountermeasureGatingPatch", false);
            IDictionary flareBudget = ProbeHelpers.GetStaticMember(cmPatch, "_autoFlaresAgainst") as IDictionary;
            if (flareBudget != null)
            {
                foreach (DictionaryEntry de in flareBudget)
                {
                    if (de.Key is long budgetKey)
                    {
                        int mountKey = (int)(budgetKey >> 32);
                        if ((mountKey >> 8) == unit.UniqueID)
                            autoFlaresFired += Convert.ToInt32(de.Value);
                    }
                }
            }

            // Per-mount WeaponSystemChaff state (native cooldowns & rounds).
            var chaffMounts = new List<object>();
            List<WeaponSystemChaff> chaffList = unit._obp?._chaffWeapons;
            if (chaffList != null)
            {
                for (int i = 0; i < chaffList.Count; i++)
                {
                    WeaponSystemChaff ws = chaffList[i];
                    if (ws == null) continue;
                    chaffMounts.Add(new
                    {
                        index = i,
                        systemName = ws._systemName ?? string.Empty,
                        ammoName = ws._ammoInUse?._ap?._ammunitionFileName ?? string.Empty,
                        isReloading = ws._isReloading,
                        isEmpty = ws._isEmpty,
                        reloadTimeSec = Convert.ToDouble(ProbeHelpers.GetMember(ws, "_reloadTime") ?? 0.0),
                        timeToNextLaunchSec = ws._timeToNextLaunch,
                        roundsLeftChaff = ws.RoundsLeft(DecoyBand.Chaff),
                        roundsLeftFlare = ws.RoundsLeft(DecoyBand.Flare)
                    });
                }
            }

            return new
            {
                currentState = unit.StateMachine?.CurrentState?.GetType().Name ?? string.Empty,
                currentOrderText = unit.CurrentOrderText?.Value ?? string.Empty,
                playerCommandOverride = unit._playerCommandOverride,
                allowCombatSpeedControl = unit.AllowCombatSpeedControl,
                telegraph = ac != null ? ac._telegraph : unit.getTelegraph(),
                maxDryStep,
                hasAfterburner,
                speedRequestKind = sr.Kind.ToString(),
                speedRequestValue = sr.Value,
                speedRequestStep = sr.Step,
                desiredAltitudeFeet = unit.DesiredAltitude.Value * UnityToFeet,
                thrustPercent,
                irSmoothedDry,
                irAbPlume,
                irNozzleHeat,
                threatLastSeen,
                entryFirstSeen,
                autoFlaresFired,
                tactic = tacticObj,
                speedSnapshot = speedSnapObj,
                chaffMounts
            };
        }

        private static object BuildEvasionStateCounts(Assembly game)
        {
            Type rt = game.GetType("SPEAR.Ai.AiRuntimeState", false);
            Type cmPatch = game.GetType("SPEAR.Ai.Patches.CountermeasureGatingPatch", false);
            return new
            {
                tactics = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(rt, "_evasionTactics")),
                speeds = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(rt, "_evasionSpeeds")),
                lastSeen = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(rt, "_evasionThreatLastSeen")),
                entryFirstSeen = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(rt, "_evasionEntryFirstSeen")),
                autoFlareBudgetEntries = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(cmPatch, "_autoFlaresAgainst"))
            };
        }

        private static double? TryGetDictDouble(IDictionary dict, int key)
        {
            if (dict == null || !dict.Contains(key))
                return null;
            object v = dict[key];
            return v != null ? (double?)Convert.ToDouble(v) : null;
        }
    }
}
