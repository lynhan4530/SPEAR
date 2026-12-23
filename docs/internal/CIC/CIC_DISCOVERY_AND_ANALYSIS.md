# CIC Discovery & Vanilla OODA Audit

**Key finding:** Just like Guns, **vanilla Sea Power already has a full built-in OODA/CIC engine** (`ReactionTime`, `AI.ProcessContacts()`, `Taskforce._orientedContacts`, `OodaLoopMode`, and the native `EngagementBoardViewModel` with `OodaLane`). `SPEAR.CIC` should **extend, fix, and unify** that native engine across SPEAR pillars — **not** replace it or fight Sea Power's native OODA difficulty settings.

[CIC index](README.md) · [AI boundary](../AI/README.md) · [Shared crew skill contract](../Shared/CREW_SKILL.md)

## Scope & Evidence

Static audit against `.game-ref/Seapower-Scripts/Seapower/` and current SPEAR `main`. No code changes, builds, or live runs were performed.

## 1. Already in Vanilla (Keep & Honor as Baseline)

| Area | Vanilla location | What it already does |
| --- | --- | --- |
| **OODA toggles & side scales** | `ReactionTime.cs`, `OodaLoopMode.cs`, `Globals.cs:158-174`, `Session.cs:63-68` | Global `ReactionTimeScale` (`Off` / `Fast` / `Realistic` / `Deliberate` / `Sluggish`), separate `_oodaPlayerScale` / `_oodaHostileScale`, and per-stage switches (`_reactionObserveScan`, `_reactionOrientProcessing`, `_reactionActAcquisition`, `_reactionSoftKillDelay`). Note defaults in `Globals.cs` leave `_oodaPlayerScale = 0f` and `_oodaHostileScale = 0f` until loaded from settings. |
| **Era reaction bands & CIC slots** | `ReactionTime.cs:139-277` | `BandFromServiceYear` (`<1956: 53.3s`, `<1965: 33.3s`, `<1975: 20s`, `<1985: 10s`, `>=1985: 4.7s`; air: `10s`, unauthored: `20s`), `OrientSlots`, `ConcurrentOrientLimit`, `FreeOrientSlots`, and `Crew._newContactProcessTime`. |
| **Datalink tiers & deconfliction** | `ReactionTime.cs:279-374`, `Taskforce.cs:343-435` | `DatalinkTier` (`0..5`), `CanOrientRemoteTracks` (`>= 3`), `IsDatalinkSource`, `CanDeconflictTargets` (`_deconflictionMinDatalinkTier = 4`, `_alwaysAllowDeconfliction = false`), `UsesLocalPlotOnly` (submerged without raised masts, or `DatalinkTier == 0` while Orient is active), and `DatalinkOrientFactor`. |
| **Orient queue & prioritization** | `AI.cs:4972-5365` | `ProcessContacts()` runs `Admit → Cleanup → AutomaticMounts → OrientSlots → OrientSort → Complete`, with `_orientCosts`, `_orientProgress` (preserves partial work when displaced from a slot), `_ownOrientedContacts` (`300s` memory), `ReleaseHeldTrackForQueue`, and `Taskforce.NotifyContactOriented` (including `60s / 15°` similar-contact speedup `0.2f`). |
| **Act & Soft-Kill gates** | `ReactionTime.cs:441-531`, `WeaponSystem.cs:2021-2036`, `ObjectBase.cs:4088` | `Acquisition` / `AcquiredAfter` (with `StandaloneMountFraction = 0.2f`, `WeaponAssignmentFraction = 0.1f`, automatic mount handling), and `SoftKill` / `SoftKillReadyAfter` (`SoftKillFraction = 0.35f` for chaff). |
| **Native UI** | `SeapowerUI/ViewModels/OodaLane.cs`, `EngagementBoardViewModel.cs` | Already displays `Observe`, `Orient`, `Decide`, `Act` lanes. |
| **Point-value scoring** | `PointValueOodaScorer.cs` | Computes OODA profiles for unit scoring (leave untouched unless explicitly scoped). |

## 2. Existing SPEAR Hooks & Cross-Pillar Touchpoints

