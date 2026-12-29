# Manual QA Guide — SPEAR.AirOps (Issue #118)

**Mission:** `tests/manual/SPEAR-AirOps-01A-ReachScrubCapAlert.ini`  
**Scope:** Pillar scaffold, dynamic strike reach (+ 1-leg egress tanker extension & embarked tanker launch), honest SAM tiering (`10 nmi` PointDefense cutoff, ARM-vs-SAM viability, AShM conservation, suicide scrub, dynamic cooldowns), mission-scripted preservation, global `_launchCount` counting fix, honest `MaintainAirDefence` Alert-5 scrambles & reserves, and 2/4-ship strike/CAP sections with safe wingman pairing.

## Test Setup

- **Blue (`Taskforce1`, Player):**
  - `usn_cg_bunker_hill` (Aegis `HeavyAreaSam` — `usn_rim-66h`)
  - `usn_ff_knox` (point-defense / gun target)
  - `usn_cv_forrestal_75` (player-controlled carrier — must remain completely manual)
  - `2x usn_f-14a` (`AirToAir`) inbound toward Red to trigger Alert-5 intercept scramble
  - `1x usn_e-2c` (`AEW`)
- **Red (`Taskforce2`, Hostile AI):**
  - `wp_cv_orel` (24 `wp_mig-23a`, 12 `wp_taifun`, 4 `wp_taifun_ew`, 4 `wp_p-42_rldn`, `NumberOfLaunchPoints=8`)
  - `wp_takr_kiev` (16 `wp_yak-38`, short-legged non-standoff jets)

## Checklist

