# Anti-Jamming Comms & 1-Hop Datalink Relay

## Why This Exists

In vanilla *Sea Power*, ships and aircraft share tactical tracks across unrealistic distances without worrying about the curvature of the Earth, radio horizons, or jamming geometry. Two cruisers sixty miles apart can talk over line-of-sight tactical links as if nothing sat between them, and there is no tactical reason to keep an airborne E-2C Hawkeye or a picket frigate positioned as a communications bridge.

SPEAR replaces blanket infinite ship-to-ship reach with **real-world per-standard datalink horizons** and adds **1-hop airborne and surface-ship datalink relaying**—allowing friendly platforms to bridge over-the-horizon gaps, route around enemy jamming corridors, rescue jammed mid-course missile uplinks, and relieve Compass Call C2 isolation, while exposing active relays to enemy digital ELINT.

<!-- Future screenshot: Tactical Map showing Selected-Unit-Only cyan 1-hop relay arcs via VAW-112 -->

## Realistic Datalink Horizons

Instead of treating every datalink the same, SPEAR models each tactical standard's real propagation limits:

| Datalink Family | Ship-to-Ship Reach | Ship-to-Air Reach | Behavior Beyond Horizon |
| --- | --- | --- | --- |
| **Directional Microwave / Stealth** (`USG-2 CEC`, `TTNT`, `MADL`, `IFDL`) | Strict radio horizon (~24–28 nmi) | Line of sight (up to ~200+ nmi) | Drops unless bridged by a compatible 1-hop relay (stealth links require a translating gateway). |
| **Tactical Line-of-Sight** (`Link 16`, `JSIDLS`, `TKS-2`, `Fort-TVM`) | Strict radio horizon (~24–28 nmi) | Line of sight (up to ~200+ nmi) | Upgrades over the horizon via a 1-hop relay; otherwise falls back to HF `Link 11` or SATCOM cue-only if equipped. |
| **HF Groundwave** (`Link 11`, `HN-900`, `RuNaval`) | Up to **250 nmi** surface wave (scaled by radar damage) | Line of sight / HF reach | Wide-area fallback beyond surface LOS, but far easier for enemy jammers to saturate than `Link 16`. |
| **SATCOM** (`JREAP` / satellite cueing) | Global | Global | **Cue-only** network picture—resilient to local jamming, but never supports fire-control-quality engagement links. |

## How 1-Hop Relaying Works

Whenever two friendly units cannot reach each other directly—either because the Earth's horizon blocks their line of sight or because a hostile jammer is saturating their direct link—SPEAR automatically looks for an eligible friendly relay node within direct reach of both endpoints.

### Relay Tiers & Capacity

Not every platform carries the same communications suite. Each eligible relay has a concurrent link limit so a single fighter or frigate cannot carry an entire carrier strike group on its own:

| Relay Tier | Platforms | Max Concurrent Links |
| --- | --- | ---: |
| **Tier A — Dedicated Air Gateways** | AEW&C and airborne command/gateway aircraft (`E-2C/D`, `E-3`, `A-50/U`, `E-7`, `KJ-500`, `EC-130`, `EA-37B`) | **10** |
| **Tier B — Surface Warships** | Networked surface combatants (`CG`, `DDG`, `FFG`, `CVN`, etc.) | **6** |
| **Tier C — Tactical Aircraft & Helos** | Networked fighters, MPA, and shipborne helicopters (`SH-60`, `MH-60`, `Ka-27`, `F-18`, `F-15`, etc.) | **3** |

### Anti-Jam Bypass & Mid-Course Missile Uplinks

- **Peer-to-peer anti-jam bypass:** If a hostile jammer saturates the direct path between two friendly units, a clean off-axis relay automatically routes traffic around the jamming corridor on a 1-hop path.
- **Mid-course missile uplinks:** When an eligible RF missile's mid-course datalink (`SM-2`, `SM-6`, `AIM-120`, `Aster`, `9M96`, etc.) is jammed or flies beyond the launcher's horizon, an off-axis relay can carry the mid-course steering updates.
- **Honest physics boundaries:** Pure radio-command SAM beams (such as `SA-2`/`SA-3`), active seekers that have already gone pitbull, and non-RF munitions (IR/TV/Laser) are never relayed. Likewise, a comms relay **cannot** fake terminal CW radar illumination for SARH missiles—a relayed `SM-2` still needs a shipboard illuminator in line of sight for its final terminal homing, whereas active-seeker missiles (`SM-6`) can complete full over-the-horizon intercepts.

### Covert Radar-Silent Relaying & Lockouts

- **Radar-silent relaying:** You can turn a unit's search radars **OFF** (`Air: OFF` / `Surf: OFF`) and still keep **`Relay: ON`**—letting an `E-2C` or picket destroyer bridge your fleet's `Link 16` picture without lighting up its search radar.
- **Strict EMCON veto:** Clicking **`EMCON`** ON mutes all emitters including the comms relay (`Relay: EMCON`). If you want to resume covert relaying while staying radar-silent, simply click **`Relay: EMCON`** to flip it back to **`Relay: ON`** without turning radars on.
- **Damage & self-jamming lockouts:** A ship whose air-search radars are damaged down to Receive-Only or Offline is locked out (**`Relay: DMG`**) until repaired. Legacy non-AESA jammers actively blasting the same frequency band as the link cannot simultaneously relay on that band.

