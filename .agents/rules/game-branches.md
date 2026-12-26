---
trigger: model_decision
description: Apply when implementing features/fixes, checking game decompiles, building/packaging SPEAR, bumping versions, rebasing open PRs, or running live QA while Sea Power has diverging default and [stable] beta branches.
---

# Sea Power Game-Branch Targeting & Dual-Payload Workflow

SPEAR ships **one unified Steam Workshop package** (`3861854208`) via a version-agnostic loader (`src/SPEAR.Loader/`, deployed as `SPEAR.Game.dll`) that automatically picks `SPEAR.default.bin` or `SPEAR.stable.bin` at startup.

## Branch & Reference Map

| SPEAR Branch | Sea Power Branch / Build | Decompile Reference | Raw DLL Backup |
| --- | --- | --- | --- |
| `main` (active dev) | `[stable]` public beta (`0.9.3-261216b+`, `buildid 27444012`) | `.game-ref/stable/Seapower-Scripts/` | `.game-ref/bins/stable/Seapower-Scripts.dll` |
| `release/default-0.9.3` (frozen) | `default` public (`0.9.3-261116`, `buildid 26712472`) | `.game-ref/Seapower-Scripts/` | `.game-ref/bins/default/Seapower-Scripts.dll` |

- `feat/game-stable-port` is kept as a reference branch until `[stable]` promotes to Steam `default`.
- Frozen `default` payload for packaging lives at `.game-ref/bins/default/SPEAR.Game.default-0.9.3.dll` (all under gitignored `.game-ref/`).

## Core Rules

1. **No `if (default) else (beta)` in feature code.** Write features, fixes, and Harmony hooks cleanly against `main`'s target (`[stable]` / `.game-ref/stable/Seapower-Scripts/`). Dual-branch selection lives solely inside `src/SPEAR.Loader/SpearLoaderPlugin.cs`.
2. **Use `SPEAR.Core.EwDbCompat`** when reading vanilla `RadarParameters._jamResistanceDb` or `ECMParameters._jamEffectivenessDb` so SPEAR's normalized linear scales stay intact (never let finite high dB trigger the `>= 0.999f` immunity sentinel).
3. **Check which Steam branch is installed before building or running live QA.** `SPEAR.Game.csproj` compiles directly against Steam's live `Managed\` folder (with optional `-p:SeapowerScriptsDll=...` override for building `release/default-0.9.3`). Building `main` while Steam is on `default` will fail on `_jamResistanceDb`.
4. **Shared boundaries must stay compatible with both payloads:**
   - `src/SPEAR.Loader/` (keep reflection-only game API checks; do not reference branch-specific fields directly)
   - `scripts/build-package.ps1` (preserves `SPEAR.default.bin` + `SPEAR.stable.bin` alongside `rcs_tables/` and fails fast on embedded `[BepInPlugin]` version mismatches)
   - `data/rcs_tables/*.csv` schema and `BepInEx/config/com.spear.seapower.cfg` key names
5. **Keep version constants in sync:** Whenever bumping `SpearPlugin.Version` (`src/SPEAR.Game/SpearPlugin.cs`), update `SpearLoaderPlugin.PluginVersion` (`src/SPEAR.Loader/SpearLoaderPlugin.cs`) to the same 4-digit version.
6. **Watch staged vanilla flags on future `[stable]` updates:** `ChaffField.ClutterEnabled` and `Globals._realisticCountermeasures` are `false` in `0.9.3-261216b`; re-audit overlap with `ChaffCloudRegistry` / `PhysicalChaffPatch` if Triassic enables either.
7. **Dual-branch bugfix policy:** Whenever we fix a player-reported bug, **both `default` (`release/default-0.9.3` -> `SPEAR.default.bin`) and `[stable]` (`main` -> `SPEAR.stable.bin`) must be updated** before publishing to Steam Workshop so every player gets the fix regardless of Steam branch.

## Rebasing Open PRs onto `main`

- Rebase or merge `origin/main` into the PR branch.
- Audit every touched Harmony patch, reflection lookup, transpiler, and UI view model against `.game-ref/stable/Seapower-Scripts/` (not `.game-ref/Seapower-Scripts/`).
- Rebuild and verify on Steam `[stable]` (use Keel + SPEAR if unrelated Workshop mods stall on beta).
- For UI/Unit Reference PRs, verify `SensorInfoViewModel`, `UnitStatusViewModel` (new `Supplies` tab), and updated `Noesis.NoesisGUI.dll`.

## Backporting & Promotion

- **Bugfix sync to `default` (required before Workshop publish):** Cherry-pick/sync the fix onto `release/default-0.9.3` (including `SpearPlugin.Version` parity), then run:
  ```powershell
  .\scripts\build-package.ps1 -RebuildDefault
  ```
  This checks out `release/default-0.9.3` in a detached temp worktree, builds `SPEAR.Game.csproj` against `.game-ref/bins/default/Seapower-Scripts.dll` + Steam's other `Managed\` DLLs (**zero Steam branch switching**), refreshes `.game-ref/bins/default/SPEAR.Game.default-0.9.3.dll`, cleans up the temp worktree, and validates version parity across `SpearPlugin.Version`, `SpearLoaderPlugin.PluginVersion`, `SPEAR.stable.bin`, and `SPEAR.default.bin`.
- **When `[stable]` promotes to Steam `default`:** Retire `SPEAR.default.bin` (or swap in the new baseline), simplify `scripts/build-package.ps1` / `SPEAR.Loader`, and refresh `.game-ref/Seapower-Scripts/`.
