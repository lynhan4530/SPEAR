# Thermal Signatures & Engines

DynamicIR replaces flat infrared values with a dual-band thermal model covering both hot exhaust plumes (MWIR) and warm airframes/hulls (LWIR).

<!-- Future screenshot: DynamicIR inspector showing dry vs. afterburner thermal breakdown -->

## Aircraft & Afterburners

- **Dry vs. afterburner:** Lighting afterburners multiplies your infrared signature across all aspects, especially from behind.
- **Thermal inertia:** Plumes take ~2.5 seconds to spool up on afterburner and ~8–9 seconds to cool back down after throttling back to dry power.
- **Supersonic skin heating:** Flying above Mach 1.5 heats the nose and leading edges, making fast jets visible even head-on.
- **Stealth & cooled exhausts:** 5th/6th-generation jets and dorsal-shielded flying wings have heavily reduced infrared signatures compared to legacy fighters.

## Warships, Fires & Helicopters

- **Propulsion types:** Gas turbine, steam, diesel, and nuclear/electric hulls each produce distinct thermal profiles that scale with ship speed.
- **Shipboard fires:** Active compartment fires create massive thermal blooms, turning burning ships into bright IR beacons.
- **Helicopters:** Modern helicopters with exhaust suppressors (HIRSS) run noticeably cooler than legacy utility and ASW helicopters.

---

[← Back to DynamicIR Guide](../ir.md) · [Technical Reference (Thermal Physics)](../../internal/IR/Standalone/docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md)
