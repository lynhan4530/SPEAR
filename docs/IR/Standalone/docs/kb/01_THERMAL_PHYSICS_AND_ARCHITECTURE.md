# 01 — Thermal Physics & Architecture (`SP_DynamicIR` v1.2.0)

## 1. Architecture Overview ("IR Missile Synergy")

`SP_DynamicIR` (`DynamicIrMod.dll`) implements a single zero-GC Target Thermal Engine covering **Aircraft, Missiles, Surface Vessels, Surfaced Submarines, Shipboard Fires, and Helicopters**, shared across three pipelines:
1. **IRST & FLIR Sensors** (`SensorSystemVisual` where `_systemType == BaseSystem.SystemType.SensorInfrared`)
2. **Vanilla IR Seekers & Pre-Launch Gate** (`ObjectBase.GetWeaponSeekerLimit`, `ObjectBase.UnboundedSensorRange`, `IRSeeker.isInRange`, `SensorUtils.CalculateIRScalingFactor`)
3. ***ExtendedGuidance* IR/IIR Seekers** (`GetWeaponSeekerLimit` Priority.High Prefix + `EgIrSeekerBridge` zero-GC `DynamicMethod` Postfix on `ExtendedGuidance.Runtime.CaptureIR` syncing `Echo.MaxRange` while leaving `Echo.IRIntensity` untouched for authentic flare ratios)

Visual sensors (`SystemType.SensorVisual`) and radar echoes (`SensorUtils.calculateTargetReflectionValue`) are untouched.

## 2. Module Layout (`DynamicIrMod/`)

