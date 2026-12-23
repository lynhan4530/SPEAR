using System;

namespace SPEAR.Core
{
    public readonly struct SurfaceClutterEval
    {
        public readonly float RangeMultiplier;
        public readonly float WaveMaskFactor;
        public readonly bool IsDegraded;

        public SurfaceClutterEval(float rangeMultiplier, float waveMaskFactor, bool isDegraded)
        {
            RangeMultiplier = rangeMultiplier;
            WaveMaskFactor = waveMaskFactor;
            IsDegraded = isDegraded;
        }

        public static SurfaceClutterEval Neutral => new SurfaceClutterEval(1f, 1f, false);
    }

    public readonly struct WeatherAttenEval
    {
        public readonly float RangeAfterWeatherMeters;
        public readonly float EffectiveMultiplier;
        public readonly float PathFractionInPrecip;
        public readonly float SpecificAttenDbPerKm;
        public readonly float PulseRainClutterMult;
        public readonly bool IsDegraded;

        public WeatherAttenEval(
            float rangeAfterWeatherMeters,
            float effectiveMultiplier,
            float pathFractionInPrecip,
            float specificAttenDbPerKm,
            float pulseRainClutterMult,
            bool isDegraded)
        {
            RangeAfterWeatherMeters = rangeAfterWeatherMeters;
            EffectiveMultiplier = effectiveMultiplier;
            PathFractionInPrecip = pathFractionInPrecip;
            SpecificAttenDbPerKm = specificAttenDbPerKm;
            PulseRainClutterMult = pulseRainClutterMult;
            IsDegraded = isDegraded;
        }

        public static WeatherAttenEval Neutral(float inputRangeMeters) =>
            new WeatherAttenEval(inputRangeMeters, 1f, 0f, 0f, 1f, false);
    }

    public readonly struct RadarPropagationResult
    {
        public readonly float FinalRangeMeters;
        public readonly float ClutterMultiplier;
        public readonly float MultipathMultiplier;
        public readonly float WeatherMultiplier;
        public readonly float WaveShadowFactor;
        public readonly float WaveShadowDutyCycle;
        public readonly float RadialVelocityKt;
        public readonly bool InLookdown;
        public readonly bool IsNotched;
        public readonly bool IsMultipathDegraded;
        public readonly bool IsWaveShadowed;
        public readonly bool IsSurfaceSeaClutter;
        public readonly bool IsWeatherDegraded;
        public readonly float AntennaScanMultiplier;
        public readonly float ElevationMultiplier;
        public readonly float OffBoresightDeg;
        public readonly float ElevationDeg;
        public readonly bool IsInZenithBlindCone;
        public readonly bool IsInForeAftBlindZone;
        public readonly bool IsHardAntennaBlind;
        public readonly float ChaffClutterRangeMult;
        public readonly float ChaffAttenDb;
        public readonly bool IsChaffDegraded;

        public RadarPropagationResult(
            float finalRangeMeters,
            float clutterMultiplier,
            float multipathMultiplier,
            float weatherMultiplier,
            float waveShadowFactor,
            float waveShadowDutyCycle,
            float radialVelocityKt,
            bool inLookdown,
            bool isNotched,
            bool isMultipathDegraded,
            bool isWaveShadowed,
            bool isSurfaceSeaClutter,
            bool isWeatherDegraded,
            float antennaScanMultiplier = 1f,
            float elevationMultiplier = 1f,
            float offBoresightDeg = 0f,
            float elevationDeg = 0f,
            bool isInZenithBlindCone = false,
            bool isInForeAftBlindZone = false,
            bool isHardAntennaBlind = false,
            float chaffClutterRangeMult = 1f,
            float chaffAttenDb = 0f,
            bool isChaffDegraded = false)
        {
            FinalRangeMeters = finalRangeMeters;
            ClutterMultiplier = clutterMultiplier;
            MultipathMultiplier = multipathMultiplier;
            WeatherMultiplier = weatherMultiplier;
            WaveShadowFactor = waveShadowFactor;
            WaveShadowDutyCycle = waveShadowDutyCycle;
            RadialVelocityKt = radialVelocityKt;
            InLookdown = inLookdown;
            IsNotched = isNotched;
            IsMultipathDegraded = isMultipathDegraded;
            IsWaveShadowed = isWaveShadowed;
            IsSurfaceSeaClutter = isSurfaceSeaClutter;
            IsWeatherDegraded = isWeatherDegraded;
            AntennaScanMultiplier = antennaScanMultiplier;
            ElevationMultiplier = elevationMultiplier;
            OffBoresightDeg = offBoresightDeg;
            ElevationDeg = elevationDeg;
            IsInZenithBlindCone = isInZenithBlindCone;
            IsInForeAftBlindZone = isInForeAftBlindZone;
            IsHardAntennaBlind = isHardAntennaBlind;
            ChaffClutterRangeMult = chaffClutterRangeMult;
            ChaffAttenDb = chaffAttenDb;
            IsChaffDegraded = isChaffDegraded;
        }
    }