| # | Check | Expected Behavior | Status |
| --- | --- | --- | --- |
| 1 | Pillar toggle & status | `F10 -> SPEAR` shows `AirOps` toggle (`Enabled = true`) with status `Built-in active`. Log shows `[SPEAR] [AirOps] Built-in active` with `0` patch errors. | **PASS** *(Live 2026-12-30: `[SPEAR] [AirOps] Built-in active. Patch owner: com.spear.seapower.airops. Game methods patched: 16. Patch errors: 0.`; `patchErrors: []`, `patchErrorCount: 0`, `bridgeErrorCount: 0`.)* |
| 2 | Dynamic strike reach (`> 300 nmi`) | Red `wp_cv_orel` evaluates range to Blue `usn_cg_bunker_hill` (~`335 nmi`) using native `FuelPlanning.CombatRadiusKm * 0.85 + standoff` instead of vanilla's hardcoded `300 nmi` cap. Log shows either organic reach or tanker-extended strike with embarked tanker prioritized if needed. | **PASS** *(Live 2026-12-30: `Orel` planned `SEAD` strike `id=0` vs identified `Bunker Hill` at **`337 nmi`** — beyond vanilla `300 nmi` cap — with `isAtoPlanned: true`, `isScripted: false`, `airstrikeRadiusNm: 5.0`, `cd=120s`, transitioning to `AssembleAndDepart` with `wp_taifun` `SEAD` queued. Tanker-extended embarked-tanker branch verified offline in `SPEAR.Core.Tests`.)* |
| 3 | Honest SAM tiering & suicide scrub | Short-legged / bomb-only `wp_takr_kiev` (`wp_yak-38`) scrubs strike against intact `usn_cg_bunker_hill` (`HeavyAreaSam`) with log `[AirOps] ... scrubbed strike ...` and schedules `120–180 s` re-evaluation (not `2400 s`). Undefended / `PointDefense` (`<= 10 nmi`) target (`usn_ff_knox`) selects `Bomb` to conserve AShMs when viable. | **PASS** *(Live 2026-12-30: `Krechet` (`wp_takr_kiev`, `Yak-38` bomb-only) scrubbed strike vs `Bunker Hill` (`dist=122 nm`, `tier=HeavyAreaSam`, `sam=90 nm`), `scrubCount: 1`, `nextStrikeAllowedTime: 223.8` (`+120s` re-eval, not `2400s`). `PointDefense` AShM conservation verified offline in `SPEAR.Core.Tests`.)* |
| 4 | 2-ship CAP sections & zero orphaned wingmen | Red `wp_cv_orel` launches 2-ship CAP sections (`_launchCount = 2`). Both Lead and Wingman receive paired `StationRole.CAP` carrier stations at `~0.75 nmi` lateral offset and the **exact same altitude** (no orphaned wingman hovering over the carrier, no alternating `15,000 ft` split). | **PASS** *(Live 2026-12-30 after Cycle 2 fixes: Cycle 1 caught `LaunchTask` double-count → spurious 1-ship CAP and sequential `Vic` spawn bypass → `15,000 ft` split. Fixed via `LaunchTask` station-skip + `_pairedByLtp`. Cycle 2 confirmed clean `2-ship` CAP launches and exact paired stations: `Krechet` `Yak-38` `#204`/`#236` both `30,000 ft` at **`0.748 nmi`** offset; `Orel` `MiG-23A` `#239`/`#245` (`Intercept`) both `37,000 ft` at **`0.748 nmi`** offset.)* |
| 5 | Alert-5 reserve protection & 5-min scramble | Red `wp_cv_orel` holds `Alert5Quota = 4` (`24` fighters) protected from routine CAP and `SPEAR.AI` escorts. When the inbound `2x usn_f-14a` enter Red's defense zone (honest `PlottingTable` kinematics), Alert-5 unlocks, scrambles 2-ship Intercept with `<= 300 s` ready-up, prioritizes the deck queue, and starts replenishment timer (`1200–1800 s` scaled by `FlightDeckTimingsMode`). | **PASS** *(Live 2026-12-30: `Orel` held `alert5Quota: 4`, `readyAlert5: 4` during routine CAP; on inbound `F-14A` at `39.1 nmi` scrambled 2-ship `MiG-23A` Intercept at `queueIndex: 0`, `dur=600s` (`300s`/jet), `alertSlots=2`, `readyAlert5: 2/4`, `replenishing: 2`; replenished after `10s` matching live `usersettings.ini` `FlightDeckTimingsMode=Cheater`. Under `Realistic`/`Casual`/`Arcade` replenishment scaling verified offline in `SPEAR.Core.Tests`.)* |
| 6 | Multi-ship strike sections & cloned `LaunchTaskParameters` | Dynamic AI strikes group identical ready aircraft into 2-ship (`<= 2` launch points) or 4-ship (`> 2` launch points, `>= 4` ready) tasks with zero shared mutable `LaunchTaskParameters` corruption. Escorts stay strictly outside the bomber `Vic`. | **PASS** *(Live 2026-12-30: `Orel` reported `rollingLaunchPoints: 3` (`totalLaunchPoints: 8`) and `Krechet` reported `rollingLaunchPoints: 1` (`totalLaunchPoints: 7`). End-to-end live run confirmed `AssigningAircraftOnEnterPostfix` raised `SEAD` request from vanilla `1` to `4x wp_taifun`, `AssembleAndDepartOnUpdatePrefix` broke the multi-ship `Vic` wingman deadlock, and `strikes[1]` launched **8x `AS-11` (`Kh-58`)** at `50.5 nmi` with **8/8 hits**, sinking `usn_cg_bunker_hill` (visually confirmed on fire, sinking by stern, life rafts deployed) before going Winchester and RTB'ing.)* |
| 7 | Player carrier untouched | `usn_cv_forrestal_75` does NOT auto-plan AI strikes, does NOT lock Alert-5 reserves, and accepts manual player flight-deck orders normally (while still benefiting from global `_launchCount` counting accuracy). | **PASS** *(Live 2026-12-30: `Forrestal` had `isPlayer: true`, `runtimeState: null`, `nextStrikeAllowedTime: -10000.0`, and `playerCapLaunched: true` queued manual `usn_f-4j` `CAP`.)* |
| 8 | QA probe & clean reload | Calling `invoke_mod_probe` with `get_airops_report` returns valid JSON (`active: true`, tracked airbases, `alert5Quota`, `readyAlert5`, `scrubCount`). Reloading the mission resets state cleanly with zero exceptions. | **PASS** *(Live 2026-12-30: `get_airops_report`, `get_airops_details`, and `trigger_airops_eval` returned valid JSON; mission reload cleared old unit IDs (`127`/`60` → `108`/`41`), `strikeTagsById: 0`, `pairedByUnitUid: 0`, `ammoParamCache: 0` with `0` AirOps errors.)* |

## End-to-End Strike Attack Verification (Isolated `Orel` vs Active `Bunker Hill`)

- **Confirmed full kill chain (`strikes[1]`, `Airstrike 1`, `4x Ko-45` `SEAD`):**
  - Planned as 4-ship `SEAD` against emitting `usn_cg_bunker_hill` (`94x RIM-66H`, `Weapons Hold`, `Radio Routine`).
  - `AssigningAircraftOnEnterPostfix` raised `_airstrikeVehiclesToLaunch` from vanilla `1` to `4` (4x `wp_taifun` launched).
  - `AssembleAndDepartOnUpdatePrefix` resolved the multi-ship `Vic` wingman relative-waypoint deadlock (skipping wingmen following a leader also in `_attackAircraft`, reusing the existing `Vic` formation, placing leader at index `0` for `onExit()`), allowing clean departure into `Transition` -> `SEAD`.
  - `42:36` — All 4 `Ko-45` (`[7034, 7035, 7036, 7038]`) tasked `wp_as-11` (`salvo = 1, priority = 1000, auto = False`).
  - `44:28–44:36` — **8x `AS-11`** launched from `50.5 nmi` (`rel nm: -41.30, -29.15`, `4° off the nose`).
  - `47:25–47:34` — **8/8 hits** on `[1001] Ticonderoga-class (VLS)` (`Secondary explosion` at `47:27`), sinking `Bunker Hill` (screenshot `184054_572.png`: stern submerged, fires, life rafts in water).
  - Post-attack: all 4 `Ko-45` went Winchester and entered `ReturnTask` (`Orel` `pendingTasks[4..7]`).
- **Confirmed full synchronized `SEAD` + `Type.Jam` kill chain (`Airstrike 0` + `Airstrike 1`, `Orel` at `147.3 nmi` vs emitting `Bunker Hill`):**
  - `Airstrike 0` (`4x wp_taifun` `SEAD`) automatically spawned **`Airstrike 1` (`2x wp_taifun_ew` `Type.Jam`)** via `WaitForSupportStrikeOnEnterPostfix` (`HasPlausibleAreaSamThreat` + `CountAvailableEwAircraftOnBases`).
  - `EwRacetrackManager.IsInAirStrikeAssemblyOrTransition` prevented `EwRT_WP1..4` / `EwAiStandoffShift` from hijacking `Ko-45E EW` out of `AssembleAndDepart` (previously trapped at `Orel` or pushed to `290–297 nmi`).
  - `SeadAndEscortPatch.ReadStaticSamMaxRangeNm` (shared by `EwStandoffAndAntiArmPatch` and `JammerAndStrikeFixesPatch`) now reads `AmmunitionAmountDictionary.Keys` (static catalog names only, never live counts) so VLS cruisers like `Bunker Hill` (`RIM-66H`, `90 nmi`) no longer fall back to `28 nmi`.
  - `ComputeEwStandoffDecision` caps nominal SOJ standoff to `WEZ + 36 nmi` (`126 nmi` vs `90 nmi` `RIM-66H`, preventing `1/R²` collapse at `297 nmi`). Live telemetry confirmed `Ko-45E EW` `#313/#322` in `JammerAttack` orbiting at **`127.1–130.9 nmi`** while degrading `Bunker Hill`'s radars (`SPY-1A: 52.2–65.4%`, `SPS-49(V)5: 85.0–89.2%`, `SPS-55: 65.3–74.9%`, `SPQ-9: 66.5–75.8%`, `SPG-62: 1.5–28.7%` corridor loss).
  - `ComputeSeadLoiterDecision` / `ComputeSeadLeadStandoffNm` now press in directly along the live emitter-to-aircraft bearing to `0.88 * armMax` (`75.7 nmi` for `wp_as-11`) on viable marginal ARMs (`0.65 * SAM <= ARM < SAM + 4`), with up to `600s` press-in allowance, then shoot-and-scoot egress outside `SAM + 4`.
  - `39:31–39:52` — All 4 `Ko-45` (`[7027, 7029, 7033, 7034]`) tasked `2x wp_as-11` each.
  - `41:17–41:24` — **8x `AS-11`** launched at **`66.6 nmi`** (`rel nm: -59.61, -29.77`).
  - `44:15–44:24` — **7/8 hits** on `[1001] Ticonderoga-class (VLS)` (`id=336` failed into water via launch reliability), then all 4 `Ko-45` + 2 `Ko-45E EW` cleanly RTB'd (`Orel` `pendingTasks[0..6]`, `strikes: []`).
- **Known follow-up observations (deferred to Wave 1B PR):**
  - **Package-aware EW fan & `WaitForSupportStrike` scaling:** Spread `Type.Jam` support across the live parent strike / `SEAD` / escort azimuth span (scaled up to 3–4 EW aircraft for `HeavyAreaSam` / wide packages).
  - **Threat-bearing CAP altitude reset:** Later in the mission when threat bearing shifted, vanilla `AI.UpdateAirStations()` (`SetThreatBearingStationPosition`) reset odd CAP station target altitudes (`#91`, `#231`) back to `15,000 ft`.
