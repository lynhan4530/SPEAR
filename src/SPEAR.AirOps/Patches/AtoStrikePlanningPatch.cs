#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Ai;
using SPEAR.Ai.Patches;
using SPEAR.Core;
using SPEAR.Game;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// AI-only ATO strike planning hooks:
    /// - Replaces AI.CheckAirstrikeLaunch() hardcoded 300 nmi cap, line 1851 break bug, and flat Bomb/2400s logic.
    /// - Tags mission-scripted Trigger.CreateAirStrike raids and persists IsScripted/IsAtoPlanned across save/load.
    /// - Fixes AirStrike.GetMaxAirDefenseRangeCoveringTargetNM() FoW leak (_listOfAllObjects -> PlottingTable.LocalVehicles).
    /// </summary>
    [HarmonyPatch]
    internal static class AtoStrikePlanningPatch
    {
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, double> RefAirstrikeAllowedTime =
            CreateFieldRef<AI, double>("_airstrikeAllowedTime");
        private static readonly AccessTools.FieldRef<AssembleAndDepart, AirStrike> RefAssembleAirStrike =
            CreateFieldRef<AssembleAndDepart, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AssigningAircraft, AirStrike> RefAssigningAirStrike =
            CreateFieldRef<AssigningAircraft, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<WaitForSupportStrike, AirStrike> RefWaitSupportAirStrike =
            CreateFieldRef<WaitForSupportStrike, AirStrike>("_airStrike");

        private const double MaxPlausibleReloadHoldAheadSec = 3600.0;

        private static bool _inScriptedTriggerCreate;
        private static readonly List<ObjectBase> _scratchPreservedTargets = new List<ObjectBase>(8);

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        [HarmonyPatch(typeof(PlottingTable), nameof(PlottingTable.Update))]
        [HarmonyPrefix]
        private static void PlottingTableUpdateBdaPrefix(PlottingTable __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance?.ReportingSide == null ||
                __instance.ReportingSide == Globals._playerTaskforce ||
                __instance.LocalVehicles == null || __instance.LocalVehicles.Count == 0)
            {
                return;
            }

            Taskforce tf = __instance.ReportingSide;
            int tfId = AirOpsRuntimeState.GetTaskforceId(tf);
            double now = GameTime.missionElapsedTime;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in __instance.LocalVehicles)
            {
                ObjectBase key = kv.Key;
                Vehicle track = kv.Value;
                if (key == null || track == null)
                    continue;
                if (!(key is Vessel) && !(key is LandUnit))
                    continue;
                if (key._taskforce == null || key._taskforce == tf ||
                    tf.RelationshipTo(key._taskforce) != RelationsState.Hostile)
                {
                    continue;
                }

                // Strict FoW confirmed-kill predicate: NEVER peek key.IsDestroyed on lost/dormant tracks.
                if (!track.HasLiveTrack || track.IsDormant.Value)
                    continue;

                if (key.IsDestroyed)
                {
                    if (AirOpsRuntimeState.RecordBdaConfirmedKill(tfId, key.UniqueID, out AirOpsSamThreatTier oldTier) &&
                        oldTier > AirOpsSamThreatTier.None)
                    {
                        AiEfficiencyTelemetry.RecordOperationalDecision(
                            tf,
                            key.DisplayNameShort ?? key.name,
                            AiDecisionDomain.OperationalAto,
                            "BDA_ESCORT_SUNK_DOWNGRADE",
                            -1.0,
                            AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty),
                            Globals._currentDificulty,
                            $"Confirmed sunk UID={key.UniqueID}: SAM tier {oldTier} -> None");
                    }
                    continue;
                }

                if (!track.IsClassified)
                    continue;

                float samNm = 0f;
                bool isCivilian = key is Vessel v && v.VP != null && v.VP._isCivilian;
                if (track.Identified.Value)
                    samNm = SeadAndEscortPatch.ReadStaticSamMaxRangeNm(key);

                AirOpsSamThreatTier tier = AirOpsStrikePlanMath.ClassifyContactSamTier(
                    track.Identified.Value,
                    isClassified: true,
                    isCivilianOrAuxiliary: isCivilian,
                    identifiedMaxSamRangeNm: samNm);
                AirOpsRuntimeState.RecordBdaLiveTrack(
                    tfId, key.UniqueID, tier, samNm, now, track.KnownUnityPosition, isIdentified: track.Identified.Value);
            }
        }

        [HarmonyPatch(typeof(AI), "CheckAirstrikeLaunch")]
        [HarmonyPrefix]
        private static bool CheckAirstrikeLaunchPrefix(AI __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAiBaseObject == null || RefAirstrikeAllowedTime == null)
                return true;

            ObjectBase airbase = RefAiBaseObject(__instance);
            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null || airbase._obp?._flightDeck == null)
                return true;

            // Never override player-controlled carriers/airbases.
            if (airbase._taskforce == Globals._playerTaskforce)
                return true;

            double now = GameTime.missionElapsedTime;
            if (now < RefAirstrikeAllowedTime(__instance))
                return false;

            if (AirOpsAtoCoordinator.EvaluateAndPlanStrike(airbase, out double nextAllowedTime))
            {
                RefAirstrikeAllowedTime(__instance) = nextAllowedTime;
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Trigger), "CreateAirStrike", new[] { typeof(List<ObjectBase>) })]
        [HarmonyPrefix]
        private static void TriggerCreateAirStrikePrefix()
        {
            if (AirOpsPlugin.IsActive)
                _inScriptedTriggerCreate = true;
        }

        [HarmonyPatch(typeof(Trigger), "CreateAirStrike", new[] { typeof(List<ObjectBase>) })]
        [HarmonyFinalizer]
        private static Exception TriggerCreateAirStrikeFinalizer(Exception __exception)
        {
            _inScriptedTriggerCreate = false;
            return __exception;
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.init))]
        [HarmonyPrefix]
        private static void AirStrikeInitPrefix(AirStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            if (_inScriptedTriggerCreate || AirOpsRuntimeState.IsScriptedStrike(__instance))
                AirOpsRuntimeState.MarkScripted(__instance);
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.init))]
        [HarmonyPostfix]
        private static void AirStrikeInitPostfix(AirStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            AirOpsRuntimeState.RegisterInitializedStrike(__instance);
        }

        [HarmonyPatch(typeof(AirStrike), "GetMaxAirDefenseRangeCoveringTargetNM")]
        [HarmonyPrefix]
        private static bool GetMaxAirDefenseRangeCoveringTargetNMPrefix(AirStrike __instance, ref float __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return true;

            // Apply FoW plotting-table scan to dynamic non-scripted AI strikes only.
            if (__instance._ownTaskforce == null || __instance._ownTaskforce == Globals._playerTaskforce ||
                AirOpsRuntimeState.IsScriptedStrike(__instance))
            {
                return true;
            }

            PlottingTable table = __instance._ownTaskforce.PlottingTable;
            if (table?.LocalVehicles == null)
            {
                __result = 0f;
                return false;
            }

            float maxSamNm = 0f;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || track == null)
                    continue;
                bool isHostile = candidate._taskforce != null && candidate._taskforce != __instance._ownTaskforce &&
                                 __instance._ownTaskforce.RelationshipTo(candidate._taskforce) == RelationsState.Hostile;
                if (!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
                    candidate is Vessel, candidate is LandUnit, candidate.IsDestroyed, track.IsDormant.Value, track.IsClassified, isHostile))
                {
                    continue;
                }

                float rangeNm = 0f;
                if (track.Identified.Value)
                {
                    rangeNm = ReadMaxAirDefenseRangeNM(candidate);
                }
                else if (candidate is LandUnit || (candidate is Vessel v && !(v.VP != null && v.VP._isCivilian)))
                {
                    // Conservative FoW estimate for unidentified hostile warships/land installations.
                    rangeNm = AirOpsStrikePlanMath.MediumSamFallbackRangeNm;
                }

                if (rangeNm <= 0f)
                    continue;

                // Strict FoW: use plotted track position only, never live hidden candidate._geoPosition.
                GeoPosition knownPos;
                if (track.Position.HasValue)
                    knownPos = track.Position.Value;
                else if (track.KnownUnityPosition.HasValue)
                    knownPos = Utils.worldPositionFromUnityToLongLat(track.KnownUnityPosition.Value, Globals._currentCenterTile);
                else
                    continue;

                float distNm = (float)knownPos.GetDistance(__instance._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= rangeNm && rangeNm > maxSamNm)
                    maxSamNm = rangeNm;
            }

            __result = maxSamNm;
            return false;
        }

        [HarmonyPatch(typeof(WaitForSupportStrike), nameof(WaitForSupportStrike.onEnter))]
        [HarmonyPostfix]
        private static void WaitForSupportStrikeOnEnterPostfix(WaitForSupportStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefWaitSupportAirStrike == null)
                return;

            AirStrike strike = RefWaitSupportAirStrike(__instance);
            if (strike == null || strike._loadedFromSave || strike._isSupportingAirstrike)
                return;
            if (AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return;
            if (strike._type != AirStrike.Type.SEAD)
                return;
            if (strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce ||
                AirOpsRuntimeState.IsScriptedStrike(strike))
            {
                return;
            }

            if (strike._supportingAirstrikes != null)
            {
                for (int i = 0; i < strike._supportingAirstrikes.Count; i++)
                {
                    if (strike._supportingAirstrikes[i]?._type == AirStrike.Type.Jam)
                        return;
                }
            }

            if (!HasPlausibleAreaSamThreat(strike))
                return;

            int availableEw = CountAvailableEwAircraftOnBases(strike);
            if (availableEw < 1)
                return;

            int additional = availableEw >= 2 ? 1 : 0;
            __instance.CreateSupportAirStrike(AirStrike.Type.Jam, additional);
            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] AirStrike {strike._id} (SEAD): attaching Type.Jam support ({additional + 1} EW aircraft requested, {availableEw} available).");
        }

        [HarmonyPatch(typeof(AssigningAircraft), nameof(AssigningAircraft.onEnter))]
        [HarmonyPostfix]
        private static void AssigningAircraftOnEnterPostfix(AssigningAircraft __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssigningAirStrike == null)
                return;

            AirStrike strike = RefAssigningAirStrike(__instance);
            if (strike == null || strike._loadedFromSave)
                return;

            // Option A pre-assigned ATO strikes already have exact counts/loadouts/timeouts set.
            if (AirOpsRuntimeState.IsAtoPlannedStrike(strike))
            {
                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                if (tag?.PreAssignedLaunches != null && tag.PreAssignedLaunches.Count > 0)
                    return;
            }

            if (strike._type == AirStrike.Type.SEAD)
            {
                if (AirOpsRuntimeState.TryGetRequestedSeadAircraft(strike, out int requested) &&
                    requested > strike._airstrikeVehiclesToLaunch)
                {
                    int capped = requested <= strike._maxVehicles ? requested : strike._maxVehicles;
                    if (capped > strike._airstrikeVehiclesToLaunch)
                        strike._airstrikeVehiclesToLaunch = capped;
                }
            }
            else if (strike._type == AirStrike.Type.Jam && strike._parentAirStrike?._type == AirStrike.Type.SEAD)
            {
                int availableEw = CountAvailableEwAircraftOnBases(strike);
                if (availableEw >= 1 && strike._airstrikeVehiclesToLaunch > availableEw)
                    strike._airstrikeVehiclesToLaunch = availableEw;
            }
        }

        [HarmonyPatch(typeof(AssembleAndDepart), nameof(AssembleAndDepart.onExit))]
        [HarmonyPostfix]
        private static void AssembleAndDepartOnExitPostfix(AssembleAndDepart __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssembleAirStrike == null)
                return;

            AirStrike strike = RefAssembleAirStrike(__instance);
            if (strike != null && AirOpsRuntimeState.StrikeRequiresTanker(strike))
                AirOpsAtoCoordinator.EnableTankerRelianceOnStrike(strike);
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.Finish))]
        [HarmonyPrefix]
        private static bool AirStrikeFinishPrefix(AirStrike __instance, out bool __state)
        {
            __state = false;
            _scratchPreservedTargets.Clear();
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._ownTaskforce == null ||
                __instance._ownTaskforce == Globals._playerTaskforce)
            {
                return true;
            }

            if (AirOpsRuntimeState.IsScriptedStrike(__instance))
                return true;

            if (AirOpsRuntimeState.HasOtherActiveSiblingWing(__instance))
            {
                // Keep shared _taskforceAirstrikeTargets and package SEAD/Jam support alive while a sibling wing remains active.
                __state = true;
                __instance._retreating = true;
                __instance._isFinished = true;
                __instance.CancelUnlimitedFuel();
                AirOpsRuntimeState.NotifyWingFinished(__instance);
                return false;
            }

            // Snapshot targets still claimed by other active strikes/packages so vanilla Finish() cannot strip them.
            CollectPreservedTargets(__instance._ownTaskforce._taskforceAirstrikeTargets, __instance._ownTaskforce._airStrikes, __instance, __instance._initialTargets);
            CollectPreservedTargets(__instance._ownTaskforce._taskforceAirstrikeTargets, __instance._ownTaskforce._airStrikes, __instance, __instance._currentTargets);
            return true;
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.Finish))]
        [HarmonyPostfix]
        private static void AirStrikeFinishPostfix(AirStrike __instance, bool __state)
        {
            if (__state || !AirOpsPlugin.IsActive || __instance == null)
            {
                _scratchPreservedTargets.Clear();
                return;
            }

            // Restore any cross-package target vanilla Finish() removed while another active strike still claims it.
            List<ObjectBase> tfTargets = __instance._ownTaskforce?._taskforceAirstrikeTargets;
            if (tfTargets != null && _scratchPreservedTargets.Count > 0)
            {
                for (int i = 0; i < _scratchPreservedTargets.Count; i++)
                {
                    ObjectBase target = _scratchPreservedTargets[i];
                    if (target != null && !target.IsDestroyed && !tfTargets.Contains(target))
                        tfTargets.Add(target);
                }
            }
            _scratchPreservedTargets.Clear();

            AirOpsRuntimeState.NotifyWingFinished(__instance);

            if (__instance._ownTaskforce == null || __instance._ownTaskforce == Globals._playerTaskforce ||
                __instance._isSupportingAirstrike || AirOpsRuntimeState.IsScriptedStrike(__instance))
            {
                return;
            }

            if (!AirOpsRuntimeState.TryGetPackageForStrike(__instance, out AtoPackageState pkg) || pkg == null)
                return;

            if (AirOpsRuntimeState.HasOtherActiveSiblingWing(__instance))
                return;

            // Last active main wing finished: retreat shared package support strikes, abort any unlaunched
            // support deck holds, and release unreferenced cluster targets.
            for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
            {
                int supportId = pkg.SupportStrikeIds[i];
                if (AirOpsRuntimeState.TryGetStrikeById(supportId, out AirStrike support) && !support._isFinished)
                {
                    support._retreating = true;
                    AirOpsRuntimeState.AbortDeckHeldTasks(supportId, null);
                }
            }

            List<AirStrike> allStrikes = __instance._ownTaskforce._airStrikes;
            if (tfTargets != null && tfTargets.Count > 0 && pkg.TargetClusterUids.Count > 0)
            {
                for (int i = tfTargets.Count - 1; i >= 0; i--)
                {
                    ObjectBase target = tfTargets[i];
                    if (target == null)
                        continue;

                    if (!ListContainsInt(pkg.TargetClusterUids, target.UniqueID))
                        continue;

                    if (!IsTargetClaimedByAnotherActiveStrike(allStrikes, __instance, target))
                        tfTargets.RemoveAt(i);
                }
            }
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.SaveStateToFile))]
        [HarmonyPostfix]
        private static void SaveStateToFilePostfix(AirStrike __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null)
                return;

            bool isScripted = AirOpsRuntimeState.IsScriptedStrike(__instance);
            bool isAtoPlanned = !isScripted && AirOpsRuntimeState.IsAtoPlannedStrike(__instance);
            bool requiresTanker = isAtoPlanned && AirOpsRuntimeState.StrikeRequiresTanker(__instance);
            if (isScripted)
                ini.writeValue(sectionName, "AirOpsIsScripted", true);
            if (isAtoPlanned)
            {
                ini.writeValue(sectionName, "AirOpsIsAtoPlanned", true);
                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(__instance);
                if (tag != null)
                {
                    if (tag.PackageId > 0)
                        ini.writeValue(sectionName, "AirOpsPackageId", tag.PackageId);
                    ini.writeValue(sectionName, "AirOpsIsPackageLead", tag.IsPackageLead);
                    ini.writeValue(sectionName, "AirOpsElementKind", tag.ElementKind.ToString());
                    if (tag.HasAssignedBearingOffset)
                        ini.writeValue(sectionName, "AirOpsBearingOffset", tag.AssignedBearingOffsetDeg);

                    double lockedTot = tag.LockedTotSec;
                    AtoPackageState pkg = null;
                    if (tag.PackageId > 0 && AirOpsRuntimeState.TryGetPackage(tag.PackageId, out pkg) && pkg.LockedTotSec > 0.0)
                        lockedTot = pkg.LockedTotSec;
                    if (lockedTot > 0.0 && !double.IsNaN(lockedTot) && !double.IsInfinity(lockedTot))
                        ini.writeValue(sectionName, "AirOpsLockedTot", lockedTot);

                    if (__instance._airstrikeWaitForSupportTimeLimit > 0.0 &&
                        !double.IsNaN(__instance._airstrikeWaitForSupportTimeLimit) &&
                        !double.IsInfinity(__instance._airstrikeWaitForSupportTimeLimit))
                    {
                        ini.writeValue(sectionName, "AirOpsWaitForSupportTimeLimit", __instance._airstrikeWaitForSupportTimeLimit);
                    }
                    if (tag.ScheduledDeckReleaseSec > 0.0 && !double.IsNaN(tag.ScheduledDeckReleaseSec) && !double.IsInfinity(tag.ScheduledDeckReleaseSec))
                        ini.writeValue(sectionName, "AirOpsDeckRelease", tag.ScheduledDeckReleaseSec);
                    if (tag.ScheduledPushTimeSec > 0.0 && !double.IsNaN(tag.ScheduledPushTimeSec) && !double.IsInfinity(tag.ScheduledPushTimeSec))
                        ini.writeValue(sectionName, "AirOpsPushTime", tag.ScheduledPushTimeSec);
                    if (tag.MaxHoldDeadlineSec > 0.0 && !double.IsNaN(tag.MaxHoldDeadlineSec) && !double.IsInfinity(tag.MaxHoldDeadlineSec))
                        ini.writeValue(sectionName, "AirOpsMaxHoldDeadline", tag.MaxHoldDeadlineSec);
                    if (tag.DeckReleased)
                        ini.writeValue(sectionName, "AirOpsDeckReleased", true);
                    ini.writeValue(sectionName, "AirOpsNeedsOutboundRefuel", tag.NeedsOutboundRefuelLeg);
                    ini.writeValue(sectionName, "AirOpsSamTier", tag.PlannedSamTier.ToString());
                    if (tag.PlannedWeaponFlightSec > 0f && !float.IsNaN(tag.PlannedWeaponFlightSec) && !float.IsInfinity(tag.PlannedWeaponFlightSec))
                        ini.writeValue(sectionName, "AirOpsWeaponFlightSec", tag.PlannedWeaponFlightSec);
                    if (tag.PlannedStandoffNm > 0f && !float.IsNaN(tag.PlannedStandoffNm) && !float.IsInfinity(tag.PlannedStandoffNm))
                        ini.writeValue(sectionName, "AirOpsStandoffNm", tag.PlannedStandoffNm);
                    if (tag.PlannedCruiseSpeedKt > 0f && !float.IsNaN(tag.PlannedCruiseSpeedKt) && !float.IsInfinity(tag.PlannedCruiseSpeedKt))
                        ini.writeValue(sectionName, "AirOpsCruiseSpeedKt", tag.PlannedCruiseSpeedKt);
                    if (tag.IsMultiAxisPackage)
                        ini.writeValue(sectionName, "AirOpsIsMultiAxisPackage", true);
                    if (tag.RequestedJamAircraft > 0)
                        ini.writeValue(sectionName, "AirOpsRequestedJam", tag.RequestedJamAircraft);
                    if (tag.RequestedSeadAircraft > 0)
                        ini.writeValue(sectionName, "AirOpsRequestedSead", tag.RequestedSeadAircraft);
                    if (tag.AssignedTankerUid > 0)
                        ini.writeValue(sectionName, "AirOpsAssignedTankerUid", tag.AssignedTankerUid);
                    if (!string.IsNullOrEmpty(tag.PreferredLoadoutName))
                        ini.writeValue(sectionName, "AirOpsPreferredLoadout", tag.PreferredLoadoutName);
                    if (tag.PlannedMainWingCount > 1)
                        ini.writeValue(sectionName, "AirOpsMainWingCount", tag.PlannedMainWingCount);
                    if (tag.IsHelicopterWing)
                        ini.writeValue(sectionName, "AirOpsIsHelicopterWing", true);
                    if (tag.HasDualEwArmCapability)
                        ini.writeValue(sectionName, "AirOpsHasDualEwArm", true);
                    if (tag.HasUpfrontAllocatedSupport)
                        ini.writeValue(sectionName, "AirOpsHasUpfrontSupport", true);
                    if (pkg != null)
                    {
                        if (pkg.EwAxisCount > 0)
                            ini.writeValue(sectionName, "AirOpsEwAxisCount", pkg.EwAxisCount);
                        if (pkg.ForwardTankerUid > 0)
                            ini.writeValue(sectionName, "AirOpsForwardTankerUid", pkg.ForwardTankerUid);
                        if (pkg.TargetClusterUids.Count > 0)
                        {
                            var sbUids = new System.Text.StringBuilder(32);
                            for (int u = 0; u < pkg.TargetClusterUids.Count; u++)
                            {
                                if (u > 0) sbUids.Append(',');
                                sbUids.Append(pkg.TargetClusterUids[u]);
                            }
                            ini.writeValue(sectionName, "AirOpsTargetClusterUids", sbUids.ToString());
                        }
                    }
                }
            }
            if (requiresTanker)
                ini.writeValue(sectionName, "AirOpsRequiresTanker", true);
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.LoadStateFromFile))]
        [HarmonyPostfix]
        private static void LoadStateFromFilePostfix(AirStrike __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null)
                return;

            bool isScripted = ini.readValue(sectionName, "AirOpsIsScripted", false);
            bool isAtoPlanned = ini.readValue(sectionName, "AirOpsIsAtoPlanned", false);
            bool requiresTanker = ini.readValue(sectionName, "AirOpsRequiresTanker", false);
            if (isScripted || AirOpsRuntimeState.IsScriptedStrike(__instance))
            {
                AirOpsRuntimeState.MarkScripted(__instance);
                return;
            }
            if (!isAtoPlanned)
                return;

            AirOpsRuntimeState.MarkAtoPlanned(__instance, requiresTanker, reason: "loaded");
            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(__instance);
            if (tag == null)
                return;

            int packageId = ini.readValue(sectionName, "AirOpsPackageId", 0);
            bool isPackageLead = ini.readValue(sectionName, "AirOpsIsPackageLead", false);
            string elementKindRaw = ini.readValue(sectionName, "AirOpsElementKind", string.Empty);
            AirOpsPackageElementKind elementKind = AirOpsPackageElementKind.MainStrike;
            if (!string.IsNullOrEmpty(elementKindRaw) &&
                Enum.TryParse<AirOpsPackageElementKind>(elementKindRaw, ignoreCase: true, out AirOpsPackageElementKind parsedKind))
            {
                elementKind = parsedKind;
            }

            bool hasBearingOffset = ini.doesKeyExist(sectionName, "AirOpsBearingOffset");
            int bearingOffset = hasBearingOffset ? ini.readValue(sectionName, "AirOpsBearingOffset", 0) : 0;
            double lockedTot = SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsLockedTot", 0.0));
            double waitForSupportLimit = SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsWaitForSupportTimeLimit", 0.0));
            if (waitForSupportLimit > 0.0)
                __instance._airstrikeWaitForSupportTimeLimit = waitForSupportLimit;
            double deckRelease = SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsDeckRelease", 0.0));
            double pushTime = SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsPushTime", 0.0));
            double maxHoldDeadline = SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsMaxHoldDeadline", 0.0));
            bool deckReleased = ini.readValue(sectionName, "AirOpsDeckReleased", false);
            bool needsOutboundRefuel = ini.readValue(sectionName, "AirOpsNeedsOutboundRefuel", false);
            float weaponFlightSec = (float)SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsWeaponFlightSec", 0f));
            float plannedStandoffNm = (float)SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsStandoffNm", 0f));
            float plannedCruiseSpeedKt = (float)SanitizeFiniteNonNegative(ini.readValue(sectionName, "AirOpsCruiseSpeedKt", 0f));
            bool isMultiAxisPackage = ini.readValue(sectionName, "AirOpsIsMultiAxisPackage", false);
            int requestedJam = Math.Max(0, ini.readValue(sectionName, "AirOpsRequestedJam", 0));
            int requestedSead = Math.Max(0, ini.readValue(sectionName, "AirOpsRequestedSead", 0));
            int assignedTankerUid = Math.Max(0, ini.readValue(sectionName, "AirOpsAssignedTankerUid", 0));
            string preferredLoadoutName = ini.readValue(sectionName, "AirOpsPreferredLoadout", string.Empty) ?? string.Empty;
            int plannedMainWingCount = Math.Max(1, ini.readValue(sectionName, "AirOpsMainWingCount", 1));
            int ewAxisCount = Math.Max(0, ini.readValue(sectionName, "AirOpsEwAxisCount", 0));
            int forwardTankerUid = Math.Max(0, ini.readValue(sectionName, "AirOpsForwardTankerUid", 0));
            string clusterUidsRaw = ini.readValue(sectionName, "AirOpsTargetClusterUids", string.Empty);

            string samTierRaw = ini.readValue(sectionName, "AirOpsSamTier", string.Empty);
            AirOpsSamThreatTier samTier = AirOpsSamThreatTier.None;
            if (!string.IsNullOrEmpty(samTierRaw) &&
                Enum.TryParse<AirOpsSamThreatTier>(samTierRaw, ignoreCase: true, out AirOpsSamThreatTier parsedTier))
            {
                samTier = parsedTier;
            }

            tag.PackageId = packageId > 0 ? packageId : 0;
            tag.IsPackageLead = isPackageLead;
            tag.ElementKind = elementKind;
            tag.HasAssignedBearingOffset = hasBearingOffset;
            tag.AssignedBearingOffsetDeg = bearingOffset;
            tag.LockedTotSec = lockedTot;
            tag.ScheduledDeckReleaseSec = deckRelease;
            tag.ScheduledPushTimeSec = pushTime;
            tag.MaxHoldDeadlineSec = maxHoldDeadline;
            tag.DeckReleased = deckReleased;
            tag.NeedsOutboundRefuelLeg = needsOutboundRefuel;
            tag.PlannedSamTier = samTier;
            tag.PlannedWeaponFlightSec = weaponFlightSec;
            tag.PlannedStandoffNm = plannedStandoffNm;
            tag.PlannedCruiseSpeedKt = plannedCruiseSpeedKt;
            tag.IsMultiAxisPackage = isMultiAxisPackage;
            tag.RequestedJamAircraft = requestedJam;
            tag.RequestedSeadAircraft = requestedSead;
            tag.AssignedTankerUid = assignedTankerUid;
            tag.PreferredLoadoutName = preferredLoadoutName;
            tag.PlannedMainWingCount = plannedMainWingCount;
            tag.IsHelicopterWing = ini.readValue(sectionName, "AirOpsIsHelicopterWing", false);
            tag.HasDualEwArmCapability = ini.readValue(sectionName, "AirOpsHasDualEwArm", false);
            tag.HasUpfrontAllocatedSupport = ini.readValue(sectionName, "AirOpsHasUpfrontSupport", false);

            if (tag.PackageId > 0)
            {
                int tfId = AirOpsRuntimeState.GetTaskforceId(__instance._ownTaskforce);
                AtoPackageState pkg = AirOpsRuntimeState.GetOrCreatePackageFromReload(
                    tag.PackageId, tfId, lockedTot, createdTimeSec: 0.0, samTier);
                if (pkg != null)
                {
                    if (ewAxisCount > pkg.EwAxisCount)
                        pkg.EwAxisCount = ewAxisCount;
                    if (pkg.ForwardTankerUid <= 0 && forwardTankerUid > 0)
                        pkg.ForwardTankerUid = forwardTankerUid;
                    if (!string.IsNullOrEmpty(clusterUidsRaw))
                    {
                        string[] parts = clusterUidsRaw.Split(',');
                        for (int p = 0; p < parts.Length; p++)
                        {
                            if (int.TryParse(parts[p].Trim(), out int uid) && uid > 0 && !ListContainsInt(pkg.TargetClusterUids, uid))
                                pkg.TargetClusterUids.Add(uid);
                        }
                    }
                }
                AirOpsRuntimeState.AttachStrikeToPackage(pkg, __instance, elementKind, isPackageLead);
            }

            if (__instance._isFinished)
            {
                tag.DeckReleased = true;
                AirOpsRuntimeState.NotifyWingFinished(__instance);
            }
            else if (__instance._retreating || tag.PackageId <= 0 || tag.MaxHoldDeadlineSec <= 0.0 ||
                     !IsPreLaunchHoldState(__instance) ||
                     (__instance._attackAircraft != null && __instance._attackAircraft.Count > 0) ||
                     (__instance._escortFighters != null && __instance._escortFighters.Count > 0))
            {
                tag.DeckReleased = true;
            }
        }

        /// <summary>
        /// Clears stale prior-mission AirOps state once before the first taskforce loads during a save reload
        /// (including quick-loads where SceneManager.sceneUnloaded may not have fired).
        /// </summary>
        [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.LoadTaskforceData))]
        [HarmonyPrefix]
        private static void LoadTaskforceDataPrefix(Taskforce taskforce)
        {
            if (!AirOpsPlugin.IsActive || taskforce == null)
                return;

            if (AirOpsRuntimeState.NeedsSaveLoadReset)
            {
                AirOpsRuntimeState.Reset();
                AirOpsDeckRuntimeState.Reset();
                AirOpsPackageAllocator.Reset();
                CsgPackageAndTotPatch.Reset();
                CapAndAlertPatch.Reset();
                AirOpsFlightProfilePatch.Reset();
                RastHaulDownVisualPatch.Reset();
                AirOpsRuntimeState.NeedsSaveLoadReset = false;
            }
        }

        /// <summary>
        /// Runs after SceneCreator finishes loading GameTime, Taskforce._airStrikes, and all FlightDecks.
        /// Syncs the mission clock without wiping freshly reloaded packages, re-links valid held PendingLaunchTasks
        /// into AirOpsRuntimeState, and releases any stale, expired, or clock-skewed launchAllowed=false tasks.
        /// </summary>
        [HarmonyPatch(typeof(SaveLoadManager), nameof(SaveLoadManager.LoadSensorAndFlightDeckData))]
        [HarmonyPostfix]
        private static void LoadSensorAndFlightDeckDataPostfix()
        {
            if (!AirOpsPlugin.IsActive)
                return;

            double now = GameTime.missionElapsedTime;
            AirOpsRuntimeState.SyncMissionClockWithoutReset(now);
            AirOpsRuntimeState.NeedsSaveLoadReset = true;

            SceneCreator sc = Singleton<SceneCreator>.Instance;
            if (sc?.ObjectsByPvKey != null)
            {
                foreach (KeyValuePair<string, ObjectBase> kv in sc.ObjectsByPvKey)
                {
                    ObjectBase obj = kv.Value;
                    if (obj == null || obj.IsDestroyed || obj._taskforce == null || obj._taskforce == Globals._playerTaskforce)
                        continue;

                    FlightDeck deck = obj._obp?._flightDeck;
                    if (deck == null)
                        continue;

                    ReconcileReloadedDeckTasks(deck.FlightDeckTasks, now);
                    ReconcileReloadedDeckTasks(deck._flightDeckTasksToAdd, now);
                }
            }

            TaskforceManager tfm = Singleton<TaskforceManager>.Instance;
            if (tfm?._taskForces != null)
            {
                for (int i = 0; i < tfm._taskForces.Count; i++)
                {
                    Taskforce tf = tfm._taskForces[i];
                    if (tf == null || tf == Globals._playerTaskforce || tf._airStrikes == null)
                        continue;

                    for (int j = 0; j < tf._airStrikes.Count; j++)
                    {
                        AirStrike strike = tf._airStrikes[j];
                        if (strike == null || !AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                            continue;

                        AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                        if (tag != null && !tag.DeckReleased && !IsPreLaunchTasksUnqueuedState(strike) &&
                            !AirOpsRuntimeState.HasDeckHeldTasks(strike._id))
                        {
                            tag.DeckReleased = true;
                        }
                    }
                }
            }
        }

        private static void ReconcileReloadedDeckTasks(IList<FlightDeckTask> tasks, double now)
        {
            if (tasks == null)
                return;

            for (int i = 0; i < tasks.Count; i++)
            {
                if (!(tasks[i] is PendingLaunchTask plt) || plt.launchAllowed)
                    continue;

                AirStrike strike = plt._ltp?._airStrike;
                if (strike == null || !AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                    continue;

                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                if (tag == null)
                    continue;

                bool alreadySpawned = (strike._attackAircraft != null && strike._attackAircraft.Count > 0) ||
                                      (strike._escortFighters != null && strike._escortFighters.Count > 0);
                bool pastDeadline = tag.MaxHoldDeadlineSec > 0.0 && now >= tag.MaxHoldDeadlineSec;
                bool clockResetSkew = tag.MaxHoldDeadlineSec > now + MaxPlausibleReloadHoldAheadSec;
                bool inReleaseWindow = tag.ScheduledDeckReleaseSec > 0.0 &&
                                       now >= tag.ScheduledDeckReleaseSec - AirOpsTotAndMarshalMath.DeckReleaseAdvanceWindowSec;
                bool noValidBarrier = tag.PackageId <= 0 || tag.MaxHoldDeadlineSec <= 0.0 || !AirOpsRuntimeState.HasValidStrikeId(strike);

                bool shouldRelease = tag.DeckReleased || strike._isFinished || strike._retreating ||
                                     alreadySpawned || !IsPreLaunchHoldState(strike) ||
                                     pastDeadline || clockResetSkew || inReleaseWindow || noValidBarrier;

                if (shouldRelease)
                {
                    tag.DeckReleased = true;
                    plt.launchAllowed = true;
                    AirOpsPlugin.Log?.LogInfo(
                        $"[AirOps] Reload safety released PendingLaunchTask {plt._uid} for AirStrike {strike._id} (pkg={tag.PackageId}, finished={strike._isFinished}, pastDeadline={pastDeadline}, clockSkew={clockResetSkew}).");
                }
                else
                {
                    AirOpsRuntimeState.RegisterDeckHeldTask(strike._id, plt);
                }
            }
        }

        private static void CollectPreservedTargets(
            List<ObjectBase> tfTargets,
            List<AirStrike> allStrikes,
            AirStrike finishingStrike,
            List<ObjectBase> strikeTargets)
        {
            if (tfTargets == null || allStrikes == null || strikeTargets == null)
                return;

            for (int i = 0; i < strikeTargets.Count; i++)
            {
                ObjectBase target = strikeTargets[i];
                if (target == null || target.IsDestroyed || !tfTargets.Contains(target))
                    continue;
                if (_scratchPreservedTargets.Contains(target))
                    continue;
                if (IsTargetClaimedByAnotherActiveStrike(allStrikes, finishingStrike, target))
                    _scratchPreservedTargets.Add(target);
            }
        }

        private static bool IsPreLaunchHoldState(AirStrike strike)
        {
            IState state = strike?.StateMachine?.CurrentState;
            return state is AssigningAircraft || state is WaitForSupportStrike || state is Launch || state is AssembleAndDepart;
        }

        private static bool IsPreLaunchTasksUnqueuedState(AirStrike strike)
        {
            IState state = strike?.StateMachine?.CurrentState;
            return state is AssigningAircraft || state is WaitForSupportStrike || state is Launch;
        }

        private static bool ListContainsInt(List<int> list, int value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                    return true;
            }
            return false;
        }

        private static bool IsTargetClaimedByAnotherActiveStrike(List<AirStrike> allStrikes, AirStrike finishingStrike, ObjectBase target)
        {
            if (allStrikes == null || target == null)
                return false;

            for (int i = 0; i < allStrikes.Count; i++)
            {
                AirStrike other = allStrikes[i];
                if (other == null || other == finishingStrike || other._isFinished || other._isSupportingAirstrike)
                    continue;
                if (other._initialTargets != null && other._initialTargets.Contains(target))
                    return true;
                if (other._currentTargets != null && other._currentTargets.Contains(target))
                    return true;
            }
            return false;
        }

        private static double SanitizeFiniteNonNegative(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0)
                return 0.0;
            return value;
        }

        private static bool HasPlausibleAreaSamThreat(AirStrike strike)
        {
            PlottingTable table = strike?._ownTaskforce?.PlottingTable;
            if (table?.LocalVehicles == null)
                return false;

            float searchRangeUnity = Math.Max(strike._airstrikeRadius, 120f * AirOpsReachMath.UnityPerNmi);
            float searchRangeSq = searchRangeUnity * searchRangeUnity;
            UnityEngine.Vector3 tgtUnity = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null || track.IsDormant.Value || !track.IsClassified ||
                    !track.KnownUnityPosition.HasValue)
                    continue;
                if (!(candidate is Vessel) && !(candidate is LandUnit))
                    continue;
                if (candidate._taskforce == null || candidate._taskforce == strike._ownTaskforce ||
                    strike._ownTaskforce.RelationshipTo(candidate._taskforce) != RelationsState.Hostile)
                    continue;

                if ((track.KnownUnityPosition.Value - tgtUnity).sqrMagnitude > searchRangeSq)
                    continue;

                AirOpsSamThreatTier tier;
                if (track.Identified.Value)
                {
                    float rangeNm = ReadMaxAirDefenseRangeNM(candidate);
                    tier = AirOpsStrikePlanMath.ClassifySamRangeNm(rangeNm);
                }
                else
                {
                    bool isCivilian = candidate is Vessel v && v.VP != null && v.VP._isCivilian;
                    tier = AirOpsStrikePlanMath.ClassifyContactSamTier(
                        isIdentified: false, isClassified: true, isCivilianOrAuxiliary: isCivilian, identifiedMaxSamRangeNm: 0f);
                }

                if (tier >= AirOpsSamThreatTier.MediumAreaSam)
                    return true;
            }
            return false;
        }

        private static int CountAvailableEwAircraftOnBases(AirStrike strike)
        {
            if (strike?._participatingAirBases == null)
                return 0;

            int total = 0;
            for (int i = 0; i < strike._participatingAirBases.Count; i++)
            {
                total += AirOpsFuelAndReachHelper.CountAvailableSupportCapabilityOnBase(
                    strike._participatingAirBases[i], isSead: false,
                    strike._allowLarge, strike._allowSmall, strike._allowVeryLarge);
            }
            return total;
        }

        private static float ReadMaxAirDefenseRangeNM(ObjectBase obj)
        {
            // Static catalog missile launch range only — never peek hidden enemy remaining VLS/magazine counts.
            return SPEAR.Ai.Patches.SeadAndEscortPatch.ReadStaticSamMaxRangeNm(obj);
        }
    }
}
