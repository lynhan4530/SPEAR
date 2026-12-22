#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Data;
using SeaPower;

namespace DynamicEwMod.Physics
{
    internal enum WarningThreatState
    {
        None = 0,
        Search = 1,
        Track = 2,
        Lock = 3,
        MawsPlume = 4,
        Launch = 5,
        Pitbull = 6
    }

    internal enum WarningSourceKind
    {
        None = 0,
        Radar = 1,
        ActiveSeeker = 2,
        CommandBeam = 3,
        MawsPlume = 4
    }

    /// <summary>
    /// Pure, allocation-free physics and bearing-uncertainty math for RWR, ESM, and MAWS warnings.
    /// Safe to compile and unit-test without Unity runtime assemblies.
    /// </summary>
    internal static class WarningPhysicsMath
    {
        public const float UnityPerNmi = 27.559496f;
        public const double MetersPerDegreeLat = 111319.49079327358;
        public const double EarthCircumferenceMeters = Math.PI * 12756274.0;

        public const float SlewLagGraceDeg = 5.0f;
        public const float MinSpillHalfBeamDeg = 1.5f;
        public const float ShortRangeSidelobeNm = 12.0f;
        public const float ShortRangeSidelobeHalfDeg = 12.0f;

        public const float MinSeekerNarrowFovDeg = 3.0f;
        public const float MaxSeekerNarrowFovDeg = 15.0f;
        public const float MaxSeekerWideFovDeg = 45.0f;

        public const float CoarseBearingThresholdDeg = 45.0f;
        public const float CoarseSectorArcThresholdDeg = 20.0f;
        public const float MaxSectorArcHalfSpanDeg = 90.0f;
        public const float PrecisionConeWidthDeg = 14.0f;
        public const float DefaultConeWidthDeg = 16.0f;
        public const float CoarseConeWidthDeg = 18.0f;
        public const float SelectedConeTargetPx = 38.0f;
        public const float FleetConeTargetPx = 28.0f;
        public const float SelectedConeMinTargetPx = 13.0f;
        public const float FleetConeMinTargetPx = 7.0f;
        public const float TacticalConeZoom = 10.0f;
        public const float TheaterConeZoom = 8.0f;
        public const float SectorArcMinZoom = 8.5f;
        public const float DefaultPlumeRangeNm = 15.0f;
        public const float DefaultDualBandPlumeRangeNm = 18.0f;
        public const float DefaultDualBandGlideRangeNm = 6.5f;

        public const float WarningHoldSeconds = 4.0f;
        public const float SearchHoldSeconds = 8.0f;
        public const float BearingDriftWindowSeconds = 12.0f;
        public const float CrossUnitLockVoiceSpacingSeconds = 2.5f;
        public const float DefaultLockAlertCooldownSeconds = 30.0f;
        public const float DefaultLaunchAlertCooldownSeconds = 12.0f;

        // S | C | X | Ku for generic vanilla placeholder RWR entries.
        internal const uint GenericPlaceholderBandMask =
            (uint)Globals.Frequency.S_Band |
            (uint)Globals.Frequency.C_Band |
            (uint)Globals.Frequency.X_Band |
            (uint)Globals.Frequency.Ku_Band;

        public static readonly string[] MawsDualBandAllowList =
        {
            "EODAS",
            "AAQ-37",
            "NG_DAS",
            "101KS-V",
            "Vampir",
            "eu_sirius",
            "eu_gatekeeper",
            "EOMS_NG"
        };

        public static readonly string[] MawsPlumeOnlyAllowList =
        {
            "AAR-47",
            "AAR-54",
            "AAR-57",
            "MAWS",
            "101KS-P"
        };

        public static readonly string[] MawsExplicitDenyList =
        {
            "ATFLIR",
            "SNIPER",
            "LITENING",
            "EOTS",
            "AAQ-40",
            "101KS-L",
            "101KS-U"
        };

        public static float Wrap360(float deg)
        {
            if (float.IsNaN(deg) || float.IsInfinity(deg))
                return 0f;
            float r = deg % 360f;
            if (r < 0f)
                r += 360f;
            if (r >= 360f)
                r = 0f;
            return r;
        }

        public static float AngularDifferenceDeg(float a, float b)
        {
            float d = Math.Abs(Wrap360(a) - Wrap360(b));
            return d > 180f ? 360f - d : d;
        }

