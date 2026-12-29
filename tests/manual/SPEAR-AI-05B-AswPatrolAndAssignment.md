# Manual QA Guide — SPEAR.AI Wave 5B (Issue #96)

**Mission:** [SPEAR-AI-05B-AswPatrolAndAssignment.ini](SPEAR-AI-05B-AswPatrolAndAssignment.ini)  
**Scope:** AI-only `AircraftStates.MaritimePatrol` (with `Globals.useExperimentalAircraftAI = false`), EMCON/`_excludeFromAIRadarRoutine` surface-search radar guard, passive-to-active sonobuoy fallback (`WeaponStatus.Hold` + `Emcon` gated), AP gain restore safety, standalone & sonobuoy-only `HelicopterStates.MaritimePatrol` (`SpiralSearch` + `LaySonobouys` + `138 kt` SH-2F speed clamp), `IdentifySubSurfaceContact` / `IdentifySurfaceContact` null-target crash + plotted-position fixes, and taskforce-scoped `CheckASWAssignment()` (**Helo → MPA → Screen Vessel → Sub**, cap `1–2`, zero cross-taskforce `_enemiesInvestigatingThisUnit` leak).

## Test Setup (100% Vanilla Units)

- **Blue (`Taskforce1`, Player):**
  - `Taskforce1Submarine1` (`usn_ssn_los_angeles`, shallow) — contact target for Red ASW detection & assignment.
  - `Taskforce1Helicopter1` (`usn_sh-2f`, `ASWHunter`, **sonobuoy-only, no dipping sonar**, `MaxSpeedAtSeaLevel=138 kt`) — verifies player unit stays untouched by `CheckASWAssignment` and verifies safe speed clamping below `150 kt` if AI-tested.
  - `Taskforce1Aircraft1` (`usn_p-3c`, `ASW`, `WeaponStatus=Hold`) — verifies player MPA does NOT enter AI `MaritimePatrol` while `Globals.useExperimentalAircraftAI == false` and honors `WeaponStatus.Hold`.
  - `Taskforce1Vessel1` (`usn_ff_knox_72`, `WeaponStatus=Hold`) — Blue surface observer.
- **Red (`Taskforce2`, Hostile AI):**
  - `Taskforce2Helicopter1` (`wp_ka-27`, `ASW`, standalone, dipping sonar + sonobuoys) — **#1 priority** investigator + standalone `HelicopterStates.MaritimePatrol`.
  - `Taskforce2Aircraft1` (`wp_il-38`, `ASW`, `ExcludeFromAIRadarRoutine=True`, `wp_rgb-1` passive + `wp_rgb-3` active sonobuoys) — **#2 priority** investigator + AI-only `AircraftStates.MaritimePatrol` + passive-to-active fallback + EMCON/exclude radar guard.
  - `Taskforce2Aircraft2` (`wp_su-24m`, `Strike`) — verifies active strike-loaded non-MPA exclusion.
  - `Taskforce2Vessel1` (`wp_takr_kiev`, `CVS,ASuW_VLR`) — verifies carrier/`CVS`/`ASuW_VLR` exclusion.
  - `Taskforce2Vessel2` (`wp_bpk_udaloy`, sonar-equipped DDG) — **#3 priority** investigator.
  - `Taskforce2Submarine1` (`wp_ss_kilo`, SSK) — **#4 priority** investigator.

## Verification Table

