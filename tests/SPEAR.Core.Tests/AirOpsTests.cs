using System;
using SPEAR.Core;

internal static class AirOpsTests
{
    public static void RunAll()
    {
        CheckDeckGateSnapshot();
        CheckReachMath();
        CheckStrikePlanMath();
        CheckCapAndAlertMath();
        CheckTotAndMarshalMath();
        CheckWave1BStrikeFixesAndFlightProfile();
        CheckThreatRoutingAndCoordinationMath();
        CheckZeroGcAllocations();
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void CheckDeckGateSnapshot()
    {
        var open = AirOpsDeckGateSnapshot.Open(12f);
        Expect(open.IsOpen && open.CanLaunchFixedWing && open.CanLaunchHelicopter && open.CanLaunchHeavyStrike
            && open.ClosureReason == AirOpsDeckClosureReason.None && open.EstimatedDeckCycleDelaySec == 12f,
            "Open deck gate snapshot mismatch.");

        var closed = AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.LaunchesDisabled, float.NaN);
        Expect(!closed.IsOpen && !closed.CanLaunchFixedWing && !closed.CanLaunchHelicopter && !closed.CanLaunchHeavyStrike
            && closed.ClosureReason == AirOpsDeckClosureReason.LaunchesDisabled && closed.EstimatedDeckCycleDelaySec == 0f,
            "Closed deck gate snapshot must sanitize NaN delay and clear launch flags.");

        var neg = AirOpsDeckGateSnapshot.Open(-5f);
        Expect(neg.EstimatedDeckCycleDelaySec == 0f, "Negative deck cycle delay must clamp to 0.");

        Console.WriteLine("PASS: AirOpsDeckGateSnapshot open/closed/bounds");
    }

