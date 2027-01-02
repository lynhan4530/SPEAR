#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Ai;
using SPEAR.Ai.Patches;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace SPEAR.AirOps
{
    /// <summary>
    /// Multi-base CSG AI taskforce ATO coordinator: clusters PlottingTable.LocalVehicles contacts,
    /// enforces difficulty-driven operational cadence (2-8 min) on newly detected clusters,
    /// pools capabilities across all operational friendly airbases/carriers within 1200 s delta,
    /// locks a shared package TOT with +/-35-60 deg flank approach axes, coordinates 1-tanker vs.
    /// 2-tanker support, pre-tags sibling AirStrike wings before init(), and logs [AI-DECISION] telemetry.
    /// </summary>
    internal static class AirOpsAtoCoordinator
    {
        private const float TankerOrbitAltFt = 22000f;
        private const float FeetToUnityY = 0.00453571f;
        private const float OutboundRefuelDurationSec = 240f;
        private const float DefaultCruiseSpeedKt = 420f;
        private const float DefaultMissileSpeedKt = 550f;
        private const float DeckLaunchAndAssembleAllowanceSec = 120f;

        private struct TankerLaunchOption
        {
            public ObjectBase Base;
            public VehicleTypeOnBoard Vtob;
            public Loadout Loadout;
            public Squadron Squadron;
        }

        private struct BaseEval
        {
            public ObjectBase Base;
            public FlightDeck Deck;
            public float DistNm;

            public bool HasBomb;
            public AirOpsReachResult BombReach;
            public float BombCruiseKt;
            public float BombSpotSec;
            public float BombOrganicRadiusNm;
            public AerialRefuelingEquipment BombReceiverEq;
            public TankerLaunchOption BombTanker;

            public bool HasMissile;
            public float MaxMissileStandoffNm;
            public float MissileSpeedKt;
            public int MissileWeaponCount;
            public string MissileLoadoutName;
            public AirOpsReachResult MissileReach;
            public float MissileCruiseKt;
            public float MissileSpotSec;
            public float MissileOrganicRadiusNm;
            public AerialRefuelingEquipment MissileReceiverEq;
            public TankerLaunchOption MissileTanker;

            public bool HasArm;
            public float MaxArmRangeNm;
            public float ArmSpeedKt;
            public int SeadAircraftCount;
            public AirOpsReachResult SeadReach;
            public float SeadCruiseKt;
            public float SeadSpotSec;
            public float SeadOrganicRadiusNm;
            public AerialRefuelingEquipment SeadReceiverEq;
            public TankerLaunchOption SeadTanker;

            public bool HasJam;
            public int JamAircraftCount;
            public AirOpsReachResult JamReach;
            public float JamCruiseKt;
            public float JamSpotSec;
            public AerialRefuelingEquipment JamReceiverEq;

            public AirOpsStrikeKind AssignedKind;
            public AirOpsReachResult ChosenReach;
            public float ChosenCruiseKt;
            public float ChosenSpotSec;
            public float ChosenStandoffNm;
            public float ChosenWeaponFlightSec;
            public float ChosenOrganicRadiusNm;
            public string ChosenLoadoutName;
            public AerialRefuelingEquipment ChosenReceiverEq;
            public bool NeedsOutboundRefuel;
            public float OutboundRefuelSec;
            public float ReadyPlusTransitSec;
        }

        private static readonly List<ObjectBase> _scratchCandidates = new List<ObjectBase>(32);
        private static readonly List<ObjectBase> _scratchCluster = new List<ObjectBase>(16);
        private static readonly List<int> _scratchClusterUids = new List<int>(16);
        private static readonly List<float> _scratchClusterSamNm = new List<float>(16);
        private static readonly List<Vector3> _scratchClusterPos = new List<Vector3>(16);
        private static readonly List<int> _bestClusterUids = new List<int>(16);
        private static readonly List<ObjectBase> _scratchBases = new List<ObjectBase>(16);
        private static readonly List<BaseEval> _scratchBaseEvals = new List<BaseEval>(16);
        private static readonly List<BaseEval> _bestBaseEvals = new List<BaseEval>(16);
        private static readonly List<int> _scratchSelectedIndices = new List<int>(16);
        private static readonly List<ObjectBase> _scratchSupportOnlyBases = new List<ObjectBase>(8);

        private static readonly List<int> _scratchBdaUids = new List<int>(16);
        private static readonly List<AirOpsSamThreatTier> _scratchBdaTiers = new List<AirOpsSamThreatTier>(16);
        private static readonly List<float> _scratchBdaRangesNm = new List<float>(16);
        private static readonly List<Vector3> _scratchBdaPositions = new List<Vector3>(16);
        private static readonly List<bool> _scratchBdaHasPos = new List<bool>(16);
        private static readonly PackageAllocationResult _packageAllocResult = new PackageAllocationResult();

        internal static float EstimateCruiseSpeedKtPublic(VehicleTypeOnBoard vtob, Loadout ld, string nation, FlightDeck deck)
            => EstimateCruiseSpeedKt(vtob, ld, nation, deck);

        internal static float EstimateDeckSpotAndAssembleSecPublic(FlightDeck deck, VehicleTypeOnBoard vtob, Loadout ld, float timingsMult)
            => EstimateDeckSpotAndAssembleSec(deck, vtob, ld, timingsMult);

        internal static bool EvaluateAndPlanStrike(ObjectBase airbase, out double nextAllowedTime)
        {
            double now = GameTime.missionElapsedTime;
            nextAllowedTime = now + 60.0;

            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null || airbase._obp?._flightDeck == null)
                return false;

            Taskforce tf = airbase._taskforce;
            if (tf == Globals._playerTaskforce)
                return false;

            FlightDeck triggerDeck = airbase._obp._flightDeck;
            AirOpsDeckGateSnapshot triggerGate = AirOpsDeckGateService.Evaluate(triggerDeck);
            float timingsMult = AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier();
            int difficulty = Globals._currentDificulty;
            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(difficulty);
            float scrubCooldownSec = AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(
                AirOpsStrikePlanMath.ComputeReevalCooldownSec(timingsMult), difficulty);

            if (!triggerGate.CanLaunchFixedWing && !triggerGate.CanLaunchHelicopter)
            {
                nextAllowedTime = now + scrubCooldownSec;
                return true;
            }

            // In marginal Amber seas, AI defers routine strikes unless an active threat/HVU warrants emergency ops.
            if (AirOpsPlugin.EnableDeckPhysicsGates &&
                AirOpsPlugin.EnableSeaStateAndRastLimits &&
                triggerGate.SeaStateTier == AirOpsSeaStateTier.Amber &&
                !IsAiAmberThreatPresent(tf, airbase))
            {
                nextAllowedTime = now + scrubCooldownSec;
                return true;
            }

            PlottingTable plottingTable = tf.PlottingTable;
            if (plottingTable?.LocalVehicles == null || plottingTable.LocalVehicles.Count == 0)
                return true;

            CollectOperationalBases(tf, _scratchBases);
            if (_scratchBases.Count == 0)
            {
                nextAllowedTime = now + scrubCooldownSec;
                return true;
            }

            CollectHostileCandidates(tf, plottingTable, _scratchCandidates);
            if (_scratchCandidates.Count == 0)
                return true;

            int tfId = AirOpsRuntimeState.GetTaskforceId(tf);
            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            string actorName = airbase.DisplayNameShort ?? airbase.name;

            ObjectBase bestSeed = null;
            GeoPosition bestTargetGeoPos = default;
            Vector3 bestSeedPos = Vector3.zero;
            AirOpsTargetPriority bestPriority = AirOpsTargetPriority.Low;
            AirOpsSamThreatTier bestMaxTier = AirOpsSamThreatTier.None;
            float bestMaxSamRangeNm = 0f;
            float bestAnchorDistNm = float.MaxValue;
            float bestClusterRadiusNm = AirOpsStrikePlanMath.MinClusterRadiusNm;
            float bestAnchorReadySec = float.MaxValue;
            double bestLatencySec = 0.0;
            int bestPooledSeadCount = 0;
            int bestPooledJamCount = 0;
            int bestAnchorEvalIndex = -1;
            int bestWingCount = 0;
            int bestClusterKey = 0;
            AirOpsStrikePlanDecision bestDecision = default;

            bool anyScrubbed = false;
            string lastScrubReason = string.Empty;
            double lastScrubLatencySec = -1.0;
            bool deferredByCadence = false;
            double minRemainingCadenceSec = double.MaxValue;

            _bestBaseEvals.Clear();
            _bestClusterUids.Clear();

            for (int i = 0; i < _scratchCandidates.Count; i++)
            {
                ObjectBase seed = _scratchCandidates[i];
                if (!plottingTable.LocalVehicles.TryGetValue(seed, out Vehicle seedTrack) ||
                    seedTrack == null || !seedTrack.KnownUnityPosition.HasValue)
                {
                    continue;
                }

                Vector3 seedPos = seedTrack.KnownUnityPosition.Value;
                float triggerDistNm = Vector3.Distance(airbase.transform.position, seedPos) * AirOpsReachMath.NmiPerUnity;
                if (triggerDistNm <= 0f || float.IsNaN(triggerDistNm) || float.IsInfinity(triggerDistNm))
                    continue;

                AirOpsTargetPriority priority = EstimateTargetPriority(seed, seedTrack);
                if (bestSeed != null && (priority < bestPriority || (priority == bestPriority && triggerDistNm >= bestAnchorDistNm)))
                    continue;

                BuildClusterAndThreat(
                    tfId, now, seed, seedTrack, seedPos, i, plottingTable,
                    out float clusterRadiusNm, out AirOpsSamThreatTier maxTier, out float maxSamRangeNm, out int clusterKey);

                bool targetOpeningRange = AirOpsRuntimeState.RecordAndCheckOpeningRange(tfId, clusterKey, triggerDistNm);
                float estMaxReachNm = EstimateTaskforceMaxReachNm(_scratchBases, isDark);

                // Check taskforce-wide turnaround lookahead hold & emergency override.
                // Scope nearest threat distance strictly to THIS cluster's contacts so a closing
                // patrol boat never falsely triggers an emergency release against a distant SAG.
                bool emergencyRelease = CheckEmergencyOverrideForCluster(
                    _scratchClusterPos, airbase, seedPos, maxSamRangeNm, triggerDistNm,
                    estMaxReachNm, targetOpeningRange, out float emergDistNm);
                if (emergencyRelease)
                {
                    AirOpsRuntimeState.ClearLookaheadHold(tfId, clusterKey);
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalAto,
                        "WAVE_LAUNCH_EMERGENCY", -1.0, cadenceSec, difficulty,
                        $"Emergency release vs cluster {clusterKey} (nearestThreat={emergDistNm:0}nm, targetDist={triggerDistNm:0}nm)");
                }
                else if (AirOpsRuntimeState.HasActiveLookaheadHoldForTaskforce(tfId, now, out int primaryHoldKey, out LookaheadHoldState activeHold) &&
                         primaryHoldKey != clusterKey)
                {
                    // Sibling carriers honor primary lookahead hold instead of dribbling out weak secondary strikes.
                    if (!AirWingAllocatorMath.CanLaunchConcurrentSecondary(true, false))
                    {
                        nextAllowedTime = Math.Min(nextAllowedTime, Math.Max(now + 15.0, activeHold.DeadlineSec));
                        continue;
                    }
                }

                // Enforce 2-8 min operational cadence per newly detected cluster.
                double firstSeen = AirOpsRuntimeState.RecordOrGetClusterFirstSeenTime(tfId, clusterKey, now);
                double latencySec = now - firstSeen;
                if (latencySec < cadenceSec)
                {
                    double remaining = cadenceSec - latencySec;
                    if (remaining < minRemainingCadenceSec)
                        minRemainingCadenceSec = remaining;
                    deferredByCadence = true;
                    continue;
                }

                // Evaluate every operational carrier/airbase in the taskforce against this cluster.
                EvaluateAllBasesForCluster(
                    tf, seedPos, isDark, timingsMult, maxTier, maxSamRangeNm, seed is Vessel,
                    _scratchBases, _scratchBaseEvals,
                    out int anchorIdx, out float anchorReadySec);

                if (anchorIdx < 0)
                {
                    anyScrubbed = true;
                    lastScrubReason = $"No reachable CSG strike loadout for {triggerDistNm:0} nmi target";
                    lastScrubLatencySec = latencySec;
                    continue;
                }

                // Pool CSG capabilities from sibling bases within 1200 s ready+transit delta of anchor.
                ComputePooledCapabilities(
                    _scratchBaseEvals, anchorReadySec,
                    out bool pooledBomb, out bool pooledMissile, out float pooledMaxMissileNm,
                    out bool pooledArm, out float pooledMaxArmNm, out int pooledSeadCount, out int pooledJamCount);

                // Amphibious LHA/LHD/VSTOL-CVS restraint: decks lacking long-range standoff AShM/ARM stay on
                // CAP, land/infra, and closing PointDefense/undefended ARG self-defense (<= 60 nmi).
                // Evaluated after pooling so an LHA operating alongside a stocked CVN can still coordinate
                // the CVN's standoff strike wings rather than blocking them.
                bool isAmphibiousWithoutStandoff = IsAmphibiousDeckWithoutStandoff(airbase);
                bool isLandTarget = seed is LandUnit;
                if (isAmphibiousWithoutStandoff && !pooledMissile &&
                    !AirWingAllocatorMath.IsAmphibiousTargetAllowed(
                        true, isLandTarget, maxTier, triggerDistNm,
                        AirWingAllocatorMath.AmphibiousArgSelfDefenseCapNm,
                        triggerDistNm <= AirWingAllocatorMath.AmphibiousArgSelfDefenseCapNm))
                {
                    anyScrubbed = true;
                    lastScrubReason = $"AMPHIB_HOLD_AREA_SAM: LHA/LHD held back vs {maxTier} target at {triggerDistNm:0}nm";
                    lastScrubLatencySec = latencySec;
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalAto,
                        "AMPHIB_HOLD_AREA_SAM", -1.0, cadenceSec, difficulty, lastScrubReason);
                    continue;
                }

                bool standoffExhausted = !pooledMissile && maxTier >= AirOpsSamThreatTier.MediumAreaSam;
                AirOpsTargetDomain domain = isLandTarget ? AirOpsTargetDomain.Land : AirOpsTargetDomain.Naval;

                var input = new AirOpsStrikePlanInput(
                    targetSamTier: maxTier,
                    targetMaxSamRangeNm: maxSamRangeNm,
                    targetPriority: priority,
                    isNavalTarget: !isLandTarget,
                    hasViableBomb: pooledBomb,
                    hasViableMissile: pooledMissile,
                    maxMissileStandoffNm: pooledMaxMissileNm,
                    hasViableArmLoadout: pooledArm,
                    maxArmRangeNm: pooledMaxArmNm,
                    availableSeadAircraft: pooledSeadCount,
                    aiPluginActive: AiPlugin.IsActive,
                    canAttachSeadAndJamSupport: pooledArm && pooledJamCount >= 1,
                    favorStandoffOnHighValue: priority >= AirOpsTargetPriority.HighValue,
                    flightDeckTimingsMultiplier: timingsMult);

                AirOpsStrikePlanDecision decision = AirOpsStrikePlanMath.SelectStrikePlanForDomain(in input, domain, standoffExhausted);
                if (decision.Scrubbed || decision.SelectedKind == AirOpsStrikeKind.None)
                {
                    // Check cyclical turnaround lookahead (CoolDownTask + RecoveryTask only, never ReturnTask).
                    int turningSoon = !emergencyRelease ? CountTurningAroundStrikeAircraft(_scratchBases, domain, isDark, timingsMult, AirWingAllocatorMath.MaxLookaheadWaitSec) : 0;
                    if (!emergencyRelease && turningSoon > 0 &&
                        AirOpsRuntimeState.TryGetOrStartLookaheadHold(
                            tfId, clusterKey, now, AirWingAllocatorMath.MaxLookaheadWaitSec, timingsMult,
                            decision.Reason, readyCount: 0, turningCount: turningSoon, out LookaheadHoldState holdState))
                    {
                        AiEfficiencyTelemetry.RecordOperationalDecision(
                            tf, actorName, AiDecisionDomain.OperationalAto,
                            "WAVE_HOLD_LOOKAHEAD", now - holdState.FirstHoldTimeSec,
                            AirWingAllocatorMath.ComputeEffectiveLookaheadWaitSec(AirWingAllocatorMath.MaxLookaheadWaitSec, timingsMult),
                            difficulty,
                            $"Hold cluster {clusterKey}: ready=0, turningAround={turningSoon}, deadline={holdState.DeadlineSec:0}s");
                        nextAllowedTime = Math.Min(nextAllowedTime, Math.Max(now + 15.0, holdState.DeadlineSec));
                        continue;
                    }

                    anyScrubbed = true;
                    lastScrubReason = $"{decision.Reason} (tier={maxTier}, sam={maxSamRangeNm:0}nm, dist={triggerDistNm:0}nm, csgBases={_scratchBaseEvals.Count})";
                    lastScrubLatencySec = latencySec;
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalAto,
                        "ALLOC_DRYRUN_HOLD", -1.0, cadenceSec, difficulty, lastScrubReason);
                    continue;
                }

                if (standoffExhausted && decision.SelectedKind == AirOpsStrikeKind.Sead)
                {
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalAto,
                        "DEAD_ONLY_FALLBACK", -1.0, cadenceSec, difficulty,
                        $"Standoff exhausted vs {maxTier}; launching DEAD-only suppression wave");
                }

                int wingCount = AssignSiblingWingRoles(
                    _scratchBaseEvals, anchorReadySec, decision.SelectedKind, maxTier, maxSamRangeNm,
                    priority, pooledArm, pooledMaxArmNm, pooledSeadCount, pooledJamCount, _scratchSelectedIndices);

                if (wingCount == 0)
                {
                    anyScrubbed = true;
                    lastScrubReason = $"No sibling base eligible within {AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec:0}s delta";
                    lastScrubLatencySec = latencySec;
                    continue;
                }

                bestSeed = seed;
                bestSeedPos = seedPos;
                bestTargetGeoPos = Utils.worldPositionFromUnityToLongLat(seedPos, Globals._currentCenterTile);
                bestPriority = priority;
                bestMaxTier = maxTier;
                bestMaxSamRangeNm = maxSamRangeNm;
                bestAnchorDistNm = triggerDistNm;
                bestClusterRadiusNm = clusterRadiusNm;
                bestAnchorReadySec = anchorReadySec;
                bestLatencySec = latencySec;
                bestPooledSeadCount = pooledSeadCount;
                bestPooledJamCount = pooledJamCount;
                bestAnchorEvalIndex = anchorIdx;
                bestWingCount = wingCount;
                bestClusterKey = clusterKey;
                bestDecision = decision;

                _bestBaseEvals.Clear();
                for (int b = 0; b < _scratchBaseEvals.Count; b++)
                    _bestBaseEvals.Add(_scratchBaseEvals[b]);

                _bestClusterUids.Clear();
                for (int c = 0; c < _scratchClusterUids.Count; c++)
                    _bestClusterUids.Add(_scratchClusterUids[c]);
            }

            // If no fixed-wing strike matched, consider standalone armed attack helicopter wing
            // against undefended/PointDefense land/infra or closing ARG self-defense vessels.
            if (bestSeed == null)
            {
                if (TryLaunchAttackHeloWing(airbase, triggerDeck, tf, plottingTable, _scratchCandidates, now, timingsMult, difficulty, cadenceSec, actorName))
                {
                    _scratchCandidates.Clear();
                    _scratchCluster.Clear();
                    _scratchClusterUids.Clear();
                    _scratchClusterSamNm.Clear();
                    _scratchClusterPos.Clear();
                    _scratchBases.Clear();
                    _scratchBaseEvals.Clear();
                    _bestBaseEvals.Clear();
                    _bestClusterUids.Clear();
                    _scratchSelectedIndices.Clear();
                    nextAllowedTime = now + Math.Max(180.0, scrubCooldownSec);
                    return true;
                }
            }

            _scratchCandidates.Clear();
            _scratchCluster.Clear();
            _scratchClusterUids.Clear();
            _scratchClusterSamNm.Clear();
            _scratchClusterPos.Clear();
            _scratchBases.Clear();
            _scratchBaseEvals.Clear();

            if (bestSeed == null)
            {
                _bestBaseEvals.Clear();
                _bestClusterUids.Clear();
                _scratchSelectedIndices.Clear();

                if (anyScrubbed)
                {
                    AirOpsRuntimeState.RecordScrub(airbase, now, lastScrubReason);
                    AiEfficiencyTelemetry.RecordSortieOutcome(
                        tf, viableLaunched: false, suicideScrubbed: true, bingoOrMarshalAbort: false, alert5Violation: false);
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalAto,
                        "STRIKE_SCRUB", lastScrubLatencySec, cadenceSec, difficulty, lastScrubReason);
                    AirOpsPlugin.Log?.LogInfo($"[AirOps] {airbase.getUIDAndName()}: scrubbed strike — {lastScrubReason}.");
                    nextAllowedTime = now + scrubCooldownSec;
                }
                else if (deferredByCadence)
                {
                    nextAllowedTime = now + Math.Max(1.0, minRemainingCadenceSec);
                }
                return true;
            }

            // Re-run role assignment on the winning cluster snapshot so indices match _bestBaseEvals.
            bool bestPooledArm = false;
            float bestPooledMaxArm = 0f;
            ComputePooledArmOnly(_bestBaseEvals, bestAnchorReadySec, out bestPooledArm, out bestPooledMaxArm);
            AssignSiblingWingRoles(
                _bestBaseEvals, bestAnchorReadySec, bestDecision.SelectedKind, bestMaxTier, bestMaxSamRangeNm,
                bestPriority, bestPooledArm, bestPooledMaxArm, bestPooledSeadCount, bestPooledJamCount, _scratchSelectedIndices);

            // Determine desired EW support count before tanker allocation so tanker-dependent support is accounted for.
            bool isHighValueDefendedNaval = (bestSeed is Vessel) &&
                                            bestPriority >= AirOpsTargetPriority.HighValue &&
                                            bestMaxTier >= AirOpsSamThreatTier.MediumAreaSam;
            int desiredJamCount = AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(
                bestMaxTier, isHighValueDefendedNaval, bestPooledJamCount);

            // Evaluate 1-tanker vs. 2-tanker support if any selected main wing or participating support element needs refueling.
            bool anyNeedsTanker = false;
            AerialRefuelingEquipment primaryReceiverEq = null;
            for (int w = 0; w < _scratchSelectedIndices.Count; w++)
            {
                BaseEval ev = _bestBaseEvals[_scratchSelectedIndices[w]];
                if (ev.ChosenReach.RequiresTanker)
                {
                    anyNeedsTanker = true;
                    if (primaryReceiverEq == null && ev.ChosenReceiverEq != null)
                        primaryReceiverEq = ev.ChosenReceiverEq;
                }
            }
            for (int i = 0; i < _bestBaseEvals.Count; i++)
            {
                BaseEval ev = _bestBaseEvals[i];
                if (desiredJamCount > 0 && ev.HasJam && ev.JamReach.RequiresTanker)
                {
                    float jamSec = ComputeReadyPlusTransitSec(ev.DistNm, 40f, ev.JamCruiseKt, ev.JamSpotSec, 0f, ev.JamReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(bestAnchorReadySec, jamSec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                    {
                        anyNeedsTanker = true;
                        if (primaryReceiverEq == null && ev.JamReceiverEq != null)
                            primaryReceiverEq = ev.JamReceiverEq;
                    }
                }
                if (bestMaxTier >= AirOpsSamThreatTier.MediumAreaSam && ev.HasArm && ev.AssignedKind != AirOpsStrikeKind.Sead && ev.SeadReach.RequiresTanker)
                {
                    float seadSec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(bestAnchorReadySec, seadSec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                    {
                        anyNeedsTanker = true;
                        if (primaryReceiverEq == null && ev.SeadReceiverEq != null)
                            primaryReceiverEq = ev.SeadReceiverEq;
                    }
                }
            }

            bool hasForwardTankerPlan = false;
            bool useLoneTankerForward = false;
            Aircraft reusableForwardTanker = null;
            TankerLaunchOption launchForwardTanker = default;
            if (anyNeedsTanker)
            {
                int compatibleTankers = AewAndTankerSupportPatch.CountAvailableCompatibleTankers(tf, primaryReceiverEq);
                bool anyCapNearJoker = AewAndTankerSupportPatch.IsAnyFriendlyCapOrRecoveryNearJoker(tf);
                bool canPushForward = AirOpsTotAndMarshalMath.CanPushLoneTankerForward(compatibleTankers, anyCapNearJoker);

                if (!canPushForward)
                {
                    string tankerReason = compatibleTankers == 1
                        ? "Lone tanker held aft because friendly CAP/recovery aircraft are near joker"
                        : "No compatible tanker available for tanker-extended CSG package";
                    AirOpsRuntimeState.RecordScrub(airbase, now, tankerReason);
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalTanker,
                        compatibleTankers == 1 ? "TANKER_HOLD_AFT_CAP_JOKER" : "TANKER_UNAVAILABLE",
                        bestLatencySec, cadenceSec, difficulty, tankerReason);
                    AirOpsPlugin.Log?.LogInfo($"[AirOps] {airbase.getUIDAndName()}: deferred strike — {tankerReason}.");
                    _bestBaseEvals.Clear();
                    _bestClusterUids.Clear();
                    _scratchSelectedIndices.Clear();
                    nextAllowedTime = now + scrubCooldownSec;
                    return true;
                }

                useLoneTankerForward = compatibleTankers == 1;
                if (useLoneTankerForward)
                {
                    reusableForwardTanker = AewAndTankerSupportPatch.FindBestAirborneCompatibleTanker(
                        tf, primaryReceiverEq, preferNonForward: true);
                    if (reusableForwardTanker != null)
                    {
                        // Never yank the lone tanker off another active package's forward assignment.
                        if (!AewAndTankerSupportPatch.IsTankerAssignedForward(reusableForwardTanker.UniqueID))
                            hasForwardTankerPlan = true;
                        else
                            reusableForwardTanker = null;
                    }
                    else if (AewAndTankerSupportPatch.TryFindEmbarkedCompatibleTanker(
                        tf, primaryReceiverEq, out ObjectBase tBase, out VehicleTypeOnBoard tVtob,
                        out Loadout tLoadout, out Squadron tSq))
                    {
                        launchForwardTanker = new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq };
                        hasForwardTankerPlan = true;
                    }
                }
                else
                {
                    // 2+ tankers: keep aft tanker for CAP/recovery and prefer an unassigned forward tanker.
                    Aircraft freeAirborne = AewAndTankerSupportPatch.FindBestAirborneCompatibleTanker(
                        tf, primaryReceiverEq, preferNonForward: true);
                    if (freeAirborne != null && !AewAndTankerSupportPatch.IsTankerAssignedForward(freeAirborne.UniqueID) &&
                        HasAlternateAftTankerIfRelocated(tf, primaryReceiverEq, freeAirborne.UniqueID))
                    {
                        reusableForwardTanker = freeAirborne;
                        hasForwardTankerPlan = true;
                    }
                    else if (AewAndTankerSupportPatch.TryFindEmbarkedCompatibleTanker(
                        tf, primaryReceiverEq, out ObjectBase tBase, out VehicleTypeOnBoard tVtob,
                        out Loadout tLoadout, out Squadron tSq))
                    {
                        launchForwardTanker = new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq };
                        hasForwardTankerPlan = true;
                    }
                }

                if (!hasForwardTankerPlan)
                {
                    string tankerPendingReason = "Compatible forward tanker unavailable or already tasked; deferring tanker-extended package";
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalTanker,
                        "TANKER_FORWARD_DEFER", bestLatencySec, cadenceSec, difficulty, tankerPendingReason);
                    _bestBaseEvals.Clear();
                    _bestClusterUids.Clear();
                    _scratchSelectedIndices.Clear();
                    nextAllowedTime = now + Math.Max(30.0, scrubCooldownSec * 0.5);
                    return true;
                }
            }

            // Lock shared package TOT once across main wings and participating support elements.

            int leadSelectedPos = PickLeadSelectedPosition(_bestBaseEvals, _scratchSelectedIndices, bestAnchorEvalIndex);
            ObjectBase leadBase = _bestBaseEvals[_scratchSelectedIndices[leadSelectedPos]].Base;
            GeoPosition forwardTankerPos = ComputeForwardTankerOrbitPos(leadBase, bestTargetGeoPos, bestMaxSamRangeNm);

            // If reusing an airborne tanker, verify relocation succeeds before committing tanker-extended strikes.
            int assignedForwardTankerUid = 0;
            bool airborneTankerRelocated = false;
            if (anyNeedsTanker && hasForwardTankerPlan && reusableForwardTanker != null)
            {
                if (!AewAndTankerSupportPatch.TryRelocateTankerOrbit(reusableForwardTanker, forwardTankerPos))
                {
                    if (useLoneTankerForward)
                    {
                        string busyReason = "Lone tanker busy refueling/evading — deferring forward strike push";
                        AiEfficiencyTelemetry.RecordOperationalDecision(
                            tf, actorName, AiDecisionDomain.OperationalTanker,
                            "TANKER_LONE_BUSY_DEFER", bestLatencySec, cadenceSec, difficulty, busyReason);
                        _bestBaseEvals.Clear();
                        _bestClusterUids.Clear();
                        _scratchSelectedIndices.Clear();
                        nextAllowedTime = now + Math.Max(30.0, scrubCooldownSec * 0.5);
                        return true;
                    }
                }
                else
                {
                    assignedForwardTankerUid = reusableForwardTanker.UniqueID;
                    airborneTankerRelocated = true;
                }
            }

            // Run full Option A capability-driven atomic dry-run BEFORE creating the package state
            // or launching a forward tanker, so failed dry-runs never leak empty packages.
            bool bestIsLand = bestSeed is LandUnit;
            AirOpsTargetDomain bestDomain = bestIsLand ? AirOpsTargetDomain.Land : AirOpsTargetDomain.Naval;
            int desiredStrikerCount = Math.Max(2, bestWingCount * 2);
            if (bestDecision.SelectedKind == AirOpsStrikeKind.Missile)
            {
                desiredStrikerCount = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
                    bestMaxTier, Math.Max(1, _bestClusterUids.Count),
                    bestPriority >= AirOpsTargetPriority.HighValue,
                    desiredStrikerCount, 36, Math.Max(1, bestWingCount), 36);
            }
            float desiredSeadWeight = bestDecision.SelectedKind == AirOpsStrikeKind.Sead
                ? (bestMaxTier == AirOpsSamThreatTier.HeavyAreaSam ? AirOpsStrikePlanMath.MinSeadMassForHeavySam : 2f)
                : (bestMaxTier >= AirOpsSamThreatTier.HeavyAreaSam ? 4f : (bestMaxTier == AirOpsSamThreatTier.MediumAreaSam ? 2f : 0f));
            bool airThreatForEscort = (!bestIsLand && bestPriority >= AirOpsTargetPriority.HighValue) || bestMaxTier >= AirOpsSamThreatTier.MediumAreaSam;
            float desiredEscortCredit = airThreatForEscort
                ? AiSupportAndStrikeMath.ComputeEscortPackageSize(desiredStrikerCount, true, true)
                : 0f;

            CollectOperationalBases(tf, _scratchBases);
            bool allocOk = AirOpsPackageAllocator.TryAllocatePackage(
                tf, _scratchBases, bestSeedPos, bestDomain, bestMaxTier, bestMaxSamRangeNm,
                bestDecision.SelectedKind, desiredStrikerCount, desiredJamCount, desiredSeadWeight,
                desiredEscortCredit, isDark, timingsMult, _packageAllocResult);
            _scratchBases.Clear();

            if (!allocOk)
            {
                int turningSoon = CountTurningAroundStrikeAircraft(
                    tf, bestDomain, isDark, timingsMult, AirWingAllocatorMath.MaxLookaheadWaitSec);
                if (turningSoon > 0 &&
                    AirOpsRuntimeState.TryGetOrStartLookaheadHold(
                        tfId, bestClusterKey, now, AirWingAllocatorMath.MaxLookaheadWaitSec, timingsMult,
                        _packageAllocResult.FailureReason, _packageAllocResult.AllocatedStrikerCount, turningSoon, out LookaheadHoldState holdState))
                {
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, actorName, AiDecisionDomain.OperationalAto,
                        "WAVE_HOLD_LOOKAHEAD", now - holdState.FirstHoldTimeSec,
                        AirWingAllocatorMath.ComputeEffectiveLookaheadWaitSec(AirWingAllocatorMath.MaxLookaheadWaitSec, timingsMult),
                        difficulty,
                        $"Hold cluster {bestClusterKey}: {_packageAllocResult.FailureReason}, turningAround={turningSoon}, deadline={holdState.DeadlineSec:0}s");
                    nextAllowedTime = Math.Min(nextAllowedTime, Math.Max(now + 15.0, holdState.DeadlineSec));
                    _bestBaseEvals.Clear();
                    _bestClusterUids.Clear();
                    _scratchSelectedIndices.Clear();
                    return true;
                }

                AirOpsRuntimeState.RecordScrub(airbase, now, _packageAllocResult.FailureReason);
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    tf, actorName, AiDecisionDomain.OperationalAto,
                    "ALLOC_DRYRUN_HOLD", bestLatencySec, cadenceSec, difficulty, _packageAllocResult.FailureReason);
                _bestBaseEvals.Clear();
                _bestClusterUids.Clear();
                _scratchSelectedIndices.Clear();
                nextAllowedTime = now + scrubCooldownSec;
                return true;
            }

            double lockedTotSec = ComputeLockedPackageTotSec(
                now, _bestBaseEvals, _scratchSelectedIndices, bestAnchorReadySec, bestMaxTier, desiredJamCount,
                out AirOpsElementSchedule jamSchedule, out AirOpsElementSchedule seadSchedule);

            // Recompute lockedTotSec from the actual allocated wings so MainStrike, Jam, and SEAD
            // share one consistent TOT timeline (preventing default 0.0 support deck-release leaks).
            if (_packageAllocResult.MainWings.Count > 0)
            {
                double allocTot = now + 120.0;
                for (int mw = 0; mw < _packageAllocResult.MainWings.Count; mw++)
                {
                    AllocatedWingPlan wp = _packageAllocResult.MainWings[mw];
                    float dNm = Vector3.Distance(wp.PrimaryBase.transform.position, bestSeedPos) * AirOpsReachMath.NmiPerUnity;
                    float wepSec = EstimateWeaponFlightSec(wp.PlannedStandoffNm, DefaultMissileSpeedKt);
                    float sec = ComputeReadyPlusTransitSec(dNm, wp.PlannedStandoffNm, wp.PlannedCruiseKt, wp.PlannedSpotSec, wepSec, wp.RequiresTanker);
                    if (now + sec > allocTot)
                        allocTot = now + sec;
                }
                for (int jw = 0; jw < _packageAllocResult.JamWings.Count; jw++)
                {
                    AllocatedWingPlan wp = _packageAllocResult.JamWings[jw];
                    float dNm = Vector3.Distance(wp.PrimaryBase.transform.position, bestSeedPos) * AirOpsReachMath.NmiPerUnity;
                    float sec = ComputeReadyPlusTransitSec(dNm, 40f, wp.PlannedCruiseKt, wp.PlannedSpotSec, 0f, wp.RequiresTanker);
                    double minJamTot = now + sec + AirOpsTotAndMarshalMath.JamLeadBeforeTotSec;
                    if (minJamTot > allocTot)
                        allocTot = minJamTot;
                }
                for (int sw = 0; sw < _packageAllocResult.SeadWings.Count; sw++)
                {
                    AllocatedWingPlan wp = _packageAllocResult.SeadWings[sw];
                    float dNm = Vector3.Distance(wp.PrimaryBase.transform.position, bestSeedPos) * AirOpsReachMath.NmiPerUnity;
                    float wepSec = EstimateWeaponFlightSec(wp.PlannedStandoffNm, 1200f);
                    float sec = ComputeReadyPlusTransitSec(dNm, wp.PlannedStandoffNm, wp.PlannedCruiseKt, wp.PlannedSpotSec, wepSec, wp.RequiresTanker);
                    double minSeadTot = now + sec + AirOpsTotAndMarshalMath.SeadLeadBeforeTotSec;
                    if (minSeadTot > allocTot)
                        allocTot = minSeadTot;
                }
                lockedTotSec = allocTot;
            }

            AtoPackageState pkg = AirOpsRuntimeState.CreatePackage(
                tfId, lockedTotSec, now, bestMaxTier, _bestClusterUids);
            pkg.EwAxisCount = (desiredJamCount >= 4 || (desiredJamCount >= 2 && _scratchSelectedIndices.Count >= 2))
                ? 2
                : (desiredJamCount > 0 ? 1 : 0);
            pkg.UsedLoneTankerForward = anyNeedsTanker && useLoneTankerForward;
            pkg.ForwardTankerUid = assignedForwardTankerUid;

            GeoPosition leadAftOrbit = AewAndTankerSupportPatch.ComputeAftOrbitPos(leadBase);
            if (airborneTankerRelocated && assignedForwardTankerUid > 0)
            {
                AewAndTankerSupportPatch.RegisterActiveForwardTanker(
                    assignedForwardTankerUid, pkg.PackageId, leadBase.UniqueID, useLoneTankerForward, leadAftOrbit);
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    tf, actorName, AiDecisionDomain.OperationalTanker,
                    useLoneTankerForward ? "TANKER_LONE_PUSH_FORWARD" : "TANKER_DEDICATED_RELOCATE_FORWARD",
                    bestLatencySec, cadenceSec, difficulty,
                    $"Assigned airborne tanker {assignedForwardTankerUid} forward for package {pkg.PackageId}");
            }
            else if (anyNeedsTanker && hasForwardTankerPlan && launchForwardTanker.Base != null)
            {
                TryLaunchForwardTanker(
                    launchForwardTanker, forwardTankerPos, pkg.PackageId, useLoneTankerForward, now,
                    tf, actorName, bestLatencySec, cadenceSec, difficulty);
            }

            // Upfront atomic spawn of ALL allocated package elements (MainStrike sibling wings + Jam + SEAD).
            bool useUpfrontOptionA = _packageAllocResult.MainWings.Count > 0;
            if (useUpfrontOptionA)
            {
                AirStrike leadStrike = null;
                int mainCount = _packageAllocResult.MainWings.Count;
                for (int mw = 0; mw < mainCount; mw++)
                {
                    AllocatedWingPlan wp = _packageAllocResult.MainWings[mw];
                    bool isLead = mw == 0;
                    int bearingOffsetDeg = (int)Math.Round(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(mw, mainCount));
                    float distNm = Vector3.Distance(wp.PrimaryBase.transform.position, bestSeedPos) * AirOpsReachMath.NmiPerUnity;
                    float distToReleaseNm = Math.Max(0f, distNm - wp.PlannedStandoffNm);
                    float wepFlightSec = EstimateWeaponFlightSec(wp.PlannedStandoffNm, DefaultMissileSpeedKt);
                    AirOpsElementSchedule sched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
                        lockedTotSec, AirOpsPackageElementKind.MainStrike, distToReleaseNm,
                        wp.PlannedCruiseKt, wepFlightSec, 0f, wp.PlannedSpotSec);

                    AirStrike strike = new AirStrike
                    {
                        _type = wp.StrikeType,
                        _airstrikeRadius = bestClusterRadiusNm * AirOpsReachMath.UnityPerNmi,
                        _targetGeoPos = bestTargetGeoPos,
                        _airstrikeBearingOffset = bearingOffsetDeg,
                        _allowPartial = wp.PrimaryBase._obp?._flightDeck?._allowPartialAirstrikes ?? true,
                        _skipReadyUp = false,
                        _allowLarge = true,
                        _airstrikeChosenLoadout = wp.Launches.Count > 0 ? wp.Launches[0].LoadoutName : string.Empty
                    };
                    strike._participatingAirBases.Add(wp.PrimaryBase);
                    strike._initialTargets.Add(bestSeed);

                    var launchesCopy = new List<AirOpsPreAssignedLaunch>(wp.Launches.Count + (isLead ? _packageAllocResult.EscortLaunches.Count : 0));
                    for (int li = 0; li < wp.Launches.Count; li++)
                    {
                        launchesCopy.Add(wp.Launches[li]);
                        if (!strike._airstrikeVehicleTypesToLaunch.Contains(wp.Launches[li].VtobFileName))
                            strike._airstrikeVehicleTypesToLaunch.Add(wp.Launches[li].VtobFileName);
                    }
                    if (isLead)
                    {
                        for (int ei = 0; ei < _packageAllocResult.EscortLaunches.Count; ei++)
                            launchesCopy.Add(_packageAllocResult.EscortLaunches[ei]);
                    }

                    AirOpsRuntimeState.MarkAtoPlanned(strike, wp.RequiresTanker, bestDecision.Reason, 0);
                    AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                    if (tag != null)
                    {
                        tag.PackageId = pkg.PackageId;
                        tag.IsPackageLead = isLead;
                        tag.ElementKind = AirOpsPackageElementKind.MainStrike;
                        tag.AssignedBearingOffsetDeg = bearingOffsetDeg;
                        tag.HasAssignedBearingOffset = true;
                        tag.LockedTotSec = lockedTotSec;
                        tag.ScheduledDeckReleaseSec = sched.DeckReleaseTimeSec;
                        tag.ScheduledPushTimeSec = sched.PushTimeSec;
                        tag.MaxHoldDeadlineSec = Math.Max(now + 600.0, sched.DeckReleaseTimeSec + AirOpsTotAndMarshalMath.MaxSupportWaitTimeoutSec);
                        tag.PlannedSamTier = bestMaxTier;
                        tag.IsMultiAxisPackage = mainCount >= 2;
                        tag.AssignedTankerUid = assignedForwardTankerUid;
                        tag.PlannedWeaponFlightSec = wepFlightSec;
                        tag.PlannedStandoffNm = wp.PlannedStandoffNm;
                        tag.PlannedCruiseSpeedKt = wp.PlannedCruiseKt;
                        tag.PreferredLoadoutName = strike._airstrikeChosenLoadout;
                        tag.PlannedMainWingCount = mainCount;
                        tag.PreAssignedLaunches = launchesCopy;
                        tag.HasUpfrontAllocatedSupport = true;
                        tag.HasPreAssignedEscorts = true;
                    }

                    tf._airStrikes.Add(strike);
                    strike.init();
                    AirOpsRuntimeState.AttachStrikeToPackage(pkg, strike, AirOpsPackageElementKind.MainStrike, isLead);
                    if (wp.RequiresTanker)
                        EnableTankerRelianceOnStrike(strike);
                    AirOpsRuntimeState.RecordPlannedStrike(wp.PrimaryBase, now, bestDecision.SelectedKind, bestDecision.Reason);
                    if (isLead)
                        leadStrike = strike;
                }

                // Upfront-spawn Jam & SEAD elements linked to the lead MainStrike wing.
                int leadBearingOffsetDeg = leadStrike != null ? leadStrike._airstrikeBearingOffset : 0;
                if (leadStrike != null)
                {
                    SpawnUpfrontSupportWings(
                        tf, pkg, leadStrike, _packageAllocResult.JamWings,
                        AirOpsPackageElementKind.Jam, bestSeed, bestTargetGeoPos, bestClusterRadiusNm,
                        bestMaxTier, lockedTotSec, assignedForwardTankerUid, now, jamSchedule, leadBearingOffsetDeg);
                    SpawnUpfrontSupportWings(
                        tf, pkg, leadStrike, _packageAllocResult.SeadWings,
                        AirOpsPackageElementKind.Sead, bestSeed, bestTargetGeoPos, bestClusterRadiusNm,
                        bestMaxTier, lockedTotSec, assignedForwardTankerUid, now, seadSchedule, leadBearingOffsetDeg);
                }

                // Only apply the full post-strike cooldown to this triggering airbase if it actually
                // contributed aircraft to the Option A package; an LHA/LHD that merely coordinated a
                // sibling CVN's standoff strike stays free to launch its own organic AV-8A/AH-1T sorties.
                bool airbaseContributed = false;
                for (int mw = 0; mw < _packageAllocResult.MainWings.Count; mw++)
                {
                    if (_packageAllocResult.MainWings[mw].PrimaryBase == airbase) { airbaseContributed = true; break; }
                }
                if (!airbaseContributed)
                {
                    for (int jw = 0; jw < _packageAllocResult.JamWings.Count; jw++)
                    {
                        if (_packageAllocResult.JamWings[jw].PrimaryBase == airbase) { airbaseContributed = true; break; }
                    }
                }
                if (!airbaseContributed)
                {
                    for (int sw = 0; sw < _packageAllocResult.SeadWings.Count; sw++)
                    {
                        if (_packageAllocResult.SeadWings[sw].PrimaryBase == airbase) { airbaseContributed = true; break; }
                    }
                }
                if (!airbaseContributed)
                {
                    for (int ew = 0; ew < _packageAllocResult.EscortLaunches.Count; ew++)
                    {
                        if (_packageAllocResult.EscortLaunches[ew].AirbaseUid == airbase.UniqueID) { airbaseContributed = true; break; }
                    }
                }

                AirOpsRuntimeState.ClearLookaheadHold(tfId, bestClusterKey);
                AiEfficiencyTelemetry.RecordSortieOutcome(
                    tf, viableLaunched: true, suicideScrubbed: false, bingoOrMarshalAbort: false, alert5Violation: false);
                AiEfficiencyTelemetry.RecordOperationalDecision(
                    tf, actorName, AiDecisionDomain.OperationalAto,
                    mainCount > 1 ? "CSG_PACKAGE_PLAN" : "STRIKE_PLAN",
                    bestLatencySec, cadenceSec, difficulty,
                    $"Option A Pkg #{pkg.PackageId} ({mainCount} main, {_packageAllocResult.JamWings.Count} jam, {_packageAllocResult.SeadWings.Count} sead, esc={_packageAllocResult.AllocatedEscortCount}, swingCredit={_packageAllocResult.SwingEscortCreditUsed:0.0}, tot={lockedTotSec:0}s)");

                nextAllowedTime = airbaseContributed
                    ? now + AirOpsStrikePlanMath.ComputeDynamicCooldownSec(
                        bestDecision.CooldownTier == AirOpsCooldownTier.ScrubOrUnreachable ? AirOpsCooldownTier.SmallOrSead : bestDecision.CooldownTier,
                        timingsMult, CountRemainingStrikeAircraft(airbase._obp._flightDeck), Math.Max(4, _packageAllocResult.AllocatedStrikerCount))
                    : now + Math.Min(120.0, scrubCooldownSec);
                _packageAllocResult.Clear();
                _bestBaseEvals.Clear();
                _bestClusterUids.Clear();
                _scratchSelectedIndices.Clear();
                _scratchSupportOnlyBases.Clear();
                return true;
            }

            // Collect support-only sibling bases (within 1200 s delta) onto the lead wing so support draws from them.
            CollectSupportOnlyBases(_bestBaseEvals, _scratchSelectedIndices, bestAnchorReadySec, _scratchSupportOnlyBases);

            int totalWings = _scratchSelectedIndices.Count;
            bool isMultiAxis = totalWings >= 2;
            int totalSeadWings = CountSelectedSeadWings(_bestBaseEvals, _scratchSelectedIndices);
            int remainingHeavySead = bestDecision.SelectedKind == AirOpsStrikeKind.Sead
                ? (bestMaxTier == AirOpsSamThreatTier.HeavyAreaSam
                    ? Math.Min(bestPooledSeadCount, AirOpsStrikePlanMath.MinSeadMassForHeavySam)
                    : Math.Min(bestPooledSeadCount, Math.Max(2, totalSeadWings * 2)))
                : 0;

            int minRemainingReady = int.MaxValue;
            for (int w = 0; w < totalWings; w++)
            {
                BaseEval ev = _bestBaseEvals[_scratchSelectedIndices[w]];
                bool isPackageLead = w == leadSelectedPos;
                int bearingOffsetDeg = (int)Math.Round(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(w, totalWings));

                float distToReleaseNm = Math.Max(0f, ev.DistNm - ev.ChosenStandoffNm);
                AirOpsElementSchedule sched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
                    lockedTotSec,
                    AirOpsPackageElementKind.MainStrike,
                    distToReleaseNm,
                    ev.ChosenCruiseKt,
                    ev.ChosenWeaponFlightSec,
                    ev.OutboundRefuelSec,
                    ev.ChosenSpotSec);

                double maxHoldDeadlineSec = Math.Max(
                    now + 600.0,
                    sched.DeckReleaseTimeSec + AirOpsTotAndMarshalMath.MaxSupportWaitTimeoutSec);

                int wingSeadRequest = 0;
                if (ev.AssignedKind == AirOpsStrikeKind.Sead && remainingHeavySead > 0)
                {
                    wingSeadRequest = Math.Min(ev.SeadAircraftCount, remainingHeavySead);
                    remainingHeavySead -= wingSeadRequest;
                }

                AirStrike.Type strikeType = ev.AssignedKind switch
                {
                    AirOpsStrikeKind.Missile => AirStrike.Type.Missile,
                    AirOpsStrikeKind.Sead => AirStrike.Type.SEAD,
                    _ => AirStrike.Type.Bomb
                };

                AirStrike strike = new AirStrike
                {
                    _type = strikeType,
                    _airstrikeRadius = bestClusterRadiusNm * AirOpsReachMath.UnityPerNmi,
                    _targetGeoPos = bestTargetGeoPos,
                    _airstrikeBearingOffset = bearingOffsetDeg,
                    _allowPartial = ev.Deck._allowPartialAirstrikes,
                    _skipReadyUp = false,
                    _allowLarge = true
                };
                strike._participatingAirBases.Add(ev.Base);
                if (isPackageLead)
                {
                    for (int s = 0; s < _scratchSupportOnlyBases.Count; s++)
                    {
                        ObjectBase supBase = _scratchSupportOnlyBases[s];
                        if (supBase != null && !strike._participatingAirBases.Contains(supBase))
                            strike._participatingAirBases.Add(supBase);
                    }
                }
                strike._initialTargets.Add(bestSeed);

                // Pre-assign all ATO package metadata BEFORE strike.init() so AssigningAircraft / Launch hooks see them.
                AirOpsRuntimeState.MarkAtoPlanned(strike, ev.ChosenReach.RequiresTanker, bestDecision.Reason, wingSeadRequest);
                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
                if (tag != null)
                {
                    tag.PackageId = pkg.PackageId;
                    tag.IsPackageLead = isPackageLead;
                    tag.ElementKind = AirOpsPackageElementKind.MainStrike;
                    tag.AssignedBearingOffsetDeg = bearingOffsetDeg;
                    tag.HasAssignedBearingOffset = true;
                    tag.NeedsOutboundRefuelLeg = ev.NeedsOutboundRefuel;
                    tag.LockedTotSec = lockedTotSec;
                    tag.ScheduledDeckReleaseSec = sched.DeckReleaseTimeSec;
                    tag.ScheduledPushTimeSec = sched.PushTimeSec;
                    tag.MaxHoldDeadlineSec = maxHoldDeadlineSec;
                    tag.PlannedSamTier = bestMaxTier;
                    tag.RequestedJamAircraft = isPackageLead ? desiredJamCount : 0;
                    tag.IsMultiAxisPackage = isMultiAxis;
                    tag.AssignedTankerUid = assignedForwardTankerUid;
                    tag.PlannedWeaponFlightSec = ev.ChosenWeaponFlightSec;
                    tag.PlannedStandoffNm = ev.ChosenStandoffNm;
                    tag.PlannedCruiseSpeedKt = ev.ChosenCruiseKt;
                    tag.PreferredLoadoutName = ev.ChosenLoadoutName ?? string.Empty;
                    tag.PlannedMainWingCount = totalWings;
                    tag.HasPreAssignedEscorts = false;
                    tag.HasUpfrontAllocatedSupport = false;
                }

                tf._airStrikes.Add(strike);
                strike.init();

                // Attach AFTER strike.init() so 0-based strike._id and _ownTaskforce are assigned.
                AirOpsRuntimeState.AttachStrikeToPackage(pkg, strike, AirOpsPackageElementKind.MainStrike, isPackageLead);
                AirOpsRuntimeState.ClearLookaheadHold(tfId, bestClusterKey);

                if (ev.ChosenReach.RequiresTanker)
                    EnableTankerRelianceOnStrike(strike);

                AirOpsRuntimeState.RecordPlannedStrike(ev.Base, now, ev.AssignedKind, bestDecision.Reason);
                AiEfficiencyTelemetry.RecordSortieOutcome(
                    tf, viableLaunched: true, suicideScrubbed: false, bingoOrMarshalAbort: false, alert5Violation: false);

                int remaining = CountRemainingStrikeAircraft(ev.Deck);
                if (remaining < minRemainingReady)
                    minRemainingReady = remaining;

                AirOpsPlugin.Log?.LogInfo(
                    $"[AirOps] Pkg #{pkg.PackageId} wing {w + 1}/{totalWings} ({ev.Base.getUIDAndName()}): {strikeType} vs {bestSeed.DisplayNameShort} " +
                    $"({ev.DistNm:0} nmi, axis={bearingOffsetDeg:+#;-#;0}°, tot={lockedTotSec:0}s, push={sched.PushTimeSec:0}s, " +
                    $"rel={sched.DeckReleaseTimeSec:0}s, tanker={ev.ChosenReach.RequiresTanker}, outRefuel={ev.NeedsOutboundRefuel}, lead={isPackageLead})");
            }

            float cooldownSec = bestDecision.CooldownTier == AirOpsCooldownTier.ScrubOrUnreachable
                ? AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(bestDecision.CooldownSeconds, difficulty)
                : AirOpsStrikePlanMath.ComputeDynamicCooldownSec(
                    bestDecision.CooldownTier, timingsMult, minRemainingReady == int.MaxValue ? 0 : minRemainingReady, Math.Max(4, totalWings * 2));
            nextAllowedTime = now + cooldownSec;

            AiEfficiencyTelemetry.RecordOperationalDecision(
                tf, actorName, AiDecisionDomain.OperationalAto,
                totalWings > 1 ? "CSG_PACKAGE_PLAN" : "STRIKE_PLAN",
                bestLatencySec, cadenceSec, difficulty,
                $"Pkg #{pkg.PackageId} ({totalWings} wing(s), jamReq={desiredJamCount}, tot={lockedTotSec:0}s, jamArr={jamSchedule.ArrivalTimeSec:0}s, seadArr={seadSchedule.ArrivalTimeSec:0}s) — {bestDecision.Reason}");

            _bestBaseEvals.Clear();
            _bestClusterUids.Clear();
            _scratchSelectedIndices.Clear();
            _scratchSupportOnlyBases.Clear();
            return true;
        }

        internal static void EnableTankerRelianceOnStrike(AirStrike strike)
        {
            if (strike == null || AirOpsRuntimeState.IsScriptedStrike(strike))
                return;
            if (strike._ownTaskforce == Globals._playerTaskforce)
                return;

            TacticalDoctrine doctrine = strike._attackFormation?.TacticalDoctrine;
            if (doctrine?.AircraftFuelRange != null)
                doctrine.AircraftFuelRange.Value = TacticalDoctrine.FuelRangeRule.AllowTankerReliance;

            if (strike._escortFighters != null)
            {
                for (int i = 0; i < strike._escortFighters.Count; i++)
                {
                    TacticalDoctrine escortDoc = strike._escortFighters[i]?.Formation?.TacticalDoctrine;
                    if (escortDoc?.AircraftFuelRange != null)
                        escortDoc.AircraftFuelRange.Value = TacticalDoctrine.FuelRangeRule.AllowTankerReliance;
                }
            }
        }

        internal static bool HasActiveOrPendingTanker(Taskforce tf, FlightDeck deck)
        {
            return AewAndTankerSupportPatch.CountAvailableCompatibleTankers(tf, receiverEq: null) > 0;
        }

        /// <summary>
        /// Gates non-Tanker-role buddy-tanker auto-launch to prevent stealing the deck's last
        /// unreserved CAP or primary strike airframes. Critical low-fuel rescue always overrides.
        /// </summary>
        internal static bool AllowBuddyTankerAutoLaunch(
            Taskforce tf,
            FlightDeck deck,
            VehicleTypeOnBoard vtob,
            bool anyCriticalLowFuelAirborne)
        {
            if (anyCriticalLowFuelAirborne)
                return true;
            if (tf == null || deck?._baseObject == null || vtob == null)
                return true;
            if (vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker))
                return true;

            ObjectBase airbase = deck._baseObject;
            double now = GameTime.missionElapsedTime;
            bool isFighter = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter);
            if (isFighter)
            {
                int routineAvail = Patches.CapAndAlertPatch.GetAvailableRoutineFighters(airbase);
                if (routineAvail <= 1)
                {
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, airbase.DisplayNameShort ?? airbase.name, AiDecisionDomain.OperationalTanker,
                        "BUDDY_TANKER_DEFER", -1.0,
                        AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty),
                        Globals._currentDificulty,
                        $"Deferred buddy-tanker {vtob._fileName}: would consume scarce CAP/Alert-5 reserve (routineAvail={routineAvail})");
                    return false;
                }
            }

            int strikeAvail = CountRemainingStrikeAircraft(deck);
            if (strikeAvail <= 2)
            {
                bool hasHold = AirOpsRuntimeState.HasActiveLookaheadHoldForTaskforce(
                    AirOpsRuntimeState.GetTaskforceId(tf), now, out _, out _);
                bool hasPlottedHostile = false;
                if (!hasHold && tf.PlottingTable?.LocalVehicles != null)
                {
                    foreach (KeyValuePair<ObjectBase, Vehicle> kv in tf.PlottingTable.LocalVehicles)
                    {
                        ObjectBase c = kv.Key;
                        Vehicle tr = kv.Value;
                        if (c == null || c.IsDestroyed || tr == null || tr.IsDormant.Value || !tr.IsClassified)
                            continue;
                        if ((c is Vessel || c is LandUnit) && c._taskforce != null &&
                            tf.RelationshipTo(c._taskforce) == RelationsState.Hostile)
                        {
                            hasPlottedHostile = true;
                            break;
                        }
                    }
                }
                if (hasHold || hasPlottedHostile)
                {
                    AiEfficiencyTelemetry.RecordOperationalDecision(
                        tf, airbase.DisplayNameShort ?? airbase.name, AiDecisionDomain.OperationalTanker,
                        "BUDDY_TANKER_DEFER", -1.0,
                        AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty),
                        Globals._currentDificulty,
                        $"Deferred buddy-tanker {vtob._fileName}: would starve pending strike pool (strikeAvail={strikeAvail})");
                    return false;
                }
            }

            return true;
        }

        private static bool IsAmphibiousDeckWithoutStandoff(ObjectBase airbase)
        {
            if (airbase == null)
                return false;

            // Sea Power tags LHA/VSTOL decks (usn_lha_tarawa, rn_cvs_invincible, rn_cv_centaur) as Role=Landing,CVS.
            // Keep Carrier/CVL excluded; any CVS carrying >= 30 nmi standoff AShM/ARM is released below.
            bool isAmphib = airbase.HasRole(ObjectBaseParameters.UnitRoles.Landing) &&
                            !airbase.HasRole(ObjectBaseParameters.UnitRoles.Carrier) &&
                            !airbase.HasRole(ObjectBaseParameters.UnitRoles.CVL);
            if (!isAmphib)
                return false;

            FlightDeck deck = airbase._obp?._flightDeck;
            if (deck?._vehiclesOnBoard == null)
                return true;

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
                    if (AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(
                        airbase, vtob, ld, allowHelicopter: false,
                        isDark: SensorUtils.IsTooDarkForVisualOnlySensors(), targetTerrainAltM: 0f,
                        out LoadoutReachProfile prof) &&
                        prof.IsAmphibiousCapableStandoff)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private static void SpawnUpfrontSupportWings(
            Taskforce tf,
            AtoPackageState pkg,
            AirStrike leadStrike,
            List<AllocatedWingPlan> wings,
            AirOpsPackageElementKind kind,
            ObjectBase seedTarget,
            GeoPosition targetGeoPos,
            float clusterRadiusNm,
            AirOpsSamThreatTier samTier,
            double lockedTotSec,
            int assignedTankerUid,
            double now,
            AirOpsElementSchedule sched,
            int leadBearingOffsetDeg)
        {
            if (wings == null || wings.Count == 0)
                return;

            for (int i = 0; i < wings.Count; i++)
            {
                AllocatedWingPlan wp = wings[i];
                int supportBearingOffset = kind == AirOpsPackageElementKind.Sead ? leadBearingOffsetDeg : 0;
                float supportWepFlightSec = kind == AirOpsPackageElementKind.Sead
                    ? EstimateWeaponFlightSec(wp.PlannedStandoffNm, 1200f)
                    : 0f;
                // Compute this support wing's own schedule against lockedTotSec so it never inherits
                // a default (0.0) deck-release timestamp and launch 20+ minutes ahead of MainStrike.
                float supportDistNm = Vector3.Distance(
                    wp.PrimaryBase.transform.position,
                    Utils.longLatToLocalV3(targetGeoPos, Globals._currentCenterTile)) * AirOpsReachMath.NmiPerUnity;
                float supportStandoffNm = kind == AirOpsPackageElementKind.Sead ? wp.PlannedStandoffNm : 40f;
                float supportDistToReleaseNm = Math.Max(0f, supportDistNm - supportStandoffNm);
                float supportRefuelSec = wp.RequiresTanker ? OutboundRefuelDurationSec : 0f;
                AirOpsElementSchedule wingSched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
                    lockedTotSec, kind, supportDistToReleaseNm, wp.PlannedCruiseKt,
                    supportWepFlightSec, supportRefuelSec, wp.PlannedSpotSec);
                if (wingSched.DeckReleaseTimeSec < now)
                {
                    wingSched = new AirOpsElementSchedule(
                        Math.Max(now, wingSched.PushTimeSec), now, wingSched.ArrivalTimeSec);
                }
                AirStrike supStrike = new AirStrike
                {
                    _type = wp.StrikeType,
                    _isSupportingAirstrike = true,
                    _parentAirStrike = leadStrike,
                    _airstrikeRadius = clusterRadiusNm * AirOpsReachMath.UnityPerNmi,
                    _targetGeoPos = targetGeoPos,
                    _airstrikeBearingOffset = supportBearingOffset,
                    _allowPartial = true,
                    _skipReadyUp = false,
                    _allowLarge = true,
                    _airstrikeChosenLoadout = wp.Launches.Count > 0 ? wp.Launches[0].LoadoutName : string.Empty
                };
                supStrike._participatingAirBases.Add(wp.PrimaryBase);
                supStrike._initialTargets.Add(seedTarget);

                var launchesCopy = new List<AirOpsPreAssignedLaunch>(wp.Launches.Count);
                for (int li = 0; li < wp.Launches.Count; li++)
                {
                    launchesCopy.Add(wp.Launches[li]);
                    if (!supStrike._airstrikeVehicleTypesToLaunch.Contains(wp.Launches[li].VtobFileName))
                        supStrike._airstrikeVehicleTypesToLaunch.Add(wp.Launches[li].VtobFileName);
                }

                AirOpsRuntimeState.MarkAtoPlanned(supStrike, wp.RequiresTanker, "Upfront support", 0);
                AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(supStrike);
                if (tag != null)
                {
                    tag.PackageId = pkg.PackageId;
                    tag.IsPackageLead = false;
                    tag.ElementKind = kind;
                    if (kind == AirOpsPackageElementKind.Sead)
                    {
                        // Align SEAD along the lead strike's ingress corridor rather than rolling a
                        // random +/-90 deg flank detour that makes SEAD arrive after MainStrike finishes.
                        tag.AssignedBearingOffsetDeg = supportBearingOffset;
                        tag.HasAssignedBearingOffset = true;
                    }
                    tag.LockedTotSec = lockedTotSec;
                    tag.ScheduledDeckReleaseSec = wingSched.DeckReleaseTimeSec;
                    tag.ScheduledPushTimeSec = wingSched.PushTimeSec;
                    tag.MaxHoldDeadlineSec = Math.Max(now + 600.0, wingSched.DeckReleaseTimeSec + AirOpsTotAndMarshalMath.MaxSupportWaitTimeoutSec);
                    tag.PlannedSamTier = samTier;
                    tag.AssignedTankerUid = assignedTankerUid;
                    tag.PlannedWeaponFlightSec = supportWepFlightSec;
                    tag.PlannedStandoffNm = wp.PlannedStandoffNm;
                    tag.PlannedCruiseSpeedKt = wp.PlannedCruiseKt;
                    tag.PreferredLoadoutName = supStrike._airstrikeChosenLoadout;
                    tag.PreAssignedLaunches = launchesCopy;
                    tag.HasUpfrontAllocatedSupport = true;
                    tag.HasPreAssignedEscorts = true;
                    tag.HasDualEwArmCapability = wp.HasDualEwArmCapability;
                }

                if (leadStrike._supportingAirstrikes != null)
                    leadStrike._supportingAirstrikes.Add(supStrike);
                tf._airStrikes.Add(supStrike);
                supStrike.init();
                AirOpsRuntimeState.AttachStrikeToPackage(pkg, supStrike, kind, isPackageLead: false);
                if (wp.RequiresTanker)
                    EnableTankerRelianceOnStrike(supStrike);
            }
        }

        private static float EstimateTaskforceMaxReachNm(List<ObjectBase> bases, bool isDark)
        {
            float bestReach = 0f;
            if (bases == null)
                return 0f;

            for (int b = 0; b < bases.Count; b++)
            {
                ObjectBase ab = bases[b];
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
                        if (AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(
                            ab, vtob, ld, allowHelicopter: false, isDark, 0f, out LoadoutReachProfile prof))
                        {
                            float r = AirOpsReachMath.ComputeUsableCombatRadiusNm(prof.OrganicCombatRadiusNm) + prof.MaxStandoffWeaponNm;
                            if (r > bestReach)
                                bestReach = r;
                        }
                    }
                }
            }
            return bestReach;
        }

        private static bool CheckEmergencyOverrideForCluster(
            List<Vector3> clusterPositions,
            ObjectBase friendlyBase,
            Vector3 targetPos,
            float enemyStaticAshmRangeNm,
            float targetDistNm,
            float maxPackageReachNm,
            bool targetOpeningRange,
            out float nearestClusterThreatNm)
        {
            nearestClusterThreatNm = targetDistNm;
            if (friendlyBase != null && clusterPositions != null && clusterPositions.Count > 0)
            {
                Vector3 basePos = friendlyBase.transform.position;
                float best = float.PositiveInfinity;
                for (int i = 0; i < clusterPositions.Count; i++)
                {
                    float distNm = Vector3.Distance(basePos, clusterPositions[i]) * AirOpsReachMath.NmiPerUnity;
                    if (distNm < best)
                        best = distNm;
                }
                if (!float.IsInfinity(best))
                    nearestClusterThreatNm = best;
            }

            return AirWingAllocatorMath.ShouldEmergencyLaunch(
                nearestClusterThreatNm,
                enemyStaticAshmRangeNm,
                targetDistNm,
                maxPackageReachNm,
                targetOpeningRange);
        }

        private static int CountTurningAroundStrikeAircraft(
            Taskforce tf,
            AirOpsTargetDomain domain,
            bool isDark,
            float timingsMult,
            float maxWaitSec)
        {
            if (tf == null)
                return 0;
            var bases = new List<ObjectBase>(4);
            CollectOperationalBases(tf, bases);
            return CountTurningAroundStrikeAircraft(bases, domain, isDark, timingsMult, maxWaitSec);
        }

        private static int CountTurningAroundStrikeAircraft(
            List<ObjectBase> bases,
            AirOpsTargetDomain domain,
            bool isDark,
            float timingsMult,
            float maxWaitSec)
        {
            if (bases == null)
                return 0;

            float effectiveWindow = AirWingAllocatorMath.ComputeEffectiveLookaheadWaitSec(maxWaitSec, timingsMult);
            if (effectiveWindow <= 0f)
                return 0;

            int count = 0;
            for (int b = 0; b < bases.Count; b++)
            {
                ObjectBase ab = bases[b];
                FlightDeck deck = ab?._obp?._flightDeck;
                if (deck?.FlightDeckTasks == null)
                    continue;
                if (deck._currentAmmo <= 0f && (deck._accountableAmmunition == null || deck._accountableAmmunition.Count == 0))
                    continue;

                // Include CoolDownTask and RecoveryTask ONLY; strictly exclude airborne ReturnTask.
                for (int t = 0; t < deck.FlightDeckTasks.Count; t++)
                {
                    FlightDeckTask task = deck.FlightDeckTasks[t];
                    if (task is CoolDownTask cd)
                    {
                        if (cd.RemainingCooldownSeconds > effectiveWindow)
                            continue;
                        VehicleTypeOnBoard vtob = FindVtobByFileName(deck, cd.iniRef);
                        if (vtob != null && AirOpsPackageAllocator.CanDeckRearmAnyStrikeLoadout(ab, deck, vtob, domain, isDark))
                            count++;
                    }
                    else if (task is RecoveryTask rec && rec.Vehicle != null)
                    {
                        VehicleTypeOnBoard vtob = rec.VehicleType;
                        if (vtob == null)
                            continue;
                        float baseCd = 180f;
                        if (vtob.Loadouts != null && vtob.Loadouts.Count > 0 && vtob.Loadouts[0]?._coolDownTime > 0f)
                            baseCd = vtob.Loadouts[0]._coolDownTime;
                        float estCooldownSec = (60f + baseCd) / AirOpsStrikePlanMath.SanitizeTimingsMultiplier(timingsMult);
                        if (estCooldownSec <= effectiveWindow &&
                            AirOpsPackageAllocator.CanDeckRearmAnyStrikeLoadout(ab, deck, vtob, domain, isDark))
                        {
                            count++;
                        }
                    }
                }
            }
            return count;
        }

        private static VehicleTypeOnBoard FindVtobByFileName(FlightDeck deck, string iniRef)
        {
            if (deck?._vehiclesOnBoard == null || string.IsNullOrEmpty(iniRef))
                return null;
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob != null && string.Equals(vtob._fileName, iniRef, StringComparison.OrdinalIgnoreCase))
                    return vtob;
            }
            return null;
        }

        private static bool TryLaunchAttackHeloWing(
            ObjectBase airbase,
            FlightDeck deck,
            Taskforce tf,
            PlottingTable plottingTable,
            List<ObjectBase> candidates,
            double now,
            float timingsMult,
            int difficulty,
            float cadenceSec,
            string actorName)
        {
            if (deck?._vehiclesOnBoard == null || candidates == null || candidates.Count == 0)
                return false;

            VehicleTypeOnBoard bestVtob = null;
            Loadout bestLoadout = null;
            Squadron bestSq = null;
            LoadoutReachProfile bestProfile = default;
            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();

            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || vtob._type != VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;
                Squadron sq = AirOpsFuelAndReachHelper.FindAvailableSquadron(vtob);
                if (sq == null)
                    continue;

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1)
                        continue;
                    if (!AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(
                        airbase, vtob, ld, allowHelicopter: true, isDark, targetTerrainAltM: 0f, out LoadoutReachProfile prof))
                    {
                        continue;
                    }
                    bool hasDirect = prof.HasRockets || prof.HasSragm || prof.HasAgm ||
                                     prof.AntiShipMissileCount > 0 || prof.HasBombs;
                    if (!AirWingAllocatorMath.IsAttackHeloEligible(true, hasDirect, prof.IsAswOnly))
                        continue;
                    if (!prof.IsDeckLaunchSupported)
                        continue;

                    bestVtob = vtob;
                    bestLoadout = ld;
                    bestSq = sq;
                    bestProfile = prof;
                    break;
                }
                if (bestVtob != null)
                    break;
            }

            if (bestVtob == null || bestLoadout == null || bestSq == null)
                return false;

            float maxHeloReachNm = AirOpsReachMath.ComputeUsableCombatRadiusNm(bestProfile.OrganicCombatRadiusNm);
            ObjectBase chosenTarget = null;
            Vector3 chosenPos = Vector3.zero;
            float bestDist = float.MaxValue;
            int tfId = AirOpsRuntimeState.GetTaskforceId(tf);

            for (int i = 0; i < candidates.Count; i++)
            {
                ObjectBase cand = candidates[i];
                if (!plottingTable.LocalVehicles.TryGetValue(cand, out Vehicle tr) ||
                    tr == null || !tr.KnownUnityPosition.HasValue)
                {
                    continue;
                }

                Vector3 pos = tr.KnownUnityPosition.Value;
                float distNm = Vector3.Distance(airbase.transform.position, pos) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= 0f || distNm > maxHeloReachNm)
                    continue;

                AirOpsSamThreatTier tier = AirOpsSamThreatTier.None;
                float samNm = 0f;
                EvaluateContactSamThreat(cand, tr, ref tier, ref samNm);
                if (AirOpsRuntimeState.TryGetBdaRememberedThreat(tfId, cand.UniqueID, now, out bool sunk, out AirOpsSamThreatTier remTier, out _))
                {
                    if (sunk)
                        continue;
                    if (remTier > tier)
                        tier = remTier;
                }

                bool isLand = cand is LandUnit;
                if (!AirWingAllocatorMath.IsAmphibiousTargetAllowed(
                    true, isLand, tier, distNm, maxHeloReachNm, distNm <= AirWingAllocatorMath.AmphibiousArgSelfDefenseCapNm))
                {
                    continue;
                }

                if (distNm < bestDist)
                {
                    bestDist = distNm;
                    chosenTarget = cand;
                    chosenPos = pos;
                }
            }

            if (chosenTarget == null)
                return false;

            int count = Math.Min(2, Math.Min(bestVtob.Numbers, Math.Min(bestSq.Numbers, bestLoadout.Available.Value)));
            if (count < 1)
                return false;

            AtoPackageState pkg = AirOpsRuntimeState.CreatePackage(tfId, now + 600.0, now, AirOpsSamThreatTier.PointDefense, null);
            AirStrike strike = new AirStrike
            {
                _type = bestProfile.AntiShipMissileCount > 0 || bestProfile.HasSragm || bestProfile.HasAgm
                    ? AirStrike.Type.Missile
                    : AirStrike.Type.Bomb,
                _airstrikeRadius = AirOpsStrikePlanMath.MinClusterRadiusNm * AirOpsReachMath.UnityPerNmi,
                _targetGeoPos = Utils.worldPositionFromUnityToLongLat(chosenPos, Globals._currentCenterTile),
                _allowPartial = true,
                _skipReadyUp = false,
                _allowLarge = false
            };
            strike._participatingAirBases.Add(airbase);
            strike._initialTargets.Add(chosenTarget);

            AirOpsRuntimeState.MarkAtoPlanned(strike, requiresTanker: false, reason: "HELO_STRIKE_LAUNCH");
            AirOpsStrikeTag tag = AirOpsRuntimeState.GetOrCreateStrikeTag(strike);
            if (tag != null)
            {
                tag.PackageId = pkg.PackageId;
                tag.IsPackageLead = true;
                tag.ElementKind = AirOpsPackageElementKind.MainStrike;
                tag.IsHelicopterWing = true;
                tag.HasUpfrontAllocatedSupport = true;
                tag.HasPreAssignedEscorts = true;
                tag.PreferredLoadoutName = bestLoadout.Name;
                tag.PreAssignedLaunches = new List<AirOpsPreAssignedLaunch>(1)
                {
                    new AirOpsPreAssignedLaunch
                    {
                        AirbaseUid = airbase.UniqueID,
                        VtobFileName = bestVtob._fileName,
                        SquadronName = bestSq._name,
                        LoadoutName = bestLoadout.Name,
                        Count = count,
                        IsEscort = false,
                        IsHelicopter = true
                    }
                };
            }

            tf._airStrikes.Add(strike);
            strike.init();
            AirOpsRuntimeState.AttachStrikeToPackage(pkg, strike, AirOpsPackageElementKind.MainStrike, isPackageLead: true);

            AiEfficiencyTelemetry.RecordOperationalDecision(
                tf, actorName, AiDecisionDomain.OperationalAto,
                "HELO_STRIKE_LAUNCH", -1.0, cadenceSec, difficulty,
                $"Standalone attack helo wing {count}x {bestVtob._fileName} ({bestLoadout.Name}) vs {chosenTarget.DisplayNameShort} ({bestDist:0}nm)");
            return true;
        }

        // -----------------------------------------------------------------
        // Multi-base CSG discovery & scheduling helpers (zero-GC)
        // -----------------------------------------------------------------
        private static void CollectOperationalBases(Taskforce tf, List<ObjectBase> output)
        {
            output.Clear();
            AppendOperationalBases(tf._taskforceVessels, output);
            AppendOperationalBases(tf._taskforceLandUnits, output);
        }

        private static void AppendOperationalBases(List<ObjectBase> list, List<ObjectBase> output)
        {
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                ObjectBase obj = list[i];
                if (obj == null || obj.IsDestroyed || obj._obp?._flightDeck == null)
                    continue;
                AirOpsDeckGateSnapshot snap = AirOpsDeckGateService.Evaluate(obj._obp._flightDeck);
                if (snap.CanLaunchFixedWing || snap.CanLaunchHelicopter)
                    output.Add(obj);
            }
        }

        private static void CollectHostileCandidates(Taskforce tf, PlottingTable plottingTable, List<ObjectBase> output)
        {
            output.Clear();
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in plottingTable.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null || track.IsDormant.Value)
                    continue;
                if (tf.RelationshipTo(candidate._taskforce) != RelationsState.Hostile)
                    continue;
                if (!candidate.isUnit() || candidate.IsAirUnit || candidate.isSubmerged() || !track.IsClassified)
                    continue;
                if (tf._taskforceAirstrikeTargets != null && tf._taskforceAirstrikeTargets.Contains(candidate))
                    continue;

                output.Add(candidate);
            }
        }

        private static void BuildClusterAndThreat(
            int tfId,
            double now,
            ObjectBase seed,
            Vehicle seedTrack,
            Vector3 seedPos,
            int seedIdx,
            PlottingTable plottingTable,
            out float clusterRadiusNm,
            out AirOpsSamThreatTier maxTier,
            out float maxSamRangeNm,
            out int clusterKey)
        {
            float maxSpreadNm = 0f;
            int clusterSize = 1;
            maxTier = AirOpsSamThreatTier.None;
            maxSamRangeNm = 0f;
            clusterKey = seed.UniqueID;

            // Option A CVBG screen + HVU clustering: transitively merge hostile units of the same
            // taskforce whenever they sit within 25 nmi OR either ship's static known SAM umbrella
            // covers the other's plotted position (e.g., Bunker Hill 90 nmi <-> Forrestal 88 nmi).
            _scratchCluster.Clear();
            _scratchClusterUids.Clear();
            _scratchClusterSamNm.Clear();
            _scratchClusterPos.Clear();

            AirOpsSamThreatTier seedTier = AirOpsSamThreatTier.None;
            float seedSamNm = 0f;
            EvaluateContactSamThreat(seed, seedTrack, ref seedTier, ref seedSamNm);

            // Overlay unexpired BDA stale-track memory ONLY when spatially inside this cluster's umbrella.
            AirOpsRuntimeState.CollectActiveBdaMemoryForTaskforce(
                tfId, now, _scratchBdaUids, _scratchBdaTiers, _scratchBdaRangesNm, _scratchBdaPositions, _scratchBdaHasPos);
            for (int m = 0; m < _scratchBdaUids.Count; m++)
            {
                if (!_scratchBdaHasPos[m])
                    continue;
                float sepNm = Vector3.Distance(seedPos, _scratchBdaPositions[m]) * AirOpsReachMath.NmiPerUnity;
                if (!AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(sepNm, seedSamNm, _scratchBdaRangesNm[m]))
                    continue;

                if (_scratchBdaTiers[m] > maxTier)
                    maxTier = _scratchBdaTiers[m];
                if (_scratchBdaRangesNm[m] > maxSamRangeNm)
                    maxSamRangeNm = _scratchBdaRangesNm[m];
            }

            _scratchCluster.Add(seed);
            _scratchClusterUids.Add(seed.UniqueID);
            _scratchClusterSamNm.Add(seedSamNm);
            _scratchClusterPos.Add(seedPos);
            if (seedTier > maxTier)
                maxTier = seedTier;
            if (seedSamNm > maxSamRangeNm)
                maxSamRangeNm = seedSamNm;

            for (int q = 0; q < _scratchCluster.Count; q++)
            {
                Vector3 anchorPos = _scratchClusterPos[q];
                float anchorSamNm = _scratchClusterSamNm[q];

                for (int j = 0; j < _scratchCandidates.Count; j++)
                {
                    ObjectBase other = _scratchCandidates[j];
                    if (other._taskforce != seed._taskforce || _scratchCluster.Contains(other))
                        continue;
                    if (!plottingTable.LocalVehicles.TryGetValue(other, out Vehicle otherTrack) ||
                        otherTrack == null || !otherTrack.KnownUnityPosition.HasValue)
                    {
                        continue;
                    }

                    Vector3 otherPos = otherTrack.KnownUnityPosition.Value;
                    float sepNm = Vector3.Distance(anchorPos, otherPos) * AirOpsReachMath.NmiPerUnity;

                    AirOpsSamThreatTier otherTier = AirOpsSamThreatTier.None;
                    float otherSamNm = 0f;
                    EvaluateContactSamThreat(other, otherTrack, ref otherTier, ref otherSamNm);

                    if (!AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(sepNm, anchorSamNm, otherSamNm))
                        continue;

                    _scratchCluster.Add(other);
                    _scratchClusterUids.Add(other.UniqueID);
                    _scratchClusterSamNm.Add(otherSamNm);
                    _scratchClusterPos.Add(otherPos);
                    if (other.UniqueID < clusterKey)
                        clusterKey = other.UniqueID;
                    clusterSize++;

                    float distFromSeedNm = Vector3.Distance(seedPos, otherPos) * AirOpsReachMath.NmiPerUnity;
                    if (distFromSeedNm > maxSpreadNm)
                        maxSpreadNm = distFromSeedNm;

                    if (otherTier > maxTier)
                        maxTier = otherTier;
                    if (otherSamNm > maxSamRangeNm)
                        maxSamRangeNm = otherSamNm;
                }
            }

            clusterRadiusNm = AirOpsThreatRoutingMath.ComputeUmbrellaClusterRadiusNm(maxSpreadNm, clusterSize);
        }

        private static void EvaluateAllBasesForCluster(
            Taskforce tf,
            Vector3 seedPos,
            bool isDark,
            float timingsMult,
            AirOpsSamThreatTier maxTier,
            float maxSamRangeNm,
            bool isNavalTarget,
            List<ObjectBase> bases,
            List<BaseEval> output,
            out int anchorIdx,
            out float anchorReadySec)
        {
            output.Clear();
            anchorIdx = -1;
            anchorReadySec = float.MaxValue;

            for (int i = 0; i < bases.Count; i++)
            {
                ObjectBase ab = bases[i];
                FlightDeck deck = ab._obp._flightDeck;
                float distNm = Vector3.Distance(ab.transform.position, seedPos) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= 0f || float.IsNaN(distNm) || float.IsInfinity(distNm))
                    continue;

                BaseEval ev = EvaluateDeckCapabilities(ab, deck, tf, distNm, isDark, timingsMult, maxSamRangeNm);
                if (!ev.HasBomb && !ev.HasMissile && !ev.HasArm && !ev.HasJam)
                    continue;

                output.Add(ev);
            }

            // 1) Against Medium/Heavy area-SAM naval clusters, prefer the earliest viable AShM base
            //    as package anchor so fast-readying dumb-bomb Strike does not push AShMs past the 1200 s delta.
            if (AirOpsTotAndMarshalMath.ShouldPreferViableMissileAnchor(isNavalTarget, maxTier))
            {
                for (int i = 0; i < output.Count; i++)
                {
                    BaseEval ev = output[i];
                    if (!ev.HasMissile || !AirOpsStrikePlanMath.IsMissileViableAgainstTier(maxTier, maxSamRangeNm, true, ev.MaxMissileStandoffNm))
                        continue;

                    float sec = ComputeReadyPlusTransitSec(
                        ev.DistNm, ev.MaxMissileStandoffNm, ev.MissileCruiseKt, ev.MissileSpotSec,
                        EstimateWeaponFlightSec(ev.MaxMissileStandoffNm, ev.MissileSpeedKt), ev.MissileReach.RequiresTanker);
                    if (sec < anchorReadySec)
                    {
                        anchorReadySec = sec;
                        anchorIdx = i;
                    }
                }
                if (anchorIdx >= 0)
                    return;
            }

            // 2) Heavy area-SAM fallback when no viable standoff missile exists: anchor on SEAD.
            if (AirOpsTotAndMarshalMath.ShouldPreferSeadAnchorFallback(isNavalTarget, maxTier))
            {
                for (int i = 0; i < output.Count; i++)
                {
                    BaseEval ev = output[i];
                    if (!ev.HasArm)
                        continue;

                    float sec = ComputeReadyPlusTransitSec(
                        ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec,
                        EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker);
                    if (sec < anchorReadySec)
                    {
                        anchorReadySec = sec;
                        anchorIdx = i;
                    }
                }
                if (anchorIdx >= 0)
                    return;
            }

            // 3) Default fallback: earliest ready+transit base that offers any main strike loadout.
            for (int i = 0; i < output.Count; i++)
            {
                BaseEval ev = output[i];
                if (ev.HasBomb || ev.HasMissile || ev.HasArm)
                {
                    float bestSec = ComputeBestMainReadyPlusTransitSec(ev, ev.DistNm);
                    if (bestSec < anchorReadySec)
                    {
                        anchorReadySec = bestSec;
                        anchorIdx = i;
                    }
                }
            }
        }

        private static float ComputeBestMainReadyPlusTransitSec(in BaseEval ev, float distNm)
        {
            float best = float.MaxValue;
            if (ev.HasMissile)
                best = Math.Min(best, ComputeReadyPlusTransitSec(distNm, ev.MaxMissileStandoffNm, ev.MissileCruiseKt, ev.MissileSpotSec, EstimateWeaponFlightSec(ev.MaxMissileStandoffNm, ev.MissileSpeedKt), ev.MissileReach.RequiresTanker));
            if (ev.HasBomb)
                best = Math.Min(best, ComputeReadyPlusTransitSec(distNm, 0f, ev.BombCruiseKt, ev.BombSpotSec, 0f, ev.BombReach.RequiresTanker));
            if (ev.HasArm)
                best = Math.Min(best, ComputeReadyPlusTransitSec(distNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker));
            return best;
        }

        private static float ComputeReadyPlusTransitSec(
            float distNm,
            float standoffNm,
            float cruiseKt,
            float spotSec,
            float weaponFlightSec,
            bool requiresTanker)
        {
            float flyNm = Math.Max(0f, distNm - standoffNm);
            float safeKt = cruiseKt > 50f ? cruiseKt : DefaultCruiseSpeedKt;
            float transitSec = (flyNm / safeKt) * 3600f;
            float refuelSec = requiresTanker ? OutboundRefuelDurationSec : 0f;
            return spotSec + transitSec + weaponFlightSec + refuelSec;
        }

        private static void ComputePooledCapabilities(
            List<BaseEval> evals,
            float anchorReadySec,
            out bool pooledBomb,
            out bool pooledMissile,
            out float pooledMaxMissileNm,
            out bool pooledArm,
            out float pooledMaxArmNm,
            out int pooledSeadCount,
            out int pooledJamCount)
        {
            pooledBomb = false;
            pooledMissile = false;
            pooledMaxMissileNm = 0f;
            pooledArm = false;
            pooledMaxArmNm = 0f;
            pooledSeadCount = 0;
            pooledJamCount = 0;

            for (int i = 0; i < evals.Count; i++)
            {
                BaseEval ev = evals[i];
                if (ev.HasBomb)
                {
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, 0f, ev.BombCruiseKt, ev.BombSpotSec, 0f, ev.BombReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                        pooledBomb = true;
                }
                if (ev.HasMissile)
                {
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxMissileStandoffNm, ev.MissileCruiseKt, ev.MissileSpotSec, EstimateWeaponFlightSec(ev.MaxMissileStandoffNm, ev.MissileSpeedKt), ev.MissileReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                    {
                        pooledMissile = true;
                        if (ev.MaxMissileStandoffNm > pooledMaxMissileNm)
                            pooledMaxMissileNm = ev.MaxMissileStandoffNm;
                    }
                }
                if (ev.HasArm)
                {
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                    {
                        pooledArm = true;
                        pooledSeadCount += ev.SeadAircraftCount;
                        if (ev.MaxArmRangeNm > pooledMaxArmNm)
                            pooledMaxArmNm = ev.MaxArmRangeNm;
                    }
                }
                if (ev.HasJam)
                {
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, 40f, ev.JamCruiseKt, ev.JamSpotSec, 0f, ev.JamReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                        pooledJamCount += ev.JamAircraftCount;
                }
            }
        }

        private static void ComputePooledArmOnly(
            List<BaseEval> evals,
            float anchorReadySec,
            out bool pooledArm,
            out float pooledMaxArmNm)
        {
            pooledArm = false;
            pooledMaxArmNm = 0f;
            for (int i = 0; i < evals.Count; i++)
            {
                BaseEval ev = evals[i];
                if (!ev.HasArm)
                    continue;
                float sec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker);
                if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                {
                    pooledArm = true;
                    if (ev.MaxArmRangeNm > pooledMaxArmNm)
                        pooledMaxArmNm = ev.MaxArmRangeNm;
                }
            }
        }

        private static int AssignSiblingWingRoles(
            List<BaseEval> evals,
            float anchorReadySec,
            AirOpsStrikeKind selectedKind,
            AirOpsSamThreatTier maxTier,
            float maxSamRangeNm,
            AirOpsTargetPriority priority,
            bool pooledArm,
            float pooledMaxArmNm,
            int pooledSeadCount,
            int pooledJamCount,
            List<int> selectedIndices)
        {
            selectedIndices.Clear();
            bool seadViable = AirOpsStrikePlanMath.IsSeadViable(
                maxTier, maxSamRangeNm, AiPlugin.IsActive, pooledArm, pooledMaxArmNm, pooledSeadCount);
            bool hasSeadAndJam = pooledArm && pooledJamCount >= 1;

            // Check whether a true long-range standoff missile exists in the pooled package so
            // short-range penetrating AShM wings (e.g., AS-13 at 21.6 nmi) are held/scrubbed against
            // both MediumAreaSam and HeavyAreaSam clusters.
            bool packageHasLongRangeStandoff = false;
            float effSamNm = maxTier == AirOpsSamThreatTier.HeavyAreaSam
                ? (maxSamRangeNm > AirOpsStrikePlanMath.MediumAreaSamMaxRangeNm
                    ? maxSamRangeNm
                    : AirOpsStrikePlanMath.HeavySamFallbackRangeNm)
                : (maxSamRangeNm > AirOpsStrikePlanMath.PointDefenseMaxRangeNm
                    ? maxSamRangeNm
                    : AirOpsStrikePlanMath.MediumSamFallbackRangeNm);
            float standoffThresholdNm = Math.Max(AirOpsStrikePlanMath.MinStandoffHoldThresholdNm, effSamNm);
            for (int i = 0; i < evals.Count; i++)
            {
                BaseEval ev = evals[i];
                if (!ev.HasMissile)
                    continue;
                float mSec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxMissileStandoffNm, ev.MissileCruiseKt, ev.MissileSpotSec, EstimateWeaponFlightSec(ev.MaxMissileStandoffNm, ev.MissileSpeedKt), ev.MissileReach.RequiresTanker);
                if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, mSec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec) &&
                    ev.MaxMissileStandoffNm >= standoffThresholdNm)
                {
                    packageHasLongRangeStandoff = true;
                    break;
                }
            }

            for (int i = 0; i < evals.Count; i++)
            {
                BaseEval ev = evals[i];
                ev.AssignedKind = AirOpsStrikeKind.None;

                float missileSec = ev.HasMissile
                    ? ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxMissileStandoffNm, ev.MissileCruiseKt, ev.MissileSpotSec, EstimateWeaponFlightSec(ev.MaxMissileStandoffNm, ev.MissileSpeedKt), ev.MissileReach.RequiresTanker)
                    : float.MaxValue;
                float bombSec = ev.HasBomb
                    ? ComputeReadyPlusTransitSec(ev.DistNm, 0f, ev.BombCruiseKt, ev.BombSpotSec, 0f, ev.BombReach.RequiresTanker)
                    : float.MaxValue;
                float seadSec = ev.HasArm
                    ? ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker)
                    : float.MaxValue;

                bool heldPenetratingAshm = ev.HasMissile &&
                                           AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
                                               maxTier, maxSamRangeNm, ev.MaxMissileStandoffNm, packageHasLongRangeStandoff);

                bool missileOk = ev.HasMissile &&
                                 !heldPenetratingAshm &&
                                 AirOpsStrikePlanMath.IsMissileViableAgainstTier(maxTier, maxSamRangeNm, true, ev.MaxMissileStandoffNm) &&
                                 AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, missileSec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec);
                bool bombOk = ev.HasBomb &&
                              AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, bombSec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec);
                bool seadOk = ev.HasArm &&
                              AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, seadSec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec);

                bool bombAllowedAgainstTier = maxTier <= AirOpsSamThreatTier.PointDefense ||
                                              (maxTier == AirOpsSamThreatTier.MediumAreaSam && hasSeadAndJam && !packageHasLongRangeStandoff) ||
                                              (maxTier == AirOpsSamThreatTier.HeavyAreaSam && seadViable && hasSeadAndJam && !packageHasLongRangeStandoff);

                if (selectedKind == AirOpsStrikeKind.Missile)
                {
                    if (missileOk)
                        SelectWingKind(ref ev, AirOpsStrikeKind.Missile);
                    else if (bombOk && bombAllowedAgainstTier)
                        SelectWingKind(ref ev, AirOpsStrikeKind.Bomb);
                }
                else if (selectedKind == AirOpsStrikeKind.Bomb)
                {
                    if (bombOk)
                        SelectWingKind(ref ev, AirOpsStrikeKind.Bomb);
                    else if (missileOk && (maxTier >= AirOpsSamThreatTier.MediumAreaSam || priority >= AirOpsTargetPriority.MajorSurface))
                        SelectWingKind(ref ev, AirOpsStrikeKind.Missile);
                }
                else if (selectedKind == AirOpsStrikeKind.Sead)
                {
                    if (seadOk)
                        SelectWingKind(ref ev, AirOpsStrikeKind.Sead);
                }

                evals[i] = ev;
                if (ev.AssignedKind != AirOpsStrikeKind.None)
                    selectedIndices.Add(i);
            }

            return selectedIndices.Count;
        }

        private static void SelectWingKind(ref BaseEval ev, AirOpsStrikeKind kind)
        {
            ev.AssignedKind = kind;
            if (kind == AirOpsStrikeKind.Missile)
            {
                ev.ChosenReach = ev.MissileReach;
                ev.ChosenCruiseKt = ev.MissileCruiseKt;
                ev.ChosenSpotSec = ev.MissileSpotSec;
                ev.ChosenStandoffNm = ev.MaxMissileStandoffNm;
                ev.ChosenWeaponFlightSec = EstimateWeaponFlightSec(ev.MaxMissileStandoffNm, ev.MissileSpeedKt);
                ev.ChosenOrganicRadiusNm = ev.MissileOrganicRadiusNm;
                ev.ChosenLoadoutName = ev.MissileLoadoutName ?? string.Empty;
                ev.ChosenReceiverEq = ev.MissileReceiverEq;
            }
            else if (kind == AirOpsStrikeKind.Sead)
            {
                ev.ChosenReach = ev.SeadReach;
                ev.ChosenCruiseKt = ev.SeadCruiseKt;
                ev.ChosenSpotSec = ev.SeadSpotSec;
                ev.ChosenStandoffNm = ev.MaxArmRangeNm;
                ev.ChosenWeaponFlightSec = EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt);
                ev.ChosenOrganicRadiusNm = ev.SeadOrganicRadiusNm;
                ev.ChosenLoadoutName = string.Empty;
                ev.ChosenReceiverEq = ev.SeadReceiverEq;
            }
            else
            {
                ev.ChosenReach = ev.BombReach;
                ev.ChosenCruiseKt = ev.BombCruiseKt;
                ev.ChosenSpotSec = ev.BombSpotSec;
                ev.ChosenStandoffNm = 0f;
                ev.ChosenWeaponFlightSec = 0f;
                ev.ChosenOrganicRadiusNm = ev.BombOrganicRadiusNm;
                ev.ChosenLoadoutName = string.Empty;
                ev.ChosenReceiverEq = ev.BombReceiverEq;
            }

            float reqFlyNm = Math.Max(0f, ev.DistNm - ev.ChosenStandoffNm);
            float usableNm = AirOpsReachMath.ComputeUsableCombatRadiusNm(ev.ChosenOrganicRadiusNm);
            ev.NeedsOutboundRefuel = AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(
                ev.ChosenReach.RequiresTanker,
                reqFlyNm,
                usableNm,
                unitCurrentFuelKg: 0f,
                fuelNeededForReleaseAndRecoveryKg: 0f);
            ev.OutboundRefuelSec = ev.NeedsOutboundRefuel ? OutboundRefuelDurationSec : 0f;
            ev.ReadyPlusTransitSec = ComputeReadyPlusTransitSec(
                ev.DistNm, ev.ChosenStandoffNm, ev.ChosenCruiseKt, ev.ChosenSpotSec,
                ev.ChosenWeaponFlightSec, ev.NeedsOutboundRefuel);
        }

        private static int PickLeadSelectedPosition(List<BaseEval> evals, List<int> selectedIndices, int anchorEvalIdx)
        {
            for (int i = 0; i < selectedIndices.Count; i++)
            {
                if (selectedIndices[i] == anchorEvalIdx)
                    return i;
            }

            int bestPos = 0;
            float bestSec = float.MaxValue;
            for (int i = 0; i < selectedIndices.Count; i++)
            {
                float sec = evals[selectedIndices[i]].ReadyPlusTransitSec;
                if (sec < bestSec)
                {
                    bestSec = sec;
                    bestPos = i;
                }
            }
            return bestPos;
        }

        private static double ComputeLockedPackageTotSec(
            double now,
            List<BaseEval> evals,
            List<int> selectedIndices,
            float anchorReadySec,
            AirOpsSamThreatTier maxTier,
            int desiredJamCount,
            out AirOpsElementSchedule jamSchedule,
            out AirOpsElementSchedule seadSchedule)
        {
            double maxTot = now + 120.0;
            for (int i = 0; i < selectedIndices.Count; i++)
            {
                BaseEval ev = evals[selectedIndices[i]];
                double wingTot = now + ev.ReadyPlusTransitSec;
                if (wingTot > maxTot)
                    maxTot = wingTot;
            }

            bool hasJamSupport = false;
            double maxJamReqTot = double.NegativeInfinity;
            float jamDistNm = 0f;
            float jamCruiseKt = DefaultCruiseSpeedKt;
            float jamSpotSec = 300f;
            float jamRefuelSec = 0f;

            bool hasSeadSupport = false;
            double maxSeadReqTot = double.NegativeInfinity;
            float seadDistNm = 0f;
            float seadCruiseKt = DefaultCruiseSpeedKt;
            float seadSpotSec = 300f;
            float seadWeaponFlightSec = 0f;
            float seadRefuelSec = 0f;

            for (int i = 0; i < evals.Count; i++)
            {
                BaseEval ev = evals[i];
                if (desiredJamCount > 0 && ev.HasJam)
                {
                    float refuelSec = ev.JamReach.RequiresTanker ? OutboundRefuelDurationSec : 0f;
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, 40f, ev.JamCruiseKt, ev.JamSpotSec, 0f, ev.JamReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                    {
                        hasJamSupport = true;
                        double minJamTot = now + sec + AirOpsTotAndMarshalMath.JamLeadBeforeTotSec;
                        if (minJamTot > maxTot)
                            maxTot = minJamTot;
                        if (minJamTot > maxJamReqTot)
                        {
                            maxJamReqTot = minJamTot;
                            jamDistNm = Math.Max(0f, ev.DistNm - 40f);
                            jamCruiseKt = ev.JamCruiseKt;
                            jamSpotSec = ev.JamSpotSec;
                            jamRefuelSec = refuelSec;
                        }
                    }
                }
                if (maxTier >= AirOpsSamThreatTier.MediumAreaSam && ev.HasArm && ev.AssignedKind != AirOpsStrikeKind.Sead)
                {
                    float wepFlightSec = EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt);
                    float refuelSec = ev.SeadReach.RequiresTanker ? OutboundRefuelDurationSec : 0f;
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, wepFlightSec, ev.SeadReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                    {
                        hasSeadSupport = true;
                        double minSeadTot = now + sec + AirOpsTotAndMarshalMath.SeadLeadBeforeTotSec;
                        if (minSeadTot > maxTot)
                            maxTot = minSeadTot;
                        if (minSeadTot > maxSeadReqTot)
                        {
                            maxSeadReqTot = minSeadTot;
                            seadDistNm = Math.Max(0f, ev.DistNm - ev.MaxArmRangeNm);
                            seadCruiseKt = ev.SeadCruiseKt;
                            seadSpotSec = ev.SeadSpotSec;
                            seadWeaponFlightSec = wepFlightSec;
                            seadRefuelSec = refuelSec;
                        }
                    }
                }
            }

            jamSchedule = hasJamSupport
                ? AirOpsTotAndMarshalMath.ComputeElementSchedule(maxTot, AirOpsPackageElementKind.Jam, jamDistNm, jamCruiseKt, 0f, jamRefuelSec, jamSpotSec)
                : default;
            seadSchedule = hasSeadSupport
                ? AirOpsTotAndMarshalMath.ComputeElementSchedule(maxTot, AirOpsPackageElementKind.Sead, seadDistNm, seadCruiseKt, seadWeaponFlightSec, seadRefuelSec, seadSpotSec)
                : default;
            return maxTot;
        }

        private static void CollectSupportOnlyBases(
            List<BaseEval> evals,
            List<int> selectedIndices,
            float anchorReadySec,
            List<ObjectBase> output)
        {
            output.Clear();
            for (int i = 0; i < evals.Count; i++)
            {
                if (selectedIndices.Contains(i))
                    continue;
                BaseEval ev = evals[i];
                if (!ev.HasArm && !ev.HasJam)
                    continue;

                bool inDelta = false;
                if (ev.HasArm)
                {
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, ev.MaxArmRangeNm, ev.SeadCruiseKt, ev.SeadSpotSec, EstimateWeaponFlightSec(ev.MaxArmRangeNm, ev.ArmSpeedKt), ev.SeadReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                        inDelta = true;
                }
                if (!inDelta && ev.HasJam)
                {
                    float sec = ComputeReadyPlusTransitSec(ev.DistNm, 40f, ev.JamCruiseKt, ev.JamSpotSec, 0f, ev.JamReach.RequiresTanker);
                    if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(anchorReadySec, sec, AirOpsTotAndMarshalMath.DefaultCsgPackageDeltaSec))
                        inDelta = true;
                }

                if (inDelta)
                    output.Add(ev.Base);
            }
        }

        private static int CountSelectedSeadWings(List<BaseEval> evals, List<int> selectedIndices)
        {
            int count = 0;
            for (int i = 0; i < selectedIndices.Count; i++)
            {
                if (evals[selectedIndices[i]].AssignedKind == AirOpsStrikeKind.Sead)
                    count++;
            }
            return count;
        }

        private static bool HasAlternateAftTankerIfRelocated(Taskforce tf, AerialRefuelingEquipment receiverEq, int candidateForwardUid)
        {
            if (tf?._taskforceAircraft == null)
                return false;

            for (int i = 0; i < tf._taskforceAircraft.Count; i++)
            {
                if (!(tf._taskforceAircraft[i] is Aircraft ac) || ac.IsDestroyed || !ac._isInFlight || ac.UniqueID == candidateForwardUid)
                    continue;
                if (AewAndTankerSupportPatch.IsTankerAssignedForward(ac.UniqueID))
                    continue;
                AerialRefuelingEquipment eq = ac._obp?._aerialRefuelingEquipment;
                if (eq == null || !eq.CanTanker)
                    continue;
                if (receiverEq != null && !AerialRefuelingEquipment.TryGetCompatibleSystem(eq, receiverEq, out _))
                    continue;
                SupplySystem supply = SupplySystem.FindAerialRefuelSystem(ac);
                if (supply?.Budget != null && supply.Budget.UnclaimedKg > 0f)
                    return true;
            }
            return false;
        }

        private static GeoPosition ComputeForwardTankerOrbitPos(ObjectBase leadBase, GeoPosition targetGeoPos, float maxSamRangeNm)
        {
            float heading = leadBase._geoPosition.HeadingToPosition(targetGeoPos);
            float distNm = (float)leadBase._geoPosition.GetDistance(targetGeoPos) * AirOpsReachMath.NmiPerUnity;
            float safeMaxFromBase = Math.Max(25f, distNm - Math.Max(25f, maxSamRangeNm + 15f));
            float orbitNm = Mathf.Clamp(distNm * 0.40f, 25f, safeMaxFromBase);

            GeoPosition orbitPos = leadBase._geoPosition.GeoOffsetByDistanceOnHeading(orbitNm, heading);
            orbitPos = Patches.AirOpsFlightProfilePatch.ProjectPointOutsideKnownSamBubbles(
                leadBase._taskforce, orbitPos, leadBase._geoPosition, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
            orbitPos._height = TankerOrbitAltFt * FeetToUnityY;
            return orbitPos;
        }

        private static void TryLaunchForwardTanker(
            TankerLaunchOption opt,
            GeoPosition forwardOrbitPos,
            int packageId,
            bool isLoneTanker,
            double now,
            Taskforce tf,
            string actorName,
            double latencySec,
            float cadenceSec,
            int difficulty)
        {
            if (opt.Base == null || opt.Vtob == null || opt.Loadout == null || opt.Squadron == null)
                return;
            if (opt.Base._taskforce == Globals._playerTaskforce || opt.Base._obp?._flightDeck == null)
                return;

            FlightDeck deck = opt.Base._obp._flightDeck;
            var ltp = new LaunchTaskParameters
            {
                _missionType = FlightDeckTask.MissionType.None,
                _launchCount = 1
            };
            ltp._waypoints.Add(forwardOrbitPos);

            PendingLaunchTask task = deck.createLaunchTask(opt.Vtob, opt.Loadout, opt.Squadron, opt.Squadron.Callsigns[0], ltp);
            if (task == null)
                return;

            deck._flightDeckTasksToPrioritise.Add(task);
            GeoPosition aftOrbit = AewAndTankerSupportPatch.ComputeAftOrbitPos(opt.Base);
            AewAndTankerSupportPatch.RegisterPendingForwardTanker(ltp, packageId, opt.Base.UniqueID, isLoneTanker, aftOrbit);

            AirbaseAirOpsState state = AirOpsRuntimeState.GetOrCreateAirbaseState(opt.Base, now);
            if (state != null)
                state.LastTankerRequestTime = now;

            AiEfficiencyTelemetry.RecordOrderIssued(tf, opt.Base.UniqueID, now, isReplacementOrCancel: false);
            AiEfficiencyTelemetry.RecordOperationalDecision(
                tf, actorName, AiDecisionDomain.OperationalTanker,
                isLoneTanker ? "TANKER_LONE_LAUNCH_FORWARD" : "TANKER_DEDICATED_LAUNCH_FORWARD",
                latencySec, cadenceSec, difficulty,
                $"Launched forward tanker {opt.Vtob.DisplayName} ({opt.Loadout.Name}) for package {packageId}");
            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] {opt.Base.getUIDAndName()}: prioritized forward tanker {opt.Vtob.DisplayName} ({opt.Loadout.Name}) for package #{packageId} (lone={isLoneTanker}).");
        }

        private static void EvaluateContactSamThreat(
            ObjectBase contact,
            Vehicle track,
            ref AirOpsSamThreatTier maxTier,
            ref float maxSamRangeNm)
        {
            bool isIdentified = track.Identified.Value;
            bool isClassified = track.IsClassified;
            bool isCivilianOrAux = false;
            float idSamNm = 0f;
            bool esmHeavy = false;
            bool esmMedium = false;

            if (isIdentified && contact._obp != null)
            {
                idSamNm = ReadUnitSamMaxRangeNm(contact);
                isCivilianOrAux = contact._obp._isCivilian ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.RAS) ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.Transport) ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.Merchant) ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.Passenger);
            }
            else if (isClassified)
            {
                isCivilianOrAux = contact is Vessel v && v.VP != null && v.VP._isCivilian;
            }

            // Honest ESM emitter classification from PlottingTable Vehicle only (no hidden silent radar peeks).
            if ((track.DetectingSensors & SensorSystem.SensorTypeSet.ESM) != 0)
            {
                string info = track.IncomingEmissionsInfo.Value;
                if (!string.IsNullOrEmpty(info))
                {
                    if (ContainsIgnoreCase(info, "SPY-1") || ContainsIgnoreCase(info, "Top Dome") ||
                        ContainsIgnoreCase(info, "Flap Lid") || ContainsIgnoreCase(info, "Tomb Stone") ||
                        ContainsIgnoreCase(info, "MPQ-53") || ContainsIgnoreCase(info, "30N6") ||
                        ContainsIgnoreCase(info, "SPG-62") || ContainsIgnoreCase(info, "S-300"))
                    {
                        esmHeavy = true;
                        if (maxSamRangeNm < AirOpsStrikePlanMath.HeavySamFallbackRangeNm)
                            maxSamRangeNm = AirOpsStrikePlanMath.HeavySamFallbackRangeNm;
                    }
                    else if (ContainsIgnoreCase(info, "Head Lights") || ContainsIgnoreCase(info, "Pop Group") ||
                             ContainsIgnoreCase(info, "Front Dome") || ContainsIgnoreCase(info, "SPG-51") ||
                             ContainsIgnoreCase(info, "SPG-55") || ContainsIgnoreCase(info, "Sea Dart") ||
                             ContainsIgnoreCase(info, "Peel Group"))
                    {
                        esmMedium = true;
                    }
                }
            }

            AirOpsSamThreatTier tier = AirOpsStrikePlanMath.ClassifyContactSamTier(
                isIdentified, isClassified, isCivilianOrAux, idSamNm, esmHeavy, esmMedium);
            if (tier > maxTier)
                maxTier = tier;
            if (idSamNm > maxSamRangeNm)
                maxSamRangeNm = idSamNm;
        }

        private static float ReadUnitSamMaxRangeNm(ObjectBase unit)
        {
            // Static catalog missile launch range only — never peek hidden enemy remaining VLS/magazine counts.
            return SeadAndEscortPatch.ReadStaticSamMaxRangeNm(unit);
        }

        private static AirOpsTargetPriority EstimateTargetPriority(ObjectBase target, Vehicle track)
        {
            if (!track.Identified.Value)
                return target is Vessel ? AirOpsTargetPriority.Escort : AirOpsTargetPriority.Auxiliary;

            if (target.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Airfield) ||
                (target.HasRole(ObjectBaseParameters.UnitRoles.Landing) && target._obp?._flightDeck != null) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.SAM) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.AAW))
            {
                return AirOpsTargetPriority.HighValue;
            }
            if (target.HasRole(ObjectBaseParameters.UnitRoles.ASuW) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.ASuW_VLR) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Port))
            {
                return AirOpsTargetPriority.MajorSurface;
            }
            if (target.HasRole(ObjectBaseParameters.UnitRoles.RAS) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Transport) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Merchant) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Passenger))
            {
                return AirOpsTargetPriority.Auxiliary;
            }
            return AirOpsTargetPriority.Escort;
        }

        private static BaseEval EvaluateDeckCapabilities(
            ObjectBase airbase,
            FlightDeck deck,
            Taskforce tf,
            float targetDistNm,
            bool isDark,
            float timingsMult,
            float targetAreaSamNm)
        {
            var eval = new BaseEval
            {
                Base = airbase,
                Deck = deck,
                DistNm = targetDistNm,
                BombCruiseKt = DefaultCruiseSpeedKt,
                MissileCruiseKt = DefaultCruiseSpeedKt,
                MissileSpeedKt = DefaultMissileSpeedKt,
                SeadCruiseKt = DefaultCruiseSpeedKt,
                ArmSpeedKt = 1200f,
                JamCruiseKt = DefaultCruiseSpeedKt,
                BombSpotSec = 300f,
                MissileSpotSec = 300f,
                SeadSpotSec = 300f,
                JamSpotSec = 300f
            };

            if (deck?._vehiclesOnBoard == null)
                return eval;

            string nation = airbase._obp?._nation ?? string.Empty;
            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                    vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                {
                    continue;
                }
                if (!IsPermittedForAirstrike(vtob))
                    continue;

                int vtobArmAvail = 0;
                int vtobJamAvail = 0;
                bool vtobHasReachableArm = false;

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1)
                        continue;

                    if (!AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(airbase, vtob, ld, out LoadoutReachProfile prof))
                        continue;

                    float cruiseKt = EstimateCruiseSpeedKt(vtob, ld, nation, deck);
                    float spotSec = EstimateDeckSpotAndAssembleSec(deck, vtob, ld, timingsMult);

                    bool isBomb = (ld._loadoutCapabilities._hasBombs || ld._loadoutCapabilities._hasCluster) &&
                                  (!isDark || !LoadoutSummary.HasNightDegradedBombing(ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini, ld));
                    bool isMissile = ld._loadoutCapabilities._hasAShM || ld._loadoutCapabilities.HasAGM;
                    bool isArm = AirOpsCapAndAlertMath.IsSeadLoadoutCapable(ld._loadoutCapabilities._hasARM);
                    bool isJam = AirOpsFuelAndReachHelper.LoadoutHasOffensiveJammer(vtob, ld);

                    if (!isBomb && !isMissile && !isArm && !isJam)
                        continue;

                    bool airborneTanker = false;
                    bool embarkedTanker = false;
                    float offloadKg = 0f;
                    ObjectBase tBase = null;
                    VehicleTypeOnBoard tVtob = null;
                    Loadout tLoadout = null;
                    Squadron tSq = null;

                    float bombLowLegNm = isBomb
                        ? AirOpsFuelAndReachHelper.EstimateMissionLowAltLegNm(
                            AirOpsStrikeKind.Bomb, 0f, 0f, 0f, -1f, targetDistNm, targetAreaSamNm)
                        : 0f;
                    float bombEffRadiusNm = AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(
                        prof.OrganicCombatRadiusNm, targetDistNm, bombLowLegNm);
                    float bombEffBurnPerNm = AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(
                        prof.CruiseFuelKgPerNm, targetDistNm, bombLowLegNm);

                    float missileLowLegNm = isMissile
                        ? AirOpsFuelAndReachHelper.EstimateMissionLowAltLegNm(
                            AirOpsStrikeKind.Missile, prof.MaxStandoffWeaponNm,
                            prof.MaxStandoffMinLaunchAltFt, prof.MaxStandoffMaxLaunchAltFt, prof.MaxStandoffTypicalFiringAltFt,
                            targetDistNm, targetAreaSamNm)
                        : 0f;
                    float missileEffRadiusNm = AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(
                        prof.OrganicCombatRadiusNm, targetDistNm, missileLowLegNm);
                    float missileEffBurnPerNm = AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(
                        prof.CruiseFuelKgPerNm, targetDistNm, missileLowLegNm);

                    float minEffRadiusNm = isMissile ? missileEffRadiusNm : (isBomb ? bombEffRadiusNm : prof.OrganicCombatRadiusNm);
                    if (isMissile && isBomb && bombEffRadiusNm < minEffRadiusNm)
                        minEffRadiusNm = bombEffRadiusNm;
                    float usableNm = AirOpsReachMath.ComputeUsableCombatRadiusNm(minEffRadiusNm);
                    if (prof.CanReceiveRefuel && targetDistNm > usableNm)
                    {
                        AirOpsFuelAndReachHelper.FindCompatibleTankerSupport(
                            tf, prof.ReceiverEquipment,
                            out airborneTanker, out embarkedTanker, out offloadKg,
                            out tBase, out tVtob, out tLoadout, out tSq);
                    }

                    float bombOneWayNm = prof.OrganicCombatRadiusNm > 0f
                        ? prof.OneWayOrganicReachNm * (bombEffRadiusNm / prof.OrganicCombatRadiusNm)
                        : prof.OneWayOrganicReachNm;
                    float missileOneWayNm = prof.OrganicCombatRadiusNm > 0f
                        ? prof.OneWayOrganicReachNm * (missileEffRadiusNm / prof.OrganicCombatRadiusNm)
                        : prof.OneWayOrganicReachNm;

                    if (isBomb)
                    {
                        var r = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, bombEffRadiusNm, 0f,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            bombEffBurnPerNm, packageCount: 2, oneWayOrganicReachNm: bombOneWayNm));
                        if (r.IsReachable && (!eval.HasBomb || (!r.RequiresTanker && eval.BombReach.RequiresTanker)))
                        {
                            eval.HasBomb = true;
                            eval.BombReach = r;
                            eval.BombCruiseKt = cruiseKt;
                            eval.BombSpotSec = spotSec;
                            eval.BombOrganicRadiusNm = bombEffRadiusNm;
                            eval.BombReceiverEq = prof.ReceiverEquipment;
                            eval.BombTanker = r.NeedsEmbarkedTankerLaunch
                                ? new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq }
                                : default;
                        }
                    }

                    if (isMissile)
                    {
                        var r = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, missileEffRadiusNm, prof.MaxStandoffWeaponNm,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            missileEffBurnPerNm, packageCount: 2, oneWayOrganicReachNm: missileOneWayNm));
                        if (r.IsReachable)
                        {
                            int missileCount = CountAsuwMissilesInLoadout(ld);
                            bool shouldTake = false;
                            if (!eval.HasMissile)
                            {
                                shouldTake = true;
                            }
                            else if (prof.MaxStandoffWeaponNm > eval.MaxMissileStandoffNm + 0.5f)
                            {
                                shouldTake = true;
                            }
                            else if (Math.Abs(prof.MaxStandoffWeaponNm - eval.MaxMissileStandoffNm) <= 0.5f)
                            {
                                if (!r.RequiresTanker && eval.MissileReach.RequiresTanker)
                                {
                                    shouldTake = true;
                                }
                                else if (r.RequiresTanker == eval.MissileReach.RequiresTanker)
                                {
                                    // Maximize AShM salvo density per aircraft (e.g., 4x AGM-84 AntiShipHeavy
                                    // over 2x AGM-84 AntiShip) whenever ready-up delta <= 1800 s; tie-break by spotSec.
                                    if (missileCount > eval.MissileWeaponCount && spotSec <= eval.MissileSpotSec + 1800f)
                                        shouldTake = true;
                                    else if (missileCount < eval.MissileWeaponCount && eval.MissileSpotSec <= spotSec + 1800f)
                                        shouldTake = false;
                                    else if (spotSec < eval.MissileSpotSec)
                                        shouldTake = true;
                                }
                            }

                            if (shouldTake)
                            {
                                eval.HasMissile = true;
                                eval.MaxMissileStandoffNm = prof.MaxStandoffWeaponNm;
                                eval.MissileSpeedKt = prof.MaxStandoffWeaponSpeedKt > 50f
                                    ? prof.MaxStandoffWeaponSpeedKt
                                    : DefaultMissileSpeedKt;
                                eval.MissileWeaponCount = missileCount;
                                eval.MissileLoadoutName = ld.Name ?? string.Empty;
                                eval.MissileReach = r;
                                eval.MissileCruiseKt = cruiseKt;
                                eval.MissileSpotSec = spotSec;
                                eval.MissileOrganicRadiusNm = missileEffRadiusNm;
                                eval.MissileReceiverEq = prof.ReceiverEquipment;
                                eval.MissileTanker = r.NeedsEmbarkedTankerLaunch
                                    ? new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq }
                                    : default;
                            }
                        }
                    }

                    if (isArm)
                    {
                        var r = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, prof.OrganicCombatRadiusNm, prof.MaxArmRangeNm,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            prof.CruiseFuelKgPerNm, packageCount: 2, oneWayOrganicReachNm: prof.OneWayOrganicReachNm));
                        if (r.IsReachable)
                        {
                            vtobHasReachableArm = true;
                            vtobArmAvail += ld.Available.Value;
                            if (!eval.HasArm || prof.MaxArmRangeNm > eval.MaxArmRangeNm)
                            {
                                eval.HasArm = true;
                                eval.MaxArmRangeNm = prof.MaxArmRangeNm;
                                eval.ArmSpeedKt = prof.MaxArmSpeedKt > 50f ? prof.MaxArmSpeedKt : 1200f;
                                eval.SeadReach = r;
                                eval.SeadCruiseKt = cruiseKt;
                                eval.SeadSpotSec = spotSec;
                                eval.SeadOrganicRadiusNm = prof.OrganicCombatRadiusNm;
                                eval.SeadReceiverEq = prof.ReceiverEquipment;
                                eval.SeadTanker = r.NeedsEmbarkedTankerLaunch
                                    ? new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq }
                                    : default;
                            }
                        }
                    }

                    if (isJam)
                    {
                        var jamReach = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, prof.OrganicCombatRadiusNm, 40f,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            prof.CruiseFuelKgPerNm, packageCount: 2, oneWayOrganicReachNm: prof.OneWayOrganicReachNm));
                        if (jamReach.IsReachable)
                        {
                            vtobJamAvail += ld.Available.Value;
                            if (!eval.HasJam ||
                                (!jamReach.RequiresTanker && eval.JamReach.RequiresTanker) ||
                                (jamReach.RequiresTanker == eval.JamReach.RequiresTanker && spotSec < eval.JamSpotSec))
                            {
                                eval.HasJam = true;
                                eval.JamReach = jamReach;
                                eval.JamCruiseKt = cruiseKt;
                                eval.JamSpotSec = spotSec;
                                eval.JamReceiverEq = prof.ReceiverEquipment;
                            }
                        }
                    }
                }

                // Cap per-airframe-type counts at vtob.Numbers so multiple loadouts never double-count aircraft.
                if (vtobHasReachableArm && vtobArmAvail > 0)
                    eval.SeadAircraftCount += Math.Min(vtob.Numbers, vtobArmAvail);
                if (vtobJamAvail > 0)
                    eval.JamAircraftCount += Math.Min(vtob.Numbers, vtobJamAvail);
            }

            return eval;
        }

        private static int CountAsuwMissilesInLoadout(Loadout ld)
        {
            if (ld?.AmmunitionAmounts == null)
                return 0;

            int count = 0;
            foreach (KeyValuePair<string, int> kv in ld.AmmunitionAmounts)
            {
                if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                    continue;
                AmmunitionParameters ap = AirOpsFuelAndReachHelper.GetCachedAmmoParams(kv.Key);
                if (ap != null && ap._type == Ammunition.Type.Missile &&
                    (ap._targetType == Ammunition.Target.ASuW || ap._secondaryTargetType == Ammunition.Target.ASuW))
                {
                    count += kv.Value;
                }
            }
            return count;
        }

        private static float EstimateCruiseSpeedKt(VehicleTypeOnBoard vtob, Loadout ld, string nation, FlightDeck deck)
        {
            IniHandler unitIni = ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
            if (unitIni == null)
                return DefaultCruiseSpeedKt;

            bool verticalLaunch = deck != null && vtob._type == VehicleType.VTOL && deck.LaunchesVertical(vtob, ld.Name);
            float kt = 0f;
            if (LoadoutSummary.TryGetAircraftFuelPlanningData(unitIni, ld.Name, out LoadoutSummary.AircraftFuelPlanningData fd, nation, verticalLaunch) &&
                fd.Aircraft != null)
            {
                float altM = fd.Aircraft._cruiseAltitudeFeet * 0.3048f;
                kt = FuelPlanning.StepSpeedMps(fd.Aircraft, 2, altM) * 1.943844f;
            }
            if (kt <= 0f || float.IsNaN(kt) || float.IsInfinity(kt))
            {
                float mach = unitIni.readValue("Performance", "CruiseMach", 0.72f);
                float altFt = unitIni.readValue("Performance", "CruiseAltitude", 25000f);
                kt = mach * Atmosphere.SpeedOfSound(Math.Max(0f, altFt * 0.3048f)) * 1.943844f;
            }
            if (kt <= 0f || float.IsNaN(kt) || float.IsInfinity(kt))
                return DefaultCruiseSpeedKt;
            return Mathf.Clamp(kt, 150f, 900f);
        }

        private static float EstimateDeckSpotAndAssembleSec(FlightDeck deck, VehicleTypeOnBoard vtob, Loadout ld, float timingsMult)
        {
            float readySec = ld._readyUpDuration > 0f ? ld._readyUpDuration : 600f;
            if (deck?._aiPreparationData != null)
            {
                for (int i = 0; i < deck._aiPreparationData.Count; i++)
                {
                    FlightDeckAIPreparationData prep = deck._aiPreparationData[i];
                    if (prep != null && prep._vehicle == vtob && prep._loadout == ld && prep._launchCount > 0 &&
                        prep._readyUpTime >= 0f && prep._readyUpTime < readySec)
                    {
                        readySec = prep._readyUpTime;
                    }
                }
            }

            float spawnGap = deck != null && deck._spawnInterval > 0f ? deck._spawnInterval * 2f : 30f;
            float mult = AirOpsStrikePlanMath.SanitizeTimingsMultiplier(timingsMult);
            float scaledSpawnAndAssemble = (readySec + spawnGap + DeckLaunchAndAssembleAllowanceSec) / mult;
            float caseCycleSec = deck != null ? AirOpsDeckGateService.Evaluate(deck).EstimatedDeckCycleDelaySec * 4f : 0f;
            float total = Math.Max(scaledSpawnAndAssemble, (readySec / mult) + caseCycleSec);
            return Mathf.Clamp(total, 120f, 2400f);
        }

        private static float EstimateWeaponFlightSec(float standoffNm, float weaponSpeedKt)
        {
            if (standoffNm <= 0f || weaponSpeedKt <= 0f)
                return 0f;
            return (standoffNm / weaponSpeedKt) * 3600f;
        }

        private static bool IsPermittedForAirstrike(VehicleTypeOnBoard vtob)
        {
            if (vtob._permittedUsages == null || vtob._permittedUsages.Count == 0)
                return true;
            if (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None))
                return false;
            return vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) ||
                   vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.Airstrike);
        }

        private static int CountRemainingStrikeAircraft(FlightDeck deck)
        {
            if (deck?._vehiclesOnBoard == null)
                return 0;

            int count = 0;
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob != null && vtob._objectType == ObjectBase.ObjectType.Aircraft && vtob._type != VehicleType.Helicopter &&
                    IsPermittedForAirstrike(vtob))
                {
                    count += vtob.Numbers;
                }
            }
            return count;
        }

        private static bool IsAiAmberThreatPresent(Taskforce tf, ObjectBase airbase)
        {
            if (tf == null || airbase == null)
                return false;

            bool hasInboundWeapons = false;
            bool recentlyHit = false;
            if (airbase is Vessel v && v.ThreatingTorpedo != null)
                hasInboundWeapons = true;
            if (airbase is Vessel vv && vv._compartments != null && vv._compartments.IntegrityPercentage < 0.99f)
                recentlyHit = true;

            float nearestAirNm = float.MaxValue;
            float nearestShipNm = float.MaxValue;
            bool hasMajorHvu = false;

            PlottingTable pt = tf.PlottingTable;
            if (pt?.LocalVehicles != null)
            {
                Vector3 basePos = airbase.transform.position;
                foreach (KeyValuePair<ObjectBase, Vehicle> kv in pt.LocalVehicles)
                {
                    ObjectBase tgt = kv.Key;
                    Vehicle track = kv.Value;
                    if (tgt == null || tgt.IsDestroyed || track == null || track.IsDormant.Value)
                        continue;
                    if (tf.RelationshipTo(tgt._taskforce) != RelationsState.Hostile)
                        continue;

                    float distNm = Vector3.Distance(basePos, tgt.transform.position) * SpearUnits.NmiPerUnity;
                    if (tgt._type == ObjectBase.ObjectType.Missile)
                    {
                        if (distNm <= 35f)
                            hasInboundWeapons = true;
                    }
                    else if (tgt._type == ObjectBase.ObjectType.Aircraft || tgt._type == ObjectBase.ObjectType.Helicopter)
                    {
                        if (distNm < nearestAirNm)
                            nearestAirNm = distNm;
                    }
                    else if (tgt._type == ObjectBase.ObjectType.Vessel)
                    {
                        if (distNm < nearestShipNm)
                            nearestShipNm = distNm;
                        if (distNm <= 300f &&
                            (tgt.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                             tgt.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                             tgt.HasRole(ObjectBaseParameters.UnitRoles.Landing)))
                        {
                            hasMajorHvu = true;
                        }
                    }
                }
            }

            return AirOpsSeaStateAndRastMath.IsAiAmberEmergencyAuthorized(
                hasInboundWeapons,
                recentlyHit,
                nearestAirNm < float.MaxValue ? nearestAirNm : -1f,
                nearestShipNm < float.MaxValue ? nearestShipNm : -1f,
                hasMajorHvu);
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
