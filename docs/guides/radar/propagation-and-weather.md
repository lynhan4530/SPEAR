# Propagation, Clutter, Weather & FCR Memory

## Why This Exists

In vanilla *Sea Power*, ship, land, and aircraft radars operate with heavily simplified detection rules:

- Look-down penalties are a single flat number regardless of whether a target flies over flat open ocean or rugged terrain, and turning beam-on does nothing to a pulse-Doppler radar.
- Sea state applies a flat 5%-per-sea-state penalty to surface vessels regardless of hull size — meaning a giant aircraft carrier suffers the same sea clutter penalty as a tiny missile boat, while submerged submarines at periscope depth bypass sea-state clutter altogether.
- Rain, snow, and fog barely distinguish between long-wavelength VHF/UHF search radars and short-wavelength X/Ku-band fire-control radars.
- Once a fire-control radar locks onto a target, it ignores look-down clutter, Doppler notching, sea-skimmer multipath, wave shadowing, and weather completely.

SPEAR replaces those shortcuts with unified physics driven by each radar's actual **antenna architecture**, **signal-processing generation**, **frequency band**, and **live environment** (sea state, wave height, terrain vs. water, rain/snow/fog, and cloud ceiling).

<!-- Future screenshot: SPEAR Radar Diagnostics overlay showing a low-flying strike aircraft triggering [LOOK-DOWN] and [NOTCH] tags over rough seas -->

---

## How Radar Propagation & Weather Work

### 1. Radar Signal-Processing Generations

Every radar in SPEAR is classified by both its physical antenna (`2D Dish`, `3D Dish`, `PESA`, `AESA`) and its signal-processing era, which directly governs how well it separates real targets from sea, land, and rain clutter:

| Signal Class | Examples | Clutter & Notch Behavior |
| --- | --- | --- |
| **Non-Coherent Pulse** | Older 1950s–60s surface search, vintage air-search, early navigation sets (`AN/SPS-10`, `AN/SPS-55`) | Heavily degraded when looking down at sea or land clutter and inside heavy rain; cannot use Doppler velocity filtering (so targets cannot "notch" it, either). |
| **MTI (Moving Target Indicator)** | Cold War 2D/3D ship air-search and analog FCRs (`AN/SPS-49`, `AN/SPG-51`, `MR-710 Top Steer`) | Cancels stationary sea and land echoes moderately well, with a narrow blind-speed notch (~40 kt radial velocity) when a target flies nearly perpendicular inside clutter. |
| **Early Pulse-Doppler** | 1970s–80s fighter and AEW radars (`AN/AWG-9`, `AN/APG-63`, `AN/APS-138`, `Sapphire-23`) | Strong look-down rejection over water and land, paired with a wider main-lobe clutter notch (~75 kt radial velocity) that skilled pilots can exploit by turning beam-on. |
| **Modern Digital PD / AESA** | Modern phased arrays and digital airborne radars (`AN/SPY-1`, `AN/APG-77`, `AN/APG-81`, `AN/APY-9`, `Type 346A`) | Superior sea and terrain clutter rejection, tighter Doppler notch (~55–60 kt), and high resilience in rain. |

### 2. Look-Down Clutter & Clutter-Gated Doppler Notching

When an airborne radar (or a high-sited hilltop/mast radar) looks down at a low-flying target against the sea or terrain behind it, background returns flood the receiver:

- **Land is harsher than water:** Flying low over terrain produces far stronger background clutter than flying at the same altitude over calm water.
- **Sea State raises clutter:** Rougher seas increase look-down sea backscatter, especially for shorter-wavelength radars.
- **Honest Clutter-Gated Notching:** Turning 90° beam-on (zero radial closing speed) only puts you in a pulse-Doppler radar's Doppler notch **when the radar is actually looking down into sea or land clutter**. If a fighter is looking *up* at you against clear blue sky, there is no ground clutter to hide inside — so flying perpendicular against clean sky will **not** magically make you invisible.

### 3. Sea-Skimmer Multipath & Wave-Crest Shadowing

Over water, radar waves bounce off the sea surface and interfere with the direct return from very low-flying aircraft and sea-skimming anti-ship missiles:

- **Wavelength & Sea-State Multipath:** Calm seas act like a mirror, creating deep multipath fades for ultra-low skimmers; rougher seas scatter the bounce and shift the hazard toward physical wave blocking.
- **Deterministic Wave Shadowing:** In Sea State 3 and above, targets skimming down in the wave troughs lose detection range consistently rather than blinking erratically every frame.
- **Strictly Over Water:** Overland terrain never triggers ocean multipath or wave shadowing.

### 4. Surface Ship & Submarine Periscope Sea Clutter

