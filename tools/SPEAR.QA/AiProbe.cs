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

    internal static class AiProbe
    {
        private const double HandoverDurationSec = 6.0;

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
                pendingSemiAutoTargets = pendingTargets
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
    }
}
