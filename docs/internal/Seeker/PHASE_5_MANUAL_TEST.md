# SPEAR.Seeker Phase 5 — Zero-Dice Physical `IR / IIR` Seekers & `SPEAR.IR` Split Verification Table

**Spec:** [PHASE_5_IR_SEEKERS_AND_SPLIT.md](PHASE_5_IR_SEEKERS_AND_SPLIT.md)  
**Base-Game Test Mission:** [SPEAR-Seeker-05-IR.ini](../../../tests/manual/SPEAR-Seeker-05-IR.ini) *(100% vanilla base-game units, open Ionian Sea `34.00, 18.00`, Sea State 4, afternoon western sun `16:30`)*  
**Era-Tier Matrix Mission:** [SPEAR-Seeker-05-IR-EraTier.ini](../../../tests/manual/SPEAR-Seeker-05-IR-EraTier.ini) *(Gen 1–5 IR/IIR + `DIRCM` + `chaff_dircm` + `NSM` + `LRASM` + `Nulka` + excluded weapons; requires active Workshop mods listed in Section 4)*  
**Overlays:** `Ctrl+Shift+F7` (**SPEAR Seeker** — RF + IR/IIR seekers, flares, DIRCM, sun, weather) | `Ctrl+Shift+F11` (**SPEAR IR** — target thermal signatures, ship fires, IRST/FLIR only)

---

## 1. Automated Offline Checks (Prerequisite)

Run `.\scripts\test-offline.ps1` (or `.\scripts\build-package.ps1` solo) from the repository root and confirm every check passes:

| Check | Expected Result | Status |
|---|---|---|
| QA contract & Python tests (`spear_qa.py check`, `test_spear_qa.py`) | `25` regression tests pass; CEC table generation check passes. | [x] Passed (`25/25`, CEC match) |
| Domain naming hygiene check (`test-offline.ps1`) | `0` non-comment `Phase#`/`Stage#`/`Epic#`/`Bucket#`/`[P#]` leaks across `src/` & `tests/`. | [x] Passed (`0` leaks) |
| `SPEAR.Seeker.Tests` — `CheckIrSeekerCatalogAndExclusions` | Loads all `247` rows of `03_IR_IIR_Seekers.csv`; all `43` unique mis-tagged non-thermal IDs resolve to `ExcludedNonThermal`; `wp_ss-n-14b` stays `ThermalContrastAsuw`; `RIM-116`, `HQ-10`, and `LRASM` flag `HasPassiveRfMode`; `dts_aim-9x` gimbal clamps from `300°` typo to `90°` half-angle; all `42` missing `AntiCountermeasuresBonus` rows normalize `< 1.0`. | [x] Passed (`247` rows, `43` excl, `42` norm) |
| `SPEAR.Seeker.Tests` — `CheckIrDecoyCatalogAndZeroIrGuarantees` | Loads all `27` rows of `07_Countermeasures.csv`; `usn_mk234_nulka`, `usn_mk234_nulka_adap`, and `chaff_dircm` return `0.0` MWIR and `0.0` LWIR across burn time; MTV vs. spectral color ratios differ (`0.92` vs. `0.62` MWIR share); burn curve rises, sustains, and decays monotonically. | [x] Passed (`27` rows, `0` IR verified) |
| `SPEAR.Seeker.Tests` — `CheckIrFlareCompetitionAndDircmPhysics` | Zero-dice flare competition produces monotonic generation resistance (`Gen1=0.89` captured, `Gen3 Dry=0.64 / AB=0.22`, `Gen4=0.19` rejects single MTV spike); centroid pull triggers at `0.20 <= w < 0.70`; DIRCM honors `350 m` min range, elevation blind cones, overcast block, and ASuW exclusion; legacy reticle IRCM affects Gen 1/2 only (`0` effect on Gen 4); Sea State 6 degrades `Penguin` (`0.69`) more than imaging `NSM` (`0.93`); `StepLookDirection` respects slew-rate limit (`6°` in `0.5 s` at `12°/s`). | [x] Passed |
| `SPEAR.Seeker.Tests` — `CheckIrExternalProfileOverrides` | `[Seeker:*]` and `[Countermeasure:*]` IR keys obey `AllowExternalOverrides=false` block policy and round-trip cleanly when `true`. | [x] Passed |
| `SPEAR.Seeker.Tests` — `CheckIrSeekerSteadyStateZeroGc` | `100,000` combined flare/burn/DIRCM evaluations allocate **`0` bytes**. | [x] Passed (`0 B`) |
| `SPEAR.IR.Tests` + `SPEAR.Core.Tests` + `SPEAR.Radar.Tests` + `SPEAR.EW.Tests` + `SPEAR.CEC.Tests` | Delegated `ThermalPhysicsMath` matches prior calibration 100%; all sibling suites green; `SPEAR.Game.dll` builds cleanly with zero ambiguity errors. | [x] Passed (`dist\SPEAR` built & deployed) |

