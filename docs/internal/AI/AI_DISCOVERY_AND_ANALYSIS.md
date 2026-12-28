# AI Discovery & Vanilla Tactical AI Audit

**Key finding:** Vanilla Sea Power already ships a live 3-tier `TacticalDoctrine` system (`Taskforce → UnitFormation → ObjectBase`), multi-ship deconfliction in `AI.CheckIfAlreadyHandled()`, aircraft evasion (`AdvancedMissileEvasion`), BVR cranking, and strike/ASW state machines — while several larger AI namespaces (`SeaPowerAI/`, `AIPlayer`, `TaskForceAI`, `WeaponAllocator`) are unused or disabled WIP. `SPEAR.AI` should **extend, fix, and unify** the active vanilla systems on top of SPEAR's real-world physics (`RCS`, `IR`, `CEC`, `EW`, `Radar`, `Seeker`, `Guns`, `CIC`) — **not** replace them or fight native player orders/OODA settings.

[AI index](README.md) · [CIC boundary](../CIC/README.md) · [CIC discovery](../CIC/CIC_DISCOVERY_AND_ANALYSIS.md) · [Shared crew skill contract](../Shared/CREW_SKILL.md)

## Scope & Evidence

Static audit against `.game-ref/Seapower-Scripts/` and `src/` on SPEAR `main`. No product code changes, builds, or live runs were performed for this discovery pass.

---

## 1. Already in Vanilla (Keep & Honor as Baseline)

### 1.1 Doctrine Hierarchy & UI
- **3-tier inheritance tree** (`Seapower/TacticalDoctrine.cs:674-842`): `Taskforce.TacticalDoctrine` → `UnitFormation.TacticalDoctrine` → `ObjectBase.TacticalDoctrine`. Child items inherit `ParentSetting.ResolvedValue` when `IsSet == false`.
- **25 doctrine knobs** (17 exposed in UI; 8 `*Telegraph` settings saved to `options.ini` `[Tactics]` but omitted from category lists; `_submarineSettings` is empty).
- **UI & Persistence:** `SeapowerUI/TacticalDoctrineContentView.cs`, `TacticalDoctrineViewModel.cs` (3 tabs: Global / Formation / Unit). Formation overrides save to `{tfName}_Formation{n}_TacticalDoctrine` (`SaveLoadManager.cs:2189`); unit overrides save in the unit INI section (`SaveLoadManager.cs:2407`). Root `Taskforce.TacticalDoctrine` overrides are not saved to mission/save files (`IsOverrideable == false` when `ParentSetting == null`).
- **Typed enums:** `PlayerAASalvoSize { One, Two, Saturation }`, `AircraftBombAttackProfile { Automatic, PopUp, LevelAttack, DiveAttack, Toss }` (`Toss` filtered from UI), `RtbCondition { AllAamExpended, AllAamAndGunExpended }`, `Bomb.SonobuoyDeployState`.

### 1.2 Engagement, Deconfliction, Salvo Sizing & OODA
- **Unit auto-engage loop** (`AI.OnFixedUpdate`, `AI.cs:620-833`): runs every `1f * Mathf.Max(1f, _crew._autoEngageCheckMultiplier * ReactionTime.ScaleFor(_baseObject))` seconds (`ProcessContacts → CheckRetreatAfterWeaponsExpended → _objectToDestroy → WeaponStatus.Hold check → GetPossibleTargetsList → WarmUp → PrepareLaunchersForClosingThreats → AutoFireGunsInRange → Sub volley/cued → AutoAttackOpponentInRange`).
- **Multi-ship deconfliction** (`AI.CheckIfAlreadyHandled`, `AI.cs:2182-2439`; `ReactionTime.CanDeconflictTargets`, `ReactionTime.cs:334-372`): checks 20 s `attackBracket` timers (`_taskforceMissileTargets` / `_taskforceTorpedoTargets`), sums `_saturationValue` across `_incomingWeapons`, iterates `_taskforceUnits` for queued `_currentEngageTasks` and active launcher/hardpoint engagements.
- **Player shoot-look-shoot** (`AI.CanWaitForPlayerAawSalvoResolution`, `AI.cs:2605-2722`): computes TTI vs interceptor resolution time + `FastestLauncherReadyTime + 3s + flyout + 2s` for player vessels under `Two` or `Saturation`.
- **OODA integration:** `ReactionTime` global/side scales (`Observe`, `Orient`, `Act`, `SoftKillReadyAfter`) — keep and honor native player settings (already extended by `SPEAR.CIC` and `SPEAR.EW`).
- **Unused / disabled vanilla stubs (do not rely on):** `SeaPowerAI/*`, `AIPlayer` (`IsForcedToDisable = true` at `AIPlayer.cs:77`), `TaskForceAI` (`OnUpdate`/`OnFixedUpdate` empty), `WeaponAllocator` / `AI.BidOnEngagement` (instantiated, never called), `Taskforce.CheckASuWAssignment` (never called).

