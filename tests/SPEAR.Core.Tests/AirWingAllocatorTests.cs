using System;
using SPEAR.Core;

internal static class AirWingAllocatorTests
{
    public static void RunAll()
    {
        TestDualHattedSeadCredit();
        TestSwingRoleEscortCreditAndCap();
        TestOpportunityCostPreservationAndPromotion();
        TestSharedAmmoDryRunAndUnderflowGuard();
        TestLookaheadMonotonicDeadlineAndAmmoGate();
        TestConcurrentSecondaryGate();
        TestBdaThreatMemory();
        TestAmphibiousAndAttackHeloDoctrine();
        TestTargetDomainMatchingAndDeadOnlyFallback();
        TestLaunchDriftViability();
        TestCapUmbrellaProximityAndFallback();
        TestSalvoDensityPreferenceAgainstAreaSam();
        TestZeroGcAllocation();
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("AirWingAllocatorTests FAILED: " + message);
    }

    private static void TestDualHattedSeadCredit()
    {
        // EA-18G (2 HARMs) reaches from safe 50 nm EW orbit -> 0.5 SEAD credit.
        float twoHarmCredit = AirWingAllocatorMath.ComputeDualHattedSeadCredit(
            hasJammer: true, armCount: 2, maxArmRangeNm: 60f,
            AirOpsSamThreatTier.HeavyAreaSam, targetMaxSamRangeNm: 45f, safeEwOrbitRangeNm: 50f);
        Expect(Math.Abs(twoHarmCredit - 0.5f) < 1e-5f, $"Expected 0.5 credit for 2-HARM EA-18G, got {twoHarmCredit}");

        // 4 HARMs reaching from safe orbit -> 1.0 credit.
        float fourHarmCredit = AirWingAllocatorMath.ComputeDualHattedSeadCredit(
            hasJammer: true, armCount: 4, maxArmRangeNm: 60f,
            AirOpsSamThreatTier.HeavyAreaSam, targetMaxSamRangeNm: 45f, safeEwOrbitRangeNm: 50f);
        Expect(Math.Abs(fourHarmCredit - 1.0f) < 1e-5f, $"Expected 1.0 credit for 4-HARM dual-hatted jet, got {fourHarmCredit}");

        // 1 HARM -> clamped floor 0.25 credit.
        float oneHarmCredit = AirWingAllocatorMath.ComputeDualHattedSeadCredit(
            hasJammer: true, armCount: 1, maxArmRangeNm: 60f,
            AirOpsSamThreatTier.MediumAreaSam, targetMaxSamRangeNm: 25f, safeEwOrbitRangeNm: 40f);
        Expect(Math.Abs(oneHarmCredit - 0.25f) < 1e-5f, $"Expected 0.25 floor credit for 1-HARM, got {oneHarmCredit}");

        // Short-range ARM cannot reach from safe standoff EW orbit -> 0.0 credit.
        float shortArmCredit = AirWingAllocatorMath.ComputeDualHattedSeadCredit(
            hasJammer: true, armCount: 2, maxArmRangeNm: 25f,
            AirOpsSamThreatTier.HeavyAreaSam, targetMaxSamRangeNm: 45f, safeEwOrbitRangeNm: 60f);
        Expect(shortArmCredit == 0f, $"Short ARM below safe EW orbit must yield 0 credit, got {shortArmCredit}");

        // Non-jammer or 0 ARMs -> 0.0 credit.
        Expect(AirWingAllocatorMath.ComputeDualHattedSeadCredit(false, 4, 80f, AirOpsSamThreatTier.HeavyAreaSam, 45f, 50f) == 0f,
            "Non-jammer must yield 0 dual-hatted credit.");
        Expect(AirWingAllocatorMath.ComputeDualHattedSeadCredit(true, 0, 80f, AirOpsSamThreatTier.HeavyAreaSam, 45f, 50f) == 0f,
            "Zero-ARM jammer must yield 0 dual-hatted credit.");

        Console.WriteLine("PASS: dual-hatted EW+SEAD ARM credit & standoff reach gate");
    }

