using System;
using System.IO;
using System.Reflection;
using SPEAR.Core;

namespace SPEAR.Radar.Tests
{
    internal static class Program
    {
        private static int _passed;

        private static void Assert(bool cond, string msg)
        {
            if (!cond)
                throw new Exception("ASSERT FAILED: " + msg);
            _passed++;
        }

        private static int Main()
        {
            RadarProfileCatalog catalog = LoadEmbeddedCatalog();
            TestCatalogIntegrity(catalog);
            TestAirClutterAndDopplerNotch(catalog);
            TestMultipathAndWaveShadow(catalog);
            TestSurfaceAndPeriscopeSeaClutter(catalog);
            TestWeatherAttenuationAndRainClutter(catalog);
            TestPowerSumCombiner();
            TestFcrCoastHysteresis();
            TestExternalProfileParser(catalog);
            TestAntennaCatalogTopologies(catalog);
            TestPlanarArrayScanLoss(catalog);
            TestElevationEnvelopeAndZenith();
            TestAntennaWeatherOrdering();
            TestScanCadenceAndConfirm();
            TestAntennaExternalOverrides(catalog);
            TestTrackUncertaintyAnd2DAltitude();
            TestWorkshopCatalogAndHeuristics(catalog);
            TestPassiveChaffClutterAndShadowing();
            TestDopplerNotchFeasibility(catalog);
            TestNaNAndZeroGc();

            Console.WriteLine($"SPEAR.Radar.Tests: ALL {_passed} checks passed.");
            return 0;
        }

        private static RadarProfileCatalog LoadEmbeddedCatalog()
        {
            var catalog = new RadarProfileCatalog();
            var asm = Assembly.GetExecutingAssembly();
            using Stream? stream = asm.GetManifestResourceStream("SPEAR.Radar.Data.01_Radar_Profiles.csv");
            Assert(stream != null, "Embedded 01_Radar_Profiles.csv must exist");
            using var reader = new StreamReader(stream!);
            int count = catalog.LoadCsv(reader);
            Assert(count >= 900, $"Expected >= 900 radar profiles, got {count}");
            return catalog;
        }

        private static void TestCatalogIntegrity(RadarProfileCatalog catalog)
        {
            var spy1a = catalog.Classify("SPY-1A", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.7f, 463f, false);
            Assert(spy1a.Antenna == RadarAntennaKind.Pesa && spy1a.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"SPY-1A should be Pesa/EarlyPulseDoppler, got {spy1a.ToShortBadge()}");

            var spg62 = catalog.Classify("SPG-62", RfBand.X, 0.03f, true, false, true, false, 0f, 1f, 1.0f, 203f, false);
            Assert(spg62.IsSlavedIlluminator, "SPG-62 must be marked IsSlavedIlluminator");

            var zaslon = catalog.Classify("Zaslon", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 2.0f, 200f, true);
            Assert(zaslon.Antenna == RadarAntennaKind.Pesa && zaslon.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"Zaslon should be Pesa/EarlyPulseDoppler, got {zaslon.ToShortBadge()}");

            // Pass 3 real-world hardware audits: never confuse EW ECCM tier or omitted LookDownMultiplier=1.0 with PESA/PD.
            var n019 = catalog.Classify("N019K", RfBand.X, 0.03f, false, true, true, false, 0f, 0.65f, 3.5f, 100f, true);
            Assert(n019.Antenna == RadarAntennaKind.Mechanical3D && n019.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"N019K (MiG-29 twisted Cassegrain) must be Mechanical3D/EarlyPulseDoppler, got {n019.ToShortBadge()}");

            var sps39 = catalog.Classify("SPS-39", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2f, 290f, false);
            Assert(sps39.Antenna == RadarAntennaKind.Mechanical3D && sps39.SignalClass == RadarSignalClass.Mti,
                $"SPS-39 (1960s 3D frescan) must be Mechanical3D/Mti, got {sps39.ToShortBadge()}");

            var topPlate = catalog.Classify("Top_Plate", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2f, 300f, false);
            Assert(topPlate.Antenna == RadarAntennaKind.Mechanical3D && topPlate.SignalClass == RadarSignalClass.Mti,
                $"Top_Plate must be Mechanical3D/Mti, got {topPlate.ToShortBadge()}");

            var topSail = catalog.Classify("Top_Sail", RfBand.L, 0.23f, false, false, true, false, 0f, 1f, 2f, 500f, false);
            Assert(topSail.Antenna == RadarAntennaKind.Mechanical3D && topSail.SignalClass == RadarSignalClass.Mti,
                $"Top_Sail must be Mechanical3D/Mti, got {topSail.ToShortBadge()}");

            var bigBird = catalog.Classify("Big_Bird", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2f, 300f, false);
            Assert(bigBird.Antenna == RadarAntennaKind.Pesa && bigBird.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"Big_Bird must be Pesa/EarlyPulseDoppler, got {bigBird.ToShortBadge()}");

            var cyrano4 = catalog.Classify("Cyrano_IV-2", RfBand.X, 0.03f, false, true, true, false, 0f, 0.15f, 3.5f, 60f, true);
            Assert(cyrano4.Antenna == RadarAntennaKind.Mechanical3D && cyrano4.SignalClass == RadarSignalClass.Mti,
                $"Cyrano_IV-2 must be Mechanical3D/Mti, got {cyrano4.ToShortBadge()}");

            var herakles = catalog.Classify("Herakles", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2f, 250f, false);
            Assert(herakles.Antenna == RadarAntennaKind.Pesa && herakles.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"Herakles (FREMM) must be Pesa/ModernDigitalPd, got {herakles.ToShortBadge()}");

            var spy3 = catalog.Classify("SPY-3", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1.5f, 300f, false);
            Assert(spy3.Antenna == RadarAntennaKind.Aesa && spy3.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"SPY-3 must be Aesa/ModernDigitalPd, got {spy3.ToShortBadge()}");

            var unlistedLegacyShip = catalog.Classify("Unlisted_1965_AirSearch", RfBand.Uhf, 0.70f, false, false, true, false, 0f, 1.0f, 10f, 250f, false);
            Assert(unlistedLegacyShip.Antenna == RadarAntennaKind.Mechanical2D && unlistedLegacyShip.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"Unlisted legacy ship radar with omitted LookDownMultiplier=1.0 must stay Mechanical2D/NonCoherentPulse, got {unlistedLegacyShip.ToShortBadge()}");

            // Pass 4 catalog integrity: historical radar classes & zero non-radar impostors.
            var saphir23 = catalog.Classify("Saphir-23MLA-2", RfBand.X, 0.03f, false, true, true, false, 0f, 0.30f, 3f, 80f, true);
            Assert(saphir23.Antenna == RadarAntennaKind.Mechanical3D && saphir23.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"Saphir-23MLA-2 must be Mechanical3D/EarlyPulseDoppler, got {saphir23.ToShortBadge()}");

            var saphir25 = catalog.Classify("Saphir-25", RfBand.X, 0.03f, false, true, true, false, 0f, 0.40f, 3f, 90f, true);
            Assert(saphir25.Antenna == RadarAntennaKind.Mechanical3D && saphir25.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"Saphir-25 must be Mechanical3D/EarlyPulseDoppler, got {saphir25.ToShortBadge()}");

            var awg11 = catalog.Classify("AN/AWG-11", RfBand.X, 0.03f, false, true, true, false, 0f, 0.70f, 3f, 120f, true);
            Assert(awg11.Antenna == RadarAntennaKind.Mechanical3D && awg11.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"AN/AWG-11 must be Mechanical3D/EarlyPulseDoppler, got {awg11.ToShortBadge()}");

            var blueFox = catalog.Classify("Blue_Fox", RfBand.X, 0.03f, false, true, true, false, 0f, 0.05f, 3f, 60f, true);
            Assert(blueFox.Antenna == RadarAntennaKind.Mechanical3D && blueFox.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"Blue_Fox must be Mechanical3D/NonCoherentPulse, got {blueFox.ToShortBadge()}");

            var apq109 = catalog.Classify("AN/APQ-109", RfBand.X, 0.03f, false, true, true, false, 0f, 0.05f, 3f, 60f, true);
            Assert(apq109.Antenna == RadarAntennaKind.Mechanical3D && apq109.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"AN/APQ-109 must be Mechanical3D/NonCoherentPulse, got {apq109.ToShortBadge()}");

            var weatherRadar = catalog.Classify("Weather_Radar", RfBand.X, 0.03f, false, true, false, false, 0f, 1.0f, 5f, 100f, true);
            Assert(weatherRadar.Antenna == RadarAntennaKind.Mechanical3D && weatherRadar.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"Weather_Radar must be Mechanical3D/NonCoherentPulse, got {weatherRadar.ToShortBadge()}");

            var type967 = catalog.Classify("Type967_968", RfBand.S, 0.10f, false, false, true, false, 0f, 1.0f, 2f, 100f, false);
            Assert(type967.Antenna == RadarAntennaKind.Mechanical2D && type967.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"Type967_968 must be Mechanical2D/EarlyPulseDoppler, got {type967.ToShortBadge()}");

            var type996 = catalog.Classify("Type996", RfBand.S, 0.10f, false, false, true, false, 0f, 1.0f, 2f, 110f, false);
            Assert(type996.Antenna == RadarAntennaKind.Mechanical3D && type996.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"Type996 must be Mechanical3D/EarlyPulseDoppler, got {type996.ToShortBadge()}");

            var mk23 = catalog.Classify("MK-23_TAS", RfBand.L, 0.23f, false, false, true, false, 0f, 1.0f, 2f, 170f, false);
            Assert(mk23.Antenna == RadarAntennaKind.Mechanical2D && mk23.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"MK-23_TAS must be Mechanical2D/EarlyPulseDoppler, got {mk23.ToShortBadge()}");

            var sps32 = catalog.Classify("SPS-32", RfBand.Uhf, 0.70f, false, true, true, false, 0f, 1.0f, 2f, 400f, false);
            Assert(sps32.Antenna == RadarAntennaKind.Pesa && sps32.SignalClass == RadarSignalClass.Mti,
                $"SPS-32 must be Pesa/Mti, got {sps32.ToShortBadge()}");

            var fps108 = catalog.Classify("AN/FPS-108", RfBand.L, 0.23f, false, true, true, false, 0f, 1.0f, 1f, 3000f, false);
            Assert(fps108.Antenna == RadarAntennaKind.Pesa && fps108.SignalClass == RadarSignalClass.EarlyPulseDoppler,
                $"AN/FPS-108 must be Pesa/EarlyPulseDoppler, got {fps108.ToShortBadge()}");

            var aps20 = catalog.Classify("AN/APS-20", RfBand.S, 0.10f, false, false, true, false, 0f, 1.0f, 3f, 300f, true);
            Assert(aps20.IsAwacs && aps20.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"AN/APS-20 must be AWACS/NonCoherentPulse, got {aps20.ToShortBadge()} awacs={aps20.IsAwacs}");

            var aps96 = catalog.Classify("AN/APS-96", RfBand.Uhf, 0.70f, false, false, true, false, 0f, 1.0f, 5f, 350f, true);
            Assert(aps96.IsAwacs && aps96.SignalClass == RadarSignalClass.Mti,
                $"AN/APS-96 must be AWACS/Mti, got {aps96.ToShortBadge()} awacs={aps96.IsAwacs}");

            var blindfire = catalog.Classify("Blindfire", RfBand.X, 0.03f, false, false, true, false, 0f, 1.0f, 1.1f, 14.5f, false);
            Assert(blindfire.Antenna == RadarAntennaKind.Mechanical3D && blindfire.SignalClass == RadarSignalClass.Mti,
                $"Blindfire must be Mechanical3D/Mti, got {blindfire.ToShortBadge()}");

            var armEsm = catalog.Classify("ARM_Targeting", RfBand.X, 0.03f, true, false, true, false, 0f, 1.0f, 8f, 100f, true);
            Assert(armEsm.Provenance == RadarDataProvenance.Fallback,
                $"ARM_Targeting (Kind=ESM) must not exist in built-in radar catalog, got Provenance={armEsm.Provenance}");

            // Pass 5 catalog checks: hyphenless FCS3/FCS3A AESA vs slaved illuminator.
            var dd115Search = catalog.Classify("DD115_FCS3A_Search", RfBand.C, 0.055f, false, true, true, false, 0f, 1.0f, 2f, 250f, false);
            Assert(dd115Search.Antenna == RadarAntennaKind.Aesa && dd115Search.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"DD115_FCS3A_Search must be Aesa/ModernDigitalPd, got {dd115Search.ToShortBadge()}");

            var hyugaSearch = catalog.Classify("hyuga_FCS3_Search", RfBand.C, 0.055f, false, true, true, false, 0f, 1.0f, 2f, 250f, false);
            Assert(hyugaSearch.Antenna == RadarAntennaKind.Aesa && hyugaSearch.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"hyuga_FCS3_Search must be Aesa/ModernDigitalPd, got {hyugaSearch.ToShortBadge()}");

            var dd115Illum = catalog.Classify("DD115_FCS3A_Illuminator", RfBand.X, 0.03f, true, false, true, false, 0f, 1.0f, 1.5f, 100f, false);
            Assert(dd115Illum.IsSlavedIlluminator,
                "DD115_FCS3A_Illuminator must remain IsSlavedIlluminator");

            // Pass 6 digit-prefix collision & Workshop variant checks.
            var apy10 = catalog.Classify("AN/APY-10", RfBand.X, 0.03f, false, false, false, true, 0f, 1.0f, 2.4f, 300f, true);
            Assert(apy10.Antenna == RadarAntennaKind.Mechanical3D && apy10.SignalClass == RadarSignalClass.ModernDigitalPd &&
                !apy10.IsAwacs && apy10.IsMaritimePeriscopeOptimized,
                $"AN/APY-10 must be Mechanical3D/ModernDigitalPd MPA (not AWACS), got {apy10.ToShortBadge()} awacs={apy10.IsAwacs} mpa={apy10.IsMaritimePeriscopeOptimized}");

            var aewcApy2 = catalog.Classify("AEWC_AN_APY_2", RfBand.S, 0.10f, false, false, true, false, 0f, 1.0f, 2f, 450f, true);
            Assert(aewcApy2.Antenna == RadarAntennaKind.Mechanical3D && aewcApy2.SignalClass == RadarSignalClass.ModernDigitalPd && aewcApy2.IsAwacs,
                $"AEWC_AN_APY_2 must be Mechanical3D/ModernDigitalPd AWACS, got {aewcApy2.ToShortBadge()} awacs={aewcApy2.IsAwacs}");

            var rocApg83 = catalog.Classify("ROC_F16V_APG83", RfBand.X, 0.03f, false, true, true, false, 0f, 0.98f, 2.5f, 200f, true);
            Assert(rocApg83.Antenna == RadarAntennaKind.Aesa && rocApg83.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"ROC_F16V_APG83 must be Aesa/ModernDigitalPd, got {rocApg83.ToShortBadge()}");

            var sps550k = catalog.Classify("SPS-550K (P2027)", RfBand.S, 0.10f, false, true, true, false, 0f, 1.0f, 2f, 250f, false);
            Assert(sps550k.Antenna == RadarAntennaKind.Aesa && sps550k.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"SPS-550K (P2027) must be Aesa/ModernDigitalPd, got {sps550k.ToShortBadge()}");

            var apg73 = catalog.Classify("AN/APG-73", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 3.0f, 250f, true);
            Assert(apg73.Antenna == RadarAntennaKind.Mechanical3D && apg73.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"AN/APG-73 should be Mechanical3D/ModernDigitalPd, got {apg73.ToShortBadge()}");

            var apg77 = catalog.Classify("AN/APG-77", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 2.0f, 257f, true);
            Assert(apg77.Antenna == RadarAntennaKind.Aesa && apg77.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"AN/APG-77 should be Aesa/ModernDigitalPd, got {apg77.ToShortBadge()}");

            var sps49 = catalog.Classify("SPS-49", RfBand.Uhf, 0.60f, false, false, true, false, 0f, 1f, 3.3f, 463f, false);
            Assert(sps49.Antenna == RadarAntennaKind.Mechanical2D && sps49.SignalClass == RadarSignalClass.Mti,
                $"SPS-49 should be Mechanical2D/Mti, got {sps49.ToShortBadge()}");

            var sps40 = catalog.Classify("SPS-40", RfBand.Uhf, 0.60f, false, false, true, false, 0f, 1f, 19.0f, 350f, false);
            Assert(sps40.Antenna == RadarAntennaKind.Mechanical2D && sps40.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"SPS-40 should be Mechanical2D/NonCoherentPulse, got {sps40.ToShortBadge()}");

            var spoon = catalog.Classify("Spoon_Rest", RfBand.Vhf, 1.50f, false, false, true, false, 0f, 1f, 12.0f, 275f, false);
            Assert(spoon.Antenna == RadarAntennaKind.Mechanical2D && spoon.SignalClass == RadarSignalClass.NonCoherentPulse,
                $"Spoon_Rest should be Mechanical2D/NonCoherentPulse, got {spoon.ToShortBadge()}");

            var aps116 = catalog.Classify("AN/APS-116", RfBand.X, 0.03f, false, false, false, true, 0f, 1f, 2.4f, 150f, true);
            Assert(aps116.IsMaritimePeriscopeOptimized, "AN/APS-116 must be IsMaritimePeriscopeOptimized");

            var aps137 = catalog.Classify("AN/APS-137", RfBand.X, 0.03f, false, false, false, true, 0f, 1f, 2.4f, 200f, true);
            Assert(aps137.IsMaritimePeriscopeOptimized, "AN/APS-137 must be IsMaritimePeriscopeOptimized");

            var unknownWorkshop = catalog.Classify("Custom_Unknown_Radar_X", RfBand.Unknown, 0f, false, false, true, false, 0f, 0.5f, 3.0f, 100f, false);
            Assert(unknownWorkshop.WavelengthMeters > 0.001f && float.IsFinite(unknownWorkshop.WavelengthMeters),
                "Unlisted radar with zero wavelength must receive positive nominal wavelength");
        }

