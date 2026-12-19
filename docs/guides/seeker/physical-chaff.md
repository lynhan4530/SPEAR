# Physical Expanding Chaff & Active RF Decoys

## Why This Exists

In vanilla *Sea Power*, radar chaff works like a tabletop dice roll. When a chaff cloud enters an active missile's cone, the game rolls a hidden random percentage, locks out all further chaff checks for 35 seconds if the roll fails, and permanently blacklists that cloud for five minutes. Even worse, vanilla chaff clouds never move, drift with the wind, or fade — they sit frozen in mid-air at the drop point with an unrealistic 10,000 m² radar return for aircraft chaff and 100,000 m² for ship chaff. Meanwhile, semi-active (`SARH`) and radio-command SAMs ignore chaff altogether unless a thin straight line from the launching ship's radar happens to intersect the cloud's sphere.

SPEAR replaces all of that with **zero-dice physical chaff and active RF decoy simulation**. Every chaff burst and off-board decoy exists as a real physical object in the sky that blooms, moves with the wind or hovers under rocket power, competes against your unit's actual radar cross-section inside the missile's range, angle, and Doppler gates, and works seamlessly with SPEAR's live radar signatures and electronic warfare jammers.

<!-- Future screenshot: Anti-ship missile tracking a drifting SRBOC chaff bloom off a turning destroyer's beam with [CHAFF] tag in the native seeker panel -->

---

## How Physical Chaff & Active Decoys Work

Instead of rolling dice, every RF missile (`ARH`, `SARH`, and `RadioCommand`) continuously compares your unit's live radar echo against every active chaff cloud and decoy inside its seeker cone. There are no random rolls, no artificial 35-second lockouts, and no hidden player-only spoof caps — both sides play by the exact same physics.

### 1. Three Physical Countermeasure Classes

SPEAR automatically classifies vanilla and Workshop countermeasures (including 27 built-in entries plus unknown mod rounds) into distinct physical behaviors:

| Countermeasure Class | Examples | Physical Motion | Radar Return Profile |
| --- | --- | --- | --- |
| **Aircraft Passive Chaff** | Standard/Heavy aircraft chaff, Warsaw Pact & French air chaff | Starts at aircraft speed, rapidly decelerates via air drag (1–2 s) into live wind drift, and sinks gently. | Fast bloom (~0.8 s) to **22–45 m²** peak, then gradually disperses over its lifetime. |
| **Ship Passive Chaff** | `SRBOC`, `RR-144`, `Mk 182/214/216`, `Type 726-4`, `PK-10`, `SYLENA`, `MASS` | Vanilla 3D launch & burst visuals stay untouched; SPEAR anchors the logical RF radar cloud to the burst center, blooms it over ~2.5 s, and drifts it downwind above the waves. | Era-calibrated **2,200–7,500 m²** X-band peak (matched to *Sea Power*'s ship RCS scale), sustaining before fading out. |
| **Active Off-Board RF Repeaters** | `Mk 234 Nulka`, `Nulka ADAP`, `NGDS Sealem`, `Siren`, `C-GEM` | Launches off-beam (~110 m), then **hovers under rocket power** matching ~90% of the ship's forward speed while slowly walking off to the flank. | Actively amplifies incoming radar pulses to match or exceed the defending ship's radar cross-section (**1.85×–2.10×** up to a realistic power ceiling) while preserving ship-like Doppler. |
| **Non-RF / IR-Only Rounds** | Mislabeled DIRCM / flare-only entries | Unchanged (left for thermal/IR defense). | **0 m²** RF return — never falsely spoofs radar missiles. |

### 2. Doppler Velocity Filtering & Seeker Generations

Because passive chaff slows down to wind speed almost immediately, modern missile seekers can tell the difference between a fast-moving jet and a slow cloud of foil hanging in the breeze:

- **1960s–70s Conical-Scan Seekers** (`AIM-7E`, `SS-N-2 Styx`, `Exocet MM38`): No real Doppler velocity filter and wide tracking gates. Easily pulled off target by both aircraft and ship chaff.
- **1970s–80s Early Monopulse / Pulse-Doppler** (`AIM-7F/M`, `RGM-84C`, `AIM-54A`): Good rejection of slow chaff against a fast head-on aircraft, but vulnerable when a target turns beam-on (notching), against slow warships whose speed overlaps wind-drifting chaff, or against active repeaters.
- **1990s–2010s Modern Monopulse / PD** (`AIM-120C/D`, `R-77`, `SM-6`, `Meteor`, `MM40 Block 3`): Tight range and angle gates, strong Doppler filtering, and leading-edge tracking that rejects passive chaff trailing downwind behind a warship. Defeating these requires maneuvering to match chaff velocity (notching), lowering your ship's radar aspect, pairing defensive jamming with chaff, or launching an active repeater like `Nulka`.
- **2015+ AESA / Digital Imaging Seekers** (`PL-15/16`, `AIM-260`, `R-77M`, `AAM-4B`, `LRASM`): Tightest resolution cells and strongest passive-chaff discrimination, yet never 100% magically immune — coordinated jamming, notching, or active decoys can still challenge them. *(SPEAR also fixes the vanilla quirk where 27 Workshop RF missiles missing an anti-chaff value silently became 100% immune.)*

### 3. Direct Synergy With Live Radar Signatures (`SPEAR.RCS`)

Because chaff uses realistic square-meter radar cross-sections instead of vanilla's inflated 100,000 m² constant, **your ship's or aircraft's live aspect directly determines whether chaff works**:

- A destroyer or cruiser caught broadside with a 12,000 m² radar return will still outshine a single 3,800–4,800 m² chaff bloom against a modern anti-ship seeker.
- Turn that same ship **bow-on** to shrink its live aspect signature to ~2,000 m², pair defensive ECM with seduction chaff off the beam (or launch `Nulka`), and the blooming cloud physically outshines your hull as you pull clear.
- Stealth fighters and clean-loadout jets naturally gain far stronger protection from realistic 25 m² air chaff bursts than heavily loaded "Beast Mode" aircraft.

### 4. Smooth Centroid Pull, Separation & Blind INS Reacquire

Real missiles do not teleport from your ship onto a chaff cloud on frame one:

1. **Resolution-Cell Overlap (`[CENTROID]`):** Right after launch, while your ship or aircraft and the blooming chaff cloud still sit inside the same seeker beam and range gate, the missile sees a blended radar center. Its aimpoint smoothly pulls off your hull toward the stronger return as the cloud blooms (only an active repeater or heavy terminal RGPO jamming can break lock out of the shared cell early).
2. **Clean Separation (`[CHAFF]` / `[DECOY]`):** As your ship turns away, the wind carries the chaff clear, or a `Nulka` decoy walks off your beam, the two returns split into separate seeker cells. Whichever holds the stronger effective return inside the tracked gate wins.
3. **Decay, Fly-Past & Clean Ballistic Miss (`BALLISTIC`):** There is no permanent chaff trap and no unrealistic 180° boomerang turn. Once a missile flies past an intangible chaff cloud (or the cloud disperses), it drops lock cleanly: if the real target is still ahead inside its forward cone (or cued by a real post-pitbull datalink such as 1-way `AIM-120A/B/C` with the shooter still nose-on, or 2-way networked `AIM-120D` / `SM-6` / `PL-15` / `Meteor`), the seeker can coast and reacquire. Once the target has passed behind the missile's 90° beam — or a no-datalink missile (`AIM-54A`, `RGM-84`) flies past chaff with the target outside its hard gimbal stop — guidance cuts off permanently and the missile flies straight **ballistic** until self-destruct.

### 5. Bistatic `SARH` & `RadioCommand` Illumination Beams

Semi-active (`SARH`) and radio-command SAMs no longer depend on a lucky straight-line collision check. SPEAR evaluates every active chaff cloud and decoy inside the guiding fire-control radar's illumination cone (including off-axis `CEC` Forward-Pass ships!) using true bistatic Doppler geometry — so chaff blooming beside or behind a defending aircraft or warship genuinely competes inside the illuminated volume. Dedicated anti-radiation missiles (`HARM`, `Shrike`, `Kh-31P`) remain completely immune to chaff.

### 6. Unified Jammer + Chaff Seduction & Honest Home-on-Jam (`SPEAR.EW`)

SPEAR's electronic warfare and missile seeker physics run as one unified system:

- **RGPO / VGPO Dump-to-Chaff (`[JAM+CHAFF]`):** When a ship's or fighter's defensive jammer actively pulls a missile's range or velocity gate off-target, it walks the seeker straight into nearby bloomed chaff or a `Nulka` decoy — drastically lowering the seeker's Doppler and leading-edge resistance.
- **Noise Jamming:** Heavy in-band noise reduces your unit's skin return SNR and widens the missile's confusion cell, helping bloomed clouds outshine larger hulls.
- **Honest Home-on-Jam (HOJ):** Passive chaff foil does not transmit radio waves. If an inbound missile is flying passive HOJ straight down your active jammer beam, passive chaff will **not** seduce it — unless you either launch an **emitting active RF repeater** (`Nulka` / `Sealem`) or cut your jammer after blooming chaff so the missile snaps back to active radar straight into the cloud.

---

## Tactical Impact

- **Ships — Turn bow-on and maneuver away from your bloom:** Don't sit broadside expecting one SRBOC burst to save a cruiser. Present your narrowest bow/stern aspect to minimize your radar signature, keep defensive ECM active to walk the seeker's gate into the cloud, and turn away so the cloud separates cleanly off your beam.
- **Use `Nulka` against modern sea-skimmers:** Against modern pulse-Doppler and AESA anti-ship missiles (`MM40 Block 3`, `LRASM`, `YJ-18`), wind-drifting passive chaff alone struggles if you are moving fast — `Nulka`'s hovering forward-matched flight profile keeps it inside the seeker's Doppler gate long enough to pull the missile wide.
- **Fighters — Notch + Chaff beats modern BVR missiles:** Dumping chaff while flying straight head-on at 450 knots against an `AIM-120` or `PL-15` is almost useless because the seeker filters out slow foil instantly. Crank to the beam (90° notch) so your radial speed matches the drifting chaff cloud, drop a burst, and pull away — the missile's Doppler filter collapses and the cloud captures the track.
- **Timing matters:** Dropping chaff at long range only pulls the missile briefly before it flies past and reacquires. Well-timed terminal seduction combined with a turn forces the missile past its gimbal limits so it cannot reacquire.
- **Watch out for passive HOJ:** Against HOJ-capable missiles homing on your jammer, passive chaff alone won't pull them off while your jammer screams — either deploy an active RF decoy or blink your jammer once your chaff wall has bloomed.

---

## In-Game Controls & What You'll See

- **Native Missile Seeker Status Panel:** Click any in-flight RF missile to see live countermeasure tags directly on its header:
  - **`[JAM+CHAFF]`** — Missile seduced into chaff/decoy with active EW jammer assistance.
  - **`[DECOY]`** — Missile captured by an active off-board RF repeater (`Nulka`, `Sealem`, etc.).
  - **`[CHAFF]`** — Missile captured by a passive chaff cloud.
  - **`[CENTROID]`** — Target and chaff cloud are overlapping in the same seeker resolution cell, pulling the aimpoint off-center.
- **Combat Log:** Clean one-time seduction entries (`CHAFF`, `RF DECOY`, or `JAM+CHAFF SEDUCTION`) showing which cloud captured which missile and the physical signal ratio.
- **Diagnostics Overlay (`Ctrl+Shift+F7`):** Displays live wind speed, active physical cloud count, total chaff captures, active RF decoy captures, EW-assisted seductions, centroid pulls, normalized missing anti-chaff counts, **`BALLISTIC`** post-miss/post-chaff cutoffs, and live airborne radial velocity vs. the seeker's Doppler notch gate (`Up 480/75kt` → `BEAM 38/75kt` / `NOTCH 35/75kt`) so you can see exactly when a maneuvering jet enters the notch window.
- **Workshop Modder Overrides (`seeker_profiles.ini`):** Mod authors can add custom `[Countermeasure:<ammo_id>]` entries (setting class, peak RCS, bloom/decay timing, launch offset, and repeater multiplier) or tune per-missile `ChaffRejectionScale` without editing vanilla files.

---

[← Back to SPEAR Seeker Guide](../seeker.md) · [DynamicRCS Guide](../rcs.md) · [DynamicEW Guide](../ew.md) · [Technical Reference (Spec & Test Table)](../../internal/Seeker/PHASE_3_PHYSICAL_CHAFF.md)
