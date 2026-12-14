# SPEAR.Seeker Phase 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build the shared `SPEAR.Core` RF environment/propagation/classification foundation and `SPEAR.Seeker` Phase 1 delivering RF look-down clutter, monostatic & bistatic Doppler notch, sea-skimmer multipath & wave-crest shadowing, full replacement of vanilla's static low-altitude intercept penalty, native `SeekerStatusViewModel` badges, and F10 diagnostics.

**Architecture:** All game-independent physics (`EnvironmentSnapshot`, `RfSeekerProfile`/`RfSeekerClassifier`, `RfPropagationMath`) live in `SPEAR.Core` (`.NET Standard 2.1`, zero Unity dependency) so Stage 2 `SPEAR.Radar` can reuse them directly. Runtime Harmony patches, pooled per-missile state, and UI live in `src/SPEAR.Seeker/`, wired into `SPEAR.Game` as a first-class independently toggleable pillar with zero CPU work when disabled and zero *ExtendedGuidance* dependencies.

**Tech Stack:** C# (`.NET Standard 2.1` for runtime, `.NET 8.0` for offline test runners), Unity 2022.3 Mono, BepInEx 5.4.21, Harmony 2.2, PowerShell (`.\scripts\test-offline.ps1`).

**Spec:** [PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md](../../Seeker/PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md) (discovery basis: [SEEKER_DISCOVERY_AND_ANALYSIS.md](../../Seeker/SEEKER_DISCOVERY_AND_ANALYSIS.md))

## Global Constraints
- Target `.NET Standard 2.1` in `SPEAR.Core` and `SPEAR.Game`; target `.NET 8.0` in offline test projects.
- Zero `.ini` overrides; never modify vanilla or Workshop content files.
- **No *ExtendedGuidance* cross-mod support** in `SPEAR.Core` or `SPEAR.Seeker`.
- Hot loops (`ActiveRadarSeeker.searchForTarget`, `RadarCalculator.createRadarEcho`, `SemiActiveRadarSeeker.TryToLockOnTarget`, `Missile.CheckRadioConnection`, `Utils.GetInterceptionChance`) must be main-thread, allocation-free (0 bytes GC in steady state), with no LINQ, closures, or per-frame raycasts.
- Strict isolation: never alter `IRSeeker`, `RadiationSeeker`, `TVSeeker`, `LaserSeeker`, or underwater torpedo seekers in Phase 1; never Doppler-notch surface targets (`Vessel`, `LandUnit`, surfaced `Submarine`).
- Independent toggle: `[Seeker] Enabled = false` registers zero Harmony patches and runs zero update logic.
- ImGui Window ID `8946`, hotkey `Ctrl+Shift+F7` (avoiding RCS `8942`, IR `8943`, EW `8944`, SPEAR Settings `8945`).

## Review Focus
1. **Surface ship targets must never be Doppler-notched** — a 15-kt destroyer beam-on to an Exocet/Harpoon in look-down must return `IsNotched == false` and `NotchDepth01 == 0f` even though `|v_rad| < 24 kt`.
2. **Look-up engagements must never incur look-down clutter or Doppler notch** — a target above the seeker's radar horizon against sky (`!InLookdown` and `targetAltM > 150 m`) must return `RangeMultiplier == 1f`, `IsNotched == false`, and `MultipathFade == 1f`.
3. **Zero-distance / degenerate geometry and out-of-range SeaState/wavelength inputs must never produce `NaN` or `Infinity`** — `horizDist == 0`, `wavelength == 0`, negative altitudes, and `SeaState < 0` or `> 12` must clamp cleanly.
4. **`Utils.GetInterceptionChance` replacement must preserve `MaxAlt` ceiling and `IsPoppingUp` penalties** — lifting `AltitudeOverClutter` out of the low-altitude static band must never mask an over-ceiling target (`> _attackAltitudesInUnity.y`), an `IsPoppingUp` target, or an `IRSeeker` / `Projectile` shot.
5. **Dual-mode and CEC-handed-off SARH missiles must resolve the active guiding radar cleanly** — when `SemiActiveRadarSeeker` has a CEC consort `_guidingRadar` (different from `_launchPlatform`), bistatic Doppler and clutter must use `_guidingRadar.SensorPosition`, and null `_guidingRadar` or destroyed targets must fail safely without throwing.

---

### Task 1: Shared `SPEAR.Core` Environment Snapshot & RF Seeker Classifier