    /// <summary>
    /// Pure zero-GC radar propagation math for SPEAR.Radar:
    /// - Airborne & shipboard/land look-down clutter + fixed-width clutter-gated MLC Doppler notch
    /// - Wavelength + mast-height Rayleigh multipath & coherent wave-crest shadowing (over water only)
    /// - Surface vessel & submarine periscope sea clutter (replacing flat 1 - 0.05 * SeaState)
    /// - Exact range-dependent ITU-R P.838-3 two-way rain/snow/fog attenuation + Pulse rain clutter
    /// - Exact S/(N+C+J) range power-sum combiner & FCR coast-memory state transition
    /// </summary>
    public static class RadarPropagationMath
    {
        private const float RadToDeg = 180f / MathF.PI;

        public static LookdownClutterEval EvaluateAirClutterAndNotch(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            in LookdownGeometry geom,
            float radialSpeedKt,
            RadarTargetDomain domain)
        {
            if (domain != RadarTargetDomain.Airborne)
                return LookdownClutterEval.Neutral(false, 0f, geom.IsOverLand);

            float absRadKt = MathF.Abs(SanitizeFinite(radialSpeedKt));
            if (geom.EffectiveClutterWeight <= 0.001f)
                return LookdownClutterEval.Neutral(false, absRadKt, geom.IsOverLand);

            float seaT = Clamp01(env.SeaState / 6f);
            float extraRough = MathF.Max(0f, (env.SeaState - 6f) / 3f) * 0.08f;
            float seaMult = MathF.Max(0.15f, Lerp(profile.LookdownSeaSS0, profile.LookdownSeaSS6, seaT) - extraRough);
            float bgMult = geom.IsOverLand ? profile.LookdownLand : seaMult;

            // Fixed-width MLC Doppler notch (no rough-sea notch widening, no tail-chase SLC, no HERM).
            float notchDepth = 0f;
            float notchWidth = profile.NotchHalfWidthKt;
            if (profile.HasDopplerNotch && notchWidth > 0.1f)
            {
                float u = absRadKt / notchWidth;
                if (u <= 0.35f)
                    notchDepth = 1f;
                else if (u < 1.35f)
                    notchDepth = 0.5f * (1f + MathF.Cos(MathF.PI * (u - 0.35f)));
            }

            float notchFloor = geom.IsOverLand ? profile.NotchFloorLand : profile.NotchFloorSea;
            float effNotchFloor = MathF.Min(bgMult, notchFloor);
            float clutteredMult = Lerp(bgMult, effNotchFloor, notchDepth);
            float rangeMult = Clamp(Lerp(1f, clutteredMult, geom.EffectiveClutterWeight), 0.10f, 1f);
            bool isNotched = profile.HasDopplerNotch && geom.EffectiveClutterWeight > 0.25f && notchDepth >= 0.55f;

            return new LookdownClutterEval(
                rangeMult,
                geom.IsInLookdown || geom.EffectiveClutterWeight > 0.25f,
                isNotched,
                notchDepth,
                absRadKt,
                geom.IsOverLand);
        }

