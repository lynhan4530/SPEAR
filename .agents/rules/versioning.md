---
trigger: model_decision
description: Apply when creating, reviewing, or merging pull requests, updating CHANGELOG.md, cutting releases/tags, or checking/bumping SPEAR's version number.
---

# SPEAR 4-Digit Versioning & PR-Merge Version Check

SPEAR uses a **4-digit per-merge version**: `MAJOR.MINOR.PATCH.COSMETIC`.

## Source of Truth
- **Code constant:** `src/SPEAR.Game/SpearPlugin.cs` → `internal const string Version = "M.m.p.c";`
  - Keep `src/SPEAR.Loader/SpearLoaderPlugin.cs` → `internal const string PluginVersion` synced to the exact same 4-digit version (see [game-branches.md](game-branches.md)).
  - BepInEx `[BepInPlugin]` requires numeric `System.Version` format (4 integers max; never add `-alpha`, `-beta`, or `-rc` suffixes).
- **Release history:** `CHANGELOG.md` and `docs/internal/Shared/CHANGELOG_ARCHIVE.md`.
- **Git tags:** `vM.m.p.c` on tagged release/milestone commits on `main`.

## Bump Rules (Always Classify by Actual Diff, Not Prefix Alone)
> Pitfall: `feat/workshop-branding-preview` (#21), `feat/workshop-description-banners` (#22), and `fix(workshop): ...` used `feat/`/`fix/` prefixes but only changed Workshop branding/text — those are **4th-digit `COSMETIC`** bumps, not `MINOR` or `PATCH`.

| Actual Diff / Scope | Digit to Bump | Reset Rule | Examples |
| --- | --- | --- | --- |
| Post-1.0 breaking architecture/config overhaul (or explicit `0.x` → `1.0.0.0` milestone by maintainer) | **1st (`MAJOR`)** `+1.0.0.0` | Reset `MINOR`, `PATCH`, `COSMETIC` → `0` | Removing legacy switches/config migration |
| New pillar, new player-visible mechanic/feature, or major subsystem overhaul | **2nd (`MINOR`)** `+0.1.0.0` | Reset `PATCH`, `COSMETIC` → `0` | New Radar/Seeker/EW/CIC/CEC phase, runtime dependency switch (AnchorChain→Keel) |
| Functional bug fix, compat guard, table/data audit, UI behavior fix, balance tweak, hotfix | **3rd (`PATCH`)** `+0.0.1.0` | Reset `COSMETIC` → `0` | DCM yield guard, CEC table fixes, F10 UI behavior fixes |
| Docs, specs, wiki, README, Workshop text/banners/logo/preview, license, CI, tests, QA sheets, agent rules/skills, non-behavioral chores | **4th (`COSMETIC`)** `+0.0.0.1` | — | `docs/*`, `ci/*`, `chore/*`, branding, wiki, manual test `.ini` |

If a single PR mixes categories, **highest impact wins** (e.g., feature + docs = `MINOR`, fix + docs = `PATCH`).

## How to Check Version on Every PR / Merge
1. Read `Version` in `src/SPEAR.Game/SpearPlugin.cs` (treat legacy 3-digit `0.3.0` as `0.3.0.0`).
2. Check latest git tag: `git tag --sort=-creatordate -n1`.
3. Inspect commits since the last version bump or tag: `git log --first-parent --reverse --format="%h | %ad | %s" --date=short <ref>..HEAD`.
4. Check the PR's actual diff (`git diff --stat origin/main...HEAD`) and classify each uncounted merge/commit using the table above, resetting lower digits on higher bumps.
5. **Report in the PR summary / merge handoff:**
   - Current `SpearPlugin.Version` (and latest tag, if any)
   - This PR's bump tier (`MAJOR` / `MINOR` / `PATCH` / `COSMETIC`) and reason
   - Exact target version (`M.m.p.c`)
6. **When to edit `SpearPlugin.cs` (and `SpearLoaderPlugin.cs`):**
   - **Code PRs (`MAJOR` / `MINOR` / `PATCH`):** Update `SpearPlugin.Version` and `SpearLoaderPlugin.PluginVersion` directly in the PR (catching up any preceding unapplied `COSMETIC` bumps if needed, though note `MINOR`/`PATCH` resets `COSMETIC` to `0`).
   - **Pure docs / cosmetic PRs (`COSMETIC`):** **Do not** touch `SpearPlugin.cs` or `SpearLoaderPlugin.cs` (aligned with the Steam Workshop DLL rule so docs/branding PRs never force a DLL rebuild/re-upload). Track and report the `COSMETIC` increment in the PR summary/docs/tags and catch up on the next code PR or release.
   - **Dual-branch bugfix policy:** Player-facing bugfixes must update **both** `main` (`SPEAR.stable.bin`) and `release/default-0.9.3` (`SPEAR.default.bin`) and be packaged via `.\scripts\build-package.ps1 -RebuildDefault` before publishing to Steam Workshop (see [game-branches.md](game-branches.md)).
7. **Parallel PR merge race:** Whoever merges to the target branch (`main`, or `release/default-0.9.3` on backports) first keeps their version number. Any PR still open behind `origin/<branch>` must rebase/merge `origin/<branch>`, recalculate its bump on top of the new `SpearPlugin.Version` (and resolve `CHANGELOG.md`), sync `SpearLoaderPlugin.PluginVersion`, and push before merging.

## Baseline Reference
- `6810ad5` (2026-12-12) = `0.3.0.0` (Stage 1 four-mod AIO baseline).
- `20f2e3e` (2026-12-24) = `0.25.3.2` (baseline catch-up commit for `SpearPlugin.Version` across 22 `MINOR`, trailing `PATCH`, and `COSMETIC` commits).
