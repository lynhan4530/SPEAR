# SPEAR.Radar Phase 1 — Classification, Propagation, Weather & FCR Coast Hysteresis

> **Status:** Implementing (2026-12-20)  
> **Scope:** Unified `SPEAR.Game.dll` (`SPEAR.Core` + `SPEAR.Radar` + `SPEAR.Game`)  
> **Related Docs:** [Discovery & Analysis](RADAR_DISCOVERY_AND_ANALYSIS.md) · [Radar Catalog](../../../data/radar_tables/README.md) · [Shared Foundation](../Shared/RADAR_AND_SEEKER.md)

## 1. Locked Design Decisions

1. **Orthogonal Radar Classification:**
   - `RadarAntennaKind`: `Mechanical2D`, `Mechanical3D`, `Pesa`, `Aesa`
   - `RadarSignalClass`: `NonCoherentPulse`, `Mti`, `EarlyPulseDoppler`, `ModernDigitalPd`
   - Capability flags: `IsSlavedIlluminator` (`AN/SPG-62` family), `IsMaritimePeriscopeOptimized` (`APS-116/137`, `Sea Spray`, `Searchwater`, etc.), `Is3D`, `IsAwacs`.
   - External overrides via `<ModRoot>/radar_profiles.ini` or `<ModRoot>/radar/*.ini` (`[Radar:<SectionName>]`).
2. **Clutter & Doppler Notch Scope:**
   - Airborne and shipboard/land radars evaluating `Airborne` targets get look-down sea/land clutter and a **fixed-width, clutter-gated MLC Doppler notch** (never in clear-sky look-up, never on surface/periscope/land targets).
   - Per locked design: **no** airborne tail-chase SLC penalty, **no** hovering-helicopter HERM floor, and **no** rough-sea notch widening in Phase 1.
3. **Surface Ships & Submarine Periscopes:**
   - Replaces vanilla's flat `1 - 0.05 * SeaState` with RCS-, mast-height-, grazing-angle-, band-, sea-state-, and maritime-radar-aware sea clutter.
4. **Multipath & Wave Shadowing:**
   - Driven by live radar wavelength $\lambda$, true unflattened antenna height $h_r$, true target ASL $h_t$, and WMO sea-state roughness strictly over water (`TerrainHeightInUnity <= 0`). Over land: zero ocean multipath and zero wave-crest shadowing, stronger land clutter.
   - Standard `4/3 R_earth` horizon preserved (no fabricated evaporation ducting without atmospheric humidity/temperature profiles).
5. **Weather Attenuation (ITU-R P.838-3):**
   - Exact range-dependent two-way precipitation attenuation solved strictly along the slant-path segment below the live cloud/precipitation top (`CloudsManager._cloudParameters._cloudLayerBlendEndHeight`, fallback `3,000 m`).
   - Rain rate inferred from `CloudsCoverage` (`Clear`/`Scattered` = `2.5 mm/hr`, `Broken` = `8.0 mm/hr`, `Overcast` = `16.0 mm/hr`); snow = `0.30×` rain $\gamma_R$; fog affects `K`/`Ka` only.
   - Rain volume backscatter clutter degrades `NonCoherentPulse` only; Doppler classes reject slow precipitation droplets.
6. **Vanilla Penalties Replaced / Preserved:**
   - Completely replace flat `1 - 0.05 * SeaState` and flat `SensorSystemRadar._lookDownMultiplier`.
   - Preserve vanilla `MinAltitude` brackets and `SensorSystemVisual._lookDownMultiplier`.
7. **FCR Coast Memory:**
   - Independent `FireControlRadar` tracks use class-scaled coast timers (`1.5 s` Pulse/MTI, `2.5 s` Early PD, `3.5 s` Modern Digital PD/PESA/AESA) on transient wave-shadow/notch crossings; hard failures (horizon, LOS, out-of-range, off/damaged) drop immediately.
8. **Phase 1 UI:**
   - Diagnostics only: `F10 → SPEAR → Radar` + `Ctrl+Shift+F6` `RadarDebugOverlay`. All native sensor UI stays untouched until Phase 3.

