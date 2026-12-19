# SPEAR.Seeker Phase 2 — Manual Verification Checklist

**Spec:** [PHASE_2_KINEMATICS_COAST_SALVO.md](PHASE_2_KINEMATICS_COAST_SALVO.md)
**Vanilla Mission:** [SPEAR-Seeker-02-Phase2.ini](../../../tests/manual/SPEAR-Seeker-02-Phase2.ini) (100% vanilla base-game units, Sea State 5)
**Overlay Hotkey:** `Ctrl+Shift+F7` (or **F10 -> SPEAR -> Seeker**)

## 1. Automated Offline Checks (Prerequisite)

Run `.\scripts\test-offline.ps1` from the repository root and confirm all suites pass:

| Check | Expected result |
|---|---|
| [Core](../../../tests/SPEAR.Core.Tests/Program.cs) `CheckExternalProfiles` | Unknown future sections/keys produce zero warnings, invalid numbers are rejected, explicit `0`/`false` survive partial updates, reload drops stale entries, and 100k lookups allocate 0 bytes. |
| [Seeker](../../../tests/SPEAR.Seeker.Tests/Program.cs) `CheckDisplayCatalog` | Loads all 564 unique RF IDs (`23` `AESA`, `83` `Adv Digital`), preserves prior snapshot on invalid import, enforces `AllowExternalOverrides`. |
| [Seeker](../../../tests/SPEAR.Seeker.Tests/Program.cs) `CheckPhase2AntennaAndGimbalProvenance` | `AIM-120D` / `Meteor` / `SM-6` / `R-37M` / `MM40 Blk 3c` classify as `Mechanical` (`Adv Digital`); `PL-15/16`, `AAM-4B`, `R-77M`, `MICA-NG` classify as `ElectronicallySteered` (`AESA`); precedence `External > INI > Cited > Fallback` and Exocet `SeekerFOV/2` clamp hold. |
| [Seeker](../../../tests/SPEAR.Seeker.Tests/Program.cs) `CheckPhase2AesaScanLossCurve` | Matches textbook `cos^0.625(theta)` (`0°=1.0`, `30°≈0.914`, `45°≈0.805`, `60°≈0.648`); mechanical remains `1.0`. |
| [Seeker](../../../tests/SPEAR.Seeker.Tests/Program.cs) `CheckPhase2BlindInsCoastAndDrift` | Blind 3D mid-course never leaks diving/climbing live altitude; IMU drift tiers (`0.050` / `0.017` / `0.0`), `5.0 s` & basket-pass expiration, `[DL CUE]` refresh, and `ApplyRelocation` all pass. |
| [Seeker](../../../tests/SPEAR.Seeker.Tests/Program.cs) `CheckPhase2BolAndSwarmSalvo` | Conventional BOL `slot % 5` search-box stagger spreads across ships with zero mid-flight sibling comms; LRASM collaborative swarm applies observed-RCS caps and `0.15x` sinking-hull deprioritization. |
| [Seeker](../../../tests/SPEAR.Seeker.Tests/Program.cs) `CheckPhase2SteadyStateZeroGc` | 100,000 combined Phase 2 evaluations allocate **0 bytes**. |

## 2. Live Gameplay Verification (`SPEAR-Seeker-02-Phase2.ini`)

Load `SPEAR-Seeker-02-Phase2.ini` with SPEAR AIO enabled and `EnableSeekerPrototype = true`. Open `Ctrl+Shift+F7`.

