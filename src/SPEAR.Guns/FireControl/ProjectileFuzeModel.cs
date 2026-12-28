using System;

namespace SPEAR.Guns
{
    internal enum FuzeModeKind
    {
        Impact = 0,
        Proximity = 1,
        GatedProximity = 2,
        Timed = 3
    }

    internal enum CiwsWreckOutcome
    {
        Intact = 0,
        CleanKill = 1,
        WreckCarriesIn = 2,
        WreckShredded = 3,
        UnshreddableWreck = 4
    }

    internal readonly struct SweepPlan
    {
        public readonly float BackMarginUnity;
        public readonly float MaxDistanceUnity;
        public readonly bool UseSphereCast;
        public readonly float SphereRadiusUnity;
        public readonly float TimedLerpT;
        public readonly bool BypassCollisionGate;

        public SweepPlan(
            float backMarginUnity,
            float maxDistanceUnity,
            bool useSphereCast,
            float sphereRadiusUnity,
            float timedLerpT,
            bool bypassCollisionGate)
        {
            BackMarginUnity = backMarginUnity;
            MaxDistanceUnity = maxDistanceUnity;
            UseSphereCast = useSphereCast;
            SphereRadiusUnity = sphereRadiusUnity;
            TimedLerpT = timedLerpT;
            BypassCollisionGate = bypassCollisionGate;
        }
    }

    internal readonly struct ProximityCpaResult
    {
        public readonly float StepT;
        public readonly float MissMeters;
        public readonly bool WithinRadius;

        public ProximityCpaResult(float stepT, float missMeters, bool withinRadius)
        {
            StepT = stepT;
            MissMeters = missMeters;
            WithinRadius = withinRadius;
        }
    }

    internal struct ProjectileResolutionRecord
    {
        public int ProjectileId;
        public string AmmoName;
        public FuzeModeKind FuzeMode;
        public double PredictedTof;
        public double ObservedTof;
        public float MissMeters;
        public string Outcome;
        public bool BlastzoneCreated;
        public float TimeCompression;
    }

    // Fixed-capacity value-type ring buffer for read-only QA probe telemetry (0 B steady-state).
    internal sealed class ProjectileTelemetryBuffer
    {
        public const int DefaultCapacity = 64;

        private readonly ProjectileResolutionRecord[] _slots;
        private int _head;
        private int _count;

        public ProjectileTelemetryBuffer(int capacity = DefaultCapacity)
        {
            _slots = new ProjectileResolutionRecord[capacity > 0 ? capacity : DefaultCapacity];
        }

        public int Count => _count;

        public void Record(in ProjectileResolutionRecord rec)
        {
            _slots[_head] = rec;
            _head = (_head + 1) % _slots.Length;
            if (_count < _slots.Length)
                _count++;
        }

        public int CopyRecent(ProjectileResolutionRecord[]? dest)
        {
            if (dest == null || dest.Length == 0 || _count == 0)
                return 0;
            int toCopy = _count < dest.Length ? _count : dest.Length;
            int start = (_head - toCopy + _slots.Length) % _slots.Length;
            for (int i = 0; i < toCopy; i++)
                dest[i] = _slots[(start + i) % _slots.Length];
            return toCopy;
        }

        public void Clear()
        {
            _head = 0;
            _count = 0;
            Array.Clear(_slots, 0, _slots.Length);
        }
    }

    internal static class ProjectileFuzeModel
    {
        public const float MetersPerUnity = 67.200066f;
        public const float UnityPerMeter = 0.0148809375f;
        public const float SurfaceBackMarginUnity = 0.05f;
        public const float AirClosingAllowanceMs = 1500f;
        public const float ImpactCarryTimeS = 0.4f;
        public const float ShredCarryTimeS = 0.2f;
        public const float WreckDestructionHealthMult = 1.5f;

        private const float MinAirBackMarginUnity = 0.1f;
        private const float MaxAirBackMarginUnity = 1.0f;
        private const float MinStepDt = 1e-5f;

        public static bool IsInsideFuzeGate(
            FuzeModeKind mode,
            float fuzeGateSeconds,
            double elapsedS,
            float fixedDeltaTime,
            double toTargetTime,
            float fuzeTimingError)
        {
            if (fuzeGateSeconds < 0f)
                return true;
            if (!IsFinite(elapsedS) || !IsFinite(toTargetTime) || !IsFinite(fuzeTimingError))
                return false;

            float dt = (IsFinite(fixedDeltaTime) && fixedDeltaTime > MinStepDt) ? fixedDeltaTime : MinStepDt;

            if (mode == FuzeModeKind.Timed)
            {
                double burstTime = toTargetTime + fuzeTimingError;
                double prevDt = elapsedS - (double)dt;
                if (burstTime <= 0.0)
                    return prevDt <= 1e-6 && elapsedS >= 0.0;
                return prevDt < burstTime && elapsedS >= burstTime;
            }

            float halfWindow = Math.Max(fuzeGateSeconds, 0.5f * dt);
            return Math.Abs(elapsedS - toTargetTime) <= halfWindow;
        }

