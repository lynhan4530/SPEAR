# SPEAR contributor guide

SPEAR is the primary development repository for the four-mod *Sea Power* all-in-one (AIO) package. RCS, IR, CEC and EW are built into one `SPEAR.Game.dll`. Start fixes and features here unless the user specifically targets a standalone edition.

## Start a new chat

1. Work from the SPEAR root (`G:\Project\SPEAR` on this machine). Check `git status --short` and the relevant diffs. Preserve existing edits, untracked files and newly dropped documents.
2. Read the [blueprint](SPEAR_VISION_AND_ARCHITECTURE.md) for scope and the [changelog](CHANGELOG.md) for recent work. Check the current code and scripts before claiming a feature is implemented, tested, pushed or released.
3. Find the affected pillar below. Read its README and list its folder recursively, including new files that the README may not yet mention. Read the relevant design notes, data loaders and tests before editing. For work spanning pillars, check each affected folder and the [AIO integration notes](docs/internal/Shared/AIO_INTEGRATION.md).
4. Follow the current user request. Resolve routine questions from the tree. Ask when conflicting requirements would change the intended gameplay, edition or scope.
5. **Strict real-world realism & pushback:** Always enforce verified real-world naval/military physics and historical doctrine across SPEAR and standalone *Sea Power* mods (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `Guns`, `CIC`). Never blindly agree to or propose workarounds for unrealistic or ahistorical mechanics—whether from Workshop commenters or from the user. If a request contradicts real-world sensor, weapon, or datalink capabilities (e.g., OTH Forward Pass or Fire-on-Bearing for Home-All-The-Way SARH missiles like SM-1), push back upfront with the technical and historical reason first, verify against public sources when unsure, and only discuss gameplay compromises if the user explicitly asks for an opt-in or gameplay exception.

## Find a module