| Case | Setup & Action | Expected Result | Status |
|---|---|---|---|
| **SK2-01: Truthful Badges & Provenance** | Inspect `AIM-54A`, `AIM-7M`, `RGM-84` (and optional Workshop `AIM-120D` / `PL-15`) in the seeker header and `Ctrl+Shift+F7`. | Mechanical digital seekers display `Adv Digital`; only verified AESA seekers display `AESA`. Gimbal/IMU column shows exact `[INI]` / `[Cited]` / `[Fallback]` / `[Ext]` tags. | [x] Live-verified (log/classification + AESA `cos^0.625` scan loss) |
| **SK2-02: Cited Gimbal Limits & Real-Position Cone** | Fire `AIM-7M` / `AIM-54A` at crossing `MiG-23MLD` or `Tu-16P`; force high off-boresight geometry. | Lock breaks cleanly once real target position leaves `±(gimbal + SeekerFOV/2)` (no `AimPointGeoPosition` cheating); `[GIMBAL LIMIT]` appears and counter increments. | [x] Live-verified (`AIM-54A` `±85.0°`, `PL-15` `±90.0°`) |
| **SK2-03: Blind 3D INS Coast, Drift & Reacquire** | Fire `AIM-54A` from Blue `F-14A #1` at low beaming `MiG-23MLD` (or cut F-14 radar mid-course while MiG changes altitude). | Mid-course flies blind 3D trajectory without tracking live altitude changes. On terminal notch/wave-shadow loss, missile shows `[COASTING X.Xs]` up to `5.0 s` (no instant self-destruct or AI re-fire at `3.0 s`), reacquires with `[REACQ]` if target stays in basket, or misses cleanly if target turns out. | [x] Live-verified (blind 3D mid-course, coast, `[DL CUE]`, `REACQ`, expiry) |
| **SK2-04: SARH Illuminator-Drop Guard** | Fire `AIM-7M` (or Ticonderoga `SM-2`) at `Tu-16P`, then turn illuminator radar OFF during terminal flight. | SARH immediately cancels coast (no phantom post-drop coasting); if illuminator stays ON during a brief notch, SARH coasts up to `5.0 s` and clears `_targetLost` cleanly upon reacquire. | [x] Live-verified (`AA-7C` `ILLUM DROP ABORT` + `lostForever`) |
| **SK2-05: EW Jamming & HOJ Non-Interference** | Engage `Tu-16P` jammer while EW jamming is active (`SPEAR.EW` enabled). | Terminal jamming (`_deviationMagnitudeWithJam > 0`) and passive HOJ locks are never overwritten by INS coast; if EW datalink jamming breaks post-pitbull `[DL CUE]` on a datalink ARH, missile drops back to blind INS coast cleanly. | [x] Live-verified (after fixing EW `SoftKilledWideMiss` handoff) |
| **SK2-06: Pre-Launch BOL Harpoon Stagger vs RBL** | Fire a 4-missile **BOL** Harpoon salvo from Ticonderoga toward the 3-ship Red SAG (`Slava`, `Udaloy`, `Krivak`), then compare against a 4-missile **RBL** salvo clicked directly on `Slava`. | BOL missiles spread naturally across the 3-ship formation via launch-time `slot % 5` search gates (`[BOL GATE]` / `BOL Gate` counter increments); RBL missiles honor clicked-target tracking without artificial rerouting. | [x] Live-verified (`RGM-84C` BOL split `Slava` + `Udaloy`; `RGM-84A` RBL 0 gates) |

## 3. External Profile Bridge Checks (`seeker_profiles.ini`)

Use a disposable enabled test mod. Keep other mods unchanged. Record the initial settings in `[Seeker.ExternalProfiles]` and restore them afterward.

1. Open **Ctrl+Shift+F7** with Seeker enabled. Check the external profile summary. If the directory list is still pending, wait for content loading to finish and select **Reload Profiles**.
2. Copy [seeker_profiles.template.ini](../../../workshop/seeker_profiles.template.ini) into the test mod as `seeker/example.template.ini`. Reload. The file count must stay unchanged.
3. Rename the copy to `seeker/example.ini` and uncomment only `Band = X`. Reload. Expect one more file and one more accepted RF section. Add an unknown key and an unknown section — neither should add warnings.
4. Use a built-in catalog ID for the same section with `AllowExternalOverrides = false`. Reload. The blocked count should increase by one. Enable `AllowExternalOverrides = true` and reload — the override applies and shows `[Ext]` in `Ctrl+Shift+F7`.
5. Disable `EnableExternalProfiles` and reload. Check for the disabled message and removal of `[Ext]` overrides. Restore initial settings, remove the test copy, and reload.

