using System;
using SPEAR.Core;

internal static class AirOpsWodAndWeatherTests
{
    public static void RunAll()
    {
        CheckRelativeWindVectors();
        CheckWraparoundAndNonFinite();
        CheckLoadoutWeightTiers();
        CheckWodEnvelopesAndAmberTightening();
        CheckRequiredAndAchievableWod();
        CheckWindTurnCommands();
        CheckRecoveryCaseClassification();
        CheckCaseCadenceAndTimingsScaling();
        CheckHeloDeckQuiescentLull();
        CheckCadenceAndLullZeroGc();
        Console.WriteLine("PASS: AirOps WOD, crosswind, weight-tier, Case I-III, and wind-turn math");
    }

    private static void CheckRelativeWindVectors()
    {
        // Ship 225° @ 20 kt into wind from 225° @ 13.5 kt => 33.5 kt headwind, ~0 kt crosswind
        var bow = AirOpsWodAndWeatherMath.ComputeRelativeWind(225f, 20f, 225f, 13.5f, 0f);
        Expect(Math.Abs(bow.HeadwindKt - 33.5f) < 0.05f, $"Expected 33.5 kt headwind, got {bow.HeadwindKt}.");
        Expect(Math.Abs(bow.CrosswindKt) < 0.05f, $"Expected ~0 kt crosswind, got {bow.CrosswindKt}.");
        Expect(Math.Abs(bow.ApparentWindSpeedKt - 33.5f) < 0.05f, $"Expected 33.5 kt apparent wind, got {bow.ApparentWindSpeedKt}.");

        // Angled-deck recovery (-9° port): ship heading 234° (windFrom 225° - (-9°)) aligns true wind straight down the angled deck.
        // At 0 kt ship speed, axial crosswind is 0; at 20 kt ship speed, ship-motion wind induces 20*sin(9°) = +3.13 kt starboard crosswind.
        var angledZeroSpd = AirOpsWodAndWeatherMath.ComputeRelativeWind(234f, 0f, 225f, 13.5f, -9f);
        Expect(Math.Abs(angledZeroSpd.CrosswindKt) < 0.05f, $"Expected 0 kt angled XWind at 0 kt ship speed, got {angledZeroSpd.CrosswindKt}.");
        var angled = AirOpsWodAndWeatherMath.ComputeRelativeWind(234f, 20f, 225f, 13.5f, -9f);
        Expect(Math.Abs(angled.CrosswindKt - (20f * MathF.Sin(9f * MathF.PI / 180f))) < 0.05f, $"Expected ~3.13 kt ship-induced angled XWind, got {angled.CrosswindKt}.");
        Expect(angled.HeadwindKt > 32f, $"Expected angled headwind > 32 kt, got {angled.HeadwindKt}.");

        // Pure starboard crosswind: ship heading 000° stopped, wind from 090° @ 10 kt => Crosswind +10 kt
        var stbd = AirOpsWodAndWeatherMath.ComputeRelativeWind(0f, 0f, 90f, 10f, 0f);
        Expect(Math.Abs(stbd.HeadwindKt) < 0.05f, $"Expected 0 headwind, got {stbd.HeadwindKt}.");
        Expect(Math.Abs(stbd.CrosswindKt - 10f) < 0.05f, $"Expected +10 starboard crosswind, got {stbd.CrosswindKt}.");

        // Pure tailwind: ship heading 000° stopped, wind from 180° @ 10 kt => Headwind -10 kt
        var tail = AirOpsWodAndWeatherMath.ComputeRelativeWind(0f, 0f, 180f, 10f, 0f);
        Expect(Math.Abs(tail.HeadwindKt - (-10f)) < 0.05f, $"Expected -10 tailwind, got {tail.HeadwindKt}.");
    }

