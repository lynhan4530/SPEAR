# SPEAR.Seeker Phase 2 — Verified RF Antenna Physics, Zero-Cheat Blind INS Coast & Real-Doctrine Salvo Programming

> **Status:** Implemented, Offline-Verified & Live-QA Verified (2026-12-16; Release DLL SHA-256 `A2309D4CC31492F1A826C1418B2F979F7B8C27C418BF93FDE19AC911CD2C528B`) — See [PHASE_2_MANUAL_TEST.md](PHASE_2_MANUAL_TEST.md)  
> **Pillar:** `SPEAR.Seeker` (Stage 2 Pillar #6) + Shared `SPEAR.Core` Foundation + 1-line `SPEAR.EW` cross-pillar seam  
> **Discovery Basis:** [SEEKER_DISCOVERY_AND_ANALYSIS.md](SEEKER_DISCOVERY_AND_ANALYSIS.md) · **Builds On:** [PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md](PHASE_1_CLUTTER_DOPPLER_MULTIPATH.md) (`521ab3f`)  
> **Realism Standard:** **Zero made-up data.** Every physical formula, hardware classification, gimbal override, and IMU drift rate is grounded in verified open-source aerospace/radar engineering literature or *Sea Power*'s own native parameters. Speculative actuator `deg/s` slew rates, arbitrary endgame probability taxes, and fictional inter-missile datalinks are explicitly excluded.  
> **Compatibility Policy:** Zero `.ini` overrides · Automatic Vanilla + Workshop support · **No *ExtendedGuidance* support** · Independent ON/OFF toggle + per-feature runtime switches with zero overhead when disabled.

---

## 1. Intent, Audited Engine Bugs & Scope

### Verified Live-Engine Gaps (`Seapower-Scripts.dll`)
Auditing `ActiveRadarSeeker.cs`, `SemiActiveRadarSeeker.cs`, `SeekerBase.cs`, `Missile.cs`, `MissileGroup.cs`, and `AmmunitionParameters.cs` revealed five concrete realism bugs:
1. **Vanilla mid-course live-altitude cheat (`Missile.cs:2954`):** During unguided or datalink-lost mid-course dead-reckoning (`ConnectionLost` or non-datalink flight), vanilla extrapolates horizontal position from frozen velocity — **but** line `2954` silently blends the **live target's `VisibleAltitude`** (`0.05 * live + 0.95 * cur`) every physics tick. A bandit diving from 30,000 ft to the deck after breaking datalink still gets tracked vertically.
2. **Vanilla post-lock-loss live-position cheat (`ActiveRadarSeeker.cs:89-93, 233`, `SemiActiveRadarSeeker.cs:139`):** After lock breaks (e.g., Phase 1 Doppler notch, look-down clutter, wave-crest shadow), vanilla holds and returns the stale echo for `2.0 s` **and** points `ActiveRadarSeeker`'s look vector directly at `_lastTrackedObject.transform.position` (the **live maneuvering target**) for `5.0 s` (`ANTENNA_COAST_TIME`). Meanwhile `SeekerBase.isInSensorFOV(..., ObjectBase)` (`SeekerBase.cs:656-667`) substitutes `AimPointGeoPosition` when `_strongestSensorEcho == null`.
3. **Hardware vs. DSP conflation in Phase 1 (`RfSeekerProfile.cs`):** Phase 1 mapped `RfSeekerGeneration.AesaDigital` directly to `AntennaKind.ElectronicallySteered`, mislabeling mechanically gimbaled planar slotted-array seekers (`AIM-120D`, `MBDA Meteor`, `SM-6`, `R-37M`, `MM40 Block 3c`) as AESA antennas, and lacked textbook off-boresight $\cos\theta$ aperture roll-off on true flat-plate AESAs (`AAM-4B`, `PL-15/16/17`, `R-77M`, `MICA-NG`, `AIM-260`).
4. **Omitted `SeekerGimbalFOV` & `InsDrift` defaults (`AmmunitionParameters.cs:1707, 2031`):** `394/429` ARH weapons omit `SeekerGimbalFOV` (defaulting to `90°` = `±45°`) and omit `InsDrift` (defaulting to `0°/min`), while SARH wave-shadow dropouts can trigger premature `CheckSelfDestruct` or `3.0 s` `SeekerTargetLongLost` AI re-firing even while the illuminator remains ON.
5. **No pre-launch BOL search-box stagger for non-`MissileGroup` AShMs:** Only `_maxGroupSize > 1` Soviet wolfpacks (`SS-N-19`, `SS-N-12`, `SS-N-22`) run `MissileGroup.CashIn()`. Bearing-Only Launch (BOL) salvos of conventional AShMs (`Harpoon`, `Exocet`, `YJ-83`, `Kh-35`) all run identical center-weighted searches and pile onto one ship, even though real naval fire-control computers (`AN/SWG-1`, `MEPS`, etc.) pre-program staggered search boxes at launch.

### Phase 2 Goals (Primary Focus: AA RF Missiles; Secondary: Authentic BOL Pre-Launch Programming)
1. **Truthful Antenna Hardware Classification & Textbook AESA Scan Physics (`SPEAR.Core`):**
   - Decouple **ECCM / DSP clutter-rejection tier** (`RfSeekerGeneration`) from **physical antenna steering hardware** (`AntennaKind`: `Mechanical` vs. `ElectronicallySteered`).
   - Only genuine AESA radar seekers (`AAM-4B`, `PL-15/16/17`, `R-77M`, `MICA-NG`, `AIM-260`, `PAC-3 MSE`, `Type 23 SAM`, explicit `aesa`) are tagged `ElectronicallySteered`; mechanically gimbaled slotted-array seekers with modern digital processing (`AIM-120D`, `Meteor`, `SM-6`, `R-37M`, `MM40 Blk 3c`) remain `Mechanical` while keeping their top DSP/ECCM tier (fixing the native UI badge from `"AESA"` to `"Adv Digital"` on non-AESA missiles).
   - Apply textbook phased-array off-boresight aperture projection loss ($R(\theta) = R_0 \cdot (\cos\theta)^{0.625}$, Skolnik *Radar Handbook* / Brookner) to true `ElectronicallySteered` flat-plate AESAs, while mechanically gimbaled dishes retain full aperture inside their gimbal limit.
2. **Cited Real-World Gimbal Limits Only (No Generic Invented Ladder):**
   - Detect explicit INI `SeekerGimbalFOV` and `InsDrift` via `IniHandler.doesKeyExist("Guidance", ...)` inside `loadWeaponParameters`, cached by `_ammunitionFileName` so `AmmunitionParameters.Create()` (`MemberwiseClone()`) clones inherit the exact flags.
   - Keep each weapon's authored INI / vanilla `±45°` gimbal untouched **except** for specific seeker families with verified open-source hardware figures (Section 3.2). No arbitrary `30°/45°/60°/70°` ladder and no speculative actuator `deg/s` numbers.
   - Enforce real gimbal cone limits identically in `ActiveRadarSeeker.searchForTarget`, `SemiActiveRadarSeeker.TryToLockOnTarget`, and `Missile.SetMissileCourse` via zero-mutation Prefix/Finalizer swap, preserving vanilla's pop-up horizontal projection (`_poppingUp || _hasPoppedUp`).
3. **Zero-Cheat Blind 3D INS Coast, Published Tactical IMU Drift & `[DL CUE]` Datalink Cueing:**
   - Remove both vanilla live-target cheats (`Missile.cs:2954` live altitude blend during unguided dead-reckoning, and `ActiveRadarSeeker.cs:89-93, 233` / `SemiActiveRadarSeeker.cs:139` live `_lastTrackedObject` pointing & 2 s stale-echo hold).
   - Coast blindly in 3D (`FrozenPos + FrozenVel * dt`) until the missile passes the predicted intercept basket or reaches Sea Power's existing `ANTENNA_COAST_TIME` (`5.0 s` ARH) / `10.0 s` `ConnectionLostForever` timeout (SARH, aborting immediately if `_guidingRadarSystem` turns OFF or becomes inoperable) — **zero invented coast-time tiers**.
   - On datalink-capable ARH missiles (`IsDatalink`) whose own active seeker is temporarily blinded (Doppler notch / clutter / wave shadow), an **unjammed** datalink (`!ConnectionLost`) with a live launcher/`SPEAR.CEC` track refreshes the coast basket and cues the seeker (`[DL CUE]`). A 1-line `SPEAR.EW` update (`EwDatalinkManager.cs:183`) lets EW datalink jamming evaluate active ARH uplinks when `_strongestSensorEcho == null`, breaking `[DL CUE]` back into pure blind INS coast (while leaving locked pitbull shots 100% untouched, and letting Bucket #8 1-hop comms relay rescue jammed uplinks).
   - Apply only published tactical-grade IMU gyro drift rates when INI `InsDrift = 0` and no launcher guidance is active (`0.050°/min` = `3°/hr` Cold War mechanical tactical IMU; `0.017°/min` = `1°/hr` modern tactical RLG/FOG IMU; `0.0°/min` for GPS-aided missiles; excluding pure `GuidanceType.None` `RadioCommand` SAMs).
4. **Secondary Feature — Authentic Pre-Launch BOL Search-Box Stagger (Zero Fake Inter-Missile Comms):**
   - Strictly skip `_inMissileGroup` / `_wasInMissileGroup` wolfpacks (`MissileGroup.CashIn()` untouched).
   - Keep **clicked-track (`RBL`, `_initialSetTargetObject != null`)** conventional AShM shots (`Harpoon`, `Exocet`, `YJ-83`, `Kh-35`, `RBS-15`, `Otomat`) **100% independent** — zero mid-flight sibling comms.
   - On **Bearing-Only (`BOL`, `_initialSetTargetObject == null`)** conventional AShM salvos, model authentic **pre-launch fire-control search-box staggering** (assigned once at `WeaponBase.CommonLaunchSettings` by launch order `0, 1, 2...` — `slot % 5` Center / Port / Starboard / Near / Far azimuth & range acquisition gates inside each missile's own physical cone, falling back to full cone only if the sector is empty, with zero mid-flight awareness of sibling targets).
   - Reserve true mid-flight collaborative target deconfliction (and ATR sinking-wreck deprioritization) strictly for verified Weapon Data Link swarm missiles (**`AGM-158C LRASM`** when configured as RF in Workshop packs).

### Explicit Non-Goals & Anti-Goals
- **Excluded by Realism Rule:**
  - **No speculative mechanical actuator `deg/s` slew rates** (exact hydraulic/electric motor `deg/s` for `AIM-7`, `AIM-54`, `AIM-120`, `SM-2` are classified; lock breaks occur deterministically from real gimbal limits, FOV, and 3D blind coast kinematics).
  - **No invented endgame `GetInterceptionChance` dice tax** (`Utils.GetInterceptionChance` retains Phase 1's physics-grounded `SeekerClutter` & `SeekerMultipath` only).
  - **No invented generation coast-time tables** (`2.5/5/8/12 s` dropped in favor of basket traversal + vanilla's existing `5.0 s` / `10.0 s` timeouts).
  - **No fake mid-flight inter-missile comms** on `Harpoon`, `Exocet`, `YJ-83`, `Kh-35`, or other non-networked AShMs.
  - **No hidden `Compartments._displacement` peeking** on unidentified contacts.
- **Deferred to Later Phases:** Phase 3 physical expanding chaff clouds & `AntiCountermeasuresBonus` normalization; Phase 4 `TVSeeker` / `LaserSeeker`; Phase 5 `IRSeeker` migration & ASuW IIR.
- **Technical Anti-Goals:** Never edit `.ini` files or persistently mutate shared `AmmunitionParameters`; never break `SPEAR.EW` / `SPEAR.CEC` / `SPEAR.RCS` / standalone-EW coexistence; zero heap allocations in hot loops.

---

## 2. Implementation Approaches Considered

| Approach | Summary | Trade-offs | Decision |
|---|---|---|---|
| **Approach A — Non-Destructive Prefix/Postfix Composition + `SPEAR.Core` Physics Engine** | Put hardware classification, AESA $\cos\theta$ scan loss, blind 3D INS coast/drift, and BOL search-box math in pure zero-GC `SPEAR.Core`. Keep vanilla `ActiveRadarSeeker.searchForTarget()` intact (`return true`); temporarily swap `_ap._seekerGimbalFOV` in Prefix/Finalizer around `searchForTarget` and `Missile.SetMissileCourse` (zero persistent mutation), gate `SeekerBase.isInSensorFOV(Vector3, Vector3, ObjectBase, bool, float)` to test real `obj.transform.position` against the blind-coast or locked look vector, fix live-altitude/blind-coast extrapolation in `Missile.CalcEstimatedTargetPosition` Postfix (`Priority.High`, before `SPEAR.EW`), guard SARH coast in `CheckSelfDestruct` + `SeekerTargetLongLost`, and apply pre-launch BOL search bias / LRASM swarm selection strictly on `_sensorEchoesInRange` in Postfix when `_lockedOnCountermeasure == null`. | Requires disciplined ThreadStatic scoping and Prefix/Finalizer cleanup, **but** preserves 100% coexistence with `SPEAR.EW`, `SPEAR.CEC`, `SPEAR.RCS`, `_sharedSensorLink` ECS tracks, and game updates, with zero duplicated vanilla code. | **Selected** |
| **Approach B — Full `ActiveRadarSeeker.searchForTarget()` Replacement (`return false`)** | Replace vanilla's entire search loop with a custom SPEAR method. | Duplicates ~180 lines of vanilla logic (`_sharedSensorLink`, `CheckMemorizedTarget`, HOJ, countermeasures, echo pooling) and risks breaking `SPEAR.EW` patches and future game updates. | Rejected |
| **Approach C — Load-Time `AmmunitionParameters` Mutation** | Overwrite `_seekerGimbalFOV` and `_insDrift` directly at load time. | Cannot fix vanilla's live-altitude or live-`_lastTrackedObject` dead-reckoning cheats, cannot model AESA $\cos\theta$ scan loss or `[DL CUE]`, and breaks runtime ON/OFF toggles. | Rejected |

---

## 3. Verified Physics & Open-Source Hardware Specification (`SPEAR.Core`)

### 3.1 Truthful Hardware Classification (`RfSeekerProfile.cs`)

Decouple **ECCM / Clutter DSP Tier** (`RfSeekerGeneration`, unchanged from Phase 1) from **Physical Antenna Steering** (`AntennaKind`), **GPS-Aided INS** (`HasGpsAidedIns`), and **Collaborative Swarm Link** (`HasCollaborativeSwarm`):

- **`AntennaKind.ElectronicallySteered` (True AESA Seekers Only):**
  - `AAM-4B` *(Japan MoD / Jane's — world's first AESA AAM, 2010)*
  - `PL-15`, `PL-16`, `PL-17` *(IISS / Jane's / TWZ — compact missile AESA)*
  - `R-77M` / `su_aa-12_m` / `aa-12_pd` *(Agat `9B-1103M-200PA` active phased array)*
  - `MICA-NG` (`mica-ng`) *(MBDA — AESA RF seeker)*
  - `AIM-260` *(reported next-gen AESA)*
  - `PAC-3 MSE` / `MIM-104F` / `Type 23 SAM` (`pac3_mse`, `mim-104f`, `type23_sam`, `type23_asam`)
  - Explicit `"aesa"` token in Workshop IDs.
- **`AntennaKind.Mechanical` (Mechanically Gimbaled Slotted/Parabolic Arrays):**
  - All other RF seekers, explicitly including **`AIM-120D` / `AIM-120C-8`**, **`MBDA Meteor`**, **`SM-6` / `RIM-174` / `AIM-174`**, **`R-37` / `R-37M` (`9B-1103M-350`)**, **`MM40 Block 3c`**, and **`LRASM`**. They retain `RfSeekerGeneration.AesaDigital` for their verified modern digital DSP / STAP clutter & ECCM capability, while displaying **`Adv Digital`** (instead of `"AESA"`) in the native seeker badge!

### 3.2 Cited Real-World Gimbal Half-Angles (Zero Blanket Override Ladder)

| Seeker / Missile Family | Cited Gimbal Half-Angle | Open-Source Basis | Rule When INI Explicitly Sets `SeekerGimbalFOV` |
|---|---:|---|---|
| `AIM-7F`, `AIM-7M`, `AIM-7P` Sparrow | `±55°` | NAVAIR SMC / open-source Sparrow technical references (`±55–60°`) | Keep INI value |
| `AIM-54A`, `AIM-54C` Phoenix | `±55°` | Open-source AWG-9 / Phoenix planar-array references (`±45–60°`) | Keep INI value |
| `AIM-120C`, `AIM-120D` AMRAAM | `±55°` | Open-source AMRAAM technical references (`±55–60°`; A/B stays vanilla `±45°`) | Keep INI value |
| `R-77`, `R-77M`, `R-37` (`9B-1348E` / `9B-1103M`) | `±55°` | Agat exhibition brochures (`±45–60°` track, `±60°` designation sector) | Keep INI value |
| True flat-plate AESA (`AAM-4B`, `PL-15/16/17`, `MICA-NG`, `AIM-260`) | `±60°` | Standard planar phased-array electronic scan boundary (`±55–60°`) | Keep INI value |
| `MM38`, `AM39`, `MM40` Exocet (`ADAC` family) | `±16°` *(azimuth scan)* | ESD `ADAC` technical documentation (`±16°` azimuth, `±10°` elevation) | Keep INI value |
| `R-27R` (`9B-1101K`), `Harpoon` (`AN/DSQ-28`), and all unlisted missiles | **INI / Vanilla (`±45°`)** | `9B-1101K` (`±45–50°`), `AN/DSQ-28` (`±45–49°`); no override where spec unavailable | Always INI / Vanilla |

- `HasExplicitGimbalFov` is detected via `IniHandler.doesKeyExist("Guidance", "SeekerGimbalFOV")` in `SeekerClassificationPatch` and cached by `_ammunitionFileName` (case-insensitive dictionary on `SeekerStateManager`, surviving `AmmunitionParameters.Create()` `MemberwiseClone()`).
- Always clamps `effectiveGimbalHalfDeg >= ap._seekerFOV * 0.5f` so narrow-gimbal entries never become smaller than the weapon's own beamwidth.

### 3.3 Textbook Phased-Array Off-Boresight Scan Loss (`SeekerKinematicsMath.cs`)

For true `AntennaKind.ElectronicallySteered` seekers steered to off-boresight angle $\theta$ (radians, `0 <= θ <= effectiveGimbalHalfDeg`):
- Per standard phased-array electromagnetic theory (Skolnik, *Radar Handbook*; Brookner, *Phased Array Radars*), projected effective aperture scales as $\cos\theta$ and two-way element/scan gain rolls off as $\cos^{2n}\theta$ ($n \approx 1.25$), scaling radar range ($R \propto G^{1/2}$) by:
  $$\text{ScanLossRangeMult}(\theta) = \big(\max(\cos\theta,\; 0.25)\big)^{0.625}$$
  - $\theta = 0^\circ \to 1.000$; $\theta = 30^\circ \to 0.914$; $\theta = 45^\circ \to 0.805$; $\theta = 60^\circ \to 0.648$.
- Applied inside `ActiveSeekerRadarEchoPatch` only for `AntennaKind.ElectronicallySteered` seekers (`Mechanical` dishes physically tilt their full aperture toward the target, so `ScanLossRangeMult = 1.0`).

### 3.4 Published Tactical IMU Gyro Drift Rates (`SeekerKinematicsMath.cs`)

Applied **only** when `EnableBlindInsCoastAndDrift` is true, `!HasExplicitInsDrift` (`ap._insDrift <= 0.0001f`), `ap._guidanceType != AmmunitionParameters.GuidanceType.None` (never drifts pure `RadioCommand` SAMs with no onboard INS), and the missile has no active launcher guidance (`!ap._midCourseCorrection.AllowsLauncherGuidance || missile.ConnectionLost.Value`):

| Missile IMU Class | Drift Rate | Published Engineering Grade Basis |
|---|---:|---|
| **GPS-Aided Modern INS** (`AIM-120D`, `Harpoon Blk II` `84G/L/N`, `MM40 Blk 3/3c`, `RGM-109E`, `LRASM`, `YJ-18`, `Kalibr`, `RBS-15 Mk3`) | `0.000°/min` | GPS-aided INS eliminates long-term free-inertial heading drift |
| **Modern Solid-State Tactical RLG / FOG IMU** (`ModernMonopulsePd` / `AesaDigital` without GPS) | `0.017°/min` (`1.0°/hr`) | Published tactical-grade RLG/FOG IMU bias stability (`0.1–1.0°/hr`) |
| **Cold War Mechanical Strapdown Tactical IMU** (`ConicalScan` / `EarlyMonopulsePd`, e.g., `RGM-84A/C` MGU, `MM38/AM39`, `AIM-54A`) | `0.050°/min` (`3.0°/hr`) | Published tactical-grade Cold War IMU bias stability (`1–10°/hr`) |

- **Zero step-jump clock:** Uses `elapsed = (ap._midCourseCorrection.AllowsLauncherGuidance && missile._initialSetTargetObject != null) ? (now - missile._lostGuidanceTime) : (now - missile._launchTime)` (matching `Missile.cs:2900, 2944, 2962`), rotating `_currentKnownTargetPosition` horizontally around `_launchPosition` by `missile._insDriftValue * driftDegPerMin / 60f * elapsed` degrees.

### 3.5 Zero-Cheat Blind 3D INS Dead-Reckoning, Coast & `[DL CUE]`

Stored per missile in value-type `InsCoastState` (zero allocations):
- `bool HasPriorLock`, `bool IsCoasting`, `bool DatalinkCued`
- `double CoastStartTime`
- `Vec3 FrozenPosU`, `Vec3 FrozenVelU`, `Vec3 PredictedPosU`
- `bool MidCourseFrozen`, `Vec3 MidCourseFrozenPosU`, `Vec3 MidCourseFrozenVelU`, `double MidCourseFreezeTime`

**Exact Zero-Cheat Rules:**
1. **Mid-Course Unguided / Datalink-Lost Dead-Reckoning (Fixes `Missile.cs:2954` live-altitude peek):**
   - While launcher guidance is active (`AllowsLauncherGuidance && !ConnectionLost.Value`), keep `MidCourseFrozen = false` and continuously snapshot the launcher-known target 3D position & velocity (`FrozenPos`, `FrozenVel`).
   - The instant launcher guidance drops (`ConnectionLost.Value == true`) or for unguided mid-course launches, freeze `MidCourseFrozen = true` and compute **pure 3D dead-reckoning** `predPos = MidCourseFrozenPosU + MidCourseFrozenVelU * dt` (with optional published IMU drift rotation from Section 3.4), keeping altitude strictly at `Clamp(predPos.y, minSafeAlt, maxAlt)` — **never reading `CurrentTarget.VisibleAltitude`** while blind!
2. **Terminal Lock-Loss Blind Coast (Fixes `ActiveRadarSeeker.cs:89-93, 233` & `SemiActiveRadarSeeker.cs:139`):**
   - Suppress vanilla's flat `2.0 s` stale-echo carry-over and prevent `_lastTrackedObject.transform.position` from aiming the seeker at the live target.
   - **Priority order when `_strongestSensorEcho == null` after lock loss:**
     1. **HOJ / EW Soft-Kill First (Standalone-EW Safe):** If `searchPassiveRadioEmissionTarget` acquired a HOJ echo on this tick OR `missile._deviationMagnitudeWithJam > 0.0001f`, do **not** enter INS coast (EW HOJ / soft-kill owns guidance).
     2. **Post-Pitbull `[DL CUE]` (Datalink-Capable ARH Only):** If `ap._midCourseCorrection.IsDatalink && !missile.ConnectionLost.Value && !missile.ConnectionLostForever.Value` AND launcher (`_launchPlatform` / `SPEAR.CEC`) holds a valid detected track on the target, refresh `FrozenPosU` & `FrozenVelU` from that live launcher track (`DatalinkCued = true`), cue the seeker look vector to the refreshed track, and keep `IsCoasting = true`.
     3. **Pure Blind 3D INS Coast:** Otherwise (`DatalinkCued = false`), extrapolate `PredictedPosU = FrozenPosU + FrozenVelU * dt` (+ subtle IMU drift from Section 3.4) and point the seeker look vector at `PredictedPosU` (never at live `target.transform.position`!).
   - **Coast Window (Zero Invented Tier Timers):**
     - **ARH:** Coasts until `dt > 5.0 s` (Sea Power's own `ActiveRadarSeeker.ANTENNA_COAST_TIME`) OR the missile flies past `PredictedPosU` (`Dot(PredictedPosU - missilePosU, missileVelU) < 0` within `0.5 nmi`). On expiration, seeker drops to forward boresight autonomous search (naturally hitting vanilla's `_maxBearingToTarget` / self-destruct if past the basket).
     - **SARH:** Coasts **only while the guiding illuminator stays ON and operational** (`_guidingRadarSystem != null && _guidingRadarSystem.IsOn.Value && !_guidingRadarSystem.Inoperable.Value && !ConnectionLostForever.Value`), up to `5.0 s` (strictly inside vanilla's `10.0 s` `ConnectionLostForever` timeout), so transient `1–3 s` wave-crest shadows or brief notch crossings do not falsely self-destruct SAMs. Turning the illuminator OFF aborts SARH coast immediately. Restoring lock during coast sets `_seeker._firstLockedOnTarget` if null so vanilla's `_targetLost` clears cleanly (`Missile.cs:1259`).
   - **Floating-Origin Safety:** `InsCoastState.ApplyRelocation(Vec3 deltaU)` shifts all stored Unity-space positions on `SeekerBase.onRelocate(Vector3 deltaPos)`.

### 3.6 Authentic Pre-Launch BOL Search-Box Stagger & LRASM Swarm (`SalvoDistributionMath.cs`)

**Strict Eligibility Gate:**
- `EnablePreLaunchBolSalvoSpread == true`
- `ActiveRadarSeeker` only, surface attack (`!missile._isTargetAirborne`, `ASuW`)
- `!missile._inMissileGroup && !missile._wasInMissileGroup` (Soviet heavy wolfpacks stay 100% under vanilla `MissileGroup.CashIn()`)
- `_lockedOnCountermeasure == null`
- Candidate pool = **only** valid surface vessel / surfaced-sub echoes already in `_sensorEchoesInRange` (`>= 2` candidates).
- Immutable RBL vs. BOL discriminator: `missile._initialSetTargetObject != null` (RBL) vs. `== null` (BOL).

**Two Strictly Authentic Modes (Zero Fake Comms):**
1. **Conventional AShMs (`Harpoon`, `Exocet`, `YJ-83`, `Kh-35`, `RBS-15`, `Otomat`, etc. — `HasCollaborativeSwarm == false`):**
   - **RBL (`_initialSetTargetObject != null`):** Untouched (100% independent seeker lock on the strongest echo in its gate).
   - **BOL (`_initialSetTargetObject == null`):** Pre-launch fire-control search-box stagger programmed once at `WeaponBase.init` using launch slot index `0, 1, 2, ...` (`slot % 5` → Center / Port-biased / Starboard-biased / Near-gate / Far-gate `+35%` selection weighting among physical in-cone echoes). Zero mid-flight sibling communication and zero sinking-hull discrimination.
2. **Verified Collaborative Swarm AShMs (`AGM-158C LRASM` only — `HasCollaborativeSwarm == true`, when configured as RF in Workshop mods):**
   - Uses Weapon Data Link sibling target deconfliction across in-cone echoes weighted strictly by **observed radar RCS (`sensorEcho._rcs`, never hidden displacement)**, plus ATR sinking-hull (`Compartments._isSinking`) deprioritization (`0.15×`) when an intact ship is in-cone.

### 3.7 4-Tier Provenance Contract & Forward-Compatible External `seeker_profiles.ini` Bridge

To handle classified real-world specs and omitted Workshop `.ini` fields without ever disguising an estimate as real-world data, every resolved seeker parameter tracks a `SeekerDataProvenance` enum (`External`, `Ini`, `Cited`, `Fallback`):

1. **`[Ext]` External `seeker_profiles.ini` / `seeker/*.ini` (Workshop Author Override — Forward-Compatible):**
   - Scans `<ModRoot>/seeker_profiles.ini` and `<ModRoot>/seeker/*.ini` across enabled mods (mirroring `ew_profiles.ini` and `cec_profiles.ini`), parsed in pure `.NET Standard 2.1` `SPEAR.Core` (`SeekerExternalProfileParser.cs`).
   - Section format: `[RfSeeker:<ammo_file_name>]` (case-insensitive) supporting optional keys: `Generation`, `Antenna` (`Mechanical` | `ElectronicallySteered`), `Band`, `GimbalHalfAngleDeg` (clamped `10–85°`), `InsDriftDegPerMin` (clamped `0–1°/min`), `HasGpsAidedIns`, `HasCollaborativeSwarm`.
   - **Forward compatibility:** Unknown section prefixes (e.g. future `[OpticalSeeker:*]` / `[IrSeeker:*]` in Phases 4–5) and unknown future keys are skipped cleanly without errors so the schema extends seamlessly across Phases 3–5.
   - Controlled by `[Seeker.ExternalProfiles]` (`EnableExternalProfiles = true`, `AllowExternalOverrides = false` — by default external mods can declare profiles for their own/unlisted missiles without hijacking built-in cited entries unless the user enables `AllowExternalOverrides`).
   - Shipped with an example `workshop/seeker_profiles.template.ini`.
2. **`[INI]` Explicit Ammunition `.ini` Value:** `SeekerGimbalFOV` / `InsDrift` authored directly in the weapon's `.ini` (`IniHandler.doesKeyExist`), never overwritten by `[Cited]` or `[Fallback]`.
3. **`[Cited]` Audited Open-Source Hardware Entry:** Matched from Section 3.1–3.2's cited open-source table.
4. **`[Fallback]` Universal Physics & Native Game Defaults:** Classified or unlisted Workshop missiles fall back transparently to Sea Power's native `±45°` gimbal (`±60°` if flat-plate AESA), native `5.0 s` / `10.0 s` coast timeouts, universal 3D blind kinematics & $\cos^{0.625}\theta$ scan law, and published IEEE/industry tactical IMU grade bands.
5. **Diagnostics Visibility:** `Ctrl+Shift+F7` (`SeekerDebugOverlay`) displays per-missile provenance (`±55° [Cited]`, `±45° [Fallback]`, `±60° [INI]`, `AESA [Ext]`) plus the external-profile load summary (`mods`, `files`, `profiles`, `clamped`, `blocked`, `warnings`).

---

## 4. Runtime Architecture & Harmony Hook Map

### 4.1 Files to Add / Update
- **`data/seeker_tables/02_RF_Seekers.csv` (Embedded Runtime Source via `SPEAR.Game.csproj`):**
  - Switch `SPEAR.Seeker` from embedding `data/ew_tables/missile_eccm_profiles.csv` (`496` rows) to embedding `data/seeker_tables/02_RF_Seekers.csv` (`564` rows, `+68` newer Workshop weapons, generated by [tools/scan_seeker_catalog.py](../../../tools/scan_seeker_catalog.py)) with `RfSeekerClassifier.LoadSeekerCsv(...)` — keeping automatic pattern + INI fallback for any brand-new unlisted Workshop missile and keeping `LoadCsv(...)` backwards-compatible for existing tests.
- **`src/SPEAR.Core/RfSeekerProfile.cs`** — Decouple `AntennaKind` from `RfSeekerGeneration` (fixing `AIM-120D`, `Meteor`, `SM-6`, `R-37M`, `MM40 Blk 3c` to `Mechanical` + `"Adv Digital"` badge); add `CitedGimbalHalfAngleDeg` (`0` = use INI/vanilla), `MidCourseInsDriftDegPerMin`, `HasGpsAidedIns`, `HasCollaborativeSwarm`, `HasExplicitGimbalFov`, `HasExplicitInsDrift`, and `SeekerDataProvenance` tags (`AntennaProvenance`, `GimbalProvenance`, `ImuProvenance`).
- **`src/SPEAR.Core/SeekerExternalProfileParser.cs` (NEW)** — Pure C# parser for `<ModRoot>/seeker_profiles.ini` & `<ModRoot>/seeker/*.ini` (`[RfSeeker:<ammo_file_name>]`), clamping bounds, forward-compatible unknown section/key tolerance, and `AllowExternalOverrides` protection.
- **`src/SPEAR.Core/SeekerKinematicsMath.cs` (NEW)** — `ComputeAesaScanLossRangeMult(offBoresightDeg)`, `InsCoastState`, `EvaluateBlind3DExtrapolation(...)`, `ComputeMidCourseDriftDeg(...)`, `ApplyRelocation(...)`.
- **`src/SPEAR.Core/SalvoDistributionMath.cs` (NEW)** — `SalvoCandidate`, `SelectBolStaggerTarget(...)` (zero sibling awareness), and `SelectCollaborativeSwarmTarget(...)` (`LRASM` only).
- **`src/SPEAR.Seeker/Data/SeekerExternalProfileLoader.cs` (NEW)** — Runtime mod-folder scanner loading `<ModRoot>/seeker_profiles.ini` and `<ModRoot>/seeker/*.ini` on startup / content reload (mirroring `EwExternalProfileLoader`) and exposing load summary to `SeekerDebugOverlay`.
- **`workshop/seeker_profiles.template.ini` (NEW)** — Commented Workshop modder template documenting `[RfSeeker:<ammo_file_name>]` keys and bounds.
- **`src/SPEAR.Seeker/State/SeekerStateManager.cs`** — Embed `InsCoastState`, `LastHojTime`, `LastOffBoresightDeg`, `LastAesaScanLossMult`, `IsGimbalLimited`, `EffectiveGimbalHalfDeg`, `SalvoSlotIndex`, and Phase 2 telemetry counters on pooled `SeekerTelemetryRecord`; add `_iniFlagsByAmmoName` dictionary (`HasExplicitGimbalFov`, `HasExplicitInsDrift`) surviving `MemberwiseClone()`.
- **`src/SPEAR.Seeker/State/SalvoCoordinator.cs` (NEW)** — Zero-GC fixed-capacity registry assigning pre-launch `SalvoSlotIndex` at `WeaponBase.init` (grouped by Taskforce + AmmoFileName + launch window `<= 20 s` + bearing `<= 25°`), and tracking live sibling targets strictly for `HasCollaborativeSwarm` (`LRASM`).
- **`src/SPEAR.Seeker/Patches/SeekerClassificationPatch.cs`** — Accept `IniHandler ini` in Postfix and cache `HasExplicitGimbalFov` / `HasExplicitInsDrift` by `_ammunitionFileName`.
- **`src/SPEAR.Seeker/Patches/ActiveSeekerPropagationPatch.cs`** — Multiply `sensorEcho._maxDetectionRange` & `_minBurnThroughRange` by `ComputeAesaScanLossRangeMult(offBoresightDeg)` for true `AntennaKind.ElectronicallySteered` seekers when `EnableGimbalAndAntennaPhysics` is on.
- **`src/SPEAR.Seeker/Patches/SeekerKinematicsPatch.cs` (NEW)** —
  1. `WeaponBase.init(ObjectBase, Vector3, AmmunitionParameters)` (Postfix): register non-group ASuW missiles in `SalvoCoordinator` to assign launch-order `SalvoSlotIndex`.
  2. `ActiveRadarSeeker.searchForTarget` (Prefix / Postfix / Finalizer): temporarily swap `_ap._seekerGimbalFOV = 2f * effectiveGimbalHalfDeg` (restored in Finalizer), set blind-coast look vector (preventing live `_lastTrackedObject.transform.position` cheat), suppress vanilla's `2.0 s` stale-echo hold, update `InsCoastState` / `[DL CUE]` in Postfix, and run `SalvoDistributionMath` strictly on `_sensorEchoesInRange` when `_lockedOnCountermeasure == null`.
  3. `Missile.SetMissileCourse` (Prefix / Finalizer): temporarily swap `_ap._seekerGimbalFOV = 2f * effectiveGimbalHalfDeg` (restored in Finalizer) so airborne lead clamping (`Missile.cs:2756`) matches cited gimbal limits.
  4. `SeekerBase.searchPassiveRadioEmissionTarget` (Prefix / Postfix / Finalizer): suspend our antenna FOV scope during passive HOJ search and record `LastHojTime` when HOJ acquires (standalone-EW safe).
  5. `SeekerBase.isInSensorFOV(Vector3, Vector3, ObjectBase, bool, float)` (Prefix, guarded by ThreadStatic scope): test **real** `obj.transform.position` (never substituting `_ammoObject.AimPointGeoPosition` during blind coast!) against the active look direction + `_ap._seekerFOV` beamwidth + `effectiveGimbalHalfDeg` off-boresight limit (preserving pop-up horizontal projection).
  6. `SemiActiveRadarSeeker.searchForTarget` & `TryToLockOnTarget` (extend `SarhAndCommandPropagationPatch.cs`): enforce cited gimbal limits, suppress vanilla's `2.0 s` stale hold, coast up to `5.0 s` while `_guidingRadarSystem` stays ON & operational (aborting immediately on illuminator OFF), and restore `_firstLockedOnTarget` on reacquire.
  7. `Missile.CalcEstimatedTargetPosition` (Postfix, **`[HarmonyPriority(Priority.High)]`** — runs before `SPEAR.EW` `TerminalMissileJammingPatch`): enforce pure 3D blind extrapolation during unguided/datalink-lost mid-course (eliminating `Missile.cs:2954`'s live-altitude peek) + published tactical IMU drift, and inject blind INS / `[DL CUE]` extrapolated aimpoint during terminal coast (skipping whenever `missile._deviationMagnitudeWithJam > 0.0001f` or HOJ active).
  8. `Missile.TerminalApproach.CheckSelfDestruct` (Prefix/Postfix guard) + `WeaponBase.SeekerTargetLongLost` (Postfix): prevent premature `_targetLost` self-destruct and `3.0 s` `IsDefeatedShot` AI re-firing during an active valid coast / `[DL CUE]` window (never extending past vanilla's `10.0 s` `ConnectionLostForever` cap).
  9. `SeekerBase.onRelocate(Vector3 deltaPos)` (Postfix): shift `InsCoastState` coordinates on floating-origin relocation.
- **`src/SPEAR.EW/State/EwDatalinkManager.cs` (Surgical 1-line cross-pillar update):**
  - Line 183: `if (missile?._seeker is ActiveRadarSeeker ars && ars.isActive() && ars._strongestSensorEcho != null) return false;` — locked pitbull seekers stay 100% immune to datalink jamming; un-locked/notched active ARH missiles can have their `[DL CUE]` uplink jammed by `SPEAR.EW` (and rescued by Bucket #8 1-hop comms relay).
- **`src/SPEAR.Seeker/SeekerConfig.cs`** — Add 3 `[Seeker.Physics]` toggles (all default `true`) plus `[Seeker.ExternalProfiles]` toggles:
  - `EnableGimbalAndAntennaPhysics`
  - `EnableBlindInsCoastAndDrift`
  - `EnablePreLaunchBolSalvoSpread`
  - `EnableExternalProfiles` (default `true`) & `AllowExternalOverrides` (default `false`)
- **`src/SPEAR.Seeker/Patches/SeekerLifecycleAndUiPatch.cs` & `src/SPEAR.Seeker/UI/SeekerDebugOverlay.cs`:**
  - Native `SeekerStatusViewModel` tags: `[GIMBAL LIMIT]`, `[DL CUE]`, `[COASTING Xs]`, `[REACQ]`, `[SCAN LOSS]`, `[BOL GATE]`, plus `"Adv Digital"` badge for non-AESA modern digital seekers (`AIM-120D`, `Meteor`, `SM-6`).
  - `Ctrl+Shift+F7` overlay: 3 live toggles, Phase 2 event counters (`Gimbal`, `AESA Loss`, `Coast`, `DL Cue`, `Reacq`, `BOL Gate`), external profile load summary line, and `Kin/State` column displaying per-missile provenance (`±55° [Cited]`, `±45° [Fallback]`, `±60° [INI]`, `[Ext]`).

---

## 5. Verification Plan

### Offline `.NET 8` Checks (`.\scripts\test-offline.ps1`)
1. **`SPEAR.Core.Tests`:**
   - Hardware classification audit: verify `AIM-120D`, `Meteor`, `SM-6`, `R-37M`, `MM40 Blk 3c` classify as `AntennaKind.Mechanical` (`Adv Digital` badge), while `AAM-4B`, `PL-15/16/17`, `R-77M`, `MICA-NG`, `AIM-260` classify as `AntennaKind.ElectronicallySteered` (`AESA` badge).
   - Cited gimbal overrides & INI override preservation (`AIM-7F/M`, `AIM-54`, `AIM-120C/D`, `R-77`, `Exocet ADAC`, unlisted → INI default).
   - Textbook AESA $\cos^{0.625}\theta$ scan loss curve + `Mechanical = 1.0`.
   - Zero-cheat blind 3D INS extrapolation (target diving/turning does NOT leak into predicted pos/altitude), published IMU drift (`0.050 / 0.017 / 0.0 °/min`), coast expiration, `ApplyRelocation`, and **0-byte GC** over 100,000 steps.
   - Pre-launch BOL search-box stagger (zero sibling comms), RBL untouched, `LRASM`-only collaborative swarm, `_inMissileGroup` exclusion, and **0-byte GC**.
   - `SeekerExternalProfileParser` tests: `[RfSeeker:*]` parsing, clamping warnings, `AllowExternalOverrides` protection, forward-compatible skipping of unknown future sections/keys, and 4-tier provenance precedence (`[Ext]` / `[INI]` / `[Cited]` / `[Fallback]`).
2. **`SPEAR.Seeker.Tests` & `SPEAR.EW.Tests`:**
   - All `564` embedded RF profiles from `data/seeker_tables/02_RF_Seekers.csv` pass updated hardware/gimbal/IMU/provenance checks (`23` True AESA, `83` Adv Digital Mechanical); existing EW datalink tests remain green with the 1-line `EwDatalinkManager.cs:183` guard.

### Live Sea Power QA (Batched Once After Clean Build)
Base-game mission `tests/manual/SPEAR-Seeker-02-Phase2.ini` + `docs/internal/Seeker/PHASE_2_MANUAL_TEST.md`:
- **SK2-01 (Hardware Classification & Cited Gimbal):** Verify `AIM-54A` (`±55°`, Mechanical), `AIM-7F` (`±55°`, Mechanical), `RGM-84C` (`±45°`, Mechanical), and Workshop `AIM-120D` (`Adv Digital`, Mechanical) vs. `PL-15` (`AESA`, $\cos^{0.625}\theta$ off-boresight scan loss); confirm pop-up Harpoon stays locked on terminal pitch-up.
- **SK2-02 (Zero-Cheat Blind 3D INS Coast vs. Diving/Turning Bandit):** Drop datalink or enter Doppler notch while target turns & dives → missile flies to frozen 3D dead-reckoned basket (`[COASTING Xs]`) instead of following live altitude or live `_lastTrackedObject`; reacquires (`[REACQ]`) only if target re-enters the real cone.
- **SK2-03 (`[DL CUE]` vs. EW Datalink Jamming):** Datalink-equipped ARH missile stays cued through a Doppler notch while unjammed (`[DL CUE]`); EW datalink jamming cuts it to pure blind INS coast.
- **SK2-04 (SARH Wave-Shadow Coast vs. Illuminator OFF):** Transient SS5 wave shadow on sea-skimmer lets `SA-N-6` coast cleanly while illuminator stays ON; switching the ship's illuminator OFF aborts coast immediately.
- **SK2-05 (Authentic BOL Pre-Launch Stagger vs. Pure RBL & Untouched Wolfpacks):** 8-missile `RGM-84C` BOL salvo spreads across Soviet SAG (`Slava` + `Krivak`s) via launch-programmed gates; clicked-track `RGM-84C` stays pure RBL; `SS-N-19` `MissileGroup` remains 100% untouched.
- **SK2-06 (Runtime Toggles & Zero Errors):** Toggling all 3 `[Seeker.Physics]` switches in `Ctrl+Shift+F7` produces `0` patch errors, `0` SPEAR exceptions, and stable FPS.

## Floating Surface Wreck Tracking & EW Dead-Target Decay Invariants (Issue #55)

- **Vanilla `ActiveRadarSeeker.cs:104` does not drop floating wrecks:** it only gates the cone-loss debug log. `createListOfPotentialContacts()` filters by `!isSubmerged()` (`Vessel.isSubmerged()`: `transform.position.y < -0.15f`) and `_hasControl` (which stays `true` through `Compartments.Sink()` / `setDestroyedFlag()` until `despawnObject()`).
- **`SPEAR.EW` `LockBreakCoast` / `GateWalking` must decay even when `currentTarget.IsDestroyed`:** previously, `RunContinuousTerminalDefense()` skipped all stage decay when `currentTarget.IsDestroyed` flipped `true`, permanently freezing `rec.CoastFrozenGeoPos` (at the target's death position) in `ApplyTerminalAimpointModification()` and causing follow-on salvo waves to fly astern of moving burning hulls. Always decay via `TerminalEwMath.StepInactiveJammerTerminalDecay(...)` and enforce the `LockBreakUntilTime` belt-and-suspenders guard in `ApplyTerminalAimpointModification()`.
- **Trackability helper (`SeekerKinematicsMath.IsFloatingSurfaceWreck` / `IsRadarTrackableTarget`):** destroyed vessels and surfaced submarines remain radar-trackable while `_hasControl && !isSubmerged()`. Submerged wrecks, despawned units, and destroyed aircraft return `false` immediately so INS coast cancels cleanly with no infinite loiter.
- **Third-party eager-removal guard (`ActiveRadarSeekerFloatingWreckContactPatch`, `SarhFloatingWreckContactPatch`):** mods such as `PLA & PLAN & PLAAF AEP` (`SubAmmunitionMod.EsmDeadObjectPatch`, Workshop `3789188689`) evict every `IsDestroyed` object from `ObjectsManager._listOfAllObjects` and short-circuit `UnitSensorCache.UnitsHaveDirectlLOS` to `false` the frame a ship takes a killing blow. `SeekerFloatingWreckRegisterPatch` tracks floating hulls (`setDestroyedFlag` → pruned on `isSubmerged()` / `!_hasControl` / `OnDestroy` / `destroyObject`), and the `createListOfPotentialContacts()` postfixes on `ActiveRadarSeeker` and `SemiActiveRadarSeeker` (ASuW mode) restore eligible floating wrecks using the same layer-10 terrain raycast as vanilla `UnitsHaveDirectlLOS` without patching third-party DLLs.
- **SARH unlocked boresight & wreck parity (`#61`, `0.27.4.0`):** `SarhSearchKinematicsPatch` mirrors `ActiveRadarSeekerKinematicsPatch` by passing `resetToBoresightIfOutside: !hasTrackedOrCoastLook` into `ResolveClampedLookDirection(...)` (preventing sideways `±45°` clamping when unlocked and not coasting) and using `IsRadarTrackableTarget(...)` instead of raw `!IsDestroyed` checks. Live-verified `2026-12-26` on Sea Power `[stable]` (`0.9.3-261216b`) with `SubAmmunition 1.0.0` active (`SPEAR-QA-Issue61-SarhIrWreck`, `SPEAR-QA-Krivak-Harpoon-Repro`, `SPEAR-QA-Alvand-Harpoon`: 3/3 PASS, `0` patch/runtime errors).
- **TV/EO & RadioCommand floating-wreck parity (`#63`, `0.27.5.0`):** `RadioCommandPhysicalChaffPatch` uses `!IsRadarTrackableTarget(...)` instead of raw `IsDestroyed`, and `TvSeekerFloatingWreckContactPatch` restores eligible floating wrecks on `TVSeeker.createListOfPotentialContacts()` reusing `SeekerStateManager.FloatingWrecks` for both missiles and guided bombs.
- **Steep-dive horizontal seeker geometry (`#63`, `0.27.5.0`):** `SeekerKinematicsMath.ShouldUseHorizontalSeekerGeometry` (strictly `false` for all AAW targets; `true` for ASuW when popping up, `_ignoreHeightDifferenceForTargetDist` is set, or diving from `>= 1,500 m`) and `IsTargetBehindBeam` (horizontal XZ dot product for steep-diving ASuW) are wired across all 7 seeker sites plus a scoped `_hasPoppedUp = true` swap around vanilla `ActiveRadarSeeker.searchForTarget()` so hypersonic/ballistic AShMs (`plan_yj-20`, `plan_yj-17`, `DF-21D`) do not hit false `121°` gimbal limits or instant `BALLISTIC ABORT` at dive initiation. Radar detection range remains true 3D slant range.
  - **Live `v0.27.5.0` range-envelope verification (`plan_yj-20` vs `Ticonderoga CG-47`, open Arabian Sea `20.0°N, 65.2°E`, `0` SPEAR errors):** `90 nmi` (`0/4` HIT, `BALLISTIC_ABORT=0`) is a physical loft/range overflight caused by Pacific 2027's `MaxLoftAlt=450,000 ft` / `EndAltitude=229,658 ft` / `AccelerationTime=55s` leaving `#91` at `199,468 ft` (`32.8 nmi` alt > `26 nmi` 3D `SeekerActiveRange`) through the SPY-1 zenith blind cone at `49 nmi` out; **`120 nmi`** (`#91` at `103,134 ft` / `10.6 nmi` horiz = `20.0 nmi` 3D slant) → **4/4 HIT (100%)**; **`180 nmi`** → **4/4 HIT (100%)**.
- **ATR vs non-ATR:** `ApplyBolOrSwarmSelection` includes floating wrecks with `isSinking = obj.IsDestroyed || (obj.Compartments != null && obj.Compartments._isSinking)` so conventional BOL/RBL AShMs continue homing on burning hulls while `LRASM` (`HasCollaborativeSwarm`) breaks sticky lock and switches onto intact ships even when a burning wreck has higher fire-boosted RCS.
- **Diagnostics:** Per-missile `CENTROID PULL`/`CENTROID CLEAR` (`SeekerConfig.VerboseLogging`) and `GATE WALK`/`LOCK-BREAK COAST` (`EwConfig.VerboseLogging`) logs are throttled to state transitions + `>= 1.0 s` active intervals with zero allocations when verbose logging is off.
