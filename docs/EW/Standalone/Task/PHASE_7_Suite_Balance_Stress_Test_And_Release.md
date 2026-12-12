# Phase 7 — 4-Mod Suite Balance, Stress Testing & Release Packaging

> **Status**: `[ ] Not Started`  
> **Prerequisites**: Phases 1–6 complete and verified in-game.  
> **Milestone Goal**: Calibrate Cold War and Modern EW balance across the full 4-mod realism suite (`CecMod` + `SP_DynamicRCS` + `SP_DynamicIR` + `SP_DynamicEW`) + *ExtendedGuidance* + *Pacific 2027*, verify zero-GC frame-time stability, and package for Steam Workshop.  
> **Reference**: [04_WORKFLOWS_AND_BUILD_STANDARDS.md](file:///G:/Project/DynamicEW/docs/kb/04_WORKFLOWS_AND_BUILD_STANDARDS.md) | [stage_workshop.ps1.ref](file:///G:/Project/DynamicEW/docs/reference_templates/stage_workshop.ps1.ref)

---

## 1. Full-Suite Balance Calibration
- [ ] Run Cold War (1980s) carrier/surface/land-SAM matchups with all 4 suite mods active and tune burn-through, sidelobe bleed, and chaff synergy.
- [ ] Run Modern (2020s) matchups (F-35 / J-20 / EA-18G / DDG-125 / Type 055 / SA-10 & Patriot SAMs) with *ExtendedGuidance* and *Pacific 2027* active; verify stealth + EMCON + `CecMod` off-axis engagement + IRST (`SP_DynamicIR`) interplay feels authentic and balanced.

## 2. Zero-GC & Performance Stress Test
- [ ] Stress-test large carrier battle scenarios (many active radars, jammers, and 50+ simultaneous missiles in flight).
- [ ] Confirm zero frame-time spikes, zero hot-loop heap allocations, and zero dictionary/entity memory leaks across mission restarts and unit destruction.

## 3. Documentation & Knowledge Base Final Sync
- [ ] Update [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md), `docs/kb/`, [AGENTS.md](file:///G:/Project/DynamicEW/AGENTS.md), [CHANGELOG.md](file:///G:/Project/DynamicEW/CHANGELOG.md), and [Task/OVERVIEW.md](file:///G:/Project/DynamicEW/Task/OVERVIEW.md) to reflect final `1.0` behavior.

## 4. Workshop & `StreamingAssets` Packaging
- [x] Author `stage_workshop.ps1` (based on [stage_workshop.ps1.ref](file:///G:/Project/DynamicEW/docs/reference_templates/stage_workshop.ps1.ref)) and `_info.ini` (based on [_info.ini.ref](file:///G:/Project/DynamicEW/docs/reference_templates/_info.ini.ref)).
- [x] Create `preview.jpg` strictly under `1,000,000` bytes for Steam Workshop.
- [ ] Update `workshop/_info.ini` for `v1.0.0` feature parity, re-run `stage_workshop.ps1` to `dist\DynamicEwMod\` and `<GameDir>\Sea Power_Data\StreamingAssets\DynamicEwMod\`, and verify Steam Workshop size/metadata.
- [ ] Add a **Known Incompatible / Over-Jamming Workshop Mods** notice to the Steam Workshop description & release notes for **`KC-135 Stratotanker`** (`3722749887`), **`Tu-95MS`** (`3715323261`), and **`RAN and RCN Sea Kings MOD`** (`3464481818`) (unless fixed by their authors), explaining that their stale `systems/sensors.ini` overrides vanilla `JamToSignalBurnThroughRatio=30.0` down to `3.0` (10× stronger jamming / ~44% shorter burn-through / exaggerated friendly EMI).
- [ ] Deploy `DynamicEW-P7-TC*` stress-test mission (naval + air + land SAMs) to `tests\missions\` and `StreamingAssets\user\missions\` (documented in [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).

## 5. In-Game Release Verification Checklist
- [ ] Launch *Sea Power* with the packaged `StreamingAssets\DynamicEwMod\` folder + `CecMod` + `SP_DynamicRCS` + `SP_DynamicIR` + *ExtendedGuidance* + *Pacific 2027* and verify zero Harmony/log errors.
- [ ] Spot-check `Unit Status → Electronic Warfare`, F10 debug menu (`Ctrl+Shift+F12`), terminal missile defense, escort bubbles, airborne EW power / 3D jamming vectors, Phase 6 Shot Caller & EW Racetrack, and `CecMod` triangulation in a live scenario (including land SAMs).
