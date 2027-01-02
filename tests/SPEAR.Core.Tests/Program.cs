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
CheckCicDatalinkResolution();
CheckCicDatalinkAllocations();
CheckCicThreatAndPriorityMath();
CheckCicThreatAllocations();
CheckCicStateCodec();
CheckOverlayWindowGuard();
CheckOverlayWindowGuardAllocations();
CheckEwDbCompat();
CheckUnitReferenceFormatting();
CheckSpearBrandMark();
UiLocale.SelectLanguage("cn");
try
{
    var rows = new[] { new UnitReferenceFact("Seeker", "A&B <X>") };
    string block = UnitReferenceFormat.FormatSectionBlock("J-15", UnitReferenceFormat.HeaderIr, rows);
    Expect(block.Contains("红外成像寻的") && block.Contains("导引头") && block.Contains("A&amp;B &lt;X&gt;"), "Localized card or escaping failed.");
    Expect(UnitReferenceFormat.FormatSectionBlock(block, UnitReferenceFormat.HeaderIr, rows) == block, "Localized card appended twice.");
    Expect(UnitReferenceFormat.FormatBand(RfBand.X) == "X波段", "Localized band failed.");
}
finally
{
    UiLocale.SelectLanguage("en");
}
CheckUnitReferenceFormatting();
CheckRcsBandMath();
CheckSubmodelTankRcsHelper();
CheckCompositeKeyTable();
CheckRadarChaffMathCullingParity();
CheckAiSafetyMath();
CheckAiEngagementMath();
CheckAiAwsMath();
CheckAiEvasionMath();
CheckAiSignatureAndDefenseMath();
CheckAiWeatherStrikeMath();
CheckAiSupportAndStrikeMath();
CheckAiAswMath();
AirOpsTests.RunAll();
AirOpsDeckClassifierTests.RunAll();
AirOpsWodAndWeatherTests.RunAll();
AirOpsSeaStateAndRastTests.RunAll();
AirWingAllocatorTests.RunAll();
AiEfficiencyTests.RunAll();
VlsLaunchPacingTests.RunAll();
CheckAiAswAssignmentMath();
CheckAiSupportSelfDefenseMath();
CheckIrTooltipLocalization();

static void CheckIrTooltipLocalization()
{
    UiLocale.SelectLanguage("cn");
    string ir = IrSeekerPhysicsMath.FormatIrLockSummary(2.5f, 7f, 5.2f, 12f, IrLockReasonFlags.LookDown, out bool locked);
    Expect(!locked && ir == "红外锁定距离：2.5/7.0海里 · 无法锁定 (迎头、未开加力、下视)", "Localized IR range or status failed.");
    string rf = IrSeekerPhysicsMath.FormatIrLockSummary(5f, 5f, 4.2f, 0f, IrLockReasonFlags.PassiveRfHome, out locked);
    Expect(locked && rf == "红外／射频锁定距离：5.0/5.0海里 (被动射频寻的)", "Localized RF range failed.");
    Expect(SpearText.HasIrLockLine("<Run>" + ir + "</Run>") && SpearText.HasIrLockLine("IR Lock: 1.0/2.0 nm") &&
        !SpearText.HasIrLockLine("IR Signature"), "Detect existing tooltip lines in both languages.");
    UiLocale.SelectLanguage("en");
    Expect(SpearText.HasIrLockLine(rf), "Detect an existing localized line after switching back to English.");
}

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

static void CheckCicDatalinkResolution()
{
    // CEC-listed platforms: intact mapping
    Expect(CicDatalinkMath.Resolve(true, 1, false, false, 0, -1, 1995)
        is { ReactionTier: 5, Role: CicDatalinkRole.Cooperative, CanSend: true },
        "CEC Tier 1 intact must map to Cooperative (tier 5, CanSend=true).");
    Expect(CicDatalinkMath.Resolve(true, 2, false, false, 0, -1, 1983)
        is { ReactionTier: 4, Role: CicDatalinkRole.AutomatedC2, CanSend: true },
        "CEC Tier 2 intact must map to AutomatedC2 (tier 4, CanSend=true).");
    Expect(CicDatalinkMath.Resolve(true, 3, false, false, 0, -1, 1978)
        is { ReactionTier: 3, Role: CicDatalinkRole.TrackRelay, CanSend: true },
        "CEC Tier 3 intact must map to TrackRelay (tier 3, CanSend=true).");
    Expect(CicDatalinkMath.Resolve(true, 0, false, false, 0, 5, 2020)
        is { ReactionTier: 0, Role: CicDatalinkRole.Offline, CanSend: false },
        "CEC Tier 0 must always map to Offline standalone (tier 0, CanSend=false).");

    // CEC-listed platforms: battle damage degradation
    Expect(CicDatalinkMath.Resolve(true, 1, false, true, 4, -1, 2020)
        is { ReactionTier: 4, Role: CicDatalinkRole.AutomatedC2, CanSend: true },
        "CEC Tier 1 minor damage (4s delay) must step down to AutomatedC2 (tier 4).");
    Expect(CicDatalinkMath.Resolve(true, 1, false, true, 12, -1, 2020)
        is { ReactionTier: 2, Role: CicDatalinkRole.ReceiveOnly, CanSend: false },
        "CEC Tier 1 heavy damage (12s delay) must drop to ReceiveOnly (tier 2, CanSend=false).");
    Expect(CicDatalinkMath.Resolve(true, 2, false, true, 4, -1, 1983)
        is { ReactionTier: 3, Role: CicDatalinkRole.TrackRelay, CanSend: true },
        "CEC Tier 2 minor damage (4s delay) must step down to TrackRelay (tier 3).");
    Expect(CicDatalinkMath.Resolve(true, 2, false, true, 12, -1, 1983)
        is { ReactionTier: 2, Role: CicDatalinkRole.ReceiveOnly, CanSend: false },
        "CEC Tier 2 heavy damage (12s delay) must drop to ReceiveOnly (tier 2, CanSend=false).");
    Expect(CicDatalinkMath.Resolve(true, 3, false, true, 4, -1, 1978)
        is { ReactionTier: 2, Role: CicDatalinkRole.ReceiveOnly, CanSend: false },
        "CEC Tier 3 with any radar damage must drop to ReceiveOnly (tier 2, CanSend=false).");
    Expect(CicDatalinkMath.Resolve(true, 1, true, true, 0, -1, 2025)
        is { ReactionTier: 0, Role: CicDatalinkRole.Offline, CanSend: false },
        "All air-search radars offline must drop any CEC platform to tier 0 (CanSend=false).");

    // Unlisted platforms: undated fallback fix (must NOT grant vanilla Tier 4)
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, -1, 0)
        is { ReactionTier: 0, Role: CicDatalinkRole.Offline, CanSend: false },
        "Unlisted undated unit with no authored tier must default to standalone tier 0.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, -1, -5)
        is { ReactionTier: 0, Role: CicDatalinkRole.Offline, CanSend: false },
        "Unlisted negative service year must default to standalone tier 0.");

    // Unlisted platforms: explicit authored tier & dated fallback
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, 0, 2010)
        is { ReactionTier: 0, Role: CicDatalinkRole.Offline, CanSend: false },
        "Explicit authored tier 0 must override service year.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, 3, 0)
        is { ReactionTier: 3, Role: CicDatalinkRole.TrackRelay, CanSend: true },
        "Explicit authored tier 3 must be respected even without service year.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, 99, 0)
        is { ReactionTier: 5, Role: CicDatalinkRole.Cooperative, CanSend: true },
        "Authored tier above 5 must clamp to 5.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, -1, 1962)
        is { ReactionTier: 1, CanSend: true },
        "Unlisted pre-1970 dated unit keeps era tier 1.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, -1, 1978)
        is { ReactionTier: 4, Role: CicDatalinkRole.AutomatedC2, CanSend: true },
        "Unlisted 1970-1984 dated unit keeps era tier 4.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, false, 0, -1, 1995)
        is { ReactionTier: 5, Role: CicDatalinkRole.Cooperative, CanSend: true },
        "Unlisted 1985+ dated unit keeps era tier 5.");

    // Unlisted platforms: battle damage degradation
    Expect(CicDatalinkMath.Resolve(false, 0, true, true, 0, 4, 1995)
        is { ReactionTier: 0, Role: CicDatalinkRole.Offline, CanSend: false },
        "Unlisted unit with all radars offline must drop to tier 0.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, true, 4, 4, 1980)
        is { ReactionTier: 3, Role: CicDatalinkRole.TrackRelay, CanSend: true },
        "Unlisted tier 4 unit with minor damage must step down to tier 3.");
    Expect(CicDatalinkMath.Resolve(false, 0, false, true, 12, 4, 1980)
        is { ReactionTier: 2, Role: CicDatalinkRole.ReceiveOnly, CanSend: false },
        "Unlisted tier 4 unit with heavy damage must drop to ReceiveOnly (tier 2).");
    Expect(CicDatalinkMath.Resolve(false, 0, false, true, 4, 1, 1962)
        is { ReactionTier: 1, Role: CicDatalinkRole.ReceiveOnly, CanSend: false },
        "Unlisted tier 1 unit with damage must not gain tier and must lose transmit.");

    Console.WriteLine("PASS: CIC datalink tier mapping, radar damage degradation, and undated standalone fallback");
}

static void CheckCicDatalinkAllocations()
{
    const int iterations = 100_000;
    RunLoop();

    long before = GC.GetAllocatedBytesForCurrentThread();
    int sink = RunLoop();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0, "CIC datalink allocation benchmark produced zero.");
    Expect(allocated == 0, $"CIC datalink resolution allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations:N0} CIC datalink evaluations allocated {allocated} bytes");

    static int RunLoop()
    {
        int sum = 0;
        for (int i = 0; i < iterations; i++)
        {
            var decision = CicDatalinkMath.Resolve(
                (i & 1) == 0,
                i % 4,
                (i & 15) == 0,
                (i & 3) == 1,
                (i & 4) == 0 ? 4 : 12,
                (i % 7) - 1,
                (i & 2) == 0 ? 0 : 1982);
            sum += decision.ReactionTier + (decision.CanSend ? 1 : 0);
        }
        return sum;
    }
}

static void CheckCicThreatAndPriorityMath()
{
    // Direct inbound missile (10 km ahead, closing straight at 300 m/s ~= 4.464 u/s)
    float directSpeed = 300f / CicThreatMath.MetersPerUnityUnit;
    float directDist = 10000f / CicThreatMath.MetersPerUnityUnit;
    float directScore = CicThreatMath.ComputeOrientPriority(
        true, false, directDist, 0f, 0f, -directSpeed, 0f, 0f, out bool directInbound);
    Expect(directInbound && directScore > 30f && directScore < 36f,
        $"Direct inbound missile must score ~33.3s TTI in inbound band, got {directScore}.");

    // Passing missile (closing slightly toward host, aimed 8 km off-axis -> CPA > 3 km)
    float passScore = CicThreatMath.ComputeOrientPriority(
        true, false, 150f, 0f, 150f, -directSpeed * 0.8f, 0f, -directSpeed * 0.05f, out bool passInbound);
    // Player-ordered air target at 120 units
    float orderedScore = CicThreatMath.ComputeOrientPriority(
        false, true, 120f, 0f, 0f, 0f, 0f, 0f, out bool orderedInbound);
    // Receding missile
    float recedingScore = CicThreatMath.ComputeOrientPriority(
        true, false, 100f, 0f, 0f, directSpeed, 0f, 0f, out bool recedingInbound);
    // Routine air contact
    float routineScore = CicThreatMath.ComputeOrientPriority(
        false, false, 120f, 0f, 0f, -1f, 0f, 0f, out bool routineInbound);

    Expect(!passInbound && !orderedInbound && !recedingInbound && !routineInbound,
        "Only closing weapons inside self-defense CPA should flag isInboundThreat.");
    Expect(directScore < orderedScore && orderedScore < passScore && passScore < routineScore,
        $"Expected priority order inbound < ordered < passing < routine, got {directScore}, {orderedScore}, {passScore}, {routineScore}.");
    Expect(recedingScore >= CicThreatMath.RoutineBandBase && recedingScore > orderedScore,
        $"Receding weapon must never outrank ordered target, got {recedingScore}.");

    // Observable missile threat checks (zero psychic target fields)
    float missileRange = 15000f / CicThreatMath.MetersPerUnityUnit;
    Expect(CicThreatMath.IsMissileObservableThreat(
        false, false, false, false, false, false,
        100f, 0f, 0f, 1f, 0f, 0f, directSpeed, 0f, 0f, missileRange),
        "Hostile anti-ship missile closing nose-on inside envelope must be observable threat.");
    Expect(!CicThreatMath.IsMissileObservableThreat(
        false, false, false, false, false, false,
        100f, 0f, 100f, 1f, 0f, 0f, directSpeed, 0f, 0f, missileRange),
        "Hostile missile 45 deg off-axis must NOT trigger threat.");
    Expect(!CicThreatMath.IsMissileObservableThreat(
        false, false, false, false, false, false,
        100f, 0f, 0f, 1f, 0f, 0f, -directSpeed, 0f, 0f, missileRange),
        "Receding hostile missile must NOT trigger threat.");
    Expect(!CicThreatMath.IsMissileObservableThreat(
        true, false, false, false, false, false,
        100f, 0f, 0f, 1f, 0f, 0f, directSpeed, 0f, 0f, missileRange),
        "Passive friendly missile must NOT trigger threat.");
    Expect(CicThreatMath.IsMissileObservableThreat(
        true, true, false, false, false, false,
        100f, 0f, 0f, 1f, 0f, 0f, directSpeed, 0f, 0f, missileRange),
        "Active friendly missile closing dead-ahead inside envelope must trigger threat.");
    Expect(!CicThreatMath.IsMissileObservableThreat(
        false, true, false, false, true, true,
        100f, 0f, 0f, 1f, 0f, 0f, directSpeed, 0f, 0f, missileRange),
        "Air-target SAM must not trigger surface ship threat.");
    Expect(!CicThreatMath.IsMissileObservableThreat(
        false, true, true, false, false, false,
        100f, 0f, 0f, 1f, 0f, 0f, directSpeed, 0f, 0f, missileRange),
        "Submerged submarine must not trigger missile threat.");

    // Surface / torpedo separate lane timing
    float shipSurf = CicThreatMath.ComputeSurfaceOrientBaseSeconds(10f, false, false, false, 0, 4);
    float shipShared = CicThreatMath.ComputeSurfaceOrientBaseSeconds(10f, false, false, true, 4, 4);
    float shipOwn = CicThreatMath.ComputeSurfaceOrientBaseSeconds(10f, false, true, false, 0, 4);
    float torp = CicThreatMath.ComputeSurfaceOrientBaseSeconds(53.3f, true, false, false, 0, 0);
    Expect(Math.Abs(shipSurf - 5f) < 1e-5f, $"Expected 5s surface base, got {shipSurf}.");
    Expect(Math.Abs(shipShared - 1f) < 1e-5f, $"Expected 1s shared surface base (0.2x), got {shipShared}.");
    Expect(Math.Abs(shipOwn - 1.5f) < 1e-5f, $"Expected 1.5s own-repeat surface base (0.3x), got {shipOwn}.");
    Expect(torp <= CicThreatMath.TorpedoMaxBaseSeconds && torp >= CicThreatMath.TorpedoMinBaseSeconds,
        $"Torpedo orient base must stay clamped to [0.5, 3.0], got {torp}.");

    Console.WriteLine("PASS: CIC observable missile threats, inbound-vs-passing priority sorting, and surface/torpedo lane timing");
}

static void CheckCicThreatAllocations()
{
    const int iterations = 100_000;
    RunLoop();

    long before = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunLoop();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0f, "CIC threat allocation benchmark produced zero.");
    Expect(allocated == 0, $"CIC threat math allocated {allocated} bytes.");
    Console.WriteLine($"PASS: {iterations:N0} CIC threat & priority evaluations allocated {allocated} bytes");

    static float RunLoop()
    {
        float sum = 0f;
        for (int i = 0; i < iterations; i++)
        {
            sum += CicThreatMath.ComputeOrientPriority(
                (i & 1) == 0, (i & 3) == 0,
                120f, 0f, 30f, -4f, 0f, -0.5f, out _);
            if (CicThreatMath.IsMissileObservableThreat(
                (i & 7) == 0, (i & 1) == 0, false, false, false, false,
                100f, 0f, 5f, 1f, 0f, 0f, 4f, 0f, 0f, 200f))
                sum += 1f;
            sum += CicThreatMath.ComputeSurfaceOrientBaseSeconds(10f, (i & 3) == 0, (i & 1) == 0, true, 3, 4);
        }
        return sum;
    }
}

static void CheckCicStateCodec()
{
    var ids = new System.Collections.Generic.List<int> { 10, 42, 7001 };
    string encodedIds = CicStateCodec.FormatIntList(ids);
    var parsedIds = new System.Collections.Generic.List<int>();
    CicStateCodec.ParseIntList(encodedIds + ",42, bad, ,-5", parsedIds);
    Expect(parsedIds.Count == 4 && parsedIds[0] == 10 && parsedIds[1] == 42 && parsedIds[2] == 7001 && parsedIds[3] == -5,
        $"Int list round-trip/dedup failed: '{encodedIds}' -> count {parsedIds.Count}.");

    var orient = new System.Collections.Generic.List<CicSavedOrientEntry>
    {
        new CicSavedOrientEntry(101, 2.345f, 10.5f, false),
        new CicSavedOrientEntry(202, 1.25f, 4.7f, true),
        new CicSavedOrientEntry(303, float.NaN, float.PositiveInfinity, true)
    };
    string encodedOrient = CicStateCodec.FormatOrientEntries(orient);
    var parsedOrient = new System.Collections.Generic.List<CicSavedOrientEntry>();
    CicStateCodec.ParseOrientEntries(encodedOrient + ";bad:1:2;404:-1:5:0;505:NaN:5:1;101:9:9:1", parsedOrient);
    Expect(parsedOrient.Count == 3
        && parsedOrient[0].TargetUid == 101 && Math.Abs(parsedOrient[0].ElapsedSeconds - 2.345f) < 0.002f && !parsedOrient[0].Queued
        && parsedOrient[1].TargetUid == 202 && parsedOrient[1].Queued && Math.Abs(parsedOrient[1].CostSeconds - 4.7f) < 0.002f
        && parsedOrient[2].TargetUid == 303 && parsedOrient[2].ElapsedSeconds == 0f && parsedOrient[2].CostSeconds == 0f,
        $"Orient codec round-trip or malformed-guard failed: '{encodedOrient}'.");

    var ages = new System.Collections.Generic.List<CicSavedAgeEntry>
    {
        new CicSavedAgeEntry(7, 12.5f),
        new CicSavedAgeEntry(8, 300f),
        new CicSavedAgeEntry(9, 450f), // exceeds 300s max -> dropped
        new CicSavedAgeEntry(10, -3f)  // negative -> dropped
    };
    string encodedAges = CicStateCodec.FormatAgeEntries(ages);
    var parsedAges = new System.Collections.Generic.List<CicSavedAgeEntry>();
    CicStateCodec.ParseAgeEntries(encodedAges + ";11:301;12:Infinity;13:x", parsedAges);
    Expect(parsedAges.Count == 2 && parsedAges[0].TargetUid == 7 && Math.Abs(parsedAges[0].AgeSeconds - 12.5f) < 0.002f
        && parsedAges[1].TargetUid == 8 && Math.Abs(parsedAges[1].AgeSeconds - 300f) < 0.002f,
        $"Age codec round-trip or bounds-guard failed: '{encodedAges}'.");

    CicStateCodec.ParseIntList(null, parsedIds);
    CicStateCodec.ParseOrientEntries("   ", parsedOrient);
    CicStateCodec.ParseAgeEntries("", parsedAges);
    Expect(parsedIds.Count == 0 && parsedOrient.Count == 0 && parsedAges.Count == 0,
        "Empty/null inputs must yield empty lists.");

    Console.WriteLine("PASS: CIC save/load codec round-trip, deduplication, bounds, and malformed input safety");
}

static void CheckOverlayWindowGuard()
{
    // 1. All SPEAR IMGUI window IDs must be strictly unique and disjoint from Sea Power's native IDs.
    var seenIds = new System.Collections.Generic.HashSet<int>();
    int[] vanillaIds = { 0, 1, 2, 3, 100, 101, 7000, 7001, 7002, 7200 };
    foreach (int vid in vanillaIds)
        seenIds.Add(vid);
    foreach (int id in OverlayWindowIds.All)
        Expect(seenIds.Add(id), $"Duplicate or vanilla-colliding overlay window ID: {id}");
    Expect(OverlayWindowIds.SeekerDebug != OverlayWindowIds.EwElint,
        "SeekerDebug and EwElint must have distinct IMGUI window IDs.");

    // 2. Clamping and F10 clearance.
    var wide = OverlayLayoutMath.ClampToScreen(new OverlayBox(30f, 90f, 1360f, 560f), 1360f, 560f, 1280f, 720f);
    Expect(wide.Width <= 1260f && wide.X >= 0f && wide.X + wide.Width <= 1280f && wide.Y + wide.Height <= 720f,
        $"Wide overlay was not clamped to 1280x720: ({wide.X},{wide.Y},{wide.Width},{wide.Height})");

    var clearF10 = OverlayLayoutMath.PlaceClearOfF10(new OverlayBox(40f, 80f, 540f, 560f), 1920f, 1080f, f10Visible: true);
    Expect(clearF10.X >= OverlayLayoutMath.F10ClearX,
        $"Expected overlay to shift clear of F10 menu on 1920x1080, got X={clearF10.X}");

    var narrowF10 = OverlayLayoutMath.PlaceClearOfF10(new OverlayBox(40f, 80f, 1160f, 620f), 1280f, 720f, f10Visible: true);
    Expect(narrowF10.X >= 0f && narrowF10.X + narrowF10.Width <= 1280f,
        "Narrow screen F10 placement overflowed screen width.");

    // 3. Fullscreen map pointer capture, drag-latch, vanilla DM coexistence, outside-drag safety, stale expiry.
    var guard = new OverlayPointerCaptureState();
    guard.Register(OverlayWindowIds.EwDebug, new OverlayBox(630f, 60f, 540f, 560f), frameCount: 10);

    // Hover outside -> no capture.
    guard.Evaluate(100f, 100f, anyMouseButtonDown: false, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 10,
        out bool eff, out bool changed);
    Expect(!eff && changed, "Initial outside hover should report capture=false with stateChanged=true.");
    guard.MarkApplied(eff);

    // Move inside SPEAR debug window -> capture turns ON once.
    guard.Evaluate(700f, 120f, anyMouseButtonDown: false, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 11,
        out eff, out changed);
    Expect(eff && changed && guard.SpearWantsCapture, "Hovering inside SPEAR window must capture pointer.");
    guard.MarkApplied(eff);

    // Start dragging title bar inside SPEAR window, then swipe cursor outside window rect while LMB held.
    guard.Evaluate(700f, 70f, anyMouseButtonDown: true, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 11,
        out eff, out changed);
    Expect(eff && guard.IsDragLatched, "LMB press inside SPEAR window must engage drag latch.");
    guard.Evaluate(200f, 300f, anyMouseButtonDown: true, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 12,
        out eff, out changed);
    Expect(eff && guard.IsDragLatched, "Fast drag outside window rect must stay captured until LMB release.");

    // Vanilla DM calls setMouseIsOverUIWindow(false) while SPEAR owns drag -> must stay true!
    guard.OnVanillaRequest(false, out bool vanillaEff, out bool invokeVanilla);
    Expect(vanillaEff && !invokeVanilla, "Vanilla DM release must not disable capture while SPEAR owns pointer.");

    // Release LMB outside window -> drag latch releases cleanly.
    guard.Evaluate(200f, 300f, anyMouseButtonDown: false, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 12,
        out eff, out changed);
    Expect(!eff && changed && !guard.IsDragLatched, "Releasing LMB outside window must release capture.");
    guard.MarkApplied(eff);

    // Dragging fullscreen map from outside across a SPEAR window must NOT hijack map pan.
    guard.Evaluate(200f, 300f, anyMouseButtonDown: true, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 12,
        out eff, out _);
    Expect(!eff, "Outside LMB press must not capture pointer.");
    guard.Evaluate(700f, 120f, anyMouseButtonDown: true, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 12,
        out eff, out _);
    Expect(!eff, "Dragging fullscreen map across a SPEAR window must not hijack map drag.");
    guard.Evaluate(700f, 120f, anyMouseButtonDown: false, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 12,
        out eff, out changed);
    Expect(eff && changed, "Releasing mouse over SPEAR window must resume SPEAR hover capture.");
    guard.MarkApplied(eff);

    // Moving from SPEAR window onto vanilla DM F10 window -> vanilla takes over without dropping capture.
    guard.OnVanillaRequest(true, out vanillaEff, out invokeVanilla);
    Expect(vanillaEff && !invokeVanilla, "Vanilla DM entering while already captured should keep capture without redundant call.");
    guard.Evaluate(50f, 80f, anyMouseButtonDown: false, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 12,
        out eff, out changed);
    Expect(eff && !changed && !guard.SpearWantsCapture, "Leaving SPEAR while vanilla DM wants capture must keep effective capture true.");

    // Pause menu opens -> SPEAR drops capture, vanilla drops capture.
    guard.OnVanillaRequest(false, out vanillaEff, out invokeVanilla);
    Expect(!vanillaEff && invokeVanilla, "When both vanilla and SPEAR release, capture must become false.");

    // Stale window registration auto-expires after >2 frames.
    guard.Evaluate(700f, 120f, anyMouseButtonDown: false, hotControlActive: false, blockedByPauseMenu: false, currentFrame: 16,
        out eff, out _);
    Expect(!eff && guard.ActiveWindowCount == 0, "Stale overlay rect must auto-expire so Noesis mouse is never stranded.");

    Console.WriteLine("PASS: overlay window IDs, screen clamping, F10 clearance, drag-latch & vanilla DM pointer handoff");
}

static void CheckOverlayWindowGuardAllocations()
{
    var guard = new OverlayPointerCaptureState();
    var box = new OverlayBox(630f, 60f, 540f, 560f);
    void RunLoop()
    {
        for (int i = 0; i < 50_000; i++)
        {
            guard.Register(OverlayWindowIds.EwDebug, box, i);
            guard.Evaluate(700f, 120f, false, false, false, i, out bool eff, out bool ch);
            if (ch) guard.MarkApplied(eff);
        }
    }
    RunLoop();
    long before = GC.GetAllocatedBytesForCurrentThread();
    RunLoop();
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(bytes == 0, $"OverlayPointerCaptureState hot path allocated {bytes} bytes.");
    Console.WriteLine($"PASS: overlay pointer capture 50k ticks ({bytes} bytes)");
}

static void CheckEwDbCompat()
{
    float[] legacyResist = { 0f, 0.25f, 0.5f, 0.74f, 0.9f, 0.99f };
    foreach (float r in legacyResist)
    {
        float db = -10f * (float)Math.Log10(1.0 - r);
        float back = EwDbCompat.JamResistanceDbToLegacy(db);
        Expect(Math.Abs(back - r) < 1e-4f, $"JamResistanceDb round-trip failed for r={r}, db={db}, back={back}");
    }
    Expect(EwDbCompat.JamResistanceDbToLegacy(1000f) == 1.0f, "Immune sentinel 1000 dB must map to 1.0.");
    Expect(EwDbCompat.JamResistanceDbToLegacy(30f) == 0.998f, "High finite resistance dB must clamp below 0.999 immunity sentinel.");
    Expect(EwDbCompat.JamResistanceDbToLegacy(-5f) == 0f, "Negative resistance dB must clamp to 0.");
    Expect(EwDbCompat.JamResistanceDbToLegacy(float.NaN) == 0f, "NaN resistance dB must return 0.");

    float[] legacyEff = { 0.1f, 0.5f, 1.0f, 2.0f, 10.0f };
    foreach (float e in legacyEff)
    {
        float db = 10f * (float)Math.Log10(e);
        float back = EwDbCompat.JamEffectivenessDbToLegacy(db);
        Expect(Math.Abs(back - e) < 1e-4f, $"JamEffectivenessDb round-trip failed for e={e}, db={db}, back={back}");
    }
    Expect(EwDbCompat.JamEffectivenessDbToLegacy(-1000f) == 0f, "Disabled effectiveness sentinel -1000 dB must map to 0.");
    Expect(EwDbCompat.JamEffectivenessDbToLegacy(-200f) == 0f, "Cutoff effectiveness -200 dB must map to 0.");
    Expect(EwDbCompat.JamEffectivenessDbToLegacy(float.NaN) == 0f, "NaN effectiveness dB must return 0.");
    Console.WriteLine("PASS: EwDbCompat dB-to-legacy round-trip and sentinel checks");
}

