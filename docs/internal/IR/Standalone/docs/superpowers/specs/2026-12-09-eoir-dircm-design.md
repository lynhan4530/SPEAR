# Section 6.1 — EO/IR DIRCM (Directional Infrared Countermeasures) Design Spec

> **Date:** 2026-12-09  
> **Project:** `SP_DynamicIR` (`DynamicIrMod.dll`, standalone BepInEx + Anchor Chain plugin)  
> **Target Release:** `v1.2.0` (Post-Launch Enhancement 6.1)  
> **Status:** Reviewed (Builder Check Complete) — Pending User Approval

---

## 1. Intent & Why

In *Sea Power*, modern helicopters, maritime patrol aircraft, AEW&C platforms, heavy transports/tankers, and the `Su-57` rely purely on expendable flares (and in `SP_DynamicIR` Phase 2, passive HIRSS exhaust suppression) against infrared-guided missiles. In real-world modern combat, these high-value platforms carry active **laser-based Directional Infrared Countermeasures (DIRCM)**—such as `AN/AAQ-24 LAIRCM`, `AN/AAQ-45 DAIRCM`, `AN/ALQ-212 ATIRCM` / `CIRCM`, `L370 Vitebsk / President-S`, `Leonardo Miysis`, and the `Su-57`'s `101KS-O`.

DIRCM belongs strictly inside `SP_DynamicIR` (rather than `SP_DynamicEW`) so that **100% of IR seeker, thermal signature, solar spoofing, and IR countermeasure ownership stays inside `DynamicIrMod.dll`** with zero cross-mod conflict. Adding physically grounded DIRCM creates authentic modern tactical counterplay:
- Single shots from legacy MANPADS or Gen 1–3 IR AAMs/SAMs (`SA-7/14/16/18`, `Stinger`, `AIM-9B–M`, `R-73`, `R-27T/ET`) against DIRCM-equipped helicopters or `P-8A`/`A-50U` are routinely defeated via optical break-lock.
- Attackers must counter DIRCM using real-world tactics: **multi-missile salvos** (saturating turret channel limits), **top-down diving attacks** (exploiting ventral-turret dorsal blind arcs), **long-range coasting shots** (delaying UV MAWS cueing), **modern Gen 4/5 Imaging IR (IIR) seekers** (`AIM-9X`, `PL-10`, `IRIS-T`), or **RF-guided weapons**.

---

## 2. Goals, Non-Goals & Anti-Goals

### Goals
- Model closed-loop laser DIRCM strictly for verified modern real-world laser-DIRCM platforms (modern helicopters, modern heavy fixed-wing MPA/AEW/transports/tankers, and `Su-57 101KS-O`).
- Differentiate seeker generations accurately: high-probability hard optical break-lock against Gen 1–3 reticle/rosette-scan seekers vs. strong resistance (~15–25% break-lock) plus continuous mild tracking dazzle/jitter against Gen 4/5 Imaging IR (IIR) focal-plane-array seekers.
- Model physical counterplay limits: simultaneous turret channel caps (`1` vs `2` channels), elevation blind arcs (`> +35°` / `> +45°` dorsal blind cones on belly-mounted platforms vs. near-spherical coverage on `Su-57 101KS-O`), MAWS detection/slew delay (faster on burning rocket motors, later/closer on burned-out coasting missiles), and rain/fog/cloud laser attenuation.
- Deliver physical off-axis peel-off (`~25–45°`) and natural re-acquisition behavior across **both Vanilla *Sea Power* and *ExtendedGuidance*** with zero `.ini` overrides and zero GC allocations on hot paths.
- Surface active engagements cleanly via combat event log (`DIRCM JAM:` / `DIRCM DAZZLE:`), F10 `Dynamic IR` overlay telemetry, and an `EnableDircm` config toggle.

