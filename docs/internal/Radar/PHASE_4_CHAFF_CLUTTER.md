# SPEAR.Radar Phase 4 — Passive Chaff Clutter, Shadowing & CW Illuminator Attenuation

> **Status:** Implemented & Merged — Offline Verified (`382/382`, `0 B` GC) + Live QA `RD4-01`–`RD4-04` Passed ([Manual Sheet](PHASE_4_MANUAL_TEST.md))  
> **Scope:** Unified `SPEAR.Core` + `SPEAR.Radar` + `SPEAR.Seeker` (CW/SARH & RadioCommand Illuminator Path Loss) + Shared Zero-GC Chaff Cloud Registry  
> **Non-Goals:** No `WeaponSystemChaff` auto-launch rewrites, no air-dropped `Chaff Corridor` UI/ammo toggle yet (deferred to EW/Radar follow-up; will reuse this exact solver), no `ExtendedGuidance` compatibility, and zero phase-numbered identifiers (`Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`) in C# code, config keys, log tags, or UI labels.

---

## 1. Real-World Physics & Problem Statement

Passive chaff clouds (`SRBOC` Mk 182/214/216, `PK-10`, `MASS`, `726-4`, aircraft dipole bundles) are clouds of resonant metal-coated dipoles suspended in the air. They reflect and attenuate RF energy **equally for friendly and enemy radars**—creating a real tactical trade-off when a ship deploys chaff:

1. **Own-ship radar:** A fresh bloom ~70–150 m off the beam sits at minimal range ($1/R^4$ echo) and subtends tens of degrees in azimuth and **significant elevation angle**. Using exact 3D trigonometry, a cloud blooming at `80 m` AGL (`r_v = 40 m`, top `120 m`) `100 m` from a `25 m` mast spans $\theta_{\text{el}} \approx 8.5^\circ$ to $43.5^\circ$—so even a **high-altitude aircraft** at `10,000 m` alt / `15 km` range ($\theta_t \approx 33.6^\circ$) can be intersected along that bearing!
2. **Nearby escorts:** Looking past the same cloud from `2,000 m` away, its top elevation angle collapses to $\arctan((120 - 25)/2000) \approx 2.7^\circ$, putting it squarely inside the escort's **sea-skimmer / surface-search horizon gate** while leaving high-altitude air targets clear.
3. **CW Illuminators (`AN/SPG-62`, `STIR`, `MR-90`, `Mk 92`):** Most shipboard illuminators transmit in **X/Ku-band (8–18 GHz)**—the exact resonant band of naval self-defense chaff. Even when a ship's S-band PD tracker (`AN/SPY-1`) mostly sees right through X-band chaff, its slaved X-band CW illuminator beam shooting *through* a fresh own-ship bloom suffers **one-way path attenuation** (and non-Doppler/monopulse FCR receivers suffer backscatter clutter too).
4. **Active RF Repeaters (`Nulka`, `Sealem`, `C-GEM`):** Point RF repeaters directed at threat seekers—not dipole walls. They produce **zero** passive radar clutter and **zero** path shadowing.

### Live Engine Gaps Verified
- [`ChaffCloudManager`](../../../src/SPEAR.Seeker/State/ChaffCloudManager.cs) currently lives inside `SPEAR.Seeker` and only registers clouds when `SeekerPlugin.IsActive`.
- [`RadarPropagationPatch`](../../../src/SPEAR.Radar/Patches/RadarPropagationPatch.cs) and [`RadarPropagationMath`](../../../src/SPEAR.Core/RadarPropagationMath.cs) ignore active chaff clouds completely.
- [`SarhAndCommandPropagationPatch`](../../../src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs) evaluates `illumPos → targetPos` and `missilePos → targetPos` without intervening chaff path attenuation.
- [`RadarPropagationPatch.ShouldBypassRadar`](../../../src/SPEAR.Radar/Patches/RadarPropagationPatch.cs) intentionally bypasses slaved illuminators (`AN/SPG-62`, no receiver), so CW illuminator shadowing must live on the `illumPos → targetPos` leg in `SPEAR.Seeker` rather than trying to force `AN/SPG-62` through monostatic `SPEAR.Radar`.

---

