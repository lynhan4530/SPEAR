# Planar Array Scan Loss, Scan Cadence & Cone of Silence

## Why This Exists

In vanilla *Sea Power*, every radar radiates evenly across its entire horizontal arc, updates on a one-size-fits-all search cadence, and can detect aircraft flying directly straight overhead at 90° elevation:

- A fighter's flat nose-mounted PESA or AESA radar has the exact same detection range at 55° off its nose as straight dead-ahead — ignoring the physics of electronically steering a beam off a flat panel.
- A 4-face Aegis warship (`AN/SPY-1`) has no range dip along its 45° inter-face seams, and side-looking AWACS platforms (`Erieye`, `E-7 Wedgetail`) radiate uniformly instead of peaking broadside and thinning near nose and tail.
- Electronic phased arrays wait for two slow mechanical-style sweeps to confirm a track, while mechanically rotating radars can feel disconnected from their real-world rotation rate.
- Every ship radar sees straight up through its own masthead, and rotodome AWACS aircraft like the `E-2C Hawkeye` and `E-3 Sentry` spot ships and jets directly underneath their own belly at 85° depression.

SPEAR models all three physical antenna behaviors directly from each platform's real-world array geometry and scan architecture.

<!-- Future screenshot: SPEAR Radar Diagnostics showing AN/SPY-1A (4-Face, 2.0s/1h) alongside AN/SPS-49 (Dish, 5.0s/2h) and a high-altitude aircraft entering a 2D radar's [ZENITH] cone of silence -->

---

## How Antenna Geometry & Scanning Work

### 1. Fixed Planar Array Off-Boresight Scan Loss

A mechanically rotating dish physically turns to face every target straight on, so it never suffers electronic off-boresight aperture shrinkage. A **fixed flat-panel phased array** (`PESA` or `AESA`), however, steers its beam electronically across a flat plate. As the beam steers away from the panel's perpendicular normal (boresight), the effective aperture shrinks with the cosine of the scan angle — cutting real-world two-way detection range near the edges of each face and going hard-blind past its physical steering limit (~60° off-normal).

SPEAR models nine distinct real-world array topologies across Vanilla and Workshop units:

| Array Topology | Real-World Examples | Coverage & Scan-Loss Behavior |
| --- | --- | --- |
| **Mechanically Rotating Dish** | `AN/SPS-49`, `AN/SPS-55`, `AN/APG-63`, `Top Steer` | Dish turns directly toward the target — **0% electronic scan loss** across azimuth. |
| **Rotating Phased Array** | `SAMPSON`, `S1850M`, `AN/APY-1/2` (E-3), `AN/SPY-3` rotators, `SMART-L` | Array spins continuously in azimuth, so horizontal scan loss is **0%**; vertical electronic steering still applies. |
| **Single Fixed Nose / Mast Face** | `F-22 (AN/APG-77)`, `F-35 (AN/APG-81)`, `F/A-18E (AN/APG-79)`, `Su-35 (Irbis-E)`, `MiG-31 (Zaslon)`, `S-300 (30N6)` | Full range straight ahead; smooth range dropoff as targets crank off-nose (down to ~64% range near ±60°); **hard blind** beyond ±60° (except mechanically repositionable swashplate arrays like `Gripen E`, `Typhoon Captor-E`, and `Su-35`, which steer past ±60° up to ~95–100°). |
| **Four-Face Fixed (45° Offset)** | `Ticonderoga` / `Arleigh Burke` (`AN/SPY-1`), `Type 052D/055`, `FREMM`, `Atago`, `Hobart` | Four octagonal/square panels aimed at ±45° and ±135° (canted upward ~15°). Peak range sits along the **45° diagonals**; dead-ahead, dead-astern, and dead-abeam sit on the 45° inter-face seams with a realistic ~16% range dip (**~84%** of peak range). |
| **Four-Face Fixed (0°/90° Cardinal)** | `USS Enterprise` (`AN/SPS-32/33`), `USS Long Beach` | Panels aligned straight forward, aft, port, and starboard — peaking along the cardinal headings and dipping along the 45° diagonals. |
| **Three-Face Fixed** | `Type 26` / `Hunter` (`CEAFAR` 3-face), `FREMM-IT` (`Kronos` 3-face) | Three faces spaced every 120°; wider per-face sector causes deeper ~30% range dips along the 60° seams. |
| **Six-Face Fixed** | `CEAFAR` 6-face (`ANZAC` upgrades) | Six faces every 60°; tightest overlap with minimal seam dip (~94% minimum). |
| **Side-Looking Dual Beam** | `Saab Erieye`, `GlobalEye`, `KJ-200` | Dorsal balance-beam arrays pointing port and starboard (±90°). Peak range is **broadside**; nose and tail sectors beyond ±60° off-beam are **hard blind** (`±30°` nose/tail keyhole). |
| **Side-Looking + End-Fire (MESA)** | `E-7 Wedgetail`, `KJ-500` | Side arrays cover broadside with full range, while an integrated top-hat end-fire array fills in nose and tail coverage at reduced range (~70%) — eliminating the hard blind keyhole. |

