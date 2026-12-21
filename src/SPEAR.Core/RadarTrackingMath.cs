using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Immutable zero-GC track uncertainty evaluation output for a single radar-target pair.
    /// </summary>
    public readonly struct RadarTrackingResult
    {
        /// <summary>Physical 1-sigma bearing error in degrees (used by SPEAR.Seeker DL cues and diagnostics).</summary>
        public readonly float SigmaThetaDeg;

        /// <summary>Physical 1-sigma range error in meters.</summary>
        public readonly float SigmaRangeMeters;

        /// <summary>Linear 1-sigma bearing error written directly to ECS TrackBearing.Estimate.Error (degrees).</summary>
        public readonly float EcsBearingErrorDeg;

        /// <summary>Linear 1-sigma range error written directly to ECS TrackRangeInMeters.Estimate.Error (meters).</summary>
        public readonly float EcsRangeErrorMeters;

        /// <summary>3D elevation-beam 1-sigma altitude error in meters (0 for 2D search radars on airborne targets).</summary>
        public readonly float AltitudeSigmaMeters;

        /// <summary>True when this radar provides 3D altitude for the evaluated target domain.</summary>
        public readonly bool Has3DAltitude;

        /// <summary>True for an undamaged, actively locked FireControlRadar (non-singular crisp pin).</summary>
        public readonly bool IsCrispLock;

        /// <summary>Effective linear signal-to-noise ratio used to compute uncertainty.</summary>
        public readonly float SnrEff;

        public RadarTrackingResult(
            float sigmaThetaDeg,
            float sigmaRangeMeters,
            float ecsBearingErrorDeg,
            float ecsRangeErrorMeters,
            float altitudeSigmaMeters,
            bool has3DAltitude,
            bool isCrispLock,
            float snrEff)
        {
            SigmaThetaDeg = sigmaThetaDeg;
            SigmaRangeMeters = sigmaRangeMeters;
            EcsBearingErrorDeg = ecsBearingErrorDeg;
            EcsRangeErrorMeters = ecsRangeErrorMeters;
            AltitudeSigmaMeters = altitudeSigmaMeters;
            Has3DAltitude = has3DAltitude;
            IsCrispLock = isCrispLock;
            SnrEff = snrEff;
        }
    }

    /// <summary>
    /// Pure zero-GC radar track uncertainty and 2D/3D altitude precision math (Skolnik split-beam / monopulse law).
    /// Outputs linear 1-sigma values directly compatible with Sea Power's VehicleTMAUpdate / TMAUtils.
    /// </summary>
    public static class RadarTrackingMath
    {
        private const float DegToRad = MathF.PI / 180f;
        private const float RadToDeg = 180f / MathF.PI;
        private const float SnrDetectThreshold = 12.6f; // ~11 dB Swerling-1 Pd=0.5, Pfa=1e-6
        private const float SnrMin = 2.0f;              // 3 dB floor under edge-of-envelope / heavy EW jamming
        private const float SnrMax = 1000.0f;           // 30 dB saturation floor
        private const float RangeSplitFactor = 1.8f;
        private const float CrispLockBearingErrDeg = 1e-4f;
        private const float CrispLockRangeErrMeters = 2.0f;
        private const float CloseRangeGuardMeters = 3f * 1852f;
        // VehiclePositionUpdate.cs:272 computes crossStd = distM * sqrt(bearErr) * (PI/180) / 3.464f
        private const float VpuBearingFactor = (MathF.PI / 180f) / 3.464f;
        private const float VpuCrispVarThreshold = 10500f; // slightly above VehiclePositionUpdate's 10000 m^2 (100 m)

        public const float UnjammedMaxThetaDeg = 2.5f;
        public const float JammedMaxThetaDeg = 4.5f;
        public const float UnjammedMaxCrossMeters = 4500f;
        public const float JammedMaxCrossMeters = 9000f;
        public const float UnjammedMaxRangeMeters = 1500f;
        public const float JammedMaxRangeMeters = 3500f;

        public const float MinAltitudeSigmaMeters = 15f;
        public const float MaxAltitudeSigmaMeters = 1200f;

        public static float FallbackBeamWidthDeg(RfBand band)
        {
            switch (band)
            {
                case RfBand.Vhf: return 6.0f;
                case RfBand.Uhf: return 4.0f;
                case RfBand.L: return 2.5f;
                case RfBand.S: return 1.8f;
                case RfBand.C: return 1.3f;
                default: return 1.0f;
            }
        }

        public static float FallbackRangeResolutionMeters(in RadarProfile profile, bool isFcr)
        {
            if (isFcr)
                return 30f;
            switch (profile.Antenna)
            {
                case RadarAntennaKind.Aesa:
                case RadarAntennaKind.Pesa:
                    return 60f;
                case RadarAntennaKind.Mechanical3D:
                    return 120f;
                default:
                    return 200f;
            }
        }

        public static RadarTrackingResult EvaluateTrackUncertainty(
            in RadarProfile profile,
            bool isFcr,
            bool isFcrCoasting,
            float fcrCoastFrac,
            bool isAirborneTarget,
            float distMeters,
            float r0Meters,
            float rFinalMeters,
            float nominalBeamWidthDeg,
            float broadenedBeamWidthDeg,
            float rangeResolutionMeters,
            bool isJammed,
            float vanillaDamageBearingDeg,
            float vanillaDamageRangeMeters)
        {
            float dM = SanitizePositive(distMeters, 100f);
            if (dM < 100f) dM = 100f;
            float rFinal = SanitizePositive(rFinalMeters, 0f);
            float dmgBear = SanitizePositive(vanillaDamageBearingDeg, 0f);
            float dmgRange = SanitizePositive(vanillaDamageRangeMeters, 0f);

            float bw0 = nominalBeamWidthDeg > 0.05f && float.IsFinite(nominalBeamWidthDeg)
                ? Clamp(nominalBeamWidthDeg, 0.25f, 15.0f)
                : FallbackBeamWidthDeg(profile.Band);

            float bwEff = broadenedBeamWidthDeg > 0.05f && float.IsFinite(broadenedBeamWidthDeg)
                ? Clamp(broadenedBeamWidthDeg, 0.25f, 40.0f)
                : bw0;

            float rangeRes = rangeResolutionMeters > 1.0f && float.IsFinite(rangeResolutionMeters)
                ? Clamp(rangeResolutionMeters, 5.0f, 1500.0f)
                : FallbackRangeResolutionMeters(in profile, isFcr);

            // Effective SNR scales as (R_final / d)^4 around the Swerling-1 detection threshold.
            float ratio = rFinal / dM;
            float ratioSq = ratio * ratio;
            float snrRaw = SnrDetectThreshold * ratioSq * ratioSq;
            float snrEff = Clamp(SanitizePositive(snrRaw, SnrMin), SnrMin, SnrMax);
            float snrTerm = MathF.Sqrt(2.0f * snrEff);

            float km;
            float thetaFloorDeg;
            float rangeFloorM;
            if (isFcr)
            {
                km = 2.2f;
                thetaFloorDeg = 0.04f;
                rangeFloorM = 10f;
            }
            else
            {
                switch (profile.Antenna)
                {
                    case RadarAntennaKind.Aesa:
                        km = 1.9f;
                        thetaFloorDeg = 0.08f;
                        rangeFloorM = 20f;
                        break;
                    case RadarAntennaKind.Pesa:
                        km = 1.7f;
                        thetaFloorDeg = 0.10f;
                        rangeFloorM = 25f;
                        break;
                    case RadarAntennaKind.Mechanical3D:
                        km = 1.4f;
                        thetaFloorDeg = 0.16f;
                        rangeFloorM = 40f;
                        break;
                    default:
                        km = 1.15f;
                        thetaFloorDeg = 0.25f;
                        rangeFloorM = 60f;
                        break;
                }
            }

            float thTerm = bwEff / (km * snrTerm);
            float sigmaThetaDeg = MathF.Sqrt(thTerm * thTerm + thetaFloorDeg * thetaFloorDeg);

            float rTerm = rangeRes / (RangeSplitFactor * snrTerm);
            float sigmaRangeM = MathF.Sqrt(rTerm * rTerm + rangeFloorM * rangeFloorM);

            // Fire-safe caps keep search-radar ellipses well under AI/AirStrike's 20 nmi abort threshold.
            float maxThetaDeg = isJammed ? JammedMaxThetaDeg : UnjammedMaxThetaDeg;
            float maxCrossM = isJammed ? JammedMaxCrossMeters : UnjammedMaxCrossMeters;
            float maxRangeM = isJammed ? JammedMaxRangeMeters : UnjammedMaxRangeMeters;

            float maxThetaFromCross = (maxCrossM / dM) * RadToDeg;
            float thetaCap = maxThetaFromCross < maxThetaDeg ? maxThetaFromCross : maxThetaDeg;
            if (thetaCap < thetaFloorDeg) thetaCap = thetaFloorDeg;

            if (sigmaThetaDeg > thetaCap) sigmaThetaDeg = thetaCap;
            if (sigmaRangeM > maxRangeM) sigmaRangeM = maxRangeM;

            // Coasting FCR grows uncertainty smoothly so lock degradation opens the yellow ring before drop.
            float coastFrac = Clamp(SanitizePositive(fcrCoastFrac, 0f), 0f, 1f);
            bool activeCoasting = isFcr && isFcrCoasting;
            if (activeCoasting)
            {
                float coastCrossM = 150f + 650f * coastFrac * coastFrac;
                float coastThetaDeg = Clamp(MathF.Atan2(coastCrossM, dM) * RadToDeg, 0.1f, JammedMaxThetaDeg);
                float coastRangeM = 60f + 350f * coastFrac;
                if (coastThetaDeg > sigmaThetaDeg) sigmaThetaDeg = coastThetaDeg;
                if (coastRangeM > sigmaRangeM) sigmaRangeM = coastRangeM;
            }

            // Preserve vanilla damaged-radar linear error floors (never let SPEAR shrink damage degradation).
            if (dmgBear > sigmaThetaDeg) sigmaThetaDeg = dmgBear;
            if (dmgRange > sigmaRangeM) sigmaRangeM = dmgRange;

            bool isCrispLock = isFcr && !activeCoasting && dmgBear <= 0f && dmgRange <= 0f;
            float ecsBear;
            float ecsRng;
            if (isCrispLock)
            {
                // Non-singular tiny floor prevents TMAUtils NaN/NumericalResets; Vehicle postfix zeros Eigpairs <= 15 m.
                ecsBear = CrispLockBearingErrDeg;
                ecsRng = CrispLockRangeErrMeters;
            }
            else
            {
                ecsBear = sigmaThetaDeg;
                ecsRng = sigmaRangeM;

                // Close-range crisp-pin guard: ensure coasting FCR or heavily jammed tracks at >= 3 nmi
                // do not accidentally fall below VehiclePositionUpdate's 100 m crisp-pin threshold.
                if ((activeCoasting || isJammed) && dM >= CloseRangeGuardMeters)
                {
                    float physCrossM = dM * sigmaThetaDeg * DegToRad;
                    if (physCrossM > 150f || sigmaRangeM > 150f)
                    {
                        float crossVpu = dM * MathF.Sqrt(MathF.Max(ecsBear, 1e-6f)) * VpuBearingFactor;
                        if (crossVpu * crossVpu <= VpuCrispVarThreshold && ecsRng <= VpuCrispVarThreshold)
                        {
                            float denom = dM * VpuBearingFactor;
                            float requiredBear = (105f / denom) * (105f / denom);
                            // Between 3.0 and 4.8 nmi requiredBear is 4.6-14.1 deg; allow ecsBear up to 14.5 deg
                            // while keeping physical sigmaThetaDeg capped at JammedMaxThetaDeg (4.5 deg).
                            ecsBear = Clamp(requiredBear, ecsBear, 14.5f);
                        }
                    }
                }
            }

            bool has3DAltitude = !isAirborneTarget || isFcr || profile.Is3D;
            float altSigmaM = 0f;
            if (has3DAltitude && isAirborneTarget)
            {
                float bwVert = (profile.Antenna == RadarAntennaKind.Mechanical3D && !isFcr) ? bw0 * 1.4f : bw0;
                float elFloor = isFcr
                    ? 0.05f
                    : ((profile.Antenna == RadarAntennaKind.Aesa || profile.Antenna == RadarAntennaKind.Pesa) ? 0.12f : 0.25f);
                float elTerm = bwVert / (km * snrTerm);
                float sigmaElDeg = MathF.Sqrt(elTerm * elTerm + elFloor * elFloor);
                float rawAltSigmaM = dM * sigmaElDeg * DegToRad + (activeCoasting ? 400f * coastFrac : 0f);
                altSigmaM = Clamp(rawAltSigmaM, MinAltitudeSigmaMeters, MaxAltitudeSigmaMeters);
            }

            return new RadarTrackingResult(
                sigmaThetaDeg,
                sigmaRangeM,
                ecsBear,
                ecsRng,
                altSigmaM,
                has3DAltitude,
                isCrispLock,
                snrEff);
        }

        /// <summary>
        /// Deterministic sweep-bucketed 3D altitude perturbation in [-0.7 * sigma, +0.7 * sigma] meters.
        /// Eliminates per-frame UI flicker while tightening smoothly as range closes or FCR locks on.
        /// </summary>
        public static float ComputeDeterministicAltitudeOffsetMeters(
            int targetUid,
            int radarHash,
            double missionElapsedSec,
            float sweepPeriodSec,
            float altSigmaMeters)
        {
            if (altSigmaMeters <= 0f || !float.IsFinite(altSigmaMeters))
                return 0f;

            float bucketLen = sweepPeriodSec > 2.0f && float.IsFinite(sweepPeriodSec) ? sweepPeriodSec : 2.0f;
            double safeTime = double.IsFinite(missionElapsedSec) && missionElapsedSec >= 0.0 ? missionElapsedSec : 0.0;
            int bucket = (int)(safeTime / bucketLen);

            unchecked
            {
                uint h = (uint)(targetUid * 73856093) ^ (uint)(radarHash * 19349663) ^ (uint)(bucket * 83492791) ^ 0x9E3779B9u;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                float u = ((h & 0xFFFFu) / 32767.5f) - 1.0f; // [-1, +1]
                return u * altSigmaMeters * 0.7f;
            }
        }

        /// <summary>
        /// Returns true when a weapon launch applies a guidance penalty that differs from the
        /// launcher magazine's shared AmmunitionParameters baseline and must therefore be isolated
        /// onto a per-missile shallow clone instead of mutating the shared magazine parameters.
        /// </summary>
        public static bool ShouldIsolateGuidancePenalty(float magazinePenalty, float launchPenalty)
        {
            float baseline = float.IsFinite(magazinePenalty) ? magazinePenalty : 0f;
            return float.IsFinite(launchPenalty) && MathF.Abs(launchPenalty - baseline) > 1e-6f;
        }

        /// <summary>
        /// Zero-GC check for an "&lt;altitudePrefix&gt;" line (either after '\n' or at index 0)
        /// inside MapUnitViewModel.ContactInfoLine3.
        /// </summary>
        public static bool ContainsMapAltitudeLine(string? text, string? altitudePrefix)
        {
            return FindMapAltitudeLineIndex(text, altitudePrefix, out _, out _) >= 0;
        }

        /// <summary>
        /// Removes only the single altitude line from MapUnitViewModel.ContactInfoLine3,
        /// preserving both preceding text (range / emissions) and any trailing lines appended by other
        /// tactical map mods (e.g. "\nCPA: ..."). Allocates 0 bytes when no altitude line is present.
        /// </summary>
        public static bool TryStripMapAltitudeLine(string? text, string? altitudePrefix, out string stripped)
        {
            int idx = FindMapAltitudeLineIndex(text, altitudePrefix, out int prefixLen, out bool hasLeadingNewline);
            if (idx < 0 || text == null)
            {
                stripped = text ?? string.Empty;
                return false;
            }

            int contentStart = hasLeadingNewline ? idx + 1 : idx;
            int nextNl = text.IndexOf('\n', contentStart + prefixLen);
            if (nextNl < 0)
            {
                stripped = idx == 0 ? string.Empty : text.Substring(0, idx);
            }
            else if (idx == 0)
            {
                stripped = text.Substring(nextNl + 1);
            }
            else
            {
                stripped = text.Substring(0, idx) + text.Substring(nextNl);
            }
            return true;
        }

        private static int FindMapAltitudeLineIndex(string? text, string? altitudePrefix, out int prefixLen, out bool hasLeadingNewline)
        {
            string prefix = !string.IsNullOrEmpty(altitudePrefix) ? altitudePrefix : "Alt:";
            prefixLen = prefix.Length;
            hasLeadingNewline = false;
            if (string.IsNullOrEmpty(text) || text.Length < prefixLen)
                return -1;

            if (string.CompareOrdinal(text, 0, prefix, 0, prefixLen) == 0)
                return 0;

            int searchFrom = 0;
            while (searchFrom < text.Length)
            {
                int nl = text.IndexOf('\n', searchFrom);
                if (nl < 0)
                    return -1;
                int start = nl + 1;
                if (start + prefixLen <= text.Length &&
                    string.CompareOrdinal(text, start, prefix, 0, prefixLen) == 0)
                {
                    hasLeadingNewline = true;
                    return nl;
                }
                searchFrom = start;
            }
            return -1;
        }

        private static float SanitizePositive(float v, float fallback)
        {
            if (float.IsNaN(v) || float.IsInfinity(v) || v < 0f)
                return fallback;
            return v;
        }

        private static float Clamp(float v, float min, float max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}
