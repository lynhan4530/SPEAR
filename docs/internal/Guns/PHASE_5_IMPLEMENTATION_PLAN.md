# Phase 5 · Shell Trajectory, Fuze Gates & Late CIWS Wreck Validation (G8) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix the confirmed vanilla `[stable]` `Projectile` collision-sweep, timed-fuze, duplicate-resolution, and pool-reset defects discovered by forensic audit while preserving valid native trajectory interpolation, fuze-mode separation, and late CIWS wreck mechanics, backed by offline unit/detour/catalog suites and read-only live QA validation telemetry.

**Architecture:** A pure, zero-allocation domain model (`ProjectileFuzeModel.cs` in `src/SPEAR.Guns/FireControl/`) owns fuze-gate straddle logic, step-bounded sweep margins, relative CPA miss distance (`u ∈ [0, 1]`), and late-wreck boundary evaluation. A runtime coordinator (`ProjectileCoordinator.cs` in `src/SPEAR.Guns/Runtime/`) binds private `Projectile` fields once via `FieldRefAccess`, executes closest-hit collision resolution and fixed-ring QA telemetry (`0 B` steady-state), and is wired by surgical Harmony hooks in `ProjectileFuzePatches.cs` (one `CheckedBody`-guarded transpiler on `Projectile.MoveProjectile`, one prefix on `Projectile.IsInsideFuzeGate`, and two lightweight postfixes on `Projectile.fire` and `Projectile.ProcessCollision`).

**Tech Stack:** C# (.NET Standard 2.1 / .NET Framework 4.8 test host), Unity 2022.3 Mono (`UnityEngine.PhysicsModule`), BepInEx 5.4.21, Harmony 2.2 (`CheckedBody` IL guards), `SPEAR.Guns` standalone offline test suite (`tests/SPEAR.Guns.Tests`), read-only `SPEAR.QA` probe (`tools/SPEAR.QA/GunsProbe.cs`).