static void CheckUnitReferenceFormatting()
{
    Expect(UnitReferenceFormat.EscapeXml("A & B <C> \"D\" 'E'") == "A &amp; B &lt;C&gt; &quot;D&quot; &apos;E&apos;",
        "XML escaping must escape all 5 XML metacharacters for Noesis XAML.");

    Expect(UnitReferenceFormat.FormatRcsSqm(0.0005f) == "0.0005 m²", "Sub-0.001 m² formatting failed.");
    Expect(UnitReferenceFormat.FormatRcsSqm(0.005f) == "0.005 m²", "Sub-0.01 m² formatting failed.");
    Expect(UnitReferenceFormat.FormatRcsSqm(0.045f) == "0.05 m²", "Sub-0.1 m² formatting failed.");
    Expect(UnitReferenceFormat.FormatRcsSqm(2.5f) == "2.5 m²", "1-10 m² formatting failed.");
    Expect(UnitReferenceFormat.FormatRcsSqm(2500f) == "2,500 m²", "Large vessel m² formatting failed.");
    Expect(UnitReferenceFormat.FormatRcsSqm(float.NaN) == "—", "NaN RCS must format as em dash.");

    string cleanAir = UnitReferenceFormat.FormatAircraftRcsValue(
        cleanNoseSqm: 0.01f, cleanBeamSqm: 0.25f, isStealthAirframe: true,
        activeLoadoutName: "Default", loadedStoreNoseDeltaSqm: 0f, loadedStoreBeamDeltaSqm: 0f,
        externalStoreCount: 0, hasExternalStores: false);
    Expect(cleanAir.Contains("Low-Observable") && cleanAir.Contains("(clean)"),
        $"Unexpected clean stealth RCS label: {cleanAir}");

    string loadedAir = UnitReferenceFormat.FormatAircraftRcsValue(
        cleanNoseSqm: 1.5f, cleanBeamSqm: 4.0f, isStealthAirframe: false,
        activeLoadoutName: "Strike", loadedStoreNoseDeltaSqm: 1.0f, loadedStoreBeamDeltaSqm: 2.0f,
        externalStoreCount: 6, hasExternalStores: true);
    Expect(loadedAir.Contains("2.5 m²") && loadedAir.Contains("6.0 m²") && loadedAir.Contains("+6 stores"),
        $"Unexpected loaded aircraft RCS label: {loadedAir}");

    string vesselRcs = UnitReferenceFormat.FormatVesselRcsValue("Reduced RCS", 120f, 1500f);
    Expect(vesselRcs == "Reduced RCS · Bow ~120 m² / Beam ~1,500 m²", $"Unexpected vessel RCS: {vesselRcs}");

    var facts = new System.Collections.Generic.List<UnitReferenceFact>
    {
        new UnitReferenceFact("Look-Down", "12 nm"),
        new UnitReferenceFact("Band", "X-Band")
    };
    UnitReferenceFormat.RemoveFactByLabel(facts, "Look-Down");
    Expect(facts.Count == 1 && facts[0].Label == "Band", "RemoveFactByLabel failed to drop misleading row.");
    UnitReferenceFormat.UpsertFact(facts, "Band", "S-Band");
    Expect(facts.Count == 1 && facts[0].Value == "S-Band", "UpsertFact must overwrite existing label in place.");
    UnitReferenceFormat.UpsertFact(facts, "ECCM", "AESA (Very High ECCM)");
    Expect(facts.Count == 2, "UpsertFact must append new labels.");
    UnitReferenceFormat.UpsertFact(facts, "Empty", "   ");
    Expect(facts.Count == 2, "UpsertFact must ignore blank values.");

    var awacs = RadarProfile.Create(
        RadarAntennaKind.Pesa, RadarSignalClass.ModernDigitalPd, RfBand.S,
        is3D: true, isAwacs: true, maxElevationDeg: 25f);
    Expect(UnitReferenceFormat.FormatRadarElevation(in awacs).Contains("±25°"),
        "AWACS elevation must show zenith & nadir cone.");
    Expect(UnitReferenceFormat.FormatRadarTraits(in awacs, false).Contains("AWACS") &&
           UnitReferenceFormat.FormatRadarTraits(in awacs, false).Contains("Look-Down"),
        "AWACS PD radar traits missing expected badges.");

    string baseDesc = "Vanilla description & history.";
    var lines = new System.Collections.Generic.List<UnitReferenceFact>
    {
        new UnitReferenceFact("Seeker", "AESA Digital · X-Band"),
        new UnitReferenceFact("Gimbal", "±60°"),
        new UnitReferenceFact("Notes", "A < B & C > D")
    };
    string annotated = UnitReferenceFormat.FormatWeaponDescriptionWithSpearBlock(baseDesc, lines);
    Expect(annotated.StartsWith(baseDesc + "<LineBreak/><LineBreak/>"), "Weapon description must preserve vanilla text.");
    Expect(annotated.Contains("A &lt; B &amp; C &gt; D"), "Appended weapon lines must be XML-escaped.");
    string twice = UnitReferenceFormat.FormatWeaponDescriptionWithSpearBlock(annotated, lines);
    Expect(twice == annotated, "Weapon description block must be idempotent.");

    string sarh = UnitReferenceFormat.FormatSectionBlock(
        "SM-2MR Block I",
        UnitReferenceFormat.HeaderSarh,
        new System.Collections.Generic.List<UnitReferenceFact>
        {
            new UnitReferenceFact("Guidance", "Midcourse Datalink + Terminal Illum."),
            new UnitReferenceFact("Illuminator", "US/NATO X-Band CW")
        });
    Expect(sarh.Contains("Semi-Active Radar Homing") && !sarh.Contains("Post-Pitbull"),
        "SARH template must never contain Post-Pitbull DL.");
    Expect(UnitReferenceFormat.FormatSectionBlock(sarh, UnitReferenceFormat.HeaderSarh, lines) == sarh,
        "FormatSectionBlock must be idempotent per domain header.");
    string radarDesc = UnitReferenceFormat.FormatSectionBlock(
        "AN/SPY-1",
        UnitReferenceFormat.HeaderRadarSearch,
        new System.Collections.Generic.List<UnitReferenceFact>
        {
            new UnitReferenceFact("Array", "4-Face Fixed (cant 45°)")
        });
    Expect(radarDesc.Contains("Radar Characteristics") && radarDesc.Contains("4-Face Fixed"),
        "Sensor Reference Description block must render radar header and facts.");

    Expect(UnitReferenceFormat.FormatPostPitbullDatalink(PostPitbullDatalinkKind.TwoWayNetwork).Contains("CEC"),
        "Two-way post-pitbull DL label must mention CEC.");
    Expect(UnitReferenceFormat.FormatCicRole(CicDatalinkRole.Cooperative, 5).Contains("Cooperative"),
        "CIC Cooperative role label mismatch.");
    Expect(UnitReferenceFormat.FormatCicRole(CicDatalinkRole.Offline, 0) == "Local CIC Only",
        "CIC Offline role label mismatch.");
    Expect(UnitReferenceFormat.FormatChaffResistanceLabel(2.8f).StartsWith("High"),
        "High chaff rejection scale mismatch.");

    Console.WriteLine("PASS: Unit Reference card formatting, XML escaping, idempotency & override helpers");
}

static void CheckRcsBandMath()
{
    // X / Ku / K / Ka / Unknown stay at baseline 1.0x for every shape class
    foreach (StealthShapeClass shape in Enum.GetValues<StealthShapeClass>())
    {
        foreach (RfBand highBand in new[] { RfBand.Unknown, RfBand.X, RfBand.Ku, RfBand.K, RfBand.Ka })
        {
            Expect(MathF.Abs(RcsBandMath.GetAirframeBandMultiplier(shape, highBand) - 1.0f) < 1e-6f,
                $"Expected 1.0x baseline for {shape} in {highBand}.");
        }
    }

    // Conventional airframes/ships/missiles stay 1.0x across every band
    foreach (RfBand band in Enum.GetValues<RfBand>())
    {
        Expect(MathF.Abs(RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.None, band) - 1.0f) < 1e-6f,
            $"Conventional shape must remain 1.0x in {band}.");
    }

    // Monotonic low-band increase & tailed vs tailless vs reduced-LO ordering
    foreach (StealthShapeClass shape in new[] { StealthShapeClass.ReducedLo, StealthShapeClass.TaillessVlo, StealthShapeClass.TailedVlo })
    {
        float x = RcsBandMath.GetAirframeBandMultiplier(shape, RfBand.X);
        float c = RcsBandMath.GetAirframeBandMultiplier(shape, RfBand.C);
        float s = RcsBandMath.GetAirframeBandMultiplier(shape, RfBand.S);
        float l = RcsBandMath.GetAirframeBandMultiplier(shape, RfBand.L);
        float uhf = RcsBandMath.GetAirframeBandMultiplier(shape, RfBand.Uhf);
        float vhf = RcsBandMath.GetAirframeBandMultiplier(shape, RfBand.Vhf);
        Expect(x <= c && c <= s && s <= l && l <= uhf && uhf <= vhf,
            $"Band multiplier must grow monotonically as wavelength increases for {shape}.");
    }

    // Fallback vessel stealth tiering regression (#52): Medium Cold War frigates (e.g., Alvand 100 m^2 / 1,540 t)
    // must default to Conventional (0), not Stealth (2).
    Expect(RcsBandMath.ClassifyFallbackVesselStealthTier(100f, 1540f) == 0,
        "Alvand-class Medium frigate (100 m^2, 1,540 t) must classify as Conventional.");
    Expect(RcsBandMath.ClassifyFallbackVesselStealthTier(1000f, 4100f) == 0,
        "Perry-class SemiLarge frigate (1,000 m^2, 4,100 t) must classify as Conventional.");
    Expect(RcsBandMath.ClassifyFallbackVesselStealthTier(50f, 1200f) == 2,
        "Uncurated VLO corvette (50 m^2, 1,200 t) must classify as Stealth.");
    Expect(RcsBandMath.ClassifyFallbackVesselStealthTier(100f, 6000f) == 1,
        "Uncurated modern LO destroyer (100 m^2, 6,000 t) must classify as ReducedLO.");
    Expect(RcsBandMath.ClassifyFallbackVesselStealthTier(float.NaN, 1540f) == 0,
        "NaN RCS must safely fall back to Conventional.");

    foreach (RfBand lowBand in new[] { RfBand.C, RfBand.S, RfBand.L, RfBand.Uhf, RfBand.Vhf })
    {
        float red = RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.ReducedLo, lowBand);
        float tailless = RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TaillessVlo, lowBand);
        float tailed = RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TailedVlo, lowBand);
        Expect(red < tailless && tailless < tailed,
            $"Expected ReducedLo < TaillessVlo < TailedVlo in {lowBand} (got {red}, {tailless}, {tailed}).");
    }

    // Specific realism bounds (moderate L-band, stronger VHF/UHF resonance on tailed VLO)
    Expect(MathF.Abs(RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TailedVlo, RfBand.L) - 4.5f) < 1e-6f,
        "Tailed VLO L-band multiplier mismatch.");
    Expect(MathF.Abs(RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TaillessVlo, RfBand.L) - 2.2f) < 1e-6f,
        "Tailless VLO L-band multiplier mismatch.");
    Expect(MathF.Abs(RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TailedVlo, RfBand.Vhf) - 25.0f) < 1e-6f,
        "Tailed VLO VHF multiplier mismatch.");
    Expect(MathF.Abs(RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TaillessVlo, RfBand.Vhf) - 6.5f) < 1e-6f,
        "Tailless VLO VHF multiplier mismatch.");

    // Upstream BandRcsPatch yield guard (no double-multiplication)
    float yielded = RcsBandMath.ResolveEffectiveBandFactor(
        upstreamBandFactor: 8.0f,
        enableNativeBandScaling: true,
        shape: StealthShapeClass.TailedVlo,
        band: RfBand.Vhf,
        out bool usedUpstream);
    Expect(usedUpstream && MathF.Abs(yielded - 8.0f) < 1e-6f,
        "Must yield to upstream BandRcsPatch multiplier instead of double-multiplying.");

    float nativeApplied = RcsBandMath.ResolveEffectiveBandFactor(
        upstreamBandFactor: 1.0f,
        enableNativeBandScaling: true,
        shape: StealthShapeClass.TailedVlo,
        band: RfBand.L,
        out usedUpstream);
    Expect(!usedUpstream && MathF.Abs(nativeApplied - 4.5f) < 1e-6f,
        "Must apply native L-band factor when no upstream override is present.");

    float disabled = RcsBandMath.ResolveEffectiveBandFactor(
        upstreamBandFactor: 1.0f,
        enableNativeBandScaling: false,
        shape: StealthShapeClass.TailedVlo,
        band: RfBand.Vhf,
        out usedUpstream);
    Expect(!usedUpstream && MathF.Abs(disabled - 1.0f) < 1e-6f,
        "Config toggle off must suppress native band multiplier.");

    float disabledStillKeepsUpstream = RcsBandMath.ResolveEffectiveBandFactor(
        upstreamBandFactor: 6.0f,
        enableNativeBandScaling: false,
        shape: StealthShapeClass.TailedVlo,
        band: RfBand.Vhf,
        out usedUpstream);
    Expect(usedUpstream && MathF.Abs(disabledStillKeepsUpstream - 6.0f) < 1e-6f,
        "Disabling native scaling must still preserve upstream BandRcsPatch scaling.");

    // NaN/Infinity/non-positive safety
    float badUpstream = RcsBandMath.ResolveEffectiveBandFactor(
        upstreamBandFactor: float.NaN,
        enableNativeBandScaling: true,
        shape: StealthShapeClass.TaillessVlo,
        band: RfBand.L,
        out usedUpstream);
    Expect(!usedUpstream && MathF.Abs(badUpstream - 2.2f) < 1e-6f,
        "NaN upstream factor must fall back safely.");

    // Clean-airframe-only application check: stores & weapon bays must never be scaled
    float clean3D = 0.001f;
    float extBase = 1.50f;
    float bayBloom = 0.50f;
    float vhfFactor = RcsBandMath.GetAirframeBandMultiplier(StealthShapeClass.TailedVlo, RfBand.Vhf);
    float combined = clean3D * vhfFactor + extBase + bayBloom;
    Expect(MathF.Abs(combined - 2.025f) < 1e-5f,
        $"Expected clean-only scaling 2.025 m², got {combined}.");

    // Legacy 8-column CSV fallback inference & string parser
    Expect(RcsBandMath.TryParseStealthShape("TaillessVlo", out StealthShapeClass s1) && s1 == StealthShapeClass.TaillessVlo,
        "Failed parsing TaillessVlo.");
    Expect(RcsBandMath.TryParseStealthShape("flying-wing", out _) == false,
        "Unexpected parse match.");
    Expect(RcsBandMath.TryParseStealthShape("FlyingWing", out StealthShapeClass s2) && s2 == StealthShapeClass.TaillessVlo,
        "Failed parsing FlyingWing alias.");
    Expect(RcsBandMath.InferStealthShape("b-2", true, "bomber") == StealthShapeClass.TaillessVlo,
        "Legacy fallback must infer b-2 as TaillessVlo.");
    Expect(RcsBandMath.InferStealthShape("custom_uav", true, "tailless stealth drone") == StealthShapeClass.TaillessVlo,
        "Legacy fallback must infer tailless note as TaillessVlo.");
    Expect(RcsBandMath.InferStealthShape("f-35", true, "fighter") == StealthShapeClass.TailedVlo,
        "Legacy fallback must infer f-35 as TailedVlo.");
    Expect(RcsBandMath.InferStealthShape("rafale", false, "reduced-rcs") == StealthShapeClass.ReducedLo,
        "Legacy fallback must infer reduced-rcs note as ReducedLo.");
    Expect(RcsBandMath.InferStealthShape("f-15", false, "clean airframe") == StealthShapeClass.None,
        "Legacy fallback must infer conventional fighter as None (must not match 'ram' inside 'airframe').");
    Expect(RcsBandMath.InferStealthShape("fa-18e", false, "Super Hornet clean airframe (cant inlets + RAM)") == StealthShapeClass.ReducedLo,
        "Legacy fallback must infer standalone RAM token as ReducedLo.");
    Expect(RcsBandMath.InferStealthShape("f-16cm", false, "Have Glass V treated") == StealthShapeClass.ReducedLo,
        "Legacy fallback must infer Have Glass note as ReducedLo.");

    // Zero-allocation hot-path verification
    float Acc()
    {
        float sum = 0f;
        for (int i = 0; i < 100_000; i++)
        {
            sum += RcsBandMath.ResolveEffectiveBandFactor(1.0f, true, StealthShapeClass.TailedVlo, RfBand.L, out _);
        }
        return sum;
    }
    Acc();
    long before = GC.GetAllocatedBytesForCurrentThread();
    float total = Acc();
    long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(total > 0f && alloc == 0, $"RcsBandMath hot loop allocated {alloc} bytes.");

    // Verify FormatBandLabel matches Radar UI labels
    Expect(RcsBandMath.FormatBandLabel(RfBand.Vhf) == "VHF-Band" &&
           RcsBandMath.FormatBandLabel(RfBand.Uhf) == "UHF-Band" &&
           RcsBandMath.FormatBandLabel(RfBand.L) == "L-Band" &&
           RcsBandMath.FormatBandLabel(RfBand.X) == "X-Band",
        "Band label formatting mismatch.");

    // Verify bundled aircraft_clean_baselines.csv parses cleanly & tags expected shapes
    string csvPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "data", "rcs_tables", "aircraft_clean_baselines.csv"));
    if (System.IO.File.Exists(csvPath))
    {
        int taillessCount = 0;
        int tailedCount = 0;
        int reducedCount = 0;
        foreach (string raw in System.IO.File.ReadAllLines(csvPath))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("Pattern,", StringComparison.OrdinalIgnoreCase))
                continue;
            string[] cols = line.Split(',');
            Expect(cols.Length >= 9, $"CSV row missing StealthShape column: {line}");
            Expect(RcsBandMath.TryParseStealthShape(cols[8], out StealthShapeClass rowShape),
                $"Invalid StealthShape '{cols[8]}' in row: {line}");
            if (rowShape == StealthShapeClass.TaillessVlo) taillessCount++;
            else if (rowShape == StealthShapeClass.TailedVlo) tailedCount++;
            else if (rowShape == StealthShapeClass.ReducedLo) reducedCount++;
        }
        Expect(taillessCount == 4 && tailedCount == 6 && reducedCount == 10,
            $"Unexpected CSV stealth shape counts: tailless={taillessCount}, tailed={tailedCount}, reduced={reducedCount}.");
    }

    Console.WriteLine("PASS: RCS frequency-band scaling, tailed/tailless differentiation, BandRcsPatch yield, CSV schema & zero-GC");
}

static void CheckSubmodelTankRcsHelper()
{
    string[] positiveTanks = { "FuelTank_600", "FuelTanks_370", "Fuel_Tank", "Fuel_Tanks" };
    foreach (string part in positiveTanks)
    {
        Expect(SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
            fuelTanksDropped: false, partName: part,
            hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: false,
            hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
            $"Active unhidden submodel-only tank '{part}' must be counted when extra loadout fuel is present.");
    }

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "FuelTank_600",
        hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: false,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: false),
        "Submodel tank must NOT be counted when hasExtraLoadoutFuel is false.");

    string[] rejectedParts =
    {
        // Y-20A/B armored cargo tanks
        "CargoTank1", "CargoTank1_Turret", "CargoTank1_Gun", "CargoTank1_Barrel", "CargoTank2",
        // Buccaneer S.2B internal bomb-bay fuel tank
        "Bay_tank", "Internal_Tank",
        // F/A-18E/F, KF-21, FA-50 pylons and tiny hanging brackets
        "fule_tank_point", "f18_fuletank_Hanging", "f-18_fuletank_Hanging",
        // Pylons, racks, adapters
        "Tank_Pylon_l", "Fueltanks_Pylons", "Tank_Rack", "Tank_Adapter",
        // Tanker hardware & doors/probes
        "Tanker_Pod", "Tanker_Boom", "Tanker_Hose", "Tank_Door", "Tank_Probe", "Tank_Hatch"
    };
    foreach (string part in rejectedParts)
    {
        Expect(SubmodelTankRcsHelper.IsNonDropTankSubmodelName(part),
            $"Expected '{part}' to be rejected by IsNonDropTankSubmodelName.");
        Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
            fuelTanksDropped: false, partName: part,
            hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: false,
            hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
            $"Workshop/non-drop-tank submodel '{part}' must NOT be counted even when extra loadout fuel is present.");
    }

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "Drop_Tanks",
        hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: false,
        hasHardpointFuelTank: true, hasExtraLoadoutFuel: true),
        "Submodel tank must NOT be counted when a hardpoint fuel tank already exists (prevents F-14A/F-4J double-counting).");

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: true, partName: "Fueltank_left",
        hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: false,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
        "Submodel tank must NOT be counted after _fuelTanksDropped is true.");

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "Fueltank_left",
        hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: false, isHiddenByLoadout: false,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
        "Inactive submodel tank (e.g. after JettisonTankParts) must NOT be counted.");

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "Fueltank_left",
        hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: true,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
        "Loadout-hidden submodel tank must NOT be counted.");

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "Fueltank_left",
        hasDictionaryEntry: false, isObjectAlive: false, isActiveSelf: true, isHiddenByLoadout: false,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
        "Missing dictionary entry must NOT be counted.");

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "Fueltank_left",
        hasDictionaryEntry: true, isObjectAlive: false, isActiveSelf: true, isHiddenByLoadout: false,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
        "Destroyed/null submodel GameObject must NOT be counted.");

    Expect(!SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(
        fuelTanksDropped: false, partName: "   ",
        hasDictionaryEntry: true, isObjectAlive: true, isActiveSelf: true, isHiddenByLoadout: false,
        hasHardpointFuelTank: false, hasExtraLoadoutFuel: true),
        "Whitespace part name must NOT be counted.");

    Expect(SubmodelTankRcsHelper.ShouldRecomputeAfterDropTankEvent(isAirUnit: true, fuelTanksDropped: true),
        "Air unit with dropped tanks must trigger RCS recompute.");
    Expect(!SubmodelTankRcsHelper.ShouldRecomputeAfterDropTankEvent(isAirUnit: true, fuelTanksDropped: false),
        "Early-returned DropFueltanks / un-dropped LoadDropTankState must NOT recompute.");
    Expect(!SubmodelTankRcsHelper.ShouldRecomputeAfterDropTankEvent(isAirUnit: false, fuelTanksDropped: true),
        "Non-air unit must NOT trigger submodel drop-tank RCS recompute.");

    Expect(SubmodelTankRcsHelper.DefaultNoseRcs == 0.35f &&
           SubmodelTankRcsHelper.DefaultBroadsideRcs == 1.25f &&
           SubmodelTankRcsHelper.DefaultPylonCavityFloor == 0.20f,
        "Default submodel tank RCS constants must match RcsTables built-in Drop Tank rule.");

    // Warmup + zero-GC verification
    int counted = 0;
    for (int i = 0; i < 100; i++)
        if (SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(false, "FuelTank_600", true, true, true, false, false, true)) counted++;
    long before = GC.GetAllocatedBytesForCurrentThread();
    counted = 0;
    for (int i = 0; i < 10_000; i++)
        if (SubmodelTankRcsHelper.ShouldCountSubmodelTankPart(false, "FuelTank_600", true, true, true, false, false, true)) counted++;
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(counted == 10_000 && bytes == 0, $"SubmodelTankRcsHelper allocated {bytes} bytes over 10k calls.");

    Console.WriteLine($"PASS: submodel drop-tank RCS gating, Workshop guards, extra-fuel check, anti-double-count & zero-GC ({bytes} bytes)");
}

