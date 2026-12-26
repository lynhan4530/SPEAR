using System;
using SPEAR.Core;

internal static class WaveHazardAndLandNavTests
{
    public static void RunAll()
    {
        CheckWaveCrestHazardCalibrationAndGuards();
        CheckCoxSurvivalDeterminismAndTimeStepInvariance();
        CheckLandAttackNavClassificationTruthTable();
        CheckGnssJammingAndAntiJamTiers();
        CheckTercomDsmacAndTriModeFallback();
        CheckExternalLandAttackNavParser();
        CheckHazardAndLandNavZeroGc();
    }

    private static void CheckWaveCrestHazardCalibrationAndGuards()
    {
        // Classification
        Expect(SeaSkimmerHazardMath.ClassifyRadaltTier("fr_mm-38", 33f, 7f, 23f, 1974, false) == RadaltGuidanceTier.LegacyAnalog,
            "MM38 Exocet must classify as LegacyAnalog.");
        Expect(SeaSkimmerHazardMath.ClassifyRadaltTier("usn_rgm-84c", 50f, 15f, -1f, 1982, false) == RadaltGuidanceTier.LegacyAnalog,
            "RGM-84C Harpoon must classify as LegacyAnalog.");
        Expect(SeaSkimmerHazardMath.ClassifyRadaltTier("usn_agm-158c", 50f, 15f, -1f, 2018, true) == RadaltGuidanceTier.ModernDigital,
            "LRASM must classify as ModernDigital.");
        Expect(SeaSkimmerHazardMath.ClassifyRadaltTier("fr_mm-40_b3", 33f, 7f, -1f, 2010, true) == RadaltGuidanceTier.ModernDigital,
            "Exocet MM40 Block 3 must classify as ModernDigital.");
        Expect(SeaSkimmerHazardMath.ClassifyRadaltTier("usn_rim-66e", -1f, -1f, -1f, 1983, false) == RadaltGuidanceTier.None,
            "Standard SAM must classify as None.");
        Expect(SeaSkimmerHazardMath.ClassifyRadaltTier("high_alt_asm", 250f, 200f, -1f, 1980, false) == RadaltGuidanceTier.None,
            "High-altitude cruise (>150 ft) must classify as None.");

        float alt7ft = SeaSkimmerHazardMath.FeetToMetersConv(7f);
        float alt15ft = SeaSkimmerHazardMath.FeetToMetersConv(15f);
        float alt33ft = SeaSkimmerHazardMath.FeetToMetersConv(33f);
        float alt50ft = SeaSkimmerHazardMath.FeetToMetersConv(50f);

        // Calm/slight seas SS0-SS3 -> strictly zero hazard even at 7 ft
        for (int ss = 0; ss <= 3; ss++)
        {
            var calm = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, ss, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
            Expect(calm.HazardRatePerSec == 0f, $"SS{ss} must have zero wave-crest hazard even at 7 ft.");
        }

        // SS5 & SS6 for 7 ft Exocet (620 kt) over 23 s run-in
        var ss5Exo = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 5, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        var ss6Exo = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        float p23Ss5 = 1f - MathF.Exp(-ss5Exo.HazardRatePerSec * 23f);
        float p23Ss6 = 1f - MathF.Exp(-ss6Exo.HazardRatePerSec * 23f);
        Expect(ss5Exo.IsAtRisk && p23Ss5 > 0.08f && p23Ss5 < 0.85f,
            $"SS5 7 ft Exocet 23s strike probability should be significant & realistic, got {p23Ss5:F3}.");
        Expect(ss6Exo.IsAtRisk && p23Ss6 > p23Ss5,
            $"SS6 7 ft Exocet strike prob ({p23Ss6:F3}) must exceed SS5 ({p23Ss5:F3}).");

        // 33 ft / 50 ft cruise safe in SS5-SS6
        var ss6Cruise33 = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt33ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        var ss6Cruise50 = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt50ft, 540f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        Expect(ss6Cruise33.HazardRatePerSec == 0f && ss6Cruise50.HazardRatePerSec == 0f,
            "33 ft and 50 ft cruise must have zero hazard in SS6.");

        // 15 ft Harpoon 1C: much safer than 7 ft in SS5, increases in SS7-SS8
        var ss5Harp = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt15ft, 540f, 0f, 5, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        var ss7Harp = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt15ft, 540f, 0f, 7, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        Expect(ss5Harp.HazardRatePerSec < 0.005f, $"SS5 15 ft Harpoon should be very low risk, got {ss5Harp.HazardRatePerSec:F5}/s.");
        Expect(ss7Harp.HazardRatePerSec > ss5Harp.HazardRatePerSec * 10f, "SS7 15 ft Harpoon hazard must rise sharply over SS5.");

        // Supersonic pitch-lag scaling
        var subsonic = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 600f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        var supersonic = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 1555f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        Expect(supersonic.HazardRatePerSec > subsonic.HazardRatePerSec * 3f,
            $"Supersonic skimmer ({supersonic.HazardRatePerSec:F4}) must have much higher hazard than subsonic ({subsonic.HazardRatePerSec:F4}).");

        // Modern digital radalt adaptive floor & lower residual hazard
        Expect(SeaSkimmerHazardMath.ComputeAdaptiveMinAltMeters(RadaltGuidanceTier.LegacyAnalog, 6) == 0f,
            "Legacy analog radalt must NOT get an adaptive sea-state floor.");
        Expect(SeaSkimmerHazardMath.ComputeAdaptiveMinAltMeters(RadaltGuidanceTier.ModernDigital, 3) == 0f,
            "Modern digital radalt does not lift floor in SS3.");
        float floorSs6 = SeaSkimmerHazardMath.ComputeAdaptiveMinAltMeters(RadaltGuidanceTier.ModernDigital, 6);
        Expect(floorSs6 >= 0.85f * 5.0f + 1.49f, $"Modern SS6 floor expected >= 5.75m, got {floorSs6:F2}m.");
        var modernSs6 = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.ModernDigital, true, 5000f, 15f, false);
        Expect(modernSs6.HazardRatePerSec < ss6Exo.HazardRatePerSec * 0.35f,
            "Modern digital radalt must have substantially lower residual hazard than legacy analog.");

