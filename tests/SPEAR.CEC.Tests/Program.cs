using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using SeaPower;
using SPEAR.CEC;

namespace CecMod.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void TestRelayReach()
        {
            const float nm = 27.559496f;
            static float Reach(DatalinkStandard s, float factor = 1) =>
                CecRelayMath.Reach(s, true, 25 * 27.559496f, factor, true, 150 * 27.559496f) / 27.559496f;
            CecConfig.ResetForTests();
            var common = CecDataTables.Platforms["usn_cvn_nimitz"].Datalinks &
                CecDataTables.Platforms["usn_cg_ticonderoga"].Datalinks;
            Assert(common == (DatalinkStandard.Link16 | DatalinkStandard.Link11), "CEC-03 profiles");
            foreach (var s in new[] { DatalinkStandard.Usg2Cec, DatalinkStandard.Ttnt, DatalinkStandard.Madl,
                DatalinkStandard.Ifdl, DatalinkStandard.Link16, DatalinkStandard.Jsidls, DatalinkStandard.RuFortTvm,
                DatalinkStandard.Tks2Apd518, common })
                Assert(Math.Abs(Reach(s) - 25) < .001f, "LOS cap including mixed protocol");
            foreach (var s in new[] { DatalinkStandard.Link11, DatalinkStandard.Hn900, DatalinkStandard.RuNavalTactical })
            {
                Assert(Math.Abs(Reach(s) - 250) < .001f && Math.Abs(Reach(s, .5f) - 125) < .001f, "HF reach");
                Assert(Reach(s, 2f/3) > 110 && Reach(s, 1f/3) < 110, "110 nmi cutoff");
                Assert(CecRelayMath.Reach(s, false, 50 * nm, 1, false, 300 * nm) == 50 * nm, "air leg LOS");
            }
            Assert(Reach(DatalinkStandard.Link16) < 110 && Reach(DatalinkStandard.Link11) >= 110 &&
                CecDataTables.QueryDatalinkMatrix(DatalinkStandard.Link11, DatalinkStandard.Link11) ==
                InteractionTier.Tier3_TrackRelay, "CEC-03 direct fallback without a hub");
            Assert(float.IsPositiveInfinity(Reach(DatalinkStandard.SatcomUplink)) &&
                Math.Abs(Reach(DatalinkStandard.SatcomUplink, .5f) - 150) < .001f &&
                CecRelayMath.SatelliteTier == InteractionTier.Tier2_CueOnly, "cue-only SATCOM");
            try
            {
                CecConfig.ResetForTests(realisticDatalinkHorizon: false, enableOthDatalinkRelay: false);
                Assert(!CecConfig.EnableOthDatalinkRelay && float.IsPositiveInfinity(Reach(DatalinkStandard.Link16)) &&
                    Math.Abs(Reach(DatalinkStandard.Link16, .5f) - 75) < .001f, "legacy ships");
            }
            finally { CecConfig.ResetForTests(); }
        }

        private static void TestRelayTiers()
        {
            static CecRelayTier Air(string name) =>
                CecRelayMath.ClassifyRelayTierFromMetadata(true, false, false, false, CecTier.Tier2, name);
            foreach (var name in new[] { "E-2D", "A-50", "KJ-500", "BACN" })
                Assert(Air(name) == CecRelayTier.TierA_DedicatedAirGateway && CecRelayMath.GetRelayMaxConcurrentLinks(Air(name)) == 10, name);
            foreach (var name in new[] { "CG", "DDG" })
                Assert(CecRelayMath.GetRelayMaxConcurrentLinks(CecRelayMath.ClassifyRelayTierFromMetadata(
                    false, false, true, false, CecTier.Tier3, name)) == 6, name);
            Assert(CecRelayMath.GetRelayMaxConcurrentLinks(Air("F-35")) == 3 && Air("F/A-18") == CecRelayTier.TierC_HeloOrFighter &&
                CecRelayMath.ClassifyRelayTierFromMetadata(false, true, false, false, CecTier.Tier3, "SH-60") ==
                CecRelayTier.TierC_HeloOrFighter, "tier C");
            Assert(CecRelayMath.ClassifyRelayTierFromMetadata(true, false, false, true, CecTier.Tier0, "BACN") ==
                CecRelayTier.None, "tier zero");
            static float Hot() => CecRelayMath.ComputeRelayScore(.5f, Air("E-2D"), 100) +
                CecRelayMath.GetRelayMaxConcurrentLinks(Air("F-35")) +
                CecRelayMath.Reach(DatalinkStandard.Link11, true, 10, .5f, false, 1);
            Assert(Math.Abs(CecRelayMath.ComputeRelayScore(.5f, Air("BACN"), 100) - .30f) < .00001f, "score");
            Assert(CecRelayMath.Prefer(.3f, 7, .3f, 9) && !CecRelayMath.Prefer(.3f, 9, .3f, 7) &&
                CecRelayMath.Prefer(.2f, 9, .3f, 7), "lower score then lower ID");
            float sum = Hot();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) sum += Hot();
            Assert(GC.GetAllocatedBytesForCurrentThread() == start && sum > 0, "steady-state relay allocation");
        }

        private static int Main()
        {
            Console.WriteLine("=== SPEAR CEC profiles and diagnostics ===");

            Run("Relay propagation and legacy mode", TestRelayReach);
            Run("Relay tiers, score and allocation", TestRelayTiers);
            Run("ProgressiveRoles", TestProgressiveRoles);
            Run("ProgressivePairLimits", TestProgressivePairLimits);
            Run("ProgressiveRangeAndEw", TestProgressiveRangeAndEw);
            Run("SharedTrackDelayAndRecovery", TestSharedTrackDelayAndRecovery);
            Run("SharedTrackAllocation", TestSharedTrackAllocation);
            Run("EquipmentStatePrecedence", TestEquipmentStatePrecedence);
            Run("EquipmentMissingAndDuplicateEntries", TestEquipmentMissingAndDuplicateEntries);
            Run("EquipmentRecoveryWhileOff", TestEquipmentRecoveryWhileOff);
            Run("ReachEstimateLabels", TestReachEstimateLabels);
            Run("BasicParsingAndSourceTags", TestBasicParsingAndSourceTags);
            Run("DirectoryScanAndPriorityOrder", TestDirectoryScanAndPriorityOrder);
            Run("BuiltInProtectionAndOverrideToggle", TestBuiltInProtectionAndOverrideToggle);
            Run("CopyFromBuiltInAndChainedInheritance", TestCopyFromBuiltInAndChainedInheritance);
            Run("CopyFromCycleAndMissingTargetGuards", TestCopyFromCycleAndMissingTargetGuards);
            Run("DoctrinalSanityClampingRadars", TestDoctrinalSanityClampingRadars);
            Run("DoctrinalSanityClampingPlatforms", TestDoctrinalSanityClampingPlatforms);
            Run("DoctrinalSanityClampingMissiles", TestDoctrinalSanityClampingMissiles);
            Run("BomCommentsQuotesAliasesAndTypoTolerance", TestBomCommentsQuotesAliasesAndTypoTolerance);
            Run("P2027KeyNormalization", TestP2027KeyNormalization);
            Run("EnableExternalProfilesDisabled", TestEnableExternalProfilesDisabled);
            Run("HyphenatedFilenameAndIniExtensionFallback", TestHyphenatedFilenameAndIniExtensionFallback);
            Run("LegacyTemplateAndBuilderEnumAliases", TestLegacyTemplateAndBuilderEnumAliases);
            Run("MidEraAndModernShipTierAudit", TestMidEraAndModernShipTierAudit);
            Run("VanillaPlatformDatalinkAccuracy", TestVanillaPlatformDatalinkAccuracy);
            Run("RadarRoleAltitudeAndHandoffPriority", TestRadarRoleAltitudeAndHandoffPriority);
            Run("AegisTimeShareKinematicsAndScheduling", TestAegisTimeShareKinematicsAndScheduling);
            Run("AegisRadarCatalogFullSweep", TestAegisRadarCatalogFullSweep);
            Run("AegisTransientLossHoldPolicy", TestAegisTransientLossHoldPolicy);
            Run("AegisWaitReasonClassificationAndLabels", TestAegisWaitReasonClassificationAndLabels);
            Run("LookupFastPathPerformance", TestLookupFastPathPerformance);

            Console.WriteLine();
            Console.WriteLine($"Results: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestProgressiveRoles()
        {
            var unknown = default(CecAvailability);
            Assert(!unknown.Known && unknown.Factor == 1 && unknown.Delay == 0, "no air search");
            for (int i = 0; i <= 3; i++)
            {
                var tier = (CecTier)i;
                Assert(unknown.Role(tier) == (CecRole)i, "unknown preserves profile");
                Assert(new CecAvailability(3, 3).Role(tier) == (CecRole)i, "full recovery");
                Assert(new CecAvailability(0, 3).Role(tier) == CecRole.Offline, "zero intact");
            }
            var partial = new CecAvailability(501, 1000);
            Assert(partial.Delay == 4 && partial.Role(CecTier.Tier1) == CecRole.Tier2, "unrounded ratio");
            Assert(partial.Role(CecTier.Tier2) == CecRole.Tier3, "drop to tier three");
            Assert(partial.Role(CecTier.Tier3) == CecRole.ReceiveOnly, "tier three floor");
            Assert(partial.Role(CecTier.Tier0) == CecRole.Offline, "tier zero stays offline");
            foreach (var a in new[] { new CecAvailability(1, 2), new CecAvailability(1, 100) })
                Assert(a.Delay == 12 && a.Role(CecTier.Tier1) == CecRole.ReceiveOnly, "half or less");
        }

        private static void TestProgressivePairLimits()
        {
            var half = new CecAvailability(1, 2);
            var partial = new CecAvailability(2, 3);
            Assert(!half.CanSend(CecTier.Tier1) && !partial.CanSend(CecTier.Tier3), "receive only cannot relay");
            Assert(half.Limit(InteractionTier.SatcomGlobal, CecTier.Tier1) == InteractionTier.Tier3_TrackRelay, "receive only receives");
            Assert(partial.Limit(InteractionTier.Tier1_FullCec, CecTier.Tier1) == InteractionTier.Tier2_MidcourseRescue, "tier cap");
            Assert(partial.Limit(InteractionTier.Tier2_CueOnly, CecTier.Tier1) == InteractionTier.Tier2_CueOnly, "no upgrade");
            Assert(partial.Limit(InteractionTier.Incompatible, CecTier.Tier1) == InteractionTier.Incompatible, "no new links");
        }

        private static void TestProgressiveRangeAndEw()
        {
            Assert(CecAvailability.Range(80, 100, .5f) == 40, "finite range");
            Assert(CecAvailability.Range(float.PositiveInfinity, 100, .75f) == 75, "unlimited fallback");
            Assert(float.IsPositiveInfinity(CecAvailability.Range(float.PositiveInfinity, 100, 1)), "restore unlimited");
            Assert(new CecAvailability(1, 2).PeerLoad(.5f) == 1, "half resistance");
            Assert(default(CecAvailability).PeerLoad(.5f) == .5f, "unknown resistance");
            Assert(float.IsFinite(new CecAvailability(0, 3).PeerLoad(0)), "no division by zero");
        }

        private static void TestSharedTrackDelayAndRecovery()
        {
            CecModuleSimulation.Reset();
            bool Read(double t, bool seen, int delay) => CecModuleSimulation.Refresh(1, 2, 3, seen, t, delay);
            Assert(!Read(10, true, 4) && !Read(13.999, true, 4) && Read(14, true, 4), "four seconds");
            Assert(!CecModuleSimulation.Refresh(2, 1, 3, true, 14, 4), "direction isolated");
            Assert(!CecModuleSimulation.Refresh(1, 2, 4, true, 14, 4), "target isolated");
            CecModuleSimulation.InvalidateTracks(5);
            Assert(Read(14, true, 4), "unrelated transition preserves the track");

            // Held tracks stay visible across band transitions and repairs (4 -> 12 -> 4).
            Assert(Read(14, true, 12), "worsening band preserves already-held track");
            Assert(Read(14, true, 4), "repair band preserves already-held track");

            // Held track at delay 0 stays visible when damaged to delay 4.
            Assert(CecModuleSimulation.Refresh(10, 20, 30, true, 14, 0), "healthy track held");
            Assert(CecModuleSimulation.Refresh(10, 20, 30, true, 14, 4), "damage 0->4 preserves held track");

            // Outgoing-only invalidation clears outgoing (rx=1, tx=2) without dropping incoming (rx=2, tx=other).
            Assert(CecModuleSimulation.Refresh(2, 99, 3, true, 14, 0), "incoming to 2 held");
            CecModuleSimulation.InvalidateOutgoingTracks(2);
            Assert(!Read(14, true, 4), "outgoing block clears outgoing track");
            Assert(CecModuleSimulation.Refresh(2, 99, 3, true, 14, 4), "outgoing block preserves incoming track");
            Assert(Read(18, true, 4), "reacquire after outgoing block");

            // InvalidateTracks(sender) (Offline) restarts 4 s delay; delayed loss waits 4 s.
            CecModuleSimulation.InvalidateTracks(2);
            Assert(!Read(18, true, 4) && Read(22, true, 4), "offline restarts delay");
            Assert(Read(23, false, 4) && !Read(27, false, 4), "delayed loss");

            // New acquisition at delay 12 waits 12 s; repair to delay 4 while waiting with >=4 s elapsed completes immediately.
            Assert(!Read(28, true, 12) && !Read(39.99, true, 12) && Read(40, true, 12), "twelve seconds");
            Assert(Read(40, false, 0) == false, "immediate clear at delay 0");
            Assert(!Read(41, true, 12) && !Read(45, true, 12) && Read(45, true, 4), "repair speeds up pending acquisition");
            Assert(Read(46, false, 4), "loss at delay 4 stays visible until deadline");
            Assert(!Read(50, false, 4) && Read(50, true, 0), "loss clears after 4s and delay 0 recovers immediately");

            // Worsening while waiting extends deadline (4 -> 12).
            Assert(!Read(51, false, 0), "clear before 4->12 test");
            Assert(!Read(52, true, 4) && !Read(56, true, 12) && !Read(63.99, true, 12) && Read(64, true, 12), "worsening extends pending acquisition");

            // Clock reset clears state.
            Assert(!Read(1, true, 4), "clock reset");
        }

        private static void TestSharedTrackAllocation()
        {
            CecModuleSimulation.Reset();
            CecModuleSimulation.Refresh(1, 2, 3, true, 0, 4);
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++)
            {
                var a = new CecAvailability(2, 3);
                int delay = (i & 1) == 0 ? a.Delay : 0;
                CecModuleSimulation.Refresh(1, 2, i + 1, a.CanSend(CecTier.Tier1), i, delay);
            }
            Assert(GC.GetAllocatedBytesForCurrentThread() == start, "steady state allocations");
        }

        private static void Run(string name, Action test)
        {
            CecConfig.ResetForTests(enableExternalProfiles: true, allowExternalOverrides: false);
            CecExternalProfileLoader.ResetForTests(markLoaded: false);
            try
            {
                test();
                _passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"  [FAIL] {name}: {ex.Message}");
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        private static void AssertEqual<T>(T expected, T actual, string label)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{label}: expected '{expected}', got '{actual}'");
        }

        private static void TestEquipmentStatePrecedence()
        {
            AssertEqual(CecEquipmentStatus.State.On, CecEquipmentStatus.Classify(true, false, false), "active");
            AssertEqual(CecEquipmentStatus.State.Off, CecEquipmentStatus.Classify(false, false, false), "off");
            AssertEqual(CecEquipmentStatus.State.Inoperable, CecEquipmentStatus.Classify(true, true, false), "stale on");
            AssertEqual(CecEquipmentStatus.State.Destroyed, CecEquipmentStatus.Classify(true, true, true), "destroyed");
            AssertEqual(CecEquipmentStatus.State.Destroyed, CecEquipmentStatus.Classify(false, false, true), "destroyed only");
        }

        private static void TestEquipmentMissingAndDuplicateEntries()
        {
            var status = new CecEquipmentStatus();
            AssertEqual("Sensor state unknown", status.Summary(), "absent list");
            status.Unknown++;
            AssertEqual("Sensor state unknown", status.Summary(), "only missing entries");
            status.Add(CecEquipmentStatus.State.On);
            status.Add(CecEquipmentStatus.State.On);
            status.Add(CecEquipmentStatus.State.Off);
            status.Add(CecEquipmentStatus.State.Inoperable);
            status.Add(CecEquipmentStatus.State.Destroyed);
            AssertEqual(5, status.Known, "entries counted independently");
            AssertEqual(2, status.On, "both active entries retained");
            Assert(status.Summary().Contains("1 unknown"), "missing entry disclosed");
            AssertEqual(1, status.Inoperable, "inoperable count");
            AssertEqual(1, status.Destroyed, "destroyed count");
        }

        private static void TestEquipmentRecoveryWhileOff()
        {
            var before = new CecEquipmentStatus();
            before.Add(CecEquipmentStatus.Classify(false, true, false));
            var after = new CecEquipmentStatus();
            after.Add(CecEquipmentStatus.Classify(false, false, false));
            AssertEqual(1, before.Inoperable, "before repair");
            AssertEqual(0, after.Inoperable, "no stale failure");
            AssertEqual(1, after.Off, "repair does not imply on");
            AssertEqual(0, after.On, "inactive");
        }

        private static void TestReachEstimateLabels()
        {
            AssertEqual("Unknown", CecEquipmentStatus.ReachLabel(0f), "no data");
            Assert(CecEquipmentStatus.ReachLabel(12f).Contains("Fallback estimate"), "estimated value");
            Assert(CecEquipmentStatus.ReachLabel(float.PositiveInfinity).Contains("Fallback assumption"), "model assumption");
        }

        private static void TestBasicParsingAndSourceTags()
        {
            string ini = @"
[Platform:custom_ddg_x]
DisplayName = Future Destroyer X
CecTier = Tier1
Datalinks = Usg2Cec, Link16
SarhIllumFamily = UsNatoXBandCw
IsGateway = true

[Radar:AN/SPY-99X]
DisplayName = SPY-99X AESA
CecTier = Tier1
Datalinks = Usg2Cec, Link16
IsMfr = true

[Missile:custom_sam_1]
DisplayName = Custom SAM-1
CecTier = Tier1
GuidanceFamily = ARH
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("MyCustomMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(0, summary.Warnings.Count, "Warnings");
            AssertEqual(1, summary.PlatformCount, "PlatformCount");
            AssertEqual(1, summary.RadarCount, "RadarCount");
            AssertEqual(1, summary.MissileCount, "MissileCount");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("custom_ddg_x", out var p), "Platform found");
            AssertEqual("Future Destroyer X", p.DisplayName, "Platform DisplayName");
            AssertEqual(CecTier.Tier1, p.CecTier, "Platform Tier");
            AssertEqual(DatalinkStandard.Usg2Cec | DatalinkStandard.Link16, p.Datalinks, "Platform Datalinks");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, p.SarhIllumFamily, "Platform SARH");
            AssertEqual(true, p.IsGateway, "Platform IsGateway");

            var pSrc = CecExternalProfileLoader.GetPlatformProfileSource("CUSTOM_DDG_X");
            AssertEqual(ProfileSourceKind.External, pSrc.Kind, "Platform source kind");
            AssertEqual("External: MyCustomMod", pSrc.DisplayTag, "Platform source tag");

            var builtInSrc = CecExternalProfileLoader.GetPlatformProfileSource("usn_ddg_burke_f2a_079");
            AssertEqual(ProfileSourceKind.BuiltIn, builtInSrc.Kind, "Built-in source kind");
            AssertEqual("Built-in", builtInSrc.DisplayTag, "Built-in source tag");

            var defaultSrc = CecExternalProfileLoader.GetPlatformProfileSource("totally_unknown_ship_123");
            AssertEqual(ProfileSourceKind.DefaultTier3, defaultSrc.Kind, "Default source kind");
            AssertEqual("Default Tier 3", defaultSrc.DisplayTag, "Default source tag");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("AN/SPY-99X", out var r), "Radar found");
            AssertEqual(true, r.IsMfr, "Radar IsMfr");
            AssertEqual(false, r.IsAwacs, "Radar IsAwacs");
            AssertEqual("External: MyCustomMod", CecExternalProfileLoader.GetRadarProfileSource("AN/SPY-99X").DisplayTag, "Radar source tag");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("custom_sam_1", out var m), "Missile found");
            AssertEqual(GuidanceFamily.ARH, m.GuidanceFamily, "Missile GuidanceFamily");
            AssertEqual(true, m.AllowLaunchOnRemote, "Missile smart default LOR");
            AssertEqual(true, m.AllowMidCourseHandoff, "Missile smart default Handoff");
            AssertEqual("External: MyCustomMod", CecExternalProfileLoader.GetMissileProfileSource("custom_sam_1").DisplayTag, "Missile source tag");
        }

        private static void TestDirectoryScanAndPriorityOrder()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "CecModTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                string modHigh = Path.Combine(tempRoot, "ModHigh");
                string modLow = Path.Combine(tempRoot, "ModLow");
                Directory.CreateDirectory(Path.Combine(modHigh, "cec"));
                Directory.CreateDirectory(Path.Combine(modLow, "cec"));

                // ModLow (lower priority, index 1) defines shared_ddg as Tier2 and low_only as Tier2
                File.WriteAllText(Path.Combine(modLow, "cec_profiles.ini"), @"
[Platform:shared_ddg]
CecTier = Tier2
Datalinks = Link16

[Platform:low_only]
CecTier = Tier2
Datalinks = Link16
", Encoding.UTF8);

                // ModLow/cec/a.ini and z.ini verify alphabetical precedence within same mod
                File.WriteAllText(Path.Combine(modLow, "cec", "a_base.ini"), @"
[Platform:intra_mod_order]
CecTier = Tier3
Datalinks = Link11
", Encoding.UTF8);
                File.WriteAllText(Path.Combine(modLow, "cec", "z_override.ini"), @"
[Platform:intra_mod_order]
CecTier = Tier2
Datalinks = Link16
", Encoding.UTF8);

                // ModHigh (higher priority, index 0) overrides shared_ddg to Tier1 and copies from ModLow's low_only
                File.WriteAllText(Path.Combine(modHigh, "cec_profiles.ini"), @"
[Platform:shared_ddg]
CecTier = Tier1
Datalinks = Usg2Cec, Link16

[Platform:cross_mod_child]
CopyFrom = low_only
IsGateway = true
", Encoding.UTF8);

                // Pass directories highest-priority-first (index 0 = ModHigh, index 1 = ModLow) + duplicate of ModHigh at bottom
                var dirs = new[]
                {
                    new ExternalModDirectory("HighPriorityMod", modHigh),
                    new ExternalModDirectory("LowPriorityMod", modLow),
                    new ExternalModDirectory("DuplicateHighShouldKeepTopSlot", modHigh)
                };

                var summary = CecExternalProfileLoader.LoadFromDirectories(dirs, allowExternalOverrides: false);
                AssertEqual(0, summary.Warnings.Count, "Warnings");
                AssertEqual(4, summary.LoadedFileCount, "LoadedFileCount");
                AssertEqual(2, summary.ScannedModCount, "Deduplicated ScannedModCount");

                Assert(CecExternalProfileLoader.TryGetPlatformProfile("shared_ddg", out var shared), "shared_ddg found");
                AssertEqual(CecTier.Tier1, shared.CecTier, "High priority mod wins");
                AssertEqual("External: HighPriorityMod", CecExternalProfileLoader.GetPlatformProfileSource("shared_ddg").DisplayTag, "High priority source");

                Assert(CecExternalProfileLoader.TryGetPlatformProfile("intra_mod_order", out var intra), "intra_mod_order found");
                AssertEqual(CecTier.Tier2, intra.CecTier, "z_override.ini beats a_base.ini");

                Assert(CecExternalProfileLoader.TryGetPlatformProfile("cross_mod_child", out var child), "cross_mod_child found");
                AssertEqual(CecTier.Tier2, child.CecTier, "Cross-mod CopyFrom inherited Tier2");
                AssertEqual(DatalinkStandard.Link16, child.Datalinks, "Cross-mod CopyFrom inherited Link16");
                AssertEqual(true, child.IsGateway, "Cross-mod child override IsGateway");
            }
            finally
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static void TestBuiltInProtectionAndOverrideToggle()
        {
            string ini = @"
[Platform:usn_ddg_burke_f2a_079]
CecTier = Tier3
Datalinks = Link11

[Radar:eu_SPY-1D(V)]
CecTier = Tier3

[Missile:usn_rim-174a]
CecTier = Tier3

[Platform:child_of_burke]
CopyFrom = usn_ddg_burke_f2a_079
";

            // 1. Default AllowExternalOverrides=false protects all built-ins
            var blocked = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("RogueMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(3, blocked.BlockedOverrideCount, "BlockedOverrideCount");
            AssertEqual(0, blocked.AppliedOverrideCount, "AppliedOverrideCount");
            Assert(CecExternalProfileLoader.TryGetPlatformProfile("usn_ddg_burke_f2a_079", out var burke), "Burke exists");
            AssertEqual(CecTier.Tier1, burke.CecTier, "Built-in Burke protected as Tier1");
            AssertEqual("Built-in", CecExternalProfileLoader.GetPlatformProfileSource("usn_ddg_burke_f2a_079").DisplayTag, "Built-in source");

            // Child copying from Burke must inherit the genuine built-in Tier1, NOT the blocked Tier3 override
            Assert(CecExternalProfileLoader.TryGetPlatformProfile("child_of_burke", out var child), "child_of_burke found");
            AssertEqual(CecTier.Tier1, child.CecTier, "Child inherits genuine built-in Tier1");

            // 2. AllowExternalOverrides=true allows overrides explicitly
            var allowed = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("OverrideMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: true);

            AssertEqual(0, allowed.BlockedOverrideCount, "BlockedOverrideCount when allowed");
            AssertEqual(3, allowed.AppliedOverrideCount, "AppliedOverrideCount when allowed");
            Assert(CecExternalProfileLoader.TryGetPlatformProfile("usn_ddg_burke_f2a_079", out var burkeOverridden), "Overridden Burke exists");
            AssertEqual(CecTier.Tier3, burkeOverridden.CecTier, "Overridden Burke is Tier3");
            AssertEqual("External: OverrideMod (Override)", CecExternalProfileLoader.GetPlatformProfileSource("usn_ddg_burke_f2a_079").DisplayTag, "Override source tag");
        }

        private static void TestCopyFromBuiltInAndChainedInheritance()
        {
            string ini = @"
; Forward reference: C -> B -> A -> built-in Burke
[Platform:chain_c]
CopyFrom = chain_b
DisplayName = Chain C

[Platform:chain_b]
CopyFrom = chain_a
IsGateway = true

[Platform:chain_a]
CopyFrom = usn_ddg_burke_f2a_079

[Radar:custom_spy_clone]
CopyFrom = eu_SPY-1D(V)
DisplayName = Custom SPY Clone

[Missile:custom_sm6_clone]
CopyFrom = usn_rim-174a
DisplayName = Custom SM-6 Clone
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("ChainMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(0, summary.Warnings.Count, "Warnings");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("chain_c", out var c), "chain_c resolved");
            AssertEqual("Chain C", c.DisplayName, "chain_c DisplayName");
            AssertEqual(CecTier.Tier1, c.CecTier, "chain_c Tier1 from built-in");
            AssertEqual(true, c.IsGateway, "chain_c IsGateway from chain_b");
            Assert((c.Datalinks & DatalinkStandard.Usg2Cec) != 0, "chain_c Usg2Cec from built-in");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("chain_a", out var a), "chain_a resolved");
            AssertEqual("chain_a", a.DisplayName, "Default DisplayName uses own ID, not copied parent display name");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("custom_spy_clone", out var r), "custom_spy_clone resolved");
            AssertEqual(CecTier.Tier1, r.CecTier, "custom_spy_clone Tier1");
            AssertEqual(true, r.IsMfr, "custom_spy_clone IsMfr");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("custom_sm6_clone", out var m), "custom_sm6_clone resolved");
            AssertEqual(CecTier.Tier1, m.CecTier, "custom_sm6_clone Tier1");
            AssertEqual(GuidanceFamily.ARH, m.GuidanceFamily, "custom_sm6_clone ARH");
            AssertEqual(true, m.AllowLaunchOnRemote, "custom_sm6_clone LOR");
        }

        private static void TestCopyFromCycleAndMissingTargetGuards()
        {
            string ini = @"
[Platform:self_cycle]
CopyFrom = self_cycle

[Platform:cycle_a]
CopyFrom = cycle_b

[Platform:cycle_b]
CopyFrom = cycle_a

[Radar:r_x]
CopyFrom = r_y
[Radar:r_y]
CopyFrom = r_z
[Radar:r_z]
CopyFrom = r_x

[Missile:missing_parent_child]
CopyFrom = totally_nonexistent_missile_id

[Missile:grandchild_of_missing]
CopyFrom = missing_parent_child

[Platform:valid_survivor]
CecTier = Tier2
Datalinks = Link16
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("BrokenMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            Assert(summary.Warnings.Count >= 6, $"Expected >=6 warnings, got {summary.Warnings.Count}");
            Assert(!CecExternalProfileLoader.TryGetPlatformProfile("self_cycle", out _), "self_cycle skipped");
            Assert(!CecExternalProfileLoader.TryGetPlatformProfile("cycle_a", out _), "cycle_a skipped");
            Assert(!CecExternalProfileLoader.TryGetPlatformProfile("cycle_b", out _), "cycle_b skipped");
            Assert(!CecExternalProfileLoader.TryGetRadarProfile("r_x", out _), "3-cycle radar skipped");
            Assert(!CecExternalProfileLoader.TryGetMissileProfile("missing_parent_child", out _), "missing parent skipped");
            Assert(!CecExternalProfileLoader.TryGetMissileProfile("grandchild_of_missing", out _), "grandchild of missing skipped");

            // Valid entry in same file must still load!
            Assert(CecExternalProfileLoader.TryGetPlatformProfile("valid_survivor", out var ok), "valid_survivor loaded");
            AssertEqual(CecTier.Tier2, ok.CecTier, "valid_survivor Tier2");
        }

        private static void TestDoctrinalSanityClampingRadars()
        {
            string ini = @"
[Radar:bad_awacs_cw]
CecTier = Tier1
Datalinks = Usg2Cec, Link16
IsAwacs = true
IsPureCwIlluminator = true
SarhIllumFamily = UsNatoXBandCw

[Radar:bad_synth]
CecTier = Tier1
Datalinks = Link16
IsSyntheticDatalink = true
IsAwacs = true
IsPureCwIlluminator = true
SarhIllumFamily = UsNatoXBandCw

[Radar:bad_cw_mfr]
CecTier = Tier2
Datalinks = Link16
IsPureCwIlluminator = true
IsMfr = true
SarhIllumFamily = UsNatoXBandCw

[Radar:bad_tier0_dl]
CecTier = Tier0
Datalinks = Link16
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("ClampMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            Assert(summary.ClampedCount >= 7, $"Expected >=7 clamps, got {summary.ClampedCount}");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("bad_awacs_cw", out var awacs), "awacs loaded");
            AssertEqual(true, awacs.IsAwacs, "AWACS remains true");
            AssertEqual(false, awacs.IsPureCwIlluminator, "AWACS CW clamped false");
            AssertEqual(SarhIllumFamily.None, awacs.SarhIllumFamily, "AWACS SARH clamped None");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("bad_synth", out var synth), "synth loaded");
            AssertEqual(true, synth.IsSyntheticDatalink, "Synth remains true");
            AssertEqual(false, synth.IsAwacs, "Synth AWACS clamped false");
            AssertEqual(false, synth.IsPureCwIlluminator, "Synth CW clamped false");
            AssertEqual(SarhIllumFamily.None, synth.SarhIllumFamily, "Synth SARH clamped None");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("bad_cw_mfr", out var cw), "cw loaded");
            AssertEqual(true, cw.IsPureCwIlluminator, "CW remains true");
            AssertEqual(false, cw.IsMfr, "CW MFR clamped false");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("bad_tier0_dl", out var t0), "t0 loaded");
            AssertEqual(DatalinkStandard.None, t0.Datalinks, "Tier0 datalinks clamped None");
        }

        private static void TestDoctrinalSanityClampingPlatforms()
        {
            string ini = @"
[Platform:bad_t0_plat]
CecTier = Tier0
Datalinks = Link16
IsGateway = true

[Platform:bad_t3_gw]
CecTier = Tier3
Datalinks = Link11
IsGateway = true
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("ClampMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(3, summary.ClampedCount, "Platform clamp count");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("bad_t0_plat", out var t0), "t0 plat loaded");
            AssertEqual(DatalinkStandard.None, t0.Datalinks, "T0 datalinks clamped None");
            AssertEqual(false, t0.IsGateway, "T0 gateway clamped false");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("bad_t3_gw", out var t3), "t3 plat loaded");
            AssertEqual(false, t3.IsGateway, "T3 gateway clamped false");
        }

        private static void TestDoctrinalSanityClampingMissiles()
        {
            string ini = @"
[Missile:bad_t0_msl]
CecTier = Tier0
GuidanceFamily = IR
AllowLaunchOnRemote = true
AllowMidCourseHandoff = true

[Missile:bad_t3_msl]
CecTier = Tier3
GuidanceFamily = ARH
AllowLaunchOnRemote = true
AllowMidCourseHandoff = true

[Missile:bad_t2_lor]
CecTier = Tier2
GuidanceFamily = ARH
AllowLaunchOnRemote = true
AllowMidCourseHandoff = true

[Missile:bad_t1_sarh_lor]
CecTier = Tier1
GuidanceFamily = SARH
AllowLaunchOnRemote = true
RequiredSarhFamily = UsNatoXBandCw

[Missile:bad_arh_with_sarh_fam]
CecTier = Tier1
GuidanceFamily = ARH
RequiredSarhFamily = UsNatoXBandCw
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("ClampMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(7, summary.ClampedCount, "Missile clamp count");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("bad_t0_msl", out var t0), "t0 msl");
            AssertEqual(false, t0.AllowLaunchOnRemote, "T0 LOR clamped");
            AssertEqual(false, t0.AllowMidCourseHandoff, "T0 Handoff clamped");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("bad_t3_msl", out var t3), "t3 msl");
            AssertEqual(false, t3.AllowLaunchOnRemote, "T3 LOR clamped");
            AssertEqual(false, t3.AllowMidCourseHandoff, "T3 Handoff clamped");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("bad_t2_lor", out var t2), "t2 msl");
            AssertEqual(false, t2.AllowLaunchOnRemote, "T2 LOR clamped");
            AssertEqual(true, t2.AllowMidCourseHandoff, "T2 Handoff allowed");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("bad_t1_sarh_lor", out var sarh), "t1 sarh");
            AssertEqual(false, sarh.AllowLaunchOnRemote, "SARH blind LOR clamped");
            AssertEqual(true, sarh.AllowMidCourseHandoff, "SARH handoff allowed");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, sarh.RequiredSarhFamily, "SARH family preserved");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("bad_arh_with_sarh_fam", out var arh), "arh");
            AssertEqual(SarhIllumFamily.None, arh.RequiredSarhFamily, "ARH RequiredSarhFamily clamped None");
        }

        private static void TestBomCommentsQuotesAliasesAndTypoTolerance()
        {
            string ini = "\uFEFF" + @"
; semicolon comment
# hash comment
// double-slash comment

[Platform:bom_ship] ; trailing header comment
Name = ""Destroyer #1 // Block II ; Quoted"" ; inline comment after quote
tier = 1 # inline hash
datalink = CEC | Link-16 + SATCOM // inline slash
sarh_family = XBandCw
gateway = yes
unknown_typo_key = foo

[Radar:AN/SPY-77/X]
cec_tier = T2
datalinks = MIDS
mfr = 1

[Missile:alias_msl]
tier = Tier 1
guidance = ActiveRadar
lor = on
handoff = true

[MalformedSectionWithoutBracket
BadKey = 1

[Platform:after_malformed]
MissingEqualsLine
CecTier = Tier2
Datalinks = Link16
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("TypoMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            // Warnings should be emitted for unknown_typo_key, MalformedSectionWithoutBracket, MissingEqualsLine
            AssertEqual(3, summary.Warnings.Count, "Expected exactly 3 typo/malformed warnings");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("bom_ship", out var p), "bom_ship loaded despite BOM");
            AssertEqual("Destroyer #1 // Block II ; Quoted", p.DisplayName, "Quoted special chars preserved");
            AssertEqual(CecTier.Tier1, p.CecTier, "Tier alias 1");
            AssertEqual(DatalinkStandard.Usg2Cec | DatalinkStandard.Link16 | DatalinkStandard.SatcomUplink, p.Datalinks, "Datalink aliases");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, p.SarhIllumFamily, "SARH alias");
            AssertEqual(true, p.IsGateway, "Bool alias yes");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("AN/SPY-77/X", out var r), "Single-slash radar ID preserved");
            AssertEqual(CecTier.Tier2, r.CecTier, "T2 alias");
            AssertEqual(DatalinkStandard.Link16, r.Datalinks, "MIDS alias");
            AssertEqual(true, r.IsMfr, "Bool alias 1");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("alias_msl", out var m), "alias_msl loaded");
            AssertEqual(GuidanceFamily.ARH, m.GuidanceFamily, "ActiveRadar alias");
            AssertEqual(true, m.AllowLaunchOnRemote, "LOR alias on");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("after_malformed", out var after), "Survivor after malformed section loaded");
            AssertEqual(CecTier.Tier2, after.CecTier, "after_malformed Tier2");
        }

        private static void TestP2027KeyNormalization()
        {
            string ini = @"
[Radar:Custom_AESA (P2027)]
CecTier = Tier1
Datalinks = Usg2Cec
IsMfr = true
";

            CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("P2027Mod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            string norm = CecExternalProfileLoader.NormalizeKey("Custom_AESA (P2027)");
            AssertEqual("Custom_AESA", norm, "NormalizeKey");
            Assert(CecExternalProfileLoader.TryGetRadarProfile(norm, out var r), "Normalized lookup finds P2027 external radar");
            AssertEqual(CecTier.Tier1, r.CecTier, "Normalized radar Tier1");
            AssertEqual("External: P2027Mod", CecExternalProfileLoader.GetRadarProfileSource("Custom_AESA (P2027)").DisplayTag, "Source lookup normalizes P2027");
        }

        private static void TestEnableExternalProfilesDisabled()
        {
            CecConfig.ResetForTests(enableExternalProfiles: false, allowExternalOverrides: false);

            string ini = @"
[Platform:disabled_test_ship]
CecTier = Tier1
Datalinks = Usg2Cec
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("DisabledMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(false, summary.Enabled, "Enabled flag false");
            AssertEqual(0, summary.PlatformCount, "0 platforms loaded when disabled");
            Assert(!CecExternalProfileLoader.TryGetPlatformProfile("disabled_test_ship", out _), "External profile not loaded when disabled");
            AssertEqual("Default Tier 3", CecExternalProfileLoader.GetPlatformProfileSource("disabled_test_ship").DisplayTag, "Falls back to Default Tier 3");
            Assert(CecExternalProfileLoader.TryGetPlatformProfile("usn_ddg_burke_f2a_079", out var burke), "Built-in still works when external disabled");
            AssertEqual(CecTier.Tier1, burke.CecTier, "Built-in Tier1 intact");
        }

        private static void TestHyphenatedFilenameAndIniExtensionFallback()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "SpearCecHyphenTests_" + Guid.NewGuid().ToString("N"));
            try
            {
                string modDir = Path.Combine(tempRoot, "ModHyphen");
                Directory.CreateDirectory(modDir);

                File.WriteAllText(Path.Combine(modDir, "cec-profiles.ini"), @"
[Missile:custom_mid_era_sam.ini]
DisplayName = Custom Mid Era SAM
CecTier = Tier2
GuidanceFamily = SARH
RequiredSarhFamily = UsNatoXBandCw
AllowMidCourseHandoff = true

[Platform:custom_mid_era_ffg.ini]
DisplayName = Custom Mid Era FFG
CecTier = Tier2
Datalinks = Link16, Link11
");

                var summary = CecExternalProfileLoader.LoadFromDirectories(
                    new[] { new ExternalModDirectory("ModHyphen", modDir) },
                    allowExternalOverrides: false);

                AssertEqual(1, summary.LoadedFileCount, "Hyphenated cec-profiles.ini loaded");
                AssertEqual(1, summary.MissileCount, "Missile parsed from cec-profiles.ini");
                AssertEqual(1, summary.PlatformCount, "Platform parsed from cec-profiles.ini");
                Assert(summary.Warnings.Any(w => w.Contains("cec-profiles.ini")), "Expected filename rename warning");
                Assert(summary.Warnings.Any(w => w.Contains("Stripped '.ini'")), "Expected .ini stripping warning");

                Assert(CecExternalProfileLoader.TryGetMissileProfile("custom_mid_era_sam", out var m), "Missile lookup without .ini");
                AssertEqual(CecTier.Tier2, m.CecTier, "Missile Tier2");
                AssertEqual(GuidanceFamily.SARH, m.GuidanceFamily, "Missile SARH");
                AssertEqual(SarhIllumFamily.UsNatoXBandCw, m.RequiredSarhFamily, "Missile RequiredSarhFamily");
                AssertEqual(true, m.AllowMidCourseHandoff, "Missile Handoff");
                AssertEqual("External: ModHyphen", CecExternalProfileLoader.GetMissileProfileSource("custom_mid_era_sam").DisplayTag, "Missile source");

                Assert(CecExternalProfileLoader.TryGetPlatformProfile("custom_mid_era_ffg", out var p), "Platform lookup without .ini");
                AssertEqual(CecTier.Tier2, p.CecTier, "Platform Tier2");
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        private static void TestLegacyTemplateAndBuilderEnumAliases()
        {
            string ini = @"
[Platform:alias_euro_ship]
CecTier = Tier1
Datalinks = PaamsC2, PlanJsidls, FortPoliment
SarhIllumFamily = EuroIcwi

[Radar:ALIAS_BUK_CW]
CecTier = Tier2
Datalinks = FortPoliment
SarhIllumFamily = RuBukCw
IsPureCwIlluminator = true

[Missile:alias_arm_passive]
CecTier = Tier1
GuidanceFamily = Passive
AllowLaunchOnRemote = true

[Missile:alias_plan_tvm]
CecTier = Tier2
GuidanceFamily = TVM
RequiredSarhFamily = PlanTvm

[Missile:alias_plan_shtil]
CecTier = Tier2
GuidanceFamily = SARH
RequiredSarhFamily = PlanShtilCw

[Missile:alias_aspide]
CecTier = Tier2
GuidanceFamily = SARH
RequiredSarhFamily = AspideCw

[Missile:alias_skybow]
CecTier = Tier2
GuidanceFamily = SARH
RequiredSarhFamily = TaiwanSkyBow
";

            var summary = CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("AliasMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            AssertEqual(0, summary.Warnings.Count, $"Legacy template/builder aliases should parse with 0 warnings, got: {string.Join(" | ", summary.Warnings)}");

            Assert(CecExternalProfileLoader.TryGetPlatformProfile("alias_euro_ship", out var plat), "alias_euro_ship loaded");
            Assert((plat.Datalinks & DatalinkStandard.Link16) != 0, "PaamsC2 -> Link16");
            Assert((plat.Datalinks & DatalinkStandard.Jsidls) != 0, "PlanJsidls -> Jsidls");
            Assert((plat.Datalinks & DatalinkStandard.RuFortTvm) != 0, "FortPoliment -> RuFortTvm");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, plat.SarhIllumFamily, "EuroIcwi -> UsNatoXBandCw");

            Assert(CecExternalProfileLoader.TryGetRadarProfile("ALIAS_BUK_CW", out var rad), "ALIAS_BUK_CW loaded");
            AssertEqual(SarhIllumFamily.RuShtilCw, rad.SarhIllumFamily, "RuBukCw -> RuShtilCw");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("alias_arm_passive", out var arm), "alias_arm_passive loaded");
            AssertEqual(GuidanceFamily.ARM, arm.GuidanceFamily, "Passive -> ARM");
            AssertEqual(true, arm.AllowLaunchOnRemote, "ARM Tier1 LOR allowed");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("alias_plan_tvm", out var tvm), "alias_plan_tvm loaded");
            AssertEqual(SarhIllumFamily.PlanHhq9, tvm.RequiredSarhFamily, "PlanTvm -> PlanHhq9");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("alias_plan_shtil", out var shtil), "alias_plan_shtil loaded");
            AssertEqual(SarhIllumFamily.PlanHhq16, shtil.RequiredSarhFamily, "PlanShtilCw -> PlanHhq16");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("alias_aspide", out var aspide), "alias_aspide loaded");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, aspide.RequiredSarhFamily, "AspideCw -> UsNatoXBandCw");

            Assert(CecExternalProfileLoader.TryGetMissileProfile("alias_skybow", out var skybow), "alias_skybow loaded");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, skybow.RequiredSarhFamily, "TaiwanSkyBow -> UsNatoXBandCw");
        }

        private static void TestMidEraAndModernShipTierAudit()
        {
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["rnn_ffg_van_heemskerck"].CecTier, "Jacob van Heemskerck -> Tier3");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["rnn_ffg_karel"].CecTier, "Karel Doorman baseline -> Tier3");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["rnn_ffg_karel_mlu"].CecTier, "Karel Doorman MLU -> Tier2");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["ran_ddg_perth_91"].CecTier, "Perth 91 -> Tier3");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["usn_cv_forrestal_75_mfd"].CecTier, "Forrestal 75 -> Tier3");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["usn_cvn_nimitz_mfd"].CecTier, "Nimitz MFD -> Tier2");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["jmsdf_kongo_1991"].CecTier, "Kongo 1991 -> Tier2");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["jmsdf_chokai_1991"].CecTier, "Chokai 1991 -> Tier2");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["rn_ff_type23"].CecTier, "Type 23 LIFEX -> Tier2");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["ran_lhd_canberra"].CecTier, "Canberra LHD -> Tier2");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["ko_ddh-971"].CecTier, "Gwanggaeto -> Tier2");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["ko_pkg-711"].CecTier, "Yoon Youngha -> Tier3");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["ins_F-47"].CecTier, "Shivalik -> Tier3");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["usn_ffg_oliver_hazard_perry"].CecTier, "OHP 1980s -> Tier3");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["usn_ddg_adams_late"].CecTier, "Adams -> Tier3");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["usn_dd_spruance_vls"].CecTier, "Spruance VLS -> Tier3");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["usn_ffg_oliver_hazard_perry_mlu"].CecTier, "OHP MLU -> Tier2");
            AssertEqual(CecTier.Tier1, CecDataTables.Platforms["ran_ddg_hobart"].CecTier, "Hobart AWD -> Tier1");
            AssertEqual(CecTier.Tier2, CecDataTables.Platforms["rcn_ddg_iroquois_trump"].CecTier, "Iroquois TRUMP -> Tier2");
            AssertEqual(CecTier.Tier3, CecDataTables.Platforms["rcn_ddh_iroquois_72"].CecTier, "Iroquois 72 -> Tier3");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, CecDataTables.Radars["ROC_TJ_STIR_FCR"].SarhIllumFamily, "ROC_TJ_STIR_FCR -> UsNatoXBandCw");
        }

        private static void TestVanillaPlatformDatalinkAccuracy()
        {
            // Unlisted fallback must never fabricate Link 11.
            AssertEqual(CecTier.Tier0, PlatformProfile.DefaultTier3.CecTier, "DefaultTier3 unlisted fallback -> Tier0");
            AssertEqual(DatalinkStandard.None, PlatformProfile.DefaultTier3.Datalinks, "DefaultTier3 unlisted fallback -> None");

            // Cold War fighters, non-NTDS frigates, submarines, civilians, and Iranian boats must NOT have Link 11.
            string[] noDatalinkUnits =
            {
                "usn_f-4j", "usn_f-14a", "usn_f-14b", "usn_fa-18a", "usaf_f-15c",
                "usn_ff_knox", "usn_ff_knox_72", "usn_ff_knox_84", "usn_dd_gearing_fram2",
                "usn_ssn_los_angeles", "wp_mig-23mld", "wp_mig-29a", "civ_707", "civ_ms_bulk",
                "ir_ptg_combattante_II", "usa_ah-64d", "am_tornado_ids"
            };
            foreach (string id in noDatalinkUnits)
            {
                Assert(CecDataTables.Platforms.TryGetValue(id, out var prof), $"Vanilla/Cold War platform present: {id}");
                AssertEqual(CecTier.Tier0, prof.CecTier, $"{id} -> Tier0");
                AssertEqual(DatalinkStandard.None, prof.Datalinks, $"{id} -> None");
            }

            // Historically verified NATO Link 11 vanilla units.
            string[] link11Units =
            {
                "usn_p-3c", "usn_s-3a", "rn_nimrod_mr1", "rn_nimrod_mr2",
                "rn_cvs_invincible", "rn_ddg_sheffield", "rn_ff_broadsword",
                "usn_dd_spruance", "usn_cg_ticonderoga"
            };
            foreach (string id in link11Units)
            {
                Assert(CecDataTables.Platforms.TryGetValue(id, out var prof), $"Link 11 unit present: {id}");
                Assert((prof.Datalinks & DatalinkStandard.Link11) != 0, $"{id} has Link 11");
            }

            // Historically verified Soviet tactical / OTH relay units (must be RuNavalTactical, never Link 11).
            string[] ruUnits =
            {
                "wp_tu-95rt", "wp_ka-25ts", "wp_bpk_kara", "wp_rkr_kresta1", "wp_rkr_kynda", "wp_ssgn_oscar1"
            };
            foreach (string id in ruUnits)
            {
                Assert(CecDataTables.Platforms.TryGetValue(id, out var prof), $"Soviet tactical unit present: {id}");
                Assert((prof.Datalinks & DatalinkStandard.RuNavalTactical) != 0, $"{id} has RuNavalTactical");
                Assert((prof.Datalinks & DatalinkStandard.Link11) == 0, $"{id} must not have NATO Link 11");
            }
        }

        private static void TestRadarRoleAltitudeAndHandoffPriority()
        {
            const float MetersToUnity = 0.0148809375f;

            // 1. Domain role compatibility: Surface-only radars (e.g. SPS-55) must never guide AAW,
            //    and Air-only radars (e.g. SPS-49) must never guide ASuW.
            AssertEqual(false, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Surface, Ammunition.Target.AAW), "Surface radar rejects AAW");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Air, Ammunition.Target.AAW), "Air radar accepts AAW");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.SurfaceAndAir, Ammunition.Target.AAW), "SurfaceAndAir radar accepts AAW");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Undefined, Ammunition.Target.AAW), "Undefined radar preserves AAW");

            AssertEqual(false, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Air, Ammunition.Target.ASuW), "Air radar rejects ASuW");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Surface, Ammunition.Target.ASuW), "Surface radar accepts ASuW");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.SurfaceAndAir, Ammunition.Target.ASuW), "SurfaceAndAir radar accepts ASuW");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Undefined, Ammunition.Target.ASuW), "Undefined radar preserves ASuW");

            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Surface, Ammunition.Target.UNKNOWN), "UNKNOWN target unaffected by role");
            AssertEqual(true, CecCapability.CanRadarRoleGuideTargetType(RadarParameters.Role.Air, Ammunition.Target.ASW), "ASW target unaffected by role");

            // 2. Altitude bounds (Unity world units: meters * 0.0148809375f, matching RadarParameters.cs)
            float sps55MaxAltUnity = 500f * MetersToUnity;
            float highAltUnity = 10000f * MetersToUnity;
            float lowAltUnity = 400f * MetersToUnity;
            AssertEqual(false, CecCapability.IsWithinRadarAltitudeBounds(0f, sps55MaxAltUnity, highAltUnity, highAltUnity), "SPS-55 500m ceiling rejects 10km target");
            AssertEqual(true, CecCapability.IsWithinRadarAltitudeBounds(0f, sps55MaxAltUnity, sps55MaxAltUnity, sps55MaxAltUnity), "Exact max altitude boundary allowed");
            AssertEqual(true, CecCapability.IsWithinRadarAltitudeBounds(0f, sps55MaxAltUnity, lowAltUnity, lowAltUnity), "Target below 500m ceiling allowed");

            // Vanilla sets -10f sentinel on Role.Surface non-FCR radars; 0f is also unset
            AssertEqual(true, CecCapability.IsWithinRadarAltitudeBounds(-10f, -10f, highAltUnity, highAltUnity), "Negative sentinel disables altitude bounds");
            AssertEqual(true, CecCapability.IsWithinRadarAltitudeBounds(0f, 0f, -0.001f, highAltUnity), "Zero bounds do not reject sea-skimmer or high target");

            // Positive MinAltitude checks AltitudeOverClutter; MaxAltitude checks world Y independently
            float minAltUnity = 100f * MetersToUnity;
            float maxAltUnity = 15000f * MetersToUnity;
            AssertEqual(false, CecCapability.IsWithinRadarAltitudeBounds(minAltUnity, maxAltUnity, 50f * MetersToUnity, 500f * MetersToUnity), "AltitudeOverClutter below MinAltitude rejected");
            AssertEqual(false, CecCapability.IsWithinRadarAltitudeBounds(minAltUnity, maxAltUnity, 500f * MetersToUnity, 16000f * MetersToUnity), "World Y above MaxAltitude rejected");
            AssertEqual(true, CecCapability.IsWithinRadarAltitudeBounds(minAltUnity, maxAltUnity, minAltUnity, maxAltUnity), "Exact min/max boundaries allowed");

            // 3. Handoff priority: MFR / Synthetic Datalink > AWACS > DirectedSearch / Targeting > plain Search
            int pMfr = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.DirectedSearch, isMfr: true, isSyntheticDatalink: false, isAwacs: false);
            int pMfrSearch = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.Search, isMfr: true, isSyntheticDatalink: false, isAwacs: false);
            int pSynth = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.Search, isMfr: false, isSyntheticDatalink: true, isAwacs: false);
            int pAwacs = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.Search, isMfr: false, isSyntheticDatalink: false, isAwacs: true);
            int pDirected = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.DirectedSearch, isMfr: false, isSyntheticDatalink: false, isAwacs: false);
            int pTargeting = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.Targeting, isMfr: false, isSyntheticDatalink: false, isAwacs: false);
            int pSearch = CecCapability.GetHandoffRadarPriority(SensorSystemRadar.RadarType.Search, isMfr: false, isSyntheticDatalink: false, isAwacs: false);

            Assert(pMfr == pMfrSearch && pMfr == pSynth, "MFR and synthetic datalink share top priority");
            Assert(pMfr > pAwacs, "MFR/synthetic outranks AWACS");
            Assert(pAwacs > pDirected, "AWACS outranks DirectedSearch");
            Assert(pDirected == pTargeting, "DirectedSearch and Targeting share fire-control priority");
            Assert(pDirected > pSearch, "DirectedSearch/Targeting outranks plain Search");

            // 4. Null-safety guards
            AssertEqual(false, CecCapability.RadarCanSee(null, null), "RadarCanSee(null, null) false");
            AssertEqual(false, CecCapability.CanRadarGuideWeapon(null), "CanRadarGuideWeapon(null) false");
            AssertEqual(false, CecCapability.CanRadarGuideWeapon(null, null), "CanRadarGuideWeapon(null, null) false");
            AssertEqual(false, CecCapability.CanRadarIlluminateSarh(null, null), "CanRadarIlluminateSarh(null, null) false");
            AssertEqual(true, CecCapability.CanSensorGuideAmmo(null, null), "CanSensorGuideAmmo(null, null) preserves true");

            // 5. Real DB sanity: SPY-1A is MFR, AN/APG-79(V) is not MFR, SPS-49 is not MFR
            AssertEqual(true, CecDataTables.Radars["SPY-1A"].IsMfr, "SPY-1A IsMfr");
            AssertEqual(false, CecDataTables.Radars["AN/APG-79(V)"].IsMfr, "AN/APG-79(V) IsMfr");
            AssertEqual(false, CecDataTables.Radars["SPS-49"].IsMfr, "SPS-49 IsMfr");
            AssertEqual(false, CecDataTables.Radars.ContainsKey("SPS-55"), "SPS-55 not elevated in CEC table");
        }

        private static void TestAegisTimeShareKinematicsAndScheduling()
        {
            // 1. Kinematics helpers
            Assert(Math.Abs(AegisTimeShareMath.EstimateTimeToInterceptSeconds(100f, 10f, 8f) - 10f) < 1e-4f, "TTI closing");
            Assert(Math.Abs(AegisTimeShareMath.EstimateTimeToInterceptSeconds(80f, -2f, 8f) - 10f) < 1e-4f, "TTI receding fallback");
            AssertEqual(0f, AegisTimeShareMath.EstimateTimeToInterceptSeconds(0f, 10f, 8f), "TTI zero distance");
            AssertEqual(300f, AegisTimeShareMath.EstimateTimeToInterceptSeconds(50f, float.NaN, 0f), "TTI NaN guard");

            AssertEqual(0f, AegisTimeShareMath.ComputeSlewReadyDelaySeconds(1.5f, 360f), "Aligned dish zero delay");
            Assert(Math.Abs(AegisTimeShareMath.ComputeSlewReadyDelaySeconds(90f, 360f) - 0.75f) < 1e-4f, "90 deg SPG-62 slew + settle");
            Assert(Math.Abs(AegisTimeShareMath.ComputeSlewReadyDelaySeconds(180f, 360f) - 1.0f) < 1e-4f, "180 deg SPG-62 slew + settle");
            AssertEqual(5.0f, AegisTimeShareMath.ComputeSlewReadyDelaySeconds(180f, 10f), "Slow dish clamped");

            float wMach2 = AegisTimeShareMath.ComputeTerminalWindowSeconds(20000f, 700f, 45f, 360f);
            float wMach4 = AegisTimeShareMath.ComputeTerminalWindowSeconds(20000f, 1400f, 45f, 360f);
            float wShort = AegisTimeShareMath.ComputeTerminalWindowSeconds(2000f, 700f, 0f, 360f);
            Assert(wMach4 > wMach2, "Faster closing target gets earlier terminal handoff");
            Assert(wShort < wMach2 && wShort >= 4.75f, "Short range window stays bounded");

            // Reusable zero-GC buffers
            var jobs = new AegisJobInput[8];
            var dishes = new AegisDishInput[4];
            var slew = new float[8 * 4];
            var sorted = new int[8];
            var holder = new int[4];
            var locked = new bool[4];
            var assigned = new int[8];
            var dishOut = new int[4];

            // 2. 6 targets on 4 dishes -> 4 shortest-TTI lit, 2 waiting
            for (int d = 0; d < 4; d++) dishes[d] = new AegisDishInput { IsOperable = true };
            float[] ttis = { 7.0f, 2.5f, 6.0f, 3.0f, 8.5f, 4.0f };
            for (int j = 0; j < 6; j++)
                jobs[j] = new AegisJobInput { TargetId = 100 + j, MinTtiSeconds = ttis[j], EligibleDishMask = 0b1111u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(6, jobs, 4, dishes, slew, sorted, holder, locked, assigned, dishOut);
            Assert(assigned[1] >= 0 && assigned[3] >= 0 && assigned[5] >= 0 && assigned[2] >= 0, "4 shortest TTI targets lit");
            AssertEqual(-1, assigned[0], "5th target waits");
            AssertEqual(-1, assigned[4], "6th target waits");

            // 3. Idle dish picks minimum slew angle
            Array.Clear(slew, 0, slew.Length);
            dishes[0] = new AegisDishInput { IsOperable = true };
            dishes[1] = new AegisDishInput { IsOperable = true };
            jobs[0] = new AegisJobInput { TargetId = 10, MinTtiSeconds = 4f, EligibleDishMask = 0b11u, CurrentDishIndex = -1 };
            slew[0 * 2 + 0] = 120f;
            slew[0 * 2 + 1] = 15f;
            AegisTimeShareMath.AssignDishes(1, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(1, assigned[0], "Idle dish with smallest slew wins");

            // 4. Hysteresis prevents thrashing when challenger is within PreemptionMarginSeconds
            dishes[0] = new AegisDishInput { IsOperable = true, CurrentTargetId = 201 };
            jobs[0] = new AegisJobInput { TargetId = 201, MinTtiSeconds = 5.0f, EligibleDishMask = 1u, CurrentDishIndex = 0 };
            jobs[1] = new AegisJobInput { TargetId = 202, MinTtiSeconds = 4.0f, EligibleDishMask = 1u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(2, jobs, 1, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(0, assigned[0], "Held target resists <1.5s margin preemption");
            AssertEqual(-1, assigned[1], "Challenger waits without thrashing");

            // 5. Urgent challenger beating least-urgent soft holder by >1.5s DOES preempt
            jobs[0] = new AegisJobInput { TargetId = 201, MinTtiSeconds = 5.0f, EligibleDishMask = 0b11u, CurrentDishIndex = 0 };
            jobs[1] = new AegisJobInput { TargetId = 203, MinTtiSeconds = 7.5f, EligibleDishMask = 0b11u, CurrentDishIndex = 1 };
            jobs[2] = new AegisJobInput { TargetId = 202, MinTtiSeconds = 2.0f, EligibleDishMask = 0b11u, CurrentDishIndex = -1 };
            dishes[0] = new AegisDishInput { IsOperable = true, CurrentTargetId = 201 };
            dishes[1] = new AegisDishInput { IsOperable = true, CurrentTargetId = 203 };
            AegisTimeShareMath.AssignDishes(3, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(0, assigned[0], "Closer soft holder kept");
            AssertEqual(-1, assigned[1], "Least-urgent holder preempted");
            AssertEqual(1, assigned[2], "Urgent challenger takes preempted dish");

            // 6. Committed final-seconds holder is NEVER preempted even by closer challenger
            dishes[0] = new AegisDishInput { IsOperable = true, CurrentTargetId = 301 };
            jobs[0] = new AegisJobInput { TargetId = 301, MinTtiSeconds = 1.4f, EligibleDishMask = 1u, CurrentDishIndex = 0 };
            jobs[1] = new AegisJobInput { TargetId = 302, MinTtiSeconds = 1.0f, EligibleDishMask = 1u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(2, jobs, 1, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(0, assigned[0], "Committed <=1.5s holder keeps dish");
            AssertEqual(-1, assigned[1], "Challenger cannot drop committed lock");

            // 7. Urgent challenger takes idle dish instead of preempting soft holder
            dishes[0] = new AegisDishInput { IsOperable = true, CurrentTargetId = 401 };
            dishes[1] = new AegisDishInput { IsOperable = true, CurrentTargetId = 0 };
            jobs[0] = new AegisJobInput { TargetId = 401, MinTtiSeconds = 6.0f, EligibleDishMask = 0b11u, CurrentDishIndex = 0 };
            jobs[1] = new AegisJobInput { TargetId = 402, MinTtiSeconds = 2.0f, EligibleDishMask = 0b11u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(2, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(0, assigned[0], "Soft holder kept when idle dish exists");
            AssertEqual(1, assigned[1], "Urgent target takes idle dish");

            // 8. Foreign-busy dish (e.g. SM-1 HATW) & inoperable dish never preempted
            dishes[0] = new AegisDishInput { IsOperable = true, IsBusyForeign = true, CurrentTargetId = 999 };
            dishes[1] = new AegisDishInput { IsOperable = false, CurrentTargetId = 0 };
            dishes[2] = new AegisDishInput { IsOperable = true, CurrentTargetId = 0 };
            jobs[0] = new AegisJobInput { TargetId = 501, MinTtiSeconds = 1.0f, EligibleDishMask = 0b111u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(1, jobs, 3, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(999, dishOut[0], "Foreign-busy dish preserves its SM-1 target");
            AssertEqual(0, dishOut[1], "Inoperable dish stays empty");
            AssertEqual(2, assigned[0], "Job uses remaining operable dish");

            // 9. Zero-eligible mask waits cleanly & zero-job call preserves foreign-busy dish
            jobs[0] = new AegisJobInput { TargetId = 601, MinTtiSeconds = 2.0f, EligibleDishMask = 0u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(1, jobs, 3, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(-1, assigned[0], "Masked/horizon-blind target waits");
            AegisTimeShareMath.AssignDishes(0, jobs, 3, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(999, dishOut[0], "Zero jobs preserves foreign-busy SM-1 dish target");
            AssertEqual(0, dishOut[2], "Zero jobs clears idle dish");

            AssertEqual(true, CecDataTables.Radars["SPG-62"].IsPureCwIlluminator, "SPG-62 pure CW");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, CecDataTables.Radars["SPG-62"].SarhIllumFamily, "SPG-62 US X-band CW");
            AssertEqual(true, CecDataTables.Radars["eu_SPG-62"].IsPureCwIlluminator, "eu_SPG-62 pure CW");
            AssertEqual(true, CecDataTables.Radars["eu_SPY-1D"].IsMfr, "eu_SPY-1D MFR");
            AssertEqual(true, CecDataTables.Radars["eu_SPY-6(V1)"].IsMfr, "eu_SPY-6(V1) MFR");
            AssertEqual(false, CecDataTables.Radars["eu_SPY-6(V1)"].IsPureCwIlluminator, "eu_SPY-6(V1) not pure CW");
            AssertEqual(true, CecDataTables.Radars["eu_SPY-7(V1)"].IsMfr, "eu_SPY-7(V1) MFR");

            // 10. Deterministic tie-break by lowest TargetId & zero-GC steady state
            dishes[0] = new AegisDishInput { IsOperable = true };
            jobs[0] = new AegisJobInput { TargetId = 702, MinTtiSeconds = 3.0f, EligibleDishMask = 1u, CurrentDishIndex = -1 };
            jobs[1] = new AegisJobInput { TargetId = 701, MinTtiSeconds = 3.0f, EligibleDishMask = 1u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(2, jobs, 1, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(-1, assigned[0], "Higher TargetId loses tie");
            AssertEqual(0, assigned[1], "Lower TargetId wins tie");

            // 11. NaN slew angle guard still selects idle dish
            Array.Clear(slew, 0, slew.Length);
            dishes[0] = new AegisDishInput { IsOperable = true };
            dishes[1] = new AegisDishInput { IsOperable = true };
            jobs[0] = new AegisJobInput { TargetId = 801, MinTtiSeconds = 4.0f, EligibleDishMask = 0b11u, CurrentDishIndex = -1 };
            slew[0 * 2 + 0] = float.NaN;
            slew[0 * 2 + 1] = 45f;
            AegisTimeShareMath.AssignDishes(1, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(1, assigned[0], "Finite slew beats NaN slew");
            slew[0 * 2 + 1] = float.NaN;
            AegisTimeShareMath.AssignDishes(1, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(0, assigned[0], "All-NaN slew still assigns an idle dish");

            // 12. Asymmetric arc preemption cascades displaced soft holder to another idle dish in one pass
            Array.Clear(slew, 0, slew.Length);
            dishes[0] = new AegisDishInput { IsOperable = true, CurrentTargetId = 901 };
            dishes[1] = new AegisDishInput { IsOperable = true, CurrentTargetId = 0 };
            jobs[0] = new AegisJobInput { TargetId = 901, MinTtiSeconds = 7.0f, EligibleDishMask = 0b11u, CurrentDishIndex = 0 };
            jobs[1] = new AegisJobInput { TargetId = 902, MinTtiSeconds = 2.0f, EligibleDishMask = 0b01u, CurrentDishIndex = -1 };
            AegisTimeShareMath.AssignDishes(2, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            AssertEqual(0, assigned[1], "Arc-restricted urgent target takes Dish 0");
            AssertEqual(1, assigned[0], "Displaced longer-TTI target cascades to idle Dish 1");

            // 13. Unilluminated commit-miss boundary (no free S-band kills without settled CW lock)
            AssertEqual(false, AegisTimeShareMath.ShouldForceUnilluminatedMiss(500f, true), "Still outside commit-miss range");
            AssertEqual(true, AegisTimeShareMath.ShouldForceUnilluminatedMiss(275f, true), "At commit-miss boundary forces miss");
            AssertEqual(true, AegisTimeShareMath.ShouldForceUnilluminatedMiss(50f, true), "Inside commit-miss boundary forces miss");
            AssertEqual(false, AegisTimeShareMath.ShouldForceUnilluminatedMiss(50f, false), "Settled CW illumination allows normal intercept");
            AssertEqual(false, AegisTimeShareMath.ShouldForceUnilluminatedMiss(float.NaN, true), "NaN distance guard");

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int iter = 0; iter < 10000; iter++)
            {
                AegisTimeShareMath.AssignDishes(2, jobs, 2, dishes, slew, sorted, holder, locked, assigned, dishOut);
            }
            AssertEqual(0L, GC.GetAllocatedBytesForCurrentThread() - allocBefore, "AegisTimeShareMath.AssignDishes zero allocations");
        }

        private static void TestAegisRadarCatalogFullSweep()
        {
            string[] rsaAegisSbandArrays =
            {
                "AN/SPY-1B", "AN/SPY-1B(V)", "AN/SPY-1B(BMD)",
                "AN/SPY-1D", "AN/SPY-1D(V)", "AN/SPY-1D(BMD)",
                "AN/SPY-6(V)1", "AN/SPY-6(V)3", "AN/SPY-4", "KG_R2_SPY1D"
            };
            foreach (string id in rsaAegisSbandArrays)
            {
                Assert(CecDataTables.Radars.TryGetValue(id, out RadarProfile r), $"Missing Aegis array '{id}'");
                AssertEqual(true, r.IsMfr, $"{id}.IsMfr");
                AssertEqual(CecTier.Tier1, r.CecTier, $"{id}.CecTier");
                AssertEqual(false, r.IsSyntheticDatalink, $"{id}.IsSyntheticDatalink");
                AssertEqual(false, r.IsPureCwIlluminator, $"{id}.IsPureCwIlluminator");
                AssertEqual(SarhIllumFamily.None, r.SarhIllumFamily, $"{id}.SarhIllumFamily");
            }

            Assert(CecDataTables.Radars.TryGetValue("AN/SPY-3", out RadarProfile spy3), "Missing AN/SPY-3");
            AssertEqual(true, spy3.IsMfr, "AN/SPY-3.IsMfr");
            AssertEqual(CecTier.Tier1, spy3.CecTier, "AN/SPY-3.CecTier");
            AssertEqual(SarhIllumFamily.UsNatoXBandCw, spy3.SarhIllumFamily, "AN/SPY-3.SarhIllumFamily");
            AssertEqual(false, spy3.IsSyntheticDatalink, "AN/SPY-3.IsSyntheticDatalink");
            AssertEqual(false, spy3.IsPureCwIlluminator, "AN/SPY-3.IsPureCwIlluminator");

            foreach (string id in new[] { "UYK-43", "UYK-44", "UYK-44B" })
            {
                Assert(CecDataTables.Radars.TryGetValue(id, out RadarProfile uyk), $"Missing synthetic node '{id}'");
                AssertEqual(true, uyk.IsSyntheticDatalink, $"{id}.IsSyntheticDatalink");
                AssertEqual(false, uyk.IsMfr, $"{id}.IsMfr");
                AssertEqual(false, uyk.IsPureCwIlluminator, $"{id}.IsPureCwIlluminator");
            }

            // Full-catalog invariant sweep across every generated radar entry.
            int spyCount = 0;
            int uykAegisSynthCount = 0;
            int spg62Count = 0;
            foreach (var kv in CecDataTables.Radars)
            {
                string key = kv.Key;
                RadarProfile prof = kv.Value;

                if (key.IndexOf("SPY-1", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("SPY-3", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("SPY-4", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("SPY-5", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("SPY-6", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("SPY-7", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("SPY1D", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    spyCount++;
                    AssertEqual(true, prof.IsMfr, $"Catalog SPY radar '{key}' must be MFR");
                    AssertEqual(false, prof.IsSyntheticDatalink, $"Catalog SPY radar '{key}' must not be synthetic");
                    AssertEqual(false, prof.IsPureCwIlluminator, $"Catalog SPY radar '{key}' must not be pure CW");
                }

                if (key.IndexOf("UYK-", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("AEGIS_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    uykAegisSynthCount++;
                    AssertEqual(true, prof.IsSyntheticDatalink, $"Catalog UYK/AEGIS node '{key}' must be synthetic");
                    AssertEqual(false, prof.IsMfr, $"Catalog UYK/AEGIS node '{key}' must not be MFR");
                    AssertEqual(false, prof.IsPureCwIlluminator, $"Catalog UYK/AEGIS node '{key}' must not be pure CW");
                }

                if (key.IndexOf("SPG-62", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    spg62Count++;
                    AssertEqual(true, prof.IsPureCwIlluminator, $"Catalog SPG-62 '{key}' must be pure CW");
                    AssertEqual(SarhIllumFamily.UsNatoXBandCw, prof.SarhIllumFamily, $"Catalog SPG-62 '{key}' family");
                    AssertEqual(false, prof.IsMfr, $"Catalog SPG-62 '{key}' must not be MFR");
                }
            }

            Assert(spyCount >= 30, $"Expected >= 30 SPY catalog entries swept, got {spyCount}");
            Assert(uykAegisSynthCount >= 9, $"Expected >= 9 UYK/AEGIS synthetic entries swept, got {uykAegisSynthCount}");
            Assert(spg62Count >= 2, $"Expected >= 2 SPG-62 entries swept, got {spg62Count}");
        }

        private static void TestAegisTransientLossHoldPolicy()
        {
            // Healthy own-ship guidance holds ownership.
            AssertEqual(true, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                guidingRadarHealthy: true, hostInAirRadarEmcon: false, needsConsortFallback: false,
                connectionLost: false, connectionLostForever: false, nowSeconds: 100.0, lostGuidanceTimeSeconds: 100.0),
                "Healthy own-ship holds");

            // Transient EW/chaff flicker holds inside TransientLossHoldGraceSeconds.
            AssertEqual(true, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, connectionLost: true, false, nowSeconds: 100.0, lostGuidanceTimeSeconds: 100.0),
                "0s transient loss holds");
            AssertEqual(true, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, connectionLost: true, false, nowSeconds: 101.999, lostGuidanceTimeSeconds: 100.0),
                "1.999s transient loss holds");

            // Sustained loss at or past grace yields immediately to consort rescue.
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, connectionLost: true, false, nowSeconds: 102.0, lostGuidanceTimeSeconds: 100.0),
                "2.0s exact boundary yields");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, connectionLost: true, false, nowSeconds: 105.0, lostGuidanceTimeSeconds: 100.0),
                "5.0s sustained loss yields");

            // Immediate 0s yield on dead/off radar, EMCON, horizon-masked fallback, or ConnectionLostForever.
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                guidingRadarHealthy: false, false, false, false, false, 100.0, 100.0),
                "Unhealthy guiding radar yields immediately");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, hostInAirRadarEmcon: true, false, false, false, 100.0, 100.0),
                "Air-radar EMCON yields immediately");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, needsConsortFallback: true, false, false, 100.0, 100.0),
                "NeedsConsortFallback yields immediately");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, true, connectionLostForever: true, 100.0, 100.0),
                "ConnectionLostForever yields immediately");

            // NaN / Infinity / clock-rewind guards yield rather than locking out failover.
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, true, false, double.NaN, 100.0),
                "NaN now yields");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, true, false, 100.0, double.NaN),
                "NaN lostGuidanceTime yields");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, true, false, double.PositiveInfinity, 100.0),
                "Infinity now yields");
            AssertEqual(false, AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                true, false, false, true, false, 99.0, 100.0),
                "Clock rewind yields");

            // Zero-GC steady state check.
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            bool acc = false;
            for (int i = 0; i < 10000; i++)
            {
                acc ^= AegisTimeShareMath.ShouldHoldOwnShipGuidance(
                    true, false, false, (i & 1) == 0, false, 100.5, 100.0);
            }
            AssertEqual(0L, GC.GetAllocatedBytesForCurrentThread() - allocBefore, "ShouldHoldOwnShipGuidance zero allocations");
            Assert(acc || !acc, "Use accumulator");
        }

        private static void TestAegisWaitReasonClassificationAndLabels()
        {
            // Eligible dish exists, just queued behind higher-priority targets -> Wait CW.
            AssertEqual(
                AegisWaitReason.DishesBusy,
                AegisTimeShareMath.ClassifyWaitReason(hasEligibleDish: true, hasAnyOperableDish: true, hasAnyOperableNonForeignDish: true),
                "Eligible dish queued -> DishesBusy");
            AssertEqual("Wait CW", AegisTimeShareMath.FormatWaitLabel(AegisWaitReason.DishesBusy), "DishesBusy label");
            AssertEqual("Wait CW", AegisTimeShareMath.FormatWaitLabel(AegisWaitReason.None), "None fallback label");

            // All operable dishes are busy with foreign HATW weapons (e.g. SM-1) -> still Wait CW (not masked).
            AssertEqual(
                AegisWaitReason.DishesBusy,
                AegisTimeShareMath.ClassifyWaitReason(hasEligibleDish: false, hasAnyOperableDish: true, hasAnyOperableNonForeignDish: false),
                "All operable dishes foreign-busy -> DishesBusy");

            // Operable free dish exists, but none can illuminate (horizon/terrain mask, range, alt, FOV) -> No CW LOS.
            AssertEqual(
                AegisWaitReason.TargetMasked,
                AegisTimeShareMath.ClassifyWaitReason(hasEligibleDish: false, hasAnyOperableDish: true, hasAnyOperableNonForeignDish: true),
                "Operable free dish cannot illuminate -> TargetMasked");
            AssertEqual("No CW LOS", AegisTimeShareMath.FormatWaitLabel(AegisWaitReason.TargetMasked), "TargetMasked label");

            // No operable dish remains on host -> No CW Dish.
            AssertEqual(
                AegisWaitReason.NoOperableDish,
                AegisTimeShareMath.ClassifyWaitReason(hasEligibleDish: false, hasAnyOperableDish: false, hasAnyOperableNonForeignDish: false),
                "No operable dish -> NoOperableDish");
            AssertEqual("No CW Dish", AegisTimeShareMath.FormatWaitLabel(AegisWaitReason.NoOperableDish), "NoOperableDish label");

            // Zero-GC check on wait classification + label formatting.
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            int len = 0;
            for (int i = 0; i < 1000; i++)
            {
                AegisWaitReason r = AegisTimeShareMath.ClassifyWaitReason((i & 1) == 0, (i & 2) == 0, (i & 4) == 0);
                len += AegisTimeShareMath.FormatWaitLabel(r).Length;
            }
            AssertEqual(0L, GC.GetAllocatedBytesForCurrentThread() - allocBefore, "ClassifyWaitReason + FormatWaitLabel zero allocations");
            Assert(len > 0, "Label length > 0");
        }

        private static void TestLookupFastPathPerformance()
        {
            string ini = @"
[Platform:perf_custom_ddg]
CecTier = Tier1
Datalinks = Usg2Cec, Link16
";
            CecExternalProfileLoader.LoadFromSourcesLowestPriorityFirst(
                new[] { new ExternalIniSource("PerfMod", "cec_profiles.ini", ini) },
                allowExternalOverrides: false);

            // Warmup JIT
            CecExternalProfileLoader.TryGetPlatformProfile("perf_custom_ddg", out _);
            CecExternalProfileLoader.TryGetPlatformProfile("usn_ddg_burke_f2a_079", out _);

            var sw = Stopwatch.StartNew();
            int hits = 0;
            for (int i = 0; i < 100000; i++)
            {
                if (CecExternalProfileLoader.TryGetPlatformProfile("perf_custom_ddg", out _)) hits++;
                if (CecExternalProfileLoader.TryGetPlatformProfile("usn_ddg_burke_f2a_079", out _)) hits++;
            }
            sw.Stop();

            AssertEqual(200000, hits, "All 200k hits");
            Assert(sw.ElapsedMilliseconds < 250, $"200k O(1) lookups took too long: {sw.ElapsedMilliseconds} ms");
            Console.WriteLine($"    (200,000 O(1) lookups completed in {sw.ElapsedMilliseconds} ms)");
        }
    }
}
