using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.Guns;
using UnityEngine;

internal static partial class Program
{
    private static void ProjectileFuzeFixture()
    {
        static void NearF(float actual, float expected, float tol, string name) =>
            Check(Math.Abs(actual - expected) <= tol, $"{name}: {actual} vs {expected}");

        var collisionGateField = AccessTools.Field(typeof(Projectile), "_collisionGate");
        var currentPosField = AccessTools.Field(typeof(Projectile), "_currentPos");
        var newPosField = AccessTools.Field(typeof(Projectile), "_newPos");
        var burstMissField = AccessTools.Field(typeof(Projectile), "_burstMissM");
        var burstPosField = AccessTools.Field(typeof(Projectile), "_burstPos");
        var createBlastField = AccessTools.Field(typeof(Projectile), "_createBlastzone");
        var stateField = AccessTools.Field(typeof(Projectile), "_state");
        var fuzeErrField = AccessTools.Field(typeof(Projectile), "_fuzeTimingError");
        var fireTimeField = AccessTools.Field(typeof(Projectile), "_fireTime");
        var aimReachedField = AccessTools.Field(typeof(Projectile), "_aimPositionReached");
        var isInsideMethod = AccessTools.Method(typeof(Projectile), "IsInsideFuzeGate", new[] { typeof(float) });

        Projectile MakeProjectile(
            string ammoName,
            AmmunitionParameters.FuzeType fuzeType,
            float proxDistMeters,
            float fuzeGateS,
            double toTargetTime,
            bool isAirTarget)
        {
            var p = Blank<Projectile>();
            var ap = Blank<AmmunitionParameters>();
            ap._ammunitionFileName = ammoName;
            ap._fuzeType = fuzeType;
            ap._fuzeProximityDistance = proxDistMeters * ProjectileFuzeModel.UnityPerMeter;
            ap._fuzeGateSeconds = fuzeGateS;
            ap._muzzleVelocityInUnity = 915f * ProjectileFuzeModel.UnityPerMeter;
            p._pp = ap;
            p._isAirTarget = isAirTarget;
            p._proximityFuse = isAirTarget && fuzeType != AmmunitionParameters.FuzeType.Impact;
            p._toTargetTime = toTargetTime;
            stateField.SetValue(p, Projectile.State.Traveling);
            fireTimeField.SetValue(p, 10.0);
            fuzeErrField.SetValue(p, 0f);
            aimReachedField.SetValue(p, false);
            burstMissField.SetValue(p, -1f);
            createBlastField.SetValue(p, !p._proximityFuse);
            return p;
        }

        try
        {
            AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);
            AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 15.0);

            // H02: Pooled projectile _collisionGate reset on fire postfix
            {
                var p = MakeProjectile("usn_cal_127mm", AmmunitionParameters.FuzeType.GatedProximity, 3f, 0.25f, 5.0, true);
                collisionGateField.SetValue(p, new WeaponCollisionGate.Request(7, 99));
                var before = (WeaponCollisionGate.Request)collisionGateField.GetValue(p);
                Check(before.Index == 7 && before.Generation == 99, "H02 dirty gate set");
                ProjectileFireResetPatch.Postfix(p);
                var after = (WeaponCollisionGate.Request)collisionGateField.GetValue(p);
                Check(after.Index == 0 && after.Generation == 0, "H02 fire postfix resets _collisionGate to None");
            }

