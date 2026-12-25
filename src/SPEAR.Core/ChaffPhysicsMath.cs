using System;

namespace SPEAR.Core
{
    public enum RfCountermeasureKind
    {
        Unknown = 0,
        NonRf = 1,
        PassiveAirChaff = 2,
        PassiveShipChaff = 3,
        ActiveRfRepeater = 4
    }

    public enum ChaffCompetitionOutcome
    {
        Target = 0,
        CentroidPull = 1,
        Countermeasure = 2
    }

    /// <summary>Physical bloom, motion, and RCS characteristics of a countermeasure round.</summary>
    public readonly struct RfCountermeasureProfile
    {
        public readonly RfCountermeasureKind Kind;
        public readonly float PeakRcsSqm;
        public readonly float BloomSec;
        public readonly float SustainSec;
        public readonly float DecaySec;
        public readonly float DragCoeffPerSec;
        public readonly float SinkSpeedMps;
        public readonly float LaunchOffsetMeters;
        public readonly float RepeaterRcsMult;
        public readonly float RepeaterMaxRcsSqm;
        public readonly float DopplerMatchFactor;
        public readonly SeekerDataProvenance Provenance;

        public RfCountermeasureProfile(
            RfCountermeasureKind kind,
            float peakRcsSqm,
            float bloomSec,
            float sustainSec,
            float decaySec,
            float dragCoeffPerSec,
            float sinkSpeedMps,
            float launchOffsetMeters,
            float repeaterRcsMult,
            float repeaterMaxRcsSqm,
            float dopplerMatchFactor,
            SeekerDataProvenance provenance = SeekerDataProvenance.Fallback)
        {
            Kind = kind;
            PeakRcsSqm = peakRcsSqm;
            BloomSec = bloomSec;
            SustainSec = sustainSec;
            DecaySec = decaySec;
            DragCoeffPerSec = dragCoeffPerSec;
            SinkSpeedMps = sinkSpeedMps;
            LaunchOffsetMeters = launchOffsetMeters;
            RepeaterRcsMult = repeaterRcsMult;
            RepeaterMaxRcsSqm = repeaterMaxRcsSqm;
            DopplerMatchFactor = dopplerMatchFactor;
            Provenance = provenance;
        }

        public bool IsActiveRepeater => Kind == RfCountermeasureKind.ActiveRfRepeater;
        public bool EmitsRf => Kind == RfCountermeasureKind.ActiveRfRepeater;
        public bool HasRfReturn => Kind != RfCountermeasureKind.NonRf && Kind != RfCountermeasureKind.Unknown && PeakRcsSqm > 0f;
    }

    /// <summary>Mutable physical kinematics state for one active chaff or RF decoy cloud (zero-GC value struct).</summary>
    public struct ChaffCloudPhysicsState
    {
        public double LaunchTime;
        public double LastUpdateTime;
        public Vec3 PositionU;
        public Vec3 VelocityU;
        public Vec3 LauncherVelAtLaunchU;
        public Vec3 OffBeamDirU;
        public float LauncherRefRcsSqm;
        public float MaxLifetimeSec;
        public float OffsetProgressMeters;
        public int LauncherUid;
        public bool IsAirborne;
        public RfCountermeasureProfile Profile;

        public void Initialize(
            double launchTime,
            in Vec3 spawnPosU,
            in Vec3 launcherVelU,
            in Vec3 offBeamDirU,
            float launcherRefRcsSqm,
            float maxLifetimeSec,
            int launcherUid,
            bool isAirborne,
            in RfCountermeasureProfile profile)
        {
            LaunchTime = launchTime;
            LastUpdateTime = launchTime;
            PositionU = spawnPosU;
            VelocityU = isAirborne ? launcherVelU : new Vec3(0f, 0f, 0f);
            LauncherVelAtLaunchU = launcherVelU;
            OffBeamDirU = NormalizeHorizontalOrDefault(in offBeamDirU);
            LauncherRefRcsSqm = Math.Max(0f, launcherRefRcsSqm);
            MaxLifetimeSec = maxLifetimeSec > 0.5f ? maxLifetimeSec : 60f;
            OffsetProgressMeters = 0f;
            LauncherUid = launcherUid;
            IsAirborne = isAirborne;
            Profile = profile;
        }

        public void ApplyRelocation(in Vec3 deltaPosU)
        {
            PositionU = new Vec3(PositionU.X + deltaPosU.X, PositionU.Y + deltaPosU.Y, PositionU.Z + deltaPosU.Z);
        }