static void CheckCompositeKeyTable()
{
    var table = new CompositeKeyTable<int>(32, indexHighKey: true);
    int[] highs = { int.MinValue, -17, 0, 42, int.MaxValue };
    int[] lows = { int.MinValue, -5, 0, 1001, int.MaxValue };

    for (int i = 0; i < highs.Length; i++)
    {
        for (int j = 0; j < lows.Length; j++)
        {
            table.Set(highs[i], lows[j], i * 100 + j);
        }
    }
    Expect(table.Count == 25, $"Expected 25 entries, got {table.Count}.");

    // Overwrite existing key without mutating indexes.
    table.Set(int.MinValue, int.MaxValue, 999);
    Expect(table.Count == 25 && table.TryGetValue(int.MinValue, int.MaxValue, out int ov) && ov == 999,
        "Overwrite must preserve count and update value.");

    // TryGetKeysForLowKey returns all 5 highs for low=0.
    Expect(table.TryGetKeysForLowKey(0, out var lowKeys) && lowKeys != null && lowKeys.Count == 5,
        "Expected 5 indexed keys for lowKey=0.");

    // Remove single entry.
    Expect(table.Remove(0, 0) && !table.Remove(0, 0) && table.Count == 24,
        "Single remove must succeed once and be idempotent.");

    // RemoveByLowKey & duplicate idempotency.
    Expect(table.RemoveByLowKey(0) == 4 && table.Count == 20, "RemoveByLowKey(0) must remove remaining 4 entries.");
    Expect(table.RemoveByLowKey(0) == 0 && table.Count == 20, "Duplicate RemoveByLowKey(0) must return 0.");

    // RemoveByHighKey & duplicate idempotency.
    Expect(table.RemoveByHighKey(int.MinValue) == 4 && table.Count == 16, "RemoveByHighKey(MinValue) must remove 4 entries.");
    Expect(table.RemoveByHighKey(int.MinValue) == 0 && table.Count == 16, "Duplicate RemoveByHighKey(MinValue) must return 0.");

    // Clear and reuse.
    table.Clear();
    Expect(table.Count == 0 && !table.TryGetKeysForLowKey(1001, out _), "Clear must empty entries and secondary indexes.");
    table.Set(7, 9, 123);
    Expect(table.Count == 1 && table.TryGetValue(7, 9, out int reused) && reused == 123, "Table must be reusable after Clear.");

    // indexHighKey: false mode.
    var lowOnly = new CompositeKeyTable<double>(16, indexHighKey: false);
    lowOnly.Set(1, 50, 1.5);
    lowOnly.Set(2, 50, 2.5);
    Expect(lowOnly.RemoveByHighKey(1) == 0 && lowOnly.Count == 2, "RemoveByHighKey must be a no-op when unindexed.");
    Expect(lowOnly.RemoveByLowKey(50) == 2 && lowOnly.Count == 0, "RemoveByLowKey must still remove all entries.");

    // Zero-GC steady state check (100k updates + lookups on existing keys).
    table.Clear();
    for (int r = 1; r <= 8; r++)
        for (int t = 1; t <= 8; t++)
            table.Set(r, t, r + t);
    int sink = 0;
    for (int i = 0; i < 1000; i++)
    {
        int r = (i & 7) + 1;
        int t = ((i >> 3) & 7) + 1;
        table.Set(r, t, i);
        if (table.TryGetValue(r, t, out int v)) sink += v;
    }
    long before = GC.GetAllocatedBytesForCurrentThread();
    sink = 0;
    for (int i = 0; i < 100_000; i++)
    {
        int r = (i & 7) + 1;
        int t = ((i >> 3) & 7) + 1;
        table.Set(r, t, i);
        if (table.TryGetValue(r, t, out int v)) sink += v;
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(sink != 0 && bytes == 0, $"CompositeKeyTable steady-state allocated {bytes} bytes.");

    // Wave-churn regression: 500 distinct (low, high) pairs (> old 256 pool cap, <= 2048) must allocate 0 B after warmup.
    var waveTable = new CompositeKeyTable<int>(600, indexHighKey: true);
    for (int wave = 0; wave < 2; wave++)
    {
        for (int k = 1; k <= 500; k++)
            waveTable.Set(k + 10_000, k, wave * 1000 + k);
        for (int k = 1; k <= 500; k++)
            waveTable.RemoveByLowKey(k);
    }
    long waveBefore = GC.GetAllocatedBytesForCurrentThread();
    int waveRemoved = 0;
    for (int wave = 0; wave < 5; wave++)
    {
        for (int k = 1; k <= 500; k++)
            waveTable.Set(k + 10_000, k, wave * 1000 + k);
        for (int k = 1; k <= 500; k++)
            waveRemoved += waveTable.RemoveByLowKey(k);
    }
    long waveBytes = GC.GetAllocatedBytesForCurrentThread() - waveBefore;
    Expect(waveRemoved == 2500 && waveTable.Count == 0 && waveBytes == 0,
        $"CompositeKeyTable 500-key wave churn allocated {waveBytes} bytes (removed={waveRemoved}, count={waveTable.Count}).");

    // Timing sanity check: single-lookup Set on existing keys vs raw Dictionary<long, int>.
    var rawDict = new System.Collections.Generic.Dictionary<long, int>(64);
    for (int r = 1; r <= 8; r++)
        for (int t = 1; t <= 8; t++)
            rawDict[CompositeKeyTable<int>.Pack(r, t)] = r + t;
    var swTable = System.Diagnostics.Stopwatch.StartNew();
    for (int i = 0; i < 200_000; i++)
        table.Set((i & 7) + 1, ((i >> 3) & 7) + 1, i);
    swTable.Stop();
    var swRaw = System.Diagnostics.Stopwatch.StartNew();
    for (int i = 0; i < 200_000; i++)
        rawDict[CompositeKeyTable<int>.Pack((i & 7) + 1, ((i >> 3) & 7) + 1)] = i;
    swRaw.Stop();
    double ratio = swRaw.ElapsedTicks > 0 ? (double)swTable.ElapsedTicks / swRaw.ElapsedTicks : 1.0;

    Console.WriteLine($"PASS: CompositeKeyTable indexing, idempotency, edge keys, clear, 100k zero-GC ({bytes} B), 500-key wave churn ({waveBytes} B), Set/Dict ratio {ratio:F2}x");
}

static void CheckRadarChaffMathCullingParity()
{
    var rng = new Random(75001);
    float uPerM = SpearUnits.UnityPerMeter;
    float uPerKt = SpearUnits.UnityPerSecPerKnot;
    const float TwoRearthInv = 1f / (2f * SpearUnits.EarthRadiusRadarMeters);
    const float RadToDeg = 180f / MathF.PI;

    static float RefChord(Vec3 startPosM, Vec3 endPosM, Vec3 cloudPosM, float rH, float rV, float exclM)
    {
        float sx = startPosM.X, sy = MathF.Max(0f, startPosM.Y), sz = startPosM.Z;
        float dx = endPosM.X - sx, dy = MathF.Max(0f, endPosM.Y) - sy, dz = endPosM.Z - sz;
        float rayLen = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        if (!float.IsFinite(rayLen) || rayLen < 1.0f) return 0f;
        float tMax = exclM > 0f ? Math.Clamp((rayLen - exclM) / rayLen, 0f, 1f) : 1f;
        if (tMax <= 1e-5f) return 0f;
        float ox = (sx - cloudPosM.X) / rH, oy = (sy - MathF.Max(0f, cloudPosM.Y)) / rV, oz = (sz - cloudPosM.Z) / rH;
        float ux = dx / rH, uy = dy / rV, uz = dz / rH;
        float a = ux * ux + uy * uy + uz * uz;
        if (a <= 1e-12f || !float.IsFinite(a)) return 0f;
        float b = ox * ux + oy * uy + oz * uz;
        float c = ox * ox + oy * oy + oz * oz - 1f;
        float disc = b * b - a * c;
        if (disc <= 0f || !float.IsFinite(disc)) return 0f;
        float sd = MathF.Sqrt(disc);
        float t0 = MathF.Max(0f, (-b - sd) / a);
        float t1 = MathF.Min(tMax, (-b + sd) / a);
        if (dy < -1e-5f) t1 = MathF.Min(t1, -sy / dy);
        else if (dy > 1e-5f) t0 = MathF.Max(t0, -sy / dy);
        return t1 > t0 ? (t1 - t0) * rayLen : 0f;
    }

    static float RefOneWay(PassiveChaffCloudSnapshot[] clouds, int n, Vec3 sU, Vec3 eU, RfBand band, float exclMargin)
    {
        float bw = RadarChaffMath.GetBandWeight(band);
        if (!(bw > 0f)) return 0f;
        float mPerU = SpearUnits.MetersPerUnity;
        Vec3 sM = new Vec3(sU.X * mPerU, MathF.Max(0f, sU.Y * mPerU), sU.Z * mPerU);
        Vec3 eM = new Vec3(eU.X * mPerU, MathF.Max(0f, eU.Y * mPerU), eU.Z * mPerU);
        float db = 0f;
        for (int i = 0; i < n; i++)
        {
            ref readonly var c = ref clouds[i];
            if (!c.IsEligible) continue;
            Vec3 cM = new Vec3(c.PositionU.X * mPerU, MathF.Max(0f, c.PositionU.Y * mPerU), c.PositionU.Z * mPerU);
            float chord = RefChord(sM, eM, cM, c.HorizontalRadiusMeters, c.VerticalHalfHeightMeters, exclMargin > 0f ? c.HorizontalRadiusMeters + exclMargin : 0f);
            if (chord <= 0f) continue;
            db += RadarChaffMath.ComputeOneWayCloudAttenDb(c.EffectiveRcsSqm, c.HorizontalRadiusMeters, c.VerticalHalfHeightMeters, chord, bw, cM.Y);
            if (db >= 16f) return 16f;
        }
        return Math.Clamp(db, 0f, 16f);
    }

    static RadarChaffEval RefMono(in RadarProfile profile, PassiveChaffCloudSnapshot[] clouds, int n, Vec3 sU, Vec3 sVelU, Vec3 tU, Vec3 tVelU, float beamW, float gateM)
    {
        RfBand band = RadarChaffMath.ResolveEffectiveBand(in profile);
        float bw = RadarChaffMath.GetBandWeight(band);
        if (!(bw > 0f)) return RadarChaffEval.Neutral;
        float mPerU = SpearUnits.MetersPerUnity;
        Vec3 sM = new Vec3(sU.X * mPerU, MathF.Max(0f, sU.Y * mPerU), sU.Z * mPerU);
        Vec3 tM = new Vec3(tU.X * mPerU, MathF.Max(0f, tU.Y * mPerU), tU.Z * mPerU);
        float tDx = tM.X - sM.X, tDy = tM.Y - sM.Y, tDz = tM.Z - sM.Z;
        float rT = MathF.Sqrt(tDx * tDx + tDy * tDy + tDz * tDz);
        if (rT < 1f) return RadarChaffEval.Neutral;
        float tH = MathF.Sqrt(tDx * tDx + tDz * tDz);
        float tEl = tH > 0.1f ? (MathF.Atan2(tDy, tH) - tH * TwoRearthInv) * RadToDeg : (tDy >= 0f ? 90f : -90f);
        float tHx = tH > 0.1f ? tDx / tH : 0f, tHz = tH > 0.1f ? tDz / tH : 0f;
        float halfBw = Math.Clamp(beamW, 0.5f, 90f) * 0.5f;
        float slGain = RadarChaffMath.GetSidelobeLinearGain(in profile);
        float safeGate = MathF.Max(25f, gateM);
        bool fan2D = !profile.Is3D && profile.Antenna != RadarAntennaKind.Pesa && profile.Antenna != RadarAntennaKind.Aesa;
        float fanMaxEl = profile.MaxElevationDeg > 5f ? profile.MaxElevationDeg : 45f;
        float sVx = sVelU.X * mPerU, sVy = sVelU.Y * mPerU, sVz = sVelU.Z * mPerU;
        float vrT = ((tVelU.X * mPerU - sVx) * tDx + (tVelU.Y * mPerU - sVy) * tDy + (tVelU.Z * mPerU - sVz) * tDz) / rT;
        float cn = 0f, twoWayDb = 0f;
        int hits = 0;
        for (int i = 0; i < n; i++)
        {
            ref readonly var cl = ref clouds[i];
            if (!cl.IsEligible) continue;
            Vec3 cM = new Vec3(cl.PositionU.X * mPerU, MathF.Max(0f, cl.PositionU.Y * mPerU), cl.PositionU.Z * mPerU);
            float cDx = cM.X - sM.X, cDy = cM.Y - sM.Y, cDz = cM.Z - sM.Z;
            float rC = MathF.Sqrt(cDx * cDx + cDy * cDy + cDz * cDz);
            if (twoWayDb < 24f)
            {
                float ch = RefChord(sM, tM, cM, cl.HorizontalRadiusMeters, cl.VerticalHalfHeightMeters, 0f);
                if (ch > 0f)
                {
                    hits++;
                    twoWayDb = MathF.Min(24f, twoWayDb + 2f * RadarChaffMath.ComputeOneWayCloudAttenDb(cl.EffectiveRcsSqm, cl.HorizontalRadiusMeters, cl.VerticalHalfHeightMeters, ch, bw, cM.Y));
                }
            }
            if (rC < 1f || cn >= 250f || rT < rC - safeGate) continue;
            bool inAz, inEl;
            if (RadarChaffMath.ComputeCloudElevationBoundsDeg(in sM, in cM, cl.VerticalHalfHeightMeters, out float botEl, out float topEl, out float cH))
            {
                float cAzHalf = MathF.Asin(Math.Clamp(cl.HorizontalRadiusMeters / cH, 0f, 1f)) * RadToDeg;
                if (tH > 0.1f)
                {
                    float dotH = Math.Clamp(tHx * (cDx / cH) + tHz * (cDz / cH), -1f, 1f);
                    inAz = MathF.Acos(dotH) * RadToDeg <= halfBw + cAzHalf;
                }
                else inAz = cH <= cl.HorizontalRadiusMeters;
                inEl = fan2D ? (botEl <= fanMaxEl && topEl >= -10f) : (tEl >= botEl - halfBw && tEl <= topEl + halfBw);
            }
            else
            {
                inAz = tH <= cl.HorizontalRadiusMeters;
                inEl = MathF.Abs(tEl) >= (90f - MathF.Max(15f, halfBw));
            }
            float angGain = (inAz && inEl) ? 1f : slGain;
            float vrC = ((cl.VelocityU.X * mPerU - sVx) * cDx + (cl.VelocityU.Y * mPerU - sVy) * cDy + (cl.VelocityU.Z * mPerU - sVz) * cDz) / rC;
            float dopp = RadarChaffMath.ComputeDopplerClutterFactor(profile.SignalClass, (vrT - vrC) * SpearUnits.KnotsPerMps);
            float stc = 250f / (rC + 250f);
            float nearCn = 0.055f * stc * stc * stc;
            float win = safeGate + cl.HorizontalRadiusMeters;
            float sep = MathF.Abs(rT - rC);
            float sameCs = (inAz && inEl && sep <= win) ? 0.012f * (1f - sep / MathF.Max(1f, win)) : 0f;
            float contrib = (nearCn + sameCs) * cl.EffectiveRcsSqm * bw * angGain * dopp;
            if (contrib > 0f && float.IsFinite(contrib)) cn = MathF.Min(250f, cn + contrib);
        }
        float cMult = Math.Clamp(cn > 0f ? MathF.Pow(1f + cn, -0.25f) : 1f, 0.10f, 1f);
        float aMult = Math.Clamp(twoWayDb > 0f ? MathF.Pow(10f, -twoWayDb / 40f) : 1f, 0.10f, 1f);
        return new RadarChaffEval(cn, cMult, twoWayDb, aMult, cMult < 0.98f || aMult < 0.98f, hits);
    }

    RadarAntennaKind[] antennas = { RadarAntennaKind.Mechanical2D, RadarAntennaKind.Mechanical3D, RadarAntennaKind.Pesa, RadarAntennaKind.Aesa };
    RadarSignalClass[] classes = { RadarSignalClass.NonCoherentPulse, RadarSignalClass.Mti, RadarSignalClass.EarlyPulseDoppler, RadarSignalClass.ModernDigitalPd };
    RfBand[] bands = { RfBand.S, RfBand.C, RfBand.X, RfBand.Ku };
    PassiveChaffCloudSnapshot[] clouds = new PassiveChaffCloudSnapshot[8];
    float maxOneWayDelta = 0f, maxCnDelta = 0f, maxDbDelta = 0f, maxMultDelta = 0f;

    for (int trial = 0; trial < 5000; trial++)
    {
        var profile = RadarProfile.Create(antennas[trial & 3], classes[(trial >> 2) & 3], bands[(trial >> 4) & 3]);
        Vec3 sU = new Vec3((float)(rng.NextDouble() * 4000 - 2000) * uPerM, (float)(rng.NextDouble() * 120) * uPerM, (float)(rng.NextDouble() * 4000 - 2000) * uPerM);
        bool zenithCase = (trial % 50) == 0;
        Vec3 tU = zenithCase
            ? new Vec3(sU.X + 0.02f * uPerM, sU.Y + (float)(200 + rng.NextDouble() * 5000) * uPerM, sU.Z + 0.02f * uPerM)
            : new Vec3(sU.X + (float)(rng.NextDouble() * 30000 - 15000) * uPerM, (float)(rng.NextDouble() * 4000) * uPerM, sU.Z + (float)(rng.NextDouble() * 30000 - 15000) * uPerM);
        Vec3 sVel = new Vec3((float)(rng.NextDouble() * 40 - 20) * uPerKt, 0f, (float)(rng.NextDouble() * 40 - 20) * uPerKt);
        Vec3 tVel = new Vec3((float)(rng.NextDouble() * 800 - 400) * uPerKt, 0f, (float)(rng.NextDouble() * 800 - 400) * uPerKt);
        float beamW = 0.8f + (float)rng.NextDouble() * 30f;
        float gateM = RadarChaffMath.ResolveRangeGateHalfMeters(profile.SignalClass);

        int nClouds = 1 + (trial % clouds.Length);
        for (int c = 0; c < nClouds; c++)
        {
            Vec3 cPos;
            if (c == 0 && (trial % 25) == 0)
            {
                // Overhead cloud right on top of radar mast (cHoriz < 1 m).
                cPos = new Vec3(sU.X + 0.3f * uPerM, sU.Y + (float)(10 + rng.NextDouble() * 200) * uPerM, sU.Z + 0.3f * uPerM);
            }
            else if (c == 0 && (trial % 3) == 0)
            {
                // Along ray (including behind-start / near-target / sea-clamped).
                float frac = (float)(rng.NextDouble() * 1.4 - 0.2);
                cPos = new Vec3(
                    sU.X + (tU.X - sU.X) * frac + (float)(rng.NextDouble() * 120 - 60) * uPerM,
                    MathF.Max(0f, sU.Y + (tU.Y - sU.Y) * frac + (float)(rng.NextDouble() * 60 - 30) * uPerM),
                    sU.Z + (tU.Z - sU.Z) * frac + (float)(rng.NextDouble() * 120 - 60) * uPerM);
            }
            else
            {
                cPos = new Vec3(
                    sU.X + (float)(rng.NextDouble() * 24000 - 12000) * uPerM,
                    (float)(rng.NextDouble() * 1500) * uPerM,
                    sU.Z + (float)(rng.NextDouble() * 24000 - 12000) * uPerM);
            }
            float rH = 60f + (float)rng.NextDouble() * 220f;
            float rV = 25f + (float)rng.NextDouble() * 80f;
            float rcs = 25f + (float)rng.NextDouble() * 7000f;
            Vec3 cVel = new Vec3((float)(rng.NextDouble() * 30 - 15) * uPerKt, 0f, (float)(rng.NextDouble() * 30 - 15) * uPerKt);
            clouds[c] = new PassiveChaffCloudSnapshot(c + 1, cPos, cVel, rcs, rcs, rH, rV, 2f, RfCountermeasureKind.PassiveShipChaff);
        }

        float excl = (trial % 2) == 0 ? 0f : 150f;
        float opt1 = RadarChaffMath.EvaluateOneWayPathAttenuationDb(clouds, nClouds, in sU, in tU, profile.Band, excl);
        float ref1 = RefOneWay(clouds, nClouds, sU, tU, profile.Band, excl);
        float d1 = MathF.Abs(opt1 - ref1);
        if (d1 > maxOneWayDelta) maxOneWayDelta = d1;

        var optM = RadarChaffMath.EvaluateMonostatic(in profile, clouds, nClouds, in sU, in sVel, in tU, in tVel, beamW, gateM);
        var refM = RefMono(in profile, clouds, nClouds, sU, sVel, tU, tVel, beamW, gateM);
        float dCn = MathF.Abs(optM.ClutterToNoiseRatio - refM.ClutterToNoiseRatio);
        float dDb = MathF.Abs(optM.TwoWayPathAttenDb - refM.TwoWayPathAttenDb);
        float dMul = MathF.Abs(optM.CombinedRangeMultiplier - refM.CombinedRangeMultiplier);
        if (dCn > maxCnDelta) maxCnDelta = dCn;
        if (dDb > maxDbDelta) maxDbDelta = dDb;
        if (dMul > maxMultDelta) maxMultDelta = dMul;

        Expect(d1 <= 1e-4f && dDb <= 1e-4f && dCn <= 1e-3f && dMul <= 1e-4f && optM.IntersectingCloudCount == refM.IntersectingCloudCount,
            $"Chaff culling parity mismatch on trial {trial}: d1={d1:E2}, dDb={dDb:E2}, dCn={dCn:E2}, dMul={dMul:E2}, hits={optM.IntersectingCloudCount}/{refM.IntersectingCloudCount}");
    }

    // 50k zero-GC check on culled RadarChaffMath.
    var gcProf = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.X);
    Vec3 gcS = new Vec3(0f, 25f * uPerM, 0f);
    Vec3 gcT = new Vec3(20000f * uPerM, 50f * uPerM, 0f);
    Vec3 gcV = new Vec3(-200f * uPerKt, 0f, 0f);
    PassiveChaffCloudSnapshot[] gcClouds =
    {
        new PassiveChaffCloudSnapshot(1, new Vec3(-2000f * uPerM, 40f * uPerM, 500f * uPerM), default, 4200f, 4200f, 150f, 45f, 2f, RfCountermeasureKind.PassiveShipChaff),
        new PassiveChaffCloudSnapshot(2, new Vec3(10000f * uPerM, 40f * uPerM, 8000f * uPerM), default, 4200f, 4200f, 150f, 45f, 2f, RfCountermeasureKind.PassiveShipChaff),
        new PassiveChaffCloudSnapshot(3, new Vec3(5000f * uPerM, 40f * uPerM, 0f), default, 4200f, 4200f, 150f, 45f, 2f, RfCountermeasureKind.PassiveShipChaff)
    };
    float gcSink = 0f;
    for (int i = 0; i < 100; i++)
    {
        gcSink += RadarChaffMath.EvaluateOneWayPathAttenuationDb(gcClouds, 3, in gcS, in gcT, RfBand.X, 150f);
        gcSink += RadarChaffMath.EvaluateMonostatic(in gcProf, gcClouds, 3, in gcS, default, in gcT, in gcV, 2f, 80f).CombinedRangeMultiplier;
    }
    long before = GC.GetAllocatedBytesForCurrentThread();
    gcSink = 0f;
    for (int i = 0; i < 50_000; i++)
    {
        gcSink += RadarChaffMath.EvaluateOneWayPathAttenuationDb(gcClouds, 3, in gcS, in gcT, RfBand.X, 150f);
        gcSink += RadarChaffMath.EvaluateMonostatic(in gcProf, gcClouds, 3, in gcS, default, in gcT, in gcV, 2f, 80f).CombinedRangeMultiplier;
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(gcSink > 0f && bytes == 0, $"RadarChaffMath culled loop allocated {bytes} bytes.");
    Console.WriteLine($"PASS: RadarChaffMath culling parity (5k trials, max1Way={maxOneWayDelta:E2}, maxDb={maxDbDelta:E2}, maxCn={maxCnDelta:E2}, maxMult={maxMultDelta:E2}) & 50k zero-GC ({bytes} bytes)");
}

static void CheckAiSafetyMath()
{
    // EMCON radar enable gating
    Expect(AiSafetyMath.ShouldAllowStateRadarEnable(false, false), "Radar should enable when neither EMCON nor excluded.");
    Expect(!AiSafetyMath.ShouldAllowStateRadarEnable(true, false), "Radar must stay off under Emcon.Value.");
    Expect(!AiSafetyMath.ShouldAllowStateRadarEnable(false, true), "Radar must stay off under _excludeFromAIRadarRoutine.");
    Expect(!AiSafetyMath.ShouldAllowStateRadarEnable(true, true), "Radar must stay off when both flags set.");

    // Player speed lock protection
    Expect(AiSafetyMath.ShouldAllowStateSpeedChange(false, false), "AI aircraft may change speed.");
    Expect(AiSafetyMath.ShouldAllowStateSpeedChange(false, true), "Non-player aircraft ignores playerSpeedSet.");
    Expect(AiSafetyMath.ShouldAllowStateSpeedChange(true, false), "Player aircraft without speed lock may change speed.");
    Expect(!AiSafetyMath.ShouldAllowStateSpeedChange(true, true), "Player aircraft with speed lock must not be overridden.");

    // Air-search scan shutoff timestamp math (including NaN / negative guards)
    Expect(Math.Abs(AiSafetyMath.ResolveAirScanShutoffTime(120.5, 3.0) - 123.5) < 1e-6, "Shutoff must be now + pulse.");
    Expect(Math.Abs(AiSafetyMath.ResolveAirScanShutoffTime(double.NaN, 3.0) - 3.0) < 1e-6, "NaN elapsed time must fail safe.");
    Expect(Math.Abs(AiSafetyMath.ResolveAirScanShutoffTime(50.0, -4.0) - 50.0) < 1e-6, "Negative pulse must clamp to 0.");
    Expect(Math.Abs(AiSafetyMath.ResolveAirScanShutoffTime(-10.0, double.PositiveInfinity) - 0.0) < 1e-6, "Invalid args must not produce NaN/Inf.");

    // Player override preemption & strict observability
    Expect(AiSafetyMath.ShouldYieldEvasionToPlayerOverride(true), "Player override must yield evasion.");
    Expect(!AiSafetyMath.ShouldYieldEvasionToPlayerOverride(false), "No player override should not force yield.");
    Expect(!AiSafetyMath.IsMissileTrackObservable(false, false, false), "Sensorless unit with no RWR/MAWS/track/visual must NOT observe missile.");
    Expect(AiSafetyMath.IsMissileTrackObservable(true, false, false), "RWR/MAWS observes missile.");
    Expect(AiSafetyMath.IsMissileTrackObservable(false, true, false), "PlottingTable track observes missile.");
    Expect(AiSafetyMath.IsMissileTrackObservable(false, false, true), "Close daylight visual lookout observes missile.");

    // Coast-window evasion exit
    Expect(AiSafetyMath.EvaluateMissileTrackExit(true, true, true, 0.0, 4.0), "Destroyed missile exits immediately.");
    Expect(!AiSafetyMath.EvaluateMissileTrackExit(false, true, true, 99.0, 4.0), "Observable closing missile keeps evading.");
    Expect(AiSafetyMath.EvaluateMissileTrackExit(false, true, false, 0.0, 4.0), "Observable receding missile exits immediately.");
    Expect(!AiSafetyMath.EvaluateMissileTrackExit(false, false, true, 3.9, 4.0), "Lost missile within 4s coast keeps evading.");
    Expect(AiSafetyMath.EvaluateMissileTrackExit(false, false, true, 4.0, 4.0), "Lost missile at coast deadline exits.");
    Expect(AiSafetyMath.EvaluateMissileTrackExit(false, false, true, double.NaN, 0.0), "NaN elapsed with 0s coast exits cleanly.");

    // Dispenser classification matrix + real 07_Countermeasures.csv sweep
    Expect(AiSafetyMath.ClassifyDispenserFromCatalog(IrDecoyKind.InvalidDircmHack, RfCountermeasureKind.NonRf) == CountermeasureKind.None, "chaff_dircm must be None.");
    Expect(AiSafetyMath.ClassifyDispenserFromCatalog(IrDecoyKind.RfOnlyDecoy, RfCountermeasureKind.ActiveRfRepeater) == CountermeasureKind.ChaffOnly, "Nulka must be ChaffOnly.");
    Expect(AiSafetyMath.ClassifyDispenserFromCatalog(IrDecoyKind.AirMtvFlare, RfCountermeasureKind.NonRf) == CountermeasureKind.FlareOnly, "IR-only flare must be FlareOnly.");
    Expect(AiSafetyMath.ClassifyDispenserFromCatalog(IrDecoyKind.AirMtvFlare, RfCountermeasureKind.PassiveAirChaff) == CountermeasureKind.Combined, "Dual RF+IR must be Combined.");
    Expect(AiSafetyMath.ClassifyDispenserFromCatalog(IrDecoyKind.None, RfCountermeasureKind.Unknown) == CountermeasureKind.Unknown, "Uncatalogued ammo must stay Unknown.");

    Expect(!AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.None, ThreatGuidanceClass.Rf), "None dispenser must never fire.");
    Expect(!AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.ChaffOnly, ThreatGuidanceClass.Ir), "ChaffOnly must not waste against IR.");
    Expect(AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.ChaffOnly, ThreatGuidanceClass.Rf), "ChaffOnly fires against RF.");
    Expect(!AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.FlareOnly, ThreatGuidanceClass.Rf), "FlareOnly must not waste against RF.");
    Expect(AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.FlareOnly, ThreatGuidanceClass.Ir), "FlareOnly fires against IR.");
    Expect(AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.Combined, ThreatGuidanceClass.Rf), "Combined fires against RF.");
    Expect(AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.Combined, ThreatGuidanceClass.Ir), "Combined fires against IR.");
    Expect(!AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.Combined, ThreatGuidanceClass.OpticalOrArm), "Do not waste CM on optical/ARM.");
    Expect(AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.Unknown, ThreatGuidanceClass.Rf), "Unknown dispenser fails open for RF.");

    Expect(AiSafetyMath.IsCountermeasureDispenseAllowed(false, true, true, true), "All gates passed -> allow CM.");
    Expect(!AiSafetyMath.IsCountermeasureDispenseAllowed(true, true, true, true), "Weapons Hold blocks CM.");
    Expect(!AiSafetyMath.IsCountermeasureDispenseAllowed(false, false, true, true), "SoftKill delay blocks CM.");
    Expect(!AiSafetyMath.IsCountermeasureDispenseAllowed(false, true, false, true), "No suitable observed threat blocks CM.");
    Expect(!AiSafetyMath.IsCountermeasureDispenseAllowed(false, true, true, false), "Out of reaction range blocks CM.");

    // Sweep real 07_Countermeasures.csv through IrDecoyCatalog + RfCountermeasureCatalog
    string? csvPath = FindRepoFile("data", "seeker_tables", "07_Countermeasures.csv");
    Expect(csvPath != null, "Could not locate data/seeker_tables/07_Countermeasures.csv.");
    var irCat = new IrDecoyCatalog();
    var rfCat = new RfCountermeasureCatalog();
    int irCount, rfCount;
    using (var r1 = System.IO.File.OpenText(csvPath!)) irCount = irCat.LoadCsv(r1);
    using (var r2 = System.IO.File.OpenText(csvPath!)) rfCount = rfCat.LoadCsv(r2);
    Expect(irCount >= 27 && rfCount >= 27, $"Expected >=27 countermeasures, got ir={irCount}, rf={rfCount}.");
    foreach (string airId in new[] { "all_air_chaff_standard", "all_air_chaff_heavy", "wp_aircraft_chaff", "fr_aircraft_chaff" })
    {
        var irP = irCat.Resolve(airId, isAirborneLauncher: true);
        var rfP = rfCat.Resolve(airId, isAirborneLauncher: true, isAirDecoyFlag: false, matchLauncherRcsFlag: false, 15f, 10f);
        var kind = AiSafetyMath.ClassifyDispenserFromCatalog(irP.Kind, rfP.Kind);
        Expect(kind == CountermeasureKind.Combined, $"Aircraft CM '{airId}' resolved to {kind} instead of Combined (ir={irP.Kind}, rf={rfP.Kind}).");
    }
    foreach (string nulkaId in new[] { "usn_mk234_nulka", "usn_mk234_nulka_adap" })
    {
        var irP = irCat.Resolve(nulkaId, isAirborneLauncher: false);
        var rfP = rfCat.Resolve(nulkaId, isAirborneLauncher: false, isAirDecoyFlag: false, matchLauncherRcsFlag: false, 60f, 100f);
        var kind = AiSafetyMath.ClassifyDispenserFromCatalog(irP.Kind, rfP.Kind);
        Expect(kind == CountermeasureKind.ChaffOnly, $"Nulka '{nulkaId}' resolved to {kind} instead of ChaffOnly (ir={irP.Kind}, rf={rfP.Kind}).");
    }
    {
        var irP = irCat.Resolve("chaff_dircm", isAirborneLauncher: true);
        var rfP = rfCat.Resolve("chaff_dircm", isAirborneLauncher: true, isAirDecoyFlag: false, matchLauncherRcsFlag: false, 20f, 0f);
        var kind = AiSafetyMath.ClassifyDispenserFromCatalog(irP.Kind, rfP.Kind);
        Expect(kind == CountermeasureKind.None, $"chaff_dircm resolved to {kind} instead of None (ir={irP.Kind}, rf={rfP.Kind}).");
    }

    // Vessel-along-missile-axis corridor math
    Expect(AiSafetyMath.IsVesselAlongMissileAxis(0f, 0f, 0f, 1f, 0f, 200f, 15f, 40f), "Dead-ahead vessel matches corridor.");
    Expect(!AiSafetyMath.IsVesselAlongMissileAxis(0f, 0f, 0f, 1f, 0f, -200f, 15f, 40f), "Behind missile must not match.");
    Expect(!AiSafetyMath.IsVesselAlongMissileAxis(0f, 0f, 0f, 1f, 80f, 200f, 15f, 40f), "Wide lateral offset exceeds CPA.");
    Expect(!AiSafetyMath.IsVesselAlongMissileAxis(0f, 0f, 0f, 1f, 30f, 50f, 15f, 40f), "High angle exceeds cone even within CPA.");
    Expect(!AiSafetyMath.IsVesselAlongMissileAxis(0f, 0f, 0f, 0f, 0f, 200f, 15f, 40f), "Zero velocity vector fails safe.");
    Expect(!AiSafetyMath.IsVesselAlongMissileAxis(float.NaN, 0f, 0f, 1f, 0f, 200f, 15f, 40f), "NaN position fails safe.");

    // Zero-GC sanity check
    long before = GC.GetAllocatedBytesForCurrentThread();
    int hits = 0;
    for (int i = 0; i < 50_000; i++)
    {
        if (AiSafetyMath.IsCountermeasureDispenseAllowed(false, true, true, true) &&
            AiSafetyMath.IsVesselAlongMissileAxis(0f, 0f, 0f, 1f, 10f, 150f, 15f, 40f) &&
            AiSafetyMath.IsDispenserSuitableForThreat(CountermeasureKind.Combined, ThreatGuidanceClass.Rf))
        {
            hits++;
        }
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(hits == 50_000 && bytes == 0, $"AiSafetyMath hot loop allocated {bytes} bytes.");
    Console.WriteLine($"PASS: AiSafetyMath safety, observability, 07_Countermeasures.csv sweep ({irCount} rows), corridor & 50k zero-GC ({bytes} bytes)");
}

