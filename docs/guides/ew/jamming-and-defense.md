# Jamming, Missile Defense & EW Tactics

DynamicEW turns electronic warfare into a directional, era-aware tactical layer across ships, aircraft, and missiles.

<!-- Future screenshot: Tactical Map EW Overlay showing jamming corridors and escort bubble -->

## Directional Jamming & Era Separation

- **Jamming corridors:** Jammers project directional beams rather than omnidirectional bubbles—targets inside the corridor lose radar range, while off-axis radars suffer far less.
- **Cold War vs. AESA:** Legacy dish radars suffer heavy mainlobe and sidelobe loss under jamming, while modern AESA radars resist jamming much better.
- **Friendly EMI:** Jamming on the same band as nearby friendly radars can interfere with your own sensors unless you separate bands or positions.
- **EMCON discipline:** Strict EMCON blocks all jamming (including defensive ECM). Outside EMCON, defensive ECM turns on automatically against inbound missiles and shuts off once the threat passes.

## Terminal Missile Defense & Escort Bubbles

- **Realistic soft-kills:** Jammed missiles no longer dive into the sea at a fixed range—instead they experience continuous burn-through, wide misses, and strong jammer + chaff seduction.
- **Escort bubbles & Jammer Surge:** Escort jammers screen nearby strike aircraft inside their cover bubble, and can push extra power during a temporary **Jammer Surge** before cooling down.
- **Datalink jamming & triangulation:** Jammers can disrupt enemy CEC datalinks, while two or more friendly ships/AWACS can cross-triangulate enemy jammer strobes onto the tactical map.

## Airborne Power, 3D Geometry & Cooperative EW

- **Airborne power & 3D cones:** Pod jammers draw power from airspeed (RAT) and aircraft buses, with true 3D elevation cones and multi-beam splitting on modern AESA pods.
- **Shot Caller & Racetrack Orbit:** Cooperative **Shot Caller** automatically divides threats and bands across flights or ship groups, while **Racetrack Orbit** keeps EW aircraft flying clean standoff broadside orbits (your manual orders always take priority).

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (EW Overview & Phases)](../../internal/EW/Standalone/Task/OVERVIEW.md)