| # | Test Case | How to Test / Inputs | Condition | Expected Result | Status |
| --- | --- | --- | --- | --- | --- |
| 1 | `Globals.useExperimentalAircraftAI` stays `false` & player MPA unaffected | Load mission; run `probe_asw_state` on Blue `usn_p-3c` and Red `wp_il-38`. | `useExperimentalAircraftAI=false`, Blue `IsPlayerObject=true`. | Probe reports `useExperimentalAircraftAI=false`. Blue `P-3C` stays player-controlled and does NOT auto-enter AI `MaritimePatrol`. | Pending |
| 2 | AI-only `AircraftStates.MaritimePatrol` + radar EMCON/`_excludeFromAIRadarRoutine` guard | Let Red `wp_il-38` reach its waypoint (`9.86, 112.16`). | `ExcludeFromAIRadarRoutine=True`, `!IsPlayerObject`, `HasControl`. | `Il-38` enters `MaritimePatrol` (`maritimePatrolSubState != null`); surface-search radar remains OFF under `Emcon=True` or `ExcludeFromAIRadarRoutine=True`. | Pending |
| 3 | Passive-first → active sonobuoy fallback & `WeaponStatus.Hold` | Observe `Il-38` drop passive `wp_rgb-1` first (`lastSonobuoyActive=false`, `totalSonobuoyDrops > 0`). Deplete passive buoys with EMCON off, then re-test with `Emcon=True` and `WeaponStatus.Hold`. | `WeaponStatus=Free` vs. `Hold`, `Emcon=False` vs. `True`. | Drops passive first; falls back to active `wp_rgb-3` when passive reaches `0` and EMCON is off; blocks active buoys under `Emcon=True`; blocks ALL buoys under `WeaponStatus.Hold`. | Pending |
| 4 | AP gain snapshot restore across repeated drops | Inspect `apHeadingGain` / `apBankGain` before and after `LaySonobouys` completes twice on `Il-38`. | Repeated `LaySonobouys` cycles. | `apHeadingGain` and `apBankGain` match pre-entry values after every exit (never double/compound). | Pending |
| 5 | Standalone & sonobuoy-only `HelicopterStates.MaritimePatrol` + speed clamp | Observe Red standalone `wp_ka-27` (`Formation == null`) enter `MaritimePatrol` and run `SpiralSearch` / `LaySonobouys`. Check `usn_sh-2f` (`138 kt` max) drop speed clamp offline/in-game. | `Formation == null`, `IsPlayerObject=false`. | `Ka-27` does NOT immediately abort `MaritimePatrol`; executes `SpiralSearch` and `LaySonobouys` cleanly with zero NREs. `SH-2F` clamps drop speed to `<= 124.2 kt` (not `150 kt`). | Pending |
| 6 | `IdentifySubSurfaceContact` / `IdentifySurfaceContact` crash & plotted-pos fix | Trigger unknown sub/surface contact VID on `Il-38` (including null-target edge case). | Unknown plotted contact vs. null target. | Zero `NullReferenceException` when `_target == null`; flies to `Vehicle.KnownUnityPosition` (never raw `_target.transform.position`); clears `_objectToIdentify` and `_objectToClassify` on exit. | Pending |
| 7 | Taskforce-scoped `CheckASWAssignment()` priority & exclusions | Let Red taskforce detect Blue `usn_ssn_los_angeles`. Query `probe_asw_state` on `Ka-27`, `Il-38`, `Udaloy`, `Kilo`, `Kiev`, `Su-24M`. | Plotted submarine contact in Red `PlottingTable.LocalVehicles`. | `Ka-27` (#1) assigned first, `Il-38` (#2) as second investigator ONLY when confirmed hostile with spare assets (`aswAssignmentTrackCount=1`, cap `1–2`). `Kiev` (`CVS,ASuW_VLR`) and `Su-24M` (`Strike`) are NEVER assigned. Zero cross-taskforce reads of `_enemiesInvestigatingThisUnit`. | Pending |
| 8 | Player orders & scene-reload cleanup | Issue manual waypoint / course to Blue units; reload mission via `load_mission` and query `probe_asw_state` + `get_recent_logs`. | Reload & player override. | Zero player units pulled off orders. On reload: `aswAssignmentTrackCount=0`, `aswAssignedUnitCount=0`, `patchErrorCount=0`, zero new exceptions in `LogOutput.log`. | Pending |
