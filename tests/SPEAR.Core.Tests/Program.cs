using System;
using SPEAR.Core;

CheckCatalogIdentity();
CheckHookActivation();
CheckCatalogLookupAllocations();
CheckCrewSkillContract();
CheckCrewSkillAllocations();
CheckEnvironmentSnapshot();
CheckEnvironmentAllocations();
CheckRfSeekerClassifierAndCatalog();
CheckRfSeekerCatalogAllocations();
CheckExternalProfiles();

static void CheckExternalProfiles()
{
    var classifier = new RfSeekerClassifier();
    using var legacy = new System.IO.StringReader("id,tier\nexisting,ConicalScan\n");
    classifier.LoadCsv(legacy);
    var sources = new[]
    {
        new SeekerExternalIniSource("one", "base.ini", """
            [OpticalSeeker:future]
            ignored
            [RfSeeker:existing]
            Band = C
            [RfSeeker:custom]
            Generation = AesaDigital
            Antenna = Mechanical
            Band = X-Band
            GimbalHalfAngleDeg = 999 ; clipped
            InsDriftDegPerMin = -1
            HasGpsAidedIns = True
            HasCollaborativeSwarm = False
            FutureKey = ignored
            [IrSeeker:custom]
            Band = invalid
            """),
        new SeekerExternalIniSource("ONE", "extra.ini", "[rfseeker:CUSTOM]\nband=Ku # precedence"),
        new SeekerExternalIniSource("two", "future.ini", "[RfSeeker:future]\nFutureOnly=1")
    };
    var summary = SeekerExternalProfileParser.ParseAndApply(classifier, sources, false, 5);
    Expect(summary.Enabled && !summary.AllowOverrides && summary.ScannedModCount == 5 &&
        summary.LoadedFileCount == 3 && summary.LoadedModCount == 2 && summary.RfSeekerCount == 2 &&
        summary.BlockedOverrideCount == 1 && summary.ClampedCount == 2 && summary.Warnings.Count == 3,
        "Unexpected external file, section, or warning counts.");
    Expect(!classifier.TryGetMetadata("future", out _) && classifier.TryGetMetadata("Custom", out var row) &&
        row.Generation == RfSeekerGeneration.AesaDigital && row.Antenna == AntennaKind.Mechanical &&
        row.Band == RfBand.Ku && row.GimbalHalfAngleDeg == 85 && row.InsDriftDegPerMin == 0 &&
        row.HasGpsAidedIns == true && row.HasCollaborativeSwarm == false &&
        row.AntennaProvenance == SeekerDataProvenance.External &&
        row.GimbalProvenance == SeekerDataProvenance.External && row.ImuProvenance == SeekerDataProvenance.External,
        "Case-insensitive merge, bounds, explicit zero/false, or source tags failed.");
    Expect(classifier.TryGetMetadata("existing", out var original) && original.Band != RfBand.C,
        "Built-in override protection failed.");
    summary = SeekerExternalProfileParser.ParseAndApply(classifier, sources, true);
    Expect(summary.BlockedOverrideCount == 0 && classifier.TryGetMetadata("existing", out var changed) &&
        changed.Band == RfBand.C && changed.Generation == original.Generation,
        "Allowed override was ignored or lost an omitted legacy field.");

    var invalid = new SeekerExternalIniSource("two", "invalid.ini", """
        [RfSeeker:broken]
        InsDriftDegPerMin = NaN
        GimbalHalfAngleDeg = Infinity
        Generation = 2
        Antenna = Unknown
        HasGpsAidedIns = possibly
        [RfSeeker:bounds]
        GimbalHalfAngleDeg = 2
        InsDriftDegPerMin = 1.5
        """);
    summary = SeekerExternalProfileParser.ParseAndApply(classifier, new[] { invalid }, false);
    Expect(summary.Warnings.Count == 7 && summary.ClampedCount == 2 && summary.RfSeekerCount == 1 &&
        !classifier.TryGetMetadata("broken", out _) && !classifier.TryGetMetadata("custom", out _) &&
        classifier.TryGetMetadata("bounds", out var bounds) && bounds.GimbalHalfAngleDeg == 10 &&
        bounds.InsDriftDegPerMin == 1 && !bounds.HasGpsAidedIns.HasValue,
        "Reload retained stale data, accepted invalid fields, or changed an omitted flag.");

    int CountHits()
    {
        int count = 0;
        for (int i = 0; i < 100_000; i++)
            if (classifier.TryGetMetadata("BOUNDS", out var hit) && hit.GimbalHalfAngleDeg == 10) count++;
        return count;
    }
    CountHits();
    long before = GC.GetAllocatedBytesForCurrentThread();
    int hits = CountHits();
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(hits == 100_000 && bytes == 0, $"Profile lookups allocated {bytes} bytes.");
    classifier.ResetExternalEntries();
    Expect(!classifier.TryGetMetadata("bounds", out _) && classifier.TryGetMetadata("existing", out _),
        "Reset must remove only external entries.");
    Console.WriteLine($"PASS: external profile parsing, reload, bounds and 100k lookups ({bytes} bytes)");
}

