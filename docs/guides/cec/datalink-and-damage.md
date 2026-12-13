# Datalink Sharing & Battle Damage

## Why This Exists

Modern naval warfare is fought as a network, not as isolated ships. An E-2C Hawkeye flying high above the task force can spot sea-skimming anti-ship missiles long before a destroyer's masthead radar can see over the horizon—and pass that firing track straight to the fleet's Aegis cruisers.

In vanilla *Sea Power*, however, datalink health is largely indestructible: a ship can take heavy missile hits to its superstructure, lose half its radars, and still magically broadcast crystal-clear tracks across the entire fleet with zero delay. SPEAR's CEC pillar brings both **tiered network sharing** and **progressive battle-damage degradation** to the fleet.

<!-- Future screenshot: CEC Equipment Diagnostics panel showing Configured vs. Observed status -->

## How Datalink Sharing Works

Every ship, aircraft, and AWACS in a task force is assigned a CEC tier based on its real-world datalink capability:

- **Full Network Gateways & Contributors (Tier 1–2):** Modern Aegis warships, AWACS, and advanced air-defense platforms that can both broadcast their own sensor tracks and relay network pictures across the fleet.
- **Limited / Receive-Only Units (Tier 3 / Receive-Only):** Older escorts or fighters that can consume shared tracks from networked allies, or contribute only limited local data, without acting as full fleet gateways.
- **Offline (Tier 0):** Legacy units without compatible datalink hardware—they fight strictly on their own onboard sensors.

When a healthy gateway spots a hostile aircraft or sea-skimming missile over the horizon, networked consorts receive that shared track and can prepare—or launch—engagements without ever lighting up their own search radars.

## Progressive Radar Damage

In combat, topside hits shred antennas, waveguides, and radar arrays. Rather than treating a ship's datalink as an unrealistic all-or-nothing switch, SPEAR tracks the fraction of **intact air-search radars** on each unit and degrades its simulated CEC performance step by step:

| Intact Air-Search Radars | Effective Network Role | Added Track Delay | What Happens in Practice |
| --- | --- | --- | --- |
| **All intact** | Normal configured tier | **0 s** | Full sharing range, full EW resistance, instant updates. |
| **More than half intact** | Steps down one tier (Tier 1 → 2, Tier 2 → 3, Tier 3 → Receive-Only) | **+4 s** | Reduced reach and EW resistance; new shared tracks lag by 4 seconds. |
| **Half or fewer intact** | **Receive-Only** | **+12 s** | Can still receive ally tracks, but can no longer contribute or relay outgoing tracks. |
| **None intact** | **Offline** | **No sharing** | Completely cut off from the CEC network; fights on local sensors only. |

A few details make this feel fair and predictable in battle:

- **Turning a radar off does not count as damage:** Running in EMCON or switching a radar off for stealth never penalizes your CEC link—only actual battle damage or destruction reduces your intact count.
- **Range & jamming vulnerability scale together:** A damaged unit's effective peer range shrinks in proportion to its intact radar fraction, and enemy EW jammers find it much easier to disrupt its degraded link.
- **Already-held tracks stay visible:** Existing shared tracks do not instantly blink out the second a hit lands; the delay applies to newly acquired tracks, lost-track updates, and reacquisitions after an outage.
- **Damage control restores the network:** As your repair parties restore damaged air-search radars, the unit steps back up through the tiers and regains its full reach and resistance automatically.

## Tactical Takeaways

- **Protect your gateways:** Losing the air-search radars on your lead Aegis cruiser or AWACS does not just blind that one unit—it can strip over-the-horizon targeting from the entire screen.
- **Use AWACS and pickets for redundancy:** Pair surface combatants with an airborne AWACS or a second gateway ship so a single lucky hit cannot leave your fleet fighting blind.
- **Exploit damaged enemy escorts:** If you know an enemy flagship has taken topside damage, hit it with EW jamming—its degraded datalink resistance makes it far easier to isolate from its task group.

## In-Game Controls & Diagnostics

- **Open Equipment Diagnostics:** Select any ship or aircraft and press **Alt+F10** or **Ctrl+F10** (or open **F10 → SPEAR → Diagnostics** beside CEC).
- **Reading the panel:**
  - **Configured** shows the unit's baseline CEC tier and profile source.
  - **Observed** lists its live onboard sensors and whether they are intact or damaged.
  - **SPEAR simulation** shows the current intact air-search fraction, effective sharing role, and any active track delay.
- **Optional toggle:** If you prefer classic behavior without radar-damage link degradation, you can disable `RadarDamageDisablesLink` under `[CEC.Simulation]` in `BepInEx/config/com.spear.seapower.cfg` and restart.

---

[← Back to CEC Guide](../cec.md) · [Technical Reference (CEC Specs & Damage Model)](../../internal/CEC/README.md)
