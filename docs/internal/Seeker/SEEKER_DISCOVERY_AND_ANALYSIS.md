# Seeker Discovery & Live-Engine Analysis (`SPEAR.Seeker`)

> **Status:** Discovery Complete — Pre-Design Audit (2026-12-14)  
> **Target Pillar:** `SPEAR.Seeker` (Stage 2 Pillar #6, paired with `SPEAR.Radar` on `SPEAR.Core`)  
> **Target Game:** *Sea Power: Naval Combat in the Missile Age* (`Seapower-Scripts.dll`, Unity 2022.3 Mono, `.NET Standard 2.1`, BepInEx 5.4.21, Harmony 2.2)  
> **Compatibility Policy:** Zero `.ini` overrides · Native Vanilla + Workshop auto-classification · **No *ExtendedGuidance* cross-mod support** (develop and verify cleanly without EG).

---

## 1. Executive Summary

A live decompilation audit of `Seapower-Scripts.dll` (25 seeker, missile, radar, weather, ocean, chaff, and UI classes) plus a full inventory scan of **104 Vanilla + Workshop `ammunition/` directories (2,643 `.ini` files, 1,163 guided missiles and bombs)** reveals why vanilla *Sea Power* seekers feel flat and arcade-like—especially in **look-down/clutter engagements** and **sea-skimmer defense**, as well as across **EO/TV, Laser, and ASuW/IIR** weapons:

1. **Zero Seeker Look-Down Clutter & Zero Doppler Notch (Priority Goal #1):**
   - `ActiveRadarSeeker.searchForTarget()` calls `RadarCalculator.createRadarEcho()` and **never evaluates look-down geometry**, **never calls `RadarCalculator.ApplyLookdownPenalty`**, **never computes radial closing velocity / Doppler shift**, and **never distinguishes Pulse vs. Monopulse/PD vs. AESA**.
   - `SemiActiveRadarSeeker.TryToLockOnTarget()` **never even calls `RadarCalculator.createRadarEcho`**—it fabricates a guaranteed synthetic `SensorEcho` whenever `isDetectable()` and FOV pass. Worse, `Missile.CheckRadioConnection()` explicitly passes **`IgnoreLookdownPenalty = true`** when querying the launcher's FCR range for `SARH`, `Datalink`, and `RadioCommand` missiles!
2. **Zero Sea-Skimmer Multipath & Zero Wave-Crest Shadowing (Priority Goal #2):**
   - `RadarCalculator.createRadarEcho()` only applies a flat `1 - 0.05 * SeaState` penalty to `Vessel` and surfaced `Submarine` contacts when `SeaState > 1`. Airborne sea-skimming missiles (`237` audited weapons with `SeaSkimmingAlt <= 150 ft`) and low-flying aircraft/helicopters take **zero sea-state clutter, zero grazing-angle multipath fading/glint, and zero wave-crest occlusion**.
   - Vanilla only approximates low-altitude defense via a static `AltitudeOverClutter < _attackAltitudesInUnity.x` probability multiplier inside `Utils.GetInterceptionChance()`, completely blind to `SeaState`, radar wavelength/band, grazing angle, and seeker generation.
3. **Complete Non-RF Seeker Gaps (TV / EO Contrast, Laser, IR/IIR):**
   - **`TVSeeker` (`42` weapons):** Applies vanilla `CalculateVisualRange` (day/night/clouds/rain/fog/snow), but has **zero gimbal tracking** (locks strictly to nose `transform.forward`), **zero target-to-background optical contrast model** (no sky vs. sea vs. land contrast, haze/glare, or contrast lock threshold), and `42/42` omit `SeekerGimbalFOV`.
   - **`LaserSeeker` (`78` weapons):** `SensorSystemLaserDesignator.TryDesignateTargetWithLaser()` checks range, visual horizon, `_nightCapable`, FOV, and a collider raycast—but **completely ignores clouds, fog, rain, snow, and sea spray**! A designator at 30,000 ft shines straight through solid overcast and dense fog. `LaserSeeker` also has no gimbal tracking.
   - **`IRSeeker` (`306` weapons — AAW IR/IIR + ASuW/Land IIR):** `SPEAR.IR` already owns air-target thermal physics, weather attenuation, air-target sky/sea/land clutter, flare IRCCM, uncaged rail lock, and Chase-the-Sun spoofing—**but** ASuW/Land thermal-contrast IIR weapons (Penguin, AGM-65D/F, NSM/RGM-184A, JSM, YJ-83KH, Kh-38MT, GBU-15) still bypass `SPEAR.IR`'s air-target seeker range calibration, and **`60` IR munitions** omit `AntiCountermeasuresBonus` (defaulting to `1.0` = 100% countermeasure immunity).
4. **Other Verified RF Seeker & Countermeasure Gaps (Later Phases):**
   - **Instant antenna snap** in `ActiveRadarSeeker` (no mechanical slew rate or scan lag; `394 / 429` ARH missiles omit `SeekerGimbalFOV`).
   - **`AntiCountermeasuresBonus = 1f` default immunity trap** (`AmmunitionParameters.cs:2070`) silently makes `33` RF missiles (including `40N6`, `48N6E3`, `9M96E`, `PL-12`, `PL-15`, `SIAW`) and `60` IR munitions 100% immune to chaff/flares.
   - **Static binary chaff coin-flip** (`ChaffCloud` is a static `7u` sphere collider with a 35 s cooldown roll in `SeekerBase.CheckCountermeasureLock`; no expanding RCS bloom or radar-cell competition).
   - **Native Seeker UI already exists:** `SeapowerUI.ViewModels.SeekerStatusViewModel` and `SeekerViewModel` already render live seeker state, contacts, and map cones—giving `SPEAR.Seeker` a native UI hook without duplicating ImGui windows.

---

## 2. Live Engine Audit (`Seapower-Scripts.dll`)

### 2.1 Complete Seeker Class Hierarchy

Sea Power defines **10 concrete subclasses** of `SeaPower.SeekerBase` (6 air/surface + 4 underwater/torpedo):

| Class | `GuidanceType` Enum | Vanilla Target Acquisition Path | Key Verified Limitations |
|---|---|---|---|
| `ActiveRadarSeeker` | `ActiveRadarHoming` (`3`) | `RadarCalculator.createRadarEcho` → `RCS / r^4` ranking → `CheckCountermeasureLock` | No look-down clutter, no Doppler notch, no multipath/waves, instant gimbal snap, hardcoded 2 s memory, no salvo spread outside `MissileGroup`. |
| `SemiActiveRadarSeeker` | `SemiActiveRadarHoming` (`2`) | `Missile.CheckRadioConnection` (FCR range + raycast) → `TryToLockOnTarget` (synthetic echo) | **Never calls `createRadarEcho`**, `CheckRadioConnection` forces **`IgnoreLookdownPenalty = true`**, no bistatic clutter/notch/multipath, chaff only triggers if raycast physically intersects chaff sphere. |
| `RadiationSeeker` | `AntiRadiationHoming` (`4`) | `RadarCalculator.getSignalStrength` (one-way Friis ESM) | Vanilla only checks `CurrentIntendedTargetObject` unless `TargetRequired=False`. *Note: `SPEAR.EW` (`CounterArmPatch`) already implements 3-gen ARM blinking/INS/MMW.* |
| `SeekerBase` (`None` + `RadioCommand`) | `None` (`0`) + MCC `RadioCommand` (`1`) | `Missile.CheckRadioConnection` + `RadioCommandTargetIllumination` | `CheckRadioConnection` forces `IgnoreLookdownPenalty = true` for missile tracking; `RadioCommandTargetIllumination` checks FCR `GetSensorRange` without Doppler notch or sea-skimmer multipath. |
| `TVSeeker` | `TVHoming` (`6`) | `SensorUtils.CalculateVisualRange(..., _nightVisionLevel) * _zoom` → `calculateTargetReflectionValue(_visibilityFromFront..1)` | No gimbal tracking (raw nose `forward`), no background/optical contrast model, no haze/glare/smoke degradation, `_keepTarget = true` hardcoded. |
| `LaserSeeker` | `LaserHoming` (`5`) | `SensorSystemLaserDesignator.HasLaserDesignationSucceeded` → synthetic `_rcs = 10000 / r^2` | **Zero cloud/fog/rain/snow attenuation** in `SensorSystemLaserDesignator`, no gimbal tracking, no atmospheric laser extinction. |
| `IRSeeker` | `IRHoming` (`1`) | `CalculateIRScalingFactor` (launch-pos bug) → `CalculateTargetIRValue` → `CheckCountermeasureLock` | Air-target physics already overhauled by `SPEAR.IR`; ASuW/Land IIR thermal contrast, gimbal slew, and `60` missing `AntiCountermeasuresBonus` defaults remain open. |
| `ActiveSonarSeeker` / `PassiveSonarSeeker` / `ActivePassiveSonarSeeker` / `WakeSeeker` | `7`, `8`, `10`, `9` | Underwater torpedo seekers | Out of scope for `SPEAR.Seeker` (torpedo/ASW domain). |

---

### 2.2 Deep Dive: Look-Down Clutter & Doppler Notch (Goal #1)

#### What Vanilla Currently Does
1. **Search Radars (`SearchRadar.cs:101-119`, `SensorSystem.cs:1108-1121`):**
   - `SearchRadar` calls `SensorSystem.IsInLookDown(sensorPosition, targetObj, visual: false)`, which uses clean spherical-earth geometry:
     ```csharp
     float terrainAlt = Utils.TerrainAltForHorizon(_baseObject, targetObj);
     float h_s = sensorPosition.y - terrainAlt;
     if (h_s <= 0f) return false;
     float R_eff = visual ? 94806.586f : 126408.77f; // R_earth or 4/3 R_earth in Unity units (1u = 67.200066 m)
     float horizonDipRad = Mathf.Sqrt(2f * h_s / R_eff);
     float d_horiz = Vector2.Distance(sensorXZ, targetXZ);
     return Mathf.Atan2(sensorPosition.y - targetObj.VisibleAltitude, d_horiz) + d_horiz / (2f * R_eff) > horizonDipRad;
     ```
   - When true, `SearchRadar` applies a flat scalar `_lookDownMultiplier` via `RadarCalculator.ApplyLookdownPenalty(echo, ...)`.
   - **No radial velocity / Doppler calculation exists anywhere in `Radar`, `SearchRadar`, `FireControlRadar`, or any `SeekerBase` subclass.**
2. **Active Radar Seekers (`ActiveRadarSeeker.cs:144-167`):**
   - Calls `RadarCalculator.createRadarEcho(...)` directly and **never checks `IsInLookDown` or `ApplyLookdownPenalty`**.
   - Look-down clutter against sea or land terrain behind an airborne target is **literally zero**.
3. **SARH & Command-Guided Missiles (`SemiActiveRadarSeeker.cs:154-180`, `Missile.cs:3994-4003`):**
   - `Missile.CheckRadioConnection()` explicitly disables look-down clutter on the guiding radar:
     ```csharp
     EstimatedSensorRangeData sensorRange = _launchPlatform.GetSensorRange(objectBase, new Ammunition(_ap), new SensorRangeOptions
     {
         IgnoreLookdownPenalty = true
     });
     ```
   - `SemiActiveRadarSeeker.TryToLockOnTarget()` bypasses `RadarCalculator.createRadarEcho()` altogether and synthesizes a full-strength echo whenever `isDetectable()` and FOV pass.
4. **What Real-World Look-Down / Doppler Notch Physics Requires (Shared with `SPEAR.Radar`):**
   - **Look-down geometry:** Determine whether the seeker-to-target LOS intercepts sea or land behind the target (`IsInLookDown` using `4/3 R_earth`, plus land vs. water discrimination via `target.TerrainHeightInUnity > 0f` or terrain ray/sample along the look-down projection, and depression/grazing angle $\psi$).
   - **Clutter background strength:** Land clutter $\sigma_0^{\text{land}}$ is substantially stronger than sea clutter $\sigma_0^{\text{sea}}(\text{SeaState}, \psi, \lambda)$, which in turn scales strongly with `SeaState` and steeper grazing angles $\psi$.
   - **Doppler velocity & Mainlobe Clutter (MLC) notch:**
     - **Monostatic (`ARH`):** The stationary sea/land clutter patch illuminated in the seeker's mainlobe directly behind the target has apparent closing velocity $v_{\text{MLC}} = -\vec{v}_{\text{missile}} \cdot \hat{u}_{\text{los}}$; the target's closing velocity is $v_c = (\vec{v}_{\text{target}} - \vec{v}_{\text{missile}}) \cdot \hat{u}_{\text{los}}$. Therefore the **Doppler separation from Mainlobe Clutter** is simply the target's **ground-referenced radial velocity**:
       $$v_{\text{rad}} = \vec{v}_{\text{target}} \cdot \hat{u}_{\text{los}}$$
       When the target turns beam-on ($\approx 90^\circ$ aspect, $|v_{\text{rad}}| \to 0$) while in look-down, its return merges directly into the Mainlobe Clutter notch!
     - **Bistatic (`SARH`):** The CW/PD illuminator at $\vec{p}_I$ and seeker at $\vec{p}_S$ see combined bistatic Doppler proportional to:
       $$v_{\text{rad,bistatic}} = \frac{1}{2}\,\vec{v}_{\text{target}} \cdot \left(\hat{u}_{I \to T} + \hat{u}_{S \to T}\right)$$
       Both the illuminator-to-target look-down clutter and seeker-to-target look-down clutter matter (and notice how an off-axis `SPEAR.CEC` Forward-Pass illuminator shifts the bistatic notch angle!).
   - **Seeker generation differentiation (auto-classified via `SPEAR.Core`):**
     - **Conical-Scan / Early Pulse (no PD/CW):** Severe look-down range degradation over sea and especially land *at all aspects* (cannot separate moving target from ground clutter by Doppler); cannot hold low-altitude targets against land clutter.
     - **CW / Early Pulse-Doppler / Early Monopulse (e.g., AIM-7E/F, AIM-54A, R-24R, SM-1):** Good look-down rejection against closing/opening targets, **wide Doppler notch** (e.g., $\pm 60\text{–}90\text{ kt}$ radial velocity) plus weaker rear-aspect tail-chase sensitivity (low-PRF/HPRF blind zone).
     - **Modern Monopulse PD / MPRF (e.g., AIM-120B/C, R-77, Aster, SM-2 Blk IIIB/IV, ESSM):** Strong sea/land clutter rejection, **narrower notch** (e.g., $\pm 35\text{–}50\text{ kt}$), agile PRF switching reduces tail-chase penalty.
     - **AESA / Modern Digital Multi-Mode (e.g., AIM-120D, PL-15/16, Meteor, SM-6, HQ-9B/C):** Superior STAP/clutter suppression, **very tight notch** (e.g., $\pm 20\text{–}30\text{ kt}$), rapid coast-and-reacquire through transient notch crossings.
   - **Important distinction — Surface targets (`Vessel` / `LandUnit`):** Anti-ship (`ASuW`) and land-attack RF seekers intentionally detect **low-velocity** vessels/land targets via **non-Doppler / sea-clutter-CFAR / ISAR** modes—they must **NOT** be notched by a 20-kt ship! Doppler notch applies to **airborne targets (`isAirTarget()`)** viewed in look-down; surface targets instead face **sea-state clutter** (scaling with `SeaState`, target RCS, and seeker generation/band).

---

### 2.3 Deep Dive: Sea-Skimmer Multipath & Wave-Crest Shadowing (Goal #2)

#### What Vanilla Currently Does
1. **`RadarCalculator.createRadarEcho()` (`RadarCalculator.cs:129-134`):**
   ```csharp
   if (Singleton<Environment>.Instance.SeaState > 1 &&
       (potentialContact is Vessel || (potentialContact is Submarine && !(potentialContact as Submarine).IsSubmerged.Value)))
   {
       float num2 = 0.05f;
       float num3 = 1f - num2 * (float)Singleton<Environment>.Instance.SeaState;
       num *= num3;
   }
   ```
   - `Missile`, `Aircraft`, and `Helicopter` are completely excluded.
2. **`Utils.GetInterceptionChance()` (`Utils.cs:2781-2804`):**
   - Applies a static `AltitudeOverClutter` penalty against `ap._attackAltitudesInUnity.x` (independent of `SeaState`, frequency band, grazing angle, or seeker class).
   - **Double-penalty caution:** When `SPEAR.Seeker` models real multipath track-error/fading and wave-crest shadowing on SAM/AAM seekers engaging sea-skimmers, we must keep `Utils.GetInterceptionChance`'s static low-altitude penalty calibrated so sea-skimmers aren't unfairly double-nerfed.
3. **Available Engine Environment & Ocean Inputs (`Environment.cs`, `OceanManager.cs`, `MeasureWaveHeight.cs`):**
   - `Singleton<Environment>.Instance.SeaState` (`int`, 0–9+ WMO/Douglas sea state) — instant zero-GC property.
   - `Singleton<Environment>.Instance.IsRaining`, `IsSnowing`, `IsFog`, `CloudsCoverage`.
   - `Ocean.Instance.QueryWaves(x, z)` exists (Ceto FFT mesh), **but** depends on visual `OceanDetail` quality settings and runs CPU FFT lookups. For deterministic, zero-GC, quality-independent simulation, `SPEAR.Core` should map `SeaState` to standard **WMO significant wave height $H_s$** (and RMS surface roughness $\sigma_h = H_s / 4$):
     - SS 0: `0.0 m`, SS 1: `0.1 m`, SS 2: `0.3 m`, SS 3: `0.85 m`, SS 4: `1.85 m`, SS 5: `3.25 m`, SS 6: `5.0 m`, SS 7: `7.5 m`, SS 8: `11.5 m`, SS 9: `14.0+ m`.
   - Target altitude above water: `target.AltitudeOverClutter` (Unity units; `1 u = 67.200066 m = 220.47266 ft`, `1 nmi = 27.559496 u`).
   - Seeker/illuminator wavelength: `ap._waveLength` (for ARH) or `_guidingRadarSystem._radar._rp._waveLength` (for SARH/Command).

#### Real-World Physics to Model (Shared with `SPEAR.Radar`)
1. **Specular Multipath & Low-Altitude Glint (Lloyd's Mirror):**
   - Triggered over open water (`target.TerrainHeightInUnity <= 0f`) when grazing angle $\psi = \operatorname{atan2}(h_s + h_t, R_{\text{horiz}})$ is small (typically $\psi < \sim 2^\circ\text{–}4^\circ$, scaling with seeker beamwidth / frequency band) and target altitude $h_t$ is low (typically $< 60\text{–}100\text{ m}$).
   - **Rayleigh surface roughness parameter:**
     $$g = \frac{4\pi\,\sigma_h\,\sin\psi}{\lambda}, \qquad \rho_s = e^{-g^2 / 2}$$
     - **Calm/moderate sea ($\rho_s \to 1$):** Strong coherent image reflection creates **multipath lobing** (deep signal fades when $\frac{2 h_s h_t}{R \lambda} \approx k$) and **monopulse elevation glint** (pulling perceived target elevation toward or below the waterline, increasing miss distance / causing track breaks for older seekers).
     - **Rough sea ($\rho_s \to 0$):** Coherent mirror reflection breaks up, trading specular multipath nulls for **diffuse sea-surface clutter** (feeding smoothly into the look-down sea-clutter term!).
   - **Band & seeker-generation dependence:**
     - `Ka`/`Ku`-band and narrow-beam AESA/Modern Monopulse (low-angle tracking / complex-angle processing) suffer far less multipath glint than older `S`/`C`/`X`-band conical-scan or early monopulse seekers.
     - **Diving / high-angle interceptors** (SAMs lofting and diving steeply onto a sea-skimmer, or high-altitude CAP fighters shooting down) arrive at steeper grazing angles $\psi$, physically **escaping** the multipath zone (while still contending with look-down sea clutter / Doppler notch)!
2. **Wave-Crest Shadowing / Ducting Occlusion:**
   - Over water with `SeaState >= 3`, when a sea-skimming target flies at low altitude $h_t$ (e.g., `15–50 ft` = `4.5–15 m`) and low grazing angle $\psi$, intervening wave crests of height $\sim 0.7\text{–}1.3\,H_s$ intermittently block direct RF (and optical/IR/laser!) line-of-sight.
   - Deterministic, zero-GC wave-shadow probability/duty-cycle function of $(h_t / H_s,\;\psi,\;\text{time + target UID phase})$ causes realistic **intermittent track dropouts / coasting** in heavy seas (`SS 5–7`) rather than binary permanent invisibility.

---

### 2.4 Deep Dive: Non-RF Seekers (`TV / EO Contrast`, `Laser`, `IR / IIR`)

#### A. `TVSeeker` (`GuidanceType.TVHoming` — 42 Audited Weapons)
- **Vanilla examples:** `usn_agm-65b`, `usn_walleye2`, `wp_as-13`, `wp_as-14b`.
- **Workshop examples:** `usn_agm_84k` (SLAM-ER), `wp_kab-500kr` / `kab-1500kr`, `su_as-18`, `plaaf_kd-88`, `idaf_popeye_tv`, `dts_agm-130`, `usn_agm-62e`, `usn_rgm-109m` (land mode).
- **Current engine behavior (`TVSeeker.cs:47-196`):**
  - `isInRange`: `SensorUtils.CalculateVisualRange(missile, target, _ap._nightVisionLevel) * _ap._zoom` (capped at `1.5x` for detection, `0.8x` for ID, and visual horizon).
  - `searchForTarget`: checks `isInSensorFOV(pos, missile.transform.forward, target)` (**no gimbal**), then scores candidates solely by `calculateTargetReflectionValue(..., _visibilityFromFront, 1f)` (pure aspect `0.5..1.0`).
- **Missing Realism:**
  1. **Optical / Luminance Contrast Threshold:** Electro-optical TV contrast trackers (Maverick A/B, Walleye, Kh-29T, KAB-Kr) lock onto **target-to-background luminance contrast**. Contrast degrades severely at twilight/night (unless `_nightVisionLevel > 0` for LLLTV/IIR-like modes), in overcast/flat gray lighting over sea, in fog/rain/snow/haze, against cluttered land backgrounds, or when looking directly into low-angle sun glare.
  2. **Gimbal Tracking:** TV seekers have gimbaled seeker heads (typically `±30°–50°`), not fixed nose-boresight cameras.
  3. **Scene-Matching / DSMAC vs. Early Contrast Tracker:** Auto-classify early contrast TV (`AGM-65A/B`, `Walleye`, `AS-14B`) vs. modern EO/DSMAC/man-in-the-loop (`AGM-84K`, `Popeye`, `KD-88`, `AGM-130`) so modern systems handle low-contrast and cluttered backgrounds better while early TV seekers break lock in heavy haze/clouds/dusk.

#### B. `LaserSeeker` (`GuidanceType.LaserHoming` — 78 Audited Weapons)
- **Vanilla examples:** `usn_gbu-10/12/16/24`, `usn_agm-123`, `wp_as-10`, `wp_as-14a`, `wp_kab-500l`, `wp_at-10`, `rn_cp123`.
- **Workshop examples:** `usa_agm-114` Hellfire, `usn_agm_65e`, `fr_as-30l`, `uk_brimstone_l`, `usa_apkws_2`, `usn_gbu-27`, `b-2_gbu-57`.
- **Current engine behavior (`LaserSeeker.cs:54-176`, `SensorSystemLaserDesignator.cs:55-148`):**
  - Checks designator range, visual horizon, `_nightCapable` (`sunlight < 0.25f`), FOV, and a collider raycast.
  - **Major verified bug:** Zero cloud, fog, rain, snow, or sea-spray attenuation on either the **designator → target** beam or the **target → seeker** reflected spot!
- **Missing Realism:**
  1. **Atmospheric Laser Extinction:** Both legs (`designator → target` and `target → seeker`) must suffer cloud-layer blockage (`overcast` breaks laser designation through the cloud deck; `broken`/`scattered` degrades effective range/continuity), plus fog/snow/heavy rain atmospheric extinction.
  2. **Gimbal Tracking & Reacquisition:** Gimbaled SALH seeker head + realistic ballistic coast when cloud or smoke briefly interrupts the laser spot, reacquiring if the spot returns inside FOV before impact.

#### C. `IRSeeker` (`GuidanceType.IRHoming` — 306 Audited Weapons: AAW IR/IIR + ASuW/Land IIR Contrast)
- **What `SPEAR.IR` ALREADY Owns (Do Not Duplicate):**
  - Unified `TargetThermalEngine` (aircraft Mach skin heating, afterburner/dry thrust, stealth nozzles, missile motor burn, helicopter exhaust, ship powerplant & fires).
  - Air-target IR/IIR seeker range calibration, weather attenuation, air-target sky/sea/land clutter, flare IRCCM (`DynamicFlarePatch`), uncaged rail lock (`UncagedIrSeekerPatch`), and Chase-the-Sun (`SunSeekerSpoofPatch`).
- **Remaining Gaps (Cross-Pillar Boundary to Decide Between `SPEAR.IR` and `SPEAR.Seeker`):**
  1. **ASuW & Land Thermal-Contrast / Imaging IR (IIR) Seekers** (`knm_penguin_mk2/3`, `usn_agm-65d/f`, `usn_rgm_184a` NSM, `spa_jsm-sl`, `plan_yj83kh`, `ru_kh-38mt`, `usaf_gbu-15`, `wp_ss-n-2c`): currently excluded from `SPEAR.IR`'s `targetObject.isAirTarget()` seeker range patch (`ThermalScalingPatch.cs:111`), and lack thermal-contrast vs. sea/land background clutter & wave-crest occlusion.
  2. **Missing `AntiCountermeasuresBonus` default (`60` IR weapons):** Silently default to `1.0` (100% flare/chaff immune) unless normalized.
  3. **Shared seeker tracking mechanics:** Gimbal slew rate limits, track-memory coasting, and native `SeekerStatusViewModel` diagnostics.

---

## 3. Vanilla + Workshop Ammunition Audit Summary

Scanned **104 `ammunition/` directories** (`1` Vanilla + `103` Workshop mods) = **2,643 `.ini` files**, yielding **1,163 guided missiles & bombs**:

| Guidance Category | Total | Vanilla | Workshop | Notes |
|---|---:|---:|---:|---|
| `ActiveRadarHoming` (`3`) | **429** | 42 | 387 | 293 X-Band, 113 Ku-Band, 15 Ka-Band, 5 missing, 3 multi-band; **394 omit `SeekerGimbalFOV`** |
| `IRHoming` (`1`) | **306** | 33 | 273 | 23 `IsRearAspectOnly=True`, 283 all-aspect/IIR/ASuW; **60 omit `AntiCountermeasuresBonus`** |
| `SemiActiveRadarHoming` (`2`) | **141** | 44 | 97 | Vanilla `CheckRadioConnection` forces `IgnoreLookdownPenalty = true` |
| `LaserHoming` (`5`) | **78** | 11 | 67 | Vanilla designator ignores clouds/fog/rain/snow |
| `None + RadioCommand` | **77** | 25 | 52 | Command-guided SAMs/ATMs (`SA-2/3`, `Sea Wolf`, `Roland`, `Crotale`, etc.) |
| `AntiRadiationHoming` (`4`) | **52** | 7 | 45 | 3-gen ARM behavior already handled in `SPEAR.EW` (`CounterArmPatch`) |
| `TVHoming` (`6`) | **42** | 4 | 38 | 38 with `NightVisionLevel=0`, 5 with `>=1`; **42/42 omit `SeekerGimbalFOV`** |
| `None + WireGuided` | **28** | 6 | 22 | Wire-guided anti-tank / coastal missiles |
| Other (`None` w/ dual-mode, `Datalink`, `PassiveSonar`) | **10** | 1 | 9 | Includes dual-mode `LandAttackGuidanceType` / `VesselAttackGuidanceType` |
| **Total Guided Missiles/Bombs** | **1,163** | **173** | **990** | **237** sea-skimmers (`SeaSkimmingAlt <= 150 ft`); **33 RF** omit `AntiCountermeasuresBonus` |

---

## 4. Shared `SPEAR.Core` Foundation & Cross-Pillar Seams

Because Stage 2 builds **`SPEAR.Seeker`** and **`SPEAR.Radar`** on the same physics core, the following components belong in **`SPEAR.Core`** (pure C#, zero Unity/game dependency, 100% `.NET 8` offline-testable and zero-GC):

1. **Per-Tick Environment & Geometry Snapshot (`SPEAR.Core`):**
   - `EnvironmentSnapshot` (captured once per tick): `SeaState`, significant wave height $H_s$, RMS roughness $\sigma_h$, `IsRaining`, `IsSnowing`, `IsFog`, `CloudsCoverage` + cloud floor/ceiling, `SunlightIntensity`, `SunDirection`.
   - `LookdownGeometry` & `DopplerGeometry` math (zero-GC structs): spherical-earth `IsInLookDown` (`4/3 R_earth` RF / `R_earth` visual), grazing angle $\psi$, land-vs-sea clutter index, monostatic & bistatic radial velocity $v_{\text{rad}}$, multipath roughness parameter $g$ & Lloyd's-mirror fade/glint, deterministic wave-crest shadowing duty-cycle.
2. **Unified Seeker & Sensor Auto-Classifier (`SPEAR.Core`):**
   - Extends [SensorCatalog.cs](../../../src/SPEAR.Core/SensorCatalog.cs) from `AntennaKind` to full read-only `SeekerProfile`:
     - RF: `SeekerGeneration` (`ConicalScan`, `EarlyMonopulsePd`, `ModernMonopulsePd`, `AesaDigital`), `AntennaKind` (`Mechanical`, `ElectronicallySteered`), `HasDopplerNotch`, `NotchWidthKt`, `LookdownLandFactor`, `LookdownSeaFactor`, `MultipathResistance`, `SlewRateDegPerSec`, `NormalizedBand`, `WavelengthMeters`.
     - Optical/EO/Laser/IIR: `OpticalSeekerClass` (`EarlyTvContrast`, `ModernEoDsmac`, `LaserSalh`, `IrPointSource`, `IirImagingContrast`), `ContrastSensitivity`, `WeatherSensitivity`, `GimbalHalfAngleDeg`.
   - Reuses/unifies `SPEAR.EW`'s audited 496-missile classification rules ([missile_eccm_profiles.csv](../../../data/ew_tables/missile_eccm_profiles.csv)) plus runtime `.ini` cues (`Frequency`, `AntiJammerBonus`, `NightVisionLevel`, `Zoom`, `MidCourseCorrection`, `TargetType`) so **unknown Workshop missiles classify accurately automatically**.
3. **Clean Cross-Pillar Handoffs (One Owner Per Behavior):**
   - **`SPEAR.RCS`:** Continues owning target 3D aspect / stores / bay-door / plume RCS inside `RadarCalculator.createRadarEcho`.
   - **`SPEAR.EW`:** Continues owning noise jamming burn-through, continuous RGPO/VGPO deception, sloppy HOJ, datalink jamming, and 3-gen ARM blinking. When `SPEAR.Seeker` later adds physical chaff-cell competition, `SPEAR.EW` exposes `DeceptionPullLevel`/`NoiseDegradationLevel` to Seeker and yields `ChaffSynergyPatch`'s dice roll.
   - **`SPEAR.CEC`:** Continues owning `_launchPlatform` aliasing, mid-flight handoffs, and terminal illuminator assignment; Seeker evaluates bistatic SARH clutter/Doppler against the **active guiding radar** (including CEC Forward-Pass consorts!).
   - **`SPEAR.IR`:** Owns `TargetThermalEngine` (dual-band target heat signatures, thermal inertia, Mach skin heating, stealth nozzles, DIRCM, fires) and platform IRST/FLIR (`IrstSensorPatch`). In **Phase 5**, all 4 IR-missile seeker hooks (`GetWeaponSeekerLimit` / `IRSeeker.isInRange`, `DynamicFlarePatch`, `SunSeekerSpoofPatch`, `UncagedIrSeekerPatch`) move cleanly into `SPEAR.Seeker` — mirroring the `SPEAR.RCS` (target signature) ↔ `SPEAR.Seeker` (missile seeker) split — with `SPEAR.Seeker` consuming live `ThermalBreakdown` from `SPEAR.IR` (and falling back to vanilla `CalculateIRScalingFactor` if `SPEAR.IR` is disabled).
   - **Native UI (`SeekerStatusViewModel`):** Enrich Sea Power's native missile seeker panel to display active degradation reasons (`LOOK-DOWN CLUTTER`, `DOPPLER NOTCH`, `MULTIPATH`, `WAVE SHADOW`, `LOW CONTRAST`, `CLOUD/WEATHER`, `COASTING`) alongside F10 diagnostics.

---

## 5. Approved Phased Rollout for `SPEAR.Seeker` (Updated 2026-12-15)

| Phase | Focus | Seekers Covered | Key Deliverables | Status |
|---|---|---|---|---|
| **Phase 1** | **RF Propagation Foundation** | `ARH`, `SARH`, `RadioCommand` | `SPEAR.Core` `EnvironmentSnapshot` (WMO Sea State), 4-tier `RfSeekerProfile` auto-classifier (496 CSV + Workshop heuristics), `RfPropagationMath`; sea/land look-down clutter, monostatic & bistatic Doppler notch, sea-skimmer multipath (including bistatic SARH/Command shipboard illuminator leg) & wave-crest shadowing; full replacement of vanilla static low-altitude dice penalty in `Utils.GetInterceptionChance`; native `SeekerStatusViewModel` reason tags + `Ctrl+Shift+F7` overlay; `.NET 8` offline suite (0 B GC) + live Sea Power QA. | **DONE** (`521ab3f`) |
| **Phase 2** | **RF Kinematics: Antenna Slew, INS Coast / Reacquire & Salvo Distribution** | `ARH`, `SARH`, `RadioCommand` *(shared gimbal/coast primitives reused by Phases 3–5)* | Mechanical dish slew rate & scan lag vs. instant AESA steering (synthesizing class-based gimbal limits for the `394/429` ARH weapons omitting `SeekerGimbalFOV` while preserving vanilla's pop-up horizontal projection); realistic INS drift, track-memory coasting, and reacquisition search after notch/clutter/wave-shadow/datalink loss (replacing vanilla's flat 2 s timer without bypassing `10 s` guidance timeout); anti-ship salvo target distribution across formations for non-`MissileGroup` salvos (strictly skipping `_inMissileGroup` / `_wasInMissileGroup` heavy AShMs). | **Next** |
| **Phase 3** | **Zero-Dice Physical Expanding Chaff Clouds (Unified with `SPEAR.EW`)** | `ARH`, `SARH`, `RadioCommand` | Replace vanilla's RF `CheckCountermeasureLock` chaff dice roll (and normalize the `33` RF missiles missing `AntiCountermeasuresBonus` via `RfSeekerProfile`) with physical expanding chaff clouds (RCS bloom curve, wind drift, slow-Doppler velocity separation, range/Doppler seeker cell competition). `SPEAR.EW` feeds live `DeceptionPullLevel` (RGPO/VGPO seduction into the chaff cell) & `NoiseDegradationLevel` into `SPEAR.Seeker` and yields `ChaffSynergyPatch`'s dice roll whenever `SPEAR.Seeker` is active (staying intact when `Seeker` is disabled). | Planned |
| **Phase 4** | **Non-RF Optical Seekers (`TV / EO Contrast` & `Laser` Extinction)** | `TVSeeker` (42), `LaserSeeker` + Designator (78) | **TV/EO:** Early Contrast TV vs. Modern EO/DSMAC auto-classifier; target-to-background luminance contrast (sky/sea/land, dusk/night, flat overcast, sun glare, haze/rain/fog/snow); gimbal tracking (`42/42` omit `SeekerGimbalFOV`).<br>**Laser:** Two-leg atmospheric extinction (designator→target + target→seeker) through `CloudsManager` cloud decks, fog, rain, snow, and sea spray; gimbal tracking + ballistic coast/reacquire. | Planned |
| **Phase 5** | **Zero-Dice Physical `IR / IIR` Seekers & Clean `SPEAR.IR` Split** | `IRSeeker` (306 — Air + ASuW/Land) | Move the 4 IR-missile seeker hooks (`GetWeaponSeekerLimit` / `IRSeeker.isInRange`, `DynamicFlarePatch`, `SunSeekerSpoofPatch`, `UncagedIrSeekerPatch`) out of `SPEAR.IR` into `SPEAR.Seeker` so `SPEAR.IR` stays strictly **Target Thermal Physics + Platform IRST/FLIR**. Replace vanilla's flare dice roll (`CheckCountermeasureLock`) with deterministic physical IFOV radiant competition vs. decaying flare burn curves (Gen 1–2 reticle, Gen 3 dual-color + kinematic IRCCM, Gen 4–5 IIR spatial gate); add ASuW/Land IIR thermal contrast + wave-crest shadowing (Penguin, NSM, JSM, AGM-65D/F, YJ-83KH, etc.); normalize `60` IR weapons missing `AntiCountermeasuresBonus`. | Planned |