## 4. Live QA Verification Record (2026-12-16)

- **Build Under Test:** Release `dist\SPEAR\SPEAR.Game.dll` SHA-256 `A2309D4CC31492F1A826C1418B2F979F7B8C27C418BF93FDE19AC911CD2C528B`
- **Mission:** [SPEAR-Seeker-02-Phase2.ini](../../../tests/manual/SPEAR-Seeker-02-Phase2.ini) (open Ionian Sea `34.00, 18.00`, Sea State 5) + live-spawned Workshop `J-20A` (`plaaf_pl-15_LQS`) & `F-2A` (`usaf_agm-158c_f-2a`)
- **Patch & Runtime Health:** `[RCS]: 17`, `[CEC]: 31`, `[EW]: 81`, `[Seeker]: 19` methods patched (`0` patch errors, `0` SPEAR errors/exceptions); 564 RF catalog entries loaded; steady-state combat FPS `97.1–103.1 FPS` (`avgFrameMs = 10.02 ms` with 6–7 active weapons), clean post-load paused smoke `45.7 FPS` (`avgFrameMs = 16.55 ms`, `Mods 0/131 | Files 0`).
- **Key Measured Evidence:**
  - **SK2-01 + True AESA Scan Loss:** `AIM-120D` / `Meteor` / `MM40 Blk 3c` / `LRASM` classified as `Adv Digital` (`Mechanical`); `PL-15` / `PL-16` / `R-77M` / `MICA-NG` / `AIM-260` / `Type 23 SAM` classified as `AESA` (`ElectronicallySteered`, `±60°[Cited]`). Live off-boresight `plaaf_pl-15_LQS#295` logged `AESA SCAN LOSS offBore=23.5° mult=0.947` (matching $\cos^{0.625}(23.5^\circ) = 0.947$).
  - **SK2-02 Gimbal Limits:** `AIM-54A#208` hit `offBore=85.7° >= 85.0° (±55° Cited)`; `PL-15#267` hit vanilla `exceeds 90.0°` (`±60° + 30°`).
  - **SK2-03 Blind 3D INS Coast & `[DL CUE]`:** `MIDCOURSE BLIND INS` froze altitude immediately on `AN/AWG-9` shutoff (`frozenAlt=298m imu=0.050°/min`); pure blind coast -> `ARH REACQ` -> `ARH COAST EXPIRED` on `AIM-54A#208`; datalink-cued `ARH [DL CUE]` -> `ARH REACQ` -> 2/2 kills on `AIM-54A#219/#220`.
  - **SK2-04 SARH Illuminator Drop:** `wp_aa-7c#301` entered `SARH COAST START` while radar ON, immediately fired `SARH ILLUM DROP ABORT (illumOn=False)` on `Saphir-23MLA-2` shutoff, and self-destructed cleanly; `wp_aa-7c#335` aborted on `lostForever=True`.
  - **SK2-06 BOL vs RBL Harpoon:** 4-missile BOL `RGM-84C` (`slots 0..3`) gated `slot=1` onto `Udaloy` (`BOL GATE -> Udaloy`, direct hit) while `#4`/`#8` hit `Slava`; 2-missile RBL `RGM-84A` clicked on `Slava` fired `0` BOL gates.
  - **External Profiles (`qa_live_test.ini` + `ignored.template.ini`):** `.template.ini` ignored, unknown keys/sections produced `0` warnings, `AllowExternalOverrides=false` blocked built-in `usn_aim-7m` (`Blocked 1`), `AllowExternalOverrides=true` applied partial override (`gimbal=±52°[External]`) while preserving untouched `Mechanical[Fallback]` and `imu=0.017°/min[Fallback]`.