        private static void TestAirClutterAndDopplerNotch(RadarProfileCatalog catalog)
        {
            var pulse = catalog.Classify("SPS-40", RfBand.Uhf, 0.60f, false, false, true, false, 0f, 1f, 19f, 350f, false);
            var mti = catalog.Classify("SPS-49", RfBand.Uhf, 0.60f, false, false, true, false, 0f, 1f, 3.3f, 463f, false);
            var earlyPd = catalog.Classify("AN/APG-63", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 2.5f, 185f, true);
            var digPd = catalog.Classify("AN/APG-73", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 2.5f, 250f, true);

            var ss3 = EnvironmentSnapshot.FromSeaState(3);
            var ss6 = EnvironmentSnapshot.FromSeaState(6);

            // Clear-sky look-up NEVER notches even at 0 kt radial speed.
            var lookup = new LookdownGeometry(false, 0.05f, -0.1f, 0.02f, 0f, false);
            var luEval = RadarPropagationMath.EvaluateAirClutterAndNotch(in digPd, in ss3, in lookup, 0f, RadarTargetDomain.Airborne);
            Assert(!luEval.IsNotched && MathF.Abs(luEval.RangeMultiplier - 1f) < 1e-4f,
                "Clear-sky look-up must NEVER notch or apply clutter");

            // Hierarchy over land look-down (closing head-on target at 400 kt).
            var ldLand = new LookdownGeometry(true, 0.08f, 0.08f, 0.02f, 1f, true);
            float rPulse = RadarPropagationMath.EvaluateAirClutterAndNotch(in pulse, in ss3, in ldLand, 400f, RadarTargetDomain.Airborne).RangeMultiplier;
            float rMti = RadarPropagationMath.EvaluateAirClutterAndNotch(in mti, in ss3, in ldLand, 400f, RadarTargetDomain.Airborne).RangeMultiplier;
            float rEarly = RadarPropagationMath.EvaluateAirClutterAndNotch(in earlyPd, in ss3, in ldLand, 400f, RadarTargetDomain.Airborne).RangeMultiplier;
            float rDig = RadarPropagationMath.EvaluateAirClutterAndNotch(in digPd, in ss3, in ldLand, 400f, RadarTargetDomain.Airborne).RangeMultiplier;
            Assert(rDig > rEarly && rEarly > rMti && rMti > rPulse,
                $"Look-down land hierarchy broken: dig={rDig:F2} early={rEarly:F2} mti={rMti:F2} pulse={rPulse:F2}");

            // Notch floor must never exceed background clutter (e.g. external low LookdownLandScale).
            var clampedPd = digPd.WithOverrides(lookdownLandScale: 0.25f);
            var hotLow = RadarPropagationMath.EvaluateAirClutterAndNotch(in clampedPd, in ss3, in ldLand, 400f, RadarTargetDomain.Airborne);
            var beamLow = RadarPropagationMath.EvaluateAirClutterAndNotch(in clampedPd, in ss3, in ldLand, 0f, RadarTargetDomain.Airborne);
            Assert(beamLow.RangeMultiplier <= hotLow.RangeMultiplier + 1e-4f,
                $"Doppler notch must never increase range above background clutter: beam={beamLow.RangeMultiplier:F3} hot={hotLow.RangeMultiplier:F3}");

            // Beaming notch check & fixed notch width across sea states.
            var ldSea = new LookdownGeometry(true, 0.05f, 0.05f, 0.02f, 1f, false);
            var beamEarly = RadarPropagationMath.EvaluateAirClutterAndNotch(in earlyPd, in ss3, in ldSea, 45f, RadarTargetDomain.Airborne);
            var beamDig = RadarPropagationMath.EvaluateAirClutterAndNotch(in digPd, in ss3, in ldSea, 45f, RadarTargetDomain.Airborne);
            Assert(beamEarly.IsNotched && !beamDig.IsNotched,
                "At 45 kt radial speed, EarlyPD should notch while ModernDigitalPD should stay out of notch");

            var notchSS3 = RadarPropagationMath.EvaluateAirClutterAndNotch(in digPd, in ss3, in ldSea, 28f, RadarTargetDomain.Airborne);
            var notchSS6 = RadarPropagationMath.EvaluateAirClutterAndNotch(in digPd, in ss6, in ldSea, 28f, RadarTargetDomain.Airborne);
            Assert(MathF.Abs(notchSS3.NotchDepth01 - notchSS6.NotchDepth01) < 1e-4f,
                "Doppler notch width must remain fixed independent of sea state");

            // Surface/periscope/land targets NEVER notch.
            Assert(!RadarPropagationMath.EvaluateAirClutterAndNotch(in earlyPd, in ss3, in ldSea, 0f, RadarTargetDomain.SurfaceVessel).IsNotched,
                "Surface vessel must never Doppler-notch");
            Assert(!RadarPropagationMath.EvaluateAirClutterAndNotch(in earlyPd, in ss3, in ldSea, 0f, RadarTargetDomain.SubmarinePeriscope).IsNotched,
                "Submarine periscope must never Doppler-notch");
            Assert(!RadarPropagationMath.EvaluateAirClutterAndNotch(in earlyPd, in ss3, in ldLand, 0f, RadarTargetDomain.LandUnit).IsNotched,
                "Land unit must never Doppler-notch");
        }

        private static void TestMultipathAndWaveShadow(RadarProfileCatalog catalog)
        {
            var vhf = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.Vhf);
            var xBand = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.NonCoherentPulse, RfBand.X);
            var ss0 = EnvironmentSnapshot.FromSeaState(0);
            var ss5 = EnvironmentSnapshot.FromSeaState(5, missionTimeSeconds: 0.0);

            var mpVhf = RadarPropagationMath.EvaluateAirMultipath(in vhf, in ss0, 25f, 10f, 15000f, false, RadarTargetDomain.Airborne, 1, 2);
            var mpX = RadarPropagationMath.EvaluateAirMultipath(in xBand, in ss0, 25f, 10f, 15000f, false, RadarTargetDomain.Airborne, 1, 2);
            Assert(mpVhf.SignalFadeMultiplier <= mpX.SignalFadeMultiplier + 0.02f,
                $"VHF calm-sea multipath should be at least as severe as X-band: vhf={mpVhf.SignalFadeMultiplier:F2} x={mpX.SignalFadeMultiplier:F2}");

            // Over land: zero multipath & zero wave shadow.
            var mpLand = RadarPropagationMath.EvaluateAirMultipath(in vhf, in ss5, 25f, 5f, 10000f, true, RadarTargetDomain.Airborne, 1, 2);
            Assert(MathF.Abs(mpLand.SignalFadeMultiplier - 1f) < 1e-4f && !mpLand.IsWaveShadowed,
                "Over-land air targets must have zero ocean multipath and zero wave shadowing");

            // Naval sea-skimmer calibration: SPY-1A (25 m mast, S-band) vs 10 m sea-skimmer.
            var spy1a = catalog.Classify("SPY-1A", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.7f, 463f, false);
            var ss2 = EnvironmentSnapshot.FromSeaState(2);
            float r0SeaSkim = 14.0f * SpearUnits.MetersPerNmi;
            var resSS2 = RadarPropagationMath.Evaluate(
                in spy1a, in ss2,
                new Vec3(0f, 25f * SpearUnits.UnityPerMeter, 0f),
                new Vec3(10f * SpearUnits.UnityPerNmi, 10f * SpearUnits.UnityPerMeter, 0f),
                new Vec3(-300f * SpearUnits.UnityPerSecPerKnot, 0f, 0f),
                10f, 10f, -1f, 0.1f, false, RadarTargetDomain.Airborne, 10, 20,
                r0SeaSkim, r0SeaSkim, useInstantWaveShadow: false);
            float nmSS2 = resSS2.FinalRangeMeters / SpearUnits.MetersPerNmi;
            Assert(nmSS2 >= 8.5f && nmSS2 <= 14.0f,
                $"SPY-1A SS2 sea-skimmer calibration out of bounds: {nmSS2:F2} nmi (expected 8.5-14 nmi)");

