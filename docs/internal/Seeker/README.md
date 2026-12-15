# Seeker

[All SPEAR documentation](../../README.md)

## Phased Rollout (Updated 2026-12-15)

| Phase | Focus | Status |
|---|---|---|
| **Phase 1** | RF Propagation Foundation (`ARH` / `SARH` / `RadioCommand`: look-down clutter, monostatic & bistatic Doppler notch, sea-skimmer multipath & wave shadowing, static low-alt dice replacement) | **DONE** (`521ab3f`) |
| **Phase 2** | Verified RF Antenna Physics (`Mechanical` vs. true `AESA` + $\cos\theta$ scan loss, cited gimbal limits), Zero-Cheat Blind 3D INS Coast / Published IMU Drift / `[DL CUE]`, and Authentic Pre-Launch BOL Salvo Search-Box Stagger | **Implemented & Offline-Verified** (Live QA pending) |
| **Phase 3** | Zero-Dice Physical Expanding Chaff Clouds (RF `ARH` / `SARH` / `RadioCommand` unified with `SPEAR.EW`) | Planned |
| **Phase 4** | Non-RF Optical Seekers (`TV / EO Contrast` + `Laser` atmospheric extinction) | Planned |
| **Phase 5** | Zero-Dice Physical `IR / IIR` Seekers (Air + ASuW/Land) & Clean `SPEAR.IR` Split (move IR-missile seeker hooks out of `SPEAR.IR`; keep `SPEAR.IR` strictly for target thermal physics + platform IRST/FLIR) | Planned |

## Documents

- [Seeker Data Catalogs (`data/seeker_tables/`)](../../../data/seeker_tables/README.md) — full Vanilla + Workshop inventory (8 CSV tables: 990 guided munitions across RF, IR/IIR, TV/EO, Laser, ARM + 27 countermeasures + 59 laser designators, regenerated via `python tools/scan_seeker_catalog.py`).
- [Seeker Discovery & Live-Engine Analysis](SEEKER_DISCOVERY_AND_ANALYSIS.md) — live `Seapower-Scripts.dll` audit (all 6 air/surface seeker classes, 2,643 Vanilla + Workshop `.ini` files, look-down/Doppler notch, sea-skimmer multipath/wave shadowing, TV/Laser/IIR gaps, and approved 5-phase roadmap).
- [Phase 1 Design Spec — Look-Down Clutter, Doppler Notch, Sea-Skimmer Multipath & Wave Shadowing](PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md) — shared `SPEAR.Core` environment/propagation/classifier foundation, RF seeker patches, static low-altitude penalty replacement, and UI diagnostics.
- [Phase 1 Manual In-Game Verification Sheet](PHASE_1_MANUAL_TEST.md) — base-game test mission (`SPEAR-Seeker-01-Phase1.ini`), 7-case checklist (`SK-01`–`SK-07`), and 2026-12-15 live QA record.
- [Phase 2 Design Spec — Verified RF Antenna Physics, Zero-Cheat Blind INS Coast & Real-Doctrine Salvo Programming](PHASE_2_KINEMATICS_COAST_SALVO.md) — truthful `Mechanical` vs. `AESA` classification + $\cos\theta$ scan loss, cited hardware gimbal limits, fixing vanilla's live-altitude/live-position dead-reckoning cheats, published tactical IMU drift, `[DL CUE]`, and zero-fiction pre-launch BOL stagger.
- [Phase 2 Manual In-Game Verification Sheet](PHASE_2_MANUAL_TEST.md) — base-game test mission (`SPEAR-Seeker-02-Phase2.ini`), 6-case gameplay checklist (`SK2-01`–`SK2-06`), and `seeker_profiles.ini` external profile bridge checks.
- [Shared Radar and Seeker foundation](../Shared/RADAR_AND_SEEKER.md)

**Compatibility policy:** Do not add cross-mod compatibility with *ExtendedGuidance*.
