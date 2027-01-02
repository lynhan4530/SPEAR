# SPEAR.AirOps Wave 1C Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Deliver dynamic capability-driven multi-role air-wing allocation, shared-magazine/squadron/VTOL atomic dry-run, cyclical turnaround lookahead, honest observed-kill BDA memory with DEAD-only fallback, `<= 50 nmi` consolidated CAP/Alert-5 umbrellas, and amphibious `LHA`/`LHD` + attack-helicopter ground-pound doctrine for `SPEAR.AirOps`.

**Architecture:** Pure Unity-free decision math and zero-GC scratch evaluators live in `src/SPEAR.Core/AirWingAllocatorMath.cs` (plus small extensions in `AirOpsCapAndAlertMath.cs` and `AirOpsStrikePlanMath.cs`). `AirOpsAtoCoordinator` builds a fresh per-pass `AirOpsDeckInventorySnapshot`, runs umbrella defense-first reservation, opportunity-cost scoring, and atomic dry-run, and **spawns and pre-assigns all package elements upfront** (`MainStrike`, `Jam`, `SEAD`, `Escort`, `Tanker`) via `AirOpsStrikeTag.PreAssignedLaunches` — bypassing vanilla `AssigningAircraft`'s hardcoded name pool while preserving native save/load fields and scripted `Trigger.CreateAirStrike` raids. Thin cross-pillar seams connect `WeatherStrikePatch` (direct optical filter), `JammerAndStrikeFixesPatch`/`SeadAndEscortPatch` (opportunistic dual-hatted ARM shots on safe EW orbits), and `AewAndTankerSupportPatch` (buddy-tanker opportunity-cost gating).

**Tech Stack:** C# (.NET Standard 2.1, Unity 2022.3 Mono), BepInEx 5.4.21, Harmony 2.2, `Seapower-Scripts.dll` `[stable]` (`0.9.3-261216b+`), `SPEAR.Core.Tests` console runner.

**Spec:** [docs/superpowers/specs/2026-12-31-spear-airops-wave-1c-design.md](../specs/2026-12-31-spear-airops-wave-1c-design.md)

## Global Constraints

- Work on a dedicated feature branch / isolated `git worktree` off `main` — never commit directly to `main`, and preserve existing uncommitted edits in the main checkout (`src/SPEAR.AirOps/`, `src/SPEAR.Core/`, `workshop/`, etc.).
- Domain naming only in C# identifiers, config keys, log tags, and UI strings: zero `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` tokens (enforced by `.\scripts\test-offline.ps1`).
- Strict real-world naval doctrine and Fog-of-War: read strictly `PlottingTable.LocalVehicles` and static catalog keys; **never** peek `key.IsDestroyed` on dormant/lost tracks (`HasLiveTrack && !IsDormant.Value && key.IsDestroyed` required for confirmed kills); **never** peek live enemy magazine counts.
- Zero per-frame allocations / LINQ / closures on hot paths; core scoring passes must allocate `0 B` in steady state (verified by GC test).
- Preserve 100% compatibility with player taskforces (no autonomous overrides), mission-scripted `Trigger.CreateAirStrike` raids, vanilla save/load, and `[AirOps] Enabled = false` fallback to `SPEAR.AI`.
- Zero *ExtendedGuidance* compatibility; zero edits to vanilla or Workshop `.ini` files.
- Hold PR merge until manual QA passes (push branch and open PR via `gh pr create`; do not merge without user confirmation).

## Review Focus

1. **Dormant / stale `LocalVehicles` track flips `key.IsDestroyed == true` out of sensor coverage:** Unmonitored OTH kills must stay in 20-minute threat memory instead of immediately downgrading SAM tier (covered in Task 2 & Task 6).
2. **Shared `_accountableAmmunition` underflow or `AIM-120` starvation across CAP/Alert-5 and swing-role strikers:** Reserving CAP/Alert-5 must deduct both airframes AND shared munitions before strike dry-run, and dry-run must refuse negative integer balances (covered in Task 1 & Task 4).
3. **Deck-state drift between upfront planning and `LaunchAircraftPrefix` (e.g., Alert-5 scramble eats reserved ammo/jets):** Package must proceed only if remaining viable strikers meet `>= 2` OR `>= 50%` and required support remains intact; otherwise abort/re-hold cleanly without launching a trickle (covered in Task 5).
4. **Attack helicopter `AirStrike` ceiling/fuel/mixed-speed bugs:** Helos must never enter a fixed-wing `AirStrike`, never receive fixed-wing `10,000–25,000 ft` altitudes, and never read `Aircraft.Ap` during marshal fuel checks (covered in Task 3 & Task 5).
5. **Monotonic lookahead deadline reset or stuck secondary target:** Landing another aircraft must never extend `FirstLookaheadHoldTime + MaxLookaheadWaitSec`, and `0`-ammo returning jets must never prolong a hold (covered in Task 1 & Task 4).

---

## File Map

