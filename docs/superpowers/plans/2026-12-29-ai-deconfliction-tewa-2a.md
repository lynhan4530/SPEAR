# PR 2A: AI Deconfliction, Residual Salvos, TEWA Layered SAM & Vanilla Fixes — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (inline TDD in this session) to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fix multi-ship deconfliction, residual salvo accounting, TEWA layered SAM selection, surface AShM salvos, and vanilla doctrine/target-list/gun/alert bugs in `SPEAR.Core` and `SPEAR.AI` targeting Sea Power `[stable]` (`0.9.3-261216b+`).

**Architecture:** All deterministic engagement math (residual salvo sizing, deduplicated saturation accumulation, TEWA candidate scoring & Keep-Out evaluation, AShM default salvos, deconfliction gating, multi-turret gun overwrite guard, telegraph clamping, and unit-aware alert propagation filtering) lives in pure C# under `src/SPEAR.Core/AiEngagementMath.cs` with offline tests in `tests/SPEAR.Core.Tests/`. Focused Harmony patches under `src/SPEAR.AI/Patches/` bind those pure helpers to `[stable]` game methods without duplicating existing `SPEAR.CEC`, `SPEAR.CIC`, `SPEAR.EW`, `SPEAR.RCS`, or `SPEAR.Guns` hooks, and without adding any PR 2B UI/doctrine code or `DoctrineUiPrototypePatch.cs`.

**Tech Stack:** C# / `.NET Standard 2.1`, Unity 2022.3 Mono, BepInEx 5.4.21, Harmony 2.2, `dotnet run` offline test harness (`tests/SPEAR.Core.Tests`, `.NET 8`).

