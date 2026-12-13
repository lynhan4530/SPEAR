---
name: documentation
description: >-
  Use when creating, updating, reorganizing, or reviewing documentation in SPEAR,
  when writing user-facing GitHub READMEs or guides, or when separating human-readable
  docs from internal AI/developer reference specs.
---

# SPEAR Dual-Layer Documentation

## Overview

SPEAR separates documentation into two distinct audiences so GitHub readers can scan features in seconds while AI agents and maintainers keep exact technical specs without cluttering user docs.

**Never mix both audiences in the same file.**

## Layer Map

| Layer | Audience | Locations | Purpose |
| --- | --- | --- | --- |
| **Human / GitHub** | Players, modders, quick browsers | `README.md`, `docs/README.md`, `docs/guides/*.md` | What SPEAR does, how to install, hotkeys, in-game UI, quick troubleshooting |
| **Agent / Internal** | Antigravity, Codex, core maintainers | `AGENTS.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, `CHANGELOG.md`, `docs/internal/**` | Architecture, Harmony hooks, file ownership, QA matrix, design specs, `Standalone/` snapshots |

## Writing Rules

### 1. Human / GitHub Layer (`README.md`, `docs/guides/`)

Optimize for **60-second scanning on GitHub**:

- **Lead with value & action:** Start with what the feature does in-game and how the player uses it (menu path, hotkey, setting).
- **Per-pillar guides & human deep dives:** Each pillar has its own `docs/guides/<pillar>.md` listing features as **short 1-line bullets** that link to **human-readable deep-dive pages** in `docs/guides/<pillar>/<feature>.md` (never link a human feature bullet straight to a raw internal/QA task doc). Leave room for screenshots/images in `docs/guides/images/`.
- **Link to technical page:** Every human pillar overview and deep-dive page ends with a single compact **Technical Reference** link pointing to its corresponding `docs/internal/...` page for developers and AI agents.
- **Short paragraphs:** Maximum 2–3 lines per paragraph. Prefer bullet lists, numbered steps, and compact tables.
- **Plain language:** Define acronyms on first use (e.g., *RCS — Radar Cross Section*). Avoid internal C# class names, Harmony patch names, QA probe names, or build-script flags unless the page is specifically a build/dev guide.
- **Visual hierarchy:** Use clear `##` / `###` sections, bold UI labels (**F10 → SPEAR**), and GitHub alerts (`> [!NOTE]`, `> [!TIP]`) sparingly for important caveats.
- **No implementation dumps:** If a detail is only needed by developers or AI agents, put it in `docs/internal/` and link to it at the bottom under a single **Developer & Agent Reference** section.

### 2. Agent / Internal Layer (`docs/internal/`, `AGENTS.md`)

Optimize for **precision and zero ambiguity**:

- **Exact references:** Include exact file paths, class/method names, config keys, invariants, and test/QA commands.
- **Directory layout:**
  - `docs/internal/<Pillar>/` — Pillar specs, math/physics notes, manual/automated test plans, and `Standalone/` historical snapshots.
  - `docs/internal/Shared/` — Cross-pillar integration, benchmarks, and QA matrix docs.
  - `docs/internal/superpowers/` — Agent design specs and implementation plans.
- **Single source of truth:** Never copy-paste internal specs into `README.md` or `docs/guides/`. Link between layers instead.

## Workflow When Updating Docs

1. **Classify the change:**
   - Player-visible feature, hotkey, setting, or install change → update `README.md` or `docs/guides/<pillar-or-topic>.md`.
   - Internal architecture, hook, data schema, or QA change → update `docs/internal/<Pillar>/` (or `docs/internal/Shared/`).
   - Both → update each layer separately using its own style.
2. **Keep links valid:** When moving or renaming any doc, update links in `README.md`, `docs/README.md`, `AGENTS.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, and `scripts/codex-dispatch.ps1` if pillar doc roots change.
3. **Check on GitHub mental model:** Read your `README.md` or `docs/guides/` edit as a player who has never seen the C# code. If you have to know how the codebase works to understand a sentence, move that sentence to `docs/internal/`.

## Quick Checklist

- [ ] Human docs have no C# symbols, Harmony internals, or raw QA probe details.
- [ ] Paragraphs are ≤ 3 lines; steps and options use lists or tables.
- [ ] Internal specs live under `docs/internal/` and are linked from `AGENTS.md` / `docs/README.md`.
- [ ] All relative markdown links resolve cleanly.
