using System;
using System.IO;
using DynamicRcsMod.Core;
using SPEAR.Core;

internal static class RcsExternalProfileTests
{
    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("RCS external profiles: " + message);
    }

    public static void Run()
    {
        string root = Directory.CreateTempSubdirectory("spear-rcs-").FullName;
        try
        {
            RcsTables.Initialize(null, null, null);
            string low = Directory.CreateDirectory(Path.Combine(root, "low")).FullName;
            string high = Directory.CreateDirectory(Path.Combine(root, "high")).FullName;
            string folder = Directory.CreateDirectory(Path.Combine(high, "rcs")).FullName;
            File.Copy(Path.Combine(AppContext.BaseDirectory, "rcs_profiles.template.ini"),
                Path.Combine(low, "rcs_profiles.ini"));
            File.WriteAllText(Path.Combine(folder, "ignored.TeMpLaTe.INI"), "[bad]");
            File.WriteAllText(Path.Combine(folder, "ignored.txt"), "[bad]");
            string[] roots = { high, low };
            RcsExternalProfiles.Load(roots, true);
            Expect(RcsTables.External.Files == 1 && RcsTables.External.Rules == 4 &&
                RcsTables.External.Warnings.Count == 0, "template parses after rename only");
            Expect(RcsTables.TryResolveAircraftBaseline("EXAMPLE_AIRFRAME", out var air) &&
                air.CleanNoseRcs == 2 && air.CleanBroadsideRcs == 6 && !air.IsStealthAirframe &&
                air.EmptyPylonPairRcs == 0.2f && air.TailMultiplier == 1.2f, "airframe");
            Expect(RcsTables.TryResolveStoreProfile("example_pod", out var store) &&
                store.Category == "Example Pod" && store.PylonCavityFloor == 0.1f &&
                store.NoseRcs == 0.2f && store.BroadsideRcs == 0.4f && !store.IsStealthPod, "store");
            Expect(RcsTables.TryResolveMissileProfile("example_round", out var round) &&
                round.PropulsionClass == MissilePropulsionClass.GlideUnpowered &&
                round.MaxBoostSeconds == 0 && round.BoostPlumeMult == 1 && round.SustainerPlumeMult == 1, "missile");
            Expect(RcsTables.TryResolveVesselProfile("example_ship", out var vessel) &&
                vessel.StealthTier == VesselStealthTier.Conventional && vessel.BowToBeamRatio == 0.5f &&
                vessel.SternToBowMult == 1.1f && vessel.BeamFlashBoost == 0.1f && vessel.MaxDamageRcsMult == 2, "vessel");

            string main = Path.Combine(high, "rcs_profiles.ini");
            File.WriteAllText(main, """
                [Aircraft.example_airframe]
                CleanNoseRcs=3
                BandMultiplier.L=1.3
                [Aircraft.demo_f-35]
                CleanNoseRcs=4
                [Store.example_]
                MatchMode=Prefix
                Category=Test
                NoseRcs=1
                BroadsideRcs=2
                PylonCavityFloor=0
                IsStealthPod=true
                [Vessel.demo.]
                MatchMode=Contains
                StealthTier=ReducedLO
                BowToBeamRatio=0.4
                SternToBowMult=1
                BeamFlashBoost=0
                MaxDamageRcsMult=2
                """);
            File.WriteAllText(Path.Combine(folder, "b.INI"), "[Aircraft.example_airframe]\nCleanNoseRcs=5 ; last\n");
            File.WriteAllText(Path.Combine(folder, "A.ini"), "[aircraft.EXAMPLE_airframe]\ncleannosercs=4\n");
            RcsExternalProfiles.Load(roots, true);
            Expect(RcsTables.External.Files == 4 && RcsTables.External.Warnings.Count == 0, "folder and root scan");
            Expect(RcsTables.TryResolveAircraftBaseline("example_airframe", out var merged) &&
                merged.CleanNoseRcs == 5 && merged.CleanBroadsideRcs == 6 &&
                merged.BandMultipliers[(int)RfBand.L] == 1.3f, "file order and partial inheritance");
            Expect(RcsTables.TryResolveAircraftBaseline("demo_f-35", out var replacement) &&
                replacement.ResolveCleanBaseline(0.001f, 0.01f, out float nose, out float beam) &&
                nose == 4 && beam == 0.01f, "explicit nose override preserves the INI broadside");
            Expect(RcsTables.TryResolveStoreProfile("example_pod", out store) && store.Category == "Test" &&
                !RcsTables.TryResolveStoreProfile("xexample_pod", out _), "higher mod prefix wins over lower exact");
            Expect(RcsTables.TryResolveVesselProfile("x_demo.ship", out vessel) &&
                vessel.StealthTier == VesselStealthTier.ReducedLO, "contains with literal dot");

            float Factor(float upstream, bool enabled, RfBand band) =>
                RcsBandMath.ResolveEffectiveBandFactor(upstream, enabled, StealthShapeClass.None, band,
                    out _, merged.BandMultipliers);
            Expect(Factor(1, true, RfBand.L) == 1.3f && Factor(1, true, RfBand.X) == 1 &&
                Factor(2, true, RfBand.L) == 2 && Factor(1, false, RfBand.L) == 1, "band override policy");

            RcsExternalProfiles.Load(roots, false);
            Expect(RcsTables.TryResolveAircraftBaseline("demo_f-35", out var original) &&
                !original.ResolveCleanBaseline(0.001f, 0.01f, out _, out _) && original.CleanNoseRcs != 4, "bundled contains protected");
            Expect(RcsTables.TryResolveStoreProfile("example_fueltank", out store) && store.Category != "Test" &&
                RcsTables.TryResolveStoreProfile("example_custom", out store) && store.Category == "Test",
                "broad external pattern protects bundled matches while adding new names");

            RcsExternalProfiles.Load(new[] { low, high }, true);
            Expect(RcsTables.TryResolveAircraftBaseline("example_airframe", out var reversed) &&
                reversed.CleanNoseRcs == 2 && reversed.BandMultipliers[(int)RfBand.L] == 1.1f, "reordered roots");

            File.WriteAllText(Path.Combine(folder, "z.ini"), """
                orphan=1
                [Aircraft.example_airframe]
                CleanNoseRcs=NaN
                [Store.example_pod]
                NoseRcs=-1
                [Missile.example_round]
                PropulsionClass=999
                [Vessel.example_ship]
                BowToBeamRatio=Infinity
                [Store.incomplete]
                Category=Missing required fields
                [Aircraft.  ]
                [Store.example_pod]
                bad line
                IsStealthPod=maybe
                [Missile.example_round]
                MaxBoostSeconds=7
                ExtraKey=1
                """);
            RcsExternalProfiles.Load(roots, true);
            Expect(RcsTables.External.Warnings.Count == 10 &&
                RcsTables.External.Warnings[1].Contains("z.ini:3") &&
                RcsTables.External.Warnings[1].Contains("CleanNoseRcs"), "actionable parse warnings");
            Expect(RcsTables.TryResolveAircraftBaseline("example_airframe", out var kept) && kept.CleanNoseRcs == 5 &&
                RcsTables.TryResolveMissileProfile("example_round", out round) && round.MaxBoostSeconds == 7 &&
                round.PropulsionClass == MissilePropulsionClass.GlideUnpowered &&
                !RcsTables.TryResolveStoreProfile("incomplete", out _), "bad sections isolated");

            RcsExternalProfiles.Load(Array.Empty<string>(), true);
            Expect(!RcsTables.TryResolveAircraftBaseline("example_airframe", out _) &&
                RcsTables.TryResolveAircraftBaseline("demo_f-35", out var restored) &&
                restored.CleanNoseRcs == original.CleanNoseRcs && RcsTables.External.Warnings.Count == 0,
                "reset restores defaults and removes stale entries");
            Console.WriteLine("RCS external profile checks passed.");
        }
        finally
        {
            RcsExternalProfiles.Load(Array.Empty<string>(), true);
            Directory.Delete(root, recursive: true);
        }
    }
}