    private static void TestSwingRoleEscortCreditAndCap()
    {
        Expect(Math.Abs(AirWingAllocatorMath.ComputeSwingRoleEscortCredit(35f, false, false) - 0.5f) < 1e-5f,
            "BVR striker (>= 25 nm) must yield 0.5 escort credit.");
        Expect(AirWingAllocatorMath.ComputeSwingRoleEscortCredit(10f, false, false) == 0f,
            "IR-only striker (< 25 nm) must yield 0 escort credit.");
        Expect(Math.Abs(AirWingAllocatorMath.ComputeSwingRoleEscortCredit(40f, true, false) - 1.0f) < 1e-5f,
            "Dedicated fighter must yield 1.0 escort credit.");
        Expect(AirWingAllocatorMath.ComputeSwingRoleEscortCredit(40f, true, true) == 0f,
            "Buddy-tanker must yield 0 escort credit.");

        // Cap swing-role escort credit at 50% of required escort credit.
        float capped = AirWingAllocatorMath.ComputeCappedSwingEscortCredit(
            requiredEscortCredit: 4f, dedicatedEscortCredit: 0f, rawSwingEscortCredit: 3f);
        Expect(Math.Abs(capped - 2.0f) < 1e-5f, $"Expected swing credit capped at 2.0 (50% of 4), got {capped}");

        // Never exceed remaining deficit when dedicated fighters already cover most of demand.
        float deficitCapped = AirWingAllocatorMath.ComputeCappedSwingEscortCredit(
            requiredEscortCredit: 4f, dedicatedEscortCredit: 3.5f, rawSwingEscortCredit: 2f);
        Expect(Math.Abs(deficitCapped - 0.5f) < 1e-5f, $"Expected deficit-capped 0.5, got {deficitCapped}");

        Expect(AirWingAllocatorMath.ComputeCappedSwingEscortCredit(4f, 4f, 2f) == 0f,
            "Fully met escort demand must add 0 swing credit.");

        Console.WriteLine("PASS: swing-role BVR escort credit, 50% cap, IR=0, buddy-tanker=0");
    }

    private static void TestOpportunityCostPreservationAndPromotion()
    {
        // Preserving scarce specialists: F/A-18F (dedicated strike/no last-CAP hit) beats stealing
        // the last F/A-18E needed for CAP.
        float fa18fStrikeScore = AirWingAllocatorMath.ComputeOpportunityCostScore(
            baseRoleFit: 100f, remainingProvidersOfOtherRole: 0, neededProvidersOfOtherRole: 0, wouldEliminateLastProvider: false);
        float fa18eStealingLastCapScore = AirWingAllocatorMath.ComputeOpportunityCostScore(
            baseRoleFit: 100f, remainingProvidersOfOtherRole: 1, neededProvidersOfOtherRole: 2, wouldEliminateLastProvider: true);
        Expect(fa18fStrikeScore > fa18eStealingLastCapScore,
            "Specialist preservation must favor F/A-18F over stealing last F/A-18E CAP provider.");

        // Wave 2 promotion: once F/A-18F = 0 and CAP demand is met (needed = 0), F/A-18E scores full fit.
        float fa18ePromotedScore = AirWingAllocatorMath.ComputeOpportunityCostScore(
            baseRoleFit: 100f, remainingProvidersOfOtherRole: 4, neededProvidersOfOtherRole: 0, wouldEliminateLastProvider: false);
        Expect(Math.Abs(fa18ePromotedScore - 100f) < 1e-5f,
            "Multi-role survivor with no competing deficit must receive full role fit.");

        // NaN fit safety guard.
        float nanScore = AirWingAllocatorMath.ComputeOpportunityCostScore(float.NaN, 1, 2, false);
        Expect(float.IsFinite(nanScore), "Opportunity-cost score must stay finite for NaN fit.");

        Console.WriteLine("PASS: opportunity-cost specialist preservation & attrition promotion");
    }

