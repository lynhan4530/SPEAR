# Codex's ideas for the future

[EW documentation](README.md)

These are optional proposals outside the first ESM pass. They carry no roadmap commitment.

## A mission-long ELINT journal

> [!NOTE]
> **Status: Done / Closed (2026-12-16).** The per-unit, mission-session ELINT journal (`Live` / `History` / `All` tabs, frozen silent snapshots, milestone timeline, and player pins/labels/notes) is implemented in the [ELINT window](EPIC_3_ELINT.md#player-controls) ([ElintJournalStore.cs](../../src/SPEAR.EW/State/ElintJournalStore.cs), [EwElintJournal.cs](../../src/SPEAR.EW/State/EwElintJournal.cs)) and accepted in player testing. Records are owned per friendly unit (respecting EMCON and CEC isolation), capped at 256 emitters × 16 events (protecting pinned entries), and reset on mission reload.

### Closed optional follow-ups (no further work tracked)

- ~~Save/reload persistence for journal records~~ — closed out as out-of-scope for the mission-session journal (2026-12-16).
- ~~Optional map history layer or post-mission review~~ — closed out (2026-12-16).
