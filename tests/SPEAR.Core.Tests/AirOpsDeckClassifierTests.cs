using System;
using SPEAR.Core;

internal static class AirOpsDeckClassifierTests
{
    public static void RunAll()
    {
        CheckLandAirbase();
        CheckCatobarCvn();
        CheckStobarCarrier();
        CheckStovlCarriers();
        CheckHeloOnlyEscort();
        CheckAngleClampingAndNaN();
        CheckLegacySnapshotCompatibility();
        CheckConflictMatrixFourCatCvns();
        CheckConflictMatrixTwoAndThreeCatCarriers();
        CheckSmallDeckCrossDomainSeparation();
        CheckStovlRunLengthsAndAvailability();
        CheckConflictMatrixZeroGc();
        Console.WriteLine("PASS: AirOps deck classifier and extended deck gate snapshot");
    }

    private static void CheckLandAirbase()
    {
        var launches = new[]
        {
            new AirOpsLaunchPointMeta(hasCatapult: false, hasSkijump: false, allowsFixedWing: true, allowsVtol: true, allowsHelicopter: true, 0f, 0f, 0f, 0f)
        };
        var recoveries = new[]
        {
            new AirOpsRecoveryPointMeta(isArrested: false, allowsFixedWing: true, allowsVtol: true, allowsHelicopter: true, 0f, 0f, 0f, 10f, -9f)
        };
        var profile = AirOpsDeckClassifierMath.ClassifyDeck(isLandUnit: true, displacementTons: 0f, launches, recoveries);
        Expect(profile.DeckKind == AirOpsDeckKind.LandAirbase, "LandUnit must classify as LandAirbase.");
        Expect(profile.AngledDeckOffsetDeg == 0f, "LandAirbase angled deck offset must be 0.");
        Expect(!profile.IsSmallMixedDeck, "LandAirbase must never be IsSmallMixedDeck.");
    }