## 2. Locked Physics Design (`SPEAR.Core/RadarChaffMath.cs`)

### 2.1 Cloud Eligibility & Shared Zero-GC Registry
- **Included:** `RfCountermeasureKind.PassiveShipChaff` and `RfCountermeasureKind.PassiveAirChaff` (`HasRfReturn == true` and live `effectiveRcsSqm > 0`).
- **Excluded:** `RfCountermeasureKind.ActiveRfRepeater` and `RfCountermeasureKind.NonRf` (`chaff_dircm`).
- **Symmetry:** Evaluated identically for own-ship, friendly consort, and enemy clouds.
- **Registry Ownership:** Promote the lightweight active-cloud registry + Harmony lifecycle hooks (`launchChaffEffect`, `instantiateChaffRound`, `OnUpdateEveryFrame`, `destroyObject`, `RelocationHandler.relocate`) out of `SPEAR.Seeker` into a shared runtime tracker active whenever **`RadarPlugin.IsActive || SeekerPlugin.IsActive`**. Kinematics remain owned by [`ChaffPhysicsMath.StepCloudKinematics`](../../../src/SPEAR.Core/ChaffPhysicsMath.cs).
- **Zero-cost fast path:** When `ActiveCloudCount == 0`, return neutral result immediately.

### 2.2 Exact 3D Ellipsoid & Elevation-Angle Geometry (No Altitude Shortcut)
Never assume a hardcoded target altitude cutoff (e.g., never write `if (targetAlt > 150f) skip`). Always evaluate true 3D ray/ellipsoid geometry from the **live** sensor/illuminator position and **live** cloud `PositionU` (since ship chaff blooms at vanilla's burst center and sinks slowly, never assume `20 m` height):

- Default cloud semi-axes (`[Gameplay Estimate]`, scaled smoothly by bloom envelope):
  - `PassiveShipChaff`: horizontal radius $r_h \approx 100\text{–}200\text{ m}$, vertical half-height $r_v \approx 35\text{–}55\text{ m}$ (bottom clamped at sea surface `y = 0`).
  - `PassiveAirChaff`: horizontal radius $r_h \approx 60\text{–}120\text{ m}$, vertical half-height $r_v \approx 25\text{–}40\text{ m}$.
- **Geometric check per cloud (radar at `sPos`, target at `tPos`, cloud at `cPos`):**
  - Compute 3D elevation angles from `sPos` to target ($\theta_t$) and to cloud vertical bounds:
    $$\theta_{\text{top}} = \arctan\!\left(\frac{h_c + r_v - h_s}{d_c}\right), \qquad \theta_{\text{bot}} = \arctan\!\left(\frac{\max(0, h_c - r_v) - h_s}{d_c}\right)$$
  - Compute horizontal azimuth separation `azErrDeg`, 3D angular half-width of the cloud (`cloudAzHalfDeg`, `cloudElHalfDeg`), and ray-to-ellipsoid intersection **chord length `chordM`** along `sPos → tPos` (strictly for `0 < projDist < targetDist`).
  - **Example (own-ship vs. escort):** For $h_s = 25\text{ m}$, $h_c = 80\text{ m}$, $r_v = 40\text{ m}$ ($h_{\text{top}} = 120\text{ m}$):
    - Own-ship ($d_c = 100\text{ m}$): $\theta_{\text{el}} \in [8.5^\circ, 43.5^\circ]$ → intersects a high-altitude aircraft at `10,000 m` alt / `15 km` range ($\theta_t = 33.6^\circ$), while a plane at `10,000 m` / `5 km` ($\theta_t = 63.4^\circ$) clears above.
    - Escort ($d_c = 2,000\text{ m}$): $\theta_{\text{el}} \in [0.4^\circ, 2.7^\circ]$ → only low-elevation horizon paths intersect; the `33.6^\circ` aircraft passes cleanly above.

### 2.3 Frequency-Band Coupling (`RfBand`)
Default resonant dipole weights for standard naval/air self-defense chaff (`[Gameplay Estimate]`, tuned primarily for X/Ku seeker bands with partial multi-band dipoles):

| Radar / Illuminator Band | Default Weight |
|---|---|
| `X`, `Ku`, `K`, `Ka` | `1.00` |
| `C` | `0.55` |
| `S` | `0.30` |
| `L` | `0.10` |
| `Uhf`, `Vhf` | `0.04` |
| `Unknown` | `0.60` |

*(Future air-dropped `Chaff Corridor` ammo profiles will supply their own broadband/low-band weight vector without changing `RadarChaffMath`.)*

### 2.4 Three Distinct RF Effects (No Magic Percentage Shortcuts)

1. **Same-Cell / Behind-Cloud Backscatter Clutter ($C/S$ masking):**
   - Applies when the cloud overlaps the radar's angular cell (`beamWidth/2 + cloudAngHalfDeg`) and lies **at or in front of** the target (`rCloudM <= rTargetM + rangeGateHalfM`).
   - Targets clearly **in front of** the cloud (`rTargetM < rCloudM - rangeGateHalfM`) receive only negligible range-sidelobe bleed.
   - **Doppler / MTI rejection vs. live cloud wind velocity:** Computes relative radial speed along radar LOS using actual cloud drift velocity `cloud.VelocityU`:
     $$\Delta v_r = |v_{r,\text{target}} - v_{r,\text{cloud}}|$$
     with finite turbulent dipole Doppler spread (`~12–18 kt` σ `[Gameplay Estimate]`):
     - `NonCoherentPulse`: `1.00×` (no Doppler rejection — heavily blinded in sector).
     - `Mti`: `~0.30×` outside `±30 kt` of cloud drift; full clutter inside.
     - `EarlyPulseDoppler`: `~0.12×` outside `±25 kt` of cloud drift; full clutter inside.
     - `ModernDigitalPd` / AESA: `~0.04×` outside `±20 kt` of cloud drift; full clutter inside (**still degrades** slow ships, helos, boats, and perpendicular-notching aircraft).

2. **Near-Field Own-Ship / Consort Saturation & Sidelobe Floor ($C/N$ elevation):**
   - At close range (`~70–500 m`), $1/R^4$ produces massive echo power. Apply a realistic **STC (Sensitivity Time Control)** near-range taper so receivers do not suffer `NaN`/infinite blindness across 360°, while still heavily elevating the noise floor in the cloud's bearing sector and leaking weakly into adjacent azimuths via antenna sidelobes:
     - `Mechanical2D` / `Mechanical3D`: ~`-18 dB` first sidelobe.
     - Monopulse / `EarlyPulseDoppler`: ~`-24 dB`.
     - `Pesa`: ~`-34 dB`.
     - `Aesa`: ~`-42 dB`.
   - Sum linear $C_{\text{chaff}}/N$ across contributing clouds with a soft dynamic-range cap.

3. **Two-Way (Monostatic) & One-Way (Illuminator) Path Attenuation:**
   - Triggered strictly when the ray actually intersects the cloud volume (`chordM > 0`, `rCloudM < rTargetM`).
   - Scales linearly with chord length, live dipole volume density (`effectiveRcsSqm / cloudVolume`), and band weight:
     - Sparse single bloomed seduction rocket: ~`0.3–1.0 dB` one-way (`~0.6–2.0 dB` two-way) in X-band (`[Gameplay Estimate]`).
     - Fresh dense bloom / stacked salvos or future corridors: ~`2–5+ dB` one-way (`~4–10+ dB` two-way).
   - **Doppler cannot reject path attenuation:** Even a Mach 3 target or `ModernDigitalPd` radar (and even an `AN/SPG-62` CW illuminator) loses SNR when shooting through the cloud volume.

### 2.5 Exact Range Equation Integration (`RadarPropagationMath.cs`)
Keep the existing 3-arg `CombinePowerSumRangeMeters(r0, rJam, clutterMult)` overload intact for backwards compatibility. Add an overload combining noise-floor elevation and path attenuation cleanly:
$$R_{\text{with chaff}} = R_{\text{ncj}} \cdot \left(1 + \frac{C_{\text{chaff}}}{N}\right)^{-1/4} \cdot 10^{-\text{atten}_{\text{2way,dB}} / 40}$$
(where same-cell $C/S$ masking combines additively into the clutter power ratio before clamping cleanly to `[0, min(R_clutter, R_jam)]`).

### 2.6 CW Illuminator & `RadioCommand` Self-Shadowing (`SPEAR.Seeker`)
Inside [`SarhAndCommandPropagationPatch`](../../../src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs):
1. **CW / SARH Illuminator Leg (`illumPos → targetPos`):**
   - Resolve the guiding radar's `RfBand` (via `RadarStateManager.ResolveProfile(guidingRadar)` or wavelength fallback from `_guidingRadar._radar._rp._waveLength`).
   - Call `RadarChaffMath.EvaluateOneWayPathAttenuationDb(clouds, illumPos, targetPos, band)` (zero Doppler bypass—true physical beam shadowing through own-ship, consort, or enemy passive chaff!).
   - Also evaluate **one-way path loss** on the missile-to-target return leg (`missilePos → targetPos`) using the seeker's band when `chordM > 0` (wait: avoid double-penalizing the target's own chaff cloud already handled by `PhysicalChaffPatch` competition—only attenuate intervening clouds strictly between the endpoint and target, separated from the target cell).
   - Convert total one-way path loss `totalOneWayDb` into a bistatic range factor `10^(-totalOneWayDb / 40)` applied to `eval.CombinedRangeMultiplier` (`SarhAndCommandPropagationPatch` range gate). Note: because the SARH illuminator leg is one-way in the bistatic radar equation ($P_r \propto P_{\text{tx}} / (R_i^2 R_m^2)$), $L_{\text{1way,dB}}$ reduces maximum missile-to-target range at fixed $R_i$ by $10^{-L_{\text{1way}}/20}$—and halves symmetrically across $R_i = R_m$ as $10^{-L_{\text{1way}}/40}$. Use exact leg-based power scaling (`10^(-illumLegDb / 20)` on `seekerMaxU` for fixed $R_i$, clamped cleanly to `[0.15, 1.0]`).
