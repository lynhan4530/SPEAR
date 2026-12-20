# SPEAR.Radar Phase 2 — Antenna Scan Loss, Scan Cadence & Elevation Envelope

> **Status:** Complete — Offline-Verified & Live Player Signed Off (2026-12-21)  
> **Scope:** Unified `SPEAR.Game.dll` (`SPEAR.Core` + `SPEAR.Radar` + `data/radar_tables/` + `tests/SPEAR.Radar.Tests/`)  
> **Related Docs:** [Discovery & Analysis](RADAR_DISCOVERY_AND_ANALYSIS.md) · [Phase 1 Spec](PHASE_1_RADAR_PROPAGATION.md) · [Radar Catalog](../../../data/radar_tables/README.md) · [Shared Foundation](../Shared/RADAR_AND_SEEKER.md)

---

## 1. Intent, Scope & Non-Goals

Phase 2 adds **pure antenna geometry and scan-behavior physics** on top of Phase 1’s propagation and classification foundation:

- **In Scope:**
  1. **Fixed-Face Phased-Array Off-Boresight Scan Loss:** Physical planar-array aperture projection & element pattern loss ($\cos^{0.65}\theta$ on two-way range) across single-face fighter/SAM plates, repositionable swashplate arrays, multi-face shipboard arrays, 3-face/side-looking AEW arrays, and elevation-only rotating phased arrays.
  2. **Antenna Scan & Confirmation Cadence:** Realistic physical revisit periods and 1-sweep electronic confirmation vs. 2-sweep mechanical confirmation across rotating dishes, rotating phased arrays, mechanical fighter/MPA `DirectedSearch` dishes, and fixed-face PESA/AESA arrays — with safe `TrackComponent.MaxAge`, `ReactionTime.PlotHoldWindow`, and `Radar.setActive(false)` EMCON memory resets.
  3. **Elevation Coverage & Zenith "Cone of Silence":** Soft beam roll-off into realistic hard overhead blind cones on ship/land search radars, symmetric horizon-stabilized overhead/underbelly blind cones on AWACS, and `85°` gimbal limits on independent FCRs.
  4. **Diagnostics & External Overrides:** Extend `01_Radar_Profiles.csv`, `tools/scan_radar_catalog.py`, `radar_profiles.ini` external overrides, `[Radar]` config toggles, and the `Ctrl+Shift+F6` `RadarDebugOverlay`.
- **Explicit Non-Goals (Deferred / Out of Scope for Phase 2):**
  - No airborne tail-chase sidelobe clutter (SLC) penalty or hovering-helicopter HERM rotor-flash floor.
  - No mechanical FCR dish-slew gating before track emission.
  - No track position/bearing/altitude uncertainty or native sensor stat-card UI (reserved for Phase 3).
  - Zero cross-mod compatibility with *ExtendedGuidance*.

---

## 2. Architectural Approaches Considered

1. **Approach A *(Selected)* — Unified `SPEAR.Core` `RadarAntennaMath` + Existing Propagation Pipeline + Surgical `SearchRadar` Cadence Hooks**
   - Compute 3D off-boresight angle, $\cos^{0.65}\theta$ scan loss, elevation roll-off, and hard blind cones in one zero-GC `SPEAR.Core.RadarAntennaMath` helper inside the existing `RadarPropagationPatch` & `FireControlTrackingPatch` pipeline.
   - Hook `SearchRadar.SweepPeriod()` (`private float`, Postfix), `SearchRadar.CalculateRawSensorContacts()` (Prefix future-timer clamp for reloads/OODA shortening), `Radar.setActive(bool active)` (Prefix EMCON/shutdown sweep-memory clear when `__instance is SearchRadar && !active`), `SearchRadar.createRadarEchoes()` (existing Prefix clears `_sweepGating` for 1-sweep confirm), `Radar.CreateRadarTrack(...)` (`protected Entity`, string-named Postfix `MaxAge` sync strictly when `__instance is SearchRadar`), and `ReactionTime.PlotHoldWindow(ObjectBase)` (Postfix AI plot-hold sync iterating `unit._obp._searchRadarSystems`).
   - **Why chosen:** Single source of truth for 3D antenna geometry, zero duplicate math, full telemetry visibility for blind-cone rejections in `Ctrl+Shift+F6`, zero touching of `SensorSystem.IsObjectInFOV` (shared with Visual/ESM/Sonar/Missile), and zero rewrite of vanilla’s `SearchRadar` sweep or clustering loops.
2. **Approach B *(Rejected)* — Patch `SensorSystem.IsObjectInFOV` for Blind Cones + Separate Propagation Hook for Soft Loss**
   - Splits 3D antenna math across two hot-path Harmony patches, hides blind-cone rejections from `RadarDebugOverlay` telemetry, and adds hook risk to Visual/ESM/Sonar/Missile `IsObjectInFOV` callers.

---

## 3. Locked Physics Models & Parameters

### 3.1 Planar Array Topologies & Off-Boresight Scan Loss

