# Shell trajectory, fuze gates & late CIWS wreck validation

**Ready for manual QA (`0.35.0.0`, `[stable]` beta).** [Implementation plan](PHASE_5_IMPLEMENTATION_PLAN.md) · [Roadmap](GUNS_ROADMAP.md) · [Source review](GUNS_SOURCE_REVIEW.md) · [Issue #72](https://github.com/lynhan4530/SPEAR/issues/72)

## Architecture

- **Pure domain model** (`src/SPEAR.Guns/FireControl/ProjectileFuzeModel.cs` — zero Unity/SeaPower dependencies, `0 B` steady-state allocations):
  - `FuzeModeKind` (`Impact`, `Proximity`, `GatedProximity`, `Timed`), `CiwsWreckOutcome`, `SweepPlan`, `ProximityCpaResult`, `ProjectileResolutionRecord`, and `ProjectileTelemetryBuffer` (`64`-slot overwrite ring buffer).
  - `IsInsideFuzeGate` (both `double` and `float` overloads) enforcing single-tick straddle firing (`prevDt < T* && elapsedS >= T*`) for `Timed` fuzes across `1×/30 Hz/20×` and adaptive timestep transitions, while keeping `GatedProximity`, `Proximity`, and `Impact` modes distinct.
  - `PlanFlightSweep` computing full-reach sweep spans (`maxDistance = backMargin + stepLen`, ending at exact `_newPos`), contact-timed (`FP == 0`) direct raycast fallback, bounded airburst-timed (`FP > 0`, `maxDistance = 0.5 * r`) sweeps, and collision-gate bypass on the single decisive `Timed` burst or final `GatedProximity` aim-point tick.
  - `ComputeStepProximityMissM` clamping relative CPA strictly to `u ∈ [0, 1]` so freshly gated fuzes never retroactively detonate on targets already passed behind `_currentPos`.
  - `EvaluateCiwsWreckOutcome` & `ComputeBlastDamageMultiplier` mirroring native late CIWS wreck thresholds (`0.4 s` / `0.2 s` / `1.5× HP` / `0.5×` blast factor).
- **Runtime coordinator** (`src/SPEAR.Guns/Runtime/ProjectileCoordinator.cs`):
  - Pre-bound `AccessTools.FieldRefAccess` delegates (`VerifyBindings()` fails fast on `[stable]` symbol drift, `0 B` steady-state on empty-air ticks).
  - Resets pooled `Projectile._collisionGate = WeaponCollisionGate.Request.None` on `Projectile.fire`.
  - Executes `ResolveFlightCollisionStep`: stages `WeaponCollisionGate.SphereForNextStep` over the exact `[sweepOrigin, sweepEnd]` segment; checks direct physical raycast before airburst sphere for `Timed FP > 0`; sets exact `_burstMissM = 0f` and `_newPos = hit.point` on direct raycast impacts by proximity/timed shells; evaluates `SafeClosestPoint(col, newPos)` alongside `hit.point` within `u ∈ [0, 1]` so extended `40–50 m` airframe colliders are never falsely rejected; skips already-notified (`IsDestroyed || _externalDestructionNotified`) `IsAirUnit` / `isWeapon()` entities while keeping sinking surface ships/subs/land units solid; picks the single closest valid candidate across Unity's unsorted `RaycastNonAlloc`/`SphereCastNonAlloc` buffer; and finalizes missed `Timed` bursts on the exact burst tick so exact-tie shells never survive an extra tick.
  - `GuardPostProcessCollision` clears `_createBlastzone = false` on all `IsAirUnit` / `isWeapon()` hits (preventing follow-up `Blastzone` explosions after armor-blocked early returns) and records value-type telemetry.
- **Harmony patches** (`src/SPEAR.Guns/Patches/ProjectileFuzePatches.cs`):
  - `ProjectileFireResetPatch` (`Projectile.fire` postfix)
  - `ProjectileFuzeGatePatch` (`Projectile.IsInsideFuzeGate` prefix)
  - `ProjectileMoveCollisionPatch` (`Projectile.MoveProjectile` single `CheckedBody`-guarded transpiler replacing `[spanStart, spanEnd)` with `ResolveFlightCollisionStep`)
  - `ProjectileProcessCollisionGuardPatch` (`Projectile.ProcessCollision` postfix)
- **QA telemetry & manual mission** (`tools/SPEAR.QA/GunsProbe.cs`, `tests/manual/SPEAR-Guns-05-FuzeAndWreck.ini`):
  - Exposes read-only `projectiles` (`activeCount`, `active`, `recentResolutions`) and `incomingWeapons` (`ciwsDamageTaken`, `ciwsDamageFraction`, `isCiwsWreck`, `externalDestructionNotified`).

## Retained Native Systems & Trajectory Agreement

- **`GunBallistics` vs. `Projectile.MoveProjectile`:** Surface (`TrySolveSurface`) and air (`TrySolveAir`) tables solve quadratic drag for `(elevation, TOF)`. `Projectile.MoveProjectile` interpolates XZ linearly (`Lerp(start, aim, t/TOF)`) and Y parabolically/quadratically, arriving at **exact `aim`** at **exact `t = TOF`**. Because linear XZ uses constant mean horizontal speed `R/TOF` rather than per-frame drag deceleration, terminal horizontal speed is slightly higher (and impact angle slightly shallower) than `FireTable._impactAngleRad`; native interpolation is retained to preserve arrival agreement and zero-drag-integration frame cost.
- **Native fuze & wreck rules retained:** `1.0 s` muzzle-safety proximity arming, ungated `Proximity` sea-return (`WAVE_HEIGHTS[seaState] + 3.05 m`), `GatedProximity` aim-point self-destruct (coupled to `GunFireControlModel.AaShellRules`), and CIWS late-wreck transitions (`ImpactCarryTimeS = 0.4 s`, `ShredCarryTimeS = 0.2 s`, `WreckDestructionHealthMult = 1.5×`, `Blastzone` `0.5×` wreck factor, preserved across `DetachedArrival`).

## Offline Verification Evidence

- **Pure unit & catalog tests** (`tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs`): `U01–U18` + `W01` (all **57 stock** `Type=Projectile` definitions) + `W02` (Workshop edge archetypes from **224 audited Workshop** projectile INIs), `0 B` steady-state allocation across `10,000` cycles.
- **Isolated Harmony detours & IL guards** (`tests/SPEAR.Guns.Tests/ProjectileFuzeDetours.cs`, `Integration.cs`): `H01–H13` (`48` Guns hooks, `CheckedBody` mutation rejection on `Projectile.MoveProjectile`, pool gate reset, `GatedProximity` bullseye + trailing-target rejection + extended `40 m` airframe acceptance, `Timed` `FP=0` direct raycast + `FP>0` direct-before-airburst + `0.5*r` bounded sphere + exact-tie finalization, no second blast on armor-blocked air hits, no duplicate kill on already-notified air/weapon targets, unsorted closest-hit selection, and late CIWS wreck constant parity).
- **Full suite:** `51,940` main + `258` isolated detour Guns assertions + all SPEAR offline suites (`test-offline.ps1`) + `0` domain-naming leaks.

## Live In-Game Verification (Steam `[stable]` `0.9.3-261216b`, `SPEAR 0.35.0.0`, `48` Guns hooks, `0` patch/exception errors)

| Case | Scenario | Status |
| --- | --- | --- |
| `L01` | `GatedProximity` AA (`Ticonderoga` `Mk 45` `usn_cal_127mm` vs `Il-38` `[56]` with SAMs held) | **PASS** *(Live 2026-12-28: `gunsActive: true`, `patchedMethodCount: 48`, live `usn_cal_127mm` `GatedProximity` shells airborne with `isFuseActive: true`, `isProximityFuseActive: true`, `predictedTof: 7.69–11.19 s`, `OwnRoundTrackingRadar`, `Mk 45` `WS7` `600 → 588` with continuous hoist `ready: 17`, `0` patch/Guns errors; screenshots `031042_255.png`, `031156_969.png`)* |
| `L02` | `Timed` `FP=0` (`MPK-44` `AK-725` `wp_cal_57mm` vs `Oliver Hazard Perry` `FFG-7`) | **PASS** *(Live 2026-12-28: 32/32 sampled resolutions `fuzeMode: Timed`, `outcome: HitSurfaceUnit`, `blastzoneCreated: true`, `missMeters: 0.0`, `observedTof` matching `predictedTof` `6.65–6.78 s`, `sol → 1.0`, `0` zero-radius `SphereCast` errors; screenshot `031112_564.png`)* |
| `L04` | Low-freeboard surface target (`Ticonderoga` `Mk 45` `127 mm` vs `R-255` `Osa II`) | **PASS** *(Live 2026-12-28: event `[225] 01:25 HIT: 127mm of [1001] Ticonderoga CG-47 hits [7001] R-255`, `WS7: 580`, `WS8: 592`, zero waterline tunneling)* |
| `L05` | Late CIWS wreck timing (`SPEAR-Guns-01-LateHarpoon.ini`, `Ticonderoga` `WS9` Phalanx vs `RGM-84A`) | **PASS** *(Live 2026-12-28: `WS9` enabled at `88.75 s`, tracked `[22] RGM-84A` (`LocalTrack`, `OwnVisual`), fired exactly `48` rounds (`1550 → 1502`, total ammo `20000 → 19952`), intercepted `[230] 02:55`, ship undamaged, `113.2 FPS`; screenshot `031442_450.png`)* |
| `L06` | Saturation perf & error check (`69` simultaneous airborne shells) | **PASS** *(Live 2026-12-28: `65–113 FPS` across both missions, `exceptionCount: 0`, `patchErrorCount: 0`, `bridgeErrorCount: 0`. Post-QA fixes applied to `GunsProbe.cs` for `wp_pilot_d` `CiwsDamageFraction()` null guard, `_isLaunched` filtering, and 64-slot ring copy, and to `SPEAR-Guns-05-FuzeAndWreck.ini` changing `Trigger3` from `wp_ss-n-2c` to `R-255`'s actual `wp_ss-n-2`)* |