    private static void CheckWraparoundAndNonFinite()
    {
        var wrap = AirOpsWodAndWeatherMath.ComputeRelativeWind(359f, 20f, 1f, 10f, 0f);
        Expect(Math.Abs(wrap.HeadwindKt - 30f) < 0.1f, $"Expected ~30 kt headwind at 359/001 wrap, got {wrap.HeadwindKt}.");
        Expect(Math.Abs(wrap.CrosswindKt) < 0.5f, $"Expected <0.5 kt crosswind at 359/001 wrap, got {wrap.CrosswindKt}.");

        var nan = AirOpsWodAndWeatherMath.ComputeRelativeWind(float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.NaN, float.NaN);
        Expect(float.IsFinite(nan.HeadwindKt) && nan.HeadwindKt == 0f && nan.CrosswindKt == 0f && nan.ApparentWindSpeedKt == 0f,
            "Non-finite inputs must sanitize safely to 0.");
    }

    private static void CheckLoadoutWeightTiers()
    {
        // AV-8B (6340 kg empty) + 4x Mk82 (920 kg dry, hasSurfaceOrdnance=true) => Medium (NOT Light!)
        var harrierBombs = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(6340f, 920f, 0f, hasSurfaceOrdnance: true, isLarge: false, isVeryLarge: false);
        Expect(harrierBombs == AirOpsLoadoutWeightTier.Medium, $"AV-8B 4xMk82 must be Medium, got {harrierBombs}.");

        // A-6E (12100 kg empty) + 4x AGM-84 (2100 kg dry, hasSurfaceOrdnance=true) => Medium/Heavy (NOT Light!)
        var intruderHarpoon = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(12100f, 2100f, 0f, hasSurfaceOrdnance: true, isLarge: false, isVeryLarge: false);
        Expect(intruderHarpoon != AirOpsLoadoutWeightTier.Light, $"A-6E 4xAGM-84 must not be Light, got {intruderHarpoon}.");

        // AV-8B clean / 2x AIM-9 (260 kg, no surface ordnance) => Light (ratio 0.041 <= 0.12)
        var harrierCap = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(6340f, 260f, 0f, hasSurfaceOrdnance: false, isLarge: false, isVeryLarge: false);
        Expect(harrierCap == AirOpsLoadoutWeightTier.Light, $"AV-8B 2xAIM-9 must be Light, got {harrierCap}.");

        // External drop-tank fuel included: 6340 kg empty + 400 kg stores + 1400 kg fuel (ratio 0.284 > 0.25) => Heavy
        var harrierTanked = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(6340f, 400f, 1400f, hasSurfaceOrdnance: false, isLarge: false, isVeryLarge: false);
        Expect(harrierTanked == AirOpsLoadoutWeightTier.Heavy, $"External fuel tank ratio 0.284 must be Heavy, got {harrierTanked}.");

        // Large / VeryLarge aircraft always Heavy
        var largeAc = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(20000f, 0f, 0f, false, isLarge: true, isVeryLarge: false);
        Expect(largeAc == AirOpsLoadoutWeightTier.Heavy, "Large aircraft must be Heavy.");
    }

