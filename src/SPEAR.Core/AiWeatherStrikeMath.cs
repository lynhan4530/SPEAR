using System;

namespace SPEAR.Core
{
    public enum OpticalLoadoutWeatherStatus
    {
        AllWeather = 0,
        OpticalFeasibleBelowDeck = 1,
        OpticalBlockedByCloudFloor = 2,
        OpticalBlockedByNight = 3
    }

    public readonly struct WeatherAltitudeDecision
    {
        public readonly bool RequiresBelowDeck;
        public readonly float MinSafeReleaseAltMeters;
        public readonly float MaxSafeReleaseAltMeters;
        public readonly bool CanReleaseBelowDeck;

        public WeatherAltitudeDecision(
            bool requiresBelowDeck,
            float minSafeReleaseAltMeters,
            float maxSafeReleaseAltMeters,
            bool canReleaseBelowDeck)
        {
            RequiresBelowDeck = requiresBelowDeck;
            MinSafeReleaseAltMeters = minSafeReleaseAltMeters;
            MaxSafeReleaseAltMeters = maxSafeReleaseAltMeters;
            CanReleaseBelowDeck = canReleaseBelowDeck;
        }
    }

    public readonly struct GlideWeaponEnvelope
    {
        public readonly float GlideRatio;
        public readonly float BallisticThrowMeters;
        public readonly float EffectiveMaxReleaseRangeMeters;
        public readonly float MinReleaseAltMeters;
        public readonly float MaxReleaseAltMeters;

        public GlideWeaponEnvelope(
            float glideRatio,
            float ballisticThrowMeters,
            float effectiveMaxReleaseRangeMeters,
            float minReleaseAltMeters,
            float maxReleaseAltMeters)
        {
            GlideRatio = glideRatio;
            BallisticThrowMeters = ballisticThrowMeters;
            EffectiveMaxReleaseRangeMeters = effectiveMaxReleaseRangeMeters;
            MinReleaseAltMeters = minReleaseAltMeters;
            MaxReleaseAltMeters = maxReleaseAltMeters;
        }
    }

    public readonly struct LaserGuardOrbitResult
    {
        public readonly bool Valid;
        public readonly float SteerX;
        public readonly float SteerZ;
        public readonly float DesiredRadiusMeters;
        public readonly float MinStandoffMeters;
        public readonly float MaxStandoffMeters;
        public readonly float ExpectedElevationSin;
        public readonly bool WithinPodRange;
        public readonly bool OutsideVentralMask;

        public LaserGuardOrbitResult(
            bool valid,
            float steerX,
            float steerZ,
            float desiredRadiusMeters,
            float minStandoffMeters,
            float maxStandoffMeters,
            float expectedElevationSin,
            bool withinPodRange,
            bool outsideVentralMask)
        {
            Valid = valid;
            SteerX = steerX;
            SteerZ = steerZ;
            DesiredRadiusMeters = desiredRadiusMeters;
            MinStandoffMeters = minStandoffMeters;
            MaxStandoffMeters = maxStandoffMeters;
            ExpectedElevationSin = expectedElevationSin;
            WithinPodRange = withinPodRange;
            OutsideVentralMask = outsideVentralMask;
        }
    }

    public readonly struct BuddyLaseCandidate
    {
        public readonly bool Eligible;
        public readonly bool SameStrikeOrFormation;
        public readonly float DistanceMeters;
        public readonly float MaxPodRangeMeters;
        public readonly int FreeChannels;
        public readonly bool IsPlayerControlled;
        public readonly bool IsEvadingOrRtbOrBingo;
        public readonly bool IsSelfDesignating;

        public BuddyLaseCandidate(
            bool eligible,
            bool sameStrikeOrFormation,
            float distanceMeters,
            float maxPodRangeMeters,
            int freeChannels,
            bool isPlayerControlled,
            bool isEvadingOrRtbOrBingo,
            bool isSelfDesignating)
        {
            Eligible = eligible;
            SameStrikeOrFormation = sameStrikeOrFormation;
            DistanceMeters = distanceMeters;
            MaxPodRangeMeters = maxPodRangeMeters;
            FreeChannels = freeChannels;
            IsPlayerControlled = isPlayerControlled;
            IsEvadingOrRtbOrBingo = isEvadingOrRtbOrBingo;
            IsSelfDesignating = isSelfDesignating;
        }
    }