        public static bool IsInsideFuzeGate(
            FuzeModeKind mode,
            float fuzeGateSeconds,
            float elapsedS,
            float fixedDeltaTime,
            double toTargetTime,
            float fuzeTimingError)
        {
            if (fuzeGateSeconds < 0f)
                return true;
            if (!IsFinite(elapsedS) || !IsFinite(toTargetTime) || !IsFinite(fuzeTimingError))
                return false;

            float dt = (IsFinite(fixedDeltaTime) && fixedDeltaTime > MinStepDt) ? fixedDeltaTime : MinStepDt;

            if (mode == FuzeModeKind.Timed)
            {
                float burstF = (float)(toTargetTime + fuzeTimingError);
                float prevF = elapsedS - dt;
                if (burstF <= 0f)
                    return prevF <= 1e-6f && elapsedS >= 0f;
                return prevF < burstF && elapsedS >= burstF;
            }

            float halfWindow = Math.Max(fuzeGateSeconds, 0.5f * dt);
            return Math.Abs((double)elapsedS - toTargetTime) <= halfWindow;
        }

        public static float ComputeTimedLerpT(
            float elapsedS,
            float fixedDeltaTime,
            double toTargetTime,
            float fuzeTimingError)
        {
            if (!IsFinite(elapsedS) || !IsFinite(toTargetTime) || !IsFinite(fuzeTimingError))
                return 1f;
            float dt = (IsFinite(fixedDeltaTime) && fixedDeltaTime > MinStepDt) ? fixedDeltaTime : MinStepDt;
            double burstTime = toTargetTime + fuzeTimingError;
            double prevDt = (double)elapsedS - dt;
            double raw = (burstTime - prevDt) / dt;
            if (raw <= 0.0) return 0f;
            if (raw >= 1.0) return 1f;
            return (float)raw;
        }

        public static float ComputeSweepBackMargin(bool isAirTarget, float fixedDeltaTime)
        {
            if (!isAirTarget)
                return SurfaceBackMarginUnity;
            float dt = (IsFinite(fixedDeltaTime) && fixedDeltaTime > 0f) ? fixedDeltaTime : 0.02f;
            float raw = AirClosingAllowanceMs * dt * UnityPerMeter;
            if (raw < MinAirBackMarginUnity) return MinAirBackMarginUnity;
            if (raw > MaxAirBackMarginUnity) return MaxAirBackMarginUnity;
            return raw;
        }

        public static SweepPlan PlanFlightSweep(
            FuzeModeKind mode,
            bool isAirTarget,
            bool gateActive,
            bool aimJustReached,
            float stepLenUnity,
            float fixedDeltaTime,
            float elapsedS,
            double toTargetTime,
            float fuzeTimingError,
            float fuzeProximityDistanceUnity)
        {
            float safeStep = (IsFinite(stepLenUnity) && stepLenUnity > 0f) ? stepLenUnity : 0f;
            float safeRadius = (IsFinite(fuzeProximityDistanceUnity) && fuzeProximityDistanceUnity > 0f)
                ? fuzeProximityDistanceUnity
                : 0f;
            float backMargin = ComputeSweepBackMargin(isAirTarget, fixedDeltaTime);

            if (gateActive && mode == FuzeModeKind.Timed)
            {
                float lerpT = ComputeTimedLerpT(elapsedS, fixedDeltaTime, toTargetTime, fuzeTimingError);
                if (safeRadius > 0f)
                {
                    float halfSpan = 0.25f * safeRadius;
                    return new SweepPlan(
                        backMarginUnity: halfSpan,
                        maxDistanceUnity: 2f * halfSpan,
                        useSphereCast: true,
                        sphereRadiusUnity: safeRadius,
                        timedLerpT: lerpT,
                        bypassCollisionGate: true);
                }

                float subStep = safeStep * lerpT;
                return new SweepPlan(
                    backMarginUnity: backMargin,
                    maxDistanceUnity: backMargin + subStep,
                    useSphereCast: false,
                    sphereRadiusUnity: 0f,
                    timedLerpT: lerpT,
                    bypassCollisionGate: true);
            }

            bool useSphere = gateActive && safeRadius > 0f;
            bool bypassGate = aimJustReached;
            return new SweepPlan(
                backMarginUnity: backMargin,
                maxDistanceUnity: backMargin + safeStep,
                useSphereCast: useSphere,
                sphereRadiusUnity: useSphere ? safeRadius : 0f,
                timedLerpT: 1f,
                bypassCollisionGate: bypassGate);
        }