static void CheckCatalogIdentity()
{
    var catalog = new SensorCatalog();
    var workshop = new GameDefinition("shared-id");
    var vanilla = new GameDefinition("shared-id");
    catalog.SetAntennaKind(workshop, AntennaKind.ElectronicallySteered);
    catalog.SetAntennaKind(vanilla, AntennaKind.Mechanical);

    Expect(workshop.Equals(vanilla), "Fixture definitions must have the same value identity.");
    Expect(catalog.GetAntennaKind(workshop) == AntennaKind.ElectronicallySteered, "Workshop lookup changed.");
    Expect(catalog.GetAntennaKind(vanilla) == AntennaKind.Mechanical, "Vanilla lookup changed.");
    Expect(catalog.GetAntennaKind(new GameDefinition("shared-id")) == AntennaKind.Unknown,
        "An uncatalogued definition inherited a classification.");
    Expect(catalog.GetAntennaKind(null) == AntennaKind.Unknown, "A missing definition must be unknown.");
    Expect(new SensorCatalog().GetAntennaKind(workshop) == AntennaKind.Unknown,
        "A replacement catalog inherited an earlier content set.");
    catalog.Clear();
    Expect(catalog.GetAntennaKind(workshop) == AntennaKind.Unknown
        && catalog.GetAntennaKind(vanilla) == AntennaKind.Unknown, "Clear retained old definitions.");
    catalog.SetAntennaKind(workshop, AntennaKind.Mechanical);
    Expect(catalog.GetAntennaKind(workshop) == AntennaKind.Mechanical, "Catalog cannot be reused after Clear.");
    Console.WriteLine("PASS: definition identity, missing profiles and catalog reset");
}

static void CheckHookActivation()
{
    string[] observed = { "com.dynamicrcs.seapower", "com.dynamicew.seapower" };
    string[] conflicting = { "com.dynamicew.seapower" };
    string[] unrelated = { "com.dynamicir.seapower" };

    Expect(HookActivation.Evaluate(false, true, observed, conflicting).Status == HookStatus.Disabled,
        "A disabled pillar must skip its hook.");
    Expect(HookActivation.Evaluate(true, false, observed, conflicting).Status == HookStatus.TargetUnavailable,
        "A missing method must skip its hook.");
    Expect(HookActivation.Evaluate(true, true, observed, conflicting)
        == (HookStatus.ConflictingOwner, conflicting[0]), "An overlapping effect must report its current owner.");
    Expect(HookActivation.Evaluate(true, true, observed, unrelated) == (HookStatus.Ready, null),
        "A compatible patch on the same method must allow registration.");
    Expect(HookActivation.Evaluate(true, true, Array.Empty<string>(), conflicting).Status == HookStatus.Ready,
        "A conflict rule alone must allow registration when the conflicting owner is absent.");
    Console.WriteLine("PASS: disabled, missing, conflicting, and compatible hook decisions");
}

static void CheckCatalogLookupAllocations()
{
    var catalog = new SensorCatalog();
    var known = new object();
    var unknown = new object();
    catalog.SetAntennaKind(known, AntennaKind.ElectronicallySteered);
    const int iterations = 100_000;
    CountLookups();

    long before = GC.GetAllocatedBytesForCurrentThread();
    int matches = CountLookups();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(matches == iterations, "Repeated lookups must keep returning the expected classifications.");
    Expect(allocated == 0, $"Catalog lookups allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations * 2:N0} catalog lookups allocated {allocated} bytes");

    int CountLookups()
    {
        int hits = 0;
        for (int i = 0; i < iterations; i++)
        {
            if (catalog.GetAntennaKind(known) == AntennaKind.ElectronicallySteered
                && catalog.GetAntennaKind(unknown) == AntennaKind.Unknown)
                hits++;
        }

        return hits;
    }
}