            // Range-query mode stays > 0 even when instantaneous wave shadow is active.
            var resRange = RadarPropagationMath.Evaluate(
                in spy1a, in ss5,
                new Vec3(0f, 25f * SpearUnits.UnityPerMeter, 0f),
                new Vec3(8f * SpearUnits.UnityPerNmi, 3f * SpearUnits.UnityPerMeter, 0f),
                new Vec3(-300f * SpearUnits.UnityPerSecPerKnot, 0f, 0f),
                3f, 3f, -1f, 0.1f, false, RadarTargetDomain.Airborne, 10, 20,
                r0SeaSkim, r0SeaSkim, useInstantWaveShadow: false);
            Assert(resRange.FinalRangeMeters > 4f * SpearUnits.MetersPerNmi,
                "Range-query mode must use smooth duty cycle rather than dropping to 0 nm");
        }

        private static void TestSurfaceAndPeriscopeSeaClutter(RadarProfileCatalog catalog)
        {
            var navRadar = catalog.Classify("SPS-55", RfBand.X, 0.03f, false, false, false, true, 0f, 1f, 1.5f, 80f, false);
            var mpaRadar = catalog.Classify("AN/APS-137", RfBand.X, 0.03f, false, false, false, true, 0f, 1f, 2.4f, 200f, true);
            var ss5 = EnvironmentSnapshot.FromSeaState(5);

            var capShip = RadarPropagationMath.EvaluateSurfaceSeaClutter(in navRadar, in ss5, 20000f, 25f, 2f, RadarTargetDomain.SurfaceVessel);
            var periscopeNav = RadarPropagationMath.EvaluateSurfaceSeaClutter(in navRadar, in ss5, 1.0f, 3.0f, 4f, RadarTargetDomain.SubmarinePeriscope);
            var periscopeMpa = RadarPropagationMath.EvaluateSurfaceSeaClutter(in mpaRadar, in ss5, 1.0f, 3.0f, 4f, RadarTargetDomain.SubmarinePeriscope);
            var landUnit = RadarPropagationMath.EvaluateSurfaceSeaClutter(in navRadar, in ss5, 100f, 8f, 2f, RadarTargetDomain.LandUnit);

            Assert(capShip.RangeMultiplier >= 0.90f, $"Capital ship should retain >=0.90x in SS5, got {capShip.RangeMultiplier:F2}");
            Assert(periscopeNav.RangeMultiplier < 0.65f, $"Periscope on std nav radar should degrade sharply in SS5, got {periscopeNav.RangeMultiplier:F2}");
            Assert(periscopeMpa.RangeMultiplier > periscopeNav.RangeMultiplier + 0.12f,
                $"MPA periscope radar should beat std nav radar in SS5: mpa={periscopeMpa.RangeMultiplier:F2} nav={periscopeNav.RangeMultiplier:F2}");
            Assert(MathF.Abs(landUnit.RangeMultiplier - 1f) < 1e-4f, "LandUnit must have 1.0x sea clutter");
        }

        private static void TestWeatherAttenuationAndRainClutter(RadarProfileCatalog catalog)
        {
            var sBand = catalog.Classify("SPY-1A", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.7f, 463f, false);
            var xPulse = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.X);
            var xPd = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.ModernDigitalPd, RfBand.X);
            var kuBand = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.ModernDigitalPd, RfBand.Ku);
            var kaBand = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.ModernDigitalPd, RfBand.Ka);

            var heavyRain = EnvironmentSnapshot.FromSeaState(4, isRaining: true, clouds: CloudCoverKind.Overcast, cloudBaseMeters: 800f, cloudTopMeters: 3000f);
            var fog = EnvironmentSnapshot.FromSeaState(1, isFog: true, clouds: CloudCoverKind.Clear, cloudBaseMeters: 800f, cloudTopMeters: 3000f);

            // Above cloud top: zero attenuation.
            var above = RadarPropagationMath.EvaluateWeatherAttenuation(in kaBand, in heavyRain, 50000f, 4000f, 8000f);
            Assert(MathF.Abs(above.EffectiveMultiplier - 1f) < 1e-4f, "Path wholly above cloud top must have zero rain attenuation");

            // S-band barely affected even at 100 km.
            var sRes = RadarPropagationMath.EvaluateWeatherAttenuation(in sBand, in heavyRain, 100000f, 25f, 1000f);
            Assert(sRes.EffectiveMultiplier > 0.90f, $"S-band heavy rain loss should be <10% at 100km, got {sRes.EffectiveMultiplier:F3}");

            // X-band non-linear range scaling: 4 nmi shot loses far less % than 60 nmi search track.
            var xShort = RadarPropagationMath.EvaluateWeatherAttenuation(in xPd, in heavyRain, 4f * SpearUnits.MetersPerNmi, 25f, 200f);
            var xLong = RadarPropagationMath.EvaluateWeatherAttenuation(in xPd, in heavyRain, 60f * SpearUnits.MetersPerNmi, 25f, 200f);
            Assert(xShort.EffectiveMultiplier > xLong.EffectiveMultiplier + 0.15f,
                $"X-band rain must attenuate long range far more than short range: 4nm={xShort.EffectiveMultiplier:F3} 60nm={xLong.EffectiveMultiplier:F3}");

            // Ku-band heavier loss than X-band.
            var kuLong = RadarPropagationMath.EvaluateWeatherAttenuation(in kuBand, in heavyRain, 60f * SpearUnits.MetersPerNmi, 25f, 200f);
            Assert(kuLong.EffectiveMultiplier < xLong.EffectiveMultiplier, "Ku-band must attenuate more heavily than X-band");

            // Fog affects K/Ka only, and strictly inside the 300 m marine fog boundary layer.
            var xFog = RadarPropagationMath.EvaluateWeatherAttenuation(in xPd, in fog, 30000f, 25f, 50f);
            var kaFog = RadarPropagationMath.EvaluateWeatherAttenuation(in kaBand, in fog, 30000f, 15f, 15f);
            var kaAboveFog = RadarPropagationMath.EvaluateWeatherAttenuation(in kaBand, in fog, 30000f, 2500f, 2500f);
            Assert(MathF.Abs(xFog.EffectiveMultiplier - 1f) < 1e-4f && kaFog.EffectiveMultiplier < 0.95f && kaFog.IsDegraded,
                $"Fog must affect Ka inside 300m boundary layer only: x={xFog.EffectiveMultiplier:F3} ka={kaFog.EffectiveMultiplier:F3}");
            Assert(kaAboveFog.EffectiveMultiplier >= 0.999f && !kaAboveFog.IsDegraded,
                $"Ka-band path at 2500m must be unaffected by 300m marine fog, got {kaAboveFog.EffectiveMultiplier:F4}");

            // Pulse rain volume clutter vs PD rejection.
            var pulseRain = RadarPropagationMath.EvaluateWeatherAttenuation(in xPulse, in heavyRain, 20000f, 25f, 500f);
            var pdRain = RadarPropagationMath.EvaluateWeatherAttenuation(in xPd, in heavyRain, 20000f, 25f, 500f);
            Assert(pulseRain.PulseRainClutterMult < 0.85f && MathF.Abs(pdRain.PulseRainClutterMult - 1f) < 1e-4f,
                "Pulse radar must suffer rain volume clutter while PD rejects it");

            // Exact Lambert-W convergence check for extreme Ka-band heavy rain (150 km -> exact root within 1e-4).
            var kaExtreme = RadarPropagationMath.EvaluateWeatherAttenuation(in kaBand, in heavyRain, 150000f, 25f, 500f);
            float gammaKa = RadarPropagationMath.ComputeSpecificRainAttenDbPerKm(RfBand.Ka, 16.0f);
            float lhs = kaExtreme.RangeAfterWeatherMeters * MathF.Pow(10f, 0.05f * gammaKa * (kaExtreme.RangeAfterWeatherMeters / 1000f));
            Assert(MathF.Abs(lhs - 150000f) / 150000f < 1e-3f,
                $"Lambert-W Ka-band solver residual too high: lhs={lhs:F1} expected=150000");

            // Smooth shipboard low-altitude clutter taper (no discontinuous cliff at 35 m AGL).
            var g34 = RadarPropagationMath.EvaluateRadarLookdownGeometry(25f * SpearUnits.UnityPerMeter, 34f * SpearUnits.UnityPerMeter, 34f, -1f, 10f * SpearUnits.UnityPerNmi, false);
            var g36 = RadarPropagationMath.EvaluateRadarLookdownGeometry(25f * SpearUnits.UnityPerMeter, 36f * SpearUnits.UnityPerMeter, 36f, -1f, 10f * SpearUnits.UnityPerNmi, false);
            var g100 = RadarPropagationMath.EvaluateRadarLookdownGeometry(25f * SpearUnits.UnityPerMeter, 100f * SpearUnits.UnityPerMeter, 100f, -1f, 10f * SpearUnits.UnityPerNmi, false);
            var g200 = RadarPropagationMath.EvaluateRadarLookdownGeometry(25f * SpearUnits.UnityPerMeter, 200f * SpearUnits.UnityPerMeter, 200f, -1f, 10f * SpearUnits.UnityPerNmi, false);
            Assert(MathF.Abs(g34.EffectiveClutterWeight - g36.EffectiveClutterWeight) < 0.05f,
                $"Shipboard clutter weight must not cliff-jump at 35m: g34={g34.EffectiveClutterWeight:F3} g36={g36.EffectiveClutterWeight:F3}");
            Assert(g36.EffectiveClutterWeight > g100.EffectiveClutterWeight && g100.EffectiveClutterWeight > 0.1f && g200.EffectiveClutterWeight < 1e-4f,
                $"Shipboard clutter taper must decrease smoothly to 0 by 150m: g36={g36.EffectiveClutterWeight:F2} g100={g100.EffectiveClutterWeight:F2} g200={g200.EffectiveClutterWeight:F2}");
        }

        private static void TestPowerSumCombiner()
        {
            float rUnjammed = RadarPropagationMath.CombinePowerSumRangeMeters(100000f, 100000f, 0.7f);
            Assert(MathF.Abs(rUnjammed - 70000f) < 10f, "Unjammed power-sum must equal clutter range");

            float rClear = RadarPropagationMath.CombinePowerSumRangeMeters(100000f, 60000f, 1.0f);
            Assert(MathF.Abs(rClear - 60000f) < 10f, "Clear-sky power-sum must equal jam range");

            // Burn-Through posture boost (rJam > r0) must be preserved, not clamped back to r0!
            float rBurnThrough = RadarPropagationMath.CombinePowerSumRangeMeters(100000f, 115000f, 1.0f);
            Assert(MathF.Abs(rBurnThrough - 115000f) < 10f,
                $"Burn-Through posture (+15%) must be preserved in clear sky, got {rBurnThrough}");
            float rBurnThroughClut = RadarPropagationMath.CombinePowerSumRangeMeters(100000f, 115000f, 0.8f);
            Assert(MathF.Abs(rBurnThroughClut - 92000f) < 10f,
                $"Burn-Through posture (+15%) must scale cleanly with clutter, got {rBurnThroughClut}");

            float rBoth = RadarPropagationMath.CombinePowerSumRangeMeters(100000f, 60000f, 0.7f);
            Assert(rBoth > 0f && rBoth < 60000f && float.IsFinite(rBoth),
                $"Combined clutter+jam must be strictly below min(Rc, Rj), got {rBoth}");
        }

        private static void TestFcrCoastHysteresis()
        {
            bool coasting = false;
            double start = 0.0;
            Assert(RadarPropagationMath.EvaluateFcrCoastDecision(true, false, 10.0, ref coasting, ref start, 2.5f) && !coasting,
                "Detected tick must stay locked");
            Assert(RadarPropagationMath.EvaluateFcrCoastDecision(false, false, 11.0, ref coasting, ref start, 2.5f) && coasting,
                "First missed tick must enter coast");
            Assert(RadarPropagationMath.EvaluateFcrCoastDecision(false, false, 13.0, ref coasting, ref start, 2.5f),
                "Within coast budget (2.0s < 2.5s) must stay alive");
            Assert(!RadarPropagationMath.EvaluateFcrCoastDecision(false, false, 13.6, ref coasting, ref start, 2.5f),
                "Past coast budget (2.6s >= 2.5s) must break lock");
            Assert(RadarPropagationMath.EvaluateFcrCoastDecision(true, false, 14.0, ref coasting, ref start, 2.5f) && !coasting,
                "Reacquire must clear coast");
            Assert(!RadarPropagationMath.EvaluateFcrCoastDecision(true, true, 15.0, ref coasting, ref start, 2.5f) && !coasting,
                "Hard failure must drop lock immediately");
        }

        private static void TestExternalProfileParser(RadarProfileCatalog catalog)
        {
            string ini = "[Radar:My_Custom_AESA]\nAntennaKind=Aesa\nSignalClass=ModernDigitalPd\nBand=S-Band\nNotchHalfWidthKt=22\nFcrCoastSeconds=4.0\n";
            var src = new[] { new RadarExternalIniSource("test", "radar_profiles.ini", ini) };
            var sum = RadarExternalProfileParser.ParseAndApply(catalog, src, allowOverrides: true, modsScanned: 1);
            Assert(sum.ProfilesApplied == 1 && sum.Warnings.Count == 0, "External profile parse must apply cleanly");

            var p = catalog.Classify("My_Custom_AESA", RfBand.X, 0.03f, false, false, true, false, 0f, 1f, 2f, 300f, false);
            Assert(p.Antenna == RadarAntennaKind.Aesa && p.Band == RfBand.S && MathF.Abs(p.NotchHalfWidthKt - 22f) < 1e-3f &&
                MathF.Abs(p.FcrCoastSeconds - 4.0f) < 1e-3f && p.Provenance == RadarDataProvenance.External,
                "External override values must take precedence");

            // NonCoherentPulse overridden with explicit NotchHalfWidthKt must activate HasDopplerNotch;
            // explicit NotchHalfWidthKt=0 on a PD radar must disable HasDopplerNotch.
            var pulseBase = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.S);
            var pulseWithNotch = pulseBase.WithOverrides(notchHalfWidthKt: 35f);
            Assert(pulseWithNotch.HasDopplerNotch && MathF.Abs(pulseWithNotch.NotchHalfWidthKt - 35f) < 1e-3f,
                "WithOverrides(notchHalfWidthKt: 35) on Pulse must enable HasDopplerNotch");
            var pdNoNotch = p.WithOverrides(notchHalfWidthKt: 0f);
            Assert(!pdNoNotch.HasDopplerNotch && MathF.Abs(pdNoNotch.NotchHalfWidthKt) < 1e-3f,
                "WithOverrides(notchHalfWidthKt: 0) must disable HasDopplerNotch");

            // allowOverrides=false must NOT apply or count built-in overrides; empty sections must be ignored.
            catalog.ResetExternalEntries();
            string blockedIni = "[Radar:SPY-1A]\nAntennaKind=Aesa\n[Radar:Empty_Section]\n; comment only\n";
            var blockedSum = RadarExternalProfileParser.ParseAndApply(
                catalog,
                new[] { new RadarExternalIniSource("mod1", "radar_profiles.ini", blockedIni) },
                allowOverrides: false,
                modsScanned: 1);
            Assert(blockedSum.ProfilesApplied == 0, $"Blocked built-in and empty section must apply 0 profiles, got {blockedSum.ProfilesApplied}");

            // Multi-mod partial overrides on the same section must merge cleanly in load order.
            string modA = "[Radar:Custom_Multi]\nAntennaKind=Pesa\nSignalClass=EarlyPulseDoppler\n";
            string modB = "[Radar:Custom_Multi]\nNotchHalfWidthKt=28\n";
            var mergeSum = RadarExternalProfileParser.ParseAndApply(
                catalog,
                new[]
                {
                    new RadarExternalIniSource("modA", "a.ini", modA),
                    new RadarExternalIniSource("modB", "b.ini", modB)
                },
                allowOverrides: true,
                modsScanned: 2);
            var merged = catalog.Classify("Custom_Multi", RfBand.X, 0.03f, false, false, true, false, 0f, 1f, 2f, 200f, false);
            Assert(mergeSum.ProfilesApplied == 2 && merged.Antenna == RadarAntennaKind.Pesa &&
                merged.SignalClass == RadarSignalClass.EarlyPulseDoppler && MathF.Abs(merged.NotchHalfWidthKt - 28f) < 1e-3f,
                "Multi-mod partial overrides must merge non-null fields cleanly");

            // Smooth wave mode (useInstantWaveShadow: false) must never report IsWaveShadowed=true.
            var roughSea = EnvironmentSnapshot.FromSeaState(6, missionTimeSeconds: 0.0);
            Vec3 sPos = new Vec3(0f, 20f * SpearUnits.UnityPerMeter, 0f);
            Vec3 tPos = new Vec3(10f * SpearUnits.UnityPerNmi, 4f * SpearUnits.UnityPerMeter, 0f);
            Vec3 tVel = new Vec3(-250f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);
            for (int tick = 0; tick < 20; tick++)
            {
                var envT = EnvironmentSnapshot.FromSeaState(6, missionTimeSeconds: tick * 0.5);
                var smooth = RadarPropagationMath.Evaluate(in merged, in envT, sPos, tPos, tVel, 4f, 4f, -1f, 1f, false,
                    RadarTargetDomain.Airborne, 1, 2, 40000f, 40000f, useInstantWaveShadow: false);
                Assert(!smooth.IsWaveShadowed && smooth.WaveShadowFactor > 0.5f,
                    "Smooth wave query mode must never set IsWaveShadowed=true or zero range");
            }

            catalog.ResetExternalEntries();
        }

        private static void TestAntennaCatalogTopologies(RadarProfileCatalog catalog)
        {
            var spy1a = catalog.Classify("SPY-1A", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.7f, 463f, false);
            Assert(spy1a.ArrayTopology == RadarArrayTopology.FourFaceFixed && MathF.Abs(spy1a.FaceAzimuthOffsetDeg - 45f) < 0.1f &&
                MathF.Abs(spy1a.FaceCantDeg - 15f) < 0.1f && MathF.Abs(spy1a.MaxElevationDeg - 80f) < 0.1f,
                "SPY-1A must be FourFaceFixed (45 deg offset, +15 deg cant, 80 deg max el)");

            var sps32 = catalog.Classify("SPS-32", RfBand.Uhf, 0.60f, false, true, true, false, 0f, 1f, 7f, 740f, false);
            Assert(sps32.ArrayTopology == RadarArrayTopology.FourFaceFixed && MathF.Abs(sps32.FaceAzimuthOffsetDeg) < 0.1f &&
                MathF.Abs(sps32.FaceCantDeg) < 0.1f,
                "SPS-32 (Enterprise) must be FourFaceFixed (0 deg offset, 0 deg cant)");

            var spy3 = catalog.Classify("SPY-3", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1.5f, 320f, false);
            var spy4 = catalog.Classify("AN/SPY-4", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.5f, 625f, false);
            var spy6v3 = catalog.Classify("eu_SPY-6(V3)", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 2.0f, 594f, false);
            Assert(spy3.ArrayTopology == RadarArrayTopology.ThreeFaceFixed &&
                spy4.ArrayTopology == RadarArrayTopology.ThreeFaceFixed &&
                spy6v3.ArrayTopology == RadarArrayTopology.ThreeFaceFixed,
                "SPY-3, SPY-4, and SPY-6(V3) must be ThreeFaceFixed");

            var spy6v1 = catalog.Classify("eu_SPY-6(V1)", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.3f, 1163f, false);
            var spy6v2 = catalog.Classify("eu_SPY-6(V2)", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 2.0f, 594f, false);
            Assert(spy6v1.ArrayTopology == RadarArrayTopology.FourFaceFixed && MathF.Abs(spy6v1.MaxElevationDeg - 83f) < 0.1f,
                "SPY-6(V1) must be FourFaceFixed with BMD 83 deg ceiling");
            Assert(spy6v2.ArrayTopology == RadarArrayTopology.RotatingPhasedArray,
                "SPY-6(V2) (EASR Rotator) must be RotatingPhasedArray");

            var ceafar = catalog.Classify("CEAFAR", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 3f, 200f, false);
            var ceamount = catalog.Classify("CEAMOUNT", RfBand.X, 0.03f, true, false, true, false, 0f, 1f, 1f, 100f, false);
            Assert(ceafar.ArrayTopology == RadarArrayTopology.SixFaceFixed, "CEAFAR must be SixFaceFixed");
            Assert(ceamount.ArrayTopology == RadarArrayTopology.FourFaceFixed, "CEAMOUNT must be FourFaceFixed");

            var seaFireHyphen = catalog.Classify("Sea-fire-500", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 1.5f, 500f, false);
            var trs4dNr = catalog.Classify("eu_TRS-4D_NR", RfBand.C, 0.055f, false, true, true, false, 0f, 1f, 1.5f, 250f, false);
            var trs4dRot = catalog.Classify("eu_TRS-4D_Rot", RfBand.C, 0.055f, false, false, true, false, 0f, 1f, 1.5f, 250f, false);
            Assert(seaFireHyphen.Antenna == RadarAntennaKind.Aesa && seaFireHyphen.ArrayTopology == RadarArrayTopology.FourFaceFixed,
                "Sea-fire-500 must be Aesa FourFaceFixed");
            Assert(trs4dNr.ArrayTopology == RadarArrayTopology.FourFaceFixed && trs4dRot.ArrayTopology == RadarArrayTopology.RotatingPhasedArray,
                "eu_TRS-4D_NR must be FourFaceFixed and eu_TRS-4D_Rot must be RotatingPhasedArray");

            var erieye = catalog.Classify("Erieye_ER", RfBand.S, 0.10f, false, true, true, false, 0f, 0.8f, 1f, 550f, true);
            var mesa = catalog.Classify("AEWC_MESA", RfBand.L, 0.23f, false, true, true, false, 0f, 1f, 2f, 1000f, true);
            Assert(erieye.ArrayTopology == RadarArrayTopology.SideLookingDual, "Erieye_ER must be SideLookingDual");
            Assert(mesa.ArrayTopology == RadarArrayTopology.SideLookingEndfire, "AEWC_MESA must be SideLookingEndfire");

            var captorE = catalog.Classify("Captor-E", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 1f, 240f, true);
            var irbis = catalog.Classify("Irbis-E", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 1f, 350f, true);
            var n011m = catalog.Classify("N011M", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 1f, 180f, true);
            var ps05 = catalog.Classify("PS-05/A Mk4 AESA", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 1f, 222f, true);
            Assert(captorE.ArrayTopology == RadarArrayTopology.RepositionableFace &&
                MathF.Abs(captorE.MaxElevationDeg - 80f) < 0.1f &&
                irbis.ArrayTopology == RadarArrayTopology.RepositionableFace &&
                n011m.ArrayTopology == RadarArrayTopology.RepositionableFace &&
                ps05.ArrayTopology == RadarArrayTopology.RepositionableFace,
                "Swashplate fighter arrays must be RepositionableFace with 80 deg MaxElevationDeg");

            var zaslon = catalog.Classify("Zaslon", RfBand.X, 0.03f, false, true, true, false, 0f, 0.8f, 2f, 200f, true);
            var mfRlk = catalog.Classify("MF RLK Zaslon (P2027)", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1f, 200f, false);
            Assert(zaslon.ArrayTopology == RadarArrayTopology.SingleFixedFace, "MiG-31 Zaslon must be SingleFixedFace");
            Assert(mfRlk.ArrayTopology == RadarArrayTopology.FourFaceFixed, "Naval MF RLK Zaslon must be FourFaceFixed");

            var seaspray = catalog.Classify("Seaspray_7500E", RfBand.X, 0.03f, false, true, false, true, 0f, 1f, 2f, 490f, true);
            var fps117 = catalog.Classify("AN/FPS-117", RfBand.L, 0.23f, false, false, true, false, 0f, 1f, 3.4f, 460f, false);
            var japg2 = catalog.Classify("J/APG-2", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 2f, 200f, true);
            var poliment = catalog.Classify("Poliment", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 2f, 220f, false);
            var marsPassat = catalog.Classify("Mars_Passat", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 2f, 400f, false);
            var graveStone = catalog.Classify("Grave_Stone", RfBand.X, 0.03f, true, false, true, false, 0f, 1f, 0.5f, 400f, false);
            var r96l6 = catalog.Classify("96L6", RfBand.C, 0.055f, false, false, true, false, 0f, 1f, 1.5f, 300f, false);
            var mpq64 = catalog.Classify("scn_AN_MPQ64F1", RfBand.X, 0.03f, false, false, true, false, 0f, 1f, 2f, 75f, false);
            Assert(seaspray.ArrayTopology == RadarArrayTopology.RotatingPhasedArray, "Seaspray_7500E must be RotatingPhasedArray");
            Assert(fps117.Antenna == RadarAntennaKind.Aesa && fps117.ArrayTopology == RadarArrayTopology.RotatingPhasedArray, "AN/FPS-117 must be Aesa RotatingPhasedArray");
            Assert(japg2.Antenna == RadarAntennaKind.Aesa && japg2.ArrayTopology == RadarArrayTopology.SingleFixedFace, "J/APG-2 must be Aesa SingleFixedFace");
            Assert(poliment.Antenna == RadarAntennaKind.Aesa && poliment.ArrayTopology == RadarArrayTopology.FourFaceFixed, "Poliment must be Aesa FourFaceFixed");
            Assert(marsPassat.Antenna == RadarAntennaKind.Pesa && marsPassat.ArrayTopology == RadarArrayTopology.FourFaceFixed, "Mars_Passat must be Pesa FourFaceFixed");
            Assert(graveStone.Antenna == RadarAntennaKind.Pesa && graveStone.ArrayTopology == RadarArrayTopology.RotatingPhasedArray, "Grave_Stone must be Pesa RotatingPhasedArray");
            Assert(r96l6.Antenna == RadarAntennaKind.Pesa && r96l6.ArrayTopology == RadarArrayTopology.RotatingPhasedArray, "96L6 must be Pesa RotatingPhasedArray");
            Assert(mpq64.Antenna == RadarAntennaKind.Pesa && mpq64.ArrayTopology == RadarArrayTopology.RotatingPhasedArray, "scn_AN_MPQ64F1 must be Pesa RotatingPhasedArray");

            var klc500 = catalog.Classify("KLC-500", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2f, 770f, true);
            var klc600 = catalog.Classify("KLC-600", RfBand.Uhf, 0.60f, false, false, true, false, 0f, 1f, 2f, 750f, true);
            var apy9 = catalog.Classify("AN/APY-9", RfBand.Uhf, 0.60f, false, false, true, false, 0f, 1f, 2f, 740f, true);
            Assert(klc500.ArrayTopology == RadarArrayTopology.ThreeFaceFixed && klc500.IsAwacs, "KLC-500 must be ThreeFaceFixed AWACS");
            Assert(klc600.ArrayTopology == RadarArrayTopology.RotatingPhasedArray && klc600.IsAwacs, "KLC-600 must be RotatingPhasedArray AWACS");
            Assert(apy9.ArrayTopology == RadarArrayTopology.RotatingPhasedArray && apy9.IsAwacs, "AN/APY-9 must be RotatingPhasedArray AWACS");

            var mk15 = catalog.Classify("eu_Mk15_blk0_radar", RfBand.Ku, 0.02f, false, false, true, false, 0f, 1f, 2f, 12f, false);
            var goalkeeper = catalog.Classify("eu_goalkeeper_radar", RfBand.Ku, 0.02f, false, false, true, false, 0f, 1f, 2f, 12f, false);
            Assert(mk15.Antenna == RadarAntennaKind.Mechanical3D && MathF.Abs(mk15.MaxElevationDeg - 85f) < 0.1f &&
                goalkeeper.Antenna == RadarAntennaKind.Mechanical3D && MathF.Abs(goalkeeper.MaxElevationDeg - 85f) < 0.1f,
                "CIWS radars (Phalanx/Goalkeeper) must be Mechanical3D with +85 deg zenith reach");

            // Unlisted 400km fighter DirectedSearch must NOT be classified as AWACS.
            var unlistedFighter = catalog.Classify("Future_Unlisted_Fighter_X", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 1.5f, 400f, true);
            Assert(!unlistedFighter.IsAwacs, "Unlisted 400km fighter DirectedSearch must NOT be tagged IsAwacs");
        }

        private static Vec3 DirFromAzEl(float azDeg, float elDeg)
        {
            float az = azDeg * MathF.PI / 180f;
            float el = elDeg * MathF.PI / 180f;
            float ce = MathF.Cos(el);
            return new Vec3(MathF.Sin(az) * ce, MathF.Sin(el), MathF.Cos(az) * ce);
        }

        private static void TestPlanarArrayScanLoss(RadarProfileCatalog catalog)
        {
            Vec3 origin = new Vec3(0f, 0f, 0f);
            Vec3 fwd = new Vec3(0f, 0f, 1f);
            Vec3 up = new Vec3(0f, 1f, 0f);
            float distU = 10f * SpearUnits.UnityPerNmi;

            // SingleFixedFace fighter AESA
            var f22 = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.X,
                arrayTopology: RadarArrayTopology.SingleFixedFace);
            var e0 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in f22, origin, DirFromAzEl(0f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            var e30 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in f22, origin, DirFromAzEl(30f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            var e60 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in f22, origin, DirFromAzEl(60f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            var e76 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in f22, origin, DirFromAzEl(76f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            var eEst = RadarAntennaMath.EvaluateAntennaGainAndElevation(in f22, origin, DirFromAzEl(130f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, true, true, true);
            Assert(MathF.Abs(e0.ScanLossMultiplier - 1f) < 0.01f, $"0 deg should be ~1.00, got {e0.ScanLossMultiplier:F3}");
            Assert(MathF.Abs(e30.ScanLossMultiplier - 0.91f) < 0.02f, $"30 deg should be ~0.91, got {e30.ScanLossMultiplier:F3}");
            Assert(MathF.Abs(e60.ScanLossMultiplier - 0.64f) < 0.02f, $"60 deg should be ~0.64, got {e60.ScanLossMultiplier:F3}");
            Assert(e76.IsHardBlind && e76.IsInForeAftBlindZone && !e76.IsInZenithBlindCone,
                "76 deg SingleFixedFace must be hard fore/aft blind, not zenith blind");
            Assert(!eEst.IsHardBlind && MathF.Abs(eEst.ScanLossMultiplier - 1f) < 0.001f,
                "IsRangeEstimate on aircraft SingleFixedFace must evaluate at boresight 1.0");

            // RepositionableFace (Captor-E swashplate +/- 35 deg)
            var captor = catalog.Classify("Captor-E", RfBand.X, 0.03f, false, true, true, false, 0f, 0.9f, 1f, 240f, true);
            var c35 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in captor, origin, DirFromAzEl(35f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            var c80 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in captor, origin, DirFromAzEl(80f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            var c106 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in captor, origin, DirFromAzEl(106f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne, false, true, true);
            Assert(MathF.Abs(c35.ScanLossMultiplier - 1f) < 0.01f, $"Captor-E at 35 deg should be ~1.00, got {c35.ScanLossMultiplier:F3}");
            Assert(MathF.Abs(c80.ScanLossMultiplier - 0.80f) < 0.02f, $"Captor-E at 80 deg should be ~0.80, got {c80.ScanLossMultiplier:F3}");
            Assert(c106.IsHardBlind, "Captor-E at 106 deg must be hard blind");

            // FourFaceFixed Aegis (+45 deg offset, +15 deg cant) vs Enterprise SPS-32 (0 deg, 0 deg)
            var spy1a = catalog.Classify("SPY-1A", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.7f, 463f, false);
            var spyBow = RadarAntennaMath.EvaluateAntennaGainAndElevation(in spy1a, origin, DirFromAzEl(0f, 5f) * distU,
                fwd, up, fwd, false, false, -181f, 181f, 91f, 1.7f, RadarTargetDomain.Airborne, false, true, true);
            var spyQtr = RadarAntennaMath.EvaluateAntennaGainAndElevation(in spy1a, origin, DirFromAzEl(45f, 5f) * distU,
                fwd, up, fwd, false, false, -181f, 181f, 91f, 1.7f, RadarTargetDomain.Airborne, false, true, true);
            Assert(spyQtr.ScanLossMultiplier > spyBow.ScanLossMultiplier + 0.15f,
                $"SPY-1A quarter ({spyQtr.ScanLossMultiplier:F2}) must beat bow ({spyBow.ScanLossMultiplier:F2})");

            var sps32 = catalog.Classify("SPS-32", RfBand.Uhf, 0.60f, false, true, true, false, 0f, 1f, 7f, 740f, false);
            var entBow = RadarAntennaMath.EvaluateAntennaGainAndElevation(in sps32, origin, DirFromAzEl(0f, 0f) * distU,
                fwd, up, fwd, false, false, -181f, 181f, 91f, 7f, RadarTargetDomain.Airborne, false, true, true);
            var entQtr = RadarAntennaMath.EvaluateAntennaGainAndElevation(in sps32, origin, DirFromAzEl(45f, 0f) * distU,
                fwd, up, fwd, false, false, -181f, 181f, 91f, 7f, RadarTargetDomain.Airborne, false, true, true);
            Assert(entBow.ScanLossMultiplier > entQtr.ScanLossMultiplier + 0.15f,
                $"SPS-32 bow ({entBow.ScanLossMultiplier:F2}) must beat quarter ({entQtr.ScanLossMultiplier:F2})");

            // SixFaceFixed (CEAFAR) & ThreeFaceFixed (SPY-3)
            var ceafar = catalog.Classify("CEAFAR", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 3f, 200f, false);
            var ceaMin = RadarAntennaMath.EvaluateAntennaGainAndElevation(in ceafar, origin, DirFromAzEl(0f, 15f) * distU,
                fwd, up, fwd, false, false, -181f, 181f, 91f, 3f, RadarTargetDomain.Airborne, false, true, true);
            Assert(ceaMin.ScanLossMultiplier > 0.88f, $"CEAFAR worst azimuth should be >= 0.88, got {ceaMin.ScanLossMultiplier:F3}");

            var spy3 = catalog.Classify("SPY-3", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1.5f, 320f, false);
            var s3Min = RadarAntennaMath.EvaluateAntennaGainAndElevation(in spy3, origin, DirFromAzEl(60f, 15f) * distU,
                fwd, up, fwd, false, false, -181f, 181f, 91f, 1.5f, RadarTargetDomain.Airborne, false, true, true);
            Assert(MathF.Abs(s3Min.ScanLossMultiplier - 0.64f) < 0.03f, $"SPY-3 worst azimuth (60 deg) should be ~0.64, got {s3Min.ScanLossMultiplier:F3}");

            // SideLookingDual (Erieye) & pure-zenith NaN guard
            var erieye = catalog.Classify("Erieye_ER", RfBand.S, 0.10f, false, true, true, false, 0f, 0.8f, 1f, 550f, true);
            var eriBeam = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye, origin, DirFromAzEl(90f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1f, RadarTargetDomain.Airborne, false, true, true);
            var eriBlind = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye, origin, DirFromAzEl(10f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1f, RadarTargetDomain.Airborne, false, true, true);
            var eriZenith = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye, origin, new Vec3(0f, 1000f * SpearUnits.UnityPerMeter, 0f),
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1f, RadarTargetDomain.Airborne, false, true, true);
            Assert(MathF.Abs(eriBeam.ScanLossMultiplier - 1f) < 0.02f, "Erieye beam must be ~1.00");
            Assert(eriBlind.IsHardBlind && eriBlind.IsInForeAftBlindZone, "Erieye 10 deg off nose must be fore/aft blind");
            Assert(float.IsFinite(eriZenith.ScanLossMultiplier) && eriZenith.IsInZenithBlindCone, "Erieye straight overhead must be finite zenith blind");

            // SideLookingEndfire (MESA)
            var mesa = catalog.Classify("AEWC_MESA", RfBand.L, 0.23f, false, true, true, false, 0f, 1f, 2f, 1000f, true);
            var mesaBeam = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mesa, origin, DirFromAzEl(90f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 2f, RadarTargetDomain.Airborne, false, true, true);
            var mesaNose = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mesa, origin, DirFromAzEl(0f, 0f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 2f, RadarTargetDomain.Airborne, false, true, true);
            Assert(MathF.Abs(mesaBeam.ScanLossMultiplier - 1f) < 0.02f, "MESA beam must be ~1.00");
            Assert(MathF.Abs(mesaNose.ScanLossMultiplier - 0.68f) < 0.02f && mesaNose.OffBoresightDeg < 60f,
                $"MESA nose must be ~0.68 with consistent off-boresight angle, got {mesaNose.ScanLossMultiplier:F3} / {mesaNose.OffBoresightDeg:F1}");

            // RotatingPhasedArray azimuth invariance
            var rotPa = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.S,
                arrayTopology: RadarArrayTopology.RotatingPhasedArray, faceCantDeg: 15f);
            var r0 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in rotPa, origin, DirFromAzEl(0f, 15f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 1.5f, RadarTargetDomain.Airborne, false, true, true);
            var r135 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in rotPa, origin, DirFromAzEl(135f, 15f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 1.5f, RadarTargetDomain.Airborne, false, true, true);
            Assert(MathF.Abs(r0.ScanLossMultiplier - r135.ScanLossMultiplier) < 1e-4f, "RotatingPhasedArray must be azimuth-invariant");

            // MountRotatable & 360-deg land SAM fallback + wrap-around stern ViewArcs
            Assert(RadarAntennaMath.ResolveEffectiveTopology(in f22, false, true, 90f) == RadarArrayTopology.RotatingPhasedArray,
                "Rotatable mount must never resolve to SingleFixedFace");
            Assert(RadarAntennaMath.ResolveEffectiveTopology(in f22, false, false, 360f) == RadarArrayTopology.RotatingPhasedArray,
                "360-deg land SAM must resolve to RotatingPhasedArray");
            RadarAntennaMath.ComputeArcWidthAndCenter(135f, -135f, out float arcW, out float arcC);
            Assert(MathF.Abs(arcW - 90f) < 0.01f && MathF.Abs(MathF.Abs(arcC) - 180f) < 0.01f,
                $"Wrap-around 135,-135 must give width=90, center=180; got {arcW:F1}, {arcC:F1}");
        }

        private static void TestElevationEnvelopeAndZenith()
        {
            Vec3 origin = new Vec3(0f, 0f, 0f);
            Vec3 fwd = new Vec3(0f, 0f, 1f);
            Vec3 up = new Vec3(0f, 1f, 0f);
            float distU = 5f * SpearUnits.UnityPerNmi;

            var mech2D = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.Mti, RfBand.L);
            var m40 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mech2D, origin, DirFromAzEl(0f, 40f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 2f, RadarTargetDomain.Airborne, false, true, true);
            var m48 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mech2D, origin, DirFromAzEl(0f, 48f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 2f, RadarTargetDomain.Airborne, false, true, true);
            var m56 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mech2D, origin, DirFromAzEl(0f, 56f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 2f, RadarTargetDomain.Airborne, false, true, true);
            var mNeg = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mech2D, origin, DirFromAzEl(0f, -30f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 2f, RadarTargetDomain.Airborne, false, true, true);
            Assert(MathF.Abs(m40.ElevationMultiplier - 1f) < 0.01f, "2D dish at 40 deg should be 1.00");
            Assert(m48.ElevationMultiplier < 0.70f && m48.ElevationMultiplier > 0.45f, $"2D dish at 48 deg should taper, got {m48.ElevationMultiplier:F3}");
            Assert(m56.IsHardBlind && m56.IsInZenithBlindCone, "2D dish at 56 deg must be zenith blind");
            Assert(MathF.Abs(mNeg.ElevationMultiplier - 1f) < 1e-4f && !mNeg.IsHardBlind, "Non-AWACS negative look-down must never be zenith-clipped");

            // AWACS symmetric +/- 20..30 deg across ALL combat domains (incl. SurfaceVessel underneath) vs MPA exemption
            var awacs = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.EarlyPulseDoppler, RfBand.Uhf, isAwacs: true);
            var awNeg32 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in awacs, origin, DirFromAzEl(0f, -32f) * distU,
                fwd, up, fwd, true, true, -181f, 181f, 91f, 5f, RadarTargetDomain.Airborne, false, true, true);
            var awShipUnder = RadarAntennaMath.EvaluateAntennaGainAndElevation(in awacs, origin, DirFromAzEl(0f, -60f) * distU,
                fwd, up, fwd, true, true, -181f, 181f, 91f, 5f, RadarTargetDomain.SurfaceVessel, false, true, true);
            var shipNeg = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mech2D, origin, DirFromAzEl(0f, -30f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 91f, 2f, RadarTargetDomain.SurfaceVessel, false, true, true);
            Assert(awNeg32.IsHardBlind && awNeg32.IsInZenithBlindCone, "AWACS at -32 deg underbelly must be zenith blind");
            Assert(awShipUnder.IsHardBlind && awShipUnder.IsInZenithBlindCone, "AWACS looking straight down (-60 deg) at SurfaceVessel must be underbelly zenith blind");
            Assert(!shipNeg.IsHardBlind && MathF.Abs(shipNeg.ElevationMultiplier - 1f) < 1e-4f, "Non-AWACS ship radar looking down at SurfaceVessel must stay 1.00");

            var mpaAwacs = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.Mti, RfBand.X,
                isAwacs: true, isMaritimePeriscopeOptimized: true);
            var mpaNeg32 = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mpaAwacs, origin, DirFromAzEl(0f, -32f) * distU,
                fwd, up, fwd, true, true, -181f, 181f, 91f, 3f, RadarTargetDomain.Airborne, false, true, true);
            Assert(!mpaNeg32.IsHardBlind, "MPA belly radome must be exempt from AWACS underbelly blind cone");

            // Combined horizontal + zenith blind must still report IsInZenithBlindCone = true
            var erieye = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.S,
                isAwacs: true, arrayTopology: RadarArrayTopology.SideLookingDual);
            var both = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye, origin, DirFromAzEl(0f, 40f) * distU,
                fwd, up, fwd, true, false, -181f, 181f, 91f, 1f, RadarTargetDomain.Airborne, false, true, true);
            Assert(both.IsHardBlind && both.IsInForeAftBlindZone && both.IsInZenithBlindCone,
                "Combined horizontal + zenith blind must set BOTH flags");

            // Tighter vertical ViewArc clamp must never produce NaN
            var tightArc = RadarAntennaMath.EvaluateAntennaGainAndElevation(in mech2D, origin, DirFromAzEl(0f, 35f) * distU,
                fwd, up, fwd, false, true, -181f, 181f, 30f, 2f, RadarTargetDomain.Airborne, false, true, true);
            Assert(float.IsFinite(tightArc.ElevationMultiplier) && tightArc.IsInZenithBlindCone,
                "Tighter vertical ViewArc (30 deg) must clamp cleanly without NaN");
        }

        private static void TestAntennaWeatherOrdering()
        {
            var p = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.Ku,
                arrayTopology: RadarArrayTopology.SingleFixedFace);
            var storm = EnvironmentSnapshot.FromSeaState(5, isRaining: true, clouds: CloudCoverKind.Overcast, cloudTopMeters: 3000f);
            Vec3 sPos = new Vec3(0f, 50f * SpearUnits.UnityPerMeter, 0f);
            Vec3 tPos = new Vec3(10f * SpearUnits.UnityPerNmi, 200f * SpearUnits.UnityPerMeter, 0f);
            Vec3 tVel = new Vec3(-300f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);

            var ant = new AntennaEval(0.64f, 1f, 60f, 0.5f, 2f, false, false, false, true);
            var resBefore = RadarPropagationMath.Evaluate(in p, in storm, sPos, tPos, tVel, 200f, 10f, -1f, 10f, false,
                RadarTargetDomain.Airborne, 1, 2, 120000f, 120000f, false, true, true, true, true, in ant);
            var resPost = RadarPropagationMath.Evaluate(in p, in storm, sPos, tPos, tVel, 200f, 10f, -1f, 10f, false,
                RadarTargetDomain.Airborne, 1, 2, 120000f, 120000f, false, true, true, true, true);
            Assert(resBefore.WeatherMultiplier > resPost.WeatherMultiplier + 0.01f,
                $"Applying scan loss before Lambert-W rain must give higher weather mult ({resBefore.WeatherMultiplier:F3} vs {resPost.WeatherMultiplier:F3})");

            var blindAnt = new AntennaEval(0f, 0f, 80f, 80f, 4f, true, false, true, true);
            var blindRes = RadarPropagationMath.Evaluate(in p, in storm, sPos, tPos, tVel, 200f, 10f, -1f, 10f, false,
                RadarTargetDomain.Airborne, 1, 2, 120000f, 120000f, false, true, true, true, true, in blindAnt);
            Assert(blindRes.FinalRangeMeters == 0f && blindRes.IsHardAntennaBlind && blindRes.IsInZenithBlindCone,
                "Hard blind antenna eval must short-circuit FinalRangeMeters to 0");
        }

        private static void TestScanCadenceAndConfirm()
        {
            var mechSearch = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.Mti, RfBand.L);
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in mechSearch, false, 0f, false, 1f) - 4.0f) < 0.01f,
                "RPM=0 mechanical Search must fall back to 4.0 s");
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in mechSearch, false, 12f, false, 1f) - 12.0f) < 0.01f,
                "Mechanical Search with OODA OFF must keep physical 12 s period");
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in mechSearch, false, 20f, true, 2.0f) - 30.0f) < 0.01f,
                "Sweep period must clamp at 30.0 s");
            Assert(RadarAntennaMath.RequiresTwoSweepConfirm(in mechSearch, false, false),
                "Mechanical rotating Search must require 2-sweep confirm");

            var rotPa = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.S,
                arrayTopology: RadarArrayTopology.RotatingPhasedArray);
            var rotMpa = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.X,
                isMaritimePeriscopeOptimized: true, arrayTopology: RadarArrayTopology.RotatingPhasedArray);
            Assert(!RadarAntennaMath.RequiresTwoSweepConfirm(in rotPa, false, true),
                "Rotating AESA must confirm on 1 sweep");
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in rotMpa, true, 0f, false, 1f) - 2.0f) < 0.01f,
                "Seaspray/MPA RotatingPhasedArray DirectedSearch must fall back to 2.0 s");

            var fourFaceAesa = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.S,
                arrayTopology: RadarArrayTopology.FourFaceFixed);
            var fourFacePesa = RadarProfile.Create(RadarAntennaKind.Pesa, RadarSignalClass.EarlyPulseDoppler, RfBand.S,
                arrayTopology: RadarArrayTopology.FourFaceFixed);
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in fourFaceAesa, false, 10f, false, 1f) - 1.5f) < 0.01f,
                "FourFaceFixed AESA authored as Search must use 1.5 s electronic revisit");
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in fourFacePesa, true, 0f, false, 1f) - 2.0f) < 0.01f,
                "FourFaceFixed PESA must use 2.0 s electronic revisit");

            var mechFighter = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.EarlyPulseDoppler, RfBand.X);
            Assert(MathF.Abs(RadarAntennaMath.ResolveEffectiveSweepPeriod(in mechFighter, true, 0f, false, 1f) - 3.5f) < 0.01f,
                "Mechanical fighter DirectedSearch must use 3.5 s bar-scan frame");
            Assert(!RadarAntennaMath.RequiresTwoSweepConfirm(in mechFighter, true, false),
                "Mechanical fighter DirectedSearch with OODA OFF uses 1-sweep raw paint");
            Assert(RadarAntennaMath.RequiresTwoSweepConfirm(in mechFighter, true, true),
                "Mechanical fighter DirectedSearch with OODA ON requires 2-sweep confirm");
        }

        private static void TestAntennaExternalOverrides(RadarProfileCatalog catalog)
        {
            string ini = "[Radar:Custom_Antenna_Upgrade]\n" +
                "AntennaKind=Aesa\n" +
                "ArrayTopology=FourFaceFixed\n" +
                "FaceAzimuthOffsetDeg=45\n" +
                "FaceCantDeg=15\n" +
                "ElevationRollOffStartDeg=72\n" +
                "MaxElevationDeg=83\n" +
                "NominalSweepPeriodSec=1.2\n" +
                "UsesSingleSweepConfirm=true\n";
            var sum = RadarExternalProfileParser.ParseAndApply(
                catalog,
                new[] { new RadarExternalIniSource("testMod", "radar_profiles.ini", ini) },
                allowOverrides: true,
                modsScanned: 1);
            Assert(sum.ProfilesApplied == 1 && sum.Warnings.Count == 0, $"Expected 1 clean antenna override, got {sum}");
            var p = catalog.Classify("Custom_Antenna_Upgrade", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2f, 300f, false);
            Assert(p.Antenna == RadarAntennaKind.Aesa && p.ArrayTopology == RadarArrayTopology.FourFaceFixed &&
                MathF.Abs(p.FaceAzimuthOffsetDeg - 45f) < 0.1f && MathF.Abs(p.MaxElevationDeg - 83f) < 0.1f &&
                MathF.Abs(p.NominalSweepPeriodSec - 1.2f) < 0.01f && p.ConfirmMode == RadarConfirmMode.SingleSweep,
                "External antenna overrides must all apply cleanly");

            // Changing AntennaKind alone must re-derive defaults (no Mechanical2D 55 deg cap left behind!).
            string iniRederive = "[Radar:Custom_Rederive]\nAntennaKind=Aesa\n";
            RadarExternalProfileParser.ParseAndApply(
                catalog,
                new[] { new RadarExternalIniSource("testMod", "r2.ini", iniRederive) },
                allowOverrides: true,
                modsScanned: 1);
            var rd = catalog.Classify("Custom_Rederive", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 5f, 300f, false);
            Assert(rd.ArrayTopology == RadarArrayTopology.RotatingPhasedArray && rd.MaxElevationDeg >= 78f,
                $"Re-deriving Aesa override must upgrade topology and elevation cap, got {rd.ArrayTopology}/{rd.MaxElevationDeg:F0}");

            // Signal/Band-only partial overrides must preserve existing FaceAzimuthOffsetDeg, FaceCantDeg, and BMD MaxElevationDeg!
            string iniPartial = "[Radar:SPY-1A]\nSignalClass=ModernDigitalPd\n" +
                "[Radar:eu_SPY-6(V1)]\nBand=S-Band\n" +
                "[Radar:Custom_FourFace_Default]\nArrayTopology=FourFaceFixed\n";
            RadarExternalProfileParser.ParseAndApply(
                catalog,
                new[] { new RadarExternalIniSource("testMod", "r3.ini", iniPartial) },
                allowOverrides: true,
                modsScanned: 1);
            var spy1aMod = catalog.Classify("SPY-1A", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.7f, 463f, false);
            Assert(spy1aMod.SignalClass == RadarSignalClass.ModernDigitalPd &&
                MathF.Abs(spy1aMod.FaceAzimuthOffsetDeg - 45f) < 0.1f &&
                MathF.Abs(spy1aMod.FaceCantDeg - 15f) < 0.1f &&
                MathF.Abs(spy1aMod.MaxElevationDeg - 80f) < 0.1f,
                $"SignalClass-only override on SPY-1A must preserve 45 deg/15 deg/80 deg, got {spy1aMod.FaceAzimuthOffsetDeg}/{spy1aMod.FaceCantDeg}/{spy1aMod.MaxElevationDeg}");
            var spy6BmdMod = catalog.Classify("eu_SPY-6(V1)", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 1.3f, 1163f, false);
            Assert(MathF.Abs(spy6BmdMod.MaxElevationDeg - 83f) < 0.1f && MathF.Abs(spy6BmdMod.FaceAzimuthOffsetDeg - 45f) < 0.1f,
                $"Band-only override on SPY-6(V1) must preserve 83 deg BMD ceiling & 45 deg offset, got {spy6BmdMod.MaxElevationDeg}/{spy6BmdMod.FaceAzimuthOffsetDeg}");
            var ffDefault = catalog.Classify("Custom_FourFace_Default", RfBand.S, 0.10f, false, true, true, false, 0f, 1f, 2f, 300f, false);
            Assert(MathF.Abs(ffDefault.FaceAzimuthOffsetDeg - 45f) < 0.1f && MathF.Abs(ffDefault.FaceCantDeg - 15f) < 0.1f,
                $"Topology override to FourFaceFixed without offset must default to 45 deg/15 deg, got {ffDefault.FaceAzimuthOffsetDeg}/{ffDefault.FaceCantDeg}");

            catalog.ResetExternalEntries();
        }

        private static void TestTrackUncertaintyAnd2DAltitude()
        {
            var aesa = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.S, is3D: true);
            var pesa = RadarProfile.Create(RadarAntennaKind.Pesa, RadarSignalClass.ModernDigitalPd, RfBand.S, is3D: true);
            var mech3D = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.EarlyPulseDoppler, RfBand.S, is3D: true);
            var mech2D = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.Mti, RfBand.L, is3D: false);
            var fcr = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.ModernDigitalPd, RfBand.X, is3D: true);

            float d100 = 100f * 1852f;
            float rClear = 180f * 1852f;
            float rJammed = 110f * 1852f;

            var rAesa = RadarTrackingMath.EvaluateTrackUncertainty(in aesa, false, false, 0f, true, d100, rClear, rClear, 1.5f, 1.5f, 60f, false, 0f, 0f);
            var rPesa = RadarTrackingMath.EvaluateTrackUncertainty(in pesa, false, false, 0f, true, d100, rClear, rClear, 1.8f, 1.8f, 60f, false, 0f, 0f);
            var rM3 = RadarTrackingMath.EvaluateTrackUncertainty(in mech3D, false, false, 0f, true, d100, rClear, rClear, 2.0f, 2.0f, 120f, false, 0f, 0f);
            var rM2 = RadarTrackingMath.EvaluateTrackUncertainty(in mech2D, false, false, 0f, true, d100, rClear, rClear, 3.3f, 3.3f, 200f, false, 0f, 0f);

            // Monotonic accuracy hierarchy: AESA < PESA < Mechanical3D < Mechanical2D
            Assert(rAesa.SigmaThetaDeg < rPesa.SigmaThetaDeg && rPesa.SigmaThetaDeg < rM3.SigmaThetaDeg && rM3.SigmaThetaDeg < rM2.SigmaThetaDeg,
                $"Expected AESA < PESA < Mech3D < Mech2D bearing sigma; got {rAesa.SigmaThetaDeg:F3}, {rPesa.SigmaThetaDeg:F3}, {rM3.SigmaThetaDeg:F3}, {rM2.SigmaThetaDeg:F3}");

            // Linear 1-sigma direct ECS output (no squaring)
            Assert(MathF.Abs(rM2.EcsBearingErrorDeg - rM2.SigmaThetaDeg) < 1e-5f && MathF.Abs(rM2.EcsRangeErrorMeters - rM2.SigmaRangeMeters) < 1e-3f,
                "Search track ECS outputs must be linear 1-sigma values");

            // EW noise jamming widens both bearing and range uncertainty
            var rM2Jam = RadarTrackingMath.EvaluateTrackUncertainty(in mech2D, false, false, 0f, true, d100, rClear, rJammed, 3.3f, 3.3f, 200f, true, 0f, 0f);
            Assert(rM2Jam.SigmaThetaDeg > rM2.SigmaThetaDeg && rM2Jam.SigmaRangeMeters > rM2.SigmaRangeMeters && rM2Jam.SnrEff < rM2.SnrEff,
                "EW noise jamming must reduce SNR and widen bearing & range uncertainty");

            // Active FCR non-singular crisp lock vs coasting expansion
            float d25 = 25f * 1852f;
            var fcrLock = RadarTrackingMath.EvaluateTrackUncertainty(in fcr, true, false, 0f, true, d25, 45f * 1852f, 45f * 1852f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            var fcrCoastMid = RadarTrackingMath.EvaluateTrackUncertainty(in fcr, true, true, 0.5f, true, d25, 45f * 1852f, 45f * 1852f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            var fcrCoastEnd = RadarTrackingMath.EvaluateTrackUncertainty(in fcr, true, true, 1.0f, true, d25, 45f * 1852f, 45f * 1852f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            Assert(fcrLock.IsCrispLock && fcrLock.EcsBearingErrorDeg > 0f && fcrLock.EcsBearingErrorDeg <= 1e-3f && fcrLock.EcsRangeErrorMeters == 2.0f,
                "Active undamaged FCR lock must emit non-singular crisp floors");
            Assert(!fcrCoastMid.IsCrispLock && fcrCoastEnd.SigmaThetaDeg > fcrCoastMid.SigmaThetaDeg && fcrCoastEnd.SigmaRangeMeters > fcrCoastMid.SigmaRangeMeters,
                "FCR coast must expand uncertainty progressively across coast window");

            // Close-range crisp-pin guard (6 nmi jammed/coasting stays > 100 m VPU variance threshold)
            float d6 = 6f * 1852f;
            var fcrCloseCoast = RadarTrackingMath.EvaluateTrackUncertainty(in fcr, true, true, 0.8f, true, d6, 20f * 1852f, 20f * 1852f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            float vpuCross = d6 * MathF.Sqrt(fcrCloseCoast.EcsBearingErrorDeg) * (MathF.PI / 180f) / 3.464f;
            Assert(vpuCross * vpuCross > 10000f || fcrCloseCoast.EcsRangeErrorMeters > 10000f,
                $"Close-range coasting FCR must break VehiclePositionUpdate 100m crisp pin; got crossVpu={vpuCross:F1}m");

            // Fire-safe ceilings (unjammed <= 4500m cross / 1500m range; jammed <= 9000m cross / 3500m range)
            float d200 = 200f * 1852f;
            var extremeUnjam = RadarTrackingMath.EvaluateTrackUncertainty(in mech2D, false, false, 0f, true, d200, d200, d200, 12f, 12f, 1200f, false, 0f, 0f);
            float unjamCross = d200 * extremeUnjam.SigmaThetaDeg * (MathF.PI / 180f);
            Assert(unjamCross <= RadarTrackingMath.UnjammedMaxCrossMeters + 1f && extremeUnjam.SigmaRangeMeters <= RadarTrackingMath.UnjammedMaxRangeMeters + 0.1f,
                $"Unjammed fire-safe ceiling exceeded: cross={unjamCross:F0}m rng={extremeUnjam.SigmaRangeMeters:F0}m");

            // Vanilla damage floor preservation
            var damaged = RadarTrackingMath.EvaluateTrackUncertainty(in aesa, true, false, 0f, true, d25, 60f * 1852f, 60f * 1852f, 1.0f, 1.0f, 30f, false, 10f, 10f * 1851.9999f);
            Assert(!damaged.IsCrispLock && damaged.EcsBearingErrorDeg >= 10f && damaged.EcsRangeErrorMeters >= 18500f,
                "Damaged radar must preserve vanilla damage linear floors");

            // True 2D vs 3D altitude hierarchy
            Assert(!rM2.Has3DAltitude && rM2.AltitudeSigmaMeters == 0f, "2D airborne search track must omit 3D altitude");
            var rM2Ship = RadarTrackingMath.EvaluateTrackUncertainty(in mech2D, false, false, 0f, false, d25, rClear, rClear, 3.3f, 3.3f, 200f, false, 0f, 0f);
            Assert(rM2Ship.Has3DAltitude && rM2Ship.AltitudeSigmaMeters == 0f, "Surface vessel target must never be 2D altitude-masked");
            var fcrAlt = RadarTrackingMath.EvaluateTrackUncertainty(in fcr, true, false, 0f, true, d25, 45f * 1852f, 45f * 1852f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            var aesaAlt = RadarTrackingMath.EvaluateTrackUncertainty(in aesa, false, false, 0f, true, d25, rClear, rClear, 1.5f, 1.5f, 60f, false, 0f, 0f);
            var m3Alt = RadarTrackingMath.EvaluateTrackUncertainty(in mech3D, false, false, 0f, true, d25, rClear, rClear, 2.0f, 2.0f, 120f, false, 0f, 0f);
            Assert(fcrAlt.AltitudeSigmaMeters < aesaAlt.AltitudeSigmaMeters && aesaAlt.AltitudeSigmaMeters < m3Alt.AltitudeSigmaMeters,
                $"Expected 3D alt sigma FCR < AESA < Mech3D; got {fcrAlt.AltitudeSigmaMeters:F1}, {aesaAlt.AltitudeSigmaMeters:F1}, {m3Alt.AltitudeSigmaMeters:F1}");

            // Deterministic sweep-bucketed altitude offset: stable within bucket, bounded to +/- 0.7 * sigma
            float o1 = RadarTrackingMath.ComputeDeterministicAltitudeOffsetMeters(42, 7, 10.1, 4.0f, 200f);
            float o2 = RadarTrackingMath.ComputeDeterministicAltitudeOffsetMeters(42, 7, 11.9, 4.0f, 200f);
            Assert(o1 == o2 && MathF.Abs(o1) <= 140.01f, "Altitude offset must be deterministic within sweep bucket and bounded");

            // NaN/Infinity safety
            var nanTr = RadarTrackingMath.EvaluateTrackUncertainty(in aesa, false, false, float.NaN, true, float.NaN, float.PositiveInfinity, float.NaN, float.NaN, float.NaN, float.NaN, false, float.NaN, float.NaN);
            Assert(float.IsFinite(nanTr.SigmaThetaDeg) && float.IsFinite(nanTr.SigmaRangeMeters) && float.IsFinite(nanTr.AltitudeSigmaMeters),
                "RadarTrackingMath must sanitize NaN/Inf inputs cleanly");

            // Regression (Pitfall #75): PlotRadar evaluates boresight-azimuth peak range (enableArrayScanLoss=false)
            // while keeping AWACS +/- 30 deg zenith/nadir cone active on SideLookingDual (Erieye_ER).
            var erieye = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.S,
                isAwacs: true, is3D: true, arrayTopology: RadarArrayTopology.SideLookingDual);
            var eriGraphFlat = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye,
                new Vec3(0f, 0f, 0f), DirFromAzEl(0f, 0f) * (10f * SpearUnits.UnityPerNmi),
                new Vec3(0f, 0f, 1f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f),
                true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne,
                isRangeEstimate: true, enableArrayScanLoss: false, enableElevationEnvelope: true);
            var eriGraphNadir = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye,
                new Vec3(0f, 0f, 0f), DirFromAzEl(0f, -35f) * (10f * SpearUnits.UnityPerNmi),
                new Vec3(0f, 0f, 1f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f),
                true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne,
                isRangeEstimate: true, enableArrayScanLoss: false, enableElevationEnvelope: true);
            var eriGraphZenith = RadarAntennaMath.EvaluateAntennaGainAndElevation(in erieye,
                new Vec3(0f, 0f, 0f), DirFromAzEl(0f, 35f) * (10f * SpearUnits.UnityPerNmi),
                new Vec3(0f, 0f, 1f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f),
                true, false, -181f, 181f, 91f, 1.0f, RadarTargetDomain.Airborne,
                isRangeEstimate: true, enableArrayScanLoss: false, enableElevationEnvelope: true);
            Assert(MathF.Abs(eriGraphFlat.ScanLossMultiplier - 1f) < 1e-4f && !eriGraphFlat.IsInForeAftBlindZone,
                "PlotRadar boresight-azimuth eval must not blind Erieye_ER at 0 deg az/el");
            Assert(eriGraphNadir.IsInZenithBlindCone && eriGraphZenith.IsInZenithBlindCone,
                "PlotRadar must still enforce Erieye_ER +/-30 deg AWACS zenith/nadir cones");

            // Regression (Pitfall #77/#78): Slaved illuminator (AN/SPG-62) emits crisp 3D [DL CUE]-ready uncertainty.
            var spg62 = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.ModernDigitalPd, RfBand.X,
                isSlavedIlluminator: true, is3D: true);
            var slavedTr = RadarTrackingMath.EvaluateTrackUncertainty(in spg62, true, false, 0f, true, d25, d25 * 1.5f, d25 * 1.5f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            Assert(slavedTr.IsCrispLock && slavedTr.Has3DAltitude && float.IsFinite(slavedTr.SigmaThetaDeg) && slavedTr.SigmaThetaDeg > 0f && slavedTr.SigmaThetaDeg <= 0.1f,
                $"Slaved illuminator must emit crisp 3D uncertainty <= 0.1 deg, got {slavedTr.SigmaThetaDeg:F3}");

            // Regression (Pitfall #96): Visual-backup launch guidance penalty isolation guard.
            Assert(!RadarTrackingMath.ShouldIsolateGuidancePenalty(0f, 0f),
                "Normal radar-cued launch (0 -> 0) must not allocate a cloned AmmunitionParameters");
            Assert(RadarTrackingMath.ShouldIsolateGuidancePenalty(0f, 0.2f),
                "Visual-backup launch (0 -> 0.2) must isolate guidance penalty onto per-missile clone");
            Assert(RadarTrackingMath.ShouldIsolateGuidancePenalty(0.15f, 0f),
                "Tuned magazine baseline (0.15) with radar-cued launch (0) must isolate so magazine keeps baseline");
            Assert(!RadarTrackingMath.ShouldIsolateGuidancePenalty(0.2f, 0.2f),
                "Matching non-zero penalty (0.2 -> 0.2) needs no redundant clone");
            Assert(!RadarTrackingMath.ShouldIsolateGuidancePenalty(0f, float.NaN),
                "NaN launch penalty must not trigger clone");
            Assert(!RadarTrackingMath.ShouldIsolateGuidancePenalty(0f, float.PositiveInfinity),
                "Infinite launch penalty must not trigger clone");
            Assert(RadarTrackingMath.ShouldIsolateGuidancePenalty(float.NaN, 0.2f),
                "NaN magazine penalty must sanitize to 0 baseline and isolate finite 0.2 launch penalty");

            // Regression (Pitfall #97): MapUnitViewModel 2D altitude line stripping (localized + trailing mod lines + zero-GC no-op).
            Assert(RadarTrackingMath.TryStripMapAltitudeLine("35.00 nm (R)\nAlt: 0 ft", "Alt:", out string s1) && s1 == "35.00 nm (R)",
                $"Expected '35.00 nm (R)', got '{s1}'");
            Assert(RadarTrackingMath.TryStripMapAltitudeLine("35.00 nm (R)\nAlt: 0 ft\nCPA: 0.0 nm in 30s", "Alt:", out string s2) && s2 == "35.00 nm (R)\nCPA: 0.0 nm in 30s",
                $"Must preserve trailing mod lines after stripped Alt line, got '{s2}'");
            Assert(RadarTrackingMath.TryStripMapAltitudeLine("\nAlt: 0 ft", "Alt:", out string s3) && s3 == string.Empty,
                $"Leading-newline-only Alt line must strip to empty string, got '{s3}'");
            Assert(RadarTrackingMath.TryStripMapAltitudeLine("\nAlt: 0 ft\nCPA: 1.2 nm", "Alt:", out string s4) && s4 == "CPA: 1.2 nm",
                $"Leading-newline Alt line before CPA must strip without stray leading newline, got '{s4}'");
            Assert(RadarTrackingMath.TryStripMapAltitudeLine("Alt: 0 ft\nCPA: 1.2 nm", "Alt:", out string s5) && s5 == "CPA: 1.2 nm",
                $"Index-0 Alt line before CPA must strip cleanly, got '{s5}'");
            Assert(RadarTrackingMath.TryStripMapAltitudeLine("12.40 nm \nВысота: 0 фт", "Высота:", out string s6) && s6 == "12.40 nm ",
                $"Localized altitude prefix must strip cleanly, got '{s6}'");
            Assert(!RadarTrackingMath.TryStripMapAltitudeLine("35.00 nm (R)\nCPA: 0.0 nm in 30s", "Alt:", out string s7) && s7 == "35.00 nm (R)\nCPA: 0.0 nm in 30s",
                "String without Alt line must return false untouched");
            Assert(!RadarTrackingMath.TryStripMapAltitudeLine(string.Empty, null, out _),
                "Empty string with null prefix must return false safely");

            // Regression (Pitfall #98): Workshop fake-radar IRST and synthetic datalink/GPS/pod helper bypasses.
            string[] expectedBypassed =
            {
                "eu_IRST", "IRST", "J-15_IRST", "PASEO-XLR", "EOMS", "eu_leonardo_dss",
                "eu_AEGIS_BL5", "eu_AEGIS_BL9", "eu_AEGIS_BL10",
                "GuidancePod", "GuidancePodNoAlignment", "Su-57GuidancePodNoAlignment", "GuidancePodKh-59",
                "Link-16_Receiver", "GPS", "GPS_Receiver", "eu_GPS_Receiver", "GPS_Link", "ROC_F16V_GPSLink",
                "GLONASS", "BeiDou", "CMRC_Radio", "FAMM_Link", "FAMM_GroundLink",
                "DD115_TacticalDatalink", "FFM_Missile_Datalink_Proxy", "IFF_Transponder_NATO"
            };
            for (int i = 0; i < expectedBypassed.Length; i++)
            {
                Assert(RadarProfileCatalog.IsSyntheticOrNonRadarHelper(expectedBypassed[i]),
                    $"Workshop helper '{expectedBypassed[i]}' must be bypassed as synthetic/non-radar");
            }
            string[] expectedRealRadars =
            {
                "SPS-40", "SPS-49", "SPS-48E", "SPY-1A", "SPG-62", "eu_SPY-6(V1)", "eu_SAMPSON",
                "eu_smart_l_S1850M", "AN/APG-81", "Captor-E", "Erieye_ER", "AEWC_MESA", "Head_Net_C",
                "Top_Steer", "Type_382", "LJG-346A", "LJQ-368", "Seaspray_7500E"
            };
            for (int i = 0; i < expectedRealRadars.Length; i++)
            {
                Assert(!RadarProfileCatalog.IsSyntheticOrNonRadarHelper(expectedRealRadars[i]),
                    $"Real radar '{expectedRealRadars[i]}' must NOT be falsely bypassed");
            }
        }

        private static void TestWorkshopCatalogAndHeuristics(RadarProfileCatalog catalog)
        {
            // Real-world 3D ship search radars previously misclassified as Mechanical2D (Is3D=False).
            var headNetC = catalog.Classify("Head_Net_C", RfBand.L, 0.20f, false, false, true, false, 0f, 1f, 0.8f, 300f, false);
            Assert(headNetC.Antenna == RadarAntennaKind.Mechanical3D && headNetC.Is3D,
                $"Head_Net_C must be Mechanical3D/Is3D=true, got {headNetC.ToShortBadge()} is3D={headNetC.Is3D}");

            var topSteer = catalog.Classify("Top_Steer", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 4.1f, 300f, false);
            Assert(topSteer.Antenna == RadarAntennaKind.Mechanical3D && topSteer.Is3D,
                $"Top_Steer (MR-710 Fregat) must be Mechanical3D/Is3D=true, got {topSteer.ToShortBadge()} is3D={topSteer.Is3D}");

            var type382 = catalog.Classify("Type_382", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 0.25f, 300f, false);
            Assert(type382.Antenna == RadarAntennaKind.Mechanical3D && type382.Is3D && type382.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"Type_382 must be Mechanical3D/ModernDigitalPd/Is3D=true, got {type382.ToShortBadge()} is3D={type382.Is3D}");

            var type382P = catalog.Classify("Type 382 (P2027)", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 0.25f, 300f, false);
            Assert(type382P.Antenna == RadarAntennaKind.Mechanical3D && type382P.Is3D && type382P.SignalClass == RadarSignalClass.ModernDigitalPd,
                $"Type 382 (P2027) must be Mechanical3D/ModernDigitalPd/Is3D=true, got {type382P.ToShortBadge()} is3D={type382P.Is3D}");

            var headNetA = catalog.Classify("Head_Net_A", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 10.0f, 200f, false);
            Assert(headNetA.Antenna == RadarAntennaKind.Mechanical2D && !headNetA.Is3D,
                $"Head_Net_A must remain Mechanical2D/Is3D=false, got {headNetA.ToShortBadge()} is3D={headNetA.Is3D}");

            var klc5 = catalog.Classify("KLC-5", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 1.0f, 650f, true);
            Assert(klc5.Antenna == RadarAntennaKind.Aesa && klc5.SignalClass == RadarSignalClass.ModernDigitalPd &&
                klc5.Is3D && klc5.IsAwacs && klc5.ArrayTopology == RadarArrayTopology.ThreeFaceFixed &&
                MathF.Abs(klc5.MaxElevationDeg - 30f) < 0.01f,
                $"KLC-5 (KJ-500A) must be Aesa/ModernDigitalPd/3D/AWACS/ThreeFaceFixed/30deg, got {klc5.ToShortBadge()} topo={klc5.ArrayTopology} maxEl={klc5.MaxElevationDeg}");

            // Verify leading-dot float parsing in embedded 01_Radar_Profiles.csv (ROC_TJ_STIR_FCR BeamWidth=.9 -> 0.90).
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("SPEAR.Radar.Data.01_Radar_Profiles.csv");
            Assert(stream != null, "Embedded 01_Radar_Profiles.csv must exist for BeamWidth regression check");
            bool foundStir = false;
            using (var reader = new StreamReader(stream!))
            {
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.StartsWith("ROC_TJ_STIR_FCR,", StringComparison.Ordinal))
                    {
                        foundStir = line.Contains(",0.90,", StringComparison.Ordinal);
                        break;
                    }
                }
            }
            Assert(foundStir, "ROC_TJ_STIR_FCR must parse leading-dot BeamWidth=.9 as 0.90 in 01_Radar_Profiles.csv");

            // Unlisted Workshop heuristic consistency: never infer 3D solely from narrow beamwidth, and never pair Mechanical3D with Is3D=false.
            var unlistedNav = catalog.Classify("Workshop_XBand_Nav", RfBand.X, 0.03f, false, false, false, false, 0f, 1f, 1.2f, 40f, false);
            Assert(unlistedNav.Antenna == RadarAntennaKind.Mechanical2D && !unlistedNav.Is3D,
                $"Unlisted narrow-beam surface radar must stay Mechanical2D/Is3D=false, got {unlistedNav.ToShortBadge()} is3D={unlistedNav.Is3D}");

            var unlisted3D = catalog.Classify("Workshop_New_3D_Search", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2.0f, 250f, false);
            Assert(unlisted3D.Antenna == RadarAntennaKind.Mechanical3D && unlisted3D.Is3D,
                $"Unlisted 3D search radar must be Mechanical3D/Is3D=true, got {unlisted3D.ToShortBadge()} is3D={unlisted3D.Is3D}");

            // Workshop extreme RangeResolution (AN/APQ-173 = 13000 m) & BeamWidth (eu_SC = 30 deg) safe clamping.
            var extremeTr = RadarTrackingMath.EvaluateTrackUncertainty(in headNetA, false, false, 0f, true, 180f * 1852f, 200f * 1852f, 200f * 1852f, 30f, 30f, 13000f, false, 0f, 0f);
            Assert(float.IsFinite(extremeTr.SigmaThetaDeg) && extremeTr.SigmaThetaDeg > 0f &&
                float.IsFinite(extremeTr.SigmaRangeMeters) && extremeTr.SigmaRangeMeters > 0f &&
                extremeTr.SigmaRangeMeters <= RadarTrackingMath.JammedMaxRangeMeters,
                $"Extreme Workshop RangeResolution/BeamWidth must clamp cleanly; got brg={extremeTr.SigmaThetaDeg:F3} rng={extremeTr.SigmaRangeMeters:F1}");

            // Pass 4 audit across all 160 long-range Mechanical2D air-search rows: 3D, AESA, and genuine 2D checks.
            string[] mech3DNames =
            {
                "LJQ-381", "LJQ-381A", "Tin_Shield", "AN/TPS-27", "AN/FPS-6",
                "rfn_mr750", "rfn_mr760", "MR650", "k2_MR650", "MR850",
                "Type 984", "DRBI-10", "YLC-18"
            };
            foreach (string nm in mech3DNames)
            {
                var rp = catalog.Classify(nm, RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 1.5f, 300f, false);
                Assert(rp.Antenna == RadarAntennaKind.Mechanical3D && rp.Is3D,
                    $"{nm} must be Mechanical3D/Is3D=true, got {rp.ToShortBadge()} is3D={rp.Is3D}");
            }

            string[] rotAesaNames = { "LJQ-368", "LJQ-368 054B (P2027)", "LJQ-384" };
            foreach (string nm in rotAesaNames)
            {
                var rp = catalog.Classify(nm, RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 0.2f, 200f, false);
                Assert(rp.Antenna == RadarAntennaKind.Aesa && rp.SignalClass == RadarSignalClass.ModernDigitalPd &&
                    rp.Is3D && rp.ArrayTopology == RadarArrayTopology.RotatingPhasedArray,
                    $"{nm} must be Aesa/ModernDigitalPd/3D/RotatingPhasedArray, got {rp.ToShortBadge()} topo={rp.ArrayTopology}");
            }

            var type88 = catalog.Classify("Type88", RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 0.8f, 600f, true);
            Assert(type88.Antenna == RadarAntennaKind.Aesa && type88.SignalClass == RadarSignalClass.ModernDigitalPd &&
                type88.Is3D && type88.IsAwacs && type88.ArrayTopology == RadarArrayTopology.ThreeFaceFixed &&
                MathF.Abs(type88.MaxElevationDeg - 30f) < 0.01f,
                $"Type88 must be Aesa/ModernDigitalPd/3D/AWACS/ThreeFaceFixed/30deg, got {type88.ToShortBadge()} topo={type88.ArrayTopology} maxEl={type88.MaxElevationDeg}");

            string[] genuine2DNames = { "SPS-49", "AN/APS-145", "LW-08", "eu_ELM-2228S", "Straight_Flush_Search", "Pop_Group_Search", "MK-23_TAS" };
            foreach (string nm in genuine2DNames)
            {
                var rp = catalog.Classify(nm, RfBand.Uhf, 0.30f, false, false, true, false, 0f, 1f, 3.0f, 400f, nm.Contains("APS"));
                Assert(rp.Antenna == RadarAntennaKind.Mechanical2D && !rp.Is3D,
                    $"{nm} must remain Mechanical2D/Is3D=false, got {rp.ToShortBadge()} is3D={rp.Is3D}");
            }

            // Pass 5 audit across all 105 mid-range (40-150 km) Mechanical2D air-search rows.
            string[] midRange3DNames =
            {
                "Clam_Shell", "Cross_Sword_Search", "3R95M Yozh search (P2027)", "rfn_3r95m_SR", "Type277Q", "eu_Type_277Q"
            };
            foreach (string nm in midRange3DNames)
            {
                var rp = catalog.Classify(nm, RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 1.5f, 80f, false);
                Assert(rp.Antenna == RadarAntennaKind.Mechanical3D && rp.Is3D,
                    $"{nm} must be Mechanical3D/Is3D=true, got {rp.ToShortBadge()} is3D={rp.Is3D}");
            }

            string[] midRangeAesaNames = { "rfn_1l122", "ROC_TJ_SeaBee_Search", "HQ-11_Radar" };
            foreach (string nm in midRangeAesaNames)
            {
                var rp = catalog.Classify(nm, RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 1.5f, 60f, false);
                Assert(rp.Antenna == RadarAntennaKind.Aesa && rp.SignalClass == RadarSignalClass.ModernDigitalPd &&
                    rp.Is3D && rp.ArrayTopology == RadarArrayTopology.RotatingPhasedArray,
                    $"{nm} must be Aesa/ModernDigitalPd/3D/RotatingPhasedArray, got {rp.ToShortBadge()} topo={rp.ArrayTopology}");
            }

            // Pass 6 Core profile Is3D sync (Mechanical3D <-> Is3D).
            var m3Created = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.Mti, RfBand.S);
            Assert(m3Created.Is3D, "RadarProfile.Create(Mechanical3D) must set Is3D=true");
            var m2Override = m3Created.WithOverrides(antenna: RadarAntennaKind.Mechanical2D);
            Assert(!m2Override.Is3D, "WithOverrides(antenna: Mechanical2D) on non-targeting radar must clear Is3D");
            var m3Override = m2Override.WithOverrides(antenna: RadarAntennaKind.Mechanical3D);
            Assert(m3Override.Is3D, "WithOverrides(antenna: Mechanical3D) must set Is3D=true");

            // Pass 6 external profile parser: UTF-8 BOM, '#' comments, NATO & dual-band primary extraction.
            var parseCat = new RadarProfileCatalog();
            string bomIni = "\uFEFF[Radar:TestBom1] # inline hash\r\nBand = I/J-Band # comment\r\n[Radar:TestBom2]\nBand = E/F-Band\n[Radar:TestDual]\nBand = X-Band,Ku-Band\n";
            var parseSummary = RadarExternalProfileParser.ParseAndApply(parseCat, new[] { new RadarExternalIniSource("mod", "test.ini", bomIni) }, true);
            Assert(parseSummary.ProfilesApplied == 3 && parseSummary.Warnings.Count == 0,
                $"BOM/hash/NATO/dual-band external profile parse failed: applied={parseSummary.ProfilesApplied} warn={parseSummary.Warnings.Count}");
            Assert(parseCat.Classify("TestBom1", RfBand.Unknown, 0f, false, false, true, false, 0f, 1f, 2f, 100f, false).Band == RfBand.X &&
                parseCat.Classify("TestBom2", RfBand.Unknown, 0f, false, false, true, false, 0f, 1f, 2f, 100f, false).Band == RfBand.S &&
                parseCat.Classify("TestDual", RfBand.Unknown, 0f, false, false, true, false, 0f, 1f, 2f, 100f, false).Band == RfBand.X,
                "External parser NATO/dual-band normalization mismatch");

            // Pass 6 close-range crisp-pin guard (3.5 nmi = 6482 m coasting FCR must route to TMA while keeping SigmaThetaDeg <= 4.5 deg).
            float d35 = 3.5f * 1852f;
            var fcr35 = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.ModernDigitalPd, RfBand.X, is3D: true);
            var coast35 = RadarTrackingMath.EvaluateTrackUncertainty(in fcr35, true, true, 0.8f, true, d35, 20f * 1852f, 20f * 1852f, 1.0f, 1.0f, 30f, false, 0f, 0f);
            float vpuCross35 = d35 * MathF.Sqrt(coast35.EcsBearingErrorDeg) * (MathF.PI / 180f) / 3.464f;
            Assert(vpuCross35 * vpuCross35 > 10000f && coast35.SigmaThetaDeg <= RadarTrackingMath.JammedMaxThetaDeg + 1e-4f,
                $"Coasting FCR at 3.5 nmi must break VPU 100m crisp pin while capping physical sigma <= 4.5 deg; vpu={vpuCross35:F1}m sigma={coast35.SigmaThetaDeg:F2} ecs={coast35.EcsBearingErrorDeg:F2}");

            // Pass 6 catalog assertions: dual-band primary, 3D, AESA, topology, MPA, and AWACS.
            foreach (string nm in new[] { "AN/APG-66NZ", "M44", "M45", "eu_M44", "eu_M45" })
            {
                var rp = catalog.Classify(nm, RfBand.Unknown, 0f, false, false, true, false, 0f, 1f, 2f, 80f, true);
                Assert(rp.Band == RfBand.X, $"{nm} dual-band must normalize to primary X-Band, got {rp.Band}");
            }
            foreach (string nm in new[] { "5P-26 Pozitiv-M1 (P2027)", "MR-352 Pozitiv-M1.2 (P2027)", "rfn_5p26", "rfn_5p26m", "AN/SPS-50", "eu_columbus_mk3", "Scrum_Half_Search", "SPN-46", "spa_ARIES_PAR" })
            {
                var rp = catalog.Classify(nm, RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 1.5f, 80f, false);
                Assert(rp.Antenna == RadarAntennaKind.Mechanical3D && rp.Is3D, $"{nm} must be Mechanical3D/Is3D=true, got {rp.ToShortBadge()}");
            }
            foreach (string nm in new[] { "JZ-8_Pod_SAR_L", "Y-9DZ_SAR_L", "SAS_F-15EX", "SAS_F-35", "SAS_FA-18", "AN/APG-87", "Type_1493" })
            {
                var rp = catalog.Classify(nm, RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1.5f, 200f, true);
                Assert(rp.Antenna == RadarAntennaKind.Aesa && rp.ArrayTopology == RadarArrayTopology.SingleFixedFace,
                    $"{nm} must be Aesa/SingleFixedFace, got {rp.ToShortBadge()} topo={rp.ArrayTopology}");
            }
            foreach (string nm in new[] { "LJQ-36X", "spa_PRISMA_25X", "eu_SPEXER_2000_3D_MkIII_Naval" })
            {
                var rp = catalog.Classify(nm, RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1.5f, 100f, false);
                Assert(rp.Antenna == RadarAntennaKind.Aesa && rp.ArrayTopology == RadarArrayTopology.FourFaceFixed,
                    $"{nm} must be Aesa/FourFaceFixed, got {rp.ToShortBadge()} topo={rp.ArrayTopology}");
            }
            var klc3b = catalog.Classify("KLC-3B", RfBand.X, 0.03f, false, true, true, true, 0f, 1f, 1.5f, 120f, true);
            var klc3c = catalog.Classify("KLC-3C", RfBand.X, 0.03f, false, true, true, true, 0f, 1f, 1.5f, 120f, true);
            Assert(klc3b.Antenna == RadarAntennaKind.Pesa && klc3b.ArrayTopology == RadarArrayTopology.RotatingPhasedArray && klc3b.IsMaritimePeriscopeOptimized,
                $"KLC-3B must be Pesa/RotatingPhasedArray/MPA, got {klc3b.ToShortBadge()} topo={klc3b.ArrayTopology}");
            Assert(klc3c.Antenna == RadarAntennaKind.Aesa && klc3c.ArrayTopology == RadarArrayTopology.RotatingPhasedArray && klc3c.IsMaritimePeriscopeOptimized,
                $"KLC-3C must be Aesa/RotatingPhasedArray/MPA, got {klc3c.ToShortBadge()} topo={klc3c.ArrayTopology}");

            var ljg316a = catalog.Classify("LJG-316A", RfBand.X, 0.03f, false, true, true, false, 0f, 1f, 1.5f, 150f, false);
            Assert(ljg316a.Antenna == RadarAntennaKind.Aesa && ljg316a.ArrayTopology == RadarArrayTopology.RotatingPhasedArray,
                $"LJG-316A must be Aesa/RotatingPhasedArray, got {ljg316a.ToShortBadge()} topo={ljg316a.ArrayTopology}");
            foreach (string nm in new[] { "HQ-17_Search", "Scrum_Half2_Search" })
            {
                var rp = catalog.Classify(nm, RfBand.C, 0.055f, false, false, true, false, 0f, 1f, 1.0f, 30f, false);
                Assert(rp.Antenna == RadarAntennaKind.Pesa && rp.SignalClass == RadarSignalClass.ModernDigitalPd && rp.ArrayTopology == RadarArrayTopology.RotatingPhasedArray,
                    $"{nm} must be Pesa/ModernDigitalPd/RotatingPhasedArray, got {rp.ToShortBadge()} topo={rp.ArrayTopology}");
            }
            foreach (string nm in new[] { "E-700", "E-700M", "KLC-4", "Thorn EMI Skymaster" })
            {
                var rp = catalog.Classify(nm, RfBand.S, 0.10f, false, false, true, false, 0f, 1f, 2.0f, 400f, true);
                Assert(rp.IsAwacs && MathF.Abs(rp.MaxElevationDeg - 30f) < 0.01f,
                    $"{nm} must be AWACS with 30 deg zenith cone, got awacs={rp.IsAwacs} maxEl={rp.MaxElevationDeg}");
                if (nm == "KLC-4")
                    Assert(!rp.IsMaritimePeriscopeOptimized, "KLC-4 (Z-18JA AEW) must not be flagged IsMaritimePeriscopeOptimized");
            }
        }

        private static void TestPassiveChaffClutterAndShadowing()
        {
            float uPerM = SpearUnits.UnityPerMeter;
            float uPerKt = SpearUnits.UnityPerSecPerKnot;

            // 1. Exact 3D elevation-cone geometry (own-ship vs escort, no altitude shortcut).
            Vec3 shipPosM = new Vec3(0f, 25f, 0f);
            Vec3 cloudPosM = new Vec3(100f, 80f, 0f);
            Assert(RadarChaffMath.ComputeCloudElevationBoundsDeg(in shipPosM, in cloudPosM, 40f, out float botEl, out float topEl, out float dShip),
                "Own-ship cloud elevation bounds must succeed");
            Assert(MathF.Abs(dShip - 100f) < 0.01f && botEl > 8.4f && botEl < 8.7f && topEl > 43.3f && topEl < 43.7f,
                $"Expected own-ship cloud elevation [8.5, 43.5] deg, got [{botEl:F2}, {topEl:F2}]");

            // Verify 3D ray-ellipsoid intersection: with a compact rH=60m bloom at d_c=100m,
            // 33.6 deg hits cleanly while 63.4 deg misses completely (0 dB).
            PassiveChaffCloudSnapshot[] compactOwnCloud = new[]
            {
                new PassiveChaffCloudSnapshot(
                    1,
                    new Vec3(100f * uPerM, 80f * uPerM, 0f),
                    new Vec3(0f, 0f, 0f),
                    4200f, 4200f, 60f, 40f, 0.5f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 sPosU = new Vec3(0f, 25f * uPerM, 0f);
            Vec3 highHitPosU = new Vec3(15000f * uPerM, 10000f * uPerM, 0f); // ~33.6 deg
            Vec3 highMissPosU = new Vec3(5000f * uPerM, 10000f * uPerM, 0f); // ~63.4 deg
            float hitDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(compactOwnCloud, 1, in sPosU, in highHitPosU, RfBand.X);
            float missDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(compactOwnCloud, 1, in sPosU, in highMissPosU, RfBand.X);
            Assert(hitDb > 0.5f, $"Own-ship bloom must shadow 33.6 deg high-alt aircraft, got {hitDb:F2} dB");
            Assert(missDb == 0f, $"Compact own-ship bloom must miss 63.4 deg steep overhead target, got {missDb:F2} dB");

            // With a wider rH=120m bloom overhanging d_c=100m, steep forward 63.4 deg clips the near shoulder,
            // while an opposite-bearing target misses cleanly (true 3D ellipsoid, no 2D thin-screen shortcut).
            PassiveChaffCloudSnapshot[] ownCloud = new[]
            {
                new PassiveChaffCloudSnapshot(
                    1,
                    new Vec3(100f * uPerM, 80f * uPerM, 0f),
                    new Vec3(0f, 0f, 0f),
                    4200f, 4200f, 120f, 40f, 1.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 oppHighPosU = new Vec3(-5000f * uPerM, 10000f * uPerM, 0f);
            Assert(RadarChaffMath.EvaluateOneWayPathAttenuationDb(ownCloud, 1, in sPosU, in highMissPosU, RfBand.X) > 0f
                && RadarChaffMath.EvaluateOneWayPathAttenuationDb(ownCloud, 1, in sPosU, in oppHighPosU, RfBand.X) == 0f,
                "Overhanging rH=120m bloom must clip steep forward shoulder while clearing opposite bearing");

            Vec3 escortPosU = new Vec3(-1900f * uPerM, 25f * uPerM, 0f); // d_c = 2,000 m
            Vec3 escortPosM = new Vec3(-1900f, 25f, 0f);
            Assert(RadarChaffMath.ComputeCloudElevationBoundsDeg(in escortPosM, in cloudPosM, 40f, out float escBot, out float escTop, out float dEsc),
                "Escort cloud elevation bounds must succeed");
            Assert(MathF.Abs(dEsc - 2000f) < 0.01f && escTop > 2.5f && escTop < 2.9f && escBot > 0.3f && escBot < 0.6f,
                $"Expected escort cloud elevation [0.4, 2.7] deg, got [{escBot:F2}, {escTop:F2}]");
            Vec3 lowTargetU = new Vec3(6000f * uPerM, 100f * uPerM, 0f);
            float escHighDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(ownCloud, 1, in escortPosU, in highHitPosU, RfBand.X);
            float escLowDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(ownCloud, 1, in escortPosU, in lowTargetU, RfBand.X);
            Assert(escHighDb == 0f, $"Escort must clear high-alt aircraft over distant bloom, got {escHighDb:F2} dB");
            Assert(escLowDb > 0.5f, $"Escort must intersect low sea-skimmer path through distant bloom, got {escLowDb:F2} dB");

            // 2. Band roll-off table.
            Assert(RadarChaffMath.GetBandWeight(RfBand.X) == 1.00f
                && RadarChaffMath.GetBandWeight(RfBand.Ku) == 1.00f
                && RadarChaffMath.GetBandWeight(RfBand.C) == 0.55f
                && RadarChaffMath.GetBandWeight(RfBand.S) == 0.30f
                && RadarChaffMath.GetBandWeight(RfBand.L) == 0.10f
                && RadarChaffMath.GetBandWeight(RfBand.Uhf) == 0.04f
                && RadarChaffMath.GetBandWeight(RfBand.Vhf) == 0.04f,
                "Passive chaff band weights must match locked table");
            Assert(RadarChaffMath.ClassifyBandFromWavelength(0.03f) == RfBand.X
                && RadarChaffMath.ClassifyBandFromWavelength(0.10f) == RfBand.S,
                "Wavelength band fallback classification failed");

            // 3. Attenuation calibration (bloomed vs fresh dense 4,200 m^2 ship cloud).
            float bloomDb = RadarChaffMath.ComputeOneWayCloudAttenDb(4200f, 200f, 55f, 400f, 1.0f);
            float freshDb = RadarChaffMath.ComputeOneWayCloudAttenDb(4200f, 100f, 35f, 200f, 1.0f);
            Assert(bloomDb >= 0.3f && bloomDb <= 1.2f, $"Expected bloomed ship rocket ~0.3-1.2 dB 1-way, got {bloomDb:F2} dB");
            Assert(freshDb >= 2.0f && freshDb <= 5.5f, $"Expected fresh dense ship rocket ~2-5.5 dB 1-way, got {freshDb:F2} dB");

            // 4. Doppler hierarchy vs. live cloud drift velocity.
            PassiveChaffCloudSnapshot[] driftingCloud = new[]
            {
                new PassiveChaffCloudSnapshot(
                    2,
                    new Vec3(300f * uPerM, 40f * uPerM, 0f),
                    new Vec3(20f * uPerKt, 0f, 0f), // drifting away at +20 kt
                    4200f, 4200f, 150f, 45f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            RadarProfile pulseX = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.X);
            RadarProfile aesaX = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.X);
            Vec3 behindTargetU = new Vec3(5000f * uPerM, 40f * uPerM, 0f);
            Vec3 fastClosingVel = new Vec3(-600f * uPerKt, 0f, 0f);
            Vec3 matchedDriftVel = new Vec3(20f * uPerKt, 0f, 0f); // 0 kt relative to drifting cloud!

            RadarChaffEval pulseFast = RadarChaffMath.EvaluateMonostatic(in pulseX, driftingCloud, 1, in sPosU, in behindTargetU, in fastClosingVel, 2.0f);
            RadarChaffEval aesaFast = RadarChaffMath.EvaluateMonostatic(in aesaX, driftingCloud, 1, in sPosU, in behindTargetU, in fastClosingVel, 2.0f);
            RadarChaffEval aesaMatched = RadarChaffMath.EvaluateMonostatic(in aesaX, driftingCloud, 1, in sPosU, in behindTargetU, in matchedDriftVel, 2.0f);
            Assert(pulseFast.ClutterRangeMultiplier < aesaFast.ClutterRangeMultiplier,
                $"NonCoherentPulse ({pulseFast.ClutterRangeMultiplier:F3}) must suffer more chaff clutter than AESA ({aesaFast.ClutterRangeMultiplier:F3}) vs fast target");
            Assert(aesaMatched.ClutterRangeMultiplier < aesaFast.ClutterRangeMultiplier - 0.10f,
                $"AESA must degrade sharply against target matching cloud wind drift ({aesaMatched.ClutterRangeMultiplier:F3} vs {aesaFast.ClutterRangeMultiplier:F3})");
            Assert(MathF.Abs(aesaFast.TwoWayPathAttenDb - aesaMatched.TwoWayPathAttenDb) < 1e-4f && aesaFast.TwoWayPathAttenDb > 0.5f,
                "Doppler processing must NOT reject two-way path attenuation");

            // 5. Range asymmetry: target well in front of cloud is unaffected.
            Vec3 cloudFarU = new Vec3(4000f * uPerM, 40f * uPerM, 0f);
            PassiveChaffCloudSnapshot[] farCloud = new[]
            {
                new PassiveChaffCloudSnapshot(3, cloudFarU, default, 4200f, 4200f, 150f, 45f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 inFrontTargetU = new Vec3(1500f * uPerM, 40f * uPerM, 0f);
            RadarChaffEval inFront = RadarChaffMath.EvaluateMonostatic(in pulseX, farCloud, 1, in sPosU, in inFrontTargetU, in matchedDriftVel, 2.0f);
            Assert(!inFront.IsDegraded && inFront.CombinedRangeMultiplier == 1f && inFront.TwoWayPathAttenDb == 0f,
                "Target well in front of cloud must be unaffected");

            // 6. Missile->target exclusion prevents double-counting target's own chaff cell.
            PassiveChaffCloudSnapshot[] targetSelfCloud = new[]
            {
                new PassiveChaffCloudSnapshot(4, new Vec3(4950f * uPerM, 40f * uPerM, 0f), default, 4200f, 4200f, 150f, 45f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 missilePosU = new Vec3(2000f * uPerM, 40f * uPerM, 0f);
            float selfExcludedDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(
                targetSelfCloud, 1, in missilePosU, in behindTargetU, RfBand.X, excludeTargetCellMarginMeters: 150f);
            float selfIncludedDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(
                targetSelfCloud, 1, in missilePosU, in behindTargetU, RfBand.X, excludeTargetCellMarginMeters: 0f);
            Assert(selfExcludedDb == 0f && selfIncludedDb > 0.5f,
                $"Target-self cloud must be excluded when margin=150m (excl={selfExcludedDb:F2}, incl={selfIncludedDb:F2})");

            // 7. ActiveRfRepeater (Nulka) and NonRf (chaff_dircm) contribute zero clutter and zero path attenuation.
            PassiveChaffCloudSnapshot[] excludedKinds = new[]
            {
                new PassiveChaffCloudSnapshot(5, new Vec3(300f * uPerM, 40f * uPerM, 0f), default, 12000f, 12000f, 150f, 45f, 2.0f, RfCountermeasureKind.ActiveRfRepeater),
                new PassiveChaffCloudSnapshot(6, new Vec3(300f * uPerM, 40f * uPerM, 0f), default, 5000f, 5000f, 150f, 45f, 2.0f, RfCountermeasureKind.NonRf)
            };
            RadarChaffEval excludedEval = RadarChaffMath.EvaluateMonostatic(in pulseX, excludedKinds, 2, in sPosU, in behindTargetU, in matchedDriftVel, 2.0f);
            float excludedIllumDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(excludedKinds, 2, in sPosU, in behindTargetU, RfBand.X);
            Assert(!excludedEval.IsDegraded && excludedEval.CombinedRangeMultiplier == 1f && excludedIllumDb == 0f,
                "ActiveRfRepeater and NonRf must yield zero clutter and zero attenuation");

            // 8. Multi-cloud stacking stays finite, bounded, and monotonic; integrates cleanly with RadarPropagationMath.Evaluate.
            PassiveChaffCloudSnapshot[] stacked = new PassiveChaffCloudSnapshot[12];
            for (int i = 0; i < stacked.Length; i++)
                stacked[i] = new PassiveChaffCloudSnapshot(100 + i, new Vec3((250f + i * 20f) * uPerM, 40f * uPerM, 0f), default, 7500f, 7500f, 150f, 45f, 1.0f, RfCountermeasureKind.PassiveShipChaff);
            RadarChaffEval singleStack = RadarChaffMath.EvaluateMonostatic(in pulseX, stacked, 1, in sPosU, in behindTargetU, in matchedDriftVel, 2.0f);
            RadarChaffEval fullStack = RadarChaffMath.EvaluateMonostatic(in pulseX, stacked, stacked.Length, in sPosU, in behindTargetU, in matchedDriftVel, 2.0f);
            Assert(float.IsFinite(fullStack.CombinedRangeMultiplier) && fullStack.CombinedRangeMultiplier > 0f
                && fullStack.CombinedRangeMultiplier <= singleStack.CombinedRangeMultiplier
                && fullStack.TwoWayPathAttenDb <= 24.001f,
                $"Stacked clouds must be finite, bounded, and monotonic (single={singleStack.CombinedRangeMultiplier:F3}, full={fullStack.CombinedRangeMultiplier:F3}, db={fullStack.TwoWayPathAttenDb:F2})");

            var env = EnvironmentSnapshot.FromSeaState(2);
            var baseProp = RadarPropagationMath.Evaluate(in pulseX, in env, sPosU, behindTargetU, matchedDriftVel, 40f, 10f, 0f, 10f, false,
                RadarTargetDomain.Airborne, 1, 2, 50000f, 50000f, false);
            var chaffProp = RadarPropagationMath.Evaluate(in pulseX, in env, sPosU, behindTargetU, matchedDriftVel, 40f, 10f, 0f, 10f, false,
                RadarTargetDomain.Airborne, 1, 2, 50000f, 50000f, false, true, true, true, true, AntennaEval.Neutral(), in singleStack);
            Assert(chaffProp.IsChaffDegraded && chaffProp.FinalRangeMeters < baseProp.FinalRangeMeters
                && chaffProp.ChaffAttenDb > 0.5f && chaffProp.ChaffClutterRangeMult < 1f,
                $"RadarPropagationMath.Evaluate must apply chaff clutter and attenuation (base={baseProp.FinalRangeMeters:F0}, chaff={chaffProp.FinalRangeMeters:F0})");

            // 9. AN/SPG-62 X-band CW illuminator loses 1-way range even when S-band PD stays strong.
            float spgDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(driftingCloud, 1, in sPosU, in behindTargetU, RfBand.X);
            float spyDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(driftingCloud, 1, in sPosU, in behindTargetU, RfBand.S);
            Assert(spgDb > spyDb * 2.5f && RadarChaffMath.ConvertOneWayDbToLegRangeMult(spgDb) < RadarChaffMath.ConvertOneWayDbToLegRangeMult(spyDb),
                $"X-band illuminator ({spgDb:F2} dB) must attenuate far more than S-band tracker ({spyDb:F2} dB)");

            // 10. Regression checks for audit fixes:
            // (a) Sea-clamped ellipsoid volume halves at sea surface (h_c = 0).
            float fullVol = RadarChaffMath.ComputeSeaClampedEllipsoidVolume(100f, 40f, 40f);
            float halfVol = RadarChaffMath.ComputeSeaClampedEllipsoidVolume(100f, 40f, 0f);
            Assert(MathF.Abs(halfVol - 0.5f * fullVol) < 1f, "Sea-clamped volume at h_c=0 must equal 0.5x full ellipsoid");

            // (b) Distant target hiding inside its OWN chaff cloud still masks NonCoherentPulse (range-independent C/S).
            PassiveChaffCloudSnapshot[] distantSameCell = new[]
            {
                new PassiveChaffCloudSnapshot(20, new Vec3(15000f * uPerM, 30f * uPerM, 0f), default, 4200f, 4200f, 180f, 45f, 3.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 distantTargetU = new Vec3(15000f * uPerM, 20f * uPerM, 0f);
            Vec3 shipVelZero = default;
            RadarChaffEval distPulse = RadarChaffMath.EvaluateMonostatic(
                in pulseX, distantSameCell, 1, in sPosU, in shipVelZero, in distantTargetU, in shipVelZero, 2.0f,
                RadarChaffMath.ResolveRangeGateHalfMeters(pulseX.SignalClass));
            Assert(distPulse.IsDegraded && distPulse.ClutterRangeMultiplier < 0.70f,
                $"Distant same-cell chaff must still mask NonCoherentPulse radar, got x{distPulse.ClutterRangeMultiplier:F3}");

            // (c) 2D fan-beam radar has no elevation resolution -> still suffers clutter inside its fan beam.
            RadarProfile fan2D = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.X);
            RadarProfile pen3D = RadarProfile.Create(RadarAntennaKind.Mechanical3D, RadarSignalClass.NonCoherentPulse, RfBand.X);
            Vec3 offElTargetU = new Vec3(10000f * uPerM, 4500f * uPerM, 0f); // ~24 deg el above cloud at 100m/80m? Use cloud at 400m
            PassiveChaffCloudSnapshot[] fanCloud = new[]
            {
                new PassiveChaffCloudSnapshot(21, new Vec3(400f * uPerM, 40f * uPerM, 0f), default, 4200f, 4200f, 150f, 40f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            RadarChaffEval fanEval = RadarChaffMath.EvaluateMonostatic(in fan2D, fanCloud, 1, in sPosU, in shipVelZero, in offElTargetU, in shipVelZero, 2.0f);
            RadarChaffEval penEval = RadarChaffMath.EvaluateMonostatic(in pen3D, fanCloud, 1, in sPosU, in shipVelZero, in offElTargetU, in shipVelZero, 2.0f);
            Assert(fanEval.ClutterRangeMultiplier < penEval.ClutterRangeMultiplier,
                $"2D fan-beam ({fanEval.ClutterRangeMultiplier:F3}) must suffer more elevation-overlapping chaff clutter than 3D radar ({penEval.ClutterRangeMultiplier:F3})");

            // (d) Post-bloom turbulent expansion grows radius cleanly during decay without exceeding 1.6x.
            RadarChaffMath.ComputeCloudSemiAxesMeters(RfCountermeasureKind.PassiveShipChaff, 2.5f, 2.5f, out float bloomRh, out _);
            RadarChaffMath.ComputeCloudSemiAxesMeters(RfCountermeasureKind.PassiveShipChaff, 30.0f, 2.5f, out float agedRh, out _);
            RadarChaffMath.ComputeCloudSemiAxesMeters(RfCountermeasureKind.PassiveShipChaff, 120.0f, 2.5f, out float capRh, out _);
            Assert(agedRh > bloomRh && capRh <= bloomRh * 1.601f,
                $"Post-bloom expansion must grow then cap at 1.6x (bloom={bloomRh:F1}, aged={agedRh:F1}, cap={capRh:F1})");

            // (e) Exact additive power-sum combiner must NOT double-penalize when clutter/jamming already dominates.
            float rBase = 50000f;
            float rJammed = 20000f;
            float rComb = RadarPropagationMath.CombinePowerSumRangeMeters(rBase, rJammed, 1.0f, 10.0f);
            float rNaiveMult = rJammed * MathF.Pow(11f, -0.25f);
            Assert(rComb > rNaiveMult && rComb <= rJammed,
                $"Additive power-sum ({rComb:F0}m) must exceed naive multiplication ({rNaiveMult:F0}m) while staying <= rJam ({rJammed:F0}m)");

            // (f) NaN position cloud is rejected as ineligible (never teleports to origin) and degenerate rCloud < 1m does not 360-blind.
            PassiveChaffCloudSnapshot[] nanCloud = new[]
            {
                new PassiveChaffCloudSnapshot(22, new Vec3(float.NaN, 0f, 0f), default, 4200f, 4200f, 150f, 45f, 1.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Assert(!nanCloud[0].IsEligible && RadarChaffMath.EvaluateOneWayPathAttenuationDb(nanCloud, 1, in sPosU, in behindTargetU, RfBand.X) == 0f,
                "NaN-position cloud must be ineligible");

            PassiveChaffCloudSnapshot[] onMastCloud = new[]
            {
                new PassiveChaffCloudSnapshot(23, sPosU, default, 4200f, 4200f, 150f, 45f, 1.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            RadarChaffEval onMastEval = RadarChaffMath.EvaluateMonostatic(in pulseX, onMastCloud, 1, in sPosU, in shipVelZero, in behindTargetU, in shipVelZero, 2.0f);
            Assert(onMastEval.ClutterRangeMultiplier == 1f, "Degenerate cloud at rCloud < 1m must not trigger 360-degree clutter blinding");

            // (g) NaN minMult safely clamped; Unknown band falls back to wavelength.
            Assert(float.IsFinite(RadarChaffMath.ConvertOneWayDbToLegRangeMult(3.0f, float.NaN)),
                "ConvertOneWayDbToLegRangeMult must sanitize NaN minMult");
            RadarProfile unknownBandX = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.Unknown, 0.03f);
            Assert(RadarChaffMath.ResolveEffectiveBand(in unknownBandX) == RfBand.X,
                "Unknown band with 0.03m wavelength must resolve to X-band");

            // (h) Moving airborne radar velocity (own-ship frame) stays consistent with co-moving target & cloud.
            Vec3 fighterVel = new Vec3(500f * uPerKt, 0f, 0f);
            Vec3 coMovingCloudPos = new Vec3(500f * uPerM, 25f * uPerM, 100f * uPerM);
            PassiveChaffCloudSnapshot[] airCloud = new[]
            {
                new PassiveChaffCloudSnapshot(24, coMovingCloudPos, fighterVel, 4200f, 4200f, 150f, 45f, 1.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 coMovingTargetU = new Vec3(5000f * uPerM, 25f * uPerM, 100f * uPerM);
            RadarChaffEval airborneAesa = RadarChaffMath.EvaluateMonostatic(in aesaX, airCloud, 1, in sPosU, in fighterVel, in coMovingTargetU, in fighterVel, 2.0f);
            Assert(airborneAesa.ClutterRangeMultiplier < 0.70f,
                $"Co-moving airborne target and cloud must have ~0 relative Doppler even at 500kt, got x{airborneAesa.ClutterRangeMultiplier:F3}");

            // (i) Range gate helper scales monotonically with signal processing class.
            Assert(RadarChaffMath.ResolveRangeGateHalfMeters(RadarSignalClass.NonCoherentPulse)
                > RadarChaffMath.ResolveRangeGateHalfMeters(RadarSignalClass.Mti)
                && RadarChaffMath.ResolveRangeGateHalfMeters(RadarSignalClass.Mti)
                > RadarChaffMath.ResolveRangeGateHalfMeters(RadarSignalClass.EarlyPulseDoppler)
                && RadarChaffMath.ResolveRangeGateHalfMeters(RadarSignalClass.EarlyPulseDoppler)
                > RadarChaffMath.ResolveRangeGateHalfMeters(RadarSignalClass.ModernDigitalPd),
                "Pulse range-gate half-widths must tighten from Pulse -> MTI -> EarlyPD -> ModernDigitalPd");

            // (j) Live-QA regression: UHF escort at 1.2 km standoff sees minimal bleed from 2x X-band blooms (< 4% range loss).
            RadarProfile uhfPulse = RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.Uhf);
            PassiveChaffCloudSnapshot[] twoXBandBlooms = new[]
            {
                new PassiveChaffCloudSnapshot(30, new Vec3(1180f * uPerM, 40f * uPerM, 0f), default, 4800f, 4800f, 150f, 45f, 5.0f, RfCountermeasureKind.PassiveShipChaff),
                new PassiveChaffCloudSnapshot(31, new Vec3(1220f * uPerM, 40f * uPerM, 0f), default, 4800f, 4800f, 150f, 45f, 5.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 farSurfaceU = new Vec3(16000f * uPerM, 10f * uPerM, 0f);
            RadarChaffEval uhfStandoff = RadarChaffMath.EvaluateMonostatic(in uhfPulse, twoXBandBlooms, 2, in sPosU, in shipVelZero, in farSurfaceU, in shipVelZero, 2.0f);
            Assert(uhfStandoff.ClutterRangeMultiplier >= 0.96f,
                $"UHF standoff radar at 1.2 km must lose < 4% range from 2x X-band blooms, got x{uhfStandoff.ClutterRangeMultiplier:F3}");

            // (k) Live-QA regression: jam-dominated contact (R0=75km, Rjam=2km) must NOT flag IsChaffDegraded
            // when clutter-only chaff causes < 2% actual range loss.
            var clutterOnlyChaff = new RadarChaffEval(120f, 0.30f, 0f, 1.0f, true, 0);
            var jamDomEval = RadarPropagationMath.Evaluate(in pulseX, in env, sPosU, behindTargetU, matchedDriftVel, 40f, 10f, 0f, 10f, false,
                RadarTargetDomain.SurfaceVessel, 1, 2, 75000f, 2000f, false, true, true, true, true, AntennaEval.Neutral(), in clutterOnlyChaff);
            Assert(!jamDomEval.IsChaffDegraded && jamDomEval.ChaffClutterRangeMult < 0.35f,
                $"Jam-dominated contact must not set IsChaffDegraded when clutter-only chaff causes < 2% actual range loss (final={jamDomEval.FinalRangeMeters:F0}m)");

            // (l) Issue #75 Batch 1 regression: behind-radar own-ship near-field chaff still saturates sidelobes.
            PassiveChaffCloudSnapshot[] behindRadarNear = new[]
            {
                new PassiveChaffCloudSnapshot(40, new Vec3(-200f * uPerM, 30f * uPerM, 0f), default, 4800f, 4800f, 150f, 45f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            RadarChaffEval behindSidelobe = RadarChaffMath.EvaluateMonostatic(in pulseX, behindRadarNear, 1, in sPosU, in shipVelZero, in farSurfaceU, in shipVelZero, 2.0f);
            Assert(behindSidelobe.ClutterToNoiseRatio > 0.5f && behindSidelobe.ClutterRangeMultiplier < 0.95f && behindSidelobe.TwoWayPathAttenDb == 0f,
                $"Behind-radar near-field chaff must preserve sidelobe saturation with 0 dB path attenuation (cn={behindSidelobe.ClutterToNoiseRatio:F3}, mult={behindSidelobe.ClutterRangeMultiplier:F3}, db={behindSidelobe.TwoWayPathAttenDb:F3})");

            // (m) Issue #75 Batch 1 regression: grazing chord matches exact geometry.
            Vec3 grazeCloudPos = new Vec3(1000f * uPerM, 140f * uPerM, 0f);
            PassiveChaffCloudSnapshot[] grazeCloud = new[]
            {
                new PassiveChaffCloudSnapshot(41, grazeCloudPos, default, 4200f, 4200f, 100f, 40f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            Vec3 grazeStart = new Vec3(0f, 100f * uPerM, 0f);
            Vec3 grazeEnd = new Vec3(2000f * uPerM, 100f * uPerM, 0f);
            float grazeDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(grazeCloud, 1, in grazeStart, in grazeEnd, RfBand.X);
            float outsideDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(grazeCloud, 1, new Vec3(0f, 99f * uPerM, 0f), new Vec3(2000f * uPerM, 99f * uPerM, 0f), RfBand.X);
            Assert(grazeDb == 0f && outsideDb == 0f, $"Tangent/outside horizontal ray must yield 0 dB (graze={grazeDb:F4}, out={outsideDb:F4})");
            float slightInsideDb = RadarChaffMath.EvaluateOneWayPathAttenuationDb(grazeCloud, 1, new Vec3(0f, 101f * uPerM, 0f), new Vec3(2000f * uPerM, 101f * uPerM, 0f), RfBand.X);
            Assert(slightInsideDb > 0f, $"Slightly inside ray must yield >0 dB attenuation, got {slightInsideDb:F4}");

            // (n) Issue #75 Batch 1 regression: CompositeKeyTable multi-radar/multi-target death cleanup.
            var table = new CompositeKeyTable<int>(16, indexHighKey: true);
            for (int r = 1; r <= 4; r++)
                for (int t = 100; t <= 105; t++)
                    table.Set(r, t, r * 1000 + t);
            Assert(table.Count == 24, "Expected 24 radar-target entries");
            Assert(table.RemoveByLowKey(102) == 4 && table.Count == 20, "First target removal must drop all 4 radars");
            Assert(table.RemoveByLowKey(102) == 0 && table.Count == 20, "Duplicate target removal must be O(1) no-op");
            Assert(table.RemoveByHighKey(3) == 5 && table.Count == 15, "Radar removal must drop all remaining 5 targets for radar 3");
            Assert(table.RemoveByHighKey(3) == 0 && table.Count == 15, "Duplicate radar removal must be O(1) no-op");
        }

        private static void TestNaNAndZeroGc()
        {
            var p = RadarProfile.Create(RadarAntennaKind.Aesa, RadarSignalClass.ModernDigitalPd, RfBand.X, float.NaN);
            Assert(float.IsFinite(p.WavelengthMeters) && p.WavelengthMeters > 0.001f, "NaN wavelength must sanitize");

            var env = EnvironmentSnapshot.FromSeaState(5, isRaining: true, clouds: CloudCoverKind.Overcast, cloudTopMeters: 3000f);
            Vec3 sPos = new Vec3(0f, 25f * SpearUnits.UnityPerMeter, 0f);
            Vec3 tPos = new Vec3(12f * SpearUnits.UnityPerNmi, 10f * SpearUnits.UnityPerMeter, 0f);
            Vec3 tVel = new Vec3(-250f * SpearUnits.UnityPerSecPerKnot, 0f, 0f);

            var nanRes = RadarPropagationMath.Evaluate(in p, in env, sPos, tPos, tVel, float.NaN, float.NaN, 0f, float.NaN, false,
                RadarTargetDomain.Airborne, 1, 2, float.NaN, float.PositiveInfinity, false);
            Assert(float.IsFinite(nanRes.FinalRangeMeters), "NaN/Inf inputs must yield finite range");

            PassiveChaffCloudSnapshot[] gcClouds = new[]
            {
                new PassiveChaffCloudSnapshot(
                    1,
                    new Vec3(300f * SpearUnits.UnityPerMeter, 40f * SpearUnits.UnityPerMeter, 0f),
                    default,
                    4200f, 4200f, 150f, 45f, 2.0f, RfCountermeasureKind.PassiveShipChaff)
            };
            // Warmup JIT
            var benchAnt = RadarAntennaMath.EvaluateAntennaGainAndElevation(in p, sPos, tPos,
                new Vec3(0f, 0f, 1f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f),
                false, false, -181f, 181f, 91f, 1.5f, RadarTargetDomain.Airborne, false, true, true);
            for (int i = 0; i < 100; i++)
            {
                var gcChaff = RadarChaffMath.EvaluateMonostatic(in p, gcClouds, 1, in sPos, in tPos, in tVel, 1.5f);
                _ = RadarChaffMath.EvaluateOneWayPathAttenuationDb(gcClouds, 1, in sPos, in tPos, RfBand.X);
                _ = RadarPropagationMath.Evaluate(in p, in env, sPos, tPos, tVel, 10f, 10f, -1f, 1f, false,
                    RadarTargetDomain.Airborne, 1, 2, 50000f, 40000f, false, true, true, true, true, in benchAnt, in gcChaff);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            float sink = 0f;
            Vec3 fwd = new Vec3(0f, 0f, 1f);
            Vec3 up = new Vec3(0f, 1f, 0f);
            for (int i = 0; i < 100_000; i++)
            {
                AntennaEval ae = RadarAntennaMath.EvaluateAntennaGainAndElevation(in p, sPos, tPos,
                    fwd, up, fwd, false, false, -181f, 181f, 91f, 1.5f, RadarTargetDomain.Airborne, false, true, true);
                RadarChaffEval ce = RadarChaffMath.EvaluateMonostatic(in p, gcClouds, 1, in sPos, in tPos, in tVel, 1.5f);
                sink += RadarChaffMath.EvaluateOneWayPathAttenuationDb(gcClouds, 1, in sPos, in tPos, RfBand.X);
                sink += RadarPropagationMath.Evaluate(in p, in env, sPos, tPos, tVel, 10f, 10f, -1f, 1f, false,
                    RadarTargetDomain.Airborne, 1, 2, 50000f, 40000f, false, true, true, true, true, in ae, in ce).FinalRangeMeters;
                sink += RadarTrackingMath.EvaluateTrackUncertainty(in p, false, false, 0f, true, 22000f, 50000f, 40000f, 1.5f, ae.BroadenedBeamWidthDeg, 60f, true, 0f, 0f).SigmaThetaDeg;
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert(sink > 0f && allocated == 0, $"Expected 0 bytes allocated across 100k antenna+chaff+propagation+tracking evaluations, got {allocated} bytes");
        }

        private static void TestDopplerNotchFeasibility(RadarProfileCatalog catalog)
        {
            var pdAir = catalog.Classify("AN/APG-63", RfBand.X, 0.03f, false, true, true, false, 0.6f, 0.8f, 2.5f, 175f, true);
            var cwIllum = catalog.Classify("AN/SPG-62", RfBand.X, 0.03f, true, false, true, false, 0.5f, 1.0f, 1.5f, 100f, false);
            var nonCoherent = catalog.Classify("AN/APQ-120", RfBand.X, 0.03f, false, true, true, false, 0.2f, 0.1f, 3.4f, 110f, true);

            Assert(pdAir.HasDopplerNotch && pdAir.NotchHalfWidthKt > 10f, "AN/APG-63 must have Doppler notch capability");
            Assert(!nonCoherent.HasDopplerNotch, "AN/APQ-120 non-coherent pulse must not report Doppler notch");

            // Airborne PD looking down over sea
            var lookDown = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                pdAir.HasDopplerNotch, pdAir.NotchHalfWidthKt, 6000f, 2000f, 0f, 18000f, false, 3f, 60f, 5f, useRadarGeometry: true);
            Assert(lookDown.IsNotchCapable && lookDown.HasClutterNow && lookDown.CurrentNotchDepth01 > 0.95f,
                "Airborne PD look-down radar must be notchable near zero radial speed");

            // Airborne PD looking up at target above sea: diving below seeker enters clutter
            var diveIn = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                pdAir.HasDopplerNotch, pdAir.NotchHalfWidthKt, 1500f, 5500f, 0f, 18000f, false, 3f, 60f, 300f, useRadarGeometry: true);
            Assert(diveIn.IsNotchCapable && !diveIn.HasClutterNow && diveIn.CanDiveIntoClutter,
                "Airborne PD look-up over sea must allow diving below radar into clutter");

            // Shipboard radar looking steeply up at high target over land: no clutter reachable
            var steepLookUp = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                pdAir.HasDopplerNotch, pdAir.NotchHalfWidthKt, 25f, 5000f, 1000f, 8000f, true, 0f, 1200f, 20f, useRadarGeometry: true);
            Assert(!steepLookUp.IsNotchCapable && !steepLookUp.HasClutterNow && !steepLookUp.CanDiveIntoClutter,
                "Steep look-up above terrain floor must NOT report Doppler notch feasibility");

            // Shipboard radar at long range over sea: diving to sea-skimming 50m enters near-horizon clutter
            var horizonDive = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                pdAir.HasDopplerNotch, pdAir.NotchHalfWidthKt, 25f, 3000f, 0f, 25000f, false, 2f, 50f, 20f, useRadarGeometry: true);
            Assert(horizonDive.IsNotchCapable && !horizonDive.HasClutterNow && horizonDive.CanDiveIntoClutter,
                "Diving to sea-skimming at long range over sea must reach near-horizon radar clutter");

            // Pure CW / non-coherent check
            var nonCohRes = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                nonCoherent.HasDopplerNotch, nonCoherent.NotchHalfWidthKt, 5000f, 1000f, 0f, 15000f, false, 3f, 60f, 0f, useRadarGeometry: true);
            Assert(!nonCohRes.IsNotchCapable, "Non-coherent pulse radar must not be notch-capable");

            // SPG-62 CW illuminator (steep look-up above terrain floor must never be notchable)
            var cwRes = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                cwIllum.HasDopplerNotch, cwIllum.NotchHalfWidthKt, 25f, 3000f, 1000f, 8000f, true, 0f, 1200f, 0f, useRadarGeometry: true);
            Assert(!cwRes.IsNotchCapable, "Steep look-up against shipboard CW illuminator must not be notchable");

            // Sweep all embedded catalog rows: every non-Doppler row must return NotCapable
            var asm = Assembly.GetExecutingAssembly();
            using Stream? stream = asm.GetManifestResourceStream("SPEAR.Radar.Data.01_Radar_Profiles.csv");
            Assert(stream != null, "01_Radar_Profiles.csv must exist for sweep");
            using var reader = new StreamReader(stream!);
            string? line = reader.ReadLine(); // header
            int swept = 0;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] cols = line.Split(',');
                if (cols.Length < 4) continue;
                var rp = catalog.Classify(cols[0], RfBand.X, 0.03f, false, true, true, false, 0.3f, 0.5f, 2.0f, 150f, false);
                var r = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                    rp.HasDopplerNotch, rp.NotchHalfWidthKt, 5000f, 2000f, 0f, 15000f, false, 3f, 60f, 5f, useRadarGeometry: true);
                if (!rp.HasDopplerNotch)
                    Assert(!r.IsNotchCapable, $"Non-Doppler radar {cols[0]} must not be notch-capable");
                else
                    Assert(r.IsNotchCapable && float.IsFinite(r.CurrentNotchDepth01), $"Doppler radar {cols[0]} look-down must be notch-capable");
                swept++;
            }
            Assert(swept >= 900, $"Expected >= 900 radar rows swept, got {swept}");
        }
    }
}