### 1.3 Defensive Maneuvering, Countermeasures & EMCON
- **Active aircraft evasion:** `AircraftStates/AdvancedMissileEvasion.cs` (priority `1`, `Globals.useAdvancedEvasion == true`, gated for player units by `OptionsManager.Instance.AircraftMissileEvasion`). Legacy fallback `EvadeMissile.cs` (priority `2`); dead code `MissileEvasion.cs` (never wired).
- **BVR Cranking:** `AircraftStates/EngageAirContact.cs:211-306` (`Pursuit.Cranking()`) cranks to radar gimbal edge (`_horizontalViewArc ± 5°`) at `> 4.0 nmi` while guiding weapons. (Other maneuvers in that file — `Chandelle`, `Immelman`, `SplitS`, `HighYoYo`, `Scissors`, `BreakTurn` — are dead code.)
- **Ships & Helos:** Ships have `CounterLaunch` and `TorpedoEvasion` only; neither ships nor helicopters have missile evasion states.
- **Countermeasures:** `WeaponSystemChaff` drives both naval chaff rockets and aircraft chaff/flare dispensers (`Ammunition.Type.Chaff`, no separate Flare type in vanilla). Three paths fire chaff: `WeaponSystemChaff.OnUpdate()`, `ObjectBase.HandleEngageTasks()` (checks `SoftKillReadyAfter`), and `AdvancedMissileEvasion.onEnter()` (`LaunchChaff()`).
- **Auto-jamming & EMCON:** `AI.UpdateAutoJamming()` (`AI.cs:5899-6167`, air-only), `AI.UpdateJammerPositioning()` (`AI.cs:6169-6284`), `ObjectBase.setEMCON()` / `CheckEMCON()`, `ForceEmconAction`, and `UnitFormation.CheckForRadarScan()`.

### 1.4 Strike, Precision Weapons, Support & ASW
- **Airstrike state machine** (`AirStrike.cs:109-136`): `AssigningAircraft → WaitForSupportStrike → Launch → AssembleAndDepart → Transition → (BombingRun | MissileAttack | SEAD | JammerAttack) → Retreat`.
- **Attack profiles:** `EngageSurfaceContact.cs` supports `Automatic`, `LevelAttack`, `PopUp → DiveAttack`, and `Toss`.
- **Laser designation plumbing:** `HighlightWithLaserTask` + `SensorSystemsLink.findLaserDesignatorFromTaskForceLink` + `WeaponSystem.PrepareLaserDesignator` + `LaserSeeker.setGuidingSystem` + `Aligning.IsLaserGuardAlignment`. (No AI ever issues `HighlightWithLaser`.)
- **Aerial refueling plumbing:** `RefuelTask` + `SupplySystem` (`IsAerialRefuelSystem`). `Aircraft.TryStartEmergencyRefuel()` (`Aircraft.cs:555`) is explicitly player-only.
- **Stations:** `AI.UpdateAirStations()` (`AI.cs:1110-1133`) places `AEW` at `0.67 * _currentCAPRadius` directly on `_threatBearing`, `CAP` at `1.0 * _currentCAPRadius` (`{0°, ±40°, ±75°}`), and `MPA` at `_currentMPARadius`.
- **ASW:** Formation `ASW` sprint/drift/baffle-clear in `VesselStates/`, full submarine cycle + `TorpedoEvasion` in `SubmarineStates/`, dipping-sonar `SearchLow`/`SearchHigh` in `HelicopterStates/MaritimePatrol.cs`, and `MPA.cs` (60 s ON / 300 s EMCON).

