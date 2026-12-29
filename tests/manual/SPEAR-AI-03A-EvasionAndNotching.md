# SPEAR.AI Wave 3A — Doppler-Notch Feasibility & Seeker-Aware Evasion QA Sheet

**Mission:** [SPEAR-AI-03A-EvasionAndNotching.ini](SPEAR-AI-03A-EvasionAndNotching.ini) (vanilla-only: `usn_f-14a`, `usaf_f-15c`, `wp_mig-23mld`, `wp_bpk_kashin_mod`)
**Issue:** [#94](https://github.com/lynhan4530/SPEAR/issues/94) (Wave 3A)
**Target build:** Sea Power `[stable]` (`0.9.3-261216b+`)

> **Notes:** Enable `SPEAR.AI`, `SPEAR.EW`, `SPEAR.Seeker`, `SPEAR.Radar`, and `SPEAR.IR` (`Ctrl+Shift+F8` / `F10 → SPEAR`). Units use verified vanilla loadouts (`AirToAir` on F-14A / F-15C / MiG-23MLD, `Peel_Group` / SA-N-1 on Kashin-mod).

## Test Matrix

| Test Case (ID / Scenario) | How to Test / Inputs | Condition | Expected Result | Status |
| --- | --- | --- | --- | --- |
| **AI3A-01** — PD look-down drag-then-notch + dive + chaff | Watch `Taskforce1Aircraft1` (F-14A @ 18,000 ft) vs `Taskforce2Aircraft1` (MiG-23MLD @ 26,000 ft) firing BVR RF missile (`Saphir-23MLA-2` PD / R-24R) | RWR `Launch`/`Pitbull` or `PlottingTable` `Identified = true` with PD look-down clutter | Enters `DragToClutter` at long TTI (`> 12 s`) diving toward safe sea floor (`>= 60 m`), transitions to `NotchBeam` (`<= 12 s`, 2 s hold hysteresis) beaming 90° perpendicular to seeker/radar LOS, triggers `LaunchChaffAgainst` once per missile (respecting `US_AIR_CHAFF_DISP` 15 s native cooldown) | Pending |
| **AI3A-02** — Look-up PD / no reachable clutter fallback | Observe aircraft above steep look-up radar over high terrain / above safe floor (also offline unit test) | `IsNotchCapable == false` (`HasClutterNow == false && CanDiveIntoClutter == false`) | Never beams fruitlessly in look-up sky; selects `KinematicCold` with AB | Offline verified (`SPEAR.Core.Tests`, `SPEAR.Radar.Tests`, `SPEAR.Seeker.Tests`) |
| **AI3A-03** — CW / non-Doppler shipboard SAM (`Kashin-mod`) | Let `Taskforce1Aircraft3` (F-14A @ 12,000 ft) close on `wp_bpk_kashin_mod` (`Peel_Group` / SA-N-1) | RWR `Launch` matched to non-Doppler / CW radar or unidentified RF launch | Selects `KinematicCold` + AB + chaff (never attempts Doppler notching) | Pending |
| **AI3A-04** — IR missile evasion dry/idle throttle fix (`[stable]` bug) | Watch `Taskforce1Aircraft2` (F-15C @ 14,000 ft) vs close-range `Taskforce2Aircraft3` (MiG-23MLD tail-aspect IR shot) | MAWS-only / visual-only / identified `IRHoming` threat | Immediately drops `_telegraph` to `0` (idle dry) when above corner floor — **never** `MaxDryStep + 1` / afterburner; `SpeedCommand` stays synced so `SPEAR.IR` sees dry/cooling plume; hard break turn + `IrEndgameTurn` at `<= 6 s` with flares (respecting `MaxAutoFlaresPerMissile = 4` & `SoftKillReadyAfter`) | Pending |
| **AI3A-05** — Stall / corner-speed & terrain/sea altitude floor | Force IR idle break below `1.65× StallSpeed` or RF dive over sea/land | `currentSpeedKt < safeCornerFloorKt` or `currentAltM < safeFloorM` | IR throttle bumps up to dry step `2` / `maxDryStep` (never AB); RF/IR `DesiredAltitude` never drops below `60 m` ASL sea / `150 m` AGL land (or `LowLevelFloorAGLHere`) | Offline verified (`SPEAR.Core.Tests` floor + clamp cases) |
| **AI3A-06** — Player speed-lock & manual waypoint preemption | On `Taskforce1Aircraft1`, manually set a fixed speed (locking `AllowCombatSpeedControl = false`) or issue a manual waypoint during active evasion | Player overrides speed or issues course/waypoint | Evasion never overwrites locked speed / `_telegraph`; manual waypoint preempts evasion cleanly; mid-evasion manual speed edit is not clobbered on `onExit`; normal `onExit` restores both `SpeedRequest` and `_telegraph` | Pending |
| **AI3A-07** — Non-psychic 4 s coast exit & `_targetLost` transpiler | Break radar/RWR/visual LOS on an incoming missile mid-evasion | Missile unobservable (`IsMissileObservable == false`) | Aircraft coasts evasion for `4.0 s` without peeking `_targetLost` or `CurrentTarget`, then exits cleanly | Offline verified (transpiler preserved + `AiSafetyMath.EvaluateMissileTrackExit`) |
| **AI3A-08** — Full RF seeker & Radar catalog sweep | Run `.\scripts\test-offline.ps1` | All rows in `02_RF_Seekers.csv` (`500+`) and `01_Radar_Profiles.csv` (`900+`) | Every non-Doppler row returns `IsNotchCapable == false`; every Doppler look-down row returns finite `CurrentNotchDepth01` | Offline verified (`SPEAR.Seeker.Tests`, `SPEAR.Radar.Tests`) |
| **AI3A-09** — Zero-GC hot loop & NaN/Inf boundary safety | Run `SPEAR.Core.Tests` `AiEvasionMath` 50k benchmark | `50,000` feasibility + tactic + clamp calls; `NaN`/`Infinity`/negative inputs | **0 B** allocated on hot thread; all NaN/Inf inputs sanitize cleanly | Offline verified (`SPEAR.Core.Tests`: `0 bytes`) |
| **AI3A-10** — `OnDestroy` & scene-reload cleanup | Destroy evading aircraft or restart mission twice | `ObjectBase.OnDestroy` / `SceneManager.sceneUnloaded` | `_evasionTactics`, `_evasionSpeeds`, `_evasionThreatLastSeen`, `_evasionEntryFirstSeen` cleared cleanly; 0 exceptions in `Player.log` | Pending |

## Era & Sensor Tier Coverage

- **Airborne PD ARH/SARH (`AIM-54A`, `AN/AWG-9`, `AN/APG-63`, `Saphir-23MLA-2`):** Tested via `usn_f-14a`, `usaf_f-15c`, and `wp_mig-23mld`.
- **Non-Doppler / CW Shipboard SAM (`Peel_Group` / SA-N-1):** Tested via `wp_bpk_kashin_mod`.
- **IR Homing / MAWS-only / Visual-only:** Tested via close-range tail-chase `wp_mig-23mld` behind `usaf_f-15c`.
- **Catalog sweep:** Verified offline across all embedded `01_Radar_Profiles.csv` and `02_RF_Seekers.csv` entries.
