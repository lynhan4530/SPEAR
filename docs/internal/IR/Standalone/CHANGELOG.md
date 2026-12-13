# Changelog

## [1.2.0] - 2026-12-11 — DIRCM Equipment Inspector

### Added

- Added the first DIRCM aircraft equipment roster. The F10 Dynamic IR inspector shows the assigned suite or `No catalog entry` under the selected aircraft or helicopter. Equipment assignments are matched by exact game unit ID. This milestone displays equipment only.
- Verified in Sea Power with the P-8A Poseidon, MH-60S Seahawk, and SH-60B Seahawk.

## [1.1.1] - 2026-12-06 — Fix IR Missile "Waiting for Mount" Lockout in Overcast & Broken Clouds
### Fixed
- **IR Missile `Waiting for mount` Lockout in Overcast / Broken Clouds (`ThermalScalingPatch`, `ThermalPhysicsMath`, `TargetThermalEngine`)**:
  - Root cause: `ThermalScalingPatch.ComputeCalibratedAirSeekerRangeUnity` passed `ignoreClouds: false` into vanilla `SensorUtils.ModifyVisualIdentificationRangeByEnvironmentalConditions`, which multiplies range by `0.001x` in `overcast` whenever either aircraft is inside or across the cloud deck (~`0.005 nmi` / ~10 m lock range for `AIM-9L`), keeping `Aircraft.EngageTaskBeyondShotRange` true even at point-blank range and preventing `ObjectBase.HandleEngageTasks` from assigning a hardpoint (`mount == null` → Engagement Board displays `"Waiting for mount"`).
  - Replaced the vanilla `ModifyVisualIdentificationRangeByEnvironmentalConditions` call in `ComputeCalibratedAirSeekerRangeUnity` with dedicated zero-GC missile cloud & precipitation attenuation (`TargetThermalEngine.SampleIrSeekerWeather` + `ThermalPhysicsMath.ApplyIrSeekerWeatherNM`):
    - Smooth cloud attenuation across `Scattered` (`0.82x`), `BrokenInside` (`0.62x`), `BrokenAcross` (`0.48x`), `OvercastInside` (`0.42x`), and `OvercastAcross` (`0.28x`), plus `Rain` (`0.82x`), `Snow` (`0.68x`), and `Fog` (`0.55x`) below cloud base (combined floor `0.22x`).
    - Realistic close-range IR burn-through floor (`0.80 nmi` dry / `1.15 nmi` hot afterburner or burning rocket motor, capped cleanly for dim stealth targets) so all-aspect IR missiles always retain usable close-in lock and never stall in `"Waiting for mount"`.
  - Added Section 11 cloud/weather calibration assertions in `tools/ThermalCalibrationTest/`.

## [1.1.0] - 2026-12-02 — True "Chase the Sun" IR Seeker Spoofing, Cloud-Deck Solar Physics & Helicopter FLIR Audit
### Added
- **True "Chase the Sun" IR Seeker Spoofing (`SunSeekerSpoofPatch`, `ThermalPhysicsMath.ComputeSunSpoofBuildRate`)**:
  - Early and mid-gen IR missiles (`Missile.CalculateInterceptAimPoint` `Priority.High` Prefix + `IRSeeker.searchForTarget` Postfix) physically break target lock and pitch upward toward `-DynamicSky.GetMainLightDir()` when an unobscured daytime sun enters their seeker capture cone long enough to saturate the reticle.
  - **4-Tier Seeker Susceptibility (`ThermalProfileCatalog.BuildSeekerProfile`)**:
    - Gen 1/2 Rear-Aspect (`AIM-9B/D/E/G/H/J/P-3`, `R-3S`, `PL-2/5B`, `Magic 1`, etc.): `15°` cone, `0.30s` dwell, `0.00` resistance.
    - Early Gen 3 (`AIM-9L`, `AIM-9P-4/5/S`, `R-60`, `PL-5C`, `Strela`, `SA-13`, `Chaparral`): `6°` cone, `0.50s` dwell, `0.45` resistance.
    - IRCCM Gen 3 (`AIM-9M`, `R-73`, `R-27T/ET`, `PL-8`, `Python-3`, `Magic 2`, `Stinger`, `Mistral`, `Igla`): `3°` tight solar-disc cone, `0.70s` dwell, `0.75` resistance (guarded against close-range `< 2 nm` afterburning targets unless dead-center).
    - Gen 4/5 IIR (`AIM-9X`, `IRIS-T`, `AIM-132`, `Python-4/5`, `PL-10`, `MICA-IR`, `9M100`, `RIM-116`, `HQ-10`): `0°` cone, 100% immune.