---

## 2. Verified Vanilla Bugs, Omniscient Leaks & Realism Gaps

### 2.1 Player-Order Safety & EMCON Violations
1. **Priority deadlock (`Aircraft.cs:531-539`):** Both `PlayerOverride` and `AdvancedMissileEvasion` have Priority `1` with strict `>` transitions — `PlayerOverride` blocks evasion from starting, and active evasion blocks manual course orders (`OrderSetCourse`) from preempting it.
2. **`AllowCombatSpeedControl` (`!_speedSetByPlayer`) ignored:** `AdvancedMissileEvasion`, `EvadeMissile`, `CAP`, `CombatAirPatrol`, and `EngageAirContact.onEnter()` override player-locked speed, and `AdvancedMissileEvasion.onExit()` restores `_previousDemandedSpeedInKnots`, clobbering any speed edit made during evasion.
3. **`Aircraft.CeaseFire()` (`Aircraft.cs:1942-1959`)** handles aborting `AdvancedMissileEvasion` but ignores legacy `EvadeMissile`.
4. **EMCON leaks in aircraft states:** `CAP.onEnter()` (`CAP.cs:22-28`), `CombatAirPatrol.onEnter()` (`CombatAirPatrol.cs:30-37`), and `EngageAirContact.onEnter()` (`EngageAirContact.cs:723-726`) unconditionally enable `_airSearchRadars` without checking `_excludeFromAIRadarRoutine` or `Emcon.Value`.
5. **Auto-jamming has no player guard:** `AI.UpdateAutoJamming()` (`AI.cs:595`) runs for player air units too and sets `ecmSystem.IsOn.Value = true` directly (`AI.cs:5990, 6155, 6221`), bypassing `CanAutomaticallyBreakForcedEmcon()`.
6. **Radar scan pulse timer bug (`UnitFormation.cs:1853`):** Air-search scan sets `_turnOffAirSearchRadarsTime = 3.0;` instead of `GameTime.missionElapsedTime + 3.0;` — after `t = 3s`, AI air-search scan pulses shut off on the very next frame. `_lastRadarStation` (`L1865-1877`) is never assigned.
7. **Fleet-wide panic on alert (`Taskforce.cs:958-993`, `AI.cs:4919-4938`):** `Taskforce.RaiseAlert()` forces `panic = true` whenever `AIPlayer.IsForcedToDisable` (always `true`), flipping every AI unit to `WeaponStatus.Free` and turning all active sensors ON simultaneously (even under ARM threat).
8. **`ECM.SelfScreenNoisePower()` (`ECM.cs:253-282`)** ignores `IsOn.Value` / `Emcon.Value` *(already patched by `SPEAR.EW` `SelfScreenEmconPatch` at `Priority.High` — do not duplicate)*, and **`ECM.stopJammmingTarget()` (`ECM.cs:302`)** has a C# operator-precedence bug (`!_parentECMSystem._associatedTarget == (bool)target`).

