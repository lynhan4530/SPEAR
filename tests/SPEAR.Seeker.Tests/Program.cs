using System;
using System.IO;
using System.Reflection;
using SPEAR.Core;

Console.WriteLine("=== SPEAR.Seeker Phase 1 Offline Calibration & Zero-GC Suite ===");

CheckLookupImmunity();
CheckSurfaceShipNonNotching();
CheckLookdownClutterAndDopplerHierarchy();
CheckBistaticSarhAndCecForwardPass();
CheckSeaSkimmerMultipathAndWaveShadowing();
CheckLowAltitudeInterceptAdjustment();
CheckDegenerateSafety();
CheckCsvClassificationCoverage();
CheckSteadyStateZeroGc();

Console.WriteLine("ALL SPEAR.SEEKER PHASE 1 CALIBRATION ASSERTIONS PASSED.");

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

static void Expect(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException("ASSERTION FAILED: " + message);
}
