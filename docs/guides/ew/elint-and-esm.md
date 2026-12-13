# Live ELINT Panel & Passive ESM

Track hostile radars and jammers passively without turning your own radars on, and keep a mission-long log of every emitter your units detect.

<!-- Future screenshot: Live ELINT panel side-by-side with 3D Profile -->

## Passive Intercepts Card

Open **Radio Routine → Electronic Warfare** on a friendly unit with a passive ESM/RWR receiver:

- **Progressive identification:** New jammer intercepts start as **Unknown jammer** with a bearing and advance toward classification as you continue observing them.
- **Receiver summary:** Shows your unit's passive receiver tier, active emitter count, warning counts, and current look-through status.

## Live ELINT Window

Click **ELINT** beside **3D Profile** to open the movable, resizable live intercept table:

- **Views:** Switch between **Live** (currently emitting), **History** (silent snapshots from earlier in the mission), and **All**.
- **Warning filter:** Toggle **Warnings only** to focus strictly on `LOCK` and `LAUNCH` threats, or **Show all** to see `SEARCH`, `TRACK`, and `JAM`.
- **Mission journal & notes:** Click any row to open its **Timeline & Notes** drawer—inspect first/last heard times, pin important emitters, and add your own personal labels or notes.
- **Smart layout:** Drag the lower-right corner to resize (double-click to reset). SPEAR automatically places ELINT and 3D Profile side by side so they don't overlap.

## Look-Through Mode

- **Continuous** *(default)*: Listens continuously without interrupting jamming.
- **Auto:** Briefly pauses the unit's own jamming windows so its receivers can listen cleanly through self-interference.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (ELINT Spec & QA)](../../internal/EW/EPIC_3_ELINT.md)
