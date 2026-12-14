# SPEAR.Seeker Phase 1 — Look-Down Clutter, Doppler Notch, Sea-Skimmer Multipath & Wave Shadowing

> **Status:** Design Spec — Pending Implementation Approval (2026-12-14)  
> **Pillar:** `SPEAR.Seeker` (Stage 2 Pillar #6) + Shared `SPEAR.Core` Foundation (reused by Stage 2 `SPEAR.Radar`)  
> **Discovery Basis:** [SEEKER_DISCOVERY_AND_ANALYSIS.md](SEEKER_DISCOVERY_AND_ANALYSIS.md)  
> **Compatibility Policy:** Zero `.ini` overrides · Automatic Vanilla + Workshop support · **No *ExtendedGuidance* support** · Independent ON/OFF toggle with zero overhead when disabled.

---

## 1. Goals & Non-Goals

### Phase 1 Goals
1. **Shared `SPEAR.Core` Foundation (Reusable by `SPEAR.Radar`):**
   - `EnvironmentSnapshot` (captured once per physics tick: `SeaState`, WMO significant wave height $H_s$, RMS roughness $\sigma_h$, precipitation/fog/clouds, sunlight, mission time).
   - `RfPropagationMath` (pure zero-GC spherical-earth look-down geometry, monostatic & bistatic Doppler notch math, Rayleigh sea-surface multipath lobing & elevation glint, deterministic wave-crest shadowing).
   - Expanded `SensorCatalog` + `RfSeekerClassifier` (`RfSeekerGeneration`, `AntennaKind`, `RfBand`, `RfSeekerProfile`) classifying all Vanilla & Workshop RF missiles (`ARH`, `SARH`, `RadioCommand`) even when `SPEAR.EW` is disabled.
2. **RF Seeker Look-Down Clutter & Doppler Notch:**
   - Apply land/sea look-down clutter and Mainlobe Clutter (MLC) Doppler notching to airborne targets (`isAirTarget()`) across `ActiveRadarSeeker`, `SemiActiveRadarSeeker` (bistatic illuminator + seeker geometry, including `SPEAR.CEC` Forward-Pass consorts), and `RadioCommand` target illumination.
   - Surface targets (`Vessel`, surfaced `Submarine`, `LandUnit`) are **never** Doppler-notched (anti-ship seekers detect slow ships via non-Doppler sea-clutter CFAR).
   - Look-up engagements (target above radar horizon against clear sky) incur **zero** look-down clutter and **zero** Doppler notch.
3. **Sea-Skimmer Multipath & Wave-Crest Shadowing:**
   - Apply grazing-angle Rayleigh specular multipath fading, elevation glint, and diffuse rough-sea clutter to low-altitude airborne targets over water (`Missile`, `Aircraft`, `Helicopter`), scaling realistically with `SeaState`, radar wavelength/band, grazing angle $\psi$, and seeker generation.
   - Diving / high-angle interceptors physically escape the low-grazing multipath zone.
   - Apply deterministic, zero-GC wave-crest shadowing duty-cycle in `SeaState >= 3` when sea-skimmers fly close to wave tops ($h_t \lesssim 2.5\,H_s$).
4. **Full Replacement of Vanilla's Static Low-Altitude Intercept Penalty:**
   - In `Utils.GetInterceptionChance`, replace vanilla's static low-altitude `AltitudeOverClutter` dice penalty for RF missiles with `SPEAR.Seeker`'s physics-computed `SeekerClutter` & `SeekerMultipath` hit-retention factors, while keeping `MaxAlt` ceiling, `IsPoppingUp` maneuver penalty, size, speed, `SamDefenceBonus`, and difficulty intact.
   - Record transparent `SeekerClutter` / `SeekerMultipath` keys in the native `factors` dictionary so Sea Power's combat log reports the exact physics impact.
5. **Native UI Integration & F10 Diagnostics:**
   - Enrich Sea Power's native `SeekerStatusViewModel` header with seeker tier badge and live degradation tags (`LOOK-DOWN`, `NOTCH`, `MULTIPATH`, `WAVE SHADOW`).
   - Register `Seeker` as a first-class toggleable pillar in `F10 → SPEAR` (`Ctrl+Shift+F8`) with a dedicated zero-GC `SeekerDebugOverlay` (ImGui Window ID `8946`, `Ctrl+Shift+F7`).

### Explicit Non-Goals (Deferred to Later Phases)
- **Phase 2:** `TVSeeker` optical contrast & gimbal, `LaserSeeker` / `SensorSystemLaserDesignator` cloud/fog/rain extinction, ASuW/Land `IRSeeker` thermal-contrast coordination with `SPEAR.IR`, missing `AntiCountermeasuresBonus` normalization.
- **Phase 3:** Mechanical antenna dish slew/scan lag, INS mid-course drift & custom coast/reacquire state machine, non-`MissileGroup` salvo target distribution.
- **Phase 4:** Physical expanding chaff clouds unified with `SPEAR.EW` (`ChaffSynergyPatch` stays owned by `SPEAR.EW` during Phases 1–3).
- **Never:** No *ExtendedGuidance* cross-mod compatibility; no modifications to vanilla/Workshop `.ini` files; no interference with `IRSeeker`, `RadiationSeeker` (already covered by `SPEAR.EW` `CounterArmPatch`), or torpedo sonar/wake seekers.

---

## 2. Physics & Mathematical Specification (Pure `SPEAR.Core`)

### 2.1 Constants & Sea-State Table
Matches live `Seapower-Scripts.dll` unit conversions exactly:
- `MetersPerUnity = 67.200066f`, `UnityPerMeter = 0.0148809375f`
- `UnityPerNmi = 27.559496f`, `NmiPerUnity = 0.036285132f`
- `KnotsPerMps = 1.9438445f`
- `EarthRadiusRadarUnity = 126408.77f` ($4/3\,R_{\text{earth}}$), `EarthRadiusVisualUnity = 94806.586f` ($R_{\text{earth}}$)

WMO Significant Wave Height $H_s$ (m), RMS surface roughness $\sigma_h = H_s / 4$ (m), and Peak Swell Period $T_p$ (s):

| SeaState | $H_s$ (m) | $\sigma_h$ (m) | $T_p$ (s) |
|---:|---:|---:|---:|
| 0 | `0.00` | `0.000` | `2.0` |
| 1 | `0.10` | `0.025` | `3.0` |
| 2 | `0.30` | `0.075` | `3.8` |
| 3 | `0.85` | `0.2125` | `4.8` |
| 4 | `1.85` | `0.4625` | `6.2` |
| 5 | `3.25` | `0.8125` | `7.8` |
| 6 | `5.00` | `1.250` | `9.2` |
| 7 | `7.50` | `1.875` | `11.0` |
| 8 | `11.50` | `2.875` | `13.0` |
| 9+ | `14.00` | `3.500` | `14.5` |

### 2.2 RF Seeker Generation Profiles (`RfSeekerProfile`)

| `RfSeekerGeneration` | `AntennaKind` | `HasDoppler` | Notch Half-Width (kt) | Look-Down Sea Base (SS0 → SS6) | Look-Down Land Base | Notch Floor (Sea / Land) | Multipath Max Grazing ($\psi_{\max}$ at X-band) | Multipath Resistance |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| `ConicalScan` | `Mechanical` | `false` | `0` | `0.70 → 0.34` | `0.28` | `0.34 / 0.28` | `4.0°` | `0.05` |
| `EarlyMonopulsePd` | `Mechanical` | `true` | `75` | `0.88 → 0.68` | `0.62` | `0.22 / 0.15` | `3.2°` | `0.30` |
| `ModernMonopulsePd` | `Mechanical` | `true` | `42` | `0.95 → 0.82` | `0.78` | `0.32 / 0.24` | `2.2°` | `0.62` |
| `AesaDigital` | `ElectronicallySteered` | `true` | `24` | `0.98 → 0.90` | `0.88` | `0.45 / 0.35` | `1.5°` | `0.85` |

> **Gameplay Estimate Note:** Exact classified seeker notch widths and clutter suppression figures are unavailable in open sources; the tier progression above is an explicit gameplay estimate grounded in open-source Pulse-Doppler/STAP principles (Skolnik, *Radar Handbook*; Stimson, *Introduction to Airborne Radar*).

### 2.3 Look-Down Geometry & Doppler Notch Formula
1. **Spherical-earth look-down (`IsInLookDown`):**
   - `h_s = max(0, sensorAltU - terrainAltU)`
   - `horizonDip = sqrt(2 * h_s / EarthRadiusRadarUnity)`
   - `depression = atan2(sensorAltU - targetVisibleAltU, max(horizDistU, 1e-4f)) + horizDistU / (2 * EarthRadiusRadarUnity)`
   - `inLookdown = (h_s > 0f) && (depression > horizonDip)`
   - *Low-altitude grazing-clutter blend:* When an airborne target has `targetAltOverClutterM < 150 m` and the sensor is at or above the target (`sensorAltU >= targetVisibleAltU - 0.15f`), smoothly ramp a clutter background factor `lowAltBlend` (`1.0` at `<= 40 m` tapering to `0.0` at `150 m`) so sea-skimmers viewed near-horizontally over rough sea/land still enter the clutter model smoothly.
2. **Ground-referenced radial velocity:**
   - **Monostatic (`ARH`):** $v_{\text{rad}} = \vec{v}_{\text{target}} \cdot \hat{u}_{S \to T}$ (m/s → kt).
   - **Bistatic (`SARH`):** $v_{\text{rad}} = 0.5 \cdot \vec{v}_{\text{target}} \cdot (\hat{u}_{I \to T} + \hat{u}_{S \to T})$ (m/s → kt).
   - **Opening / tail-chase factor:** For `EarlyMonopulsePd` only, when target is opening/receding relative to the missile (`Dot(v_target - v_missile, u_los) > 0` and target moving away from seeker), widen effective notch half-width by `1.20x` and multiply look-down range by `0.88x` (representing HPRF tail-chase sensitivity loss).
3. **Smooth MLC Notch Depth (`NotchDepth01`):**
   - Let $w = \text{NotchHalfWidthKt}$ and $u = |v_{\text{rad,kt}}| / w$.
   - For $u \ge 1.35$: `NotchDepth01 = 0`.
   - For $u < 1.35$: smooth raised-cosine bell:
     $$\text{NotchDepth01} = \begin{cases} 1, & u \le 0.35 \\ 0.5 \cdot \big(1 + \cos(\pi \cdot \frac{u - 0.35}{1.0})\big), & 0.35 < u < 1.35 \end{cases}$$
   - `IsNotched = (profile.HasDoppler && effectiveClutterWeight > 0.25f && NotchDepth01 >= 0.55f)`.
4. **Effective Look-Down Range Multiplier:**
   - Sea-state clutter interpolation: `seaFactor = Lerp(SeaBaseSS0, SeaBaseSS6, Clamp01(seaState / 6f))` (extrapolating gently down to `SeaBaseSS6 - 0.08` for SS7–9).
   - Background base multiplier: `bgMult = isOverLand ? LandBase : seaFactor`.
   - With Doppler notch: `notchMult = Lerp(bgMult, isOverLand ? NotchFloorLand : NotchFloorSea, NotchDepth01)`.
   - Blended by `effectiveClutterWeight` (`1.0` in full look-down, `lowAltBlend` in near-horizontal low-alt, `0.0` in look-up):
     $$\text{RangeMultiplier} = \text{Lerp}(1.0,\; \text{notchMult},\; \text{effectiveClutterWeight})$$

### 2.4 Sea-Skimmer Multipath & Wave-Crest Shadowing Formula
Applies **only** when `!isOverLand && targetIsAirborne && targetAltM <= 120f` (with smooth taper from `60 m` to `120 m`):
1. **Specular grazing angle:**
   $$\psi_{\text{spec}} = \max\!\left(0,\; \operatorname{atan2}(h_{s,m} + h_{t,m},\; d_{\text{horiz},m}) - \frac{d_{\text{horiz},m}}{2 R_{\text{eff},m}}\right)$$
   Wavelength-scaled multipath ceiling: $\psi_{\max} = \psi_{\max,\text{X}} \cdot \text{clamp}\big((\lambda / 0.03)^{0.35},\; 0.65,\; 1.65\big)$.
   Grazing envelope: $E_\psi = \text{clamp01}\big(1 - \psi_{\text{spec}} / \psi_{\max}\big) \cdot \text{altTaper}(h_{t,m})$.
2. **Rayleigh roughness & specular reflection coefficient:**
   $$g = \frac{4\pi\,\sigma_h\,\sin(\max(\psi_{\text{spec}}, 0.001))}{\max(\lambda, 0.005)}, \qquad \rho_s = e^{-0.5\,g^2}$$
3. **Lloyd's Mirror fade + diffuse sea-clutter trade-off:**
   - Path difference phase $\phi = \frac{4\pi\,h_{s,m}\,h_{t,m}}{\max(\lambda, 0.005)\,\max(d_{\text{horiz},m}, 50)} + \pi$.
   - Coherent destructive dip (only when $\cos\phi < 0$): $\text{specFade} = 1 - \rho_s \cdot (-\cos\phi) \cdot E_\psi \cdot (1 - R_{\text{mp}}) \cdot 0.55$.
   - Diffuse low-grazing clutter fade (grows as $1 - \rho_s$ in rough seas): $\text{diffFade} = 1 - (1 - \rho_s) \cdot E_\psi \cdot \text{clamp01}(H_s / 6.0) \cdot (1 - R_{\text{mp}} \cdot 0.7) \cdot 0.45$.
   - `SignalFadeMultiplier = Clamp(specFade * diffFade, 0.20f, 1.0f)`.
   - `ElevationGlintMeters = E_\psi * (0.35 + 0.65 * rho_s) * (1 - R_mp) * Min(h_t, 25.0) * 0.65` (capped at `20 m`).
4. **Deterministic Wave-Crest Shadowing (`SeaState >= 3`):**
   - Active when `SeaState >= 3`, `h_t < 2.5f * H_s + 2.0f`, and `psi_deg < 3.5f`:
     - `heightRatio = Clamp01(1f - h_t / (2.5f * H_s + 2.0f))`
     - `angleRatio = Clamp01(1f - psi_deg / 3.5f)`
     - `seaFactor = Clamp01((SeaState - 2f) / 4f)`
     - `dutyCycle = Clamp(heightRatio * angleRatio * seaFactor * 0.60f, 0f, 0.60f)`
   - Deterministic phase: `phase = Frac(missionTime / T_p + Hash01(missileUid, targetUid))`.
   - `IsWaveShadowed = (dutyCycle > 0.05f && phase < dutyCycle)`.
5. **Terminal Hit Retention (Replacing Vanilla Static `AltitudeOverClutter` Penalty):**
   - Combines live multipath glint/fade, wave-shadow risk, and active look-down/notch degradation at the intercept geometry into `EffectiveHitRetention ∈ [0.15, 1.0]`:
     - In clear look-up or high-angle dive ($\psi > \psi_{\max}$, no clutter/notch): `EffectiveHitRetention = 1.0f`.
     - Against a `10 m` sea-skimmer at shallow grazing angle:
       - `ConicalScan` in SS2–5: `~0.35–0.50`
       - `EarlyMonopulsePd` in SS2–5: `~0.55–0.70`
       - `ModernMonopulsePd` in SS2–5: `~0.78–0.88`
       - `AesaDigital` in SS2–5: `~0.90–0.96`
     - If target is actively inside the seeker's Doppler notch or wave-shadowed at intercept evaluation: additional retention penalty (`× 0.55–0.75` for notched, `× 0.65` for wave-shadowed, floored at `0.15f`).

---

## 3. Architecture & File Layout

### New / Extended Files in `SPEAR.Core` (Zero Unity/SeaPower Dependencies)
- `src/SPEAR.Core/EnvironmentSnapshot.cs` — `CloudCoverKind`, `EnvironmentSnapshot`, `SeaStateTable`, unit constants.
- `src/SPEAR.Core/RfSeekerProfile.cs` — `RfSeekerGeneration`, `RfBand`, `RfSeekerProfile`, `RfSeekerClassifier` (CSV row loader + pattern/INI heuristics).
- `src/SPEAR.Core/RfPropagationMath.cs` — `LookdownResult`, `LookdownClutterEval`, `MultipathEval`, `RfSeekerEvalResult`, and pure zero-GC physics functions.
- `src/SPEAR.Core/SensorCatalog.cs` — extend existing catalog to store `RfSeekerProfile` alongside `AntennaKind` (preserving existing API 100% backwards-compatible!).

### New Pillar Source Folder `src/SPEAR.Seeker/`
- `src/SPEAR.Seeker/SeekerPlugin.cs` — `InitializeCore(ManualLogSource, ConfigFile)` & `Shutdown()`, loads embedded missile table into `SPEAR.Core.SensorCatalog`, installs Harmony patches via `PillarHooks`.
- `src/SPEAR.Seeker/SeekerConfig.cs` — `[Seeker.*]` config entries (`EnableLookdownAndDoppler`, `EnableSeaSkimmerMultipath`, `EnableWaveShadowing`, `ReplaceStaticLowAltPenalty`, `EnableNativeSeekerUiBadges`, `VerboseLogging`).
- `src/SPEAR.Seeker/State/SeekerStateManager.cs` — per-tick `EnvironmentSnapshot` capture, pooled zero-GC `SeekerTelemetryRecord` keyed by `Missile.UniqueID`, `[ThreadStatic]` evaluation context for `ActiveRadarSeeker` and `GetInterceptionChance`, and telemetry counters.
- `src/SPEAR.Seeker/Patches/SeekerClassificationPatch.cs` — Postfix on `AmmunitionParameters.loadWeaponParameters(IniHandler)` populating `SPEAR.Core.SensorCatalog`.
- `src/SPEAR.Seeker/Patches/ActiveSeekerPropagationPatch.cs` — Prefix/Postfix/Finalizer on `ActiveRadarSeeker.searchForTarget` + Postfix on `RadarCalculator.createRadarEcho`.
- `src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs` — Prefix on `SemiActiveRadarSeeker.TryToLockOnTarget` (bistatic look-down/Doppler/multipath/wave-shadow) + Postfix on `Missile.CheckRadioConnection` (restoring look-down clutter & multipath on FCR → target leg for SARH & RadioCommand).
- `src/SPEAR.Seeker/Patches/InterceptionCalibrationPatch.cs` — Prefix/Postfix/Finalizer on `Utils.GetInterceptionChance` replacing vanilla's static low-altitude `AltitudeOverClutter` penalty with live `SeekerClutter` & `SeekerMultipath` retention.
- `src/SPEAR.Seeker/Patches/SeekerLifecycleAndUiPatch.cs` — `WeaponBase.destroyObject` cleanup + `SeekerStatusViewModel.RefreshHeader` Postfix adding generation and live degradation badges.
- `src/SPEAR.Seeker/UI/SeekerDebugOverlay.cs` — F10 ImGui diagnostics window (Window ID `8946`, `Ctrl+Shift+F7`).

### Host Integration in `src/SPEAR.Game/`
- `src/SPEAR.Game/SPEAR.Game.csproj` — include `../SPEAR.Seeker/**/*.cs`.
- `src/SPEAR.Game/SpearPlugin.cs` — add `_seekerEnabled = BindPillar("Seeker")`, start `SeekerPlugin` cleanly in `StartPillarsAfterLoaders`, call `SeekerPlugin.Shutdown()` in `OnDestroy`, keep legacy `EnablePrototype` compatibility cleanly bridged/retired.
- `src/SPEAR.Game/PillarMenu.cs` — add `DrawPillar(_seekerEnabled, SeekerDebugOverlay.ToggleOpen)` in `DrawSettings`.

### Offline Test Suites
- `tests/SPEAR.Core.Tests/Program.cs` — unit, physics monotonicity, boundary, and **0-byte GC** checks for `EnvironmentSnapshot`, `RfSeekerClassifier`, `SensorCatalog`, and `RfPropagationMath`.
- `tests/SPEAR.Seeker.Tests/` — dedicated `.NET 8` calibration suite validating all 4 seeker generations across look-up, look-down sea/land, monostatic/bistatic Doppler notch, calm vs. rough sea multipath, high-angle dive escape, wave-crest shadowing duty cycles, CSV classification coverage (`missile_eccm_profiles.csv`), and **0-byte GC** steady-state benchmarks.
- `scripts/test-offline.ps1` — add `'Seeker'` to the pillar test loop.

---

## 4. Verification Plan
1. **Offline Verification (every task + final):** `.\scripts\test-offline.ps1` (Core + Seeker + IR + EW + CEC + QA contract + Python regression tests).
2. **Release Build & Package Check:** `.\scripts\build-package.ps1` verifying clean `SPEAR.Game.dll` build and zero packaging regressions.
3. **Batched Live QA (after Phase 1 implementation is complete):** Add a dedicated `SPEAR-Seeker-01` mission/QA case testing:
   - Fighter beaming in look-down over sea/land (Doppler notch triggers on Early/Modern PD vs. minimal impact on AESA; no notch in look-up).
   - Sea-skimming Exocet/Harpoon in Sea State 1 vs. Sea State 6 against Cold War SARH vs. modern ARH/diving SAM (multipath & wave-shadowing telemetry visible in native `SeekerStatusViewModel` + F10 overlay + combat log `SeekerMultipath` factor).
   - Toggle `[Seeker] Enabled = false` verification (zero patches, vanilla behavior restored).
