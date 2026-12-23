---
name: sea-power-manual-qa
description: Use when manual QA or a playable test mission is needed for a SPEAR or standalone Sea Power mod change (feature, bugfix, UI, audio, or physics verification).
---
# Sea Power Manual QA Deliverables

When manual QA is needed for a SPEAR or *Sea Power* mod change, produce both deliverables:

1. **Playable test mission `.ini` file(s)** in `tests/manual/`, automatically copied to:
   `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\`
   so they are immediately playable in-game.
2. **Companion `.md` file** in `tests/manual/` containing a structured test case table with columns for:
   - **Test Case (ID / Scenario)**
   - **How to Test**
   - **Condition**
   - **Expected Result**
   - *(plus pass/fail status)*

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
