# DynamicEW — Electronic Warfare & ELINT

Models directional radar jamming, missile defense, cooperative EW tactics, passive ESM intercepts, and live ELINT reporting.

## Features

- **Directional jamming & era separation** — Models jamming corridors, sidelobes, and Cold War vs. AESA burn-through. → [Phase 1 notes](../internal/EW/Standalone/Task/PHASE_1_Core_RF_Jamming_And_Energy_Strip.md)
- **Terminal missile defense & chaff** — Replaces sudden sea-dives with continuous burn-through, vector misses, and jam+chaff synergy. → [Phase 2 notes](../internal/EW/Standalone/Task/PHASE_2_Terminal_Missile_Defense_And_Chaff.md)
- **Escort bubbles & jammer surge** — Protects strike groups inside escort cover and adds thermal surge cooldowns. → [Phase 3 notes](../internal/EW/Standalone/Task/PHASE_3_Escort_Bubbles_And_Multi_Pod_Focusing.md)
- **CEC datalink jamming & triangulation** — Disrupts peer datalinks and cross-triangulates jammer strobes across units. → [Phase 4 notes](../internal/EW/Standalone/Task/PHASE_4_Networked_EW_And_CecMod_Synergy.md)
- **Airborne power, 3D vectors & MultiBeamAESA** — Models RAT airspeed power, fuel drag, 3D elevation cones, and multi-beam splitting. → [Phase 5 notes](../internal/EW/Standalone/Task/PHASE_5_Airborne_EW_Power_And_3D_Jamming.md)
- **Shot Caller & Racetrack Orbit** — Coordinates flight/group jamming, mitigates friendly EMI, and automates standoff racetracks. → [Phase 6 notes](../internal/EW/Standalone/Task/PHASE_6_EW_AI_Cooperative_Formations_And_Racetrack.md)
- **Counter-ARM & radar blinking** — Lets radars blink and defend against anti-radiation missiles. → [Counter-ARM guide](../internal/EW/EPIC_2_COUNTER_ARM.md)
- **Compass Call C2 attack** — Models directional communications/C2 jamming and conformal arrays. → [Compass Call guide](../internal/EW/COMPASS_CALL_C2_ATTACK.md)
- **Passive ESM intercepts** — Identifies unknown jammers over time on the Passive intercepts card. → [First ESM pass](../internal/EW/README.md#first-esm-pass)
- **Live ELINT panel & journal** — View Live/History/All intercepts, timelines, pins, notes, and 3D Profile. → [ELINT guide](../internal/EW/EPIC_3_ELINT.md)

## Quick Controls

- **EW Controls & ELINT:** Select a friendly unit → **Radio Routine → Electronic Warfare** (open **ELINT** beside **3D Profile**).
- **Map EW Overlay:** Click the bottom-right **EW** button (or press **Alt+E**).
- **Diagnostics window:** Press **Ctrl+Shift+F12** or open **F10 → SPEAR → Diagnostics** beside EW.

---

[← Back to Docs Index](../README.md) · [Getting Started](getting-started.md)