        public static MultipathEval EvaluateAirMultipath(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            float sensorAltM,
            float targetAslM,
            float horizDistM,
            bool isOverLand,
            RadarTargetDomain domain,
            int radarHostUid,
            int targetUid)
        {
            float hsM = MathF.Max(0.5f, SanitizeFinite(sensorAltM));
            float htRaw = MathF.Max(0f, SanitizeFinite(targetAslM));
            float dM = MathF.Max(50f, SanitizeFinite(horizDistM));
            float grazingRad = MathF.Max(0f, MathF.Atan2(hsM + htRaw, dM) - dM / (2f * SpearUnits.EarthRadiusRadarMeters));
            float grazingDeg = Clamp(grazingRad * RadToDeg, 0f, 90f);

            if (isOverLand || domain != RadarTargetDomain.Airborne || htRaw > 120f)
                return MultipathEval.Neutral(grazingDeg);

            float htM = MathF.Max(0.5f, htRaw);
            float lambda = MathF.Max(0.005f, SanitizeFinite(profile.WavelengthMeters));

            // Longer wavelengths (VHF/UHF) exhibit deeper calm-sea multipath nulls at low grazing angles.
            float bandScale = Clamp(MathF.Pow(lambda / 0.03f, 0.35f), 0.65f, 1.85f);
            float psiMaxDeg = MathF.Max(0.25f, 2.2f * bandScale);
            float altTaper = htM <= 60f ? 1f : Clamp01((120f - htM) / 60f);
            float envPsi = Clamp01(1f - grazingDeg / psiMaxDeg) * altTaper;

            float g = (4f * MathF.PI * env.WaveRmsHeightMeters * MathF.Sin(MathF.Max(grazingRad, 0.001f))) / lambda;
            float rhoS = MathF.Exp(-0.5f * MathF.Min(g * g, 40f));

            // Calm sea: strong coherent mirror reflection (strongest fade on VHF/UHF/Pulse).
            // Rough sea: mirror breaks up (rhoS -> 0) and diffuse scatter + wave-crest shadowing take over.
            float phi = (4f * MathF.PI * hsM * htM) / (lambda * dM) + MathF.PI;
            float cosPhi = MathF.Cos(phi);
            float specDip = cosPhi < 0f ? -cosPhi : 0f;

            float specWeight = (0.30f + 0.70f * specDip);
            float specFade = 1f - rhoS * specWeight * envPsi * (1f - profile.MultipathResistance) * 0.52f;
            float diffFade = 1f - (1f - rhoS) * envPsi * Clamp01(env.SignificantWaveHeightMeters / 6.0f)
                * (1f - profile.MultipathResistance * 0.70f) * 0.38f;
            float signalFade = Clamp(specFade * diffFade, 0.25f, 1f);

            float glintM = Clamp(
                envPsi * (0.35f + 0.65f * rhoS) * (1f - profile.MultipathResistance) * MathF.Min(htM, 25f) * 0.55f,
                0f, 18f);

            bool isMpDegraded = envPsi > 0.15f && (signalFade < 0.92f || glintM > 1.5f);

            // Coherent deterministic wave-crest shadowing seeded by (radarHostUid, targetUid).
            float dutyCycle = 0f;
            bool isWaveShadowed = false;
            if (env.SeaState >= 3 && grazingDeg < 3.5f)
            {
                float waveCeilingM = 2.5f * env.SignificantWaveHeightMeters + 2.0f;
                if (htM < waveCeilingM)
                {
                    float heightRatio = Clamp01(1f - htM / waveCeilingM);
                    float angleRatio = Clamp01(1f - grazingDeg / 3.5f);
                    float seaFactor = Clamp01((env.SeaState - 2f) / 4f);
                    dutyCycle = Clamp(heightRatio * angleRatio * seaFactor * 0.55f, 0f, 0.55f);

                    if (dutyCycle > 0.05f)
                    {
                        float period = MathF.Max(env.WavePeriodSeconds, 1f);
                        double cycles = env.MissionTimeSeconds / period + RfPropagationMath.Hash01(radarHostUid, targetUid);
                        double phase = cycles - Math.Floor(cycles);
                        isWaveShadowed = phase < dutyCycle;
                    }
                }
            }

            return new MultipathEval(signalFade, glintM, grazingDeg, rhoS, isMpDegraded, isWaveShadowed, dutyCycle);
        }

        /// <summary>
        /// Replaces vanilla's flat (1 - 0.05 * SeaState) penalty with physical RCS-, mast-height-,
        /// grazing-angle-, band-, and maritime-radar-aware sea clutter.
        /// </summary>
        public static SurfaceClutterEval EvaluateSurfaceSeaClutter(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            float targetRcsM2,
            float targetMastHeightM,
            float grazingDeg,
            RadarTargetDomain domain)
        {
            if (domain != RadarTargetDomain.SurfaceVessel && domain != RadarTargetDomain.SubmarinePeriscope)
                return SurfaceClutterEval.Neutral;

            if (env.SeaState <= 0)
                return SurfaceClutterEval.Neutral;

            float rcs = MathF.Max(0.05f, SanitizeFinite(targetRcsM2));
            float mastM = MathF.Max(0.5f, SanitizeFinite(targetMastHeightM));
            float seaNorm = Clamp01(env.SeaState / 8f);
            float hsM = env.SignificantWaveHeightMeters;

            // Band factor: higher frequencies see stronger capillary/sea-spike backscatter.
            float bandFactor = profile.Band switch
            {
                RfBand.Vhf => 0.45f,
                RfBand.Uhf => 0.55f,
                RfBand.L => 0.70f,
                RfBand.S => 0.85f,
                RfBand.C => 0.98f,
                RfBand.X => 1.12f,
                RfBand.Ku => 1.25f,
                RfBand.K => 1.32f,
                RfBand.Ka => 1.38f,
                _ => 1.0f
            };

            // RCS contrast: capital ships (10,000+ m^2) tower over sea clutter; periscopes (~1 m^2) drown in it.
            float logRcs = MathF.Log10(rcs);
            float smallTargetWeight = Clamp01((3.6f - logRcs) / 3.8f); // ~0 at 4000+ m^2, ~1 at <= 0.6 m^2

            // Grazing angle factor: steep look-down angles from MPA/AWACS raise clutter unless CFAR-optimized.
            float grazeFactor = 0.75f + 0.55f * Clamp01(grazingDeg / 18f);
            float rejectionFactor = 1f - profile.SurfaceClutterRejection * 0.78f;

            float clutterLoss = seaNorm * seaNorm * 1.15f * smallTargetWeight * bandFactor * grazeFactor * rejectionFactor;
            if (domain == RadarTargetDomain.SubmarinePeriscope)
                clutterLoss *= profile.IsMaritimePeriscopeOptimized ? 0.68f : 1.35f;

            float rangeMult = Clamp(1f - clutterLoss, 0.18f, 1f);

            // Physical wave-crest masking when significant wave height approaches or exceeds exposed mast height.
            float waveMask = 1f;
            if (hsM > 0.35f)
            {
                float ratio = hsM / mastM;
                if (ratio > 0.45f)
                {
                    float maskStrength = domain == RadarTargetDomain.SubmarinePeriscope
                        ? (profile.IsMaritimePeriscopeOptimized ? 0.42f : 0.65f)
                        : 0.30f;
                    waveMask = Clamp(1f - Clamp01((ratio - 0.45f) / 1.85f) * maskStrength, 0.25f, 1f);
                }
            }

            float finalMult = Clamp(rangeMult * waveMask, 0.15f, 1f);
            return new SurfaceClutterEval(finalMult, waveMask, finalMult < 0.96f);
        }