    private static void CheckWodEnvelopesAndAmberTightening()
    {
        var catG = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.Catobar, false, false, AirOpsSeaStateTier.Green);
        Expect(catG.MinLightLaunchWodKt == 18f && catG.MinHeavyLaunchWodKt == 25f && catG.MinRecoveryWodKt == 22f && catG.MaxCrosswindKt == 12f,
            "CATOBAR Green envelope mismatch.");
        var catA = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.Catobar, false, false, AirOpsSeaStateTier.Amber);
        Expect(catA.MaxCrosswindKt == 6f, $"CATOBAR Amber XWind must tighten to 6 kt, got {catA.MaxCrosswindKt}.");

        var stobarG = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.Stobar, false, false, AirOpsSeaStateTier.Green);
        Expect(stobarG.MinLightLaunchWodKt == 15f && stobarG.MinHeavyLaunchWodKt == 25f && stobarG.MinRecoveryWodKt == 22f && stobarG.MaxCrosswindKt == 12f,
            "STOBAR Green envelope mismatch.");

        var stovlG = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.Stovl, false, false, AirOpsSeaStateTier.Green);
        Expect(stovlG.MinLightLaunchWodKt == 0f && stovlG.MinHeavyLaunchWodKt == 24f && stovlG.MaxCrosswindKt == 15f,
            "STOVL Green envelope mismatch.");
        var stovlA = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.Stovl, false, false, AirOpsSeaStateTier.Amber);
        Expect(stovlA.MaxCrosswindKt == 8f, $"STOVL Amber XWind must tighten to 8 kt, got {stovlA.MaxCrosswindKt}.");

        var heloG = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.HeloOnly, true, false, AirOpsSeaStateTier.Green);
        Expect(heloG.MaxCrosswindKt == 25f && heloG.MaxTailwindKt == 10f, "Unassisted Helo Green envelope mismatch.");
        var heloA = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.HeloOnly, true, false, AirOpsSeaStateTier.Amber);
        Expect(heloA.MaxCrosswindKt == 12f, $"Unassisted Helo Amber XWind must tighten to 12 kt, got {heloA.MaxCrosswindKt}.");

        var rastG = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.HeloOnly, true, true, AirOpsSeaStateTier.Green);
        Expect(rastG.MaxCrosswindKt == 35f && rastG.MaxTailwindKt == 15f, "RAST Helo Green envelope mismatch.");
        var rastA = AirOpsWodAndWeatherMath.GetWodEnvelope(AirOpsDeckKind.HeloOnly, true, true, AirOpsSeaStateTier.Amber);
        Expect(rastA.MaxCrosswindKt == 18f, $"RAST Helo Amber XWind must tighten to 18 kt, got {rastA.MaxCrosswindKt}.");
    }

    private static void CheckRequiredAndAchievableWod()
    {
        float stovlLight = AirOpsWodAndWeatherMath.GetRequiredLaunchWodKt(AirOpsDeckKind.Stovl, false, AirOpsLoadoutWeightTier.Light, 0.04f);
        float stovlMed = AirOpsWodAndWeatherMath.GetRequiredLaunchWodKt(AirOpsDeckKind.Stovl, false, AirOpsLoadoutWeightTier.Medium, 0.185f);
        float stovlHeavy = AirOpsWodAndWeatherMath.GetRequiredLaunchWodKt(AirOpsDeckKind.Stovl, false, AirOpsLoadoutWeightTier.Heavy, 0.30f);
        Expect(stovlLight == 0f && stovlMed >= 12f && stovlMed <= 24f && stovlHeavy == 24f,
            $"STOVL required WOD scaling mismatch: {stovlLight}, {stovlMed}, {stovlHeavy}.");

        Expect(AirOpsWodAndWeatherMath.CanAchieveLaunchWod(AirOpsDeckKind.Catobar, false, 30f, 5f, 25f), "30+5 kt must achieve 25 kt WOD.");
        Expect(!AirOpsWodAndWeatherMath.CanAchieveLaunchWod(AirOpsDeckKind.Stovl, false, 18f, 0f, 24f), "18+0 kt must NOT achieve 24 kt heavy STOVL WOD.");
        Expect(AirOpsWodAndWeatherMath.CanAchieveLaunchWod(AirOpsDeckKind.LandAirbase, false, 0f, 0f, 25f), "LandAirbase always achieves WOD.");
    }

    private static void CheckWindTurnCommands()
    {
        var cvnProfile = new AirOpsDeckProfile(AirOpsDeckKind.Catobar, -9f, false, 4, true, 97000f);

        // Launch-only CVN: target heading = wind origin (225°), speed = clamp(25 + 2 - 13.5, 15, 32) = 15 kt
        var launchCmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
            cvnProfile, 90f, 12f, 32f, 225f, 13.5f, 25f,
            hasActiveLaunch: true, hasActiveRecovery: false, isHeloOnlyActive: false, hasRastAssist: false, AirOpsSeaStateTier.Green);
        Expect(launchCmd.ShouldTurn, "CVN launch must request wind turn.");
        Expect(Math.Abs(launchCmd.TargetHeadingDeg - 225f) < 0.5f, $"Expected launch heading 225°, got {launchCmd.TargetHeadingDeg}.");
        Expect(Math.Abs(launchCmd.TargetSpeedKt - 15f) < 0.5f, $"Expected launch speed 15 kt, got {launchCmd.TargetSpeedKt}.");

        // Recovery angled CVN (-9°): target heading = norm360(225° - (-9°)) = 234°
        var recCmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
            cvnProfile, 90f, 12f, 32f, 225f, 5f, 22f,
            hasActiveLaunch: false, hasActiveRecovery: true, isHeloOnlyActive: false, hasRastAssist: false, AirOpsSeaStateTier.Green);
        Expect(recCmd.ShouldTurn, "CVN recovery must request wind turn.");
        Expect(Math.Abs(recCmd.TargetHeadingDeg - 234f) < 0.5f, $"Expected angled recovery heading 234°, got {recCmd.TargetHeadingDeg}.");
        Expect(recCmd.TargetSpeedKt >= 18f && recCmd.TargetSpeedKt <= 22f, $"Expected recovery speed ~19-20 kt, got {recCmd.TargetSpeedKt}.");

        // Dead calm (SS 0, windKt = 0): holds current heading (137°), no spin to 000°
        var calmCmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
            cvnProfile, 137f, 10f, 32f, 0f, 0f, 25f,
            hasActiveLaunch: true, hasActiveRecovery: false, isHeloOnlyActive: false, hasRastAssist: false, AirOpsSeaStateTier.Green);
        Expect(calmCmd.ShouldTurn && Math.Abs(calmCmd.TargetHeadingDeg - 137f) < 0.5f,
            $"Dead calm must hold heading 137°, got {calmCmd.TargetHeadingDeg}.");
        Expect(calmCmd.TargetSpeedKt >= 26f && calmCmd.TargetSpeedKt <= 28f, $"Dead calm speed mismatch: {calmCmd.TargetSpeedKt}.");

        // Gale cap: wind 38 kt -> total WOD capped <= 45 kt so ship slows to steerage (~10-12 kt)
        var galeCmd = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
            cvnProfile, 225f, 25f, 32f, 225f, 38f, 25f,
            hasActiveLaunch: true, hasActiveRecovery: false, isHeloOnlyActive: false, hasRastAssist: false, AirOpsSeaStateTier.Amber);
        Expect(galeCmd.TargetSpeedKt <= 15f, $"Gale wind turn must not over-speed carrier: {galeCmd.TargetSpeedKt}.");

        // Helo escort already in green envelope: ShouldTurn == false
        var ffgProfile = new AirOpsDeckProfile(AirOpsDeckKind.HeloOnly, 0f, false, 0, false, 4100f);
        var heloOk = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
            ffgProfile, 0f, 12f, 28f, 45f, 15f, 0f,
            hasActiveLaunch: false, hasActiveRecovery: true, isHeloOnlyActive: true, hasRastAssist: false, AirOpsSeaStateTier.Green);
        Expect(!heloOk.ShouldTurn, "Helo escort already inside envelope must NOT turn.");

        // Helo escort with beam wind exceeding unassisted 25 kt limit: turns to nearest windOrigin ± 30° arc
        var heloTurn = AirOpsWodAndWeatherMath.ComputeWindTurnCommand(
            ffgProfile, 15f, 12f, 28f, 90f, 30f, 0f,
            hasActiveLaunch: false, hasActiveRecovery: true, isHeloOnlyActive: true, hasRastAssist: false, AirOpsSeaStateTier.Green);
        Expect(heloTurn.ShouldTurn, "Helo escort exceeding XWind limit must turn to bow-quartering arc.");
        Expect(Math.Abs(heloTurn.TargetHeadingDeg - 60f) < 1f, $"Expected nearest 90-30=60° arc from 15°, got {heloTurn.TargetHeadingDeg}.");
    }

    private static void CheckRecoveryCaseClassification()
    {
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, false, 0, false, "Clear", 1f) == AirOpsRecoveryCase.CaseI, "Clear day must be Case I.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, false, 0, false, "Scattered", 0.9f) == AirOpsRecoveryCase.CaseI, "Scattered day must be Case I.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, false, 0, false, "Overcast", 0.6f) == AirOpsRecoveryCase.CaseII, "Overcast day must be Case II.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, false, 2, true, "Clear", 0.8f) == AirOpsRecoveryCase.CaseII, "FogAmount 2 must be Case II.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, true, 0, false, "Clear", 0.35f) == AirOpsRecoveryCase.CaseII, "Dawn must be Case II.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(true, false, 0, false, "Clear", 0.0f) == AirOpsRecoveryCase.CaseIII, "Night must be Case III.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, false, 3, true, "Clear", 0.5f) == AirOpsRecoveryCase.CaseIII, "Heavy fog (3+) must be Case III.");
        Expect(AirOpsWodAndWeatherMath.ClassifyRecoveryCase(false, false, 0, false, "Storm", 0.4f) == AirOpsRecoveryCase.CaseIII, "Storm must be Case III.");
    }

    private static void CheckCaseCadenceAndTimingsScaling()
    {
        var largeCvn = new AirOpsDeckProfile(AirOpsDeckKind.Catobar, -9f, false, 4, true, 97000f);
        var c1 = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f);
        var c2 = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f);
        var c3 = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f);

        Expect(Math.Abs(c1.LaunchIntervalSec - 20f) < 0.01f && c1.AllowPairedStaggeredLaunch && Math.Abs(c1.RecoverySpacingSec - 50f) < 0.01f, "Case I CVN mismatch.");
        Expect(Math.Abs(c2.LaunchIntervalSec - 45f) < 0.01f && !c2.AllowPairedStaggeredLaunch && Math.Abs(c2.RecoverySpacingSec - 65f) < 0.01f, "Case II CVN mismatch.");
        Expect(Math.Abs(c3.LaunchIntervalSec - 60f) < 0.01f && !c3.AllowPairedStaggeredLaunch && Math.Abs(c3.RecoverySpacingSec - 80f) < 0.01f, "Case III CVN mismatch.");
        Expect(Math.Abs(c3.EstimatedCycleDelaySec - 60f) < 0.01f, "EstimatedCycleDelaySec must reflect launch cadence.");

        var stovl = new AirOpsDeckProfile(AirOpsDeckKind.Stovl, 0f, true, 0, false, 39000f);
        Expect(Math.Abs(AirOpsWodAndWeatherMath.ComputeCaseCadence(in stovl, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).RecoverySpacingSec - 55f) < 0.01f, "STOVL Case I recovery must be 55s.");
        Expect(Math.Abs(AirOpsWodAndWeatherMath.ComputeCaseCadence(in stovl, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).RecoverySpacingSec - 70f) < 0.01f, "STOVL Case II recovery must be 70s.");
        Expect(Math.Abs(AirOpsWodAndWeatherMath.ComputeCaseCadence(in stovl, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).RecoverySpacingSec - 85f) < 0.01f, "STOVL Case III recovery must be 85s.");

        var heloEscort = new AirOpsDeckProfile(AirOpsDeckKind.HeloOnly, 0f, false, 0, false, 4100f);
        Expect(Math.Abs(AirOpsWodAndWeatherMath.ComputeCaseCadence(in heloEscort, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).RecoverySpacingSec - 45f) < 0.01f, "Helo Case I recovery must be 45s.");
        Expect(Math.Abs(AirOpsWodAndWeatherMath.ComputeCaseCadence(in heloEscort, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).RecoverySpacingSec - 60f) < 0.01f, "Helo Case II recovery must be 60s.");
        Expect(Math.Abs(AirOpsWodAndWeatherMath.ComputeCaseCadence(in heloEscort, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).RecoverySpacingSec - 75f) < 0.01f, "Helo Case III recovery must be 75s.");

        // TimingsMode scaling & division safety (Review Focus #4)
        var casual = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 5f);
        var arcade = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 10f);
        var cheater = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1_000_000f);
        Expect(Math.Abs(casual.LaunchIntervalSec - 12f) < 0.01f && Math.Abs(casual.RecoverySpacingSec - 16f) < 0.01f, "Casual (5x) scaling failed.");
        Expect(Math.Abs(arcade.LaunchIntervalSec - 6f) < 0.01f && Math.Abs(arcade.RecoverySpacingSec - 8f) < 0.01f, "Arcade (10x) scaling failed.");
        Expect(float.IsFinite(cheater.LaunchIntervalSec) && cheater.LaunchIntervalSec >= 0.1f && cheater.RecoverySpacingSec >= 0.1f, "Cheater (1Mx) floor/finite check failed.");

        var zeroDiv = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 0f);
        var negDiv = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, -5f);
        var nanDiv = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, float.NaN);
        var infDiv = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, float.PositiveInfinity);
        Expect(Math.Abs(zeroDiv.LaunchIntervalSec - 20f) < 0.01f && Math.Abs(negDiv.LaunchIntervalSec - 20f) < 0.01f &&
               Math.Abs(nanDiv.LaunchIntervalSec - 20f) < 0.01f && Math.Abs(infDiv.LaunchIntervalSec - 20f) < 0.01f,
               "Invalid timings multipliers must fall back safely to 1f.");

        // Amber doubles; Crew skill orders Green > Trained > Seasoned > Veterans > Ultra
        var amber = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Amber, CrewSkillTier.Trained, 1f);
        Expect(Math.Abs(amber.LaunchIntervalSec - 40f) < 0.01f && Math.Abs(amber.RecoverySpacingSec - 100f) < 0.01f, "Amber must double cadence intervals.");

        float g = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Green, 1f).LaunchIntervalSec;
        float r = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f).LaunchIntervalSec;
        float s = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Seasoned, 1f).LaunchIntervalSec;
        float v = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Veterans, 1f).LaunchIntervalSec;
        float u = AirOpsWodAndWeatherMath.ComputeCaseCadence(in largeCvn, AirOpsRecoveryCase.CaseII, AirOpsSeaStateTier.Green, CrewSkillTier.Ultra, 1f).LaunchIntervalSec;
        Expect(g > r && r > s && s > v && v > u, $"Expected Green > Trained > Seasoned > Veterans > Ultra cadence, got {g}, {r}, {s}, {v}, {u}.");
    }

    private static void CheckHeloDeckQuiescentLull()
    {
        Expect(!AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(1f, 6f, 5f, 20f, CrewSkillTier.Trained), "6 deg roll must hold before maxWait.");
        Expect(!AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(3.5f, 1f, 5f, 20f, CrewSkillTier.Trained), "3.5 deg pitch must hold before maxWait.");
        Expect(AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(1f, 2f, 0f, 20f, CrewSkillTier.Trained), "Calm deck must clear immediately.");
        Expect(AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(5f, 8f, 20f, 20f, CrewSkillTier.Trained), "Safety ceiling at maxWait must clear.");
        Expect(AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(float.NaN, float.PositiveInfinity, float.NaN, float.NaN, CrewSkillTier.Trained),
            "Non-finite pitch/roll must sanitize safely.");
        Expect(!AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(1f, 3.7f, 2f, 20f, CrewSkillTier.Green),
            "Green crew tighter tolerance must hold 3.7 deg roll.");
        Expect(AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(1f, 4.5f, 2f, 20f, CrewSkillTier.Ultra),
            "Ultra crew wider tolerance must clear 4.5 deg roll.");
    }

    private static void CheckCadenceAndLullZeroGc()
    {
        var cvn = new AirOpsDeckProfile(AirOpsDeckKind.Catobar, -9f, false, 4, true, 97000f);
        _ = AirOpsWodAndWeatherMath.ComputeCaseCadence(in cvn, AirOpsRecoveryCase.CaseI, AirOpsSeaStateTier.Green, CrewSkillTier.Trained, 1f);
        _ = AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(1f, 2f, 1f, 20f, CrewSkillTier.Trained);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            _ = AirOpsWodAndWeatherMath.ComputeCaseCadence(in cvn, AirOpsRecoveryCase.CaseIII, AirOpsSeaStateTier.Amber, CrewSkillTier.Veterans, 5f);
            _ = AirOpsWodAndWeatherMath.IsDeckQuiescentForHeloTouchdown(1.2f, 2.5f, 4f, 20f, CrewSkillTier.Veterans);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Expect(allocated == 0, $"Case cadence/lull hot-loop allocated {allocated} bytes (expected 0).");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new Exception("AirOpsWodAndWeatherTests FAIL: " + message);
    }
}
