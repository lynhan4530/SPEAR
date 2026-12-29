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

    internal sealed class SetPlayerOverridePayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public bool Override { get; set; }
    }

    internal sealed class SetAircraftTelegraphPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public int Telegraph1Based { get; set; }
    }

    internal sealed class OpticalGateQueryPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public int? TargetUnitId { get; set; }
        public string TargetUnitName { get; set; }
        public string AmmoId { get; set; }
    }

    internal sealed class SetCloudHeightsPayload
    {
        public float CloudBaseMeters { get; set; }
        public float CloudTopMeters { get; set; }
        public string CloudsCoverage { get; set; }
    }

    internal sealed class SetBombProfilePayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public string Profile { get; set; }
    }

    internal sealed class SpawnTestAirStrikePayload
    {
        public int? BaseUnitId { get; set; }
        public string BaseUnitName { get; set; }
        public int? TargetUnitId { get; set; }
        public string TargetUnitName { get; set; }
        public string StrikeType { get; set; } = "Bomb";
        public string[] ForceLoadouts { get; set; }
        public float? AirstrikeRadiusNm { get; set; }
        public int? MaxVehicles { get; set; }
        public bool? SkipReadyUp { get; set; }
        public bool? AllowPartial { get; set; }
    }

    internal sealed class SetAircraftFuelPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public float? FuelFraction { get; set; }
        public float? FuelKg { get; set; }
    }

    internal sealed class SetAswTestStatePayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public bool? SprintAndDriftDoctrine { get; set; }
        public bool? BafflesClearingDoctrine { get; set; }
        public double? FastForwardStateStartSec { get; set; }
        public double? LastBafflesClearingTimeOffsetSec { get; set; }
        public int? InjectDummyInvestigatorUnitId { get; set; }
        public bool? ClearDummyInvestigators { get; set; }
        public int? ObjectToClassifyUnitId { get; set; }
        public int? ObjectToIdentifyUnitId { get; set; }
        public int? ObjectToAttackUnitId { get; set; }
        public string StationRole { get; set; }
        public string ForceStateName { get; set; }
        public float? ClearInternalContactUnitId { get; set; }
        public bool? ClearThreateningTorpedo { get; set; }
    }

    internal sealed class SetAswPatrolTestStatePayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public int? PassiveSonobuoyAmmo { get; set; }
        public int? ActiveSonobuoyAmmo { get; set; }
        public bool? FastForwardDropCooldown { get; set; }
        public string WeaponStatus { get; set; }
        public bool? Emcon { get; set; }
        public bool? ExcludeFromAIRadarRoutine { get; set; }
        public float? MutateApGainFactor { get; set; }
        public bool? ClearEngageTasks { get; set; }
        public bool? ClearAswAssignments { get; set; }
        public bool? ResetAllAswRuntime { get; set; }
        public bool? ForceEnterMaritimePatrol { get; set; }
        public bool? ProbeLaySonobouysCycle { get; set; }
        public bool? ProbeLayActiveBuoy { get; set; }
    }

    internal sealed class IdentifyContactProbePayload
    {
        public int? AircraftUnitId { get; set; }
        public string AircraftUnitName { get; set; }
        public int? TargetUnitId { get; set; }
        public string TargetUnitName { get; set; }
        public bool Surface { get; set; }
    }

    internal sealed class AswAssignmentCheckPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
        public bool Formation { get; set; }
        public bool ForcePlotTarget { get; set; }
        public int? TargetUnitId { get; set; }
        public string Relationship { get; set; }
        public bool ClearAssignmentsFirst { get; set; }
    }

    internal sealed class ExpendArmsPayload
    {
        public int? UnitId { get; set; }
        public string UnitName { get; set; }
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
            object signatureDiscipline = BuildSignatureDisciplineTelemetry(game, unit);
            bool delegateJammerPositioningToAi = ProbeHelpers.GetStaticBool(
                game.GetType("DynamicEwMod.Patches.RacetrackOrbitPatch", false),
                "DelegateJammerPositioningToAi");
            object ewRacetrack = BuildEwRacetrackTelemetry(game, unit);
            object shipChaffTurn = BuildShipChaffTurnTelemetry(game, unit);
            object heloEvasion = BuildHeloEvasionTelemetry(game, unit);
            object defenseCacheCounts = BuildDefenseCacheCounts(game);
            object laserAndStrike = BuildLaserAndStrikeTelemetry(game, unit);
            object strikeSupport = BuildStrikeSupportTelemetry(game, unit);

            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameFull ?? unit.DisplayNameShort ?? string.Empty,
                aiActive,
                patchErrors,
                delegateJammerPositioningToAi,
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
                evasionStateCounts,
                signatureDiscipline,
                ewRacetrack,
                shipChaffTurn,
                heloEvasion,
                defenseCacheCounts,
                laserAndStrike,
                strikeSupport
            };
        }

        internal static object RunSetPlayerOverride(SetPlayerOverridePayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_player_override");
            unit._playerCommandOverride = req != null && req.Override;
            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameFull ?? unit.DisplayNameShort ?? string.Empty,
                playerCommandOverride = unit._playerCommandOverride,
                currentState = unit.StateMachine?.CurrentState?.GetType().Name ?? string.Empty
            };
        }

        internal static object RunSetAircraftTelegraph(SetAircraftTelegraphPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_aircraft_telegraph");
            if (!(unit is Aircraft ac))
                throw new InvalidOperationException($"Unit '{unit.DisplayNameFull}' is not an aircraft.");

            int step = req != null ? req.Telegraph1Based : 1;
            ac.setTelegraph(step);
            SpeedRequest sr = ac.Speed != null ? ac.Speed.Request : default;
            return new
            {
                unitId = ac.UniqueID,
                unitName = ac.DisplayNameFull ?? ac.DisplayNameShort ?? string.Empty,
                telegraph = ac._telegraph,
                maxDryStep = ac.Ap != null ? (int?)FuelPlanning.MaxDryStep(ac.Ap) : null,
                speedRequestKind = sr.Kind.ToString(),
                speedRequestValue = sr.Value,
                speedRequestStep = sr.Step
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

        private static object BuildSignatureDisciplineTelemetry(Assembly game, ObjectBase unit)
        {
            Type rcsMgr = game.GetType("DynamicRcsMod.Core.DynamicRcsManager", false);
            bool hasProfile = false;
            bool isStealthAirframe = false;
            int internalBayCount = 0;
            bool lastBayOpen = false;
            bool lastBayPhysicallyOpen = false;
            float lastBayHoldRemaining = 0f;

            IDictionary profiles = ProbeHelpers.GetStaticMember(rcsMgr, "Profiles") as IDictionary;
            if (profiles != null && profiles.Contains(unit.UniqueID))
            {
                object p = profiles[unit.UniqueID];
                if (p != null)
                {
                    hasProfile = true;
                    isStealthAirframe = ProbeHelpers.GetBool(p, "IsStealthAirframe");
                    internalBayCount = ProbeHelpers.CountEnumerable(ProbeHelpers.GetMember(p, "InternalBaySystems"));
                    lastBayOpen = ProbeHelpers.GetBool(p, "LastBayOpen");
                    lastBayPhysicallyOpen = ProbeHelpers.GetBool(p, "LastBayPhysicallyOpen");
                    lastBayHoldRemaining = ProbeHelpers.GetFloat(p, "LastBayHoldRemaining");
                }
            }

            MethodInfo isBayMethod = ProbeHelpers.FindStaticMethod(rcsMgr, "IsInternalBay", 1);
            var hardpoints = new List<object>();
            List<WeaponSystemHardpoint> hps = unit._obp?._hardpointWeapons;
            if (hps != null)
            {
                for (int i = 0; i < hps.Count; i++)
                {
                    WeaponSystemHardpoint hp = hps[i];
                    if (hp == null) continue;
                    bool isBay = false;
                    if (isBayMethod != null)
                    {
                        try { isBay = isBayMethod.Invoke(null, new object[] { hp }) is bool b && b; } catch { }
                    }
                    float maxRangeUnity = hp._takenEngageTask != null ? hp._takenEngageTask.MaxRange : 0f;
                    hardpoints.Add(new
                    {
                        sectionName = hp._sectionName ?? string.Empty,
                        systemName = hp._systemName ?? string.Empty,
                        isInternalBay = isBay,
                        systemState = hp._systemState.ToString(),
                        engageState = hp._engageState.ToString(),
                        distanceToTargetNm = hp._distanceToTarget / 27.559496f,
                        maxRangeNm = maxRangeUnity / 27.559496f
                    });
                }
            }

            return new
            {
                hasRcsProfile = hasProfile,
                isStealthAirframe,
                internalBayCount,
                lastBayOpen,
                lastBayPhysicallyOpen,
                lastBayHoldRemaining,
                hardpoints
            };
        }

        private static object BuildEwRacetrackTelemetry(Assembly game, ObjectBase unit)
        {
            if (!(unit is Aircraft ac))
                return null;

            Type rtMgr = game.GetType("DynamicEwMod.State.EwRacetrackManager", false);
            MethodInfo tryGetCfg = ProbeHelpers.FindStaticMethod(rtMgr, "TryGetConfig", 2);
            if (tryGetCfg == null)
                return null;

            object[] args = new object[] { ac, null };
            bool found = false;
            try { found = tryGetCfg.Invoke(null, args) is bool b && b; } catch { }
            if (!found || args[1] == null)
                return new { hasConfig = false };

            object cfg = args[1];
            object centerObj = ProbeHelpers.GetMember(cfg, "CenterUnity");
            float[] center = null;
            if (centerObj is UnityEngine.Vector3 v)
                center = new[] { v.x, v.y, v.z };

            return new
            {
                hasConfig = true,
                enabledAtLastWaypoint = ProbeHelpers.GetBool(cfg, "EnabledAtLastWaypoint"),
                isGroupActiveInRacetrack = ProbeHelpers.GetBool(cfg, "IsGroupActiveInRacetrack"),
                hasLiveCenter = ProbeHelpers.GetBool(cfg, "HasLiveCenter"),
                preset = ProbeHelpers.GetString(cfg, "Preset"),
                orientationMode = ProbeHelpers.GetString(cfg, "OrientationMode"),
                centerUnity = center,
                waypointCount = ac.GetNumberOfWaypoints()
            };
        }

        private static object BuildShipChaffTurnTelemetry(Assembly game, ObjectBase unit)
        {
            if (!(unit is Vessel vessel))
                return null;

            float windOriginDeg = 0f;
            float windSpeedKt = 0f;
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudsManager cm = Singleton<CloudsManager>.Instance;
                windOriginDeg = cm.GetWindOriginAzimuth();
                windSpeedKt = cm.GetWindSpeedInKnots();
            }

            ICourseCommand cc = vessel.CourseCommand?.Value;
            float? demandedCourseDeg = null;
            if (cc is SetCourse sc)
                demandedCourseDeg = sc.Course.Value;

            IState cur = vessel.StateMachine?.CurrentState;
            bool inChaffState = cur != null && cur.GetType().Name == "ShipChaffSeductionTurn";

            return new
            {
                inChaffTurnState = inChaffState,
                headingDeg = vessel.Heading.Value,
                speedKnots = vessel._velocityInKnots,
                performingAirOps = vessel._performingAirOps,
                courseCommandType = cc != null ? cc.GetType().Name : string.Empty,
                demandedCourseDeg,
                windOriginDeg,
                windSpeedKt,
                missileId = inChaffState ? (int?)ProbeHelpers.GetInt(cur, "_missileId") : null,
                chaffTriggeredForMissileId = inChaffState ? (int?)ProbeHelpers.GetInt(cur, "_chaffTriggeredForMissileId") : null,
                ownsCourseCommand = inChaffState ? (bool?)ProbeHelpers.GetBool(cur, "_ownsCourseCommand") : null
            };
        }

        private static object BuildHeloEvasionTelemetry(Assembly game, ObjectBase unit)
        {
            if (!(unit is Helicopter helo))
                return null;

            float altMeters = helo.getHeightInMeters();
            float terrainMeters = 0f;
            try
            {
                float tU = TerrainUtils.GetHeightAt(helo._geoPosition, log: false, isCalledFromJob: false, demPeak: true);
                if (float.IsFinite(tU) && tU > 0f)
                    terrainMeters = tU / 0.0148809375f;
            }
            catch { }

            IState cur = helo.StateMachine?.CurrentState;
            bool inHeloEvade = cur != null && cur.GetType().Name == "HeloMissileEvasion";

            return new
            {
                inHeloEvasionState = inHeloEvade,
                isInFlight = helo._isInFlight,
                altMeters,
                terrainMeters,
                aglMeters = Math.Max(0f, altMeters - terrainMeters),
                desiredAltMeters = helo.DesiredAltitude.Value / 0.0148809375f,
                headingDeg = helo.Heading.Value,
                missileId = inHeloEvade ? (int?)ProbeHelpers.GetInt(cur, "_missileId") : null,
                cmFiredForMissileId = inHeloEvade ? (int?)ProbeHelpers.GetInt(cur, "_cmFiredForMissileId") : null,
                savedAltUnity = inHeloEvade ? (float?)ProbeHelpers.GetFloat(cur, "_savedAltUnity") : null,
                savedCmdPosValid = inHeloEvade ? (bool?)ProbeHelpers.GetBool(cur, "_savedCmdPosValid") : null
            };
        }

        private static object BuildDefenseCacheCounts(Assembly game)
        {
            Type sig = game.GetType("SPEAR.Ai.Patches.SignatureDisciplinePatch", false);
            Type ew = game.GetType("SPEAR.Ai.Patches.EwStandoffAndAntiArmPatch", false);
            Type wx = game.GetType("SPEAR.Ai.Patches.WeatherStrikePatch", false);
            Type buddy = game.GetType("SPEAR.Ai.Patches.LaserGuardAndBuddyPatch", false);
            Type sead = game.GetType("SPEAR.Ai.Patches.SeadAndEscortPatch", false);
            Type tanker = game.GetType("SPEAR.Ai.Patches.AewAndTankerSupportPatch", false);
            return new
            {
                signatureLastCheck = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(sig, "_lastCheckTime")),
                ewLastShift = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(ew, "_lastStandoffShiftTime")),
                weatherAmmoFactsCache = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(wx, "_ammoFactsCache")),
                buddyAssignments = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(buddy, "_buddyAssignments")),
                buddyLastSearch = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(buddy, "_lastBuddySearchTime")),
                seadStates = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(sead, "_seadStates")),
                plannedEscorts = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(sead, "_plannedEscortCounts")),
                escortStaging = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(sead, "_escortStagingStrikes")),
                preBingoCheckCache = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(tanker, "_lastPreBingoCheckTime")),
                preBingoOrderCache = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(tanker, "_lastPreBingoOrderTime"))
            };
        }

        private static object BuildLaserAndStrikeTelemetry(Assembly game, ObjectBase unit)
        {
            const float MetersPerUnity = 67.200066f;
            const float UnityPerNmi = 27.559496f;

            string clouds = Singleton<SeaPower.Environment>.InstanceExists()
                ? Singleton<SeaPower.Environment>.Instance.CloudsCoverage ?? string.Empty
                : string.Empty;
            float cloudBaseM = 0f;
            float cloudTopM = 0f;
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudParameters cp = Singleton<CloudsManager>.Instance.getCloudParameters();
                if (cp != null)
                {
                    cloudBaseM = cp._cloudLayerBlendStartHeight * MetersPerUnity;
                    cloudTopM = cp._cloudLayerBlendEndHeight * MetersPerUnity;
                }
            }
            float sunlight = Singleton<DynamicSky>.InstanceExists()
                ? Singleton<DynamicSky>.Instance.getSunlightIntensity()
                : 1f;

            var laserPods = new List<object>();
            if (unit._obp?._laserSystems != null)
            {
                for (int i = 0; i < unit._obp._laserSystems.Count; i++)
                {
                    SensorSystemLaserDesignator ld = unit._obp._laserSystems[i];
                    if (ld == null) continue;
                    var tIds = new List<int>();
                    var tNames = new List<string>();
                    if (ld._associatedTargets != null)
                    {
                        for (int t = 0; t < ld._associatedTargets.Count; t++)
                        {
                            ObjectBase tgt = ld._associatedTargets[t];
                            if (tgt == null) continue;
                            tIds.Add(tgt.UniqueID);
                            tNames.Add(tgt.DisplayNameShort ?? string.Empty);
                        }
                    }
                    laserPods.Add(new
                    {
                        systemName = ld._systemName ?? string.Empty,
                        isOn = ld.IsOn.Value,
                        inoperable = ld.Inoperable.Value,
                        isDestroyed = ld.IsDestroyed,
                        nightCapable = ld._nightCapable,
                        maxRangeNm = ld._maxRange / UnityPerNmi,
                        targetChannels = ld._targetChannels,
                        associatedCount = tIds.Count,
                        associatedTargetIds = tIds,
                        associatedTargetNames = tNames
                    });
                }
            }

            Aircraft ac = unit as Aircraft;
            bool cmdPosOverride = ac?.Motioncontroller != null && ac.Motioncontroller.commandPositionOverride;
            float[] cmdPosWorld = null;
            if (ac?.Motioncontroller != null)
            {
                UnityEngine.Vector3 cp = ac.Motioncontroller.CommandPosition;
                cmdPosWorld = new[] { cp.x, cp.y, cp.z };
            }

            string escSubState = null;
            if (ac?.StateMachine?.CurrentState is AircraftStates.EngageSurfaceContact esc)
            {
                escSubState = esc.escStateMachine?.CurrentStateName;
            }

            bool isSelfDesignating = false;
            if (unit._alignmentTasks != null)
            {
                for (int i = 0; i < unit._alignmentTasks.Count; i++)
                {
                    AlignUnitToTarget task = unit._alignmentTasks[i];
                    if (task != null && task._isGuidingWeapon && task._guidedWeapon != null && task._guidedWeapon.IsSelfDesignatedLaserShot)
                    {
                        isSelfDesignating = true;
                        break;
                    }
                }
            }

            object activeBuddy = null;
            Type buddyType = game.GetType("SPEAR.Ai.Patches.LaserGuardAndBuddyPatch", false);
            if (ProbeHelpers.GetStaticMember(buddyType, "_buddyAssignments") is IDictionary buddyDict &&
                buddyDict.Contains(unit.UniqueID))
            {
                object a = buddyDict[unit.UniqueID];
                if (a != null)
                {
                    SensorSystemLaserDesignator pod = ProbeHelpers.GetMember(a, "Pod") as SensorSystemLaserDesignator;
                    activeBuddy = new
                    {
                        targetUnitId = ProbeHelpers.GetInt(a, "TargetUnitId"),
                        podName = pod?._systemName ?? string.Empty,
                        lastWeaponSeenTime = Convert.ToDouble(ProbeHelpers.GetMember(a, "LastWeaponSeenTime") ?? 0.0)
                    };
                }
            }

            var strikes = new List<object>();
            Type seadType = game.GetType("SPEAR.Ai.Patches.SeadAndEscortPatch", false);
            IDictionary seadDict = ProbeHelpers.GetStaticMember(seadType, "_seadStates") as IDictionary;
            if (unit._taskforce?._airStrikes != null)
            {
                for (int i = 0; i < unit._taskforce._airStrikes.Count; i++)
                {
                    AirStrike s = unit._taskforce._airStrikes[i];
                    if (s == null) continue;
                    var currentTargetIds = new List<int>();
                    if (s._currentTargets != null)
                    {
                        for (int t = 0; t < s._currentTargets.Count; t++)
                        {
                            if (s._currentTargets[t] != null)
                                currentTargetIds.Add(s._currentTargets[t].UniqueID);
                        }
                    }
                    object seadState = null;
                    if (seadDict != null && seadDict.Contains(s._id))
                    {
                        object sd = seadDict[s._id];
                        if (sd != null)
                        {
                            seadState = new
                            {
                                loiterStartTime = Convert.ToDouble(ProbeHelpers.GetMember(sd, "LoiterStartTime") ?? 0.0),
                                loiterEndTime = Convert.ToDouble(ProbeHelpers.GetMember(sd, "LoiterEndTime") ?? 0.0),
                                approachHeadingDeg = ProbeHelpers.GetFloat(sd, "ApproachHeadingDeg")
                            };
                        }
                    }
                    strikes.Add(new
                    {
                        id = s._id,
                        type = s._type.ToString(),
                        isFinished = s._isFinished,
                        retreating = s._retreating,
                        isSupporting = s._isSupportingAirstrike,
                        supportingCount = s._supportingAirstrikes?.Count ?? 0,
                        airstrikeRadiusNm = s._airstrikeRadius / UnityPerNmi,
                        currentTargetIds,
                        chosenLoadout = s._airstrikeChosenLoadout ?? string.Empty,
                        loadoutsPool = s._airstrikeLoadoutsPool != null ? new List<string>(s._airstrikeLoadoutsPool) : new List<string>(),
                        attackAircraftCount = s._attackAircraft?.Count ?? 0,
                        attackAircraftToLaunch = s._attackAircraftToLaunch,
                        escortFightersCount = s._escortFighters?.Count ?? 0,
                        escortFightersToLaunch = s._escortFightersToLaunch,
                        seadState,
                        state = s.StateMachine?.CurrentState?.GetType().Name ?? string.Empty
                    });
                }
            }

            return new
            {
                clouds,
                cloudBaseMeters = cloudBaseM,
                cloudTopMeters = cloudTopM,
                sunlightIntensity = sunlight,
                altMeters = unit.getHeightInMeters(),
                desiredAltMeters = unit.DesiredAltitude.Value * MetersPerUnity,
                commandPositionOverride = cmdPosOverride,
                commandPositionWorld = cmdPosWorld,
                escSubState,
                bombAttackProfile = ac != null ? ac.AircraftBombAttackProfileDoctrine.Value.ToString() : null,
                isSelfDesignating,
                bestPodRangeNm = unit.BestOperableLaserDesignatorRange() / UnityPerNmi,
                laserPods,
                activeBuddy,
                taskforceAirStrikes = strikes
            };
        }

        internal static object RunProbeOpticalGate(OpticalGateQueryPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "probe_optical_gate unit");
            ObjectBase target = ProbeHelpers.FindUnitOrThrow(req?.TargetUnitId, req?.TargetUnitName, "probe_optical_gate target");
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            if (game == null)
                throw new InvalidOperationException("SPEAR.Game assembly not loaded.");

            const float MetersPerUnity = 67.200066f;
            const float UnityPerNmi = 27.559496f;

            // Compute exact localDirY relative to 12-deg ventral mask (sin(12 deg) = 0.2079117).
            UnityEngine.Vector3 toTarget = target.transform.position - unit.transform.position;
            float distNm = toTarget.magnitude / UnityPerNmi;
            float localDirY = toTarget.sqrMagnitude > 1e-6f
                ? unit.transform.InverseTransformDirection(toTarget.normalized).y
                : 0f;
            bool isMasked = unit.isAirTarget() && localDirY > 0.2079117f;

            bool canDesignate = false;
            string desFlags = "None";
            string bestPodName = null;
            Type laserHelpers = game.GetType("SPEAR.Seeker.Patches.LaserSeekerHelpers", false);
            MethodInfo canDesMethod = ProbeHelpers.FindStaticMethod(laserHelpers, "CanUnitDesignateTarget", 4);
            if (canDesMethod != null)
            {
                object[] args = new object[] { unit, target, null, null };
                try
                {
                    canDesignate = canDesMethod.Invoke(null, args) is bool b && b;
                    desFlags = args[2]?.ToString() ?? "None";
                    if (args[3] is SensorSystemLaserDesignator ld)
                        bestPodName = ld._systemName;
                }
                catch { }
            }

            bool? canTvEngage = null;
            string tvFlags = null;
            float? tvContrast = null;
            float? seekerLimitNm = null;
            bool? isLoalBomb = null;
            if (!string.IsNullOrWhiteSpace(req?.AmmoId))
            {
                Ammunition ammo = unit.getAmmunitionByName(req.AmmoId.Trim());
                AmmunitionParameters ap = ammo?._ap;
                if (ap != null)
                {
                    MethodInfo limitMethod = typeof(ObjectBase).GetMethod("GetWeaponSeekerLimit", ProbeHelpers.AnyFlags);
                    if (limitMethod != null)
                    {
                        try
                        {
                            var guid = ap.GuidanceTypeForTarget(target);
                            object limObj = limitMethod.Invoke(unit, new object[] { target, ammo, guid });
                            if (limObj is float limU)
                                seekerLimitNm = limU > 1e6f ? (float?)float.PositiveInfinity : limU / UnityPerNmi;
                        }
                        catch { }
                    }

                    Type seekerMgr = game.GetType("SPEAR.Seeker.State.SeekerStateManager", false);
                    object optCls = ProbeHelpers.GetStaticMember(seekerMgr, "OpticalClassifier");
                    MethodInfo isLoalMethod = optCls?.GetType().GetMethod("IsLoalLaserBomb", ProbeHelpers.AnyFlags);
                    if (isLoalMethod != null)
                    {
                        try
                        {
                            isLoalBomb = isLoalMethod.Invoke(optCls, new object[] { ap._ammunitionFileName, ap._type == Ammunition.Type.Bomb }) is bool lb && lb;
                        }
                        catch { }
                    }

                    Type tvHelpers = game.GetType("SPEAR.Seeker.Patches.TvSeekerHelpers", false);
                    MethodInfo canTvMethod = ProbeHelpers.FindStaticMethod(tvHelpers, "CanTvAmmoEngageTarget", 5);
                    if (canTvMethod != null)
                    {
                        object[] args = new object[] { unit, ap, target, null, null };
                        try
                        {
                            canTvEngage = canTvMethod.Invoke(null, args) is bool tb && tb;
                            tvFlags = args[3]?.ToString() ?? "None";
                            tvContrast = args[4] != null ? (float?)Convert.ToSingle(args[4]) : null;
                        }
                        catch { }
                    }
                }
            }

            return new
            {
                unitId = unit.UniqueID,
                targetUnitId = target.UniqueID,
                distNm,
                altDiffMeters = (unit.transform.position.y - target.transform.position.y) * MetersPerUnity,
                localDirY,
                isPodMasked12Deg = isMasked,
                canUnitDesignateTarget = canDesignate,
                designatorFlags = desFlags,
                bestPodName,
                bestPodRangeNm = unit.BestOperableLaserDesignatorRange() / UnityPerNmi,
                ammoId = req?.AmmoId,
                weaponSeekerLimitNm = seekerLimitNm.HasValue && float.IsInfinity(seekerLimitNm.Value) ? (float?)99999f : seekerLimitNm,
                weaponSeekerLimitInfinite = seekerLimitNm.HasValue && float.IsInfinity(seekerLimitNm.Value),
                isLoalLaserBomb = isLoalBomb,
                canTvAmmoEngageTarget = canTvEngage,
                tvFlags,
                tvContrastMultiplier = tvContrast
            };
        }

        internal static object RunSetCloudHeights(SetCloudHeightsPayload req)
        {
            const float MetersPerUnity = 67.200066f;
            const float UnityPerMeter = 0.0148809375f;

            if (!string.IsNullOrWhiteSpace(req?.CloudsCoverage) && Singleton<SeaPower.Environment>.InstanceExists())
            {
                Singleton<SeaPower.Environment>.Instance.changeCloudsCoverage(req.CloudsCoverage.Trim());
                if (Singleton<DynamicSky>.InstanceExists())
                    Singleton<DynamicSky>.Instance.ForceUpdate();
            }

            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudParameters cp = Singleton<CloudsManager>.Instance.getCloudParameters();
                if (cp != null && req != null && req.CloudBaseMeters > 0f)
                {
                    float topM = req.CloudTopMeters > req.CloudBaseMeters + 50f ? req.CloudTopMeters : req.CloudBaseMeters + 1200f;
                    cp._cloudLayerBlendStartHeight = req.CloudBaseMeters * UnityPerMeter;
                    cp._cloudLayerBlendEndHeight = topM * UnityPerMeter;
                }
            }

            // Force SPEAR.Seeker environment snapshot refresh immediately.
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type mgr = game?.GetType("SPEAR.Seeker.State.SeekerStateManager", false);
            FieldInfo envTimeFi = mgr?.GetField("_cachedEnvTime", ProbeHelpers.AnyFlags);
            envTimeFi?.SetValue(null, double.NegativeInfinity);
            MethodInfo capMi = ProbeHelpers.FindStaticMethod(mgr, "CaptureEnvironmentSnapshot", 1);
            capMi?.Invoke(null, new object[] { true });

            float actualBaseM = 0f;
            float actualTopM = 0f;
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudParameters cp = Singleton<CloudsManager>.Instance.getCloudParameters();
                if (cp != null)
                {
                    actualBaseM = cp._cloudLayerBlendStartHeight * MetersPerUnity;
                    actualTopM = cp._cloudLayerBlendEndHeight * MetersPerUnity;
                }
            }

            return new
            {
                clouds = Singleton<SeaPower.Environment>.InstanceExists() ? Singleton<SeaPower.Environment>.Instance.CloudsCoverage : string.Empty,
                cloudBaseMeters = actualBaseM,
                cloudTopMeters = actualTopM
            };
        }

        internal static object RunSetBombProfile(SetBombProfilePayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_bomb_profile");
            if (!(unit is Aircraft ac))
                throw new InvalidOperationException($"Unit '{unit.DisplayNameFull}' is not an aircraft.");

            if (!Enum.TryParse(req?.Profile ?? "Automatic", ignoreCase: true, out TacticalDoctrine.AircraftBombAttackProfile profile))
                throw new ArgumentException($"Invalid bomb attack profile '{req?.Profile}'.");

            ac.AircraftBombAttackProfileDoctrine.Value = profile;
            return new
            {
                unitId = ac.UniqueID,
                unitName = ac.DisplayNameShort ?? string.Empty,
                bombAttackProfile = ac.AircraftBombAttackProfileDoctrine.Value.ToString()
            };
        }

        internal static object RunSpawnTestAirStrike(SpawnTestAirStrikePayload req)
        {
            ObjectBase airbase = ProbeHelpers.FindUnitOrThrow(req?.BaseUnitId, req?.BaseUnitName, "spawn_test_airstrike base");
            ObjectBase target = ProbeHelpers.FindUnitOrThrow(req?.TargetUnitId, req?.TargetUnitName, "spawn_test_airstrike target");

            if (!Enum.TryParse(req?.StrikeType ?? "Bomb", ignoreCase: true, out AirStrike.Type strikeType))
                throw new ArgumentException($"Invalid strikeType '{req?.StrikeType}'.");

            var strike = new AirStrike();
            strike._type = strikeType;
            strike._participatingAirBases.Add(airbase);
            strike._initialTargets.Add(target);
            strike._targetGeoPos = target._geoPosition;
            strike._ownTaskforce = airbase._taskforce;
            strike._targetTaskforce = target._taskforce;
            if (req?.ForceLoadouts != null)
            {
                for (int i = 0; i < req.ForceLoadouts.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(req.ForceLoadouts[i]))
                        strike._forceloadouts.Add(req.ForceLoadouts[i].Trim());
                }
            }

            if (req?.AirstrikeRadiusNm.HasValue == true)
                strike._airstrikeRadius = req.AirstrikeRadiusNm.Value * 27.559496f;
            if (req?.MaxVehicles.HasValue == true)
                strike._maxVehicles = req.MaxVehicles.Value;
            if (req?.SkipReadyUp.HasValue == true)
                strike._skipReadyUp = req.SkipReadyUp.Value;
            if (req?.AllowPartial.HasValue == true)
                strike._allowPartial = req.AllowPartial.Value;

            strike.init();
            airbase._taskforce?._airStrikes?.Add(strike);
            return new
            {
                id = strike._id,
                type = strike._type.ToString(),
                isFinished = strike._isFinished,
                chosenLoadout = strike._airstrikeChosenLoadout ?? string.Empty,
                loadoutsPool = strike._airstrikeLoadoutsPool != null ? new List<string>(strike._airstrikeLoadoutsPool) : new List<string>(),
                state = strike.StateMachine?.CurrentState?.GetType().Name ?? string.Empty
            };
        }

        internal static object RunTestAssignBuddy(OpticalGateQueryPayload req)
        {
            ObjectBase shooter = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "test_assign_buddy shooter");
            ObjectBase target = ProbeHelpers.FindUnitOrThrow(req?.TargetUnitId, req?.TargetUnitName, "test_assign_buddy target");
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type buddyType = game?.GetType("SPEAR.Ai.Patches.LaserGuardAndBuddyPatch", false);
            MethodInfo tryAssign = ProbeHelpers.FindStaticMethod(buddyType, "TryAssignBuddyDesignator", 4);
            if (tryAssign == null)
                throw new InvalidOperationException("LaserGuardAndBuddyPatch.TryAssignBuddyDesignator not found.");

            object[] args = new object[] { shooter, target, GameTime.missionElapsedTime, null };
            bool assigned = tryAssign.Invoke(null, args) is bool b && b;
            SensorSystemLaserDesignator pod = args[3] as SensorSystemLaserDesignator;

            return new
            {
                assigned,
                shooterUnitId = shooter.UniqueID,
                targetUnitId = target.UniqueID,
                buddyUnitId = pod?._baseObject?.UniqueID,
                buddyUnitName = pod?._baseObject?.DisplayNameShort,
                podName = pod?._systemName,
                totalBuddyAssignments = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(buddyType, "_buddyAssignments"))
            };
        }

        private static object BuildStrikeSupportTelemetry(Assembly game, ObjectBase unit)
        {
            const float UnityPerNmi = 27.559496f;
            Type fixesType = game.GetType("SPEAR.Ai.Patches.JammerAndStrikeFixesPatch", false);
            object transpilerHealth = new
            {
                fogOfWarAssigningMatched = ProbeHelpers.GetStaticBool(fixesType, "FogOfWarAssigningMatched"),
                fogOfWarBombingMatched = ProbeHelpers.GetStaticBool(fixesType, "FogOfWarBombingMatched"),
                fogOfWarMissileMatched = ProbeHelpers.GetStaticBool(fixesType, "FogOfWarMissileMatched"),
                missileTmaFormulaMatched = ProbeHelpers.GetStaticBool(fixesType, "MissileTmaFormulaMatched"),
                bombingDuplicateRemovedCount = Convert.ToInt32(ProbeHelpers.GetStaticMember(fixesType, "BombingDuplicateRemovedCount") ?? 0)
            };

            Type seadType = game.GetType("SPEAR.Ai.Patches.SeadAndEscortPatch", false);
            bool hasOperableOffensiveJammer = false;
            MethodInfo hasJamMi = ProbeHelpers.FindStaticMethod(seadType, "HasOperableOffensiveJammer", 1);
            if (hasJamMi != null)
            {
                try { hasOperableOffensiveJammer = hasJamMi.Invoke(null, new object[] { unit }) is bool hj && hj; } catch { }
            }

            object fuel = null;
            if (unit is Aircraft ac && ac.Ap != null)
            {
                bool canTank = ac._obp?._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanTanker;
                bool canReceive = ac._obp?._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanReceive;
                fuel = new
                {
                    currentFuelKg = ac.Ap._currentFuelMass,
                    maxFuelKg = ac.Ap._maxFuel,
                    reserveFuelKg = ac.ReserveFuelKg,
                    usableFuelKg = ac.UsableFuelKg,
                    fuelFraction = ac.Ap._maxFuel > 0f ? ac.Ap._currentFuelMass / ac.Ap._maxFuel : 0f,
                    canTank,
                    canReceive,
                    isTankerRefueling = ac.IsTankerRefueling,
                    tankerHasInbound = ac.TankerHasInbound,
                    hasActiveRefuelTask = ProbeHelpers.GetMember(ac, "ActiveRefuelTask") != null,
                    orderType = ac.CurrentOrder?.Value?.OrderType.ToString() ?? string.Empty,
                    orderTargetId = ac.CurrentOrder?.Value?.TargetUnit?.UniqueID
                };
            }

            object flightDeckSupport = null;
            if (unit._obp?._flightDeck != null)
            {
                FlightDeck fd = unit._obp._flightDeck;
                var aewStations = new List<object>();
                if (unit.Formation?.Stations != null)
                {
                    for (int i = 0; i < unit.Formation.Stations.Count; i++)
                    {
                        Station st = unit.Formation.Stations[i];
                        if (st == null || st.Role != StationRole.AEW) continue;
                        UnityEngine.Vector3 lp = st.StationPosition;
                        float rngNm = UnityEngine.Mathf.Sqrt(lp.x * lp.x + lp.z * lp.z) / UnityPerNmi;
                        float brgDeg = (UnityEngine.Mathf.Atan2(lp.x, lp.z) * UnityEngine.Mathf.Rad2Deg + 360f) % 360f;
                        aewStations.Add(new
                        {
                            unitId = st.UnitObject?.UniqueID,
                            unitName = st.UnitObject?.DisplayNameShort ?? string.Empty,
                            stationRangeNm = rngNm,
                            stationBearingDeg = brgDeg
                        });
                    }
                }
                int airborneTankers = 0;
                if (unit._taskforce?._taskforceAircraft != null)
                {
                    for (int i = 0; i < unit._taskforce._taskforceAircraft.Count; i++)
                    {
                        if (unit._taskforce._taskforceAircraft[i] is Aircraft ta && !ta.IsDestroyed && ta._isInFlight &&
                            ta._obp?._aerialRefuelingEquipment != null && ta._obp._aerialRefuelingEquipment.CanTanker &&
                            SupplySystem.FindAerialRefuelSystem(ta) != null)
                        {
                            airborneTankers++;
                        }
                    }
                }
                int pendingTankers = 0;
                var pendingTankerDetails = new List<string>();
                if (fd.FlightDeckTasks != null)
                {
                    for (int i = 0; i < fd.FlightDeckTasks.Count; i++)
                    {
                        FlightDeckTask t = fd.FlightDeckTasks[i];
                        if (t == null || t._isCancelled || t._isRTB || t.VehicleType == null) continue;
                        int li = t is PendingLaunchTask plt ? plt._loadoutIndex : (t._ltp != null ? t._ltp._loadoutIndex : -1);
                        string ln = (li >= 0 && t.VehicleType.Loadouts != null && li < t.VehicleType.Loadouts.Count)
                            ? t.VehicleType.Loadouts[li]?.Name ?? ""
                            : "";
                        bool isRoleTanker = t.VehicleType._unitRoles != null && t.VehicleType._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker);
                        bool canTank = !string.IsNullOrEmpty(ln) && AerialRefuelingCapability.ForAircraft(t.VehicleType._fileName, ln).CanTank;
                        if (isRoleTanker || canTank)
                        {
                            pendingTankers++;
                            pendingTankerDetails.Add($"{t.VehicleType._fileName}:{ln} ({t._ltp?._missionType})");
                        }
                    }
                }
                flightDeckSupport = new
                {
                    threatBearing = fd._threatBearing,
                    currentCapRadiusNm = fd._currentCAPRadius / UnityPerNmi,
                    aewStations,
                    airborneTankers,
                    pendingTankers,
                    pendingTankerDetails,
                    flightDeckTaskCount = fd.FlightDeckTasks?.Count ?? 0
                };
            }

            return new
            {
                transpilerHealth,
                hasOperableOffensiveJammer,
                fuel,
                flightDeckSupport
            };
        }

        internal static object RunSetAircraftFuel(SetAircraftFuelPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_aircraft_fuel");
            if (!(unit is Aircraft ac) || ac.Ap == null)
                throw new InvalidOperationException($"Unit '{unit.DisplayNameFull}' is not an aircraft.");

            float targetKg = ac.Ap._currentFuelMass;
            if (req?.FuelKg.HasValue == true)
                targetKg = req.FuelKg.Value;
            else if (req?.FuelFraction.HasValue == true)
                targetKg = ac.Ap._maxFuel * UnityEngine.Mathf.Clamp01(req.FuelFraction.Value);

            ac.SetFuelMass(targetKg);
            return new
            {
                unitId = ac.UniqueID,
                unitName = ac.DisplayNameShort ?? string.Empty,
                currentFuelKg = ac.Ap._currentFuelMass,
                maxFuelKg = ac.Ap._maxFuel,
                reserveFuelKg = ac.ReserveFuelKg,
                usableFuelKg = ac.UsableFuelKg
            };
        }

        internal static object RunExpendAircraftArms(ExpendArmsPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "expend_aircraft_arms");
            int removed = 0;
            var keys = new List<string>();
            if (unit.AmmunitionAmountDictionary != null)
            {
                foreach (KeyValuePair<string, int> kv in unit.AmmunitionAmountDictionary)
                {
                    if (kv.Value <= 0) continue;
                    AmmunitionParameters ap = unit.getAmmunitionByName(kv.Key)?._ap;
                    if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                    bool isArm = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                    if (isArm)
                    {
                        keys.Add(kv.Key);
                        removed += kv.Value;
                    }
                }
                for (int i = 0; i < keys.Count; i++)
                    unit.AmmunitionAmountDictionary[keys[i]] = 0;
            }
            if (unit._obp?._hardpointWeapons != null)
            {
                for (int i = 0; i < unit._obp._hardpointWeapons.Count; i++)
                {
                    WeaponSystemHardpoint hp = unit._obp._hardpointWeapons[i];
                    AmmunitionParameters ap = hp?._ammunitionOnWeapon?._ap;
                    if (ap == null || ap._type != Ammunition.Type.Missile) continue;
                    bool isArm = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                    if (isArm)
                        hp._isEmpty = true;
                }
            }
            unit._currentLoadoutCapabilities._hasARM = false;
            return new
            {
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameShort ?? string.Empty,
                armsRemoved = removed,
                currentCanStrike = unit._currentLoadoutCapabilities.CanStrike,
                currentHasJammer = unit._currentLoadoutCapabilities._hasJammer
            };
        }

        internal static object RunProbeStrikeFixes()
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type fixesType = game?.GetType("SPEAR.Ai.Patches.JammerAndStrikeFixesPatch", false);

            // Verify GetClosestIntersectionDistance far from world origin (500, 0, 500) heading North (0 deg)
            // toward threat circle centered at (500, 0, 600) with radius 20 => nearest relative hit = 80.
            var own = new UnityEngine.Vector3(500f, 0f, 500f);
            var threat = new UnityEngine.Vector3(500f, 0f, 600f);
            float utilsDist = Utils.GetClosestIntersectionDistance(own, 0f, threat, 20f);

            float aiDist = float.NaN;
            if (Singleton<ObjectsManager>.Instance?._listOfAllObjects != null)
            {
                var objs = Singleton<ObjectsManager>.Instance._listOfAllObjects;
                for (int i = 0; i < objs.Count; i++)
                {
                    if (objs[i]?._ai != null)
                    {
                        aiDist = objs[i]._ai.GetClosestIntersectionDistance(own, 0f, threat, 20f);
                        break;
                    }
                }
            }

            return new
            {
                expectedIntersectionDist = 80f,
                utilsIntersectionDist = utilsDist,
                aiIntersectionDist = aiDist,
                fogOfWarAssigningMatched = ProbeHelpers.GetStaticBool(fixesType, "FogOfWarAssigningMatched"),
                fogOfWarBombingMatched = ProbeHelpers.GetStaticBool(fixesType, "FogOfWarBombingMatched"),
                fogOfWarMissileMatched = ProbeHelpers.GetStaticBool(fixesType, "FogOfWarMissileMatched"),
                missileTmaFormulaMatched = ProbeHelpers.GetStaticBool(fixesType, "MissileTmaFormulaMatched"),
                bombingDuplicateRemovedCount = Convert.ToInt32(ProbeHelpers.GetStaticMember(fixesType, "BombingDuplicateRemovedCount") ?? 0)
            };
        }

        internal static object RunProbeAswState(UnitQueryPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "probe_asw_state");
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type aswStateType = game?.GetType("SPEAR.Ai.AiAswRuntimeState", false);
            Type torpPatchType = game?.GetType("SPEAR.Ai.Patches.AswTorpedoEvasionPatch", false);

            string stateName = unit.StateMachine?.CurrentStateName ?? "Null";
            string previousStateName = unit.StateMachine?.PreviousStateName ?? "Null";

            float? setRudderAngle = null;
            float? currentRudderAngle = null;
            if (unit is Vessel v)
            {
                setRudderAngle = v.getSetRudderAngle();
                currentRudderAngle = v.getCurrentRudderAngle();
            }
            else if (unit is Submarine s)
            {
                setRudderAngle = s.getSetRudderAngle();
                currentRudderAngle = s.getCurrentRudderAngle();
            }

            int telegraph = 0;
            try { telegraph = unit.getTelegraph(); } catch { }
            float speedKnots = unit._velocityInKnots;
            float? demandedSpeedKnots = null;
            try
            {
                if (unit.SpeedCommand?.Value != null)
                    demandedSpeedKnots = unit.SpeedCommand.Value.GetDemandedSpeedInKnots(unit);
            }
            catch { }

            float? maxSpeedSeaLevelKnots = null;
            if (unit is Helicopter hSpd)
                maxSpeedSeaLevelKnots = hSpd._hp != null ? hSpd._hp._maxSpeedSeaLevel : hSpd._maxSpeedSeaLevel;
            else if (unit is Aircraft aSpd && aSpd.Ap != null)
                maxSpeedSeaLevelKnots = aSpd.Ap._maxSpeedSeaLevel;

            int surfaceSearchRadarCount = 0;
            bool anySurfaceSearchRadarOn = false;
            if (unit._obp?._surfaceSearchRadars != null)
            {
                surfaceSearchRadarCount = unit._obp._surfaceSearchRadars.Count;
                for (int i = 0; i < surfaceSearchRadarCount; i++)
                {
                    var r = unit._obp._surfaceSearchRadars[i];
                    if (r != null && r.IsOn != null && r.IsOn.Value)
                        anySurfaceSearchRadarOn = true;
                }
            }

            CountSonobuoys(unit, out int passiveSonobuoyAmmo, out int activeSonobuoyAmmo, out _, out _);
            int activeEngageTaskCount = unit._currentEngageTasks != null ? unit._currentEngageTasks.Count : 0;
            int contactsToInvestigateCount = unit._ai?._contactsToInvestigate != null ? unit._ai._contactsToInvestigate.Count : 0;
            List<string> unitRoles = new List<string>();
            if (unit._obp?._unitRoles != null)
            {
                for (int i = 0; i < unit._obp._unitRoles.Count; i++)
                    unitRoles.Add(unit._obp._unitRoles[i].ToString());
            }

            bool hasCourseCommand = unit.CourseCommand?.Value != null;
            float? demandedCourseDeg = null;
            float? deltaHeadingDeg = null;
            if (hasCourseCommand)
            {
                try
                {
                    demandedCourseDeg = unit.CourseCommand.Value.GetDemandedCourse(unit);
                    deltaHeadingDeg = Utils.WrapAngle(demandedCourseDeg.Value - unit.transform.eulerAngles.y);
                }
                catch { }
            }

            float? commandPositionHeadingDeg = null;
            float? commandPositionRangeNm = null;
            if (unit.CommandPosition.HasValue && unit.Position.HasValue)
            {
                var hr = unit.Position.Value.HeadingRangeMeters(unit.CommandPosition.Value);
                commandPositionHeadingDeg = hr.heading;
                commandPositionRangeNm = hr.range * 0.0005399568f;
                if (!deltaHeadingDeg.HasValue)
                    deltaHeadingDeg = Utils.WrapAngle(hr.heading - unit.transform.eulerAngles.y);
            }

            bool ownsBaffleCourse = false;
            int ownedBaffleCourseCount = 0;
            int activeTorpedoEvasionCount = 0;
            int stateMachineHookCount = 0;
            int aswAssignmentTrackCount = 0;
            int aswAssignedUnitCount = 0;
            int? assignedTargetUnitId = null;
            string maritimePatrolSubState = null;
            string lastSonobuoyType = null;
            bool lastSonobuoyActive = false;
            int totalSonobuoyDrops = 0;
            double lastSonobuoyDropTime = -1.0;
            object torpedoEvasionObs = null;

            if (aswStateType != null)
            {
                ownedBaffleCourseCount = Convert.ToInt32(ProbeHelpers.GetStaticMember(aswStateType, "OwnedBaffleCourseCount") ?? 0);
                activeTorpedoEvasionCount = Convert.ToInt32(ProbeHelpers.GetStaticMember(aswStateType, "TorpedoEvasionCount") ?? 0);
                aswAssignmentTrackCount = Convert.ToInt32(ProbeHelpers.GetStaticMember(aswStateType, "AswAssignmentTrackCount") ?? 0);
                aswAssignedUnitCount = Convert.ToInt32(ProbeHelpers.GetStaticMember(aswStateType, "AswAssignedUnitCount") ?? 0);
                object hooksObj = ProbeHelpers.GetStaticMember(aswStateType, "_stateMachineHooks");
                stateMachineHookCount = ProbeHelpers.CountEnumerable(hooksObj);

                object assignedDictObj = ProbeHelpers.GetStaticMember(aswStateType, "_unitAssignedTarget");
                if (assignedDictObj is IDictionary assignedDict && assignedDict.Contains(unit.UniqueID))
                {
                    object keyObj = assignedDict[unit.UniqueID];
                    if (keyObj != null)
                        assignedTargetUnitId = ProbeHelpers.GetInt(keyObj, "TargetUnitId");
                }

                object patrolDictObj = ProbeHelpers.GetStaticMember(aswStateType, "_patrolTelemetry");
                if (patrolDictObj is IDictionary patrolDict && patrolDict.Contains(unit.UniqueID))
                {
                    object telObj = patrolDict[unit.UniqueID];
                    if (telObj != null)
                    {
                        maritimePatrolSubState = ProbeHelpers.GetString(telObj, "ActiveSubState");
                        lastSonobuoyType = ProbeHelpers.GetString(telObj, "LastSonobuoyType");
                        lastSonobuoyActive = ProbeHelpers.GetBool(telObj, "LastSonobuoyActive");
                        totalSonobuoyDrops = ProbeHelpers.GetInt(telObj, "TotalSonobuoyDrops");
                        lastSonobuoyDropTime = ProbeHelpers.GetDouble(telObj, "LastDropTime");
                    }
                }

                MethodInfo hasOwnedMethod = ProbeHelpers.FindStaticMethod(aswStateType, "HasOwnedBaffleCourse", 1);
                if (hasOwnedMethod != null)
                {
                    try { ownsBaffleCourse = hasOwnedMethod.Invoke(null, new object[] { unit }) is bool b && b; }
                    catch { }
                }

                object torpDictObj = ProbeHelpers.GetStaticMember(aswStateType, "_torpedoEvasions");
                if (torpDictObj is IDictionary torpDict && torpDict.Contains(unit.UniqueID))
                {
                    object obs = torpDict[unit.UniqueID];
                    if (obs != null)
                    {
                        bool hasEntryAlt = ProbeHelpers.GetBool(obs, "HasEntryAlt");
                        float entryAltUnity = ProbeHelpers.GetFloat(obs, "EntryAltUnity");
                        torpedoEvasionObs = new
                        {
                            active = ProbeHelpers.GetBool(obs, "Active"),
                            torpedoId = ProbeHelpers.GetInt(obs, "TorpedoId"),
                            firstObservedTime = ProbeHelpers.GetDouble(obs, "FirstObservedTime"),
                            lastNoisemakerTime = ProbeHelpers.GetDouble(obs, "LastNoisemakerTime"),
                            nonClosingSinceTime = ProbeHelpers.GetDouble(obs, "NonClosingSinceTime"),
                            lastIsClosing = ProbeHelpers.GetBool(obs, "LastIsClosing"),
                            lastEstimatedRangeNm = ProbeHelpers.GetFloat(obs, "LastEstimatedRangeNm"),
                            lastActivePing = ProbeHelpers.GetBool(obs, "LastActivePing"),
                            turnBiasDeg = ProbeHelpers.GetFloat(obs, "TurnBiasDeg"),
                            panicMode = ProbeHelpers.GetBool(obs, "PanicMode"),
                            hasEntryAlt,
                            entryAltFeet = hasEntryAlt ? (float?)(entryAltUnity * UnityToFeet) : null,
                            useDeepTestDepth = ProbeHelpers.GetBool(obs, "UseDeepTestDepth"),
                            seabedClamped = ProbeHelpers.GetBool(obs, "SeabedClamped")
                        };
                    }
                }
            }

            float ownLayerHeightUnity = 0f;
            try
            {
                if (Singleton<SeaPower.Environment>.Instance != null)
                    ownLayerHeightUnity = Singleton<SeaPower.Environment>.Instance.getLayerHeight(unit._geoPosition);
            }
            catch { }
            float seabedHeightUnity = 0f;
            try { seabedHeightUnity = TerrainUtils.GetHeightAt(unit._geoPosition); } catch { }

            bool? safeToGoShallow = null;
            bool? subPanicMode = null;
            int? currentPresetDepth = null;
            int? presetDepth5Feet = null;
            int? presetDepth6Feet = null;
            double? lastBaffleClearTime = null;
            double? lastBafflesClearingTime = null;
            if (unit is Submarine sub)
            {
                try { safeToGoShallow = sub.SafeToGoShallow(); } catch { }
                if (sub._state_torpedoEvasion != null)
                    subPanicMode = sub._state_torpedoEvasion._panicMode;
                currentPresetDepth = sub._currentPresetDepth;
                try { presetDepth5Feet = sub.GetPresetDepthFeet(5); } catch { }
                try { presetDepth6Feet = sub.GetPresetDepthFeet(6); } catch { }
                lastBaffleClearTime = sub._lastBaffleClearTime;
                lastBafflesClearingTime = sub._lastBafflesClearingTime;
            }

            bool? believesSpotted = null;
            bool? safeToFireCruiseMissile = null;
            bool? launchLikelySeen = null;
            float? nearestThreatDistanceNm = null;
            int enemiesInvestigatingCount = 0;
            int internalContactsCount = 0;
            int? objectToAttackId = null;
            int? objectToClassifyId = null;
            int? objectToIdentifyId = null;
            bool excludeFromAiRadarRoutine = false;
            if (unit._ai != null)
            {
                try { believesSpotted = unit._ai.BelievesSpotted(); } catch { }
                try { safeToFireCruiseMissile = unit._ai.SafeToFireCruiseMissile(); } catch { }
                try { launchLikelySeen = unit._ai.LaunchLikelySeen(); } catch { }
                try { nearestThreatDistanceNm = unit._ai.NearestThreatDistanceNM(); } catch { }
                enemiesInvestigatingCount = unit._ai._enemiesInvestigatingThisUnit?.Count ?? 0;
                internalContactsCount = unit._ai._internalContacts?.Count ?? 0;
                objectToAttackId = unit._ai._objectToAttack?.UniqueID;
                objectToClassifyId = unit._ai._objectToClassify?.UniqueID;
                objectToIdentifyId = unit._ai._objectToIdentify?.UniqueID;
                excludeFromAiRadarRoutine = unit._ai._excludeFromAIRadarRoutine;
            }

            int plottedHostileCount = 0;
            if (unit._taskforce?.PlottingTable?.LocalVehicles != null)
            {
                foreach (KeyValuePair<ObjectBase, Vehicle> kv in unit._taskforce.PlottingTable.LocalVehicles)
                {
                    if (kv.Key != null && !kv.Key.IsDestroyed && kv.Value != null &&
                        kv.Value.KnownUnityPosition.HasValue && kv.Value.CurrentRelationship() == RelationsState.Hostile)
                    {
                        plottedHostileCount++;
                    }
                }
            }

            Torpedo thTorp = unit.ThreatingTorpedo;
            int? threateningTorpedoId = thTorp != null && !thTorp.IsDestroyed ? (int?)thTorp.UniqueID : null;
            bool hasPlottedTorpedoTrack = false;
            if (thTorp != null && !thTorp.IsDestroyed && unit._taskforce?.PlottingTable != null)
            {
                Vehicle tv = unit._taskforce.PlottingTable.VehicleForObject(thTorp);
                hasPlottedTorpedoTrack = tv != null && tv.KnownUnityPosition.HasValue;
            }
            bool isTorpedoActivePinging = false;
            if (thTorp != null && torpPatchType != null)
            {
                MethodInfo pingMethod = ProbeHelpers.FindStaticMethod(torpPatchType, "IsTorpedoAudiblyActivePinging", 1);
                if (pingMethod != null)
                {
                    try { isTorpedoActivePinging = pingMethod.Invoke(null, new object[] { thTorp }) is bool pb && pb; }
                    catch { }
                }
            }

            int noisemakerAmmoRemaining = 0;
            if (unit.AmmunitionNameToAmmunitionDictionary != null && unit.AmmunitionAmountDictionary != null)
            {
                foreach (KeyValuePair<string, Ammunition> kv in unit.AmmunitionNameToAmmunitionDictionary)
                {
                    if (kv.Value?._ap != null && kv.Value._ap._type == Ammunition.Type.Noisemaker &&
                        unit.AmmunitionAmountDictionary.TryGetValue(kv.Key, out int amt) && amt > 0)
                    {
                        noisemakerAmmoRemaining += amt;
                    }
                }
            }

            float softKillDelaySec = 0f;
            try { softKillDelaySec = ReactionTime.SoftKill(unit); } catch { }

            bool anyActiveSonarOn = false;
            if (unit._obp?._activeSonarSystems != null)
            {
                for (int i = 0; i < unit._obp._activeSonarSystems.Count; i++)
                {
                    if (unit._obp._activeSonarSystems[i]?._sonar?.IsActive?.Value == true)
                    {
                        anyActiveSonarOn = true;
                        break;
                    }
                }
            }

            bool hasTowedSonar = false;
            bool anyTowedSonarOn = false;
            try { hasTowedSonar = unit.HasTowedSonar(); } catch { }
            if (unit._obp?._towedSonarSystems != null)
            {
                for (int i = 0; i < unit._obp._towedSonarSystems.Count; i++)
                {
                    var ts = unit._obp._towedSonarSystems[i];
                    if (ts != null && (ts.IsOn.Value || ts._wasSetOn))
                    {
                        anyTowedSonarOn = true;
                        break;
                    }
                }
            }

            bool canAutoBreakEmcon = true;
            try { canAutoBreakEmcon = unit.CanAutomaticallyBreakForcedEmcon(); } catch { }

            string formationRole = null;
            try { formationRole = unit.FormationStation?.Role.ToString(); } catch { }

            return new
            {
                missionElapsedTime = GameTime.missionElapsedTime,
                unitId = unit.UniqueID,
                unitName = unit.DisplayNameFull ?? unit.DisplayNameShort ?? string.Empty,
                stateName,
                previousStateName,
                currentOrderText = unit.CurrentOrderText?.Value ?? string.Empty,
                emcon = unit.Emcon?.Value ?? false,
                excludeFromAiRadarRoutine,
                canAutomaticallyBreakForcedEmcon = canAutoBreakEmcon,
                anyActiveSonarOn,
                hasTowedSonar,
                anyTowedSonarOn,
                followingFormation = unit.FollowingFormation,
                formationRole,
                sprintAndDriftDoctrine = unit.SprintAndDriftDoctrine?.Value ?? false,
                bafflesClearingDoctrine = unit.BafflesClearingDoctrine?.Value ?? false,
                telegraph,
                speedKnots,
                headingDeg = unit.transform.eulerAngles.y,
                setRudderAngle,
                currentRudderAngle,
                commandPositionHeadingDeg,
                commandPositionRangeNm,
                deltaHeadingDeg,
                ownAltitudeFeet = unit.transform.position.y * UnityToFeet,
                desiredAltitudeFeet = unit.DesiredAltitude != null ? (float?)(unit.DesiredAltitude.Value * UnityToFeet) : null,
                ownLayerHeightFeet = ownLayerHeightUnity * UnityToFeet,
                seabedHeightFeet = seabedHeightUnity * UnityToFeet,
                currentPresetDepth,
                presetDepth5Feet,
                presetDepth6Feet,
                lastBaffleClearTime,
                lastBafflesClearingTime,
                hasCourseCommand,
                demandedCourseDeg,
                ownsBaffleCourse,
                ownedBaffleCourseCount,
                activeTorpedoEvasionCount,
                stateMachineHookCount,
                useExperimentalAircraftAI = Globals.useExperimentalAircraftAI,
                aswAssignmentTrackCount,
                aswAssignedUnitCount,
                assignedTargetUnitId,
                maritimePatrolSubState,
                lastSonobuoyType,
                lastSonobuoyActive,
                totalSonobuoyDrops,
                lastSonobuoyDropTime,
                apHeadingGain = (unit is Aircraft acGain && acGain.Ap != null) ? (float?)acGain.Ap._headingGain : null,
                apBankGain = (unit is Aircraft acBank && acBank.Ap != null) ? (float?)acBank.Ap._bankGain : null,
                isPlayerObject = unit.IsPlayerObject,
                isPlayerOverride = unit._playerCommandOverride,
                hasControl = unit.HasControl,
                weaponStatus = unit._weaponStatus.ToString(),
                surfaceSearchRadarCount,
                anySurfaceSearchRadarOn,
                passiveSonobuoyAmmo,
                activeSonobuoyAmmo,
                demandedSpeedKnots,
                maxSpeedSeaLevelKnots,
                activeEngageTaskCount,
                contactsToInvestigateCount,
                unitRoles,
                threateningTorpedoId,
                hasPlottedTorpedoTrack,
                isTorpedoActivePinging,
                noisemakerAmmoRemaining,
                softKillDelaySec,
                subPanicMode,
                torpedoEvasionObs,
                safeToGoShallow,
                believesSpotted,
                safeToFireCruiseMissile,
                launchLikelySeen,
                nearestThreatDistanceNm,
                enemiesInvestigatingCount,
                internalContactsCount,
                plottedHostileCount,
                objectToAttackId,
                objectToClassifyId,
                objectToIdentifyId
            };
        }

        internal static object RunSetAswTestState(SetAswTestStatePayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_asw_test_state");
            List<string> applied = new List<string>();

            if (req.SprintAndDriftDoctrine.HasValue && unit.SprintAndDriftDoctrine != null)
            {
                unit.SprintAndDriftDoctrine.Value = req.SprintAndDriftDoctrine.Value;
                applied.Add($"SprintAndDriftDoctrine={req.SprintAndDriftDoctrine.Value}");
            }
            if (req.BafflesClearingDoctrine.HasValue && unit.BafflesClearingDoctrine != null)
            {
                unit.BafflesClearingDoctrine.Value = req.BafflesClearingDoctrine.Value;
                applied.Add($"BafflesClearingDoctrine={req.BafflesClearingDoctrine.Value}");
            }
            if (req.LastBafflesClearingTimeOffsetSec.HasValue && unit is Submarine sub)
            {
                sub._lastBafflesClearingTime = GameTime.missionElapsedTime + req.LastBafflesClearingTimeOffsetSec.Value;
                applied.Add($"_lastBafflesClearingTime={sub._lastBafflesClearingTime:F1}");
            }
            if (req.FastForwardStateStartSec.HasValue && unit.StateMachine?.CurrentState != null)
            {
                IState cur = unit.StateMachine.CurrentState;
                FieldInfo startField = cur.GetType().GetField("_startTime", ProbeHelpers.AnyFlags);
                if (startField != null && startField.FieldType == typeof(double))
                {
                    double newStart = GameTime.missionElapsedTime - req.FastForwardStateStartSec.Value;
                    startField.SetValue(cur, newStart);
                    applied.Add($"{cur.GetType().Name}._startTime-={req.FastForwardStateStartSec.Value:F1}s");
                }
            }
            if (req.ClearDummyInvestigators == true && unit._ai?._enemiesInvestigatingThisUnit != null)
            {
                unit._ai._enemiesInvestigatingThisUnit.Clear();
                applied.Add("Cleared _enemiesInvestigatingThisUnit");
            }
            if (req.InjectDummyInvestigatorUnitId.HasValue && unit._ai?._enemiesInvestigatingThisUnit != null)
            {
                ObjectBase dummy = ProbeHelpers.FindUnitOrThrow(req.InjectDummyInvestigatorUnitId.Value, null, "inject_dummy_investigator");
                if (!unit._ai._enemiesInvestigatingThisUnit.Contains(dummy))
                    unit._ai._enemiesInvestigatingThisUnit.Add(dummy);
                applied.Add($"Injected investigator {dummy.UniqueID}");
            }
            if (req.ObjectToClassifyUnitId.HasValue && unit._ai != null)
            {
                unit._ai._objectToClassify = req.ObjectToClassifyUnitId.Value == 0
                    ? null
                    : ProbeHelpers.FindUnitOrThrow(req.ObjectToClassifyUnitId.Value, null, "set_object_to_classify");
                applied.Add($"_objectToClassify={req.ObjectToClassifyUnitId.Value}");
            }
            if (req.ObjectToIdentifyUnitId.HasValue && unit._ai != null)
            {
                unit._ai._objectToIdentify = req.ObjectToIdentifyUnitId.Value == 0
                    ? null
                    : ProbeHelpers.FindUnitOrThrow(req.ObjectToIdentifyUnitId.Value, null, "set_object_to_identify");
                applied.Add($"_objectToIdentify={req.ObjectToIdentifyUnitId.Value}");
            }
            if (req.ObjectToAttackUnitId.HasValue && unit._ai != null)
            {
                unit._ai._objectToAttack = req.ObjectToAttackUnitId.Value == 0
                    ? null
                    : ProbeHelpers.FindUnitOrThrow(req.ObjectToAttackUnitId.Value, null, "set_object_to_attack");
                applied.Add($"_objectToAttack={req.ObjectToAttackUnitId.Value}");
            }
            if (!string.IsNullOrWhiteSpace(req.StationRole) && unit.FormationStation != null)
            {
                if (Enum.TryParse<StationRole>(req.StationRole, true, out StationRole role))
                {
                    unit.FormationStation.Role = role;
                    applied.Add($"FormationStation.Role={role}");
                }
            }
            if (req.ClearThreateningTorpedo == true)
            {
                unit.ThreatingTorpedo = null;
                applied.Add("ThreatingTorpedo=null");
            }
            if (!string.IsNullOrWhiteSpace(req.ForceStateName) && unit.StateMachine != null)
            {
                unit.StateMachine.SetStateByName(req.ForceStateName);
                applied.Add($"ForceState={unit.StateMachine.CurrentStateName}");
            }

            return new
            {
                unitId = unit.UniqueID,
                stateName = unit.StateMachine?.CurrentStateName ?? "Null",
                applied
            };
        }

        internal static object RunProbeAswRudderSymmetry(UnitQueryPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "probe_asw_rudder_symmetry");
            if (!(unit is Vessel vessel))
                throw new InvalidOperationException("probe_asw_rudder_symmetry requires a Vessel.");
            if (vessel.StateMachine == null)
                throw new InvalidOperationException("Vessel has no StateMachine.");

            // Locate live FormationSprint, FormationDrift, and FormationClearBafflesListening instances.
            FieldInfo transField = typeof(StateMachine).GetField("_transitions", ProbeHelpers.AnyFlags);
            var trans = transField?.GetValue(vessel.StateMachine) as IDictionary;
            if (trans == null)
                throw new InvalidOperationException("Could not read StateMachine._transitions.");

            VesselStates.FormationSprint formSprint = null;
            VesselStates.FormationDrift formDrift = null;
            VesselStates.FormationClearBafflesListening formListen = null;
            foreach (DictionaryEntry de in trans)
            {
                if (de.Key is VesselStates.FormationSprint fs) formSprint = fs;
                else if (de.Key is VesselStates.FormationDrift fd) formDrift = fd;
                else if (de.Key is VesselStates.FormationClearBafflesListening fl) formListen = fl;
                if (de.Value is IEnumerable list)
                {
                    foreach (object tr in list)
                    {
                        object to = ProbeHelpers.GetMember(tr, "To");
                        if (to is VesselStates.FormationSprint fs2) formSprint = fs2;
                        else if (to is VesselStates.FormationDrift fd2) formDrift = fd2;
                        else if (to is VesselStates.FormationClearBafflesListening fl2) formListen = fl2;
                    }
                }
            }

            // Ensure vessel has a temporary CommandPosition 2 nmi north if none is set, restoring afterwards.
            bool hadWaypoint = vessel.GetNumberOfWaypoints() > 0;
            UnityEngine.Vector3 savedEuler = vessel.transform.eulerAngles;
            float savedRudder = vessel.getSetRudderAngle();
            int savedTelegraph = vessel.getTelegraph();
            bool savedLoitering = vessel.IsLoitering;

            if (!vessel.CommandPosition.HasValue && vessel.Position.HasValue)
            {
                var wp = vessel.Position.Value.GeoOffsetByDistanceOnHeading(2.0f, 0f);
                vessel.setWaypointTask(wp, "QA_TMP_SYMMETRY", WaypointData.WaypointHeightState.Current);
            }

            float targetHeading = vessel.CommandPosition.HasValue && vessel.Position.HasValue
                ? vessel.Position.Value.HeadingRangeMeters(vessel.CommandPosition.Value).heading
                : savedEuler.y;

            object SampleSetRudder(object stateObj, string methodName, bool setPastStart, bool setDriftDist, bool setHasTowed)
            {
                if (stateObj == null) return null;
                Type t = stateObj.GetType();
                MethodInfo m = t.GetMethod(methodName, ProbeHelpers.AnyFlags, null, Type.EmptyTypes, null);
                if (m == null) return null;

                FieldInfo fStart = t.GetField("_startTime", ProbeHelpers.AnyFlags);
                FieldInfo fDrift = t.GetField("_driftDistanceInMiles", ProbeHelpers.AnyFlags);
                FieldInfo fTarget = t.GetField("_targetHeading", ProbeHelpers.AnyFlags);
                FieldInfo fHasTowed = t.GetField("_hasTowedSonar", ProbeHelpers.AnyFlags);
                FieldInfo fDuration = t.GetField("_duration", ProbeHelpers.AnyFlags);
                PropertyInfo pFin = t.GetProperty("IsFinished", ProbeHelpers.AnyFlags);
                PropertyInfo pAbort = t.GetProperty("IsAborted", ProbeHelpers.AnyFlags);

                object oldStart = fStart?.GetValue(stateObj);
                object oldDrift = fDrift?.GetValue(stateObj);
                object oldTarget = fTarget?.GetValue(stateObj);
                object oldHasTowed = fHasTowed?.GetValue(stateObj);
                object oldDuration = fDuration?.GetValue(stateObj);
                object oldFin = pFin?.GetValue(stateObj);
                object oldAbort = pAbort?.GetValue(stateObj);

                float[] errors = { -30f, 30f, -3f, 3f, -1f, 1f };
                float[] results = new float[errors.Length];

                try
                {
                    if (setPastStart && fStart != null) fStart.SetValue(stateObj, GameTime.missionElapsedTime - 10.0);
                    if (setDriftDist && fDrift != null) fDrift.SetValue(stateObj, 999f);
                    if (fTarget != null) fTarget.SetValue(stateObj, targetHeading);
                    if (setHasTowed && fHasTowed != null) fHasTowed.SetValue(stateObj, false);
                    if (fDuration != null) fDuration.SetValue(stateObj, 9999f);

                    for (int i = 0; i < errors.Length; i++)
                    {
                        if (pFin != null && pFin.CanWrite) pFin.SetValue(stateObj, false);
                        if (pAbort != null && pAbort.CanWrite) pAbort.SetValue(stateObj, false);
                        // headingError = targetHeading - eulerY => eulerY = targetHeading - error
                        float yaw = Utils.WrapAngle(targetHeading - errors[i]);
                        if (yaw < 0f) yaw += 360f;
                        vessel.transform.eulerAngles = new UnityEngine.Vector3(savedEuler.x, yaw, savedEuler.z);
                        m.Invoke(stateObj, null);
                        results[i] = vessel.getSetRudderAngle();
                    }
                }
                finally
                {
                    vessel.transform.eulerAngles = savedEuler;
                    vessel.setRudderAngle(savedRudder);
                    vessel.setTelegraph(savedTelegraph);
                    vessel.IsLoitering = savedLoitering;
                    if (fStart != null && oldStart != null) fStart.SetValue(stateObj, oldStart);
                    if (fDrift != null && oldDrift != null) fDrift.SetValue(stateObj, oldDrift);
                    if (fTarget != null && oldTarget != null) fTarget.SetValue(stateObj, oldTarget);
                    if (fHasTowed != null && oldHasTowed != null) fHasTowed.SetValue(stateObj, oldHasTowed);
                    if (fDuration != null && oldDuration != null) fDuration.SetValue(stateObj, oldDuration);
                    if (pFin != null && pFin.CanWrite && oldFin != null) pFin.SetValue(stateObj, oldFin);
                    if (pAbort != null && pAbort.CanWrite && oldAbort != null) pAbort.SetValue(stateObj, oldAbort);
                }

                return new
                {
                    state = t.Name,
                    port30 = results[0],
                    stbd30 = results[1],
                    port3 = results[2],
                    stbd3 = results[3],
                    port1 = results[4],
                    stbd1 = results[5],
                    sym30 = Math.Abs(results[0] + results[1]) < 1e-3f,
                    sym3 = Math.Abs(results[2] + results[3]) < 1e-3f,
                    sym1 = Math.Abs(results[4] + results[5]) < 1e-3f
                };
            }

            try
            {
                return new
                {
                    unitId = vessel.UniqueID,
                    unitName = vessel.DisplayNameShort ?? string.Empty,
                    formationSprint = SampleSetRudder(formSprint, "setRudderBasedOnCourse", setPastStart: true, setDriftDist: false, setHasTowed: false),
                    formationDrift = SampleSetRudder(formDrift, "setRudderBasedOnCourse", setPastStart: false, setDriftDist: true, setHasTowed: false),
                    formationClearBafflesListening = SampleSetRudder(formListen, "onFixedUpdate", setPastStart: true, setDriftDist: true, setHasTowed: true)
                };
            }
            finally
            {
                if (!hadWaypoint && vessel.GetNumberOfWaypoints() > 0)
                    vessel.RemoveWaypoints();
            }
        }

        private static void CountSonobuoys(ObjectBase unit, out int passiveAmmo, out int activeAmmo, out string passiveKey, out string activeKey)
        {
            passiveAmmo = 0;
            activeAmmo = 0;
            passiveKey = null;
            activeKey = null;
            if (unit?.AmmunitionNameToAmmunitionDictionary == null)
                return;

            foreach (KeyValuePair<string, Ammunition> kv in unit.AmmunitionNameToAmmunitionDictionary)
            {
                AmmunitionParameters ap = kv.Value?._ap;
                if (ap == null || ap._subType != Ammunition.Type.Sonobuoy)
                    continue;
                int amt = unit.getAmmunitionAmountByName(kv.Key);
                if (!ap._isActiveSonobuoy)
                {
                    passiveAmmo += amt;
                    if (passiveKey == null || amt > 0) passiveKey = kv.Key;
                }
                else
                {
                    activeAmmo += amt;
                    if (activeKey == null || amt > 0) activeKey = kv.Key;
                }
            }
        }

        internal static object RunSetAswPatrolTestState(SetAswPatrolTestStatePayload req)
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type aswStateType = game?.GetType("SPEAR.Ai.AiAswRuntimeState", false);
            List<string> applied = new List<string>();

            if (req.ResetAllAswRuntime == true && aswStateType != null)
            {
                MethodInfo reset = ProbeHelpers.FindStaticMethod(aswStateType, "Reset", 0);
                reset?.Invoke(null, null);
                applied.Add("AiAswRuntimeState.Reset()");
            }

            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "set_asw_patrol_test_state");
            CountSonobuoys(unit, out _, out _, out string pKey, out string aKey);

            if (req.PassiveSonobuoyAmmo.HasValue && !string.IsNullOrEmpty(pKey))
            {
                unit.AmmunitionAmountDictionary[pKey] = req.PassiveSonobuoyAmmo.Value;
                applied.Add($"{pKey}={req.PassiveSonobuoyAmmo.Value}");
            }
            if (req.ActiveSonobuoyAmmo.HasValue && !string.IsNullOrEmpty(aKey))
            {
                unit.AmmunitionAmountDictionary[aKey] = req.ActiveSonobuoyAmmo.Value;
                applied.Add($"{aKey}={req.ActiveSonobuoyAmmo.Value}");
            }
            if (!string.IsNullOrWhiteSpace(req.WeaponStatus) &&
                Enum.TryParse<ObjectBase.WeaponStatus>(req.WeaponStatus, true, out var ws))
            {
                unit._weaponStatus = ws;
                if (unit.WeaponState != null) unit.WeaponState.Value = ws;
                applied.Add($"WeaponStatus={ws}");
            }
            if (req.Emcon.HasValue && unit.Emcon != null)
            {
                unit.Emcon.Value = req.Emcon.Value;
                applied.Add($"Emcon={req.Emcon.Value}");
            }
            if (req.ExcludeFromAIRadarRoutine.HasValue && unit._ai != null)
            {
                unit._ai._excludeFromAIRadarRoutine = req.ExcludeFromAIRadarRoutine.Value;
                applied.Add($"_excludeFromAIRadarRoutine={req.ExcludeFromAIRadarRoutine.Value}");
            }
            if (req.ClearEngageTasks == true && unit._currentEngageTasks != null)
            {
                unit._currentEngageTasks.Clear();
                applied.Add("Cleared _currentEngageTasks");
            }
            if (req.ClearAswAssignments == true)
            {
                if (unit._ai?._contactsToInvestigate != null) unit._ai._contactsToInvestigate.Clear();
                if (aswStateType != null)
                {
                    MethodInfo clearUnit = ProbeHelpers.FindStaticMethod(aswStateType, "ClearUnitAswAssignment", 1);
                    clearUnit?.Invoke(null, new object[] { unit.UniqueID });
                }
                applied.Add("Cleared unit ASW assignments");
            }
            if (req.FastForwardDropCooldown == true)
            {
                if (aswStateType != null)
                {
                    MethodInfo resetCd = ProbeHelpers.FindStaticMethod(aswStateType, "ResetSonobuoyCooldowns", 1);
                    resetCd?.Invoke(null, new object[] { unit.UniqueID });
                }
                object cur = unit.StateMachine?.CurrentState;
                if (cur is AircraftStates.MaritimePatrol acMp)
                {
                    var transField = typeof(StateMachine).GetField("_transitions", ProbeHelpers.AnyFlags);
                    var dict = transField?.GetValue(acMp.mpaStateMachine) as IDictionary;
                    if (dict != null)
                    {
                        foreach (DictionaryEntry de in dict)
                        {
                            if (de.Key is AircraftStates.MaritimePatrol.LaySonobouys lb) lb.lastDropTime = -9999.0;
                            if (de.Value is IEnumerable trs)
                            {
                                foreach (object tr in trs)
                                    if (ProbeHelpers.GetMember(tr, "To") is AircraftStates.MaritimePatrol.LaySonobouys lb2) lb2.lastDropTime = -9999.0;
                            }
                        }
                    }
                    applied.Add("Reset Aircraft LaySonobouys.lastDropTime");
                }
                else if (cur is HelicopterStates.MaritimePatrol hMp)
                {
                    hMp.lastDropTime = -9999.0;
                    applied.Add("Reset Helicopter MaritimePatrol.lastDropTime");
                }
            }

            if (req.ForceEnterMaritimePatrol == true && unit.StateMachine != null)
            {
                var transField = typeof(StateMachine).GetField("_transitions", ProbeHelpers.AnyFlags);
                var dict = transField?.GetValue(unit.StateMachine) as IDictionary;
                IState mpState = null;
                if (dict != null)
                {
                    foreach (DictionaryEntry de in dict)
                    {
                        if (de.Key is AircraftStates.MaritimePatrol || de.Key is HelicopterStates.MaritimePatrol) { mpState = de.Key as IState; break; }
                        if (de.Value is IEnumerable trs)
                        {
                            foreach (object tr in trs)
                            {
                                object to = ProbeHelpers.GetMember(tr, "To");
                                if (to is AircraftStates.MaritimePatrol || to is HelicopterStates.MaritimePatrol) { mpState = to as IState; break; }
                            }
                        }
                        if (mpState != null) break;
                    }
                }
                if (mpState != null)
                {
                    unit.StateMachine.setState(mpState);
                    applied.Add($"Entered {mpState.GetType().FullName}");
                }
            }

            object layCycle = null;
            if (req.ProbeLaySonobouysCycle == true)
            {
                string chosenKey = req.ProbeLayActiveBuoy == true ? aKey : (pKey ?? aKey);
                if (string.IsNullOrEmpty(chosenKey))
                    throw new InvalidOperationException("Unit has no sonobuoy ammo loaded.");

                if (unit is Aircraft ac && ac.Ap != null)
                {
                    float hBefore = ac.Ap._headingGain;
                    float bBefore = ac.Ap._bankGain;
                    float savedAlt = ac.DesiredAltitude.Value;
                    var savedSpeed = ac.SpeedCommand?.Value;
                    int savedEngageCount = ac._currentEngageTasks != null ? ac._currentEngageTasks.Count : 0;

                    var mp = new AircraftStates.MaritimePatrol(ac, 8);
                    var lay = new AircraftStates.MaritimePatrol.LaySonobouys(mp, ac, 3, chosenKey);
                    lay.onEnter();
                    float? dropSpeed = null;
                    try { dropSpeed = ac.SpeedCommand?.Value?.GetDemandedSpeedInKnots(ac); } catch { }
                    int engageDelta = (ac._currentEngageTasks != null ? ac._currentEngageTasks.Count : 0) - savedEngageCount;
                    bool finishedImmediately = lay.IsFinished;
                    if (req.MutateApGainFactor.HasValue)
                    {
                        ac.Ap._headingGain *= req.MutateApGainFactor.Value;
                        ac.Ap._bankGain *= req.MutateApGainFactor.Value;
                    }
                    float hMid = ac.Ap._headingGain;
                    float bMid = ac.Ap._bankGain;
                    lay.onExit();
                    float hAfter = ac.Ap._headingGain;
                    float bAfter = ac.Ap._bankGain;

                    // Restore side effects on test unit so probe stays clean.
                    ac.DesiredAltitude.Value = savedAlt;
                    if (ac._currentEngageTasks != null && ac._currentEngageTasks.Count > savedEngageCount)
                        ac._currentEngageTasks.RemoveRange(savedEngageCount, ac._currentEngageTasks.Count - savedEngageCount);
                    if (ac._alignmentTasks != null) ac._alignmentTasks.Clear();
                    if (ac.Motioncontroller != null) ac.Motioncontroller.commandPositionOverride = false;
                    if (savedSpeed != null && ac.SpeedCommand != null) ac.SpeedCommand.Value = savedSpeed;

                    layCycle = new
                    {
                        buoyKey = chosenKey,
                        finishedImmediately,
                        engageTasksAdded = engageDelta,
                        demandedDropSpeedKnots = dropSpeed,
                        maxSpeedSeaLevelKnots = ac.Ap._maxSpeedSeaLevel,
                        headingGainBefore = hBefore,
                        headingGainMid = hMid,
                        headingGainAfter = hAfter,
                        bankGainBefore = bBefore,
                        bankGainMid = bMid,
                        bankGainAfter = bAfter
                    };
                }
                else if (unit is Helicopter helo)
                {
                    float savedAlt = helo.DesiredAltitude.Value;
                    var savedSpeed = helo.SpeedCommand?.Value;
                    int savedEngageCount = helo._currentEngageTasks != null ? helo._currentEngageTasks.Count : 0;
                    var mp = new HelicopterStates.MaritimePatrol(helo, 8);
                    var lay = new HelicopterStates.MaritimePatrol.LaySonobouys(mp, helo, 3, chosenKey);
                    Ammunition chosenAmmo = helo.getAmmunitionByName(chosenKey);
                    float launchMinFt = chosenAmmo?._ap != null ? chosenAmmo._ap._launchAltitudesInUnity.x * UnityToFeet : -1f;
                    float launchMaxFt = chosenAmmo?._ap != null ? chosenAmmo._ap._launchAltitudesInUnity.y * UnityToFeet : -1f;
                    float altBeforeFt = helo.DesiredAltitude.Value * UnityToFeet;
                    lay.onEnter();
                    float altAfterFt = helo.DesiredAltitude.Value * UnityToFeet;
                    float? dropSpeed = null;
                    try { dropSpeed = helo.SpeedCommand?.Value?.GetDemandedSpeedInKnots(helo); } catch { }
                    int engageDelta = (helo._currentEngageTasks != null ? helo._currentEngageTasks.Count : 0) - savedEngageCount;
                    bool finishedImmediately = lay.IsFinished;
                    lay.onExit();

                    helo.DesiredAltitude.Value = savedAlt;
                    if (helo._currentEngageTasks != null && helo._currentEngageTasks.Count > savedEngageCount)
                        helo._currentEngageTasks.RemoveRange(savedEngageCount, helo._currentEngageTasks.Count - savedEngageCount);
                    if (helo._alignmentTasks != null) helo._alignmentTasks.Clear();
                    if (helo.Motioncontroller != null) helo.Motioncontroller.commandPositionOverride = false;
                    if (savedSpeed != null && helo.SpeedCommand != null) helo.SpeedCommand.Value = savedSpeed;

                    layCycle = new
                    {
                        buoyKey = chosenKey,
                        finishedImmediately,
                        engageTasksAdded = engageDelta,
                        demandedDropSpeedKnots = dropSpeed,
                        maxSpeedSeaLevelKnots = helo._hp != null ? helo._hp._maxSpeedSeaLevel : helo._maxSpeedSeaLevel,
                        launchMinFt,
                        launchMaxFt,
                        altBeforeFt,
                        altAfterFt
                    };
                }
            }

            CountSonobuoys(unit, out int pAfter, out int aAfter, out _, out _);
            return new
            {
                unitId = unit.UniqueID,
                stateName = unit.StateMachine?.CurrentStateName ?? "Null",
                passiveSonobuoyAmmo = pAfter,
                activeSonobuoyAmmo = aAfter,
                applied,
                layCycle
            };
        }

        internal static object RunProbeIdentifyContactSafety(IdentifyContactProbePayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.AircraftUnitId, req?.AircraftUnitName, "probe_identify_contact_safety");
            if (!(unit is Aircraft ac) || ac._ai == null || ac._taskforce?.PlottingTable == null)
                throw new InvalidOperationException("probe_identify_contact_safety requires an Aircraft with AI and PlottingTable.");

            ObjectBase origClassify = ac._ai._objectToClassify;
            ObjectBase origIdentify = ac._ai._objectToIdentify;
            Order.Type origOrderType = ac.CurrentOrder?.Value != null ? ac.CurrentOrder.Value.OrderType : Order.Type.None;
            ObjectBase origOrderTarget = ac.CurrentOrder?.Value?.TargetUnit;
            FieldInfo orderGeoField = typeof(Order).GetField("_geoPosition", ProbeHelpers.AnyFlags);
            object origOrderGeo = (ac.CurrentOrder?.Value != null && orderGeoField != null) ? orderGeoField.GetValue(ac.CurrentOrder.Value) : null;
            bool origCmdOverride = ac.Motioncontroller != null && ac.Motioncontroller.commandPositionOverride;
            UnityEngine.Vector3 origCmdPos = ac.Motioncontroller != null ? ac.Motioncontroller.CommandPosition : default;
            float origDesiredAlt = ac.DesiredAltitude.Value;

            bool nullTargetThrew = false;
            bool nullTargetFinished = false;
            string nullTargetError = null;
            bool plottedUsedKnownPos = false;
            bool plottedMatchedRawTargetPos = false;
            bool exitClearedBoth = false;
            bool plottedThrew = false;
            string plottedError = null;

            try
            {
                // Case A: null target must NOT throw and must set IsFinished = true.
                ac._ai._objectToClassify = null;
                ac._ai._objectToIdentify = null;
                try
                {
                    if (req.Surface)
                    {
                        var st = new AircraftStates.IdentifySurfaceContact(ac, 6);
                        st.onEnter();
                        nullTargetFinished = st.IsFinished;
                        st.onExit();
                    }
                    else
                    {
                        var st = new AircraftStates.IdentifySubSurfaceContact(ac, 6);
                        st.onEnter();
                        nullTargetFinished = st.IsFinished;
                        st.onExit();
                    }
                }
                catch (Exception ex)
                {
                    nullTargetThrew = true;
                    nullTargetError = ex.GetType().Name + ": " + ex.Message;
                }

                // Case B: offset KnownUnityPosition must be used instead of raw target.transform.position.
                if (req.TargetUnitId.HasValue || !string.IsNullOrWhiteSpace(req.TargetUnitName))
                {
                    ObjectBase target = ProbeHelpers.FindUnitOrThrow(req.TargetUnitId, req.TargetUnitName, "probe_identify_target");
                    var table = ac._taskforce.PlottingTable;
                    Vehicle veh = table.VehicleForObject(target);
                    bool createdTempVeh = false;
                    if (veh == null)
                    {
                        veh = new Vehicle
                        {
                            ReportingSide = ac._taskforce,
                            Table = table,
                            Object = target,
                            Id = 9991
                        };
                        table.LocalVehicles[target] = veh;
                        table.Vehicles.Add(veh);
                        createdTempVeh = true;
                    }
                    FieldInfo detField = typeof(Vehicle).GetField("DetectedPosition", ProbeHelpers.AnyFlags);
                    FieldInfo extField = typeof(Vehicle).GetField("ExtrapolatedPosition", ProbeHelpers.AnyFlags);
                    FieldInfo selfField = typeof(Vehicle).GetField("_isSelfCached", ProbeHelpers.AnyFlags);
                    object oldDet = detField?.GetValue(veh);
                    object oldExt = extField?.GetValue(veh);
                    object oldSelf = selfField?.GetValue(veh);
                    Taskforce oldUt = veh.UnitTaskforce.Value;
                    try
                    {
                        var fakePos = target.transform.position + new UnityEngine.Vector3(500f, 0f, 500f);
                        GeoPosition fakeGeo = Utils.worldPositionFromUnityToLongLat(fakePos, Globals._currentCenterTile);
                        object fakeTuple = MakeVehiclePositionEstimateTuple(detField, fakeGeo);
                        detField?.SetValue(veh, fakeTuple);
                        extField?.SetValue(veh, fakeTuple);
                        selfField?.SetValue(veh, true);
                        veh.UnitTaskforce.Value = null; // Unknown so Identify state stays active during onFixedUpdate.
                        ac._ai._objectToClassify = target;
                        ac._ai._objectToIdentify = target;

                        try
                        {
                            var expectedLocal = Utils.longLatToLocalV3(fakeGeo, Globals._currentCenterTile);
                            if (req.Surface)
                            {
                                var st = new AircraftStates.IdentifySurfaceContact(ac, 6);
                                st.onEnter();
                                st.onFixedUpdate();
                                var cmd = ac.Motioncontroller != null ? ac.Motioncontroller.CommandPosition : UnityEngine.Vector3.zero;
                                plottedUsedKnownPos = (cmd - expectedLocal).sqrMagnitude < 1.0f;
                                plottedMatchedRawTargetPos = (cmd - target.transform.position).sqrMagnitude < 1.0f;
                                st.onExit();
                            }
                            else
                            {
                                var st = new AircraftStates.IdentifySubSurfaceContact(ac, 6);
                                st.onEnter();
                                st.onFixedUpdate();
                                var cmd = ac.Motioncontroller != null ? ac.Motioncontroller.CommandPosition : UnityEngine.Vector3.zero;
                                plottedUsedKnownPos = (cmd - expectedLocal).sqrMagnitude < 1.0f;
                                plottedMatchedRawTargetPos = (cmd - target.transform.position).sqrMagnitude < 1.0f;
                                st.onExit();
                            }
                            exitClearedBoth = ac._ai._objectToIdentify == null && ac._ai._objectToClassify == null;
                        }
                        catch (Exception ex)
                        {
                            plottedThrew = true;
                            plottedError = ex.GetType().Name + ": " + ex.Message;
                        }
                    }
                    finally
                    {
                        detField?.SetValue(veh, oldDet);
                        extField?.SetValue(veh, oldExt);
                        selfField?.SetValue(veh, oldSelf);
                        veh.UnitTaskforce.Value = oldUt;
                        if (createdTempVeh)
                        {
                            table.LocalVehicles.Remove(target);
                            table.Vehicles.Remove(veh);
                        }
                    }
                }
            }
            finally
            {
                ac._ai._objectToClassify = origClassify;
                ac._ai._objectToIdentify = origIdentify;
                ac.setOrder(origOrderType, origOrderTarget, displayOrderText: false);
                if (ac.CurrentOrder?.Value != null && orderGeoField != null && origOrderGeo != null)
                    orderGeoField.SetValue(ac.CurrentOrder.Value, origOrderGeo);
                ac.DesiredAltitude.Value = origDesiredAlt;
                if (ac.Motioncontroller != null)
                {
                    ac.Motioncontroller.commandPositionOverride = origCmdOverride;
                    ac.Motioncontroller.CommandPosition = origCmdPos;
                }
            }

            return new
            {
                aircraftUnitId = ac.UniqueID,
                surface = req.Surface,
                nullTargetThrew,
                nullTargetFinished,
                nullTargetError,
                plottedThrew,
                plottedError,
                plottedUsedKnownPos,
                plottedMatchedRawTargetPos,
                exitClearedBoth
            };
        }

        internal static object RunAswAssignmentCheck(AswAssignmentCheckPayload req)
        {
            ObjectBase unit = ProbeHelpers.FindUnitOrThrow(req?.UnitId, req?.UnitName, "run_asw_assignment_check");
            Taskforce tf = unit._taskforce;
            if (tf == null)
                throw new InvalidOperationException("Unit has no Taskforce.");

            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type aswStateType = game?.GetType("SPEAR.Ai.AiAswRuntimeState", false);

            if (req.ClearAssignmentsFirst && aswStateType != null)
            {
                MethodInfo reset = ProbeHelpers.FindStaticMethod(aswStateType, "Reset", 0);
                reset?.Invoke(null, null);
                foreach (var lst in new[] { tf._taskforceHelicopters, tf._taskforceAircraft, tf._taskforceVessels, tf._taskforceSubmarines })
                {
                    if (lst == null) continue;
                    for (int i = 0; i < lst.Count; i++)
                        lst[i]?._ai?._contactsToInvestigate?.Clear();
                }
            }

            if (req.ForcePlotTarget && req.TargetUnitId.HasValue && tf.PlottingTable != null)
            {
                ObjectBase target = ProbeHelpers.FindUnitOrThrow(req.TargetUnitId.Value, null, "force_plot_target");
                Vehicle veh = tf.PlottingTable.VehicleForObject(target);
                if (veh == null)
                {
                    veh = new Vehicle
                    {
                        ReportingSide = tf,
                        Table = tf.PlottingTable,
                        Object = target,
                        Id = 9992
                    };
                    tf.PlottingTable.LocalVehicles[target] = veh;
                    tf.PlottingTable.Vehicles.Add(veh);
                }
                FieldInfo detField = typeof(Vehicle).GetField("DetectedPosition", ProbeHelpers.AnyFlags);
                FieldInfo extField = typeof(Vehicle).GetField("ExtrapolatedPosition", ProbeHelpers.AnyFlags);
                FieldInfo selfField = typeof(Vehicle).GetField("_isSelfCached", ProbeHelpers.AnyFlags);
                GeoPosition geo = target.getGeoPosition();
                object tuple = MakeVehiclePositionEstimateTuple(detField, geo);
                detField?.SetValue(veh, tuple);
                extField?.SetValue(veh, tuple);
                selfField?.SetValue(veh, true);
                if (!string.IsNullOrWhiteSpace(req.Relationship) &&
                    Enum.TryParse<RelationsState>(req.Relationship, true, out RelationsState rel))
                {
                    if (rel == RelationsState.Hostile)
                    {
                        veh.UnitTaskforce.Value = target._taskforce;
                        veh.Identified.Value = true;
                    }
                    else
                    {
                        veh.UnitTaskforce.Value = null;
                        veh.Identified.Value = false;
                    }
                }
            }

            if (req.Formation && unit.Formation != null)
                unit.Formation.CheckASWAssignment();
            else
                tf.CheckASWAssignment();

            List<object> assignments = new List<object>();
            int trackCount = aswStateType != null ? Convert.ToInt32(ProbeHelpers.GetStaticMember(aswStateType, "AswAssignmentTrackCount") ?? 0) : 0;
            int assignedCount = aswStateType != null ? Convert.ToInt32(ProbeHelpers.GetStaticMember(aswStateType, "AswAssignedUnitCount") ?? 0) : 0;
            IDictionary assignedDict = aswStateType != null ? ProbeHelpers.GetStaticMember(aswStateType, "_unitAssignedTarget") as IDictionary : null;

            foreach (var lst in new[] { tf._taskforceHelicopters, tf._taskforceAircraft, tf._taskforceVessels, tf._taskforceSubmarines })
            {
                if (lst == null) continue;
                for (int i = 0; i < lst.Count; i++)
                {
                    ObjectBase u = lst[i];
                    if (u == null) continue;
                    int? targetId = null;
                    if (assignedDict != null && assignedDict.Contains(u.UniqueID))
                        targetId = ProbeHelpers.GetInt(assignedDict[u.UniqueID], "TargetUnitId");
                    CountSonobuoys(u, out int pAmt, out int aAmt, out _, out _);
                    assignments.Add(new
                    {
                        unitId = u.UniqueID,
                        unitName = u.DisplayNameShort ?? string.Empty,
                        unitType = u.GetType().Name,
                        assignedTargetId = targetId,
                        contactsToInvestigateCount = u._ai?._contactsToInvestigate != null ? u._ai._contactsToInvestigate.Count : 0,
                        hasSonar = u._obp?._sonarSystems != null && u._obp._sonarSystems.Count > 0,
                        hasTowedSonar = u.HasTowedSonar(),
                        passiveBuoys = pAmt,
                        activeBuoys = aAmt
                    });
                }
            }

            int enemiesInvestigatingTargetCount = 0;
            if (req.TargetUnitId.HasValue)
            {
                ObjectBase tgt = ProbeHelpers.FindUnitOrThrow(req.TargetUnitId.Value, null, "check_target_investigating");
                enemiesInvestigatingTargetCount = tgt._ai?._enemiesInvestigatingThisUnit != null ? tgt._ai._enemiesInvestigatingThisUnit.Count : 0;
            }

            return new
            {
                taskforceName = tf.DisplayName ?? tf._nameInMissionFile ?? string.Empty,
                trackCount,
                assignedCount,
                enemiesInvestigatingTargetCount,
                assignments
            };
        }

        private static object MakeVehiclePositionEstimateTuple(FieldInfo backingField, GeoPosition geo)
        {
            if (backingField == null)
                return null;
            Type nullableType = backingField.FieldType;
            Type tupleType = Nullable.GetUnderlyingType(nullableType) ?? nullableType;
            Type[] args = tupleType.GetGenericArguments();
            if (args.Length != 3)
                return null;
            object eig = Activator.CreateInstance(args[1]);
            object ent = Activator.CreateInstance(args[2]);
            return Activator.CreateInstance(tupleType, geo, eig, ent);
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