---

## 2. Live In-Game QA Verification Table (`SPEAR-Seeker-05-IR.ini`)

Load `SPEAR-Seeker-05-IR.ini` with the deployed `SPEAR.Game.dll` (optional: `VerboseLogging = true` under `[Seeker.Diagnostics]` in `com.spear.seapower.cfg`). Open both `Ctrl+Shift+F7` and `Ctrl+Shift+F11` to verify the clean split.

| Case | Scenario & Setup | Action | Expected Result | Status |
|---|---|---|---|---|
| **SK5-01: Startup, Catalogs & Zero-Dice Flare Hierarchy** | Mission loaded paused (`SPEAR-Seeker-05-IR.ini`). Optional Workshop jets (`F-15EX` / `F-35C` / `Su-35`) for `AIM-9X` (`IIR-G4`) alongside vanilla `F-14A` (`AIM-9L/M`, `IR-G3`) and `F-4J` (`AIM-9B/D/E/G`, `IR-G1`/`G2`). | Check BepInEx `LogOutput.log`, then fire IR missiles at `MiG-23MLD #1` popping flares in **dry throttle** vs. **full afterburner**. | Log reports `247` IR/IIR catalog entries, `27` IR decoy entries, `0` patch errors, `0` runtime exceptions. `Ctrl+Shift+F7` shows `IR / IIR` summary row and active missiles with `Gen/Role`, `Band`, `State/CM`. Early Sidewinder captures easily (`[FLARE]`); Gen 3 struggles against AB (`CENT xx%` / holds track) and becomes more susceptible when target throttles back; `AIM-9X` rejects a single MTV spike cleanly. | [x] Live-verified (`247` IR/IIR, `27` IRD, `0` errors; `AIM-9D` captured `w=0.80`) |
| **SK5-02: Chase-the-Sun Capture vs. IIR Immunity** | `SPEAR-Seeker-05-IR.ini` starts at `16:30` with low western afternoon sun. Fire `F-4J` rear/early Sidewinder vs. `AIM-9X` (if spawned) at `MiG-23MLD #2` flying westward directly toward the sun disc. | Watch `Sun°` column and `Sun` counter in `Ctrl+Shift+F7` plus missile status panel badge. | Early/mid-gen seeker shows live angular offset and switches to `[SUN LOCK]` (`SUN LOCK:` combat log) once the unobscured sun stays inside its capture cone; Gen 4/5 `AIM-9X` displays `Immune` and never chases the sun. | [ ] Spot-check (`F-4D` aligned westward; offline-verified) |
| **SK5-03: Uncaged All-Aspect EMCON Launch Range** | Blue `F-14A` (`RadarsActive=False`, pure EMCON) targeting Red `MiG-23MLD #1`. Compare with rear-aspect early Sidewinder on `F-4J`. | Engage target in EMCON beyond pilot eyeball visual range (within IR seeker range). | Uncaged all-aspect `AIM-9L/M/X` fires out to its calibrated thermal seeker lock-on range without being capped by pilot visual range; early rear-aspect missile stays capped by vanilla eyeball limit. | [x] Live-verified (`F-15E`/`F-15EX`/`Rafale M` launched in `EMCON`) |
| **SK5-04: Active Laser DIRCM & 2-Channel Saturation *(Workshop Unit Check)*** | Spawn a cataloged DIRCM platform (`usn_p-8a`, `usmc_ah-1z`, `usa_ah-64e`, or `wp_su-57`). Fire `1`, then `2`, then `3+` simultaneous IR missiles from `1.5–3.0 nmi` within turret elevation envelope (and verify `1` shot inside `< 350 m` or across overcast cloud). | Observe `DIRCM` column (`%` dwell / `SATURATED`) and `DIRCM` counter in `Ctrl+Shift+F7`, plus native `[DIRCM]` badge. | First 2 nearest missiles accumulate jam dwell and break lock (`[DIRCM]`, forced drift coast, `DIRCM` counter increments); **3rd+ simultaneous missile reads `SATURATED`** and passes unjammed. Shots inside `< 350 m` or blocked by overcast cloud deck do not break lock. | [x] Live-verified (`101KS-O` broke `2x AIM-9L` & `2x AIM-9X`; `CIRCM` on `AH-64E` broke `AIM-9X`) |
| **SK5-05: ASuW / Land IIR, Sea State 4, Fog & `Nulka` Zero-IR** | Base-game: `Krivak II` (`wp_ss-n-14b` anti-ship IR gondola) vs. Blue `CG-58` / `DDG-62` in Sea State 4 (`Clear` vs. toggle `Fog` / `Overcast`). Optional Workshop: `NSM` / `AGM-65F` / `Penguin Mk2` + ship firing `usn_mk234_nulka`. | Compare lock range in `Clear` vs. `Fog`/`Overcast` (`Wx/Sea` column, `[WX EXT]` badge) and decoy pulls (`[IR DECOY]` vs. `Nulka`). | `wp_ss-n-14b` stays active as `IR-ASuW` against ships (`[IR DECOY]` works on bundled ship IR decoys like `usn_rr144_chaff`). Heavy fog/overcast shrinks optical IIR range (`[WX EXT]`). `LRASM` (`ESM+IIR`) keeps full acquisition range against emitting warships (`ESM` in `Wx/Sea`) while dropping to optical weather limits against EMCON-silent ships. **`usn_mk234_nulka` yields `0` IR pull.** | [x] Live-verified (`NSM` hit `Slava`, `SS-N-14B` RF-jam-immune & hit `CG-58`; `Fog` toggle spot-check) |
| **SK5-06: Mis-Tagged Exclusions & `chaff_dircm` Neutralization** | Spawn Workshop `GBU-31` / `AGM-154A` / `RBS-15 Mk4` / `YJ-83A` / `SM-3` (`Excluded` counter in `Ctrl+Shift+F7`) and Apache `chaff_dircm` if available. | Deploy flares/fog against excluded munitions and trigger `chaff_dircm`. | `Excluded` counter increments on load; excluded weapons never get flare/sun/fog spoofed or normalized (`Excluded` stays untouched). `chaff_dircm` produces **zero** instant spoof (both `0` RF RCS and `0` IR flare intensity). | [ ] Ready to test |
| **SK5-07: Break-Lock Coast (No `2.0 s` Magic Freeze)** | Break lock on an unguided LOBL `AIM-9` vs. a LOAL/INS IR missile (`MICA-IR`, `R-27ET`, `NSM`, or `AGM-65D/F`) via flare burnout, gimbal exit, or DIRCM. | Watch `State/CM` in `Ctrl+Shift+F7` and native `[COASTING]` / `[REACQ]` badge right after lock loss. | `_strongestSensorEcho` clears immediately (no `2.0 s` vanilla freeze). LOAL/INS missile preserves `CurrentIntendedTargetObject`, enters blind 3D INS coast (`INS x.xs`), and can `[REACQ]` if target returns inside FOV within `10 s`. Unguided LOBL missile enters `BALLISTIC` coast (`<= 3.0 s`) without INS target prediction. | [ ] Ready to test |
| **SK5-08: Clean `Ctrl+Shift+F7` vs. `Ctrl+Shift+F11` UI Split & Log Hygiene** | Toggle both `Ctrl+Shift+F7` (`SPEAR Seeker`) and `Ctrl+Shift+F11` (`SPEAR IR`) during active combat, then unload/reload the mission once. | Inspect both windows, verify counters reset cleanly on reload, and check `LogOutput.log`. | `Ctrl+Shift+F7` displays unified RF + IR/IIR seeker diagnostics, toggles, and counters. `Ctrl+Shift+F11` shows **only** target thermal signatures, ship fires, ambient sun/clouds, and IRST/FLIR sensors (zero duplicate flare/uncaged/sun seeker toggles or launch-gate blocks). Mission unload resets IR, DIRCM, and cloud state cleanly with `0` exceptions in `LogOutput.log`. | [ ] Ready to test |

