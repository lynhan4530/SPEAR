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
| **SK2-01: Truthful Badges & Provenance** | Inspect `AIM-54A`, `AIM-7M`, `RGM-84` (and optional Workshop `AIM-120D` / `PL-15`) in the seeker header and `Ctrl+Shift+F7`. | Mechanical digital seekers display `Adv Digital`; only verified AESA seekers display `AESA`. Gimbal/IMU column shows exact `[INI]` / `[Cited]` / `[Fallback]` / `[Ext]` tags. | [ ] |
| **SK2-02: Cited Gimbal Limits & Real-Position Cone** | Fire `AIM-7M` / `AIM-54A` at crossing `MiG-23MLD` or `Tu-16P`; force high off-boresight geometry. | Lock breaks cleanly once real target position leaves `±(gimbal + SeekerFOV/2)` (no `AimPointGeoPosition` cheating); `[GIMBAL LIMIT]` appears and counter increments. | [ ] |
| **SK2-03: Blind 3D INS Coast, Drift & Reacquire** | Fire `AIM-54A` from Blue `F-14A #1` at low beaming `MiG-23MLD` (or cut F-14 radar mid-course while MiG changes altitude). | Mid-course flies blind 3D trajectory without tracking live altitude changes. On terminal notch/wave-shadow loss, missile shows `[COASTING X.Xs]` up to `5.0 s` (no instant self-destruct or AI re-fire at `3.0 s`), reacquires with `[REACQ]` if target stays in basket, or misses cleanly if target turns out. | [ ] |
| **SK2-04: SARH Illuminator-Drop Guard** | Fire `AIM-7M` (or Ticonderoga `SM-2`) at `Tu-16P`, then turn illuminator radar OFF during terminal flight. | SARH immediately cancels coast (no phantom post-drop coasting); if illuminator stays ON during a brief notch, SARH coasts up to `5.0 s` and clears `_targetLost` cleanly upon reacquire. | [ ] |
| **SK2-05: EW Jamming & HOJ Non-Interference** | Engage `Tu-16P` jammer while EW jamming is active (`SPEAR.EW` enabled). | Terminal jamming (`_deviationMagnitudeWithJam > 0`) and passive HOJ locks are never overwritten by INS coast; if EW datalink jamming breaks post-pitbull `[DL CUE]` on a datalink ARH, missile drops back to blind INS coast cleanly. | [ ] |
| **SK2-06: Pre-Launch BOL Harpoon Stagger vs RBL** | Fire a 4-missile **BOL** Harpoon salvo from Ticonderoga toward the 3-ship Red SAG (`Slava`, `Udaloy`, `Krivak`), then compare against a 4-missile **RBL** salvo clicked directly on `Slava`. | BOL missiles spread naturally across the 3-ship formation via launch-time `slot % 5` search gates (`[BOL GATE]` / `BOL Gate` counter increments); RBL missiles honor clicked-target tracking without artificial rerouting. | [ ] |

## 3. External Profile Bridge Checks (`seeker_profiles.ini`)

Use a disposable enabled test mod. Keep other mods unchanged. Record the initial settings in `[Seeker.ExternalProfiles]` and restore them afterward.

1. Open **Ctrl+Shift+F7** with Seeker enabled. Check the external profile summary. If the directory list is still pending, wait for content loading to finish and select **Reload Profiles**.
2. Copy [seeker_profiles.template.ini](../../../workshop/seeker_profiles.template.ini) into the test mod as `seeker/example.template.ini`. Reload. The file count must stay unchanged.
3. Rename the copy to `seeker/example.ini` and uncomment only `Band = X`. Reload. Expect one more file and one more accepted RF section. Add an unknown key and an unknown section — neither should add warnings.
4. Use a built-in catalog ID for the same section with `AllowExternalOverrides = false`. Reload. The blocked count should increase by one. Enable `AllowExternalOverrides = true` and reload — the override applies and shows `[Ext]` in `Ctrl+Shift+F7`.
5. Disable `EnableExternalProfiles` and reload. Check for the disabled message and removal of `[Ext]` overrides. Restore initial settings, remove the test copy, and reload.
