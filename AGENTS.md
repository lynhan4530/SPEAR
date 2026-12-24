# SPEAR contributor guide

SPEAR is the primary repo for the *Sea Power* all-in-one (AIO) mod (`SPEAR.Game.dll`: RCS, IR, CEC, EW, plus Stage 2 Radar & Seeker). Start fixes/features here unless the user explicitly targets a standalone checkout.

## Start Lean (Token & Context Discipline)

1. Work from `G:\Project\SPEAR`. Check `git status --short`; preserve existing edits, untracked files, and dropped docs.
2. **Do not** read `docs/internal/Shared/SPEAR_VISION_AND_ARCHITECTURE.md`, `CHANGELOG.md`, `docs/internal/Shared/CHANGELOG_ARCHIVE.md`, or `Standalone/` snapshots on startup—open them only when the task needs scope, history, or legacy comparison.
3. Locate the affected pillar in the table below. Check only the specific source, data, doc, or test files relevant to the task—do **not** recursively read entire doc folders.
4. **Search before reading large files.** Never read `CecDataTables.g.cs` (415 KB) whole; grep first and read targeted line ranges for large files (`EwUnitStatusTabPatch.cs`, `CecCapability.cs`, `CecExternalProfileLoader.cs`, `EwUnitStateManager.cs`, `EwRacetrackManager.cs`, `EwMultiPodAndSurgeManager.cs`, `DynamicRcsManager.cs`, `PHASE_3_TRACKING_AND_UI.md`).
5. **Strict real-world realism & pushback:** Always enforce verified real-world naval/military physics and historical doctrine across SPEAR and standalone mods (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `Guns`, `CIC`). Push back upfront with the technical/historical reason if a request contradicts real capabilities (e.g., OTH Forward Pass for Home-All-The-Way SARH like SM-1); verify against public sources if unsure, and discuss gameplay compromises only if the user explicitly asks for an opt-in exception.

## Modules