        /// <summary>
        /// Exact range-dependent ITU-R P.838-3 two-way precipitation attenuation solved strictly
        /// below the live cloud/precipitation top, plus Pulse rain volume clutter.
        /// </summary>
        public static WeatherAttenEval EvaluateWeatherAttenuation(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            float inputRangeMeters,
            float sensorAltM,
            float targetAltM)
        {
            float rIn = MathF.Max(0f, SanitizeFinite(inputRangeMeters));
            if (rIn <= 1f || (!env.IsRaining && !env.IsSnowing && !env.IsFog))
                return WeatherAttenEval.Neutral(rIn);

            float precipTopM = MathF.Max(1500f, SanitizeFinite(env.CloudTopMeters));
            float hs = MathF.Max(0f, SanitizeFinite(sensorAltM));
            float ht = MathF.Max(0f, SanitizeFinite(targetAltM));
            float fPrecip = ComputePathFractionBelowCeiling(hs, ht, precipTopM);
            // Marine fog is a boundary-layer phenomenon (~300 m ASL), not a 3 km cloud column.
            float fFog = env.IsFog ? ComputePathFractionBelowCeiling(hs, ht, 300f) : 0f;

            float gammaPrecipDbPerKm = 0f;
            float rainRate = 0f;
            if (env.IsRaining || env.IsSnowing)
            {
                rainRate = env.Clouds switch
                {
                    CloudCoverKind.Overcast => 16.0f,
                    CloudCoverKind.Broken => 8.0f,
                    _ => 2.5f
                };
                gammaPrecipDbPerKm = ComputeSpecificRainAttenDbPerKm(profile.Band, rainRate);
                if (!env.IsRaining && env.IsSnowing)
                    gammaPrecipDbPerKm *= 0.30f;
            }

            float gammaFogDbPerKm = 0f;
            if (env.IsFog)
            {
                gammaFogDbPerKm = profile.Band switch
                {
                    RfBand.K => 0.08f,
                    RfBand.Ka => 0.25f,
                    _ => 0f
                };
            }

            // Rain volume backscatter clutter on non-Doppler Pulse radars only.
            float pulseRainMult = 1f;
            if ((env.IsRaining || env.IsSnowing) && fPrecip > 0.05f && profile.SignalClass == RadarSignalClass.NonCoherentPulse)
            {
                float bandRain = profile.Band switch
                {
                    RfBand.S => 0.95f,
                    RfBand.C => 0.88f,
                    RfBand.X => 0.78f,
                    RfBand.Ku => 0.72f,
                    RfBand.K => 0.68f,
                    RfBand.Ka => 0.65f,
                    _ => 0.99f
                };
                float intensity = Clamp01(rainRate / 16.0f);
                float snowScale = (!env.IsRaining && env.IsSnowing) ? 0.5f : 1f;
                pulseRainMult = Clamp(1f - (1f - bandRain) * (0.45f + 0.55f * intensity) * fPrecip * snowScale, 0.55f, 1f);
            }

            float rBase = rIn * pulseRainMult;
            float rEff = rBase;
            float gammaDbPerKm = gammaPrecipDbPerKm + gammaFogDbPerKm;
            float effGamma = gammaPrecipDbPerKm * fPrecip + gammaFogDbPerKm * fFog;
            float fIn = (env.IsRaining || env.IsSnowing) ? fPrecip : fFog;
            if (effGamma > 1e-5f && rBase > 10f)
            {
                // Exact Lambert-W solution of R_eff * exp(a * R_eff) = R_base via 3 Halley iterations.
                // Converges to ~1e-7 relative error across all bands (S..Ka) and ranges (10m..1000km), 0 B GC.
                float a = 0.05f * 2.3025851f * effGamma * 0.001f;
                float z = a * rBase;
                float w = MathF.Log(1f + z);
                for (int i = 0; i < 3; i++)
                {
                    float ew = MathF.Exp(MathF.Min(w, 40f));
                    float f = w * ew - z;
                    float denom = ew * (w + 1f) - (w + 2f) * f / (2f * w + 2f);
                    if (MathF.Abs(denom) > 1e-12f && float.IsFinite(denom))
                        w = MathF.Max(0f, w - f / denom);
                }
                rEff = MathF.Max(0f, MathF.Min(rBase, w / a));
            }

            float effMult = rIn > 1e-3f ? Clamp01(rEff / rIn) : 1f;
            return new WeatherAttenEval(
                rEff,
                effMult,
                fIn,
                gammaDbPerKm,
                pulseRainMult,
                effMult < 0.985f || pulseRainMult < 0.985f);
        }

