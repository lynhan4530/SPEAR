# Track Uncertainty, 2D/3D Altitude & Live Sensor Info

> **Status:** Active (Stage 2 `SPEAR.Radar` Phase 3)

## Why This Exists

In vanilla *Sea Power*, every undamaged radar behaves like an omniscient laser tracker regardless of its era, frequency band, or antenna design:

- A 1960s long-range 2D VHF air-search dish (`AN/SPS-40`, `P-14 Tall King`) detecting a fighter at 150 nautical miles gives you the exact meter-by-meter position and exact altitude down to the foot — indistinguishable from a modern Aegis phased array or an X-band fire-control radar locked on at 15 nautical miles.
- Electronic noise jamming either hides a target completely or leaves you with a razor-sharp pinpoint track right up to the edge of burn-through.
- In-mission, opening a ship or aircraft’s **Sensor Info** window shows only a handful of basic numbers, and its detection-range graph still assumes a flat sea-state penalty — ignoring weather attenuation, look-down clutter, multipath fading, and overhead cones of silence.

SPEAR brings authentic radar track precision, 2D-vs-3D altitude fog-of-war, and a live SPEAR-accurate **Sensor Info** window straight into *Sea Power*’s native interface — with zero `.ini` file changes.

<!-- Future screenshot: Tactical map showing a wide yellow uncertainty ring on a 140 nmi 2D SPS-49 contact that collapses into a crisp pin as soon as a 3D MFR / FCR locks on -->

---

## How Radar Track Accuracy & Live Sensor Info Work

### 1. Real Bearing & Range Uncertainty (The Yellow Ring)

Every real radar has a finite beamwidth and pulse resolution. At long range, a wide radar beam spans several miles side-to-side — meaning the radar knows *which direction* and *roughly how far away* an echo came from, not the exact square meter.

SPEAR calculates each radar track’s live bearing and range uncertainty directly from three physical factors:

1. **Antenna Beamwidth & Range Resolution:** Wide-beam VHF/UHF/L-band search dishes have much broader cross-range spread than narrow-beam X-band fire-control radars or digital phased arrays. On fixed flat-panel arrays, steering the beam far off-boresight also broadens the beam slightly.
2. **Live Signal Strength (RCS, Range & Clutter):** Weak echoes near the edge of detection — such as low-RCS stealth aircraft or low-flying targets sitting in clutter — produce noticeably wider uncertainty rings than loud, close-in targets.
3. **Active EW Noise Jamming:** When an enemy escort jammer or self-screening jammer degrades your radar without blinding it outright, the reduced signal-to-noise ratio visibly balloons the contact’s yellow ring until your radar burns through.

| Radar Type | Typical Long-Range Track | Behavior on Engagement |
| --- | --- | --- |
| **2D Mechanical Search** (`AN/SPS-49`, `AN/SPS-40`, `P-14`) | Wide oval yellow ring (`1–3+ nmi` across at long range) | Gradually tightens as the target closes and sweeps accumulate. |
| **3D Mechanical Search** (`AN/SPS-48`, `Top Plate`) | Moderate yellow ring (`~0.5–1 nmi` at 100 nmi) | Tighter bearing and range fix plus live altitude. |
| **PESA / AESA MFR** (`AN/SPY-1`, `APAR`, `Type 346A`, `AN/APG-81`) | Compact, sharp ring at long range; near-pin at medium range | High precision across both position and elevation. |
| **Fire-Control Radar — Active Lock** (`AN/SPG-62`, `Mk 92`, `Front Dome`) | **Crisp pin (yellow ring collapses/disappears)** | Narrow monopulse tracking beam locks the target tight for engagement. |
| **Fire-Control Radar — Coasting** *(1.5–3.5 s memory)* | **Growing yellow ring** | While briefly coasting through notch or clutter, the ring opens up so you can feel the lock slipping before it drops. |

### 2. True 2D Altitude Blindness vs. 3D Precision

Real 2D air-search radars sweep a tall vertical fan beam across the horizon. They measure **bearing and range**, not height — an operator watching an `AN/SPS-49` scope knows a bandit is 120 miles north-east, not whether it is cruising at 35,000 ft or skimming at 500 ft.

- **2D-Only Contacts Hide Altitude:** When an enemy aircraft or missile is detected *only* by 2D search radars, its altitude readout stays hidden on both the bottom contact panel and the tactical map label instead of leaking the exact altitude or printing `Alt: 0 ft`.
- **Automatic Upgrade to 3D:** The instant any **3D radar**, **height-finder**, **fire-control radar**, **AWACS**, **visual/IRST sensor**, or **CEC-netted consort with a 3D radar** paints that target, altitude appears automatically.
- **Best Sensor Wins:** If multiple sensors track the same bandit, your tactical picture automatically displays the sharpest altitude source (FCR → AESA/PESA 3D → Mechanical 3D), with realistic long-range elevation error that tightens as the target closes.

### 3. Seamless Cross-Pillar Teamwork

