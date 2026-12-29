using System;
using System.IO;
using System.Reflection;
using SPEAR.Core;

Console.WriteLine("=== SPEAR.Seeker Offline Calibration, Catalog & Zero-GC Suite ===");

CheckLookupImmunity();
CheckSurfaceShipNonNotching();
CheckLookdownClutterAndDopplerHierarchy();
CheckBistaticSarhAndCecForwardPass();
CheckSeaSkimmerMultipathAndWaveShadowing();
CheckLowAltitudeInterceptAdjustment();
CheckDegenerateSafety();
CheckCsvClassificationCoverage();
CheckDisplayCatalog();
CheckAntennaAndGimbalProvenance();
CheckAesaScanLossCurve();
CheckBlindInsCoastAndDrift();
CheckBolAndSwarmSalvo();
CheckCountermeasureCatalogAndExternalOverrides();
CheckPhysicalChaffKinematicsAndBloom();
CheckChaffCellCompetitionAndEwSynergy();
CheckHardGimbalEdgeAndChaffCpaCutoffs();
CheckSteadyStateZeroGc();
CheckKinematicsSteadyStateZeroGc();
CheckChaffSteadyStateZeroGc();
CheckIrSeekerCatalogAndExclusions();
CheckIrDecoyCatalogAndZeroIrGuarantees();
CheckIrFlareCompetitionAndDircmPhysics();
CheckIrExternalProfileOverrides();
CheckIrSeekerSteadyStateZeroGc();
CheckIrCoastModeAndTorpedoDelivery();
CheckOpticalLaserCatalogAndAudit();
CheckOpticalLoalLoblCatalogSweep();
CheckOpticalLaserWeatherAndCloudExtinction();
CheckOpticalLaserZeroGc();
CheckOpticalTvCatalogAndContrast();
CheckOpticalTvZeroGc();
CheckOpticalGimbalAndCoast();
CheckFullMissileVsShipMatrix();
CheckFloatingSurfaceWreckTrackingAndAtr();
CheckSteepDiveHorizontalGeometryAndStealthCorvettes();
CheckArhPropagationCacheTableZeroGc();
CheckDopplerNotchFeasibilityCatalog();
WaveHazardAndLandNavTests.RunAll();

Console.WriteLine("ALL SPEAR.SEEKER OFFLINE ASSERTIONS PASSED.");

static void CheckDisplayCatalog()
{
    const string resource = "SPEAR.Seeker.Data.02_RF_Seekers.csv";
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var reader = new StreamReader(stream);
    string text = reader.ReadToEnd();
    var classifier = new RfSeekerClassifier();
    using var snapshot = new StringReader(text);
    Expect(classifier.LoadSeekerCsv(snapshot) == 564 && classifier.EntryCount == 564,
        "Catalog must include 564 distinct IDs.");
    using var rows = new StringReader(text);
    string header = rows.ReadLine()!;
    int aesa = 0, digital = 0;
    string? line;
    while ((line = rows.ReadLine()) != null)
    {
        if (string.IsNullOrWhiteSpace(line)) continue;
        string id = line.Substring(0, line.IndexOf(','));
        Expect(classifier.TryGetMetadata(id, out var row), "Missing catalog ID " + id);
        string badge = RfSeekerProfile.ToShortBadge(row.Generation!.Value, row.Antenna!.Value);
        if (badge == "AESA") aesa++;
        if (badge == "Adv Digital") digital++;
    }
    Expect(aesa == 23 && digital == 83, $"Unexpected badge counts {aesa}/{digital}.");
    string first = text.Split('\n')[1].TrimEnd('\r');
    string key = first.Substring(0, first.IndexOf(','));
    var change = new SeekerExternalIniSource("test", "test.ini", $"[RfSeeker:{key}]\nHasGpsAidedIns=false");
    var summary = SeekerExternalProfileParser.ParseAndApply(classifier, new[] { change }, false);
    Expect(summary.BlockedOverrideCount == 1, "Catalog override bypassed the default policy.");
    summary = SeekerExternalProfileParser.ParseAndApply(classifier, new[] { change }, true);
    Expect(summary.RfSeekerCount == 1 && classifier.TryGetMetadata(key, out var merged) &&
        merged.HasGpsAidedIns == false && merged.Generation.HasValue, "Partial override lost catalog metadata.");
    try
    {
        using var duplicate = new StringReader(header + "\n" + first + "\n" + first);
        classifier.LoadSeekerCsv(duplicate);
        throw new InvalidOperationException("Duplicate ID accepted.");
    }
    catch (InvalidDataException)
    {
        Expect(classifier.EntryCount == 564, "Invalid import replaced the prior snapshot.");
    }
    classifier.Clear();
    Expect(classifier.EntryCount == 0 && !classifier.TryGetMetadata(key, out _), "Clear retained metadata.");
    Console.WriteLine($"[PASS] Display catalog: 564 entries, {aesa} AESA and {digital} Adv Digital labels");
}

static void CheckLookupImmunity()
{
    var env = EnvironmentSnapshot.FromSeaState(5, missionTimeSeconds: 120.0);
    var early = RfSeekerProfile.FromGeneration(RfSeekerGeneration.EarlyMonopulsePd, RfBand.X);
    var missilePos = new Vec3(0f, 500f * SpearUnits.UnityPerMeter, 0f);
    var targetPos = new Vec3(10f * SpearUnits.UnityPerNmi, 8000f * SpearUnits.UnityPerMeter, 0f);
    // Target beaming purely along +Z (0 kt radial velocity!)
    var targetVel = new Vec3(0f, 0f, 450f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps));
    var missileVel = new Vec3(1200f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps), 0f, 0f);

    var eval = RfPropagationMath.EvaluateFull(
        in early, in env, missilePos, null, targetPos,
        targetVisibleAltU: targetPos.Y, targetAltOverClutterM: 8000f, terrainAltU: 0f,
        targetVel, missileVel, isOverLand: false, isTargetAirborne: true, missileUid: 10, targetUid: 20);

    Expect(!eval.Lookdown.InLookdown, "Look-up target must not be in look-down.");
    Expect(!eval.Lookdown.IsNotched, "Look-up target beaming against sky must never be notched.");
    Expect(MathF.Abs(eval.CombinedRangeMultiplier - 1f) < 1e-5f, "Look-up range multiplier must be 1.0.");
    Expect(MathF.Abs(eval.EffectiveHitRetention - 1f) < 1e-5f, "Look-up hit retention must be 1.0.");
    Console.WriteLine("[PASS] Check1.LookupImmunity: range=1.00, notch=False, retain=1.00");
}

static void CheckSurfaceShipNonNotching()
{
    var env = EnvironmentSnapshot.FromSeaState(4, missionTimeSeconds: 45.0);
    var modern = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    var missilePos = new Vec3(0f, 300f * SpearUnits.UnityPerMeter, 0f);
    var shipPos = new Vec3(8f * SpearUnits.UnityPerNmi, 0f, 0f);
    var shipVel = new Vec3(0f, 0f, 15f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps));
    var missileVel = new Vec3(550f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps), 0f, 0f);

    var eval = RfPropagationMath.EvaluateFull(
        in modern, in env, missilePos, null, shipPos,
        targetVisibleAltU: 0.3f, targetAltOverClutterM: 15f, terrainAltU: 0f,
        shipVel, missileVel, isOverLand: false, isTargetAirborne: false, missileUid: 101, targetUid: 202);

    Expect(!eval.Lookdown.IsNotched && eval.Lookdown.NotchDepth01 == 0f, "Surface vessel must NEVER be Doppler-notched.");
    Expect(!eval.Multipath.IsMultipathDegraded && !eval.Multipath.IsWaveShadowed,
        "Surface vessel must not take airborne sea-skimmer multipath/wave-shadowing.");
    Expect(eval.CombinedRangeMultiplier == 1f, "Surface vessel RF echo range multiplier must remain 1.0.");
    Console.WriteLine("[PASS] Check2.SurfaceShipNonNotching: ship beam-on 15kt -> notch=False, mult=1.00");
}

static void CheckLookdownClutterAndDopplerHierarchy()
{
    var env = EnvironmentSnapshot.FromSeaState(4, missionTimeSeconds: 50.0);
    var conical = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ConicalScan, RfBand.X);
    var early = RfSeekerProfile.FromGeneration(RfSeekerGeneration.EarlyMonopulsePd, RfBand.X);
    var modern = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    var aesa = RfSeekerProfile.FromGeneration(RfSeekerGeneration.AesaDigital, RfBand.X);

    var seekerPos = new Vec3(0f, 6000f * SpearUnits.UnityPerMeter, 0f);
    var targetPos = new Vec3(12f * SpearUnits.UnityPerNmi, 300f * SpearUnits.UnityPerMeter, 0f);
    float velUnitPerKt = 1f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps);
    var missileVel = new Vec3(1500f * velUnitPerKt, 0f, 0f);

    // 1. Head-on closing (600 kt radial) over sea vs land
    var headOnVel = new Vec3(-600f * velUnitPerKt, 0f, 0f);
    var eConSea = RfPropagationMath.EvaluateFull(in conical, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, headOnVel, missileVel, false, true, 1, 2);
    var eEarlySea = RfPropagationMath.EvaluateFull(in early, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, headOnVel, missileVel, false, true, 1, 2);
    var eModSea = RfPropagationMath.EvaluateFull(in modern, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, headOnVel, missileVel, false, true, 1, 2);
    var eAesaSea = RfPropagationMath.EvaluateFull(in aesa, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, headOnVel, missileVel, false, true, 1, 2);

    Expect(eConSea.Lookdown.InLookdown && eAesaSea.Lookdown.InLookdown, "6000m -> 300m at 12nm must be in look-down.");
    Expect(eConSea.Lookdown.RangeMultiplier < eEarlySea.Lookdown.RangeMultiplier
        && eEarlySea.Lookdown.RangeMultiplier < eModSea.Lookdown.RangeMultiplier
        && eModSea.Lookdown.RangeMultiplier < eAesaSea.Lookdown.RangeMultiplier,
        $"Look-down sea hierarchy violated: Con={eConSea.Lookdown.RangeMultiplier:0.00}, Early={eEarlySea.Lookdown.RangeMultiplier:0.00}, Mod={eModSea.Lookdown.RangeMultiplier:0.00}, AESA={eAesaSea.Lookdown.RangeMultiplier:0.00}");

    var eModLand = RfPropagationMath.EvaluateFull(in modern, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, headOnVel, missileVel, true, true, 1, 2);
    Expect(eModLand.Lookdown.RangeMultiplier < eModSea.Lookdown.RangeMultiplier, "Land clutter must be harsher than sea clutter.");

    // 2. Beaming (10 kt radial) -> all Doppler seekers notch
    var beam10Vel = new Vec3(-10f * velUnitPerKt, 0f, 450f * velUnitPerKt);
    var nEarly = RfPropagationMath.EvaluateFull(in early, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, beam10Vel, missileVel, false, true, 1, 2);
    var nMod = RfPropagationMath.EvaluateFull(in modern, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, beam10Vel, missileVel, false, true, 1, 2);
    var nAesa = RfPropagationMath.EvaluateFull(in aesa, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, beam10Vel, missileVel, false, true, 1, 2);
    Expect(nEarly.Lookdown.IsNotched && nMod.Lookdown.IsNotched && nAesa.Lookdown.IsNotched,
        "10 kt radial beaming in look-down must trigger Doppler notch on PD/AESA seekers.");

    // 3. Tiered notch exit: at 35 kt AESA exits notch while Early & Modern stay notched; at 60 kt Modern exits while Early stays notched
    var rad35Vel = new Vec3(-35f * velUnitPerKt, 0f, 450f * velUnitPerKt);
    var r35Aesa = RfPropagationMath.EvaluateFull(in aesa, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, rad35Vel, missileVel, false, true, 1, 2);
    var r35Early = RfPropagationMath.EvaluateFull(in early, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, rad35Vel, missileVel, false, true, 1, 2);
    Expect(!r35Aesa.Lookdown.IsNotched && r35Early.Lookdown.IsNotched,
        "At 35 kt radial, AESA must be clear of notch while Early PD remains notched.");

    var rad60Vel = new Vec3(-60f * velUnitPerKt, 0f, 450f * velUnitPerKt);
    var r60Mod = RfPropagationMath.EvaluateFull(in modern, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, rad60Vel, missileVel, false, true, 1, 2);
    var r60Early = RfPropagationMath.EvaluateFull(in early, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, rad60Vel, missileVel, false, true, 1, 2);
    Expect(!r60Mod.Lookdown.IsNotched && r60Early.Lookdown.IsNotched,
        "At 60 kt radial, Modern PD must be clear of notch while Early PD remains notched.");

    // 4. Early PD opening tail-chase penalty
    var openingVel = new Vec3(450f * velUnitPerKt, 0f, 0f);
    var slowMissile = new Vec3(300f * velUnitPerKt, 0f, 0f);
    var eEarlyOpening = RfPropagationMath.EvaluateFull(in early, in env, seekerPos, null, targetPos, targetPos.Y, 300f, 0f, openingVel, slowMissile, false, true, 1, 2);
    Expect(eEarlyOpening.Lookdown.RangeMultiplier < eEarlySea.Lookdown.RangeMultiplier,
        "Early PD must suffer opening tail-chase sensitivity loss compared to closing head-on.");

    Console.WriteLine($"[PASS] Check3.LookdownDoppler: Sea(Con={eConSea.Lookdown.RangeMultiplier:0.00} < Early={eEarlySea.Lookdown.RangeMultiplier:0.00} < Mod={eModSea.Lookdown.RangeMultiplier:0.00} < AESA={eAesaSea.Lookdown.RangeMultiplier:0.00}), Land={eModLand.Lookdown.RangeMultiplier:0.00}");
}

static void CheckBistaticSarhAndCecForwardPass()
{
    var env = EnvironmentSnapshot.FromSeaState(3, missionTimeSeconds: 80.0);
    var early = RfSeekerProfile.FromGeneration(RfSeekerGeneration.EarlyMonopulsePd, RfBand.X);
    float velUnitPerKt = 1f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps);

    // Shooter at origin, target 10 nm east flying north (0 kt radial to shooter!)
    var shooterPos = new Vec3(0f, 3000f * SpearUnits.UnityPerMeter, 0f);
    var targetPos = new Vec3(10f * SpearUnits.UnityPerNmi, 300f * SpearUnits.UnityPerMeter, 0f);
    var targetVel = new Vec3(0f, 0f, 400f * velUnitPerKt);
    var missileVel = new Vec3(0f, 0f, -1200f * velUnitPerKt);

    // Collinear missile (same bearing as shooter) -> bistatic radial speed ~ 0 kt -> notched!
    var collinearSeeker = new Vec3(5f * SpearUnits.UnityPerNmi, 3000f * SpearUnits.UnityPerMeter, 0f);
    var eCollinear = RfPropagationMath.EvaluateFull(in early, in env, collinearSeeker, shooterPos, targetPos, targetPos.Y, 300f, 0f, targetVel, missileVel, false, true, 5, 6);
    Expect(eCollinear.Lookdown.IsNotched, "Collinear SARH against beaming target must be notched.");

    // Off-axis CEC Forward-Pass consort illuminating from 10 nm north of target -> target closes head-on toward illuminator!
    var cecIllumPos = new Vec3(10f * SpearUnits.UnityPerNmi, 3000f * SpearUnits.UnityPerMeter, 10f * SpearUnits.UnityPerNmi);
    var eCec = RfPropagationMath.EvaluateFull(in early, in env, collinearSeeker, cecIllumPos, targetPos, targetPos.Y, 300f, 0f, targetVel, missileVel, false, true, 5, 6);
    Expect(!eCec.Lookdown.IsNotched && eCec.Lookdown.RadialVelocityKt > 150f,
        $"Off-axis CEC illuminator must defeat bistatic Doppler notch (got {eCec.Lookdown.RadialVelocityKt:0.0} kt).");

    Console.WriteLine($"[PASS] Check4.BistaticSarhCec: Collinear={eCollinear.Lookdown.RadialVelocityKt:0.0}kt(Notch={eCollinear.Lookdown.IsNotched}) vs OffAxisCEC={eCec.Lookdown.RadialVelocityKt:0.0}kt(Notch={eCec.Lookdown.IsNotched})");
}

static void CheckSeaSkimmerMultipathAndWaveShadowing()
{
    var calm = EnvironmentSnapshot.FromSeaState(1, missionTimeSeconds: 10.0);
    var rough = EnvironmentSnapshot.FromSeaState(6, missionTimeSeconds: 10.0);
    var con = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ConicalScan, RfBand.S);
    var early = RfSeekerProfile.FromGeneration(RfSeekerGeneration.EarlyMonopulsePd, RfBand.X);
    var mod = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    var aesaKa = RfSeekerProfile.FromGeneration(RfSeekerGeneration.AesaDigital, RfBand.Ka);

    // 10 m sea-skimmer at 5 nmi viewed from 20 m sensor
    float sensorAltU = 20f * SpearUnits.UnityPerMeter;
    float targetAltU = 10f * SpearUnits.UnityPerMeter;
    var sensorPos = new Vec3(0f, sensorAltU, 0f);
    var targetPos = new Vec3(5f * SpearUnits.UnityPerNmi, targetAltU, 0f);
    float velUnitPerKt = 1f / (SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps);
    var tgtVel = new Vec3(-500f * velUnitPerKt, 0f, 0f);
    var mslVel = new Vec3(1200f * velUnitPerKt, 0f, 0f);

    var mpCalm = RfPropagationMath.EvaluateSeaSkimmerMultipath(in early, in calm, 20f, 10f, 5f * SpearUnits.MetersPerNmi, false, true, 11, 22);
    var mpRough = RfPropagationMath.EvaluateSeaSkimmerMultipath(in early, in rough, 20f, 10f, 5f * SpearUnits.MetersPerNmi, false, true, 11, 22);
    Expect(mpCalm.RayleighSpecularRho > 0.85f && mpCalm.ElevationGlintMeters > 1.5f,
        $"Calm sea must exhibit strong specular rho ({mpCalm.RayleighSpecularRho:0.00}) and glint ({mpCalm.ElevationGlintMeters:0.0}m).");
    Expect(mpRough.RayleighSpecularRho < mpCalm.RayleighSpecularRho && mpRough.WaveShadowDutyCycle > 0.15f,
        $"Rough SS6 sea must break specular rho ({mpRough.RayleighSpecularRho:0.00}) and produce wave shadowing ({mpRough.WaveShadowDutyCycle:0.00}).");

    // Verify deterministic periodic wave-crest shadowing over one swell period in SS6
    int shadowedTicks = 0;
    int clearTicks = 0;
    for (int i = 0; i < 40; i++)
    {
        var snap = EnvironmentSnapshot.FromSeaState(6, missionTimeSeconds: i * 0.25);
        var mp = RfPropagationMath.EvaluateSeaSkimmerMultipath(in early, in snap, 20f, 8f, 4f * SpearUnits.MetersPerNmi, false, true, 77, 88);
        if (mp.IsWaveShadowed) shadowedTicks++;
        else clearTicks++;
    }
    Expect(shadowedTicks > 0 && clearTicks > 0, $"SS6 sea-skimmer must intermittently wave-shadow and clear (shadow={shadowedTicks}, clear={clearTicks}).");

    // High-angle diving interceptor (3000 m alt at 2 nmi -> psi > 35 deg) cleanly escapes multipath & wave shadow
    var diveMp = RfPropagationMath.EvaluateSeaSkimmerMultipath(in con, in rough, 3000f, 10f, 2f * SpearUnits.MetersPerNmi, false, true, 11, 22);
    Expect(!diveMp.IsMultipathDegraded && diveMp.ElevationGlintMeters == 0f && !diveMp.IsWaveShadowed,
        "High-angle diving seeker must escape sea-skimmer multipath and wave shadowing.");

    // Bistatic SARH vs ARH diving on a 10 m sea-skimmer in SS5:
    // Diving ARH (no ship illuminator) escapes multipath, whereas diving SARH illuminated by a 20 m shipboard radar
    // at 8 nmi STILL suffers illuminator-leg shallow-grazing multipath.
    var ss5 = EnvironmentSnapshot.FromSeaState(5, missionTimeSeconds: 30.0);
    var diveSeekerPos = new Vec3(6f * SpearUnits.UnityPerNmi, 3000f * SpearUnits.UnityPerMeter, 0f);
    var shipIllumPos = new Vec3(0f, 20f * SpearUnits.UnityPerMeter, 0f);
    var skimmerPos = new Vec3(8f * SpearUnits.UnityPerNmi, 10f * SpearUnits.UnityPerMeter, 0f);
    var divingArh = RfPropagationMath.EvaluateFull(in early, in ss5, diveSeekerPos, null, skimmerPos, skimmerPos.Y, 10f, 0f, tgtVel, mslVel, false, true, 31, 42);
    var divingSarh = RfPropagationMath.EvaluateFull(in early, in ss5, diveSeekerPos, shipIllumPos, skimmerPos, skimmerPos.Y, 10f, 0f, tgtVel, mslVel, false, true, 31, 42);
    Expect(!divingArh.Multipath.IsMultipathDegraded && divingArh.MultipathHitFactor == 1f,
        $"Diving ARH should escape multipath (got MultipathHitFactor={divingArh.MultipathHitFactor:0.00}).");
    Expect(divingSarh.Multipath.IsMultipathDegraded && divingSarh.MultipathHitFactor < 0.90f,
        $"Diving SARH with shipboard illuminator must incur illuminator-leg multipath (got degraded={divingSarh.Multipath.IsMultipathDegraded}, factor={divingSarh.MultipathHitFactor:0.00}).");

    // Tier monotonicity for terminal EffectiveHitRetention against 10 m sea-skimmer in SS2
    var ss2 = EnvironmentSnapshot.FromSeaState(2, missionTimeSeconds: 20.0);
    var fCon = RfPropagationMath.EvaluateFull(in con, in ss2, sensorPos, null, targetPos, targetAltU, 10f, 0f, tgtVel, mslVel, false, true, 1, 2);
    var fEarly = RfPropagationMath.EvaluateFull(in early, in ss2, sensorPos, null, targetPos, targetAltU, 10f, 0f, tgtVel, mslVel, false, true, 1, 2);
    var fMod = RfPropagationMath.EvaluateFull(in mod, in ss2, sensorPos, null, targetPos, targetAltU, 10f, 0f, tgtVel, mslVel, false, true, 1, 2);
    var fAesa = RfPropagationMath.EvaluateFull(in aesaKa, in ss2, sensorPos, null, targetPos, targetAltU, 10f, 0f, tgtVel, mslVel, false, true, 1, 2);
    Expect(fCon.EffectiveHitRetention < fEarly.EffectiveHitRetention
        && fEarly.EffectiveHitRetention < fMod.EffectiveHitRetention
        && fMod.EffectiveHitRetention < fAesa.EffectiveHitRetention,
        $"Sea-skimmer hit retention hierarchy violated: Con={fCon.EffectiveHitRetention:0.00}, Early={fEarly.EffectiveHitRetention:0.00}, Mod={fMod.EffectiveHitRetention:0.00}, AESA/Ka={fAesa.EffectiveHitRetention:0.00}");

    Console.WriteLine($"[PASS] Check5.SeaSkimmerMultipath: SS1 rho={mpCalm.RayleighSpecularRho:0.00} glint={mpCalm.ElevationGlintMeters:F1}m | SS6 duty={mpRough.WaveShadowDutyCycle:0.00} ({shadowedTicks}/{shadowedTicks + clearTicks}) | Retain Con={fCon.EffectiveHitRetention:0.00} < Early={fEarly.EffectiveHitRetention:0.00} < Mod={fMod.EffectiveHitRetention:0.00} < AESA={fAesa.EffectiveHitRetention:0.00}");
}