    private static void CheckCatobarCvn()
    {
        var launches = new[]
        {
            new AirOpsLaunchPointMeta(true, false, true, false, false, 0.2f, 1.5f, 0f, 1.4f),
            new AirOpsLaunchPointMeta(true, false, true, false, false, -0.2f, 1.5f, 0f, 1.4f),
            new AirOpsLaunchPointMeta(true, false, true, false, false, -0.4f, 0.2f, -9f, 1.3f),
            new AirOpsLaunchPointMeta(true, false, true, false, false, -0.7f, 0.2f, -9f, 1.3f)
        };
        var recoveries = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, 0f, -1.8f, -0.5f, 0.4f, -9f)
        };
        var profile = AirOpsDeckClassifierMath.ClassifyDeck(false, 97000f, launches, recoveries);
        Expect(profile.DeckKind == AirOpsDeckKind.Catobar, "4-cat carrier must classify as Catobar.");
        Expect(profile.CatapultCount == 4, $"Expected 4 catapults, got {profile.CatapultCount}.");
        Expect(profile.HasArrestedRecovery, "Expected HasArrestedRecovery == true.");
        Expect(Math.Abs(profile.AngledDeckOffsetDeg - (-9f)) < 0.01f, $"Expected -9 deg angled deck offset, got {profile.AngledDeckOffsetDeg}.");
        Expect(!profile.IsSmallMixedDeck, "Large 97000t CVN must not be IsSmallMixedDeck.");
    }

    private static void CheckStobarCarrier()
    {
        var launches = new[]
        {
            new AirOpsLaunchPointMeta(false, true, true, false, false, 0.1f, 0.8f, 0f, 0f),
            new AirOpsLaunchPointMeta(false, true, true, false, false, -0.1f, 0.8f, 0f, 0f)
        };
        var recoveries = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, 0f, -1.5f, -0.3f, 0.2f, -7f)
        };
        var profile = AirOpsDeckClassifierMath.ClassifyDeck(false, 58000f, launches, recoveries);
        Expect(profile.DeckKind == AirOpsDeckKind.Stobar, "Ski-jump + arrested carrier must classify as Stobar.");
        Expect(profile.CatapultCount == 0, "STOBAR must have 0 catapults.");
        Expect(profile.HasArrestedRecovery, "STOBAR must have arrested recovery.");
        Expect(Math.Abs(profile.AngledDeckOffsetDeg - (-7f)) < 0.01f, $"Expected -7 deg offset, got {profile.AngledDeckOffsetDeg}.");
    }

    private static void CheckStovlCarriers()
    {
        // Invincible-style ski-jump without arrested recovery
        var skiLaunches = new[]
        {
            new AirOpsLaunchPointMeta(false, true, false, true, false, 0f, 0.5f, 0f, 0f),
            new AirOpsLaunchPointMeta(false, false, false, false, true, 0f, -0.3f, 0f, 0f)
        };
        var skiRecoveries = new[]
        {
            new AirOpsRecoveryPointMeta(false, false, true, true, 0f, -0.5f, 0f, -0.5f, 0f)
        };
        var invincible = AirOpsDeckClassifierMath.ClassifyDeck(false, 20000f, skiLaunches, skiRecoveries);
        Expect(invincible.DeckKind == AirOpsDeckKind.Stovl, "Ski-jump without arrested recovery must classify as Stovl.");
        Expect(invincible.AngledDeckOffsetDeg == 0f, "STOVL carrier offset must be 0.");
        Expect(invincible.IsSmallMixedDeck, "20000t mixed VTOL/helo carrier must set IsSmallMixedDeck.");

        // Tarawa/Kiev-style VTOL rolling spot + helo (Sea Power sets _hasCatapult=true on CatapultParticles=None!)
        var tarawaLaunches = new[]
        {
            new AirOpsLaunchPointMeta(true, false, true, true, false, -0.1f, -0.2f, 0f, 190f),
            new AirOpsLaunchPointMeta(false, false, false, false, true, 0f, -0.4f, 0f, 0f)
        };
        var tarawa = AirOpsDeckClassifierMath.ClassifyDeck(false, 39000f, tarawaLaunches, skiRecoveries);
        Expect(tarawa.DeckKind == AirOpsDeckKind.Stovl, $"VTOL carrier with CatapultParticles=None must classify as Stovl, got {tarawa.DeckKind}.");
        Expect(tarawa.IsSmallMixedDeck, "39000t mixed LHA must set IsSmallMixedDeck.");

        // Kuznetsov-style STOBAR carrier (Workshop INIs author CatapultParticles=None alongside ski-jump + arrested recovery)
        var kuzLaunches = new[]
        {
            new AirOpsLaunchPointMeta(true, true, true, true, false, 0.1f, 0.8f, 0f, 0f)
        };
        var kuzRecoveries = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, 0f, -1.5f, -0.3f, 0.2f, -7f)
        };
        var kuz = AirOpsDeckClassifierMath.ClassifyDeck(false, 58000f, kuzLaunches, kuzRecoveries);
        Expect(kuz.DeckKind == AirOpsDeckKind.Stobar, $"STOBAR carrier with CatapultParticles=None must classify as Stobar, got {kuz.DeckKind}.");
    }

    private static void CheckHeloOnlyEscort()
    {
        var launches = new[]
        {
            new AirOpsLaunchPointMeta(false, false, false, false, true, 0f, -0.6f, 0f, 0f)
        };
        var recoveries = new[]
        {
            new AirOpsRecoveryPointMeta(false, false, false, true, 0f, -0.6f, 0f, -0.6f, 0f)
        };
        var profile = AirOpsDeckClassifierMath.ClassifyDeck(false, 4100f, launches, recoveries);
        Expect(profile.DeckKind == AirOpsDeckKind.HeloOnly, "Helo-only frigate must classify as HeloOnly.");
        Expect(profile.AngledDeckOffsetDeg == 0f, "HeloOnly angled deck offset must be 0.");
        Expect(!profile.HasArrestedRecovery, "HeloOnly must not have arrested recovery.");
    }

    private static void CheckAngleClampingAndNaN()
    {
        var launches = new[]
        {
            new AirOpsLaunchPointMeta(true, false, true, false, false, 0f, 1f, 0f, 1f)
        };
        var extremeNeg = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, 0f, -1f, 0f, 0f, 325f) // wraps to -35 -> clamps to -15
        };
        var pNeg = AirOpsDeckClassifierMath.ClassifyDeck(false, 90000f, launches, extremeNeg);
        Expect(Math.Abs(pNeg.AngledDeckOffsetDeg - (-15f)) < 0.01f, $"Expected clamp -15, got {pNeg.AngledDeckOffsetDeg}.");

        var extremePos = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, 0f, -1f, 0f, 0f, 40f)
        };
        var pPos = AirOpsDeckClassifierMath.ClassifyDeck(false, 90000f, launches, extremePos);
        Expect(Math.Abs(pPos.AngledDeckOffsetDeg - 15f) < 0.01f, $"Expected clamp +15, got {pPos.AngledDeckOffsetDeg}.");

        var nanRec = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, 0f, -1f, 0f, 0f, float.NaN)
        };
        var pNan = AirOpsDeckClassifierMath.ClassifyDeck(false, float.NaN, launches, nanRec);
        Expect(pNan.AngledDeckOffsetDeg == 0f && pNan.DisplacementTons == 0f, "NaN inputs must fall back to 0.");

        var empty = AirOpsDeckClassifierMath.ClassifyDeck(false, 5000f, ReadOnlySpan<AirOpsLaunchPointMeta>.Empty, ReadOnlySpan<AirOpsRecoveryPointMeta>.Empty);
        Expect(empty.DeckKind == AirOpsDeckKind.Unknown, "Empty launch/recovery points must yield Unknown.");
    }

    private static void CheckLegacySnapshotCompatibility()
    {
        var open = AirOpsDeckGateSnapshot.Open(15f);
        Expect(open.IsOpen && open.CanLaunchFixedWing && open.CanLaunchHelicopter && open.CanLaunchHeavyStrike, "Open() factory broken.");
        Expect(open.EstimatedDeckCycleDelaySec == 15f && open.ClosureReason == AirOpsDeckClosureReason.None, "Open() delay/reason broken.");

        var closed = AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.LaunchesDisabled, 20f);
        Expect(!closed.IsOpen && closed.ClosureReason == AirOpsDeckClosureReason.LaunchesDisabled, "Closed() factory broken.");

        var legacy = new AirOpsDeckGateSnapshot(true, true, false, 12f, AirOpsDeckClosureReason.None);
        Expect(legacy.IsOpen && legacy.CanLaunchFixedWing && !legacy.CanLaunchHeavyStrike && legacy.EstimatedDeckCycleDelaySec == 12f, "5-arg constructor broken.");
    }

    private static void CheckConflictMatrixFourCatCvns()
    {
        // Real vanilla coordinates from usn_cvn_nimitz.ini (ExitPosition omitted => 0,0)
        VerifyFourCatCvn(
            "Nimitz",
            97000f,
            bowZ: 2.474f,
            new[]
            {
                new AirOpsLaunchPointMeta(true, false, true, true, false, 0.2431f, 1.0175f, -5.45f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.06f, 0.926f, -1.86f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.288f, -0.3746f, -5.88f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.4757f, -0.63f, 0.04f, 100f)
            },
            new[]
            {
                new AirOpsRecoveryPointMeta(true, true, true, false, -0.031f, -1.19f, 0f, 0f, -9f)
            });

        // Real vanilla coordinates from usn_cv_forrestal_75.ini
        VerifyFourCatCvn(
            "Forrestal",
            81000f,
            bowZ: 2.42f,
            new[]
            {
                new AirOpsLaunchPointMeta(true, false, true, true, false, 0.1969f, 0.8858f, 356.5f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.1978f, 0.8939f, 3f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.2947f, -0.5346f, 352.5f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.4425f, -0.65f, 0.04f, 100f)
            },
            new[]
            {
                new AirOpsRecoveryPointMeta(true, true, true, false, -0.0605f, -1.1661f, -0.356f, 0.4833f, 350f)
            });

        // Real vanilla coordinates from usn_cv_kitty_hawk.ini
        VerifyFourCatCvn(
            "Kitty Hawk",
            82000f,
            bowZ: 2.42f,
            new[]
            {
                new AirOpsLaunchPointMeta(true, false, true, true, false, 0.229f, 1.0269f, -5.45f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.1375f, 1.0269f, 1.1f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.2558f, -0.472f, -5.88f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.4425f, -0.65f, 0.04f, 100f)
            },
            new[]
            {
                new AirOpsRecoveryPointMeta(true, true, true, false, -0.0605f, -1f, -0.269f, 0.067f, -11f)
            });

        // Real vanilla coordinates from usn_cvn_enterprise.ini
        VerifyFourCatCvn(
            "Enterprise",
            93000f,
            bowZ: 2.54f,
            new[]
            {
                new AirOpsLaunchPointMeta(true, false, true, true, false, 0.2108f, 1.1042f, 354.55f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.1098f, 1.0998f, 1.1f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.2858f, -0.4797f, 354.12f, 100f),
                new AirOpsLaunchPointMeta(true, false, true, true, false, -0.4645f, -0.648f, 0.04f, 100f)
            },
            new[]
            {
                new AirOpsRecoveryPointMeta(true, true, true, false, -0.099f, -1.008f, -0.269f, 0.067f, 349.5f)
            });
    }

    private static void VerifyFourCatCvn(
        string name,
        float dispTons,
        float bowZ,
        AirOpsLaunchPointMeta[] launches,
        AirOpsRecoveryPointMeta[] recoveries)
    {
        var profile = AirOpsDeckClassifierMath.ClassifyDeck(false, dispTons, launches, recoveries);
        var matrix = AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(in profile, bowZ, launches, recoveries);

        Expect(matrix.LaunchPointCount == 4, $"{name}: expected 4 launch points.");
        Expect(matrix.HasAnySimultaneousRecoveryCatapult, $"{name}: expected simultaneous recovery catapult.");
        Expect(matrix.AllowLaunchDuringRecovery(0), $"{name}: Cat 1 must be cleared during recovery.");
        Expect(!matrix.AllowLaunchDuringRecovery(1), $"{name}: Cat 2 must be blocked during recovery.");
        Expect(!matrix.AllowLaunchDuringRecovery(2), $"{name}: Cat 3 must be blocked during recovery.");
        Expect(!matrix.AllowLaunchDuringRecovery(3), $"{name}: Cat 4 must be blocked during recovery.");

        // Safe pairs: 1-2 (0,1), 1-3 (0,2), 1-4 (0,3)
        Expect(!matrix.AreLaunchPointsConflicting(0, 1), $"{name}: pair 1-2 must be safe.");
        Expect(!matrix.AreLaunchPointsConflicting(0, 2), $"{name}: pair 1-3 must be safe.");
        Expect(!matrix.AreLaunchPointsConflicting(0, 3), $"{name}: pair 1-4 must be safe.");

        // Blocked pairs: 2-3 (1,2), 2-4 (1,3), 3-4 (2,3)
        Expect(matrix.AreLaunchPointsConflicting(1, 2), $"{name}: pair 2-3 must conflict.");
        Expect(matrix.AreLaunchPointsConflicting(1, 3), $"{name}: pair 2-4 must conflict.");
        Expect(matrix.AreLaunchPointsConflicting(2, 3), $"{name}: pair 3-4 must conflict.");

        // OOB safety
        Expect(!matrix.AllowLaunchDuringRecovery(-1) && !matrix.AllowLaunchDuringRecovery(9), $"{name}: OOB AllowLaunchDuringRecovery must return false.");
        Expect(!matrix.AreLaunchPointsConflicting(-1, 0) && !matrix.AreLaunchPointsConflicting(0, 9), $"{name}: OOB AreLaunchPointsConflicting must return false.");
        Expect(!matrix.AreLaunchPointsConflicting(0, 0), $"{name}: self-conflict must be false.");
    }

    private static void CheckConflictMatrixTwoAndThreeCatCarriers()
    {
        // 3-cat Midway/Essex style
        var threeCat = new[]
        {
            new AirOpsLaunchPointMeta(true, false, true, false, false, 0.22f, 0.90f, -4f, 95f),
            new AirOpsLaunchPointMeta(true, false, true, false, false, -0.09f, 0.85f, 1f, 95f),
            new AirOpsLaunchPointMeta(true, false, true, false, false, -0.30f, -0.45f, -6f, 95f)
        };
        var angledRec = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, false, false, -0.05f, -1.10f, -0.32f, 0.50f, -9f)
        };
        var p3 = AirOpsDeckClassifierMath.ClassifyDeck(false, 64000f, threeCat, angledRec);
        var m3 = AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(in p3, 2.25f, threeCat, angledRec);
        Expect(m3.LaunchPointCount == 3 && m3.HasAnySimultaneousRecoveryCatapult, "3-cat matrix invalid.");
        Expect(m3.AllowLaunchDuringRecovery(0), "3-cat starboard bow cat must be clear.");
        Expect(!m3.AllowLaunchDuringRecovery(2), "3-cat waist cat must be blocked.");
        Expect(!m3.AreLaunchPointsConflicting(0, 1) && !m3.AreLaunchPointsConflicting(0, 2), "3-cat safe pairs failed.");
        Expect(m3.AreLaunchPointsConflicting(1, 2), "3-cat encroaching bow + waist must conflict.");

        // 2-cat Clemenceau/CdG style (1 bow clear, 1 waist blocked)
        var twoCat = new[]
        {
            new AirOpsLaunchPointMeta(true, false, true, false, false, 0.21f, 0.70f, -2f, 75f),
            new AirOpsLaunchPointMeta(true, false, true, false, false, -0.25f, -0.35f, -8f, 75f)
        };
        var p2 = AirOpsDeckClassifierMath.ClassifyDeck(false, 32700f, twoCat, angledRec);
        var m2 = AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(in p2, 1.95f, twoCat, angledRec);
        Expect(m2.LaunchPointCount == 2 && m2.HasAnySimultaneousRecoveryCatapult, "2-cat matrix invalid.");
        Expect(m2.AllowLaunchDuringRecovery(0) && !m2.AllowLaunchDuringRecovery(1), "2-cat bow clear / waist blocked failed.");
        Expect(!m2.AreLaunchPointsConflicting(0, 1), "2-cat pair (0,1) should be safe.");
    }

    private static void CheckSmallDeckCrossDomainSeparation()
    {
        var stovlProfile = new AirOpsDeckProfile(AirOpsDeckKind.Stovl, 0f, isSmallMixedDeck: true, 0, false, 39000f);
        Expect(AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in stovlProfile, candidateIsHelicopter: true, fixedWingOpsActive: true, helicopterOpsActive: false),
            "Small mixed deck must block helo when fixed-wing active.");
        Expect(AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in stovlProfile, candidateIsHelicopter: false, fixedWingOpsActive: false, helicopterOpsActive: true),
            "Small mixed deck must block fixed-wing when helo active.");
        Expect(!AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in stovlProfile, candidateIsHelicopter: false, fixedWingOpsActive: true, helicopterOpsActive: false),
            "Small mixed deck must not block same-domain ops.");

        var cvnProfile = new AirOpsDeckProfile(AirOpsDeckKind.Catobar, -9f, isSmallMixedDeck: false, 4, true, 97000f);
        Expect(!AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in cvnProfile, candidateIsHelicopter: true, fixedWingOpsActive: true, helicopterOpsActive: true),
            "Large CVN must not block cross-domain ops.");
    }

    private static void CheckStovlRunLengthsAndAvailability()
    {
        Expect(AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Light, 0f) == 0f, "Light STOVL run must be 0 ft.");
        float medLow = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Medium, 5f);
        float medHigh = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Medium, 25f);
        float heavyLow = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Heavy, 10f);
        float heavyHigh = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Heavy, 30f);
        Expect(Math.Abs(medLow - 350f) < 0.01f && Math.Abs(medHigh - 250f) < 0.01f, $"Medium STOVL run mismatch: {medLow}, {medHigh}.");
        Expect(Math.Abs(heavyLow - 450f) < 0.01f && Math.Abs(heavyHigh - 350f) < 0.01f, $"Heavy STOVL run mismatch: {heavyLow}, {heavyHigh}.");

        float medNan = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Medium, float.NaN);
        Expect(float.IsFinite(medNan) && medNan == 350f, $"NaN WOD must sanitize safely: {medNan}.");

        // Tarawa-style geometry (bowZ = 1.89 u)
        var tarawaLaunches = new[]
        {
            new AirOpsLaunchPointMeta(false, false, false, true, false, -0.2f, 1.0f, 0f, 0f),   // forward short spot ~196 ft
            new AirOpsLaunchPointMeta(false, false, true, true, false, -0.1331f, -1.3f, 1f, 0f) // aft rolling lane ~703 ft
        };
        var tarawaProfile = AirOpsDeckClassifierMath.ClassifyDeck(false, 39000f, tarawaLaunches, ReadOnlySpan<AirOpsRecoveryPointMeta>.Empty);
        var tarawaMatrix = AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(in tarawaProfile, 1.89f, tarawaLaunches, ReadOnlySpan<AirOpsRecoveryPointMeta>.Empty);
        float shortSpotFt = tarawaMatrix.GetAvailableRunFeet(0);
        float fullLaneFt = tarawaMatrix.GetAvailableRunFeet(1);
        Expect(shortSpotFt > 180f && shortSpotFt < 220f, $"Expected ~196 ft short spot, got {shortSpotFt}.");
        Expect(fullLaneFt > 680f && fullLaneFt < 730f, $"Expected ~703 ft rolling lane, got {fullLaneFt}.");
        Expect(tarawaMatrix.HasAnyRollingVtolPoint, "Tarawa must report HasAnyRollingVtolPoint.");
        Expect(tarawaMatrix.GetAvailableRunFeet(-1) == 0f && tarawaMatrix.GetAvailableRunFeet(99) == 0f, "OOB GetAvailableRunFeet must return 0.");

        // VTOL-only ship (no VehicleType.Plane rolling spot) still measures geometric forward run
        var vtolOnly = new[]
        {
            new AirOpsLaunchPointMeta(false, false, false, true, false, -0.15f, -0.8f, 0f, 0f) // ~593 ft
        };
        var voProfile = AirOpsDeckClassifierMath.ClassifyDeck(false, 20000f, vtolOnly, ReadOnlySpan<AirOpsRecoveryPointMeta>.Empty);
        var voMatrix = AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(in voProfile, 1.89f, vtolOnly, ReadOnlySpan<AirOpsRecoveryPointMeta>.Empty);
        Expect(!voMatrix.HasAnyRollingVtolPoint && voMatrix.MaxVtolAvailableRunFeet > 550f, "VTOL-only deck must compute forward geometric run.");
    }

    private static void CheckConflictMatrixZeroGc()
    {
        var launches = new[]
        {
            new AirOpsLaunchPointMeta(true, false, true, true, false, 0.2431f, 1.0175f, -5.45f, 100f),
            new AirOpsLaunchPointMeta(true, false, true, true, false, -0.06f, 0.926f, -1.86f, 100f),
            new AirOpsLaunchPointMeta(true, false, true, true, false, -0.288f, -0.3746f, -5.88f, 100f),
            new AirOpsLaunchPointMeta(true, false, true, true, false, -0.4757f, -0.63f, 0.04f, 100f)
        };
        var recoveries = new[]
        {
            new AirOpsRecoveryPointMeta(true, true, true, false, -0.031f, -1.19f, 0f, 0f, -9f)
        };
        var profile = AirOpsDeckClassifierMath.ClassifyDeck(false, 97000f, launches, recoveries);
        var matrix = AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(in profile, 2.474f, launches, recoveries);

        // Warmup
        _ = matrix.AllowLaunchDuringRecovery(0);
        _ = matrix.AreLaunchPointsConflicting(1, 2);
        _ = matrix.GetAvailableRunFeet(0);
        _ = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Medium, 15f);
        _ = AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in profile, true, true, false);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            _ = matrix.AllowLaunchDuringRecovery(i & 3);
            _ = matrix.AreLaunchPointsConflicting(i & 3, (i + 1) & 3);
            _ = matrix.GetAvailableRunFeet(i & 3);
            _ = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(AirOpsLoadoutWeightTier.Heavy, 20f);
            _ = AirOpsDeckClassifierMath.ShouldBlockSmallDeckCrossDomainOps(in profile, false, true, true);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Expect(allocated == 0, $"Conflict matrix hot-loop allocated {allocated} bytes (expected 0).");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new Exception("AirOpsDeckClassifierTests FAIL: " + message);
    }
}