| File | Responsibility |
| --- | --- |
| `src/SPEAR.Core/AirWingAllocatorMath.cs` *(new)* | Pure zero-GC structs & math: capability masks, opportunity-cost scoring, dual-hatted `EW+SEAD` ARM weighting & standoff gate, swing-role BVR escort credit, shared-ammo/squadron dry-run deduction, turnaround lookahead & monotonic deadline & emergency override, `<= 50 nmi` umbrella grouping, `LHA`/`LHD` restraint & attack-helo eligibility, launch-time drift viability. |
| `src/SPEAR.Core/AirOpsCapAndAlertMath.cs` *(modify)* | Add swing-role CAP fallback helper when pure-AA fighters are depleted on Wave 2+. |
| `src/SPEAR.Core/AirOpsStrikePlanMath.cs` *(modify)* | Add target-type weapon matching (`Naval` vs. `Land`) and DEAD-only fallback decision when standoff missiles = 0 vs. intact area-SAM. |
| `tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs` *(new)* | Full offline unit, edge-case, regression, and `0 B` GC allocation test suite. |
| `tests/SPEAR.Core.Tests/Program.cs` *(modify)* | Call `AirWingAllocatorTests.RunAll();`. |
| `src/SPEAR.AirOps/AirOpsRuntimeState.cs` *(modify)* | `AirOpsPreAssignedLaunch` struct/list on `AirOpsStrikeTag`, taskforce/cluster lookahead hold registry (monotonic deadline), BDA observed-kill & 20-min stale-track memory, save/load persistence, enriched `GetQaSnapshotJson()`. |
| `src/SPEAR.AirOps/AirOpsFuelAndReachHelper.cs` *(modify)* | Helicopter combat radius & fuel (`"helicopters"` folder), separate `ASuW` vs. `LandAttack` standoff ranges & missile counts, `_hasRockets`/`_hasSRAGM`, ARM count, `LaunchesRolling`/`LaunchesVertical`/`DeckParking` check. |
| `src/SPEAR.AI/Patches/WeatherStrikePatch.cs` *(modify)* | Expose `internal static` optical/night feasibility helper for direct invocation by `AirOpsFuelAndReachHelper` / `AirOpsAtoCoordinator` (zero duplicated logic). |
| `src/SPEAR.AirOps/AirOpsAtoCoordinator.cs` *(modify)* | Fresh per-pass `AirOpsDeckInventorySnapshot`, umbrella defense-first reservation, opportunity-cost scoring, atomic dry-run, upfront atomic spawn of all elements (`MainStrike` sibling wings, `Jam`, `SEAD`, `Escort`, `Tanker`), taskforce/cluster lookahead hold & emergency override, DEAD-only fallback, `LHA`/`LHD` & helo wings, `AllowBuddyTankerAutoLaunch(...)`. |
| `src/SPEAR.AirOps/Patches/CapAndAlertPatch.cs` *(modify)* | `<= 50 nmi` consolidated CAP/Alert-5 umbrella with immediate failover on closed/sunk/`> 50 nmi` covering CVN, CVN-anchored stations, multi-role CAP fallback when pure-AA depleted. |
| `src/SPEAR.AirOps/Patches/MultiShipLaunchPatch.cs` *(modify)* | Pre-assigned `(vtob, squadron, loadout, count)` launch path, launch-time drift viability guard, retire ad-hoc `LaunchPlannedEscorts` for pre-assigned ATO packages, low-alt/NOE assembly waypoint clamping for `Helicopter` wings. |
| `src/SPEAR.AirOps/Patches/CsgPackageAndTotPatch.cs` *(modify)* | Option A `AssigningAircraft.onEnter` pre-assignment bypass for ATO strikes, retire `WaitForSupportStrikeOnEnterPrefix` recount for upfront-spawned ATO packages, capability-based EW/SEAD counting for non-ATO fallback, `Helicopter._hp` marshal fuel read, enemy flight-deck `LHA`/`LHD` escort trigger, save/load preservation. |
| `src/SPEAR.AirOps/Patches/AtoStrikePlanningPatch.cs` *(modify)* | Read-only `PlottingTable` confirmed-kill (`HasLiveTrack && !IsDormant && IsDestroyed`) vs. stale-track BDA observer, taskforce/cluster lookahead hold gate, enemy flight-deck `LHA`/`LHD` `HighValue` priority. |
| `src/SPEAR.AirOps/Patches/AirOpsFlightProfilePatch.cs` *(modify)* | Low-altitude/NOE transit clamping (`500–1,000 ft` AGL, capped by helo ceiling) for `Helicopter` wings. |
| `src/SPEAR.AI/Patches/JammerAndStrikeFixesPatch.cs` *(modify)* | Opportunistic standoff ARM firing for dual-hatted `EW+ARM` jets while holding stable `EwRacetrackManager` orbits outside WEZ. |
| `src/SPEAR.AI/Patches/SeadAndEscortPatch.cs` *(modify)* | Expose shared honest emitter/ARM query helper used by `JammerAndStrikeFixesPatch` (no duplicated ESM/RWR query code). |
| `src/SPEAR.AI/Patches/AewAndTankerSupportPatch.cs` *(modify)* | Prefer dedicated `UnitRoles.Tanker` airframes first; gate non-`Tanker`-role buddy-tankers via `AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(...)` (critical-fuel override always allowed). |
| `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini` + `.md` *(new)* | Manual QA mission validating CVN + LHA/LHD + multi-role wing + Wave 2 lookahead + BDA + Workshop/custom loadout names. |

---

### Task 1: Core Multi-Role Allocator, Shared-Ammo Dry-Run, Dual-Hatted & Lookahead Math (`SPEAR.Core`)

**Files:**
- Create: `src/SPEAR.Core/AirWingAllocatorMath.cs`
- Modify: `src/SPEAR.Core/AirOpsCapAndAlertMath.cs`
- Modify: `src/SPEAR.Core/AirOpsStrikePlanMath.cs`
- Create: `tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs`
- Modify: `tests/SPEAR.Core.Tests/Program.cs`