    private static void CheckReachMath()
    {
        // Organic short-legged aircraft (Yak-38 / A-4 ~220 nmi raw -> 187 nmi usable)
        var yak = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 250f,
            organicCombatRadiusNm: 220f,
            standoffWeaponNm: 10f,
            receiverCanRefuel: false));
        Expect(!yak.IsReachable && !yak.RequiresTanker && Math.Abs(yak.UsableCombatRadiusNm - 187f) < 0.01f
            && Math.Abs(yak.OrganicStrikeReachNm - 197f) < 0.01f,
            "Short-legged non-refuelable jet must NOT reach 250 nmi.");

        // Long-range aircraft (A-6E / Tu-22M ~500 nmi raw -> 425 nmi usable) beyond vanilla 300 nmi cap!
        var intruder = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 410f,
            organicCombatRadiusNm: 500f,
            standoffWeaponNm: 20f,
            receiverCanRefuel: true));
        Expect(intruder.IsReachable && !intruder.RequiresTanker && Math.Abs(intruder.OrganicStrikeReachNm - 445f) < 0.01f,
            "Long-range strike aircraft beyond vanilla 300 nmi cap must be organically reachable.");

        // 1-leg egress tanker extension with embarked tanker launch
        var tankerExtended = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 420f,
            organicCombatRadiusNm: 350f,
            standoffWeaponNm: 30f,
            receiverCanRefuel: true,
            airborneTankerAvailable: false,
            embarkedTankerAvailable: true,
            usableTankerOffloadKg: 25000f,
            cruiseFuelKgPerNm: 8f,
            packageCount: 4,
            oneWayOrganicReachNm: 450f));
        Expect(tankerExtended.IsReachable && tankerExtended.RequiresTanker && tankerExtended.NeedsEmbarkedTankerLaunch
            && tankerExtended.TankerExtensionNm > 0f && tankerExtended.EffectiveReachNm >= 420f,
            "Tanker-extended strike must succeed and flag NeedsEmbarkedTankerLaunch when no tanker is airborne.");

        // Incompatible receiver / no tanker must fail even beyond organic reach
        var noTanker = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 420f,
            organicCombatRadiusNm: 350f,
            standoffWeaponNm: 30f,
            receiverCanRefuel: true,
            airborneTankerAvailable: false,
            embarkedTankerAvailable: false,
            usableTankerOffloadKg: 25000f,
            cruiseFuelKgPerNm: 8f,
            packageCount: 4));
        Expect(!noTanker.IsReachable && !noTanker.RequiresTanker, "Must not extend reach without a compatible tanker.");

        // Tanker multiplier cap <= 1.55x usable combat radius
        float bonus = AirOpsReachMath.ComputeSingleLegTankerBonusNm(
            usableCombatRadiusNm: 300f,
            usableTankerOffloadKg: 500000f,
            cruiseFuelKgPerNm: 5f,
            packageCount: 1);
        Expect(Math.Abs(bonus - 165f) < 0.01f, $"Single-leg multiplier cap must limit bonus to 165 nmi (0.55*300), got {bonus}.");

        // Tight tanker giveaway fuel budget caps bonus below 1.55x
        float tightBonus = AirOpsReachMath.ComputeSingleLegTankerBonusNm(
            usableCombatRadiusNm: 300f,
            usableTankerOffloadKg: 1000f,
            cruiseFuelKgPerNm: 10f,
            packageCount: 2,
            rendezvousOverheadFraction: 0.08f);
        Expect(tightBonus > 20f && tightBonus < 25f, $"Expected fuel-limited bonus ~23.15 nmi, got {tightBonus}.");

        // One-way egress guard: target beyond one-way organic reach cannot rely on egress-only tanker
        var beyondOneWay = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 520f,
            organicCombatRadiusNm: 350f,
            standoffWeaponNm: 20f,
            receiverCanRefuel: true,
            airborneTankerAvailable: true,
            usableTankerOffloadKg: 50000f,
            cruiseFuelKgPerNm: 5f,
            packageCount: 1,
            oneWayOrganicReachNm: 450f));
        Expect(!beyondOneWay.IsReachable, "Egress-only tanker must NOT clear target beyond one-way organic reach.");

        // NaN / zero / negative guards
        var nanTarget = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(float.NaN, 300f, 10f));
        var negTarget = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(-50f, 300f, 10f));
        var zeroPlane = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(10f, 0f, 0f));
        var infPlane = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(100f, float.PositiveInfinity, float.NaN));
        Expect(!nanTarget.IsReachable && !negTarget.IsReachable && !zeroPlane.IsReachable && !infPlane.IsReachable,
            "NaN/negative/zero/Inf reach inputs must return unreachable.");

        // Alternative & edge reach cases
        Expect(AirOpsReachMath.ComputeUsableCombatRadiusNm(100f, 0.1f) == 50f, "Tactical margin must clamp min to 0.50.");
        Expect(AirOpsReachMath.ComputeUsableCombatRadiusNm(100f, 2.5f) == 100f, "Tactical margin must clamp max to 1.00.");
        Expect(AirOpsReachMath.ComputeSingleLegTankerBonusNm(300f, 10000f, 0f, 2) == 0f, "Zero burn rate must return 0 bonus.");
        Expect(AirOpsReachMath.ComputeSingleLegTankerBonusNm(300f, 10000f, 5f, 0) == 0f, "Zero packageCount must return 0 bonus.");
        var zeroDist = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(0f, 200f, 0f));
        Expect(zeroDist.IsReachable && !zeroDist.RequiresTanker, "Zero distance with valid aircraft must be reachable.");
        var standoffOnly = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(50f, 0f, 60f));
        Expect(standoffOnly.IsReachable && !standoffOnly.RequiresTanker, "Valid standoff weapon inside range must be reachable.");

        Console.WriteLine("PASS: AirOpsReachMath organic radius, 1-leg egress tanker, giveaway/1.55x caps, NaN/bounds");
    }

    private static void CheckStrikePlanMath()
    {
        // Verified Sea Power SAM cutoffs: RIM-7M 10 nmi / SA-N-9 8 nmi => PointDefense; SA-N-1 13.5 nmi => MediumAreaSam
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(0f) == AirOpsSamThreatTier.None, "0 nmi must be None.");
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(8.0f) == AirOpsSamThreatTier.PointDefense, "SA-N-9 8 nmi must be PointDefense.");
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(10.0f) == AirOpsSamThreatTier.PointDefense, "RIM-7M 10 nmi must be PointDefense.");
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(13.5f) == AirOpsSamThreatTier.MediumAreaSam, "SA-N-1 13.5 nmi must be MediumAreaSam.");
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(35.0f) == AirOpsSamThreatTier.MediumAreaSam, "35 nmi must be MediumAreaSam.");
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(35.1f) == AirOpsSamThreatTier.HeavyAreaSam, ">35 nmi must be HeavyAreaSam.");
        Expect(AirOpsStrikePlanMath.ClassifySamRangeNm(float.NaN) == AirOpsSamThreatTier.None, "NaN SAM range must be None.");

        // Conservative unidentified hostile warship doctrine
        Expect(AirOpsStrikePlanMath.ClassifyContactSamTier(false, true, false, 0f) == AirOpsSamThreatTier.MediumAreaSam,
            "Unidentified classified hostile warship must conservatively assume MediumAreaSam.");
        Expect(AirOpsStrikePlanMath.ClassifyContactSamTier(false, true, true, 0f) == AirOpsSamThreatTier.None,
            "Unidentified civilian/auxiliary track must not escalate to MediumAreaSam.");
        Expect(AirOpsStrikePlanMath.ClassifyContactSamTier(false, true, false, 0f, esmReportsHeavySam: true) == AirOpsSamThreatTier.HeavyAreaSam,
            "ESM HeavyAreaSam emitter must escalate unidentified contact to HeavyAreaSam.");
        Expect(AirOpsStrikePlanMath.ClassifyContactSamTier(true, true, false, 8f, esmReportsHeavySam: true) == AirOpsSamThreatTier.HeavyAreaSam,
            "ESM HeavyAreaSam emitter must escalate even if visual ID looked short-range.");

        // AShM conservation on PointDefense / undefended target
        var conserve = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.PointDefense, 10f, AirOpsTargetPriority.Escort, true,
            hasViableBomb: true, hasViableMissile: true, maxMissileStandoffNm: 60f,
            hasViableArmLoadout: true, maxArmRangeNm: 45f, availableSeadAircraft: 4, aiPluginActive: true));
        Expect(!conserve.Scrubbed && conserve.SelectedKind == AirOpsStrikeKind.Bomb,
            "Must select Bomb to conserve AShMs vs PointDefense.");

        // Standoff Missile preferred vs HeavyAreaSam
        var standoff = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.HeavyAreaSam, 65f, AirOpsTargetPriority.HighValue, true,
            hasViableBomb: true, hasViableMissile: true, maxMissileStandoffNm: 60f,
            hasViableArmLoadout: true, maxArmRangeNm: 50f, availableSeadAircraft: 4, aiPluginActive: true));
        Expect(!standoff.Scrubbed && standoff.SelectedKind == AirOpsStrikeKind.Missile,
            "Standoff Missile must be chosen first vs HeavyAreaSam.");

        // SEAD viability gate: AGM-45 Shrike (21.5 nmi) must NOT solo-clear SM-2/SA-N-6 (65 nmi), and 2-ship must NOT solo-clear HeavyAreaSam
        Expect(!AirOpsStrikePlanMath.IsSeadViable(AirOpsSamThreatTier.HeavyAreaSam, 65f, true, true, 21.5f, 4),
            "Short-range Shrike (21.5 nmi) must NOT be viable solo vs 65 nmi HeavyAreaSam.");
        Expect(!AirOpsStrikePlanMath.IsSeadViable(AirOpsSamThreatTier.HeavyAreaSam, 65f, true, true, 50f, 2),
            "Small 2-ship SEAD wave must NOT be viable solo vs healthy HeavyAreaSam.");
        Expect(AirOpsStrikePlanMath.IsSeadViable(AirOpsSamThreatTier.HeavyAreaSam, 65f, true, true, 50f, 4),
            "4-ship long-range ARM wave must be viable vs 65 nmi HeavyAreaSam.");
        Expect(!AirOpsStrikePlanMath.IsSeadViable(AirOpsSamThreatTier.MediumAreaSam, 20f, false, true, 45f, 4),
            "SEAD must NOT be viable when AiPlugin is disabled.");

        // HeavyAreaSam with viable long-range 4-ship SEAD and no Missile => SEAD-first with 120-180s re-eval
        var heavySead = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.HeavyAreaSam, 65f, AirOpsTargetPriority.MajorSurface, true,
            hasViableBomb: true, hasViableMissile: false, maxMissileStandoffNm: 0f,
            hasViableArmLoadout: true, maxArmRangeNm: 50f, availableSeadAircraft: 4,
            aiPluginActive: true, canAttachSeadAndJamSupport: true));
        Expect(!heavySead.Scrubbed && heavySead.SelectedKind == AirOpsStrikeKind.Sead && !heavySead.PreferSeadJamBomb
            && heavySead.CooldownSeconds >= 120f && heavySead.CooldownSeconds <= 180f,
            "HeavyAreaSam without Missile must launch SEAD-first with 120-180s re-eval.");

        // MediumAreaSam with SEAD+Jam support => SEAD+Jam+Bomb; without support => SEAD-first
        var medSupported = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.MediumAreaSam, 22f, AirOpsTargetPriority.Escort, true,
            hasViableBomb: true, hasViableMissile: false, maxMissileStandoffNm: 0f,
            hasViableArmLoadout: true, maxArmRangeNm: 25f, availableSeadAircraft: 2,
            aiPluginActive: true, canAttachSeadAndJamSupport: true));
        Expect(!medSupported.Scrubbed && medSupported.SelectedKind == AirOpsStrikeKind.Bomb && medSupported.PreferSeadJamBomb,
            "MediumAreaSam with viable SEAD+Jam support must prefer SEAD+Jam+Bomb.");

        var medUnsupported = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.MediumAreaSam, 22f, AirOpsTargetPriority.Escort, true,
            hasViableBomb: true, hasViableMissile: false, maxMissileStandoffNm: 0f,
            hasViableArmLoadout: true, maxArmRangeNm: 25f, availableSeadAircraft: 2,
            aiPluginActive: true, canAttachSeadAndJamSupport: false));
        Expect(!medUnsupported.Scrubbed && medUnsupported.SelectedKind == AirOpsStrikeKind.Sead
            && medUnsupported.CooldownSeconds >= 120f && medUnsupported.CooldownSeconds <= 180f,
            "MediumAreaSam without Jam support must launch SEAD-first.");

        // Hard suicide scrub: bomb-only vs intact Aegis CG
        var scrub = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.HeavyAreaSam, 75f, AirOpsTargetPriority.HighValue, true,
            hasViableBomb: true, hasViableMissile: false, maxMissileStandoffNm: 0f,
            hasViableArmLoadout: false, maxArmRangeNm: 0f, availableSeadAircraft: 0,
            aiPluginActive: true));
        Expect(scrub.Scrubbed && scrub.SelectedKind == AirOpsStrikeKind.None
            && scrub.CooldownSeconds >= 120f && scrub.CooldownSeconds <= 180f,
            "Bomb-only strike vs intact HeavyAreaSam must scrub with 120-180s re-eval.");

        // Cluster radius clamping [5, 25] nmi
        Expect(AirOpsStrikePlanMath.ComputeClusterRadiusNm(0f, 1) == 5f, "Singleton cluster radius must clamp to 5 nmi.");
        Expect(AirOpsStrikePlanMath.ComputeClusterRadiusNm(1.5f, 2) == 5f, "Tight cluster radius must clamp to 5 nmi.");
        Expect(AirOpsStrikePlanMath.ComputeClusterRadiusNm(10f, 4) == 13f, "Mid cluster radius should pad sibling spread by 3 nmi.");
        Expect(AirOpsStrikePlanMath.ComputeClusterRadiusNm(40f, 6) == 25f, "Wide cluster radius must clamp to 25 nmi.");

        // Dynamic cooldown tiers
        float scrubCd = AirOpsStrikePlanMath.ComputeDynamicCooldownSec(AirOpsCooldownTier.ScrubOrUnreachable, 1f, 0, 2);
        float seadCd = AirOpsStrikePlanMath.ComputeDynamicCooldownSec(AirOpsCooldownTier.SmallOrSead, 1f, 4, 2);
        float alphaCd = AirOpsStrikePlanMath.ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, 1f, 0, 6);
        Expect(scrubCd >= 120f && scrubCd <= 180f, $"Scrub cooldown out of range: {scrubCd}");
        Expect(seadCd >= 600f && seadCd <= 900f, $"SEAD cooldown out of range: {seadCd}");
        Expect(alphaCd >= 1500f && alphaCd <= 2400f, $"Alpha cooldown out of range: {alphaCd}");

        // Alternative & edge cases: high-value standoff opt-in, short AGM rejected vs Heavy/Medium SAM, ready-inventory cooldown
        var hvStandoff = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.PointDefense, 10f, AirOpsTargetPriority.HighValue, true,
            hasViableBomb: true, hasViableMissile: true, maxMissileStandoffNm: 60f,
            hasViableArmLoadout: false, maxArmRangeNm: 0f, availableSeadAircraft: 0,
            aiPluginActive: true, favorStandoffOnHighValue: true));
        Expect(hvStandoff.SelectedKind == AirOpsStrikeKind.Missile, "High-value standoff preference must select Missile when viable.");

        var noWeapons = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.None, 0f, AirOpsTargetPriority.Auxiliary, true,
            hasViableBomb: false, hasViableMissile: false, maxMissileStandoffNm: 0f,
            hasViableArmLoadout: false, maxArmRangeNm: 0f, availableSeadAircraft: 0, aiPluginActive: true));
        Expect(noWeapons.Scrubbed && noWeapons.SelectedKind == AirOpsStrikeKind.None, "No viable Bomb or Missile must scrub.");

        var shortAgmHeavy = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.HeavyAreaSam, 65f, AirOpsTargetPriority.MajorSurface, true,
            hasViableBomb: true, hasViableMissile: true, maxMissileStandoffNm: 20f,
            hasViableArmLoadout: true, maxArmRangeNm: 50f, availableSeadAircraft: 4, aiPluginActive: true));
        Expect(shortAgmHeavy.SelectedKind == AirOpsStrikeKind.Sead, "Short 20 nmi AGM must NOT count as standoff vs 65 nmi HeavyAreaSam.");

        var shortAgmMed = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
            AirOpsSamThreatTier.MediumAreaSam, 22f, AirOpsTargetPriority.Escort, true,
            hasViableBomb: true, hasViableMissile: true, maxMissileStandoffNm: 15f,
            hasViableArmLoadout: true, maxArmRangeNm: 25f, availableSeadAircraft: 2,
            aiPluginActive: true, canAttachSeadAndJamSupport: true));
        Expect(shortAgmMed.SelectedKind == AirOpsStrikeKind.Bomb && shortAgmMed.PreferSeadJamBomb,
            "Short 15 nmi AGM (<18 nmi floor) vs MediumAreaSam must fall back to SEAD+Jam+Bomb.");

        Expect(AirOpsStrikePlanMath.SanitizeTimingsMultiplier(float.NaN) == 1f
            && AirOpsStrikePlanMath.SanitizeTimingsMultiplier(-3f) == 1f
            && AirOpsStrikePlanMath.SanitizeTimingsMultiplier(0f) == 1f,
            "Invalid timings multiplier must sanitize to 1.");
        float alphaReady = AirOpsStrikePlanMath.ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, 1f, remainingReadyStrikeAircraft: 12, plannedLaunchCount: 4);
        float alphaDepleted = AirOpsStrikePlanMath.ComputeDynamicCooldownSec(AirOpsCooldownTier.AlphaStrike, 1f, remainingReadyStrikeAircraft: 0, plannedLaunchCount: 4);
        Expect(alphaReady == 1500f && alphaDepleted == 2400f, $"Expected ready=1500 / depleted=2400, got {alphaReady} / {alphaDepleted}.");

        Console.WriteLine("PASS: AirOpsStrikePlanMath SAM cutoffs, unidentified conservatism, SEAD gate, scrub, clustering, cooldowns");
    }

    private static void CheckCapAndAlertMath()
    {
        // _launchCount counting regression
        Expect(AirOpsCapAndAlertMath.CountTaskAircraft(true, 2) == 2, "Pending 2-ship task must count as 2.");
        Expect(AirOpsCapAndAlertMath.CountTaskAircraft(true, 4) == 4, "Pending 4-ship task must count as 4.");
        Expect(AirOpsCapAndAlertMath.CountTaskAircraft(true, 0) == 1, "Pending task with <= 0 must count as 1.");
        Expect(AirOpsCapAndAlertMath.CountTaskAircraft(false, 2) == 1, "Already-spawned LaunchTask must count as 1.");

        // Alert-5 quota sweep: 0, 2, 4, 6, 8, 12, 24, 36
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(0, 0) == 0, "0 fighters -> quota 0.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(2, 2) == 0, "2 fighters -> quota 0.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(4, 4) == 0, "4 fighters -> quota 0.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(6, 6) == 2, "6 fighters -> quota 2.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(8, 8) == 2, "8 fighters -> quota 2.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(12, 12) == 2, "12 fighters -> even quota 2.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(16, 16) == 4, "16 fighters -> quota 4.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(24, 24) == 4, "24 fighters -> quota 4.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(36, 36) == 4, "36 fighters -> quota 4.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(24, 1) == 0, "Only 1 deck fighter available -> cannot hold full 2-ship QRA.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(24, 3) == 2, "3 deck fighters available -> even cap 2.");

        // Routine draw protection
        Expect(AirOpsCapAndAlertMath.ComputeAvailableForRoutine(4, 2) == 2, "4 on deck with 2 Alert-5 => 2 routine.");
        Expect(AirOpsCapAndAlertMath.ComputeAvailableForRoutine(2, 2) == 0, "2 on deck with 2 Alert-5 => 0 routine.");
        Expect(AirOpsCapAndAlertMath.ComputeAvailableForRoutine(1, 2) == 0, "Deficit must clamp routine availability to 0.");

        // Readiness & replenishment
        Expect(AirOpsCapAndAlertMath.ComputeAlert5ReadyUpSec(900f) == 300f, "Alert-5 must cap slow ready-up to 300s.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5ReadyUpSec(120f) == 120f, "Alert-5 must preserve faster pre-prepared 120s.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5ReadyUpSec(float.NaN) == 300f, "NaN ready-up must fall back to 300s.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5ReplenishSec(1500f, 1f) == 1500f, "Realistic replenish must be 1500s.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5ReplenishSec(1500f, 5f) == 300f, "Casual replenish scales by 5x.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5ReplenishSec(1500f, 1000000f) == 10f, "Cheater replenish floors at 10s.");

        // Threat-driven CAP scaling including vanilla AShM-only bug (hostileAir == 0 && inboundMissiles > 0)
        int ashmOnlyCap = AirOpsCapAndAlertMath.ComputeDesiredCap(0, 6, sustainableNonAlert5Cap: 8, isNightCapable: true);
        Expect(ashmOnlyCap == 6, $"AShM-only salvo (0 air, 6 missiles) must scale CAP to 6 (not vanilla clamp 2), got {ashmOnlyCap}.");
        Expect(AirOpsCapAndAlertMath.ComputeDesiredCap(0, 0, 8, true, basePeacetimeCap: 2) == 2, "Peacetime CAP baseline = 2.");
        Expect(AirOpsCapAndAlertMath.ComputeDesiredCap(3, 0, 8, true) == 6, "3 hostile aircraft => 6 CAP.");
        Expect(AirOpsCapAndAlertMath.ComputeDesiredCap(10, 10, 6, true) == 6, "CAP must clamp to sustainable even non-Alert-5 cap.");
        Expect(AirOpsCapAndAlertMath.ComputeDesiredCap(4, 4, 8, false) == 0, "Non-night-capable deck at night => 0 CAP.");

        // Strike section sizing: <=2 launch points cap at 2; >2 launch points allow 4 (or 3 remainder)
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(6, 6, 2) == 2, "Deck with 2 launch points must cap at 2-ship.");
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(6, 6, 4) == 4, "Deck with 4 launch points & 6 ready launches 4-ship.");
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(3, 5, 4) == 3, "Remainder of 3 on large deck launches 3-ship.");
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(4, 2, 4) == 2, "Only 2 identical ready limits to 2-ship.");
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(1, 4, 4) == 1, "Single remaining launches 1.");

        // Honest kinematics inbound check
        Expect(AirOpsCapAndAlertMath.IsKinematicsThreatInbound(500f, 2000f, 800f, 120f), "Inside close threat radius is inbound regardless of nose angle.");
        Expect(AirOpsCapAndAlertMath.IsKinematicsThreatInbound(1500f, 2000f, 800f, 35f), "Closing within 60 deg inside defense zone is inbound.");
        Expect(!AirOpsCapAndAlertMath.IsKinematicsThreatInbound(1500f, 2000f, 800f, 95f), "Passing tangent outside close radius is NOT inbound.");
        Expect(!AirOpsCapAndAlertMath.IsKinematicsThreatInbound(2500f, 2000f, 800f, 0f), "Outside defense zone is NOT inbound.");

        // Alternative & edge cases
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(5, 5) == 0, "5 fighters -> quota 0.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(6, 2) == 2, "6 fighters with 2 on deck -> quota 2.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(7, 2) == 2, "7 fighters with 2 on deck -> quota 2.");
        Expect(AirOpsCapAndAlertMath.ComputeAlert5Quota(16, 1) == 0, "16 fighters with only 1 on deck -> quota 0.");
        Expect(AirOpsCapAndAlertMath.ComputeDesiredCap(0, 1, 1, true) == 1, "Odd sustainable cap=1 must clamp to 1.");
        Expect(AirOpsCapAndAlertMath.ComputeDesiredCap(0, 0, 8, true, basePeacetimeCap: 0) == 0, "Zero threats with 0 baseline -> 0.");
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(5, 3, 4) == 3, "5 remaining with 3 ready on large deck -> 3-ship.");
        Expect(AirOpsCapAndAlertMath.ComputeStrikeSectionSize(0, 4, 4) == 0, "0 remaining -> 0.");
        Expect(!AirOpsCapAndAlertMath.IsKinematicsThreatInbound(float.NaN, 2000f, 800f, 0f)
            && !AirOpsCapAndAlertMath.IsKinematicsThreatInbound(100f, 0f, 50f, 0f)
            && !AirOpsCapAndAlertMath.IsKinematicsThreatInbound(-10f, 2000f, 800f, 0f),
            "Invalid kinematics inputs must return false.");

        Console.WriteLine("PASS: AirOpsCapAndAlertMath launch counts, Alert-5 quotas, AShM CAP bug fix, sections, kinematics");
    }

    private static void CheckTotAndMarshalMath()
    {
        // Operational difficulty cadence (Globals._currentDificulty 0..4 => 480..120s)
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(4) == 120f, "Difficulty 4 must map to 120s.");
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(3) == 210f, "Difficulty 3 must map to 210s.");
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(2) == 300f, "Difficulty 2 must map to 300s.");
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(1) == 390f, "Difficulty 1 must map to 390s.");
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(0) == 480f, "Difficulty 0 must map to 480s.");
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(-2) == 480f, "Difficulty below 0 must clamp to 480s.");
        Expect(AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(9) == 120f, "Difficulty above 4 must clamp to 120s.");
        Expect(AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(120f, 2) == 300f, "Floor must raise 120s to 300s at difficulty 2.");
        Expect(AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(180f, 4) == 180f, "Floor must preserve 180s at difficulty 4.");
        Expect(AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(float.NaN, 2) == 300f, "NaN base cooldown must fall back to floor.");
        Expect(AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(float.PositiveInfinity, 1) == 390f, "Infinity base cooldown must fall back to floor.");

        // Support wait timeout scaling (clamped 180..1200s)
        float realisticSmallDeck = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(4, 1.0f, 2, 2, 1);
        Expect(realisticSmallDeck >= 180f && realisticSmallDeck <= 1200f,
            $"Realistic 4-aircraft small-deck timeout must be in [180, 1200], got {realisticSmallDeck}.");
        float cheaterTimeout = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(4, 10.0f, 2, 2, 1);
        Expect(cheaterTimeout == 180f, $"Cheater (>=10x) timeout must clamp to 180s, got {cheaterTimeout}.");
        float hugeSlowQueue = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(24, 1.0f, 1, 1, 1);
        Expect(hugeSlowQueue == 1200f, $"Huge slow queue timeout must clamp to 1200s, got {hugeSlowQueue}.");
        float zeroAndNan = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(0, float.NaN, 0, 0, 0);
        Expect(!float.IsNaN(zeroAndNan) && !float.IsInfinity(zeroAndNan) && zeroAndNan == 180f,
            $"Zero/NaN support wait inputs must yield 180s without NaN, got {zeroAndNan}.");
        float nanWithQueue = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(4, float.NaN, 0, 0, 0);
        Expect(!float.IsNaN(nanWithQueue) && nanWithQueue >= 180f && nanWithQueue <= 1200f,
            $"NaN multiplier with queued aircraft must sanitize safely, got {nanWithQueue}.");
        float casualTimeout = AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(8, 2.0f, 2, 2, 1);
        Expect(casualTimeout >= 180f && casualTimeout < AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(8, 1.0f, 2, 2, 1),
            "Higher timings multiplier (2x vs 1x) must reduce support wait timeout.");

        // CSG 20-minute package delta (1200s)
        Expect(AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(1000f, 2199f), "Delta 1199s must be inside 1200s window.");
        Expect(AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(2199f, 1000f), "Symmetric delta 1199s must be inside 1200s window.");
        Expect(AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(1000f, 2200f), "Exact boundary delta 1200s must be inside window.");
        Expect(!AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(1000f, 2201f), "Delta 1201s must be outside 1200s window.");
        Expect(!AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(-10f, 100f), "Negative anchor must return false.");
        Expect(!AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(100f, -10f), "Negative candidate must return false.");
        Expect(!AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(100f, 200f, -1f), "Negative maxDelta must return false.");
        Expect(!AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(float.NaN, 100f), "NaN anchor must return false.");
        Expect(!AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(100f, float.PositiveInfinity), "Infinity candidate must return false.");

        // Multi-axis flank bearings
        Expect(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(0, 1) == 0f, "Single main wing must use 0 deg.");
        Expect(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(0, 2) == -45f
            && AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(1, 2) == 45f,
            "Two main wings must use -45/+45 deg.");
        Expect(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(0, 3) == -50f
            && AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(1, 3) == 0f
            && AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(2, 3) == 50f,
            "Three main wings must use -50/0/+50 deg.");
        Expect(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(0, 4) == -55f
            && AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(1, 4) == -35f
            && AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(2, 4) == 35f
            && AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(3, 4) == 55f,
            "Four main wings must use -55/-35/+35/+55 deg.");
        for (int i = 0; i < 6; i++)
        {
            float absDeg = Math.Abs(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(i, 6));
            Expect(absDeg >= 35f && absDeg <= 60f, $"Six-wing flank {i} offset {absDeg} must stay in [35, 60].");
        }
        Expect(AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(2, 5) == 0f, "Middle of 5 main wings must be 0 deg.");

        // Locked TOT schedule synchronization
        const double lockedTot = 7200.0;
        var jamSched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
            lockedTot, AirOpsPackageElementKind.Jam, 180f, 360f, 0f, 0f, 240f);
        var seadSched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
            lockedTot, AirOpsPackageElementKind.Sead, 180f, 450f, 60f, 0f, 240f);
        var wingA = AirOpsTotAndMarshalMath.ComputeElementSchedule(
            lockedTot, AirOpsPackageElementKind.MainStrike, 200f, 400f, 120f, 300f, 300f);
        var wingB = AirOpsTotAndMarshalMath.ComputeElementSchedule(
            lockedTot, AirOpsPackageElementKind.MainStrike, 240f, 480f, 90f, 0f, 360f);
        Expect(Math.Abs(jamSched.ArrivalTimeSec - (lockedTot - 210.0)) < 0.001, "Jam must arrive at TOT - 210s.");
        Expect(Math.Abs(seadSched.ArrivalTimeSec - (lockedTot - 150.0)) < 0.001, "SEAD must arrive at TOT - 150s.");
        Expect(Math.Abs(wingA.ArrivalTimeSec - lockedTot) < 0.001
            && Math.Abs(wingB.ArrivalTimeSec - lockedTot) < 0.001
            && Math.Abs(wingA.ArrivalTimeSec - wingB.ArrivalTimeSec) < 1.0,
            "Sibling MainStrike wings at different ranges/speeds must synchronize arrival at TOT.");
        Expect(Math.Abs(wingA.DeckReleaseTimeSec - (wingA.PushTimeSec - 300.0)) < 0.001,
            "DeckReleaseTimeSec must equal PushTimeSec - deckSpotAndAssembleSec.");
        Expect(Math.Abs(wingA.PushTimeSec - (lockedTot - 1800.0 - 120.0 - 300.0)) < 0.001,
            "Wing A PushTimeSec must subtract transit, weapon flight, and outbound refuel time.");
        Expect(Math.Abs(wingB.DeckReleaseTimeSec - (wingB.PushTimeSec - 360.0)) < 0.001,
            "Wing B DeckReleaseTimeSec must equal PushTimeSec - deckSpotAndAssembleSec.");
        var nanSched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
            double.NaN, AirOpsPackageElementKind.MainStrike, float.NaN, 0f, -10f, float.PositiveInfinity, float.NaN);
        Expect(!double.IsNaN(nanSched.PushTimeSec) && !double.IsNaN(nanSched.DeckReleaseTimeSec) && !double.IsNaN(nanSched.ArrivalTimeSec),
            "Schedule math must sanitize NaN/Infinity/zero-speed inputs.");

        // Spotted deck barrier (including small-deck deadlock flush)
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: true, targetInvalidOrOutOfRange: true, elementAllReady: true,
            nowSec: 5000.0, elementDeckReleaseSec: 4000.0, maxHoldDeadlineSec: 4500.0,
            freeDeckParkSlots: 1, alert5Quota: 2, urgentRecoveryPending: true) == AirOpsDeckBarrierAction.AbortDeckClosed,
            "Closed deck must take highest priority and return AbortDeckClosed.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: true, elementAllReady: true,
            nowSec: 5000.0, elementDeckReleaseSec: 4000.0, maxHoldDeadlineSec: 4500.0,
            freeDeckParkSlots: 1, alert5Quota: 2, urgentRecoveryPending: true) == AirOpsDeckBarrierAction.AbortTargetInvalid,
            "Invalid/out-of-range target must return AbortTargetInvalid.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: false,
            nowSec: 5000.0, elementDeckReleaseSec: 4000.0, maxHoldDeadlineSec: 4900.0,
            freeDeckParkSlots: 8, alert5Quota: 2, urgentRecoveryPending: false) == AirOpsDeckBarrierAction.AbortTimeout,
            "Past maxHoldDeadlineSec must return AbortTimeout.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: false,
            nowSec: 1000.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 2, alert5Quota: 2, urgentRecoveryPending: false) == AirOpsDeckBarrierAction.FlushEarliestReady,
            "Critically full deck with freeDeckParkSlots=2 <= minReserve=2 must flush to break deadlock.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: false,
            nowSec: 1000.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 4, alert5Quota: 4, urgentRecoveryPending: false) == AirOpsDeckBarrierAction.Hold,
            "Trimmed deck with freeDeckParkSlots=4 > minReserve=2 must NOT flush piecemeal even with alert5Quota=4.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: false,
            nowSec: 1000.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 3, alert5Quota: 2, urgentRecoveryPending: true) == AirOpsDeckBarrierAction.FlushEarliestReady,
            "Urgent recovery with freeDeckParkSlots=3 <= minReserve+1=3 must trigger FlushEarliestReady.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: true,
            nowSec: 1500.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 8, alert5Quota: 2, urgentRecoveryPending: false) == AirOpsDeckBarrierAction.ReleaseElement,
            "Ready element at elementDeckReleaseSec must release.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: true,
            nowSec: 1410.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 8, alert5Quota: 2, urgentRecoveryPending: false) == AirOpsDeckBarrierAction.ReleaseElement,
            "Ready element within tightened 90s alignment window must release.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: true,
            nowSec: 1409.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 8, alert5Quota: 2, urgentRecoveryPending: false) == AirOpsDeckBarrierAction.Hold,
            "Ready element earlier than elementDeckReleaseSec - 90s must hold on deck.");
        Expect(AirOpsTotAndMarshalMath.EvaluateDeckBarrier(
            deckClosed: false, targetInvalidOrOutOfRange: false, elementAllReady: false,
            nowSec: 1000.0, elementDeckReleaseSec: 1500.0, maxHoldDeadlineSec: 2000.0,
            freeDeckParkSlots: 4, alert5Quota: 2, urgentRecoveryPending: true) == AirOpsDeckBarrierAction.Hold,
            "Incomplete element with adequate free deck slots (4 > minReserve+1=3) must keep holding.");

        // Marshal fuel bailout & support-failure rules
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.MediumAreaSam, requiredSupportFailed: true,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 5000f, requiredDepartureFuelKg: 3000f, airborneStrikers: 4, requestedStrikers: 4)
            == AirOpsMarshalAction.AbortSupportFailed,
            "Bomb vs MediumAreaSam with failed support must AbortSupportFailed.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.HeavyAreaSam, requiredSupportFailed: true,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 5000f, requiredDepartureFuelKg: 3000f, airborneStrikers: 4, requestedStrikers: 4)
            == AirOpsMarshalAction.AbortSupportFailed,
            "Bomb vs HeavyAreaSam with failed support must AbortSupportFailed.");
        var missileSolo2 = AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Missile, AirOpsSamThreatTier.HeavyAreaSam, requiredSupportFailed: true,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 4000f, requiredDepartureFuelKg: 3000f, airborneStrikers: 2, requestedStrikers: 4);
        Expect(missileSolo2 == AirOpsMarshalAction.PushOnSchedule || missileSolo2 == AirOpsMarshalAction.ForceEarlyPush,
            $"2-ship Missile vs HeavyAreaSam with failed support and safe fuel must push solo, got {missileSolo2}.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Missile, AirOpsSamThreatTier.HeavyAreaSam, requiredSupportFailed: true,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 4000f, requiredDepartureFuelKg: 3000f, airborneStrikers: 1, requestedStrikers: 4)
            == AirOpsMarshalAction.AbortToRtb,
            "Solo 1-ship Missile vs HeavyAreaSam with failed support must AbortToRtb.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.PointDefense, requiredSupportFailed: false,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 1050f, requiredDepartureFuelKg: 1000f, airborneStrikers: 2, requestedStrikers: 4)
            == AirOpsMarshalAction.ForceEarlyPush,
            "5% fuel floor with 2/4 airborne (50%) must ForceEarlyPush.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.PointDefense, requiredSupportFailed: false,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 1040f, requiredDepartureFuelKg: 1000f, airborneStrikers: 1, requestedStrikers: 4)
            == AirOpsMarshalAction.AbortToRtb,
            "5% fuel floor with 1/4 airborne (<50% and <2) must AbortToRtb.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Missile, AirOpsSamThreatTier.HeavyAreaSam, requiredSupportFailed: false,
            nowSec: 200.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 999f, requiredDepartureFuelKg: 1000f, airborneStrikers: 4, requestedStrikers: 4)
            == AirOpsMarshalAction.AbortToRtb,
            "Fuel strictly below requiredDepartureFuelKg must AbortToRtb even with full strike count.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.PointDefense, requiredSupportFailed: false,
            nowSec: 200.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 2000f, requiredDepartureFuelKg: 1000f, airborneStrikers: 4, requestedStrikers: 4)
            == AirOpsMarshalAction.PushOnSchedule,
            "Healthy strike at scheduledPushSec must PushOnSchedule.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.PointDefense, requiredSupportFailed: false,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 2000f, requiredDepartureFuelKg: 1000f, airborneStrikers: 4, requestedStrikers: 4)
            == AirOpsMarshalAction.Hold,
            "Healthy strike before scheduledPushSec must Hold.");
        Expect(AirOpsTotAndMarshalMath.EvaluateMarshalState(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.PointDefense, requiredSupportFailed: true,
            nowSec: 100.0, scheduledPushSec: 200.0, maxMarshalDeadlineSec: 400.0,
            lowestAirborneFuelKg: 2000f, requiredDepartureFuelKg: 1000f, airborneStrikers: 2, requestedStrikers: 2)
            == AirOpsMarshalAction.Hold,
            "PointDefense target must not abort on failed support when fuel is safe.");

        // Outbound refuel split & lone tanker guard
        Expect(AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(true, 420f, 350f, 5000f, 4000f),
            "Tanker-required leg exceeding usable combat radius must need outbound refuel.");
        Expect(AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(false, 250f, 350f, 3500f, 4000f),
            "Short-fuel aircraft below release+recovery fuel must need outbound refuel.");
        Expect(!AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(false, 250f, 350f, 5000f, 4000f),
            "Organic reach with sufficient fuel must not need outbound refuel.");
        Expect(!AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(true, 250f, 350f, 5000f, 4000f),
            "Within usable radius with sufficient fuel must not need outbound refuel even if requiresTanker flag is set.");
        Expect(!AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(false, float.NaN, 350f, float.NaN, 4000f),
            "NaN inputs to NeedsOutboundRefuelLeg must return false.");

        Expect(AirOpsTotAndMarshalMath.CanPushLoneTankerForward(2, true),
            "Two or more compatible tankers may push forward even with CAP/recovery near Joker.");
        Expect(AirOpsTotAndMarshalMath.CanPushLoneTankerForward(1, false),
            "Single tanker may push forward when no CAP/recovery is near Joker.");
        Expect(!AirOpsTotAndMarshalMath.CanPushLoneTankerForward(1, true),
            "Single tanker must NOT push forward when CAP/recovery is near Joker.");
        Expect(!AirOpsTotAndMarshalMath.CanPushLoneTankerForward(0, false),
            "Zero compatible tankers must never push forward.");

        Console.WriteLine("PASS: AirOpsTotAndMarshalMath cadence, timeout, CSG delta, flanks, TOT, barrier, marshal, refuel");
    }

    private static void CheckZeroGcAllocations()
    {
        const int iterations = 100_000;
        RunLoop();
        long before = GC.GetAllocatedBytesForCurrentThread();
        float sink = RunLoop();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Expect(!float.IsNaN(sink) && bytes == 0, $"AirOps Core math allocated {bytes} bytes.");
        Console.WriteLine($"PASS: {iterations:N0} AirOps Core evaluations allocated {bytes} bytes");

        static float RunLoop()
        {
            float sum = 0f;
            for (int i = 0; i < iterations; i++)
            {
                var gate = AirOpsDeckGateSnapshot.Open(i & 7);
                if (gate.IsOpen)
                    sum += 1f;
                var reach = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                    350f, 300f, 40f, true, true, false, 15000f, 8f, 4, 420f));
                if (reach.IsReachable)
                    sum += reach.EffectiveReachNm;
                var plan = AirOpsStrikePlanMath.SelectStrikePlan(new AirOpsStrikePlanInput(
                    AirOpsSamThreatTier.HeavyAreaSam, 60f, AirOpsTargetPriority.MajorSurface, true,
                    true, true, 60f, true, 45f, 4, true, true));
                sum += plan.CooldownSeconds;
                sum += AirOpsCapAndAlertMath.ComputeAlert5Quota(16, 8);
                sum += AirOpsCapAndAlertMath.ComputeDesiredCap(2, 3, 8, true);
                sum += AirOpsCapAndAlertMath.ComputeStrikeSectionSize(6, 4, 4);
                if (AirOpsCapAndAlertMath.IsKinematicsThreatInbound(1200f, 2000f, 800f, 30f))
                    sum += 1f;
                sum += AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(i & 3);
                sum += AirOpsTotAndMarshalMath.ApplyOperationalCadenceFloor(150f, i & 3);
                sum += AirOpsTotAndMarshalMath.ComputeSupportWaitTimeoutSec(4, 1f, 2, 2, 1);
                if (AirOpsTotAndMarshalMath.IsWithinCsgPackageDelta(1000f, 1800f))
                    sum += 1f;
                sum += AirOpsTotAndMarshalMath.ComputeFlankBearingOffsetDeg(i & 3, 4);
                var sched = AirOpsTotAndMarshalMath.ComputeElementSchedule(
                    7200.0, AirOpsPackageElementKind.MainStrike, 200f, 400f, 90f, 0f, 240f);
                sum += (float)(sched.ArrivalTimeSec - sched.DeckReleaseTimeSec);
                if (AirOpsTotAndMarshalMath.EvaluateDeckBarrier(false, false, true, 1500.0, 1500.0, 2000.0, 8, 2, false)
                    == AirOpsDeckBarrierAction.ReleaseElement)
                    sum += 1f;
                if (AirOpsTotAndMarshalMath.EvaluateMarshalState(
                    AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.PointDefense, false,
                    150.0, 200.0, 400.0, 2000f, 1000f, 4, 4) == AirOpsMarshalAction.Hold)
                    sum += 1f;
                if (AirOpsTotAndMarshalMath.NeedsOutboundRefuelLeg(true, 400f, 350f, 5000f, 4000f))
                    sum += 1f;
                if (AirOpsTotAndMarshalMath.CanPushLoneTankerForward(1, false))
                    sum += 1f;
                sum += AirOpsReachMath.ReconcileCruiseFuelKgPerKm(8.5f, 5000f, 500f, 360f);
                if (AirOpsTotAndMarshalMath.ShouldPreferViableMissileAnchor(true, AirOpsSamThreatTier.HeavyAreaSam))
                    sum += 1f;
                sum += AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
                    AirOpsSamThreatTier.HeavyAreaSam, 3, true, 2, 12, 2, 36);
                var ingress = new AirOpsIngressProfileInput(
                    AirOpsStrikeKind.Missile, 180f, 21.6f, 90f, true, 90f, 25000f, 200f, 165f, 16400f, -1f);
                sum += AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in ingress, out _);
                var egress = new AirOpsEgressProfileInput(true, 10f, 200f, 25000f);
                sum += AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egress, out _);
            }
            return sum;
        }
    }

    private static void CheckWave1BStrikeFixesAndFlightProfile()
    {
        // Fix 1: Cruise-altitude fuel reconciliation caps inflated low-alt/climb rates against combat radius.
        float normalRate = AirOpsReachMath.ReconcileCruiseFuelKgPerKm(3.0f, 5000f, 500f, 360f);
        // radiusRate = 4500 / (2 * 360 * 1.852) = 3.3747 kg/km -> 1.10x cap = 3.7122 kg/km
        Expect(Math.Abs(normalRate - 3.0f) < 0.001f, $"Normal cruise rate should pass through, got {normalRate}");

        float inflatedRate = AirOpsReachMath.ReconcileCruiseFuelKgPerKm(8.2f, 5000f, 500f, 360f);
        float expectedCap = (4500f / (2f * 360f * AirOpsReachMath.NmiToKm)) * 1.10f;
        Expect(Math.Abs(inflatedRate - expectedCap) < 0.01f, $"Inflated climb rate must be capped at {expectedCap:0.00}, got {inflatedRate:0.00}");

        Expect(AirOpsReachMath.ReconcileCruiseFuelKgPerKm(float.NaN, 5000f, 500f, 360f) > 0f,
            "NaN cruise rate should fall back to radius rate.");
        Expect(AirOpsReachMath.ReconcileCruiseFuelKgPerKm(0f, 400f, 500f, 360f) == 0f,
            "Reserve >= maxFuel must return 0 when cruise rate is invalid.");
        Console.WriteLine("PASS: ReconcileCruiseFuelKgPerKm normal/cap/NaN/reserve bounds");

        // Fix 2: AShM anchor priority over dumb-bomb Strike on Medium/Heavy naval clusters.
        Expect(AirOpsTotAndMarshalMath.ShouldPreferViableMissileAnchor(true, AirOpsSamThreatTier.MediumAreaSam),
            "MediumAreaSam naval cluster must prefer viable Missile anchor.");
        Expect(AirOpsTotAndMarshalMath.ShouldPreferViableMissileAnchor(true, AirOpsSamThreatTier.HeavyAreaSam),
            "HeavyAreaSam naval cluster must prefer viable Missile anchor.");
        Expect(!AirOpsTotAndMarshalMath.ShouldPreferViableMissileAnchor(true, AirOpsSamThreatTier.PointDefense),
            "PointDefense naval cluster should not force Missile anchor.");
        Expect(!AirOpsTotAndMarshalMath.ShouldPreferViableMissileAnchor(false, AirOpsSamThreatTier.HeavyAreaSam),
            "Land cluster should not force naval Missile anchor.");
        Expect(AirOpsTotAndMarshalMath.ShouldPreferSeadAnchorFallback(true, AirOpsSamThreatTier.HeavyAreaSam),
            "HeavyAreaSam fallback should anchor on SEAD.");
        Expect(!AirOpsTotAndMarshalMath.ShouldPreferSeadAnchorFallback(true, AirOpsSamThreatTier.MediumAreaSam),
            "MediumAreaSam fallback should not force SEAD anchor.");
        Console.WriteLine("PASS: AShM anchor priority and SEAD fallback predicates");

        // Fix 3: Realistic ASuW missile salvo sizing (4-8 missile-carriers).
        int heavyCapital = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier.HeavyAreaSam, 3, true, 2, 12, 1, 36);
        Expect(heavyCapital == 8, $"HeavyAreaSam + capital 1-wing should request 8, got {heavyCapital}");

        int heavySplit = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier.HeavyAreaSam, 3, true, 2, 12, 2, 36);
        Expect(heavySplit == 4, $"HeavyAreaSam + capital 2-wing split should request 4/wing, got {heavySplit}");

        int medSmall = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier.MediumAreaSam, 2, false, 2, 12, 1, 36);
        Expect(medSmall == 4, $"MediumAreaSam 2-ship cluster should request 4, got {medSmall}");

        int medCapped = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier.MediumAreaSam, 3, true, 2, 3, 1, 36);
        Expect(medCapped == 3, $"Available airframes (3) must cap salvo size, got {medCapped}");

        int lightConserve = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier.PointDefense, 1, false, 1, 12, 1, 36);
        Expect(lightConserve == 1, $"PointDefense single non-capital ship should conserve AShMs, got {lightConserve}");

        int carrierLight = AirOpsStrikePlanMath.ComputeAsuwMissileSalvoAircraftCount(
            AirOpsSamThreatTier.PointDefense, 1, true, 2, 12, 1, 36);
        Expect(carrierLight == 4, $"Carrier target should request 4 carriers even at PointDefense, got {carrierLight}");
        Console.WriteLine("PASS: ComputeAsuwMissileSalvoAircraftCount doctrine sizing and caps");

        // Fix 4: Threat-based Hi-Lo-Lo-Hi ingress/egress flight profiles.
        // Tu-22M2 Kh-22 (250 nmi, minLaunchAlt 10,000 ft) vs Bunker Hill 90 nmi SAM -> StandoffHigh
        var kh22 = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 180f, 250f, 90f, true, 90f, 30000f, 200f, 10000f, 65000f, -1f);
        float kh22Alt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in kh22, out AirOpsFlightProfileMode kh22Mode);
        Expect(kh22Mode == AirOpsFlightProfileMode.StandoffHigh && kh22Alt >= 29000f,
            $"Kh-22 must stay StandoffHigh near cruise, got mode={kh22Mode} alt={kh22Alt}");

        // SEAD stays StandoffHigh
        var sead = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Sead, 110f, 86f, 90f, true, 20f, 28000f, 200f, 50f, 85000f, 33000f);
        float seadAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in sead, out AirOpsFlightProfileMode seadMode);
        Expect(seadMode == AirOpsFlightProfileMode.StandoffHigh && seadAlt >= 32000f,
            $"SEAD Kh-58 must stay StandoffHigh honoring TypicalFiringAlt, got mode={seadMode} alt={seadAlt}");

        // Taifun Kh-59 (21.6 nmi, min 165 ft, max 16,400 ft) vs 90 nmi SAM:
        // - High cruise far outside SAM edge (clearance = 60 nmi > lead ~21.5 nmi)
        var kh59Far = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 150f, 21.6f, 90f, true, 60f, 25000f, 200f, 165f, 16400f, -1f);
        float kh59FarAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in kh59Far, out AirOpsFlightProfileMode kh59FarMode);
        Expect(kh59FarMode == AirOpsFlightProfileMode.PenetratingHiLoLoHi && kh59FarAlt == 25000f,
            $"Kh-59 far outside SAM must cruise high, got mode={kh59FarMode} alt={kh59FarAlt}");

        // - Dive low just outside SAM edge (clearance = 12 nmi <= lead ~21.5 nmi)
        var kh59Edge = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 102f, 21.6f, 90f, true, 12f, 25000f, 200f, 165f, 16400f, -1f);
        float kh59EdgeAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in kh59Edge, out _);
        Expect(kh59EdgeAlt <= 400f, $"Kh-59 entering SAM edge must dive low, got {kh59EdgeAlt}");

        // - Kh-29T (minLaunchAlt 650 ft) inside release range must lift floor above 650 ft
        var kh29Release = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 15f, 16.2f, 25f, true, -10f, 25000f, 200f, 650f, 35000f, 33000f);
        float kh29RelAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in kh29Release, out _);
        Expect(kh29RelAlt >= 800f && kh29RelAlt <= 1200f,
            $"Kh-29T inside release envelope must respect MinLaunchAltitude 650 ft + margin, got {kh29RelAlt}");

        // - Kh-59 against undefended ship inside approach range clamps below MaxLaunchAlt (16,400 ft)
        var kh59NoSam = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 25f, 21.6f, 0f, false, float.MaxValue, 25000f, 200f, 165f, 16400f, -1f);
        float kh59NoSamAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in kh59NoSam, out _);
        Expect(kh59NoSamAlt <= 15900f && kh59NoSamAlt >= 15000f,
            $"Kh-59 vs undefended target must descend below 16,400 ft max launch alt, got {kh59NoSamAlt}");

        // Egress: penetrating aircraft stays low inside SAM bubble, climbs to cruise once >= 5 nmi outside
        var egressIn = new AirOpsEgressProfileInput(true, 2f, 200f, 25000f);
        float egressInAlt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egressIn, out bool climbIn);
        Expect(!climbIn && egressInAlt == 200f, $"Penetrating aircraft inside SAM egress must stay low, got {egressInAlt} climb={climbIn}");

        var egressOut = new AirOpsEgressProfileInput(true, 6f, 200f, 25000f);
        float egressOutAlt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egressOut, out bool climbOut);
        Expect(climbOut && egressOutAlt == 25000f, $"Penetrating aircraft outside SAM egress must climb to cruise, got {egressOutAlt} climb={climbOut}");

        var egressHigh = new AirOpsEgressProfileInput(true, -20f, 28000f, 28000f);
        float egressHighAlt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egressHigh, out bool climbHigh);
        Expect(climbHigh && egressHighAlt == 28000f, $"Standoff high aircraft must stay high on egress, got {egressHighAlt} climb={climbHigh}");

        // Regression 11: AV-8B+ / EA-18G RTB stuck at 200 ft inside ultra-long-range HHQ-9C (265 nmi)
        // covering America LHA-6 (~205 nmi): must climb to cruise on low fuel or once >= 60 nmi from threat.
        var egressLowFuel = new AirOpsEgressProfileInput(
            true, -66f, 200f, 25000f, isLowFuel: true, homeBaseInsideThreat: false, distanceToNearestThreatNm: 30f);
        float egressLowFuelAlt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egressLowFuel, out bool climbLowFuel);
        Expect(climbLowFuel && egressLowFuelAlt == 25000f,
            $"Low-fuel RTB aircraft must climb to cruise immediately (never 200 ft @ 6.4x burn), got {egressLowFuelAlt} climb={climbLowFuel}");

        var egressHomeInSamFar = new AirOpsEgressProfileInput(
            true, -66f, 200f, 25000f, isLowFuel: false, homeBaseInsideThreat: true, distanceToNearestThreatNm: 199f);
        float egressHomeFarAlt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egressHomeInSamFar, out bool climbHomeFar);
        Expect(climbHomeFar && egressHomeFarAlt == 25000f,
            $"RTB inside ultra-long-range SAM covering home base (>=60 nmi from threat) must climb to cruise, got {egressHomeFarAlt} climb={climbHomeFar}");

        var egressHomeInSamClose = new AirOpsEgressProfileInput(
            true, -235f, 200f, 25000f, isLowFuel: false, homeBaseInsideThreat: true, distanceToNearestThreatNm: 30f);
        float egressHomeCloseAlt = AirOpsFlightProfileMath.ComputeEgressAltitudeFt(in egressHomeInSamClose, out bool climbHomeClose);
        Expect(!climbHomeClose && egressHomeCloseAlt == 200f,
            $"RTB still within 60 nmi of threat with healthy fuel must stay low, got {egressHomeCloseAlt} climb={climbHomeClose}");

        // Boundary NaN check
        var nanInput = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Bomb, float.NaN, float.NaN, float.NaN, true, float.NaN, float.NaN);
        float nanAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in nanInput, out _);
        Expect(float.IsFinite(nanAlt) && nanAlt >= 50f, $"NaN ingress input produced invalid altitude {nanAlt}");
        Console.WriteLine("PASS: AirOpsFlightProfileMath Hi-Lo-Lo-Hi, weapon envelopes, egress, and NaN safety");
    }

    private static void CheckThreatRoutingAndCoordinationMath()
    {
        // Option A umbrella clustering: Bunker Hill (90 nmi) <-> Forrestal (~88 nmi) merge into one package.
        Expect(AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(88.0f, 90.0f, 4.5f),
            "Bunker Hill (90 nmi) and Forrestal (88 nmi) must merge into one strike cluster.");
        Expect(!AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(95.0f, 90.0f, 4.5f),
            "Ships 95 nmi apart outside 90 nmi SAM umbrella must not merge.");
        Expect(!AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(185.0f, 265.0f, 5.4f),
            "Ultra-long-range SAM (265 nmi HHQ-9C) must not merge a distant PointDefense ship 185 nmi away.");
        Expect(!AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(120.0f, 1500.0f, 0f),
            "BMD/ABM range (1500 nmi SM-3) must be capped at MaxUmbrellaMergeRangeNm (100 nmi).");
        Expect(AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(100.0f, 265.0f, 5.4f),
            "Ships within MaxUmbrellaMergeRangeNm (100 nmi) of a heavy area-SAM ship still merge.");
        Expect(AirOpsThreatRoutingMath.ShouldMergeIntoSameUmbrellaCluster(20.0f, 0f, 0f),
            "Undefended ships within 25 nmi close cluster radius must merge.");
        Expect(AirOpsThreatRoutingMath.ComputeUmbrellaClusterRadiusNm(88.0f, 4) == 91.0f,
            "Umbrella cluster radius must pad max sibling distance by +3 nmi.");

        // Short-range penetrating AShM scrubbed when standoff missile exists vs BOTH MediumAreaSam and HeavyAreaSam.
        Expect(AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.HeavyAreaSam, 90f, 21.6f, packageHasViableStandoffMissile: true),
            "AS-13 (21.6 nmi) must be held/scrubbed vs 90 nmi HeavyAreaSam when Kh-22 standoff exists.");
        Expect(AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.MediumAreaSam, 20f, 21.6f, packageHasViableStandoffMissile: true),
            "AS-13 (21.6 nmi) must be held/scrubbed vs 20 nmi MediumAreaSam (unidentified Bunker Hill) when Kh-22 standoff exists.");
        Expect(AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.MediumAreaSam, 25f, 21.6f, packageHasViableStandoffMissile: true),
            "AS-13 (21.6 nmi) must be held/scrubbed vs 25 nmi MediumAreaSam (Kidd) when Kh-22 standoff exists.");
        Expect(!AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.HeavyAreaSam, 90f, 250f, packageHasViableStandoffMissile: true),
            "Kh-22 (250 nmi) must NOT be held/scrubbed vs 90 nmi HeavyAreaSam.");
        Expect(!AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.MediumAreaSam, 20f, 250f, packageHasViableStandoffMissile: true),
            "Kh-22 (250 nmi) must NOT be held/scrubbed vs MediumAreaSam.");
        Expect(!AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.MediumAreaSam, 20f, 65f, packageHasViableStandoffMissile: true),
            "AGM-84C (65 nmi) must NOT be held/scrubbed vs MediumAreaSam.");
        Expect(!AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.PointDefense, 8f, 21.6f, packageHasViableStandoffMissile: true),
            "AS-13 (21.6 nmi) must NOT be held vs PointDefense-only targets.");
        Expect(!AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(
            AirOpsSamThreatTier.HeavyAreaSam, 90f, 21.6f, packageHasViableStandoffMissile: false),
            "ShouldHoldShortRangePenetratingAshm must return false when no standoff missile exists.");

        // Regression 4: Jammer corridor stays on jammer's own launch side (never flips to opposite-side airbase).
        float jamSameSide = AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
            jammerAnchorBearingDeg: 35f, candidateMainWingBearingDeg: 55f, hasCandidateMainWing: true);
        Expect(Math.Abs(jamSameSide - 55f) < 0.01f,
            $"Same-hemisphere main wing (55 deg vs 35 deg anchor) must align corridor, got {jamSameSide}.");
        float jamOppositeRejected = AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
            jammerAnchorBearingDeg: 35f, candidateMainWingBearingDeg: 248f, hasCandidateMainWing: true);
        Expect(Math.Abs(jamOppositeRejected - 35f) < 0.01f,
            $"Opposite-hemisphere parent airbase (248 deg vs 35 deg NE anchor) MUST be rejected, got {jamOppositeRejected}.");
        float jamBoundary90 = AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
            jammerAnchorBearingDeg: 35f, candidateMainWingBearingDeg: 125f, hasCandidateMainWing: true);
        Expect(Math.Abs(jamBoundary90 - 125f) < 0.01f,
            $"Exact 90 deg hemisphere boundary must align, got {jamBoundary90}.");
        float jamBoundary91 = AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
            jammerAnchorBearingDeg: 35f, candidateMainWingBearingDeg: 126f, hasCandidateMainWing: true);
        Expect(Math.Abs(jamBoundary91 - 35f) < 0.01f,
            $"91 deg outside hemisphere must hold anchor bearing, got {jamBoundary91}.");
        float jamNoCandidate = AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
            jammerAnchorBearingDeg: 35f, candidateMainWingBearingDeg: 248f, hasCandidateMainWing: false);
        Expect(Math.Abs(jamNoCandidate - 35f) < 0.01f,
            $"No same-side candidate must hold jammer anchor bearing (35 deg), got {jamNoCandidate}.");

        // Jammer standoff hold/push logic:
        float jamFar = AirOpsThreatRoutingMath.ComputeJammerStandoffDistanceNm(
            248f, 90f, 158f, hasKnownSam: true, out bool holdFar);
        Expect(!holdFar && Math.Abs(jamFar - 105f) < 0.01f,
            $"Carrier-launched jammer at 248 nmi must advance to 105 nmi (90+15), got {jamFar} hold={holdFar}.");
        float jamAtStandoff = AirOpsThreatRoutingMath.ComputeJammerStandoffDistanceNm(
            112f, 90f, 22f, hasKnownSam: true, out bool holdAtStandoff);
        Expect(holdAtStandoff && Math.Abs(jamAtStandoff - 112f) < 0.01f,
            $"Jammer already in standoff band outside SAM (112 nmi, clr=22) must hold, got {jamAtStandoff} hold={holdAtStandoff}.");
        float jamInsideSam = AirOpsThreatRoutingMath.ComputeJammerStandoffDistanceNm(
            65f, 90f, -25f, hasKnownSam: true, out bool holdInside);
        Expect(!holdInside && Math.Abs(jamInsideSam - 105f) < 0.01f,
            $"Jammer inside 90 nmi SAM (65 nmi) must pull back to 105 nmi, got {jamInsideSam} hold={holdInside}.");

        // Regression 5: Aircraft contacts (e.g. F-14A 38 nmi AAMs) must NEVER enter SAM-bubble scans.
        Expect(!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
            isVessel: false, isLandUnit: false, isDestroyed: false, isDormant: false, isClassified: true, isHostile: true),
            "Hostile classified Aircraft must be excluded from SAM bubble / clearance checks.");
        Expect(AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
            isVessel: true, isLandUnit: false, isDestroyed: false, isDormant: false, isClassified: true, isHostile: true),
            "Hostile classified Vessel must be included in SAM bubble checks.");
        Expect(AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
            isVessel: false, isLandUnit: true, isDestroyed: false, isDormant: false, isClassified: true, isHostile: true),
            "Hostile classified LandUnit must be included in SAM bubble checks.");
        Expect(!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
            isVessel: true, isLandUnit: false, isDestroyed: false, isDormant: true, isClassified: true, isHostile: true),
            "Dormant Vessel track must be excluded from SAM bubble checks.");
        Expect(!AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(
            isVessel: true, isLandUnit: false, isDestroyed: false, isDormant: false, isClassified: false, isHostile: true),
            "Unclassified Vessel track must be excluded from SAM bubble checks.");

        // Regression 6: Non-raider filtering, Alert-5 burst cap, and CAP posture hysteresis/cooldown.
        Expect(!AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(true, isHelicopter: true, false, false, 100f, 500f, 800f, 10f),
            "Helicopters must never trigger Alert-5 scrambles.");
        Expect(!AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(true, false, isSupportRole: true, false, 100f, 500f, 800f, 10f),
            "AEW/Tanker/MPA/EW support aircraft must never trigger Alert-5 scrambles.");
        Expect(!AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(true, false, false, isReconLoadout: true, 100f, 500f, 800f, 10f),
            "Recon-loadout aircraft must never trigger Alert-5 scrambles.");
        Expect(AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(true, false, false, false, 200f, 500f, 100f, 30f),
            "Inbound hostile raider inside defense zone must trigger Alert-5.");
        Expect(!AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(true, false, false, false, 200f, 500f, 100f, 120f),
            "Outbound hostile fighter far outside close radius must not trigger Alert-5.");

        Expect(AirOpsCapAndAlertMath.ComputeInterceptBurstCap(unmatchedThreats: 1, availableFighters: 6) == 1,
            "1 unmatched threat should scramble at most 1 interceptor.");
        Expect(AirOpsCapAndAlertMath.ComputeInterceptBurstCap(unmatchedThreats: 2, availableFighters: 6) == 2,
            "2 unmatched threats should scramble a 2-ship section.");
        Expect(AirOpsCapAndAlertMath.ComputeInterceptBurstCap(unmatchedThreats: 6, availableFighters: 6) == 2,
            "Per-trigger scramble burst must cap at 2 jets per trigger pass.");
        Expect(AirOpsCapAndAlertMath.ComputeInterceptBurstCap(unmatchedThreats: 2, availableFighters: 1) == 1,
            "Burst cap must respect scarce available fighters.");

        // Hysteresis / cooldown prevents CAP_POSTURE_REDUCE <-> CAP_EMERGENCY_ESCALATE thrashing.
        var capBase = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            false, 0, 2, false, false, 0.0, -1.0, -1.0, -1.0, 120f, out int capNext);
        Expect(capBase == CapPostureAction.Baseline && capNext == 2, "Initial CAP must set Baseline.");
        var capCloseHold = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            true, 2, 6, hasInboundMissile: false, hasCloseHostileAir: true, 15.0, 0.0, 15.0, -1.0, 120f, out capNext);
        Expect(capCloseHold == CapPostureAction.Hold && capNext == 2,
            "Close-air emergency within 60s cooldown must Hold to avoid rapid oscillation.");
        var capCloseEsc = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            true, 2, 6, hasInboundMissile: false, hasCloseHostileAir: true, 65.0, 0.0, 15.0, -1.0, 120f, out capNext);
        Expect(capCloseEsc == CapPostureAction.EmergencyEscalate && capNext == 6,
            "Close-air emergency after 60s cooldown must escalate.");
        var capMslEsc = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            true, 2, 6, hasInboundMissile: true, hasCloseHostileAir: false, 5.0, 0.0, -1.0, -1.0, 120f, out capNext);
        Expect(capMslEsc == CapPostureAction.EmergencyEscalate && capNext == 6,
            "Inbound missile emergency must ALWAYS bypass emergency cooldown immediately.");
        var capRedEarly = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            true, 6, 4, false, false, 150.0, 65.0, -1.0, 100.0, 120f, out capNext);
        Expect(capRedEarly == CapPostureAction.Hold && capNext == 6,
            "CAP reduce before reduce cooldown/persistence (180s) must Hold.");
        var capRedReady = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            true, 6, 4, false, false, 290.0, 65.0, -1.0, 100.0, 120f, out capNext);
        Expect(capRedReady == CapPostureAction.ScheduledReduce && capNext == 4,
            "CAP reduce >= 2 after persistence & cooldown must reduce cleanly.");
        var capRedTiny = AirOpsCapAndAlertMath.EvaluateCapPostureTransition(
            true, 4, 3, false, false, 400.0, 65.0, -1.0, 100.0, 120f, out capNext);
        Expect(capRedTiny == CapPostureAction.Hold && capNext == 4,
            "1-fighter drop below hysteresis count (2) must Hold.");

        // Regression 7: Mid-transit RequiredSupportFailed abort vs. committed/standoff press-on.
        Expect(AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.HeavyAreaSam, true, 0f, 90f, true, 40f),
            "Penetrating Bomb outside HeavyAreaSam with failed support must abort RTB.");
        Expect(AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(
            AirOpsStrikeKind.Missile, AirOpsSamThreatTier.HeavyAreaSam, true, 21.6f, 90f, true, 30f),
            "Short-range AS-13 (21.6 nmi) outside 90 nmi SAM with failed support must abort RTB.");
        Expect(!AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(
            AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.HeavyAreaSam, true, 0f, 90f, true, -5f),
            "Already-committed Bomb inside SAM envelope must press the attack.");
        Expect(!AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(
            AirOpsStrikeKind.Missile, AirOpsSamThreatTier.HeavyAreaSam, true, 250f, 90f, true, 40f),
            "Standoff Kh-22 (250 nmi >= 90 nmi) must press on despite support failure.");
        Expect(!AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(
            AirOpsStrikeKind.Sead, AirOpsSamThreatTier.HeavyAreaSam, true, 80f, 90f, true, 40f),
            "SEAD wing must never abort itself for missing support.");

        // Regression 8: Capability flags, 1.0x standoff ratio, low-ceiling cruise-then-descend, glide bombs.
        Expect(AirOpsCapAndAlertMath.IsSeadLoadoutCapable(true) && !AirOpsCapAndAlertMath.IsSeadLoadoutCapable(false),
            "SEAD capability check must reflect _hasARM flag (not hardcoded loadout name).");
        Expect(AirOpsCapAndAlertMath.IsEwLoadoutCapable(true) && !AirOpsCapAndAlertMath.IsEwLoadoutCapable(false),
            "EW capability check must reflect offensive/universal ECM flag.");

        Expect(AirOpsFlightProfileMath.StandoffRangeRatioThreshold == 1.0f,
            "StandoffRangeRatioThreshold must be 1.0x SAM range.");
        Expect(AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Missile, 195f, 215f, 0f) == AirOpsFlightProfileMode.PenetratingHiLoLoHi,
            "195 nmi missile vs 215 nmi Workshop SAM (<1.0x) must NOT stay StandoffHigh inside SAM.");
        Expect(AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Missile, 215f, 215f, 0f) == AirOpsFlightProfileMode.StandoffHigh,
            "215 nmi missile vs 215 nmi SAM (==1.0x) must classify StandoffHigh.");
        Expect(AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Bomb, 60f, 50f, 0f) == AirOpsFlightProfileMode.StandoffHigh,
            "Standoff glide bomb (60 nmi >= 50 nmi SAM) must classify StandoffHigh.");
        Expect(AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Bomb, 5f, 50f, 0f) == AirOpsFlightProfileMode.PenetratingHiLoLoHi,
            "Conventional dumb bomb (5 nmi) must remain PenetratingHiLoLoHi.");

        // Low-MaxLaunchAltitude standoff missile cruises high outside release corridor, descends near release.
        var lowCeilFar = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 200f, 120f, 90f, true, 110f, 30000f, 200f, 100f, 2000f, -1f);
        float lowCeilFarAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in lowCeilFar, out AirOpsFlightProfileMode lcMode);
        Expect(lcMode == AirOpsFlightProfileMode.StandoffHigh && lowCeilFarAlt == 30000f,
            $"Low-ceiling standoff missile far outside release corridor must cruise high (30000 ft), got {lowCeilFarAlt}.");
        var lowCeilNear = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 125f, 120f, 90f, true, 35f, 30000f, 200f, 100f, 2000f, -1f);
        float lowCeilNearAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in lowCeilNear, out _);
        Expect(lowCeilNearAlt <= 1800f && lowCeilNearAlt >= 100f,
            $"Low-ceiling standoff missile entering release corridor must descend below max launch alt, got {lowCeilNearAlt}.");

        // Pure fighter role + Recon loadout exclusion.
        Expect(AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(true, "AirToAir"),
            "Fighter with AirToAir must be eligible.");
        Expect(!AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(true, "Recon"),
            "Fighter with Recon loadout must be excluded from CAP/Alert-5/escorts.");
        Expect(!AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(false, "AirToAir"),
            "Non-fighter (e.g. wp_taifun Bomber/SEAD) must be excluded from CAP/Alert-5/escorts.");
        Expect(!AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(false, "Recon"),
            "wp_taifun Recon loadout must be excluded.");

        // Real per-weapon speed estimate (Kh-22 max=2400/term=1550 -> 1975 kt; AGM-84 max=540 -> 459 kt).
        float kh22Kt = AirOpsThreatRoutingMath.EstimateWeaponAverageSpeedKt(2400f, 1550f);
        Expect(Math.Abs(kh22Kt - 1975f) < 1f, $"Kh-22 avg speed expected 1975 kt, got {kh22Kt}");
        float harpoonKt = AirOpsThreatRoutingMath.EstimateWeaponAverageSpeedKt(540f, 0f);
        Expect(harpoonKt >= 450f && harpoonKt <= 500f, $"AGM-84 avg speed expected ~459 kt, got {harpoonKt}");
        Expect(AirOpsThreatRoutingMath.EstimateWeaponAverageSpeedKt(float.NaN, -1f, 550f) == 550f,
            "NaN weapon speed must sanitize to fallback 550 kt.");

        // Lateral threat-bubble avoidance (+15 nmi margin): segment (0,0) -> (0,220) blocked by (0,100) r=90.
        var bubbles = new[] { new ThreatBubble2D(0f, 100f, 90f) };
        var wpX = new float[4];
        var wpZ = new float[4];
        int detCount = AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
            0f, 0f, 0f, 220f, bubbles, 1, AirOpsThreatRoutingMath.DefaultThreatMarginNm,
            allowGoalInsideBubble: false, wpX, wpZ, 4);
        Expect(detCount >= 1 && detCount <= 2, $"Expected 1-2 sweeping detour waypoints around 90 nmi bubble, got {detCount}");
        float wpDist = (float)Math.Sqrt(wpX[0] * wpX[0] + (wpZ[0] - 100f) * (wpZ[0] - 100f));
        Expect(wpDist >= 105f, $"Detour waypoint must clear 90+15=105 nmi margin, got {wpDist:0.0} nmi");

        // Regression 1: Near-side WP_Transition_End bearing (target -> base side, never far side).
        float baseToTarget = 225f;
        float targetToBase = 45f; // exact inverse (NE of target)
        float nearLeft = AirOpsThreatRoutingMath.ComputeNearSideApproachBearingDeg(targetToBase, -45f);
        float nearRight = AirOpsThreatRoutingMath.ComputeNearSideApproachBearingDeg(targetToBase, 45f);
        float nearZero = AirOpsThreatRoutingMath.ComputeNearSideApproachBearingDeg(targetToBase, 0f);
        Expect(Math.Abs(nearZero - 45f) < 0.01f && Math.Abs(nearZero - baseToTarget) > 170f,
            $"Near-side approach bearing must stay on NE side (45 deg), never far SW (225 deg); got {nearZero}");
        Expect(Math.Abs(nearLeft - 0f) < 0.01f && Math.Abs(nearRight - 90f) < 0.01f,
            $"Near-side flank offsets must fan around 45 deg (0/90 deg); got {nearLeft}/{nearRight}");

        // Regression 2: Multi-overlapping SAM cluster (Bunker Hill 90 + Kidd 25 + Knox 4.5 + Forrestal 4.5)
        // must collapse to a clean monotonic 1-2 waypoint arc outside +15 nmi with zero hairpin doubling-back.
        var overlapping = new[]
        {
            new ThreatBubble2D(0f, 120f, 90f),      // Bunker Hill
            new ThreatBubble2D(12f, 129f, 25f),     // Kidd
            new ThreatBubble2D(10f, 115f, 4.5f),    // Knox
            new ThreatBubble2D(-58f, 54f, 4.5f)     // Forrestal (SW)
        };
        int ovCount = AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
            0f, 0f, 0f, 260f, overlapping, overlapping.Length, AirOpsThreatRoutingMath.DefaultThreatMarginNm,
            allowGoalInsideBubble: false, wpX, wpZ, 4);
        Expect(ovCount >= 1 && ovCount <= 2,
            $"Overlapping SAM cluster must produce 1-2 clean sweeping waypoints, got {ovCount}");
        float prevX = 0f, prevZ = 0f;
        for (int i = 0; i < ovCount; i++)
        {
            float dx = wpX[i] - prevX;
            float dz = wpZ[i] - prevZ;
            float gdx = 0f - prevX;
            float gdz = 260f - prevZ;
            Expect(dx * gdx + dz * gdz > 0f,
                $"Detour waypoint {i} ({wpX[i]:0.0},{wpZ[i]:0.0}) doubled back (non-monotonic)!");
            prevX = wpX[i];
            prevZ = wpZ[i];
        }
        // Penetrating striker (allowGoalInsideBubble=true) into Bunker Hill near-side release point
        // must fly straight in with 0 hairpin detour loops.
        int penCount = AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(
            120f, 140f, 25f, 145f, overlapping, overlapping.Length, AirOpsThreatRoutingMath.DefaultThreatMarginNm,
            allowGoalInsideBubble: true, wpX, wpZ, 4);
        Expect(penCount == 0,
            $"Penetrating Ko-45 approaching its near-side release corridor inside Bunker Hill must take 0 detours, got {penCount}");

        // Regression 3: Same-side / closest-axis Jam base selection (NE carriers ahead of distant SW land airbase).
        int cmpCarrierVsLand = AirOpsThreatRoutingMath.CompareSupportBasePriority(
            distANm: 255f, targetToBaseABearingDeg: 35f,   // Vilnius NE
            distBNm: 390f, targetToBaseBBearingDeg: 245f,  // Olenya/Cam Ranh SW
            preferredTargetToStrikerBearingDeg: 35f, hasPreferredBearing: true);
        Expect(cmpCarrierVsLand < 0,
            $"NE carrier Ko-45E EW must sort ahead of distant SW Tu-16P airbase (got {cmpCarrierVsLand}).");
        int cmpSameSideCloser = AirOpsThreatRoutingMath.CompareSupportBasePriority(
            distANm: 250f, targetToBaseABearingDeg: 25f,   // closer NE carrier
            distBNm: 280f, targetToBaseBBearingDeg: 35f,   // slightly farther NE carrier
            preferredTargetToStrikerBearingDeg: 35f, hasPreferredBearing: true);
        Expect(cmpSameSideCloser < 0,
            $"Closer same-side carrier must sort ahead (got {cmpSameSideCloser}).");

        // Verify PushPointOutsideBubbles pushes an orbit inside bubble out beyond r+15 nmi.
        float ox = 0f, oz = 150f;
        bool moved = AirOpsThreatRoutingMath.PushPointOutsideBubbles(
            ref ox, ref oz, 0f, -1f, bubbles, 1, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
        Expect(moved && (float)Math.Sqrt(ox * ox + (oz - 100f) * (oz - 100f)) >= 105f,
            $"Orbit inside bubble must push beyond 105 nmi, got moved={moved} ({ox:0.0},{oz:0.0})");

        // Radar EMCON gate.
        Expect(AirOpsThreatRoutingMath.ShouldKeepStrikerRadarSilent(100f, 21.6f, false, 99f, true),
            "Striker outside weapon release range must keep radar silent.");
        Expect(AirOpsThreatRoutingMath.ShouldKeepStrikerRadarSilent(18f, 21.6f, true, 5f, true),
            "Striker holding valid plotted track (<=20 nmi error) must keep radar silent.");
        Expect(!AirOpsThreatRoutingMath.ShouldKeepStrikerRadarSilent(18f, 21.6f, false, 99f, true),
            "Striker inside release range with no plotted track may turn radar on to acquire.");

        // TOT pacing & IP hold.
        Expect(AirOpsThreatRoutingMath.EvaluateTotPacing(40f, 1000.0, 2200.0, 420f, 20f, true) == TotPacingCommand.HoldIp,
            "Early striker approaching SAM edge must HoldIp outside threat bubble.");
        Expect(AirOpsThreatRoutingMath.EvaluateTotPacing(80f, 1000.0, 1400.0, 420f, 80f, true) == TotPacingCommand.Max,
            "Late striker needing >1.28x cruise must command Max.");

        // Synchronized salvo release gate + safety timeout.
        Expect(AirOpsThreatRoutingMath.ShouldHoldSalvoForTotWindow(1000.0, 1300.0, 120f),
            "Early wing at release window -180s must hold salvo.");
        Expect(!AirOpsThreatRoutingMath.ShouldHoldSalvoForTotWindow(1170.0, 1300.0, 120f),
            "Wing within 15s of scheduled release (1180s) must fire.");
        Expect(!AirOpsThreatRoutingMath.ShouldHoldSalvoForTotWindow(1700.0, 1300.0, 120f),
            "Stuck wing past TOT+300s must time out and release (never hang forever).");

        // Standoff release distance (never blind 25 nmi when Kh-22 can fire outside 90 nmi SAM).
        float kh22Rel = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(250f, 90f, isStandoffHighProfile: true);
        Expect(kh22Rel >= 105f && kh22Rel <= 235f,
            $"Kh-22 vs 90 nmi SAM must release outside 105 nmi without diving to 25 nmi, got {kh22Rel}");

        // Regression 9: Workshop F-35C Block 4 / usn_jsm (150 nmi, MinLaunchAlt=200 ft, MaxLaunchAlt=60,000 ft,
        // TypicalFiringAlt=30,000 ft) vs Type 055 (HHQ-9B 160 nmi / HHQ-9C 265 nmi) and Type 054B (HQ-16C 46 nmi):
        // must classify StandoffHigh, stay at cruise/typical firing alt (never 350 ft dash), and release near 88% (132 nmi).
        var jsmVs055Mode = AirOpsFlightProfileMath.ClassifyProfileMode(
            AirOpsStrikeKind.Missile, 150f, 160f, 200f, 60000f, 30000f);
        Expect(jsmVs055Mode == AirOpsFlightProfileMode.StandoffHigh,
            $"JSM (150 nmi, Typical=30,000 ft) vs 160 nmi HHQ-9B must classify StandoffHigh, got {jsmVs055Mode}.");
        var jsmVs9cMode = AirOpsFlightProfileMath.ClassifyProfileMode(
            AirOpsStrikeKind.Missile, 150f, 265f, 200f, 60000f, 30000f);
        Expect(jsmVs9cMode == AirOpsFlightProfileMode.StandoffHigh,
            $"JSM (150 nmi, Typical=30,000 ft) vs 265 nmi HHQ-9C must classify StandoffHigh, got {jsmVs9cMode}.");
        var jsmIngress = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 114.6f, 150f, 265f, true, -143.5f, 35500f, 200f, 200f, 60000f, 30000f);
        float jsmAltFt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in jsmIngress, out AirOpsFlightProfileMode jsmIngMode);
        Expect(jsmIngMode == AirOpsFlightProfileMode.StandoffHigh && jsmAltFt >= 30000f && jsmAltFt <= 36000f,
            $"F-35C JSM transit must stay at high standoff cruise (~35,500 ft, never 350 ft), got mode={jsmIngMode} alt={jsmAltFt}.");
        // Release distance must stay near 88% (132 nmi) instead of collapsing to 95 nmi / 74 nmi.
        float jsmRelVs46 = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(150f, 46f, isStandoffHighProfile: true);
        float jsmRelVs80 = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(150f, 80f, isStandoffHighProfile: true);
        float jsmRelVs125 = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(150f, 125f, isStandoffHighProfile: true);
        float jsmRelVs265 = AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(150f, 265f, isStandoffHighProfile: true);
        Expect(Math.Abs(jsmRelVs46 - 132f) < 0.5f && Math.Abs(jsmRelVs80 - 132f) < 0.5f &&
               Math.Abs(jsmRelVs125 - 140f) < 0.5f && Math.Abs(jsmRelVs265 - 132f) < 0.5f,
            $"JSM release distances unexpected: vs46={jsmRelVs46}, vs80={jsmRelVs80}, vs125={jsmRelVs125}, vs265={jsmRelVs265}.");
        // Long-range missile without TypicalFiringAlt (e.g., AGM-84N 118 nmi vs 265 nmi HHQ-9C) must cruise high outside wep+30 nmi.
        var harpoonFar = new AirOpsIngressProfileInput(
            AirOpsStrikeKind.Missile, 200f, 118f, 265f, true, -65f, 35000f, 200f, 0f, 0f, -1f);
        float harpoonFarAlt = AirOpsFlightProfileMath.ComputeIngressAltitudeFt(in harpoonFar, out _);
        Expect(harpoonFarAlt == 35000f,
            $"AGM-84N (118 nmi) at 200 nmi out (>148 nmi) must hold 35,000 ft cruise instead of dashing low, got {harpoonFarAlt}.");
        // Short-range Kh-29T (16.2 nmi, Typical=33,000 ft) must remain PenetratingHiLoLoHi.
        Expect(AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Missile, 16.2f, 25f, 650f, 35000f, 33000f)
               == AirOpsFlightProfileMode.PenetratingHiLoLoHi,
            "Short-range Kh-29T (16.2 nmi) must remain PenetratingHiLoLoHi even with high TypicalFiringAlt.");

        // Regression 10: Profile-adjusted low-alt/high-speed fuel & tanker gating (NaN/zero safe, 0 B GC).
        float adjRadius = AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(409f, 234f, 100f, 2.5f);
        Expect(adjRadius > 200f && adjRadius < 260f,
            $"Low-alt 100 nmi leg on 234 nmi transit must shrink 409 nmi radius to ~249 nmi, got {adjRadius:0.0}.");
        Expect(AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(409f, 234f, 0f, 2.5f) == 409f,
            "Zero low-alt leg must preserve full 409 nmi high-alt combat radius.");
        Expect(AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(float.NaN, 200f, 50f) == 0f
               && AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(400f, float.NaN, 50f) == 400f,
            "ComputeProfileAdjustedCombatRadiusNm must sanitize NaN safely.");
        float adjBurn = AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(10f, 200f, 100f, 2.5f);
        Expect(Math.Abs(adjBurn - 17.5f) < 0.01f, $"Expected adjusted burn 17.5 kg/nm, got {adjBurn:0.00}.");
        float profFuel = AirOpsReachMath.EstimateProfileFuelKg(200f, 200f, 5f, 14f, 900f);
        Expect(Math.Abs(profFuel - (900f + 1000f + 2800f)) < 0.01f,
            $"Expected profile fuel 4700 kg, got {profFuel:0.0}.");
        float profFuelFallback = AirOpsReachMath.EstimateProfileFuelKg(0f, 100f, 5f, 0f, 500f, 2.5f);
        Expect(Math.Abs(profFuelFallback - (500f + 1250f)) < 0.01f,
            $"Expected fallback multiplier fuel 1750 kg, got {profFuelFallback:0.0}.");
        // Verify tanker gating triggers when low-alt burn shrinks F-35C 409 nmi card below 234 nmi target distance.
        var f35LowAltNoTanker = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 234f,
            organicCombatRadiusNm: AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(409f, 234f, 130f, 2.5f),
            standoffWeaponNm: 0f,
            receiverCanRefuel: true,
            airborneTankerAvailable: false,
            embarkedTankerAvailable: false));
        Expect(!f35LowAltNoTanker.IsReachable,
            "Low-alt dash without tanker must NOT pass organic reach when adjusted radius < target distance.");
        var f35LowAltWithTanker = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
            targetDistanceNm: 234f,
            organicCombatRadiusNm: AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(409f, 234f, 130f, 2.5f),
            standoffWeaponNm: 0f,
            receiverCanRefuel: true,
            airborneTankerAvailable: true,
            usableTankerOffloadKg: 25000f,
            cruiseFuelKgPerNm: AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(10f, 234f, 130f, 2.5f),
            packageCount: 2,
            oneWayOrganicReachNm: 300f));
        Expect(f35LowAltWithTanker.IsReachable && f35LowAltWithTanker.RequiresTanker,
            "Low-alt dash with compatible tanker must require tanker instead of starving.");

        // Zero-GC allocation check on hot math loops.
        var gcBubbles = new[] { new ThreatBubble2D(0f, 100f, 90f), new ThreatBubble2D(40f, 120f, 50f) };
        var gx = new float[4];
        var gz = new float[4];
        for (int w = 0; w < 64; w++)
        {
            AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(0f, 0f, 0f, 240f, gcBubbles, 2, 15f, false, gx, gz, 4);
            AirOpsThreatRoutingMath.EvaluateTotPacing(40f, 1000.0, 1400.0, 420f, 25f, true);
            AirOpsThreatRoutingMath.ShouldKeepStrikerRadarSilent(18f, 21.6f, true, 5f, true);
            AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(409f, 234f, 100f, 2.5f);
            AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(10f, 234f, 100f, 2.5f);
            AirOpsReachMath.EstimateProfileFuelKg(200f, 200f, 5f, 14f, 900f);
        }
        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            AirOpsThreatRoutingMath.ComputeDetourWaypointsNm(0f, 0f, 0f, 240f, gcBubbles, 2, 15f, false, gx, gz, 4);
            AirOpsThreatRoutingMath.EvaluateTotPacing(40f, 1000.0, 1400.0, 420f, 25f, true);
            AirOpsThreatRoutingMath.ShouldKeepStrikerRadarSilent(18f, 21.6f, true, 5f, true);
            AirOpsThreatRoutingMath.ShouldHoldSalvoForTotWindow(1100.0, 1300.0, 120f);
            AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(AirOpsSamThreatTier.HeavyAreaSam, 90f, 21.6f, true);
            AirOpsStrikePlanMath.ShouldHoldShortRangePenetratingAshm(AirOpsSamThreatTier.MediumAreaSam, 20f, 21.6f, true);
            AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(35f, 248f, true);
            AirOpsThreatRoutingMath.ComputeJammerStandoffDistanceNm(112f, 90f, 22f, true, out _);
            AirOpsThreatRoutingMath.ShouldIncludeSamBubbleCandidate(false, false, false, false, true, true);
            AirOpsCapAndAlertMath.IsUrgentAirRaidCandidate(true, false, false, false, 200f, 500f, 100f, 30f);
            AirOpsCapAndAlertMath.ComputeInterceptBurstCap(2, 6);
            AirOpsCapAndAlertMath.EvaluateCapPostureTransition(true, 6, 4, false, false, 200.0, 65.0, -1.0, 100.0, 120f, out _);
            AirOpsTotAndMarshalMath.ShouldAbortMidTransitForSupportFailure(AirOpsStrikeKind.Bomb, AirOpsSamThreatTier.HeavyAreaSam, true, 0f, 90f, true, 40f);
            AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Bomb, 60f, 50f, 0f);
            AirOpsFlightProfileMath.ClassifyProfileMode(AirOpsStrikeKind.Missile, 150f, 265f, 200f, 60000f, 30000f);
            AirOpsReachMath.ComputeProfileAdjustedCombatRadiusNm(409f, 234f, 100f, 2.5f);
            AirOpsReachMath.ComputeProfileAdjustedFuelBurnKgPerNm(10f, 234f, 100f, 2.5f);
            AirOpsReachMath.EstimateProfileFuelKg(200f, 200f, 5f, 14f, 900f);
        }
        long allocBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;
        Expect(allocBytes == 0, $"AirOpsThreatRoutingMath hot loop allocated {allocBytes} B (expected 0 B).");

        Console.WriteLine("PASS: Threat-bubble routing, umbrella clustering, standoff hold, pure-fighter filter, pacing & 0 B GC");
    }
}
