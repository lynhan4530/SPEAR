# SPEAR Radar

Realistic radar physics across ships, submarines, land sites, and aircraft — replacing vanilla flat penalties and omnidirectional detection bubbles with real-world clutter, weather attenuation, fire-control track memory, planar array scan loss, physical sweep cadences, and overhead cones of silence.

Covers **1,254** pre-classified Vanilla and Workshop radars out of the box, with automatic fallback classification for any new mod radar.

## Feature Guides

- **[Propagation, Clutter, Weather & FCR Memory](radar/propagation-and-weather.md)** — Sea and land look-down clutter, clutter-gated Doppler notching, sea-skimmer multipath and wave-crest shadowing, size-aware ship and submarine periscope sea clutter, band-specific rain/snow/fog attenuation, and realistic fire-control coast memory.
- **[Planar Array Scan Loss, Scan Cadence & Cone of Silence](radar/antenna-and-scan.md)** — Off-boresight aperture loss on fixed-face PESA/AESA fighters, Aegis cruisers, and side-looking AWACS; physical sweep speeds with 1-sweep electronic confirmation; and overhead plus AWACS underbelly cones of silence.
- **[Track Uncertainty, 2D/3D Altitude & Live Sensor Info](radar/tracking-and-sensor-info.md)** — Beamwidth- and SNR/EW-driven track uncertainty rings, FCR lock tightening and coast expansion, true 2D altitude blindness (bottom panel and map label) vs. 3D precision, live `[DL CUE]` uplink coupling, and an upgraded in-mission **Sensor Info** panel with a real SPEAR detection-range graph. *(Full Unit Reference encyclopedia cards unified in Stage 4.)*

## Quick Controls

| Control / Panel | What It Shows |
| --- | --- |
| **`F10 → SPEAR → Radar`** | Live enable/disable switches for individual radar realism layers (Look-Down, Doppler Notch, Multipath, Surface Clutter, Weather, FCR Coast, Array Scan Loss, Scan Cadence, Elevation Cone) and debug logging. |
| **`Ctrl+Shift+F6`** | Opens **SPEAR Radar Diagnostics** showing live sea state, precipitation, cloud top, loaded catalog count, event counters, selected unit's radar classes (`Topo`, `Sweep`, `Band`, `Notch`, `Coast`), and recent contact evaluations with live tags (`[LOOK-DOWN]`, `[NOTCH]`, `[MULTIPATH]`, `[WAVE]`, `[RAIN]`, `[SCAN]`, `[BLIND]`, `[ZENITH]`). |
| **Settings File** | Stored in `BepInEx/config/com.spear.seapower.cfg` under `[Radar.*]` sections. |
| **Optional Modder Overrides** | Drop a `radar_profiles.ini` (or `radar/*.ini`) into a mod folder to customize radar class, array topology, cant angle, elevation ceiling, sweep speed, or confirmation mode without modifying vanilla files. |

---

[← Back to SPEAR Documentation](../README.md) · [Technical Reference (Internal Radar Specs & Test Sheets)](../internal/Radar/README.md)
