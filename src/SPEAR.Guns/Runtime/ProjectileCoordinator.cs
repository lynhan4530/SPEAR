using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.Guns
{
    internal readonly struct OfflineHitCandidate
    {
        public readonly float Distance;
        public readonly Vector3 Point;
        public readonly Vector3 ClosestPoint;
        public readonly string ColliderName;
        public readonly bool IsOwnPlatform;
        public readonly bool IsAirUnit;
        public readonly bool IsWeapon;
        public readonly bool IsDestroyed;
        public readonly bool ExternalDestructionNotified;
        public readonly Vector3 TargetVelocityUnity;
        public readonly RaycastHit RawHit;

        public OfflineHitCandidate(
            float distance,
            Vector3 point,
            Vector3 closestPoint,
            string colliderName,
            bool isOwnPlatform,
            bool isAirUnit,
            bool isWeapon,
            bool isDestroyed,
            bool externalDestructionNotified,
            Vector3 targetVelocityUnity,
            RaycastHit rawHit = default)
        {
            Distance = distance;
            Point = point;
            ClosestPoint = closestPoint;
            ColliderName = colliderName ?? string.Empty;
            IsOwnPlatform = isOwnPlatform;
            IsAirUnit = isAirUnit;
            IsWeapon = isWeapon;
            IsDestroyed = isDestroyed;
            ExternalDestructionNotified = externalDestructionNotified;
            TargetVelocityUnity = targetVelocityUnity;
            RawHit = rawHit;
        }
    }

    internal static class ProjectileCoordinator
    {
        private const int CollisionLayerMask = -131073;
        private const float CollisionGateMarginUnity = 0.029761875f;

        internal delegate int OfflineQueryDelegate(
            Projectile projectile,
            bool isSphereCast,
            Vector3 origin,
            float radius,
            Vector3 direction,
            Vector3 referencePos,
            float maxDistance,
            bool gateWasBypassed,
            OfflineHitCandidate[] buffer);

        internal delegate void OfflineResolveCallback(
            Projectile projectile,
            int chosenCandidateIndex,
            in OfflineHitCandidate chosen,
            float burstMissM,
            Vector3 burstPos);

        // Offline detour test seams (always null in live runtime).
        internal static OfflineQueryDelegate? OfflineQueryOverride;
        internal static OfflineResolveCallback? OfflineResolveOverride;
        internal static Func<Projectile, RaycastHit, (bool HasEntity, bool IsAirUnit, bool IsWeapon)>? OfflineEntityClassifierOverride;

        private static AccessTools.FieldRef<Projectile, Vector3>? _currentPosRef;
        private static AccessTools.FieldRef<Projectile, Vector3>? _newPosRef;
        private static AccessTools.FieldRef<Projectile, Vector3>? _sweepOriginRef;
        private static AccessTools.FieldRef<Projectile, Vector3>? _burstPosRef;
        private static AccessTools.FieldRef<Projectile, float>? _burstMissMRef;
        private static AccessTools.FieldRef<Projectile, WeaponCollisionGate.Request>? _collisionGateRef;
        private static AccessTools.FieldRef<Projectile, bool>? _createBlastzoneRef;
        private static AccessTools.FieldRef<Projectile, Projectile.State>? _stateRef;
        private static AccessTools.FieldRef<Projectile, RaycastParams>? _raycastParamsRef;
        private static AccessTools.FieldRef<Projectile, float>? _fuzeTimingErrorRef;
        private static AccessTools.FieldRef<Projectile, double>? _fireTimeRef;
        private static AccessTools.FieldRef<Projectile, bool>? _aimPositionReachedRef;
        private static Action<Projectile, RaycastHit>? _processCollision;
        private static bool _bound;

        private static readonly ProjectileTelemetryBuffer _telemetry = new ProjectileTelemetryBuffer();
        private static readonly OfflineHitCandidate[] _offlineBuffer = new OfflineHitCandidate[32];

        internal static void VerifyBindings()
        {
            if (_bound)
                return;

            _currentPosRef = BindField<Vector3>("_currentPos");
            _newPosRef = BindField<Vector3>("_newPos");
            _sweepOriginRef = BindField<Vector3>("_sweepOrigin");
            _burstPosRef = BindField<Vector3>("_burstPos");
            _burstMissMRef = BindField<float>("_burstMissM");
            _collisionGateRef = BindField<WeaponCollisionGate.Request>("_collisionGate");
            _createBlastzoneRef = BindField<bool>("_createBlastzone");
            _stateRef = BindField<Projectile.State>("_state");
            _raycastParamsRef = BindField<RaycastParams>("_raycastParams");
            _fuzeTimingErrorRef = BindField<float>("_fuzeTimingError");
            _fireTimeRef = BindField<double>("_fireTime");
            _aimPositionReachedRef = BindField<bool>("_aimPositionReached");

            MethodInfo processCollisionMethod = AccessTools.Method(
                typeof(Projectile), "ProcessCollision", new[] { typeof(RaycastHit) })
                ?? throw new MissingMethodException(typeof(Projectile).FullName, "ProcessCollision");
            _processCollision = (Action<Projectile, RaycastHit>)Delegate.CreateDelegate(
                typeof(Action<Projectile, RaycastHit>), processCollisionMethod);

            _bound = true;
        }

        private static AccessTools.FieldRef<Projectile, T> BindField<T>(string name)
        {
            FieldInfo field = AccessTools.Field(typeof(Projectile), name)
                ?? throw new MissingFieldException(typeof(Projectile).FullName, name);
            if (field.FieldType != typeof(T))
                throw new InvalidOperationException($"Projectile.{name} expected {typeof(T).Name}, got {field.FieldType.Name}");
            return AccessTools.FieldRefAccess<Projectile, T>(field);
        }

        internal static void Clear()
        {
            _telemetry.Clear();
            OfflineQueryOverride = null;
            OfflineResolveOverride = null;
            OfflineEntityClassifierOverride = null;
        }

        internal static FuzeModeKind MapFuzeMode(AmmunitionParameters.FuzeType fuzeType)
        {
            switch (fuzeType)
            {
                case AmmunitionParameters.FuzeType.Proximity:
                    return FuzeModeKind.Proximity;
                case AmmunitionParameters.FuzeType.GatedProximity:
                    return FuzeModeKind.GatedProximity;
                case AmmunitionParameters.FuzeType.Timed:
                    return FuzeModeKind.Timed;
                default:
                    return FuzeModeKind.Impact;
            }
        }

        internal static void OnProjectileFired(Projectile projectile)
        {
            if (projectile == null)
                return;
            if (!_bound)
                VerifyBindings();
            _collisionGateRef!(projectile) = WeaponCollisionGate.Request.None;
        }

        internal static bool EvaluateIsInsideFuzeGate(Projectile projectile, float dtParam)
        {
            if (projectile == null || projectile._pp == null)
                return false;
            if (!_bound)
                VerifyBindings();

            FuzeModeKind mode = MapFuzeMode(projectile._pp._fuzeType);
            float fixedDt = GameTime.fixedDeltaTime;
            float timingErr = _fuzeTimingErrorRef!(projectile);

            // Use full double-precision elapsed flight time when FlightClock has advanced past _fireTime
            // to avoid float32 subtraction ULP drift across binades; fall back to caller's dtParam in unit tests.
            double fireTime = _fireTimeRef!(projectile);
            double clockElapsed = Projectile.FlightClock - fireTime;
            if (clockElapsed > 0.0 && Math.Abs(clockElapsed - dtParam) <= Math.Max(0.001, Math.Abs(dtParam) * 1e-4))
            {
                return ProjectileFuzeModel.IsInsideFuzeGate(
                    mode,
                    projectile._pp._fuzeGateSeconds,
                    clockElapsed,
                    fixedDt,
                    projectile._toTargetTime,
                    timingErr);
            }

            return ProjectileFuzeModel.IsInsideFuzeGate(
                mode,
                projectile._pp._fuzeGateSeconds,
                dtParam,
                fixedDt,
                projectile._toTargetTime,
                timingErr);
        }

        internal static void ResolveFlightCollisionStep(Projectile projectile, float elapsedS, bool gateActive)
        {
            if (projectile == null || projectile._pp == null)
                return;
            if (!_bound)
                VerifyBindings();

            Vector3 currentPos = _currentPosRef!(projectile);
            Vector3 newPos = _newPosRef!(projectile);
            Vector3 step = newPos - currentPos;
            float stepLen = step.magnitude;
            Vector3 dir;
            if (stepLen > 1e-5f)
            {
                dir = step / stepLen;
            }
            else if (OfflineQueryOverride == null &&
                     projectile._projectileInstance != null &&
                     projectile._projectileInstance._object != null)
            {
                dir = projectile._projectileInstance._object.transform.forward;
                if (dir.sqrMagnitude < 1e-6f)
                    dir = Vector3.forward;
                else
                    dir.Normalize();
            }
            else
            {
                dir = Vector3.forward;
            }

            float fixedDt = GameTime.fixedDeltaTime;
            FuzeModeKind mode = MapFuzeMode(projectile._pp._fuzeType);
            float timingErr = _fuzeTimingErrorRef!(projectile);
            bool aimReached = _aimPositionReachedRef!(projectile);
            bool aimJustReached = projectile._isAirTarget && aimReached &&
                (double)elapsedS >= projectile._toTargetTime &&
                ((double)elapsedS - fixedDt) < projectile._toTargetTime;

            SweepPlan plan = ProjectileFuzeModel.PlanFlightSweep(
                mode: mode,
                isAirTarget: projectile._isAirTarget,
                gateActive: gateActive,
                aimJustReached: aimJustReached,
                stepLenUnity: stepLen,
                fixedDeltaTime: fixedDt,
                elapsedS: elapsedS,
                toTargetTime: projectile._toTargetTime,
                fuzeTimingError: timingErr,
                fuzeProximityDistanceUnity: projectile._pp._fuzeProximityDistance);

            bool isTimedBurst = gateActive && mode == FuzeModeKind.Timed;
            Vector3 sweepOrigin;
            Vector3 sweepEnd;
            Vector3 queryRefPos;
            float queryMaxDist;

            if (isTimedBurst)
            {
                Vector3 burstPoint = Vector3.Lerp(currentPos, newPos, plan.TimedLerpT);
                _newPosRef!(projectile) = burstPoint;
                newPos = burstPoint;
                queryRefPos = burstPoint;
                if (plan.UseSphereCast)
                {
                    sweepOrigin = burstPoint - dir * plan.BackMarginUnity;
                    sweepEnd = burstPoint + dir * plan.BackMarginUnity;
                    queryMaxDist = plan.MaxDistanceUnity;
                }
                else
                {
                    sweepOrigin = currentPos - dir * plan.BackMarginUnity;
                    sweepEnd = burstPoint;
                    queryMaxDist = plan.MaxDistanceUnity;
                }
            }
            else
            {
                sweepOrigin = currentPos - dir * plan.BackMarginUnity;
                sweepEnd = newPos;
                queryRefPos = newPos;
                queryMaxDist = plan.MaxDistanceUnity;
            }

            WeaponCollisionGate.Request previousGate = _collisionGateRef!(projectile);
            if (OfflineQueryOverride == null)
            {
                WeaponCollisionGate.SphereForNextStep(
                    sweepOrigin,
                    sweepEnd,
                    step,
                    projectile._proximityFuse ? projectile._pp._fuzeProximityDistance : 0f,
                    CollisionGateMarginUnity,
                    out Vector3 gateCentre,
                    out float gateRadius);
                _collisionGateRef!(projectile) = WeaponCollisionGate.Stage(gateCentre, gateRadius, CollisionLayerMask);
            }

            _sweepOriginRef!(projectile) = sweepOrigin;
            _burstMissMRef!(projectile) = -1f;

            bool gateOpen = plan.BypassCollisionGate ||
                OfflineQueryOverride != null ||
                WeaponCollisionGate.IsOpen(previousGate);
            if (!gateOpen)
                return;

            if (OfflineQueryOverride != null)
            {
                ResolveOffline(projectile, mode, isTimedBurst, plan, currentPos, newPos, dir, sweepOrigin, queryRefPos, queryMaxDist, fixedDt);
            }
            else
            {
                ResolveLive(projectile, mode, isTimedBurst, plan, currentPos, newPos, dir, sweepOrigin, queryRefPos, queryMaxDist, fixedDt);
            }

            // Guarantee a missed Timed burst always finalizes on its single burst tick (even on exact
            // elapsed == T* tie or float32 truncation where vanilla `num > T*` would allow a free extra tick).
            if (isTimedBurst && _stateRef!(projectile) != Projectile.State.ToBeDestroyed)
            {
                _createBlastzoneRef!(projectile) = false;
                if (OfflineQueryOverride == null && Singleton<EffectsManager>.InstanceExists())
                {
                    Singleton<EffectsManager>.Instance.spawnEffect(
                        new EffectParameters(projectile._pp._hitAirExplosionEffect, newPos, triggerCameraShake: true, projectile._pp._warheadPower / 100f));
                }
                _stateRef!(projectile) = Projectile.State.ToBeDestroyed;
            }
        }

        private static void ResolveLive(
            Projectile projectile,
            FuzeModeKind mode,
            bool isTimedBurst,
            in SweepPlan plan,
            Vector3 currentPos,
            Vector3 newPos,
            Vector3 dir,
            Vector3 sweepOrigin,
            Vector3 queryRefPos,
            float queryMaxDist,
            float fixedDt)
        {
            ref RaycastParams rp = ref _raycastParamsRef!(projectile);

            // Airburst-timed shells (FP > 0): check direct physical collision on the flight segment to burstPoint
            // first so a direct fuselage hit before the timer expires is never missed; otherwise run the bounded
            // airburst sphere centered at burstPoint.
            if (isTimedBurst && plan.UseSphereCast)
            {
                float directBack = ProjectileFuzeModel.ComputeSweepBackMargin(projectile._isAirTarget, fixedDt);
                Vector3 directOrigin = currentPos - dir * directBack;
                float directMaxDist = directBack + (newPos - currentPos).magnitude;
                int directCount = PhysicsUtils.RaycastNonAlloc(
                    directOrigin, dir, newPos, ref rp, directMaxDist, CollisionLayerMask);
                if (TrySelectBestLiveHit(
                        projectile, rp, directCount,
                        useProximityCpa: false, useTimedSphere: false,
                        currentPos, newPos, fixedDt,
                        out int directBestIdx, out float _, out Vector3 _))
                {
                    RaycastHit directHit = rp.results[directBestIdx];
                    _burstMissMRef!(projectile) = 0f;
                    _burstPosRef!(projectile) = directHit.point;
                    _newPosRef!(projectile) = directHit.point;
                    _processCollision!(projectile, directHit);
                    _stateRef!(projectile) = Projectile.State.ToBeDestroyed;
                    return;
                }
            }

            int hitCount = plan.UseSphereCast
                ? PhysicsUtils.SphereCastNonAlloc(
                    sweepOrigin, plan.SphereRadiusUnity, dir, queryRefPos, ref rp, queryMaxDist, CollisionLayerMask)
                : PhysicsUtils.RaycastNonAlloc(
                    sweepOrigin, dir, queryRefPos, ref rp, queryMaxDist, CollisionLayerMask);

            if (hitCount <= 0)
                return;

            bool useProximityCpa = projectile._proximityFuse && mode != FuzeModeKind.Timed && plan.UseSphereCast;
            bool useTimedSphere = isTimedBurst && plan.UseSphereCast;

            if (!TrySelectBestLiveHit(
                    projectile, rp, hitCount,
                    useProximityCpa, useTimedSphere,
                    currentPos, newPos, fixedDt,
                    out int bestIdx, out float bestMissM, out Vector3 bestBurstPos))
            {
                return;
            }

            RaycastHit bestHit = rp.results[bestIdx];
            if (useProximityCpa || useTimedSphere)
            {
                _burstMissMRef!(projectile) = bestMissM;
                _burstPosRef!(projectile) = bestBurstPos;
            }
            else if (projectile._proximityFuse)
            {
                // Direct physical raycast hit by a Timed (FP=0 or pre-burst) or pre-gate Proximity shell:
                // record exact 0 m miss and actual impact point so ProcessCollision never computes a false
                // (hit.point - _newPos) distance penalty or spawns effects at the wrong point.
                _burstMissMRef!(projectile) = 0f;
                _burstPosRef!(projectile) = bestHit.point;
                _newPosRef!(projectile) = bestHit.point;
            }

            _processCollision!(projectile, bestHit);
            _stateRef!(projectile) = Projectile.State.ToBeDestroyed;
        }

        private static bool TrySelectBestLiveHit(
            Projectile projectile,
            RaycastParams rp,
            int hitCount,
            bool useProximityCpa,
            bool useTimedSphere,
            Vector3 currentPos,
            Vector3 newPos,
            float fixedDt,
            out int bestIdx,
            out float bestMissM,
            out Vector3 bestBurstPos)
        {
            bestIdx = -1;
            bestMissM = -1f;
            bestBurstPos = newPos;
            float bestMetric = float.PositiveInfinity;
            float proxDistUnity = projectile._pp._fuzeProximityDistance;
            float proxRadiusM = proxDistUnity * ProjectileFuzeModel.MetersPerUnity;
            GameObject? launchRoot = projectile._launchPlatform != null
                ? projectile._launchPlatform.transform.root.gameObject
                : null;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = rp.results[i];
                Collider col = hit.collider;
                if (col == null)
                    continue;
                string colName = col.name;
                if (colName == "col_missile_proximity" || colName == "//coll_test")
                    continue;
                Transform root = col.transform.root;
                if (launchRoot != null && root.gameObject == launchRoot)
                    continue;

                ObjectBase? entity = root.GetComponentInChildren<ObjectBase>();
                if (entity != null && ProjectileFuzeModel.ShouldSkipDestroyedEntity(
                        entity.IsAirUnit, entity.isWeapon(), entity.IsDestroyed, entity._externalDestructionNotified))
                {
                    continue;
                }

                float metric;
                float candidateMissM = -1f;
                Vector3 candidateBurstPos = newPos;

                if (useProximityCpa)
                {
                    bool initialOverlap = hit.distance <= 0f && hit.point == Vector3.zero;
                    Vector3 contact = initialOverlap ? SafeClosestPoint(col, newPos) : hit.point;
                    Vector3 tgtVel = entity != null ? entity._velocityVecInUnity : Vector3.zero;
                    ProximityCpaResult cpa = ProjectileFuzeModel.ComputeStepProximityMissM(
                        currentPos.x, currentPos.y, currentPos.z,
                        newPos.x, newPos.y, newPos.z,
                        contact.x, contact.y, contact.z,
                        tgtVel.x, tgtVel.y, tgtVel.z,
                        fixedDt,
                        proxDistUnity);

                    // Extended colliders (e.g., 40-50m patrol/bomber airframes) can report SphereCast's single
                    // earliest contact on their trailing edge behind currentPos; also evaluate SafeClosestPoint(newPos)
                    // strictly within u in [0, 1] so overlapping fuselages are accepted while trailing targets stay rejected.
                    if (!initialOverlap)
                    {
                        Vector3 closestToNew = SafeClosestPoint(col, newPos);
                        ProximityCpaResult cpaClosest = ProjectileFuzeModel.ComputeStepProximityMissM(
                            currentPos.x, currentPos.y, currentPos.z,
                            newPos.x, newPos.y, newPos.z,
                            closestToNew.x, closestToNew.y, closestToNew.z,
                            tgtVel.x, tgtVel.y, tgtVel.z,
                            fixedDt,
                            proxDistUnity);
                        if (cpaClosest.MissMeters < cpa.MissMeters)
                            cpa = cpaClosest;
                    }

                    if (!cpa.WithinRadius)
                        continue;
                    candidateMissM = cpa.MissMeters;
                    candidateBurstPos = currentPos + (newPos - currentPos) * cpa.StepT;
                    metric = cpa.MissMeters;
                }
                else if (useTimedSphere)
                {
                    Vector3 closest = SafeClosestPoint(col, newPos);
                    float missM = (closest - newPos).magnitude * ProjectileFuzeModel.MetersPerUnity;
                    if (missM > proxRadiusM)
                        continue;
                    candidateMissM = missM;
                    candidateBurstPos = newPos;
                    metric = missM;
                }
                else
                {
                    metric = hit.distance;
                }

                if (ProjectileFuzeModel.IsBetterCandidate(useProximityCpa || useTimedSphere, metric, bestMetric))
                {
                    bestMetric = metric;
                    bestIdx = i;
                    bestMissM = candidateMissM;
                    bestBurstPos = candidateBurstPos;
                }
            }

            return bestIdx >= 0;
        }

        private static void ResolveOffline(
            Projectile projectile,
            FuzeModeKind mode,
            bool isTimedBurst,
            in SweepPlan plan,
            Vector3 currentPos,
            Vector3 newPos,
            Vector3 dir,
            Vector3 sweepOrigin,
            Vector3 queryRefPos,
            float queryMaxDist,
            float fixedDt)
        {
            // Mirror ResolveLive: airburst-timed shells (FP > 0) check direct-impact raycast to burstPoint first.
            if (isTimedBurst && plan.UseSphereCast)
            {
                float directBack = ProjectileFuzeModel.ComputeSweepBackMargin(projectile._isAirTarget, fixedDt);
                Vector3 directOrigin = currentPos - dir * directBack;
                float directMaxDist = directBack + (newPos - currentPos).magnitude;
                int directCount = OfflineQueryOverride!(
                    projectile,
                    false,
                    directOrigin,
                    0f,
                    dir,
                    newPos,
                    directMaxDist,
                    plan.BypassCollisionGate,
                    _offlineBuffer);
                if (directCount > _offlineBuffer.Length)
                    directCount = _offlineBuffer.Length;
                if (directCount > 0 && TrySelectBestOfflineHit(
                        projectile, directCount,
                        useProximityCpa: false, useTimedSphere: false,
                        currentPos, newPos, fixedDt,
                        out int directIdx, out float _, out Vector3 _))
                {
                    ref readonly OfflineHitCandidate directCand = ref _offlineBuffer[directIdx];
                    _burstMissMRef!(projectile) = 0f;
                    _burstPosRef!(projectile) = directCand.Point;
                    _newPosRef!(projectile) = directCand.Point;
                    OfflineResolveOverride?.Invoke(projectile, directIdx, in directCand, 0f, directCand.Point);
                    _stateRef!(projectile) = Projectile.State.ToBeDestroyed;
                    return;
                }
            }

            int hitCount = OfflineQueryOverride!(
                projectile,
                plan.UseSphereCast,
                sweepOrigin,
                plan.SphereRadiusUnity,
                dir,
                queryRefPos,
                queryMaxDist,
                plan.BypassCollisionGate,
                _offlineBuffer);

            if (hitCount <= 0)
                return;
            if (hitCount > _offlineBuffer.Length)
                hitCount = _offlineBuffer.Length;

            bool useProximityCpa = projectile._proximityFuse && mode != FuzeModeKind.Timed && plan.UseSphereCast;
            bool useTimedSphere = isTimedBurst && plan.UseSphereCast;

            if (!TrySelectBestOfflineHit(
                    projectile, hitCount,
                    useProximityCpa, useTimedSphere,
                    currentPos, newPos, fixedDt,
                    out int bestIdx, out float bestMissM, out Vector3 bestBurstPos))
            {
                return;
            }

            ref readonly OfflineHitCandidate bestCand = ref _offlineBuffer[bestIdx];
            if (useProximityCpa || useTimedSphere)
            {
                _burstMissMRef!(projectile) = bestMissM;
                _burstPosRef!(projectile) = bestBurstPos;
            }
            else if (projectile._proximityFuse)
            {
                bestMissM = 0f;
                bestBurstPos = bestCand.Point;
                _burstMissMRef!(projectile) = 0f;
                _burstPosRef!(projectile) = bestCand.Point;
                _newPosRef!(projectile) = bestCand.Point;
            }

            OfflineResolveOverride?.Invoke(projectile, bestIdx, in bestCand, bestMissM, bestBurstPos);
            _stateRef!(projectile) = Projectile.State.ToBeDestroyed;
        }

        private static bool TrySelectBestOfflineHit(
            Projectile projectile,
            int hitCount,
            bool useProximityCpa,
            bool useTimedSphere,
            Vector3 currentPos,
            Vector3 newPos,
            float fixedDt,
            out int bestIdx,
            out float bestMissM,
            out Vector3 bestBurstPos)
        {
            float proxDistUnity = projectile._pp._fuzeProximityDistance;
            float proxRadiusM = proxDistUnity * ProjectileFuzeModel.MetersPerUnity;

            bestIdx = -1;
            float bestMetric = float.PositiveInfinity;
            bestMissM = -1f;
            bestBurstPos = newPos;

            for (int i = 0; i < hitCount; i++)
            {
                ref readonly OfflineHitCandidate c = ref _offlineBuffer[i];
                if (c.ColliderName == "col_missile_proximity" || c.ColliderName == "//coll_test" || c.IsOwnPlatform)
                    continue;
                if (ProjectileFuzeModel.ShouldSkipDestroyedEntity(
                        c.IsAirUnit, c.IsWeapon, c.IsDestroyed, c.ExternalDestructionNotified))
                {
                    continue;
                }

                float metric;
                float candidateMissM = -1f;
                Vector3 candidateBurstPos = newPos;

                if (useProximityCpa)
                {
                    bool initialOverlap = c.Distance <= 0f && c.Point == Vector3.zero;
                    Vector3 contact = initialOverlap ? c.ClosestPoint : c.Point;
                    ProximityCpaResult cpa = ProjectileFuzeModel.ComputeStepProximityMissM(
                        currentPos.x, currentPos.y, currentPos.z,
                        newPos.x, newPos.y, newPos.z,
                        contact.x, contact.y, contact.z,
                        c.TargetVelocityUnity.x, c.TargetVelocityUnity.y, c.TargetVelocityUnity.z,
                        fixedDt,
                        proxDistUnity);
                    if (!initialOverlap)
                    {
                        ProximityCpaResult cpaClosest = ProjectileFuzeModel.ComputeStepProximityMissM(
                            currentPos.x, currentPos.y, currentPos.z,
                            newPos.x, newPos.y, newPos.z,
                            c.ClosestPoint.x, c.ClosestPoint.y, c.ClosestPoint.z,
                            c.TargetVelocityUnity.x, c.TargetVelocityUnity.y, c.TargetVelocityUnity.z,
                            fixedDt,
                            proxDistUnity);
                        if (cpaClosest.MissMeters < cpa.MissMeters)
                            cpa = cpaClosest;
                    }
                    if (!cpa.WithinRadius)
                        continue;
                    candidateMissM = cpa.MissMeters;
                    candidateBurstPos = currentPos + (newPos - currentPos) * cpa.StepT;
                    metric = cpa.MissMeters;
                }
                else if (useTimedSphere)
                {
                    float missM = (c.ClosestPoint - newPos).magnitude * ProjectileFuzeModel.MetersPerUnity;
                    if (missM > proxRadiusM)
                        continue;
                    candidateMissM = missM;
                    candidateBurstPos = newPos;
                    metric = missM;
                }
                else
                {
                    metric = c.Distance;
                }

                if (ProjectileFuzeModel.IsBetterCandidate(useProximityCpa || useTimedSphere, metric, bestMetric))
                {
                    bestMetric = metric;
                    bestIdx = i;
                    bestMissM = candidateMissM;
                    bestBurstPos = candidateBurstPos;
                }
            }

            return bestIdx >= 0;
        }

        internal static void GuardPostProcessCollision(Projectile projectile, RaycastHit actualHit)
        {
            if (projectile == null)
                return;
            if (!_bound)
                VerifyBindings();

            bool isAir = false;
            bool isWeapon = false;
            bool hasEntity = false;

            if (OfflineEntityClassifierOverride != null)
            {
                var c = OfflineEntityClassifierOverride(projectile, actualHit);
                hasEntity = c.HasEntity;
                isAir = c.IsAirUnit;
                isWeapon = c.IsWeapon;
            }
            else if (actualHit.transform != null)
            {
                ObjectBase? entity = actualHit.transform.root.GetComponentInChildren<ObjectBase>();
                if (entity != null)
                {
                    hasEntity = true;
                    isAir = entity.IsAirUnit;
                    isWeapon = entity.isWeapon();
                }
            }

            // Guarantee no second Blastzone explosion when an impact or proximity shell hits an
            // air unit or missile (e.g., armor-blocked early return in ProcessCollision).
            if (hasEntity && (isAir || isWeapon))
                _createBlastzoneRef!(projectile) = false;

            string outcome = isWeapon ? "HitWeapon"
                : isAir ? "HitAirUnit"
                : hasEntity ? "HitSurfaceUnit"
                : "HitTerrainOrOther";

            float missM = _burstMissMRef!(projectile);
            var rec = new ProjectileResolutionRecord
            {
                ProjectileId = projectile.UniqueID,
                AmmoName = projectile._pp != null ? (projectile._pp._ammunitionFileName ?? string.Empty) : string.Empty,
                FuzeMode = projectile._pp != null ? MapFuzeMode(projectile._pp._fuzeType) : FuzeModeKind.Impact,
                PredictedTof = projectile._toTargetTime,
                ObservedTof = Projectile.FlightClock - _fireTimeRef!(projectile),
                MissMeters = missM >= 0f ? missM : 0f,
                Outcome = outcome,
                BlastzoneCreated = _createBlastzoneRef!(projectile),
                TimeCompression = GameTime.TimeCompression
            };
            _telemetry.Record(in rec);
        }

        internal static int CopyRecentResolutions(ProjectileResolutionRecord[] dest) =>
            _telemetry.CopyRecent(dest);

        private static Vector3 SafeClosestPoint(Collider col, Vector3 refPos)
        {
            if (col is MeshCollider mc && !mc.convex)
                return col.bounds.ClosestPoint(refPos);
            return col.ClosestPoint(refPos);
        }
    }
}
