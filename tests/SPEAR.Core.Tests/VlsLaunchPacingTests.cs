using System;
using SPEAR.Core;

internal static class VlsLaunchPacingTests
{
    public static void RunAll()
    {
        CheckType055MultiNamePacing();
        CheckBurkeF3StaggeredForwardAftAndRoundRobin();
        CheckBunkerHillAndSpruanceMultiModuleNormalization();
        CheckRotaryColdLaunchDrums();
        CheckFullVanillaAndWorkshopCatalogSweep();
        CheckFarmZoneClassification();
        CheckClockResetsAndNonFiniteBounds();
        CheckHotPathZeroAllocations();
    }

    private static void CheckType055MultiNamePacing()
    {
        var ht1Fwd = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "H_HT-1", containerCount: 16, localZ: 0.59f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 60, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_vls_1");
        var ht1HotX2Fwd = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "H_HT-1_Hot_x2", containerCount: 16, localZ: 0.51f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 60, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_vls_3");
        var ht1AsbmAft = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "H_HT-1_ASBM", containerCount: 8, localZ: -0.62f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 60, authoredSharedLaunchIntervalSec: 3.0f, farmHint: "coll_vls_8");

        VlsLauncherProfile p9b = VlsLaunchPacingMath.ComputeProfile(in ht1Fwd, shipHasMultipleFarms: true);
        VlsLauncherProfile p9c = VlsLaunchPacingMath.ComputeProfile(in ht1HotX2Fwd, shipHasMultipleFarms: true);
        VlsLauncherProfile pAsbm = VlsLaunchPacingMath.ComputeProfile(in ht1AsbmAft, shipHasMultipleFarms: true);

        Expect(p9b.CadenceClass == VlsCadenceClass.ModernVls && p9b.FarmZone == VlsFarmZone.Forward,
            "Type 055 H_HT-1 must classify as ModernVls Forward.");
        Expect(p9c.CadenceClass == VlsCadenceClass.ModernVls && p9c.FarmZone == VlsFarmZone.Forward,
            "Type 055 H_HT-1_Hot_x2 must classify as ModernVls Forward.");
        Expect(pAsbm.CadenceClass == VlsCadenceClass.ModernVls && pAsbm.FarmZone == VlsFarmZone.Aft &&
               pAsbm.NormalizedFireRatePerMinute == 0,
            "Type 055 H_HT-1_ASBM must classify as ModernVls Aft without raising fire rate.");

        // Simulate firing HHQ-9B at t=10.0 from H_HT-1 (Fwd), then trying HHQ-9C from H_HT-1_Hot_x2 (Fwd).
        double shipLast = 10.0;
        double fwdLast = 10.0;
        double aftLast = double.NegativeInfinity;

