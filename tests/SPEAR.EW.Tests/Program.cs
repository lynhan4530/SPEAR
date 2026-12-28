using System;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;

namespace EwCalibrationTest
{
    internal static partial class Program
    {
        private static int _failures;

        private static void CheckRelay()
        {
            static float Load(float distance, float jammerRange, float angle)
            {
                var profile = DatalinkEwProfile.FromTier(DatalinkJamTier.Tier1_DirectionalLpi);
                return NetworkEwMath.ComputeDatalinkJamLoad(in profile, distance, jammerRange,
                    75f, 5f, 1f, 1f, EcmArchitecture.MultiBeamAESA, 0f, 180f, angle);
            }
            float direct = Load(80, 12, 0), first = Load(50, 12, 60), second = Load(60, 30, 60);
            Assert(direct >= 1 && Math.Max(first, second) < 1 && Load(80, .5f, 60) >= 1,
                "Relay.Spatial", "Direct loss, clear bypass, close-in flooding still blocks a leg");
            var a = EwRelayTier.TierA_DedicatedAirGateway;
            var b = EwRelayTier.TierB_SurfaceShip;
            var c = EwRelayTier.TierC_HeloOrFighter;
            Assert(DatalinkRelayMath.GetMaxConcurrentLinks(a) == 10 && DatalinkRelayMath.GetMaxConcurrentLinks(b) == 6 &&
                DatalinkRelayMath.GetMaxConcurrentLinks(c) == 3 && DatalinkRelayMath.GetMaxConcurrentLinks(EwRelayTier.None) == 0,
                "Relay.Capacity", "10/6/3/0");
            Assert(Math.Abs(DatalinkRelayMath.ComputeCandidateScore(.5f, a, 100) - .30f) < .00001f &&
                DatalinkRelayMath.ComputeCandidateScore(.5f, b, 100) < DatalinkRelayMath.ComputeCandidateScore(.5f, c, 100),
                "Relay.Score", "Load, tier bias and path length");
            foreach (var arch in new[] { EcmArchitecture.Barrage, EcmArchitecture.Spot, EcmArchitecture.Deceptive, EcmArchitecture.MultiBeamAESA })
                Assert(DatalinkRelayMath.IsCoBandSelfJammingBlocked(true, arch) == (arch != EcmArchitecture.MultiBeamAESA) &&
                    !DatalinkRelayMath.IsCoBandSelfJammingBlocked(false, arch), "Relay.SelfJam", arch.ToString());
            Assert(DatalinkRelayMath.IsMissileEligibleForRelay(true, false, false, false) &&
                !DatalinkRelayMath.IsMissileEligibleForRelay(false, false, false, false) &&
                !DatalinkRelayMath.IsMissileEligibleForRelay(true, true, false, false) &&
                !DatalinkRelayMath.IsMissileEligibleForRelay(true, false, true, false) &&
                !DatalinkRelayMath.IsMissileEligibleForRelay(true, false, false, true),
                "Relay.Uplink", "Launcher-guided RF only, excluding command-only, active terminal and non-RF");
            Assert(DatalinkRelayMath.ComputeRelayedMissileEffectiveLoad(.8f, .1f) == .4f &&
                DatalinkRelayMath.ComputeRelayedMissileEffectiveLoad(.4f, .7f) == .7f, "Relay.Load", "Worse effective leg");
            var raw = new DynamicEwMod.State.C2VictimSnapshot(1.6f);
            var held = new DynamicEwMod.State.C2VictimSnapshot(1.6f, "R");
            var light = new DynamicEwMod.State.C2VictimSnapshot(.5f, "R");
            Assert(raw.LocalPlotOnly && raw.NoDatalinkSource && !raw.RelayRelievedIsolation &&
                held.Level == C2DisruptionLevel.Heavy && !held.LocalPlotOnly && !held.NoDatalinkSource &&
                held.RelayRelievedIsolation && held.NoRemoteOrient && held.NoDeconflict && held.OrientMult == raw.OrientMult &&
                held.LocalLevel == raw.Level && !light.RelayRelievedIsolation && light.C2Load == .5f,
                "Relay.C2", "Only severe network isolation is relieved");
            static float Signal(ReceiverTier tier, float range, float look = 1) =>
                DatalinkRelayMath.ComputeRelayEsmSignal(tier, .25f, range, look, out _, out _);
            Assert(Signal(ReceiverTier.Analog, 1) == 0 && Signal(ReceiverTier.EarlyDigital, 20) >= 1 &&
                Signal(ReceiverTier.EarlyDigital, 35) == 0 && Signal(ReceiverTier.Wideband, 45) > Signal(ReceiverTier.Wideband, 68) &&
                Signal(ReceiverTier.Wideband, 68) == 1 && Signal(ReceiverTier.Wideband, 90) == 0 &&
                Signal(ReceiverTier.Wideband, 45, .5f) == 0 && Signal(ReceiverTier.Wideband, 10, .6f) > Signal(ReceiverTier.Wideband, 10, .3f),
                "Relay.ESM", "Tier, inverse-square signal and look-through");
            var journal = new DynamicEwMod.State.ElintJournalStore();
            var observation = new DynamicEwMod.State.ElintObservation
            {
                EmitterKey = -(13 ^ 0x40000000), PlatformKey = 13, State = "RELAY", PlatformLabel = "hidden"
            };
            var firstReport = journal.Observe(observation, 1, 3).Snapshot;
            observation.Classified = true;
            observation.EmitterLabel = "hidden";
            var identified = journal.Observe(observation, 2, 4).Snapshot;
            Assert(journal.Count == 1 && firstReport.EmitterLabel == "Unknown datalink" &&
                identified.EmitterLabel == "Datalink relay" && firstReport.PlatformLabel == null &&
                identified.PlatformLabel == null && !identified.IsRadar, "Relay.Journal", "Anonymous before and after classification");

            static float Hot()
            {
                var tier = EwRelayTier.TierB_SurfaceShip;
                float load = DatalinkRelayMath.ComputeRelayedMissileEffectiveLoad(.7f, .4f);
                if (!DatalinkRelayMath.IsMissileEligibleForRelay(true, false, false, false) ||
                    DatalinkRelayMath.IsCoBandSelfJammingBlocked(true, EcmArchitecture.MultiBeamAESA)) return 0;
                return DatalinkRelayMath.ComputeCandidateScore(load, tier, 100) + DatalinkRelayMath.GetMaxConcurrentLinks(tier) +
                    DatalinkRelayMath.ComputeRelievedC2Snapshot(1.4f, true, out _) + Signal(ReceiverTier.Wideband, 30);
            }
            float sum = Hot();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) sum += Hot();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert(bytes == 0 && sum > 0, "Relay.GC", $"{bytes} bytes");
        }

        private static int Main()
        {
            Console.WriteLine("=== SPEAR.EW Offline Calibration & Zero-GC Suite ===");

            EwTableDatabase.Initialize(Console.WriteLine, typeof(Program).Assembly);

            Check1_TablesAndBandNormalization();
            CheckRelay();
            CheckSeekerJamNoiseCacheAndReceiverProfileZeroGc();
            Check2_DirectionalMainlobeVsSidelobe();
            Check3_EraStandoffBalance();
            Check4_FiniteBandDilution();
            Check5_EnergyModesAndColdWarLockout();
            Check6_ZeroGcHotPath();

            Check7_MissileEccmTableAndSpotChecks();
            Check8_MissingBonusNormalization();
            Check9_ContinuousBurnThroughAndDeceptiveSoftKill();
            Check10_ChaffJammerSynergy();
            Check11_SloppyHojAndAutoShutoffEmcon();
            Check12_TerminalEwZeroGcHotPath();

            Check13_EscortCoverDefaultsAndClamping();
            Check14_EscortBubbleInsideVsStraggler();
            Check15_SmartMultiPodThreatBandFocusing();
            Check16_JammerSurgeThermalLifecycle();
            Check17_EscortAndSurgeZeroGcHotPath();

            Check18_DatalinkTierJammingResistance();
            Check19_CrossBearingTriangulationGdop();
            Check20_MultiPodEsmBandParity();
            Check21_NetworkEwZeroGcHotPath();
            Check22_RealisticEraBacklobeEmi();

            Check23_AirborneTableHygiene();
            Check24_RatAirspeedFuelAndAltitudeBus();
            Check25_True3DGeometryAndLookUnder();
            Check26_EraSurgeAndWorkshopErpClamping();
            Check27_MultiBeamAesaAndDecmSalvoSaturation();
            Check28_Airborne3DZeroGcHotPath();
            Check29_ArmProfileAndRegressionGuards();

            Check30_RacetrackGeometryAndColdSideTurns();
            Check31_RacetrackStaggerPairingCounterRotateAndAltClamp();
            Check32_DualPodBankMaskingFollowCarrierAndAiStandoff();
            Check33_ShotCallerDeconflictionAndBandSplit();
            Check34_ShipBacklobeEmiMitigation();
            Check35_RacetrackAndShotCallerZeroGcHotPath();
            Check36_RacetrackPlacementAndRangeMath();
            Check37_RacetrackDriftCornerSyncAndApplyStart();
            Check38_PassiveIntercepts();
            Check39_ReceiverProfiles();
            Check41_ElintJournal();
            Check42_OffensiveEcmEmconStandby();
            Check43_ArmGenerationClassification();
            Check44_CounterArmCrewDelaysAndTriage();
            Check45_ThreeGenSeekerAndBlinkingMath();
            Check46_CounterArmZeroGcHotPath();
            Check47_DualArmSaturation();
            Check48_RadarWarmup();
            Check49_LandUmbrella();
            Check50_JammingAndZeroGc();
            Check51_IndependentArmBearings();
            Check52_BlinkTransmitterThreat();
            Check53_BlinkClusterZeroGc();
            Check54_C2AttackMathAndCaps();
            Check55_ConformalSectorWrapAndProfiles();
            Check56_C2AttackMathZeroGc();
            Check57_ExternalEwProfileParserAndBridge();
            CheckExternalRadarEccmOverrides();
            Check58_AutoEwCrew();
            Check59_AutoEwZeroGc();
            CheckEwAudit();
            CheckWarningOverhaul();
            CheckTriangulationOverlay();
            CheckInactiveJammerTerminalDecay();
            CheckAshmTerminalAuditRegression();
            EwDrawerStateTests.RunAll();

            Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED." : $"FAILED: {_failures} check(s) failed.");
            return _failures == 0 ? 0 : 1;
        }

        private static void CheckInactiveJammerTerminalDecay()
        {
            // 1. LockBreakCoast stays active while before expiry AND outside 1.25 nm, while decaying pull.
            var stage = TerminalSoftKillStage.LockBreakCoast;
            float pull = 0.60f;
            float offset = 0.04f;
            bool hasFrozen = true;
            TerminalEwMath.StepInactiveJammerTerminalDecay(ref stage, ref pull, ref offset, ref hasFrozen,
                nowSeconds: 100.5, lockBreakUntilSeconds: 101.5, rangeNmi: 1.80f, dtSeconds: 0.5f);
            Assert(stage == TerminalSoftKillStage.LockBreakCoast && hasFrozen && Math.Abs(pull - 0.40f) < 1e-4f,
                "InactiveJammer.HoldCoast", $"stage={stage}, hasFrozen={hasFrozen}, pull={pull:F2}");

            // 2. LockBreakCoast expires on range <= 1.25 nm even before timer, clears frozen pos, transitions to GateWalking.
            TerminalEwMath.StepInactiveJammerTerminalDecay(ref stage, ref pull, ref offset, ref hasFrozen,
                nowSeconds: 100.6, lockBreakUntilSeconds: 101.5, rangeNmi: 1.20f, dtSeconds: 0.1f);
            Assert(stage == TerminalSoftKillStage.GateWalking && !hasFrozen && pull > 0.10f,
                "InactiveJammer.RangeExpire", $"stage={stage}, hasFrozen={hasFrozen}, pull={pull:F2}");

            // 3. GateWalking decays pull and tapers offset to exact zero -> None.
            for (int i = 0; i < 20; i++)
            {
                TerminalEwMath.StepInactiveJammerTerminalDecay(ref stage, ref pull, ref offset, ref hasFrozen,
                    nowSeconds: 101.0 + i * 0.1, lockBreakUntilSeconds: 101.5, rangeNmi: 1.10f, dtSeconds: 0.1f);
            }
            Assert(stage == TerminalSoftKillStage.None && pull == 0f && offset == 0f && !hasFrozen,
                "InactiveJammer.DecayToNone", $"stage={stage}, pull={pull:F2}, offset={offset:F3}");

            // 4. LockBreakCoast expires on now >= lockBreakUntil even outside 1.25 nm (e.g. dead target at 2.0 nm).
            stage = TerminalSoftKillStage.LockBreakCoast;
            pull = 0.20f;
            offset = 0.03f;
            hasFrozen = true;
            TerminalEwMath.StepInactiveJammerTerminalDecay(ref stage, ref pull, ref offset, ref hasFrozen,
                nowSeconds: 102.0, lockBreakUntilSeconds: 101.5, rangeNmi: 2.00f, dtSeconds: 0.4f);
            Assert(stage == TerminalSoftKillStage.None && !hasFrozen && offset == 0f,
                "InactiveJammer.TimeExpireToNone", $"stage={stage}, hasFrozen={hasFrozen}, offset={offset:F3}");

            // 5. SoftKilledWideMiss is NEVER cleared or reverted by inactive-jammer / dead-target decay.
            stage = TerminalSoftKillStage.SoftKilledWideMiss;
            pull = 1.0f;
            offset = 3.5f;
            hasFrozen = false;
            TerminalEwMath.StepInactiveJammerTerminalDecay(ref stage, ref pull, ref offset, ref hasFrozen,
                nowSeconds: 120.0, lockBreakUntilSeconds: 101.5, rangeNmi: 0.50f, dtSeconds: 0.5f);
            Assert(stage == TerminalSoftKillStage.SoftKilledWideMiss && pull == 1.0f && offset == 3.5f,
                "InactiveJammer.PreserveWideMiss", $"stage={stage}, pull={pull:F2}, offset={offset:F2}");
        }

        private static void Check58_AutoEwCrew()
        {
            bool timing = true;
            for (int tier = 0; tier <= 4; tier++)
            {
                float urgent = AutoEwMath.ComputeUrgentIntervalSec(tier);
                timing &= urgent == 8 - tier && AutoEwMath.ComputeUrgentIntervalSec(tier, 2) == 2 * urgent;
                for (int i = 0; i < 128; i++)
                {
                    float normal = AutoEwMath.ComputeDecisionIntervalSec(tier, 123, i);
                    timing &= Math.Abs(normal - (30 - 4 * tier)) <= 1.5f && urgent < normal &&
                        normal == AutoEwMath.ComputeDecisionIntervalSec(tier, 123, i, 0.5f) &&
                        2 * normal == AutoEwMath.ComputeDecisionIntervalSec(tier, 123, i, 2);
                }
            }
            Assert(timing && AutoEwMath.ComputeUrgentIntervalSec(5, 9) == 14 &&
                AutoEwMath.ComputeUrgentIntervalSec(-1) == 8 &&
                AutoEwMath.ComputeDecisionIntervalSec(4, 123, 0) < AutoEwMath.ComputeDecisionIntervalSec(0, 123, 0) &&
                AutoEwMath.ComputeDecisionIntervalSec(2, 123, 0) != AutoEwMath.ComputeDecisionIntervalSec(2, 123, 1) &&
                AutoEwMath.ComputeDecisionIntervalSec(2, 124, 0) != AutoEwMath.ComputeDecisionIntervalSec(2, 123, 0),
                "Check58.Cadence", "Five tiers, deterministic jitter, urgent review and C2 bounds");

            static RadarEnergyMode Radar(bool contact = false, bool warning = false, float loss = 0,
                bool arm = false, bool flank = false, bool capped = false) =>
                AutoEwMath.EvaluateRadarPosture(contact, warning, loss > 0, loss, arm, flank, capped);
            Assert(Radar() == RadarEnergyMode.Lpi && Radar(contact: true) == RadarEnergyMode.Balanced &&
                Radar(warning: true) == RadarEnergyMode.Balanced && Radar(loss: 24.99f) == RadarEnergyMode.Balanced &&
                Radar(loss: 25) == RadarEnergyMode.BurnThrough && Radar(loss: 90, arm: true) == RadarEnergyMode.Balanced &&
                Radar(loss: 90, flank: true) == RadarEnergyMode.Balanced && Radar(loss: 90, capped: true) == RadarEnergyMode.Balanced,
                "Check58.Posture", "Contact, warning, 25 percent, ARM, flank and bus cap");

            static (bool noChange, JammerEnergyMode mode, JammerFocusBand band) Focus(float nm,
                bool coordinated = false, bool pure = false, bool fcr = false, bool inbound = true) =>
                AutoEwMath.EvaluateJammerFocusAndMode(pure, coordinated, inbound, nm, fcr, false);
            var seeker = (false, JammerEnergyMode.Spot, JammerFocusBand.MissileSeekers);
            Assert(Focus(26) == (false, JammerEnergyMode.Wide, JammerFocusBand.Auto) &&
                Focus(26, fcr: true) == (false, JammerEnergyMode.Spot, JammerFocusBand.FireControl) &&
                Focus(25, fcr: true) == seeker && Focus(12.01f, true).noChange &&
                Focus(12, true) == seeker && Focus(5, true, inbound: false).noChange &&
                Focus(5, true, true).noChange && Focus(5, pure: true).noChange,
                "Check58.Allocation", "Standby, FCR, terminal defense, Shot Caller and C2 ownership");

            Assert(AutoEwMath.EvaluatePodStrategy(false, 66, 0, 0, 2) == AirbornePodStrategy.EcoLoiter &&
                AutoEwMath.EvaluatePodStrategy(false, 10, 2, 2, 2) == AirbornePodStrategy.EcoLoiter &&
                AutoEwMath.EvaluatePodStrategy(true, 55, 0, 1, 2) == AirbornePodStrategy.FullCorridor &&
                AutoEwMath.EvaluatePodStrategy(true, 56, 0, 1, 2) == AirbornePodStrategy.AutoSplit &&
                AutoEwMath.EvaluatePodStrategy(true, 80, 1, 2, 1) == AirbornePodStrategy.FullCorridor &&
                AutoEwMath.EvaluatePodStrategy(true, 30, 1, 2, 2) == AirbornePodStrategy.AutoSplit,
                "Check58.Pods", "Loiter, corridor and split priority");
            Assert(AutoEwMath.EvaluateQuietJamming(true, true, 15.01f, false) == true &&
                AutoEwMath.EvaluateQuietJamming(true, true, 15, false) == false &&
                AutoEwMath.EvaluateQuietJamming(true, false, 40, false) == false &&
                AutoEwMath.EvaluateQuietJamming(true, false, 5, true) == null &&
                AutoEwMath.EvaluateQuietJamming(false, true, 40, false) == null,
                "Check58.Quiet", "Fighter bus only, 15 nm restore, EMCON veto");

            static bool Surge(float heat, bool active = false, bool hot = false, bool radiating = true,
                float range = 25f, int screened = 0, float sam = 55, bool pure = false) =>
                AutoEwMath.EvaluateJammerSurge(radiating, active, hot, heat, true, range, screened, sam, pure);
            Assert(Surge(.40f) && !Surge(.401f) && Surge(.84f, true) && !Surge(.85f, true) &&
                !Surge(.1f, true, true) && !Surge(.1f, hot: true) && !Surge(.1f, true, radiating: false) &&
                !Surge(.1f, true, range: 26) && Surge(.1f, range: 26, screened: 1) &&
                !Surge(.1f, range: 26, screened: 1, sam: 56) && !Surge(.1f, range: 26, screened: 1, pure: true) &&
                Surge(.1f, pure: true) && !AutoEwMath.EvaluateJammerSurge(true, false, false, 0, false, 5, 0, 55, false),
                "Check58.Surge", "Thermal hysteresis, radiation, lockout, escort and pure C2");
        }