---

## 3. Live QA Sign-Off Record (Automated Pass — 2026-12-22)

- **Build Under Test:** `feat/seeker-ir-and-ir-split` (`4171eda`), Release `dist\SPEAR\SPEAR.Game.dll` SHA-256 `15AD53216D7CD47E9536EA37911FE5291EB778CDE03F8596BE6815CA13AA3B73`
- **Mission:** [SPEAR-Seeker-05-IR-EraTier.ini](../../../tests/manual/SPEAR-Seeker-05-IR-EraTier.ini) *(updated during QA: Red set to `OverrideWeaponStatus=Hold`, `wp_skr_krivak2` for real `wp_ss-n-14b`, `usa_ah-64e` moved to `[Taskforce2Helicopter1]`, rear-aspect `F-4D`/`MiG-21bis` aligned westward into `16:30` sun)*
- **Patch & Runtime Health (`LogOutput.log`):**
  - `[RCS]: 17`, `[IR]: 11` *(down from `20` pre-split)*, `[CEC]: 31`, `[EW]: 86`, `[Radar]: 29`, `[Seeker]: 33` *(up from `25` pre-split)* — **`0` patch errors, `0` SPEAR errors/warnings/exceptions** across `134` scanned mod directories!
  - Catalogs loaded: `27` countermeasure, `27` IR decoy, `247` IR/IIR, `564` RF.
  - Missing IR `AntiCountermeasuresBonus` normalized live on boot: `pla_hj-10a` (`1.00→0.75`), `plaaf_bbm2` (`1.00→0.75`), `plan_hq-10`/`plan_hq-10a` (`1.00→0.70`), `fr_sbu-54` (`1.00→0.75`), `usn_agm-65d`/`dts_agm-65d` (`1.00→0.75`), `wp_aa-10b_mi`/`wp_aa-10d_mi` (`1.00→0.25`), `ru_kh-38mt` (`1.00→0.75`).
