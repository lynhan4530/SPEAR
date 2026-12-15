# Live ELINT Panel & Passive ESM

## Why This Exists

In modern naval warfare, turning your own radar on is like shining a flashlight in a dark room—everyone sees you first. Real fleets rely heavily on **passive Electronic Support Measures (ESM)** and **ELINT (Electronic Intelligence)** to listen silently, classify enemy emitters over time, and build a picture of the threat before ever radiating.

SPEAR adds progressive passive jammer identification, a movable live **ELINT** intercept table, a per-unit mission journal with player notes, and Look-through listening modes.

<!-- Future screenshot: Live ELINT panel side-by-side with 3D Profile -->

## Passive Intercepts Card

Select any friendly unit with a passive ESM or RWR receiver and open **Radio Routine → Electronic Warfare**:

- **Progressive classification:** When your receiver first picks up a hostile jammer, it does not magically know its name. It begins as **Unknown jammer** with a bearing and advances its identification percentage over continued observations until the emitter is classified.
- **Independent identities:** Identifying an emitter (or getting a triangulated position fix) does not automatically identify the ship or aircraft carrying it—emitter identity and platform identity remain realistically separate.
- **Huntable hostile relays:** Digital ESM receivers (`Wideband` out to ~80–95 nmi; `Early digital` inside ~30–40 nmi) can detect enemy aircraft or ships that are **actively forwarding** datalink traffic even while radar-silent—starting as **Unknown datalink** and classifying to **Datalink relay** (`State: RELAY`) without leaking platform identity. Idle relays and analog receivers stay silent. See [Comms Relay Guide](comms-relay.md#huntable-relay-emissions-elint).
- **Receiver summary:** At a glance, the card shows your unit's passive receiver tier, active emitter count, current warning counts, and look-through status. If all receivers are off or damaged, it clearly reports **Receiver inactive**.

## The Live ELINT Window

Click **ELINT** beside **3D Profile** to open the full intercept table for the currently selected friendly unit (selecting another friendly unit automatically switches the table to follow that unit):

| Column | What It Tells You |
| --- | --- |
| **Emitter & ID** | Shows **Unknown** while classifying, then the emitter name once identified (RWR-only rows show warnings without ID progress). |
| **Bearing & Band** | Rounded bearing (`000°–359°`) and confirmed frequency band (or a dash if unavailable). |
| **State** | Current activity: `SEARCH`, `TRACK`, `LOCK`, `LAUNCH`, `JAM`, or `RELAY` (active hostile datalink relay). |
| **Strength** | `Weak`, `Medium`, or `Strong` relative to your receiver's threshold. |
| **Position** | Bearing-only line or a shared triangulated fix. |

### Filtering, Journal & Player Notes

- **Live / History / All:** Switch between currently radiating emitters (**Live**), silent snapshots from earlier in the mission (**History**), or both (**All**). Silent records stay frozen as what your unit actually observed—they never cheat by updating from hidden world changes.
- **Warnings only:** Click **Warnings only** during hectic battles to filter the table strictly to `LOCK` and `LAUNCH` threats; click **Show all** to restore search, track, and jam rows.
- **Timeline & Notes drawer:** Click any row to expand its mission-session journal—see first-heard and last-heard times, whether the fix was local or shared, key state milestones, **Pin / Unpin** important contacts so they aren't evicted, and write your own **Personal label** and **My note** (for example, *"Likely Slava main radar"*).
- **Smart window layout:** Drag the lower-right corner to resize ELINT (double-click the corner to reset). When opened alongside **3D Profile**, SPEAR automatically places them side by side (or stacks them on narrow screens) so they don't cover each other.

## Look-Through Listening Mode

If your unit is actively jamming while trying to listen passively, its own transmitter can drown out faint enemy signals:

- **Continuous** *(default)*: Listens continuously without interrupting your jamming.
- **Auto:** Periodically pauses your unit's own SPEAR jamming contributions for brief look-through windows so your ESM receivers can listen cleanly through self-interference—without toggling any native ship/aircraft power switches.

## Tactical Takeaways

- **Stay in EMCON and read the ELINT table:** Let your passive receivers classify enemy search radars and jammers before you commit your own radars or launch aircraft.
- **Use History + Notes to track silent enemies:** When an enemy SAM or warship goes dark, switch to **History** and pin the emitter with a note so you remember its last bearing and band when it lights up again.
- **Flip to Auto Look-Through on active jammers:** If your escort jammer is struggling to update its passive picture while transmitting, switch its Look-through to **Auto**.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (ELINT Spec & QA)](../../internal/EW/EPIC_3_ELINT.md)
