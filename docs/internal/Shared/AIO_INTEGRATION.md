# SPEAR four-mod AIO

SPEAR packages RCS, IR, CEC, and EW in one game DLL. Each pillar retains its own settings, diagnostics, and Harmony owner. The host initializes them in that order so EW can use the active CEC implementation. The Seeker prototype remains opt-in for Stage 2.

| Pillar | Imported standalone revision | Sources and data |
| --- | --- | --- |
| RCS | `ec6a888208e8593f2b52a7de1143d8e9c88d298c` | `src/SPEAR.RCS`, `data/rcs_tables` |
| IR | `9e7613e4b0568d4ae28b10e070e1951aada95791` | `src/SPEAR.IR` |
| CEC | `e11f1d3721cc95336c40253ff812ff6a3c7f14d2` | `src/SPEAR.CEC`, external profile template |
| EW | `6f1fecb8f0b64d3c96094ac654a8d4876f33d68e` | `src/SPEAR.EW`, embedded resources from `data/ew_tables` |

## Build and configure

Run `scripts/build-package.ps1` to build the game DLL, check CEC generation and run the Core, Radar, Seeker, IR, EW and CEC suites, and populate `dist/SPEAR` (dual payload: `SPEAR.Game.dll` loader + `SPEAR.stable.bin` + `SPEAR.default.bin`). Install that folder as one local Sea Power mod under BepInEx + Keel.

- **Dual-branch version guard & `-RebuildDefault` (`#61`, `0.27.4.0`):** `scripts/build-package.ps1` fails fast if `SpearPlugin.Version`, `SpearLoaderPlugin.PluginVersion`, `SPEAR.stable.bin`, `SPEAR.default.bin`, or `SPEAR.Loader.dll` embed mismatched `[BepInPlugin]` versions. Pass `-RebuildDefault` to build `release/default-0.9.3` in a detached temp worktree using `<SeapowerScriptsDll>` pointing at `.game-ref/bins/default/Seapower-Scripts.dll` (zero Steam branch switching) before packaging both payloads. See [game-branches.md](../../../.agents/rules/game-branches.md).

Open **SPEAR** in the F10 menu or press **Ctrl+Shift+F8** for pillar status, restart toggles, and links to the diagnostics for each active pillar. Settings are stored in `BepInEx/config/com.spear.seapower.cfg`. Each pillar's tuning settings take their initial values from the corresponding standalone configuration when present.

Use a load profile with all four standalone copies disabled for the integrated suite. With a corresponding standalone enabled, the SPEAR pillar yields its hooks and UI to the standalone on the next launch. In a mixed installation, the built-in EW can use either CEC edition. Use built-in EW and built-in CEC together for the fully integrated network behavior. Existing Stage 1 *ExtendedGuidance* bridges already present in the four integrated pillars remain untouched, but no new *ExtendedGuidance* cross-mod support is added from now on.

## Verify

[Stage 1 benchmark and regression results](PERFORMANCE_BENCHMARK.md)

