#nullable disable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Reflection.Emit;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Vanilla doctrine, target-list, multi-turret gun overwrite guard, and unit-aware
    /// alert propagation fixes targeting Sea Power [stable]:
    /// 1. AI.GetPossibleTargetsList AntiStructures duplicate Port -> Bridge.
    /// 2. TacticalDoctrineViewModel.Dispose event &amp; RulePanel cleanup.
    /// 3. Expose the 8 missing *TransitTelegraph / *LoiterTelegraph doctrine items with 0..5 clamping.
    /// 4. ObjectBase.HandleEngageTasks multi-turret gun overwrite guard.
    /// 5. Taskforce.RaiseAlert / UnitFormation.RaiseAlert / AI.CheckForRaiseAlert localized,
    ///    role/EMCON/Hold/C2-isolation-aware alert propagation (fixing the one-shot latch).
    /// Zero allocations on hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class VanillaFixesAndAlertPatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float AlertCommsRangeUnity = 40.0f * UnityPerNmi;

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<TacticalDoctrine, List<ITacticalDoctrineItem>> RefAircraftSettings =
            AccessTools.FieldRefAccess<TacticalDoctrine, List<ITacticalDoctrineItem>>("_aircraftSettings");
        private static readonly AccessTools.FieldRef<TacticalDoctrine, List<ITacticalDoctrineItem>> RefHelicopterSettings =
            AccessTools.FieldRefAccess<TacticalDoctrine, List<ITacticalDoctrineItem>>("_helicopterSettings");
        private static readonly AccessTools.FieldRef<TacticalDoctrine, List<ITacticalDoctrineItem>> RefShipSettings =
            AccessTools.FieldRefAccess<TacticalDoctrine, List<ITacticalDoctrineItem>>("_shipSettings");
        private static readonly AccessTools.FieldRef<TacticalDoctrine, List<ITacticalDoctrineItem>> RefSubmarineSettings =
            AccessTools.FieldRefAccess<TacticalDoctrine, List<ITacticalDoctrineItem>>("_submarineSettings");
        private static readonly AccessTools.FieldRef<TacticalDoctrineValueViewModel, string> RefValueVmLabelKey =
            AccessTools.FieldRefAccess<TacticalDoctrineValueViewModel, string>("_labelKey");

        private static readonly AccessTools.FieldRef<TacticalDoctrineViewModel, ObjectBase> RefDoctrineSelectedObj =
            AccessTools.FieldRefAccess<TacticalDoctrineViewModel, ObjectBase>("_selectedObject");
        private static readonly AccessTools.FieldRef<TacticalDoctrineViewModel, UnitFormation> RefDoctrineSelectedForm =
            AccessTools.FieldRefAccess<TacticalDoctrineViewModel, UnitFormation>("_selectedFormation");
        private static readonly MethodInfo MethodSelectedObjChanged =
            AccessTools.Method(typeof(TacticalDoctrineViewModel), "SelectedObject_PropertyChanged");
        private static readonly MethodInfo MethodSelectedFormChanged =
            AccessTools.Method(typeof(TacticalDoctrineViewModel), "SelectedFormation_PropertyChanged");

        private static readonly FieldInfo FieldLandUnitSubType =
            AccessTools.Field(typeof(LandUnitParameters), nameof(LandUnitParameters._landUnitSubType));
        private static readonly FieldInfo FieldGunWeapons =
            AccessTools.Field(typeof(ObjectBaseParameters), nameof(ObjectBaseParameters._gunWeapons));
        private static readonly FieldInfo FieldCurrentEngageTasks =
            AccessTools.Field(typeof(ObjectBase), nameof(ObjectBase._currentEngageTasks));
        private static readonly MethodInfo HelperShouldAssignGunMount =
            AccessTools.Method(typeof(VanillaFixesAndAlertPatch), nameof(ShouldAssignGunMount));

        // Main-thread reusable scratch buffer for alert seed units (zero-GC).
        private static readonly List<ObjectBase> _alertSeeds = new List<ObjectBase>(32);

        // -----------------------------------------------------------------
        // 1. AI.GetPossibleTargetsList: AntiStructures duplicate Port -> Bridge
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "GetPossibleTargetsList")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> GetPossibleTargetsListTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int portVal = (int)LandUnitParameters.LandUnitSubType.Port;
            int bridgeVal = (int)LandUnitParameters.LandUnitSubType.Bridge;
            int instVal = (int)LandUnitParameters.LandUnitSubType.Installation;
            int oilVal = (int)LandUnitParameters.LandUnitSubType.OilRig;

            int patched = 0;
            for (int i = 0; i < codes.Count - 12; i++)
            {
                // AntiStructures checks Installation, Port, Port, OilRig in sequence.
                if (FieldLandUnitSubType == null || !codes[i].LoadsField(FieldLandUnitSubType))
                    continue;
                if (!IsLdcI4Value(codes[i + 1], instVal))
                    continue;

                // Scan ahead within the same if-chain for two consecutive comparisons against Port followed by OilRig.
                int firstPortIdx = -1;
                int secondPortIdx = -1;
                bool sawOilRig = false;
                for (int j = i + 2; j < Math.Min(codes.Count - 1, i + 28); j++)
                {
                    if (!codes[j].LoadsField(FieldLandUnitSubType))
                        continue;

                    if (IsLdcI4Value(codes[j + 1], portVal))
                    {
                        if (firstPortIdx < 0) firstPortIdx = j + 1;
                        else if (secondPortIdx < 0) secondPortIdx = j + 1;
                    }
                    else if (IsLdcI4Value(codes[j + 1], oilVal))
                    {
                        sawOilRig = true;
                        break;
                    }
                }

                if (firstPortIdx >= 0 && secondPortIdx >= 0 && sawOilRig)
                {
                    SetLdcI4Value(codes[secondPortIdx], bridgeVal);
                    patched++;
                    break;
                }
            }

            if (patched == 0)
                AiPlugin.Log?.LogWarning("[AI] GetPossibleTargetsList AntiStructures duplicate Port anchor not found.");

            return codes;
        }

        // -----------------------------------------------------------------
        // 2. TacticalDoctrineViewModel.Dispose: detach events & RulePanels
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(TacticalDoctrineViewModel), nameof(TacticalDoctrineViewModel.Dispose))]
        [HarmonyPostfix]
        private static void TacticalDoctrineViewModelDisposePostfix(TacticalDoctrineViewModel __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return;

            ObjectBase selObj = RefDoctrineSelectedObj != null ? RefDoctrineSelectedObj(__instance) : null;
            if (selObj != null && MethodSelectedObjChanged != null)
            {
                var handler = (PropertyChangedEventHandler)Delegate.CreateDelegate(
                    typeof(PropertyChangedEventHandler), __instance, MethodSelectedObjChanged);
                selObj.PropertyChanged -= handler;
                RefDoctrineSelectedObj(__instance) = null;
            }

            UnitFormation selForm = RefDoctrineSelectedForm != null ? RefDoctrineSelectedForm(__instance) : null;
            if (selForm != null && MethodSelectedFormChanged != null)
            {
                var handler = (PropertyChangedEventHandler)Delegate.CreateDelegate(
                    typeof(PropertyChangedEventHandler), __instance, MethodSelectedFormChanged);
                selForm.PropertyChanged -= handler;
                RefDoctrineSelectedForm(__instance) = null;
            }

            if (__instance.Tabs != null)
            {
                for (int t = 0; t < __instance.Tabs.Count; t++)
                {
                    var tab = __instance.Tabs[t];
                    if (tab?.Items == null)
                        continue;
                    for (int c = 0; c < tab.Items.Count; c++)
                        tab.Items[c]?.RulePanel?.Detach();
                }
            }
        }

        // -----------------------------------------------------------------
        // 3. Expose 8 missing *Telegraph doctrine settings + 0..5 clamping
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(TacticalDoctrine), "InitializeAircraftSettings")]
        [HarmonyPostfix]
        private static void InitAircraftSettingsPostfix(TacticalDoctrine __instance)
        {
            InsertPair(RefAircraftSettings(__instance), __instance.AircraftTransitTelegraph, __instance.AircraftLoiterTelegraph);
        }

        [HarmonyPatch(typeof(TacticalDoctrine), "InitializeHelicopterSettings")]
        [HarmonyPostfix]
        private static void InitHelicopterSettingsPostfix(TacticalDoctrine __instance)
        {
            InsertPair(RefHelicopterSettings(__instance), __instance.HelicopterTransitTelegraph, __instance.HelicopterLoiterTelegraph);
        }

        [HarmonyPatch(typeof(TacticalDoctrine), "InitializeShipSettings")]
        [HarmonyPostfix]
        private static void InitShipSettingsPostfix(TacticalDoctrine __instance)
        {
            InsertPair(RefShipSettings(__instance), __instance.VesselTransitTelegraph, __instance.VesselLoiterTelegraph);
        }

        [HarmonyPatch(typeof(TacticalDoctrine), "InitializeSubmarineSettings")]
        [HarmonyPostfix]
        private static void InitSubmarineSettingsPostfix(TacticalDoctrine __instance)
        {
            InsertPair(RefSubmarineSettings(__instance), __instance.SubmarineTransitTelegraph, __instance.SubmarineLoiterTelegraph);
        }

        [HarmonyPatch(typeof(TacticalDoctrineValueViewModel), nameof(TacticalDoctrineValueViewModel.Value), MethodType.Setter)]
        [HarmonyPrefix]
        private static void ClampTelegraphValuePrefix(TacticalDoctrineValueViewModel __instance, ref int value)
        {
            if (!AiPlugin.IsActive || __instance == null || RefValueVmLabelKey == null)
                return;

            string key = RefValueVmLabelKey(__instance);
            if (key == "TransitTelegraph" || key == "LoiterTelegraph")
                value = AiEngagementMath.ClampTelegraph(value);
        }

        private static void InsertPair(List<ITacticalDoctrineItem> list, ITacticalDoctrineItem transit, ITacticalDoctrineItem loiter)
        {
            if (!AiPlugin.IsActive || list == null)
                return;

            if (loiter != null && !list.Contains(loiter))
                list.Insert(0, loiter);
            if (transit != null && !list.Contains(transit))
                list.Insert(0, transit);
        }

        // -----------------------------------------------------------------
        // 4. ObjectBase.HandleEngageTasks: multi-turret gun overwrite guard
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.HandleEngageTasks))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> HandleEngageTasksGunGuardTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int gunListIdx = -1;
            for (int i = 0; i < codes.Count; i++)
            {
                if (FieldGunWeapons != null && codes[i].LoadsField(FieldGunWeapons))
                {
                    gunListIdx = i;
                    break;
                }
            }

            if (gunListIdx < 0)
            {
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks _gunWeapons anchor not found; gun overwrite guard skipped.");
                return codes;
            }

            // Inside `foreach (WeaponSystemGun gunWeapon in _obp._gunWeapons)`:
            // Find `gunWeapon._takenEngageTask = _currentEngageTasks[i];` and inject
            // `if (!ShouldAssignGunMount(gunWeapon, _currentEngageTasks[i])) continue;`
            FieldInfo takenTaskField = AccessTools.Field(typeof(WeaponSystem), nameof(WeaponSystem._takenEngageTask));
            int assignIdx = -1;
            for (int j = gunListIdx; j < Math.Min(codes.Count, gunListIdx + 90); j++)
            {
                if (takenTaskField != null && codes[j].StoresField(takenTaskField))
                {
                    assignIdx = j;
                    break;
                }
            }

            if (assignIdx < 0)
            {
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks gun _takenEngageTask assignment anchor not found.");
                return codes;
            }

            // Walk backward from assignIdx to capture original `ldloc gunWeapon` and `ldloc i` instructions
            // (preserving original LocalBuilder operands avoids byte/LocalBuilder mismatch in HarmonyX).
            int stmtStart = -1;
            CodeInstruction gunLoadInstr = null;
            CodeInstruction iLoadInstr = null;
            for (int j = assignIdx - 1; j >= Math.Max(gunListIdx, assignIdx - 10); j--)
            {
                if (codes[j].opcode == OpCodes.Callvirt && codes[j].operand is MethodInfo mi && mi.Name == "get_Item" && j >= 1 && GetLdLocIndex(codes[j - 1]) >= 0)
                {
                    iLoadInstr = codes[j - 1].Clone();
                }
                if (codes[j].opcode == OpCodes.Ldarg_0 && j >= 1 && GetLdLocIndex(codes[j - 1]) >= 0)
                {
                    gunLoadInstr = codes[j - 1].Clone();
                    stmtStart = j - 1;
                    break;
                }
            }

            // Use the foreach loop header's `br -> MoveNext()` at gunListIdx + 3 as the exact `continue` target.
            // Store as object to avoid mscorlib Label CS7069.
            object continueOperand = null;
            if (gunListIdx + 3 < codes.Count &&
                (codes[gunListIdx + 3].opcode == OpCodes.Br || codes[gunListIdx + 3].opcode == OpCodes.Br_S) &&
                codes[gunListIdx + 3].operand != null)
            {
                continueOperand = codes[gunListIdx + 3].operand;
            }

            if (stmtStart < 0 || gunLoadInstr == null || iLoadInstr == null || continueOperand == null)
            {
                AiPlugin.Log?.LogWarning($"[AI] HandleEngageTasks gun guard anchors incomplete (stmt={stmtStart}, gun={gunLoadInstr != null}, i={iLoadInstr != null}, lbl={continueOperand != null}).");
                return codes;
            }

            var inject = new List<CodeInstruction>
            {
                gunLoadInstr,
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, FieldCurrentEngageTasks),
                iLoadInstr,
                new CodeInstruction(OpCodes.Callvirt, AccessTools.Method(typeof(List<EngageTask>), "get_Item", new[] { typeof(int) })),
                new CodeInstruction(OpCodes.Call, HelperShouldAssignGunMount),
                new CodeInstruction(OpCodes.Brfalse, continueOperand)
            };

            // Preserve any branch label targeting stmtStart by overwriting in place and moving original op after guard.
            var origStart = new CodeInstruction(codes[stmtStart].opcode, codes[stmtStart].operand);
            codes[stmtStart].opcode = inject[0].opcode;
            codes[stmtStart].operand = inject[0].operand;
            inject.RemoveAt(0);
            inject.Add(origStart);
            codes.InsertRange(stmtStart + 1, inject);
            return codes;
        }

        private static bool ShouldAssignGunMount(WeaponSystemGun gunWeapon, EngageTask incomingTask)
        {
            if (!AiPlugin.IsActive)
                return true;
            if (gunWeapon == null || incomingTask == null)
                return false;

            bool isDifferentTarget = gunWeapon._targetObject != incomingTask._targetObject ||
                                     (gunWeapon._targetObject == null &&
                                      (gunWeapon._targetPosition - incomingTask.TargetPosition).sqrMagnitude >= 1f);

            return AiEngagementMath.ShouldOverwriteGunMount(
                gunWeapon.Inoperable.Value,
                gunWeapon._isOffline,
                incomingTask._isAutoAttack,
                gunWeapon._executingEngageTask,
                isDifferentTarget,
                gunWeapon._isAutoEngaging,
                gunWeapon._engageTaskPriority,
                incomingTask._priority);
        }

        // -----------------------------------------------------------------
        // 5. Unit-aware alert propagation (Taskforce / UnitFormation / AI)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Taskforce), nameof(Taskforce.RaiseAlert))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        private static bool TaskforceRaiseAlertPrefix(Taskforce __instance, bool panic)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            bool isPlayerTf = __instance.Side == Taskforce.TfType.Player;
            if (isPlayerTf)
                return false;

            // Keep _isOnAlert compatibility for CancelAlert, but do NOT let a one-shot flag
            // permanently suppress localized alerts for another formation 80+ nm away.
            __instance._isOnAlert = true;

            _alertSeeds.Clear();
            var units = __instance.TaskforceObjects;
            if (units == null)
                return false;

            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase u = units[i];
                if (u == null || u.IsDestroyed || !u.isUnit())
                    continue;

                if (u.HasObservedIdentifiedInboundWeapon() || (u._threats != null && u._threats.Count > 0))
                    _alertSeeds.Add(u);
            }

            // If no unit has local _threats populated yet (first tick after taskforce plot contact),
            // seed from friendly units within comms reach of any hostile plotted contact position.
            if (_alertSeeds.Count == 0 && __instance.PlottingTable?.LocalVehicles != null)
            {
                float maxDistSq = AlertCommsRangeUnity * AlertCommsRangeUnity;
                foreach (var kv in __instance.PlottingTable.LocalVehicles)
                {
                    Vehicle veh = kv.Value;
                    ObjectBase key = kv.Key;
                    if (veh == null || key == null || (!key.isUnit() && !key.isWeapon()) ||
                        veh.CurrentRelationship() != RelationsState.Hostile || !veh.KnownUnityPosition.HasValue)
                    {
                        continue;
                    }

                    Vector3 contactPos = veh.KnownUnityPosition.Value;
                    for (int i = 0; i < units.Count; i++)
                    {
                        ObjectBase u = units[i];
                        if (u == null || u.IsDestroyed || !u.isUnit() || _alertSeeds.Contains(u))
                            continue;

                        if ((u.transform.position - contactPos).sqrMagnitude <= maxDistSq)
                            _alertSeeds.Add(u);
                    }
                }
            }

            // Note: we deliberately ignore vanilla's `if (AIPlayer.IsForcedToDisable) panic = true` fleet-wide flip.
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase u = units[i];
                if (u == null || u.IsDestroyed || !u.isUnit())
                    continue;

                bool withinReach = _alertSeeds.Count == 0
                    ? false
                    : IsWithinAnySeedCommsReach(u, _alertSeeds);
                ApplyUnitAlertResponse(u, isPlayerTf, withinReach, allowEscalate: panic);
            }

            _alertSeeds.Clear();
            return false;
        }

        [HarmonyPatch(typeof(UnitFormation), nameof(UnitFormation.RaiseAlert))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        private static bool UnitFormationRaiseAlertPrefix(UnitFormation __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            if (__instance._taskforce != null && __instance._taskforce.Side == Taskforce.TfType.Player)
                return false;

            __instance._isOnAlert = true;
            if (__instance.Stations == null)
                return false;

            for (int i = 0; i < __instance.Stations.Count; i++)
            {
                ObjectBase u = __instance.Stations[i]?.UnitObject;
                if (u == null || u.IsDestroyed || u._ai == null)
                    continue;

                ApplyUnitAlertResponse(u, isPlayerTf: false, withinReach: true, allowEscalate: true);
            }
            return false;
        }

        [HarmonyPatch(typeof(AI), nameof(AI.CheckForRaiseAlert))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Low)]
        private static bool AiCheckForRaiseAlertPrefix(AI __instance, bool forceAlert)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || host.IsDestroyed || host._taskforce == null)
                return false;

            bool isPlayerTf = host._taskforce.Side == Taskforce.TfType.Player || host.IsPlayerObject;
            if (isPlayerTf)
                return false;

            bool inbound = host.HasObservedIdentifiedInboundWeapon();
            bool hasThreats = host._threats != null && host._threats.Count > 0;
            if (!forceAlert && !hasThreats && !inbound)
                return false;

            __instance._alertRaisedTime = GameTime.missionElapsedTime;
            bool wasOnAlert = __instance._onAlert;

            if (__instance._goesActiveOnAlert)
                ApplyUnitAlertResponse(host, isPlayerTf: false, withinReach: true, allowEscalate: true);

            __instance._onAlert = true;

            // Propagate only to reachable non-isolated units (same formation, <= 40 nm, or Tier 3+ datalink link).
            if (!wasOnAlert && host._taskforce._taskforceUnits != null && !IsC2Isolated(host))
            {
                var tfUnits = host._taskforce._taskforceUnits;
                for (int i = 0; i < tfUnits.Count; i++)
                {
                    ObjectBase mate = tfUnits[i];
                    if (mate == null || mate == host || mate.IsDestroyed || mate._ai == null)
                        continue;

                    if (!IsWithinUnitCommsReach(host, mate))
                        continue;

                    if (!mate._ai._onAlert && mate._ai._goesActiveOnAlert)
                    {
                        ApplyUnitAlertResponse(mate, isPlayerTf: false, withinReach: true, allowEscalate: true);
                        mate._ai._alertRaisedTime = GameTime.missionElapsedTime;
                        mate._ai._onAlert = true;
                    }
                }
            }

            return false;
        }

        private static void ApplyUnitAlertResponse(
            ObjectBase unit,
            bool isPlayerTf,
            bool withinReach,
            bool allowEscalate)
        {
            if (unit == null || unit.IsDestroyed)
                return;

            bool c2Isolated = IsC2Isolated(unit);
            bool ewSuppress = EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable(unit);
            bool isSub = unit._type == ObjectBase.ObjectType.Submarine;
            bool isAux = IsUnarmedAuxiliary(unit);
            bool forcedEmcon = unit.Emcon.Value || (unit._ai != null && unit._ai._excludeFromAIRadarRoutine);
            bool inbound = unit.HasObservedIdentifiedInboundWeapon();

            if (AiEngagementMath.ShouldAlertEnableUnitSensors(
                    isPlayerTf,
                    unit.IsDestroyed,
                    c2Isolated,
                    ewSuppress,
                    isSub,
                    isAux,
                    forcedEmcon,
                    inbound,
                    withinReach))
            {
                unit.EnableAllActiveSensors();
            }

            if (allowEscalate && AiEngagementMath.ShouldAlertEscalateWeaponsFree(
                    isPlayerTf,
                    unit.IsDestroyed,
                    c2Isolated,
                    unit._weaponStatus == ObjectBase.WeaponStatus.Hold,
                    unit._weaponStatus == ObjectBase.WeaponStatus.Tight,
                    isAux,
                    withinReach,
                    inbound))
            {
                unit._weaponStatus = ObjectBase.WeaponStatus.Free;
            }
        }

        private static bool IsWithinAnySeedCommsReach(ObjectBase candidate, List<ObjectBase> seeds)
        {
            for (int i = 0; i < seeds.Count; i++)
            {
                ObjectBase seed = seeds[i];
                if (seed == candidate || IsWithinUnitCommsReach(seed, candidate))
                    return true;
            }
            return false;
        }

        private static bool IsWithinUnitCommsReach(ObjectBase origin, ObjectBase candidate)
        {
            if (origin == null || candidate == null || origin.IsDestroyed || candidate.IsDestroyed)
                return false;

            if (IsC2Isolated(origin) || IsC2Isolated(candidate))
                return false;

            bool sameFormation = origin.Formation != null && ReferenceEquals(origin.Formation, candidate.Formation);
            float dist = Vector3.Distance(origin.transform.position, candidate.transform.position);
            bool hasTier3Link = ReactionTime.DatalinkTier(origin) >= 3 && ReactionTime.DatalinkTier(candidate) >= 3;
            return AiEngagementMath.IsUnitWithinAlertCommsReach(sameFormation, dist, AlertCommsRangeUnity, hasTier3Link);
        }

        private static bool IsC2Isolated(ObjectBase unit)
        {
            return unit != null &&
                   EwC2AttackManager.TryGetVictimState(unit, out var snap) &&
                   snap.LocalPlotOnly;
        }

        private static bool IsUnarmedAuxiliary(ObjectBase unit)
        {
            if (unit?._obp == null)
                return false;

            var roles = unit._obp._unitRoles;
            if (roles != null && roles.Count > 0)
            {
                bool hasAuxRole = false;
                bool hasCombatRole = false;
                for (int i = 0; i < roles.Count; i++)
                {
                    switch (roles[i])
                    {
                        case ObjectBaseParameters.UnitRoles.SmallCivilian:
                        case ObjectBaseParameters.UnitRoles.Merchant:
                        case ObjectBaseParameters.UnitRoles.Passenger:
                        case ObjectBaseParameters.UnitRoles.Airliner:
                        case ObjectBaseParameters.UnitRoles.RAS:
                        case ObjectBaseParameters.UnitRoles.Tanker:
                        case ObjectBaseParameters.UnitRoles.SAR:
                        case ObjectBaseParameters.UnitRoles.Transport:
                        case ObjectBaseParameters.UnitRoles.LifeRaft:
                            hasAuxRole = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.Carrier:
                        case ObjectBaseParameters.UnitRoles.CVS:
                        case ObjectBaseParameters.UnitRoles.CVL:
                        case ObjectBaseParameters.UnitRoles.AAW:
                        case ObjectBaseParameters.UnitRoles.ASW:
                        case ObjectBaseParameters.UnitRoles.ASuW:
                        case ObjectBaseParameters.UnitRoles.ASuW_VLR:
                        case ObjectBaseParameters.UnitRoles.ASuW_Gun:
                        case ObjectBaseParameters.UnitRoles.NGFS:
                        case ObjectBaseParameters.UnitRoles.FAC:
                        case ObjectBaseParameters.UnitRoles.Fighter:
                        case ObjectBaseParameters.UnitRoles.Bomber:
                        case ObjectBaseParameters.UnitRoles.HeavyBomber:
                        case ObjectBaseParameters.UnitRoles.Attack:
                        case ObjectBaseParameters.UnitRoles.SEAD:
                        case ObjectBaseParameters.UnitRoles.AEW:
                        case ObjectBaseParameters.UnitRoles.EW:
                        case ObjectBaseParameters.UnitRoles.MPA:
                        case ObjectBaseParameters.UnitRoles.Recon:
                            hasCombatRole = true;
                            break;
                    }
                }

                if (hasAuxRole && !hasCombatRole)
                    return true;
            }

            if (unit is Vessel)
            {
                bool noWeapons = (unit._obp._launcherWeapons == null || unit._obp._launcherWeapons.Count == 0) &&
                                 (unit._obp._gunWeapons == null || unit._obp._gunWeapons.Count == 0) &&
                                 (unit._obp._ciwsWeapons == null || unit._obp._ciwsWeapons.Count == 0);
                if (noWeapons)
                    return true;
            }

            return false;
        }

        private static bool IsLdcI4Value(CodeInstruction ci, int expected)
        {
            if (ci.opcode == OpCodes.Ldc_I4_0) return expected == 0;
            if (ci.opcode == OpCodes.Ldc_I4_1) return expected == 1;
            if (ci.opcode == OpCodes.Ldc_I4_2) return expected == 2;
            if (ci.opcode == OpCodes.Ldc_I4_3) return expected == 3;
            if (ci.opcode == OpCodes.Ldc_I4_4) return expected == 4;
            if (ci.opcode == OpCodes.Ldc_I4_5) return expected == 5;
            if (ci.opcode == OpCodes.Ldc_I4_6) return expected == 6;
            if (ci.opcode == OpCodes.Ldc_I4_7) return expected == 7;
            if (ci.opcode == OpCodes.Ldc_I4_8) return expected == 8;
            if (ci.opcode == OpCodes.Ldc_I4_S) return ci.operand is sbyte sb ? sb == expected : (ci.operand is byte b && b == expected);
            if (ci.opcode == OpCodes.Ldc_I4) return ci.operand is int v && v == expected;
            return false;
        }

        private static void SetLdcI4Value(CodeInstruction ci, int newValue)
        {
            ci.operand = null;
            switch (newValue)
            {
                case 0: ci.opcode = OpCodes.Ldc_I4_0; break;
                case 1: ci.opcode = OpCodes.Ldc_I4_1; break;
                case 2: ci.opcode = OpCodes.Ldc_I4_2; break;
                case 3: ci.opcode = OpCodes.Ldc_I4_3; break;
                case 4: ci.opcode = OpCodes.Ldc_I4_4; break;
                case 5: ci.opcode = OpCodes.Ldc_I4_5; break;
                case 6: ci.opcode = OpCodes.Ldc_I4_6; break;
                case 7: ci.opcode = OpCodes.Ldc_I4_7; break;
                case 8: ci.opcode = OpCodes.Ldc_I4_8; break;
                default:
                    ci.opcode = OpCodes.Ldc_I4;
                    ci.operand = newValue;
                    break;
            }
        }

        private static int GetLdLocIndex(CodeInstruction ci)
        {
            if (ci.opcode == OpCodes.Ldloc_0) return 0;
            if (ci.opcode == OpCodes.Ldloc_1) return 1;
            if (ci.opcode == OpCodes.Ldloc_2) return 2;
            if (ci.opcode == OpCodes.Ldloc_3) return 3;
            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc)
            {
                if (ci.operand is LocalBuilder lb) return lb.LocalIndex;
                if (ci.operand is int idx) return idx;
                if (ci.operand is byte b) return b;
            }
            return -1;
        }
    }
}