- ***ExtendedGuidance* Synthetic Sun Echo Sync (`EgIrSeekerBridge`)**:
  - Injects a zero-GC synthetic Sun decoy `Echo` (`Id = -999999`) inside `CaptureIR_Postfix` when a missile is actively chasing the sun and suppresses EG's redundant `"tracking IR decoy [-999999]"` log in `Emit_Prefix`, letting `SunSeekerSpoofPatch` emit a crisp yellow `SUN LOCK:` combat log entry.
- **Cloud-Deck-Aware Solar Visibility (`TargetThermalEngine.ResolveCloudSunVisibility`, `TryGetSunDirection`, `TryGetSunAngles`)**:
  - Uses Sea Power's exact cloud-layer heights (`scattered`, `broken`, `overcast` via `CloudsManager`) so aircraft and missiles climbing **above** broken/overcast cloud decks experience full solar glare and Chase-the-Sun spoofing, while units beneath the deck remain shielded.
- **Config, Telemetry & Verification**:
  - Added `[Environment] EnableSunSpoofing` (`Chase the Sun` toggle in `DynamicIrOverlay`), live Sun Azimuth/Elevation & cloud-visibility readout (`[Clear]` / `[Cloud-Blocked]`), `Sun Spoofs` counter, `[CHASING SUN!]` / live `Sun <angle>° (<pct>%)` missile telemetry, Section 10 Chase-the-Sun assertions in `tools/ThermalCalibrationTest/`, and playable 5-lane test mission `missions/DynamicIR-TC03-Chase-The-Sun.ini` (`Su-27` targets).

### Changed
- **Color-Coded Thermal Inspector (`DynamicIrOverlay`)**:
  - Added rich-text color coding across headers, feature statuses, stealth tiers, active afterburner/fire/sun/look-down alerts, and missile seeker telemetry for faster at-a-glance reading.
- **Helicopter FLIR / IRST Coverage & Generation Tiering (`ThermalProfileCatalog`)**:
  - Added `Kind=Visual` helicopter thermal sights (`STRIX`, `Sea Owl`, `Osiris`, excluding `"Laser"` variants).
  - Classified `4th_Gen_FLIR` (`Z-20F`/`Z-9D`), `eu_merlin_flir` (`Merlin HM2`/`SH-101A`), and `M-TADS`/`MTADS` (Apache Arrowhead) as 3rd/4th-gen `ModernDualBand` (`55% MWIR / 45% LWIR, 1.00`).
  - Classified legacy `TADS`/`PNVS` (`AH-64A`), `STRIX` (`EC665`), `Osiris`, `Sea Owl`, `eu_lynx_flir`, `FLIR-2000` (`CH-124A`), and `AdvancedOptics_FLIR` (`UH-1Y`/`MRH-90`) as 2nd-gen `MidGenBalanced` (`68% MWIR / 32% LWIR, 0.76`).
- **Softened Pre-Launch IR Missile Solar Glare**:
  - Reduced pre-launch IR missile seeker solar range penalty (`0.74–0.84x`, ~`0.71–0.81x` with midday contrast) while preserving full solar blinding (`0.31–0.56x`) on IRST/FLIR sensors so pilots can launch into the sun and experience realistic in-flight Chase-the-Sun spoofing.

