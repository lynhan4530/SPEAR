using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Pure, zero-allocation infrared seeker physics:
    /// - Zero-dice flare/decoy burn curve, two-color spectral ratio, rise-time, and kinematic CCM
    /// - IFOV centroid pull vs hard decoy capture
    /// - Active closed-loop laser DIRCM coverage/saturation/dwell & legacy reticle IRCM
    /// - ASuW/Land thermal contrast vs sea state / rain / fog / cloud extinction
    /// - Calibrated IR seeker acquisition range and sun capture build rate (single source of truth)
    /// </summary>
    [Flags]
    public enum IrLockReasonFlags
    {
        None = 0,
        Afterburner = 1 << 0,
        MotorBurning = 1 << 1,
        MotorCoast = 1 << 2,
        Stealth = 1 << 3,
        LookDown = 1 << 4,
        SunGlare = 1 << 5,
        ScatteredClouds = 1 << 6,
        BrokenClouds = 1 << 7,
        Overcast = 1 << 8,
        Rain = 1 << 9,
        Snow = 1 << 10,
        Fog = 1 << 11,
        HotCap = 1 << 12,
        PassiveRfHome = 1 << 13,
        OutsideRearCone = 1 << 14,
        Helicopter = 1 << 15
    }

    public static class IrSeekerPhysicsMath
    {
        /// <summary>
        /// Formats a concise pilot-facing IR seeker lock-range line for targeting hover UI
        /// (e.g. "IR Lock: 2.5/7.0 nm - NO LOCK (head-on, dry, look-down)").
        /// Output contains no XML special characters so Noesis Run tags stay valid.
        /// </summary>
        public static string FormatIrLockSummary(
            float effectiveNm,
            float baseNm,
            float distanceNm,
            float aspectDeg,
            IrLockReasonFlags flags,
            out bool inLock)
        {
            float eff = (float.IsNaN(effectiveNm) || float.IsInfinity(effectiveNm) || effectiveNm < 0f) ? 0f : effectiveNm;
            float bas = (float.IsNaN(baseNm) || float.IsInfinity(baseNm) || baseNm < 0f) ? 0f : baseNm;
            float dist = (float.IsNaN(distanceNm) || float.IsInfinity(distanceNm) || distanceNm < 0f) ? float.MaxValue : distanceNm;
            float asp = (float.IsNaN(aspectDeg) || float.IsInfinity(aspectDeg)) ? 90f : Math.Clamp(aspectDeg, 0f, 180f);

            bool outsideRear = (flags & IrLockReasonFlags.OutsideRearCone) != 0;
            inLock = !outsideRear && dist < float.MaxValue * 0.5f && dist <= eff + 0.001f;

            string effStr = eff.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            string baseStr = bas.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            string status = inLock ? string.Empty : " - NO LOCK";

            if ((flags & IrLockReasonFlags.PassiveRfHome) != 0)
                return $"IR/RF Lock: {effStr}/{baseStr} nm{status} (RF home)";

            var sb = new System.Text.StringBuilder(96);
            sb.Append("IR Lock: ").Append(effStr).Append('/').Append(baseStr).Append(" nm").Append(status).Append(" (");

            bool needSep = false;
            void AppendTag(string tag)
            {
                if (needSep) sb.Append(", ");
                sb.Append(tag);
                needSep = true;
            }

            if (outsideRear)
                AppendTag("rear-aspect only");

            if (asp <= 45f) AppendTag("head-on");
            else if (asp >= 135f) AppendTag("tail-on");
            else AppendTag("beam");

            if ((flags & IrLockReasonFlags.Afterburner) != 0) AppendTag("AB");
            else if ((flags & IrLockReasonFlags.MotorBurning) != 0) AppendTag("motor burn");
            else if ((flags & IrLockReasonFlags.MotorCoast) != 0) AppendTag("coast");
            else if ((flags & IrLockReasonFlags.Helicopter) != 0) AppendTag("helo");
            else AppendTag("dry");

            if ((flags & IrLockReasonFlags.Stealth) != 0) AppendTag("stealth");
            if ((flags & IrLockReasonFlags.LookDown) != 0) AppendTag("look-down");
            if ((flags & IrLockReasonFlags.SunGlare) != 0) AppendTag("sun glare");

            if ((flags & IrLockReasonFlags.Overcast) != 0) AppendTag("overcast");
            else if ((flags & IrLockReasonFlags.BrokenClouds) != 0) AppendTag("clouds");
            else if ((flags & IrLockReasonFlags.ScatteredClouds) != 0) AppendTag("scattered");

            if ((flags & IrLockReasonFlags.Fog) != 0) AppendTag("fog");
            if ((flags & IrLockReasonFlags.Rain) != 0) AppendTag("rain");
            if ((flags & IrLockReasonFlags.Snow) != 0) AppendTag("snow");
            if ((flags & IrLockReasonFlags.HotCap) != 0) AppendTag("capped");

            sb.Append(')');
            return sb.ToString();
        }
        public const float CentroidPullThreshold = 0.20f;
        public const float DecoyCaptureThreshold = 0.70f;
        public const float MinDircmRangeMeters = 350f;
        public const float LegacyIrcmMaxRangeMeters = 3500f;
        private const float SeekerRefMwir = 0.771f;
        private const float SeekerRefLwir = 0.447f;
        private const float RadToDeg = 57.2957795f;

        /// <summary>
        /// Continuous flare/decoy burn intensity envelope b(t) in [0, 1].
        /// </summary>
        public static float ComputeDecoyBurnEnvelope(in IrCountermeasureProfile profile, float ageSec)
        {
            if (!profile.HasIrReturn || ageSec < 0f)
                return 0f;

            float rise = profile.RiseSec;
            float sustain = profile.SustainSec;
            float decay = profile.DecaySec;

            if (ageSec < rise)
                return Clamp01(ageSec / rise);

            if (ageSec <= rise + sustain)
                return 1.0f;

            float tail = ageSec - rise - sustain;
            return (float)Math.Exp(-2.5 * (tail / decay));
        }

        public static void ComputeDecoyBandIntensity(
            in IrCountermeasureProfile profile,
            float ageSec,
            out float mwir,
            out float lwir)
        {
            float env = ComputeDecoyBurnEnvelope(in profile, ageSec);
            float total = profile.PeakIntensity * env;
            mwir = total * profile.MwirShare;
            lwir = total * profile.LwirShare;
        }

        /// <summary>
        /// Evaluates zero-dice IR/IIR countermeasure competition inside the seeker's FOV.
        /// Single flares inside the track IFOV pull the centroid when 0.20 <= w < 0.70
        /// and capture the seeker when w >= 0.70.
        /// </summary>
        public static IrFlareCompetitionResult EvaluateFlareCompetition(
            in IrSeekerProfile seeker,
            float targetMwir,
            float targetLwir,
            float targetRangeMeters,
            float effectiveAntiCmNorm,
            ReadOnlySpan<IrDecoyCandidate> candidates)
        {
            float rT = Math.Max(10f, targetRangeMeters);
            float pTarget = (seeker.MwirWeight * Math.Max(0f, targetMwir) + seeker.LwirWeight * Math.Max(0f, targetLwir)) / (rT * rT);

            if (candidates.Length == 0 || seeker.IsExcludedNonThermal)
            {
                return new IrFlareCompetitionResult(
                    IrFlareCompetitionOutcome.Target, -1, pTarget, 0f, 0f, 1f, 1f, 1f);
            }

            float targetTotal = Math.Max(0f, targetMwir) + Math.Max(0f, targetLwir);
            float targetMwirRatio = targetTotal > 1e-5f ? Math.Max(0f, targetMwir) / targetTotal : 0.75f;
            float antiCmScale = Math.Clamp(1.25f - 0.90f * Math.Clamp(effectiveAntiCmNorm, 0f, 0.95f), 0.08f, 1.25f);
            float flareResistScale = Math.Clamp(1.0f / Math.Max(0.25f, seeker.FlareResist), 0.25f, 2.5f);

            float sumAllEffDecoy = 0f;
            float bestEffDecoy = 0f;
            int bestIndex = -1;
            float bestColor = 1f;
            float bestRise = 1f;
            float bestKin = 1f;

            for (int i = 0; i < candidates.Length; i++)
            {
                ref readonly IrDecoyCandidate c = ref candidates[i];
                float rawBand = seeker.MwirWeight * Math.Max(0f, c.EffectiveMwir) + seeker.LwirWeight * Math.Max(0f, c.EffectiveLwir);
                if (rawBand <= 1e-6f)
                    continue;

                float rD = Math.Max(10f, c.RangeMeters);
                float pRaw = rawBand / (rD * rD);

                // Two-color spectral ratio mismatch rejection (FPA dual-band discriminates hot MTV spikes strongly)
                float decoyTotal = Math.Max(0f, c.EffectiveMwir) + Math.Max(0f, c.EffectiveLwir);
                float decoyMwirRatio = decoyTotal > 1e-5f ? Math.Max(0f, c.EffectiveMwir) / decoyTotal : 0.90f;
                float colorDelta = Math.Abs(decoyMwirRatio - targetMwirRatio);
                float kColor = 1.0f - Clamp01(seeker.TwoColorRatioReject * colorDelta * 2.4f);

                // Rapid ignition spike rise-time CCM gate
                float kRise = c.AgeSec < c.RiseSec + 0.5f
                    ? (1.0f - 0.80f * seeker.RiseTimeReject)
                    : 1.0f;

                // Kinematic deceleration separation gate (stronger on Gen 3+ once flare drags off target)
                float kKin = 1.0f;
                if (c.RelativeSpeedMps > 40f)
                {
                    kKin = 1.0f - Clamp01(seeker.KinematicReject * ((c.RelativeSpeedMps - 40f) / 180f));
                }

                // 2D spatial/imaging template matching rejects point-source/diffuse ship decoy clouds on IIR FPA seekers.
                float kSpatial = 1.0f;
                if (c.IsShipDecoy)
                {
                    if (seeker.Generation == IrSeekerGeneration.ImagingIirAsuwLand)
                        kSpatial = 0.22f;
                    else if (seeker.Generation == IrSeekerGeneration.DualBandIir)
                        kSpatial = 0.65f;
                }

                float pEff = pRaw * kColor * kRise * kKin * kSpatial * antiCmScale * flareResistScale;

                // Inside same IFOV contributes cleanly to centroid; separated strong decoys compete directly.
                float spatialFactor = c.AngleToTargetDeg <= seeker.TrackIfovHalfDeg
                    ? 1.0f
                    : Math.Clamp(1.0f - (c.AngleToTargetDeg - seeker.TrackIfovHalfDeg) / Math.Max(1f, seeker.TrackIfovHalfDeg * 2f), 0.35f, 1.0f);

                float pWeighted = pEff * spatialFactor;
                sumAllEffDecoy += pWeighted;

                if (pWeighted > bestEffDecoy)
                {
                    bestEffDecoy = pWeighted;
                    bestIndex = i;
                    bestColor = kColor;
                    bestRise = kRise;
                    bestKin = kKin;
                }
            }

            // Sublinear multi-decoy combining prevents 6-round SRBOC salvos from scaling 6x linearly.
            float totalEffDecoy = bestEffDecoy + 0.35f * Math.Max(0f, sumAllEffDecoy - bestEffDecoy);

            if (bestIndex < 0 || totalEffDecoy <= 1e-9f)
            {
                return new IrFlareCompetitionResult(
                    IrFlareCompetitionOutcome.Target, -1, pTarget, 0f, 0f, 1f, 1f, 1f);
            }

            float denom = pTarget + totalEffDecoy;
            float w = denom > 1e-12f ? totalEffDecoy / denom : 1.0f;

            IrFlareCompetitionOutcome outcome = w >= DecoyCaptureThreshold
                ? IrFlareCompetitionOutcome.DecoyCaptured
                : (w >= CentroidPullThreshold ? IrFlareCompetitionOutcome.CentroidPull : IrFlareCompetitionOutcome.Target);

            return new IrFlareCompetitionResult(
                outcome, bestIndex, pTarget, totalEffDecoy, w, bestColor, bestRise, bestKin);
        }

        public static DircmSuiteProfile ResolveDircmSuiteProfile(string? suiteName)
        {
            if (string.IsNullOrEmpty(suiteName))
                return default;

            if (suiteName!.IndexOf("LAIRCM", StringComparison.OrdinalIgnoreCase) >= 0)
                return new DircmSuiteProfile(DircmSuiteKind.LaircmAaq24, suiteName, 6500f, MinDircmRangeMeters, -75f, 75f, 2, 1.00f, true);
            if (suiteName.IndexOf("DAIRCM", StringComparison.OrdinalIgnoreCase) >= 0)
                return new DircmSuiteProfile(DircmSuiteKind.DaircmAaq45, suiteName, 5500f, MinDircmRangeMeters, -70f, 60f, 2, 1.05f, true);
            if (suiteName.IndexOf("CIRCM", StringComparison.OrdinalIgnoreCase) >= 0)
                return new DircmSuiteProfile(DircmSuiteKind.Circm, suiteName, 5500f, MinDircmRangeMeters, -75f, 65f, 2, 1.25f, true);
            if (suiteName.IndexOf("101KS-O", StringComparison.OrdinalIgnoreCase) >= 0)
                return new DircmSuiteProfile(DircmSuiteKind.President101KsO, suiteName, 7000f, MinDircmRangeMeters, -75f, 75f, 2, 1.15f, true);
            if (suiteName.IndexOf("ALQ-144", StringComparison.OrdinalIgnoreCase) >= 0 ||
                suiteName.IndexOf("ALQ-147", StringComparison.OrdinalIgnoreCase) >= 0 ||
                suiteName.IndexOf("ALQ-157", StringComparison.OrdinalIgnoreCase) >= 0 ||
                suiteName.IndexOf("IRCM", StringComparison.OrdinalIgnoreCase) >= 0)
                return new DircmSuiteProfile(DircmSuiteKind.LegacyReticleIrcm, suiteName, LegacyIrcmMaxRangeMeters, 200f, -60f, 60f, 1, 1.0f, false);

            return default;
        }

        /// <summary>
        /// Computes closed-loop DIRCM break-lock accumulation rate (1/sec). Returns 0 when out of range,
        /// inside minimum proximity-fuze distance (&lt;350 m), in turret elevation blind cone, overcast-blocked,
        /// or targeting an ASuW/Land cruise missile.
        /// </summary>
        public static float ComputeDircmJamRate(
            in DircmSuiteProfile suite,
            in IrSeekerProfile seeker,
            float rangeMeters,
            float elevationDeg,
            IrCloudRelation cloudRelation,
            bool isRaining,
            bool isFog)
        {
            if (!suite.IsValid || seeker.IsExcludedNonThermal || seeker.IsAsuwOrLand)
                return 0f;

            if (elevationDeg < suite.MinElevationDeg || elevationDeg > suite.MaxElevationDeg)
                return 0f;

            if (cloudRelation == IrCloudRelation.OvercastAcross)
                return 0f;

            // Beer-Lambert style weather attenuation on active IR laser range
            float weatherRangeScale = 1.0f;
            if (cloudRelation == IrCloudRelation.BrokenAcross) weatherRangeScale *= 0.70f;
            else if (cloudRelation == IrCloudRelation.OvercastInside) weatherRangeScale *= 0.55f;
            if (isRaining) weatherRangeScale *= 0.80f;
            if (isFog) weatherRangeScale *= 0.60f;

            float effMaxRange = suite.MaxRangeMeters * weatherRangeScale;
            if (rangeMeters < suite.MinRangeMeters || rangeMeters > effMaxRange)
                return 0f;

            if (!suite.IsActiveLaser)
            {
                // Legacy omnidirectional reticle jammer: effective only against Gen 1/2 spinning reticles.
                return seeker.Generation switch
                {
                    IrSeekerGeneration.RearAspectUncooled => 1.4f,
                    IrSeekerGeneration.RearAspectCooled => 1.0f,
                    IrSeekerGeneration.AllAspectCooledMwir => 0.15f,
                    _ => 0.0f
                };
            }

            float baseDwellSec = seeker.Generation switch
            {
                IrSeekerGeneration.RearAspectUncooled => 0.60f,
                IrSeekerGeneration.RearAspectCooled => 0.65f,
                IrSeekerGeneration.AllAspectCooledMwir => 1.00f,
                IrSeekerGeneration.DualBandIir => 1.60f,
                _ => 2.0f
            };

            float resist = Math.Max(0.25f, seeker.DircmResist);
            float rangeFactor = Math.Clamp(1.15f - 0.35f * (rangeMeters / Math.Max(500f, effMaxRange)), 0.65f, 1.15f);
            return (suite.DwellMultiplier * rangeFactor) / (baseDwellSec * resist);
        }

        /// <summary>
        /// Sea-state clutter degradation for non-imaging thermal-contrast ASuW seekers (Penguin, P-15MT, SS-N-14B).
        /// Imaging IIR seekers use spatial template matching and strongly resist uniform sea clutter.
        /// </summary>
        public static float ComputeAsuwSeaClutterFactor(
            in IrSeekerProfile seeker,
            int seaState,
            bool targetIsLowIrVessel)
        {
            if (seaState < 4)
                return 1.0f;

            float severity = Math.Clamp((seaState - 3) / 4.0f, 0f, 1f);
            if (seeker.Generation == IrSeekerGeneration.ThermalContrastAsuw)
            {
                float baseDrop = targetIsLowIrVessel ? 0.42f : 0.25f;
                return Math.Clamp(1.0f - baseDrop * severity, 0.50f, 1.0f);
            }

            if (seeker.Generation == IrSeekerGeneration.ImagingIirAsuwLand)
            {
                float baseDrop = targetIsLowIrVessel ? 0.10f : 0.05f;
                return Math.Clamp(1.0f - baseDrop * severity, 0.85f, 1.0f);
            }

            return 1.0f;
        }

        public static float ComputeIrEnvironmentFactor(
            float backgroundRejection,
            float mwirWeight,
            float sunlightIntensity,
            bool isLookDown,
            float lookDownSin,
            float cosSunAngle,
            bool sunObscuredByClouds,
            out bool sunGlareActive,
            bool isMissileSeeker = false)
        {
            float sun = Clamp01(sunlightIntensity);
            float bgRej = Clamp01(backgroundRejection);
            float mwir = Clamp01(mwirWeight);

            float skyFactor = Lerp(1.06f, 0.98f - 0.03f * mwir, sun);

            float lookDownFactor = 1.0f;
            if (isLookDown)
            {
                float depression = Clamp01((lookDownSin - 0.03f) / 0.40f);
                float lookStrength = Math.Max(0.35f, depression);
                float glint = sunObscuredByClouds ? 0.25f * sun : sun;
                float clutterSeverity = 0.24f + 0.26f * glint * (0.50f + 0.50f * mwir);
                lookDownFactor = 1.0f - lookStrength * (1.0f - bgRej) * clutterSeverity;
            }

            sunGlareActive = false;
            float sunGlareFactor = 1.0f;
            if (!sunObscuredByClouds && sun > 0.20f && cosSunAngle > 0.90f)
            {
                float sunAngleDeg = (float)Math.Acos(Math.Clamp(cosSunAngle, -1f, 1f)) * RadToDeg;
                float coneDeg = Lerp(20f, 6f, bgRej);
                float minGlare = isMissileSeeker ? Lerp(0.72f, 0.86f, bgRej) : Lerp(0.25f, 0.62f, bgRej);
                if (sunAngleDeg < coneDeg)
                {
                    float glareT = Clamp01((coneDeg - sunAngleDeg) / Math.Max(1f, coneDeg - 2f));
                    float dayScale = Clamp01((sun - 0.20f) / 0.50f);
                    sunGlareFactor = Lerp(1.0f, minGlare, glareT * glareT * dayScale);
                    sunGlareActive = sunGlareFactor < 0.95f;
                }
            }

            return Math.Clamp(skyFactor * lookDownFactor * sunGlareFactor, 0.20f, 1.15f);
        }

        public static float ComputeSunSpoofBuildRate(
            float sunCaptureConeDeg,
            float sunDwellSeconds,
            float sunResistanceFactor,
            float sunOffBoresightDeg,
            float sunOffLookDeg,
            float seekerGimbalHalfDeg,
            float sunlightIntensity,
            float sunVisibility,
            bool hasActiveTargetLock,
            bool targetInAfterburner,
            float targetDistanceNM)
        {
            if (sunCaptureConeDeg <= 0.01f)
                return -2.0f;

            if (sunVisibility <= 0.15f || sunlightIntensity <= 0.20f)
                return -2.0f;

            float effectiveGimbal = seekerGimbalHalfDeg > 1f ? seekerGimbalHalfDeg : 28f;
            if (sunOffBoresightDeg > effectiveGimbal)
                return -2.0f;

            float cone = hasActiveTargetLock
                ? sunCaptureConeDeg
                : Math.Min(effectiveGimbal, sunCaptureConeDeg * 1.25f);
            if (sunOffLookDeg > cone)
                return -2.0f;

            float angT = Clamp01(1.0f - sunOffLookDeg / Math.Max(0.5f, cone));
            float angularFactor = 0.35f + 0.65f * angT;
            float sunStrength = Clamp01((sunlightIntensity - 0.15f) / 0.55f) * Clamp01(sunVisibility);

            float resist = 0f;
            if (hasActiveTargetLock)
            {
                if (targetInAfterburner && sunResistanceFactor > 0.01f)
                {
                    if (sunResistanceFactor >= 0.70f && targetDistanceNM < 2.0f && sunOffLookDeg > 1.8f)
                        return -1.0f;

                    float closeAbGuard = targetDistanceNM < 1.5f ? 0.85f : (targetDistanceNM < 3.5f ? 0.55f : 0.25f);
                    resist = sunResistanceFactor * closeAbGuard;
                }
                else if (!targetInAfterburner)
                {
                    resist = 0.15f * sunResistanceFactor;
                }
            }

            float baseRate = 1.0f / Math.Max(0.15f, sunDwellSeconds);
            return baseRate * angularFactor * sunStrength * Math.Max(0.05f, 1.0f - resist);
        }

        public static float ComputeIrSeekerRangeNM(
            float mwirWeight,
            float lwirWeight,
            float backgroundRejection,
            float hotCapMultiplier,
            float targetMwir,
            float targetLwir,
            float baseSeekerRangeNM,
            float maxLaunchRangeNM,
            float observerAltM,
            float targetAltM,
            float slantDistanceM,
            float sunlightIntensity = 0.85f,
            float cosSunAngle = -1f,
            bool sunObscuredByClouds = false)
        {
            return ComputeIrSeekerRangeNM(
                mwirWeight,
                lwirWeight,
                backgroundRejection,
                hotCapMultiplier,
                targetMwir,
                targetLwir,
                baseSeekerRangeNM,
                maxLaunchRangeNM,
                observerAltM,
                targetAltM,
                slantDistanceM,
                out _,
                out _,
                out _,
                sunlightIntensity,
                cosSunAngle,
                sunObscuredByClouds);
        }

        public static float ComputeIrSeekerRangeNM(
            float mwirWeight,
            float lwirWeight,
            float backgroundRejection,
            float hotCapMultiplier,
            float targetMwir,
            float targetLwir,
            float baseSeekerRangeNM,
            float maxLaunchRangeNM,
            float observerAltM,
            float targetAltM,
            float slantDistanceM,
            out bool isLookDown,
            out bool isSunGlare,
            out bool isHotCapped,
            float sunlightIntensity = 0.85f,
            float cosSunAngle = -1f,
            bool sunObscuredByClouds = false)
        {
            isLookDown = false;
            isSunGlare = false;
            isHotCapped = false;
            if (baseSeekerRangeNM <= 0.01f)
                return 0f;

            float refWeighted = mwirWeight * SeekerRefMwir + lwirWeight * SeekerRefLwir;
            float targetWeighted = mwirWeight * targetMwir + lwirWeight * targetLwir;
            float thermalScale = (float)Math.Sqrt(Math.Max(0f, targetWeighted) / Math.Max(0.01f, refWeighted));

            float meanAltM = 0.5f * (Math.Max(0f, observerAltM) + Math.Max(0f, targetAltM));
            float atmoFactor = meanAltM <= 6096f
                ? Lerp(0.86f, 1.00f, meanAltM / 6096f)
                : Lerp(1.00f, 1.12f, Clamp01((meanAltM - 6096f) / 6096f));

            float sinLookDown = 0f;
            if (observerAltM > targetAltM + 500f)
            {
                sinLookDown = Clamp01((observerAltM - targetAltM) / Math.Max(500f, slantDistanceM));
                isLookDown = sinLookDown > 0.05f;
            }

            float envFactor = ComputeIrEnvironmentFactor(
                backgroundRejection,
                mwirWeight,
                sunlightIntensity,
                isLookDown,
                sinLookDown,
                cosSunAngle,
                sunObscuredByClouds,
                out isSunGlare,
                isMissileSeeker: true);

            float rangeNM = baseSeekerRangeNM * thermalScale * atmoFactor * envFactor;
            float minFloorNM = Math.Min(0.35f, baseSeekerRangeNM * 0.20f);
            float hotCapNM = baseSeekerRangeNM * hotCapMultiplier;
            if (maxLaunchRangeNM > baseSeekerRangeNM)
            {
                hotCapNM = Math.Min(hotCapNM, maxLaunchRangeNM);
            }

            isHotCapped = hotCapNM > baseSeekerRangeNM + 0.01f && rangeNM >= hotCapNM - 0.01f;
            return Math.Clamp(rangeNM, minFloorNM, hotCapNM);
        }

        public static float ComputeIrSeekerWeatherFactor(
            IrCloudRelation cloudRelation,
            bool isRaining,
            bool isSnowing,
            bool isFog)
        {
            float cloudFactor = cloudRelation switch
            {
                IrCloudRelation.Scattered => 0.82f,
                IrCloudRelation.BrokenInside => 0.62f,
                IrCloudRelation.BrokenAcross => 0.48f,
                IrCloudRelation.OvercastInside => 0.42f,
                IrCloudRelation.OvercastAcross => 0.28f,
                _ => 1.00f
            };

            float precipFactor = 1.00f;
            if (isRaining) precipFactor *= 0.82f;
            if (isSnowing) precipFactor *= 0.68f;
            if (isFog) precipFactor *= 0.55f;

            return Math.Clamp(cloudFactor * precipFactor, 0.22f, 1.00f);
        }

        public static float ApplyIrSeekerWeatherNM(
            float clearRangeNM,
            float baseSeekerRangeNM,
            IrCloudRelation cloudRelation,
            bool isRaining,
            bool isSnowing,
            bool isFog,
            bool isHotPlume = false)
        {
            if (clearRangeNM <= 0f)
                return 0f;

            float weatherFactor = ComputeIrSeekerWeatherFactor(cloudRelation, isRaining, isSnowing, isFog);
            if (weatherFactor >= 0.999f)
                return clearRangeNM;

            float clearFloorNM = Math.Min(0.35f, baseSeekerRangeNM * 0.20f);
            float burnThroughNM = isHotPlume ? 1.15f : 0.80f;
            float cappedBurnThroughNM = Math.Min(burnThroughNM, Math.Min(baseSeekerRangeNM * 0.35f, clearRangeNM * 0.50f));
            float effectiveFloorNM = Math.Max(clearFloorNM, cappedBurnThroughNM);

            return Math.Clamp(clearRangeNM * weatherFactor, effectiveFloorNM, clearRangeNM);
        }

        /// <summary>
        /// Decides whether an IR/IIR missile with no live target echo should enter INS coast,
        /// unguided LOBL ballistic coast, or stand down so mid-course / autopilot / torpedo-delivery
        /// guidance keeps steering.
        /// Never latches ballistic coast on a missile that has never acquired a real IR lock, been
        /// decoy-captured, or been DIRCM-broken.
        /// </summary>
        public static IrCoastMode ResolveIrCoastMode(
            bool isTorpedoDeliveryShot,
            bool hasActiveLauncherGuidance,
            bool hasInsLoalMemory,
            bool hasPriorIrLock,
            bool hadPriorIrLock,
            bool wasDecoyCaptured,
            bool isDircmBroken)
        {
            if (isTorpedoDeliveryShot)
                return IrCoastMode.None;

            // Active radio-command / datalink / wire guidance steers to the target until IR captures.
            if (hasActiveLauncherGuidance && !isDircmBroken && !wasDecoyCaptured)
                return IrCoastMode.None;

            // LOAL/INS IR missiles coast on frozen target kinematics whenever they had a prior lock.
            if (hasInsLoalMemory && hasPriorIrLock)
                return IrCoastMode.InsCoast;

            // Never latch ballistic coast before any real IR lock, decoy capture, or DIRCM break-lock.
            // Prevents hijacking autonomous ASuW IR seekers (Penguin, P-15MT, SS-N-14B in fog) or VLS pitch-over.
            if (!hadPriorIrLock && !wasDecoyCaptured && !isDircmBroken)
                return IrCoastMode.None;

            return IrCoastMode.BallisticCoast;
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}
