# CIC

[All SPEAR documentation](../../README.md)

Add CIC design notes, reference files, and test reports directly to this folder.

[Stage 3 roadmap](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#4-phased-rollout-roadmap) · [Discovery & vanilla audit](CIC_DISCOVERY_AND_ANALYSIS.md) · [Manual QA sheet](../../../tests/manual/SPEAR-CIC-01-Verification.md) · [AI boundary](../AI/README.md) · [Shared crew skill contract](../Shared/CREW_SKILL.md)

**Scope boundary:** `SPEAR.CIC` owns perception, prioritization, reaction delay, and weapon gates for both player and AI crews. Active tactical maneuvers and doctrine (such as RWR-gated notching, overcast descents, EMCON, and ordnance selection) belong in [`SPEAR.AI`](../AI/README.md).

## Roadmap Status

1. **Truth & stability (implemented & manually verified):** Connects `SPEAR.CEC` platform datalink tiers and live radar-damage state to `ReactionTime.DatalinkTier` / `IsDatalinkSource`, defaults unlisted undated platforms to standalone Tier `0`, guards `AI.GetOrientCost` against null `_crew`, and layers cleanly under `SPEAR.EW` `C2AttackPatch` at `Priority.High`.
2. **Observable threat perception & priorities (implemented & manually verified):** Removes hidden seeker-intent and echo peeking from `ObjectBase.isDangerous` (missiles & torpedoes), guards `AI.ProcessContacts` against null `SensorEcho._objectBase`, upgrades `AI.OrientPriority` with relative-velocity CPA bands so passing/receding weapons cannot cut ahead of ordered targets, and adds a separate zero-GC non-air orient lane (`CicSurfaceOrientLane`, 2 slots for ships / 1 for air, fast urgent cap for torpedoes) without consuming air-defense slots.
3. **Save/load persistence (implemented & manually verified):** Persists processed contacts, automatic-only flags, active air orient queue & saved progress, own contact memory, and separate surface/subsurface lane state inside existing unit INI sections as locale-invariant elapsed ages (`CicStateCodec` + `CicPersistenceManager`), with deferred post-load resolution and full scene-unload cleanup.
4. **Native OODA board & cross-pillar verification (implemented & live-verified):** Appends live `[CEC Offline]` / `[CEC Heavy Damage]` / `[CEC Reduced]`, `[EW C2 Light/Heavy/Isolated/Relieved X.XX]`, and `| Surface: X eval, Y queued` badges plus visible `SURFACE`/`SUB`/`TORPEDO` cards in `EngagementBoardViewModel`. *(See [manual QA sheet](../../../tests/manual/SPEAR-CIC-01-Verification.md).)*

**Compatibility policy:** Do not add cross-mod compatibility with *ExtendedGuidance*.