### 2.2 Remaining Omniscient Peeks & OODA Bypasses
*(Note: `SPEAR.CIC` already replaced `ObjectBase.isDangerous` for missiles/torpedoes and guarded `AI.ProcessContacts`, and `SPEAR.EW` replaced `RaiseMissileAlert` / `RegisterRadarLockWarningSource`.)*
1. `AI.AutoAttackOpponentInRange()` (`AI.cs:1921, 1953`), `AI.CanWaitForPlayerAawSalvoResolution()` (`AI.cs:2611`), and `ObjectBase.GetAamMissileInterceptPriority()` (`ObjectBase.cs:12839-12845`) peek at enemy `missile.CurrentTarget` / `CurrentIntendedTargetObject`.
2. `Aircraft.ShouldEvadeMissile()` (`Aircraft.cs:1964-1996`) and `AdvancedMissileEvasion.onFixedUpdate()` (`AdvancedMissileEvasion.cs:102`) read `CurrentTarget`, `_targetLost`, `ConnectionLostForever`, `IsMotorBurning`, and true velocity vector.
3. `Missile.IsGivingRWRWarning()` (`Missile.cs:1649-1662`) checks `CurrentTarget == target` without verifying actual RWR sensor presence, band, horizon, or detection.
4. `AI.TryStartDefensiveJam()` (`AI.cs:5957-6004`) scans `ObjectsManager._listOfAllObjects` for any missile with `CurrentIntendedTargetObject == _baseObject` — even undetected missiles/shooters under EMCON.
5. `SensorSystemECM.cs:107, 165` looks up the **enemy's** plotting table (`_associatedTarget.GetMapVehicle(_associatedTarget._taskforce)`) instead of `_baseObject._taskforce`.
6. `AI.MaxHostileFleetValue()` (`AI.cs:4220-4238`), `TaskForceAI.SearchForAirstrikeCandidates()` (`TaskForceAI.cs:42`), `AI.AutoAttackArea()` (`AI.cs:3197`), and `AI.AircraftAttackByClick()` (`AI.cs:3320`) read unspotted ground-truth units.
7. `WeaponSystemCIWS.AquireTarget()` (`WeaponSystemCIWS.cs:544-643`) ignores `WeaponStatus.Hold` for `_threats` and has no multi-mount deconfliction *(check coordination with `SPEAR.Guns` before touching)*.
8. **Chaff/flare OODA & type bypass:** `WeaponSystemChaff.OnUpdate()` (`WeaponSystemChaff.cs:89-118`) and `AdvancedMissileEvasion.onEnter()` (`L49`) bypass `ReactionTime.SoftKillReadyAfter`, dump all ready dispensers simultaneously (`LaunchChaff()`), never re-dispense during evasion, and do not distinguish RF chaff from IR flares.

### 2.3 Deconfliction, Salvo Sizing & Doctrine Gaps
1. `CheckIfAlreadyHandled()` (`AI.cs:2182-2439`) reads `targetObject._incomingWeapons` without checking taskforce ownership; double-counts own launched missiles when `!CanDeconflictTargets` (`L2210` + `L2330`); uses strict `>` (`MissileDefenseHandled`, `L2591, 2602`) masking behind a `0.01f` magic seed; and `WeaponSystemLauncher` only counts as `1` shot while executing even with `_linkedFire` / multi-shot tasks.
2. **No incremental residual salvo:** If a ship needs 3 missiles (`Saturation`) and 1 is in flight, `CheckIfAlreadyHandled` returns `false` and `AutoAttackSalvoSize` fires 3 more (4 total).
3. `ReactionTime.CanDeconflictTargets()` (`ReactionTime.cs:357-370`) grants formation-wide Tier-4 deconfliction if *any* single ship in the formation is Tier ≥ 4 (even to a Tier-0 ship).
4. `AI.AutoAttackSalvoSize()` returns `1` for all surface-ship AShMs (1-per-tick trickle fire), while `AI.SelectLauncherAmmoForAutoEngage()` picks the longest-range SAM blindly (dumping SM-2ER at 3 nmi leakers) and uses `ignoreAspect: true` RCS (`AI.cs:2834`).
5. Doctrine toggles (`AASalvoSize`, `ShipsOnWeaponsTightEngageHostileAircraft`, `ShipsAutoUseSAMsAgainstSurfaceTargets`, `ShipsAutoUseAntiShipMissilesAgainstSurfaceTargets`, `FightersDoNotEngageAntiShipMissiles`) are hardcoded `IsPlayerObject`-only.
6. Missing AWS/CIC Doctrine Statements: `Auto-Special`, `Auto-Semi-Auto`, `Auto-SM`, `Manual`, configurable SLS/SSL/SSS per threat class, WRA range/target rules, FEZ/MEZ deconfliction, and Area-AAW Coordinator assignment.
7. `AI.GetPossibleTargetsList()` bugs: duplicate `LandUnitSubType.Port` check (`L5621`) and inverted `MissionType.AntiSub` check (`!processedObject.isAirTarget()`, `L5657`).
8. `TacticalDoctrineViewModel.Dispose()` (`L109-111`) is empty (event listener leak); `OptionsManager.cs:936` vs `1229` disagrees on `SubmarineLoiterTelegraph` default (`1` vs `0`); all 8 `*Telegraph` settings are absent from UI category lists.
9. `ObjectBase.HandleEngageTasks()` (`L4404`) assigns gun `EngageTask` to every matching in-arc gun turret, overwriting `_executingEngageTask` without priority checks.
10. `Taskforce.CheckASWAssignment()` (`Taskforce.cs:1373-1418`) has empty stubs for Aircraft, Helicopter, and Submarine loops.