**Files:**
- Create: `src/SPEAR.Core/EnvironmentSnapshot.cs`
- Create: `src/SPEAR.Core/RfSeekerProfile.cs`
- Modify: `src/SPEAR.Core/SensorCatalog.cs`
- Test: `tests/SPEAR.Core.Tests/Program.cs`

**Interfaces:**
- Produces in `SPEAR.Core`:
  - `public enum CloudCoverKind { Clear, Scattered, Broken, Overcast }`
  - `public static class SpearUnits` (`MetersPerUnity`, `UnityPerMeter`, `UnityPerNmi`, `NmiPerUnity`, `KnotsPerMps`, `EarthRadiusRadarUnity`, `EarthRadiusVisualUnity`)
  - `public readonly struct EnvironmentSnapshot` (`SeaState`, `SignificantWaveHeightMeters`, `WaveRmsHeightMeters`, `WavePeriodSeconds`, `IsRaining`, `IsSnowing`, `IsFog`, `Clouds`, `CloudBaseMeters`, `CloudTopMeters`, `SunlightIntensity`, `MissionTimeSeconds`; static factory `FromSeaState(int seaState, ...)`)
  - `public enum RfSeekerGeneration { Unknown, ConicalScan, EarlyMonopulsePd, ModernMonopulsePd, AesaDigital }`
  - `public enum RfBand { Unknown, Vhf, Uhf, L, S, C, X, Ku, K, Ka }`
  - `public readonly struct RfSeekerProfile` (`Generation`, `Antenna`, `Band`, `WavelengthMeters`, `HasDoppler`, `NotchHalfWidthKt`, `LookdownSeaSS0`, `LookdownSeaSS6`, `LookdownLand`, `NotchFloorSea`, `NotchFloorLand`, `MultipathMaxGrazingDegXBand`, `MultipathResistance`; `public static RfSeekerProfile FromGeneration(RfSeekerGeneration gen, RfBand band, float wavelengthMeters = 0f)`)
  - `public sealed class RfSeekerClassifier` (`LoadCsv(TextReader reader)`, `Classify(string id, RfBand iniBand, float iniWavelengthMeters, float iniAntiJammerBonus, bool hasDatalinkMcc)`, `static RfBand ParseBand(string raw)`, `static float DefaultWavelengthMeters(RfBand band)`)
  - `SensorCatalog`: add `SetRfSeekerProfile(object definition, RfSeekerProfile profile)` and `bool TryGetRfSeekerProfile(object? definition, out RfSeekerProfile profile)` (and auto-sync `SetAntennaKind` when profile is set, preserving existing `SetAntennaKind`/`GetAntennaKind` behavior).

- [ ] **Step 1: Add failing tests in `tests/SPEAR.Core.Tests/Program.cs`**

Add `CheckEnvironmentSnapshotAndClassifier()` testing:
- `EnvironmentSnapshot.FromSeaState(-2, ...)` clamps to SS0 (`Hs == 0f`, `WavePeriodSeconds == 2.0f`); SS4 (`Hs == 1.85f`, `WaveRmsHeightMeters == 0.4625f`); SS6 (`Hs == 5.0f`, `WavePeriodSeconds == 9.2f`); SS12 clamps to SS9 (`Hs == 14.0f`).
- `RfSeekerClassifier.ParseBand` maps `"I-Band"` → `X`, `"J-band"` → `Ku`, `"X-Band,J-band"` → `X`, `"Ka-Band"` → `Ka`, `""` → `Unknown`.
- `RfSeekerClassifier.Classify` maps `"plaaf_pl-16_LQS"` → `AesaDigital` + `ElectronicallySteered`, `"usn_aim-54a"` → `EarlyMonopulsePd` + `Mechanical`, `"usn_aim-120c"` → `ModernMonopulsePd`, `"wp_ss-n-2a"` → `ConicalScan`, and an unlisted Workshop ID `"ws_custom_aesa_2030"` with `iniAntiJammerBonus = 0.75f` + `hasDatalinkMcc = true` → `AesaDigital`.
- `SensorCatalog.SetRfSeekerProfile` / `TryGetRfSeekerProfile` preserves reference identity and syncs `GetAntennaKind`, with 0 bytes allocated across 100,000 lookups.

- [ ] **Step 2: Run Core tests to verify failure**

Run: `dotnet run --project .\tests\SPEAR.Core.Tests -c Release`
Expected: FAIL (missing `EnvironmentSnapshot`, `RfSeekerProfile`, `RfSeekerClassifier`).

- [ ] **Step 3: Implement `EnvironmentSnapshot.cs`, `RfSeekerProfile.cs`, and extend `SensorCatalog.cs`**

