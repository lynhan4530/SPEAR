using System;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;

namespace EwCalibrationTest
{
    internal static partial class Program
    {
        private static void CheckWarningOverhaul()
        {
            // 1. Wraparound angular math across 0/360 and 180.
            Assert(Math.Abs(WarningPhysicsMath.Wrap360(-1f) - 359f) < 1e-4f &&
                   Math.Abs(WarningPhysicsMath.Wrap360(360f)) < 1e-4f &&
                   Math.Abs(WarningPhysicsMath.Wrap360(725f) - 5f) < 1e-4f,
                "Warning.Wrap360", "Normalizes negative and multi-turn bearings into [0, 360)");
            Assert(Math.Abs(WarningPhysicsMath.AngularDifferenceDeg(359f, 1f) - 2f) < 1e-4f &&
                   Math.Abs(WarningPhysicsMath.AngularDifferenceDeg(1f, 359f) - 2f) < 1e-4f &&
                   Math.Abs(WarningPhysicsMath.AngularDifferenceDeg(0f, 180f) - 180f) < 1e-4f &&
                   Math.Abs(WarningPhysicsMath.AngularDifferenceDeg(90f, 270f) - 180f) < 1e-4f,
                "Warning.AngularDiff", "Exact shortest arc across north wraparound");

            // 2. Bearing quantization driven by angularResolutionDegrees + deterministic windows.
            float qSpo3 = WarningPhysicsMath.QuantizeBearing(42f, 180f, ReceiverTier.Analog, 17, 1, out float errSpo3);
            float qSpo3South = WarningPhysicsMath.QuantizeBearing(132f, 180f, ReceiverTier.Analog, 17, 1, out _);
            Assert((qSpo3 == 0f || qSpo3 == 180f) && qSpo3South == 180f && errSpo3 >= 90f,
                "Warning.Quantize.SPO3", "SPO-3 180 deg hemisphere snaps to 000/180");

            float qSpo10 = WarningPhysicsMath.QuantizeBearing(128f, 90f, ReceiverTier.Analog, 29, 2, out float errSpo10);
            Assert(qSpo10 == 90f && errSpo10 >= 45f && WarningPhysicsMath.FormatSectorBearing(128f, 90f) == "~090°",
                "Warning.Quantize.SPO10", "SPO-10 90 deg quadrant snaps to sector center and marks approximate");

            float qSpo15 = WarningPhysicsMath.QuantizeBearing(66f, 45f, ReceiverTier.EarlyDigital, 31, 3, out float errSpo15);
            Assert(qSpo15 == 45f && errSpo15 >= 22.5f && WarningPhysicsMath.FormatSectorBearing(66f, 45f) == "~045°",
                "Warning.Quantize.SPO15", "SPO-15 45 deg octant rounds to sector center");

            float qAirA = WarningPhysicsMath.QuantizeBearing(120f, 25f, ReceiverTier.EarlyDigital, 77, 5, out float errAir);
            float qAirB = WarningPhysicsMath.QuantizeBearing(120f, 25f, ReceiverTier.EarlyDigital, 77, 5, out _);
            float qAirC = WarningPhysicsMath.QuantizeBearing(120f, 25f, ReceiverTier.EarlyDigital, 77, 6, out _);
            Assert(qAirA == qAirB && qAirA != qAirC && errAir == 12.5f && WarningPhysicsMath.AngularDifferenceDeg(qAirA, 120f) <= errAir + 0.01f,
                "Warning.Quantize.AircraftRWR", "Deterministic per (emitterSeed, timeWindow) bounded by angular resolution");

            WarningPhysicsMath.QuantizeBearing(200f, 10f, ReceiverTier.Wideband, 99, 1, out float errSlqWb);
            WarningPhysicsMath.QuantizeBearing(200f, 10f, ReceiverTier.Analog, 99, 1, out float errSlqAn);
            Assert(errSlqWb == 5f && errSlqAn == 15f && WarningPhysicsMath.FormatSectorBearing(200.4f, 10f) == "200°",
                "Warning.Quantize.SLQ32", "SLQ-32 10 deg floored by Analog 15 deg vs Wideband 1.5 deg");

            // 3. Mainlobe geometry: slew-lag grace, wingman spill, short-range sidelobes, active seeker FOV.
            Assert(WarningPhysicsMath.EvaluateRadarIlluminationAngle(true, 4.8f, 1.1f, 30f) &&
                   !WarningPhysicsMath.EvaluateRadarIlluminationAngle(true, 6.2f, 1.1f, 30f),
                "Warning.Mainlobe.SlewLag", "Assigned target retains ~5 deg slew-lag grace");
            Assert(WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, 1.4f, 1.1f, 30f) &&
                   !WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, 3.0f, 1.1f, 30f) &&
                   WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, 10.5f, 1.1f, 10f),
                "Warning.Mainlobe.Spill", "Wingman spill uses min 1.5 deg beam plus <=12 nmi sidelobes");
            Assert(WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(true, 2f, 30f, 1.4f) &&
                   !WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(true, 2f, 30f, 2.0f) &&
                   WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(true, 40f, 60f, 7.0f) &&
                   !WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(true, 40f, 60f, 8.5f) &&
                   WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(false, 8f, 90f, 21f) &&
                   !WarningPhysicsMath.EvaluateActiveSeekerBeamAngle(false, 8f, 90f, 24f),
                "Warning.SeekerFov", "Locked clamps 3..15 deg and sweep clamps <=45 deg (ignores 90 deg gimbal)");

            // 4. Radar warning state classification (strict RF physics).
            Assert(WarningPhysicsMath.ClassifyRadarWarningState(true, true, true, true, false, false, false, false, ReceiverTier.Wideband, RadarEccmTier.PESA, false) == WarningThreatState.Search &&
                   WarningPhysicsMath.ClassifyRadarWarningState(true, true, true, true, false, false, false, true, ReceiverTier.Wideband, RadarEccmTier.PESA, false) == WarningThreatState.Track &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, false, true, true, false, false, false, false, ReceiverTier.Wideband, RadarEccmTier.Monopulse, false) == WarningThreatState.Search &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, true, true, true, false, false, false, true, ReceiverTier.Wideband, RadarEccmTier.Monopulse, false) == WarningThreatState.Lock &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, true, true, true, true, false, false, true, ReceiverTier.Wideband, RadarEccmTier.Monopulse, false) == WarningThreatState.Launch &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, true, true, true, false, true, false, true, ReceiverTier.Wideband, RadarEccmTier.Monopulse, false) == WarningThreatState.Launch &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, true, true, true, false, false, true, true, ReceiverTier.Wideband, RadarEccmTier.Monopulse, false) == WarningThreatState.Launch,
                "Warning.Classify", "Datalink uplink silent as Search/Track; HATW/RadioCommand/terminal SARH fire Launch");

            // 4b. DirectedSearch radar (e.g. APG-65 140 deg FOV, 3.3 deg beam) guiding 1 HATW SARH missile:
            // Victim inside target cone gets LAUNCH; bystander 15 deg off-axis inside FOV stays SEARCH (no false LAUNCH/LOCK).
            bool bystanderInBeam = WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, 15.0f, 3.3f, 20.0f);
            bool targetInBeam = WarningPhysicsMath.EvaluateRadarIlluminationAngle(true, 2.0f, 3.3f, 20.0f);
            Assert(targetInBeam && !bystanderInBeam &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, false, bystanderInBeam, bystanderInBeam, false, bystanderInBeam, false, false, ReceiverTier.EarlyDigital, RadarEccmTier.Monopulse, false) == WarningThreatState.Search &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, false, targetInBeam, targetInBeam, false, targetInBeam, false, true, ReceiverTier.EarlyDigital, RadarEccmTier.Monopulse, false) == WarningThreatState.Launch,
                "Warning.GuidedBeamIsolation", "DirectedSearch guiding 1 SARH gives LAUNCH to target cone and SEARCH to off-axis bystander");

            // 5. Analog TWS/LPI detection suppression.
            Assert(!WarningPhysicsMath.CanAnalogDetectTws(RadarEccmTier.AESA, false) &&
                   !WarningPhysicsMath.CanAnalogDetectTws(RadarEccmTier.Monopulse, true) &&
                   WarningPhysicsMath.CanAnalogDetectTws(RadarEccmTier.Monopulse, false) &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, false, false, false, false, false, false, true, ReceiverTier.Analog, RadarEccmTier.AESA, false) == WarningThreatState.Search &&
                   WarningPhysicsMath.ClassifyRadarWarningState(false, false, false, false, false, false, false, true, ReceiverTier.Wideband, RadarEccmTier.AESA, false) == WarningThreatState.Track,
                "Warning.AnalogTws", "Analog RWRs miss AESA/LPI TWS track until STT/CW illumination");

            // 6. Band mismatch gating vs generic placeholder normalization.
            uint xOnly = EwBands.Mask(Globals.Frequency.X_Band);
            uint cAndX = EwBands.Mask(Globals.Frequency.C_Band) | EwBands.Mask(Globals.Frequency.X_Band);
            uint xAndKu = EwBands.Mask(Globals.Frequency.X_Band) | EwBands.Mask(Globals.Frequency.Ku_Band);
            Assert(WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.X_Band, xOnly, false) &&
                   !WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.S_Band, xOnly, false) &&
                   !WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.Ku_Band, xOnly, false) &&
                   !WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.S_Band, xAndKu, false) &&
                   WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.S_Band, cAndX, WarningPhysicsMath.IsGenericPlaceholderRwr("AircraftRWR")) &&
                   WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.Ku_Band, cAndX, WarningPhysicsMath.IsGenericPlaceholderRwr("VesselRWR")) &&
                   WarningPhysicsMath.EvaluateBandCoverage(Globals.Frequency.S_Band, xOnly, WarningPhysicsMath.IsGenericPlaceholderRwr("SPO-15")) &&
                   !WarningPhysicsMath.IsGenericPlaceholderRwr("AN/SLQ-32_RWR") &&
                   !WarningPhysicsMath.IsGenericPlaceholderRwr("SPO-2"),
                "Warning.Bands", "Explicit blind spots enforced; generic placeholders cover S/C/X/Ku");

            // 7. Equipment-gated MAWS catalog and plume/glide detection.
            Assert(WarningPhysicsMath.MatchMawsEquipmentName("AN/AAR-47", out bool db47) && !db47 &&
                   WarningPhysicsMath.MatchMawsEquipmentName("AN/AAQ-37_EODAS", out bool db37) && db37 &&
                   WarningPhysicsMath.MatchMawsEquipmentName("Vampir_NG", out bool dbVamp) && dbVamp &&
                   WarningPhysicsMath.MatchMawsEquipmentName("101KS-P", out bool dbP) && !dbP &&
                   WarningPhysicsMath.MatchMawsEquipmentName("101KS-V", out bool dbV) && dbV &&
                   !WarningPhysicsMath.MatchMawsEquipmentName("ATFLIR", out _) &&
                   !WarningPhysicsMath.MatchMawsEquipmentName("SNIPER_XR", out _) &&
                   !WarningPhysicsMath.MatchMawsEquipmentName("LITENING", out _) &&
                   !WarningPhysicsMath.MatchMawsEquipmentName("AAQ-40_EOTS", out _) &&
                   !WarningPhysicsMath.MatchMawsEquipmentName("101KS-L", out _) &&
                   !WarningPhysicsMath.MatchMawsEquipmentName("L402_101KS-U", out _),
                "Warning.MawsAllowList", "Allow-list grants real MAWS/EODAS and denies pods/designators/ESM");
            Assert(!WarningPhysicsMath.EvaluateMawsDetection(false, true, true, 1f, 18f, 6.5f, true) &&
                   !WarningPhysicsMath.EvaluateMawsDetection(true, true, true, 1f, 18f, 6.5f, false) &&
                   WarningPhysicsMath.EvaluateMawsDetection(true, true, false, 12f, 15f, 0f, true) &&
                   !WarningPhysicsMath.EvaluateMawsDetection(true, false, false, 2f, 15f, 0f, true) &&
                   WarningPhysicsMath.EvaluateMawsDetection(true, false, true, 5f, 18f, 6.5f, true) &&
                   !WarningPhysicsMath.EvaluateMawsDetection(true, false, true, 10f, 18f, 6.5f, true),
                "Warning.MawsPhysics", "Unequipped/no-LOS silent; plume-only misses glide; dual-band catches short-range glide");

            // 8. Alert cooldown, escalation override, and voice anti-pileup floor.
            Assert(WarningPhysicsMath.ShouldFireAlert(10.0, double.NegativeInfinity, WarningThreatState.None, WarningThreatState.Lock, 30f) &&
                   !WarningPhysicsMath.ShouldFireAlert(20.0, 10.0, WarningThreatState.Lock, WarningThreatState.Lock, 30f) &&
                   WarningPhysicsMath.ShouldFireAlert(40.0, 10.0, WarningThreatState.Lock, WarningThreatState.Lock, 30f) &&
                   WarningPhysicsMath.ShouldFireAlert(12.0, 10.0, WarningThreatState.Lock, WarningThreatState.Launch, 30f) &&
                   WarningPhysicsMath.ShouldFireAlert(13.0, 12.0, WarningThreatState.MawsPlume, WarningThreatState.Launch, 30f) &&
                   WarningPhysicsMath.ShouldFireAlert(14.0, 13.0, WarningThreatState.Launch, WarningThreatState.Pitbull, 30f) &&
                   !WarningPhysicsMath.ShouldFireAlert(15.0, 14.0, WarningThreatState.Pitbull, WarningThreatState.Launch, 30f),
                "Warning.Cooldown", "Escalation Lock/MAWS -> Launch -> Pitbull breaks cooldown; equal/lower suppressed");
            Assert(!WarningPhysicsMath.ShouldPlayVoice(1.0, 0.0, WarningThreatState.Lock, false, 2.5f) &&
                   WarningPhysicsMath.ShouldPlayVoice(3.0, 0.0, WarningThreatState.Lock, false, 2.5f) &&
                   WarningPhysicsMath.ShouldPlayVoice(1.0, 0.0, WarningThreatState.Launch, false, 2.5f) &&
                   WarningPhysicsMath.ShouldPlayVoice(1.0, 0.0, WarningThreatState.Pitbull, false, 2.5f) &&
                   WarningPhysicsMath.ShouldPlayVoice(1.0, 0.0, WarningThreatState.MawsPlume, false, 2.5f) &&
                   WarningPhysicsMath.ShouldPlayVoice(1.0, 0.0, WarningThreatState.Lock, true, 2.5f),
                "Warning.VoiceFloor", "Non-simultaneous lock voice throttled; Launch/Pitbull/MAWS always preempt");

            // 9. Counter-ARM passive ARM isolation check via DisplayPriority/state semantics.
            Assert(WarningPhysicsMath.DisplayPriority(WarningThreatState.Pitbull) > WarningPhysicsMath.DisplayPriority(WarningThreatState.MawsPlume) &&
                   WarningPhysicsMath.DisplayPriority(WarningThreatState.MawsPlume) > WarningPhysicsMath.DisplayPriority(WarningThreatState.Launch) &&
                   WarningPhysicsMath.DisplayPriority(WarningThreatState.Launch) > WarningPhysicsMath.DisplayPriority(WarningThreatState.Lock),
                "Warning.DisplayPriority", "Pitbull > MawsPlume > Launch > Lock for map wedges and audio");

            // 10. Adaptive cone range across zoom levels 2..16 and latitudes 0..70 deg.
            float z2 = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(2f, 0.0, WarningPhysicsMath.SelectedConeTargetPx);
            float z8 = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(8f, 35.0, WarningPhysicsMath.SelectedConeTargetPx);
            float z8Fleet = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(8f, 35.0, WarningPhysicsMath.FleetConeTargetPx);
            float z16 = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(16f, 70.0, WarningPhysicsMath.SelectedConeTargetPx);
            Assert(z2 == 12.0f && z8 > 0.004f && z8 < 12.0f && z8Fleet < z8 && z16 >= 0.004f && z16 < z8,
                "Warning.AdaptiveWedge", $"Clamped [0.004, 12.0], selected > fleet, shrinks monotonically with zoom ({z2:0.###} > {z8:0.###} > {z16:0.###})");

            // 10b. Crisp replacement cone width and coarse sector-error arc rules.
            Assert(WarningPhysicsMath.ComputeConeWidthDeg(5f) == WarningPhysicsMath.PrecisionConeWidthDeg &&
                   WarningPhysicsMath.ComputeConeWidthDeg(12.5f) == WarningPhysicsMath.DefaultConeWidthDeg &&
                   WarningPhysicsMath.ComputeConeWidthDeg(22.5f) == WarningPhysicsMath.CoarseConeWidthDeg &&
                   WarningPhysicsMath.ComputeConeWidthDeg(90f) == WarningPhysicsMath.CoarseConeWidthDeg &&
                   WarningPhysicsMath.ComputeConeWidthDeg(float.NaN) == WarningPhysicsMath.DefaultConeWidthDeg,
                "Warning.ConeWidth", "Crisp narrow cone widths (14/16/18 deg) without dome inflation");
            Assert(!WarningPhysicsMath.ShouldShowSectorErrorArc(5f) &&
                   !WarningPhysicsMath.ShouldShowSectorErrorArc(12.5f) &&
                   WarningPhysicsMath.ShouldShowSectorErrorArc(22.5f) &&
                   WarningPhysicsMath.ShouldShowSectorErrorArc(45f) &&
                   WarningPhysicsMath.ShouldShowSectorErrorArc(90f) &&
                   WarningPhysicsMath.ComputeSectorErrorHalfSpanDeg(22.5f) == 22.5f &&
                   WarningPhysicsMath.ComputeSectorErrorHalfSpanDeg(45f) == 45f &&
                   WarningPhysicsMath.ComputeSectorErrorHalfSpanDeg(135f) == 90f &&
                   !WarningPhysicsMath.ShouldShowSectorErrorArcAtZoom(45f, 8.0f) &&
                   WarningPhysicsMath.ShouldShowSectorErrorArcAtZoom(45f, 8.5f) &&
                   WarningPhysicsMath.ShouldShowSectorErrorArcAtZoom(45f, 10.5f),
                "Warning.SectorArc", "Thin sector-error arc shown only for coarse receivers (>=20 deg half-error) at zoom >= 8.5, capped at +-90 deg");

            // 10c. Adaptive zoom taper: full tactical cones at >= 10, smooth linear taper 8..10, tight ticks at <= 8.
            float selTactical = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(10.5f, true);
            float selMid = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(9.0f, true);
            float selTheater = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(7.5f, true);
            float fltTactical = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(10.5f, false);
            float fltMid = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(9.0f, false);
            float fltTheater = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(7.5f, false);
            Assert(selTactical == 38.0f && Math.Abs(selMid - 25.5f) < 1e-4f && selTheater == 13.0f &&
                   fltTactical == 28.0f && Math.Abs(fltMid - 17.5f) < 1e-4f && fltTheater == 7.0f &&
                   WarningPhysicsMath.ComputeAdaptiveConeTargetPx(float.NaN, true) == 13.0f &&
                   WarningPhysicsMath.ComputeAdaptiveConeTargetPx(float.NaN, false) == 7.0f,
                "Warning.ZoomTaper", "Tactical >=10 (38/28 px), midpoint 9 (25.5/17.5 px), theater <=8 (13/7 px)");
            WarningPhysicsMath.ComputeSphericalArcPoint(0.0, 0.0, 0.0, 1.0, out double nLat, out double nLon);
            WarningPhysicsMath.ComputeSphericalArcPoint(0.0, 179.5, 90.0, 1.0, out double eLat, out double eLon);
            Assert(Math.Abs(nLat - 1.0) < 1e-4 && Math.Abs(nLon) < 1e-4 &&
                   Math.Abs(eLat) < 1e-4 && Math.Abs(eLon - (-179.5)) < 1e-4,
                "Warning.SphericalArc", $"Great-circle arc point handles north and antimeridian wraparound ({eLat:0.###}, {eLon:0.###})");

            // 11. ElintJournalStore Alert and non-radar labels (Pitbull seeker & MAWS plume).
            Assert(ElintJournalStore.Alert("LOCK") &&
                   ElintJournalStore.Alert("LAUNCH") &&
                   ElintJournalStore.Alert("PITBULL") &&
                   ElintJournalStore.Alert("MAWS") &&
                   !ElintJournalStore.Alert("SEARCH") &&
                   !ElintJournalStore.Alert("TRACK"),
                "Warning.JournalAlert", "Alert matches LOCK, LAUNCH, PITBULL, MAWS only");
            var wJournal = new ElintJournalStore();
            var seekerObs = new ElintObservation
            {
                EmitterKey = -(0x20000001),
                PlatformKey = 101,
                State = "PITBULL",
                SourceKind = WarningSourceKind.ActiveSeeker,
                WarningOnly = true
            };
            var mawsObs = new ElintObservation
            {
                EmitterKey = -(0x20000002),
                PlatformKey = 102,
                State = "MAWS",
                SourceKind = WarningSourceKind.MawsPlume,
                WarningOnly = true
            };
            var seekerRec = wJournal.Observe(seekerObs, 10.0, 14.0).Snapshot;
            var mawsRec = wJournal.Observe(mawsObs, 10.0, 14.0).Snapshot;
            Assert(seekerRec.EmitterLabel == "Unknown seeker" &&
                   mawsRec.EmitterLabel == "IR/UV plume" &&
                   seekerRec.EmitterLabel != "Unknown jammer" &&
                   mawsRec.EmitterLabel != "Unknown jammer",
                "Warning.JournalLabels", "Pitbull labeled Unknown seeker and MAWS labeled IR/UV plume");

            // 12. LocalTerminalOnly autonomous seeker threat eligibility (e.g. AIM-120D3 severs launcher datalink at pitbull).
            Assert(WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: false,
                isLocalTerminalOnly: false, isAutonomousSeeker: false, isSeekerActive: false,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.NormalActive", "live link");
            Assert(WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: true, isSeekerActive: true,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.LocalTerminalAutonomous", "local terminal ARH");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: true, isSeekerActive: true,
                seekerMalfunction: true, targetLost: false), "Warning.Threat.MalfunctionExcluded", "malfunction");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: true, isSeekerActive: true,
                seekerMalfunction: false, targetLost: true), "Warning.Threat.TargetLostExcluded", "target lost");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: true, isSeekerActive: false,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.InactiveSeekerExcluded", "inactive seeker");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: false, isAutonomousSeeker: true, isSeekerActive: true,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.NonLocalLostLinkExcluded", "non-local lost link");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: false, isSeekerActive: true,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.NonAutonomousExcluded", "SARH/non-autonomous");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: true, hasControl: true, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: true, isSeekerActive: true,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.DestroyedExcluded", "destroyed");
            Assert(!WarningPhysicsMath.IsMissileEligibleAsThreat(
                isDestroyed: false, hasControl: false, connectionLostForever: true,
                isLocalTerminalOnly: true, isAutonomousSeeker: true, isSeekerActive: true,
                seekerMalfunction: false, targetLost: false), "Warning.Threat.NoControlExcluded", "no control");

            // 13. Zero-GC check on WarningPhysicsMath hot loop.
            float acc = 0f;
            acc += WarningPhysicsMath.AngularDifferenceDeg(359f, 1f);
            acc += WarningPhysicsMath.QuantizeBearing(123f, 25f, ReceiverTier.EarlyDigital, 42, 7, out _);
            long startBytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                acc += WarningPhysicsMath.AngularDifferenceDeg(i * 0.3f, 355f);
                acc += WarningPhysicsMath.QuantizeBearing(i * 0.5f, 25f, ReceiverTier.EarlyDigital, i, 7, out _);
                if (WarningPhysicsMath.EvaluateRadarIlluminationAngle(false, 1.2f, 1.1f, 15f))
                    acc += 1f;
                acc += WarningPhysicsMath.ComputeAdaptiveConeTargetPx(9.0f, i % 2 == 0);
                acc += WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(9f, 45.0, WarningPhysicsMath.SelectedConeTargetPx);
                acc += WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.Pitbull, i * 0.05);
                acc += WarningPhysicsMath.ComputeConeWidthDeg(i % 2 == 0 ? 5f : 45f);
                if (WarningPhysicsMath.ShouldShowSectorErrorArc(45f))
                {
                    WarningPhysicsMath.ComputeSphericalArcPoint(35.0, 20.0, i * 0.1, 0.5, out double la, out double lo);
                    acc += (float)(la + lo) * 0.0001f;
                }
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - startBytes;
            Assert(alloc == 0 && acc > 0f, "Warning.ZeroGc", $"{alloc} bytes");
        }
    }
}
