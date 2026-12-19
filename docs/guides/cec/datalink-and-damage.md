# Datalink Sharing & Battle Damage

## Why This Exists

Modern naval warfare is fought as a network, not as isolated ships. An E-2C Hawkeye flying high above the task force can spot sea-skimming anti-ship missiles long before a destroyer's masthead radar can see over the horizon—and pass that firing track straight to the fleet's Aegis cruisers.

In vanilla *Sea Power*, however, datalink health is largely indestructible: a ship can take heavy missile hits to its superstructure, lose half its radars, and still magically broadcast crystal-clear tracks across the entire fleet with zero delay. SPEAR's CEC pillar brings both **tiered network sharing** and **progressive battle-damage degradation** to the fleet.

<!-- Future screenshot: CEC Equipment Diagnostics panel showing Configured vs. Observed status -->

## How Datalink Sharing Works

Every ship, aircraft, AWACS, and land SAM/EWR site — across both **100% of vanilla *Sea Power* units** and Workshop packs — is assigned a CEC tier based on its real-world datalink hardware:

- **Full Network Gateways & Contributors (Tier 1–2):** Modern Aegis warships (`USG-2 CEC` / `Link 16`), AWACS (`E-2C/D`, `E-3`, `A-50`, `KJ-500`), S-300/Fort-TVM batteries, and modern 4.5/5th-gen aircraft that can broadcast tracks and coordinate engagements across the net.
- **Tactical Track-Sharing Units (Tier 3):** Cold War NTDS/ADAWS/OYQ warships (`Spruance`, `Ticonderoga`, `Sheffield`, `Broadsword`, `Hatsuyuki`), maritime patrol aircraft (`P-3C`, `S-3A`, `Nimrod`), and Soviet Uspekh/C4I surface combatants & OTH relays (`Kara`, `Kresta`, `Tu-95RT`, `Ka-25TS`, surfaced `Oscar`/`Echo II`) sharing tracks over `Link 11`, `HN-900`, or `RuNaval Tactical`.
- **No Tactical Track Net (Tier 0 — `None equipped`):** Platforms without a two-way fleet tactical track datalink — including Cold War fighters (`F-4J`, `F-14A/B`, `F-15A/C`, `MiG-23MLD`, `MiG-29A` whose one-way Link 4A / Lazur vectoring links are not Link 11 nets), non-NTDS escorts (`Knox`, `Gearing`), non-OTH submarines, civilian traffic, and unlisted units. They fight strictly on their own onboard sensors and display **`Datalink / CEC: None equipped`** in the Electronic Warfare tab.

When a healthy gateway spots a hostile aircraft or sea-skimming missile over the horizon, networked consorts receive that shared track and can prepare—or launch—engagements without ever lighting up their own search radars.

## Realistic Datalink Horizons & 1-Hop Relay

SPEAR models each datalink standard's real-world propagation limits rather than granting infinite ship-to-ship reach:

- **Line-of-sight microwave & tactical links (`USG-2 CEC`, `Link 16`, `TTNT`, `MADL`, `IFDL`, `TKS-2`, `Fort-TVM`):** Ship-to-ship links are bound by the radar horizon (~24–28 nmi depending on mast height), while airborne units extend reach to ~200+ nmi.
- **HF groundwave fallback (`Link 11`, `HN-900`, `RuNaval`):** Ships beyond line of sight automatically fall back to surface-wave HF links up to **250 nmi** (scaled by radar damage), trading bandwidth and jamming resistance for over-the-horizon reach.
- **SATCOM cue-only:** Satellite-equipped units maintain a global cue-only tactical picture even when tactical links drop, without permitting fire-control engagements.
- **1-hop airborne & warship relay:** An eligible friendly AWACS, picket warship, or helicopter within direct reach of both endpoints automatically bridges over-the-horizon `Link 16` / `CEC` traffic (up to 10 links for dedicated air gateways, 6 for surface warships, 3 for tactical aircraft/helos). See the [Comms Relay Guide](../ew/comms-relay.md) for anti-jam bypass, covert radar-silent relaying, and relay ELINT detection.

## Progressive Radar Damage

In combat, topside hits shred antennas, waveguides, and radar arrays. Rather than treating a ship's datalink as an unrealistic all-or-nothing switch, SPEAR tracks the fraction of **intact air-search radars** on each unit and degrades its simulated CEC performance step by step:

| Intact Air-Search Radars | Effective Network Role | Added Track Delay | What Happens in Practice |
| --- | --- | --- | --- |
| **All intact** | Normal configured tier | **0 s** | Full sharing range, full EW resistance, instant updates. |
| **More than half intact** | Steps down one tier (Tier 1 → 2, Tier 2 → 3, Tier 3 → Receive-Only) | **+4 s** | Reduced reach and EW resistance; new shared tracks lag by 4 seconds. |
| **Half or fewer intact** | **Receive-Only** | **+12 s** | Can still receive ally tracks, but can no longer contribute or relay outgoing tracks (**`Relay: DMG`** lockout). |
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
- **Optional toggles:** Under `[CEC.Simulation]` and `[CEC.Relay]` in `BepInEx/config/com.spear.seapower.cfg`, you can toggle `RadarDamageDisablesLink`, `RealisticDatalinkHorizon`, and `EnableOthDatalinkRelay` and restart.

---

[← Back to CEC Guide](../cec.md) · [Technical Reference (CEC Specs & Damage Model)](../../internal/CEC/README.md)
