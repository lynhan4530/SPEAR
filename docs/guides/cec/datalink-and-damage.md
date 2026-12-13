# Datalink Sharing & Battle Damage

CEC (Cooperative Engagement Capability) lets networked ships, aircraft, and AWACS share sensor tracks—and degrades realistically when a unit's air-search radars take battle damage.

<!-- Future screenshot: CEC Equipment Diagnostics panel showing Configured vs. Observed status -->

## How Datalink Sharing Works

- Units are grouped into network tiers (from full gateway/contributor down to receive-only or offline).
- Higher-tier ships and AWACS share live target tracks with networked allies, extending engagement reach beyond any single ship's horizon.
- Select any unit and press **Alt+F10** or **Ctrl+F10** to open **Equipment Diagnostics** and compare its configured tier with its live sensor state.

## Progressive Radar Damage

When a unit's air-search radars are damaged or destroyed, its simulated CEC link degrades step by step until repaired:

| Intact Air-Search Radars | Effective Sharing Role | Added Track Delay |
| --- | --- | --- |
| **All intact** | Normal configured tier | 0 s |
| **More than half intact** | Steps down one tier (e.g., Tier 1 → 2) | +4 s |
| **Half or fewer intact** | Receive-Only (cannot share outgoing tracks) | +12 s |
| **None intact** | Offline (no sharing) | No sharing |

- **Range & jamming resistance:** Damage also shrinks datalink reach and makes the unit easier for enemy EW to jam.
- **Repair recovery:** Repairing damaged air-search radars restores datalink roles, range, and resistance automatically.
- **Optional toggle:** You can turn off radar-damage link degradation in the SPEAR config file if you prefer classic behavior.

---

[← Back to CEC Guide](../cec.md) · [Technical Reference (CEC Specs & Damage Model)](../../internal/CEC/README.md)
