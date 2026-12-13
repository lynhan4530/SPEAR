# CEC — Network Datalink

Simulates Cooperative Engagement Capability (CEC) track sharing, network roles, and progressive battle-damage degradation.

## Features

- **4-tier datalink sharing** — Shares tracks across compatible ships, aircraft, and AWACS based on platform tier and role. → [Modder & profile guide](../internal/CEC/Standalone/docs/MODDER_GUIDE.md)
- **Equipment diagnostics panel** — Side-by-side view of configured CEC profile, observed sensors, and game config. → [Equipment diagnostics](../internal/CEC/README.md#equipment-diagnostics)
- **Simulated CEC damage degradation** — Damaged air-search radars reduce sharing tier, peer range, EW resistance, and refresh rate. → [Simulated CEC module](../internal/CEC/README.md#simulated-cec-module)
- **Repair recovery** — Restoring damaged air-search radars recovers datalink capacity and reach. → [Module damage discovery](../internal/CEC/MODULE_DAMAGE_DISCOVERY.md)
- **Optional external profiles** — Customize or override unit CEC tiers via `cec_profiles.ini`. → [Profile template](../../workshop/cec_profiles.template.ini)

## Quick Controls

- **Diagnostics window:** Select a unit and press **Alt+F10** or **Ctrl+F10** (or open **F10 → SPEAR → Diagnostics** beside CEC).
- **Disable damage rule:** Set `RadarDamageDisablesLink = false` under `[CEC.Simulation]` in `BepInEx/config/com.spear.seapower.cfg`.

---

[← Back to Docs Index](../README.md) · [Getting Started](getting-started.md)