### Non-Goals
- **No 1980s Cold War omni-directional lamp IRCM ("disco balls")** such as `AN/ALQ-144` or `L166 Lipa` on legacy Cold War helicopters or `Su-25`.
- **No naval surface-ship EO/IR laser dazzlers** (`ODIN`, `HELIOS`, etc.).
- **No `E-2D Advanced Hawkeye` DIRCM** (verified real-world E-2D relies on ESM/radar/high-altitude ops rather than LAIRCM/DIRCM).
- **No 3D visible laser beam renderer** (real MWIR jamming lasers are invisible to the naked eye).
- **No flare-suppression AI** (DIRCM operates as an automatic layered defense alongside vanilla/*ExtendedGuidance* flares).

### Anti-Goals (Failure Conditions Even If Code Runs)
- **Frame-rate RNG inflation:** Rolling break-lock probability on every FixedUpdate tick so a 20% IIR chance turns into 99.9% over 2 seconds. Break-lock outcome per engagement MUST be evaluated fairly (single engagement roll / deterministic dwell threshold per `(defenderId, missileId)` engagement, not per-frame dice spam).
- **Phantom hits on jammed missiles:** Steering a vanilla missile off-course without clearing its seeker lock or letting `CalculateInterceptionChance` score a hit anyway.
- **Breaking `v1.1.0` Chase-the-Sun or undazzled *ExtendedGuidance* flare math:** DIRCM must never mutate normal target `Echo.IRIntensity` or disrupt `SunSeekerSpoofPatch`. (During active `DIRCM DAZZLE` on Gen 4/5 IIR seekers, adding a bounded `Echo.IRBackground` boost is an intentional layered-defense synergy with flares, per Section 5.4.)
- **Breaking EMCON:** Narrow-beam optical DIRCM must never emit RF or reveal the defender to radar/RWR/IRST sensors.

---

## 3. Technical Constraints

1. **Zero `.ini` Overrides:** All DIRCM platform classifications live in C# runtime caches (`ThermalProfileCatalog`), matching the architecture of Phases 1–4.
2. **Zero-GC Hot Loop:** `Missile.CalculateInterceptAimPoint`, `IRSeeker.searchForTarget`, and `ExtendedGuidance.Runtime.CaptureIR` execute synchronously on Unity 2022.3 Mono's main thread. No LINQ, closures, per-frame `new` allocations, or runtime physics raycasts.
3. **Harmony & Cross-Mod Coexistence:**
   - Lives solely in `DynamicIrMod.dll`; zero changes to `SP_DynamicRCS`, `SP_DynamicEW`, or `CecMod`.
   - Must work seamlessly both **with** and **without** *ExtendedGuidance* (`3784474738`) loaded, via `EgIrSeekerBridge` (`DynamicMethod` reflection bridge).
   - Must respect F10 Window ID `8943` (`DynamicIrOverlay`).
4. **Offline Testability:** All pure DIRCM physics (archetype arcs, MAWS range/slew, weather attenuation, seeker tier probabilities, peel-off geometry) must compile and pass deterministic unit assertions in `tools/ThermalCalibrationTest/` (`net8.0`, no Unity/SeaPower runtime dependency).

---

## 4. Approaches Considered

### Approach A — Dedicated `DircmPatch` + Pure `ThermalPhysicsMath` + `EgIrSeekerBridge` Extension *(Selected)*
- **Design:** Add value-type DIRCM profiles and pure math to `Thermal/ThermalTypes.cs`, `Thermal/ThermalPhysicsMath.cs`, and `Thermal/ThermalProfileCatalog.cs`. Add a standalone zero-GC `Patches/DircmPatch.cs` handling per-defender multi-channel turret allocation, threat prioritization, MAWS slew/dwell timers, Vanilla off-axis peel-off (`Missile.CalculateInterceptAimPoint` + `IRSeeker.searchForTarget`), and event logging. Extend `Patches/EgIrSeekerBridge.cs` with a zero-GC `DynamicMethod` applying optical break-lock (`Echo.Visible = false`) and Gen 4/5 IIR dazzle (`Echo.AimOffset` + `Echo.IRBackground`) inside `CaptureIR_Postfix`.
- **Trade-offs:** Clean separation from `SunSeekerSpoofPatch`, zero regression risk to verified Chase-the-Sun behavior, independent `EnableDircm` toggle, full Vanilla + *ExtendedGuidance* parity, and full offline calibration coverage.

### Approach B — Merge Into `SunSeekerSpoofPatch` as a Combined Optical Spoofing Module
- **Design:** Refactor `SunSeekerSpoofPatch.cs` into one shared optical-spoofing hook handling both sun-chasing and DIRCM inside a single state table.
- **Trade-offs:** Saves one Harmony prefix on `CalculateInterceptAimPoint`, but couples a stateless per-missile solar geometry check to a stateful per-defender multi-channel turret scheduler, raising maintenance complexity and regression risk on `v1.1.0` Chase-the-Sun.

### Approach C — Terminal Hit-Probability Modifier Only
- **Design:** Skip active steering and `EgIrSeekerBridge`; force misses at terminal proximity via vanilla `CalculateInterceptionChance` / `_deviationMagnitudeWithJam`.
- **Trade-offs:** Minimal code, but violates physical off-axis peel-off, natural re-acquisition, and *ExtendedGuidance* IIR dazzle parity.

---

## 5. Detailed Design (Approach A)

### 5.1 Platform Hardware Archetypes & Verified Roster

Three hardware archetypes define channel capacity, elevation blind arcs, laser class, and MAWS class:

| Archetype (`DircmArchetype`) | Simultaneous Channels | Elevation Coverage (Defender Local Frame) | Laser / MAWS Class | Real-World Examples |
|---|---|---|---|---|
| `None` | `0` | — | — | All 1980s Cold War platforms, `E-2D`, fighters (except `Su-57`), legacy helos (`SH-60B`, `Ka-27`, `SH-3`, `AH-1W`), ships |
| `SingleVentral` | `1` | `-90°` to `+35°` (`> +35°` dorsal blind arc) | Modern QCL + IR-MAWS (`DAIRCM`/`Miysis`/`Z-10ME`) or UV-MAWS | **USN/USMC `AN/AAQ-45 DAIRCM`** (`AH-1Z`, `UH-1Y`, `MH-60S`, `MH-60R`, `HH-60G/W` — IR-MAWS), single-turret helos (`AW159 Wildcat` `Miysis`, `NH90`, `EC725 Caracal`, `Z-10`, `Z-20T`) |
| `DualVentralHeavy` | `2` | `-90°` to `+45°` (`> +45°` dorsal blind arc) | Modern Dual-Turret QCL + Hardware-Accurate UV or IR MAWS | **UV-MAWS suites (`2.2 nmi / 1.6 s` coast):** `Ka-52` & `Mi-28` (`L370 Vitebsk / President-S`, `L370-2`), `AH-64E` & `CH-47F` (`ATIRCM`/`CIRCM`, `AAR-57 CMWS`), `CH-53K`, `MV-22B`/`CV-22`, `MH-60M`, `P-8A Poseidon`, `C-17`, `C-130J`/`MC-130J`/`AC-130J`/`HC-130J`, `KC-46`, `KC-135R` *(modernized only if distinct INI)*, `C-5M` (`AN/AAQ-24 LAIRCM`, `AAR-54`), `A-50U` & `Il-76MD-90A` (`President-S`).<br>**IR-MAWS suites (`3.5 nmi / 1.2 s` coast):** `E-7A Wedgetail` (`Miysis`+`Elix-IR`), `AW101 Merlin` (`Miysis`), `Saab GlobalEye`, `A400M`, `Y-20`/`KJ-3000` |
| `DualSphericalFighter` | `2` | `-90°` to `+90°` (full spherical dorsal + ventral coverage) | Modern QCL + Dual-Band IR-MAWS (`101KS-U`) | **`Su-57`** (`101KS-O` dorsal + ventral laser turrets) |

**Roster Verification Rule (Planning Step):**
Before implementing token matching in `ThermalProfileCatalog.BuildDircmProfile(ObjectBase obj)`, the planner/builder MUST scan all installed Vanilla and Workshop `aircraft/*.ini` and `helicopters/*.ini` filenames to verify exact token boundaries and ensure **zero false positives** on Cold War variants (e.g., `c-130h` / `kc-135a` / `a-50` baseline / `sh-60b` / `ah-1w` / `ch-47d` / `ch-53e` / `z-20f` ASW must NOT match modern `c-130j` / `a-50u` / `mh-60r` / `ah-1z` / `ch-47f` / `ch-53k` / `z-20t`).

Each `DircmProfile` struct stores:
- `DircmArchetype Archetype`
- `int MaxChannels` (`0`, `1`, or `2`)
- `float MaxElevationDeg` (`+35°`, `+45°`, or `+90°`)
- `float MaxLaserRangeNM` (`4.2–4.5 nmi` clear-sky baseline)
- `float CoastingMawsRangeNM` (`2.2 nmi` for UV-MAWS suites like `LAIRCM`/`AAR-54`, `CIRCM`/`AAR-57 CMWS`, and `President-S`/`L370-2` vs `3.5 nmi` for IR-MAWS suites like `DAIRCM`, `101KS-U`, `Miysis+Elix-IR`, and modern PLA IR-MAWS — *builder call: strict real-world sensor hardware*)
- `float BurnSlewSeconds` (`~0.8s`) and `float CoastSlewSeconds` (`~1.2s` IR-MAWS / `~1.6s` UV-MAWS)
- `float LaserPowerFactor` (`1.0` standard modern QCL; allows fine differentiation if needed, e.g., `0.90` compact vs `1.05` heavy dual-turret)
- `string DisplaySuiteName` (e.g., `"AN/AAQ-45 DAIRCM"`, `"AN/AAQ-24 LAIRCM"`, `"L370 Vitebsk"`, `"CIRCM"`, `"Miysis"`, `"101KS-O"`) — stored once in the cached profile (zero per-frame string allocation).

---

### 5.2 Covered Missiles & Guards

DIRCM evaluates **every** inbound missile meeting ALL of the following conditions:
1. `DynamicIrConfig.EnableDynamicIR && DynamicIrConfig.EnableDircm`.
2. Missile is launched, alive, and airborne (`missile != null && !missile.IsDestroyed && IsLaunchedRef(missile)`).
3. Missile has an **actively operating IR seeker**: `missile._seeker is IRSeeker && missile._seeker.isActive()` (this automatically covers MANPADS, IR SAMs like `SA-13`/`SA-N-5/10`/`FIM-92`/`RIM-116`/`HQ-10`, LOBL IR AAMs, **and** LOAL IIR AAMs like `AIM-9X Block II`, `MICA-IR`, `IRIS-T SLM`, `9M100` once they enter terminal IR homing, while ignoring mid-course INS/datalink flight before seeker activation).
4. Missile's current target (`missile.CurrentTarget ?? missile.CurrentIntendedTargetObject`) is a living `Aircraft` or `Helicopter` with `DircmProfile.MaxChannels > 0`.
5. **Not already sun-locked:** `!SunSeekerSpoofPatch.IsMissileChasingSun(missile.UniqueID)` (do not waste a turret channel on a missile already flying into the sun).
6. **Dual-Mode Passive-RF Guard (`RIM-116` / `HQ-10`):** If `seekerProfile.HasPassiveRfAntiMissileMode == true` AND the defending aircraft/helicopter has any actively emitting radar (`_obp._searchRadarSystems` or `_obp._targetingRadarSystems` with `!IsDestroyed && !Inoperable.Value && IsOn.Value`), the missile's passive-RF channel maintains guidance, so DIRCM cannot achieve hard break-lock (and skips/yields cleanly). When the defender is in EMCON (all radars off), `RIM-116`/`HQ-10` relies solely on its IIR seeker and is handled as a normal `ModernDualBandIir` threat.
7. **Post-launch grace window:** `GameTime.missionElapsedTime - missile._launchTime >= 0.25` (matches engine seeker activation stability).

---

### 5.3 Geometry, Weather, MAWS & Multi-Channel Turret Allocation

#### A. Coverage Arc Check (Defender Local Frame)
Using defender transform axes (`defender.transform.up`, `dirToMissile = (missilePos - defenderPos).normalized`):
- `elevationDeg = Mathf.Asin(Mathf.Clamp(Vector3.Dot(defender.transform.up, dirToMissile), -1f, 1f)) * Mathf.Rad2Deg`.
- Missile is inside coverage arc iff `elevationDeg <= profile.MaxElevationDeg`.
- Missiles diving steeply from above (`> +35°` on `SingleVentral`, `> +45°` on `DualVentralHeavy`) are in the **dorsal blind zone** and cannot be engaged by DIRCM (and are shown as `BLIND` in the F10 overlay).

#### B. Weather & Effective Laser Range
Reuse `TargetThermalEngine.SampleIrSeekerWeather(defenderPos, missilePos, out cloudRelation, out isRaining, out isSnowing, out isFog)`:
- Clear sky: `1.00x` laser range.
- Scattered cloud along LOS: `0.85x`.
- Broken / Overcast inside or across cloud deck: `0.55x` / `0.35x` (water droplets strongly scatter/attenuate MWIR laser beams).
- Rain (`0.72x`), Snow (`0.65x`), Fog (`0.45x`) stack smoothly with a minimum burn-through floor (`0.25x`).
- **Initial Cueing vs. Closed-Loop Track Retention (*builder call: real-world optical tracker physics*):**
  - Initial MAWS cueing requires `distNM <= (isBurning ? MaxLaserRangeNM : CoastingMawsRangeNM) * weatherFactor`.
  - Once MAWS has cued a turret onto a missile (`CuedByMaws = true`), the turret's own closed-loop EO/IR camera **retains optical track through motor burnout** out to `MaxLaserRangeNM * weatherFactor` (so a missile burning inside `4.5 nmi` does not vanish mid-slew when its motor ends, while a long-range shot launched outside `4.5 nmi` that burns out before entering range arrives dark and delays UV-MAWS cueing down to `2.2 nmi`).
  - Minimum arming/tracking distance: `0.15 nmi` (~280 m — point-blank snap shots inside ~280 m have no time to deflect).

#### C. Multi-Channel Turret Scheduler (Zero-GC)
Per defending unit (`defender.UniqueID`), track up to `MaxChannels` (`1` or `2`) active missile assignments:
- **Priority Metric:** Estimated Time-To-Go (`distMeters / Mathf.Max(100f, closingSpeedMps)`). Closest/most imminent threats inside range & coverage arc claim channels first.
- **Channel Retention & Preemption (*builder call*):** Once a turret channel locks onto a missile, it holds that channel until:
  1. The missile is **peeled off** (break-lock succeeded — channel frees after `0.4s` hold to jump to missile #2 in a salvo), OR
  2. The missile is destroyed, leaves the coverage arc or `MaxLaserRangeNM * weatherFactor`, or passes CPA (`closingSpeed <= 0` and distance increasing), OR
  3. The current missile is in **`Resisted`** (already exhausted its break-lock attempt and is only receiving IIR dazzle) and **any fresh unengaged missile** enters coverage — the turret immediately preempts the `Resisted` missile to jam the unengaged threat, OR
  4. Another unengaged missile becomes dramatically more urgent (`ttg_other < ttg_current * 0.55f` and `< 2.5s`).
- **Salvo Saturation:** If 2 missiles arrive simultaneously against a `SingleVentral` (1 ch) helo, or 3 missiles arrive against a `DualVentralHeavy` (2 ch) heavy/Ka-52/`Su-57`, the excess missile(s) remain unjammed while the channels work through their active engagements (`~0.8s slew + 0.6–1.0s dwell`).

---

### 5.4 Tiered Seeker Jamming Physics & Fair Engagement Roll

Each `(defenderId, missileId)` engagement transitions through 4 clean states:
1. **`Acquiring` (MAWS Slew):** Accumulates `SlewProgress` over `BurnSlewSeconds` (`~0.8s`) or `CoastSlewSeconds` (`~1.2–1.6s`).
2. **`Jamming` (Laser On Seeker):** Once `SlewProgress >= 1.0`, the laser illuminates the seeker and integrates `JamDwellSeconds`.
   - **Gen 4/5 IIR Dazzle (Immediate while `Jamming`):** Even before/without hard break-lock, a `ModernDualBandIir` seeker under active laser illumination receives mild continuous **optical dazzle** (subtle oscillating angular aim wander + elevated IR background noise, logged once as `DIRCM DAZZLE:`), reducing terminal precision without forcing an instant wild veer.
   - **Break-Lock Evaluation (Fair Single Roll at Dwell Completion):** When `JamDwellSeconds` reaches the seeker tier's required dwell time (`DwellRequiredSec`), the engine evaluates **one** deterministic/fair engagement outcome against `EffectiveBreakLockProb`:

| Seeker Tier | Required Laser Dwell (post-slew) | First-Attempt Break-Lock Prob (Clear, Mid-Range) | Max Break-Lock Rolls per Engagement | Dazzle While Illuminating? |
|---|---|---|---|---|
| `RearAspectEarlyMwir` (Gen 1/2: `AIM-9B/D/E/G/H/J/P`, `R-3S`, `PL-2/5B`, `Magic 1`) | `0.55 s` | **`0.88`** (cumulative `~98%` if 2nd attempt fits) | `2` (after `2.5s` cooldown + fresh dwell) | — (rapid break-lock) |
| `AllAspectCooledMwir` — Early Gen 3 (`AIM-9L`, `R-60`, `Strela`, `SA-13`, `Chaparral`) | `0.75 s` | **`0.80`** (cumulative `~96%` if 2nd attempt fits) | `2` (after `2.5s` cooldown + fresh dwell) | — (rapid break-lock) |
| `AllAspectCooledMwir` — IRCCM Gen 3 (`AIM-9M`, `R-73`, `R-27T/ET`, `Stinger`, `Igla`, `Mistral`) | `0.95 s` | **`0.72`** (cumulative `~92%` if 2nd attempt fits) | `2` (after `2.5s` cooldown + fresh dwell) | Subtle scaled aim wander |
| `ModernDualBandIir` — Gen 4/5 IIR (`AIM-9X`, `IRIS-T`, `PL-10`, `Python-4/5`, `MICA-IR`, `9M100`, `RIM-116`, `HQ-10`) | `1.35 s` | **`0.20`** (scaled by `LaserPowerFactor` & weather → `~15–24%`) | **`1` (hard cap — no re-roll inflation)** | **Yes** — subtle target-scaled dazzle + flare synergy (`DIRCM DAZZLE:`) |

- **Weather & Range Modifier on Probability:** Deep weather degradation or edge-of-envelope range (`> 80%` of effective laser range) smoothly scales break-lock probability down (`0.70x–1.00x`).
- **Hard Retry Cap (*builder call enforcing Branch 2a & Anti-Goal #1*):**
  - **Gen 4/5 IIR:** Strictly **1 break-lock roll** per `(defender, missile)` engagement. If it resists, the engagement stays in **`Resisted`** (continuous mild dazzle while a turret channel is free, immediately preemptable by fresh threats in a salvo) — preventing `9–14s` flights from inflating `20%` into `50%+`.
  - **Gen 1–3:** Up to **2 attempts** (if attempt #1 fails, enters `Resisted` for a `2.5s` cooldown, then resets `JamDwellSeconds = 0` and requires a full fresh `DwellRequiredSec` for attempt #2; if attempt #2 fails, stays `Resisted` permanently).
- **Subtle Target-Scaled `DIRCM DAZZLE` + Flare Synergy (*User Decision*):**
  - Aim-wander offset is scaled to the defender's body size (`~0.35–0.65 * defenderBodyRadius`, e.g., `~3–6 m` on a helicopter vs. `~7–12 m` on a `P-8A`) with slow, damped oscillation (`~0.6 Hz` so EG's `N = 4.0` ProNav does not amplify LOS rate into excessive misses). Resisted Gen 4/5 IIR shots still hit **`~80–85%`** when no flares are present.
  - In *ExtendedGuidance*, active `DIRCM DAZZLE` adds a bounded `Echo.IRBackground` boost on the defending target's echo (capped to `~20–30%` target SNR reduction), so popping flares simultaneously while dazzling an `AIM-9X`/`PL-10` yields authentic layered-defense flare synergy.
3. **`PeelOff` (Optical Break-Lock Achieved — Gimbal-Aware, *builder call*):**
   - Because Sea Power Gen 2/3 IR missiles carry `80°–110°` gimbal FOVs (`40°–55°` half-angle) and EG retains `SeekerMemory` for `3.0 s`, peel-off geometry differentiates cleanly by seeker generation:
     - **Gen 1–3 Reticle Seekers:** Computes a peel-off direction rotated **`max(38°, min(60°, gimbalHalfDeg + 8°))`** off the target's line of sight, sets **`PeelOffRemainingSec = 3.4f`** (exceeding EG's `3.0s` coast memory), and clears Vanilla `CurrentIntendedTargetObject` (matching Vanilla's own flare break-lock in `SeekerBase.cs:625–628`) so single mid-range Gen 1–3 shots stay cleanly broken instead of snapping back on frame 1 after peel-off.
     - **Gen 4/5 IIR (`ModernDualBandIir`):** Computes a peel-off direction rotated **`32°–40°`** off target LOS, sets **`PeelOffRemainingSec = 2.0f`**, and **preserves** `CurrentIntendedTargetObject` / EG memory so long-range (`2+ nmi`) wide-gimbal IIR missiles can naturally attempt re-acquisition if the turret switches to another missile and the target remains inside FOV/gimbal.
   - Emits a single yellow combat event log:  
     `DIRCM JAM: <Defender> (<SuiteName>) broke IR lock of <Missile> (<Launcher>) at <Dist> nm`
   - **Releases the defender's turret channel after a brief `0.4s` verification hold** so the turret immediately swings to engage missile #2 in a salvo!
4. **Post-Peel-Off Natural Re-Acquisition:**
   - During `PeelOffRemainingSec > 0`, the missile physically pulls hard onto the peel-off vector and its seeker lock is suppressed.
   - Once `PeelOffRemainingSec` expires:
     - Gen 1–3 missiles have turned past their gimbal/memory window and fly wide harmlessly (can only re-acquire if the target physically enters their narrow instantaneous boresight FOV).
     - Long-range Gen 4/5 IIR missiles whose turret switched to another threat resume normal Vanilla / *ExtendedGuidance* tracking and can naturally re-acquire if the target remains inside FOV/gimbal (and DIRCM can re-engage if a channel is free).

---

### 5.5 Dual Pipeline Execution (Vanilla + *ExtendedGuidance*)

1. **Vanilla Steering & Seeker Lock (`Patches/DircmPatch.cs`):**
   - **`Missile.CalculateInterceptAimPoint` (`Priority.High` Prefix, ordered cleanly after `SunSeekerSpoofPatch`):**
     - If `SunSeekerSpoofPatch.IsMissileChasingSun(uid)` → yield immediately to Chase-the-Sun.
     - Update DIRCM engagement state for this missile.
     - If state is `PeelOff`: steer toward `missilePos + peelOffDir * 1000f` (same proven pattern as `SunSeekerSpoofPatch`: `_maintainingHeight = false`, `_pitchAngle = setCourseTowardsPosition(...)`, update `CommandPosition`, return `false`).
     - If state is `Jamming` / `Resisted` with active **IIR Dazzle**: let normal intercept aim point run (return `true`), then apply a small, slowly damped (`~0.6 Hz`), target-radius-scaled lateral offset in a **Postfix** (`~0.35–0.65 * defenderBodyRadius`, i.e., `~3–6 m` on helos vs `~7–12 m` on `P-8A`) so vanilla resisted IIR shots still hit `~80–85%` without flares.
   - **`IRSeeker.searchForTarget` Postfix (Vanilla only, when `!ExtendedGuidanceDetector.IsLoaded`):**
     - While missile is in `PeelOff`, clear `_lockedOnTarget = null`, `_strongestSensorEcho = null`, `_lockedOnCountermeasure = null`, align `SeekerLookDirection` to the peel-off heading, and for Gen 1–3 seekers also clear `missile.CurrentIntendedTargetObject = null` (preventing both phantom `CalculateInterceptionChance` hits and instant gimbal snap-back on Gen 1–3).
2. ***ExtendedGuidance* Bridge (`Patches/EgIrSeekerBridge.cs`):**
   - Extend the existing `CaptureIR_Postfix` zero-GC `DynamicMethod` (which already loops over `Sample.Echoes` in place) to query `DircmPatch.QueryEgEchoEffect(missile, echoId, out bool hideEcho, out double aimOffX, out double aimOffY, out double aimOffZ, out double extraBg)`:
     - During **`PeelOff`**: set `echoes[i].Visible = false` for the defending target's `Id` (causing `EG_Infrared.Evaluate` to flag `LossReason.Obscured` and drop measurement cleanly; `3.4s` duration exceeds EG's `3.0s` memory coast for Gen 1–3 while `2.0s` preserves EG memory coast/re-acquisition for Gen 4/5 IIR).
     - During **IIR Dazzle**: add slowly damped (`~0.6 Hz`), target-radius-scaled offset to `echoes[i].AimOffset` (which `EG_Infrared.cs:248-251` already adds to measured angular direction!) and add a bounded `echoes[i].IRBackground` boost (capped to `~20–30%` SNR reduction for realistic laser-dazzle + flare synergy).
   - Because `Missile.CalculateInterceptAimPoint` (`Priority.High`) runs ahead of EG's guidance hook during `PeelOff`, EG missiles also physically yank off-course visually just like Chase-the-Sun!

---

### 5.6 Player Feedback, Config & Lifecycle

- **Config (`DynamicIrConfig.cs`):** Add `EnableDircm` (`true` by default, section `"Countermeasures"`), surfaced as a toggle in the F10 `Dynamic IR` overlay.
- **Event Log (`DM.Log`):**
  - `DIRCM JAM: <Defender> (<Suite>) broke IR lock of <Missile> (<Launcher>) at <Dist> nm` (`DM.EventLogFilters.Interception`, `"yellow"`).
  - `DIRCM DAZZLE: <Defender> (<Suite>) dazzling IIR seeker of <Missile> (<Launcher>) at <Dist> nm` (`DM.EventLogFilters.Interception`, `"cyan"`, logged once per missile engagement).
- **F10 Diagnostic Overlay (`DynamicIrOverlay.cs`):**
  - When a DIRCM-equipped aircraft/helicopter is selected, show a compact `--- EO/IR DIRCM ---` block: suite name (`AN/AAQ-45 DAIRCM`, `L370 Vitebsk`, `101KS-O`, etc.), archetype & channel usage (`Active: 1 / 2 ch`), dorsal blind arc (`>+35°` / `>+45°` / `Spherical`), active tracked missiles with state (`SLEW` / `JAM` / `DAZZLE` / `PEEL` / `BLIND` / `SATURATED`), and session totals (`Jams` / `Dazzles`).
- **Lifecycle Cleanup (`LifecycleAndUiPatch.cs` & `Plugin.cs`):**
  - `DircmPatch.RemoveUnit(uniqueId)` on `ObjectBase.OnDestroy` and `ObjectBase.destroyObject` (cleaning both defender channel slots and missile states).
  - `DircmPatch.ClearAll()` on `SceneManager.sceneUnloaded`.

---

## 6. Verification & Knowledge Base Plan

1. **Offline Calibration Suite (`tools/ThermalCalibrationTest/`):**
   - Assert elevation blind arcs (`SingleVentral > +35°`, `DualVentralHeavy > +45°`, `DualSphericalFighter` all-aspect).
   - Assert MAWS burn vs. coasting range and slew times, plus rain/fog/overcast laser attenuation.
   - Assert monotonic seeker-tier break-lock probabilities (`Gen 1/2 > Early Gen 3 > IRCCM Gen 3 >> Gen 4/5 IIR`) and weather/range scaling.
   - Assert deterministic peel-off vector deflection (`30°–42°` off target LOS) and channel saturation priority logic.
2. **In-Game Automated QA (`SeaPowerAgyMCP`):**
   - Verify 3 core live scenarios in *Sea Power* (with *ExtendedGuidance* active, `<= 10x` time scale, 0 log errors):
     1. Single Gen 3 IR missile (`AIM-9M` / `R-73` / `Stinger`) vs. `P-8A` / `Ka-52` / `MH-60R` → `DIRCM JAM:` fires and missile physically peels off and misses.
     2. Multi-missile salvo (2+ missiles vs. 1-channel `SingleVentral` or 3 missiles vs. 2-channel `DualVentralHeavy`) → turret saturates and excess missile tracks normally.
     3. Gen 4/5 IIR (`AIM-9X` / `PL-10`) vs. DIRCM platform → `DIRCM DAZZLE:` activates, seeker resists break-lock on most engagements, and `E-2D` / 1980s `SH-60B` show zero DIRCM.
3. **Self-Maintaining Knowledge Base:** Update `IR_DISCOVERY_AND_ANALYSIS.md`, `docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md`, and `CHANGELOG.md` alongside the implementation.

---

## 7. Left to the Builder

- Exact Harmony method priority ordering between `SunSeekerSpoofPatch` and `DircmPatch` (as long as Chase-the-Sun runs first or DIRCM yields to `IsMissileChasingSun`).
- Exact internal struct layout for zero-GC fixed-size defender channel arrays (e.g., `Channel0MissileId`, `Channel1MissileId` fields in a value struct to avoid array allocations per defender).
- Exact deterministic hash/PRNG seed formula for the single-roll-per-engagement break-lock check (must vary per `(defenderId, missileId, attemptIndex)` so repeated engagements aren't trivially identical, while avoiding per-frame re-rolling).
- Exact verified INI filename token lists derived from scanning the user's installed Vanilla + Workshop `aircraft/` and `helicopters/` folders during planning.