**Interfaces:**
- Produces in `SPEAR.Core`:
  - `enum AirWingRoleFlags` (`None`, `CapAlert`, `Escort`, `Tanker`, `EwJam`, `Sead`, `AntiShip`, `LandAttack`, `GroundPound`)
  - `enum AirOpsTargetDomain` (`Naval`, `Land`)
  - `readonly struct AirWingCandidateInfo` (indices `BaseIndex`, `VtobIndex`, `SquadronIndex`, `LoadoutIndex`; `IsHelicopter`, `IsDedicatedTanker`, `IsDedicatedFighter`, `IsNightCapable`, `IsDeckLaunchSupported`, `RoleFlags`, `ArmCount`, `MaxArmRangeNm`, `AntiShipMissileCount`, `MaxAntiShipMissileRangeNm`, `LandAttackMissileCount`, `MaxLandAttackMissileRangeNm`, `MaxAamRangeNm`, `OrganicCombatRadiusNm`, `SpotSec`, `AmmoPointsCost`)
  - `readonly struct AirWingDemand` (`NeedAntiShip`, `NeedLandStrike`, `NeedSeadWeight`, `NeedEwCount`, `NeedEscortCredit`, `NeedTanker`)
  - `static class AirWingAllocatorMath`:
    - `public const float BvrEscortMinRangeNm = 25f;`
    - `public const float MaxSwingEscortCreditFraction = 0.50f;`
    - `public const float CapUmbrellaRadiusNm = 50f;`
    - `public const float MaxLookaheadWaitSec = 900f;`
    - `public const float EmergencyThreatFloorNm = 80f;`
    - `public const float EmergencyThreatAshmMarginNm = 20f;`
    - `public const float EscapingTargetReachFraction = 0.92f;`
    - `public const float BdaStaleTrackMemorySec = 1200f;`
    - `public static float ComputeDualHattedSeadCredit(bool hasJammer, int armCount, float maxArmRangeNm, AirOpsSamThreatTier tier, float targetMaxSamRangeNm, float safeEwOrbitRangeNm)`
    - `public static float ComputeSwingRoleEscortCredit(float maxAamRangeNm, bool isDedicatedFighter, bool isBuddyTanker)`
    - `public static float ComputeCappedSwingEscortCredit(float requiredEscortCredit, float dedicatedEscortCredit, float rawSwingEscortCredit)`
    - `public static float ComputeOpportunityCostScore(float baseRoleFit, int remainingProvidersOfOtherRole, int neededProvidersOfOtherRole, bool wouldEliminateLastProvider)`
    - `public static bool CanDeductAmmo(float currentAmmoPoints, float costPerUnit, int count, int[] availableAccountable, int[] costAccountable)`
    - `public static void DeductAmmo(ref float currentAmmoPoints, float costPerUnit, int count, int[] availableAccountable, int[] costAccountable)`
    - `public static float ComputeEmergencySurfaceThreatRadiusNm(float enemyMaxStaticAshmRangeNm)`
    - `public static bool ShouldEmergencyLaunch(float nearestHostileSurfaceNm, float enemyMaxStaticAshmRangeNm, float targetDistNm, float maxPackageReachNm, bool targetOpeningRange)`
    - `public static bool CanUpdateLookaheadHold(double firstHoldTimeSec, double nowSec, float maxWaitSec, float timingsMultiplier, bool hasPostCooldownAmmo, bool turningAroundMakesViable)`
    - `public static bool CanLaunchConcurrentSecondary(bool primaryHoldingLookahead, bool remainingAfterPrimaryPassesDryRun)`
    - `public static bool IsAmphibiousTargetAllowed(bool isAmphibiousWithoutStandoff, bool isLandTarget, AirOpsSamThreatTier targetSamTier, float targetDistNm, float maxReachNm, bool isClosingInsideArgRange)`
    - `public static bool IsAttackHeloEligible(bool isHelicopter, bool hasDirectAttackOrRocketOrAgmOrAshm, bool isAswOnly)`
    - `public static bool IsLaunchDriftViable(int viableStrikers, int requestedStrikers, bool requiredSupportIntact, AirOpsSamThreatTier tier)`
    - `public static bool IsWithinCapUmbrella(float distNm)`
  - `AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout(bool hasFighterUnitRole, string loadoutName, bool allowMultiRoleFallback)`
  - `AirOpsStrikePlanMath.SelectStrikePlanForDomain(in AirOpsStrikePlanInput input, AirOpsTargetDomain domain, bool standoffExhausted)` (includes `DEAD_ONLY_FALLBACK` when `standoffExhausted && tier >= MediumAreaSam`)

- [ ] **Step 1: Write failing tests in `tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs` and wire `AirWingAllocatorTests.RunAll();` in `Program.cs`**
  Cover:
  - `TestDualHattedSeadCredit`: `EA-18G` (2 HARMs = `0.5f` when `maxArmRangeNm >= safeEwOrbitRangeNm`; `0f` when `maxArmRangeNm` falls short of safe standoff vs. `HeavyAreaSam`); 4-HARM = `1.0f`.
  - `TestSwingRoleEscortCreditAndCap`: `AIM-120` (`>= 25 nm`) = `0.5f` capped at `50%` of required escort credit; `AIM-9` (`< 25 nm`) = `0f`; buddy-tanker = `0` strike credit.
  - `TestOpportunityCostPreservationAndPromotion`: Wave 1 scores `F/A-18F` above `F/A-18E` for `AntiShip` and preserves `F/A-18E` for `CAP`; Wave 2 (`F/A-18F` remaining = `0`) promotes `F/A-18E` with zero penalty collision.
  - `TestSharedAmmoDryRunAndUnderflowGuard`: `CanDeductAmmo` refuses negative/insufficient `_currentAmmo` or `_accountableAmmunition`; `DeductAmmo` decrements exact counts; reserving `CAP` `AIM-120`s first blocks strikers from stealing the last missiles.
  - `TestLookaheadMonotonicDeadlineAndAmmoGate`: `firstHoldTimeSec` + `900f / timingsMult` never resets; `hasPostCooldownAmmo = false` rejects hold; `ShouldEmergencyLaunch` fires at `<= max(80f, ashm + 20f)` or `dist >= 0.92f * maxReach` with opening range.
  - `TestConcurrentSecondaryGate`: blocked when primary holds and remaining pool cannot cover both.
  - `TestAmphibiousAndAttackHeloDoctrine`: non-standoff `LHA`/`LHD` holds back vs. `MediumAreaSam`/`HeavyAreaSam`, allows land/infra and closing `PointDefense`/undefended ARG vessels (`<= min(maxReach, 60f)`); attack helo excludes ASW-only loadouts.
  - `TestTargetDomainMatchingAndDeadOnlyFallback`: naval rejects land-only AGM; land rejects pure AShM; `standoffExhausted = true` vs. `HeavyAreaSam` selects `Sead` when viable else `Scrubbed = true` (never unescorted `Bomb`).
  - `TestLaunchDriftViability`: `>= 2` or `>= 50%` with intact support passes; lost required support against `MediumAreaSam`/`HeavyAreaSam` fails (except `Missile` `>= 2` matching Wave 1B rule).
  - `TestCapUmbrellaProximityAndFallback`: `49.9f` inside, `50.1f` outside; `IsCapEligibleRoleAndLoadout` allows multi-role when `allowMultiRoleFallback = true`, still rejects `Recon`.
  - `TestZeroGcAllocation`: warm up, measure `GC.GetAllocatedBytesForCurrentThread()` over 100 calls of core scoring & dry-run helpers, assert `0`.