        private static Vec3 NormalizeHorizontalOrDefault(in Vec3 v)
        {
            float lenSq = v.X * v.X + v.Z * v.Z;
            if (lenSq > 1e-6f && !float.IsNaN(lenSq) && !float.IsInfinity(lenSq))
            {
                float inv = 1f / MathF.Sqrt(lenSq);
                return new Vec3(v.X * inv, 0f, v.Z * inv);
            }
            return new Vec3(1f, 0f, 0f);
        }
    }

    /// <summary>Physical range/angle/Doppler resolution and discrimination gates for an RF seeker generation.</summary>
    public readonly struct RfSeekerChaffGate
    {
        public readonly float RangeGateHalfMeters;
        public readonly float AngleCellHalfDeg;
        public readonly float DopplerSepThresholdKt;
        public readonly float PassiveChaffDopplerAtten;
        public readonly float LeadingEdgeRejection;
        public readonly float RepeaterRejection;
        public readonly float DefaultAntiChaffBaseline;

        public RfSeekerChaffGate(
            float rangeGateHalfMeters,
            float angleCellHalfDeg,
            float dopplerSepThresholdKt,
            float passiveChaffDopplerAtten,
            float leadingEdgeRejection,
            float repeaterRejection,
            float defaultAntiChaffBaseline)
        {
            RangeGateHalfMeters = rangeGateHalfMeters;
            AngleCellHalfDeg = angleCellHalfDeg;
            DopplerSepThresholdKt = dopplerSepThresholdKt;
            PassiveChaffDopplerAtten = passiveChaffDopplerAtten;
            LeadingEdgeRejection = leadingEdgeRejection;
            RepeaterRejection = repeaterRejection;
            DefaultAntiChaffBaseline = defaultAntiChaffBaseline;
        }
    }

    /// <summary>One candidate chaff/decoy cloud passed into zero-GC resolution-cell competition.</summary>
    public readonly struct ChaffCandidate
    {
        public readonly int CloudUid;
        public readonly Vec3 PositionU;
        public readonly Vec3 VelocityU;
        public readonly float EffectiveRcsSqm;
        public readonly float DopplerMatchFactor;
        public readonly bool IsActiveRepeater;

        public ChaffCandidate(
            int cloudUid,
            in Vec3 positionU,
            in Vec3 velocityU,
            float effectiveRcsSqm,
            float dopplerMatchFactor,
            bool isActiveRepeater)
        {
            CloudUid = cloudUid;
            PositionU = positionU;
            VelocityU = velocityU;
            EffectiveRcsSqm = effectiveRcsSqm;
            DopplerMatchFactor = dopplerMatchFactor;
            IsActiveRepeater = isActiveRepeater;
        }
    }

    /// <summary>Deterministic result of zero-dice physical RF seeker cell competition.</summary>
    public readonly struct ChaffCompetitionResult
    {
        public readonly ChaffCompetitionOutcome Outcome;
        public readonly int BestCandidateIndex;
        public readonly int BestCloudUid;
        public readonly float TargetEffectiveReturn;
        public readonly float BestCloudEffectiveReturn;
        public readonly float CentroidWeight01;
        public readonly bool EwAssisted;
        public readonly bool IsActiveRepeater;

        public ChaffCompetitionResult(
            ChaffCompetitionOutcome outcome,
            int bestCandidateIndex,
            int bestCloudUid,
            float targetEffectiveReturn,
            float bestCloudEffectiveReturn,
            float centroidWeight01,
            bool ewAssisted,
            bool isActiveRepeater)
        {
            Outcome = outcome;
            BestCandidateIndex = bestCandidateIndex;
            BestCloudUid = bestCloudUid;
            TargetEffectiveReturn = targetEffectiveReturn;
            BestCloudEffectiveReturn = bestCloudEffectiveReturn;
            CentroidWeight01 = centroidWeight01;
            EwAssisted = ewAssisted;
            IsActiveRepeater = isActiveRepeater;
        }
    }

    /// <summary>
    /// Pure, deterministic, zero-GC physical chaff and active RF decoy competition math.
    /// Zero random rolls, zero artificial lockout timers, and symmetrical Player/AI evaluation.
    /// </summary>
    public static class ChaffPhysicsMath
    {
        private const float RadToDeg = 57.2957795f;
        private const float MinRangeUnity = 0.05f;
        private const float HoverWalkOffKnots = 5.0f;
        private const float ShipHoverAltitudeMeters = 20.0f;
        public const float PassiveShipChaffCoreRcsSqm = 3800f;

