#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Ai;
using SPEAR.Ai.Patches;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace SPEAR.AirOps.Patches
{
    internal enum AirOpsAssembleDecision
    {
        Wait = 0,
        ProceedToDepart = 1,
        Aborted = 2
    }

    /// <summary>
    /// Completes the coordinated CSG strike execution pipeline:
    /// - Scales AssigningAircraft support wait timeout dynamically (180-1200 s) for ATO and scripted strikes.
    /// - Suppresses vanilla unconditional Jam spawn for ATO strikes so only IsPackageLead creates shared
    ///   package-level Jam and SEAD support across all participating CSG bases.
    /// - Drives the per-element spotted deck barrier (throttled 4 s, zero-GC) with honest PlottingTable
    ///   target survival/reach checks, small-deck parking deadlock flushing, timeout/closed-deck aborts,
    ///   and post-reload safety release of orphaned held launch tasks.
    /// - Clears marshaling _unlimitedFuel in Spawn.onExit strictly for ATO-planned strikes (preserving
    ///   scripted Trigger.CreateAirStrike raids).
    /// - Evaluates fine TOT push timing, 5% marshal fuel floor bailouts, and support-failure aborts
    ///   (delegated from the single AssembleAndDepart.onUpdate prefix in MultiShipLaunchPatch).
    /// - Inserts outbound RefuelTask legs during Transition.onUpdate and logs 6-arg RecordPackageTotSample.
    /// </summary>
    [HarmonyPatch]
    internal static class CsgPackageAndTotPatch
    {
        private const double DeckBarrierIntervalSec = 4.0;
        private const double TransitionCheckIntervalSec = 5.0;
        private const double OutboundRefuelWaitTankerTimeoutSec = 300.0;
        private const double OutboundRefuelMaxDurationSec = 420.0;
        private const double OutboundRefuelMaxTransitSec = 1200.0;
        private const double DefaultMarshalTailGraceSec = 300.0;
        private const double SupportLeadComplianceMinSec = 60.0;
        private const float DefaultCruiseSpeedKt = 420f;
        private const float DefaultArmSpeedKt = 1200f;
        private const float OutboundRefuelTopOffFraction = 0.85f;
        private const float OutboundRefuelCompleteAtTankerFraction = 0.92f;
        private const float OutboundTankerCloseNm = 10.0f;
        private const float UrgentLowFuelReserveFactor = 0.50f;
        private const float MinUrgentLowFuelKg = 200f;
        private const float ReachAbortBufferMultiplier = 1.15f;
        private const float FeetToUnityY = 0.00453571f;
        private const float TankerHoldAltFt = 22000f;
        private const float TankerHoldToleranceNm = 8.0f;

        private struct PriorityEntry
        {
            public FlightDeckTask Task;
            public int PriorityRank;
            public int OriginalIndex;
        }

        private struct OutboundRefuelTrack
        {
            public double StartSec;
            public double NearTankerStartSec;
            public bool StartedAnyRefuel;
            public int TankerUid;
        }

        private static readonly AccessTools.FieldRef<AssigningAircraft, AirStrike> RefAssigningAirStrike =
            CreateFieldRef<AssigningAircraft, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<WaitForSupportStrike, AirStrike> RefWaitSupportAirStrike =
            CreateFieldRef<WaitForSupportStrike, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<Spawn, FlightDeckTask> RefSpawnFlightDeckTask =
            CreateFieldRef<Spawn, FlightDeckTask>("_flightDeckTask");
        private static readonly AccessTools.FieldRef<Transition, AirStrike> RefTransitionAirStrike =
            CreateFieldRef<Transition, AirStrike>("_airStrike");

        private static readonly Dictionary<int, double> _lastDeckBarrierCheck = new Dictionary<int, double>(16);
        private static readonly Dictionary<int, double> _lastTransitionCheck = new Dictionary<int, double>(32);
        private static readonly Dictionary<int, OutboundRefuelTrack> _outboundRefuelTracks = new Dictionary<int, OutboundRefuelTrack>(16);
        private static readonly Dictionary<int, double> _elementArrivalTimeByStrikeId = new Dictionary<int, double>(32);
        private static readonly HashSet<int> _totSampleRecordedStrikeIds = new HashSet<int>();
        private static readonly HashSet<int> _abortedTailStrikeIds = new HashSet<int>();
        private static readonly Dictionary<int, double> _lastMarshalHoldLogTime = new Dictionary<int, double>(16);

        private static readonly List<int> _scratchStrikeIds = new List<int>(16);
        private static readonly List<ObjectBase> _scratchPackageBases = new List<ObjectBase>(16);
        private static readonly List<PriorityEntry> _scratchPriorityEntries = new List<PriorityEntry>(24);
        private static readonly HashSet<int> _scratchSeenBaseUids = new HashSet<int>();
        private static double _lastClockSec = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _lastDeckBarrierCheck.Clear();
            _lastTransitionCheck.Clear();
            _outboundRefuelTracks.Clear();
            _elementArrivalTimeByStrikeId.Clear();
            _totSampleRecordedStrikeIds.Clear();
            _abortedTailStrikeIds.Clear();
            _lastMarshalHoldLogTime.Clear();
            _scratchStrikeIds.Clear();
            _scratchPackageBases.Clear();
            _scratchPriorityEntries.Clear();
            _scratchSeenBaseUids.Clear();
            _scratchDeferredSupports.Clear();
            _lastClockSec = -1.0;
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastClockSec)
                Reset();
            _lastClockSec = now;
        }

        // -----------------------------------------------------------------
        // Hook 1: AssigningAircraft.onEnter — Option A pre-assignment bypass
        //         + dynamic 180-1200 s wait timeout
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AssigningAircraft), nameof(AssigningAircraft.onEnter))]
        [HarmonyPrefix]
        private static bool AssigningAircraftOnEnterPreAssignedPrefix(AssigningAircraft __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssigningAirStrike == null)
                return true;

            AirStrike strike = RefAssigningAirStrike(__instance);
            if (strike == null || strike._loadedFromSave || strike._ownTaskforce == Globals._playerTaskforce)
                return true;
            if (!AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return true;

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            if (tag?.PreAssignedLaunches == null || tag.PreAssignedLaunches.Count == 0)
                return true;

            int strikeCount = 0;
            string primaryLoadout = null;
            if (strike._airstrikeVehicleTypesToLaunch == null)
                strike._airstrikeVehicleTypesToLaunch = new List<string>(4);
            else
                strike._airstrikeVehicleTypesToLaunch.Clear();

            for (int i = 0; i < tag.PreAssignedLaunches.Count; i++)
            {
                AirOpsPreAssignedLaunch entry = tag.PreAssignedLaunches[i];
                if (entry.IsEscort || entry.Count <= 0)
                    continue;

                strikeCount += entry.Count;
                if (primaryLoadout == null && !string.IsNullOrEmpty(entry.LoadoutName))
                    primaryLoadout = entry.LoadoutName;
                if (!string.IsNullOrEmpty(entry.VtobFileName) &&
                    !strike._airstrikeVehicleTypesToLaunch.Contains(entry.VtobFileName))
                {
                    strike._airstrikeVehicleTypesToLaunch.Add(entry.VtobFileName);
                }
            }

            if (strikeCount <= 0 || string.IsNullOrEmpty(primaryLoadout) || strike._airstrikeVehicleTypesToLaunch.Count == 0)
                return true;

            strike._airstrikeMissionType = strike._type switch
            {
                AirStrike.Type.Missile => FlightDeckTask.MissionType.MissileAttack,
                AirStrike.Type.SEAD => FlightDeckTask.MissionType.SEAD,
                AirStrike.Type.Jam => FlightDeckTask.MissionType.Jamming,
                _ => FlightDeckTask.MissionType.BombStrike
            };

            // Populate vanilla save/load fields cleanly without running hardcoded name-pool FormLoadoutsList().
            strike._airstrikeChosenLoadout = primaryLoadout;
            if (strike._airstrikeLoadoutsPool == null)
                strike._airstrikeLoadoutsPool = new List<string>(2);
            strike._airstrikeLoadoutsPool.Clear();
            strike._airstrikeLoadoutsPool.Add(primaryLoadout);
            strike._airstrikeVehiclesToLaunch = strikeCount;

            if (__instance._expectedTargets == null)
                __instance._expectedTargets = new List<ObjectBase>(4);
            else
                __instance._expectedTargets.Clear();

            if (strike._initialTargets != null)
            {
                for (int i = 0; i < strike._initialTargets.Count; i++)
                {
                    ObjectBase t = strike._initialTargets[i];
                    if (t == null || t.IsDestroyed)
                        continue;
                    if (!__instance._expectedTargets.Contains(t))
                        __instance._expectedTargets.Add(t);
                    if (strike._currentTargets != null && !strike._currentTargets.Contains(t))
                        strike._currentTargets.Add(t);
                    if (strike._ownTaskforce?._taskforceAirstrikeTargets != null &&
                        !strike._ownTaskforce._taskforceAirstrikeTargets.Contains(t))
                    {
                        strike._ownTaskforce._taskforceAirstrikeTargets.Add(t);
                    }
                }
            }

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            AggregateDeckThroughput(strike._participatingAirBases, out int groundCrews, out int launchPoints, out int elevators);
            float timingsMult = AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier();
            float timeoutSec = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(
                Math.Max(1, strikeCount), timingsMult, groundCrews, launchPoints, elevators);
            strike._airstrikeWaitForSupportTimeLimit = now + timeoutSec;
            strike._airstrikeTryToLaunchTimeLimit = now + timeoutSec;

            __instance.IsFinished = true;
            return false;
        }

        [HarmonyPatch(typeof(AssigningAircraft), nameof(AssigningAircraft.onEnter))]
        [HarmonyPostfix]
        private static void AssigningAircraftOnEnterTimeoutPostfix(AssigningAircraft __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssigningAirStrike == null)
                return;

            AirStrike strike = RefAssigningAirStrike(__instance);
            if (strike == null || strike._loadedFromSave || strike._ownTaskforce == Globals._playerTaskforce)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            bool isAto = AirOpsRuntimeState.IsAtoPlannedStrike(strike);
            AirOpsStrikeTag tag = isAto ? AirOpsRuntimeState.GetOrCreateStrikeTag(strike) : null;

            // Option A pre-assigned ATO strikes already have exact counts, loadouts, and timeouts set in prefix.
            if (isAto && tag?.PreAssignedLaunches != null && tag.PreAssignedLaunches.Count > 0)
                return;

            // Preserve planned CSG support counts for ATO Jam/SEAD elements, prioritize planned
            // missile loadout at index 0, and size ASuW missile salvos realistically (4-8 carriers).
            if (isAto && tag != null)
            {
                if (!string.IsNullOrEmpty(tag.PreferredLoadoutName) && strike._airstrikeLoadoutsPool != null)
                {
                    for (int p = strike._airstrikeLoadoutsPool.Count - 1; p >= 0; p--)
                    {
                        if (string.Equals(strike._airstrikeLoadoutsPool[p], tag.PreferredLoadoutName, StringComparison.OrdinalIgnoreCase))
                            strike._airstrikeLoadoutsPool.RemoveAt(p);
                    }
                    strike._airstrikeLoadoutsPool.Insert(0, tag.PreferredLoadoutName);
                }

                if (strike._type == AirStrike.Type.Jam && tag.RequestedJamAircraft > 0)
                {
                    InjectCapabilityLoadoutsIntoPool(strike, isSead: false);
                    int capped = Math.Min(36, Math.Min(strike._maxVehicles, tag.RequestedJamAircraft));
                    if (capped > 0)
                        strike._airstrikeVehiclesToLaunch = capped;
                }
                else if (strike._type == AirStrike.Type.SEAD && tag.RequestedSeadAircraft > 0)
                {
                    InjectCapabilityLoadoutsIntoPool(strike, isSead: true);
                    int capped = Math.Min(36, Math.Min(strike._maxVehicles, tag.RequestedSeadAircraft));
                    if (capped > 0)
                        strike._airstrikeVehiclesToLaunch = capped;
                }
                else if (strike._type == AirStrike.Type.Missile)
                {
                    InspectNavalTargets(strike, out int targetVesselCount, out bool hasCarrierOrCapital);
                    if (targetVesselCount > 0)
                    {
                        int mainWingCount = tag.PlannedMainWingCount > 0 ? tag.PlannedMainWingCount : 1;
                        if (tag.PackageId > 0 && AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg) &&
                            pkg.MainWingStrikeIds.Count > mainWingCount)
                        {
                            mainWingCount = pkg.MainWingStrikeIds.Count;
                        }

                        int availableMissileAircraft = CountAvailableMissileAircraftForStrike(strike, tag);
                        int sized = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
                            tag.PlannedSamTier,
                            targetVesselCount,
                            hasCarrierOrCapital,
                            strike._airstrikeVehiclesToLaunch,
                            availableMissileAircraft,
                            mainWingCount,
                            strike._maxVehicles);
                        if (sized > strike._airstrikeVehiclesToLaunch || (availableMissileAircraft > 0 && sized <= availableMissileAircraft))
                            strike._airstrikeVehiclesToLaunch = sized;
                        if (availableMissileAircraft > 0 && availableMissileAircraft < strike._airstrikeVehiclesToLaunch)
                            strike._allowPartial = true;
                    }
                }
            }

            int queuedSupportAircraft;
            if (strike._isSupportingAirstrike)
            {
                queuedSupportAircraft = Math.Max(0, strike._airstrikeVehiclesToLaunch);
            }
            else if (isAto && tag != null)
            {
                int seadEstimate = (tag.PlannedSamTier >= AirOpsSamThreatTier.MediumAreaSam && strike._type != AirStrike.Type.SEAD)
                    ? (tag.RequestedSeadAircraft > 0 ? tag.RequestedSeadAircraft : 2)
                    : 0;
                int jamEstimate = tag.RequestedJamAircraft;
                int escortEstimate = IsEnemyAirThreatPlausible(strike)
                    ? AiSupportAndStrikeMath.ComputeEscortPackageSize(strike._airstrikeVehiclesToLaunch, true, true)
                    : 0;
                queuedSupportAircraft = seadEstimate + jamEstimate + escortEstimate;
            }
            else
            {
                // Scripted Trigger.CreateAirStrike raids also benefit from realistic 180-1200 s support wait limits.
                queuedSupportAircraft = strike._type == AirStrike.Type.Bomb
                    ? Math.Max(2, strike._airstrikeVehiclesToLaunch)
                    : Math.Max(1, Math.Min(6, strike._airstrikeVehiclesToLaunch));
            }

            AggregateDeckThroughput(strike._participatingAirBases, out int groundCrews, out int launchPoints, out int elevators);
            float timingsMult = AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier();
            float timeoutSec = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(
                queuedSupportAircraft, timingsMult, groundCrews, launchPoints, elevators);

            strike._airstrikeWaitForSupportTimeLimit = now + timeoutSec;
            if (isAto && strike._airstrikeTryToLaunchTimeLimit < now + timeoutSec)
                strike._airstrikeTryToLaunchTimeLimit = now + timeoutSec;
        }

        // -----------------------------------------------------------------
        // Hook 2: WaitForSupportStrike.onEnter — ATO package-lead support spawn
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(WaitForSupportStrike), nameof(WaitForSupportStrike.onEnter))]
        [HarmonyPrefix]
        private static bool WaitForSupportStrikeOnEnterPrefix(WaitForSupportStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefWaitSupportAirStrike == null)
                return true;

            AirStrike strike = RefWaitSupportAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == Globals._playerTaskforce || !AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return true;

            if (strike._loadedFromSave)
            {
                strike._loadedFromSave = false;
                return false;
            }

            if (strike._isSupportingAirstrike)
                return false;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            if (tag == null || tag.HasUpfrontAllocatedSupport || !tag.IsPackageLead)
                return false;

            AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg);
            AirOpsSamThreatTier tier = pkg != null ? pkg.SamTier : tag.PlannedSamTier;
            if (tier <= AirOpsSamThreatTier.PointDefense)
                return false;

            CollectPackageBases(strike, pkg, _scratchPackageBases);
            if (_scratchPackageBases.Count == 0)
                return false;

            int availEw = CountAvailableSupportCapabilityAcrossBases(_scratchPackageBases, strike, isSead: false);
            int availSead = CountAvailableSupportCapabilityAcrossBases(_scratchPackageBases, strike, isSead: true);

            bool hasExistingJam = PackageHasSupportType(pkg, strike, AirStrike.Type.Jam);
            bool hasExistingSead = PackageHasSupportType(pkg, strike, AirStrike.Type.SEAD);

            bool isHighValueDefendedNaval = tag.RequestedJamAircraft >= 4 || HasHighValueNavalTarget(strike);
            int desiredJam = hasExistingJam
                ? 0
                : (tag.RequestedJamAircraft > 0
                    ? Math.Min(tag.RequestedJamAircraft, availEw)
                    : AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(tier, isHighValueDefendedNaval, availEw));

            int desiredSead = 0;
            if (!hasExistingSead && strike._type != AirStrike.Type.SEAD && availSead > 0)
            {
                int targetCap = tier == AirOpsSamThreatTier.HeavyAreaSam ? 4 : 2;
                desiredSead = Math.Min(targetCap, availSead);
            }

            double lockedTotSec = (pkg != null && pkg.LockedTotSec > 0.0) ? pkg.LockedTotSec : tag.LockedTotSec;
            float timingsMult = AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier();
            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            string actorName = strike._participatingAirBases != null && strike._participatingAirBases.Count > 0 && strike._participatingAirBases[0] != null
                ? (strike._participatingAirBases[0].DisplayNameShort ?? strike._participatingAirBases[0].name)
                : $"Strike_{strike._id}";

            // Spawn Jam before SEAD so Jam receives higher deck priority.
            if (desiredJam > 0)
            {
                SpawnPackageSupportStrike(
                    strike, pkg, tag, _scratchPackageBases,
                    AirStrike.Type.Jam, AirOpsPackageElementKind.Jam, desiredJam,
                    tier, lockedTotSec, timingsMult, now, actorName, cadenceSec, difficulty);
            }

            if (desiredSead > 0)
            {
                SpawnPackageSupportStrike(
                    strike, pkg, tag, _scratchPackageBases,
                    AirStrike.Type.SEAD, AirOpsPackageElementKind.Sead, desiredSead,
                    tier, lockedTotSec, timingsMult, now, actorName, cadenceSec, difficulty);
            }

            _scratchPackageBases.Clear();
            return false;
        }

        // -----------------------------------------------------------------
        // Hook 3: FlightDeck.OnUpdate — per-element spotted deck barrier (4 s)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.OnUpdate))]
        [HarmonyPostfix]
        private static void FlightDeckOnUpdateBarrierPostfix(FlightDeck __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._baseObject == null || __instance._baseObject.IsDestroyed)
                return;

            Taskforce tf = __instance._baseObject._taskforce;
            if (tf == null || tf == Globals._playerTaskforce || GameTime.IsPaused())
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            int abUid = __instance._baseObject.UniqueID;
            if (_lastDeckBarrierCheck.TryGetValue(abUid, out double lastCheck) && (now - lastCheck) < DeckBarrierIntervalSec)
                return;
            _lastDeckBarrierCheck[abUid] = now;

            // Post-reload safety: release any frozen launchAllowed=false AI task with no valid held barrier.
            ReleaseOrphanedHeldTasks(__instance.FlightDeckTasks, now);
            ReleaseOrphanedHeldTasks(__instance._flightDeckTasksToAdd, now);

            if (!AirOpsRuntimeState.TryGetDeckHeldStrikeIdsForAirbase(abUid, out List<int> heldStrikeIds))
                return;

            _scratchStrikeIds.Clear();
            for (int i = 0; i < heldStrikeIds.Count; i++)
                _scratchStrikeIds.Add(heldStrikeIds[i]);

            bool deckClosed = !AirOpsDeckGateService.Evaluate(__instance).CanLaunchFixedWing;
            bool isCheaterTimings = Singleton<OptionsManager>.Instance != null &&
                                    Singleton<OptionsManager>.Instance.FlightDeckTimingsMode == FlightDeckTimingsMode.Cheater;
            int freeDeckParkSlots = isCheaterTimings
                ? Math.Max(100, __instance.DeckParkSlots)
                : Math.Max(0, __instance.DeckParkSlots - __instance.AssignedDeckParkSlots);
            int alert5Quota = AirOpsRuntimeState.GetOrCreateAirbaseState(__instance._baseObject, now)?.Alert5Quota ?? 0;
            bool urgentRecoveryPending = HasUrgentRecoveryPending(__instance);
            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            string actorName = __instance._baseObject.DisplayNameShort ?? __instance._baseObject.name;

            bool needsPriorityReorder = false;
            int flushStrikeId = -1;
            double flushReleaseSec = double.MaxValue;
            int flushKindRank = int.MaxValue;
            bool flushIsAwaitSpawn = false;
            GeoPosition flushTargetGeo = default;
            bool flushHasTargetGeo = false;

            for (int i = 0; i < _scratchStrikeIds.Count; i++)
            {
                int strikeId = _scratchStrikeIds[i];
                if (!AirOpsRuntimeState.TryGetDeckHeldTasks(strikeId, out List<PendingLaunchTask> tasks))
                {
                    AirOpsRuntimeState.RemoveHeldStrikeIdForAirbase(abUid, strikeId);
                    continue;
                }

                if (!AirOpsRuntimeState.TryGetStrikeById(strikeId, out AirStrike strike) ||
                    strike == null || strike._isFinished || strike._retreating ||
                    _abortedTailStrikeIds.Contains(strikeId))
                {
                    if (strike != null && _abortedTailStrikeIds.Contains(strikeId))
                    {
                        DecrementStrikeCountersForActiveHeldTasks(strike, tasks, __instance);
                        AirOpsRuntimeState.AbortDeckHeldTasks(strikeId, __instance);
                        if (!AirOpsRuntimeState.HasDeckHeldTasks(strikeId))
                            _abortedTailStrikeIds.Remove(strikeId);
                    }
                    else
                    {
                        AirOpsRuntimeState.AbortDeckHeldTasks(strikeId, __instance);
                    }
                    continue;
                }

                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                if (tag == null || tag.DeckReleased)
                {
                    AirOpsRuntimeState.ReleaseDeckHeldTasks(strikeId);
                    needsPriorityReorder = true;
                    continue;
                }

                AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg);

                bool allReady = AreAllTasksAtAwaitSpawn(tasks, __instance, out int deckTaskCount, out bool anyAtAwaitSpawnOnDeck, out bool anyInReadyUpOnDeck);
                if (deckTaskCount == 0)
                {
                    AirOpsRuntimeState.RemoveHeldStrikeIdForAirbase(abUid, strikeId);
                    continue;
                }

                bool targetInvalid = EvaluateTargetClusterInvalidOrOutOfRange(
                    strike, pkg, __instance._baseObject, tasks, out bool hasLiveTargetGeo, out GeoPosition refreshedTargetGeo);

                AirOpsDeckBarrierAction action = AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
                    deckClosed: deckClosed,
                    targetInvalidOrOutOfRange: targetInvalid,
                    elementAllReady: allReady,
                    nowSec: now,
                    elementDeckReleaseSec: tag.ScheduledDeckReleaseSec,
                    maxHoldDeadlineSec: tag.MaxHoldDeadlineSec,
                    freeDeckParkSlots: freeDeckParkSlots,
                    alert5Quota: alert5Quota,
                    urgentRecoveryPending: urgentRecoveryPending);

                if (action == AirOpsDeckBarrierAction.ReleaseElement)
                {
                    if (hasLiveTargetGeo)
                        strike._targetGeoPos = refreshedTargetGeo;

                    AirOpsRuntimeState.ReleaseDeckHeldTasks(strikeId);
                    needsPriorityReorder = true;
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.PackageTot, "DECK_BARRIER_RELEASE",
                        actualLatencySec: -1.0, cadenceSec, difficulty,
                        $"Released {tag.ElementKind} AirStrike {strikeId} (pkg={tag.PackageId}, lockedTot={tag.LockedTotSec:0}s)");
                }
                else if (action == AirOpsDeckBarrierAction.AbortDeckClosed ||
                         action == AirOpsDeckBarrierAction.AbortTargetInvalid ||
                         action == AirOpsDeckBarrierAction.AbortTimeout)
                {
                    DecrementStrikeCountersForActiveHeldTasks(strike, tasks, __instance);
                    int abortedTasks = AirOpsRuntimeState.AbortDeckHeldTasks(strikeId, __instance);
                    if (abortedTasks > 0 || !AirOpsRuntimeState.HasDeckHeldTasks(strikeId))
                    {
                        if (pkg != null)
                            pkg.DeckAbortCount++;

                        bool noHeldLeft = !AirOpsRuntimeState.HasDeckHeldTasks(strikeId);
                        bool noAirborne = (strike._attackAircraft == null || strike._attackAircraft.Count == 0) &&
                                          (strike._escortFighters == null || strike._escortFighters.Count == 0);
                        if (noHeldLeft && noAirborne)
                        {
                            MarkPackageSupportFailedIfNeeded(strike, tag, pkg);
                            strike.Finish();
                        }

                        AiEfficiencyTelemetry.RecordSortieOutcome(
                            tf, viableLaunched: false, suicideScrubbed: false, bingoOrMarshalAbort: true, alert5Violation: false);
                        string code = action == AirOpsDeckBarrierAction.AbortDeckClosed
                            ? "DECK_BARRIER_ABORT_DECK_CLOSED"
                            : (action == AirOpsDeckBarrierAction.AbortTargetInvalid
                                ? "DECK_BARRIER_ABORT_TARGET_INVALID"
                                : "DECK_BARRIER_ABORT_TIMEOUT");
                        AiEfficiencyTelemetry.RecordOperationalDecision(
                            tf, actorName, AiDecisionDomain.PackageTot, code,
                            actualLatencySec: -1.0, cadenceSec, difficulty,
                            $"Aborted {tag.ElementKind} AirStrike {strikeId} (pkg={tag.PackageId}, tasks={abortedTasks})");
                        AirOpsPlugin.Log?.LogInfo(
                            $"[AirOps] {__instance._baseObject.getUIDAndName()}: {code} for AirStrike {strikeId} (pkg={tag.PackageId}, abortedTasks={abortedTasks}).");
                    }
                }
                else if (action == AirOpsDeckBarrierAction.FlushEarliestReady)
                {
                    // Prefer tasks already sitting in HandleAwaitSpawnTask; if none yet, arm earliest
                    // HandleReadyUpTask so small decks never deadlock once ready-up completes.
                    bool eligibleNow = anyAtAwaitSpawnOnDeck || anyInReadyUpOnDeck;
                    if (!eligibleNow)
                        continue;

                    int kindRank = GetElementKindRank(tag.ElementKind);
                    double releaseSec = tag.ScheduledDeckReleaseSec > 0.0 ? tag.ScheduledDeckReleaseSec : double.MaxValue * 0.5;
                    bool better = flushStrikeId < 0 ||
                                  (anyAtAwaitSpawnOnDeck && !flushIsAwaitSpawn) ||
                                  (anyAtAwaitSpawnOnDeck == flushIsAwaitSpawn &&
                                   (releaseSec < flushReleaseSec ||
                                    (Math.Abs(releaseSec - flushReleaseSec) < 0.01 && kindRank < flushKindRank)));
                    if (better)
                    {
                        flushStrikeId = strikeId;
                        flushReleaseSec = releaseSec;
                        flushKindRank = kindRank;
                        flushIsAwaitSpawn = anyAtAwaitSpawnOnDeck;
                        flushTargetGeo = refreshedTargetGeo;
                        flushHasTargetGeo = hasLiveTargetGeo;
                    }
                }
            }

            if (flushStrikeId >= 0)
            {
                if (AirOpsRuntimeState.TryGetStrikeById(flushStrikeId, out AirStrike flushStrike) && flushStrike != null)
                {
                    if (flushHasTargetGeo)
                        flushStrike._targetGeoPos = flushTargetGeo;

                    AirOpsStrikeTag flushTag = AirOpsRuntimeState.GetOrCreateStrikeTag(flushStrike);
                    ReleaseTasksForStrikeOnDeck(flushStrikeId, __instance, flushTag);
                    needsPriorityReorder = true;
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.PackageTot, "DECK_BARRIER_FLUSH_SLOTS",
                        actualLatencySec: -1.0, cadenceSec, difficulty,
                        $"Flushed earliest {flushTag?.ElementKind} AirStrike {flushStrikeId} (freeSlots={freeDeckParkSlots}, alert5={alert5Quota}, urgentRec={urgentRecoveryPending})");
                    AirOpsPlugin.Log?.LogInfo(
                        $"[AirOps] {__instance._baseObject.getUIDAndName()}: flushed AirStrike {flushStrikeId} to prevent deck-park deadlock (free={freeDeckParkSlots}, alert5={alert5Quota}, urgentRec={urgentRecoveryPending}).");
                }
            }

            _scratchStrikeIds.Clear();

            if (needsPriorityReorder)
                EnqueueDeckPriorityOrder(__instance);
        }

        // -----------------------------------------------------------------
        // Hook 4: Spawn.onExit — clear _unlimitedFuel for ATO strikes ONLY
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Spawn), nameof(Spawn.onExit))]
        [HarmonyPostfix]
        private static void SpawnOnExitClearUnlimitedFuelPostfix(Spawn __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefSpawnFlightDeckTask == null)
                return;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(__instance);
            AirStrike strike = fdt?._ltp?._airStrike;
            if (strike == null || fdt.Vehicle == null)
                return;

            // Scripted Trigger.CreateAirStrike raids keep vanilla _unlimitedFuel = true during marshaling.
            if (AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                fdt.Vehicle._unlimitedFuel = false;
        }

        // -----------------------------------------------------------------
        // Hook 5: Called from MultiShipLaunchPatch.AssembleAndDepartOnUpdatePrefix
        //         (single Harmony prefix — no duplicate patch on AssembleAndDepart.onUpdate)
        // -----------------------------------------------------------------
        internal static AirOpsAssembleDecision EvaluateAssembleAndDepartHoldAndBailout(
            AirStrike strike,
            double now,
            bool allAirborneAssembled)
        {
            if (!AirOpsPlugin.IsActive || strike == null || !AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return allAirborneAssembled ? AirOpsAssembleDecision.ProceedToDepart : AirOpsAssembleDecision.Wait;

            CheckClockReset(now);

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            if (tag == null)
                return allAirborneAssembled ? AirOpsAssembleDecision.ProceedToDepart : AirOpsAssembleDecision.Wait;

            AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg);
            AirOpsSamThreatTier tier = pkg != null ? pkg.SamTier : tag.PlannedSamTier;

            bool requiredSupportFailed = tag.RequiredSupportFailed || HasRequiredPackageSupportFailed(strike, tag, pkg);
            if (requiredSupportFailed)
                tag.RequiredSupportFailed = true;

            int airborneStrikers = CountLiveAirborneAttackAircraft(strike, out float constrainedFuelKg, out float constrainedReqFuelKg);
            int requestedStrikers = Math.Max(airborneStrikers, airborneStrikers + Math.Max(0, strike._attackAircraftToLaunch));
            AirOpsStrikeKind strikeKind = ToMarshalStrikeKind(strike._type);

            double maxMarshalDeadlineSec = tag.ScheduledPushTimeSec > 0.0
                ? Math.Max(tag.ScheduledPushTimeSec + DefaultMarshalTailGraceSec, tag.MaxHoldDeadlineSec)
                : tag.MaxHoldDeadlineSec;

            // If no aircraft are airborne yet and deck tasks are still running, wait for them unless
            // required support already failed against Area SAMs.
            if (airborneStrikers == 0 && !(requiredSupportFailed && tier >= AirOpsSamThreatTier.MediumAreaSam))
                return AirOpsAssembleDecision.Wait;

            AirOpsMarshalAction action = AirOpsTotAndMarshalMath.EvaluateMarshalState(
                strikeKind: strikeKind,
                targetSamTier: tier,
                requiredSupportFailed: requiredSupportFailed,
                nowSec: now,
                scheduledPushSec: tag.ScheduledPushTimeSec,
                maxMarshalDeadlineSec: maxMarshalDeadlineSec,
                lowestAirborneFuelKg: constrainedFuelKg,
                requiredDepartureFuelKg: constrainedReqFuelKg,
                airborneStrikers: airborneStrikers,
                requestedStrikers: requestedStrikers,
                marshalFuelMargin: AirOpsTotAndMarshalMath.DefaultMarshalFuelMargin);

            Taskforce tf = strike._ownTaskforce;
            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            string actorName = strike._participatingAirBases != null && strike._participatingAirBases.Count > 0 && strike._participatingAirBases[0] != null
                ? (strike._participatingAirBases[0].DisplayNameShort ?? strike._participatingAirBases[0].name)
                : $"Strike_{strike._id}";

            switch (action)
            {
                case AirOpsMarshalAction.AbortToRtb:
                case AirOpsMarshalAction.AbortSupportFailed:
                {
                    AbortDeckTailTasksForStrike(strike);
                    if (airborneStrikers == 0 && strike._participatingAirBases != null)
                    {
                        for (int b = 0; b < strike._participatingAirBases.Count; b++)
                        {
                            FlightDeck heldDeck = strike._participatingAirBases[b]?._obp?._flightDeck;
                            if (heldDeck != null)
                                AirOpsRuntimeState.AbortDeckHeldTasks(strike._id, heldDeck);
                        }
                    }
                    OrderStrikeAircraftToRtb(strike);
                    if (pkg != null)
                        pkg.MarshalBailoutCount++;
                    AiEfficiencyTelemetry.RecordSortieOutcome(
                        tf, viableLaunched: false, suicideScrubbed: false, bingoOrMarshalAbort: true, alert5Violation: false);
                    string code = action == AirOpsMarshalAction.AbortSupportFailed
                        ? "MARSHAL_ABORT_SUPPORT_FAILED"
                        : "MARSHAL_ABORT_RTB";
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.PackageTot, code,
                        actualLatencySec: -1.0, cadenceSec, difficulty,
                        $"AirStrike {strike._id} (pkg={tag.PackageId}): {code} (airborne={airborneStrikers}, fuel={constrainedFuelKg:0}/{constrainedReqFuelKg:0}kg, tier={tier})");
                    AirOpsPlugin.Log?.LogInfo(
                        $"[AirOps] AirStrike {strike._id} (pkg={tag.PackageId}): {code} — ordering {airborneStrikers} aircraft RTB.");
                    strike.Finish();
                    return AirOpsAssembleDecision.Aborted;
                }

                case AirOpsMarshalAction.ForceEarlyPush:
                {
                    AbortDeckTailTasksForStrike(strike);
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.PackageTot, "MARSHAL_FORCE_EARLY_PUSH",
                        actualLatencySec: -1.0, cadenceSec, difficulty,
                        $"AirStrike {strike._id} (pkg={tag.PackageId}): early push (airborne={airborneStrikers}, fuel={constrainedFuelKg:0}/{constrainedReqFuelKg:0}kg)");
                    AirOpsPlugin.Log?.LogInfo(
                        $"[AirOps] AirStrike {strike._id} (pkg={tag.PackageId}): forcing early push with {airborneStrikers} airborne aircraft.");
                    return airborneStrikers > 0 ? AirOpsAssembleDecision.ProceedToDepart : AirOpsAssembleDecision.Wait;
                }

                case AirOpsMarshalAction.PushOnSchedule:
                {
                    if (!allAirborneAssembled)
                        return AirOpsAssembleDecision.Wait;
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.PackageTot, "MARSHAL_PUSH_ON_SCHEDULE",
                        actualLatencySec: -1.0, cadenceSec, difficulty,
                        $"AirStrike {strike._id} (pkg={tag.PackageId}): pushing on schedule (push={tag.ScheduledPushTimeSec:0}s, tot={tag.LockedTotSec:0}s)");
                    return AirOpsAssembleDecision.ProceedToDepart;
                }

                default:
                {
                    if (allAirborneAssembled &&
                        (!_lastMarshalHoldLogTime.TryGetValue(strike._id, out double lastLog) || (now - lastLog) >= 60.0))
                    {
                        _lastMarshalHoldLogTime[strike._id] = now;
                        AirOpsPlugin.Log?.LogInfo(
                            $"[AirOps] AirStrike {strike._id} (pkg={tag.PackageId}): holding marshal stack until push {tag.ScheduledPushTimeSec:0}s (now={now:0}s, fuel={constrainedFuelKg:0}/{constrainedReqFuelKg:0}kg).");
                    }
                    return AirOpsAssembleDecision.Wait;
                }
            }
        }

        // -----------------------------------------------------------------
        // Hook 6: Transition.onUpdate — outbound RefuelTask + TOT sample (5 s)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Transition), nameof(Transition.onUpdate))]
        [HarmonyPostfix]
        private static void TransitionOnUpdatePostfix(Transition __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == Globals._playerTaskforce || !AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            if (tag == null)
                return;

            // Keep transition open while an outbound refuel leg is actively executing (checked every tick
            // so vanilla's GetNumberOfWaypoints() < 1 check cannot prematurely enter attack states).
            bool refuelTrackActive = _outboundRefuelTracks.ContainsKey(strike._id);
            if (tag.NeedsOutboundRefuelLeg && !tag.OutboundRefuelCompleted && refuelTrackActive)
                __instance.IsFinished = false;

            if (_lastTransitionCheck.TryGetValue(strike._id, out double lastCheck) && (now - lastCheck) < TransitionCheckIntervalSec)
            {
                if (__instance.IsFinished)
                    HandleTransitionArrival(strike, tag, now);
                return;
            }
            _lastTransitionCheck[strike._id] = now;

            if (tag.NeedsOutboundRefuelLeg && !tag.OutboundRefuelCompleted)
            {
                bool keepHoldingTransition = ProcessOutboundRefuelLeg(strike, tag, now);
                if (keepHoldingTransition)
                {
                    __instance.IsFinished = false;
                    return;
                }
                // After restoring transition route, avoid jumping to attack on the exact same tick.
                __instance.IsFinished = false;
                return;
            }

            if (__instance.IsFinished)
                HandleTransitionArrival(strike, tag, now);
        }

        // -----------------------------------------------------------------
        // Shared helpers for MultiShipLaunchPatch (zero-GC)
        // -----------------------------------------------------------------
        internal static bool IsEnemyAirThreatPlausible(AirStrike strike)
        {
            if (strike == null)
                return false;

            if (strike._initialTargets != null)
            {
                for (int i = 0; i < strike._initialTargets.Count; i++)
                {
                    ObjectBase t = strike._initialTargets[i];
                    if (t == null)
                        continue;
                    if (t.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                        t.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                        t.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                        t.HasRole(ObjectBaseParameters.UnitRoles.Airfield) ||
                        (t.HasRole(ObjectBaseParameters.UnitRoles.Landing) && t._obp?._flightDeck != null))
                    {
                        return true;
                    }
                }
            }

            PlottingTable table = strike._ownTaskforce?.PlottingTable;
            if (table?.LocalVehicles == null)
                return false;

            Vector3 tgtPos = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            float maxSearchUnity = Mathf.Max(strike._airstrikeRadius, 180f * AirOpsReachMath.UnityPerNmi);
            float maxSearchSq = maxSearchUnity * maxSearchUnity;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle v = kv.Value;
                if (c == null || c.IsDestroyed || v == null || (!v.HasLiveTrack && v.IsDormant.Value) || !v.KnownUnityPosition.HasValue ||
                    c._taskforce == null || strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                {
                    continue;
                }

                if ((v.KnownUnityPosition.Value - tgtPos).sqrMagnitude > maxSearchSq)
                    continue;

                if (c is Aircraft ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.Airfield) ||
                    (c.HasRole(ObjectBaseParameters.UnitRoles.Landing) && c._obp?._flightDeck != null))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Orders pending tasks on a deck as Intercept > Tanker > Jam > SEAD > MainStrike > Escort.
        /// FlightDeck.handleFlightDeckTasks moves each item in _flightDeckTasksToPrioritise to index 0
        /// sequentially, so items are queued in reverse priority order.
        /// </summary>
        internal static void EnqueueDeckPriorityOrder(FlightDeck deck)
        {
            if (deck?.FlightDeckTasks == null || deck.FlightDeckTasks.Count < 2)
                return;

            _scratchPriorityEntries.Clear();
            bool hasOutOfOrder = false;
            int prevRank = -1;

            for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
            {
                FlightDeckTask task = deck.FlightDeckTasks[i];
                int rank = GetTaskPriorityRank(task);
                if (rank < 0)
                    continue;

                if (rank < prevRank)
                    hasOutOfOrder = true;
                prevRank = rank;

                _scratchPriorityEntries.Add(new PriorityEntry
                {
                    Task = task,
                    PriorityRank = rank,
                    OriginalIndex = i
                });
            }

            if (!hasOutOfOrder || _scratchPriorityEntries.Count < 2)
            {
                _scratchPriorityEntries.Clear();
                return;
            }

            // Insertion sort ascending by (PriorityRank, OriginalIndex) with zero allocations.
            for (int i = 1; i < _scratchPriorityEntries.Count; i++)
            {
                PriorityEntry cur = _scratchPriorityEntries[i];
                int j = i - 1;
                while (j >= 0 &&
                       (_scratchPriorityEntries[j].PriorityRank > cur.PriorityRank ||
                        (_scratchPriorityEntries[j].PriorityRank == cur.PriorityRank &&
                         _scratchPriorityEntries[j].OriginalIndex > cur.OriginalIndex)))
                {
                    _scratchPriorityEntries[j + 1] = _scratchPriorityEntries[j];
                    j--;
                }
                _scratchPriorityEntries[j + 1] = cur;
            }

            // Push in reverse order so the highest-priority task (lowest rank) ends up at index 0.
            for (int i = _scratchPriorityEntries.Count - 1; i >= 0; i--)
            {
                FlightDeckTask t = _scratchPriorityEntries[i].Task;
                if (!deck._flightDeckTasksToPrioritise.Contains(t))
                    deck._flightDeckTasksToPrioritise.Add(t);
            }
            _scratchPriorityEntries.Clear();
        }

        // -----------------------------------------------------------------
        // Private helpers (zero-GC)
        // -----------------------------------------------------------------
        private static int GetTaskPriorityRank(FlightDeckTask task)
        {
            if (!(task is PendingLaunchTask plt) || plt._ltp == null)
                return -1;

            switch (plt._ltp._missionType)
            {
                case FlightDeckTask.MissionType.Intercept:
                    return 0;
                case FlightDeckTask.MissionType.Jamming:
                    return 2;
                case FlightDeckTask.MissionType.SEAD:
                    return 3;
                case FlightDeckTask.MissionType.BombStrike:
                case FlightDeckTask.MissionType.MissileAttack:
                    return 4;
                case FlightDeckTask.MissionType.CAP:
                    return plt._ltp._airStrike != null ? 5 : -1;
                case FlightDeckTask.MissionType.None:
                    if (plt.VehicleType != null && plt._loadoutIndex >= 0 &&
                        plt.VehicleType.Loadouts != null && plt._loadoutIndex < plt.VehicleType.Loadouts.Count)
                    {
                        Loadout ld = plt.VehicleType.Loadouts[plt._loadoutIndex];
                        if (ld != null && AerialRefuelingCapability.ForAircraft(plt.VehicleType._fileName, ld.Name).CanTank)
                            return 1;
                    }
                    return -1;
                default:
                    return -1;
            }
        }

        private static int GetElementKindRank(AirOpsPackageElementKind kind)
        {
            return (int)kind;
        }

        private static void InspectNavalTargets(AirStrike strike, out int vesselCount, out bool hasCarrierOrCapital)
        {
            vesselCount = 0;
            hasCarrierOrCapital = false;
            List<ObjectBase> list = (strike._currentTargets != null && strike._currentTargets.Count > 0)
                ? strike._currentTargets
                : strike._initialTargets;
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Vessel v) || v.IsDestroyed)
                    continue;

                vesselCount++;
                if (v.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                    v.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                    v.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                    (v.VP != null && v.VP._displacement >= 9000f))
                {
                    hasCarrierOrCapital = true;
                }
            }
        }

        private static int CountAvailableMissileAircraftForStrike(AirStrike strike, AirOpsStrikeTag tag)
        {
            if (strike?._participatingAirBases == null || strike._airstrikeLoadoutsPool == null)
                return 0;

            int seadReserveBudget = tag != null && tag.PlannedSamTier >= AirOpsSamThreatTier.MediumAreaSam
                ? (tag.RequestedSeadAircraft > 0 ? Math.Min(4, tag.RequestedSeadAircraft) : 2)
                : 0;

            int total = 0;
            for (int b = 0; b < strike._participatingAirBases.Count; b++)
            {
                ObjectBase ab = strike._participatingAirBases[b];
                FlightDeck deck = ab?._obp?._flightDeck;
                if (deck?._vehiclesOnBoard == null)
                    continue;

                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    {
                        continue;
                    }

                    bool hasPoolLoadout = false;
                    bool alsoSuppliesSead = false;
                    int bestAvail = 0;
                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1)
                            continue;
                        if (ld._loadoutCapabilities._hasARM)
                            alsoSuppliesSead = true;
                        for (int p = 0; p < strike._airstrikeLoadoutsPool.Count; p++)
                        {
                            if (string.Equals(ld.Name, strike._airstrikeLoadoutsPool[p], StringComparison.OrdinalIgnoreCase))
                            {
                                hasPoolLoadout = true;
                                if (ld.Available.Value > bestAvail)
                                    bestAvail = ld.Available.Value;
                                break;
                            }
                        }
                    }

                    if (!hasPoolLoadout)
                        continue;

                    int count = Math.Min(vtob.Numbers, bestAvail);
                    if (alsoSuppliesSead && seadReserveBudget > 0)
                    {
                        int reserve = Math.Min(seadReserveBudget, Math.Max(0, count - 4));
                        count -= reserve;
                        seadReserveBudget -= reserve;
                    }
                    total += count;
                }
            }
            return total;
        }

        private static void AggregateDeckThroughput(
            List<ObjectBase> bases,
            out int groundCrews,
            out int launchPoints,
            out int elevators)
        {
            groundCrews = 0;
            launchPoints = 0;
            elevators = 0;
            if (bases != null)
            {
                for (int i = 0; i < bases.Count; i++)
                {
                    FlightDeck deck = bases[i]?._obp?._flightDeck;
                    if (deck == null || bases[i].IsDestroyed)
                        continue;
                    groundCrews += Math.Max(1, deck.GroundCrewCount);
                    launchPoints += Math.Max(1, deck._launchPoints != null ? deck._launchPoints.Count : 1);
                    elevators += Math.Max(1, deck._elevators != null ? deck._elevators.Count : 1);
                }
            }
            if (groundCrews < 1) groundCrews = 1;
            if (launchPoints < 1) launchPoints = 1;
            if (elevators < 1) elevators = 1;
        }

        private static void CollectPackageBases(AirStrike leadStrike, AtoPackageState pkg, List<ObjectBase> output)
        {
            output.Clear();
            _scratchSeenBaseUids.Clear();
            AppendUniqueBases(leadStrike._participatingAirBases, output);
            if (pkg != null)
            {
                for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
                {
                    if (AirOpsRuntimeState.TryGetStrikeById(pkg.MainWingStrikeIds[i], out AirStrike sibling) && sibling != null)
                        AppendUniqueBases(sibling._participatingAirBases, output);
                }
            }
            _scratchSeenBaseUids.Clear();
        }

        private static void AppendUniqueBases(List<ObjectBase> source, List<ObjectBase> output)
        {
            if (source == null)
                return;
            for (int i = 0; i < source.Count; i++)
            {
                ObjectBase b = source[i];
                if (b == null || b.IsDestroyed || b._obp?._flightDeck == null)
                    continue;
                if (_scratchSeenBaseUids.Add(b.UniqueID))
                    output.Add(b);
            }
        }

        private static readonly List<string> _scratchSupportLoadoutNames = new List<string>(8);
        private static readonly List<float> _scratchSupportLoadoutRanges = new List<float>(8);

        private static void InjectCapabilityLoadoutsIntoPool(AirStrike strike, bool isSead)
        {
            if (strike?._participatingAirBases == null || strike._airstrikeLoadoutsPool == null)
                return;

            AirOpsFuelAndReachHelper.CollectSupportLoadoutNames(
                strike._participatingAirBases, isSead,
                strike._allowLarge, strike._allowSmall, strike._allowVeryLarge,
                _scratchSupportLoadoutNames, _scratchSupportLoadoutRanges);

            if (_scratchSupportLoadoutNames.Count > 0)
            {
                strike._airstrikeLoadoutsPool.Clear();
                bool hasDedicatedJam = !isSead && _scratchSupportLoadoutRanges[0] >= 100f;
                for (int i = 0; i < _scratchSupportLoadoutNames.Count; i++)
                {
                    if (hasDedicatedJam && _scratchSupportLoadoutRanges[i] < 100f)
                        break;
                    strike._airstrikeLoadoutsPool.Add(_scratchSupportLoadoutNames[i]);
                }
            }

            _scratchSupportLoadoutNames.Clear();
            _scratchSupportLoadoutRanges.Clear();
        }

        private static int CountAvailableSupportCapabilityAcrossBases(List<ObjectBase> bases, AirStrike strike, bool isSead)
        {
            int total = 0;
            for (int i = 0; i < bases.Count; i++)
            {
                total += AirOpsFuelAndReachHelper.CountAvailableSupportCapabilityOnBase(
                    bases[i], isSead, strike._allowLarge, strike._allowSmall, strike._allowVeryLarge);
            }
            return total;
        }

        private static bool PackageHasSupportType(AtoPackageState pkg, AirStrike leadStrike, AirStrike.Type type)
        {
            if (leadStrike._supportingAirstrikes != null)
            {
                for (int i = 0; i < leadStrike._supportingAirstrikes.Count; i++)
                {
                    AirStrike s = leadStrike._supportingAirstrikes[i];
                    if (s != null && !s._isFinished && s._type == type)
                        return true;
                }
            }
            if (pkg != null)
            {
                for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
                {
                    if (AirOpsRuntimeState.TryGetStrikeById(pkg.SupportStrikeIds[i], out AirStrike s) &&
                        s != null && !s._isFinished && s._type == type)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool HasHighValueNavalTarget(AirStrike strike)
        {
            if (strike._initialTargets == null)
                return false;
            for (int i = 0; i < strike._initialTargets.Count; i++)
            {
                ObjectBase t = strike._initialTargets[i];
                if (t is Vessel &&
                    (t.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                     t.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                     t.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                     t.HasRole(ObjectBaseParameters.UnitRoles.AAW) ||
                     t.HasRole(ObjectBaseParameters.UnitRoles.SAM)))
                {
                    return true;
                }
            }
            return false;
        }

        private static void SpawnPackageSupportStrike(
            AirStrike leadStrike,
            AtoPackageState pkg,
            AirOpsStrikeTag leadTag,
            List<ObjectBase> packageBases,
            AirStrike.Type type,
            AirOpsPackageElementKind elementKind,
            int desiredCount,
            AirOpsSamThreatTier tier,
            double lockedTotSec,
            float timingsMult,
            double now,
            string actorName,
            float cadenceSec,
            int difficulty)
        {
            // Prefer closer / same-side bases that match the supported main striker's approach axis
            // so Jam/SEAD launch alongside the strikers they screen instead of draining a distant
            // opposite-side airbase (e.g. Ko-45E EW NE ahead of Tu-16P SW on 01B).
            GeoPosition targetGeo = leadStrike._targetGeoPos;
            bool hasPreferredBearing = false;
            float preferredTargetToStrikerBearing = 0f;
            if (elementKind == AirOpsPackageElementKind.Jam || elementKind == AirOpsPackageElementKind.Sead)
            {
                hasPreferredBearing = TryFindClosestMainWingBearing(pkg, leadStrike, targetGeo, out preferredTargetToStrikerBearing);
                SortPackageBasesForSupport(packageBases, targetGeo, preferredTargetToStrikerBearing, hasPreferredBearing);
            }

            ObjectBase refBase = packageBases[0];
            float distNm = (float)refBase._geoPosition.GetDistance(leadStrike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            if (!float.IsFinite(distNm) || distNm <= 0f || distNm > 3000f || leadStrike._targetGeoPos.IsInvalid())
            {
                PlottingTable table = leadStrike._ownTaskforce?.PlottingTable;
                if (table?.LocalVehicles != null && leadStrike._initialTargets != null && leadStrike._initialTargets.Count > 0)
                {
                    ObjectBase tgt0 = leadStrike._initialTargets[0];
                    if (tgt0 != null && table.LocalVehicles.TryGetValue(tgt0, out Vehicle trk) && trk?.KnownUnityPosition.HasValue == true)
                    {
                        distNm = Vector3.Distance(refBase.transform.position, trk.KnownUnityPosition.Value) * AirOpsReachMath.NmiPerUnity;
                        leadStrike._targetGeoPos = Utils.worldPositionFromUnityToLongLat(trk.KnownUnityPosition.Value, Globals._currentCenterTile);
                    }
                }
            }
            if (!float.IsFinite(distNm) || distNm < 0f || distNm > 3000f)
                distNm = 200f;
            float standoffNm = elementKind == AirOpsPackageElementKind.Jam ? 40f : 35f;
            float seadCruiseKt = DefaultCruiseSpeedKt;
            float seadArmSpeedKt = DefaultArmSpeedKt;
            float seadSpotSecOverride = 0f;
            if (elementKind == AirOpsPackageElementKind.Sead)
            {
                EstimateBestSupportProfile(
                    packageBases, refBase, strikeType: "SEAD", timingsMult,
                    out float foundStandoffNm, out float foundArmSpeedKt, out float foundCruiseKt, out float foundSpotSec);
                if (foundStandoffNm > 0f)
                    standoffNm = foundStandoffNm;
                if (foundArmSpeedKt > 50f)
                    seadArmSpeedKt = foundArmSpeedKt;
                if (foundCruiseKt > 50f)
                    seadCruiseKt = foundCruiseKt;
                if (foundSpotSec > 0f)
                    seadSpotSecOverride = foundSpotSec;
            }
            else if (elementKind == AirOpsPackageElementKind.Jam)
            {
                EstimateBestSupportProfile(
                    packageBases, refBase, strikeType: "EW", timingsMult,
                    out _, out _, out float foundJamCruiseKt, out float foundJamSpotSec);
                if (foundJamCruiseKt > 50f)
                    seadCruiseKt = foundJamCruiseKt;
                if (foundJamSpotSec > 0f)
                    seadSpotSecOverride = foundJamSpotSec;
            }
            float wepFlightSec = elementKind == AirOpsPackageElementKind.Sead
                ? (standoffNm / seadArmSpeedKt) * 3600f
                : 0f;
            bool requiresTanker = (pkg != null && pkg.ForwardTankerUid > 0) || leadTag.RequiresTanker;
            float outRefuelSec = requiresTanker ? 240f : 0f;
            float spotSec = seadSpotSecOverride > 0f
                ? seadSpotSecOverride
                : Mathf.Clamp(420f / AirOpsStrikePlanMath.SanitizeTimingsMultiplier(timingsMult), 120f, 1800f);

            AirOpsElementSchedule sched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
                lockedTotSec > 0.0 ? lockedTotSec : (now + 900.0),
                elementKind,
                Math.Max(0f, distNm - standoffNm),
                seadCruiseKt,
                wepFlightSec,
                outRefuelSec,
                spotSec);
            // If WaitForSupportStrike ran late and scheduled deck release is already in the past, push
            // the element to release immediately (and let the package hold slightly if needed) so SEAD
            // never trails behind MainStrike.
            double minPossibleRelease = now;
            if (sched.DeckReleaseTimeSec < minPossibleRelease)
            {
                double slipSec = minPossibleRelease - sched.DeckReleaseTimeSec;
                sched = new AirOpsElementSchedule(
                    sched.PushTimeSec + slipSec,
                    minPossibleRelease,
                    sched.ArrivalTimeSec + slipSec);
                if (elementKind == AirOpsPackageElementKind.Sead && pkg != null)
                {
                    double neededTot = sched.ArrivalTimeSec + AirOpsTotAndMarshalMath.SeadLeadBeforeTotSec;
                    if (neededTot > pkg.LockedTotSec && neededTot - pkg.LockedTotSec <= 600.0)
                    {
                        pkg.LockedTotSec = neededTot;
                        lockedTotSec = neededTot;
                        PropagateUpdatedPackageTot(pkg, neededTot);
                    }
                }
            }
            double maxHoldDeadlineSec = Math.Max(
                now + 600.0,
                sched.DeckReleaseTimeSec + AirOpsTotAndMarshalMath.MaxSupportWaitTimeoutSec);

            AirStrike sup = new AirStrike
            {
                _type = type,
                _airstrikeRadius = leadStrike._airstrikeRadius,
                _targetGeoPos = leadStrike._targetGeoPos,
                _airstrikeBearingOffset = leadStrike._airstrikeBearingOffset,
                _isSupportingAirstrike = true,
                _parentAirStrike = leadStrike,
                _allowPartial = true,
                _allowLarge = leadStrike._allowLarge,
                _allowSmall = leadStrike._allowSmall,
                _allowVeryLarge = leadStrike._allowVeryLarge,
                _skipReadyUp = false
            };

            for (int i = 0; i < packageBases.Count; i++)
                sup._participatingAirBases.Add(packageBases[i]);
            if (leadStrike._initialTargets != null)
            {
                for (int i = 0; i < leadStrike._initialTargets.Count; i++)
                {
                    ObjectBase tgt = leadStrike._initialTargets[i];
                    if (tgt != null && !tgt.IsDestroyed)
                        sup._initialTargets.Add(tgt);
                }
            }

            // Pre-assign all ATO metadata BEFORE init() so AssigningAircraft.onEnter sees them immediately.
            AirOpsRuntimeState.MarkAtoPlanned(
                sup, requiresTanker, $"pkg-support-{elementKind}", elementKind == AirOpsPackageElementKind.Sead ? desiredCount : 0);
            AirOpsStrikeTag supTag = AirOpsRuntimeState.GetOrCreateStrikeTag(sup);
            if (supTag != null)
            {
                supTag.PackageId = leadTag.PackageId;
                supTag.IsPackageLead = false;
                supTag.ElementKind = elementKind;
                supTag.AssignedBearingOffsetDeg = leadTag.AssignedBearingOffsetDeg;
                supTag.HasAssignedBearingOffset = leadTag.HasAssignedBearingOffset;
                supTag.LockedTotSec = lockedTotSec;
                supTag.ScheduledDeckReleaseSec = sched.DeckReleaseTimeSec;
                supTag.ScheduledPushTimeSec = sched.PushTimeSec;
                supTag.MaxHoldDeadlineSec = maxHoldDeadlineSec;
                supTag.PlannedSamTier = tier;
                supTag.RequestedJamAircraft = elementKind == AirOpsPackageElementKind.Jam ? desiredCount : 0;
                supTag.RequestedSeadAircraft = elementKind == AirOpsPackageElementKind.Sead ? desiredCount : 0;
                supTag.IsMultiAxisPackage = leadTag.IsMultiAxisPackage;
                supTag.AssignedTankerUid = pkg != null && pkg.ForwardTankerUid > 0 ? pkg.ForwardTankerUid : leadTag.AssignedTankerUid;
                supTag.NeedsOutboundRefuelLeg = requiresTanker;
                supTag.PlannedWeaponFlightSec = wepFlightSec;
                supTag.PlannedStandoffNm = standoffNm;
                supTag.PlannedCruiseSpeedKt = seadCruiseKt;
            }

            leadStrike._supportingAirstrikes.Add(sup);
            leadStrike._ownTaskforce._airStrikes.Add(sup);
            sup.init();

            if (pkg != null)
                AirOpsRuntimeState.AttachStrikeToPackage(pkg, sup, elementKind, isPackageLead: false);
            if (requiresTanker)
                AirOpsAtoCoordinator.EnableTankerRelianceOnStrike(sup);

            AiEfficiencyTelemetry.RecordOperationalDecision(
                leadStrike._ownTaskforce, actorName, AiDecisionDomain.PackageTot, "PACKAGE_SUPPORT_SPAWN",
                actualLatencySec: -1.0, cadenceSec, difficulty,
                $"Pkg #{leadTag.PackageId} spawned {elementKind} ({desiredCount} ac across {packageBases.Count} base(s), rel={sched.DeckReleaseTimeSec:0}s, push={sched.PushTimeSec:0}s)");
            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] Pkg #{leadTag.PackageId}: spawned shared {elementKind} AirStrike {sup._id} ({desiredCount} ac across {packageBases.Count} base(s)).");
        }

        private static void ReleaseOrphanedHeldTasks(IList<FlightDeckTask> tasks, double now)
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

                // Keep held tasks belonging to finished/retreating/tail-aborted strikes tracked so the barrier
                // loop immediately below aborts them cleanly once drained from _flightDeckTasksToAdd.
                if (AirOpsRuntimeState.HasValidStrikeId(strike) &&
                    AirOpsRuntimeState.HasDeckHeldTasks(strike._id) &&
                    (strike._isFinished || strike._retreating || _abortedTailStrikeIds.Contains(strike._id)))
                {
                    continue;
                }

                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                bool stale = tag == null || tag.PackageId <= 0 || tag.MaxHoldDeadlineSec <= 0.0 ||
                             tag.DeckReleased || strike._isFinished || strike._retreating ||
                             now >= tag.MaxHoldDeadlineSec;
                if (stale)
                {
                    plt.launchAllowed = true;
                    if (tag != null)
                        tag.DeckReleased = true;
                    AirOpsPlugin.Log?.LogInfo(
                        $"[AirOps] Barrier safety released orphaned PendingLaunchTask {plt._uid} (strike={strike._id}).");
                }
            }
        }

        private static bool HasUrgentRecoveryPending(FlightDeck deck)
        {
            if (deck == null)
                return false;

            if (IsAnyAircraftUrgentLowFuel(deck._landingQueue))
                return true;
            if (IsAnyAircraftUrgentLowFuel(deck._holdingQueue))
                return true;

            if (deck.FlightDeckTasks != null)
            {
                for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
                {
                    FlightDeckTask task = deck.FlightDeckTasks[i];
                    if ((task is RecoveryTask || task is ReturnTask) && task.Vehicle is Aircraft ac && IsAircraftUrgentLowFuel(ac))
                        return true;
                }
            }
            return false;
        }

        private static bool IsAnyAircraftUrgentLowFuel(IList<ObjectBase> list)
        {
            if (list == null)
                return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is Aircraft ac && IsAircraftUrgentLowFuel(ac))
                    return true;
            }
            return false;
        }

        private static bool IsAircraftUrgentLowFuel(Aircraft ac)
        {
            if (ac == null || ac.IsDestroyed || ac._unlimitedFuel)
                return false;
            if (ac.StateMachine?.CurrentState is BingoFuel)
                return true;
            if (ac.Ap != null && ac.UsableFuelKg <= Math.Max(MinUrgentLowFuelKg, ac.ReserveFuelKg * UrgentLowFuelReserveFactor))
                return true;
            return false;
        }

        private static bool AreAllTasksAtAwaitSpawn(
            List<PendingLaunchTask> tasks,
            FlightDeck deck,
            out int deckTaskCount,
            out bool anyAtAwaitSpawnOnDeck,
            out bool anyInReadyUpOnDeck)
        {
            deckTaskCount = 0;
            anyAtAwaitSpawnOnDeck = false;
            anyInReadyUpOnDeck = false;
            if (tasks == null || tasks.Count == 0 || deck == null)
                return false;

            bool allReady = true;
            for (int i = 0; i < tasks.Count; i++)
            {
                PendingLaunchTask plt = tasks[i];
                if (plt == null || !ReferenceEquals(plt._flightDeck, deck))
                    continue;

                deckTaskCount++;
                IState state = plt._stateMachine?.CurrentState;
                if (state is HandleAwaitSpawnTask)
                    anyAtAwaitSpawnOnDeck = true;
                else
                {
                    allReady = false;
                    if (state is HandleReadyUpTask)
                        anyInReadyUpOnDeck = true;
                }
            }
            return deckTaskCount > 0 && allReady;
        }

        private static bool EvaluateTargetClusterInvalidOrOutOfRange(
            AirStrike strike,
            AtoPackageState pkg,
            ObjectBase airbase,
            List<PendingLaunchTask> tasks,
            out bool hasRefreshedGeo,
            out GeoPosition refreshedGeo)
        {
            hasRefreshedGeo = false;
            refreshedGeo = strike._targetGeoPos;

            PlottingTable table = strike._ownTaskforce?.PlottingTable;
            if (table?.LocalVehicles == null)
                return true;

            bool hasClusterRef = (pkg != null && pkg.TargetClusterUids.Count > 0) ||
                                 (strike._initialTargets != null && strike._initialTargets.Count > 0);
            if (!hasClusterRef)
                return true;

            bool anyAliveTracked = false;
            float closestDistNm = float.MaxValue;
            float closestLiveDistNm = float.MaxValue;
            Vector3 bestPos = Vector3.zero;
            Vector3 basePos = airbase != null ? airbase.transform.position : Vector3.zero;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null)
                    continue;

                bool inCluster = (pkg != null && ListContainsInt(pkg.TargetClusterUids, candidate.UniqueID)) ||
                                 (strike._initialTargets != null && strike._initialTargets.Contains(candidate));
                if (!inCluster)
                    continue;

                // Dormant tracks are temporarily out of sensor contact (e.g., target entered EMCON or
                // recon turned away), NOT confirmed sunk. Keep the held strike alive and only refresh
                // _targetGeoPos from live (non-dormant) tracks.
                anyAliveTracked = true;
                if (track.KnownUnityPosition.HasValue)
                {
                    Vector3 pos = track.KnownUnityPosition.Value;
                    float distNm = Vector3.Distance(basePos, pos) * AirOpsReachMath.NmiPerUnity;
                    if (distNm < closestDistNm)
                        closestDistNm = distNm;
                    if (!track.IsDormant.Value && distNm < closestLiveDistNm)
                    {
                        closestLiveDistNm = distNm;
                        bestPos = pos;
                        hasRefreshedGeo = true;
                    }
                }
            }

            if (!anyAliveTracked)
                return true;

            if (hasRefreshedGeo)
                refreshedGeo = Utils.worldPositionFromUnityToLongLat(bestPos, Globals._currentCenterTile);

            // Reach check against the held element's own strike loadout profile (never an escort AAM task).
            if (closestDistNm < float.MaxValue && airbase != null && tasks != null && tasks.Count > 0)
            {
                PendingLaunchTask sample = null;
                FlightDeck airbaseDeck = airbase._obp?._flightDeck;
                for (int t = 0; t < tasks.Count; t++)
                {
                    PendingLaunchTask candidateTask = tasks[t];
                    if (candidateTask?._ltp != null && candidateTask._ltp._missionType != FlightDeckTask.MissionType.CAP &&
                        (airbaseDeck == null || ReferenceEquals(candidateTask._flightDeck, airbaseDeck)))
                    {
                        sample = candidateTask;
                        break;
                    }
                }
                if (sample == null && strike._type != AirStrike.Type.None)
                    return false;

                if (sample?.VehicleType != null && sample.VehicleType.Loadouts != null &&
                    sample._loadoutIndex >= 0 && sample._loadoutIndex < sample.VehicleType.Loadouts.Count)
                {
                    Loadout ld = sample.VehicleType.Loadouts[sample._loadoutIndex];
                    if (AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(airbase, sample.VehicleType, ld, out LoadoutReachProfile prof))
                    {
                        float standoffNm = strike._type == AirStrike.Type.Missile
                            ? prof.MaxStandoffWeaponNm
                            : (strike._type == AirStrike.Type.SEAD ? prof.MaxArmRangeNm : (strike._type == AirStrike.Type.Jam ? 40f : 0f));
                        float usableNm = AirOpsReachMath.ComputeUsableCombatRadiusNm(prof.OrganicCombatRadiusNm);
                        float maxReachNm = (prof.CanReceiveRefuel && AirOpsAtoCoordinator.HasActiveOrPendingTanker(strike._ownTaskforce, airbase._obp?._flightDeck)
                            ? Math.Max(usableNm, prof.OneWayOrganicReachNm)
                            : usableNm) + standoffNm;
                        if (maxReachNm > 0f && closestDistNm > maxReachNm * ReachAbortBufferMultiplier)
                            return true;
                    }
                }
            }

            return false;
        }

        private static void ReleaseTasksForStrikeOnDeck(int strikeId, FlightDeck deck, AirOpsStrikeTag tag)
        {
            if (!AirOpsRuntimeState.TryGetDeckHeldTasks(strikeId, out List<PendingLaunchTask> tasks))
            {
                if (deck?._baseObject != null)
                    AirOpsRuntimeState.RemoveHeldStrikeIdForAirbase(deck._baseObject.UniqueID, strikeId);
                return;
            }

            bool anyOtherDeckRemaining = false;
            for (int i = tasks.Count - 1; i >= 0; i--)
            {
                PendingLaunchTask plt = tasks[i];
                if (plt == null)
                {
                    tasks.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(plt._flightDeck, deck))
                {
                    plt.launchAllowed = true;
                    tasks.RemoveAt(i);
                }
                else
                {
                    anyOtherDeckRemaining = true;
                }
            }

            if (!anyOtherDeckRemaining)
            {
                if (tag != null)
                    tag.DeckReleased = true;
                AirOpsRuntimeState.ReleaseDeckHeldTasks(strikeId);
            }
            else if (deck?._baseObject != null)
            {
                AirOpsRuntimeState.RemoveHeldStrikeIdForAirbase(deck._baseObject.UniqueID, strikeId);
            }
        }

        private static void MarkPackageSupportFailedIfNeeded(AirStrike abortedStrike, AirOpsStrikeTag abortedTag, AtoPackageState pkg)
        {
            if (pkg == null || abortedTag == null)
                return;
            if (abortedTag.ElementKind != AirOpsPackageElementKind.Sead && abortedTag.ElementKind != AirOpsPackageElementKind.Jam)
                return;

            // Check whether another active support strike of the same kind still survives.
            for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
            {
                int sid = pkg.SupportStrikeIds[i];
                if (sid == abortedStrike._id)
                    continue;
                if (AirOpsRuntimeState.TryGetStrikeById(sid, out AirStrike other) &&
                    other != null && !other._isFinished && !other._retreating && other._type == abortedStrike._type)
                {
                    return;
                }
            }

            for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
            {
                if (AirOpsRuntimeState.TryGetStrikeById(pkg.MainWingStrikeIds[i], out AirStrike main) && main != null)
                {
                    AirOpsStrikeTag mainTag = AirOpsRuntimeState.GetOrCreateStrikeTag(main);
                    if (mainTag != null)
                        mainTag.RequiredSupportFailed = true;
                }
            }
        }

        internal static bool HasRequiredPackageSupportFailed(AirStrike strike, AirOpsStrikeTag tag, AtoPackageState pkg)
        {
            if (pkg == null || pkg.SamTier < AirOpsSamThreatTier.MediumAreaSam)
                return false;
            if (strike._type == AirStrike.Type.SEAD || strike._type == AirStrike.Type.Jam)
                return false;

            bool hadSead = false;
            bool seadAliveOrPending = false;
            bool hadJam = false;
            bool jamAliveOrPending = false;

            for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
            {
                int sid = pkg.SupportStrikeIds[i];
                if (!AirOpsRuntimeState.TryGetStrikeById(sid, out AirStrike sup) || sup == null)
                    continue;

                bool alive = !sup._isFinished && !sup._retreating;
                if (sup._type == AirStrike.Type.SEAD)
                {
                    hadSead = true;
                    if (alive)
                        seadAliveOrPending = true;
                }
                else if (sup._type == AirStrike.Type.Jam)
                {
                    hadJam = true;
                    if (alive)
                        jamAliveOrPending = true;
                }
            }

            return (hadSead && !seadAliveOrPending) || (hadJam && !jamAliveOrPending);
        }

        private static int CountLiveAirborneAttackAircraft(
            AirStrike strike,
            out float constrainedFuelKg,
            out float constrainedReqFuelKg)
        {
            constrainedFuelKg = 0f;
            constrainedReqFuelKg = 0f;
            if (strike._attackAircraft == null)
                return 0;

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            float standoffNm = strike._transitionEndFromTargetNM > 0f ? strike._transitionEndFromTargetNM : 0f;
            ObjectBase fallbackHome = strike._participatingAirBases != null && strike._participatingAirBases.Count > 0
                ? strike._participatingAirBases[0]
                : null;
            Aircraft availableTanker = (tag != null && tag.NeedsOutboundRefuelLeg)
                ? FindAssignedOrBestTanker(strike, tag, receiverEq: null)
                : null;

            int count = 0;
            float worstMargin = float.MaxValue;
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase obj = strike._attackAircraft[i];
                if (obj == null || obj.IsDestroyed)
                    continue;

                count++;
                float curFuel;
                float reqFuel;
                if (obj is Helicopter helo && helo._hp != null)
                {
                    curFuel = helo._hp._currentFuelMass;
                    float distToTargetNm = (float)helo._geoPosition.GetDistance(strike._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                    float roundTripKm = Mathf.Max(0f, distToTargetNm * 2f) * AirOpsReachMath.NmiToKm;
                    reqFuel = helo._hp._rotorPerf.ReserveFuelKg + AirOpsFuelAndReachHelper.EstimateHeloFuelForDistanceKg(helo, roundTripKm);
                }
                else if (obj is Aircraft ac && ac.Ap != null)
                {
                    curFuel = ac.Ap._currentFuelMass;
                    reqFuel = EstimateDepartureFuelRequiredKg(ac, strike, tag, standoffNm, fallbackHome, availableTanker);
                }
                else
                {
                    continue;
                }
                float margin = reqFuel > 0f ? (curFuel - reqFuel) / reqFuel : float.MaxValue;
                if (margin < worstMargin)
                {
                    worstMargin = margin;
                    constrainedFuelKg = curFuel;
                    constrainedReqFuelKg = reqFuel;
                }
            }
            return count;
        }

        private static float EstimateDepartureFuelRequiredKg(
            Aircraft ac,
            AirStrike strike,
            AirOpsStrikeTag tag,
            float standoffNm,
            ObjectBase fallbackHome,
            Aircraft availableTanker)
        {
            float reserveKg = ac.ReserveFuelKg;
            if (availableTanker != null && tag != null && tag.NeedsOutboundRefuelLeg)
            {
                float toTankerKm = AerialRefuelPlanning.Km(ac._geoPosition, availableTanker._geoPosition);
                return AirOpsFuelAndReachHelper.EstimateFuelForDistanceAtPlannedCruiseKg(ac, toTankerKm) + reserveKg;
            }

            float distToTargetKm = AerialRefuelPlanning.Km(ac._geoPosition, strike._targetGeoPos);
            float releaseOffsetKm = standoffNm * AirOpsReachMath.NmiToKm;
            float outboundKm = Math.Max(0f, distToTargetKm - releaseOffsetKm);

            ObjectBase home = ac._homeBase ?? fallbackHome;
            float returnKm = home != null ? AerialRefuelPlanning.Km(strike._targetGeoPos, home._geoPosition) : outboundKm;
            returnKm = Math.Max(0f, returnKm - releaseOffsetKm);

            return EstimateProfileAwareStrikeFuelKg(ac, strike, outboundKm, returnKm, standoffNm) + reserveKg;
        }

        private static AirOpsStrikeKind ToMarshalStrikeKind(AirStrike.Type type)
        {
            switch (type)
            {
                case AirStrike.Type.Missile:
                    return AirOpsStrikeKind.Missile;
                case AirStrike.Type.SEAD:
                    return AirOpsStrikeKind.Sead;
                case AirStrike.Type.Jam:
                    return AirOpsStrikeKind.Sead;
                default:
                    return AirOpsStrikeKind.Bomb;
            }
        }

        private static void AbortDeckTailTasksForStrike(AirStrike strike)
        {
            if (strike == null || !AirOpsRuntimeState.HasValidStrikeId(strike))
                return;

            // Mark tail as aborted before calling AbortDeckHeldTasks so any tasks still retained in
            // _flightDeckTasksToAdd are aborted once drained instead of being released by the barrier.
            _abortedTailStrikeIds.Add(strike._id);

            if (AirOpsRuntimeState.TryGetDeckHeldTasks(strike._id, out List<PendingLaunchTask> tasks))
                DecrementStrikeCountersForActiveHeldTasks(strike, tasks);

            AirOpsRuntimeState.AbortDeckHeldTasks(strike._id, null);

            if (!AirOpsRuntimeState.HasDeckHeldTasks(strike._id))
                _abortedTailStrikeIds.Remove(strike._id);
        }

        private static void DecrementStrikeCountersForActiveHeldTasks(
            AirStrike strike,
            List<PendingLaunchTask> tasks,
            FlightDeck onlyDeck = null)
        {
            if (strike == null || tasks == null)
                return;

            for (int i = 0; i < tasks.Count; i++)
            {
                PendingLaunchTask plt = tasks[i];
                if (plt == null || plt.launchAllowed || plt._ltp == null)
                    continue;

                FlightDeck taskDeck = plt._flightDeck;
                if (taskDeck == null || (taskDeck._baseObject != null && taskDeck._baseObject.IsDestroyed))
                    continue;
                if (onlyDeck != null && !ReferenceEquals(taskDeck, onlyDeck))
                    continue;

                // Only decrement counters for tasks actually present in FlightDeckTasks (and not already
                // queued for removal), matching the exact tasks FlightDeck.abortLaunchTask cancels.
                if (!ContainsFlightDeckTask(taskDeck.FlightDeckTasks, plt) ||
                    ContainsFlightDeckTask(taskDeck._flightDeckTasksToRemove, plt))
                {
                    continue;
                }

                if (plt._ltp._missionType == FlightDeckTask.MissionType.CAP)
                    strike._escortFightersToLaunch = Math.Max(0, strike._escortFightersToLaunch - plt.LaunchCount);
                else
                    strike._attackAircraftToLaunch = Math.Max(0, strike._attackAircraftToLaunch - plt.LaunchCount);
            }
        }

        private static bool ContainsFlightDeckTask(IList<FlightDeckTask> list, PendingLaunchTask target)
        {
            if (list == null || target == null)
                return false;

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                    return true;
            }
            return false;
        }

        internal static void AbortMidTransitSupportFailure(
            AirStrike strike,
            AirOpsStrikeTag tag,
            AtoPackageState pkg,
            double now,
            float minClearanceNm,
            float maxWepRangeNm,
            float targetAreaSamNm)
        {
            if (strike == null)
                return;

            strike._retreating = true;
            strike._isFinished = true;
            strike.CancelUnlimitedFuel();
            OrderStrikeAircraftToRtb(strike);

            if (pkg != null)
                pkg.MarshalBailoutCount++;

            string actorName = strike._participatingAirBases != null && strike._participatingAirBases.Count > 0 && strike._participatingAirBases[0] != null
                ? (strike._participatingAirBases[0].DisplayNameShort ?? strike._participatingAirBases[0].name)
                : $"Strike_{strike._id}";
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty);
            string reason = $"AirStrike {strike._id} (pkg={tag?.PackageId ?? 0}): required SEAD/EW support failed mid-transit while outside SAM (clr={minClearanceNm:0.0}nm, wep={maxWepRangeNm:0.0}nm < sam={targetAreaSamNm:0.0}nm)";

            AiEfficiencyTelemetry.RecordOperationalDecision(
                strike._ownTaskforce, actorName, AiDecisionDomain.PackageTot,
                "TRANSIT_ABORT_SUPPORT_FAILED", actualLatencySec: -1.0, cadenceSec, Globals._currentDificulty, reason);
            AiEfficiencyTelemetry.RecordSortieOutcome(
                strike._ownTaskforce, viableLaunched: false, suicideScrubbed: false, bingoOrMarshalAbort: true, alert5Violation: false);
            AirOpsPlugin.Log?.LogInfo($"[AirOps] TRANSIT_ABORT_SUPPORT_FAILED: {reason}");
        }

        internal static void OrderStrikeAircraftToRtb(AirStrike strike)
        {
            ObjectBase fallbackHome = strike._participatingAirBases != null && strike._participatingAirBases.Count > 0
                ? strike._participatingAirBases[0]
                : null;
            OrderListToRtb(strike._attackAircraft, fallbackHome);
            OrderListToRtb(strike._escortFighters, fallbackHome);
        }

        private static void OrderListToRtb(List<ObjectBase> list, ObjectBase fallbackHome)
        {
            if (list == null)
                return;
            for (int i = 0; i < list.Count; i++)
            {
                ObjectBase obj = list[i];
                if (obj == null || obj.IsDestroyed || obj._playerCommandOverride)
                    continue;
                ObjectBase home = obj._homeBase ?? fallbackHome;
                if (home != null && !home.IsDestroyed)
                    obj.setOrder(Order.Type.ReturnToBase, home, displayOrderText: false);
            }
        }

        private static bool ProcessOutboundRefuelLeg(AirStrike strike, AirOpsStrikeTag tag, double now)
        {
            if (!_outboundRefuelTracks.TryGetValue(strike._id, out OutboundRefuelTrack track))
            {
                track = new OutboundRefuelTrack
                {
                    StartSec = now,
                    NearTankerStartSec = -1.0,
                    StartedAnyRefuel = false,
                    TankerUid = tag.AssignedTankerUid
                };
                _outboundRefuelTracks[strike._id] = track;
            }

            Aircraft tanker = FindAssignedOrBestTanker(strike, tag, GetPrimaryReceiverEquipment(strike));
            double elapsed = now - track.StartSec;

            if (tanker == null)
            {
                if (elapsed >= OutboundRefuelWaitTankerTimeoutSec || track.StartedAnyRefuel)
                {
                    CompleteOutboundRefuelLeg(strike, tag, now, "tanker unavailable/complete");
                    return false;
                }
                return true;
            }

            track.TankerUid = tanker.UniqueID;
            tag.AssignedTankerUid = tanker.UniqueID;

            bool anyRefuelingOrNeeding = false;
            bool anyRendezvousReached = false;
            float standoffNm = strike._transitionEndFromTargetNM > 0f ? strike._transitionEndFromTargetNM : 0f;
            ObjectBase fallbackHome = strike._participatingAirBases != null && strike._participatingAirBases.Count > 0
                ? strike._participatingAirBases[0]
                : null;

            AssignOutboundRefuelToList(
                strike, tag, strike._attackAircraft, tanker, standoffNm, fallbackHome,
                track.StartedAnyRefuel, ref anyRefuelingOrNeeding, ref anyRendezvousReached);
            AssignOutboundRefuelToList(
                strike, tag, strike._escortFighters, tanker, standoffNm, fallbackHome,
                track.StartedAnyRefuel, ref anyRefuelingOrNeeding, ref anyRendezvousReached);

            // Latch rendezvous timer and StartedAnyRefuel strictly once an aircraft arrives within
            // OutboundTankerCloseNm or enters contact/holding/transfer (never on distant transit orders).
            if (anyRendezvousReached)
            {
                track.StartedAnyRefuel = true;
                if (track.NearTankerStartSec < 0.0)
                    track.NearTankerStartSec = now;
            }
            _outboundRefuelTracks[strike._id] = track;

            bool timedOutAtTanker = track.NearTankerStartSec >= 0.0 && (now - track.NearTankerStartSec) >= OutboundRefuelMaxDurationSec;
            bool timedOutOverall = elapsed >= OutboundRefuelMaxTransitSec;

            // Keep longer-range package elements orbiting/matching speed at the tanker rendezvous anchor.
            if (anyRefuelingOrNeeding && !timedOutAtTanker && !timedOutOverall)
            {
                GeoPosition anchor = tanker._geoPosition;
                anchor._height = TankerHoldAltFt * FeetToUnityY;
                HoldNonRefuelingAtAnchor(strike._attackAircraft, anchor);
                HoldNonRefuelingAtAnchor(strike._escortFighters, anchor);
                return true;
            }

            CompleteOutboundRefuelLeg(
                strike, tag, now,
                (timedOutAtTanker || timedOutOverall) ? "safety timeout reached" : "wing topped off");
            return false;
        }

        private static void AssignOutboundRefuelToList(
            AirStrike strike,
            AirOpsStrikeTag tag,
            List<ObjectBase> list,
            Aircraft tanker,
            float standoffNm,
            ObjectBase fallbackHome,
            bool trackStartedAnyRefuel,
            ref bool anyRefuelingOrNeeding,
            ref bool anyRendezvousReached)
        {
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac.Ap == null || ac._playerCommandOverride)
                    continue;

                IState st = ac.StateMachine?.CurrentState;
                if (st is AdvancedMissileEvasion || st is BingoFuel || st is AircraftStates.ReturnToBase)
                    continue;

                float distToTankerNm = (float)ac._geoPosition.GetDistance(tanker._geoPosition) * AirOpsReachMath.NmiPerUnity;
                bool nearTanker = distToTankerNm <= OutboundTankerCloseNm;
                bool activeAtTanker = ac.ActiveRefuelTask != null &&
                                      ac.ActiveRefuelTask.Phase != AerialRefuelPhase.None &&
                                      ac.ActiveRefuelTask.Phase != AerialRefuelPhase.Joining;
                if (nearTanker || activeAtTanker)
                    anyRendezvousReached = true;

                if (ac.ActiveRefuelTask != null)
                {
                    anyRefuelingOrNeeding = true;
                    continue;
                }

                Order ord = ac.CurrentOrder.Value;
                if (ord != null && ord.OrderType == Order.Type.Refuel && ord.TargetUnit == tanker)
                {
                    anyRefuelingOrNeeding = true;
                    continue;
                }

                float maxFuel = ac.Ap._maxFuel;
                float curFuel = ac.Ap._currentFuelMass;
                float fuelNeededKg = EstimateMissionFuelForReleaseAndRecoveryKg(ac, strike, standoffNm, ac._homeBase ?? fallbackHome);
                bool shortForMission = AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(
                    requiresTanker: false,
                    requiredFlyDistanceNm: 0f,
                    usableCombatRadiusNm: 0f,
                    unitCurrentFuelKg: curFuel,
                    fuelNeededForReleaseAndRecoveryKg: fuelNeededKg);

                // Prevent an infinite loop once an aircraft is beside the tanker at >= 92% fuel even when
                // the full round-trip exceeds one tank (tanker-extended mission).
                bool effectivelyToppedOffAtTanker = nearTanker && maxFuel > 0f &&
                                                    curFuel >= maxFuel * OutboundRefuelCompleteAtTankerFraction;
                bool needsFuel = !effectivelyToppedOffAtTanker &&
                                 (shortForMission ||
                                  (tag != null && tag.NeedsOutboundRefuelLeg && maxFuel > 0f &&
                                   curFuel < maxFuel * OutboundRefuelTopOffFraction &&
                                   (nearTanker || trackStartedAnyRefuel)));
                if (!needsFuel)
                    continue;

                if (!AerialRefuelingEquipment.TryGetCompatibleSystem(tanker, ac, out _))
                    continue;

                SupplySystem supply = SupplySystem.FindAerialRefuelSystem(tanker);
                if (supply == null || supply.CheckAerialRefuel(ac, out _) != AerialRefuelBlock.None)
                    continue;

                ac.setOrder(Order.Type.Refuel, tanker, displayOrderText: false);
                if (ac._userRoot?.GetRefuelTask(tanker) != null)
                    anyRefuelingOrNeeding = true;
            }
        }

        private static float EstimateMissionFuelForReleaseAndRecoveryKg(
            Aircraft ac,
            AirStrike strike,
            float standoffNm,
            ObjectBase home)
        {
            float distToTargetKm = AerialRefuelPlanning.Km(ac._geoPosition, strike._targetGeoPos);
            float releaseOffsetKm = standoffNm * AirOpsReachMath.NmiToKm;
            float outboundKm = Math.Max(0f, distToTargetKm - releaseOffsetKm);
            float returnKm = home != null ? AerialRefuelPlanning.Km(strike._targetGeoPos, home._geoPosition) : outboundKm;
            returnKm = Math.Max(0f, returnKm - releaseOffsetKm);
            return EstimateProfileAwareStrikeFuelKg(ac, strike, outboundKm, returnKm, standoffNm) + ac.ReserveFuelKg;
        }

        private static float EstimateProfileAwareStrikeFuelKg(
            Aircraft ac,
            AirStrike strike,
            float outboundKm,
            float returnKm,
            float standoffNm)
        {
            float totalKm = outboundKm + returnKm;
            if (totalKm <= 0f)
                return 0f;

            // Standoff EW jamming orbits at high altitude — never treat Type.Jam as a Bomb run.
            if (strike._type == AirStrike.Type.Jam)
                return AirOpsFuelAndReachHelper.EstimateFuelForDistanceAtPlannedCruiseKg(ac, totalKm);

            AirOpsFlightProfilePatch.InspectStrikeWeaponEnvelope(
                strike, out float maxWepRangeNm, out float minAltFt, out float maxAltFt, out float typicalAltFt);
            if (maxWepRangeNm <= 0f && strike._maxRelevantWeaponRangeNM > 0f)
                maxWepRangeNm = strike._maxRelevantWeaponRangeNM;

            AirOpsFlightProfilePatch.EvaluateKnownSamClearanceNm(
                strike._ownTaskforce, ac._geoPosition, strike._targetGeoPos,
                out _, out _, out float targetAreaSamNm);

            float lowOneWayNm = AirOpsFuelAndReachHelper.EstimateMissionLowAltLegNm(
                AirOpsFlightProfilePatch.ToFlightStrikeKind(strike._type),
                maxWepRangeNm, minAltFt, maxAltFt, typicalAltFt,
                (outboundKm + standoffNm * AirOpsReachMath.NmiToKm) * AirOpsReachMath.KmToNmi,
                targetAreaSamNm);
            float lowAltKm = Math.Min(totalKm, lowOneWayNm * 2f * AirOpsReachMath.NmiToKm);
            float highAltKm = Math.Max(0f, totalKm - lowAltKm);
            float lowAltFt = Math.Max(AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt, minAltFt + 150f);

            return AirOpsFuelAndReachHelper.EstimateFuelForProfileDistanceKg(ac, highAltKm, lowAltKm, lowAltFt);
        }

        private static void HoldNonRefuelingAtAnchor(List<ObjectBase> list, GeoPosition anchor)
        {
            if (list == null)
                return;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac._playerCommandOverride)
                    continue;
                if (ac.ActiveRefuelTask != null)
                    continue;
                Order ord = ac.CurrentOrder.Value;
                if (ord != null && (ord.OrderType == Order.Type.Refuel || ord.OrderType == Order.Type.ReturnToBase || ord.OrderType == Order.Type.Land))
                    continue;
                if (ac.IsFormationWingman)
                    continue;

                bool needsAnchorWp = ac.GetNumberOfWaypoints() == 0 || !ac.CommandPosition.HasValue ||
                                     (ac.CommandPosition.Value.GetDistance(anchor) * AirOpsReachMath.NmiPerUnity) > TankerHoldToleranceNm;
                if (needsAnchorWp)
                {
                    ac.RemoveWaypoints();
                    ac.setWaypointTask(anchor, "WP_Refuel_Rendezvous");
                }
            }
        }

        private static void CompleteOutboundRefuelLeg(AirStrike strike, AirOpsStrikeTag tag, double now, string reason)
        {
            tag.OutboundRefuelCompleted = true;
            _outboundRefuelTracks.Remove(strike._id);

            ObjectBase leader = strike._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed)
            {
                if (strike._attackAircraft != null && strike._attackAircraft.Count > 0)
                    leader = strike._attackAircraft[0];
            }

            if (leader != null && !leader.IsDestroyed)
            {
                if (strike._transitionEndFromTargetNM < 0f)
                    strike.CalculateStartAttackDistanceFromTargetNM();

                leader.RemoveWaypoints();
                List<WaypointData> route = strike.BuildTransitionRoute(leader._geoPosition, strike._transitionEndFromTargetNM);
                if (route != null)
                {
                    for (int i = 0; i < route.Count; i++)
                        leader.SetWaypointTask(route[i]);
                }

                if (strike._type == AirStrike.Type.Jam)
                    leader.setOrder(Order.Type.Jam, strike._targetGeoPos, displayOrderText: true);
            }

            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            AiEfficiencyTelemetry.RecordOperationalDecision(
                strike._ownTaskforce, $"Strike_{strike._id}", AiDecisionDomain.PackageTot, "OUTBOUND_REFUEL_COMPLETE",
                actualLatencySec: -1.0, cadenceSec, difficulty,
                $"AirStrike {strike._id} (pkg={tag.PackageId}): {reason}; resuming transition route");
            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] AirStrike {strike._id} (pkg={tag.PackageId}): outbound refuel complete ({reason}) — resuming transition.");
        }

        private static void HandleTransitionArrival(AirStrike strike, AirOpsStrikeTag tag, double now)
        {
            double weaponFlightSec = (!float.IsNaN(tag.PlannedWeaponFlightSec) &&
                                      !float.IsInfinity(tag.PlannedWeaponFlightSec) &&
                                      tag.PlannedWeaponFlightSec > 0f)
                ? tag.PlannedWeaponFlightSec
                : 0.0;
            double estimatedImpactSec = now + weaponFlightSec;

            if (AirOpsRuntimeState.HasValidStrikeId(strike) && !_elementArrivalTimeByStrikeId.ContainsKey(strike._id))
                _elementArrivalTimeByStrikeId[strike._id] = estimatedImpactSec;

            if (strike._isSupportingAirstrike || tag.ElementKind != AirOpsPackageElementKind.MainStrike)
                return;
            if (!AirOpsRuntimeState.HasValidStrikeId(strike) || !_totSampleRecordedStrikeIds.Add(strike._id))
                return;

            AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg);
            double lockedTot = (pkg != null && pkg.LockedTotSec > 0.0) ? pkg.LockedTotSec : tag.LockedTotSec;
            float totErrorSec = lockedTot > 0.0 ? (float)Math.Abs(estimatedImpactSec - lockedTot) : float.NaN;

            bool hasSeadElement = false;
            bool seadLeadCompliant = false;
            bool hasJamElement = false;
            bool jamLeadCompliant = false;

            if (pkg != null)
            {
                for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
                {
                    int sid = pkg.SupportStrikeIds[i];
                    if (!AirOpsRuntimeState.TryGetStrikeById(sid, out AirStrike sup) || sup == null)
                        continue;

                    if (sup._type == AirStrike.Type.SEAD)
                    {
                        hasSeadElement = true;
                        if (_elementArrivalTimeByStrikeId.TryGetValue(sid, out double supArr) &&
                            (estimatedImpactSec - supArr) >= SupportLeadComplianceMinSec)
                        {
                            seadLeadCompliant = true;
                        }
                    }
                    else if (sup._type == AirStrike.Type.Jam)
                    {
                        hasJamElement = true;
                        if (_elementArrivalTimeByStrikeId.TryGetValue(sid, out double supArr) &&
                            (estimatedImpactSec - supArr) >= SupportLeadComplianceMinSec)
                        {
                            jamLeadCompliant = true;
                        }
                    }
                }
            }

            // Always call the 6-arg overload so packages without SEAD or Jam are not falsely penalized.
            AiEfficiencyTelemetry.RecordPackageTotSample(
                strike._ownTaskforce,
                totErrorSec,
                hasSeadElement,
                seadLeadCompliant,
                hasJamElement,
                jamLeadCompliant);

            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            AiEfficiencyTelemetry.RecordOperationalDecision(
                strike._ownTaskforce, $"Strike_{strike._id}", AiDecisionDomain.PackageTot, "PACKAGE_TOT_RECORDED",
                actualLatencySec: -1.0, cadenceSec, difficulty,
                $"AirStrike {strike._id} (pkg={tag.PackageId}): totErr={totErrorSec:0.0}s, sead={hasSeadElement}/{seadLeadCompliant}, jam={hasJamElement}/{jamLeadCompliant}");
        }

        private static Aircraft FindAssignedOrBestTanker(AirStrike strike, AirOpsStrikeTag tag, AerialRefuelingEquipment receiverEq)
        {
            Taskforce tf = strike?._ownTaskforce;
            if (tf?._taskforceAircraft == null)
                return null;

            int assignedUid = tag != null ? tag.AssignedTankerUid : 0;
            if (assignedUid <= 0 && tag != null && AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg))
                assignedUid = pkg.ForwardTankerUid;

            if (assignedUid > 0)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    if (tf._taskforceAircraft[i] is Aircraft ac && ac.UniqueID == assignedUid &&
                        !ac.IsDestroyed && ac._isInFlight && ac._obp?._aerialRefuelingEquipment != null &&
                        ac._obp._aerialRefuelingEquipment.CanTanker)
                    {
                        if (receiverEq == null || AerialRefuelingEquipment.TryGetCompatibleSystem(ac._obp._aerialRefuelingEquipment, receiverEq, out _))
                        {
                            SupplySystem supply = SupplySystem.FindAerialRefuelSystem(ac);
                            if (supply != null && (ac.IsTankerRefueling || (supply.Budget != null && supply.Budget.UnclaimedKg > 0f)))
                                return ac;
                        }
                    }
                }
            }

            return AewAndTankerSupportPatch.FindBestAirborneCompatibleTanker(tf, receiverEq, preferNonForward: false);
        }

        private static AerialRefuelingEquipment GetPrimaryReceiverEquipment(AirStrike strike)
        {
            if (strike?._attackAircraft == null)
                return null;
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                if (strike._attackAircraft[i] is Aircraft ac && !ac.IsDestroyed &&
                    ac._obp?._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanReceive)
                {
                    return ac._obp._aerialRefuelingEquipment;
                }
            }
            return null;
        }

        private static void EstimateBestSupportProfile(
            List<ObjectBase> packageBases,
            ObjectBase refBase,
            string strikeType,
            float timingsMult,
            out float bestStandoffNm,
            out float bestWeaponSpeedKt,
            out float bestCruiseKt,
            out float bestSpotSec)
        {
            bestStandoffNm = 0f;
            bestWeaponSpeedKt = 0f;
            bestCruiseKt = DefaultCruiseSpeedKt;
            bestSpotSec = 0f;
            if (packageBases == null)
                return;

            bool isSead = string.Equals(strikeType, "SEAD", StringComparison.OrdinalIgnoreCase);
            float mult = AirOpsStrikePlanMath.SanitizeTimingsMultiplier(timingsMult);
            for (int b = 0; b < packageBases.Count; b++)
            {
                ObjectBase ab = packageBases[b];
                FlightDeck deck = ab?._obp?._flightDeck;
                if (ab == null || ab.IsDestroyed || deck?._vehiclesOnBoard == null)
                    continue;

                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    {
                        continue;
                    }
                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1)
                            continue;
                        bool match = isSead
                            ? AirOpsCapAndAlertMath.IsSeadLoadoutCapable(ld._loadoutCapabilities._hasARM)
                            : AirOpsFuelAndReachHelper.LoadoutHasOffensiveJammer(vtob, ld);
                        if (!match)
                            continue;
                        if (!AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(ab, vtob, ld, out LoadoutReachProfile prof))
                            continue;

                        float candStandoff = isSead ? prof.MaxArmRangeNm : 40f;
                        if (candStandoff > bestStandoffNm || (bestSpotSec <= 0f && candStandoff >= bestStandoffNm))
                        {
                            bestStandoffNm = candStandoff;
                            bestWeaponSpeedKt = isSead ? prof.MaxArmSpeedKt : 0f;
                            float ready = ld._readyUpDuration > 0f ? ld._readyUpDuration : 420f;
                            float caseCycleSec = AirOpsDeckGateService.Evaluate(deck).EstimatedDeckCycleDelaySec * 2f;
                            bestSpotSec = Mathf.Clamp(Math.Max((ready + 120f) / mult, (ready / mult) + caseCycleSec), 120f, 1800f);
                            IniHandler ini = ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                            if (ini != null)
                            {
                                float mach = ini.readValue("Performance", "CruiseMach", 0.72f);
                                float altFt = ini.readValue("Performance", "CruiseAltitude", 25000f);
                                float kt = mach * Atmosphere.SpeedOfSound(Math.Max(0f, altFt * 0.3048f)) * 1.943844f;
                                if (kt > 150f && float.IsFinite(kt))
                                    bestCruiseKt = Mathf.Clamp(kt, 150f, 900f);
                            }
                        }
                    }
                }
            }
        }

        private static void PropagateUpdatedPackageTot(AtoPackageState pkg, double newLockedTotSec)
        {
            if (pkg == null)
                return;
            for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
            {
                if (AirOpsRuntimeState.TryGetStrikeById(pkg.MainWingStrikeIds[i], out AirStrike main) && main != null)
                {
                    AirOpsStrikeTag t = AirOpsRuntimeState.GetOrCreateStrikeTag(main);
                    if (t != null)
                    {
                        double delta = newLockedTotSec - t.LockedTotSec;
                        t.LockedTotSec = newLockedTotSec;
                        if (delta > 0.0 && !t.DeckReleased)
                        {
                            t.ScheduledDeckReleaseSec += delta;
                            t.ScheduledPushTimeSec += delta;
                            t.MaxHoldDeadlineSec += delta;
                        }
                    }
                }
            }
            for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
            {
                if (AirOpsRuntimeState.TryGetStrikeById(pkg.SupportStrikeIds[i], out AirStrike sup) && sup != null)
                {
                    AirOpsStrikeTag t = AirOpsRuntimeState.GetOrCreateStrikeTag(sup);
                    if (t != null && t.LockedTotSec < newLockedTotSec)
                        t.LockedTotSec = newLockedTotSec;
                }
            }
        }

        private static bool TryFindClosestMainWingBearing(
            AtoPackageState pkg,
            AirStrike leadStrike,
            GeoPosition targetGeo,
            out float targetToStrikerBearing)
        {
            targetToStrikerBearing = 0f;
            float bestDistNm = float.MaxValue;
            bool found = false;

            if (pkg != null)
            {
                for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
                {
                    if (!AirOpsRuntimeState.TryGetStrikeById(pkg.MainWingStrikeIds[i], out AirStrike main) ||
                        main == null || main._participatingAirBases == null)
                    {
                        continue;
                    }
                    for (int b = 0; b < main._participatingAirBases.Count; b++)
                    {
                        ObjectBase ab = main._participatingAirBases[b];
                        if (ab == null || ab.IsDestroyed)
                            continue;
                        float dNm = (float)ab._geoPosition.GetDistance(targetGeo) * AirOpsReachMath.NmiPerUnity;
                        if (float.IsFinite(dNm) && dNm < bestDistNm)
                        {
                            bestDistNm = dNm;
                            targetToStrikerBearing = targetGeo.HeadingToPosition(ab._geoPosition);
                            found = true;
                        }
                    }
                }
            }

            if (!found && leadStrike?._participatingAirBases != null)
            {
                for (int b = 0; b < leadStrike._participatingAirBases.Count; b++)
                {
                    ObjectBase ab = leadStrike._participatingAirBases[b];
                    if (ab == null || ab.IsDestroyed)
                        continue;
                    float dNm = (float)ab._geoPosition.GetDistance(targetGeo) * AirOpsReachMath.NmiPerUnity;
                    if (float.IsFinite(dNm) && dNm < bestDistNm)
                    {
                        bestDistNm = dNm;
                        targetToStrikerBearing = targetGeo.HeadingToPosition(ab._geoPosition);
                        found = true;
                    }
                }
            }

            return found;
        }

        private static void SortPackageBasesForSupport(
            List<ObjectBase> bases,
            GeoPosition targetGeo,
            float preferredTargetToStrikerBearing,
            bool hasPreferredBearing)
        {
            if (bases == null || bases.Count < 2)
                return;

            // Zero-GC insertion sort preferring same-side / closest carriers/bases ahead of
            // distant opposite-side land airbases.
            for (int i = 1; i < bases.Count; i++)
            {
                ObjectBase cur = bases[i];
                if (cur == null)
                    continue;
                float curDist = (float)cur._geoPosition.GetDistance(targetGeo) * AirOpsReachMath.NmiPerUnity;
                float curBrg = targetGeo.HeadingToPosition(cur._geoPosition);

                int j = i - 1;
                while (j >= 0 && bases[j] != null)
                {
                    ObjectBase prev = bases[j];
                    float prevDist = (float)prev._geoPosition.GetDistance(targetGeo) * AirOpsReachMath.NmiPerUnity;
                    float prevBrg = targetGeo.HeadingToPosition(prev._geoPosition);

                    if (AirOpsThreatRoutingMath.CompareSupportBasePriority(
                        curDist, curBrg, prevDist, prevBrg, preferredTargetToStrikerBearing, hasPreferredBearing) < 0)
                    {
                        bases[j + 1] = bases[j];
                        j--;
                    }
                    else
                    {
                        break;
                    }
                }
                bases[j + 1] = cur;
            }
        }

        private static bool ListContainsInt(List<int> list, int value)
        {
            if (list == null)
                return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                    return true;
            }
            return false;
        }

        // -----------------------------------------------------------------
        // Hook: Keep SEAD & Jam supporting elements on station after a standoff
        //       MainStrike finishes launching until weapons impact (LockedTotSec
        //       or weapon flight time + 45 s), rather than immediately pulling
        //       SEAD/EW off station the instant Harpoons leave the rails.
        // -----------------------------------------------------------------
        private static readonly List<AirStrike> _scratchDeferredSupports = new List<AirStrike>(4);

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.Finish))]
        [HarmonyPrefix]
        private static void AirStrikeFinishDeferSupportPrefix(AirStrike __instance)
        {
            _scratchDeferredSupports.Clear();
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._ownTaskforce == Globals._playerTaskforce)
                return;
            if (__instance._isSupportingAirstrike || __instance._supportingAirstrikes == null || __instance._supportingAirstrikes.Count == 0)
                return;
            if (!AirOpsRuntimeState.IsAtoPlannedStrike(__instance))
                return;

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(__instance);
            if (tag == null || tag.ElementKind != AirOpsPackageElementKind.MainStrike)
                return;

            // Only keep supporting SEAD/Jam on station when the main strike actually reached its
            // attack phase (e.g., standoff MissileAttack with missiles still in flight), not on
            // early deck/marshal aborts. Note: MissileAttack/BombingRun transition into Retreat
            // before Retreat.onEnter() calls AirStrike.Finish(), so check tag.ReachedAttackPhase too.
            IState curState = __instance.StateMachine?.CurrentState;
            if (!tag.ReachedAttackPhase && !(curState is MissileAttack) && !(curState is BombingRun))
                return;
            if (__instance._attackAircraft == null || __instance._attackAircraft.Count == 0)
                return;

            double now = GameTime.missionElapsedTime;
            double wepHold = tag.PlannedWeaponFlightSec > 0f
                ? now + Math.Min(900.0, tag.PlannedWeaponFlightSec + 45.0)
                : now + 90.0;
            double holdUntil = Math.Max(tag.LockedTotSec + 45.0, wepHold);
            if (now >= holdUntil - 10.0)
                return;

            for (int i = 0; i < __instance._supportingAirstrikes.Count; i++)
            {
                AirStrike sup = __instance._supportingAirstrikes[i];
                if (sup == null || sup._isFinished || sup._retreating)
                    continue;
                if (sup._type != AirStrike.Type.SEAD && sup._type != AirStrike.Type.Jam)
                    continue;
                if (sup._attackAircraft == null || sup._attackAircraft.Count == 0)
                    continue;

                bool anyAlive = false;
                for (int u = 0; u < sup._attackAircraft.Count; u++)
                {
                    if (sup._attackAircraft[u] != null && !sup._attackAircraft[u].IsDestroyed)
                    {
                        anyAlive = true;
                        break;
                    }
                }
                if (!anyAlive)
                    continue;

                AirOpsStrikeTag supTag = AirOpsRuntimeState.GetOrCreateStrikeTag(sup);
                if (supTag != null)
                    supTag.HoldSupportUntilSec = holdUntil;
                _scratchDeferredSupports.Add(sup);
            }
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.Finish))]
        [HarmonyPostfix]
        private static void AirStrikeFinishDeferSupportPostfix()
        {
            for (int i = 0; i < _scratchDeferredSupports.Count; i++)
            {
                AirStrike sup = _scratchDeferredSupports[i];
                if (sup != null && !sup._isFinished)
                    sup._retreating = false;
            }
            _scratchDeferredSupports.Clear();
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.OnUpdate))]
        [HarmonyPrefix]
        private static void AirStrikeOnUpdateTrackAttackPhasePrefix(AirStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._isFinished || __instance._isSupportingAirstrike)
                return;
            if (__instance._ownTaskforce == Globals._playerTaskforce)
                return;

            IState curState = __instance.StateMachine?.CurrentState;
            if (!(curState is MissileAttack) && !(curState is BombingRun))
                return;

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(__instance);
            if (tag != null && tag.ElementKind == AirOpsPackageElementKind.MainStrike)
                tag.ReachedAttackPhase = true;
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.OnUpdate))]
        [HarmonyPostfix]
        private static void AirStrikeOnUpdateReleaseDeferredSupportPostfix(AirStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || __instance._isFinished || __instance._retreating)
                return;
            if (!__instance._isSupportingAirstrike || __instance._ownTaskforce == Globals._playerTaskforce)
                return;

            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(__instance);
            if (tag == null || tag.HoldSupportUntilSec <= 0.0)
                return;

            if (GameTime.missionElapsedTime >= tag.HoldSupportUntilSec)
            {
                tag.HoldSupportUntilSec = 0.0;
                __instance._retreating = true;
            }
        }
    }
}
