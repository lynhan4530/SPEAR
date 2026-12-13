# DynamicIR — Thermal Signatures

Replaces flat infrared values with a dual-band MWIR/LWIR thermal engine for aircraft, ships, helicopters, sensors, and IR missiles.

## Features

- **Dual-band MWIR & LWIR engine** — Models dry/afterburner exhausts, spool-up/cool-down inertia, and Mach 1.5+ skin heating. → [Thermal physics](../internal/IR/Standalone/docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md)
- **Extended IRST & FLIR ranges** — Lifts the vanilla 15 nmi sensor cap on systems like `OLS-27`, `TP-23M`, and `FLIR`. → [IR overview](../internal/IR/Standalone/README.md#core-features-vanilla-sea-power-out-of-the-box)
- **Calibrated IR missile seekers** — Models Gen 1–5 seeker aspect limits, flare resistance, and uncaged all-aspect launches. → [IR overview](../internal/IR/Standalone/README.md#core-features-vanilla-sea-power-out-of-the-box)
- **Warship & helicopter signatures** — Differentiates gas turbine, steam, diesel, nuclear hulls, shipboard fires, and HIRSS helos. → [IR overview](../internal/IR/Standalone/README.md#core-features-vanilla-sea-power-out-of-the-box)
- **Environmental IR & Chase the Sun** — Models night contrast, sea clutter/glint, cloud attenuation, and solar seeker spoofing. → [IR overview](../internal/IR/Standalone/README.md#core-features-vanilla-sea-power-out-of-the-box)
- **Stealth & modern unit support** — Covers 5th/6th-gen jets, stealth warships, IIR missiles, and DIRCM equipment. → [IR overview](../internal/IR/Standalone/README.md#modern-units--workshop-mod-support)

## Quick Controls

- **Diagnostics window:** Press **Ctrl+Shift+F11** or open **F10 → SPEAR → Diagnostics** beside IR.
- **Standalone coexistence:** If standalone *DynamicIR* is enabled, SPEAR yields IR to it automatically.

---

[← Back to Docs Index](../README.md) · [Getting Started](getting-started.md)