        /// <summary>
        /// Effective passive ship chaff RCS seen inside a missile seeker's tracking resolution cell.
        /// Keeps RfCountermeasureCatalog peak RCS values and RadarChaffMath clutter untouched:
        /// vanilla all_ship_chaff (3,800 m^2) and early chaff (2,200 m^2) pass through unchanged,
        /// while larger multi-spectral/high-peak passive clouds (5,500-7,500 m^2) scale sublinearly
        /// with seeker generation because dipoles disperse over a wider volume than a narrow tracking gate.
        /// Active RF repeaters (Nulka/Sealem) bypass this helper as coherent point sources.
        /// </summary>
        public static float ComputeEffectivePassiveShipChaffCellRcsSqm(float cloudRcsSqm, RfSeekerGeneration generation)
        {
            if (!float.IsFinite(cloudRcsSqm) || cloudRcsSqm <= 0f)
                return 0f;
            if (cloudRcsSqm <= PassiveShipChaffCoreRcsSqm)
                return cloudRcsSqm;

            float exponent = generation switch
            {
                RfSeekerGeneration.ConicalScan => 0.85f,
                RfSeekerGeneration.EarlyMonopulsePd => 0.55f,
                RfSeekerGeneration.AesaDigital => 0.25f,
                _ => 0.30f // ModernMonopulsePd and default
            };

            return PassiveShipChaffCoreRcsSqm * MathF.Pow(cloudRcsSqm / PassiveShipChaffCoreRcsSqm, exponent);
        }

        /// <summary>
        /// Maps Sea Power's compressed logarithmic vessel RCSValues (Meager=50, Medium=100,
        /// SemiLarge=1000, Large=10000, VeryLarge=100000) to realistic physical X-band m^2
        /// so passive ship chaff and Nulka compete on the same physical scale across all ship classes.
        /// Keeps RadarChaffMath clutter calibration untouched.
        /// </summary>
        public static float MapSeaPowerVesselRcsToPhysicalSqm(float baseMaxRcsSqm, float liveRcsSqm)
        {
            float safeBase = float.IsFinite(baseMaxRcsSqm) && baseMaxRcsSqm > 0.001f ? baseMaxRcsSqm : 100f;
            float safeLive = float.IsFinite(liveRcsSqm) && liveRcsSqm > 0.001f ? liveRcsSqm : safeBase;
            float aspectRatio = Math.Clamp(safeLive / safeBase, 0.08f, 4.0f);
            float physBroadside = safeBase < 50f
                ? 2785f * (safeBase / 50f)
                : 3600f * MathF.Pow(safeBase / 100f, 0.37f);
            // Compress bow-on ratio (^0.42) on physical scale so conventional hulls drop ~0.53x (-2.8 dB) bow-on
            // rather than an unrealistic 0.14-0.22x, while damage/fire growth (>1.0) applies directly.
            float physAspect = aspectRatio < 1f ? MathF.Pow(aspectRatio, 0.42f) : aspectRatio;
            return Math.Max(1f, physBroadside * physAspect);
        }

        public static RfSeekerChaffGate GetGateForProfile(in RfSeekerProfile profile)
        {
            switch (profile.Generation)
            {
                case RfSeekerGeneration.ConicalScan:
                    return new RfSeekerChaffGate(
                        rangeGateHalfMeters: 220f,
                        angleCellHalfDeg: 5.0f,
                        dopplerSepThresholdKt: 120f,
                        passiveChaffDopplerAtten: 0.85f,
                        leadingEdgeRejection: 0.95f,
                        repeaterRejection: 1.00f,
                        defaultAntiChaffBaseline: 0.10f);

                case RfSeekerGeneration.EarlyMonopulsePd:
                    return new RfSeekerChaffGate(
                        rangeGateHalfMeters: 120f,
                        angleCellHalfDeg: 3.0f,
                        dopplerSepThresholdKt: 45f,
                        passiveChaffDopplerAtten: 0.04f,
                        leadingEdgeRejection: 0.46f,
                        repeaterRejection: 0.95f,
                        defaultAntiChaffBaseline: 0.25f);

                case RfSeekerGeneration.AesaDigital:
                    return new RfSeekerChaffGate(
                        rangeGateHalfMeters: 35f,
                        angleCellHalfDeg: 1.2f,
                        dopplerSepThresholdKt: 22f,
                        passiveChaffDopplerAtten: 0.008f,
                        leadingEdgeRejection: 0.18f,
                        repeaterRejection: 0.62f,
                        defaultAntiChaffBaseline: 0.65f);

                case RfSeekerGeneration.ModernMonopulsePd:
                default:
                    return new RfSeekerChaffGate(
                        rangeGateHalfMeters: 65f,
                        angleCellHalfDeg: 1.8f,
                        dopplerSepThresholdKt: 30f,
                        passiveChaffDopplerAtten: 0.02f,
                        leadingEdgeRejection: 0.36f,
                        repeaterRejection: 0.80f,
                        defaultAntiChaffBaseline: 0.45f);
            }
        }