Paths relative to SPEAR; standalone checkouts relative to `G:\Project\`.

| Pillar / Docs | Live source | Data & entry points | Standalone |
| --- | --- | --- | --- |
| [RCS](docs/internal/RCS/README.md) | [SPEAR.RCS](src/SPEAR.RCS/) | [RCS CSVs](data/rcs_tables/), `Core/RcsTables.cs`, `DynamicRcsPlugin.cs` | `SP_DynamicRCS` |
| [IR](docs/internal/IR/README.md) | [SPEAR.IR](src/SPEAR.IR/) | [Thermal catalogs](src/SPEAR.IR/Thermal/), `DynamicIrPlugin.cs` | `DynamicIR` |
| [CEC](docs/internal/CEC/README.md) | [SPEAR.CEC](src/SPEAR.CEC/) | `CecDataTables.g.cs`, `CecExternalProfileLoader.cs`, `CecPlugin.cs` | `CEC_mod` |
| [EW](docs/internal/EW/README.md) | [SPEAR.EW](src/SPEAR.EW/) | [EW CSVs](data/ew_tables/), `Data/EwTableDatabase.cs`, `EwPlugin.cs` | `DynamicEW` |
| [Radar](docs/internal/Radar/README.md) | [SPEAR.Radar](src/SPEAR.Radar/) | [Radar CSVs](data/radar_tables/), `RadarPlugin.cs`, `RadarProfileCatalog.cs` | *(SPEAR-only)* |
| [Seeker](docs/internal/Seeker/README.md) | [SPEAR.Seeker](src/SPEAR.Seeker/) | [Seeker CSVs](data/seeker_tables/), `SeekerPlugin.cs` | *(SPEAR-only)* |

Data sources (treat `dist/`, `bin/`, `obj/` as generated; leave vanilla/Workshop files untouched):
- **RCS:** loose CSVs listed explicitly in [build-package.ps1](scripts/build-package.ps1) — keep list and loader in sync ([RCS integration](docs/internal/RCS/INTEGRATION.md)).
- **IR:** `ThermalProfileCatalog.cs` & `DircmEquipmentCatalog.cs` compiled into DLL.
- **CEC:** edit [data/cec_tables/](data/cec_tables/), then run `python tools/generate_cec_tables.py` (never hand-edit generated rows). Overrides template: [cec_profiles.template.ini](workshop/cec_profiles.template.ini).
- **EW:** CSVs embedded via [SPEAR.Game.csproj](src/SPEAR.Game/SPEAR.Game.csproj); rebuild after edits.

Cross-pillar/AIO notes: [AIO_INTEGRATION.md](docs/internal/Shared/AIO_INTEGRATION.md) | Docs index: [docs/README.md](docs/README.md) (player guides live on the [GitHub Wiki](https://github.com/lynhan4530/SPEAR/wiki); internal specs stay in `docs/internal/<Pillar>/`; see [documentation skill](.agents/skills/documentation/SKILL.md)). For dual-edition fixes, port cleanly to the sibling checkout without bulk-overwriting SPEAR adaptations.

## Runtime & Architecture Rules

- **Core:** [SPEAR.Core](src/SPEAR.Core/) holds game-independent classification, math, shared per-tick caches, and `CrewSkill.cs` (`CrewSkillTier`, `CrewSnapshot`, `CrewSkillMath`).
- **Host:** [SPEAR.Game](src/SPEAR.Game/) (`SpearPlugin.cs`, `CompanionLoaders.cs`, `PillarHooks.cs`, `PillarSettings.cs`, `PillarMenu.cs`, `CrewAdapter.cs` for all `ObjectBase._crew`/`ReactionTime` reads; see [CREW_SKILL.md](docs/internal/Shared/CREW_SKILL.md)).
- **Unified engine:** Call directly across subsystems in C#. Do **not** add artificial reflection bridges, per-milestone config toggles, or disabled-pillar fallbacks in new work. (Legacy Stage 1 switches remain until cleanup.)
- **Domain naming only:** Never use `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, config keys, log tags, or UI labels — name by domain capability. Enforced by `.\scripts\test-offline.ps1`.
- **No new ExtendedGuidance support:** Leave existing Stage 1 EG bridges untouched; do **not** add EG compatibility in new features, Radar, Seeker, Guns, or CIC.
- **Roadmap scope:** Stage 1 = RCS/IR/CEC/EW AIO; Stage 2 = Radar/Seeker (opt-in prototype off by default); Stage 3 = EW warnings + Guns + CIC (honor native OODA difficulty); Stage 4 = All-pillar native Unit Reference stat cards; Stage 5 = Sonar & underwater ASW realism (`SPEAR.Sonar`). Record scope changes in the blueprint, player-visible changes in `CHANGELOG.md`.
- **Platform:** Unity 2022.3 Mono, .NET Standard 2.1, BepInEx 5.4.21, Harmony 2.2, Keel. Check symbols against `.game-ref/Seapower-Scripts/` before invoking `ilspycmd` (refresh with [sync-game-ref.ps1](scripts/sync-game-ref.ps1)). Keep hot loops main-thread, allocation-free, no LINQ/closures/per-frame raycasts.
- **UI/Config:** **F10 → SPEAR** or **Ctrl+Shift+F8**; config at `BepInEx/config/com.spear.seapower.cfg`. Check existing window IDs and menu slots.

## Multi-agent / Codex

- Give each agent its own branch + `git worktree`. Never edit the same working tree concurrently.
- Pillar lanes: `src/SPEAR.<Pillar>/`, `data/<pillar>_tables/`, `tests/SPEAR.<Pillar>.Tests/`, `docs/internal/<Pillar>/`. Shared files (`src/SPEAR.Core/`, `src/SPEAR.Game/`, `CHANGELOG.md`, `docs/internal/Shared/SPEAR_VISION_AND_ARCHITECTURE.md`, `AGENTS.md`, `scripts/`) belong to the integrator.
- Write a brief (scope, exact files, non-goals) before delegating; use [codex-dispatch.ps1](scripts/codex-dispatch.ps1) and [codex-handoff](.agents/skills/codex-handoff/SKILL.md). Review `git diff` before merging.

