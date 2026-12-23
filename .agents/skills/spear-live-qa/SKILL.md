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

## Guardrails

- Keep QA tools and backups out of `dist/`.
- Restore temporary config and load-order changes after QA runs.
- Keep physics time compression ≤ 10×.
- Inspect screenshots for any UI changes.
- After live or automated QA against a feature with a companion manual test `.md` file, record each row's honest status and concise measured evidence in that file (see [sea-power-manual-qa](../sea-power-manual-qa/SKILL.md#recording-verification-status--evidence)).
