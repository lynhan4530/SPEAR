# SPEAR.Seeker Phase 5 — Zero-Dice Physical `IR / IIR` Seekers & Clean `SPEAR.IR` Split

> **Status:** Implemented & Live QA Verified (2026-12-22) — see [PHASE_5_MANUAL_TEST.md](PHASE_5_MANUAL_TEST.md)  
> **Pillar:** `SPEAR.Seeker` (Stage 2 Pillar #6) + `SPEAR.Core` + clean boundary with `SPEAR.IR`  
> **CSV Catalog:** `data/seeker_tables/03_IR_IIR_Seekers.csv` (`247` rows: `139` AAW, `5` Dual, `93` ASuW/Land, `10` Bombs) & `data/seeker_tables/07_Countermeasures.csv` (`27` rows)  
> **Non-Goals:** No new *ExtendedGuidance* support (existing Stage 1 `EgIrSeekerBridge` stays untouched and calls moved helpers directly in C#), no `WeaponSystemChaff` auto-launch rewrites, no `TV`/`Laser` optical seekers (Phase 4), no Phase/Stage identifiers in C# symbols, config keys, log tags, or UI labels, and no per-milestone config toggles.

---

## 1. Live-Engine & Codebase Audit Summary

Verified directly against `.game-ref/Seapower-Scripts/`, `src/SPEAR.IR/`, `src/SPEAR.Seeker/`, and `data/seeker_tables/` (2026-12-21):

1. **Vanilla `IRSeeker.cs` (114 lines) flaws:**
   - `isInRange()` (lines 16–31) uses `_ammoObject._launchPosition` when unmounted instead of the missile's live seeker position.
   - `searchForTarget()` (lines 44–113) snaps the seeker look vector instantaneously (no slew rate limit), calls `SensorUtils.CalculateTargetIRValue(item, unityPosition)` (inverse-square on scalar `_irSignatureValue * CalculateIRScalingFactor`), calls `CheckCountermeasureLock(item)` (dice roll + `35 s` lockout + `300 s` `_ignoredObjects` ban + player-only spoof cap), and **immediately `break;`s** on the first winning countermeasure roll.
   - Lines 89–94 hold a **hardcoded `2.0 s` magic echo memory** (`_strongestSensorEcho = strongestSensorEcho`) after target loss with zero blind coast drift or angular separation.
   - Line 627–630 of `SeekerBase.CheckCountermeasureLock()` (0-arg) clears `_ammoObject.CurrentIntendedTargetObject = null` for `IRSeeker` when a decoy leaves FOV, permanently killing reacquisition.
2. **Vanilla `ChaffCloud` / `07_Countermeasures.csv` (`27` rows):**
   - Sea Power has **no separate flare ammunition type** — every airborne and shipboard countermeasure spawns a `ChaffCloud` (`ObjectBase.ObjectType.Chaff`) with both `RcsRaw` and `IrSignatureRaw` (`Large` or `VeryLarge`).
   - `chaff_dircm` (Apache mod) ships with `SpoofChance=20`, `RcsRaw=0`, `IrSignatureRaw=VeryLarge` — an ahistorical instant-spoof hack.
   - `usn_mk234_nulka` and `usn_mk234_nulka_adap` are **pure active RF hovering decoys** (`ActiveRfRepeater`) — they emit **zero** IR flare signature.
3. **`AmmunitionParameters.cs:2070` default immunity trap (`42` rows):**
   - `42` entries in `03_IR_IIR_Seekers.csv` (`HasExplicitAntiCmBonus=False`) omit `AntiCountermeasuresBonus` and silently default to `1.0f` (`100%` flare immunity in vanilla), including `dts_agm-65d`, `plaaf_pl-5c`, `plaaf_pl-8b`, `plan_hq-10`, `plan_hq-10a`, `ru_kh-38mt`, `wp_aa-10b_mi`, `wp_aa-10d_mi`.
   - `178` entries specify explicit `SeekerGimbalFOV` (`HasExplicitGimbalFov=True`); the remaining `69` omit it.
4. **Mis-tagged non-thermal entries in `03_IR_IIR_Seekers.csv`:**
   - Workshop mods tag GPS/INS bombs, ASW torpedo rockets, ABM kinetic kill vehicles, MALD decoys, and even a few ARH anti-ship missiles as `IRHoming` (see Section 5.2 full audit table).
5. **Existing `SPEAR.IR` cross-references verified:**
   - `EgIrSeekerBridge.cs:483` calls `SunSeekerSpoofPatch.TryGetActiveSunChaseDirection(...)` and `:520` calls `ThermalScalingPatch.ComputeCalibratedAirSeekerRangeUnity(...)`.
   - `LifecycleAndUiPatch.cs:24,37` calls `SunSeekerSpoofPatch.RemoveMissile(...)`.
   - `DynamicIrOverlay.cs:262–264,347–349,417,489–503` reads `UncagedIrSeekerPatch` and `SunSeekerSpoofPatch` telemetry.
   - `DircmEquipmentCatalog.cs` already maps exact unit IDs for `AN/AAQ-45 DAIRCM` (`usmc_ah-1z`, `usmc_uh-1y`, `usn_mh-60s`), `AN/AAQ-24 LAIRCM` (`usn_p-8a`, `usn_p_8a`, `usmc_mv-22b`, `usmc_kc-130j`), `CIRCM` (`usa_ah-64e`), and `101KS-O` (`wp_su-57`).
6. **Existing `SPEAR.Seeker` reuse verified:**
   - `ChaffCloudManager` already tracks every live `ChaffCloud` (`ChaffCloudEntry`, zero-GC flat list, `RelocationHandler`-safe, `CloudsManager` wind velocity, destroy pruning).
   - `PhysicalChaffPatch.cs` already owns `SeekerBase.CheckCountermeasureLock(ObjectBase)` and `SeekerBase.CheckCountermeasureLock()` scoped to `IsRfSeekerMissile(missile)`.
   - `SeekerKinematicsPatch.cs` already owns `WeaponBase.CommonLaunchSetup`, `Missile.SetMissileCourse`, `SeekerBase.isInSensorFOV`, `Missile.CalcEstimatedTargetPosition`, and `WeaponBase.SeekerTargetLongLost` scoped to RF seekers.
   - `SeekerStatusViewModelBadgePatch` already patches `SeekerStatusViewModel.RefreshHeader`.

---

## 2. Clean `SPEAR.IR` ↔ `SPEAR.Seeker` Boundary & File Map

### 2.1 Stays in `src/SPEAR.IR/` (Target Thermal Physics + Platform IRST/FLIR)
| File | Responsibility |
| --- | --- |
| `Thermal/TargetThermalEngine.cs` | Unified dual-band MWIR/LWIR target state, thermal inertia, ship fires, sun direction/angle sampling, weather cloud-relation sampling (called directly in C# by `SPEAR.Seeker`) |
| `Thermal/ThermalPhysicsMath.cs` | Target signature math (`EvaluateAircraft`, `EvaluateMissile`, `EvaluateHelicopter`, `EvaluateVessel`, `StepThermalInertia`) & IRST math (`ComputeIrstRangeNM`, `ComputeIrEnvironmentFactor`). Keep `ComputeIrSeekerRangeNM`, `ApplyIrSeekerWeatherNM`, and `ComputeSunSpoofBuildRate` here only if needed by `EgIrSeekerBridge`, or relocate pure seeker math to `SPEAR.Core.IrSeekerPhysicsMath` and call from both (recommended: single source of truth in `SPEAR.Core`) |
| `Thermal/ThermalProfileCatalog.cs` | Unit thermal profiles & IRST/FLIR sensor profiles (IR seeker profile building moves to `SPEAR.Core.IrSeekerClassifier`) |
| `Thermal/DircmEquipmentCatalog.cs` | Exact unit-ID → DIRCM suite catalog (`LAIRCM`, `DAIRCM`, `CIRCM`, `101KS-O`), queried directly by `SPEAR.Seeker` |
| `Patches/IrSignatureParsingPatch.cs` | Numeric `IRSignatureValues` INI parsing fix |
| `Patches/IrstSensorPatch.cs` | Platform `SensorSystemVisual` (`SystemType.SensorInfrared`) IRST/FLIR overhaul |
| `Patches/ThermalScalingPatch.cs` *(trimmed)* | Keeps **only** `SensorUtils.CalculateIRScalingFactor` prefix (the target thermal signature contract). All 3 missile hooks move to `SPEAR.Seeker` |
| `Patches/EgIrSeekerBridge.cs` | **Untouched legacy EG bridge** — calls moved `SPEAR.Seeker` helpers (`IrSeekerPropagationPatch.ComputeCalibratedAirSeekerRangeUnity` and `IrSunAndDircmPatch.TryGetActiveSunChaseDirection`) directly in C# inside `SPEAR.Game.dll` |
| `Patches/LifecycleAndUiPatch.cs` | Drops `SunSeekerSpoofPatch.RemoveMissile` calls (cleanup moves into `SeekerLifecycleAndUiPatch.cs`) |
| `UI/DynamicIrOverlay.cs` (`Ctrl+Shift+F11`, WindowId `8943`) | Strictly target thermal telemetry, IRST/FLIR diagnostics, and IR thermal/IRST toggles. Removes moved seeker toggles (`EnableSeekerSynergy`, `EnableDynamicFlares`, `EnableUncagedIrSeeker`, `EnableSunSpoofing`) and seeker telemetry blocks |
| `DynamicIrConfig.cs` | Keeps thermal, vessel/helo, environment, IRST, numeric-fix, and overlay toggles. Removes obsolete missile-seeker toggles once `SPEAR.Seeker` owns them (exception: keep `EnableSeekerSynergy` internal compatibility note only for legacy standalone `DynamicIR` yield check) |

### 2.2 Moves to / New in `src/SPEAR.Seeker/` + `src/SPEAR.Core/`
**New in `SPEAR.Core` (zero Unity/SeaPower dependencies, `.NET Standard 2.1`):**
- `IrSeekerProfile.cs` — Enums & structs: `IrSeekerGeneration`, `IrSeekerRole` (`AirToAir`, `DualAirSurface`, `AntiShipIir`, `LandIirTerminal`, `DualPassiveRfIir`, `ExcludedNonThermal`), `IrFlareCcmTier`, `IrDecoyKind` (`None`, `AirMtvFlare`, `AirSpectralFlare`, `ShipIrDecoy`, `ShipMultiSpectralDecoy`, `RfOnlyDecoy`, `InvalidDircmHack`), `IrSeekerProfile`, `IrCountermeasureProfile`, `DircmSuiteProfile`, `IrFlareCompetitionResult`.
- `IrSeekerClassifier.cs` — Loads embedded `03_IR_IIR_Seekers.csv`, applies explicit non-thermal exclusion rules (Section 5.2), dual-mode flags, generation mapping, slew/gimbal/IFOV/CCM defaults, and missing `AntiCountermeasuresBonus` baseline normalization.
- `IrDecoyCatalog.cs` — Loads/maps `07_Countermeasures.csv` into `IrCountermeasureProfile` (spectral MWIR/LWIR weights, rise time, burn curve, peak power, sink/drift offsets, `chaff_dircm` & `Nulka` zero-IR guarantees) plus external overrides.
- `IrSeekerPhysicsMath.cs` — Pure, allocation-free math for:
  - Flare/decoy burn curve (ignition rise → peak sustain → exponential tail decay)
  - Weighted MWIR/LWIR target-vs-decoy signal ratio & two-color discrimination
  - IFOV spatial centroid vs separated-target capture & generation CCM gates
  - Active laser DIRCM turret coverage / threat-channel arbitration / break-lock dwell
  - Legacy reticle IRCM effectiveness (Gen 1/2 only)
  - ASuW/Land thermal contrast vs sea state / rain / fog / cloud extinction
  - Relocated pure math (`ComputeIrSeekerRangeNM`, `ApplyIrSeekerWeatherNM`, `ComputeSunSpoofBuildRate`) with single-source-of-truth parity.

**New / Extended in `src/SPEAR.Seeker/`:**
- `Patches/IrSeekerPropagationPatch.cs` — Replaces moved `ThermalScalingPatch` missile hooks (`ObjectBase.GetWeaponSeekerLimit`, `ObjectBase.UnboundedSensorRange`, `IRSeeker.isInRange` + ASuW/Land IIR thermal contrast/weather).
- `Patches/IrUncagedLaunchPatch.cs` — Moved from `UncagedIrSeekerPatch.cs` (`ObjectBase.ApplyLocalAirVisibilityLimit`, `ObjectBase.GetMaxRangeForFCR`, `WeaponSystemHardpoint.OnUpdate` diagnostics).
- `Patches/IrSunAndDircmPatch.cs` — Moved `SunSeekerSpoofPatch.cs` + new active laser DIRCM & legacy reticle IRCM break-lock evaluation (`Missile.CalculateInterceptAimPoint`, `IRSeeker.searchForTarget`).
- `Patches/PhysicalIrFlarePatch.cs` — Zero-dice `IRSeeker` countermeasure competition inside `IRSeeker.searchForTarget`, sharing `CheckCountermeasureLock` dispatch in `PhysicalChaffPatch.cs` (zero duplicate Harmony attributes!).
- `State/ChaffCloudManager.cs` *(extended)* — Adds `IrAmmoId`, `IrFlareKind`, `IrBurnAgeSec`, `LastEffectiveIrMwir`, `LastEffectiveIrLwir` on `ChaffCloudEntry` so RF and IR share **one** physical world-space cloud registry.
- `State/IrDircmManager.cs` — Zero-GC per-target DIRCM turret tracker (simultaneous engagement channel slots, gimbal slew/sector checks, active-threat assignment, scene-unload & destroy cleanup).
- `State/SeekerStateManager.cs` *(extended)* — Adds `IsIrSeekerMissile(Missile)`, `IrClassifier`, `IrDecoys`, `IrTelemetry` (flare captures, centroid pulls, DIRCM breaks, sun spoofs, ASuW decoy pulls, excluded non-thermal count, normalized `AntiCountermeasuresBonus` count).
- `Patches/SeekerKinematicsPatch.cs` *(extended)* — Extends gimbal slew-rate limiting, `CalcEstimatedTargetPosition` blind 3D INS coast (for LOAL/INS IR missiles) / ballistic coast (for unguided LOBL Sidewinders/MANPADS), and `SeekerTargetLongLost` clean cleanup to `IRSeeker` missiles (replacing vanilla's `2.0 s` magic echo memory).
- `Patches/SeekerLifecycleAndUiPatch.cs` *(extended)* — Removes sun/DIRCM/IR seeker state on `OnDestroy`/`destroyObject`; adds IR/IIR tags to `SeekerStatusViewModel.RefreshHeader`.
- `UI/SeekerDebugOverlay.cs` (`Ctrl+Shift+F7`, WindowId `8946`) — Unified RF + IR/IIR seeker diagnostics (generation, active band, flare/decoy captures, centroid pulls, DIRCM jams & channel load, sun-spoof progress, ASuW weather/contrast, excluded non-thermal indicator).
- `Data/SeekerExternalProfileLoader.cs` — Embeds `03_IR_IIR_Seekers.csv` (`SPEAR.Seeker.Data.03_IR_IIR_Seekers.csv` in `SPEAR.Game.csproj`); extends `seeker_profiles.ini` parsing for IR/IIR/DIRCM/flare keys.

### 2.3 Exact Harmony Patch Ownership Audit (Zero Collisions)
| Target Method | Current Owner | Phase 5 Owner | Action |
| --- | --- | --- | --- |
| `SensorUtils.CalculateIRScalingFactor` | `SPEAR.IR` | `SPEAR.IR` | **Keep** (target thermal contract) |
| `IRSignatureValues.getIRSignatureValue` | `SPEAR.IR` | `SPEAR.IR` | **Keep** |
| `SensorSystemVisual.*` (IRST/FLIR) | `SPEAR.IR` | `SPEAR.IR` | **Keep** |
| `ObjectBase.GetWeaponSeekerLimit` | `SPEAR.IR` | `SPEAR.Seeker` | **Move** |
| `ObjectBase.UnboundedSensorRange` | `SPEAR.IR` | `SPEAR.Seeker` | **Move** |
| `IRSeeker.isInRange` | `SPEAR.IR` | `SPEAR.Seeker` | **Move** + extend ASuW/Land |
| `ObjectBase.ApplyLocalAirVisibilityLimit` | `SPEAR.IR` | `SPEAR.Seeker` | **Move** |
| `ObjectBase.GetMaxRangeForFCR` | `SPEAR.IR` | `SPEAR.Seeker` | **Move** |
| `WeaponSystemHardpoint.OnUpdate` | `SPEAR.IR` | `SPEAR.Seeker` | **Move** |
| `SeekerBase.CheckCountermeasureLock(ObjectBase)` | `SPEAR.IR` (`DynamicFlarePatch`) + `SPEAR.Seeker` (`RfChaff...`) | `SPEAR.Seeker` **only** | **Merge** into single unified RF+IR gate |
| `SeekerBase.CheckCountermeasureLock()` | `SPEAR.Seeker` | `SPEAR.Seeker` **only** | **Extend** to preserve IR physical lock across gimbal FOV without clearing `CurrentIntendedTargetObject` |
| `IRSeeker.searchForTarget` | `SPEAR.IR` (`SunSeekerSpoofPatch`) | `SPEAR.Seeker` **only** | **Move** + unify slew, sun, DIRCM, flare solver, coast |
| `Missile.CalculateInterceptAimPoint` | `SPEAR.IR` (`SunSeekerSpoofPatch`) | `SPEAR.Seeker` **only** | **Move** + DIRCM erratic/sun steer |
| `Missile.SetMissileCourse` | `SPEAR.Seeker` (RF) | `SPEAR.Seeker` (RF + IR) | **Extend** gimbal limit |
| `Missile.CalcEstimatedTargetPosition` | `SPEAR.Seeker` (RF) | `SPEAR.Seeker` (RF + IR) | **Extend** blind 3D INS / ballistic coast |
| `WeaponBase.SeekerTargetLongLost` | `SPEAR.Seeker` (RF) | `SPEAR.Seeker` (RF + IR) | **Extend** |
| `SeekerStatusViewModel.RefreshHeader` | `SPEAR.Seeker` (RF) | `SPEAR.Seeker` (RF + IR) | **Extend** badges |
| `ExtendedGuidance.Runtime.CaptureIR` | `SPEAR.IR` (`EgIrSeekerBridge`) | `SPEAR.IR` (`EgIrSeekerBridge`) | **Untouched** reflection logic; calls moved helpers directly |

**Standalone yield invariant:** If standalone `com.dynamicir.seapower` is enabled, `SPEAR.Seeker` must skip installing its IR seeker hooks (`IrSeekerPropagationPatch`, `IrUncagedLaunchPatch`, `IrSunAndDircmPatch`, `PhysicalIrFlarePatch`, and the IR branch of `CheckCountermeasureLock`/`SeekerKinematicsPatch`) so it never double-patches `DynamicIR`.

---

## 3. Zero-Dice Physical Flare & Shipboard IR Decoy Model

### 3.1 Seeker Generation Taxonomy & Physical Gates (`[Gameplay Estimate]` where declassified values unavailable)

Public references confirm the structural progression across generations (reticle spinning AM/FM → cooled two-color/rosette MWIR → focal-plane / scanning-array Imaging IR). Specific threshold numbers below are calibrated `[Gameplay Estimate]` parameters anchored to published capabilities (`AIM-9B/E` vs `AIM-9M` vs `R-73` vs `AIM-9X` / `IRIS-T` / `NSM`):

| Generation | Examples | Primary Band | MWIR / LWIR Weight | Slew Rate (°/s) | Default Gimbal Half (°) | Track IFOV Half (°) | Two-Color Ratio Reject | Rise-Time / Kinematic Reject | Sun Cone (°) | Missing `AntiCM` Baseline |
| --- | --- | --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `RearAspectUncooled` (Gen 1) | `AIM-9B`, `PL-2`, `R-3S`, `Firestreak`, `9M32M` | SWIR/MWIR | `0.95 / 0.05` | `12` | `25` | `2.5` | `0.00` | `0.00` | `20` | `0.00` |
| `RearAspectCooled` (Gen 2) | `AIM-9D/G/H/E/J/P`, `R-13M`, `R-550`, `MIM-72A` | Cooled MWIR | `0.85 / 0.15` | `20` | `40` | `2.0` | `0.10` | `0.08` | `14` | `0.05` |
| `AllAspectCooledMwir` (Gen 3) | `AIM-9L/M`, `R-73`, `R-27T/ET`, `PL-8`, `Mistral`, `AIM-92` | Cooled MWIR + two-color | `0.72 / 0.28` | `38` | `45` *(60 R-73/R-74)* | `1.5` | `0.55` | `0.45` | `7` *(2–4 AIM-9M)* | `0.25` |
| `DualBandIir` (Gen 4/5) | `AIM-9X`, `IRIS-T`, `ASRAAM`, `PL-10`, `MICA-IR`, `Python-5`, `HQ-10` | Dual-color MWIR / LWIR FPA | `0.55 / 0.45` | `65` | `90` | `0.75` | `0.88` | `0.85` | `0` (immune) | `0.70` |
| `ThermalContrastAsuw` | `Penguin Mk2/3`, `P-15MT`, `SS-N-14B` (anti-ship mode) | MWIR/LWIR contrast | `0.45 / 0.55` | `25` | `22` | `2.0` | `0.25` | `0.20` | `0` | `0.20` |
| `ImagingIirAsuwLand` | `AGM-65D/F/G`, `NSM`, `JSM`, `LRASM`, `JASSM`, `SCALP-EG`, `KEPD-350`, `YJ-83KH`, `KD-63C/88`, `JSOW-C`, `Kh-38MT` | LWIR/MWIR Imaging FPA | `0.30 / 0.70` | `45` | `45` *(per CSV)* | `1.0` | `0.90` | `0.88` | `0` (immune) | `0.75` |

*Cited public hardware bounds:* `AIM-9M` gimbal `±30°–40°` / FOV `~1.5°–3°`; `R-73` gimbal `±40°–60°` (`±75°` R-74M) / search `4.5°`, track `0.75°`; `AIM-9X` gimbal `±90°+` FPA MWIR; `IRIS-T` gimbal `±90°` `128×128` dual-color MWIR. Exact per-row `SeekerGimbalFOV` from `03_IR_IIR_Seekers.csv` takes priority when explicitly present (`HasExplicitGimbalFov=True`), clamped sensibly to avoid Workshop typos (`> 110°` half-angle such as `dts_aim-9x`'s `300°` full-FOV → clamp to `90°` half-angle!).

### 3.2 Era-Authentic `ChaffCloud` Decoy Taxonomy (`07_Countermeasures.csv` → `IrDecoyCatalog`)
Because vanilla Sea Power bundles flares inside `ChaffCloud` (`ObjectType.Chaff`), every countermeasure maps cleanly:

| `IrDecoyKind` | Matched Entries | Peak MWIR / LWIR Ratio | Rise Time (s) | Sustain (s) | Decay (s) | Peak Intensity `[Gameplay Est.]` | Motion Notes |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| `AirMtvFlare` | `all_air_chaff_standard`, `wp_aircraft_chaff` | `0.92 / 0.08` (hot spiky MTV) | `0.15` | `2.2` | `2.0` | `1.8` (`standard`), `2.6` (`heavy` base) | High drag (`2.2/s`), sinks `~3.5 m/s` (heavier than chaff) |
| `AirSpectralFlare` | `all_air_chaff_heavy`, `fr_aircraft_chaff` | `0.62 / 0.38` (jet-tail spectral match) | `0.35` | `3.2` | `2.5` | `2.2` | Moderate drag, mimics turbine spectral color ratio |
| `ShipIrDecoy` | `all_ship_chaff_early`, `all_ship_chaff`, `usn_rr144_chaff` *(bundled SRBOC/SeaGnat launcher proxy)*, `it_sclarh`, `usn_mk182_chaff` | `0.78 / 0.22` | `0.60` | `18.0` | `12.0` | `2.8`–`3.6` | Offset bloom (`~80 m`), slow sink (`0.45 m/s`), wind drift |
| `ShipMultiSpectralDecoy` | `all_ship_chaff_late`, `usn_mk214_chaff`, `usn_mk216_chaff`, `ger_MASS_omnitrap`, `ger_3DDS`, `fr_ngds_sealem_chaff`, `fr_sylena_chaff`, `plan_726*`, `cv16/17_726_chaff`, `071_726_4_chaff`, `rfn_pk10_chaff` | `0.48 / 0.52` (broadband MWIR+LWIR ship mask) | `0.45` | `28.0` | `16.0` | `4.0`–`5.5` | Offset bloom (`~100 m`), broadband matches vessel hull/stack LWIR |
| `RfOnlyDecoy` | `usn_mk234_nulka`, `usn_mk234_nulka_adap` | **`0.00 / 0.00`** | — | — | — | **`0.0`** | **Zero IR signature** (strict realism: Nulka is active RF only) |
| `InvalidDircmHack` | `chaff_dircm` | **`0.00 / 0.00`** | — | — | — | **`0.0`** | Neutralized (`SpoofChance=20` never causes instant spoof); real DIRCM uses `DircmEquipmentCatalog` |

> **Transparency note:** Real-world `RR-144` is an RF chaff cartridge, but in vanilla Sea Power `usn_rr144_chaff` is the sole shipboard countermeasure assigned to vanilla USN vessels (`Perry`, `Spruance`, `Ticonderoga`, etc.). Treating shipboard `ChaffCloud` salvos as bundled SRBOC/SeaGnat dispenser rounds (RF chaff + IR decoy) preserves authentic ship defense against `Penguin`, `AGM-65F`, and `NSM`, while pure RF decoys (`Nulka`) remain strictly RF-only.

### 3.3 Zero-Dice Competition Equations (`SPEAR.Core.IrSeekerPhysicsMath`)
At each `IRSeeker.searchForTarget()` update while locked on target `T` (or acquiring in FOV):

1. **Burn Envelope $b(t) \in [0,1]$:**
   - $t < t_{\text{rise}}$: $b(t) = t / t_{\text{rise}}$ (rapid ignition spike triggers rise-time CCM!)
   - $t_{\text{rise}} \le t \le t_{\text{rise}} + t_{\text{sustain}}$: $b(t) = 1.0$
   - $t > t_{\text{rise}} + t_{\text{sustain}}$: $b(t) = \exp\!\left(-2.5 \cdot \frac{t - t_{\text{rise}} - t_{\text{sustain}}}{t_{\text{decay}}}\right)$
2. **Band-Weighted Apparent Power (inverse-square cancelled when target & decoy are near-colocated, exact slant range otherwise):**
   - Target power: $P_T = \left(w_M \cdot I_{T,\text{MWIR}} + w_L \cdot I_{T,\text{LWIR}}\right) / \max(r_T^2, r_{\min}^2)$
   - Decoy raw power: $P_{D,\text{raw}} = \left(w_M \cdot I_{D,\text{MWIR}} + w_L \cdot I_{D,\text{LWIR}}\right) \cdot b(t) / \max(r_D^2, r_{\min}^2)$
3. **Spectral Color-Ratio & Rise-Time / Kinematic CCM Factors:**
   - Color mismatch: $\Delta c = \left|\frac{I_{D,\text{MWIR}}}{I_{D,\text{MWIR}} + I_{D,\text{LWIR}}} - \frac{I_{T,\text{MWIR}}}{I_{T,\text{MWIR}} + I_{T,\text{LWIR}}}\right| \in [0,1]$
   - Spectral attenuation: $k_{\text{color}} = 1 - \text{Clamp01}\!\left(\text{TwoColorReject} \cdot \Delta c \cdot 1.6\right)$
   - Rise-time gate (fires when flare jumps rapidly while target is steady): $k_{\text{rise}} = (t < t_{\text{rise}} + 0.5) ? (1 - 0.80 \cdot \text{RiseTimeReject}) : 1.0$
   - Kinematic separation gate (for Gen 3+ once decoy decelerates off target track): let $\Delta v = |\vec{v}_D - \vec{v}_T|$ (m/s); if $\Delta v > 40$ m/s, $k_{\text{kin}} = 1 - \text{Clamp01}\!\left(\text{KinematicReject} \cdot \frac{\Delta v - 40}{180}\right)$
   - **Afterburner / Stealth Synergy (from `TargetThermalEngine`, zero dice!):** If target is in dry/idle/stealth (`AbPlume < 0.25`), $P_T$ naturally drops so flares dominate physically without any magic bonus; if target is in full afterburner, $P_T$ naturally rises so flares struggle unless the pilot **throttles back + breaks** (authentic BFM doctrine!).
   - Effective decoy power: $P_{D,\text{eff}} = P_{D,\text{raw}} \cdot k_{\text{color}} \cdot k_{\text{rise}} \cdot k_{\text{kin}} \cdot \text{Clamp}(1.25 - 0.90 \cdot \text{AntiCmNorm},\, 0.08,\, 1.25)$
   - **Anti-Immunity Normalization:** When `HasExplicitAntiCmBonus=False`, `AntiCmNorm` uses the generation baseline above (never vanilla's `1.0`!). Explicit values are clamped to `<= 0.95` (preserving `DM._chaffOverride == 1/2` for QA).
4. **Centroid Pull vs. Hard Capture vs. Reacquisition (continuous, no dice!):**
   - **Inside same IFOV** (`ang(T, D) <= TrackIfovHalfDeg`):
     - Tracked aimpoint pulls smoothly to the power-weighted centroid: $w = \frac{\sum P_{D,\text{eff}}}{P_T + \sum P_{D,\text{eff}}}$ (`[CENTROID]` badge when $0.20 \le w < 0.70$).
     - If $w \ge 0.70$ and flare power remains dominant, seeker transitions to decoy lock (`_lockedOnCountermeasure = cloud`, `missile._wasSpoofed = true`, `[FLARE]` / `[IR DECOY]` badge).
   - **Separated outside IFOV** (`ang(T, D) > TrackIfovHalfDeg`):
     - Already-locked flare continues seducing until its burn falls below seeker sensitivity threshold OR it leaves the gimbal cone!
     - On flare burnout/exit: **do NOT wipe `CurrentIntendedTargetObject` for LOAL/INS missiles** (fixes `SeekerBase.cs:629`!); transition cleanly into **blind coast** (Section 6) so an early flare lets modern seekers reacquire while a properly timed flare pulls the missile past gimbal limits.
     - Uncaged LOBL missiles without INS lose lock into straight-line/ballistic coast and only reacquire if the target physically re-enters the slewed seeker FOV before timeout.

---

## 4. Active Laser DIRCM & Legacy Reticle IRCM Physics

### 4.1 Closed-Loop Laser DIRCM (`DircmEquipmentCatalog` → `State/IrDircmManager.cs`)
| Suite | Mapped Units (`DircmEquipmentCatalog`) | Max Effective Range (m) `[Gameplay Est.]` | Azimuth Coverage | Elevation Coverage | Simultaneous Threats / Platform | Effective vs Gen |
| --- | --- | ---: | --- | --- | ---: | --- |
| `AN/AAQ-24 LAIRCM` | `usn_p-8a`, `usn_p_8a`, `usmc_mv-22b`, `usmc_kc-130j` | `6,500` | `360°` (multi-turret) | `-75°` to `+75°` | `2` | Gen 1–4/5 (reduced dwell speed vs dual-color FPA) |
| `AN/AAQ-45 DAIRCM` | `usmc_ah-1z`, `usmc_uh-1y`, `usn_mh-60s` | `5,500` | `360°` | `-70°` to `+60°` | `2` | Gen 1–4/5 |
| `CIRCM` | `usa_ah-64e` | `5,500` | `360°` (dual QCL head) | `-75°` to `+65°` | `2` | Gen 1–4/5 (fastest QCL defeat) |
| `101KS-O` | `wp_su-57` | `7,000` | `360°` (dorsal + ventral turrets) | `-75°` to `+75°` | `2` | Gen 1–4/5 |

*Physical mechanics (zero magic immunity):*
- Requires line-of-sight (clear of cloud overcast barrier across path; heavy rain/fog reduces effective laser range via Beer-Lambert attenuation factor).
- Requires missile distance $\le R_{\max}$, angle within turret elevation/azimuth blind-cone checks (upper/lower zenith cones outside turret elevation!), and an available threat engagement channel (sorted nearest incoming IR missile first — **3rd+ simultaneous missile saturates the suite**!).
- Jam dwell accumulates deterministically (`~0.6 s` Gen 1/2, `~1.0 s` Gen 3, `~1.6 s` Gen 4/5 FPA `[Gameplay Estimate]`). On completion, seeker enters `[DIRCM]` **break-lock + forced angular drift/coast** for `2.5–4.0 s` (and resets after target maneuvers out of FOV or exceeds coast timeout). **Cannot** defeat an already-detonated proximity fuze inside minimum laser tracking range (`< 350 m`).
- Note: **ASuW/Land imaging cruise missiles (`NSM`, `LRASM`, `JASSM`, `SCALP-EG`)** are excluded from aircraft DIRCM logic (aircraft suites only engage incoming AAW threats targeting their own airframe).

### 4.2 Legacy Omnidirectional Reticle IRCM (ALQ-144/147/157-class, via external profile or opt-in unit flag)
- Effective **only** against `RearAspectUncooled` (Gen 1) and `RearAspectCooled` (Gen 2) spinning-reticle seekers (adds continuous reticle modulation angle jitter / break-lock inside `3,500 m`).
- Minimal effect against Gen 3 rosette/two-color (`AllAspectCooledMwir`) and **zero** effect against Gen 4/5 focal-plane `DualBandIir`!

### 4.3 `chaff_dircm` Neutralization
- `chaff_dircm` (`07_Countermeasures.csv` line 8, `SpoofChance=20`, `RcsRaw=0`, `IrSignatureRaw=VeryLarge`) is classified as `IrDecoyKind.InvalidDircmHack`: returns `0` RF RCS (existing Phase 3 invariant) **and `0` IR flare intensity** (new Phase 5 invariant), without breaking its `ChaffCloud` Unity lifecycle.

---

## 5. ASuW / Land IIR Seekers & Verified Non-Thermal Exclusions

### 5.1 True ASuW / Land Thermal-Contrast & IIR Physics
- Uses `TargetThermalEngine.EvaluateTarget()` directly for surface vessels (propulsion plant MWIR/LWIR factor, speed, steam/gas-turbine/diesel/nuclear plant class, **active compartment fires** via `ComputeShipFireUnits()`!) and land installations.
- **Sea-State & Weather Extinction:**
  - Applies `IrCloudRelation`, rain, snow, and fog extinction via `IrSeekerPhysicsMath.ApplyIrSeekerWeatherNM` (using `TargetThermalEngine.SampleIrSeekerWeather`). Heavy fog/overcast overcast-across sharply degrades optical IIR acquisition range (`[WX EXT]` badge in `Ctrl+Shift+F7`).
  - Sea State `>= 4` adds warm/cool sea-clutter background noise for `ThermalContrastAsuw` (`Penguin Mk2/3`, `P-15MT`, `SS-N-14B` anti-ship mode), shrinking effective thermal contrast vs cold/nuclear/stealth ships (`VesselNuclear`, `VesselStealthIr`).
  - Modern `ImagingIirAsuwLand` (`NSM`, `JSM`, `LRASM`, `AGM-65D/F/G`, `YJ-83KH`, `KD-63C/88`) uses spatial template contrast so it resists single hot flares and sea clutter far better, while remaining physically limited by **thick fog, heavy rain, and overcast cloud deck** along the seeker LOS.
- **Dual-Mode `PassiveRF + IIR` (`DualPassiveRfIir`):**
  - Point-defense SAMs (`usn_rim-116*`, `usn_rim_116*`, `plan_hq-10*`, `plan_hq10`): acquire active-radar sea-skimmers via passive RF ESM at full seeker range (preserving existing `SPEAR.IR` rule).
  - Anti-ship `AGM-158C LRASM` (`b-2_lrasm_ER`, `dts_agm-158c-3`, `f16_agm-158c-3`, `fork_agm-158c-1`, `usn_agm-158c-3`): emitting radar warships remain acquirable through heavy fog/cloud via passive ESM cueing; radar-silent EMCON ships require clean optical IIR weather visibility!
- **Realism Check — `wp_ss-n-14b` (`URK-5` / `85RU` *Rastrub-B*):** Confirmed against public sources that the dual-role `85RU` variant carries a **real thermal/IR homing head** in its under-slung gondola for anti-ship mode (while ejecting an ASW torpedo via radio command in ASW mode). Therefore `wp_ss-n-14b` is **kept** as `ThermalContrastAsuw` when attacking `Vessel` targets (and untouched in ASW mode).

### 5.2 Complete Mis-Tagged Non-Thermal Exclusion List (`IrSeekerRole.ExcludedNonThermal`)
These entries are tagged `IRHoming` in vanilla or Workshop `.ini`s but are **not** atmospheric flare-spoofable IR seekers in real life. They keep vanilla/external behavior untouched (no flare spoofing, no sun lock, no fog extinction):

| Category | Verified FileNames in `03_IR_IIR_Seekers.csv` | Real-World Guidance |
| --- | --- | --- |
| **ASW Torpedo-Carrying Boosters** | `jmsdf_type07_vlasroc`, `usn_rum-139a`, `usn_rum-139c`, `usn_rum_139a`, `usn_rum_139c` | Inertial / ballistic booster (`SeekerPassiveRange=0`) |
| **Exo/High-Endo ABM & Hypersonic/Ballistic** | `usn_rim-161b`, `usn_rim-161c`, `usn_rim-161d` (SM-3 vacuum KKV), `pla_hq-19`, `rok_L-sam`, `usa_prsm`, `usn_cps`, `all_tungsten_rod` | Vacuum KKV / ballistic / hypersonic glide (not atmospheric flare/cloud regime) |
| **GPS / INS Bombs & Decoys** | `dts_agm-154a` (JSOW-A), `dts_b-61`, `dts_gbu-31`, `dts_gbu-32`, `f16_gbu-31`, `f16_gbu-32`, `us_gbu-31v3`, `usn_gbu-31_qcsk`, `usn_gbu-31v4`, `usn_gbu-32v2`, `usn_gbu-38_qcsk`, `dts_gbu-39`, `f16_gbu-39`, `dts_gbu-75`, `Shahed_136_black`, `usn_adm-160b` (MALD) | GPS/INS / nuclear / decoy |
| **Tri-Mode MMW+IIR+SALH Bomb** | `dts_gbu-53`, `f16_gbu-53` (StormBreaker) | Primary MMW radar + laser + IIR; excluded from flare-only IR spoofing |
| **INS/TERCOM/DSMAC Land-Attack Cruise** | `KH-101`, `plan_cj_10a`, `usn_rgm-109e5`, `usn_rgm-109e5b`, `usn_rgm_109e`, `usn_rgm_109e5`, `usn_rgm_109e_tactical`, `usn_ugm_109c3`, `usn_ugm_109e_tactical`, `wp_ss_n_30a` | INS/GPS/TERCOM/DSMAC (not flare-spoofable IR) |
| **Workshop ARH Missiles Mis-Tagged as IR** | `swe_rbs15_mk4` (J-band ARH *Gungnir*), `plan_yj-83a`, `plan_yj83a` (ARH *YJ-83A*) | Real-world active radar seekers mis-tagged in Workshop `.ini` |
| **Live-Observed Additional Workshop Exclusions** *(outside `03_IR_IIR_Seekers.csv` snapshot)* | `usn_gbu-53`, `jmsdf_ffm_type07_asroc_proxy`, `usn_adm-160n`, `usaf_x-68a`, `usaf_x-68a_terminal` | Tri-mode bomb, ASW rocket proxy, MALD decoy, and drone munition added to `IrSeekerClassifier.ExcludedNonThermalIds` |

*(Confirmed **real** IIR kept active: `usaf_gbu-15`, `usn_agm-154c*`/`f16_agm-154c`/`raaf_agm-154c*`/`b-2_jsow`, `fr_sbu-54`, `idaf_spice-1000/2000`, `ger_cal_127mm_vulcano_glr_ir`, `plaaf_kd-63c/88a`, `plan_yj-83kh`/`plan_yj83kh`, `ru_kh-38mt`, `knm_penguin_mk2/3`, `wp_ss-n-2c`, `wp_ss-n-14b`, `knm_nsm_1a`, `usn_rgm_184a`, `usn_jsm*`, `spa_jsm-sl`, `*_agm-65d/f/g*`, `*_jassm`/`agm-158a/b-2`, `*_scalp-eg`, `*_kepd_350`, `uae_black_shaheen`, `tuaf_som-j`, `fr_akeron`, `pla_hj-10a`.)*

---

## 6. Seeker Kinematics, Blind Coast & Diagnostics

1. **Slew-Rate & Gimbal Clamping:**
   - Reuses `SeekerKinematicsMath.StepLookDirection` inside `IRSeeker.searchForTarget()` with generation slew rates (`12–65 °/s`) and explicit CSV `SeekerGimbalFOV` (clamped `<= 90°` half-angle).
   - High-off-boresight Gen 4/5 missiles (`AIM-9X`, `IRIS-T`, `PL-10`, `Python-5`, `MICA-IR`) retain uncaged full-hemisphere lock-on; early rear-aspect missiles (`AIM-9B`, `R-3S`) cannot snap sideways onto crossing targets.
2. **Eliminating Vanilla's `2.0 s` Magic Echo Memory:**
   - Intercepts `IRSeeker.searchForTarget()` so losing target lock (flare burnout, sun capture, DIRCM break, cloud deck, or gimbal limit) **immediately** clears `_strongestSensorEcho` instead of freezing vanilla's `2.0 s` magic echo.
   - **LOAL / INS-equipped IR missiles** (`MICA-IR`, `IRIS-T SLM/SLX`, `NSM`, `LRASM`, `JASSM`, `SCALP-EG`, `AGM-65`, `R-27ET` with `TargetMemory=True` or `MidCourseCorrection != None`): enter **blind 3D INS coast** using `SeekerKinematicsPatch`'s existing `CalcEstimatedTargetPosition` drift integrator (`[COAST]`, reacquire window up to `10 s` if target returns inside FOV).
   - **Unguided LOBL missiles** (`AIM-9`, `R-73`, `R-60`, `MANPADS`): enter **straight-line/ballistic coast** (no magical INS target prediction!) and only reacquire if the target physically re-enters the slewed FOV within `~3.0 s` before `SeekerTargetLongLost`.
3. **External Profile Schema (`seeker_profiles.ini`):**
   - `[Seeker:<ammo_id>]` adds optional IR keys: `IrGeneration`, `IrRole`, `IrSlewRateDegPerSec`, `IrGimbalHalfDeg`, `IrTrackIfovHalfDeg`, `IrTwoColorReject`, `IrRiseTimeReject`, `IrKinematicReject`, `IrSunConeDeg`, `IrDircmResist`, `IrFlareResist`.
   - `[Countermeasure:<ammo_id>]` adds optional IR decoy keys: `IrDecoyKind`, `IrPeakIntensity`, `IrMwirShare`, `IrRiseSec`, `IrSustainSec`, `IrDecaySec`.
4. **UI & Diagnostics:**
   - **`SeekerStatusViewModel.RefreshHeader` priority badges (RF + IR):** `[DIRCM]`, `[SUN LOCK]`, `[FLARE]`, `[IR DECOY]`, `[CENTROID]`, `[WX EXT]`, `[GIMBAL LIMIT]`, `[COASTING]`, `[REACQ]`, `[EXCLUDED]` (quiet/omitted for excluded GPS/INS bombs if desired — show only in `Ctrl+Shift+F7`).
   - **`Ctrl+Shift+F7` (`SeekerDebugOverlay`):** Unified live RF + IR table adding `Band`, `Gen/Role`, `Flare/Decoy`, `DIRCM`, `Sun°`, `Contrast/Wx`, plus summary counters (`IR Tracked`, `Flare Captures`, `Centroid Pulls`, `DIRCM Breaks`, `Sun Spoofs`, `AntiCM Normalized`, `Non-Thermal Excluded`).
   - **`Ctrl+Shift+F11` (`DynamicIrOverlay`):** Strictly target thermal signatures, ship fires, ambient sun/weather, and IRST/FLIR diagnostics — zero duplicate seeker controls.

---

## 7. Implementation Pitfalls & Mandatory Invariants Checklist

| ID | Pitfall / Invariant | Verification Requirement |
| --- | --- | --- |
| `IR-01` | **No duplicate `CheckCountermeasureLock` patches** | Only `SPEAR.Seeker` patches both overloads; `DynamicFlarePatch` is completely removed from `SPEAR.IR`. |
| `IR-02` | **Standalone `DynamicIR` yield safety** | When standalone `com.dynamicir.seapower` is active, all `SPEAR.Seeker` IR seeker hooks yield cleanly without double-patching. |
| `IR-03` | **Legacy `EgIrSeekerBridge` stays intact** | Reflection logic untouched; calls moved helpers directly in C# inside `SPEAR.Game.dll`. Zero new EG compatibility added. |
| `IR-04` | **`Nulka` & `chaff_dircm` zero-IR guarantee** | `usn_mk234_nulka*` and `chaff_dircm` always return `0.0` MWIR and `0.0` LWIR intensity in `IrDecoyCatalog` and unit tests. |
| `IR-05` | **Workshop `300°` GimbalFOV typo clamp** | Explicit `SeekerGimbalFOV` divided by `2` for half-angle and clamped to `[5°, 90°]` (fixes `dts_aim-9x` `300°` full FOV). |
| `IR-06` | **`AntiCountermeasuresBonus = 1.0` default trap** | All `42` entries with `HasExplicitAntiCmBonus=False` normalize to generation baselines, never `1.0`. Explicit values clamp `<= 0.95`. |
| `IR-07` | **Complete `CurrentIntendedTargetObject` clearing bug** | `SeekerBase.cs:629` must NOT wipe `CurrentIntendedTargetObject` on flare burnout for LOAL/INS IR missiles. |
| `IR-08` | **No magic `2.0 s` echo memory** | Clear `_strongestSensorEcho` immediately on break-lock; route to INS coast (LOAL/INS) or ballistic coast (LOBL). |
| `IR-09` | **Mis-tagged non-thermal exclusion** | GPS/INS bombs, ASW rocket boosters, ABM KKVs, MALD, Tomahawk/Kalibr/Kh-101, `RBS-15 Mk4`, and `YJ-83A` never get flare/sun/fog spoofed. `wp_ss-n-14b` *stays* real ASuW IR. |
| `IR-10` | **Zero-GC hot paths & relocation safety** | All IR flare/DIRCM loops reuse `ChaffCloudManager._activeList` and pooled dictionaries; no LINQ, closures, or per-frame allocations. `ClearAll()` runs on scene unload. |
| `IR-11` | **DIRCM saturation & minimum-range physics** | Max 2 simultaneous threats per turret suite (3rd+ threat passes unjammed); no break-lock inside `350 m` or outside turret elevation/clear-LOS envelope. |
| `IR-12` | **No `DynamicIrOverlay` dangling refs or `Phase*` identifiers** | Zero compile refs from `SPEAR.IR` to deleted classes; `.\scripts\test-offline.ps1` domain-naming check passes with zero hits. |
| `IR-13` | **Shared `ChaffCloud` burst lifecycle** | Never prematurely destroy or alter `ChaffCloud` GameObject/particles in IR code so RF chaff physics remains unaffected. |
| `IR-14` | **`DM._chaffOverride` QA contract** | `DM._chaffOverride == 1` forces spoof, `== 2` forces reject in the unified RF+IR `CheckCountermeasureLock` gate. |
| `IR-15` | **Embedded CSV parity** | `03_IR_IIR_Seekers.csv` added to `SPEAR.Game.csproj` as `SPEAR.Seeker.Data.03_IR_IIR_Seekers.csv` and verified loaded count `== 247` in log. |
| `IR-16` | **Burning floating-wreck tracking & cleanup guard (`#61`, `0.27.4.0`)** | `PhysicalIrFlarePatch` and `IrSunAndDircmPatch` use `SeekerKinematicsHelpers.IsIrTrackableTarget` (`SeekerKinematicsMath.IsIrTrackableTarget`) instead of raw `!IsDestroyed`, keeping IR/IIR anti-ship missiles homing on burning floating surface hulls while `_hasControl && !isSubmerged()`. `IrSeekerFloatingWreckContactPatch` postfixes `IRSeeker.createListOfPotentialContacts()` reusing `SeekerStateManager.FloatingWrecks` and the layer-10 terrain raycast; **pitfall:** always call `seeker.isInRange(wreck)` (`ObjectBase` overload), never `isInRange(Vector3)` (base stub always returns `false`). |

---

## 8. Planned Offline & Live QA Verification

1. **Offline Tests (`SPEAR.Core.Tests`, `SPEAR.IR.Tests`, `SPEAR.Seeker.Tests`):**
   - `IrSeekerClassifier`: verify all `247` rows of `03_IR_IIR_Seekers.csv` load cleanly, `42` missing `AntiCM` rows normalize `< 1.0`, every excluded non-thermal ID returns `ExcludedNonThermal`, `wp_ss-n-14b` stays `ThermalContrastAsuw`, `LRASM`/`RIM-116`/`HQ-10` flag `DualPassiveRfIir`, and `dts_aim-9x` gimbal clamps to `90°`.
   - `IrDecoyCatalog`: verify all `27` rows of `07_Countermeasures.csv` load, `usn_mk234_nulka*` and `chaff_dircm` return `0.0` IR, MTV vs spectral color ratios differ, and burn curve rises/sustains/decays monotonically.
   - `IrSeekerPhysicsMath`: zero-dice flare capture vs dry/AB/stealth targets across Gen 1→5; centroid pull at `0.20 <= w < 0.70` and capture at `w >= 0.70`; DIRCM 2-channel saturation + `350 m` minimum range + elevation blind cone + Gen 1/2-only legacy IRCM; ASuW sea-state/fog/cloud extinction; zero-GC allocation benchmark.
   - `SeekerExternalProfileParser`: round-trip IR & IR-decoy `[Seeker:*]` / `[Countermeasure:*]` overrides.
2. **Build & Deploy:** Run `.\scripts\build-package.ps1` (solo), verify `Patch errors: 0` and domain-naming check green, auto-deploy `SPEAR.Game.dll`.
3. **Live In-Game QA (`SPEAR-Seeker-05-IR.ini` — auto-deployed to `StreamingAssets/user/missions/`):**
   - `SK5-01`: Gen 1 (`AIM-9B`) vs Gen 3 (`AIM-9M`) vs Gen 4/5 (`AIM-9X`) against MTV flare pop (dry vs afterburner).
   - `SK5-02`: `AIM-9B` sun capture vs `AIM-9X` sun immunity (`Ctrl+Shift+F7` sun telemetry).
   - `SK5-03`: Uncaged `AIM-9M/X` EMCON launch range > pilot eyeball range; rear-aspect `AIM-9B` stays capped.
   - `SK5-04`: `AN/AAQ-24 LAIRCM` / `CIRCM` 2-missile jam break-lock vs 3-missile saturation (`[DIRCM]` badge).
   - `SK5-05`: `Penguin Mk2` / `AGM-65F` / `NSM` vs ship in clear vs heavy fog, Sea State 4, and bundled ship IR decoy vs pure-RF `Nulka` (`Nulka` yields zero IR pull!).
   - `SK5-06`: Mis-tagged `GBU-31` / `AGM-154A` unaffected by flares/fog; `chaff_dircm` produces zero instant spoof.
   - `SK5-07`: Break-lock coast check (no `2.0 s` freeze; LOAL `MICA-IR` INS-coasts/reacquires, LOBL `AIM-9` ballistic-coasts).
   - `SK5-08`: Clean UI split (`Ctrl+Shift+F7` shows IR seeker telemetry; `Ctrl+Shift+F11` shows thermal/IRST only), zero exceptions in `LogOutput.log`.
