# Manual QA Guide — SPEAR.AI Wave 4B (Issue #95)

**Mission:** `tests/manual/SPEAR-AI-04B-SeadEscortAewTanker.ini`  
**Scope:** SEAD standoff, fighter escorts, `JammerAttack` standoff/Count==1, fog-of-war parity, vanilla strike/geometry bugfixes, offset AEW positioning, and AI tanker lifecycle/pre-bingo refueling.

*(Visual checks carried over from Wave 4A Rows 3, 7, and 8 can also be confirmed in `SPEAR-AI-04A-WeatherLaserBuddy.ini`.)*

## Test Setup

- **Blue (`Taskforce1`, Player observer):** `usn_ff_knox` (`Hold`), `usn_a-6e` (`SEAD`), `usn_ea-6b` (`EW`), `usn_e-2c` (`AEW`), `usn_a-6e` (`Tanker`), `usn_f-14a` (`AirToAir`).
- **Red (`Taskforce2`, Hostile AI):** `wp_rkr_kirov` (active SAM/AAW cruiser) + `2x wp_mig-23mld`.
- Optional AI-vs-AI carrier check: swap `Taskforce1Vessel1` to `usn_cvn_nimitz` as AI side (or launch a carrier mission with Nimitz on AI) to observe automatic `AEW` offset launch, `1` auto-launched tanker, escort fighters, and supporting `SEAD`.

## Checklist

| # | Check | Expected Behavior | Status |
| --- | --- | --- | --- |
| 1 | `AirStrikeStates.SEAD` standoff & active-emitter gating | SEAD launches ARMs only against actively emitting hostile SAM/FCR radars from `PlottingTable`/RWR (never silent radars), stays outside estimated SAM WEZ, loiters for pop-ups up to `300 s`, and retreats on Winchester / Bingo / timeout. | Pending |
| 2 | Supporting SEAD ahead of parent strike | On a carrier strike against a plausible SAM threat with `SEAD` loadouts available, `WaitForSupportStrike` spawns supporting `SEAD` and stages it ahead of the main package. | Pending |
| 3 | Fighter escorts (`_escortFighters`) | `2` fighters (`4` for `>= 6`-aircraft strikes) launch when enemy air/carrier threat is plausible, screen forward/flank outside the bomber `Vic`, peel off to intercept hostile air threats, and RTB on retreat. Skips cleanly if unavailable. | Pending |
| 4 | `JammerAttack` Count==1 & standoff | Single `EA-6B` (and pairs/trios) orbits safely outside estimated SAM WEZ (never dives into the `20 nmi` vanilla orbit) with finite bearings (no `Infinity`/`NaN` waypoint). | Pending |
| 5 | Fog-of-war parity | `AssigningAircraft`, `BombingRun`, and `MissileAttack` radius scans see only `PlottingTable.LocalVehicles` (plus explicit `_initialTargets`). Unspotted targets do not leak into strike planning. | Pending |
| 6 | Vanilla strike & geometry fixes | `BombingRun` issues 1 `AutoAttackByClick` per aircraft per assignment (no duplicates). `MissileAttack` applies `4-sigma * sqrt(KField)`. `GetClosestIntersectionDistance` matches true relative range far from world origin. | Pending |
| 7 | Offset AEW positioning | `E-2C` stations aft/lateral (~`155°` off threat bearing, `18–40 nmi`) at `30,000 ft` dry thrust instead of `0.67 * _currentCAPRadius` down the threat axis. | Pending |
| 8 | AI tanker auto-launch & pre-bingo refuel | AI taskforce auto-launches `1` tanker (`A-6E Tanker` / buddy store) to aft orbit (`180°`, `15–35 nmi`). Compatible probe/boom AI aircraft divert proactively at ~`22%` reserve margin (never hijacking player units or interrupting missile evasion). | Pending |
| 9 | Logs & clean reload | No Harmony transpiler warnings (`expected 2 duplicate AutoAttackByClick removals`, `MajorStdDev pattern not matched`, `_listOfAllObjects pattern not matched`) or exceptions in `BepInEx/LogOutput.log`. Reloading mission resets all state cleanly. | Pending |