- [ ] **Step 2: Run tests to verify failure**
  Run: `dotnet run --project .\tests\SPEAR.Core.Tests -c Release`
  Expected: FAIL (missing `AirWingAllocatorMath` and new helpers).

- [ ] **Step 3: Implement `src/SPEAR.Core/AirWingAllocatorMath.cs`, extend `AirOpsCapAndAlertMath.cs` and `AirOpsStrikePlanMath.cs`**
  - Implement all signatures above with `NaN`/`Infinity`/negative guards and constant string literals (no string interpolation on hot paths).
  - `ComputeOpportunityCostScore`: apply escalating penalty when `remainingProvidersOfOtherRole <= neededProvidersOfOtherRole` and highest penalty when `wouldEliminateLastProvider == true` (named constants so tuning stays centralized).
  - `CanUpdateLookaheadHold`: compute `effectiveMaxWait = Math.Clamp(maxWaitSec / SanitizeTimingsMultiplier(timingsMultiplier), 60f, maxWaitSec)` (if `timingsMultiplier >= 1000f`, `10f`), require `hasPostCooldownAmmo && turningAroundMakesViable && (nowSec - firstHoldTimeSec) < effectiveMaxWait`.

- [ ] **Step 4: Run tests to verify pass**
  Run: `dotnet run --project .\tests\SPEAR.Core.Tests -c Release`
  Expected: PASS (all existing + new `AirWingAllocatorTests`, `0 B` GC).

- [ ] **Step 5: Commit**
  ```bash
  git add src/SPEAR.Core/AirWingAllocatorMath.cs src/SPEAR.Core/AirOpsCapAndAlertMath.cs src/SPEAR.Core/AirOpsStrikePlanMath.cs tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs tests/SPEAR.Core.Tests/Program.cs
  git commit -m "feat(core): add dynamic multi-role allocator, lookahead, BDA, and LHA math"
  ```

---

### Task 2: BDA Memory, Pre-Assigned Launch State, Lookahead Hold Registry & QA Probe (`AirOpsRuntimeState`)

**Files:**
- Modify: `src/SPEAR.AirOps/AirOpsRuntimeState.cs`
- Modify: `tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs` (pure BDA stale-track decay helper tests if extracted to `AirWingAllocatorMath.EvaluateBdaThreatMemory`)

**Interfaces:**
- Consumes: `AirWingAllocatorMath.BdaStaleTrackMemorySec` (`1200f`)
- Produces in `SPEAR.AirOps`:
  - `internal struct AirOpsPreAssignedLaunch { public int AirbaseUid; public string VtobFileName; public string SquadronName; public string LoadoutName; public int Count; public bool IsEscort; public bool IsHelicopter; }`
  - `AirOpsStrikeTag.PreAssignedLaunches` (`List<AirOpsPreAssignedLaunch>`, initialized lazily only on ATO strikes)
  - `AirOpsStrikeTag.IsHelicopterWing` (`bool`)
  - `AirOpsStrikeTag.HasDualEwArmCapability` (`bool`)
  - `internal sealed class LookaheadHoldState { public double FirstHoldTimeSec; public double DeadlineSec; public string Reason; public int PrimaryReadyCount; public int PrimaryTurningAroundCount; }`
  - `AirOpsRuntimeState.TryGetOrStartLookaheadHold(int tfId, int clusterKey, double nowSec, float maxWaitSec, float timingsMult, out LookaheadHoldState hold)` (never resets `FirstHoldTimeSec` / `DeadlineSec` once started!)
  - `AirOpsRuntimeState.ClearLookaheadHold(int tfId, int clusterKey)`
  - `AirOpsRuntimeState.HasActiveLookaheadHoldForTaskforce(int tfId, double nowSec, out int primaryClusterKey)`
  - `AirOpsRuntimeState.RecordBdaLiveTrack(int tfId, int contactUid, AirOpsSamThreatTier tier, float samRangeNm, double nowSec)`
  - `AirOpsRuntimeState.RecordBdaConfirmedKill(int tfId, int contactUid)` (only called when `track.HasLiveTrack && !track.IsDormant.Value && key.IsDestroyed`)
  - `AirOpsRuntimeState.TryGetBdaRememberedThreat(int tfId, int contactUid, double nowSec, out bool confirmedSunk, out AirOpsSamThreatTier tier, out float samRangeNm)`
  - Enriched `GetQaSnapshotJson()` fields: `umbrellaSummary`, `lookaheadHolds`, `bdaMemoryCount`, `confirmedKillsCount`.

- [ ] **Step 1: Add pure `EvaluateBdaThreatMemory(bool isConfirmedSunk, bool hasLiveTrack, double lastLiveTrackSec, double nowSec, AirOpsSamThreatTier rememberedTier, float rememberedSamNm)` to `AirWingAllocatorMath.cs` + failing test in `AirWingAllocatorTests.cs`**
  Assert:
  - `isConfirmedSunk == true` → immediately returns `AirOpsSamThreatTier.None`, `0f`, `expired = true`.
  - `hasLiveTrack == false` with `nowSec - lastLiveTrackSec == 1199.0` → holds `rememberedTier` / `rememberedSamNm`.
  - `hasLiveTrack == false` with `nowSec - lastLiveTrackSec == 1201.0` → decays to `None` / `0f`, `expired = true`.

- [ ] **Step 2: Run `SPEAR.Core.Tests` to verify failure**
  Run: `dotnet run --project .\tests\SPEAR.Core.Tests -c Release`
  Expected: FAIL (`EvaluateBdaThreatMemory` not defined).