Implement the exact structs, WMO lookup table from Spec §2.1, tier table from Spec §2.2, band normalization/default wavelengths (`X=0.03m, Ku=0.02m, Ka=0.0086m, C=0.05m, S=0.10m, L=0.23m, UHF=0.50m, VHF=1.50m`), CSV loader parsing `missile_eccm_profiles.csv` (`FileName,SeekerEccmTier,...,NormalizedBand,...`), and pattern + INI heuristic fallback so unknown Workshop missiles never fall back to `ConicalScan` blindly. Keep lookups O(1) and allocation-free.

- [ ] **Step 4: Run Core tests to verify pass**

Run: `dotnet run --project .\tests\SPEAR.Core.Tests -c Release`
Expected: PASS including 0-byte allocation checks.

- [ ] **Step 5: Commit**

```powershell
git add src/SPEAR.Core/EnvironmentSnapshot.cs src/SPEAR.Core/RfSeekerProfile.cs src/SPEAR.Core/SensorCatalog.cs tests/SPEAR.Core.Tests/Program.cs
git commit -m "Core: add EnvironmentSnapshot, RfSeekerProfile, and RfSeekerClassifier"
```

---

### Task 2: Pure Zero-GC RF Propagation Physics (`RfPropagationMath` in `SPEAR.Core`) + Calibration Suite

**Files:**
- Create: `src/SPEAR.Core/RfPropagationMath.cs`
- Create: `tests/SPEAR.Seeker.Tests/SPEAR.Seeker.Tests.csproj`
- Create: `tests/SPEAR.Seeker.Tests/Program.cs`
- Modify: `scripts/test-offline.ps1`

**Interfaces:**
- Consumes: `SPEAR.Core.SpearUnits`, `SPEAR.Core.EnvironmentSnapshot`, `SPEAR.Core.RfSeekerProfile`
- Produces in `SPEAR.Core`:
  - `public readonly struct Vec3` (lightweight value type `X, Y, Z` so `SPEAR.Core` stays Unity-free)
  - `public readonly struct LookdownGeometry` (`IsInLookdown`, `GrazingAngleRad`, `DepressionAngleRad`, `HorizonDipRad`, `EffectiveClutterWeight`, `IsOverLand`)
  - `public readonly struct LookdownClutterEval` (`RangeMultiplier`, `InLookdown`, `IsNotched`, `NotchDepth01`, `RadialVelocityKt`, `IsOverLand`)
  - `public readonly struct MultipathEval` (`SignalFadeMultiplier`, `ElevationGlintMeters`, `GrazingAngleDeg`, `RayleighSpecularRho`, `IsMultipathDegraded`, `IsWaveShadowed`, `WaveShadowDutyCycle`)
  - `public readonly struct RfSeekerEvalResult` (`Lookdown`, `Multipath`, `CombinedRangeMultiplier`, `EffectiveHitRetention`, `IsLockBlocked`)
  - `public static class RfPropagationMath`:
    - `EvaluateLookdownGeometry(float sensorAltU, float targetVisibleAltU, float targetAltOverClutterM, float terrainAltU, float horizDistU, bool isOverLand)`
    - `ComputeMonostaticRadialSpeedKt(Vec3 sensorPosU, Vec3 targetPosU, Vec3 targetVelU)`
    - `ComputeBistaticRadialSpeedKt(Vec3 illumPosU, Vec3 seekerPosU, Vec3 targetPosU, Vec3 targetVelU)`
    - `EvaluateLookdownAndDoppler(in RfSeekerProfile profile, in EnvironmentSnapshot env, in LookdownGeometry geom, float radialSpeedKt, bool isTargetAirborne, bool isTargetOpening)`
    - `EvaluateSeaSkimmerMultipath(in RfSeekerProfile profile, in EnvironmentSnapshot env, float sensorAltM, float targetAltM, float horizDistM, bool isOverLand, bool isTargetAirborne, int missileUid, int targetUid)`
    - `EvaluateFull(in RfSeekerProfile profile, in EnvironmentSnapshot env, Vec3 seekerPosU, Vec3? illumPosU, Vec3 targetPosU, float targetVisibleAltU, float targetAltOverClutterM, float terrainAltU, Vec3 targetVelU, Vec3 seekerVelU, bool isOverLand, bool isTargetAirborne, int missileUid, int targetUid)`

- [ ] **Step 1: Create `tests/SPEAR.Seeker.Tests/` with failing physics & Review Focus tests**