### Fixed
- **Mission Restart `NullReferenceException` & `GUIClip` Spam**:
  - Guarded `DynamicSky.IsSkyReady` before querying daytime/sun state during mission transitions and wrapped `DynamicIrOverlay` scroll/GUI blocks in `try/finally` so restarting a mission never throws `DynamicSky.IsDayTime()` NREs or unbalanced `GUIClip` errors.
- **Removed Non-Thermal Helicopter Optical Sight**:
  - Removed `KPS-53` (`Mi-24`) from infrared band classification since it is an analog daylight optical reflex sight rather than a thermal sensor.

## [1.0.0] - 2026-11-29 — Public Release (`SP_DynamicIR v1.0.0`)
### Added
- **Steam Workshop & GitHub Release Package**:
  - Added cover image (`workshop/preview.jpg`) and 7 feature showcase visuals (`workshop_image_1` through `workshop_image_7`), mirrored to Sea Power `StreamingAssets\DynamicIrMod\` by `stage_workshop.ps1`.
  - Added Steam Workshop BBCode description (`workshop/WORKSHOP_DESCRIPTION.bbcode`), updated `workshop/_info.ini` (`Requires Keel`), and repository `README.md`.
  - Synced fixed helicopter mission definitions in `missions/DynamicIR-TC02-Ships-Fires-Helos.ini` (`[Taskforce2Helicopter1/2]`) and ignored temporary `scratch/*.csv` / `scratch/*.txt` audit outputs in `.gitignore`.
- Includes the complete Phase 1–4 thermal physics stack, 217-missile IR seeker lock-on calibration + *ExtendedGuidance* `CaptureIR` sync, uncaged all-aspect IR EMCON + FCR-clamp safeguard, 918-vessel / 529-aircraft / 189-helicopter / 182-sensor catalog audit, day/night look-down sea clutter, and solar glare.

## [0.3.0] - 2026-11-29 — Phase 4: Environmental IR Physics (Day/Night Contrast, Sea Clutter & Solar Glare)
### Added
- **Unified Environmental IR Factor (`ThermalPhysicsMath.ComputeIrEnvironmentFactor`, `TargetThermalEngine.SampleIrEnvironment`)**:
  - **Day vs. Night Background Contrast**: Cold night sky improves IRST/FLIR and IR seeker thermal contrast by ~`+8–11%` over bright midday sky (`OLS-27` dry `F-15C` nose `9.8 -> 10.9 nmi`, Modern Dual-Band `18.7 -> 20.6 nmi`).
  - **Band-Accurate Look-Down Sea/Surface Clutter (`IrstSensorPatch` & `ThermalScalingPatch`)**: Replaces Sea Power's coarse static `_lookDownMultiplier` (dividing out vanilla's multiplier cleanly when active so there is zero double-penalty) with depression-angle, band-rejection, and daytime sea sun-glint physics (`OLS-27` drops to `0.56x` over sunlit sea vs `0.84x` over night sea, whereas Modern Dual-Band IRST/EOTS retains `0.90x`).
  - **Solar Glare ("Fly Into the Sun")**: Tracks real sun position from `DynamicSky.GetMainLightDir()` (gated off when overcast/broken clouds obscure the sun); staring within `~6–20°` of clear midday sun degrades range (`AIM-9B` `0.29x` inside `2°`, `AIM-9M` `0.43x`, `AIM-9X` `0.54x` and immune past `8–10°`).
- **Config & Overlay Support (`DynamicIrConfig`, `DynamicIrOverlay`)**:
  - Added `[Environment] EnableEnvironmentalEffects` toggle (`Env Clutter & Sun (P4)` checkbox in overlay), live Day/Night + Sun % + Cloud summary line, and `LD` / `SUN` telemetry tags in `DynamicIrOverlay`.

## [0.2.3] - 2026-11-29 — Full Vanilla + Workshop Unit & Sensor Catalog Audit
### Changed & Fixed
- **Expanded Stealth Ship, Stealth Aircraft, HIRSS Helicopter & EO/IR Sensor Coverage (`ThermalProfileCatalog`)**:
  - Audited all **918 vessels, 529 aircraft, 189 helicopters, and 182 IR/EO sensors** across Vanilla and installed Workshop mods.
  - **Removed 2 Historical Ship False Positives**: Removed bare `"bergamini"` (matched 1960s `mm_ff_bergamini_60`; modern Italian FREMMs match `"fremm"`) and `"daring"` (matched 1950s `ran_dd_daring`; modern RN Type 45s match `"type_45"` / `"type45"`).
  - **Added Modern Stealth / IR-Suppressed Warships**: `FDI` / `Amiral Ronarc'h`, `Orizzonte`, `PPA` / `PPX` / `DDX`, `F127`, `K130`, `Iver Huitfeldt`, `De Zeven Provinciën`, `F110 Bonifaz` / `F100`, `Hobart`, `Skjold`, `New FFM` / `ASEV` / `Asahi` / `Akizuki` / `Maya`, `Tamandaré`, `Kangding`, `Kuang Hua 6`, `Anping`, `Type 054/052D/056`, `Buyan-M (21631)` / `21956`, `Sejong (DDG-991/995)` / `KDDX` / `FFG-818/828` / `FFX`.
  - **Added Stealth Jets & Hyphenless Variants**: Added `F-117` (promoted to `Stealth5thGen`), `rok_kf21` (`"kf21"`), `plan_j-50` (`"j-50"` / `"j50"`), `plaaf_j36` (`"j-36"` / `"j36"`), and `ReducedIr45Gen` variants `plaaf_j10c` (`"j10c"`), `plaf_j16a/d` (`"j16"`), and `usaf_f-15e_SE` (`"f-15e_se"`).
  - **Added HIRSS Helicopter Variants**: Catch hyphenless/regional variants including `MH60/SH60/UH60/HH60/S70`, `SH90/MRH90`, `SH-101`, `Tiger EC665 / EC725 / AH Mk1`, `UH-1Y`, `SH-16`, and `KUH-1`.
  - **Added Workshop IR/EO Sensor Auto-Promotion & Band Profiles**: Promoted Workshop `Kind=Visual` sensors missing `UseIRValues=True` (`OFS`, `Skyward-G`, `OLS-M`, `OEPS29`, `AAQ-33 Sniper`, `ASQ-228 ATFLIR`, `LANTIRN AAQ-13/14`, `Damocles`, `Talios`, `Litening`, `A-10_IR`, `SOLT-25_IR`, `AAS-36/38/44`, `SAFIRE`, `MX-20`) plus explicit band profiles for `Vampir`, `Sirius`, `Gatekeeper`, `EOMS_NG`, `PASEO`, `OAX3`, `J-15/16_IRST`, `8TK_IRST`, `Mirador`, `MSP600`, `Vigy`, `KPS-53`, `YINGS-III`, and `AAS-21`.

## [0.2.2] - 2026-11-29 — Calibrated IR Missile Seeker Lock-On Range (All Vanilla + Workshop Missiles)
### Added
- **Unified Physics-Calibrated IR Missile Seeker Lock-On Model** (`ThermalTypes.cs`, `ThermalPhysicsMath.cs`, `ThermalProfileCatalog.cs`):
  - Audited all **217 unique IR missile definitions** across Vanilla and Workshop (`ammunition/*.ini`) and classified air-capable IR seekers by hardware generation (`IrSeekerGeneration`): `RearAspectEarlyMwir` (`94% MWIR / 6% LWIR`, low background rejection `0.15`, `1.65x` hot cap), `AllAspectCooledMwir` (`80% MWIR / 20% LWIR`, `0.55` rejection, `1.85x` hot cap), and `ModernDualBandIir` (`60% MWIR / 40% LWIR`, `0.85` clutter rejection, `1.85x` hot cap, covering `AIM-9X`, `IRIS-T`, `ASRAAM/AIM-132`, `Python-4/5`, `PL-10`, `MICA-IR`, `9M100`, `RIM-116`, `HQ-10`).
  - Added `ThermalPhysicsMath.ComputeIrSeekerRangeNM`: physical $\sqrt{\text{Weighted Intensity}}$ scaling anchored to a 4th-gen fighter dry Mach `0.85` tail-on at `20,000 ft` (`1.0x`), altitude atmospheric transmission (`0.86x` sea level to `1.12x` at `40,000+ ft`), look-down warm earth/sea clutter penalty attenuated by seeker `BackgroundRejection`, environmental weather/cloud attenuation, and clean hot-target ceilings (`min(MaxLaunchRange, base * HotCapMultiplier)` when `MaxLaunchRange > base`).
  - Added zero-GC `ConditionalWeakTable<AmmunitionParameters, CachedSeekerProfile>` lookup plus dual-mode passive RF + IIR handling for `RIM-116` and `HQ-10` (full seeker range against active-radar sea-skimmers while stealth/silent targets like `LRASM` fall through to pure IIR).
- ***ExtendedGuidance* Zero-GC In-Flight Seeker Sync (`EgIrSeekerBridge`)**:
  - Hooks `ExtendedGuidance.Runtime.CaptureIR` via `DynamicMethod` in-place `Echo[]` mutation (zero boxing, zero allocations, load-order safe via `AssemblyLoad` subscription) to synchronize `Echo.MaxRange` with `ComputeCalibratedAirSeekerRangeUnity` while leaving `Echo.IRIntensity` untouched so *ExtendedGuidance* flare decoy ratios remain 100% intact.
- **UI & Test Coverage**:
  - Added live `AIM-9M` Nose/Beam/Tail seeker lock-on column to `DynamicIrOverlay` for air targets and verified all seeker generations in `tools/ThermalCalibrationTest/` (`AIM-9B/M/X`, `R-73`, `R-27ET`, `FIM-92`, `RIM-116`, look-down retention, and stealth vs afterburner separation).

### Changed & Fixed
- **Replaced Flat `5.0 nm` / Over-Scaled `75 nm` Seeker Ranges (`ThermalScalingPatch`)**:
  - Added `[HarmonyPriority(Priority.High)]` Prefix on `ObjectBase.GetWeaponSeekerLimit` (ahead of *ExtendedGuidance* `LaunchSeekerLimit`) and updated `IRSeeker.isInRange` for air-target LOBL IR missiles (`_type == Missile`, `GuidanceType.IRHoming`, `_targetRequired`, `!AllowsLauncherGuidance`, `_maxLaunchRangeInMiles <= 80f`, `targetObject.isAirTarget()`).
  - Kept LOAL + datalink SAMs/AAMs (`MICA-IR`, `AIM-9X Block II+`, `IRIS-T SLM/SLX`, `SM-3`, `HQ-19`, `L-SAM`, `9M100`) and all surface/land AShMs, cruise missiles, ASROCs, and GPS bombs (`Penguin`, `NSM`, `LRASM`, `JASSM`, `AGM-65`, `YJ-83`) 100% untouched.
- **Untargeted LOBL Preview Cap (`UnboundedSensorRange` Postfix)**: Prevents empty-space selection of LOBL air-capable IR missiles (such as `AIM-9M`) from showing raw high-altitude ballistic flyout (`12.3 nm`), displaying nominal `SeekerPassiveRange` (`5.0 nm`) until hovering a live target dynamically expands or shrinks the seeker lock ring.

## [0.2.1] - 2026-11-29 — IR Missile FCR-Clamp Safeguard & Launch-Gate Inspector
### Fixed
- **Standalone IR Missile FCR-Clamp Safeguard (`IrFcrUnlimitedSafeguardPatch`)**:
  - Pinpointed why head-on all-aspect IR launches (`AIM-9M` from EMCON `F-15C` vs `Su-35S`) stalled in `TargetTooFar` with `LimSens=None(Dist - 0.036 nm)`: `CecMod 0.9.4`'s `EgBridge.FcrRange_Postfix` omitted a `SupportsCooperativeGuidance(ammo._ap)` guard, overwriting *ExtendedGuidance*'s `-1f` (unlimited FCR) return value with `min(MaxLaunchRange, dist - 1.0f)` Unity units whenever `!HasLocalRadarSight` and keeping `SensorRange` permanently `0.036 nm` shorter than the target until `<= 0.76 nm`.
  - Added `IrFcrUnlimitedSafeguardPatch` (`[HarmonyPatch(typeof(ObjectBase), "GetMaxRangeForFCR")]`, `Priority.Last` Postfix) in `UncagedIrSeekerPatch.cs` so standalone all-aspect `IRHoming` missiles (`!AllowsLauncherGuidance`) on aircraft retain `Range = -1f` / `Issue = null` even when paired with unpatched Workshop `CecMod 0.9.4`.
- **Silenced 1 Hz Diagnostic Log Spam**: Stopped `[IRGate-PreHP]` / per-second `[IRGate-HP]` writes to `BepInEx\LogOutput.log`, logging `[IRGate-HP]` only at actual `EngageState.Launch` while keeping the full live readout (including `LimSens`) inside the `Ctrl+Shift+F11` `DynamicIrOverlay`.

### Added
- **Live IR Missile Launch-Gate Telemetry & Inspector** (`UncagedIrSeekerPatch`, `DynamicIrOverlay`):
  - Added `BypassCount` / `PassthroughCount` counters on `UncagedIrSeekerPatch` (`ApplyLocalAirVisibilityLimit` Prefix) for player aircraft IR missiles.
  - Added `WeaponSystemHardpoint.OnUpdate` Postfix (`IrLaunchGateDiagnosticPatch`) and pre-hardpoint `BeyondShotRange` telemetry (`--- IR Missile Launch Gate ---` section in `DynamicIrOverlay`) reporting distance, hardpoint `EngageState`, rough/precise `KinematicRange`, `SensorRange`, `WeaponSensorLimit`, limiting sensor (`LimSens`), terrain range, firing arc, pre-launch alignment, and engagement issues.
- **Documented Cross-Mod Findings**: Verified Workshop `3505388387` (`F-16D Barak`, Mod 150) defines an alternate high-drag `ammunition/usn_aim-9m.ini` (`TypicalFiringAlt=40000`, `TypicalLaunchVelocity=850`, `TypicalTargetSpeed=850`, `AccelerationTime=5.0`, `Acceleration=12.8`, `MaxVelocity=1300` -> `dragFactor=11.24`, cutting `30,000 ft` kinematics from `13.1 nmi` to `6.1 nmi`), whereas in the active `DynamicIR-TC01` load order (`Kin=14.57 nm`, `Precise=15.48 nm`) vanilla AIM-9M kinematics remained active.

## [0.2.0] - 2026-11-28 — Phase 2: Surface Vessels, Shipboard Fires & Helicopters
### Added
- **Surface Vessels & Surfaced Submarines** (`ThermalProfileCatalog.BuildVesselProfile`, `ThermalPhysicsMath.EvaluateVessel`): differentiates powerplants (`GasTurbine`, `Steam`, `Diesel`, `Nuclear`/`Electric`/`AIP`), live speed/`_telegraph` engine load, bow/broadside/stern hull aspect, and modern IR-suppressed stealth warships (`Zumwalt`, `Type 055`, `FREMM`, `Visby`, `Type 45`, `F125`, `Mogami`, etc.), while leaving submerged submarines untouched on vanilla underwater logic.
- **Live Shipboard Fire Thermal Bloom** (`TargetThermalEngine.ComputeShipFireUnits`): reads `Compartments._currentFires` (`SelfExtinguishing`, `Moderate`, `Severe`) with zero heap allocation, turning burning ships into bright all-aspect IR beacons regardless of stealth hull cooling and flagging `FIRE` in overlay telemetry.
- **Helicopters & HIRSS Suppression** (`ThermalProfileCatalog.BuildHelicopterProfile`, `ThermalPhysicsMath.EvaluateHelicopter`): models rotorcraft turbine exhaust aspect, hover/flight power load, and HIRSS IR suppressors (`MH-60`/`SH-60`/`AH-64`/`AH-1W/Z`/`NH90`/`Ka-52`/`Z-20`, etc.).
- Added `EnablePhase2VesselsAndHelos` config & overlay toggle, Phase 2 calibration assertions in `tools/ThermalCalibrationTest/`, and test mission `DynamicIR-TC02-Ships-Fires-Helos.ini`.

## [0.1.0] - 2026-11-28 — Phase 1: Aircraft & Missiles Thermal Engine
### Added
- Scaffolded `DynamicIrMod` (`DynamicIrMod.csproj`, `DynamicIrPlugin`, `AnchorChainEntry`, `DynamicIrConfig`, `ExtendedGuidanceDetector`, `workshop/_info.ini`, `stage_workshop.ps1`).
- Implemented zero-GC dual-band MWIR (`3–5 µm`) / LWIR (`8–12 µm`) Target Thermal Engine (`ThermalTypes.cs`, `ThermalPhysicsMath.cs`, `ThermalProfileCatalog.cs`, `TargetThermalEngine.cs`) covering aircraft (4th-gen, 4.5-gen, 5th-gen, dorsal-exhaust flying wings, turboprops) and missiles (rocket boost, supersonic coast, subsonic stealth cruise).
- Added `IrSignatureParsingPatch` fixing `IRSignatureValues.getIRSignatureValue` so numeric Workshop `IRSignature` entries parse cleanly instead of falling back to `Medium` (`100.0`).
- Added `ThermalScalingPatch` feeding unified thermal physics into `SensorUtils.CalculateIRScalingFactor` (shared by vanilla IR seekers and *ExtendedGuidance*) and fixing `IRSeeker.isInRange` to evaluate aspect from live missile position instead of `_launchPosition`.
- Added `IrstSensorPatch` overhauling `SensorSystemVisual` (`SystemType.SensorInfrared`) with band-specific sensitivity, altitude transmission, cloud/weather attenuation, automatic promotion of known Workshop `Type=Visual` IRST/EOTS/EODAS/FLIR sensors (`oeps-27k`, `oeps-35`, `AN/AAQ-40 EOTS`, `AN/AAQ-37 EODAS`, `EOIS`), and lifted `_absoluteMaxRangeSq` limits (`50–88 nmi`) while leaving visual and radar sensors untouched.
- Added `UncagedIrSeekerPatch` (`EnableUncagedIrSeeker` toggle) allowing all-aspect IR missiles on aircraft rails (`AIM-9L/M/X`, `R-73`, `R-27ET`, etc.) to engage out to their true IR seeker lock-on range in EMCON instead of being capped to pilot eyeball range, while leaving early rear-aspect missiles, radar missiles, and guns untouched.
- Added per-aircraft thermal inertia (`ThermalPhysicsMath.StepThermalInertia` & `TargetThermalEngine.AircraftThermalState`): ~2.5s afterburner spool-up, ~1.5s plume extinguish on throttle-back, and ~8–9s residual tailpipe/nozzle metal cool-down, reflected in IRST range, dynamic flare resistance, and the overlay (`Spooling` / `Cooling`).
- Fixed high-altitude aircraft throttle evaluation (`TargetThermalEngine.ResolveAircraftThrustPercent` / `IsAircraftAfterburner`) to combine 0-based `_telegraph` with density-normalized `Motioncontroller.ThrustPercent`, added explicit `AN/AAR-54` MAWS and `EOIS` sensor profiles, and filtered `DynamicIrOverlay` telemetry to enemy detection scans only.
- Added `DynamicFlarePatch` scaling vanilla flare spoof resistance (`SeekerBase.CheckCountermeasureLock(ObjectBase)`) for afterburning vs. dry/idle/stealth targets, automatically yielding when *ExtendedGuidance* is loaded.
- Added `LifecycleAndUiPatch` + `DynamicIrOverlay` (`Ctrl+Shift+F11` and F10 `DM.MenuWindow` Row 8 Col 0, Window ID `8943`) for live thermal inspection and runtime toggles.
- Added `tools/ThermalCalibrationTest/` offline calibration harness verifying real-world physics ranges across all Phase 1 benchmarks.