        // All safety guards
        Expect(SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, false, 5000f, 15f, false).HazardRatePerSec == 0f, "Over-land guard failed.");
        Expect(SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 3.0f, false).HazardRatePerSec == 0f, "Early flight guard failed.");
        Expect(SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, true).HazardRatePerSec == 0f, "Pop-up guard failed.");
        Expect(SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, -20f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false).HazardRatePerSec == 0f, "Steep dive pitch guard failed.");
        Expect(SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 180f, 15f, false).HazardRatePerSec == 0f, "Hull-impact guard failed.");
        Expect(SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(0f, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false).HazardRatePerSec == 0f, "Zero altitude guard failed.");

        Console.WriteLine($"[PASS] WaveHazard.Calibration: SS5 23s={p23Ss5 * 100f:F1}%, SS6 23s={p23Ss6 * 100f:F1}%, modernFloorSS6={floorSs6:F2}m");
    }

    private static void CheckCoxSurvivalDeterminismAndTimeStepInvariance()
    {
        float alt7ft = SeaSkimmerHazardMath.FeetToMetersConv(7f);
        var eval = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);

        var fine = new WaveCrestRiskState();
        bool fineStruck = false;
        for (int i = 0; i < 1000; i++)
        {
            if (SeaSkimmerHazardMath.StepHazardAccum(ref fine, in eval, 0.02f, 4242, 10))
                fineStruck = true;
        }

        var coarse = new WaveCrestRiskState();
        bool coarseStruck = false;
        for (int i = 0; i < 100; i++)
        {
            if (SeaSkimmerHazardMath.StepHazardAccum(ref coarse, in eval, 0.2f, 4242, 10))
                coarseStruck = true;
        }

        Expect(MathF.Abs(fine.HazardAccum - coarse.HazardAccum) < 1e-4f,
            $"Cox survival accumulator must be time-step invariant: fine={fine.HazardAccum:F6}, coarse={coarse.HazardAccum:F6}.");
        Expect(fine.SurvivalBudget == coarse.SurvivalBudget && fineStruck == coarseStruck,
            "Survival budget and strike outcome must be identical across time-step sizes.");

        float b1 = SeaSkimmerHazardMath.ComputeSurvivalBudget(100, 1);
        float b2 = SeaSkimmerHazardMath.ComputeSurvivalBudget(101, 1);
        Expect(b1 > 0f && b2 > 0f && b1 != b2, "Distinct missile UIDs must yield distinct positive survival budgets.");

        Console.WriteLine("[PASS] WaveHazard.CoxInvariance: time-step invariance and deterministic budgets verified");
    }

    private static void CheckLandAttackNavClassificationTruthTable()
    {
        var clf = new LandAttackNavClassifier();

        // Vanilla TLAM-C Block II: NO GPS!
        var tlam2 = clf.Classify("usn_rgm-109c", true, true, true, 1985, 675f);
        Expect(tlam2.IsLandAttackNavCapable && !tlam2.HasGnss && tlam2.HasTercom && tlam2.HasDsmac,
            "TLAM-C Block II must be INS/TERCOM/DSMAC without GNSS.");

        // TLAM-C Block III: Early GNSS + TERCOM + DSMAC
        var tlam3 = clf.Classify("usn_rgm-109c3", true, true, true, 1993, 900f);
        Expect(tlam3.HasGnss && tlam3.GnssTier == GnssAntiJamTier.EarlyMilitaryOrCommercial && tlam3.HasTercom && tlam3.HasDsmac,
            "TLAM-C Block III must have Early GNSS + TERCOM + DSMAC.");

        // Tactical Tomahawk Block IV/V: M-Code GNSS + TERCOM + DSMAC
        var tlam4 = clf.Classify("usn_rgm-109e", true, true, true, 2004, 900f);
        Expect(tlam4.HasGnss && tlam4.GnssTier == GnssAntiJamTier.ModernCrpaMCode && tlam4.HasTercom && tlam4.HasDsmac,
            "TLAM Block IV/V must have Modern CRPA/M-Code GNSS + TERCOM + DSMAC.");

        // CALCM: Early GNSS + INS only (no TERCOM/DSMAC)
        var calcm = clf.Classify("usaf_agm-86c", true, true, true, 1986, 680f);
        Expect(calcm.HasGnss && !calcm.HasTercom && !calcm.HasDsmac && calcm.GnssTier == GnssAntiJamTier.EarlyMilitaryOrCommercial,
            "AGM-86C CALCM must be Early GNSS + INS only.");

        // Kh-55 vs Kh-555 / Kh-101 / Kalibr / CJ-10
        var kh55 = clf.Classify("wp_kh-55", true, true, true, 1983, 1300f);
        Expect(!kh55.HasGnss && kh55.HasTercom && !kh55.HasDsmac, "Kh-55 must be INS+TERCOM only.");
        var kh101 = clf.Classify("KH-101", false, true, true, 2012, 2000f);
        Expect(kh101.HasGnss && kh101.HasTercom && kh101.HasDsmac && kh101.GnssTier == GnssAntiJamTier.ModernCrpaMCode,
            "Kh-101 must have Modern GNSS + TERCOM + DSMAC.");
        var kalibr = clf.Classify("wp_ss_n_30a", false, true, true, 2015, 1350f);
        Expect(kalibr.HasGnss && kalibr.HasTercom && kalibr.HasDsmac, "Kalibr 3M-14 must have GNSS + TERCOM + DSMAC.");
        var cj10 = clf.Classify("plan_cj_10a", false, true, true, 2009, 1000f);
        Expect(cj10.HasGnss && cj10.HasTercom && cj10.HasDsmac, "CJ-10 must have GNSS + TERCOM + DSMAC.");

        // SCALP-EG / KEPD-350 -> TerminalIir
        var scalp = clf.Classify("eu_scalp-eg", false, true, true, 2003, 300f);
        Expect(scalp.HasGnss && scalp.HasTercom && scalp.HasTerminalIir, "SCALP-EG must have GNSS+TERCOM+TerminalIir.");
        var kepd = clf.Classify("eu_kepd_350", false, true, true, 2005, 270f);
        Expect(kepd.HasGnss && kepd.HasTercom && kepd.HasTerminalIir, "KEPD-350 must have GNSS+TERCOM+TerminalIir.");

        // JASSM / JDAM / SDB / Shahed
        var jassm = clf.Classify("b-2_jassm", false, true, true, 2003, 200f);
        Expect(jassm.HasGnss && jassm.HasTerminalIir && !jassm.HasTercom, "JASSM must have GNSS+TerminalIir.");
        var jdam = clf.Classify("dts_gbu-31", false, false, true, 1998, 15f);
        Expect(jdam.HasGnss && jdam.GnssTier == GnssAntiJamTier.EarlyMilitaryOrCommercial, "JDAM must be Early GNSS.");
        var sdb = clf.Classify("dts_gbu-39", false, false, true, 2006, 60f);
        Expect(sdb.HasGnss && sdb.GnssTier == GnssAntiJamTier.ModernCrpaMCode, "SDB must be Modern GNSS.");
        var shahed = clf.Classify("Shahed_136_black", false, false, true, 2021, 500f);
        Expect(shahed.HasGnss && shahed.ImuDriftMetersPerSec > 1.5f, "Shahed-136 must have high IMU drift.");

        // Strict non-LACM exclusions
        Expect(!clf.Classify("fr_as12", true, true, true, 1960, 4f).IsLandAttackNavCapable, "AS.12 must be excluded.");
        Expect(!clf.Classify("usa_bgm-71a", true, true, true, 1970, 2f).IsLandAttackNavCapable, "BGM-71A must be excluded.");
        Expect(!clf.Classify("usn_rim-66e", false, false, true, 1983, 40f).IsLandAttackNavCapable, "RIM-66E must be excluded.");
        Expect(!clf.Classify("fr_mm-38", false, false, false, 1974, 22f).IsLandAttackNavCapable, "MM38 must be excluded.");
        Expect(!clf.Classify("usn_rgm-109b", false, false, false, 1983, 250f).IsLandAttackNavCapable, "TASM RGM-109B must be excluded.");

        Console.WriteLine("[PASS] LandNav.TruthTable: historical LACM suites & non-LACM exclusions verified");
    }

    private static void CheckGnssJammingAndAntiJamTiers()
    {
        Span<GnssJammerSample> jammers = stackalloc GnssJammerSample[]
        {
            new GnssJammerSample(25f, 40000f, 5f, 30f, hasLineOfSight: true)
        };

        // Early GNSS jammed at 25 nm (10*log10(40000/625) = 18.06 dB > 12 dB)
        float earlyMargin = LandAttackNavMath.EvaluateGnssJammingMarginDb(GnssAntiJamTier.EarlyMilitaryOrCommercial, jammers, out bool earlyJammed);
        // Modern CRPA/M-code NOT jammed at 25 nm (18.06 dB < 24 dB)
        float modernMargin = LandAttackNavMath.EvaluateGnssJammingMarginDb(GnssAntiJamTier.ModernCrpaMCode, jammers, out bool modernJammed);
        // Block II TLAM-C (None) unaffected
        float noneMargin = LandAttackNavMath.EvaluateGnssJammingMarginDb(GnssAntiJamTier.None, jammers, out bool noneJammed);

        Expect(earlyJammed && earlyMargin > 0f, $"Early GNSS should be jammed at 25 nm, got margin {earlyMargin:F2} dB.");
        Expect(!modernJammed && modernMargin < 0f, $"Modern M-Code GNSS should resist jammer at 25 nm, got margin {modernMargin:F2} dB.");
        Expect(!noneJammed && noneMargin < -90f, "GnssAntiJamTier.None must never jam.");

        // Closer range (8 nm) jams even Modern M-Code
        Span<GnssJammerSample> closeJammer = stackalloc GnssJammerSample[]
        {
            new GnssJammerSample(8f, 40000f, 0f, 30f, hasLineOfSight: true)
        };
        LandAttackNavMath.EvaluateGnssJammingMarginDb(GnssAntiJamTier.ModernCrpaMCode, closeJammer, out bool closeModernJammed);
        Expect(closeModernJammed, "Modern M-Code GNSS must still be denied inside close burn-through range.");

        // LOS blocked -> zero jamming
        Span<GnssJammerSample> blockedJammer = stackalloc GnssJammerSample[]
        {
            new GnssJammerSample(8f, 40000f, 0f, 30f, hasLineOfSight: false)
        };
        LandAttackNavMath.EvaluateGnssJammingMarginDb(GnssAntiJamTier.EarlyMilitaryOrCommercial, blockedJammer, out bool blockedJammed);
        Expect(!blockedJammed, "LOS-blocked jammer must produce zero GNSS jamming.");

        Console.WriteLine($"[PASS] LandNav.GnssJamming: earlyMargin={earlyMargin:F1}dB, modernMargin={modernMargin:F1}dB");
    }

    private static void CheckTercomDsmacAndTriModeFallback()
    {
        var clf = new LandAttackNavClassifier();
        var clearDay = EnvironmentSnapshot.FromSeaState(2, sunlightIntensity: 1.0f);
        var clearNight = EnvironmentSnapshot.FromSeaState(2, sunlightIntensity: 0.05f);
        var fogDay = EnvironmentSnapshot.FromSeaState(2, isFog: true, sunlightIntensity: 1.0f);

        // TERCOM quality checks
        Expect(LandAttackNavMath.EvaluateTercomQuality(false, 80f, out _) == 0f, "TERCOM must be 0 over water.");
        float flatQ = LandAttackNavMath.EvaluateTercomQuality(true, 6f, out bool flatDenied);
        Expect(flatQ == 0f && flatDenied, "Flat terrain (<12m relief) must deny TERCOM.");
        float hillQ = LandAttackNavMath.EvaluateTercomQuality(true, 50f, out bool hillDenied);
        Expect(hillQ == 1.0f && !hillDenied, "Hilly terrain (>=45m relief) must give full TERCOM quality.");

        // DSMAC quality checks
        float dayQ = LandAttackNavMath.EvaluateDsmacQuality(in clearDay, 100f, true, out bool wxDay, out bool ntDay);
        Expect(dayQ > 0.9f && !wxDay && !ntDay, "Clear day DSMAC must lock cleanly.");
        float nightLowQ = LandAttackNavMath.EvaluateDsmacQuality(in clearNight, 100f, true, out _, out bool ntLow);
        Expect(nightLowQ >= 0.7f && !ntLow, "Clear night below 250m (strobe) must still lock.");
        float fogQ = LandAttackNavMath.EvaluateDsmacQuality(in fogDay, 100f, true, out bool wxFog, out _);
        Expect(fogQ < 0.45f && wxFog, "Fog must degrade DSMAC and set weatherDegraded.");

        // Tri-mode fallback: usn_rgm-109e GNSS jammed over flat terrain + fog -> INS drifts!
        var tlam4 = clf.Classify("usn_rgm-109e", true, true, true, 2004, 900f);
        var driftState = new LandAttackNavState();
        for (int i = 0; i < 600; i++)
        {
            LandAttackNavMath.StepNavigation(ref driftState, in tlam4, in fogDay, 0.5f, 240f, 80f, 20f, 10f, true, 8f, false, 7001);
        }
        Expect((driftState.Flags & LandAttackNavFlags.GnssJammed) != 0
            && (driftState.Flags & LandAttackNavFlags.TercomDeniedFlat) != 0
            && (driftState.Flags & LandAttackNavFlags.NavFallbackIns) != 0
            && driftState.PositionErrorMeters > 100f
            && driftState.AppliedOffsetMeters > 30f,
            $"Jammed + flat + fog must drift via INS (err={driftState.PositionErrorMeters:F1}m, off={driftState.AppliedOffsetMeters:F1}m).");

        // Now fly over hilly terrain -> TERCOM pulls error back toward ~30-40 m!
        for (int i = 0; i < 60; i++)
        {
            float h = 20f + (i % 2 == 0 ? 0f : 65f);
            LandAttackNavMath.StepNavigation(ref driftState, in tlam4, in fogDay, 0.5f, 240f, 80f, h, 8f, true, 8f, false, 7001);
        }
        Expect((driftState.Flags & LandAttackNavFlags.TercomFixActive) != 0 && driftState.PositionErrorMeters < 60f,
            $"TERCOM over hilly terrain must pull error down (err={driftState.PositionErrorMeters:F1}m).");

        // Terminal approach in clear day -> DSMAC tightens to near ~6-10 m!
        for (int i = 0; i < 40; i++)
        {
            LandAttackNavMath.StepNavigation(ref driftState, in tlam4, in clearDay, 0.5f, 240f, 80f, 30f, 2.0f, true, 8f, false, 7001);
        }
        Expect((driftState.Flags & LandAttackNavFlags.DsmacLockActive) != 0 && driftState.PositionErrorMeters < 20f,
            $"DSMAC in clear day terminal must tighten error (err={driftState.PositionErrorMeters:F1}m).");

        // Terminal IIR yield resets applied offset to zero
        var scalp = clf.Classify("eu_scalp-eg", false, true, true, 2003, 300f);
        var iirState = new LandAttackNavState();
        for (int i = 0; i < 200; i++)
        {
            LandAttackNavMath.StepNavigation(ref iirState, in scalp, in fogDay, 0.5f, 240f, 80f, 20f, 5f, true, 8f, false, 8002);
        }
        Expect(iirState.AppliedOffsetMeters > 10f, "Before IIR lock, SCALP-EG should carry INS offset.");
        LandAttackNavMath.StepNavigation(ref iirState, in scalp, in fogDay, 0.5f, 240f, 80f, 20f, 1.5f, true, 8f, true, 8002);
        Expect((iirState.Flags & LandAttackNavFlags.TerminalIirYielded) != 0 && iirState.AppliedOffsetMeters == 0f,
            "Once TerminalIir locks, nav offset must yield to 0.");

        Console.WriteLine("[PASS] LandNav.TriModeFallback: GNSS->TERCOM->DSMAC->INS & TerminalIir yield verified");
    }

    private static void CheckExternalLandAttackNavParser()
    {
        var rfClf = new RfSeekerClassifier();
        var navClf = new LandAttackNavClassifier();
        var sources = new[]
        {
            new SeekerExternalIniSource("TestMod", "seeker_profiles.ini",
                "[LandAttackNav:custom_mod_lacm]\n" +
                "HasGnss=true\n" +
                "HasTercom=true\n" +
                "GnssAntiJamTier=ModernCrpaMCode\n" +
                "ImuDriftMetersPerSec=25.0\n" +
                "NominalCepMeters=0.2\n" +
                "[LandAttackNav:usn_rgm-109c]\n" +
                "HasGnss=true\n")
        };

        var summary = SeekerExternalProfileParser.ParseAndApply(
            rfClf, sources, allowOverrides: false, scannedModCount: 1, landNavClassifier: navClf);
        Expect(summary.LandNavCount == 1, $"Expected 1 applied LandNav entry, got {summary.LandNavCount}.");
        Expect(summary.ClampedCount == 2, $"Expected 2 clamped fields, got {summary.ClampedCount}.");
        Expect(summary.BlockedOverrideCount == 1, $"Expected 1 blocked built-in override, got {summary.BlockedOverrideCount}.");

        var custom = navClf.Classify("custom_mod_lacm", true, false, true, 2020, 500f);
        Expect(custom.HasGnss && custom.HasTercom && custom.GnssTier == GnssAntiJamTier.ModernCrpaMCode
            && custom.ImuDriftMetersPerSec == 10.0f && custom.NominalCepMeters == 1.0f,
            "Custom external LandAttackNav profile values must apply with clamping.");

        var block2 = navClf.Classify("usn_rgm-109c", true, true, true, 1985, 675f);
        Expect(!block2.HasGnss, "Built-in TLAM-C Block II override must remain blocked when allowOverrides=false.");

        Console.WriteLine("[PASS] LandNav.ExternalParser: round-trip, clamping & override guard verified");
    }

    private static void CheckHazardAndLandNavZeroGc()
    {
        var clf = new LandAttackNavClassifier();
        var tlam4 = clf.Classify("usn_rgm-109e", true, true, true, 2004, 900f);
        var env = EnvironmentSnapshot.FromSeaState(6, sunlightIntensity: 0.8f);
        var wState = new WaveCrestRiskState();
        var nState = new LandAttackNavState();
        Span<GnssJammerSample> jammers = stackalloc GnssJammerSample[]
        {
            new GnssJammerSample(20f, 30000f, 10f, 30f, true)
        };
        float alt7ft = SeaSkimmerHazardMath.FeetToMetersConv(7f);

        // Warm up JIT
        var wEval = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
        SeaSkimmerHazardMath.StepHazardAccum(ref wState, in wEval, 0.02f, 99, 1);
        float m = LandAttackNavMath.EvaluateGnssJammingMarginDb(tlam4.GnssTier, jammers, out bool j);
        LandAttackNavMath.StepNavigation(ref nState, in tlam4, in env, 0.02f, 240f, 80f, 40f, 15f, j, m, false, 99);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            wEval = SeaSkimmerHazardMath.EvaluateWaveStrikeHazard(alt7ft, 620f, 0f, 6, RadaltGuidanceTier.LegacyAnalog, true, 5000f, 15f, false);
            SeaSkimmerHazardMath.StepHazardAccum(ref wState, in wEval, 0.02f, 99, 1);
            m = LandAttackNavMath.EvaluateGnssJammingMarginDb(tlam4.GnssTier, jammers, out j);
            LandAttackNavMath.StepNavigation(ref nState, in tlam4, in env, 0.02f, 240f, 80f, 40f + (i & 31), 15f, j, m, false, 99);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Expect(allocated == 0, $"Steady-state hazard + land-nav loop must allocate 0 bytes, got {allocated} B.");

        Console.WriteLine("[PASS] WaveHazardAndLandNav.ZeroGC: 10,000 iterations allocated 0 B");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
