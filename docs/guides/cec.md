# CEC — Network Datalink

Simulates Cooperative Engagement Capability (CEC) track sharing, network roles, and progressive battle-damage degradation.

## Features

- **4-tier datalink sharing** — Networked ships, aircraft, and AWACS share live target tracks based on platform tier. → [Datalink & Damage](cec/datalink-and-damage.md#how-datalink-sharing-works)
- **Realistic datalink horizons & 1-hop relay** — Per-standard line-of-sight vs. HF groundwave reach, SATCOM cue-only fallback, and airborne/surface-ship OTH relays. → [Datalink & Damage](cec/datalink-and-damage.md#realistic-datalink-horizons--1-hop-relay)
- **Progressive radar damage** — Damaged air-search radars step down sharing tier, range, EW resistance, and refresh speed. → [Datalink & Damage](cec/datalink-and-damage.md#progressive-radar-damage)
- **Repair recovery** — Repairing damaged air-search radars automatically restores full datalink capability. → [Datalink & Damage](cec/datalink-and-damage.md#progressive-radar-damage)
- **Equipment diagnostics panel** — Inspect configured CEC tiers alongside live observed ship and aircraft sensors. → [Datalink & Damage](cec/datalink-and-damage.md#how-datalink-sharing-works)

## Quick Controls

- **Diagnostics window:** Select a unit and press **Alt+F10** or **Ctrl+F10** (or open **F10 → SPEAR → Diagnostics** beside CEC).

---

[← Back to Docs Index](../README.md) · [Getting Started](getting-started.md) · [Technical Reference](../internal/CEC/README.md)