    private static void TestSharedAmmoDryRunAndUnderflowGuard()
    {
        float ammoPts = 100f;
        int[] acctAvail = { 4, 2 }; // e.g., 4 AIM-120, 2 AGM-84
        int[] capCost = { 2, 0 };
        int[] strikeCost = { 2, 2 };

        // Reserve 1 CAP jet (2 AIM-120, 20 pts) first.
        Expect(AirWingAllocatorMath.CanDeductAmmo(ammoPts, 20f, 1, acctAvail, capCost), "CAP deduction must succeed.");
        AirWingAllocatorMath.DeductAmmo(ref ammoPts, 20f, 1, acctAvail, capCost);
        Expect(Math.Abs(ammoPts - 80f) < 1e-5f && acctAvail[0] == 2 && acctAvail[1] == 2,
            "Exact CAP deduction failed.");

        // Now only 1 strike jet fits (2 AIM-120 remaining); requesting 2 must fail cleanly.
        Expect(!AirWingAllocatorMath.CanDeductAmmo(ammoPts, 30f, 2, acctAvail, strikeCost),
            "Insufficient shared AIM-120 must block 2-ship strike dry-run.");
        Expect(AirWingAllocatorMath.CanDeductAmmo(ammoPts, 30f, 1, acctAvail, strikeCost),
            "Single strike jet matching remaining shared ammo must pass.");
        AirWingAllocatorMath.DeductAmmo(ref ammoPts, 30f, 1, acctAvail, strikeCost);
        Expect(acctAvail[0] == 0 && acctAvail[1] == 0, "Exact strike deduction must hit 0 cleanly.");

        // Overflow / negative / NaN / zero count guards.
        int[] hugeCost = { int.MaxValue, 0 };
        int[] smallAvail = { 10, 10 };
        Expect(!AirWingAllocatorMath.CanDeductAmmo(100f, 1f, 2, smallAvail, hugeCost),
            "Integer overflow cost must be rejected.");
        Expect(!AirWingAllocatorMath.CanDeductAmmo(100f, 10f, 0, smallAvail, capCost),
            "Zero launch count must be rejected.");
        Expect(!AirWingAllocatorMath.CanDeductAmmo(float.NaN, 10f, 1, smallAvail, capCost),
            "NaN ammo points must be rejected.");

        // Underflow clamp on DeductAmmo.
        float lowPts = 5f;
        int[] lowAcct = { 1, 0 };
        AirWingAllocatorMath.DeductAmmo(ref lowPts, 20f, 1, lowAcct, capCost);
        Expect(lowPts == 0f && lowAcct[0] == 0, "DeductAmmo must clamp floor at 0.");

        Console.WriteLine("PASS: shared ammo dry-run, AIM-120 reservation, overflow & underflow guards");
    }