**Spec:** [GUNS_ROADMAP.md](GUNS_ROADMAP.md) (Phase 5 · G8, Case H), [GUNS_SOURCE_REVIEW.md](GUNS_SOURCE_REVIEW.md) (§G8), [GUNS_DISCOVERY_AND_ANALYSIS.md](GUNS_DISCOVERY_AND_ANALYSIS.md#gap-register), [Issue #72](https://github.com/lynhan4530/SPEAR/issues/72).

---

## Global Constraints

- **Zero cross-pillar project references:** `src/SPEAR.Guns/` must compile standalone with zero assembly references to `SPEAR.Core`, `SPEAR.Radar`, `SPEAR.EW`, `SPEAR.Seeker`, or `SPEAR.CEC` (`tests/SPEAR.Guns.Tests` compiles it standalone).
- **Domain naming only:** Never use `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, file names, config keys, log tags, or UI labels (enforced by `.\scripts\test-offline.ps1`).
- **Zero steady-state allocations & main-thread only:** All per-fixed-step projectile collision, CPA, and telemetry paths must allocate `0 B` in steady state (no LINQ, no closures, no heap allocations per tick; fixed-capacity ring buffer for telemetry).
- **Single transpiler owner per game method:** Never stack a second transpiler on any method; guard `Projectile.MoveProjectile` with `CheckedBody.Read` + `CheckedBody.Site` + `CheckedBody.Require` and a mutation-rejection test.
- **Validation-first conservatism (G8 exit criterion):** Fix only confirmed, reproducible vanilla defects; retain native `GunBallistics` / `Projectile` trajectory interpolation, native sea-return (`FuzeType.Proximity`), native `1.0 s` muzzle-safety proximity arming, native `GatedProximity` aim-point self-destruct (coupled to `GunFireControlModel.AaShellRules`), and native CIWS late-wreck (`0.4 s` / `0.2 s` / `1.5×` / `0.5×` blast) physics untouched.
- **No ExtendedGuidance support, no stock INI edits, no blanket damage/lethality rebalancing.**
- **Target game build:** Steam `[stable]` `Seapower-Scripts.dll` (MVID `7da4c45c-2757-44ce-89cf-877006fe8545`, SHA-256 `ADC9A5677D2B3CDA087E66E38050E65DAED14445D2B37B533F5F9937E90F8A74`).

---

## 1. Forensic Source Audit Findings (Steam `[stable]` `Seapower-Scripts.dll`)

### 1.1 Confirmed Vanilla Defects to Fix

Audited `.game-ref/stable/Seapower-Scripts/Seapower/` (`Projectile.cs`, `GunBarrel.cs`, `GunBallistics.cs`, `GunFireControlModel.cs`, `GunSurfaceHitModel.cs`, `AmmunitionParameters.cs`, `WeaponCollisionGate.cs`, `PhysicsUtils.cs`, `WeaponSystemCIWS.cs`, `WeaponBase.cs`, `Blastzone.cs`, `ProjectileManager.cs`, `GameFixedUpdater.cs`, `GameTime.cs`) plus all **57 stock** and **224 installed Workshop** `Type=Projectile` INI records (**281 total**).

| ID | Location (`[stable]`) | Confirmed Defect & Root Cause | Player-Visible Failure | Surgical Fix |
| --- | --- | --- | --- | --- |
| `D1` | `Projectile.cs:488–514` | **Sweep lag & missing final step:** `vector3 = _currentPos - dir * 1f`, then `maxDistance = Mathf.Max(vector2.magnitude, 1f)`. Because `stepLen <= 1.0 u` (`67.2 m`) for 100% of naval shells at `1×–10×` TC (`12–15 u/s × 0.0167–0.0333 s = 0.20–0.50 u`), `vector3 + maxDistance * dir` ends at `_currentPos` and **never sweeps `(_currentPos, _newPos]`** (and for `stepLen > 1.0 u`, still stops `67.2 m` short of `_newPos`). `WeaponCollisionGate.SphereForNextStep` (`L494`) has the same `num8` lag. | (a) **GatedProximity aim-point blind zone:** On the tick `num >= TOF`, `_aimPositionReached = true; _newPos = aimPos`, the cast stops `15–30 m` short at `_currentPos`, and `flag3 = true` (`L564–567`) immediately self-destructs the shell — even a 0-error dead-center `usn_cal_76mm` / `usn_cal_127mm` / `wp_cal_76mm` bullseye misses whenever `_currentPos` is `> FuzeProximityDistance` (`1–3 m`) short of `aimPos`. (b) **Waterline hull tunneling:** Descending shells crossing `y = 0` skip low-freeboard hulls between `_currentPos` and `_newPos` and splash in water (`L610`). | Set `backMargin = ComputeSweepBackMargin(_isAirTarget, fixedDeltaTime)` (`0.05 u` surface, `Clamp(1500 * dt * 0.0148809375f, 0.1f, 1.0f)` air), `sweepOrigin = _currentPos - dir * backMargin`, **`maxDistance = backMargin + stepLen`** (reaches exact `_newPos`), and pass `(sweepOrigin, _newPos)` to `WeaponCollisionGate.SphereForNextStep`. Clamp proximity CPA `u ∈ [0, 1]` so freshly gated fuzes never retroactively hit targets already passed behind `_currentPos`. |
| `D2` | `Projectile.cs:496–515, 655–660` | **Timed fuze broken sweeps & non-straddle timing:** (a) Stock `wp_cal_57mm`, `usn_cal_40mm`, `usn_cal_35mm` (+ 2 Workshop) set `FuzeMode=Timed` with `FuzeProximityDistance=0` (`# requires direct impact to roll`). On the burst tick, `num10 = 0`, `vector2 = Vector3.zero`, running a degenerate `SphereCastNonAlloc(radius=0, dir=0)`. (b) Stock `wp_cal_100mm_cm5` (`3 m`), `usn_cal_5in25` (`1 m`), `nv_cal_57mm` (`0.5 m`) (+ 1 Workshop) set `vector2 = dir * 0.25*r` then `maxDistance = Max(0.25*r, 1f) = 1.0 u` (**`67.2 m` forward tube** past burst point!) while `L533` skips distance filtering. (c) `IsInsideFuzeGate` checks `|dt - T*| <= 0.5*h`, which can fire early on the tick before `T*` (clamping `t = 1.0`) or fire twice on boundary ties. | Contact-timed AA shells (`AK-725` 57 mm, 40 mm Bofors, 35 mm) lose hit detection on their burst tick; burst-timed shells (`100 mm CM-5`, `5"/25`) sweep a 67.2 m forward tube ahead of the burst and misreport miss distance. | (a) `IsInsideFuzeGate` for `Timed` triggers strictly on the single straddle step `prevDt < T* && dt >= T*` (exact `t ∈ (0, 1]`; verified exact across `30/60 Hz` adaptive switches via `GameFixedUpdater.cs:15–16`). (b) On burst tick with `FuzeProximityDistance <= 0`: run direct-impact raycast to `burstPoint` (never zero-radius SphereCast). (c) With `FuzeProximityDistance > 0`: check direct-impact raycast to `burstPoint` first, else short airburst SphereCast `[burstPoint - 0.25*r*dir, burstPoint + 0.25*r*dir]` with **`maxDistance = 0.5f * r`** (never `1f`) and strict `ClosestPoint` distance `<= r * 67.200066f`. |
| `D3` | `Projectile.cs:813–817` | **Second blast / duplicated damage on armor-blocked air hit:** For `FuzeType.Impact` (`_proximityFuse == false`), `L467` sets `_createBlastzone = true`. When `ProcessCollision` hits an `IsAirUnit` whose armor zeroes damage (`num2 <= 0f`), `L816` returns early **without clearing `_createBlastzone = false`**. Next tick (`L376`), `new Blastzone(this, _newPos).CreateExplosion()` fires a full explosion blastzone anyway. | Armor-blocked impact shell on an aircraft/helicopter still spawns a full `Blastzone` explosion on the next tick (direct violation of G8 *"at most one intended terminal resolution; no second blast or duplicated damage"*). | Postfix on `Projectile.ProcessCollision`: whenever the resolved hit entity is `IsAirUnit` or `isWeapon()`, enforce `_createBlastzone = false`. |
| `D4` | `Projectile.cs:518–546, 801–1099` | **Same-tick duplicate kill credit & unsorted PhysX buffer:** (a) When Shell 1 downs an `IsAirUnit` or intercepts a `WeaponBase`, `_externalDestructionNotified` becomes `true`, but the collider stays active until the target's `OnFixedUpdate`. Shell 2 in the same tick still executes `ProcessCollision`, duplicating `_killScore`, `RecordProjectileHitUnit/Weapon`, `"SplashedTrack"` / `"PlayerInterceptedWeapon"` alerts, and `_ciwsHitsTaken`. (b) `Physics.RaycastNonAlloc` / `SphereCastNonAlloc` return colliders in undefined order, yet `L518` `break`s on the first arbitrary hit. | Rapid salvos / twin mounts double-credit kills, score, and alerts; overlapping colliders can resolve against a farther object instead of the closest valid hit. | Skip `IsAirUnit` / `isWeapon()` colliders with `IsDestroyed || _externalDestructionNotified` (never skipping sinking surface ships/subs/land units). Scan all `0..num7-1` hits (`0 B` scalar loop) and select the single minimum-miss (proximity/timed) or minimum-distance (raycast) valid collider before calling `ProcessCollision` once. |
| `D5` | `Projectile.cs:204–255` + `ProjectileManager.cs:40–62` | **Stale `_collisionGate` on pooled projectile reuse:** `Projectile.fire()` resets `_createBlastzone`, `_blastzoneCreated`, `_hitShip`, etc., but never resets `_collisionGate = WeaponCollisionGate.Request.None` (unlike `CIWS.cs:378` and `WeaponBase.cs:3208`). Because `ProjectileManager.OnFixedUpdate` recycles destroyed shells *before* `TaskforceManager.OnFixedUpdate` (`GameFixedUpdater.cs:15–17`), a shell recycled and re-fired on tick `N` inherits the old shell's staged overlap sphere miles away. | Recycled shell can skip collision on its first armed tick (`WeaponCollisionGate.IsOpen == false`). | Postfix on `Projectile.fire()`: reset `_collisionGate = WeaponCollisionGate.Request.None`. Also bypass `WeaponCollisionGate.IsOpen` on the single `Timed` burst tick and the single `GatedProximity` final aim-point tick so a mid-flight TC jump can never drop the decisive tick. |

### 1.2 Verified Valid Native Systems to Retain & Validate (Do Not Alter)

1. **Trajectory interpolation vs. `GunBallistics` tables (`Projectile.cs:389–455`, `GunBallistics.cs`):**
   - `GunBallistics.TrySolveSurface` integrates quadratic drag to produce `(elevationRad, TOF, impactAngleRad)`. `Projectile.MoveProjectile` interpolates XZ linearly (`Lerp(start, aim, t/TOF)`) and Y parabolically to apex then quadratically down (`Lerp(maxHeight, aim.y, s^2)`). For air targets (`TrySolveAir`), Y uses `Lerp + 0.5*g*t*(TOF - t)`.
   - **Agreement:** Both surface and air shells arrive at **exact `aim`** at **exact `t = TOF`**.
   - **Documented residual difference:** Linear XZ interpolation uses mean horizontal speed `R/TOF` rather than per-frame drag deceleration, so live terminal horizontal speed is slightly higher (and terminal impact angle slightly shallower) than `FireTable._impactAngleRad`. Retaining native interpolation preserves zero-drag-integration frame performance while matching `TOF` and aim point exactly.
2. **Fuze mode separation & sea-return (`AmmunitionParameters.cs:1636–1646`, `Projectile.cs:562–591`, `GunFireControlModel.cs:85–99`):**
   - `Impact` (`FuzeProximityDistance=0`), `Proximity` (ungated, sea-return below `WAVE_HEIGHTS[seaState] + 3.05 m`, `+5 s` post-aim self-destruct), `GatedProximity` (armed within `|t - TOF| <= FuzeGate`, no sea-return, aim-point self-destruct matched to `GunFireControlModel.AaShellRules.SelfDestructAtAimPoint`), and `Timed` (`T* = TOF + N(0, FuzeGate)`).
   - `1.0 s` muzzle-safety proximity arming (`FlightClock - _birthTime > 1.0`) is historically realistic (400–925 m arming) and matched to `GunFireControlModel.ProximityArmingDelayS = 1f`.
3. **Late CIWS wreck physics (`WeaponSystemCIWS.cs:1586–1706`, `WeaponBase.cs:666–685`, `Blastzone.cs:1457–1464`, `CiwsBallistics.cs:232–236, 499–511`):**
   - `tti >= 0.4 s` & `dmg >= 1.0× HP` → clean kill (`InterceptAirTarget`, no wreck).
   - `0.2 s <= tti < 0.4 s` & `1.0× HP <= dmg < 1.5× HP` → `_isCiwsWreck = true` (`MissileDebrisFire`), carries into hull with `0.5×` blastzone warhead factor (replacing `1 - 0.3 * clamp01(dmg/hp)`).
   - `0.2 s <= tti < 0.4 s` & `dmg >= 1.5× HP` → wreck shredded (`InterceptAirTarget`).
   - `tti < 0.2 s` & `dmg >= 1.5× HP` → too late to shred (`ShredCarryTimeS`), wreck still impacts with `0.5×` blastzone factor.
   - `AttackingState` / `WeaponSystemCIWS.PredictCombinedKillChance` uses `CiwsBallistics.StopChance` with the exact same `0.4 s` / `0.2 s` / `1.5×` constants, and `SPEAR.Guns` `DetachedArrival` preserves all wreck transitions. **Retain 100% native; validate end-to-end.**

---

## 2. Multi-Pass Forensic Logic-Trap Register

| # | Trap / Edge Case | Safeguard |
| --- | --- | --- |
| 1 | `GatedProximity` retroactively hitting a target `50 m` behind `_currentPos` when the fuze gate opens | Clamp proximity CPA parameter `u` strictly to `[0f, 1f]` (relative velocity already moves head-on targets into `u ∈ [0, 1]`). |
| 2 | `Timed` fuze (`wp_cal_57mm`, `usn_cal_40mm`, `usn_cal_35mm`) with `FuzeProximityDistance == 0` running degenerate `SphereCast(0, 0)` | Branch explicitly on `fuzeProximityDistance > 0f`: contact-timed shells run direct-impact raycast to `burstPoint`; airburst-timed shells check direct-impact raycast first, then short `0.5f * r` SphereCast centered on `burstPoint`. |
| 3 | `Timed` burst `T* <= 0` or adaptive `30 Hz ↔ 60 Hz` / TC step change skipping straddle | `IsTimedBurstStep(dt, prevDt, burstTime)`: triggers when `(prevDt < burstTime && dt >= burstTime)` OR `(prevDt <= 0 && burstTime <= 0 && dt >= 0)`; `prevDt = dt - fixedDeltaTime` is exact per `GameFixedUpdater` order. |
| 4 | Non-convex `MeshCollider` throwing PhysX warning on `Collider.ClosestPoint` | Helper `SafeClosestPoint(Collider, Vector3)`: uses `collider.bounds.ClosestPoint(p)` when `collider is MeshCollider mc && !mc.convex`, else `collider.ClosestPoint(p)`. |
| 5 | `SphereCast` initial overlap returning `hit.distance == 0 && hit.point == Vector3.zero` | Resolve contact point via `SafeClosestPoint(hit.collider, referencePos)` identically to vanilla `L744`, preventing false `0`-origin distances. |
| 6 | Skipping sinking surface vessels (`IsDestroyed == true`) causing shells to pass through hulls | Destroyed-target skip applies **strictly** to `ob.IsAirUnit || ob.isWeapon()`, never to `Vessel`, `Submarine`, or `LandUnit`. |
| 7 | `MoveProjectile` transpiler breaking local variable liveness or branch labels (`L547 float magnitude = vector2.magnitude`) | Anchor exact IL span (`IsInsideFuzeGate` call to `_state != State.ToBeDestroyed` check), verify no live local from the replaced span is read downstream via `CheckedBody.Read`/`Site`/`Require`, and pin with mutation-rejection test `H01`. |
| 8 | Mid-flight TC jump causing stale `WeaponCollisionGate` sphere to drop the single decisive `Timed` or final `GatedProximity` tick | Bypass `WeaponCollisionGate.IsOpen` on the single `Timed` burst step (`isTimedBurst`) and the single final aim-point step (`aimJustReached`), keeping the Burst gate active on all ordinary mid-flight steps. |
| 9 | `NaN` / zero-length step (`_newPos == _currentPos`, e.g., clamped aim tick or zero `fixedDeltaTime`) causing `NaN` direction or division by zero | Guard `stepLen > 1e-5f` fallback to `forward` (or `Vector3.forward`) and `fixedDeltaTime > 1e-5f` in all pure math helpers. |
| 10 | QA telemetry ring buffer allocating or leaking `Projectile` references | Store value-type `struct ProjectileResolutionRecord` in a fixed `64`-slot ring buffer (strings/primitives only — zero retained `Projectile` or `ObjectBase` references; `0 B` steady-state allocations). |

---

## Review Focus

The five implied failure modes most likely to bite players in real missions (each pinned to a dedicated test in the tasks below):

1. **Zero-error `GatedProximity` bullseye missing on final tick under `1×` and `5×` TC:** A `usn_cal_76mm` or `usn_cal_127mm` shell arriving at `_aimPos` where `_currentPos` is `15–30 m` short of `_aimPos` must sweep all the way to `_aimPos` *before* aim-point self-destruct, never dropping targets inside `(_currentPos, _aimPos]` (`Task 1: U04, U06`, `Task 3: H03`).
2. **Retroactive proximity detonation behind the shell when a gate opens:** A `GatedProximity` shell that already passed an aircraft `40 m` ago outside its gate must NOT detonate on that trailing aircraft when `IsInsideFuzeGate` flips `true` on the next tick (`Task 1: U08`, `Task 3: H04`).
3. **Contact-timed AA shells (`wp_cal_57mm`, `usn_cal_40mm`, `usn_cal_35mm`) vs. burst-timed shells (`wp_cal_100mm_cm5`, `usn_cal_5in25`):** Contact-timed shells (`FuzeProximityDistance == 0`) must never issue a zero-radius zero-direction SphereCast and must keep direct-impact detection right up to `burstPoint`; burst-timed shells must never sweep a `67.2 m` forward tube past `burstPoint` (`Task 1: U02, U03, U07`, `Task 3: H05`, `Task 4: W01`).
4. **Second blast on armor-blocked air hits & double kill credit on rapid salvos:** An impact shell blocked by aircraft armor must never trigger a follow-up `Blastzone` on the next tick, and a second shell hitting an already-notified (`_externalDestructionNotified`) aircraft or missile in the same fixed step must be skipped with zero duplicate score/alerts (`Task 2: H06, H07`, `Task 3: H08`).
5. **Pooled projectile stale collision gate & late CIWS wreck continuity:** A projectile recycled from `_pooledProjectiles` on the same tick must start with `WeaponCollisionGate.Request.None`, and late CIWS wreck transitions (`0.4 s` / `0.2 s` / `1.5×` / `0.5×` blast, including `DetachedArrival` hits) must remain 100% consistent with vanilla (`Task 1: U12–U16`, `Task 2: H02`, `Task 3: H09`).

---

## 3. Complete Test Case Matrix

### A. Pure Unit Tests (`tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs`)

| ID | Category | Scenario & Assertions |
| --- | --- | --- |
| `U01` | Fuze Gate | `Impact` and ungated `Proximity` (`fuzeGateSeconds < 0`): `IsInsideFuzeGate` always returns `true`. |
| `U02` | Timed Gate | `Timed` straddle across `1×` (`dt=0.0167`), `30 Hz` (`0.0333`), `20×` (`0.0667`), and adaptive step-size jump: triggers on **exact 1 tick** (`prevDt < T* && dt >= T*`) with `t ∈ (0, 1]`, never early, never twice, including exact tie `dt == T*` and `T* <= 0`. |
| `U03` | Timed Sweep | `ComputeTimedBurstSweep`: when `proxDist <= 0` → `UseSphereCast == false`, direct raycast to `burstPoint`; when `proxDist > 0` → `UseSphereCast == true`, `MaxDistance == 0.5f * proxDist` (strictly `< 1.0 u` for all stock radii, never `67.2 m`!). |
| `U04` | Sweep Span | `ComputeFlightSweep`: for `1×`, `30 Hz`, `5×`, `20×`, and `stepLen > 1.0 u`, `sweepOrigin + dir * maxDistance == newPos` to `< 1e-5` (zero lag at `_newPos`!), and surface `backMargin == 0.05f`, air `backMargin == Clamp(1500 * dt * 0.0148809375f, 0.1f, 1.0f)`. |
| `U05` | Gated Gate | `GatedProximity` (`FuzeGate = 0.25 s` / `0.20 s`): returns `false` outside `[TOF - gate, TOF + gate]`, returns `true` inside, and uses `Max(gate, 0.5 * dt)` floor under large TC steps. |
| `U06` | CPA Head-On | `ComputeStepProximityMissM`: head-on Mach 3 missile (`1000 m/s`) crossing a `915 m/s` shell at `u* = 0.25` with `1.5 m` lateral offset → returns `u* ∈ [0, 1]` and `missM ≈ 1.5 m <= 2.0 m` (accepted even though `T1` is behind `_currentPos`!). |
| `U07` | CPA Stationary | `ComputeStepProximityMissM`: stationary/slow target at `aimPos` (`u* = 1.0`) with `0 m` and `2.5 m` lateral miss → exact `0 m` / `2.5 m`, `burstPos` on segment `[_currentPos, _newPos]`. |
| `U08` | CPA Trailing | `ComputeStepProximityMissM`: target already passed `40 m` behind `_currentPos` when fuze gate opens → clamped `u = 0` yields `missM >= 40 m > proxRadius` (strictly rejected!). |
| `U09` | CPA NaN/Zero | Zero-length step (`_newPos == _currentPos`), zero `fixedDeltaTime`, `NaN`/`Infinity` inputs → finite safe fallback, zero `NaN` propagation. |
| `U10` | Hit Selection | `IsBetterCandidate`: prefers smaller `missM` for proximity/timed and smaller `distance` for raycast regardless of input order (fixes unsorted PhysX buffer). |
| `U11` | Terminal Rules | `ShouldSkipDestroyedEntity`: skips `IsDestroyed || _externalDestructionNotified` for `AirUnit` and `WeaponBase`; returns `false` for `Vessel`, `Submarine`, and `LandUnit` (sinking hulls remain solid). |
| `U12` | Late Wreck | `EvaluateCiwsWreckOutcome`: `tti = 0.50 s` & `dmg/hp = 1.0` → `CleanKill` (`wreck=false`, `intercept=true`). |
| `U13` | Late Wreck | `tti = 0.30 s` (`0.2 <= tti < 0.4`) & `dmg/hp = 1.1` → `WreckCarriesIn` (`wreck=true`, `intercept=false`, `blastFactor=0.5f`). |
| `U14` | Late Wreck | `tti = 0.30 s` & `dmg/hp = 1.5` → `WreckShredded` (`wreck=false`, `intercept=true`). |
| `U15` | Late Wreck | `tti = 0.15 s` (`< 0.2`) & `dmg/hp = 2.0` → `UnshreddableWreck` (`wreck=true`, `intercept=false`, `blastFactor=0.5f`). |
| `U16` | Wreck Damage | `ComputeBlastDamageMultiplier`: intact `dmg=0` → `1.0f`; damaged non-wreck `dmg/hp = 0.5` → `0.85f`, `dmg/hp = 0.99` → `0.703f`; flagged `_isCiwsWreck` → `0.5f`. |
| `U17` | Trajectory | Analytical surface & air `MoveProjectile` formula vs `GunBallistics` arrival time: exact `aim` arrival at `t == TOF` across `5 km`, `12 km`, `20 km` surface and `3 km`, `6 km` air profiles; documents expected linear-XZ horizontal velocity residual. |
| `U18` | Perf | `10,000` iterations of `ProjectileFuzeModel` + `ProjectileTelemetryBuffer` allocate **`0 B`**. |

### B. Isolated Harmony Detours, IL Guards & Catalog Sweeps (`tests/SPEAR.Guns.Tests/ProjectileFuzeDetours.cs`)

| ID | Category | Scenario & Assertions |
| --- | --- | --- |
| `H01` | IL Guard | `ProjectileMoveCollisionPatch` (`Projectile.MoveProjectile`) passes `CheckedBody.Read` against `[stable]` `Seapower-Scripts.dll`, preserves all branch labels and exception regions, leaves zero dead/broken locals, and throws on mutated IL. |
| `H02` | Pool Reset | `ProjectileFireResetPatch` (`Projectile.fire` postfix) resets non-`None` `_collisionGate` back to `WeaponCollisionGate.Request.None` on reused pooled projectiles. |
| `H03` | Gate Detour | `ProjectileFuzeGatePatch` (`Projectile.IsInsideFuzeGate` prefix) executes live through Harmony for `Impact`, `Proximity`, `GatedProximity`, and `Timed` straddle (including `prevDt < T* && dt >= T*` single-tick firing). |
| `H04` | Sweep Detour | Full `ResolveFlightCollisionStep` with injected offline test probe delegate (`CollisionProbeOverride`) verifies: (a) `GatedProximity` final tick sweeps all the way to `_newPos = aimPos` and bypasses `WeaponCollisionGate`; (b) trailing target `40 m` behind `_currentPos` is rejected by `u ∈ [0, 1]`. |
| `H05` | Timed Detour | `ResolveFlightCollisionStep` with `CollisionProbeOverride`: (a) `wp_cal_57mm` (`FuzeProximityDistance == 0`) issues direct raycast to `burstPoint` (never SphereCast); (b) `wp_cal_100mm_cm5` (`FuzeProximityDistance = 3 m`) issues SphereCast with `maxDistance == 0.5f * r` (`~0.0223 u`), never `1.0 u`. |
| `H06` | No 2nd Blast | `ProjectileProcessCollisionGuardPatch` (`Projectile.ProcessCollision` postfix): impact shell hitting an armored `IsAirUnit` where `num2 <= 0f` clears `_createBlastzone = false`; hitting a `Vessel` preserves `_createBlastzone = true`. |
| `H07` | No Dup Kill | `ResolveFlightCollisionStep` with two colliders (`AirUnit` or `WeaponBase` already `_externalDestructionNotified = true` + valid live collider): skips already-notified entity and resolves strictly against live entity (or none if only notified entity present). |
| `H08` | Closest Hit | `ResolveFlightCollisionStep` with unsorted mock hit array `[far: 20m, close: 2m]`: selects `close: 2m` for both raycast and proximity modes. |
| `H09` | Wreck Regression | Existing Phase 1 `DetachedArrival` + `ResolveFireTick` late-wreck checks remain green; zero regressions across Phases 1–4 (`SPEAR.Guns.Tests` + `test-offline.ps1`). |
| `W01` | Stock Sweep | Sweep all **57 stock** `Type=Projectile` parameter combinations (`Impact`, `Proximity`, `GatedProximity`, `Timed FP=0`, `Timed FP>0`): verify every single shell produces valid finite sweep geometry, valid fuze gate, and zero `NaN`s at `1×`, `5×`, and `20×` TC. |
| `W02` | Workshop Edge | Sweep Workshop edge archetypes (`FP=0` Timed, `FP=15m` ungated Proximity, `FG=1.0s` GatedProximity, `MV=1800 m/s` high-velocity, `MV=416 m/s` slow howitzer): all finite, zero `NaN`s, zero `67.2 m` timed tubes. |

### C. Live In-Game QA Verification Scenarios (Case H — Steam `[stable]` via `SeaPowerAgyMCP` + `GunsProbe`)

| ID | Scenario | Checks via `GunsProbe` (`projectiles` + `incomingWeapons`) & `DM` logs |
| --- | --- | --- |
| `L01` | `GatedProximity` AA (`usn_cg_ticonderoga` `MK45` `usn_cal_127mm` & `usn_ffg_oliver_hazard_perry` `MK75` `usn_cal_76mm` vs incoming aircraft/AShM at `1×` & `5×` TC) | Shells sweep to `aimPos`, proximity bursts resolve with valid `missM <= FP`, zero second blasts, zero duplicate alerts/scores, `observedTof ≈ predictedTof`. |
| `L02` | `Timed` AA (`wp_bpk_kanin` / `AK-725` `wp_cal_57mm` `FP=0` & `wp_cal_100mm_cm5` `FP=3m` vs air target) | `wp_cal_57mm` resolves direct hits without degenerate SphereCast; `wp_cal_100mm_cm5` airbursts strictly within `3 m` of `burstPoint` (no `67 m` ghost hits); single burst per shell. |
| `L03` | Ungated `Proximity` sea-return vs `GatedProximity` (`nv_cal_100mm` / `wp_cal_57mm_zsu` vs sea-skimmer vs `usn_cal_76mm`) | Ungated `Proximity` triggers sea-return (`TestSeaReturn`); `GatedProximity` does not prematurely detonate on waves. |
| `L04` | Impact surface & armored air (`MK45` surface fire on low-freeboard hull + impact shell on air target) | Zero waterline tunneling on final descending step; armor-blocked air impact produces `0` follow-up `Blastzone` explosions. |
| `L05` | Late CIWS wreck validation (`SPEAR-Guns-01-LateHarpoon.ini` / Phalanx vs Harpoon & Mach 2+ AShM) | Distinct outcomes logged & observed via probe: clean early kill (`>= 0.4 s`), damaging wreck (`< 0.4 s`, `_isCiwsWreck=true`, `0.5×` blast), shredded wreck (`0.2–0.4 s`, `>= 1.5× HP`), intact hit. |
| `L06` | Saturation perf & regression (`SPEAR.QA` perf snapshot + Phases 1–4 smoke) | Zero Guns/Harmony errors, `0 B` steady-state overhead from projectile hooks, no FPS drop under multi-gun AA salvo + CIWS saturation. |

---

## 4. Implementation Tasks

### Task 1: Pure Domain Model — `ProjectileFuzeModel` & `ProjectileTelemetryBuffer`

**Files:**
- Create: `src/SPEAR.Guns/FireControl/ProjectileFuzeModel.cs`
- Create: `tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs`
- Modify: `tests/SPEAR.Guns.Tests/Program.cs` (invoke `ProjectileFuzeTests();` in `Main`)

**Interfaces:**
- Consumes: nothing (zero Unity/SeaPower runtime calls; pure primitives + `System` only).
- Produces:
  - `internal enum FuzeModeKind { Impact, Proximity, GatedProximity, Timed }`
  - `internal enum CiwsWreckOutcome { Intact, CleanKill, WreckCarriesIn, WreckShredded, UnshreddableWreck }`
  - `internal readonly struct SweepPlan` (`float BackMarginUnity`, `float MaxDistanceUnity`, `bool UseSphereCast`, `float SphereRadiusUnity`, `float TimedLerpT`, `bool BypassCollisionGate`)
  - `internal readonly struct ProximityCpaResult` (`float StepT`, `float MissMeters`, `bool WithinRadius`)
  - `internal struct ProjectileResolutionRecord` (`int ProjectileId`, `string AmmoName`, `FuzeModeKind FuzeMode`, `double PredictedTof`, `double ObservedTof`, `float MissMeters`, `string Outcome`, `bool BlastzoneCreated`, `float TimeCompression`)
  - `internal sealed class ProjectileTelemetryBuffer` (`const int DefaultCapacity = 64`, `void Record(in ProjectileResolutionRecord rec)`, `int CopyRecent(ProjectileResolutionRecord[] dest)`, `void Clear()`)
  - `internal static class ProjectileFuzeModel`:
    - `const float MetersPerUnity = 67.200066f;`
    - `const float UnityPerMeter = 0.0148809375f;`
    - `const float SurfaceBackMarginUnity = 0.05f;`
    - `const float AirClosingAllowanceMs = 1500f;`
    - `const float ImpactCarryTimeS = 0.4f;`
    - `const float ShredCarryTimeS = 0.2f;`
    - `const float WreckDestructionHealthMult = 1.5f;`
    - `static bool IsInsideFuzeGate(FuzeModeKind mode, float fuzeGateSeconds, float elapsedS, float fixedDeltaTime, double toTargetTime, float fuzeTimingError)`
    - `static float ComputeTimedLerpT(float elapsedS, float fixedDeltaTime, double toTargetTime, float fuzeTimingError)`
    - `static float ComputeSweepBackMargin(bool isAirTarget, float fixedDeltaTime)`
    - `static SweepPlan PlanFlightSweep(FuzeModeKind mode, bool isAirTarget, bool gateActive, bool aimJustReached, float stepLenUnity, float fixedDeltaTime, float elapsedS, double toTargetTime, float fuzeTimingError, float fuzeProximityDistanceUnity)`
    - `static ProximityCpaResult ComputeStepProximityMissM(float curX, float curY, float curZ, float newX, float newY, float newZ, float hitX, float hitY, float hitZ, float tgtVelX, float tgtVelY, float tgtVelZ, float fixedDeltaTime, float fuzeProximityDistanceUnity)`
    - `static bool IsBetterCandidate(bool compareByMiss, float candidateMetric, float currentBestMetric)`
    - `static bool ShouldSkipDestroyedEntity(bool isAirUnit, bool isWeapon, bool isDestroyed, bool externalDestructionNotified)`
    - `static CiwsWreckOutcome EvaluateCiwsWreckOutcome(bool isWeaponTarget, float damageTaken, float targetHealth, float timeToImpactS)`
    - `static float ComputeBlastDamageMultiplier(float damageTaken, float damageFraction, bool isCiwsWreck)`

- [ ] **Step 1: Write failing unit tests `U01–U18` in `tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs` and wire `ProjectileFuzeTests();` into `tests/SPEAR.Guns.Tests/Program.cs`**

Include exact assertions for every row `U01–U18` in the Test Case Matrix (timed straddle across `1×/30Hz/20×/adaptive`, `maxDistance == backMargin + stepLen`, `Timed FP=0` raycast vs `Timed FP>0` `0.5*r` spherecast, head-on Mach 3 CPA accepted, trailing `40 m` CPA rejected, `NaN`/zero guards, unsorted candidate selection, air/weapon vs vessel destroyed skip, all 4 CIWS late-wreck outcomes + blast damage multipliers, analytical `MoveProjectile` vs `TOF` arrival check, and `0 B` steady-state allocation check using `GC.GetAllocatedBytesForCurrentThread()`).

- [ ] **Step 2: Run offline Guns test build to confirm compilation fails (types not yet created)**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: FAIL with missing `ProjectileFuzeModel` / `FuzeModeKind` / `ProjectileTelemetryBuffer` symbols.

- [ ] **Step 3: Implement `src/SPEAR.Guns/FireControl/ProjectileFuzeModel.cs`**

Keep zero Unity/SeaPower dependencies (`using System;` only). Implement `IsInsideFuzeGate` with exact `prevDt = elapsedS - dt` straddle (`(prevDt < burstTime && elapsedS >= burstTime) || (prevDt <= 0.0 && burstTime <= 0.0 && elapsedS >= 0.0)`), `PlanFlightSweep` setting `BypassCollisionGate = isTimedBurst || aimJustReached`, `ComputeStepProximityMissM` clamping `stepT` strictly to `[0f, 1f]`, and `ProjectileTelemetryBuffer` as a fixed `64`-slot overwrite ring buffer with `0 B` steady-state recording.

- [ ] **Step 4: Run `SPEAR.Guns.Tests` to verify `U01–U18` pass**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS (`U01–U18` green, `0 B` allocation confirmed, existing Phases 1–4 tests still green).

- [ ] **Step 5: Commit Task 1**

```bash
git add src/SPEAR.Guns/FireControl/ProjectileFuzeModel.cs tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs tests/SPEAR.Guns.Tests/Program.cs
git commit -m "feat(guns): add pure projectile fuze, sweep CPA, and late wreck domain model"
```

---

### Task 2: Runtime Coordinator — `ProjectileCoordinator` & Lifecycle Wiring

**Files:**
- Create: `src/SPEAR.Guns/Runtime/ProjectileCoordinator.cs`
- Modify: `src/SPEAR.Guns/GunsPlugin.cs` (call `ProjectileCoordinator.VerifyBindings()` in `Initialize` and `ProjectileCoordinator.Clear()` in `Shutdown`)
- Modify: `tests/SPEAR.Guns.Tests/SPEAR.Guns.Tests.csproj` (add `<Reference Include="UnityEngine.PhysicsModule" HintPath="$(ManagedDir)\UnityEngine.PhysicsModule.dll" />`)

**Interfaces:**
- Consumes: `ProjectileFuzeModel`, `FuzeModeKind`, `SweepPlan`, `ProximityCpaResult`, `ProjectileTelemetryBuffer`, `ProjectileResolutionRecord` (from Task 1); `SeaPower.Projectile`, `SeaPower.AmmunitionParameters`, `SeaPower.WeaponCollisionGate`, `SeaPower.PhysicsUtils`, `SeaPower.GameTime`, `SeaPower.ObjectBase`.
- Produces:
  - `internal static class ProjectileCoordinator`:
    - `internal delegate bool CollisionProbeDelegate(Projectile p, in SweepPlan plan, Vector3 sweepOrigin, Vector3 sweepDir, Vector3 targetPos, out RaycastHit bestHit, out float burstMissM, out Vector3 burstPos);`
    - `internal static CollisionProbeDelegate? CollisionProbeOverride;` *(offline detour test seam; `null` in live runtime)*
    - `internal static void VerifyBindings()`
    - `internal static void Clear()`
    - `internal static void OnProjectileFired(Projectile projectile)` *(resets `_collisionGate = WeaponCollisionGate.Request.None`)*
    - `internal static bool EvaluateIsInsideFuzeGate(Projectile projectile, float elapsedS)`
    - `internal static void ResolveFlightCollisionStep(Projectile projectile, float elapsedS, bool gateActive)` *(replaces `Projectile.MoveProjectile` lines 487–546; executes sweep planning, `WeaponCollisionGate` staging/check, PhysX raycast/spherecast or `CollisionProbeOverride`, closest valid candidate selection skipping already-notified air/weapon entities, sets `_burstMissM`/`_burstPos`/`_newPos`/`_state = ToBeDestroyed`, invokes `ProcessCollision` once)*
    - `internal static void GuardPostProcessCollision(Projectile projectile, RaycastHit actualHit)` *(clears `_createBlastzone = false` whenever hit entity is `IsAirUnit` or `isWeapon()`, and records terminal telemetry)*
    - `internal static int CopyRecentResolutions(ProjectileResolutionRecord[] dest)` *(read-only snapshot API for `tools/SPEAR.QA/GunsProbe.cs`)*

- [ ] **Step 1: Add `UnityEngine.PhysicsModule` reference to `tests/SPEAR.Guns.Tests/SPEAR.Guns.Tests.csproj`**

Add `<Reference Include="UnityEngine.PhysicsModule" HintPath="$(ManagedDir)\UnityEngine.PhysicsModule.dll" />` right after `UnityEngine.CoreModule`.

- [ ] **Step 2: Implement `src/SPEAR.Guns/Runtime/ProjectileCoordinator.cs`**

Key implementation rules:
- Bind every private `Projectile` field once via `AccessTools.FieldRefAccess<Projectile, T>` (`_currentPos`, `_newPos`, `_sweepOrigin`, `_burstPos`, `_burstMissM`, `_collisionGate`, `_createBlastzone`, `_state`, `_raycastParams`, `_fuzeTimingError`, `_fireTime`, `_aimPositionReached`) and `ProcessCollision` via `AccessTools.MethodDelegate<Action<Projectile, RaycastHit>>` so `VerifyBindings()` fails fast if any game symbol drifts and runtime calls allocate `0 B`.
- Implement `SafeClosestPoint(Collider col, Vector3 refPos)`: if `col is MeshCollider mc && !mc.convex` return `col.bounds.ClosestPoint(refPos)`; else `col.ClosestPoint(refPos)`.
- In `ResolveFlightCollisionStep(Projectile p, float elapsedS, bool gateActive)`:
  - Compute `step = newPos - curPos`, `stepLen = step.magnitude`, `dir = stepLen > 1e-5f ? step / stepLen : (p._projectileInstance?._object != null ? p._projectileInstance._object.transform.forward : Vector3.forward)`.
  - Detect `aimJustReached = p._isAirTarget && AimPositionReachedRef(p) && elapsedS >= p._toTargetTime && (elapsedS - dt) < p._toTargetTime`.
  - Call `ProjectileFuzeModel.PlanFlightSweep(...)`.
  - Stage `WeaponCollisionGate.SphereForNextStep` using the exact sweep segment `[sweepOrigin, sweepEnd]` (never the lagged vanilla `Mathf.Max(stepLen, 1f)`).
  - For `Timed` with `UseSphereCast == true` (`FuzeProximityDistance > 0`): set `burstPoint = Vector3.Lerp(curPos, newPos, plan.TimedLerpT)`, `NewPosRef(p) = burstPoint`; first check direct-impact raycast along `[curPos - backMargin*dir, burstPoint]` (if direct hit found, `_burstMissM = 0f`, `_burstPos = bestHit.point`), else run `SphereCastNonAlloc(burstPoint - dir * 0.25f * r, r, dir, burstPoint, ref raycastParams, 0.5f * r, -131073)` filtering strictly by `(SafeClosestPoint(col, burstPoint) - burstPoint).magnitude * 67.200066f <= r * 67.200066f` and selecting minimum `missM`.
  - For `Timed` with `UseSphereCast == false` (`FuzeProximityDistance <= 0`): set `burstPoint = Vector3.Lerp(curPos, newPos, plan.TimedLerpT)`, `NewPosRef(p) = burstPoint`, run direct-impact raycast along `[curPos - backMargin*dir, burstPoint]`, selecting minimum `hit.distance`.
  - For all other cases (`!gateActive` raycast or `Proximity`/`GatedProximity` SphereCast): run with `sweepOrigin = curPos - dir * plan.BackMarginUnity`, `maxDistance = plan.MaxDistanceUnity` (`backMargin + stepLen`); filter `"col_missile_proximity"`, own `_launchPlatform`, `"//coll_test"`, and `ShouldSkipDestroyedEntity`; for proximity/gated-proximity compute `ComputeStepProximityMissM` (`u ∈ [0, 1]`), reject if `!WithinRadius`, select minimum `missM` (or minimum `hit.distance` for raycast).
  - Invoke `ProcessCollision(p, bestHit)` once and set `StateRef(p) = Projectile.State.ToBeDestroyed`.
- Wire `ProjectileCoordinator.VerifyBindings()` and `ProjectileCoordinator.Clear()` in `src/SPEAR.Guns/GunsPlugin.cs`.

- [ ] **Step 3: Build `SPEAR.Game` and run `SPEAR.Guns.Tests` to confirm clean compilation and binding verification**

Run: `dotnet build .\src\SPEAR.Game\SPEAR.Game.csproj -c Release; dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: Both build and pass cleanly with zero warnings/errors.

- [ ] **Step 4: Commit Task 2**

```bash
git add src/SPEAR.Guns/Runtime/ProjectileCoordinator.cs src/SPEAR.Guns/GunsPlugin.cs tests/SPEAR.Guns.Tests/SPEAR.Guns.Tests.csproj
git commit -m "feat(guns): add ProjectileCoordinator for exact sweep, timed burst, and blast guards"
```

---

### Task 3: Surgical Harmony Patches (`ProjectileFuzePatches`) + Isolated Detour & IL-Guard Suite

**Files:**
- Create: `src/SPEAR.Guns/Patches/ProjectileFuzePatches.cs`
- Create: `tests/SPEAR.Guns.Tests/ProjectileFuzeDetours.cs`
- Modify: `tests/SPEAR.Guns.Tests/Integration.cs` (add `ProjectileMoveCollisionPatch` IL verification & mutation rejection to `CheckInstructions()`)
- Modify: `tests/SPEAR.Guns.Tests/Program.cs` (call `ProjectileFuzeDetours();` inside `Detours()` child process)

**Interfaces:**
- Consumes: `ProjectileCoordinator` (from Task 2), `CheckedBody` (`src/SPEAR.Guns/Patches/CheckedBody.cs`), `PillarHooks` (`[HarmonyPatch]`).
- Produces:
  - `[HarmonyPatch(typeof(Projectile), nameof(Projectile.fire), new[] { typeof(Vector3), typeof(Vector3) })]` → `ProjectileFireResetPatch.Postfix(Projectile __instance)`
  - `[HarmonyPatch(typeof(Projectile), "IsInsideFuzeGate", new[] { typeof(float) })]` → `ProjectileFuzeGatePatch.Prefix(Projectile __instance, float dt, ref bool __result)`
  - `[HarmonyPatch(typeof(Projectile), nameof(Projectile.MoveProjectile))]` → `ProjectileMoveCollisionPatch.Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)` *(guarded by `CheckedBody.Read` + `CheckedBody.Site` + `CheckedBody.Require`; replaces ONLY the collision block from right after `flag2` assignment through `ProcessCollision` + `_state = ToBeDestroyed` + loop end, preserving all incoming labels and downstream `if (_state != State.ToBeDestroyed)` branch)*
  - `[HarmonyPatch(typeof(Projectile), "ProcessCollision", new[] { typeof(RaycastHit) })]` → `ProjectileProcessCollisionGuardPatch.Postfix(Projectile __instance, RaycastHit actualHit)`

- [ ] **Step 1: Inspect exact IL of `Projectile.MoveProjectile` in `[stable]` `Seapower-Scripts.dll`**

Run a one-line offline check (or inspect via `SPEAR.Guns.Tests` / `ilspycmd -il`) to confirm exact local indices for `num` (elapsedS) and `flag2`, exact anchor sites (`IsInsideFuzeGate`, `ProcessCollision`, `_state`), and verify `vector2`/`magnitude` liveness after the replaced span before writing the transpiler.

- [ ] **Step 2: Write failing detour & IL-guard tests `H01–H09` in `tests/SPEAR.Guns.Tests/ProjectileFuzeDetours.cs` and wire into `Integration.cs` & `Program.cs`**

Include exact tests for:
- `H01`: `ProjectileMoveCollisionPatch.Transpiler` succeeds on stock `[stable]` IL, produces valid balanced stack/labels, and throws on mutated IL (`CheckedBody` rejection).
- `H02`: `Projectile.fire` resets dirty `_collisionGate` (`new Request(7, 99)`) back to `WeaponCollisionGate.Request.None`.
- `H03`: `Projectile.IsInsideFuzeGate` live Harmony prefix handles `Impact`, `Proximity`, `GatedProximity`, and `Timed` straddle across `1×/30Hz/20×`.
- `H04`: `ResolveFlightCollisionStep` with `CollisionProbeOverride` proves `GatedProximity` final tick sweeps to `_newPos = aimPos` with `BypassCollisionGate == true`, and rejects a `40 m` trailing target behind `_currentPos`.
- `H05`: `ResolveFlightCollisionStep` proves `wp_cal_57mm` (`FP=0`) uses direct raycast (`UseSphereCast == false`) and `wp_cal_100mm_cm5` (`FP=3m`) uses `MaxDistanceUnity == 0.5f * r` (`< 0.03 u`, never `1.0 u`).
- `H06`: `ProjectileProcessCollisionGuardPatch` clears `_createBlastzone = false` when hit entity is `IsAirUnit` (armor-blocked case) and preserves `_createBlastzone = true` on `Vessel`.
- `H07`: `ResolveFlightCollisionStep` skips already-notified (`_externalDestructionNotified = true`) `AirUnit` / `WeaponBase` colliders while keeping destroyed `Vessel` hulls solid.
- `H08`: `ResolveFlightCollisionStep` picks minimum-distance / minimum-miss hit from unsorted multi-collider hit array `[far, close]`.
- `H09`: Phase 1 `DetachedArrival` late-wreck regression check + full existing `SPEAR.Guns.Tests` pass.

- [ ] **Step 3: Implement `src/SPEAR.Guns/Patches/ProjectileFuzePatches.cs`**

Follow the exact `CheckedBody` pattern from `DirectorControlPatches.cs` and `FiringLoop.cs`. Keep `ProjectileMoveCollisionPatch.Transpiler` strictly scoped to the collision sweep block (`IsInsideFuzeGate` result → `ResolveFlightCollisionStep(this, num, flag2)` → branch directly to `if (_state != State.ToBeDestroyed)`). Preserve all labels on the first replaced instruction via `Labels(code[0]).AddRange(...)`.

- [ ] **Step 4: Run `SPEAR.Guns.Tests` to verify `U01–U18` and `H01–H09` pass**

Run: `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`
Expected: PASS (both main process and `--detours` child process exit 0 with all assertions green).

- [ ] **Step 5: Commit Task 3**

```bash
git add src/SPEAR.Guns/Patches/ProjectileFuzePatches.cs tests/SPEAR.Guns.Tests/ProjectileFuzeDetours.cs tests/SPEAR.Guns.Tests/Integration.cs tests/SPEAR.Guns.Tests/Program.cs
git commit -m "feat(guns): patch Projectile fuze gate, sweep geometry, pool reset, and blast guard"
```

---

### Task 4: Full Stock (57) & Workshop Edge Catalog Sweep Tests (`W01–W02`)

**Files:**
- Modify: `tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs` (add `W01` full stock catalog table + `W02` Workshop edge archetypes)

**Interfaces:**
- Consumes: `ProjectileFuzeModel` (`IsInsideFuzeGate`, `PlanFlightSweep`, `ComputeStepProximityMissM`, `EvaluateCiwsWreckOutcome`).
- Produces: zero-external-file deterministic sweep covering all 57 stock `Type=Projectile` definitions (exact `FuzeMode`, `FuzeProximityDistance`, `FuzeGate`, `MuzzleVelocity`) and the Workshop edge archetypes audited from the 224 installed Workshop projectile INIs.

- [ ] **Step 1: Add `W01` (all 57 stock projectiles) and `W02` (Workshop edge archetypes) to `tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs`**

Assert for every single entry at `dt ∈ { 0.0166667f, 0.0333333f, 0.0666667f }`:
- `PlanFlightSweep` produces finite `BackMarginUnity > 0`, finite `MaxDistanceUnity > 0`, and never `>= 1.0f` for `Timed` airburst (`FP > 0`).
- Every `Timed` (`FP == 0`) entry (`wp_cal_57mm`, `usn_cal_40mm`, `usn_cal_35mm`, Workshop) produces `UseSphereCast == false`.
- Every `GatedProximity` entry reaches exact `_newPos` on its final tick (`BackMarginUnity + stepLen == MaxDistanceUnity` and `BypassCollisionGate == true`).
- `IsInsideFuzeGate` triggers on exact 1 tick for every `Timed` shell across `TOF ∈ { 1.5, 4.0, 12.0 }`.

- [ ] **Step 2: Run full offline verification suite (`.\scripts\test-offline.ps1`)**

Run: `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test-offline.ps1`
Expected: PASS across ALL SPEAR offline test suites + domain-naming compliance check + CEC table generation check.

- [ ] **Step 3: Commit Task 4**

```bash
git add tests/SPEAR.Guns.Tests/ProjectileFuzeTests.cs
git commit -m "test(guns): add full 57-stock and Workshop projectile fuze sweep tests"
```

---

### Task 5: Read-Only `SPEAR.QA` Telemetry Extension (`GunsProbe`) & Manual QA Mission (`SPEAR-Guns-05-FuzeAndWreck.ini`)

**Files:**
- Modify: `tools/SPEAR.QA/GunsProbe.cs` (append read-only `activeProjectiles`, `recentProjectileResolutions`, and `incomingWeapons` wreck-state fields via reflection onto `ProjectileCoordinator.CopyRecentResolutions`, `ProjectileManager._activeProjectiles`, and live `WeaponBase` objects)
- Create: `tests/manual/SPEAR-Guns-05-FuzeAndWreck.ini` (playable Sea Power v2.0.0 manual QA mission exercising GatedProximity `MK45`/`MK75`, Timed `AK-725` `57 mm` / `CM-5`, ungated Proximity sea-return, low-freeboard surface target, and late CIWS wreck engagement)

**Interfaces:**
- Consumes: `ProjectileCoordinator.CopyRecentResolutions` (from Task 2), `ProjectileManager.Instance._activeProjectiles`, `WeaponBase._isCiwsWreck`, `WeaponBase.CiwsDamageFraction()`, `WeaponBase._ciwsDamageTaken`, `WeaponBase._externalDestructionNotified`.
- Produces: Extended JSON payload from `invoke_mod_probe` (`SPEAR.QA` `guns` probe) with `projectiles` (active count + recent terminal records) and `weapons` (live `WeaponBase` wreck & damage fractions) — strictly read-only, zero game state mutation.

- [ ] **Step 1: Extend `tools/SPEAR.QA/GunsProbe.cs` with read-only projectile and wreck telemetry**

Add reflection lookup for `SPEAR.Guns.ProjectileCoordinator.CopyRecentResolutions` and live scan of `Singleton<ProjectileManager>.Instance._activeProjectiles` + active `WeaponBase` objects (`_isCiwsWreck`, `_ciwsDamageTaken`, `CiwsDamageFraction()`, `_externalDestructionNotified`). Return alongside existing `units` payload so Phases 1–4 probe consumers remain 100% backward compatible.

- [ ] **Step 2: Build `tools/SPEAR.QA/SPEAR.QA.csproj` to confirm zero build errors**

Run: `dotnet build .\tools\SPEAR.QA\SPEAR.QA.csproj -c Release`
Expected: PASS.

- [ ] **Step 3: Author `tests/manual/SPEAR-Guns-05-FuzeAndWreck.ini` following `seapower-mission-maker` v2.0.0 schema and `sea-power-manual-qa` guidelines**

Include clean, isolated test lanes (daylight calm sea + sea-state lane for sea-return check):
- Blue `usn_cg_ticonderoga` (`MK45` GatedProximity `usn_cal_127mm` + `MK15` Phalanx CIWS) & `usn_ffg_oliver_hazard_perry` (`MK75` GatedProximity `usn_cal_76mm`)
- Red `wp_bpk_kanin` / `wp_sk_koni` (`AK-725` Timed `wp_cal_57mm` `FP=0`) + incoming Red anti-ship missiles & aircraft + low-freeboard surface target for waterline check.

- [ ] **Step 4: Commit Task 5**

```bash
git add tools/SPEAR.QA/GunsProbe.cs tests/manual/SPEAR-Guns-05-FuzeAndWreck.ini
git commit -m "feat(qa): add projectile fuze and CIWS wreck probe telemetry and manual QA mission"
```

---

### Task 6: Multi-Pass Forensic Audit, Shipped Spec Doc, Packaging & Local Deploy

**Files:**
- Create: `docs/internal/Guns/SHELL_FUZE_AND_WRECK_VALIDATION.md` (shipped Phase 5 spec recording architecture, invariants, analytical trajectory-vs-prediction explanation, offline/live evidence)
- Modify: `docs/internal/Guns/README.md` (mark Phase 5 shipped and link `SHELL_FUZE_AND_WRECK_VALIDATION.md` & `PHASE_5_IMPLEMENTATION_PLAN.md`)
- Modify: `CHANGELOG.md` (concise player-facing entry under current release notes)

**Interfaces:**
- Consumes: All artifacts from Tasks 1–5.
- Produces: Verified Release build + packaged `dist\SPEAR`, deployed DLL + QA mission to local Steam Sea Power, live QA results (`L01–L06`), and PR ready for user manual QA review (do NOT merge until user approves manual QA).

- [ ] **Step 1: Run multi-pass forensic audit per `.agents/rules/forensic-audit.md`**

Perform 2 distinct convergence passes across:
1. Math/units/bounds/NaN (`ProjectileFuzeModel.cs` — `67.200066f`, `0.0148809375f`, `u ∈ [0, 1]`, `Timed` straddle, `0 B` alloc).
2. Lifecycle/resets/IL/seams (`ProjectileCoordinator.cs`, `ProjectileFuzePatches.cs`, `GunsPlugin.cs`, pool reuse, `CheckedBody` mutation rejection, zero conflict with `SPEAR.Seeker` / `SPEAR.EW` / AWC).

- [ ] **Step 2: Run full offline verification & package build**

Run (solo, never concurrently):
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test-offline.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-package.ps1
```
Expected: All offline suites pass, zero domain-naming violations, `dist\SPEAR` builds cleanly with version parity.

