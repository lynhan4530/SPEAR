# SPEAR — Sea Power: Enhanced All-Domain Realism

> **Project Status:** Stage 1 verified; Stage 2 `SPEAR.Seeker` Phases 1–5 & `SPEAR.Radar` Phases 1–4 merged; Stage 3 `SPEAR.EW` RWR/MAWS warning overhaul & `SPEAR.CIC` merged; `SPEAR.EW` DCM compatibility guard merged<br>
> **Architecture:** Unified All-In-One Realism Engine (`SPEAR.Core` + 13 Integrated Domain Subsystems in one `SPEAR.Game.dll`)  
> **Target Game:** *Sea Power: Naval Combat in the Missile Age* (Unity 2022.3 Mono, `.NET Standard 2.1`, BepInEx 5.4.21, Harmony 2.2, Keel)  
> **Design Philosophy:** Zero `.ini` overrides · Real-world physics & doctrine first · Zero-GC hot loops · Single unified realism pipeline

---

[Browse documentation by mod](../../README.md)

## 1. Vision — Why SPEAR Exists

Modern naval warfare in *Sea Power* spans radar signatures, thermal stealth, electronic warfare, networked datalinks, realistic radar clutter, missile seeker physics, close-in gun defense, CIC crew workload, and underwater acoustic/ASW combat.

Running separate overlapping mods (or monolithic overhauls like *ExtendedGuidance*) creates three problems:
1. **Cross-Mod Friction & Duplicate Work:** Multiple mods hook the exact same radar and missile loops, rely on reflection bridges to talk to each other, and recalculate the same geometry and sea-state math repeatedly every frame.
2. **Broken Workshop Compatibility:** Manual override lists fail silently whenever a new Workshop unit drops (for example, unlisted modern AESA missiles like the PL-16 falling back to slow Cold War mechanical dishes and endlessly "reacquiring" against non-ECM fighters).
3. **Forced All-or-Nothing Bundling:** Players cannot disable heavy or unwanted systems (like forced OODA menu overrides or CIWS rewrites) without losing radar and seeker realism.

**SPEAR** solves this using a **unified all-in-one engine architecture**:
- **One Shared Core** computes environment, geometry, and unit/sensor classification once per tick.
- **One Unified Pipeline** runs RCS → Radar Environment → EW Jamming → Seeker Guidance in a single clean, zero-allocation pass.
- **13 Integrated Domain Subsystems** compiled into one `SPEAR.Game.dll`, communicating directly in C# with zero reflection bridges, zero duplicated math, and zero redundant fallback paths for disabled subsystems.

---

## 2. Core Engineering & Realism Standards

1. **Real-World Physics & Military Doctrine First**  
   Every sensor, seeker, jammer, datalink, and weapon behavior must be grounded in verified open-source physics and real-world doctrine — no arbitrary arcade multipliers. Where classified real-world figures are unavailable, gameplay estimates are clearly documented in design notes (never fabricated as real-world specs).
2. **Zero `.ini` File Overrides (Automatic Vanilla + Workshop Support)**  
   SPEAR never edits base game or Workshop `.ini` files. A shared **Auto-Classifier** reads each unit's, radar's, and missile's actual parameters and era cues at runtime, with optional fine-tuning tables — so new Workshop packs work cleanly out of the box.
3. **Performance & Zero-GC Hot Loops**  
   - Zero heap allocations (no LINQ, closures, `new` objects, or per-frame raycasts) inside hot radar/seeker/weapon update loops.
   - Shared per-tick caches eliminate duplicate math across pillars.
   - Clean main-thread execution without unstable worker-thread synchronization bottlenecks.
4. **Safe Standalone Coexistence & No New ExtendedGuidance Support**  
   During the transition from standalone mods (`CecMod`, `SP_DynamicRCS`, `SP_DynamicIR`, `SP_DynamicEW`), SPEAR automatically detects if a standalone pillar is already loaded and prevents double-patching. Existing Stage 1 *ExtendedGuidance* bridges already built into those four pillars stay in place as-is, but **SPEAR does not support cross-mod compatibility with *ExtendedGuidance* for any new implementations going forward** (new Stage 1 features, Stage 2 `Radar`/`Seeker`, or Stage 3 `Guns`/`CIC`).
