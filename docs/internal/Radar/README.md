# Radar

[All SPEAR documentation](../../README.md) · [Player Guide](https://github.com/lynhan4530/SPEAR/wiki/Radar)

## Documents

- [Radar Data Catalog (`data/radar_tables/`)](../../../data/radar_tables/README.md) — scanned Vanilla + Workshop radar inventory (`1,254` profiles, regenerated via `python tools/scan_radar_catalog.py`).
- [Radar Discovery & Live-Engine Analysis](RADAR_DISCOVERY_AND_ANALYSIS.md) — live `Seapower-Scripts.dll` audit of vanilla radar, look-down, FCR, weather, and hook boundaries.
- [Phase 1 Spec — Classification, Clutter, Doppler Notch, Multipath, Surface/Periscope Sea Clutter, ITU-R Weather & FCR Coast Hysteresis](PHASE_1_RADAR_PROPAGATION.md) — locked physics, parameters, and the 18-item Implementation Pitfalls & Mandatory Invariants checklist.
- [Phase 1 Manual Verification Sheet](PHASE_1_MANUAL_TEST.md) — base-game test mission (`SPEAR-Radar-01-Phase1.ini`) and `RD-01`–`RD-08` checklist.
- [Phase 2 Spec — Antenna Scan Loss, Scan Cadence & Elevation Envelope](PHASE_2_ANTENNA_AND_SCAN.md) — locked planar array scan loss, physical scan/confirmation cadence, zenith cone-of-silence, and Passes 1–7 forensic invariants checklist (`#34–#51`).
- [Phase 2 Manual Verification Sheet](PHASE_2_MANUAL_TEST.md) — base-game test mission (`SPEAR-Radar-02-Phase2.ini`) and `RD2-01`–`RD2-08` checklist.
- [Phase 3 Spec — Track Uncertainty, 2D/3D Altitude, Cross-Pillar Coupling & Live Sensor Info](PHASE_3_TRACKING_AND_UI.md) — implemented & forensically hardened (11-pass pre-impl + post-impl & live QA audit): linear `1σ` TMA vs. `Radar.cs` squaring fix, sweep-1 bearing-only TMA seed (`1.01×` `bestTrack` guard), non-singular FCR lock + max-zoom zero-ring collapse, `Vehicle.HasLiveTrack` OODA/CEC/EW/Seeker compatibility, `UseInstantWaveShadow` eval-cache isolation, true 2D altitude masking (bottom HUD + `MapUnitViewModel.ContactInfoLine3` at `Priority.High` + stale expiry + AI air-combat null-altitude guards), `GuidancePenaltyIsolationPatch` fixing sticky `Backup sensor` tooltips, Workshop fake-radar IRST & synthetic datalink bypasses, `RCS`/`EW`/`CEC`/`Seeker [DL CUE]` coupling, live `SensorInfoTabViewModel` + `PlotRadar` SPEAR range graph, and Pitfalls `#52–#98` *(Unit Reference encyclopedia cards deferred to Stage 4)*.
- [Phase 3 Manual Verification Sheet](PHASE_3_MANUAL_TEST.md) — unified Era 1–5 + AESA master mission (`SPEAR-Radar-03-Phase3-AESA.ini`), vanilla fallback (`SPEAR-Radar-03-Phase3.ini`), and `RD3-01`–`RD3-13` checklist (**PASSED — Player Signed Off 2026-12-21**).
- [Phase 4 Spec — Passive Chaff Clutter, Shadowing & CW Illuminator Attenuation](PHASE_4_CHAFF_CLUTTER.md) — implemented & verified (38-bug audit + live QA `RD4-01`–`RD4-04` passed + 3 post-QA fixes): exact 3D sea-clamped ellipsoid geometry (no altitude shortcut), 2D fan-beam clutter, range-independent same-cell `C/S` + cubic STC standoff rolloff, band weights (`X/Ku 1.0`, `C 0.55`, `S 0.30`, `L 0.10`, `UHF/VHF 0.04`), moving-host Doppler vs. live cloud drift, additive `S/(N+C+J+C_chaff)` power-sum, shared zero-GC `ChaffCloudRegistry` in `SPEAR.Game`, and 1-way `AN/SPG-62`/SARH/RadioCommand illuminator path loss with `3.0 s` soft-drop hysteresis.
- [Phase 4 Manual Verification Sheet](PHASE_4_MANUAL_TEST.md) — base-game test mission (`SPEAR-Radar-04-Chaff.ini`) and `RD4-01`–`RD4-07` checklist.
- [Shared Radar and Seeker foundation](../Shared/RADAR_AND_SEEKER.md)

**Compatibility policy:** Do not add cross-mod compatibility with *ExtendedGuidance*.
