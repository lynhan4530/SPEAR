# Seeker

[All SPEAR documentation](../../README.md)

## Phased Rollout (Updated 2026-12-16)

| Phase | Focus | Status |
|---|---|---|
| **Phase 1** | RF Propagation Foundation (`ARH` / `SARH` / `RadioCommand`: look-down clutter, monostatic & bistatic Doppler notch, sea-skimmer multipath & wave shadowing, static low-alt dice replacement) | **DONE** (`521ab3f`) |
| **Phase 2** | Verified RF Antenna Physics (`Mechanical` vs. true `AESA` + $\cos\theta$ scan loss, cited gimbal limits), Zero-Cheat Blind 3D INS Coast / Published IMU Drift / `[DL CUE]`, and Authentic Pre-Launch BOL Salvo Search-Box Stagger | **DONE** (Player-Signed Off 2026-12-17) |
| **Phase 3** | Zero-Dice Physical Expanding Chaff Clouds & Active RF Repeaters (`ARH` / `SARH` / `RadioCommand`, unified with `SPEAR.EW` & `SPEAR.RCS`) | **DONE** (Player-Signed Off 2026-12-20) |
| **Phase 4** | Non-RF Optical Seekers (`TV / EO Contrast` + `Laser` atmospheric extinction) | **Implemented** (`feat/seeker-optical-tv-laser` PR open — [PHASE_4_OPTICAL_TV_LASER.md](PHASE_4_OPTICAL_TV_LASER.md)) |
| **Phase 5** | Zero-Dice Physical `IR / IIR` Seekers (Air + ASuW/Land) & Clean `SPEAR.IR` Split (move IR-missile seeker hooks out of `SPEAR.IR`; keep `SPEAR.IR` strictly for target thermal physics + platform IRST/FLIR) | **DONE** — Live QA Verified ([PHASE_5_IR_SEEKERS_AND_SPLIT.md](PHASE_5_IR_SEEKERS_AND_SPLIT.md), [Test Table](PHASE_5_MANUAL_TEST.md)) |

## Documents

- [Seeker Data Catalogs (`data/seeker_tables/`)](../../../data/seeker_tables/README.md) — full Vanilla + Workshop inventory (8 CSV tables: 990 guided munitions across RF, IR/IIR, TV/EO, Laser, ARM + 27 countermeasures + 59 laser designators, regenerated via `python tools/scan_seeker_catalog.py`).
- [Seeker Discovery & Live-Engine Analysis](SEEKER_DISCOVERY_AND_ANALYSIS.md) — live `Seapower-Scripts.dll` audit (all 6 air/surface seeker classes, 2,643 Vanilla + Workshop `.ini` files, look-down/Doppler notch, sea-skimmer multipath/wave shadowing, TV/Laser/IIR gaps, and approved 5-phase roadmap).
- [Phase 1 Design Spec — Look-Down Clutter, Doppler Notch, Sea-Skimmer Multipath & Wave Shadowing](PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md) — shared `SPEAR.Core` environment/propagation/classifier foundation, RF seeker patches, static low-altitude penalty replacement, and UI diagnostics.
- [Phase 1 Manual In-Game Verification Sheet](PHASE_1_MANUAL_TEST.md) — base-game test mission (`SPEAR-Seeker-01-Phase1.ini`), 7-case checklist (`SK-01`–`SK-07`), and 2026-12-15 live QA record.
- [Phase 2 Design Spec — Verified RF Antenna Physics, Zero-Cheat Blind INS Coast & Real-Doctrine Salvo Programming](PHASE_2_KINEMATICS_COAST_SALVO.md) — truthful `Mechanical` vs. `AESA` classification + $\cos\theta$ scan loss, cited hardware gimbal limits, fixing vanilla's live-altitude/live-position dead-reckoning cheats, published tactical IMU drift, `[DL CUE]`, and zero-fiction pre-launch BOL stagger.
- [Phase 2 Manual In-Game Verification Sheet](PHASE_2_MANUAL_TEST.md) — base-game test mission (`SPEAR-Seeker-02-Phase2.ini`), 6-case gameplay checklist (`SK2-01`–`SK2-06`), and `seeker_profiles.ini` external profile bridge checks.
- [Phase 3 Design Spec — Zero-Dice Physical Expanding Chaff Clouds & Active RF Decoys](PHASE_3_PHYSICAL_CHAFF.md) — physical bloom/wind/sink/Nulka kinematics, calibrated peak RCS + `SPEAR.RCS` synergy, bistatic SARH/Command competition, direct `SPEAR.EW` RGPO/Noise/HOJ unification, and continuous centroid pull → INS reacquire.
- [Phase 3 Manual & Automated QA Test Table](PHASE_3_MANUAL_TEST.md) — base-game test mission (`SPEAR-Seeker-03-Chaff.ini`), 8-case checklist (`SK3-01`–`SK3-08`), and live QA verification record.
- [Phase 4 Design Spec — Optical Seekers (`TV / EO Contrast` & `Laser` Atmospheric Extinction)](PHASE_4_OPTICAL_TV_LASER.md) — approved Option A (strict overcast + future `SPEAR.AI`), two-leg 1.064 µm laser extinction, daylight-only pod audit, `Starstreak` beam-rider flag, TV/EO contrast, and gimbal/coast plan.
- [Phase 5 Design Spec — Zero-Dice Physical `IR / IIR` Seekers & Clean `SPEAR.IR` Split](PHASE_5_IR_SEEKERS_AND_SPLIT.md) — `SPEAR.IR` ↔ `SPEAR.Seeker` split map, zero-dice flare/ship-IR-decoy spectral competition, physical laser DIRCM & legacy IRCM, ASuW/Land IIR + complete mis-tagged exclusions, slew/coast/default-trap fixes, UI ownership (`Ctrl+Shift+F7` vs `Ctrl+Shift+F11`), and `IR-01`–`IR-15` invariants.
- [Phase 5 Manual & Automated QA Test Table](PHASE_5_MANUAL_TEST.md) — base-game (`SPEAR-Seeker-05-IR.ini`) & era-tier (`SPEAR-Seeker-05-IR-EraTier.ini`) missions, 8-case checklist (`SK5-01`–`SK5-08`), and live QA verification record.
- [Sea-Skimmer Wave-Crest Strike Risk & Land-Attack Navigation Degradation](SEA_SKIMMER_HAZARDS_AND_LAND_ATTACK_NAV.md) — Rayleigh/Forristall wave-crest hazard, adaptive digital RADALT floor, historical LACM nav matrix (`INS`/`GNSS`/`TERCOM`/`DSMAC`/`TerminalIir`), L-band GNSS jamming, and manual QA checklist (`SK6-01`–`SK6-06`).
- [Sea-Skimmer & Land-Attack Nav Comprehensive Test Table](SEA_SKIMMER_AND_LAND_NAV_TEST_TABLE.md) — core, edge-case, regression, and 990-munition vanilla + Workshop coverage tables (`WH-01`–`WH-14`, `LN-01`–`LN-16`, `RG-01`–`RG-12`).
- [Player Guide — Physical Expanding Chaff & Active RF Decoys](https://github.com/lynhan4530/SPEAR/wiki/Seeker-Physical-Chaff) — human-readable player manual.
- [Shared Radar and Seeker foundation](../Shared/RADAR_AND_SEEKER.md)

**Compatibility policy:** Do not add cross-mod compatibility with *ExtendedGuidance*.
