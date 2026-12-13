# Aircraft & External Stores RCS

## Why This Exists

In vanilla *Sea Power*, every aircraft gets a single static Radar Cross Section (RCS) when it spawns, and that number never changes for the rest of the mission. That creates two glaring quirks:

1. **The "Beast Mode" stealth exploit:** An F-35C carrying four heavy bombs or anti-ship missiles on external wing pylons pays only a fuel penalty—to enemy air-defense radars, it remains just as invisible as a clean internal-only stealth fighter.
2. **Flat 2D radar aspect:** Banking 75° into an enemy radar beam exposes zero extra wing surface, and flying tail-on looks identical to flying nose-on, even though a jet's rear exhaust cavity and turbine blades reflect far more radar energy than its shaped nose.

DynamicRCS fixes both at runtime—automatically for vanilla aircraft and Workshop mods alike—so loadouts, flying geometry, and weapon release all matter on radar.

<!-- Future screenshot: Clean stealth fighter vs. external "Beast Mode" loadout in RCS Diagnostics -->

## How External Loadouts Affect Your Signature

Real-world aircraft RCS is not a simple sum of isolated parts. When you hang a missile, bomb, or drop tank under a wing, the flat wing undersurface, vertical pylon, sway braces, and cylindrical store form sharp **90° corner reflectors** that bounce radar energy straight back to the transmitter.

Because radar detection range scales with the **fourth root** of RCS (a 16× jump in RCS doubles detection range):

- **Clean stealth vs. Beast Mode:** A clean stealth fighter (~0.001 m²) loaded with external wing racks and weapons jumps to roughly 1.0–1.8 m². Horizon permitting, enemy radars can spot that aircraft **5.5× to 6.5× farther away**.
- **Even stealth missiles cost you on external pylons:** Hanging a low-observable cruise missile externally still exposes the non-stealth pylon, rack hardware, and wing-store junction.
- **Dropping stores helps—up to a point:** Releasing two of four bombs reduces your signature step by step, and opposite-wing stations are partially shadowed by the fuselage when viewed broadside. However, empty non-jettisonable pylons and ejector racks stay bolted to the wing, keeping your RCS noticeably above a truly clean airframe.

## 3D Aspect, Banking & Tail Returns

DynamicRCS evaluates the full 3D angle between the enemy radar and your aircraft:

| Geometry | What Enemy Radar Sees |
| --- | --- |
| **Nose-on (level)** | Lowest return—radome, intake shaping, and chines deflect energy away. |
| **Broadside (90° beam)** | High return from the fuselage side and vertical tail stabilizers. |
| **High-G bank (60°–90°)** | Rolling your belly or upper wing surface toward the radar creates a brief **planform glint** that spikes RCS toward or beyond broadside levels. |
| **Tail-on (180°)** | Higher return than nose-on on most fighters due to unshrouded exhaust nozzles and hot turbine cavities (except dorsal-shielded flying wings like the B-2). |

## Internal Weapon Bay Bloom

Stealth aircraft hide their weapons inside internal bays to stay invisible during ingress. In real combat, however, opening those bay doors for several seconds before and during weapon release turns the open bay into a resonant radar cavity.

DynamicRCS models this **bay-door bloom**: as soon as a stealth aircraft's bay doors swing open to launch, its radar signature spikes sharply (+15 to +25 dBsm) until the doors close again.

## Tactical Takeaways

- **Choose stealth vs. payload deliberately:** Use clean internal loadouts when penetrating heavy SAM networks; save external "Beast Mode" loads for permissive airspace or standoff launches outside enemy radar envelopes.
- **Watch your turns near SAM rings:** A hard 90° defensive turn directly toward a search radar can flash your wing planform and hand the enemy a clean lock.
- **Time your stealth launches:** Even a clean F-35 or F-22 briefly flashes on radar when its weapon bay opens—launch from smart range and expect a short spike in detectability.

## In-Game Controls

- Press **Ctrl+Shift+F9** (or open **F10 → SPEAR → Diagnostics** beside RCS) to watch live RCS values, store contributions, and aspect multipliers update in real time for any selected unit.

---

[← Back to DynamicRCS Guide](../rcs.md) · [Technical Reference (Physics & Doctrine)](../../internal/RCS/Standalone/docs/kb/01_VISION_AND_PHYSICS_DOCTRINE.md)