## 2. Physics Parameters & Provenance

| Effect | Grounding / Source | `[Gameplay Estimate]` Values |
| --- | --- | --- |
| Radar horizon | Standard `4/3 R_earth` (`SpearUnits.EarthRadiusRadarMeters`) | Exact vanilla match |
| Sea state waves ($H_s$, $\sigma_h$, $T_p$) | WMO Sea State table (`SPEAR.Core.SeaStateTable`) | Shared with `SPEAR.Seeker` |
| Rain specific attenuation $\gamma_R$ | ITU-R P.838-3 nominal $(k, \alpha)$ per band (`S`..`Ka`) | Rain-rate mapping from `CloudsCoverage` (`2.5 / 8.0 / 16.0 mm/hr`) |
| Look-down sea/land clutter multipliers | Skolnik qualitative radar class hierarchy | `Pulse`: `0.62/0.34/0.24`, `MTI`: `0.80/0.56/0.48`, `EarlyPD`: `0.90/0.76/0.72`, `ModernDigPD`: `0.96/0.88/0.86` |
| Fixed MLC Doppler notch half-width | Open-source PD/MTI notch concepts | `Pulse`: `0 kt`, `MTI`: `40 kt`, `EarlyPD`: `60 kt`, `ModernDigPD`: `32 kt` (`AESA`: `28 kt`) |
| Exact $S/(N+C+J)$ power sum | Standard radar equation | $R_{\text{ncj}} = (R_{\text{clutter}}^{-4} + R_{\text{jam}}^{-4} - R_0^{-4})^{-1/4}$ |
| FCR coast-memory budget | Typical rate-aided track-memory windows | `Pulse/MTI`: `1.5 s`, `EarlyPD`: `2.5 s`, `ModernDigPD/PESA/AESA`: `3.5 s` |

## 3. Implementation Pitfalls & Mandatory Invariants

> Keep this checklist intact across every refactor or Codex handoff. Every item below was verified against `.game-ref/Seapower-Scripts/` and `src/SPEAR.*` during our 5-pass pre-implementation audit.

1. **`ActiveRadarSeeker` calls 15-param `RadarCalculator.createRadarEcho` with NO `SensorSystemRadar` (`ActiveRadarSeeker.cs:146`).**
   - *Invariant:* `SPEAR.Radar` MUST only activate when `RadarEvalScope.CurrentRadar != null` (zero double-counting with `SPEAR.Seeker`).
2. **`VanillaSeaStateApplied` asymmetry (`RadarCalculator.cs:129` vs. `157`).**
   - *Invariant:* `createRadarEcho` applies `1 - 0.05 * SeaState` on vessels & surfaced subs; `GetFCRDetectionRange` does NOT. Only divide out `1 - 0.05 * SeaState` when `RadarEvalScope.VanillaSeaStateApplied == true`.
3. **Vanilla bug on periscope-depth submarines (`RadarCalculator.cs:129`).**
   - *Invariant:* Vanilla checks `!(sub).IsSubmerged.Value`, skipping sea-state on submerged periscopes. NEVER divide out `1 - 0.05 * SeaState` on submerged subs, and explicitly classify `sub.isSubmerged() && sub.getRaisedMastsCount() > 0` as `RadarTargetDomain.SubmarinePeriscope`.
4. **Harmony `Priority.First` Prefix + `Priority.Last` Postfix on `ApplyJammingToDetectionRange`.**
   - *Invariant:* `SPEAR.EW` returns `false` in its Prefix; Harmony still executes our Postfix with `SPEAR.EW`'s `__result`, preserving pure `jamLossPct` in `SPEAR.EW` and working identically whether `SPEAR.EW` is enabled or disabled.
5. **All 4 vanilla `_lookDownMultiplier` sites.**
   - *Invariant:* Cache original INI `_lookDownMultiplier` and neutralize `_lookDownMultiplier = 1f` on `SensorSystemRadar` in `LoadSensorSystemRadar`. Leave `SensorSystemVisual._lookDownMultiplier` 100% untouched.