    /// <summary>
    /// Pure zero-allocation math for weather/night strike discipline, cloud-deck altitude
    /// clamps, LOAL ballistic/glide release baskets, altitude-dependent glide-weapon
    /// envelopes, non-overfly Laser Guard standoff geometry outside the 12-deg ventral
    /// pod mask, and buddy-lasing candidate prioritization.
    /// </summary>
    public static class AiWeatherStrikeMath
    {
        public const float DefaultSubDeckClearanceMeters = 120f;
        public const float DefaultTerrainSafetyMarginMeters = 150f;
        public const float DefaultLoalBasketHalfAngleDeg = 35f;
        public const float GravityMps2 = 9.81f;
        public const float MinStandoffFractionOfPodRange = 0.35f;
        public const float MaxStandoffFractionOfPodRange = 0.90f;
        public const float IdealBuddyRangeFraction = 0.65f;
        public const float LaserGuardLookaheadMeters = 1800f;

        /// <summary>
        /// Evaluates whether an overcast cloud deck forces sub-deck ingress/release and
        /// whether a safe release altitude floor exists beneath the cloud base.
        /// </summary>
        public static WeatherAltitudeDecision EvaluateWeatherCloudFloor(
            in EnvironmentSnapshot env,
            float minLaunchAltMeters,
            float terrainOrSeaAltMeters,
            float terrainSafetyMarginMeters = DefaultTerrainSafetyMarginMeters,
            float subDeckClearanceMeters = DefaultSubDeckClearanceMeters)
        {
            float baseGroundM = IsFinite(terrainOrSeaAltMeters) ? Math.Max(0f, terrainOrSeaAltMeters) : 0f;
            float launchMinM = IsFinite(minLaunchAltMeters) ? Math.Max(0f, minLaunchAltMeters) : 0f;
            float marginM = IsFinite(terrainSafetyMarginMeters) ? Math.Max(0f, terrainSafetyMarginMeters) : DefaultTerrainSafetyMarginMeters;
            float clearanceM = IsFinite(subDeckClearanceMeters) ? Math.Max(0f, subDeckClearanceMeters) : DefaultSubDeckClearanceMeters;

            float minSafeM = Math.Max(baseGroundM + marginM, baseGroundM + launchMinM);
            if (env.Clouds != CloudCoverKind.Overcast)
                return new WeatherAltitudeDecision(false, minSafeM, float.MaxValue, true);

            float cloudBaseM = IsFinite(env.CloudBaseMeters) && env.CloudBaseMeters > 10f
                ? env.CloudBaseMeters
                : 914.4f;
            float maxSafeM = cloudBaseM - clearanceM;
            bool canRelease = maxSafeM >= minSafeM;
            return new WeatherAltitudeDecision(true, minSafeM, Math.Max(0f, maxSafeM), canRelease);
        }

        /// <summary>
        /// Clamps a desired altitude (in meters MSL) strictly below the overcast cloud base
        /// while respecting the safe floor. Returns desiredAltMeters unchanged if not overcast
        /// or if the cloud base is too low to permit a safe below-deck corridor.
        /// </summary>
        public static float ClampAltitudeBelowCloudDeck(
            float desiredAltMeters,
            in EnvironmentSnapshot env,
            float minSafeFloorMeters,
            float subDeckClearanceMeters = DefaultSubDeckClearanceMeters)
        {
            if (!IsFinite(desiredAltMeters) || env.Clouds != CloudCoverKind.Overcast)
                return desiredAltMeters;

            float cloudBaseM = IsFinite(env.CloudBaseMeters) && env.CloudBaseMeters > 10f
                ? env.CloudBaseMeters
                : 914.4f;
            float clearanceM = IsFinite(subDeckClearanceMeters) ? Math.Max(0f, subDeckClearanceMeters) : DefaultSubDeckClearanceMeters;
            float ceilingM = cloudBaseM - clearanceM;
            float floorM = IsFinite(minSafeFloorMeters) ? Math.Max(0f, minSafeFloorMeters) : 0f;

            if (ceilingM < floorM)
                return desiredAltMeters;

            if (desiredAltMeters > ceilingM)
                return ceilingM;

            return desiredAltMeters;
        }