- **Defects Uncovered & Fixed During Live QA:**
  1. `SPEAR-Seeker-02-Phase2.ini` map center `32.05, 20.01` overlapped Benghazi coastline -> moved to `34.00, 18.00` open Ionian Sea and turned `Tu-16P` west (`Heading=270`).
  2. Salvo hook on `WeaponBase.init` ran at mission load with launcher heading -> moved to `WeaponBase.CommonLaunchSettings` with aimpoint bearing.
  3. BOL `1.35×` score bias could not overcome cruiser `Slava`'s 3–6× `rcs/R^4` return -> replaced with hardware `slot % 5` azimuth/range sector gating + unconditional `_firstLockedOnTarget` & `OffsetStrongestEchoPosition()` update + sticky `BolStickyTargetUid`.
  4. `SeekerKinematicsPatch` entered blind coast on `SPEAR.EW` `SoftKilledWideMiss` missiles and `TerminalMissileJammingPatch` skipped `HasPassedTarget` when `CurrentTarget == null` -> guarded in both pillars.
  5. `MissileEstimatedPositionCoastPatch` triggered premature blind INS during `Launch`/`DropFromAircraft` and missed early-pitbull pre-`TerminalApproach` coasting -> fixed stage guards.
  6. `SeekerStateManager.IsPhase1RfAmmo` excluded 59 genuine `ActiveRadarHoming` missiles with `SecondaryPassiveRadarGuidanceType=Full` (`PL-15`, `AIM-260`, `AIM-120D-3`, `LRASM`, `SM-6`, `SS-N-12/19/22`, `TASM`) -> removed overly broad filter (`AntiRadiationHoming` / `RadiationSeeker` remain 100% excluded).
  7. Partial external overrides copied built-in catalog fields into `_external`, falsely stamping untouched `Antenna`/`IMU` as `[External]` and risking shadowing explicit INI keys -> fixed `SeekerProfileCatalog` to store only external fields in `_external` and merge on read in `TryGetMetadata`.
  8. Vanilla `ActiveRadarSeeker.searchForTarget` divides `sensorEcho._rcs` by `rangeNm^2` before storing in `_sensorEchoesInRange`, causing LRASM observed-RCS soft caps to misclassify distant cruisers as `cap = 2`, and `count < 2` skipped single-target swarm claim registration -> recovered raw observed RCS (`echo._rcs * rangeNm^2`) and registered solo swarm claims.
  9. External `InsDriftDegPerMin` overrides were shadowed when weapon INI also had `InsDrift` -> switched coast/mid-course patches to resolved `profile.MidCourseInsDriftDegPerMin` and unrotated BOL origin.
  10. `SeekerStateManager.CopyActiveRecords` pruned live mid-course/surface records when `Ctrl+Shift+F7` was open (`LastEvalTime == -1000`), and `SeekerLifecycleAndUiPatch` hid surface `[BOL GATE]`/`[SWARM]`/`[GIMBAL LIMIT]`/`[REACQ]` tags -> added `LastTouchTime`, made `CopyActiveRecords` strictly read-only, and gated only air-propagation tags on `LastEvalTime`.
- **Unverified / Player Spot-Check Items Remaining:**
  - Multi-ship live LRASM `SWARM` deconfliction (Workshop `usaf_agm-158c_f-2a` uses `TerminalApproachDist=0.5 nm`, so only 1 ship entered its cone at activation; math & RCS scaling verified offline and by code audit).
  - Live visual spot-check of the native missile Seeker Status Header badge text (`Adv Digital` / `AESA` / `[BOL GATE]` / `[COASTING]`) by clicking an in-flight missile and toggling `Ctrl+Shift+F7` manually (MCP `selectUnit` selects platforms rather than active weapons).
- **Manual Player Sign-Off (2026-12-18):** Marked passed by user after live Harpoon floating-origin relocation fix (`GeoPosition`-anchored INS coast), live `t=0` environment refresh (`SK-01`), and SARH/mid-course/EW-jammed overlay telemetry fixes (`SK2-06` BOL spread waived as not needed for manual testing).
