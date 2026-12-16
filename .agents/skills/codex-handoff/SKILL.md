---
name: codex-handoff
description: >-
  Delegate scoped single-pillar SPEAR implementation to the local standalone Codex CLI
  (Astra 6.3 High) in an isolated git worktree, then audit the resulting diff and offline
  tests before integrating into main. Use when the user asks to hand off coding to Codex,
  dispatch a pillar task to Codex, or run the Antigravity-design to Codex-code workflow.
---

# SPEAR Antigravity → Codex Handoff Workflow

This workflow divides responsibilities cleanly to maximize code quality while conserving quotas across both Antigravity and Codex:

- **Antigravity (Architect / Integrator / Reviewer):** Defines scope, physics/doctrine rules, interfaces, and file-ownership lane with the user; audits Codex's `git diff`; handles shared files (`SPEAR.Core`, `SPEAR.Game`, `CHANGELOG.md`) and merging.
- **Codex CLI (`gpt-6.3-astra`, reasoning `high`):** Implements well-scoped single-pillar vertical slices in an isolated `git worktree` and runs offline tests only.

## Prerequisites

- Uses the standalone installed Codex CLI (`%LOCALAPPDATA%\Programs\OpenAI\Codex\bin\codex.exe` or `codex` on PATH). **Never** use or modify VS Code extension binaries.
- Dispatch helper: [codex-dispatch.ps1](../../../scripts/codex-dispatch.ps1)

## Procedure

### 1. Align on Design & Task Brief (with User)

Before dispatching Codex, agree on:
- Goal & exact gameplay/physics behavior
- Target pillar (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `Guns`, `CIC`, or `Custom` + explicit `-ExtraAllowedPaths`)
- Exact non-goals / forbidden files (e.g., do not touch `SPEAR.Game`, `SPEAR.Core`, or unrelated patches; do **not** add new *ExtendedGuidance* cross-mod compatibility — keep existing Stage 1 EG bridges untouched)
- Required offline unit tests / assertions

### 2. Write the 1-Page Task Brief

Write a concise markdown brief to a gitignored scratch path, e.g. `dist/codex-runs/<task>-brief.md`:
- Context & target files to read first
- Concrete requirements and acceptance criteria
- Explicit non-goals ("Do NOT modify ...")
- Offline test additions expected

### 3. Dispatch Codex in the Background (0 Antigravity Tokens While Coding)

Run [codex-dispatch.ps1](../../../scripts/codex-dispatch.ps1) in the background (`WaitMsBeforeAsync: 500`, `NotificationTimeoutSeconds: 600`), then end your turn without polling so the system wakes you when Codex finishes:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\codex-dispatch.ps1 `
  -TaskName "<short-slug>" `
  -Pillar "<RCS|IR|CEC|EW|Radar|Seeker|Guns|CIC>" `
  -BriefFile ".\dist\codex-runs\<task>-brief.md"
```

Defaults:
- `-Model gpt-6.3-astra`
- `-ReasoningEffort high`
- `-Sandbox workspace-write`
- Runs silently (all Codex output redirected to `codex-output.log` on disk; stdout prints only a 2-line summary) so verbose logs never bloat Antigravity's context window or quota.
- Runs `.\scripts\test-offline.ps1` automatically after Codex finishes and flags any out-of-lane file edits.
- Pass `-ExtraAllowedPaths @("tests/manual/...")` only when the agreed design explicitly permits extra files.
- Pass `-ReuseWorktree` for a follow-up fix pass on the same branch.

### 4. Review, Fallback & Gate

When the background task completes:
1. Read `summary.json`, `codex-last-message.md`, and `diff.patch` from the reported `dist\codex-runs\<task>-<timestamp>\` directory.
2. **Automatic Quota-Limit Fallback (Exit Code `42` / `status == "quota_exceeded"`):**
   - If Codex hits the 5-hour ChatGPT usage limit (`You've hit your usage limit` / `usage_limit_reached`), `codex-dispatch.ps1` skips redundant test runs, preserves all partial edits in the worktree, and exits with code **`42`**.
   - Antigravity immediately takes over in the existing `G:\Project\SPEAR-wt-<TaskName>` worktree: audit any partial files Codex already wrote, finish the remaining Task Brief items directly, run `.\scripts\test-offline.ps1`, and proceed to Step 5 without waiting for quota reset.
3. Otherwise check:
   - `codexExitCode == 0`
   - `outOfLaneFiles` is empty (revert or investigate any out-of-lane edits immediately)
   - `offlineTestsPassed == true`
4. Audit `diff.patch` for Unity/Harmony lifecycle bugs, null-safety on Workshop content, zero-GC hot-loop discipline, domain-only naming (no `Phase*`/`Stage*`/`Epic*`/`Bucket*`/`[P#]` in code identifiers, config keys, logs, or UI strings), and scope creep.
5. For minor polish, fix directly in the worktree (or on integration); for substantive rework, write a focused follow-up brief and dispatch again with `-ReuseWorktree`.

### 5. Integrate & Clean Up

1. Commit any pending worktree edits on `codex/<TaskName>` and merge into `main`.
2. Perform any integrator-owned updates (`SPEAR.Core`, `SPEAR.Game`, `CHANGELOG.md`, cross-pillar docs) on `main`.
3. Run `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build-package.ps1` offline.
4. Clean up the temporary worktree:
   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\codex-dispatch.ps1 -TaskName "<short-slug>" -Cleanup -DeleteBranch
   ```
5. Keep live / Automation QA batched for milestone or pre-merge verification only (never inside Codex feature passes).