        /// <summary>
        /// Exact S/(N+C+J) power-sum range combiner:
        /// R_ncj = (R_clutter^-4 + R_jam^-4 - R_0^-4)^(-1/4), clamped cleanly to [0, min(R_clutter, R_jam)].
        /// </summary>
        public static float CombinePowerSumRangeMeters(float r0Meters, float rJamMeters, float clutterMultiplier)
        {
            float r0 = MathF.Max(0f, SanitizeFinite(r0Meters));
            float rJam = MathF.Max(0f, SanitizeFinite(rJamMeters));
            float cMult = Clamp(SanitizeFinite(clutterMultiplier), 0.05f, 1f);
            if (r0 <= 1e-3f || rJam <= 1e-3f)
                return 0f;

            // Preserve SPEAR.EW Burn-Through posture boost when rJam > r0.
            float rRef = MathF.Max(r0, rJam);
            float rClut = rRef * cMult;
            if (rJam >= rRef * 0.9999f)
                return rClut;
            if (cMult >= 0.9999f)
                return MathF.Min(rJam, rRef);

            double invR0 = 1.0 / rRef;
            double invRc = 1.0 / rClut;
            double invRj = 1.0 / rJam;
            double p0 = invR0 * invR0; p0 *= p0;
            double pc = invRc * invRc; pc *= pc;
            double pj = invRj * invRj; pj *= pj;
            double sum = pc + pj - p0;
            if (sum <= 0.0 || !double.IsFinite(sum))
                return MathF.Min(rClut, rJam);

            float rNcj = (float)Math.Pow(sum, -0.25);
            if (!float.IsFinite(rNcj))
                return MathF.Min(rClut, rJam);

            return MathF.Min(rNcj, MathF.Min(rClut, rJam));
        }

        /// <summary>
        /// Exact S/(N+C+J+C_chaff) power-sum range combiner: adds passive chaff clutter power
        /// additively alongside receiver noise, look-down/sea clutter, and jamming rather than
        /// double-penalizing an already clutter- or jammer-limited link.
        /// </summary>
        public static float CombinePowerSumRangeMeters(
            float r0Meters,
            float rJamMeters,
            float clutterMult,
            float chaffClutterToNoiseRatio)
        {
            float r0 = MathF.Max(0f, SanitizeFinite(r0Meters));
            float rJam = MathF.Max(0f, SanitizeFinite(rJamMeters));
            float chaffCn = float.IsFinite(chaffClutterToNoiseRatio) && chaffClutterToNoiseRatio > 0f
                ? chaffClutterToNoiseRatio
                : 0f;
            if (chaffCn <= 0f)
                return CombinePowerSumRangeMeters(r0, rJam, clutterMult);
            if (r0 <= 1e-3f || rJam <= 1e-3f)
                return 0f;

            float cMult = Clamp(SanitizeFinite(clutterMult), 0.05f, 1f);
            float rRef = MathF.Max(r0, rJam);
            float rClut = rRef * cMult;

            double invR0 = 1.0 / rRef;
            double invRc = 1.0 / rClut;
            double invRj = 1.0 / rJam;
            double p0 = invR0 * invR0; p0 *= p0;
            double pc = invRc * invRc; pc *= pc;
            double pj = invRj * invRj; pj *= pj;
            double pChaff = chaffCn * p0;
            double sum = pc + pj - p0 + pChaff;
            if (sum <= 0.0 || !double.IsFinite(sum))
                return MathF.Min(rClut, rJam);

            float rChaffOnly = rRef * MathF.Pow(1.0f + chaffCn, -0.25f);
            float rNcj = (float)Math.Pow(sum, -0.25);
            if (!float.IsFinite(rNcj))
                return MathF.Min(rChaffOnly, MathF.Min(rClut, rJam));

            return MathF.Max(0f, MathF.Min(rNcj, MathF.Min(rChaffOnly, MathF.Min(rClut, rJam))));
        }

