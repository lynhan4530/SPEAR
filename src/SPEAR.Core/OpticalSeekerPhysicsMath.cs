using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Pure zero-allocation 1.064 um laser atmospheric extinction and cloud-deck geometry.
    /// Shared across LaserDesignator and LaserSeeker legs so clouds, fog, rain, snow,
    /// and sea spray attenuate both designator->target and target->seeker paths consistently.
    /// </summary>
    public static class OpticalSeekerPhysicsMath
    {
        public const float DaylightSunlightThreshold = 0.25f;

        // Beer-Lambert 1.064 um extinction coefficients (1/km) at sea level.
        // Calibrated against Sea Power's visual weather multipliers (Fog = 0.33x ~ 4.3 nm on a Large ship):
        // Fog cutoff ~2.75 nm (5.1 km) single-leg instead of over-punishing 1.18 nm.
        public const float ClearSeaLevelExtinctionPerKm = 0.045f;
        public const float RainExtinctionAddPerKm = 0.14f;
        public const float SnowExtinctionAddPerKm = 0.26f;
        public const float FogExtinctionAddPerKm = 0.34f;
        public const float SeaSprayMaxAddPerKm = 0.16f;

        // Transmittance thresholds for reliable coded laser spot lock.
        public const float DesignatorLegMinTransmittance = 0.14f;
        public const float CombinedTwoLegMinTransmittance = 0.08f;

        // Cloud-deck 1.064 um transmission multipliers.
        public const float ScatteredCloudTransmittance = 0.72f;
        public const float BrokenInsideTransmittance = 0.48f;
        public const float BrokenAcrossTransmittance = 0.34f;
        public const float OvercastInsideTransmittance = 0.04f;
        public const float OvercastAcrossTransmittance = 0.0f;

        /// <summary>
        /// Determines how the line segment between two altitudes interacts with the cloud layer.
        /// Uses meters above sea level.
        /// </summary>
        public static IrCloudRelation ComputeCloudDeckRelation(
            float altAMeters,
            float altBMeters,
            CloudCoverKind cover,
            float cloudBaseMeters,
            float cloudTopMeters)
        {
            if (cover == CloudCoverKind.Clear)
                return IrCloudRelation.Clear;

            float baseM = cloudBaseMeters > 10f ? cloudBaseMeters : 914.4f;
            float topM = cloudTopMeters > baseM + 30f ? cloudTopMeters : baseM + 1200f;

            bool aInside = altAMeters >= baseM && altAMeters <= topM;
            bool bInside = altBMeters >= baseM && altBMeters <= topM;
            bool crossesDeck = (altAMeters > topM && altBMeters < baseM) || (altBMeters > topM && altAMeters < baseM);

            if (!aInside && !bInside && !crossesDeck)
                return IrCloudRelation.Clear;

            return cover switch
            {
                CloudCoverKind.Scattered => IrCloudRelation.Scattered,
                CloudCoverKind.Broken => crossesDeck ? IrCloudRelation.BrokenAcross : IrCloudRelation.BrokenInside,
                CloudCoverKind.Overcast => crossesDeck ? IrCloudRelation.OvercastAcross : IrCloudRelation.OvercastInside,
                _ => IrCloudRelation.Clear
            };
        }

        /// <summary>
        /// Evaluates one optical laser leg (either designator->target or target->seeker).
        /// </summary>
        public static LaserLegResult EvaluateLaserLeg(
            float slantRangeMeters,
            float altAMeters,
            float altBMeters,
            in EnvironmentSnapshot env)
        {
            float rangeKm = Math.Max(0.01f, slantRangeMeters * 0.001f);
            float aM = Math.Max(0f, altAMeters);
            float bM = Math.Max(0f, altBMeters);
            float meanAltM = 0.5f * (aM + bM);

            // Exponential atmospheric aerosol scale height (~3 km) for clear air.
            float altScale = MathF.Exp(-Math.Min(meanAltM, 18000f) / 3500f);
            float beta = ClearSeaLevelExtinctionPerKm * (0.25f + 0.75f * altScale);

            IrCloudRelation cloudRel = ComputeCloudDeckRelation(
                aM, bM, env.Clouds, env.CloudBaseMeters, env.CloudTopMeters);

            float cloudBaseM = env.CloudBaseMeters > 10f ? env.CloudBaseMeters : 914.4f;
            bool legBelowCloudBase = aM < cloudBaseM || bM < cloudBaseM;
            bool weatherPresent = false;
            if (legBelowCloudBase)
            {
                if (env.IsRaining)
                {
                    beta += RainExtinctionAddPerKm;
                    weatherPresent = true;
                }
                if (env.IsSnowing)
                {
                    beta += SnowExtinctionAddPerKm;
                    weatherPresent = true;
                }
                if (env.IsFog)
                {
                    beta += FogExtinctionAddPerKm;
                    weatherPresent = true;
                }
            }

            // Sea-spray salt aerosol extinction close to rough ocean surface.
            if (env.SeaState >= 4 && meanAltM < 45f)
            {
                float heightFrac = 1f - Math.Clamp(meanAltM / 45f, 0f, 1f);
                float seaFrac = Math.Clamp((env.SeaState - 3) / 4f, 0f, 1f);
                beta += SeaSprayMaxAddPerKm * heightFrac * seaFrac;
                if (seaFrac * heightFrac > 0.25f)
                    weatherPresent = true;
            }

            float cloudMult = cloudRel switch
            {
                IrCloudRelation.Scattered => ScatteredCloudTransmittance,
                IrCloudRelation.BrokenInside => BrokenInsideTransmittance,
                IrCloudRelation.BrokenAcross => BrokenAcrossTransmittance,
                IrCloudRelation.OvercastInside => OvercastInsideTransmittance,
                IrCloudRelation.OvercastAcross => OvercastAcrossTransmittance,
                _ => 1.0f
            };

            bool cloudBlocked = cloudRel == IrCloudRelation.OvercastAcross
                || (cloudRel == IrCloudRelation.OvercastInside && rangeKm > 0.35f);

            float atmoTrans = MathF.Exp(-beta * rangeKm);
            float totalTrans = cloudBlocked ? 0f : Math.Clamp(atmoTrans * cloudMult, 0f, 1f);
            bool weatherAttenuated = !cloudBlocked && (weatherPresent || cloudRel != IrCloudRelation.Clear);

            return new LaserLegResult(totalTrans, beta, cloudBlocked, weatherAttenuated, cloudRel);
        }

        /// <summary>
        /// Evaluates a single-leg designator->target beam (used by CanLaserHitTarget and periodic pod updates).
        /// </summary>
        public static LaserLinkEvalResult EvaluateDesignatorLeg(
            float designatorSlantRangeMeters,
            float designatorAltMeters,
            float targetAltMeters,
            bool podNightCapable,
            in EnvironmentSnapshot env)
        {
            OpticalStatusFlags flags = OpticalStatusFlags.None;
            if (!podNightCapable && env.SunlightIntensity < DaylightSunlightThreshold)
            {
                flags |= OpticalStatusFlags.DayOnlyPodNight;
                return new LaserLinkEvalResult(false, 0f, 1f, 0f, flags, IrCloudRelation.Clear);
            }

            LaserLegResult leg1 = EvaluateLaserLeg(designatorSlantRangeMeters, designatorAltMeters, targetAltMeters, in env);
            if (leg1.CloudBlocked)
            {
                flags |= OpticalStatusFlags.CloudBlocked;
                return new LaserLinkEvalResult(false, 0f, 1f, 0f, flags, leg1.CloudRelation);
            }

            if (leg1.WeatherAttenuated)
                flags |= OpticalStatusFlags.WeatherAttenuated;

            bool allowed = leg1.Transmittance >= DesignatorLegMinTransmittance;
            return new LaserLinkEvalResult(allowed, leg1.Transmittance, 1f, leg1.Transmittance, flags, leg1.CloudRelation);
        }

        /// <summary>
        /// Evaluates the full two-leg SALH optical chain: designator->target AND target->seeker.
        /// </summary>
        public static LaserLinkEvalResult EvaluateTwoLegLaserLink(
            float designatorSlantRangeMeters,
            float designatorAltMeters,
            float targetAltMeters,
            float seekerSlantRangeMeters,
            float seekerAltMeters,
            bool podNightCapable,
            in EnvironmentSnapshot env)
        {
            OpticalStatusFlags flags = OpticalStatusFlags.None;
            if (!podNightCapable && env.SunlightIntensity < DaylightSunlightThreshold)
            {
                flags |= OpticalStatusFlags.DayOnlyPodNight;
                return new LaserLinkEvalResult(false, 0f, 0f, 0f, flags, IrCloudRelation.Clear);
            }

            LaserLegResult leg1 = EvaluateLaserLeg(designatorSlantRangeMeters, designatorAltMeters, targetAltMeters, in env);
            LaserLegResult leg2 = EvaluateLaserLeg(seekerSlantRangeMeters, targetAltMeters, seekerAltMeters, in env);

            IrCloudRelation worstCloud = leg1.CloudRelation >= leg2.CloudRelation
                ? leg1.CloudRelation
                : leg2.CloudRelation;

            if (leg1.CloudBlocked || leg2.CloudBlocked)
            {
                flags |= OpticalStatusFlags.CloudBlocked;
                return new LaserLinkEvalResult(false, leg1.Transmittance, leg2.Transmittance, 0f, flags, worstCloud);
            }

            if (leg1.WeatherAttenuated || leg2.WeatherAttenuated)
                flags |= OpticalStatusFlags.WeatherAttenuated;

            float combined = leg1.Transmittance * leg2.Transmittance;
            bool allowed = leg1.Transmittance >= DesignatorLegMinTransmittance
                && combined >= CombinedTwoLegMinTransmittance;

            return new LaserLinkEvalResult(allowed, leg1.Transmittance, leg2.Transmittance, combined, flags, worstCloud);
        }

        /// <summary>
        /// Evaluates optical contrast, dusk/overcast washout, sun glare blooming, and sea-spray haze
        /// for TV/EO seekers WITHOUT double-penalizing Sea Power's vanilla CalculateVisualRange weather
        /// or sunlight multipliers (clouds/rain/snow/fog/sunlight are already applied by SensorUtils).
        /// </summary>
        public static TvEoContrastEvalResult EvaluateTvEoContrast(
            in OpticalSeekerProfile profile,
            float seekerAltMeters,
            float targetAltMeters,
            TvBackgroundKind background,
            float cosSunAngle,
            bool sunObscuredByClouds,
            in EnvironmentSnapshot env,
            float cosSeaGlintAngle = -1f)
        {
            bool isModern = profile.SeekerClass == OpticalSeekerClass.ModernEoDsmac
                || profile.NightVisionLevel >= 1f;

            float sAlt = Math.Max(0f, seekerAltMeters);
            float tAlt = Math.Max(0f, targetAltMeters);
            float meanAltM = 0.5f * (sAlt + tAlt);

            IrCloudRelation cloudRel = ComputeCloudDeckRelation(
                sAlt, tAlt, env.Clouds, env.CloudBaseMeters, env.CloudTopMeters);

            OpticalStatusFlags flags = OpticalStatusFlags.None;
            bool cloudBlocked = cloudRel == IrCloudRelation.OvercastAcross
                || cloudRel == IrCloudRelation.OvercastInside;
            if (cloudBlocked)
            {
                flags |= OpticalStatusFlags.CloudBlocked;
                return new TvEoContrastEvalResult(0f, 0f, 0f, 0f, 0f, true, flags, cloudRel);
            }

            // 1. Background luminance contrast (sky vs sea glint vs terrain clutter).
            float seaRoughness = env.SeaState >= 4 ? Math.Clamp((env.SeaState - 3) / 4f, 0f, 1f) : 0f;
            float bgFactor = background switch
            {
                TvBackgroundKind.Sea => isModern
                    ? 0.98f - 0.08f * seaRoughness
                    : 0.92f - 0.16f * seaRoughness,
                TvBackgroundKind.Land => isModern ? 0.94f : 0.78f,
                _ => 1.00f
            };

            // 2. Dusk / flat-overcast luminance washout (analog contrast trackers suffer heavily at twilight).
            // Sea Power environment.ini keeps SunLightIntensity at 0.50 in Sunrise (2-5 deg) and 0.25 in Dawn.
            float sun = Math.Clamp(env.SunlightIntensity, 0f, 1f);
            float duskFactor = 1.00f;
            if (sun < 0.55f)
            {
                float tLow = Math.Clamp((0.55f - sun) / 0.35f, 0f, 1f);
                duskFactor = isModern
                    ? 1.00f - 0.14f * tLow
                    : 1.00f - 0.45f * tLow;
            }
            // Flat gray overcast beneath deck kills sunlit shadows/highlights even at noon.
            if (env.Clouds == CloudCoverKind.Overcast)
            {
                duskFactor *= isModern ? 0.95f : 0.86f;
            }
            else if (env.Clouds == CloudCoverKind.Broken)
            {
                duskFactor *= isModern ? 0.98f : 0.93f;
            }

            // 3. Forward-looking sun glare (direct sun disc + mirror-reflected ocean sun-glint).
            float glintRoughness = env.SeaState >= 3 ? Math.Clamp((env.SeaState - 2) / 5f, 0f, 1f) : 0f;
            float glareFactor = 1.00f;
            bool glareActive = false;
            if (!sunObscuredByClouds && sun > 0.18f)
            {
                // Low-angle golden-hour sun (0.45+) stays full-strength glare; fades smoothly into twilight.
                float dayScale = Math.Clamp((sun - 0.15f) / 0.30f, 0f, 1f);
                if (cosSunAngle > 0.88f)
                {
                    float angleDeg = MathF.Acos(Math.Clamp(cosSunAngle, -1f, 1f)) * 57.2957795f;
                    float coneDeg = isModern ? 10f : 24f;
                    float worstMult = isModern ? 0.76f : 0.42f;
                    if (angleDeg < coneDeg)
                    {
                        float gT = Math.Clamp((coneDeg - angleDeg) / Math.Max(1f, coneDeg - 2f), 0f, 1f);
                        glareFactor = 1.0f - (1.0f - worstMult) * (gT * gT * dayScale);
                    }
                }

                // Reflected specular ocean sun-glint when looking down at sea toward the sun azimuth.
                if (background == TvBackgroundKind.Sea && sAlt > tAlt && cosSeaGlintAngle > 0.80f)
                {
                    float glintDeg = MathF.Acos(Math.Clamp(cosSeaGlintAngle, -1f, 1f)) * 57.2957795f;
                    float glintConeDeg = isModern
                        ? (10f + 5f * glintRoughness)
                        : (24f + 10f * glintRoughness);
                    float glintWorstMult = isModern ? 0.84f : 0.58f;
                    if (glintDeg < glintConeDeg)
                    {
                        float sT = Math.Clamp((glintConeDeg - glintDeg) / Math.Max(1f, glintConeDeg - 2f), 0f, 1f);
                        float glintFactor = 1.0f - (1.0f - glintWorstMult) * (sT * sT * dayScale);
                        if (glintFactor < glareFactor)
                            glareFactor = glintFactor;
                    }
                }

                glareActive = glareFactor < 0.92f;
            }

            // 4. Low-altitude sea-spray haze contrast loss.
            float sprayFactor = 1.00f;
            if (seaRoughness > 0f && meanAltM < 45f)
            {
                float heightFrac = 1f - Math.Clamp(meanAltM / 45f, 0f, 1f);
                sprayFactor = 1.0f - (isModern ? 0.06f : 0.12f) * seaRoughness * heightFrac;
            }

            float mult = Math.Clamp(bgFactor * duskFactor * glareFactor * sprayFactor, 0.20f, 1.00f);

            if (glareActive)
                flags |= OpticalStatusFlags.SunGlare;
            if (bgFactor * duskFactor < 0.80f)
                flags |= OpticalStatusFlags.LowContrast;
            if (env.IsRaining || env.IsSnowing || env.IsFog || sprayFactor < 0.94f || cloudRel != IrCloudRelation.Clear)
                flags |= OpticalStatusFlags.WeatherAttenuated;

            return new TvEoContrastEvalResult(
                mult, bgFactor, duskFactor, glareFactor, sprayFactor, false, flags, cloudRel);
        }

        /// <summary>
        /// Replaces vanilla TVSeeker's zero-error sharedSensorLink truth leak with honest monocular
        /// EO/TV sensor errors (sharp bearing, rough monocular range & altitude).
        /// </summary>
        public static TvDatalinkError ComputeTvDatalinkError(
            in OpticalSeekerProfile profile,
            float slantRangeMeters)
        {
            float rangeM = Math.Max(50f, slantRangeMeters);
            bool isModern = profile.SeekerClass == OpticalSeekerClass.ModernEoDsmac
                || profile.NightVisionLevel >= 1f;

            if (isModern)
            {
                return new TvDatalinkError(
                    bearingErrorDeg: 0.20f,
                    rangeErrorMeters: Math.Clamp(rangeM * 0.08f, 75f, 3500f),
                    altitudeErrorMeters: Math.Clamp(rangeM * 0.05f, 60f, 1800f));
            }

            return new TvDatalinkError(
                bearingErrorDeg: 0.50f,
                rangeErrorMeters: Math.Clamp(rangeM * 0.18f, 150f, 7500f),
                altitudeErrorMeters: Math.Clamp(rangeM * 0.10f, 150f, 3600f));
        }

        public static float ResolveOpticalSlewRateDegPerSec(in OpticalSeekerProfile profile) => profile.SeekerClass switch
        {
            OpticalSeekerClass.ModernEoDsmac => 55f,
            OpticalSeekerClass.EarlyTvContrast => 35f,
            OpticalSeekerClass.LaserBeamRider => 30f,
            OpticalSeekerClass.LaserSalh => (profile.IsBomb || profile.IsProjectile) ? 40f : 60f,
            _ => 40f
        };

        public static float ResolveOpticalCoastWindowSec(in OpticalSeekerProfile profile) => profile.SeekerClass switch
        {
            OpticalSeekerClass.ModernEoDsmac => 5.0f,
            OpticalSeekerClass.EarlyTvContrast => 3.5f,
            OpticalSeekerClass.LaserBeamRider => 2.0f,
            OpticalSeekerClass.LaserSalh => 5.0f,
            _ => 3.0f
        };

        // Belly/chin airborne laser pod masking threshold: sin(12 deg) above the aircraft wing/fuselage plane.
        public const float AirbornePodMaskSinThreshold = 0.2079117f;

        /// <summary>
        /// Returns true when the unit direction from a belly/chin airborne laser pod to the target
        /// rises above the aircraft's local wing/fuselage plane (due to banking away, climbing, or inversion).
        /// Pass localDir.y from aircraft.transform.InverseTransformDirection(toTargetNormalized).
        /// </summary>
        public static bool IsAirborneLaserPodMasked(float localDirY, float sinThreshold = AirbornePodMaskSinThreshold)
        {
            return localDirY > sinThreshold;
        }

        /// <summary>
        /// Converts optical status flags into a concise player-facing badge string.
        /// </summary>
        public static string FormatStatusBadge(OpticalStatusFlags flags)
        {
            if ((flags & OpticalStatusFlags.BeamRider) != 0)
                return " [BEAM RIDER]";
            if ((flags & OpticalStatusFlags.DayOnlyPodNight) != 0)
                return " [DAY-ONLY POD]";
            if ((flags & OpticalStatusFlags.CloudBlocked) != 0)
                return " [CLOUD BLOCKED]";
            if ((flags & OpticalStatusFlags.PodMasked) != 0)
                return " [POD MASKED]";
            if ((flags & OpticalStatusFlags.SunGlare) != 0)
                return " [SUN GLARE]";
            if ((flags & OpticalStatusFlags.LowContrast) != 0)
                return " [LOW CONTRAST]";
            if ((flags & OpticalStatusFlags.WeatherAttenuated) != 0)
                return " [WEATHER/HAZE]";
            if ((flags & OpticalStatusFlags.GimbalLimited) != 0)
                return " [GIMBAL LIMIT]";
            if ((flags & OpticalStatusFlags.Coasting) != 0)
                return " [COASTING]";
            if ((flags & OpticalStatusFlags.Reacquired) != 0)
                return " [REACQ]";
            return string.Empty;
        }
    }
}