        /// <summary>Smooth bloom -> sustain -> decay RCS envelope in [0, 1].</summary>
        public static float EvaluateBloomEnvelope(
            float ageSec,
            in RfCountermeasureProfile profile,
            float maxLifetimeSec)
        {
            if (!profile.HasRfReturn || float.IsNaN(ageSec) || float.IsInfinity(ageSec))
                return 0f;
            if (ageSec < 0f)
                return 0f;
            if (maxLifetimeSec > 0f && ageSec > maxLifetimeSec)
                return 0f;

            float bloom = profile.BloomSec > 0.05f ? profile.BloomSec : 0.05f;
            if (ageSec < bloom)
            {
                float u = ageSec / bloom;
                // Smooth ease-out bloom from 0.08 burst core to full cloud.
                return 0.08f + 0.92f * (1f - (1f - u) * (1f - u));
            }

            float sustainEnd = bloom + Math.Max(0f, profile.SustainSec);
            if (ageSec <= sustainEnd)
                return 1.0f;

            float decay = profile.DecaySec > 1f ? profile.DecaySec : Math.Max(1f, maxLifetimeSec - sustainEnd);
            float t = (ageSec - sustainEnd) / decay;
            if (t >= 1f)
                return profile.IsActiveRepeater ? 0.0f : 0.02f;

            // Smooth cosine dispersion toward residual wispy floor (or rocket burnout for active repeaters).
            float floor = profile.IsActiveRepeater ? 0.0f : 0.02f;
            float fade = 0.5f * (1f + MathF.Cos(MathF.PI * t));
            return floor + (1f - floor) * fade;
        }

        /// <summary>Effective physical RCS (m^2) of a chaff or active RF repeater cloud at its current age.</summary>
        public static float ComputeEffectiveCloudRcsSqm(in ChaffCloudPhysicsState state, float ageSec)
        {
            float env = EvaluateBloomEnvelope(ageSec, in state.Profile, state.MaxLifetimeSec);
            if (env <= 0f)
                return 0f;

            if (state.Profile.IsActiveRepeater)
            {
                float basePeak = state.Profile.PeakRcsSqm;
                float matched = state.LauncherRefRcsSqm * state.Profile.RepeaterRcsMult;
                float targetRcs = Math.Max(basePeak, matched);
                if (state.Profile.RepeaterMaxRcsSqm > 0f && targetRcs > state.Profile.RepeaterMaxRcsSqm)
                    targetRcs = state.Profile.RepeaterMaxRcsSqm;
                return targetRcs * env;
            }

            return state.Profile.PeakRcsSqm * env;
        }