6. **In-flight `Missile.CheckRadioConnection` isolation (`Missile.cs:3994`).**
   - *Invariant:* Check BOTH `options.IgnoreLookdownPenalty` AND `SPEAR.CEC.Patches.HandoffPatch.IsCheckingRadioConnection` (plus friendly target checks) so in-flight SARH bistatic physics stay 100% in `SPEAR.Seeker` and friendly command uplinks are never notched.
7. **`ObjectBase.AltitudeOverClutter` already subtracts `Constants.WAVE_HEIGHTS[SeaState]` (`ObjectBase.cs:1154-1172`).**
   - *Invariant:* Use `target.transform.position.y - target.SurfaceHeightInUnity` for multipath & wave-shadow height (never double-subtract wave height), and `target.VisibleAltitude` for ship/periscope mast height.
8. **Real cloud/rain ceiling (`CloudParameters.cs:81-83`).**
   - *Invariant:* Read live `CloudsManager._cloudParameters` (`_cloudLayerBaseHeight`, `_cloudLayerBlendEndHeight`, default `~2,743 m / 9,000 ft`) via cached `FieldRef`, fallback `3,000 m` (NOT `1,158 m`).
9. **`RadarParameters._waveLength == 0f` when `Frequency == Undefined` (`RadarParameters.cs:104-108`).**
   - *Invariant:* Resolve canonical `RfBand` from catalog/normalization and enforce strictly positive `WavelengthMeters >= 0.005f` plus `SanitizeFinite` everywhere.
10. **No 0-nm firing-ring strobing in heavy seas.**
    - *Invariant:* Use instantaneous wave-crest occlusion on `SearchRadar` sweeps & `FireControlRadar` coast timers, and smooth `1 - 0.5 * WaveShadowDutyCycle` in `GetRangeInternal` / `CheckTargetIsDetectableByRadar`.
11. **True unflattened sensor altitude in `GetRangeInternal` (`SensorSystemRadar.cs:452`).**
    - *Invariant:* Always capture `SensorSystemRadar.SensorPosition` before vanilla flattens `y = target.y`, and keep `boundOnly: true` free of transient wave-shadowing.
12. **`FireControlRadar` must NEVER remove `_associatedTargets` (`SensorSystem.cs:1418-1431`).**
    - *Invariant:* Only suppress `CreateRadarTrack(SensorType.FCR, ...)` and `_detectedObjects.Add` after `GameTime.missionElapsedTime` exceeds `profile.FcrCoastSeconds`. Always pass slaved illuminators (`AN/SPG-62`) and friendly targets.
13. **`MapUnitViewModel.GetJammedRadarRangeNm` (`target == null`).**
    - *Invariant:* Never borrow `EwEvalContext`; skip target propagation whenever `RadarEvalScope.CurrentTarget == null`.
14. **`LandUnit`, `LaunchTransient`, `Chaff`.**
    - *Invariant:* `LandUnit` gets rain attenuation + Pulse rain clutter only (zero Doppler notch, zero ocean sea clutter/multipath/waves); `LaunchTransient` and `Chaff` bypass `SPEAR.Radar` propagation completely.
15. **Coherent multi-radar wave phase & zero-lookup hot path.**
    - *Invariant:* Seed wave phase by `(radarHost.UniqueID, target.UniqueID)` and resolve `RadarProfile` once per `SearchRadar.createRadarEchoes` sweep.
16. **Preserve vanilla `MinAltitude` & `4/3 R_earth` horizon.**
    - *Invariant:* Do not alter `MinAltitude` brackets or invent ducting boosts in Phase 1.
