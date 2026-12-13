# Codex's ideas for the future

[EW documentation](README.md)

These are optional proposals outside the first ESM pass. They carry no roadmap commitment.

## A mission-long ELINT journal

> [!NOTE]
> **v1 Implemented (per-unit, mission-session in-memory):** `Live` / `History` / `All` tabs, frozen silent snapshots, milestone timeline, and player pins/labels/notes are now built into the [ELINT window](EPIC_3_ELINT.md#player-controls) ([ElintJournalStore.cs](../../src/SPEAR.EW/State/ElintJournalStore.cs), [EwElintJournal.cs](../../src/SPEAR.EW/State/EwElintJournal.cs)). Records are owned per friendly unit (respecting EMCON and CEC isolation), capped at 256 emitters × 16 events (protecting pinned entries), and reset on mission reload.

### Remaining optional ideas to revisit

- Should journal records survive a mission save and reload, and how should older saves behave?
- Would an optional map history layer or post-mission review add enough value?
