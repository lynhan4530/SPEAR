# Counter-ARM & Radar Blinking

## Why This Exists

In vanilla *Sea Power*, land SAM sites and ground radars suffer from a fatal habit: the moment an Anti-Radiation Missile (ARM) is spotted heading straight for them, the AI actually turns **all** its radars **on**, essentially painting a giant bullseye on itself.

SPEAR's Counter-ARM system gives **land SAM sites and ground radars** realistic SEAD survival doctrine—auto-shutoff, 2-site radar blinking, smart self-defense triage, and 3-generation ARM seeker physics—strictly using real-world observable cues with **zero peeking** at hidden missile data.

<!-- Future screenshot: Land SAM site Counter-ARM Doctrine card (Off / Auto-Shutoff / Blinking) -->

## Counter-ARM Doctrine Modes

Select any friendly land SAM site or ground radar and open **Radio Routine → Electronic Warfare**:

| Mode | How the Crew Responds to an Inbound ARM |
| --- | --- |
| **Off** *(player default)* | Full manual control. The crew never shuts down radars automatically. |
| **Auto-Shutoff** | After a realistic crew reaction delay (4–10 s, slower if heavily jammed), shuts down search and targeting radars for 20–45 s, then passes through an era-tiered warm-up before coming back online. |
| **Blinking** | Alternates radar emissions every 14–18 s with a nearby allied land radar (0.25–8 nmi), pulling incoming ARMs off course while keeping one eye open. |

- **Era-tiered warm-up:** Coming back online isn't instant. Cold War tube/magnetron radars take **6–9 s** to warm up, 1970s–80s solid-state radars take **3.5–5.5 s**, PESA radars take **1.5–3 s**, and modern AESA radars take **0.8–1.5 s**.
- **Saturation handling:** If an enemy launches enough simultaneous ARMs to saturate every blinking site in a cluster, the sites abort blinking and drop dark together.
- **Apply Nearby & Player Priority:** Click **Apply Nearby** to copy your mode to allied land sites within 8 nmi. Manually turning a radar back on locks **Manual Override** until the threat clears—and strict **EMCON** always takes precedence.

## Smart Land-Site Triage

Real SAM crews don't blindly shut down every time a missile appears on scope. Counter-ARM decides whether to **stay ON** or **go dark** based on the tactical situation:

- **When sites stay ON:**
  - Modern anti-missile SAMs (like Patriot, SA-10, or SA-11) with ammo remaining will stay on to **shoot down the ARM**.
  - Armed SAMs stay on if non-ARM strike bombs/missiles are also inbound, or if a hostile aircraft is closing inside 14 nmi while the ARM is still far out.
  - A battery already guiding an outgoing SAM holds radar lock until the inbound ARM closes inside 8 nmi.
  - Legacy radars (like P-18 or SA-2) stay on if covered by a nearby allied land anti-missile SAM umbrella—and immediately abort to dark if an ARM leaks through inside 8–10 nmi.
- **When sites go dark or blink:** Pure search radars, out-of-ammo SAMs, `Weapons Hold` sites, and uncovered legacy SAM batteries.

## 3-Generation ARM Seeker Physics

Shutting down your radar works very differently depending on what era of ARM is flying at you:

| ARM Generation | Representative Missiles | What Happens When Your Radar Goes Dark |
| --- | --- | --- |
| **Gen 1 — No Memory** | Shrike, Sidearm, Kh-28, Martel | Loses lock immediately and drifts 1.6–2.4 nmi wide; easily seduced by 2-site blinking. |
| **Gen 2 — INS Memory** | Standard ARM, HARM, Kh-31P, Kh-58 | Coasts on inertial memory toward your last known position; resists wide blinking unless a partner blinks very close. |
| **Gen 3 — Dual-Mode MMW** | AARGM, AARGM-ER, Kh-31PD | Coasts to the target basket and activates a terminal millimeter-wave radar at ≤ 5 nmi—forcing hard-kill point defense. |

## Tactical Takeaways

- **Pair legacy radars with modern SAMs:** Placing an early-warning radar inside a Patriot or SA-10/11 umbrella lets it keep scanning safely unless a leaker breaks through.
- **Overwhelm blinking networks with salvos:** When flying SEAD against an AI blinking pair, fire staggered or multi-ARM salvos—or bring Gen 2/3 ARMs—to force the whole cluster dark so your strike package can slip through.
- **Remember warm-up windows:** Once you force an enemy 1960s–70s SAM site dark, it cannot snap back online instantly—use those 25–50 seconds to push your strike aircraft past its engagement ring.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (Counter-ARM Spec)](../../internal/EW/EPIC_2_COUNTER_ARM.md)