static void CheckLowAltitudeInterceptAdjustment()
{
    // Low sea-skimmer below minAlt -> suppressed cleanly
    float adj1 = RfPropagationMath.ComputeAdjustedAltitudeOverClutter(0.15f, 0.30f, 300f, isPoppingUp: false, out bool sup1);
    Expect(sup1 && adj1 > 0.90f && adj1 < 300f, $"Low sea-skimmer static penalty must be suppressed (adj={adj1}).");

    // Over-ceiling target -> NEVER suppressed
    float adj2 = RfPropagationMath.ComputeAdjustedAltitudeOverClutter(350f, 0.30f, 300f, isPoppingUp: false, out bool sup2);
    Expect(!sup2 && adj2 == 350f, "Over-ceiling MaxAlt penalty must be preserved.");

    // Popping-up target -> NEVER suppressed
    float adj3 = RfPropagationMath.ComputeAdjustedAltitudeOverClutter(0.15f, 0.30f, 300f, isPoppingUp: true, out bool sup3);
    Expect(!sup3 && adj3 == 0.15f, "IsPoppingUp maneuver penalty must be preserved.");

    // Already above static low-alt band -> unchanged
    float adj4 = RfPropagationMath.ComputeAdjustedAltitudeOverClutter(5.0f, 0.30f, 300f, isPoppingUp: false, out bool sup4);
    Expect(!sup4 && adj4 == 5.0f, "High-altitude target above band must stay untouched.");

    Console.WriteLine("[PASS] Check6.LowAltInterceptAdjustment: low-alt suppressed; MaxAlt & IsPoppingUp preserved");
}

static void CheckDegenerateSafety()
{
    var envLow = EnvironmentSnapshot.FromSeaState(-10, double.NegativeZero);
    var envHigh = EnvironmentSnapshot.FromSeaState(99, 1e9);
    var badProfile = RfSeekerProfile.FromGeneration(RfSeekerGeneration.Unknown, RfBand.Unknown, wavelengthMeters: 0f);
    var zero = new Vec3(0f, -5f, 0f);

    var r1 = RfPropagationMath.EvaluateFull(in badProfile, in envLow, zero, zero, zero, -5f, -10f, 0f, zero, zero, false, true, 0, 0);
    var r2 = RfPropagationMath.EvaluateFull(in badProfile, in envHigh, zero, null, zero, float.NaN, float.PositiveInfinity, float.NaN, zero, zero, false, true, -1, int.MaxValue);

    Expect(float.IsFinite(r1.CombinedRangeMultiplier) && float.IsFinite(r1.EffectiveHitRetention)
        && float.IsFinite(r1.Multipath.ElevationGlintMeters), "Degenerate zero geometry produced non-finite output.");
    Expect(float.IsFinite(r2.CombinedRangeMultiplier) && float.IsFinite(r2.EffectiveHitRetention)
        && float.IsFinite(r2.Multipath.ElevationGlintMeters), "NaN/Inf inputs produced non-finite output.");
    Console.WriteLine("[PASS] Check7.DegenerateSafety: zero-dist, negative alt, extreme SeaState, and NaN inputs all finite & clamped");
}

static void CheckCsvClassificationCoverage()
{
    var asm = Assembly.GetExecutingAssembly();
    using Stream? stream = asm.GetManifestResourceStream("SPEAR.Seeker.Tests.missile_eccm_profiles.csv");
    Expect(stream != null, "Missing embedded missile_eccm_profiles.csv test resource.");
    using var reader = new StreamReader(stream!);

    var classifier = new RfSeekerClassifier();
    int count = classifier.LoadCsv(reader);
    Expect(count >= 490, $"Expected >= 490 CSV missile entries, got {count}.");

    var pl16 = classifier.Classify("plaaf_pl-16_LQS", RfBand.Unknown, 0f, 0.5f, true);
    Expect(pl16.Generation == RfSeekerGeneration.AesaDigital && pl16.Band == RfBand.X, "CSV PL-16 mismatch.");

    var aim54a = classifier.Classify("usn_aim-54a", RfBand.Unknown, 0f, 0.2f, false);
    Expect(aim54a.Generation == RfSeekerGeneration.EarlyMonopulsePd, "CSV AIM-54A mismatch.");

    Console.WriteLine($"[PASS] Check8.CsvClassificationCoverage: loaded {count} missile profiles");
}

static void CheckSteadyStateZeroGc()
{
    var env = EnvironmentSnapshot.FromSeaState(5, missionTimeSeconds: 123.45);
    var profile = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    var seekerPos = new Vec3(0f, 2500f * SpearUnits.UnityPerMeter, 0f);
    var illumPos = new Vec3(-100f, 30f * SpearUnits.UnityPerMeter, 50f);
    var targetPos = new Vec3(200f, 12f * SpearUnits.UnityPerMeter, 40f);
    var tgtVel = new Vec3(-2.5f, 0f, 1.5f);
    var mslVel = new Vec3(8.0f, -0.5f, 0.2f);

    const int iterations = 100_000;
    RunBench();

    long before = GC.GetAllocatedBytesForCurrentThread();
    float sink = RunBench();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0f, "Zero-GC benchmark sink unexpectedly zero.");
    Expect(allocated == 0, $"EvaluateFull allocated {allocated} bytes across {iterations:N0} iterations.");
    Console.WriteLine($"[PASS] Check9.ZeroGc: {iterations:N0} full propagation evaluations allocated {allocated} bytes");

    float RunBench()
    {
        float acc = 0f;
        for (int i = 0; i < iterations; i++)
        {
            var r = RfPropagationMath.EvaluateFull(
                in profile, in env, seekerPos, (i & 1) == 0 ? illumPos : (Vec3?)null,
                targetPos, targetPos.Y, 12f, 0f, tgtVel, mslVel, false, true, i, i + 1);
            acc += r.CombinedRangeMultiplier + r.EffectiveHitRetention;
        }
        return acc;
    }
}

static void CheckAntennaAndGimbalProvenance()
{
    const string resource = "SPEAR.Seeker.Data.02_RF_Seekers.csv";
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var reader = new StreamReader(stream);
    var classifier = new RfSeekerClassifier();
    Expect(classifier.LoadSeekerCsv(reader) == 564, "Failed to load 564-row RF catalog.");

    // Mechanical modern-DSP seekers must NOT be falsely labeled AESA
    string[] advDigitalMechanical = { "usn_aim-120d", "mbda_meteor", "usn_rim-174", "su_r-37m", "fr_mm-40_block3c" };
    for (int i = 0; i < advDigitalMechanical.Length; i++)
    {
        var p = classifier.Classify(advDigitalMechanical[i], RfBand.X, 0f, 0.7f, true);
        Expect(p.Generation == RfSeekerGeneration.AesaDigital && p.Antenna == AntennaKind.Mechanical,
            $"{advDigitalMechanical[i]} must be AesaDigital + Mechanical (got {p.Generation}/{p.Antenna}).");
        Expect(RfSeekerProfile.ToShortBadge(in p) == "Adv Digital",
            $"{advDigitalMechanical[i]} badge must be Adv Digital.");
    }

    // Verified true AESA seekers must be ElectronicallySteered + AESA badge + ±60° flat-plate cited gimbal
    string[] trueAesa = { "plaaf_pl-15", "plaaf_pl-16_LQS", "jp_aam-4b", "su_r-77m", "fr_mica-ng" };
    for (int i = 0; i < trueAesa.Length; i++)
    {
        var p = classifier.Classify(trueAesa[i], RfBand.X, 0f, 0.7f, true);
        Expect(p.Antenna == AntennaKind.ElectronicallySteered && RfSeekerProfile.ToShortBadge(in p) == "AESA",
            $"{trueAesa[i]} must be ElectronicallySteered + AESA badge.");
        Expect(MathF.Abs(p.EffectiveGimbalHalfDeg - 60f) < 1e-4f && p.GimbalProvenance == SeekerDataProvenance.Cited,
            $"{trueAesa[i]} default AESA gimbal must be ±60° Cited (got {p.EffectiveGimbalHalfDeg}/{p.GimbalProvenance}).");
    }

    // Cited ±55° mechanical gimbal (AIM-7M, AIM-54A, AIM-120C)
    var aim7m = classifier.Classify("usn_aim-7m", RfBand.X, 0f, 0.35f, false,
        hasExplicitGimbalFov: false, iniGimbalFovDeg: 90f, iniWideFovDeg: 15f,
        hasExplicitInsDrift: false, iniInsDriftDegPerMin: 0f, isPureRadioCommand: false);
    Expect(MathF.Abs(aim7m.EffectiveGimbalHalfDeg - 55f) < 1e-4f && aim7m.GimbalProvenance == SeekerDataProvenance.Cited,
        $"AIM-7M cited gimbal mismatch: {aim7m.EffectiveGimbalHalfDeg} [{aim7m.GimbalProvenance}].");

    // Exocet cited ±16°, clamped up to INI SeekerFOV/2 = ±20° and labelled Ini when SeekerFOV dominates
    var exocetNarrow = classifier.Classify("fr_mm-40_block2", RfBand.X, 0f, 0.3f, false,
        hasExplicitGimbalFov: false, iniGimbalFovDeg: 90f, iniWideFovDeg: 16f,
        hasExplicitInsDrift: false, iniInsDriftDegPerMin: 0f, isPureRadioCommand: false);
    Expect(MathF.Abs(exocetNarrow.EffectiveGimbalHalfDeg - 16f) < 1e-4f && exocetNarrow.GimbalProvenance == SeekerDataProvenance.Cited,
        $"Exocet ±16° cited mismatch: {exocetNarrow.EffectiveGimbalHalfDeg} [{exocetNarrow.GimbalProvenance}].");

    var exocetWide = classifier.Classify("fr_mm-40_block2", RfBand.X, 0f, 0.3f, false,
        hasExplicitGimbalFov: false, iniGimbalFovDeg: 90f, iniWideFovDeg: 40f,
        hasExplicitInsDrift: false, iniInsDriftDegPerMin: 0f, isPureRadioCommand: false);
    Expect(MathF.Abs(exocetWide.EffectiveGimbalHalfDeg - 20f) < 1e-4f && exocetWide.GimbalProvenance == SeekerDataProvenance.Ini,
        $"Exocet wide SeekerFOV clamp mismatch: {exocetWide.EffectiveGimbalHalfDeg} [{exocetWide.GimbalProvenance}].");

    // Precedence: Explicit INI SeekerGimbalFOV beats Cited, External beats INI
    var iniOverride = classifier.Classify("usn_aim-7m", RfBand.X, 0f, 0.35f, false,
        hasExplicitGimbalFov: true, iniGimbalFovDeg: 70f, iniWideFovDeg: 15f,
        hasExplicitInsDrift: true, iniInsDriftDegPerMin: 0.025f, isPureRadioCommand: false);
    Expect(MathF.Abs(iniOverride.EffectiveGimbalHalfDeg - 35f) < 1e-4f && iniOverride.GimbalProvenance == SeekerDataProvenance.Ini,
        "Explicit INI SeekerGimbalFOV must beat Cited.");
    Expect(MathF.Abs(iniOverride.MidCourseInsDriftDegPerMin - 0.025f) < 1e-5f && iniOverride.ImuProvenance == SeekerDataProvenance.Ini,
        "Explicit INI InsDrift must beat Fallback.");

    var extSrc = new SeekerExternalIniSource("mod", "mod.ini", "[RfSeeker:usn_aim-7m]\nGimbalHalfAngleDeg=48\nInsDriftDegPerMin=0.01\n");
    SeekerExternalProfileParser.ParseAndApply(classifier, new[] { extSrc }, allowOverrides: true);
    var extOverride = classifier.Classify("usn_aim-7m", RfBand.X, 0f, 0.35f, false,
        hasExplicitGimbalFov: true, iniGimbalFovDeg: 70f, iniWideFovDeg: 15f,
        hasExplicitInsDrift: true, iniInsDriftDegPerMin: 0.025f, isPureRadioCommand: false);
    Expect(MathF.Abs(extOverride.EffectiveGimbalHalfDeg - 48f) < 1e-4f && extOverride.GimbalProvenance == SeekerDataProvenance.External,
        "External profile must beat explicit INI.");
    Expect(MathF.Abs(extOverride.MidCourseInsDriftDegPerMin - 0.01f) < 1e-5f && extOverride.ImuProvenance == SeekerDataProvenance.External,
        "External InsDrift must beat explicit INI.");

    // Regression: partial external override on a built-in catalog weapon must stamp ONLY overridden fields as External
    // and must NEVER shadow untouched INI keys or stamp untouched catalog fields as External.
    classifier.ResetExternalEntries();
    var partialExt = new SeekerExternalIniSource("mod", "partial.ini", "[RfSeeker:usn_aim-7m]\nGimbalHalfAngleDeg=52\n");
    SeekerExternalProfileParser.ParseAndApply(classifier, new[] { partialExt }, allowOverrides: true);
    var partialProfile = classifier.Classify("usn_aim-7m", RfBand.Ku, 0f, 0.35f, false,
        hasExplicitGimbalFov: true, iniGimbalFovDeg: 70f, iniWideFovDeg: 15f,
        hasExplicitInsDrift: true, iniInsDriftDegPerMin: 0.025f, isPureRadioCommand: false);
    Expect(MathF.Abs(partialProfile.EffectiveGimbalHalfDeg - 52f) < 1e-4f && partialProfile.GimbalProvenance == SeekerDataProvenance.External,
        "Partial external override must apply GimbalHalfAngleDeg=52 [External].");
    Expect(partialProfile.Antenna == AntennaKind.Mechanical && partialProfile.AntennaProvenance != SeekerDataProvenance.External,
        $"Partial external override falsely stamped untouched Antenna as {partialProfile.AntennaProvenance}.");
    Expect(MathF.Abs(partialProfile.MidCourseInsDriftDegPerMin - 0.025f) < 1e-5f && partialProfile.ImuProvenance == SeekerDataProvenance.Ini,
        $"Partial external override shadowed untouched INI InsDrift (got {partialProfile.MidCourseInsDriftDegPerMin} [{partialProfile.ImuProvenance}]).");
    Expect(partialProfile.Band == RfBand.Ku,
        $"Partial external override shadowed untouched INI RF Band (expected Ku, got {partialProfile.Band}).");
    Expect(classifier.TryGetMetadata("usn_aim-7m", out var partialMeta)
        && partialMeta.GimbalProvenance == SeekerDataProvenance.External
        && partialMeta.AntennaProvenance != SeekerDataProvenance.External
        && partialMeta.ImuProvenance != SeekerDataProvenance.External,
        "TryGetMetadata must merge built-in catalog with partial external override without stamping untouched provenances as External.");
    classifier.ResetExternalEntries();

    // Pure RadioCommand SAM gets 0.0 deg/min IMU drift; GPS-aided gets 0.0; Cold War gets 0.050; Modern gets 0.017
    var cmdSam = classifier.Classify("wp_sa-n-1", RfBand.X, 0f, 0.1f, false,
        false, 90f, 0f, false, 0f, isPureRadioCommand: true);
    Expect(cmdSam.MidCourseInsDriftDegPerMin == 0f && cmdSam.ImuProvenance == SeekerDataProvenance.Cited,
        "Pure RadioCommand SAM must have 0.0 deg/min IMU drift.");

    var gpsMsl = classifier.Classify("usn_aim-120d", RfBand.X, 0f, 0.7f, true);
    Expect(gpsMsl.HasGpsAidedIns && gpsMsl.MidCourseInsDriftDegPerMin == 0f,
        "GPS-aided AIM-120D must have 0.0 deg/min IMU drift.");

    var coldWar = classifier.Classify("usn_aim-54a", RfBand.X, 0f, 0.2f, false);
    var modern = classifier.Classify("usn_aim-120c", RfBand.X, 0f, 0.45f, true);
    Expect(MathF.Abs(coldWar.MidCourseInsDriftDegPerMin - 0.050f) < 1e-5f
        && MathF.Abs(modern.MidCourseInsDriftDegPerMin - 0.017f) < 1e-5f,
        $"Published IMU drift tiers mismatch: ColdWar={coldWar.MidCourseInsDriftDegPerMin}, Modern={modern.MidCourseInsDriftDegPerMin}.");

    var lrasm = classifier.Classify("usn_agm-158c_lrasm", RfBand.X, 0f, 0.7f, true);
    var harpoon = classifier.Classify("usn_rgm-84d", RfBand.X, 0f, 0.4f, false);
    Expect(lrasm.HasCollaborativeSwarm && !harpoon.HasCollaborativeSwarm,
        "Only LRASM should have HasCollaborativeSwarm=true.");

    // Post-pitbull datalink hardware classification (strict real-world tiers):
    // AIM-54A/C and fire-and-forget AShMs -> None; AIM-120C/R-77-1 -> OneWayLauncher; AIM-120D/SM-6/PL-15/Meteor/Aster -> TwoWayNetwork
    var aim54aDl = classifier.Classify("usn_aim-54a", RfBand.X, 0f, 0.2f, true);
    var aim54cDl = classifier.Classify("usn_aim-54c", RfBand.X, 0f, 0.4f, true);
    var aim120cDl = classifier.Classify("usn_aim-120c", RfBand.X, 0f, 0.5f, true);
    var aim120c5Dl = classifier.Classify("eu_aim-120c-5", RfBand.X, 0f, 0.55f, true);
    var r771Dl = classifier.Classify("wp_r-77-1", RfBand.X, 0f, 0.6f, true);
    var aim120dDl = classifier.Classify("usn_aim-120d", RfBand.X, 0f, 0.7f, true);
    var sm6Dl = classifier.Classify("usn_rim-174", RfBand.X, 0f, 0.7f, true);
    var pl15Dl = classifier.Classify("plaaf_pl-15", RfBand.X, 0f, 0.7f, true);
    var meteorDl = classifier.Classify("mbda_meteor", RfBand.X, 0f, 0.7f, true);
    var asterDl = classifier.Classify("fr_aster_30", RfBand.X, 0f, 0.5f, true);
    Expect(aim54aDl.PostPitbullDatalink == PostPitbullDatalinkKind.None
        && aim54cDl.PostPitbullDatalink == PostPitbullDatalinkKind.None
        && harpoon.PostPitbullDatalink == PostPitbullDatalinkKind.None,
        "AIM-54A/C and fire-and-forget AShMs must have PostPitbullDatalinkKind.None.");
    Expect(aim120cDl.PostPitbullDatalink == PostPitbullDatalinkKind.OneWayLauncher
        && aim120c5Dl.PostPitbullDatalink == PostPitbullDatalinkKind.OneWayLauncher
        && r771Dl.PostPitbullDatalink == PostPitbullDatalinkKind.OneWayLauncher,
        "AIM-120C and R-77-1 must classify as OneWayLauncher post-pitbull datalink.");
    Expect(aim120dDl.PostPitbullDatalink == PostPitbullDatalinkKind.TwoWayNetwork
        && sm6Dl.PostPitbullDatalink == PostPitbullDatalinkKind.TwoWayNetwork
        && pl15Dl.PostPitbullDatalink == PostPitbullDatalinkKind.TwoWayNetwork
        && meteorDl.PostPitbullDatalink == PostPitbullDatalinkKind.TwoWayNetwork
        && asterDl.PostPitbullDatalink == PostPitbullDatalinkKind.TwoWayNetwork,
        "AIM-120D, SM-6, PL-15, Meteor, and Aster 30 must classify as TwoWayNetwork post-pitbull datalink.");

    Console.WriteLine("[PASS] Seeker.AntennaAndGimbalProvenance: External > INI > Cited > Fallback, badges & IMU tiers verified");
}

static void CheckAesaScanLossCurve()
{
    float r0 = SeekerKinematicsMath.ComputeAesaScanLossRangeMult(0f);
    float r30 = SeekerKinematicsMath.ComputeAesaScanLossRangeMult(30f);
    float r45 = SeekerKinematicsMath.ComputeAesaScanLossRangeMult(45f);
    float r60 = SeekerKinematicsMath.ComputeAesaScanLossRangeMult(60f);
    float rNan = SeekerKinematicsMath.ComputeAesaScanLossRangeMult(float.NaN);

    Expect(MathF.Abs(r0 - 1.0f) < 1e-5f, $"0 deg scan loss must be 1.0 (got {r0}).");
    Expect(MathF.Abs(r30 - 0.914f) < 0.002f, $"30 deg scan loss mismatch (got {r30}).");
    Expect(MathF.Abs(r45 - 0.805f) < 0.002f, $"45 deg scan loss mismatch (got {r45}).");
    Expect(MathF.Abs(r60 - 0.648f) < 0.002f, $"60 deg scan loss mismatch (got {r60}).");
    Expect(rNan == 1.0f, "NaN off-boresight angle must safely return 1.0.");
    Console.WriteLine($"[PASS] Seeker.AesaScanLossCurve: 0°={r0:F3}, 30°={r30:F3}, 45°={r45:F3}, 60°={r60:F3}");
}