| File | Responsibility |
|---|---|
| `Plugin.cs`, `AnchorChainEntry.cs` | BepInEx 5 + Anchor Chain bootstrap, Harmony patch registration, `SceneManager.sceneUnloaded` cache cleanup |
| `DynamicIrConfig.cs` | BepInEx `ConfigFile` toggles for master enable, IRST overhaul, seeker synergy, uncaged EMCON, dynamic flares, Phase 2 ships/helos, Phase 4 environmental effects, Chase-the-Sun spoofing, numeric `IRSignature` fix, and overlay |
| `ExtendedGuidanceDetector.cs` | Runtime detection of `ExtendedGuidance` assembly/plugin so dynamic flare hooks yield automatically |
| `Thermal/ThermalTypes.cs` | Value-type structs/enums (`IrStealthTier`, `IrSensorBandClass`, `IrSeekerGeneration`, `IrCloudRelation`, `TargetThermalProfile`, `IrSensorProfile`, `IrSeekerProfile`, `ThermalBreakdown`) |
| `Thermal/ThermalPhysicsMath.cs` | Pure, dependency-free MWIR/LWIR equations, Mach² aerodynamic heating, dorsal shielding, 2.5s AB spool-up / 8–9s nozzle cool-down inertia, `ComputeIrstRangeNM`, `ComputeIrSeekerRangeNM`, and `ApplyIrSeekerWeatherNM` |
| `Thermal/ThermalProfileCatalog.cs` | One-time unit, sensor & missile seeker (`GetOrCreateSeekerProfile`, `IsAirCapableMissile`, `IsLoblAirIrMissile`) classification caches (`Dictionary<int, TargetThermalProfile>` + `ConditionalWeakTable`) |
| `Thermal/DircmEquipmentCatalog.cs` | Exact unit-ID lookup for the DIRCM equipment readout |
| `Thermal/TargetThermalEngine.cs` | Zero-GC runtime adapter reading `Aircraft` (`_telegraph`, altitude-normalized `Motioncontroller.ThrustPercent`, `engineOn`, per-unit thermal inertia state), `Missile` (`IsMotorBurning`, `_flightStage`), `SampleIrSeekerWeather`, and `Atmosphere.SpeedOfSound` |
| `Patches/IrSignatureParsingPatch.cs` | Prefix on `IRSignatureValues.getIRSignatureValue` adding `float.TryParse(..., InvariantCulture)` before keyword lookup |
| `Patches/ThermalScalingPatch.cs` | Prefix (`Priority.High`) on `ObjectBase.GetWeaponSeekerLimit` (air-target LOBL IR missiles), Postfix on `ObjectBase.UnboundedSensorRange` (nominal untargeted preview cap), `IRSeeker.isInRange` (calibrated range + live missile position), and `SensorUtils.CalculateIRScalingFactor` |
| `Patches/EgIrSeekerBridge.cs` | Load-order-safe `DynamicMethod` Postfix on `ExtendedGuidance.Runtime.CaptureIR` updating `Echo.MaxRange` in-place (plus injecting synthetic Sun `Echo` `-999999` and suppressing redundant `Emit` decoy logs when sun-spoofed) without mutating normal `Echo.IRIntensity` or breaking flare ratios |
| `Patches/SunSeekerSpoofPatch.cs` | True "Chase the Sun" IR seeker spoofing (`Missile.CalculateInterceptAimPoint` `Priority.High` Prefix + `IRSeeker.searchForTarget` Postfix): 4-tier solar capture cones/dwell/resistance, cloud-deck altitude gating, and yellow `SUN LOCK:` event logging |
| `Patches/IrstSensorPatch.cs` | Auto-promotes known Workshop `Type=Visual` IRST/EOTS/EODAS/FLIR sensors (`oeps-27k`, `oeps-35`, `AN/AAQ-40 EOTS`, `AN/AAQ-37 EODAS`, `EOIS`, etc.) to `SystemType.SensorInfrared`, lifts `_absoluteMaxRangeSq` in `SensorSystemVisual.LoadFromInI`, tracks active IR sensor via `[ThreadStatic]`, and replaces `CalculateVisualRangeFromPosition` for `SensorInfrared` |
| `Patches/DynamicFlarePatch.cs` | Prefix/Finalizer on `SeekerBase.CheckCountermeasureLock` adjusting `_ap._antiChaffBonus` transiently when `ExtendedGuidance` is absent |
| `Patches/UncagedIrSeekerPatch.cs` | Prefix on `ObjectBase.ApplyLocalAirVisibilityLimit` letting uncaged all-aspect IR missiles (`_isRearAspectOnly == false`) engage out to their IR seeker lock-on range in EMCON without pilot eyeball clamping; `IrFcrUnlimitedSafeguardPatch` (`GetMaxRangeForFCR` `Priority.Last` Postfix) preserving `Range = -1f` for standalone IR missiles against external FCR clamps (e.g. `CecMod 0.9.4`); plus `BypassCount`/`PassthroughCount` counters and launch-only `[IRGate-HP]` logging / overlay cache |
| `Patches/LifecycleAndUiPatch.cs` | Cache cleanup on `ObjectBase.OnDestroy` / `destroyObject`, plus `"Dynamic IR"` button at `DM.MenuWindow` Row 8 Col 0 (`x=15, y=295`) |
| `UI/DynamicIrOverlay.cs` | Draggable ImGUI window (ID `8943`, `Ctrl+Shift+F11`) showing selected unit thermal breakdown, 3-aspect ranges, mounted IR sensors, live IRST telemetry, and live IR missile launch-gate diagnostics (`--- IR Missile Launch Gate ---` with `LimSens`) |

## 3. Phase 1 Stealth & Sensor Profiles