        /// <summary>
        /// Smooth look-down and near-horizon clutter geometry for platform radars.
        /// Eliminates the discontinuous altitude cliff on shipboard/land radars by smoothly tapering
        /// near-horizon clutter across both altitude (40..150 m AGL) and elevation angle (0..1.5 deg).
        /// </summary>
        public static LookdownGeometry EvaluateRadarLookdownGeometry(
            float sensorAltU,
            float targetAltU,
            float targetAglM,
            float terrainAltU,
            float horizDistU,
            bool isOverLand)
        {
            sensorAltU = SanitizeFinite(sensorAltU);
            targetAltU = SanitizeFinite(targetAltU);
            targetAglM = MathF.Max(0f, SanitizeFinite(targetAglM));
            terrainAltU = SanitizeFinite(terrainAltU);
            float dU = MathF.Max(SanitizeFinite(horizDistU), 1e-4f);

            float hs = MathF.Max(0f, sensorAltU - terrainAltU);
            float horizonDip = hs > 0f ? MathF.Sqrt(2f * hs / SpearUnits.EarthRadiusRadarUnity) : 0f;
            float depression = MathF.Atan2(sensorAltU - targetAltU, dU) + dU / (2f * SpearUnits.EarthRadiusRadarUnity);
            bool inLookdown = hs > 0f && depression > horizonDip;

            float hsM = MathF.Max(0f, sensorAltU * SpearUnits.MetersPerUnity);
            float dm = MathF.Max(dU * SpearUnits.MetersPerUnity, 1f);
            float grazingRad = MathF.Max(0f, MathF.Atan2(hsM + targetAglM, dm) - dm / (2f * SpearUnits.EarthRadiusRadarMeters));

            float lowAltBlend = 0f;
            if (targetAglM < 150f)
            {
                float altFactor = Clamp01((150f - targetAglM) / 110f);
                float elevDeg = (-depression) * RadToDeg;
                float elevFactor = Clamp01((1.5f - MathF.Max(0f, elevDeg)) / 1.5f);
                lowAltBlend = altFactor * elevFactor;
            }

            float clutterWeight = inLookdown ? 1f : lowAltBlend;
            return new LookdownGeometry(inLookdown, grazingRad, depression, horizonDip, clutterWeight, isOverLand);
        }

        public static RadarPropagationResult Evaluate(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            Vec3 sensorPosU,
            Vec3 targetPosU,
            Vec3 targetVelU,
            float targetAslMeters,
            float targetMastHeightMeters,
            float terrainAltU,
            float targetRcsM2,
            bool isOverLand,
            RadarTargetDomain domain,
            int radarHostUid,
            int targetUid,
            float r0Meters,
            float rJamMeters,
            bool useInstantWaveShadow,
            bool enableLookdownAndDoppler = true,
            bool enableMultipathAndWaveShadow = true,
            bool enableSurfaceSeaClutter = true,
            bool enableWeatherAttenuation = true)
            => Evaluate(
                in profile, in env, sensorPosU, targetPosU, targetVelU,
                targetAslMeters, targetMastHeightMeters, terrainAltU,
                targetRcsM2, isOverLand, domain, radarHostUid, targetUid,
                r0Meters, rJamMeters, useInstantWaveShadow,
                enableLookdownAndDoppler, enableMultipathAndWaveShadow,
                enableSurfaceSeaClutter, enableWeatherAttenuation,
                AntennaEval.Neutral());

        public static RadarPropagationResult Evaluate(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            Vec3 sensorPosU,
            Vec3 targetPosU,
            Vec3 targetVelU,
            float targetAslMeters,
            float targetMastHeightMeters,
            float terrainAltU,
            float targetRcsM2,
            bool isOverLand,
            RadarTargetDomain domain,
            int radarHostUid,
            int targetUid,
            float r0Meters,
            float rJamMeters,
            bool useInstantWaveShadow,
            bool enableLookdownAndDoppler,
            bool enableMultipathAndWaveShadow,
            bool enableSurfaceSeaClutter,
            bool enableWeatherAttenuation,
            in AntennaEval antennaEval)
            => Evaluate(
                in profile, in env, sensorPosU, targetPosU, targetVelU,
                targetAslMeters, targetMastHeightMeters, terrainAltU,
                targetRcsM2, isOverLand, domain, radarHostUid, targetUid,
                r0Meters, rJamMeters, useInstantWaveShadow,
                enableLookdownAndDoppler, enableMultipathAndWaveShadow,
                enableSurfaceSeaClutter, enableWeatherAttenuation,
                in antennaEval, RadarChaffEval.Neutral);

