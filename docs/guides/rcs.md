# DynamicRCS — Radar Signatures

Models realistic Radar Cross Section (RCS) signatures across aircraft, vessels, missiles, and external stores.

## Features

- **Aspect-dependent RCS** — Radar signature changes dynamically by target heading and elevation angle. → [Physics & doctrine](../internal/RCS/Standalone/docs/kb/01_VISION_AND_PHYSICS_DOCTRINE.md)
- **External stores & loadout drag** — Carried missiles, pods, and bombs increase aircraft RCS until expended. → [Game engine RCS reference](../internal/RCS/Standalone/docs/kb/02_GAME_ENGINE_RCS_REFERENCE.md)
- **Bundled RCS tables** — Includes calibrated CSV profiles for aircraft, stores, missiles, and vessels. → [RCS tables](../../data/rcs_tables/)
- **Automatic Workshop support** — Applies dynamic RCS rules to vanilla and Workshop units without `.ini` edits. → [Compatibility notes](../internal/RCS/Standalone/docs/kb/03_ECOSYSTEM_AND_COMPATIBILITY.md)
- **In-game RCS diagnostics** — Inspect live RCS values and active modifiers for any selected unit. → [Integration & controls](../internal/RCS/INTEGRATION.md)

## Quick Controls

- **Diagnostics window:** Press **Ctrl+Shift+F9** or open **F10 → SPEAR → Diagnostics** beside RCS.
- **Standalone coexistence:** If standalone *SP_DynamicRCS* is enabled, SPEAR yields RCS to it automatically.

---

[← Back to Docs Index](../README.md) · [Getting Started](getting-started.md)