| Pillar | File | Current coupling |
| --- | --- | --- |
| **`SPEAR.Core` + `SPEAR.Game`** | `src/SPEAR.Core/CrewSkill.cs`, `src/SPEAR.Game/CrewAdapter.cs` | Single zero-GC reader for `ObjectBase._crew` and `ReactionTime.EnabledFor(unit)`. Extend `CrewSnapshot` / `CrewAdapter` instead of reading `_crew` directly in `SPEAR.CIC`. |
| **`SPEAR.EW`** | `src/SPEAR.EW/Patches/C2AttackPatch.cs` | Already postfixes **7** `ReactionTime` methods (`OrientDelay`, `ConcurrentOrientLimit`, `Acquisition`, `CanOrientRemoteTracks`, `IsDatalinkSource`, `CanDeconflictTargets`, `UsesLocalPlotOnly`) plus `AI` (`CheckCAPLaunch`, `CheckAirstrikeLaunch`, `UpdateTaskforceCuedMissileTargets`, `GetPossibleTargetsList`) and `Taskforce.RaiseAlert`. Coordinate hook ownership carefully — do **not** duplicate these patches. |
| **`SPEAR.CEC`** | `src/SPEAR.CEC/CecDataTables.g.cs`, `CecModuleSimulation.cs`, `CecRelayMath.cs` | Owns authoritative real-world `CecTier` and battle-damage module health — currently **completely disconnected** from vanilla `ReactionTime.DatalinkTier`. |
| **`SPEAR.Radar`** | `src/SPEAR.Core/RadarAntennaMath.cs:402-456` | Already accepts `oodaScale` for directed search/observe timing. |
| **`SPEAR.Guns`** | `codex/guns-discovery` Phase 3 (`G5`) | Flags the same hidden-information seam (`ReactionTime.UsesLocalPlotOnly`, `AcquiredAfter`, `ObjectBase.CalculateIncomingThreats`, `isDangerous`, `C2AttackPatch`). **`SPEAR.CIC` owns plot admission, threat perception/queuing, and mount clearance**; `SPEAR.Guns` consumes cleared targets + sensor track quality. |

## 3. Verified Vanilla Defects & Realism Gaps for `SPEAR.CIC`

### High-priority correctness & realism gaps

1. **Disconnected datalink truth (`ReactionTime.DatalinkTier` vs. `SPEAR.CEC`):**
   - Vanilla computes `DatalinkTier` from `_obp._datalinkTier` or `TierFromServiceYear(year)` (`ReactionTime.cs:301-313`), and **`year <= 0` defaults to Tier `4`**.
   - Un-dated or Workshop Cold War / patrol ships silently get modern Tier 4 remote-track orientation and target deconfliction, and damaged CEC/datalink ships never degrade in `ReactionTime`.
   - *Direction:* Feed authoritative `SPEAR.CEC` tier and live module damage/availability into `DatalinkTier`, `IsDatalinkSource`, `CanOrientRemoteTracks`, and `CanDeconflictTargets` (while preserving `SPEAR.EW` `C2AttackPatch` layering).

2. **Save/load drops all CIC orient state:**
   - `SaveLoadManager.cs` and `ObjectBase.cs:10767-11012` do **not** persist `AI._processedObjects`, `_objectsBeingProcessed`, `_orientCosts`, `_orientProgress`, `_ownOrientedContacts`, `_automaticOnlyTargets`, or `Taskforce._orientedContacts`.
   - Saving and reloading mid-raid instantly wipes the CIC picture and resets every contact through orient (or causes abrupt weapon/retarget resets).
   - *Direction:* Persist active oriented contacts, in-progress orient queues, elapsed progress, and automatic-only flags across save/load.

3. **Hidden / omniscient threat knowledge in `ObjectBase.isDangerous()` (`ObjectBase.cs:2915-2975`):**
   - `CalculateIncomingThreats()` (lines `3252-3273`) calls `key.isDangerous(this, value)`, which directly reads `missile.CurrentTarget`, `missile.CurrentIntendedTargetObject`, and `missile._seeker._strongestSensorEcho` — **and** `AI.ProcessContacts()` (`AI.cs:4999-5003`) reads `weaponBase.CurrentIntendedTargetObject` and `weaponBase._seeker._strongestSensorEcho`.
   - A crew knows which exact ship an inbound missile's seeker intends to hit (even before seeker lock or while passive!). This also matches the `G5` concern in `SPEAR.Guns` and the realism prerequisite for `SPEAR.AI` notching.
   - *Direction:* Gate threat perception on observable kinematics, sensor tracks, and `SPEAR.EW` RWR/MAWS data (never hidden seeker intent or unlaunched/passive state).

