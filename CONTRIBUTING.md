# Contributing to SPEAR

Thanks for helping improve **SPEAR — Sea Power: Enhanced All-Domain Realism**!

SPEAR is licensed under **GPLv3** ([LICENSE](LICENSE)) and welcomes bug reports, verified sensor/platform data corrections, documentation improvements, and code pull requests.

> **Support & Chat:** We use **Steam Workshop Discussions** ([SPEAR Workshop Page](https://steamcommunity.com/sharedfiles/filedetails/?id=3861854208)) for quick player chat and **GitHub Issues** for bug tracking and roadmap work. There is no separate Discord server.

---

## Core Design Principles

1. **Real-World Physics & Historical Doctrine First**  
   All sensor, seeker, datalink, EW, and weapon changes must be grounded in verifiable real-world physics and historical doctrine. When submitting a realism fix or feature request, please link public sources/references. Avoid arcade workarounds for real limitations (for example, OTH forward pass on Home-All-The-Way SARH missiles such as SM-1).
2. **Zero `.ini` File Overrides**  
   Do not modify vanilla *Sea Power* or third-party Workshop `.ini` files. SPEAR reads parameters at runtime and uses embedded tables or optional override templates.
3. **Zero-GC Hot Loops**  
   Keep per-frame/per-tick radar, seeker, EW, and weapon loops main-thread and allocation-free (no LINQ, closures, or unnecessary allocations).
4. **Preserve Per-Module Toggles**  
   Players rely on individual module `Enabled` toggles (`F10 → SPEAR` / `Ctrl+Shift+F8` and `com.spear.seapower.cfg`) for performance and testing. New features should cleanly respect their pillar's lifecycle.

---

## Ways to Contribute

- **Bug Reports & Mod Compatibility:** Open a structured issue via [New Issue](https://github.com/lynhan4530/SPEAR/issues/new/choose) and attach relevant lines from `BepInEx\LogOutput.log`.
- **Sensor / Platform Data Fixes:** Use the *Realism / Sensor & Platform Data Fix* form with public sources.
  - **CEC tables:** Edit CSVs under `data/cec_tables/`, then run `python tools/generate_cec_tables.py` (never hand-edit `CecDataTables.g.cs`).
  - **RCS / EW / Radar / Seeker tables:** Edit the corresponding CSVs under `data/<pillar>_tables/` and rebuild.
- **Documentation & Wiki:** Improvements to guides, READMEs, and the [SPEAR Wiki](https://github.com/lynhan4530/SPEAR/wiki) are always appreciated.

---

## Development & Pull Request Workflow

1. **Branch off `main`:** Create a focused branch (`fix/...`, `feat/...`, `docs/...`) — do not push directly to `main`.
2. **Verify locally before opening a PR:**
   - For small changes, run the affected offline test suite (e.g. `dotnet run --project .\tests\SPEAR.Core.Tests -c Release`).
   - For non-trivial changes, run the full offline suite:
     ```powershell
     .\scripts\test-offline.ps1
     ```
   - Make sure `python tools/generate_cec_tables.py --check` passes if you touched `data/cec_tables/`.
3. **Open a Pull Request:** Fill out the PR checklist, describe what you tested (offline + in-game if applicable), and wait for maintainer review.
4. **Versioning (`MAJOR.MINOR.PATCH.COSMETIC`):**  
   Canonical version lives in `src/SPEAR.Game/SpearPlugin.cs` (`SpearPlugin.Version`). Code PRs bump the appropriate digit; pure docs/branding/CI PRs leave `SpearPlugin.cs` untouched and note the `COSMETIC` increment in the PR summary.

---

## Code of Conduct

By participating in this repository, you agree to abide by our [Code of Conduct](CODE_OF_CONDUCT.md).