### 2.4 Evasion vs. `SPEAR.IR` / `SPEAR.Seeker` Physics
- `AdvancedMissileEvasion.DetermineStrategy()` (`L65-86`) sets `_goingCold = true` whenever `TTI > 3s`, never re-evaluates in `onFixedUpdate()`, ignores seeker type (`ARH`/`SARH`/`RC`/`IR`/`IIR`/`ARM`) and Doppler notch vs CW radars, dives to `_presetAltitudes[0]` in **full wet afterburner** without updating `_aircraft._telegraph` (blinding vanilla IR while turning the aircraft into a beacon for `SPEAR.IR`!), and never throttles to dry/idle + flares against IR missiles.
- No weapon-bay door discipline exists (`AircraftAnimation.openCloseBayDoors` is hardcoded to `usn_s-3a`).

### 2.5 Strike, Precision Munitions, Support & ASW vs. `SPEAR.Seeker` / `SPEAR.EW`
- **Zero cloud/overcast checks** in `AirStrikeStates/` or `AircraftStates/` — under `SPEAR.Seeker` Phase 4 overcast gating, AI LGB/TV strikes climb above cloud base and stall in `LaserCantPaintTarget`; `FormLoadoutsList()` (`AssigningAircraft.cs:234`) still selects daylight-only TV/LGB loadouts at night/overcast.
- `Aligning.IsLaserGuardAlignment()` (`L88-115`) lets self-designators overfly the target (`180°` inside 90% pod range), tripping SPEAR's `>12°` ventral pod masking.
- `ObjectBase.cs:8625-8635` checks `GetOwnLaserDesignatorRange()` only for `Ammunition.Type.Bomb`, omitting `LaserHoming` missiles (`AGM-123`, `AGM-65E`, `Kh-25L/29L`).
- `WeaponSystemHardpoint.CheckRange()` (`L1277`) enforces LOBL nose-cone FOV check for all non-datalink guided bombs (even LOAL LGBs).
- `SensorSystemLaserDesignator.TryDesignateTargetWithLaser()` (`L76-79`) skips FOV/night/LOS when `IsHoldingLaserGuardFor`; `WeaponSystem.PrepareLaserDesignator()` (`L2150, 2167`) double-adds targets to multi-channel pods; `LaserSeeker.setGuidingSystem()` (`L28`) checks `HasLaserDesignationSucceeded(..., initiating: false)` before adding.
- `AirStrikeStates/SEAD.cs` is an empty stub; `JammerAttack.cs:96` orbits jammers at **20 nmi** (inside SAM WEZ) with a `/ (Count - 1)` divide-by-zero risk when count is `1`; `AirStrike._escortFighters` is never populated; `EngageSurfaceContact.ChangeIngress()` (`L856`) is dead code (`DesiredAltitude != null` is always true); `BombingRun.BeginAttack` calls `AutoAttackByClick` twice; `MissileAttack.cs:122` uses raw `MajorStdDev` without `TMAContext.KField.Data * 4f`; `AI.GetClosestIntersectionDistance` (`L1146`) double-subtracts `ownPosition`.
- Zero AI buddy-lasing; zero AI tanker launch/orbit/refueling (`TryStartEmergencyRefuel` is player-only); AEW sits directly down `_threatBearing` at `0.67 * _currentCAPRadius` radiating continuously.
- ASW bugs: discarded `new ClearBafflesListening` (`Vessel.cs:130`); missing `Mathf.Abs()` makes **all port turns 8× slower** in `FormationSprint.cs:90`, `FormationDrift.cs:114`, and `FormationClearBafflesListening.cs:92`; dead wire-exit branch in `VesselStates/TorpedoEvasion.cs:88`; `SubmarineStates/ClearBafflesTurningBack.cs:65` wipes `CourseCommand`; `HelicopterStates/MaritimePatrol.cs` never wires `LaySonobouys`/`SpiralSearch`; `AircraftStates/MaritimePatrol.cs` is gated behind `Globals.useExperimentalAircraftAI = false`; ground-truth omniscience in ASW evasion/TMA (`TorpedoEvasion`, `BuildContactSolution`, `SafeToGoShallow`).