        public static int DisplayPriority(WarningThreatState state)
        {
            switch (state)
            {
                case WarningThreatState.Pitbull: return 6;
                case WarningThreatState.MawsPlume: return 5;
                case WarningThreatState.Launch: return 4;
                case WarningThreatState.Lock: return 3;
                case WarningThreatState.Track: return 2;
                case WarningThreatState.Search: return 1;
                default: return 0;
            }
        }

        public static string StateLabel(WarningThreatState state)
        {
            switch (state)
            {
                case WarningThreatState.Search: return "SEARCH";
                case WarningThreatState.Track: return "TRACK";
                case WarningThreatState.Lock: return "LOCK";
                case WarningThreatState.Launch: return "LAUNCH";
                case WarningThreatState.Pitbull: return "PITBULL";
                case WarningThreatState.MawsPlume: return "MAWS";
                default: return string.Empty;
            }
        }

        public static bool IsActionableAlert(WarningThreatState state) =>
            state == WarningThreatState.Lock ||
            state == WarningThreatState.MawsPlume ||
            state == WarningThreatState.Launch ||
            state == WarningThreatState.Pitbull;

        public static bool IsWithinMainlobe(float offAxisDeg, float beamWidthDeg, float sideLobeMarginDeg)
        {
            if (float.IsNaN(offAxisDeg) || float.IsInfinity(offAxisDeg))
                return false;
            float halfBeam = beamWidthDeg > 0f ? beamWidthDeg * 0.5f : 0f;
            float margin = sideLobeMarginDeg > 0f ? sideLobeMarginDeg : 0f;
            return Math.Abs(offAxisDeg) <= halfBeam + margin;
        }

        public static bool EvaluateRadarIlluminationAngle(bool isOwnTarget, float offAxisDeg, float beamWidthDeg, float rangeNm)
        {
            if (isOwnTarget)
            {
                // Keep a dish slew-lag grace on the radar's assigned/guided target so high-G turns do not drop warnings.
                return IsWithinMainlobe(offAxisDeg, beamWidthDeg, SlewLagGraceDeg);
            }

            float halfBeam = Math.Max(beamWidthDeg > 0f ? beamWidthDeg * 0.5f : 0f, MinSpillHalfBeamDeg);
            if (Math.Abs(offAxisDeg) <= halfBeam)
                return true;

            if (rangeNm >= 0f && rangeNm <= ShortRangeSidelobeNm && Math.Abs(offAxisDeg) <= ShortRangeSidelobeHalfDeg)
                return true;

            return false;
        }

        public static bool EvaluateActiveSeekerBeamAngle(bool isLocked, float narrowFovDeg, float wideFovDeg, float offAxisDeg)
        {
            float fov;
            if (isLocked)
            {
                float raw = narrowFovDeg > 0f ? narrowFovDeg : 8.0f;
                fov = Clamp(raw, MinSeekerNarrowFovDeg, MaxSeekerNarrowFovDeg);
            }
            else
            {
                float raw = wideFovDeg > 0f ? wideFovDeg : 30.0f;
                fov = Clamp(raw, MinSeekerNarrowFovDeg, MaxSeekerWideFovDeg);
            }
            return Math.Abs(offAxisDeg) <= fov * 0.5f;
        }

        public static float TierFloorHalfErrorDeg(ReceiverTier tier)
        {
            switch (tier)
            {
                case ReceiverTier.Analog: return 15.0f;
                case ReceiverTier.EarlyDigital: return 5.0f;
                case ReceiverTier.Wideband: return 1.5f;
                default: return 5.0f;
            }
        }

        public static float QuantizeBearing(
            float trueBearingDeg,
            float angularResolutionDeg,
            ReceiverTier tier,
            int emitterSeed,
            long timeWindow,
            out float halfErrorDeg)
        {
            float clean = Wrap360(trueBearingDeg);
            float res = angularResolutionDeg > 0f ? angularResolutionDeg : 10f;
            float tierFloor = TierFloorHalfErrorDeg(tier);

            if (res >= CoarseBearingThresholdDeg)
            {
                halfErrorDeg = Math.Max(res * 0.5f, tierFloor);
                float sectorCenter = (float)(Math.Round(clean / res) * res);
                return Wrap360(sectorCenter);
            }

            halfErrorDeg = Math.Max(res * 0.5f, tierFloor);
            float u = DeterministicSignedUnit(emitterSeed, timeWindow);
            return Wrap360(clean + u * halfErrorDeg);
        }

