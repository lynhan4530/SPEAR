# SPEAR.Radar — Discovery & Live-Engine Analysis

> **Date:** 2026-12-20  
> **Game Reference:** `.game-ref/Seapower-Scripts/` (`Seapower-Scripts.dll`)  
> **Catalog:** [data/radar_tables/01_Radar_Profiles.csv](../../../data/radar_tables/01_Radar_Profiles.csv) (`1,254` radars: `278` Vanilla, `976` Workshop)  
> **Compatibility Policy:** Zero cross-mod compatibility with *ExtendedGuidance*.

## 1. Live Engine Audit Summary

Inspected files in `.game-ref/Seapower-Scripts/Seapower/` and `SeapowerUI/`:

| File | Current Vanilla Behavior | Key Realism Gap |
| --- | --- | --- |
| `RadarCalculator.cs` | `createRadarEcho` applies flat `1 - 0.05 * SeaState` to `Vessel` and `!IsSubmerged` `Submarine` only (`:129-134`). `GetFCRDetectionRange` applies **no** sea-state penalty (`:157`). `ActiveRadarSeeker.cs:146` calls the 15-param overload directly with no `SensorSystemRadar`. | No sea-state clutter on aircraft/sea-skimmers; submerged periscope submarines (`IsSubmerged && getRaisedMastsCount() > 0`) bypass sea-state penalty completely; capital ships and tiny FACs suffer identical flat sea-state degradation. |
| `SearchRadar.cs` | Sweeps `_rawSensorEchoes`, calls `createRadarEcho` (`:106`) and `ApplyLookdownPenalty` with a single flat `_lookDownMultiplier` (`:107-119`), then emits `0.0001 m` / `0.0001°` / `0.0 m` error tracks on undamaged radars (`:241-267`, `Radar.cs:300-323`). | Same flat look-down penalty over sea and land; no Doppler notch; no multipath or wave shadowing; no rain/snow attenuation; pinpoint 3D tracks even on 2D VHF radars. |
| `FireControlRadar.cs` | Iterates `_associatedTargets` (`:32-79`), checks only `IsDetectableTarget_Unconditional` / `Conditional`, skips `createRadarEcho` completely, and emits zero-error `SensorType.FCR` tracks. | Once locked, FCRs ignore clutter, Doppler notch, multipath, wave shadowing, and weather. |
| `SensorSystemRadar.cs` | `GetRangeInternal` (`:409-463`) flattens `sensorPosition.y = targetObject.transform.position.y` (`:452`) before calling `createRadarEcho`, and multiplies by `_lookDownMultiplier` (`:437`). | Flattening `sensorPosition.y` destroys true grazing angle and look-down geometry. |
| `WeaponSystem.cs` | `CheckTargetIsDetectableByRadar` (`:796-815`) flattens `position.y = target.y`. `FCRDetectionRange` (`:817-883`) re-applies `_lookDownMultiplier` (`:855`). | Four distinct `_lookDownMultiplier` read sites must be neutralized at load without touching `SensorSystemVisual._lookDownMultiplier`. |
| `ObjectBase.cs` | `AltitudeOverClutter` (`:1154-1174`) already subtracts `Constants.WAVE_HEIGHTS[SeaState]` over water. `VisibleAltitude` (`:1576-1590`) returns `0.044642814` unity (~`3.0 m`) for raised submarine masts. | Using `AltitudeOverClutter` for wave shadowing double-subtracts wave height. Must use `transform.position.y - SurfaceHeightInUnity`. |
| `CloudParameters.cs` | `_cloudLayerBaseHeight` defaults to `3000 ft` (`914 m`), `_cloudLayerBlendEndHeight` defaults to `9000 ft` (`2743 m`) (`:81-83`). | Precipitation extends up to `~2.7-3.0 km`, not `1.1 km`. |
| `RadarParameters.cs` | Maps only vanilla frequency strings (`VHF`..`Ka`); unknown Workshop strings become `Frequency = Undefined` and `_waveLength = 0f` (`:104-108`). | Zero wavelength causes `NaN`/`Infinity` in Rayleigh multipath math if unguarded. |
| `Missile.cs` | `CheckRadioConnection` (`:3994`) calls `GetSensorRange` with `IgnoreLookdownPenalty = true`. | In-flight SARH/Command checks must skip target clutter/notch so `SPEAR.Seeker` owns bistatic missile physics cleanly. |
| `MapUnitViewModel.cs` | `GetJammedRadarRangeNm` (`:1731-1793`) calls 12-param `GetFCRDetectionRange` with no target object (`target == null`). | Radar propagation must safely no-op when `CurrentTarget == null`. |
| `SensorSystemsLink.cs` | Calls `radarSystem.CalculateRawSensorContacts()` on a staggered tick (`:199-205`), not every frame. | FCR coast-memory timers must use `GameTime.missionElapsedTime`, never frame counts. |

