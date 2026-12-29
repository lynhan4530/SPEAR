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
            }
            return sum;
        }
    }
}