        // Dual-name exploit blocked at 0.5 s, 1.0 s, and 1.49 s in same forward farm.
        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(10.5, shipLast, fwdLast, in p9c),
            "Type 055 H_HT-1_Hot_x2 must be delayed at +0.5 s after H_HT-1 launch.");
        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(11.0, shipLast, fwdLast, in p9c),
            "Type 055 H_HT-1_Hot_x2 must be delayed at +1.0 s (ship-wide < 1.2 s).");
        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(11.49, shipLast, fwdLast, in p9c),
            "Type 055 H_HT-1_Hot_x2 must be delayed at +1.49 s (same-farm < 1.5 s).");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(11.5, shipLast, fwdLast, in p9c),
            "Type 055 forward bank must clear at exactly +1.5 s (parity with Burke aft bank).");

        // Aft VLS can stagger at ship-wide 1.2 s, not delayed until 1.5 s.
        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(11.19, shipLast, aftLast, in pAsbm),
            "Type 055 aft VLS must respect ship-wide 1.2 s interval.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(11.2, shipLast, aftLast, in pAsbm),
            "Type 055 aft VLS must clear at ship-wide 1.2 s.");
    }

    private static void CheckBurkeF3StaggeredForwardAftAndRoundRobin()
    {
        var fwdSm6 = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "eu_mk41", containerCount: 8, localZ: 0.45f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_vls_f");
        var aftSm6 = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "eu_mk41", containerCount: 8, localZ: -0.55f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_vls_r");
        var fwdEssm = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "eu_mk41_quad", containerCount: 8, localZ: 0.48f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_vls_f");

        VlsLauncherProfile pFwd = VlsLaunchPacingMath.ComputeProfile(in fwdSm6, shipHasMultipleFarms: true);
        VlsLauncherProfile pAft = VlsLaunchPacingMath.ComputeProfile(in aftSm6, shipHasMultipleFarms: true);
        VlsLauncherProfile pEssm = VlsLaunchPacingMath.ComputeProfile(in fwdEssm, shipHasMultipleFarms: true);

        // Single 8-cell Mk 41 module keeps 30 rpm (2.0 s) shared-plenum clearance.
        Expect(pFwd.NormalizedFireRatePerMinute == 0 && pAft.NormalizedFireRatePerMinute == 0 && pEssm.NormalizedFireRatePerMinute == 0,
            "8-cell Mk 41 modules must preserve 30 rpm (2.0 s) per-module plenum cadence.");

        // Simulate 6 staggered Fwd <-> Aft SM-6 launches: should run at steady 1.2 s cadence!
        double shipLast = double.NegativeInfinity;
        double fwdLast = double.NegativeInfinity;
        double aftLast = double.NegativeInfinity;
        double ws6Last = double.NegativeInfinity;
        double ws11Last = double.NegativeInfinity;

        double t = 100.0;
        for (int shot = 0; shot < 6; shot++)
        {
            double readyFwd = VlsLaunchPacingMath.ComputeEarliestReadyTime(t, ws6Last, 30, shipLast, fwdLast, in pFwd);
            double readyAft = VlsLaunchPacingMath.ComputeEarliestReadyTime(t, ws11Last, 30, shipLast, aftLast, in pAft);

            bool pickAft = readyAft + 0.01 < readyFwd;
            double fireTime = pickAft ? readyAft : readyFwd;

            if (shot > 0)
            {
                double delta = fireTime - shipLast;
                Expect(Math.Abs(delta - VlsLaunchPacingMath.ModernShipIntervalSec) < 1e-6,
                    $"Burke F3 Fwd/Aft stagger shot {shot} expected 1.2 s spacing, got {delta:F3} s.");
            }

            if (pickAft)
            {
                Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(fireTime, shipLast, aftLast, in pAft), "Aft should be ready at fireTime.");
                shipLast = fireTime;
                aftLast = fireTime;
                ws11Last = fireTime;
            }
            else
            {
                Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(fireTime, shipLast, fwdLast, in pFwd), "Fwd should be ready at fireTime.");
                shipLast = fireTime;
                fwdLast = fireTime;
                ws6Last = fireTime;
            }

            t = fireTime + 0.02;
        }

        // Simulate Aft-only round-robin across WS11 + WS14 (after WS6 empties): should run at 1.5 s (40 rpm)!
        shipLast = 200.0;
        aftLast = 200.0;
        double mod1Last = 200.0;
        double mod2Last = double.NegativeInfinity;
        double r1 = VlsLaunchPacingMath.ComputeEarliestReadyTime(200.02, mod1Last, 30, shipLast, aftLast, in pAft);
        double r2 = VlsLaunchPacingMath.ComputeEarliestReadyTime(200.02, mod2Last, 30, shipLast, aftLast, in pAft);
        Expect(Math.Abs(r1 - 202.0) < 1e-6 && Math.Abs(r2 - 201.5) < 1e-6 && r2 < r1,
            $"Aft module 2 should be preferred at 201.5 s over module 1 at 202.0 s (got r1={r1}, r2={r2}).");
    }

    private static void CheckBunkerHillAndSpruanceMultiModuleNormalization()
    {
        var bunkerHillFwd = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "MK41", containerCount: 61, localZ: 0.603f, isVerticallyOriented: false,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_mk41_1");
        var euSylverSlow = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "eu_sylver_A50", containerCount: 16, localZ: 0.55f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 20, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_a50");
        var heavyLmvls = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "eu_lmvls_apm", containerCount: 4, localZ: 0.35f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 20, authoredSharedLaunchIntervalSec: 2.5f, farmHint: "coll_LMVLS");

        VlsLauncherProfile pBh = VlsLaunchPacingMath.ComputeProfile(in bunkerHillFwd, shipHasMultipleFarms: true);
        VlsLauncherProfile pSyl = VlsLaunchPacingMath.ComputeProfile(in euSylverSlow, shipHasMultipleFarms: false);
        VlsLauncherProfile pLm = VlsLaunchPacingMath.ComputeProfile(in heavyLmvls, shipHasMultipleFarms: false);

        Expect(pBh.NormalizedFireRatePerMinute == 40,
            $"61-cell Mk 41 bundled launcher must normalize FR 30 -> 40 rpm (got {pBh.NormalizedFireRatePerMinute}).");
        Expect(pSyl.NormalizedFireRatePerMinute == 40,
            $"16-cell slow Sylver must normalize FR 20 -> 40 rpm (got {pSyl.NormalizedFireRatePerMinute}).");
        Expect(pLm.NormalizedFireRatePerMinute == 0,
            $"Heavy strike LMVLS (SLI=2.5) must not raise fire rate (got {pLm.NormalizedFireRatePerMinute}).");
    }

    private static void CheckRotaryColdLaunchDrums()
    {
        var kirovFort = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "SA-N-6", containerCount: 12, localZ: 0.85f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 12, authoredSharedLaunchIntervalSec: 0f, farmHint: "coll_s300");
        var udaloyFwd = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "SA-N-9", containerCount: 4, localZ: 0.4f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_sa-n-9_1");
        var udaloyAft = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "SA-N-9", containerCount: 4, localZ: -0.4f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f, farmHint: "coll_sa-n-9_2");
        var type052cDrum = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "H/AJK-03", containerCount: 6, localZ: 0.4f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 90, authoredSharedLaunchIntervalSec: 0f, farmHint: "VLS_Mount_1");

        VlsLauncherProfile pKirov = VlsLaunchPacingMath.ComputeProfile(in kirovFort, shipHasMultipleFarms: false);
        VlsLauncherProfile pUdaloyFwd = VlsLaunchPacingMath.ComputeProfile(in udaloyFwd, shipHasMultipleFarms: true);
        VlsLauncherProfile pUdaloyAft = VlsLaunchPacingMath.ComputeProfile(in udaloyAft, shipHasMultipleFarms: true);
        VlsLauncherProfile p052c = VlsLaunchPacingMath.ComputeProfile(in type052cDrum, shipHasMultipleFarms: true);

        Expect(pKirov.CadenceClass == VlsCadenceClass.RotaryDrum &&
               Math.Abs(pKirov.ShipIntervalSec - 3.0) < 1e-6 &&
               Math.Abs(pKirov.FarmIntervalSec - 3.0) < 1e-6 &&
               pKirov.NormalizedFireRatePerMinute == 0,
            "Single-farm S-300F Fort must pace at 3.0 s and never speed up authored FR.");

        Expect(pUdaloyFwd.CadenceClass == VlsCadenceClass.RotaryDrum &&
               Math.Abs(pUdaloyFwd.ShipIntervalSec - 1.5) < 1e-6 &&
               Math.Abs(pUdaloyFwd.FarmIntervalSec - 3.0) < 1e-6,
            "Multi-farm SA-N-9 must stagger Fwd/Aft at 1.5 s while keeping 3.0 s per drum bank.");

        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(52.99, 50.0, 50.0, in pKirov), "S-300F must hold at +2.99 s.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(53.0, 50.0, 50.0, in pKirov), "S-300F must release at +3.0 s.");

        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(51.49, 50.0, double.NegativeInfinity, in pUdaloyAft), "Udaloy Aft must hold at +1.49 s.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(51.5, 50.0, double.NegativeInfinity, in pUdaloyAft), "Udaloy Aft must release at +1.5 s.");

        Expect(p052c.CadenceClass == VlsCadenceClass.RotaryDrum &&
               VlsLaunchPacingMath.ShouldDelayLaunch(52.5, 50.0, 50.0, in p052c),
            "Type 052C H/AJK-03 revolver drum must be clamped to 3.0 s per farm despite FR=90.");
    }

    private static void CheckFullVanillaAndWorkshopCatalogSweep()
    {
        // All real surface-ship Modern VLS entries observed across vanilla + Workshop mods
        string[] modernVlsSystems =
        {
            "MK41", "MK41_RSA", "MK41_TLAM", "MK41_H", "MK41_ESSM", "MK41_VLS",
            "eu_mk41", "eu_mk41_quad", "eu_mk56", "eu_mk57", "eu_mk57_quad",
            "eu_mk48", "eu_mk48_offset", "eu_sylver_A50", "Sylver_A43", "Sylver_A50", "Sylver_A70",
            "H_HT-1", "H_HT-1_x4", "H_HT-1_ASBM", "H_HT-1_Hot", "H_HT-1_Hot_x2",
            "GJB5860-2006", "H/AJK-16_VLS", "H/AKJ-16", "HQ-16",
            "UKSK", "REDUT", "3S90M", "rfn_Redut", "rfn_Redut_q", "rfn_3s14", "rfn_3s90m",
            "eu_3S14UK", "k2_Redut_quad", "k2_Redut_single",
            "ko_kvls", "ko_kvls_quad", "eu_ExLS", "eu_ExLS_quad", "eu_CAMM_launcher",
            "eu_IRIS-T_launcher", "eu_lmvls", "eu_lmvls_apm", "CPS",
            "MRS_MK41", "MRS_Mk48", "TK_MK41", "MGM_Mk41", "NFFM_Mk41",
            "TK_MK41_ESSM_Quad", "MRS_Mk48_ESSM", "jmsdf_akizuki_mk41", "jmsdf_akizuki_mk41_quad",
            "Iowa30_Mk41_16", "Iowa30_Mk41_32"
        };

        foreach (string sys in modernVlsSystems)
        {
            var spec = new VlsLauncherSpec(
                isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
                moduleName: "VLS", systemName: sys, containerCount: 8, localZ: 0.5f, isVerticallyOriented: true,
                authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f);
            Expect(VlsLaunchPacingMath.ClassifyCadence(in spec) == VlsCadenceClass.ModernVls,
                $"Catalog sweep failed: '{sys}' expected ModernVls.");
        }

        // Surface VLS mod entry that forgot ModuleType=VLS (vertical fallback)
        var seaWolfVls = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "SmallLauncher", systemName: "SeaWolf_VLS", containerCount: 32, localZ: 0.5f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 60, authoredSharedLaunchIntervalSec: 1.0f);
        Expect(VlsLaunchPacingMath.ClassifyCadence(in seaWolfVls) == VlsCadenceClass.ModernVls,
            "SeaWolf_VLS with vertical containers must classify as ModernVls.");

        // All real rotary cold-launch drums across vanilla + Workshop
        string[] rotaryDrumSystems =
        {
            "SA-N-6", "SA-N-9", "B-203A", "B-204", "3S95", "H/AJK-03",
            "PLAN_SAN6", "rfn_S300F", "rfn_S300F_quad"
        };

        foreach (string sys in rotaryDrumSystems)
        {
            var spec = new VlsLauncherSpec(
                isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
                moduleName: "VLS", systemName: sys, containerCount: 8, localZ: 0.5f, isVerticallyOriented: true,
                authoredFireRatePerMinute: 20, authoredSharedLaunchIntervalSec: 0f);
            Expect(VlsLaunchPacingMath.ClassifyCadence(in spec) == VlsCadenceClass.RotaryDrum,
                $"Catalog sweep failed: '{sys}' expected RotaryDrum.");
        }

        // Strict domain exclusions: submarines, land TELs, trainable rails, angled SSM boxes, non-missile launchers
        string[] nonVlsAngledBoxes =
        {
            "MK141", "MK141_2", "SS-N-3_Redut", "SS-N-12", "SS-N-19",
            "eu_NSM_quad_launcher", "YJ-83", "YJ-62", "KT-184", "C_802_2"
        };

        foreach (string sys in nonVlsAngledBoxes)
        {
            // Even if vertically flagged by accident, SS-N-3_Redut etc. with BigLauncher must stay excluded.
            var spec = new VlsLauncherSpec(
                isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
                moduleName: "BigLauncher", systemName: sys, containerCount: 4, localZ: 0.2f, isVerticallyOriented: true,
                authoredFireRatePerMinute: 60, authoredSharedLaunchIntervalSec: 2.0f);
            Expect(VlsLaunchPacingMath.ClassifyCadence(in spec) == VlsCadenceClass.None,
                $"Excluded angled SSM box '{sys}' must not classify as VLS.");
        }

        // Submarines and Land TELs (even when ModuleType=VLS!) must stay excluded
        string[] nonVesselVls = { "Sub_VLS_mw", "VLS_PLAN_SSBN_mw", "eu_VLS_Ohio_SSGN", "HQ-9", "9k331", "TOCHKA", "SAMPT" };
        foreach (string sys in nonVesselVls)
        {
            var spec = new VlsLauncherSpec(
                isSurfaceVessel: false, isMissileLauncher: true, isMountRotatable: false, areContainersRotatable: false,
                moduleName: "VLS", systemName: sys, containerCount: 16, localZ: 0.3f, isVerticallyOriented: true,
                authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f);
            Expect(VlsLaunchPacingMath.ClassifyCadence(in spec) == VlsCadenceClass.None,
                $"Non-surface-vessel launcher '{sys}' must return None.");
        }

        // Trainable arm/box SAM launchers (Mk 13, Mk 26, SA-N-4, HQ-10) must stay excluded
        var trainableRail = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: true, isMountRotatable: true, areContainersRotatable: false,
            moduleName: "VLS", systemName: "MK26", containerCount: 2, localZ: 0.5f, isVerticallyOriented: false,
            authoredFireRatePerMinute: 12, authoredSharedLaunchIntervalSec: 0f);
        Expect(VlsLaunchPacingMath.ClassifyCadence(in trainableRail) == VlsCadenceClass.None,
            "Rotatable mount must return None.");

        // Non-missile launchers (torpedo, RBU, noisemaker) must stay excluded
        var torpedoTube = new VlsLauncherSpec(
            isSurfaceVessel: true, isMissileLauncher: false, isMountRotatable: false, areContainersRotatable: false,
            moduleName: "VLS", systemName: "MK41", containerCount: 8, localZ: 0.5f, isVerticallyOriented: true,
            authoredFireRatePerMinute: 30, authoredSharedLaunchIntervalSec: 1.0f);
        Expect(VlsLaunchPacingMath.ClassifyCadence(in torpedoTube) == VlsCadenceClass.None,
            "Non-missile launcher must return None.");
    }

    private static void CheckFarmZoneClassification()
    {
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(0.55f) == VlsFarmZone.Forward, "Positive Z -> Forward.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(-0.55f) == VlsFarmZone.Aft, "Negative Z -> Aft.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(0f, "coll_vls_r") == VlsFarmZone.Aft, "Zero Z + _r hint -> Aft.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(0f, "MK41_aft") == VlsFarmZone.Aft, "Zero Z + aft hint -> Aft.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(0f, "coll_sa-n-9_2") == VlsFarmZone.Aft, "Zero Z + _2 hint -> Aft.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(0f, "coll_vls_f") == VlsFarmZone.Forward, "Zero Z + _f hint -> Forward.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(float.NaN, "coll_vls_r") == VlsFarmZone.Aft, "NaN Z falls back to hint.");
        Expect(VlsLaunchPacingMath.ClassifyFarmZone(float.PositiveInfinity, null) == VlsFarmZone.Forward, "Inf Z without hint defaults to Forward.");
    }

    private static void CheckClockResetsAndNonFiniteBounds()
    {
        var profile = new VlsLauncherProfile(VlsCadenceClass.ModernVls, VlsFarmZone.Forward, 1.2, 1.5, 0);

        // Fresh mission (-Infinity last times) -> ready immediately
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(0.0, double.NegativeInfinity, double.NegativeInfinity, in profile),
            "Fresh ship must not be delayed.");

        // Clock reset / save-load backward jump (now < lastLaunchTime) -> must NOT deadlock!
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(5.0, 120.0, 120.0, in profile),
            "Backward mission clock jump must never deadlock VLS.");

        // Non-finite inputs -> fail-open (never deadlock)
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(double.NaN, 10.0, 10.0, in profile), "NaN now must fail-open.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(double.PositiveInfinity, 10.0, 10.0, in profile), "Inf now must fail-open.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(10.5, double.NaN, double.NaN, in profile), "NaN timestamps must fail-open.");

        // Unmanaged profile -> never delays
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(10.1, 10.0, 10.0, in VlsLauncherProfile.None),
            "Unmanaged profile must never delay.");

        // Exact equality boundary including IEEE-754 drift (e.g. 11.2 - 10.0 == 1.1999999999999993)
        Expect(VlsLaunchPacingMath.ShouldDelayLaunch(11.199999, 10.0, double.NegativeInfinity, in profile),
            "Just under ship interval must delay.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(11.2, 10.0, double.NegativeInfinity, in profile),
            "Exact ship interval equality (10.0 -> 11.2) must clear.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(1001.2, 1000.0, double.NegativeInfinity, in profile),
            "Exact ship interval equality at large mission time (1000.0 -> 1001.2) must clear.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(86401.2, 86400.0, double.NegativeInfinity, in profile),
            "Exact ship interval equality at 24h mission time must clear.");
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(11.5, 10.0, 10.0, in profile),
            "Exact farm interval equality (10.0 -> 11.5) must clear.");

        // ComputeEarliestReadyTime -> ShouldDelayLaunch consistency across non-trivial timestamps
        double nextReady = VlsLaunchPacingMath.ComputeEarliestReadyTime(10.05, 10.0, 60, 10.0, double.NegativeInfinity, in profile);
        Expect(!VlsLaunchPacingMath.ShouldDelayLaunch(nextReady, 10.0, double.NegativeInfinity, in profile),
            "ShouldDelayLaunch must always clear at timestamp returned by ComputeEarliestReadyTime.");

        // ComputeEarliestReadyTime clock-reset and NaN safety
        Expect(Math.Abs(VlsLaunchPacingMath.ComputeEarliestReadyTime(5.0, 99.0, 30, 99.0, 99.0, in profile) - 5.0) < 1e-6,
            "Clock reset must return now as earliest ready time.");
        Expect(VlsLaunchPacingMath.ComputeEarliestReadyTime(double.NaN, 10.0, 30, 10.0, 10.0, in profile) == 0.0,
            "NaN now must return 0.0.");
    }

    private static void CheckHotPathZeroAllocations()
    {
        var profile = new VlsLauncherProfile(VlsCadenceClass.ModernVls, VlsFarmZone.Forward, 1.2, 1.5, 0);

        // Warm up JIT
        bool sink = false;
        double sinkD = 0.0;
        for (int i = 0; i < 1000; i++)
        {
            sink ^= VlsLaunchPacingMath.ShouldDelayLaunch(100.0 + i * 0.01, 100.0, 99.5, in profile);
            sinkD += VlsLaunchPacingMath.ComputeEarliestReadyTime(100.0 + i * 0.01, 99.0, 30, 100.0, 99.5, in profile);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100_000; i++)
        {
            double now = 100.0 + (i & 255) * 0.01;
            sink ^= VlsLaunchPacingMath.ShouldDelayLaunch(now, 100.0, 99.5, in profile);
            sinkD += VlsLaunchPacingMath.ComputeEarliestReadyTime(now, 99.0, 30, 100.0, 99.5, in profile);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Expect(allocated == 0, $"VLS pacing hot path allocated {allocated} bytes across 100,000 iterations (expected 0 B).");
        Expect(sinkD > 0.0 || !sink, "Keep benchmark results live.");
        Console.WriteLine("PASS: VLS launch pacing (Type 055, Burke F3, Bunker Hill, rotary drums, full catalog sweep, clock resets, 100k 0 B GC)");
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