---

## 3. Existing SPEAR Cross-Pillar Touchpoints & Required Helper Hooks

### 3.1 Existing Patches to Coordinate (Do Not Duplicate or Collide)
- **Completely unpatched today:** `AIPlayer`, `TacticalDoctrine`, `EngageTask`, `WeaponSystemChaff`, `AirStrikeStates/*`, `EngageSurfaceContact`, `UnitFormation.CheckForRadarScan`.
- **Existing patches to coordinate with:**
  - `SPEAR.CIC`: `AI.GetOrientCost`, `AI.OrientPriority`, `AI.ProcessContacts`, `AI.IsProcessed`, `ReactionTime.DatalinkTier` (`High`), `ReactionTime.IsDatalinkSource` (`High`), `ObjectBase.isDangerous`.
  - `SPEAR.EW`: `AI.CheckCAPLaunch`, `AI.CheckAirstrikeLaunch`, `AI.UpdateTaskforceCuedMissileTargets`, `AI.GetPossibleTargetsList`, `AI.CheckForRaiseAlert`, `AI.TryStartDefensiveJam`, `AI.UpdateOffensiveAutoJam`, `AI.UpdateJammerPositioning` (**two Prefixes — high collision risk**), `ReactionTime.*` C2 postfixes, `Taskforce.RaiseAlert`, `Taskforce.updateDataLinkStart`, `AdvancedMissileEvasion.onFixedUpdate` (**high collision risk — yields/coordinates with `SPEAR.AI` evasion**), `ObjectBase.setEMCON` / `CanAutomaticallyBreakForcedEmcon` / `CheckEMCON` / `RaiseMissileAlert` / `CheckForThreateningMissile`.
  - `SPEAR.CEC`: `AI.SelectLauncherAmmoForAutoEngage` (`First`/`Last` EMCON LOR scope), `ObjectBase.HandleEngageTasks` (`First`/`Last`).
  - `SPEAR.Seeker`: `AttackTask.OnExecute` (overcast/night/masking laser gate), `HighlightWithLaserTask.OnExecute`.
  - `SPEAR.Guns`: owns `WeaponSystemCIWS` & `WeaponSystemGun` firing/track/director loops.

### 3.2 Small Cross-Pillar Helper Hooks Needed
1. **`SPEAR.EW` (`EwWarningManager`):** Add non-player `GetHighestThreatState(ObjectBase unit)` (current `GetHighestSelectedUnitState` returns `None` for `!IsPlayerObject`) and zero-alloc `TryGetMostUrgentMissileThreat(...)`.
2. **`SPEAR.EW` (`WarningOverhaulPatch`, `RacetrackOrbitPatch`):** Add clean yield/delegation seams on `AdvancedMissileEvasion.onFixedUpdate` and `AI.UpdateJammerPositioning` before `SPEAR.AI` modifies evasion/standoff behavior.
3. **`SPEAR.Seeker`:** Extract `CanUnitDesignateTarget(...)` and `CanTvAmmoEngageTarget(...)` for pre-launch weather/night/masking checks.
4. **`SPEAR.Seeker` / `SPEAR.Radar`:** Add convenience Doppler-notch feasibility queries wrapping existing `RfPropagationMath` / `RadarPropagationMath` + catalog lookups.
5. **`SPEAR.CIC`:** Add `CicStateQuery.TryGetOrientLoad(...)` for air + surface CIC queue load.
6. **`SPEAR.Game`:** Register `AI` pillar in `SpearPlugin.cs`, `OverlayWindowIds` (next free ID: `8952`), and `SPEAR.Game.csproj`.