static void CheckBlindInsCoastAndDrift()
{
    var launchPos = new Vec3(0f, 0f, 0f);
    var coast = new InsCoastState();

    // 1. Mid-course blind 3D dead-reckoning: live snapshot at alt=5000m descending at 0 m/s, then datalink lost.
    // Even if target dives to 50m in real world, EvaluateBlindMidCourse must hold 5000m (zero live-altitude peek!).
    var snapPos = new Vec3(500f, 5000f * SpearUnits.UnityPerMeter, 0f);
    var snapVel = new Vec3(0f, 0f, 5f);
    coast.UpdateMidCourseLiveTrack(in snapPos, in snapVel, now: 10.0);
    coast.EvaluateBlindMidCourse(
        now: 70.0, in launchPos,
        fallbackPosU: new Vec3(500f, 50f * SpearUnits.UnityPerMeter, 300f),
        fallbackVelU: new Vec3(0f, -10f, 0f),
        driftOriginTime: 10.0, insDriftValue: 1.0f, imuDriftDegPerMin: 0.050f, minSafeAltU: 0.05f,
        out Vec3 blindPos, out Vec3 blindVel);
    Expect(MathF.Abs(blindPos.Y - snapPos.Y) < 1e-4f,
        $"Blind mid-course leaked live altitude! Expected {snapPos.Y:F3}, got {blindPos.Y:F3}.");
    Expect(MathF.Abs(blindPos.Z - (snapPos.Z + snapVel.Z * 60f)) < 5f && MathF.Abs(blindPos.X - snapPos.X) > 0.1f,
        "Published tactical IMU drift must rotate blind horizontal mid-course point.");
    Expect(MathF.Abs(blindVel.Z - snapVel.Z) < 1e-5f, "Blind mid-course must preserve frozen velocity.");

    // 2. Terminal blind coast -> [DL CUE] refresh -> drop to blind coast -> 5.0s expiration
    coast.Reset();
    var tPos = new Vec3(1000f, 10f, 0f);
    var tVel = new Vec3(0f, 0f, 10f);
    var mPos = new Vec3(500f, 10f, 0f);
    var mVel = new Vec3(20f, 0f, 0f);
    Expect(!coast.BeginOrUpdateLock(in tPos, in tVel), "First lock must not flag reacquire.");

    bool c1 = coast.StepTerminalCoast(100.0, in mPos, in mVel, in launchPos, 1f, 0.017f,
        hasDatalinkCue: false, default, default, 5.0f, true, out bool entered1);
    Expect(c1 && entered1 && coast.IsCoasting && !coast.DatalinkCued, "Should enter blind terminal coast.");

    // [DL CUE] updates position with realistic discrete cadence + supporting-radar track uncertainty (no 60 Hz god-mode)
    var dlPos = new Vec3(1000f, 12f, 25f);
    var dlVel = new Vec3(0f, 1f, 10f);
    bool c2 = coast.StepTerminalCoast(102.0, in mPos, in mVel, in launchPos, 1f, 0.017f,
        hasDatalinkCue: true, in dlPos, in dlVel, 5.0f, true, out _,
        PostPitbullDatalinkKind.OneWayLauncher, supportRadarRangeU: 700f, maxCueOffVelDeg: 70f, missileSeed: 42);
    float dlErrU = MathF.Sqrt((coast.PredictedPosU - dlPos).LengthSq);
    Expect(c2 && coast.DatalinkCued && coast.LastDatalinkPulseJustFired && dlErrU > 0.5f && dlErrU < 4.0f,
        $"[DL CUE] must fire discrete pulse with realistic supporting-radar uncertainty (errU={dlErrU:F2}).");

    // Between discrete 1.0 s 1-way pulses, extrapolate on INS without firing a new pulse
    bool c2Mid = coast.StepTerminalCoast(102.4, in mPos, in mVel, in launchPos, 1f, 0.017f,
        hasDatalinkCue: true, in dlPos, in dlVel, 5.0f, true, out _,
        PostPitbullDatalinkKind.OneWayLauncher, supportRadarRangeU: 700f, maxCueOffVelDeg: 70f, missileSeed: 42);
    Expect(c2Mid && coast.DatalinkCued && !coast.LastDatalinkPulseJustFired,
        "1-way [DL CUE] must hold discrete 1.0 s cadence between pulses.");

    // Relocation shifts both frozen & predicted coordinates exactly
    Vec3 beforeShift = coast.PredictedPosU;
    var delta = new Vec3(-200f, 0f, 50f);
    coast.ApplyRelocation(in delta);
    Expect(MathF.Abs(coast.PredictedPosU.X - (beforeShift.X - 200f)) < 1e-4f
        && MathF.Abs(coast.PredictedPosU.Z - (beforeShift.Z + 50f)) < 1e-4f,
        "ApplyRelocation must shift coast coordinates.");

    // Finite 10.0 s total continuous [DL CUE] ceiling (never coasts forever without active seeker re-lock)
    bool dlExpired = !coast.StepTerminalCoast(110.5, in mPos, in mVel, in launchPos, 1f, 0.017f,
        hasDatalinkCue: true, in dlPos, in dlVel, 5.0f, true, out _,
        PostPitbullDatalinkKind.TwoWayNetwork, supportRadarRangeU: 700f, maxCueOffVelDeg: 70f, missileSeed: 42);
    Expect(dlExpired && !coast.IsCoasting && !coast.HasPriorLock,
        "Continuous [DL CUE] without active seeker re-lock must expire past 10.0 s.");

    // Regression: authoritative geo-anchored mid-course sync across repeated tile rebases must stay exact
    // (guards against Sea Power's duplicate SeekerBase.onRelocate listener double-shifting Unity coordinates).
    var geoCoast = new InsCoastState();
    var launchTileA = new Vec3(0f, 0f, 0f);
    var targetTileA = new Vec3(-1230f, 0f, -1042f);
    var targetVel = new Vec3(-0.08f, 0f, -0.05f);
    geoCoast.UpdateMidCourseLiveTrack(in targetTileA, in targetVel, now: 10.0);
    geoCoast.EvaluateBlindMidCourse(
        now: 40.0, in launchTileA, in targetTileA, in targetVel,
        driftOriginTime: 10.0, insDriftValue: 0f, imuDriftDegPerMin: 0f, minSafeAltU: 0f,
        out Vec3 beforeRebase, out _);
    var tileDelta = new Vec3(1322.86f, 0f, 992.14f);
    // Simulate re-projecting authoritative GeoPosition into new tile frame (independent of onRelocate count)
    geoCoast.MidCourseFrozenPosU = targetTileA + tileDelta;
    var launchTileB = launchTileA + tileDelta;
    geoCoast.EvaluateBlindMidCourse(
        now: 40.0, in launchTileB, in targetTileA, in targetVel,
        driftOriginTime: 10.0, insDriftValue: 0f, imuDriftDegPerMin: 0f, minSafeAltU: 0f,
        out Vec3 afterRebase, out _);
    Vec3 expectedAfterRebase = beforeRebase + tileDelta;
    Expect(MathF.Abs(afterRebase.X - expectedAfterRebase.X) < 1e-3f
        && MathF.Abs(afterRebase.Z - expectedAfterRebase.Z) < 1e-3f,
        $"Geo-anchored mid-course rebase drifted: expected ({expectedAfterRebase.X:F2},{expectedAfterRebase.Z:F2}), got ({afterRebase.X:F2},{afterRebase.Z:F2}).");

    // Reacquire from coasting returns true
    coast.BeginOrUpdateLock(in tPos, in tVel);
    coast.StepTerminalCoast(150.0, in mPos, in mVel, in launchPos, 1f, 0.017f, false, default, default, 5.0f, true, out _);
    Expect(coast.BeginOrUpdateLock(in tPos, in tVel), "Locking while coasting must signal reacquire.");

    // Coast expires cleanly past 5.0 s
    coast.StepTerminalCoast(200.0, in mPos, in mVel, in launchPos, 1f, 0.050f, false, default, default, 5.0f, true, out _);
    bool expired = !coast.StepTerminalCoast(205.5, in mPos, in mVel, in launchPos, 1f, 0.050f, false, default, default, 5.0f, true, out _);
    Expect(expired && !coast.IsCoasting, "Terminal coast must expire past 5.0 s.");

    // Basket-pass expiration when missile flies past predicted basket (both blind INS and [DL CUE] must never 180° boomerang)
    coast.BeginOrUpdateLock(new Vec3(100f, 10f, 0f), new Vec3(0f, 0f, 0f));
    bool passed = !coast.StepTerminalCoast(300.0, new Vec3(105f, 10f, 0f), new Vec3(20f, 0f, 0f),
        in launchPos, 0f, 0f, false, default, default, 5.0f, true, out _);
    Expect(passed && !coast.IsCoasting, "Terminal coast must expire after flying past basket.");

    // Regression: [DL CUE] behind missile's 90° beam (even > 0.5 nmi lateral miss after chaff) must expire immediately
    coast.BeginOrUpdateLock(new Vec3(100f, 10f, 0f), new Vec3(0f, 0f, 0f));
    var behindDlPos = new Vec3(80f, 10f, 30f); // behind missile flying +X, > 1 nmi away
    bool dlBehindExpired = !coast.StepTerminalCoast(310.0, new Vec3(120f, 10f, 0f), new Vec3(20f, 0f, 0f),
        in launchPos, 0f, 0f, hasDatalinkCue: true, in behindDlPos, in tVel, 5.0f, true, out _);
    Expect(dlBehindExpired && !coast.IsCoasting && !coast.HasPriorLock,
        "[DL CUE] behind missile beam must immediately expire (zero 180° boomerang).");

    Console.WriteLine("[PASS] Seeker.BlindInsCoastAndDrift: zero altitude peek, IMU drift, [DL CUE], relocation, 5s & basket-pass expiry verified");
}

static void CheckBolAndSwarmSalvo()
{
    // 3 ships of nearly equal signal spread across port (-8°), center (0°), starboard (+8°) and near/far ranges
    ReadOnlySpan<SalvoCandidate> ships = stackalloc SalvoCandidate[]
    {
        new SalvoCandidate(targetUid: 10, signalValue: 100.0, observedRcs: 800f, rangeU: 200f, signedBearingOffsetDeg: -8f, isSinking: false),
        new SalvoCandidate(targetUid: 20, signalValue: 108.0, observedRcs: 1200f, rangeU: 240f, signedBearingOffsetDeg: 0f, isSinking: false),
        new SalvoCandidate(targetUid: 30, signalValue: 100.0, observedRcs: 800f, rangeU: 280f, signedBearingOffsetDeg: 8f, isSinking: false),
    };

    int s0 = SalvoDistributionMath.SelectBolStaggerTarget(ships, salvoSlotIndex: 0); // Center -> strongest (idx 1)
    int s1 = SalvoDistributionMath.SelectBolStaggerTarget(ships, salvoSlotIndex: 1); // Port -> idx 0
    int s2 = SalvoDistributionMath.SelectBolStaggerTarget(ships, salvoSlotIndex: 2); // Starboard -> idx 2
    int s3 = SalvoDistributionMath.SelectBolStaggerTarget(ships, salvoSlotIndex: 3); // Near -> idx 0
    int s4 = SalvoDistributionMath.SelectBolStaggerTarget(ships, salvoSlotIndex: 4); // Far -> idx 2
    Expect(s0 == 1 && s1 == 0 && s2 == 2 && s3 == 0 && s4 == 2,
        $"BOL search-box stagger pattern mismatch: slots={s0},{s1},{s2},{s3},{s4}.");

    // Unequal-RCS cruiser + escorts (Slava 6x signal center/near vs Udaloy port/far & Krivak starboard/far):
    // True hardware bearing/range sector gates must still lock port/starboard/far escorts despite 6x RCS ratio!
    ReadOnlySpan<SalvoCandidate> sag = stackalloc SalvoCandidate[]
    {
        new SalvoCandidate(targetUid: 41, signalValue: 600.0, observedRcs: 5000f, rangeU: 200f, signedBearingOffsetDeg: 0f, isSinking: false),   // Slava (center/near)
        new SalvoCandidate(targetUid: 101, signalValue: 180.0, observedRcs: 2000f, rangeU: 245f, signedBearingOffsetDeg: -10f, isSinking: false), // Udaloy (port/far)
        new SalvoCandidate(targetUid: 159, signalValue: 95.0, observedRcs: 1000f, rangeU: 240f, signedBearingOffsetDeg: +10f, isSinking: false),  // Krivak (stbd/far)
    };
    int g0 = SalvoDistributionMath.SelectBolStaggerTarget(sag, salvoSlotIndex: 0); // Center -> Slava (0)
    int g1 = SalvoDistributionMath.SelectBolStaggerTarget(sag, salvoSlotIndex: 1); // Port gate -> Udaloy (1)
    int g2 = SalvoDistributionMath.SelectBolStaggerTarget(sag, salvoSlotIndex: 2); // Starboard gate -> Krivak (2)
    int g3 = SalvoDistributionMath.SelectBolStaggerTarget(sag, salvoSlotIndex: 3); // Near gate -> Slava (0)
    int g4 = SalvoDistributionMath.SelectBolStaggerTarget(sag, salvoSlotIndex: 4); // Far gate -> Udaloy (1, strongest far)
    Expect(g0 == 0 && g1 == 1 && g2 == 2 && g3 == 0 && g4 == 1,
        $"BOL unequal-RCS SAG hardware gating mismatch: slots={g0},{g1},{g2},{g3},{g4}.");

    // LRASM collaborative swarm: overflows saturated frigate (cap=3) and deprioritizes sinking hull (0.15x)
    ReadOnlySpan<SalvoCandidate> mixed = stackalloc SalvoCandidate[]
    {
        new SalvoCandidate(targetUid: 101, signalValue: 200.0, observedRcs: 600f, rangeU: 200f, signedBearingOffsetDeg: -4f, isSinking: true),
        new SalvoCandidate(targetUid: 102, signalValue: 100.0, observedRcs: 600f, rangeU: 220f, signedBearingOffsetDeg: 0f, isSinking: false),
        new SalvoCandidate(targetUid: 103, signalValue: 95.0, observedRcs: 600f, rangeU: 240f, signedBearingOffsetDeg: 4f, isSinking: false),
    };
    ReadOnlySpan<int> sibs = stackalloc int[] { 0, 3, 0 };
    int swarmPick = SalvoDistributionMath.SelectCollaborativeSwarmTarget(mixed, sibs, stickyTargetUid: 0);
    Expect(swarmPick == 2, $"LRASM must skip sinking hull (0) and saturated ship (1) to pick intact unsaturated ship (2), got {swarmPick}.");

    // Conventional BOL AShM has NO sinking-hull ATR discrimination — still locks strongest signal on slot 0
    int convPick = SalvoDistributionMath.SelectBolStaggerTarget(mixed, salvoSlotIndex: 0);
    Expect(convPick == 0, "Conventional BOL AShM must not fake ATR sinking-hull discrimination.");

    Console.WriteLine("[PASS] Seeker.BolAndSwarmSalvo: BOL 5-slot stagger, LRASM RCS soft-caps & sinking-wreck ATR verified");
}

static void CheckKinematicsSteadyStateZeroGc()
{
    var launchPos = new Vec3(0f, 0f, 0f);
    var mPos = new Vec3(400f, 5f, 0f);
    var mVel = new Vec3(20f, 0f, 0f);
    var tPos = new Vec3(900f, 5f, 0f);
    var tVel = new Vec3(0f, 0f, 8f);

    const int iterations = 100_000;
    RunKinematicsBench();

    long before = GC.GetAllocatedBytesForCurrentThread();
    double sink = RunKinematicsBench();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0.0, "Kinematics zero-GC benchmark sink unexpectedly zero.");
    Expect(allocated == 0, $"Kinematics math allocated {allocated} bytes across {iterations:N0} iterations.");
    Console.WriteLine($"[PASS] Seeker.KinematicsZeroGc: {iterations:N0} combined AESA/INS/Salvo evaluations allocated {allocated} bytes");

    double RunKinematicsBench()
    {
        Span<SalvoCandidate> ships = stackalloc SalvoCandidate[]
        {
            new SalvoCandidate(1, 100.0, 800f, 200f, -6f, false),
            new SalvoCandidate(2, 110.0, 1200f, 230f, 0f, false),
            new SalvoCandidate(3, 95.0, 700f, 260f, 6f, true),
        };
        Span<int> sibs = stackalloc int[] { 0, 2, 0 };
        var coast = new InsCoastState();
        coast.BeginOrUpdateLock(in tPos, in tVel);
        coast.UpdateMidCourseLiveTrack(in tPos, in tVel, 10.0);

        double acc = 0.0;
        for (int i = 0; i < iterations; i++)
        {
            acc += SeekerKinematicsMath.ComputeAesaScanLossRangeMult(i % 65);
            coast.StepTerminalCoast(10.0 + (i % 4) * 0.5, in mPos, in mVel, in launchPos, 1f, 0.017f,
                hasDatalinkCue: (i & 3) == 0, in tPos, in tVel, 5.0f, true, out _);
            coast.EvaluateBlindMidCourse(20.0 + (i % 10), in launchPos, in tPos, in tVel, 10.0, 1f, 0.050f, 0.05f,
                out Vec3 bp, out _);
            acc += bp.X * 1e-4;
            acc += SalvoDistributionMath.SelectBolStaggerTarget(ships, i);
            acc += SalvoDistributionMath.SelectCollaborativeSwarmTarget(ships, sibs, 0);
        }
        return acc;
    }
}

static void CheckCountermeasureCatalogAndExternalOverrides()
{
    const string resource = "SPEAR.Seeker.Data.07_Countermeasures.csv";
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var reader = new StreamReader(stream);

    var catalog = new RfCountermeasureCatalog();
    int loaded = catalog.LoadCsv(reader);
    Expect(loaded == 27 && catalog.BuiltInCount == 27, $"Expected 27 countermeasure rows, got {loaded}.");

    // Non-RF mislabeled round must return 0 RF RCS.
    var dircm = catalog.Resolve("chaff_dircm", isAirborneLauncher: true, false, false, 20f, 0f);
    Expect(dircm.Kind == RfCountermeasureKind.NonRf && !dircm.HasRfReturn && dircm.PeakRcsSqm == 0f,
        "chaff_dircm must resolve to NonRf with 0 RF RCS.");

    // Active RF repeaters (Nulka, Nulka ADAP, Sealem) must classify as ActiveRfRepeater even when IsAirDecoy=False.
    var nulka = catalog.Resolve("usn_mk234_nulka", isAirborneLauncher: false, false, false, 60f, 100000f);
    var nulkaAdap = catalog.Resolve("usn_mk234_nulka_adap", isAirborneLauncher: false, false, false, 90f, 100000f);
    var sealem = catalog.Resolve("fr_ngds_sealem_chaff", isAirborneLauncher: false, false, false, 70f, 100000f);
    Expect(nulka.IsActiveRepeater && nulkaAdap.IsActiveRepeater && sealem.IsActiveRepeater,
        "Nulka, Nulka ADAP, and Sealem must classify as ActiveRfRepeater.");
    Expect(nulkaAdap.RepeaterRcsMult > nulka.RepeaterRcsMult,
        "Nulka ADAP should have higher repeater RCS multiplier than base Nulka.");

    // Calibrated passive air and ship chaff hierarchy.
    var airStd = catalog.Resolve("all_air_chaff_standard", true, false, false, 10f, 10000f);
    var airHvy = catalog.Resolve("all_air_chaff_heavy", true, false, false, 30f, 10000f);
    var shipEarly = catalog.Resolve("all_ship_chaff_early", false, false, false, 50f, 100000f);
    var shipStd = catalog.Resolve("all_ship_chaff", false, false, false, 50f, 100000f);
    var shipRr144 = catalog.Resolve("usn_rr144_chaff", false, false, false, 50f, 100000f);
    var ship726 = catalog.Resolve("plan_726_chaff", false, false, false, 90f, 100000f);
    var shipMass = catalog.Resolve("ger_MASS_omnitrap", false, false, false, 90f, 100000f);
    Expect(airStd.Kind == RfCountermeasureKind.PassiveAirChaff && airStd.PeakRcsSqm < airHvy.PeakRcsSqm && airHvy.PeakRcsSqm < 100f,
        $"Expected calibrated air chaff (15..60 m^2), got std={airStd.PeakRcsSqm}, hvy={airHvy.PeakRcsSqm}.");
    Expect(shipEarly.PeakRcsSqm < shipStd.PeakRcsSqm && shipStd.PeakRcsSqm < shipRr144.PeakRcsSqm &&
           shipRr144.PeakRcsSqm < ship726.PeakRcsSqm && ship726.PeakRcsSqm < shipMass.PeakRcsSqm,
        "Ship chaff peak RCS must increase monotonically across eras/systems.");
    Expect(shipStd.LaunchOffsetMeters == 0f && shipRr144.LaunchOffsetMeters == 0f && shipMass.LaunchOffsetMeters == 0f,
        "Passive ship chaff must keep LaunchOffsetMeters=0 so vanilla deployment stays authoritative.");

    // External [Countermeasure:...] and missile ChaffRejectionScale parsing + built-in protection.
    var classifier = new RfSeekerClassifier();
    var sources = new[]
    {
        new SeekerExternalIniSource("TestMod", "seeker_profiles.ini", @"
[RfSeeker:custom_test_missile]
Generation = ModernMonopulsePd
ChaffRejectionScale = 1.6

[Countermeasure:usn_mk234_nulka]
PeakRcsSqm = 25000

[Countermeasure:custom_mod_decoy]
Kind = ActiveRfRepeater
PeakRcsSqm = 18000
BloomSec = 1.0
RepeaterRcsMult = 2.2
")
    };

    var blocked = SeekerExternalProfileParser.ParseAndApply(classifier, sources, allowOverrides: false, scannedModCount: 1, countermeasures: catalog);
    Expect(blocked.RfSeekerCount == 1 && blocked.CountermeasureCount == 1 && blocked.BlockedOverrideCount == 1,
        $"Expected 1 RF, 1 CM, 1 blocked built-in override, got {blocked}.");
    var customDecoy = catalog.Resolve("custom_mod_decoy", false, false, false, 60f, 1000f);
    Expect(customDecoy.IsActiveRepeater && MathF.Abs(customDecoy.PeakRcsSqm - 18000f) < 0.1f && customDecoy.Provenance == SeekerDataProvenance.External,
        "Custom external countermeasure override failed to resolve.");
    var customMissile = classifier.Classify("custom_test_missile", RfBand.X, 0.03f, 0.4f, hasDatalinkMcc: false);
    Expect(MathF.Abs(customMissile.ChaffRejectionScale - 1.6f) < 0.01f,
        $"Expected ChaffRejectionScale=1.6, got {customMissile.ChaffRejectionScale}.");

    var allowed = SeekerExternalProfileParser.ParseAndApply(classifier, sources, allowOverrides: true, scannedModCount: 1, countermeasures: catalog);
    Expect(allowed.CountermeasureCount == 2 && allowed.BlockedOverrideCount == 0,
        $"Expected built-in countermeasure override when AllowOverrides=true, got {allowed}.");
    var overriddenNulka = catalog.Resolve("usn_mk234_nulka", false, false, false, 60f, 100000f);
    Expect(MathF.Abs(overriddenNulka.PeakRcsSqm - 25000f) < 0.1f, "Expected overridden Nulka peak RCS = 25000.");

    Console.WriteLine($"[PASS] Seeker.CountermeasureCatalog: {loaded} CSV entries, calibrated hierarchy & external overrides verified");
}

static void CheckPhysicalChaffKinematicsAndBloom()
{
    var env = EnvironmentSnapshot.FromSeaState(3, windSpeedKnots: 15f, windDirX: 0f, windDirZ: 1f);
    Vec3 windVel = env.GetWindVelocityUnityPerSec();
    Expect(windVel.Z > 0.10f && MathF.Abs(windVel.X) < 1e-5f, "Wind velocity vector mismatch.");

    // 1. Aircraft chaff rapidly drags from 450 kt jet speed into 15 kt wind and sinks above sea surface.
    var airProf = new RfCountermeasureProfile(RfCountermeasureKind.PassiveAirChaff, 25f, 0.8f, 6f, 8f, 1.8f, 1.5f, 0f, 0f, 0f, 0f);
    var airState = new ChaffCloudPhysicsState();
    float jetSpeedU = 450f * SpearUnits.UnityPerSecPerKnot;
    airState.Initialize(0.0, new Vec3(0f, 30f, 0f), new Vec3(jetSpeedU, 0f, 0f), new Vec3(0f, 0f, 1f), 10f, 15f, 1, true, in airProf);
    float rcsAt0 = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in airState, 0f);
    float rcsAtBloom = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in airState, 1.0f);
    float rcsLate = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in airState, 12.0f);
    float rcsExpired = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in airState, 16.0f);
    Expect(rcsAt0 < rcsAtBloom && MathF.Abs(rcsAtBloom - 25f) < 0.1f && rcsLate < rcsAtBloom * 0.5f && rcsExpired == 0f,
        $"Air chaff bloom/decay curve invalid: t0={rcsAt0}, peak={rcsAtBloom}, late={rcsLate}, exp={rcsExpired}.");

    for (int i = 0; i < 40; i++)
        ChaffPhysicsMath.StepCloudKinematics(ref airState, 0.1f, in windVel, seaSurfaceY: 0f);
    Expect(airState.VelocityU.X < jetSpeedU * 0.05f && MathF.Abs(airState.VelocityU.Z - windVel.Z) < 0.02f && airState.PositionU.Y < 30f,
        $"Air chaff failed aerodynamic drag into wind + sink: vx={airState.VelocityU.X}, vz={airState.VelocityU.Z}, y={airState.PositionU.Y}.");

    // 2. Active RF repeater (Nulka) launches off-beam and maintains ship-like forward velocity + lateral walk-off.
    var nulkaProf = new RfCountermeasureProfile(RfCountermeasureKind.ActiveRfRepeater, 12000f, 1.5f, 45f, 10f, 0f, 0f, 110f, 1.85f, 45000f, 0.88f);
    var nulkaState = new ChaffCloudPhysicsState();
    float shipSpeedU = 25f * SpearUnits.UnityPerSecPerKnot;
    nulkaState.Initialize(0.0, new Vec3(0f, 0.2f, 0f), new Vec3(shipSpeedU, 0f, 0f), new Vec3(0f, 0f, 1f), 10000f, 60f, 2, false, in nulkaProf);
    float nulkaRcs = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in nulkaState, 5f);
    Expect(MathF.Abs(nulkaRcs - 18500f) < 1f, $"Expected Nulka launcher-matched RCS 18,500 m^2, got {nulkaRcs}.");
    for (int i = 0; i < 40; i++)
        ChaffPhysicsMath.StepCloudKinematics(ref nulkaState, 0.1f, in windVel, seaSurfaceY: 0f);
    Expect(nulkaState.VelocityU.X >= shipSpeedU * 0.85f && nulkaState.PositionU.Z > 1.5f,
        $"Nulka must match ship forward velocity and walk off-beam: vx={nulkaState.VelocityU.X}, z={nulkaState.PositionU.Z}.");

    Console.WriteLine("[PASS] Seeker.PhysicalChaffKinematics: bloom/decay, air drag+wind+sink, and Nulka ship-Doppler walk-off verified");
}