2. **Guiding Radar → Missile Link (`CheckRadioConnection`, `radarPos → missilePos`):**
   - For `RadioCommand` uplinks and SARH rear-reference links, apply modest one-way path loss when an intervening dense chaff cloud intersects `radarPos → missilePos` (with the guiding radar's band).
3. **Track / Lock Hysteresis:**
   - Do **not** hard-drop an engaged SARH missile on a single transient frame of attenuation—let the existing range-margin comparison and `SemiActiveRadarSeeker` / `CheckRadioConnection` coasting logic handle marginal breaks smoothly.

---

## 3. File Map & Minimal Implementation Scope

| File | Responsibility |
|---|---|
| `src/SPEAR.Core/RadarChaffMath.cs` *(new)* | Pure C# zero-GC 3D ray-ellipsoid geometry, elevation bounds, band table, Doppler vs. cloud drift velocity, STC/sidelobe clutter, and 1-way/2-way path attenuation |
| `src/SPEAR.Core/RadarPropagationMath.cs` | Add optional chaff evaluation input + chaff fields on `RadarPropagationResult` (`ChaffClutterRangeMult`, `ChaffAttenDb`, `IsChaffDegraded`) |
| Shared `ChaffCloudRegistry` (promoted from `src/SPEAR.Seeker/State/ChaffCloudManager.cs`) | Single zero-GC registry + lifecycle hooks active when `RadarPlugin.IsActive || SeekerPlugin.IsActive` |
| `src/SPEAR.Radar/RadarConfig.cs` | Add single domain toggle `EnableChaffClutter` (default `true`) under `[Radar.Propagation]` (shared with `ChaffCloudRegistry` via `SpearPlugin`) |
| `src/SPEAR.Radar/Patches/RadarPropagationPatch.cs` | Pass live passive cloud buffer, own-ship velocity, and class-scaled pulse range gate into `RadarChaffMath.EvaluateMonostatic` inside `ApplyJammingPropagationPatch.Postfix`; call `ChaffCloudRegistry.EnsurePruned()` |
| `src/SPEAR.Seeker/Patches/SarhAndCommandPropagationPatch.cs` | Apply 1-way passive chaff path attenuation on `illumPos → targetPos` (e.g., `AN/SPG-62`, `STIR`, `MR-90`) and `RadioCommand` uplink (`radarPos → missilePos`) |
| `src/SPEAR.Radar/UI/RadarDebugOverlay.cs` | Display active passive cloud count, chaff clutter dB, and path attenuation dB in `Ctrl+Shift+F6` |
| `src/SPEAR.Seeker/UI/SeekerDebugOverlay.cs` | Display illuminator chaff path loss (dB) when non-zero in `Ctrl+Shift+F7` |
| `tests/SPEAR.Core.Tests/` & `tests/SPEAR.Radar.Tests/` | Offline unit tests covering all invariants below |
| `docs/internal/Radar/PHASE_4_MANUAL_TEST.md` *(at impl time)* | Manual/QA verification sheet + `SPEAR-Radar-04-Chaff.ini` |

### Domain Naming Rule
Never use `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, config keys, log tags, or UI labels. Use domain names such as `RadarChaffMath`, `EnableChaffClutter`, `ChaffClutterRangeMult`, `ChaffAttenDb`, `IsChaffDegraded`, and `IllumChaffAttenDb`.

---

## 4. Mandatory Invariants & Pitfalls to Enforce

1. **No altitude shortcut:** High-altitude aircraft intersected by a close own-ship chaff bloom (`d_c = 100 m`, `h_top = 120 m` → up to `~43.5°` elevation) MUST be evaluated geometrically; only paths outside the cloud's 3D angular cone clear it.
2. **Use live cloud `PositionU.Y` and `VelocityU`:** Never hardcode ship chaff height or zero velocity—ship chaff settles slowly and drifts with wind.
3. **Never touch `ActiveRfRepeater` or `NonRf`:** `Nulka`/`Sealem`/`C-GEM` and `chaff_dircm` contribute `0` clutter and `0` path attenuation.
4. **Never bypass `AN/SPG-62` illuminator shadowing:** `SPEAR.Radar` bypasses slaved illuminators because they have no receiver; `SPEAR.Seeker` owns the 1-way `illumPos → targetPos` path loss for `AN/SPG-62` and all other SARH guiding radars.
5. **Avoid double-counting target-self chaff in `SPEAR.Seeker`:** `PhysicalChaffPatch` already models terminal resolution-cell competition on the target's own chaff. Only apply `RadarChaffMath` attenuation on intervening clouds along `illumPos → targetPos` (and `radarPos → missilePos`), never duplicating terminal seduction logic.
6. **Hot-loop zero-GC:** Stack/pre-allocated flat arrays only; no LINQ, no closures, no Unity `Physics.Raycast` in radar/illuminator loops.
7. **Monotonicity & numerical safety:** Guard against `d_c < 1 m`, `NaN`/`Infinity`, negative altitudes, and unbounded stacking across many overlapping rockets; higher RCS / closer range / worse band match / non-coherent radar must never produce a *longer* range.
8. **Symmetric Player/AI & Toggle Cleanliness:** When `EnableChaffClutter = false`, both `SPEAR.Radar` clutter/shadowing and `SPEAR.Seeker` illuminator shadowing return neutral (`1.0×` / `0 dB`).
9. **Sensor Info Range Graph Isolation:** Keep `PlotRadar` (`RadarSensorInfoUiPatch`) free of transient local chaff clouds unless an explicit sector-overlay UI is added later.

---

## 5. Verification Plan

### Offline Unit Tests
- **3D Pythagoras / Elevation cone:** Own-ship bloom (`d_c = 100 m`, `h_c = 80 m`, `r_v = 40 m`, `h_s = 25 m`) intersects target at `10,000 m / 15 km` (`33.6°`) and misses target at `10,000 m / 5 km` (`63.4°`); escort at `d_c = 2,000 m` misses `33.6°` and intersects low-elevation target at `<= 2.7°`.
- **Band roll-off:** `X`/`Ku` (`1.00`) > `C` (`0.55`) > `S` (`0.30`) > `L` (`0.10`) > `UHF`/`VHF` (`0.04`).
- **Doppler hierarchy:** Fast closing missile heavily degrades `NonCoherentPulse`, lightly affects `ModernDigitalPd`/AESA; slow helo/ship/notching jet inside `±20 kt` of cloud wind drift degrades even `ModernDigitalPd`/AESA.
- **Range asymmetry:** Target behind cloud suffers backscatter + path attenuation; target well in front of cloud is unaffected.
- **CW illuminator attenuation:** `AN/SPG-62` (X-band) beam shooting through own-ship X-band chaff loses `1-way` power even against a fast target where `AN/SPY-1` (S-band PD) maintains track.
- **Excluded kinds & edge cases:** `ActiveRfRepeater` and `NonRf` yield `0` clutter / `0 dB`; multi-cloud stacking stays finite, bounded, and monotonic; `EnableChaffClutter = false` restores neutral output.

### Manual / Live QA Mission (`SPEAR-Radar-04-Chaff.ini`)
- Legacy pulse ship vs. AESA/PD Aegis ship firing own SRBOC chaff with:
  1. Incoming sea-skimmer along the chaff bearing (pulse loses lock/range; PD holds against fast missile).
  2. High-altitude aircraft at ~`30–35°` elevation directly over the ship's close chaff bloom (confirms 3D elevation cone shadowing + X-band CW illuminator degradation vs. S-band PD tracker).
  3. Nearby escort `~1–1.5 nmi` away looking across the bloom at a low target (confirms friendly-radar impact at medium range while high-alt targets stay clear).
  4. `Nulka` launch confirms zero search-radar blinding wall.

---

## 6. Post-Implementation Audit & Live-QA Invariants

Recorded from the 38-bug logic/decompile audit (`9a1e90f`) and live Sea Power QA (`c5c4928`):

1. **Additive power-sum combiner (`S / (N + C + J + C_chaff)`):** Never multiply `rNcj` by `(1 + C_chaff/N)^(-1/4)`; add `chaffCn * p0` into the power sum so clutter/jamming-limited links are never double-penalized.
2. **Actual-loss `IsChaffDegraded` gate:** Set `IsChaffDegraded` only when `rAfterChaff < rNcjNoChaff * 0.98f` so jam-dominated contacts do not display misleading `[CHAFF x0.XX]` flags when `Final` is unchanged.
3. **Cubic near-field STC rolloff (`stc³`):** Use `NearFieldCnScale * stcWeight³` (`NearFieldCnScale = 0.055f`, `StcKneeMeters = 250f`) so low-band standoff radars (`UHF SPS-40` at `~1.2 km`) lose `< 4%` range from X-band blooms while own-ship `100–250 m` stays strongly saturated and range-independent same-cell `C/S` (`0.012f`) continues masking distant targets inside their own chaff.
4. **2D fan-beam elevation overlap & moving-host Doppler:** Non-3D search radars (`!Is3D && Antenna != Pesa && Antenna != Aesa`) suffer backscatter clutter across their vertical fan; moving/airborne radars subtract `sensorVelU` and project target vs. cloud velocities onto their respective LOS vectors.
5. **Exact ellipsoid geometry & sea clamping:** Use `asin(rH / cHorizM)` for angular half-width, spherical-cap volume (`ComputeSeaClampedEllipsoidVolume`) when `h_c < rV`, 4/3-earth curvature dip, gentle post-bloom expansion (`+1.5%/s`, capped `1.6×`), and reject non-finite positions/radii.
6. **Shared `ChaffCloudRegistry` lifecycle safety:** Preload `07_Countermeasures.csv` before starting `RadarPlugin`/`SeekerPlugin`; bind `[Radar.Propagation] EnableChaffClutter` once in `SpearPlugin` so `Seeker` honors it even with `Radar` disabled; delay passive radar snapshot publication until burst anchor (avoiding `d_c = 0 m` self-blinding); guard `PoolManager`'s `(0, -10000, 0)` initial position when `_numberOfEffects <= 2` and on un-anchored `RelocationHandler.relocate`; clamp IR decoy `dt <= 0.5 s` and step pre-anchor; never wipe the shared registry when shutting down only one sibling pillar; apply `3.0 s` soft-drop hysteresis on chaff-only connection loss in `SarhAndCommandConnectionPatch`.
7. **Live diagnostics layout:** `SeekerDebugOverlay` (`Ctrl+Shift+F7`) uses `1160 px` width and `145 px` `MP/Glint` column so `Illum -X.XdB` and `Retain` never clip.
