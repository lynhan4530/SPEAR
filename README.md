<p align="center">
  <img src="workshop/branding/spear_banner_github.png" alt="SPEAR — Sea Power: Enhanced All-Domain Realism" width="100%" />
</p>

# SPEAR — Sea Power: Enhanced All-Domain Realism

**SPEAR** is a unified, physics-first realism overhaul for *Sea Power: Naval Combat in the Missile Age*. Built around a single zero-allocation core engine (`SPEAR.Game.dll`) with **zero `.ini` file overrides**, SPEAR integrates **DynamicRCS**, **DynamicIR**, **CEC**, **DynamicEW**, **Radar**, **Seeker**, **CIC**, **Guns & CIWS** (`[stable]`), **AI** (`[stable]`), and **AirOps** (`[stable]`) into one cohesive, Workshop-friendly simulation pipeline.

> **[Full Player Documentation & Manuals (GitHub Wiki)](https://github.com/lynhan4530/SPEAR/wiki)** · **[Getting Started](https://github.com/lynhan4530/SPEAR/wiki/Getting-Started)** · **[Changelog](CHANGELOG.md)** · **[License (GPLv3)](LICENSE)**

---

## Core Features (10 Active Pillars)

Every active subsystem has dedicated plain-English player manuals on the **[SPEAR GitHub Wiki](https://github.com/lynhan4530/SPEAR/wiki)** covering what vanilla *Sea Power* does, the real-world physics and doctrine, the exact math, and what to expect in-game.

| Pillar | What It Simulates | Player Guide |
| --- | --- | --- |
| **DynamicRCS** | Live 3D aspect RCS (yaw/pitch/roll), external stores ("Beast Mode"), weapon-bay door blooms, missile plumes, stealth warships, and battle-damage signature spikes | [DynamicRCS Wiki](https://github.com/lynhan4530/SPEAR/wiki/DynamicRCS) |
| **DynamicIR** | Dual-band MWIR/LWIR thermal physics, afterburner spool & cool-down inertia, ship propulsion funnels & fire beacons, HIRSS helicopters, sunlit sea glint, and extended IRST/FLIR sensors | [DynamicIR Wiki](https://github.com/lynhan4530/SPEAR/wiki/DynamicIR) |
| **CEC** | 4-tier networked warfare (CEC/NIFC-CA, Link 16, Link 11, standalone), per-standard datalink horizons, 1-hop OTH relay, progressive radar battle-damage degradation, and repair recovery | [CEC Wiki](https://github.com/lynhan4530/SPEAR/wiki/CEC) |
| **DynamicEW** | Directional mainlobe/sidelobe jamming, finite band power & friendly EMI, terminal burn-through & deception, RWR/ESM/MAWS warning overhaul (2D map cones + procedural audio), Counter-ARM blinking, Auto-EW Crew, Compass Call C2 attack, anti-jam relay, and live ELINT | [DynamicEW Wiki](https://github.com/lynhan4530/SPEAR/wiki/DynamicEW) |
| **Radar** | 1,254 pre-classified Vanilla + Workshop radars; look-down & sea clutter, Doppler notch, Rayleigh multipath & wave shadowing, ITU-R weather attenuation, FCR coast memory, planar array scan loss across 9 topologies, physical scan cadence, zenith blind cones, SNR/EW track uncertainty, true 2D altitude blindness, live Sensor Info curves, and 3D passive chaff clutter + CW illuminator shadowing | [Radar Wiki](https://github.com/lynhan4530/SPEAR/wiki/Radar) |
| **Seeker** | Unified zero-dice missile & guided-bomb seekers across **RF** (`ARH`/`SARH`/`CMD`), **Optical** (`TV/EO` contrast, sun glare, dusk washout, two-leg `Laser` extinction, daylight-only pods, overcast blocks), and **IR/IIR** (Air + ASuW/Land, physical expanding chaff/flares/ship decoys, active laser DIRCM, sun spoofing, gimbal slew limits, and zero-cheat blind 3D INS coast) | [Seeker Wiki](https://github.com/lynhan4530/SPEAR/wiki/Seeker) |
| **CIC** | Honest OODA command loop driven by live CEC tier & battle damage, removal of psychic seeker-intent peeking, relative-velocity CPA threat prioritization, dedicated non-air surface/subsurface orient lane (with urgent torpedo cap), live Engagement Board badges, save/load state persistence, and ship-wide/per-farm VLS launch pacing | [CIC Wiki](https://github.com/lynhan4530/SPEAR/wiki/CIC) |
| **Guns & CIWS** *(`[stable]`)* | Interrupted-burst CIWS accounting & onboard speeds, shared 1-channel director leasing & safe missile release, horizontal CPA threat geometry & Phalanx EMCON dome, honest naval gunnery observation & `MK45` `16 rpm` lower hoist, swept fuze fixes, and late CIWS wreck validation | [Guns Wiki](https://github.com/lynhan4530/SPEAR/wiki/Guns) |
| **AI** *(`[stable]`)* | Player-order safety & EMCON, honest threat/CM gating, multi-ship deconfliction, residual salvos, TEWA layered SAMs, native **Air Defense / AWS** doctrine (`Ctrl+Shift+A`), `SLS`/`SSL`/`SSS`, FEZ/MEZ split, Area-AAW Coordinator, Doppler-notch & IR missile evasion, dry-thrust/stealth/bay-door discipline, threat-WEZ EW standoff, ship chaff-seduction wind turns, helicopter NOE evasion, weather/night strike & LOAL envelopes, non-overfly Laser Guard, AI buddy-lasing, standoff SEAD/escorts/AEW/tankers, and ASW patrol/assignment | [AI Wiki](https://github.com/lynhan4530/SPEAR/wiki/AI) |
| **AirOps** *(`[stable]`)* | Dynamic AI carrier/airbase ATO reach (`FuelPlanning × 0.85` + 1-leg tanker extension), CSG multi-carrier packages & locked TOT, spotted deck barriers, real marshaling fuel, threat-bubble routing & Hi-Lo-Lo-Hi profiles, Alert-5 reserves, paired 2-ship CAP/Intercept, `SEAD` + `Type.Jam` support, difficulty cadence (`2–8 min`), runtime deck classification (`CATOBAR`/`STOBAR`/`STOVL`/`HELO`/`AIRBASE`), WOD/crosswind gates, auto wind-turns with manual helm yield, 3-tier RAST sea-state limits, sustained list/fire lockouts, and native 1-row Flight Deck status bar | [AirOps Wiki](https://github.com/lynhan4530/SPEAR/wiki/AirOps) |
| **Unit Reference** | Runtime enrichment of *Sea Power*'s native Unit Reference, Sensor Reference, Weapon Reference, and live Sensor Info panels across all 7 sensor/C2 pillars (loadout-reactive RCS `m²`, distinct missile guidance & sensor templates, zero `.ini` edits) | [Unit Reference Wiki](https://github.com/lynhan4530/SPEAR/wiki/Unit-Reference) |

### Designed for Broad Mod Compatibility
- **Zero `.ini` overrides:** Works with vanilla plus Workshop unit and nation packs (including **EuroMod** packs, **PLAN** mods, **NTU**, and more). New ships, aircraft, radars, jammers, and missiles are auto-classified at runtime, with optional `*_profiles.ini` override templates for mod authors.
- **Supersedes the 4 legacy standalone mods (deprecated):** *SP_DynamicRCS*, *DynamicIR*, *CEC_mod*, and *DynamicEW* are now **deprecated** and replaced by SPEAR—all active development and bug fixes live here. Unsubscribe/disable the old standalones when switching to SPEAR; your existing standalone settings migrate automatically on first launch (and if any standalone is accidentally left enabled, SPEAR safely yields that module to avoid double-patching).
- **Known incompatible / not yet supported:**
  - **ExtendedGuidance** *(including Anchor Chain's Extended Guidance module)* — conflicts directly with SPEAR's Radar, Seeker, CIC, and EW hooks.
  - **Dynamic Campaign Mod (DCM)** *(and DCM forks)* — full SPEAR compatibility is not supported yet *(EW jammer coexistence guard is in place; full cross-module integration is planned)*.
  - **Legacy Anchor Chain mod loader** — SPEAR targets **Keel**; do not run Anchor Chain alongside Keel.
  - **Other code-level sensor, seeker, EW, or CIC/OODA overhaul plugins** — third-party BepInEx/Harmony mods patching radar detection, RCS/IR signatures, missile seekers, chaff/flares/ECM jamming, datalink sharing, or CIC contact processing will conflict with SPEAR.

---

## Quick Install

1. Install and enable **Keel** for *Sea Power* (includes BepInEx and Harmony).
2. Subscribe on Steam Workshop *(or for local builds, copy `dist/SPEAR` into `Sea Power_Data/StreamingAssets/SPEAR` with the game closed)*.
3. Enable **SPEAR** in the *Sea Power* mod manager, **unsubscribe/disable** the four deprecated standalone mods if previously installed, and **restart the game**.

See **[Getting Started](https://github.com/lynhan4530/SPEAR/wiki/Getting-Started)** for load order, configuration migration, mod compatibility, and troubleshooting.

---

## In-Game Controls & Settings

| Action | Shortcut / Menu |
| --- | --- |
| Main SPEAR Menu & Pillar Toggles | **F10 → SPEAR** or **Ctrl+Shift+F8** |
| Radar Diagnostics | **Ctrl+Shift+F6** |
| Seeker Diagnostics (RF / Optical / IR) | **Ctrl+Shift+F7** |
| RCS Diagnostics | **Ctrl+Shift+F9** |
| Thermal / IRST Diagnostics | **Ctrl+Shift+F11** |
| EW Diagnostics | **Ctrl+Shift+F12** |
| Tactical Map EW Overlay | Bottom-right **EW** button or **Alt+E** |
| Live EW, 3D, ELINT & Racetrack Orbit | Right-edge **`EW` / `3D` / `ELINT` / `ORBIT`** scroll rail (click **`POP OUT`** to float, **`DOCK`** to return) or **Radio Routine → Electronic Warfare** |

All configuration options are stored in `BepInEx/config/com.spear.seapower.cfg`.

### Languages / UI Localization
SPEAR automatically follows *Sea Power*'s in-game language setting with safe English fallback—no separate config needed. **English** and **Simplified Chinese (`简体中文`)** are built in across settings, AWS doctrine, the EW drawer & map overlays, Unit Reference cards, live IR lock-range hover tooltips, alerts, and diagnostics. See [Getting Started](https://github.com/lynhan4530/SPEAR/wiki/Getting-Started#languages) for details.

---

## Roadmap — What We Are Building

SPEAR is being developed in stages toward a complete, all-domain naval realism suite:

| Stage / Pillar | Status | Scope |
| --- | --- | --- |
| **Stage 1 — Core AIO (`RCS`, `IR`, `CEC`, `EW`)** | **Complete** | Unified four-pillar foundation, standalone settings migration, live ELINT, Compass Call C2 attack, Counter-ARM, Auto-EW Crew, and DCM jammer coexistence. |
| **Stage 2 — `SPEAR.Radar` & `SPEAR.Seeker`** | **Complete** | Full Radar (propagation, weather, planar arrays, scan cadence, zenith blind cones, track uncertainty, 2D/3D altitude, passive chaff clutter) and Seeker (RF, Optical TV/EO & Laser, zero-dice IR/IIR, physical chaff/flares/Nulka, active laser DIRCM, blind 3D INS coast). |
| **Stage 3 — `EW Warnings`, `CIC` & `Guns`** | **Complete** *(`[stable]`)* | RWR/ESM/MAWS warning overhaul, `SPEAR.CIC` (datalink truth, observable perception, surface orient lane, save/load), and **`SPEAR.Guns`** (CIWS accounting & speeds, shared 1-ch director leasing, observable CPA & Phalanx EMCON dome, naval gunnery observation & `MK45` continuous hoist, swept fuze fixes & late CIWS wreck validation; [Guns Wiki](https://github.com/lynhan4530/SPEAR/wiki/Guns)). |
| **Stage 4 — Native Unit Reference Stat Cards** | **Complete** *(7 active pillars)* | Runtime enrichment of *Sea Power*'s in-game **Unit Reference**, **Sensor Reference**, **Weapon Reference**, and live **Sensor Info** panels across all 7 active pillars (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `CIC`) with distinct per-type templates and zero `.ini` edits. *(`Guns` and `Sonar` cards plug in when those pillars launch.)* |
| **Stage 5 — Underwater & ASW Realism (`SPEAR.Sonar`)** | **Planned** | Torpedo sonar seekers & zero-dice physical acoustic countermeasures (noisemakers, Nixie/MOSS decoys, wake/knuckle attenuation), towed array hydrodynamics & L-R ambiguity, active Doppler vs. reverberation, multistatic/bistatic ASW, inverse-cube MAD, sonobuoy VHF horizon, wake-homing torpedoes, and wire-guidance limits. |
| **Tactical AI — `SPEAR.AI`** | **In Progress** *(`[stable]`)* | **Done:** Player-order safety & EMCON, honest threat/CM gating, multi-ship deconfliction, residual salvos, TEWA layered SAMs, native **Air Defense / AWS** doctrine UI (`Ctrl+Shift+A`), `SLS`/`SSL`/`SSS`, FEZ/MEZ split & AAWC, RWR-gated Doppler-notch & IR dry-idle missile evasion, dry-thrust/stealth/bay-door signature discipline, threat-WEZ EW standoff, ship relative-wind chaff turns, helicopter NOE evasion, weather/night strike loadout filtering & cloud-deck clamps, `LaserHoming` missile range caps, LOAL LGB release baskets, non-overfly Laser Guard, and AI buddy-lasing ([AI Wiki](https://github.com/lynhan4530/SPEAR/wiki/AI)). **Next:** SEAD, escorts, offset AEW & tankers, ASW tactics, and crew-tier difficulty controls. |
| **Future — `SPEAR.BMD` & Full AEGIS Fidelity** | **Planned** | *(Shipped in `SPEAR.CEC`: native own-ship `SPY-1`/`SPY-6`/`SPY-7 → SPG-62` per-dish CW time-sharing.)* Adaptive phased-array beam scheduling, RF evaporation ducting, LPI/HFDF/GNSS jamming, plus exoatmospheric BMD (`SM-3` vacuum/Keplerian trajectories, finite-Δv DACS hit-to-kill, decoy clouds, reentry plasma, `SBIRS`/`DSP`/`AN/TPY-2` cueing, and ocean-surveillance satellites). |
| **Future — `SPEAR.Damage` (Survivability & Shock)** | **Planned** | Under-keel torpedo bubble-jet/whipping shock, chilled-water & power-bus outages cascading to radars/VLS/CIC, dud kinetic/residual-fuel fires, list/smoke lockouts, counterflooding trade-offs, and submarine dynamic crush-depth degradation. |
| **Future — `SPEAR.AirOps` (Carrier & Flight Deck Ops)** | **In Progress** *(`[stable]`)* | **Shipped (through `0.52.0.0`):** Dynamic AI ATO reach & 1-leg tanker extension, CSG multi-carrier packages & locked TOT, spotted deck barriers, real marshaling fuel, threat-bubble routing, Alert-5 reserves & paired 2-ship CAP/Intercept, `SEAD` + `Type.Jam` support, difficulty cadence & 5-axis efficiency telemetry, **plus flight-deck physics** (runtime deck classifier, WOD/crosswind gates, auto wind-turns with manual helm yield, 3-tier RAST sea-state limits, sustained list/fire lockouts, and native 1-row Flight Deck status bar; [AirOps Wiki](https://github.com/lynhan4530/SPEAR/wiki/AirOps)). **Next:** deck geometry/spotting cadence, RAST visual polish, store drag, bolters & bring-back limits. |

---

## Building from Source

Requires PowerShell, Python 3, .NET 8 SDK, and a local *Sea Power* installation:

```powershell
.\scripts\test-offline.ps1
.\scripts\build-package.ps1
```

Pass `-GameDir "<path>"` if *Sea Power* is not in the default Steam library path.

---

## Bug Reports, Contributing & License

- **Found a bug?** Please check the **[GitHub Wiki](https://github.com/lynhan4530/SPEAR/wiki)** first, then open an issue on **[GitHub Issues](https://github.com/lynhan4530/SPEAR/issues)** with your `BepInEx/LogOutput.log`, active mod list, and steps to reproduce.
- **Contributing:** Pull requests and community contributions are welcome on GitHub.
- **License:** SPEAR is free and open-source software licensed under the **[GNU General Public License v3.0 (GPLv3)](LICENSE)**. You are free to inspect, modify, and redistribute it under the terms of the GPLv3, provided that attribution is preserved and any redistributed changes remain open source under GPLv3.

---

<details>
<summary>Developer &amp; Maintainer Reference (internal specs, architecture, and QA)</summary>

- [Internal Documentation Index](docs/README.md)
- [Vision & Architecture Blueprint](docs/internal/Shared/SPEAR_VISION_AND_ARCHITECTURE.md)
- [Contributor & Agent Guide](AGENTS.md)
- [Changelog](CHANGELOG.md) · [Changelog Archive](docs/internal/Shared/CHANGELOG_ARCHIVE.md)
- [Internal Technical Specs](docs/internal/)

</details>
