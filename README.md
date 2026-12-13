# SPEAR — Sea Power: Enhanced All-Domain Realism

Stage 1 combines [DynamicRCS](docs/RCS/) for radar signatures, [DynamicIR](docs/IR/) for thermal signatures, [CEC](docs/CEC/) for network coordination and [DynamicEW](docs/EW/) for electronic warfare in one game DLL.

## Install and configure

1. Use a compatible Sea Power installation with BepInEx 5.4.x, Harmony 2.2 and Keel.
2. With the game closed, copy the complete built `dist/SPEAR` folder to `Sea Power_Data/StreamingAssets/SPEAR`. Enable SPEAR in the mod manager. Disable all four standalones for full integration. SPEAR yields each pillar to its active standalone counterpart.
3. Open **F10 → SPEAR** or press **Ctrl+Shift+F8**. Check ownership and select **Diagnostics** beside an active pillar. Restart after changing enablement or load order.

Settings live in `BepInEx/config/com.spear.seapower.cfg`. Matching standalone settings can seed the first run. Direct shortcuts include **Ctrl+Shift+F9** for RCS, **Ctrl+Shift+F11** for IR and **Ctrl+Shift+F12** for EW. See [RCS acceptance](docs/RCS/INTEGRATION.md) for shortcut verification status.

For live electronic reports, select a friendly unit with a receiver and open **Radio Routine → Electronic Warfare → ELINT**. The [ELINT guide](docs/EW/EPIC_3_ELINT.md) covers filtering, resizing and using 3D Profile alongside the table.

## Build and test

Use PowerShell, Python 3, the .NET 8 SDK and runtime, and local game assemblies. Run from the checkout root. Both scripts accept `-GameDir` to override the local Sea Power path.

```powershell
python tools/generate_cec_tables.py --check
.\scripts\test-offline.ps1
.\scripts\build-package.ps1
```

Packaging repeats the offline checks and writes a local package. For a Core-only check without game assemblies, run `dotnet run --project tests/SPEAR.Core.Tests -c Release`. See [CEC generation](docs/CEC/README.md) and [live QA](docs/Shared/AIO_INTEGRATION.md).

Run `python -B tools/spear_qa.py check` to validate fixtures offline. For live tests, reserve Sea Power, close the game and follow the [unattended QA setup](docs/Shared/AIO_INTEGRATION.md#unattended-matrix). Run `python -B tools/run_qa_matrix.py --case SPEAR-ELINT` for the panel alone or omit `--case SPEAR-ELINT` for all four profiles.

## Roadmap

See [Stage 1 performance and acceptance](docs/Shared/PERFORMANCE_BENCHMARK.md) for the four-profile comparison.

Radar and Seeker follow in Stage 2, with the current prototype off by default. Stage 3 covers player warnings, Guns and CIC. Existing Stage 1 *ExtendedGuidance* bridges remain in place as-is, but new SPEAR features and Stage 2/3 pillars do not support cross-mod compatibility with *ExtendedGuidance*. See the [blueprint](SPEAR_VISION_AND_ARCHITECTURE.md), [documentation](docs/README.md), [changelog](CHANGELOG.md) and [contributor guide](AGENTS.md).
