# Radar

[All SPEAR documentation](../../README.md) · [Player Guide](../../guides/radar.md)

## Documents

- [Radar Data Catalog (`data/radar_tables/`)](../../../data/radar_tables/README.md) — scanned Vanilla + Workshop radar inventory (`1,254` profiles, regenerated via `python tools/scan_radar_catalog.py`).
- [Radar Discovery & Live-Engine Analysis](RADAR_DISCOVERY_AND_ANALYSIS.md) — live `Seapower-Scripts.dll` audit of vanilla radar, look-down, FCR, weather, and hook boundaries.
- [Phase 1 Spec — Classification, Clutter, Doppler Notch, Multipath, Surface/Periscope Sea Clutter, ITU-R Weather & FCR Coast Hysteresis](PHASE_1_RADAR_PROPAGATION.md) — locked physics, parameters, and the 18-item Implementation Pitfalls & Mandatory Invariants checklist.
- [Phase 1 Manual Verification Sheet](PHASE_1_MANUAL_TEST.md) — base-game test mission (`SPEAR-Radar-01-Phase1.ini`) and `RD-01`–`RD-08` checklist.
- [Phase 2 Spec — Antenna Scan Loss, Scan Cadence & Elevation Envelope](PHASE_2_ANTENNA_AND_SCAN.md) — locked planar array scan loss, physical scan/confirmation cadence, zenith cone-of-silence, and Passes 1–7 forensic invariants checklist (`#34–#51`).
- [Phase 2 Manual Verification Sheet](PHASE_2_MANUAL_TEST.md) — base-game test mission (`SPEAR-Radar-02-Phase2.ini`) and `RD2-01`–`RD2-08` checklist.
- [Shared Radar and Seeker foundation](../Shared/RADAR_AND_SEEKER.md)

**Compatibility policy:** Do not add cross-mod compatibility with *ExtendedGuidance*.