static void CheckAiEngagementMath()
{
    const float UnityPerNmi = 27.559496f;

    // 1. Taskforce ownership filter
    Expect(AiEngagementMath.IsSameTaskforce(1, 1), "Same taskforce must match.");
    Expect(!AiEngagementMath.IsSameTaskforce(1, 2), "Cross-taskforce weapon must be ignored.");
    Expect(!AiEngagementMath.IsSameTaskforce(0, 0), "Invalid/zero taskforce ID must not match.");

    // 2. Clean saturation threshold (no 0.01f magic seed; threshold <= 0 never auto-satisfied)
    Expect(!AiEngagementMath.IsSaturationMet(0f, 0f, 0f), "Zero threshold with zero committed must not auto-satisfy.");
    Expect(!AiEngagementMath.IsSaturationMet(0f, 0f, -1f), "Negative threshold must not auto-satisfy.");
    Expect(!AiEngagementMath.IsSaturationMet(0f, 0f, float.NaN), "NaN threshold must not auto-satisfy.");
    Expect(AiEngagementMath.IsSaturationMet(2f, 0f, 2f), "Exact match (2.0 >= 2.0) must satisfy saturation.");
    Expect(AiEngagementMath.IsSaturationMet(1.99995f, 0f, 2f), "Float epsilon match must satisfy saturation.");
    Expect(!AiEngagementMath.IsSaturationMet(1.99f, 0f, 2f), "Below threshold must not satisfy saturation.");
    Expect(AiEngagementMath.IsSaturationMet(1f, 1f, 2f), "Committed + offset meeting threshold must satisfy.");
    Expect(AiEngagementMath.IsSaturationMet(2f, -1f, 1f), "Negative director offset lowers effective saturation.");
    Expect(!AiEngagementMath.IsSaturationMet(2f, -1f, 2f), "Negative director offset leaves target unsaturated.");

    // 3. Remaining launcher salvo shots
    Expect(AiEngagementMath.RemainingLauncherSalvoShots(4, 1) == 3, "salvo=4, shot=1 -> 3 remaining.");
    Expect(AiEngagementMath.RemainingLauncherSalvoShots(2, 0) == 2, "salvo=2, shot=0 -> 2 remaining.");
    Expect(AiEngagementMath.RemainingLauncherSalvoShots(0, 0) == 1, "salvo=0 -> minimum 1 shot.");
    Expect(AiEngagementMath.RemainingLauncherSalvoShots(2, 5) == 1, "shot>=salvo -> minimum 1 shot.");

    // 4. Default air residual salvo (Player + AI parity)
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(2f, 0f, 4, 10) == 2, "Unhandled sat=2 -> 2 rounds.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(2f, 1f, 4, 10) == 1, "Partial sat=2 with 1 committed -> 1 round.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(2f, 2f, 4, 10) == 0, "Saturated sat=2 with 2 committed -> 0 rounds.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(4f, 0f, 2, 10) == 2, "Channel cap 2 limits salvo.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(4f, 0f, 4, 1) == 1, "Ready ammo 1 limits salvo.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(1.5f, 0f, 4, 10) == 2, "CeilToInt(1.5) == 2 rounds.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(2f, 1.99995f, 4, 10) == 0, "Float epsilon saturated -> 0 rounds.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(float.NaN, 0f, 4, 10) == 1, "NaN saturation falls back to 1.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(2f, float.NaN, 4, 10) == 2, "NaN committed treated as 0.");
    Expect(AiEngagementMath.ComputeDefaultAirResidualSalvo(2f, 0f, 2, 0) == 0, "Empty magazine -> 0 rounds.");

    // 5. Default surface AShM residual salvo (warship min 2, tiny 1, cap 16)
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(1f, 0, 8) == 1, "Undefended target (sat<=1) -> 1 AShM.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(0f, 0, 8) == 1, "Zero-sat tiny target -> 1 AShM.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(2f, 0, 8) == 2, "Warship sat=2 -> 2 AShMs.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(4f, 0, 8) == 4, "Warship sat=4 -> 4 AShMs.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(4f, 2, 8) == 2, "Warship sat=4 with 2 in flight -> 2 residual.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(4f, 4, 8) == 0, "Warship sat=4 with 4 in flight -> 0 residual.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(20f, 0, 24) == 16, "Cap default AShM salvo at 16.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(4f, 0, 2) == 2, "Cap default AShM salvo at ready ammo.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(4f, 0, 0) == 0, "Empty AShM magazine -> 0.");

    // 5b. Primary-ASuW AShM saturation-value scaling, per-ship cap & uncommitted magazine guard
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(14f, 2f, 0f, 20, maxPerShipSalvo: 4, maxTotalRounds: 16) == 4, "SS-N-19 vs CG-47 capped at 4 per ship.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(14f, 2f, 12f, 20, maxPerShipSalvo: 4, maxTotalRounds: 16) == 1, "Residual 2.0 sat with sat=2 missile -> 1 round.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(14f, 2f, 14f, 20, maxPerShipSalvo: 4, maxTotalRounds: 16) == 0, "Fully saturated CG-47 -> 0.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(14f, 1f, 0f, 2, maxPerShipSalvo: 4, maxTotalRounds: 16) == 2, "Uncommitted ready ammo caps salvo.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(14f, 1f, 0f, 0, maxPerShipSalvo: 4, maxTotalRounds: 16) == 0, "No uncommitted ammo -> 0.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(1f, 1f, 0f, 8, maxPerShipSalvo: 4, maxTotalRounds: 16) == 1, "Tiny target -> 1 AShM.");
    Expect(AiEngagementMath.ComputeDefaultAshmResidualSalvo(1f, 1f, 1f, 8, maxPerShipSalvo: 4, maxTotalRounds: 16) == 0, "Tiny target already engaged -> 0.");

    // 6. Linked-fire shot limit flag
    Expect(AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(true, false, false, false, false), "Torpedo always included.");
    Expect(AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(false, true, true, true, true), "Auto AAW missile on vessel included.");
    Expect(!AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(false, true, true, false, true), "Manual AAW missile excluded.");
    Expect(AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(false, true, true, false, false), "Manual surface AShM on vessel included.");
    Expect(AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(false, true, true, true, false), "Auto surface AShM on vessel included.");
    Expect(!AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(false, false, true, true, false), "Air unit missile excluded.");

    // 7. CanUnitDeconflict (no formation-mate Tier-4 leak, EW C2 isolation respected)
    Expect(AiEngagementMath.CanUnitDeconflict(false, false, true, 4, 0, false), "Non-vessel bypasses deconfliction gate.");
    Expect(AiEngagementMath.CanUnitDeconflict(true, true, true, 4, 0, true), "AlwaysAllowDeconfliction bypasses gate.");
    Expect(AiEngagementMath.CanUnitDeconflict(true, false, false, 4, 0, false), "ReactionTime disabled bypasses gate.");
    Expect(AiEngagementMath.CanUnitDeconflict(true, false, true, 0, 0, false), "minDatalinkTier<=0 bypasses gate.");
    Expect(AiEngagementMath.CanUnitDeconflict(true, false, true, 4, 4, false), "Own Tier-4 non-isolated vessel deconflicts.");
    Expect(!AiEngagementMath.CanUnitDeconflict(true, false, true, 4, 0, false), "Own Tier-0 vessel cannot deconflict (no formation leak).");
    Expect(!AiEngagementMath.CanUnitDeconflict(true, false, true, 4, 3, false), "Own Tier-3 vessel below Tier-4 threshold cannot deconflict.");
    Expect(!AiEngagementMath.CanUnitDeconflict(true, false, true, 4, 4, true), "EW C2-isolated Tier-4 vessel cannot deconflict.");

    // 8. TEWA layered SAM selection
    var pdSam = new TewaCandidateInput
    {
        MaxRangeUnity = 10f * UnityPerNmi,
        MinRangeUnity = 0.5f * UnityPerNmi,
        MissileSpeedUnity = 1800f * 0.0076554087f,
        MaxAttackVelocityKnots = 1800f,
        SpeedPenaltyMultiplier = 1f,
        AttackAltMinUnity = 0.02f, // ~4.4 ft
        AttackAltMaxUnity = 180f,
        OutOfAltitudePenalty = 0.25f,
        BaseKillProbability = 0.78f,
        GuidanceSystemPenalty = 0.05f,
        SizePenaltyMultiplier = 1f,
        HasWarmUp = false,
        MagazineReloadTime = 4f,
        LauncherReadySeconds = 2f,
        HasFreeLauncherAndDirector = true
    };
    var areaSam = new TewaCandidateInput
    {
        MaxRangeUnity = 45f * UnityPerNmi,
        MinRangeUnity = 2.0f * UnityPerNmi,
        MissileSpeedUnity = 2400f * 0.0076554087f,
        MaxAttackVelocityKnots = 2600f,
        SpeedPenaltyMultiplier = 0.8f,
        AttackAltMinUnity = 0.05f,
        AttackAltMaxUnity = 350f,
        OutOfAltitudePenalty = 0.2f,
        BaseKillProbability = 0.86f,
        GuidanceSystemPenalty = 0.03f,
        SizePenaltyMultiplier = 1f,
        HasWarmUp = true,
        MagazineReloadTime = 18f,
        LauncherReadySeconds = 4f,
        HasFreeLauncherAndDirector = true
    };
    var candidates = new[] { areaSam, pdSam };
    var scores = new TewaCandidateScore[2];

    // 8a. Close subsonic sea-skimmer inside both envelopes -> prefer shorter-range PD-SAM
    var closeSkimmer = new TewaTargetInput
    {
        CurrentDistUnity = 8f * UnityPerNmi,
        ClosingSpeedUnity = 550f * 0.0076554087f,
        ProjectedFriendlyDistUnity = 8f * UnityPerNmi,
        ProjectedClosingSpeedUnity = 550f * 0.0076554087f,
        KeepOutDistUnity = 1.0f * UnityPerNmi,
        TargetSpeedKnots = 550f,
        TargetAltOverClutterUnity = 0.1f,
        IsSeaSkimmer = true,
        IsMissile = true,
        TargetSizeFactor = 0.8f
    };
    scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in closeSkimmer);
    scores[1] = AiEngagementMath.EvaluateTewaCandidate(in pdSam, in closeSkimmer);
    Expect(scores[0].Gate == TewaInterceptGateResult.Pass && scores[1].Gate == TewaInterceptGateResult.Pass, "Both SAMs should pass close subsonic skimmer.");
    Expect(AiEngagementMath.SelectBestTewaCandidate(scores, candidates, 2) == 1, "Close subsonic skimmer must pick PD-SAM over Area SAM.");

    // 8b. Distant Mach 2.5 vampire at currentDist=18 nm -> PD-SAM OutOfRange, Area SAM selected
    var distantVampire = closeSkimmer with
    {
        CurrentDistUnity = 18f * UnityPerNmi,
        ProjectedFriendlyDistUnity = 18f * UnityPerNmi,
        ClosingSpeedUnity = 1650f * 0.0076554087f,
        ProjectedClosingSpeedUnity = 1650f * 0.0076554087f,
        TargetSpeedKnots = 1650f
    };
    scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in distantVampire);
    scores[1] = AiEngagementMath.EvaluateTewaCandidate(in pdSam, in distantVampire);
    Expect(scores[1].Gate == TewaInterceptGateResult.OutOfRange, "18 nm target must be OutOfRange for 10 nm PD-SAM.");
    Expect(AiEngagementMath.SelectBestTewaCandidate(scores, candidates, 2) == 0, "18 nm vampire must pick Area SAM.");

    // 8c. High-speed Mach 3.2 high-diver where obsolete PD-SAM has low Pk -> escalate to Area SAM
    var obsoletePd = pdSam with { MaxAttackVelocityKnots = 700f, BaseKillProbability = 0.45f, SpeedPenaltyMultiplier = 2.0f };
    var mach3Diver = new TewaTargetInput
    {
        CurrentDistUnity = 8f * UnityPerNmi,
        ClosingSpeedUnity = 2100f * 0.0076554087f,
        ProjectedFriendlyDistUnity = 8f * UnityPerNmi,
        ProjectedClosingSpeedUnity = 2100f * 0.0076554087f,
        KeepOutDistUnity = 1.0f * UnityPerNmi,
        TargetSpeedKnots = 2100f,
        TargetAltOverClutterUnity = 50f,
        IsMissile = true,
        TargetSizeFactor = 0.8f
    };
    var escCandidates = new[] { areaSam, obsoletePd };
    scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in mach3Diver);
    scores[1] = AiEngagementMath.EvaluateTewaCandidate(in obsoletePd, in mach3Diver);
    Expect(scores[1].Gate == TewaInterceptGateResult.LowCapabilityPk, "Obsolete PD-SAM must fail Pk gate vs Mach 3.2 diver.");
    Expect(AiEngagementMath.SelectBestTewaCandidate(scores, escCandidates, 2) == 0, "Mach 3.2 diver must escalate to Area SAM.");

    // 8d. Slow-reacting PD-SAM fails Keep-Out margin against projected friendly vessel -> escalate to faster Area SAM
    var slowPd = pdSam with { LauncherReadySeconds = 12f };
    var keepOutTarget = closeSkimmer with
    {
        CurrentDistUnity = 6f * UnityPerNmi,
        ProjectedFriendlyDistUnity = 5f * UnityPerNmi,
        ClosingSpeedUnity = 1000f * 0.0076554087f,
        ProjectedClosingSpeedUnity = 1000f * 0.0076554087f,
        KeepOutDistUnity = 2.0f * UnityPerNmi,
        TargetSpeedKnots = 1000f
    };
    var koCandidates = new[] { areaSam, slowPd };
    scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in keepOutTarget);
    scores[1] = AiEngagementMath.EvaluateTewaCandidate(in slowPd, in keepOutTarget);
    Expect(scores[1].Gate == TewaInterceptGateResult.KeepOutViolation, "Slow PD-SAM must fail Keep-Out gate.");
    Expect(scores[0].Gate == TewaInterceptGateResult.Pass, "Fast Area SAM should pass Keep-Out gate.");
    Expect(AiEngagementMath.SelectBestTewaCandidate(scores, koCandidates, 2) == 0, "Keep-Out violation must escalate to Area SAM.");

    // 8e. Emergency pop-up leaker (all fail Keep-Out) -> fallback to fastest-reacting / highest-Pk usable SAM
    var emergencyTarget = closeSkimmer with
    {
        CurrentDistUnity = 2.5f * UnityPerNmi,
        ProjectedFriendlyDistUnity = 2.5f * UnityPerNmi,
        ClosingSpeedUnity = 1500f * 0.0076554087f,
        ProjectedClosingSpeedUnity = 1500f * 0.0076554087f,
        KeepOutDistUnity = 2.0f * UnityPerNmi,
        TargetSpeedKnots = 1500f
    };
    scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in emergencyTarget);
    scores[1] = AiEngagementMath.EvaluateTewaCandidate(in pdSam, in emergencyTarget);
    Expect(scores[0].Gate == TewaInterceptGateResult.KeepOutViolation && scores[1].Gate == TewaInterceptGateResult.KeepOutViolation, "Emergency leaker fails Keep-Out for both.");
    Expect(AiEngagementMath.SelectBestTewaCandidate(scores, candidates, 2) == 1, "Emergency leaker picks faster-reacting PD-SAM.");

    // 8f. Busy/no-director PD-SAM skipped in favor of free Area SAM
    var busyPd = pdSam with { HasFreeLauncherAndDirector = false };
    var busyCandidates = new[] { areaSam, busyPd };
    scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in closeSkimmer);
    scores[1] = AiEngagementMath.EvaluateTewaCandidate(in busyPd, in closeSkimmer);
    Expect(AiEngagementMath.SelectBestTewaCandidate(scores, busyCandidates, 2) == 0, "Busy PD-SAM must yield to free Area SAM.");

    // 8g. NaN / zero closing speed safety
    var nanTarget = closeSkimmer with { ClosingSpeedUnity = 0f, ProjectedClosingSpeedUnity = float.NaN, TargetSpeedKnots = float.NaN };
    var nanScore = AiEngagementMath.EvaluateTewaCandidate(in pdSam, in nanTarget);
    Expect(float.IsFinite(nanScore.EstimatedPk) && float.IsFinite(nanScore.TimeToInterceptSec) && float.IsFinite(nanScore.KeepOutMarginSec),
        "TEWA evaluation must never emit NaN/Infinity.");

    // 9. Gun mount overwrite guard
    Expect(!AiEngagementMath.ShouldOverwriteGunMount(true, false, true, false, false, true, 5, 1), "Inoperable gun skipped.");
    Expect(!AiEngagementMath.ShouldOverwriteGunMount(false, true, true, false, false, true, 5, 1), "Offline gun skipped.");
    Expect(!AiEngagementMath.ShouldOverwriteGunMount(false, false, true, true, false, false, 5, 1), "Manual task protected from auto-attack.");
    Expect(!AiEngagementMath.ShouldOverwriteGunMount(false, false, true, true, true, true, 1, 3), "Strictly higher-priority task on different target protected.");
    Expect(AiEngagementMath.ShouldOverwriteGunMount(false, false, true, true, true, true, 3, 1), "Lower-priority task may yield to higher-priority auto task.");
    Expect(AiEngagementMath.ShouldOverwriteGunMount(false, false, true, true, false, true, 1, 3), "Same target allowed.");
    Expect(AiEngagementMath.ShouldOverwriteGunMount(false, false, false, true, false, false, 1, 3), "Manual order can override manual order.");

    // 10. Telegraph clamping
    Expect(AiEngagementMath.ClampTelegraph(-2) == 0, "Clamp below 0 -> 0.");
    Expect(AiEngagementMath.ClampTelegraph(3) == 3, "In-range telegraph preserved.");
    Expect(AiEngagementMath.ClampTelegraph(9) == 5, "Clamp above 5 -> 5.");

    // 11. Unit-aware alert propagation
    float maxComms = 40f * UnityPerNmi;
    Expect(AiEngagementMath.IsUnitWithinAlertCommsReach(true, 100f * UnityPerNmi, maxComms, false), "Same formation always reachable.");
    Expect(AiEngagementMath.IsUnitWithinAlertCommsReach(false, 25f * UnityPerNmi, maxComms, false), "Within 40 nm reachable.");
    Expect(!AiEngagementMath.IsUnitWithinAlertCommsReach(false, 80f * UnityPerNmi, maxComms, false), "80 nm unlinked formation out of reach.");
    Expect(AiEngagementMath.IsUnitWithinAlertCommsReach(false, 80f * UnityPerNmi, maxComms, true), "80 nm Tier 3+ datalink reachable.");

    Expect(!AiEngagementMath.ShouldAlertEnableUnitSensors(true, false, false, false, false, false, false, false, true), "Player taskforce never auto-lit.");
    Expect(!AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, true, false, false, false, false, false, true), "C2-isolated unit stays silent.");
    Expect(!AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, true, false, false, false, false, true), "EW anti-ARM suppressed unit stays silent.");
    Expect(!AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, false, true, false, false, false, true), "Submarine stays silent without inbound weapon.");
    Expect(AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, false, true, false, false, true, false), "Submarine breaks silence on observed identified inbound weapon.");
    Expect(!AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, false, false, true, false, false, true), "Unarmed auxiliary stays silent.");
    Expect(!AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, false, false, false, true, false, true), "Forced EMCON unit stays silent without inbound weapon.");
    Expect(AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, false, false, false, true, true, true), "Forced EMCON unit breaks silence on observed identified inbound weapon.");
    Expect(AiEngagementMath.ShouldAlertEnableUnitSensors(false, false, false, false, false, false, false, false, true), "Reachable combatant enables sensors.");

    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(true, false, false, false, true, false, true, false), "Player taskforce WeaponsStatus never escalated.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, false, true, false, false, true, true), "WeaponStatus.Hold never clobbered.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, true, false, true, false, true, false), "C2-isolated unit not escalated without inbound weapon.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, false, false, true, true, true, false), "Unarmed auxiliary not escalated.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, false, false, true, true, true, true), "Unarmed auxiliary never escalated even with inbound weapon.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, true, false, false, true, false, true, true), "Destroyed unit never escalated.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, false, false, false, false, true, false), "Already Free/non-Tight does not need escalation.");
    Expect(!AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, false, false, true, false, true, false), "Reachable Tight combatant stays Tight without observed identified inbound weapon.");
    Expect(AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, false, false, true, false, false, true), "Directly threatened Tight combatant escalates to Free.");
    Expect(AiEngagementMath.ShouldAlertEscalateWeaponsFree(false, false, true, false, true, false, true, true), "C2-isolated Tight combatant still escalates to Free on observed identified inbound weapon.");

    // 12. Zero-GC check on TEWA hot path
    long before = GC.GetAllocatedBytesForCurrentThread();
    int picked = 0;
    for (int i = 0; i < 50_000; i++)
    {
        scores[0] = AiEngagementMath.EvaluateTewaCandidate(in areaSam, in closeSkimmer);
        scores[1] = AiEngagementMath.EvaluateTewaCandidate(in pdSam, in closeSkimmer);
        picked += AiEngagementMath.SelectBestTewaCandidate(scores, candidates, 2);
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(picked == 50_000 && bytes == 0, $"AiEngagementMath TEWA loop allocated {bytes} bytes (picked={picked}).");
    Console.WriteLine($"PASS: AiEngagementMath deconfliction, residual salvos, TEWA layered SAM, gun guard, telegraphs, alerts & 50k zero-GC ({bytes} bytes)");
}

static void CheckAiAwsMath()
{
    // 1. Parsing, formatting & clamping
    Expect(AiAwsMath.ClampMezRadiusNm(-5) == 5, "MEZ clamp min 5.");
    Expect(AiAwsMath.ClampMezRadiusNm(30) == 30, "MEZ in-range preserved.");
    Expect(AiAwsMath.ClampMezRadiusNm(250) == 150, "MEZ clamp max 150.");
    Expect(AiAwsMath.ParseAwsMode("Auto-Special") == AwsDoctrineMode.AutoSpecial, "Parse Auto-Special.");
    Expect(AiAwsMath.ParseAwsMode("Auto-Semi-Auto") == AwsDoctrineMode.AutoSemiAuto, "Parse Auto-Semi-Auto.");
    Expect(AiAwsMath.ParseAwsMode("Auto-SM") == AwsDoctrineMode.AutoSm, "Parse Auto-SM.");
    Expect(AiAwsMath.ParseAwsMode("Manual") == AwsDoctrineMode.Manual, "Parse Manual.");
    Expect(AiAwsMath.ParseAwsMode("unknown") == AwsDoctrineMode.AutoSpecial, "Unknown AWS mode defaults to Auto-Special.");
    Expect(AiAwsMath.ParseSalvoPolicy("SLS (Shoot-Look-Shoot)", SalvoFiringPolicy.Ssl) == SalvoFiringPolicy.Sls, "Parse SLS label.");
    Expect(AiAwsMath.ParseSalvoPolicy("SSL", SalvoFiringPolicy.Sls) == SalvoFiringPolicy.Ssl, "Parse SSL.");
    Expect(AiAwsMath.ParseSalvoPolicy("SSS (Continuous)", SalvoFiringPolicy.Sls) == SalvoFiringPolicy.Sss, "Parse SSS.");
    Expect(AiAwsMath.ParseFezMezMode("Joint (Free)") == FezMezMode.JointFree, "Parse Joint.");
    Expect(AiAwsMath.ParseFezMezMode("MEZ / FEZ Split") == FezMezMode.MezFezSplit, "Parse Split.");
    Expect(AiAwsMath.ParseFezMezMode("Hold Outside MEZ") == FezMezMode.HoldOutsideMez, "Parse Hold Outside MEZ.");
    Expect(AiAwsMath.MakeTargetClearanceKey(101, 202) != AiAwsMath.MakeTargetClearanceKey(101, 203), "Distinct clearance keys.");
    Expect(AiAwsMath.MakeTargetClearanceKey(1, -1) != AiAwsMath.MakeTargetClearanceKey(2, -1), "Clearance key sign-safe.");

    // 2. AWS Doctrine Modes & Act-phase hesitation
    Expect(AiAwsMath.ShouldAutoPrepSam(AwsDoctrineMode.AutoSpecial, true), "Auto-Special preps SAMs.");
    Expect(AiAwsMath.ShouldAutoPrepSam(AwsDoctrineMode.AutoSemiAuto, true), "Auto-Semi-Auto preps SAMs.");
    Expect(AiAwsMath.ShouldAutoPrepSam(AwsDoctrineMode.AutoSm, true), "Auto-SM preps SAMs.");
    Expect(!AiAwsMath.ShouldAutoPrepSam(AwsDoctrineMode.Manual, true), "Manual disables autonomous SAM prep.");
    Expect(AiAwsMath.ShouldAutoPrepSam(AwsDoctrineMode.Manual, false), "Manual never disables non-SAM prep.");

    Expect(AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSpecial, true, true, false, out bool h1) && !h1, "Auto-Special launches vs missile.");
    Expect(AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSpecial, true, false, false, out h1) && !h1, "Auto-Special launches vs aircraft.");
    Expect(AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSm, true, true, false, out h1) && !h1, "Auto-SM launches vs missile.");
    Expect(!AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSm, true, false, false, out h1) && h1, "Auto-SM holds & alerts vs aircraft.");
    Expect(AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSm, true, false, true, out h1) && !h1, "Auto-SM fires vs authorized aircraft.");
    Expect(!AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSemiAuto, true, true, false, out h1) && h1, "Auto-Semi-Auto holds vampires until authorized.");
    Expect(AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.AutoSemiAuto, true, true, true, out h1) && !h1, "Auto-Semi-Auto fires vs authorized vampire.");
    Expect(!AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.Manual, true, true, true, out h1) && !h1, "Manual never auto-launches SAMs.");
    Expect(AiAwsMath.ShouldAutoLaunchSam(AwsDoctrineMode.Manual, false, false, false, out h1) && !h1, "Manual does not block AShMs/guns/CIWS.");

    // Tier 4-5 Act-phase hesitation discount
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialAcquisition(4.0f, AwsDoctrineMode.AutoSpecial, 4, false, true, true) - 2.0f) < 1e-4f, "Tier 4 Auto-Special gets 0.5x Acquisition.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialAcquisition(4.0f, AwsDoctrineMode.AutoSpecial, 3, false, true, true) - 4.0f) < 1e-4f, "Tier 3 never gets Auto-Special discount.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialAcquisition(4.0f, AwsDoctrineMode.AutoSpecial, 5, true, true, true) - 4.0f) < 1e-4f, "C2-isolated Tier 5 never gets discount.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialAcquisition(4.0f, AwsDoctrineMode.AutoSm, 5, false, true, true) - 2.0f) < 1e-4f, "Tier 5 Auto-SM gets 0.5x vs missiles.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialAcquisition(4.0f, AwsDoctrineMode.AutoSm, 5, false, true, false) - 4.0f) < 1e-4f, "Tier 5 Auto-SM gets no discount vs aircraft.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialAcquisition(4.0f, AwsDoctrineMode.AutoSpecial, 5, false, false, false) - 4.0f) < 1e-4f, "Surface target gets no Auto-Special discount.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialEngageDelay(4.0f, AwsDoctrineMode.AutoSpecial, 4, false, true, false) - 1.0f) < 1e-4f, "4.0s * 0.25 = 1.0s.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialEngageDelay(1.2f, AwsDoctrineMode.AutoSpecial, 4, false, true, true) - 0.5f) < 1e-4f, "1.2s * 0.25 floors at 0.5s.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialEngageDelay(0.3f, AwsDoctrineMode.AutoSpecial, 4, false, true, true) - 0.3f) < 1e-4f, "0.3s below floor is never slowed.");
    Expect(Math.Abs(AiAwsMath.ComputeAutoSpecialEngageDelay(4.0f, AwsDoctrineMode.AutoSpecial, 2, false, true, true) - 4.0f) < 1e-4f, "Tier 2 keeps full delay.");

    // 3. Per-threat classification & SLS/SSL/SSS wave cadence
    Expect(AiAwsMath.ClassifyAirThreat(true, 1100f, 5000f) == AirThreatClass.FastOrSeaSkimmer, "Mach 1.6 missile is Fast/Skimmer.");
    Expect(AiAwsMath.ClassifyAirThreat(true, 550f, 80f) == AirThreatClass.FastOrSeaSkimmer, "Subsonic 80 ft skimmer is Fast/Skimmer.");
    Expect(AiAwsMath.ClassifyAirThreat(true, 550f, 1500f) == AirThreatClass.SubsonicAshm, "Subsonic 1500 ft missile is Subsonic AShM.");
    Expect(AiAwsMath.ClassifyAirThreat(false, 1200f, 30000f) == AirThreatClass.HostileAircraft, "Aircraft classified correctly.");

    Expect(AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Sls, 4, 4) == 1, "SLS caps wave to 1.");
    Expect(AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Ssl, 4, 4) == 2, "SSL caps wave to 2.");
    Expect(AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Ssl, 1, 4) == 1, "SSL respects residual 1.");
    Expect(AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Sss, 4, 4) == 4, "SSS fires full residual.");
    Expect(AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Sss, 4, 2) == 2, "SSS respects channel cap.");
    Expect(AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Sls, 0, 2) == 0, "Zero residual fires 0.");
    Expect(AiAwsMath.HasCompletedSalvoWave(SalvoFiringPolicy.Sls, 1), "SLS waits after 1 committed round.");
    Expect(!AiAwsMath.HasCompletedSalvoWave(SalvoFiringPolicy.Sls, 0), "SLS does not wait with 0 committed.");
    Expect(!AiAwsMath.HasCompletedSalvoWave(SalvoFiringPolicy.Ssl, 1), "SSL fires round 2 before waiting.");
    Expect(AiAwsMath.HasCompletedSalvoWave(SalvoFiringPolicy.Ssl, 2), "SSL waits after 2 committed rounds.");
    Expect(!AiAwsMath.HasCompletedSalvoWave(SalvoFiringPolicy.Sss, 3), "SSS never waits for kill assessment.");

    // Closing & non-closing resolution margins
    Expect(AiAwsMath.ShouldHoldForClosingSalvoResolution(SalvoFiringPolicy.Sls, true, 60f, 15f, 5f, 20f), "Hold when TTI 60 > 15+5+20+5.");
    Expect(!AiAwsMath.ShouldHoldForClosingSalvoResolution(SalvoFiringPolicy.Sls, true, 40f, 15f, 5f, 20f), "Escalate when TTI 40 <= 45.");
    Expect(!AiAwsMath.ShouldHoldForClosingSalvoResolution(SalvoFiringPolicy.Sss, true, 120f, 10f, 2f, 10f), "SSS never holds.");
    Expect(!AiAwsMath.ShouldHoldForClosingSalvoResolution(SalvoFiringPolicy.Sls, false, 120f, 10f, 2f, 10f), "No interceptor never holds.");
    Expect(AiAwsMath.ShouldHoldForNonClosingAircraftResolution(SalvoFiringPolicy.Sls, true, 30f, 40f), "Hold orbiting aircraft at 30/40 (75% <= 85%).");
    Expect(!AiAwsMath.ShouldHoldForNonClosingAircraftResolution(SalvoFiringPolicy.Ssl, true, 36f, 40f), "Escalate receding aircraft at 36/40 (90% > 85%).");
    Expect(!AiAwsMath.ShouldHoldForNonClosingAircraftResolution(SalvoFiringPolicy.Sls, true, float.NaN, 40f), "NaN projected dist escalates.");

    // 4. FEZ / MEZ airspace deconfliction & friendly-fighter corridor guard
    Expect(Math.Abs(AiAwsMath.ComputeEffectiveMezRadiusNm(30f, 8f) - 8f) < 1e-4f, "Effective MEZ clamps to 8 nm PD-SAM.");
    Expect(Math.Abs(AiAwsMath.ComputeEffectiveMezRadiusNm(30f, 0f)) < 1e-4f, "Winchester/EMCON/Hold collapses effective MEZ to 0.");
    Expect(Math.Abs(AiAwsMath.ComputeEffectiveMezRadiusNm(30f, 60f) - 30f) < 1e-4f, "Configured 30 nm caps 60 nm SAM.");

    Expect(AiAwsMath.ShouldCountFriendlyAamInJointMode(FezMezMode.JointFree, true), "Joint + datalink counts friendly AAMs.");
    Expect(!AiAwsMath.ShouldCountFriendlyAamInJointMode(FezMezMode.JointFree, false), "Joint without datalink does not count friendly AAMs.");
    Expect(!AiAwsMath.ShouldCountFriendlyAamInJointMode(FezMezMode.MezFezSplit, true), "Split mode does not count friendly AAMs in ship check.");

    Expect(!AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.HoldOutsideMez, true, 80f, 30f, true), "Vampires ALWAYS exempt from Hold Outside MEZ.");
    Expect(!AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.MezFezSplit, true, 80f, 30f, true), "Vampires ALWAYS exempt from Split.");
    Expect(AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.MezFezSplit, false, 45f, 30f, true), "Split holds outside aircraft when CAP covers.");
    Expect(!AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.MezFezSplit, false, 45f, 30f, false), "Split engages uncovered outside aircraft.");
    Expect(!AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.MezFezSplit, false, 20f, 30f, true), "Split engages inside MEZ.");
    Expect(AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.HoldOutsideMez, false, 45f, 30f, false), "Hold Outside MEZ strictly holds even uncovered.");
    Expect(!AiAwsMath.ShouldShipHoldAircraftForFezMez(FezMezMode.JointFree, false, 45f, 30f, true), "Joint never holds aircraft.");

    Expect(AiAwsMath.ShouldCapAvoidInsideMez(FezMezMode.MezFezSplit, false, false, 20f, 30f), "CAP avoids bandit inside effective MEZ.");
    Expect(AiAwsMath.ShouldCapAvoidInsideMez(FezMezMode.HoldOutsideMez, false, false, 20f, 30f), "CAP avoids bandit inside Hold Outside MEZ effective radius.");
    Expect(!AiAwsMath.ShouldCapAvoidInsideMez(FezMezMode.MezFezSplit, true, false, 20f, 30f), "Manual CAP order exempt.");
    Expect(!AiAwsMath.ShouldCapAvoidInsideMez(FezMezMode.MezFezSplit, false, true, 20f, 30f), "CAP self-defense exempt.");
    Expect(!AiAwsMath.ShouldCapAvoidInsideMez(FezMezMode.MezFezSplit, false, false, 20f, 0f), "Zero effective MEZ never excludes CAP.");
    Expect(!AiAwsMath.ShouldCapAvoidInsideMez(FezMezMode.JointFree, false, false, 20f, 30f), "Joint never excludes CAP.");

    // Friendly-fighter corridor safety guard (5 deg cone + 1.5 nm, 1.0 nm merge, vampire exempt)
    Expect(AiAwsMath.IsFriendlyAircraftInSamCorridor(false, true, 0f, 30f, 1.0f, 20f), "Friendly inside 5 deg cone closer than target blocks SARH/ARH.");
    Expect(AiAwsMath.IsFriendlyAircraftInSamCorridor(false, true, 0f, 30f, 0.5f, 31.2f), "Friendly within +1.5 nm behind target in 5 deg cone blocks.");
    Expect(!AiAwsMath.IsFriendlyAircraftInSamCorridor(false, true, 0f, 30f, 0.5f, 35f), "Friendly well behind target (>1.5 nm) outside cone does not block.");
    Expect(AiAwsMath.IsFriendlyAircraftInSamCorridor(false, true, 0f, 30f, 0.8f, 30.2f), "Friendly within 1.0 nm close merge blocks.");
    Expect(!AiAwsMath.IsFriendlyAircraftInSamCorridor(false, true, 0f, 30f, 8f, 25f), "Friendly well off-bearing does not block.");
    Expect(!AiAwsMath.IsFriendlyAircraftInSamCorridor(true, true, 0f, 30f, 0.2f, 20f), "Vampires ALWAYS exempt from corridor guard.");
    Expect(!AiAwsMath.IsFriendlyAircraftInSamCorridor(false, false, 0f, 30f, 0.2f, 20f), "Non-radar-guided SAM exempt.");

    // 5. Area-AAW Coordinator election, handover, allocation & self-defense override
    Expect(AiAwsMath.GetHullRoleScore("CG") > AiAwsMath.GetHullRoleScore("DDG") &&
           AiAwsMath.GetHullRoleScore("DDG") > AiAwsMath.GetHullRoleScore("FFG"), "Hull role CG > DDG > FFG.");
    var cg = new AawcElectionInput(1, true, true, false, 5, 2, 10, 4, AiAwsMath.GetHullRoleScore("CG"));
    var ddg = new AawcElectionInput(2, true, true, false, 4, 1, 8, 3, AiAwsMath.GetHullRoleScore("DDG"));
    var isolated = new AawcElectionInput(3, true, true, true, 5, 2, 10, 4, AiAwsMath.GetHullRoleScore("CG"));
    var tier3 = new AawcElectionInput(4, true, true, false, 3, 2, 10, 4, AiAwsMath.GetHullRoleScore("CG"));
    Expect(AiAwsMath.ComputeAawcElectionScore(in cg) > AiAwsMath.ComputeAawcElectionScore(in ddg), "CEC Tier1 CG beats Tier2 DDG.");
    Expect(!AiAwsMath.IsEligibleForAawc(in isolated), "C2-isolated vessel ineligible.");
    Expect(!AiAwsMath.IsEligibleForAawc(in tier3), "Tier 3 vessel ineligible.");

    Expect(!AiAwsMath.IsHandoverComplete(100.0, 105.5), "5.5s < 6s handover still active.");
    Expect(AiAwsMath.IsHandoverComplete(100.0, 106.0), "6.0s handover complete.");

    var idleConsort = new AawcConsortInput(1, true, true, 0.6f, 15f, 0, 2);
    var busyConsort = new AawcConsortInput(2, true, true, 0.6f, 15f, 3, 2);
    Expect(AiAwsMath.ComputeConsortAssignmentScore(in idleConsort) > AiAwsMath.ComputeConsortAssignmentScore(in busyConsort),
        "Idle consort beats overloaded consort for load balancing.");
    Expect(AiAwsMath.NeedsSecondaryConsort(4, 2), "Required 4 > capacity 2 triggers secondary consort.");
    Expect(!AiAwsMath.NeedsSecondaryConsort(2, 2), "Required 2 <= capacity 2 needs no secondary.");

    Expect(AiAwsMath.ShouldConsortYieldToAawc(true, false, false, false), "Non-assigned consort yields outside PD.");
    Expect(!AiAwsMath.ShouldConsortYieldToAawc(true, false, true, false), "Self-defense leaker overrides AAWC yield.");
    Expect(!AiAwsMath.ShouldConsortYieldToAawc(true, false, false, true), "Unavailable assigned shooter overrides yield.");
    Expect(!AiAwsMath.ShouldConsortYieldToAawc(true, true, false, false), "Assigned shooter does not yield.");
    Expect(AiAwsMath.IsWithinSelfDefenseEnvelope(true, 8f, 40f), "Closing target <=10 nm triggers self-defense.");
    Expect(AiAwsMath.IsWithinSelfDefenseEnvelope(true, 15f, 18f), "Closing target TTI <=20s triggers self-defense.");
    Expect(!AiAwsMath.IsWithinSelfDefenseEnvelope(false, 5f, 5f), "Receding target does not trigger self-defense.");

    // 6. Zero-GC hot-path check
    long before = GC.GetAllocatedBytesForCurrentThread();
    int acc = 0;
    for (int i = 0; i < 50_000; i++)
    {
        acc += AiAwsMath.ComputeWaveShotCap(SalvoFiringPolicy.Ssl, 4, 2);
        if (AiAwsMath.IsFriendlyAircraftInSamCorridor(false, true, 0f, 30f, 1.0f, 20f)) acc++;
        acc += AiAwsMath.ShouldConsortYieldToAawc(true, false, false, false) ? 1 : 0;
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(acc == 200_000 && bytes == 0, $"AiAwsMath hot loop allocated {bytes} bytes (acc={acc}).");
    Console.WriteLine($"PASS: AiAwsMath AWS modes, Act-phase discount, SLS/SSL/SSS, FEZ/MEZ, corridor guard, AAWC & 50k zero-GC ({bytes} bytes)");
}