        public static ProximityCpaResult ComputeStepProximityMissM(
            float curX, float curY, float curZ,
            float newX, float newY, float newZ,
            float hitX, float hitY, float hitZ,
            float tgtVelX, float tgtVelY, float tgtVelZ,
            float fixedDeltaTime,
            float fuzeProximityDistanceUnity)
        {
            if (!IsFinite(curX) || !IsFinite(curY) || !IsFinite(curZ) ||
                !IsFinite(newX) || !IsFinite(newY) || !IsFinite(newZ) ||
                !IsFinite(hitX) || !IsFinite(hitY) || !IsFinite(hitZ) ||
                !IsFinite(tgtVelX) || !IsFinite(tgtVelY) || !IsFinite(tgtVelZ) ||
                !IsFinite(fuzeProximityDistanceUnity) || fuzeProximityDistanceUnity < 0f)
            {
                return new ProximityCpaResult(0f, float.PositiveInfinity, false);
            }

            float dt = (IsFinite(fixedDeltaTime) && fixedDeltaTime > MinStepDt) ? fixedDeltaTime : MinStepDt;
            float dxTgt = tgtVelX * dt;
            float dyTgt = tgtVelY * dt;
            float dzTgt = tgtVelZ * dt;

            // Relative vector at u = 0 (start of step) and u = 1 (end of step).
            float r0X = curX - (hitX - dxTgt);
            float r0Y = curY - (hitY - dyTgt);
            float r0Z = curZ - (hitZ - dzTgt);

            float r1X = newX - hitX;
            float r1Y = newY - hitY;
            float r1Z = newZ - hitZ;

            float drX = r1X - r0X;
            float drY = r1Y - r0Y;
            float drZ = r1Z - r0Z;

            float drSq = drX * drX + drY * drY + drZ * drZ;
            float u;
            if (drSq > 1e-12f)
            {
                float dot = r0X * drX + r0Y * drY + r0Z * drZ;
                u = -dot / drSq;
                if (u < 0f) u = 0f;
                else if (u > 1f) u = 1f;
            }
            else
            {
                u = 1f;
            }

            float mX = r0X + drX * u;
            float mY = r0Y + drY * u;
            float mZ = r0Z + drZ * u;
            float missUnity = (float)Math.Sqrt(mX * mX + mY * mY + mZ * mZ);
            float missM = missUnity * MetersPerUnity;
            float maxRadiusM = fuzeProximityDistanceUnity * MetersPerUnity;
            return new ProximityCpaResult(u, missM, missM <= maxRadiusM);
        }

        public static bool IsBetterCandidate(bool compareByMiss, float candidateMetric, float currentBestMetric)
        {
            if (float.IsNaN(candidateMetric) || float.IsInfinity(candidateMetric) || candidateMetric < 0f)
                return false;
            return candidateMetric < currentBestMetric;
        }

        public static bool ShouldSkipDestroyedEntity(
            bool isAirUnit,
            bool isWeapon,
            bool isDestroyed,
            bool externalDestructionNotified)
        {
            if (!isAirUnit && !isWeapon)
                return false;
            return isDestroyed || externalDestructionNotified;
        }

        public static CiwsWreckOutcome EvaluateCiwsWreckOutcome(
            bool isWeaponTarget,
            float damageTaken,
            float targetHealth,
            float timeToImpactS)
        {
            if (!IsFinite(damageTaken) || !IsFinite(targetHealth) || targetHealth <= 0f || damageTaken < targetHealth)
                return CiwsWreckOutcome.Intact;

            if (!isWeaponTarget)
                return CiwsWreckOutcome.CleanKill;

            bool isLate = IsFinite(timeToImpactS) && timeToImpactS < ImpactCarryTimeS;
            bool tooLateToShred = IsFinite(timeToImpactS) && timeToImpactS < ShredCarryTimeS;

            if (!isLate)
                return CiwsWreckOutcome.CleanKill;

            bool reachesShred = damageTaken >= targetHealth * WreckDestructionHealthMult;
            if (!tooLateToShred && reachesShred)
                return CiwsWreckOutcome.WreckShredded;

            return tooLateToShred ? CiwsWreckOutcome.UnshreddableWreck : CiwsWreckOutcome.WreckCarriesIn;
        }

        public static float ComputeBlastDamageMultiplier(float damageTaken, float damageFraction, bool isCiwsWreck)
        {
            if (!IsFinite(damageTaken) || damageTaken <= 0f)
                return 1f;
            if (isCiwsWreck)
                return 0.5f;
            float frac = IsFinite(damageFraction) ? damageFraction : 0f;
            if (frac < 0f) frac = 0f;
            else if (frac > 1f) frac = 1f;
            return 1f - 0.3f * frac;
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
