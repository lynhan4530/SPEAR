---
name: spear-live-qa
description: Use when running live or automated Sea Power QA for SPEAR, checking the QA matrix, invoking SeaPowerAgyMCP run_qa.ps1 scripts, or using the SPEAR QA bridge probes.
---

# SPEAR Live & Automated QA

Batch live and automated QA runs per milestone, not per commit.

## Runner & Matrix

- Use **SeaPowerAgyMCP** (`G:\Project\SeaPowerAgyMCP\scripts\run_qa.ps1`, invoked as `run_qa.ps1 -File`). General `SeaPowerAgyMCP` `run_qa.ps1` usage across mods is covered by the global `seapower-auto-test` skill; this skill covers SPEAR's QA matrix and QA bridge workflow.
- Pair [QA cases](../../../tests/qa/) with mission INIs in [qa-matrix.json](../../../tests/qa-matrix.json).
- Verify the matrix offline before launching the game:

```powershell
python tools/spear_qa.py check
```

## QA Bridge & Scripts

See [AIO_INTEGRATION.md](../../../docs/internal/Shared/AIO_INTEGRATION.md#verify) for full details on:
- QA bridge build script: [scripts/build-qa-bridge.ps1](../../../scripts/build-qa-bridge.ps1)
- Bridge probes: [ElintProbe.cs](../../../tools/ElintProbe.cs) and [CecProbe.cs](../../../tools/CecProbe.cs)
- CEC QA helper: [tools/cec_qa.py](../../../tools/cec_qa.py)
- Matrix runner: `python -B tools/run_qa_matrix.py` ([tools/run_qa_matrix.py](../../../tools/run_qa_matrix.py))

## Probe-Readiness Gate (Every Pillar & Feature)

Before claiming any test suite or manual QA sheet can be automated, audit every test row against `tools/SPEAR.QA/` and `SeaPowerTestBridge` DTOs:

1. **Classify each row honestly** as `Full (Live)`, `Full (Offline)`, `Partial`, or `Gap` — list exact missing state, cross-pillar readouts, or actions before running automation.
2. **Extend `tools/SPEAR.QA/` first (zero `SeaPowerAgyMCP` edits needed):** `invoke_mod_probe` forwards directly to `SPEAR.QA.dll` (`SpearQaProbeEntry.cs`). Keep pillar- and feature-specific readouts, collection counts, and QA-only test toggles inside `tools/SPEAR.QA/<Pillar>Probe.cs`, and rebuild to `dist\qa-probe\SPEAR.QA.dll` (never `dist\SPEAR\`).
3. **Standard probe checklist for any new feature/pillar:**
   - **Decision & gating state:** active mode/state, classification, computed thresholds/floors, and reason flags.
   - **Coupled cross-pillar side effects:** downstream values read by sibling pillars (e.g., throttle/thermal, RCS, datalink, soft-kill counts/cooldowns) so assertions verify real physics coupling, not just top-level state.
   - **Lifecycle / leak counts:** expose internal runtime dictionary/cache sizes so `OnDestroy` and scene-reload cleanup can be asserted directly.
   - **QA-only control hooks:** when a game property is read-only or lacks a bridge command, toggle its backing field via reflection inside `SPEAR.QA` (never add test backdoors to `SPEAR.Game.dll`), verifying exact field names and indexing (e.g., 0- vs 1-indexed telegraph) against `.game-ref/stable/Seapower-Scripts/` first.
4. **Separate-repo stop-and-inform rule:** **Do not modify `G:\Project\SeaPowerAgyMCP` silently during a SPEAR task.** If a required fix or generic engine command genuinely lives in `SeaPowerAgyMCP`, stop and inform the user with the exact file/line and workaround (e.g., `UnitControlHandlers.cs:236-237` currently overwrites `SpeedRequest.Telegraph` with a 1-indexed argument — prefer `speedKnots`/`speedMach` or verify `SpeedRequest.Step` directly via a `SPEAR.QA` probe until fixed there).

## Guardrails

- Keep QA tools and backups out of `dist/`.
- Restore temporary config and load-order changes after QA runs.
- Keep physics time compression ≤ 10×.
- Inspect screenshots for any UI changes.
- Before marking a test row offline-only because vanilla lacks a platform class or equipment type, check installed Steam Workshop content (`steamapps\workshop\content\1286220\`). Keep repo missions under `tests/manual/` vanilla-only and run Workshop checks from a temporary mission in `StreamingAssets\user\missions\`.
- Do not settle for `Partial` live coverage when scenario noise (competing threats, poor geometry/range, or premature intercepts) hides a state transition — isolate the tested unit/interaction (e.g., `WeaponStatus=Hold` on interfering units, tuned range/altitude) to verify the full lifecycle (enter → act → exit → cleanup).
- After live or automated QA against a feature with a companion manual test `.md` file, record each row's honest status and concise measured evidence in that file (see [sea-power-manual-qa](../sea-power-manual-qa/SKILL.md#recording-verification-status--evidence)).