    private static void TestLookaheadMonotonicDeadlineAndAmmoGate()
    {
        // Effective wait scales with timings multiplier (clamped [60, 900], 10s at >= 1000x).
        Expect(Math.Abs(AirWingAllocatorMath.ComputeEffectiveLookaheadWaitSec(900f, 1f) - 900f) < 1e-3f,
            "1x wait must be 900 s.");
        Expect(Math.Abs(AirWingAllocatorMath.ComputeEffectiveLookaheadWaitSec(900f, 3f) - 300f) < 1e-3f,
            "3x wait must be 300 s.");
        Expect(Math.Abs(AirWingAllocatorMath.ComputeEffectiveLookaheadWaitSec(900f, 1000f) - 10f) < 1e-3f,
            "Cheater 1000x wait must be 10 s.");

        // Monotonic deadline: starting at t=100, still valid at t=999, expired at t=1000.
        Expect(AirWingAllocatorMath.CanUpdateLookaheadHold(100.0, 999.0, 900f, 1f, hasPostCooldownAmmo: true, turningAroundMakesViable: true),
            "Hold before monotonic deadline must remain active.");
        Expect(!AirWingAllocatorMath.CanUpdateLookaheadHold(100.0, 1000.0, 900f, 1f, hasPostCooldownAmmo: true, turningAroundMakesViable: true),
            "Hold at monotonic deadline must expire.");

        // Zero post-cooldown ammo rejects hold immediately.
        Expect(!AirWingAllocatorMath.CanUpdateLookaheadHold(100.0, 110.0, 900f, 1f, hasPostCooldownAmmo: false, turningAroundMakesViable: true),
            "Returning jets with 0 post-cooldown ammo must reject lookahead hold.");

        // Emergency surface threat radius: max(80, staticAshm + 20).
        Expect(Math.Abs(AirWingAllocatorMath.ComputeEmergencySurfaceThreatRadiusNm(0f) - 80f) < 1e-5f,
            "Floor emergency radius must be 80 nm.");
        Expect(Math.Abs(AirWingAllocatorMath.ComputeEmergencySurfaceThreatRadiusNm(120f) - 140f) < 1e-5f,
            "Emergency radius with 120 nm AShM must be 140 nm.");

        Expect(AirWingAllocatorMath.ShouldEmergencyLaunch(139f, 120f, 200f, 300f, targetOpeningRange: false),
            "Threat closing inside 140 nm must force emergency launch.");
        Expect(!AirWingAllocatorMath.ShouldEmergencyLaunch(150f, 120f, 200f, 300f, targetOpeningRange: false),
            "Threat outside 140 nm with non-escaping target must not force emergency launch.");
        Expect(AirWingAllocatorMath.ShouldEmergencyLaunch(400f, 50f, 276f, 300f, targetOpeningRange: true),
            "Escaping target at >= 0.92 * reach must force emergency launch.");
        Expect(!AirWingAllocatorMath.ShouldEmergencyLaunch(400f, 50f, 276f, 300f, targetOpeningRange: false),
            "Closing target at 0.92 * reach must not trigger escaping-target override.");

        Console.WriteLine("PASS: lookahead monotonic deadline, post-cooldown ammo gate & emergency override");
    }

    private static void TestConcurrentSecondaryGate()
    {
        Expect(AirWingAllocatorMath.CanLaunchConcurrentSecondary(false, false),
            "Secondary allowed when primary is not in lookahead hold.");
        Expect(!AirWingAllocatorMath.CanLaunchConcurrentSecondary(true, false),
            "Secondary blocked when primary holds and remaining pool cannot cover both.");
        Expect(AirWingAllocatorMath.CanLaunchConcurrentSecondary(true, true),
            "Secondary allowed when primary holds and remaining pool passes dry-run.");

        Console.WriteLine("PASS: concurrent secondary target gate");
    }

    private static void TestBdaThreatMemory()
    {
        // Confirmed sunk downgrades immediately.
        var sunk = AirWingAllocatorMath.EvaluateBdaThreatMemory(
            isConfirmedSunk: true, hasLiveTrack: true, lastLiveTrackSec: 100.0, nowSec: 100.0,
            AirOpsSamThreatTier.HeavyAreaSam, 90f);
        Expect(sunk.Tier == AirOpsSamThreatTier.None && sunk.SamRangeNm == 0f && sunk.Expired,
            "Confirmed sunk must drop SAM tier immediately.");

        // Lost/dormant track holds for 1200 s.
        var held = AirWingAllocatorMath.EvaluateBdaThreatMemory(
            isConfirmedSunk: false, hasLiveTrack: false, lastLiveTrackSec: 100.0, nowSec: 1299.0,
            AirOpsSamThreatTier.HeavyAreaSam, 90f);
        Expect(held.Tier == AirOpsSamThreatTier.HeavyAreaSam && Math.Abs(held.SamRangeNm - 90f) < 1e-5f && !held.Expired,
            "Dormant track at 1199 s must retain remembered SAM tier.");

        // Lost/dormant track decays strictly past 1200 s.
        var decayed = AirWingAllocatorMath.EvaluateBdaThreatMemory(
            isConfirmedSunk: false, hasLiveTrack: false, lastLiveTrackSec: 100.0, nowSec: 1301.0,
            AirOpsSamThreatTier.HeavyAreaSam, 90f);
        Expect(decayed.Tier == AirOpsSamThreatTier.None && decayed.SamRangeNm == 0f && decayed.Expired,
            "Dormant track at 1201 s must decay to None.");

        // Clock rewind / negative elapsed expires cleanly.
        var rewind = AirWingAllocatorMath.EvaluateBdaThreatMemory(
            isConfirmedSunk: false, hasLiveTrack: false, lastLiveTrackSec: 500.0, nowSec: 100.0,
            AirOpsSamThreatTier.MediumAreaSam, 30f);
        Expect(rewind.Expired && rewind.Tier == AirOpsSamThreatTier.None,
            "Negative elapsed time must expire BDA memory cleanly.");

        Console.WriteLine("PASS: BDA confirmed-kill downgrade & 1200s stale-track threat memory");
    }