static void CheckAiEvasionMath()
{
    // 1. Safe terrain floor
    Expect(MathF.Abs(AiEvasionMath.ComputeSafeTerrainFloorMeters(0f, 60f, 150f) - 60f) < 0.01f,
        "Sea floor must use sea margin.");
    Expect(MathF.Abs(AiEvasionMath.ComputeSafeTerrainFloorMeters(-200f, 60f, 150f) - 60f) < 0.01f,
        "Sub-sea bathymetry must use sea margin.");
    Expect(MathF.Abs(AiEvasionMath.ComputeSafeTerrainFloorMeters(500f, 60f, 150f) - 650f) < 0.01f,
        "Land floor must add land margin above terrain.");
    Expect(MathF.Abs(AiEvasionMath.ComputeSafeTerrainFloorMeters(float.NaN, 60f, 150f) - 60f) < 0.01f,
        "NaN terrain must sanitize to sea margin.");

    // 2. IR telegraph clamping (never AB, protects stall & floor)
    Expect(AiEvasionMath.ClampIrEvasionTelegraph(4, 3, 450f, 250f, 2000f, 60f) == 3,
        "IR telegraph must clamp AB request (4) down to maxDryStep (3).");
    Expect(AiEvasionMath.ClampIrEvasionTelegraph(0, 3, 450f, 250f, 2000f, 60f) == 0,
        "Fast jet above corner floor should drop to idle (0) in IR defense.");
    Expect(AiEvasionMath.ClampIrEvasionTelegraph(0, 3, 220f, 250f, 2000f, 60f) == 2,
        "Jet below corner floor should hold mid dry step (2), not idle or AB.");
    Expect(AiEvasionMath.ClampIrEvasionTelegraph(0, 3, 180f, 250f, 2000f, 60f) == 3,
        "Jet severely below corner floor (<85%) should command max dry (3), never AB.");
    Expect(AiEvasionMath.ClampIrEvasionTelegraph(0, 3, 450f, 250f, 30f, 60f) == 2,
        "Jet below altitude floor should bump throttle to dry step (2) for pullout.");
    Expect(AiEvasionMath.ClampIrEvasionTelegraph(4, 2, 450f, 250f, 2000f, 60f) == 2,
        "4-step AB jet (maxDryStep=2) must clamp to 2.");
    Expect(AiEvasionMath.ToSetTelegraphArg(0, 3) == 0 && AiEvasionMath.ToSetTelegraphArg(3, 3) == 4 && AiEvasionMath.ToSetTelegraphArg(5, 3) == 4,
        "1-indexed setTelegraph arg conversion must never exceed maxDryStep + 1.");

    // 3. Doppler-notch feasibility (look-down, dive-to-clutter, pure look-up, non-Doppler)
    var lookDownPd = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        hasDoppler: true, notchHalfWidthKt: 42f, sensorAltM: 5000f, targetAltM: 2000f,
        terrainAltM: 0f, horizDistM: 15000f, isOverLand: false, seaState: 3f, minSafeDiveAltM: 60f, currentRadialSpeedKt: 5f);
    Expect(lookDownPd.IsNotchCapable && lookDownPd.HasClutterNow && lookDownPd.CurrentNotchDepth01 > 0.99f,
        "Look-down PD at near-zero radial speed must be notch-capable with deep notch.");

    var airborneLookupCanDive = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        hasDoppler: true, notchHalfWidthKt: 42f, sensorAltM: 1000f, targetAltM: 5000f,
        terrainAltM: 0f, horizDistM: 15000f, isOverLand: false, seaState: 2f, minSafeDiveAltM: 60f, currentRadialSpeedKt: 300f);
    Expect(airborneLookupCanDive.IsNotchCapable && !airborneLookupCanDive.HasClutterNow && airborneLookupCanDive.CanDiveIntoClutter &&
        airborneLookupCanDive.RecommendedAltMeters <= 61f,
        "Airborne PD above floor must be able to dive into look-down clutter over sea.");

    var pureLookupNoClutter = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        hasDoppler: true, notchHalfWidthKt: 42f, sensorAltM: 25f, targetAltM: 4000f,
        terrainAltM: 1000f, horizDistM: 8000f, isOverLand: true, seaState: 0f, minSafeDiveAltM: 1200f, useRadarGeometry: true);
    Expect(!pureLookupNoClutter.IsNotchCapable && !pureLookupNoClutter.HasClutterNow && !pureLookupNoClutter.CanDiveIntoClutter,
        "Pure look-up sky above terrain floor must NOT report notch feasibility.");

    var cwNonDoppler = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        hasDoppler: false, notchHalfWidthKt: 0f, sensorAltM: 5000f, targetAltM: 2000f,
        terrainAltM: 0f, horizDistM: 10000f, isOverLand: false, seaState: 3f, minSafeDiveAltM: 60f);
    Expect(!cwNonDoppler.IsNotchCapable, "Non-Doppler / CW threat must never be notch-capable.");

    var nanFeas = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        hasDoppler: true, notchHalfWidthKt: float.NaN, sensorAltM: float.PositiveInfinity, targetAltM: float.NaN,
        terrainAltM: float.NaN, horizDistM: -5f, isOverLand: true, seaState: float.NaN, minSafeDiveAltM: float.NaN);
    Expect(!nanFeas.IsNotchCapable && float.IsFinite(nanFeas.RecommendedAltMeters), "NaN feasibility inputs must sanitize safely.");

    // 4. Tactic selection + hysteresis + emergency overrides
    var dragDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.RfPulseDoppler, in lookDownPd, ttiSec: 20f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.None, 0.0,
        isInitialReactionReady: true, isNewMissile: true, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 0f, preferredBeamSign: -1f);
    Expect(dragDec.Mode == EvasionTacticMode.DragToClutter && dragDec.UseAfterburner && !dragDec.TriggerCountermeasure && dragDec.BeamSign < 0f,
        "Long-TTI PD threat should start with DragToClutter + AB.");

    var notchDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.RfPulseDoppler, in lookDownPd, ttiSec: 10f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.DragToClutter, 3.0,
        isInitialReactionReady: true, isNewMissile: false, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 1f, preferredBeamSign: -1f);
    Expect(notchDec.Mode == EvasionTacticMode.NotchBeam && notchDec.TriggerCountermeasure,
        "Short-TTI PD threat after hold should transition to NotchBeam and trigger CM.");

    var holdDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.RfPulseDoppler, in lookDownPd, ttiSec: 10f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.DragToClutter, 0.5,
        isInitialReactionReady: true, isNewMissile: false, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 1f, preferredBeamSign: -1f);
    Expect(holdDec.Mode == EvasionTacticMode.DragToClutter,
        "Hysteresis hold (<2s) must prevent rapid DragToClutter -> NotchBeam ping-pong.");

    var lookupDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.RfPulseDoppler, in pureLookupNoClutter, ttiSec: 8f, currentAltM: 4000f, safeAltFloorM: 1200f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.None, 0.0,
        isInitialReactionReady: true, isNewMissile: true, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 0f, preferredBeamSign: 1f);
    Expect(lookupDec.Mode == EvasionTacticMode.KinematicCold && !lookupDec.TriggerCountermeasure,
        "Pure look-up sky PD threat must fall back to KinematicCold.");

    var cwDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.RfNonDopplerOrCw, in lookDownPd, ttiSec: 8f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.None, 0.0,
        isInitialReactionReady: true, isNewMissile: true, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 0f, preferredBeamSign: 1f);
    Expect(cwDec.Mode == EvasionTacticMode.KinematicCold, "CW threat must use KinematicCold.");

    var unidDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.RfUnidentified, in lookDownPd, ttiSec: 8f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.None, 0.0,
        isInitialReactionReady: true, isNewMissile: true, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 0f, preferredBeamSign: 1f);
    Expect(unidDec.Mode == EvasionTacticMode.KinematicCold, "Unidentified RF launch must default to KinematicCold.");

    var irIdleDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.IrOrMawsOnly, in lookDownPd, ttiSec: 11f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.None, 0.0,
        isInitialReactionReady: true, isNewMissile: true, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 0f, preferredBeamSign: 1f);
    Expect(irIdleDec.Mode == EvasionTacticMode.IrIdleBreak && !irIdleDec.UseAfterburner && irIdleDec.OverrideTelegraph && irIdleDec.DesiredTelegraph == 0,
        "IR threat above corner floor must drop to idle dry telegraph (0), never AB.");

    var irEndDec = AiEvasionMath.SelectEvasionTactic(
        ObservedThreatKind.IrOrMawsOnly, in lookDownPd, ttiSec: 5.5f, currentAltM: 2000f, safeAltFloorM: 60f,
        currentSpeedKt: 450f, safeCornerFloorKt: 260f, maxDryStep: 3, EvasionTacticMode.IrIdleBreak, 0.2,
        isInitialReactionReady: true, isNewMissile: false, notchCmAlreadyFired: false, endgameCmAlreadyFired: false,
        currentBeamSign: 1f, preferredBeamSign: -1f);
    Expect(irEndDec.Mode == EvasionTacticMode.IrEndgameTurn && !irEndDec.UseAfterburner && irEndDec.DesiredTelegraph == 0 && irEndDec.TriggerCountermeasure,
        "IR endgame (<=6s) must bypass hold timer, keep dry/idle throttle, and trigger endgame flare.");

    // 5. Zero-GC hot loop check
    long before = GC.GetAllocatedBytesForCurrentThread();
    int acc = 0;
    for (int i = 0; i < 50_000; i++)
    {
        var f = AiEvasionMath.EvaluateDopplerNotchFeasibility(
            true, 42f, 5000f, 2000f, 0f, 15000f, false, 3f, 60f, 15f, useRadarGeometry: (i & 1) == 0);
        var d = AiEvasionMath.SelectEvasionTactic(
            ObservedThreatKind.RfPulseDoppler, in f, 10f, 2000f, 60f, 450f, 260f, 3,
            EvasionTacticMode.DragToClutter, 3.0, true, false, false, false, 1f, -1f);
        acc += (int)d.Mode;
        acc += AiEvasionMath.ClampIrEvasionTelegraph(4, 3, 450f, 260f, 2000f, 60f);
    }
    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(acc > 0 && bytes == 0, $"AiEvasionMath hot loop allocated {bytes} bytes (acc={acc}).");
    Console.WriteLine($"PASS: AiEvasionMath terrain floors, IR dry clamp, notch feasibility, tactics/hysteresis & 50k zero-GC ({bytes} bytes)");
}

static string? FindRepoFile(params string[] parts)
{
    var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null)
    {
        var combined = new string[parts.Length + 1];
        combined[0] = dir.FullName;
        Array.Copy(parts, 0, combined, 1, parts.Length);
        string candidate = System.IO.Path.Combine(combined);
        if (System.IO.File.Exists(candidate))
            return candidate;
        dir = dir.Parent;
    }
    return null;
}

static void CheckSpearBrandMark()
{
    // 1. Canonical geometry invariants (bounds inside 0..16, symmetric about x = 8.0)
    Expect(SpearBrandMark.OuterChevronX.Length == 6 && SpearBrandMark.OuterChevronY.Length == 6,
        "Outer chevron must have 6 vertices matching spear_monogram_512.svg.");
    Expect(SpearBrandMark.InnerDartX.Length == 4 && SpearBrandMark.InnerDartY.Length == 4,
        "Inner dart must have 4 vertices matching spear_monogram_512.svg.");
    for (int i = 0; i < SpearBrandMark.OuterChevronX.Length; i++)
    {
        float x = SpearBrandMark.OuterChevronX[i];
        float y = SpearBrandMark.OuterChevronY[i];
        Expect(x > 0f && x < SpearBrandMark.ViewBoxSize && y > 0f && y < SpearBrandMark.ViewBoxSize,
            $"Outer chevron vertex ({x},{y}) out of viewbox bounds.");
    }
    Expect(Math.Abs((SpearBrandMark.OuterChevronX[1] + SpearBrandMark.OuterChevronX[5]) * 0.5f - 8.0f) < 0.01f,
        "Outer chevron base must be symmetric about x=8.");
    Expect(Math.Abs((SpearBrandMark.InnerDartX[1] + SpearBrandMark.InnerDartX[3]) * 0.5f - 8.0f) < 0.01f,
        "Inner dart wings must be symmetric about x=8.");
    Expect(SpearBrandMark.ToHexColor(SpearBrandMark.BrandRedR, SpearBrandMark.BrandRedG, SpearBrandMark.BrandRedB) == "#BA2619",
        "Brand red must match #BA2619 from workshop/branding/spear_monogram_512.svg.");
    Expect(!string.IsNullOrWhiteSpace(SpearBrandMark.CombinedMonoPathData) &&
           SpearBrandMark.CombinedMonoPathData.Contains(SpearBrandMark.OuterChevronPathData) &&
           SpearBrandMark.CombinedMonoPathData.Contains(SpearBrandMark.InnerDartPathData),
        "Combined mono path data must contain both chevron and dart subpaths.");

    // 2. Supersampled RGBA32 rasterizer verification across sizes 16, 32, 64
    int[] sizes = { 16, 32, 64 };
    foreach (int sz in sizes)
    {
        byte[] color = SpearBrandMark.RasterizeRgba32(sz, colorVariant: true);
        byte[] mono = SpearBrandMark.RasterizeRgba32(sz, colorVariant: false);
        Expect(color.Length == sz * sz * 4 && mono.Length == sz * sz * 4,
            $"Rasterized buffer length mismatch for size {sz}.");

        // All 4 corners must be transparent
        int[] cornerOffsets = { 0, (sz - 1) * 4, (sz - 1) * sz * 4, (sz * sz - 1) * 4 };
        foreach (int o in cornerOffsets)
        {
            Expect(color[o + 3] == 0 && mono[o + 3] == 0, $"Corner pixel must be transparent at size {sz}.");
        }

        bool sawRed = false;
        bool sawWhite = false;
        int opaqueCount = 0;
        for (int i = 0; i < sz * sz; i++)
        {
            int idx = i * 4;
            byte a = color[idx + 3];
            Expect(a == mono[idx + 3], $"Color and mono alpha masks must match at size {sz} pixel {i}.");
            if (a > 0)
            {
                opaqueCount++;
                Expect(mono[idx] == 255 && mono[idx + 1] == 255 && mono[idx + 2] == 255,
                    $"Mono pixels must be pure white RGB for clean GUI.color tinting at size {sz}.");
            }
            if (a == 255 && color[idx] == SpearBrandMark.BrandRedR &&
                color[idx + 1] == SpearBrandMark.BrandRedG && color[idx + 2] == SpearBrandMark.BrandRedB)
                sawRed = true;
            int minWhiteAlpha = sz >= 32 ? 255 : 128;
            if (a >= minWhiteAlpha && color[idx] == 255 && color[idx + 1] == 255 && color[idx + 2] == 255)
                sawWhite = true;
        }
        Expect(opaqueCount > sz * sz / 8 && sawRed && sawWhite,
            $"Size {sz} color raster must show both #BA2619 chevron and white dart (opaque={opaqueCount}, red={sawRed}, white={sawWhite}).");
    }

    // 3. Sensor Info block splitting
    string vanillaInfo = "Range: 120 nm\nFrequency: S-Band";
    Expect(!SpearBrandMark.TrySplitSensorInfoBlock(null, out _, out _), "Null SensorInfo must not split.");
    Expect(!SpearBrandMark.TrySplitSensorInfoBlock(vanillaInfo, out _, out _), "Vanilla SensorInfo must not split.");
    string annotatedInfo = vanillaInfo + "\n" + SpearBrandMark.SensorInfoDivider + "\nClass: AESA · PD\nECCM: High";
    Expect(SpearBrandMark.TrySplitSensorInfoBlock(annotatedInfo, out string vInfo, out string sInfo),
        "Annotated SensorInfo must split cleanly.");
    Expect(vInfo == vanillaInfo && sInfo == "Class: AESA · PD\nECCM: High",
        $"Unexpected SensorInfo split: v='{vInfo}' s='{sInfo}'");

    // 4. Unit Reference XML section-block splitting
    string weaponBase = "Active radar air-to-air missile.";
    var wLines = new System.Collections.Generic.List<UnitReferenceFact>
    {
        new UnitReferenceFact("Seeker", "AESA Digital · X-Band"),
        new UnitReferenceFact("Gimbal", "±60°")
    };
    string weaponAnnotated = UnitReferenceFormat.FormatSectionBlock(weaponBase, UnitReferenceFormat.HeaderArh, wLines);
    Expect(SpearBrandMark.TrySplitSectionBlock(weaponAnnotated, out string vWep, out string hWep, out string sWep),
        "Annotated weapon description must split cleanly.");
    Expect(vWep == weaponBase && hWep == UnitReferenceFormat.HeaderArh &&
           SpearBrandMark.StripSectionDashes(hWep) == "Active Radar Homing" &&
           sWep.StartsWith("Seeker: AESA Digital"),
        $"Unexpected weapon split: v='{vWep}' h='{hWep}' s='{sWep}'");

    string sensorOnly = UnitReferenceFormat.FormatSectionBlock(string.Empty, UnitReferenceFormat.HeaderEcm, wLines);
    Expect(SpearBrandMark.TrySplitSectionBlock(sensorOnly, out string vSens, out string hSens, out string sSens) &&
           vSens.Length == 0 && hSens == UnitReferenceFormat.HeaderEcm && sSens.Contains("Gimbal"),
        "Header-only section block must split with empty vanilla prefix.");
    Expect(!SpearBrandMark.TrySplitSectionBlock("Plain vanilla description.", out _, out _, out _),
        "Vanilla description must not split.");
    Expect(SpearBrandMark.ContainsKnownSectionHeader(weaponAnnotated) &&
           SpearBrandMark.ContainsKnownSectionHeader(annotatedInfo) &&
           !SpearBrandMark.ContainsKnownSectionHeader(vanillaInfo),
        "ContainsKnownSectionHeader mismatch.");

    // 5. Horizontal symmetry check on 32x32 raster alpha mask
    byte[] sym = SpearBrandMark.RasterizeRgba32(32, colorVariant: false);
    int asymPixels = 0;
    for (int row = 0; row < 32; row++)
    {
        for (int col = 0; col < 16; col++)
        {
            int left = (row * 32 + col) * 4 + 3;
            int right = (row * 32 + (31 - col)) * 4 + 3;
            if (Math.Abs(sym[left] - sym[right]) > 2)
                asymPixels++;
        }
    }
    Expect(asymPixels == 0, $"32x32 raster alpha mask must be horizontally symmetric (asym={asymPixels}).");

    Console.WriteLine("PASS: SpearBrandMark geometry, #BA2619 color, 16/32/64 supersampled rasters, symmetry & block splitting");
}

static void CheckAiSignatureAndDefenseMath()
{
    // 1. IR dry-thrust clamping policy
    Expect(AiSignatureAndDefenseMath.ShouldClampToDryThrust(inEvasion: false, inActiveIntercept: false, isPlayerSpeedLocked: false),
        "Normal transit/CAP must clamp to dry thrust.");
    Expect(!AiSignatureAndDefenseMath.ShouldClampToDryThrust(inEvasion: true, inActiveIntercept: false, isPlayerSpeedLocked: false),
        "Active RF evasion must be allowed to use AB.");
    Expect(!AiSignatureAndDefenseMath.ShouldClampToDryThrust(inEvasion: false, inActiveIntercept: true, isPlayerSpeedLocked: false),
        "Active intercept must be allowed to use AB.");
    Expect(!AiSignatureAndDefenseMath.ShouldClampToDryThrust(inEvasion: false, inActiveIntercept: false, isPlayerSpeedLocked: true),
        "Player speed-locked aircraft must not be clamped.");
    Expect(AiSignatureAndDefenseMath.ComputeClampedDryStep(4, 3) == 3 &&
           AiSignatureAndDefenseMath.ComputeClampedDryStep(2, 3) == 2 &&
           AiSignatureAndDefenseMath.ComputeClampedDryStep(-1, 3) == 0 &&
           AiSignatureAndDefenseMath.ComputeClampedDryStep(2, 0) == 0,
        "ComputeClampedDryStep bounds mismatch.");

    // 2. Frontal stealth aspect steering (no oscillation inside cone, clamp outside cone)
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeFrontalAspectSteeringDeg(10f, 0f, 25f) - 10f) < 0.01f,
        "Heading already within frontal cone must stay unchanged.");
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeFrontalAspectSteeringDeg(60f, 0f, 25f) - 25f) < 0.01f,
        "Heading outside starboard frontal cone must clamp to +25.");
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeFrontalAspectSteeringDeg(300f, 0f, 25f) - 335f) < 0.01f,
        "Heading outside port frontal cone must clamp to -25 (335).");
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeFrontalAspectSteeringDeg(float.NaN, 120f, 25f) - 120f) < 0.01f,
        "NaN heading must fall back safely to threat bearing.");

    // 3. Internal bay-door hold (outside envelope holds closed; min lead margin / locked / invalid opens safely)
    Expect(AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(25f, 20f, isWeaponLockedOrInSalvo: false),
        "Should hold bay doors closed outside weapon launch envelope.");
    Expect(!AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(20.4f, 20f, isWeaponLockedOrInSalvo: false),
        "Should allow bay opening inside 0.5 nm min lead margin.");
    Expect(!AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(5.4f, 5f, isWeaponLockedOrInSalvo: false),
        "Short-range bay weapons must open within 0.5 nm min lead margin.");
    Expect(AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(6.0f, 5f, isWeaponLockedOrInSalvo: false),
        "Short-range bay weapons must stay closed beyond min lead margin.");
    Expect(!AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(35f, 20f, isWeaponLockedOrInSalvo: true),
        "Locked/in-salvo weapon must never be blocked from opening bays.");
    Expect(!AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(float.NaN, 20f, isWeaponLockedOrInSalvo: false) &&
           !AiSignatureAndDefenseMath.ShouldHoldBayDoorsClosed(25f, 0f, isWeaponLockedOrInSalvo: false),
        "Invalid range inputs must fail open to avoid deadlocking weapon release.");

    // 4. EW standoff WEZ & RWR pullback
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(false, true, 90f) - 28f) < 0.01f,
        "Unidentified vessel must use conservative 28 nm fallback (never peek catalog).");
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(false, false, 90f) - 16f) < 0.01f,
        "Unidentified land site must use conservative 16 nm fallback.");
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(true, true, 85f) - 85f) < 0.01f,
        "Identified vessel must use catalog SAM max range.");
    Expect(MathF.Abs(AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(true, true, 400f) - 220f) < 0.01f,
        "Identified WEZ must clamp at upper sanity bound.");

    var pullback = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
        hasRwrLockOrLaunch: true, distToThreatNm: 30f, estWezNm: 40f, jammerMaxRangeNm: 55f);
    Expect(pullback.Action == EwStandoffAction.EmergencyPullback && MathF.Abs(pullback.DesiredStandoffNm - 50f) < 0.01f,
        $"Expected EmergencyPullback == 50 nm (bounded, no ratchet), got {pullback.Action} @ {pullback.DesiredStandoffNm:0.0} nm.");

    var pullbackRepeat = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
        hasRwrLockOrLaunch: true, distToThreatNm: 42f, estWezNm: 40f, jammerMaxRangeNm: 55f);
    Expect(pullbackRepeat.Action == EwStandoffAction.EmergencyPullback && MathF.Abs(pullbackRepeat.DesiredStandoffNm - 50f) < 0.01f,
        $"Repeated EmergencyPullback must stay bounded at WEZ+10 (got {pullbackRepeat.DesiredStandoffNm:0.0} nm).");

    var pullbackSatisfied = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
        hasRwrLockOrLaunch: true, distToThreatNm: 50f, estWezNm: 40f, jammerMaxRangeNm: 55f);
    Expect(pullbackSatisfied.Action == EwStandoffAction.Hold,
        $"Once at/beyond WEZ+10 nm, pullback must hold instead of marching outward (got {pullbackSatisfied.Action}).");

    var hold = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
        hasRwrLockOrLaunch: false, distToThreatNm: 50f, estWezNm: 30f, jammerMaxRangeNm: 90f);
    Expect(hold.Action == EwStandoffAction.Hold, $"Expected Hold at nominal standoff, got {hold.Action}.");

    var shiftForward = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
        hasRwrLockOrLaunch: false, distToThreatNm: 85f, estWezNm: 25f, jammerMaxRangeNm: 90f);
    Expect(shiftForward.Action == EwStandoffAction.ShiftForward, $"Expected ShiftForward, got {shiftForward.Action}.");

    // Long-range jammer (e.g. Azaliya_OECM ~540 nmi) must stay within WEZ + 36 nmi effective SOJ band, never 297 nmi.
    var longRangeSoj = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
        hasRwrLockOrLaunch: false, distToThreatNm: 140f, estWezNm: 90f, jammerMaxRangeNm: 540f);
    Expect(longRangeSoj.DesiredStandoffNm >= 96f && longRangeSoj.DesiredStandoffNm <= 126.01f,
        $"Long-range jammer nominal standoff must cap near WEZ+36 nmi, got {longRangeSoj.DesiredStandoffNm:0.0} nmi.");

    // 5. Ship chaff-seduction wind turn
    float calmPort = AiSignatureAndDefenseMath.ComputeShipChaffSeductionCourseDeg(0f, 0f, 0f, 15f, 285f);
    float calmStbd = AiSignatureAndDefenseMath.ComputeShipChaffSeductionCourseDeg(0f, 0f, 0f, 15f, 75f);
    Expect(MathF.Abs(calmPort - 270f) < 0.01f && MathF.Abs(calmStbd - 90f) < 0.01f,
        $"Calm wind must pick nearer broadside (got port={calmPort}, stbd={calmStbd}).");

    // Wind from 270 (blowing East = +X), missile from North (0 deg).
    // Turning West (270 deg) at 20 kt yields relX = +20 - (-20) = +40 cross-LOS vs East (90 deg) yielding relX = +20 - 20 = 0!
    float windWest = AiSignatureAndDefenseMath.ComputeShipChaffSeductionCourseDeg(0f, 270f, 20f, 20f, 90f);
    Expect(MathF.Abs(windWest - 270f) < 0.01f,
        $"Cross-LOS wind bias must pick 270 deg heading (got {windWest}).");

    // 6. Helicopter NOE evasion floor & lateral break turn
    var heloSea = AiSignatureAndDefenseMath.ComputeHeloEvadeAltAndCourse(0f, 0f, 300f, 10f);
    var heloLand = AiSignatureAndDefenseMath.ComputeHeloEvadeAltAndCourse(180f, 400f, 300f, 260f);
    Expect(MathF.Abs(heloSea.SafeAltMeters - 15f) < 0.01f && MathF.Abs(heloSea.BreakCourseDeg - 95f) < 0.01f,
        $"Unexpected sea helo evasion: alt={heloSea.SafeAltMeters} hdg={heloSea.BreakCourseDeg}");
    Expect(MathF.Abs(heloLand.SafeAltMeters - 425f) < 0.01f && MathF.Abs(heloLand.BreakCourseDeg - 275f) < 0.01f,
        $"Unexpected land helo evasion (must climb above terrain floor!): alt={heloLand.SafeAltMeters} hdg={heloLand.BreakCourseDeg}");

    // 7. Datalink missile defense envelope filtering (regression: 63 nm Harpoon at another ship)
    Expect(!AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(63f, 18f, checkAspect: true, headingToTargetDot: 0.9f),
        "63 nm datalink missile must not trigger local chaff turn.");
    Expect(!AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(63f, 25f),
        "63 nm datalink missile must stay outside 25 nm defense envelope.");
    Expect(AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(14f, 18f, checkAspect: true, headingToTargetDot: 0.8f),
        "14 nm closing missile must qualify for chaff turn.");
    Expect(!AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(14f, 18f, checkAspect: true, headingToTargetDot: -0.5f),
        "14 nm outbound missile passing toward another ship must not trigger chaff turn.");
    Expect(AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(2f, 18f, checkAspect: true, headingToTargetDot: -0.9f),
        "Point-blank missile inside 3 nm must qualify regardless of terminal wobble aspect.");
    Expect(!AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(float.NaN, 18f) &&
           !AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(10f, float.PositiveInfinity),
        "Non-finite missile distance or range must be rejected.");

    // 8. Zero-GC allocation check across 100k evaluations
    float EvalBatch()
    {
        float acc = 0f;
        for (int i = 0; i < 100_000; i++)
        {
            float bearing = i % 360;
            acc += AiSignatureAndDefenseMath.ComputeFrontalAspectSteeringDeg(bearing + 40f, bearing, 25f);
            acc += AiSignatureAndDefenseMath.ComputeShipChaffSeductionCourseDeg(bearing, 270f, 18f, 20f, 10f);
            var h = AiSignatureAndDefenseMath.ComputeHeloEvadeAltAndCourse(bearing, 50f, 120f, 30f);
            acc += h.SafeAltMeters + h.BreakCourseDeg;
            var e = AiSignatureAndDefenseMath.ComputeEwStandoffDecision((i & 1) == 0, 32f, 35f, 70f);
            acc += e.DesiredStandoffNm;
            if (AiSignatureAndDefenseMath.IsMissileWithinDefenseEnvelope(12f, 18f, true, 0.8f))
                acc += 1f;
        }
        return acc;
    }
    EvalBatch();
    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    float sink = EvalBatch();
    long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    Expect(sink > 0f && allocBytes == 0, $"AiSignatureAndDefenseMath allocated {allocBytes} bytes.");
    Console.WriteLine($"PASS: AiSignatureAndDefenseMath rules, wind bias, NOE floor, and 100k batch ({allocBytes} bytes)");
}