4. **Null-dereference / edge-case bugs in `AI.cs`:**
   - `AI.cs:5002`: `weaponBase._seeker?._strongestSensorEcho?._objectBase._taskforce` is missing a null-conditional before `._taskforce` if `_objectBase` is null.
   - `AI.cs:5316`: `GetOrientCost()` reads `_baseObject._crew._newContactProcessTime` without a `_crew != null` guard (unlike `OrientNominalSeconds` in `ReactionTime.cs:179`).

5. **Orient queue blind spots (`AI.cs:5030-5039`, `5346-5365`):**
   - **Surface & subsurface contacts skip Orient completely:** `!key.isAirTarget()` immediately inserts the contact into `_processedObjects` with zero CIC processing delay (only air units and air weapons are oriented).
   - **Weapon priority ignores threat axis:** In `OrientPriority()` (`AI.cs:5346-5365`), any closing `weapon` gets `Mathf.Min(TTI, 999f)` — meaning a weapon flying slowly near the horizon or aimed at a distant unit still outranks an ordered target (`1000f + dist`), even if it isn't closing on *this* ship or its formation.

6. **Hot-loop GC allocations in `AI.cs` & `Taskforce.cs`:**
   - `AI.cs:4800` and `4978`: `new HashSet<ObjectBase>()` allocated per call.
   - `AI.cs:5207`, `5236`, `Taskforce.cs:360`: `.Keys.ToArray()` when pruning latches / oriented contacts.
   - `AI.cs:5118`: delegate closure inside `_objectsBeingProcessed.Sort(...)`.
   - Worth replacing with reusable scratch buffers only if we hook/replace those hot paths — keep `SPEAR.CIC` hooks strictly zero-GC.

### Medium-priority / design questions to settle before coding

- **Surface/subsurface orient pacing:** Should `SPEAR.CIC` orient surface and subsurface contacts using a separate lower-urgency lane/cost (without starving air-defense slots), so a ship spotting a distant merchant doesn't block inbound ASCM evaluation?
- **Crew workload & saturation under raid:** Beyond `ConcurrentOrientLimit`, does vanilla's `_orientProgress` freeze handle raid saturation well enough, or should we verify whether high contact counts cause slot thrashing with `ReleaseHeldTrackForQueue`?
- **Autonomous local mounts vs. CIC gates:** Verify `IsAutomaticMountOnlyTarget` (`AI.cs:5392`) and `WeaponSystemCIWS` / `WeaponSystemGun` interaction cleanly with `SPEAR.Guns` so standalone mounts stay responsive without letting CIC-directed weapons bypass orient.
- **Unauthored service years (`year <= 0`):** What fallback band/tier should apply to un-dated Workshop ships once `SPEAR.CEC` is wired in? (Definitely not blind Tier 4!)
- **Direct C# contract with `SPEAR.EW` and `SPEAR.AI`:** Define the clean API on `SPEAR.CIC` (e.g., threat clearance & reaction-delay queries) so `SPEAR.EW` `C2AttackPatch`, `SPEAR.Guns` Phase 3, and future `SPEAR.AI` notching share one source of truth with zero duplicate patches.

## 4. Recommended Incremental Rollout (Inside Stage 3)

1. **Datalink & crew truth + bugfixes:** Wire `SPEAR.CEC` tier/damage into `ReactionTime.DatalinkTier` (fixing the `year <= 0 → Tier 4` default), fix the `AI.cs` null checks, and document exact hook seams with `SPEAR.EW` `C2AttackPatch`.
2. **Observable threat perception & prioritization:** Remove hidden seeker-intent leaks from `CalculateIncomingThreats` / `isDangerous` / `ProcessContacts` (shared fix benefiting `SPEAR.Guns` and future `SPEAR.AI`), refine `OrientPriority` for true inbound threats vs. crossing weapons, and evaluate separate surface/subsurface orient lanes.
3. **Save/load persistence:** Persist oriented contacts, in-progress orient queue & progress, and automatic-only flags cleanly across save/load.
4. **Cross-pillar verification & UI polish:** Verify `EngagementBoardViewModel` (`OodaLane`) displays accurate SPEAR states (including `SPEAR.CEC` and `SPEAR.EW` C2 degradation) and run live QA against both player and AI fleets across all `OodaLoopMode` settings (`Full`, `HalfTime`, `QuarterTime`, `Off`).

## Compatibility & Naming Policy

- Honor native Sea Power `OodaLoopMode`, side scales, and per-stage Realism toggles — never hard-lock them.
- Do **not** add cross-mod compatibility with *ExtendedGuidance*.
- Use domain naming only in C# identifiers, config keys, logs, and UI labels (never `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`).