**Spec:** [2026-12-28-ai-deconfliction-and-aws-doctrine-design.md](file:///g:/Project/SPEAR/docs/superpowers/specs/2026-12-28-ai-deconfliction-and-aws-doctrine-design.md) (Section 5 — PR 2A only).

## Global Constraints

- Work strictly inside isolated worktree `G:\Project\SPEAR-ai-2a` on branch `feat/ai-deconfliction-tewa-2a` branched off `main` (`52aa819`). Never touch or compile `DoctrineUiPrototypePatch.cs`.
- Target Sea Power branch: `[stable]` (`G:\Project\SPEAR\.game-ref\stable\Seapower-Scripts\`). No `if (default) else (beta)` branches in feature code.
- Zero `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, config keys, log tags, or UI labels.
- Zero GC allocations on hot paths (`AI.CheckIfAlreadyHandled`, `AI.SelectLauncherAmmoForAutoEngage`, `ObjectBase.HandleEngageTasks`, `Taskforce.RaiseAlert`, `AI.CheckForRaiseAlert`). Reuse static scratch collections.
- No ExtendedGuidance additions.
- Version bump: PR 2A is `MINOR` (`0.37.1.0` → `0.38.0.0`), updating both `SpearPlugin.Version` and `SpearLoaderPlugin.PluginVersion`.
- Coordinate cleanly with existing hooks:
  - `SPEAR.CEC`: `SelectLauncherAmmoForAutoEngage` (`First`/`Last` EMCON LOR scope) & `HandleEngageTasks` (`First`/`Last`).
  - `SPEAR.CIC`: `ReactionTime.DatalinkTier` (`High` postfix).
  - `SPEAR.EW`: `C2AttackPatch` (`ReactionTime.CanDeconflictTargets` postfix, `Taskforce.RaiseAlert` scope), `HojAndDefensiveEmconPatch` (`AI.CheckForRaiseAlert` prefix), `EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable`, `EwC2AttackManager.TryGetVictimState`.
  - `SPEAR.RCS`: `RadarEchoAndAspectPatches.GetFcrDetectionRangeAspectPatch` (honors `ignoreAspect: false`).
  - `SPEAR.Guns`: preserves undisturbed turret engage tasks / spotting solutions.
- Do not merge branch or delete it until user confirms manual QA passes.

## Review Focus

1. **NaN / Infinity / zero closing speed in TEWA Keep-Out and residual salvo math:** Non-finite distances, zero target speed, or receding targets must never produce `NaN` flyout times, false Keep-Out rejections, or infinite loop counts.
2. **Duplicate weapon counting across `_incomingWeapons` and `_launchedWeapons`:** When `!CanDeconflictTargets` (or when a weapon appears in both lists), deduplication by `WeaponBase.UniqueID` must count each live own weapon exactly once; `WeaponBase.UniqueID == 0` fallback or null references must not crash.
3. **WRA explicit saturation override precedence:** When `AutoEngageRules.SaturationSalvo(...)` returns non-null (even `0`), SPEAR's default air/missile and surface AShM residual salvo math must yield strictly to the WRA result.
4. **Zero-threshold saturation (`threshold <= 0f`):** A target with `MissilesToSaturateValue <= 0f` or `TorpedoesToSaturateValue <= 0f` must never be treated as already saturated with `0` committed shots.
5. **Alert propagation role/EMCON/Hold/sub/auxiliary preservation:** `Taskforce.RaiseAlert`, `UnitFormation.RaiseAlert`, and `AI.CheckForRaiseAlert` must never touch player taskforce units, never clobber `WeaponStatus.Hold`, never break forced EMCON on silent strike aircraft or submarines without an observed identified inbound weapon, never light up unarmed auxiliaries/merchants/tankers, and never let `Taskforce._isOnAlert` permanently silence a second formation 80+ nm away.

---

### Task 1: Pure-C# `AiEngagementMath` & Offline Unit Tests (TDD)

**Files:**
- Create: `src/SPEAR.Core/AiEngagementMath.cs`
- Modify: `tests/SPEAR.Core.Tests/Program.cs`

**Interfaces:**
- Produces in `namespace SPEAR.Core`:
  - `public enum TewaInterceptGateResult { Pass, OutOfRange, KeepOutViolation, LowCapabilityPk }`
  - `public readonly struct TewaCandidateInput` (fields: `MaxRangeUnity`, `MinRangeUnity`, `MissileSpeedUnity`, `MaxAttackVelocityKnots`, `SpeedPenaltyMultiplier`, `AttackAltMinUnity`, `AttackAltMaxUnity`, `OutOfAltitudePenalty`, `BaseKillProbability`, `GuidanceSystemPenalty`, `SizePenaltyMultiplier`, `HasWarmUp`, `MagazineReloadTime`, `LauncherReadySeconds`, `HasFreeLauncherAndDirector`)
  - `public readonly struct TewaTargetInput` (fields: `CurrentDistUnity`, `ClosingSpeedUnity`, `ProjectedFriendlyDistUnity`, `ProjectedClosingSpeedUnity`, `KeepOutDistUnity`, `TargetSpeedKnots`, `TargetAltOverClutterUnity`, `IsPoppingUp`, `IsSeaSkimmer`, `IsMissile`, `SamDefenceBonus`, `TargetSizeFactor`, `IsPlayerShooter`)
  - `public readonly struct TewaCandidateScore` (fields: `Gate`, `EffectiveRangeUnity`, `EstimatedPk`, `TimeToInterceptSec`, `KeepOutMarginSec`, `IsPreferredShortRangeTier`)
  - `public static class AiEngagementMath`:
    - `public static bool IsSameTaskforce(int shooterTaskforceId, int weaponTaskforceId)`
    - `public static bool IsSaturationMet(float committedValue, float offset, float threshold)`
    - `public static int RemainingLauncherSalvoShots(int salvoFireAmount, int currentShotInSalvo)`
    - `public static int ComputeDefaultAirResidualSalvo(float missilesToSaturateValue, float committedSaturationValue, int maxChannelOrSalvoCap, int readyAmmoCount)`
    - `public static int ComputeDefaultAshmResidualSalvo(float missilesToSaturateValue, int committedAshmRounds, int readyAmmoCount, int maxRounds = 16)`
    - `public static bool ShouldIncludeInLinkedFireShotLimit(bool isTorpedo, bool isVessel, bool isMissile, bool isAutoAttack, bool isAirTarget)`
    - `public static bool CanUnitDeconflict(bool isVessel, bool alwaysAllowDeconfliction, bool reactionTimeEnabled, int minDatalinkTier, int ownDatalinkTier, bool isC2Isolated)`
    - `public static float EstimateSamInterceptPk(in TewaCandidateInput candidate, in TewaTargetInput target, float interceptFloor = 0.05f)`
    - `public static TewaCandidateScore EvaluateTewaCandidate(in TewaCandidateInput candidate, in TewaTargetInput target, float minAdequatePk = 0.35f, float minRangeSafetyMarginUnity = 0f, float keepOutBufferSec = 0f)`
    - `public static int SelectBestTewaCandidate(TewaCandidateScore[] scores, TewaCandidateInput[] candidates, int count)` (zero-GC; prefers shortest `MaxRangeUnity` among `Pass` + `HasFreeLauncherAndDirector`, falls back to best `KeepOutMarginSec` / `EstimatedPk` / fastest `LauncherReadySeconds` among non-`OutOfRange` candidates with free launcher, returns `-1` if none usable)
    - `public static bool ShouldOverwriteGunMount(bool isInoperable, bool isOffline, bool incomingIsAutoAttack, bool mountIsExecuting, bool mountIsDifferentTarget, bool mountIsAutoEngaging, int mountTaskPriority, int incomingTaskPriority)`
    - `public static int ClampTelegraph(int value)` (clamps to `0..5`)
    - `public static bool IsUnitWithinAlertCommsReach(bool sameFormation, float distUnity, float maxCommsDistUnity, bool hasTier3PlusDatalinkLink)`
    - `public static bool ShouldAlertEnableUnitSensors(bool isPlayerTaskforce, bool isDestroyed, bool isC2Isolated, bool ewSuppressRadar, bool isSubmarine, bool isUnarmedAuxiliary, bool isForcedEmcon, bool hasObservedIdentifiedInboundWeapon, bool withinCommsReach)`
    - `public static bool ShouldAlertEscalateWeaponsFree(bool isPlayerTaskforce, bool isDestroyed, bool isC2Isolated, bool isWeaponsHold, bool isWeaponsTight, bool isUnarmedAuxiliary, bool withinCommsReach, bool hasObservedIdentifiedInboundWeapon)`

- [ ] **Step 1: Write failing offline tests in `tests/SPEAR.Core.Tests/Program.cs`**
  Call `CheckAiEngagementMath();` covering:
  - Deduplicated saturation threshold (`0f` seed, `>= threshold - 1e-4f`, `threshold <= 0f` never auto-satisfied).
  - Remaining launcher salvo shots (`salvo=4, shot=1 -> 3`, `salvo=0 -> 1`, `shot>=salvo -> 1`).
  - Default air residual salvo (Player & AI parity, channel cap, ready ammo cap, already saturated -> 0, partial committed -> exact residual, NaN inputs safe).
  - Default AShM residual salvo (warship `sat>=2` -> min 2, tiny `sat<=1` -> 1, cap 16, ready ammo cap, subtracts committed friendly AShMs).
  - Linked-fire shot limit flag (`_isAutoAttack` AAW missile = true, manual/auto surface AShM = true, torpedo = true, manual AAW missile = false).
  - `CanUnitDeconflict` (own Tier-4 allowed, Tier-0 denied even if formation mate is Tier-4, C2-isolated Tier-4 denied, bypasses respected).
  - TEWA layered SAM selection:
    - Close sea-skimmer inside PD-SAM & Area SAM envelopes selects shorter-range PD-SAM (ESSM/SA-N-9/RAM over SM-2ER/SA-N-6).
    - Target at `currentDist = 18 nm` outside 10 nm PD-SAM selects 40 nm Area SAM even if lead-projected range is smaller.
    - Mach 3.2 high-diver where PD-SAM has low Pk escalates to Area SAM.
    - Fast vampire where slow-reacting / marginal PD-SAM fails Keep-Out margin against projected friendly vessel escalates to faster / higher-Pk SAM.
    - Emergency leaker where ALL candidates fail strict Keep-Out falls back to fastest-reacting / highest-Pk usable candidate.
    - Busy/no-director candidate skipped in favor of free adequate candidate.
    - NaN/zero closing speed handled safely without NaN scores.
  - Gun overwrite guard (inoperable/offline skipped, manual task protected from auto-attack, higher-priority task `1 < 3` protected on different target, same target or lower-priority auto task allowed).
  - Telegraph clamping (`-2 -> 0`, `3 -> 3`, `9 -> 5`).
  - Alert propagation filtering (player taskforce untouched, `WeaponStatus.Hold` preserved, `Tight -> Free` on reachable combatant, C2-isolated / EW-suppressed / sub / unarmed auxiliary / forced-EMCON silent without inbound weapon, broken only on observed identified inbound weapon, 80 nm unlinked formation excluded, Tier 3+ link included).
  - Zero-GC check across 50,000 iterations of `EvaluateTewaCandidate` + `SelectBestTewaCandidate`.
- [ ] **Step 2: Run `dotnet run --project .\tests\SPEAR.Core.Tests -c Release` and verify compilation fails (missing `AiEngagementMath`)**
- [ ] **Step 3: Implement `src/SPEAR.Core/AiEngagementMath.cs`**
- [ ] **Step 4: Run `dotnet run --project .\tests\SPEAR.Core.Tests -c Release` and verify ALL tests PASS (including 0 B allocation)**
- [ ] **Step 5: Commit `feat(core): add AiEngagementMath with offline tests`**

---

### Task 2: Deconfliction, `CheckIfAlreadyHandled`, Residual Salvo & Linked-Fire Patches

**Files:**
- Create: `src/SPEAR.AI/Patches/DeconflictionAndSalvoPatch.cs`
- Modify: `src/SPEAR.AI/AiRuntimeState.cs` (add per-unit last-check saturation snapshot slot & reset/remove cleanup)

**Interfaces:**
- Consumes: `AiEngagementMath`, `EwC2AttackManager.TryGetVictimState` (for `LocalPlotOnly` / `NoDeconflict`), `ReactionTime.DatalinkTier`.
- Produces: `DeconflictionAndSalvoPatch` Harmony patches on:
  - `ReactionTime.CanDeconflictTargets` (Prefix returning `false` — removes formation-mate Tier-4 leak, checks own `DatalinkTier >= minDatalinkTier` AND not EW C2-isolated, preserves vanilla bypasses).
  - `AI.CheckIfAlreadyHandled` (Prefix returning `false` — zero-GC implementation preserving `[stable]` timers, RBU short-circuit, `onlyUsePD`, `ignoreAutomatic`, air/vessel closure checks, `AutoEngageRules.GetSaturationGoal`/`SaturationGoalMet`, while fixing: (a) `!CanDeconflictTargets` double-count via reusable `HashSet<int>` of `WeaponBase.UniqueID`, (b) taskforce-ownership filter on `_incomingWeapons`, (c) `0f` accumulator seed + `IsSaturationMet`, (d) `RemainingLauncherSalvoShots(launcher._vwp._salvoFireAmount, currentShotInSalvo)`, and (e) storing `(targetId, committedRounds, committedMissileValue, committedTorpedoValue)` in `AiRuntimeState`).
  - `AI.AutoAttackSalvoSize` (Postfix — when `targetObject` is a surface vessel/land unit and ammo is AShM Missile, return `ComputeDefaultAshmResidualSalvo`; when `targetObject.isAirTarget()` and `ammo._ap._type == Missile` and `_baseObject is Vessel`, return `Mathf.Max(1, Mathf.CeilToInt(targetObject.MissilesToSaturateValue))` for **both** Player and AI).
  - `AI.AutoAttackOpponentInRange` (Transpiler — remove the `!_baseObject.IsPlayerObject` asymmetry so AI vessels also use residual salvo math with `GuidedSalvoPerTarget` cap, and subtract committed saturation/rounds on default WRA path while strictly honoring non-null `AutoEngageRules.SaturationSalvo(...)` overrides).
  - `ObjectBase.HandleEngageTasks` (Transpiler — expand `flag6` via helper `ShouldIncludeInLinkedFireShotLimit` so surface AShMs respect `_shotsToFire` and decrement accurately by `num6`).

- [ ] **Step 1: Inspect `AI.cs:2745-2758` IL anchors & `ObjectBase.cs:4502` IL anchors against `.game-ref/stable/Seapower-Scripts/`** (and check `AiRuntimeState` cleanup hook)
- [ ] **Step 2: Implement `AiRuntimeState` saturation-check slot & `DeconflictionAndSalvoPatch.cs`**
- [ ] **Step 3: Build `src/SPEAR.Game/SPEAR.Game.csproj` in Release and verify zero compiler errors/warnings**
- [ ] **Step 4: Commit `feat(ai): fix CanDeconflictTargets, CheckIfAlreadyHandled double-count, residual salvos, and AShM linked fire`**

---

### Task 3: TEWA Layered SAM Selection & Aspect-Aware RCS Burn-Through

**Files:**
- Modify: `src/SPEAR.AI/Patches/HonestThreatGatingPatch.cs` (make `FindClosestFriendlyVesselAlongAxis` `internal static` for zero-duplication reuse)
- Create: `src/SPEAR.AI/Patches/TewaWeaponSelectionPatch.cs`

**Interfaces:**
- Consumes: `AiEngagementMath.EvaluateTewaCandidate`, `AiEngagementMath.SelectBestTewaCandidate`, `HonestThreatGatingPatch.FindClosestFriendlyVesselAlongAxis`.
- Produces:
  - `AI.SelectLauncherAmmoForAutoEngage` Prefix/Postfix/Transpiler:
    - Transpiler: replace `ldc.i4.1` passed as `ignoreAspect` to `RadarCalculator.createRadarEcho` (at `AI.cs:3594`) with `ldc.i4.0` so jamming burn-through always respects target aspect RCS (works cleanly with `SPEAR.RCS` `RadarEchoAndAspectPatches`).
    - When `_baseObject is Vessel` engaging an air/missile target (and `!radarsOnly`, and not submarine missile mode), collect all passing AAW SAM candidates (`ap._type == Missile && ap._targetType == AAW`) using reusable static arrays/lists (zero-GC), evaluate each against **`currentDist`** (`magnitude`, NOT lead-projected `dist`), compute projected friendly vessel along missile axis via `FindClosestFriendlyVesselAlongAxis` (falling back to firing ship for aircraft / non-closing targets), and select the optimal layered SAM via `AiEngagementMath.SelectBestTewaCandidate`! Non-AAW/non-vessel ammo selection keeps vanilla behavior intact.
    - Respects `SPEAR.CEC`'s `First`/`Last` EMCON LOR scope on `SelectLauncherAmmoForAutoEngage` by running at default priority.

- [ ] **Step 1: Verify `SelectLauncherAmmoForAutoEngage` `createRadarEcho` call signature & local slots in `.game-ref/stable/Seapower-Scripts/Seapower/AI.cs`**
- [ ] **Step 2: Expose `FindClosestFriendlyVesselAlongAxis` as `internal static` in `HonestThreatGatingPatch.cs`**
- [ ] **Step 3: Implement `src/SPEAR.AI/Patches/TewaWeaponSelectionPatch.cs`** (zero-GC candidate buffers, aspect RCS transpiler, TEWA layered SAM selection, safe fallback on non-AAW ammo)
- [ ] **Step 4: Build `src/SPEAR.Game/SPEAR.Game.csproj` in Release and verify zero compiler errors**
- [ ] **Step 5: Commit `feat(ai): add TEWA layered SAM selection and aspect-aware burn-through`**

---

### Task 4: Vanilla Doctrine, Target-List, Gun Overwrite & Unit-Aware Alert Fixes

**Files:**
- Create: `src/SPEAR.AI/Patches/VanillaFixesAndAlertPatch.cs`

**Interfaces:**
- Consumes: `AiEngagementMath.ClampTelegraph`, `AiEngagementMath.ShouldOverwriteGunMount`, `AiEngagementMath.IsUnitWithinAlertCommsReach`, `AiEngagementMath.ShouldAlertEnableUnitSensors`, `AiEngagementMath.ShouldAlertEscalateWeaponsFree`, `EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable`, `EwC2AttackManager.TryGetVictimState`, `ReactionTime.DatalinkTier`.
- Produces: Harmony patches on:
  1. `AI.GetPossibleTargetsList` (Transpiler — replace duplicate `LandUnitSubType.Port` (`ldc.i4.1`? verify enum int in `LandUnitParameters.cs`) with `LandUnitSubType.Bridge` inside the `MissionType.AntiStructures` branch).
  2. `TacticalDoctrineViewModel.Dispose` (Postfix — unsubscribe `_selectedObject.PropertyChanged`, `_selectedFormation.PropertyChanged`, and call `item.RulePanel?.Detach()` across all `Tabs`).
  3. `TacticalDoctrine.InitializeAircraftSettings` / `InitializeHelicopterSettings` / `InitializeShipSettings` / `InitializeSubmarineSettings` (Postfixes — insert `*TransitTelegraph` and `*LoiterTelegraph` into `_aircraftSettings`, `_helicopterSettings`, `_shipSettings`, `_submarineSettings`) + `TacticalDoctrineValueViewModel.Value` setter Prefix (clamp `0..5` when `_labelKey` is `"TransitTelegraph"` or `"LoiterTelegraph"`).
  4. `ObjectBase.HandleEngageTasks` (Transpiler — inject `ShouldAssignGunMount(gunWeapon, task)` guard into the `_obp._gunWeapons` propagation loop calling `AiEngagementMath.ShouldOverwriteGunMount`, protecting inoperable/offline mounts, manual tasks, and strictly higher-priority active tasks on different targets so `SPEAR.Guns` director claims remain intact).
  5. `Taskforce.RaiseAlert`, `UnitFormation.RaiseAlert`, `AI.CheckForRaiseAlert` (Prefixes returning `false` — remove unconditional `AIPlayer.IsForcedToDisable -> panic = true` fleet-wide flip; fix `Taskforce._isOnAlert` one-shot latch so localized alerts propagate per formation/group while still setting `_isOnAlert = true` for `CancelAlert`; preserve player taskforces & `WeaponStatus.Hold`; respect `EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable` & `EwC2AttackManager` C2 isolation; scope propagation to same formation, `<= 40 nm`, or active Tier 3+ C2 datalink link; keep subs, unarmed auxiliaries/merchants/tankers, and forced-EMCON units radar-silent unless directly threatened by an observed identified inbound weapon; only escalate `WeaponStatus.Tight -> Free`).

- [ ] **Step 1: Verify exact `LandUnitSubType` int values and `TacticalDoctrine` / `TacticalDoctrineValueViewModel` / `HandleEngageTasks` IL patterns**
- [ ] **Step 2: Implement `src/SPEAR.AI/Patches/VanillaFixesAndAlertPatch.cs`**
- [ ] **Step 3: Bump `SpearPlugin.Version` and `SpearLoaderPlugin.PluginVersion` to `0.38.0.0`**
- [ ] **Step 4: Run `.\scripts\test-offline.ps1` and verify all offline suites & naming checks pass**
- [ ] **Step 5: Commit `feat(ai): fix AntiStructures Bridge, doctrine disposal/telegraphs, gun guard, and localized alerts`**

---

### Task 5: Multi-Pass Forensic Audit, Build/Deploy, Manual QA Mission & PR 2A

**Files:**
- Create: `tests/manual/SPEAR-AI-02A-DeconflictionAndTewa.ini`
- Create: `tests/manual/SPEAR-AI-02A-DeconflictionAndTewa.md`

- [ ] **Step 1: Pass 1 & Pass 2 forensic audit** (check every Harmony signature against `.game-ref/stable/Seapower-Scripts/`, IL transpiler anchors, zero-GC hot paths, NaN/bounds, cross-pillar interactions with CEC/CIC/EW/RCS/Guns, naming policy, unit/coordinate scales). Fix any findings & add regression tests.
- [ ] **Step 2: Run `.\scripts\test-offline.ps1` and `.\scripts\build-package.ps1` (solo, never concurrent)**
- [ ] **Step 3: Author & verify manual QA mission `tests/manual/SPEAR-AI-02A-DeconflictionAndTewa.ini` + `.md`** (verifying every unit/loadout ID against vanilla Sea Power `.ini` files: layered SAM ship vs sea-skimmer + Mach 3+ high-diver, Tier-0 + Tier-4 formation, surface AShM coordinated salvo, multi-turret gun priority, localized alert with distant formation + auxiliary + sub + Hold escort).
- [ ] **Step 4: Deploy `dist\SPEAR\SPEAR.Game.dll` (and `SPEAR.stable.bin` if updated) + manual QA mission to Steam Sea Power folder**
- [ ] **Step 5: Push `feat/ai-deconfliction-tewa-2a` and open PR 2A via `gh pr create` with concise summary, version bump (`0.37.1.0 -> 0.38.0.0`), test table, and manual QA instructions (HOLD merge until user confirms manual QA passes)**
