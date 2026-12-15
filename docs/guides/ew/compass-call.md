# Compass Call C2 Attack

## Why This Exists

Electronic warfare isn't only about blinding enemy radars. In real modern conflicts, dedicated command-and-control (C2) attack aircraft like the **EC-130H** and **EA-37B Compass Call** target the radio and datalink glue holding an enemy air-defense network together—delaying orders, breaking remote radar cueing, and forcing enemy units to fight isolated and slow.

SPEAR's Compass Call C2 Attack feature lets C2-capable aircraft trade radar jamming for deep command-and-control disruption.

<!-- Future screenshot: EA Mission Mode selector and C2 Attack amber/violet map overlay -->

## Choosing Your Mission Mode

Select a friendly C2-capable aircraft, open **Radio Routine → Electronic Warfare → EA MISSION MODE** (above Pod Strategy), pick a mode, and issue a standard offensive jam order:

| Mission Mode | C2 Disruption | Radar Jamming | Map Overlay Colors | Best Used When |
| --- | ---: | ---: | --- | --- |
| **C2 Attack** | **100%** | **0%** | Amber & violet | Isolating enemy IADS, slowing CAP/strike launches, or breaking SAM coordination from standoff range. |
| **Hybrid** | **65%** | **65%** | Teal & amber | Supporting a strike package entering radar range where you need both C2 delay and partial radar screening. |
| **Radar EA** | **0%** | **100%** | Standard EW colors | Pure traditional radar jamming and escort screening. |

> [!NOTE]
> Switching modes alone does not start transmitting—you still give a normal jam order, and your manual mode choice always takes priority over AI changes.

## What C2 Disruption Does to the Enemy

Every half second, active C2 jammers build disruption load on eligible hostile units within range and line of sight (multiple jammers stack):

| Disruption Level | What Happens to Affected Enemy Units |
| --- | --- |
| **Light** | Slower target orientation and sensor acquisition (respecting unit OODA difficulty). |
| **Heavy** | Loses an orientation slot; **remote orientation, datalink broadcasting, and target deconfliction are blocked**; AI CAP/strike checks delayed by 20 s. |
| **Severe (Isolated)** | Orientation slots cut in half; restricted to **local plot only** and **cut off from off-board AWACS/scout targeting** (isolated AI units can only shoot at targets detected by their own sensors); AI CAP/strike checks delayed by 45 s; taskforce alert radar activation deferred by 15–30 s (unless an inbound weapon is positively identified). |

- **Counter-ARM synergy:** C2 jamming adds **2–8 seconds** to enemy Counter-ARM reaction and blink handoff timers—and Heavy or Severe disruption breaks remote land-site blinking coordination beyond 5 nmi.
- **SATCOM resilience:** Units with explicit SATCOM links are harder to fully isolate, capping their C2 load below Severe.
- **Comms relay relief:** If a **Severe** isolated unit has an active, unjammed 1-hop relay to a non-isolated friendly peer (such as an off-axis `E-2C` or picket ship), the relay lifts **network isolation**—stepping the unit back to **Heavy** with off-board track sharing restored, while its local OODA slowdown and deconfliction penalties remain active. See [Comms Relay Guide](comms-relay.md#compass-call-c2-isolation-relief).

## Reading Feedback on Screen

- **On your jammer:** The EW status line shows how many hostile units are currently disrupted and how many have reached **Severe**. Press **Alt+E** to see the amber/violet (C2 Attack) or teal/amber (Hybrid) overlay on the tactical map.
- **When *you* are being jammed:** Check **Incoming Spectrum Picture**—a **C2** badge appears whenever your unit is disrupted (turning amber **`Heavy (Relay holding off-board link · local OODA slowed)`** if a friendly relay is relieving Severe isolation), and hovering explains the exact penalties and relay link active.

## Tactical Takeaways

- **Open the fight in C2 Attack, then shift to Hybrid:** Start by isolating enemy air defenses and delaying their CAP launches before your strike package enters SAM range; switch to **Hybrid** once friendly strikers close in and need radar screening too.
- **Pair Compass Call with SEAD:** Slowing enemy Counter-ARM timers and breaking blinking coordination beyond 5 nmi makes your HARM/AARGM salvos significantly deadlier.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (Compass Call & External Profiles)](../../internal/EW/COMPASS_CALL_C2_ATTACK.md)
