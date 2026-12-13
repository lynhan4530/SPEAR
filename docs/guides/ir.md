# DynamicIR — Thermal Signatures

Replaces flat infrared values with a dual-band thermal model for aircraft, ships, helicopters, sensors, and IR missiles.

## Features

- **Afterburner & thermal inertia** — Models dry vs. afterburner exhausts, spool-up/cool-down lag, and supersonic skin heating. → [Thermal Signatures](ir/thermal-signatures.md#aircraft-afterburners--thermal-inertia)
- **Warships, fires & helicopters** — Differentiates propulsion types, shipboard fire beacons, and cool-exhaust helicopters. → [Thermal Signatures](ir/thermal-signatures.md#warships-fires--helicopters)
- **Extended IRST & FLIR ranges** — Lifts the 15 nmi infrared sensor cap for realistic long-range tracking. → [Seekers & Environment](ir/seekers-and-environment.md#extended-irst--flir-detection)
- **Calibrated seekers, flares & DIRCM** — Models Gen 1–5 IR seekers, throttle-aware flare spoofing, and DIRCM defense. → [Seekers & Environment](ir/seekers-and-environment.md#calibrated-ir-missile-seekers-flares--dircm)
- **Weather, sea glint & Chase the Sun** — Models night contrast, ocean glare, clouds, and solar seeker spoofing. → [Seekers & Environment](ir/seekers-and-environment.md#environment-sea-glint--chase-the-sun)

## Quick Controls

- **Diagnostics window:** Press **Ctrl+Shift+F11** or open **F10 → SPEAR → Diagnostics** beside IR.

---

[← Back to Docs Index](../README.md) · [Getting Started](getting-started.md) · [Technical Reference](../internal/IR/README.md)