One-way planar phased-array gain degrades off-boresight as $G(\theta) \propto (\cos\theta)^\beta$ with $\beta = 1.3$ (projected aperture $\cos\theta$ plus element pattern $\cos^{0.3}\theta$). In the radar equation, **all three** detection regimes scale identically with $\sqrt{G(\theta)}$:
- Thermal noise-limited range: $R_0(\theta) \propto \sqrt{G(\theta)} = (\cos\theta)^{0.65}$
- Self-screening mainlobe jamming burn-through ($P_r \propto G^2/R^4$, $P_j \propto G/R^2 \Rightarrow R^2 \propto G$): $R_{\text{BT,SSJ}}(\theta) \propto (\cos\theta)^{0.65}$
- Standoff sidelobe jamming burn-through ($P_r \propto G^2/R^4$, constant $G_{\text{sl}} \Rightarrow R^4 \propto G^2$): $R_{\text{BT,SOJ}}(\theta) \propto (\cos\theta)^{0.65}$

Multiplying `ScanLossMult * ElevationMult` into `rNcj * mpMult` **before** calling `EvaluateWeatherAttenuation` (and without mutating `r0` before `SPEAR.EW`) is **physically exact** across thermal, SSJ, SOJ, and Lambert-W rain-column attenuation (an off-boresight beam with `0.64×` unattenuated range traverses `36%` less rain column), while preserving pure `SPEAR.EW` `jamLossPct` and `+15%` Burn-Through posture. When `IsHardBlind == true`, short-circuit immediately to `FinalRangeMeters = 0f` (skipping Lambert-W iterations, while still calling `RecordTelemetry`).

Reference values for $(\cos\theta)^{0.65}$: `0° -> 1.00×`, `30° -> 0.91×`, `45° -> 0.80×`, `60° -> 0.64×`, `70° -> 0.50×`, `75° -> 0.42×`.  
Off-boresight broadened beamwidth $\text{BW}_{\text{eff}} = \text{BW}_0 / \max(\cos\theta, 0.25)$ is also computed on `AntennaEval` for diagnostics and Phase 3 track uncertainty.

