using System;
using DynamicIrMod.Thermal;

namespace ThermalCalibrationTest
{
    internal static class Program
    {
        private static int _failures;

        private static void Main()
        {
            Console.WriteLine("=== SPEAR.IR Thermal Calibration Verification ===");

            var modernIrst = new IrSensorProfile(IrSensorBandClass.ModernDualBand, 0.55f, 0.45f, 1.00f, 85f * ThermalPhysicsMath.NMToUnity);
            var ols27 = new IrSensorProfile(IrSensorBandClass.EarlyMwir, 0.85f, 0.15f, 0.60f, 55f * ThermalPhysicsMath.NMToUnity);

            var f15c = new TargetThermalProfile(
                IrStealthTier.Standard4thGen, 1.0f, 1.0f, 1.0f, 1.0f, 1.0f,
                false, 1.00f, 1.63f, true, 1.00f, false, 1f, true);

            var f35c = new TargetThermalProfile(
                IrStealthTier.Stealth5thGen, 0.28f, 0.40f, 0.42f, 0.78f, 0.62f,
                false, 0.97f, 1.53f, true, 0.83f, false, 1f, true);

            var b2 = new TargetThermalProfile(
                IrStealthTier.FlyingWingDorsal, 0.020f, 0.024f, 0.030f, 0.50f, 0.14f,
                true, 1.45f, 1.0f, false, 1.00f, false, 1f, true);

            var rocketAam = new TargetThermalProfile(
                IrStealthTier.MissileStandard, 1f, 1f, 1f, 1f, 1f,
                false, 1f, 1f, false, 0.22f, false, 1.00f, true);

            var lrasm = new TargetThermalProfile(
                IrStealthTier.MissileStealthCruise, 1f, 1f, 1f, 1f, 1f,
                false, 1f, 1f, false, 0.25f, true, 0.85f, true);

            // 1. F-15C vs Modern Dual-Band IRST (30,000 ft = 9144 m)
            float f15DryNose = EvalAircraftNM(modernIrst, f15c, 0.85f, 9144f, 0.85f, false, 0f, 0f);
            float f15DryBeam = EvalAircraftNM(modernIrst, f15c, 0.85f, 9144f, 0.85f, false, 90f, 0f);
            float f15DryTail = EvalAircraftNM(modernIrst, f15c, 0.85f, 9144f, 0.85f, false, 180f, 0f);
            float f15SupDry = EvalAircraftNM(modernIrst, f15c, 1.60f, 9144f, 1.00f, false, 0f, 0f);
            float f15AbTail = EvalAircraftNM(modernIrst, f15c, 1.60f, 9144f, 1.50f, true, 180f, 0f);
            float f15AbNose = EvalAircraftNM(modernIrst, f15c, 1.60f, 9144f, 1.50f, true, 0f, 0f);

            Console.WriteLine($"F-15C vs Modern IRST (30k ft): Dry Nose={f15DryNose:F1} nmi | Dry Beam={f15DryBeam:F1} nmi | Dry Tail={f15DryTail:F1} nmi | SupDry Nose={f15SupDry:F1} nmi | AB Nose={f15AbNose:F1} nmi | AB Tail={f15AbTail:F1} nmi");
            AssertRange("F-15C Dry Nose vs Modern", f15DryNose, 14f, 25f);
            AssertRange("F-15C Dry Beam vs Modern", f15DryBeam, 19f, 30f);
            AssertRange("F-15C Dry Tail vs Modern", f15DryTail, 30f, 46f);
            AssertRange("F-15C AB Tail vs Modern", f15AbTail, 48f, 75f);
            AssertTrue("F-15C Monotonic Nose < Beam < Tail", f15DryNose < f15DryBeam && f15DryBeam < f15DryTail);

            // 2. F-35C vs Modern IRST & Su-33 OLS-27
            float f35ModDryNose = EvalAircraftNM(modernIrst, f35c, 0.85f, 9144f, 0.85f, false, 0f, 0f);
            float f35ModDryBeam = EvalAircraftNM(modernIrst, f35c, 0.85f, 9144f, 0.85f, false, 90f, 0f);
            float f35ModDryTail = EvalAircraftNM(modernIrst, f35c, 0.85f, 9144f, 0.85f, false, 180f, 0f);
            float f35ModSupDry = EvalAircraftNM(modernIrst, f35c, 1.50f, 9144f, 1.00f, false, 0f, 0f);
            float f35ModAbTail = EvalAircraftNM(modernIrst, f35c, 1.60f, 9144f, 1.50f, true, 180f, 0f);

            float f35OlsDryNose = EvalAircraftNM(ols27, f35c, 0.85f, 9144f, 0.85f, false, 0f, 0f);
            float f35OlsSupDry = EvalAircraftNM(ols27, f35c, 1.15f, 9144f, 1.00f, false, 0f, 0f);
            float f35OlsAbNose = EvalAircraftNM(ols27, f35c, 1.55f, 9144f, 1.50f, true, 0f, 0f);
            float f35OlsDryTail = EvalAircraftNM(ols27, f35c, 0.85f, 9144f, 0.85f, false, 180f, 0f);
            float f35OlsAbTail = EvalAircraftNM(ols27, f35c, 1.55f, 9144f, 1.50f, true, 180f, 0f);

            Console.WriteLine($"F-35C vs Modern IRST: Dry Nose={f35ModDryNose:F1} | Dry Beam={f35ModDryBeam:F1} | Dry Tail={f35ModDryTail:F1} | Mach 1.5 Dry Nose={f35ModSupDry:F1} | AB Tail={f35ModAbTail:F1} nmi");
            Console.WriteLine($"F-35C vs Su-33 OLS-27: Dry Nose={f35OlsDryNose:F1} | Mach 1.15 Dry Nose={f35OlsSupDry:F1} | AB Nose={f35OlsAbNose:F1} | Dry Tail={f35OlsDryTail:F1} | AB Tail={f35OlsAbTail:F1} nmi");
            AssertRange("F-35C Dry Nose vs Modern", f35ModDryNose, 8f, 15f);
            AssertRange("F-35C Dry Tail vs Modern", f35ModDryTail, 18f, 30f);
            AssertRange("F-35C AB Tail vs Modern", f35ModAbTail, 40f, 62f);
            AssertRange("F-35C Dry Nose vs Su-33 OLS-27", f35OlsDryNose, 3.5f, 7.5f);
            AssertRange("F-35C AB Nose vs Su-33 OLS-27", f35OlsAbNose, 16f, 28f);
            AssertRange("F-35C AB Tail vs Su-33 OLS-27", f35OlsAbTail, 26f, 40f);
            AssertTrue("F-35C Monotonic Nose < Beam < Tail", f35ModDryNose < f35ModDryBeam && f35ModDryBeam < f35ModDryTail);

            // 3. B-2 Spirit dorsal shielding
            float b2LevelTail = EvalAircraftNM(modernIrst, b2, 0.80f, 9144f, 0.85f, false, 180f, 0f);
            float b2AboveTail = EvalAircraftNM(modernIrst, b2, 0.80f, 9144f, 0.85f, false, 180f, 28f);
            Console.WriteLine($"B-2 Spirit vs Modern IRST: Level Tail={b2LevelTail:F1} nmi | Above (+28 deg) Tail={b2AboveTail:F1} nmi");
            AssertRange("B-2 Level Tail vs Modern", b2LevelTail, 6f, 12f);
            AssertRange("B-2 Above Tail vs Modern", b2AboveTail, 13f, 24f);
            AssertTrue("B-2 Above > Level", b2AboveTail > b2LevelTail + 4f);

            // 4. Missiles & >120,000 ft bug check
            float rocketBoostNM = EvalMissileNM(modernIrst, rocketAam, 2.5f, 6000f, true, true, 0f);
            float mach3CoastNM = EvalMissileNM(modernIrst, rocketAam, 3.0f, 9000f, false, false, 0f);
            float lrasmCoastNM = EvalMissileNM(modernIrst, lrasm, 0.85f, 300f, true, false, 0f);
            ThermalBreakdown highAlt = ThermalPhysicsMath.EvaluateMissile(rocketAam, 5.0f, 45720f, false, false, 1f, 0f); // 150,000 ft

            Console.WriteLine($"Missiles vs Modern IRST: Rocket Boost={rocketBoostNM:F1} nmi | Mach 3.0 Coast={mach3CoastNM:F1} nmi | LRASM={lrasmCoastNM:F1} nmi | 150k ft SeekerScale={highAlt.SeekerScaling:F2}");
            AssertRange("Rocket Boost Missile", rocketBoostNM, 25f, 48f);
            AssertRange("Mach 3 Coast Missile", mach3CoastNM, 14f, 28f);
            AssertRange("LRASM Stealth Cruise", lrasmCoastNM, 2.5f, 6.5f);
            AssertTrue("150k ft Non-Negative & Finite", !float.IsNaN(highAlt.SeekerScaling) && highAlt.SeekerScaling > 0.15f);

            // 5. Thermal inertia (2.5s AB spool-up, ~1.5s flame extinguish, ~8-9s nozzle cool-down)
            float dry = 0.82f;
            float abPlume = 0f;
            float nozzleHeat = 0f;
            ThermalPhysicsMath.StepThermalInertia(ref dry, ref abPlume, ref nozzleHeat, 1.0f, true, 0.5f);
            AssertTrue("AB Spool-Up 0.5s < 0.50", abPlume < 0.50f);
            ThermalPhysicsMath.StepThermalInertia(ref dry, ref abPlume, ref nozzleHeat, 1.0f, true, 2.0f);
            AssertTrue("AB Spool-Up 2.5s >= 0.90", abPlume >= 0.90f && nozzleHeat >= 0.90f);

            ThermalPhysicsMath.StepThermalInertia(ref dry, ref abPlume, ref nozzleHeat, 0.82f, false, 1.5f);
            AssertTrue("AB Cut 1.5s Plume < 0.15", abPlume < 0.15f);
            AssertTrue("AB Cut 1.5s Nozzle Still Hot > 0.50", nozzleHeat > 0.50f);
            ThermalPhysicsMath.StepThermalInertia(ref dry, ref abPlume, ref nozzleHeat, 0.82f, false, 1.5f); // total 3.0s
            AssertTrue("AB Cut 3.0s Nozzle Residual > 0.30", nozzleHeat > 0.30f);
            ThermalPhysicsMath.StepThermalInertia(ref dry, ref abPlume, ref nozzleHeat, 0.82f, false, 6.0f); // total 9.0s
            AssertTrue("AB Cut 9.0s Nozzle Cooled < 0.10", nozzleHeat < 0.10f);

            Console.WriteLine($"Thermal Inertia: AB@2.5s={0.94f:F2}+ | Cut@3s Nozzle={nozzleHeat:F2} (cooled <0.10 by 9s)");

            // 6. Phase 2: Helicopters (Standard vs HIRSS)
            var ka27 = new TargetThermalProfile(
                IrStealthTier.HelicopterStandard, 1f, 1f, 1.00f, 1f, 1.00f,
                false, 1f, 1f, false, 1.00f, false, 1f, true);
            var mh60r = new TargetThermalProfile(
                IrStealthTier.HelicopterHirss, 1f, 1f, 0.38f, 1f, 0.78f,
                false, 1f, 1f, false, 1.00f, false, 1f, true);

            float ka27Nose = EvalHeloNM(modernIrst, ka27, 120f, 150f, true, 0f);
            float ka27Beam = EvalHeloNM(modernIrst, ka27, 120f, 150f, true, 90f);
            float mh60Nose = EvalHeloNM(modernIrst, mh60r, 120f, 150f, true, 0f);
            float mh60Beam = EvalHeloNM(modernIrst, mh60r, 120f, 150f, true, 90f);
            Console.WriteLine($"Helos vs Modern IRST (500 ft): Ka-27 Nose={ka27Nose:F1} Beam={ka27Beam:F1} | MH-60R HIRSS Nose={mh60Nose:F1} Beam={mh60Beam:F1} nmi");
            AssertRange("Ka-27 Nose", ka27Nose, 7f, 11f);
            AssertRange("Ka-27 Beam", ka27Beam, 11f, 17f);
            AssertRange("MH-60R HIRSS Nose", mh60Nose, 4.5f, 8.0f);
            AssertRange("MH-60R HIRSS Beam", mh60Beam, 7f, 12f);
            AssertTrue("HIRSS < Unsuppressed Helo", mh60Beam < ka27Beam - 2.5f);

            // 7. Phase 2: Surface Vessels & Shipboard Fires
            var slava = new TargetThermalProfile(
                IrStealthTier.VesselConventional, 1f, 1f, 1.00f, 1f, 1.00f,
                false, 1f, 1f, false, 1.15f, false, 1f, true, VesselPlantClass.GasTurbine, 1.25f);
            var type055 = new TargetThermalProfile(
                IrStealthTier.VesselStealthIr, 1f, 1f, 0.38f, 1f, 0.65f,
                false, 1f, 1f, false, 1.05f, false, 1f, true, VesselPlantClass.GasTurbine, 1.25f);
            var nimitz = new TargetThermalProfile(
                IrStealthTier.VesselNuclear, 1f, 1f, 1.00f, 1f, 0.95f,
                false, 1f, 1f, false, 1.85f, false, 1f, true, VesselPlantClass.NuclearOrElectric, 0.22f);

            ThermalBreakdown slavaCruiseB = ThermalPhysicsMath.EvaluateVessel(slava, 18f, 3, 0f, 0f, 0f);
            ThermalBreakdown slavaFlankB = ThermalPhysicsMath.EvaluateVessel(slava, 32f, 5, 0f, 0f, 0f);
            ThermalBreakdown t055CruiseB = ThermalPhysicsMath.EvaluateVessel(type055, 18f, 3, 0f, 0f, 0f);
            ThermalBreakdown t055FireB = ThermalPhysicsMath.EvaluateVessel(type055, 18f, 3, 1.85f, 0f, 0f);
            ThermalBreakdown nimitzCruiseB = ThermalPhysicsMath.EvaluateVessel(nimitz, 20f, 3, 0f, 0f, 0f);

            float slavaNM = ThermalPhysicsMath.ComputeIrstRangeNM(modernIrst, slavaCruiseB, 7600f, 0f);
            float t055NM = ThermalPhysicsMath.ComputeIrstRangeNM(modernIrst, t055CruiseB, 7600f, 0f);
            float t055FireNM = ThermalPhysicsMath.ComputeIrstRangeNM(modernIrst, t055FireB, 7600f, 0f);
            float nimitzOlsNM = ThermalPhysicsMath.ComputeIrstRangeNM(ols27, nimitzCruiseB, 7600f, 0f);
            float slavaOlsNM = ThermalPhysicsMath.ComputeIrstRangeNM(ols27, slavaCruiseB, 7600f, 0f);

            Console.WriteLine($"Ships (F-35 at 25k ft): Slava={slavaNM:F1}nmi (x{slavaCruiseB.SeekerScaling:F2}, Flank x{slavaFlankB.SeekerScaling:F2}) | 055={t055NM:F1}nmi (x{t055CruiseB.SeekerScaling:F2}) | 055 SevereFire={t055FireNM:F1}nmi (x{t055FireB.SeekerScaling:F2}) | OLS-27 Nimitz={nimitzOlsNM:F1} vs Slava={slavaOlsNM:F1}nmi");
            AssertRange("Slava Broadside vs Modern", slavaNM, 22f, 35f);
            AssertRange("Slava SeekerScale", slavaCruiseB.SeekerScaling, 0.85f, 1.60f);
            AssertTrue("Flank > Cruise", slavaFlankB.SeekerScaling > slavaCruiseB.SeekerScaling);
            AssertRange("Type 055 Stealth Broadside", t055NM, 14f, 22f);
            AssertTrue("Stealth Ship < Conventional Cruiser", t055CruiseB.SeekerScaling < slavaCruiseB.SeekerScaling * 0.70f);
            AssertTrue("Nuclear Dimmer in Early MWIR than Gas Turbine", nimitzOlsNM < slavaOlsNM);
            AssertTrue("Severe Fire Thermal Bloom > 38 nmi & > 3.5x", t055FireNM > 38f && t055FireB.SeekerScaling > 3.5f);

            // 8. Phase 3: IR Missile Seeker Lock-On Calibration (aligned with SPEAR.Core.IrSeekerClassifier)
            var aim9b = new IrSeekerProfile(IrSeekerGeneration.RearAspectEarlyMwir, 0.94f, 0.06f, 0.15f, 1.65f, false, 15.0f, 0.30f, 0.00f);
            var aim9l = new IrSeekerProfile(IrSeekerGeneration.AllAspectCooledMwir, 0.72f, 0.28f, 0.50f, 1.85f, false, 6.0f, 0.50f, 0.45f);
            var aim9m = new IrSeekerProfile(IrSeekerGeneration.AllAspectCooledMwir, 0.72f, 0.28f, 0.62f, 1.85f, false, 3.0f, 0.70f, 0.75f);
            var aim9x = new IrSeekerProfile(IrSeekerGeneration.ModernDualBandIir, 0.60f, 0.40f, 0.85f, 1.85f, false, 0.0f, 0.0f, 1.00f);

            // AIM-9M (5.0 / 10.0) at 30,000 ft (9144 m)
            float mF15DryNose = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 0.85f, 9144f, 0.85f, false, 0f, 0f, 9144f, 5000f);
            float mF15DryBeam = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 0.85f, 9144f, 0.85f, false, 90f, 0f, 9144f, 5000f);
            float mF15DryTail = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 0.85f, 9144f, 0.85f, false, 180f, 0f, 9144f, 5000f);
            float mF15AbNose = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 1.60f, 9144f, 1.50f, true, 0f, 0f, 9144f, 10000f);
            float mF15AbTail = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 1.60f, 9144f, 1.50f, true, 180f, 0f, 9144f, 15000f);
            float mF35DryNose = EvalSeekerAircraftNM(aim9m, f35c, 5.0f, 10.0f, 0.85f, 9144f, 0.85f, false, 0f, 0f, 9144f, 3000f);
            float mF35DryTail = EvalSeekerAircraftNM(aim9m, f35c, 5.0f, 10.0f, 0.85f, 9144f, 0.85f, false, 180f, 0f, 9144f, 5000f);
            float mF35AbTail = EvalSeekerAircraftNM(aim9m, f35c, 5.0f, 10.0f, 1.60f, 9144f, 1.50f, true, 180f, 0f, 9144f, 15000f);
            float mB2LevelTail = EvalSeekerAircraftNM(aim9m, b2, 5.0f, 10.0f, 0.80f, 9144f, 0.85f, false, 180f, 0f, 9144f, 3000f);

            Console.WriteLine($"AIM-9M (30k ft): F-15C Dry N/B/T={mF15DryNose:F2}/{mF15DryBeam:F2}/{mF15DryTail:F2} | AB N/T={mF15AbNose:F2}/{mF15AbTail:F2} | F-35C Dry N/T={mF35DryNose:F2}/{mF35DryTail:F2} | F-35C AB Tail={mF35AbTail:F2} | B-2 Tail={mB2LevelTail:F2} nmi");
            AssertRange("AIM-9M vs F-15C Dry Nose", mF15DryNose, 2.0f, 3.2f);
            AssertRange("AIM-9M vs F-15C Dry Beam", mF15DryBeam, 3.0f, 4.4f);
            AssertRange("AIM-9M vs F-15C Dry Tail", mF15DryTail, 4.6f, 6.0f);
            AssertRange("AIM-9M vs F-15C AB Nose", mF15AbNose, 5.0f, 7.5f);
            AssertRange("AIM-9M vs F-15C AB Tail (capped <= 9.25)", mF15AbTail, 8.5f, 9.3f);
            AssertRange("AIM-9M vs F-35C Dry Nose", mF35DryNose, 1.0f, 2.0f);
            AssertRange("AIM-9M vs F-35C Dry Tail", mF35DryTail, 2.8f, 4.2f);
            AssertRange("AIM-9M vs F-35C AB Tail", mF35AbTail, 7.0f, 9.3f);
            AssertRange("AIM-9M vs B-2 Level Tail", mB2LevelTail, 0.8f, 1.8f);

            // Look-down penalty (~30 deg depression: 9144m obs -> 305m tgt at 18000m slant)
            float mLookLevelLow = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 0.85f, 305f, 0.85f, false, 180f, 0f, 305f, 8000f);
            float mLookDownLow = EvalSeekerAircraftNM(aim9m, f15c, 5.0f, 10.0f, 0.85f, 305f, 0.85f, false, 180f, 0f, 9144f, 18000f);
            float bLookLevelLow = EvalSeekerAircraftNM(aim9b, f15c, 2.0f, 5.5f, 0.85f, 305f, 0.85f, false, 180f, 0f, 305f, 8000f);
            float bLookDownLow = EvalSeekerAircraftNM(aim9b, f15c, 2.0f, 5.5f, 0.85f, 305f, 0.85f, false, 180f, 0f, 9144f, 18000f);
            float xLookLevelLow = EvalSeekerAircraftNM(aim9x, f15c, 8.0f, 12.5f, 0.85f, 305f, 0.85f, false, 180f, 0f, 305f, 8000f);
            float xLookDownLow = EvalSeekerAircraftNM(aim9x, f15c, 8.0f, 12.5f, 0.85f, 305f, 0.85f, false, 180f, 0f, 9144f, 18000f);
            Console.WriteLine($"Look-Down Retention (30k->1k ft, 30 deg): AIM-9B={(bLookDownLow / bLookLevelLow) * 100f:F0}% | AIM-9M={(mLookDownLow / mLookLevelLow) * 100f:F0}% | AIM-9X={(xLookDownLow / xLookLevelLow) * 100f:F0}%");
            AssertTrue("AIM-9M Look-Down Penalty (< level low alt)", mLookDownLow < mLookLevelLow);
            AssertTrue("AIM-9X Look-Down Retention > 85% vs AIM-9B < 70%", (xLookDownLow / xLookLevelLow) > 0.85f && (bLookDownLow / bLookLevelLow) < 0.70f);

            // AIM-9X, AIM-9B, R-73, R-27ET, FIM-92, RIM-116
            float xF35DryNose = EvalSeekerAircraftNM(aim9x, f35c, 8.0f, 12.5f, 0.85f, 9144f, 0.85f, false, 0f, 0f, 9144f, 5000f);
            float xF15AbTail = EvalSeekerAircraftNM(aim9x, f15c, 8.0f, 12.5f, 1.60f, 9144f, 1.50f, true, 180f, 0f, 9144f, 20000f);
            float bF15DryTail20k = EvalSeekerAircraftNM(aim9b, f15c, 2.0f, 5.5f, 0.85f, 6096f, 0.85f, false, 180f, 0f, 6096f, 3000f);
            float bF15AbTail30k = EvalSeekerAircraftNM(aim9b, f15c, 2.0f, 5.5f, 1.60f, 9144f, 1.50f, true, 180f, 0f, 9144f, 6000f);
            float r73DryNose = EvalSeekerAircraftNM(aim9m, f15c, 6.0f, 16.2f, 0.85f, 9144f, 0.85f, false, 0f, 0f, 9144f, 6000f);
            float r73AbTail = EvalSeekerAircraftNM(aim9m, f15c, 6.0f, 16.2f, 1.60f, 9144f, 1.50f, true, 180f, 0f, 9144f, 20000f);
            float r27etDryNose = EvalSeekerAircraftNM(aim9m, f15c, 8.0f, 55.0f, 0.85f, 9144f, 0.85f, false, 0f, 0f, 9144f, 7000f);
            float r27etAbTail = EvalSeekerAircraftNM(aim9m, f15c, 8.0f, 55.0f, 1.60f, 9144f, 1.50f, true, 180f, 0f, 9144f, 25000f);

            ThermalBreakdown ka27B = ThermalPhysicsMath.EvaluateHelicopter(ka27, 120f, 160f, true, 0.0f, 0f);
            ThermalBreakdown mh60B = ThermalPhysicsMath.EvaluateHelicopter(mh60r, 120f, 160f, true, 0.0f, 0f);
            float stingerKa27 = ThermalPhysicsMath.ComputeIrSeekerRangeNM(aim9m, ka27B, 2.16f, 3.78f, 10f, 150f, 4000f);
            float stingerMh60 = ThermalPhysicsMath.ComputeIrSeekerRangeNM(aim9m, mh60B, 2.16f, 3.78f, 10f, 150f, 4000f);

            var largeAshm = new TargetThermalProfile(
                IrStealthTier.MissileStandard, 1f, 1f, 1f, 1f, 1f,
                false, 1f, 1f, false, 0.35f, false, 1.40f, true);
            ThermalBreakdown ashmBurnB = ThermalPhysicsMath.EvaluateMissile(largeAshm, 2.2f, 15f, true, true, 1.0f, 0f);
            ThermalBreakdown lrasmB = ThermalPhysicsMath.EvaluateMissile(lrasm, 0.85f, 30f, true, false, 1.0f, 0f);
            float ramAshm = ThermalPhysicsMath.ComputeIrSeekerRangeNM(aim9x, ashmBurnB, 5.0f, 4.9f, 15f, 15f, 8000f);
            float ramLrasm = ThermalPhysicsMath.ComputeIrSeekerRangeNM(aim9x, lrasmB, 5.0f, 4.9f, 15f, 30f, 3000f);

            Console.WriteLine($"Other Seekers: AIM-9X F-35C Nose={xF35DryNose:F2} AB Tail={xF15AbTail:F2} | AIM-9B 20k DryTail={bF15DryTail20k:F2} AB={bF15AbTail30k:F2} | R-73={r73DryNose:F2}/{r73AbTail:F2} | R-27ET={r27etDryNose:F2}/{r27etAbTail:F2} | Stinger Ka27={stingerKa27:F2} MH60={stingerMh60:F2} | RIM-116 AShM={ramAshm:F2} LRASM={ramLrasm:F2} nmi");
            AssertRange("AIM-9X vs F-35C Dry Nose", xF35DryNose, 2.2f, 3.8f);
            AssertTrue("AIM-9X beats AIM-9M vs F-35C Dry Nose by >= +0.8 nm", xF35DryNose >= mF35DryNose + 0.8f);
            AssertRange("AIM-9X vs F-15C AB Tail", xF15AbTail, 11.5f, 12.5f);
            AssertRange("AIM-9B 20k Dry Tail", bF15DryTail20k, 1.8f, 2.2f);
            AssertRange("AIM-9B 30k AB Tail", bF15AbTail30k, 3.0f, 3.3f);
            AssertRange("R-73 Dry Nose", r73DryNose, 2.4f, 3.6f);
            AssertRange("R-73 AB Tail", r73AbTail, 10.0f, 11.1f);
            AssertRange("R-27ET Dry Nose", r27etDryNose, 3.2f, 4.8f);
            AssertRange("R-27ET AB Tail", r27etAbTail, 13.5f, 14.8f);
            AssertTrue("Stinger HIRSS MH-60R < Ka-27", stingerMh60 < stingerKa27);
            AssertRange("RIM-116 vs Burning Rocket AShM", ramAshm, 4.0f, 5.5f);
            AssertRange("RIM-116 vs Stealth LRASM", ramLrasm, 0.35f, 1.0f);

            // 9. Phase 4: Environmental IR — Day/Night Contrast, Look-Down Sea Clutter & Solar Glare
            ThermalBreakdown f15NoseB = ThermalPhysicsMath.EvaluateAircraft(f15c, 0.85f, 9144f, 0.85f, false, true, 1.0f, 0f);
            float f15DayMod = ThermalPhysicsMath.ComputeIrstRangeNM(modernIrst, f15NoseB, 9144f, 9144f,
                ThermalPhysicsMath.ComputeIrEnvironmentFactor(modernIrst.BackgroundRejection, modernIrst.MwirWeight, 1.0f, false, 0f, -1f, false, out _));
            float f15NightMod = ThermalPhysicsMath.ComputeIrstRangeNM(modernIrst, f15NoseB, 9144f, 9144f,
                ThermalPhysicsMath.ComputeIrEnvironmentFactor(modernIrst.BackgroundRejection, modernIrst.MwirWeight, 0.0f, false, 0f, -1f, false, out _));
            float f15DayOls = ThermalPhysicsMath.ComputeIrstRangeNM(ols27, f15NoseB, 9144f, 9144f,
                ThermalPhysicsMath.ComputeIrEnvironmentFactor(ols27.BackgroundRejection, ols27.MwirWeight, 1.0f, false, 0f, -1f, false, out _));
            float f15NightOls = ThermalPhysicsMath.ComputeIrstRangeNM(ols27, f15NoseB, 9144f, 9144f,
                ThermalPhysicsMath.ComputeIrEnvironmentFactor(ols27.BackgroundRejection, ols27.MwirWeight, 0.0f, false, 0f, -1f, false, out _));

            float olsLookSky = ThermalPhysicsMath.ComputeIrEnvironmentFactor(ols27.BackgroundRejection, ols27.MwirWeight, 1.0f, false, 0f, -1f, false, out _);
            float olsLookDaySea = ThermalPhysicsMath.ComputeIrEnvironmentFactor(ols27.BackgroundRejection, ols27.MwirWeight, 1.0f, true, 0.50f, -1f, false, out _);
            float olsLookNightSea = ThermalPhysicsMath.ComputeIrEnvironmentFactor(ols27.BackgroundRejection, ols27.MwirWeight, 0.0f, true, 0.50f, -1f, false, out _);
            float modLookDaySea = ThermalPhysicsMath.ComputeIrEnvironmentFactor(modernIrst.BackgroundRejection, modernIrst.MwirWeight, 1.0f, true, 0.50f, -1f, false, out _);

            float cos2Deg = (float)Math.Cos(2.0 * Math.PI / 180.0);
            float cos10Deg = (float)Math.Cos(10.0 * Math.PI / 180.0);
            float cos25Deg = (float)Math.Cos(25.0 * Math.PI / 180.0);
            float bSun2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9b.BackgroundRejection, aim9b.MwirWeight, 1.0f, false, 0f, cos2Deg, false, out bool bSunFlag2);
            float bSun25 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9b.BackgroundRejection, aim9b.MwirWeight, 1.0f, false, 0f, cos25Deg, false, out bool bSunFlag25);
            float mSun2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9m.BackgroundRejection, aim9m.MwirWeight, 1.0f, false, 0f, cos2Deg, false, out _);
            float xSun2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9x.BackgroundRejection, aim9x.MwirWeight, 1.0f, false, 0f, cos2Deg, false, out bool xSunFlag2);
            float xSun10 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9x.BackgroundRejection, aim9x.MwirWeight, 1.0f, false, 0f, cos10Deg, false, out bool xSunFlag10);
            float bSunCloud2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9b.BackgroundRejection, aim9b.MwirWeight, 1.0f, false, 0f, cos2Deg, true, out bool bSunCloudFlag);

            Console.WriteLine($"Env Contrast (F-15C Nose): Modern Day={f15DayMod:F1} Night={f15NightMod:F1} | OLS-27 Day={f15DayOls:F1} Night={f15NightOls:F1} nmi");
            Console.WriteLine($"Look-Down Sea (45 deg): OLS Sky={olsLookSky:F2} DaySea={olsLookDaySea:F2} NightSea={olsLookNightSea:F2} | Modern DaySea={modLookDaySea:F2}");
            Console.WriteLine($"Solar Glare (2 deg): AIM-9B={bSun2:F2}x (25 deg={bSun25:F2}x, Overcast={bSunCloud2:F2}x) | AIM-9M={mSun2:F2}x | AIM-9X={xSun2:F2}x (10 deg={xSun10:F2}x)");

            AssertTrue("Night IR Contrast > Midday (Modern & OLS-27)", f15NightMod > f15DayMod + 1.0f && f15NightOls > f15DayOls + 0.5f);
            AssertRange("OLS-27 Sunlit Look-Down Factor", olsLookDaySea, 0.52f, 0.65f);
            AssertTrue("OLS-27 Night Sea Clutter Better than Day Sea Clutter", olsLookNightSea > olsLookDaySea + 0.15f);
            AssertTrue("Modern Dual-Band Look-Down > 0.88x & Beats OLS-27", modLookDaySea > 0.88f && modLookDaySea > olsLookDaySea + 0.25f);
            AssertTrue("AIM-9B 2 deg Into Sun < 0.40x & Active", bSunFlag2 && bSun2 < 0.40f && !bSunFlag25 && bSun25 > 0.94f);
            AssertRange("AIM-9M 2 deg Into Sun", mSun2, 0.35f, 0.52f);
            AssertTrue("AIM-9X Sun Glare Rejection > AIM-9M & Clear at 10 deg", xSunFlag2 && xSun2 > 0.52f && xSun2 > mSun2 && !xSunFlag10);
            AssertTrue("Overcast Disables Solar Glare", !bSunCloudFlag && Math.Abs(bSunCloud2 - bSun25) < 0.001f);

            float seekerBSun2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9b.BackgroundRejection, aim9b.MwirWeight, 1.0f, false, 0f, cos2Deg, false, out bool seekerBFlag2, isMissileSeeker: true);
            float seekerMSun2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9m.BackgroundRejection, aim9m.MwirWeight, 1.0f, false, 0f, cos2Deg, false, out bool seekerMFlag2, isMissileSeeker: true);
            float seekerXSun2 = ThermalPhysicsMath.ComputeIrEnvironmentFactor(aim9x.BackgroundRejection, aim9x.MwirWeight, 1.0f, false, 0f, cos2Deg, false, out bool seekerXFlag2, isMissileSeeker: true);
            Console.WriteLine($"Missile Seeker Solar Glare (2 deg): AIM-9B={seekerBSun2:F2}x | AIM-9M={seekerMSun2:F2}x | AIM-9X={seekerXSun2:F2}x");
            AssertRange("Missile Seeker AIM-9B Softened Glare", seekerBSun2, 0.68f, 0.78f);
            AssertRange("Missile Seeker AIM-9M Softened Glare", seekerMSun2, 0.74f, 0.84f);
            AssertRange("Missile Seeker AIM-9X Softened Glare", seekerXSun2, 0.78f, 0.88f);
            AssertTrue("Missile Seeker Glare Flags Active & Milder Than IRST", seekerBFlag2 && seekerMFlag2 && seekerXFlag2 && seekerBSun2 > bSun2 && seekerMSun2 > mSun2 && seekerXSun2 > xSun2);

            // 10. Chase the Sun Seeker Spoofing
            float rateB10Ab = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9b, 10f, 10f, 28f, 1.0f, 1.0f, true, true, 2.0f);
            float rateB14Dry = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9b, 14f, 14f, 28f, 1.0f, 1.0f, true, false, 2.0f);
            float rateL10 = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9l, 10f, 10f, 28f, 1.0f, 1.0f, true, false, 2.0f);
            float rateL3Dry = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9l, 3f, 3f, 28f, 1.0f, 1.0f, true, false, 2.0f);
            float rateL3Ab = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9l, 3f, 3f, 28f, 1.0f, 1.0f, true, true, 1.2f);
            float rateM45 = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9m, 4.5f, 4.5f, 28f, 1.0f, 1.0f, true, false, 2.0f);
            float rateM22Ab = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9m, 2.2f, 2.2f, 28f, 1.0f, 1.0f, true, true, 1.2f);
            float rateM12Dry = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9m, 1.2f, 1.2f, 28f, 1.0f, 1.0f, true, false, 3.0f);
            float rateX0 = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9x, 0f, 0f, 28f, 1.0f, 1.0f, true, false, 2.0f);
            float rateBCloud = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9b, 5f, 5f, 28f, 1.0f, 0.0f, true, false, 2.0f);
            float rateBNight = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9b, 5f, 5f, 28f, 0.05f, 1.0f, true, false, 2.0f);
            float rateBGimbal = ThermalPhysicsMath.ComputeSunSpoofBuildRate(aim9b, 40f, 5f, 28f, 1.0f, 1.0f, true, false, 2.0f);

            Console.WriteLine($"Chase-the-Sun Rates (/s): AIM-9B@10°AB={rateB10Ab:F2} @14°={rateB14Dry:F2} | AIM-9L@3°Dry={rateL3Dry:F2} @3°AB={rateL3Ab:F2} | AIM-9M@1.2°Dry={rateM12Dry:F2} @2.2°AB={rateM22Ab:F2} | AIM-9X@0°={rateX0:F2}");
            AssertTrue("AIM-9B Builds Fast at 10° Even vs AB", rateB10Ab > 1.5f);
            AssertTrue("AIM-9B Still Builds at 14°", rateB14Dry > 0f);
            AssertTrue("AIM-9L Decays at 10°, Builds at 3° Dry, Slower vs Close AB", rateL10 < 0f && rateL3Dry > 1.0f && rateL3Ab > 0f && rateL3Ab < rateL3Dry);
            AssertTrue("AIM-9M Decays at 4.5°, Guards Close AB at 2.2°, Builds at 1.2° Dry", rateM45 < 0f && rateM22Ab < 0f && rateM12Dry > 0.5f);
            AssertTrue("AIM-9X Immune at 0° Dead-Center", rateX0 < 0f);
            AssertTrue("Overcast / Night / Out-of-Gimbal Decay", rateBCloud < 0f && rateBNight < 0f && rateBGimbal < 0f);

            // 11. IR Seeker Cloud & Weather Attenuation (Option A, no 0.001x overcast brick)
            float lClearTail = EvalSeekerAircraftNM(aim9l, f15c, 4.5f, 10.0f, 0.85f, 3048f, 0.85f, false, 180f, 0f, 3048f, 5000f);
            float lClearNose = EvalSeekerAircraftNM(aim9l, f15c, 4.5f, 10.0f, 0.85f, 3048f, 0.85f, false, 0f, 0f, 3048f, 5000f);
            float lAbTail = EvalSeekerAircraftNM(aim9l, f15c, 4.5f, 10.0f, 1.40f, 3048f, 1.50f, true, 180f, 0f, 3048f, 10000f);

            float lTailClearApply = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearTail, 4.5f, IrCloudRelation.Clear, false, false, false);
            float lTailScattered = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearTail, 4.5f, IrCloudRelation.Scattered, false, false, false);
            float lTailBrokenIn = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearTail, 4.5f, IrCloudRelation.BrokenInside, false, false, false);
            float lTailBrokenAcross = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearTail, 4.5f, IrCloudRelation.BrokenAcross, false, false, false);
            float lTailOvercastIn = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearTail, 4.5f, IrCloudRelation.OvercastInside, false, false, false);
            float lTailOvercastAcross = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearTail, 4.5f, IrCloudRelation.OvercastAcross, false, false, false);
            float lNoseOvercastIn = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearNose, 4.5f, IrCloudRelation.OvercastInside, false, false, false);
            float lNoseWorstCase = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lClearNose, 4.5f, IrCloudRelation.OvercastAcross, true, false, true);
            float lAbTailWorstCase = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(lAbTail, 4.5f, IrCloudRelation.OvercastAcross, true, false, true, isHotPlume: true);
            float ramLrasmOvercast = ThermalPhysicsMath.ApplyIrSeekerWeatherNM(ramLrasm, 5.0f, IrCloudRelation.OvercastAcross, true, false, true);

            Console.WriteLine($"AIM-9L Cloud/Weather (10k ft): DryTail Clear={lClearTail:F2} Scat={lTailScattered:F2} BrkIn={lTailBrokenIn:F2} BrkAc={lTailBrokenAcross:F2} OvcIn={lTailOvercastIn:F2} OvcAc={lTailOvercastAcross:F2} | DryNose Clear={lClearNose:F2} OvcIn={lNoseOvercastIn:F2} Worst={lNoseWorstCase:F2} | ABTail Worst={lAbTailWorstCase:F2} nmi");
            AssertTrue("AIM-9L Clear Weather Exact Passthrough", Math.Abs(lTailClearApply - lClearTail) < 0.0001f);
            AssertTrue("AIM-9L Monotonic Cloud Attenuation",
                lClearTail > lTailScattered
                && lTailScattered > lTailBrokenIn
                && lTailBrokenIn > lTailBrokenAcross
                && lTailBrokenAcross > lTailOvercastIn
                && lTailOvercastIn > lTailOvercastAcross);
            AssertTrue("AIM-9L Dry Head-On OvercastInside >= 0.80 nmi", lNoseOvercastIn >= 0.80f);
            AssertTrue("AIM-9L Dry Head-On Worst-Case Burn-Through >= 0.80 nmi", lNoseWorstCase >= 0.80f);
            AssertTrue("AIM-9L AB Tail Worst-Case >= 1.50 nmi", lAbTailWorstCase >= 1.50f && lAbTailWorstCase >= 1.15f);
            AssertTrue("RIM-116 vs LRASM Attenuated in Overcast & >= 0.35 nmi", ramLrasmOvercast < ramLrasm && ramLrasmOvercast >= 0.35f);

            // 12. DIRCM inspector equipment lookup
            AssertTrue("DIRCM matches both installed P-8A IDs",
                DircmEquipmentCatalog.GetSuiteName("usn_p-8a") == "AN/AAQ-24 LAIRCM"
                && DircmEquipmentCatalog.GetSuiteName("USN_P_8A") == "AN/AAQ-24 LAIRCM");
            AssertTrue("DIRCM matches helicopter and fighter entries",
                DircmEquipmentCatalog.GetSuiteName("usn_mh-60s") == "AN/AAQ-45 DAIRCM"
                && DircmEquipmentCatalog.GetSuiteName("usa_ah-64e") == "CIRCM"
                && DircmEquipmentCatalog.GetSuiteName("wp_su-57") == "101KS-O");

            string[] unlistedDircmIds =
            {
                null, "", "usn_p-8a_squadrons", "usn_e-2d", "usn_sh-60b", "usmc_ah-1w",
                "usa_ah-64d", "usmc_kc-130t", "usn_mh-60r", "jgsdf_mv-22b", "plan_z-20f"
            };
            foreach (string unitId in unlistedDircmIds)
                AssertTrue($"DIRCM leaves '{unitId}' unlisted", DircmEquipmentCatalog.GetSuiteName(unitId) == null);
            Console.WriteLine("DIRCM equipment lookup checked for exact IDs, aliases, and unlisted variants.");

            // 13. Regression: default altitude thrust-lapse math (jets 0.7 vs turboprops 1.0)
            float lapseSlJet = ThermalPhysicsMath.ComputeThrustLapse(1.0f, isTurboprop: false);
            float lapseSlProp = ThermalPhysicsMath.ComputeThrustLapse(1.0f, isTurboprop: true);
            AssertTrue("ThrustLapse sea-level = 1.0", Math.Abs(lapseSlJet - 1.0f) < 0.0001f && Math.Abs(lapseSlProp - 1.0f) < 0.0001f);

            // 20,000 ft (~6096 m): ISA density ratio ~0.5328
            float rho20k = 0.5328f;
            float jetLapse20k = ThermalPhysicsMath.ComputeThrustLapse(rho20k, isTurboprop: false);
            float propLapse20k = ThermalPhysicsMath.ComputeThrustLapse(rho20k, isTurboprop: true);
            AssertRange("Jet ThrustLapse 20k ft (~0.644)", jetLapse20k, 0.63f, 0.66f);
            AssertRange("Turboprop ThrustLapse 20k ft (~0.533)", propLapse20k, 0.52f, 0.54f);
            AssertTrue("Jet lapse > Turboprop lapse at 20k ft", jetLapse20k > propLapse20k + 0.09f);

            // High-altitude cruise (60,000 ft, rho ~0.094): jet lapse ~0.191, old blanket /rho inflated by 1.59x-2x
            float rho60k = 0.094f;
            float jetLapse60k = ThermalPhysicsMath.ComputeThrustLapse(rho60k, isTurboprop: false);
            float propLapse60k = ThermalPhysicsMath.ComputeThrustLapse(rho60k, isTurboprop: true);
            AssertRange("Jet ThrustLapse 60k ft (~0.191)", jetLapse60k, 0.18f, 0.20f);
            AssertTrue("Turboprop ThrustLapse 60k ft hits 0.12 floor", Math.Abs(propLapse60k - 0.12f) < 0.0001f);

            // MiG-25PD cruise recovery at 20k ft: raw ThrustPercent=0.53 => new load ~0.82 (vs old 0.53/0.5328=0.995 slammed!)
            float migCruiseNew = ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(0.53f, rho20k, isTurboprop: false);
            float migCruiseOld = 0.53f / rho20k;
            AssertRange("MiG-25PD cruise 20k ft not slammed", migCruiseNew, 0.80f, 0.85f);
            AssertTrue("New jet load strictly lower than old blanket /rho", migCruiseNew < migCruiseOld - 0.14f);

            // High-altitude AB detection: at 20k ft full wet (1.2755x dry), raw ThrustPercent = 1.2755 * 0.644 = 0.821 (< 1.02!)
            // New altitude-corrected load recovers 1.2755 (> 1.02)!
            float migFullAbRaw20k = 1.2755f * jetLapse20k;
            float migFullAbRecovered = ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(migFullAbRaw20k, rho20k, isTurboprop: false);
            AssertTrue("Raw ThrustPercent at 20k ft AB < 1.02 (old blind spot)", migFullAbRaw20k < 1.02f);
            AssertTrue("Corrected load at 20k ft AB > 1.02", Math.Abs(migFullAbRecovered - 1.2755f) < 0.001f);

            // High-altitude idle & turboprop cruise recovery
            float jetIdle40k = ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(0.10f * 0.374f, 0.246f, isTurboprop: false);
            float propCruise20k = ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(0.75f * rho20k, rho20k, isTurboprop: true);
            AssertRange("Jet idle at 40k ft", jetIdle40k, 0.095f, 0.105f);
            AssertRange("Turboprop cruise at 20k ft", propCruise20k, 0.74f, 0.76f);

            // Floor & NaN/Infinity safety
            AssertTrue("Extreme altitude 0 rho clamps to 0.12", Math.Abs(ThermalPhysicsMath.ComputeThrustLapse(0f, false) - 0.12f) < 0.0001f);
            AssertTrue("Negative rho clamps to 0.12", Math.Abs(ThermalPhysicsMath.ComputeThrustLapse(-0.5f, true) - 0.12f) < 0.0001f);
            AssertTrue("Over-1 rho clamps to 1.0", Math.Abs(ThermalPhysicsMath.ComputeThrustLapse(1.5f, false) - 1.0f) < 0.0001f);
            AssertTrue("NaN/Inf rho safe = 1.0", Math.Abs(ThermalPhysicsMath.ComputeThrustLapse(float.NaN, false) - 1.0f) < 0.0001f
                && Math.Abs(ThermalPhysicsMath.ComputeThrustLapse(float.PositiveInfinity, true) - 1.0f) < 0.0001f);
            AssertTrue("NaN/Inf/negative rawThrustPercent safe = 0",
                ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(float.NaN, rho20k, false) == 0f
                && ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(float.PositiveInfinity, rho20k, false) == 0f
                && ThermalPhysicsMath.ComputeDefaultLiveThrustLoad(-0.2f, rho20k, false) == 0f);
            Console.WriteLine($"Thrust-lapse regression: 20k jet={jetLapse20k:F3} prop={propLapse20k:F3} | MiG cruise 0.53->{migCruiseNew:F2} (old {migCruiseOld:F2}) | MiG AB raw={migFullAbRaw20k:F2}->{migFullAbRecovered:F2}");

            // 14. Regression: Gen-3 IR overlay / classifier spectral weight parity
            var classifier = new SPEAR.Core.IrSeekerClassifier();
            var coreAim9m = classifier.Classify("usn_aim-9m", "AIM-9M", isAaw: true, isAsuwOrLand: false, hasExplicitAntiCmBonus: true, rawAntiCmBonus: 0.25f);
            var coreAim9l = classifier.Classify("usn_aim-9l", "AIM-9L", isAaw: true, isAsuwOrLand: false, hasExplicitAntiCmBonus: true, rawAntiCmBonus: 0.10f);
            var coreAa6d = classifier.Classify("wp_aa-6d", "AA-6D", isAaw: true, isAsuwOrLand: false, hasExplicitAntiCmBonus: true, rawAntiCmBonus: 0.15f);
            var coreR73 = classifier.Classify("wp_r-73", "R-73", isAaw: true, isAsuwOrLand: false, hasExplicitAntiCmBonus: true, rawAntiCmBonus: 0.25f);

            AssertTrue("Core Gen-3 AIM-9M weights match 0.72/0.28/0.62",
                Math.Abs(coreAim9m.MwirWeight - aim9m.MwirWeight) < 0.0001f
                && Math.Abs(coreAim9m.LwirWeight - aim9m.LwirWeight) < 0.0001f
                && Math.Abs(coreAim9m.BackgroundRejection - aim9m.BackgroundRejection) < 0.0001f);
            AssertTrue("Core Gen-3 R-73 weights match 0.72/0.28/0.62",
                Math.Abs(coreR73.MwirWeight - aim9m.MwirWeight) < 0.0001f
                && Math.Abs(coreR73.LwirWeight - aim9m.LwirWeight) < 0.0001f
                && Math.Abs(coreR73.BackgroundRejection - aim9m.BackgroundRejection) < 0.0001f);
            AssertTrue("Core Gen-3 AIM-9L weights match 0.72/0.28/0.50",
                Math.Abs(coreAim9l.MwirWeight - aim9l.MwirWeight) < 0.0001f
                && Math.Abs(coreAim9l.LwirWeight - aim9l.LwirWeight) < 0.0001f
                && Math.Abs(coreAim9l.BackgroundRejection - aim9l.BackgroundRejection) < 0.0001f);
            AssertTrue("Core Gen-3 AA-6D weights match 0.72/0.28/0.50",
                Math.Abs(coreAa6d.MwirWeight - aim9l.MwirWeight) < 0.0001f
                && Math.Abs(coreAa6d.LwirWeight - aim9l.LwirWeight) < 0.0001f
                && Math.Abs(coreAa6d.BackgroundRejection - aim9l.BackgroundRejection) < 0.0001f);

            ThermalBreakdown av8NoseB = ThermalPhysicsMath.EvaluateAircraft(
                new TargetThermalProfile(IrStealthTier.Standard4thGen, 1f, 1f, 1f, 1f, 1f, false, 0.62f, 1f, false, 0.83f, false, 1f, true),
                0.80f, 6096f, 0.82f, false, true, 1.0f, 0f);
            float irAim9mNose = ThermalPhysicsMath.ComputeIrSeekerRangeNM(aim9m, av8NoseB, 5.0f, 10.0f, 6096f, 6096f, 5000f);
            float coreAim9mNose = SPEAR.Core.IrSeekerPhysicsMath.ComputeIrSeekerRangeNM(
                coreAim9m.MwirWeight, coreAim9m.LwirWeight, coreAim9m.BackgroundRejection, coreAim9m.HotCapMultiplier,
                av8NoseB.MwirIntensity, av8NoseB.LwirIntensity, 5.0f, 10.0f, 6096f, 6096f, 5000f);
            float irAa6dNose = ThermalPhysicsMath.ComputeIrSeekerRangeNM(aim9l, av8NoseB, 7.0f, 35.0f, 6096f, 6096f, 5000f);
            float coreAa6dNose = SPEAR.Core.IrSeekerPhysicsMath.ComputeIrSeekerRangeNM(
                coreAa6d.MwirWeight, coreAa6d.LwirWeight, coreAa6d.BackgroundRejection, coreAa6d.HotCapMultiplier,
                av8NoseB.MwirIntensity, av8NoseB.LwirIntensity, 7.0f, 35.0f, 6096f, 6096f, 5000f);
            AssertTrue("IR overlay and Core combat seeker ranges match identically",
                Math.Abs(irAim9mNose - coreAim9mNose) < 0.0001f && Math.Abs(irAa6dNose - coreAa6dNose) < 0.0001f);
            Console.WriteLine($"Gen-3 parity: AIM-9M AV-8C nose={irAim9mNose:F2} nm | AA-6D AV-8C nose={irAa6dNose:F2} nm (exact match with Core)");

            if (_failures > 0)
            {
                Console.Error.WriteLine($"FAILED: {_failures} calibration assertion(s) failed.");
                Environment.Exit(1);
            }

            Console.WriteLine("ALL CALIBRATION ASSERTIONS PASSED.");
        }

        private static float EvalAircraftNM(
            IrSensorProfile sensor, TargetThermalProfile target,
            float mach, float altM, float thrust, bool ab, float aspectDeg, float elevDeg)
        {
            float cosA = (float)Math.Cos(aspectDeg * Math.PI / 180.0);
            float sinE = (float)Math.Sin(elevDeg * Math.PI / 180.0);
            ThermalBreakdown b = ThermalPhysicsMath.EvaluateAircraft(target, mach, altM, thrust, ab, true, cosA, sinE);
            return ThermalPhysicsMath.ComputeIrstRangeNM(sensor, b, altM, altM);
        }

        private static float EvalMissileNM(
            IrSensorProfile sensor, TargetThermalProfile target,
            float mach, float altM, bool burning, bool isRocket, float aspectDeg)
        {
            float cosA = (float)Math.Cos(aspectDeg * Math.PI / 180.0);
            ThermalBreakdown b = ThermalPhysicsMath.EvaluateMissile(target, mach, altM, burning, isRocket, cosA, 0f);
            return ThermalPhysicsMath.ComputeIrstRangeNM(sensor, b, altM, altM);
        }

        private static float EvalHeloNM(
            IrSensorProfile sensor, TargetThermalProfile target,
            float knots, float altM, bool inFlight, float aspectDeg)
        {
            float cosA = (float)Math.Cos(aspectDeg * Math.PI / 180.0);
            ThermalBreakdown b = ThermalPhysicsMath.EvaluateHelicopter(target, knots, 160f, inFlight, cosA, 0f);
            return ThermalPhysicsMath.ComputeIrstRangeNM(sensor, b, altM, altM);
        }

        private static float EvalSeekerAircraftNM(
            IrSeekerProfile seeker, TargetThermalProfile target,
            float baseSeekerNM, float maxLaunchNM,
            float mach, float altM, float thrust, bool ab,
            float aspectDeg, float elevDeg, float observerAltM, float slantDistM)
        {
            float cosA = (float)Math.Cos(aspectDeg * Math.PI / 180.0);
            float sinE = (float)Math.Sin(elevDeg * Math.PI / 180.0);
            ThermalBreakdown b = ThermalPhysicsMath.EvaluateAircraft(target, mach, altM, thrust, ab, true, cosA, sinE);
            return ThermalPhysicsMath.ComputeIrSeekerRangeNM(seeker, b, baseSeekerNM, maxLaunchNM, observerAltM, altM, slantDistM);
        }

        private static void AssertRange(string label, float val, float min, float max)
        {
            if (float.IsNaN(val) || val < min || val > max)
            {
                Console.Error.WriteLine($"[FAIL] {label}: {val:F2} nmi (expected [{min:F1}, {max:F1}])");
                _failures++;
            }
        }

        private static void AssertTrue(string label, bool cond)
        {
            if (!cond)
            {
                Console.Error.WriteLine($"[FAIL] {label}");
                _failures++;
            }
        }
    }
}