        /// <summary>
        /// Returns true when a loadout name is one of the standard optical/precision strike buckets.
        /// </summary>
        public static bool IsPrecisionStrikeLoadoutName(string? loadoutName)
        {
            if (string.IsNullOrEmpty(loadoutName))
                return false;

            string n = loadoutName!;
            return n.Equals("StrikePrecision", StringComparison.OrdinalIgnoreCase) ||
                   n.Equals("AntiShipPrecision", StringComparison.OrdinalIgnoreCase) ||
                   n.Equals("GuidedStrike", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Evaluates weather and night feasibility of a single strike loadout.
        /// </summary>
        public static OpticalLoadoutWeatherStatus ClassifyLoadoutWeatherFeasibility(
            bool isOpticalDependent,
            bool hasNightCapableOptics,
            in EnvironmentSnapshot env,
            float minLaunchAltMeters,
            float targetTerrainAltMeters)
        {
            if (!isOpticalDependent)
                return OpticalLoadoutWeatherStatus.AllWeather;

            bool isNight = env.SunlightIntensity < OpticalSeekerPhysicsMath.DaylightSunlightThreshold;
            if (isNight && !hasNightCapableOptics)
                return OpticalLoadoutWeatherStatus.OpticalBlockedByNight;

            if (env.Clouds == CloudCoverKind.Overcast)
            {
                WeatherAltitudeDecision deck = EvaluateWeatherCloudFloor(
                    in env, minLaunchAltMeters, targetTerrainAltMeters);
                return deck.CanReleaseBelowDeck
                    ? OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck
                    : OpticalLoadoutWeatherStatus.OpticalBlockedByCloudFloor;
            }

            return OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck;
        }

        /// <summary>
        /// Returns a conservative real-world glide ratio (L/D) for guided bombs so release
        /// envelopes contract realistically at low altitudes without altering Bomb.cs physics.
        /// </summary>
        public static float ResolveBombGlideRatio(string? ammoId, bool isGuided)
        {
            if (!isGuided || string.IsNullOrEmpty(ammoId))
                return 0f;

            string id = ammoId!;
            if (id.IndexOf("gbu-24", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("gbu-27", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("gbu-49", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("gbu-54", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("gbu-57", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("sbu-64", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("gb-3", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("pgm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("jsow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("agm-154", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 4.0f;
            }

            if (id.IndexOf("walleye", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("agm-62", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("gbu-15", StringComparison.OrdinalIgnoreCase) >= 0 ||
                id.IndexOf("kab-1500", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 4.2f;
            }

            return 2.2f; // Standard Paveway I/II / KAB-500L bang-bang LGB
        }

        /// <summary>
        /// Computes an altitude-dependent glide-weapon standoff release envelope.
        /// Never exceeds the weapon's nominal aerodynamic/INI maximum range.
        /// </summary>
        public static GlideWeaponEnvelope ComputeGlideWeaponEnvelope(
            float launchAltOverTargetMeters,
            float speedMps,
            float nominalMaxRangeMeters,
            float glideRatio,
            float minReleaseAltMeters,
            float maxReleaseAltMeters)
        {
            float h = IsFinite(launchAltOverTargetMeters) ? Math.Max(0f, launchAltOverTargetMeters) : 0f;
            float v = IsFinite(speedMps) ? Math.Max(0f, speedMps) : 0f;
            float nomMax = IsFinite(nominalMaxRangeMeters) ? Math.Max(0f, nominalMaxRangeMeters) : 0f;
            float ld = IsFinite(glideRatio) ? Math.Max(0f, glideRatio) : 0f;
            float minAlt = IsFinite(minReleaseAltMeters) ? Math.Max(0f, minReleaseAltMeters) : 0f;
            float maxAlt = IsFinite(maxReleaseAltMeters) ? Math.Max(minAlt, maxReleaseAltMeters) : minAlt;

            if (h <= 0.1f)
                return new GlideWeaponEnvelope(ld, 0f, 0f, minAlt, maxAlt);

            float tFall = MathF.Sqrt(2f * h / GravityMps2);
            float ballisticM = v * tFall * 0.85f;
            float glideM = h * ld;
            float effectiveM = ld > 0.05f
                ? Math.Max(ballisticM, ballisticM * 0.65f + glideM)
                : ballisticM;

            if (nomMax > 0f && effectiveM > nomMax)
                effectiveM = nomMax;

            return new GlideWeaponEnvelope(ld, ballisticM, effectiveM, minAlt, maxAlt);
        }

        /// <summary>
        /// Evaluates whether a LOAL laser-guided bomb lies inside a forward ballistic/glide
        /// release basket instead of requiring the narrow seeker nose-cone FOV check at release.
        /// </summary>
        public static bool IsWithinLoalBombReleaseBasket(
            float offBoresightAngleDeg,
            float horizontalRangeMeters,
            float launchAltOverTargetMeters,
            float speedMps,
            float nominalMaxRangeMeters,
            float glideRatio,
            float basketHalfAngleDeg = DefaultLoalBasketHalfAngleDeg)
        {
            if (!IsFinite(offBoresightAngleDeg) || !IsFinite(horizontalRangeMeters))
                return false;

            float coneDeg = IsFinite(basketHalfAngleDeg) ? Math.Clamp(basketHalfAngleDeg, 10f, 65f) : DefaultLoalBasketHalfAngleDeg;
            if (offBoresightAngleDeg > coneDeg)
                return false;

            if (launchAltOverTargetMeters <= 1f || horizontalRangeMeters < 0f)
                return false;

            GlideWeaponEnvelope env = ComputeGlideWeaponEnvelope(
                launchAltOverTargetMeters, speedMps, nominalMaxRangeMeters, glideRatio, 0f, launchAltOverTargetMeters);
            return horizontalRangeMeters <= Math.Max(env.EffectiveMaxReleaseRangeMeters, 1f);
        }

        /// <summary>
        /// Computes a non-overfly standoff orbit steering point for a self- or buddy-designating
        /// aircraft keeping the target within operable pod range and outside the 12-degree
        /// ventral fuselage/wing pod mask (localDirY &lt;= sin(12 deg)).
        /// Coordinates are horizontal XZ plane in meters (relative world/local meters).
        /// </summary>
        public static LaserGuardOrbitResult ComputeLaserGuardStandoffOrbit(
            float ownX,
            float ownAltMeters,
            float ownZ,
            float fwdX,
            float fwdZ,
            float prefX,
            float prefZ,
            float targetX,
            float targetAltMeters,
            float targetZ,
            float maxPodRangeMeters,
            float currentLocalDirY,
            float lookaheadMeters = LaserGuardLookaheadMeters)
        {
            if (!IsFinite(ownX) || !IsFinite(ownZ) || !IsFinite(targetX) || !IsFinite(targetZ) ||
                !IsFinite(maxPodRangeMeters) || maxPodRangeMeters <= 100f)
            {
                return default;
            }

            float dx = ownX - targetX;
            float dz = ownZ - targetZ;
            float horizDist = MathF.Sqrt(dx * dx + dz * dz);
            float altDiff = Math.Max(0f, ownAltMeters - targetAltMeters);
            float slantDist = MathF.Sqrt(horizDist * horizDist + altDiff * altDiff);

            float maxSlantAllowed = maxPodRangeMeters * MaxStandoffFractionOfPodRange;
            bool withinPodRange = slantDist <= maxPodRangeMeters * 0.99f;

            // Horizontal range ceiling that keeps slant range within 90% of pod max range.
            float maxHorizForSlant = altDiff < maxSlantAllowed
                ? MathF.Sqrt(maxSlantAllowed * maxSlantAllowed - altDiff * altDiff)
                : maxPodRangeMeters * 0.25f;

            // Prevent overfly / steep nadir gimbal flip: hold at least 1.15 * altDiff horizontally
            // (depression <= ~41 deg) and >= 35% of pod range (when slant allows).
            float minHoriz = Math.Max(altDiff * 1.15f, maxPodRangeMeters * MinStandoffFractionOfPodRange);
            if (minHoriz > maxHorizForSlant)
                minHoriz = maxHorizForSlant;

            float desiredRadius = Math.Clamp(horizDist, minHoriz, maxHorizForSlant);

            // Radial unit vector from target to aircraft.
            float radX;
            float radZ;
            if (horizDist > 1f)
            {
                radX = dx / horizDist;
                radZ = dz / horizDist;
            }
            else
            {
                // Right on top of target: break out opposite current forward direction.
                float fLen = MathF.Sqrt(fwdX * fwdX + fwdZ * fwdZ);
                if (fLen > 1e-4f)
                {
                    radX = fwdX / fLen;
                    radZ = fwdZ / fLen;
                }
                else
                {
                    radX = 0f;
                    radZ = 1f;
                }
            }

            // Two tangent orbit directions around target (clockwise & counter-clockwise).
            float ccwX = -radZ;
            float ccwZ = radX;
            float cwX = radZ;
            float cwZ = -radX;

            // Pick tangent direction best aligned with preferred egress/waypoint direction (or current heading).
            float refX = prefX;
            float refZ = prefZ;
            float refLen = MathF.Sqrt(refX * refX + refZ * refZ);
            if (refLen < 1e-4f)
            {
                refX = fwdX;
                refZ = fwdZ;
                refLen = MathF.Sqrt(refX * refX + refZ * refZ);
            }

            float tanX;
            float tanZ;
            if (refLen > 1e-4f)
            {
                float nx = refX / refLen;
                float nz = refZ / refLen;
                float dotCcw = ccwX * nx + ccwZ * nz;
                float dotCw = cwX * nx + cwZ * nz;
                if (dotCcw >= dotCw)
                {
                    tanX = ccwX;
                    tanZ = ccwZ;
                }
                else
                {
                    tanX = cwX;
                    tanZ = cwZ;
                }
            }
            else
            {
                tanX = ccwX;
                tanZ = ccwZ;
            }

            // Radial restoration gain pulls aircraft smoothly onto desiredRadius without overflying
            // or drifting outside pod range.
            float radialError = desiredRadius - horizDist;
            float radialWeight = Math.Clamp(radialError / Math.Max(400f, desiredRadius * 0.4f), -0.95f, 0.95f);

            // If target is approaching the ventral mask (localDirY near or above sin(12 deg)),
            // bias inward slightly so the aircraft rolls wings-level / belly toward the target.
            bool outsideMask = !OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(currentLocalDirY);
            if (!outsideMask)
            {
                // Turn strictly inward toward target to clear upper-fuselage/wing occlusion.
                radialWeight = Math.Min(radialWeight, -0.75f);
            }

            float dirX = tanX + radX * radialWeight;
            float dirZ = tanZ + radZ * radialWeight;
            float dirLen = MathF.Sqrt(dirX * dirX + dirZ * dirZ);
            if (dirLen < 1e-4f)
            {
                dirX = -radX;
                dirZ = -radZ;
                dirLen = 1f;
            }
            dirX /= dirLen;
            dirZ /= dirLen;

            float step = IsFinite(lookaheadMeters) && lookaheadMeters > 50f ? lookaheadMeters : LaserGuardLookaheadMeters;
            float steerX = ownX + dirX * step;
            float steerZ = ownZ + dirZ * step;

            return new LaserGuardOrbitResult(
                valid: true,
                steerX: steerX,
                steerZ: steerZ,
                desiredRadiusMeters: desiredRadius,
                minStandoffMeters: minHoriz,
                maxStandoffMeters: maxHorizForSlant,
                expectedElevationSin: IsFinite(currentLocalDirY) ? currentLocalDirY : 0f,
                withinPodRange: withinPodRange,
                outsideVentralMask: outsideMask);
        }

        /// <summary>
        /// Evaluates a buddy-lasing candidate score (lower is better; returns float.PositiveInfinity
        /// if hard-excluded). Priority tier 0 = same AirStrike/UnitFormation wingman;
        /// tier 1 = nearby non-player AI aircraft/helicopter with a spare operable pod.
        /// </summary>
        public static float ScoreBuddyLaseCandidate(in BuddyLaseCandidate candidate)
        {
            if (!candidate.Eligible ||
                candidate.IsPlayerControlled ||
                candidate.IsEvadingOrRtbOrBingo ||
                candidate.IsSelfDesignating ||
                candidate.FreeChannels <= 0 ||
                !IsFinite(candidate.DistanceMeters) ||
                !IsFinite(candidate.MaxPodRangeMeters) ||
                candidate.MaxPodRangeMeters <= 0f ||
                candidate.DistanceMeters > candidate.MaxPodRangeMeters)
            {
                return float.PositiveInfinity;
            }

            float tierOffset = candidate.SameStrikeOrFormation ? 0f : 100000f;
            float idealDist = candidate.MaxPodRangeMeters * IdealBuddyRangeFraction;
            float distPenalty = MathF.Abs(candidate.DistanceMeters - idealDist) * 0.5f + candidate.DistanceMeters * 0.25f;
            float channelBonus = Math.Min(candidate.FreeChannels, 4) * 50f;
            return tierOffset + Math.Max(0f, distPenalty - channelBonus);
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}
