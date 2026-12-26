using System;

namespace SPEAR.Core
{
    [Flags]
    public enum LandAttackNavFlags
    {
        None = 0,
        GnssActive = 1 << 0,
        GnssJammed = 1 << 1,
        TercomFixActive = 1 << 2,
        TercomOverWater = 1 << 3,
        TercomDeniedFlat = 1 << 4,
        DsmacLockActive = 1 << 5,
        DsmacDegradedWeather = 1 << 6,
        DsmacDegradedNight = 1 << 7,
        NavFallbackIns = 1 << 8,
        TerminalIirYielded = 1 << 9
    }

    public readonly struct GnssJammerSample
    {
        public readonly float DistanceNm;
        public readonly float ErpWatts;
        public readonly float OffAxisDeg;
        public readonly float HalfConeDeg;
        public readonly bool HasLineOfSight;

        public GnssJammerSample(
            float distanceNm,
            float erpWatts,
            float offAxisDeg,
            float halfConeDeg,
            bool hasLineOfSight)
        {
            DistanceNm = distanceNm;
            ErpWatts = erpWatts;
            OffAxisDeg = offAxisDeg;
            HalfConeDeg = halfConeDeg;
            HasLineOfSight = hasLineOfSight;
        }
    }

    public struct LandAttackNavState
    {
        public float PositionErrorMeters;
        public float AppliedOffsetMeters;
        public float DriftDirX;
        public float DriftDirZ;
        public float RadialScale;
        public float GnssJamMarginDb;
        public float TercomReliefMeters;
        public float DsmacQuality;
        public float CurBucketMinM;
        public float CurBucketMaxM;
        public float PrevBucketMinM;
        public float PrevBucketMaxM;
        public bool HasPrevBucket;
        public int TerrainSampleCount;
        public float TerrainWindowDistMeters;
        public LandAttackNavFlags Flags;
        public bool Initialized;

        public void Reset()
        {
            this = default;
        }
    }

    /// <summary>
    /// Zero-GC land-attack navigation degradation model covering L-band GNSS jamming,
    /// TERCOM terrain-relief gating, DSMAC optical/weather correlation, and INS fallback drift.
    /// </summary>
    public static class LandAttackNavMath
    {
        private const float TercomWindowMeters = 2500.0f;
        private const float TercomMinReliefMeters = 12.0f;
        private const float TercomFullReliefMeters = 45.0f;
        private const float DsmacRangeNm = 4.0f;
        private const float DsmacMinLockQuality = 0.45f;
        private const float OffsetSlewMetersPerSec = 60.0f;

        // Free-space L1 (1.575 GHz) path loss at 1 nm = 101.74 dB, GPS signal = -158 dBW -> J/S = 10*log10(ERP_W / d_nm^2) + 56.26 dB.
        private const float GpsL1JsOffsetDb = 56.26f;
        private const float EarlyGnssJamThresholdDb = 58.0f;
        private const float ModernMCodeJamThresholdDb = 72.0f;

        public static float EvaluateGnssJammingMarginDb(
            GnssAntiJamTier tier,
            ReadOnlySpan<GnssJammerSample> jammers,
            out bool isJammed)
        {
            isJammed = false;
            if (tier == GnssAntiJamTier.None || jammers.IsEmpty)
                return -99f;

            float totalLinear = 0f;
            for (int i = 0; i < jammers.Length; i++)
            {
                ref readonly GnssJammerSample j = ref jammers[i];
                if (!j.HasLineOfSight
                    || !float.IsFinite(j.ErpWatts) || j.ErpWatts <= 0f
                    || !float.IsFinite(j.DistanceNm)
                    || !float.IsFinite(j.OffAxisDeg)
                    || !float.IsFinite(j.HalfConeDeg))
                {
                    continue;
                }

                float gainDb;
                if (j.HalfConeDeg >= 175f || j.OffAxisDeg <= j.HalfConeDeg)
                {
                    gainDb = 0f;
                }
                else if (j.OffAxisDeg <= j.HalfConeDeg * 2f)
                {
                    float t = (j.OffAxisDeg - j.HalfConeDeg) / MathF.Max(1f, j.HalfConeDeg);
                    gainDb = -15f * t;
                }
                else
                {
                    gainDb = -25f;
                }

                float gainLin = MathF.Pow(10f, gainDb * 0.1f);
                float distNm = MathF.Max(0.25f, j.DistanceNm);
                totalLinear += (j.ErpWatts * gainLin) / (distNm * distNm);
            }

            if (totalLinear <= 1e-9f)
                return -99f;

            float jsDb = 10f * MathF.Log10(totalLinear) + GpsL1JsOffsetDb;
            float thresholdDb = tier == GnssAntiJamTier.ModernCrpaMCode
                ? ModernMCodeJamThresholdDb
                : EarlyGnssJamThresholdDb;
            float marginDb = jsDb - thresholdDb;
            isJammed = marginDb > 0f;
            return marginDb;
        }