Because SPEAR runs as one unified realism engine, track accuracy connects naturally across your fleet:

- **CEC & Datalink Fusion:** A frigate equipped only with a 2D `SPS-49` that is netted to an Aegis cruiser (`SPY-1`) or an `E-2D` Hawkeye automatically inherits the tighter 3D position ring and exact altitude through the shared tactical picture.
- **Active Missile Datalink Uplinks (`[DL CUE]`):** Modern active-radar missiles receiving post-pitbull datalink updates from a guiding platform now inherit that guiding radar’s *live* track accuracy — an unjammed AESA or FCR feeds a tight search basket, whereas a wide-beam or heavily jammed radar hands the missile a noticeably wider search box.
- **Fire-Safe Engagements:** Realistic radar uncertainty never artificially freezes your ships or AI from firing missiles when they hold a valid radar track — it simply rewards tighter sensors, FCR illumination, and CEC networking with cleaner tracks and sharper missile uplinks.

### 4. Upgraded Live **Sensor Info** Window

Selecting any ship, submarine, aircraft, or SAM site in-mission and opening Sea Power’s native **Sensor Info** window now gives you the full SPEAR radar picture without ever needing a debug overlay:

- **Tactical Radar Spec Block:** Right below vanilla’s frequency and range lines, each radar displays its SPEAR **Antenna & Signal Class** (e.g., `PESA · Modern Digital PD`), **Array Layout** (`4-Face Fixed`), **Scan & Confirmation Cadence** (`2.0 s · 1-sweep confirm`) or **FCR Coast Memory**, **Max Elevation / Blind Cone**, and **Capabilities** (`3D Altitude` vs. `2D Only`, `Look-Down`, `Maritime Periscope`, `AWACS`).
- **Real SPEAR Detection-Range Graph:** The window’s built-in **Signal Excess (dB) vs. Range** curve now runs SPEAR’s actual physics for the mission’s live weather and sea state. Slide the target altitude up to 35,000 ft and you can literally see the radar’s **overhead cone of silence** drop below 0 dB at close range; slide it down to 50 ft in rough seas and watch real multipath and sea-clutter losses reshape the curve; test an X-band radar in heavy rain and watch the weather attenuation bite in real time.

<!-- Future screenshot: Live Sensor Info window showing AN/SPS-49 SPEAR spec block alongside the live range graph displaying the 0–4 nmi overhead zenith blind zone at 35,000 ft -->

> [!NOTE]
> Full encyclopedia stat cards inside Sea Power’s **Unit Reference** tab (covering Radars, CEC datalinks, RCS stealth, IR/DIRCM, EW jammers/ESM, and Missile Seekers all in one unified layout) are planned for **Stage 4 of SPEAR**.

---

## Tactical Impact

- **Give 3D Radars and Height-Finders Their Real Job:** Running only a 2D long-range dish keeps your ESM signature simpler, but leaves you blind to enemy altitude until you light up a 3D radar, bring an AWACS on station, or pull data from a netted 3D consort.
- **Read the Yellow Ring Like a Real CIC Officer:** A sudden ballooning of an enemy contact’s yellow ring is an immediate visual cue that you are eating noise jamming or that your FCR has slipped into coast memory — even before you open the EW panel.
- **Use the Live Sensor Info Graph to Plan Attacks & Defenses:** Before sending strikers down to sea-skimming height or climbing above an enemy SAM battery’s zenith cone, open **Sensor Info** on your own comparable radar to visualize exact look-down, weather, sea-state, and overhead blind zones for the current mission conditions.

---

## In-Game Controls & What You’ll See

| Control / Panel | What It Shows |
| --- | --- |
| **Tactical Map Contact Ring** | Native yellow uncertainty ellipse sized by live radar beamwidth, range, RCS/SNR, and EW jamming — collapsing to a crisp pin under active FCR lock and expanding during FCR coasting. |
| **Enemy Contact Panel** | Altitude stays hidden on 2D-only air tracks and appears automatically once a 3D radar, FCR, visual/IRST, or CEC-netted 3D sensor acquires the target. |
| **Live Sensor Info Window** | Native in-mission radar tab now shows SPEAR’s radar class, array layout, scan cadence, elevation ceiling, traits, and a live SPEAR physics detection-range graph. |
| **`F10 → SPEAR → Radar`** | Independent live toggles for **Track Uncertainty**, **2D Altitude Masking**, **Sensor Info Specs**, and **Sensor Info Range Graph** (all ON by default). |
| **`Ctrl+Shift+F6`** | **SPEAR Radar Diagnostics** adds live angular/range uncertainty readouts and `2D`/`3D` altitude indicators for troubleshooting and mod tuning. |

---

## Technical Reference

For exact tracking covariance math, native fusion thresholds, cross-pillar contracts, config keys, and test cases, see [SPEAR.Radar Phase 3 Engineering Spec](../../internal/Radar/PHASE_3_TRACKING_AND_UI.md).

[← Back to SPEAR Radar Guide](../radar.md) · [All SPEAR Documentation](../../README.md)
