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

Use a **3-tier depth model** so quick browsers get instant answers while players who click deeper get a full, engaging explanation:

- **Tier 1 — Landing Page (`README.md`, `docs/README.md`):** Scannable in 30–60 seconds. Tables, 3-step install, hotkeys, and links.
- **Tier 2 — Pillar Overview (`docs/guides/<pillar>.md`):** Short **1-line feature bullets** linking to each deep-dive page, plus quick controls and a bottom `Technical Reference` link.
- **Tier 3 — Feature Deep Dive (`docs/guides/<pillar>/<feature>.md`):** A full, **essay-style player manual** written in engaging, plain English. Do **not** reduce deep dives to bare bullet lists. Structure each deep dive with:
  1. **The Problem / Why It Exists** — What happens in vanilla *Sea Power* and why SPEAR changes it.
  2. **How It Works** — Clear narrative prose backed by concrete in-game examples, numbers/tables, and space for screenshots (`<!-- Future screenshot: ... -->`).
  3. **Tactical Impact** — How this changes your decisions as a commander in-game (concrete tips & trade-offs).
  4. **In-Game Controls & What You'll See** — Menus, hotkeys, UI indicators, and optional settings.
  5. **Technical Reference** — One clean link at the bottom pointing to `docs/internal/...` for developers and AI agents.
- **No implementation dumps:** Keep C# class names, Harmony hooks, QA probe details, and raw code internals out of all three human tiers.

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
