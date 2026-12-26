using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Pure zero-GC RF antenna scan-loss and blind 3D INS coast/drift math.
    /// Grounded in textbook phased-array aperture physics (Skolnik / Brookner),
    /// published tactical IMU bias grades, and Sea Power's native coast windows.
    /// </summary>
    public static class SeekerKinematicsMath
    {
        public const float DefaultAntennaCoastTimeSec = 5.0f;
        public const float MaxDatalinkCoastSec = 10.0f;
        public const float OneWayDatalinkCadenceSec = 1.0f;
        public const float TwoWayDatalinkCadenceSec = 0.5f;
        public const float OneWayDatalinkSigmaDeg = 0.15f;
        public const float TwoWayDatalinkSigmaDeg = 0.08f;
        public const float OneWayDatalinkMinErrMeters = 45f;
        public const float TwoWayDatalinkMinErrMeters = 25f;
        public const float BasketPassRangeUnity = 0.5f * SpearUnits.UnityPerNmi;
        public const float ChaffCpaPassRadiusUnity = 1.0f * SpearUnits.UnityPerNmi;
        private const float DegToRad = (float)(Math.PI / 180.0);

        /// <summary>
        /// True when a destroyed surface vessel or surfaced submarine is still physically afloat
        /// above the waterline and controlled in the world (not yet submerged or despawned).
        /// Legacy non-ATR RF seekers continue receiving full skin RCS returns from floating wrecks.
        /// </summary>
        public static bool IsFloatingSurfaceWreck(bool isSurfaceHull, bool isDestroyed, bool hasControl, bool isSubmerged)
        {
            return isSurfaceHull && isDestroyed && hasControl && !isSubmerged;
        }

        /// <summary>
        /// True when a contact remains physically trackable by an active RF seeker:
        /// either intact, or a burning/floating surface wreck not yet submerged below the waterline.
        /// </summary>
        public static bool IsRadarTrackableTarget(bool isSurfaceHull, bool isDestroyed, bool hasControl, bool isSubmerged)
        {
            if (!isDestroyed)
                return true;
            return IsFloatingSurfaceWreck(isSurfaceHull, isDestroyed, hasControl, isSubmerged);
        }

        /// <summary>
        /// True when a contact remains physically trackable by an IR/IIR seeker:
        /// either intact, or a burning floating surface wreck not yet submerged or despawned
        /// (a burning hull remains a strong thermal beacon until it sinks below the waterline).
        /// </summary>
        public static bool IsIrTrackableTarget(bool isSurfaceHull, bool isDestroyed, bool hasControl, bool isSubmerged)
        {
            return IsRadarTrackableTarget(isSurfaceHull, isDestroyed, hasControl, isSubmerged);
        }

        /// <summary>
        /// True when an RF seeker attacking a surface/land target should evaluate antenna gimbal,
        /// FOV, scan-loss, chaff CPA, and behind-beam checks in the horizontal XZ plane (matching
        /// vanilla's pop-up and IgnoreHeightDifferenceForTargetDist projection). Never enabled for AAW.
        /// </summary>
        public static bool ShouldUseHorizontalSeekerGeometry(
            bool isPoppingUpOrPoppedUp,
            bool ignoreHeightDifferenceForTargetDist,
            bool isTargetAirborne,
            float missileAltMeters)
        {
            if (isTargetAirborne)
                return false;

            return isPoppingUpOrPoppedUp
                || ignoreHeightDifferenceForTargetDist
                || (float.IsFinite(missileAltMeters) && missileAltMeters >= 1500f);
        }

        /// <summary>
        /// True when <paramref name="targetPosU"/> has passed behind the missile's 90 deg beam plane.
        /// When <paramref name="horizontalOnly"/> is true, compares horizontal XZ projections only
        /// (returning false when directly overhead so steep-diving ASBMs/HGVs never false-abort).
        /// </summary>
        public static bool IsTargetBehindBeam(
            in Vec3 missilePosU,
            in Vec3 missileFwdUnit,
            in Vec3 targetPosU,
            bool horizontalOnly)
        {
            Vec3 toTarget = targetPosU - missilePosU;
            Vec3 fwd = missileFwdUnit;
            if (horizontalOnly)
            {
                toTarget = new Vec3(toTarget.X, 0f, toTarget.Z);
                fwd = new Vec3(fwd.X, 0f, fwd.Z);
                if (toTarget.LengthSq < 1e-6f || fwd.LengthSq < 1e-6f)
                    return false;
            }
            else if (toTarget.LengthSq < 1e-6f || fwd.LengthSq < 1e-6f)
            {
                return false;
            }

            return Vec3.Dot(toTarget, fwd) <= 0f;
        }

        /// <summary>
        /// True when an unlocked, non-coasting RF seeker's desired search vector lies outside its
        /// physical gimbal limit or behind the 90 deg beam, so it must reset to boresight (0 deg)
        /// rather than clamping sideways at +/-gimbal and blinding its forward beam.
        /// </summary>
        public static bool ShouldResetUnlockedLookToBoresight(float desiredAngleDeg, float effectiveGimbalHalfDeg)
        {
            if (float.IsNaN(desiredAngleDeg) || float.IsInfinity(desiredAngleDeg))
                return true;
            float gimbal = effectiveGimbalHalfDeg > 0f ? effectiveGimbalHalfDeg : 45f;
            return desiredAngleDeg > gimbal || desiredAngleDeg >= 90f;
        }

        /// <summary>
        /// Physical hard off-boresight tracking limit: antenna gimbal stop plus narrow RF track
        /// half-beamwidth margin (capped at 6 deg). Vanilla Sea Power stores wide 60-120 deg search
        /// cones in SeekerFOV, which must never be added raw onto the mechanical gimbal stop.
        /// </summary>
        public static float ComputeHardGimbalEdgeDeg(float effectiveGimbalHalfDeg, float seekerFovDeg)
        {
            float gimbal = effectiveGimbalHalfDeg > 0f ? effectiveGimbalHalfDeg : 45f;
            float beamHalf = Math.Clamp(seekerFovDeg * 0.5f, 2f, 6f);
            float edge = gimbal + beamHalf;
            return edge > 75f ? 75f : edge;
        }

        /// <summary>
        /// Unified off-boresight limit for both chaff capture and chaff lock maintenance, preventing
        /// drop-and-recapture oscillation and preventing seekers from orbiting stationary chaff abeam.
        /// </summary>
        public static float ComputeChaffGimbalEdgeDeg(float effectiveGimbalHalfDeg, float seekerFovDeg)
        {
            float edge = ComputeHardGimbalEdgeDeg(effectiveGimbalHalfDeg, seekerFovDeg);
            return edge > 65f ? 65f : edge;
        }

        /// <summary>
        /// Returns true once a missile has flown past or outside the physical cone of an intangible
        /// chaff/decoy cloud (behind 90 deg beam, past hard gimbal stop, or past closest point of
        /// approach within 1 nm with non-positive closing velocity).
        /// </summary>
        public static bool HasPassedCountermeasureCpa(
            in Vec3 missilePosU,
            in Vec3 missileVelU,
            in Vec3 missileFwdUnit,
            in Vec3 cloudPosU,
            in Vec3 cloudVelU,
            float chaffGimbalEdgeDeg,
            bool horizontalOnly = false)
        {
            Vec3 toCloud = cloudPosU - missilePosU;
            Vec3 fwd = missileFwdUnit;
            Vec3 relVel = missileVelU - cloudVelU;
            if (horizontalOnly)
            {
                toCloud = new Vec3(toCloud.X, 0f, toCloud.Z);
                fwd = new Vec3(fwd.X, 0f, fwd.Z);
                relVel = new Vec3(relVel.X, 0f, relVel.Z);
            }

            float distSq = toCloud.LengthSq;
            if (distSq < 1e-6f)
                return true;

            float fwdLenSq = fwd.LengthSq;
            if (fwdLenSq > 1e-6f)
            {
                float dotFwd = Vec3.Dot(toCloud, fwd);
                if (dotFwd <= 0f)
                    return true;

                float cosOff = dotFwd / MathF.Sqrt(distSq * fwdLenSq);
                float clampedEdge = Math.Clamp(chaffGimbalEdgeDeg, 10f, 75f);
                if (cosOff <= MathF.Cos(clampedEdge * DegToRad))
                    return true;
            }

            // Intangible chaff cloud has no proximity-fuze detonation: once the missile reaches CPA
            // within 1 nm and begins opening range (closing velocity <= 0), it has flown through/past it.
            if (distSq <= ChaffCpaPassRadiusUnity * ChaffCpaPassRadiusUnity && relVel.LengthSq > 1e-6f)
            {
                if (Vec3.Dot(toCloud, relVel) <= 0f)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Flat-plate phased-array off-boresight detection range multiplier:
        /// R(theta) = R0 * max(cos(theta), 0.25)^0.625.
        /// Mechanical dishes physically tilt their full aperture and do not use this roll-off.
        /// </summary>
        public static float ComputeAesaScanLossRangeMult(float offBoresightDeg)
        {
            if (float.IsNaN(offBoresightDeg) || float.IsInfinity(offBoresightDeg) || offBoresightDeg <= 0.001f)
                return 1f;

            float clampedDeg = offBoresightDeg > 85f ? 85f : offBoresightDeg;
            float cosTheta = MathF.Cos(clampedDeg * DegToRad);
            if (cosTheta < 0.25f) cosTheta = 0.25f;
            if (cosTheta > 1f) cosTheta = 1f;
            return MathF.Pow(cosTheta, 0.625f);
        }

        /// <summary>
        /// Steps a unit seeker look direction toward a desired direction at most
        /// <paramref name="slewRateDegPerSec"/> * <paramref name="dtSec"/> degrees, then clamps
        /// within <paramref name="maxGimbalHalfDeg"/> of <paramref name="boresightUnit"/>.
        /// </summary>
        public static Vec3 StepLookDirection(
            in Vec3 currentLookUnit,
            in Vec3 desiredLookUnit,
            in Vec3 boresightUnit,
            float slewRateDegPerSec,
            float maxGimbalHalfDeg,
            float dtSec)
        {
            Vec3 cur = currentLookUnit.LengthSq > 1e-6f ? currentLookUnit.Normalized() : boresightUnit;
            Vec3 target = desiredLookUnit.LengthSq > 1e-6f ? desiredLookUnit.Normalized() : boresightUnit;
            Vec3 bore = boresightUnit.LengthSq > 1e-6f ? boresightUnit.Normalized() : new Vec3(0f, 0f, 1f);

            // Clamp desired look to gimbal cone first.
            float clampedGimbal = Math.Clamp(maxGimbalHalfDeg, 5f, 95f);
            float desCos = Math.Clamp(Vec3.Dot(bore, target), -1f, 1f);
            float desAngleDeg = MathF.Acos(desCos) * (180f / (float)Math.PI);
            if (desAngleDeg > clampedGimbal && desAngleDeg > 1e-4f)
            {
                target = SlerpUnit(in bore, in target, clampedGimbal / desAngleDeg);
            }

            if (dtSec <= 0f || slewRateDegPerSec <= 0f)
                return cur;

            float maxStepDeg = slewRateDegPerSec * dtSec;
            float curToDesCos = Math.Clamp(Vec3.Dot(cur, target), -1f, 1f);
            float curToDesDeg = MathF.Acos(curToDesCos) * (180f / (float)Math.PI);
            Vec3 next = curToDesDeg <= maxStepDeg || curToDesDeg < 1e-4f
                ? target
                : SlerpUnit(in cur, in target, maxStepDeg / curToDesDeg);

            float nextCos = Math.Clamp(Vec3.Dot(bore, next), -1f, 1f);
            float nextDeg = MathF.Acos(nextCos) * (180f / (float)Math.PI);
            if (nextDeg > clampedGimbal && nextDeg > 1e-4f)
            {
                next = SlerpUnit(in bore, in next, clampedGimbal / nextDeg);
            }

            return next.LengthSq > 1e-6f ? next.Normalized() : bore;
        }

        private static Vec3 SlerpUnit(in Vec3 a, in Vec3 b, float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            float dot = Math.Clamp(Vec3.Dot(a, b), -1f, 1f);
            if (dot > 0.9995f)
            {
                Vec3 lerp = new Vec3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
                return lerp.LengthSq > 1e-6f ? lerp.Normalized() : a;
            }
            float theta = MathF.Acos(dot);
            float sinTheta = MathF.Sin(theta);
            if (sinTheta < 1e-5f)
                return a;
            float wa = MathF.Sin((1f - t) * theta) / sinTheta;
            float wb = MathF.Sin(t * theta) / sinTheta;
            Vec3 res = new Vec3(a.X * wa + b.X * wb, a.Y * wa + b.Y * wb, a.Z * wa + b.Z * wb);
            return res.LengthSq > 1e-6f ? res.Normalized() : a;
        }

        /// <summary>
        /// Rotates <paramref name="point"/> horizontally around <paramref name="origin"/>
        /// by <paramref name="angleDeg"/> (matching Unity Quaternion.Euler(0, angleDeg, 0) in left-handed XZ).
        /// </summary>
        public static Vec3 RotateHorizontalAroundOrigin(in Vec3 origin, in Vec3 point, float angleDeg)
        {
            if (MathF.Abs(angleDeg) < 1e-5f || float.IsNaN(angleDeg) || float.IsInfinity(angleDeg))
                return point;

            float rad = angleDeg * DegToRad;
            float c = MathF.Cos(rad);
            float s = MathF.Sin(rad);
            float dx = point.X - origin.X;
            float dz = point.Z - origin.Z;
            // Unity left-handed Y-up rotation by +angleDeg around +Y:
            // x' = x*cos + z*sin, z' = -x*sin + z*cos
            float rx = dx * c + dz * s;
            float rz = -dx * s + dz * c;
            return new Vec3(origin.X + rx, point.Y, origin.Z + rz);
        }

        public static float ComputeDriftAngleDeg(float insDriftValue, float driftDegPerMin, double elapsedSeconds)
        {
            if (elapsedSeconds <= 0.0 || driftDegPerMin <= 0f || insDriftValue == 0f)
                return 0f;
            if (float.IsNaN(insDriftValue) || float.IsInfinity(insDriftValue) ||
                float.IsNaN(driftDegPerMin) || float.IsInfinity(driftDegPerMin))
                return 0f;

            float deg = insDriftValue * (driftDegPerMin / 60f) * (float)elapsedSeconds;
            if (deg > 25f) deg = 25f;
            else if (deg < -25f) deg = -25f;
            return deg;
        }
    }

    public struct InsCoastState
    {
        public bool HasPriorLock;
        public bool IsCoasting;
        public bool DatalinkCued;
        public double CoastStartTime;
        public double BlindCoastStartTime;
        public double LastDatalinkPulseTime;
        public int DatalinkPulseCount;
        public bool LastDatalinkPulseJustFired;
        public float LastCoastElapsedSec;
        public Vec3 FrozenPosU;
        public Vec3 FrozenVelU;
        public Vec3 PredictedPosU;

        public bool MidCourseHasLiveSnapshot;
        public bool MidCourseFrozen;
        public double MidCourseFreezeTime;
        public Vec3 MidCourseFrozenPosU;
        public Vec3 MidCourseFrozenVelU;

        public void Reset()
        {
            HasPriorLock = false;
            IsCoasting = false;
            DatalinkCued = false;
            CoastStartTime = 0.0;
            BlindCoastStartTime = 0.0;
            LastDatalinkPulseTime = double.NegativeInfinity;
            DatalinkPulseCount = 0;
            LastDatalinkPulseJustFired = false;
            LastCoastElapsedSec = 0f;
            FrozenPosU = default;
            FrozenVelU = default;
            PredictedPosU = default;
            MidCourseHasLiveSnapshot = false;
            MidCourseFrozen = false;
            MidCourseFreezeTime = 0.0;
            MidCourseFrozenPosU = default;
            MidCourseFrozenVelU = default;
        }

        public void ApplyRelocation(in Vec3 deltaU)
        {
            if (HasPriorLock || IsCoasting)
            {
                FrozenPosU = FrozenPosU + deltaU;
                PredictedPosU = PredictedPosU + deltaU;
            }
            if (MidCourseHasLiveSnapshot || MidCourseFrozen)
            {
                MidCourseFrozenPosU = MidCourseFrozenPosU + deltaU;
            }
        }

        public bool BeginOrUpdateLock(in Vec3 targetPosU, in Vec3 targetVelU)
        {
            bool reacquired = IsCoasting;
            HasPriorLock = true;
            IsCoasting = false;
            DatalinkCued = false;
            LastDatalinkPulseTime = double.NegativeInfinity;
            DatalinkPulseCount = 0;
            LastDatalinkPulseJustFired = false;
            LastCoastElapsedSec = 0f;
            FrozenPosU = targetPosU;
            FrozenVelU = targetVelU;
            PredictedPosU = targetPosU;
            return reacquired;
        }

        public void CancelCoast(bool clearPriorLock = false)
        {
            IsCoasting = false;
            DatalinkCued = false;
            LastDatalinkPulseTime = double.NegativeInfinity;
            DatalinkPulseCount = 0;
            LastDatalinkPulseJustFired = false;
            LastCoastElapsedSec = 0f;
            if (clearPriorLock)
                HasPriorLock = false;
        }

        /// <summary>
        /// Steps terminal blind 3D INS coasting (or unjammed post-pitbull [DL CUE]).
        /// Returns true if coasting remains active; false if expired or unavailable.
        /// </summary>
        public bool StepTerminalCoast(
            double now,
            in Vec3 missilePosU,
            in Vec3 missileVelU,
            in Vec3 launchPosU,
            float insDriftValue,
            float imuDriftDegPerMin,
            bool hasDatalinkCue,
            in Vec3 dlCuePosU,
            in Vec3 dlCueVelU,
            float maxCoastSec,
            bool isAirborneTarget,
            out bool justEnteredCoast,
            PostPitbullDatalinkKind datalinkKind = PostPitbullDatalinkKind.OneWayLauncher,
            float supportRadarRangeU = 0f,
            float maxCueOffVelDeg = 70f,
            int missileSeed = 0,
            float overrideDatalinkSigmaDeg = 0f,
            float overrideDatalinkMinErrMeters = 0f)
        {
            justEnteredCoast = false;
            LastDatalinkPulseJustFired = false;
            if (!HasPriorLock || maxCoastSec <= 0f)
            {
                CancelCoast(clearPriorLock: false);
                return false;
            }

            if (!IsCoasting)
            {
                IsCoasting = true;
                CoastStartTime = now;
                BlindCoastStartTime = now;
                LastDatalinkPulseTime = double.NegativeInfinity;
                DatalinkPulseCount = 0;
                LastCoastElapsedSec = 0f;
                justEnteredCoast = true;
            }

            double totalElapsed = now - CoastStartTime;
            if (totalElapsed < 0.0) totalElapsed = 0.0;
            LastCoastElapsedSec = (float)totalElapsed;

            if (hasDatalinkCue && datalinkKind != PostPitbullDatalinkKind.None)
            {
                // Finite total continuous datalink-only coast ceiling (no infinite coast without seeker re-lock).
                if (totalElapsed > SeekerKinematicsMath.MaxDatalinkCoastSec)
                {
                    CancelCoast(clearPriorLock: true);
                    return false;
                }

                // Never allow [DL CUE] to turn a missile behind its 90° beam or outside forward re-cue envelope.
                Vec3 toDl = dlCuePosU - missilePosU;
                float velLenSq = missileVelU.LengthSq;
                if (velLenSq > 1e-6f)
                {
                    float dot = Vec3.Dot(toDl, missileVelU);
                    if (dot <= 0f)
                    {
                        CancelCoast(clearPriorLock: true);
                        return false;
                    }
                    float toLenSq = toDl.LengthSq;
                    if (toLenSq > 1e-6f)
                    {
                        float cosAng = dot / MathF.Sqrt(toLenSq * velLenSq);
                        float clampedMaxDeg = Math.Clamp(maxCueOffVelDeg, 15f, 75f);
                        if (cosAng < MathF.Cos(clampedMaxDeg * (float)(Math.PI / 180.0)))
                        {
                            CancelCoast(clearPriorLock: true);
                            return false;
                        }
                    }
                }

                // Discrete uplink cadence (0.5 s for 2-way/networked, 1.0 s for 1-way launcher)
                // plus realistic supporting-radar cross-range track uncertainty (prevents 60 Hz god-mode kills
                // against cleanly notched targets when the missile's own active seeker never reacquires).
                bool isTwoWay = datalinkKind == PostPitbullDatalinkKind.TwoWayNetwork;
                float cadenceSec = isTwoWay
                    ? SeekerKinematicsMath.TwoWayDatalinkCadenceSec
                    : SeekerKinematicsMath.OneWayDatalinkCadenceSec;

                if (double.IsNegativeInfinity(LastDatalinkPulseTime) || (now - LastDatalinkPulseTime) >= cadenceSec)
                {
                    LastDatalinkPulseTime = now;
                    DatalinkPulseCount++;
                    LastDatalinkPulseJustFired = true;

                    float baseSigmaDeg = isTwoWay
                        ? SeekerKinematicsMath.TwoWayDatalinkSigmaDeg
                        : SeekerKinematicsMath.OneWayDatalinkSigmaDeg;
                    if (overrideDatalinkSigmaDeg > baseSigmaDeg && float.IsFinite(overrideDatalinkSigmaDeg))
                        baseSigmaDeg = overrideDatalinkSigmaDeg;
                    float sigmaRad = baseSigmaDeg * (float)(Math.PI / 180.0);

                    float baseMinErrM = isTwoWay
                        ? SeekerKinematicsMath.TwoWayDatalinkMinErrMeters
                        : SeekerKinematicsMath.OneWayDatalinkMinErrMeters;
                    if (overrideDatalinkMinErrMeters > baseMinErrM && float.IsFinite(overrideDatalinkMinErrMeters))
                        baseMinErrM = overrideDatalinkMinErrMeters;
                    float minErrU = baseMinErrM * SpearUnits.UnityPerMeter;
                    float rangeU = supportRadarRangeU > 0f
                        ? supportRadarRangeU
                        : MathF.Sqrt((dlCuePosU - launchPosU).LengthSq);
                    float errMagU = Math.Max(minErrU, rangeU * sigmaRad);

                    Vec3 errOffset = ComputeDeterministicTrackError(missileSeed, DatalinkPulseCount, errMagU, isAirborneTarget);
                    FrozenPosU = dlCuePosU + errOffset;
                    FrozenVelU = dlCueVelU;
                }

                DatalinkCued = true;
                double pulseDt = now - LastDatalinkPulseTime;
                if (pulseDt < 0.0) pulseDt = 0.0;
                Vec3 pred = FrozenPosU + FrozenVelU * (float)pulseDt;
                float minDlAlt = isAirborneTarget ? 0.05f : 0.0f;
                if (pred.Y < minDlAlt)
                    pred = new Vec3(pred.X, minDlAlt, pred.Z);
                PredictedPosU = pred;
                return true;
            }

            // Transitioning from [DL CUE] to pure blind INS (e.g., shooter turned cold or EW jammed uplink):
            // freeze INS at the current predicted basket and start the blind coast window from now.
            if (DatalinkCued)
            {
                DatalinkCued = false;
                FrozenPosU = PredictedPosU;
                BlindCoastStartTime = now;
                LastDatalinkPulseJustFired = true; // signal caller to refresh geo anchor
            }

            double blindDt = now - BlindCoastStartTime;
            if (blindDt < 0.0) blindDt = 0.0;

            if (blindDt > maxCoastSec || totalElapsed > SeekerKinematicsMath.MaxDatalinkCoastSec)
            {
                CancelCoast(clearPriorLock: true);
                return false;
            }

            Vec3 rawPred = FrozenPosU + FrozenVelU * (float)blindDt;
            float driftDeg = SeekerKinematicsMath.ComputeDriftAngleDeg(insDriftValue, imuDriftDegPerMin, blindDt);
            Vec3 drifted = SeekerKinematicsMath.RotateHorizontalAroundOrigin(in launchPosU, in rawPred, driftDeg);

            float minAlt = isAirborneTarget ? 0.05f : 0.0f;
            if (drifted.Y < minAlt)
                drifted = new Vec3(drifted.X, minAlt, drifted.Z);

            PredictedPosU = drifted;

            // Expire immediately once the predicted coast basket passes behind the missile's 90° beam plane
            // (regardless of lateral miss distance after chaff/evasion — never pull a 180° boomerang turn).
            Vec3 toBasket = PredictedPosU - missilePosU;
            if (missileVelU.LengthSq > 1e-6f && Vec3.Dot(toBasket, missileVelU) <= 0f)
            {
                CancelCoast(clearPriorLock: true);
                return false;
            }

            return true;
        }

        private static Vec3 ComputeDeterministicTrackError(int seed, int pulseIndex, float sigmaU, bool isAirborne)
        {
            unchecked
            {
                uint h = (uint)(seed * 73856093) ^ (uint)(pulseIndex * 19349663) ^ 0x9E3779B9u;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                float angleRad = (h & 0xFFFFu) / 65535f * (float)(Math.PI * 2.0);
                float vertFrac = isAirborne ? ((((h >> 16) & 0xFFu) / 255f) - 0.5f) * 0.5f : 0f;
                return new Vec3(MathF.Cos(angleRad) * sigmaU, vertFrac * sigmaU, MathF.Sin(angleRad) * sigmaU);
            }
        }

        /// <summary>
        /// Snapshots live target kinematics while mid-course launcher guidance is healthy.
        /// </summary>
        public void UpdateMidCourseLiveTrack(in Vec3 targetPosU, in Vec3 targetVelU, double now)
        {
            MidCourseHasLiveSnapshot = true;
            MidCourseFrozen = false;
            MidCourseFrozenPosU = targetPosU;
            MidCourseFrozenVelU = targetVelU;
            MidCourseFreezeTime = now;
        }

        /// <summary>
        /// Computes pure blind 3D mid-course dead-reckoning (eliminating vanilla's live-altitude peek)
        /// plus published tactical IMU horizontal drift.
        /// </summary>
        public void EvaluateBlindMidCourse(
            double now,
            in Vec3 launchPosU,
            in Vec3 fallbackPosU,
            in Vec3 fallbackVelU,
            double driftOriginTime,
            float insDriftValue,
            float imuDriftDegPerMin,
            float minSafeAltU,
            out Vec3 blindPosU,
            out Vec3 blindVelU)
        {
            if (!MidCourseFrozen)
            {
                MidCourseFrozen = true;
                if (!MidCourseHasLiveSnapshot)
                {
                    MidCourseFrozenPosU = fallbackPosU;
                    MidCourseFrozenVelU = fallbackVelU;
                    MidCourseFreezeTime = driftOriginTime > 0.0 ? driftOriginTime : now;
                }
            }

            double dt = now - MidCourseFreezeTime;
            if (dt < 0.0) dt = 0.0;

            Vec3 rawPred = MidCourseFrozenPosU + MidCourseFrozenVelU * (float)dt;
            double driftElapsed = now - (driftOriginTime > 0.0 ? driftOriginTime : MidCourseFreezeTime);
            if (driftElapsed < 0.0) driftElapsed = 0.0;
            float driftDeg = SeekerKinematicsMath.ComputeDriftAngleDeg(insDriftValue, imuDriftDegPerMin, driftElapsed);
            Vec3 drifted = SeekerKinematicsMath.RotateHorizontalAroundOrigin(in launchPosU, in rawPred, driftDeg);

            if (drifted.Y < minSafeAltU)
                drifted = new Vec3(drifted.X, minSafeAltU, drifted.Z);

            blindPosU = drifted;
            blindVelU = MidCourseFrozenVelU;
        }
    }
}
