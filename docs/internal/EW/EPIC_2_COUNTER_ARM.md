# Epic 2 (Part A) — Counter-ARM SEAD, 2-Site Blinking & 3-Gen ARMs

> **Status:** Implemented, offline-verified, and player-accepted in live Sea Power testing (`CA-01`–`CA-16` passed on 2026-12-16).  
> **Scope:** Part A delivers crew-delayed Counter-ARM radar shutoff, 2-site radar blinking, and SAM self-defense triage strictly for **land SAM sites and ground radars (`LandUnit`)**, plus 3-generation ARM seeker physics (`RadiationSeeker` / `Missile`). Ships and aircraft are excluded from Counter-ARM shutoff/blinking. See [Part B (`Auto-EW Crew` & AI EW Commander)](EPIC_2_AUTO_EW_CREW.md) for human-paced posture, jammer focus, airborne power, and Surge automation.

---

## Player Controls

Open **Radio Routine → Electronic Warfare** on any eligible **land SAM site or ground radar** (`LandUnit` with search or targeting radars; ships and aircraft do not show this card):

- **COUNTER-ARM DOCTRINE** (`Off` | `Auto-Shutoff` | `Blinking`):
  - **Off** *(Player default)*: Crew never shuts down radars automatically; full manual control.
  - **Auto-Shutoff**: On observing an inbound ARM, the crew waits a realistic human CIC reaction delay (`4–10 s` `[Gameplay Estimate]`, scaled by crew skill + `+0..5 s` when heavily jammed above `20%` corridor range loss) and then shuts down non-point-defense search & targeting radars for `20–45 s` `[Gameplay Estimate]`. When the dark window ends, radars pass through an **era-tiered re-radiation warm-up (`WarmingUp`)** before coming back online (`6.0–9.0 s` 1950s–60s tube/magnetron, `3.5–5.5 s` 1970s–80s monopulse/solid-state exciter, `1.5–3.0 s` PESA, `0.8–1.5 s` AESA/LPI `[Gameplay Estimate]`, scaled by crew skill). Radars that were already OFF stay OFF when restoring.
  - **Blinking**: Alternates radar emissions every `14–18 s` `[Gameplay Estimate]` (`+3–6 s` when peer datalink is jammed beyond `5 nmi`) with an operational allied land radar unit within `0.25–8.0 nmi` `[Gameplay Estimate]`, preferring untargeted partners first and including era-tiered warm-up on handoffs. Against general $(x, y)$ attacks: multi-ARM salvos on a single site still blink cleanly (ignoring outer-cone grazing within `+3°` bearing tolerance), partial saturation ($1 < y < x$) lets untargeted sites take blinking duty while targeted sites go dark, sequential ARMs on an active blinker trigger an immediate early handoff (`> 12 nmi`) or emergency abort to dark (`<= 12 nmi`), and full cluster saturation ($y \ge x$ distinct independent ARMs) aborts blinking (`+1.5–3.0 s` coordination delay) and drops all targeted sites dark.
  - **Apply Nearby**: Copies the current site's Counter-ARM mode to all eligible SAM sites and ground radars in the same formation or within `8 nmi`.
  - **Player Priority**: Manually enabling a radar while in `Reacting`, `Dark`, `WarmingUp`, or `BlinkTransmit` immediately locks `ManualOverride` until the ARM threat clears. Strict **EMCON** always takes precedence and is never overridden.

---

## Smart Land-Site Triage & Symmetrical AI