- [ ] **Step 3: Implement `EvaluateBdaThreatMemory` and extend `AirOpsRuntimeState.cs`**
  - Add `PreAssignedLaunches`, `IsHelicopterWing`, `HasDualEwArmCapability` on `AirOpsStrikeTag`.
  - Add `_lookaheadHoldsByTfCluster`, `_bdaMemoryByTfContact`, `_confirmedKillsByTf` cleared in `Reset()` on scene unload, shutdown, clock rewind, and save-load reset.
  - Ensure `TryGetOrStartLookaheadHold` preserves the original `FirstHoldTimeSec` and `DeadlineSec` if an entry already exists and has not expired.
  - Add `umbrellaSummary`, `lookaheadHolds`, `bdaMemoryCount`, `confirmedKillsCount` to `GetQaSnapshotJson()`.

- [ ] **Step 4: Build & run `SPEAR.Core.Tests`**
  Run: `dotnet run --project .\tests\SPEAR.Core.Tests -c Release; dotnet build .\src\SPEAR.Game\SPEAR.Game.csproj -c Release --no-restore`
  Expected: PASS and 0 build errors.

- [ ] **Step 5: Commit**
  ```bash
  git add src/SPEAR.Core/AirWingAllocatorMath.cs src/SPEAR.AirOps/AirOpsRuntimeState.cs tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs
  git commit -m "feat(airops): add BDA stale-track memory, monotonic lookahead holds, and pre-assignment tags"
  ```

---

### Task 3: Fuel/Reach Helper Extensions & Direct `WeatherStrikePatch` Seam

**Files:**
- Modify: `src/SPEAR.AI/Patches/WeatherStrikePatch.cs`
- Modify: `src/SPEAR.AirOps/AirOpsFuelAndReachHelper.cs`

**Interfaces:**
- Consumes: `FlightDeck.LaunchesRolling`, `FlightDeck.LaunchesVertical`, `FlightDeck.DeckParking`, `LoadoutSummary.GetCombatRadiusNmi`
- Produces:
  - `WeatherStrikePatch.IsLoadoutWeatherFeasible(VehicleTypeOnBoard vtob, Loadout loadout, bool isDark, float cloudBaseMeters, bool isNavalTarget)` (`public static bool` — returns `false` if night/overcast blocks an optical-dependent loadout with no safe below-deck release floor; reuses existing `EvaluateVehicleLoadout` logic with zero duplication)
  - Extended `LoadoutReachProfile`:
    - `IsHelicopter`, `ArmCount`, `AntiShipMissileCount`, `MaxAntiShipMissileRangeNm`, `AntiShipMissileSpeedKt`, `LandAttackMissileCount`, `MaxLandAttackMissileRangeNm`, `LandAttackMissileSpeedKt`, `MaxAamRangeNm`, `HasBombs`, `HasCluster`, `HasRockets`, `HasSragm`, `HasJammer`, `IsAswOnly`, `IsDeckLaunchSupported`, `IsWeatherFeasible`, `IsAmphibiousCapableStandoff`
    - `TryEvaluateLoadoutProfile(ObjectBase airbase, VehicleTypeOnBoard vtob, Loadout loadout, bool allowHelicopter, bool isDark, out LoadoutReachProfile profile)` (keep existing overload delegating with `allowHelicopter: false` for backwards safety until Task 4 switches over)

- [ ] **Step 1: Expose `WeatherStrikePatch.IsLoadoutWeatherFeasible` in `src/SPEAR.AI/Patches/WeatherStrikePatch.cs`**
  Reuse existing `EvaluateVehicleLoadout` + `GetAmmoOpticalFacts` + `EnvironmentSnapshot` (cloud base & sunlight intensity) without duplicating optical classification rules.

- [ ] **Step 2: Extend `AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile` for helicopters, split domains, ARM/AAM counts, and VTOL/`DeckParking` checks**
  - When `vtob._type == VehicleType.Helicopter`: resolve INI via `Utils.GetSOP("helicopters", vtob._fileName)?._ini` and call `LoadoutSummary.GetCombatRadiusNmi(unitIni, loadout.Name, nation, verticalLaunch: true, keepTanks: false)`.
  - Separate `ASuW` missile range/count from `LandAttack` missile range/count (never treat `LandAttack.None` as land-attack, never treat land-only AGM as ASuW).
  - Count `ArmCount` (`GuidanceType.AntiRadiationHoming`) and `MaxAamRangeNm` (`_targetType == Ammunition.Target.AAW`).
  - Mark `IsAswOnly` when loadout carries only torpedoes/sonobuoys/ASW missiles with zero bombs/rockets/SRAGM/AGM/AShM.
  - Check `deck.LaunchesRolling(vtob, ld.Name) || deck.LaunchesVertical(vtob, ld.Name)` for `VehicleType.VTOL` (respecting `VTOL_AllowedLoadouts`), and check `deck.DeckParking.AvailableCount(vtob, sq, ld.Name, false) >= 1` when `deck.DeckParking != null`.
  - Compute `IsWeatherFeasible` via `WeatherStrikePatch.IsLoadoutWeatherFeasible(...)`.
  - Check `LoadoutReachProfile` also handles `Helicopter` marshal fuel estimation via `EstimateHeloFuelForDistanceKg(Helicopter h, float distanceKm)` reading `h._hp`.

- [ ] **Step 3: Build `SPEAR.Game.csproj` (Release)**
  Run: `dotnet build .\src\SPEAR.Game\SPEAR.Game.csproj -c Release --no-restore`
  Expected: 0 errors, 0 new warnings.

- [ ] **Step 4: Commit**
  ```bash
  git add src/SPEAR.AI/Patches/WeatherStrikePatch.cs src/SPEAR.AirOps/AirOpsFuelAndReachHelper.cs
  git commit -m "feat(airops): extend reach helper for helicopters, split weapons, VTOL gates, and weather check"
  ```

---

### Task 4: Consolidated `<= 50 nmi` CAP/Alert-5 Umbrella & Buddy-Tanker Gating

