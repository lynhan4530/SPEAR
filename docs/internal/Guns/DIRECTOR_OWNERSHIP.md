# Shared fire-control director ownership

**Shipped on `main` (`0.30.0.0`, `[stable]` beta).** [Implementation plan](PHASE_2_IMPLEMENTATION_PLAN.md) · [Source findings](SHARED_FIRE_CONTROL.md) · [Issue #25](https://github.com/lynhan4530/SPEAR/issues/25) · [PR #69](https://github.com/lynhan4530/SPEAR/pull/69)

## Architecture

- **Pure state machines** (`src/SPEAR.Guns/FireControl/`):
  - `DirectorLease.cs` — tracks gun and CIWS leases per physical director with deterministic canonical ordering (`WeaponSystem<N>` numeric suffix, then ordinal name), single-writer-per-tick locking, end-of-tick arbitration for simultaneous idle claims, read-only preview queries, native reconciliation, and provenance-checked release. Zero steady-state allocations.
  - `GunSplashLedger.cs` — fixed 64-slot ring buffer paired 1:1 with `WeaponSystemGun._pendingSplashes`, rejecting delayed splash credit when target or engagement generation changes (including `A → B → A`).
- **Runtime coordinator** (`src/SPEAR.Guns/Runtime/DirectorCoordinator.cs`):
  - `ConditionalWeakTable` tracking per physical `SensorSystem`, `ObjectBase`, `WeaponSystemCIWS`, and `WeaponSystemGun` (zero fleet polling, zero per-tick allocations).
  - Never writes CIWS leases into `_associatedTargets`, keeping `SPEAR.Radar` (`FireControlRadar.CalculateRawSensorContacts`) and `SPEAR.EW` (`EwPassiveIntercepts`) free of phantom tracks or warnings.
  - Always preserves `FireControl.HasAuthoredDirector` on the unfiltered `_vwp._associatedSensors` list so a busy director falls back to `Manual` (or an available optical backup), never a fictional integral director.
  - Snapshots launch-time `FireControlClass` onto both `CiwsFlight` and `CiwsDirectorState` so delayed/detached arrivals never acquire a channel or borrow a newer target's radar.
- **Harmony patches** (`src/SPEAR.Guns/Patches/`):
  - `DirectorReleasePatches.cs` — guards `EndEngageTask`, `ClearEngageTask`, `StopEngage`, `StopFire`, and `FreeSensors`; observes `FreeChannels`, `DropTarget`, `Disable`, and `LoadStateFromFile`.
  - `DirectorControlPatches.cs` — scopes `ObjectBase.OnFixedUpdate`, CIWS `alignToTarget`, `FireControl.Classify` (via caller scopes on `BeginEngagement`, `ResolveFireTick`, `CurrentHoldFireTargetRangeUnity`, `DebugAirGunState`, `GetPressFireTargetRangeUnity`, `PredictEngagementExpectedHits`), and `WeaponSystemGun` (`activatePreLaunchGuidance`, `OnUpdate`, `fire`, `CleanData`, `GetFireControlSensor`, `GetRoundTrackingSensor`, `CanObserveFallOfShot`, `PredictCombinedKillChance`).
  - `FiringLoop.cs` — extended in place (descending index order) to guard all three `ClearGuiding()` loops in `WeaponSystemCIWS.OnFixedUpdate` (rest, empty, reload).
  - `MountLifecycle.cs` — resets weapon director/splash state on `WeaponSystem.LoadStateFromFile`.

## Qualification & Invariants

- **Safe release** applies to all `WeaponSystemGun` and `WeaponSystemCIWS` call sites on all hulls. Launcher/hardpoint cancellation remains authoritative.
- **Exclusive single-target leasing** applies only to verified direct single-channel targeting radars: `SensorSystemRadar._type == RadarType.Targeting`, `_targetChannels == 1`, `!_isTargetTrackingSystem`, and `_targetTrackingSystems.Count == 0`.
- Multi-channel targeting radars (e.g., Ticonderoga), search/directed-search radars, delegated trackers, optical directors, and self-contained mounts (e.g., Phalanx Mk 15) retain native capacity behavior.
- Deferred gun requests retry cleanly in `DirectorCoordinator.AfterGunUpdate` without spamming `Enable()` on busy radars.
- Single-channel radars auto-enabled from OFF by dual guns preserve leases across spin-up (`IsSensorUsableOrWarming`: `_wasSetOn && !_requestDisable`), set `_isGuiding` / `_targetObject` immediately, and skip redundant `TryToAddTarget` while warming/active.
- Multi-channel gun splashes credit `origDirector._solution` only when `origDirector._targetObject` matches `gun._targetObject` (secondary-target splashes credit `gun._solution` locally); partial missile releases never overwrite `sensor._targetObject` while another live native missile still owns the director.

## Offline Verification

`dotnet run --project .\tests\SPEAR.Guns.Tests -c Release` passed:
- `DirectorLease + GunSplashLedger, 10,000 cycles: 0 B, 1 ms`
- `8 ledgers, 80,000 charges with warm report rows: 0 B, 11 ms`
- `Guns isolated detours passed (148 assertions)` (all 35 Harmony hooks installed, rolled back on conflict, reinstalled, and exercised end-to-end across safe release, order-independent arbitration, fictional-director fallback, optical backup, launch-time FC snapshot isolation, Tick-1 same-target preservation, out-of-arc CIWS release, dual-gun auto-enable spin-up on 1-ch radar, and gun target-change/disable/CleanData resets)
- `Guns accounting and installed IL passed (50939 assertions)` (includes mutation-rejection and branch-target label-preservation checks for all 9 director transpilers)

## Live In-Game QA (`0.30.0.0`, 2026-12-26)

Tested on Steam `[stable]` build `27444012` with 119 mods active via Keel `0.9.1` and the read-only QA-only probe `get_guns_report` (`tools/SPEAR.QA/GunsProbe.cs`). Startup verified `SPEAR 0.30.0.0`, `SPEAR.stable.bin` selected, `[Guns] Built-in active. Patch owner: com.spear.seapower.guns. Game methods patched: 35. Patch errors: 0.`, and **0 Guns/SPEAR errors** across the entire multi-mission matrix (only pre-existing EG inactive-bridge warning). Final FPS: `108.2 FPS` (`9.19 ms` avg / `23.58 ms` max).

| Scenario | Combination & Evidence (`get_guns_report` / UI / Combat Events) | Status |
| --- | --- | --- |
| D01 · Shared 1-ch CIWS pair, same target (`SPEAR-Guns-00-07-Shared.ini`) | Udaloy `WS10`+`WS11` on `Bass_Tilt 14`: both leased `[59] Il-38`, single writer `WeaponSystem10`, `Director` (`1.5`), `associatedTargets: []`. Both fired `82` rds (`2000 → 1918`, UI `7836 30mm`), clean release (`leaseActiveCount: 0`). Screenshot `035649_659.png`. | **PASS** |
| D02a · Shared 1-ch CIWS split (`SPEAR-Guns-00-10-Staggered.ini`) | Udaloy `WS11` held sole lease on `Bass_Tilt 14` (`[59] Il-38`, `Director 1.5`, `466` rds). `WS10` on `[60] Il-38` denied → **`Manual 0.45`** (not fictional `Director`), `187` rds, `associatedTargets: []`. Screenshot `035755_500.png`. | **PASS** |
| D02b · Opposite-beam disjoint 1-ch CIWS (`wp_ptg_tarantul` `"R-5"`) | `WS4`+`WS5` on `Bass_Tilt 5`: simultaneous opposite-beam engagement; `WS4 → [23] Il-38` held sole lease (`Director 1.5`), `WS5 → [178] Il-38` fell back to `Manual 0.45`, `associatedTargets: []`, clean release after kills. | **PASS** |
| D03 · Independent opposite-side 1-ch directors (`SPEAR-Guns-00-11-Udaloy-Beams.ini`) | Port `Bass_Tilt 14` (`WS10`+`WS11`, writer `WS10`, `Director 1.5`) and starboard `Bass_Tilt 15` (`WS12`+`WS13`, writer `WS12`, `Director 1.5`) operated simultaneously with zero cross-talk, `associatedTargets: []`. | **PASS** |
| D04 · Director OFF / ON live recovery (`SPEAR-Guns-00-11-Udaloy-Beams.ini`) | Turning `Bass_Tilt 14` & `15` OFF dropped `leaseActiveCount → 0` and all 4 AK-630s to `Manual 0.45`; turning them ON recovered `Director 1.5` across all 4 mounts (`WS10`+`WS11` on `14`, `WS12`+`WS13` on `15`) within `3 s`. | **PASS** |
| D05a · Legacy 1-ch targeting radar (`wp_bpk_kanin` `"Gremyashchiy"`) | `WS11`+`WS12` on `Drum_Tilt 7`: both leased `[120] Il-38`, single writer `WeaponSystem11`, `Director 1.0`, `associatedTargets: []`. | **PASS** |
| D05b · Optical-only light gun + Save/Load (`SPEAR-Guns-01-Partial.ini`) | `rn_ddg_bristol` `WS4` Oerlikon on `Optics`: optical gain `0.75`, zero fake radar leases on `Type909`/`Ikara_FCR`. Saved `qa_guns_p2_bristol.sav` at `1` loaded + `7` reserve, loaded cleanly, reloaded `7`, fired to `isEmpty: true, loadedAmmo: 0`, 0 errors. | **PASS** |
| B06 · Self-contained closed-loop CIWS (`PhalanxSwitch` & `Bunker-Hill-Beams`) | `usn_cg_ticonderoga` Mk 15 Block 0 stayed `ClosedLoop 1.5` (`1550 → 1339`), `SPG-62` untouched; `usn_cg_bunker_hill` Block 1 loaded/updated cleanly with 0 errors. | **PASS** |
| E01 · Mixed Gun + Missile Launcher on 1-ch `SPG-60` (`usn_ffg_oliver_hazard_perry`) | Fired 2 `RIM-66B`s (`MK92_FCS → [521]`, `SPG-60 SensorSystem5 → [534] / [366] Il-38`); `MK75` engaged `[362] Chilikin` on `SensorSystem8` (`solution: 1.0`). `order_cease_fire(clearAttackTasks=true)` cleared `MK75` + `SensorSystem8` while **`SPG-60` kept `isGuiding: true`, `[366] Il-38`, `[534] RIM-66B` 100% intact**. Screenshot `054103_071.png`. | **PASS** |
| E02a · Multi-channel conventional guns (`SPEAR-Guns-00-14-Mk45.ini` & `00-01-Quiet.ini`) | Ticonderoga `WS7` single-gun 20-round burst at 4 nm landed **17 / 20 hits (85%)** (`SPQ-9` + `WS7` `solution: 1.0`, `051716_488.png`). Dual `WS7`+`WS8` simultaneously shared `SPY-1A` (16-ch) + `SPQ-9` (2-ch) on `[72] Chilikin` with both mounts at `solution: 1.0`. | **PASS** |
| E02b · 1-ch conventional gun pair auto-enable from OFF + `A → B` switch (`wp_bpk_udaloy`) | Turned `Kite_Screech 13` OFF, ordered `WS8`+`WS9` AK-100 on `[70] Chilikin`: radar auto-enabled (`isOn: true, isGuiding: true, solution: 1.0`), BOTH `WS8`+`WS9` kept lease (`leaseActiveCount: 2`, writer `WS8`, `solution: 1.0`). Switched mid-flight (`pendingSplashes: 3` each) from `[70] → [71]`: `Kite_Screech` dropped `[70]`, reset `solution: 1.0 → 0.8`, both guns reset `1.0 → 0.0` rejecting stale splashes, then climbed cleanly back to `solution: 1.0` on `[71]`. Screenshot `055425_470.png`. | **PASS** |
| E02c · Moving shooters vs. fast-crossing surface targets (`SPEAR-Guns-00-01-Quiet.ini`) | Moving `Ticonderoga` (`16–20 kts` maneuvering, `SPQ-9` + `SPY-1A`, `solution: 1.0`) vs. crossing enemy `Udaloy` (`24.3 kts`, `090°`, `~3.8 nm`): **21 direct 127mm hits** (`77.8%` damage, speed `24.3 → 10.0 kts`). Moving `Udaloy` (`20–22 kts`, 1-ch `Kite_Screech 13`, `leaseActiveCount: 2`, `solution: 1.0`) vs. crossing `MPK-44` corvette (`28.0 kts`, `090°`, `~3.6 nm`): **68 direct 100mm hits** + secondary explosion (`249.4%` damage, sinking). Screenshot `061053_050.png`. | **PASS** |
| E03a · Mixed Gun + CIWS on 1-ch `Bass_Tilt 5` (`wp_ptg_tarantul`, Gun → CIWS) | `WS3` AK-176 held `Bass_Tilt 5` (`[343] Chilikin`, `solution: 1.0`); `WS4` AK-630 engaged `[364] Il-38` in `Manual 0.45`. On `order_cease_fire` for AK-176, `[343]` cleared and **`WS4` immediately recovered `Director 1.5`** on `[364]`. | **PASS** |
| E03b · Mixed CIWS + Gun on 1-ch `Bass_Tilt 6` (`wp_mpk_grisha3`, CIWS → Gun) | `WS7` AK-630 held `Bass_Tilt 6` (`[43] Il-38`, `Director 1.5`); `WS6` AK-725 deferred cleanly (`resolvedDirectorSection: ""`). On kill of `[43]`, **`AK-725` automatically recovered `Bass_Tilt 6`** (`resolvedDirectorSection: "SensorSystem6"`, `solution: 0.895` / `0.8`) with no re-order. | **PASS** |

### Manual QA Sign-Off

All 5 recommended scenarios above plus moving surface engagements have been verified live on Steam `[stable]` and approved for merge to `main` in PR #69.