Run [test-offline.ps1](../../scripts/test-offline.ps1) with Python 3 and .NET 8. CEC tests build the game project using the same game and loader paths as packaging. [Local generation](../CEC/README.md#generate-cec-tables) requires no standalone checkout.

### Offline checks

Run `python tools/spear_qa.py check` from SPEAR to print the plan without contacting the game. The [matrix](../../tests/qa-matrix.json) lists the active owners and required pillars for each case. The [wrapper](../../tools/spear_qa.py) validates the JSON/INI pairs, prototype isolation, snapshot references, physics limit, roster and log checks. Packaging runs this check and the [simulated runner tests](../../tests/test_spear_qa.py) through the offline suite.

| Profile | Owners | Cases |
| --- | --- | --- |
| baseline | All four standalones with SPEAR yielding | RCS, Network, IR |
| disabled | None | IR inactive |
| mixed | Built-in CEC and EW | Network, IR inactive |
| integrated | All four built-ins | CEC 03, ELINT, RCS, Network, IR |

The current plan runs eleven cases across four profiles. The historical nine-case runs below predate ELINT and CEC 03. The [ELINT layout retest](../EW/EPIC_3_ELINT.md#window-placement-retest-on-2026-12-13) and the [twelve CEC 03 checks](../CEC/PROGRESSIVE_CEC_QA.md#automated-cec-03) ran separately. The combined eleven-case run remains pending.

### Unattended matrix

Reserve Sea Power for the entire run and start with the game closed. From the SPEAR root on Windows, run

```powershell
python -B tools/run_qa_matrix.py
```

For a single integrated fixture, use `python -B tools/run_qa_matrix.py --case SPEAR-ELINT`. This stages only the requested mission, skips standalone comparison and writes `focused.json`. Replay it with `python -B tools/spear_qa.py replay dist/qa-<batch>/integrated integrated --case SPEAR-ELINT`. See [ELINT checks](../EW/EPIC_3_ELINT.md#automated-panel-check) for the limits of automated UI verification.

Use `--case SPEAR-CEC-03` for the [twelve progressive CEC checks](../CEC/PROGRESSIVE_CEC_QA.md#automated-cec-03), including native damage, repair, timed traces and EW measurements. Only the temporary bridge contains these controls.

The [matrix runner](../../tools/run_qa_matrix.py) creates a timestamped folder under `dist/qa-*`. Use `--batch <unique-name>` for a named run. It builds the package and development bridge, snapshots the files it will change, stages the selected fixtures and switches profiles. Each profile gets a fresh SeaPowerAgyMCP launch. The runner checks the process, mission and ownership, executes the matching cases through `run_qa.ps1`, then closes the QA session. It compares the four profiles and writes `matrix.json` only after verified restoration. Inspect the screenshots separately.

The default setup uses this machine’s local SPEAR and SP_DynamicRCS installations, registered dependencies 3835527459 (Keel) and 3737267013, and a configured standalone RCS DebugLogging key. Supply the existing standalone fixtures under `dist/standalone-baseline/SPEAR-QA-Baseline-{IR,CEC,EW}`, each with its DLL and `_info.ini`. These local inputs stay outside Git and the package. Override locations with `--game`, `--repo` (SeaPowerAgyMCP) or `--baseline`. The runner prefers PowerShell 7 and the Stage 3 MCP server for process control.

On a failed case the runner stops and attempts restoration. If the process or mission changed, it leaves the session alone. A pending `dist/qa-pending.json` blocks another run. Preserve the batch folder and pending file. After verifying that Sea Power is closed, recover with

```powershell
python -B tools/run_qa_matrix.py --recover
```

Use the same `--game` override if supplied. Recovery verifies backup hashes before restoring, keeps the temporary baseline folders with the evidence and records completion in `restored.json`. A restored batch can still contain failed tests.

### Dedicated live session

The existing QA bridge discovers IR and EW by DLL name. Run `scripts/build-qa-bridge.ps1` to build a temporary bridge that finds the active implementation inside SPEAR as well as the standalone assemblies. It builds into `dist/qa-bridge-*`. Keep that bridge under the BepInEx development plugin directory while testing and keep it out of the SPEAR distribution.

1. Back up the local mod, bridge, config, missions and load order. Install the current local package under `StreamingAssets/SPEAR`, stage the [paired INIs](../../tests/qa/) under `StreamingAssets/user/missions` and enable RCS DebugLogging for both RCS owners. Use a fresh game process at the main menu for each profile. Leave the Seeker prototype off.
2. Run one profile per restart, for example `python tools/spear_qa.py live integrated --batch build01`. Repeat with the other profile names and the same batch name. The wrapper checks the installed DLL and staged fixture hashes, verifies startup ownership and calls the sibling SeaPowerAgyMCP runner with `-File` and `-NoLaunch`. It reads status, IR and network evidence through the same local QA bridge. It leaves the final fixture paused. It never installs mods, switches profiles or launches the game.
3. Review `dist/qa-build01/<profile>/`. A nonzero runner exit stops the profile. Preserve failed evidence and use a new batch name for a clean run. Check screenshot contents manually. The automated check verifies file presence and size. Case FPS is a smoke check. Use the [benchmark procedure](PERFORMANCE_BENCHMARK.md) for timed comparisons.
4. Run `python tools/spear_qa.py compare dist/qa-build01` offline. This requires all four profiles on the same staged DLL, checks IR availability and catalog status, participant names and peers, and compares the RCS records by aircraft and loadout. Restore the original files and load order after QA.

For a single profile, use `python tools/spear_qa.py replay dist/qa-build01/integrated integrated`. Older archives without `inputs.json` can check saved reports, logs and supplemental evidence only. They cannot prove build identity or qualify for matrix comparison.

### Live verification on 2026-12-12

All nine cases passed on game source `127fdae`, Release DLL SHA-256 `6548FC6355045B580D02085A2315BA62B3BF5DE74C66B4665DA89F292FD96E27`. Local evidence is under `dist/qa-127fdae`. The first baseline invocation stopped before mission load because Windows PowerShell blocked the runner. The wrapper now prefers PowerShell 7 when available. A disabled-profile preflight also exposed a delay between the main menu and pillar registration. The wrapper waits up to 30 seconds for ownership logs and checks the session during that wait.

| Profile | RCS FPS | Network FPS | IR FPS |
| --- | ---: | ---: | ---: |
| Baseline | 122.1 | 119.4 | 107.6 |
| Disabled | — | — | 113.6 |
| Mixed | — | 94.9 | 131.2 |
| Integrated | 112.1 | 119.0 | 124.0 |

These are individual case readings. All five RCS records matched the baseline. Both active IR profiles returned Listed for P-8A and NoEntry for SH-60B. Both inactive profiles returned Unavailable. Each network run verified all three participants and both peers per participant. Integrated RCS, IR, CEC and EW registered 17, 18, 31 and 65 methods with zero patch errors. All nine screenshots showed the expected fixture views, including the EW tab in the network cases. The existing BepInEx Unity log writer error recurred across profiles. The output logs remained readable.

The QA process was closed and all 18 backed-up file states were verified after restoration. Temporary standalone folders were removed from the game directory.

The subsequent unattended run `dist/qa-auto2-127fdae` passed all nine cases with four distinct process IDs on the same DLL. All nine screenshots were reviewed. Independent hash and absence checks confirmed the 18 original file states, no pending recovery marker and no temporary baseline mods in the game. The first unattended attempt stopped before the first case because the primary log lacked ownership evidence after Steam relaunched the process. It restored all 18 states. If this recurs, inspect the numbered BepInEx logs and rerun with a fresh batch name. The runner requires a fresh primary log.

### Extending coverage

Add a matching JSON and INI in `tests/qa` and register the case in the matrix. Use `requires` for dependencies and `check` for supplemental evidence. Choose `runner` for cases fully asserted by SeaPowerAgyMCP. Add a check and a failing test for new evidence types. Validate new actions against the runner before adding them to the supported set. Update the expected test matrix when coverage changes. Keep prototypes in the separate list. Manual UI acceptance and the [passive intercept checks](../EW/ESM_MANUAL_TEST.md) remain separate.