## Branch & Pull Request Workflow

- **Always branch for new implementations:** Create a dedicated feature/fix branch off `main` before committing any new implementation (never commit or push new implementations directly to `main`).
- **Always finish via Pull Request — wait for manual QA approval before merging:** Push the branch and open a GitHub pull request (`gh pr create`) with a concise summary and verification notes. Do **not** run `gh pr merge` or delete the branch unless the user confirms manual QA passed — only merge without manual QA if the user specifically says to.
- **4-digit version check on PR merge:** Follow [.agents/rules/versioning.md](.agents/rules/versioning.md) (`MAJOR.MINOR.PATCH.COSMETIC`; canonical constant in `src/SPEAR.Game/SpearPlugin.cs`).
- **GitHub Project / Issue / Milestone triage:** Follow [.agents/rules/project-management.md](.agents/rules/project-management.md) for intake, milestones, labels, Kanban transitions, and releases ([Project #4](https://github.com/users/lynhan4530/projects/4)).
- **Game-branch targeting (`default` vs `[stable]`):** Follow [.agents/rules/game-branches.md](.agents/rules/game-branches.md) — `main` targets Sea Power `[stable]` (`0.9.3-261216b+`, `.game-ref/stable/Seapower-Scripts/`); `release/default-0.9.3` is frozen. No `if (default) else (beta)` in feature code.

## Build, Verify & Deploy

Scale checks to the change size—avoid repeated full audits/packages on small sequential edits:
- **Docs only:** check links, paths, and diff.
- **Small / contained fix:** run only the targeted suite (e.g., `dotnet run --project .\tests\SPEAR.Core.Tests -c Release` or the affected pillar test), and batch builds/deploys at the end of the edit batch.
- **Non-trivial feature / release batch:** run `.\scripts\test-offline.ps1` (or `.\scripts\build-package.ps1` solo, never concurrently with another `.NET` test run), perform layered forensic passes (math/units/bounds, lifecycle/resets/toggles/UI IDs, Harmony signatures vs `.game-ref/Seapower-Scripts/`, generated CSVs/missions), add regression tests, and record invariants in the pillar spec.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\sync-game-ref.ps1  # refresh game decompile
dotnet run --project .\tests\SPEAR.Core.Tests -c Release                        # fast Core offline checks
.\scripts\test-offline.ps1                                                      # CEC gen check + all offline suites
.\scripts\build-package.ps1                                                     # release build + checks + dist\SPEAR
```

- **Local auto-deploy (after building a fix/feature):** copy `dist\SPEAR\SPEAR.Game.dll` → `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\SPEAR\SPEAR.Game.dll` (report if locked), and any created/updated `tests/manual/*.ini` → `...\StreamingAssets\user\missions\`.
- **Manual QA deliverables:** see [sea-power-manual-qa](.agents/skills/sea-power-manual-qa/SKILL.md).
- **Live / Automation QA (batched per milestone, not per commit):** see [spear-live-qa](.agents/skills/spear-live-qa/SKILL.md) and [AIO_INTEGRATION.md](docs/internal/Shared/AIO_INTEGRATION.md#verify).

## Where to Save New /learn Items

- Do not append narrow bug-fix lessons or multi-step checklists into `AGENTS.md`—keep it for repo-wide routing and core invariants only.
- Pillar-specific invariants/pitfalls (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`) belong in the relevant `docs/internal/<Pillar>/` spec or as a separate `.md` file in `.agents/rules/` with `trigger: model_decision`.
- Repeatable multi-step workflows / QA deliverables belong in an existing skill under `.agents/skills/` (or `C:\Users\lynha\.gemini\config\skills\` if shared across standalone mods) rather than creating duplicates.