            // H03: Live Harmony prefix on Projectile.IsInsideFuzeGate
            {
                // Impact & Proximity always true
                var pImp = MakeProjectile("usn_cal_406mm", AmmunitionParameters.FuzeType.Impact, 0f, -1f, 10.0, false);
                Check((bool)isInsideMethod.Invoke(pImp, new object[] { 1.0f }), "H03 impact gate");

                var pProx = MakeProjectile("nv_cal_100mm", AmmunitionParameters.FuzeType.Proximity, 15f, -1f, 6.0, true);
                Check((bool)isInsideMethod.Invoke(pProx, new object[] { 2.0f }), "H03 ungated proximity gate");

                // GatedProximity respects window
                var pGated = MakeProjectile("usn_cal_76mm", AmmunitionParameters.FuzeType.GatedProximity, 2f, 0.2f, 5.0, true);
                AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 14.5);
                Check(!(bool)isInsideMethod.Invoke(pGated, new object[] { 4.5f }), "H03 gated outside");
                AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 14.9);
                Check((bool)isInsideMethod.Invoke(pGated, new object[] { 4.9f }), "H03 gated inside");

                // Timed fires strictly on single straddle tick (full double precision via FlightClock)
                var pTimed = MakeProjectile("wp_cal_57mm", AmmunitionParameters.FuzeType.Timed, 0f, 0.02f, 4.0, true);
                fireTimeField.SetValue(pTimed, 10.0);
                AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 13.98);
                Check(!(bool)isInsideMethod.Invoke(pTimed, new object[] { 3.98f }), "H03 timed before");
                AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 14.00);
                Check((bool)isInsideMethod.Invoke(pTimed, new object[] { 4.00f }), "H03 timed straddle");
                AccessTools.Property(typeof(GameTime), "simulationTime").SetValue(null, 14.02);
                Check(!(bool)isInsideMethod.Invoke(pTimed, new object[] { 4.02f }), "H03 timed after no double fire");
            }

            // H04: GatedProximity final tick sweeps to _newPos = aimPos + bypasses gate; rejects 40m trailing target
            {
                AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);
                var p = MakeProjectile("usn_cal_76mm", AmmunitionParameters.FuzeType.GatedProximity, 2f, 0.2f, 5.0, true);
                Vector3 curPos = new Vector3(0f, 1f, 0f);
                Vector3 aimPos = new Vector3(0f, 1f, 0.24f); // 16.1m ahead
                currentPosField.SetValue(p, curPos);
                newPosField.SetValue(p, aimPos);
                aimReachedField.SetValue(p, true);

                Vector3 capturedEnd = Vector3.zero;
                bool capturedBypass = false;
                bool capturedSphere = false;
                int resolvedIndex = -1;

                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    capturedSphere = isSphere;
                    capturedBypass = bypass;
                    capturedEnd = origin + dir * maxDist;
                    // Candidate 0: trailing target 40m behind curPos (MUST be rejected by u in [0,1])
                    buf[0] = new OfflineHitCandidate(
                        distance: 0.05f,
                        point: curPos - new Vector3(0f, 0f, 40f * ProjectileFuzeModel.UnityPerMeter),
                        closestPoint: curPos - new Vector3(0f, 0f, 40f * ProjectileFuzeModel.UnityPerMeter),
                        colliderName: "trailing_aircraft",
                        isOwnPlatform: false, isAirUnit: true, isWeapon: false,
                        isDestroyed: false, externalDestructionNotified: false,
                        targetVelocityUnity: Vector3.zero);
                    // Candidate 1: bullseye target right at aimPos (1.0m lateral offset)
                    buf[1] = new OfflineHitCandidate(
                        distance: 0.50f,
                        point: aimPos + new Vector3(1.0f * ProjectileFuzeModel.UnityPerMeter, 0f, 0f),
                        closestPoint: aimPos + new Vector3(1.0f * ProjectileFuzeModel.UnityPerMeter, 0f, 0f),
                        colliderName: "bullseye_missile",
                        isOwnPlatform: false, isAirUnit: false, isWeapon: true,
                        isDestroyed: false, externalDestructionNotified: false,
                        targetVelocityUnity: Vector3.zero);
                    return 2;
                };
                ProjectileCoordinator.OfflineResolveOverride = (proj, idx, in cand, missM, bPos) =>
                {
                    resolvedIndex = idx;
                };

                ProjectileCoordinator.ResolveFlightCollisionStep(p, elapsedS: 5.01f, gateActive: true);
                Check(capturedSphere && capturedBypass, "H04 final GatedProximity tick spherecasts & bypasses gate");
                NearF((capturedEnd - aimPos).magnitude, 0f, 1e-4f, "H04 sweep reaches exact aimPos");
                Check(resolvedIndex == 1, $"H04 trailing rejected & bullseye chosen (idx={resolvedIndex})");
                NearF((float)burstMissField.GetValue(p), 1.0f, 1e-3f, "H04 bullseye missM");
                Check((Projectile.State)stateField.GetValue(p) == Projectile.State.ToBeDestroyed, "H04 state transitioned");
            }

            // H05: Timed sweep branching — wp_cal_57mm (FP=0) raycasts; wp_cal_100mm_cm5 (FP=3m) uses 0.5*r spherecast
            {
                AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);

                // wp_cal_57mm (FP = 0)
                var p57 = MakeProjectile("wp_cal_57mm", AmmunitionParameters.FuzeType.Timed, 0f, 0.02f, 4.0, true);
                currentPosField.SetValue(p57, Vector3.zero);
                newPosField.SetValue(p57, new Vector3(0f, 0f, 0.30f));
                bool isSphere57 = true;
                float maxDist57 = -1f;
                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    isSphere57 = isSphere;
                    maxDist57 = maxDist;
                    return 0;
                };
                ProjectileCoordinator.OfflineResolveOverride = null;
                ProjectileCoordinator.ResolveFlightCollisionStep(p57, elapsedS: 4.01f, gateActive: true);
                Check(!isSphere57, "H05 wp_cal_57mm FP=0 uses direct raycast, never zero-radius SphereCast");
                Check(maxDist57 > 0f && maxDist57 < 1.5f, "H05 wp_cal_57mm finite maxDist");

                // wp_cal_100mm_cm5 (FP = 3m)
                var p100 = MakeProjectile("wp_cal_100mm_cm5", AmmunitionParameters.FuzeType.Timed, 3f, 0.02f, 4.0, true);
                currentPosField.SetValue(p100, Vector3.zero);
                newPosField.SetValue(p100, new Vector3(0f, 0f, 0.30f));
                bool isSphere100 = false;
                float maxDist100 = -1f;
                int chosen100 = -1;
                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    if (!isSphere)
                        return 0; // direct-impact pass misses; proceed to airburst sphere check
                    isSphere100 = isSphere;
                    maxDist100 = maxDist;
                    // Far ghost target 20m ahead of burstPoint MUST be rejected
                    buf[0] = new OfflineHitCandidate(
                        distance: 0.3f,
                        point: refPos + new Vector3(0f, 0f, 20f * ProjectileFuzeModel.UnityPerMeter),
                        closestPoint: refPos + new Vector3(0f, 0f, 20f * ProjectileFuzeModel.UnityPerMeter),
                        colliderName: "ghost_20m_ahead",
                        isOwnPlatform: false, isAirUnit: true, isWeapon: false,
                        isDestroyed: false, externalDestructionNotified: false,
                        targetVelocityUnity: Vector3.zero);
                    return 1;
                };
                ProjectileCoordinator.OfflineResolveOverride = (proj, idx, in cand, missM, bPos) => chosen100 = idx;
                ProjectileCoordinator.ResolveFlightCollisionStep(p100, elapsedS: 4.01f, gateActive: true);
                Check(isSphere100, "H05 wp_cal_100mm_cm5 uses SphereCast");
                NearF(maxDist100, 0.5f * 3f * ProjectileFuzeModel.UnityPerMeter, 1e-5f, "H05 timed maxDist == 0.5*r (NOT 1.0u)");
                Check(chosen100 == -1, "H05 ghost target 20m ahead rejected");
            }

            // H06: GuardPostProcessCollision prevents second blast on armor-blocked air unit, preserves Vessel blastzone
            {
                var pAir = MakeProjectile("usn_cal_20mm", AmmunitionParameters.FuzeType.Impact, 0f, -1f, 3.0, true);
                createBlastField.SetValue(pAir, true); // simulates armor-blocked early return leaving _createBlastzone == true
                ProjectileCoordinator.OfflineEntityClassifierOverride = (_, _) => (true, true, false);
                ProjectileProcessCollisionGuardPatch.Postfix(pAir, default(RaycastHit));
                Check(!(bool)createBlastField.GetValue(pAir), "H06 armor-blocked air hit clears _createBlastzone");

                var pShip = MakeProjectile("usn_cal_127mm", AmmunitionParameters.FuzeType.Impact, 0f, -1f, 12.0, false);
                createBlastField.SetValue(pShip, true);
                ProjectileCoordinator.OfflineEntityClassifierOverride = (_, _) => (true, false, false);
                ProjectileProcessCollisionGuardPatch.Postfix(pShip, default(RaycastHit));
                Check((bool)createBlastField.GetValue(pShip), "H06 surface ship hit preserves _createBlastzone");

                var recent = new ProjectileResolutionRecord[8];
                int count = ProjectileCoordinator.CopyRecentResolutions(recent);
                Check(count >= 2 && recent[count - 2].Outcome == "HitAirUnit" && !recent[count - 2].BlastzoneCreated &&
                    recent[count - 1].Outcome == "HitSurfaceUnit" && recent[count - 1].BlastzoneCreated,
                    "H06 telemetry recorded both resolutions accurately");
            }

            // H07 & H08: Skip already-notified air/weapon entity (never sinking vessel) + unsorted closest-hit selection
            {
                var p = MakeProjectile("usn_cal_127mm", AmmunitionParameters.FuzeType.Impact, 0f, -1f, 4.0, true);
                currentPosField.SetValue(p, Vector3.zero);
                newPosField.SetValue(p, new Vector3(0f, 0f, 0.30f));
                int chosen = -1;
                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    // 0: already-notified missile at distance 0.01 (MUST skip!)
                    buf[0] = new OfflineHitCandidate(0.01f, Vector3.zero, Vector3.zero, "dead_missile",
                        false, false, true, false, true, Vector3.zero);
                    // 1: far live air unit at distance 0.25
                    buf[1] = new OfflineHitCandidate(0.25f, new Vector3(0f, 0f, 0.25f), new Vector3(0f, 0f, 0.25f), "far_plane",
                        false, true, false, false, false, Vector3.zero);
                    // 2: close live air unit at distance 0.08 (unsorted order -> MUST win!)
                    buf[2] = new OfflineHitCandidate(0.08f, new Vector3(0f, 0f, 0.08f), new Vector3(0f, 0f, 0.08f), "close_plane",
                        false, true, false, false, false, Vector3.zero);
                    return 3;
                };
                ProjectileCoordinator.OfflineResolveOverride = (proj, idx, in cand, missM, bPos) => chosen = idx;
                ProjectileCoordinator.ResolveFlightCollisionStep(p, elapsedS: 2.0f, gateActive: false);
                Check(chosen == 2, $"H07/H08 skipped dead missile and chose closest unsorted hit (idx={chosen})");

                // Sinking vessel (IsDestroyed == true, !IsAirUnit, !IsWeapon) MUST NOT be skipped
                var pSurf = MakeProjectile("usn_cal_127mm", AmmunitionParameters.FuzeType.Impact, 0f, -1f, 8.0, false);
                currentPosField.SetValue(pSurf, Vector3.zero);
                newPosField.SetValue(pSurf, new Vector3(0f, -0.1f, 0.2f));
                int chosenShip = -1;
                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    buf[0] = new OfflineHitCandidate(0.1f, Vector3.zero, Vector3.zero, "sinking_hull",
                        false, false, false, true, true, Vector3.zero);
                    return 1;
                };
                ProjectileCoordinator.OfflineResolveOverride = (proj, idx, in cand, missM, bPos) => chosenShip = idx;
                ProjectileCoordinator.ResolveFlightCollisionStep(pSurf, elapsedS: 8.0f, gateActive: false);
                Check(chosenShip == 0, "H07 sinking surface vessel remains solid");
            }

            // H09: Late CIWS wreck consistency against CiwsBallistics constants in loaded [stable] assembly
            {
                NearF(CiwsBallistics.ImpactCarryTimeS, ProjectileFuzeModel.ImpactCarryTimeS, 1e-6f, "H09 ImpactCarryTimeS");
                NearF(CiwsBallistics.ShredCarryTimeS, ProjectileFuzeModel.ShredCarryTimeS, 1e-6f, "H09 ShredCarryTimeS");
                NearF(CiwsBallistics.WreckDestructionHealthMult, ProjectileFuzeModel.WreckDestructionHealthMult, 1e-6f, "H09 WreckDestructionHealthMult");
                var w = Blank<Missile>();
                w._ciwsDamageTaken = 1.1f;
                w._isCiwsWreck = true;
                Check(w._isCiwsWreck && ProjectileFuzeModel.ComputeBlastDamageMultiplier(w._ciwsDamageTaken, 1.1f, w._isCiwsWreck) == 0.5f,
                    "H09 flagged wreck carries 0.5x blast factor");
            }

            // H10 (Review Critical #1): Direct physical raycast by Timed (FP=0) or pre-gate Proximity shell
            // MUST set _burstMissM = 0f, _burstPos = hit.point, and _newPos = hit.point (never leaving -1f).
            {
                AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);
                var p57 = MakeProjectile("wp_cal_57mm", AmmunitionParameters.FuzeType.Timed, 0f, 0.02f, 4.0, true);
                Vector3 curPos = new Vector3(0f, 1f, 0f);
                Vector3 endPos = new Vector3(0f, 1f, 0.30f);
                Vector3 impactPt = new Vector3(0f, 1f, 0.05f); // 16.8m before endPos!
                currentPosField.SetValue(p57, curPos);
                newPosField.SetValue(p57, endPos);

                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    buf[0] = new OfflineHitCandidate(
                        distance: 0.15f, point: impactPt, closestPoint: impactPt,
                        colliderName: "missile_direct", isOwnPlatform: false,
                        isAirUnit: false, isWeapon: true, isDestroyed: false, externalDestructionNotified: false,
                        targetVelocityUnity: Vector3.zero);
                    return 1;
                };
                ProjectileCoordinator.OfflineResolveOverride = (_, _, in _, _, _) => { };

                ProjectileCoordinator.ResolveFlightCollisionStep(p57, elapsedS: 2.0f, gateActive: false);
                NearF((float)burstMissField.GetValue(p57), 0f, 1e-5f, "H10 contact-timed direct hit sets _burstMissM = 0");
                NearF(((Vector3)newPosField.GetValue(p57) - impactPt).magnitude, 0f, 1e-5f, "H10 direct hit updates _newPos to hit.point");
                NearF(((Vector3)burstPosField.GetValue(p57) - impactPt).magnitude, 0f, 1e-5f, "H10 direct hit updates _burstPos to hit.point");
            }

            // H11 (Review Important #2): Extended aircraft collider (40m Il-38 spanning [-20m, +20m]) whose
            // SphereCast earliest hit.point is on the rear edge (-20m) MUST still be accepted via ClosestPoint(newPos),
            // while a trailing aircraft wholly 40m behind curPos remains strictly rejected.
            {
                AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);
                var pGated = MakeProjectile("usn_cal_127mm", AmmunitionParameters.FuzeType.GatedProximity, 3f, 0.25f, 5.0, true);
                Vector3 curPos = new Vector3(0f, 2f, 0f);
                Vector3 newPos = new Vector3(0f, 2f, 0.24f);
                currentPosField.SetValue(pGated, curPos);
                newPosField.SetValue(pGated, newPos);
                aimReachedField.SetValue(pGated, true);

                int chosenIdx = -1;
                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    // Extended 40m aircraft: SphereCast first contacts tail 20m behind curPos (distance > 0),
                    // while ClosestPoint(newPos) on fuselage is 1.5m laterally from newPos.
                    buf[0] = new OfflineHitCandidate(
                        distance: 0.25f,
                        point: curPos - new Vector3(0f, 0f, 20f * ProjectileFuzeModel.UnityPerMeter),
                        closestPoint: newPos + new Vector3(1.5f * ProjectileFuzeModel.UnityPerMeter, 0f, 0f),
                        colliderName: "il38_fuselage",
                        isOwnPlatform: false, isAirUnit: true, isWeapon: false,
                        isDestroyed: false, externalDestructionNotified: false,
                        targetVelocityUnity: Vector3.zero);
                    return 1;
                };
                ProjectileCoordinator.OfflineResolveOverride = (_, idx, in _, _, _) => chosenIdx = idx;

                ProjectileCoordinator.ResolveFlightCollisionStep(pGated, elapsedS: 5.01f, gateActive: true);
                Check(chosenIdx == 0, "H11 extended 40m aircraft collider accepted via ClosestPoint(newPos)");
                NearF((float)burstMissField.GetValue(pGated), 1.5f, 1e-3f, "H11 extended aircraft missM == 1.5m");
            }

            // H12 (Review Important #3): Missed Timed burst on exact-tie elapsed == T* MUST immediately
            // finalize to State.ToBeDestroyed (_createBlastzone = false) so it never survives an extra tick.
            {
                AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);
                var pTie = MakeProjectile("wp_cal_57mm", AmmunitionParameters.FuzeType.Timed, 0f, 0.02f, 4.0, true);
                currentPosField.SetValue(pTie, Vector3.zero);
                newPosField.SetValue(pTie, new Vector3(0f, 0f, 0.30f));
                createBlastField.SetValue(pTie, true);

                ProjectileCoordinator.OfflineQueryOverride = (_, _, _, _, _, _, _, _, _) => 0;
                ProjectileCoordinator.OfflineResolveOverride = null;

                ProjectileCoordinator.ResolveFlightCollisionStep(pTie, elapsedS: 4.00f, gateActive: true);
                Check((Projectile.State)stateField.GetValue(pTie) == Projectile.State.ToBeDestroyed,
                    "H12 missed timed burst transitions immediately to ToBeDestroyed even on exact tie");
                Check(!(bool)createBlastField.GetValue(pTie), "H12 missed timed airburst clears _createBlastzone");
            }

            // H13 (Review Important #4): Timed (FP > 0) checks direct-impact raycast to burstPoint BEFORE
            // airburst SphereCast in both live and offline paths, taking direct hit with missM = 0 and _newPos = hit.point.
            {
                AccessTools.Property(typeof(GameTime), "fixedDeltaTime").SetValue(null, 0.02f);
                var p100 = MakeProjectile("wp_cal_100mm_cm5", AmmunitionParameters.FuzeType.Timed, 3f, 0.02f, 4.0, true);
                Vector3 curPos = new Vector3(0f, 2f, 0f);
                Vector3 endPos = new Vector3(0f, 2f, 0.30f);
                Vector3 directPt = new Vector3(0f, 2f, 0.06f);
                currentPosField.SetValue(p100, curPos);
                newPosField.SetValue(p100, endPos);

                int rayCalls = 0;
                int sphereCalls = 0;
                ProjectileCoordinator.OfflineQueryOverride = (proj, isSphere, origin, radius, dir, refPos, maxDist, bypass, buf) =>
                {
                    if (!isSphere)
                    {
                        rayCalls++;
                        buf[0] = new OfflineHitCandidate(
                            distance: 0.16f, point: directPt, closestPoint: directPt,
                            colliderName: "direct_fuselage", isOwnPlatform: false,
                            isAirUnit: true, isWeapon: false, isDestroyed: false, externalDestructionNotified: false,
                            targetVelocityUnity: Vector3.zero);
                        return 1;
                    }
                    sphereCalls++;
                    return 0;
                };
                ProjectileCoordinator.OfflineResolveOverride = (_, _, in _, _, _) => { };

                ProjectileCoordinator.ResolveFlightCollisionStep(p100, elapsedS: 4.01f, gateActive: true);
                Check(rayCalls == 1 && sphereCalls == 0, $"H13 FP>0 timed checks direct raycast first (ray={rayCalls}, sphere={sphereCalls})");
                NearF((float)burstMissField.GetValue(p100), 0f, 1e-5f, "H13 direct hit sets _burstMissM = 0");
                NearF(((Vector3)newPosField.GetValue(p100) - directPt).magnitude, 0f, 1e-5f, "H13 direct hit sets _newPos = directPt");
            }
        }
        finally
        {
            ProjectileCoordinator.Clear();
        }
    }
}