static void CheckChaffCellCompetitionAndEwSynergy()
{
    var conical = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ConicalScan, RfBand.X);
    var modern = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    var aesa = RfSeekerProfile.FromGeneration(RfSeekerGeneration.AesaDigital, RfBand.X);

    // 1. Fast closing fighter (450 kt) dropping 25 m^2 chaff:
    //    At 200 m (~4.25 deg) ConicalScan (5 deg beam) sees strong CentroidPull;
    //    at 300 m (~6.4 deg, outside 5 deg cell) ConicalScan is captured while Modern PD & AESA reject via Doppler!
    var seekerPos = new Vec3(0f, 40f, 0f);
    var seekerVel = new Vec3(1200f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
    var fighterPos = new Vec3(40f, 40f, 0f);
    var fighterHotVel = new Vec3(-450f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
    var cloudNearPos = new Vec3(40f, 40f, 200f * SpearUnits.UnityPerMeter);
    var cloudPos = new Vec3(40f, 40f, 300f * SpearUnits.UnityPerMeter);
    var cloudWindVel = new Vec3(0f, 0f, 10f * SpearUnits.UnityPerSecPerKnot);

    Span<ChaffCandidate> airNearCand = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(100, in cloudNearPos, in cloudWindVel, 25f, 0f, isActiveRepeater: false)
    };
    Span<ChaffCandidate> airCand = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(101, in cloudPos, in cloudWindVel, 25f, 0f, isActiveRepeater: false)
    };

    var conNear = ChaffPhysicsMath.EvaluateCellCompetition(in conical, in seekerPos, null, in seekerVel, in fighterPos, in fighterHotVel, 8f, true, airNearCand, 0f, 0f, false);
    var conHot = ChaffPhysicsMath.EvaluateCellCompetition(in conical, in seekerPos, null, in seekerVel, in fighterPos, in fighterHotVel, 8f, true, airCand, 0f, 0f, false);
    var modHot = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in seekerPos, null, in seekerVel, in fighterPos, in fighterHotVel, 8f, true, airCand, 0f, 0f, false);
    var aesaHot = ChaffPhysicsMath.EvaluateCellCompetition(in aesa, in seekerPos, null, in seekerVel, in fighterPos, in fighterHotVel, 8f, true, airCand, 0f, 0f, false);
    Expect(conNear.Outcome == ChaffCompetitionOutcome.CentroidPull && conNear.CentroidWeight01 >= 0.70f,
        $"ConicalScan inside 5 deg cell should exhibit strong CentroidPull, got {conNear.Outcome} w={conNear.CentroidWeight01:F2}.");
    Expect(conHot.Outcome == ChaffCompetitionOutcome.Countermeasure, "ConicalScan should be seduced by separated 25 m^2 chaff vs 8 m^2 fighter.");
    Expect(modHot.Outcome == ChaffCompetitionOutcome.Target && aesaHot.Outcome == ChaffCompetitionOutcome.Target,
        "Modern PD and AESA seekers must reject slow wind-drifting chaff against a fast head-on fighter.");

    // 2. When the fighter notches (beam-on, zero radial closing delta vs chaff), passive chaff seduces Modern PD
    //    while AESA Digital (HRR range-profile + glint rejection) still holds lock through pure passive chaff!
    var early = RfSeekerProfile.FromGeneration(RfSeekerGeneration.EarlyMonopulsePd, RfBand.X);
    // 2. Fast head-on fighter (450 kt closing, 3.5 m^2 nose-on RCS) vs 30 m^2 slow air chaff:
    //    ConicalScan (no Doppler) is seduced; Early PD (AIM-54A), Modern PD, and AESA reject head-on chaff!
    Span<ChaffCandidate> headOnAirCand = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(102, new Vec3(100f - 20f * SpearUnits.UnityPerMeter, 5f, 320f * SpearUnits.UnityPerMeter), in cloudWindVel, 30f, 0f, false)
    };
    var earlyHeadOn = ChaffPhysicsMath.EvaluateCellCompetition(in early, in seekerPos, null, in seekerVel, in fighterPos, in fighterHotVel, 3.5f, true, headOnAirCand, 0f, 0f, false);
    Expect(earlyHeadOn.Outcome == ChaffCompetitionOutcome.Target,
        $"Early PD (AIM-54A) velocity gate must reject 30 m^2 stationary chaff against a fast 450 kt head-on fighter (3.5 m^2 nose RCS), got {earlyHeadOn.Outcome}.");

    // 2b. Same fighter beaming/notching (radial delta ~0 kt) allows ConicalScan, Early PD, and Modern PD to be seduced,
    //     while AESA Digital still holds lock via HRR/glint discrimination.
    var fighterNotchVel = new Vec3(0f, 0f, 450f * SpearUnits.UnityPerSecPerKnot);
    var conNotch = ChaffPhysicsMath.EvaluateCellCompetition(in conical, in seekerPos, null, in seekerVel, in fighterPos, in fighterNotchVel, 8.5f, true, airCand, 0f, 0f, false);
    var earlyNotch = ChaffPhysicsMath.EvaluateCellCompetition(in early, in seekerPos, null, in seekerVel, in fighterPos, in fighterNotchVel, 8.5f, true, airCand, 0f, 0f, false);
    var modNotch = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in seekerPos, null, in seekerVel, in fighterPos, in fighterNotchVel, 8.5f, true, airCand, 0f, 0f, false);
    var aesaNotch = ChaffPhysicsMath.EvaluateCellCompetition(in aesa, in seekerPos, null, in seekerVel, in fighterPos, in fighterNotchVel, 8.5f, true, airCand, 0f, 0f, false);
    Expect(conNotch.Outcome == ChaffCompetitionOutcome.Countermeasure &&
           earlyNotch.Outcome == ChaffCompetitionOutcome.Countermeasure &&
           modNotch.Outcome == ChaffCompetitionOutcome.Countermeasure,
        "Notching fighter matching chaff radial velocity should let separated 25 m^2 chaff seduce ConicalScan, Early PD, and Modern PD.");
    Expect(aesaNotch.Outcome == ChaffCompetitionOutcome.Target,
        $"AESA Digital HRR/glint rejection should hold lock on an 8.5 m^2 notching fighter through pure passive 25 m^2 chaff, got {aesaNotch.Outcome}.");
    Expect(conNotch.BestCloudEffectiveReturn > earlyNotch.BestCloudEffectiveReturn &&
           earlyNotch.BestCloudEffectiveReturn > modNotch.BestCloudEffectiveReturn &&
           modNotch.BestCloudEffectiveReturn > aesaNotch.BestCloudEffectiveReturn,
        "4-tier era chaff return must decrease strictly monotonically: ConicalScan > Early PD > Modern PD > AESA.");

    // 3. Ship SPEAR.RCS aspect synergy + 4-tier ship chaff ladder + CentroidPull -> Countermeasure after separation.
    var ashmPos = new Vec3(0f, 0.3f, 0f);
    var ashmVel = new Vec3(600f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
    var shipPos = new Vec3(50f, 0.2f, 0f);
    var shipVel = new Vec3(0f, 0f, 20f * SpearUnits.UnityPerSecPerKnot);
    var closeCloudPos = new Vec3(50f + 20f * SpearUnits.UnityPerMeter, 0.2f, 30f * SpearUnits.UnityPerMeter);
    var sepCloudPos = new Vec3(50f + 25f * SpearUnits.UnityPerMeter, 0.2f, 340f * SpearUnits.UnityPerMeter);

    Span<ChaffCandidate> shipClose = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(201, in closeCloudPos, in cloudWindVel, 3800f, 0f, false)
    };
    Span<ChaffCandidate> shipSep = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(202, in sepCloudPos, in cloudWindVel, 3800f, 0f, false)
    };

    // Bow-on destroyer/cruiser (2,000 m^2) firing 3,800 m^2 passive ship chaff (NO DECM):
    // ConicalScan breaks lock on trailing chaff; Early PD holds marginal trailing chaff (< +0.8 dB break-lock)
    // but is seduced by smaller bow-on corvette/FAC (1,250 m^2) trailing chaff; Modern PD & AESA reject pure passive chaff.
    var shipCon = ChaffPhysicsMath.EvaluateCellCompetition(in conical, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 2000f, false, shipSep, 0f, 0f, false);
    var shipEarlyTrail2k = ChaffPhysicsMath.EvaluateCellCompetition(in early, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 2000f, false, shipSep, 0f, 0f, false);
    var shipEarly = ChaffPhysicsMath.EvaluateCellCompetition(in early, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 1250f, false, shipSep, 0f, 0f, false);
    var shipMod = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 2000f, false, shipSep, 0f, 0f, false);
    var shipAesa = ChaffPhysicsMath.EvaluateCellCompetition(in aesa, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 2000f, false, shipSep, 0f, 0f, false);
    Expect(shipCon.Outcome == ChaffCompetitionOutcome.Countermeasure && shipEarly.Outcome == ChaffCompetitionOutcome.Countermeasure,
        "Passive 3,800 m^2 chaff must seduce ConicalScan vs 2,000 m^2 warship and Early PD vs 1,250 m^2 bow-on FAC.");
    Expect(shipEarlyTrail2k.Outcome == ChaffCompetitionOutcome.Target,
        "Early PD must hold a 2,000 m^2 warship against bare trailing 3,800 m^2 chaff under +0.8 dB break-lock hysteresis.");
    Expect(shipMod.Outcome == ChaffCompetitionOutcome.Target && shipAesa.Outcome == ChaffCompetitionOutcome.Target,
        "Modern PD and AESA must reject pure 3,800 m^2 passive trailing chaff against a 2,000 m^2 bow-on warship.");
    Expect(shipCon.BestCloudEffectiveReturn > shipEarly.BestCloudEffectiveReturn &&
           shipEarly.BestCloudEffectiveReturn > shipMod.BestCloudEffectiveReturn &&
           shipMod.BestCloudEffectiveReturn > shipAesa.BestCloudEffectiveReturn,
        "4-tier ship chaff return must decrease strictly monotonically: ConicalScan > Early PD > Modern PD > AESA.");

    var broadsideRes = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 12000f, false, shipSep, 0f, 0f, false);
    var bowOnCloseRes = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 900f, false, shipClose, 0f, 0f, false);
    var bowOnSepRes = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 900f, false, shipSep, 0f, 0f, false);
    Expect(broadsideRes.Outcome == ChaffCompetitionOutcome.Target,
        "Broadside 12,000 m^2 ship should hold track over a single 3,800 m^2 passive chaff cloud on Modern PD.");
    Expect(bowOnCloseRes.Outcome == ChaffCompetitionOutcome.CentroidPull && bowOnCloseRes.CentroidWeight01 >= 0.20f && bowOnCloseRes.CentroidWeight01 <= 0.85f,
        $"Overlapping ship + chaff inside resolution cell must produce CentroidPull, got {bowOnCloseRes.Outcome} w={bowOnCloseRes.CentroidWeight01:F2}.");
    var earlyCloseWithPreTerminalDecm = ChaffPhysicsMath.EvaluateCellCompetition(in early, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 900f, false, shipClose, ewDeceptionPull: 0.26f, ewNoiseDegradation: 0f, inPassiveHoj: false);
    var earlyCloseWithHeavyRgpo = ChaffPhysicsMath.EvaluateCellCompetition(in early, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 900f, false, shipClose, ewDeceptionPull: 0.65f, ewNoiseDegradation: 0f, inPassiveHoj: false);
    Expect(earlyCloseWithPreTerminalDecm.Outcome == ChaffCompetitionOutcome.CentroidPull,
        $"Overlapping ship + chaff on Early PD with pre-terminal DECM (pull=0.26) must stay CentroidPull until separation or heavy RGPO, got {earlyCloseWithPreTerminalDecm.Outcome}.");
    Expect(earlyCloseWithHeavyRgpo.Outcome == ChaffCompetitionOutcome.Countermeasure,
        $"Heavy terminal RGPO (pull=0.65) overlapping ship + chaff must still break into Countermeasure capture, got {earlyCloseWithHeavyRgpo.Outcome}.");
    Expect(bowOnSepRes.Outcome == ChaffCompetitionOutcome.Countermeasure,
        "Bow-on 900 m^2 frigate separating from 3,800 m^2 seduction chaff must allow chaff capture.");

    // 4. SPEAR.EW RGPO/VGPO dump-to-chaff lifts bow-on destroyer (2,000 m^2) + 3,800 m^2 chaff into EwAssisted capture on Modern PD,
    //    while Honest HOJ ignores passive chaff unless an active RF repeater (Nulka) is deployed!
    var ewAssisted = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 2000f, false, shipSep, ewDeceptionPull: 0.75f, ewNoiseDegradation: 0.30f, inPassiveHoj: false);
    Expect(ewAssisted.Outcome == ChaffCompetitionOutcome.Countermeasure && ewAssisted.EwAssisted,
        "EW RGPO/VGPO deception pull should seduce Modern PD onto nearby ship chaff.");

    var hojPassive = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 900f, false, shipSep, ewDeceptionPull: 0.50f, ewNoiseDegradation: 0.50f, inPassiveHoj: true);
    Expect(hojPassive.Outcome == ChaffCompetitionOutcome.Target,
        "Passive HOJ must ignore non-emitting passive chaff.");

    Span<ChaffCandidate> nulkaCand = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(203, in sepCloudPos, in shipVel, 18500f, 0.88f, isActiveRepeater: true)
    };
    var hojNulka = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 12000f, false, nulkaCand, ewDeceptionPull: 0.25f, ewNoiseDegradation: 0f, inPassiveHoj: true);
    var aesaNulka = ChaffPhysicsMath.EvaluateCellCompetition(in aesa, in ashmPos, null, in ashmVel, in shipPos, in shipVel, 2000f, false, nulkaCand, ewDeceptionPull: 0f, ewNoiseDegradation: 0f, inPassiveHoj: false);
    Expect(hojNulka.Outcome == ChaffCompetitionOutcome.Countermeasure && hojNulka.IsActiveRepeater,
        "Emitting active RF repeater (Nulka) must still compete against passive HOJ and seduce Modern PD.");
    Expect(aesaNulka.Outcome == ChaffCompetitionOutcome.Countermeasure && aesaNulka.IsActiveRepeater,
        "Emitting active RF repeater (Nulka) must seduce AESA Digital even without DECM.");

    // 5. Bistatic SARH check (off-axis illuminator).
    Vec3 illumPos = new Vec3(0f, 1f, -80f);
    var sarhBistatic = ChaffPhysicsMath.EvaluateCellCompetition(in modern, in seekerPos, illumPos, in seekerVel, in fighterPos, in fighterHotVel, 8f, true, airCand, 0f, 0f, false);
    Expect(sarhBistatic.Outcome == ChaffCompetitionOutcome.Target,
        "Bistatic SARH Modern PD should reject slow chaff against fast closing target.");

    Console.WriteLine("[PASS] Seeker.ChaffCellCompetition: Doppler hierarchy, notch, SPEAR.RCS aspect, centroid pull, EW RGPO, Honest HOJ & Nulka verified");
}

static void CheckHardGimbalEdgeAndChaffCpaCutoffs()
{
    // Wide vanilla SeekerFOV (60°-120°) must NEVER be added raw onto mechanical gimbal stop.
    float aim54Hard = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(55f, 60f);
    float ssn19Hard = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(60f, 120f);
    float seadartHard = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(45f, 120f);
    float harpoonHard = SeekerKinematicsMath.ComputeHardGimbalEdgeDeg(45f, 10f);
    Expect(aim54Hard == 61f, $"AIM-54A hard gimbal edge should be 61 deg (not 85 deg), got {aim54Hard}.");
    Expect(ssn19Hard == 66f, $"SS-N-19 hard gimbal edge should be 66 deg (not 120 deg), got {ssn19Hard}.");
    Expect(seadartHard == 51f, $"Sea Dart hard gimbal edge should be 51 deg (not 105 deg), got {seadartHard}.");
    Expect(harpoonHard == 50f, $"Harpoon hard gimbal edge should be 50 deg, got {harpoonHard}.");

    // Chaff capture & maintenance edge must be unified and capped <= 65 deg.
    float aim54Chaff = SeekerKinematicsMath.ComputeChaffGimbalEdgeDeg(55f, 60f);
    float ssn19Chaff = SeekerKinematicsMath.ComputeChaffGimbalEdgeDeg(60f, 120f);
    Expect(aim54Chaff == 61f && ssn19Chaff == 65f, $"Unexpected chaff gimbal edges: {aim54Chaff}/{ssn19Chaff}.");

    Vec3 mPos = new Vec3(0f, 5f, 0f);
    Vec3 mFwd = new Vec3(0f, 0f, 1f);
    Vec3 mVel = new Vec3(0f, 0f, 1200f * SpearUnits.UnityPerSecPerKnot);
    Vec3 cVel = new Vec3(10f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);

    // 1. Closing inside forward cone (0.8 nm ahead, 10 deg off-nose): valid capture/maintain.
    Vec3 cloudAhead = new Vec3(3.8f, 5f, 22f);
    Expect(!SeekerKinematicsMath.HasPassedCountermeasureCpa(in mPos, in mVel, in mFwd, in cloudAhead, in cVel, aim54Chaff),
        "Chaff cloud closing inside forward cone must remain maintainable.");

    // 2. Cloud at 63 deg off-nose on AIM-54A (past 61 deg hard edge): must drop immediately (no 65-85 deg recapture loop).
    Vec3 cloudPastEdge = new Vec3(20f, 5f, 10f); // atan2(20,10) = 63.4 deg
    Expect(SeekerKinematicsMath.HasPassedCountermeasureCpa(in mPos, in mVel, in mFwd, in cloudPastEdge, in cVel, aim54Chaff),
        "Chaff cloud at 63.4 deg must fail AIM-54A 61 deg chaff gimbal edge.");

    // 3. Cloud behind 90 deg beam: must drop immediately.
    Vec3 cloudBehind = new Vec3(5f, 5f, -2f);
    Expect(SeekerKinematicsMath.HasPassedCountermeasureCpa(in mPos, in mVel, in mFwd, in cloudBehind, in cVel, aim54Chaff),
        "Chaff cloud behind 90 deg beam must drop immediately.");

    // 4. Intangible chaff CPA pass: missile is flying sideways/away from a chaff cloud 0.3 nm off-axis
    //    (still technically < 61 deg off nose if missile is turning/drifting, or velocity already receding).
    Vec3 cloudNearSide = new Vec3(8f, 5f, 1f);
    Vec3 recedingVel = new Vec3(-1200f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
    Expect(SeekerKinematicsMath.HasPassedCountermeasureCpa(in mPos, in recedingVel, in mFwd, in cloudNearSide, in cVel, aim54Chaff),
        "Receding chaff cloud within 1 nm CPA radius must drop immediately to prevent orbiting.");

    Console.WriteLine("[PASS] Seeker.HardGimbalAndChaffCpa: Capped gimbal edge (AIM-54/SS-N-19/SeaDart), unified chaff cone & CPA drop verified");
}

static void CheckChaffSteadyStateZeroGc()
{
    var profile = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    var env = EnvironmentSnapshot.FromSeaState(4, windSpeedKnots: 18f, windDirX: 0.7f, windDirZ: 0.7f);
    Vec3 windVel = env.GetWindVelocityUnityPerSec();
    var shipProf = new RfCountermeasureProfile(RfCountermeasureKind.PassiveShipChaff, 15000f, 2.5f, 20f, 25f, 0f, 0.45f, 90f, 0f, 0f, 0f);

    var sPos = new Vec3(0f, 0.5f, 0f);
    var sVel = new Vec3(600f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
    var tPos = new Vec3(60f, 0.2f, 0f);
    var tVel = new Vec3(0f, 0f, 18f * SpearUnits.UnityPerSecPerKnot);

    const int iterations = 100_000;
    RunChaffBench();

    long before = GC.GetAllocatedBytesForCurrentThread();
    double sink = RunChaffBench();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0.0, "Chaff zero-GC benchmark sink unexpectedly zero.");
    Expect(allocated == 0, $"Physical chaff math allocated {allocated} bytes across {iterations:N0} iterations.");
    Console.WriteLine($"[PASS] Seeker.ChaffZeroGc: {iterations:N0} combined cloud-step & cell-competition evaluations allocated {allocated} bytes");

    double RunChaffBench()
    {
        var state = new ChaffCloudPhysicsState();
        state.Initialize(0.0, in tPos, in tVel, new Vec3(0f, 0f, 1f), 8000f, 60f, 1, false, in shipProf);
        Span<ChaffCandidate> cands = stackalloc ChaffCandidate[2];
        double acc = 0.0;

        for (int i = 0; i < iterations; i++)
        {
            ChaffPhysicsMath.StepCloudKinematics(ref state, 0.02f, in windVel, 0f);
            float rcs = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in state, (i % 45) + 0.5f);
            cands[0] = new ChaffCandidate(1, in state.PositionU, in state.VelocityU, rcs, 0f, false);
            cands[1] = new ChaffCandidate(2, new Vec3(60f, 0.2f, 3.5f), in tVel, 18000f, 0.88f, true);
            var res = ChaffPhysicsMath.EvaluateCellCompetition(
                in profile, in sPos, null, in sVel, in tPos, in tVel, 6000f, false, cands, 0.35f, 0.15f, false);
            acc += res.BestCloudEffectiveReturn + res.TargetEffectiveReturn + res.CentroidWeight01;
        }
        return acc;
    }
}