        /// <summary>
        /// Advances physical world-space position and velocity of one active cloud for dtSec.
        /// Passive air chaff drags from jet speed into wind + sink; ship chaff blooms off-hull and drifts;
        /// active RF repeaters (Nulka/Sealem) hover off-beam matching ship forward Doppler + lateral walk-off.
        /// </summary>
        public static void StepCloudKinematics(
            ref ChaffCloudPhysicsState state,
            float dtSec,
            in Vec3 windVelU,
            float seaSurfaceY = 0f)
        {
            if (dtSec <= 0f || float.IsNaN(dtSec) || float.IsInfinity(dtSec))
                return;

            dtSec = Math.Min(dtSec, 0.5f);
            RfCountermeasureProfile p = state.Profile;

            if (p.Kind == RfCountermeasureKind.NonRf || p.Kind == RfCountermeasureKind.Unknown)
                return;

            if (p.Kind == RfCountermeasureKind.PassiveAirChaff)
            {
                float drag = p.DragCoeffPerSec > 0.05f ? p.DragCoeffPerSec : 1.8f;
                float decay = MathF.Exp(-drag * dtSec);
                float vx = windVelU.X + (state.VelocityU.X - windVelU.X) * decay;
                float vz = windVelU.Z + (state.VelocityU.Z - windVelU.Z) * decay;
                float targetVy = -p.SinkSpeedMps * SpearUnits.UnityPerMeter;
                float vy = targetVy + (state.VelocityU.Y - targetVy) * decay;

                state.VelocityU = new Vec3(vx, vy, vz);
                float nextY = Math.Max(seaSurfaceY + 0.05f, state.PositionU.Y + vy * dtSec);
                state.PositionU = new Vec3(
                    state.PositionU.X + vx * dtSec,
                    nextY,
                    state.PositionU.Z + vz * dtSec);
                return;
            }

            if (p.Kind == RfCountermeasureKind.ActiveRfRepeater)
            {
                // Initial off-beam rocket launch displacement over ~2 s, then hovering forward-matched walk-off.
                float offsetStepM = 0f;
                if (state.OffsetProgressMeters < p.LaunchOffsetMeters && p.LaunchOffsetMeters > 0.1f)
                {
                    float launchRateMps = p.LaunchOffsetMeters / 2.0f;
                    offsetStepM = Math.Min(p.LaunchOffsetMeters - state.OffsetProgressMeters, launchRateMps * dtSec);
                    state.OffsetProgressMeters += offsetStepM;
                }

                float walkSpeedU = HoverWalkOffKnots * SpearUnits.UnityPerSecPerKnot;
                float vx = state.LauncherVelAtLaunchU.X * 0.90f + state.OffBeamDirU.X * walkSpeedU;
                float vz = state.LauncherVelAtLaunchU.Z * 0.90f + state.OffBeamDirU.Z * walkSpeedU;

                float desiredHoverY = seaSurfaceY + ShipHoverAltitudeMeters * SpearUnits.UnityPerMeter;
                float dy = desiredHoverY - state.PositionU.Y;
                float vy = Math.Clamp(dy * 1.5f, -0.35f, 0.35f);

                float stepU = offsetStepM * SpearUnits.UnityPerMeter;
                state.VelocityU = new Vec3(vx, vy, vz);
                state.PositionU = new Vec3(
                    state.PositionU.X + vx * dtSec + state.OffBeamDirU.X * stepU,
                    Math.Max(seaSurfaceY + 0.10f, state.PositionU.Y + vy * dtSec),
                    state.PositionU.Z + vz * dtSec + state.OffBeamDirU.Z * stepU);
                return;
            }

            // PassiveShipChaff: quick mortar/rocket bloom off-hull (~1.5 s), then wind drift + gentle sink.
            float shipOffsetM = 0f;
            if (state.OffsetProgressMeters < p.LaunchOffsetMeters && p.LaunchOffsetMeters > 0.1f)
            {
                float deployRateMps = p.LaunchOffsetMeters / 1.5f;
                shipOffsetM = Math.Min(p.LaunchOffsetMeters - state.OffsetProgressMeters, deployRateMps * dtSec);
                state.OffsetProgressMeters += shipOffsetM;
            }

            float sinkVy = -p.SinkSpeedMps * SpearUnits.UnityPerMeter;
            float shipStepU = shipOffsetM * SpearUnits.UnityPerMeter;
            state.VelocityU = new Vec3(windVelU.X, sinkVy, windVelU.Z);
            state.PositionU = new Vec3(
                state.PositionU.X + windVelU.X * dtSec + state.OffBeamDirU.X * shipStepU,
                Math.Max(seaSurfaceY + 0.08f, state.PositionU.Y + sinkVy * dtSec),
                state.PositionU.Z + windVelU.Z * dtSec + state.OffBeamDirU.Z * shipStepU);
        }