        public static float EvaluateTercomQuality(bool isOverLand, float terrainReliefMeters, out bool flatDenied)
        {
            if (!isOverLand)
            {
                flatDenied = false;
                return 0f;
            }

            if (terrainReliefMeters < TercomMinReliefMeters)
            {
                flatDenied = true;
                return 0f;
            }

            flatDenied = false;
            return Math.Clamp((terrainReliefMeters - TercomMinReliefMeters) / (TercomFullReliefMeters - TercomMinReliefMeters), 0.25f, 1.0f);
        }

        public static float EvaluateDsmacQuality(
            in EnvironmentSnapshot env,
            float altAglMeters,
            float altMslMeters,
            bool isOverLand,
            out bool weatherDegraded,
            out bool nightDegraded)
        {
            weatherDegraded = false;
            nightDegraded = false;
            if (!isOverLand || !float.IsFinite(altAglMeters) || !float.IsFinite(altMslMeters))
                return 0f;

            float q = 1.0f;
            if (env.SunlightIntensity < 0.20f)
            {
                if (altAglMeters < 250f)
                {
                    q *= 0.80f;
                }
                else
                {
                    q *= 0.35f;
                    nightDegraded = true;
                }
            }

            if (env.Clouds >= CloudCoverKind.Broken && altMslMeters > env.CloudBaseMeters)
            {
                q *= 0.15f;
                weatherDegraded = true;
            }

            if (env.IsFog)
            {
                q *= 0.25f;
                weatherDegraded = true;
            }

            if (env.IsSnowing)
            {
                q *= 0.35f;
                weatherDegraded = true;
            }

            if (env.IsRaining)
            {
                q *= 0.60f;
                if (q < 0.50f)
                    weatherDegraded = true;
            }

            if (env.Clouds == CloudCoverKind.Overcast)
                q *= 0.80f;

            if (q < DsmacMinLockQuality && !nightDegraded)
                weatherDegraded = true;

            return Math.Clamp(q, 0f, 1f);
        }

