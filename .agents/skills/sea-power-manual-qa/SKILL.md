---
name: sea-power-manual-qa
description: Use when manual QA or a playable test mission is needed for a SPEAR or standalone Sea Power mod change (feature, bugfix, UI, audio, or physics verification).
---
# Sea Power Manual QA Deliverables

When manual QA is needed for a SPEAR or *Sea Power* mod change, produce both deliverables:

1. **Playable test mission `.ini` file(s)** in `tests/manual/`, automatically copied to:
   `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\`
   so they are immediately playable in-game. Always verify every placed unit's actual vanilla or Workshop mod `.ini` loadout/sensors before writing the mission so no unit is missing the tested equipment, weapon, or sensor.
2. **Companion `.md` file** in `tests/manual/` (or `docs/internal/<Pillar>/` for deep feature test tables) containing a structured test case table with columns for:
   - **Test Case (ID / Scenario)**
   - **How to Test / Inputs**
   - **Condition**
   - **Expected Result**
   - *(plus pass/fail or offline/pending status)*

## Core, Regression, Edge-Case & Full-Catalog Coverage

For any non-trivial feature or physics/classifier change, make the test table comprehensive by default:
- **Core behavior rows** covering every mechanic, mode transition, and degradation path.
- **Regression & edge-case rows** covering `NaN`/bounds/hitch-`dt`, scene reload/destroy cleanup, hot-loop throttling/0 B GC, UI badge coexistence/handoff, and external profile overrides/clamping.
- **Full Vanilla + Workshop coverage matrix** covering all relevant unit, weapon, sensor, or platform families (including explicit exclusion rows for out-of-scope categories), backed by an automated offline sweep across the relevant `data/*_tables/*.csv`.
- **Automated probe readiness:** For non-trivial features, check whether `tools/SPEAR.QA/` and `seapower-qa` expose enough telemetry and controls to verify each row live; add missing pillar-specific readouts in `tools/SPEAR.QA/` (never silently editing `SeaPowerAgyMCP`) per [spear-live-qa](../spear-live-qa/SKILL.md#probe-readiness-gate-every-pillar--feature).

## Era & Equipment Tier Coverage

Whenever the implementation differentiates by **era or equipment tier** (e.g., Analog / Early Digital / Wideband, Cold War vs modern, plume-only vs dual-band), include real era-tier units and dedicated test case rows covering each tier in both the mission `.ini` and the `.md` table *(noting any Workshop-only units separately)*.

## Recording Verification Status & Evidence

After offline, automated, or manual QA runs (and before merging a PR or closing a feature pass), update the **Status** column directly in the companion manual test `.md` file:

- **Distinguish verification source honestly — never mark an unrun live check as `PASS`:**
  - `**PASS** *(Live YYYY-MM-DD: <exact observed evidence>)*` — verified in-game (include concrete numbers, counters, range deltas, overlay labels, or log facts; note any post-QA fix applied).
  - `**FAIL** *(Live YYYY-MM-DD: <observed mismatch>)*` — failed in-game.
  - `Offline verified (<suite/count or code reason>)` — covered by automated offline tests or config wiring, not yet exercised live in-game.
  - `Pending` — not yet tested.
- Keep each status cell concise (one short parenthetical note) so the table stays scannable.
- If a fix changes a test assumption (e.g., config section name, starting range, or speed), update that row's setup/expected text in the same edit so the sheet stays accurate.
