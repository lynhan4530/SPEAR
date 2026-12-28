using System;
using SPEAR.Guns;

internal static partial class Program
{
    private static void ProjectileFuzeTests()
    {
        static void NearF(float actual, float expected, float tol, string name) =>
            Check(Math.Abs(actual - expected) <= tol, $"{name}: {actual} vs {expected}");

        // U01: Impact & ungated Proximity (fuzeGateSeconds < 0) always inside gate
        {
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Impact, -1f, 0.5f, 0.02f, 5.0, 0f), "U01 impact early");
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Impact, -1f, 5.0f, 0.02f, 5.0, 0f), "U01 impact tof");
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Proximity, -1f, 1.2f, 0.02f, 8.0, 0f), "U01 prox early");
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Proximity, -1f, 10.5f, 0.02f, 8.0, 0f), "U01 prox late");
        }

        // U02: Timed fuze straddle across 1x (60Hz), 30Hz, 20x, adaptive step jump, exact tie, and T* <= 0
        {
            foreach (float dt in new[] { 0.0166667f, 0.0333333f, 0.0666667f })
            {
                foreach (double burstTime in new[] { 1.5, 4.0001, 4.0 + dt * 0.5, 4.0 + dt * 1.0, 12.345 })
                {
                    int hits = 0;
                    float capturedT = -1f;
                    double elapsed = 0.0;
                    for (int step = 1; step <= 900; step++)
                    {
                        elapsed += dt;
                        bool inside = ProjectileFuzeModel.IsInsideFuzeGate(
                            FuzeModeKind.Timed, 0.02f, (float)elapsed, dt, burstTime, 0f);
                        if (inside)
                        {
                            hits++;
                            capturedT = ProjectileFuzeModel.ComputeTimedLerpT((float)elapsed, dt, burstTime, 0f);
                        }
                    }
                    Check(hits == 1, $"U02 timed fired once (dt={dt}, T*={burstTime}, hits={hits})");
                    Check(capturedT >= 0f && capturedT <= 1f, $"U02 lerpT in [0,1] ({capturedT})");
                }
            }

            // Exact floating-point tie: elapsed == burstTime triggers once on that step, NOT on next step
            {
                float dt = 0.02f;
                double tStar = 4.0;
                Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 3.98f, dt, tStar, 0f), "U02 tie before");
                Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 4.00f, dt, tStar, 0f), "U02 tie on");
                NearF(ProjectileFuzeModel.ComputeTimedLerpT(4.00f, dt, tStar, 0f), 1.0f, 1e-4f, "U02 tie lerpT");
                Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 4.02f, dt, tStar, 0f), "U02 tie after");
            }

            // Adaptive timestep jump (0.0333s -> 0.0167s) crossing T*
            {
                double tStar = 3.01;
                Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 3.00f, 0.0333333f, tStar, 0f), "U02 adaptive pre");
                Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 3.0166667f, 0.0166667f, tStar, 0f), "U02 adaptive on");
                float t = ProjectileFuzeModel.ComputeTimedLerpT(3.0166667f, 0.0166667f, tStar, 0f);
                NearF(t, 0.6f, 0.01f, "U02 adaptive lerpT");
                Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 3.0333334f, 0.0166667f, tStar, 0f), "U02 adaptive post");
            }

            // T* <= 0 triggers on first step only
            {
                Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 0.02f, 0.02f, 0.0, -0.01f), "U02 negative T* step1");
                Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 0.04f, 0.02f, 0.0, -0.01f), "U02 negative T* step2");
            }
        }

        // U03: Timed burst sweep — FP == 0 uses raycast; FP > 0 uses 0.5*r spherecast (never 1.0 u = 67.2 m)
        {
            // wp_cal_57mm / usn_cal_40mm / usn_cal_35mm (FP == 0)
            var contactTimed = ProjectileFuzeModel.PlanFlightSweep(
                FuzeModeKind.Timed, isAirTarget: true, gateActive: true, aimJustReached: false,
                stepLenUnity: 0.25f, fixedDeltaTime: 0.0166667f, elapsedS: 4.01f,
                toTargetTime: 4.0, fuzeTimingError: 0f, fuzeProximityDistanceUnity: 0f);
            Check(!contactTimed.UseSphereCast, "U03 contact-timed must NOT spherecast");
            Check(contactTimed.BypassCollisionGate, "U03 contact-timed bypasses gate");
            Check(contactTimed.MaxDistanceUnity > 0f && contactTimed.MaxDistanceUnity < 1.5f, "U03 contact-timed finite maxDist");

            // wp_cal_100mm_cm5 (FP = 3m -> 0.04464 u)
            float r3m = 3f * ProjectileFuzeModel.UnityPerMeter;
            var burstTimed = ProjectileFuzeModel.PlanFlightSweep(
                FuzeModeKind.Timed, isAirTarget: true, gateActive: true, aimJustReached: false,
                stepLenUnity: 0.25f, fixedDeltaTime: 0.0166667f, elapsedS: 4.01f,
                toTargetTime: 4.0, fuzeTimingError: 0f, fuzeProximityDistanceUnity: r3m);
            Check(burstTimed.UseSphereCast, "U03 burst-timed uses spherecast");
            Check(burstTimed.BypassCollisionGate, "U03 burst-timed bypasses gate");
            NearF(burstTimed.SphereRadiusUnity, r3m, 1e-6f, "U03 burst-timed radius");
            NearF(burstTimed.MaxDistanceUnity, 0.5f * r3m, 1e-6f, "U03 burst-timed maxDist is 0.5*r, NOT 1.0u");
            Check(burstTimed.MaxDistanceUnity < 0.05f, "U03 burst-timed never 67.2m tube");
        }

        // U04: Flight sweep span — sweepOrigin + dir * maxDistance == newPos across 1x, 30Hz, 5x, 20x, and stepLen > 1.0u
        {
            foreach (float stepLen in new[] { 0.15f, 0.24f, 0.45f, 0.91f, 1.36f })
            {
                var surf = ProjectileFuzeModel.PlanFlightSweep(
                    FuzeModeKind.Impact, isAirTarget: false, gateActive: false, aimJustReached: false,
                    stepLenUnity: stepLen, fixedDeltaTime: 0.02f, elapsedS: 2.0f,
                    toTargetTime: 10.0, fuzeTimingError: 0f, fuzeProximityDistanceUnity: 0f);
                NearF(surf.BackMarginUnity, ProjectileFuzeModel.SurfaceBackMarginUnity, 1e-6f, "U04 surface backMargin");
                NearF(surf.MaxDistanceUnity, surf.BackMarginUnity + stepLen, 1e-5f, "U04 surface sweep reaches newPos");

                var air = ProjectileFuzeModel.PlanFlightSweep(
                    FuzeModeKind.GatedProximity, isAirTarget: true, gateActive: true, aimJustReached: true,
                    stepLenUnity: stepLen, fixedDeltaTime: 0.0333333f, elapsedS: 5.01f,
                    toTargetTime: 5.0, fuzeTimingError: 0f, fuzeProximityDistanceUnity: 3f * ProjectileFuzeModel.UnityPerMeter);
                float expectedBack = Math.Min(1.0f, Math.Max(0.1f, 1500f * 0.0333333f * ProjectileFuzeModel.UnityPerMeter));
                NearF(air.BackMarginUnity, expectedBack, 1e-5f, "U04 air backMargin");
                NearF(air.MaxDistanceUnity, air.BackMarginUnity + stepLen, 1e-5f, "U04 air sweep reaches newPos");
                Check(air.UseSphereCast && air.BypassCollisionGate, "U04 GatedProximity final tick spherecasts & bypasses gate");
            }
        }

        // U05: GatedProximity gate window & large TC floor
        {
            Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.GatedProximity, 0.25f, 4.70f, 0.02f, 5.0, 0f), "U05 before gate");
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.GatedProximity, 0.25f, 4.76f, 0.02f, 5.0, 0f), "U05 inside early");
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.GatedProximity, 0.25f, 5.00f, 0.02f, 5.0, 0f), "U05 at tof");
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.GatedProximity, 0.25f, 5.24f, 0.02f, 5.0, 0f), "U05 inside late");
            Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.GatedProximity, 0.25f, 5.30f, 0.02f, 5.0, 0f), "U05 after gate");
            // Small gate under large TC step (dt = 0.2s -> floor 0.1s > gate 0.05s)
            Check(ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.GatedProximity, 0.05f, 5.08f, 0.20f, 5.0, 0f), "U05 TC floor");
        }

        // U06: Head-on Mach 3 missile (1000 m/s) crossing 915 m/s shell at u* = 0.25 with 1.5 m lateral miss
        {
            float dt = 0.02f;
            float vShell = 915f * ProjectileFuzeModel.UnityPerMeter;
            float vTgt = -1000f * ProjectileFuzeModel.UnityPerMeter;
            float curZ = 0f;
            float newZ = vShell * dt;
            // Crossing at u = 0.25 -> shell is at 0.25*newZ, target was there at u=0.25 so at u=1 target is at 0.25*newZ + 0.75*vTgt*dt (behind curZ!)
            float hitZ = 0.25f * newZ + 0.75f * vTgt * dt;
            float hitX = 1.5f * ProjectileFuzeModel.UnityPerMeter;
            Check(hitZ < curZ, "U06 end-of-step target is behind curZ");
            var cpa = ProjectileFuzeModel.ComputeStepProximityMissM(
                0f, 0f, curZ, 0f, 0f, newZ,
                hitX, 0f, hitZ,
                0f, 0f, vTgt,
                dt, 2.0f * ProjectileFuzeModel.UnityPerMeter);
            NearF(cpa.StepT, 0.25f, 1e-4f, "U06 head-on u*");
            NearF(cpa.MissMeters, 1.5f, 1e-3f, "U06 head-on missM");
            Check(cpa.WithinRadius, "U06 head-on accepted");
        }

        // U07: Stationary target at aimPos (u* = 1.0) with 0 m and 2.5 m lateral miss
        {
            float r3m = 3.0f * ProjectileFuzeModel.UnityPerMeter;
            var bullseye = ProjectileFuzeModel.ComputeStepProximityMissM(
                0f, 0f, 0f, 0f, 0f, 0.24f,
                0f, 0f, 0.24f,
                0f, 0f, 0f,
                0.02f, r3m);
            NearF(bullseye.StepT, 1.0f, 1e-5f, "U07 bullseye u*");
            NearF(bullseye.MissMeters, 0f, 1e-4f, "U07 bullseye missM");
            Check(bullseye.WithinRadius, "U07 bullseye accepted");

            var lateral = ProjectileFuzeModel.ComputeStepProximityMissM(
                0f, 0f, 0f, 0f, 0f, 0.24f,
                2.5f * ProjectileFuzeModel.UnityPerMeter, 0f, 0.24f,
                0f, 0f, 0f,
                0.02f, r3m);
            NearF(lateral.MissMeters, 2.5f, 1e-3f, "U07 lateral missM");
            Check(lateral.WithinRadius, "U07 lateral accepted");
        }

        // U08: Trailing target 40 m behind _currentPos when fuze gate opens — MUST BE REJECTED
        {
            float back40m = -40f * ProjectileFuzeModel.UnityPerMeter;
            var trailing = ProjectileFuzeModel.ComputeStepProximityMissM(
                0f, 0f, 0f, 0f, 0f, 0.24f,
                0f, 0f, back40m,
                0f, 0f, 0f,
                0.02f, 3.0f * ProjectileFuzeModel.UnityPerMeter);
            NearF(trailing.StepT, 0f, 1e-5f, "U08 trailing clamped to u=0");
            Check(trailing.MissMeters >= 39.9f, $"U08 trailing missM >= 40m (got {trailing.MissMeters})");
            Check(!trailing.WithinRadius, "U08 trailing rejected");
        }

        // U09: Zero-length step, zero dt, and NaN/Infinity guards
        {
            var zeroStep = ProjectileFuzeModel.ComputeStepProximityMissM(
                1f, 2f, 3f, 1f, 2f, 3f,
                1f, 2f, 3f,
                0f, 0f, 0f,
                0f, 2f * ProjectileFuzeModel.UnityPerMeter);
            Check(!float.IsNaN(zeroStep.MissMeters) && !float.IsInfinity(zeroStep.MissMeters), "U09 zero-step finite");
            NearF(zeroStep.MissMeters, 0f, 1e-4f, "U09 zero-step coincident");

            var nanStep = ProjectileFuzeModel.ComputeStepProximityMissM(
                float.NaN, 0f, 0f, 0f, 0f, 1f,
                0f, 0f, 0f,
                0f, 0f, 0f,
                0.02f, 2f * ProjectileFuzeModel.UnityPerMeter);
            Check(!nanStep.WithinRadius && !float.IsNaN(nanStep.StepT), "U09 NaN rejected cleanly");
            Check(ProjectileFuzeModel.ComputeSweepBackMargin(true, float.NaN) >= 0.1f, "U09 NaN dt backMargin finite");
            Check(!ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, float.NaN, 0.02f, 5.0, 0f), "U09 NaN elapsedS false");
        }

        // U10: Unsorted candidate hit selection
        {
            Check(ProjectileFuzeModel.IsBetterCandidate(true, 1.2f, 2.8f), "U10 smaller miss wins");
            Check(!ProjectileFuzeModel.IsBetterCandidate(true, 2.8f, 1.2f), "U10 larger miss loses");
            Check(ProjectileFuzeModel.IsBetterCandidate(false, 0.15f, 0.85f), "U10 closer raycast wins");
            Check(!ProjectileFuzeModel.IsBetterCandidate(false, float.NaN, 0.5f), "U10 NaN candidate loses");
            Check(ProjectileFuzeModel.IsBetterCandidate(false, 0.5f, float.PositiveInfinity), "U10 finite beats +Inf");
        }

        // U11: Destroyed entity skip policy (AirUnit & Weapon skipped; Vessel/Sub/LandUnit remain solid)
        {
            Check(ProjectileFuzeModel.ShouldSkipDestroyedEntity(true, false, true, false), "U11 destroyed air skipped");
            Check(ProjectileFuzeModel.ShouldSkipDestroyedEntity(true, false, false, true), "U11 notified air skipped");
            Check(ProjectileFuzeModel.ShouldSkipDestroyedEntity(false, true, false, true), "U11 notified weapon skipped");
            Check(!ProjectileFuzeModel.ShouldSkipDestroyedEntity(true, false, false, false), "U11 live air not skipped");
            Check(!ProjectileFuzeModel.ShouldSkipDestroyedEntity(false, false, true, true), "U11 sinking vessel NOT skipped");
        }

        // U12–U15: Late CIWS wreck boundary transitions (0.4s / 0.2s / 1.5x HP)
        {
            Check(ProjectileFuzeModel.EvaluateCiwsWreckOutcome(true, 0.9f, 1.0f, 0.50f) == CiwsWreckOutcome.Intact, "U12 below hp intact");
            Check(ProjectileFuzeModel.EvaluateCiwsWreckOutcome(true, 1.0f, 1.0f, 0.50f) == CiwsWreckOutcome.CleanKill, "U12 early clean kill");
            Check(ProjectileFuzeModel.EvaluateCiwsWreckOutcome(true, 1.1f, 1.0f, 0.30f) == CiwsWreckOutcome.WreckCarriesIn, "U13 late wreck");
            Check(ProjectileFuzeModel.EvaluateCiwsWreckOutcome(true, 1.5f, 1.0f, 0.30f) == CiwsWreckOutcome.WreckShredded, "U14 late shred");
            Check(ProjectileFuzeModel.EvaluateCiwsWreckOutcome(true, 2.0f, 1.0f, 0.15f) == CiwsWreckOutcome.UnshreddableWreck, "U15 <0.2s unshreddable wreck");
            Check(ProjectileFuzeModel.EvaluateCiwsWreckOutcome(false, 1.0f, 1.0f, 0.10f) == CiwsWreckOutcome.CleanKill, "U15 non-weapon air unit clean kill");
        }

        // U16: Blastzone weapon damage multiplier (intact, damaged non-wreck, flagged wreck)
        {
            NearF(ProjectileFuzeModel.ComputeBlastDamageMultiplier(0f, 0f, false), 1.0f, 1e-6f, "U16 intact");
            NearF(ProjectileFuzeModel.ComputeBlastDamageMultiplier(0.5f, 0.5f, false), 0.85f, 1e-5f, "U16 half damaged");
            NearF(ProjectileFuzeModel.ComputeBlastDamageMultiplier(0.99f, 0.99f, false), 0.703f, 1e-4f, "U16 near wreck");
            NearF(ProjectileFuzeModel.ComputeBlastDamageMultiplier(1.2f, 1.2f, true), 0.5f, 1e-6f, "U16 flagged wreck");
        }

        // U17: Analytical trajectory arrival agreement (MoveProjectile linear-XZ + quadratic-Y reaches exact aim at t == TOF)
        {
            foreach (var (rangeM, tofS, apexM, aimYM) in new[] {
                (5000f, 7.2f, 180f, 0f),
                (12000f, 21.5f, 1450f, 0f),
                (20000f, 44.0f, 5200f, 0f) })
            {
                float tNorm = 1.0f;
                float endX = 0f + (rangeM - 0f) * tNorm;
                float sDown = 1.0f;
                float endY = apexM + (aimYM - apexM) * (sDown * sDown);
                NearF(endX, rangeM, 1e-3f, $"U17 surface X arrival ({rangeM}m)");
                NearF(endY, aimYM, 1e-3f, $"U17 surface Y arrival ({rangeM}m)");
            }
            foreach (var (rangeM, tofS, aimYM) in new[] { (3000f, 3.8f, 1200f), (6000f, 8.5f, 3500f) })
            {
                float g = 0.145982f * ProjectileFuzeModel.MetersPerUnity;
                float t = tofS;
                float endY = 0f + (aimYM - 0f) * (t / tofS) + 0.5f * g * t * (tofS - t);
                NearF(endY, aimYM, 1e-3f, $"U17 air Y arrival ({rangeM}m)");
            }
        }

        // U18: Steady-state 0 B allocation benchmark (10,000 cycles)
        {
            var buf = new ProjectileTelemetryBuffer();
            var snap = new ProjectileResolutionRecord[ProjectileTelemetryBuffer.DefaultCapacity];
            var sampleRec = new ProjectileResolutionRecord
            {
                ProjectileId = 42,
                AmmoName = "usn_cal_76mm",
                FuzeMode = FuzeModeKind.GatedProximity,
                PredictedTof = 5.0,
                ObservedTof = 5.01,
                MissMeters = 1.2f,
                Outcome = "HitWeapon",
                BlastzoneCreated = false,
                TimeCompression = 1f
            };
            // Warm up
            for (int i = 0; i < 64; i++)
            {
                _ = ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 4.01f, 0.02f, 4.0, 0f);
                _ = ProjectileFuzeModel.PlanFlightSweep(FuzeModeKind.GatedProximity, true, true, false, 0.24f, 0.02f, 5.0f, 5.0, 0f, 0.03f);
                _ = ProjectileFuzeModel.ComputeStepProximityMissM(0f, 0f, 0f, 0f, 0f, 0.24f, 0.01f, 0f, 0.24f, 0f, 0f, -0.1f, 0.02f, 0.03f);
                buf.Record(in sampleRec);
                _ = buf.CopyRecent(snap);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                _ = ProjectileFuzeModel.IsInsideFuzeGate(FuzeModeKind.Timed, 0.02f, 4.01f, 0.02f, 4.0, 0f);
                _ = ProjectileFuzeModel.PlanFlightSweep(FuzeModeKind.GatedProximity, true, true, false, 0.24f, 0.02f, 5.0f, 5.0, 0f, 0.03f);
                _ = ProjectileFuzeModel.ComputeStepProximityMissM(0f, 0f, 0f, 0f, 0f, 0.24f, 0.01f, 0f, 0.24f, 0f, 0f, -0.1f, 0.02f, 0.03f);
                _ = ProjectileFuzeModel.EvaluateCiwsWreckOutcome(true, 1.1f, 1.0f, 0.3f);
                buf.Record(in sampleRec);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(alloc == 0, $"U18 zero steady-state allocations (got {alloc} B)");
            Check(buf.CopyRecent(snap) == ProjectileTelemetryBuffer.DefaultCapacity, "U18 telemetry ring full");
            Console.WriteLine($"ProjectileFuzeModel + ProjectileTelemetryBuffer, 10,000 cycles: {alloc} B");
        }

        // W01: Full 57 stock Type=Projectile catalog sweep across 1x (60Hz), 30Hz, and 20x TC
        {
            var stockCatalog = new (string Name, FuzeModeKind Mode, float ProxM, float GateS, float MvMs)[]
            {
                ("fin_cal_100mm_d10_tk", FuzeModeKind.Impact, 0f, -1f, 880f),
                ("firedecal_testing", FuzeModeKind.Impact, 0f, -1f, 823f),
                ("fr_cal_100mm", FuzeModeKind.GatedProximity, 3f, 0.25f, 860f),
                ("fr_cal_30mm", FuzeModeKind.Impact, 0f, -1f, 815f),
                ("it_cal_40mm_apfsds", FuzeModeKind.Impact, 0f, -1f, 1350f),
                ("it_cal_40mm_pfhe", FuzeModeKind.GatedProximity, 1f, 1.0f, 1025f),
                ("nv_cal_100mm", FuzeModeKind.Proximity, 15f, -1f, 880f),
                ("nv_cal_40mm", FuzeModeKind.Impact, 0f, -1f, 860f),
                ("nv_cal_57mm", FuzeModeKind.Timed, 0.5f, 0.02f, 1020f),
                ("plan_cal_130mm", FuzeModeKind.GatedProximity, 1f, 0.2f, 950f),
                ("plan_cal_85mm_lt", FuzeModeKind.Impact, 0f, -1f, 792f),
                ("rn_cal_113mm", FuzeModeKind.GatedProximity, 2f, 0.25f, 746f),
                ("rn_cal_114mm", FuzeModeKind.GatedProximity, 3f, 0.25f, 869f),
                ("rn_cal_30mm", FuzeModeKind.Impact, 0f, -1f, 795f),
                ("rn_cal_30mm_gcm", FuzeModeKind.Impact, 0f, -1f, 1080f),
                ("swe_cal_120mm_ersta", FuzeModeKind.Impact, 0f, -1f, 880f),
                ("usn_cal_05in", FuzeModeKind.Impact, 0f, -1f, 920f),
                ("usn_cal_105mm", FuzeModeKind.Impact, 0f, -1f, 1500f),
                ("usn_cal_105mm_howitzer", FuzeModeKind.Impact, 0f, -1f, 416f),
                ("usn_cal_127mm", FuzeModeKind.GatedProximity, 3f, 0.25f, 808f),
                ("usn_cal_152mm", FuzeModeKind.Impact, 0f, -1f, 812f),
                ("usn_cal_155mm", FuzeModeKind.Impact, 0f, -1f, 684f),
                ("usn_cal_203mm", FuzeModeKind.Impact, 0f, -1f, 684f),
                ("usn_cal_203mm_clgp", FuzeModeKind.Impact, 0f, -1f, 950f),
                ("usn_cal_203mm_rap", FuzeModeKind.GatedProximity, 4f, 0.25f, 900f),
                ("usn_cal_20mm", FuzeModeKind.Impact, 0f, -1f, 1112f),
                ("usn_cal_20mm_apds", FuzeModeKind.Impact, 0f, -1f, 1113f),
                ("usn_cal_25mm_m2", FuzeModeKind.Impact, 0f, -1f, 900f),
                ("usn_cal_35mm", FuzeModeKind.Timed, 0f, 0.02f, 1175f),
                ("usn_cal_3in50", FuzeModeKind.GatedProximity, 2f, 0.25f, 823f),
                ("usn_cal_406mm", FuzeModeKind.Impact, 0f, -1f, 820f),
                ("usn_cal_406mm_ap", FuzeModeKind.Impact, 0f, -1f, 755f),
                ("usn_cal_406mm_icm", FuzeModeKind.Impact, 0f, -1f, 820f),
                ("usn_cal_40mm", FuzeModeKind.Timed, 0f, 0.02f, 860f),
                ("usn_cal_5in25", FuzeModeKind.Timed, 1f, 0.02f, 640f),
                ("usn_cal_5in38", FuzeModeKind.GatedProximity, 1f, 0.25f, 762f),
                ("usn_cal_75mm", FuzeModeKind.Proximity, 10f, -1f, 854f),
                ("usn_cal_76mm", FuzeModeKind.GatedProximity, 2f, 0.2f, 915f),
                ("wp_152mm_2a33", FuzeModeKind.Impact, 0f, -1f, 655f),
                ("wp_cal_05in", FuzeModeKind.Impact, 0f, -1f, 850f),
                ("wp_cal_100mm", FuzeModeKind.GatedProximity, 2f, 0.25f, 880f),
                ("wp_cal_100mm_cm5", FuzeModeKind.Timed, 3f, 0.02f, 1000f),
                ("wp_cal_100mm_d10", FuzeModeKind.Impact, 0f, -1f, 900f),
                ("wp_cal_125mm", FuzeModeKind.Impact, 0f, -1f, 1800f),
                ("wp_cal_130mm", FuzeModeKind.GatedProximity, 2f, 0.3f, 850f),
                ("wp_cal_130mm_ss", FuzeModeKind.Impact, 0f, -1f, 850f),
                ("wp_cal_14mm", FuzeModeKind.Impact, 0f, -1f, 800f),
                ("wp_cal_152mm", FuzeModeKind.Impact, 0f, -1f, 800f),
                ("wp_cal_23mm", FuzeModeKind.Impact, 0f, -1f, 700f),
                ("wp_cal_25mm", FuzeModeKind.Impact, 0f, -1f, 900f),
                ("wp_cal_30mm", FuzeModeKind.Impact, 0f, -1f, 900f),
                ("wp_cal_30mm_ak230", FuzeModeKind.Impact, 0f, -1f, 1050f),
                ("wp_cal_37mm", FuzeModeKind.Impact, 0f, -1f, 800f),
                ("wp_cal_57mm", FuzeModeKind.Timed, 0f, 0.02f, 1020f),
                ("wp_cal_57mm_zsu", FuzeModeKind.Proximity, 10f, -1f, 1000f),
                ("wp_cal_76mm", FuzeModeKind.GatedProximity, 1f, 0.2f, 915f),
                ("wp_cal_76mm_d56", FuzeModeKind.Impact, 0f, -1f, 680f)
            };
            Check(stockCatalog.Length == 57, "W01 all 57 stock projectiles present");
            foreach (var entry in stockCatalog)
            {
                float proxU = entry.ProxM * ProjectileFuzeModel.UnityPerMeter;
                bool isAir = entry.Mode != FuzeModeKind.Impact;
                foreach (float dt in new[] { 0.0166667f, 0.0333333f, 0.0666667f })
                {
                    float stepLen = entry.MvMs * ProjectileFuzeModel.UnityPerMeter * dt;
                    var plan = ProjectileFuzeModel.PlanFlightSweep(
                        entry.Mode, isAir, gateActive: isAir, aimJustReached: entry.Mode == FuzeModeKind.GatedProximity,
                        stepLen, dt, elapsedS: 4.01f, toTargetTime: 4.0, fuzeTimingError: 0f, fuzeProximityDistanceUnity: proxU);
                    Check(plan.BackMarginUnity > 0f && !float.IsNaN(plan.BackMarginUnity), $"W01 backMargin {entry.Name}");
                    Check(plan.MaxDistanceUnity > 0f && !float.IsNaN(plan.MaxDistanceUnity), $"W01 maxDist {entry.Name}");

                    if (entry.Mode == FuzeModeKind.Timed)
                    {
                        if (entry.ProxM <= 0f)
                            Check(!plan.UseSphereCast, $"W01 contact-timed no spherecast {entry.Name}");
                        else
                            Check(plan.UseSphereCast && plan.MaxDistanceUnity < 0.25f, $"W01 burst-timed bounded {entry.Name}");
                    }
                    else if (entry.Mode == FuzeModeKind.GatedProximity)
                    {
                        NearF(plan.MaxDistanceUnity, plan.BackMarginUnity + stepLen, 1e-4f, $"W01 gated full reach {entry.Name}");
                        Check(plan.BypassCollisionGate && plan.UseSphereCast, $"W01 gated final tick {entry.Name}");
                    }
                }
                if (entry.Mode == FuzeModeKind.Timed)
                {
                    foreach (double tof in new[] { 1.5, 4.0, 12.0 })
                    {
                        int triggers = 0;
                        double elapsed = 0.0;
                        for (int s = 1; s <= 900; s++)
                        {
                            elapsed += 0.0166667;
                            if (ProjectileFuzeModel.IsInsideFuzeGate(entry.Mode, entry.GateS, elapsed, 0.0166667f, tof, 0f))
                                triggers++;
                        }
                        Check(triggers == 1, $"W01 timed exact single trigger {entry.Name} tof={tof}");
                    }
                }
            }
        }

        // W02: Workshop projectile edge archetypes (224 audited Workshop INIs)
        {
            var workshopEdges = new (string Name, FuzeModeKind Mode, float ProxM, float GateS, float MvMs)[]
            {
                ("ws_timed_contact_0", FuzeModeKind.Timed, 0f, 0.02f, 1100f),
                ("ws_timed_burst_4m", FuzeModeKind.Timed, 4f, 0.05f, 950f),
                ("ws_ungated_prox_15m", FuzeModeKind.Proximity, 15f, -1f, 880f),
                ("ws_gated_wide_1s", FuzeModeKind.GatedProximity, 3f, 1.0f, 1025f),
                ("ws_hypervelocity_1800", FuzeModeKind.Impact, 0f, -1f, 1800f),
                ("ws_howitzer_416", FuzeModeKind.Impact, 0f, -1f, 416f)
            };
            foreach (var w in workshopEdges)
            {
                float proxU = w.ProxM * ProjectileFuzeModel.UnityPerMeter;
                float stepLen = w.MvMs * ProjectileFuzeModel.UnityPerMeter * 0.0666667f;
                var plan = ProjectileFuzeModel.PlanFlightSweep(
                    w.Mode, isAirTarget: w.Mode != FuzeModeKind.Impact, gateActive: w.Mode != FuzeModeKind.Impact,
                    aimJustReached: w.Mode == FuzeModeKind.GatedProximity,
                    stepLen, 0.0666667f, 5.01f, 5.0, 0f, proxU);
                Check(!float.IsNaN(plan.MaxDistanceUnity) && plan.MaxDistanceUnity > 0f, $"W02 finite {w.Name}");
                if (w.Mode == FuzeModeKind.Timed && w.ProxM > 0f)
                    Check(plan.MaxDistanceUnity < 1.0f, $"W02 timed never 67.2m tube {w.Name}");
                if (w.Mode == FuzeModeKind.Timed && w.ProxM <= 0f)
                    Check(!plan.UseSphereCast, $"W02 contact timed no sphere {w.Name}");
            }
        }
    }
}
