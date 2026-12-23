using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Immutable zero-GC snapshot of a single active passive chaff cloud in world space.
    /// Active RF repeaters (Nulka, Sealem, C-GEM) and NonRf rounds (DIRCM/flares) are excluded.
    /// </summary>
    public readonly struct PassiveChaffCloudSnapshot
    {
        public readonly int CloudUid;
        public readonly Vec3 PositionU;
        public readonly Vec3 VelocityU;
        public readonly float EffectiveRcsSqm;
        public readonly float PeakRcsSqm;
        public readonly float HorizontalRadiusMeters;
        public readonly float VerticalHalfHeightMeters;
        public readonly float AgeSec;
        public readonly RfCountermeasureKind Kind;

        public PassiveChaffCloudSnapshot(
            int cloudUid,
            Vec3 positionU,
            Vec3 velocityU,
            float effectiveRcsSqm,
            float peakRcsSqm,
            float horizontalRadiusMeters,
            float verticalHalfHeightMeters,
            float ageSec,
            RfCountermeasureKind kind)
        {
            CloudUid = cloudUid;
            PositionU = positionU;
            VelocityU = velocityU;
            EffectiveRcsSqm = effectiveRcsSqm;
            PeakRcsSqm = peakRcsSqm;
            HorizontalRadiusMeters = horizontalRadiusMeters;
            VerticalHalfHeightMeters = verticalHalfHeightMeters;
            AgeSec = ageSec;
            Kind = kind;
        }

        public bool IsEligible =>
            (Kind == RfCountermeasureKind.PassiveShipChaff || Kind == RfCountermeasureKind.PassiveAirChaff)
            && float.IsFinite(EffectiveRcsSqm) && EffectiveRcsSqm > 0.01f
            && float.IsFinite(HorizontalRadiusMeters) && HorizontalRadiusMeters > 0.1f
            && float.IsFinite(VerticalHalfHeightMeters) && VerticalHalfHeightMeters > 0.1f
            && float.IsFinite(PositionU.X) && float.IsFinite(PositionU.Y) && float.IsFinite(PositionU.Z);
    }

    public readonly struct RadarChaffEval
    {
        public readonly float ClutterToNoiseRatio;
        public readonly float ClutterRangeMultiplier;
        public readonly float TwoWayPathAttenDb;
        public readonly float PathAttenRangeMultiplier;
        public readonly float CombinedRangeMultiplier;
        public readonly bool IsDegraded;
        public readonly int IntersectingCloudCount;

        public RadarChaffEval(
            float clutterToNoiseRatio,
            float clutterRangeMultiplier,
            float twoWayPathAttenDb,
            float pathAttenRangeMultiplier,
            bool isDegraded,
            int intersectingCloudCount)
        {
            ClutterToNoiseRatio = clutterToNoiseRatio;
            ClutterRangeMultiplier = clutterRangeMultiplier;
            TwoWayPathAttenDb = twoWayPathAttenDb;
            PathAttenRangeMultiplier = pathAttenRangeMultiplier;
            CombinedRangeMultiplier = clutterRangeMultiplier * pathAttenRangeMultiplier;
            IsDegraded = isDegraded;
            IntersectingCloudCount = intersectingCloudCount;
        }

        public static RadarChaffEval Neutral => new RadarChaffEval(0f, 1f, 0f, 1f, false, 0);
    }

    /// <summary>
    /// Pure zero-GC physics solver for passive chaff radar clutter, STC/sidelobe saturation,
    /// same-cell C/S masking, Doppler rejection relative to live cloud drift velocity, and
    /// 3D ray-ellipsoid path attenuation. Evaluates clouds symmetrically for friendly and
    /// enemy radars with no altitude shortcuts.
    /// </summary>
    public static class RadarChaffMath
    {
        private const float RadToDeg = 180f / MathF.PI;
        private const float FourThirdsPi = (4f / 3f) * MathF.PI;
        private const float TwoRearthInv = 1f / (2f * SpearUnits.EarthRadiusRadarMeters);

        // Calibrated against 07_Countermeasures.csv PeakRcsSqm (ship: 2,200-7,500 m^2, air: 22-45 m^2).
        // Bloomed 4,200 m^2 ship cloud (rH=200m, rV=55m, chord=400m) -> ~0.82 dB 1-way (~1.64 dB 2-way) in X-band.
        // Fresh dense 4,200 m^2 cloud (rH=100m, rV=35m, chord=200m) -> ~2.58 dB 1-way (~5.16 dB 2-way) in X-band.
        private const float AttenuationCoeffPerM = 4.5f;
        private const float MaxOneWayAttenDb = 16.0f;
        private const float MaxTwoWayAttenDb = 24.0f;

        // Near-field STC-compressed C/N saturation scale and range-independent same-cell C/S scale.
        private const float NearFieldCnScale = 0.055f;
        private const float SameCellCsScale = 0.012f;
        private const float StcKneeMeters = 250.0f;
        private const float MaxLinearCnRatio = 250.0f;

        // Gentle post-bloom turbulent dipole cloud expansion rate (capped at 1.6x bloomed radius).
        private const float PostBloomExpansionPerSec = 0.015f;
        private const float MaxPostBloomExpansion = 1.6f;

        public static bool IsPassiveChaffKind(RfCountermeasureKind kind) =>
            kind == RfCountermeasureKind.PassiveShipChaff || kind == RfCountermeasureKind.PassiveAirChaff;

        public static float GetBandWeight(RfBand band)
        {
            switch (band)
            {
                case RfBand.X:
                case RfBand.Ku:
                case RfBand.K:
                case RfBand.Ka:
                    return 1.00f;
                case RfBand.C:
                    return 0.55f;
                case RfBand.S:
                    return 0.30f;
                case RfBand.L:
                    return 0.10f;
                case RfBand.Uhf:
                case RfBand.Vhf:
                    return 0.04f;
                default:
                    return 0.60f;
            }
        }

        public static RfBand ResolveEffectiveBand(in RadarProfile profile)
        {
            if (profile.Band != RfBand.Unknown)
                return profile.Band;
            return ClassifyBandFromWavelength(profile.WavelengthMeters);
        }

        public static RfBand ClassifyBandFromWavelength(float wavelengthMeters)
        {
            if (!float.IsFinite(wavelengthMeters) || wavelengthMeters <= 0.0005f)
                return RfBand.Unknown;
            float freqGhz = 0.299792458f / wavelengthMeters;
            if (freqGhz >= 27f) return RfBand.Ka;
            if (freqGhz >= 18f) return RfBand.K;
            if (freqGhz >= 12f) return RfBand.Ku;
            if (freqGhz >= 8f) return RfBand.X;
            if (freqGhz >= 4f) return RfBand.C;
            if (freqGhz >= 2f) return RfBand.S;
            if (freqGhz >= 1f) return RfBand.L;
            if (freqGhz >= 0.3f) return RfBand.Uhf;
            return RfBand.Vhf;
        }

        public static float ResolveRangeGateHalfMeters(RadarSignalClass signalClass)
        {
            switch (signalClass)
            {
                case RadarSignalClass.NonCoherentPulse: return 450f;
                case RadarSignalClass.Mti: return 260f;
                case RadarSignalClass.EarlyPulseDoppler: return 150f;
                case RadarSignalClass.ModernDigitalPd: return 80f;
                default: return 150f;
            }
        }

        public static void ComputeCloudSemiAxesMeters(
            RfCountermeasureKind kind,
            float ageSec,
            float bloomSec,
            out float horizontalRadiusMeters,
            out float verticalHalfHeightMeters)
        {
            float safeBloom = bloomSec > 0.1f && float.IsFinite(bloomSec) ? bloomSec : 4.0f;
            float safeAge = MathF.Max(0f, float.IsFinite(ageSec) ? ageSec : 0f);
            float b = MathF.Sqrt(Clamp01(safeAge / safeBloom));
            float postBloom = safeAge > safeBloom
                ? MathF.Min(MaxPostBloomExpansion, 1.0f + PostBloomExpansionPerSec * (safeAge - safeBloom))
                : 1.0f;

            if (kind == RfCountermeasureKind.PassiveAirChaff)
            {
                horizontalRadiusMeters = (60f + 60f * b) * postBloom;
                verticalHalfHeightMeters = (25f + 15f * b) * postBloom;
            }
            else if (kind == RfCountermeasureKind.PassiveShipChaff)
            {
                horizontalRadiusMeters = (100f + 100f * b) * postBloom;
                verticalHalfHeightMeters = (35f + 20f * b) * postBloom;
            }
            else
            {
                horizontalRadiusMeters = 0f;
                verticalHalfHeightMeters = 0f;
            }
        }

        /// <summary>
        /// Volume (m^3) of the vertical-axis ellipsoid above the sea surface (y >= 0).
        /// Uses the exact spherical-cap formula when the cloud settles partially below y = 0.
        /// </summary>
        public static float ComputeSeaClampedEllipsoidVolume(float rH, float rV, float centerAltMeters)
        {
            if (!(rH > 0.1f) || !(rV > 0.1f) || !float.IsFinite(rH) || !float.IsFinite(rV))
                return 0f;
            float fullVol = FourThirdsPi * rH * rH * rV;
            float hC = MathF.Max(0f, SanitizeFinite(centerAltMeters));
            if (hC >= rV)
                return fullVol;

            // Fraction of ellipsoid volume above plane y = 0: u = hC / rV in [0, 1].
            // Integral from -u to 1 of (3/4)*(1 - s^2) ds = 0.5 + 0.75*u - 0.25*u^3.
            float u = Clamp01(hC / rV);
            float frac = 0.5f + 0.75f * u - 0.25f * u * u * u;
            return fullVol * Clamp(frac, 0.5f, 1.0f);
        }

        /// <summary>
        /// Computes exact elevation-angle bounds of a sea-clamped cloud from an observer position,
        /// accounting for standard 4/3-earth radar horizon curvature dip at range.
        /// Returns false if horizontal distance is degenerate (&lt; 1 m).
        /// </summary>
        public static bool ComputeCloudElevationBoundsDeg(
            in Vec3 observerPosM,
            in Vec3 cloudPosM,
            float verticalHalfHeightMeters,
            out float bottomElevDeg,
            out float topElevDeg,
            out float horizDistMeters)
        {
            float dx = SanitizeFinite(cloudPosM.X) - SanitizeFinite(observerPosM.X);
            float dz = SanitizeFinite(cloudPosM.Z) - SanitizeFinite(observerPosM.Z);
            horizDistMeters = MathF.Sqrt(dx * dx + dz * dz);
            if (!float.IsFinite(horizDistMeters) || horizDistMeters < 1.0f)
            {
                bottomElevDeg = -90f;
                topElevDeg = 90f;
                return false;
            }

            float hS = MathF.Max(0f, SanitizeFinite(observerPosM.Y));
            float hC = MathF.Max(0f, SanitizeFinite(cloudPosM.Y));
            float rV = MathF.Max(0f, SanitizeFinite(verticalHalfHeightMeters));

            float hTop = hC + rV;
            float hBot = MathF.Max(0f, hC - rV);
            float dipRad = horizDistMeters * TwoRearthInv;
            topElevDeg = (MathF.Atan2(hTop - hS, horizDistMeters) - dipRad) * RadToDeg;
            bottomElevDeg = (MathF.Atan2(hBot - hS, horizDistMeters) - dipRad) * RadToDeg;
            return true;
        }

        /// <summary>
        /// Computes exact 3D chord length (meters) where segment startPosM -> endPosM traverses
        /// the vertical-axis ellipsoid centered at cloudPosM with semi-axes (rH, rV, rH),
        /// clamped strictly to y >= 0 (above sea surface) and t in [0, tMax].
        /// </summary>
        public static float ComputeRayEllipsoidChordMeters(
            in Vec3 startPosM,
            in Vec3 endPosM,
            in Vec3 cloudPosM,
            float rH,
            float rV,
            float excludeEndCellMeters = 0f)
        {
            if (!(rH > 0.1f) || !(rV > 0.1f) || !float.IsFinite(rH) || !float.IsFinite(rV))
                return 0f;
            if (!float.IsFinite(cloudPosM.X) || !float.IsFinite(cloudPosM.Y) || !float.IsFinite(cloudPosM.Z))
                return 0f;
            if (!float.IsFinite(startPosM.X) || !float.IsFinite(startPosM.Y) || !float.IsFinite(startPosM.Z))
                return 0f;
            if (!float.IsFinite(endPosM.X) || !float.IsFinite(endPosM.Y) || !float.IsFinite(endPosM.Z))
                return 0f;

            float sx = startPosM.X;
            float sy = MathF.Max(0f, startPosM.Y);
            float sz = startPosM.Z;

            float dx = endPosM.X - sx;
            float dy = MathF.Max(0f, endPosM.Y) - sy;
            float dz = endPosM.Z - sz;

            float rayLen = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!float.IsFinite(rayLen) || rayLen < 1.0f)
                return 0f;

            float tMaxAllowed = 1.0f;
            if (excludeEndCellMeters > 0f && float.IsFinite(excludeEndCellMeters))
            {
                tMaxAllowed = Clamp01((rayLen - excludeEndCellMeters) / rayLen);
                if (tMaxAllowed <= 1e-5f)
                    return 0f;
            }

            float cx = cloudPosM.X;
            float cy = MathF.Max(0f, cloudPosM.Y);
            float cz = cloudPosM.Z;

            float ox = (sx - cx) / rH;
            float oy = (sy - cy) / rV;
            float oz = (sz - cz) / rH;

            float ux = dx / rH;
            float uy = dy / rV;
            float uz = dz / rH;

            float a = ux * ux + uy * uy + uz * uz;
            if (a <= 1e-12f || !float.IsFinite(a))
                return 0f;

            float b = ox * ux + oy * uy + oz * uz;
            float c = ox * ox + oy * oy + oz * oz - 1.0f;
            float disc = b * b - a * c;
            if (disc <= 0f || !float.IsFinite(disc))
                return 0f;

            float sqrtD = MathF.Sqrt(disc);
            float t0 = (-b - sqrtD) / a;
            float t1 = (-b + sqrtD) / a;
            if (t0 < 0f) t0 = 0f;
            if (t1 > tMaxAllowed) t1 = tMaxAllowed;

            // Clamp chord above sea surface (y >= 0).
            if (dy < -1e-5f)
            {
                float tSea = -sy / dy;
                if (t1 > tSea) t1 = tSea;
            }
            else if (dy > 1e-5f)
            {
                float tSea = -sy / dy;
                if (t0 < tSea) t0 = tSea;
            }

            float dt = t1 - t0;
            if (dt <= 0f || !float.IsFinite(dt))
                return 0f;

            return dt * rayLen;
        }

        public static float ComputeOneWayCloudAttenDb(
            float effectiveRcsSqm,
            float rH,
            float rV,
            float chordMeters,
            float bandWeight)
            => ComputeOneWayCloudAttenDb(effectiveRcsSqm, rH, rV, chordMeters, bandWeight, centerAltMeters: rV);

        public static float ComputeOneWayCloudAttenDb(
            float effectiveRcsSqm,
            float rH,
            float rV,
            float chordMeters,
            float bandWeight,
            float centerAltMeters)
        {
            if (!(effectiveRcsSqm > 0.01f) || !(chordMeters > 0f) || !(bandWeight > 0f))
                return 0f;
            float volume = ComputeSeaClampedEllipsoidVolume(rH, rV, centerAltMeters);
            if (volume <= 1f || !float.IsFinite(volume))
                return 0f;
            float density = effectiveRcsSqm / volume;
            float db = AttenuationCoeffPerM * density * chordMeters * bandWeight;
            return db > 0f && float.IsFinite(db) ? db : 0f;
        }

        public static float ComputeDopplerClutterFactor(
            RadarSignalClass signalClass,
            float relativeRadialSpeedKt)
        {
            float absDv = MathF.Abs(SanitizeFinite(relativeRadialSpeedKt));
            float floor;
            float clearKt;
            switch (signalClass)
            {
                case RadarSignalClass.NonCoherentPulse:
                    return 1.00f;
                case RadarSignalClass.Mti:
                    floor = 0.30f;
                    clearKt = 30.0f;
                    break;
                case RadarSignalClass.EarlyPulseDoppler:
                    floor = 0.12f;
                    clearKt = 25.0f;
                    break;
                case RadarSignalClass.ModernDigitalPd:
                    floor = 0.04f;
                    clearKt = 20.0f;
                    break;
                default:
                    return 1.00f;
            }

            if (absDv <= 5.0f)
                return 1.00f;
            if (absDv >= clearKt)
                return floor;

            // Smooth cosine roll-off representing ~12-18 kt turbulent dipole Doppler spread.
            float u = (absDv - 5.0f) / (clearKt - 5.0f);
            float blend = 0.5f * (1.0f + MathF.Cos(MathF.PI * u));
            return floor + (1.0f - floor) * blend;
        }

        public static float GetSidelobeLinearGain(in RadarProfile profile)
        {
            switch (profile.Antenna)
            {
                case RadarAntennaKind.Aesa:
                    return 0.00006310f; // -42 dB
                case RadarAntennaKind.Pesa:
                    return 0.00039811f; // -34 dB
                default:
                    break;
            }

            if (profile.SignalClass == RadarSignalClass.EarlyPulseDoppler
                || profile.SignalClass == RadarSignalClass.ModernDigitalPd)
                return 0.00398107f; // -24 dB

            return 0.01584893f; // -18 dB
        }

        public static float ConvertOneWayDbToLegRangeMult(float oneWayDb, float minMult = 0.15f)
        {
            float safeMin = float.IsFinite(minMult) ? Clamp(minMult, 0.01f, 1f) : 0.15f;
            if (!float.IsFinite(oneWayDb) || oneWayDb <= 0f)
                return 1f;
            float clampedDb = MathF.Min(oneWayDb, MaxOneWayAttenDb);
            float mult = MathF.Pow(10f, -clampedDb / 20f);
            return Clamp(mult, safeMin, 1f);
        }

        public static float ConvertOneWayDbToSymmetricRangeMult(float oneWayDb, float minMult = 0.40f)
        {
            float safeMin = float.IsFinite(minMult) ? Clamp(minMult, 0.01f, 1f) : 0.40f;
            if (!float.IsFinite(oneWayDb) || oneWayDb <= 0f)
                return 1f;
            float clampedDb = MathF.Min(oneWayDb, MaxOneWayAttenDb);
            float mult = MathF.Pow(10f, -clampedDb / 40f);
            return Clamp(mult, safeMin, 1f);
        }

        /// <summary>
        /// Evaluates one-way passive chaff path attenuation (dB) along startPosU -> endPosU.
        /// Doppler cannot reject path attenuation. Zero-GC flat-array scan.
        /// When excludeTargetCellMarginMeters &gt; 0, excludes clouds inside (cloud.HorizontalRadius + margin)
        /// of endPosU so terminal resolution-cell seduction is not double-counted.
        /// </summary>
        public static float EvaluateOneWayPathAttenuationDb(
            PassiveChaffCloudSnapshot[] clouds,
            int cloudCount,
            in Vec3 startPosU,
            in Vec3 endPosU,
            RfBand band,
            float excludeTargetCellMarginMeters = 0f)
        {
            if (clouds == null || cloudCount <= 0)
                return 0f;

            float bandWeight = GetBandWeight(band);
            if (!(bandWeight > 0f))
                return 0f;

            float mPerU = SpearUnits.MetersPerUnity;
            Vec3 sPosM = new Vec3(startPosU.X * mPerU, MathF.Max(0f, startPosU.Y * mPerU), startPosU.Z * mPerU);
            Vec3 ePosM = new Vec3(endPosU.X * mPerU, MathF.Max(0f, endPosU.Y * mPerU), endPosU.Z * mPerU);

            float totalDb = 0f;
            int count = cloudCount < clouds.Length ? cloudCount : clouds.Length;
            for (int i = 0; i < count; i++)
            {
                ref readonly PassiveChaffCloudSnapshot cloud = ref clouds[i];
                if (!cloud.IsEligible)
                    continue;

                Vec3 cPosM = new Vec3(cloud.PositionU.X * mPerU, MathF.Max(0f, cloud.PositionU.Y * mPerU), cloud.PositionU.Z * mPerU);
                float excludeDist = excludeTargetCellMarginMeters > 0f && float.IsFinite(excludeTargetCellMarginMeters)
                    ? cloud.HorizontalRadiusMeters + excludeTargetCellMarginMeters
                    : 0f;

                float chordM = ComputeRayEllipsoidChordMeters(
                    in sPosM, in ePosM, in cPosM, cloud.HorizontalRadiusMeters, cloud.VerticalHalfHeightMeters, excludeDist);
                if (chordM <= 0f)
                    continue;

                totalDb += ComputeOneWayCloudAttenDb(
                    cloud.EffectiveRcsSqm, cloud.HorizontalRadiusMeters, cloud.VerticalHalfHeightMeters, chordM, bandWeight, cPosM.Y);
                if (totalDb >= MaxOneWayAttenDb)
                    return MaxOneWayAttenDb;
            }

            return Clamp(totalDb, 0f, MaxOneWayAttenDb);
        }

        public static RadarChaffEval EvaluateMonostatic(
            in RadarProfile profile,
            PassiveChaffCloudSnapshot[] clouds,
            int cloudCount,
            in Vec3 sensorPosU,
            in Vec3 targetPosU,
            in Vec3 targetVelU,
            float beamWidthDeg,
            float targetRangeGateHalfMeters = 150f)
            => EvaluateMonostatic(
                in profile, clouds, cloudCount, in sensorPosU, default,
                in targetPosU, in targetVelU, beamWidthDeg, targetRangeGateHalfMeters);

        /// <summary>
        /// Evaluates monostatic passive chaff effects for a platform radar:
        /// (1) same-cell C/S masking (range-independent when cloud lies inside target cell),
        /// (2) near-field STC-tapered saturation &amp; sidelobe noise floor elevation,
        /// (3) Doppler rejection relative to own-ship &amp; live cloud drift velocity, and
        /// (4) exact 3D ray-ellipsoid two-way path attenuation (never Doppler-rejected).
        /// </summary>
        public static RadarChaffEval EvaluateMonostatic(
            in RadarProfile profile,
            PassiveChaffCloudSnapshot[] clouds,
            int cloudCount,
            in Vec3 sensorPosU,
            in Vec3 sensorVelU,
            in Vec3 targetPosU,
            in Vec3 targetVelU,
            float beamWidthDeg,
            float targetRangeGateHalfMeters = 150f)
        {
            if (clouds == null || cloudCount <= 0)
                return RadarChaffEval.Neutral;

            RfBand effBand = ResolveEffectiveBand(in profile);
            float bandWeight = GetBandWeight(effBand);
            if (!(bandWeight > 0f))
                return RadarChaffEval.Neutral;

            float mPerU = SpearUnits.MetersPerUnity;
            Vec3 sPosM = new Vec3(SanitizeFinite(sensorPosU.X) * mPerU, MathF.Max(0f, SanitizeFinite(sensorPosU.Y) * mPerU), SanitizeFinite(sensorPosU.Z) * mPerU);
            Vec3 tPosM = new Vec3(SanitizeFinite(targetPosU.X) * mPerU, MathF.Max(0f, SanitizeFinite(targetPosU.Y) * mPerU), SanitizeFinite(targetPosU.Z) * mPerU);

            float tDx = tPosM.X - sPosM.X;
            float tDy = tPosM.Y - sPosM.Y;
            float tDz = tPosM.Z - sPosM.Z;
            float rTargetM = MathF.Sqrt(tDx * tDx + tDy * tDy + tDz * tDz);
            if (!float.IsFinite(rTargetM) || rTargetM < 1.0f)
                return RadarChaffEval.Neutral;

            float tHorizM = MathF.Sqrt(tDx * tDx + tDz * tDz);
            float tDipRad = tHorizM * TwoRearthInv;
            float tElevDeg = tHorizM > 0.1f
                ? (MathF.Atan2(tDy, tHorizM) - tDipRad) * RadToDeg
                : (tDy >= 0f ? 90f : -90f);
            float tDirHx = tHorizM > 0.1f ? tDx / tHorizM : 0f;
            float tDirHz = tHorizM > 0.1f ? tDz / tHorizM : 0f;

            float tLosX = tDx / rTargetM;
            float tLosY = tDy / rTargetM;
            float tLosZ = tDz / rTargetM;

            float clampedBw = float.IsFinite(beamWidthDeg) && beamWidthDeg > 0.1f ? Clamp(beamWidthDeg, 0.5f, 90f) : 2.0f;
            float halfBwDeg = clampedBw * 0.5f;
            float sidelobeGain = GetSidelobeLinearGain(in profile);
            float safeGateM = MathF.Max(25f, SanitizeFinite(targetRangeGateHalfMeters));

            // 2D fan-beam search radars have no elevation resolution inside their vertical fan;
            // only 3D/phased-array/targeting radars resolve cloud elevation angle for backscatter clutter.
            bool isFanBeam2D = !profile.Is3D
                && profile.Antenna != RadarAntennaKind.Pesa
                && profile.Antenna != RadarAntennaKind.Aesa;
            float fanMaxElevDeg = profile.MaxElevationDeg > 5f ? profile.MaxElevationDeg : 45f;

            float sVxMps = SanitizeFinite(sensorVelU.X) * mPerU;
            float sVyMps = SanitizeFinite(sensorVelU.Y) * mPerU;
            float sVzMps = SanitizeFinite(sensorVelU.Z) * mPerU;
            float tRelVxMps = SanitizeFinite(targetVelU.X) * mPerU - sVxMps;
            float tRelVyMps = SanitizeFinite(targetVelU.Y) * mPerU - sVyMps;
            float tRelVzMps = SanitizeFinite(targetVelU.Z) * mPerU - sVzMps;
            float vrTargetMps = tRelVxMps * tLosX + tRelVyMps * tLosY + tRelVzMps * tLosZ;

            float totalCn = 0f;
            float totalTwoWayDb = 0f;
            int intersectingCount = 0;

            int count = cloudCount < clouds.Length ? cloudCount : clouds.Length;
            for (int i = 0; i < count; i++)
            {
                ref readonly PassiveChaffCloudSnapshot cloud = ref clouds[i];
                if (!cloud.IsEligible)
                    continue;

                Vec3 cPosM = new Vec3(cloud.PositionU.X * mPerU, MathF.Max(0f, cloud.PositionU.Y * mPerU), cloud.PositionU.Z * mPerU);
                float cDx = cPosM.X - sPosM.X;
                float cDy = cPosM.Y - sPosM.Y;
                float cDz = cPosM.Z - sPosM.Z;
                float rCloudM = MathF.Sqrt(cDx * cDx + cDy * cDy + cDz * cDz);
                if (!float.IsFinite(rCloudM))
                    continue;

                // (1) Two-way path attenuation along actual 3D ray-ellipsoid intersection.
                if (totalTwoWayDb < MaxTwoWayAttenDb)
                {
                    float chordM = ComputeRayEllipsoidChordMeters(
                        in sPosM, in tPosM, in cPosM, cloud.HorizontalRadiusMeters, cloud.VerticalHalfHeightMeters);
                    if (chordM > 0f)
                    {
                        intersectingCount++;
                        totalTwoWayDb += 2.0f * ComputeOneWayCloudAttenDb(
                            cloud.EffectiveRcsSqm, cloud.HorizontalRadiusMeters, cloud.VerticalHalfHeightMeters, chordM, bandWeight, cPosM.Y);
                        if (totalTwoWayDb > MaxTwoWayAttenDb)
                            totalTwoWayDb = MaxTwoWayAttenDb;
                    }
                }

                // (2) Backscatter clutter & near-field saturation:
                // Skip degenerate clouds centered on top of the radar (< 1 m) to avoid false 360° blinding.
                if (rCloudM < 1.0f || totalCn >= MaxLinearCnRatio)
                    continue;

                // Applies only when the cloud is at or in front of the target (within range gate).
                if (rTargetM < rCloudM - safeGateM)
                    continue;

                bool inAzCone;
                bool inElCone;
                if (ComputeCloudElevationBoundsDeg(in sPosM, in cPosM, cloud.VerticalHalfHeightMeters,
                    out float botElDeg, out float topElDeg, out float cHorizM))
                {
                    float sinArg = Clamp(cloud.HorizontalRadiusMeters / cHorizM, 0f, 1f);
                    float cloudAzHalfDeg = MathF.Asin(sinArg) * RadToDeg;

                    if (tHorizM > 0.1f)
                    {
                        float cDirHx = cDx / cHorizM;
                        float cDirHz = cDz / cHorizM;
                        float dotH = Clamp(tDirHx * cDirHx + tDirHz * cDirHz, -1f, 1f);
                        float azErrDeg = MathF.Acos(dotH) * RadToDeg;
                        inAzCone = azErrDeg <= (halfBwDeg + cloudAzHalfDeg);
                    }
                    else
                    {
                        // Overhead target: only clouds enveloping the zenith column lie in the beam.
                        inAzCone = cHorizM <= cloud.HorizontalRadiusMeters;
                    }

                    inElCone = isFanBeam2D
                        ? (botElDeg <= fanMaxElevDeg && topElDeg >= -10f)
                        : (tElevDeg >= (botElDeg - halfBwDeg) && tElevDeg <= (topElDeg + halfBwDeg));
                }
                else
                {
                    // Cloud directly above/below radar mast: only targets looking near vertical enter mainbeam.
                    inAzCone = tHorizM <= cloud.HorizontalRadiusMeters;
                    inElCone = MathF.Abs(tElevDeg) >= (90f - MathF.Max(15f, halfBwDeg));
                }

                float angularGain = (inAzCone && inElCone) ? 1.0f : sidelobeGain;

                // True monostatic Doppler separation relative to own-ship velocity and live cloud drift.
                float cLosX = cDx / rCloudM;
                float cLosY = cDy / rCloudM;
                float cLosZ = cDz / rCloudM;
                float cRelVxMps = SanitizeFinite(cloud.VelocityU.X) * mPerU - sVxMps;
                float cRelVyMps = SanitizeFinite(cloud.VelocityU.Y) * mPerU - sVyMps;
                float cRelVzMps = SanitizeFinite(cloud.VelocityU.Z) * mPerU - sVzMps;
                float vrCloudMps = cRelVxMps * cLosX + cRelVyMps * cLosY + cRelVzMps * cLosZ;
                float relVrKt = (vrTargetMps - vrCloudMps) * SpearUnits.KnotsPerMps;
                float dopplerFactor = ComputeDopplerClutterFactor(profile.SignalClass, relVrKt);

                // Combine near-field STC-compressed C/N saturation (cubic rolloff so low-band standoff radars
                // at >= 1 km see minimal off-band bleed while own-ship 100-250 m remains strongly saturated)
                // with range-independent same-cell C/S masking.
                float invEffRange = 1.0f / (rCloudM + StcKneeMeters);
                float stcWeight = StcKneeMeters * invEffRange;
                float nearFieldCn = NearFieldCnScale * stcWeight * stcWeight * stcWeight;

                float rangeSepM = MathF.Abs(rTargetM - rCloudM);
                float sameCellWindowM = safeGateM + cloud.HorizontalRadiusMeters;
                float sameCellCs = (inAzCone && inElCone && rangeSepM <= sameCellWindowM)
                    ? SameCellCsScale * (1.0f - rangeSepM / MathF.Max(1f, sameCellWindowM))
                    : 0f;

                float cnContrib = (nearFieldCn + sameCellCs) * cloud.EffectiveRcsSqm * bandWeight * angularGain * dopplerFactor;
                if (cnContrib > 0f && float.IsFinite(cnContrib))
                {
                    totalCn += cnContrib;
                    if (totalCn > MaxLinearCnRatio)
                        totalCn = MaxLinearCnRatio;
                }
            }

            totalCn = Clamp(totalCn, 0f, MaxLinearCnRatio);
            totalTwoWayDb = Clamp(totalTwoWayDb, 0f, MaxTwoWayAttenDb);

            float clutterMult = totalCn > 0f ? MathF.Pow(1.0f + totalCn, -0.25f) : 1.0f;
            float attenMult = totalTwoWayDb > 0f ? MathF.Pow(10f, -totalTwoWayDb / 40f) : 1.0f;
            clutterMult = Clamp(clutterMult, 0.10f, 1.0f);
            attenMult = Clamp(attenMult, 0.10f, 1.0f);
            bool degraded = (clutterMult * attenMult) < 0.98f;

            return new RadarChaffEval(totalCn, clutterMult, totalTwoWayDb, attenMult, degraded, intersectingCount);
        }

        private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
