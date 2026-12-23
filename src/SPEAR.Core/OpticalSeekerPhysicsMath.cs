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