- **Aircraft Stealth Tiers**:
  - `Standard4thGen`: unshielded nozzles/intakes (`1.0` across nose/beam/tail/AB/skin).
  - `ReducedIr45Gen`: `Su-57`, `Rafale`, `Typhoon`, `F/A-18E/F`, `EA-18G`, `Gripen`, `J-10C` (`j10c`), `J-16` (`j16`), `F-15EX/SE` (`f-15e_se`).
  - `Stealth5thGen`: `F-35`, `F-22`, `F-117`, `J-20`, `J-35`, `FC-31`, `J-50`, `J-36`, `KF-21` (`kf21`), `X-47`, `MQ-25` (S-duct nose shield `0.28`, cooled nozzle dry tail `0.42`, AB `0.78`, skin base `0.62`, while Mach `1.0–1.6+` aerodynamic stagnation smoothly blends skin emissivity up to `0.90`).
  - `FlyingWingDorsal`: `B-2`, `B-21`, `RQ-170/180`, `GJ-11`, `S-70` (deep dorsal shielding `0.020/0.024/0.030`, ramping upward when observer elevation exceeds `+5°` above target's dorsal plane).
  - `TurbopropOrPiston`: `0.35x` engine scale, no afterburner.
- **Sensor Band Profiles**:
  - `EarlyMwir` (`OLS-27`, `TP-23/26`, `AAS-21/36`, `1st_Gen_FLIR`, `IRSight`): `85–88%` MWIR / `12–15%` LWIR, sensitivity `0.52–0.60`.
  - `MidGenBalanced` (`OLS-30`, `OEPS29`, `2nd_Gen_FLIR`, `AAS-33/38/44`, `AAQ-6/13/14/16`, `LANTIRN`, `Damocles`, `EOMS`, `Mirador`, `MSP600`, `Vigy`, `YINGS-III`, `A-10_IR`, `SOLT-25_IR`, `TADS/PNVS`, `STRIX`, `OSIRIS`, `SEA_OWL`, `eu_lynx_flir`, `FLIR-2000`, `AdvancedOptics_FLIR`): `68%` MWIR / `32%` LWIR, sensitivity `0.76`.
  - `ModernDualBand` (`EORD-31`, `EOTS`, `EODAS`, `101KS-V`, `OLS-35`, `OLS-M`, `PIRATE`, `OSF/OFS`, `Skyward`, `LEGION`, `Vampir`, `Sirius`, `Gatekeeper`, `EOMS_NG`, `PASEO`, `OAX3`, `J-15/16_IRST`, `8TK_IRST`, `Sniper`, `ATFLIR`, `Talios`, `Litening`, `SAFIRE`, `MX-20`, `3rd_Gen_FLIR`, `4th_Gen_FLIR`, `eu_merlin_flir`, `M-TADS/PNVS`): `55%` MWIR / `45%` LWIR, sensitivity `0.98–1.05`.
  - Unknown Workshop IR sensors smoothly infer band and sensitivity from `_maxRangeMultiplier` and `_lookDownMultiplier`.

- **Phase 2 Platforms (Vessels, Fires & Helicopters)**:
  - **Helicopters**: `HelicopterStandard` (`1.00` exhaust, `1.00` skin) vs `HelicopterHirss` (`MH/SH/UH/HH-60` & hyphenless variants, `S-70`, `AH-64`, `AH-1W/Z`, `UH-1Y`, `NH90/SH90/MRH90`, `Merlin/AW101/SH-101`, `Wildcat`, `Tiger EC665`, `EC725`, `AH Mk1`, `Ka-52`, `Mi-28`, `Z-10`, `Z-20`, `SH-16`, `KUH-1`, `V-22`, `CH-53K`, `CH-47F` with `0.38` exhaust suppression & `0.78` skin emissivity).
  - **Surface Vessels & Surfaced Submarines**: Reads `SensorData._mainPlant`/`_auxPlant` (`GasTurbine 1.25x`, `Steam 1.05x`, `Diesel 0.75x`, `Nuclear/Electric/AIP 0.22x`), `_telegraph` + speed load, bow/broadside/stern hull aspect, stealth ship exhaust/hull suppression (`Zumwalt`, `Constellation`, `Type 055/054/052D/056`, `FREMM/FDI`, `Orizzonte/PPA`, `Visby`, `Skjold`, `Type 45/26`, `F124–F127/K130`, `Iver Huitfeldt`, `De Zeven Provinciën`, `Hobart`, `Mogami/Asahi/Akizuki/Maya/ASEV`, `KDX-III/KDDX/FFX`, `22350/20380/20385/21631`, etc.), and active `Compartments._currentFires` (`SelfExtinguishing +0.25`, `Moderate +0.85`, `Severe +1.85` all-aspect thermal bloom). Historical `Bergamini (1960)` and `Daring (1950s)` are excluded cleanly. Submerged submarines stay untouched on vanilla logic.

- **IR Missile Seeker Generations (`IrSeekerGeneration`)**:
  - `RearAspectEarlyMwir` (`94% MWIR / 6% LWIR`, background clutter rejection `0.15`, hot ceiling `1.65x`): `_isRearAspectOnly == true` (`AIM-9B/D/E/G/H/J/P-3`, `R-3S/R-13M`, `PL-2/5B`, `Magic 1`, `Firestreak`, `Shafrir-2`, `RB24/J`, `R530E`, `MIM-72A`).
  - `AllAspectCooledMwir` (`80% MWIR / 20% LWIR`, clutter rejection `0.55`, hot ceiling `1.85x`): `AIM-9L/M/P-4/5/S`, `R-60/73`, `R-27T/ET`, `PL-5C/8`, `Python-3`, `AAM-3`, `Magic 2`, `Stinger`, `Mistral`, `Igla`, `Strela`, `SA-13`, `Chaparral`, `TC-1`.
  - `ModernDualBandIir` (`60% MWIR / 40% LWIR`, clutter rejection `0.85`, hot ceiling `1.85x`): `AIM-9X`, `IRIS-T`, `AIM-132`, `Python-4/5`, `PL-10`, `MICA-IR`, `9M100`, `RIM-116`, `HQ-10` (with passive RF anti-radar AShM mode enabled only on `RIM-116` and `HQ-10`).

- **Phase 4 Environmental IR (`ComputeIrEnvironmentFactor`, `SampleIrEnvironment`)**:
  - **Day/Night Contrast**: Uses `DynamicSky.getSunlightIntensity()` (`+8–11%` detection contrast against cold night sky vs bright midday sky).
  - **Band-Accurate Look-Down Ocean/Surface Clutter**: Replaces vanilla static `_lookDownMultiplier` cleanly in `IrstSensorPatch` (`denom *= sensor._lookDownMultiplier` when `SensorSystemVisual` applies look-down) using depression angle, sensor `BackgroundRejection` (`0.15 / 0.55 / 0.85`), and daytime sea glint (`OLS-27` `0.56x` sunlit sea vs `0.84x` night sea; Modern Dual-Band `0.90x`).
  - **Solar Glare**: Computes angle to sun (`-DynamicSky.GetMainLightDir()`), automatically disabled beneath broken/overcast clouds; IRST/FLIR sensors retain full blinding glare (`0.31–0.56x` at `2°`), while IR missile seekers (`isMissileSeeker: true`) apply softened range glare (`0.74–0.84x` at `2°`) so pilots can launch into the sun and let Chase-the-Sun physically spoof early/mid-gen seekers in flight.
  - **IR Missile Cloud & Weather Attenuation (`v1.1.1`)**: `ThermalScalingPatch.ComputeCalibratedAirSeekerRangeUnity` uses `SampleIrSeekerWeather` + `ApplyIrSeekerWeatherNM` instead of Sea Power's `0.001x` overcast cliff, applying smooth cloud/precipitation attenuation (`0.22x` floor) with a `0.80 nmi` dry / `1.15 nmi` hot-plume close-range burn-through floor so aircraft never stall in `"Waiting for mount"`.

## 4. Verification Harness (`tools/ThermalCalibrationTest/`)

`ThermalCalibrationTest` compiles `ThermalTypes.cs` and `ThermalPhysicsMath.cs` directly on `net8.0` and asserts calibrated detection ranges for `F-15C`, `F-35C` (vs Modern IRST and `Su-33 OLS-27`), `B-2 Spirit` (level vs `+28°` above), boosting/coasting/stealth-cruise missiles, monotonic aspect progression, `>120,000 ft` high-altitude stability, 2.5s AB spool-up / 8–9s nozzle cool-down inertia, `Ka-27` vs `MH-60R` HIRSS helicopters, `Slava` vs `Type 055` stealth destroyer vs `Nimitz` nuclear carrier vs severe shipboard fire bloom, Phase 3 IR seeker lock-on calibration (`AIM-9B/M/X`, `R-73`, `R-27ET`, `FIM-92`, `RIM-116`), Phase 4 environmental physics (day/night contrast, sunlit vs night sea clutter, and solar glare/overcast gating), `v1.1.0` Chase-the-Sun seeker spoofing build/decay rates (`AIM-9B`, `AIM-9L`, `AIM-9M`, `AIM-9X`), and `v1.1.1` cloud/weather seeker burn-through (`AIM-9L`, `RIM-116`).

## 5. `v1.1.0` — True "Chase the Sun" Seeker Spoofing

- `TargetThermalEngine.TryGetSunDirection` samples `-DynamicSky.Instance.GetMainLightDir()` (the exact 3D sky flare direction seen by the player) gated by `ResolveCloudSunVisibility` using Sea Power's cloud deck altitudes (flying above broken/overcast layers restores full sun visibility).
- `SunSeekerSpoofPatch` integrates `ComputeSunSpoofBuildRate` per missile (`15° / 0.30s` on Gen 1/2 `AIM-9B/R-3S`, `6° / 0.50s` on Early Gen 3 `AIM-9L/R-60`, `3° / 0.70s` tight disc on IRCCM Gen 3 `AIM-9M/R-73` with close-AB protection, `0°` immune on Gen 4/5 IIR `AIM-9X/IRIS-T`), pitching spoofed missiles into the sun in both Vanilla and *ExtendedGuidance* (`EgIrSeekerBridge` synthetic `Echo` `-999999`).

## 6. DIRCM Equipment Roster and Inspector

Select an aircraft or helicopter and open **F10 → Dynamic IR** or press **Ctrl+Shift+F11**. The `EO/IR DIRCM (equipment)` line under the selected unit shows the cataloged suite or `No catalog entry`. The row is available whenever the inspector is open, including when thermal modeling is disabled. It reports a unit-level equipment assignment.

The roster uses the game unit ID supplied by the aircraft and helicopter loaders and exposed by `ObjectBase.getObjectIniName()`. Matching is exact and case-insensitive. Each listed ID was checked against an installed Workshop unit definition. Public equipment references support the suite names, and the rows represent the mod's modeled fits for those IDs.

| Suite | Game unit IDs | Equipment reference |
| --- | --- | --- |
| AN/AAQ-45 DAIRCM | `usmc_ah-1z`, `usmc_uh-1y`, `usn_mh-60s` | [NAVAIR fielding decisions](https://www.navair.navy.mil/news/Advanced-Tactical-Aircraft-Protection-Systems-Program-Awards-Contracts-Wins-NAVAIR-Award/Mon) |
| AN/AAQ-24 LAIRCM | `usn_p-8a`, `usn_p_8a`, `usmc_mv-22b`, `usmc_kc-130j` | [Department of the Navy procurement exhibit](https://www.secnav.navy.mil/fmc/fmb/Documents/26pres/APN_BA5_Book.pdf#page=576) |
| CIRCM | `usa_ah-64e` | Workshop `3425450153` `aircraft/usa_ah-64e.ini` DIRCM entry and [U.S. Army CIRCM platform overview](https://www.army.mil/article/279923/upgrades_to_circm_protect_aircrew_passengers) |
| 101KS-O | `wp_su-57` | [Revista de Aeronáutica y Astronáutica, issue 915](https://publicaciones.defensa.gob.es/media/downloadable/files/links/r/a/raa_915.pdf#page=28) |

The calibration harness compiles the equipment catalog directly and checks both P-8A aliases, case handling, representative equipped aircraft and helicopters, and exclusions including the E-2D, SH-60B, AH-1W, and neighboring export variants.