        public static int RoundBearingForDisplay(float bearingDeg, float angularResolutionDeg)
        {
            float clean = Wrap360(bearingDeg);
            if (angularResolutionDeg >= CoarseBearingThresholdDeg)
                clean = Wrap360((float)(Math.Round(clean / angularResolutionDeg) * angularResolutionDeg));
            int rounded = (int)Math.Round(clean) % 360;
            return rounded < 0 ? rounded + 360 : rounded;
        }

        public static string FormatSectorBearing(float bearingDeg, float angularResolutionDeg)
        {
            int rounded = RoundBearingForDisplay(bearingDeg, angularResolutionDeg);
            return angularResolutionDeg >= CoarseBearingThresholdDeg
                ? $"~{rounded:000}°"
                : $"{rounded:000}°";
        }

        public static long ComputeTimeWindow(double missionSeconds, float windowSeconds = BearingDriftWindowSeconds)
        {
            if (windowSeconds <= 0.1f || double.IsNaN(missionSeconds) || double.IsInfinity(missionSeconds))
                return 0L;
            return (long)Math.Floor(Math.Max(0.0, missionSeconds) / windowSeconds);
        }

        public static float DeterministicSignedUnit(int seed, long timeWindow)
        {
            unchecked
            {
                ulong z = ((ulong)(uint)seed << 32) ^ (ulong)timeWindow ^ 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                z = z ^ (z >> 31);
                // Map upper 24 bits evenly into [-1, 1].
                float unit = (z >> 40) / 16777215.0f;
                return unit * 2.0f - 1.0f;
            }
        }

        public static bool CanAnalogDetectTws(RadarEccmTier radarTier, bool isLpi) =>
            !isLpi && radarTier < RadarEccmTier.AESA;

        public static bool ShouldFireAlert(
            double now,
            double lastAlertTime,
            WarningThreatState lastState,
            WarningThreatState newState,
            float baseCooldownSeconds)
        {
            if (newState <= WarningThreatState.Track)
                return false;
            if (lastState == WarningThreatState.None || double.IsNegativeInfinity(lastAlertTime))
                return true;
            if (newState > lastState)
                return true;
            if (now < lastAlertTime)
                return true;
            return (now - lastAlertTime) >= baseCooldownSeconds;
        }

        public static bool ShouldPlayVoice(
            double now,
            double lastCrossUnitLockVoiceTime,
            WarningThreatState state,
            bool simultaneousVoiceovers,
            float antiPileupSeconds = CrossUnitLockVoiceSpacingSeconds)
        {
            if (state <= WarningThreatState.Track)
                return false;
            if (simultaneousVoiceovers)
                return true;
            // Launch, Pitbull, and MAWS alerts always preempt the voice channel floor.
            if (state != WarningThreatState.Lock)
                return true;
            if (double.IsNegativeInfinity(lastCrossUnitLockVoiceTime) || now < lastCrossUnitLockVoiceTime)
                return true;
            return (now - lastCrossUnitLockVoiceTime) >= antiPileupSeconds;
        }

        public static bool EvaluateMawsDetection(
            bool hasMawsEquipment,
            bool motorBurning,
            bool hasDualBandOrEodas,
            float rangeNm,
            float maxPlumeRangeNm,
            float maxGlideRangeNm,
            bool hasLos)
        {
            if (!hasMawsEquipment || !hasLos || rangeNm < 0f || float.IsNaN(rangeNm))
                return false;

            if (motorBurning)
                return rangeNm <= maxPlumeRangeNm;

            return hasDualBandOrEodas && rangeNm <= maxGlideRangeNm;
        }