static void CheckCrewSkillContract()
{
    Expect((int)CrewSkillTier.Green == 0 && (int)CrewSkillTier.Ultra == 4, "CrewSkillTier enum bounds changed.");
    Expect(CrewSkillMath.Clamp(-3) == CrewSkillTier.Green, "Negative crew tier must clamp to Green.");
    Expect(CrewSkillMath.Clamp(99) == CrewSkillTier.Ultra, "High crew tier must clamp to Ultra.");
    Expect(CrewSkillMath.Clamp((CrewSkillTier)9) == CrewSkillTier.Ultra, "Out-of-range enum must clamp to Ultra.");
    Expect(CrewSkillMath.ClampIndex(-1) == 0 && CrewSkillMath.ClampIndex(7) == 4, "ClampIndex bounds failed.");

    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Green) == "Green", "Green display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Trained) == "Trained", "Trained display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Seasoned) == "Seasoned", "Seasoned display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Veterans) == "Veterans", "Veterans display name mismatch.");
    Expect(CrewSkillMath.ToDisplayName(CrewSkillTier.Ultra) == "Ultra", "Ultra display name mismatch.");

    Expect(CrewSkillMath.Normalized01(CrewSkillTier.Green) == 0f, "Green normalized value must be 0.");
    Expect(CrewSkillMath.Normalized01(CrewSkillTier.Seasoned) == 0.5f, "Seasoned normalized value must be 0.5.");
    Expect(CrewSkillMath.Normalized01(CrewSkillTier.Ultra) == 1f, "Ultra normalized value must be 1.");
    Expect(Math.Abs(CrewSkillMath.Lerp(CrewSkillTier.Trained, 10f, 2f) - 8f) < 1e-6f, "Lerp mismatch.");

    CrewSnapshot def = CrewSnapshot.Default;
    Expect(def.Tier == CrewSkillTier.Trained && def.TierIndex == 1 && !def.HasCrewData && !def.OodaEnabled,
        "CrewSnapshot.Default must report Trained fallback with HasCrewData=false and OodaEnabled=false.");
    Expect(def.EsmIdSpeed == 1f && def.BurnThroughRangeReduction == 1f,
        "CrewSnapshot.Default float multipliers must default to 1.");

    var clamped = new CrewSnapshot((CrewSkillTier)42, 1.25f, 0.85f, oodaEnabled: false, hasCrewData: true);
    Expect(clamped.Tier == CrewSkillTier.Ultra && clamped.HasCrewData && !clamped.OodaEnabled,
        "CrewSnapshot must clamp Tier and report OodaEnabled neutrally.");

    Expect(CrewSkillMath.UnitVariance01(0) == 0f, "UnitVariance01(0) must map to 0.");
    Expect(CrewSkillMath.UnitVariance01(0x6D3B, 0x6D3B) == 0f, "Salted XOR zero seed must map to 0.");
    bool unitSpread = false;
    bool stepSpread = false;
    for (int i = 1; i <= 256; i++)
    {
        float u = CrewSkillMath.UnitVariance01(i);
        float s = CrewSkillMath.UnitVariance01(i, 0x51A7);
        float stepA = CrewSkillMath.StepVariance01(123, i);
        float stepB = CrewSkillMath.StepVariance01(123, i + 1);
        Expect(u >= 0f && u <= 1f && s >= 0f && s <= 1f, "UnitVariance01 out of [0, 1].");
        Expect(stepA >= 0f && stepA <= 1f, "StepVariance01 out of [0, 1].");
        Expect(u == CrewSkillMath.UnitVariance01(i), "UnitVariance01 must be deterministic.");
        unitSpread |= u != s;
        stepSpread |= stepA != stepB;
    }

    Expect(unitSpread && stepSpread, "Deterministic variance helpers must produce varied outputs.");
    Console.WriteLine("PASS: crew skill tiers, snapshot defaults, clamping, and deterministic variance");
}