17. **Domain naming hygiene.**
    - *Invariant:* Zero `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, config keys, logs, or UI strings.
18. **Zero `ExtendedGuidance` references.**
    - *Invariant:* Do not add or maintain *ExtendedGuidance* support in `SPEAR.Radar`.
19. **Cloud ceiling unit conversion (`RadarStateManager.CaptureEnvironmentSnapshot`).**
    - *Invariant:* Convert `cp._cloudLayerBlendEndHeight` from Unity units to meters (`* SpearUnits.MetersPerUnity`) BEFORE comparing against `cloudBaseM`.
20. **`SPEAR.EW` `Burn-Through` posture preservation (`CombinePowerSumRangeMeters`).**
    - *Invariant:* Use `rRef = MathF.Max(r0, rJam)` so `SPEAR.EW`'s `+15%` Burn-Through unjammed range boost is preserved rather than clamped back to `r0`.
21. **Exact Lambert-W rain solver (`EvaluateWeatherAttenuation`).**
    - *Invariant:* Use 3-iteration Halley's method for Lambert $W(z)$ so extreme `Ku`/`K`/`Ka`-band heavy rain converges to `< 1e-3` relative error at all ranges (`10 m`–`1,000 km`).
22. **Smooth shipboard near-horizon clutter taper (`EvaluateRadarLookdownGeometry`).**
    - *Invariant:* Taper near-horizon ship/land clutter smoothly across both altitude (`40–150 m` AGL) and elevation angle (`0°–1.5°`) instead of inheriting `RfPropagationMath`'s hard `sensorAltU >= targetVisibleAltU - 0.15f` missile cliff.
23. **Synthetic datalink & GPS helper isolation (`CecCapability.IsSyntheticDatalinkSensor` / `IsNonAirSearchHelperSensor`).**
    - *Invariant:* Bypass `SPEAR.Radar` clutter/notch/multipath for synthetic mid-course datalink nodes (`SYR-1`, `SYS-1`, `SPW-2`, `eu_aster_datalink`, `eu_SAMPSON_guidance`) and non-air-search helper sensors (`GPS_Receiver`, `GLONASS`).
24. **Slaved CW illuminator bypass consistency across ALL entry points (`RadarPropagationPatch.ShouldBypassRadar`).**
    - *Invariant:* Bypass `profile.IsSlavedIlluminator` (`AN/SPG-62`) consistently in `SearchRadarPrefix`, `GetRangeInternalPrefix`, `CheckTargetDetectablePrefix`, `CreateRadarEchoSensorScope`, `GetFcrDetectionRangeScope`, and `FireControlTrackingPatch`, and guard `IsFriendlyTarget` inside `ApplyJammingPropagationPatch` so `AN/SPG-62` never blocks SM-2 illumination on targets `AN/SPY-1` cleanly tracks.
25. **Preserve original INI `_lookDownMultiplier` across profile reloads (`RadarStateManager._originalIniLookDown`).**
    - *Invariant:* Store each radar's original INI `_lookDownMultiplier` in a dedicated `ConditionalWeakTable` NOT cleared by `ClearRadarMetaCache()`, so clicking **Reload Profiles** never reclassifies neutralized (`1.0f`) unlisted Pulse radars as `ModernDigitalPd`.
26. **Unique IMGUI Window IDs across all SPEAR pillars (`RadarDebugOverlay.WindowId = 8949`).**
    - *Invariant:* Verify against all existing SPEAR overlays (`8942` RCS, `8943` IR, `8944` EW Debug, `8945` SPEAR Menu, `8946` EW ELINT, `8947` EW 3D Profile, `8949` Radar) so opening two overlays never collides.
27. **External override semantics & smooth wave-shadow flag accuracy (`RadarProfile.WithOverrides`, `RadarProfileCatalog.SetExternalOverride`, `RadarPropagationMath.Evaluate`).**
    - *Invariant:* Derive `HasDopplerNotch` from explicit `NotchHalfWidthKt` overrides, merge multi-mod partial overrides in load order, only count applied non-empty/allowed overrides in `ProfilesApplied`, clear selected-unit overlay contacts when switching to a silent unit or deselecting, and only set `IsWaveShadowed = true` when `useInstantWaveShadow == true`.
28. **Authentic Sea Power mission INI syntax for manual QA scenarios (`tests/manual/SPEAR-Radar-01-Phase1.ini`).**
    - *Invariant:* Always match `[Language_en]`, `[Environment]`, `[File]` (`FormatVersion=1.0.0`), `[Mission]`, `[Sides]`, `[Relations]`, `[Taskforce1Vessel1]` / `[Taskforce1Aircraft1]` / `[Taskforce2Submarine1]`, `RelativePositionInNM=x,altOrPeriscope,z`, and verified vanilla unit/loadout IDs.
29. **Never derive `AntennaKind` from `SPEAR.EW`'s coarse ECCM tier or treat omitted `LookDownMultiplier=1.0` as Pulse-Doppler (`tools/scan_radar_catalog.py`, `RadarProfileCatalog.InferSignalClass`).**
    - *Invariant:* `SPEAR.EW` groups high-ECCM mechanical radars (`N019K`, `N001`, `DA-08`, `DRBV-26`, `MW-08`, `SMART-S`, `SPQ-9B`, `Thomson-RDY`, `SPS-39`, `Top_Plate`) under `PESA` strictly for ECCM resistance, and Sea Power omits `LookDownMultiplier` (defaulting to `1.0`) on legacy ship/land radars. Always determine `AntennaKind` from real-world antenna hardware (`Herakles` = `Pesa`, `SPY-3` = `Aesa`, `Big_Bird` = `Pesa`, `N019`/`N001`/`SPS-39`/`Top_Plate`/`Top_Sail` = `Mechanical3D`, `DA-08`/`DRBV-26`/`SPQ-9B` = `Mechanical2D`) and only treat explicit `< 0.999` airborne `LookDownMultiplier` values as PD/MTI hints.
30. **Filter `Kind=Radar` in `tools/scan_radar_catalog.py` & bypass `AN/ARW-77` radio-command pod (`RadarPropagationPatch.ShouldBypassRadar`).**
    - *Invariant:* `sensors.ini` contains non-radar entries (`Kind=ESM` `ARM_Targeting` plus 27 Workshop `Kind=Visual` IRST/EO sensors) that use `Type=Targeting`/`Search`; always reject `raw_kind and raw_kind != "radar"` in the scanner, and bypass `AN/ARW-77` (`Mode=RadioCommand` missile datalink pod) in `ShouldBypassRadar`. Also prefer unflattened `radarSystem.SensorPosition` over caller `sourcePosition` in `GetFcrDetectionRangeScope`.
31. **300 m marine fog boundary layer separate from `CloudTopMeters` rain/snow column (`RadarPropagationMath.EvaluateWeatherAttenuation`).**
    - *Invariant:* Integrate rain/snow attenuation and Pulse rain clutter strictly below `env.CloudTopMeters`, and integrate `K`/`Ka`-band fog attenuation strictly below a separate `300 m` ASL marine fog ceiling so high-altitude paths (`2,500 m` → `2,500 m`) never experience surface fog loss.
32. **Config-gated sea-state undo, clamped Doppler notch floor, and destroyed host radar pruning (`RadarPropagationPatch.ApplyJammingPropagationPatch`, `RadarPropagationMath.EvaluateAirClutterAndNotch`, `RadarStateManager.RemoveUnit`).**
    - *Invariant:* Only undo vanilla's `1 - 0.05 * SeaState` factor when `RadarConfig.EnableSurfaceSeaClutter` is enabled so disabling the setting cleanly restores vanilla sea-state scaling; clamp `effNotchFloor = MathF.Min(bgMult, notchFloor)` so a Doppler notch can never increase range even with aggressive external `LookdownLandScale` / `LookdownSeaScale` overrides; and call `RadarStateManager.RemoveUnit` on `ObjectBase.OnDestroy`/`destroyObject` to prune both target-side and destroyed radar-host `_fcrCoast` entries.
33. **Digit-boundary token matching in `tools/scan_radar_catalog.py:contains_any` & rapid restart guard (`RadarStateManager.CaptureEnvironmentSnapshot`).**
    - *Invariant:* Any catalog token ending in a digit must NOT match when the next character is also a digit (preventing `"apy-1"` → `"AN/APY-10"`, `"sps-55"` → `"SPS-550K"`, `"klc-1"` → `"KLC-18"`), and `CaptureEnvironmentSnapshot` uses `now < _cachedEnvTime - 1e-4` so even sub-half-second mission restarts reset mission state immediately.
