# SPEAR Documentation

Documentation is split into **Player & GitHub Guides** (quick to read) and **Internal Reference** (for developers and AI agents).

## Player & GitHub Guides

- [Getting Started](guides/getting-started.md) — Installation, mod load order, and settings
- [Pillars Overview](guides/pillars.md) — Quick summary of all SPEAR modules
- [DynamicRCS](guides/rcs.md) — Radar signatures, external stores, and RCS diagnostics
- [DynamicIR](guides/ir.md) — Dual-band thermal signatures, seekers, and IR diagnostics
- [CEC](guides/cec.md) — Network datalink sharing, realistic horizons, and battle-damage degradation
- [DynamicEW](guides/ew.md) — Electronic warfare, anti-jam comms relay, counter-ARM, Auto-EW Crew, ESM, and live ELINT
- [Seeker](guides/seeker.md) — RF propagation, antenna kinematics, blind 3D INS coast, and physical chaff / active RF decoys
- [Radar](guides/radar.md) — Propagation, clutter, weather, FCR memory, planar array scan loss, scan cadence, and elevation cone of silence

## Internal & Agent Reference

> [!NOTE]
> These folders contain deep technical specs, QA matrices, design plans, and historical standalone snapshots.

| Topic | Folder |
| --- | --- |
| DynamicRCS | [docs/internal/RCS/](internal/RCS/) |
| DynamicIR | [docs/internal/IR/](internal/IR/) |
| CEC | [docs/internal/CEC/](internal/CEC/) |
| DynamicEW | [docs/internal/EW/](internal/EW/) |
| Radar (Stage 2) | [docs/internal/Radar/](internal/Radar/) ([Discovery](internal/Radar/RADAR_DISCOVERY_AND_ANALYSIS.md) · [Phase 1 Spec](internal/Radar/PHASE_1_RADAR_PROPAGATION.md) · [Phase 1 Test](internal/Radar/PHASE_1_MANUAL_TEST.md) · [Phase 2 Spec](internal/Radar/PHASE_2_ANTENNA_AND_SCAN.md) · [Phase 2 Test](internal/Radar/PHASE_2_MANUAL_TEST.md) · [Phase 3 Spec](internal/Radar/PHASE_3_TRACKING_AND_UI.md) · [Phase 3 Test](internal/Radar/PHASE_3_MANUAL_TEST.md) · [Catalog](../data/radar_tables/README.md)) |
| Seeker (Stage 2) | [docs/internal/Seeker/](internal/Seeker/) |
| Guns (Stage 3) | [docs/internal/Guns/](internal/Guns/) |
| CIC (Stage 3) | [docs/internal/CIC/](internal/CIC/) |
| Shared Core, Packaging & QA | [docs/internal/Shared/](internal/Shared/) |
| Agent Plans & Specs | [docs/internal/superpowers/](internal/superpowers/) |

Root reference files: [AGENTS.md](../AGENTS.md) · [SPEAR_VISION_AND_ARCHITECTURE.md](../SPEAR_VISION_AND_ARCHITECTURE.md) · [CHANGELOG.md](../CHANGELOG.md)