        public static RadarPropagationResult Evaluate(
            in RadarProfile profile,
            in EnvironmentSnapshot env,
            Vec3 sensorPosU,
            Vec3 targetPosU,
            Vec3 targetVelU,
            float targetAslMeters,
            float targetMastHeightMeters,
            float terrainAltU,
            float targetRcsM2,
            bool isOverLand,
            RadarTargetDomain domain,
            int radarHostUid,
            int targetUid,
            float r0Meters,
            float rJamMeters,
            bool useInstantWaveShadow,
            bool enableLookdownAndDoppler,
            bool enableMultipathAndWaveShadow,
            bool enableSurfaceSeaClutter,
            bool enableWeatherAttenuation,
            in AntennaEval antennaEval,
            in RadarChaffEval chaffEval)
        {
            if (domain == RadarTargetDomain.NonCombat || r0Meters <= 1e-3f || rJamMeters <= 1e-3f)
            {
                float safe = (domain == RadarTargetDomain.NonCombat) ? MathF.Max(0f, SanitizeFinite(rJamMeters)) : 0f;
                return new RadarPropagationResult(safe, 1f, 1f, 1f, 1f, 0f, 0f, false, false, false, false, false, false);
            }

            float horizDistU = Vec3.HorizontalDistance(sensorPosU, targetPosU);
            float horizDistM = horizDistU * SpearUnits.MetersPerUnity;
            float sensorAltM = MathF.Max(0.5f, sensorPosU.Y * SpearUnits.MetersPerUnity);
            float targetAglM = MathF.Max(0f, (targetPosU.Y - MathF.Max(0f, terrainAltU)) * SpearUnits.MetersPerUnity);
            float targetTrueAltM = MathF.Max(0f, targetPosU.Y * SpearUnits.MetersPerUnity);

            float clutterMult = 1f;
            float mpMult = 1f;
            float waveFactor = 1f;
            float waveDuty = 0f;
            float radialKt = 0f;
            bool inLookdown = false;
            bool isNotched = false;
            bool isMpDegraded = false;
            bool isWaveShadowed = false;
            bool isSurfaceClutter = false;

            if (domain == RadarTargetDomain.Airborne)
            {
                LookdownGeometry geom = EvaluateRadarLookdownGeometry(
                    sensorPosU.Y,
                    targetPosU.Y,
                    targetAglM,
                    terrainAltU,
                    horizDistU,
                    isOverLand);

                radialKt = RfPropagationMath.ComputeMonostaticRadialSpeedKt(sensorPosU, targetPosU, targetVelU);
                if (enableLookdownAndDoppler)
                {
                    LookdownClutterEval ld = EvaluateAirClutterAndNotch(in profile, in env, in geom, radialKt, domain);
                    clutterMult = ld.RangeMultiplier;
                    inLookdown = ld.InLookdown;
                    isNotched = ld.IsNotched;
                }

                if (enableMultipathAndWaveShadow && !isOverLand)
                {
                    MultipathEval mp = EvaluateAirMultipath(
                        in profile, in env, sensorAltM, targetAslMeters, horizDistM, isOverLand, domain, radarHostUid, targetUid);
                    mpMult = mp.SignalFadeMultiplier;
                    isMpDegraded = mp.IsMultipathDegraded;
                    waveDuty = mp.WaveShadowDutyCycle;
                    isWaveShadowed = useInstantWaveShadow && mp.IsWaveShadowed;
                    if (useInstantWaveShadow)
                        waveFactor = isWaveShadowed ? 0f : 1f;
                    else
                        waveFactor = 1f - 0.5f * waveDuty;
                }
            }
            else if (domain == RadarTargetDomain.SurfaceVessel || domain == RadarTargetDomain.SubmarinePeriscope)
            {
                if (enableSurfaceSeaClutter && !isOverLand)
                {
                    float grazingRad = MathF.Max(0f, MathF.Atan2(sensorAltM + targetMastHeightMeters, MathF.Max(50f, horizDistM))
                        - horizDistM / (2f * SpearUnits.EarthRadiusRadarMeters));
                    SurfaceClutterEval sc = EvaluateSurfaceSeaClutter(
                        in profile, in env, targetRcsM2, targetMastHeightMeters, grazingRad * RadToDeg, domain);
                    clutterMult = sc.RangeMultiplier;
                    isSurfaceClutter = sc.IsDegraded;
                }
            }

            if (antennaEval.IsHardBlind)
            {
                return new RadarPropagationResult(
                    0f,
                    clutterMult,
                    mpMult,
                    1f,
                    waveFactor,
                    waveDuty,
                    radialKt,
                    inLookdown,
                    isNotched,
                    isMpDegraded,
                    isWaveShadowed,
                    isSurfaceClutter,
                    false,
                    antennaEval.ScanLossMultiplier,
                    antennaEval.ElevationMultiplier,
                    antennaEval.OffBoresightDeg,
                    antennaEval.ElevationDeg,
                    antennaEval.IsInZenithBlindCone,
                    antennaEval.IsInForeAftBlindZone,
                    true);
            }

            float rNcjNoChaff = CombinePowerSumRangeMeters(r0Meters, rJamMeters, clutterMult);
            float rNcj = chaffEval.ClutterToNoiseRatio > 0f
                ? CombinePowerSumRangeMeters(r0Meters, rJamMeters, clutterMult, chaffEval.ClutterToNoiseRatio)
                : rNcjNoChaff;
            float chaffPathMult = chaffEval.TwoWayPathAttenDb > 0f
                ? Clamp(chaffEval.PathAttenRangeMultiplier, 0.10f, 1.0f)
                : 1.0f;
            float rAfterChaff = rNcj * chaffPathMult;
            bool isChaffDegraded = rNcjNoChaff > 1e-3f && rAfterChaff < rNcjNoChaff * 0.98f;
            // Apply antenna scan loss, elevation taper, and passive chaff path loss BEFORE Lambert-W weather
            // attenuation so reduced range traverses correspondingly less rain column.
            float rAntenna = rAfterChaff * mpMult * antennaEval.ScanLossMultiplier * antennaEval.ElevationMultiplier;

            float weatherMult = 1f;
            bool isWeatherDegraded = false;
            float rWeather = rAntenna;
            if (enableWeatherAttenuation)
            {
                WeatherAttenEval w = EvaluateWeatherAttenuation(in profile, in env, rAntenna, sensorAltM, targetTrueAltM);
                rWeather = w.RangeAfterWeatherMeters;
                weatherMult = w.EffectiveMultiplier;
                isWeatherDegraded = w.IsDegraded;
            }

            float rFinal = MathF.Max(0f, SanitizeFinite(rWeather * waveFactor));
            return new RadarPropagationResult(
                rFinal,
                clutterMult,
                mpMult,
                weatherMult,
                waveFactor,
                waveDuty,
                radialKt,
                inLookdown,
                isNotched,
                isMpDegraded,
                isWaveShadowed,
                isSurfaceClutter,
                isWeatherDegraded,
                antennaEval.ScanLossMultiplier,
                antennaEval.ElevationMultiplier,
                antennaEval.OffBoresightDeg,
                antennaEval.ElevationDeg,
                antennaEval.IsInZenithBlindCone,
                antennaEval.IsInForeAftBlindZone,
                false,
                chaffEval.ClutterRangeMultiplier > 0f ? chaffEval.ClutterRangeMultiplier : 1f,
                chaffEval.TwoWayPathAttenDb,
                isChaffDegraded);
        }

