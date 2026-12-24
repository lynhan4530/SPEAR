---
trigger: model_decision
description: Apply when creating, triaging, labeling, moving, or closing GitHub Issues, PRs, Milestones, Releases, or Kanban cards on SPEAR Roadmap & Kanban (Project #4).
---

# SPEAR GitHub Project Management & Triage Rules

Applies to `lynhan4530/SPEAR` and **SPEAR Roadmap & Kanban** (`https://github.com/users/lynhan4530/projects/4`).

## 1. Intake — Where New Ideas, Bugs & Feedback Go

| Source / Type | Destination | Entry Rule |
| --- | --- | --- |
| Quick player chat, loadout tips, "is this a bug?" | **Steam Workshop Discussions** | Keep Steam as the player lobby; do not mirror every casual comment into GitHub Issues. |
| Verified bug, crash, or exception | GitHub Issue (**`Bug Report`** form) | Include SPEAR version, enabled modules, repro steps, and relevant `BepInEx\LogOutput.log` lines. |
| Wrong radar band, RCS/IR, datalink, or doctrine | GitHub Issue (**`Realism / Sensor & Platform Data Fix`** form) | Must cite verifiable public sources before moving to `Ready`. |
| Third-party mod conflict | GitHub Issue (**`Mod Compatibility Report`** form) | Include conflicting mod link and enabled SPEAR modules. |
| New feature / mechanic idea | **Realism check first** → **`Feature Request`** form | Enforce real-world physics/doctrine upfront; push back on ahistorical requests and only add approved ideas to the board. |
| Detailed physics/engineering spec | **`docs/internal/<Pillar>/`** + link from Issue | Issues track *scope & status*; docs hold the *math & spec*. Do not duplicate full specs inside Issues. |

- **Single source of truth:** Keep `docs/internal/Shared/SPEAR_VISION_AND_ARCHITECTURE.md` for architecture, pillar boundaries, and high-level policy. Track **live task status** exclusively on GitHub Issues + Project #4.
- **Per-module `Enabled` toggles are permanent:** Do not file cleanup issues to remove them (players rely on them for big-battle performance).

## 2. Milestones (5 Active Buckets)

| Item Type / Pillar Scope | Milestone | Kanban `Stage` Field |
| --- | --- | --- |
| Bug fixes, compat guards, perf, Workshop UX, docs, CI, templates, toggle changes | **#1** `0.25.x - Maintenance & Fixes` | `Maintenance` |
| `SPEAR.Guns` / CIWS, plus deferred `SPEAR.EW` radial RWR scope | **#2** `Stage 3 - Guns & CIWS` | `Stage 3 - Guns/CIC` |
| Native `Museum*Entry` encyclopedia stat cards & live Sensor Info unification | **#3** `Stage 4 - Unit Reference Stat Cards` | `Stage 4 - Stat Cards` |
| `SPEAR.Sonar`, torpedo seekers, acoustic CMs, towed arrays, MAD/sonobuoys | **#4** `Stage 5 - Sonar & Underwater ASW` | `Stage 5 - Sonar` |
| `AI`, `BMD`, `Damage`, `AirOps`, or deep future upgrades to `CEC`/`EW`/`Radar`/`Seeker`/`IR` | **#5** `Future Pillars & Deep Upgrades` | `Future Pillars` |

- **Regression tie-breaker:** Any bug or regression in a currently shipped pillar belongs in **#1 (`0.25.x - Maintenance & Fixes`)**, not its original stage milestone.

## 3. Labels & Project #4 Custom Fields

Every card on Project #4 gets **one `pillar:*` label**, **one `priority:*` label**, a **Milestone**, and matching single-select fields (`Pillar`, `Priority`, `Stage`, `Status`):

- **`P0 - Bug/Blocker`** (`priority:p0`): crashes, broken saves, hard conflicts, or busted core mechanics — jumps to the top of `Ready` / `In Progress`.
- **`P1 - Next`** (`priority:p1`): active milestone work or high-value player-requested fixes queued next.
- **`P2 - Planned`** (`priority:p2`): approved work for the current or upcoming stage, not urgent.
- **`P3 - Later`** (`priority:p3`): future pillars (`Sonar`, `AI`, `BMD`, `Damage`, `AirOps`) or nice-to-have polish.

Keep `Phase*` / `Stage*` / `Bucket*` naming strictly inside GitHub milestones, board fields, issues, and internal docs — never in C# identifiers, config keys, log tags, or UI labels.

## 4. Kanban Column Transitions (`Status`)

| Column | Entry Criteria | Owner |
| --- | --- | --- |
| **`Backlog`** | Approved issue, not yet scoped for immediate coding | Maintainer / agent on intake |
| **`Ready`** | Scope, files, realism basis, and acceptance criteria are clear | Maintainer (or agent when explicitly queued) |
| **`In Progress`** | Active feature/fix branch exists | Agent / dev when branching |
| **`Manual QA / PR`** | PR is open (use `Fixes #N` / `Closes #N`); awaiting review, CI, and manual QA | Agent when opening PR |
| **`Done`** | Merged into `main` (linked issue closed and temp worktree removed) | Agent / maintainer on merge |

- **No duplicate cards:** When a PR implements an existing Issue, move the **Issue card** through `In Progress` → `Manual QA / PR` → `Done` rather than adding a second card for the PR. Add a PR as its own card only for standalone hotfix/docs PRs with no Issue.
- **Never move a card to `Done` before merge to `main`**, even if offline tests pass.

## 5. Releases & Milestone Rollover

- Follow [versioning.md](versioning.md) (`MAJOR.MINOR.PATCH.COSMETIC` in `src/SPEAR.Game/SpearPlugin.cs`).
- Cut GitHub Releases (`vM.m.p.c`) at meaningful player-facing milestones (e.g., Workshop DLL updates), not on every pure `COSMETIC` docs/CI PR.
- When a stage milestone reaches 100% closed, publish/update the release, close the milestone, and promote the next stage's issues from `Backlog` / `P3` → `Ready` / `P1`.
