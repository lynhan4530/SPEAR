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
5. **Ship-wide & per-farm VLS launch pacing (implemented & live-verified, `#141`):** Pre-computes surface-vessel VLS cadence profiles once at `Vessel.init` (`VlsLaunchPacingMath` + `VlsLaunchPacingRuntime` + `CicVlsPacingPatch`) without renaming launcher `_systemName`. Enforces a shared ship-wide (`1.2 s`) and per-farm (`1.5 s`) stopwatch at active launch (`WeaponSystemLauncher.openHatches` postfix, `0` idle calls, `0 B` GC), keeps single 8-cell hot-launch modules at `2.0 s` (`30 rpm`) while normalizing bundled `16+`-cell launchers to `40 rpm` (`1.5 s`) and rotary cold-launch drums (`S-300F` / `SA-N-6`, `SA-N-9` / `3S95`, `H/AJK-03`) to `3.0 s` per bank, and promotes the earliest-ready idle VLS launcher in `WeaponSelector.GetWeaponSystemsForAmmunition` so multi-farm ships (`Burke F3`, `Bunker Hill`, `Type 055`) naturally stagger Fwd ↔ Aft. *(Invariants: `Vessel`-only excludes submarines/land TELs/trainable mounts/angled SSM boxes; `1e-9` s IEEE-754 boundary tolerance; backward clock-reset safe; clean resets on `OnDestroy`, `LoadStateFromFile`, `LoadMetadata`, and `sceneUnloaded`.)*

**Compatibility policy:** Do not add cross-mod compatibility with *ExtendedGuidance*.