- **Strict Real-World Observability (Zero Peeking):** Counter-ARM never inspects hidden missile types or intended targets on unidentified tracks. Positively identified contacts (`Vehicle.Identified`) use their known identity; unidentified inbound missiles are classified as **Probable ARM** strictly from observable radar/RWR cues — supersonic speed (`>= 750 kt`), tight direct bearing (`<= 18°`) onto a currently emitting site, non-sea-skimming altitude (`>= 1,000 ft` beyond `8 nmi`), and absence of an active-radar seeker emission on RWR. Subsonic weapons, low terrain-huggers, or active-radar seekers classify as **Non-ARM Strike**.
- **Fixes Vanilla AI Radar-On Bug:** Vanilla `AI.CheckForRaiseAlert` enables all active sensors when an inbound weapon is detected. SPEAR suppresses that automatic enable on `LandUnit` sites when Counter-ARM triage decides `GoDark`.
- **When Armed SAM Sites & Covered Radars Keep Radars ON:**
  1. **Active ARM Intercept (`HoldActiveArmIntercept`):** Modern anti-missile SAMs (`SA-10`, `SA-11`, `Patriot`, etc. with `MaxAttackVelocity >= 1350 kt` `[Gameplay Estimate]` and AAW ammo remaining, not on `Weapons Hold`) keep their radars ON while an inbound ARM is inside their intercept envelope (`1.5–25 nmi` `[Gameplay Estimate]`) or while actively guiding a SAM against it.
  2. **Self-Defense vs. Non-ARM Strike / Close Attackers (`HoldActiveSelfDefense`):** Armed SAMs (`Weapons Free` or `Tight`) keep radars ON if non-ARM strike missiles/bombs are also inbound, or if a hostile aircraft is closing inside `14 nmi` `[Gameplay Estimate]` while the ARM is still outside `6 nmi`.
  3. **SAM Terminal Completion (`HoldActiveSamCompletion`):** Any SAM site already guiding an outgoing SAM holds radars ON while the inbound ARM is outside `8.0 nmi` `[Gameplay Estimate]`; once inside `8.0 nmi`, non-anti-missile batteries go dark.
  4. **Layered Land-to-Land Anti-ARM Umbrella (`HoldProtectedByUmbrella`):** Legacy radars and non-anti-missile SAM sites (`P-35`, `P-18`, `TPS-43`, `SA-2`, `SA-8`) stay ON when covered by an active allied **land** anti-missile SAM (`SA-10`, `SA-11`, `Patriot`) with free guidance channels (or already guiding against the ARM) and a healthy link (`<= 5 nmi` hardwired/LOS or unjammed datalink). If an ARM leaks inside `<= 8 nmi` (guided) or `<= 10 nmi` (unguided), the covered site immediately aborts (`Umbrella leaker — going dark`) and shuts down.
- **When Sites Go Dark / Blink (`GoDark`):** Pure ground radars (`P-35`, `P-18`, `TPS-43`, etc. with no AAW weapons), Winchester SAM sites (`0` AAW ammo), `Weapons Hold` sites, and legacy SAMs (`SA-2`, `SA-8`) with no close self-defense threat and no healthy umbrella cover.
- **AI Defaults:** When `EnableAiCounterArm` is enabled, AI `LandUnit` sites with an allied operational `LandUnit` radar within `0.25–8.0 nmi` default to `Blinking`; isolated AI `LandUnit` sites default to `AutoShutoff`.

---

## 3-Generation ARM Seeker Physics

| Generation | Representative Missiles | Behavior When Target Goes Dark |
|---|---|---|
| **Gen 1 — No Memory** | `AGM-45 Shrike`, `AGM-122 Sidearm`, `Kh-28`, `AS-12`, `AS-37 Martel`, `RGM-8H` | Loses lock immediately on shutoff and drifts laterally (`1.6–2.4 nmi` `[Gameplay Estimate]`) instead of coasting accurately on INS; easily seduced (`≤ 45°` off-boresight, `≤ 8 nmi`) by 2-site blinking. |
| **Gen 2 — INS Memory** | `AGM-78`, `AGM-88A/B/C HARM`, `Kh-31P`, `Kh-58`, `AS-11`, `YJ-91`, `LD-8` | Coasts on INS to `_lastKnownGeoPos`; resists wide blinking (only re-locks within `12°` / `3 nmi`). |
| **Gen 3 — Dual-Mode MMW** | `AGM-88E AARGM`, `AGM-88G AARGM-ER`, `SiAW`, `Kh-31PD`, `LD-10` | Coasts on INS to the target basket (`≤ 2.5 nmi`) and activates terminal active MMW radar at `≤ 5.0 nmi` `[Gameplay Estimate]` (`±30°` FOV), forcing hard-kill defense. |

---

## Manual In-Game Test Checklist

Use [SPEAR EW 03 - Counter-ARM & Blinking](../../tests/manual/SPEAR-EW-CounterARM-01.ini) with the full 16-case [Counter-ARM manual test sheet](COUNTER_ARM_MANUAL_TEST.md) (`CA-01`–`CA-16`, passed 2026-12-16).
