# SPEAR.AI Phase 1 Design: Foundation, Player-Order Safety & Honest Threat/CM Gating

**Date:** 2026-12-28
**Status:** Finalized (engineering review + user decisions incorporated)
**Issue:** [#92](https://github.com/lynhan4530/SPEAR/issues/92) (Phase 1 of 5, parent [#36](https://github.com/lynhan4530/SPEAR/issues/36))
**References:** [AI Discovery & Vanilla Audit](../../internal/AI/AI_DISCOVERY_AND_ANALYSIS.md) · [AI index](../../internal/AI/README.md) · [CIC boundary](../../internal/CIC/README.md)

---

## 1. Intent & Why

Before adding smart tactical doctrine (AWS Doctrine Statements, multi-ship overkill deconfliction, Doppler notching, overcast strike profiles), `SPEAR.AI` must establish a clean pillar foundation that guarantees two core invariants:

1. **Player-order safety:** Manual player course orders, speed locks, EMCON commands, Cease Fire, and Weapons Hold must never be silently overridden or deadlocked by vanilla AI/state-machine transitions.
2. **Honest perception & soft-kill gating:** Remaining omniscient reads (`CurrentTarget`, `CurrentIntendedTargetObject`, `_targetLost`, `ConnectionLostForever`, `ObjectsManager._listOfAllObjects`, enemy plotting tables) and OODA-bypassing countermeasure dumps must be replaced with sensor/RWR/MAWS/plotting-table-grounded checks respecting `ReactionTime.SoftKillReadyAfter`.

## 2. Goals, Non-Goals & Anti-Goals

### Goals
- Stand up `src/SPEAR.AI/` compiled directly into `SPEAR.Game.dll` (no reflection bridges, no `Phase*`/`Stage*`/`P#` identifiers in C#/config/logs/UI).
- Add the small, reusable cross-pillar query helpers needed by `SPEAR.AI` in `SPEAR.EW`, `SPEAR.CIC`, `SPEAR.Core`, and `SPEAR.Game`.
- Fix vanilla player-order deadlocks/clobbers (`PlayerOverride` vs `AdvancedMissileEvasion`, `AllowCombatSpeedControl`, `CeaseFire` on legacy `EvadeMissile`).
- Fix vanilla EMCON & ECM bugs (`CAP`, `CombatAirPatrol`, `EngageAirContact` radar wakes; `UnitFormation.CheckForRadarScan` `= 3.0` air-radar shutoff timer & `_lastRadarStation`; `ECM.stopJammmingTarget` precedence bug; `SensorSystemECM` enemy plotting-table lookup).
- Remove remaining omniscience from `AI.TryStartDefensiveJam`, `Aircraft.ShouldEvadeMissile`, `AdvancedMissileEvasion.onFixedUpdate`, `AI.AutoAttackOpponentInRange`, `AI.CanWaitForPlayerAawSalvoResolution`, and `ObjectBase.GetAamMissileInterceptPriority`.
- Strip `CurrentTarget` / `_targetLost` sorting from `ObjectBase.CheckForThreateningMissile` and `EwWarningManager.ReconcileAutonomousThreateningMissile` so `ThreateningMissile` itself is never omnisciently ranked.
- Gate `WeaponSystemChaff.OnUpdate` and `AdvancedMissileEvasion.onEnter` countermeasure dispense on `ReactionTime.SoftKillReadyAfter`, `WeaponStatus != Hold`, **strictly observed threats** (RWR/MAWS warning, own-taskforce `PlottingTable` track, or short-range daylight visual lookout — never pure-geometry `isDangerous()` fallback), and RF-vs-IR countermeasure suitability via `SPEAR.Core.IrDecoyCatalog` & `RfCountermeasureCatalog` (`07_Countermeasures.csv`).
- Add offline unit tests in `tests/SPEAR.Core.Tests/` (matching existing `Cic*` offline test convention, already executed by `scripts/test-offline.ps1`).

### Non-Goals (Deferred to Later Phases)
- AWS Doctrine Statements, `CheckIfAlreadyHandled` overkill/salvo fixes, `TacticalDoctrineViewModel` cleanup (Phase 2).
- Doppler beaming/notching maneuver math, IR throttle-cut evasion steering, RCS bay/aspect discipline, anti-ARM blinking (Phase 3).
- Weather-aware strike profiles, LGB/TV cloud-dip, `AGM-123` / LOAL envelopes, buddy-lasing, `SEAD`, escorts, standoff `JammerAttack`, AEW offset, AI tankers (Phase 4).
- ASW state-machine bugfixes & `SPEAR.Sonar` / `SPEAR.BMD` / `SPEAR.AirOps` hooks (Phase 5).

### Anti-Goals
- Do **not** duplicate existing `SPEAR.EW` patches (specifically `SelfScreenEmconPatch` on `ECM.SelfScreenNoisePower`, `HojAndDefensiveEmconPatch` EMCON/DCM gating on `AI.TryStartDefensiveJam` / `UpdateOffensiveAutoJam` / `UpdateJammerPositioning`, and `WarningOverhaulPatch` on `RaiseMissileAlert`).
- Do **not** silently disable vanilla player-friendly conveniences where honest alternatives exist (e.g., player aircraft evasion remains enabled when `OptionsManager.Instance.AircraftMissileEvasion` is on — it just uses honest sensor/RWR/CIC data and yields immediately to player orders).
- Do **not** add *ExtendedGuidance* compatibility or per-frame GC allocations.

## 3. Constraints
- Target: Unity 2022.3 Mono, `.NET Standard 2.1`, BepInEx 5.4.21, Harmony 2.2.
- Single unified assembly (`SPEAR.Game.dll`); direct internal/public C# calls across pillars.
- Domain-only naming in all C# identifiers, config keys, log tags, and UI labels.
- Preserve `SPEAR.EW` invariant in `HojAndDefensiveEmconPatch`: standoff EW aircraft with search radars off (`Emcon.Value == true` but `_excludeFromAIRadarRoutine == false`) may still offensively jam unless forced EMCON was set.
- Preserve native Sea Power OODA scales (`ReactionTime.EnabledFor`, `SoftKillReadyAfter`) — when OODA is Off, `SoftKillReadyAfter` returns immediately.

## 4. Approaches Considered

| Approach | Description | Trade-offs |
| --- | --- | --- |
| **A. Dedicated `SPEAR.AI` pillar + minimal cross-pillar helpers (Selected)** | Create `src/SPEAR.AI/` matching `SPEAR.CIC`/`SPEAR.Guns`, add narrow query helpers in `SPEAR.EW`/`SPEAR.CIC`/`SPEAR.Game`, and keep pure math in `SPEAR.Core/AiSafetyMath.cs` with offline tests. | Clean separation from `SPEAR.CIC` (perception vs execution), zero duplicate patches, directly extensible for Phases 2–5. Requires small edits to 3 existing pillar files (`SpearPlugin.cs`, `EwWarningManager.cs`, `WarningOverhaulPatch.cs`). |
| **B. Patch inside `SPEAR.CIC` and `SPEAR.EW`** | Spread Phase 1 fixes across `SPEAR.CIC` and `SPEAR.EW` without creating `SPEAR.AI`. | Violates pillar boundaries (active execution/evasion/CM would leak into perception/EW), makes Phases 2–5 messy to extract later. |
| **C. Rewrite vanilla `AI` / `AdvancedMissileEvasion` wholesale** | Replace entire `AircraftStates` and `AI` methods with custom state machines. | Huge regression surface, breaks compatibility with Sea Power updates and `SPEAR.EW`'s existing `WarningOverhaulPatch` / `RacetrackOrbitPatch`. |

**Selected:** Approach A (approved by user direction to start sequentially with foundation, player safety, and honest gating).

## 5. Detailed Design

### 5.1 Pillar Registration & Cross-Pillar Helpers
1. **`src/SPEAR.Game/SpearPlugin.cs`:** Bind `_aiEnabled = BindPillar("AI")`, call `StartPillar(_aiEnabled, "", "", AiPlugin.InitializeCore, AiPlugin.Shutdown)`, add `_aiEnabled` to `IsCompatibleGameBuild()` failure reporting and `AiPlugin.Shutdown()` to `OnDestroy()`.
2. **`src/SPEAR.Game/SPEAR.Game.csproj`:** Add `<Compile Include="../SPEAR.AI/**/*.cs" Link="AI/%(RecursiveDir)%(Filename)%(Extension)" />`.
3. **`src/SPEAR.Core/OverlayWindowGuard.cs`:** Reserve `OverlayWindowIds.AiDebug = 8952` and append to `All` (no empty overlay rendered in Phase 1).
4. **`src/SPEAR.EW/State/EwWarningManager.cs`:**
   - Add `internal static WarningThreatState GetHighestThreatState(ObjectBase unit)` (mirrors `GetHighestSelectedUnitState` without the `unit.IsPlayerObject` guard).
   - Add `internal static bool TryGetMostUrgentMissileThreat(ObjectBase unit, out Missile missile, out WarningThreatState state, out float trueBearingDeg, out Globals.Frequency band)` scanning live `Entries` zero-GC for the highest-priority unexpired missile warning (Pitbull/MAWS/Launch) and verifying `!missile.IsDestroyed`.
   - Strip `m.CurrentTarget != unit || m._targetLost` omniscient ranking from `ReconcileAutonomousThreateningMissile` (rank strictly by `IgnoresMissile` and range over observable threats).
5. **`src/SPEAR.EW/Patches/WarningOverhaulPatch.cs`:**
   - Add an `internal static bool DelegateEvasionToAi` check / clean coordination seam at the top of `AdvancedMissileEvasionOnFixedUpdatePrefix` so when `SPEAR.AI` is active, `SPEAR.AI` drives the single unified `AdvancedMissileEvasion.onFixedUpdate` honesty/exit logic (still calling `EwWarningManager.IsEligibleAutonomousThreat` directly!). This eliminates competing Prefixes on `AdvancedMissileEvasion.onFixedUpdate`.
6. **`src/SPEAR.CIC/CicStateQuery.cs` (new small helper):**
   - `internal static bool TryGetOrientLoad(ObjectBase host, out int airActive, out int airQueued, out int surfaceActive, out int surfaceQueued)` wrapping `CicSurfaceOrientLane.TryGetCounts` plus cached `AccessTools.FieldRef` readers for vanilla `AI._objectsBeingProcessed` / `_orientSlots` (zero-GC).
7. **`src/SPEAR.Core/AiSafetyMath.cs` (pure game-independent logic, offline-tested):**
   - `ShouldAllowStateRadarEnable(bool emconValue, bool excludeFromAiRadarRoutine)`
   - `ShouldAllowStateSpeedChange(bool isPlayerObject, bool playerSpeedSet)`
   - `ResolveAirScanShutoffTime(double missionElapsedTime, double pulseSeconds)`
   - `ShouldYieldEvasionToPlayerOverride(bool playerCommandOverride)`
   - `IsMissileTrackObservable(bool rwrOrMawsDetected, bool hasPlottingTableTrack, bool withinVisualLookout)`
   - `EvaluateMissileTrackExit(bool destroyed, bool isObservableThreat, bool isClosing, double secondsSinceLastObserved, double maxCoastSeconds)`
   - `ClassifyDispenserFromCatalog(IrDecoyKind irKind, RfCountermeasureKind rfKind)` (`ChaffOnly`, `FlareOnly`, `Combined`, `None`, `Unknown`) — driven directly by `SPEAR.Core.IrDecoyCatalog` & `RfCountermeasureCatalog` (`07_Countermeasures.csv`).
   - `IsDispenserSuitableForThreat(CountermeasureKind dispenser, ThreatGuidanceClass threat)` (matches `RF` vs `ChaffOnly`/`Combined`/`Unknown`, `IR` vs `FlareOnly`/`Combined`/`Unknown`, `None` always `false`).
   - `IsCountermeasureDispenseAllowed(bool weaponStatusIsHold, bool softKillReady, bool hasSuitableObservedThreat, bool withinReactionRange)`
   - `IsVesselAlongMissileAxis(float missilePosX, float missilePosZ, float missileDirX, float missileDirZ, float vesselPosX, float vesselPosZ, float maxConeDeg, float maxLateralCpaUnity)` (for honest `CanWaitForPlayerAawSalvoResolution` / `GetAamMissileInterceptPriority` association).

### 5.2 `src/SPEAR.AI/` Module Layout
- **`AiPlugin.cs`:** Standard `PillarHooks.Install("AI", OwnerId, typeof(AiPlugin), logger, PatchErrors)` lifecycle + scene-unload reset calling `AiRuntimeState.Reset()`.
- **`AiRuntimeState.cs`:** Lightweight per-instance dictionaries keyed by unit/mount `UniqueID` (cleaned on `sceneUnloaded` and unit destroy):
  - `_chaffThreatFirstSeenTime` (for `ReactionTime.SoftKillReadyAfter` per `WeaponSystemChaff`)
  - `_evasionThreatLastSeenTime` (for non-psychic evasion coast window before exit)
  - `_evasionSpeedSnapshot` (tracks commanded speed at evasion entry so player mid-evasion speed edits are never clobbered on exit)
  - Reusable zero-GC scratch list `_scratchRadarWarnings` / `_scratchMissileBuffer` (main thread only).
- **`Patches/PlayerSafetyAndEmconPatch.cs`:**
  - **Evasion vs `PlayerOverride` & manual waypoint preemption:**
    - When `aircraft._playerCommandOverride` is `true`, exit active `AdvancedMissileEvasion` / `EvadeMissile` immediately (`IsFinished = true`) and return `false` from `ShouldEvadeMissile`.
    - When a player issues a new manual waypoint order (`ObjectBase.setWaypointTask` on a player `Aircraft`), preempt active `AdvancedMissileEvasion` / `EvadeMissile` and add the active evaded missile to `_ignoredMissiles` (so clicking a new waypoint immediately overrides evasion rather than staying queued behind Priority `1`).
    - Keeps `bingoFuel` preemption intact and avoids altering `StateTemplate.Priority` values globally (minimal blast radius).
  - **`Aircraft.CeaseFire` Prefix/Postfix:** If `StateMachine.CurrentState == _state_defaultEvasion` (`EvadeMissile`), record `_missileToEvade` in `_ignoredMissiles` and set `IsFinished = true` (matching `AdvancedMissileEvasion` behavior).
  - **Speed-lock protection (`AllowCombatSpeedControl`) — BOTH `AdvancedMissileEvasion` and `EvadeMissile`:**
    - Store the full `SpeedRequest` snapshot (preserving `ConstantMach` vs `ConstantSpeed`) plus the commanded speed set by evasion in `AiRuntimeState`.
    - Skip overriding `SpeedCommand` in `onEnter` when `!aircraft.AllowCombatSpeedControl`, and on `onExit` restore the original `SpeedRequest` **only** if `aircraft.AllowCombatSpeedControl` is still true and the current `SpeedCommand` still matches what evasion commanded (never clobbering a player speed edit made mid-evasion, and preserving Mach mode).
    - `CAP.onEnter` / `onUpdate` / `onExit`, `CombatAirPatrol.onEnter`, `EngageAirContact.onEnter`: gate `setTelegraph(...)` on `aircraft.AllowCombatSpeedControl` via Transpiler.
  - **EMCON leaks (`CAP.onEnter`, `CombatAirPatrol.onEnter`, `EngageAirContact.onEnter`):**
    - Use a clean Transpiler replacing each `SensorSystemRadar.Enable()` / `Aircraft.EnableAirSearchRadars()` call with `GuardRadarEnable(aircraft, radar)` checking `AiSafetyMath.ShouldAllowStateRadarEnable(emcon, exclude)`. Because it intercepts *before* `Enable()` runs, `Emcon.Value` is never flipped to `false` and zero radar ticks leak.
  - **`UnitFormation.CheckForRadarScan` Transpiler/Prefix fix:**
    - Fix `RadarParameters.Role.Air` branch writing literal `3.0` instead of `GameTime.missionElapsedTime + 3.0`, and set `_lastRadarStation = station` after picking a station so pulses rotate across ships.
- **`Patches/EcmBugfixPatch.cs`:**
  - `ECM.stopJammmingTarget(ObjectBase target)` Prefix replacing the broken `!_parentECMSystem._associatedTarget == (bool)target` check.
  - `SensorSystemECM.OnUpdate` & `OnFixedUpdate` Transpiler replacing `_associatedTarget.GetMapVehicle(_associatedTarget._taskforce)` with `_associatedTarget.GetMapVehicle(_baseObject._taskforce)`.
  - *(Explicitly leaves `ECM.SelfScreenNoisePower` to `SPEAR.EW` `SelfScreenEmconPatch`.)*
- **`Patches/HonestThreatGatingPatch.cs`:**
  - **`ObjectBase.CheckForThreateningMissile` Prefix:** Replaces the omniscient LINQ `orderby (!(m.CurrentTarget == this) || m._targetLost ...)` sort (and removes per-tick LINQ allocations) with zero-GC ranking over strictly observable missile threats (RWR/MAWS warning via `EwWarningManager.IsMissileDetectedByUnit`, own-taskforce `PlottingTable` track, or short-range daylight visual lookout), honoring `IgnoresMissile` and closing distance.
  - **`AI.TryStartDefensiveJam` Prefix:** Replaces the omniscient `ObjectsManager._listOfAllObjects` + `CurrentIntendedTargetObject` scan (only reached after `SPEAR.EW`'s `HojAndDefensiveEmconPatch` Prefix allows defensive jamming). Checks `EwWarningManager.TryGetMostUrgentMissileThreat` / `CopyLiveRadarWarnings` for live RF missile/lock warnings, checks `ReactionTime.SoftKillReadyAfter`, and activates the first idle Offensive/Universal ECM pod:
    - If the emitter unit is plotted in `host._taskforce.PlottingTable` (with `KnownUnityPosition`), assigns `_associatedTarget = emitterUnit`.
    - Otherwise (autonomous/Pitbull ARH missile or unplotted shooter), uses **bearing-only geo-jamming** (`_geoPositionTargeted = true`, `_associatedTargetPosition` projected down `trueBearingDeg`) so jamming works honestly down the RWR bearing without leaking true unit positions.
    - Never inspects undetected enemy missiles or `CurrentIntendedTargetObject`.
  - **`Aircraft.ShouldEvadeMissile` Prefix:** Preserves `_ignoredMissiles`, `_playerCommandOverride`, and `ThreateningMissile` null/destroyed checks, then gates strictly on **observable threat** (`AiSafetyMath.IsMissileTrackObservable`: RWR/MAWS detection, own `PlottingTable` track, or close daylight visual lookout — **never** `m.CurrentTarget != this` and **never** pure-geometry `isDangerous()`). Computes kinematic turn-time check strictly on the observed missile.
  - **`AdvancedMissileEvasion.onFixedUpdate` (via `SPEAR.EW` delegation seam):** Preserves autonomous lost-link ARH handling (`EwWarningManager.IsEligibleAutonomousThreat`), honors `_playerCommandOverride` exit, replaces omniscient `_targetLost`/`ConnectionLostForever`/`CurrentTarget != aircraft` exit checks with `AiSafetyMath.EvaluateMissileTrackExit` (destroyed, coast expired after `4.0 s` without RWR/plotting/visual threat, or clearly receding past CPA).
  - **`AI.AutoAttackOpponentInRange` Transpiler + `AI.CanWaitForPlayerAawSalvoResolution` Prefix + `ObjectBase.GetAamMissileInterceptPriority` Prefix:** Replaces direct enemy `missile.CurrentTarget` / `CurrentIntendedTargetObject` peeks with observable geometry (`AiSafetyMath.IsVesselAlongMissileAxis` over friendly surface `Vessel`s for ASuW/interceptable missiles, failing safe to `false` / `100` when ambiguous; own-ship closing-axis check for PD fallback in `AutoAttackOpponentInRange`).
- **`Patches/CountermeasureGatingPatch.cs`:**
  - **`WeaponSystemChaff.OnUpdate` Prefix (zero-GC):** Keeps vanilla reload countdown & `_vwp._mount.update()`, returns early on `Inoperable`, `!Globals._testIsUnitDefenseActive`, or `_weaponStatus == Hold`. Scans `_baseObject._threats` + live RWR/MAWS warnings using **strict sensor gating** (`IsMissileTrackObservable`: RWR/MAWS, own `PlottingTable` track, or close daylight visual lookout — never pure-geometry `isDangerous()` fallback) without allocating lists or sort closures. Classifies dispenser via `SPEAR.Core.IrDecoyCatalog` & `RfCountermeasureCatalog` (`07_Countermeasures.csv`) vs threat guidance (from `SeekerStateManager` / RWR band when known, else `Unknown` so valid dispensers still fire). Tracks first-seen threat timestamp per mount and calls `launchChaff()` only when `ReactionTime.SoftKillReadyAfter(elapsed, _baseObject)` is satisfied and nearest suitable observed missile is inside `_ammoInUse._ap._reactionRange`.
  - **`AdvancedMissileEvasion.onEnter` Transpiler (on `LaunchChaff` call):** Replaces the unconditional `LaunchChaff()` call with `TryLaunchEvasionCountermeasures(_aircraft)` checking `WeaponStatus != Hold`, `ReactionTime.SoftKillReadyAfter` (elapsed from threat warning first seen, immediate when OODA is Off), dispenser suitability (`IrDecoyCatalog` / `RfCountermeasureCatalog`), and reaction range.

### 5.3 Builder Calls & Edge Cases
- **Dispenser classification safety (ground-truth `07_Countermeasures.csv` + `IrDecoyCatalog`):** 26/27 entries in `07_Countermeasures.csv` carry both `RcsRaw` and `IrSignatureRaw` as `Large`/`VeryLarge`, and `IrDecoyCatalog` already models `all_air_chaff_*`, `wp_aircraft_chaff`, `fr_aircraft_chaff`, and shipboard `SRBOC`/`PK-10`/`RR-144` as IR-capable. Reusing `IrDecoyCatalog` + `RfCountermeasureCatalog` ensures `SPEAR.AI` and `SPEAR.Seeker` agree 100% (`Nulka`/`MK234` = `ChaffOnly`, `chaff_dircm` = `None`, dual RF+IR = `Combined`, zero-RCS IR = `FlareOnly`).
- **Strict sensor gating & visual lookout fallback:** When a unit has no RWR/MAWS (or `SPEAR.EW` is disabled), auto-evasion / defensive jamming / auto-chaff requires either an own-taskforce `PlottingTable` track on the missile OR a short-range daylight visual lookout check (sunlight above night threshold, within clear visual range, not blocked by overcast/blind conditions). Pure geometric `isDangerous()` envelope peeking is **never** used.
- **Coast window (`4.0 s`) on evasion exit:** Matches `SPEAR.Radar`'s FCR coast hysteresis order of magnitude (`3.0 s`) with slight pilot reaction margin so brief clutter dropouts don't cause oscillation, while defeated/spoofed missiles passing CPA exit cleanly.
- **Unit destroy cleanup:** Hook `ObjectBase.OnDestroy` (or piggyback on `AiPlugin` scene unload + periodic dead-key prune) to prevent dictionary growth in long missions.
- **Fallback if `SPEAR.EW` is disabled:** Guard all `EwWarningManager` calls with `EwPlugin.IsActive` / `EwConfig.EnableMod`, falling back cleanly to own `PlottingTable` track + daylight visual lookout check.

## 6. Verification Plan
- **Offline tests (`tests/SPEAR.Core.Tests/`):** Cover every pure helper in `AiSafetyMath` (player override preemption, speed lock preservation, EMCON radar gating, scan shutoff timestamp math, strict observability matrix, coast-window exit boundary & NaN cases, `IrDecoyCatalog` + `RfCountermeasureCatalog` dispenser matrix, vessel-along-missile-axis corridor math, OODA SoftKill delay gating). Executed by `scripts/test-offline.ps1`.
- **Full suite & package:** Run `.\scripts\test-offline.ps1` and `.\scripts\build-package.ps1` solo after implementation.
- **Manual QA checklist:** Create a targeted verification guide in `tests/manual/` covering: (1) manual course order and manual map waypoint preempt missile evasion on player aircraft, (2) locked speed (both knots and Mach) survives `CAP`/`EngageAirContact`/evasion, (3) EMCON aircraft keep search radars dark entering `CAP`/`EngageAirContact`, (4) `CheckForRadarScan` rotates air-search ships and turns off after 3 s, (5) `Stop Jam` actually stops ECM, (6) chaff/flare obeys OODA SoftKill delay and `Weapons Hold`, and (7) AI defensive jam only fires on observed RWR/plotting threats (geo-jamming down bearing when unplotted).