> [!NOTE]
> Land-based SAM radars on rotatable turntables (such as trailer-mounted `S-300` / `Patriot` units modeled with 360° coverage in *Sea Power*) automatically rotate to face their target without false fixed-panel blind arcs, while fixed 120° sector batteries preserve true off-boresight scan loss.

### 2. Physical Scan Speeds & 1-Sweep Electronic Confirmation

In vanilla *Sea Power*, search radars require **two consecutive sweeps** to paint and confirm a new contact — which is right for a traditional rotating dish, where an operator or processor wants two consecutive blips to reject random noise, but artificially sluggish for a modern electronically steered phased array.

SPEAR separates **how fast a radar scans** from **how many sweeps it needs to confirm**:

- **Realistic Sweep Cadences:**
  - **Fixed Multi-Face PESA / AESA (`AN/SPY-1`, `Type 346A`, `APAR`):** Rapid electronic horizon/volume revisit (~2.0 s) — far faster than a rotating mast dish.
  - **High-Speed Surface & Horizon Search (`AN/SPQ-9`, CIWS search):** Fast mechanical rotation (~0.7–1.5 s) tuned to catch pop-up sea-skimmers.
  - **Traditional 2D/3D Rotating Air Search (`AN/SPS-49`, `AN/SPS-48`, `Top Pair`):** Deliberate heavy-antenna rotation (~4.0–10.0 s depending on antenna size and frequency band).
  - **Rotodome AWACS (`E-2C`, `E-3`):** Classic 10-second full rotation (6 RPM).
- **1-Sweep Electronic Confirmation (`1h` vs. `2h`):**
  - **PESA and AESA search radars** can electronically dwell back onto a fresh return within milliseconds to verify it — so they confirm new tracks on the **first paint (`1h`)** instead of waiting an extra full sweep cycle.
  - **Mechanically rotating 2D and 3D dishes** must wait for the antenna to come back around, so they preserve authentic **two-sweep confirmation (`2h`)**.
  - **Clean Radar Silence (EMCON):** Turning a radar **OFF** immediately clears its previous-sweep paint memory, so flickering a dish radar off and back on never lets you cheese a 1-sweep confirmation.

### 3. Elevation Envelope & Cone of Silence

Real radars cannot paint targets sitting directly above their mast — or directly underneath an AWACS radome — because their antenna beams only reach a finite elevation angle:

