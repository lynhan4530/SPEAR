using System;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;

// The portable suite cannot load Unity. Mirror the installed Seapower-Scripts
// enum, verified against Globals.Frequency (flags, not ordinal indexes).
namespace SeaPower
{
    internal static class Globals
    {
        internal enum Frequency
        {
            Undefined = 0, VHF_Band = 1, UHF_Band = 2, L_Band = 4, S_Band = 8,
            C_Band = 16, X_Band = 32, Ku_Band = 64, K_Band = 128, Ka_Band = 256
        }
    }
}

namespace EwCalibrationTest
{
    internal static partial class Program
    {
        private static void CheckEwAudit()
        {
            uint seen = 0;
            foreach (var f in Enum.GetValues<Globals.Frequency>())
            {
                uint mask = EwBands.Mask(f);
                if (f == Globals.Frequency.Undefined)
                {
                    Assert(mask == 0 && EwBands.Format(mask) == "", "Band.Undefined", "Unknown carries no signal");
                    continue;
                }
                Assert((seen & mask) == 0 && EscortAndSurgeMath.CountBits(mask) == 1 &&
                    EscortAndSurgeMath.SelectPriorityBandsBitmask(mask, 0, 1) == mask &&
                    EwBands.Format(mask) == f.ToString().Split('_')[0], "Band." + f, "Independent selection and single label");
                seen |= mask;
            }
            Assert(seen == 511 && EwBands.Format(seen) == "VHF, UHF, L, S, C, X, Ku, K, Ka",
                "Band.RoundTrip", "Nine distinct native flags");
            const DatalinkJamTier tier = DatalinkJamTier.Tier1_DirectionalLpi;
            Assert(EwBands.Datalink(EwDatalinkFlags.Madl, tier) == 96, "Band.Relay", "X and Ku exclude K and Ka");
            Assert(EwBands.Datalink(EwDatalinkFlags.Link16 | EwDatalinkFlags.Usg2Cec, tier) == 20,
                "Band.Combined", "L and C retain both bits");
            Assert(EscortAndSurgeMath.SelectPriorityBandsBitmask(16 | 32, 1 | 4, 2) == 48,
                "Band.Priority", "C and X occupy separate priority slots");

            for (int bits = 0; bits < 16; bits++)
                Assert(EwCoordinationRules.CanAssign((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0, (bits & 8) != 0)
                    == (bits == 9), "Coordination.Eligibility", $"Candidate permissions mask {bits}");
            Assert(EwCoordinationRules.InRange(100, 10) && !EwCoordinationRules.InRange(101, 10) &&
                !EwCoordinationRules.InRange(0, -10) && !EwCoordinationRules.InRange(float.NaN, 10),
                "Coordination.Range", "Inclusive physical limit and invalid samples");
            Assert(EwCoordinationRules.HoldSecondary(5, 5) && !EwCoordinationRules.HoldSecondary(7.5, 5) &&
                !EwCoordinationRules.HoldSecondary(1, 5), "Pod.Hold", "Paused, elapsed and reversed mission clock");
            var order = new ShotCallerUnitState { UnitId = 7, ManualTask = true, EmconHold = true, BandOrderTime = 32,
                BandGroup = 7, TargetName = "old", AssignedBand = JammerFocusBand.FireControl,
                Role = ShotCallerRole.OuterPicket, EstimatedEmiPenaltyPct = 33, IsManagedJamming = false };
            order.ClearAssignment("MANUAL");
            order.EmconHold = false;
            Assert(order.IsManualOverride && !order.IsManagedJamming, "Coordination.Manual", "Leaving EMCON retains independent manual command");
            order.ManualTask = false;
            Assert(!order.IsManualOverride && order.TargetName == "" && order.AssignedBand == JammerFocusBand.Auto &&
                order.EstimatedEmiPenaltyPct == 0 && order.Role == ShotCallerRole.None && order.BandGroup == 0 &&
                !EwCoordinationRules.RecentOrder(32, order.BandOrderTime), "Coordination.Clear", "No old status or band authority");
            Assert(!EwCoordinationRules.RecentOrder(1, 32) && EwCoordinationRules.RecentOrder(33, 32) &&
                !EwCoordinationRules.RecentOrder(35, 32), "Coordination.Age", "Expired and future orders do not own the band");

            var obs = new[] {
                new StrobeObservation { RxX = 0, RxZ = 0, BearingRad = 0, BearingStdDevRad = .03 },
                new StrobeObservation { RxX = 10000, RxZ = 10000, BearingRad = Math.PI / 2, BearingStdDevRad = .03 } };
            Assert(!NetworkEwMath.SolveStrobeTriangulation(obs, 2, 0, 0).Valid,
                "Fix.Behind", "Lines intersect behind one receiver");
            obs[1].BearingRad *= -1;
            Assert(NetworkEwMath.SolveStrobeTriangulation(obs, 2, 0, 0).Valid,
                "Fix.Ahead", "Both receivers face the intersection");
            Assert(!NetworkEwMath.SolveStrobeTriangulation(obs, 2, double.NaN, 0).Valid &&
                !NetworkEwMath.SolveStrobeTriangulation(obs, 3, 0, 0).Valid, "Fix.Bounds", "Invalid anchor or count");
            obs[1].BearingStdDevRad = double.NaN;
            Assert(!NetworkEwMath.SolveStrobeTriangulation(obs, 2, 0, 0).Valid,
                "Fix.Sigma", "Invalid uncertainty cannot become the most precise observation");

            var journal = new ElintJournalStore();
            var contact = new ElintObservation { EmitterKey = 10, Progress = .75f, IsRadar = true, State = "LOCK" };
            var record = journal.Observe(contact, 2, 15);
            contact.WarningOnly = true;
            contact.Progress = 0;
            journal.Observe(contact, 2, 4);
            Assert(record.Snapshot.Progress == .75f && !record.Snapshot.WarningOnly,
                "Journal.Passive", "Same-time RWR report preserves passive progress");
            journal.Advance(10);
            Assert(journal.IsLive(record), "Journal.Union", "Short receiver deadline cannot shorten another report");

            EwTableDatabase.ResetExternalEntries();
            var summary = EwExternalProfileParser.ParseAndApply(new[] { new EwExternalIniSource("audit", "ew.ini",
                "[ESM:@]\nTier=Analog\n[ESM:@EA-37-B]\nTier=Analog\n[ESM:---]\nTier=Analog") }, false);
            Assert(summary.EsmCount == 1 && summary.BlockedOverrideCount == 0 && summary.Warnings.Count == 2 &&
                EwTableDatabase.ReceiverProfile("ESM", "unlisted") == ReceiverTier.EarlyDigital,
                "Profiles.EmptyAlias", "No empty wildcard and no false override warning");
            Assert(EwTableDatabase.ReceiverProfile("ESM", "ea37b") == ReceiverTier.Analog &&
                EwTableDatabase.ReceiverProfile("ESM", "ea37a") == ReceiverTier.Wideband,
                "Profiles.Specific", "Most specific platform wins");
            EwCapabilityBridge.RegisterEsmReceiverTier("test_rx", "Analog");
            EwCapabilityBridge.RegisterEsmReceiverTier("test-rx", "EarlyDigital");
            EwCapabilityBridge.RegisterEsmReceiverTier("test_rx", "Wideband");
            EwTableDatabase.ResetExternalEntries();
            EwCapabilityBridge.Reapply();
            Assert(EwTableDatabase.ReceiverProfile("test_rx") == ReceiverTier.Wideband,
                "Profiles.Replay", "Equivalent names keep the last registration through reload");
            Assert(EwTableDatabase.GetRadarProfile("unknown", float.NaN, false).BaseJamResistance < 1f,
                "Profiles.NaN", "Broken INI numbers cannot grant immunity");
            var profile = new EcmEwProfile(EcmArchitecture.Spot, int.MaxValue, float.PositiveInfinity,
                JammerPowerSource.ShipOrLand, EcmCapabilities.None, AirborneEaMode.Hybrid);
            Assert(profile.SimultaneousBands == 4 && profile.DefaultCoverRangeNm == 20,
                "Profiles.Bounds", "Code API and INI enforce the same equipment limits");
            Assert(profile.DefaultEaMode == AirborneEaMode.RadarEa &&
                new AirframeEwProfile(AirframeEwBusClass.None, EcmCapabilities.C2Attack, (AirborneEaMode)20)
                    .DefaultEaMode == AirborneEaMode.RadarEa, "Profiles.Mode", "Unsupported defaults rejected");

            // DCM / Pacific 2027 / Ninesix jammer ownership compatibility policy
            for (int mask = 0; mask < 8; mask++)
            {
                var f = (DcmJammerControlFlags)mask;
                bool owned = (f & DcmJammerControlFlags.Owned) != 0;
                bool allied = (f & DcmJammerControlFlags.AlliedConed) != 0;
                Assert(DcmJammerPolicy.ShouldYieldPositioningAndRacetrack(true, true, f) == owned &&
                    !DcmJammerPolicy.ShouldYieldPositioningAndRacetrack(false, true, f) &&
                    !DcmJammerPolicy.ShouldYieldPositioningAndRacetrack(true, false, f),
                    "DcmCompat.Positioning", $"Flags mask {mask}");
                Assert(DcmJammerPolicy.ShouldYieldJamOnOffControl(true, true, f) == (f != DcmJammerControlFlags.None) &&
                    !DcmJammerPolicy.ShouldYieldJamOnOffControl(false, true, f) &&
                    !DcmJammerPolicy.ShouldYieldJamOnOffControl(true, false, f),
                    "DcmCompat.JamControl", $"Flags mask {mask}");
                Assert(DcmJammerPolicy.ShouldSuppressOffAxisSecondaryPodSplit(true, true, f) == allied &&
                    !DcmJammerPolicy.ShouldSuppressOffAxisSecondaryPodSplit(false, true, f) &&
                    !DcmJammerPolicy.ShouldSuppressOffAxisSecondaryPodSplit(true, false, f),
                    "DcmCompat.AlliedSplit", $"Flags mask {mask}");
            }
            Assert(DcmJammerPolicy.IsDcmJammerWaypoint(true, true, false, "Jammer") &&
                !DcmJammerPolicy.IsDcmJammerWaypoint(true, true, true, "Jammer") &&
                !DcmJammerPolicy.IsDcmJammerWaypoint(true, true, false, "EwRt_0") &&
                !DcmJammerPolicy.IsDcmJammerWaypoint(true, false, false, "Jammer") &&
                !DcmJammerPolicy.IsDcmJammerWaypoint(false, true, false, "Jammer"),
                "DcmCompat.Waypoint", "Non-player DCM Jammer station waypoint isolated cleanly");

            static int DcmHot(int i)
            {
                var f = (DcmJammerControlFlags)(i & 7);
                int acc = 0;
                if (DcmJammerPolicy.ShouldYieldPositioningAndRacetrack(true, true, f)) acc++;
                if (DcmJammerPolicy.ShouldYieldJamOnOffControl(true, true, f)) acc++;
                if (DcmJammerPolicy.ShouldSuppressOffAxisSecondaryPodSplit(true, true, f)) acc++;
                if (DcmJammerPolicy.IsDcmJammerWaypoint(true, true, (i & 8) != 0, "Jammer")) acc++;
                return acc;
            }
            int dcmSink = 0;
            for (int i = 0; i < 1000; i++) dcmSink += DcmHot(i);
            long dcmStart = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100000; i++) dcmSink += DcmHot(i);
            long dcmBytes = GC.GetAllocatedBytesForCurrentThread() - dcmStart;
            Assert(dcmBytes == 0 && dcmSink > 0, "DcmCompat.GC", $"{dcmBytes} bytes");
        }
    }
}