**Files:**
- Modify: `src/SPEAR.AirOps/Patches/CapAndAlertPatch.cs`
- Modify: `src/SPEAR.AI/Patches/AewAndTankerSupportPatch.cs`

**Interfaces:**
- Consumes: `AirWingAllocatorMath.IsWithinCapUmbrella`, `AirOpsCapAndAlertMath.IsCapEligibleRoleAndLoadout`
- Produces:
  - `CapAndAlertPatch.TryFindCoveringUmbrellaBase(ObjectBase airbase, out ObjectBase coveringBase)` (returns the operational `<= 50 nmi` sibling base with strongest BVR/night fighter coverage — CVN before LHA; fails over immediately if covering deck closes, sinks, or moves `> 50 nmi`)
  - `CapAndAlertPatch.GetEffectiveLocalAlert5Quota(ObjectBase airbase, int totalFighters, int deckFighters)` (returns `0` for an LHA/sibling already covered by a CVN inside `50 nmi` while still keeping local defense when uncovered)
  - `AewAndTankerSupportPatch`: always picks dedicated `UnitRoles.Tanker` airframes before buddy-tankers, and calls `AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(tf, deck, vtob, anyCriticalLowFuelAirborne)` before launching a non-`Tanker`-role buddy-tanker.

- [ ] **Step 1: Update `CapAndAlertPatch.cs` for `<= 50 nmi` umbrella failover, CVN-anchored stations, and Wave 2+ multi-role CAP fallback**
  - In `CheckCAPLaunchPrefix`, `GetAvailableRoutineFighters`, `FlightDeckLaunchCapPrefix`, and `CountFighterInventory`: resolve covering umbrella base (`<= 50 nmi`, `CanLaunchFixedWing == true`, `!IsDestroyed`). When covered by a CVN with available BVR fighters, let the covering CVN carry the shared Alert-5 quota so an accompanying LHA's Harriers are freed; fail over back to local quota immediately if the CVN's deck closes, sinks, or drifts `> 50 nmi`.
  - Keep CAP stations anchored on the **covering CVN** (existing `Formation.Stations` behavior).
  - In `TrySelectBestFighterLoadout` / `HasAnyAamLoadout`: try pure-AA first (`allowMultiRoleFallback: false`); if none available on Wave 2+, retry with `allowMultiRoleFallback: true` (still excluding `Recon`).

- [ ] **Step 2: Update `AewAndTankerSupportPatch.cs` buddy-tanker gate**
  - In `TryFindBestTankerLoadout`: sort dedicated `UnitRoles.Tanker` first; when considering a non-`Tanker`-role airframe, call `AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(deck._baseObject._taskforce, deck, vtob, HasAnyCriticalLowFuelAirborne(tf))` (critical low fuel always bypasses deferral and logs nothing blocking rescue).

- [ ] **Step 3: Build & run `SPEAR.Core.Tests`**
  Run: `dotnet build .\src\SPEAR.Game\SPEAR.Game.csproj -c Release --no-restore; dotnet run --project .\tests\SPEAR.Core.Tests -c Release`
  Expected: 0 errors, PASS.

- [ ] **Step 4: Commit**
  ```bash
  git add src/SPEAR.AirOps/Patches/CapAndAlertPatch.cs src/SPEAR.AI/Patches/AewAndTankerSupportPatch.cs
  git commit -m "feat(airops,ai): add 50nm CAP umbrella failover, multi-role fallback, and buddy-tanker gate"
  ```

---

### Task 5: Capability-Driven Upfront Allocator in `AirOpsAtoCoordinator` & Option A Launch/Bypass Hooks

**Files:**
- Modify: `src/SPEAR.AirOps/AirOpsAtoCoordinator.cs`
- Modify: `src/SPEAR.AirOps/Patches/AtoStrikePlanningPatch.cs`
- Modify: `src/SPEAR.AirOps/Patches/MultiShipLaunchPatch.cs`
- Modify: `src/SPEAR.AirOps/Patches/CsgPackageAndTotPatch.cs`
- Modify: `src/SPEAR.AirOps/Patches/AirOpsFlightProfilePatch.cs`

**Interfaces:**
- Consumes: Tasks 1–4 (`AirWingAllocatorMath`, `AirOpsRuntimeState`, `AirOpsFuelAndReachHelper`, `CapAndAlertPatch`, `WeatherStrikePatch`).
- Produces:
  - `AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(Taskforce tf, FlightDeck deck, VehicleTypeOnBoard vtob, bool anyCriticalLowFuelAirborne) -> bool`
  - Upfront atomic spawn of ALL package elements (`MainStrike` sibling wings, `Jam`, `SEAD`, `Escort` entries, `Tanker`) with `AirOpsStrikeTag.PreAssignedLaunches` populated before `strike.init()`.
  - Wave 1C `[AI-DECISION]` telemetry codes: `ALLOC_DRYRUN_HOLD`, `WAVE_HOLD_LOOKAHEAD`, `WAVE_LAUNCH_EMERGENCY`, `BDA_ESCORT_SUNK_DOWNGRADE`, `DEAD_ONLY_FALLBACK`, `AMPHIB_HOLD_AREA_SAM`, `HELO_STRIKE_LAUNCH`, `BUDDY_TANKER_DEFER`.

