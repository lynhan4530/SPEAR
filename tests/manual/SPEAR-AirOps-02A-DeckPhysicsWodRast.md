# Manual QA Checklist — SPEAR.AirOps Deck Physics, WOD, RAST Sea-State & Flight Deck Status Bar (`#145`)

**Mission:** `tests/manual/SPEAR-AirOps-02A-DeckPhysicsWodRast.ini` (auto-deployed to `StreamingAssets\user\missions\`)
**Build:** `0.52.0.0` (Sea Power `[stable]` `0.9.3-261216b+`, vanilla-only units)
**Environment:** `SeaState=5`, `WindDirection=SW` (`225° @ 19.0 kt`), `Clouds=Broken` (`CASE I`), `Date=1986-10-14 11:00`

## Verified Vanilla Units Placed
- `usn_cvn_nimitz` (`Variant1`) — 4-catapult CATOBAR carrier (starts heading `135°`, beam-to `SW` wind)
- `usn_lha_tarawa` (`Variant1`) — STOVL amphibious assault ship carrying `usmc_av-8a`
- `usn_ffg_oliver_hazard_perry_longhull` (`Variant1`) — `RAST`-tagged hull carrying vanilla unassisted `usn_sh-2f` (`#usn_sh-60b` is commented out in vanilla / Workshop-only)
- `usn_ff_knox` (`Variant1`) — unassisted frigate carrying `usn_sh-2f`
- `airfield_small_1` (`Variant1`) — friendly land airbase near Keflavik (`63.98, -22.60`)
- Opposing `wp_bpk_udaloy` + `wp_em_sovremenny` (`WeaponStatus=Hold`)

---

## Core, Regression & Edge-Case Test Table

| Test Case (ID / Scenario) | How to Test / Inputs | Condition | Expected Result | Status |
| --- | --- | --- | --- | --- |
| **AP2A-01** Runtime Deck Classifier | Open Flight Deck window on Nimitz, Tarawa, OHP, Knox, and Land Airbase | Mission start (`SS 5`, `SW` wind) | 1-row bar displays `CATOBAR` (Nimitz), `STOVL` (Tarawa), `HELO` (OHP/Knox), `AIRBASE` (land base), all `CASE I` | Offline verified (`AirOpsDeckClassifierTests`) / Live Pending |
| **AP2A-02** Native 1-Row Flight Deck UI Bar & Reopen Idempotency | Close and reopen Flight Deck window 3×; switch selected aircraft & loadout while paused | `EnableFlightDeckStatusBar = true` | Exactly **1** `SpearAirOps_DeckStatusRow` bar appears (never duplicated); hover tooltip updates immediately on dropdown change | Pending |
| **AP2A-03** Nimitz Auto Wind-Turn (Beam Crosswind → Bow Into Wind) | Queue a fighter/strike launch on Nimitz (`Launch`, not `Ready` standby) | Ship starts heading `135°` (beam to `225°` SW wind) | Bar initially shows `HOLD (XWIND)`; as ready-up enters final 60 s / launch state, Nimitz auto-turns toward `225°` and holds shot release until live WOD/XWind is green | Offline verified (`AirOpsWodAndWeatherTests`) / Live Pending |
| **AP2A-04** Manual Helm Override & `↻ Wind` Button | While Nimitz is auto-turning, issue a manual course/waypoint order (`> 3°` off wind); then click `↻ Wind` | `AutoTurnPlayerCarriersIntoWind = true` | Manual helm order immediately exits `PerformingAirOps` **without** wiping your course/speed; clicking `↻ Wind` clears override and turns back into wind | Pending |
| **AP2A-05** Helo Escort Green-Envelope Release | Observe Knox & OHP steaming at `135°` while launching/holding `SH-2F` | `19 kt` SW wind, unassisted `25 kt` Green / `12 kt` Amber XWind | When relative wind is inside envelope, escort stays in normal navigation (`PerformingAirOps` released) instead of spinning | Offline verified (`AirOpsWodAndWeatherTests` + audit fix) / Live Pending |
| **AP2A-06** STOVL Weight-Tier WOD Gate (`usmc_av-8a`) | On Tarawa, compare hover tooltip & launch for light AAM vs armed strike loadout | `STOVL` deck, `SS 5` (`19 kt` wind) | Tooltip distinguishes `Light` (0 kt min WOD) vs `Medium`/`Heavy` loadouts (higher WOD requirement); surface ordnance never classifies as `Light` | Offline verified (`AirOpsWodAndWeatherTests`) / Live Pending |
| **AP2A-07** RAST Ship + Non-RAST Helo Mismatch (`OHP + SH-2F`) | Check OHP and Knox bars/tooltips in `SS 5` | OHP has `RecoveryAssistSystem=RAST` but carries unassisted `usn_sh-2f` | Both OHP (`SH-2F`) and Knox (`SH-2F`) show **`AMBER (SWELL)`** (`SS 5` on unassisted SS 4 Green / SS 5 Amber / SS 6 Red); RAST bonus applies only to RAST-compatible helos (e.g., Workshop `SH-60B`) | Offline verified (`AirOpsSeaStateAndRastTests`) / Live Pending |
| **AP2A-08** Modder SS Clamping & Lower-INI Preservation | Automated offline sweep | `iniAssistMaxSs=8` (`plan_type_054a_p1`) & `iniMaxLandingSs=3` | SS 8 clamps to 6 (Red at SS 7); lower INI SS 3 honored (`Green<=3, Amber 4, Red 5+`) | Offline verified (`AirOpsSeaStateAndRastTests`) |
| **AP2A-09** Full Vanilla + Workshop RAST Catalog Sweep | `SPEAR.Core.Tests` sweep over `03_Ships.csv` & `04_Aircraft.csv` | 807 ships, 408 aircraft | 53/807 ships matched, 24/408 aircraft matched RAST; `usn_ff_knox`, `wp_bpk_udaloy`, `sh-2`, `sh-3`, `ka-25`, `ka-27` strictly excluded | Offline verified (`AirOpsSeaStateAndRastTests`) |
| **AP2A-10** Sustained List vs Transient Turn-Heel & Fire Lockout | Offline filter + optional live damage via enemy hit | `6.5°` turn heel @ `3.0°/s` vs `6.0°` flooded list / `Moderate` fire | Turn-heel stays `< 5°` (no false lock); flooded `6.0°` locks FW only; `8.5°` locks both; `SelfExtinguishing` open; `Moderate`/`Severe` locks both; clears after recovery | Offline verified (`AirOpsSeaStateAndRastTests`) / Live Pending |
| **AP2A-11** Land Airbase Exemption | Select `airfield_small_1` and open Flight Deck window | `SeaState=5` | Shows `AIRBASE`, `LAND · WIND 19.0 kt`, `T/O OK · LND OK`, no `↻ Wind` button; exempt from sea-state, list, and wind-turn locks | Offline verified + Live Pending |
| **AP2A-12** Warm-up Preservation & Hot-Loop 0 B GC | Automated 1,000-iter Core benchmark + live launch wait | Spotted jet waiting on live WOD | `0 B` GC allocated in hot-loop math; spotted jet keeps `_startTime` engine warm-up intact while waiting for WOD | Offline verified (`0 B GC`) / Live Pending |
| **AP2A-13** Scene Reload / Save-Load Reset | Reload mission or quick-load while bar is open | `OnSceneUnloaded` + `LoadTaskforceDataPrefix` | Per-deck caches, manual overrides, and list smoothing reset cleanly; existing UI row rebinds children cleanly with zero NRE | Pending |
| **AP2A-14** `AirOps` Config Toggle Disable | Set `EnableDeckPhysicsGates = false` in `com.spear.seapower.cfg` and restart | Config opt-out | Vanilla Flight Deck launch/sea-state/wind-turn behavior restored | Pending |