- [ ] **Step 3: Deploy locally and run live QA matrix (`L01–L06`) via `SeaPowerAgyMCP` (`spear-live-qa`)**

Copy `dist\SPEAR\SPEAR.Game.dll` (and `SPEAR.stable.bin` if applicable per loader layout) + `tests/manual/SPEAR-Guns-05-FuzeAndWreck.ini` to Steam Sea Power, execute live `L01–L06` checks, and record exact metrics/screenshots in `docs/internal/Guns/SHELL_FUZE_AND_WRECK_VALIDATION.md`.

- [ ] **Step 4: Write `docs/internal/Guns/SHELL_FUZE_AND_WRECK_VALIDATION.md`, update `docs/internal/Guns/README.md` & `CHANGELOG.md`, and commit**

```bash
git add docs/internal/Guns/SHELL_FUZE_AND_WRECK_VALIDATION.md docs/internal/Guns/README.md CHANGELOG.md
git commit -m "docs(guns): document shell fuze, sweep integrity, and late CIWS wreck validation (#72)"
```

- [ ] **Step 5: Push feature branch (`feat/guns-shell-fuze-validation`) and open PR referencing `#72`**

Per repo rules: open PR with full summary + test table + manual QA deliverable (`SPEAR-Guns-05-FuzeAndWreck.ini`), and **hold merge until the user confirms manual QA passed**.