| `RadarArrayTopology` | Reference Frame & Face Normals | Off-Boresight $\theta$ Law | Representative Radars |
| --- | --- | --- | --- |
| `None` | Mechanical gimballed/rotating dish | `ScanLossMult = 1.00` (no cosine loss) | `SPS-49`, `SPS-40`, `SPS-48`, `AN/AWG-9`, `APG-65`, `N001`, `SPG-51`, `SPG-62` |
| `SingleFixedFace` | Aircraft: 3D airframe normal `normalize(baseFwd * cos(cant) + baseUp * sin(cant))` (`cant = 0°` default -> pure `baseFwd`, bank-invariant). Ship/Land (strictly when `!rp._mountRotatable` AND narrow horizontal `ViewArcs < 200°`): `mountTransform` (fallback `baseTransform`) projected horizontally, rotated by `_horizontalViewArc` midpoint (`+centerAz` starboard), then canted upward toward world `Vector3.up`. | True 3D angle $\theta$ from face normal. Hard blind (`LastIsHardAntennaBlind = true, LastIsZenithBlind = false`) if $\theta > 75^\circ$. *(Inside `GetRangeInternal` range-estimate queries on aircraft hosts, evaluate at boresight `1.0×` so AI BVR intercepts and attack-order cursors don't reject targets before turning nose-on!)* | `AN/APG-77`, `AN/APG-79`, `AN/APG-81`, `AN/APG-82`, `AN/APG-83`, `AN/APG-85`, `J/APG-2`, `Zaslon`/`Zaslon-M` (MiG-31), `B-21 AESA`, `KLJ-5`, `KLJ-7A`, `RBE2_AA`, narrow-arc `AN/FPS-108` / `MPQ-53/65` |
| `RepositionableFace` | Same as `SingleFixedFace`, mechanically tilted up to `±35°` toward target | $\theta_{\text{eff}} = \max(0^\circ, \theta - 35^\circ)$; hard blind if $\theta_{\text{eff}} > 70^\circ$ (total $> 105^\circ$). Same `IsRangeEstimate` boresight rule on aircraft hosts. | `Captor-E`, `Irbis-E`, `N011M`, `PS-05/A Mk4 AESA` (Gripen) |
| `FourFaceFixed` | Hull-fixed (`_baseObject.transform.forward` projected horizontal, guarded for vertical pitch); 4 faces spaced `90°`, canted `+FaceCantDeg` upward (`+15°` default; `0°` on `SPS-32`/`SPS-33`) | Nearest face normal at azimuths `offset + {0°, 90°, 180°, 270°}`: `offset = 45°` for Aegis/Type 346/APAR/Poliment/CEAMOUNT/MF RLK Zaslon/Sea Fire 500/ELM-2248/SM400/SeaStar/TRS-4D NR/Mars Passat/Sky Watch; `offset = 0°` for *USS Enterprise* `SPS-32`/`SPS-33`. No hard `75°` $\theta$ cutoff (clamp `cos θ >= 0.05`; ElevationEnvelope owns the zenith cutoff). | `SPY-1A/B/D/E/F/K`, `KG_R2_SPY1D`, `SPY-6(V1/V4)`, `SPY-7`, `APAR`, `Type 346/A/B`, `5P-20K` / `Poliment`, `MF RLK Zaslon` / `rfn_mf_rlk`, `Sea_fire_500`, `CEAMOUNT`, `OPY-1/2`, `FCS-3` / `FCS3A`, `eu_ELM-2248`, `eu_sm400`, `eu_SeaStar`, `eu_TRS-4D_NR`, `Mars_Passat`, `Sky_Watch`, `SPS-32`, `SPS-33` |
| `SixFaceFixed` | Hull-fixed; 6 faces spaced `60°` (`offset = 30°`), canted `+15°` upward | Nearest face normal (max az off-boresight `30°`); ElevationEnvelope owns zenith cutoff. | `CEAFAR`, `CEAFAR2_L` |
| `ThreeFaceFixed` | Hull/fuselage-fixed; 3 faces spaced `120°` (`offset = 0°`), canted `+15°` on ships (`0°` on AEW domes) | Nearest face normal (max az off-boresight `60°`); ElevationEnvelope owns zenith cutoff. | `AN/SPY-3`, `AN/SPY-4`, `AN/SPY-6(V3)` / `eu_SPY-6(V3)`, `KLC-500`, `KLC-500A`, `KJ-3000` |
| `SideLookingEndfire` | Horizon-stabilized aircraft fuselage (`flatFwd`, `flatRight = (flatFwd.z, 0, -flatFwd.x)`); main side panels at `±90°` + fore/aft end-fire top-hat covering `±30°` fore/aft | `sideMult = cos(thetaBeam)^0.65`, `endfireMult = (|relAz| <= 35° || |relAz| >= 145°) ? 0.68 × (cos el)^0.65 : 0` `[Gameplay Estimate]`; take `MathF.Max(sideMult, endfireMult)` (proven `C^0`-continuous at `33.55°` for all elevations). When `endfireMult > sideMult`, derive `cosThetaEff` from `endfireMult` so `BW_eff` and telemetry angle stay consistent. | `AEWC_MESA`, `MESA`, `MESA (P2027)` |
| `SideLookingDual` | Horizon-stabilized aircraft fuselage (`flatFwd`, `flatRight`); dual dorsal panels at `±90°` (`±75°` max az scan each side) | Nearest beam normal `±90°`; **true hard blind cone** (`LastIsHardAntennaBlind = true, LastIsZenithBlind = false`) when `|azFromBeam| > 75°` (within `±15°` dead ahead or dead astern). | `Erieye_ER`, `GE_ERIEYE_ER` |
| `RotatingPhasedArray` | Mechanically rotated/slewed in azimuth (`0°` az off-boresight); electronic elevation scan (`FaceCantDeg` default `15°` on ship/land rotators, `0°` on airborne rotodomes/belly MPA) | Elevation off-normal only: $\theta = |\text{el} - \text{FaceCantDeg}|$, $(\cos\theta)^{0.65}$ (ElevationEnvelope owns zenith cutoff). | `SAMPSON`, `Herakles`, `EMPAR`/`EMPAR_2`, `ARABEL`, `Big_Bird`, `SMART-L`, `S1850M`, `eu_TRS-4D_Rot`, `eu_SPY-6(V2)`, `Artisan3D`, `KRONOS`, `AN/APY-9`, `KLC-600`, `Seaspray_7500E`, `Top_Dome`, `30N6E2`, `92N6E`/`Grave_Stone`, `96L6`, `AN/MPQ-64`, 360°-authored `MPQ-53/65` |

### 3.2 Antenna Scan & Confirmation Cadence

Physical scan periods are **always enforced** when `EnableAntennaScanCadence = true` (bypassed whenever `RadarPropagationPatch.ShouldBypassRadar` is true!). When vanilla `ReactionTime.ObserveActive(unit)` is ON, the period scales by `ReactionTime.ScaleFor(unit)`; when OFF, it runs at `1.0×` pure physical scan time. All final periods are clamped to `[0.5 s, 30.0 s]`.

Confirmation uses a tri-state enum on `RadarProfile`: `RadarConfirmMode { Default = 0, SingleSweep = 1, TwoSweep = 2 }` (and `NominalSweepPeriodSec = 0f` means "derive from INI `ScanPeriodSeconds` / category defaults") so dynamic rules and explicit external INI overrides coexist cleanly.

| Radar Category | Nominal Physical Period | `Default` Confirmation Rule | Notes |
| --- | --- | --- | --- |
| Mechanical Rotating Dish (`Search`, `Mechanical2D`/`3D`) | INI `ScanPeriodSeconds` (`60 / RPM`, fallback `4.0 s` if `<= 0.01`) | **2-sweep confirm** (`_sweepGating = true`) | Preserves authentic mechanical M-of-N scan-to-scan correlation (`SPS-49`, `SPS-40`, `Top Plate`, `APS-125`). |
| Rotating Phased Array (`RotatingPhasedArray`, any `Search`/`DirectedSearch`) | INI `ScanPeriodSeconds` (if `<= 0.01`: `2.0 s` if `IsMaritimePeriscopeOptimized` e.g. `Seaspray_7500E`, else `4.0 s`) | **1-sweep confirm** (`_sweepGating = false` inside `createRadarEchoes`) | Electronic back-scan verification dwell confirms new blips on the first mechanical pass (`SAMPSON`, `Herakles`, `Big Bird`, `SMART-L`, `APY-9`, `Seaspray_7500E`). |
| Fixed-Face Multi-Panel Authored as `Search` (`Sea_fire_500`, `KLC-500`, `KJ-3000`) | `1.5 s` (`Aesa`) / `2.0 s` (`Pesa`) | **1-sweep confirm** | Overrides accidental INI `RPM` on non-rotating fixed arrays. |
| Fixed-Face Phased Array (`DirectedSearch`, `Pesa`/`Aesa`) | `1.5 s` (`Aesa`) / `2.0 s` (`Pesa`) | **1-sweep confirm** | Fast electronic volume search + instant verification dwell (`SPY-1`, `SPY-6`, `APG-77/81`, `Type 346`, `MESA`, `Erieye`). |
| Mechanical MPA Periscope Radar (`DirectedSearch`, `Mechanical*`, `IsMaritimePeriscopeOptimized`) | `2.0 s` `[Gameplay Estimate]` | **1-sweep** when `ObserveActive` OFF; **2-sweep** when `ObserveActive` ON | Reflects high-RPM maritime periscope scan (`AN/APS-115/116/137`). |
| Mechanical Fighter / Sector Dish (`DirectedSearch`, `Mechanical*`) | `3.5 s` `[Gameplay Estimate]` | **1-sweep raw paint** when `ObserveActive` OFF; **2-sweep track confirm** when `ObserveActive` ON | Models physical ~4-bar mechanical scan frame (`AN/AWG-9`, `AN/APG-63/65`, `N001`, `N019`). |

### 3.3 Elevation Coverage & Zenith "Cone of Silence"

Elevation angle is computed with curved-earth radar geometry (`SpearUnits.EarthRadiusRadarMeters = 8,494,678 m`):
$$\text{el}_{\text{rad}} = \operatorname{atan2}(h_t - h_r,\; d_{\text{horiz}}) - \frac{d_{\text{horiz}}}{2 R_{\text{eff}}}$$

For **non-AWACS** radars, the zenith envelope applies strictly to **positive upward elevation ($\text{el} > 0^\circ$)** on `Airborne` targets (never penalizing negative mast look-down angles at close-in boats or sea-skimmers, and never applied to `SurfaceVessel`, `SubmarinePeriscope`, or `LandUnit` targets on ship/land radars).  
For **AWACS** (`IsAwacs && !IsMaritimePeriscopeOptimized`), the envelope applies **symmetrically** to $|\text{el}|$ across **all combat domains** (`Airborne`, `SurfaceVessel`, `SubmarinePeriscope`, `LandUnit` — horizon-stabilized overhead and underbelly cone of silence).

Effective elevation ceiling respects tighter authored INI `_verticalViewArc`:
- `effectiveMaxEl = (vertArcMax > 0f && vertArcMax < 90f) ? MathF.Min(profile.MaxElevationDeg, vertArcMax) : profile.MaxElevationDeg`
- `effectiveRollOffStart = MathF.Min(profile.ElevationRollOffStartDeg, MathF.Max(0f, effectiveMaxEl - 1f))` (prevents divide-by-zero or inverted taper).
- Soft roll-off uses a smooth raised-cosine taper from `1.00×` at `effectiveRollOffStart` down to `0.25×` at `effectiveMaxEl`, followed by a **hard zenith blind cutoff (`0 m`, `LastIsZenithBlind = true`, `LastIsHardAntennaBlind = true`)** for `el > effectiveMaxEl`.

| Radar Class | `RollOffStartDeg` | `MaxElevationDeg` (Hard Blind) | Mode |
| --- | --- | --- | --- |
| `Mechanical2D` Air Search (`SPS-49`, `SPS-40`, `LJQ-517`) | `40°` | `55°` | Positive el only |
| `Mechanical3D` Air Search (`SPS-48`, `Top Plate`, `SMART-S`, ship/land mechanical `DirectedSearch`) | `55°` | `70°` | Positive el only |
| `RotatingPhasedArray` Search (`SAMPSON`, `Herakles`, `SMART-L`, `Big Bird`, `SPY-6(V2)`) | `65°` | `78°` | Positive el only (plus cosine scan loss) |
| `FourFaceFixed` / `SixFaceFixed` / `ThreeFaceFixed` / Ship-Land `SingleFixedFace` Search (`SPY-1`, `APAR`, `Type 346`, `CEAFAR`, `FPS-108`) | `72°` | `80°` (`83°` for BMD-capable `SPY-1*(BMD)`, `SPY-6(V1/V4)`, `SPY-7*`) | Positive el only (natural $\cos^{0.65}\theta$ below `72°`) |
| `IsAwacs` (excluding `IsMaritimePeriscopeOptimized` e.g. `Searchwater_AEW`) | `±20°` | `±30°` | Symmetric $|\text{el}|$, horizon-stabilized |
| Independent `FireControlRadar` (`Targeting`, `Mechanical*` / rotatable `Pesa`/`Aesa` / ship-land `SingleFixedFace`) | `78°` | `85°` | Mechanical gimbal keyhole (always hard drop, no FCR coast) |
| Fixed-Face Ship `Targeting` (`5P-20K FCR`, `CEAMOUNT`, `OPY-2_FCR`, `SPY-3`, `MF RLK Zaslon FCR`) | `72°` | `80°` (`83°` BMD) | Matches companion search array |
| Aircraft Nose `DirectedSearch` / `Targeting` (`isAirborneHost && !profile.IsAwacs`) | `—` | Governed by INI `_verticalViewArc` & planar $\theta$ limit (`75°` / `105°`) | No artificial shipboard zenith clamp |

---

## 4. Configuration, Data Tables, External Overrides & Diagnostics

- **Config toggles (`[Radar.Antenna]` via `settings.Bind("Antenna", ...)` in `com.spear.seapower.cfg`, domain-named, all `true` by default):**
  - `EnableArrayScanLoss` — Apply planar phased-array off-boresight $\cos^{0.65}\theta$ scan loss and array topology blind zones.
  - `EnableAntennaScanCadence` — Enforce physical antenna scan periods, electronic 1-sweep confirmation, and track-hold synchronization.
  - `EnableElevationEnvelope` — Enforce radar elevation roll-off and overhead/AWACS zenith blind cones.
- **CSV Catalog (`data/radar_tables/01_Radar_Profiles.csv`, appended columns, backwards-compatible by header name):**
  - `ArrayTopology`, `FaceAzimuthOffsetDeg`, `FaceCantDeg`, `MaxElevationDeg`.
- **External INI Overrides (`[Radar:<SectionName>]` in `radar_profiles.ini` / `radar/*.ini`):**
  - `ArrayTopology`, `FaceAzimuthOffsetDeg`, `FaceCantDeg`, `ElevationRollOffStartDeg`, `MaxElevationDeg`, `NominalSweepPeriodSec`, `UsesSingleSweepConfirm` (`true`/`false` -> `RadarConfirmMode.SingleSweep`/`TwoSweep`).
- **Diagnostics (`Ctrl+Shift+F6` `RadarDebugOverlay`):**
  - Widen window from `1140 px` to `1240 px`; tighten `Target` (`160 px`) and `Domain` (`82 px`).
  - Equipped Radars list adds compact `Topo` and `Sweep` (`1-hit` / `2-hit` + period) columns.
  - Recent Contact Evaluations adds `Scan` (e.g. `0.80` / `45°`) and `El°` columns, plus `[ZENITH]`, `[BLIND]`, and `[SCAN]` flags and event counters (`Scan Loss`, `Zenith Blind`, reset in `ClearMissionState()`).

---

## 5. Implementation Pitfalls & Mandatory Invariants (Passes 1–7 Audit)

> Preserves all 33 Phase 1 invariants in [PHASE_1_RADAR_PROPAGATION.md](PHASE_1_RADAR_PROPAGATION.md#3-implementation-pitfalls--mandatory-invariants). Every item below was caught and verified across 7 pre-implementation forensic passes against `.game-ref/Seapower-Scripts/` and `src/SPEAR.*` — never regress any of them.

34. **Exact `SPEAR.EW` & Lambert-W weather ordering (Passes 1 & 6):**
    - *Invariant:* Never mutate `r0` for scan loss before `SPEAR.EW` runs. Inside `RadarPropagationMath.Evaluate`, multiply `ScanLossMult * ElevationMult` into `rNcj * mpMult` **before** calling `EvaluateWeatherAttenuation` so thermal, SSJ, SOJ, and rain-column attenuation are all physically exact while preserving pure `jamLossPct` and `+15%` Burn-Through boost. Short-circuit to `0f` when `IsHardBlind` while still recording telemetry in `ApplyJammingPropagationPatch.Postfix`.
35. **360°-authored Workshop Land SAMs & `MountRotatable == true` turrets (Passes 1 & 4):**
    - *Invariant:* NEVER classify a `rp._mountRotatable == true` radar (`RadarParameters.cs:17`, public field) as `SingleFixedFace` (pre-launch `GetRangeInternal` runs while parked at `RestAngles`, returning `0 m` and permanently preventing launches outside rest angle). On non-aircraft hosts, ONLY treat a radar as `SingleFixedFace` if `!rp._mountRotatable` AND live horizontal `ViewArcs` span `< 200°`; 360°-authored land/turret PESAs fall back to `RotatingPhasedArray`.
36. **Aircraft `SingleFixedFace`/`RepositionableFace` boresight inside `GetRangeInternal` (Pass 6):**
    - *Invariant:* `AI.SelectAmmunition` (`AI.cs:3098-3115`) and player attack cursors call `SensorSystemRadar.GetRangeInternal` *before* steering an aircraft nose-on to a target. Set `RadarEvalScope.IsRangeEstimate = true` in `GetRangeInternalPrefix` (and `false` in `SearchRadarPrefix`, `CheckTargetDetectablePrefix`, and `FireControlTrackingPatch`). When `IsRangeEstimate && isAirborneHost && (SingleFixedFace || RepositionableFace)`, evaluate planar scan loss at boresight (`1.0f`) so AI fighters still initiate intercepts against abeam/rear bandits while live sweeps, FCR tracking, and launch gates enforce full 3D scan loss & `75°`/`105°` cutoffs.
37. **Hard antenna blind cones, FCR coast bypass & ALL THREE inner finalizers (Passes 1, 4 & 6):**
    - *Invariant:* Keep `LastIsHardAntennaBlind` and `LastIsZenithBlind` distinct (zenith sets both `true`; `SideLookingDual` `±15°` fore/aft and `SingleFixedFace`/`RepositionableFace` `75°`/`105°` set `LastIsHardAntennaBlind = true, LastIsZenithBlind = false`). Copy both fields across `RadarEvalScope.Pop` in **all three** inner finalizers: `CreateRadarEchoScope.Finalizer`, `CreateRadarEchoSensorScope.Finalizer`, and `GetFcrDetectionRangeScope.Finalizer`. In `FireControlTrackingPatch`, capture `LastIsHardAntennaBlind` **BEFORE** `RadarEvalScope.Pop(in snap)` and pass `hardFailure: hardAntennaBlind` to `EvaluateFcrCoast`.
38. **Positive-only zenith cone on ships/land + MPA exemption + `_verticalViewArc` clamp (Passes 1, 3 & 6):**
    - *Invariant:* On non-AWACS radars, evaluate zenith roll-off/blindness strictly for `elDeg > 0f` and `domain == RadarTargetDomain.Airborne`. On symmetric AWACS (`IsAwacs && !IsMaritimePeriscopeOptimized`), apply `|elDeg|` across all combat domains (`domain != NonCombat`) so ships directly underneath an E-2C/E-3 also fall inside the underbelly cone. Never apply the symmetric AWACS underbelly blind cone to `IsMaritimePeriscopeOptimized` radars (`APS-115/116/137`, `Searchwater_AEW`). Gate the aircraft-nose no-zenith exemption strictly on `isAirborneHost && !profile.IsAwacs` (never on ship/land mechanical `DirectedSearch`). Clamp `effectiveRollOffStart = MathF.Min(profile.ElevationRollOffStartDeg, MathF.Max(0f, effectiveMaxEl - 1f))`.
39. **Track lifetime (`TrackComponent.MaxAge`) & AI `PlotHoldWindow` sync (Passes 2, 4, 6 & 7):**
    - *Invariant:* Postfix `Radar.CreateRadarTrack` (protected — patch via string `"CreateRadarTrack"`) **strictly when `__instance is SearchRadar`** (NEVER `FireControlRadar`), guarding `__result != Entity.Null`, `World.DefaultGameObjectInjectionWorld != null`, `em.Exists(__result)`, and `em.HasComponent<TrackComponent>(__result)`, to set `MaxAge = MathF.Max(MaxAge, effectiveSweepPeriod * 1.6f + 0.5f)` so `DirectedSearch` (`3.5 s` under `1 s` tick jitter) and OODA-off slow `Search` contacts never flicker/expire in `SharedSensorPicture` (`TrackComponent.MakeEmptyTrack` defaults to `4.0 s`). Postfix `ReactionTime.PlotHoldWindow` iterating `unit._obp._searchRadarSystems` (avoiding `ObjectBase._longestScanPeriodSeconds` stale cache) to floor against `maxEffectiveSweepPeriod * 1.6f`.
40. **Hull-fixed vs. spinning `_mountObject.transform.forward` & null-mount guard (Passes 2 & 6):**
    - *Invariant:* `SensorSystemRadar.OnUpdate` physically spins `_mountObject.transform` on `Type=Search` radars. ALWAYS use `_baseObject.transform.forward` projected horizontally (with `sqrMagnitude < 1e-4f` vertical-pitch guard) for `FourFaceFixed`, `SixFaceFixed`, `ThreeFaceFixed`, `SideLookingDual`, and `SideLookingEndfire` (`flatRight = (flatFwd.z, 0, -flatFwd.x)`). Use 3D airframe-local normal for aircraft `SingleFixedFace`/`RepositionableFace`. For non-rotatable narrow-arc ship/land `SingleFixedFace`, guard `ssr._mountObject ?? ssr._baseObject`.
41. **Never bake `ViewArcs` inside `LoadSensorSystemRadar` (Pass 2):**
    - *Invariant:* `SensorSystemRadar.LoadFromInI` calls `ReadViewArcs(objectIni, _sectionName)` *after* `LoadSensorSystemRadar()`. Always read live `ssr._horizontalViewArc` and `ssr._verticalViewArc` at evaluation time.
42. **Wrap-around modular `ViewArcs` math & starboard-positive sign convention (Passes 2 & 3):**
    - *Invariant:* Sea Power uses `+°` starboard / `-°` port and permits wrap-around stern arcs (`arc.x > arc.y`, e.g., `135, -135`). Always compute `arcWidth = (x < -180 && y > 180) ? 360 : (x <= y ? y - x : 360 - x + y)` and `centerAz = Normalize180(x + 0.5f * arcWidth)`.
43. **EMCON / shutdown sweep-memory clear via `Radar.setActive(false)` with O(1) transition guard — immune to `100×–3000×` time compression (Passes 6 & 7):**
    - *Invariant:* Because `TaskforceManager` ticks datalinks on `1.0 s` Unity `Time.time` (capped at `10×` physics) while `missionElapsedTime` advances at `100×–3000×`, NEVER clear `_paintedLastSweep` via an elapsed-time gap (`now - nextPaintTime`). Instead, Prefix `Radar.setActive(bool active)` with `if (active || !__instance._isActive) return;` (since `OnUpdate` calls `setActive(false)` every frame while OFF, checking `!__instance._isActive` ensures the HashSet clear runs **only on the actual `ON -> OFF` transition** in O(1)). In `CalculateRawSensorContacts` Prefix, keep ONLY the forward future/NaN clamp (`!double.IsNegativeInfinity(nextPaint) && (double.IsNaN(nextPaint) || nextPaint - now > period * 2.5) -> clamp to now + period`) for mid-mission `Reload Profiles` / OODA slider shortening. Also bypass cadence hooks whenever `ShouldBypassRadar` is true.
44. **Workshop `RPM=0` / `DirectedSearch` `ScanPeriodSeconds == 0` / extreme `RPM` clamps (Passes 3 & 6):**
    - *Invariant:* `SensorSystemRadar.cs:129-138` leaves `ScanPeriodSeconds == 0f` on ALL `DirectedSearch` radars. For `RotatingPhasedArray` with `ScanPeriodSeconds <= 0.01f`, fall back to `2.0 s` if `IsMaritimePeriscopeOptimized` (`Seaspray_7500E`) else `4.0 s`; for mechanical `Search` with `RPM <= 0.01`, fall back to `4.0 s`; for fixed-face arrays authored as `Type=Search` (`Sea_fire_500`, `KLC-500`, `KJ-3000`), use `1.5 s` (`Aesa`) / `2.0 s` (`Pesa`). Clamp all effective periods to `[0.5 s, 30.0 s]`.
45. **Bypass Workshop synthetic weapon-link, satellite & IFF nodes (Passes 3, 6 & 7):**
    - *Invariant:* In `RadarPropagationPatch.ShouldBypassRadar` (and `RadarScanCadencePatch`), bypass synthetic non-radar helper sensors (verified **33 catalog rows, 0 false positives** across all 1,253 entries): substrings `datalink`, `strikelink`, `airlink`, `weaponlink`, `groundlink`, `famm_link`, `brahmos_link`, `rapiddragon_bms`, `beidou`, `aww_13`/`aww-13`, `arw-77`/`arw_77`, `uyk-43`/`uyk-44`, `iff_`, `transponder`, `spaam-4`, `spamraam`, plus exact case-insensitive `"gps"`. (Never bypass genuine `RadioCommand` SAM FCRs like `Top_Dome` / `Fan_Song`.)
46. **Native `SensorIssue.MaxAlt` reporting in zenith blind cone (Passes 3 & 6):**
    - *Invariant:* In `GetRangeInternalPostfix`, when `RadarEvalScope.LastIsZenithBlind` is true and `__result.Distance <= 1e-3f`, set `__result.Issue = SensorSystem.SensorIssue.MaxAlt` (translating cleanly to `EngagementIssue.OutOfAltitude` inside `WeaponSystem.FCRDetectionRange`). Never set `MaxAlt` for horizontal `Erieye` / nose-angle blind zones. Keep map firing rings (`boundOnly == true` or `targetObject == null`) untouched at nominal boresight range.
47. **Fix unlisted-fighter `IsAwacs` heuristic & unlisted phased-array topology fallbacks (Passes 4 & 6):**
    - *Invariant:* In `RadarProfileCatalog.Classify`, only infer `IsAwacs = true` on unlisted airborne radars when `(!isDirectedSearch && maxRangeKm >= 250f)` or explicit `awacs`/`aew`/`mesa`/`erieye` tokens match. For unlisted `Pesa`/`Aesa` fallback topology: `isAirborneHost && !isAwacs && !isMpa -> SingleFixedFace (0° cant)`; `Search` or `isMpa -> RotatingPhasedArray (15° ship / 0° air)`; non-aircraft `DirectedSearch`/`Targeting` -> `RotatingPhasedArray` (upgraded to `SingleFixedFace` only at eval time if `!rp._mountRotatable && arcWidth < 200°` per Invariant #35).
48. **Re-derive Phase 2 defaults in `RadarProfile.WithOverrides` (Passes 4 & 6):**
    - *Invariant:* Trigger re-derivation whenever `antenna.HasValue || signalClass.HasValue || band.HasValue || isMaritimePeriscopeOptimized.HasValue || isAwacs.HasValue || arrayTopology.HasValue`, preserving any explicitly provided Phase 2 override fields (`FaceAzimuthOffsetDeg`, `FaceCantDeg`, `ElevationRollOffStartDeg`, `MaxElevationDeg`, `NominalSweepPeriodSec`, `ConfirmMode`).
49. **Exhaustive real-world catalog hardware rules & token precedence across all 1,253 radars (Passes 1, 4, 5, 6 & 7):**
    - *Invariant:* Fix all 48 catalog `AntennaKind` misclassifications in `tools/scan_radar_catalog.py` (Pass 6's 5 + Pass 7's 43, including Vanilla `AN/FPS-117` -> `Aesa`, hyphenated `Sea-fire-500`, `eu_smart_l*`, `5P-27`/`Furke*`, `OPS24`/`OPS-50`, `SeaGiraffe_4A*`/`1X`/`AMB`, `SeaSpray5000E`, `LANZA-N`, `GF300`, `CEAOPS*`, `Searchmaster`, `KLC-7`, `1893*`, `AN/APQ-181`, `AN/APQ-164`, `SPEXER_2000`, `E-801E/M`, `91N6E`, `36H6`, `9S36*`, `1rs2-1`, `TRS-3D*`, `MRR3D`/`MRR_3d`, `ELM-2238`, `MPQ64*`, `J/APG-2`, `Poliment*`, `Mars_Passat*`, `Grave_Stone*`, `96L6*`) and enforce strict **precedence order** (`FourFaceFixed` before `SingleFixedFace`/`RotatingPhasedArray` so `MF RLK Zaslon` never matches MiG-31 `Zaslon`, and `_NR` variants `eu_TRS-4D_NR`/`eu_SeaGiraffe_4A_NR` never match their rotating siblings):
      - *Enterprise* `SPS-32` / `SPS-33` -> `FourFaceFixed`, `FaceAzimuthOffsetDeg = 0°`, `FaceCantDeg = 0°`.
      - `SPY-3`, `SPY-4`, `SPY-6(V3)` / `SPY-6(V)3` -> `ThreeFaceFixed` (`120°`, `+15°` cant).
      - `SPY-6(V2)` / `SPY-6(V)2` -> `RotatingPhasedArray` (`+15°` cant, 1-face EASR Rotator).
      - `SPY-1*` / `SPY1*`, `SPY-6(V1/V4)` / `SPY-6(V)1/(V)4`, `SPY-7*`, `APAR`, `Type 346*`/`LJG-346*`, `5P-20K*`/`5p20k*`/`Poliment*`, `MF RLK Zaslon`/`rfn_mf_rlk*`, `Sea_fire_500`/`Sea-fire-500`, `CEAMOUNT`, `OPY-1/2*`, `OPS-50`, `FCS-3*`/`FCS3*`, `ELM-2248*`, `sm400`, `SeaStar`, `TRS-4D_NR`, `SeaGiraffe_4A_NR`, `Mars_Passat*`, `Sky_Watch` -> `FourFaceFixed` (`45°` offset, `+15°` cant).
      - `CEAFAR*` -> `SixFaceFixed` (`30°` offset, `+15°` cant).
      - `KLC-500*`, `KJ-3000*`/`KJ3000*` -> `ThreeFaceFixed` (`0°` cant, `IsAwacs = true`); `KLC-600*`, `KLC-7*`, `AN/APY-9*`, `E-801E/M` -> `RotatingPhasedArray` (`0°` cant, `IsAwacs = true`).
      - `Erieye*` -> `SideLookingDual`; `MESA*` -> `SideLookingEndfire`.
      - `Captor-E`, `Irbis-E`, `N011M`, `PS-05/A Mk4 AESA` -> `RepositionableFace`.
      - `Zaslon` / `Zaslon-M` (`MiG-31`, airborne), `J/APG-2`, `1893*`, `AN/APQ-181`, `AN/APQ-164`, `SPEXER_2000`, & fighter AESAs -> `SingleFixedFace` (`0°` cant).
      - `Seaspray_7500E`, `SeaSpray5000E`, `Searchmaster` (`MPA=True`, `0°` cant), `AN/FPS-117`, `SAMPSON`, `Herakles`, `EMPAR*`, `ARABEL*`, `TRS-4D*` (non-NR), `TRS-3D*`, `SeaGiraffe*` (non-NR), `SMART-L`/`smart_l*`, `S1850M`, `Big_Bird`, `91N6E`, `36H6`, `9S36*`, `1rs2-1`, `Top_Dome`, `30N6*`, `92N6*`, `Grave_Stone*`, `96L6*`, `MPQ-64*`/`MPQ64*`, `5P-27*`/`5p27*`/`Furke*`, `OPS-24`/`OPS24`, `LANZA-N`, `GF300`, `CEAOPS*`, `MRR3D`/`MRR_3d`, `ELM-2238`, `Artisan3D`, `KRONOS*` -> `RotatingPhasedArray`.
      - BMD-capable naval arrays (`SPY-1*(BMD)`, `SPY-6(V1/V4)`, `SPY-7*`, `eu_smart_l_mm`) -> `MaxElevationDeg = 83°`.
50. **Overlay layout, counters & backwards compatibility (Passes 5 & 6):**
    - *Invariant:* Widen `RadarDebugOverlay` to `1240 px` (`Target` `160 px`, `Domain` `82 px`) so `Scan`, `El°`, and `Flags` (`[ZENITH]`, `[BLIND]`, `[SCAN]`) never clip; reset `ScanLossEvents` and `ZenithBlindEvents` in `ClearMissionState()`; preserve optional-parameter backwards compatibility on `RadarProfile`, `RadarPropagationMath`, and header-based CSV loading in `RadarProfileCatalog.LoadCsv`.
51. **Combined blind-zone evaluation order + zero-distance & pure-zenith `NaN` guards (Pass 7):**
    - *Invariant:* Inside `RadarAntennaMath.EvaluateAntennaGainAndElevation`, NEVER skip `ElevationEnvelope` just because `ArrayScanLoss` already set `IsHardBlind = true` — evaluate both when both toggles are enabled so a target simultaneously inside a horizontal blind sector AND the overhead zenith cone still reports `IsInZenithBlindCone = true` (`SensorIssue.MaxAlt`). Return boresight (`ScanLossMult = 1f, ElDeg = 0f, IsHardBlind = false`) when `(tPos - sPos).sqrMagnitude < 1e-8f`, and guard `horizMag < 1e-4f` in `SideLookingDual` before normalizing the horizontal direction vector so a target straight overhead/underneath (`|el| = 90°`) never produces `NaN` in `azFromBeam`.
