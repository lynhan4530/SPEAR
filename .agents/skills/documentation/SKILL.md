---
name: documentation
description: Use when creating, updating, reorganizing, or reviewing documentation in SPEAR, when writing user-facing GitHub Wiki guides or READMEs, or when separating human-readable docs from internal AI/developer reference specs.
---
# SPEAR Dual-Layer Documentation

## Overview

SPEAR separates documentation into two distinct audiences so GitHub readers and Steam Workshop players can scan features cleanly on the **GitHub Wiki**, while AI agents and maintainers keep exact technical specs in `docs/internal/` without cluttering the repository or user docs.

**Never mix both audiences in the same file.**

## Layer Map

| Layer | Audience | Locations | Purpose |
| --- | --- | --- | --- |
| **Human / GitHub** | Players, modders, quick browsers | `README.md`, `docs/README.md`, **[GitHub Wiki](https://github.com/lynhan4530/SPEAR/wiki)** (`SPEAR.wiki.git`) | What SPEAR does, how to install, hotkeys, in-game UI, deep-dive player manuals, quick troubleshooting |
| **Agent / Internal** | Antigravity, Codex, core maintainers | `AGENTS.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, `CHANGELOG.md`, `docs/internal/**` | Architecture, Harmony hooks, file ownership, QA matrix, design specs, `Standalone/` snapshots |

## Writing Rules

### 1. Human / GitHub Layer (`README.md`, GitHub Wiki)

Use a **3-tier, 1-to-1 depth model** so newcomers who know nothing about *Sea Power* or SPEAR can understand every feature completely:

- **Tier 1 — Landing Page (`README.md`, Wiki `Home.md`):** Scannable in 30–60 seconds. Tables, 3-step install, hotkeys, and links.
- **Tier 2 — Pillar Overview (Wiki `<Pillar>.md`, e.g. `Radar.md`, `DynamicRCS.md`):** Short **1-line feature bullets** where **each bullet links to its own dedicated deep-dive page** (**N bullets = N distinct pages** — never bundle multiple feature bullets onto one shared page with anchors), plus quick controls and a bottom `Technical Reference` link.
- **Tier 3 — Feature Deep Dive (Wiki `<Pillar>-<Feature>.md`, e.g. `RCS-External-Stores-and-Loadouts.md`):** One full, accessible **player manual per feature** written in plain English for someone new to both naval physics and the mod. Follow this required structure:
  1. **Why This Exists (What Vanilla *Sea Power* Does)** — Explicitly describe how vanilla *Sea Power* behaves (or what it skips/simplifies) and why SPEAR replaces or extends it.
  2. **How It Works in the Real World** — Plain-English explanation of the real-world physics, engineering, or military doctrine.
  3. **The Math Behind It** — The **actual** formulas, scaling curves, thresholds, or lookup tables SPEAR applies (verified from live code/specs — never invented), plus a worked numeric example. Label any gameplay estimate clearly as a `[Gameplay Estimate]`.
  4. **What to Expect In-Game** — Player expectations, tactical trade-offs, UI/HUD indicators, hotkeys, and optional settings.
  5. **In-Game Screenshots** — Placeholder block describing the exact screenshot(s) to capture later (e.g., `<!-- Screenshot placeholder: ... -->` plus a visible caption line so players know screenshots are planned).
  6. **Further Details** *(optional as needed)* — Era comparison tables, edge cases, modder overrides, or troubleshooting.
  7. **Technical Reference** — One clean link at the bottom pointing to `https://github.com/lynhan4530/SPEAR/blob/main/docs/internal/...` for developers and AI agents.
- **No implementation dumps:** Keep C# class names, Harmony hooks, QA probe details, and raw code internals out of all three human tiers.
- **Wiki link format:** Use flat Wiki page slugs (`[Label](Page-Name)` or `[Label](Page-Name#anchor)`), keep `_Sidebar.md` and `Home.md` in sync whenever adding/renaming a page, and use full GitHub URLs (`https://github.com/lynhan4530/SPEAR/blob/main/...` or `tree/main/...`) when linking from the Wiki back into repository files.

### 2. Agent / Internal Layer (`docs/internal/`, `AGENTS.md`)

Optimize for **precision and zero ambiguity**:

- **Exact references:** Include exact file paths, class/method names, config keys, invariants, and test/QA commands.
- **Directory layout:**
  - `docs/internal/<Pillar>/` — Pillar specs, math/physics notes, manual/automated test plans, and `Standalone/` historical snapshots.
  - `docs/internal/Shared/` — Cross-pillar integration, benchmarks, and QA matrix docs.
  - `docs/internal/superpowers/` — Agent design specs and implementation plans.
- **Single source of truth:** Never copy-paste internal specs into `README.md` or the GitHub Wiki, and do **not** recreate `docs/guides/` inside the main repo. Link between layers instead.

## Workflow When Updating Docs

1. **Classify the change:**
   - Player-visible feature, hotkey, setting, or install change → update `README.md` and/or the matching dedicated page in `https://github.com/lynhan4530/SPEAR.wiki.git` (plus `_Sidebar.md` / `Home.md` if adding a page).
   - Internal architecture, hook, data schema, or QA change → update `docs/internal/<Pillar>/` (or `docs/internal/Shared/`).
   - Both → update each layer separately using its own style.
2. **Keep links valid:** When moving or renaming any doc or Wiki page, update links in `README.md`, `docs/README.md`, `AGENTS.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, and Wiki `_Sidebar.md` / `Home.md`.
3. **Check on GitHub mental model:** Read your `README.md` or Wiki edit as a player who has never seen the C# code. If you have to know how the codebase works to understand a sentence, move that sentence to `docs/internal/`.

## Quick Checklist

- [ ] Every bullet on a pillar overview page links to its own unique Wiki page (N bullets = N pages).
- [ ] Every feature page includes: Why This Exists (vs. vanilla), How It Works in the Real World, The Math Behind It, What to Expect In-Game, In-Game Screenshots placeholder, and Technical Reference link.
- [ ] Human docs live on the GitHub Wiki (no `docs/guides/` duplication) and have no C# symbols, Harmony internals, or raw QA probe details.
- [ ] Paragraphs are concise; formulas and comparisons use clean math blocks or tables.
- [ ] Wiki `_Sidebar.md` and `Home.md` match all published pages, and all internal/external links resolve cleanly.
