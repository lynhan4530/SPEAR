# `SP_DynamicEW` — Bucket of Post-Launch Improvements (Post-1.0 Discovery)

> **Status**: `[ ] Backlog / Discovery` (Scheduled **after** `v1.0.0` — Phases 6 & 7 remain focused and lean)  
> **Scope Rule**: Every item below is parked post-launch by design (**Option 1**). Nothing in this file is committed for `v1.0.0` until explicitly promoted to a post-launch phase after discovery and engine validation.  
> **Related Docs**: [OVERVIEW.md](file:///G:/Project/DynamicEW/Task/OVERVIEW.md) | [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md)

---

## 1. DRFM Search & Track Deception — Hybrid Path (Option C + Anti-Magazine-Drain Guardrails)

*Note: Terminal missile-seeker DRFM (`RGPO` / `VGPO` wide-miss & chaff/Nulka seduction) is already shipped in Phase 2 (`v0.2.0`), and DECM salvo saturation is shipped in Phase 5 (`v0.5.0`). This post-launch track expands DRFM to **enemy search radars, fire-control tracks, and tactical maps**.*

### Verified *Sea Power* Engine Constraint
- `PlottingTable.LocalVehicles` (`live_PlottingTable.cs:39, 310-338`) is strictly keyed **1-to-1 by real `ObjectBase`** (`Dictionary<ObjectBase, Vehicle>`). One unit in the game world can produce at most one native `Vehicle` map icon.

### Historical Era Eligibility & Simultaneous Enemy Radar Channel Caps
- **Open-Source Historical Era Gate** *(Association of Old Crows 1975, FAS / U.S. Navy / Raytheon timelines)*:
  - **1960s–Mid-1980s Cold War (Vanilla Era — `SLQ-32(V)3`, `AN/ALQ-99`, `Buket`)**: Used analog memory loops & noise repeaters — **NO** modern search-radar DRFM ghost-cloning (they stay on authentic Noise Jamming + Phase 2 basic terminal seeker deception).
  - **Late 1980s–1990s Early Digital DRFM (`AN/ALQ-165 ASPJ` 1989+, digital `AN/ALQ-184`)**: Compact self-protection DRFM only (**`1–2` simultaneous enemy tracking radars** `[Gameplay Estimate]`).
  - **2000s–2020s Multi-Channel AESA DRFM (`AN/ALQ-249 NGJ`, `AN/SLQ-32(V)7 SEWIP Block III`, `L175M Khibiny`, `SPECTRA`, `J-16D`, `Type 055`)**: Full wideband multi-channel Search/Track DRFM deception & ghost cloning.
- **Simultaneous Enemy Radar Channel Caps (`[Gameplay Estimate]`, Not a Floodlight!)**:
  - Unlike **Noise Jamming** (floodlight — blinds all `7` enemy ships in the same cone at `100%`), **DRFM Deception** must digitally match each enemy radar's unique waveform/PRI separately:
    - **Early Digital Deceptive Pods**: **`1–2`** enemy radars simultaneously.
    - **Modern Airborne Multi-Channel AESA DRFM (`AN/ALQ-249 NGJ`, `Khibiny`, `SPECTRA`)**: **`3–4`** enemy radars simultaneously (sharing its `3`-beam aperture budget).
    - **Large Shipboard AESA DRFM (`AN/SLQ-32(V)7`, `RJZ-XXX_OECM`)**: **`4–6`** enemy radars/seekers simultaneously.
  - **Dense-Fleet Tactical Trade-Off**: Against `7` enemy ships in one cone, `1` DRFM Growler only deceives the top `3–4` priority radars — the remaining `3–4` ships see an unspoofed picture and can cross-check over `Link 16 / CEC` to expose the ghosts! Thus **DRFM shines** against `1–3` isolated ships/pickets/SAM sites (or with `2+` DRFM jammers), while **Noise Mode shines** against dense multi-ship formations.
  - **Friendly Units Covered**: Self-screens itself (`1` unit), plus friendly aircraft flying tightly inside its **Escort Cover Bubble** (same radar beam); stragglers outside the bubble remain exposed.

### Stage 1 (Core, Zero Engine Risk) — DRFM Track-Pulling / Position Spoofing
- Modern DRFM jammers (`AN/ALQ-249 NGJ`, `AN/SLQ-32(V)7`, `L175M Khibiny`, `SPECTRA`, etc.) inject false range and velocity offsets into jammed enemy radar `TrackComponent` updates for themselves and escorted strike aircraft (`[Gameplay Estimate]`: `~3–12 nmi` along the radar line of sight).
- Enemy ships and AI fighters see a convincing radar track in the wrong position and waste their opening shots into empty water/sky until they **burn through**, receive an **off-axis `CecMod` / AWACS cross-angle fix** (exposing the range lie), or acquire the unit via **`SP_DynamicIR` IRST / visual**.
- **Engine safety**: 100% native `TrackComponent` (zero dummy entities, zero savegame risk, zero scoring/victory-trigger risk, 100% symmetrical Player & AI).

### Stage 2 (Opt-In Experimental Toggle) — Multiple Shootable DRFM Ghost Clones
- Spawns `2–4` lightweight, invisible, non-colliding decoy proxy entities per active DRFM jammer that appear **only** on the jammed enemy's radar scope (invisible to off-axis CEC ships, visual, and IRST).
- **Mandatory Engine Safety Gates**:
  - Excluded from mission victory/loss triggers, scoring counters, collisions, and "Enemy Destroyed!" kill-feed messages.
  - Auto-despawned cleanly before save/load serialization and capped globally to preserve zero-GC / FPS budgets.

### DRFM Power Management — `Noise` vs. `DRFM Deception` vs. `Hybrid`
Modern DRFM jammers (`AN/ALQ-249 NGJ`, `AN/SLQ-32(V)7`, `L175M Khibiny`, `SPECTRA`) must actively budget transmit power, beams, and heat instead of getting DRFM "for free":
- **Modes**:
  - **`Noise Mode`**: Blasts raw static to shrink enemy radar detection range across the corridor (hides strike packages, louder on ESM).
  - **`DRFM Deception Mode`**: Replays coherent fake echoes (Track-Pulling / Ghost Clones) in place of noise blinding.
  - **`Hybrid Split` (`MultiBeamAESA` only)**: Runs `Noise` on Beam 1 and `DRFM` on Beam 2, splitting the `3`-beam AESA power budget.
- **Benefits of DRFM Mode**:
  1. **Lower ESM Signature than Barrage Noise**: Replays brief pulse-matched returns instead of screaming continuous static across a band.
  2. **Targeting Confusion & Illuminator Saturation**: Shifts tracks off true position and/or splits enemy FCR attention during strike windows.
  3. **Pressures High-ECCM Radars**: Forces even modern radars that resist raw noise to pause and cross-check tracks.
- **Downsides & Trade-Offs**:
  1. **Gives Up Noise Blinding on That Beam/Band**: You cannot drown a radar in static and show it crisp fake echoes in the same band simultaneously — the enemy keeps most of its normal radar detection range (trading *invisibility* for *misdirection*).
  2. **Beam, Power & Thermal Budget**: Active DRFM consumes beam slots from `MultiBeamAESA`'s `3`-beam cap; spawning more ghosts (`3–4`) builds extra thermal heat (faster overheat / slower Surge cooldown) and reduces per-ghost fidelity (easier for modern radars to flag as fake).
  3. **Fragile Against Multi-Sensor Networks (`CecMod` + `SP_DynamicIR`)**: An off-axis `CEC` ship, `E-2D` AWACS, or `IRST` breaks the illusion immediately, leaving the unit exposed at full radar range with zero noise cover until switching back to `Noise`.
  4. **Still Breaks EMCON**: Actively transmitting pulses back at the enemy radar still gives modern digital ESM (`ALQ-218` / `SLQ-32(V)6+`) a bearing strobe back to the real jammer.

### Player Counter-DRFM Control — **`Mark as Suspected Decoy`** (`MapUnitViewModel.GetContextMenuItems`)
Because Enemy AI will symmetrically use DRFM, human players need a clean way to classify suspected false contacts without fighting their own `Weapons Free` ships:
- **Native Right-Click Menu (`live_MapUnitViewModel.cs:1895-1924`)**: Inject **`Mark as Decoy`** *(and `Clear Decoy Mark`)* right alongside `Friendly`, `Neutral`, and `Hostile`.
- **Effects**:
  - Immediately blocks friendly `Weapons Free` ships and CAP Zone fighters from auto-firing or auto-intercepting that contact.
  - Dims the contact icon / tags `[DECOY?]` on the EW map overlay to keep the tactical picture readable.
  - **Wrong-Guess Safety Net**: If a player mistakenly marks a *real* enemy unit as a decoy, ships hold fire until visual, `IRST`, or positive cross-angle ID confirms it — triggering a **`Contact XXXX CONFIRMED REAL!`** alert and auto-clearing the decoy mark.

### AI Counter-DRFM Decision Loop & Task-Force-Wide `DRFM Skepticism` (`0% – 100%`)
Because DRFM deception does not paint a giant noise strobe on enemy radar scopes, an enemy CIC genuinely **does not know which bearing the next fake contact will come from**. Once they catch a ghost, skepticism rises **task-force-wide across ALL unconfirmed radar contacts** (both fake ghosts **and** real aircraft/missiles — zero AI cheating!).

#### 1. How the `DRFM Skepticism` Meter (`0% – 100%`) Moves `[Gameplay Estimate]`
Tracked per ship and shared fleet-wide when **Link 16 / CEC** is active (if their datalinks are jammed, each ship learns on its own):
- **Raises Skepticism**:
  - **Wasted shot on empty sky** (a fired SAM flies through a fake ghost and finds nothing): **`+35%`**, and the AI immediately marks that specific ghost using the **same `Confirmed Decoy` flag** as the player so it is never fired on again.
  - **Cross-sensor bust** (off-axis ship, `E-2D` AWACS, or `IRST` sees empty space where a radar reported a contact): **`+25%`** + marks that specific ghost as `Confirmed Decoy`.
  - **`PESA` / `AESA` pulse anomaly flagged** (modern radar spots DRFM range/Doppler jitter): **`+10–15%`**.
- **Lowers Skepticism (Self-Balancing Recovery)**:
  - **Quiet time decay**: Drops **`~10–15%` per minute** when no new ghosts are exposed.
  - **Real-Threat Shock (`-30%`)**: If an unconfirmed contact turns out to be a **real** missile or bomber reaching close range (or scoring a hit), CIC immediately drops skepticism back down and resumes engaging **unconfirmed** contacts aggressively — while **still ignoring previously marked `Confirmed Decoy` contacts** (so already-exposed ghosts are never re-engaged, though *other* unconfirmed ghosts could still draw fire!).

#### 2. How Ship/SAM AI Behavior Changes Across 3 Thresholds (Global, Real OR Fake Contacts)
*(Scope note: Keep strictly to Ship/SAM fire-control & EW doctrine — do **not** overhaul CAP fighter BVR/VID AI, which belongs outside an EW mod.)*
- **`0% – 29%` — Normal (Trusting)**: Engages unconfirmed radar contacts normally.
- **`30% – 69%` — Cautious ("Verify First" Everywhere)**:
  - Adds a verification hesitation delay (`~8–15s` `[Gameplay Estimate]`) before launching full long-range VLS salvos at *any* unconfirmed contact (waiting for a 2nd sensor: `CEC`, `E-2D`, `IRST`, or visual).
  - Restricts long-range shots on unconfirmed tracks to **1-missile probes** (shoot-look-shoot) instead of dumping `2–4` missile salvos.
- **`70% – 100%` — High Skepticism ("Strict Confirmation Required")**:
  - Holds long-range VLS fire on *any* single-radar unconfirmed contact until either:
    1. **Multi-Sensor Confirmed** (off-axis ship, `E-2D` AWACS, `IRST`, visual, or matching ESM emission), **OR**
    2. **Self-Defense Override Range (Configurable in Standing Orders / Tactical Doctrine)**: Once *any* unconfirmed contact crosses inside the fleet's self-defense override range (raised higher than `12–15 nmi` — e.g., default **`~25–30 nmi`** `[Gameplay Estimate]` to handle Mach 2–3 sea-skimmers, and **configurable by the player in the Standing Orders / Tactical Doctrine panel**), ships override skepticism and fire immediately.

#### 3. Expected Tactical Payoff Against AI
- **Zero AI cheating & zero VLS magazine cheese**: AI genuinely cannot distinguish real vs. fake unconfirmed contacts until verified, yet naturally shifts to probe shots and hold-fire rather than emptying its magazines.
- **"Boy Who Cried Wolf" Strike Window**: Popping DRFM ghosts on one flank pushes the enemy task force into `Cautious`/`High Skepticism` everywhere — buying your **real** follow-up strike jets or sea-skimmers precious hesitation seconds before the enemy commits full salvos (and making killing/jamming their off-axis `E-2D` or picket ship even more rewarding).

---

## 2. Advanced AI EW Doctrine & Counter-ARM SEAD / Blinking (Blueprint Locked via `/grill-me`)

> **Human-Fairness Gate (Mandatory Rule)**: Rapidly flicking radars/jammers ON and OFF is micro that a human commander managing a full fleet cannot perform at 100% efficiency. Every automated behavior below **must** run on realistic human CIC reaction delays/cooldowns (`[Gameplay Estimate]`, scaled by crew skill) and provide a **matching optional player auto-toggle** (default OFF for player manual priority) so AI never plays with superhuman reflexes.

### Verified Live Engine Audit (`live_RadiationSeeker.cs`, `AI.cs`)
1. **Backwards Vanilla Counter-ARM Reaction (`AI.cs:4887-4905`)**: Vanilla `AI.CheckForRaiseAlert` responds to an inbound ARM by calling `EnableAllActiveSensors()` — turning every radar ON at full blast instead of shutting down.
2. **All Workshop ARMs Act Like Legacy Single-Mode ARMs (`all_missile_ew.csv`)**: Modern dual-mode ARMs (`AGM-88E AARGM`, `AGM-88G AARGM-ER`, `SiAW`, `Kh-31PD`) are plain `AntiRadiationHoming` with no terminal active MMW radar fallback.
3. **No 2-Site Radar Blinking (`live_RadiationSeeker.cs:48`)**: When `CurrentIntendedTargetObject != null`, vanilla locks `_potentialContacts` strictly to that one unit, preventing nearby blinking SAM sites/ships from seducing older ARMs off-axis.

### A. Counter-ARM Radar Shutoff, Smart Triage & 3-Gen ARM Doctrine
1. **Symmetrical Crew-Delayed Automation (`Off` / `Auto-Shutoff` / `Blinking`)**:
   - Exposed in **Standing Orders / `Unit Status → Electronic Warfare`** for the player (default `Off` / manual) and used symmetrically by AI.
   - Enforces realistic human CIC reaction delays (**`~4–10s`** to recognize an inbound ARM and cut power, **`~20–45s`** dark window `[Gameplay Estimate]`, plus crew-skill variance — zero `0.1s` robotic radar-flicking).
2. **Smart Triage (Shoot vs. Go Dark)**:
   - **Land SAM Batteries**: Strongly prefer `Auto-Shutoff` / `Blinking` on confirmed inbound ARMs (unless a guided SAM is seconds from hitting an enemy bomber).
   - **Warships (`DDG` / `CG` / `FFG`)**: Only go dark + execute an evasive turn if **no non-ARM anti-ship missiles** are also inbound right now (or an off-axis `CecMod` consort can keep watching the sky for them). If AShMs are inbound alongside HARMs, warships stay active to defend the fleet with SAMs/CIWS — creating authentic combined-arms SEAD+ASuW dilemmas!
3. **Full 3-Generation ARM Counter-Play + 2-Site Radar Blinking**:
   - **Gen 1 — Cold War No-Memory ARMs (`AGM-45 Shrike`, `AGM-122 Sidearm`, `Kh-28`, `AS-12`)**: Immediately lose lock and miss wide on radar shutdown; easily seduced/oscillated into empty ground/water between two nearby blinking emitters.
   - **Gen 2 — INS-Memory ARMs (`AGM-78`, `AGM-88A/B/C HARM`, `Kh-31P`, `Kh-58`, `YJ-91`)**: Coast on `INS` to `_lastKnownGeoPos` — still lethal against stationary Land SAMs that shut down late, while maneuvering warships that cut radar early and turn leave the missile hitting empty water behind their wake.
   - **Gen 3 — Modern Dual-Mode MMW ARMs (`AGM-88E AARGM`, `AGM-88G AARGM-ER`, `SiAW`, `Kh-31PD`)**: Coast on `INS` to last known spot, then activate a **terminal Millimeter-Wave (MMW) active radar seeker** (`~4–6 nmi` `[Gameplay Estimate]`) that still acquires and strikes darkened, maneuvering ships — forcing interception via SAM/CIWS/chaff rather than pure radar shutoff.

### B. Doctrine-Paced Human AI EW Commander (Phase 1–5 Controls)
- **Slow Human CIC Cadence (`~15–30s` decision cooldown + crew-skill delay `[Gameplay Estimate]`)**:
  - **Radar Posture**: Patrols in `Stealth Emissions` pre-contact → `Balanced` on contact → `Burn-Through` only when blinded down an active threat corridor (stepping back down if `Burn-Through` draws an ARM).
  - **Airborne EW Energy**: Patrols in `Eco Loiter`, flips nose radar OFF (`Quiet Jamming`) during active jamming to save Surge heat, and escalates to `Auto Split` / `Full Corridor` + `Jammer Surge` only when friendly strikes or hostile SAMs enter engagement range.
  - **Dynamic Focused Band**: Shifts ship/air jammers to `Fire Ctrl` / `Seekers` when hostile missile salvos are inbound.
- **Matching Player `Auto-EW Crew` Toggle (Default OFF)**: Optional per-group toggle in `Unit Status → Electronic Warfare` allowing players to delegate the exact same slow human-paced EW doctrine to their own CIC crew if they want lower micro in massive carrier battles.

---

## 3. Electronic Support (ESM / ELINT) Overhaul — The 3rd Pillar of EW (Full Blueprint Locked via `/grill-me`)

- [x] ~~Epic 3 first pass — fix instant jammer identification and add Passive intercepts to the EW tab~~. Accepted in SPEAR on 2026-12-12.

See the [SPEAR test record](../../ESM_MANUAL_TEST.md) for results by edition. The [standalone walkthrough](../docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md#p8-tc01--passive-jammer-identification) documents the original fixture.

**Remaining scope** includes receiver generations, look-through, same-bearing contacts, non-jammer triangulation and the wider ELINT and RWR interfaces. The original design below remains a reference for those follow-ups.

### Verified Live Vanilla ESM Bugs & Gaps (`live_ESM.cs`, `live_ESMParameters.cs`)
1. **No LPI / AESA vs. ESM Era Gap (`live_ESM.cs:300`)**: A 1960s analog ESM (`Watch Dog`, `WLR-1`, `SLQ-32(V)2`) detects and classifies a 2025 `LPI` / `AESA` radar (`F-35 AN/APG-81`, `SPY-6`, `Type 346A`) at the exact same signal formula and `_identificationTime` as a 1960s mechanical dish.
2. **Zero Own-Jammer "Look-Through" Deafness (`live_ESM.cs:383-407`)**: Blasting `100 kW` of barrage jamming in `S/X-Band` has zero effect on the jamming unit's own ESM sensitivity in that same band.
3. **Instant Frame-1 Jammer Auto-ID Bug (`live_ESM.cs:266-273, 341-378`)**: Any unit in `_ECMSystemsTryingToJamMe` sets `flag7 = true` / `wasIdentified: true` on frame 1 from `100+ nmi` away with zero ELINT observation time.
4. **Same-Bearing Shadowing Bug (`live_ESM.cs:412-449`)**: Within `_angularResolutionDegrees / 2`, vanilla keeps only the closest emitter and completely deletes farther emitters behind it — even if the closer ship runs a tiny nav radar and the farther ship behind it is a carrier blasting S-Band air search.
5. **Thin RWR / ELINT Picture (`live_ESM.cs:112, 165-244`)**: RWR is disabled for AI units, only reports lock/missile (not Search vs. Track vs. Lock), and offers no live CIC emitter intercept table.

### Locked Post-1.0 ESM / ELINT Design
1. **True Era Matrix (`Analog` vs. `Early Digital` vs. `Modern Wideband ELINT`)**:
   - Classify Vanilla + Workshop ESM receivers (`esm_system_profiles.csv`, zero `.ini` overrides) across `Analog` (`Watch Dog`, `WLR-1`, `SLQ-32(V)1-3`), `EarlyDigital` (`SLQ-32(V)4-5`, late Cold War/1990s digital RWR/ESM), and `ModernWidebandELINT` (`AN/ALQ-218`, `AN/SLQ-32(V)6/7`, `EP-3E`, `RC-135`, modern fighter EW suites).
   - Cold War `Analog` ESM suffers major detection-range & ELINT classification-time penalties against modern `AESA` / `LPI` radars (`[Gameplay Estimate]`), while `ModernWidebandELINT` digs `LPI` signals out cleanly and feeds sharper bearings into triangulation.
2. **Combined Own-Jammer "Look-Through" Deafness (Continuous Era Curve + Automatic Peek Cycle)**:
   - **Baseline Co-Band Deafness (`[Gameplay Estimate]`)**: Actively jamming heavily deafens your own ESM in the **jammed bands** (`Barrage` `~70–85%` range loss, `Spot`/`Deceptive` `~40–50%`), while **non-jammed bands** remain clear and off-axis consorts still listen normally. Modern `MultiBeamAESA` + digital ESM (`NGJ`/`ALQ-218`, `SLQ-32(V)7`) uses rapid microsecond look-through to keep **`~85–95%` sensitivity** with zero jamming dip.
   - **Automatic Look-Through Peek Cycle (Cold War / Spot)**: Cold War `Barrage` and `Spot` jammers can execute brief automatic look-through dips (`~1–2s` every `~10–15s` `[Gameplay Estimate]`, toggleable `Look-Through: Auto / Continuous`) to grab periodic ESM snapshots at the realistic cost of brief jamming gaps.
   - **Nearby Friendly Consort ESM Blanking (Backlobe vs. Forward-Beam `[Gameplay Estimate]`)**:
     - *Consort behind jammer (backlobe bleed, matching `EwPhysicsMath.ComputeJammerOffBoresightEmission`)*: Cold War `Barrage` (`-20` to `-22 dB` rear) saturates a close analog ESM consort's co-band front-end under `~1–2 nmi` (fading by `~3–5 nmi` to a narrow blind sector looking back through the jammer); `1980s Spot/Deceptive` (`-26` to `-30 dB`) only affects tight spacing `< ~0.5–1 nmi`; modern `MultiBeamAESA` (`-38` to `-42 dB`) + modern digital ESM spatial nulling remains nearly unaffected even at `~0.5 nmi` (ignoring only the razor-thin consort bearing).
     - *Consort inside forward beam*: Standing directly inside a friendly jammer's `100%` forward beam deafens co-band ESM out to `~10–30+ nmi`.
3. **Vanilla ESM Bugfixes + Silent EMCON ELINT Triangulation**:
   - **Fix Instant Jammer Auto-ID**: Jammers start as `Unknown Jammer (Bearing · Bands)` and require real era-scaled ELINT observation time before platform classification/identification.
   - **Fix Same-Bearing Shadowing**: Keep distinct frequency bands and louder emitters behind closer weak contacts instead of discarding farther ships on the same bearing.
   - **Silent Non-Jamming ELINT Triangulation + `TDOA / FDOA` Geolocation Bonus**: Extend Phase 4's networked GDOP error-ellipse triangulation (`EwTriangulationManager`) to **ordinary emitting enemy radars** heard by `2+` mutually networked ESM units (`EP-3E`, `E-2D`, EMCON DDGs), enabling true passive EMCON hunting without ever turning friendly radars ON. When `2+` modern digital ELINT aircraft (`EA-18G ALQ-218`, `EP-3E`, `RC-135`, `F-35`) fly widely separated, **opposite-heading `Counter-Rotate` (`Revert`)** racetracks (strong Doppler velocity differential = `FDOA` + wide baseline = `TDOA`), tighten their passive geolocation ellipses significantly faster and sharper than same-heading `Trail` pairs (`[Gameplay Estimate]`).
4. **Live ELINT & RWR UI (`EW` Tab Summary + Optional Pop-Out `ELINT` Console)**:
   - **Compact `Unit Status → Electronic Warfare` Summary**: Clean 1–2 line readout (`ESM Tier · Look-Through % · X Emitters (Y LOCK)` + hover tooltip) keeping the main tab clutter-free.
   - **Optional Pop-Out `ELINT` Console (1-Click Button Next to `3D Profile`)**: Dedicated CIC intercept table displaying live detected emitters (`Unknown` → ID progress %, Frequency Band, Bearing, `SEARCH` / `LOCK` / `LAUNCH` threat state, Signal Strength, and Triangulated fix status).

---

## 4. GNSS / GPS Jamming — Modern Land-Attack Denial (Blueprint Locked via `/grill-me`)

### Verified Live Engine & Workshop Audit (`live_AmmunitionParameters.cs`, Workshop `ammunition/`)
- Vanilla *Sea Power* (`live_AmmunitionParameters.cs:56-69`) has no native `GPS` guidance enum (only Radar, IR, Laser, TV, Sonar, Wake, and an `InertialGuidance` flag).
- Installed Workshop mods already ship a broad roster of real GPS-aided standoff munitions (`GBU-31/32/38 JDAM`, `GBU-39 SDB`, `AGM-154 JSOW`, `AGM-158 JASSM`, `SCALP-EG`, `3M-14 Kalibr`), all identifiable cleanly in C# at runtime with zero `.ini` overrides.

### Locked Design
1. **Land Bases & Coastal EW / SAM Sites Only (`~30–60 nmi` L-Band GPS Denial Domes `[Gameplay Estimate]`)**:
   - Strictly restricted to modern **land airbases and coastal SAM / EW sites** (reflecting real-world ground-based GNSS denial networks like *Pole-21* / *Zhitel*), keeping ships and aircraft focused purely on radar & datalink EW.
   - Toggleable **`GNSS Area Jam: ON/OFF`** on eligible modern land sites — draws a dashed ring on `EwMapOverlayManager`, radiates an `L-Band` signature detectable by enemy ESM / ARMs, and affects **both** enemy and friendly pure-GPS munitions passing inside the dome.
2. **Tiered Munition Vulnerability & Honest Dual-Mode Resilience**:
   - **Pure GPS / INS Glide Bombs & Rockets (`JDAM` `GBU-31/32/38`, `SDB I` `GBU-39`, `JSOW`, `GMLRS`)**: Forced onto INS-only drift inside the dome, widening miss radius (**CEP**) significantly (`~30–120 m` `[Gameplay Estimate]`, scaling with time spent jammed).
   - **Dual-Mode Standoff Cruise Missiles (`JASSM`, `SCALP-EG`, `Tomahawk Block IV/V`, `3M-14 Kalibr`, `LRASM`)**: Mild mid-course navigation drift only — their terminal `TERCOM`/`DSMAC`/`IIR` or active radar seekers still acquire and strike normally once reaching the target basket.
   - **Unaffected Systems**: Anti-ship radar/IR missiles, `USG-2 CEC` (C-Band, self-timed), and `Link 16` (NTR clock backup) remain completely unaffected by GPS jamming.

---

## 5. Advanced Off-Board & Towed RF Decoys (Blueprint Locked via `/grill-me`)

### Verified Live Workshop & Engine Audit (Zero `.ini` Overrides / Zero 3D Models Required)
- **Only `ADM-160B MALD` (`usn_adm-160b.ini`) exists right now** across all Vanilla & installed Workshop mods (shipped with a full 3D model and textures in *US Naval Aviation* `3737267013`). There is currently **no `ADM-160C MALD-J`** and **no `ADM-141 TALD`** in Vanilla or installed Workshop packs.
  - Right now, vanilla treats `usn_adm-160b.ini` as an ordinary warhead-less `Missile` (wrong map class for the enemy, never runs its `ECM=LRASM_ECM` as an active stand-in jammer, and flies straight into the ground instead of loitering).
  - Our runtime matcher will recognize `usn_adm-160b` **plus** future-proof patterns (`*mald*`, `*adm-160*`, `*tald*`, `*adm-141*`, `*itald*`) so any future Workshop `MALD-J` / `TALD` works on day 1 with zero `.ini` overrides.
- **`Mk 234 Nulka` (`usn_mk234_nulka.ini`)** already ships in *Euromod* (`3629144864`) and *ExtendedGuidance* (`3784474738`) with a hovering `[AirDecoy]` rocket flight model (`MatchLauncherRCS=True`), plus our Phase 2 `1.25x` RGPO synergy bonus.
- **`AN/ALE-50` / `AN/ALE-55` Towed Aircraft RF Decoys** do not exist in vanilla/Workshop (`DecoySystem` only handles underwater torpedo decoys like `Nixie`).

### Locked 3-Part Decoy Design (Pure C# Runtime Enhancement)
1. **Smart `MALD` / `MALD-J` & `TALD` (Shooter vs. Opponent Behavior)**:
   - **To the Shooter (Friendly Side)**: Acts **100% like a friendly cruise missile** — launched from the aircraft's weapon panel, displays as a friendly `Missile` icon, accepts normal missile waypoints, and enters a tight **loiter orbit** at its final waypoint until fuel expires (`~15–20 min` `[Gameplay Estimate]`) or it is shot down.
   - **To the Opponent (Enemy Radar)**: Overrides enemy radar `TrackComponent` classification (`Kind` + `DetectedSignature` + boosted strike-fighter `RCS`) so enemy radars see it as an **unidentified `Aircraft` bogie** — NOT a tiny missile!
   - **Real Physical Shoot-Down & ROE**: Because it is a real flying object (and each round consumes a real aircraft weapon pylon — finite magazine, zero cheese), enemy SAMs and CAP fighters **genuinely lock onto it and shoot it down immediately** whenever their Standing Orders / ROE allow — soaking up real enemy SAMs and pulling CAP fighters off-axis just like real-world SEAD!
   - **Counterplay & 4-Mod Suite Synergy**: Enemy visual ID (`VisualIdentificationRange`) or **`SP_DynamicIR` IRST** (spotting the mismatch between fighter-sized radar `RCS` and tiny `IRSignature=Meager` micro-turbojet heat) exposes it as a decoy, allowing players/AI to mark remaining decoys or raise DRFM/Decoy Skepticism.
   - **Strictly Historical Variant Split (Zero Fictional Capabilities)**:
     - **`ADM-160B MALD` (`usn_adm-160b.ini`) & `ADM-141 TALD`**: Strictly **Aircraft-Signature Bait Decoys** (no stand-in jamming — true to the real-world `ADM-160B` airframe).
     - **`ADM-160C MALD-J` (Future Workshop Variants matching `*mald-j*` / `*adm-160c*`)**: Activates **Close-In Stand-In Jamming** inside enemy SAM rings (`1/R²` advantage without risking a manned `EA-18G`).
2. **Aircraft Towed RF Decoys (`AN/ALE-50`, `AN/ALE-55` on `F/A-18E/F`, `EA-18G`, `B-1B`, `Typhoon`, late `F-16`)**:
   - **Nixie-Style Deployment & Conditions**: Players stream/cut the towed decoy manually (`Stream Towed Decoy` / `Cut Cable` in `Unit Status → Electronic Warfare`, displaying `Towed Decoys: 3/4 · STREAMED | STOWED`, with finite `2–4` rounds on fighters / `8` on `B-1B` `[Gameplay Estimate]`), plus an optional **Auto-Deploy Condition** (e.g., auto-stream outside EMCON when entering hostile SAM envelope / RWR lock; symmetrical for AI).
   - **Hard Deployment Gates**: Cannot stream while in strict **EMCON**, while **supersonic / afterburner**, or during **takeoff/landing**; pushing supersonic/afterburner while streamed **snaps the cable** and loses that decoy.
   - **Terminal Defense Behavior**: Consumes `1` decoy when it seduces an inbound `ARH` / `SARH` missile to detonate harmlessly behind the jet (`0` damage to aircraft); useless against `IR` missiles (`SP_DynamicIR`) or guns; era-scaled seduction (`~65–80%` vs. older Monopulse/SARH down to `~30–40%` vs. modern `AESA_Imaging` seekers like `AIM-120D` / `PL-15` `[Gameplay Estimate]`).
3. **Deeper Off-Board Active Ship Decoys (`Nulka`, `Siren`, `C-GEM`)**:
   - Detect `IsAirDecoy=True` / `[AirDecoy]` active RF repeaters at runtime so they **retain high seduction effectiveness against pulse-Doppler & modern anti-chaff missile seekers** that filter out stationary chaff clouds (since `Nulka` mimics a moving ship's radar signature & Doppler), stacking cleanly with Phase 2 shipboard RGPO synergy and *ExtendedGuidance*.

---

## 6. Environmental EW — Rain Attenuation, Sea-Skimmer Clutter & Evaporation Ducting (Blueprint Locked via `/grill-me`)

### Verified Live Engine Audit (`live_Environment.cs`, `live_RadarCalculator.cs`)
- `SeaPower.Environment` already exposes live `IsRaining`, `IsFog`, `SeaState` (`0–12`), and `CloudsCoverage`, **but** `RadarCalculator` completely ignores `IsRaining` and only applies a flat `-5% × SeaState` penalty to surface `Vessel` / surfaced `Submarine` hulls (zero sea-clutter on sea-skimming missiles, zero frequency-band differentiation, and fixed `4/3`-Earth horizon).

### Locked 3-Part Environmental EW Design
1. **Frequency-Dependent Rain / Storm Attenuation (ITU-R P.838 Physics `[Gameplay Estimate]`)**:
   - `VHF` / `UHF` / `L-Band` (`SPS-49`, `SPS-40`, `Top Sail`): Practically `0%` loss in heavy rain.
   - `S-Band` (`SPY-1`, `SPY-6`, `Type 346A`): Mild `~5–10%` loss; `C-Band` (`USG-2 CEC`): `~10–15%`.
   - `X-Band` / `Ku-Band` (`SPG-62`, `Top Dome`, active radar missile seekers, fighter radars): Heavy `~18–35%` range drop in storms.
   - **2-Way Radar vs. 1-Way Jammer Synergy**: Because radar echoes travel twice through rain (`2×` path) while standoff jamming travels once (`1×` path), heavy rain naturally gives `X/Ku-Band` jammers a measurable burn-through advantage against `X/Ku-Band` FCRs & seekers, while `L/S-Band` search radars cut straight through the storm!
2. **Era-Separated Sea-State Clutter vs. Low Sea-Skimmers (`< ~100 ft`)**:
   - Without double-counting vanilla's surface-hull `-5% × SeaState` rule, add sea-wave clutter specifically against **low sea-skimming missiles/aircraft (`< ~100 ft`)** in `Sea State 4+`: Cold War non-Doppler mechanical dishes suffer major detection loss (`~25–45%` `[Gameplay Estimate]`), while modern Pulse-Doppler / `PESA` / `AESA` radars filter wave clutter cleanly (`~5–15%`).
3. **Optional Calm-Sea Evaporation Ducting (Toggleable)**:
   - In calm seas (`Sea State 0–2`, breaking up completely in `Sea State 4+`), surface-trapped evaporation ducting stretches low-altitude `S/C/X-Band` surface radar & ESM horizons by **`~20–35%`** (`[Gameplay Estimate]`), enabling over-the-horizon surface detections — and extending enemy ESM reach against emitting ships symmetrically!
4. **Visual & UI Integration (Zero Invisible Math)**:
   - Compact 1-line **Environmental EW** badge in `Unit Status → Electronic Warfare` (e.g., `Rain: X/Ku -25% · Sea State 5: Skimmer Clutter · Duct: OFF`).
   - Automatically reflected live in `EwMapOverlayManager` radar rings and the **`3D Profile`** window (`Window 8945`) horizon/coverage curve so players see storm shrinkage and ducting stretch visually!

---

## 7. Chaff Corridors / Air-Dropped Radar Curtains (Blueprint Locked via `/grill-me`)

### Verified Engine Gap (`live_ChaffCloud.cs`, `live_SearchRadar.cs`)
- Vanilla `ChaffCloud` only interacts with terminal missile seekers (`SeekerBase.CheckCountermeasureLock`) — **`SearchRadar` and `RadarCalculator` completely ignore chaff clouds**.

### Locked Design
- **Any Chaff-Equipped Aircraft Can Lay Corridors (Natural Magazine Trade-Off)**:
  - Any aircraft carrying chaff gets a 1-click **`Lay Chaff Corridor`** toggle in `Unit Status → Electronic Warfare` (symmetrical for AI), consuming its own defensive chaff rounds (`~1` burst per `0.5–1 nm` `[Gameplay Estimate]`) to seed a persistent, wind-drifting, slowly sinking radar curtain lasting **`~8–15 minutes`** (`[Gameplay Estimate]`).
  - Heavy bombers / EW planes (`Tu-16P`, `Tu-22M`, `B-52`, `EA-6B`) with large chaff supplies can lay wide `10–15 nm` strike curtains; tactical fighters (`F-14`, `Su-27`, `F/A-18`) can trade away their own missile-defense chaff for a short `2–3 nm` emergency screen.
- **100% Passive Screening**: Radiates **zero ESM signal** and **zero Home-on-Jam / ARM beacon** — aircraft can stay in strict EMCON while laying a chaff corridor.
- **Authentic Era + Doppler Physics (Blinds BOTH Sides!)**:
  - **Cold War Non-Doppler Mechanical Radars (`SPS-40`, `Top Sail`, `Spoon Rest`)**: Heavily blinded inside and behind the chaff curtain (`~65–80%` range loss `[Gameplay Estimate]`).
  - **Modern Pulse-Doppler / `PESA` / `AESA` Radars (`SPY-1`, `SPY-6`, `Type 346A`, fighter AESA)**: Doppler/MTI filters reject slow wind-drifting chaff against fast straight-in jets/missiles — **EXCEPT** when a target **notches** (flies perpendicular at near-zero radial speed inside the cloud) or moves slowly (helicopters / surface ships overlapping wind-drift velocity).
  - **Symmetrical Physical Wall**: Chaff corridors block **both** enemy **and** friendly radars trying to look through the metallic curtain, rendered on `EwMapOverlayManager` as a translucent silver-grey drifting band that fades over time.

---

## 8. Anti-Jamming Communication & Airborne Datalink Relay (Blueprint Locked via `/grill-me`)

### Verified `CecMod` Synergy (`CecMod/CecCapability.cs:446-478`)
- `CecMod` already checks `TaskforceHasActiveGateway` for cross-standard translation and horizon reach, **but** Phase 4's `EwDatalinkManager.IsPeerDatalinkJammed` only evaluates the **direct straight line** between two units.

### Locked Design
- **Automatic Off-Axis Anti-Jamming Relay (Respects EMCON)**:
  - Any eligible airborne relay (`E-2C/D`, `A-50`, `KJ-500`, `P-8`, `P-3`, `SH-60`, `Ka-27`, `EQ-4B BACN`, `CecMod` gateway `F-35`) or off-axis networked ship **automatically** relays jammed peer datalinks — and jammed mid-course missile uplinks — whenever it is **not in strict EMCON** and has two clean, unjammed radio hops (`A ↔ Relay` AND `Relay ↔ B`).
  - Includes an optional **`Comms Relay: ON/OFF`** switch in `Unit Status → Electronic Warfare` if a player wants a specific aircraft to remain radio-quiet.
- **1-Hop Cap, ESM Risk & Counterplay**:
  - **1-Hop Limit (`A ↔ Relay ↔ B`)**: Prevents infinite multi-ship daisy-chaining across the map.
  - **Modest Relay ESM Signature**: Actively relaying jammed traffic emits a datalink radio signature detectable by modern enemy ELINT (`ALQ-218`, `SLQ-32(V)6+`) even if the relay's main search radar is OFF — making relay planes huntable!
  - **Attacker Counterplay**: Enemies can collapse a relayed network by shooting down the relay node or splitting a 2nd jammer / `MultiBeamAESA` beam onto the relay to break either hop.
- **UI & Map Feedback**: Displays **`Relayed via [Unit] (Anti-Jam)`** inside `Unit Status → Electronic Warfare`'s `Datalink / CEC` hover tooltip and draws dashed relay-hop lines on `EwMapOverlayManager` whenever a link is actively bypassing a jammer.

---

## 9. Submarine EW — Periscope-Depth ESM Masts & RF Decoy Buoys (Blueprint Locked via `/grill-me`)

### Verified Live Engine Audit (`live_Submarine.cs`, `live_SensorSystemESM.cs`)
- Submarines already track 4 physical masts (`_isPeriscopeMastOut`, `_isRadarMastOut`, `_isESMMastOut`, `_isSnorkelMastOut`) with wake foam trails and auto-retraction when diving below periscope depth (`retractMasts()`), **but** lack LPI ASW periscope-radar vs. ESM era differentiation, sea-state mast clutter shielding, mast-exposure warnings, and expendable RF decoy buoys.
- *Explicitly Scrapped (God's-Eye Admiral Symmetry Rule)*: Submerged submarine datalink blackouts / VLF delayed tracks / Comms Buoys were intentionally dropped because a human RTS commander always retains God's-Eye knowledge across surface, air, and subsurface units — restricting AI subs while humans still know the map violates 100% Player-vs-AI symmetry.

### Locked Design (100% Symmetrical Player & AI)
1. **Periscope-Depth ESM vs. ASW Periscope-Hunting Radars**:
   - Integrates directly with Section 3's **ESM Era Matrix**: Cold War analog sub ESM (`Stop Light`, `WLR-8`) struggles to detect modern `P-8A` (`AN/APY-10`) / `MH-60R` (`AN/APS-153`) LPI periscope-detection sweeps before counter-detection, while modern `AN/BLQ-10` spots LPI sweeps cleanly.
2. **Sea-State Mast Shielding**:
   - High sea state (`Sea State 4+`) heavily clutters tiny periscope/ESM masts (`~40–60%` shorter ASW radar detection `[Gameplay Estimate]`), whereas glassy calm water (`Sea State 0–2`) exposes raised masts much farther out.
3. **Live `MAST EXPOSED` Risk Readout + Crew-Delayed Auto-Retract**:
   - Displays live Mast Exposure, Sea-State clutter shielding, and incoming ASW radar sweep risk in `Unit Status → Electronic Warfare`, plus an optional **`Auto-Retract Mast on ASW Radar`** toggle (symmetrical for AI with realistic `~3–6s` human crew delay `[Gameplay Estimate]`).
4. **Expendable Submarine RF Decoy Buoys (Modern / SSGN Subs)**:
   - **Expendable RF Decoy Buoy (`1–2` rounds `[Gameplay Estimate]`)**: Floats to the surface behind the sub and emulates a periscope/mast radar signature to bait enemy `P-3`/`P-8`/`SH-60` ASW assets into wasting sonobuoys and time away from the real submarine.

---

## 10. Partial Topside EW & Sensor Battle Damage — Extreme Realism (Blueprint Locked via `/grill-me`)

### Verified Live Engine Audit (`live_BaseSystem.cs`, `live_SensorSystem.cs`)
- Every radar, jammer, and ESM receiver in *Sea Power* already inherits `BaseSystem`, tracking continuous `0%–100%` `CurrentIntegrityPercent`, `CurrentDamageType` (`Light` / `Medium` / `Heavy`), compartment fires (`_currentFire`), and vanilla Damage Control repair loops — **but** vanilla ignores all partial damage until `Inoperable.Value == true` (`0%`).

### Locked Design
1. **Continuous Integrity Degradation (`[Gameplay Estimate]`)**:
   - **Light Damage (`65% – 90%`)**: Mild drop (`~85–90%` radar/jammer power, slight ECCM/sidelobe degradation, `+25%` Surge heat rate from impaired cooling).
   - **Moderate Damage (`35% – 64%`)**: Significant drop (`~60–75%` power), **`Burn-Through` & `Jammer Surge` LOCKED OUT** (cooling/power bus hit), `MultiBeamAESA` drops from `3` beams to `1–2` beams, DECM channel cap trims down, and ESM bearing errors widen.
   - **Heavy Damage (`1% – 34%`)**: Limp-home degraded operation (`~35–50%` power, degraded ECCM/DECM/ESM) until Damage Control restores integrity.
2. **Directional 4-Face Phased-Array Blind Quadrants (`SPY-1`, `SPY-6`, `Type 346A`)**:
   - Directional hits to a 4-face phased-array warship (`< 70%` integrity) knock out the specific impacted `90°` face (Bow / Stern / Port / Starboard), carving a real **blind quadrant** out of the radar and forcing the commander to **turn the damaged ship** to bring healthy faces onto the threat.
3. **Temporary Topside Blast Shock & Compartment Fire Penalties**:
   - Heavy topside explosions briefly shock/blank nearby delicate ESM & radar electronics for **`~5–10s`** (`[Gameplay Estimate]`).
   - Active fires in a sensor's compartment (`BaseSystem._currentFire`) add extra Surge heat buildup and radar noise until Damage Control extinguishes the fire.
4. **Clear UI Readouts, Map Carving & Natural DC Recovery**:
   - Displays exact damage status directly on sensor chips & EW headers (e.g., `SPY-6 52% [STBD FACE OUT · NO BURN]`, `SLQ-32 45% [FIRE · 1/3 BEAMS]`).
   - Carves dead `90°` phased-array quadrants directly out of `EwMapOverlayManager` radar rings so blind sectors are immediately visible.
   - Vanilla Damage Control repairs naturally restore power, cooling, and knocked-out faces as integrity climbs back up (zero permanent soft-locks unless vanilla marks the system `Destroyed` / `Unrepairable`).

---

> **Out of Scope for `SP_DynamicEW` (Companion Mod Ownership)**: **EO/IR DIRCM** (helicopter/transport laser IR countermeasures) belongs strictly in **`SP_DynamicIR`** (`DynamicIrMod.dll`, tracked in [IR_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicIR/IR_DISCOVERY_AND_ANALYSIS.md) Section `6.1`), **Satellite Overhead Passes & Strategic OTH Radar** belong in Theater / Dynamic Campaign mods, and **Fighter BVR / Notching Air-Combat AI Tactics** + **Cyber-RF Network Injection** remain out of scope so `SP_DynamicEW` stays 100% focused on tactical RF / Radar / Radio Electronic Warfare.