Paths are relative to SPEAR. Standalone checkout names are relative to `G:\Project\`.

| Pillar and docs | Live source | Data and entry points | Standalone checkout |
| --- | --- | --- | --- |
| [RCS](docs/internal/RCS/README.md) | [SPEAR.RCS](src/SPEAR.RCS/) | [RCS CSVs](data/rcs_tables/), `Core/RcsTables.cs`, `DynamicRcsPlugin.cs` | `SP_DynamicRCS` |
| [IR](docs/internal/IR/README.md) | [SPEAR.IR](src/SPEAR.IR/) | [Thermal catalogs](src/SPEAR.IR/Thermal/), `DynamicIrPlugin.cs` | `DynamicIR` |
| [CEC](docs/internal/CEC/README.md) | [SPEAR.CEC](src/SPEAR.CEC/) | `CecDataTables.g.cs`, `CecExternalProfileLoader.cs`, `CecPlugin.cs` | `CEC_mod` |
| [EW](docs/internal/EW/README.md) | [SPEAR.EW](src/SPEAR.EW/) | [EW CSVs](data/ew_tables/), `Data/EwTableDatabase.cs`, `EwPlugin.cs` | `DynamicEW` |
| [Radar](docs/internal/Radar/README.md) | [SPEAR.Radar](src/SPEAR.Radar/) | [Radar CSVs](data/radar_tables/), `RadarPlugin.cs`, `RadarProfileCatalog.cs` | *(SPEAR-only)* |
| [Seeker](docs/internal/Seeker/README.md) | [SPEAR.Seeker](src/SPEAR.Seeker/) | [Seeker CSVs](data/seeker_tables/), `SeekerPlugin.cs` | *(SPEAR-only)* |

Use sibling checkouts for standalone releases, hotfixes and comparison. If a fix is needed in both editions, port and verify it in both. Avoid overwriting SPEAR adaptations with a bulk copy. Check imported revisions in the AIO notes before comparing against newer standalone work.

### Where data comes from

- **RCS** ships loose CSVs for aircraft, stores, missiles and vessels. [The packaging script](scripts/build-package.ps1) lists them explicitly. Keep that list and the loader in sync. See [RCS integration](docs/internal/RCS/INTEGRATION.md).
- **IR** keeps its built-in profiles in `ThermalProfileCatalog.cs` and equipment entries in `DircmEquipmentCatalog.cs`. Both compile into the DLL.
- **CEC** uses [local CSVs](data/cec_tables/) and [the generator](tools/generate_cec_tables.py). Run `python tools/generate_cec_tables.py` after data edits and commit the generated source with the CSVs. Never hand-edit generated rows. The [profile template](workshop/cec_profiles.template.ini) illustrates optional mod overrides in `cec_profiles.ini` or `cec/*.ini`.
- **EW** embeds CSVs via [SPEAR.Game.csproj](src/SPEAR.Game/SPEAR.Game.csproj). Rebuild after edits. Check resource names against the loader.
- Treat `dist/`, `bin/` and `obj/` as generated output. Edit the sources above. Keep vanilla and Workshop content files untouched.

## Documentation and roadmap

Use the [docs index](docs/README.md) for human guides (`docs/guides/`) and internal specs (`docs/internal/`). New internal SPEAR notes belong directly in `docs/internal/<Pillar>/`. Link them from that pillar’s README. Keep Core, packaging and cross-pillar notes in [Shared](docs/internal/Shared/) and link from the affected pillars. Follow [the documentation skill](.agents/skills/documentation/SKILL.md) to keep GitHub-facing guides separate from internal agent specs.

Each built-in has a `Standalone/` snapshot. Look in `Standalone/docs/kb/` for background and in the snapshot root for historical plans and changelogs. EW phase plans live under `Standalone/Task/`. Preserve imported originals. Their build instructions, paths and feature claims may be outdated. Verify them against SPEAR. Files in documentation folders are references and do not feed the build.

- **Stage 1** covers the integrated RCS → IR → CEC → EW package. Preserve gameplay, settings and compatibility. Verify the full AIO with all standalone copies disabled.
- **Stage 2** brings [Radar](docs/internal/Radar/) and [Seeker](docs/internal/Seeker/) onto Core after the four-mod release. Keep the [prototype](docs/internal/Shared/RADAR_AND_SEEKER.md) opt-in and off by default.
- **Stage 3** extends EW with player warnings and adds [Guns](docs/internal/Guns/) and [CIC](docs/internal/CIC/). CIC must honor the game’s OODA difficulty settings.

Record accepted scope or rollout changes in the blueprint, player-visible changes in the changelog, and new paths or ownership changes here. Cite public sources for factual claims and label gameplay estimates.

## Shared code and runtime

- [SPEAR.Core](src/SPEAR.Core/) holds game-independent classification, activation, and shared crew-skill contract logic (`CrewSkill.cs`: `CrewSkillTier`, `CrewSnapshot`, `CrewSkillMath`). Keep shared per-tick environment and geometry caches here. Classify vanilla and Workshop content at load time.
- [SPEAR.Game](src/SPEAR.Game/) hosts game integration. Start with `SpearPlugin.cs` for startup, `CompanionLoaders.cs` for loader integration, `PillarHooks.cs` for patch registration, `PillarSettings.cs` for settings, `PillarMenu.cs` for UI, and `CrewAdapter.cs` for all native `ObjectBase._crew` / `ReactionTime` reads (see [shared crew skill contract](docs/internal/Shared/CREW_SKILL.md)). The game project compiles Core and pillar sources together.
- **Unified SPEAR engine:** Treat `RCS`, `IR`, `CEC`, `EW`, `Seeker`, `Radar`, `Guns`, and `CIC` as subsystems of **one unified `SPEAR.Game.dll` realism engine**. Share models in `SPEAR.Core` and call across subsystems directly in C# — do **not** introduce artificial reflection bridges, per-milestone config toggles, or fallback paths for disabled pillars in new work. Give each behavior one owner and coordinate shared hooks in the host. (Legacy Stage 1 top-level pillar switches and standalone-yield paths remain until a dedicated cleanup pass.)
- **Domain naming only (no phase/stage/epic/bucket labels in code):** *Phase*, *Stage*, *Epic*, and *Bucket* are roadmap and task-management labels only (allowed in docs, commit messages, and code comments). Never use `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# types, methods, fields, variables, enum members, config keys, log tags, or UI labels — always name by domain capability. Enforced automatically by `.\scripts\test-offline.ps1`.
- **No new ExtendedGuidance cross-mod support:** Leave existing Stage 1 ExtendedGuidance bridges already present in `SPEAR.RCS`, `SPEAR.IR`, `SPEAR.CEC`, and `SPEAR.EW` untouched, but do **not** add or maintain ExtendedGuidance compatibility in any new implementations (new features, Stage 2 `Radar`/`Seeker`, or Stage 3 `Guns`/`CIC`).
- Open **F10 → SPEAR** or **Ctrl+Shift+F8** for diagnostics and restart toggles. Settings live in `BepInEx/config/com.spear.seapower.cfg` under the game root. Standalone settings can seed initial values. Integrate player controls with native UI and check existing window IDs and menu slots.
- Target Unity 2022.3 Mono, .NET Standard 2.1, BepInEx 5.4.21, Harmony 2.2 and Keel. Verify symbols and fields against the local gitignored decompile in `.game-ref/Seapower-Scripts/` before invoking `ilspycmd` ad-hoc; refresh it after a game update with [sync-game-ref.ps1](scripts/sync-game-ref.ps1) (uses SHA-256 staleness check in `.game-ref/manifest.json`). Keep hot loops on the main thread and allocation-free. Reuse per-tick results and avoid LINQ, closures and per-frame raycasts.

## Multi-agent and Codex workflow

When running multiple agents or splitting work between Antigravity (architecture, cross-pillar review, integration) and Codex (scoped single-pillar implementation):

- **Isolated checkouts:** Give each active agent its own branch and `git worktree` (for example `G:\Project\SPEAR-ew`, `G:\Project\SPEAR-cec`, `G:\Project\SPEAR-radar`). Never let two agents edit the same working tree at once.
- **File-ownership lanes:** A pillar agent owns only `src/SPEAR.<Pillar>/`, `data/<pillar>_tables/`, `tests/SPEAR.<Pillar>.Tests/`, and `docs/internal/<Pillar>/`. Shared files (`src/SPEAR.Core/`, `src/SPEAR.Game/`, `CHANGELOG.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, `AGENTS.md`, `scripts/`) belong to the integrator on merge.
- **Task brief first:** Write a short scope, exact file list, and non-goals ("do not modify X") before delegating implementation, then review the resulting `git diff` before merging. Use [codex-dispatch.ps1](scripts/codex-dispatch.ps1) (defaults to standalone Codex CLI with `gpt-6.3-astra` / `high` reasoning) and the [codex-handoff skill](.agents/skills/codex-handoff/SKILL.md) to automate worktree creation, lane enforcement, and offline checks.
- **Offline first, batched live QA:** Keep feature implementation strictly on `.\scripts\test-offline.ps1`. Batch live / Automation QA once per milestone or right before merging a completed feature batch, rather than after every small commit.

## Build and verify

Run from the repository root in PowerShell. Choose the check that fits the change.

```powershell
# Sync local gitignored decompile of Seapower-Scripts.dll into .game-ref/ (no-op if unchanged)
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\sync-game-ref.ps1

# Offline Core checks only (.NET 8)
dotnet run --project .\tests\SPEAR.Core.Tests -c Release

# Check CEC generation and run Core, IR, EW and CEC suites (Python 3 and local game required)
.\scripts\test-offline.ps1

# Release build, all offline checks and local package in dist\SPEAR
.\scripts\build-package.ps1
```

The package script accepts `-GameDir`. Check the DLL, [Workshop metadata](workshop/_info.ini), CEC template and RCS tables before staging. Packaging does not publish the mod; after building a bug fix or new feature for local testing, automatically copy `dist\SPEAR\SPEAR.Game.dll` to `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\SPEAR\SPEAR.Game.dll` (reporting clearly if Sea Power currently locks the file), and copy any newly created or updated manual test missions (`tests/manual/*.ini`) into `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\`. Core checks alone do not verify pillar gameplay. For documentation-only work, check links, paths and the diff.

1. Finish the agreed implementation, then run **multiple layered forensic verification passes** until remaining findings are cosmetic-only: check (a) physics/math units and extreme inputs, (b) reload/lifecycle/config-toggle paths and overlay `WindowId`/hotkey uniqueness, (c) exact Harmony target signatures/parameter names against `.game-ref/Seapower-Scripts/` and cross-pillar priority order, and (d) generated CSVs/missions/templates against real vanilla & Workshop data. After **every** check/fix cycle, add regression assertions for each bug fixed, record new invariants in the pillar's implementation spec, and re-run `.\scripts\test-offline.ps1` (or `.\scripts\build-package.ps1` solo, never concurrently with another `.NET` test run) before handing off or moving to live QA. Batch live / Automation QA once per milestone or right before merging a completed feature batch—not after every small commit. Record the build under test and avoid stopping for approval between routine fixes and retests.
2. Use SeaPowerAgyMCP for live checks. Verify the QA connection and current mission before changing game state. If unavailable, report the blocker and continue offline work. Avoid desktop automation and preserve unrelated sessions.
3. Pair each [QA case](tests/qa/) with its matching mission INI and register it in the [profile matrix](tests/qa-matrix.json). Update the expected evidence and [regression tests](tests/test_spear_qa.py) alongside behavior changes. Run `python tools/spear_qa.py check` offline. Follow the [profile workflow](docs/internal/Shared/AIO_INTEGRATION.md#verify) for live QA. The wrapper uses SeaPowerAgyMCP’s `run_qa.ps1 -File`. Keep the Seeker prototype separate.
4. For IR/EW reports, see the [QA bridge instructions](docs/internal/Shared/AIO_INTEGRATION.md#verify) and [bridge build script](scripts/build-qa-bridge.ps1). The [ELINT probe](tools/ElintProbe.cs) and [CEC probe](tools/CecProbe.cs) belong only to the temporary QA bridge. Use `--case SPEAR-ELINT` or `--case SPEAR-CEC-03` for focused integrated checks. The [CEC runner](tools/cec_qa.py) records the [twelve progressive degradation cases](docs/internal/CEC/PROGRESSIVE_CEC_QA.md#automated-cec-03). Keep QA tools, bridge binaries, logs and backups outside the distribution.
5. With Sea Power reserved and closed, run `python -B tools/run_qa_matrix.py` for the [unattended matrix](docs/internal/Shared/AIO_INTEGRATION.md#unattended-matrix). It restarts between standalone, disabled, mixed and integrated profiles. Keep pending backups until restoration succeeds. Check logs for duplicate patches and errors, compare FPS under matching conditions, keep physics at or below 10× and inspect screenshots for UI changes.
6. Restore temporary QA config, load order and bridge changes. Report what changed, where players can find it, checks run, measured results and anything unverified. Distinguish local build, live verification and publication.