Instead of vanilla's flat 5%-per-sea-state penalty, SPEAR weighs a surface target's **actual live radar signature** against the surrounding sea clutter:

- **Large warships** (carriers, cruisers, destroyers) rise cleanly above moderate chop, losing only modest detection range in heavy weather.
- **Small patrol boats and FACs** blend into whitecaps much sooner in Sea State 4+.
- **Submarine periscopes and snorkels** (`IsSubmerged` with raised masts) are now properly exposed to sea-state clutter — vanishing into rough seas against ordinary search radars, while dedicated maritime periscope-search radars (`AN/APS-116`, `AN/APS-137`, `Sea Spray`, `Searchwater`) retain a major real-world advantage for spotting tiny masts in chop.

### 5. Frequency-Dependent Rain, Snow & Fog Attenuation

Precipitation affects radar according to real-world electromagnetic physics (ITU-R two-way atmospheric attenuation):

- **Long-wavelength search radars (`VHF`, `UHF`, `L-Band`, `S-Band`)** like `AN/SPS-49` or `AN/SPY-1` punch right through heavy rainstorms with minimal range loss.
- **Short-wavelength tracking & surface radars (`X-Band`, `Ku-Band`, `Ka-Band`)** like fighter fire-control sets, `AN/SPG-62`, or CIWS radars suffer noticeable two-way attenuation in heavy rain — and non-coherent pulse sets also pick up raindrop volume clutter.
- **Altitude Matters:** Weather attenuation only accumulates along the portion of the radar path passing **below the live cloud ceiling**. High-altitude jets cruising cleanly above a storm deck aren't penalized by rain beneath them.

### 6. Fire-Control Radar (FCR) Coast Memory

Because fire-control radars now feel real clutter, notching, multipath, and weather, a momentary fade should not instantly drop a missile off the rail. SPEAR adds realistic **track coasting**:

- **Class-Scaled Coast Timers:** Older non-coherent/MTI trackers coast briefly (~1.5 s), early pulse-Doppler trackers hold longer (~2.5 s), and modern digital/phased-array trackers hold ~3.0–3.5 s before breaking lock if the echo does not return.
- **Slaved Illuminators:** Pure slaved CW illuminators (`AN/SPG-62` on Aegis ships) follow their parent primary tracker rather than independently dropping lock.
- **Hard Blindness Breaks Immediately:** If a target climbs into a radar's physical overhead blind zone or disappears behind a fixed array's field-of-view limit, the tracker does not cheat through the metal — it breaks lock cleanly.

---

## Tactical Impact

- **Use terrain and rough seas to mask ingress:** Low-altitude strike packages flying over hills or Sea State 4+ chop force older MTI and non-coherent radars to lose massive detection range.
- **Notch only when you have clutter behind you:** Against a high-altitude `E-3` or `F-15` looking down at you, cranking to the beam puts your radial velocity inside its Doppler notch. Against a ship looking *up* at you against clear sky, notching won't hide you — dive toward the horizon first.
- **Exploit storms against high-band fire control:** Heavy rain barely slows a cruiser's `UHF`/`S-Band` search picture, but it compresses `X`/`Ku-Band` engagement and fighter detection ranges below the cloud deck.
- **Hunt periscopes with the right aircraft:** Don't rely on general air-search radars to find a snorkeling submarine in Sea State 4+ — put an `S-3`, `P-3`, or `SH-60` with a periscope-optimized maritime radar on station.

---

## In-Game Controls & What You'll See

- **Diagnostics Overlay (`Ctrl+Shift+F6`):**
  - Header shows live **Sea State** (wave height and period), **Rain / Snow / Fog**, **Cloud Top** altitude, and running counters for **Look-Down**, **Notch**, **Multipath**, **Wave Shadow**, **Surface Clutter**, **Weather**, and **FCR Coast / Break**.
  - Contact table shows live multipliers (`Clut`, `MP`, `Rain`, `Wave`), target radial velocity (`Vr`), and active condition tags: **`[LOOK-DOWN]`**, **`[NOTCH]`**, **`[MULTIPATH]`**, **`[WAVE]`**, **`[CLUTTER]`**, **`[RAIN]`**, and **`[FOG]`**.
- **Mod Settings (`F10 → SPEAR → Radar`):** Every propagation and FCR coast subsystem can be toggled individually for testing or preference.

---

[← Back to SPEAR Radar Guide](../radar.md) · [Next: Planar Array Scan Loss, Scan Cadence & Cone of Silence →](antenna-and-scan.md) · [Technical Reference (Phase 1 Spec)](../../internal/Radar/PHASE_1_RADAR_PROPAGATION.md)