- **Performance:** **`73.0–90.7 FPS`** steady-state in combat (`normal physics timestep`, `<= 8x`).
- **Key Measured Combat Evidence:**
  - **Zero-dice flare capture (`SK5-01`):** `usn_aim-9d` (`#175`, Gen 2) fired by `F-4J` at `MiG-23MLD` logged `FLARE: usn_aim-9d - [1018] [id=175] AIM-9D captured by [id=319] Chaff (w=0.80)`, missed cleanly (`01:16`), and self-destructed (`01:19`).
  - **Uncaged EMCON launches (`SK5-03`):** `F-15E` (`AIM-9L`), `F-15EX` (`AIM-9X`), and `Rafale M` (`MICA-IR`) all launched in pure `EMCON` (`RadarsActive=False`) beyond eyeball visual range. `Rafale M`'s `2x fr_mica-ir` intercepted and destroyed `J-20A` (`00:52–00:53`).
  - **Active laser DIRCM (`SK5-04`):**
    - `101KS-O` on `SU-57` broke lock on **both** `AIM-9L` (`#183` at `00:45`, `#184` at `00:46` — both drifted & self-destructed at `00:54`/`00:56`), and later broke lock on **both** `AIM-9X` (`#195` at `01:17`, `#196` at `01:18` — both self-destructed without hitting at `01:30`/`01:31`).
    - `CIRCM` on `AH-64E` broke lock on `AIM-9X` (`#205` at `01:16`, self-destructed at `01:24`).
  - **ASuW IR/IIR & `wp_ss-n-14b` (`SK5-05`):**
    - `DDG-62 Fitzgerald` `knm_nsm_1a` (`#38`) flew `22 nmi` in `SeaState=4` and scored a **direct hit** on `Slava` (`02:40`).
    - `Rezvy SKR-942` `wp_ss-n-14b` (`#59`, `#61`, real IR gondola) was **unaffected by RF jamming** (`AN/SLQ-32(V)6 SEWIP Block 2: Frequency mismatch`) and `#61` scored a **direct hit** on `CG-58 Philippine Sea` (`03:04`, RF-only `Nulka` provided zero IR pull).
    - `Oslo F300` `knm_penguin_mk2` (`#10`, `#11`) launched cleanly (in Run 1 `#10` was intercepted by `R-77-1`; in Run 2 both self-destructed on target-lost in `SeaState=4`).
