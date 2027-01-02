# SPEAR Documentation

Player guides live on the **[SPEAR GitHub Wiki](https://github.com/lynhan4530/SPEAR/wiki)**. This folder holds **Internal Reference** documentation for developers and AI agents.

## Player Guides (GitHub Wiki)

- [Getting Started](https://github.com/lynhan4530/SPEAR/wiki/Getting-Started) — Installation, mod load order, compatibility, and settings
- [Pillars Overview](https://github.com/lynhan4530/SPEAR/wiki/Pillars-Overview) — Quick summary of all 10 active SPEAR modules
- [DynamicRCS](https://github.com/lynhan4530/SPEAR/wiki/DynamicRCS) — 3D aspect RCS, external stores, internal bays, plumes, and stealth warships
- [DynamicIR](https://github.com/lynhan4530/SPEAR/wiki/DynamicIR) — Dual-band MWIR/LWIR thermal signatures, ship fires, weather, and IRST/FLIR
- [CEC](https://github.com/lynhan4530/SPEAR/wiki/CEC) — 4-tier datalink sharing, realistic horizons, 1-hop relay, and battle-damage degradation
- [DynamicEW](https://github.com/lynhan4530/SPEAR/wiki/DynamicEW) — Directional jamming, RWR & MAWS warnings, anti-jam comms relay, counter-ARM, Auto-EW Crew, Compass Call, and live ELINT
- [Radar](https://github.com/lynhan4530/SPEAR/wiki/Radar) — Look-down clutter, Doppler notch, multipath, weather, planar arrays, scan cadence, track uncertainty, 2D/3D altitude, and passive chaff clutter
- [Seeker](https://github.com/lynhan4530/SPEAR/wiki/Seeker) — RF, Optical (TV/EO & Laser), and zero-dice IR/IIR missile seekers, blind 3D INS coast, physical chaff/flares, and active laser DIRCM
- [CIC](https://github.com/lynhan4530/SPEAR/wiki/CIC) — Datalink OODA truth, observable threat perception, dedicated surface/subsurface orient lane, save/load persistence, and ship-wide/per-farm VLS launch pacing
- [Guns & CIWS](https://github.com/lynhan4530/SPEAR/wiki/Guns) *(`[stable]`)* — CIWS accounting & speeds, shared 1-ch director leasing, observable CPA & Phalanx EMCON dome, naval gunnery observation & `MK45` lower hoist, swept fuze fixes, and late CIWS wrecks
- [AI](https://github.com/lynhan4530/SPEAR/wiki/AI) *(`[stable]`)* — Player-order safety, honest threat & CM gating, deconfliction, TEWA layered SAMs, AWS doctrine modes (`Ctrl+Shift+A`), `SLS`/`SSL`/`SSS`, FEZ/MEZ split, Area-AAW Coordinator, Doppler-notch evasion, signature discipline, EW standoff, ship chaff turns, helo NOE evasion, weather/night strike & LOAL envelopes, Laser Guard standoff, and AI buddy-lasing
- [AirOps](https://github.com/lynhan4530/SPEAR/wiki/AirOps) *(`[stable]`)* — Dynamic strike reach, CSG multi-carrier packages & locked TOT, spotted deck barrier, real marshaling fuel, threat-bubble routing & Hi-Lo-Lo-Hi profiles, taskforce-shared Alert-5 & CAP hysteresis, SEAD/EW multi-axis support, difficulty cadence (`2–8 min`), 5-axis AI efficiency telemetry, runtime deck classification, WOD/crosswind gates, auto wind-turns with manual helm yield, 3-tier RAST sea-state limits, sustained list/fire lockouts, and native Flight Deck status bar
- [Unit Reference](https://github.com/lynhan4530/SPEAR/wiki/Unit-Reference) — Native Encyclopedia, Sensor Reference, Weapon Reference, and live Sensor Info stat cards across all 7 sensor/C2 pillars

## Internal & Agent Reference

> [!NOTE]
> These folders contain deep technical specs, QA matrices, design plans, and historical standalone snapshots.

| Topic | Folder / Doc |
| --- | --- |
| Architecture & Vision Blueprint | [SPEAR_VISION_AND_ARCHITECTURE.md](internal/Shared/SPEAR_VISION_AND_ARCHITECTURE.md) |
| DynamicRCS | [docs/internal/RCS/](internal/RCS/) |
| DynamicIR | [docs/internal/IR/](internal/IR/) |
| CEC | [docs/internal/CEC/](internal/CEC/) |
| DynamicEW | [docs/internal/EW/](internal/EW/) |
| Radar | [docs/internal/Radar/](internal/Radar/) |
| Seeker | [docs/internal/Seeker/](internal/Seeker/) |
| CIC | [docs/internal/CIC/](internal/CIC/) |
| Guns & CIWS *(Active — `[stable]`)* | [docs/internal/Guns/](internal/Guns/) |
| AI *(Active — `[stable]`)* | [docs/internal/AI/](internal/AI/) |
| BMD *(Planned)* | [docs/internal/BMD/](internal/BMD/) |
| Damage *(Planned)* | [docs/internal/Damage/](internal/Damage/) |
| AirOps *(Active — `[stable]`)* | [docs/internal/AirOps/](internal/AirOps/) |
| Shared Core, Unit Reference, UI Localization, DCM Compat, Packaging & QA | [docs/internal/Shared/](internal/Shared/) ([UNIT_REFERENCE.md](internal/Shared/UNIT_REFERENCE.md), [UI_LOCALIZATION.md](internal/Shared/UI_LOCALIZATION.md)) |
| Archived Changelog | [CHANGELOG_ARCHIVE.md](internal/Shared/CHANGELOG_ARCHIVE.md) |
| Agent Plans & Specs | [docs/internal/superpowers/](internal/superpowers/) |

Root reference files: [AGENTS.md](../AGENTS.md) · [CHANGELOG.md](../CHANGELOG.md)