Create `SPEAR.Seeker.Tests.csproj` (referencing `SPEAR.Core` + embedding `../../data/ew_tables/missile_eccm_profiles.csv`) and `Program.cs` testing:
1. **Look-up immunity (Review Focus #2):** Missile at `500 m` looking up at fighter at `8000 m` beaming at `0 kt` radial speed → `InLookdown == false`, `IsNotched == false`, `CombinedRangeMultiplier == 1f`, `EffectiveHitRetention == 1f`.
2. **Surface ship immunity (Review Focus #1):** Anti-ship missile looking down at 15-kt ship beam-on → `IsNotched == false`, `NotchDepth01 == 0f`, `Multipath.IsMultipathDegraded == false`.
3. **Look-down clutter & Doppler notch hierarchy:** Fighter at `300 m` viewed from `6000 m` at `12 nmi` over sea vs. land:
   - Head-on (`600 kt` radial): `AesaDigital > ModernMonopulsePd > EarlyMonopulsePd > ConicalScan`; land clutter strictly harsher than sea clutter.
   - Beaming (`10 kt` radial): `EarlyMonopulsePd`, `ModernMonopulsePd`, and `AesaDigital` enter notch; at `35 kt` radial `AesaDigital` is out of notch while `ModernMonopulsePd` & `EarlyMonopulsePd` remain degraded; at `60 kt` radial `ModernMonopulsePd` is out while `EarlyMonopulsePd` remains degraded.
   - Bistatic SARH: fighter beaming the shooter (`0 kt` to shooter) while closing toward an off-axis CEC/Forward-Pass missile (`300 kt` to missile) yields `~150 kt` bistatic radial velocity and **defeats the notch**.
4. **Sea-skimmer multipath & wave-crest shadowing:**
   - `10 m` sea-skimmer at `5 nmi` from `20 m` sensor: calm sea (`SS1`) has high `RayleighSpecularRho > 0.85` and `ElevationGlintMeters > 0`; rough sea (`SS6`) drops `RayleighSpecularRho < 0.25` and raises `WaveShadowDutyCycle > 0.20` with deterministic periodic `IsWaveShadowed == true` ticks across one swell period.
   - High-angle diving missile (`3000 m` alt, `2 nmi` horiz → `ψ > 25°`) has `IsMultipathDegraded == false`, `ElevationGlintMeters == 0f`, `IsWaveShadowed == false`.
   - `AesaDigital` and `Ka-band` resist multipath strictly better than `ConicalScan` and `S-band`.
   - `EffectiveHitRetention` monotonically increases with seeker tier (`ConicalScan < EarlyMonopulsePd < ModernMonopulsePd < AesaDigital`).
5. **Degenerate inputs (Review Focus #3):** `horizDist == 0`, zero velocities, negative altitudes, `wavelength == 0`, `SeaState == -1` and `99` all return finite clamped values with zero `NaN`/`Infinity`.
6. **CSV coverage:** Loading `data/ew_tables/missile_eccm_profiles.csv` classifies all `>= 490` rows without error and maps `plaaf_pl-16_LQS` → `AesaDigital`, `usn_aim-54a` → `EarlyMonopulsePd`.
7. **Zero-GC benchmark:** `100,000` calls to `RfPropagationMath.EvaluateFull` allocate `0` bytes.

- [ ] **Step 2: Run Seeker tests to verify failure**

Run: `dotnet run --project .\tests\SPEAR.Seeker.Tests -c Release`
Expected: FAIL (`RfPropagationMath` does not exist yet).

- [ ] **Step 3: Implement `src/SPEAR.Core/RfPropagationMath.cs`**

Implement the exact formulas from Spec §2.3 and §2.4 with `MathF`, finite guards, and zero heap allocations.

- [ ] **Step 4: Register `'Seeker'` in `scripts/test-offline.ps1` and run tests**

Add `'Seeker'` to the `foreach ($pillar in 'Core','Seeker','IR','EW','CEC')` loop in `scripts/test-offline.ps1`.
Run: `dotnet run --project .\tests\SPEAR.Seeker.Tests -c Release`
Expected: PASS (all calibration + Review Focus + 0-byte GC checks green).

- [ ] **Step 5: Commit**

```powershell
git add src/SPEAR.Core/RfPropagationMath.cs tests/SPEAR.Seeker.Tests scripts/test-offline.ps1
git commit -m "Core: add RfPropagationMath look-down, Doppler notch, multipath, and wave-shadowing physics"
```

---

### Task 3: `SPEAR.Seeker` Runtime Scaffold, Config, State Manager & Classification Patch

**Files:**
- Create: `src/SPEAR.Seeker/SeekerConfig.cs`
- Create: `src/SPEAR.Seeker/SeekerPlugin.cs`
- Create: `src/SPEAR.Seeker/State/SeekerStateManager.cs`
- Create: `src/SPEAR.Seeker/Patches/SeekerClassificationPatch.cs`
- Modify: `src/SPEAR.Game/SPEAR.Game.csproj`
- Modify: `src/SPEAR.Game/SpearPlugin.cs`

**Interfaces:**
- Consumes: `SPEAR.Core.SensorCatalog`, `SPEAR.Core.RfSeekerClassifier`, `SPEAR.Core.EnvironmentSnapshot`, `SPEAR.Core.RfSeekerEvalResult`, `SPEAR.Game.PillarHooks`, `SPEAR.Game.PillarSettings`
- Produces in `SPEAR.Seeker`:
  - `SeekerPlugin.InitializeCore(ManualLogSource log, ConfigFile config)` & `SeekerPlugin.Shutdown()` & `SeekerPlugin.IsActive`
  - `SeekerConfig` boolean toggles (`EnableLookdownAndDoppler`, `EnableSeaSkimmerMultipath`, `EnableWaveShadowing`, `ReplaceStaticLowAltPenalty`, `EnableNativeSeekerUiBadges`, `VerboseLogging`)
  - `SeekerStateManager`:
    - `CaptureEnvironmentSnapshot()` (once per physics tick via `GameTime.missionElapsedTime` cache, zero-GC)
    - `ResolveProfile(AmmunitionParameters ap)` (O(1) lookup via `SensorCatalog`, lazy-classifies on miss for definitions loaded before hook)
    - `GetOrCreateRecord(Missile missile)` / `TryGetRecord(int missileUid, out SeekerTelemetryRecord rec)` / `RemoveMissile(int missileUid)` / `ClearAll()` (pooled, zero-GC)
    - `[ThreadStatic]` contexts `ActiveSeekerContext` and `InterceptChanceContext`
    - Global counters (`ActiveTrackedCount`, `LookdownDegradations`, `DopplerNotchDrops`, `MultipathDegradations`, `WaveShadowDrops`, `StaticLowAltReplacements`)

- [ ] **Step 1: Implement `SeekerConfig.cs`, `SeekerStateManager.cs`, `SeekerClassificationPatch.cs`, and `SeekerPlugin.cs`**

Key details:
- `SeekerPlugin.InitializeCore` loads embedded `DynamicEwMod.Data.missile_eccm_profiles.csv` from `typeof(SeekerPlugin).Assembly` into `RfSeekerClassifier` (no dependency on `SPEAR.EW` being enabled!), installs patches via `PillarHooks.Install("Seeker", "com.spear.seapower.seeker", typeof(SeekerPlugin), log, errors)`, and reports active count.
- `SeekerClassificationPatch` postfixes `AmmunitionParameters.loadWeaponParameters(IniHandler)` for `ActiveRadarHoming`, `SemiActiveRadarHoming`, and `None + RadioCommand` missiles, storing `RfSeekerProfile` in `SensorCatalog`.
- `SeekerStateManager.IsPhase1RfMissile(Missile m)` returns `true` ONLY for `ARH`, `SARH`, and `None + RadioCommand` (strictly excluding `IRSeeker`, `RadiationSeeker`, `DualModeArm`, `TVSeeker`, `LaserSeeker`, torpedoes).
- `SeekerStateManager.CaptureEnvironmentSnapshot()` reads `Singleton<Environment>.Instance` (`SeaState`, `IsRaining`, `IsSnowing`, `IsFog`, `CloudsCoverage`) once per tick (`missionTime != _cachedTickTime`) with zero string allocations.

- [ ] **Step 2: Wire `SPEAR.Seeker` into `SPEAR.Game.csproj` and `SpearPlugin.cs`**

- Add `<Compile Include="../SPEAR.Seeker/**/*.cs" Link="Seeker/%(RecursiveDir)%(Filename)%(Extension)" />` to `src/SPEAR.Game/SPEAR.Game.csproj`.
- In `SpearPlugin.cs`: bind `_seekerEnabled = BindPillar("Seeker")`, register `Seeker` in `StartPillarsAfterLoaders` (no standalone counterpart, so run directly when `_seekerEnabled.Value` is true), call `SeekerPlugin.Shutdown()` in `OnDestroy`, and retire the legacy `InstallSeekerPrototype()` hook when built-in Seeker is active (keeping `[Seeker] EnablePrototype` harmless if present in old configs). (`PillarMenu.cs` wires `SeekerDebugOverlay` in Task 6 once the overlay exists.)

- [ ] **Step 3: Build `SPEAR.Game` and run offline tests**

Run: `.\scripts\test-offline.ps1`
Expected: Clean Release compile of `SPEAR.Game.dll` and all offline tests PASS.

- [ ] **Step 4: Commit**

```powershell
git add src/SPEAR.Seeker src/SPEAR.Game
git commit -m "Seeker: scaffold pillar runtime, config, state manager, and classifier"
```

---

### Task 4: Active Radar Seeker, SARH & Command Guidance Propagation Patches

**Files:**
- Create: `src/SPEAR.Seeker/Patches/ActiveSeekerPropagationPatch.cs`
- Create: `src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs`

**Interfaces:**
- Consumes: `SeekerConfig`, `SeekerStateManager`, `SPEAR.Core.RfPropagationMath`
- Produces: Harmony patches on `ActiveRadarSeeker.searchForTarget`, `RadarCalculator.createRadarEcho`, `SemiActiveRadarSeeker.TryToLockOnTarget`, and `Missile.CheckRadioConnection`.

- [ ] **Step 1: Implement `ActiveSeekerPropagationPatch.cs`**

- `[HarmonyPatch(typeof(ActiveRadarSeeker), "searchForTarget")]`:
  - `Prefix`: if `SeekerPlugin.IsActive` and `_ammoObject is Missile missile` and `SeekerStateManager.IsPhase1RfMissile(missile)`, push `[ThreadStatic]` `ActiveSeekerMissile`, `ActiveSeekerProfile`, `ActiveSeekerEnv` (saving previous in `out __state`).
  - `Finalizer`: always restore `__state`.
- `[HarmonyPatch(typeof(RadarCalculator), "createRadarEcho", ...)]` (targeting the exact 15-parameter overload via `TargetMethod()`, matching `SPEAR.RCS`'s safe discovery pattern):
  - `Postfix` (`Priority.Low` — runs AFTER `SPEAR.RCS` and `SPEAR.EW` burn-through):
    - Exit immediately if `ActiveSeekerMissile == null || !__result || sensorEcho == null || potentialContact == null`.
    - Evaluate `RfPropagationMath.EvaluateFull(...)` (monostatic: `illumPosU = null`).
    - Apply config gates (`EnableLookdownAndDoppler`, `EnableSeaSkimmerMultipath`, `EnableWaveShadowing`).
    - Record result into `SeekerStateManager.GetOrCreateRecord(missile)` (updating telemetry counters once per transition).
    - Scale `sensorEcho._maxDetectionRange *= combinedMult` and `sensorEcho._minBurnThroughRange *= combinedMult`.
    - If `eval.IsLockBlocked` (wave-shadowed) or `sensorEcho._distanceToSensorInM * SpearUnits.UnityPerMeter > sensorEcho._minBurnThroughRange`, set `__result = false`.

- [ ] **Step 2: Implement `SarhAndCommandPropagationPatch.cs`**

- `[HarmonyPatch(typeof(SemiActiveRadarSeeker), "TryToLockOnTarget")]`:
  - `Prefix`: if `SeekerPlugin.IsActive`, resolve `_ammoObject as Missile`, `_targetObject`, and `_guidingRadar` via `AccessTools.FieldRefAccess` (cached static field refs, zero-GC).
  - If `missile == null || target == null || !target.isAirTarget()`, return `true`.
  - Use `_guidingRadar != null ? _guidingRadar.SensorPosition : missile._launchPlatform.transform.position` for bistatic illuminator position (honoring `SPEAR.CEC` Forward-Pass consorts — Review Focus #5!).
  - Use illuminator wavelength `_guidingRadar?._radar?._rp?._waveLength` (falling back to profile default wavelength) when evaluating `RfPropagationMath.EvaluateFull(...)`.
  - Record result in `SeekerStateManager`.
  - Compute degraded effective seeker/illuminator range: if `eval.IsLockBlocked` OR `distM > maxRangeM * combinedMult` (or deep Doppler notch `NotchDepth01 >= 0.70f` in look-down), return `false` (skipping vanilla's synthetic lock-on echo so vanilla coasts/HOJ-falls-back cleanly!).
- `[HarmonyPatch(typeof(Missile), "CheckRadioConnection")]`:
  - `Postfix`: if `SeekerPlugin.IsActive` and `!__instance.ConnectionLost.Value` and `__instance._guidingRadarSystem != null` and `(__instance._seeker._guidanceType == SemiActiveRadarHoming || (__instance._seeker._guidanceType == None && __instance._ap._midCourseCorrection.IsRadioCommand))`:
  - Evaluate monostatic look-down clutter / multipath / wave-shadowing on the **guiding FCR → `CurrentIntendedTargetObject`** leg (restoring what vanilla suppressed with `IgnoreLookdownPenalty = true` at `Missile.cs:3996`!).
  - If blocked by wave shadow or distance exceeds degraded FCR range, set `__instance.ConnectionLost.Value = true` and update `SeekerStateManager`.

- [ ] **Step 3: Build and run offline tests**

Run: `.\scripts\test-offline.ps1`
Expected: Clean build, zero warnings/errors, all offline suites PASS.

- [ ] **Step 4: Commit**

```powershell
git add src/SPEAR.Seeker/Patches/ActiveSeekerPropagationPatch.cs src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs
git commit -m "Seeker: add look-down clutter, Doppler notch, multipath, and wave-shadowing patches"
```

---

### Task 5: Replace Vanilla Static Low-Altitude Intercept Penalty (`InterceptionCalibrationPatch`)

**Files:**
- Modify: `src/SPEAR.Core/RfPropagationMath.cs`
- Create: `src/SPEAR.Seeker/Patches/InterceptionCalibrationPatch.cs`
- Modify: `tests/SPEAR.Seeker.Tests/Program.cs`

**Interfaces:**
- Consumes: `SeekerConfig.ReplaceStaticLowAltPenalty`, `SeekerStateManager`, `SPEAR.Core.RfPropagationMath`
- Produces: Pure helper `RfPropagationMath.ComputeAdjustedAltitudeOverClutter(float rawAltU, float minAttackAltU, float maxAttackAltU, bool isPoppingUp, out bool suppressed)` + Harmony patches on `Utils.GetInterceptionChance`.

- [ ] **Step 1: Add pure helper tests to `tests/SPEAR.Seeker.Tests/Program.cs` (Review Focus #4)**

Test `RfPropagationMath.ComputeAdjustedAltitudeOverClutter(...)`:
- Low-altitude sea-skimmer (`0.15u` < `minAlt 0.30u`, `maxAlt 300u`, `!isPoppingUp`) → `suppressed == true`, adjusted alt `> 3 * minAlt` and `< maxAlt`.
- Over-ceiling target (`350u` > `maxAlt 300u`) → `suppressed == false`, returns `rawAltU` unchanged.
- `isPoppingUp == true` → `suppressed == false`, returns `rawAltU` unchanged.
- Already above static low-alt band (`5.0u` > `minAlt + 0.907u`) → `suppressed == false`, returns `rawAltU` unchanged.

- [ ] **Step 2: Run Seeker tests to verify failure**

Run: `dotnet run --project .\tests\SPEAR.Seeker.Tests -c Release`
Expected: FAIL (`ComputeAdjustedAltitudeOverClutter` missing).

- [ ] **Step 3: Implement `RfPropagationMath.ComputeAdjustedAltitudeOverClutter` in `src/SPEAR.Core/RfPropagationMath.cs` and `InterceptionCalibrationPatch.cs`**

- Prefix + Finalizer on `Utils.GetInterceptionChance(ObjectBase hitObject, WeaponBase weapon, Projectile projectile, string _launchPlatformUidAndName)` pushes `[ThreadStatic]` `(Missile, ObjectBase)` ONLY when `SeekerPlugin.IsActive && SeekerConfig.ReplaceStaticLowAltPenalty && weapon is Missile m && SeekerStateManager.IsPhase1RfMissile(m)` (never for `IRSeeker`, `Projectile`, or `ARM`).
- Prefix on `Utils.GetInterceptionChance(in InterceptionTargetProfile target, AmmunitionParameters ap, bool isShooterPlayerObject, bool applyDifficulty)`: if context active, adjust `target.AltitudeOverClutter` via `ComputeAdjustedAltitudeOverClutter` (note: pass `ref InterceptionTargetProfile target` in Harmony to modify the `in` struct cleanly without boxing) so vanilla's low-altitude `num8` evaluates to `0` while `MaxAlt` and `IsPoppingUp` remain 100% intact.
- Postfix on the inner `GetInterceptionChance`: evaluate/read live `RfSeekerEvalResult` for `(missile, hitObject)`, multiply `__result.hitChance` by `eval.EffectiveHitRetention`, clamp to `>= Globals._missileInterceptChanceFloor`, and add `"SeekerClutter"` (if `< 0.995f`) and `"SeekerMultipath"` (if `< 0.995f`) to `__result.factors` (null-safe) so Sea Power's native `INTERCEPT`/`MISS` combat log displays them automatically!

- [ ] **Step 4: Run offline tests to verify pass**

Run: `.\scripts\test-offline.ps1`
Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/SPEAR.Core/RfPropagationMath.cs src/SPEAR.Seeker/Patches/InterceptionCalibrationPatch.cs tests/SPEAR.Seeker.Tests/Program.cs
git commit -m "Seeker: replace static low-altitude intercept penalty with live clutter and multipath retention"
```

---

### Task 6: Native `SeekerStatusViewModel` Telemetry Badges, Lifecycle Cleanup & F10 `SeekerDebugOverlay`

**Files:**
- Create: `src/SPEAR.Seeker/Patches/SeekerLifecycleAndUiPatch.cs`
- Create: `src/SPEAR.Seeker/UI/SeekerDebugOverlay.cs`
- Modify: `src/SPEAR.Game/PillarMenu.cs`
- Modify: `docs/internal/Seeker/README.md`
- Modify: `CHANGELOG.md`

**Interfaces:**
- Consumes: `SeekerStateManager`, `SeekerConfig`, `SPEAR.Core.RfSeekerProfile`, `SPEAR.Core.RfSeekerEvalResult`
- Produces:
  - `SeekerLifecycleAndUiPatch`: Postfix on `WeaponBase.destroyObject` (frees pooled record) and `SeekerStatusViewModel.RefreshHeader(SeekerBase)` (appends generation badge + active `[LOOK-DOWN]` / `[NOTCH]` / `[MULTIPATH]` / `[WAVE SHADOW]` tags to `SeekerInfoText` / `StateText` using cached zero-allocation formatting).
  - `SeekerDebugOverlay`: `ToggleOpen()`, `Draw()` called from `SpearPlugin.OnGUI()` (Window ID `8946`, `Ctrl+Shift+F7`), displaying `EnvironmentSnapshot` (SeaState, $H_s$, $\sigma_h$, $T_p$), live counters, config toggles, and active RF missile telemetry table.

- [ ] **Step 1: Implement `SeekerLifecycleAndUiPatch.cs` and `SeekerDebugOverlay.cs`**

- Hook `WeaponBase.destroyObject` to call `SeekerStateManager.RemoveMissile(__instance.UniqueID)`.
- Hook `SeekerStatusViewModel.RefreshHeader(SeekerBase)` (only when `SeekerConfig.EnableNativeSeekerUiBadges` is true): append concise tier (`Conical` / `Early PD` / `Modern PD` / `AESA`) to `SeekerInfoText`, and append active physics status tags (`[WAVE SHADOW]`, `[NOTCH]`, `[MULTIPATH]`, `[LOOK-DOWN]`) to `StateText` using `AccessTools.PropertySetter` or backing fields cleanly.
- Wire `DrawPillar(_seekerEnabled, SeekerDebugOverlay.ToggleOpen)` into `PillarMenu.cs` (widening default window height `230f` → `255f`), call `SeekerDebugOverlay.OnGui()` from `SpearPlugin.OnGUI()` (with `Ctrl+Shift+F7` hotkey), and call `SeekerStateManager.ClearAll()` on mission unload / shutdown.

- [ ] **Step 2: Update `docs/internal/Seeker/README.md` and `CHANGELOG.md`**

Link [PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md](../../Seeker/PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md) from `docs/internal/Seeker/README.md` and add an Unreleased entry in `CHANGELOG.md` clearly marking Phase 1 as offline-verified (live QA pending).

- [ ] **Step 3: Run full offline verification and release package build**

Run:
```powershell
.\scripts\test-offline.ps1
.\scripts\build-package.ps1
```
Expected: All 5 offline test suites (`Core`, `Seeker`, `IR`, `EW`, `CEC`) + QA contract checks + Python tests PASS, and `dist\SPEAR\SPEAR.Game.dll` builds cleanly.

- [ ] **Step 4: Commit**

```powershell
git add src/SPEAR.Seeker/Patches/SeekerLifecycleAndUiPatch.cs src/SPEAR.Seeker/UI/SeekerDebugOverlay.cs src/SPEAR.Game/PillarMenu.cs docs/internal/Seeker/README.md CHANGELOG.md
git commit -m "Seeker: add native seeker UI badges, lifecycle cleanup, and F10 debug overlay"
```
