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
        public const float BasketPassRangeUnity = 0.5f * SpearUnits.UnityPerNmi;
        private const float DegToRad = (float)(Math.PI / 180.0);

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
            out bool justEnteredCoast)
        {
            justEnteredCoast = false;
            if (!HasPriorLock || maxCoastSec <= 0f)
            {
                CancelCoast(clearPriorLock: false);
                return false;
            }

            if (!IsCoasting)
            {
                IsCoasting = true;
                CoastStartTime = now;
                LastCoastElapsedSec = 0f;
                justEnteredCoast = true;
            }

            if (hasDatalinkCue)
            {
                DatalinkCued = true;
                FrozenPosU = dlCuePosU;
                FrozenVelU = dlCueVelU;
                PredictedPosU = dlCuePosU;
                CoastStartTime = now;
                LastCoastElapsedSec = 0f;
                return true;
            }

            DatalinkCued = false;
            double dt = now - CoastStartTime;
            if (dt < 0.0) dt = 0.0;
            LastCoastElapsedSec = (float)dt;

            if (dt > maxCoastSec)
            {
                CancelCoast(clearPriorLock: true);
                return false;
            }

            Vec3 rawPred = FrozenPosU + FrozenVelU * (float)dt;
            float driftDeg = SeekerKinematicsMath.ComputeDriftAngleDeg(insDriftValue, imuDriftDegPerMin, dt);
            Vec3 drifted = SeekerKinematicsMath.RotateHorizontalAroundOrigin(in launchPosU, in rawPred, driftDeg);

            float minAlt = isAirborneTarget ? 0.05f : 0.0f;
            if (drifted.Y < minAlt)
                drifted = new Vec3(drifted.X, minAlt, drifted.Z);

            PredictedPosU = drifted;

            // Expire if the missile has flown past the predicted coast basket at close range.
            Vec3 toBasket = PredictedPosU - missilePosU;
            float distSq = toBasket.LengthSq;
            float passRangeSq = SeekerKinematicsMath.BasketPassRangeUnity * SeekerKinematicsMath.BasketPassRangeUnity;
            if (distSq < passRangeSq && Vec3.Dot(toBasket, missileVelU) < 0f)
            {
                CancelCoast(clearPriorLock: true);
                return false;
            }

            return true;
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