        /// <summary>
        /// Computes how strongly a seeker's Doppler velocity filter passes a chaff/decoy cloud relative to the target.
        /// Fast closing fighters separate strongly from wind-drifting chaff on PD/AESA seekers;
        /// slow ships, notching fighters, active RF repeaters, and RGPO/VGPO deception pull collapse that separation.
        /// </summary>
        public static float ComputeDopplerSeparationFactor(
            in RfSeekerChaffGate gate,
            in RfSeekerProfile seeker,
            in Vec3 seekerPosU,
            Vec3? illumPosU,
            in Vec3 seekerVelU,
            in Vec3 targetPosU,
            in Vec3 targetVelU,
            in Vec3 cloudPosU,
            in Vec3 cloudVelU,
            bool isActiveRepeater,
            float repeaterDopplerMatch,
            float ewDeceptionPull)
        {
            if (!seeker.HasDoppler)
                return 0.95f;

            float vRadTargetKt = ComputeRadialVelocityKt(in seekerPosU, illumPosU, in seekerVelU, in targetPosU, in targetVelU);
            float vRadCloudKt = ComputeRadialVelocityKt(in seekerPosU, illumPosU, in seekerVelU, in cloudPosU, in cloudVelU);
            float deltaKt = MathF.Abs(vRadTargetKt - vRadCloudKt);

            if (isActiveRepeater)
            {
                // Active RF repeaters coherently track & replay target-like Doppler shifts.
                float match = Math.Clamp(repeaterDopplerMatch, 0f, 0.98f);
                deltaKt *= (1f - match);
            }

            // RGPO/VGPO walks the seeker's velocity gate away from the real target toward the decoy/chaff cell.
            float pull = Math.Clamp(ewDeceptionPull, 0f, 1f);
            float effectiveThreshold = gate.DopplerSepThresholdKt * (1f + 1.25f * pull);
            float lowKnee = effectiveThreshold * 0.35f;

            if (deltaKt <= lowKnee)
                return 1.0f;

            float attenFloor = isActiveRepeater
                ? Math.Max(gate.PassiveChaffDopplerAtten, 0.65f)
                : gate.PassiveChaffDopplerAtten;
            // Deception pull partially lifts the Doppler floor as the velocity gate is walked off-target.
            attenFloor = attenFloor + (1f - attenFloor) * (0.65f * pull);

            if (deltaKt >= effectiveThreshold)
                return attenFloor;

            float u = (deltaKt - lowKnee) / Math.Max(1f, effectiveThreshold - lowKnee);
            // Smoothstep transition.
            float s = u * u * (3f - 2f * u);
            return 1f - (1f - attenFloor) * s;
        }