static void CheckAiWeatherStrikeMath()
{
    var clear = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Clear, sunlightIntensity: 1.0f);
    var broken = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Broken, cloudBaseMeters: 600f, cloudTopMeters: 1800f, sunlightIntensity: 1.0f);
    var overcastHigh = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 1200f, cloudTopMeters: 2800f, sunlightIntensity: 1.0f);
    var overcastLow = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 220f, cloudTopMeters: 1800f, sunlightIntensity: 1.0f);
    var night = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Clear, sunlightIntensity: 0.10f);

    // 1. Weather/night loadout classification
    Expect(AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName("StrikePrecision") &&
           AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName("AntiShipPrecision") &&
           AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName("GuidedStrike") &&
           !AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName("Strike") &&
           !AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName("AntiShip"),
        "Precision strike loadout names mismatch.");

    Expect(AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(false, false, in overcastLow, 300f, 0f) == OpticalLoadoutWeatherStatus.AllWeather,
        "All-weather loadouts must remain usable in low overcast.");
    Expect(AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(true, true, in overcastHigh, 300f, 0f) == OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck,
        "High overcast with safe floor must permit below-deck optical launch.");
    Expect(AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(true, true, in overcastLow, 300f, 0f) == OpticalLoadoutWeatherStatus.OpticalBlockedByCloudFloor,
        "Low overcast below min launch floor must block optical launch.");
    Expect(AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(true, false, in night, 300f, 0f) == OpticalLoadoutWeatherStatus.OpticalBlockedByNight,
        "Day-only optical loadout must be blocked at night.");
    Expect(AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(true, true, in night, 300f, 0f) == OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck,
        "Night-capable optical loadout must remain feasible at night.");

    // 2. Cloud-deck floor & altitude clamping
    var deckHigh = AiWeatherStrikeMath.EvaluateWeatherCloudFloor(in overcastHigh, 300f, 50f);
    Expect(deckHigh.RequiresBelowDeck && deckHigh.CanReleaseBelowDeck &&
           MathF.Abs(deckHigh.MaxSafeReleaseAltMeters - 1080f) < 0.01f &&
           MathF.Abs(deckHigh.MinSafeReleaseAltMeters - 350f) < 0.01f,
        $"Unexpected high overcast floor: min={deckHigh.MinSafeReleaseAltMeters}, max={deckHigh.MaxSafeReleaseAltMeters}");

    var deckLow = AiWeatherStrikeMath.EvaluateWeatherCloudFloor(in overcastLow, 300f, 50f);
    Expect(deckLow.RequiresBelowDeck && !deckLow.CanReleaseBelowDeck,
        "Low overcast must mark below-deck release infeasible.");

    // Regression: precision-only pool with default 200 ft (60.96 m) min launch alt under 150 m overcast deck
    var overcastVeryLow = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 150f, cloudTopMeters: 1800f, sunlightIntensity: 1.0f);
    var deckVeryLow = AiWeatherStrikeMath.EvaluateWeatherCloudFloor(in overcastVeryLow, 60.96f, 0f);
    Expect(deckVeryLow.RequiresBelowDeck && !deckVeryLow.CanReleaseBelowDeck,
        "150 m overcast deck must cancel precision-only strike pool even at default 200 ft min launch altitude.");

    Expect(AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(4000f, in clear, 300f) == 4000f &&
           AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(4000f, in broken, 300f) == 4000f,
        "Clear and Broken skies must not clamp altitude.");
    Expect(MathF.Abs(AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(4000f, in overcastHigh, 300f) - 1080f) < 0.01f,
        "Overcast must clamp altitude below cloud base minus clearance.");
    Expect(AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(700f, in overcastHigh, 300f) == 700f,
        "Altitude already below overcast ceiling must remain unchanged.");
    Expect(AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(4000f, in overcastLow, 300f) == 4000f,
        "Unsafe low overcast corridor must not clamp aircraft below floor.");

    // 3. Glide-weapon standoff envelopes
    float ldPaveway2 = AiWeatherStrikeMath.ResolveBombGlideRatio("usn_gbu-12", isGuided: true);
    float ldPaveway3 = AiWeatherStrikeMath.ResolveBombGlideRatio("usn_gbu-24", isGuided: true);
    float ldWalleye = AiWeatherStrikeMath.ResolveBombGlideRatio("usn_walleye2", isGuided: true);
    float ldDumb = AiWeatherStrikeMath.ResolveBombGlideRatio("usn_mk82", isGuided: false);
    Expect(ldDumb == 0f && ldPaveway2 > 1.5f && ldPaveway3 > ldPaveway2 && ldWalleye > ldPaveway2,
        $"Unexpected glide ratios: dumb={ldDumb}, pw2={ldPaveway2}, pw3={ldPaveway3}, walleye={ldWalleye}");

    var envLow = AiWeatherStrikeMath.ComputeGlideWeaponEnvelope(600f, 230f, 37000f, ldPaveway3, 150f, 12000f);
    var envHigh = AiWeatherStrikeMath.ComputeGlideWeaponEnvelope(9000f, 230f, 37000f, ldPaveway3, 150f, 12000f);
    Expect(envLow.EffectiveMaxReleaseRangeMeters < envHigh.EffectiveMaxReleaseRangeMeters &&
           envHigh.EffectiveMaxReleaseRangeMeters <= 37000f &&
           envLow.EffectiveMaxReleaseRangeMeters > envLow.BallisticThrowMeters,
        $"Glide envelope scaling wrong: low={envLow.EffectiveMaxReleaseRangeMeters}, high={envHigh.EffectiveMaxReleaseRangeMeters}");
    var envZero = AiWeatherStrikeMath.ComputeGlideWeaponEnvelope(0f, 230f, 37000f, ldPaveway3, 150f, 12000f);
    Expect(envZero.EffectiveMaxReleaseRangeMeters == 0f, "Zero altitude must yield zero glide range.");

    // 4. LOAL ballistic/glide release basket
    Expect(AiWeatherStrikeMath.IsWithinLoalBombReleaseBasket(28f, 3500f, 3000f, 230f, 18520f, ldPaveway2),
        "LOAL LGB inside 35-deg forward basket and envelope must be allowed.");
    Expect(!AiWeatherStrikeMath.IsWithinLoalBombReleaseBasket(42f, 3500f, 3000f, 230f, 18520f, ldPaveway2),
        "LOAL LGB outside 35-deg basket must be rejected.");
    Expect(!AiWeatherStrikeMath.IsWithinLoalBombReleaseBasket(10f, 12000f, 500f, 230f, 18520f, ldPaveway2),
        "LOAL LGB far beyond low-altitude glide envelope must be rejected.");
    Expect(!AiWeatherStrikeMath.IsWithinLoalBombReleaseBasket(float.NaN, 2000f, 2000f, 230f, 18520f, ldPaveway2),
        "NaN off-boresight angle must be rejected.");

    // 5. Non-overfly Laser Guard standoff geometry (12-deg ventral pod mask)
    var orbitOverfly = AiWeatherStrikeMath.ComputeLaserGuardStandoffOrbit(
        ownX: 400f, ownAltMeters: 3000f, ownZ: 0f,
        fwdX: -1f, fwdZ: 0f, prefX: -1f, prefZ: 0f,
        targetX: 0f, targetAltMeters: 0f, targetZ: 0f,
        maxPodRangeMeters: 18520f, currentLocalDirY: -0.5f);
    Expect(orbitOverfly.Valid && orbitOverfly.OutsideVentralMask && orbitOverfly.WithinPodRange &&
           orbitOverfly.SteerX > 400f, // pushes outward past minStandoff instead of overflying
        $"Overfly guard must push outward from target: valid={orbitOverfly.Valid}, steerX={orbitOverfly.SteerX}, minR={orbitOverfly.MinStandoffMeters}");

    var orbitTooFar = AiWeatherStrikeMath.ComputeLaserGuardStandoffOrbit(
        ownX: 25000f, ownAltMeters: 3000f, ownZ: 0f,
        fwdX: 1f, fwdZ: 0f, prefX: 1f, prefZ: 0f,
        targetX: 0f, targetAltMeters: 0f, targetZ: 0f,
        maxPodRangeMeters: 18520f, currentLocalDirY: -0.1f);
    Expect(orbitTooFar.Valid && !orbitTooFar.WithinPodRange && orbitTooFar.SteerX < 25000f,
        "Out-of-range guard must pull back inside 90% pod range.");

    var orbitMasked = AiWeatherStrikeMath.ComputeLaserGuardStandoffOrbit(
        ownX: 10000f, ownAltMeters: 3000f, ownZ: 0f,
        fwdX: 0f, fwdZ: 1f, prefX: 0f, prefZ: 1f,
        targetX: 0f, targetAltMeters: 0f, targetZ: 0f,
        maxPodRangeMeters: 18520f, currentLocalDirY: 0.30f); // > sin(12 deg) = 0.2079
    Expect(orbitMasked.Valid && !orbitMasked.OutsideVentralMask && orbitMasked.SteerX < 10000f,
        "Masked ventral pod (>12 deg) must turn strictly inward toward target to unmask belly.");

    // 6. Buddy-lasing candidate priority & hard exclusions
    var wingman = new BuddyLaseCandidate(true, true, 12000f, 18520f, 1, false, false, false);
    var nearbyAi = new BuddyLaseCandidate(true, false, 11500f, 18520f, 2, false, false, false);
    var playerUnit = new BuddyLaseCandidate(true, true, 11000f, 18520f, 2, true, false, false);
    var evading = new BuddyLaseCandidate(true, true, 11000f, 18520f, 2, false, true, false);
    var selfDes = new BuddyLaseCandidate(true, true, 11000f, 18520f, 2, false, false, true);
    var noChannel = new BuddyLaseCandidate(true, true, 11000f, 18520f, 0, false, false, false);
    var outOfRange = new BuddyLaseCandidate(true, true, 22000f, 18520f, 2, false, false, false);

    float sWing = AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in wingman);
    float sOther = AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in nearbyAi);
    Expect(sWing < sOther, "Same AirStrike/formation wingman must beat nearby non-group AI buddy.");
    Expect(float.IsPositiveInfinity(AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in playerUnit)) &&
           float.IsPositiveInfinity(AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in evading)) &&
           float.IsPositiveInfinity(AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in selfDes)) &&
           float.IsPositiveInfinity(AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in noChannel)) &&
           float.IsPositiveInfinity(AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in outOfRange)),
        "Hard exclusions (player, evading/RTB/Bingo, self-des, no free channel, out of range) must return +Infinity.");

    // 7. Zero-GC check across 100k iterations
    float RunBatch()
    {
        float acc = 0f;
        for (int i = 0; i < 100_000; i++)
        {
            acc += AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(3500f, in overcastHigh, 300f);
            var env = AiWeatherStrikeMath.ComputeGlideWeaponEnvelope(3000f, 230f, 18520f, ldPaveway2, 150f, 12000f);
            acc += env.EffectiveMaxReleaseRangeMeters;
            if (AiWeatherStrikeMath.IsWithinLoalBombReleaseBasket(20f, 4000f, 3000f, 230f, 18520f, ldPaveway2))
                acc += 1f;
            var orb = AiWeatherStrikeMath.ComputeLaserGuardStandoffOrbit(10000f, 3000f, 0f, 0f, 1f, 0f, 1f, 0f, 0f, 0f, 18520f, -0.2f);
            acc += orb.SteerX + orb.SteerZ;
            acc += AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in wingman);
        }
        return acc;
    }
    RunBatch();
    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunBatch();
    long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    Expect(sink > 0f && allocBytes == 0, $"AiWeatherStrikeMath allocated {allocBytes} bytes.");
    Console.WriteLine($"PASS: AiWeatherStrikeMath weather/cloud/LOAL/glide/standoff/buddy and 100k batch ({allocBytes} bytes)");
}