static void CheckCrewSkillAllocations()
{
    const int iterations = 100_000;
    RunLoop();

    long before = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunLoop();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0f, "Allocation benchmark loop unexpectedly produced zero.");
    Expect(allocated == 0, $"CrewSkill operations allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations:N0} crew skill evaluations allocated {allocated} bytes");

    static float RunLoop()
    {
        float total = 0f;
        for (int i = 0; i < iterations; i++)
        {
            var snap = new CrewSnapshot(CrewSkillMath.Clamp(i % 5), 1.1f, 0.9f, (i & 1) == 0, hasCrewData: true);
            total += CrewSkillMath.Lerp(snap.Tier, 10f, 4f)
                + CrewSkillMath.UnitVariance01(i, 0x51A7)
                + CrewSkillMath.StepVariance01(i, i + 1);
        }

        return total;
    }
}

static void CheckEnvironmentSnapshot()
{
    float[] heights = { 0f, 0.10f, 0.30f, 0.85f, 1.85f, 3.25f, 5f, 7.5f, 11.5f, 14f };
    float[] periods = { 2f, 3f, 3.8f, 4.8f, 6.2f, 7.8f, 9.2f, 11f, 13f, 14.5f };
    for (int i = 0; i < heights.Length; i++)
    {
        var sample = EnvironmentSnapshot.FromSeaState(i);
        Expect(sample.SeaState == i && sample.SignificantWaveHeightMeters == heights[i]
            && sample.WaveRmsHeightMeters == heights[i] * 0.25f && sample.WavePeriodSeconds == periods[i],
            $"Wave data mismatch for sea state {i}.");
    }

    var calm = EnvironmentSnapshot.FromSeaState(-5);
    Expect(calm.SeaState == 0 && calm.SignificantWaveHeightMeters == 0f && calm.WavePeriodSeconds == 2f,
        "Negative sea state must clamp to calm.");

    var storm = EnvironmentSnapshot.FromSeaState(99, 12345678.125, isRaining: true,
        isFog: true, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 400f,
        cloudTopMeters: 800f, sunlightIntensity: 0.2f);
    Expect(storm.SeaState == 9 && storm.SignificantWaveHeightMeters == 14f
        && storm.WaveRmsHeightMeters == 3.5f && storm.WavePeriodSeconds == 14.5f,
        "High sea state must clamp to 9.");
    Expect(storm.IsRaining && !storm.IsSnowing && storm.IsFog && storm.Clouds == CloudCoverKind.Overcast
        && storm.CloudBaseMeters == 400f && storm.CloudTopMeters == 800f
        && storm.SunlightIntensity == 0.2f && storm.MissionTimeSeconds == 12345678.125,
        "Snapshot must preserve supplied weather and double precision mission time.");

    Expect(EnvironmentSnapshot.ParseCloudsCoverage(null) == CloudCoverKind.Clear
        && EnvironmentSnapshot.ParseCloudsCoverage("unknown") == CloudCoverKind.Clear
        && EnvironmentSnapshot.ParseCloudsCoverage("Partly SCATTERED") == CloudCoverKind.Scattered
        && EnvironmentSnapshot.ParseCloudsCoverage("Scattered, Broken") == CloudCoverKind.Broken
        && EnvironmentSnapshot.ParseCloudsCoverage("Broken, oVerCast") == CloudCoverKind.Overcast,
        "Cloud coverage parsing or precedence changed.");
    Console.WriteLine("PASS: sea states, weather, cloud coverage and mission time");
}

static void CheckEnvironmentAllocations()
{
    const int iterations = 100_000;
    CountSnow();
    long before = GC.GetAllocatedBytesForCurrentThread();
    int matches = CountSnow();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(matches == iterations / 2, "Snapshot loop returned inconsistent weather.");
    Expect(allocated == 0, $"Environment snapshots allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations:N0} environment snapshots allocated {allocated} bytes");

    static int CountSnow()
    {
        int matches = 0;
        for (int i = 0; i < iterations; i++)
        {
            var clouds = EnvironmentSnapshot.ParseCloudsCoverage((i & 1) == 0 ? "Broken clouds" : "Clear");
            var sample = EnvironmentSnapshot.FromSeaState(i % 10, i, isSnowing: (i & 1) == 0, clouds: clouds);
            if (sample.IsSnowing && sample.Clouds == CloudCoverKind.Broken && sample.WavePeriodSeconds > 0f)
                matches++;
        }
        return matches;
    }
}