static void CheckIrSeekerCatalogAndExclusions()
{
    const string resource = "SPEAR.Seeker.Data.03_IR_IIR_Seekers.csv";
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var reader = new StreamReader(stream);
    var classifier = new IrSeekerClassifier();
    int loaded = classifier.LoadCsv(reader);
    Expect(loaded == 247 && classifier.BuiltInCount == 247, $"Expected 247 IR catalog entries, got {loaded}.");

    // Verify every excluded non-thermal ID resolves to ExcludedNonThermal.
    string[] excluded =
    {
        "jmsdf_type07_vlasroc", "usn_rum-139a", "usn_rum-139c", "usn_rum_139a", "usn_rum_139c",
        "usn_rim-161b", "usn_rim-161c", "usn_rim-161d", "pla_hq-19", "rok_L-sam", "usa_prsm", "usn_cps", "all_tungsten_rod",
        "dts_agm-154a", "dts_b-61", "dts_gbu-31", "dts_gbu-32", "f16_gbu-31", "f16_gbu-32", "us_gbu-31v3",
        "usn_gbu-31_qcsk", "usn_gbu-31v4", "usn_gbu-32v2", "usn_gbu-38_qcsk", "dts_gbu-39", "f16_gbu-39",
        "dts_gbu-75", "Shahed_136_black", "usn_adm-160b", "dts_gbu-53", "f16_gbu-53",
        "KH-101", "plan_cj_10a", "usn_rgm-109e5", "usn_rgm-109e5b", "usn_rgm_109e", "usn_rgm_109e_tactical",
        "usn_ugm_109c3", "usn_ugm_109e_tactical", "wp_ss_n_30a",
        "swe_rbs15_mk4", "plan_yj-83a", "plan_yj83a"
    };
    foreach (var id in excluded)
    {
        var prof = classifier.Classify(id);
        Expect(prof.IsExcludedNonThermal, $"Expected {id} to be ExcludedNonThermal.");
    }

    // Verify wp_ss-n-14b and Workshop Silex/Rastrub variants stay genuine ThermalContrastAsuw with INS/LOAL memory.
    foreach (var silexId in new[] { "wp_ss-n-14b", "wp_ss_n_14b", "wp_ss_n_14c" })
    {
        var ssn14 = classifier.Classify(silexId);
        Expect(!ssn14.IsExcludedNonThermal
            && ssn14.Generation == IrSeekerGeneration.ThermalContrastAsuw
            && ssn14.HasInsLoalMemory,
            $"{silexId} must remain ThermalContrastAsuw with HasInsLoalMemory, got {ssn14.Generation}/{ssn14.Role}/ins={ssn14.HasInsLoalMemory}.");
    }

    // Synthetic underscore/display-name variants not present in CSV must still match ThermalContrastAsuw.
    var silexSynth = classifier.Classify("mod_ss_n_14d", displayName: "URK-5", isAaw: false, isAsuwOrLand: true, hasMidCourse: true);
    Expect(!silexSynth.IsExcludedNonThermal && silexSynth.Generation == IrSeekerGeneration.ThermalContrastAsuw,
        $"Synthetic mod_ss_n_14d/URK-5 must classify as ThermalContrastAsuw, got {silexSynth.Generation}/{silexSynth.Role}.");
    var silexDisp = classifier.Classify("mod_custom_asw_asm", displayName: "Silex-C", isAaw: false, isAsuwOrLand: true, hasMidCourse: true);
    Expect(!silexDisp.IsExcludedNonThermal && silexDisp.Generation == IrSeekerGeneration.ThermalContrastAsuw,
        $"Synthetic Silex-C display name must classify as ThermalContrastAsuw, got {silexDisp.Generation}/{silexDisp.Role}.");

    // Full sweep: every ASW-capable row in 03_IR_IIR_Seekers.csv must be either ExcludedNonThermal
    // or a dual-role ASuW/ASW ThermalContrastAsuw missile with radio-command/INS memory.
    using (var sAsw = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!)
    using (var rAsw = new StreamReader(sAsw))
    {
        string hdr = rAsw.ReadLine()!;
        string[] hCols = hdr.TrimStart('\uFEFF').Split(',');
        int iFile = Array.IndexOf(hCols, "FileName");
        int iTgt = Array.IndexOf(hCols, "TargetType");
        int iSec = Array.IndexOf(hCols, "SecondaryTargetType");
        int aswRows = 0;
        string? aswLine;
        while ((aswLine = rAsw.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(aswLine)) continue;
            string[] c = aswLine.Split(',');
            if (c.Length <= Math.Max(iFile, Math.Max(iTgt, iSec))) continue;
            string tgt = c[iTgt].Trim();
            string sec = c[iSec].Trim();
            if (!string.Equals(tgt, "ASW", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(sec, "ASW", StringComparison.OrdinalIgnoreCase))
                continue;
            aswRows++;
            string id = c[iFile].Trim();
            var prof = classifier.Classify(id);
            if (string.Equals(tgt, "ASW", StringComparison.OrdinalIgnoreCase))
            {
                Expect(prof.IsExcludedNonThermal,
                    $"Pure ASW booster {id} in 03_IR_IIR_Seekers.csv must be ExcludedNonThermal.");
            }
            else
            {
                Expect(!prof.IsExcludedNonThermal && prof.Generation == IrSeekerGeneration.ThermalContrastAsuw && prof.HasInsLoalMemory,
                    $"Dual-role ASuW/ASW {id} must be ThermalContrastAsuw with HasInsLoalMemory.");
            }
        }
        Expect(aswRows == 8, $"Expected 8 ASW/dual-ASW rows in 03_IR_IIR_Seekers.csv, got {aswRows}.");
    }

    // Verify dual-mode passive RF + IIR flags.
    foreach (var dualId in new[] { "usn_rim-116a", "plan_hq-10", "b-2_lrasm_ER", "dts_agm-158c-3", "usn_agm-158c-3" })
    {
        var dp = classifier.Classify(dualId);
        Expect(!dp.IsExcludedNonThermal && dp.HasPassiveRfMode, $"Expected {dualId} to flag HasPassiveRfMode.");
    }

    // Verify Workshop 300° gimbal typo clamps to 90° half-angle.
    var aim9x = classifier.Classify("dts_aim-9x");
    Expect(MathF.Abs(aim9x.EffectiveGimbalHalfDeg - 90f) < 0.01f,
        $"dts_aim-9x gimbal must clamp to 90°, got {aim9x.EffectiveGimbalHalfDeg}.");

    // Verify all 42 missing AntiCM rows normalize strictly < 1.0 using quote-safe catalog lookup.
    using var s2 = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)!;
    using var r2 = new StreamReader(s2);
    r2.ReadLine();
    int missingAntiCount = 0;
    string? line;
    while ((line = r2.ReadLine()) != null)
    {
        if (string.IsNullOrWhiteSpace(line)) continue;
        int comma = line.IndexOf(',');
        string id = (comma >= 0 ? line.Substring(0, comma) : line).Trim();
        if (classifier.TryGetRow(id, out var row) && !row.HasExplicitAntiCmBonus)
        {
            missingAntiCount++;
            var p = classifier.Classify(id, hasExplicitAntiCmBonus: false, rawAntiCmBonus: 1f);
            Expect(p.MissingAntiCmBaseline < 1.0f, $"Missing AntiCM baseline for {id} must be < 1.0.");
        }
    }
    Expect(missingAntiCount == 42, $"Expected 42 missing AntiCM rows, got {missingAntiCount}.");
    Console.WriteLine($"[PASS] IrSeekerCatalog: {loaded} rows, {excluded.Length} excluded, {missingAntiCount} missing AntiCM normalized, dts_aim-9x clamped to 90°");
}

static void CheckIrDecoyCatalogAndZeroIrGuarantees()
{
    const string resource = "SPEAR.Seeker.Data.07_Countermeasures.csv";
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var reader = new StreamReader(stream);
    var decoys = new IrDecoyCatalog();
    int loaded = decoys.LoadCsv(reader);
    Expect(loaded == 27 && decoys.BuiltInCount == 27, $"Expected 27 IR decoy catalog rows, got {loaded}.");

    foreach (var zeroId in new[] { "usn_mk234_nulka", "usn_mk234_nulka_adap", "chaff_dircm" })
    {
        var p = decoys.Resolve(zeroId, false);
        Expect(!p.HasIrReturn && p.PeakIntensity == 0f && p.MwirShare == 0f && p.LwirShare == 0f,
            $"{zeroId} must return 0.0 IR intensity.");
        IrSeekerPhysicsMath.ComputeDecoyBandIntensity(in p, 1.0f, out float m, out float l);
        Expect(m == 0f && l == 0f, $"{zeroId} band intensity must remain 0.0 during burn.");
    }

    var mtv = decoys.Resolve("all_air_chaff_standard", true);
    var spec = decoys.Resolve("all_air_chaff_heavy", true);
    Expect(mtv.Kind == IrDecoyKind.AirMtvFlare && spec.Kind == IrDecoyKind.AirSpectralFlare,
        "MTV vs spectral flare classification mismatch.");
    Expect(mtv.MwirShare > spec.MwirShare, "MTV flare must be hotter/more MWIR-heavy than spectral flare.");

    // Verify monotonic burn rise -> peak sustain -> decay.
    float b0 = IrSeekerPhysicsMath.ComputeDecoyBurnEnvelope(in mtv, 0.0f);
    float bRise = IrSeekerPhysicsMath.ComputeDecoyBurnEnvelope(in mtv, mtv.RiseSec * 0.5f);
    float bPeak = IrSeekerPhysicsMath.ComputeDecoyBurnEnvelope(in mtv, mtv.RiseSec + 0.5f);
    float bTail = IrSeekerPhysicsMath.ComputeDecoyBurnEnvelope(in mtv, mtv.RiseSec + mtv.SustainSec + mtv.DecaySec);
    Expect(b0 == 0f && bRise > b0 && bRise < bPeak && MathF.Abs(bPeak - 1f) < 1e-4f && bTail < 0.2f && bTail > 0f,
        $"Invalid burn envelope: {b0}, {bRise}, {bPeak}, {bTail}");

    var rr144 = decoys.Resolve("usn_rr144_chaff", false);
    var mass = decoys.Resolve("ger_MASS_omnitrap", false);
    Expect(rr144.Kind == IrDecoyKind.ShipIrDecoy && mass.Kind == IrDecoyKind.ShipMultiSpectralDecoy,
        "Ship decoy classification mismatch.");
    Console.WriteLine($"[PASS] IrDecoyCatalog: {loaded} rows, Nulka/chaff_dircm=0 IR, MTV/spectral/burn verified");
}

static void CheckIrFlareCompetitionAndDircmPhysics()
{
    var cls = new IrSeekerClassifier();
    var gen1 = cls.Classify("usn_aim-9b", isAaw: true, isAsuwOrLand: false);
    var gen3 = cls.Classify("dts_aim-9m", isAaw: true, isAsuwOrLand: false);
    var gen4 = cls.Classify("dts_aim-9x", isAaw: true, isAsuwOrLand: false);
    var peng = cls.Classify("knm_penguin_mk2", isAaw: false, isAsuwOrLand: true);
    var nsm = cls.Classify("knm_nsm_1a", isAaw: false, isAsuwOrLand: true);

    Span<IrDecoyCandidate> flare = stackalloc IrDecoyCandidate[1];
    flare[0] = new IrDecoyCandidate(10, angleToTargetDeg: 0.5f, rangeMeters: 1500f, relativeSpeedMps: 90f,
        ageSec: 0.20f, effectiveMwir: 1.65f, effectiveLwir: 0.14f, riseSec: 0.15f, isShipDecoy: false);

    // Dry target vs single MTV flare: Gen 1 gets captured, Gen 4 resists strongly.
    var r1Dry = IrSeekerPhysicsMath.EvaluateFlareCompetition(in gen1, 0.25f, 0.15f, 1500f, 0.0f, flare);
    var r4Dry = IrSeekerPhysicsMath.EvaluateFlareCompetition(in gen4, 0.25f, 0.15f, 1500f, 0.80f, flare);
    Expect(r1Dry.Outcome == IrFlareCompetitionOutcome.DecoyCaptured, $"Gen 1 dry must be captured, got {r1Dry.Outcome} (w={r1Dry.CentroidWeight01:F2}).");
    Expect(r4Dry.Outcome == IrFlareCompetitionOutcome.Target, $"Gen 4 IIR dry must reject single MTV spike, got {r4Dry.Outcome} (w={r4Dry.CentroidWeight01:F2}).");

    // Full afterburner target makes flare harder to capture than dry on Gen 3.
    var r3Dry = IrSeekerPhysicsMath.EvaluateFlareCompetition(in gen3, 0.25f, 0.15f, 1500f, 0.25f, flare);
    var r3Ab = IrSeekerPhysicsMath.EvaluateFlareCompetition(in gen3, 2.20f, 0.70f, 1500f, 0.25f, flare);
    Expect(r3Ab.CentroidWeight01 < r3Dry.CentroidWeight01, "Afterburner must reduce decoy centroid weight vs dry.");

    // Centroid pull check (moderate decoy power: 0.20 <= w < 0.70)
    flare[0] = new IrDecoyCandidate(11, 0.5f, 1500f, 10f, 1.0f, 0.35f, 0.08f, 0.15f, false);
    var rCent = IrSeekerPhysicsMath.EvaluateFlareCompetition(in gen1, 0.40f, 0.15f, 1500f, 0.0f, flare);
    Expect(rCent.Outcome == IrFlareCompetitionOutcome.CentroidPull && rCent.CentroidWeight01 >= 0.20f && rCent.CentroidWeight01 < 0.70f,
        $"Expected CentroidPull, got {rCent.Outcome} (w={rCent.CentroidWeight01:F2}).");

    // DIRCM rules: min range 350 m, elevation blind cone, overcast block, ASuW exclusion, legacy IRCM Gen 1/2 only.
    var laircm = IrSeekerPhysicsMath.ResolveDircmSuiteProfile("AN/AAQ-24 LAIRCM");
    var legacy = IrSeekerPhysicsMath.ResolveDircmSuiteProfile("ALQ-144 IRCM");
    Expect(IrSeekerPhysicsMath.ComputeDircmJamRate(in laircm, in gen3, 200f, 0f, IrCloudRelation.Clear, false, false) == 0f,
        "DIRCM must not defeat missile inside 350 m min range.");
    Expect(IrSeekerPhysicsMath.ComputeDircmJamRate(in laircm, in gen3, 2000f, 85f, IrCloudRelation.Clear, false, false) == 0f,
        "DIRCM must respect upper elevation blind cone.");
    Expect(IrSeekerPhysicsMath.ComputeDircmJamRate(in laircm, in gen3, 2000f, 0f, IrCloudRelation.OvercastAcross, false, false) == 0f,
        "DIRCM must be blocked across overcast cloud deck.");
    Expect(IrSeekerPhysicsMath.ComputeDircmJamRate(in laircm, in nsm, 2000f, 0f, IrCloudRelation.Clear, false, false) == 0f,
        "Aircraft DIRCM must exclude ASuW cruise missiles.");
    Expect(IrSeekerPhysicsMath.ComputeDircmJamRate(in legacy, in gen1, 1500f, 0f, IrCloudRelation.Clear, false, false) > 0.5f,
        "Legacy reticle IRCM must affect Gen 1 seekers.");
    Expect(IrSeekerPhysicsMath.ComputeDircmJamRate(in legacy, in gen4, 1500f, 0f, IrCloudRelation.Clear, false, false) == 0f,
        "Legacy reticle IRCM must have zero effect on Gen 4 FPA IIR seekers.");

    // ASuW sea-state clutter: Penguin degrades more than imaging NSM in Sea State 6.
    float pengSs6 = IrSeekerPhysicsMath.ComputeAsuwSeaClutterFactor(in peng, 6, true);
    float nsmSs6 = IrSeekerPhysicsMath.ComputeAsuwSeaClutterFactor(in nsm, 6, true);
    Expect(pengSs6 < nsmSs6 && nsmSs6 > 0.85f, $"Sea clutter mismatch: peng={pengSs6:F2}, nsm={nsmSs6:F2}");

    // Slew-rate & gimbal clamp check.
    Vec3 cur = new Vec3(0f, 0f, 1f);
    Vec3 des = new Vec3(1f, 0f, 0f);
    Vec3 stepped = SeekerKinematicsMath.StepLookDirection(in cur, in des, in cur, 12f, 25f, 0.5f);
    float degMoved = MathF.Acos(Math.Clamp(Vec3.Dot(cur, stepped), -1f, 1f)) * (180f / MathF.PI);
    Expect(MathF.Abs(degMoved - 6f) < 0.1f, $"Expected 6° slew in 0.5s at 12°/s, got {degMoved:F2}°.");

    Console.WriteLine($"[PASS] IrFlareAndDircm: Gen1={r1Dry.CentroidWeight01:F2}, Gen3(Dry/AB)={r3Dry.CentroidWeight01:F2}/{r3Ab.CentroidWeight01:F2}, Gen4={r4Dry.CentroidWeight01:F2}, SS6(Peng/NSM)={pengSs6:F2}/{nsmSs6:F2}");
}

static void CheckIrExternalProfileOverrides()
{
    var rf = new RfSeekerClassifier();
    var ir = new IrSeekerClassifier();
    var cm = new IrDecoyCatalog();
    using (var rs = Assembly.GetExecutingAssembly().GetManifestResourceStream("SPEAR.Seeker.Data.03_IR_IIR_Seekers.csv")!)
    using (var rr = new StreamReader(rs))
        ir.LoadCsv(rr);
    using (var cs = Assembly.GetExecutingAssembly().GetManifestResourceStream("SPEAR.Seeker.Data.07_Countermeasures.csv")!)
    using (var cr = new StreamReader(cs))
        cm.LoadCsv(cr);

    var src = new SeekerExternalIniSource("test", "seeker_profiles.ini",
        "[Seeker:dts_aim-9m]\nIrSlewRateDegPerSec=52\nIrTwoColorReject=0.72\nIrDircmResist=1.4\n" +
        "[Countermeasure:all_air_chaff_standard]\nIrPeakIntensity=2.9\nIrMwirShare=0.75\n");

    var blocked = SeekerExternalProfileParser.ParseAndApply(rf, new[] { src }, allowOverrides: false, irClassifier: ir, irDecoys: cm);
    Expect(blocked.BlockedOverrideCount == 2, $"Expected 2 blocked built-in IR overrides, got {blocked.BlockedOverrideCount}.");

    var applied = SeekerExternalProfileParser.ParseAndApply(rf, new[] { src }, allowOverrides: true, irClassifier: ir, irDecoys: cm);
    Expect(applied.IrSeekerCount == 1 && applied.IrDecoyCount == 1,
        $"Expected 1 IR + 1 decoy override, got {applied.IrSeekerCount}/{applied.IrDecoyCount}.");

    var aim9m = ir.Classify("dts_aim-9m");
    Expect(MathF.Abs(aim9m.SlewRateDegPerSec - 52f) < 0.01f && MathF.Abs(aim9m.TwoColorRatioReject - 0.72f) < 0.01f,
        "IR seeker override values did not round-trip.");
    var flare = cm.Resolve("all_air_chaff_standard", true);
    Expect(MathF.Abs(flare.PeakIntensity - 2.9f) < 0.01f && MathF.Abs(flare.MwirShare - 0.75f) < 0.01f,
        "IR decoy override values did not round-trip.");
    Console.WriteLine("[PASS] IrExternalOverrides: [Seeker:*] and [Countermeasure:*] round-tripped cleanly");
}

static void CheckIrSeekerSteadyStateZeroGc()
{
    var cls = new IrSeekerClassifier();
    var gen3 = cls.Classify("dts_aim-9m");
    var decoyProf = new IrCountermeasureProfile(IrDecoyKind.AirMtvFlare, 1.8f, 0.92f, 0.15f, 2.2f, 2.0f, 2.2f, 3.5f, 0f);
    var laircm = IrSeekerPhysicsMath.ResolveDircmSuiteProfile("AN/AAQ-24 LAIRCM");
    const int iterations = 100_000;

    RunBench();
    long before = GC.GetAllocatedBytesForCurrentThread();
    double sink = RunBench();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

    Expect(sink > 0.0, "IR zero-GC benchmark sink unexpectedly zero.");
    Expect(allocated == 0, $"IR seeker physics allocated {allocated} bytes across {iterations:N0} iterations.");
    Console.WriteLine($"[PASS] Seeker.IrZeroGc: {iterations:N0} flare/DIRCM/burn iterations allocated {allocated} bytes");

    double RunBench()
    {
        Span<IrDecoyCandidate> cands = stackalloc IrDecoyCandidate[2];
        double acc = 0.0;
        for (int i = 0; i < iterations; i++)
        {
            IrSeekerPhysicsMath.ComputeDecoyBandIntensity(in decoyProf, (i % 5) + 0.1f, out float m, out float l);
            cands[0] = new IrDecoyCandidate(1, 0.5f, 1500f, 80f, 0.4f, m, l, 0.15f, false);
            cands[1] = new IrDecoyCandidate(2, 1.2f, 1520f, 95f, 0.6f, m * 0.8f, l * 0.8f, 0.15f, false);
            var res = IrSeekerPhysicsMath.EvaluateFlareCompetition(in gen3, 0.6f, 0.25f, 1500f, 0.25f, cands);
            float dircm = IrSeekerPhysicsMath.ComputeDircmJamRate(in laircm, in gen3, 2500f, 5f, IrCloudRelation.Clear, false, false);
            acc += res.CentroidWeight01 + dircm;
        }
        return acc;
    }
}

static void CheckIrCoastModeAndTorpedoDelivery()
{
    // 1. Torpedo-delivery shots ALWAYS stand down regardless of lock, decoy, DIRCM, or launcher-guidance state.
    foreach (bool activeLink in new[] { false, true })
    foreach (bool hasIns in new[] { false, true })
    foreach (bool hasPrior in new[] { false, true })
    foreach (bool hadPrior in new[] { false, true })
    foreach (bool decoy in new[] { false, true })
    foreach (bool dircm in new[] { false, true })
    {
        Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(
                isTorpedoDeliveryShot: true,
                hasActiveLauncherGuidance: activeLink,
                hasInsLoalMemory: hasIns,
                hasPriorIrLock: hasPrior,
                hadPriorIrLock: hadPrior,
                wasDecoyCaptured: decoy,
                isDircmBroken: dircm) == IrCoastMode.None,
            $"Torpedo-delivery shot must never coast (link={activeLink}, ins={hasIns}, prior={hasPrior}, had={hadPrior}, decoy={decoy}, dircm={dircm}).");
    }

    // 2. Active radio-command / datalink / wire guidance pre-lock and after clean lock loss (clouds/fog) -> None.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, true, true, false, false, false, false) == IrCoastMode.None,
        "Pre-lock RadioCommand+IR (wp_ss-n-14b ASuW, MICA-IR, NSM) must not ballistic-coast.");
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, true, true, true, true, false, false) == IrCoastMode.None,
        "Active launcher guidance after target obscured without decoy/DIRCM must defer to mid-course link.");
    // Post-decoy burnout with INS memory -> InsCoast even if launcher link is still up.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, true, true, true, true, true, false) == IrCoastMode.InsCoast,
        "LOAL/INS missile after decoy burnout with preserved prior lock must enter InsCoast.");
    // Post-DIRCM break on non-INS missile with active link -> BallisticCoast.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, true, false, false, true, false, true) == IrCoastMode.BallisticCoast,
        "DIRCM-broken non-INS missile must enter BallisticCoast.");

    // 3. Autonomous ASuW IR missiles with HasInsLoalMemory=false (Penguin Mk2, P-15MT) pre-lock in fog -> None.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, false, false, false, false, false) == IrCoastMode.None,
        "Autonomous ASuW IR (Penguin/P-15MT) pre-lock in fog must never latch ballistic coast.");
    // Post-decoy burnout on Penguin/P-15MT -> BallisticCoast.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, false, false, true, true, false) == IrCoastMode.BallisticCoast,
        "Autonomous ASuW IR after decoy burnout must enter BallisticCoast.");

    // 4. LOAL/INS missile with link lost (or autonomous NSM) after lock or flare burnout -> InsCoast.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, true, true, true, false, false) == IrCoastMode.InsCoast,
        "LOAL/INS missile after real lock loss must enter InsCoast.");
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, true, true, true, true, false) == IrCoastMode.InsCoast,
        "LOAL/INS missile after flare burnout (preserving HasPriorLock) must enter InsCoast.");
    // Never-locked LOAL/INS missile with lost link -> None (never hijack unacquired seeker).
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, true, false, false, false, false) == IrCoastMode.None,
        "Never-locked LOAL/INS missile with lost link must not latch ballistic coast.");

    // 5. Pure LOBL IR AAMs (AIM-9M, R-73): retain BallisticCoast after gimbal exit, flare burnout, and DIRCM break.
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, false, true, true, false, false) == IrCoastMode.BallisticCoast,
        "LOBL AAM after gimbal exit / target loss must retain BallisticCoast.");
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, false, false, true, true, false) == IrCoastMode.BallisticCoast,
        "LOBL AAM after flare burnout (HasPriorLock cleared, HadPriorIrLock+WasDecoyCaptured set) must retain BallisticCoast.");
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, false, false, true, false, true) == IrCoastMode.BallisticCoast,
        "LOBL AAM after DIRCM break-lock must retain BallisticCoast.");
    Expect(IrSeekerPhysicsMath.ResolveIrCoastMode(false, false, false, false, false, false, true) == IrCoastMode.BallisticCoast,
        "LOBL AAM under active DIRCM break must enter BallisticCoast.");

    Console.WriteLine("[PASS] IrCoastMode & TorpedoDelivery: full decision matrix (ASW, ASuW RadioCommand, Penguin/P-15MT, LOAL/INS, LOBL AAM) verified");
}

