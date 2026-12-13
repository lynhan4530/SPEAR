# Compass Call Capability & C2 Attack — Zero-Guesswork Codex Implementation Plan

> **Execution Model:** **Antigravity → Codex Handoff** (`codex-handoff` skill + `scripts/codex-dispatch.ps1 -Pillar EW`) for Tasks 1–5 in an isolated git worktree (`src/SPEAR.EW/`, `data/ew_tables/`, `tests/SPEAR.EW.Tests/`, `docs/EW/`), followed by **Antigravity Integration** for Task 6 (`workshop/ew_profiles.template.ini`, `scripts/build-package.ps1`, `CHANGELOG.md`, and `G:\Project\EA-37B-Compass-Call\`).
> **Pre-Dispatch Prerequisite:** Current `G:\Project\SPEAR` has uncommitted Epic 2 Counter-ARM files (`EwCounterArmManager.cs`, `CounterArmPatch.cs`, `EwConfig.cs`, `EwTypes.cs`, `EwUnitStatusTabPatch.cs`, `Program.cs`, etc.). Commit those changes on `main` (or pass a clean base ref containing them) **before** running `codex-dispatch.ps1` so Codex's worktree includes `EwCounterArmManager.cs` and merges cleanly without conflicts.

**Goal:** Implement the 4-layer Compass Call C2 Attack capability, conformal multi-face `ArrayGroup` body-sector routing, external `ew_profiles.ini` + public C# capability bridge, and EW tab / map / F10 UI in `SPEAR.EW`, then update `G:\Project\EA-37B-Compass-Call` to run cleanly on SPEAR with weaker nose/tail faces and wideband ESM.

**Architecture:** Game-independent types, math, and INI parsing live in `EwTypes.cs`, `C2AttackMath.cs`, `EwExternalProfileParser.cs`, `EwCapabilityBridge.cs`, and `EwTableDatabase.cs` (compiled into both `SPEAR.Game.dll` and `.NET 8` `tests/SPEAR.EW.Tests`). Unity/SeaPower runtime code (`EwC2AttackManager.cs`, `C2AttackPatch.cs`, `EwExternalProfileLoader.cs`, plus targeted edits to existing EW managers/patches/UI) runs a `0.5 s` zero-GC cached tick feeding `SeaPower.ReactionTime`, `AI`, `Taskforce`, `EwDatalinkManager`, `EwCounterArmManager`, NoesisGUI, and `EwMapOverlayManager`.

**Tech Stack:** C# (`.NET Standard 2.1` for `SPEAR.Game.dll`, `.NET 8` for `SPEAR.EW.Tests`), Unity 2022.3 Mono, BepInEx 5.4.21, Harmony 2.2, NoesisGUI, PowerShell.

**Spec:** [docs/superpowers/specs/2026-12-14-compass-call-c2-attack-design.md](../specs/2026-12-14-compass-call-c2-attack-design.md)

---

## Global Constraints & Ownership Lanes

- **Codex Allowed Lane (`-Pillar EW`):** ONLY `src/SPEAR.EW/`, `data/ew_tables/`, `tests/SPEAR.EW.Tests/`, `docs/EW/`.
- **Codex Forbidden Paths (Integrator owns on merge):** `src/SPEAR.Core/`, `src/SPEAR.Game/`, `workshop/`, `scripts/`, `CHANGELOG.md`, `AGENTS.md`, `SPEAR_VISION_AND_ARCHITECTURE.md`, and anything outside the worktree (including `G:\Project\EA-37B-Compass-Call\`).
- **Zero-GC hot loops:** No LINQ, closures, lambdas allocating captures, `string` concatenation, or `new` heap objects inside `ReactionTime`, `SearchRadar`, `ApplyJammingPrefix`, `SelfScreenEmconPatch`, `EwDatalinkManager`, or `EwC2AttackManager.Tick` steady-state loops. Pre-allocate scratch collections/dictionaries.
- **No new ExtendedGuidance compatibility:** Leave existing `EgEwBridge` untouched; do not add C2 Attack hooks into `EgEwBridge`.
- **Native OODA respect:** Every Layer 1 `ReactionTime` postfix MUST check `ReactionTime.EnabledFor(unit)` first and return unchanged if `false`. Never override `ReactionTime.EnabledFor`.
- **Backward compatibility:** Preserve all existing `EcmEwProfile` constructors and 9-column `ecm_system_profiles.csv` parsing.
- **Offline verification only for Codex:** `codex-dispatch.ps1` runs `.\scripts\test-offline.ps1` automatically after Codex finishes. Never launch Sea Power or call `seapower-qa`.

## Review Focus (Pinned Edge Cases)

1. **Tail-sector `±180°` wrap-around:** Relative azimuths `-175°`, `180°`, and `+175°` match Tail `[150, 210]` and `[150, -150]`; `0°` does not (tested in Task 1 `Check55`).
2. **Destroyed conformal face in `ArrayGroup`:** If `usaf_ea37b_bl3_port` is destroyed/inoperable, victims on Port (`-90°`) receive `0` power (never fall back to Starboard), while victims on Starboard (`+90°`) still receive full power (tested in Task 1 `Check55` + enforced in Task 3).
3. **Malformed/extreme `ew_profiles.ini` & protected built-in overrides:** `C2PowerScale=99` → clamped `1.5f` + warning; `SimultaneousBands=20` → clamped `4` + warning; bad `SectorDeg` or unknown `CopyFrom` → warning without throwing; overriding built-in `AN/ALQ-249` with `allowOverrides=false` → blocked + `BlockedOverrideCount++` (tested in Task 2 `Check57`).
4. **Pure `C2Attack` with `JammerFocusBand.Auto` and radar-silent EMCON enemies:** Zero active hostile radars must still yield full band factor on supported `VHF`/`UHF`/`L`/`S` bands (tested in Task 1 `Check54` + enforced in Task 3).
5. **Hard OODA caps, CIWS protection, and SATCOM ceiling under `C2Load = 5.0`:** Orient `== 2.50f`, Acquisition `== 1.85f`, automatic CIWS Acquisition `== 1.15f`, `ConcurrentOrientLimit >= 1`, SATCOM-clamped load `<= 0.74f` (`Light`) (tested in Task 1 `Check54`).

---

## PART A — CODEX LANE (`-Pillar EW`, Tasks 1–5)

### Task 1: Exact Data Types, `C2AttackMath` Formulas, Built-In Tables, and Offline Tests

**Files:**
- Modify: `src/SPEAR.EW/Data/EwTypes.cs`
- Create: `src/SPEAR.EW/Physics/C2AttackMath.cs`
- Modify: `src/SPEAR.EW/Data/EwTableDatabase.cs`
- Modify: `data/ew_tables/esm_system_profiles.csv`
- Modify: `tests/SPEAR.EW.Tests/SPEAR.EW.Tests.csproj`
- Modify: `tests/SPEAR.EW.Tests/Program.cs`

#### Exact Specifications (Zero Guesswork)

1. **`src/SPEAR.EW/Data/EwTypes.cs`** (namespace `DynamicEwMod.Data`):
   - Add enums:
     ```csharp
     [Flags]
     public enum EcmCapabilities
     {
         None = 0,
         C2Attack = 1 << 0
     }

     public enum AirborneEaMode
     {
         RadarEa = 0,
         Hybrid = 1,
         C2Attack = 2
     }

     public enum C2DisruptionLevel
     {
         None = 0,
         Light = 1,
         Heavy = 2,
         Severe = 3
     }

     public enum C2BandClass
     {
         None = 0,
         PrimaryCommsVhUhfL = 1, // VHF, UHF, L-Band -> weight 1.00f
         MidCommsS = 2,          // S-Band            -> weight 0.75f
         UpperCommsC = 3,        // C-Band            -> weight 0.60f
         HighRadarXKu = 4        // X, Ku, K, Ka      -> weight 0.25f
     }

     public readonly struct AirframeEwProfile
     {
         public readonly AirframeEwBusClass BusClass;
         public readonly EcmCapabilities Capabilities;
         public readonly AirborneEaMode DefaultEaMode;
         public AirframeEwProfile(AirframeEwBusClass busClass, EcmCapabilities capabilities, AirborneEaMode defaultEaMode);
     }
     ```
   - Extend `EcmEwProfile` (keep all 3 existing constructors delegating to the full constructor with defaults: `Capabilities = EcmCapabilities.None`, `DefaultEaMode = AirborneEaMode.RadarEa`, `C2PowerScale = 1.0f`, `ArrayGroup = string.Empty`, `HasBodySector = false`, `SectorMinDeg = -180f`, `SectorMaxDeg = 180f`):
     - New `readonly` fields:
       - `public readonly EcmCapabilities Capabilities;`
       - `public readonly AirborneEaMode DefaultEaMode;`
       - `public readonly float C2PowerScale;` (if `<= 0f`, default `1.0f`; clamped `[0.5f, 1.5f]`)
       - `public readonly string ArrayGroup;` (normalized `?? string.Empty`)
       - `public readonly bool HasBodySector;`
       - `public readonly float SectorMinDeg;`
       - `public readonly float SectorMaxDeg;`
     - Full constructor + `public bool HasArrayGroup => !string.IsNullOrEmpty(ArrayGroup);` + `public bool IsC2AttackCapable => (Capabilities & EcmCapabilities.C2Attack) != 0;`
     - Keep `EcmEwProfile.FromArchitecture(arch, simultaneousBands, defaultCoverRangeNm = 0f, powerSource = JammerPowerSource.ShipOrLand)` unchanged, and add `FromArchitectureExtended(...)` or optional parameters without breaking binary/source callers.

2. **`src/SPEAR.EW/Physics/C2AttackMath.cs`** (namespace `DynamicEwMod.Physics`, zero Unity/SeaPower `using`s):
   - Exact constants:
     - `public const float LightThreshold = 0.35f;`
     - `public const float HeavyThreshold = 0.75f;`
     - `public const float SevereThreshold = 1.20f;`
     - `public const float SaturationLoad = 1.80f;`
     - `public const float SatcomMaxLoad = 0.74f;`
     - `public const float ReferenceAirborneErpKw = 420.0f;` (EA-37B cheek: `35 kW × 12 gain`)
     - `public const float ReferenceStandoffKm = 100.0f;`
     - `public const float MaxOrientDelayMult = 2.50f;`
     - `public const float MaxAcquisitionMult = 1.85f;`
     - `public const float MaxAutomaticMountAcqMult = 1.15f;`
     - `public const float MinC2PowerScale = 0.50f;`
     - `public const float MaxC2PowerScale = 1.50f;`
   - Exact method signatures & formulas:
     - `GetRadarEaPowerMultiplier(AirborneEaMode mode)`: `RadarEa => 1.0f`, `Hybrid => 0.65f`, `C2Attack => 0.0f`.
     - `GetC2AttackModeMultiplier(AirborneEaMode mode)`: `C2Attack => 1.0f`, `Hybrid => 0.65f`, `RadarEa => 0.0f`.
     - `GetCommsJamMultiplier(EcmCapabilities caps, AirborneEaMode mode, float c2PowerScale, bool isPrimaryC2Band)`:
       - If `(caps & EcmCapabilities.C2Attack) == 0 || mode == AirborneEaMode.RadarEa` → `1.0f`.
       - `scale = Clamp(c2PowerScale, 0.5f, 1.5f)`.
       - `C2Attack`: `(isPrimaryC2Band ? 2.20f : 1.35f) * scale`.
       - `Hybrid`: `(isPrimaryC2Band ? 1.40f : 1.15f) * scale`.
       - Note: `isPrimaryC2Band` is `true` for `VHF`, `UHF`, `L-Band`, `S-Band`; `false` for `C`, `X`, `Ku`, `K`, `Ka`.
     - `GetC2BandWeight(C2BandClass bandClass)`: `PrimaryCommsVhUhfL => 1.00f`, `MidCommsS => 0.75f`, `UpperCommsC => 0.60f`, `HighRadarXKu => 0.25f`, `None => 0.0f`.
     - `ComputeNormalizedErpFactor(float clampedPeakPowerKw, float gainFactor)`:
       - If `clampedPeakPowerKw <= 0f || gainFactor <= 0f` → `0f`.
       - `double erp = (double)clampedPeakPowerKw * gainFactor;`
       - `float factor = (float)Math.Sqrt(erp / ReferenceAirborneErpKw);`
       - Return `Clamp(factor, 0.35f, 1.50f)`.
     - `ComputeVictimResilience(DatalinkJamTier linkTier, int crewSkillTier, float cecHealthFactor)`:
       - `baseTier`: `Tier3_LegacyNarrowband => 0.25f`, `Tier2_FhssTactical => 0.85f`, `Tier1_DirectionalLpi => 3.20f`, `Tier0_SatcomImmune => 4.00f`.
       - `crewMult = 0.85f + 0.075f * Clamp(crewSkillTier, 0, 4)` (`0.85f` Green .. `1.15f` Ultra).
       - `healthMult = 0.50f + 0.50f * Clamp(cecHealthFactor, 0f, 1f)`.
       - Return `baseTier * crewMult * healthMult`.
     - `ComputeJammerC2Contribution(float clampedPeakKw, float gainFactor, float c2PowerScale, float modeMult, float bandWeight, float bandPowerFactor, float combinedMult, float beamEmission, float rangeKm, float victimResilience)`:
       - If any power/mode/band/beam input `<= 0f` or `victimResilience <= 1e-4f` → `0f`.
       - `float erpFactor = ComputeNormalizedErpFactor(clampedPeakKw, gainFactor);`
       - `double rKm = rangeKm < 1.0f ? 1.0 : rangeKm;`
       - `double rangeScale = (ReferenceStandoffKm / rKm) * (ReferenceStandoffKm / rKm);`
       - `double num = (double)erpFactor * Clamp(c2PowerScale, 0.5f, 1.5f) * modeMult * bandWeight * bandPowerFactor * combinedMult * beamEmission * rangeScale;`
       - Return `(float)(num / victimResilience)`.
     - `ClampVictimC2Load(float rawLoad, bool isSatcom)`:
       - If `rawLoad <= 0f` → `0f`.
       - If `isSatcom && rawLoad > SatcomMaxLoad` → `SatcomMaxLoad`.
       - Return `rawLoad`.
     - `ClassifyDisruption(float c2Load)`:
       - `>= SevereThreshold` (`1.20f`) → `Severe`
       - `>= HeavyThreshold` (`0.75f`) → `Heavy`
       - `>= LightThreshold` (`0.35f`) → `Light`
       - else `None`.
     - `ComputeOrientDelayMultiplier(float c2Load)`:
       - `< 0.35f` → `1.00f`
       - `< 0.75f` → `Lerp(1.25f, 1.55f, (c2Load - 0.35f) / 0.40f)`
       - `< 1.20f` → `Lerp(1.55f, 2.10f, (c2Load - 0.75f) / 0.45f)`
       - `< 1.80f` → `Lerp(2.10f, 2.50f, (c2Load - 1.20f) / 0.60f)`
       - else `2.50f`.
     - `ComputeAcquisitionMultiplier(float c2Load, bool isAutomaticMount)`:
       - `< 0.35f` → `1.00f`
       - `< 0.75f` → `Lerp(1.10f, 1.25f, (c2Load - 0.35f) / 0.40f)`
       - `< 1.20f` → `Lerp(1.25f, 1.55f, (c2Load - 0.75f) / 0.45f)`
       - `< 1.80f` → `Lerp(1.55f, 1.85f, (c2Load - 1.20f) / 0.60f)`
       - else `1.85f`.
       - If `isAutomaticMount && mult > 1.15f` → `1.15f`.
     - `ComputeDegradedOrientLimit(int baseLimit, C2DisruptionLevel level)`:
       - If `baseLimit <= 1` → `baseLimit`.
       - `Heavy` → `Math.Max(1, baseLimit - 1)`.
       - `Severe` → `Math.Max(1, Math.Min(baseLimit - 1, (baseLimit + 1) / 2))`.
       - else `baseLimit`.
     - `ComputeCounterArmC2DelaySec(float c2Load)`:
       - `< 0.35f` → `0f`; else `Lerp(2.0f, 8.0f, Clamp((c2Load - 0.35f) / 1.45f, 0f, 1f))`.
     - `ComputeAiLaunchThrottleSec(C2DisruptionLevel level)`: `Severe => 45.0f`, `Heavy => 20.0f`, else `0.0f`.
     - `ComputeRaiseAlertDeferralSec(int crewSkillTier)`: `30.0f - 3.75f * Clamp(crewSkillTier, 0, 4)`.
     - `ComputeRelativeAzimuthDeg(float fwdX, float fwdZ, float dx, float dz)`:
       - `double fLen = Math.Sqrt((double)fwdX * fwdX + (double)fwdZ * fwdZ);`
       - `double dLen = Math.Sqrt((double)dx * dx + (double)dz * dz);`
       - If `fLen < 1e-6 || dLen < 1e-6` → `0f`.
       - `double fx = fwdX / fLen, fz = fwdZ / fLen;`
       - Starboard/right unit vector in Unity XZ (left-handed, Y up): `rx = fz, rz = -fx`.
       - `double forwardDot = (dx * fx + dz * fz) / dLen;`
       - `double rightDot = (dx * rx + dz * rz) / dLen;`
       - Return `(float)(Math.Atan2(rightDot, forwardDot) * (180.0 / Math.PI))` in `[-180, 180]` (`0°=nose`, `+90°=starboard`, `-90°=port`, `±180°=tail`).
     - `IsAngleInSector(float relAzDeg, float minDeg, float maxDeg)`:
       - Normalize angle to `[0, 360)`: `Norm360(a) = ((a % 360f) + 360f) % 360f`.
       - Compute `span = maxDeg - minDeg`. If `span <= 0f`, wrap `span = Norm360(maxDeg - minDeg)`. If `span >= 359.999f` return `true`.
       - `offset = Norm360(relAzDeg - minDeg)`.
       - Return `offset <= span + 1e-3f`.
       - *(Verify: `min=150, max=210` → `span=60`; `relAz=-175` → `offset=Norm360(-325)=35 <= 60` → `true`! `min=150, max=-150` → `span=Norm360(-300)=60`; `relAz=180` → `offset=30 <= 60` → `true`! `min=-150, max=-30` → `span=120`; `relAz=-90` → `offset=60 <= 120` → `true`! `min=-30, max=30` → `span=60`; `relAz=0` → `offset=30 <= 60` → `true`!)*

3. **`data/ew_tables/esm_system_profiles.csv` & `src/SPEAR.EW/Data/EwTableDatabase.cs`**:
   - Append to `data/ew_tables/esm_system_profiles.csv`:
     ```csv
     @EA-37,Wideband
     @EC-37,Wideband
     @EC-130H,Wideband
     @CompassCall,Wideband
     ```
   - In `EwTableDatabase.cs`:
     - Support optional CSV columns 10 (`Capabilities`) and 11 (`DefaultEaMode`) in `LoadEcmCsv` (keeping 9-column rows working identically).
     - Add `_builtInEcmKeys` (`HashSet<string>`), `_builtInEcms`, `_builtInReceivers`, `_airframes` (`Dictionary<string, AirframeEwProfile>`), and `_c2FallbackPatterns = { "ea-37", "ec-37", "ea37", "ec37", "ec-130h", "ec130h", "compass call", "compass_call", "saber_ea", "rivet_fire" }`.
     - Add `public static bool IsKnownC2AttackPlatformName(string name)` and `public static bool TryGetAirframeProfile(string platformName, out AirframeEwProfile profile)`.
     - Update `GetEcmProfile(string systemName, bool isDefensiveOnly)` so exact table hit wins; if missed and `!isDefensiveOnly && IsKnownC2AttackPlatformName(systemName)`, return `MultiBeamAESA` with `Capabilities = EcmCapabilities.C2Attack`, `DefaultEaMode = AirborneEaMode.C2Attack`, `PowerSource = JammerPowerSource.AirborneInternalGen`, `SimultaneousBands = 3`.

4. **Tests (`tests/SPEAR.EW.Tests/SPEAR.EW.Tests.csproj` + `Program.cs`):**
   - Compile `Physics/C2AttackMath.cs` in `SPEAR.EW.Tests.csproj`.
   - Add `Check54_C2AttackMathAndCaps()`, `Check55_ConformalSectorWrapAndProfiles()`, `Check56_C2AttackMathZeroGc()` covering all Review Focus #1, #2, #4, #5 invariants plus `0`-byte allocation over 20,000 iterations.

---

### Task 2: External EW Profile Bridge (`ew_profiles.ini` Parser, Mod Loader, Public C# API, Config)

**Files:**
- Create: `src/SPEAR.EW/Data/EwExternalProfileParser.cs` (pure C#, compiled into `SPEAR.EW.Tests.csproj`)
- Create: `src/SPEAR.EW/Data/EwExternalProfileLoader.cs` (Unity/SeaPower `FileManager` scanner)
- Create: `src/SPEAR.EW/Data/EwCapabilityBridge.cs` (pure C# public API, compiled into `SPEAR.EW.Tests.csproj`)
- Modify: `src/SPEAR.EW/Data/EwTableDatabase.cs`
- Modify: `src/SPEAR.EW/Config/EwConfig.cs`
- Modify: `src/SPEAR.EW/EwPlugin.cs`
- Modify: `tests/SPEAR.EW.Tests/SPEAR.EW.Tests.csproj`
- Modify: `tests/SPEAR.EW.Tests/Program.cs`

#### Exact Specifications (Zero Guesswork)

1. **`src/SPEAR.EW/Data/EwTableDatabase.cs`** external registration API:
   - `internal static void ResetExternalEntries()`: restores `_ecms` and `Receivers` to built-in snapshots and clears `_airframes` (preserving any C# API registrations stored in separate `_apiEcms`/`_apiReceivers`/`_apiAirframes` applied on top, or re-applying them).
   - `internal static bool RegisterExternalEcm(string sectionName, EcmEwProfile profile, bool allowOverride, out bool blockedBuiltIn)`
   - `internal static bool RegisterExternalReceiver(string systemName, ReceiverTier tier, bool allowOverride, out bool blockedBuiltIn)`
   - `internal static void RegisterExternalAirframe(string platformName, AirframeEwProfile profile)`
   - `public static bool TryGetRawEcmProfile(string sectionName, out EcmEwProfile profile)` (used by `CopyFrom` and `EwCapabilityBridge`).

2. **`src/SPEAR.EW/Data/EwExternalProfileParser.cs`** (zero Unity/SeaPower references):
   - Types:
     - `public readonly struct EwExternalIniSource` (`string ModName`, `string FilePath`, `string Content`)
     - `public sealed class EwExternalLoadSummary` (`bool Enabled`, `bool AllowOverrides`, `int ScannedModCount`, `int LoadedModCount`, `int LoadedFileCount`, `int EcmCount`, `int EsmCount`, `int AirframeCount`, `int ClampedCount`, `int BlockedOverrideCount`, `IReadOnlyList<string> Warnings`)
   - Method: `public static EwExternalLoadSummary ParseAndApply(IReadOnlyList<EwExternalIniSource> sources, bool allowOverrides, int scannedModCount = 0)`
   - Exact INI rules:
     - Strip `;` and `#` comments (full-line and inline). Ignore blank lines.
     - Recognize `[ECM:<id>]`, `[ESM:<id>]`, `[Airframe:<id>]` (case-insensitive prefix; warn on unknown section type).
     - **`[ECM:<id>]` keys:**
       - `CopyFrom` — looks up existing ECM via `EwTableDatabase.TryGetRawEcmProfile`; if missing, append warning `"[Mod] Unknown CopyFrom '<val>' in [ECM:<id>]"` and continue from defaults.
       - `Architecture` (`Barrage|Spot|Deceptive|MultiBeamAESA`) — invalid enum adds warning.
       - `SimultaneousBands` (`int`) — clamp `[1, 4]`; if clamped, `clampedCount++` + warning.
       - `DefaultCoverRangeNm` (`float`) — clamp `[0, 20]`; if clamped, `clampedCount++` + warning.
       - `PowerSource` (`ShipOrLand|AirborneInternalGen|AirborneRatPod`) — invalid enum adds warning.
       - `Capabilities` (comma-separated `EcmCapabilities` flags: `None`, `C2Attack`) — unknown token adds warning.
       - `DefaultEaMode` (`RadarEa|Hybrid|C2Attack`) — if set to `C2Attack` or `Hybrid` without `C2Attack` capability, clamp to `RadarEa` + warning!
       - `C2PowerScale` (`float`) — clamp `[0.5, 1.5]`; if clamped, `clampedCount++` + warning.
       - `ArrayGroup` (`string`, trimmed).
       - `SectorDeg` (`min, max` two invariant floats) — validate both parse and `Math.Abs(max - min) > 0.1f && Math.Abs(max - min) <= 360.0f`; invalid format adds warning and leaves `HasBodySector = false`.
     - **`[ESM:<id>]` keys:** `Tier` (`Analog|EarlyDigital|Wideband`).
     - **`[Airframe:<id>]` keys:** `BusClass` (`None|TacticalFighterBus|HeavyApuBus`), `Capabilities` (`EcmCapabilities`), `DefaultEaMode` (`AirborneEaMode`).
     - Built-in override guard: if `RegisterExternalEcm`/`RegisterExternalReceiver` sets `blockedBuiltIn = true`, increment `BlockedOverrideCount` and add warning.

3. **`src/SPEAR.EW/Data/EwExternalProfileLoader.cs`** (Unity/SeaPower):
   - `internal static EwExternalLoadSummary LastSummary { get; private set; }`
   - `internal static bool HasLoaded { get; private set; }`
   - `internal static void EnsureLoaded(Action<string> logInfo = null)` (if `!HasLoaded && Singleton<FileManager>.Instance?.Directories != null`, runs `LoadFromActiveMods(logInfo)` — guarantees late-initialized `FileManager` still loads external profiles before the first mission starts!).
   - `internal static EwExternalLoadSummary Reload(Action<string> logInfo = null)`:
     - Calls `EwTableDatabase.ResetExternalEntries()` and `EwUnitStateManager.InvalidateProfileCaches()` (clear `_ecmMetaCache` / `_airframeBusCache` so live reloads immediately take effect!).
     - Scans `Singleton<FileManager>.Instance?.Directories` where `entry?.IsChecked == true && entry.DirectoryInfo != null` (skipping SPEAR's own template files — only load `ew_profiles.ini` and `ew/*.ini`, never `*.template.ini`).
     - Calls `EwExternalProfileParser.ParseAndApply(sources, EwConfig.AllowExternalEwOverrides, scannedModCount)`.

4. **`src/SPEAR.EW/Data/EwCapabilityBridge.cs`** (public static API in `DynamicEwMod.Data`):
   - `public static bool RegisterEcmProfile(string systemName, EcmEwProfile profile, bool allowOverride = false)`
   - `public static bool RegisterEsmReceiverTier(string systemName, string tierName, bool allowOverride = false)`
   - `public static void RegisterAirframeProfile(string platformName, AirframeEwProfile profile)`
   - `public static bool TryGetEcmProfile(string systemName, out EcmEwProfile profile)`
   - `public static bool HasC2AttackCapability(string systemName, string platformName = null)`
   - Runtime query delegates (wired by `EwPlugin.InitializeCore` / cleared by `EwPlugin.Shutdown` so `EwCapabilityBridge.cs` stays SeaPower-free):
     - `public static float GetUnitC2DisruptionLoad(int unitUniqueId)`
     - `public static AirborneEaMode GetUnitEaMode(int unitUniqueId)`
     - `public static bool SetUnitEaMode(int unitUniqueId, AirborneEaMode mode)`

5. **`src/SPEAR.EW/Config/EwConfig.cs` & `EwPlugin.cs`:**
   - Bind under `[EW]` (matching existing config pattern + fallback fields):
     - `EnableC2Attack` (default `true`)
     - `EnableExternalEwProfiles` (default `true`)
     - `AllowExternalEwOverrides` (default `false`)
   - In `EwPlugin.InitializeCore`: after `EwTableDatabase.Initialize(...)`, call `EwExternalProfileLoader.LoadFromActiveMods(...)` (if `EwConfig.EnableExternalEwProfiles`), and wire `EwCapabilityBridge` runtime delegates.

6. **Tests (`Check57_ExternalEwProfileParserAndBridge` in `Program.cs`):**
   - Test valid 4-face EA-37B `ew_profiles.ini` (`port`/`starboard`/`nose`/`tail` with `ArrayGroup=CompassCallBL3`, `SectorDeg`, `CopyFrom=AN/ALQ-249`, `[ESM:usaf_ea37b_bl3_esm]`, `[Airframe:usaf_ea37b]`).
   - Test all Review Focus #3 clamping/blocking/malformed-input warnings without exceptions.
   - Test `EwCapabilityBridge` registration & query methods.

---

### Task 3: Conformal `ArrayGroup` Routing & Mode-Aware Multi-Pod / Radar EA / Shot Caller / Self-Defense

**Files:**
- Modify: `src/SPEAR.EW/State/EwUnitStateManager.cs`
- Modify: `src/SPEAR.EW/State/EwMultiPodAndSurgeManager.cs`
- Modify: `src/SPEAR.EW/State/EwShotCallerManager.cs`
- Modify: `src/SPEAR.EW/Patches/DirectionalJammingPatch.cs`
- Modify: `src/SPEAR.EW/Patches/SelfScreenEmconPatch.cs`
- Modify: `src/SPEAR.EW/Patches/TerminalMissileJammingPatch.cs`
- Modify: `src/SPEAR.EW/Patches/EsmVisibilityPatch.cs`
- Modify: `src/SPEAR.EW/Patches/JammerRegistryAndCleanupPatch.cs`

#### Exact Specifications (Zero Guesswork)

1. **`src/SPEAR.EW/State/EwUnitStateManager.cs`:**
   - Extend `HeavyEwAirframeKeywords` (line 89) with `"ea-37"`, `"ec-37"`, `"ea37"`, `"ec37"`, `"compass call"`, `"compass_call"`, `"y-9g"`, `"il-22pp"`.
   - Call `EwExternalProfileLoader.EnsureLoaded(msg => EwPlugin.Log?.LogInfo(msg));` at the top of `GetOrCreateEcmMeta` and `ClassifyAirframeBusClass` (fast `if (HasLoaded) return;` O(1) bool check!).
   - Add `internal static void InvalidateProfileCaches()`: clears `_airframeBusCache` and bumps a generation counter `_profileCacheGen` checked in `CachedEcmMeta` so `Reload()` refreshes existing `ECMParameters` immediately!
   - Add per-unit mode state:
     - `private static readonly Dictionary<int, AirborneEaMode> _perUnitEaModes = new Dictionary<int, AirborneEaMode>(32);`
     - `private static readonly HashSet<int> _manualEaModeUnits = new HashSet<int>();`
     - `internal static bool HasUnitC2AttackCapability(ObjectBase unit)`: returns `true` if any non-destroyed offensive/universal ECM on `unit._obp._ecmSystems` has `profile.IsC2AttackCapable`, OR `EwTableDatabase.TryGetAirframeProfile(unitKey, out var ap) && (ap.Capabilities & EcmCapabilities.C2Attack) != 0`, OR `EwTableDatabase.IsKnownC2AttackPlatformName(unitName)`.
     - `internal static AirborneEaMode ResolveDefaultEaMode(ObjectBase unit)`: returns first C2-capable ECM's `DefaultEaMode` (or airframe profile's `DefaultEaMode`, else `AirborneEaMode.C2Attack` if `HasUnitC2AttackCapability`, else `AirborneEaMode.RadarEa`).
     - `internal static AirborneEaMode GetEffectiveEaMode(ObjectBase unit)`: if `!EwConfig.EnableC2Attack || !HasUnitC2AttackCapability(unit)` → `AirborneEaMode.RadarEa`; else `_perUnitEaModes.TryGetValue(unit.UniqueID, out var m) ? m : ResolveDefaultEaMode(unit)`.
     - `internal static void SetUnitEaMode(ObjectBase unit, AirborneEaMode mode, bool isManual = true)`: validates `HasUnitC2AttackCapability(unit)`, sets `_perUnitEaModes[uid] = mode`, tracks `_manualEaModeUnits`, calls `EwMultiPodAndSurgeManager.MarkSenseDirtyAndRefreshFuel(unit)` + `NotifyStateChanged()` + `NotifyMapOverlayChanged()`.
     - `internal static bool HasManualEaModeOverride(ObjectBase unit)`
     - Clean up `_perUnitEaModes` & `_manualEaModeUnits` in `OnUnitDestroyed(ObjectBase unit)` and `ClearAll()`.
     - Add helper `internal static bool IsPrimaryC2Frequency(Globals.Frequency freq)`: `true` for `VHF_Band`, `UHF_Band`, `L_Band`, `S_Band`.
     - Add helper `internal static C2BandClass ClassifyC2Band(Globals.Frequency freq)`: `VHF/UHF/L => PrimaryCommsVhUhfL`, `S => MidCommsS`, `C => UpperCommsC`, `X/Ku/K/Ka => HighRadarXKu`, else `None`.

2. **`src/SPEAR.EW/State/EwMultiPodAndSurgeManager.cs`:**
   - **Conformal `ArrayGroup` helpers (zero-GC `for` loops):**
     - `internal static bool IsCanonicalArrayGroupJammer(SensorSystemECM jammer, ObjectBase jamHost)`:
       - Get `profile` for `jammer`. If `!profile.HasArrayGroup`, return `true`.
       - Scan `jamHost._obp._ecmSystems`: find the FIRST actively radiating/tasked (`IsPodActivelyTasked`) offensive/universal ECM whose profile has the same `ArrayGroup` (`StringComparison.OrdinalIgnoreCase`). Return `ReferenceEquals(first, jammer)`.
     - `internal static bool TryResolveEffectiveArrayFace(SensorSystemECM radiatingJammer, ObjectBase jamHost, Vector3 victimPos, out SensorSystemECM activeFace, out ECMParameters faceEp, out EcmEwProfile faceProfile, out bool isDuplicateArraySlot)`:
       - Initialize `activeFace = radiatingJammer`, `faceEp = radiatingJammer?._ecm?._ep`, `isDuplicateArraySlot = false`.
       - Get `baseProfile` via `EwUnitStateManager.GetOrCreateEcmMeta(faceEp)`.
       - If `!baseProfile.HasArrayGroup`:
         - Check single-face body sector if `baseProfile.HasBodySector` (using `ComputeRelativeAzimuthDeg` + `IsAngleInSector`), check `distSq <= faceEp._maxRange * faceEp._maxRange`, return result.
       - If `baseProfile.HasArrayGroup`:
         - If `!IsCanonicalArrayGroupJammer(radiatingJammer, jamHost)` → set `isDuplicateArraySlot = true`, return `false`.
         - Compute `delta = victimPos - jamHost.transform.position`; `relAzDeg = C2AttackMath.ComputeRelativeAzimuthDeg(jamHost.transform.forward.x, jamHost.transform.forward.z, delta.x, delta.z)`.
         - Scan `jamHost._obp._ecmSystems` for the operational (`!IsDestroyed && !Inoperable.Value && e._ecm?._ep != null`) entry in the same `ArrayGroup` whose `!p.HasBodySector || C2AttackMath.IsAngleInSector(relAzDeg, p.SectorMinDeg, p.SectorMaxDeg)`.
         - If none found (destroyed/inoperable face — Review Focus #2) → return `false`.
         - Check `(victimPos - cand.SensorPosition).sqrMagnitude <= candEp._maxRange * candEp._maxRange` → if out of range, return `false`.
         - Output `activeFace = cand`, `faceEp = candEp`, `faceProfile = candProfile`, return `true`.
   - **Unified suite pod counting in `RefreshMultiPodAndThreatSensing` (lines 847–866 & `AcquireOrReuseSecondaryPod`):**
     - When counting `totalOff`, do NOT increment `totalOff` for additional ECM entries whose `ArrayGroup` was already seen on this unit (compare against up to 4 seen group names or earlier indices with a tiny nested `for` loop — 0 bytes GC!).
     - In `AcquireOrReuseSecondaryPod`: never select a secondary pod whose `ArrayGroup` matches `primary`'s `ArrayGroup`.
   - **Pure `C2Attack` band focus & virtual beams in `RefreshMultiPodAndThreatSensing` (lines 976–1160):**
     - Check `AirborneEaMode eaMode = EwUnitStateManager.GetEffectiveEaMode(unit);`.
     - If `eaMode == AirborneEaMode.C2Attack`:
       - Build `c2BandMask` from `primEp._frequencies` preferring `VHF`/`UHF`/`L`/`S` bits (Review Focus #4: works even when `t1Mask == 0 && t2Mask == 0` against radar-silent EMCON fleets!). Set `st.FocusedBandMask = c2BandMask != 0u ? c2BandMask : SelectPriorityBandsBitmask(...)`.
       - When scoring `_threatClusters` for `MultiBeamAESA` virtual beams 2–3: skip undetected hostile objects (only consider units currently present in `unit._taskforce?.PlottingTable?.LocalVehicles` so there is zero AI omniscience!), and score by **C2 node value**: Carrier/Airfield (`_flightDeck != null`) `+120`, AWACS/Datalink source (`ReactionTime.IsDatalinkSource(obj)`) `+100`, Formation flagship (`obj.IsFormationLeader`) `+75`, SAM/AAW combatant (`_aawCapability > 0`) `+55`, other hostile `+25`, minus `distNm * 0.25f`.
     - If `eaMode == AirborneEaMode.Hybrid`: blend `0.5f * radarScore + 0.5f * c2Score` (also gated on taskforce visibility for silent contacts).
   - **Escort bubble gate (`TryGetEscortBubbleInfo`, line 695):**
     - If `EwUnitStateManager.GetEffectiveEaMode(jammer._baseObject) == AirborneEaMode.C2Attack`, return `false`.

3. **Patches integration:**
   - **`DirectionalJammingPatch.cs`**:
     - In `AddEngagementIssuesPostfix` (line 204): skip jammers whose `GetEffectiveEaMode(ecm._baseObject) == AirborneEaMode.C2Attack`, and for `ArrayGroup` jammers require `TryResolveEffectiveArrayFace(..., targetObject.transform.position, ...)`.
     - In `ApplyJammingPrefix` standoff loop (line 503):
       - Call `TryResolveEffectiveArrayFace(jammer, jamHost, sourcePosition, out SensorSystemECM effFace, out ECMParameters effEp, out EcmEwProfile effProfile, out bool isDup)`; if `false`, `continue`.
       - `float radarModeMult = C2AttackMath.GetRadarEaPowerMultiplier(EwUnitStateManager.GetEffectiveEaMode(jamHost));`
       - If `radarModeMult <= 0f` → `continue` (pure `C2Attack` causes `0%` radar noise blinding!).
       - Use `effFace`, `effEp`, `effProfile` for frequency check, `effResidual`, `bandFactor`, `combinedMult`, `escortSsjNoise` (multiplied by `radarModeMult`), and `ComputeStandoffNoiseFactor(clampedPeakKw * combinedMult * radarModeMult, effEp._gainFactor, ...)`.
     - In `ApplyJammingPrefix` **Friendly Co-Band EMI** loop (line 620):
       - Resolve `TryResolveEffectiveArrayFace(fj, fjHost, sourcePosition, out SensorSystemECM effFj, out ECMParameters effEp, out EcmEwProfile effProfile, out _)`; if `false`, `continue`.
       - If `GetEffectiveEaMode(fjHost) == AirborneEaMode.C2Attack` and `!EwUnitStateManager.IsPrimaryC2Frequency(frequency)` → `continue` (only actively transmitted VHF/UHF/L/S bands cause Friendly Co-Band EMI!).
   - **`SelfScreenEmconPatch.cs` (line 47) & `TerminalMissileJammingPatch.cs` (line 146 + deception/noise checks):**
     - If `(ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal) && EwUnitStateManager.GetEffectiveEaMode(target) == AirborneEaMode.C2Attack`, skip/return `false` (`0%` radar self-screening and no offensive-pod terminal RF seeker jamming; separate `ECMType.Defensive` pods remain completely unaffected).
     - In `SelfScreenEmconPatch.ComputeSelfScreenNoisePower`, if `GetEffectiveEaMode(target) == AirborneEaMode.Hybrid`, scale `Offensive`/`Universal` SSJ power by `0.65f`; also apply `TryResolveEffectiveArrayFace` when `radarHost != null`.
   - **`EsmVisibilityPatch.cs` (line 77):**
     - For `SensorSystemECM sEcm`: resolve `TryResolveEffectiveArrayFace(sEcm, targetObject, ownPosition, out SensorSystemECM effFace, out ECMParameters effEp, out EcmEwProfile effProfile, out bool isDup)`. If `false`, remove at `i` and `continue` (prevents duplicate `ArrayGroup` ESM entries and ensures nose/tail ESM signature matches nose/tail power while cheek ESM matches cheek power!).
     - If `GetEffectiveEaMode(targetObject) == AirborneEaMode.C2Attack`, filter the frequency loop to `EwUnitStateManager.IsPrimaryC2Frequency(freq)` (active C2 bands still break EMCON and are heard by enemy ESM!).
   - **`EwShotCallerManager.cs` (`ApplyBandSplit`, line 927 & `BandSplitStack`, line 615):**
     - Skip radar band-split reassignment when `EwUnitStateManager.GetEffectiveEaMode(unit) == AirborneEaMode.C2Attack`.
   - **`JammerRegistryAndCleanupPatch.cs`:**
     - In `SensorSystemEcmOnFixedUpdatePostfix` (line 36): for `ArrayGroup` jammers, evaluate targets using `TryResolveEffectiveArrayFace` (using the matched face's `_maxRange` rather than only the primary slot's `_maxRange` — critical so a target to Starboard at `200 nmi` still enters `_ECMSystemsTryingToJamMe` even if vanilla activated a `150 nmi` Nose slot, or vice-versa!).
     - In `OnDestroy` & `destroyObject`: call `EwC2AttackManager.OnUnitDestroyed(__instance)`.

---

### Task 4: 4-Layer C2 Attack Runtime, `ReactionTime`/`AI`/`Taskforce` Patches, Datalink & Counter-ARM

**Files:**
- Create: `src/SPEAR.EW/State/EwC2AttackManager.cs`
- Create: `src/SPEAR.EW/Patches/C2AttackPatch.cs`
- Modify: `src/SPEAR.EW/State/EwDatalinkManager.cs`
- Modify: `src/SPEAR.EW/State/EwCounterArmManager.cs`
- Modify: `src/SPEAR.EW/UI/EwMapOverlayManager.cs`
- Modify: `src/SPEAR.EW/EwPlugin.cs`

#### Exact Specifications (Zero Guesswork)

1. **`src/SPEAR.EW/State/EwC2AttackManager.cs`:**
   - Struct `internal struct C2VictimSnapshot`:
     - `float C2Load`, `C2DisruptionLevel Level`, `float OrientMult`, `float AcqMult`, `bool LocalPlotOnly`, `bool NoRemoteOrient`, `bool NoDeconflict`, `bool NoDatalinkSource`, `int DominantJammerUnitId`.
   - Pre-allocated state (zero steady-state GC):
     - `_victimSnapshots` (`Dictionary<int, C2VictimSnapshot>(128)`), `_jammerDisruptedCounts` (`Dictionary<int, (int Total, int Isolated)>(16)`), `_aiLaunchGateUntil` (`Dictionary<long, double>(32)` keyed by `(uid << 1) | (isAirstrike ? 1 : 0)`), `_pendingAlertSensorUntil` (`Dictionary<int, double>(64)`), `_pendingAlertUnits` (`Dictionary<int, ObjectBase>(64)`), `_aiModeNextEvalTime` (`Dictionary<int, double>(16)`), `_scratchIntKeys` (`List<int>(32)`), `_scratchActiveC2Jammers` (`List<SensorSystemECM>(16)`).
   - `internal static void Tick(double now)`:
     - Guard: if `!EwConfig.EnableMod || !EwConfig.EnableC2Attack`, clear `_victimSnapshots` if non-empty and return.
     - If `GameTime.IsPaused()` → return.
     - Throttle full rebuild to `0.5 s` (`now - _lastTickTime >= 0.5 || now < _lastTickTime`).
     - Step 1: Collect canonical active C2-mode jammers (`GetEffectiveEaMode(host)` is `C2Attack` or `Hybrid`, `IsSensorEffectivelyOn`, `Jams.Value`, `!InPause`, `!CarrierLaunchStandby.IsSilent`, `IsCanonicalArrayGroupJammer`).
     - Step 2: AI Compass Call mode evaluation (`20.0 s` cadence per AI C2-capable unit without `HasManualEaModeOverride`): if jamming a hostile target and any friendly `Aircraft` in `host._taskforce._taskforceAircraft` is within `40 nmi` of that jammed target (and the target has `_aawCapability > 0`), set `Hybrid`; otherwise set `C2Attack`.
     - Step 3: Rebuild `_victimSnapshots`:
       - Iterate `allObjs = Singleton<ObjectsManager>.Instance?._listOfAllObjects`. Skip null, destroyed, submerged, `Missile`, `Deco`, `SeaMine`, or units with no hostile C2 jammer.
       - For each candidate hostile C2 jammer:
         - Call `TryResolveEffectiveArrayFace(jammer, jamHost, victimPos, out var effFace, out var effEp, out var effProfile, out _)`; if `false`, continue.
         - Check `RadarCalculator.getRadarHorizon(effFace.SensorPosition.y, Mathf.Max(victimPos.y, 0.30f), false, Utils.TerrainAltForHorizon(jamHost, victim))` and `TerrainUtils.IsLineOfSightBetween(jamHost, victim, effFace.SensorPosition.y)._los`.
         - Best C2 band weight × band factor: iterate `effEp._frequencies`, compute `C2AttackMath.GetC2BandWeight(EwUnitStateManager.ClassifyC2Band(f)) * (EwConfig.EnableFiniteBandPower ? GetBandPowerFactorForJammer(effFace, jamHost, f, in effProfile) : 1.0f)`, take max.
         - Beam off-axis emission: `halfFov = (effEp._jamConeFov > 1f ? effEp._jamConeFov : 30f) * 0.5f`; call `TryMatchAnyBeamForVictim(jammer, jamHost, victimPos, halfFov, out _, out float offAxisDeg)`; `beamEmission = EwPhysicsMath.ComputeJammerOffBoresightEmission(offAxisDeg, halfFov, effProfile.Architecture)`.
         - Combined mult & clamped peak kW: `GetUnitCombinedPowerMult(effFace, jamHost, in effProfile, victimPos, includeBankAnd3D: true, out float clampedPeakKw)`.
         - Victim resilience:
           - Resolve `DatalinkJamTier` & `isSatcom`: if `CecEwBridge.IsActive && CecEwBridge.TryGetPlatformDatalinkInfo(victim, out EwDatalinkFlags flags, out int cecTier)`, use `NetworkEwMath.ClassifyDatalinkTier(flags, cecTier)` and `isSatcom = (flags & EwDatalinkFlags.SatcomUplink) != 0`. Else map native `ReactionTime.DatalinkTier(victim)` (`>= 4 -> Tier1_DirectionalLpi`, `>= 2 -> Tier2_FhssTactical`, else `Tier3_LegacyNarrowband`), `isSatcom = false`.
           - Crew skill tier `0..4` from `victim._crew._esmIdentificationSpeed` (same bands as `EwCounterArmManager.GetCrewSkillTier`: `<0.85->0`, `<1.05->1`, `<1.25->2`, `<1.45->3`, else `4`).
           - CEC health factor: `SPEAR.CEC.CecModuleSimulation.GetState(victim).Factor`.
         - Sum `C2AttackMath.ComputeJammerC2Contribution(...)` linearly into `totalLoad`.
       - Clamp via `C2AttackMath.ClampVictimC2Load(totalLoad, isSatcom)`. If `>= 0.35f`, store `C2VictimSnapshot` and increment dominant jammer's `(Total, Isolated)` count.
     - Step 4: Flush `_pendingAlertSensorUntil`: for each entry where `now >= until`, OR `unit.HasObservedIdentifiedInboundWeapon()`, OR victim is no longer `Severe`: remove entry, and if `!unit.IsDestroyed && !unit.Emcon.Value && !EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable(unit)`, call `unit.EnableAllActiveSensors(false)`.
   - `internal static bool ShouldThrottleAiAirLaunch(ObjectBase host, bool isAirstrike)`:
     - If `!EwConfig.EnableMod || !EwConfig.EnableC2Attack || host == null || host.IsPlayerObject` → `false`.
     - Look up `TryGetVictimState(host, out var snap)`; `float delay = C2AttackMath.ComputeAiLaunchThrottleSec(snap.Level);` if `delay <= 0f` → `false`.
     - Check `_aiLaunchGateUntil[key]`: if `now < gateUntil`, return `true` (throttled!). Else set `_aiLaunchGateUntil[key] = now + delay`, increment `TotalDelayedAiLaunches`, and return `false` (allow this check, then throttle the next window).
   - `internal static bool TryDeferAiRaiseAlertSensor(ObjectBase unit)`:
     - If `!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || unit.IsPlayerObject` → `false`.
     - If `!TryGetVictimState(unit, out var snap) || snap.Level != C2DisruptionLevel.Severe` → `false`.
     - If `unit.HasObservedIdentifiedInboundWeapon()` → `false`.
     - Record `_pendingAlertSensorUntil[unit.UniqueID] = now + C2AttackMath.ComputeRaiseAlertDeferralSec(crewTier)`, `_pendingAlertUnits[unit.UniqueID] = unit`, increment `TotalDeferredAlerts`, return `true`.

2. **`src/SPEAR.EW/Patches/C2AttackPatch.cs`:**
   - Verified `Seapower-Scripts.dll` Harmony targets:
     - `[HarmonyPatch(typeof(ReactionTime), "OrientDelay", new[] { typeof(float), typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - `[HarmonyPatch(typeof(ReactionTime), "ConcurrentOrientLimit", new[] { typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - `[HarmonyPatch(typeof(ReactionTime), "Acquisition", new[] { typeof(ObjectBase), typeof(WeaponParameters), typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - `[HarmonyPatch(typeof(ReactionTime), "CanOrientRemoteTracks", new[] { typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - `[HarmonyPatch(typeof(ReactionTime), "IsDatalinkSource", new[] { typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - `[HarmonyPatch(typeof(ReactionTime), "CanDeconflictTargets", new[] { typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - `[HarmonyPatch(typeof(ReactionTime), "UsesLocalPlotOnly", new[] { typeof(ObjectBase) })]` `[HarmonyPostfix]`
     - **Every single one** starts with: `if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;`
     - `[HarmonyPatch(typeof(AI), "CheckCAPLaunch")]` `[HarmonyPrefix]` (uses cached `AccessTools.FieldRef<AI, ObjectBase>("_baseObject")`; if throttled, sets `__result = 0; return false;`).
     - `[HarmonyPatch(typeof(AI), "CheckAirstrikeLaunch")]` `[HarmonyPrefix]` (if throttled, `return false;`).
     - `[HarmonyPatch(typeof(Taskforce), "RaiseAlert", new[] { typeof(bool) })]` `[HarmonyPrefix]` + `[HarmonyFinalizer]` setting `private static bool _inTaskforceRaiseAlert;` paired with `[HarmonyPatch(typeof(ObjectBase), "EnableAllActiveSensors", new[] { typeof(bool) })]` `[HarmonyPrefix]` returning `false` only when `_inTaskforceRaiseAlert && EwC2AttackManager.TryDeferAiRaiseAlertSensor(__instance)`.

3. **`src/SPEAR.EW/State/EwDatalinkManager.cs`:**
   - In `EvaluateMissileUplinkJamLoad` (after line 139):
     ```csharp
     if (missile._seeker is ActiveRadarSeeker activeRadarSeeker && activeRadarSeeker.isActive())
         return false;
     ```
   - In `ComputeReceiverBandJamLoad` (line 586):
     - Call `TryResolveEffectiveArrayFace(jammer, jammer._baseObject, rxPos, out var effFace, out var effEp, out var effProfile, out _)`; if `false`, `continue`.
     - Track `bool matchedPrimaryC2 = false;` inside the frequency overlap loop (`if (EwUnitStateManager.IsPrimaryC2Frequency(freq)) matchedPrimaryC2 = true;`).
     - Multiply `combinedMult` by `C2AttackMath.GetCommsJamMultiplier(effProfile.Capabilities, EwUnitStateManager.GetEffectiveEaMode(jammer._baseObject), effProfile.C2PowerScale, matchedPrimaryC2)`.

4. **`src/SPEAR.EW/State/EwCounterArmManager.cs`:**
   - Where reaction delay is computed (around line 625): add `C2AttackMath.ComputeCounterArmC2DelaySec(c2Snap.C2Load)`.
   - Where blinking handoff interval is computed: add `C2AttackMath.ComputeCounterArmC2DelaySec(c2Snap.C2Load)`.
   - In land-to-land umbrella check (when distance `> 5 nmi`): treat umbrella link as disrupted if `EwC2AttackManager.TryGetVictimState(site, out var c2Snap) && c2Snap.Level >= C2DisruptionLevel.Heavy` (or protector is `Heavy`/`Severe`).

5. **`src/SPEAR.EW/UI/EwMapOverlayManager.cs` (line 73) & `src/SPEAR.EW/EwPlugin.cs` (line 70):**
   - Call `EwC2AttackManager.Tick(GameTime.missionElapsedTime);` right after `EwCounterArmManager.Tick(...)` in `EwMapOverlayManager.Update()`.
   - Call `EwC2AttackManager.ClearAll();` and `EwUnitStateManager.ClearEaModes();` in `EwPlugin.Shutdown()`.

---

### Task 5: EW Tab UI, Incoming C2 Badge, Map Overlay Tinting, F10 Diagnostics & EW Docs

**Files:**
- Modify: `src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs`
- Modify: `src/SPEAR.EW/UI/EwMapOverlayManager.cs`
- Modify: `src/SPEAR.EW/UI/EwDebugOverlay.cs`
- Create: `docs/EW/COMPASS_CALL_C2_ATTACK.md`
- Modify: `docs/EW/README.md`

#### Exact Specifications (Zero Guesswork)

1. **`src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs`:**
   - **Jammer section (right above Pod Strategy at line 1182):**
     - Only when `EwConfig.EnableC2Attack && EwUnitStateManager.HasUnitC2AttackCapability(_unit)`:
     - Render header `EA MISSION MODE` (`FontSize = 10f`, `BrushTextMuted`, `FontWeights.Bold`) + 3-column `Grid` of toggle buttons (`C2 Attack` | `Hybrid` | `Radar EA`), using a helper `MakeEaModeButton(string label, AirborneEaMode mode, Brush activeBrush, string tipTitle, string tipBody, string tipFooter)` mirroring `MakePodStrategyButton` (line 3163).
     - Below the 3 buttons, add `_eaModeStatusText` (`TextBlock`, `FontSize = 10.5f`, `TextWrapping.Wrap`), updated in live refresh:
       - `C2Attack`: `$"C2 Attack (100% C2 · 0% Radar) · Disrupting {tot} hostile ({iso} isolated)"`
       - `Hybrid`: `$"Hybrid (65% C2 · 65% Radar) · Disrupting {tot} hostile ({iso} isolated)"`
       - `RadarEa`: `"Radar EA (0% C2 · 100% Radar · Growler-equivalent)"`
   - **Incoming Spectrum Picture card (below `_spectrumDatalinkHost` at line 944):**
     - Add `_spectrumC2Text` (`TextBlock`, `FontSize = 11f`, `TextWrapping.Wrap`, initially `Visibility.Collapsed`) inside `_spectrumC2Host` (`Border` with hover tooltip showing Orient multiplier, Acquisition multiplier, and Local Plot / Deconfliction status).
     - Updated during live spectrum refresh via `EwC2AttackManager.TryGetVictimState(_unit, out var c2Snap)`:
       - `None` → `Visibility.Collapsed`
       - `Light` → `BrushTextAmber`, `"C2 / OODA: CONTESTED (Light)"`
       - `Heavy` → `BrushTextAmber`, `"C2 / OODA: DEGRADED (No Deconfliction · Slow OODA)"`
       - `Severe` → `BrushRed`, `"C2 / OODA: ISOLATED (Local Plot Only · Severe OODA)"`

2. **`src/SPEAR.EW/UI/EwMapOverlayManager.cs`:**
   - Add `internal AirborneEaMode EaMode;` to `UnitOverlaySlot`.
   - Define `StrokeOwnJamC2` / `FillOwnJamC2` (amber-violet tint) and `StrokeOwnJamHybrid` / `FillOwnJamHybrid` (teal-amber tint) alongside `StrokeOwnJamWide` / `FillOwnJamWide`.
   - In `Rebuild` (line 593): set `slot.EaMode = EwUnitStateManager.GetEffectiveEaMode(unit);` and skip duplicate non-canonical `ArrayGroup` slots via `EwMultiPodAndSurgeManager.IsCanonicalArrayGroupJammer(ecm, unit)`.
   - In `Render` (line 815): when `!s.IsSurging`, pick C2 or Hybrid stroke/fill when `s.EaMode == AirborneEaMode.C2Attack` or `Hybrid`.

3. **`src/SPEAR.EW/UI/EwDebugOverlay.cs`:**
   - Add toggles (around line 158): `EnableC2Attack`, `EnableExternalEwProfiles`, `AllowExternalEwOverrides` (trigger `NotifyMapOverlayChanged` on change).
   - Add compact telemetry block showing `C2 Attack: Jammers={ActiveC2JammerCount} | Disrupted={TotalDisruptedUnits} (Isolated={TotalIsolatedUnits}) | DelayedLaunches={TotalDelayedAiLaunches} | DeferredAlerts={TotalDeferredAlerts}`.
   - Add External EW Profiles block showing `EwExternalProfileLoader.LastSummary` counts + up to 5 warnings + `Reload External Profiles` button calling `EwExternalProfileLoader.Reload(msg => EwPlugin.Log?.LogInfo(msg))`.

4. **`docs/EW/COMPASS_CALL_C2_ATTACK.md` & `docs/EW/README.md`:**
   - Document player controls (`C2 Attack` / `Hybrid` / `Radar EA`), 4-layer C2 Attack mechanics, conformal `ArrayGroup` body-sector routing, and modder contract for `ew_profiles.ini` + `EwCapabilityBridge`. Link from `docs/EW/README.md`.

---

## PART B — INTEGRATOR LANE (Antigravity after Codex Diff Audit & Merge, Task 6)

### Task 6: Packaging Template, `G:\Project\EA-37B-Compass-Call` Updates, `CHANGELOG.md`, and Release Build

**Files (Integrator-owned — NOT edited by Codex):**
- Create: `workshop/ew_profiles.template.ini`
- Modify: `scripts/build-package.ps1` (copy `workshop\ew_profiles.template.ini` into `dist\SPEAR`)
- Modify: `CHANGELOG.md`
- Remove: `G:\Project\EA-37B-Compass-Call\usaf_ea37b_compass_call_ew.dll` (keep `usaf_ea37b_fan_visuals.dll`)
- Modify: `G:\Project\EA-37B-Compass-Call\systems\sensors\usaf_ea37b.ini`
- Modify: `G:\Project\EA-37B-Compass-Call\aircraft\usaf_ea37b.ini`
- Create: `G:\Project\EA-37B-Compass-Call\ew_profiles.ini`
- Modify: `G:\Project\EA-37B-Compass-Call\_info.ini`
- Modify: `G:\Project\EA-37B-Compass-Call\language_en\aircraft_names.ini`
- Modify: `G:\Project\EA-37B-Compass-Call\language_en\systemgroups.ini`

#### Exact `G:\Project\EA-37B-Compass-Call` INI Changes
1. **`systems\sensors\usaf_ea37b.ini`:**
   - Keep `usaf_ea37b_bl3_port` & `usaf_ea37b_bl3_starboard`: `PeakPower=35`, `Gain=12`, `JamConeViewArcs=120`, `MaxRange=463`.
   - Change `usaf_ea37b_bl3_nose` & `usaf_ea37b_bl3_tail`: `PeakPower=10`, `Gain=8`, `JamConeViewArcs=60`, `MaxRange=277.8`.
   - Add wideband ESM receiver (verified against vanilla `sensors.ini` ESM schema):
     ```ini
     [usaf_ea37b_bl3_esm]
     Kind=ESM
     Gain=18
     HasDataLink=True
     AngularResolution=2.0
     Frequencies=All
     ```
2. **`aircraft\usaf_ea37b.ini`:**
   - Change `NumberOfSensorSystems=6` and append:
     ```ini
     [SensorSystem6]
     Type=ESM
     SystemName=usaf_ea37b_bl3_esm
     Mount=Dummy
     ModuleType=Sensor
     ```
3. **`G:\Project\EA-37B-Compass-Call\ew_profiles.ini`:**
   - Register all 4 conformal faces (`ArrayGroup = CompassCallBL3`, `Architecture = MultiBeamAESA`, `SimultaneousBands = 3`, `DefaultCoverRangeNm = 12.0`, `PowerSource = AirborneInternalGen`, `Capabilities = C2Attack`, `DefaultEaMode = C2Attack`, `C2PowerScale = 1.0`, `SectorDeg`: port `-150, -30`, starboard `30, 150`, nose `-30, 30`, tail `150, 210`), `[ESM:usaf_ea37b_bl3_esm]` (`Tier = Wideband`), and `[Airframe:usaf_ea37b]` (`BusClass = HeavyApuBus`, `Capabilities = C2Attack`, `DefaultEaMode = C2Attack`).
4. **Update `_info.ini`, `language_en\aircraft_names.ini`, `language_en\systemgroups.ini`** to reference **SPEAR** instead of `DynamicEW 0.6.1`, document the weaker nose/tail sectors, and name `[usaf_ea37b_bl3_esm]`.
5. **Final Verification:** Run `.\scripts\test-offline.ps1` and `.\scripts\build-package.ps1`, confirm 0 errors, and clean up the Codex worktree (`codex-dispatch.ps1 -Cleanup -DeleteBranch`).
