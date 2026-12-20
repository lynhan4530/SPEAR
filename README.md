# SPEAR — Sea Power: Enhanced All-Domain Realism

**SPEAR** is an all-in-one realism mod for *Sea Power* that combines **DynamicRCS**, **DynamicIR**, **CEC**, **DynamicEW**, **Seeker**, and **Radar** into a single unified package.

## What's Included

| Module | What it does in-game | Guide |
| --- | --- | --- |
| **DynamicRCS** | Realistic aspect- and loadout-dependent Radar Cross Section signatures | [DynamicRCS Guide](docs/guides/rcs.md) |
| **DynamicIR** | Dynamic infrared/thermal signatures, plume heating, and DIRCM effects | [DynamicIR Guide](docs/guides/ir.md) |
| **CEC** | Realistic per-standard datalink horizons, 1-hop OTH relay, and battle-damage degradation | [CEC Guide](docs/guides/cec.md) |
| **DynamicEW** | Directional jamming, anti-jam comms relay, counter-ARM, Auto-EW Crew, and live ELINT | [DynamicEW Guide](docs/guides/ew.md) |
| **Seeker** | RF look-down clutter, Doppler notch, multipath, blind 3D INS coast, and zero-dice physical chaff & active RF decoys | [Seeker Guide](docs/guides/seeker.md) |
| **Radar** | Clutter, Doppler notch, multipath, ITU-R weather, FCR coast memory, planar array scan loss, scan cadence, and zenith cone of silence | [Radar Guide](docs/guides/radar.md) |

## Quick Install

1. Make sure *Sea Power* has **BepInEx 5.4.x**, **Harmony 2.2**, and **Keel** installed.
2. With the game closed, copy `dist/SPEAR` into `Sea Power_Data/StreamingAssets/SPEAR`.
3. Enable **SPEAR** in your mod manager.
   > [!TIP]
   > Disable the four standalone mods for the full integrated experience. If you leave a standalone mod enabled, SPEAR automatically yields that module to the standalone version.

See [Getting Started](docs/guides/getting-started.md) for settings migration and troubleshooting.

## In-Game Controls

| Action | Shortcut / Menu |
| --- | --- |
| Open SPEAR Menu & Diagnostics | **F10 → SPEAR** or **Ctrl+Shift+F8** |
| Radar Diagnostics | **Ctrl+Shift+F6** |
| Seeker Diagnostics | **Ctrl+Shift+F7** |
| RCS Diagnostics | **Ctrl+Shift+F9** |
| IR Diagnostics | **Ctrl+Shift+F11** |
| EW Diagnostics | **Ctrl+Shift+F12** |
| Live ELINT Panel | Select friendly unit → **Radio Routine → Electronic Warfare → ELINT** |

Settings are saved in `BepInEx/config/com.spear.seapower.cfg`.

## Building from Source

Requires PowerShell, Python 3, .NET 8 SDK, and a local *Sea Power* installation:

```powershell
.\scripts\test-offline.ps1
.\scripts\build-package.ps1
```

Pass `-GameDir "<path>"` if *Sea Power* is not in the default Steam library path.

## Roadmap

- **Stage 1 (Done):** Integrated RCS, IR, CEC, and EW package.
- **Stage 2 (In Progress):** Core-backed **Seeker** (RF propagation, kinematics/INS coast, and physical chaff complete; Optical/Laser & IR/IIR next) and **Radar** (propagation/weather/FCR coast and planar array scan loss/cadence/elevation cone complete; track uncertainty & stat cards next).
- **Stage 3:** Player EW warnings, **Guns**, and **CIC** (honoring OODA difficulty settings).

---

<details>
<summary>Developer &amp; Agent Reference (internal specs, architecture, and QA)</summary>

- [Documentation Index](docs/README.md)
- [Contributor & Agent Guide](AGENTS.md)
- [Vision & Architecture Blueprint](SPEAR_VISION_AND_ARCHITECTURE.md)
- [Changelog](CHANGELOG.md)
- [Internal Technical Specs](docs/internal/)

</details>
