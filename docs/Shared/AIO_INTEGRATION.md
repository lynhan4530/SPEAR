# SPEAR four-mod AIO

SPEAR packages RCS, IR, CEC, and EW in one game DLL. Each pillar retains its own settings, diagnostics, and Harmony owner. The host initializes them in that order so EW can use the active CEC implementation. The Seeker prototype remains opt-in for Stage 2.

| Pillar | Imported standalone revision | Sources and data |
| --- | --- | --- |
| RCS | `ec6a888208e8593f2b52a7de1143d8e9c88d298c` | `src/SPEAR.RCS`, `data/rcs_tables` |
| IR | `9e7613e4b0568d4ae28b10e070e1951aada95791` | `src/SPEAR.IR` |
| CEC | `e11f1d3721cc95336c40253ff812ff6a3c7f14d2` | `src/SPEAR.CEC`, external profile template |
| EW | `6f1fecb8f0b64d3c96094ac654a8d4876f33d68e` | `src/SPEAR.EW`, embedded resources from `data/ew_tables` |

## Build and configure

Run `scripts/build-package.ps1` to build the game DLL, check CEC generation and run the Core, IR, EW and CEC suites, and populate `dist/SPEAR`. Install that folder as one local Sea Power mod. Use the matching Anchor Chain or Keel installation already required by the standalones.

Open **SPEAR** in the F10 menu or press **Ctrl+Shift+F8** for pillar status, restart toggles, and links to the diagnostics for each active pillar. Settings are stored in `BepInEx/config/com.spear.seapower.cfg`. Each pillar's tuning settings take their initial values from the corresponding standalone configuration when present.

Use a load profile with all four standalone copies disabled for the integrated suite. With a corresponding standalone enabled, the SPEAR pillar yields its hooks and UI to the standalone on the next launch. In a mixed installation, the built-in EW can use either CEC edition. Use built-in EW and built-in CEC together for the fully integrated network behavior.

## Verify

[Stage 1 benchmark and regression results](PERFORMANCE_BENCHMARK.md)

Run [test-offline.ps1](../../scripts/test-offline.ps1) with Python 3 and .NET 8. CEC tests build the game project using the same game and loader paths as packaging. [Local generation](../CEC/README.md#generate-cec-tables) requires no standalone checkout.

Use the RCS loadout, IR catalog, and CEC/EW network fixtures in `tests/qa`. Stage their missions in the game's user mission directory and run the cases with the SeaPowerAgyMCP runner. Run with all standalones enabled, all AIO pillars disabled, a mixed toggle profile, and all AIO pillars enabled with the standalones disabled.

The existing QA bridge discovers IR and EW by DLL name. Run `scripts/build-qa-bridge.ps1` to build a temporary bridge that finds the active implementation inside SPEAR as well as the standalone assemblies. It builds into `dist/qa-bridge-*`. Keep that bridge under the BepInEx development plugin directory while testing and keep it out of the SPEAR distribution.