### Compass Call C2 Isolation Relief

When a unit is pushed into **Severe** C2 disruption by a hostile Compass Call jammer, it normally suffers two separate penalties: **network isolation** (cut off from off-board fleet tracks) and **local OODA slowdown** (sluggish crew orientation and acquisition).

If an active, unjammed relay connects that victim to a non-isolated friendly peer, the relay lifts **network isolation**—stepping the badge from red **Severe** to amber **Heavy (Relay holding off-board link · local OODA slowed)**. Your ship regains off-board track sharing, while local radio/OODA friction honestly remains active until the jamming stops.

### Huntable Relay Emissions (ELINT)

Forwarding datalink traffic is not free. While an **idle** relay (`0/10` or `0/6`) is completely silent to enemy receivers, an **actively forwarding** relay (`>= 1` active slot) radiates a faint, low-power signal that enemy digital ELINT can hunt:

- **Analog receivers** (such as Cold War `AN/SLQ-32(V)1–3` or `Watch_Dog`): **Cannot hear** tactical datalink relays.
- **Early Digital receivers** (such as `EA-6B`, `E-2C`, `AN/SLQ-32(V)4–5`): Detect active relays only at short range (~30–40 nmi) and classify them slowly.
- **Wideband Digital ELINT** (such as `EA-37B`, `EA-18G`, `EP-3E`, `RC-135`, `F-35`, `AN/SLQ-32(V)6–7`): Detect active relays out to ~80–95 nmi, logging **`Unknown datalink`** → **`Datalink relay`** (`State: RELAY`) in the Live ELINT window and feeding multi-platform triangulation—even if the relay's radar is completely off.

## Tactical Impact

- **Orbit your AEW with purpose:** An airborne `E-2C` at 25,000 ft keeps surface ships 50–100+ nmi apart locked onto jam-resistant `Link 16` instead of falling back to vulnerable HF `Link 11`.
- **Use picket warships when air cover is absent:** A single destroyer stationed halfway between two surface groups acts as a 6-link surface `Link 16` / `CEC` bridge—and can do so covertly with its radars off.
- **Respect enemy Wideband ELINT:** Leaving a covert relay forwarding within 70 nmi of a hostile `EA-37B` or `EA-18G` will eventually put a `Datalink relay` bearing line on their ELINT board. Click **`Relay: OFF`** or **`EMCON`** when total radio silence matters more than fleet connectivity.
- **Position relays off the jammer axis:** Place your relay node to the flank rather than directly between the jammer and your fleet so its legs stay clear of the enemy's main jamming lobe.

## In-Game Controls & What You'll See

- **EMITTER POWER row (Radio Routine → Electronic Warfare):** A compact 4th **`Relay`** button sits beside `EMCON`, `Air`, and `Surf`:
  - **`● Relay: ON (2/10)`** *(bright cyan)* — Actively forwarding links (header adds **`· Relaying 2`**, or **`Radar quiet · Relaying 2`** when radars are off).
  - **`Relay: ON (0/10)`** *(neutral)* — Enabled and standing by; zero active hops and zero ELINT signature.
  - **`Relay: OFF`** *(muted)* — Manually disabled without forcing EMCON.
  - **`Relay: EMCON`** *(amber)* — Muted by EMCON; click it directly to enable covert radar-silent relaying.
  - **`Relay: DMG`** *(amber)* — Disabled by topside radar damage until repaired.
- **Datalink / CEC tooltip:** Hover **`Datalink / CEC`** in **Incoming Spectrum Picture** to see peers grouped into **`DIRECT CLEAR`**, **`RELAYED (1-HOP)`** (naming the hub and `OTH` vs `Anti-Jam`), **`DISRUPTED`**, and **`MISSILE UPLINKS`**.
- **Anti-clutter Tactical Map overlay (`Alt+E`):** Dashed cyan/teal relay lines and a hub diamond appear **strictly for the currently selected friendly unit** (never expanded into a fleet-wide spiderweb, even when Map Overlay Scope is set to `Group` or `Fleet`).
- **Optional config (`BepInEx/config/com.spear.seapower.cfg`):**
  - `[CEC.Relay]`: `RealisticDatalinkHorizon` (default `true`), `EnableOthDatalinkRelay` (default `true`).
  - `[EW.CommsRelay]`: `EnableAntiJamRelay` (default `true`), `EnableRelayEsmSignature` (default `true`), `MapRelayOverlayMode` (`SelectedOnly` default, `AntiJamOnly`, or `Off`).

---

[← Back to DynamicEW Guide](../ew.md) · [CEC Datalink & Damage](../cec/datalink-and-damage.md) · [Technical Reference (Comms Relay Spec & Test Table)](../../internal/EW/ANTI_JAM_COMMS_RELAY.md)