5. **Clean In-Game UI & Unified Settings**  
   One unified **SPEAR Settings & F10 Hub** controls per-pillar ON/OFF toggles, realism presets, and live diagnostics, while player-facing tactical controls integrate cleanly into Sea Power's native UI.

---

## 3. Suite Architecture: `SPEAR Core` + 13 Modular Pillars

### Shared Foundation: `SPEAR.Core`
- **Unified Auto-Classifier:** Classifies all Vanilla & Workshop ships, aircraft, radars, jammers, and missiles once at load (frequency band normalization, radar/seeker generation, mechanical vs. PESA/AESA antenna type, datalink tier, stealth class).
- **Per-Tick Environment & Geometry Cache:** Computes sea state, wave height, weather/rain attenuation, terrain line-of-sight, target 3D aspect, bearing, and elevation once per tick and shares it across all active pillars.
- **Unified Sensor & Weapon Pipeline:** Single clean Harmony entry points for radar detection, RF/IR missile guidance, and combat logging.
- **Unified Config, Toggle & Diagnostic Hub:** ACE3-style module switches, F10 telemetry panels, and automated health checks for `SeaPowerAgyMCP`.

---

### The 13 Modular Pillars (Zero Overlap Map)

| # | Pillar | Origin | Domain & Key Responsibilities |
|---|---|---|---|
| **1** | **`SPEAR.CEC`** | Existing `CecMod` | 4-tier networked warfare (CEC / NIFC-CA / JSIDLS, Link 16 / HN-900 / Fort-TVM, Cold War Link 11 / local FCR), Launch-on-Remote, Engage-on-Remote, Forward Pass SARH, mid-flight handoffs, **native own-ship `SPY-1`/`SPY-6`/`SPY-7 → SPG-62` per-dish CW time-sharing** *(shipped `v0.31.0.0`, independent of legacy `EgBridge`)*, *(planned SM-3 S-band-only IFTU uplink excluding `SPG-62`, and submarine submerged-comms / periscope-depth mast gating)*, tactical map datalink lines. |
| **2** | **`SPEAR.RCS`** | Existing `SP_DynamicRCS` | Live 3D aspect RCS (yaw, pitch, roll, belly/dorsal flashes, tail cavity), external stores / "Beast Mode" pylons, internal weapon-bay door blooms, missile motor plumes, band-aware RCS, ship RCS doctrine. |
| **3** | **`SPEAR.IR`** | Existing `SP_DynamicIR` | Dual-band target thermal physics (Mach aerodynamic skin heating, engine/afterburner aspect, thermal inertia, IR stealth, DIRCM, ship fires; *planned ballistic boost-plume → cold midcourse RV → reentry plasma thermal lifecycle, plus optical/night/glare/smoke lookout realism*) and passive platform IRST/FLIR/EOTS/EODAS sensors *(legacy IR-missile seeker hooks migrated cleanly to `SPEAR.Seeker` in Seeker Phase 5 so `SPEAR.IR` stays pure target heat + IRST, mirroring `SPEAR.RCS`)*. |
| **4** | **`SPEAR.EW`** | Existing `SP_DynamicEW` | Mainlobe vs. sidelobe directional jamming, finite multi-band jammer power & band hygiene, self-screening jamming + EMCON enforcement, radar ECCM tiers, continuous terminal burn-through & deceptive soft-kill (DRFM/RGPO/VGPO/Cross-Eye), chaff-jamming seduction synergy, Home-on-Jam (HOJ), datalink jamming, passive ESM triangulation, **+ RWR & missile launch warning overhaul (merged; optional radial RWR scope deferred)**; *planned LPI radar intercept physics, radio/comms DF (HFDF / VHF-UHF DF against EMCON-breaking emissions), and GNSS/GPS jamming & spoofing.* |
| **5** | **`SPEAR.Radar`** | **NEW** *(Replaces EG Radar)* | Platform search & fire-control radar physics: **Phase 1 (Player-Signed Off)** orthogonal `AntennaKind` × `SignalClass` catalog (`1,254` Vanilla+Workshop radars) + `radar_profiles.ini`, airborne/shipboard/land look-down clutter & fixed-width MLC Doppler notch, surface/periscope sea clutter, wavelength + mast-height Rayleigh multipath & wave-crest shadowing, exact range-dependent ITU-R P.838-3 rain/snow/fog attenuation + Pulse rain clutter, FCR coast-memory hysteresis, and `Ctrl+Shift+F6` diagnostics; **Phase 2 (Player-Signed Off)** planar phased-array off-boresight $\cos^{0.65}\theta$ scan loss across 9 topologies, physical scan/electronic 1-sweep confirmation cadence with EMCON/track-hold sync, and elevation roll-off/zenith cone-of-silence; **Phase 3 (Player-Signed Off)** full-physics track bearing/range uncertainty (yellow ellipse + FCR crisp-pin/coast expansion), true 2D altitude blindness (HUD + map label) + 3D precision, sticky `Backup sensor` penalty isolation, Workshop fake-radar IRST/datalink bypasses, cross-pillar `RCS`/`EW`/`CEC`/`Seeker [DL CUE]` coupling, and live **Sensor Info** specs + real SPEAR range graph *(Unit Reference encyclopedia stat cards unified in Stage 4)*; **Phase 4 (Implemented & Live-QA Verified)** symmetric 3D passive chaff clutter, cubic STC standoff rolloff + range-independent same-cell `C/S`, 2D fan-beam overlap, moving-host Doppler vs. live cloud drift, additive `S/(N+C+J+C_chaff)` power-sum, shared zero-GC `ChaffCloudRegistry` in `SPEAR.Game`, and 1-way `AN/SPG-62`/SARH/`RadioCommand` illuminator path loss with `3.0 s` soft-drop hysteresis; *planned phased-array adaptive beam/energy scheduling (cued/burn-through dwells & BMD-vs-AAW resource trade), RF evaporation ducting / anomalous propagation, plus reentry plasma/micro-Doppler RV hooks.* |
| **6** | **`SPEAR.Seeker`** | **NEW** *(Replaces EG RF Seeker + expands to Optical/IR)* | Unified missile & guided-bomb seekers (`ARH`, `SARH`, `RadioCommand`, `TV/EO`, `Laser`, and `IR/IIR`): **Phase 1 (Done)** RF look-down clutter, monostatic/bistatic Doppler notch, sea-skimmer multipath & wave shadowing; **Phase 2** RF antenna slew/gimbal limits, INS drift/coast/reacquire, and anti-ship salvo spread; **Phase 3** zero-dice physical expanding chaff clouds (unified with `SPEAR.EW`); **Phase 4 (Implemented)** `TV/EO` optical contrast/dusk/glare/datalink errors, two-leg `Laser` atmospheric extinction, daylight-only pod audit, `AttackTask` overcast gate, and shared gimbal/coast tracking; **Phase 5 (Done)** zero-dice physical `IR/IIR` seekers (Air + ASuW/Land, migrating IR-missile seeker hooks out of `SPEAR.IR`); *planned exoatmospheric cryogenic MWIR/LWIR kill-vehicle seeker (cold space / Earth limb / decoy discrimination) coupled with `SPEAR.BMD`, GNSS/TERCOM/DSMAC land-attack degradation, and sea-state wave-crest strike risk on ultra-low sea-skimmers.* |
| **7** | **`SPEAR.Guns`** | **NEW** *(Replaces EG Guns/CIWS)* | Naval guns & CIWS fire control (`[stable]` beta): **Phase 1 (Shipped)** CIWS discharge accounting, offline/damage/reload/save lifecycle, and onboard tracer speed; **Phase 2 (Shipped)** single-target shared fire-control director leasing & safe release across mixed guns/CIWS/missiles; **Phase 3 (Shipped)** observable-kinematics missile threat assessment, plot freshness, `Cued` vs. `LocalTrack` separation, and Phalanx Ku-band EMCON autonomy; **Phase 4 (Shipped, `0.34.0.0`)** honest naval gunnery observation & spotting (cached radar/visual/LOS, doctrinally bounded third-party visual spotter, 256-slot deferred splash ledger, spotting-gate fix) and verified `16.0 rpm` continuous lower-hoist replenishment for stock `MK45`; *Phase 5 shell/fuze validation remaining.* |
| **8** | **`SPEAR.CIC`** | **NEW** *(Replaces EG OODA)* | Crew reaction & CIC command loop (`Observe → Orient → Act`), CIC threat prioritization & orient queues, autonomous local mounts vs. CIC-directed weapon gates, save-file persistence — cleanly honoring/extending Sea Power's native OODA difficulty settings rather than hard-locking them. |
| **9** | **`SPEAR.Sonar`** | **NEW** *(Stage 5 — Extends Vanilla `SonarAcoustics`)* | Underwater acoustics, torpedo seekers & tactical ASW built cleanly on top of vanilla's `SonarAcoustics` platform propagation: torpedo sonar seeker overhaul (speed-dependent self-noise, HF Thorp absorption, littoral/surface/bottom reverberation, fixing the vanilla `ActivePassiveSonarSeeker` submarine active-overwrite bug, and zero-dice physical acoustic countermeasures — noisemaker masking, Doppler/pulse-length/range-gate discrimination vs. mobile decoys like Nixie/MOSS, and knuckle/wake bubble attenuation), towed array hydrodynamics (forward own-ship baffles, turn-induced array distortion/re-stabilization, single-line L-R bearing ambiguity), active sonar radial-Doppler vs. reverberation rejection, multistatic/bistatic ASW (coupled with `SPEAR.CEC`), inverse-cube ($1/r^3$) MAD dipole physics, sonobuoy VHF radio horizon & drift, wake-homing torpedo dissipation/capture physics, torpedo wire-guidance break limits (speed/turn/length), and submarine periscope-depth mast/snorkel signature discipline. |
| **10** | **`SPEAR.AI`** | **ACTIVE** *(`[stable]` — Foundation + Multi-Ship/AWS Doctrine shipped; RWR evasion, strike & ASW planned)* | Active tactical doctrine & AI behavior across all SPEAR pillars (separate from `SPEAR.CIC`'s perception/queuing/delay gates): **Shipped (`v0.37.0.0–v0.39.0.0`):** player-order safety, EMCON/ECM fixes, honest threat/CM gating, multi-ship deconfliction, residual salvos, TEWA layered SAM selection, native **Air Defense / AWS** Tactical Doctrine UI (*Auto-Special*, *Auto-Semi-Auto*, *Auto-SM*, *Manual*, `Ctrl+Shift+A` TAO authorization), per-threat `SLS`/`SSL`/`SSS` wave cadence, FEZ/MEZ airspace deconfliction & friendly-fighter corridor guard, and Area-AAW Coordinator (`AiAawcCoordinator`). **Planned:** RWR- & crew-gated notching/beaming against Doppler-gated threats, RCS stealth aspect & bay discipline, IR/afterburner management, BMD shoot-look-shoot, weather-aware strike flight profiles, optimal glide-weapon release envelopes, coordinated buddy-lasing, ASW tactics, and smarter tanker/CAP/escort positioning. |
| **11** | **`SPEAR.BMD`** | **NEW** *(Future Pillar)* | Pure-realism exoatmospheric ballistic missile defense & theater/space ISR segment (see [docs/internal/BMD/](../BMD/README.md)): high-altitude/vacuum atmosphere model above 30–41 km, curved-Earth Keplerian/ballistic trajectories & intercept geometry (500–1,500+ nmi), multistage separation & spent-booster debris, finite-Δv DACS thruster kinematics (replacing aerodynamic `MaxTurnG` / `VelocityBleed`), direct **hit-to-kill** collision resolution (no proximity fuze or dice roll), exoatmospheric decoy/balloon clouds, atmospheric reentry aerodynamics/plasma, and off-board space/ground surveillance sensors (`SBIRS`/`DSP` launch warning, `AN/TPY-2` cueing, and ocean-surveillance `RORSAT`/`EORSAT`/`NOSS`). |
| **12** | **`SPEAR.Damage`** | **NEW** *(Future Pillar)* | Survivability, underwater shock & damage control (see [docs/internal/Damage/](../Damage/README.md)): under-keel bubble-jet / girder-whipping torpedo shock, hull-wide shock propagation & chilled-water / electrical-bus outages (radar/VLS/CIC cascade), kinetic-energy + residual-fuel fires on high-speed warhead duds, list/trim weapon & radar lockouts, topside fire/smoke blinding own-ship optical/IR directors, crew-vs-DC workload trade-off (`CrewSnapshot`), counterflooding buoyancy trade-offs, and submarine dynamic pressure-hull/crush-depth degradation. |
| **13** | **`SPEAR.AirOps`** | **NEW** *(Future Pillar)* | Naval aviation, flight deck & carrier operations (see [docs/internal/AirOps/](../AirOps/README.md)): relative Wind-Over-Deck (WOD) & crosswind launch/recovery gates (CATOBAR, STOBAR ski-jump, STOVL, shipboard helos), realistic sea-state & RAST/Beartrap pitch/roll deck closures (replacing vanilla's `12` default), damaged-ship list lockouts, external-store parasitic drag & Mach/G caps (sharing `SPEAR.RCS` store inventory), Case I/II/III recovery cadence, weather-driven bolters/wave-offs, carrier max trap ("bring-back") weight & jettison/fuel-dump rules, cyclic deck tempo, turnaround logistics, and aircrew sortie fatigue. |

---

### How the Pillars Interact in One Unified Pipeline
1. **Detection Chain:** `SPEAR.RCS` (live target return) → `SPEAR.Radar` (clutter, notch, multipath, waves) → `SPEAR.EW` (directional jamming & ECCM) → `SPEAR.CEC` (shared off-axis tracks & cooperative firing).
2. **Thermal Path:** `SPEAR.IR` runs in parallel — passive IRST/EOTS and IR/IIR missiles remain immune to RF noise jamming.
3. **Terminal Engagement:** `SPEAR.Seeker` (antenna, clutter, multipath, chaff bloom, INS coast) + `SPEAR.EW` (continuous burn-through, RGPO/VGPO seduction, HOJ) + `SPEAR.Guns` (last-ditch CIWS/AA defense).
4. **Command Tempo:** `SPEAR.CIC` governs how fast the ship's crew detects, prioritizes, and engages threats across all weapons.
5. **Underwater & ASW Path:** `SPEAR.Sonar` builds on Sea Power's native `SonarAcoustics` propagation to govern towed array hydrodynamics, active Doppler vs. reverberation, bistatic ASW (linked with `SPEAR.CEC`), MAD/sonobuoy physics, and torpedo acoustic seekers & countermeasures.
6. **Tactical AI Doctrine:** `SPEAR.EW`/sensors perceive threats → `SPEAR.CIC` gates crew recognition, priority, and reaction delay → `SPEAR.AI` executes doctrine-appropriate maneuvers and tasking (notching, overcast descents, EMCON, ordnance selection, positioning, AWS doctrine & overkill deconfliction) for AI units without silently overriding manual player orders.
7. **Exoatmospheric BMD Path:** `SPEAR.BMD` (`SBIRS`/`DSP`/`AN/TPY-2` cueing, ocean-surveillance ISR, ballistic/Keplerian flight, RV/decoy clouds, DACS vacuum kinematics, hit-to-kill solver) ↔ `SPEAR.Radar` (BMD-vs-AAW beam budget, reentry plasma RCS) ↔ `SPEAR.IR` (boost / midcourse RV / reentry thermal lifecycle) ↔ `SPEAR.CEC` (S-band-only IFTU uplink & Engage-on-Remote handoff) ↔ `SPEAR.Seeker` (cryogenic KW IR seeker & decoy discrimination) ↔ `SPEAR.AI` (shoot-look-shoot & salvo assignment).
8. **Survivability & Battle Damage Path:** Post-impact hits & under-keel torpedoes → `SPEAR.Damage` (whipping shock, chilled-water/power outages, dud kinetic/fuel fires, list/smoke penalties, counterflooding) → degrades `SPEAR.Radar`/`SPEAR.CEC`/`SPEAR.EW`/`SPEAR.IR` sensors, `SPEAR.CIC` crew tempo, and `SPEAR.AirOps` flight-deck status.
9. **Carrier & Naval Aviation Path:** Weather/sea-state + `SPEAR.Damage` deck state + `SPEAR.RCS` store loadouts → `SPEAR.AirOps` (WOD, RAST sea-state caps, store drag/Mach/G limits, Case I–III cadence, bolters, bring-back weight, cyclic turnaround) ↔ `SPEAR.AI` (WOD turns, tanking, jettison, strike timing).

---

## 4. Phased Rollout Roadmap

### Stage 1 — Four-Mod AIO (Priority #1)

1. **Integrate DynamicRCS first.** Bring its source, tables, configuration, and diagnostics into the SPEAR package. Use one SPEAR entry point and give the built-in pillar a dedicated hook owner and restart toggle.
2. **Integrate DynamicIR, CEC, and DynamicEW in that order.** Preserve each standalone's gameplay and settings during the move. Verify EW against the other built-in pillars when it joins.
3. **Verify the AIO release.** One install supplies all four features with independent toggles. Run the release profile with all four standalone copies disabled. Check transition profiles separately and yield hook ownership to an enabled standalone copy of a built-in pillar.

See [the four-mod integration notes](AIO_INTEGRATION.md) for source revisions, settings, packaging, and QA.

### Stage 2 — Radar and Seeker

Design the shared classification, per-tick environment and geometry data, and hook ownership for Radar and Seeker. Preserve the existing Seeker prototype and use it when resuming this work. Extend Core as the two pillars need it. Verify them independently and with the four built-in pillars in an ExtendedGuidance-free profile. [Radar and Seeker foundation notes](RADAR_AND_SEEKER.md)

### Stage 3 — Full All-Domain Expansion
- Add **RWR & Missile Launch Warnings** into `SPEAR.EW`.
- Build **`SPEAR.Guns`** (CIWS, gun directors, closed-loop ballistics & proximity fuzes).
- Build **`SPEAR.CIC`** (crew reaction & OODA overhaul).

### Stage 4 — All-Pillar Native Unit Reference & Encyclopedia Stat Cards *(7 Active Pillars Implemented — `v0.26.0.0`, [spec](UNIT_REFERENCE.md))*
- Enrich Sea Power's native **Unit Reference**, **Sensor Reference**, and **Weapon Reference** stat cards (`MuseumObjectEntry`, `MuseumRadarEntry`, `MuseumEcmEntry`, `MuseumEsmEntry`, `MuseumVisualEntry`, `MuseumLaserDesignatorEntry`, `MuseumWeaponEntry`, plus `MuseumEntry.Description`) and live **Sensor Info** panels (`Radar`, `Visual`, `Esm`) at runtime with zero `.ini` modifications — surfacing distinct per-type real-world specs across all 7 active pillars (`CEC`, `RCS`, `IR`, `EW`, `Radar`, `Seeker`, `CIC`) for both Vanilla and Workshop content. `SPEAR.Guns` and `SPEAR.Sonar` (`MuseumSonarEntry` / `MuseumMadEntry`) plug into the same pipeline when those pillars land.

### Stage 5 — Underwater & ASW Realism (`SPEAR.Sonar`)
- Extend Sea Power's native `SonarAcoustics` platform engine without duplicating core ocean propagation:
  1. **Torpedo Sonar Seekers & Zero-Dice Acoustic Countermeasures:** Upgrade `ActiveSonarSeeker`, `PassiveSonarSeeker`, and `ActivePassiveSonarSeeker` off legacy `SonarCalculator` (fixing the vanilla `ActivePassiveSonarSeeker` submarine active-overwrite bug), adding speed-dependent torpedo self-noise, HF Thorp absorption, littoral/surface/bottom reverberation, broadband noisemaker masking, Doppler/pulse-length/range-gate discrimination vs. mobile repeater decoys (Nixie, MOSS), and knuckle/wake bubble-screen attenuation.
  2. **Towed Array Hydrodynamics & Tactical Sonar:** Add forward own-ship noise baffles for towed arrays, turn-induced array distortion and straightening delay, single-line L-R bearing ambiguity vs. twin-line/triplet arrays, active sonar radial-Doppler vs. reverberation rejection, and multistatic/bistatic ASW (integrated with `SPEAR.CEC`).
  3. **MAD, Sonobuoys & Wake-Homing Torpedoes:** Inverse-cube ($1/r^3$) MAD magnetic dipole falloff, sonobuoy VHF radio horizon & ocean current drift, sea-state/speed wake-homing dissipation & capture physics, plus native `MuseumSonarEntry` / `MuseumMadEntry` Unit Reference stat card integration.

### Future Roadmap — Full AEGIS Fidelity, Exoatmospheric BMD (`SPEAR.BMD`), Survivability (`SPEAR.Damage`) & Carrier Ops (`SPEAR.AirOps`)
- **AAW AEGIS & Cross-Pillar Naval Realism (existing pillars):** ~~Native own-ship `SPY-1`/`SPY-6 → SPG-62` mid-course datalink handoff and per-dish CW time-sharing in `SPEAR.CEC`~~ *(shipped `v0.31.0.0`, independent of legacy `EgBridge`)*, ~~AWS Doctrine Statements / multi-ship overkill deconfliction (`SPEAR.AI`)~~ *(shipped `v0.38.0.0–v0.39.0.0` on `[stable]`)*, submarine submerged-comms / periscope-depth mast gating (`SPEAR.CEC`/`SPEAR.Sonar`/`SPEAR.RCS`/`SPEAR.IR`), RF evaporation ducting and adaptive phased-array beam/energy scheduling (`SPEAR.Radar`), LPI radar intercept, radio/comms DF (HFDF/VHF-UHF DF), and GNSS/GPS jamming (`SPEAR.EW`), TERCOM/DSMAC degradation & sea-skimmer wave-crest strike risk (`SPEAR.Seeker`), torpedo wire-guidance limits (`SPEAR.Sonar`), and optical/night/smoke lookout realism (`SPEAR.IR`).
- **Exoatmospheric BMD & Theater/Space ISR (`SPEAR.BMD`, Pillar #11):** Full pure-realism SM-3 / ballistic-intercept physics — vacuum/Keplerian trajectories, multistage separation, finite-Δv DACS kinematics, direct hit-to-kill collision physics, decoy/debris clouds, reentry plasma, `SBIRS`/`DSP`/`AN/TPY-2` cueing, ocean-surveillance satellites (`RORSAT`/`EORSAT`/`NOSS`), plus coupled updates in `SPEAR.CEC` (SM-3 S-band-only uplink, excluding `SPG-62` CW), `SPEAR.IR` (boost/midcourse/reentry thermal phases), `SPEAR.Seeker` (cryogenic LWIR/MWIR KW seeker), and `SPEAR.Radar` (BMD-vs-AAW beam budget). See [docs/internal/BMD/](../BMD/README.md).
- **Survivability, Underwater Shock & Damage Control (`SPEAR.Damage`, Pillar #12):** Under-keel bubble-jet/whipping torpedo shock, hull-wide shock & chilled-water/power-bus cascades, kinetic + residual-fuel impact physics on high-speed warhead duds, list/smoke combat-system lockouts, counterflooding & DC-vs-CIC crew tradeoffs, and submarine dynamic crush-depth degradation. See [docs/internal/Damage/](../Damage/README.md).
- **Naval Aviation, Flight Deck & Carrier Operations (`SPEAR.AirOps`, Pillar #13):** Relative Wind-Over-Deck & crosswind launch/recovery physics, realistic sea-state & RAST/Beartrap deck closures, external-store parasitic drag & Mach/G caps, Case I/II/III recovery & bolters, max carrier bring-back weight & ordnance jettison, cyclic deck tempo, turnaround logistics, and aircrew fatigue. See [docs/internal/AirOps/](../AirOps/README.md).

---

## 5. Testing & Quality Assurance Standard
- **Offline Calibration Tests (`.NET 8`):** Automated physics sanity checks and zero-GC allocation benchmarks for every pillar before staging.
- **Automated In-Game QA (`SeaPowerAgyMCP`):** Declarative `run_qa.ps1` test suites per pillar and cross-pillar synergy tests (`<= 10x` physics cap, zero-error logs, FPS benchmarks, and visual screenshot verification).
- **Zero Workshop Pollution:** Dev/test bridges remain strictly outside Workshop staging folders.

---

## 6. Stage 1 decisions

The approved [CEC diagnostics design](../CEC/MODULE_DAMAGE_DISCOVERY.md) places configured and observed status side by side and labels estimates as **Fallback**. The approved [simulated CEC module rule](../CEC/README.md#simulated-cec-module) uses the unrounded fraction of intact air-search entries to scale peer range and EW resistance, limit sharing roles and delay shared track updates. Zero qualifying entries preserve existing behavior. This is an explicit gameplay assumption, independent of the native link status. CEC owns the simulation. EW applies the per-unit factor to peer resistance and reports damage separately from interference. No game or Workshop definitions are changed.

The subtitle is *Sea Power: Enhanced All-Domain Realism*. SPEAR is the primary repository for the four built-ins, their data and offline suites. Standalone repositories remain separate release targets.

The [first ESM pass](../EW/README.md#first-esm-pass) was accepted on 2026-12-12. It covers delayed jammer identification and the Passive intercepts card. The [live ELINT panel](../EW/EPIC_3_ELINT.md) adds receiver reports and warning presentation to Electronic Warfare. It retains native voice alerts. The broader Stage 3 warning overhaul remains on the roadmap.

The integrated package has passed initial local QA. Track current acceptance and publication separately in the [changelog](../../../CHANGELOG.md) and [integration notes](AIO_INTEGRATION.md).

**ExtendedGuidance policy:** Existing Stage 1 *ExtendedGuidance* bridges already present in `SPEAR.RCS`, `SPEAR.IR`, `SPEAR.CEC`, and `SPEAR.EW` are kept as-is. Starting from all new implementations going forward, SPEAR no longer adds or supports cross-mod compatibility with *ExtendedGuidance*.

**Unified Monolithic Engine Decision (2026-12-16):** SPEAR is developed as **one indivisible realism engine** inside `SPEAR.Game.dll`. Subsystems (`RCS`, `IR`, `CEC`, `EW`, `Seeker`, `Radar`, `Guns`, `CIC`, `Sonar`, `AI`, `BMD`, `Damage`, `AirOps`) share `SPEAR.Core` and call each other directly in C# without maintaining artificial cross-pillar bridges, per-milestone config toggles, or disabled-pillar fallback paths. Legacy Stage 1 top-level pillar switches and standalone-yield checks in `SpearPlugin.cs` remain temporarily until a dedicated cleanup pass. Roadmap labels (*Phase*, *Stage*, *Epic*, *Bucket*) stay strictly in docs, commits, and comments — never in code identifiers, config keys, logs, or UI strings.