        private static void Check59_AutoEwZeroGc()
        {
            static float Sample(int i)
            {
                bool on = (i & 1) != 0;
                float nm = i % 80;
                var focus = AutoEwMath.EvaluateJammerFocusAndMode(false, on, true, nm, !on, on);
                float value = AutoEwMath.ComputeDecisionIntervalSec(i % 5, i, i + 1, 1.5f) +
                    AutoEwMath.ComputeUrgentIntervalSec(i % 5, 2f) + (int)focus.mode + (int)focus.band;
                value += (int)AutoEwMath.EvaluateRadarPosture(on, false, on, nm, false, false, false);
                value += (int)AutoEwMath.EvaluatePodStrategy(on, nm, i % 3, i % 4, 2);
                if (AutoEwMath.EvaluateQuietJamming(true, on, nm, false) == true) value++;
                if (AutoEwMath.EvaluateJammerSurge(true, on, false, i % 100 / 100f, true, nm, 1, nm, false)) value++;
                return value;
            }

            float sink = Sample(1);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++) sink += Sample(i);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert(bytes == 0 && sink > 0, "Check59.AutoEwZeroGC", $"{bytes} bytes in 100,000 reviews");
        }

        private static void Check41_ElintJournal()
        {
            var store = new DynamicEwMod.State.ElintJournalStore();
            var list = new System.Collections.Generic.List<DynamicEwMod.State.ElintJournalStore.Record>(16);

            static DynamicEwMod.State.ElintObservation Obs(
                int key, int plat, int brg, string state, bool classified, string label,
                string platform = null, bool radar = true,
                DynamicEwMod.State.SourceKind src = DynamicEwMod.State.SourceKind.Local) =>
                new DynamicEwMod.State.ElintObservation
                {
                    EmitterKey = key,
                    PlatformKey = plat,
                    BearingDeg = brg,
                    BandLabel = "X Band",
                    State = state,
                    StrengthLabel = "Medium",
                    IsRadar = radar,
                    WarningOnly = false,
                    Classified = classified,
                    Progress = classified ? 1f : 0.4f,
                    EmitterLabel = label,
                    PlatformLabel = platform,
                    ReporterName = "Spruance",
                    Source = src
                };

            // 1. First/last heard, snapshot immutability, independent emitters sharing a platform key
            store.BeginScan(10);
            var r1 = store.Observe(Obs(1, 100, 45, "SEARCH", false, "Top Plate"), 10, 14);
            var r2 = store.Observe(Obs(2, 100, 45, "JAM", false, "Buket", radar: false), 10, 14);
            Assert(r1.FirstHeard == 10 && r1.LastHeard == 10 && r1.Snapshot.EmitterLabel == "Unknown radar",
                "Journal.FirstUnknown", "Unclassified radar stored as Unknown radar");
            Assert(r2.Snapshot.EmitterLabel == "Unknown jammer" && r1.Snapshot.PlatformLabel == null && r2.Snapshot.PlatformLabel == null,
                "Journal.Independent", "Separate emitter records on same platform do not invent identity");

            // 2. Classification, state change, shared fix, and steady-state non-duplication
            store.BeginScan(12);
            store.MarkLive(1, 16);
            store.Observe(Obs(1, 100, 47, "LOCK", true, "MR-760", platform: "Sovremenny",
                src: DynamicEwMod.State.SourceKind.SharedFix), 12, 16);
            Assert(r1.Snapshot.EmitterLabel == "MR-760" && r1.Snapshot.PlatformLabel == "Sovremenny"
                && r1.Snapshot.Source == DynamicEwMod.State.SourceKind.SharedFix,
                "Journal.Milestones", "Classification, platform snapshot, and shared fix recorded");
            int eventsAfterMilestones = r1.EventCount;
            Assert(eventsAfterMilestones == 4, "Journal.EventCount",
                $"Expected 4 milestones (Detected, Classified, StateChanged, SharedFix), got {eventsAfterMilestones}");

            // Repeat unchanged observation -> no duplicate timeline events
            store.Observe(Obs(1, 100, 47, "LOCK", true, "MR-760", platform: null,
                src: DynamicEwMod.State.SourceKind.SharedFix), 13, 17);
            Assert(r1.EventCount == eventsAfterMilestones && r1.Snapshot.PlatformLabel == "Sovremenny",
                "Journal.NoSpamAndKeepPlatform", "Unchanged scans do not spam timeline or erase known platform");

            // 3. Silence & view filtering (Live / History / All + alertsOnly)
            store.BeginScan(20); // neither emitter marked live -> both become silent
            store.Query(DynamicEwMod.State.JournalView.Live, false, list);
            Assert(list.Count == 0, "Journal.LiveEmpty", "Silent emitters leave Live view");
            store.Query(DynamicEwMod.State.JournalView.History, false, list);
            Assert(list.Count == 2, "Journal.HistoryCount", "Both silent emitters appear in History view");
            store.Query(DynamicEwMod.State.JournalView.History, true, list);
            Assert(list.Count == 1 && list[0].Snapshot.EmitterKey == 1,
                "Journal.AlertsFilter", "Warnings-only filters to LOCK/LAUNCH");

            // 4. Reacquisition after silence + timeline cap (16)
            store.Observe(Obs(1, 100, 50, "LAUNCH", true, "MR-760"), 25, 30);
            Assert(r1.EventCount == eventsAfterMilestones + 2,
                "Journal.ReacquireAndLaunch", "Reacquired and StateChanged to LAUNCH recorded");
            for (int k = 0; k < 25; k++)
                store.Observe(Obs(1, 100, 50, (k & 1) == 0 ? "TRACK" : "LOCK", true, "MR-760"), 26 + k, 32 + k);
            Assert(r1.EventCount == DynamicEwMod.State.ElintJournalStore.TimelineLimit,
                "Journal.TimelineCap", "Timeline stays bounded at 16 events");

            // 5. Pin, personal label/note capping, and bounded eviction protecting pinned silent records
            r2.Pinned = true;
            r2.PersonalLabel = new string('A', 80);
            r2.Note = new string('B', 200);
            Assert(r2.PersonalLabel.Length == DynamicEwMod.State.ElintJournalStore.LabelLimit
                && r2.Note.Length == DynamicEwMod.State.ElintJournalStore.NoteLimit,
                "Journal.AnnotationCap", "Personal label and note length-capped");
            for (int id = 10; id < 10 + DynamicEwMod.State.ElintJournalStore.Capacity + 10; id++)
                store.Observe(Obs(id, id + 1000, id % 360, "SEARCH", false, "Radar"), 60 + id * 0.01, 61 + id * 0.01);
            Assert(store.Count == DynamicEwMod.State.ElintJournalStore.Capacity && store.Find(2) != null && store.Find(2).Pinned,
                "Journal.EvictionProtectsPinned", "Capacity capped at 256 and pinned silent entry preserved");

            // 6. Steady-state zero-GC observation check
            var steady = Obs(10 + DynamicEwMod.State.ElintJournalStore.Capacity + 9, 9999, 120, "SEARCH", true, "MR-760", "Target");
            store.Observe(steady, 500, 510);
            long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
                store.Observe(steady, 500 + i * 0.0001, 510 + i * 0.0001);
            long deltaAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
            Assert(deltaAlloc == 0, "Journal.ZeroGc", $"Steady-state observations allocated {deltaAlloc} bytes");

            // 7. Mission clock rollback clears store
            store.Advance(1.0);
            Assert(store.Count == 0, "Journal.ClockReset", "Clock rollback clears mission journal");
        }

        private static void Check39_ReceiverProfiles()
        {
            Assert(EwTableDatabase.ReceiverCount > 0 &&
                EwTableDatabase.ReceiverProfile("AN/SLQ-32_ESM") == ReceiverTier.Analog,
                "ESM.Profile", "Embedded receiver table and exact game ID");
            Assert(EwTableDatabase.ReceiverProfile("mod_SLQ-32(V)7_ESM") == ReceiverTier.Wideband &&
                EwTableDatabase.ReceiverProfile("SLQ-32(V)4") == ReceiverTier.EarlyDigital,
                "ESM.Variants", "Workshop suffix and distinct version IDs");
            Assert(EwTableDatabase.ReceiverProfile("US_Aircraft_ESM", "usn_ep-3e") == ReceiverTier.Wideband &&
                EwTableDatabase.ReceiverProfile("WLR-1", "usn_ep-3e") == ReceiverTier.Analog &&
                EwTableDatabase.ReceiverProfile(null) == ReceiverTier.EarlyDigital,
                "ESM.Fallback", "Generic overrides, explicit precedence and unknown fallback");
        }

        private static void Check38_PassiveIntercepts()
        {
            var first = new DynamicEwMod.State.InterceptProgress();
            var second = new DynamicEwMod.State.InterceptProgress();
            first.Observe(1, 10, 2, 4);
            Assert(first.Fraction == 0 && !first.Observe(1, 10, 2, 4),
                "ESM.First", "First reception and duplicate reports give no progress");
            first.Observe(2, 12, 2, 4);
            second.Observe(2, 12, 2, 4);
            Assert(first.Fraction == 0.5f && second.Fraction == 0,
                "ESM.Separate", "Independent emitter progress");
            first.Observe(5, 18, 2, 4);
            Assert(first.Fraction == 0.5f && first.LastHeard == 18,
                "ESM.Pause", "Reacquisition earns no credit for silence");
            first.Observe(6, 20, 2, 4);
            Assert(first.Fraction == 1 && !first.Expired(139, 120) && first.Expired(140, 120)
                && first.Expired(19, 120), "ESM.Retention", "Resume, expire and discard on time reversal");
            second.Observe(3, 12, 2, 0);
            Assert(second.Fraction == 0, "ESM.Frozen", "Paused mission time gives no progress");
        }

        internal static void Assert(bool cond, string label, string detail)
        {
            if (cond)
            {
                Console.WriteLine($"[PASS] {label}: {detail}");
            }
            else
            {
                _failures++;
                Console.WriteLine($"[FAIL] {label}: {detail}");
            }
        }

        private static void Check1_TablesAndBandNormalization()
        {
            Assert(EwTableDatabase.RadarEntryCount >= 1000, "Check1.RadarCount", $"{EwTableDatabase.RadarEntryCount} unique radars");
            Assert(EwTableDatabase.EcmEntryCount >= 180, "Check1.EcmCount", $"{EwTableDatabase.EcmEntryCount} unique ECMs");

            Assert(EwTableDatabase.TryNormalizeBandString("I-Band", out var b1) && b1 == "X-Band", "Check1.I-Band", b1);
            Assert(EwTableDatabase.TryNormalizeBandString("D-Band", out var b2) && b2 == "L-Band", "Check1.D-Band", b2);
            Assert(EwTableDatabase.TryNormalizeBandString("E-Band", out var b3) && b3 == "S-Band", "Check1.E-Band", b3);
            Assert(EwTableDatabase.TryNormalizeBandString("F-Band", out var b4) && b4 == "S-Band", "Check1.F-Band", b4);
            Assert(EwTableDatabase.TryNormalizeBandString("G-Band", out var b5) && b5 == "C-Band", "Check1.G-Band", b5);
            Assert(EwTableDatabase.TryNormalizeBandString("X-Band,Ku-Band", out var b6) && b6 == "X-Band", "Check1.Multi", b6);
            Assert(EwTableDatabase.TryNormalizeBandString("UHF", out var b7) && b7 == "UHF-Band", "Check1.UHF", b7);
            Assert(EwTableDatabase.TryNormalizeBandString("Ka-Band # squawk", out var b8) && b8 == "Ka-Band", "Check1.Comment", b8);
            Assert(!EwTableDatabase.TryNormalizeBandString("Visible+IR", out _), "Check1.OpticalIR", "Unmapped as expected");

            var ljg346 = EwTableDatabase.GetRadarProfile("LJG-346", 0.2f, false);
            var type346P2027 = EwTableDatabase.GetRadarProfile("Type 346A (P2027)", 0.35f, false);
            var aps138 = EwTableDatabase.GetRadarProfile("AN/APS-138", 0f, false);
            var sps49 = EwTableDatabase.GetRadarProfile("SPS-49", 0f, false);
            Assert(ljg346.Tier == RadarEccmTier.AESA && ljg346.CanElectronicSteer, "Check1.LJG346", $"Tier={ljg346.Tier}, Steer={ljg346.CanElectronicSteer}");
            Assert(type346P2027.Tier == RadarEccmTier.AESA && type346P2027.CanElectronicSteer, "Check1.Type346P2027", $"Tier={type346P2027.Tier}, Steer={type346P2027.CanElectronicSteer}");
            Assert(aps138.Tier == RadarEccmTier.Monopulse && sps49.Tier == RadarEccmTier.Monopulse,
                "Check1.E2cAndSps49Monopulse", $"APS-138={aps138.Tier}, SPS-49={sps49.Tier}");
        }

        private static void Check2_DirectionalMainlobeVsSidelobe()
        {
            var mech = RadarEwProfile.FromTier(RadarEccmTier.LegacyMechanical, 0f);
            var aesa = RadarEwProfile.FromTier(RadarEccmTier.AESA, 0f);

            float boresight = EwPhysicsMath.ComputeAngularAttenuation(0f, 2.0f, in mech);
            float mech90 = EwPhysicsMath.ComputeAngularAttenuation(90f, 2.0f, in mech);
            float aesa90 = EwPhysicsMath.ComputeAngularAttenuation(90f, 2.0f, in aesa);

            Assert(Math.Abs(boresight - 1.0f) < 0.001f, "Check2.Boresight", $"atten={boresight:0.000}");
            Assert(mech90 > aesa90 * 100f, "Check2.SidelobeContrast", $"Mech90={mech90:0.00000}, AESA90={aesa90:0.0000000}");

            // Check 90 deg off-axis retention against a tactical 2 kW standoff jammer at 120 km
            double distUnity = 120000.0 / EwPhysicsMath.UnityToMeters;
            double distSqUnity = distUnity * distUnity;
            double jamGain = Math.Pow(10.0, 0.5); // 5 dB

            double mechNoise90 = EwPhysicsMath.ComputeStandoffNoiseFactor(2.0, jamGain, EwPhysicsMath.ComputeEffectiveEccmResidual(1f, mech.BaseJamResistance), 2.0 / 6.0, mech90, distSqUnity);
            double aesaNoise90 = EwPhysicsMath.ComputeStandoffNoiseFactor(2.0, jamGain, EwPhysicsMath.ComputeEffectiveEccmResidual(1f, aesa.BaseJamResistance), 2.0 / 6.0, aesa90, distSqUnity);

            double mechBaseRange = 180000.0;
            double aesaBaseRange = 300000.0;
            double mechRange90 = EwPhysicsMath.ComputeCombinedBurnThroughMeters(mechNoise90, 0.0, 25.0, 1200.0, Math.Pow(10.0, 3.6), 3.0, 1.0, mechBaseRange);
            double aesaRange90 = EwPhysicsMath.ComputeCombinedBurnThroughMeters(aesaNoise90, 0.0, 25.0, 1200.0, Math.Pow(10.0, 4.2), 3.0, 1.0, aesaBaseRange);

            double mechRet = mechRange90 / mechBaseRange;
            double aesaRet = aesaRange90 / aesaBaseRange;
            Assert(mechRet >= 0.45 && mechRet <= 0.90, "Check2.MechOffAxisRetention", $"{mechRet * 100:0.0}% retained (flank bleed visible)");
            Assert(aesaRet >= 0.99, "Check2.AesaOffAxisRetention", $"{aesaRet * 100:0.0}% retained");
        }

        private static void Check3_EraStandoffBalance()
        {
            var mech = EwTableDatabase.GetRadarProfile("SPS-40", 0f, false);
            var pesa = EwTableDatabase.GetRadarProfile("SPY-1A", 0f, false);
            var aesa = EwTableDatabase.GetRadarProfile("Type 346A", 0f, false);
            var buket = EwTableDatabase.GetEcmProfile("Buket_OECM", false);
            var ngj = EwTableDatabase.GetEcmProfile("AN/ALQ-249", false);

            // Real Vanilla Tu-16P (Buket_OECM: 15 kW, 5 dB, 7 bands, Barrage) at 34 nm (63 km) vs 50 m^2 target
            double distUnity = 63000.0 / EwPhysicsMath.UnityToMeters;
            double distSqUnity = distUnity * distUnity;
            double buketGain = Math.Pow(10.0, 0.5); // 5 dB
            float buketBand = EwPhysicsMath.ComputeBandPowerFactor(7, in buket, JammerEnergyMode.Wide, true);

            double mechNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(15.0, buketGain, EwPhysicsMath.ComputeEffectiveEccmResidual(0.25f, mech.BaseJamResistance, buket.Architecture), buketBand, 1.0, distSqUnity);
            double pesaNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(15.0, buketGain, EwPhysicsMath.ComputeEffectiveEccmResidual(0.25f, pesa.BaseJamResistance, buket.Architecture), buketBand, 1.0, distSqUnity);
            double aesaNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(15.0, buketGain, EwPhysicsMath.ComputeEffectiveEccmResidual(0.25f, aesa.BaseJamResistance, buket.Architecture), buketBand, 1.0, distSqUnity);

            double ngjBand = EwPhysicsMath.ComputeBandPowerFactor(6, in ngj, JammerEnergyMode.Wide, true);
            double aesaVsNgjNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(25.0, Math.Pow(10.0, 1.2), EwPhysicsMath.ComputeEffectiveEccmResidual(1.0f, aesa.BaseJamResistance, ngj.Architecture), ngjBand, 1.0, distSqUnity);

            double mechBase = 407400.0;
            double spyBase = 463000.0;
            double mechBt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(mechNoise, 0.0, 50.0, 255.0, Math.Pow(10.0, 3.6), 3.0, 1.0, mechBase);
            double pesaBt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(pesaNoise, 0.0, 50.0, 4000.0, Math.Pow(10.0, 4.4), 3.0, 1.0, spyBase);
            double aesaBt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(aesaNoise, 0.0, 50.0, 4000.0, Math.Pow(10.0, 4.4), 3.0, 1.0, spyBase);
            double aesaVsNgjBt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(aesaVsNgjNoise, 0.0, 50.0, 4000.0, Math.Pow(10.0, 4.4), 3.0, 1.0, spyBase);

            double mechLoss = 1.0 - (mechBt / mechBase);
            double pesaLoss = 1.0 - (pesaBt / spyBase);
            double aesaLoss = 1.0 - (aesaBt / spyBase);
            double aesaNgjLoss = 1.0 - (aesaVsNgjBt / spyBase);

            Assert(mechLoss >= 0.80, "Check3.ColdWarMainlobeLoss", $"{mechLoss * 100:0.0}% loss (Cold War heavy blind)");
            Assert(pesaLoss >= 0.55 && pesaLoss <= 0.85, "Check3.Spy1aVsBuket", $"{pesaLoss * 100:0.0}% loss (PESA moderate)");
            Assert(aesaLoss < pesaLoss && aesaLoss <= 0.70, "Check3.AesaVsColdWar", $"AESA={aesaLoss * 100:0.0}% < PESA={pesaLoss * 100:0.0}%");
            Assert(aesaNgjLoss > aesaLoss + 0.15, "Check3.ModernNgjVsAesa", $"NGJ={aesaNgjLoss * 100:0.0}% > Buket={aesaLoss * 100:0.0}%");
        }

        private static void Check4_FiniteBandDilution()
        {
            var barrage = EwTableDatabase.GetEcmProfile("Buket_OECM", false);
            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            var ngj = EwTableDatabase.GetEcmProfile("AN/ALQ-249", false);

            float fBar = EwPhysicsMath.ComputeBandPowerFactor(9, in barrage, JammerEnergyMode.Wide, true);
            float f99 = EwPhysicsMath.ComputeBandPowerFactor(6, in alq99, JammerEnergyMode.Wide, true);
            float fNgj3 = EwPhysicsMath.ComputeBandPowerFactor(3, in ngj, JammerEnergyMode.Wide, true);
            float fSpot = EwPhysicsMath.ComputeBandPowerFactor(6, in alq99, JammerEnergyMode.Spot, true);
            float fSpotOff = EwPhysicsMath.ComputeBandPowerFactor(6, in alq99, JammerEnergyMode.Spot, false);

            float expected99 = (float)Math.Sqrt(2.0 / 6.0);
            Assert(Math.Abs(fBar - 0.35f) < 0.001f, "Check4.Barrage9", $"factor={fBar:0.000}");
            Assert(Math.Abs(f99 - expected99) < 0.001f, "Check4.Alq99", $"factor={f99:0.000}");
            Assert(Math.Abs(fNgj3 - 1.0f) < 0.001f, "Check4.MultiBeamAesa3", $"factor={fNgj3:0.000}");
            Assert(fSpot > f99 && fSpot <= 1.0f, "Check4.SpotFocus", $"spot={fSpot:0.000} > wide={f99:0.000}");
            Assert(Math.Abs(fSpotOff - (f99 * 0.25f)) < 0.001f, "Check4.SpotOffBand", $"off={fSpotOff:0.000} == 0.25*wide");
        }

        private static void Check5_EnergyModesAndColdWarLockout()
        {
            var aesa = RadarEwProfile.FromTier(RadarEccmTier.AESA, 0f);
            var pesa = RadarEwProfile.FromTier(RadarEccmTier.PESA, 0f);
            var lpi = RadarEwProfile.FromTier(RadarEccmTier.LPI, 0f);
            var mech = RadarEwProfile.FromTier(RadarEccmTier.LegacyMechanical, 0f);

            EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in aesa, true, out float sigBurn, out _, out float esmBurn);
            EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in aesa, false, out _, out float rngFlankAesa, out _);
            EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in pesa, false, out float sigPesa, out float rngFlankPesa, out float esmPesa);
            EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in lpi, false, out _, out float rngFlankLpi, out float esmLpiBurn);
            EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.Lpi, in aesa, false, out _, out float rngLpi, out float esmLpi);
            EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in mech, true, out float sigMech, out float rngMech, out float esmMech);

            double burnGain = Math.Pow(sigBurn, 0.25); // ~1.368 -> +37%
            Assert(burnGain >= 1.25 && burnGain <= 1.42, "Check5.BurnThroughGain", $"+{(burnGain - 1.0) * 100:0.0}%");
            Assert(Math.Abs(rngFlankAesa - 0.78f) < 0.01f && Math.Abs(rngFlankPesa - 0.62f) < 0.01f && rngFlankLpi >= 0.79f,
                "Check5.BurnFlankEraDiff", $"PESA={rngFlankPesa:0.00}, AESA={rngFlankAesa:0.00}, LPI={rngFlankLpi:0.00}");
            Assert(esmPesa > esmBurn && esmBurn > esmLpiBurn,
                "Check5.BurnEsmEraDiff", $"PESA={esmPesa:0.00}x, AESA={esmBurn:0.00}x, LPI={esmLpiBurn:0.00}x");
            Assert(rngLpi < 0.80f && esmLpi < 0.30f, "Check5.LpiStealth", $"rng={rngLpi:0.00}, esm={esmLpi:0.00}");
            Assert(Math.Abs(sigMech - 1.0f) < 0.001f && Math.Abs(rngMech - 1.0f) < 0.001f && Math.Abs(esmMech - 1.0f) < 0.001f,
                "Check5.ColdWarLockout", "Mechanical dish locked at 1.0");
        }

        private static void Check6_ZeroGcHotPath()
        {
            var profile = RadarEwProfile.FromTier(RadarEccmTier.AESA, 0.2f);
            var ecm = EcmEwProfile.FromArchitecture(EcmArchitecture.MultiBeamAESA, 3);

            // Warmup JIT
            for (int i = 0; i < 100; i++)
            {
                float att = EwPhysicsMath.ComputeAngularAttenuation(12f, 2f, in profile);
                float bf = EwPhysicsMath.ComputeBandPowerFactor(6, in ecm, JammerEnergyMode.Spot, true);
                EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in profile, true, out float sm, out float rm, out _);
                double nf = EwPhysicsMath.ComputeStandoffNoiseFactor(100.0, 10.0, 0.15, bf, att, 1000000.0);
                _ = EwPhysicsMath.ComputeCombinedBurnThroughMeters(nf, 50.0, 5.0, 1000.0 * sm, 10000.0, 3.0, 1.0, 300000.0 * rm);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                float att = EwPhysicsMath.ComputeAngularAttenuation(12f, 2f, in profile);
                float bf = EwPhysicsMath.ComputeBandPowerFactor(6, in ecm, JammerEnergyMode.Spot, true);
                EwPhysicsMath.ComputeRadarModeFactors(RadarEnergyMode.BurnThrough, in profile, true, out float sm, out float rm, out _);
                double nf = EwPhysicsMath.ComputeStandoffNoiseFactor(100.0, 10.0, 0.15, bf, att, 1000000.0);
                sink += EwPhysicsMath.ComputeCombinedBurnThroughMeters(nf, 50.0, 5.0, 1000.0 * sm, 10000.0, 3.0, 1.0, 300000.0 * rm);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;

            Assert(alloc == 0 && sink > 0, "Check6.ZeroGC", $"allocated={alloc} bytes over 10,000 iterations");
        }

        private static void Check7_MissileEccmTableAndSpotChecks()
        {
            Assert(EwTableDatabase.MissileEntryCount >= 490, "Check7.MissileCount", $"{EwTableDatabase.MissileEntryCount} unique RF/Command/ARM missiles");
            Assert(EwTableDatabase.MissingBonusNonArmMissileCount >= 30, "Check7.MissingNonArmCount", $"{EwTableDatabase.MissingBonusNonArmMissileCount} missing-bonus non-ARM RF/Command");
            Assert(EwTableDatabase.MissingBonusMissileCount >= 60, "Check7.MissingTotalCount", $"{EwTableDatabase.MissingBonusMissileCount} total missing-bonus RF/Command/ARM");

            // Exact table spot checks across all 4 SeekerEccmTier eras
            Assert(EwTableDatabase.TryGetMissileProfile("wp_40n6", out var p40n6) && p40n6.Tier == SeekerEccmTier.AESA_Imaging && p40n6.WasMissingIniBonus,
                "Check7.40N6", $"Tier={p40n6.Tier}, Missing={p40n6.WasMissingIniBonus}, DefAJB={p40n6.DefaultAntiJammerBonus:0.00}");
            Assert(EwTableDatabase.TryGetMissileProfile("wp_48n6e3", out var p48n6) && p48n6.Tier == SeekerEccmTier.ModernMonopulse && p48n6.WasMissingIniBonus,
                "Check7.48N6E3", $"Tier={p48n6.Tier}, Missing={p48n6.WasMissingIniBonus}, DefAJB={p48n6.DefaultAntiJammerBonus:0.00}");
            Assert(EwTableDatabase.TryGetMissileProfile("wp_9m96e", out var p9m96) && p9m96.Tier == SeekerEccmTier.ModernMonopulse && p9m96.WasMissingIniBonus,
                "Check7.9M96E", $"Tier={p9m96.Tier}, Missing={p9m96.WasMissingIniBonus}, DefAJB={p9m96.DefaultAntiJammerBonus:0.00}");
            Assert(EwTableDatabase.TryGetMissileProfile("usn_siaw", out var pSiaw) && pSiaw.Tier == SeekerEccmTier.AESA_Imaging && pSiaw.WasMissingIniBonus,
                "Check7.SIAW", $"Tier={pSiaw.Tier}, Missing={pSiaw.WasMissingIniBonus}, DefAJB={pSiaw.DefaultAntiJammerBonus:0.00}");
            Assert(EwTableDatabase.TryGetMissileProfile("uk_brimstone_mmw_heli", out var pBrim) && pBrim.Tier == SeekerEccmTier.ModernMonopulse && pBrim.WasMissingIniBonus,
                "Check7.BrimstoneMMW", $"Tier={pBrim.Tier}, Missing={pBrim.WasMissingIniBonus}");
            Assert(EwTableDatabase.TryGetMissileProfile("usa_agm-114l_misaka", out var pHell) && pHell.Tier == SeekerEccmTier.ModernMonopulse && pHell.WasMissingIniBonus,
                "Check7.AGM114L", $"Tier={pHell.Tier}, Missing={pHell.WasMissingIniBonus}");

            Assert(EwTableDatabase.TryGetMissileProfile("wp_ss-n-2", out var pStyx) && pStyx.Tier == SeekerEccmTier.ConicalScan,
                "Check7.Styx", $"Tier={pStyx.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("fr_mm-38", out var pMm38) && pMm38.Tier == SeekerEccmTier.EarlyMonopulse,
                "Check7.ExocetMM38", $"Tier={pMm38.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("fr_am-39", out var pAm39) && pAm39.Tier == SeekerEccmTier.EarlyMonopulse,
                "Check7.ExocetAM39", $"Tier={pAm39.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("usn_rgm-84a", out var pHpnA) && pHpnA.Tier == SeekerEccmTier.EarlyMonopulse,
                "Check7.HarpoonA", $"Tier={pHpnA.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("usn_rgm-84d", out var pHpnD) && pHpnD.Tier == SeekerEccmTier.ModernMonopulse,
                "Check7.HarpoonD", $"Tier={pHpnD.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("b-2_lrasm", out var pLrasm) && pLrasm.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.LRASM", $"Tier={pLrasm.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("rfn_3m55", out var pOniks) && pOniks.Tier == SeekerEccmTier.ModernMonopulse,
                "Check7.Oniks3M55", $"Tier={pOniks.Tier}");
            var pBrahMos = EwTableDatabase.ResolveMissileProfile("ind_brahmos", 0.55f, false);
            Assert(pBrahMos.Tier == SeekerEccmTier.ModernMonopulse, "Check7.BrahMosFallback", $"Tier={pBrahMos.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("usn_rim-174a", out var pSm6) && pSm6.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.SM6", $"Tier={pSm6.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("eu_meteor", out var pMeteor) && pMeteor.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.Meteor", $"Tier={pMeteor.Tier}");

            // Strict IR isolation: IR missiles must NEVER appear in the RF missile ECCM table
            Assert(!EwTableDatabase.TryGetMissileProfile("usn_aim-9m", out _), "Check7.IrExcludedAim9m", "AIM-9M absent from RF table");
            Assert(!EwTableDatabase.TryGetMissileProfile("knm_penguin_mk2", out _), "Check7.IrExcludedPenguin", "Penguin Mk2 absent from RF table");
            Assert(!EwTableDatabase.TryGetMissileProfile("wp_aa-8", out _), "Check7.IrExcludedAA8", "AA-8 absent from RF table");
            Assert(!EwTableDatabase.TryGetMissileProfile("knm_nsm_1a", out _), "Check7.IrExcludedNsm", "NSM (IR) absent from RF table");

            // Modern Workshop missile audit spot checks
            Assert(EwTableDatabase.TryGetMissileProfile("usaf_aim-120c-8", out var p120c8) && p120c8.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.AIM120C8", $"Tier={p120c8.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("ko_Hycore", out var pHycore) && pHycore.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.KoHycore", $"Tier={pHycore.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("plaaf_yj-21", out var pYj21) && pYj21.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.YJ21", $"Tier={pYj21.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("pla_yj-12b", out var pYj12b) && pYj12b.Tier == SeekerEccmTier.ModernMonopulse,
                "Check7.YJ12B", $"Tier={pYj12b.Tier}");
            Assert(EwTableDatabase.TryGetMissileProfile("fr_mica-ng-em", out var pMicaNg) && pMicaNg.Tier == SeekerEccmTier.AESA_Imaging,
                "Check7.MicaNG", $"Tier={pMicaNg.Tier}");
        }

        private static void Check8_MissingBonusNormalization()
        {
            var p40n6 = EwTableDatabase.ResolveMissileProfile("wp_40n6", 1.0f, false);
            var p48n6 = EwTableDatabase.ResolveMissileProfile("wp_48n6e3", 1.0f, false);
            var p9m96 = EwTableDatabase.ResolveMissileProfile("wp_9m96e", 1.0f, false);
            var pSiaw = EwTableDatabase.ResolveMissileProfile("usn_siaw", 1.0f, false);
            var pLrasm = EwTableDatabase.ResolveMissileProfile("b-2_lrasm", 0.85f, false);
            var pMm38 = EwTableDatabase.ResolveMissileProfile("fr_mm-38", 0.10f, false);

            float eff40n6 = TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.0f, in p40n6);
            float eff48n6 = TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.0f, in p48n6);
            float eff9m96 = TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.0f, in p9m96);
            float effSiaw = TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.0f, in pSiaw);
            float effLrasm = TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.85f, in pLrasm);
            float effMm38 = TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.10f, in pMm38);

            Assert(Math.Abs(eff40n6 - 0.72f) < 0.001f, "Check8.40N6Normalized", $"1.00 -> {eff40n6:0.00}");
            Assert(Math.Abs(eff48n6 - 0.45f) < 0.001f, "Check8.48N6E3Normalized", $"1.00 -> {eff48n6:0.00}");
            Assert(Math.Abs(eff9m96 - 0.45f) < 0.001f, "Check8.9M96ENormalized", $"1.00 -> {eff9m96:0.00}");
            Assert(Math.Abs(effSiaw - 0.72f) < 0.001f, "Check8.SIAWNormalized", $"1.00 -> {effSiaw:0.00}");
            Assert(Math.Abs(effLrasm - 0.85f) < 0.001f, "Check8.InBandPreservedLRASM", $"0.85 -> {effLrasm:0.00}");
            Assert(Math.Abs(effMm38 - 0.10f) < 0.001f, "Check8.InBandPreservedMM38", $"0.10 -> {effMm38:0.00}");

            // Workshop extreme AJB outlier clamping into verified real-world tier bands
            var pYj12b = EwTableDatabase.ResolveMissileProfile("pla_yj-12b", 1.30f, false);
            var pLrasmLow = EwTableDatabase.ResolveMissileProfile("usaf_agm-158c_f-2a", 0.20f, false);
            var p12ssm = EwTableDatabase.ResolveMissileProfile("jp_12ssm", 0.01f, false);
            var pMicaNg = EwTableDatabase.ResolveMissileProfile("fr_mica-ng-em", 0.15f, false);
            var pSm40 = EwTableDatabase.ResolveMissileProfile("fr__sm40", 0.05f, false);
            var pYj83 = EwTableDatabase.ResolveMissileProfile("pla_yj-83", 0.08f, false);
            var pKh35Hi = EwTableDatabase.ResolveMissileProfile("su_kh-35", 0.95f, false);
            var pKh35Lo = EwTableDatabase.ResolveMissileProfile("su_kh-35_LQS", 0.01f, false);
            var p120c8 = EwTableDatabase.ResolveMissileProfile("usaf_aim-120c-8", 0.20f, false);
            var pHycore = EwTableDatabase.ResolveMissileProfile("ko_Hycore", 0.15f, false);

            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.30f, in pYj12b) - 0.65f) < 0.001f,
                "Check8.ClampYJ12B", $"1.30 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.30f, in pYj12b):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.20f, in pLrasmLow) - 0.58f) < 0.001f,
                "Check8.ClampAGM158C", $"0.20 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.20f, in pLrasmLow):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.01f, in p12ssm) - 0.32f) < 0.001f,
                "Check8.Clamp12SSM", $"0.01 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.01f, in p12ssm):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.15f, in pMicaNg) - 0.58f) < 0.001f,
                "Check8.ClampMicaNG", $"0.15 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.15f, in pMicaNg):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.05f, in pSm40) - 0.58f) < 0.001f,
                "Check8.ClampSM40", $"0.05 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.05f, in pSm40):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.08f, in pYj83) - 0.32f) < 0.001f,
                "Check8.ClampYJ83", $"0.08 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.08f, in pYj83):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.95f, in pKh35Hi) - 0.65f) < 0.001f,
                "Check8.ClampKh35High", $"0.95 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.95f, in pKh35Hi):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.01f, in pKh35Lo) - 0.32f) < 0.001f,
                "Check8.ClampKh35Low", $"0.01 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.01f, in pKh35Lo):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.20f, in p120c8) - 0.58f) < 0.001f,
                "Check8.ClampAIM120C8", $"0.20 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.20f, in p120c8):0.00}");
            Assert(Math.Abs(TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.15f, in pHycore) - 0.58f) < 0.001f,
                "Check8.ClampHycore", $"0.15 -> {TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.15f, in pHycore):0.00}");
        }

        private static void Check9_ContinuousBurnThroughAndDeceptiveSoftKill()
        {
            var pConical = MissileEwProfile.FromTier(SeekerEccmTier.ConicalScan);
            var pEarly = MissileEwProfile.FromTier(SeekerEccmTier.EarlyMonopulse);
            var pModern = MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);
            var pAesa = MissileEwProfile.FromTier(SeekerEccmTier.AESA_Imaging);

            Assert(Math.Abs(TerminalEwMath.SurfaceDeceptionMaxRangeNmi - 4.8f) < 0.01f &&
                   Math.Abs(TerminalEwMath.AirDeceptionMaxRangeNmi - 4.0f) < 0.01f,
                "Check9.TightenedEnvelopes",
                $"Surf={TerminalEwMath.SurfaceDeceptionMaxRangeNmi:0.0} nmi, Air={TerminalEwMath.AirDeceptionMaxRangeNmi:0.0} nmi");

            // Continuous SSJ burn-through monotonicity across seeker generations
            double baseSeekerMax = 25000.0;
            double vanillaJammed = 6000.0;
            float btConical = TerminalEwMath.ComputeSeekerBurnThroughMeters(baseSeekerMax, vanillaJammed, in pConical, 0.00f);
            float btEarly = TerminalEwMath.ComputeSeekerBurnThroughMeters(baseSeekerMax, vanillaJammed, in pEarly, 0.20f);
            float btModern = TerminalEwMath.ComputeSeekerBurnThroughMeters(baseSeekerMax, vanillaJammed, in pModern, 0.45f);
            float btAesa = TerminalEwMath.ComputeSeekerBurnThroughMeters(baseSeekerMax, vanillaJammed, in pAesa, 0.72f);

            Assert(btConical < btEarly && btEarly < btModern && btModern < btAesa && btAesa <= baseSeekerMax,
                "Check9.BurnThroughMonotonic",
                $"Conical={btConical:0}m < Early={btEarly:0}m < Modern={btModern:0}m < AESA={btAesa:0}m");

            // Real flight-time cumulative solo soft-kill probabilities through 4.8 nmi surface envelope:
            // ~25s subsonic (Mach 0.9), ~9s supersonic (Mach 2.5), ~3.5s hypersonic (Mach 6)
            float skStyx = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.45f, EcmArchitecture.Deceptive, in pConical, 0.00f, 25f);
            float skExo = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.45f, EcmArchitecture.Deceptive, in pEarly, 0.15f, 25f);
            float skHpn = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.45f, EcmArchitecture.Deceptive, in pModern, 0.45f, 25f);
            float skSsn22 = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.45f, EcmArchitecture.Deceptive, in pModern, 0.45f, 9f);
            float skLrasm = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.45f, EcmArchitecture.Deceptive, in pAesa, 0.72f, 25f);
            float skYj21 = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.45f, EcmArchitecture.Deceptive, in pAesa, 0.72f, 3.5f);

            float skHpnDrfm = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.85f, EcmArchitecture.MultiBeamAESA, in pModern, 0.45f, 25f);
            float skYj12Drfm = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.85f, EcmArchitecture.MultiBeamAESA, in pModern, 0.45f, 9f);
            float skLrasmDrfm = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.85f, EcmArchitecture.MultiBeamAESA, in pAesa, 0.72f, 25f);
            float skYj21Drfm = TerminalEwMath.ComputeSoftKillCumulativeProbability(0.85f, EcmArchitecture.MultiBeamAESA, in pAesa, 0.72f, 3.5f);

            Assert(skStyx > skExo && skExo > skHpn && skHpn > skLrasm && skLrasm > skYj21,
                "Check9.RealFlightTimeEraOrder",
                $"SLQ-32: Styx(25s)={skStyx * 100:0.0}% > Exo(25s)={skExo * 100:0.0}% > Hpn(25s)={skHpn * 100:0.0}% > LRASM(25s)={skLrasm * 100:0.0}% > YJ-21(3.5s)={skYj21 * 100:0.0}%");
            Assert(skStyx >= 0.65f && skStyx <= 0.80f && skExo >= 0.35f && skExo <= 0.50f && skHpn >= 0.15f && skHpn <= 0.28f && skLrasm >= 0.07f && skLrasm <= 0.15f,
                "Check9.Slq32Calibration",
                $"Styx={skStyx * 100:0.0}%, Exo={skExo * 100:0.0}%, Hpn={skHpn * 100:0.0}%, SS-N-22(9s)={skSsn22 * 100:0.0}%, LRASM={skLrasm * 100:0.0}%, YJ-21={skYj21 * 100:0.0}%");
            Assert(skHpnDrfm >= 0.38f && skHpnDrfm <= 0.55f && skLrasmDrfm >= 0.22f && skLrasmDrfm <= 0.35f && skYj12Drfm > skSsn22 * 2f && skYj21Drfm > skYj21 * 2f,
                "Check9.Slq32V7DrfmCalibration",
                $"SLQ-32(V)7 DRFM: Hpn(25s)={skHpnDrfm * 100:0.0}%, YJ-12(9s)={skYj12Drfm * 100:0.0}%, LRASM(25s)={skLrasmDrfm * 100:0.0}%, YJ-21(3.5s)={skYj21Drfm * 100:0.0}%");

            // Range coupling: peak mid-terminal leverage (2.4 nmi) > close-in burn-through (0.20 nmi); 0 outside 4.8 nmi envelope
            float pullMid = TerminalEwMath.ComputeDeceptionPullRatePerSecond(0.45f, EcmArchitecture.Deceptive, in pEarly, 0.15f, 2.4f, TerminalEwMath.SurfaceDeceptionMaxRangeNmi);
            float pullClose = TerminalEwMath.ComputeDeceptionPullRatePerSecond(0.45f, EcmArchitecture.Deceptive, in pEarly, 0.15f, 0.20f, TerminalEwMath.SurfaceDeceptionMaxRangeNmi);
            float pullOut = TerminalEwMath.ComputeDeceptionPullRatePerSecond(0.45f, EcmArchitecture.Deceptive, in pEarly, 0.15f, 5.5f, TerminalEwMath.SurfaceDeceptionMaxRangeNmi);
            Assert(pullMid > pullClose * 4f && pullOut == 0f, "Check9.RangeCoupling", $"mid={pullMid:0.000}/s, close={pullClose:0.000}/s, out(5.5nmi)={pullOut:0.000}/s");

            // Wide-miss horizontal steering offsets (no 3 nmi sea-dive) & lock-break duration
            float surfMissConical = TerminalEwMath.ComputeWideMissOffsetMeters(in pConical, EcmArchitecture.Deceptive, isTargetAirborne: false, fuzeProximityMeters: 15f);
            float surfMissAesa = TerminalEwMath.ComputeWideMissOffsetMeters(in pAesa, EcmArchitecture.Deceptive, isTargetAirborne: false, fuzeProximityMeters: 15f);
            float airMiss = TerminalEwMath.ComputeWideMissOffsetMeters(in pModern, EcmArchitecture.Deceptive, isTargetAirborne: true, fuzeProximityMeters: 25f);
            float lbConical = TerminalEwMath.ComputeLockBreakDurationSeconds(in pConical, EcmArchitecture.Deceptive);
            float lbAesa = TerminalEwMath.ComputeLockBreakDurationSeconds(in pAesa, EcmArchitecture.Deceptive);

            Assert(surfMissConical >= 215f && surfMissConical <= 440f && surfMissAesa >= 215f && surfMissConical > surfMissAesa,
                "Check9.SurfaceWideMiss", $"Conical={surfMissConical:0}m > AESA={surfMissAesa:0}m");
            Assert(airMiss >= 25f * 2.5f + 65f, "Check9.AirborneWideMiss", $"airMiss={airMiss:0}m (>= fuze*2.5+65)");
            Assert(lbConical > lbAesa && lbAesa >= 0.5f, "Check9.LockBreakDuration", $"Conical={lbConical:0.00}s > AESA={lbAesa:0.00}s");

            // Regression (#22): Non-soft-killed GateWalking stays inside ship hull (<= 0.08u / ~5.4m) and fades to exact 0m <= 0.85 nmi
            float gwFar = TerminalEwMath.ComputeGateWalkOffsetUnity(1.0f, 2.5f, isAirborne: false);
            float gwMid = TerminalEwMath.ComputeGateWalkOffsetUnity(1.0f, 1.275f, isAirborne: false);
            float gwBurn = TerminalEwMath.ComputeGateWalkOffsetUnity(1.0f, 0.85f, isAirborne: false);
            float gwClose = TerminalEwMath.ComputeGateWalkOffsetUnity(1.0f, 0.30f, isAirborne: false);
            float gwAir = TerminalEwMath.ComputeGateWalkOffsetUnity(1.0f, 2.5f, isAirborne: true);

            Assert(gwFar <= 0.0801f && gwFar * TerminalEwMath.MetersPerUnity < 5.5f && gwMid < gwFar && gwBurn == 0f && gwClose == 0f && gwAir <= 0.1201f,
                "Check9.GateWalkZeroAtBurnThrough",
                $"2.5nm={gwFar * TerminalEwMath.MetersPerUnity:0.00}m, 1.28nm={gwMid * TerminalEwMath.MetersPerUnity:0.00}m, <=0.85nm={gwBurn:0.000}m (airMax={gwAir * TerminalEwMath.MetersPerUnity:0.00}m)");
            Assert(TerminalEwMath.IsLockBreakCoastAllowed(2.0f) && !TerminalEwMath.IsLockBreakCoastAllowed(1.5f) && !TerminalEwMath.IsLockBreakCoastAllowed(0.8f),
                "Check9.LockBreakRangeGate", "Allowed > 1.5 nmi only");
        }

        private static void Check10_ChaffJammerSynergy()
        {
            var pConical = MissileEwProfile.FromTier(SeekerEccmTier.ConicalScan);
            var pEarly = MissileEwProfile.FromTier(SeekerEccmTier.EarlyMonopulse);
            var pModern = MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);
            var pAesa = MissileEwProfile.FromTier(SeekerEccmTier.AESA_Imaging);

            // Standard ship chaff (0.45) vs Harpoon D (antiChaff=0.40): chaff-only vs jam+chaff vs jam+Nulka
            float chaffOnlyHpn = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.40f, 0f, 0f, in pModern, isPoweredDecoy: false);
            float jamChaffHpn = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.40f, 0.80f, 0.40f, in pModern, isPoweredDecoy: false);
            float jamNulkaHpn = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.40f, 0.80f, 0.40f, in pModern, isPoweredDecoy: true);

            Assert(jamChaffHpn > chaffOnlyHpn + 0.25f, "Check10.JamChaffBoost", $"chaffOnly={chaffOnlyHpn * 100:0.0}% -> jam+chaff={jamChaffHpn * 100:0.0}%");
            Assert(jamNulkaHpn > jamChaffHpn, "Check10.PoweredDecoyBoost", $"Nulka={jamNulkaHpn * 100:0.0}% > chaff={jamChaffHpn * 100:0.0}%");

            // Era ordering under identical jam+chaff engagement
            float sConical = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.25f, 0.75f, 0.30f, in pConical, false);
            float sEarly = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.25f, 0.75f, 0.30f, in pEarly, false);
            float sModern = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.25f, 0.75f, 0.30f, in pModern, false);
            float sAesa = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.25f, 0.75f, 0.30f, in pAesa, false);
            Assert(sConical > sEarly && sEarly > sModern && sModern > sAesa,
                "Check10.ChaffEraOrder",
                $"Conical={sConical * 100:0.0}% > Early={sEarly * 100:0.0}% > Modern={sModern * 100:0.0}% > AESA={sAesa * 100:0.0}%");

            // Explicit anti-chaff immunity (> 0.999) respected
            float immune = TerminalEwMath.ComputeChaffSynergySpoofChance(0.70f, 1.0f, 1.0f, 1.0f, in pConical, true);
            Assert(immune == 0f, "Check10.AntiChaffImmunity", $"spoof={immune:0.00}");

            // ExtendedGuidance physical 3D chaff synergy scaling: unjammed 1.0x baseline vs jammed boost
            TerminalEwMath.ComputeEgChaffSynergyScales(0f, 0f, in pModern, false, out float baseRcs, out float baseSpread, out float baseAntiCm);
            TerminalEwMath.ComputeEgChaffSynergyScales(0.80f, 0.40f, in pModern, false, out float jamRcs, out float jamSpread, out float jamAntiCm);
            TerminalEwMath.ComputeEgChaffSynergyScales(0.80f, 0.40f, in pModern, true, out float nulkaRcs, out _, out _);
            Assert(Math.Abs(baseRcs - 1.0f) < 0.001f && Math.Abs(baseSpread - 1.0f) < 0.001f && Math.Abs(baseAntiCm - 1.0f) < 0.001f,
                "Check10.EgUnjammedBaseline", $"rcs={baseRcs:0.00}x, spread={baseSpread:0.00}x, antiCM={baseAntiCm:0.00}x");
            Assert(jamRcs > 2.5f && jamSpread < 0.80f && jamAntiCm < 0.55f && nulkaRcs > jamRcs,
                "Check10.EgJamChaffScales", $"chaffRcs={jamRcs:0.00}x, nulkaRcs={nulkaRcs:0.00}x, spread={jamSpread:0.00}x, antiCM={jamAntiCm:0.00}x");
        }

        private static void Check11_SloppyHojAndAutoShutoffEmcon()
        {
            var pConical = MissileEwProfile.FromTier(SeekerEccmTier.ConicalScan);
            var pEarly = MissileEwProfile.FromTier(SeekerEccmTier.EarlyMonopulse);
            var pModern = MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);
            var pAesa = MissileEwProfile.FromTier(SeekerEccmTier.AESA_Imaging);

            // Sloppy HOJ angular error across tiers and air vs surface
            float errConical = TerminalEwMath.ComputeHojAngularErrorDeg(in pConical, 6.0f, isAirborneTarget: true);
            float errEarly = TerminalEwMath.ComputeHojAngularErrorDeg(in pEarly, 6.0f, isAirborneTarget: true);
            float errModern = TerminalEwMath.ComputeHojAngularErrorDeg(in pModern, 6.0f, isAirborneTarget: true);
            float errAesa = TerminalEwMath.ComputeHojAngularErrorDeg(in pAesa, 6.0f, isAirborneTarget: true);
            float errSurfModern = TerminalEwMath.ComputeHojAngularErrorDeg(in pModern, 6.0f, isAirborneTarget: false);

            Assert(errConical > errEarly && errEarly > errModern && errModern > errAesa && errAesa >= 2.5f,
                "Check11.HojErrorOrder",
                $"Conical={errConical:0.0}° > Early={errEarly:0.0}° > Modern={errModern:0.0}° > AESA={errAesa:0.0}°");
            Assert(errModern > errSurfModern, "Check11.HojAirPenalty", $"air={errModern:0.0}° > surf={errSurfModern:0.0}°");

            float retConical = TerminalEwMath.ComputeHojAirborneHitRetention(in pConical);
            float retAesa = TerminalEwMath.ComputeHojAirborneHitRetention(in pAesa);
            Assert(retConical < retAesa && retAesa <= 0.50f, "Check11.HojAirRetention", $"Conical={retConical * 100:0}% < AESA={retAesa * 100:0}%");

            // Defensive ECM auto-shutoff timer logic
            bool beforeDelay = TerminalEwMath.ShouldAutoShutoffDefensiveEcm(105.0, 100.0, 6.0f, isManuallyOverridden: false, hasOffensiveTask: false);
            bool afterDelay = TerminalEwMath.ShouldAutoShutoffDefensiveEcm(106.1, 100.0, 6.0f, isManuallyOverridden: false, hasOffensiveTask: false);
            bool manualKeepOn = TerminalEwMath.ShouldAutoShutoffDefensiveEcm(120.0, 100.0, 6.0f, isManuallyOverridden: true, hasOffensiveTask: false);
            bool offensiveTask = TerminalEwMath.ShouldAutoShutoffDefensiveEcm(120.0, 100.0, 6.0f, isManuallyOverridden: false, hasOffensiveTask: true);

            Assert(!beforeDelay && afterDelay && !manualKeepOn && !offensiveTask,
                "Check11.DefensiveAutoShutoff",
                $"before={beforeDelay}, after={afterDelay}, manual={manualKeepOn}, offensive={offensiveTask}");
        }

        private static void Check12_TerminalEwZeroGcHotPath()
        {
            // Warmup JIT
            for (int i = 0; i < 100; i++)
            {
                EwTableDatabase.TryGetMissileProfile("wp_40n6", out var pHit);
                var pMiss = EwTableDatabase.ResolveMissileProfile("ind_brahmos", 0.55f, false);
                float ajb = TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.0f, in pHit);
                _ = pMiss.ClampAntiJammerBonus(1.30f);
                _ = TerminalEwMath.ComputeSeekerBurnThroughMeters(25000.0, 6000.0, in pHit, ajb);
                _ = TerminalEwMath.ComputeDeceptionPullRatePerSecond(0.45f, EcmArchitecture.Deceptive, in pHit, ajb, 2.4f, 4.8f);
                _ = TerminalEwMath.ComputeSoftKillHazardPerSecond(0.45f, EcmArchitecture.Deceptive, in pMiss, 0.55f, 2.4f, 4.8f);
                _ = TerminalEwMath.ComputeWideMissOffsetMeters(in pHit, EcmArchitecture.MultiBeamAESA, false, 15f);
                _ = TerminalEwMath.ComputeLockBreakDurationSeconds(in pHit, EcmArchitecture.Deceptive);
                _ = TerminalEwMath.ComputeGateWalkOffsetUnity(0.75f, 1.2f, false);
                _ = TerminalEwMath.IsLockBreakCoastAllowed(1.8f);
                _ = TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.40f, 0.75f, 0.35f, in pMiss, true);
                TerminalEwMath.ComputeEgChaffSynergyScales(0.75f, 0.35f, in pMiss, false, out _, out _, out _);
                _ = TerminalEwMath.ComputeHojAngularErrorDeg(in pMiss, 5.0f, true);
                _ = TerminalEwMath.ComputeHojAirborneHitRetention(in pHit);
                _ = TerminalEwMath.ShouldAutoShutoffDefensiveEcm(110.0, 100.0, 6.0f, false, false);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                EwTableDatabase.TryGetMissileProfile("wp_40n6", out var pHit);
                var pMiss = EwTableDatabase.ResolveMissileProfile("ind_brahmos", 0.55f, false);
                float ajb = TerminalEwMath.ComputeEffectiveAntiJammerBonus(1.0f, in pHit);
                sink += pMiss.ClampAntiJammerBonus(1.30f);
                sink += TerminalEwMath.ComputeSeekerBurnThroughMeters(25000.0, 6000.0, in pHit, ajb);
                sink += TerminalEwMath.ComputeDeceptionPullRatePerSecond(0.45f, EcmArchitecture.Deceptive, in pHit, ajb, 2.4f, 4.8f);
                sink += TerminalEwMath.ComputeSoftKillHazardPerSecond(0.45f, EcmArchitecture.Deceptive, in pMiss, 0.55f, 2.4f, 4.8f);
                sink += TerminalEwMath.ComputeWideMissOffsetMeters(in pHit, EcmArchitecture.MultiBeamAESA, false, 15f);
                sink += TerminalEwMath.ComputeLockBreakDurationSeconds(in pHit, EcmArchitecture.Deceptive);
                sink += TerminalEwMath.ComputeGateWalkOffsetUnity(0.75f, 1.2f, false);
                if (TerminalEwMath.IsLockBreakCoastAllowed(1.8f))
                    sink += 1.0;
                sink += TerminalEwMath.ComputeChaffSynergySpoofChance(0.45f, 0.40f, 0.75f, 0.35f, in pMiss, true);
                TerminalEwMath.ComputeEgChaffSynergyScales(0.75f, 0.35f, in pMiss, false, out float rcsM, out float spS, out float acR);
                sink += rcsM + spS + acR;
                sink += TerminalEwMath.ComputeHojAngularErrorDeg(in pMiss, 5.0f, true);
                sink += TerminalEwMath.ComputeHojAirborneHitRetention(in pHit);
                if (TerminalEwMath.ShouldAutoShutoffDefensiveEcm(110.0, 100.0, 6.0f, false, false))
                    sink += 1.0;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;

            Assert(alloc == 0 && sink > 0, "Check12.TerminalEwZeroGC", $"allocated={alloc} bytes over 10,000 iterations (table hit + fallback miss + outlier clamp + EG chaff + terminal math)");
        }

        private static void Check13_EscortCoverDefaultsAndClamping()
        {
            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            var buket = EwTableDatabase.GetEcmProfile("Buket_OECM", false);
            var ngj = EwTableDatabase.GetEcmProfile("AN/ALQ-249", false);
            var b52g = EwTableDatabase.GetEcmProfile("B-52G_OECM", false);
            var slq32v7 = EwTableDatabase.GetEcmProfile("eu_AN/SLQ-32(V7)", false);
            var neptune = EwTableDatabase.GetEcmProfile("NEPTUNE_MAJES_FDI_1", false);
            var slq32 = EwTableDatabase.GetEcmProfile("AN/SLQ-32", true);

            float cAlq99 = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in alq99, true);
            float cBuket = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in buket, true);
            float cNgj = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in ngj, true);
            float cB52g = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in b52g, true);
            float cV7 = EcmEwProfile.ResolveEffectiveCoverRangeNm(60f, in slq32v7, true);
            float cNep = EcmEwProfile.ResolveEffectiveCoverRangeNm(3f, in neptune, true);
            float cDef = EcmEwProfile.ResolveEffectiveCoverRangeNm(20f, in slq32, false);

            Assert(Math.Abs(cAlq99 - 8.0f) < 0.01f && Math.Abs(cBuket - 8.0f) < 0.01f,
                "Check13.EscortDefaults", $"ALQ-99={cAlq99:0.0}nm, Buket={cBuket:0.0}nm");
            Assert(Math.Abs(cNgj - 12.0f) < 0.01f && Math.Abs(cB52g - 5.0f) < 0.01f,
                "Check13.ModernVsBomber", $"NGJ={cNgj:0.0}nm, B-52G={cB52g:0.0}nm");
            Assert(Math.Abs(cV7 - 20.0f) < 0.01f && Math.Abs(cNep - 3.0f) < 0.01f && Math.Abs(cDef) < 0.001f,
                "Check13.ClampingAndDefensiveZero", $"SLQ32V7={cV7:0.0}nm (clamped), Neptune={cNep:0.0}nm, Def={cDef:0.0}nm");
        }

        private static void Check14_EscortBubbleInsideVsStraggler()
        {
            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            var topPair = EwTableDatabase.GetRadarProfile("Top_Pair", 0f, false);
            var spy1a = EwTableDatabase.GetRadarProfile("SPY-1A", 0f, false);

            float coverNm = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in alq99, true); // 8.0 nm
            float couplingInside = EscortAndSurgeMath.ComputeEscortCoupling(2.5f, coverNm);
            float couplingMid = EscortAndSurgeMath.ComputeEscortCoupling(5.5f, coverNm);
            float couplingOutside = EscortAndSurgeMath.ComputeEscortCoupling(10.0f, coverNm);

            Assert(couplingInside > 0.85f && couplingMid > 0.40f && couplingMid < couplingInside && couplingOutside == 0f,
                "Check14.RadialTaper", $"2.5nm={couplingInside:0.00}, 5.5nm={couplingMid:0.00}, 10nm={couplingOutside:0.00}");

            // Simulate 10 m^2 striker vs Slava Top_Pair (L-band, 3000 kW, 42 dB, 600 km, LegacyMechanical -16 dB)
            // Tight wingman (0.8 nm) & in-corridor (2.5 nm, 2.0 deg off-axis) vs off-axis straggler (10 nm, 12 deg)
            double distUnity = 70000.0 / EwPhysicsMath.UnityToMeters;
            double distSqUnity = distUnity * distUnity;
            double alqGain = Math.Pow(10.0, 0.5); // 5 dB
            float bandF = EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Spot, true, 2);

            float tightWing = EscortAndSurgeMath.ComputeTightFormationCoupling(0.8f);
            float sideCorr = EscortAndSurgeMath.ComputeEscortCoupling(2.5f, coverNm);
            float tightCorr = EscortAndSurgeMath.ComputeTightFormationCoupling(2.5f); // 0.0 beyond 1.2 nm

            float topPairCorrBase = EwPhysicsMath.ComputeAngularAttenuation(2.0f, 4.1f, in topPair);
            float topPairStragBase = EwPhysicsMath.ComputeAngularAttenuation(12.0f, 4.1f, in topPair);
            float effAngWing = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(topPairStragBase, tightWing, couplingInside, in topPair, 1.0f);
            float effAngCorr = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(topPairCorrBase, tightCorr, sideCorr, in topPair, 1.0f);
            float effAngOut = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(topPairStragBase, 0f, couplingOutside, in topPair, 1.0f);

            float resSlava = EwPhysicsMath.ComputeEffectiveEccmResidual(1.0f, topPair.BaseJamResistance, alq99.Architecture);
            double noiseWing = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, resSlava, bandF, effAngWing, distSqUnity);
            double noiseCorr = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, resSlava, bandF, effAngCorr, distSqUnity);
            double noiseOut = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, resSlava, bandF, effAngOut, distSqUnity);
            double ssjWing = EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(11.0f, (float)alqGain, resSlava, bandF, tightWing, 1.0f);

            double detWing = EwPhysicsMath.ComputeCombinedBurnThroughMeters(noiseWing, ssjWing, 10.0, 3000.0, Math.Pow(10.0, 4.2), 3.0, 1.0, 600000.0);
            double detCorr = EwPhysicsMath.ComputeCombinedBurnThroughMeters(noiseCorr, 0.0, 10.0, 3000.0, Math.Pow(10.0, 4.2), 3.0, 1.0, 600000.0);
            double detOut = EwPhysicsMath.ComputeCombinedBurnThroughMeters(noiseOut, 0.0, 10.0, 3000.0, Math.Pow(10.0, 4.2), 3.0, 1.0, 600000.0);

            float resSpy = EwPhysicsMath.ComputeEffectiveEccmResidual(1.0f, spy1a.BaseJamResistance, alq99.Architecture);
            float spyWideBase = EwPhysicsMath.ComputeAngularAttenuation(12.0f, 1.8f, in spy1a);
            float spyAngWing = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(spyWideBase, tightWing, couplingInside, in spy1a, 1.0f);
            double spyNoiseWing = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, resSpy, bandF, spyAngWing, distSqUnity);
            double spySsjWing = EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(11.0f, (float)alqGain, resSpy, bandF, tightWing, 1.0f);
            double spyDetWing = EwPhysicsMath.ComputeCombinedBurnThroughMeters(spyNoiseWing, spySsjWing, 10.0, 4000.0, Math.Pow(10.0, 4.4), 3.0, 1.0, 463000.0);

            Assert(detOut > detWing * 2.0 && detOut > detCorr * 2.0,
                "Check14.InsideVsStraggler", $"Top_Pair tight={detWing / 1852.0:0.1}nm, corr={detCorr / 1852.0:0.1}nm << straggler={detOut / 1852.0:0.1}nm (SPY-1A tight={spyDetWing / 1852.0:0.1}nm)");

            // Narrow-beam Slava Top_Dome (0.6 deg, PESA -34 dB):
            // 1) Tight wingman (0.8 nm) gets strong cover (improved further under Surge)
            // 2) Wide off-axis fighter (4.5 nm / 12 deg) is NOT magically mainlobe-blinded (real PESA sidelobes!)
            var topDome = EwTableDatabase.GetRadarProfile("Top_Dome", 0f, true);
            float resDome = EwPhysicsMath.ComputeEffectiveEccmResidual(1.0f, topDome.BaseJamResistance, alq99.Architecture);
            float domeTightBase = EwPhysicsMath.ComputeAngularAttenuation(0.5f, 0.6f, in topDome);
            float domeAngTight = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(domeTightBase, tightWing, couplingInside, in topDome, 1.0f);
            double domeNoiseTight = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, resDome, bandF, domeAngTight, distSqUnity);
            double domeSsjTight = EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(11.0f, (float)alqGain, resDome, bandF, tightWing, 1.0f);
            double domeDetTight = EwPhysicsMath.ComputeCombinedBurnThroughMeters(domeNoiseTight, domeSsjTight, 5.0, 1000.0, Math.Pow(10.0, 5.5), 3.0, 1.0, 170000.0);

            float domeAngTightSurge = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(domeTightBase, tightWing, couplingInside, in topDome, 1.85f);
            double domeNoiseSurge = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0 * 1.85, alqGain, resDome, bandF, domeAngTightSurge, distSqUnity);
            double domeSsjSurge = EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(11.0f, (float)alqGain, resDome, bandF, tightWing, 1.85f);
            double domeDetSurge = EwPhysicsMath.ComputeCombinedBurnThroughMeters(domeNoiseSurge, domeSsjSurge, 5.0, 1000.0, Math.Pow(10.0, 5.5), 3.0, 1.0, 170000.0);

            float sideWide = EscortAndSurgeMath.ComputeEscortCoupling(4.5f, coverNm);
            float tightWide = EscortAndSurgeMath.ComputeTightFormationCoupling(4.5f); // 0.0
            float domeWideBase = EwPhysicsMath.ComputeAngularAttenuation(12.0f, 0.6f, in topDome);
            float domeAngWide = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(domeWideBase, tightWide, sideWide, in topDome, 1.0f);
            double domeNoiseWide = EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, resDome, bandF, domeAngWide, distSqUnity);
            double domeDetWide = EwPhysicsMath.ComputeCombinedBurnThroughMeters(domeNoiseWide, 0.0, 5.0, 1000.0, Math.Pow(10.0, 5.5), 3.0, 1.0, 170000.0);

            Assert(domeDetTight / 1852.0 < 35.0 && domeDetSurge < domeDetTight && domeDetWide > domeDetTight * 2.5,
                "Check14.TopDomeBubbleAndSurge", $"Top_Dome tight={domeDetTight / 1852.0:0.0}nm, Surge={domeDetSurge / 1852.0:0.0}nm, wideOffAxis={domeDetWide / 1852.0:0.0}nm");
        }

        private static void Check15_SmartMultiPodThreatBandFocusing()
        {
            // Bit 3 = L-Band (search), Bit 5 = C-Band (FCR), Bit 6 = X-Band (FCR/Seeker), Bit 7 = Ku-Band (Seeker)
            uint t1Fcr = (1u << 6) | (1u << 7);
            uint t2Search = (1u << 3) | (1u << 4);
            uint sel2 = EscortAndSurgeMath.SelectPriorityBandsBitmask(t1Fcr, t2Search, 2);
            uint sel3 = EscortAndSurgeMath.SelectPriorityBandsBitmask(t1Fcr, t2Search, 3);

            Assert(sel2 == t1Fcr && EscortAndSurgeMath.CountBits(sel3) == 3 && (sel3 & t1Fcr) == t1Fcr,
                "Check15.PrioritySelection", $"2-slot=0x{sel2:X}, 3-slot=0x{sel3:X}");

            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            var buket = EwTableDatabase.GetEcmProfile("Buket_OECM", false);

            // 3x ALQ-99 pods (2 corridor pods = 4 sim bands, 1 secondary) vs 3 threat bands
            float f3Pod = EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Spot, true, 3);
            float fBuketFocus = EscortAndSurgeMath.ComputeSmartBandPowerFactor(7, 1, 1, in buket, JammerEnergyMode.Spot, true, 1);
            float fBuketEmpty = EscortAndSurgeMath.ComputeSmartBandPowerFactor(7, 1, 1, in buket, JammerEnergyMode.Spot, false, 1);

            Assert(f3Pod >= 0.99f && fBuketFocus > fBuketEmpty * 3.0f,
                "Check15.MultiPodAndFocus", $"EA6B-2Pod={f3Pod:0.00}x, BuketFocus={fBuketFocus:0.00}x vs Empty={fBuketEmpty:0.00}x");
        }

        private static void Check16_JammerSurgeThermalLifecycle()
        {
            float heat = 0f;
            bool surging = true;
            bool overheated = false;

            Assert(Math.Abs(EscortAndSurgeMath.GetThermalPowerMultiplier(true, false) - 1.85f) < 0.001f &&
                   Math.Abs(EscortAndSurgeMath.GetThermalEsmMultiplier(true, false) - 1.85f) < 0.001f,
                "Check16.SurgeMultipliers", "1.85x jam power & 1.85x ESM power");

            for (int i = 0; i < 45; i++)
                EscortAndSurgeMath.StepThermalState(ref heat, ref surging, ref overheated, true, 1.0f);

            Assert(overheated && !surging && Math.Abs(heat - 1.0f) < 0.02f &&
                   Math.Abs(EscortAndSurgeMath.GetThermalPowerMultiplier(surging, overheated) - 0.70f) < 0.001f,
                "Check16.OverheatTripAt45s", $"heat={heat:0.00}, surging={surging}, overheated={overheated}");

            for (int i = 0; i < 24; i++)
                EscortAndSurgeMath.StepThermalState(ref heat, ref surging, ref overheated, true, 1.0f);

            Assert(!overheated && heat <= 0.35f,
                "Check16.CooldownRecovery", $"heat={heat:0.00}, overheated={overheated}");

            // Early manual shutoff cools cleanly without lockout
            heat = 0.50f;
            surging = false;
            overheated = false;
            EscortAndSurgeMath.StepThermalState(ref heat, ref surging, ref overheated, true, 5.0f);
            Assert(!overheated && heat < 0.40f,
                "Check16.EarlyManualShutoff", $"heat={heat:0.00}, overheated={overheated}");
        }

        private static void Check17_EscortAndSurgeZeroGcHotPath()
        {
            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            var topDome = EwTableDatabase.GetRadarProfile("Top_Dome", 0f, true);
            float heat = 0.25f;
            bool surging = true;
            bool overheated = false;

            for (int i = 0; i < 100; i++)
            {
                float cov = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in alq99, true);
                float cpl = EscortAndSurgeMath.ComputeEscortCoupling(3.0f, cov);
                float tcpl = EscortAndSurgeMath.ComputeTightFormationCoupling(0.8f);
                float ang = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(0.05f, tcpl, cpl, in topDome, 1.85f);
                _ = EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(11f, 3.16f, 0.5f, 1.0f, tcpl, 1.85f);
                uint mask = EscortAndSurgeMath.SelectPriorityBandsBitmask(0xC0u, 0x08u, 4);
                int bits = EscortAndSurgeMath.CountBits(mask);
                _ = EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Spot, true, bits);
                EscortAndSurgeMath.StepThermalState(ref heat, ref surging, ref overheated, true, 0.02f);
                _ = EscortAndSurgeMath.GetThermalPowerMultiplier(surging, overheated) + ang;
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                float cov = EcmEwProfile.ResolveEffectiveCoverRangeNm(0f, in alq99, true);
                float cpl = EscortAndSurgeMath.ComputeEscortCoupling(3.0f, cov);
                float tcpl = EscortAndSurgeMath.ComputeTightFormationCoupling(0.8f);
                float ang = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(0.05f, tcpl, cpl, in topDome, 1.85f);
                sink += EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(11f, 3.16f, 0.5f, 1.0f, tcpl, 1.85f);
                uint mask = EscortAndSurgeMath.SelectPriorityBandsBitmask(0xC0u, 0x08u, 4);
                int bits = EscortAndSurgeMath.CountBits(mask);
                sink += EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Spot, true, bits);
                EscortAndSurgeMath.StepThermalState(ref heat, ref surging, ref overheated, true, 0.001f);
                sink += EscortAndSurgeMath.GetThermalPowerMultiplier(surging, overheated) + ang;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;

            Assert(alloc == 0 && sink > 0, "Check17.EscortSurgeZeroGC", $"allocated={alloc} bytes over 10,000 iterations (escort bubble + multi-pod + thermal)");
        }

        private static void Check18_DatalinkTierJammingResistance()
        {
            var tier3 = DatalinkEwProfile.FromDatalinkStandard(EwDatalinkFlags.Link11, 3);
            var tier2 = DatalinkEwProfile.FromDatalinkStandard(EwDatalinkFlags.Link16, 2);
            var tier1 = DatalinkEwProfile.FromDatalinkStandard(EwDatalinkFlags.Usg2Cec, 1);
            var tier0 = DatalinkEwProfile.FromDatalinkStandard(EwDatalinkFlags.SatcomUplink, 1);

            Assert(tier3.Tier == DatalinkJamTier.Tier3_LegacyNarrowband &&
                   tier2.Tier == DatalinkJamTier.Tier2_FhssTactical &&
                   tier1.Tier == DatalinkJamTier.Tier1_DirectionalLpi &&
                   tier0.Tier == DatalinkJamTier.Tier0_SatcomImmune,
                "Check18.TierClassification", $"T3={tier3.Tier}, T2={tier2.Tier}, T1={tier1.Tier}, T0={tier0.Tier}");

            // Identical standoff jammer (ALQ-99: 11 kW, gain=3.16, bandFactor=0.8) at 40 km, link=60 km, on-axis
            float load3 = NetworkEwMath.ComputeDatalinkJamLoad(in tier3, 60f, 40f, 11f, 3.16f, 0.8f, 1.0f, EcmArchitecture.Deceptive, 0f, 15f, 0f);
            float load2 = NetworkEwMath.ComputeDatalinkJamLoad(in tier2, 60f, 40f, 11f, 3.16f, 0.8f, 1.0f, EcmArchitecture.Deceptive, 0f, 15f, 0f);
            float load1 = NetworkEwMath.ComputeDatalinkJamLoad(in tier1, 60f, 40f, 11f, 3.16f, 0.8f, 1.0f, EcmArchitecture.Deceptive, 0f, 15f, 0f);
            float load0 = NetworkEwMath.ComputeDatalinkJamLoad(in tier0, 60f, 40f, 11f, 3.16f, 0.8f, 1.0f, EcmArchitecture.Deceptive, 0f, 15f, 0f);

            Assert(load3 > load2 * 10f && load2 > load1 * 10f && load1 > load0 * 10f && load3 >= 1.0f,
                "Check18.MonotonicResistance", $"T3={load3:0.00} >> T2={load2:0.000} >> T1={load1:0.0000} >> T0={load0:0.000000}");

            // Close-range NGJ (75 kW, Surge 1.85x) at 12 km stresses Link 16, while off-axis (60 deg) USG-2 CEC stays resilient
            float ngjTier2 = NetworkEwMath.ComputeDatalinkJamLoad(in tier2, 80f, 12f, 75f, 5.0f, 1.0f, 1.85f, EcmArchitecture.MultiBeamAESA, 0f, 15f, 0f);
            float ngjTier1OffAxis = NetworkEwMath.ComputeDatalinkJamLoad(in tier1, 80f, 12f, 75f, 5.0f, 1.0f, 1.85f, EcmArchitecture.MultiBeamAESA, 0f, 15f, 60f);

            Assert(ngjTier2 > 1.0f && ngjTier1OffAxis < 0.35f,
                "Check18.CloseNgjVsOffAxisCec", $"Link16={ngjTier2:0.00} (jammed) vs Usg2Cec@60deg={ngjTier1OffAxis:0.000} (clear)");

            // Omnidirectional Link 16 peer link (90 deg off link axis) vs directional Tier 1 USG-2 CEC (60 deg off link axis) under 2x NGJ at 40 km
            float peerLink16 = 2.0f * NetworkEwMath.ComputeDatalinkJamLoad(in tier2, 80f, 40f, 75f, 5.62f, 1.0f, 1.0f, EcmArchitecture.MultiBeamAESA, 0f, 15f, 90f);
            float peerCec = 2.0f * NetworkEwMath.ComputeDatalinkJamLoad(in tier1, 80f, 40f, 75f, 5.62f, 1.0f, 1.0f, EcmArchitecture.MultiBeamAESA, 0f, 15f, 60f);
            Assert(peerLink16 > 10.0f && peerCec < 0.05f,
                "Check18.OmniLink16VsDirectionalCec", $"Link16@90deg={peerLink16:0.00} (jammed) vs USG2-CEC@60deg={peerCec:0.0000} (clear)");
        }

        private static void Check19_CrossBearingTriangulationGdop()
        {
            const double DegToRad = Math.PI / 180.0;
            double trueX = 0.0;
            double trueZ = 100000.0; // 100 km North
            double sigma = 3.0 * DegToRad;

            // 1) Wide 90-degree cross-bearing (SW and SE receivers at (-50 km, 50 km) and (+50 km, 50 km))
            var wideObs = new StrobeObservation[3];
            wideObs[0] = new StrobeObservation { RxX = -50000.0, RxZ = 50000.0, BearingRad = Math.Atan2(trueX - (-50000.0), trueZ - 50000.0), BearingStdDevRad = sigma };
            wideObs[1] = new StrobeObservation { RxX = 50000.0, RxZ = 50000.0, BearingRad = Math.Atan2(trueX - 50000.0, trueZ - 50000.0), BearingStdDevRad = sigma };
            var solWide = NetworkEwMath.SolveStrobeTriangulation(wideObs, 2, -50000.0, 50000.0);
            double wideErrM = Math.Sqrt((solWide.FixX - trueX) * (solWide.FixX - trueX) + (solWide.FixZ - trueZ) * (solWide.FixZ - trueZ));

            // 2) Narrow ~11.4-degree cross-bearing (receivers close together at (-10 km, 0) and (+10 km, 0))
            var narrowObs = new StrobeObservation[2];
            narrowObs[0] = new StrobeObservation { RxX = -10000.0, RxZ = 0.0, BearingRad = Math.Atan2(trueX - (-10000.0), trueZ), BearingStdDevRad = sigma };
            narrowObs[1] = new StrobeObservation { RxX = 10000.0, RxZ = 0.0, BearingRad = Math.Atan2(trueX - 10000.0, trueZ), BearingStdDevRad = sigma };
            var solNarrow = NetworkEwMath.SolveStrobeTriangulation(narrowObs, 2, -10000.0, 0.0);

            // 3) Collinear < 5 deg rejection
            var colObs = new StrobeObservation[2];
            colObs[0] = new StrobeObservation { RxX = -1000.0, RxZ = 0.0, BearingRad = Math.Atan2(1000.0, 100000.0), BearingStdDevRad = sigma };
            colObs[1] = new StrobeObservation { RxX = 1000.0, RxZ = 0.0, BearingRad = Math.Atan2(-1000.0, 100000.0), BearingStdDevRad = sigma };
            var solCol = NetworkEwMath.SolveStrobeTriangulation(colObs, 2, 0.0, 0.0);

            // 4) 3-receiver improvement: 2 ships south at (-50 km, 20 km) & (+50 km, 20 km) + East-flank E-2C at (+60 km, 100 km)
            var twoShipObs = new StrobeObservation[3];
            twoShipObs[0] = new StrobeObservation { RxX = -50000.0, RxZ = 20000.0, BearingRad = Math.Atan2(trueX - (-50000.0), trueZ - 20000.0), BearingStdDevRad = sigma };
            twoShipObs[1] = new StrobeObservation { RxX = 50000.0, RxZ = 20000.0, BearingRad = Math.Atan2(trueX - 50000.0, trueZ - 20000.0), BearingStdDevRad = sigma };
            var sol2Ship = NetworkEwMath.SolveStrobeTriangulation(twoShipObs, 2, -50000.0, 20000.0);

            twoShipObs[2] = new StrobeObservation { RxX = 60000.0, RxZ = 100000.0, BearingRad = Math.Atan2(trueX - 60000.0, trueZ - 100000.0), BearingStdDevRad = 2.0 * DegToRad };
            var sol3Rx = NetworkEwMath.SolveStrobeTriangulation(twoShipObs, 3, -50000.0, 20000.0);

            Assert(solWide.Valid && wideErrM < 50.0 && solWide.RangeErrorMeters < 5000f,
                "Check19.Wide90DegFix", $"err={wideErrM:0.1}m, RangeErr={solWide.RangeErrorMeters:0}m, Cross={solWide.MaxCrossAngleDeg:0.0}°, GDOP={solWide.Gdop:0.00}");
            Assert(solNarrow.Valid && solNarrow.RangeErrorMeters > solWide.RangeErrorMeters * 4.0f && solNarrow.Gdop > solWide.Gdop * 3.0f,
                "Check19.NarrowVsWideGdop", $"NarrowRangeErr={solNarrow.RangeErrorMeters:0}m (GDOP={solNarrow.Gdop:0.0}) >> WideRangeErr={solWide.RangeErrorMeters:0}m (GDOP={solWide.Gdop:0.0})");
            Assert(!solCol.Valid, "Check19.CollinearReject", $"Valid={solCol.Valid} for <5 deg cross angle");
            Assert(sol3Rx.Valid && sol3Rx.RangeErrorMeters < sol2Ship.RangeErrorMeters && sol3Rx.Gdop < sol2Ship.Gdop,
                "Check19.ThreeReceiverTighten", $"3Rx RangeErr={sol3Rx.RangeErrorMeters:0}m (GDOP={sol3Rx.Gdop:0.2}) < 2Ship={sol2Ship.RangeErrorMeters:0}m (GDOP={sol2Ship.Gdop:0.2})");
        }

        private static void Check20_MultiPodEsmBandParity()
        {
            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            float wide = EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Wide, true, 2);
            float focused = EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Spot, true, 2);
            float unfocused = EscortAndSurgeMath.ComputeSmartBandPowerFactor(6, 4, 2, in alq99, JammerEnergyMode.Spot, false, 2);

            Assert(focused > wide && focused > unfocused * 4.0f,
                "Check20.MultiPodEsmParity", $"Wide={wide:0.00}x, Focused={focused:0.00}x, Unfocused={unfocused:0.00}x");
        }

        private static void Check21_NetworkEwZeroGcHotPath()
        {
            var tier2 = DatalinkEwProfile.FromDatalinkStandard(EwDatalinkFlags.Link16, 2);
            var obs = new StrobeObservation[3];
            obs[0] = new StrobeObservation { RxX = -50000.0, RxZ = 50000.0, BearingRad = 0.785398, BearingStdDevRad = 0.05236 };
            obs[1] = new StrobeObservation { RxX = 50000.0, RxZ = 50000.0, BearingRad = -0.785398, BearingStdDevRad = 0.05236 };
            obs[2] = new StrobeObservation { RxX = 80000.0, RxZ = 80000.0, BearingRad = -1.3258, BearingStdDevRad = 0.0349 };

            for (int i = 0; i < 100; i++)
            {
                _ = NetworkEwMath.ClassifyDatalinkTier(EwDatalinkFlags.Link16, 2);
                float ld = NetworkEwMath.ComputeDatalinkJamLoad(in tier2, 60f, 30f, 11f, 3.16f, 0.8f, 1.0f, EcmArchitecture.Deceptive, 5f, 15f, 10f);
                _ = NetworkEwMath.ShouldDropLinkPacket(ld, 12345, i * 0.1);
                _ = NetworkEwMath.SolveStrobeTriangulation(obs, 3, -50000.0, 50000.0);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                var t = NetworkEwMath.ClassifyDatalinkTier(EwDatalinkFlags.Link16, 2);
                float ld = NetworkEwMath.ComputeDatalinkJamLoad(in tier2, 60f, 30f, 11f, 3.16f, 0.8f, 1.0f, EcmArchitecture.Deceptive, 5f, 15f, 10f);
                bool drop = NetworkEwMath.ShouldDropLinkPacket(ld, 12345, i * 0.05);
                var sol = NetworkEwMath.SolveStrobeTriangulation(obs, 3, -50000.0, 50000.0);
                float emi = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(180f, 15f, EcmArchitecture.Spot);
                sink += (int)t + ld + (drop ? 1.0 : 0.0) + sol.RangeErrorMeters + emi;
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;

            Assert(alloc == 0 && sink > 0, "Check21.NetworkEwZeroGC", $"allocated={alloc} bytes over 10,000 iterations (datalink + triangulation)");
        }

        private static void Check22_RealisticEraBacklobeEmi()
        {
            float inBeamCw = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(0f, 15f, EcmArchitecture.Spot);
            float inBeamAesa = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(0f, 15f, EcmArchitecture.MultiBeamAESA);
            float rearBarrage = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(180f, 15f, EcmArchitecture.Barrage);
            float rearSpot = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(180f, 15f, EcmArchitecture.Spot);
            float rearAesa = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(180f, 15f, EcmArchitecture.MultiBeamAESA);

            Assert(Math.Abs(inBeamCw - 1.0f) < 1e-4f && Math.Abs(inBeamAesa - 0.251f) < 1e-3f,
                "Check22.InBeamRflContrast", $"CW={inBeamCw:0.000}, AESA={inBeamAesa:0.000}");
            Assert(rearBarrage > rearSpot * 8.0f && rearSpot > rearAesa * 100.0f,
                "Check22.RearBacklobeEraSeparation", $"Barrage={rearBarrage:0.00000} > Spot={rearSpot:0.00000} >> AESA={rearAesa:0.0000000}");

            // Full burn-through evaluation (J/S=30, RCS=50 m^2):
            // 1) EA-6B (3x ALQ-99, Spot, rear 180 deg) -> Oklahoma City SPS-43 (LegacyMechanical, 9 nm)
            double sps43BaseM = 550000.0;
            double okCityDistUnity = (9.0 * 1852.0) / EwPhysicsMath.UnityToMeters;
            float resMechSpot = EwPhysicsMath.ComputeEffectiveEccmResidual(0.45f, 0.0f, EcmArchitecture.Spot);
            double alq99RearNoise = 3.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, Math.Pow(10.0, 0.5), resMechSpot, 0.82, rearSpot, okCityDistUnity * okCityDistUnity);
            double sps43BtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(alq99RearNoise, 0.0, 50.0, 180.0, Math.Pow(10.0, 3.7), 30.0, 1.0, sps43BaseM);
            double sps43LossPct = (1.0 - sps43BtM / sps43BaseM) * 100.0;

            // 2) EA-6B (3x ALQ-99, Spot, rear 180 deg) -> Ticonderoga SPY-1A (PESA, 22 nm)
            double spy1aBaseM = 463000.0;
            double ticoDistUnity = (22.0 * 1852.0) / EwPhysicsMath.UnityToMeters;
            float resPesaSpot = EwPhysicsMath.ComputeEffectiveEccmResidual(0.45f, 0.50f, EcmArchitecture.Spot);
            double spy1aRearNoise = 3.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, Math.Pow(10.0, 0.5), resPesaSpot, 0.82, rearSpot, ticoDistUnity * ticoDistUnity);
            double spy1aBtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(spy1aRearNoise, 0.0, 50.0, 4000.0, Math.Pow(10.0, 4.4), 30.0, 1.0, spy1aBaseM);
            double spy1aLossPct = (1.0 - spy1aBtM / spy1aBaseM) * 100.0;

            // 3) Modern EA-18G (2x NGJ, MultiBeamAESA, rear 180 deg) -> Burke SPY-6 (AESA, 15 nm) & E-2D APY-9 (AESA, 30 nm)
            double aesaBaseM = 463000.0;
            float resAesaNgj = EwPhysicsMath.ComputeEffectiveEccmResidual(0.30f, 0.74f, EcmArchitecture.MultiBeamAESA);
            double burkeDistUnity = (15.0 * 1852.0) / EwPhysicsMath.UnityToMeters;
            double e2dDistUnity = (30.0 * 1852.0) / EwPhysicsMath.UnityToMeters;
            double spy6Noise = 2.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(75.0, Math.Pow(10.0, 0.75), resAesaNgj, 1.0, rearAesa, burkeDistUnity * burkeDistUnity);
            double apy9Noise = 2.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(75.0, Math.Pow(10.0, 0.75), resAesaNgj, 1.0, rearAesa, e2dDistUnity * e2dDistUnity);
            double spy6BtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(spy6Noise, 0.0, 50.0, 10000.0, Math.Pow(10.0, 4.5), 30.0, 1.0, aesaBaseM);
            double apy9BtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(apy9Noise, 0.0, 50.0, 1000.0, Math.Pow(10.0, 4.1), 30.0, 1.0, aesaBaseM);
            double spy6LossPct = (1.0 - spy6BtM / aesaBaseM) * 100.0;
            double apy9LossPct = (1.0 - apy9BtM / aesaBaseM) * 100.0;

            Assert(sps43LossPct > 50.0 && spy1aLossPct < 1.0,
                "Check22.ColdWarVsPesaRearBacklobe", $"SPS-43@9nm=-{sps43LossPct:0.1}%, SPY-1A@22nm=-{spy1aLossPct:0.1}%");
            Assert(spy6LossPct < 1.0 && apy9LossPct < 1.0,
                "Check22.ModernAesaCleanRear", $"SPY-6@15nm=-{spy6LossPct:0.1}%, APY-9@30nm=-{apy9LossPct:0.1}%");

            // 4) Workshop J/S = 3.0 verification:
            //    (a) EA-18G NGJ (75 kW, rear -70 dB w/ -30 dB RFL) -> SPS-49(V)5 (Monopulse, 19.6 nm) < 1%
            float resMonoAesa = EwPhysicsMath.ComputeEffectiveEccmResidual(0.30f, 0.25f, EcmArchitecture.MultiBeamAESA);
            double sps49DistUnity = (19.6 * 1852.0) / EwPhysicsMath.UnityToMeters;
            double sps49NgjNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(75.0, Math.Pow(10.0, 0.75), resMonoAesa, 1.0, rearAesa, sps49DistUnity * sps49DistUnity);
            double sps49NgjBtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(sps49NgjNoise, 0.0, 50.0, 360.0, Math.Pow(10.0, 4.1), 3.0, 1.0, aesaBaseM);
            double sps49NgjLossPct = (1.0 - sps49NgjBtM / aesaBaseM) * 100.0;

            //    (b) EA-6B (3x ALQ-99) Focused on Fire Ctrl (-25 dB off-band filter = 0.003f) -> E-2C AN/APS-138 (46.7 nm, J/S=3.0) < 1%
            double e2cDistUnity = (46.7 * 1852.0) / EwPhysicsMath.UnityToMeters;
            float e2cFlankSpot = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(105f, 15f, EcmArchitecture.Spot) * 0.003f;
            float resMonoSpot = EwPhysicsMath.ComputeEffectiveEccmResidual(0.45f, 0.25f, EcmArchitecture.Spot);
            double e2cFocusedNoise = 3.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, Math.Pow(10.0, 0.5), resMonoSpot, 0.20, e2cFlankSpot, e2cDistUnity * e2cDistUnity);
            double e2cFocusedBtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(e2cFocusedNoise, 0.0, 50.0, 1000.0, Math.Pow(10.0, 4.1), 3.0, 1.0, aesaBaseM);
            double e2cFocusedLossPct = (1.0 - e2cFocusedBtM / aesaBaseM) * 100.0;

            Assert(sps49NgjLossPct < 1.0 && e2cFocusedLossPct < 1.0,
                "Check22.WorkshopJs3Clean", $"NgjVsSps49V5=-{sps49NgjLossPct:0.1}%, Ea6bFocusedVsE2c=-{e2cFocusedLossPct:0.1}%");
        }

        private static void Check23_AirborneTableHygiene()
        {
            var sps49 = EwTableDatabase.GetRadarProfile("SPS-49", 0f, false);
            var sps40 = EwTableDatabase.GetRadarProfile("SPS-40", 0f, false);
            var topSteer = EwTableDatabase.GetRadarProfile("Top_Steer", 0f, false);
            var spy1a = EwTableDatabase.GetRadarProfile("SPY-1A", 0f, false);
            var spy6 = EwTableDatabase.GetRadarProfile("eu_SPY-6(V1)", 0f, false);
            var type346a = EwTableDatabase.GetRadarProfile("LJG-346A", 0f, false);

            Assert(!sps49.Is3DPencilBeam && sps49.VerticalBeamWidthDeg >= 25f &&
                   !sps40.Is3DPencilBeam && !topSteer.Is3DPencilBeam,
                "Check23.2DFanRadars", $"SPS49={sps49.Is3DPencilBeam}/{sps49.VerticalBeamWidthDeg:0}deg");
            Assert(spy1a.Is3DPencilBeam && spy1a.VerticalBeamWidthDeg <= 4.0f &&
                   spy6.Is3DPencilBeam && spy6.VerticalBeamWidthDeg <= 3.5f &&
                   type346a.Is3DPencilBeam && type346a.VerticalBeamWidthDeg <= 3.5f,
                "Check23.3DPencilRadars", $"SPY1A={spy1a.VerticalBeamWidthDeg:0.0}deg, SPY6={spy6.VerticalBeamWidthDeg:0.0}deg");

            var alq99 = EwTableDatabase.GetEcmProfile("AN/ALQ-99", false);
            var alq249 = EwTableDatabase.GetEcmProfile("AN/ALQ-249", false);
            var buket = EwTableDatabase.GetEcmProfile("Buket_OECM", false);
            var b52 = EwTableDatabase.GetEcmProfile("B-52G_OECM", false);
            var slq32 = EwTableDatabase.GetEcmProfile("eu_AN/SLQ-32(V7)", false);

            Assert(alq99.PowerSource == JammerPowerSource.AirborneRatPod &&
                   alq249.PowerSource == JammerPowerSource.AirborneRatPod &&
                   buket.PowerSource == JammerPowerSource.AirborneInternalGen &&
                   b52.PowerSource == JammerPowerSource.AirborneInternalGen &&
                   slq32.PowerSource == JammerPowerSource.ShipOrLand,
                "Check23.EcmPowerSources", $"ALQ99={alq99.PowerSource}, Buket={buket.PowerSource}, SLQ32={slq32.PowerSource}");
        }

        private static void Check24_RatAirspeedFuelAndAltitudeBus()
        {
            float rat180 = AirborneAnd3DEwMath.ComputeRatPowerMultiplier(JammerPowerSource.AirborneRatPod, 180f);
            float rat240 = AirborneAnd3DEwMath.ComputeRatPowerMultiplier(JammerPowerSource.AirborneRatPod, 240f);
            float rat400 = AirborneAnd3DEwMath.ComputeRatPowerMultiplier(JammerPowerSource.AirborneRatPod, 400f);
            float gen180 = AirborneAnd3DEwMath.ComputeRatPowerMultiplier(JammerPowerSource.AirborneInternalGen, 180f);

            Assert(Math.Abs(rat180 - 0.75f) < 0.01f && Math.Abs(rat240 - 0.85f) < 0.01f &&
                   Math.Abs(rat400 - 1.00f) < 0.01f && Math.Abs(gen180 - 1.00f) < 0.01f,
                "Check24.RatAirspeedCurve", $"180kt={rat180:0.00}, 240kt={rat240:0.00}, 400kt={rat400:0.00}, Gen={gen180:0.00}");

            float fuelEco = AirborneAnd3DEwMath.ComputePodFuelDragMultiplier(JammerPowerSource.AirborneRatPod, true, AirbornePodStrategy.EcoLoiter, false, 2);
            float fuelNorm = AirborneAnd3DEwMath.ComputePodFuelDragMultiplier(JammerPowerSource.AirborneRatPod, true, AirbornePodStrategy.AutoSplit, false, 2);
            float fuelSurge = AirborneAnd3DEwMath.ComputePodFuelDragMultiplier(JammerPowerSource.AirborneRatPod, true, AirbornePodStrategy.AutoSplit, true, 3);
            float fuelGen = AirborneAnd3DEwMath.ComputePodFuelDragMultiplier(JammerPowerSource.AirborneInternalGen, true, AirbornePodStrategy.AutoSplit, false, 1);

            Assert(Math.Abs(fuelEco - 1.03f) < 0.005f && fuelNorm >= 1.08f && fuelNorm <= 1.12f &&
                   fuelSurge >= 1.22f && fuelSurge <= 1.26f && Math.Abs(fuelGen - 1.04f) < 0.005f,
                "Check24.PodFuelDrag", $"Eco={fuelEco:0.00}x, Norm={fuelNorm:0.00}x, Surge={fuelSurge:0.00}x, Gen={fuelGen:0.00}x");

            AirborneAnd3DEwMath.ComputeAltitudeCoolingModifiers(30000f, out float hiHeat, out float hiCool);
            AirborneAnd3DEwMath.ComputeAltitudeCoolingModifiers(2000f, out float loHeat, out float loCool);
            AirborneAnd3DEwMath.ComputeBusThermalModifiers(AirframeEwBusClass.TacticalFighterBus, true, out float busOnHeat, out _);
            AirborneAnd3DEwMath.ComputeBusThermalModifiers(AirframeEwBusClass.TacticalFighterBus, false, out float busQuietHeat, out _);

            Assert(hiHeat < loHeat && hiCool > loCool && busQuietHeat < busOnHeat,
                "Check24.AltitudeAndBusThermal", $"30k={hiHeat:0.00}/{hiCool:0.00}, 2k={loHeat:0.00}/{loCool:0.00}, Quiet={busQuietHeat:0.00} vs RadarOn={busOnHeat:0.00}");
        }

        private static void Check25_True3DGeometryAndLookUnder()
        {
            float lvl = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(1000f, 0f, 0f, true, EcmArchitecture.Spot);
            float nadirSpot = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(100f, -1000f, 0f, true, EcmArchitecture.Spot);
            float steepNgj = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(450f, -1000f, 0f, true, EcmArchitecture.MultiBeamAESA);
            float steepSpot = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(450f, -1000f, 0f, true, EcmArchitecture.Spot);

            Assert(Math.Abs(lvl - 1.0f) < 0.001f && nadirSpot <= 0.015f && steepNgj > steepSpot,
                "Check25.OverheadConeOfSilence", $"lvl={lvl:0.00}, nadirSpot={nadirSpot:0.000}, -65deg NGJ={steepNgj:0.00} vs Spot={steepSpot:0.00}");

            // Overhead 30,000 ft Spot jammer aiming horizontal North over friendly ship (0.6 nm North / 0.0 nm / 0.6 nm South)
            float alt30kM = 30000f * 0.3048f; // 9144 m
            float off06NmM = 0.6f * 1852f;    // 1111.2 m
            double overheadProductNorth = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(
                (float)(Math.Acos(Math.Clamp(off06NmM / Math.Sqrt(off06NmM * off06NmM + alt30kM * alt30kM), -1.0, 1.0)) * (180.0 / Math.PI)),
                15f, EcmArchitecture.Spot) * AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(0f, -alt30kM, -off06NmM, true, EcmArchitecture.Spot);
            double overheadProductSouth = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(
                (float)(Math.Acos(Math.Clamp(-off06NmM / Math.Sqrt(off06NmM * off06NmM + alt30kM * alt30kM), -1.0, 1.0)) * (180.0 / Math.PI)),
                15f, EcmArchitecture.Spot) * AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(0f, -alt30kM, off06NmM, true, EcmArchitecture.Spot);
            float rearTx = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(180f, 15f, EcmArchitecture.Spot);
            Assert(overheadProductNorth < 1e-4 && overheadProductSouth < 1e-4 && rearTx < 0.01f,
                "Check25.OverheadAndRearFriendlyEmi", $"N={overheadProductNorth:0.000000}, S={overheadProductSouth:0.000000}, rear={rearTx:0.0000}");

            // 2D SPS-49 vs 3D SPY-6 looking at sea-skimmer under 32,000 ft jammer at 25 nm on exact same azimuth
            var sps49 = EwTableDatabase.GetRadarProfile("SPS-49", 0f, false);
            var spy6 = EwTableDatabase.GetRadarProfile("eu_SPY-6(V1)", 0f, false);
            float distM = 25f * 1852f;
            float jamAltM = 32000f * 0.3048f; // ~9753 m (~12.4 deg elevation)
            float att2D = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(distM, 5f, 0f, distM, jamAltM, 0f, 3.0f, in sps49);
            float att3D = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(distM, 5f, 0f, distM, jamAltM, 0f, 1.5f, in spy6);

            // Also verify 10-deg elevation look-under separation between 3D Pencil (1.7 deg) and 2D Fan (30 deg)
            var sps40 = EwTableDatabase.GetRadarProfile("SPS-40", 0f, false);
            var spy1a = EwTableDatabase.GetRadarProfile("SPY-1A", 0f, false);
            float elev10Y = (float)(distM * Math.Tan(10.0 * Math.PI / 180.0));
            float lu2D10 = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(distM, 0f, 0f, distM, elev10Y, 0f, 19.0f, in sps40);
            float lu3D10 = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(distM, 0f, 0f, distM, elev10Y, 0f, 1.7f, in spy1a);

            double sepDb = 10.0 * Math.Log10(Math.Max(att2D, 1e-8) / Math.Max(att3D, 1e-8));
            Assert(att2D > 0.30f && att3D < 0.001f && sepDb > 30.0 && lu2D10 > 0.30f && lu3D10 < 0.002f,
                "Check25.2DFanVs3DPencilLookUnder", $"SPS49={att2D:0.000}, SPY6={att3D:0.000000}, sep={sepDb:0.1} dB, 10deg_SPS40={lu2D10:0.000}/SPY1A={lu3D10:0.0000}");

            // Verify 3x AN/ALQ-99 at 30,000 ft aiming North over Ticonderoga SPS-49 (overhead 0..3.86 nm) and SPY-1A (0..20 nm)
            float[] flyoverNm = { 0.0f, 3.86f, 6.0f, 10.0f, 20.0f };
            double sps49MaxM = 250.0 * 1852.0;
            double sps49PeakKw = 280.0;
            double sps49Gain = Math.Pow(10.0, 3.9);
            var spy1aFull = EwTableDatabase.GetRadarProfile("SPY-1A", 0f, false);
            double spy1aMaxM = 250.0 * 1852.0;
            double spy1aPeakKw = 4000.0;
            double spy1aGain = Math.Pow(10.0, 4.4);
            float alqGain = (float)Math.Pow(10.0, 0.5);
            float alqResSps49 = EwPhysicsMath.ComputeEffectiveEccmResidual(0.45f, 0.25f, EcmArchitecture.Spot);
            float alqResSpy1a = EwPhysicsMath.ComputeEffectiveEccmResidual(0.45f, 0.50f, EcmArchitecture.Spot);
            float alqBand = EwPhysicsMath.ComputeBandPowerFactor(6, new EcmEwProfile(EcmArchitecture.Spot, 2), JammerEnergyMode.Wide, false);
            double worstAllSps49 = 0.0;
            double worstSpy1a = 0.0;
            for (int f = 0; f < flyoverNm.Length; f++)
            {
                float hM = flyoverNm[f] * 1852f;
                float slantSqUnity = (float)((hM * hM + (double)alt30kM * alt30kM) / (EwPhysicsMath.UnityToMeters * EwPhysicsMath.UnityToMeters));
                float aimDot = hM > 1e-3f ? (float)(-hM / Math.Sqrt((double)hM * hM + (double)alt30kM * alt30kM)) : 0f;
                float angDeg = (float)(Math.Acos(Math.Clamp(aimDot, -1f, 1f)) * (180.0 / Math.PI));
                float tx = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(angDeg, 15f, EcmArchitecture.Spot);
                float elev3d = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(0f, -alt30kM, -hM, true, EcmArchitecture.Spot);

                float radElevSps49 = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(0f, 0f, Math.Max(1f, hM), 0f, alt30kM, Math.Max(1f, hM), 3.3f, in sps49);
                double n49 = 3.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, alqResSps49, alqBand, tx * elev3d * radElevSps49, slantSqUnity);
                double bt49 = EwPhysicsMath.ComputeCombinedBurnThroughMeters(n49, 0.0, 50.0, sps49PeakKw, sps49Gain, 3.0, 1.0, sps49MaxM);
                double loss49 = (1.0 - bt49 / sps49MaxM) * 100.0;
                if (loss49 > worstAllSps49) worstAllSps49 = loss49;

                float radElevSpy1a = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(0f, 0f, Math.Max(1f, hM), 0f, alt30kM, Math.Max(1f, hM), 1.7f, in spy1aFull);
                double n1a = 3.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, alqResSpy1a, alqBand, tx * elev3d * radElevSpy1a, slantSqUnity);
                double bt1a = EwPhysicsMath.ComputeCombinedBurnThroughMeters(n1a, 0.0, 50.0, spy1aPeakKw, spy1aGain, 3.0, 1.0, spy1aMaxM);
                double loss1a = (1.0 - bt1a / spy1aMaxM) * 100.0;
                if (loss1a > worstSpy1a) worstSpy1a = loss1a;
            }
            float alt2kM = 2000f * 0.3048f;
            float south10M = 10f * 1852f;
            float southSqUnity = (float)((south10M * south10M + (double)alt2kM * alt2kM) / (EwPhysicsMath.UnityToMeters * EwPhysicsMath.UnityToMeters));
            float lowTx = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(0f, 15f, EcmArchitecture.Spot);
            float lowElev = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(0f, -alt2kM, south10M, true, EcmArchitecture.Spot);
            float lowRadElev = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(0f, 0f, south10M, 0f, alt2kM, south10M, 3.3f, in sps49);
            double lowNoise = 3.0 * EwPhysicsMath.ComputeStandoffNoiseFactor(11.0, alqGain, alqResSps49, alqBand, lowTx * lowElev * lowRadElev, southSqUnity);
            double lowBt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(lowNoise, 0.0, 50.0, sps49PeakKw, sps49Gain, 3.0, 1.0, sps49MaxM);
            double lowLoss = (1.0 - lowBt / sps49MaxM) * 100.0;
            Assert(worstAllSps49 < 5.0 && worstSpy1a < 1.0 && lowLoss > 50.0,
                "Check25.Sps49OverheadFlyoverVsCoAltEmi", $"sps49All=-{worstAllSps49:0.1}%, spy1aAll=-{worstSpy1a:0.1}%, low10nmNorth=-{lowLoss:0.1}%");

            float wingsLvl = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.95f, 0.31f, 0f, 0f, 1f, 0f, 0f);
            float bank60 = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.50f, 0.866f, 0.866f, 0f, 1f, 0f, 0f);
            float bank85 = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.087f, 0.996f, 0.996f, 0f, 1f, 0f, 0f);
            Assert(Math.Abs(wingsLvl - 1.0f) < 0.001f && bank60 > 0.20f && bank60 < 0.30f && bank85 >= 0.06f && bank85 < 0.08f,
                "Check25.BankMasking", $"lvl={wingsLvl:0.00}, 60deg={bank60:0.000}, 85deg={bank85:0.000}");
        }

        private static void Check26_EraSurgeAndWorkshopErpClamping()
        {
            EscortAndSurgeMath.GetSurgeThermalProfile(EcmArchitecture.Barrage, out float bDur, out float bCool, out float bThr);
            EscortAndSurgeMath.GetSurgeThermalProfile(EcmArchitecture.Spot, out float sDur, out float sCool, out float sThr);
            EscortAndSurgeMath.GetSurgeThermalProfile(EcmArchitecture.MultiBeamAESA, out float aDur, out float aCool, out float aThr);

            Assert(bDur < sDur && sDur < aDur && bCool > sCool && sCool > aCool && bThr < sThr && sThr < aThr,
                "Check26.EraSurgeProfiles", $"Tube={bDur}s/{bCool}s/{bThr:0.00}x, Spot={sDur}s/{sCool}s/{sThr:0.00}x, GaN={aDur}s/{aCool}s/{aThr:0.00}x");

            // AN/ALQ-249 (75 kW, 7.5 dB -> 421.8 kW ERP) untouched; eu_AN/SLQ-32(V7) (3000 kW, 15 dB -> 94,868 kW) soft-clamped < 6000 kW
            float ngjGain = (float)Math.Pow(10.0, 0.75);
            float ngjClampedErp = AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(75f, ngjGain, true, EcmArchitecture.MultiBeamAESA) * ngjGain;
            float slqGain = (float)Math.Pow(10.0, 1.5);
            float slqClampedErp = AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(3000f, slqGain, false, EcmArchitecture.MultiBeamAESA) * slqGain;
            float netGain = (float)Math.Pow(10.0, 4.0);
            float netClampedErp = AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(400f, netGain, false, EcmArchitecture.MultiBeamAESA) * netGain;

            Assert(Math.Abs(ngjClampedErp - 75f * ngjGain) < 0.5f &&
                   slqClampedErp > 5500f && slqClampedErp <= 6000f &&
                   netClampedErp > 5900f && netClampedErp <= 6000f,
                "Check26.WorkshopErpClamp", $"NGJ={ngjClampedErp:0.1}kW, SLQ32V7={slqClampedErp:0.0}kW, Nettuno={netClampedErp:0.0}kW");
        }

        private static void Check27_MultiBeamAesaAndDecmSalvoSaturation()
        {
            float b1 = AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(1);
            float b2 = AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(2);
            float b3 = AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(3);
            double r2 = Math.Pow(b2, 0.25);
            double r3 = Math.Pow(b3, 0.25);

            Assert(Math.Abs(b1 - 1.0f) < 0.001f &&
                   b2 > 0.36f && b2 < 0.40f &&
                   b3 > 0.20f && b3 < 0.23f &&
                   r2 > 0.76 && r2 < 0.81 &&
                   r3 > 0.66 && r3 < 0.71,
                "Check27.MultiBeamCognitiveBlend", $"1B={b1:0.00}, 2B={b2:0.000}(R={r2*100:0}%), 3B={b3:0.000}(R={r3*100:0}%)");

            int capLegacy = AirborneAnd3DEwMath.ComputeDecmChannelCapacity(EcmArchitecture.Deceptive, 1);
            int capDrfm = AirborneAnd3DEwMath.ComputeDecmChannelCapacity(EcmArchitecture.MultiBeamAESA, 3);
            float satLegacy8 = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(8, capLegacy);
            float satDrfm8 = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(8, capDrfm);
            float satSingle = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(1, capLegacy);

            Assert(capLegacy == 2 && capDrfm == 6 &&
                   Math.Abs(satSingle - 1.0f) < 0.001f &&
                   Math.Abs(satLegacy8 - 0.25f) < 0.001f &&
                   Math.Abs(satDrfm8 - 0.75f) < 0.001f,
                "Check27.DecmSalvoSaturation", $"Cap={capLegacy} vs {capDrfm}, 8-msl={satLegacy8:0.00}x vs {satDrfm8:0.00}x");
        }

        private static void Check28_Airborne3DZeroGcHotPath()
        {
            var spy6 = EwTableDatabase.GetRadarProfile("eu_SPY-6(V1)", 0f, false);

            for (int i = 0; i < 100; i++)
            {
                _ = AirborneAnd3DEwMath.ComputeRatPowerMultiplier(JammerPowerSource.AirborneRatPod, 280f);
                _ = AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(3000f, 31.6f, false, EcmArchitecture.MultiBeamAESA);
                _ = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(1000f, -600f, 200f, true, EcmArchitecture.MultiBeamAESA);
                _ = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(5000f, 10f, 0f, 5000f, 9000f, 0f, 1.5f, in spy6);
                _ = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.5f, 0.866f, 0.866f, 0f, 1f, 0f, 0f);
                _ = AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(3);
                _ = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(8, 2);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                sink += AirborneAnd3DEwMath.ComputeRatPowerMultiplier(JammerPowerSource.AirborneRatPod, 280f);
                sink += AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw(3000f, 31.6f, false, EcmArchitecture.MultiBeamAESA);
                sink += AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(1000f, -600f, 200f, true, EcmArchitecture.MultiBeamAESA);
                sink += AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(5000f, 10f, 0f, 5000f, 9000f, 0f, 1.5f, in spy6);
                sink += AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.5f, 0.866f, 0.866f, 0f, 1f, 0f, 0f);
                sink += AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(3);
                sink += AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(8, 2);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;
            Assert(alloc == 0 && sink > 0.0, "Check28.Airborne3DZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check29_ArmProfileAndRegressionGuards()
        {
            MissileEwProfile agm88g = EwTableDatabase.ResolveMissileProfile("usn_agm-88g", 1.0f, isAntiRadiation: true);
            MissileEwProfile agm88e = EwTableDatabase.ResolveMissileProfile("usn_agm-88e", 0.60f, isAntiRadiation: true);
            MissileEwProfile harpoon = EwTableDatabase.ResolveMissileProfile("usn_rgm-84d", 0.45f, isAntiRadiation: false);

            TerminalEwMath.ComputeEgChaffSynergyScales(
                0.80f, 0.40f, in harpoon, isPoweredDecoy: false,
                out float harpoonRcsMult, out _, out float harpoonAntiCmRet);

            Assert(agm88g.IsAntiRadiation && agm88e.IsAntiRadiation && !harpoon.IsAntiRadiation &&
                   agm88g.Tier != SeekerEccmTier.ConicalScan &&
                   agm88e.Tier >= SeekerEccmTier.ModernMonopulse &&
                   agm88g.DefaultAntiJammerBonus > 0f &&
                   agm88e.DefaultAntiJammerBonus > 0f &&
                   harpoonRcsMult > 1.5f && harpoonAntiCmRet < 0.85f,
                "Check29.ArmProfiles",
                $"AGM-88G={agm88g.Tier} (ARM={agm88g.IsAntiRadiation}, AJB={agm88g.DefaultAntiJammerBonus:0.00}), " +
                $"AGM-88E={agm88e.Tier} (ARM={agm88e.IsAntiRadiation}, AJB={agm88e.DefaultAntiJammerBonus:0.00}), " +
                $"HarpoonChaff={harpoonRcsMult:0.00}x/antiCM={harpoonAntiCmRet:0.00}x");

            // Warm up and verify 0-byte GC on terminal ARM/RF burn-through & HOJ helpers.
            for (int i = 0; i < 100; i++)
            {
                _ = TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.60f, in agm88e);
                _ = TerminalEwMath.ComputeHojAngularErrorDeg(in agm88e, 15.0f, isAirborneTarget: false);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                sink += TerminalEwMath.ComputeEffectiveAntiJammerBonus(0.60f, in agm88e);
                sink += TerminalEwMath.ComputeHojAngularErrorDeg(in agm88e, 15.0f, isAirborneTarget: false);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;
            Assert(alloc == 0 && sink > 0.0, "Check29.ArmHotPathZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check30_RacetrackGeometryAndColdSideTurns()
        {
            RacetrackAndShotCallerMath.GetPresetDimensionsNm(RacetrackSizePreset.Tight, out float tL, out float tW);
            RacetrackAndShotCallerMath.GetPresetDimensionsNm(RacetrackSizePreset.Standard, out float sL, out float sW);
            RacetrackAndShotCallerMath.GetPresetDimensionsNm(RacetrackSizePreset.Wide, out float wL, out float wW);
            Assert(tL == 12f && tW == 4f && sL == 20f && sW == 5f && wL == 35f && wW == 8f,
                "Check30.Presets", $"Tight={tL}x{tW}, Std={sL}x{sW}, Wide={wL}x{wW}");

            float anchorX = 0f, anchorZ = 0f;
            float threatX = 0f, threatZ = 50f * RacetrackAndShotCallerMath.NmiToUnity;
            RacetrackAndShotCallerMath.ComputeSmartAxisAndColdNormal(
                anchorX, anchorZ,
                hasThreat: true, threatX, threatZ,
                isFollowAnchor: false, 0f, 0f,
                RacetrackOrientationMode.Auto, 0f, 0f, 0f,
                out float legX, out float legZ, out float coldX, out float coldZ);

            float dot = legX * coldX + legZ * coldZ;
            RacetrackAndShotCallerMath.ComputeRacetrackCornersUnity(
                anchorX, anchorZ, legX, legZ, coldX, coldZ, sL, sW, coldTurn: true, out var corners);

            float dHot1Sq = (corners.Wp1X - threatX) * (corners.Wp1X - threatX) + (corners.Wp1Z - threatZ) * (corners.Wp1Z - threatZ);
            float dCold3Sq = (corners.Wp3X - threatX) * (corners.Wp3X - threatX) + (corners.Wp3Z - threatZ) * (corners.Wp3Z - threatZ);
            Assert(Math.Abs(dot) < 0.001f && dCold3Sq > dHot1Sq,
                "Check30.ColdTurnBroadside", $"dot={dot:0.0000}, dColdSq={dCold3Sq:0} > dHotSq={dHot1Sq:0}");

            // AimPoint broadside check
            float aimX = 40f * RacetrackAndShotCallerMath.NmiToUnity, aimZ = 0f;
            RacetrackAndShotCallerMath.ComputeSmartAxisAndColdNormal(
                anchorX, anchorZ, false, 0f, 0f, false, 0f, 0f,
                RacetrackOrientationMode.AimPoint, 0f, aimX, aimZ,
                out float aLegX, out float aLegZ, out float aColdX, out float aColdZ);
            Assert(Math.Abs(aLegX) < 0.01f && aColdX < -0.99f,
                "Check30.AimPointColdNormal", $"leg=({aLegX:0.00},{aLegZ:0.00}), cold=({aColdX:0.00},{aColdZ:0.00})");
        }

        private static void Check31_RacetrackStaggerPairingCounterRotateAndAltClamp()
        {
            // 2 aircraft Trail -> solo 0%/50%
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(0, 2, RacetrackPattern.Trail, false, 25000f, 2000f, 1500f, 42000f, out var s0);
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(1, 2, RacetrackPattern.Trail, false, 25000f, 2000f, 1500f, 42000f, out var s1);
            Assert(s0.ElementCount == 2 && s0.ElementSize == 1 && s1.StartCornerIndex != s0.StartCornerIndex && s0.Clockwise && s1.Clockwise,
                "Check31.Trail2", $"E0 corner={s0.StartCornerIndex}, E1 corner={s1.StartCornerIndex}");

            // 5 aircraft -> 2+2+1 Counter-Rotate with Stagger Altitude
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(0, 5, RacetrackPattern.CounterRotate, true, 25000f, 2000f, 1500f, 42000f, out var p0);
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(1, 5, RacetrackPattern.CounterRotate, true, 25000f, 2000f, 1500f, 42000f, out var p1);
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(2, 5, RacetrackPattern.CounterRotate, true, 25000f, 2000f, 1500f, 42000f, out var p2);
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(4, 5, RacetrackPattern.CounterRotate, true, 25000f, 2000f, 1500f, 42000f, out var p4);
            Assert(p0.ElementCount == 3 && p0.ElementSize == 2 && p1.IsPairedFollower && p1.TargetAltFeet == p0.TargetAltFeet &&
                   p2.ElementSize == 2 && !p2.Clockwise && p2.TargetAltFeet == 27000f &&
                   p4.ElementSize == 1 && p4.Clockwise && p4.TargetAltFeet == 23000f,
                "Check31.Paired5CounterRotate",
                $"E0({p0.ElementSize})={p0.TargetAltFeet:0} CW={p0.Clockwise}, E1({p2.ElementSize})={p2.TargetAltFeet:0} CW={p2.Clockwise}, E2({p4.ElementSize})={p4.TargetAltFeet:0} CW={p4.Clockwise}");

            // Low-altitude & ceiling clamping
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(2, 4, RacetrackPattern.CounterRotate, true, 2000f, 2000f, 1500f, 42000f, out var lowClamp);
            RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(1, 4, RacetrackPattern.CounterRotate, true, 41000f, 2000f, 1500f, 42000f, out var highClamp);
            Assert(lowClamp.TargetAltFeet >= 1500f && highClamp.TargetAltFeet <= 42000f,
                "Check31.AltClamping", $"low={lowClamp.TargetAltFeet:0} (>=1500), high={highClamp.TargetAltFeet:0} (<=42000)");
        }

        private static void Check32_DualPodBankMaskingFollowCarrierAndAiStandoff()
        {
            float legAesa60 = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.5f, 0.866f, 0.866f, 0f, 1f, 0f, 0f, EcmArchitecture.MultiBeamAESA);
            float legBarr60 = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.5f, 0.866f, 0.866f, 0f, 1f, 0f, 0f, EcmArchitecture.Barrage);
            Assert(legAesa60 > legBarr60 * 1.5f && legAesa60 > 0.45f,
                "Check32.DualPodBankMasking", $"MultiBeamAESA@60deg={legAesa60:0.000} vs Barrage={legBarr60:0.000}");

            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Ahead, 0f, 1f, 0f, 0f, out float ax, out float az);
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Port, 0f, 1f, 0f, 0f, out float px, out float pz);
            // CustomLastWaypoint heading rotation check: carrier heading East (fwd=(1,0), right=(0,-1)), custom 10nm ahead (+Z_local) -> +10nm East (+X_world)
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.CustomLastWaypoint, 1f, 0f, 0f, 10f * RacetrackAndShotCallerMath.NmiToUnity, out float cx, out float cz);
            Assert(az > 25f * RacetrackAndShotCallerMath.NmiToUnity && px < -20f * RacetrackAndShotCallerMath.NmiToUnity &&
                   Math.Abs(cx - 10f * RacetrackAndShotCallerMath.NmiToUnity) < 0.1f && Math.Abs(cz) < 0.1f,
                "Check32.FollowCarrierOffsets", $"AheadZ={az * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm, PortX={px * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm, CustomEast=({cx * RacetrackAndShotCallerMath.UnityToNmi:0.1},{cz * RacetrackAndShotCallerMath.UnityToNmi:0.1})nm");

            RacetrackAndShotCallerMath.ComputeEnemyAiStandoffDecision(15f, 80f, 30f, out bool back, out bool fwd, out float desired, out var p1);
            RacetrackAndShotCallerMath.ComputeEnemyAiStandoffDecision(85f, 80f, 20f, out bool back2, out bool fwd2, out _, out _);
            RacetrackAndShotCallerMath.ComputeEnemyAiStandoffDecision(30f, 35f, 20f, out _, out _, out _, out var pTight);
            Assert(back && !fwd && desired >= 36f && p1 == RacetrackSizePreset.Standard &&
                   !back2 && fwd2 && pTight == RacetrackSizePreset.Tight,
                "Check32.EnemyAiStandoff", $"shiftBack={back}, desired={desired:0.0}nm, shiftFwd={fwd2}, shortRangePreset={pTight}");
        }

        private static void Check33_ShotCallerDeconflictionAndBandSplit()
        {
            JammerFocusBand b1 = RacetrackAndShotCallerMath.SelectSingleThreatBandSplit(1, false, JammerFocusBand.FireControl);
            JammerFocusBand b2 = RacetrackAndShotCallerMath.SelectSingleThreatBandSplit(1, false, JammerFocusBand.AirSearch);
            JammerFocusBand b3 = RacetrackAndShotCallerMath.SelectSingleThreatBandSplit(2, true, JammerFocusBand.FireControl);
            Assert(b1 == JammerFocusBand.AirSearch && b2 == JammerFocusBand.FireControl && b3 == JammerFocusBand.MissileSeekers,
                "Check33.SingleThreatBandSplit", $"b1={b1}, b2={b2}, b3={b3}");
        }

        private static void Check34_ShipBacklobeEmiMitigation()
        {
            RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(
                6.0f, 6.0f, true, 5.5f, false, true, false, true, true,
                out var outerRole, out var outerBand, out var outerStatus, out _);

            RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(
                1.2f, 6.0f, false, 1.2f, false, true, false, true, true,
                out var escRole, out var escBand, out var escStatus, out _);

            RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(
                1.0f, 1.5f, false, 1.0f, true, true, true, true, false,
                out _, out _, out var warnStatus, out float penalty);

            Assert(outerRole == ShotCallerRole.OuterPicket && outerBand == JammerFocusBand.AirSearch && outerStatus == ShotCallerBacklobeStatus.Clear &&
                   escRole == ShotCallerRole.CloseEscort && escBand == JammerFocusBand.FireControl && escStatus == ShotCallerBacklobeStatus.BacklobeSafe &&
                   warnStatus == ShotCallerBacklobeStatus.TightFormationWarning && penalty >= 50f,
                "Check34.ShipBacklobeMitigation",
                $"Outer=({outerRole},{outerBand},{outerStatus}), Close=({escRole},{escBand},{escStatus}), TightWarn=({warnStatus},pen={penalty:0})");
        }

        private static void Check35_RacetrackAndShotCallerZeroGcHotPath()
        {
            for (int i = 0; i < 100; i++)
            {
                RacetrackAndShotCallerMath.ComputeSmartAxisAndColdNormal(0f, 0f, true, 1000f, 2000f, false, 0f, 0f, RacetrackOrientationMode.Auto, 0f, 0f, 0f, out float lx, out float lz, out float cx, out float cz);
                RacetrackAndShotCallerMath.ComputeRacetrackCornersUnity(0f, 0f, lx, lz, cx, cz, 20f, 5f, true, out _);
                RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(1, 5, RacetrackPattern.CounterRotate, true, 25000f, 2000f, 1500f, 42000f, out _);
                RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(1.2f, 6f, false, 1.2f, false, true, false, true, true, out _, out _, out _, out _);
                _ = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.5f, 0.866f, 0.866f, 0f, 1f, 0f, 0f, EcmArchitecture.MultiBeamAESA);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                RacetrackAndShotCallerMath.ComputeSmartAxisAndColdNormal(0f, 0f, true, 1000f, 2000f, false, 0f, 0f, RacetrackOrientationMode.Auto, 0f, 0f, 0f, out float lx, out float lz, out float cx, out float cz);
                RacetrackAndShotCallerMath.ComputeRacetrackCornersUnity(0f, 0f, lx, lz, cx, cz, 20f, 5f, true, out var c);
                RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(1, 5, RacetrackPattern.CounterRotate, true, 25000f, 2000f, 1500f, 42000f, out var sl);
                RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(1.2f, 6f, false, 1.2f, false, true, false, true, true, out _, out _, out _, out float pen);
                sink += c.Wp1X + sl.TargetAltFeet + pen + AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(0.5f, 0.866f, 0.866f, 0f, 1f, 0f, 0f, EcmArchitecture.MultiBeamAESA);
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            long alloc = after - before;
            Assert(alloc == 0 && sink != 0.0, "Check35.RacetrackShotCallerZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check36_RacetrackPlacementAndRangeMath()
        {
            // Adjustable Follow Carrier standoff distance (15 / 60 / clamped bounds)
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Ahead, 60f, 0f, 1f, 0f, 0f, out float a60x, out float a60z);
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Port, 40f, 0f, 1f, 0f, 0f, out float p40x, out float p40z);
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Starboard, 15f, 0f, 1f, 0f, 0f, out float s15x, out float s15z);
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Ahead, 2f, 0f, 1f, 0f, 0f, out _, out float minClampZ);
            Assert(Math.Abs(a60z * RacetrackAndShotCallerMath.UnityToNmi - 60f) < 0.05f && Math.Abs(a60x) < 0.05f &&
                   Math.Abs(p40x * RacetrackAndShotCallerMath.UnityToNmi + 40f) < 0.05f && p40z > 0f &&
                   Math.Abs(s15x * RacetrackAndShotCallerMath.UnityToNmi - 15f) < 0.05f && s15z > 0f &&
                   Math.Abs(minClampZ * RacetrackAndShotCallerMath.UnityToNmi - 8f) < 0.05f,
                "Check36.FollowCarrierCustomRange",
                $"Ahead60={a60z * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm, Port40X={p40x * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm, Stbd15X={s15x * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm, MinClamp={minClampZ * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm");

            // Standoff anchor from clicked enemy/map point along reference vector & coincident fallback
            float tgtZ = 100f * RacetrackAndShotCallerMath.NmiToUnity;
            RacetrackAndShotCallerMath.ComputeStandoffAnchorFromTargetUnity(0f, tgtZ, 0f, 0f, 180f, 60f, out float stX, out float stZ);
            float distFromTgtNm = (float)Math.Sqrt(stX * stX + (stZ - tgtZ) * (stZ - tgtZ)) * RacetrackAndShotCallerMath.UnityToNmi;
            RacetrackAndShotCallerMath.ComputeStandoffAnchorFromTargetUnity(0f, tgtZ, 0f, tgtZ, 90f, 80f, out float fbX, out float fbZ);
            Assert(Math.Abs(distFromTgtNm - 60f) < 0.05f && Math.Abs(stZ * RacetrackAndShotCallerMath.UnityToNmi - 40f) < 0.05f &&
                   Math.Abs(fbX * RacetrackAndShotCallerMath.UnityToNmi - 80f) < 0.05f && Math.Abs(fbZ - tgtZ) < 0.05f,
                "Check36.StandoffFromTargetAnchor",
                $"Dist={distFromTgtNm:0.0}nm, AnchorZ={stZ * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm, FallbackEastX={fbX * RacetrackAndShotCallerMath.UnityToNmi:0.0}nm");

            // Zero-GC check over 10,000 iterations
            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(RacetrackFleetStation.Port, 40f, 0f, 1f, 0f, 0f, out float ox, out float oz);
                RacetrackAndShotCallerMath.ComputeStandoffAnchorFromTargetUnity(0f, tgtZ, 0f, 0f, 180f, 60f, out float ax, out float az);
                sink += ox + oz + ax + az;
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(alloc == 0 && sink != 0.0, "Check36.RacetrackPlacementZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check37_RacetrackDriftCornerSyncAndApplyStart()
        {
            // Bugfix 1: Never recapture cold-side EwRT_* waypoints or overwrite an existing logical center on re-entry
            bool skipEwRtWp = !RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromWaypoint(hasLiveCenter: true, wpCount: 1, frontWpIsEwRt: true);
            bool acceptPlayerWp = RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromWaypoint(hasLiveCenter: true, wpCount: 1, frontWpIsEwRt: false);
            bool skipMultiWp = !RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromWaypoint(hasLiveCenter: true, wpCount: 3, frontWpIsEwRt: false);
            bool keepExistingCenter = !RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromPosition(hasLiveCenter: true);
            bool captureFirstTime = RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromPosition(hasLiveCenter: false);
            Assert(skipEwRtWp && acceptPlayerWp && skipMultiWp && keepExistingCenter && captureFirstTime,
                "Check37.ZeroColdSideAnchorDrift",
                $"skipEwRt={skipEwRtWp}, acceptPlayer={acceptPlayerWp}, keepCenter={keepExistingCenter}, captureFirst={captureFirstTime}");

            // Bugfix 2: TryParseRacetrackCornerIndex parses EwRT_WP1..4 -> 0..3 and rejects non-corner tags
            bool p1 = RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP1", out int c1) && c1 == 0;
            bool p2 = RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP2", out int c2) && c2 == 1;
            bool p3 = RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP3", out int c3) && c3 == 2;
            bool p4 = RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP4", out int c4) && c4 == 3;
            bool rAnchor = !RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_Anchor", out _);
            bool rPlayer = !RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("wp", out _);
            bool rBadIdx = !RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP5", out _) &&
                           !RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP0", out _) &&
                           !RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex(null, out _);
            Assert(p1 && p2 && p3 && p4 && rAnchor && rPlayer && rBadIdx,
                "Check37.CornerIndexQueueSync",
                $"WP1..4=({c1},{c2},{c3},{c4}), rejectsNonCorners={rAnchor && rPlayer && rBadIdx}");

            // Bugfix 4 + Explicit Apply/Start across all 3 anchor modes + Active refresh
            var actRefresh = RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.FollowCarrier, isGroupActive: true, hasLiveCenter: true, hasAimPoint: false, hasCarrierAnchor: true);
            var actFollow = RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.FollowCarrier, isGroupActive: false, hasLiveCenter: true, hasAimPoint: false, hasCarrierAnchor: true);
            var actStandoffSet = RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.Standoff, isGroupActive: false, hasLiveCenter: false, hasAimPoint: true, hasCarrierAnchor: false);
            var actStandoffPick = RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.Standoff, isGroupActive: false, hasLiveCenter: false, hasAimPoint: false, hasCarrierAnchor: false);
            var actFixedExisting = RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.FixedMapPoint, isGroupActive: false, hasLiveCenter: true, hasAimPoint: false, hasCarrierAnchor: false);
            var actFixedCapture = RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.FixedMapPoint, isGroupActive: false, hasLiveCenter: false, hasAimPoint: false, hasCarrierAnchor: false);
            Assert(actRefresh == RacetrackApplyAction.RefreshActive &&
                   actFollow == RacetrackApplyAction.StartAtFollowCarrier &&
                   actStandoffSet == RacetrackApplyAction.StartAtStandoff &&
                   actStandoffPick == RacetrackApplyAction.EnterStandoffMapPick &&
                   actFixedExisting == RacetrackApplyAction.StartAtExistingCenter &&
                   actFixedCapture == RacetrackApplyAction.CaptureCurrentAndStart,
                "Check37.ApplyStartActionResolution",
                $"Active={actRefresh}, Follow={actFollow}, StandoffSet={actStandoffSet}, StandoffPick={actStandoffPick}, FixedEx={actFixedExisting}, FixedCap={actFixedCapture}");

            // Zero-GC check over 10,000 iterations
            long before = GC.GetAllocatedBytesForCurrentThread();
            int sink = 0;
            for (int i = 0; i < 10000; i++)
            {
                if (RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex("EwRT_WP3", out int idx))
                    sink += idx;
                if (RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromWaypoint(true, 1, false))
                    sink++;
                sink += (int)RacetrackAndShotCallerMath.ResolveApplyStartAction(RacetrackAnchorMode.FollowCarrier, false, true, false, true);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(alloc == 0 && sink > 0, "Check37.RacetrackFixesZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check42_OffensiveEcmEmconStandby()
        {
            Assert(!TerminalEwMath.ShouldDisableEcmInEmcon(isOffensiveOrUniversal: true),
                "Check42.NeverDisableOffensiveOrUniversal",
                "Offensive/Universal ECM pods must remain enabled in EMCON");
            Assert(TerminalEwMath.ShouldDisableEcmInEmcon(isOffensiveOrUniversal: false),
                "Check42.DisableDefensiveOnly",
                "Defensive-only ECM may still be disabled in EMCON");

            Assert(TerminalEwMath.IsOffensiveEcmSilentStandby(
                    strictEmconEnabled: true,
                    isOffensiveOrUniversal: true,
                    isActivelyOffensivelyJamming: false,
                    hostInEmcon: true,
                    markedStandby: false),
                "Check42.HostEmconSilent",
                "Idle Offensive/Universal pod in EMCON must be silent standby (covers airbase/carrier/manual/NoiseJamPower>0)");

            Assert(TerminalEwMath.IsOffensiveEcmSilentStandby(
                    strictEmconEnabled: true,
                    isOffensiveOrUniversal: true,
                    isActivelyOffensivelyJamming: false,
                    hostInEmcon: false,
                    markedStandby: true),
                "Check42.MarkedStandbySilent",
                "Marked standby pod must remain silent until assigned or cleared");

            Assert(!TerminalEwMath.IsOffensiveEcmSilentStandby(
                    strictEmconEnabled: true,
                    isOffensiveOrUniversal: true,
                    isActivelyOffensivelyJamming: true,
                    hostInEmcon: true,
                    markedStandby: true),
                "Check42.ActiveJamBreaksSilent",
                "Active jam order must clear silent standby");

            Assert(!TerminalEwMath.IsOffensiveEcmSilentStandby(
                    strictEmconEnabled: true,
                    isOffensiveOrUniversal: true,
                    isActivelyOffensivelyJamming: false,
                    hostInEmcon: false,
                    markedStandby: false),
                "Check42.NonEmconNotSilent",
                "Non-EMCON pod without standby mark is not silent");

            Assert(!TerminalEwMath.IsOffensiveEcmSilentStandby(
                    strictEmconEnabled: true,
                    isOffensiveOrUniversal: false,
                    isActivelyOffensivelyJamming: false,
                    hostInEmcon: true,
                    markedStandby: true),
                "Check42.DefensiveOnlyNotStandby",
                "Defensive-only ECM is not an offensive standby pod");

            Assert(!TerminalEwMath.IsOffensiveEcmSilentStandby(
                    strictEmconEnabled: false,
                    isOffensiveOrUniversal: true,
                    isActivelyOffensivelyJamming: false,
                    hostInEmcon: true,
                    markedStandby: true),
                "Check42.StrictEmconDisabled",
                "Strict EMCON toggle off disables silent standby");

            long before = GC.GetAllocatedBytesForCurrentThread();
            int sink = 0;
            for (int i = 0; i < 10000; i++)
            {
                if (!TerminalEwMath.ShouldDisableEcmInEmcon((i & 1) == 0))
                    sink++;
                if (TerminalEwMath.IsOffensiveEcmSilentStandby(true, true, (i & 3) == 0, (i & 1) == 1, false))
                    sink++;
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(alloc == 0 && sink > 0, "Check42.ZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check43_ArmGenerationClassification()
        {
            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-45", true) == ArmGeneration.Gen1NoMemory,
                "Check43.Gen1.Shrike", "AGM-45 must classify as Gen 1");
            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-122a", true) == ArmGeneration.Gen1NoMemory,
                "Check43.Gen1.Sidearm", "AGM-122A must classify as Gen 1");
            Assert(EwTableDatabase.ClassifyArmGeneration("wp_as-12", true) == ArmGeneration.Gen1NoMemory,
                "Check43.Gen1.As12", "AS-12 must classify as Gen 1");
            Assert(EwTableDatabase.ClassifyArmGeneration("rn_as-37", true) == ArmGeneration.Gen1NoMemory,
                "Check43.Gen1.Martel", "AS-37 must classify as Gen 1");
            Assert(EwTableDatabase.ClassifyArmGeneration("usn_rgm-8h", true) == ArmGeneration.Gen1NoMemory,
                "Check43.Gen1.Rgm8h", "RGM-8H must classify as Gen 1");

            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-78", true) == ArmGeneration.Gen2InsMemory,
                "Check43.Gen2.StandardArm", "AGM-78 must classify as Gen 2");
            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-88c", true) == ArmGeneration.Gen2InsMemory,
                "Check43.Gen2.Harm", "AGM-88C must classify as Gen 2");
            Assert(EwTableDatabase.ClassifyArmGeneration("wp_as-11", true) == ArmGeneration.Gen2InsMemory,
                "Check43.Gen2.As11", "AS-11 must classify as Gen 2");
            Assert(EwTableDatabase.ClassifyArmGeneration("wp_as-17a", true) == ArmGeneration.Gen2InsMemory,
                "Check43.Gen2.As17", "AS-17A must classify as Gen 2");
            Assert(EwTableDatabase.ClassifyArmGeneration("plaaf_yj-91", true) == ArmGeneration.Gen2InsMemory,
                "Check43.Gen2.Yj91", "YJ-91 must classify as Gen 2");

            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-88e", false, hasFullSecondaryPassive: true) == ArmGeneration.Gen3DualModeMmw,
                "Check43.Gen3.Aargm", "AGM-88E must classify as Gen 3");
            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-88g", true) == ArmGeneration.Gen3DualModeMmw,
                "Check43.Gen3.AargmEr", "AGM-88G must classify as Gen 3");
            Assert(EwTableDatabase.ClassifyArmGeneration("usn_siaw", false, hasFullSecondaryPassive: true) == ArmGeneration.Gen3DualModeMmw,
                "Check43.Gen3.Siaw", "SiAW must classify as Gen 3");
            Assert(EwTableDatabase.ClassifyArmGeneration("ru_kh-31pd", true) == ArmGeneration.Gen3DualModeMmw,
                "Check43.Gen3.Kh31pd", "Kh-31PD must classify as Gen 3");
            Assert(EwTableDatabase.ClassifyArmGeneration("plaaf_ld-10", true) == ArmGeneration.Gen3DualModeMmw,
                "Check43.Gen3.Ld10", "LD-10 must classify as Gen 3");

            Assert(EwTableDatabase.ClassifyArmGeneration("usn_agm-84l", false) == ArmGeneration.None,
                "Check43.NonArm", "Non-ARM missile must classify as None");
            Assert(EwTableDatabase.ClassifyArmGeneration("workshop_unknown_arm", true, hasTargetMemory: false) == ArmGeneration.Gen2InsMemory,
                "Check43.FallbackIns", "Unknown ARM defaults to Gen 2");

            // Regression (#52): ESM-cued AShMs and SAMs with SecondaryPassive=Full are NOT broadband ARMs
            // and must remain eligible for terminal RGPO/wide-miss jamming, Sloppy HOJ, and automated EW pods.
            foreach (string nonArm in new[]
            {
                "wp_ss-n-12", "wp_ss-n-19", "wp_ss-n-22", "wp_ss-n-22b",
                "usn_rgm-109b", "usn_ugm-109b", "rfn_3m55", "plan_yj-62",
                "usn_aim-120d-3", "plan_pl15"
            })
            {
                Assert(!EwTableDatabase.IsKnownArmOrDualModeName(nonArm),
                    "Check43.NonArmFullName." + nonArm, $"{nonArm} must not match known ARM/dual-mode families");
                Assert(EwTableDatabase.ClassifyArmGeneration(nonArm, isAntiRadiation: false, hasFullSecondaryPassive: true) == ArmGeneration.None,
                    "Check43.NonArmFullGen." + nonArm, $"{nonArm} with SecondaryPassive=Full must classify as None");
            }
        }

        private static void Check44_CounterArmCrewDelaysAndTriage()
        {
            float prev = 99f;
            for (int tier = 0; tier <= 4; tier++)
            {
                float d = CounterArmMath.ComputeReactionDelaySec(tier, 1001);
                Assert(d >= 4.0f && d <= 10.0f, $"Check44.DelayRange.T{tier}", $"Delay {d:0.00}s out of [4,10]");
                Assert(d <= prev, $"Check44.DelayMonotonic.T{tier}", $"Expected tier {tier} ({d:0.00}) <= {prev:0.00}");
                prev = d;

                float dark = CounterArmMath.ComputeDarkWindowSec(tier, 1001);
                Assert(dark >= 20.0f && dark <= 45.0f, $"Check44.DarkRange.T{tier}", $"Dark {dark:0.00}s out of [20,45]");
            }

            float blink = CounterArmMath.ComputeBlinkTransmitSec(42);
            Assert(blink >= 14.0f && blink <= 18.0f, "Check44.BlinkRange", $"Blink {blink:0.00}s out of [14,18]");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 12.0f, hasAawAmmo: false, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 0f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: false, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.GoDark,
                "Check44.GroundRadarDark", "Pure ground radar must go dark");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 12.0f, hasAawAmmo: true, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 27f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: false, hasImminentOutgoingSam: true, isGuidingAgainstArm: false) == CounterArmTriageDecision.HoldActiveSamCompletion,
                "Check44.LandSamHold", "Legacy SAM with >8nm ARM and outgoing SAM must hold");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 6.0f, hasAawAmmo: true, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 27f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: false, hasImminentOutgoingSam: true, isGuidingAgainstArm: false) == CounterArmTriageDecision.GoDark,
                "Check44.LandSamCloseArm", "Legacy SAM with <8nm ARM must go dark");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 10.0f, hasAawAmmo: true, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 27f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: true, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.HoldActiveSelfDefense,
                "Check44.SamCloseAttackerHold", "Armed SAM must defend against close attacking aircraft while ARM > 6nm");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 5.5f, hasAawAmmo: true, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 27f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: true, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.GoDark,
                "Check44.SamCloseAttackerAbort", "Legacy SAM must go dark once ARM closes <= 6nm");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 10.0f, hasAawAmmo: true, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 27f, hasInboundNonArmStrike: true,
                    hasCloseAttackingAircraft: false, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.HoldActiveSelfDefense,
                "Check44.SamNonArmStrikeHold", "Armed SAM must hold radars ON vs non-ARM strike");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 10.0f, hasAawAmmo: true, weaponsFreeOrTight: false,
                    canInterceptArm: true, samMaxRangeNm: 50f, hasInboundNonArmStrike: true,
                    hasCloseAttackingAircraft: true, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.GoDark,
                "Check44.WeaponsHoldDark", "Weapons Hold site must go dark");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 18.0f, hasAawAmmo: true, weaponsFreeOrTight: true,
                    canInterceptArm: true, samMaxRangeNm: 50f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: false, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.HoldActiveArmIntercept,
                "Check44.ModernSamArmIntercept", "Armed SA-10/11 must hold radars ON to intercept inbound ARM");

            Assert(CounterArmMath.EvaluateLandSiteTriage(
                    hasInboundArm: true, nearestArmDistNm: 18.0f, hasAawAmmo: false, weaponsFreeOrTight: true,
                    canInterceptArm: false, samMaxRangeNm: 50f, hasInboundNonArmStrike: false,
                    hasCloseAttackingAircraft: false, hasImminentOutgoingSam: false, isGuidingAgainstArm: false) == CounterArmTriageDecision.GoDark,
                "Check44.WinchesterDark", "Winchester SAM must go dark");

            // Strict observability classification (no peeking before positive ID)
            Assert(CounterArmMath.ClassifyObservedMissileThreat(
                    isPositivelyIdentified: false, identifiedIsArm: false, siteCurrentlyEmittingOrDarkFromArm: true,
                    distNm: 20f, headingAlignmentDeg: 10f, speedKnots: 1200f, altitudeFeet: 18000f, activeRadarSeekerEmitting: false) == ObservedMissileThreatKind.ProbableArm,
                "Check44.Obs.ProbableArmKinematics", "Unidentified supersonic direct-bearing lofted missile on emitting site => ProbableArm");

            Assert(CounterArmMath.ClassifyObservedMissileThreat(
                    isPositivelyIdentified: false, identifiedIsArm: false, siteCurrentlyEmittingOrDarkFromArm: false,
                    distNm: 20f, headingAlignmentDeg: 10f, speedKnots: 1200f, altitudeFeet: 18000f, activeRadarSeekerEmitting: false) == ObservedMissileThreatKind.NonArmStrike,
                "Check44.Obs.SilentSiteNotArm", "Inbound missile on non-emitting site must not be classified as ProbableArm");

            Assert(CounterArmMath.ClassifyObservedMissileThreat(
                    isPositivelyIdentified: false, identifiedIsArm: false, siteCurrentlyEmittingOrDarkFromArm: true,
                    distNm: 18f, headingAlignmentDeg: 8f, speedKnots: 520f, altitudeFeet: 15000f, activeRadarSeekerEmitting: false) == ObservedMissileThreatKind.NonArmStrike,
                "Check44.Obs.SubsonicNonArm", "Subsonic inbound missile => NonArmStrike");

            Assert(CounterArmMath.ClassifyObservedMissileThreat(
                    isPositivelyIdentified: false, identifiedIsArm: false, siteCurrentlyEmittingOrDarkFromArm: true,
                    distNm: 20f, headingAlignmentDeg: 8f, speedKnots: 950f, altitudeFeet: 300f, activeRadarSeekerEmitting: false) == ObservedMissileThreatKind.NonArmStrike,
                "Check44.Obs.SeaSkimmerNonArm", "Low-altitude terrain-hugger at 20 nm => NonArmStrike");

            Assert(CounterArmMath.ClassifyObservedMissileThreat(
                    isPositivelyIdentified: false, identifiedIsArm: false, siteCurrentlyEmittingOrDarkFromArm: true,
                    distNm: 18f, headingAlignmentDeg: 8f, speedKnots: 1300f, altitudeFeet: 18000f, activeRadarSeekerEmitting: true) == ObservedMissileThreatKind.NonArmStrike,
                "Check44.Obs.ActiveSeekerNotPassiveArm", "Active RF seeker heard on RWR => NonArmStrike");

            Assert(CounterArmMath.ClassifyObservedMissileThreat(
                    isPositivelyIdentified: true, identifiedIsArm: true, siteCurrentlyEmittingOrDarkFromArm: false,
                    distNm: 25f, headingAlignmentDeg: 12f, speedKnots: 600f, altitudeFeet: 500f, activeRadarSeekerEmitting: false) == ObservedMissileThreatKind.ProbableArm,
                "Check44.Obs.PositiveIdArm", "Positively identified ARM honors ID");
        }

        private static void Check45_ThreeGenSeekerAndBlinkingMath()
        {
            Assert(CounterArmMath.CanBlinkSeduce(ArmGeneration.Gen1NoMemory, 30f, 5.0f),
                "Check45.Gen1BlinkSeduce", "Gen 1 must seduce within 45 deg and 8 nm");
            Assert(!CounterArmMath.CanBlinkSeduce(ArmGeneration.Gen1NoMemory, 50f, 5.0f),
                "Check45.Gen1BlinkFov", "Gen 1 must reject >45 deg off-boresight");
            Assert(!CounterArmMath.CanBlinkSeduce(ArmGeneration.Gen2InsMemory, 20f, 2.0f),
                "Check45.Gen2BlinkRejectWide", "Gen 2 must reject 20 deg blinking");
            Assert(CounterArmMath.CanBlinkSeduce(ArmGeneration.Gen2InsMemory, 8f, 2.0f),
                "Check45.Gen2BlinkTight", "Gen 2 can re-lock tight aligned partner");
            Assert(!CounterArmMath.CanBlinkSeduce(ArmGeneration.Gen3DualModeMmw, 5f, 1.0f),
                "Check45.Gen3NoBlink", "Gen 3 must not be seduced by blinking");

            Assert(CounterArmMath.ShouldActivateGen3Mmw(ArmGeneration.Gen3DualModeMmw, 4.5f, false),
                "Check45.Gen3MmwActive", "Gen 3 MMW must activate inside 5 nm");
            Assert(!CounterArmMath.ShouldActivateGen3Mmw(ArmGeneration.Gen3DualModeMmw, 6.5f, false),
                "Check45.Gen3MmwOutOfRange", "Gen 3 MMW must stay off beyond 5 nm");
            Assert(!CounterArmMath.ShouldActivateGen3Mmw(ArmGeneration.Gen3DualModeMmw, 3.0f, true),
                "Check45.Gen3MmwSpoofed", "Spoofed Gen 3 must not activate");

            float m0 = CounterArmMath.ComputeGen1MissOffsetNm(0.5f, 0);
            float m1 = CounterArmMath.ComputeGen1MissOffsetNm(2.0f, 0);
            float m2 = CounterArmMath.ComputeGen1MissOffsetNm(2.0f, 3);
            Assert(m0 > 0f && m1 > m0 && m2 > m1 && m2 <= 2.4f,
                "Check45.Gen1MissRamp", $"Expected 0 < {m0:0.00} < {m1:0.00} < {m2:0.00} <= 2.4");
        }

        private static void Check46_CounterArmZeroGcHotPath()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                int tier = i % 5;
                sink += CounterArmMath.ComputeReactionDelaySec(tier, i);
                sink += CounterArmMath.ComputeDarkWindowSec(tier, i);
                sink += CounterArmMath.ComputeBlinkTransmitSec(i);
                var td = CounterArmMath.EvaluateLandSiteTriage(
                    true, 10f, (i & 1) == 0, (i & 2) == 0, (i & 4) == 0, 50f,
                    (i & 8) == 0, (i & 16) == 0, (i & 32) == 0, false);
                sink += (int)td;
                var mk = CounterArmMath.ClassifyObservedMissileThreat(
                    (i & 1) == 0, (i & 2) == 0, (i & 4) == 0, 18f, 10f, 1100f, 15000f, (i & 8) == 0);
                sink += (int)mk;
                if (CounterArmMath.CanBlinkSeduce(ArmGeneration.Gen1NoMemory, 25f, 3f))
                    sink += 1.0;
                if (CounterArmMath.ShouldActivateGen3Mmw(ArmGeneration.Gen3DualModeMmw, 4.0f, false))
                    sink += 1.0;
                sink += CounterArmMath.ComputeGen1MissOffsetNm(1.8f, 2);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(alloc == 0 && sink > 0.0, "Check46.ZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check47_DualArmSaturation()
        {
            Assert(CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, true, 2) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, true, 1) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(false, 1, true, 2) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, false, 2) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 0, true, 2) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, true, 0),
                   "Check47.DistinctTracks", "Both sites need distinct nonzero observed IDs");

            float[] min = { 2.5f, 2.1f, 1.8f, 1.6f, 1.5f };
            float[] max = { 3f, 2.6f, 2.3f, 2f, 1.8f };
            for (int crew = 0; crew < min.Length; crew++)
            {
                bool valid = true;
                for (int seed = -128; seed < 128; seed++)
                {
                    float delay = CounterArmMath.ComputeDualArmSaturationDelaySec(crew, seed);
                    valid &= delay >= min[crew] && delay <= max[crew] &&
                             delay == CounterArmMath.ComputeDualArmSaturationDelaySec(crew, seed);
                }
                Assert(valid, $"Check47.Crew{crew}", "Deterministic saturation delay within crew band");
            }
        }

        private static void Check48_RadarWarmup()
        {
            var bands = new[]
            {
                (RadarEccmTier.LegacyMechanical, 0.15f, 6f, 9f),
                (RadarEccmTier.LegacyMechanical, 0.151f, 3.5f, 5.5f),
                (RadarEccmTier.Monopulse, 0f, 3.5f, 5.5f),
                (RadarEccmTier.PESA, 0f, 1.5f, 3f),
                (RadarEccmTier.AESA, 0f, 0.8f, 1.5f),
                (RadarEccmTier.LPI, 0f, 0.8f, 1.5f)
            };
            float[] factors = { 1.15f, 1.05f, 1f, 0.90f, 0.85f, 0.85f };
            foreach (var (tier, jr, min, max) in bands)
            {
                bool valid = CounterArmMath.ComputeRadarWarmupDelaySec(tier, jr, 2, 0x6D3B) == min;
                bool varied = false;
                for (int seed = 0; seed < 256; seed++)
                {
                    float baseline = CounterArmMath.ComputeRadarWarmupDelaySec(tier, jr, 2, seed);
                    valid &= baseline >= min && baseline <= max;
                    varied |= baseline > min;
                    for (int crew = 0; crew < factors.Length; crew++)
                    {
                        float delay = CounterArmMath.ComputeRadarWarmupDelaySec(tier, jr, crew, seed);
                        valid &= delay >= 0.6f && Math.Abs(delay - baseline * factors[crew]) < 0.00001f;
                    }
                }
                Assert(valid && varied, $"Check48.{tier}.{jr}", "Warm-up band, variance and crew scaling");
            }
        }

        private static void Check49_LandUmbrella()
        {
            Assert(CounterArmMath.UmbrellaHardwiredRangeNm == 5f &&
                   !CounterArmMath.EvaluateUmbrellaCoverage(false, 12f, true, false, true) &&
                   !CounterArmMath.EvaluateUmbrellaCoverage(true, 12f, false, true, true),
                   "Check49.Eligibility", "Requires an inbound track and eligible land coverage");
            foreach (bool guiding in new[] { false, true })
            {
                float floor = guiding ? 8f : 10f;
                bool covered = CounterArmMath.EvaluateUmbrellaCoverage(true, floor + 0.01f, true, guiding, true);
                bool jammed = CounterArmMath.EvaluateUmbrellaCoverage(true, 12f, true, guiding, false);
                Assert(covered && !CounterArmMath.EvaluateUmbrellaCoverage(true, floor, true, guiding, true) &&
                       !CounterArmMath.EvaluateUmbrellaCoverage(true, floor - 0.01f, true, guiding, true),
                       $"Check49.Floor.{guiding}", "Coverage must end at the leaker floor");
                Assert(CounterArmMath.EvaluateLandSiteTriage(true, floor + 0.01f, false, false, false, 0f,
                           false, false, false, false, covered) == CounterArmTriageDecision.HoldProtectedByUmbrella &&
                       CounterArmMath.EvaluateLandSiteTriage(true, 12f, false, false, false, 0f,
                           false, false, false, false, jammed) == CounterArmTriageDecision.GoDark,
                       $"Check49.Link.{guiding}", "Lost link must remove umbrella hold");
            }
            Assert(CounterArmMath.EvaluateLandSiteTriage(true, 12f, true, true, true, 20f,
                       false, false, false, false, true) == CounterArmTriageDecision.HoldActiveArmIntercept &&
                   CounterArmMath.EvaluateLandSiteTriage(false, 12f, false, false, false, 0f,
                       false, false, false, false, true) == CounterArmTriageDecision.Standby,
                   "Check49.Priority", "Coverage can only replace GoDark");
        }

        private static void Check50_JammingAndZeroGc()
        {
            Assert(CounterArmMath.ComputeJammedReactionPenaltySec(0f) == 0f &&
                   CounterArmMath.ComputeJammedReactionPenaltySec(20f) == 0f &&
                   CounterArmMath.ComputeJammedReactionPenaltySec(52.5f) == 2.5f &&
                   CounterArmMath.ComputeJammedReactionPenaltySec(85f) == 5f &&
                   CounterArmMath.ComputeJammedReactionPenaltySec(100f) == 5f,
                   "Check50.Reaction", "Expected capped linear reaction penalty");
            Assert(CounterArmMath.ComputeDatalinkJammedBlinkPenaltySec(false, 11) == 0f &&
                   CounterArmMath.ComputeDatalinkJammedBlinkPenaltySec(true, 0x41C9) == 3f,
                   "Check50.Link", "Clear link and minimum jammed blink delay");

            double sink = 0;
            bool valid = true;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                float delay = CounterArmMath.ComputeDatalinkJammedBlinkPenaltySec(true, i);
                valid &= delay >= 3f && delay <= 6f && delay == CounterArmMath.ComputeDatalinkJammedBlinkPenaltySec(true, i);
                sink += CounterArmMath.ComputeJammedReactionPenaltySec(i % 100);
                sink += CounterArmMath.ComputeRadarWarmupDelaySec((RadarEccmTier)(i % 5), 0.1f, i % 5, i);
                sink += CounterArmMath.ComputeDualArmSaturationDelaySec(i % 5, i);
                if (CounterArmMath.IsBlinkPairSaturatedByDualArms(true, i, true, i + 1)) sink++;
                bool covered = CounterArmMath.EvaluateUmbrellaCoverage(true, i % 15, true, (i & 1) == 0, (i & 2) == 0);
                sink += (int)CounterArmMath.EvaluateLandSiteTriage(true, i % 15, false, false, false, 0f,
                    false, false, false, false, covered);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(valid, "Check50.Blink", "Deterministic blink penalty within bounds");
            Assert(alloc == 0 && sink > 0, "Check50.ZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check51_IndependentArmBearings()
        {
            Assert(!CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, 0f, 15f, true, 2, 15f, 0f) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 2, 15f, 0f, true, 1, 0f, 15f),
                   "Check51.Grazing", "Two tracks aimed at one site must not saturate either ordering");
            Assert(CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, 0f, 15f, true, 2, 0f, 15f),
                   "Check51.Independent", "Distinct tracks independently aligned with each site must saturate");
            Assert(CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, 5f, 2f, true, 2, 5f, 2f) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, 5.01f, 2f, true, 2, 5f, 2f),
                   "Check51.Tolerance", "Include exactly 3 degrees of bearing error above the partner");
            Assert(!CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, 0f, 15f, true, 1, 0f, 15f) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 0, 0f, 15f, true, 2, 0f, 15f) &&
                   !CounterArmMath.IsBlinkPairSaturatedByDualArms(true, 1, 0f, 15f, false, 2, 0f, 15f),
                   "Check51.TrackIds", "Bearing checks still require two present, distinct nonzero IDs");
        }

        private static void Check52_BlinkTransmitterThreat()
        {
            Assert(CounterArmMath.EvaluateBlinkTransmitterThreat(false, 1f, 2, 1, false) == BlinkTransmitterThreatAction.Continue,
                   "Check52.Clear", "Ignore stale distance and ID without a threat");
            Assert(CounterArmMath.EvaluateBlinkTransmitterThreat(true, 12.01f, 1, 1, false) == BlinkTransmitterThreatAction.Continue &&
                   CounterArmMath.EvaluateBlinkTransmitterThreat(true, 15f, 0, 1, false) == BlinkTransmitterThreatAction.Continue,
                   "Check52.SameOrUnknown", "Same or missing ID cannot initiate early handoff");
            Assert(CounterArmMath.EvaluateBlinkTransmitterThreat(true, 12.01f, 2, 1, false) == BlinkTransmitterThreatAction.EarlyHandoff,
                   "Check52.Early", "A new track beyond 12 nmi starts handoff");
            Assert(CounterArmMath.EvaluateBlinkTransmitterThreat(true, 15f, 2, 1, true) == BlinkTransmitterThreatAction.Continue,
                   "Check52.Warming", "Do not restart a pending warm-up");
            Assert(CounterArmMath.EvaluateBlinkTransmitterThreat(true, 12f, 1, 1, true) == BlinkTransmitterThreatAction.EmergencyAbortToDark &&
                   CounterArmMath.EvaluateBlinkTransmitterThreat(true, 8f, 2, 1, false) == BlinkTransmitterThreatAction.EmergencyAbortToDark,
                   "Check52.Emergency", "At or inside 12 nmi, abort regardless of identity or pending handoff");
        }

        private static void Check53_BlinkClusterZeroGc()
        {
            int sink = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                float angle = i % 16;
                if (CounterArmMath.IsArmIndependentlyTargetingSite(angle, 2f)) sink++;
                if (CounterArmMath.IsBlinkPairSaturatedByDualArms(true, i + 1, 0f, angle, true, i + 2, angle, 0f))
                    sink++;
                sink += (int)CounterArmMath.EvaluateBlinkTransmitterThreat(
                    (i & 1) != 0, i % 25, i + 1, i, (i & 2) != 0);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(alloc == 0 && sink > 0, "Check53.ZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void Check54_C2AttackMathAndCaps()
        {
            const EcmCapabilities cap = EcmCapabilities.C2Attack;
            const AirborneEaMode radar = AirborneEaMode.RadarEa, hybrid = AirborneEaMode.Hybrid, c2 = AirborneEaMode.C2Attack;
            Assert(C2AttackMath.GetRadarEaPowerMultiplier(radar) == 1 &&
                C2AttackMath.GetRadarEaPowerMultiplier(hybrid) == .65f && C2AttackMath.GetRadarEaPowerMultiplier(c2) == 0 &&
                C2AttackMath.GetC2AttackModeMultiplier(radar) == 0 && C2AttackMath.GetC2AttackModeMultiplier(hybrid) == .65f &&
                C2AttackMath.GetC2AttackModeMultiplier(c2) == 1, "C2.Modes", "Radar, hybrid and C2 shares");
            Assert(C2AttackMath.GetCommsJamMultiplier(cap, c2, 1, true) == 2.2f &&
                C2AttackMath.GetCommsJamMultiplier(cap, hybrid, 1, true) == 1.4f &&
                C2AttackMath.GetCommsJamMultiplier(cap, radar, 1, true) == 1 &&
                C2AttackMath.GetCommsJamMultiplier(cap, c2, 1, false) == 1.35f &&
                C2AttackMath.GetCommsJamMultiplier(cap, hybrid, 1, false) == 1.15f &&
                C2AttackMath.GetCommsJamMultiplier(cap, radar, 1, false) == 1 &&
                C2AttackMath.GetCommsJamMultiplier(0, c2, 1, true) == 1, "C2.Comms", "Capability and band gating");
            Assert(C2AttackMath.ClassifyDisruption(.34f) == C2DisruptionLevel.None &&
                C2AttackMath.ClassifyDisruption(.35f) == C2DisruptionLevel.Light &&
                C2AttackMath.ClassifyDisruption(.74f) == C2DisruptionLevel.Light &&
                C2AttackMath.ClassifyDisruption(.75f) == C2DisruptionLevel.Heavy &&
                C2AttackMath.ClassifyDisruption(1.19f) == C2DisruptionLevel.Heavy &&
                C2AttackMath.ClassifyDisruption(1.20f) == C2DisruptionLevel.Severe, "C2.Levels", "Inclusive thresholds");
            float sat = C2AttackMath.ClampVictimC2Load(5, true);
            Assert(C2AttackMath.ComputeOrientDelayMultiplier(5) == 2.5f &&
                C2AttackMath.ComputeAcquisitionMultiplier(5, false) == 1.85f &&
                C2AttackMath.ComputeAcquisitionMultiplier(5, true) == 1.15f &&
                C2AttackMath.ComputeDegradedOrientLimit(1, C2DisruptionLevel.Severe) == 1 &&
                C2AttackMath.ComputeDegradedOrientLimit(5, C2DisruptionLevel.Severe) == 3 &&
                sat == .74f && C2AttackMath.ClassifyDisruption(sat) == C2DisruptionLevel.Light, "C2.Caps", "Saturation bounds");
            static float Load(DatalinkJamTier tier, float peak = 35, float gain = 12) =>
                C2AttackMath.ComputeJammerC2Contribution(peak, gain, 1, 1, 1, 1, 1, 1, 75f * 1.852f,
                    C2AttackMath.ComputeVictimResilience(tier, 2, 1));
            const DatalinkJamTier tactical = DatalinkJamTier.Tier2_FhssTactical;
            Assert(Load(DatalinkJamTier.Tier3_LegacyNarrowband) > Load(tactical) &&
                Load(tactical) > Load(DatalinkJamTier.Tier1_DirectionalLpi) &&
                Load(tactical, 10, 8) < Load(tactical) && Load(tactical, 0) == 0, "C2.Order", "75 nm and face power ordering");
            Assert(C2AttackMath.ComputeCounterArmC2DelaySec(.34f) == 0 && C2AttackMath.ComputeCounterArmC2DelaySec(5) == 8 &&
                C2AttackMath.ComputeAiLaunchThrottleSec(C2DisruptionLevel.Heavy) == 20 &&
                C2AttackMath.ComputeAiLaunchThrottleSec(C2DisruptionLevel.Severe) == 45 &&
                C2AttackMath.ComputeRaiseAlertDeferralSec(4) == 15, "C2.Delay", "Bounded mission timers");
        }

        private static void Check55_ConformalSectorWrapAndProfiles()
        {
            Assert(C2AttackMath.ComputeRelativeAzimuthDeg(0, 2, 0, 3) == 0 &&
                C2AttackMath.ComputeRelativeAzimuthDeg(0, 1, 1, 0) == 90 &&
                C2AttackMath.ComputeRelativeAzimuthDeg(0, 1, -1, 0) == -90 &&
                Math.Abs(C2AttackMath.ComputeRelativeAzimuthDeg(0, 1, 0, -1)) == 180 &&
                C2AttackMath.ComputeRelativeAzimuthDeg(1, 0, 0, -1) == 90, "C2.Azimuth", "Body-relative bearings");
            foreach (float end in new[] { 210f, -150f })
                Assert(C2AttackMath.IsAngleInSector(-175, 150, end) && C2AttackMath.IsAngleInSector(180, 150, end) &&
                    C2AttackMath.IsAngleInSector(175, 150, end) && !C2AttackMath.IsAngleInSector(0, 150, end),
                    "C2.Wrap", $"Tail ending at {end}");
            Assert(C2AttackMath.IsAngleInSector(-90, -150, -30) && C2AttackMath.IsAngleInSector(90, 30, 150) &&
                !C2AttackMath.IsAngleInSector(-90, 30, 150), "C2.Cheeks", "Separate port and starboard sectors");
            Assert(EwTableDatabase.ReceiverProfile("AircraftRWR", "EA-37B") == ReceiverTier.Wideband &&
                EwTableDatabase.ReceiverProfile("ESM", "CompassCall") == ReceiverTier.Wideband &&
                EwTableDatabase.IsKnownC2AttackPlatformName("usaf_ea37b") &&
                !EwTableDatabase.IsKnownC2AttackPlatformName("usn_ea18g") &&
                EwTableDatabase.GetEcmProfile("EC-37", false).DefaultEaMode == AirborneEaMode.C2Attack &&
                !EwTableDatabase.GetEcmProfile("EC-37", true).IsC2AttackCapable, "C2.Platform", "Fallbacks and receiver aliases");
        }

        private static void Check56_C2AttackMathZeroGc()
        {
            static float Sample(int i)
            {
                float angle = C2AttackMath.ComputeRelativeAzimuthDeg(1, 2, i, -2);
                float load = C2AttackMath.ComputeJammerC2Contribution(35, 12, 1, 1, 1, 1, 1,
                    C2AttackMath.IsAngleInSector(angle, 30, 150) ? 1 : .1f, 100,
                    C2AttackMath.ComputeVictimResilience(DatalinkJamTier.Tier2_FhssTactical, i % 5, 1));
                return C2AttackMath.ComputeAcquisitionMultiplier(load, true) + C2AttackMath.ComputeOrientDelayMultiplier(load) +
                    C2AttackMath.ComputeDegradedOrientLimit(4, C2AttackMath.ClassifyDisruption(load));
            }
            float sink = Sample(0);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20000; i++) sink += Sample(i);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(bytes == 0 && sink > 0, "C2.ZeroGC", $"allocated={bytes} bytes");
        }

        private static void Check57_ExternalEwProfileParserAndBridge()
        {
            static EwExternalLoadSummary Parse(string text, bool allow = false) =>
                EwExternalProfileParser.ParseAndApply(new[] { new EwExternalIniSource("Example", "ew_profiles.ini", text) }, allow);
            string ini = @"[ECM:port]
CopyFrom=AN/ALQ-249
PowerSource=AirborneInternalGen
Capabilities=C2Attack
DefaultEaMode=C2Attack
ArrayGroup=CompassCallBL3
SectorDeg=-150,-30 ; port
[ecm:starboard]
CopyFrom=port
SectorDeg=30,150
[ECM:nose]
CopyFrom=port
SectorDeg=-30,30
[ECM:tail]
CopyFrom=port
SectorDeg=150,-150
[ESM:usaf_ea37b_bl3_esm]
Tier=Wideband # passive
[Airframe:usaf_ea37b]
BusClass=HeavyApuBus
Capabilities=C2Attack
DefaultEaMode=C2Attack";
            var ok = Parse(ini);
            Assert(ok.EcmCount == 4 && ok.AirframeCount == 1 && ok.EsmCount == 1 && ok.Warnings.Count == 0 &&
                EwTableDatabase.ReceiverProfile("usaf_ea37b_bl3_esm") == ReceiverTier.Wideband &&
                EwTableDatabase.TryGetAirframeProfile("USAF_EA37B", out var frame) && frame.BusClass == AirframeEwBusClass.HeavyApuBus,
                "C2.External", "Four faces and platform data");
            foreach (string face in new[] { "port", "starboard", "nose", "tail" })
                Assert(EwCapabilityBridge.TryGetEcmProfile(face, out var p) && p.ArrayGroup == "CompassCallBL3" &&
                    p.HasBodySector && p.IsC2AttackCapable && p.Architecture == EcmArchitecture.MultiBeamAESA &&
                    p.DefaultEaMode == AirborneEaMode.C2Attack, "C2.Inheritance", face);
            var bad = Parse(@"[ECM:bad]
SimultaneousBands=20
C2PowerScale=99
DefaultCoverRangeNm=-1
DefaultEaMode=C2Attack
SectorDeg=0,361
[ECM:missing]
CopyFrom=no_such_id");
            Assert(bad.ClampedCount == 4 && bad.Warnings.Count >= 6 &&
                EwTableDatabase.TryGetRawEcmProfile("bad", out var bounded) && bounded.C2PowerScale == 1.5f &&
                bounded.SimultaneousBands == 4 && bounded.DefaultCoverRangeNm == 0 &&
                bounded.DefaultEaMode == AirborneEaMode.RadarEa && !bounded.HasBodySector, "C2.Validation", "Invalid fields and references");
            const string replace = "[ECM:AN/ALQ-249]\nArchitecture=Spot\n[ESM:AircraftRWR]\nTier=Analog";
            Assert(Parse(replace).BlockedOverrideCount == 2 &&
                EwTableDatabase.GetEcmProfile("AN/ALQ-249", false).Architecture == EcmArchitecture.MultiBeamAESA &&
                EwTableDatabase.ReceiverProfile("AircraftRWR") == ReceiverTier.EarlyDigital, "C2.Protected", "Built-in keys preserved");
            Assert(Parse(replace, true).BlockedOverrideCount == 0 &&
                EwTableDatabase.GetEcmProfile("AN/ALQ-249", false).Architecture == EcmArchitecture.Spot &&
                EwTableDatabase.ReceiverProfile("AircraftRWR") == ReceiverTier.Analog, "C2.Override", "Explicit replacement");
            var port = EwTableDatabase.GetEcmProfile("port", false);
            EwCapabilityBridge.RegisterAirframeProfile("bridge_frame", new AirframeEwProfile(AirframeEwBusClass.HeavyApuBus,
                EcmCapabilities.C2Attack, AirborneEaMode.Hybrid));
            Assert(EwCapabilityBridge.RegisterEcmProfile("bridge", port) &&
                !EwCapabilityBridge.RegisterEcmProfile("AN/ALQ-249", port) &&
                EwCapabilityBridge.RegisterEsmReceiverTier("bridge_rx", "wideband") &&
                !EwCapabilityBridge.RegisterEsmReceiverTier("bad_rx", "bogus") &&
                EwCapabilityBridge.HasC2AttackCapability(null, "bridge_frame") &&
                !EwCapabilityBridge.SetUnitEaMode(1, AirborneEaMode.C2Attack), "C2.Bridge", "Registration and detached delegates");
            EwTableDatabase.ResetExternalEntries();
            EwCapabilityBridge.Reapply();
            Assert(EwCapabilityBridge.HasC2AttackCapability("bridge") &&
                EwTableDatabase.ReceiverProfile("bridge_rx") == ReceiverTier.Wideband &&
                !EwCapabilityBridge.TryGetEcmProfile("tail", out _) &&
                EwTableDatabase.GetEcmProfile("AN/ALQ-249", false).Architecture == EcmArchitecture.MultiBeamAESA,
                "C2.Reload", "Restore built-ins, discard INI and replay API");
        }

        private static void CheckExternalRadarEccmOverrides()
        {
            static EwExternalLoadSummary Parse(string text, bool allow = false) =>
                EwExternalProfileParser.ParseAndApply(new[] { new EwExternalIniSource("ModA", "ew_profiles.ini", text) }, allow);

            EwTableDatabase.ResetExternalEntries();
            try
            {
                string ini = @"[RADAR:Custom_LPI_X]
Tier=LPI
[radar:Custom_AESA_Search]
Tier=AESA
Is3D=true
VerticalBeamWidthDeg=4.5
JamResistance=0.80
[RADAR:Custom_APG81_Copy]
CopyFrom=AN/APG-81
[RADAR:Custom_APG81_2D]
CopyFrom=AN/APG-81
Is3D=false
[RADAR:Custom_2D_To_3D]
CopyFrom=Custom_APG81_2D
Is3D=true
Tier=PESA";
                var ok = Parse(ini);
                Assert(ok.RadarCount == 5 && ok.Warnings.Count == 0 && ok.ToString().Contains("radars 5"),
                    "RadarExt.Load", ok.ToString());

                var lpi = EwTableDatabase.GetRadarProfile("Custom_LPI_X", 0f, false);
                Assert(lpi.Tier == RadarEccmTier.LPI && lpi.Is3DPencilBeam &&
                    Math.Abs(lpi.VerticalBeamWidthDeg - 3.0f) < 0.01f &&
                    Math.Abs(lpi.BaselineEsmPowerMult - 0.42f) < 0.01f,
                    "RadarExt.LpiDefaults", $"tier={lpi.Tier}, 3D={lpi.Is3DPencilBeam}, vbw={lpi.VerticalBeamWidthDeg}, esm={lpi.BaselineEsmPowerMult}");

                var aesa = EwTableDatabase.GetRadarProfile("Custom_AESA_Search", 0f, false);
                Assert(aesa.Tier == RadarEccmTier.AESA && aesa.Is3DPencilBeam &&
                    Math.Abs(aesa.VerticalBeamWidthDeg - 4.5f) < 0.01f &&
                    Math.Abs(aesa.BaseJamResistance - 0.80f) < 0.01f,
                    "RadarExt.CustomFields", $"tier={aesa.Tier}, vbw={aesa.VerticalBeamWidthDeg}, jr={aesa.BaseJamResistance}");

                var copy = EwTableDatabase.GetRadarProfile("Custom_APG81_Copy", 0f, false);
                Assert(copy.Tier == RadarEccmTier.LPI && copy.Is3DPencilBeam &&
                    Math.Abs(copy.VerticalBeamWidthDeg - 2.5f) < 0.01f,
                    "RadarExt.CopyFrom", $"tier={copy.Tier}, 3D={copy.Is3DPencilBeam}, vbw={copy.VerticalBeamWidthDeg}");

                var flipped2D = EwTableDatabase.GetRadarProfile("Custom_APG81_2D", 0f, false);
                Assert(flipped2D.Tier == RadarEccmTier.LPI && !flipped2D.Is3DPencilBeam &&
                    Math.Abs(flipped2D.VerticalBeamWidthDeg - 30.0f) < 0.01f,
                    "RadarExt.Flip2DResetsVbw", $"3D={flipped2D.Is3DPencilBeam}, vbw={flipped2D.VerticalBeamWidthDeg}");

                var flipped3D = EwTableDatabase.GetRadarProfile("Custom_2D_To_3D", 0f, false);
                Assert(flipped3D.Tier == RadarEccmTier.PESA && flipped3D.Is3DPencilBeam &&
                    Math.Abs(flipped3D.VerticalBeamWidthDeg - 3.5f) < 0.01f,
                    "RadarExt.Flip3DResetsVbw", $"tier={flipped3D.Tier}, 3D={flipped3D.Is3DPencilBeam}, vbw={flipped3D.VerticalBeamWidthDeg}");

                // Clamping & validation
                var bad = Parse(@"[RADAR:Clamped_High]
Tier=AESA
VerticalBeamWidthDeg=180
JamResistance=1.0
[RADAR:Clamped_Low]
Tier=Monopulse
VerticalBeamWidthDeg=0.01
JamResistance=-0.2
Is3D=notabool
[RADAR:Missing_Tier]
Is3D=true
[RADAR:Bad_Tier]
Tier=Quantum
[RADAR:Bad_Copy]
CopyFrom=no_such_radar");
                var high = EwTableDatabase.GetRadarProfile("Clamped_High", 0f, false);
                var low = EwTableDatabase.GetRadarProfile("Clamped_Low", 0f, false);
                Assert(bad.RadarCount == 2 && bad.ClampedCount == 4 && bad.Warnings.Count >= 8 &&
                    Math.Abs(high.VerticalBeamWidthDeg - 90.0f) < 0.01f &&
                    Math.Abs(high.BaseJamResistance - 0.95f) < 0.01f &&
                    Math.Abs(low.VerticalBeamWidthDeg - 0.5f) < 0.01f &&
                    Math.Abs(low.BaseJamResistance - 0.25f) < 0.01f &&
                    !EwCapabilityBridge.TryGetRadarEccmTier("Missing_Tier", out _) &&
                    !EwCapabilityBridge.TryGetRadarEccmTier("Bad_Tier", out _) &&
                    !EwCapabilityBridge.TryGetRadarEccmTier("Bad_Copy", out _),
                    "RadarExt.ClampAndValidate", $"radars={bad.RadarCount}, clamped={bad.ClampedCount}, warns={bad.Warnings.Count}, highJr={high.BaseJamResistance}");

                // Built-in override protection
                const string replaceBuiltIn = "[RADAR:AN/APG-81]\nTier=LegacyMechanical\nIs3D=false";
                var blocked = Parse(replaceBuiltIn, allow: false);
                Assert(blocked.BlockedOverrideCount == 1 && blocked.RadarCount == 0 &&
                    EwTableDatabase.GetRadarProfile("AN/APG-81", 0f, false).Tier == RadarEccmTier.LPI,
                    "RadarExt.Protected", "Built-in AN/APG-81 preserved when allowOverrides=false");

                var allowed = Parse(replaceBuiltIn, allow: true);
                Assert(allowed.BlockedOverrideCount == 0 && allowed.RadarCount == 1 &&
                    EwTableDatabase.GetRadarProfile("AN/APG-81", 0f, false).Tier == RadarEccmTier.LegacyMechanical,
                    "RadarExt.Override", "Built-in AN/APG-81 replaced when allowOverrides=true");

                // C# capability bridge registration & reload persistence
                Assert(EwCapabilityBridge.RegisterRadarProfile("Bridge_LPI", RadarEccmTier.LPI, true, 2.0f, 1.5f) &&
                    !EwCapabilityBridge.RegisterRadarProfile("AN/APG-81", RadarEccmTier.Monopulse, allowOverride: false) &&
                    !EwCapabilityBridge.RegisterRadarProfile("", RadarEccmTier.LPI) &&
                    !EwCapabilityBridge.RegisterRadarProfile("Bad_Enum", (RadarEccmTier)999) &&
                    EwCapabilityBridge.TryGetRadarEccmTier("Bridge_LPI", out var bridgeTier) &&
                    bridgeTier == RadarEccmTier.LPI,
                    "RadarExt.Bridge", "Bridge registration, protection, and query");

                var bridgeProf = EwTableDatabase.GetRadarProfile("Bridge_LPI", 0f, false);
                Assert(Math.Abs(bridgeProf.BaseJamResistance - 0.95f) < 0.01f &&
                    Math.Abs(bridgeProf.VerticalBeamWidthDeg - 2.0f) < 0.01f,
                    "RadarExt.BridgeClamp", $"jr={bridgeProf.BaseJamResistance}, vbw={bridgeProf.VerticalBeamWidthDeg}");

                EwTableDatabase.ResetExternalEntries();
                EwCapabilityBridge.Reapply();
                Assert(EwCapabilityBridge.TryGetRadarEccmTier("Bridge_LPI", out var reappliedTier) &&
                    reappliedTier == RadarEccmTier.LPI &&
                    !EwCapabilityBridge.TryGetRadarEccmTier("Custom_LPI_X", out _) &&
                    EwTableDatabase.GetRadarProfile("AN/APG-81", 0f, false).Tier == RadarEccmTier.LPI,
                    "RadarExt.Reload", "Reset restores built-ins, drops INI entries, and reapplies bridge");

                // Template file must parse cleanly with 0 warnings even if renamed as-is
                string templatePath = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "workshop", "ew_profiles.template.ini"));
                if (System.IO.File.Exists(templatePath))
                {
                    var tpl = EwExternalProfileParser.ParseAndApply(
                        new[] { new EwExternalIniSource("Template", templatePath, System.IO.File.ReadAllText(templatePath)) }, false);
                    Assert(tpl.Warnings.Count == 0 && tpl.RadarCount == 0 && tpl.EcmCount == 0 && tpl.EsmCount == 0 && tpl.AirframeCount == 0,
                        "RadarExt.TemplateZeroWarn", tpl.ToString());
                }
            }
            finally
            {
                EwTableDatabase.ResetExternalEntries();
            }
        }

        private static void CheckAshmTerminalAuditRegression()
        {
            var pAesa = MissileEwProfile.FromTier(SeekerEccmTier.AESA_Imaging);
            var pModern = MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            // 1. ResolveRuntimeAntiJammerBonus: norm ON clamps 222->0.88 & 1.30->0.65; norm OFF preserves raw 222 (jam immune).
            float norm222 = TerminalEwMath.ResolveRuntimeAntiJammerBonus(222f, in pAesa, normalizeEnabled: true);
            float norm130 = TerminalEwMath.ResolveRuntimeAntiJammerBonus(1.30f, in pModern, normalizeEnabled: true);
            float raw222 = TerminalEwMath.ResolveRuntimeAntiJammerBonus(222f, in pAesa, normalizeEnabled: false);
            float rawNaN = TerminalEwMath.ResolveRuntimeAntiJammerBonus(float.NaN, in pAesa, normalizeEnabled: false);
            Assert(Math.Abs(norm222 - 0.88f) < 0.001f && Math.Abs(norm130 - 0.65f) < 0.001f,
                "AshmAudit.NormOnClamps", $"222->{norm222:F2}, 1.30->{norm130:F2}");
            Assert(Math.Abs(raw222 - 222f) < 0.001f && Math.Abs(rawNaN - pAesa.DefaultAntiJammerBonus) < 0.001f,
                "AshmAudit.NormOffRaw", $"raw222={raw222:F1}, rawNaN={rawNaN:F2}");
            Assert(TerminalEwMath.ComputeDeceptionPullRatePerSecond(0.65f, EcmArchitecture.MultiBeamAESA, in pAesa, raw222, 2.5f, 4.8f) == 0f &&
                   Math.Abs(TerminalEwMath.ComputeSeekerBurnThroughMeters(25000.0, 4000.0, in pAesa, raw222) - 25000f) < 0.1f,
                "AshmAudit.Raw222JamImmune", "Normalization OFF allows explicit >1.0 test immunity");

            // 2. Active deception paused while in passive HOJ or ARM/dual-mode ARM; resumes on active burn-through.
            Assert(!TerminalEwMath.ShouldEvaluateActiveDeception(true, false) &&
                   !TerminalEwMath.ShouldEvaluateActiveDeception(false, true) &&
                   !TerminalEwMath.ShouldEvaluateActiveDeception(true, true) &&
                   TerminalEwMath.ShouldEvaluateActiveDeception(false, false),
                "AshmAudit.PassiveHojPausesRgpo", "Active deception disabled while ARM or in passive HOJ");

            // 3. Mixed-hash side selection & dispersed wide-miss offsets (no alternating twin-rail Y-split).
            int posCount = 0;
            int negCount = 0;
            int alternations = 0;
            float prevSign = 0f;
            float minMiss = float.MaxValue;
            float maxMiss = float.MinValue;
            for (int uid = 100; uid < 164; uid++)
            {
                float s = TerminalEwMath.ComputeWideMissSideSign(uid);
                if (s > 0f) posCount++; else negCount++;
                if (prevSign != 0f && s != prevSign) alternations++;
                prevSign = s;

                float m = TerminalEwMath.ComputeWideMissOffsetMeters(in pAesa, EcmArchitecture.MultiBeamAESA, false, 15f, uid);
                if (m < minMiss) minMiss = m;
                if (m > maxMiss) maxMiss = m;
                Assert(m >= 215f && m <= 440f, "AshmAudit.SurfaceMissBounds", $"uid={uid} m={m:F1}");

                float mAir = TerminalEwMath.ComputeWideMissOffsetMeters(in pModern, EcmArchitecture.Deceptive, true, 25f, uid);
                Assert(mAir >= 25f * 2.5f + 65f && mAir <= 320f, "AshmAudit.AirMissBounds", $"uid={uid} mAir={mAir:F1}");
            }
            Assert(posCount >= 20 && negCount >= 20 && alternations < 55 && (maxMiss - minMiss) > 40f,
                "AshmAudit.WideMissDispersion", $"pos={posCount}, neg={negCount}, alt={alternations}, range={minMiss:F0}..{maxMiss:F0}m");

            // 4. Slow surface HOJ bearing drift & gradual wide-miss ramp outside 2.2 nmi.
            Assert(TerminalEwMath.ComputeHojWanderFrequencyRadPerSec(false) == 0.18f &&
                   TerminalEwMath.ComputeHojWanderFrequencyRadPerSec(true) == 0.95f &&
                   TerminalEwMath.ComputeWideMissRampDurationSeconds(3.5f) == 3.2f &&
                   TerminalEwMath.ComputeWideMissRampDurationSeconds(1.8f) == 1.4f,
                "AshmAudit.HojAndRampTuning", "Slow surface HOJ drift and range-scaled ramp");

            // 5. Salvo saturation scaling for 16, 64, and 256 simultaneous missiles & RJZ-XXX_DECM MultiBeamAESA (6 ch).
            var rjzDecm = EwTableDatabase.GetEcmProfile("RJZ-XXX_DECM", true);
            int rjzCap = AirborneAnd3DEwMath.ComputeDecmChannelCapacity(rjzDecm.Architecture, rjzDecm.SimultaneousBands);
            Assert(rjzDecm.Architecture == EcmArchitecture.MultiBeamAESA && rjzDecm.SimultaneousBands == 3 && rjzCap == 6,
                "AshmAudit.RjzDecmTier", $"arch={rjzDecm.Architecture}, bands={rjzDecm.SimultaneousBands}, cap={rjzCap}");

            float sat16 = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(16, rjzCap);
            float sat64 = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(64, rjzCap);
            float sat256 = AirborneAnd3DEwMath.ComputeDecmSalvoSaturationFactor(256, rjzCap);
            Assert(Math.Abs(sat16 - 0.375f) < 0.001f && sat64 < sat16 && sat256 < 0.025f && sat256 < sat64,
                "AshmAudit.SalvoSaturation256", $"16->{sat16:F3}, 64->{sat64:F3}, 256->{sat256:F4}");

            // 6. Zero-GC hot-path verification (10,000 iterations).
            for (int i = 0; i < 64; i++)
            {
                _ = TerminalEwMath.ResolveRuntimeAntiJammerBonus(0.75f, in pAesa, true);
                _ = TerminalEwMath.ShouldEvaluateActiveDeception(false, false);
                _ = TerminalEwMath.ComputeWideMissSideSign(i);
                _ = TerminalEwMath.ComputeWideMissOffsetMeters(in pAesa, EcmArchitecture.MultiBeamAESA, false, 15f, i);
                _ = TerminalEwMath.ComputeHojWanderFrequencyRadPerSec(false);
                _ = TerminalEwMath.ComputeWideMissRampDurationSeconds(3.0f);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            double sink = 0.0;
            for (int i = 0; i < 10000; i++)
            {
                sink += TerminalEwMath.ResolveRuntimeAntiJammerBonus(0.75f, in pAesa, true);
                if (TerminalEwMath.ShouldEvaluateActiveDeception(false, false))
                    sink += TerminalEwMath.ComputeWideMissSideSign(i);
                sink += TerminalEwMath.ComputeWideMissOffsetMeters(in pAesa, EcmArchitecture.MultiBeamAESA, false, 15f, i);
                sink += TerminalEwMath.ComputeHojWanderFrequencyRadPerSec(false);
                sink += TerminalEwMath.ComputeWideMissRampDurationSeconds(3.0f);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(alloc == 0 && sink != 0.0, "AshmAudit.ZeroGc10k", $"allocated={alloc} bytes");
        }

        private static void CheckSeekerJamNoiseCacheAndReceiverProfileZeroGc()
        {
            var cache = new SeekerJamNoiseCache(initialCapacity: 512, ttlSec: 0.15, maxEntries: 4096);
            cache.Store(101, 202, 10.00, 3, 2, 11, 7, 0, 0.45f, false, true, true, 1.25, 0.75);

            // Exact hit within TTL
            Assert(cache.TryGet(101, 202, 10.14, 3, 2, 11, 7, 0, 0.45f, false, true, true, out double sup, out double ssj)
                   && sup == 1.25 && ssj == 0.75,
                "SeekerJamCache.HitWithinTtl", "Exact hit inside 0.15 s TTL");

            // Miss at TTL boundary & clock rewind
            Assert(!cache.TryGet(101, 202, 10.15, 3, 2, 11, 7, 0, 0.45f, false, true, true, out _, out _),
                "SeekerJamCache.TtlExpiry", "Miss at >= 0.15 s");
            Assert(!cache.TryGet(101, 202, 9.99, 3, 2, 11, 7, 0, 0.45f, false, true, true, out _, out _),
                "SeekerJamCache.ClockRewind", "Miss on backwards clock rewind");

            // Miss on every invalidation key
            Assert(!cache.TryGet(101, 203, 10.05, 3, 2, 11, 7, 0, 0.45f, false, true, true, out _, out _), "SeekerJamCache.TargetUid", "Target change");
            Assert(!cache.TryGet(101, 202, 10.05, 4, 2, 11, 7, 0, 0.45f, false, true, true, out _, out _), "SeekerJamCache.Freq", "Freq change");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 3, 11, 7, 0, 0.45f, false, true, true, out _, out _), "SeekerJamCache.AtkCount", "Attacking jammer count");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 12, 7, 0, 0.45f, false, true, true, out _, out _), "SeekerJamCache.ActCount", "Active jammer count");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 11, 8, 0, 0.45f, false, true, true, out _, out _), "SeekerJamCache.StateVer", "JammerStateVersion");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 11, 7, 9, 0.45f, false, true, true, out _, out _), "SeekerJamCache.IgnoreOwner", "IgnoreOwnerUid");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 11, 7, 0, 0.46f, false, true, true, out _, out _), "SeekerJamCache.JamRes", "EffJamResistance");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 11, 7, 0, 0.45f, true, true, true, out _, out _), "SeekerJamCache.IgnoreSup", "IgnoreSupportJammers");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 11, 7, 0, 0.45f, false, false, true, out _, out _), "SeekerJamCache.HasSsj", "HasSelfScreeningTarget");
            Assert(!cache.TryGet(101, 202, 10.05, 3, 2, 11, 7, 0, 0.45f, false, true, false, out _, out _), "SeekerJamCache.Combined", "UseCombinedJammers");

            // RemoveUnit clears both highKey (missile) and lowKey (target)
            cache.Store(300, 101, 10.00, 3, 2, 11, 7, 0, 0.45f, false, true, true, 2.0, 1.0);
            cache.RemoveUnit(101);
            Assert(cache.Count == 0, "SeekerJamCache.RemoveUnitBoth", $"count={cache.Count}");

            // Overflow cap clears cleanly
            cache.Store(1, 2, 10.00, 3, 2, 11, 7, 0, 0.45f, false, true, true, 1.0, 1.0);
            cache.Clear();
            Assert(cache.Count == 0, "SeekerJamCache.Clear", $"count={cache.Count}");

            // 0 B GC stress across 300 missile x target pairs & 500 wave cycles
            for (int m = 1; m <= 30; m++)
                for (int t = 1001; t <= 1010; t++)
                    cache.Store(m, t, 1.0, 3, 2, 11, 1, 0, 0.5f, false, true, true, 1.0, 0.5);
            for (int m = 1; m <= 30; m++)
                cache.RemoveUnit(m);

            long beforeCache = GC.GetAllocatedBytesForCurrentThread();
            double cacheSink = 0.0;
            for (int cycle = 0; cycle < 500; cycle++)
            {
                int m = (cycle % 30) + 1;
                int t = 1001 + (cycle % 10);
                cache.Store(m, t, cycle * 0.01, 3, 2, 11, 1, 0, 0.5f, false, true, true, 1.2, 0.3);
                if (cache.TryGet(m, t, cycle * 0.01 + 0.05, 3, 2, 11, 1, 0, 0.5f, false, true, true, out double s1, out double s2))
                    cacheSink += s1 + s2;
                if (cycle % 25 == 24)
                    cache.RemoveUnit(m);
            }
            long cacheAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeCache;
            Assert(cacheAlloc == 0 && cacheSink > 0.0, "SeekerJamCache.ZeroGc500Cycles", $"allocated={cacheAlloc} bytes");

            // Sweep full esm_system_profiles.csv and assert memoized ReceiverProfile is 0 B GC.
            using (var stream = typeof(Program).Assembly.GetManifestResourceStream("DynamicEwMod.Data.esm_system_profiles.csv"))
            {
                Assert(stream != null, "ReceiverProfile.CsvStream", "Missing embedded esm_system_profiles.csv");
                using var reader = new System.IO.StreamReader(stream);
                reader.ReadLine();
                int swept = 0;
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string[] parts = line.Split(',');
                    string raw = parts[0].Trim();
                    ReceiverTier expected = Enum.Parse<ReceiverTier>(parts[1].Trim());
                    ReceiverTier actual = raw.StartsWith("@", StringComparison.Ordinal)
                        ? EwTableDatabase.ReceiverProfile("USAircraftESM", raw.Substring(1))
                        : EwTableDatabase.ReceiverProfile(raw, "test_platform");
                    Assert(actual == expected, "ReceiverProfile.CsvSweep", $"{raw}: got {actual}, expected {expected}");
                    swept++;
                }
                Assert(swept > 20, "ReceiverProfile.CsvSweepCount", $"swept={swept}");
            }

            // Generic platform fallbacks + warm up cache
            _ = EwTableDatabase.ReceiverProfile("USAircraftESM", "usn_fa-18e");
            _ = EwTableDatabase.ReceiverProfile("AircraftRWR", "plan_j-16");
            _ = EwTableDatabase.ReceiverProfile("ESM", "usn_cg_bunker_hill");
            long beforeRx = GC.GetAllocatedBytesForCurrentThread();
            int rxSink = 0;
            for (int i = 0; i < 5000; i++)
            {
                rxSink += (int)EwTableDatabase.ReceiverProfile("USAircraftESM", "usn_fa-18e");
                rxSink += (int)EwTableDatabase.ReceiverProfile("AircraftRWR", "plan_j-16");
                rxSink += (int)EwTableDatabase.ReceiverProfile("ESM", "usn_cg_bunker_hill");
            }
            long rxAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeRx;
            Assert(rxAlloc == 0 && rxSink >= 0, "ReceiverProfile.ZeroGc5k", $"allocated={rxAlloc} bytes");
        }
    }
}