        public static bool MatchMawsEquipmentName(string sensorSystemName, out bool hasDualBandOrEodas)
        {
            hasDualBandOrEodas = false;
            if (string.IsNullOrEmpty(sensorSystemName))
                return false;

            for (int i = 0; i < MawsExplicitDenyList.Length; i++)
            {
                if (sensorSystemName.IndexOf(MawsExplicitDenyList[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            for (int i = 0; i < MawsDualBandAllowList.Length; i++)
            {
                if (sensorSystemName.IndexOf(MawsDualBandAllowList[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hasDualBandOrEodas = true;
                    return true;
                }
            }

            for (int i = 0; i < MawsPlumeOnlyAllowList.Length; i++)
            {
                if (sensorSystemName.IndexOf(MawsPlumeOnlyAllowList[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        public static bool IsGenericPlaceholderRwr(string systemName)
        {
            if (string.IsNullOrEmpty(systemName))
                return false;
            return systemName.IndexOf("AircraftRWR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   systemName.IndexOf("VesselRWR", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   systemName.IndexOf("SPO-15", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool EvaluateBandCoverage(Globals.Frequency emitterBand, uint receiverBandMask, bool isGenericPlaceholder)
        {
            if (emitterBand == Globals.Frequency.Undefined)
                return true;
            uint mask = isGenericPlaceholder ? (receiverBandMask | GenericPlaceholderBandMask) : receiverBandMask;
            if (mask == 0u)
                return false;
            return (mask & (uint)emitterBand) != 0u;
        }

        public static bool EvaluateBandCoverage(Globals.Frequency emitterBand, List<Globals.Frequency> receiverBands, bool isGenericPlaceholder)
        {
            if (emitterBand == Globals.Frequency.Undefined)
                return true;
            uint mask = 0u;
            if (receiverBands != null)
            {
                for (int i = 0; i < receiverBands.Count; i++)
                    mask |= (uint)receiverBands[i];
            }
            return EvaluateBandCoverage(emitterBand, mask, isGenericPlaceholder);
        }

        public static WarningThreatState ClassifyRadarWarningState(
            bool isDatalinkGuidance,
            bool isTargetingRadar,
            bool isGuiding,
            bool hasAssociatedTargets,
            bool hasRadioCommandMissile,
            bool hasHatwSarhMissile,
            bool hasDatalinkSarhTerminalMissile,
            bool isAssignedToReceiver,
            ReceiverTier receiverTier,
            RadarEccmTier radarTier,
            bool isLpi)
        {
            // Mid-course datalink uplink radars (e.g. SPY-1A) stay silent as Search/Track — never Lock/Launch.
            if (isDatalinkGuidance)
            {
                if (isAssignedToReceiver && (receiverTier != ReceiverTier.Analog || CanAnalogDetectTws(radarTier, isLpi)))
                    return WarningThreatState.Track;
                return WarningThreatState.Search;
            }

            if (hasRadioCommandMissile || hasHatwSarhMissile || hasDatalinkSarhTerminalMissile)
                return WarningThreatState.Launch;

            if (isTargetingRadar && isGuiding && hasAssociatedTargets)
                return WarningThreatState.Lock;

            if (isAssignedToReceiver)
            {
                if (receiverTier == ReceiverTier.Analog && !CanAnalogDetectTws(radarTier, isLpi))
                    return WarningThreatState.Search;
                return WarningThreatState.Track;
            }

            return WarningThreatState.Search;
        }

        public static float ComputeAdaptiveConeTargetPx(float zoomLevel, bool isSelectedUnit)
        {
            float maxPx = isSelectedUnit ? SelectedConeTargetPx : FleetConeTargetPx;
            float minPx = isSelectedUnit ? SelectedConeMinTargetPx : FleetConeMinTargetPx;
            if (float.IsNaN(zoomLevel) || float.IsInfinity(zoomLevel))
                return minPx;
            if (zoomLevel >= TacticalConeZoom)
                return maxPx;
            if (zoomLevel <= TheaterConeZoom)
                return minPx;

            float t = (zoomLevel - TheaterConeZoom) / (TacticalConeZoom - TheaterConeZoom);
            return minPx + (maxPx - minPx) * t;
        }

        public static bool ShouldShowSectorErrorArcAtZoom(float halfErrorDeg, float zoomLevel) =>
            ShouldShowSectorErrorArc(halfErrorDeg) &&
            !float.IsNaN(zoomLevel) &&
            !float.IsInfinity(zoomLevel) &&
            zoomLevel >= SectorArcMinZoom;

        public static float ComputeAdaptiveWedgeRangeDeg(
            float zoomLevel,
            double centerLatDeg,
            float targetPx,
            float minDeg = 0.004f,
            float maxDeg = 12.0f)
        {
            if (float.IsNaN(zoomLevel) || float.IsInfinity(zoomLevel) || targetPx <= 0f)
                return minDeg;

            double latRad = Math.Abs(centerLatDeg) * (Math.PI / 180.0);
            double cosLat = Math.Max(0.0, Math.Cos(latRad));
            double isoFactor = Math.Max(0.35, Math.Sqrt(cosLat));
            double scalePxPerMeter = (256.0 * Math.Pow(2.0, zoomLevel) / EarthCircumferenceMeters) / isoFactor;
            if (scalePxPerMeter <= 1e-12)
                return maxDeg;

            double rangeDeg = targetPx / scalePxPerMeter / MetersPerDegreeLat;
            if (rangeDeg < minDeg) return minDeg;
            if (rangeDeg > maxDeg) return maxDeg;
            return (float)rangeDeg;
        }

        public static float ComputeConeWidthDeg(float halfErrorDeg)
        {
            if (float.IsNaN(halfErrorDeg) || float.IsInfinity(halfErrorDeg))
                return DefaultConeWidthDeg;
            if (halfErrorDeg <= 6.0f)
                return PrecisionConeWidthDeg;
            if (halfErrorDeg >= CoarseSectorArcThresholdDeg)
                return CoarseConeWidthDeg;
            return DefaultConeWidthDeg;
        }

        public static bool ShouldShowSectorErrorArc(float halfErrorDeg) =>
            !float.IsNaN(halfErrorDeg) &&
            !float.IsInfinity(halfErrorDeg) &&
            halfErrorDeg >= CoarseSectorArcThresholdDeg;

        public static float ComputeSectorErrorHalfSpanDeg(float halfErrorDeg)
        {
            if (float.IsNaN(halfErrorDeg) || float.IsInfinity(halfErrorDeg))
                return CoarseSectorArcThresholdDeg;
            return Clamp(halfErrorDeg, CoarseSectorArcThresholdDeg, MaxSectorArcHalfSpanDeg);
        }

        public static void ComputeSphericalArcPoint(
            double centerLatDeg,
            double centerLonDeg,
            double bearingDeg,
            double angularRadiusDeg,
            out double outLatDeg,
            out double outLonDeg)
        {
            const double DegToRad = Math.PI / 180.0;
            const double RadToDeg = 180.0 / Math.PI;

            double lat1 = centerLatDeg * DegToRad;
            double lon1 = centerLonDeg * DegToRad;
            double brg = bearingDeg * DegToRad;
            double dist = angularRadiusDeg * DegToRad;

            double sinLat1 = Math.Sin(lat1);
            double cosLat1 = Math.Cos(lat1);
            double sinDist = Math.Sin(dist);
            double cosDist = Math.Cos(dist);

            double sinLat2 = sinLat1 * cosDist + cosLat1 * sinDist * Math.Cos(brg);
            if (sinLat2 > 1.0) sinLat2 = 1.0;
            else if (sinLat2 < -1.0) sinLat2 = -1.0;

            double lat2 = Math.Asin(sinLat2);
            double y = Math.Sin(brg) * sinDist * cosLat1;
            double x = cosDist - sinLat1 * sinLat2;
            double lon2 = lon1 + Math.Atan2(y, x);

            double lonDeg = lon2 * RadToDeg;
            while (lonDeg > 180.0) lonDeg -= 360.0;
            while (lonDeg < -180.0) lonDeg += 360.0;

            outLatDeg = lat2 * RadToDeg;
            outLonDeg = lonDeg;
        }

        public static float ComputePulseAlphaFactor(WarningThreatState state, double unscaledTime)
        {
            double t = unscaledTime;
            if (double.IsNaN(t) || double.IsInfinity(t))
                t = 0.0;

            float raw;
            switch (state)
            {
                case WarningThreatState.Launch:
                    raw = 0.45f + 0.55f * (0.5f + 0.5f * (float)Math.Sin(t * Math.PI * 2.0 * 1.8));
                    break;
                case WarningThreatState.Pitbull:
                    raw = 0.40f + 0.60f * (0.5f + 0.5f * (float)Math.Sin(t * Math.PI * 2.0 * 3.5));
                    break;
                case WarningThreatState.MawsPlume:
                    raw = 0.45f + 0.55f * (0.5f + 0.5f * (float)Math.Sin(t * Math.PI * 2.0 * 2.4));
                    break;
                default:
                    return 1.0f;
            }
            // Quantize pulse phase to 10 steps to avoid redundant GPU uploads every frame.
            return (float)Math.Round(raw * 10.0f) * 0.1f;
        }

        public static bool IsMissileEligibleAsThreat(
            bool isDestroyed,
            bool hasControl,
            bool connectionLostForever,
            bool isLocalTerminalOnly,
            bool isAutonomousSeeker,
            bool isSeekerActive,
            bool seekerMalfunction,
            bool targetLost)
        {
            if (isDestroyed || !hasControl)
                return false;
            if (!connectionLostForever)
                return true;
            // LocalTerminalOnly=True severs the launcher datalink on entering TerminalApproach (Missile.cs:925-931)
            // while the missile continues autonomous terminal homing on its own active/passive seeker.
            return isLocalTerminalOnly && isAutonomousSeeker && isSeekerActive && !seekerMalfunction && !targetLost;
        }

        private static float Clamp(float v, float min, float max) =>
            v < min ? min : (v > max ? max : v);
    }
}