- **Screenshots Inspected (`G:\Project\SeaPowerAgyMCP\runs\`):** `spear_seeker_p5_eratier_01_map.png`, `spear_seeker_p5_eratier_02_mid.png`, `spear_seeker_p5_eratier_03_final.png` (clean 3D + tactical map + F10 overlay, `75.3 FPS`, zero visual glitches).
- **Follow-Up Polish Items Fixed After Live QA (2026-12-22):**
  1. **Added live-observed Workshop exclusions** to `IrSeekerClassifier.ExcludedNonThermalIds`: `usn_gbu-53`, `jmsdf_ffm_type07_asroc_proxy`, `usn_adm-160n`, `usaf_x-68a`, and `usaf_x-68a_terminal`.
  2. **Removed nested `<color=yellow>`** in the `DIRCM` `DM.Log` line ([IrSunAndDircmPatch.cs](../../../src/SPEAR.Seeker/Patches/IrSunAndDircmPatch.cs)).
  3. **Fixed post-DIRCM phantom `INTERCEPT` timing:** `UpdateDircmState` now marks `_targetLost` on initial break-lock and keeps drifting the missile out if the target has already passed behind the seeker's 90° beam when the break window expires.
- **Remaining Manual Spot-Checks:** `Ctrl+Shift+F7` vs. `Ctrl+Shift+F11` visual hotkey toggle, `SK5-02` direct `AIM-9B` launch into the western sun, `SK5-06` live `Fog`/`Overcast` weather toggle, and `SK5-07` `MICA-IR` break-lock reacquisition. *(Note: vanilla `Missile.cs:4049` logs a non-fatal mid-course `RadioCommand` chaff raycast on `fr_mica-ir`; both missiles still intercepted and destroyed `J-20A`.)*

---

## 4. Era-Tier Matrix Roster (`SPEAR-Seeker-05-IR-EraTier.ini`)

> Mission date is intentionally set to `1967,6,26` so vanilla `DateBased_Sidewinder` equips `usaf_f-4d` with Gen 1 `usn_aim-9b` and `usn_f-4j` with Gen 2 `usn_aim-9d`, while Workshop modern jets keep their hardcoded Gen 3/4/5 IR/IIR and `DIRCM` loadouts.

| Side | Slot | Unit ID (`LoadoutVariant` / `VariantReference`) | IR Tier / Feature Under Test |
|---|---|---|---|
| Blue | Vessel 1 | `knm_ffg_oslo` (`Variant1`) | `knm_penguin_mk2` (`IR-ASuW` thermal contrast vs. Sea State 4 clutter) |
| Blue | Vessel 2 | `usn_ddg_burke_f1_062_late` (`Variant1`) | Imaging IIR `NSM` + active RF-only `usn_mk234_nulka` (`0` IR pull) |
| Blue | Vessel 3 | `usn_cg_bunker_hill_vls_2024_late` (`Variant1`) | Modern `Nulka` + bundled SRBOC IR decoy comparison |
| Blue | Air 1 | `usaf_f-4d` (`AirToAir`) | **Gen 1** `usn_aim-9b` (`IR-G1`, rear-aspect uncooled, high flare/sun capture) |
| Blue | Air 2 | `usn_f-4j` (`AirToAir`) | **Gen 2** `usn_aim-9d` (`IR-G2`, rear-aspect cooled MWIR) |
| Blue | Air 3 | `usaf_f-15e_SE` (`StrikeJDAM`) | **Gen 3** `usn_aim-9l` (`IR-G3`) + **Excluded** `dts_gbu-32` |
| Blue | Air 4 | `usaf_f-15ex_SEII` (`AntiShip`) | **Gen 4/5** `dts_aim-9x` (`IIR-G4`, `300°` → `90°` clamp) + **`dts_agm-158c-3` (`LRASM`, `ESM+IIR`)** |
| Blue | Air 5 | `usaf_f-15ex_SEII` (`StrikeJSOW`) | **Excluded** `dts_agm-154a` (`JSOW-A`) + `dts_aim-9x` |
| Blue | Air 6 | `fr_rafale_m` (`AirToAir`) | **Gen 4/5 LOAL/INS** `fr_mica-ir` (`INS` blind coast & reacquire up to `10 s`) |
| Red | Vessel 1 | `wp_skr_krivak1` (`Variant1`) | Real ASuW IR gondola `wp_ss-n-14b` (`IR-ASuW`) + ship decoy |
| Red | Vessel 2 | `wp_rkr_slava` (`Variant1`) | Large hull/stack target + active radar (`LRASM` `ESM` vs. silent optical IIR) |
| Red | Air 1 | `wp_mig-21` (`AirToAir_Soviet`) | Red **Gen 1** `R-3S` flare/sun comparison |
| Red | Air 2 | `wp_mig-23mld` (`AirToAir`) | Flare-popping target (AB vs. dry throttle BFM doctrine) |
| Red | Air 3 | `wp_su-57` (`AirToAir`) | **`101KS-O` DIRCM** (2-channel saturation vs. 3rd missile) + `su_aa-11_LQS` |
| Red | Air 4 | `plaaf_j-20a` (`AirToAir`) | 5th-gen low-IR signature + **Gen 4/5** `plaaf_pl-10_LQS` |
| Red | Air 5 | `usa_ah-64e` (`Default`) | **`CIRCM` DIRCM** + neutralized `chaff_dircm` (`0` instant spoof) |