static void CheckAiSupportAndStrikeMath()
{
    // 1. Active emitter gating (never silent/inoperable/destroyed radars)
    Expect(AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(true, false, false, true, false),
        "Active FCR/targeting radar must be eligible for SEAD.");
    Expect(AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(true, false, false, false, true),
        "Active SAM/AAW search radar must be eligible for SEAD.");
    Expect(!AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(false, false, false, true, true),
        "Silent radar must never be targeted by SEAD.");
    Expect(!AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(true, true, false, true, true),
        "Inoperable radar must never be targeted by SEAD.");
    Expect(!AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(true, false, true, true, true),
        "Destroyed radar must never be targeted by SEAD.");
    Expect(!AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(true, false, false, false, false),
        "Non-SAM, non-FCR radar must not trigger SAM SEAD targeting.");

    // 2. SEAD standoff, loiter window, Winchester & Bingo (including dual-role EW+ARM Growler/Prowler)
    Expect(AiSupportAndStrikeMath.ShouldRetreatFromSeadWinchester(false, false) &&
           !AiSupportAndStrikeMath.ShouldRetreatFromSeadWinchester(true, false) &&
           !AiSupportAndStrikeMath.ShouldRetreatFromSeadWinchester(false, true) &&
           !AiSupportAndStrikeMath.ShouldRetreatFromSeadWinchester(true, true),
        "Dual-role EW+ARM aircraft must not Winchester while operable offensive jamming pod remains.");

    var dWin = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(30, 300, hasArmsRemaining: false, isBingoOrLowFuel: false, hasEmittingTarget: true, 40f, 28f, 60f);
    Expect(dWin.Action == SeadAction.RetreatWinchester && !dWin.ShouldFireArm, "0 ARMs without jammer must trigger RetreatWinchester.");

    var dGrowlerHold = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(30, 300, hasArmsRemaining: false, isBingoOrLowFuel: false, hasEmittingTarget: true, 45f, 28f, 60f, hasOperableOffensiveJammer: true);
    Expect(dGrowlerHold.Action == SeadAction.LoiterHold && !dGrowlerHold.ShouldFireArm && dGrowlerHold.DesiredStandoffNm >= 32f,
        $"Dual-role EW+ARM with 0 ARMs and live jammer must stay on EW standoff orbit: action={dGrowlerHold.Action}, standoff={dGrowlerHold.DesiredStandoffNm}");

    var dGrowlerWez = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(30, 300, hasArmsRemaining: false, isBingoOrLowFuel: false, hasEmittingTarget: true, 18f, 28f, 60f, hasOperableOffensiveJammer: true);
    Expect(dGrowlerWez.Action == SeadAction.PullBackOutsideWez && !dGrowlerWez.ShouldFireArm && dGrowlerWez.DesiredStandoffNm >= 32f,
        "Dual-role EW+ARM inside WEZ with 0 ARMs must pull back to safe EW standoff.");

    var dGrowlerBingo = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(30, 300, hasArmsRemaining: false, isBingoOrLowFuel: true, hasEmittingTarget: true, 45f, 28f, 60f, hasOperableOffensiveJammer: true);
    Expect(dGrowlerBingo.Action == SeadAction.RetreatBingo && !dGrowlerBingo.ShouldFireArm,
        "Dual-role EW+ARM must still retreat on Bingo fuel even with operable jammer.");

    var dBingo = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(30, 300, hasArmsRemaining: true, isBingoOrLowFuel: true, hasEmittingTarget: true, 40f, 28f, 60f);
    Expect(dBingo.Action == SeadAction.RetreatBingo && !dBingo.ShouldFireArm, "Bingo fuel must trigger RetreatBingo.");

    var dExp = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(300, 300, hasArmsRemaining: true, isBingoOrLowFuel: false, hasEmittingTarget: false, 40f, 28f, 60f);
    Expect(dExp.Action == SeadAction.RetreatLoiterExpired && !dExp.ShouldFireArm, "Expired loiter window must retreat.");

    var dStandoff = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, true, 48f, 28f, 60f);
    Expect(dStandoff.Action == SeadAction.EngageStandoff && dStandoff.ShouldFireArm && dStandoff.DesiredStandoffNm >= 32f && dStandoff.DesiredStandoffNm <= 56f,
        $"SEAD standoff engagement expected outside WEZ: action={dStandoff.Action}, standoff={dStandoff.DesiredStandoffNm}");

    var dInside = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, true, 18f, 28f, 60f);
    Expect(dInside.Action == SeadAction.PullBackOutsideWez && dInside.ShouldFireArm && dInside.DesiredStandoffNm >= 32f,
        "Inside estimated WEZ must pull back outside WEZ while firing if in ARM envelope.");

    var dOutranged = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, true, 24f, 60f, 28f);
    Expect(dOutranged.Action == SeadAction.PullBackOutsideWez && dOutranged.DesiredStandoffNm >= 60f,
        "Outranged SEAD must never loiter inside lethal SAM WEZ.");

    // Severely outranged SEAD even beyond WEZ must stay outside WEZ.
    var dOutrangedFar = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, true, 70f, 60f, 28f);
    Expect(dOutrangedFar.Action == SeadAction.LoiterHold && !dOutrangedFar.ShouldFireArm && dOutrangedFar.DesiredStandoffNm >= 64f,
        $"Severely outranged SEAD outside WEZ must hold safe: action={dOutrangedFar.Action}, standoff={dOutrangedFar.DesiredStandoffNm}");

    // Marginal viable ARM (86 nmi Kh-58 vs 90 nmi SM-2): press in from 91 nmi flank offset, fire + egress at 80 nmi, hold safe when silent.
    var dMarginalPressIn = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, true, 91f, 90f, 86f);
    Expect(dMarginalPressIn.Action == SeadAction.EngageStandoff && !dMarginalPressIn.ShouldFireArm &&
           MathF.Abs(dMarginalPressIn.DesiredStandoffNm - 86f * AiSupportAndStrikeMath.DefaultMarginalArmPressInFactor) < 0.01f,
        $"Marginal viable ARM outside launch envelope must press in: action={dMarginalPressIn.Action}, fire={dMarginalPressIn.ShouldFireArm}, standoff={dMarginalPressIn.DesiredStandoffNm}");

    var dMarginalShootAndScoot = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, true, 80f, 90f, 86f);
    Expect(dMarginalShootAndScoot.Action == SeadAction.PullBackOutsideWez && dMarginalShootAndScoot.ShouldFireArm &&
           dMarginalShootAndScoot.DesiredStandoffNm >= 94f,
        $"Marginal viable ARM inside launch envelope must fire and egress: action={dMarginalShootAndScoot.Action}, fire={dMarginalShootAndScoot.ShouldFireArm}, standoff={dMarginalShootAndScoot.DesiredStandoffNm}");

    var dMarginalSilent = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(20, 300, true, false, false, 91f, 90f, 86f);
    Expect(dMarginalSilent.Action == SeadAction.LoiterHold && !dMarginalSilent.ShouldFireArm && dMarginalSilent.DesiredStandoffNm >= 94f,
        $"Marginal viable ARM without live emitter must hold outside silent WEZ: action={dMarginalSilent.Action}, standoff={dMarginalSilent.DesiredStandoffNm}");

    float marginalLead = AiSupportAndStrikeMath.ComputeSeadLeadStandoffNm(90f, 86f);
    Expect(MathF.Abs(marginalLead - 86f * AiSupportAndStrikeMath.DefaultMarginalArmPressInFactor) < 0.01f,
        $"Marginal viable SEAD lead standoff must stage at press-in ARM range, got {marginalLead}");
    float severelyOutrangedLead = AiSupportAndStrikeMath.ComputeSeadLeadStandoffNm(60f, 28f);
    Expect(severelyOutrangedLead >= 64f,
        $"Severely outranged SEAD lead standoff must remain outside WEZ, got {severelyOutrangedLead}");

    // 3. Escort package sizing & screening geometry (outside bomber Vic)
    Expect(AiSupportAndStrikeMath.ComputeEscortPackageSize(4, enemyAirThreatPlausible: false) == 0,
        "No enemy air threat must assign 0 escorts.");
    Expect(AiSupportAndStrikeMath.ComputeEscortPackageSize(4, enemyAirThreatPlausible: true) == 2,
        "<6-aircraft strike with air threat must assign 2 escorts.");
    Expect(AiSupportAndStrikeMath.ComputeEscortPackageSize(6, enemyAirThreatPlausible: true) == 4,
        ">=6-aircraft strike with air threat must assign 4 escorts.");
    Expect(AiSupportAndStrikeMath.ComputeEscortPackageSize(8, enemyAirThreatPlausible: true, strikeEligibleForEscort: false) == 0,
        "Ineligible strike type must assign 0 escorts.");

    AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(0, out float f0, out float l0);
    AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(1, out float f1, out float l1);
    AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(2, out float f2, out float l2);
    AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(3, out float f3, out float l3);
    Expect(f0 >= 4f && f1 >= 4f && MathF.Abs(l0 + l1) < 0.01f && l0 < 0f && l1 > 0f &&
           f2 > 0f && f3 > 0f && MathF.Abs(l2) > MathF.Abs(l0) && MathF.Abs(l2 + l3) < 0.01f,
        "Escort screen offsets must place lead pair forward and second pair wider on flanks.");

    // 4. JammerAttack Count == 1 regression (vanilla _arcSize / (Count - 1) bug) & standoff reuse
    float bSingle = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(0, 1, 90f, 120f);
    Expect(float.IsFinite(bSingle) && MathF.Abs(bSingle - 270f) < 0.01f,
        $"Single jammer bearing must be finite reciprocal (270 deg), got {bSingle}");

    float bPair0 = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(0, 2, 0f, 120f);
    float bPair1 = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(1, 2, 0f, 120f);
    Expect(MathF.Abs(bPair0 - 210f) < 0.01f && MathF.Abs(bPair1 - 150f) < 0.01f,
        $"Pair jammer bearings must span 60 deg (210, 150), got ({bPair0}, {bPair1})");

    float bTri0 = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(0, 3, 0f, 120f);
    float bTri1 = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(1, 3, 0f, 120f);
    float bTri2 = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(2, 3, 0f, 120f);
    Expect(MathF.Abs(bTri0 - 240f) < 0.01f && MathF.Abs(bTri1 - 180f) < 0.01f && MathF.Abs(bTri2 - 120f) < 0.01f,
        $"3-jammer bearings must span 120 deg (240, 180, 120), got ({bTri0}, {bTri1}, {bTri2})");

    var jDec = AiSupportAndStrikeMath.ComputeJammerOrbitDecision(false, 20f, 35f, 80f);
    Expect(jDec.DesiredStandoffNm >= 41f && jDec.Action == EwStandoffAction.ShiftBack,
        $"Jammer must reject 20 nmi suicide orbit against 35 nmi WEZ: action={jDec.Action}, standoff={jDec.DesiredStandoffNm}");

    // 5. GetClosestIntersectionDistance double-subtraction regression
    // Two relative intersections at distance 10 and 30 from ownPosition (even when ownPosition is far from world origin!).
    float d2 = AiSupportAndStrikeMath.ComputeClosestIntersectionDistance(2, 30f, 0f, 0f, 10f);
    float d1 = AiSupportAndStrikeMath.ComputeClosestIntersectionDistance(1, 3f, 4f, float.PositiveInfinity, float.PositiveInfinity);
    float d0 = AiSupportAndStrikeMath.ComputeClosestIntersectionDistance(0, 0f, 0f, 0f, 0f);
    Expect(MathF.Abs(d2 - 10f) < 0.001f && MathF.Abs(d1 - 5f) < 0.001f && d0 < 0f,
        $"Closest intersection relative distances wrong: d2={d2}, d1={d1}, d0={d0}");

    // 6. TMA MajorStdDev 4-sigma formula (matches BombingRun.cs)
    float tmaNm = AiSupportAndStrikeMath.EvaluateTmaPositionUncertaintyNm(1000.0, 9.0f);
    float expectedTmaNm = MathF.Sqrt(1000f * 1000f * 9f) * 4f * 0.0005399568f;
    Expect(MathF.Abs(tmaNm - expectedTmaNm) < 0.001f && tmaNm > 6f,
        $"TMA 4-sigma uncertainty mismatch: got={tmaNm}, expected={expectedTmaNm}");
    Expect(float.IsPositiveInfinity(AiSupportAndStrikeMath.EvaluateTmaPositionUncertaintyNm(double.NaN, 1f)) &&
           float.IsPositiveInfinity(AiSupportAndStrikeMath.EvaluateTmaPositionUncertaintyNm(100.0, -1f)),
        "NaN MajorStdDev or negative KField must fail closed (+Infinity).");

    // 7. Offset AEW station (135-180 deg aft/lateral, clamped 18-40 nm)
    AiSupportAndStrikeMath.ComputeOffsetAewStation(40f, 120f, out float aewBrg, out float aewRng);
    float aewOffThreat = MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(aewBrg - 40f));
    Expect(aewOffThreat >= 135f && aewOffThreat <= 180f && aewRng >= 18f && aewRng <= 40f,
        $"AEW must station 135-180 deg aft/lateral at 18-40 nm: brg={aewBrg}, off={aewOffThreat}, rng={aewRng}");
    AiSupportAndStrikeMath.ComputeOffsetAewStation(999f, 30f, out float aewUnkBrg, out float aewUnkRng);
    Expect(MathF.Abs(aewUnkBrg - 180f) < 0.01f && MathF.Abs(aewUnkRng - 18f) < 0.01f,
        $"Unknown threat bearing AEW fallback wrong: brg={aewUnkBrg}, rng={aewUnkRng}");

    // 8. Tanker orbit, auto-launch gate, and pre-bingo trigger
    AiSupportAndStrikeMath.ComputeTankerOrbitOffsetNm(60f, 100f, out float tkBrg, out float tkRng);
    Expect(MathF.Abs(tkBrg - 240f) < 0.01f && tkRng >= 15f && tkRng <= 35f,
        $"Tanker orbit must sit aft of threat axis: brg={tkBrg}, rng={tkRng}");

    Expect(AiSupportAndStrikeMath.ShouldLaunchAiTanker(2, 0, 0, true),
        "Should launch 1 tanker when strike/CAP active and tanker loadout available.");
    Expect(!AiSupportAndStrikeMath.ShouldLaunchAiTanker(2, 1, 0, true) &&
           !AiSupportAndStrikeMath.ShouldLaunchAiTanker(2, 0, 1, true) &&
           !AiSupportAndStrikeMath.ShouldLaunchAiTanker(0, 0, 0, true) &&
           !AiSupportAndStrikeMath.ShouldLaunchAiTanker(2, 0, 0, false),
        "Must never over-launch tanker or launch without active mission/loadout.");

    // Reserve=1000, Max=5000, 22% margin => threshold = 1000 + 4000*0.22 = 1880 kg.
    Expect(AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(1800f, 1000f, 5000f, true, false, false, false, false, true),
        "AI aircraft inside 22% pre-bingo reserve margin with compatible tanker must divert.");
    Expect(!AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(2500f, 1000f, 5000f, true, false, false, false, false, true),
        "AI aircraft well above pre-bingo margin must not divert.");
    Expect(!AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(1500f, 1000f, 5000f, true, false, true, false, false, true),
        "Pre-bingo AI trigger must never hijack player aircraft.");
    Expect(!AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(1500f, 1000f, 5000f, true, false, false, true, false, true),
        "Pre-bingo AI trigger must never interrupt missile evasion.");
    Expect(!AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(1500f, 1000f, 5000f, true, false, false, false, false, false),
        "Pre-bingo AI trigger must require compatible tanker.");
    Expect(!AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(1500f, 1000f, 5000f, true, true, false, false, false, true),
        "Unlimited-fuel aircraft must not trigger pre-bingo refuel.");

    // 9. Desired EW support count (pre-flight ruling: None/PointDefense always 0)
    Expect(AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.None, false, 4) == 0 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.None, true, 4) == 0 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.PointDefense, false, 4) == 0 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.PointDefense, true, 4) == 0,
        "None and PointDefense targets must always request 0 EW aircraft even if high-value naval.");
    Expect(AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.MediumAreaSam, false, 4) == 2 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.MediumAreaSam, false, 1) == 1 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.MediumAreaSam, true, 4) == 4 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.MediumAreaSam, true, 3) == 3,
        "MediumAreaSam must cap EW at 2 (non-HV) or 4 (HV naval), capped by available aircraft.");
    Expect(AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.HeavyAreaSam, false, 6) == 4 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.HeavyAreaSam, true, 2) == 2 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.HeavyAreaSam, true, 0) == 0 &&
           AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.HeavyAreaSam, true, -2) == 0,
        "HeavyAreaSam must request up to 4 EW aircraft, returning 0 when none are available.");

    // 10. Axis-driven EW pairing layout & EwAxisAssignment struct
    var assignment = new EwAxisAssignment(1, 2, true, 17.5f);
    Expect(assignment.AxisIndex == 1 && assignment.AxisCount == 2 &&
           assignment.KeepPairedFormation && MathF.Abs(assignment.BearingFromTargetDeg - 17.5f) < 0.001f,
        "EwAxisAssignment must preserve axis metadata.");

    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(0, false, out int ac0, out int s0a, out int s0b, out bool p0a, out bool p0b);
    Expect(ac0 == 0 && s0a == 0 && s0b == 0 && !p0a && !p0b, "0 jammers must yield 0 axes.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(-1, true, out int acNeg, out int sNega, out int sNegb, out bool pNega, out bool pNegb);
    Expect(acNeg == 0 && sNega == 0 && sNegb == 0 && !pNega && !pNegb, "Negative jammers must yield 0 axes.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(1, true, out int ac1, out int s1a, out int s1b, out bool p1a, out bool p1b);
    Expect(ac1 == 1 && s1a == 1 && s1b == 0 && !p1a && !p1b, "1 jammer must yield 1 solo axis.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(2, false, out int ac2s, out int s2sa, out int s2sb, out bool p2sa, out bool p2sb);
    Expect(ac2s == 1 && s2sa == 2 && s2sb == 0 && p2sa && !p2sb, "2 jammers single-axis non-Heavy must stay paired on 1 axis.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(2, true, out int ac2m, out int s2ma, out int s2mb, out bool p2ma, out bool p2mb);
    Expect(ac2m == 2 && s2ma == 1 && s2mb == 1 && !p2ma && !p2mb, "2 jammers multi-axis/Heavy must split into 2 solo axes.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(3, false, out int ac3, out int s3a, out int s3b, out bool p3a, out bool p3b);
    Expect(ac3 == 2 && s3a == 2 && s3b == 1 && p3a && !p3b, "3 jammers must yield 1 paired 2-ship axis + 1 solo axis.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(4, true, out int ac4, out int s4a, out int s4b, out bool p4a, out bool p4b);
    Expect(ac4 == 2 && s4a == 2 && s4b == 2 && p4a && p4b, "4 jammers must yield 2 paired 2-ship axes.");
    AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(5, false, out int ac5, out int s5a, out int s5b, out bool p5a, out bool p5b);
    Expect(ac5 == 2 && s5a + s5b == 5 && s5a >= 2 && s5b >= 2 && p5a && p5b, "5 jammers must keep all jets assigned across 2 paired axes.");

    // 11. Live friendly-span circular azimuth bearings (including North wrap-around 350..15)
    ReadOnlySpan<float> northWrap = stackalloc float[] { 350f, 15f };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(northWrap, 180f, 1, out float nwSingle0, out float nwSingle1);
    Expect(nwSingle0 >= 0f && nwSingle0 < 360f &&
           MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(nwSingle0 - 2.5f)) < 0.05f &&
           nwSingle1 == nwSingle0,
        $"North wrap-around circular mean must be ~2.5 deg (not 182.5 deg): got ({nwSingle0}, {nwSingle1})");

    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(northWrap, 180f, 2, out float nw0, out float nw1);
    float nwSep = MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(nw1 - nw0));
    float nwOff0 = AiSignatureAndDefenseMath.WrapDelta180(nw0 - 2.5f);
    float nwOff1 = AiSignatureAndDefenseMath.WrapDelta180(nw1 - 2.5f);
    Expect(nw0 >= 0f && nw0 < 360f && nw1 >= 0f && nw1 < 360f &&
           nwSep >= 30f && nwSep <= 140f &&
           MathF.Abs(nwOff0 + nwOff1) < 0.05f &&
           nwOff0 < 0f && nwOff1 > 0f,
        $"North wrap-around 2-axis must be symmetric around ~2.5 deg with [30,140] separation: got ({nw0}, {nw1}), sep={nwSep}, offsets=({nwOff0}, {nwOff1})");

    ReadOnlySpan<float> midSpan = stackalloc float[] { 60f, 140f };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(midSpan, 0f, 2, out float ms0, out float ms1);
    Expect(MathF.Abs(ms0 - 60f) < 0.05f && MathF.Abs(ms1 - 140f) < 0.05f,
        $"80 deg span must preserve outer bearings (60, 140): got ({ms0}, {ms1})");

    ReadOnlySpan<float> wideSpan = stackalloc float[] { 0f, 175f };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(wideSpan, 0f, 2, out float ws0, out float ws1);
    float wsSep = MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(ws1 - ws0));
    Expect(ws0 >= 0f && ws0 < 360f && ws1 >= 0f && ws1 < 360f && wsSep <= 140.05f && wsSep >= 139.95f,
        $"Wide 175 deg span must clamp separation to 140 deg: got ({ws0}, {ws1}), sep={wsSep}");

    ReadOnlySpan<float> collinear = stackalloc float[] { 90f, 90f };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(collinear, 0f, 2, out float col0, out float col1);
    Expect(MathF.Abs(col0 - 55f) < 0.05f && MathF.Abs(col1 - 125f) < 0.05f,
        $"Collinear bearings at 90 deg must expand +/-35 deg to (55, 125): got ({col0}, {col1})");

    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(ReadOnlySpan<float>.Empty, 45f, 1, out float emp1a, out float emp1b);
    Expect(MathF.Abs(emp1a - 225f) < 0.05f && emp1b == emp1a,
        $"Empty span 1-axis must fall back to Wrap360(heading+180)=225: got ({emp1a}, {emp1b})");
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(ReadOnlySpan<float>.Empty, 45f, 2, out float emp2a, out float emp2b);
    Expect(MathF.Abs(emp2a - 190f) < 0.05f && MathF.Abs(emp2b - 260f) < 0.05f,
        $"Empty span 2-axis must fall back to 225 +/- 35 = (190, 260): got ({emp2a}, {emp2b})");

    ReadOnlySpan<float> badBearings = stackalloc float[] { float.NaN, float.PositiveInfinity, 350f, 15f };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(badBearings, float.NaN, 2, out float badMix0, out float badMix1);
    Expect(float.IsFinite(badMix0) && float.IsFinite(badMix1) &&
           MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(badMix0 - nw0)) < 0.05f &&
           MathF.Abs(AiSignatureAndDefenseMath.WrapDelta180(badMix1 - nw1)) < 0.05f,
        $"Non-finite elements must be ignored: got ({badMix0}, {badMix1}) vs ({nw0}, {nw1})");

    ReadOnlySpan<float> allBad = stackalloc float[] { float.NaN, float.NegativeInfinity };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(allBad, float.NaN, 2, out float allBad0, out float allBad1);
    Expect(float.IsFinite(allBad0) && float.IsFinite(allBad1) &&
           allBad0 >= 0f && allBad0 < 360f && allBad1 >= 0f && allBad1 < 360f,
        $"All non-finite inputs must fall back cleanly: got ({allBad0}, {allBad1})");

    ReadOnlySpan<float> antipodal = stackalloc float[] { 0f, 180f };
    AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(antipodal, 90f, 2, out float ant0, out float ant1);
    Expect(MathF.Abs(ant0 - 235f) < 0.05f && MathF.Abs(ant1 - 305f) < 0.05f,
        $"Exact antipodal bearings must fall back to reciprocal heading +/- 35 (235, 305): got ({ant0}, {ant1})");

    // 12. Racetrack stability hysteresis
    Expect(AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, 12f, 18f),
        "Active track outside WEZ+4 within 12 nm / 18 deg drift must stay undisturbed.");
    Expect(AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 34f, 30f, 0f, -18f),
        "Exact WEZ+4 boundary and negative 18 deg bearing error must stay undisturbed.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(false, false, 40f, 30f, 0f, 0f),
        "Inactive aircraft must not hold existing racetrack.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, true, 60f, 30f, 0f, 0f),
        "RWR lock/launch must break racetrack hysteresis.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 33.9f, 30f, 0f, 0f),
        "Inside WEZ+4 buffer must break racetrack hysteresis.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, 12.1f, 0f),
        "Center drift > 12 nm must break racetrack hysteresis.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, 0f, 18.1f),
        "Bearing error > 18 deg must break racetrack hysteresis.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, 0f, -18.1f),
        "Negative bearing error < -18 deg must break racetrack hysteresis.");
    Expect(!AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, float.NaN, 30f, 0f, 0f) &&
           !AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, float.PositiveInfinity, 0f, 0f) &&
           !AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, float.NaN, 0f) &&
           !AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, 0f, float.NaN),
        "NaN/Infinity inputs must fail closed (false) in ShouldKeepExistingEwRacetrack.");

    // 13. External-tank cargo offload reconciliation (vanilla ReadSupply vs ObjectBaseLoader)
    Expect(MathF.Abs(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, 8108f) - 8108f) < 0.01f,
        "F/A-18E Block III Tanker (UseLoadoutFuelAsCargo=True, FuelCapacity=0, RecoveryReserve=0) must expose 8108 kg external offload.");
    Expect(MathF.Abs(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, 3200f) - 3200f) < 0.01f,
        "Vanilla wp_taifun Tanker (4x 800 kg drop tanks, omitted FuelCapacity) must expose 3200 kg external offload.");
    Expect(MathF.Abs(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 5000f, 0f, 8108f) - 5000f) < 0.01f,
        "Explicit positive FuelCapacity must still cap external offload.");
    Expect(MathF.Abs(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 10000f, 0f, 8108f) - 8108f) < 0.01f,
        "External offload must not exceed actual loadoutFuelKg when FuelCapacity is larger.");
    Expect(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(false, 0f, 0f, 8108f) == 0f,
        "Non-loadout-cargo RefuelSystem must return 0 from external-cargo reconciliation.");
    Expect(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 2268f, 8108f) == 0f,
        "Positive RecoveryFuelReserve is already handled by vanilla ReadSupply (return 0 here).");
    Expect(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, 0f) == 0f &&
           AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, -100f) == 0f &&
           AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, float.NaN) == 0f &&
           AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, float.PositiveInfinity) == 0f &&
           AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, float.NaN, 8108f) == 0f,
        "Zero/negative/NaN/Inf inputs must return 0 safely.");
    Expect(MathF.Abs(AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, float.NaN, -5f, 8108f) - 8108f) < 0.01f,
        "NaN FuelCapacity or negative reserve treats omitted cap cleanly and returns loadoutFuelKg.");

    // 14. Zero-GC check across 100k iterations
    float RunBatch()
    {
        float acc = 0f;
        Span<float> spanBuf = stackalloc float[2];
        spanBuf[0] = 350f;
        spanBuf[1] = 15f;
        for (int i = 0; i < 100_000; i++)
        {
            var sd = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(30, 300, true, false, true, 42f, 28f, 60f);
            acc += sd.DesiredStandoffNm;
            acc += AiSupportAndStrikeMath.ComputeEscortPackageSize(6, true);
            AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(i & 3, out float ef, out float el);
            acc += ef + el;
            acc += AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(i % 3, 3, 45f);
            acc += AiSupportAndStrikeMath.ComputeClosestIntersectionDistance(2, 30f, 1f, 10f, 2f);
            acc += AiSupportAndStrikeMath.EvaluateTmaPositionUncertaintyNm(1000.0, 9f);
            AiSupportAndStrikeMath.ComputeOffsetAewStation(45f, 100f, out float ab, out float ar);
            acc += ab + ar;
            if (AiSupportAndStrikeMath.ShouldTriggerPreBingoRefuel(1600f, 1000f, 5000f, true, false, false, false, false, true))
                acc += 1f;
            acc += AiSupportAndStrikeMath.ComputeDesiredEwSupportCount(AirOpsSamThreatTier.HeavyAreaSam, true, 4);
            AiSupportAndStrikeMath.ComputeEwAxisPairingLayout((i & 3) + 1, (i & 1) == 0, out int axC, out int ax0S, out int ax1S, out bool ax0P, out bool ax1P);
            acc += axC + ax0S + ax1S + (ax0P ? 1f : 0f) + (ax1P ? 1f : 0f);
            AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(spanBuf, 180f, 2, out float ax0B, out float ax1B);
            acc += ax0B + ax1B;
            if (AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(true, false, 40f, 30f, 5f, 8f))
                acc += 1f;
            acc += AiSupportAndStrikeMath.ComputeExternalCargoOffloadKg(true, 0f, 0f, 8108f);
        }
        return acc;
    }
    RunBatch();
    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunBatch();
    long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    Expect(sink > 0f && allocBytes == 0, $"AiSupportAndStrikeMath allocated {allocBytes} bytes.");
    Console.WriteLine($"PASS: AiSupportAndStrikeMath SEAD/escort/jammer/geometry/AEW/tanker and 100k batch ({allocBytes} bytes)");
}

static void CheckAiAswMath()
{
    // 1. Symmetric rudder damping (fixes 8x slower port turn bug)
    float[] angles = { -30f, -10f, -5f, -3f, -1.5f, -0.5f, 0f, 0.5f, 1.5f, 3f, 5f, 10f, 30f };
    foreach (float deg in angles)
    {
        float rFormSprint = AiAswMath.ComputeSymmetricRudderDeg(deg, 25f, 4f, 4f, 8f);
        float rFormSprintNeg = AiAswMath.ComputeSymmetricRudderDeg(-deg, 25f, 4f, 4f, 8f);
        Expect(MathF.Abs(rFormSprint + rFormSprintNeg) < 1e-5f,
            $"FormationSprint rudder must be symmetric at {deg} deg: {rFormSprint} vs {rFormSprintNeg}");

        float rFormDrift = AiAswMath.ComputeSymmetricRudderDeg(deg, 25f, 2f, 4f, 8f);
        float rFormDriftNeg = AiAswMath.ComputeSymmetricRudderDeg(-deg, 25f, 2f, 4f, 8f);
        Expect(MathF.Abs(rFormDrift + rFormDriftNeg) < 1e-5f,
            $"FormationDrift rudder must be symmetric at {deg} deg: {rFormDrift} vs {rFormDriftNeg}");
    }

    // Regression: -30 deg port turn must produce -7.5 deg (NOT -7.5/8 = -0.9375 deg!)
    float port30 = AiAswMath.ComputeSymmetricRudderDeg(-30f, 25f, 4f, 4f, 8f);
    float stbd30 = AiAswMath.ComputeSymmetricRudderDeg(30f, 25f, 4f, 4f, 8f);
    Expect(MathF.Abs(port30 - (-7.5f)) < 1e-4f && MathF.Abs(stbd30 - 7.5f) < 1e-4f,
        $"30 deg turns must be +/-7.5 deg, got port={port30}, stbd={stbd30}");

    // Inside damping band (<4 deg): -3 deg => (-3/4)/8 = -0.09375 (below 0.25 deadband floor)
    float port3 = AiAswMath.ComputeSymmetricRudderDeg(-3f, 25f, 4f, 4f, 8f);
    Expect(MathF.Abs(port3 - (-3f / 32f)) < 1e-5f,
        $"Inside damping band -3 deg should be -0.09375, got {port3}");

    // Outside 2 deg damping band: -3 deg => -3/4 = -0.75 => deadband floor snaps to -1.0
    float driftPort3 = AiAswMath.ComputeSymmetricRudderDeg(-3f, 25f, 2f, 4f, 8f);
    float driftStbd3 = AiAswMath.ComputeSymmetricRudderDeg(3f, 25f, 2f, 4f, 8f);
    Expect(MathF.Abs(driftPort3 - (-1f)) < 1e-5f && MathF.Abs(driftStbd3 - 1f) < 1e-5f,
        $"Deadband floor 0.25..1.0 must snap symmetrically to +/-1.0: port={driftPort3}, stbd={driftStbd3}");

    // NaN / Infinity / invalid params safety
    Expect(AiAswMath.ComputeSymmetricRudderDeg(float.NaN, 25f, 4f) == 0f &&
           AiAswMath.ComputeSymmetricRudderDeg(float.PositiveInfinity, 25f, 4f) == 0f &&
           AiAswMath.ComputeSymmetricRudderDeg(10f, -5f, 4f) == 0f &&
           AiAswMath.ComputeSymmetricRudderDeg(10f, 25f, 4f, 0f) == 0f,
        "Non-finite or invalid rudder parameters must return 0.");

    // 2. Closing trend hysteresis
    Expect(AiAswMath.EvaluateClosingTrend(2.5f, 2.4f, false) == true, "Range drop > hysteresis must mark closing.");
    Expect(AiAswMath.EvaluateClosingTrend(2.4f, 2.5f, true) == false, "Range increase > hysteresis must mark opening.");
    Expect(AiAswMath.EvaluateClosingTrend(2.5f, 2.495f, false) == false, "Sub-hysteresis jitter must preserve prior state.");
    Expect(AiAswMath.EvaluateClosingTrend(float.NaN, 2.0f, true) == true, "NaN sample must preserve prior state.");

    // 3. Surface torpedo evasion (strictly observable)
    var surfClose = AiAswMath.EvaluateSurfaceTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: 20f, estimatedRangeNm: 1.2f,
        isClosing: true, isActivePing: true, nonClosingElapsedSec: 0f);
    Expect(surfClose.Telegraph == 5 && surfClose.ShouldAttemptNoisemaker && !surfClose.ShouldFinish && surfClose.RudderDeg < 0f,
        $"Close starboard torpedo must trigger flank, port turn, noisemaker, no exit: tele={surfClose.Telegraph}, rud={surfClose.RudderDeg}");

    var surfOpenCruise = AiAswMath.EvaluateSurfaceTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: -120f, estimatedRangeNm: 3.5f,
        isClosing: false, isActivePing: false, nonClosingElapsedSec: 45f);
    Expect(surfOpenCruise.Telegraph == 3 && !surfOpenCruise.ShouldAttemptNoisemaker && !surfOpenCruise.ShouldFinish,
        $"Opening >3 nmi before sustained timer must cruise without exiting: tele={surfOpenCruise.Telegraph}, fin={surfOpenCruise.ShouldFinish}");

    var surfExit = AiAswMath.EvaluateSurfaceTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: -120f, estimatedRangeNm: 3.5f,
        isClosing: false, isActivePing: false, nonClosingElapsedSec: 121f);
    Expect(surfExit.ShouldFinish && surfExit.Telegraph == 3,
        "Sustained non-closing beyond safe range must finish surface evasion.");

    var surfLost = AiAswMath.EvaluateSurfaceTorpedoEvasion(
        hasTrack: false, bearingOffBowDeg: 0f, estimatedRangeNm: float.NaN,
        isClosing: false, isActivePing: false, nonClosingElapsedSec: 125f);
    Expect(surfLost.ShouldFinish && surfLost.RudderDeg == 0f && !surfLost.ShouldAttemptNoisemaker,
        "Lost track past sustained timeout must finish cleanly.");

    // Crossing bearing-rate tie-breaker near dead ahead (+rate => torpedo crossing starboard => turn port)
    var surfDeadAheadRate = AiAswMath.EvaluateSurfaceTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: 0f, estimatedRangeNm: 1.0f,
        isClosing: true, isActivePing: false, nonClosingElapsedSec: 0f, crossingBearingRateDegPerSec: 1.5f);
    Expect(surfDeadAheadRate.RudderDeg < 0f,
        $"Dead-ahead torpedo crossing starboard must bias port turn: rud={surfDeadAheadRate.RudderDeg}");

    // 4. Submarine torpedo evasion (own-bathythermograph depth + 100 ft seabed floor)
    float layerUnity = -200f * AiAswMath.FeetToUnity;
    float deepSeabedUnity = -2000f * AiAswMath.FeetToUnity;
    float shallowSeabedUnity = -250f * AiAswMath.FeetToUnity;

    // Above layer => preset 5 (below layer), not clamped in deep water
    var subAboveLayer = AiAswMath.EvaluateSubmarineTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: 30f, estimatedRangeNm: 1.5f,
        isClosing: true, isActivePing: false, nonClosingElapsedSec: 0f, noisemakerTurnBiasDeg: 0f,
        ownAltUnity: -100f * AiAswMath.FeetToUnity, ownLayerHeightUnity: layerUnity,
        presetDepth5Feet: 300f, presetDepth6Feet: 900f, seabedHeightUnity: deepSeabedUnity);
    Expect(!subAboveLayer.UseDeepTestDepth && !subAboveLayer.ShouldClampSeabed &&
           subAboveLayer.Telegraph == 5 && subAboveLayer.PanicMode && subAboveLayer.ShouldAttemptNoisemaker &&
           MathF.Abs(subAboveLayer.SafeTargetAltUnity - (-300f * AiAswMath.FeetToUnity)) < 1e-4f,
        $"Sub above layer must pick preset 5 & flank stern-to: deep={subAboveLayer.UseDeepTestDepth}, clamp={subAboveLayer.ShouldClampSeabed}");

    // Already below layer => preset 6 (deep/test depth)
    var subBelowLayer = AiAswMath.EvaluateSubmarineTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: -40f, estimatedRangeNm: 2.5f,
        isClosing: false, isActivePing: false, nonClosingElapsedSec: 10f, noisemakerTurnBiasDeg: 0f,
        ownAltUnity: -300f * AiAswMath.FeetToUnity, ownLayerHeightUnity: layerUnity,
        presetDepth5Feet: 300f, presetDepth6Feet: 900f, seabedHeightUnity: deepSeabedUnity);
    Expect(subBelowLayer.UseDeepTestDepth && !subBelowLayer.ShouldClampSeabed &&
           subBelowLayer.Telegraph == 4 && !subBelowLayer.PanicMode && !subBelowLayer.ShouldAttemptNoisemaker && !subBelowLayer.ShouldFinish,
        $"Sub below layer & opening >2 nmi must pick preset 6, beam sprint tele 4, non-panic: deep={subBelowLayer.UseDeepTestDepth}, tele={subBelowLayer.Telegraph}");

    // No thermal layer (layerHeight >= 0) => preset 6, clamped >= seabed + 100 ft (-150 ft in 250 ft water!)
    var subShallowClamp = AiAswMath.EvaluateSubmarineTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: 10f, estimatedRangeNm: 1.0f,
        isClosing: true, isActivePing: true, nonClosingElapsedSec: 0f, noisemakerTurnBiasDeg: 20f,
        ownAltUnity: -80f * AiAswMath.FeetToUnity, ownLayerHeightUnity: 0f,
        presetDepth5Feet: 300f, presetDepth6Feet: 900f, seabedHeightUnity: shallowSeabedUnity);
    float expectedFloor = shallowSeabedUnity + 100f * AiAswMath.FeetToUnity;
    Expect(subShallowClamp.UseDeepTestDepth && subShallowClamp.ShouldClampSeabed &&
           MathF.Abs(subShallowClamp.SafeTargetAltUnity - expectedFloor) < 1e-5f,
        $"Sub in 250 ft water must clamp to seabed+100 ft (-150 ft): got={subShallowClamp.SafeTargetAltUnity}, expected={expectedFloor}");

    // Sustained non-closing exit >= 60 s
    var subExit = AiAswMath.EvaluateSubmarineTorpedoEvasion(
        hasTrack: true, bearingOffBowDeg: 170f, estimatedRangeNm: 3.0f,
        isClosing: false, isActivePing: false, nonClosingElapsedSec: 61f, noisemakerTurnBiasDeg: 0f,
        ownAltUnity: -300f * AiAswMath.FeetToUnity, ownLayerHeightUnity: layerUnity,
        presetDepth5Feet: 300f, presetDepth6Feet: 900f, seabedHeightUnity: deepSeabedUnity);
    Expect(subExit.ShouldFinish && !subExit.PanicMode,
        "Submarine sustained non-closing >= 60 s beyond 2 nmi must finish evasion.");

    // 5. IsLaunchLikelySeenFromTrack boundaries
    Expect(AiAswMath.IsLaunchLikelySeenFromTrack(true, 49.9f), "Air < 50 nmi must see launch.");
    Expect(!AiAswMath.IsLaunchLikelySeenFromTrack(true, 50.0f) && !AiAswMath.IsLaunchLikelySeenFromTrack(true, 50.1f),
        "Air >= 50 nmi must not see launch.");
    Expect(AiAswMath.IsLaunchLikelySeenFromTrack(false, 24.9f), "Vessel < 25 nmi must see launch.");
    Expect(!AiAswMath.IsLaunchLikelySeenFromTrack(false, 25.0f) && !AiAswMath.IsLaunchLikelySeenFromTrack(false, 25.1f),
        "Vessel >= 25 nmi must not see launch.");
    Expect(!AiAswMath.IsLaunchLikelySeenFromTrack(true, float.NaN) && !AiAswMath.IsLaunchLikelySeenFromTrack(false, -1f),
        "NaN / negative range must return false.");

    // 6. Zero-GC check across 100k iterations
    float RunAswBatch()
    {
        float acc = 0f;
        for (int i = 0; i < 100_000; i++)
        {
            acc += AiAswMath.ComputeSymmetricRudderDeg((i & 63) - 32f, 25f, 4f, 4f, 8f);
            var s = AiAswMath.EvaluateSurfaceTorpedoEvasion(true, 25f, 1.5f, true, false, 0f);
            acc += s.RudderDeg + s.Telegraph;
            var sub = AiAswMath.EvaluateSubmarineTorpedoEvasion(
                true, -35f, 1.8f, true, true, 0f, 20f,
                -100f * AiAswMath.FeetToUnity, layerUnity, 300f, 900f, shallowSeabedUnity);
            acc += sub.RudderDeg + sub.SafeTargetAltUnity;
            if (AiAswMath.IsLaunchLikelySeenFromTrack((i & 1) == 0, 20f))
                acc += 1f;
        }
        return acc;
    }
    RunAswBatch();
    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunAswBatch();
    long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    Expect(!float.IsNaN(sink) && allocBytes == 0, $"AiAswMath allocated {allocBytes} bytes.");
    Console.WriteLine($"PASS: AiAswMath symmetric rudder, surface/sub evasion, depth clamp, launch visibility and 100k batch ({allocBytes} bytes)");
}

