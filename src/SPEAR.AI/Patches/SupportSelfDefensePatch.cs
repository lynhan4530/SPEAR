#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Ai.Doctrine;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Enforces Support Aircraft "Self-Defense Only" posture & anticipatory SROE (Hostile Act +
    /// Hostile Intent), dual-hatted standoff EW reactive SEAD separation, buddy-tanker drop-tank &
    /// afterburner protection, retrograde drag + clean auto-disengage, and mission-INI WeaponStatus
    /// preservation for AI units.
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class SupportSelfDefensePatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float UnityToNmi = 1f / UnityPerNmi;
        private const float UnityPerSecToKnots = 1f / 0.0148809375f;
        private const double UpdateIntervalSec = 1.0;
        private const double DragCooldownSec = 12.0;

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, Dictionary<ObjectBase, int>> RefAiPossibleTargets =
            CreateFieldRef<AI, Dictionary<ObjectBase, int>>("_possibleTargetsWithPriorities");
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiObjectToDestroy =
            CreateFieldRef<AI, ObjectBase>("_objectToDestroy");

        private static readonly AccessTools.FieldRef<ActionTask_CheckForTargets, ObjectBase> RefActionBaseObject =
            CreateFieldRef<ActionTask_CheckForTargets, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<ActionTask_CheckForTargets, List<ObjectBase>> RefActionTargets =
            CreateFieldRef<ActionTask_CheckForTargets, List<ObjectBase>>("_possibleTargetsListSorted");

        private static readonly AccessTools.FieldRef<StateTemplate, Aircraft> RefStateAircraft =
            CreateFieldRef<StateTemplate, Aircraft>("_aircraft");

        private static readonly List<ObjectBase> _scratchRemoveTargets = new List<ObjectBase>(32);
        private static readonly Dictionary<int, double> _lastCheckTime = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _lastDragTime = new Dictionary<int, double>(32);
        private static double _lastGlobalTime = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _scratchRemoveTargets.Clear();
            _lastCheckTime.Clear();
            _lastDragTime.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void RemoveUnit(int unitId)
        {
            _lastCheckTime.Remove(unitId);
            _lastDragTime.Remove(unitId);
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. Preserve explicit mission-INI WeaponStatus on AI units
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(SceneCreator), "ReadAndParseSharedUnitData")]
        [HarmonyPostfix]
        private static void PreserveAiIniWeaponStatusPostfix(
            IniHandler ini,
            string pvKey,
            Taskforce taskforce,
            SharedUnitData __result)
        {
            if (!AiPlugin.IsActive || __result == null || ini == null ||
                string.IsNullOrEmpty(pvKey) || taskforce == null)
            {
                return;
            }

            bool isPlayerTf = taskforce == Globals._playerTaskforce ||
                              taskforce.Side == Taskforce.TfType.Player;
            bool hasOverride = ini.doesKeyExist(pvKey, "OverrideWeaponStatus");
            bool hasDebug = taskforce.IsAI && ini.doesKeyExist("Debug", "EnemyWeaponStatus");
            string debugVal = hasDebug ? ini.readValue("Debug", "EnemyWeaponStatus", "Tight", performLogging: false) : null;
            bool hasUnitKey = ini.doesKeyExist(pvKey, "WeaponStatus");
            string unitVal = hasUnitKey ? ini.readValue(pvKey, "WeaponStatus", "Free", performLogging: false) : null;

            IniWeaponStatusKind resolved = AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(
                isPlayerTf,
                hasOverride,
                hasDebug,
                debugVal,
                hasUnitKey,
                unitVal);

            switch (resolved)
            {
                case IniWeaponStatusKind.Hold:
                    __result._weaponStatus = ObjectBase.WeaponStatus.Hold;
                    break;
                case IniWeaponStatusKind.Tight:
                    __result._weaponStatus = ObjectBase.WeaponStatus.Tight;
                    break;
                case IniWeaponStatusKind.Free:
                    __result._weaponStatus = ObjectBase.WeaponStatus.Free;
                    break;
            }
        }

        // -----------------------------------------------------------------
        // 2. Filter offensive targets for Self-Defense Only aircraft
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "GetPossibleTargetsList")]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Low)]
        private static void FilterPossibleTargetsPostfix(AI __instance)
        {
            if (!AiPlugin.IsActive || __instance == null ||
                RefAiBaseObject == null || RefAiPossibleTargets == null)
            {
                return;
            }

            if (!(RefAiBaseObject(__instance) is Aircraft ac) || ac.IsDestroyed)
                return;

            ObjectBase explicitTarget = RefAiObjectToDestroy != null ? RefAiObjectToDestroy(__instance) : null;
            bool hasPlayerManualTarget = ac.IsPlayerObject && ac._playerCommandOverride && explicitTarget != null;
            if (!IsSelfDefenseOnlyActive(ac, hasPlayerManualTarget))
                return;

            Dictionary<ObjectBase, int> targets = RefAiPossibleTargets(__instance);
            if (targets == null || targets.Count == 0)
                return;

            _scratchRemoveTargets.Clear();
            foreach (KeyValuePair<ObjectBase, int> kv in targets)
            {
                ObjectBase candidate = kv.Key;
                if (candidate == null)
                {
                    _scratchRemoveTargets.Add(candidate);
                    continue;
                }

                if (ac.IsPlayerObject && ac._playerCommandOverride && candidate == explicitTarget)
                    continue;

                SupportSelfDefenseDecision decision = EvaluateTargetForSupportAircraft(ac, candidate);
                if (!decision.AllowEngage)
                    _scratchRemoveTargets.Add(candidate);
            }

            for (int i = 0; i < _scratchRemoveTargets.Count; i++)
                targets.Remove(_scratchRemoveTargets[i]);
            _scratchRemoveTargets.Clear();
        }

        [HarmonyPatch(typeof(ActionTask_CheckForTargets), "GetPossibleTargetsList")]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Low)]
        private static void FilterActionTaskTargetsPostfix(ActionTask_CheckForTargets __instance)
        {
            if (!AiPlugin.IsActive || __instance == null ||
                RefActionBaseObject == null || RefActionTargets == null)
            {
                return;
            }

            if (!(RefActionBaseObject(__instance) is Aircraft ac) || ac.IsDestroyed)
                return;

            if (!IsSelfDefenseOnlyActive(ac, hasPlayerManualTarget: ac.IsPlayerObject && ac._playerCommandOverride))
                return;

            List<ObjectBase> targets = RefActionTargets(__instance);
            if (targets == null || targets.Count == 0)
                return;

            for (int i = targets.Count - 1; i >= 0; i--)
            {
                ObjectBase candidate = targets[i];
                if (candidate == null || !EvaluateTargetForSupportAircraft(ac, candidate).AllowEngage)
                    targets.RemoveAt(i);
            }
        }

        // -----------------------------------------------------------------
        // 3. Immediately abandon chase when threat breaks off / turns cold
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "ShouldAbandonAirChase")]
        [HarmonyPostfix]
        private static void ShouldAbandonAirChasePostfix(AI __instance, ObjectBase target, ref bool __result)
        {
            if (__result || !AiPlugin.IsActive || __instance == null || target == null || RefAiBaseObject == null)
                return;

            if (!(RefAiBaseObject(__instance) is Aircraft ac) || ac.IsDestroyed)
                return;

            if (ac.IsPlayerObject && ac._playerCommandOverride)
                return;

            if (!IsSelfDefenseOnlyActive(ac, hasPlayerManualTarget: false))
                return;

            if (!EvaluateTargetForSupportAircraft(ac, target).AllowEngage)
                __result = true;
        }

        // -----------------------------------------------------------------
        // 4. Clamp afterburner in EngageAirContact.Pursuit & protect tanker drop tanks
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(EngageAirContact.Pursuit), nameof(EngageAirContact.Pursuit.onEnter))]
        [HarmonyPostfix]
        private static void PursuitOnEnterPostfix(EngageAirContact.Pursuit __instance)
        {
            ClampPursuitTelegraphIfNeeded(__instance);
        }

        [HarmonyPatch(typeof(EngageAirContact.Pursuit), nameof(EngageAirContact.Pursuit.onFixedUpdate))]
        [HarmonyPostfix]
        private static void PursuitOnFixedUpdatePostfix(EngageAirContact.Pursuit __instance)
        {
            ClampPursuitTelegraphIfNeeded(__instance);
        }

        private static void ClampPursuitTelegraphIfNeeded(EngageAirContact.Pursuit state)
        {
            if (!AiPlugin.IsActive || state == null || RefStateAircraft == null)
                return;

            Aircraft ac = RefStateAircraft(state);
            if (ac == null || ac.IsDestroyed)
                return;

            if (ac.IsPlayerObject && !ac.AllowCombatSpeedControl)
                return;

            bool selfDefense = IsSelfDefenseOnlyActive(ac, hasPlayerManualTarget: ac.IsPlayerObject && ac._playerCommandOverride);
            if (!selfDefense)
                return;

            bool inEvasion = ac.StateMachine?.CurrentState is AdvancedMissileEvasion;
            int curTelegraph = ac.getTelegraph();
            int clamped = AiSupportSelfDefenseMath.ClampSupportPursuitTelegraph(selfDefense, inEvasion, curTelegraph);
            if (clamped != curTelegraph)
                ac.setTelegraph(clamped);
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.DropFueltanks))]
        [HarmonyPrefix]
        private static bool ProtectTankerDropTanksPrefix(ObjectBase __instance, bool combatDrop)
        {
            if (!AiPlugin.IsActive || !combatDrop || !(__instance is Aircraft ac) || ac.IsDestroyed)
                return true;

            if (!IsBuddyTanker(ac, out float transferableKg))
                return true;

            bool inEvasion = ac.StateMachine?.CurrentState is AdvancedMissileEvasion;
            if (AiSupportSelfDefenseMath.ShouldBlockTankerCombatDropTanks(true, transferableKg, inEvasion))
                return false;

            return true;
        }

        // -----------------------------------------------------------------
        // 5. Periodic auto-disengage & retrograde drag after defensive release (1 Hz)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void AircraftOnFixedUpdatePostfix(Aircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance.IsDestroyed || !__instance._isInFlight)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int uid = __instance.UniqueID;
            if (_lastCheckTime.TryGetValue(uid, out double last) && (now - last) < UpdateIntervalSec)
                return;
            _lastCheckTime[uid] = now;

            if (__instance.StateMachine?.CurrentState is AdvancedMissileEvasion)
                return;

            bool hasPlayerManual = __instance.IsPlayerObject && __instance._playerCommandOverride;
            if (!IsSelfDefenseOnlyActive(__instance, hasPlayerManual))
                return;

            // 5a. Cancel any stale or non-threat auto-attack EngageTasks (never cancel SARH guidance or manual orders).
            bool hasIneligibleAutoTask = false;
            ObjectBase activeEligibleDragThreat = null;

            List<EngageTask> tasks = __instance._currentEngageTasks;
            if (tasks != null && tasks.Count > 0)
            {
                bool allIneligible = true;
                for (int i = 0; i < tasks.Count; i++)
                {
                    EngageTask t = tasks[i];
                    if (t == null)
                        continue;

                    if (!t._isAutoAttack && __instance.IsPlayerObject)
                    {
                        allIneligible = false;
                        continue;
                    }

                    if (t._targetObject == null)
                    {
                        allIneligible = false;
                        continue;
                    }

                    SupportSelfDefenseDecision d = EvaluateTargetForSupportAircraft(__instance, t._targetObject);
                    if (d.AllowEngage)
                    {
                        allIneligible = false;
                        if (d.PreferRetrogradeDrag && activeEligibleDragThreat == null)
                            activeEligibleDragThreat = t._targetObject;
                    }
                    else if (t._isAutoAttack)
                    {
                        hasIneligibleAutoTask = true;
                    }
                }

                if (hasIneligibleAutoTask && allIneligible && !__instance.HasGuidingAlignment())
                {
                    if (__instance._ai != null && RefAiObjectToDestroy != null)
                        RefAiObjectToDestroy(__instance._ai) = null;
                    if (!__instance.IsPlayerObject && __instance.CurrentOrder.Value?.OrderType == Order.Type.Attack)
                        __instance.CurrentOrder.Value = null;
                    __instance.CeaseFire(report: false, clearOrder: false, formationCheck: false);
                }
            }

            // Also clear AI _objectToDestroy if it points at a target that is no longer eligible.
            if (__instance._ai != null && RefAiObjectToDestroy != null)
            {
                ObjectBase objToDestroy = RefAiObjectToDestroy(__instance._ai);
                if (objToDestroy != null && !__instance.HasGuidingAlignment() &&
                    !(__instance.IsPlayerObject && __instance._playerCommandOverride))
                {
                    SupportSelfDefenseDecision d = EvaluateTargetForSupportAircraft(__instance, objToDestroy);
                    if (!d.AllowEngage)
                    {
                        RefAiObjectToDestroy(__instance._ai) = null;
                        if (!__instance.IsPlayerObject && __instance.CurrentOrder.Value?.OrderType == Order.Type.Attack)
                            __instance.CurrentOrder.Value = null;
                        if (__instance._currentEngageTasks != null && __instance._currentEngageTasks.Count > 0)
                            __instance.CeaseFire(report: false, clearOrder: false, formationCheck: false);
                    }
                    else if (d.PreferRetrogradeDrag && activeEligibleDragThreat == null)
                    {
                        activeEligibleDragThreat = objToDestroy;
                    }
                }
            }

            // 5b. For AI support aircraft under immediate threat (not actively aligning for a defensive shot,
            //     not guiding SARH, and not actively plugging receivers), issue a bounded retrograde drag
            //     waypoint away from the threat toward friendly home base / CAP.
            if (!__instance.IsPlayerObject && activeEligibleDragThreat != null &&
                !__instance.Aligning && !__instance.HasGuidingAlignment() && !__instance.IsTankerRefueling)
            {
                if (!_lastDragTime.TryGetValue(uid, out double lastDrag) || (now - lastDrag) >= DragCooldownSec)
                {
                    if (TryIssueRetrogradeDragWaypoint(__instance, activeEligibleDragThreat))
                        _lastDragTime[uid] = now;
                }
            }
        }

        // -----------------------------------------------------------------
        // Helpers (zero-GC)
        // -----------------------------------------------------------------
        internal static bool IsSelfDefenseOnlyActive(Aircraft ac, bool hasPlayerManualTarget)
        {
            if (ac == null || ac.IsDestroyed || ac._obp == null)
                return false;

            SupportSelfDefenseMode mode = SpearAwsDoctrineManager.Resolve(ac).SupportSelfDefense;
            bool isDefault = IsDefaultSupportAircraft(ac);
            return AiSupportSelfDefenseMath.ResolveSelfDefenseActive(mode, isDefault, hasPlayerManualTarget);
        }

        internal static bool IsDefaultSupportAircraft(Aircraft ac)
        {
            if (ac?._obp == null)
                return false;

            bool canTanker = ac._obp._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanTanker;
            bool hasEw = false;
            bool hasAew = false;
            bool hasMpa = false;
            bool hasRecon = false;
            bool hasTransportOrSar = false;
            bool hasOffensive = false;

            var roles = ac._obp._unitRoles;
            if (roles != null)
            {
                for (int i = 0; i < roles.Count; i++)
                {
                    switch (roles[i])
                    {
                        case ObjectBaseParameters.UnitRoles.Tanker:
                            canTanker = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.EW:
                            hasEw = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.AEW:
                            hasAew = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.MPA:
                            hasMpa = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.Recon:
                            hasRecon = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.Transport:
                        case ObjectBaseParameters.UnitRoles.SAR:
                        case ObjectBaseParameters.UnitRoles.Airliner:
                            hasTransportOrSar = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.Fighter:
                        case ObjectBaseParameters.UnitRoles.Attack:
                        case ObjectBaseParameters.UnitRoles.Bomber:
                        case ObjectBaseParameters.UnitRoles.HeavyBomber:
                        case ObjectBaseParameters.UnitRoles.SEAD:
                            hasOffensive = true;
                            break;
                    }
                }
            }

            bool isOnExplicitStrike = ac._ai != null &&
                (ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiSurface ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiShip ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiCarrier ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiGround ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiStructures ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiAirfield ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiVehicles ||
                 ac._ai.CurrentMissionType.Value == MissionEditorViewModel.MissionType.AntiSub);

            return AiSupportSelfDefenseMath.IsDefaultSupportAircraft(
                canTanker,
                hasEw,
                hasAew,
                hasMpa,
                hasRecon,
                hasTransportOrSar,
                hasOffensive,
                isOnExplicitStrike);
        }

        private static bool IsBuddyTanker(Aircraft ac, out float transferableFuelKg)
        {
            transferableFuelKg = 0f;
            if (ac?._obp == null)
                return false;

            if (ac._obp._aerialRefuelingEquipment == null || !ac._obp._aerialRefuelingEquipment.CanTanker)
                return false;

            SupplySystem supply = SupplySystem.FindAerialRefuelSystem(ac);
            if (supply == null)
                return false;

            if (supply.Budget != null)
                transferableFuelKg = supply.Budget.UnclaimedKg;
            else
                transferableFuelKg = supply.AerialRefuelCargoSpace;

            return true;
        }

        private static SupportSelfDefenseDecision EvaluateTargetForSupportAircraft(Aircraft ac, ObjectBase target)
        {
            if (ac == null || target == null || target.IsDestroyed)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            // Surface / land targets: only eligible for dual-hatted EW aircraft carrying ARMs (reactive SEAD).
            if (target is Vessel || target is LandUnit)
                return EvaluateReactiveSeadForEw(ac, target);

            // Strict Fog-of-War position read: prefer PlottingTable known position when available.
            Vector3 myPos = ac.transform.position;
            Vector3 tgtPos = target.transform.position;
            Vehicle plot = ac._taskforce != null ? target.GetMapVehicle(ac._taskforce) : null;
            if (plot != null && plot.KnownUnityPosition.HasValue)
                tgtPos = plot.KnownUnityPosition.Value;

            Vector3 delta = tgtPos - myPos;
            float rangeNm = delta.magnitude * UnityToNmi;

            bool targetIsWeapon = target.isWeapon();
            bool isObservedInbound = targetIsWeapon &&
                ac.HasObservedIdentifiedInboundWeapon() &&
                ac._threats != null && ac._threats.Contains(target);

            bool hasRwrLaunch = false;
            bool targetHasRwrAirLock = CheckRwrAirLockForTarget(ac, target, myPos, tgtPos, out hasRwrLaunch);

            bool targetIsAirUnit = target.IsAirUnit;
            ClassifyAirTarget(target, plot, out bool isArmedFighterOrAttack, out bool isNonThreatSupport);

            // Relative closing speed (positive = closing) and target nose-off angle toward us (0 = hot, 180 = cold).
            float closingKt = 0f;
            float noseOffDeg = 180f;
            if (targetIsAirUnit && rangeNm > 0.01f)
            {
                Vector3 toTargetDir = delta / delta.magnitude;
                Vector3 relVel = ac.UnityVelocityVector - target.UnityVelocityVector;
                closingKt = Vector3.Dot(relVel, toTargetDir) * UnityPerSecToKnots;

                Vector3 tgtVel = target.UnityVelocityVector;
                Vector3 tgtHeadingDir = tgtVel.sqrMagnitude > 1e-6f ? tgtVel.normalized : target.transform.forward;
                Vector3 tgtToMeDir = -toTargetDir;
                float cosAngle = Mathf.Clamp(Vector3.Dot(tgtHeadingDir, tgtToMeDir), -1f, 1f);
                noseOffDeg = Mathf.Acos(cosAngle) * Mathf.Rad2Deg;
            }

            float ownMaxAamNm = GetMaxAamRangeNm(ac);

            return AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
                targetIsWeapon,
                isObservedInbound,
                hasRwrLaunch,
                targetIsAirUnit,
                isArmedFighterOrAttack,
                isNonThreatSupport,
                targetHasRwrAirLock,
                rangeNm,
                closingKt,
                noseOffDeg,
                ownMaxAamNm);
        }

        private static SupportSelfDefenseDecision EvaluateReactiveSeadForEw(Aircraft ac, ObjectBase target)
        {
            bool isEw = ac._obp?._unitRoles != null && ac._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.EW);
            bool hasArm = ac._currentLoadoutCapabilities._hasARM;
            if (!isEw || !hasArm)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            Vehicle plot = ac._taskforce != null ? target.GetMapVehicle(ac._taskforce) : null;
            if (plot == null || !plot.HasLiveTrack || !plot.KnownUnityPosition.HasValue)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            bool targetLockingSelf = CheckRwrEmitterLockForTarget(ac, target);
            bool targetEmittingSam = targetLockingSelf || SeadAndEscortPatch.IsUnitActivelyEmittingSamOrFcr(target);
            if (!targetEmittingSam)
                return new SupportSelfDefenseDecision(false, false, SupportSelfDefenseReason.BlockedNonThreatTarget);

            Vector3 tgtPos = plot.KnownUnityPosition.Value;
            float rangeNm = Vector3.Distance(ac.transform.position, tgtPos) * UnityToNmi;
            float maxArmNm = GetMaxArmRangeNm(ac);
            float estSamWezNm = plot.Identified.Value ? SeadAndEscortPatch.ReadStaticSamMaxRangeNm(target) : 0f;

            // Threatening supported package: EW aircraft is actively running offensive jamming or supporting a strike.
            bool threateningPackage = EwRacetrackManager.IsInAirStrikeJammerAttack(ac) ||
                                      HasActiveOffensiveJammer(ac);

            return AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
                isEw,
                hasArm,
                targetEmittingSam,
                targetLockingSelf,
                threateningPackage,
                rangeNm,
                maxArmNm,
                estSamWezNm);
        }

        private static bool CheckRwrAirLockForTarget(
            Aircraft ac,
            ObjectBase target,
            Vector3 myPos,
            Vector3 tgtPos,
            out bool hasLaunchWarning)
        {
            hasLaunchWarning = false;
            if (!AiObservationHelper.IsEwWarningActive || target == null)
                return false;

            List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
            warnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(ac, warnings);

            float dx = tgtPos.x - myPos.x;
            float dz = tgtPos.z - myPos.z;
            float tgtBearingDeg = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            if (tgtBearingDeg < 0f) tgtBearingDeg += 360f;

            bool matched = false;
            for (int i = 0; i < warnings.Count; i++)
            {
                RadarWarningSnapshot w = warnings[i];
                if (w.State != WarningThreatState.Lock &&
                    w.State != WarningThreatState.Launch &&
                    w.State != WarningThreatState.Pitbull)
                {
                    continue;
                }

                ObjectBase srcUnit = w.SourceRadar?._baseObject;
                if (srcUnit != null)
                {
                    if (srcUnit == target)
                    {
                        matched = true;
                        if (w.State == WarningThreatState.Launch || w.State == WarningThreatState.Pitbull)
                            hasLaunchWarning = true;
                        break;
                    }
                    // Known emitter belongs to a different unit — never fall back to bearing match
                    // (prevents false-positive matching a non-threat AEW behind a locking fighter).
                    continue;
                }

                // Bearing-only RWR warning with unknown emitter object: match within RWR angular resolution.
                if (float.IsFinite(w.TrueDisplayBearingDeg))
                {
                    float res = Mathf.Clamp(w.AngularResolutionDeg, 5f, 25f);
                    float diff = Mathf.Abs(Mathf.DeltaAngle(tgtBearingDeg, w.TrueDisplayBearingDeg));
                    if (diff <= res)
                    {
                        matched = true;
                        if (w.State == WarningThreatState.Launch || w.State == WarningThreatState.Pitbull)
                            hasLaunchWarning = true;
                        break;
                    }
                }
            }

            warnings.Clear();
            return matched;
        }

        private static bool CheckRwrEmitterLockForTarget(Aircraft ac, ObjectBase target)
        {
            if (!AiObservationHelper.IsEwWarningActive || target == null)
                return false;

            List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
            warnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(ac, warnings);

            bool matched = false;
            for (int i = 0; i < warnings.Count; i++)
            {
                RadarWarningSnapshot w = warnings[i];
                if (w.State != WarningThreatState.Lock &&
                    w.State != WarningThreatState.Launch)
                {
                    continue;
                }

                if (w.SourceRadar?._baseObject == target)
                {
                    matched = true;
                    break;
                }
            }

            warnings.Clear();
            return matched;
        }

        private static bool HasActiveOffensiveJammer(Aircraft ac)
        {
            var ecms = ac?._obp?._ecmSystems;
            if (ecms == null)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && !e.IsDestroyed && !e.Inoperable.Value && e.IsOn.Value && e._ecm?._ep != null)
                {
                    var t = e._ecm._ep._type;
                    if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                        return true;
                }
            }
            return false;
        }

        private static void ClassifyAirTarget(
            ObjectBase target,
            Vehicle plot,
            out bool isArmedFighterOrAttack,
            out bool isNonThreatSupport)
        {
            isArmedFighterOrAttack = false;
            isNonThreatSupport = false;

            if (target == null || !target.IsAirUnit)
                return;

            // Fog-of-War: if unidentified air contact, treat conservatively as potential fighter only if fast (>= 380 kt)
            // rather than peaking hidden roles.
            if (plot == null || !plot.Identified.Value)
            {
                float spdKt = target._velocityInKnots;
                isArmedFighterOrAttack = spdKt >= 380f;
                return;
            }

            var roles = target._obp?._unitRoles;
            if (roles != null && roles.Count > 0)
            {
                bool hasSupport = false;
                for (int i = 0; i < roles.Count; i++)
                {
                    switch (roles[i])
                    {
                        case ObjectBaseParameters.UnitRoles.Fighter:
                        case ObjectBaseParameters.UnitRoles.Attack:
                        case ObjectBaseParameters.UnitRoles.SEAD:
                            isArmedFighterOrAttack = true;
                            break;
                        case ObjectBaseParameters.UnitRoles.AEW:
                        case ObjectBaseParameters.UnitRoles.Tanker:
                        case ObjectBaseParameters.UnitRoles.Transport:
                        case ObjectBaseParameters.UnitRoles.Airliner:
                        case ObjectBaseParameters.UnitRoles.Recon:
                        case ObjectBaseParameters.UnitRoles.SAR:
                            hasSupport = true;
                            break;
                    }
                }

                if (hasSupport && !isArmedFighterOrAttack)
                    isNonThreatSupport = true;
            }
        }

        private static float GetMaxAamRangeNm(Aircraft ac)
        {
            var dict = ac?.AmmunitionNameToAmmunitionDictionary;
            var counts = ac?.AmmunitionAmountDictionary;
            if (dict == null || counts == null)
                return 0f;

            float maxNm = 0f;
            foreach (KeyValuePair<string, int> kv in counts)
            {
                if (kv.Value <= 0)
                    continue;
                if (!dict.TryGetValue(kv.Key, out Ammunition ammo) || ammo?._ap == null)
                    continue;

                AmmunitionParameters ap = ammo._ap;
                if (ap._type == Ammunition.Type.Missile &&
                    (ap._targetType == Ammunition.Target.AAW || ap._secondaryTargetType == Ammunition.Target.AAW))
                {
                    float rNm = ap._launchRangesInUnity.y * UnityToNmi;
                    if (rNm > maxNm)
                        maxNm = rNm;
                }
            }
            return maxNm;
        }

        private static float GetMaxArmRangeNm(Aircraft ac)
        {
            var dict = ac?.AmmunitionNameToAmmunitionDictionary;
            var counts = ac?.AmmunitionAmountDictionary;
            if (dict == null || counts == null)
                return 0f;

            float maxNm = 0f;
            foreach (KeyValuePair<string, int> kv in counts)
            {
                if (kv.Value <= 0)
                    continue;
                if (!dict.TryGetValue(kv.Key, out Ammunition ammo) || ammo?._ap == null)
                    continue;

                AmmunitionParameters ap = ammo._ap;
                if (ap._type == Ammunition.Type.Missile &&
                    ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming)
                {
                    float rNm = ap._launchRangesInUnity.y * UnityToNmi;
                    if (rNm > maxNm)
                        maxNm = rNm;
                }
            }
            return maxNm;
        }

        private static bool TryIssueRetrogradeDragWaypoint(Aircraft ac, ObjectBase threat)
        {
            if (ac == null || threat == null)
                return false;

            Vector3 myPos = ac.transform.position;
            Vector3 tgtPos = threat.transform.position;
            Vehicle plot = ac._taskforce != null ? threat.GetMapVehicle(ac._taskforce) : null;
            if (plot != null && plot.KnownUnityPosition.HasValue)
                tgtPos = plot.KnownUnityPosition.Value;

            float dx = tgtPos.x - myPos.x;
            float dz = tgtPos.z - myPos.z;
            if (dx * dx + dz * dz < 1e-4f)
                return false;

            float threatBrgDeg = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            if (threatBrgDeg < 0f) threatBrgDeg += 360f;

            bool hasAnchor = false;
            float anchorBrgDeg = 0f;
            ObjectBase home = ac.getHomeBase();
            if (home != null && !home.IsDestroyed)
            {
                Vector3 hPos = home.transform.position;
                float hx = hPos.x - myPos.x;
                float hz = hPos.z - myPos.z;
                if (hx * hx + hz * hz > 1e-2f)
                {
                    anchorBrgDeg = Mathf.Atan2(hx, hz) * Mathf.Rad2Deg;
                    if (anchorBrgDeg < 0f) anchorBrgDeg += 360f;
                    hasAnchor = true;
                }
            }

            float dragHeadingDeg = AiSupportSelfDefenseMath.ComputeRetrogradeDragHeadingDeg(
                threatBrgDeg,
                anchorBrgDeg,
                hasAnchor);

            GeoPosition dragGeo = ac._geoPosition.GeoOffsetByDistanceOnHeading(
                AiSupportSelfDefenseMath.DefaultDragLegNm,
                dragHeadingDeg);
            dragGeo._height = ac._geoPosition._height;
            ac.RemoveWaypoints();
            ac.setWaypointTask(dragGeo, "WP_Support_Retrograde", WaypointData.WaypointHeightState.Number);
            return true;
        }
    }
}