- [ ] **Step 1: Wire read-only BDA observer & enemy flight-deck `LHA`/`LHD` priority in `AtoStrikePlanningPatch.cs`**
  - Add a lightweight read-only check on `PlottingTable` updates (`HasLiveTrack && !track.IsDormant.Value && key.IsDestroyed` → `RecordBdaConfirmedKill`; live track → `RecordBdaLiveTrack`). Never record confirmed kill on dormant/stale entries!
  - In `EstimateTargetPriority` (in `AirOpsAtoCoordinator.cs`) and `IsEnemyAirThreatPlausible` (in `CsgPackageAndTotPatch.cs`): treat identified enemy `UnitRoles.Landing` ships with `_obp?._flightDeck != null` as `HighValue` and plausible air threats.
  - Gate `CheckAirstrikeLaunchPrefix` against active taskforce/cluster lookahead holds (so Carrier B does not dribble during Carrier A's hold unless remaining ready pool passes both dry-runs).

- [ ] **Step 2: Build fresh per-pass inventory snapshot, opportunity-cost scorer, atomic dry-run, turnaround lookahead, DEAD-only fallback, `LHA`/`LHD` & helo rules in `AirOpsAtoCoordinator.cs`**
  - Snapshot every operational base's `_currentAmmo`, `_accountableAmmunition`, `DeckParking`, `(vtob, squadron)` counts, `IsAmphibiousDeck`, and capability profiles (zero persistent role assignments; zero-GC reusable scratch buffers).
  - Reserve shared `<= 50 nmi` umbrella `CAP + Alert-5` airframes **and their shared `_ammoPoints`/`_accountableAmmunition`** first.
  - Run `AirWingAllocatorMath.ComputeOpportunityCostScore` across roles (`Tanker`, `EwJam`, `Sead`, `AntiShip`/`LandAttack`/`GroundPound`, `Escort`) deducting only scratch counters.
  - Apply `IsAmphibiousTargetAllowed` (restraing non-standoff `LHA`/`LHD` to CAP, land/infra, and closing `PointDefense`/undefended ARG vessels `<= min(maxReachNm, 60f)`).
  - Spawn armed attack helicopters strictly as standalone low-altitude wings (`IsHelicopterWing = true`, never mixed into fixed-wing CSG `AirStrike`s or slowing a fast-jet package's TOT delta).
  - Evaluate `turningAroundSoon` from `CoolDownTask` + `RecoveryTask` only (excluding `ReturnTask`) with post-cooldown unreserved ammo verification; apply monotonic deadline (`TryGetOrStartLookaheadHold`) and `ShouldEmergencyLaunch` override (`WAVE_LAUNCH_EMERGENCY`).
  - Handle `standoffExhausted` vs. intact `MediumAreaSam`/`HeavyAreaSam` via `DEAD_ONLY_FALLBACK` (or clean hold if no viable ARMs remain).
  - Commit heterogeneous Wave 2 composites as separate linked sibling `AirStrike` wings under one `AtoPackageId` with locked TOT.
  - **Spawn ALL elements upfront** (`MainStrike`, `Jam`, `SEAD`, `Tanker`) and attach `PreAssignedLaunches` (including `IsEscort = true` entries) to `AirOpsStrikeTag` before `strike.init()`. Populate `_airstrikeChosenLoadout` and `_airstrikeVehicleTypesToLaunch` for native save/load compatibility.
  - Implement `AllowBuddyTankerAutoLaunch(...)` checking whether removing 1 `vtob` drops unreserved `CAP` or primary `Strike` count below active demand (emitting `BUDDY_TANKER_DEFER` when deferred).

- [ ] **Step 3: Wire Option A pre-assignment bypass, launch-time drift check, and helicopter altitude/fuel handling in `CsgPackageAndTotPatch.cs`, `MultiShipLaunchPatch.cs`, and `AirOpsFlightProfilePatch.cs`**
  - `CsgPackageAndTotPatch.AssigningAircraftOnEnter`: for `IsAtoPlanned` strikes with non-empty `PreAssignedLaunches`, populate `_airstrikeChosenLoadout`, `_airstrikeVehicleTypesToLaunch`, `_airstrikeMissionType`, `_airstrikeVehiclesToLaunch`, and finish `AssigningAircraft` immediately (no hardcoded vanilla name-pool filtering).
  - `CsgPackageAndTotPatch.WaitForSupportStrikeOnEnterPrefix`: skip support spawning when `AirOpsAtoCoordinator` already spawned the package's `Jam`/`SEAD` upfront (`HasUpfrontAllocatedSupport`). Keep non-ATO/scripted fallback using capability-based counting instead of literal `"EW"`/`"SEAD"`.
  - `MultiShipLaunchPatch.LaunchAircraftPrefix`: launch exact pre-assigned `(airbase, vtob, squadron, loadout, count)` sections (checking `deck.CanLaunchVehicle` and live `sq.Numbers` at launch time); evaluate `AirWingAllocatorMath.IsLaunchDriftViable` if deck state shifted — proceed if viable, else abort/re-hold cleanly. Retire ad-hoc `LaunchPlannedEscorts` for strikes that carry pre-assigned escort entries.
  - `MultiShipLaunchPatch` & `AirOpsFlightProfilePatch`: clamp `IsHelicopterWing` assembly/transit/ingress heights to `500–1,000 ft` AGL (capped by `helicopter._hp._presetAltitudes` / ceiling).
  - `CsgPackageAndTotPatch` marshal fuel check: branch cleanly on `unit is Helicopter h` using `AirOpsFuelAndReachHelper.EstimateHeloFuelForDistanceKg(h, distKm)`.

- [ ] **Step 4: Build & run offline suites**
  Run: `dotnet build .\src\SPEAR.Game\SPEAR.Game.csproj -c Release --no-restore; .\scripts\test-offline.ps1`
  Expected: 0 build errors, 0 domain-naming leaks, all offline test suites PASS.

- [ ] **Step 5: Commit**
  ```bash
  git add src/SPEAR.AirOps/AirOpsAtoCoordinator.cs src/SPEAR.AirOps/Patches/AtoStrikePlanningPatch.cs src/SPEAR.AirOps/Patches/MultiShipLaunchPatch.cs src/SPEAR.AirOps/Patches/CsgPackageAndTotPatch.cs src/SPEAR.AirOps/Patches/AirOpsFlightProfilePatch.cs
  git commit -m "feat(airops): wire capability-driven upfront allocator, lookahead, BDA, LHA, and helo wings"
  ```

---

### Task 6: Dual-Hatted `EW + SEAD` Opportunistic ARM Firing on Safe Racetrack Orbits

**Files:**
- Modify: `src/SPEAR.AI/Patches/SeadAndEscortPatch.cs`
- Modify: `src/SPEAR.AI/Patches/JammerAndStrikeFixesPatch.cs`

**Interfaces:**
- Consumes: `AirOpsStrikeTag.HasDualEwArmCapability`, existing `SeadAndEscortPatch.CountRemainingArms` and `TryFindBestEmittingSamTarget`
- Produces:
  - `SeadAndEscortPatch.TryFireOpportunisticArmFromEwOrbit(AirStrike strike, ObjectBase unit)` (`internal static bool` — strictly honest ESM/RWR emitter query, only fires when emitter is inside `unitArmMaxNm`, never moves/tears `EwRacetrackManager` waypoints, respects `WeaponStatus.Hold` and `AdvancedMissileEvasion`).

- [ ] **Step 1: Expose `TryFireOpportunisticArmFromEwOrbit` in `SeadAndEscortPatch.cs`**
  Reuse existing `CountRemainingArms`, `HasPendingArmTask`, and `TryFindBestEmittingSamTarget` (no duplicate ESM/RWR logic). Fire `EngageTask` only when `hasEmitting && !bearingOnly && distNm <= unitArmMaxNm && !alreadyTasked && unit._weaponStatus != ObjectBase.WeaponStatus.Hold`.

- [ ] **Step 2: Call `TryFireOpportunisticArmFromEwOrbit` inside `JammerAndStrikeFixesPatch.JammerUpdateAttackPrefix`**
  Only for AI units on `Type.Jam` strikes carrying operable ARMs; keep `EwRacetrackManager` orbit waypoints completely untouched outside enemy WEZ.

- [ ] **Step 3: Build & run `.\scripts\test-offline.ps1`**
  Run: `.\scripts\test-offline.ps1`
  Expected: 0 domain-naming leaks, all offline test suites PASS.

- [ ] **Step 4: Commit**
  ```bash
  git add src/SPEAR.AI/Patches/SeadAndEscortPatch.cs src/SPEAR.AI/Patches/JammerAndStrikeFixesPatch.cs
  git commit -m "feat(ai): allow dual-hatted EW+ARM jets to fire opportunistic ARMs from safe orbits"
  ```

---

### Task 7: Manual QA Mission, Forensic Audit & Verification

**Files:**
- Create: `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini`
- Create: `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.md`
- Modify: `docs/internal/AirOps/README.md` (document Wave 1C invariants & pitfalls)

- [ ] **Step 1: Create `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini` and `.md`**
  Follow `seapower-mission-maker` and `sea-power-manual-qa` conventions using verified `[stable]` unit IDs:
  - Friendly CVN (multi-role wing + EW/ARM + tanker) + LHA/LHD (Harriers + attack helos) within `<= 50 nmi` umbrella.
  - Hostile defended Aegis SAG + undefended/PointDefense littoral land target + closing FAC threat.
  - Checklist covering: Wave 1 specialist preservation, Wave 2 promotion & turnaround lookahead hold (zero dribble), CVN BVR CAP covering LHA, LHA/attack-helo ground-pound & SAM restraint, BDA memory on lost track vs. confirmed kill, and `[AI-DECISION]` telemetry codes.

- [ ] **Step 2: Run multi-pass forensic audit**
  - Pass 1: Math, units, `NaN`/zero bounds, monotonic deadlines, integer underflow guards.
  - Pass 2: Lifecycle resets (`Reset()` on unload, shutdown, clock rewind, save-load), `[AirOps] Enabled = false` fallback, buddy-tanker critical-fuel override.
  - Pass 3: Harmony patch signatures vs. `.game-ref/stable/Seapower-Scripts/`.
  - Fix any findings and add targeted regression tests.

- [ ] **Step 3: Full offline verification, release build & local deploy**
  Run:
  ```powershell
  .\scripts\build-package.ps1
  .\scripts\test-offline.ps1
  ```
  (Run sequentially, never concurrently.) Deploy `dist\SPEAR\SPEAR.Game.dll` and `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini` to Sea Power `StreamingAssets` (reporting if locked).

- [ ] **Step 4: Commit docs & mission, push branch, open PR (do NOT merge before manual QA)**
  ```bash
  git add tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.md docs/internal/AirOps/README.md
  git commit -m "test(airops): add Wave 1C multi-role & LHA manual QA mission and docs"
  git push -u origin HEAD
  gh pr create --title "feat(airops): dynamic multi-role allocator, lookahead, BDA & LHA doctrine (#134)" --body "..."
  ```

---

## Self-Review Check

- **Spec coverage:** §5.1 capability snapshot/target matching → Tasks 1 & 3; §5.2 `<= 50 nmi` umbrella & defense-first ammo reservation → Tasks 1, 4 & 5; §5.3 opportunity-cost scoring → Tasks 1 & 5; §5.4 dual-hatted `EW+SEAD` + swing-role BVR escort → Tasks 1 & 6; §5.5 atomic dry-run + upfront Option A spawn + heterogeneous sibling wings + launch drift → Tasks 1, 2 & 5; §5.6 turnaround lookahead + monotonic deadline + secondary target gate + emergency override → Tasks 1, 2 & 5; §5.7 honest BDA confirmed-kill vs. 20-min stale memory + DEAD-only fallback → Tasks 1, 2 & 5; §5.8 `LHA`/`LHD` restraint + enemy `LHA`/`LHD` priority + attack helos → Tasks 1, 3 & 5; §5.9 buddy-tanker gate → Tasks 4 & 5; §5.10 telemetry & QA probe → Tasks 2 & 5.
- **Type & signature consistency:** `AirWingRoleFlags`, `AirOpsTargetDomain`, `AirOpsPreAssignedLaunch`, `LookaheadHoldState`, `EvaluateBdaThreatMemory`, `IsLoadoutWeatherFeasible`, `AllowBuddyTankerAutoLaunch`, and `TryFireOpportunisticArmFromEwOrbit` match across every task's Interfaces block.
- **Review Focus:** All 5 uncovered/high-risk failure modes are explicitly pinned to Tasks 1, 2, 3, 4, 5, and 6.
- **Naming hygiene:** Zero `Phase*`/`Stage*`/`Epic*`/`Bucket*`/`[P#]` identifiers in any planned C# name, config key, or log tag.
