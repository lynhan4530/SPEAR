# Compass Call C2 Attack

Specialized C2-attack aircraft (such as EC-130H / EA-37B Compass Call) can jam enemy command-and-control communications instead of—or alongside—enemy radars.

<!-- Future screenshot: EA Mission Mode selector and C2 Attack map overlay -->

## Mission Modes

Select a C2-capable aircraft and open **Radio Routine → Electronic Warfare → EA MISSION MODE**, then issue a normal jam order:

| Mode | C2 Disruption | Radar Jamming | Map Overlay Colors |
| --- | ---: | ---: | --- |
| **C2 Attack** | 100% | 0% | Amber & violet |
| **Hybrid** | 65% | 65% | Teal & amber |
| **Radar EA** | 0% | 100% | Standard EW colors |

## Disruption Levels

Affected enemy units accumulate C2 jamming load from one or more transmitters:

| Level | Effect on enemy units |
| --- | --- |
| **Light** | Slower target orientation and sensor acquisition. |
| **Heavy** | Fewer simultaneous target tracks; remote cueing, datalink broadcasting, and target deconfliction blocked; AI CAP/strike checks delayed. |
| **Severe** | Half target-tracking slots, isolated to local plot only, and delayed taskforce alert responses. |

- **Counter-ARM impact:** C2 jamming also slows enemy Counter-ARM reaction timers and breaks remote radar blinking coordination beyond 5 nmi.
- **Map feedback:** Press **Alt+E** to toggle the EW overlay and see how many hostile units are disrupted or isolated.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (Compass Call & External Profiles)](../../internal/EW/COMPASS_CALL_C2_ATTACK.md)
