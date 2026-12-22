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

Use a **3-tier depth model** so quick browsers get instant answers while players who click deeper get a full, engaging explanation:

- **Tier 1 — Landing Page (`README.md`, Wiki `Home.md`):** Scannable in 30–60 seconds. Tables, 3-step install, hotkeys, and links.
- **Tier 2 — Pillar Overview (Wiki `<Pillar>.md`, e.g. `Radar.md`, `DynamicEW.md`):** Short **1-line feature bullets** linking to each deep-dive page, plus quick controls and a bottom `Technical Reference` link.
- **Tier 3 — Feature Deep Dive (Wiki `<Pillar>-<Feature>.md`, e.g. `Radar-Tracking-and-Sensor-Info.md`):** A full, **essay-style player manual** written in engaging, plain English. Do **not** reduce deep dives to bare bullet lists. Structure each deep dive with:
  1. **The Problem / Why It Exists** — What happens in vanilla *Sea Power* and why SPEAR changes it.
  2. **How It Works** — Clear narrative prose backed by concrete in-game examples, numbers/tables, and space for screenshots (`<!-- Future screenshot: ... -->`).
  3. **Tactical Impact** — How this changes your decisions as a commander in-game (concrete tips & trade-offs).
  4. **In-Game Controls & What You'll See** — Menus, hotkeys, UI indicators, and optional settings.
  5. **Technical Reference** — One clean link at the bottom pointing to `https://github.com/lynhan4530/SPEAR/blob/main/docs/internal/...` for developers and AI agents.
- **No implementation dumps:** Keep C# class names, Harmony hooks, QA probe details, and raw code internals out of all three human tiers.
- **Wiki link format:** Use flat Wiki page slugs (`[Label](Page-Name)` or `[Label](Page-Name#anchor)`), keep `_Sidebar.md` updated when adding/renaming a page, and use full GitHub URLs (`https://github.com/lynhan4530/SPEAR/blob/main/...` or `tree/main/...`) when linking from the Wiki back into repository files.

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
   - Player-visible feature, hotkey, setting, or install change → update `README.md` and/or the matching page in `https://github.com/lynhan4530/SPEAR.wiki.git` (plus `_Sidebar.md` / `Home.md` if adding a page).
   - Internal architecture, hook, data schema, or QA change → update `docs/internal/<Pillar>/` (or `docs/internal/Shared/`).
   - Both → update each layer separately using its own style.
2. **Keep links valid:** When moving or renaming any doc or Wiki page, update links in `README.md`, `docs/README.md`, `AGENTS.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, and Wiki `_Sidebar.md` / `Home.md`.
3. **Check on GitHub mental model:** Read your `README.md` or Wiki edit as a player who has never seen the C# code. If you have to know how the codebase works to understand a sentence, move that sentence to `docs/internal/`.

## Quick Checklist

- [ ] Human docs live on the GitHub Wiki (no `docs/guides/` duplication) and have no C# symbols, Harmony internals, or raw QA probe details.
- [ ] Paragraphs are ≤ 3 lines; steps and options use lists or tables.
- [ ] Internal specs live under `docs/internal/` and are linked from `AGENTS.md` / `docs/README.md`.
- [ ] Wiki `_Sidebar.md` matches all published pages, and all internal/external links resolve cleanly.