        /// <summary>
        /// Zero-dice deterministic competition between the tracked target and all active chaff/decoy clouds
        /// inside the seeker cone. Zero heap allocations.
        /// </summary>
        public static ChaffCompetitionResult EvaluateCellCompetition(
            in RfSeekerProfile seeker,
            in Vec3 seekerPosU,
            Vec3? illumPosU,
            in Vec3 seekerVelU,
            in Vec3 targetPosU,
            in Vec3 targetVelU,
            float targetRcsSqm,
            bool isTargetAirborne,
            ReadOnlySpan<ChaffCandidate> candidates,
            float ewDeceptionPull,
            float ewNoiseDegradation,
            bool inPassiveHoj,
            int missileUid = 0)
        {
            float safeTargetRcs = Math.Max(0.001f, targetRcsSqm);
            float pull = Math.Clamp(ewDeceptionPull, 0f, 1f);
            float noise = Math.Clamp(ewNoiseDegradation, 0f, 1f);
            float rejScale = seeker.ChaffRejectionScale > 0.05f ? seeker.ChaffRejectionScale : 1.0f;

            Vec3 toTarget = new Vec3(
                targetPosU.X - seekerPosU.X,
                targetPosU.Y - seekerPosU.Y,
                targetPosU.Z - seekerPosU.Z);
            float targetRangeU = Math.Max(MinRangeUnity, MathF.Sqrt(toTarget.X * toTarget.X + toTarget.Y * toTarget.Y + toTarget.Z * toTarget.Z));
            float invTargetR4 = 1f / (targetRangeU * targetRangeU * targetRangeU * targetRangeU);

            // Noise degrades target SNR; RGPO/VGPO walks the tracking gate off the target skin echo.
            float targetSnrFactor = Math.Max(0.50f, (1f - 0.20f * noise) * (1f - 0.20f * pull));
            float targetReturn = safeTargetRcs * targetSnrFactor * invTargetR4;

            if (candidates.Length == 0)
                return new ChaffCompetitionResult(ChaffCompetitionOutcome.Target, -1, 0, targetReturn, 0f, 0f, false, false);

            RfSeekerChaffGate gate = GetGateForProfile(in seeker);
            bool ewActive = pull > 0.10f || noise > 0.15f;

            int bestIdx = -1;
            int bestUid = 0;
            float bestReturn = 0f;
            bool bestIsRepeater = false;
            float bestAngleDeg = 180f;
            float bestRangeDeltaM = float.MaxValue;

            for (int i = 0; i < candidates.Length; i++)
            {
                ref readonly ChaffCandidate c = ref candidates[i];
                if (c.EffectiveRcsSqm <= 0f)
                    continue;

                // Honest HOJ: passive non-emitting chaff cannot seduce a missile homing passively on jammer emissions.
                if (inPassiveHoj && !c.IsActiveRepeater)
                    continue;

                Vec3 toCloud = new Vec3(
                    c.PositionU.X - seekerPosU.X,
                    c.PositionU.Y - seekerPosU.Y,
                    c.PositionU.Z - seekerPosU.Z);
                float cloudRangeU = Math.Max(MinRangeUnity, MathF.Sqrt(toCloud.X * toCloud.X + toCloud.Y * toCloud.Y + toCloud.Z * toCloud.Z));
                float invCloudR4 = 1f / (cloudRangeU * cloudRangeU * cloudRangeU * cloudRangeU);

                float dopplerFactor = ComputeDopplerSeparationFactor(
                    in gate, in seeker, in seekerPosU, illumPosU, in seekerVelU,
                    in targetPosU, in targetVelU, in c.PositionU, in c.VelocityU,
                    c.IsActiveRepeater, c.DopplerMatchFactor, pull);

                // Leading-edge / HRR range-profile / glint rejection on passive chaff vs coherent repeater return.
                bool cloudBehindTarget = cloudRangeU > targetRangeU + (15f * SpearUnits.UnityPerMeter);
                float discriminationFactor;
                if (c.IsActiveRepeater)
                {
                    discriminationFactor = gate.RepeaterRejection;
                }
                else if (!isTargetAirborne && cloudBehindTarget)
                {
                    // Ship chaff trailing downwind behind the hull faces full leading-edge tracking rejection.
                    discriminationFactor = gate.LeadingEdgeRejection;
                }
                else if (isTargetAirborne)
                {
                    // Passive air chaff undergoes HRR range-profile / glint / deceleration discrimination
                    // (strict on AESA/Modern PD, weak on Early PD/ConicalScan).
                    discriminationFactor = Math.Clamp(gate.LeadingEdgeRejection * 1.15f, 0.15f, 1.0f);
                }
                else
                {
                    // Ship chaff blooming ahead/abeam of the hull (centroid/seduction geometry) is still
                    // strongly separated by seeker era rather than collapsing toward 1.0.
                    discriminationFactor = Math.Clamp(gate.LeadingEdgeRejection * 1.12f, 0.20f, 1.0f);
                }

                // RGPO/VGPO dump-to-chaff: walking the range/velocity gate off target lifts discrimination rejection.
                if (pull > 0.01f)
                {
                    discriminationFactor = discriminationFactor + (1f - discriminationFactor) * (0.30f * pull);
                }

                // Per-missile ChaffRejectionScale (>1 resists chaff better, <1 more vulnerable).
                float effectiveDiscrim = Math.Clamp(discriminationFactor / rejScale, 0.02f, 1.35f);
                float ewCaptureBoost = 1f + 0.10f * pull;

                // Damp terminal 1/R^4 forward-chaff spikes at close range while preserving comparable-range physics.
                // Surface ship SRBOC blooms sit only ~100-300 m off the hull, so keep ship range leverage tightly bounded.
                float rangeWeightRatio = isTargetAirborne
                    ? Math.Clamp(invCloudR4 / Math.Max(1e-24f, invTargetR4), 0.50f, 1.20f)
                    : Math.Clamp(invCloudR4 / Math.Max(1e-24f, invTargetR4), 0.65f, 1.05f);
                float dampedCloudInvR4 = invTargetR4 * rangeWeightRatio;

                // Deterministic per-missile glint/aspect dispersion avoids 0/20 vs 20/20 salvo cliffs
                // without giving a 6-cloud SRBOC salvo 6 independent max-rerolls per missile.
                float glintMult = missileUid != 0
                    ? 0.72f + 0.56f * RfPropagationMath.Hash01(missileUid, 0x7A3D)
                    : 1.0f;

                float effectiveCloudRcs = (!isTargetAirborne && !c.IsActiveRepeater)
                    ? ComputeEffectivePassiveShipChaffCellRcsSqm(c.EffectiveRcsSqm, seeker.Generation)
                    : c.EffectiveRcsSqm;

                float cloudReturn = effectiveCloudRcs * dopplerFactor * effectiveDiscrim * ewCaptureBoost * dampedCloudInvR4 * glintMult;
                if (cloudReturn > bestReturn)
                {
                    bestReturn = cloudReturn;
                    bestIdx = i;
                    bestUid = c.CloudUid;
                    bestIsRepeater = c.IsActiveRepeater;

                    float dot = (toTarget.X * toCloud.X + toTarget.Y * toCloud.Y + toTarget.Z * toCloud.Z) / (targetRangeU * cloudRangeU);
                    dot = Math.Clamp(dot, -1f, 1f);
                    bestAngleDeg = MathF.Acos(dot) * RadToDeg;
                    bestRangeDeltaM = MathF.Abs(cloudRangeU - targetRangeU) * SpearUnits.MetersPerUnity;
                }
            }

            if (bestIdx < 0 || bestReturn <= 0f)
                return new ChaffCompetitionResult(ChaffCompetitionOutcome.Target, -1, 0, targetReturn, 0f, 0f, false, false);

            // Check whether target and best cloud still occupy the same angular + range resolution cell.
            float effectiveAngleCell = gate.AngleCellHalfDeg * (1f + 0.5f * noise);
            float effectiveRangeCell = gate.RangeGateHalfMeters * (1f + 0.5f * noise);
            bool sameResolutionCell = bestAngleDeg <= effectiveAngleCell && bestRangeDeltaM <= effectiveRangeCell;

            if (sameResolutionCell)
            {
                // Strong dominance from an active repeater or heavy RGPO gate walk-off (>0.55) can capture
                // immediately; passive chaff overlapping the hull/target in the same cell blends into CENTROID
                // until the cloud separates beyond the seeker's resolution gate.
                if (bestReturn >= targetReturn * 1.60f && (bestIsRepeater || pull > 0.55f))
                {
                    return new ChaffCompetitionResult(
                        ChaffCompetitionOutcome.Countermeasure,
                        bestIdx, bestUid, targetReturn, bestReturn, 1f, ewActive, bestIsRepeater);
                }

                if (bestReturn >= targetReturn * 0.45f)
                {
                    float weight = bestReturn / (bestReturn + targetReturn);
                    weight = Math.Clamp(weight, 0.20f, 0.85f);
                    return new ChaffCompetitionResult(
                        ChaffCompetitionOutcome.CentroidPull,
                        bestIdx, bestUid, targetReturn, bestReturn, weight, ewActive, bestIsRepeater);
                }

                return new ChaffCompetitionResult(
                    ChaffCompetitionOutcome.Target, bestIdx, bestUid, targetReturn, bestReturn, 0f, false, bestIsRepeater);
            }

            // Separated beyond the seeker's resolution cell: strongest return wins the tracked gate.
            // Passive chaff competing against a locked surface ship requires a +0.8 dB (1.20x) break-lock
            // hysteresis margin so transient ~1.01x ticks over a 20-30 s terminal run do not snap lock permanently;
            // active RF repeaters (Nulka/Sealem) and airborne chaff use pure 1.0x competition.
            float captureThreshold = (isTargetAirborne || bestIsRepeater) ? 1.00f : 1.20f;
            if (bestReturn > targetReturn * captureThreshold)
            {
                return new ChaffCompetitionResult(
                    ChaffCompetitionOutcome.Countermeasure,
                    bestIdx, bestUid, targetReturn, bestReturn, 1f, ewActive, bestIsRepeater);
            }

            return new ChaffCompetitionResult(
                ChaffCompetitionOutcome.Target, bestIdx, bestUid, targetReturn, bestReturn, 0f, false, bestIsRepeater);
        }