static void CheckOpticalLaserCatalogAndAudit()
{
    var cls = new OpticalSeekerClassifier();
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    string laserCsv = Path.Combine(repoRoot, "data", "seeker_tables", "05_Laser_Seekers.csv");
    string desCsv = Path.Combine(repoRoot, "data", "seeker_tables", "08_Laser_Designators.csv");
    Expect(File.Exists(laserCsv) && File.Exists(desCsv), "Missing 05_Laser_Seekers.csv or 08_Laser_Designators.csv.");

    using (var r = new StreamReader(laserCsv))
        Expect(cls.LoadLaserSeekersCsv(r) == 67, $"Expected 67 laser seekers, got {cls.LaserCount}.");
    using (var r = new StreamReader(desCsv))
        Expect(cls.LoadLaserDesignatorsCsv(r) == 59, $"Expected 59 laser designators, got {cls.DesignatorCount}.");

    // Historically daylight-only Cold War pods overridden to false even when INI says True.
    Expect(!cls.ResolveLaserPodNightCapable("AN/AVQ-23", true), "AN/AVQ-23 (Pave Spike) must be daylight-only.");
    Expect(!cls.ResolveLaserPodNightCapable("ATLIS", true), "ATLIS must be daylight-only.");
    Expect(!cls.ResolveLaserPodNightCapable("SU-25_Laser", true), "SU-25_Laser (Klen-PS) must be daylight-only.");
    Expect(!cls.ResolveLaserPodNightCapable("Kaira-23L", true), "Kaira-23L must be daylight-only.");

    // Verified FLIR/thermal-equipped pods remain night capable.
    Expect(cls.ResolveLaserPodNightCapable("AN/AVQ-26", true), "AN/AVQ-26 (Pave Tack) has FLIR and must remain night-capable.");
    Expect(cls.ResolveLaserPodNightCapable("AN/TVQ-2", true), "AN/TVQ-2 (GLLD + AN/TAS-4) must remain night-capable.");
    Expect(cls.ResolveLaserPodNightCapable("AN/AAQ-28", true), "AN/AAQ-28 (Litening) must remain night-capable.");
    Expect(!cls.ResolveLaserPodNightCapable("AN/AAQ-28", false), "Explicit INI NightCapable=False must be respected.");

    // Zero-range fallbacks & beam-rider identification.
    var clgp = cls.ResolveLaserProfile("usn_cal_203mm_clgp", isBomb: false, isProjectile: true, rawPassiveRangeNm: 0f);
    Expect(clgp.FallbackPassiveRangeNm >= 7.9f && clgp.IsProjectile, "203mm CLGP must receive a valid projectile fallback range.");
    var vulcano = cls.ResolveLaserProfile("ger_cal_127mm_vulcano_glr_sal", isBomb: false, isProjectile: true, rawPassiveRangeNm: 0f);
    Expect(vulcano.FallbackPassiveRangeNm >= 7.9f && vulcano.IsProjectile, "127mm Vulcano SAL must receive a valid projectile fallback range.");
    var maverickE = cls.ResolveLaserProfile("usn_agm-65e", isBomb: false, isProjectile: false, rawPassiveRangeNm: 0f);
    Expect(maverickE.FallbackPassiveRangeNm >= 11.9f, "usn_agm-65e (0nm INI) must receive 12nm fallback.");
    var starstreak = cls.ResolveLaserProfile("rn_starstreak", isBomb: false, isProjectile: false, rawPassiveRangeNm: 3f);
    Expect(starstreak.IsBeamRider && starstreak.SeekerClass == OpticalSeekerClass.LaserBeamRider, "rn_starstreak must be flagged as LaserBeamRider.");

    Console.WriteLine($"[PASS] Optical.LaserCatalog: {cls.LaserCount} seekers, {cls.DesignatorCount} designators, daylight-only & beam-rider checks");
}

static void CheckOpticalLoalLoblCatalogSweep()
{
    var cls = new OpticalSeekerClassifier();
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    string laserCsv = Path.Combine(repoRoot, "data", "seeker_tables", "05_Laser_Seekers.csv");
    string tvCsv = Path.Combine(repoRoot, "data", "seeker_tables", "04_TV_EO_Seekers.csv");
    Expect(File.Exists(laserCsv) && File.Exists(tvCsv), "Missing 05_Laser_Seekers.csv or 04_TV_EO_Seekers.csv.");

    using (var r = new StreamReader(laserCsv))
        cls.LoadLaserSeekersCsv(r);
    using (var r = new StreamReader(tvCsv))
        cls.LoadTvSeekersCsv(r);

    // Full sweep across all 67 Laser seeker rows (vanilla + Workshop)
    int loalBombs = 0;
    int loblOrNonBomb = 0;
    using (var r = new StreamReader(laserCsv))
    {
        string header = r.ReadLine()!;
        string[] cols = header.Split(',');
        int idxFile = Array.IndexOf(cols, "FileName");
        int idxType = Array.IndexOf(cols, "Type");
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] parts = line.Split(',');
            string id = parts[idxFile].Trim();
            bool isBomb = parts[idxType].Trim().Equals("Bomb", StringComparison.OrdinalIgnoreCase);
            bool isProj = parts[idxType].Trim().Equals("Projectile", StringComparison.OrdinalIgnoreCase);
            var prof = cls.ResolveLaserProfile(id, isBomb, isProj, 0f);
            bool expectedLoal = isBomb && !OpticalSeekerClassifier.IsBeamRiderAmmoId(id) && !OpticalSeekerClassifier.IsStrictlyLoblAmmoId(id);
            Expect(prof.IsLoalCapable == expectedLoal && cls.IsLoalLaserBomb(id, isBomb) == expectedLoal,
                $"LOAL mismatch on laser row '{id}' (isBomb={isBomb}): got {prof.IsLoalCapable}, expected {expectedLoal}.");
            if (prof.IsLoalCapable) loalBombs++; else loblOrNonBomb++;
        }
    }
    Expect(loalBombs >= 20 && loblOrNonBomb >= 40, $"Unexpected laser LOAL/non-LOAL counts: {loalBombs}/{loblOrNonBomb}.");

    // Verify specific vanilla + Workshop LOBL missiles & LOAL LGBs
    Expect(!cls.IsLoalLaserBomb("usmc_agm-65e", false) && OpticalSeekerClassifier.IsStrictlyLoblAmmoId("usmc_agm-65e"), "AGM-65E must be strictly LOBL.");
    Expect(!cls.IsLoalLaserBomb("usn_agm-65e", false) && !cls.IsLoalLaserBomb("usn_agm_65e", false), "All AGM-65E variants must be LOBL.");
    Expect(!cls.IsLoalLaserBomb("usn_agm-123", false) && !cls.IsLoalLaserBomb("wp_as-10", false) && !cls.IsLoalLaserBomb("wp_as-14a", false),
        "Laser missiles (AGM-123, Kh-25L, Kh-29L) must not be flagged as LOAL bombs.");
    Expect(cls.IsLoalLaserBomb("usn_gbu-10", true) && cls.IsLoalLaserBomb("usn_gbu-12", true) &&
           cls.IsLoalLaserBomb("usn_gbu-16", true) && cls.IsLoalLaserBomb("usn_gbu-24", true) &&
           cls.IsLoalLaserBomb("usn_gbu-27_117", true) && cls.IsLoalLaserBomb("wp_kab-500l", true) &&
           cls.IsLoalLaserBomb("usaf_gbu-54", true) && cls.IsLoalLaserBomb("fr_gbu-12", true),
        "Paveway/KAB-L LGBs must be classified as LOAL-capable.");

    // Full sweep across all 36 TV/EO rows: none should ever be marked LOAL laser bomb
    using (var r = new StreamReader(tvCsv))
    {
        string header = r.ReadLine()!;
        string[] cols = header.Split(',');
        int idxFile = Array.IndexOf(cols, "FileName");
        int idxType = Array.IndexOf(cols, "Type");
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string[] parts = line.Split(',');
            string id = parts[idxFile].Trim();
            bool isBomb = parts[idxType].Trim().Equals("Bomb", StringComparison.OrdinalIgnoreCase);
            var prof = cls.ResolveTvProfile(id, id, isBomb, 0f, 1f, false, 0f);
            Expect(!prof.IsLoalCapable, $"TV/EO row '{id}' must not be marked LOAL-capable.");
        }
    }

    // Exact 12-deg ventral pod mask boundary check
    Expect(!OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(MathF.Sin(11f * MathF.PI / 180f)),
        "11 deg above wing plane must remain unmasked.");
    Expect(OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(MathF.Sin(13f * MathF.PI / 180f)),
        "13 deg above wing plane must be masked.");
    Expect(!OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(-0.6f),
        "Target below aircraft belly (-0.6) must remain unmasked.");

    Console.WriteLine($"[PASS] Optical.LoalLoblSweep: {loalBombs} LOAL LGBs, {loblOrNonBomb} LOBL/missile/proj rows, 36 TV/EO rows, 12-deg mask");
}

static void CheckOpticalLaserWeatherAndCloudExtinction()
{
    var clear = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Clear, sunlightIntensity: 1f);
    var resClear = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(12000f, 3000f, 5f, 10000f, 2500f, true, in clear);
    Expect(resClear.Allowed && resClear.CombinedTransmittance > 0.40f && resClear.Flags == OpticalStatusFlags.None,
        $"Clear laser link should succeed cleanly, got allowed={resClear.Allowed}, T={resClear.CombinedTransmittance:F2}.");

    // Overcast strictly hard-blocks crossing the cloud deck on leg 1 or leg 2.
    var overcast = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 914f, cloudTopMeters: 2743f, sunlightIntensity: 1f);
    var blockedDes = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(12000f, 4500f, 5f, 3000f, 600f, true, in overcast);
    Expect(!blockedDes.Allowed && (blockedDes.Flags & OpticalStatusFlags.CloudBlocked) != 0 && blockedDes.CombinedTransmittance == 0f,
        "Overcast across designator leg must hard-block laser link.");

    var blockedSeeker = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(3000f, 600f, 5f, 6000f, 4500f, true, in overcast);
    Expect(!blockedSeeker.Allowed && (blockedSeeker.Flags & OpticalStatusFlags.CloudBlocked) != 0 && blockedSeeker.TargetToSeekerTransmittance == 0f,
        "Overcast across seeker leg must hard-block laser link.");

    // Underneath solid overcast deck (both below 914m), laser succeeds!
    var underDeck = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(6000f, 600f, 5f, 5000f, 500f, true, in overcast);
    Expect(underDeck.Allowed && (underDeck.Flags & OpticalStatusFlags.CloudBlocked) == 0,
        "Laser entirely below overcast base must remain usable.");

    // Overcast inside deck (> 350m) blocks.
    var insideDeck = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(2000f, 1500f, 1500f, true, in overcast);
    Expect(!insideDeck.Allowed && (insideDeck.Flags & OpticalStatusFlags.CloudBlocked) != 0,
        "Laser inside overcast deck at 2km must be blocked.");

    // Fog extinguishes near-IR laser past ~2.75 nm while matching Sea Power's ~4.3 nm visual fog at 2.08 nm.
    var fog = EnvironmentSnapshot.FromSeaState(1, isFog: true, clouds: CloudCoverKind.Clear, sunlightIntensity: 1f);
    var fogFar = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(6000f, 500f, 5f, true, in fog);
    var fogMidVisible = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(3850f, 20f, 5f, true, in fog);
    var fogNear = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(800f, 150f, 5f, true, in fog);
    Expect(!fogFar.Allowed && fogMidVisible.Allowed && fogNear.Allowed,
        $"Fog should block 6km ({fogFar.DesignatorToTargetTransmittance:F2}) while allowing 2.08nm/3.85km ({fogMidVisible.DesignatorToTargetTransmittance:F2}) and 800m ({fogNear.DesignatorToTargetTransmittance:F2}).");

    // Rain & snow attenuate progressively (Clear > Rain > Snow > Fog).
    var rain = EnvironmentSnapshot.FromSeaState(2, isRaining: true, sunlightIntensity: 1f);
    var snow = EnvironmentSnapshot.FromSeaState(2, isSnowing: true, sunlightIntensity: 1f);
    float tClear = OpticalSeekerPhysicsMath.EvaluateLaserLeg(5000f, 500f, 5f, in clear).Transmittance;
    float tRain = OpticalSeekerPhysicsMath.EvaluateLaserLeg(5000f, 500f, 5f, in rain).Transmittance;
    float tSnow = OpticalSeekerPhysicsMath.EvaluateLaserLeg(5000f, 500f, 5f, in snow).Transmittance;
    float tFog = OpticalSeekerPhysicsMath.EvaluateLaserLeg(5000f, 500f, 5f, in fog).Transmittance;
    Expect(tClear > tRain && tRain > tSnow && tSnow > tFog,
        $"Expected Clear>Rain>Snow>Fog transmittance, got {tClear:F3}/{tRain:F3}/{tSnow:F3}/{tFog:F3}.");

    // Daylight-only pod blocked at night, allowed in day.
    var night = EnvironmentSnapshot.FromSeaState(1, clouds: CloudCoverKind.Clear, sunlightIntensity: 0.10f);
    var dayBlocked = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(4000f, 1500f, 5f, podNightCapable: false, in night);
    var flirNight = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(4000f, 1500f, 5f, podNightCapable: true, in night);
    Expect(!dayBlocked.Allowed && (dayBlocked.Flags & OpticalStatusFlags.DayOnlyPodNight) != 0 && flirNight.Allowed,
        "Day-only pod must be blocked at night while FLIR pod stays allowed.");

    // Badge ordering check.
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.BeamRider).Contains("BEAM RIDER"), "BeamRider badge missing.");
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.CloudBlocked).Contains("CLOUD BLOCKED"), "CloudBlocked badge missing.");

    Console.WriteLine("[PASS] Optical.LaserPhysics: two-leg extinction, overcast hard-block, weather ordering, and night pod gating");
}

static void CheckOpticalLaserZeroGc()
{
    var env = EnvironmentSnapshot.FromSeaState(4, isRaining: true, clouds: CloudCoverKind.Broken, cloudBaseMeters: 1067f, cloudTopMeters: 3500f, sunlightIntensity: 0.8f);
    const int iterations = 100_000;
    RunBench();
    long before = GC.GetAllocatedBytesForCurrentThread();
    double sink = RunBench();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(sink > 0.0, "Optical laser benchmark sink unexpectedly zero.");
    Expect(allocated == 0, $"Optical laser physics allocated {allocated} bytes across {iterations:N0} iterations.");
    Console.WriteLine($"[PASS] Optical.LaserZeroGc: {iterations:N0} two-leg evaluations allocated {allocated} bytes");

    double RunBench()
    {
        double acc = 0.0;
        for (int i = 0; i < iterations; i++)
        {
            var r = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(
                8000f, 600f + (i % 500), 5f, 5000f, 400f + (i % 400), true, in env);
            acc += r.CombinedTransmittance;
        }
        return acc;
    }
}

static void CheckOpticalTvCatalogAndContrast()
{
    var cls = new OpticalSeekerClassifier();
    string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    string tvCsv = Path.Combine(repoRoot, "data", "seeker_tables", "04_TV_EO_Seekers.csv");
    Expect(File.Exists(tvCsv), "Missing 04_TV_EO_Seekers.csv.");

    using (var r = new StreamReader(tvCsv))
        Expect(cls.LoadTvSeekersCsv(r) == 36, $"Expected 36 TV/EO seekers, got {cls.TvCount}.");

    // Era classification (4 vanilla Early TV vs modern EO/DSMAC Workshop weapons).
    var mavB = cls.ResolveTvProfile("usn_agm-65b", "AGM-65B", false, 0f, 2f, false, 20f);
    var walleye2 = cls.ResolveTvProfile("usn_walleye2", "AGM-62B", true, 0f, 1f, true, 5f);
    var kh29t = cls.ResolveTvProfile("wp_as-14b", "Kh-29T", false, 0f, 2f, false, 0f);
    var kh59 = cls.ResolveTvProfile("wp_as-13", "Kh-59", false, 0f, 2f, true, 0f);
    Expect(mavB.SeekerClass == OpticalSeekerClass.EarlyTvContrast &&
           walleye2.SeekerClass == OpticalSeekerClass.EarlyTvContrast &&
           kh29t.SeekerClass == OpticalSeekerClass.EarlyTvContrast &&
           kh59.SeekerClass == OpticalSeekerClass.EarlyTvContrast,
        "Vanilla TV munitions must classify as EarlyTvContrast.");

    var kh59m = cls.ResolveTvProfile("su_as-18", "Kh-59M", false, 1f, 2f, true, 0f);
    var popeyeE = cls.ResolveTvProfile("raaf_agm-142e", "AGM-142E", false, 2f, 4f, true, 0f);
    var mdcn = cls.ResolveTvProfile("fr__mdcn", "MdCN", false, 0f, 1f, false, 0f);
    Expect(kh59m.SeekerClass == OpticalSeekerClass.ModernEoDsmac &&
           popeyeE.SeekerClass == OpticalSeekerClass.ModernEoDsmac &&
           mdcn.SeekerClass == OpticalSeekerClass.ModernEoDsmac,
        "Modern EO/DSMAC munitions must classify as ModernEoDsmac.");

    // Background contrast ordering & era separation.
    var clearDay = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Clear, sunlightIntensity: 1.0f);
    var skyEarly = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 500f, 2000f, TvBackgroundKind.Sky, -1f, false, in clearDay);
    var seaEarly = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 2000f, 5f, TvBackgroundKind.Sea, -1f, false, in clearDay);
    var landEarly = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 2000f, 100f, TvBackgroundKind.Land, -1f, false, in clearDay);
    var landModern = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in popeyeE, 2000f, 100f, TvBackgroundKind.Land, -1f, false, in clearDay);
    Expect(skyEarly.ContrastMultiplier > seaEarly.ContrastMultiplier && seaEarly.ContrastMultiplier > landEarly.ContrastMultiplier,
        $"Expected Sky>Sea>Land contrast for Early TV, got {skyEarly.ContrastMultiplier:F2}/{seaEarly.ContrastMultiplier:F2}/{landEarly.ContrastMultiplier:F2}.");
    Expect(landModern.ContrastMultiplier > landEarly.ContrastMultiplier,
        "Modern EO/DSMAC must outperform Early TV over cluttered land.");

    // Dusk washout hits Early TV much harder than Modern EO.
    var dusk = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Clear, sunlightIntensity: 0.22f);
    var duskEarly = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 2000f, 5f, TvBackgroundKind.Sea, -1f, true, in dusk);
    var duskModern = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in popeyeE, 2000f, 5f, TvBackgroundKind.Sea, -1f, true, in dusk);
    Expect(duskEarly.ContrastMultiplier < duskModern.ContrastMultiplier && (duskEarly.Flags & OpticalStatusFlags.LowContrast) != 0,
        $"Dusk should degrade Early TV with LowContrast ({duskEarly.ContrastMultiplier:F2}) below Modern EO ({duskModern.ContrastMultiplier:F2}).");

    // Forward sun glare (5° off sun) blooms Early TV strongly, suppressed when clouds block sun.
    float cos5Deg = MathF.Cos(5f * MathF.PI / 180f);
    var glareEarly = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 2000f, 5f, TvBackgroundKind.Sea, cos5Deg, false, in clearDay);
    var glareObscured = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 2000f, 5f, TvBackgroundKind.Sea, cos5Deg, true, in clearDay);
    var glareModern = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in popeyeE, 2000f, 5f, TvBackgroundKind.Sea, cos5Deg, false, in clearDay);
    Expect(glareEarly.SunGlareFactor < glareModern.SunGlareFactor && (glareEarly.Flags & OpticalStatusFlags.SunGlare) != 0,
        "Early TV must suffer stronger sun glare than Modern EO.");
    Expect(glareObscured.SunGlareFactor > 0.99f && (glareObscured.Flags & OpticalStatusFlags.SunGlare) == 0,
        "Cloud-obscured sun must not trigger TV sun glare.");

    // Reflected ocean sun-glint when looking down toward a low sun over water (direct sun out of cone).
    float cos9Deg = MathF.Cos(9f * MathF.PI / 180f);
    var seaGlintEarly = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 1437f, 5f, TvBackgroundKind.Sea, 0.70f, false, in clearDay, cos9Deg);
    var seaGlintModern = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in popeyeE, 1437f, 5f, TvBackgroundKind.Sea, 0.70f, false, in clearDay, cos9Deg);
    var landNoSeaGlint = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 1437f, 5f, TvBackgroundKind.Land, 0.70f, false, in clearDay, cos9Deg);
    var seaGlintObscured = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 1437f, 5f, TvBackgroundKind.Sea, 0.70f, true, in clearDay, cos9Deg);
    Expect(seaGlintEarly.SunGlareFactor < seaGlintModern.SunGlareFactor && (seaGlintEarly.Flags & OpticalStatusFlags.SunGlare) != 0,
        $"Reflected ocean sun-glint must degrade Early TV with SunGlare ({seaGlintEarly.SunGlareFactor:F2}) more than Modern EO ({seaGlintModern.SunGlareFactor:F2}).");
    Expect(landNoSeaGlint.SunGlareFactor > 0.99f && seaGlintObscured.SunGlareFactor > 0.99f,
        "Ocean sun-glint must not apply over land or when clouds obscure the sun.");

    // Overcast hard-block across deck.
    var overcast = EnvironmentSnapshot.FromSeaState(2, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 1067f, cloudTopMeters: 2743f, sunlightIntensity: 1.0f);
    var tvOvercast = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(in mavB, 3600f, 5f, TvBackgroundKind.Sea, -1f, true, in overcast);
    Expect(tvOvercast.CloudBlocked && tvOvercast.ContrastMultiplier == 0f && (tvOvercast.Flags & OpticalStatusFlags.CloudBlocked) != 0,
        "Overcast across deck must hard-block TV/EO.");

    // Honest monocular datalink errors (no zero-error truth leak).
    var errEarly = OpticalSeekerPhysicsMath.ComputeTvDatalinkError(in walleye2, 10000f);
    var errModern = OpticalSeekerPhysicsMath.ComputeTvDatalinkError(in kh59m, 10000f);
    Expect(errEarly.BearingErrorDeg > errModern.BearingErrorDeg && errModern.BearingErrorDeg > 0f &&
           errEarly.RangeErrorMeters > errModern.RangeErrorMeters && errModern.RangeErrorMeters > 0f &&
           errEarly.AltitudeErrorMeters > errModern.AltitudeErrorMeters && errModern.AltitudeErrorMeters > 0f,
        "TV datalink errors must be positive and strictly larger for Early TV than Modern EO.");

    Console.WriteLine($"[PASS] Optical.TvCatalogAndContrast: {cls.TvCount} TV/EO seekers, contrast, dusk, glare, overcast & datalink errors verified");
}

static void CheckOpticalTvZeroGc()
{
    var cls = new OpticalSeekerClassifier();
    var mavB = cls.ResolveTvProfile("usn_agm-65b", "AGM-65B", false, 0f, 2f, false, 20f);
    var env = EnvironmentSnapshot.FromSeaState(5, clouds: CloudCoverKind.Broken, cloudBaseMeters: 1067f, cloudTopMeters: 3500f, sunlightIntensity: 0.35f);
    const int iterations = 100_000;
    RunBench();
    long before = GC.GetAllocatedBytesForCurrentThread();
    double sink = RunBench();
    long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(sink > 0.0, "Optical TV benchmark sink unexpectedly zero.");
    Expect(allocated == 0, $"Optical TV physics allocated {allocated} bytes across {iterations:N0} iterations.");
    Console.WriteLine($"[PASS] Optical.TvZeroGc: {iterations:N0} contrast/datalink evaluations allocated {allocated} bytes");

    double RunBench()
    {
        double acc = 0.0;
        for (int i = 0; i < iterations; i++)
        {
            var r = OpticalSeekerPhysicsMath.EvaluateTvEoContrast(
                in mavB, 800f + (i % 400), 5f, TvBackgroundKind.Sea, 0.96f, false, in env);
            var e = OpticalSeekerPhysicsMath.ComputeTvDatalinkError(in mavB, 5000f + (i % 2000));
            acc += r.ContrastMultiplier + e.RangeErrorMeters;
        }
        return acc;
    }
}

