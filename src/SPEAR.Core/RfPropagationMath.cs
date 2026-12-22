using System;

namespace SPEAR.Core
{
    /// <summary>Lightweight 3D vector for pure game-independent geometry math in SPEAR.Core.</summary>
    public readonly struct Vec3
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public float LengthSq => X * X + Y * Y + Z * Z;
        public float Length => MathF.Sqrt(LengthSq);
        public Vec3 Normalized()
        {
            float lenSq = LengthSq;
            if (lenSq < 1e-12f) return new Vec3(0f, 0f, 0f);
            float inv = 1f / MathF.Sqrt(lenSq);
            return new Vec3(X * inv, Y * inv, Z * inv);
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);

        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static float HorizontalDistance(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X;
            float dz = a.Z - b.Z;
            return MathF.Sqrt(dx * dx + dz * dz);
        }
    }

    public readonly struct LookdownGeometry
    {
        public readonly bool IsInLookdown;
        public readonly float GrazingAngleRad;
        public readonly float DepressionAngleRad;
        public readonly float HorizonDipRad;
        public readonly float EffectiveClutterWeight;
        public readonly bool IsOverLand;

        public LookdownGeometry(
            bool isInLookdown,
            float grazingAngleRad,
            float depressionAngleRad,
            float horizonDipRad,
            float effectiveClutterWeight,
            bool isOverLand)
        {
            IsInLookdown = isInLookdown;
            GrazingAngleRad = grazingAngleRad;
            DepressionAngleRad = depressionAngleRad;
            HorizonDipRad = horizonDipRad;
            EffectiveClutterWeight = effectiveClutterWeight;
            IsOverLand = isOverLand;
        }
    }

    public readonly struct LookdownClutterEval
    {
        public readonly float RangeMultiplier;
        public readonly bool InLookdown;
        public readonly bool IsNotched;
        public readonly float NotchDepth01;
        public readonly float RadialVelocityKt;
        public readonly bool IsOverLand;

        public LookdownClutterEval(
            float rangeMultiplier,
            bool inLookdown,
            bool isNotched,
            float notchDepth01,
            float radialVelocityKt,
            bool isOverLand)
        {
            RangeMultiplier = rangeMultiplier;
            InLookdown = inLookdown;
            IsNotched = isNotched;
            NotchDepth01 = notchDepth01;
            RadialVelocityKt = radialVelocityKt;
            IsOverLand = isOverLand;
        }

        public static LookdownClutterEval Neutral(bool inLookdown, float radialVelocityKt, bool isOverLand) =>
            new LookdownClutterEval(1f, inLookdown, false, 0f, radialVelocityKt, isOverLand);
    }

    public readonly struct MultipathEval
    {
        public readonly float SignalFadeMultiplier;
        public readonly float ElevationGlintMeters;
        public readonly float GrazingAngleDeg;
        public readonly float RayleighSpecularRho;
        public readonly bool IsMultipathDegraded;
        public readonly bool IsWaveShadowed;
        public readonly float WaveShadowDutyCycle;

        public MultipathEval(
            float signalFadeMultiplier,
            float elevationGlintMeters,
            float grazingAngleDeg,
            float rayleighSpecularRho,
            bool isMultipathDegraded,
            bool isWaveShadowed,
            float waveShadowDutyCycle)
        {
            SignalFadeMultiplier = signalFadeMultiplier;
            ElevationGlintMeters = elevationGlintMeters;
            GrazingAngleDeg = grazingAngleDeg;
            RayleighSpecularRho = rayleighSpecularRho;
            IsMultipathDegraded = isMultipathDegraded;
            IsWaveShadowed = isWaveShadowed;
            WaveShadowDutyCycle = waveShadowDutyCycle;
        }

        public static MultipathEval Neutral(float grazingAngleDeg) =>
            new MultipathEval(1f, 0f, grazingAngleDeg, 0f, false, false, 0f);
    }

    public readonly struct RfSeekerEvalResult
    {
        public readonly LookdownClutterEval Lookdown;
        public readonly MultipathEval Multipath;
        public readonly float CombinedRangeMultiplier;
        public readonly float ClutterHitFactor;
        public readonly float MultipathHitFactor;
        public readonly float EffectiveHitRetention;
        public readonly bool IsLockBlocked;

        public RfSeekerEvalResult(
            LookdownClutterEval lookdown,
            MultipathEval multipath,
            float combinedRangeMultiplier,
            float clutterHitFactor,
            float multipathHitFactor,
            float effectiveHitRetention,
            bool isLockBlocked)
        {
            Lookdown = lookdown;
            Multipath = multipath;
            CombinedRangeMultiplier = combinedRangeMultiplier;
            ClutterHitFactor = clutterHitFactor;
            MultipathHitFactor = multipathHitFactor;
            EffectiveHitRetention = effectiveHitRetention;
            IsLockBlocked = isLockBlocked;
        }
    }

    /// <summary>
    /// Shared zero-GC RF propagation math for SPEAR.Seeker and SPEAR.Radar:
    /// spherical-earth look-down geometry, monostatic/bistatic MLC Doppler notch,
    /// Rayleigh specular multipath fading/glint, deterministic wave-crest shadowing,
    /// and low-altitude intercept calibration.
    /// </summary>
    public static class RfPropagationMath
    {
        private const float RadToDeg = 180f / MathF.PI;
        private const float UnityVelToKnots = SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps;

        public static LookdownGeometry EvaluateLookdownGeometry(
            float sensorAltU,
            float targetVisibleAltU,
            float targetAltOverClutterM,
            float terrainAltU,
            float horizDistU,
            bool isOverLand)
        {
            sensorAltU = SanitizeFinite(sensorAltU);
            targetVisibleAltU = SanitizeFinite(targetVisibleAltU);
            targetAltOverClutterM = MathF.Max(0f, SanitizeFinite(targetAltOverClutterM));
            terrainAltU = SanitizeFinite(terrainAltU);
            float dU = MathF.Max(SanitizeFinite(horizDistU), 1e-4f);

            float hs = MathF.Max(0f, sensorAltU - terrainAltU);
            float horizonDip = hs > 0f ? MathF.Sqrt(2f * hs / SpearUnits.EarthRadiusRadarUnity) : 0f;
            float depression = MathF.Atan2(sensorAltU - targetVisibleAltU, dU) + dU / (2f * SpearUnits.EarthRadiusRadarUnity);
            bool inLookdown = hs > 0f && depression > horizonDip;

            float hsM = MathF.Max(0f, sensorAltU * SpearUnits.MetersPerUnity);
            float dm = MathF.Max(dU * SpearUnits.MetersPerUnity, 1f);
            float grazingRad = MathF.Max(0f, MathF.Atan2(hsM + targetAltOverClutterM, dm) - dm / (2f * SpearUnits.EarthRadiusRadarMeters));

            float lowAltBlend = 0f;
            if (targetAltOverClutterM < 150f && sensorAltU >= targetVisibleAltU - 0.15f)
                lowAltBlend = Clamp01((150f - targetAltOverClutterM) / 110f);

            float clutterWeight = inLookdown ? 1f : lowAltBlend;
            return new LookdownGeometry(inLookdown, grazingRad, depression, horizonDip, clutterWeight, isOverLand);
        }

        public static float ComputeMonostaticRadialSpeedKt(Vec3 sensorPosU, Vec3 targetPosU, Vec3 targetVelU)
        {
            Vec3 los = targetPosU - sensorPosU;
            float lenSq = los.LengthSq;
            if (!float.IsFinite(lenSq) || lenSq < 1e-8f)
                return 0f;

            float invLen = 1f / MathF.Sqrt(lenSq);
            float dot = (targetVelU.X * los.X + targetVelU.Y * los.Y + targetVelU.Z * los.Z) * invLen;
            return MathF.Abs(SanitizeFinite(dot)) * UnityVelToKnots;
        }

        public static float ComputeBistaticRadialSpeedKt(Vec3 illumPosU, Vec3 seekerPosU, Vec3 targetPosU, Vec3 targetVelU)
        {
            Vec3 losI = targetPosU - illumPosU;
            Vec3 losS = targetPosU - seekerPosU;
            float lenSqI = losI.LengthSq;
            float lenSqS = losS.LengthSq;
            bool validI = float.IsFinite(lenSqI) && lenSqI >= 1e-8f;
            bool validS = float.IsFinite(lenSqS) && lenSqS >= 1e-8f;

            if (!validI && !validS)
                return 0f;
            if (!validI)
                return ComputeMonostaticRadialSpeedKt(seekerPosU, targetPosU, targetVelU);
            if (!validS)
                return ComputeMonostaticRadialSpeedKt(illumPosU, targetPosU, targetVelU);

            float invI = 1f / MathF.Sqrt(lenSqI);
            float invS = 1f / MathF.Sqrt(lenSqS);
            float dotI = (targetVelU.X * losI.X + targetVelU.Y * losI.Y + targetVelU.Z * losI.Z) * invI;
            float dotS = (targetVelU.X * losS.X + targetVelU.Y * losS.Y + targetVelU.Z * losS.Z) * invS;
            float vRad = 0.5f * (SanitizeFinite(dotI) + SanitizeFinite(dotS));
            return MathF.Abs(vRad) * UnityVelToKnots;
        }

        public static bool IsTargetOpening(Vec3 seekerPosU, Vec3 targetPosU, Vec3 seekerVelU, Vec3 targetVelU)
        {
            Vec3 los = targetPosU - seekerPosU;
            float lenSq = los.LengthSq;
            if (!float.IsFinite(lenSq) || lenSq < 1e-8f)
                return false;

            float invLen = 1f / MathF.Sqrt(lenSq);
            float targetAlongLos = (targetVelU.X * los.X + targetVelU.Y * los.Y + targetVelU.Z * los.Z) * invLen;
            Vec3 rel = targetVelU - seekerVelU;
            float relAlongLos = (rel.X * los.X + rel.Y * los.Y + rel.Z * los.Z) * invLen;
            return targetAlongLos > 0.25f && relAlongLos > 0f;
        }

        public static LookdownClutterEval EvaluateLookdownAndDoppler(
            in RfSeekerProfile profile,
            in EnvironmentSnapshot env,
            in LookdownGeometry geom,
            float radialSpeedKt,
            bool isTargetAirborne,
            bool isTargetOpening)
        {
            float absRadKt = MathF.Abs(SanitizeFinite(radialSpeedKt));

            // Surface ships/land units are never Doppler-notched.
            if (!isTargetAirborne)
                return LookdownClutterEval.Neutral(geom.IsInLookdown, absRadKt, geom.IsOverLand);

            if (geom.EffectiveClutterWeight <= 0.001f)
                return LookdownClutterEval.Neutral(false, absRadKt, geom.IsOverLand);

            float seaT = Clamp01(env.SeaState / 6f);
            float extraRough = MathF.Max(0f, (env.SeaState - 6f) / 3f) * 0.08f;
            float seaMult = MathF.Max(0.15f, Lerp(profile.LookdownSeaSS0, profile.LookdownSeaSS6, seaT) - extraRough);
            float bgMult = geom.IsOverLand ? profile.LookdownLand : seaMult;

            float notchWidth = profile.NotchHalfWidthKt;
            if (profile.Generation == RfSeekerGeneration.EarlyMonopulsePd && isTargetOpening)
            {
                notchWidth *= 1.20f;
                bgMult *= 0.88f;
            }

            float notchDepth = 0f;
            if (profile.HasDoppler && notchWidth > 0.1f)
            {
                float u = absRadKt / notchWidth;
                if (u <= 0.35f)
                    notchDepth = 1f;
                else if (u < 1.35f)
                    notchDepth = 0.5f * (1f + MathF.Cos(MathF.PI * (u - 0.35f)));
            }

            float notchFloor = geom.IsOverLand ? profile.NotchFloorLand : profile.NotchFloorSea;
            float clutteredMult = Lerp(bgMult, notchFloor, notchDepth);
            float rangeMult = Clamp(Lerp(1f, clutteredMult, geom.EffectiveClutterWeight), 0.10f, 1f);
            bool isNotched = profile.HasDoppler && geom.EffectiveClutterWeight > 0.25f && notchDepth >= 0.55f;

            return new LookdownClutterEval(
                rangeMult,
                geom.IsInLookdown || geom.EffectiveClutterWeight > 0.25f,
                isNotched,
                notchDepth,
                absRadKt,
                geom.IsOverLand);
        }

        public static MultipathEval EvaluateSeaSkimmerMultipath(
            in RfSeekerProfile profile,
            in EnvironmentSnapshot env,
            float sensorAltM,
            float targetAltM,
            float horizDistM,
            bool isOverLand,
            bool isTargetAirborne,
            int missileUid,
            int targetUid)
        {
            float hsM = MathF.Max(0.5f, SanitizeFinite(sensorAltM));
            float htRaw = MathF.Max(0f, SanitizeFinite(targetAltM));
            float dM = MathF.Max(50f, SanitizeFinite(horizDistM));
            float grazingRad = MathF.Max(0f, MathF.Atan2(hsM + htRaw, dM) - dM / (2f * SpearUnits.EarthRadiusRadarMeters));
            float grazingDeg = Clamp(grazingRad * RadToDeg, 0f, 90f);

            if (isOverLand || !isTargetAirborne || htRaw > 120f)
                return MultipathEval.Neutral(grazingDeg);

            float htM = MathF.Max(0.5f, htRaw);
            float lambda = (float.IsFinite(profile.WavelengthMeters) && profile.WavelengthMeters > 0.001f)
                ? MathF.Max(0.005f, profile.WavelengthMeters)
                : 0.03f;

            float bandScale = Clamp(MathF.Pow(lambda / 0.03f, 0.35f), 0.65f, 1.65f);
            float psiMaxDeg = MathF.Max(0.25f, profile.MultipathMaxGrazingDegXBand * bandScale);
            float altTaper = htM <= 60f ? 1f : Clamp01((120f - htM) / 60f);
            float envPsi = Clamp01(1f - grazingDeg / psiMaxDeg) * altTaper;

            float g = (4f * MathF.PI * env.WaveRmsHeightMeters * MathF.Sin(MathF.Max(grazingRad, 0.001f))) / lambda;
            float rhoS = MathF.Exp(-0.5f * MathF.Min(g * g, 40f));

            float phi = (4f * MathF.PI * hsM * htM) / (lambda * dM) + MathF.PI;
            float cosPhi = MathF.Cos(phi);
            float specDip = cosPhi < 0f ? -cosPhi : 0f;

            float specFade = 1f - rhoS * specDip * envPsi * (1f - profile.MultipathResistance) * 0.55f;
            float diffFade = 1f - (1f - rhoS) * envPsi * Clamp01(env.SignificantWaveHeightMeters / 6.0f)
                * (1f - profile.MultipathResistance * 0.70f) * 0.45f;
            float signalFade = Clamp(specFade * diffFade, 0.20f, 1f);

            float glintM = Clamp(
                envPsi * (0.35f + 0.65f * rhoS) * (1f - profile.MultipathResistance) * MathF.Min(htM, 25f) * 0.65f,
                0f, 20f);

            bool isMultipathDegraded = envPsi > 0.15f && (signalFade < 0.90f || glintM > 1.5f);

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
                    dutyCycle = Clamp(heightRatio * angleRatio * seaFactor * 0.60f, 0f, 0.60f);

                    if (dutyCycle > 0.05f)
                    {
                        float period = MathF.Max(env.WavePeriodSeconds, 1f);
                        double cycles = env.MissionTimeSeconds / period + Hash01(missileUid, targetUid);
                        double phase = cycles - Math.Floor(cycles);
                        isWaveShadowed = phase < dutyCycle;
                    }
                }
            }

            return new MultipathEval(
                signalFade,
                glintM,
                grazingDeg,
                rhoS,
                isMultipathDegraded,
                isWaveShadowed,
                dutyCycle);
        }

        public static RfSeekerEvalResult EvaluateFull(
            in RfSeekerProfile profile,
            in EnvironmentSnapshot env,
            Vec3 seekerPosU,
            Vec3? illumPosU,
            Vec3 targetPosU,
            float targetVisibleAltU,
            float targetAltOverClutterM,
            float terrainAltU,
            Vec3 targetVelU,
            Vec3 seekerVelU,
            bool isOverLand,
            bool isTargetAirborne,
            int missileUid,
            int targetUid,
            bool enableLookdownAndDoppler = true,
            bool enableSeaSkimmerMultipath = true,
            bool enableWaveShadowing = true)
        {
            float horizDistU = Vec3.HorizontalDistance(seekerPosU, targetPosU);
            LookdownGeometry geom = EvaluateLookdownGeometry(
                seekerPosU.Y,
                targetVisibleAltU,
                targetAltOverClutterM,
                terrainAltU,
                horizDistU,
                isOverLand);

            float radialKt = illumPosU.HasValue
                ? ComputeBistaticRadialSpeedKt(illumPosU.Value, seekerPosU, targetPosU, targetVelU)
                : ComputeMonostaticRadialSpeedKt(seekerPosU, targetPosU, targetVelU);

            bool opening = IsTargetOpening(seekerPosU, targetPosU, seekerVelU, targetVelU);

            LookdownClutterEval lookdown = enableLookdownAndDoppler
                ? EvaluateLookdownAndDoppler(in profile, in env, in geom, radialKt, isTargetAirborne, opening)
                : LookdownClutterEval.Neutral(geom.IsInLookdown, radialKt, isOverLand);

            MultipathEval rawMp = EvaluateSeaSkimmerMultipath(
                in profile,
                in env,
                seekerPosU.Y * SpearUnits.MetersPerUnity,
                targetAltOverClutterM,
                horizDistU * SpearUnits.MetersPerUnity,
                isOverLand,
                isTargetAirborne,
                missileUid,
                targetUid);

            if (illumPosU.HasValue && !isOverLand && isTargetAirborne)
            {
                float illumDistM = Vec3.HorizontalDistance(illumPosU.Value, targetPosU) * SpearUnits.MetersPerUnity;
                MultipathEval illumMp = EvaluateSeaSkimmerMultipath(
                    in profile,
                    in env,
                    illumPosU.Value.Y * SpearUnits.MetersPerUnity,
                    targetAltOverClutterM,
                    illumDistM,
                    isOverLand: false,
                    isTargetAirborne: true,
                    missileUid ^ 0x5A5A,
                    targetUid);

                // Bistatic SARH illuminator leg: shipboard illuminators at ~20 m altitude suffer shallow-grazing
                // multipath and wave-crest shadowing even when the lofted missile dives steeply onto the target.
                float illumFade = 1f - (1f - illumMp.SignalFadeMultiplier) * 0.75f;
                float combinedFade = Clamp(rawMp.SignalFadeMultiplier * illumFade, 0.20f, 1f);
                float combinedGlint = MathF.Max(rawMp.ElevationGlintMeters, illumMp.ElevationGlintMeters * 0.75f);
                float minGrazing = MathF.Min(rawMp.GrazingAngleDeg, illumMp.GrazingAngleDeg);
                float maxRho = MathF.Max(rawMp.RayleighSpecularRho, illumMp.RayleighSpecularRho);
                bool combinedDegraded = rawMp.IsMultipathDegraded || illumMp.IsMultipathDegraded;
                bool combinedShadowed = rawMp.IsWaveShadowed || illumMp.IsWaveShadowed;
                float combinedDuty = MathF.Max(rawMp.WaveShadowDutyCycle, illumMp.WaveShadowDutyCycle);

                rawMp = new MultipathEval(
                    combinedFade,
                    combinedGlint,
                    minGrazing,
                    maxRho,
                    combinedDegraded,
                    combinedShadowed,
                    combinedDuty);
            }

            MultipathEval multipath = new MultipathEval(
                enableSeaSkimmerMultipath ? rawMp.SignalFadeMultiplier : 1f,
                enableSeaSkimmerMultipath ? rawMp.ElevationGlintMeters : 0f,
                rawMp.GrazingAngleDeg,
                rawMp.RayleighSpecularRho,
                enableSeaSkimmerMultipath && rawMp.IsMultipathDegraded,
                enableWaveShadowing && rawMp.IsWaveShadowed,
                enableWaveShadowing ? rawMp.WaveShadowDutyCycle : 0f);

            float combinedRange = Clamp(lookdown.RangeMultiplier * multipath.SignalFadeMultiplier, 0.10f, 1f);

            float clutterHit = 1f;
            if (enableLookdownAndDoppler && isTargetAirborne)
            {
                if (lookdown.IsNotched)
                {
                    clutterHit = Lerp(0.80f, 0.52f, lookdown.NotchDepth01) * (0.85f + 0.15f * profile.MultipathResistance);
                }
                else if (lookdown.InLookdown && lookdown.RangeMultiplier < 0.75f)
                {
                    clutterHit = Lerp(0.75f, 1f, lookdown.RangeMultiplier / 0.75f);
                }
                clutterHit = Clamp(clutterHit, 0.35f, 1f);
            }

            float multipathHit = 1f;
            if (isTargetAirborne && (multipath.IsMultipathDegraded || multipath.IsWaveShadowed || multipath.WaveShadowDutyCycle > 0.01f))
            {
                float glintRefM = Clamp(targetAltOverClutterM, 6f, 18f);
                float glintPenalty = Clamp01(multipath.ElevationGlintMeters / glintRefM) * 0.62f;
                float diffusePenalty = (1f - multipath.SignalFadeMultiplier) * 0.35f;
                float wavePenalty = multipath.IsWaveShadowed ? 0.35f : (multipath.WaveShadowDutyCycle * 0.35f);
                multipathHit = Clamp(1f - glintPenalty - diffusePenalty - wavePenalty, 0.20f, 1f);
            }

            float hitRetention = Clamp(clutterHit * multipathHit, 0.15f, 1f);
            bool lockBlocked = multipath.IsWaveShadowed;

            return new RfSeekerEvalResult(
                lookdown,
                multipath,
                combinedRange,
                clutterHit,
                multipathHit,
                hitRetention,
                lockBlocked);
        }

        /// <summary>
        /// Replaces vanilla's static low-altitude AltitudeOverClutter penalty band in
        /// Utils.GetInterceptionChance while strictly preserving MaxAlt ceiling and IsPoppingUp penalties.
        /// </summary>
        public static float ComputeAdjustedAltitudeOverClutter(
            float rawAltU,
            float minAttackAltU,
            float maxAttackAltU,
            bool isPoppingUp,
            out bool suppressed)
        {
            rawAltU = SanitizeFinite(rawAltU);
            minAttackAltU = SanitizeFinite(minAttackAltU);
            maxAttackAltU = SanitizeFinite(maxAttackAltU);

            if (isPoppingUp || minAttackAltU <= 0f || rawAltU > maxAttackAltU)
            {
                suppressed = false;
                return rawAltU;
            }

            float bandTop = MathF.Min(minAttackAltU * 3f, minAttackAltU + 0.907142f);
            if (rawAltU >= bandTop)
            {
                suppressed = false;
                return rawAltU;
            }

            float safeAlt = bandTop + 0.05f;
            if (safeAlt >= maxAttackAltU)
            {
                suppressed = false;
                return rawAltU;
            }

            suppressed = true;
            return safeAlt;
        }

        public static float Hash01(int a, int b)
        {
            unchecked
            {
                uint h = (uint)a * 0x9E3779B1u ^ ((uint)b * 0x85EBCA77u + 0xC2B2AE3Du);
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 16777216f;
            }
        }

        private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
    }
}