### 3.3 GC & Threading Rules
- All `AI`, `ObjectBase`, `Taskforce`, and `WeaponSystem*` loops run on the **Unity main thread**.
- `ObjectBase.HandleEngageTasks()`, `WeaponSystemLauncher.OnUpdate()`, and `WeaponSystemCIWS.AquireTarget()` (up to 100 Hz) are hot paths: any `SPEAR.AI` hook must be **strictly zero-allocation** (no LINQ, closures, or per-call `List`/`HashSet`; reuse scratch buffers and cache per-taskforce per-tick snapshots keyed on `GameTime.missionElapsedTime`).

---

## 4. Phased Rollout Plan (Issue #36)

| Phase | Domain Focus | Key Deliverables |
| --- | --- | --- |
| **Phase 1** | **Foundation, Player-Order Safety & Honest Threat/CM Gating** | Register `SPEAR.AI` pillar + small cross-pillar helpers (`EW` threat query, `CIC` orient load, `Game` registration); fix `PlayerOverride` vs evasion deadlock, `AllowCombatSpeedControl`, EMCON leaks (`CAP`/`CombatAirPatrol`/`EngageAirContact`), `AI.UpdateAutoJamming` player/EMCON guards, `ECM.stopJammmingTarget` bug *(noting `SelfScreenNoisePower` is already handled by `SPEAR.EW`)*, and `CheckForRadarScan` `= 3.0` timer bug; remove remaining `CurrentTarget` omniscience from AI engagement/evasion/defensive-jam and `SensorSystemECM` enemy-table lookup; gate chaff/flare auto-dispense on `ReactionTime.SoftKillReadyAfter` + RF-vs-IR threat type. |
| **Phase 2** | **Multi-Ship Deconfliction, Salvo Sizing & AWS Doctrine Statements** | Fix `CheckIfAlreadyHandled` double-count, taskforce ownership, residual salvo math, and Tier-4 formation leak; add AWS Doctrine Statements (`Auto-Special`, `Auto-Semi-Auto`, `Auto-SM`, SLS/SSL per threat class, WRA range/target rules, FEZ/MEZ deconfliction); fix blind longest-range SAM selection & surface AShM 1-per-tick trickle fire; apply doctrine to AI taskforces too; fix `TacticalDoctrineViewModel.Dispose()` and telegraph/submarine UI gaps. |
| **Phase 3** | **RWR-Gated Defensive Notching & Signature Discipline** | Overhaul `AdvancedMissileEvasion` (via `SPEAR.EW` seam) for seeker-aware tactics: dynamic drag-then-notch + look-down dive vs Pulse-Doppler ARH/SARH, kinematic/terrain + chaff vs CW/RC, dry/idle throttle + break + flares vs IR/IIR, and non-psychic exit; add stealth aspect/bay discipline (`SPEAR.RCS`), IR/afterburner discipline (`SPEAR.IR`), and threat-WEZ-aware EW/anti-ARM cooperation (`SPEAR.EW`). |
| **Phase 4** | **Weather-Aware Strike, Precision Envelopes, Buddy-Lasing & Support** | Cloud-deck / night-aware loadout filtering & below-overcast ingress/release (`SPEAR.Seeker` Phase 4); fix `LaserHoming` missile range (`AGM-123` etc.), LOAL LGB release, glide-weapon envelopes, and ventral-masking-safe `Aligning` Laser Guard; add AI buddy-lasing; implement `AirStrikeStates/SEAD`, fighter escort assignment, threat-aware `JammerAttack` standoff, offset AEW positioning, and AI tanker/refueling. |
| **Phase 5** | **ASW Tactics & Future-Pillar Hooks** | Fix vanilla ASW state bugs (8× slow port turns, sub baffle-clear course wipe, helo/MPA sonobuoy deployment, omniscient torpedo evasion) coordinated with Stage 5 `SPEAR.Sonar`; reserve clean seams for `SPEAR.BMD` shoot-look-shoot and `SPEAR.AirOps` WOD/cyclic ops. |