static void CheckAiAswAssignmentMath()
{
    static AswCandidateFacts MakeCandidate(
        int id,
        bool isHelo = false,
        bool isAc = false,
        bool isVessel = false,
        bool isSub = false,
        bool isAlive = true,
        bool hasControl = true,
        bool isPlayer = false,
        bool isPlayerOverride = false,
        bool isAirborne = true,
        bool isEvading = false,
        bool isRtb = false,
        bool isBusy = false,
        bool alreadyInvestigating = false,
        bool isCarrierHvu = false,
        bool isAew = false,
        bool isTanker = false,
        bool isFighter = false,
        bool isMpaOrAswRole = false,
        bool isMpaRole = false,
        bool isAttackSubRole = false,
        bool hasStrikeLoadout = false,
        bool hasSonar = false,
        bool hasDipping = false,
        bool hasBuoys = false,
        bool hasAswOrd = false,
        float distSq = 100f)
    {
        return new AswCandidateFacts(
            id, isHelo, isAc, isVessel, isSub,
            isAlive, hasControl, isPlayer, isPlayerOverride, isAirborne,
            isEvading, isRtb, isBusy, alreadyInvestigating,
            isCarrierHvu, isAew, isTanker, isFighter,
            isMpaOrAswRole, isMpaRole, isAttackSubRole, hasStrikeLoadout,
            hasSonar, hasDipping, hasBuoys, hasAswOrd, distSq);
    }

    // 1. Priority ordering: Helo -> MPA -> Screen Vessel -> Sub
    var helo = MakeCandidate(10, isHelo: true, hasDipping: true, distSq: 5000f);
    var mpa = MakeCandidate(20, isAc: true, isMpaOrAswRole: true, isMpaRole: true, hasBuoys: true, distSq: 1000f);
    var vessel = MakeCandidate(30, isVessel: true, hasSonar: true, distSq: 100f);
    var sub = MakeCandidate(40, isSub: true, isAttackSubRole: true, hasSonar: true, distSq: 10f);

    var cHelo = AiAswAssignmentMath.ClassifyCandidate(in helo);
    var cMpa = AiAswAssignmentMath.ClassifyCandidate(in mpa);
    var cVessel = AiAswAssignmentMath.ClassifyCandidate(in vessel);
    var cSub = AiAswAssignmentMath.ClassifyCandidate(in sub);
    Expect(cHelo == AswAssetClass.Helicopter && cMpa == AswAssetClass.MpaAircraft &&
           cVessel == AswAssetClass.ScreenVessel && cSub == AswAssetClass.Submarine,
        "Expected exact priority classifications for Helo/MPA/Vessel/Sub.");
    Expect(AiAswAssignmentMath.Outranks(cHelo, 5000f, 10, cMpa, 1000f, 20), "Helo must outrank MPA.");
    Expect(AiAswAssignmentMath.Outranks(cMpa, 1000f, 20, cVessel, 100f, 30), "MPA must outrank Screen Vessel.");
    Expect(AiAswAssignmentMath.Outranks(cVessel, 100f, 30, cSub, 10f, 40), "Screen Vessel must outrank Sub.");
    Expect(!AiAswAssignmentMath.Outranks(cSub, 10f, 40, cHelo, 5000f, 10), "Sub must not outrank Helo.");

    // Same class distance + deterministic UnitId tie-break
    Expect(AiAswAssignmentMath.Outranks(cVessel, 50f, 99, cVessel, 100f, 1), "Closer vessel must win.");
    Expect(AiAswAssignmentMath.Outranks(cVessel, 50f, 1, cVessel, 50f, 2), "Lower UnitId tie-break must win.");

    // 2. Exclusions (Carrier/CVS/CVL/ASuW_VLR, AEW, Tanker, Fighter, Strike, SSBN, Evading, RTB, PlayerOverride, grounded, dead)
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(1, isVessel: true, hasSonar: true, isCarrierHvu: true)) == AswAssetClass.None, "Carrier/CVS/CVL/ASuW_VLR must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(2, isAc: true, isAew: true, hasBuoys: true)) == AswAssetClass.None, "AEW must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(3, isAc: true, isTanker: true, hasBuoys: true)) == AswAssetClass.None, "Tanker must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(4, isAc: true, isFighter: true, hasAswOrd: true)) == AswAssetClass.None, "Fighter/CAP must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(5, isAc: true, hasStrikeLoadout: true, hasAswOrd: true)) == AswAssetClass.None, "Active strike-loaded non-MPA must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(6, isAc: true, isMpaOrAswRole: true, isMpaRole: true, hasStrikeLoadout: true, hasBuoys: true)) == AswAssetClass.MpaAircraft, "Dedicated MPA with buoys + ASuW missiles stays eligible.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(7, isSub: true, isAttackSubRole: false, hasSonar: true)) == AswAssetClass.None, "SSB/SSBN must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(8, isHelo: true, hasBuoys: true, isEvading: true)) == AswAssetClass.None, "Evading unit must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(9, isHelo: true, hasBuoys: true, isRtb: true)) == AswAssetClass.None, "RTB/Bingo unit must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(11, isHelo: true, hasBuoys: true, isPlayerOverride: true)) == AswAssetClass.None, "PlayerOverride unit must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(12, isHelo: true, hasBuoys: true, isPlayer: true)) == AswAssetClass.None, "Player-owned unit must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(13, isHelo: true, hasBuoys: true, isAirborne: false)) == AswAssetClass.None, "Grounded helo must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(14, isVessel: true, hasSonar: true, alreadyInvestigating: true)) == AswAssetClass.None, "Already investigating unit must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(15, isVessel: true, hasSonar: true, distSq: float.NaN)) == AswAssetClass.None, "NaN distance must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(16, isVessel: true, hasSonar: false)) == AswAssetClass.None, "Vessel without sonar must be excluded.");
    // Regression: unarmed/ferry MPA (no buoys, no ASW ordnance, no dipping/towed) must NOT outrank armed destroyer.
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(18, isAc: true, isMpaOrAswRole: true, isMpaRole: true, hasBuoys: false, hasAswOrd: false, hasDipping: false)) == AswAssetClass.None,
        "Unarmed/ferry MPA without ASW kit must be excluded.");
    // Regression: strike-loaded dual-role ASW helo with dipping sonar but NO buoys/ASW torpedoes must be excluded.
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(19, isHelo: true, isMpaOrAswRole: true, hasSonar: true, hasDipping: true, hasStrikeLoadout: true, hasBuoys: false, hasAswOrd: false)) == AswAssetClass.None,
        "Strike-loaded helo without buoys or ASW ordnance must be excluded.");
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(20, isHelo: true, isMpaOrAswRole: true, hasSonar: true, hasDipping: true, hasStrikeLoadout: true, hasBuoys: true)) == AswAssetClass.Helicopter,
        "Dual-role helo carrying ASW buoys stays eligible.");
    // Sonobuoy-only helo (no dipping sonar) must still qualify!
    Expect(AiAswAssignmentMath.ClassifyCandidate(MakeCandidate(17, isHelo: true, hasDipping: false, hasBuoys: true)) == AswAssetClass.Helicopter, "Sonobuoy-only helo (SH-2F) must qualify.");

    // 3. Taskforce-scoped cap (1-2 investigators per track)
    Expect(AiAswAssignmentMath.ComputeInvestigatorCap(isConfirmedHostile: false, hasExtraIdleAssets: true) == 1, "Unknown track caps at 1.");
    Expect(AiAswAssignmentMath.ComputeInvestigatorCap(isConfirmedHostile: true, hasExtraIdleAssets: false) == 1, "Confirmed hostile without extra idle assets caps at 1.");
    Expect(AiAswAssignmentMath.ComputeInvestigatorCap(isConfirmedHostile: true, hasExtraIdleAssets: true) == 2, "Confirmed hostile with extra idle assets allows 2.");
    Expect(AiAswAssignmentMath.CanAssignMoreInvestigators(0, false, false), "0 -> 1 allowed.");
    Expect(!AiAswAssignmentMath.CanAssignMoreInvestigators(1, false, true), "1 -> 2 blocked on unconfirmed.");
    Expect(AiAswAssignmentMath.CanAssignMoreInvestigators(1, true, true), "1 -> 2 allowed on confirmed hostile with spare.");
    Expect(!AiAswAssignmentMath.CanAssignMoreInvestigators(2, true, true), "2 -> 3 always blocked.");

    // 4. Passive-first -> active sonobuoy fallback + EMCON / Hold / PlayerOverride
    Expect(AiAswAssignmentMath.SelectSonobuoy(true, 4, true, 4, emconActive: true, weaponsHold: false, playerOverride: false) == SonobuoySelection.Passive,
        "Passive sonobuoy allowed even under EMCON.");
    Expect(AiAswAssignmentMath.SelectSonobuoy(true, 0, true, 4, emconActive: false, weaponsHold: false, playerOverride: false) == SonobuoySelection.Active,
        "Active sonobuoy fallback when passive exhausted and EMCON off.");
    Expect(AiAswAssignmentMath.SelectSonobuoy(true, 0, true, 4, emconActive: true, weaponsHold: false, playerOverride: false) == SonobuoySelection.None,
        "Active sonobuoy blocked under EMCON.");
    Expect(AiAswAssignmentMath.SelectSonobuoy(true, 4, true, 4, emconActive: false, weaponsHold: true, playerOverride: false) == SonobuoySelection.None,
        "Weapons Hold blocks all sonobuoys.");
    Expect(AiAswAssignmentMath.SelectSonobuoy(true, 4, true, 4, emconActive: false, weaponsHold: false, playerOverride: true) == SonobuoySelection.None,
        "PlayerOverride blocks all sonobuoys.");

    // 5. Surface-search radar & AI-only MPA patrol transition gates
    Expect(AiAswAssignmentMath.ShouldEnableSurfaceSearchRadar(false, false, false), "Radar allowed when EMCON off, not excluded, not overridden.");
    Expect(!AiAswAssignmentMath.ShouldEnableSurfaceSearchRadar(true, false, false), "EMCON blocks surface radar.");
    Expect(!AiAswAssignmentMath.ShouldEnableSurfaceSearchRadar(false, true, false), "_excludeFromAIRadarRoutine blocks surface radar.");
    Expect(!AiAswAssignmentMath.ShouldEnableSurfaceSearchRadar(false, false, true), "PlayerOverride blocks surface radar.");

    Expect(AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(false, true, false, true, 20f, 50f), "AI MPA within 1.1x orbit enters patrol.");
    Expect(!AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(true, true, false, true, 20f, 50f), "Player MPA blocked (experimental flag stays false).");
    Expect(!AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(false, true, true, true, 20f, 50f), "PlayerOverride MPA blocked.");
    Expect(!AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(false, true, false, false, 20f, 50f), "Non-MPA aircraft blocked.");
    Expect(!AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(false, true, false, true, 60f, 50f), "MPA outside 1.1x orbit radius waits.");
    Expect(!AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(false, true, false, true, isExcludedRole: true, isRtbOrRefuelOrAttack: false, 10f, 50f), "AEW/Tanker/Fighter dual-tagged MPA blocked.");
    Expect(!AiAswAssignmentMath.ShouldEnterAiMpaMaritimePatrol(false, true, false, true, isExcludedRole: false, isRtbOrRefuelOrAttack: true, 10f, 50f), "RTB/Refuel/Attack MPA blocked.");

    // 6. Speed clamps (including SH-2F 138 kt < hardcoded 150 kt!), altitude, cooldown & salvo
    float sh2fSpeed = AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(150f, 0f, 138f, isHelicopter: true);
    Expect(MathF.Abs(sh2fSpeed - 124.2f) < 0.01f, $"SH-2F drop speed must clamp to 0.90*138=124.2 kt, got {sh2fSpeed}.");
    float p3cSpeed = AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(150f, 105f, 270f, isHelicopter: false);
    Expect(MathF.Abs(p3cSpeed - 150f) < 0.01f, $"P-3C drop speed stays 150 kt, got {p3cSpeed}.");
    float highStallSpeed = AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(120f, 140f, 300f, isHelicopter: false);
    Expect(MathF.Abs(highStallSpeed - 161f) < 0.01f, $"Fixed-wing stall margin 1.15*140=161 kt, got {highStallSpeed}.");
    float nanSpeed = AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(float.NaN, float.NaN, 120f, isHelicopter: true);
    Expect(MathF.Abs(nanSpeed - 108f) < 0.01f, $"NaN desired clamps to safe envelope 108 kt, got {nanSpeed}.");

    float altOk = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(3.7f, 29.4f, 0.87f, 5f);
    Expect(MathF.Abs(altOk - 16.55f) < 0.01f, $"Expected midpoint alt 16.55, got {altOk}.");
    float altInverted = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(20f, 10f, 0.87f, 5f);
    Expect(MathF.Abs(altInverted - 15f) < 0.01f, $"Inverted launch band must average cleanly, got {altInverted}.");
    float altNaN = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(float.NaN, -1f, 2f, 5f);
    Expect(MathF.Abs(altNaN - 5f) < 0.01f, $"Invalid launch band falls back cleanly, got {altNaN}.");
    float altCeil = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(10f, 200f, 0.87f, 5f, maxCeilingUnity: 72f);
    Expect(MathF.Abs(altCeil - 64.8f) < 0.01f, $"High Workshop buoy band must clamp to 0.90*ceiling=64.8, got {altCeil}.");
    float altCeilBelowFloor = AiAswAssignmentMath.ClampSonobuoyDropAltitudeUnity(10f, 200f, 5f, 5f, maxCeilingUnity: 2f);
    Expect(MathF.Abs(altCeilBelowFloor - 5f) < 0.01f, $"Ceiling below floor must stay >= minSafeAltUnity, got {altCeilBelowFloor}.");

    Expect(MathF.Abs(AiAswAssignmentMath.ComputeSonobuoyCooldownSec(2400f, 1300f) - 1300f) < 0.01f, "Helo cooldown takes min(lifetime, default).");
    Expect(MathF.Abs(AiAswAssignmentMath.ComputeSonobuoyCooldownSec(10f, 0f) - 60f) < 0.01f, "Cooldown floors at 60 s.");
    Expect(AiAswAssignmentMath.ComputeSafeSalvoUpperBound(0) == 0 &&
           AiAswAssignmentMath.ComputeSafeSalvoUpperBound(2) == 2 &&
           AiAswAssignmentMath.ComputeSafeSalvoUpperBound(12) == 5,
        "Salvo upper bound clamping failed.");

    // 7. Zero-GC check across 100k iterations
    int RunAssignBatch()
    {
        int acc = 0;
        for (int i = 0; i < 100_000; i++)
        {
            var cls = AiAswAssignmentMath.ClassifyCandidate(in mpa);
            if (AiAswAssignmentMath.Outranks(cHelo, 5000f, 10, cls, 1000f, 20)) acc++;
            if (AiAswAssignmentMath.SelectSonobuoy(true, i & 1, true, 4, (i & 2) != 0, false, false) != SonobuoySelection.None) acc++;
            acc += (int)AiAswAssignmentMath.ClampSonobuoyDropSpeedKnots(150f, 0f, 138f, true);
        }
        return acc;
    }
    RunAssignBatch();
    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    int sink = RunAssignBatch();
    long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    Expect(sink > 0 && allocBytes == 0, $"AiAswAssignmentMath allocated {allocBytes} bytes.");
    Console.WriteLine($"PASS: AiAswAssignmentMath priority, exclusions, cap, sonobuoy fallback, clamps and 100k batch ({allocBytes} bytes)");
}

static void CheckAiSupportSelfDefenseMath()
{
    // 1. Mode parsing & formatting
    Expect(AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode(null) == SupportSelfDefenseMode.AutoSupport, "Null defaults to AutoSupport.");
    Expect(AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode("Auto (Support)") == SupportSelfDefenseMode.AutoSupport, "Parse Auto (Support).");
    Expect(AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode("Self-Defense Only") == SupportSelfDefenseMode.AlwaysOn, "Parse Self-Defense Only.");
    Expect(AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode("On") == SupportSelfDefenseMode.AlwaysOn, "Parse On alias.");
    Expect(AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode("Standard") == SupportSelfDefenseMode.Off, "Parse Standard.");
    Expect(AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode("Off") == SupportSelfDefenseMode.Off, "Parse Off alias.");
    Expect(AiSupportSelfDefenseMath.FormatSupportSelfDefenseMode(SupportSelfDefenseMode.AutoSupport) == "Auto (Support)", "Format AutoSupport.");
    Expect(AiSupportSelfDefenseMath.FormatSupportSelfDefenseMode(SupportSelfDefenseMode.AlwaysOn) == "Self-Defense Only", "Format AlwaysOn.");
    Expect(AiSupportSelfDefenseMath.FormatSupportSelfDefenseMode(SupportSelfDefenseMode.Off) == "Standard", "Format Off.");

    // 2. Default support aircraft classification
    Expect(AiSupportSelfDefenseMath.IsDefaultSupportAircraft(
        canTanker: true, hasEwRole: false, hasAewRole: false, hasMpaRole: false, hasReconRole: false,
        hasTransportOrSarRole: false, hasOffensiveStrikeOrFighterRole: true, isOnExplicitStrikeTask: false),
        "Buddy-tanker F/A-18E with Fighter role must still classify as default support aircraft.");
    Expect(AiSupportSelfDefenseMath.IsDefaultSupportAircraft(
        canTanker: false, hasEwRole: true, hasAewRole: false, hasMpaRole: false, hasReconRole: false,
        hasTransportOrSarRole: false, hasOffensiveStrikeOrFighterRole: true, isOnExplicitStrikeTask: true),
        "Standoff EW aircraft (EA-18G) must classify as default support aircraft.");
    Expect(AiSupportSelfDefenseMath.IsDefaultSupportAircraft(
        canTanker: false, hasEwRole: false, hasAewRole: true, hasMpaRole: false, hasReconRole: false,
        hasTransportOrSarRole: false, hasOffensiveStrikeOrFighterRole: false, isOnExplicitStrikeTask: false),
        "AEW aircraft classifies as default support aircraft.");
    Expect(!AiSupportSelfDefenseMath.IsDefaultSupportAircraft(
        canTanker: false, hasEwRole: false, hasAewRole: false, hasMpaRole: false, hasReconRole: true,
        hasTransportOrSarRole: false, hasOffensiveStrikeOrFighterRole: true, isOnExplicitStrikeTask: false),
        "Fighter-bomber with Recon secondary tag must NOT auto-lock into Self-Defense Only.");
    Expect(!AiSupportSelfDefenseMath.IsDefaultSupportAircraft(
        canTanker: false, hasEwRole: false, hasAewRole: false, hasMpaRole: true, hasReconRole: false,
        hasTransportOrSarRole: false, hasOffensiveStrikeOrFighterRole: false, isOnExplicitStrikeTask: true),
        "MPA on explicit strike/ASW task is not forced into Self-Defense Only.");

    // 3. Resolution with player manual override
    Expect(!AiSupportSelfDefenseMath.ResolveSelfDefenseActive(SupportSelfDefenseMode.AlwaysOn, true, hasPlayerManualTargetOrder: true),
        "Explicit player manual target order always overrides Self-Defense Only.");
    Expect(AiSupportSelfDefenseMath.ResolveSelfDefenseActive(SupportSelfDefenseMode.AlwaysOn, false, false),
        "AlwaysOn enables Self-Defense Only even on non-support aircraft.");
    Expect(!AiSupportSelfDefenseMath.ResolveSelfDefenseActive(SupportSelfDefenseMode.Off, true, false),
        "Standard (Off) disables Self-Defense Only even on tankers.");

    // 4. Air target SROE: Tanker with AIM-260 (100 nm) vs KJ-600 AEW at 121 nm & 20 nm -> ALWAYS BLOCKED
    var tankerVsKjFar = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        targetIsWeapon: false, isObservedInboundWeapon: false, hasRwrLaunchWarning: false,
        targetIsAirUnit: true, targetIsArmedFighterOrAttack: false, targetIsNonThreatSupport: true,
        targetHasRwrAirLockOnSelf: false, rangeNm: 121.7f, closingSpeedKt: 200f, targetNoseOffAngleDeg: 10f, ownMaxAamRangeNm: 108f);
    Expect(!tankerVsKjFar.AllowEngage && tankerVsKjFar.Reason == SupportSelfDefenseReason.BlockedNonThreatTarget,
        "Tanker must never engage KJ-600 AEW at 121.7 nm.");

    var tankerVsKjClose = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        targetIsWeapon: false, isObservedInboundWeapon: false, hasRwrLaunchWarning: false,
        targetIsAirUnit: true, targetIsArmedFighterOrAttack: false, targetIsNonThreatSupport: true,
        targetHasRwrAirLockOnSelf: false, rangeNm: 18f, closingSpeedKt: 300f, targetNoseOffAngleDeg: 5f, ownMaxAamRangeNm: 108f);
    Expect(!tankerVsKjClose.AllowEngage && tankerVsKjClose.Reason == SupportSelfDefenseReason.BlockedNonThreatTarget,
        "Tanker must never engage unarmed KJ-600 AEW even inside 20 nm.");

    // 5. Air target SROE: Armed fighter vs bubble cap (AIM-260 capped to 35 nm), hot vs cold
    var distantFighter = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, false, rangeNm: 55f, closingSpeedKt: 800f, targetNoseOffAngleDeg: 5f, ownMaxAamRangeNm: 108f);
    Expect(!distantFighter.AllowEngage && distantFighter.Reason == SupportSelfDefenseReason.BlockedOutOfEnvelope,
        "Armed fighter at 55 nm without RWR lock must stay outside 35 nm BVR self-defense bubble.");

    var hotClosingFighter = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, false, rangeNm: 28f, closingSpeedKt: 650f, targetNoseOffAngleDeg: 18f, ownMaxAamRangeNm: 108f);
    Expect(hotClosingFighter.AllowEngage && hotClosingFighter.PreferRetrogradeDrag &&
           hotClosingFighter.Reason == SupportSelfDefenseReason.ClosingArmedFighter,
        "Hot closing fighter at 28 nm triggers preemptive self-defense shot + retrograde drag.");

    var coldRetreatingFighter = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, false, rangeNm: 22f, closingSpeedKt: -200f, targetNoseOffAngleDeg: 165f, ownMaxAamRangeNm: 108f);
    Expect(!coldRetreatingFighter.AllowEngage && coldRetreatingFighter.Reason == SupportSelfDefenseReason.BlockedColdAspect,
        "Cold/retreating fighter at 22 nm must be disengaged (no chase).");

    var wvrCloseFighter = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, false, rangeNm: 9f, closingSpeedKt: 40f, targetNoseOffAngleDeg: 60f, ownMaxAamRangeNm: 12f);
    Expect(wvrCloseFighter.AllowEngage && wvrCloseFighter.Reason == SupportSelfDefenseReason.ClosingArmedFighter,
        "Point-blank fighter inside 12 nm triggers WVR self-defense.");

    // 6. RWR air-intercept STT lock & inbound weapon
    var rwrLockedFighter = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, targetHasRwrAirLockOnSelf: true,
        rangeNm: 48f, closingSpeedKt: 500f, targetNoseOffAngleDeg: 10f, ownMaxAamRangeNm: 65f);
    Expect(rwrLockedFighter.AllowEngage && rwrLockedFighter.PreferRetrogradeDrag &&
           rwrLockedFighter.Reason == SupportSelfDefenseReason.RwrAirLock,
        "Active RWR STT air lock within bounded shoot-back range triggers immediate preemptive self-defense.");

    var rwrLockedTooFar = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, targetHasRwrAirLockOnSelf: true,
        rangeNm: 85f, closingSpeedKt: 500f, targetNoseOffAngleDeg: 10f, ownMaxAamRangeNm: 108f);
    Expect(!rwrLockedTooFar.AllowEngage && rwrLockedTooFar.PreferRetrogradeDrag &&
           rwrLockedTooFar.Reason == SupportSelfDefenseReason.BlockedOutOfEnvelope,
        "RWR lock beyond 60 nm max shoot-back cap must request retrograde without cross-map chase.");

    var inboundMissile = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        targetIsWeapon: true, isObservedInboundWeapon: true, hasRwrLaunchWarning: true,
        false, false, false, false, rangeNm: 15f, closingSpeedKt: 1800f, targetNoseOffAngleDeg: 0f, ownMaxAamRangeNm: 65f);
    Expect(inboundMissile.AllowEngage && inboundMissile.Reason == SupportSelfDefenseReason.ObservedInboundWeapon,
        "Observed inbound weapon allowed.");

    var passingMissile = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        targetIsWeapon: true, isObservedInboundWeapon: false, hasRwrLaunchWarning: false,
        false, false, false, false, rangeNm: 15f, closingSpeedKt: 0f, targetNoseOffAngleDeg: 90f, ownMaxAamRangeNm: 65f);
    Expect(!passingMissile.AllowEngage, "Non-inbound weapon blocked.");

    // 7. EA-18G dual-hatted safe-orbit reactive SEAD ARMs
    var growlerSafeSelfLock = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
        isEwAircraft: true, hasArmAmmo: true, targetIsEmittingRadarThreat: true,
        targetLockingSelf: true, targetThreateningSupportedPackage: false,
        rangeToTargetNm: 75f, maxArmRangeNm: 100f, estimatedTargetSamWezNm: 55f);
    Expect(growlerSafeSelfLock.AllowEngage && !growlerSafeSelfLock.PreferRetrogradeDrag &&
           growlerSafeSelfLock.Reason == SupportSelfDefenseReason.ReactiveSeadSelfLock,
        "EA-18G locking SAM outside WEZ + 6 nm allowed reactive ARM.");

    var growlerSafePackageThreat = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
        isEwAircraft: true, hasArmAmmo: true, targetIsEmittingRadarThreat: true,
        targetLockingSelf: false, targetThreateningSupportedPackage: true,
        rangeToTargetNm: 80f, maxArmRangeNm: 100f, estimatedTargetSamWezNm: 65f);
    Expect(growlerSafePackageThreat.AllowEngage &&
           growlerSafePackageThreat.Reason == SupportSelfDefenseReason.ReactiveSeadPackageThreat,
        "EA-18G package-threatening emitting SAM outside WEZ allowed reactive ARM.");

    var growlerInsideWezPackageOnly = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
        isEwAircraft: true, hasArmAmmo: true, targetIsEmittingRadarThreat: true,
        targetLockingSelf: false, targetThreateningSupportedPackage: true,
        rangeToTargetNm: 58f, maxArmRangeNm: 100f, estimatedTargetSamWezNm: 55f);
    Expect(!growlerInsideWezPackageOnly.AllowEngage && growlerInsideWezPackageOnly.Reason == SupportSelfDefenseReason.BlockedInsideSamWez,
        "EA-18G inside SAM WEZ + margin must not take non-self-lock package ARM shot.");

    var growlerInsideWezSelfLock = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
        isEwAircraft: true, hasArmAmmo: true, targetIsEmittingRadarThreat: true,
        targetLockingSelf: true, targetThreateningSupportedPackage: false,
        rangeToTargetNm: 58f, maxArmRangeNm: 100f, estimatedTargetSamWezNm: 55f);
    Expect(growlerInsideWezSelfLock.AllowEngage && growlerInsideWezSelfLock.PreferRetrogradeDrag &&
           growlerInsideWezSelfLock.Reason == SupportSelfDefenseReason.ReactiveSeadSelfLock,
        "EA-18G actively locked by SAM inside WEZ may fire self-defense ARM while retrograding.");

    var tankerArmBlocked = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
        isEwAircraft: false, hasArmAmmo: true, targetIsEmittingRadarThreat: true,
        targetLockingSelf: true, targetThreateningSupportedPackage: true,
        rangeToTargetNm: 75f, maxArmRangeNm: 100f, estimatedTargetSamWezNm: 55f);
    Expect(!tankerArmBlocked.AllowEngage, "Non-EW tanker must not execute reactive SEAD.");

    // 8. Tanker fuel drop guard, pursuit telegraph clamp & retrograde drag heading
    Expect(AiSupportSelfDefenseMath.ShouldBlockTankerCombatDropTanks(true, 6457f, isInActiveMissileEvasion: false),
        "Buddy tanker with transferable fuel blocks non-evasion drop-tank jettison.");
    Expect(!AiSupportSelfDefenseMath.ShouldBlockTankerCombatDropTanks(true, 6457f, isInActiveMissileEvasion: true),
        "Buddy tanker in active missile evasion may jettison drop tanks to survive.");
    Expect(!AiSupportSelfDefenseMath.ShouldBlockTankerCombatDropTanks(true, 10f, isInActiveMissileEvasion: false),
        "Empty tanker drop tanks not blocked.");
    Expect(AiSupportSelfDefenseMath.ClampSupportPursuitTelegraph(true, false, 4) == 3,
        "Self-Defense Only clamps afterburner telegraph 4 to Mil (3).");
    Expect(AiSupportSelfDefenseMath.ClampSupportPursuitTelegraph(true, false, 5) == 3,
        "Self-Defense Only clamps afterburner telegraph 5 to Mil (3).");
    Expect(AiSupportSelfDefenseMath.ClampSupportPursuitTelegraph(true, true, 5) == 5,
        "Active missile evasion keeps afterburner telegraph 5.");
    Expect(AiSupportSelfDefenseMath.ClampSupportPursuitTelegraph(false, false, 4) == 4,
        "Non-self-defense fighter keeps telegraph 4.");

    float dragPure = AiSupportSelfDefenseMath.ComputeRetrogradeDragHeadingDeg(270f, 0f, false);
    Expect(MathF.Abs(dragPure - 90f) < 0.01f, $"Away from 270 should be 90, got {dragPure}.");
    float dragBlended = AiSupportSelfDefenseMath.ComputeRetrogradeDragHeadingDeg(270f, 140f, true);
    Expect(MathF.Abs(dragBlended - 125f) < 0.01f, $"Drag blended toward aft anchor 140 caps at +35 -> 125, got {dragBlended}.");
    float dragIgnoreForwardAnchor = AiSupportSelfDefenseMath.ComputeRetrogradeDragHeadingDeg(270f, 280f, true);
    Expect(MathF.Abs(dragIgnoreForwardAnchor - 90f) < 0.01f, $"Forward-hemisphere anchor must never steer toward threat, got {dragIgnoreForwardAnchor}.");

    // 9. INI WeaponStatus preservation
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(false, false, false, null, true, "Hold") == IniWeaponStatusKind.Hold,
        "Explicit AI WeaponStatus=Hold preserved.");
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(false, false, false, null, true, "Tight") == IniWeaponStatusKind.Tight,
        "Explicit AI WeaponStatus=Tight preserved.");
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(false, false, false, null, true, "Free") == IniWeaponStatusKind.Free,
        "Explicit AI WeaponStatus=Free preserved.");
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(false, false, false, null, false, null) == IniWeaponStatusKind.Unspecified,
        "Missing WeaponStatus leaves vanilla AI Free default untouched.");
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(false, true, false, null, true, "Hold") == IniWeaponStatusKind.Unspecified,
        "OverrideWeaponStatus takes precedence untouched.");
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(true, false, false, null, true, "Hold") == IniWeaponStatusKind.Unspecified,
        "Player taskforce untouched.");
    Expect(AiSupportSelfDefenseMath.ResolveAiIniWeaponStatus(false, false, true, "Tight", true, "Free") == IniWeaponStatusKind.Tight,
        "Debug.EnemyWeaponStatus overrides unit key when present.");

    // 10. NaN / Infinity bounds & 100k zero-GC benchmark
    var nanAir = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
        false, false, false, true, true, false, false, float.NaN, float.PositiveInfinity, float.NaN, float.NaN);
    Expect(!nanAir.AllowEngage, "NaN range blocked safely.");
    var nanSead = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
        true, true, true, true, true, float.NaN, float.NaN, float.NaN, float.NaN);
    Expect(!nanSead.AllowEngage, "NaN SEAD inputs blocked safely.");

    int RunSelfDefenseBatch()
    {
        int acc = 0;
        for (int i = 0; i < 100_000; i++)
        {
            var d1 = AiSupportSelfDefenseMath.EvaluateAirTargetEligibility(
                false, false, false, true, (i & 1) == 0, (i & 1) != 0, (i & 7) == 0,
                25f, 500f, 20f, 108f);
            var d2 = AiSupportSelfDefenseMath.EvaluateReactiveSeadArmEligibility(
                true, true, true, (i & 3) == 0, true, 75f, 100f, 55f);
            if (d1.AllowEngage) acc++;
            if (d2.AllowEngage) acc++;
            acc += AiSupportSelfDefenseMath.ClampSupportPursuitTelegraph(true, false, 4);
        }
        return acc;
    }
    RunSelfDefenseBatch();
    long beforeAlloc = GC.GetAllocatedBytesForCurrentThread();
    int sink = RunSelfDefenseBatch();
    long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeAlloc;
    Expect(sink > 0 && allocBytes == 0, $"AiSupportSelfDefenseMath allocated {allocBytes} bytes.");
    Console.WriteLine($"PASS: AiSupportSelfDefenseMath SROE, tanker/EW, INI status, drag & 100k zero-GC ({allocBytes} bytes)");
}

static void Expect(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

internal sealed record GameDefinition(string Id);