    private static void TestAmphibiousAndAttackHeloDoctrine()
    {
        // Non-standoff LHA/LHD always holds back vs MediumAreaSam / HeavyAreaSam.
        Expect(!AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, true, AirOpsSamThreatTier.MediumAreaSam, 20f, 80f, true),
            "Non-standoff LHA must hold back vs MediumAreaSam.");
        Expect(!AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, false, AirOpsSamThreatTier.HeavyAreaSam, 20f, 80f, true),
            "Non-standoff LHA must hold back vs HeavyAreaSam.");

        // Allows land/infra with None/PointDefense SAM.
        Expect(AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, true, AirOpsSamThreatTier.PointDefense, 50f, 80f, false),
            "Non-standoff LHA must allow land/infra vs PointDefense.");

        // Allows closing PointDefense/undefended ARG vessels <= min(maxReach, 60 nm).
        Expect(AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, false, AirOpsSamThreatTier.None, 55f, 80f, true),
            "Non-standoff LHA must allow closing undefended ARG threat inside 60 nm.");
        Expect(!AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, false, AirOpsSamThreatTier.None, 65f, 80f, true),
            "Non-standoff LHA must reject naval target outside 60 nm ARG cap.");
        Expect(!AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, false, AirOpsSamThreatTier.None, 30f, 80f, false),
            "Non-standoff LHA must reject non-closing naval target.");

        // Standoff-equipped Lightning Carrier (isAmphibiousWithoutStandoff = false) unlocks naturally.
        Expect(AirWingAllocatorMath.IsAmphibiousTargetAllowed(false, false, AirOpsSamThreatTier.HeavyAreaSam, 120f, 200f, false),
            "Standoff-capable LHA must unlock maritime standoff.");

        // Attack helo eligibility excludes ASW-only loadouts.
        Expect(AirWingAllocatorMath.IsAttackHeloEligible(true, true, false), "Armed attack helo must be eligible.");
        Expect(!AirWingAllocatorMath.IsAttackHeloEligible(true, true, true), "ASW-only helo must be excluded.");
        Expect(!AirWingAllocatorMath.IsAttackHeloEligible(true, false, false), "Unarmed helo must be excluded.");
        Expect(!AirWingAllocatorMath.IsAttackHeloEligible(false, true, false), "Fixed-wing must return false from helo check.");

        Console.WriteLine("PASS: amphibious LHA/LHD restraint & attack helicopter eligibility");
    }

    private static void TestTargetDomainMatchingAndDeadOnlyFallback()
    {
        var heavyExhaustedWithArm = new AirOpsStrikePlanInput(
            targetSamTier: AirOpsSamThreatTier.HeavyAreaSam,
            targetMaxSamRangeNm: 60f,
            targetPriority: AirOpsTargetPriority.HighValue,
            isNavalTarget: true,
            hasViableBomb: true,
            hasViableMissile: false,
            maxMissileStandoffNm: 0f,
            hasViableArmLoadout: true,
            maxArmRangeNm: 60f,
            availableSeadAircraft: 4,
            aiPluginActive: true);

        var deadPlan = AirOpsStrikePlanMath.SelectStrikePlanForDomain(in heavyExhaustedWithArm, AirOpsTargetDomain.Naval, standoffExhausted: true);
        Expect(!deadPlan.Scrubbed && deadPlan.SelectedKind == AirOpsStrikeKind.Sead,
            $"Expected DEAD-only SEAD fallback when standoff exhausted with 4 viable ARMs, got {deadPlan.SelectedKind} (scrubbed={deadPlan.Scrubbed}).");

        var heavyExhaustedNoArm = new AirOpsStrikePlanInput(
            targetSamTier: AirOpsSamThreatTier.HeavyAreaSam,
            targetMaxSamRangeNm: 60f,
            targetPriority: AirOpsTargetPriority.HighValue,
            isNavalTarget: true,
            hasViableBomb: true,
            hasViableMissile: false,
            maxMissileStandoffNm: 0f,
            hasViableArmLoadout: false,
            maxArmRangeNm: 0f,
            availableSeadAircraft: 0,
            aiPluginActive: true);

        var holdPlan = AirOpsStrikePlanMath.SelectStrikePlanForDomain(in heavyExhaustedNoArm, AirOpsTargetDomain.Land, standoffExhausted: true);
        Expect(holdPlan.Scrubbed && holdPlan.SelectedKind == AirOpsStrikeKind.None,
            "Standoff exhausted with no viable ARMs must scrub cleanly instead of sending unescorted bombs.");

        Console.WriteLine("PASS: target domain matching & DEAD-only fallback");
    }

    private static void TestLaunchDriftViability()
    {
        Expect(AirWingAllocatorMath.IsLaunchDriftViable(2, 4, true, AirOpsSamThreatTier.HeavyAreaSam),
            "2 of 4 strikers with intact support must remain viable.");
        Expect(AirWingAllocatorMath.IsLaunchDriftViable(1, 2, true, AirOpsSamThreatTier.MediumAreaSam),
            "1 of 2 strikers (50%) with intact support must remain viable.");
        Expect(!AirWingAllocatorMath.IsLaunchDriftViable(1, 4, true, AirOpsSamThreatTier.MediumAreaSam),
            "1 of 4 strikers (< 2 and < 50%) must abort.");
        Expect(!AirWingAllocatorMath.IsLaunchDriftViable(2, 4, false, AirOpsSamThreatTier.HeavyAreaSam, isStandoffMissile: false),
            "Lost required support against HeavyAreaSam (non-standoff) must abort.");
        Expect(AirWingAllocatorMath.IsLaunchDriftViable(2, 4, false, AirOpsSamThreatTier.HeavyAreaSam, isStandoffMissile: true),
            "2+ standoff missile strikers may proceed even if support lost.");

        Console.WriteLine("PASS: launch-time drift viability guard");
    }

    private static void TestCapUmbrellaProximityAndFallback()
    {
        Expect(AirWingAllocatorMath.IsWithinCapUmbrella(49.9f), "49.9 nm must be inside 50 nm umbrella.");
        Expect(AirWingAllocatorMath.IsWithinCapUmbrella(50.0f), "50.0 nm must be inside 50 nm umbrella.");
        Expect(!AirWingAllocatorMath.IsWithinCapUmbrella(50.1f), "50.1 nm must be outside 50 nm umbrella.");
        Expect(!AirWingAllocatorMath.IsWithinCapUmbrella(float.NaN), "NaN distance must be outside umbrella.");

        Expect(!AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(true, "Recon", allowMultiRoleFallback: false),
            "Recon must be rejected without multi-role fallback.");
        Expect(!AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(true, "ReconPod", allowMultiRoleFallback: true),
            "Recon must still be rejected with multi-role fallback.");
        Expect(AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(true, "AntiShip", allowMultiRoleFallback: true),
            "Non-Recon multi-role fighter loadout must be allowed on fallback.");
        Expect(!AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(false, "CAP", allowMultiRoleFallback: true),
            "Non-fighter unit role must still be rejected.");

        Console.WriteLine("PASS: 50 nm CAP umbrella proximity & multi-role CAP fallback");
    }

    private static void TestSalvoDensityPreferenceAgainstAreaSam()
    {
        // 4x Harpoon (AntiShipHeavy, 60 min ready-up) must decisively beat 2x Harpoon (AntiShip, 30 min)
        // against MediumAreaSam and HeavyAreaSam targets even with slower spot time.
        float fourAshm = 100f + AirWingAllocatorMath.ComputeSalvoWeightBonus(
            AirWingRoleFlags.AntiShip, antiShipMissileCount: 4, landAttackMissileCount: 0, armCount: 0, AirOpsSamThreatTier.HeavyAreaSam)
            - Math.Min(15f, 3600f * 0.01f);
        float twoAshm = 100f + AirWingAllocatorMath.ComputeSalvoWeightBonus(
            AirWingRoleFlags.AntiShip, antiShipMissileCount: 2, landAttackMissileCount: 0, armCount: 0, AirOpsSamThreatTier.HeavyAreaSam)
            - Math.Min(15f, 1800f * 0.01f);
        Expect(fourAshm > twoAshm + 40f, $"4x AShM ({fourAshm}) must decisively beat 2x AShM ({twoAshm}) vs HeavyAreaSam.");

        float fourArm = AirWingAllocatorMath.ComputeSalvoWeightBonus(
            AirWingRoleFlags.Sead, 0, 0, armCount: 4, AirOpsSamThreatTier.HeavyAreaSam);
        float twoArm = AirWingAllocatorMath.ComputeSalvoWeightBonus(
            AirWingRoleFlags.Sead, 0, 0, armCount: 2, AirOpsSamThreatTier.HeavyAreaSam);
        Expect(fourArm > twoArm, "4-ARM SEAD loadout must outscore 2-ARM loadout of equal range.");

        Console.WriteLine("PASS: area-SAM maximum AShM / ARM salvo density preference");
    }

    private static void TestZeroGcAllocation()
    {
        int[] acctAvail = { 12, 8 };
        int[] acctCost = { 2, 2 };

        float RunOnce()
        {
            float sum = 0f;
            sum += AirWingAllocatorMath.ComputeDualHattedSeadCredit(true, 2, 60f, AirOpsSamThreatTier.HeavyAreaSam, 45f, 50f);
            sum += AirWingAllocatorMath.ComputeSwingRoleEscortCredit(35f, false, false);
            sum += AirWingAllocatorMath.ComputeCappedSwingEscortCredit(4f, 1f, 2f);
            sum += AirWingAllocatorMath.ComputeOpportunityCostScore(90f, 1, 2, false);
            float pts = 100f;
            acctAvail[0] = 12;
            acctAvail[1] = 8;
            if (AirWingAllocatorMath.CanDeductAmmo(pts, 10f, 2, acctAvail, acctCost))
                AirWingAllocatorMath.DeductAmmo(ref pts, 10f, 2, acctAvail, acctCost);
            sum += pts;
            sum += AirWingAllocatorMath.ShouldEmergencyLaunch(120f, 100f, 200f, 300f, true) ? 1f : 0f;
            sum += AirWingAllocatorMath.CanUpdateLookaheadHold(0.0, 100.0, 900f, 1f, true, true) ? 1f : 0f;
            sum += AirWingAllocatorMath.EvaluateBdaThreatMemory(false, false, 0.0, 600.0, AirOpsSamThreatTier.HeavyAreaSam, 90f).SamRangeNm;
            sum += AirWingAllocatorMath.IsAmphibiousTargetAllowed(true, true, AirOpsSamThreatTier.PointDefense, 40f, 80f, false) ? 1f : 0f;
            sum += AirWingAllocatorMath.IsWithinCapUmbrella(45f) ? 1f : 0f;
            return sum;
        }

        // Warm up JIT.
        float warm = 0f;
        for (int i = 0; i < 10; i++)
            warm += RunOnce();
        Expect(warm > 0f, "Warm-up produced non-positive sum.");

        long before = GC.GetAllocatedBytesForCurrentThread();
        float total = 0f;
        for (int i = 0; i < 100; i++)
            total += RunOnce();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Expect(total > 0f, "Benchmark produced non-positive sum.");
        Expect(allocated == 0L, $"Core allocator math allocated {allocated} bytes over 100 iterations.");

        Console.WriteLine($"PASS: 100 multi-role allocator scoring & dry-run passes allocated {allocated} bytes");
    }
}
