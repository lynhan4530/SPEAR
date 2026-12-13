# IR Seekers, Sensors & Environment

## Why This Exists

Vanilla *Sea Power* caps infrared search-and-track (IRST) sensors at a hard 15 nmi ceiling and treats IR missiles, flares, and sun glare with simplified rules. That makes passive infrared hunting feel underpowered and removes classic air-combat tactics like cutting throttle to drop flares or dragging an older missile into the sun.

DynamicIR calibrates IR sensors, missile seekers, countermeasures, and weather together so passive thermal warfare plays like real combat.

<!-- Future screenshot: Chase-the-Sun seeker spoofing or long-range IRST detection -->

## Extended IRST & FLIR Detection

- **No more 15 nmi cap:** Long-range IRST and FLIR systems can detect high-altitude fighters at realistic ranges—for example, a modern dual-band IRST can spot a dry-power F-15C around ~19 nmi nose-on and ~35 nmi tail-on, jumping past **68 nmi** against a tail-on afterburner in clear skies.
- **Passive hunting:** Because IRST emits zero radar energy, you can track and set up engagements completely silently without triggering the enemy's radar warning receiver.

## Calibrated IR Missile Seekers, Flares & DIRCM

Not all IR missiles are created equal. DynamicIR models five distinct seeker generations:

| Seeker Tier | Representative Missiles | How It Behaves in Combat |
| --- | --- | --- |
| **Gen 1–2 (Rear-Aspect)** | AIM-9B/D/E/G/H/J, R-3S, Magic 1 | Needs a hot rear-aspect plume; easily fooled by flares and sun glare. |
| **Gen 3 (All-Aspect)** | AIM-9L, R-60, SA-N-5/10 | Can lock head-on against dry targets; supports uncaged EMCON launches. |
| **Gen 3 IRCCM** | AIM-9M, R-73, R-27T/ET | Tighter countermeasure rejection and smaller sun-glare vulnerability. |
| **Gen 4–5 (Dual-Band IIR)** | AIM-9X, IRIS-T, ASRAAM, PL-10, Python-4/5 | Imaging infrared seekers that resist flares and are completely immune to sun spoofing. |

- **Throttle + flare synergy:** Dropping flares while still in full afterburner rarely fools a good seeker—your engine plume stays brighter than the flares. Cutting throttle to dry/idle gives flares a much better chance to seduce the missile.
- **DIRCM protection:** Aircraft equipped with Directional Infrared Countermeasures actively jam and degrade incoming IR seekers.

## Environment, Sea Glint & Chase the Sun

The sky and ocean around you directly affect infrared visibility:

- **Night bonus:** Clear night skies provide sharper thermal contrast against cold space, giving IR sensors a modest range boost (~8–11%).
- **Look-down clutter & clouds:** Looking down at a sunlit ocean introduces sea-glint clutter that cuts detection range, while cloud decks attenuate IR energy and block solar glare.
- **Chase the Sun:** Flying directly toward the sun can pull older IR missiles straight off your tail—Gen 1–2 seekers are vulnerable in a wide **15°** solar cone, early Gen 3 in a **6°** cone, IRCCM Gen 3 in a tight **3°** disc, and Gen 4–5 imaging seekers are **100% immune**.

## Tactical Takeaways

- **Use passive IRST for ambushes:** Keep your radar in EMCON and let long-range IRST pick up afterburning fighters before you ever illuminate them.
- **Respect modern IIR missiles:** Against AIM-9X or IRIS-T, sun tricks won't save you—rely on standoff range, kinematics, and DIRCM.
- **Hunt at night, hide over sunlit seas:** Use daytime ocean glare and cloud decks to mask low-flying strike aircraft from overhead IRST patrols.

## In-Game Controls

- Press **Ctrl+Shift+F11** (or open **F10 → SPEAR → Diagnostics** beside IR) to check live sensor ranges and environmental tags (`LD` for look-down clutter, `SUN` for solar glare).

---

[← Back to DynamicIR Guide](../ir.md) · [Technical Reference (IR Reference & Calibration)](../../internal/IR/Standalone/README.md)