static void CheckRfSeekerClassifierAndCatalog()
{
    Expect(RfSeekerClassifier.ParseBand("I-Band") == RfBand.X, "I-Band must map to X.");
    Expect(RfSeekerClassifier.ParseBand("J-band") == RfBand.Ku, "J-band must map to Ku.");
    Expect(RfSeekerClassifier.ParseBand("X-Band,J-band") == RfBand.X, "Multi-band must map first valid token.");
    Expect(RfSeekerClassifier.ParseBand("Ka-Band") == RfBand.Ka, "Ka-Band must map to Ka.");
    Expect(RfSeekerClassifier.ParseBand("") == RfBand.Unknown, "Empty band must map to Unknown.");

    var classifier = new RfSeekerClassifier();
    var pl16 = classifier.Classify("plaaf_pl-16_LQS", RfBand.X, 0f, 0.5f, true);
    Expect(pl16.Generation == RfSeekerGeneration.AesaDigital && pl16.Antenna == AntennaKind.ElectronicallySteered,
        "PL-16 must classify as AesaDigital + ElectronicallySteered.");

    var aim54 = classifier.Classify("usn_aim-54a", RfBand.X, 0f, 0.2f, false);
    Expect(aim54.Generation == RfSeekerGeneration.EarlyMonopulsePd && aim54.Antenna == AntennaKind.Mechanical,
        "AIM-54A must classify as EarlyMonopulsePd + Mechanical.");

    var aim120c = classifier.Classify("usn_aim-120c", RfBand.X, 0f, 0.45f, true);
    Expect(aim120c.Generation == RfSeekerGeneration.ModernMonopulsePd,
        "AIM-120C must classify as ModernMonopulsePd.");

    var styx = classifier.Classify("wp_ss-n-2a", RfBand.X, 0f, 0.05f, false);
    Expect(styx.Generation == RfSeekerGeneration.ConicalScan && !styx.HasDoppler,
        "SS-N-2A must classify as ConicalScan without Doppler.");

    var unlistedAesa = classifier.Classify("ws_custom_missile_2035", RfBand.Ku, 0f, 0.72f, true);
    Expect(unlistedAesa.Generation == RfSeekerGeneration.AesaDigital && unlistedAesa.Band == RfBand.Ku,
        "High-bonus datalink Workshop missile must classify as AesaDigital.");

    var unlistedMissingBonus = classifier.Classify("ws_custom_dl_missile", RfBand.X, 0f, 1.0f, true);
    Expect(unlistedMissingBonus.Generation == RfSeekerGeneration.ModernMonopulsePd,
        "Default 1.0 missing-bonus datalink missile must classify as ModernMonopulsePd, not AESA or Conical.");

    var catalog = new SensorCatalog();
    var def = new GameDefinition("plaaf_pl-16_LQS");
    catalog.SetRfSeekerProfile(def, pl16);
    Expect(catalog.TryGetRfSeekerProfile(def, out RfSeekerProfile resolved)
        && resolved.Generation == RfSeekerGeneration.AesaDigital
        && catalog.GetAntennaKind(def) == AntennaKind.ElectronicallySteered,
        "SensorCatalog must store RF seeker profile and sync AntennaKind.");
    catalog.Clear();
    Expect(!catalog.TryGetRfSeekerProfile(def, out _), "Clear must release RF seeker profiles.");
    Console.WriteLine("PASS: RF seeker classifier, band aliases, heuristics, and catalog integration");
}

static void CheckRfSeekerCatalogAllocations()
{
    var catalog = new SensorCatalog();
    var known = new object();
    var unknown = new object();
    catalog.SetRfSeekerProfile(known, RfSeekerProfile.FromGeneration(RfSeekerGeneration.AesaDigital, RfBand.X));
    const int iterations = 100_000;
    RunLoop();

    long before = GC.GetAllocatedBytesForCurrentThread();
    int hits = RunLoop();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(hits == iterations, "RF seeker catalog lookup count mismatch.");
    Expect(allocated == 0, $"RF seeker catalog lookups allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations * 2:N0} RF seeker catalog lookups allocated {allocated} bytes");

    int RunLoop()
    {
        int count = 0;
        for (int i = 0; i < iterations; i++)
        {
            if (catalog.TryGetRfSeekerProfile(known, out var p) && p.Generation == RfSeekerGeneration.AesaDigital
                && !catalog.TryGetRfSeekerProfile(unknown, out _))
                count++;
        }
        return count;
    }
}

static void Expect(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

internal sealed record GameDefinition(string Id);