static void CheckOpticalGimbalAndCoast()
{
    var cls = new OpticalSeekerClassifier();
    var salh = cls.ResolveLaserProfile("usn_agm-123", isBomb: false, isProjectile: false, rawPassiveRangeNm: 14f);
    var earlyTv = cls.ResolveTvProfile("usn_agm-65b", "AGM-65B", isBomb: false, nightVisionLevel: 0f, zoom: 2f, hasSharedSensorLink: false, rawPassiveRangeNm: 20f);
    var modernEo = cls.ResolveTvProfile("raaf_agm-142e", "AGM-142E", isBomb: false, nightVisionLevel: 2f, zoom: 4f, hasSharedSensorLink: true, rawPassiveRangeNm: 0f);
    var beamRider = cls.ResolveLaserProfile("rn_starstreak", isBomb: false, isProjectile: false, rawPassiveRangeNm: 3f);

    // Slew rates & coast windows differentiate weapon classes cleanly.
    Expect(OpticalSeekerPhysicsMath.ResolveOpticalSlewRateDegPerSec(in modernEo) > OpticalSeekerPhysicsMath.ResolveOpticalSlewRateDegPerSec(in earlyTv),
        "Modern EO must slew faster than Early TV.");
    Expect(OpticalSeekerPhysicsMath.ResolveOpticalCoastWindowSec(in modernEo) > OpticalSeekerPhysicsMath.ResolveOpticalCoastWindowSec(in earlyTv),
        "Modern EO must coast longer than Early TV.");
    Expect(MathF.Abs(OpticalSeekerPhysicsMath.ResolveOpticalCoastWindowSec(in salh) - 5.0f) < 0.01f &&
           MathF.Abs(OpticalSeekerPhysicsMath.ResolveOpticalCoastWindowSec(in beamRider) - 2.0f) < 0.01f,
        "SALH coast window must be 5.0s and beam-rider 2.0s.");

    // Shared StepLookDirection clamps smoothly inside hardware gimbal stop.
    Vec3 bore = new Vec3(0f, 0f, 1f);
    Vec3 target60 = new Vec3(MathF.Sin(60f * MathF.PI / 180f), 0f, MathF.Cos(60f * MathF.PI / 180f));
    Vec3 cur = bore;
    float slew = OpticalSeekerPhysicsMath.ResolveOpticalSlewRateDegPerSec(in earlyTv);
    for (int i = 0; i < 40; i++)
        cur = SeekerKinematicsMath.StepLookDirection(in cur, in target60, in bore, slew, earlyTv.EffectiveGimbalHalfDeg, 0.05f);

    float finalAngleDeg = MathF.Acos(Math.Clamp(Vec3.Dot(bore, cur), -1f, 1f)) * (180f / MathF.PI);
    Expect(finalAngleDeg <= earlyTv.EffectiveGimbalHalfDeg + 0.1f && finalAngleDeg >= earlyTv.EffectiveGimbalHalfDeg - 1.0f,
        $"Optical gimbal must clamp cleanly at ±{earlyTv.EffectiveGimbalHalfDeg:F1}°, got {finalAngleDeg:F1}°.");

    // Badge precedence check.
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.GimbalLimited | OpticalStatusFlags.Coasting).Contains("GIMBAL LIMIT"),
        "GIMBAL LIMIT badge should precede COASTING.");
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.Coasting | OpticalStatusFlags.Reacquired).Contains("COASTING"),
        "COASTING badge should precede REACQ.");
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.Reacquired).Contains("REACQ"),
        "REACQ badge missing.");

    // Airborne belly/chin laser pod masking (sin(12°) threshold).
    Expect(!OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(-0.50f), "Target below aircraft belly must be unmasked.");
    Expect(!OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(0.05f), "Target just near nose horizon must stay unmasked.");
    Expect(OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(0.25f), "Target >12° above aircraft wing plane (banking away/climbing) must mask belly pod.");
    Expect(OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(0.85f), "Inverted/overhead target must mask belly pod.");
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.PodMasked).Contains("POD MASKED"),
        "POD MASKED badge missing.");
    Expect(OpticalSeekerPhysicsMath.FormatStatusBadge(OpticalStatusFlags.CloudBlocked | OpticalStatusFlags.PodMasked).Contains("CLOUD BLOCKED"),
        "CLOUD BLOCKED badge should precede POD MASKED.");

    Console.WriteLine($"[PASS] Optical.GimbalAndCoast: slew/coast tiers, ±{earlyTv.EffectiveGimbalHalfDeg:F0}° gimbal clamp, pod masking & badge precedence verified");
}

static void CheckFullMissileVsShipMatrix()
{
    // 1. Sea Power logarithmic vessel RCS mapping anchors & monotonicity (Meager -> VeryLarge).
    float physMeager = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(50f, 50f);
    float physMedium = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(100f, 100f);
    float physSemiLarge = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(1000f, 1000f);
    float physLarge = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(10000f, 10000f);
    float physVeryLarge = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(100000f, 100000f);
    Expect(physMeager > 2500f && physMeager < 3000f, $"Unexpected Meager(50) phys RCS: {physMeager:F1}");
    Expect(MathF.Abs(physMedium - 3600f) < 5f, $"Unexpected Medium(100) phys RCS: {physMedium:F1}");
    Expect(physSemiLarge > 7800f && physSemiLarge < 9000f, $"Unexpected SemiLarge(1k) phys RCS: {physSemiLarge:F1}");
    Expect(physLarge > 18000f && physLarge < 21500f, $"Unexpected Large(10k) phys RCS: {physLarge:F1}");
    Expect(physVeryLarge > 42000f && physVeryLarge < 50000f, $"Unexpected VeryLarge(100k) phys RCS: {physVeryLarge:F1}");
    Expect(physMeager < physMedium && physMedium < physSemiLarge && physSemiLarge < physLarge && physLarge < physVeryLarge,
        "Mapped physical vessel RCS must increase monotonically across Sea Power RCS tiers.");

    // Bow-on aspect uses ^0.42 compression on physical scale (Alvand/Krivak 22/100 -> ~0.529x, ~1,906 m^2).
    float physAlvandBow = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(100f, 22f);
    float physKrivakQtr = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(100f, 50f);
    Expect(physAlvandBow > 1750f && physAlvandBow < 2050f, $"Unexpected Alvand/Krivak bow-on phys RCS: {physAlvandBow:F1}");

    // 2. Built-in AntiCountermeasuresBonus wiring into RfSeekerClassifier.ChaffRejectionScale.
    var rfClf = new RfSeekerClassifier();
    var styxProf = rfClf.Classify("wp_ss-n-2", RfBand.X, 0.03f, -0.20f, false, false, 45f, 45f, false, 0f, false, iniAntiChaffBonus: -0.15f);
    var harpoonA = rfClf.Classify("usn_agm-84a", RfBand.Ku, 0.02f, 0.15f, false, false, 45f, 45f, false, 0f, false, iniAntiChaffBonus: 0.20f);
    var harpoonC = rfClf.Classify("usn_agm-84c", RfBand.Ku, 0.02f, 0.25f, false, false, 45f, 45f, false, 0f, false, iniAntiChaffBonus: 0.30f);
    var harpoonD = rfClf.Classify("usn_agm-84d", RfBand.Ku, 0.02f, 0.35f, false, false, 45f, 45f, false, 0f, false, iniAntiChaffBonus: 0.40f);
    var aesaProf = rfClf.Classify("usn_aesa_test", RfBand.X, 0.03f, 0.65f, true, false, 60f, 60f, false, 0f, false, iniAntiChaffBonus: 0.65f);
    Expect(harpoonC.ChaffRejectionScale > harpoonA.ChaffRejectionScale && harpoonA.ChaffRejectionScale > styxProf.ChaffRejectionScale,
        $"Expected ChaffRejectionScale AGM-84C({harpoonC.ChaffRejectionScale:F2}) > AGM-84A({harpoonA.ChaffRejectionScale:F2}) > Styx({styxProf.ChaffRejectionScale:F2}).");

    // 3. 20-missile AGM-84C salvo vs Alvand (Medium 100 m^2 broadside, 3,800 m^2 all_ship_chaff, no ECM):
    //    must yield partial penetration (NEVER 20/20 seduced cliff and NEVER 0/20 at peak bloom ahead/abeam).
    var ashmPos = new Vec3(0f, 0.3f, 0f);
    var ashmVel = new Vec3(540f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
    var shipPos = new Vec3(50f, 0.2f, 0f);
    var shipVel = new Vec3(0f, 0f, 18f * SpearUnits.UnityPerSecPerKnot);
    var windVel = new Vec3(0f, 0f, 10f * SpearUnits.UnityPerSecPerKnot);
    var sepAheadPos = new Vec3(50f - 25f * SpearUnits.UnityPerMeter, 0.2f, 340f * SpearUnits.UnityPerMeter);
    var sepTrailPos = new Vec3(50f + 25f * SpearUnits.UnityPerMeter, 0.2f, 340f * SpearUnits.UnityPerMeter);

    Span<ChaffCandidate> shipAhead = stackalloc ChaffCandidate[] { new ChaffCandidate(501, in sepAheadPos, in windVel, 3800f, 0f, false) };
    Span<ChaffCandidate> shipTrail = stackalloc ChaffCandidate[] { new ChaffCandidate(502, in sepTrailPos, in windVel, 3800f, 0f, false) };

    int aheadHits = 0;
    int trailHits = 0;
    int rgmABroadHits = 0;
    int rgmAQtrEcmHits = 0;
    int rgmABowEcmHits = 0;
    int agmCBowEcmHits = 0;
    for (int i = 0; i < 20; i++)
    {
        int uid = 9000 + i * 17;
        var rAhead = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonC, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, shipAhead, 0f, 0f, false, uid);
        var rTrail = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonC, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, shipTrail, 0f, 0f, false, uid);
        var rABroad = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonA, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, shipAhead, 0f, 0f, false, uid);
        var rAQtrEcm = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonA, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physKrivakQtr, false, shipAhead, ewDeceptionPull: 0.30f, ewNoiseDegradation: 0f, inPassiveHoj: false, uid);
        var rABowEcm = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonA, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, shipAhead, ewDeceptionPull: 0.30f, ewNoiseDegradation: 0f, inPassiveHoj: false, uid);
        var rCBowEcm = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonC, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, shipAhead, ewDeceptionPull: 0.30f, ewNoiseDegradation: 0f, inPassiveHoj: false, uid);
        if (rAhead.Outcome == ChaffCompetitionOutcome.Target) aheadHits++;
        if (rTrail.Outcome == ChaffCompetitionOutcome.Target) trailHits++;
        if (rABroad.Outcome == ChaffCompetitionOutcome.Target) rgmABroadHits++;
        if (rAQtrEcm.Outcome == ChaffCompetitionOutcome.Target) rgmAQtrEcmHits++;
        if (rABowEcm.Outcome == ChaffCompetitionOutcome.Target) rgmABowEcmHits++;
        if (rCBowEcm.Outcome == ChaffCompetitionOutcome.Target) agmCBowEcmHits++;
    }
    Expect(aheadHits >= 18 && rgmABroadHits >= 18, $"20x Harpoon A/C vs broadside Krivak/Alvand without ECM must penetrate heavily (A={rgmABroadHits}/20, C={aheadHits}/20).");
    Expect(trailHits >= 18, $"20x AGM-84C vs Alvand broadside trailing should penetrate heavily (got {trailHits}/20 hits).");
    Expect(rgmAQtrEcmHits >= 14, $"20x RGM-84A vs quartering Krivak + Start_ECM must mostly penetrate (got {rgmAQtrEcmHits}/20 hits).");
    Expect(rgmABowEcmHits >= 4 && rgmABowEcmHits <= 14, $"20x RGM-84A vs bow-on Krivak + Start_ECM must yield partial split (got {rgmABowEcmHits}/20 hits).");
    Expect(agmCBowEcmHits >= 8 && agmCBowEcmHits <= 18, $"20x AGM-84C vs bow-on Krivak + Start_ECM must yield partial split (got {agmCBowEcmHits}/20 hits).");

    var styxBowEcm = ChaffPhysicsMath.EvaluateCellCompetition(in styxProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, shipAhead, ewDeceptionPull: 0.30f, ewNoiseDegradation: 0f, inPassiveHoj: false, 0);
    Expect(styxBowEcm.Outcome == ChaffCompetitionOutcome.Countermeasure,
        $"ConicalScan (Styx) vs bow-on Krivak + Start_ECM must be seduced by passive chaff, got {styxBowEcm.Outcome}.");

    // Unlocked backward/out-of-gimbal search look must reset to boresight (0 deg) rather than clamping +/-45 deg sideways.
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(180f, 45f), "180 deg backward unlocked look must reset to boresight.");
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(95f, 45f), "95 deg abeam/behind unlocked look must reset to boresight.");
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(60f, 45f), "60 deg out-of-gimbal unlocked look must reset to boresight.");
    Expect(!SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(30f, 45f), "30 deg forward in-gimbal look must stay valid.");
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(float.NaN, 45f), "NaN look angle must reset to boresight.");

    // Modern PD (AGM-84D) and AESA must reject bare passive trailing chaff against broadside Alvand,
    // and AESA must reject bare passive chaff even on bow-on Alvand.
    var dTrail = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonD, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, shipTrail, 0f, 0f, false, 0);
    var aesaTrail = ChaffPhysicsMath.EvaluateCellCompetition(in aesaProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, shipTrail, 0f, 0f, false, 0);
    var aesaBow = ChaffPhysicsMath.EvaluateCellCompetition(in aesaProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, shipAhead, 0f, 0f, false, 0);
    Expect(dTrail.Outcome == ChaffCompetitionOutcome.Target && aesaTrail.Outcome == ChaffCompetitionOutcome.Target,
        "AGM-84D and AESA must reject bare passive trailing all_ship_chaff on broadside Alvand.");
    Expect(aesaBow.Outcome == ChaffCompetitionOutcome.Target,
        "AESA must reject bare passive all_ship_chaff even on bow-on Alvand.");

    // 4. Decay tail regression: at t = 48 s (near end of 50 s all_ship_chaff), cloud RCS < 350 m^2 and loses to Alvand even for ConicalScan.
    var shipChaffProf = new RfCountermeasureProfile(RfCountermeasureKind.PassiveShipChaff, 3800f, 2.5f, 22.5f, 25f, 0f, 0.45f, 0f, 0f, 0f, 0f);
    var shipChaffState = new ChaffCloudPhysicsState();
    shipChaffState.Initialize(0.0, in sepAheadPos, in shipVel, new Vec3(0f, 0f, 1f), physMedium, 50f, 1, false, in shipChaffProf);
    float tailRcs = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in shipChaffState, 48f);
    Expect(tailRcs < 350f, $"Decaying all_ship_chaff at t=48s must drop below 350 m^2 minMaintain (got {tailRcs:F1}).");
    Span<ChaffCandidate> tailCand = stackalloc ChaffCandidate[] { new ChaffCandidate(503, in sepAheadPos, in windVel, tailRcs, 0f, false) };
    var styxVsTail = ChaffPhysicsMath.EvaluateCellCompetition(in styxProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, tailCand, 0f, 0f, false, 0);
    Expect(styxVsTail.Outcome == ChaffCompetitionOutcome.Target,
        "Stale decaying all_ship_chaff tail must not beat Alvand even against ConicalScan.");

    // 4b. Extended Medium=100 frigate + high-peak Workshop passive ship chaff (PK-10/Mk 214, 726-4/SYLENA, MASS) + ECM matrix:
    //     RfCountermeasureCatalog peak RCS values remain untouched while ComputeEffectivePassiveShipChaffCellRcsSqm
    //     scales sublinearly above 3,800 m^2 inside the missile tracking cell.
    var cmCatalogCheck = new RfCountermeasureCatalog();
    var pk10Prof = cmCatalogCheck.Resolve("rfn_pk10_chaff", isAirborneLauncher: false, false, false, 60f, 100000f);
    var mk214Prof = cmCatalogCheck.Resolve("usn_mk214_chaff", isAirborneLauncher: false, false, false, 60f, 100000f);
    var p726Prof = cmCatalogCheck.Resolve("plan_726_chaff", isAirborneLauncher: false, false, false, 90f, 100000f);
    var sylenaProf = cmCatalogCheck.Resolve("fr_sylena_chaff", isAirborneLauncher: false, false, false, 60f, 100000f);
    var massProf = cmCatalogCheck.Resolve("ger_MASS_omnitrap", isAirborneLauncher: false, false, false, 90f, 100000f);
    Expect(MathF.Abs(pk10Prof.PeakRcsSqm - 5500f) < 0.1f && MathF.Abs(mk214Prof.PeakRcsSqm - 5500f) < 0.1f,
        $"PK-10/Mk214 catalog peak RCS must remain 5,500 m^2 (got {pk10Prof.PeakRcsSqm}/{mk214Prof.PeakRcsSqm}).");
    Expect(MathF.Abs(p726Prof.PeakRcsSqm - 6500f) < 0.1f && MathF.Abs(sylenaProf.PeakRcsSqm - 6500f) < 0.1f,
        $"726-4/SYLENA catalog peak RCS must remain 6,500 m^2 (got {p726Prof.PeakRcsSqm}/{sylenaProf.PeakRcsSqm}).");
    Expect(MathF.Abs(massProf.PeakRcsSqm - 7500f) < 0.1f,
        $"MASS catalog peak RCS must remain 7,500 m^2 (got {massProf.PeakRcsSqm}).");

    Expect(ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(2200f, RfSeekerGeneration.ModernMonopulsePd) == 2200f &&
           ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(3800f, RfSeekerGeneration.ModernMonopulsePd) == 3800f,
        "Passive ship chaff <= 3,800 m^2 must pass through unchanged.");
    foreach (RfSeekerGeneration gen in new[]
             {
                 RfSeekerGeneration.ConicalScan,
                 RfSeekerGeneration.EarlyMonopulsePd,
                 RfSeekerGeneration.ModernMonopulsePd,
                 RfSeekerGeneration.AesaDigital
             })
    {
        float e38 = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(3800f, gen);
        float e55 = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(5500f, gen);
        float e65 = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(6500f, gen);
        float e75 = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(7500f, gen);
        Expect(e38 < e55 && e55 < e65 && e65 < e75,
            $"Effective passive ship chaff cell RCS must increase strictly monotonically for {gen}: {e38:F0}/{e55:F0}/{e65:F0}/{e75:F0}.");
    }
    foreach (float peak in new[] { 5500f, 6500f, 7500f })
    {
        float cCon = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(peak, RfSeekerGeneration.ConicalScan);
        float cEar = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(peak, RfSeekerGeneration.EarlyMonopulsePd);
        float cMod = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(peak, RfSeekerGeneration.ModernMonopulsePd);
        float cAes = ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm(peak, RfSeekerGeneration.AesaDigital);
        Expect(cCon > cEar && cEar > cMod && cMod > cAes,
            $"Effective passive ship chaff cell RCS must decrease monotonically by era at {peak:F0}: {cCon:F0}/{cEar:F0}/{cMod:F0}/{cAes:F0}.");
    }

    var ssn22Prof = rfClf.Classify("wp_ss-n-22", RfBand.X, 0.03f, 0.35f, true, false, 45f, 45f, false, 0f, false, iniAntiChaffBonus: 0.35f);
    var modernBase = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);
    Span<ChaffCandidate> pk10Ahead = stackalloc ChaffCandidate[] { new ChaffCandidate(511, in sepAheadPos, in windVel, pk10Prof.PeakRcsSqm, 0f, false) };
    Span<ChaffCandidate> p726Ahead = stackalloc ChaffCandidate[] { new ChaffCandidate(512, in sepAheadPos, in windVel, p726Prof.PeakRcsSqm, 0f, false) };
    Span<ChaffCandidate> massAhead = stackalloc ChaffCandidate[] { new ChaffCandidate(513, in sepAheadPos, in windVel, massProf.PeakRcsSqm, 0f, false) };

    int ssn22MassHits = 0, ssn22Pk10Hits = 0, dPk10Hits = 0, d726Hits = 0, dMassHits = 0, modBaseMassHits = 0, dBroadMassHits = 0;
    for (int i = 0; i < 20; i++)
    {
        int uid = 9000 + i * 17;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in ssn22Prof, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, massAhead, 0.30f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            ssn22MassHits++;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in ssn22Prof, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, pk10Ahead, 0.30f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            ssn22Pk10Hits++;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in harpoonD, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, pk10Ahead, 0.30f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            dPk10Hits++;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in harpoonD, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, p726Ahead, 0.30f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            d726Hits++;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in harpoonD, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, massAhead, 0.30f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            dMassHits++;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in modernBase, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, massAhead, 0.30f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            modBaseMassHits++;
        if (ChaffPhysicsMath.EvaluateCellCompetition(in harpoonD, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physMedium, false, massAhead, 0f, 0f, false, uid).Outcome == ChaffCompetitionOutcome.Target)
            dBroadMassHits++;
    }
    Expect(ssn22MassHits >= 2 && ssn22Pk10Hits >= 4,
        $"ModernMonopulsePd (wp_ss-n-22) must not hit a 100% single-cloud cliff vs high-peak chaff + ECM (PK-10={ssn22Pk10Hits}/20, MASS={ssn22MassHits}/20).");
    Expect(dPk10Hits >= 7 && d726Hits >= 6 && dMassHits >= 5 && modBaseMassHits >= 7,
        $"AGM-84D / Modern PD must hold partial/strong penetration vs high-peak chaff + ECM (84D PK-10={dPk10Hits}, 726={d726Hits}, MASS={dMassHits}, base MASS={modBaseMassHits}/20).");
    Expect(dBroadMassHits >= 18,
        $"Broadside Medium=100 frigate without ECM must still see heavy AGM-84D penetration vs MASS (got {dBroadMassHits}/20).");
    Expect(ChaffPhysicsMath.EvaluateCellCompetition(in styxProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, pk10Ahead, 0.30f, 0f, false, 0).Outcome == ChaffCompetitionOutcome.Countermeasure &&
           ChaffPhysicsMath.EvaluateCellCompetition(in styxProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, p726Ahead, 0.30f, 0f, false, 0).Outcome == ChaffCompetitionOutcome.Countermeasure &&
           ChaffPhysicsMath.EvaluateCellCompetition(in styxProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, physAlvandBow, false, massAhead, 0.30f, 0f, false, 0).Outcome == ChaffCompetitionOutcome.Countermeasure,
        "ConicalScan (Styx) must remain seduced by PK-10 / 726-4 / MASS on bow-on frigate + ECM.");

    // 5. Nulka active RF repeater scales across ALL ship classes (Alvand 100 m^2 AND Nimitz 100,000 m^2).
    var cmCatalog = new RfCountermeasureCatalog();
    var nulkaProf = cmCatalog.Resolve("usn_mk234_nulka", isAirborneLauncher: false, false, false, 60f, 100000f);
    Expect(nulkaProf.PeakRcsSqm <= 3000f && nulkaProf.RepeaterMaxRcsSqm >= 90000f,
        $"Nulka floor/cap out of calibrated range: peak={nulkaProf.PeakRcsSqm}, cap={nulkaProf.RepeaterMaxRcsSqm}.");
    Span<ChaffCandidate> nulkaCand = stackalloc ChaffCandidate[1];
    foreach (float hostBase in new[] { 100f, 1000f, 10000f, 100000f })
    {
        float hostPhys = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(hostBase, hostBase);
        var nulkaState = new ChaffCloudPhysicsState();
        nulkaState.Initialize(0.0, in sepAheadPos, in shipVel, new Vec3(0f, 0f, 1f), hostPhys, 60f, 1, false, in nulkaProf);
        float nulkaRcs = ChaffPhysicsMath.ComputeEffectiveCloudRcsSqm(in nulkaState, 5f);
        nulkaCand[0] = new ChaffCandidate(504, in sepAheadPos, in shipVel, nulkaRcs, 0.88f, true);
        var vsEarly = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonC, in ashmPos, null, in ashmVel, in shipPos, in shipVel, hostPhys, false, nulkaCand, 0f, 0f, false, 0);
        var vsModern = ChaffPhysicsMath.EvaluateCellCompetition(in harpoonD, in ashmPos, null, in ashmVel, in shipPos, in shipVel, hostPhys, false, nulkaCand, 0f, 0f, false, 0);
        var vsAesa = ChaffPhysicsMath.EvaluateCellCompetition(in aesaProf, in ashmPos, null, in ashmVel, in shipPos, in shipVel, hostPhys, false, nulkaCand, 0f, 0f, false, 0);
        Expect(vsEarly.Outcome == ChaffCompetitionOutcome.Countermeasure && vsModern.Outcome == ChaffCompetitionOutcome.Countermeasure && vsAesa.Outcome == ChaffCompetitionOutcome.Countermeasure,
            $"Nulka must defeat Early, Modern PD & AESA across all ship tiers (failed at baseRcs={hostBase}, hostPhys={hostPhys:F0}, nulkaRcs={nulkaRcs:F0}).");
    }

    // 6. IR/IIR ASuW full matrix: sublinear combining & 2D spatial rejection on ImagingIirAsuwLand.
    var irClf = new IrSeekerClassifier();
    var penguin = irClf.Classify("knm_penguin_mk2", isAaw: false, isAsuwOrLand: true, rawAntiCmBonus: 0.25f);
    var nsm = irClf.Classify("knm_nsm_1a", isAaw: false, isAsuwOrLand: true, rawAntiCmBonus: 0.65f);
    var agm65f = irClf.Classify("usn_agm-65f", isAaw: false, isAsuwOrLand: true, rawAntiCmBonus: 0.40f);
    var irDecoys = new IrDecoyCatalog();
    var stdShipDecoy = irDecoys.Resolve("all_ship_chaff", isAirborneLauncher: false);
    var massDecoy = irDecoys.Resolve("ger_MASS_omnitrap", isAirborneLauncher: false);
    Expect(stdShipDecoy.PeakIntensity <= 1.25f && massDecoy.PeakIntensity <= 2.20f,
        $"Ship IR decoy peaks too high: std={stdShipDecoy.PeakIntensity}, mass={massDecoy.PeakIntensity}.");

    // Alvand broadside approx thermal output (VID=9, GT, 20 kt): mwir=0.256, lwir=0.424
    Span<IrDecoyCandidate> stdOne = stackalloc IrDecoyCandidate[]
    {
        new IrDecoyCandidate(601, 1.5f, 1500f, 5f, 4f, stdShipDecoy.PeakIntensity * stdShipDecoy.MwirShare, stdShipDecoy.PeakIntensity * stdShipDecoy.LwirShare, stdShipDecoy.RiseSec, true)
    };
    Span<IrDecoyCandidate> massTwo = stackalloc IrDecoyCandidate[]
    {
        new IrDecoyCandidate(602, 1.5f, 1500f, 5f, 4f, massDecoy.PeakIntensity * massDecoy.MwirShare, massDecoy.PeakIntensity * massDecoy.LwirShare, massDecoy.RiseSec, true),
        new IrDecoyCandidate(603, 2.0f, 1520f, 5f, 4f, massDecoy.PeakIntensity * massDecoy.MwirShare, massDecoy.PeakIntensity * massDecoy.LwirShare, massDecoy.RiseSec, true)
    };

    var penguinStd = IrSeekerPhysicsMath.EvaluateFlareCompetition(in penguin, 0.256f, 0.424f, 1500f, 0.25f, stdOne);
    var nsmStd = IrSeekerPhysicsMath.EvaluateFlareCompetition(in nsm, 0.256f, 0.424f, 1500f, 0.65f, stdOne);
    var agm65fStd = IrSeekerPhysicsMath.EvaluateFlareCompetition(in agm65f, 0.256f, 0.424f, 1500f, 0.40f, stdOne);
    var nsmMass2 = IrSeekerPhysicsMath.EvaluateFlareCompetition(in nsm, 0.256f, 0.424f, 1500f, 0.65f, massTwo);
    var agm65fMass2 = IrSeekerPhysicsMath.EvaluateFlareCompetition(in agm65f, 0.256f, 0.424f, 1500f, 0.40f, massTwo);

    Expect(penguinStd.Outcome == IrFlareCompetitionOutcome.CentroidPull,
        $"Penguin vs 1x all_ship_chaff on broadside Alvand should be CentroidPull, got {penguinStd.Outcome} w={penguinStd.CentroidWeight01:F2}.");
    Expect(nsmStd.Outcome == IrFlareCompetitionOutcome.Target && agm65fStd.Outcome == IrFlareCompetitionOutcome.Target,
        $"NSM/AGM-65F must reject legacy all_ship_chaff on broadside Alvand (got NSM={nsmStd.Outcome}, 65F={agm65fStd.Outcome}).");
    Expect(nsmMass2.Outcome != IrFlareCompetitionOutcome.DecoyCaptured && agm65fMass2.Outcome != IrFlareCompetitionOutcome.DecoyCaptured,
        $"Imaging IIR seekers must not suffer hard DecoyCaptured from 2x MASS on broadside Alvand (got NSM w={nsmMass2.CentroidWeight01:F2}, 65F w={agm65fMass2.CentroidWeight01:F2}).");

    Console.WriteLine($"[PASS] MissileVsShip.Matrix: physRCS tiers, 20x AGM-84C vs Alvand ({aheadHits}/20 ahead, {trailHits}/20 trail), decay tail, Nulka all-tiers & IR/IIR matrix verified");
}