        public static void StepNavigation(
            ref LandAttackNavState state,
            in LandAttackNavProfile profile,
            in EnvironmentSnapshot env,
            float dtSec,
            float speedMps,
            float altAglMeters,
            float terrainHeightMeters,
            float distToTargetNm,
            bool gnssJammed,
            float gnssJamMarginDb,
            bool terminalSeekerLocked,
            int missileUid)
        {
            if (!profile.IsLandAttackNavCapable)
            {
                state.Flags = LandAttackNavFlags.None;
                state.AppliedOffsetMeters = 0f;
                return;
            }

            if (!state.Initialized)
            {
                InitializeSeed(ref state, in profile, missileUid);
            }

            if (terminalSeekerLocked)
            {
                state.Flags = LandAttackNavFlags.TerminalIirYielded;
                state.AppliedOffsetMeters = 0f;
                return;
            }

            float clampedDt = float.IsFinite(dtSec) ? Math.Clamp(dtSec, 0f, 1.0f) : 0f;
            float safeSpeedMps = float.IsFinite(speedMps) ? MathF.Max(0f, speedMps) : 0f;
            float safeAltAglM = float.IsFinite(altAglMeters) ? MathF.Max(0f, altAglMeters) : 0f;
            float safeTerrainM = float.IsFinite(terrainHeightMeters) ? terrainHeightMeters : 0f;
            float safeDistNm = float.IsFinite(distToTargetNm) ? MathF.Max(0f, distToTargetNm) : 999f;
            float safeMarginDb = float.IsFinite(gnssJamMarginDb) ? gnssJamMarginDb : -99f;

            bool isOverLand = safeTerrainM > 0.1f;

            // Exact two-bucket rolling TERCOM terrain-relief window (~2500 m per bucket).
            if (isOverLand)
            {
                if (state.TerrainSampleCount == 0)
                {
                    state.CurBucketMinM = safeTerrainM;
                    state.CurBucketMaxM = safeTerrainM;
                    state.PrevBucketMinM = safeTerrainM;
                    state.PrevBucketMaxM = safeTerrainM;
                    state.HasPrevBucket = false;
                    state.TerrainSampleCount = 1;
                    state.TerrainWindowDistMeters = 0f;
                }
                else
                {
                    if (safeTerrainM < state.CurBucketMinM) state.CurBucketMinM = safeTerrainM;
                    if (safeTerrainM > state.CurBucketMaxM) state.CurBucketMaxM = safeTerrainM;
                    state.TerrainSampleCount++;
                    state.TerrainWindowDistMeters += safeSpeedMps * clampedDt;

                    if (state.TerrainWindowDistMeters >= TercomWindowMeters)
                    {
                        state.PrevBucketMinM = state.CurBucketMinM;
                        state.PrevBucketMaxM = state.CurBucketMaxM;
                        state.HasPrevBucket = true;
                        state.CurBucketMinM = safeTerrainM;
                        state.CurBucketMaxM = safeTerrainM;
                        state.TerrainWindowDistMeters = 0f;
                    }
                }

                float minH = state.HasPrevBucket ? MathF.Min(state.CurBucketMinM, state.PrevBucketMinM) : state.CurBucketMinM;
                float maxH = state.HasPrevBucket ? MathF.Max(state.CurBucketMaxM, state.PrevBucketMaxM) : state.CurBucketMaxM;
                state.TercomReliefMeters = MathF.Max(0f, maxH - minH);
            }
            else
            {
                state.TerrainSampleCount = 0;
                state.TerrainWindowDistMeters = 0f;
                state.HasPrevBucket = false;
                state.TercomReliefMeters = 0f;
            }

            LandAttackNavFlags flags = LandAttackNavFlags.None;
            state.GnssJamMarginDb = safeMarginDb;

            bool gnssActive = false;
            if (profile.HasGnss)
            {
                if (gnssJammed)
                {
                    flags |= LandAttackNavFlags.GnssJammed;
                }
                else
                {
                    gnssActive = true;
                    flags |= LandAttackNavFlags.GnssActive;
                }
            }

            float tercomQuality = 0f;
            bool tercomActive = false;
            if (profile.HasTercom)
            {
                if (!isOverLand)
                {
                    flags |= LandAttackNavFlags.TercomOverWater;
                }
                else
                {
                    tercomQuality = EvaluateTercomQuality(true, state.TercomReliefMeters, out bool flatDenied);
                    if (flatDenied)
                    {
                        flags |= LandAttackNavFlags.TercomDeniedFlat;
                    }
                    else if (tercomQuality >= 0.25f && safeDistNm > 0.3f)
                    {
                        tercomActive = true;
                        flags |= LandAttackNavFlags.TercomFixActive;
                    }
                }
            }

            bool dsmacActive = false;
            state.DsmacQuality = 0f;
            if (profile.HasDsmac && safeDistNm <= DsmacRangeNm)
            {
                float altMslM = safeAltAglM + MathF.Max(0f, safeTerrainM);
                float dsmacQ = EvaluateDsmacQuality(in env, safeAltAglM, altMslM, isOverLand, out bool wxDeg, out bool nightDeg);
                state.DsmacQuality = dsmacQ;
                if (wxDeg) flags |= LandAttackNavFlags.DsmacDegradedWeather;
                if (nightDeg) flags |= LandAttackNavFlags.DsmacDegradedNight;
                if (isOverLand && dsmacQ >= DsmacMinLockQuality)
                {
                    dsmacActive = true;
                    flags |= LandAttackNavFlags.DsmacLockActive;
                }
            }

            if (dsmacActive)
            {
                float targetCep = profile.DsmacCepMeters / MathF.Max(0.25f, state.DsmacQuality);
                if (targetCep < state.PositionErrorMeters)
                {
                    float alpha = 1f - MathF.Exp(-clampedDt / 4.0f);
                    state.PositionErrorMeters = Lerp(state.PositionErrorMeters, targetCep, alpha);
                }
            }
            else if (gnssActive)
            {
                float alpha = 1f - MathF.Exp(-clampedDt / 10.0f);
                state.PositionErrorMeters = Lerp(state.PositionErrorMeters, profile.NominalCepMeters, alpha);
            }
            else if (tercomActive)
            {
                float targetCep = MathF.Max(profile.TercomCepMeters, profile.TercomCepMeters / MathF.Max(0.4f, tercomQuality));
                if (state.PositionErrorMeters > targetCep)
                {
                    float alpha = 1f - MathF.Exp(-clampedDt / 8.0f);
                    state.PositionErrorMeters = Lerp(state.PositionErrorMeters, targetCep, alpha);
                }
            }
            else
            {
                flags |= LandAttackNavFlags.NavFallbackIns;
                state.PositionErrorMeters = MathF.Min(
                    profile.MaxDriftMeters,
                    state.PositionErrorMeters + profile.ImuDriftMetersPerSec * clampedDt);
            }

            state.Flags = flags;

            float excess = MathF.Max(0f, state.PositionErrorMeters - profile.NominalCepMeters);
            float targetOffset = excess * state.RadialScale;
            state.AppliedOffsetMeters = MoveTowards(
                state.AppliedOffsetMeters, targetOffset, OffsetSlewMetersPerSec * clampedDt);
        }