## 2. Radar Catalog Summary

Scanned via `python tools/scan_radar_catalog.py`:
- **Total:** `1,254` radar profiles (`278` Vanilla, `976` Workshop; `Kind=Radar` strictly filtered)
- **By `AntennaKind`:** `Mechanical2D`: `470`, `Mechanical3D`: `513`, `Pesa`: `106`, `Aesa`: `165`
- **By `SignalClass`:** `NonCoherentPulse`: `477`, `Mti`: `380`, `EarlyPulseDoppler`: `87`, `ModernDigitalPd`: `310`
- **By `ArrayTopology`:** `None`: `983`, `RotatingPhasedArray`: `108`, `FourFaceFixed`: `83`, `SingleFixedFace`: `55`, `ThreeFaceFixed`: `14`, `RepositionableFace`: `4`, `SideLookingEndfire`: `3`, `SideLookingDual`: `2`, `SixFaceFixed`: `2`
- **Capability flags:** `IsSlavedIlluminator`: `3` (`AN/SPG-62` family), `IsMaritimePeriscopeOptimized`: `29`, `IsAwacs`: `39`

## 3. Approved Rollout Roadmap

1. **Phase 1 — Classifier & Propagation Foundation + FCR Coast Hysteresis** *(Complete — live player sign-off 2026-12-20)*
   - Orthogonal `RadarAntennaKind` × `RadarSignalClass` + capability flags (`01_Radar_Profiles.csv` + `radar_profiles.ini` + heuristics).
   - Airborne & shipboard/land look-down clutter + fixed-width clutter-gated MLC Doppler notch.
   - Surface ship & submarine periscope sea clutter (replacing flat `1 - 0.05 * SeaState`).
   - Wavelength- and mast-height-driven Rayleigh multipath + deterministic wave-crest shadowing (strictly over water).
   - Exact range-dependent ITU-R P.838-3 two-way rain/snow/fog attenuation below live cloud top + Pulse rain volume clutter.
   - Class-scaled FCR coast memory (`1.5 / 2.5 / 3.5 s`) on independent FCRs (slaved illuminators follow primary tracker).
   - Diagnostics only (`F10 → SPEAR → Radar` + `Ctrl+Shift+F6` `RadarDebugOverlay`).
2. **Phase 2 — Antenna Scan Loss, Scan Cadence & Elevation Envelope** *(Complete — live player sign-off 2026-12-21)*
   - Fixed planar array off-boresight $\cos^{0.65}\theta$ scan loss across 9 `RadarArrayTopology` classes (with `MountRotatable` and 360° land SAM guards, modular wrap-around `ViewArcs`, and swashplate `RepositionableFace` azimuth limits).
   - Physical sweep cadence (`SearchRadar.SweepPeriod` / `CalculateRawSensorContacts` / `MaxAge` / `PlotHoldWindow` sync) and 1-sweep electronic confirmation (`createRadarEchoes` for PESA/AESA vs. 2-sweep mechanical dishes + EMCON off-transition paint reset).
   - Curved-earth elevation envelope & zenith cone-of-silence (including symmetric ±30° AWACS cone across all combat domains, `+85°` CIWS & FCR tracking, and hard-blind propagation into FCR coast break and `SensorIssue.MaxAlt`).
3. **Phase 3 — Track Uncertainty & Native Stat Cards UI** *(Planned)*
   - Beamwidth/range-resolution angular & range error on `TrackBearing`/`TrackRangeInMeters`, 2D vs. 3D altitude error on `TrackAltitude`, and native sensor panel class badges/cards.
