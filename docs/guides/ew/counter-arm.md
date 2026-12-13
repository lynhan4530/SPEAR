# Counter-ARM & Radar Blinking

Land SAM sites and ground radars can defend themselves against Anti-Radiation Missiles (ARMs) by shutting down or alternating emissions—without cheating or peeking at hidden missile data.

<!-- Future screenshot: Land SAM site Counter-ARM Doctrine card (Off / Auto-Shutoff / Blinking) -->

## Counter-ARM Doctrine Modes

Open **Radio Routine → Electronic Warfare** on any land SAM site or ground radar:

| Mode | What the site does when an ARM is inbound |
| --- | --- |
| **Off** *(default)* | Full manual control; crew never shuts radars down automatically. |
| **Auto-Shutoff** | After a realistic crew reaction delay, shuts down search and targeting radars for 20–45 s, then warms back up by radar era. |
| **Blinking** | Alternates radar emissions every 14–18 s with a nearby allied land radar (0.25–8 nmi) to confuse incoming ARMs. |

- **Apply Nearby:** Copies the selected mode to all allied land sites within 8 nmi.
- **Player Priority:** Manually turning a radar back on immediately overrides Counter-ARM until the threat clears. Strict EMCON always takes priority.

## Smart Land-Site Triage

Sites only go dark when it makes tactical sense:

- **Stays ON:** Modern anti-missile SAMs (like Patriot or SA-10/11) intercepting the ARM, sites defending against close attackers or non-ARM strikes, sites finishing an active SAM engagement, or legacy sites protected under an allied anti-missile SAM umbrella.
- **Goes Dark / Blinks:** Pure search radars, out-of-ammo SAMs, `Weapons Hold` sites, and uncovered legacy SAMs.

## 3-Generation ARM Seekers

| Generation | Examples | When the target radar shuts off |
| --- | --- | --- |
| **Gen 1 — No Memory** | Shrike, Sidearm, Kh-28, Martel | Loses lock immediately and drifts wide; easily seduced by blinking. |
| **Gen 2 — INS Memory** | HARM, Standard ARM, Kh-31P, Kh-58 | Coasts on inertial memory to the last known position; resists wide blinking. |
| **Gen 3 — Dual-Mode MMW** | AARGM, AARGM-ER, Kh-31PD | Coasts to the target area and activates a terminal millimeter-wave radar to reacquire. |

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (Counter-ARM Spec)](../../internal/EW/EPIC_2_COUNTER_ARM.md)