        public static string FormatStatusBadge(LandAttackNavFlags flags, float positionErrorMeters)
        {
            if ((flags & LandAttackNavFlags.TerminalIirYielded) != 0)
                return string.Empty;
            if ((flags & LandAttackNavFlags.DsmacLockActive) != 0)
                return " [DSMAC LOCK]";
            if ((flags & LandAttackNavFlags.GnssJammed) != 0 && (flags & LandAttackNavFlags.NavFallbackIns) != 0)
                return $" [GNSS JAM -> INS {positionErrorMeters:F0}m]";
            if ((flags & LandAttackNavFlags.DsmacDegradedWeather) != 0)
                return $" [DSMAC WX {positionErrorMeters:F0}m]";
            if ((flags & LandAttackNavFlags.TercomFixActive) != 0)
                return " [TERCOM FIX]";
            if ((flags & LandAttackNavFlags.GnssJammed) != 0)
                return " [GNSS JAM]";
            if ((flags & LandAttackNavFlags.TercomDeniedFlat) != 0 && (flags & LandAttackNavFlags.NavFallbackIns) != 0)
                return $" [TERCOM FLAT {positionErrorMeters:F0}m]";
            if ((flags & LandAttackNavFlags.NavFallbackIns) != 0 && positionErrorMeters > 25f)
                return $" [INS DRIFT {positionErrorMeters:F0}m]";
            return string.Empty;
        }

        private static void InitializeSeed(ref LandAttackNavState state, in LandAttackNavProfile profile, int missileUid)
        {
            ulong h1 = SeaSkimmerHazardMath.SplitMix64((ulong)(uint)missileUid ^ 0xA5A5A5A55A5A5A5AUL);
            ulong h2 = SeaSkimmerHazardMath.SplitMix64(h1);
            ulong h3 = SeaSkimmerHazardMath.SplitMix64(h2);

            double angle = ((h1 >> 11) * (1.0 / (1UL << 53))) * (2.0 * Math.PI);
            state.DriftDirX = (float)Math.Cos(angle);
            state.DriftDirZ = (float)Math.Sin(angle);

            // Deterministic Rayleigh-like radial scale clamped to [0.55, 1.85].
            double u1 = Math.Max(1e-6, (h2 >> 11) * (1.0 / (1UL << 53)));
            double u2 = (h3 >> 11) * (1.0 / (1UL << 53));
            double z = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Abs(Math.Cos(2.0 * Math.PI * u2));
            state.RadialScale = Math.Clamp(0.55f + 0.70f * (float)z, 0.55f, 1.85f);

            state.PositionErrorMeters = profile.NominalCepMeters;
            state.AppliedOffsetMeters = 0f;
            state.Initialized = true;
        }

        private static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            if (MathF.Abs(target - current) <= maxDelta)
                return target;
            return current + MathF.Sign(target - current) * maxDelta;
        }
    }
}