        /// <summary>
        /// Time-based FCR coast-memory transition. Never depends on frame count.
        /// Hard failures (horizon, terrain LOS, off/damaged) drop lock immediately.
        /// </summary>
        public static bool EvaluateFcrCoastDecision(
            bool currentlyDetected,
            bool hardFailure,
            double nowMissionSec,
            ref bool isCoasting,
            ref double coastStartSec,
            float coastBudgetSec)
        {
            if (hardFailure)
            {
                isCoasting = false;
                coastStartSec = 0.0;
                return false;
            }

            if (currentlyDetected)
            {
                isCoasting = false;
                coastStartSec = 0.0;
                return true;
            }

            if (!isCoasting)
            {
                isCoasting = true;
                coastStartSec = nowMissionSec;
                return true;
            }

            double elapsed = nowMissionSec - coastStartSec;
            if (elapsed < 0.0)
            {
                coastStartSec = nowMissionSec;
                return true;
            }

            return elapsed < MathF.Max(0.25f, coastBudgetSec);
        }

        public static float ComputePathFractionBelowCeiling(float altAMeters, float altBMeters, float ceilingMeters)
        {
            float c = MathF.Max(1f, SanitizeFinite(ceilingMeters));
            float a = MathF.Max(0f, SanitizeFinite(altAMeters));
            float b = MathF.Max(0f, SanitizeFinite(altBMeters));
            if (a <= c && b <= c) return 1f;
            if (a >= c && b >= c) return 0f;
            float low = a < b ? a : b;
            float span = MathF.Abs(a - b);
            return span > 1e-3f ? Clamp01((c - low) / span) : 0f;
        }

        // ITU-R P.838-3 nominal horizontal/vertical averaged rain coefficients (k, alpha).
        public static float ComputeSpecificRainAttenDbPerKm(RfBand band, float rainRateMmPerHr)
        {
            if (rainRateMmPerHr <= 0f)
                return 0f;

            float k;
            float alpha;
            switch (band)
            {
                case RfBand.Vhf:
                case RfBand.Uhf:
                case RfBand.L:
                    return 0f;
                case RfBand.S:
                    k = 0.0004f; alpha = 1.000f; break;
                case RfBand.C:
                    k = 0.0022f; alpha = 1.150f; break;
                case RfBand.X:
                    k = 0.0101f; alpha = 1.276f; break;
                case RfBand.Ku:
                    k = 0.0367f; alpha = 1.154f; break;
                case RfBand.K:
                    k = 0.0950f; alpha = 1.080f; break;
                case RfBand.Ka:
                    k = 0.2420f; alpha = 0.990f; break;
                default:
                    k = 0.0101f; alpha = 1.276f; break;
            }
            return k * MathF.Pow(rainRateMmPerHr, alpha);
        }

        private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}