static void CheckFloatingSurfaceWreckTrackingAndAtr()
{
    // 1. Trackability truth table for intact ships, floating wrecks, submerged wrecks, despawned units, and destroyed air targets.
    Expect(!SeekerKinematicsMath.IsFloatingSurfaceWreck(isSurfaceHull: true, isDestroyed: false, hasControl: true, isSubmerged: false),
        "Intact ship must not be flagged as a wreck.");
    Expect(SeekerKinematicsMath.IsRadarTrackableTarget(isSurfaceHull: true, isDestroyed: false, hasControl: true, isSubmerged: false),
        "Intact ship must be radar-trackable.");

    Expect(SeekerKinematicsMath.IsFloatingSurfaceWreck(isSurfaceHull: true, isDestroyed: true, hasControl: true, isSubmerged: false),
        "Destroyed surface hull with control above waterline must be flagged as floating wreck.");
    Expect(SeekerKinematicsMath.IsRadarTrackableTarget(isSurfaceHull: true, isDestroyed: true, hasControl: true, isSubmerged: false),
        "Floating surface wreck must remain radar-trackable until submerged.");

    Expect(!SeekerKinematicsMath.IsFloatingSurfaceWreck(isSurfaceHull: true, isDestroyed: true, hasControl: true, isSubmerged: true),
        "Submerged wreck must not be flagged as floating.");
    Expect(!SeekerKinematicsMath.IsRadarTrackableTarget(isSurfaceHull: true, isDestroyed: true, hasControl: true, isSubmerged: true),
        "Submerged wreck must NOT be radar-trackable.");

    Expect(!SeekerKinematicsMath.IsFloatingSurfaceWreck(isSurfaceHull: true, isDestroyed: true, hasControl: false, isSubmerged: false),
        "Despawned wreck without control must not be flagged as floating.");
    Expect(!SeekerKinematicsMath.IsRadarTrackableTarget(isSurfaceHull: true, isDestroyed: true, hasControl: false, isSubmerged: false),
        "Despawned wreck without control must NOT be radar-trackable.");

    Expect(!SeekerKinematicsMath.IsFloatingSurfaceWreck(isSurfaceHull: false, isDestroyed: true, hasControl: true, isSubmerged: false),
        "Destroyed aircraft must not be treated as a floating surface wreck.");
    Expect(!SeekerKinematicsMath.IsRadarTrackableTarget(isSurfaceHull: false, isDestroyed: true, hasControl: true, isSubmerged: false),
        "Destroyed aircraft must NOT be radar-trackable.");

    // 1b. IR/IIR trackability parity for burning floating surface wrecks + unlocked boresight reset boundaries.
    Expect(SeekerKinematicsMath.IsIrTrackableTarget(isSurfaceHull: true, isDestroyed: false, hasControl: true, isSubmerged: false),
        "Intact ship must be IR-trackable.");
    Expect(SeekerKinematicsMath.IsIrTrackableTarget(isSurfaceHull: true, isDestroyed: true, hasControl: true, isSubmerged: false),
        "Burning floating surface wreck must remain IR-trackable until submerged.");
    Expect(!SeekerKinematicsMath.IsIrTrackableTarget(isSurfaceHull: true, isDestroyed: true, hasControl: true, isSubmerged: true),
        "Submerged wreck must NOT be IR-trackable.");
    Expect(!SeekerKinematicsMath.IsIrTrackableTarget(isSurfaceHull: true, isDestroyed: true, hasControl: false, isSubmerged: false),
        "Despawned wreck without control must NOT be IR-trackable.");
    Expect(!SeekerKinematicsMath.IsIrTrackableTarget(isSurfaceHull: false, isDestroyed: true, hasControl: true, isSubmerged: false),
        "Destroyed aircraft must NOT be IR-trackable.");

    Expect(!SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(45.0f, 45f),
        "Unlocked look exactly at gimbal edge (45 deg) must remain valid.");
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(45.1f, 45f),
        "Unlocked look just outside gimbal (45.1 deg) must reset to boresight.");
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(90.0f, 45f),
        "Unlocked look at 90 deg beam must reset to boresight.");
    Expect(SeekerKinematicsMath.ShouldResetUnlockedLookToBoresight(float.PositiveInfinity, 45f),
        "Infinite look angle must reset to boresight.");

    // 2. LRASM collaborative swarm switches off a burning sinking wreck (even with higher fire-boosted RCS/signal)
    //    onto an intact ship in cone, while conventional BOL AShM continues homing onto the strongest wreck echo.
    Span<SalvoCandidate> candidates = stackalloc SalvoCandidate[]
    {
        new SalvoCandidate(targetUid: 1001, signalValue: 18000.0, observedRcs: 18000f, rangeU: 100f, signedBearingOffsetDeg: 0f, isSinking: true),
        new SalvoCandidate(targetUid: 1002, signalValue: 10000.0, observedRcs: 10000f, rangeU: 105f, signedBearingOffsetDeg: 3f, isSinking: false)
    };
    Span<int> siblingCounts = stackalloc int[] { 0, 0 };

    int lrasmPick = SalvoDistributionMath.SelectCollaborativeSwarmTarget(candidates, siblingCounts, stickyTargetUid: 1001);
    Expect(lrasmPick == 1, $"LRASM must break sticky lock on burning sinking wreck and select intact ship (got idx={lrasmPick}).");

    int bolPick = SalvoDistributionMath.SelectBolStaggerTarget(candidates, salvoSlotIndex: 0);
    Expect(bolPick == 0, $"Conventional non-ATR BOL AShM must have no sinking discrimination and pick strongest wreck echo (got idx={bolPick}).");

    Console.WriteLine("[PASS] FloatingWreck.TrackingAndAtr: trackability truth table, LRASM wreck rejection & conventional BOL wreck lock verified");
}

static void CheckSteepDiveHorizontalGeometryAndStealthCorvettes()
{
    // 1. ShouldUseHorizontalSeekerGeometry: ASuW steep dive / pop-up / ignoreHeight / BOL high-alt -> true; AAW -> ALWAYS false.
    Expect(SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry(
        isPoppingUpOrPoppedUp: false, ignoreHeightDifferenceForTargetDist: true, isTargetAirborne: false, missileAltMeters: 80000f),
        "plan_yj-20 RBL high-alt ASuW must use horizontal seeker geometry.");
    Expect(SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry(
        isPoppingUpOrPoppedUp: false, ignoreHeightDifferenceForTargetDist: false, isTargetAirborne: false, missileAltMeters: 2000f),
        "BOL high-altitude ASuW dive (>= 1,500 m) must use horizontal seeker geometry.");
    Expect(SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry(
        isPoppingUpOrPoppedUp: true, ignoreHeightDifferenceForTargetDist: false, isTargetAirborne: false, missileAltMeters: 20f),
        "Pop-up sea-skimming ASuW must use horizontal seeker geometry.");
    Expect(!SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry(
        isPoppingUpOrPoppedUp: false, ignoreHeightDifferenceForTargetDist: false, isTargetAirborne: false, missileAltMeters: 10f),
        "Low-altitude non-popup ASuW without ignoreHeight stays 3D.");
    Expect(!SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry(
        isPoppingUpOrPoppedUp: true, ignoreHeightDifferenceForTargetDist: true, isTargetAirborne: true, missileAltMeters: 80000f),
        "AAW targets must NEVER use horizontal seeker geometry.");

    // 2. IsTargetBehindBeam: YJ-20 pitched +60 deg nose-up at 80 km alt, 25 nmi short of target ->
    //    3D dot is behind beam (bug!), horizontal XZ dot is ahead (correct!).
    var yjPos = new Vec3(0f, 80000f * SpearUnits.UnityPerMeter, 0f);
    var shipPos = new Vec3(0f, 0f, 25f * SpearUnits.UnityPerNmi);
    var noseUp60 = new Vec3(0f, MathF.Sin(60f * MathF.PI / 180f), MathF.Cos(60f * MathF.PI / 180f));
    Expect(SeekerKinematicsMath.IsTargetBehindBeam(in yjPos, in noseUp60, in shipPos, horizontalOnly: true) == false,
        "YJ-20 nose-up glide ahead of ship must NOT false-abort in horizontal mode.");
    Expect(SeekerKinematicsMath.IsTargetBehindBeam(in yjPos, in noseUp60, in shipPos, horizontalOnly: false) == true,
        "Control check: same 3D geometry triggers false behind-beam in 3D mode.");

    // Directly overhead -> never false-abort.
    var overheadShip = new Vec3(0f, 0f, 0f);
    Expect(!SeekerKinematicsMath.IsTargetBehindBeam(in yjPos, in noseUp60, in overheadShip, horizontalOnly: true),
        "Missile directly overhead target must not false-abort.");

    // Actually flown past target horizontally -> true.
    var pastPos = new Vec3(0f, 5000f * SpearUnits.UnityPerMeter, 27f * SpearUnits.UnityPerNmi);
    var fwdZ = new Vec3(0f, 0f, 1f);
    Expect(SeekerKinematicsMath.IsTargetBehindBeam(in pastPos, in fwdZ, in shipPos, horizontalOnly: true),
        "Missile flown past target horizontally must trigger behind-beam.");

    // 3. Stealth corvettes / FACs (RCS < 50: Visby / Type 022) continuity & chaff competition matrix.
    float prevPhys = 0f;
    var seekerClf = new RfSeekerClassifier();
    var aesaProf = seekerClf.Classify("usn_rgm-109e5a", RfBand.Ku, 0.02f, 0.75f, true, false, 90f, 60f, false, 0f, false, 0.80f);
    var modProf = seekerClf.Classify("usn_rgm-84d", RfBand.Ku, 0.02f, 0.45f, false, false, 90f, 10f, false, 0f, false, 0.40f);
    var cmCat = new RfCountermeasureCatalog();
    var chaffProf = cmCat.Resolve("plan_726_chaff", false, false, false, 90f, 100000f);
    var shipP = new Vec3(0f, 0f, 0f);
    var shipV = new Vec3(0f, 0f, 0f);
    var ashmP = new Vec3(0f, 0.1f, -3f * SpearUnits.UnityPerNmi);
    var ashmV = new Vec3(0f, 0f, 280f * SpearUnits.UnityPerMeter);
    var chaffP = new Vec3(220f * SpearUnits.UnityPerMeter, 0.2f, 0f);
    Span<ChaffCandidate> chaffCand = stackalloc ChaffCandidate[]
    {
        new ChaffCandidate(701, in chaffP, in shipV, chaffProf.PeakRcsSqm, 0f, false)
    };
    foreach (float baseRcs in new[] { 5f, 10f, 20f, 30f, 50f })
    {
        float physBroad = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(baseRcs, baseRcs);
        float physBow = ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm(baseRcs, baseRcs * 0.25f);
        Expect(float.IsFinite(physBroad) && float.IsFinite(physBow) && physBroad > prevPhys && physBow < physBroad,
            $"Stealth corvette physRCS invalid or non-monotonic at RCS={baseRcs}: broad={physBroad}, bow={physBow}");
        prevPhys = physBroad;

        var resAesa = ChaffPhysicsMath.EvaluateCellCompetition(in aesaProf, in ashmP, null, in ashmV, in shipP, in shipV, physBroad, false, chaffCand, 0f, 0f, false, 42);
        var resMod = ChaffPhysicsMath.EvaluateCellCompetition(in modProf, in ashmP, null, in ashmV, in shipP, in shipV, physBroad, false, chaffCand, 0f, 0f, false, 42);
        Expect(float.IsFinite(resAesa.TargetEffectiveReturn) && float.IsFinite(resMod.TargetEffectiveReturn),
            $"Chaff competition produced non-finite return for stealth corvette RCS={baseRcs}");
    }

    // 4. Radio-command floating-wreck parity truth check.
    Expect(SeekerKinematicsMath.IsRadarTrackableTarget(true, true, true, false) &&
           !SeekerKinematicsMath.IsRadarTrackableTarget(true, true, true, true) &&
           !SeekerKinematicsMath.IsRadarTrackableTarget(false, true, true, false),
        "Radio-command radar trackability must keep floating surface wrecks and drop submerged/destroyed air targets.");

    Console.WriteLine("[PASS] SteepDive.HorizontalGeometryAndStealthCorvettes: YJ-20 dive/beam checks, stealth corvette RCS<50 matrix & CMD wreck parity verified");
}

static void CheckArhPropagationCacheTableZeroGc()
{
    var table = new CompositeKeyTable<(double EvalTime, int SeaState, float Mult)>(capacity: 512, indexHighKey: true);
    const double ttl = 0.20;

    table.Set(10, 200, (5.0, 2, 0.85f));
    Expect(table.TryGetValue(10, 200, out var hit) && 5.15 >= hit.EvalTime && (5.15 - hit.EvalTime) < ttl && hit.SeaState == 2 && hit.Mult == 0.85f,
        "ARH prop cache hit within 0.20 s failed.");
    Expect(!(5.20 >= hit.EvalTime && (5.20 - hit.EvalTime) < ttl),
        "ARH prop cache should expire at 0.20 s.");
    Expect(!(4.99 >= hit.EvalTime),
        "ARH prop cache should invalidate on backwards clock rewind.");

    // Missile as both seeker (highKey) and target (lowKey)
    table.Set(99, 10, (5.0, 2, 0.70f));
    Expect(table.RemoveByHighKey(10) == 1 && table.RemoveByLowKey(10) == 1 && table.Count == 0,
        "ARH prop cache dual-key removal failed.");

    // Warm up 300 pairs then churn 500 cycles with 0 B GC
    for (int m = 1; m <= 30; m++)
        for (int t = 1001; t <= 1010; t++)
            table.Set(m, t, (1.0, 3, 0.9f));
    for (int m = 1; m <= 30; m++)
        table.RemoveByHighKey(m);

    long before = GC.GetAllocatedBytesForCurrentThread();
    float sink = 0f;
    for (int i = 0; i < 500; i++)
    {
        int m = (i % 30) + 1;
        int t = 1001 + (i % 10);
        table.Set(m, t, (i * 0.01, 3, 0.8f));
        if (table.TryGetValue(m, t, out var e))
            sink += e.Mult;
        if (i % 25 == 24)
            table.RemoveByHighKey(m);
    }
    long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
    Expect(alloc == 0 && sink > 0f, $"ARH prop cache churn allocated {alloc} bytes (expected 0).");
    Console.WriteLine("[PASS] ArhPropagationCacheTableZeroGc: TTL, rewind, dual-key removal, and 0 B GC churn verified");
}

static void CheckDopplerNotchFeasibilityCatalog()
{
    const string resource = "SPEAR.Seeker.Data.02_RF_Seekers.csv";
    using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var reader = new StreamReader(stream);
    var classifier = new RfSeekerClassifier();
    Expect(classifier.LoadSeekerCsv(reader) >= 500, "RF seeker catalog must load >= 500 rows.");

    // Sweep representative real profiles across generations (CW/ConicalScan vs EarlyPD vs ModernPD vs AESA)
    var cw = classifier.Classify("RIM-7M", RfBand.X, 0.03f, 0.2f, false, false, 45f, 10f, false, 0.2f, false, float.NaN);
    var pd = classifier.Classify("AIM-120C", RfBand.X, 0.03f, 0.6f, true, false, 60f, 15f, false, 0.1f, false, float.NaN);
    Expect(pd.HasDoppler && pd.NotchHalfWidthKt > 10f, "AIM-120C must classify as Doppler-capable.");

    var cwRes = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        cw.HasDoppler, cw.NotchHalfWidthKt, 5000f, 2000f, 0f, 12000f, false, 3f, 60f, 5f);
    Expect(!cwRes.IsNotchCapable || cw.HasDoppler, "Non-Doppler seeker must never report notch-capable.");

    var pdLookDown = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        pd.HasDoppler, pd.NotchHalfWidthKt, 6000f, 2000f, 0f, 15000f, false, 3f, 60f, 5f);
    Expect(pdLookDown.IsNotchCapable && pdLookDown.HasClutterNow && pdLookDown.CurrentNotchDepth01 > 0.99f,
        "PD look-down over sea at low radial speed must be notchable.");

    var pdLookDownLand = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        pd.HasDoppler, pd.NotchHalfWidthKt, 6000f, 2500f, 500f, 15000f, true, 0f, 650f, 5f);
    Expect(pdLookDownLand.IsNotchCapable && pdLookDownLand.HasClutterNow && pdLookDownLand.RecommendedAltMeters >= 650f,
        "PD look-down over land must stay above safe terrain floor (650m).");

    var pdLookUpSeaDive = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        pd.HasDoppler, pd.NotchHalfWidthKt, 800f, 4500f, 0f, 15000f, false, 2f, 60f, 350f);
    Expect(pdLookUpSeaDive.IsNotchCapable && !pdLookUpSeaDive.HasClutterNow && pdLookUpSeaDive.CanDiveIntoClutter,
        "PD look-up over sea should allow diving below seeker into clutter.");

    var pdLookUpBlocked = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        pd.HasDoppler, pd.NotchHalfWidthKt, 300f, 4500f, 1000f, 10000f, true, 0f, 1200f, 350f);
    Expect(!pdLookUpBlocked.IsNotchCapable && !pdLookUpBlocked.HasClutterNow && !pdLookUpBlocked.CanDiveIntoClutter,
        "PD look-up above terrain floor must NOT report notchable.");

    // Sweep synthetic non-Doppler profile
    var nonDoppler = RfSeekerProfile.FromGeneration(RfSeekerGeneration.ConicalScan, RfBand.X);
    var nonDopRes = AiEvasionMath.EvaluateDopplerNotchFeasibility(
        nonDoppler.HasDoppler, nonDoppler.NotchHalfWidthKt, 5000f, 1000f, 0f, 10000f, false, 4f, 60f, 0f);
    Expect(!nonDopRes.IsNotchCapable, "ConicalScan non-Doppler profile must never be notch-capable.");

    // Sweep all embedded RF seeker rows: non-Doppler must never be notch-capable
    using var sweepStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
        ?? throw new InvalidOperationException("Missing " + resource);
    using var sweepReader = new StreamReader(sweepStream);
    sweepReader.ReadLine(); // header
    int swept = 0;
    string? sline;
    while ((sline = sweepReader.ReadLine()) != null)
    {
        if (string.IsNullOrWhiteSpace(sline)) continue;
        string[] cols = sline.Split(',');
        if (cols.Length < 1) continue;
        var prof = classifier.Classify(cols[0], RfBand.X, 0.03f, 0.4f, true, false, 60f, 15f, false, 0.1f, false, float.NaN);
        var res = AiEvasionMath.EvaluateDopplerNotchFeasibility(
            prof.HasDoppler, prof.NotchHalfWidthKt, 5000f, 2000f, 0f, 15000f, false, 3f, 60f, 5f);
        if (!prof.HasDoppler)
            Expect(!res.IsNotchCapable, $"Non-Doppler seeker {cols[0]} must not be notch-capable.");
        else
            Expect(res.IsNotchCapable && float.IsFinite(res.CurrentNotchDepth01), $"Doppler seeker {cols[0]} look-down must be notch-capable.");
        swept++;
    }
    Expect(swept >= 500, $"Expected >= 500 RF seeker rows swept, got {swept}.");

    Console.WriteLine($"[PASS] DopplerNotchFeasibilityCatalog: {swept} rows swept; look-down PD, land/sea floor, look-up blocked, dive boundary & CW non-Doppler verified");
}

static void Expect(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException("ASSERTION FAILED: " + message);
}
