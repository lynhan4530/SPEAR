# SPEAR.Seeker Phase 4 — Optical Seekers Master Manual Test Sheet

**Branch:** `feat/seeker-optical-tv-laser`  
**Spec:** [PHASE_4_OPTICAL_TV_LASER.md](../../docs/internal/Seeker/PHASE_4_OPTICAL_TV_LASER.md)  
**Diagnostics:** `Ctrl+Shift+F7` (**SPEAR Seeker Diagnostics** → **Optical / Laser & TV** section)

## Companion Missions & Detailed Tables (100% Vanilla Base-Game Assets)
- **Laser Overcast & Fog:** [SPEAR-Seeker-04-Laser.md](SPEAR-Seeker-04-Laser.md) — `SPEAR-Seeker-04-Laser.ini`, `SPEAR-Seeker-04-Laser-Fog.ini` (`LS-01`–`LS-04` **PASS Live 2026-12-23**; `LS-05`–`LS-08` Offline verified)
- **TV/EO Contrast, Dusk Glare & Datalink:** [SPEAR-Seeker-04-TV.md](SPEAR-Seeker-04-TV.md) — `SPEAR-Seeker-04-TV.ini`, `SPEAR-Seeker-04-TV-Dusk.ini` (`TV-01` **PASS Live 2026-12-23**; `TV-02`/`TV-03` Live flight clean + Offline verified; `TV-04`–`TV-06` Offline verified)

## Gimbal Tracking, Ballistic Coasting & Reacquisition Checks

| Test Case (ID / Scenario) | How to Test | Condition | Expected Result | Status |
|---|---|---|---|---|
| `GC-01` — Off-boresight gimbal tracking (`TV` & `Laser`) | In `SPEAR-Seeker-04-TV.ini` or `SPEAR-Seeker-04-Laser.ini` (under deck), launch against a crossing/offset target and watch `OffB` in `Ctrl+Shift+F7`. | Active seeker inside `TerminalApproachDist` (`5 nm` AGM-65B, `2 nm` Walleye II, immediate for AGM-123). | `OffB` tracks smoothly within hardware gimbal stop (`±27°` AGM-65B, `±22°` Walleye II, `±30°` AGM-123) and shows `[GIMBAL LIMIT]` if exceeded. | Offline verified + live flight clean *(Live 2026-12-23: `AGM-65B` hit `01:11`, `AGM-62` hit `01:41` + secondary explosion, `5/5` `203mm CLGP` hits, `0` new errors; exact `OffB` readout verified offline in `SPEAR.Seeker.Tests`)* |
| `GC-02` — Ballistic coast & reacquisition | Briefly break laser designation (toggle pod OFF then ON within `5 s` during `AGM-123` terminal glide under deck) while watching `Ctrl+Shift+F7`. | Previously locked `LaserSalh` weapon loses spot temporarily. | Holds last echo as `COASTING` up to `5.0 s` (`3.5 s` Early TV, `5.0 s` Modern EO) without peeking at fresh coordinates; flashes `[REACQ]` for `2.0 s` when spot returns. | Offline verified *(pod OFF→ON `<5 s` manual check optional)* |
| `GC-03` — Zero-error & patch cleanliness | Launch any combination of `AGM-123`, `203mm CLGP`, `AGM-65B`, and `Walleye II`, then check `BepInEx/LogOutput.log`. | Active SPEAR Stage 2 profile. | `0` SPEAR patch errors and `0` runtime exceptions from optical patches. | **PASS** *(Live 2026-12-23: `38` Seeker methods patched, `0` patch errors, catalogs `67/59/36`, `0` new errors/exceptions across Laser + TV + CLGP runs — startup baseline `7`/`8` unchanged)* |
| `GC-04` — Airborne laser pod banking/body masking | In `SPEAR-Seeker-04-Laser.ini`, select under-deck **A-6E #2** (`2,000 ft`), designate **Kara**, then turn/bank away sharply (`> 12°` above wing plane) while watching `Ctrl+Shift+F7`. | Airborne belly/chin laser pod (`isAirTarget() == true`). | Pod masks cleanly (`Masked` increments, `[POD MASKED]` badge, `"Laser pod masked by aircraft body"` on manual order); `AGM-123` coasts up to `5.0 s` without tracking ground truth; shipboard `AN/TVQ-2` on **CGN Alaska** is unaffected. | Offline verified + shipboard live clean *(Live 2026-12-23: **CGN Alaska** `AN/TVQ-2` stayed unmasked for `6/6` `203mm CLGP` hits, `0` new errors; airborne bank-away `>12°` trigger verified offline in `SPEAR.Seeker.Tests`)* |