| Radar Type | Roll-Off Begins | Hard Blind Above | Why |
| --- | --- | --- | --- |
| **2D Mechanical Search** (`AN/SPS-49`, `AN/SPS-55`) | 40° | **55°** | Fan beam aimed at the horizon; steep overhead aircraft fly cleanly inside the cone of silence. |
| **3D Mechanical Search** (`AN/SPS-48`, `Top Steer`, CIWS radars) | 55° | **70°** *(85° for dedicated CIWS)* | Higher elevation scan stack reaches steep diving threats, leaving a smaller overhead cone. |
| **Rotating Phased Array** (`SAMPSON`, `SMART-L`) | 63° | **78°** | Electronic elevation steering reaches higher than mechanical 3D dishes. |
| **Fixed Canted Multi-Face PESA / AESA** (`AN/SPY-1`, `Type 346A`) | 65° | **80°** *(83° on BMD-capable faces)* | Upward-canted faces shrink the overhead cone dramatically, though a narrow dead-overhead keyhole remains. |
| **Independent Fire-Control Trackers** (`AN/SPG-51`, `AN/SPG-62`, CIWS trackers) | 70° | **85°** | Gimbaled dishes pitch nearly vertical to track steep diving missiles and high-altitude bombers. |
| **AWACS Rotodomes & Side-Lookers** (`E-2C`, `E-3`, `E-7`, `A-50`) | ±20° | **±30°** *(both above AND below)* | Airborne early warning beams are tightly focused near the horizon. Any aircraft **directly above** or any ship/aircraft **directly underneath** the AWACS within its steep ±30° cone sits inside its blind zone. |

Between the roll-off angle and the hard cutoff, detection range tapers smoothly toward zero; past the hard cutoff, the radar goes completely blind (`[ZENITH]`) and cannot hold or acquire tracks inside that cone.

---

## Tactical Impact

- **Crank fighters into an enemy fighter's array edge:** In a BVR duel against a fixed-panel AESA or PESA fighter (`F-22`, `F-35`, `Su-35`), forcing the enemy to track you 50°–60° off their nose costs them ~25–35% of their detection range — and pushing past 60° drops you completely out of a fixed face's view.
- **Position side-looking AWACS broadside to the threat:** Keep `Erieye` and `KJ-200` orbits running **parallel** to the threat axis so their strong broadside beams look straight into the fight, never pointing their nose or tail blind keyholes at incoming raids.
- **Don't fly AWACS straight over the enemy:** Orbiting an `E-2C` or `E-3` right on top of a surface group or fighter cap puts those contacts straight inside the rotodome's ±30° underbelly cone of silence — stand off at range so the radar looks gently down along the horizon.
- **Layer 2D search with 3D / FCR coverage:** High-altitude reconnaissance aircraft or steep diving missiles can slip into a 2D ship radar's 55° zenith cone. Pair long-range 2D searchers (`AN/SPS-49`) with 3D/phased-array radars (`AN/SPY-1`, `AN/SPS-48`) and high-elevation CIWS/FCR trackers (`+85°`) to close overhead gaps.
- **Aegis ships react first:** Fixed 4-face phased arrays (`2.0s / 1h`) acquire pop-up sea-skimmers dramatically faster than older rotating 2D dishes (`5.0s / 2h`), giving modern escorts precious extra seconds of engagement window.

---

## In-Game Controls & What You'll See

- **Diagnostics Overlay (`Ctrl+Shift+F6`):**
  - Header counters track live **Scan Loss** and **Zenith Blind** events.
  - Selected Unit table displays each radar's **Topology** (`4-Face`, `Dish`, `Rot-PA`, `1-Face`, `DualSide`, `Endfire`, `Swash`), **Sweep & Confirmation Cadence** (`2.0s/1h` vs. `5.0s/2h`, or `FCR`), frequency band, notch gate, and coast timer.
  - Contact evaluation table shows the live **`Scan`** multiplier (or `BLIND`), true elevation angle **`El°`**, and tags:
    - **`[SCAN]`** — Target is experiencing fixed-panel off-boresight aperture scan loss.
    - **`[BLIND]`** — Target is outside a fixed planar array's physical steering limit (e.g., behind a nose array or inside a side-looking AWACS nose/tail keyhole).
    - **`[ZENITH]`** — Target sits inside the radar's overhead (or AWACS underbelly) elevation cone of silence.
- **Mod Settings (`F10 → SPEAR → Radar`):** Toggle **Array Scan Loss**, **Antenna Scan Cadence**, and **Elevation Envelope** independently at any time.

---

[← Back to SPEAR Radar Guide](../radar.md) · [← Previous: Propagation, Clutter, Weather & FCR Memory](propagation-and-weather.md) · [Technical Reference (Phase 2 Spec)](../../internal/Radar/PHASE_2_ANTENNA_AND_SCAN.md)
