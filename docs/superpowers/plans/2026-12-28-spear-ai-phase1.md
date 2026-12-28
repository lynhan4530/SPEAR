# SPEAR.AI Phase 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Stand up the `SPEAR.AI` pillar with player-order safety fixes, EMCON/ECM bugfixes, strict sensor-grounded threat gating, and OODA-gated RF/IR countermeasure discipline.

**Architecture:** Compiles `src/SPEAR.AI/` directly into `SPEAR.Game.dll` alongside minimal cross-pillar helpers in `SPEAR.Core`, `SPEAR.EW`, `SPEAR.CIC`, and `SPEAR.Game`. Pure game-independent logic lives in `src/SPEAR.Core/AiSafetyMath.cs` and is verified offline in `tests/SPEAR.Core.Tests/`.

**Tech Stack:** C# (.NET Standard 2.1), Unity 2022.3 Mono, BepInEx 5.4.21, Harmony 2.2, `dotnet run` offline tests, PowerShell build/verification scripts.

**Spec:** [2026-12-28-spear-ai-phase1-design.md](../specs/2026-12-28-spear-ai-phase1-design.md) · **Issue:** [#92](https://github.com/lynhan4530/SPEAR/issues/92) (parent [#36](https://github.com/lynhan4530/SPEAR/issues/36))

## Global Constraints
- Target Sea Power `[stable]` (`0.9.3-261216b+`), Unity 2022.3 Mono, `.NET Standard 2.1`, BepInEx 5.4.21, Harmony 2.2.
- Domain-only naming in all C# identifiers, config keys, log tags, and UI labels (never `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, `(P#)`). Enforced by `scripts/test-offline.ps1`.
- Zero-GC hot paths (`WeaponSystemChaff.OnUpdate`, `ObjectBase.CheckForThreateningMissile`, `AdvancedMissileEvasion.onFixedUpdate`, `AI.TryStartDefensiveJam`) — no LINQ, closures, or per-tick `List`/`HashSet` allocations.
- Do not duplicate `SPEAR.EW` `SelfScreenEmconPatch` (`ECM.SelfScreenNoisePower`) or `HojAndDefensiveEmconPatch` EMCON/DCM gating, and preserve the standoff-EW radar-off offensive-jamming invariant.
- No *ExtendedGuidance* compatibility; preserve native Sea Power `OodaLoopMode` / `ReactionTime.EnabledFor` / `SoftKillReadyAfter`.
- Work on a dedicated feature branch off `main` (e.g., `feat/ai-safety-honest-gating`), preserving existing uncommitted edits in the main working tree.

## Review Focus
1. **Airborne vanilla `all_air_chaff_*` / `wp_aircraft_chaff` / `fr_aircraft_chaff` classified via `IrDecoyCatalog` + `RfCountermeasureCatalog`:** must resolve to `Combined` (never `ChaffOnly`), while `usn_mk234_nulka*` resolves to `ChaffOnly` and `chaff_dircm` resolves to `None`.
2. **Evasion mid-flight speed edit by player:** entering evasion in `ConstantMach`, player manually changing speed mid-evasion, then missile expiring — `onExit` must keep the player's new speed, whereas if untouched it must restore the original `ConstantMach` `SpeedRequest`.
3. **Sensorless unit (no RWR, no MAWS, no `PlottingTable` track, night/overcast):** must NOT auto-evade, defensively jam, or fire chaff/flares purely because a missile passes inside `isDangerous()`'s geometric cone.
4. **Bearing-only defensive jam with unplotted emitter:** `TryStartDefensiveJam` sets `_geoPositionTargeted = true` down `trueBearingDeg` without assigning an unplotted `_associatedTarget` (and stops cleanly when the warning expires or EMCON is forced).
5. **NaN / negative / zero elapsed times & velocity vectors:** `ResolveAirScanShutoffTime`, `EvaluateMissileTrackExit`, and `IsVesselAlongMissileAxis` must fail safe without throwing or returning NaN.

---

## File Structure

| Action | Path | Responsibility |
| --- | --- | --- |
| Create | `src/SPEAR.Core/AiSafetyMath.cs` | Pure game-independent safety, observability, coast-exit, dispenser-matrix, and missile-axis math |
| Modify | `src/SPEAR.Core/OverlayWindowGuard.cs` | Reserve `OverlayWindowIds.AiDebug = 8952` |
| Modify | `tests/SPEAR.Core.Tests/Program.cs` | Offline tests for `AiSafetyMath` (plus real `07_Countermeasures.csv` sweep if accessible or representative rows) |
| Modify | `src/SPEAR.EW/State/EwWarningManager.cs` | Non-player `GetHighestThreatState`, zero-GC `TryGetMostUrgentMissileThreat`, strip `CurrentTarget`/`_targetLost` sort in `ReconcileAutonomousThreateningMissile` |
| Modify | `src/SPEAR.EW/Patches/WarningOverhaulPatch.cs` | Add `internal static bool DelegateEvasionToAi` seam in `AdvancedMissileEvasionOnFixedUpdatePrefix` |
| Create | `src/SPEAR.CIC/CicStateQuery.cs` | Zero-GC `TryGetOrientLoad` for air + surface CIC queues |
| Create | `src/SPEAR.AI/AiPlugin.cs` | Pillar lifecycle (`InitializeCore` / `Shutdown` / scene-unload reset) |
| Create | `src/SPEAR.AI/AiRuntimeState.cs` | Per-unit/mount state (`_chaffThreatFirstSeenTime`, `_evasionThreatLastSeenTime`, `_evasionSpeedSnapshot`), destroy/scene cleanup, reusable scratch buffers |
| Create | `src/SPEAR.AI/AiObservationHelper.cs` | Single shared zero-GC helper for `IsMissileObservable`, `TryGetPlottingTrack`, daylight visual-lookout check, and dispenser/threat classification via `IrDecoyCatalog` + `RfCountermeasureCatalog` |
| Create | `src/SPEAR.AI/Patches/PlayerSafetyAndEmconPatch.cs` | `PlayerOverride` + manual waypoint preemption, `CeaseFire` on `EvadeMissile`, `AllowCombatSpeedControl` + `SpeedRequest` snapshot on `AdvancedMissileEvasion`/`EvadeMissile`/`CAP`/`CombatAirPatrol`/`EngageAirContact`, EMCON radar-enable Transpilers, `UnitFormation.CheckForRadarScan` timer & rotation fix |
| Create | `src/SPEAR.AI/Patches/EcmBugfixPatch.cs` | `ECM.stopJammmingTarget` precedence fix & `SensorSystemECM.OnUpdate`/`OnFixedUpdate` own-plotting-table Transpiler |
| Create | `src/SPEAR.AI/Patches/HonestThreatGatingPatch.cs` | `ObjectBase.CheckForThreateningMissile`, `AI.TryStartDefensiveJam` (bearing-only geo-jam fallback), `Aircraft.ShouldEvadeMissile`, unified `AdvancedMissileEvasion.onFixedUpdate`, `AI.AutoAttackOpponentInRange`, `AI.CanWaitForPlayerAawSalvoResolution`, `ObjectBase.GetAamMissileInterceptPriority` |
| Create | `src/SPEAR.AI/Patches/CountermeasureGatingPatch.cs` | Zero-GC `WeaponSystemChaff.OnUpdate` & `AdvancedMissileEvasion.onEnter` `LaunchChaff` OODA + suitability gating |
| Modify | `src/SPEAR.Game/SpearPlugin.cs` | Bind & start `AI` pillar, handle incompatible build & `OnDestroy` |
| Modify | `src/SPEAR.Game/SPEAR.Game.csproj` | Include `../SPEAR.AI/**/*.cs` |
| Create | `tests/manual/SPEAR-AI-01-SafetyAndGating.md` | Manual QA verification checklist |

---

### Task 1: Create Branch & Pure `AiSafetyMath` + Offline Tests

**Files:**
- Create: `src/SPEAR.Core/AiSafetyMath.cs`
- Modify: `src/SPEAR.Core/OverlayWindowGuard.cs`
- Modify: `tests/SPEAR.Core.Tests/Program.cs`

**Interfaces:**
- Produces in `namespace SPEAR.Core`:
  - `public enum CountermeasureKind { Unknown = 0, None = 1, ChaffOnly = 2, FlareOnly = 3, Combined = 4 }`
  - `public enum ThreatGuidanceClass { Unknown = 0, Rf = 1, Ir = 2, OpticalOrArm = 3 }`
  - `public static bool ShouldAllowStateRadarEnable(bool emconValue, bool excludeFromAiRadarRoutine)`
  - `public static bool ShouldAllowStateSpeedChange(bool isPlayerObject, bool playerSpeedSet)`
  - `public static double ResolveAirScanShutoffTime(double missionElapsedTime, double pulseSeconds)`
  - `public static bool ShouldYieldEvasionToPlayerOverride(bool playerCommandOverride)`
  - `public static bool IsMissileTrackObservable(bool rwrOrMawsDetected, bool hasPlottingTableTrack, bool withinVisualLookout)`
  - `public static bool EvaluateMissileTrackExit(bool destroyed, bool isObservableThreat, bool isClosing, double secondsSinceLastObserved, double maxCoastSeconds)`
  - `public static CountermeasureKind ClassifyDispenserFromCatalog(IrDecoyKind irKind, RfCountermeasureKind rfKind)`
  - `public static bool IsDispenserSuitableForThreat(CountermeasureKind dispenser, ThreatGuidanceClass threat)`
  - `public static bool IsCountermeasureDispenseAllowed(bool weaponStatusIsHold, bool softKillReady, bool hasSuitableObservedThreat, bool withinReactionRange)`
  - `public static bool IsVesselAlongMissileAxis(float missilePosX, float missilePosZ, float missileDirX, float missileDirZ, float vesselPosX, float vesselPosZ, float maxConeDeg, float maxLateralCpaUnity)`

- [ ] **Step 1: Create feature branch `feat/ai-safety-honest-gating` off `main` (without disturbing existing uncommitted files — or use `git worktree` if preferred).**
- [ ] **Step 2: Write failing tests in `tests/SPEAR.Core.Tests/Program.cs` covering all `AiSafetyMath` methods and the 5 Review Focus cases (including sweeping `data/seeker_tables/07_Countermeasures.csv` through `IrDecoyCatalog` + `RfCountermeasureCatalog` -> `ClassifyDispenserFromCatalog`).**
- [ ] **Step 3: Run `dotnet run --project .\tests\SPEAR.Core.Tests -c Release` and verify compile failure on missing `AiSafetyMath`.**
- [ ] **Step 4: Implement `src/SPEAR.Core/AiSafetyMath.cs` and reserve `OverlayWindowIds.AiDebug = 8952` in `src/SPEAR.Core/OverlayWindowGuard.cs`.**
- [ ] **Step 5: Re-run `dotnet run --project .\tests\SPEAR.Core.Tests -c Release` and verify PASS.**

---

### Task 2: Cross-Pillar Query Helpers (`SPEAR.EW`, `SPEAR.CIC`, `SPEAR.Game`)

**Files:**
- Modify: `src/SPEAR.EW/State/EwWarningManager.cs`
- Modify: `src/SPEAR.EW/Patches/WarningOverhaulPatch.cs`
- Create: `src/SPEAR.CIC/CicStateQuery.cs`
- Modify: `src/SPEAR.Game/SpearPlugin.cs`
- Modify: `src/SPEAR.Game/SPEAR.Game.csproj`

**Interfaces:**
- Produces:
  - `EwWarningManager.GetHighestThreatState(ObjectBase unit) -> WarningThreatState`
  - `EwWarningManager.TryGetMostUrgentMissileThreat(ObjectBase unit, out Missile missile, out WarningThreatState state, out float trueBearingDeg, out Globals.Frequency band) -> bool`
  - `WarningOverhaulPatch.DelegateEvasionToAi` (`internal static bool`)
  - `CicStateQuery.TryGetOrientLoad(ObjectBase host, out int airActive, out int airQueued, out int surfaceActive, out int surfaceQueued) -> bool`
- Consumes: Task 1 (`OverlayWindowIds.AiDebug`).

- [ ] **Step 1: Add `GetHighestThreatState` and zero-GC `TryGetMostUrgentMissileThreat` to `EwWarningManager.cs`, and strip `m.CurrentTarget != unit || m._targetLost` from `ReconcileAutonomousThreateningMissile` (ranking by `IgnoresMissile` and `distSq` over observable threats).**
- [ ] **Step 2: Add `internal static bool DelegateEvasionToAi;` guard at the top of `WarningOverhaulPatch.AdvancedMissileEvasionOnFixedUpdatePrefix`.**
- [ ] **Step 3: Create `src/SPEAR.CIC/CicStateQuery.cs` with cached `AccessTools.FieldRef` readers for vanilla `AI` orient queues combined with `CicSurfaceOrientLane.TryGetCounts`.**
- [ ] **Step 4: Register `AI` pillar in `src/SPEAR.Game/SpearPlugin.cs` and add `../SPEAR.AI/**/*.cs` to `src/SPEAR.Game/SPEAR.Game.csproj`.**

---

### Task 3: `SPEAR.AI` Core Lifecycle, Runtime State & Shared Observation Helper

**Files:**
- Create: `src/SPEAR.AI/AiPlugin.cs`
- Create: `src/SPEAR.AI/AiRuntimeState.cs`
- Create: `src/SPEAR.AI/AiObservationHelper.cs`

**Interfaces:**
- Produces:
  - `AiPlugin.InitializeCore(ManualLogSource, ConfigFile)` / `Shutdown()` / `IsActive`
  - `AiRuntimeState` (zero-GC scratch lists, `GetOrSetChaffFirstSeen`, `ClearChaffFirstSeen`, `RecordEvasionLastSeen`, `ClearEvasion`, `CaptureEvasionSpeed`, `TryConsumeEvasionSpeedRestore`, `RemoveUnit`, `Reset`)
  - `AiObservationHelper.IsMissileObservable(ObjectBase observer, Missile missile)`
  - `AiObservationHelper.TryGetPlottedPosition(ObjectBase observer, ObjectBase target, out Vector3 knownUnityPos)`
  - `AiObservationHelper.ClassifyDispenser(AmmunitionParameters ap, bool isAirborneLauncher)`
  - `AiObservationHelper.ClassifyMissileThreat(ObjectBase observer, Missile missile)`
- Consumes: Tasks 1–2 (`AiSafetyMath`, `EwWarningManager`, `IrDecoyCatalog`, `RfCountermeasureCatalog`, `SeekerStateManager`).

- [ ] **Step 1: Implement `AiPlugin.cs` (sets `WarningOverhaulPatch.DelegateEvasionToAi = true` on activate, `false` on shutdown; hooks `SceneManager.sceneUnloaded` to call `AiRuntimeState.Reset()`).**
- [ ] **Step 2: Implement `AiRuntimeState.cs` with `SpeedRequest` snapshot struct (storing original `SpeedRequest` + evasion-commanded `SpeedRequest` so mid-evasion player speed edits are never clobbered, and preserving `ConstantMach` vs `ConstantSpeed`).**
- [ ] **Step 3: Implement `AiObservationHelper.cs` using strict sensor gating (RWR/MAWS via `EwWarningManager`, own `PlottingTable`, and short-range daylight visual lookout via `SensorUtils` / `EnvironmentSnapshot`; never `isDangerous()`). Reuses `SPEAR.Seeker` / `SPEAR.Core` `IrDecoyCatalog` + `RfCountermeasureCatalog` for dispenser classification.**

---

### Task 4: Player-Order Safety, EMCON Leaks & ECM Bugfixes

**Files:**
- Create: `src/SPEAR.AI/Patches/PlayerSafetyAndEmconPatch.cs`
- Create: `src/SPEAR.AI/Patches/EcmBugfixPatch.cs`

**Interfaces:**
- Consumes: Task 1 (`AiSafetyMath`), Task 3 (`AiRuntimeState`).

- [ ] **Step 1: Implement `PlayerSafetyAndEmconPatch.cs`:**
  - `ObjectBase.setWaypointTask` Postfix for player `Aircraft`: when issuing a new manual waypoint while in `AdvancedMissileEvasion` or `EvadeMissile`, add the active evaded missile to `_ignoredMissiles` and set `IsFinished = true`.
  - `Aircraft.CeaseFire` Prefix/Postfix: also abort legacy `_state_defaultEvasion` (`EvadeMissile`) cleanly.
  - `AdvancedMissileEvasion.onEnter`/`onExit` & `EvadeMissile.onEnter`/`onExit`: preserve full `SpeedRequest` snapshot, skip overriding speed when `!aircraft.AllowCombatSpeedControl`, and only restore on exit if untouched mid-evasion. Also exit `EvadeMissile.onFixedUpdate` immediately when `aircraft._playerCommandOverride` is true.
  - Transpilers on `CAP.onEnter`/`onUpdate`/`onExit`, `CombatAirPatrol.onEnter`, `EngageAirContact.onEnter`: guard `setTelegraph` with `AllowCombatSpeedControl` and guard `SensorSystemRadar.Enable()` / `EnableAirSearchRadars()` with `ShouldAllowStateRadarEnable` **before** calling `Enable()`.
  - Transpiler on `UnitFormation.CheckForRadarScan`: fix `RadarParameters.Role.Air` shutoff time to `ResolveAirScanShutoffTime(GameTime.missionElapsedTime, 3.0)` and assign `_lastRadarStation = station`.
- [ ] **Step 2: Implement `EcmBugfixPatch.cs`:**
  - `ECM.stopJammmingTarget` Prefix fixing `!_parentECMSystem._associatedTarget == (bool)target`.
  - `SensorSystemECM.OnUpdate` & `OnFixedUpdate` Transpilers replacing `_associatedTarget.GetMapVehicle(_associatedTarget._taskforce)` with `_associatedTarget.GetMapVehicle(_baseObject._taskforce)`.
  - Leave `ECM.SelfScreenNoisePower` untouched (`SPEAR.EW` `SelfScreenEmconPatch` owns it).
- [ ] **Step 3: Add `ObjectBase.OnDestroy` cleanup hook calling `AiRuntimeState.RemoveUnit`.**

---

### Task 5: Honest Threat Gating & Countermeasure Discipline

**Files:**
- Create: `src/SPEAR.AI/Patches/HonestThreatGatingPatch.cs`
- Create: `src/SPEAR.AI/Patches/CountermeasureGatingPatch.cs`

**Interfaces:**
- Consumes: Tasks 1–3 (`AiSafetyMath`, `EwWarningManager`, `AiRuntimeState`, `AiObservationHelper`).

- [ ] **Step 1: Implement `HonestThreatGatingPatch.cs`:**
  - `ObjectBase.CheckForThreateningMissile` Prefix: zero-GC observable ranking (no LINQ, no `CurrentTarget`/`_targetLost`).
  - `AI.TryStartDefensiveJam` Prefix: RWR/MAWS-driven defensive jam respecting `ReactionTime.SoftKillReadyAfter`; targets `_associatedTarget` only if plotted in own `PlottingTable`, otherwise bearing-only geo-jamming along `trueBearingDeg`.
  - `Aircraft.ShouldEvadeMissile` Prefix: checks `_ignoredMissiles`, `_playerCommandOverride`, strict observability (`AiObservationHelper.IsMissileObservable`), and kinematic turn-time check.
  - Unified `AdvancedMissileEvasion.onFixedUpdate` Prefix (runs via `WarningOverhaulPatch.DelegateEvasionToAi`): yields immediately on `_playerCommandOverride`, preserves `EwWarningManager.IsEligibleAutonomousThreat` lost-link steering, and exits via `AiSafetyMath.EvaluateMissileTrackExit` (`maxCoastSeconds = 4.0`).
  - `AI.CanWaitForPlayerAawSalvoResolution` Prefix & `ObjectBase.GetAamMissileInterceptPriority` Prefix: replace `CurrentTarget`/`CurrentIntendedTargetObject` peeks with `AiSafetyMath.IsVesselAlongMissileAxis` corridor matching (failing safe to `false` / `100`).
  - `AI.AutoAttackOpponentInRange` Transpiler/helper: replace direct `missile.CurrentTarget == _baseObject` peek with closing-axis observable check.
- [ ] **Step 2: Implement `CountermeasureGatingPatch.cs`:**
  - `WeaponSystemChaff.OnUpdate` Prefix (zero-GC): enforces `Inoperable`, `Globals._testIsUnitDefenseActive`, `WeaponStatus.Hold`, strict observability, `IrDecoyCatalog`/`RfCountermeasureCatalog` suitability, `ReactionTime.SoftKillReadyAfter`, and `_reactionRange`.
  - `AdvancedMissileEvasion.onEnter` Transpiler replacing unconditional `LaunchChaff()` with `TryLaunchEvasionCountermeasures(_aircraft)`.

---

### Task 6: Verification, Forensic Re-Audit & Manual QA Sheet

**Files:**
- Create: `tests/manual/SPEAR-AI-01-SafetyAndGating.md`

- [ ] **Step 1: Run `.\scripts\test-offline.ps1` and `.\scripts\build-package.ps1` (solo, never concurrently).**
- [ ] **Step 2: Run multi-pass forensic audit over the diff (math/units/bounds, lifecycle/resets/toggles/Harmony signatures vs `.game-ref/Seapower-Scripts/`, IL transpiler anchor checks, zero-GC hot loops, domain naming).**
- [ ] **Step 3: Fix any findings, re-run affected tests + full suite & package.**
- [ ] **Step 4: Write `tests/manual/SPEAR-AI-01-SafetyAndGating.md`, deploy `dist\SPEAR\SPEAR.Game.dll` to local Sea Power (if unlocked), push branch, and open PR (do NOT merge until manual QA passes).**
