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

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new Exception("AirOpsDeckClassifierTests FAIL: " + message);
    }
}