        private static float ComputeRadialVelocityKt(
            in Vec3 seekerPosU,
            Vec3? illumPosU,
            in Vec3 seekerVelU,
            in Vec3 objPosU,
            in Vec3 objVelU)
        {
            float rx = objPosU.X - seekerPosU.X;
            float ry = objPosU.Y - seekerPosU.Y;
            float rz = objPosU.Z - seekerPosU.Z;
            float rLen = MathF.Sqrt(rx * rx + ry * ry + rz * rz);
            float vRadU = 0f;
            if (rLen > 1e-5f)
            {
                float inv = 1f / rLen;
                float rvx = objVelU.X - seekerVelU.X;
                float rvy = objVelU.Y - seekerVelU.Y;
                float rvz = objVelU.Z - seekerVelU.Z;
                vRadU = (rvx * rx + rvy * ry + rvz * rz) * inv;
            }

            if (illumPosU.HasValue)
            {
                Vec3 ip = illumPosU.Value;
                float ix = objPosU.X - ip.X;
                float iy = objPosU.Y - ip.Y;
                float iz = objPosU.Z - ip.Z;
                float iLen = MathF.Sqrt(ix * ix + iy * iy + iz * iz);
                if (iLen > 1e-5f)
                {
                    float invI = 1f / iLen;
                    float vIllumU = (objVelU.X * ix + objVelU.Y * iy + objVelU.Z * iz) * invI;
                    vRadU = 0.5f * (vRadU + vIllumU);
                }
            }

            return vRadU * SpearUnits.MetersPerUnity * SpearUnits.KnotsPerMps;
        }
    }
}
