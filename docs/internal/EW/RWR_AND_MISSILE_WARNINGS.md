# RWR & Missile Launch Warning Overhaul

[All EW docs](README.md) · [All SPEAR docs](../../README.md)

Status: **Implemented — crisp custom replacement cone for vanilla `RadarIlluminationWarning` (awaiting manual QA)** on branch `feat/ew-rwr-custom-cone`.

> **Handoff note for the next chat:** Read this spec before touching code. Every defect, data quirk, and seam invariant below was verified directly against `.game-ref/Seapower-Scripts/`, `src/SPEAR.*`, vanilla `original/systems/sensors.ini`, `original/ammunition/*.ini`, `original/vessels/*.ini`, `original/aircraft/*.ini`, `original/audio/voiceover/voice.ini`, `original/language_en/ui.ini`, and Workshop `sensors.ini`. Do **not** skip any invariant in the *Critical Pitfalls* section below.

## Goals

Replace Sea Power's thin, truth-leaking RWR and missile launch warnings with a unified, physically grounded warning engine in `SPEAR.EW`:

1. **Strict RF physics** — SARH `LAUNCH` fires only when the illuminating FCR/CW radar physically illuminates the unit; bursty mid-course datalinks stay silent; ARH missiles emit `PITBULL` only when their own seeker goes active; `RadioCommand` beams trigger `LAUNCH` along the guiding radar's bearing.
2. **Historical equipment-gated MAWS** — only platforms equipped with passive IR/UV MAWS, EODAS, 360° shipboard IRST, or DIRCM cueing (reusing `SPEAR.IR` catalogs) receive automatic plume launch warnings; Cold War and unequipped units rely strictly on RWR or visual/radar track of the missile.
3. **Full physical gating & bearing uncertainty** — LOS/horizon, band coverage (`_ep._frequencies`), receiver power/inoperability, look-through pauses and friendly co-band EMI (`EwReceiverModel.Reception`), mainlobe illumination geometry (including realistic wingman/escort spill — no cheating `CurrentTarget == target`), and deterministic tier-quantized bearing error shared across map wedges, OrderLog, voice callouts, and ELINT.
4. **Full AI parity** — remove the vanilla `ESM.cs:112` AI RWR skip and stop `AI.cs:3953` from populating `_dangerousMissiles` straight from `_incomingWeapons` ground truth.
5. **Vanilla-aligned 2D tactical map presentation** — subtle bearing wedges/strobes for player units (`Lock`, `Launch`, `Pitbull`, `MawsPlume` only; `Search`/`Track` hidden from map), reflecting receiver angular uncertainty and never leaking unclassified emitter names.
6. **Fixed alert cadence & optional synthesized RWR audio** — eliminate the global `Globals._lastIncomingMissileTime` silence bug and single 30 s per-unit `TargetedByRadar` cooldown (per-unit, per-bearing-sector cooldown with escalation override); keep native Sea Power voice alerts and add subtle optional procedural RWR tones for the currently selected friendly unit.

### Deferred Future Follow-Up

- **Optional dedicated radial RWR scope window** (heading-up for aircraft/helicopters, toggleable North-up for ships, concentric threat rings) is explicitly **deferred** to a separate future task. This overhaul delivers warnings strictly via the 2D tactical map, OrderLog, audio, and the existing ELINT table.

---

## Verified Vanilla Baseline Defects

All line references checked against `.game-ref/Seapower-Scripts/Seapower/`:

| Location | Current vanilla behavior / defect |
| --- | --- |
| `ESM.cs:112` | `if (_ep._isRWR && !_homeObject.IsPlayerObject) return;` — AI units never run their RWR. |
| `ESM.cs:169–243` | Binary lock/missile warning only; no `SEARCH` vs `TRACK` vs `LOCK` vs `LAUNCH` vs `PITBULL` separation; no band/EMI/beamwidth check. |
| `ESM.cs:229` | `MathF.Abs(rwrBearing - item2) < num3` — lacks 0°/360° wraparound. |
| `Taskforce.cs:732` | `_rwrBearings` is only cleared on taskforce refresh — stale bearings suppress warnings permanently after illumination stops. |
| `Missile.cs:1649–1661` | `IsGivingRWRWarning` leaks `base.CurrentTarget == target` and returns `true` for `SemiActiveRadarHoming` whenever `_guidingRadarSystem != null && !ConnectionLost.Value`, triggering false `LAUNCH` during SM-2 mid-course datalink before CW illumination starts. |
| `RadarCalculator.cs:184–204` | `getSignalStrengthFromWeapon` passes the missile (`targetObject`) instead of the victim (`ownObj`) to `GuidanceTypeForTarget`, and hardcodes a ±5° yaw-only cone ignoring pitch/gimbal. |
| `SensorSystemRadar.cs:326–363` | Rotating `Search` radars spin `_mountObject`, and fixed phased arrays (`SPY-1`, `AESA`) keep `_mountObject` fixed to bow/panel — only single-dish `Targeting` radars call `AlignToTarget`. |
| `ObjectBase.cs:1866–1888` | `ThreateningMissile` setter only calls `RaiseMissileAlert()` when `!_reportedWeapons.Contains(value)` AND `value.CurrentTarget == this` — blocking re-alerts on state escalation (`MAWS` → `LAUNCH` → `PITBULL`) and blocking wingman mainlobe-spill alerts. |
| `ObjectBase.cs:2112–2122` | `RegisterRadarLockWarningSource` uses a single global 30 s per-unit cooldown (`_lastRadarLockAlertTime`) and announces rounded exact true bearing with no emitter/threat distinction. |
| `Aircraft.cs:1903`, `Vessel.cs:1390`, `ObjectBase.cs:2080` | `RaiseMissileAlert` shares a single fleet-wide `Globals._lastIncomingMissileTime` cooldown across all player units, spams OrderLog even when voice is muted, and `Vessel.cs:1398` leaks exact true bearing (without null-guarding `ThreateningMissile`). |
| `VoiceMessage.cs:489–523` | When `_simultaneousVoiceovers` is `false`, `QueueTransmission` does not deduplicate back-to-back calls — simultaneous locks across a convoy would queue a long audio backlog without a voice-channel anti-pileup floor. |
| `SensorSystem.cs:1249–1270`, `Missile.cs:2146` | `_isGuiding = true` is set on target assignment (even pre-launch) and every non-lost guidance tick (including SM-2 mid-course datalink), and `IsGuidingWeapon` only checks `IsOn.Value && _associatedWeapons.Contains(weaponObject)`. |
| `SensorSystemESM.cs:98–108`, `Submarine.cs:73` | Submarine ESM masts are only raised when `_state == State.Run` (`_isESMMastOut` is `protected`). Checking only `IsOn.Value` falsely gives submerged subs underwater RF warnings. |
| `ESM.cs:225` vs `PieGeometry.cs:12` | `ObjectBase._rwrBearings` stores **Unity grid yaw**, whereas `PieGeometry.Heading` expects **true compass heading** — mixing them causes up to ±15–30° LCC convergence error at high latitudes. |
| `AI.cs:3742` vs `AI.cs:3951–3957` | In `AI.AIDetection`, line 3742 legitimately adds sensor/visual `_threats` missiles, whereas line 3953 leaks `_incomingWeapons` directly into `_dangerousMissiles` via `IsGivingRWRWarning` with zero LOS/receiver/band/EMI checks. |
| `LandUnit.cs` | Land units never call `CheckForThreateningMissile()`, though `EwWarningManager` still tracks them directly for Counter-ARM parity. |
| `Taskforce.cs:728–736` | `updateDataLinkStart()` calls `taskforceObject._rwrBearings.Clear()` every datalink cycle — wiping externally synced bearings unless re-populated. |
| `sensors.ini` (`[AircraftRWR]`, `[VesselRWR]`, `[SPO-10]`, `[SPO-15]`, `[SPO-3]`) | Every USN aircraft (`F-14A`, `F/A-18A`, `EA-6B`, `E-2C`, `A-6E`, `F-4J`) uses generic `[AircraftRWR]` (`C-Band, X-Band`, `25°`). Strict band rejection would blind them to `S-Band` (`SPY-1`, `Top Plate`, `Top Pair` — 48 radars) and `Ku-Band` (Harpoon `RGM-84A/C/D` — 13 missiles)! Meanwhile `SPO-3` = `180°`, `SPO-10` = `90°`, `SPO-15` = `45°`, `AN/SLQ-32_RWR` = `10°` (`X, Ku` only). |
| `sensors.ini` (`[SPY-1A]`, `Mode=Illuminate`) | Vanilla sets `Mode=Illuminate` on *search* radars (`SPS-49`, `Top_Plate`, `Straight_Flush_Search`) and sets `Mode=Illuminate` on command-guided `Fan_Song_E`. Genuine mid-course datalink radars (`SPY-1A`) are marked by **`SensorSystem._isDatalinkGuidance` (`DatalinkGuidance=True`)**. |
| `sensors.ini` (`BeamWidth`) | 277/278 vanilla radars have valid `BeamWidth > 0`, but `targeting` median is **`1.1°`** (min `0.5°`). Strict `offAxis <= 0.55°` would falsely drop warnings during dish slew-lag. |
| Workshop `sensors.ini` (MAWS/EODAS/Pods) | Zero Workshop MAWS/EODAS/IRST/pod sensors set `HorizontalViewArc`/`VerticalViewArc` (all default to `(-181, 181)`), and `L402_101KS-U` is `Kind=ESM` while `101KS-L` / `EOTS` are `Kind=LaserDesignator`. Substring matching without `SensorSystemVisual` + explicit allow-list fails. |
| `EgBridge.cs:225` | `EgBridge.IsTerminalIlluminationDue(m)` returns **`true`** when `!EgBridge.IsActive`. Always guard with `EgBridge.IsActive` first. |
| `MapSourceSet.cs:317` & `MapRenderable.cs:16` | Changing stroke/fill/geometry without `MarkDirty()` logs an error in `Verify()`. `Map` and `SecondMap` have independent `DisplayMap.Zoom` values (`SeapowerUI.MapViewModel.Zoom`). |
| `voice.ini` (`ar_male_1`, `TargetedByRadar`) | `TargetedByRadar` and `MissileIncoming_Surface` speak bearing digits (`DIGITS` / `DIGITS_EXCITED`), while `MissileIncoming` and `MissileIncoming_Sam` do not. Some nations (e.g., `ar_male_1`) have an empty `TargetedByRadar` wav path. |
| `AmmunitionParameters.cs:99–146` | `MidCourseCorrection.RadioCommand` already sets `GivesRWRWarning = true`; `MidCourseCorrection.Datalink` already sets `GivesRWRWarning = false`. |
| `Missile.cs:1574` | `missile.IsMotorBurning` already tracks live rocket motor burn state. |

---

## Architecture

### 1. Threat State Machine (`WarningThreatState`)

Ordered by urgency (highest active state wins per emitter record and governs cooldown escalation):

| State | Physical trigger | 2D Map wedge | ELINT table | Selected-unit tone |
| --- | --- | --- | --- | --- |
| `None` | No active signal | — | — | — |
| `Search` | Scanning search radar illuminating receiver | Hidden | `SEARCH` | Silent |
| `Track` | TWS / FCR acquisition / rapid revisit (`Analog` misses LPI/AESA TWS) | Hidden | `TRACK` | Silent |
| `Lock` | Continuous FCR / targeting radar illumination within mainlobe | Amber wedge | `LOCK` | Periodic medium pulse |
| `Launch` | CW SARH illuminator active (`Mode.Illuminate` / pure CW dish guiding) OR `RadioCommand` steering beam within mainlobe | Pulsing red wedge | `LAUNCH` | Urgent alternating warble |
| `Pitbull` | Active radar seeker (`ActiveRadarHoming`, `isActive()`) illuminating receiver within seeker mainlobe | Fast pulsing bright red wedge | `PITBULL` | Rapid high-pitch chirp |
| `MawsPlume` | Passive IR/UV plume detection by historical MAWS/EODAS/360° IRST/DIRCM equipment | Orange/magenta wedge | `MAWS` | Double urgent beep |

### 2. Pure Physics & Bearing Uncertainty (`src/SPEAR.EW/Physics/WarningPhysicsMath.cs`)

Pure, allocation-free, unit-testable math (zero Unity scene calls):

- **`AngularDifferenceDeg(float a, float b)`** — exact shortest arc in `[0°, 180°]` (fixes 359°/001° wraparound).
- **`Wrap360(float deg)`** — normalizes bearings to `[0°, 360°)`.
- **`IsWithinMainlobe(float offAxisDeg, float beamWidthDeg, float sideLobeMarginDeg)`** — physical beam geometry check driven by `RadarParameters._beamWidth` (277/278 vanilla radars populate it; targeting median `1.1°`, min `0.5°`).
  - **Slew-lag grace & close-range sidelobes:** for a radar's **own assigned/guided target**, keep a ~5° slew-lag grace so dish lag during a high-G turn never drops a real `LOCK`/`LAUNCH`. For **non-target spill**, use `max(beamWidth * 0.5f, 1.5f)` plus a short-range sidelobe envelope (~10–12° inside `12 nmi`).
  - **Beam-axis rule (avoids `_mountObject.transform.forward` trap):** never test `_mountObject.transform.forward` for rotating `Search` radars, `DirectedSearch`/4-face phased arrays (`SPY-1`, `AESA`), or multi-channel FCRs guiding 2+ targets. Instead check array/FOV arc + angle from the radar to each actively guided/tracked target (`Vector3.Angle(toGuidedTarget, toUnit)`). Only use `_mountObject.transform.forward` for single-dish `Targeting`/CW illuminators.
- **`QuantizeBearing(float trueBearingDeg, float angularResolutionDeg, ReceiverTier tier, int emitterSeed, long timeBucket, out float halfErrorDeg)`**:
  - **Driven directly by vanilla `esm._ep._angularResolutionDegrees`** (`SPO-3` = 180° hemisphere, `SPO-10` = 90° quadrant, `SPO-15` = 45° octant, `VesselRWR`/`AircraftRWR` = 25°, `SLQ-32` = 10°), floored by tier accuracy (`Analog` ±15°, `EarlyDigital` ±5°, `Wideband` ±1.5°) *(gameplay estimate)*.
  - Deterministic per `(emitterSeed, timeBucket)` using a slow bucket (10–15 s) so bearings stay steady without flickering. Alert cooldowns key by `EmitterKey` (not `TrueDisplayBearingDeg`) so bucket drift cannot re-trigger alerts on the same stationary emitter.
  - Coarse sensors (`>= 45°` resolution) round spoken & OrderLog bearings to the **sector center** (e.g., `000`/`090`/`180`/`270` for `SPO-10`, `000`/`180` for `SPO-3`) so voice/OrderLog never imply false precision.
- **`CanAnalogDetectTws(RadarEccmTier radarTier, bool isLpi)`** — Analog RWRs miss modern TWS/AESA/LPI track modes until STT/CW illumination.
- **`ShouldFireAlert(double now, double lastAlertTime, WarningThreatState lastState, WarningThreatState newState, float baseCooldownSeconds)`** — per-unit, per-`EmitterKey` cooldown (broad sector fallback only for unkeyed sources) with immediate escalation override when `newState > lastState`.
- **`EvaluateMawsDetection(bool hasMawsEquipment, bool motorBurning, bool hasDualBandOrEodas, float rangeNm, float maxPlumeRangeNm, float maxGlideRangeNm, bool hasLos)`** — bright rocket boost (`missile.IsMotorBurning`) detected within `maxPlumeRangeNm` (~12–18 nmi); unpowered glide detected only by modern dual-band/EODAS/IRST within shorter `maxGlideRangeNm` (~5–8 nmi) *(gameplay estimate)*. Never trust `SensorSystemVisual.MaxRangeInMeters` (most Workshop MAWS/EODAS leave it unset!).
- **`EvaluateBandCoverage(Globals.Frequency emitterBand, List<Globals.Frequency> receiverBands, bool isGenericPlaceholder)`** — enforces explicit historical blind spots (e.g., `SPO-2` X-only, `WLR-1/6` missing Ku/Ka, `AN/SLQ-32_RWR` missing S), **except** normalizes generic vanilla placeholder entries (`[AircraftRWR]`, `[VesselRWR]`, `[SPO-15]`) to cover `S, C, X, Ku` so USN fighters (`F-14A`, `F/A-18A`, `EA-6B`, `E-2C`) are not blinded to `SPY-1` (`S-Band`) or Harpoon (`Ku-Band`). Add `ESMParameters` band normalization to `BandNormalizationPatch` for Workshop band strings (e.g., `I-Band`).

### 3. Equipment-Gated MAWS Catalog (`src/SPEAR.EW/State/MawsEquipmentResolver.cs`)

Uses an **explicit omni/wide-hemisphere allow-list** gated strictly to **`SensorSystemVisual` instances** (verified against Workshop `sensors.ini`: zero Workshop MAWS/EODAS/IRST/pod entries define `HorizontalViewArc`, `L402_101KS-U` is `Kind=ESM`, and `101KS-L`/`EOTS` are `Kind=LaserDesignator` — so substring matching alone or reusing `ThermalProfileCatalog.ModernDualBand` would falsely grant MAWS to `ATFLIR`, `SNIPER`, `LITENING`, `AAQ-40 EOTS`, and laser designators!):

- Matches `SensorSystemVisual` names against genuine passive missile-warning / 360° IRST suites (`AAR-47`, `AAR-54`, `AAR-57`, `MAWS`, `EODAS`, `AAQ-37`, `NG_DAS`, `101KS-P`, `101KS-V`, `Vampir`, `eu_sirius`, `eu_gatekeeper`, `EOMS_NG`), verifying `IsOn.Value && !Inoperable.Value && !IsDestroyed`.
- Checks `DircmEquipmentCatalog.GetSuiteName(unit._obp._objectIniName)` — units carrying modern DIRCM (`LAIRCM`/`DAIRCM`/`CIRCM`/`101KS-O`) inherently carry missile-warning sensors to cue the laser turret.
- Distinguishes **UV/Early-MWIR plume-only MAWS** (requires `IsMotorBurning`, capped `~12–18 nmi`) from **modern dual-band EODAS / 360° IRST** (also tracks hot post-burnout missile skin within `~5–8 nmi`).
- Cached per unit (`ConditionalWeakTable`) on initialization/reload — zero string allocations in hot loops.
- **UI access:** `EwUnitStatusTabPatch` shows the `ELINT` button and `Passive intercepts` card whenever `EwPassiveIntercepts.HasReceiver(...) || MawsEquipmentResolver.HasMaws(_unit)` so MAWS-only helicopters can still inspect warnings.

### 4. Unified Warning State & Tracker (`src/SPEAR.EW/State/EwWarningManager.cs`)

Single source of truth for **both player and AI units**, updated on a throttled cadence (`~0.25–0.5 s`, never per-frame raycasts, zero ECS `TrackComponent` allocations for AI):

- **All passive RF receivers eligible (not just `_isRWR`):** evaluate both `_ep._isRWR` receivers (typical on aircraft) **and** passive shipboard/sub/EW ESM receivers (`AN/SLQ-32`, `WLR-8`, `AN/ALQ-218`, etc., which have `_isRWR = false` in vanilla data).
  - **Passive receiver power & submarine mast gate:** require `sensor.IsOn.Value && !sensor.Inoperable.Value && !sensor.IsDestroyed` (do **not** use `EwUnitStateManager.IsSensorEffectivelyOn`, which returns `true` for pending `_requestEnable` before spin-up). On `Submarine` units with `sensor._isSubmarineSensor`, require `sensor._state == SensorSystem.State.Run` so retracted masts never receive RF underwater.
- Tracks active `WarningEntry` records per unit (`ConditionalWeakTable<ObjectBase, UnitWarningState>`):
  - `EmitterKey`, `EmitterUnit` (internal only — never exposed in UI before classification), `SourceKind` (`Radar`, `ActiveSeeker`, `CommandBeam`, `MawsPlume`), `State`, **`UnityBearingDeg`** (grid yaw, strictly for `unit._rwrBearings`), **`TrueDisplayBearingDeg`** (converted via `EwUnitStateManager.UnityYawToDisplayTrueBearing`, then quantized — strictly for `PieGeometry.Heading`, OrderLog, voice callouts, and `EwElintWindow`), `HalfErrorDeg`, `Band`, `Strength`, `Classified`, `LastSeenTime`, `ExpiresAt`.
- Evaluates (null-guarding `_obp`, `_seeker`, `_ap`, `_radar._rp` everywhere):
  1. **RF radar/illuminator illumination** against every active hostile radar — **cheap filters first** (receiver active -> band match -> range <= horizon -> beam/FOV angle -> radar on & operable) before calling cached `UnitSensorCache.UnitsHaveRadarlLOS(...)`.
     - **Datalink-uplink exclusion:** if `radar._isDatalinkGuidance == true` (e.g., `SPY-1A`), treat it strictly as `Search`/`Track` (mid-course datalink uplink — never `Lock` or `Launch` CW illumination!).
     - **Missile-driven `Launch` vs `Lock` classification:** never rely on `_isGuiding` or `Mode.Illuminate` alone (`_isGuiding` is set pre-launch and during SM-2 mid-course datalink; `Mode=Illuminate` is set on vanilla search radars like `SPS-49` and `Fan_Song_E`). Inspect `radar._associatedWeapons` (ignoring destroyed/`ConnectionLost`/`ConnectionLostForever`):
       - `MidCourseCorrection.IsRadioCommand` -> `Launch` immediately.
       - `SemiActiveRadarHoming` with `!IsDatalink` (HATW like SM-1/SA-6/AIM-7) -> `Launch` immediately.
       - `SemiActiveRadarHoming` with `IsDatalink` (SM-2) -> `Launch` **only** when `(EgBridge.IsActive ? EgBridge.IsTerminalIlluminationDue(m) : m.getFlightStage() == FlightStage.TerminalApproach)`. *(Never call `EgBridge.IsTerminalIlluminationDue` without checking `EgBridge.IsActive` first!)*
       - Otherwise, active targeting radar with `_associatedTargets.Count > 0 && _isGuiding` -> `Lock`.
     - Beam-axis geometry creates realistic wingman/escort spill warnings without checking `CurrentTarget == unit`.
     - Hostile-taskforce filter preserved (matches vanilla `ESM.cs:99`) to prevent blue-on-blue taskforce self-clutter.
  2. **ARH active seeker illumination** (`ActiveRadarHoming`, `seeker.isActive()`): reads `missile._seeker` directly (never calls buggy `RadarCalculator.getSignalStrengthFromWeapon`, and does **not** require `CurrentIntendedTargetObject != null` so Bearing-Only/BOL AShMs in snake search still trigger `Pitbull`!). Uses **`_narrowSeekerFOV` (clamped `3°..15°`) when locked** and **`_wideSeekerFOV` (clamped `<= 45°`) when sweeping** (never `_seekerGimbalFOV`, which defaults to `90°`!). Flattens pitch on pop-up AShMs like `ActiveRadarSeeker.cs:78–83`.
  3. **MAWS IR/UV plume detection**: for equipment-gated units only, checks hostile missiles within LOS & range envelope (using `missile.IsMotorBurning` and dual-band flag) -> `MawsPlume`.
- **Automatic per-emitter expiry**: entries expire after a short hold window (`~4 s` for `Lock`/`Launch`/`Pitbull`/`MawsPlume`, `~8 s` for `Search`/`Track` *(gameplay estimate)*) instead of lingering until taskforce reset.
- **Native field synchronization**: keeps `unit._rwrBearings` (grid yaw) and `unit._dangerousMissiles` synced strictly from physically detected warnings (and re-syncs `_rwrBearings` after `Taskforce.updateDataLinkStart()` clears it!) so vanilla AI evasion, `EwAutoCrewManager`, and `EwCounterArmManager` obey real physics with zero flickering or cheating.
- **Direct alert dispatch (avoids `ThreateningMissile` setter trap):** OrderLog & voice alerts fire directly from `EwWarningManager` state transitions (per-unit, per-`EmitterKey` cooldown with immediate escalation override), so `MAWS` → `LAUNCH` → `PITBULL` escalations and wingman spill warnings always alert properly. Include a **short voice-channel anti-pileup floor** (`~2.5 s` for `TargetedByRadar` across units when `!_simultaneousVoiceovers`, while `Launch`/`Pitbull`/`MawsPlume` always preempt) so convoy-wide locks never create a 30 s audio backlog.
- **No recursion invariant:** `EwWarningManager` reads raw missile/seeker/radar state directly and **never** calls `missile.IsGivingRWRWarning(...)`.
- **Mission reset cleanup**: call `EwWarningManager.ResetMission()` and `EwWarningAudio.ResetMission()` directly inside `EwPlugin.ResetMission()` (`EwPlugin.cs:76–93`), alongside `EwElintJournal.ClearAll()`.

### 5. Harmony Hooks (`src/SPEAR.EW/Patches/WarningOverhaulPatch.cs`)

Zero collision with `EsmInterceptPatch`'s strict IL transpiler on `ESM.createPassiveESMContacts` — **no** second transpiler on `ESM.createPassiveESMContacts` and **no** fragile transpiler on `AI.AIDetection`:

- **`ESM.createPassiveESMContacts` Postfix**: leaves `EsmInterceptPatch` completely untouched for player passive ESM/ELINT; immediately re-syncs player `unit._rwrBearings` and filters `_dangerousMissiles` from `EwWarningManager` so vanilla's raw bearing/wraparound writes cannot leak through. AI warnings run directly in `EwWarningManager` with zero ECS track allocations.
- **`Missile.IsGivingRWRWarning` Postfix**: returns `EwWarningManager.IsMissileDetectedByUnit(target, __instance)` (receiver-aware, LOS/band/EMI-gated, strict RF mid-course silence, zero recursion). Automatically fixes:
  - `AI.cs:3953` (`_incomingWeapons` truth leak — while keeping legitimate sensor/visual `_threats` at `AI.cs:3742` intact!),
  - `ObjectBase.cs:7440` (`CheckForThreateningMissile` retention when illumination breaks or receiver is lost),
  - `EwCounterArmManager` and `EwAutoCrewManager` queries.
- **`Taskforce.updateDataLinkStart` Postfix**: re-populates `unit._rwrBearings` for each taskforce object from `EwWarningManager` immediately after vanilla clears it, preventing `EwAutoCrewManager.cs:385` flicker.
- **`EwCounterArmManager.cs:1151, 1260` consumer fix (CRITICAL):** `CounterArmMath.ClassifyObservedMissileThreat` uses `activeRadarSeekerEmitting` to *disqualify* pure passive ARMs (e.g., HARM). Change those two call sites to query `EwWarningManager.IsActiveSeekerDetectedByUnit(unit, m)` (strictly `Pitbull` active RF seeker emission!) instead of `m.IsGivingRWRWarning(unit)`, so an IR/UV `MawsPlume` or external CW illuminator `Launch` never misclassifies a passive ARM as an active-seeker missile!
- **`ObjectBase.RaiseMissileAlert` / `Aircraft.RaiseMissileAlert` / `Vessel.RaiseMissileAlert` Prefix**: safety gate suppressing duplicate/truth-bearing vanilla alerts (`ThreateningMissile` null-guard + no fleet-wide `Globals._lastIncomingMissileTime` lock), since `EwWarningManager` dispatches OrderLog and voice alerts directly on state transitions.
- **`ObjectBase.RegisterRadarLockWarningSource` Prefix**: suppresses duplicate vanilla alerts when `EwWarningManager` owns alert dispatch.

### 6. Procedural Selected-Unit RWR Audio (`src/SPEAR.EW/UI/EwWarningAudio.cs`)

- Zero external `.wav` assets: synthesizes short mono PCM `AudioClip` buffers once at startup via `AudioClip.Create`.
- Plays only the **highest-priority active state** on the **currently selected friendly unit**, with comfortable anti-fatigue cadence (not continuous screeching!):
  - `Lock`: brief single pulse every `~4.0 s`
  - `Launch`: urgent alternating warble every `~1.8 s`
  - `Pitbull`: rapid high-pitch double-chirp every `~0.9 s`
  - `MawsPlume`: distinct urgent two-tone beep every `~1.2 s`
- Routes to Sea Power's `AudioMixer` `SFX` group (fallback: scale by `OptionsIni.readValue("Audio", "MasterVolume", 1f) * OptionsIni.readValue("Audio", "SfxVolume", 1f)` — `OptionsManager` does not expose public float volume properties).
- Completely silent when paused (`OptionsManager.Instance.MuteSoundInPause` or `GameTime.timeScale == 0`), muted, at excessive time scale (`> 4×`), or when `EnableRwrAudioTones` is off.
- Respects `RwrAudioVolume` (`0..1`).

### 7. 2D Tactical Map Warning Wedges (`src/SPEAR.EW/UI/EwWarningMapRenderable.cs`)

- **Dedicated lightweight `MapRenderable` — separate from `EwMapRenderable`!**
  - One instance bound to `MainGameViewModel.Map.Sources` (using `Map.DisplayMap.Zoom` + `Map.DisplayMap.Center._latitude`), and one bound to `SecondMap.Sources` (using `SecondMap.DisplayMap.Zoom` + `SecondMap.DisplayMap.Center._latitude`), so dual/PiP maps at different zoom levels never render microscopic or giant wedges!
  - Keeps 10–12 Hz pulsing `MarkDirty()` redraws completely off `EwMapRenderable` (zero re-submission of jammer pies, radar envelopes, relay lines, or triangulation strobes), and **never** mutates stroke/fill without calling `MarkDirty()` (prevents `MapSourceSet.cs:317` errors).
  - Completely independent of `EwConfig.EnableMapOverlay` (`Alt+E`) — controlled solely by `EwConfig.EnableMapWarningWedges` (default `true`).
- Drawn **for ALL player units** (own pool of up to `64–96` wedges, NOT capped by `EwMapRenderable.MaxUnits = 16`), decluttered to `Lock`, `Launch`, `Pitbull`, and `MawsPlume` (`Search` and `Track` stay off the map):
  - Coalesce overlapping same-state wedges within receiver angular resolution (max `6` wedges/unit; prioritized selected-unit first, then `Pitbull > MawsPlume > Launch > Lock`).
  - Selected unit renders slightly larger (`~48 px`) & brighter; unselected fleet units render subtler (`~34–40 px`, lower alpha) so tight convoys don't turn into a red blob.
- **Zoom- & latitude-adaptive `RangeDegrees`:**
  - `scalePxPerMeter = ViewTransform.ZoomLevelToScale(zoom) / max(0.35, sqrt(cos(latRad)))` (isotropic adjustment matches `EquirectangularProjection.GetIsotropicRelativeScale`; Mercator uses `1 / cos(lat)` — both stay well-proportioned across latitudes).
  - `RangeDegrees = clamp(targetPx / scalePxPerMeter / 111319.49, 0.004, 12.0)` (spherical great-circle radians in `MapArcTessellateSystem.cs:59`).
- **Crisp vanilla-style cone geometry (replaces `RadarIlluminationWarning`):** suppresses vanilla's hardcoded `RadarIlluminationWarning.Update` (`Arcs.Clear()`) while preserving `unit._rwrBearings` for AI evasion and `EwAutoCrewManager` (and leaving `JammingWarning` untouched). Renders a compact **`14°–18°`** filled cone centered on **`TrueDisplayBearingDeg`** (NOT grid yaw!) on lower map layers **`122–125`** (below `EwMapRenderable` `126–128` and vanilla `BearingFanViewModel`/`JamConeViewModel` `128`).
- **Smooth zoom taper & softer fleet alpha:** tactical zoom (`zoom >= 10.0`) keeps crisp **`38 px` selected / `28 px` fleet** cones; battle/theater zoom (`zoom <= 8.0`) tapers smoothly down to **`13 px` selected / `7 px` fleet ticks** (linear between `8.0` and `10.0`). Unselected fleet cones use **`0.40×` fill alpha** and **`0.55×` thin stroke (`1.1–1.2 px`)** to avoid dense red stacking in tight formations.
- **Coarse-receiver outer sector-error arc rim:** for receivers with `HalfErrorDeg >= 20°` (`SPO-15` `±22.5°`, `SPO-10` `±45°`, `SPO-3` `±90°`) at **`zoom >= 8.5`**, renders a thin unfilled spherical `ctx.Polyline(122)` arc at the cone tip spanning `±Clamp(HalfErrorDeg, 20°, 90°)` (hidden below `8.5` so zoomed-out ticks stay clean). Precision/standard receivers (`AircraftRWR`, `AN/SLQ-32_RWR`) draw the pure crisp cone only. Arc vertex buffers are pre-allocated (`MaxTotalMapWedges × 17`) and updated inside `UpdateForMap()` (never inside `Render()`) for zero-GC operation and `MapSourceSet.Verify()` safety.
- **Data-version gated `MarkDirty()` & tuned Day/Night ARGB palette:** `EwWarningManager.DataVersion` avoids redundant redraws when calm or steady. Palette matches vanilla's crisp red silhouette with subtle state differentiation:
  - `Lock`: steady amber-orange (Day) / bright amber (Night)
  - `Launch`: pulsing vanilla-matched bright red
  - `Pitbull`: fast pulsing intense crimson-red
  - `MawsPlume`: pulsing orange-magenta
- Never renders emitter names (unclassified emitters stay anonymous; classified emitters are already visible in the ELINT table).

### 8. OrderLog UX, ELINT Table & Passive Intercepts Sync

- **OrderLog messages (clickable `${Name}` hyperlink via `MainGameViewModel.RaiseAlert(unit, text)`):**
  - `Lock`: `"${Name}: Emergency Racket, bearing ${Bearing}!"` (native `TargetedByRadar` localization key)
  - `Launch`: `"${Name}: Missile launch (illumination), bearing ${Bearing}!"`
  - `Pitbull`: `"${Name}: Active seeker (Pitbull), bearing ${Bearing}!"`
  - `MawsPlume`: `"${Name}: Missile launch (MAWS plume), bearing ${Bearing}!"`
  - Coarse receivers (`>= 45°` resolution) format sector-rounded bearings (e.g. `~090°`) so text/voice never fake precision.
- `EwPassiveIntercepts.RadarState()` queries `EwWarningManager.TryGetWarningState(unit, radar)` directly (avoiding the wingman mainlobe-spill gap where `unit._dangerousMissiles` doesn't contain a missile aimed at the lead aircraft).
- **`ElintJournalStore.Update` (`ElintJournalStore.cs:96–101`) label & key fix:** add explicit `SourceKind` / state labels (`"Unknown seeker"` / `"Active seeker"` for `PITBULL`, `"IR/UV plume"` for `MAWS`) so non-radar warnings are never mislabeled `"Unknown jammer"`. Allocate journal keys cleanly through `EwElintJournal`'s generator so `PITBULL`/`MAWS` rows are selectable in `EwElintWindow.SelectRow` without colliding with `SensorSystem` keys.
- `EwElintWindow` appends active `Pitbull` and `MawsPlume` entries from `EwWarningManager` alongside `SEARCH`, `TRACK`, `LOCK`, `LAUNCH`, and `JAM`.
- Updates `ElintJournalStore.Alert(state)` (`ElintJournalStore.cs:198`) to include `"LOCK"`, `"LAUNCH"`, `"PITBULL"`, and `"MAWS"`.
- Updates `EwElintWindow.Summary()` (`EwElintWindow.cs:65`) to append `· {pitbulls} PITBULL` / `· {maws} MAWS` **only when `> 0`** (keeps the narrow `Passive intercepts` card clean when calm!) and removes misleading `"· Native warning"` when `EwWarningManager` has live trackless rows.
- Adds `ESMParameters` band normalization to `BandNormalizationPatch` for Workshop band strings (e.g., `I-Band`).

### 9. Configuration (`[EW.Warnings]` in `EwConfig.cs`)

Domain settings only (no milestone/phase toggles):

- `EnableMapWarningWedges` (`bool`, default `true`)
- `EnableRwrAudioTones` (`bool`, default `true`)
- `RwrAudioVolume` (`float`, default `0.35`, clamped `0..1`)
- `EnableNativeWarningVoice` (`bool`, default `true`)

---

## Exact File Plan (Next Chat)

### New Files
1. `src/SPEAR.EW/Physics/WarningPhysicsMath.cs` — pure, allocation-free, unit-testable math (`WarningThreatState`, `WarningSourceKind`, `AngularDifferenceDeg`, `Wrap360`, `FormatSectorBearing`, `IsWithinMainlobe`, `QuantizeBearing`, `CanAnalogDetectTws`, `ShouldFireAlert`, `EvaluateMawsDetection`, `EvaluateBandCoverage`, `ComputeAdaptiveWedgeRangeDeg`).
2. `src/SPEAR.EW/State/MawsEquipmentResolver.cs` — `SensorSystemVisual` explicit allow-list + `DircmEquipmentCatalog.GetSuiteName(...)` cache (`ConditionalWeakTable`), returning `(HasMaws, HasDualBandOrEodas)`.
3. `src/SPEAR.EW/State/EwWarningManager.cs` — unified player + AI warning engine, direct OrderLog/voice transition dispatcher (with voice anti-pileup floor), `UnityBearingDeg` + `TrueDisplayBearingDeg` storage, `_rwrBearings` & `_dangerousMissiles` sync, `IsMissileDetectedByUnit`, `IsActiveSeekerDetectedByUnit`, `TryGetWarningState`, `CopyPlayerMapWedges`, `ResetMission`.
4. `src/SPEAR.EW/Patches/WarningOverhaulPatch.cs` — Harmony patches only (`ESM.createPassiveESMContacts` Postfix, `Missile.IsGivingRWRWarning` Postfix, `Taskforce.updateDataLinkStart` Postfix, `ObjectBase`/`Aircraft`/`Vessel.RaiseMissileAlert` Prefix, `ObjectBase.RegisterRadarLockWarningSource` Prefix). **No** transpiler on `ESM.createPassiveESMContacts` or `AI.AIDetection`.
5. `src/SPEAR.EW/UI/EwWarningAudio.cs` — `MonoBehaviour` on `_host` (`EwPlugin.cs`), procedural PCM `AudioClip.Create` tones with anti-fatigue cadence, `SFX` `AudioMixerGroup` routing (fallback: `OptionsIni` `MasterVolume * SfxVolume`), pause/mute/`> 4×` silence, `ResetMission`.
6. `src/SPEAR.EW/UI/EwWarningMapRenderable.cs` — lightweight `MapRenderable`, **one instance bound to `Map.Sources` and one to `SecondMap.Sources`**, reading each map's own `DisplayMap.Zoom` + `DisplayMap.Center._latitude`, own pool (`MaxWedges = 64–96`, coalesced max `6`/unit), 10–12 Hz `MarkDirty()` only while a pulsing wedge exists, tuned Day/Night ARGB colors.

### Existing Files to Modify
1. `src/SPEAR.EW/Config/EwConfig.cs` — add `[EW.Warnings]` entries + fallback defaults.
2. `src/SPEAR.EW/Patches/BandNormalizationPatch.cs` — add `ESMParameters` ctor Postfix to normalize Workshop band strings (e.g., `I-Band`).
3. `src/SPEAR.EW/Patches/JammerRegistryAndCleanupPatch.cs` — no change needed if `EwPlugin.ResetMission()` is used; verify reset wiring only.
4. `src/SPEAR.EW/EwPlugin.cs` — register `EwWarningAudio` on `_host`, call `EwWarningManager.ResetMission()` & `EwWarningAudio.ResetMission()` inside `EwPlugin.ResetMission()` (`EwPlugin.cs:76–93`).
5. `src/SPEAR.EW/State/EwCounterArmManager.cs` — lines `1151` and `1260`: change `m.IsGivingRWRWarning(unit)` to `EwWarningManager.IsActiveSeekerDetectedByUnit(unit, m)`.
6. `src/SPEAR.EW/State/ElintJournalStore.cs` — update `ElintObservation` with `WarningSourceKind` / distinct labels (`"Unknown seeker"`, `"IR/UV plume"` instead of `"Unknown jammer"`) and expand `Alert(state)` (`ElintJournalStore.cs:198`) to include `"LOCK"`, `"LAUNCH"`, `"PITBULL"`, `"MAWS"`.
7. `src/SPEAR.EW/State/EwElintJournal.cs` — expose a key allocator helper for trackless `Pitbull` / `MawsPlume` entries so keys never collide with `SensorSystem` keys.
8. `src/SPEAR.EW/State/EwPassiveIntercepts.cs` — route `RadarState()` (`line 515`) through `EwWarningManager.TryGetWarningState(unit, radar)` so wingman mainlobe spill shows accurately.
9. `src/SPEAR.EW/UI/EwElintWindow.cs` — append live `Pitbull`/`MawsPlume` rows (selectable via journal record), update `Summary()` (`line 65`) to append `PITBULL`/`MAWS` counts **only when `> 0`**, and suppress `"· Native warning"` when `EwWarningManager` has live trackless rows.
10. `src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs` — line `2917`: show `ELINT` button & `Passive intercepts` card whenever `EwPassiveIntercepts.HasReceiver(...) || MawsEquipmentResolver.HasMaws(_unit)`.
11. `src/SPEAR.EW/UI/EwMapOverlayManager.cs` — tick `EwWarningManager` + bind/update the two `EwWarningMapRenderable` instances **above** the `!EwConfig.EnableMapOverlay` early return.
12. `tests/SPEAR.EW.Tests/Program.cs` — add offline regression tests for every rule in the Verification Plan below.

### Suggested Execution Order
1. `WarningPhysicsMath.cs` + offline tests first (zero Unity dependencies, fast green loop).
2. `EwConfig.cs` + `BandNormalizationPatch.cs` (`ESMParameters`) + `MawsEquipmentResolver.cs`.
3. `EwWarningManager.cs` + `WarningOverhaulPatch.cs` + `EwPlugin.cs` + `EwCounterArmManager.cs` fixes.
4. `ElintJournalStore.cs` + `EwElintJournal.cs` + `EwPassiveIntercepts.cs` + `EwElintWindow.cs` + `EwUnitStatusTabPatch.cs`.
5. `EwWarningMapRenderable.cs` + `EwMapOverlayManager.cs` + `EwWarningAudio.cs`.
6. Multi-pass forensic audit → `.\scripts\build-package.ps1` → auto-deploy `SPEAR.Game.dll` + manual QA mission `.ini` → open & merge PR from `feat/ew-rwr-warning-overhaul` into `main`.

---

## Critical Pitfalls & Non-Obvious Invariants (Do Not Reintroduce)

| # | Invariant | Why it breaks otherwise |
| --- | --- | --- |
| 1 | **Never** call `missile.IsGivingRWRWarning(...)` from inside `EwWarningManager`. | Instant stack overflow once `IsGivingRWRWarning` Postfix delegates to `EwWarningManager`. |
| 2 | **Never** call `EgBridge.IsTerminalIlluminationDue(m)` without checking `EgBridge.IsActive` first. | `EgBridge.cs:225` returns **`true`** when `!EgBridge.IsActive`, firing early `LAUNCH` on every SM-2. |
| 3 | **Never** add a second transpiler to `ESM.createPassiveESMContacts` or `AI.AIDetection`. | Collides with `EsmInterceptPatch`'s strict IL count assertions; `IsGivingRWRWarning` Postfix closes `AI.cs:3953` cleanly. |
| 4 | **Never** pass `m.IsGivingRWRWarning(unit)` to `CounterArmMath.ClassifyObservedMissileThreat`. | `CounterArmMath.cs:288` treats `true` as an active RF seeker and disqualifies passive ARMs on `MAWS`/`LAUNCH`. Use `IsActiveSeekerDetectedByUnit`. |
| 5 | **Never** use `_mountObject.transform.forward` for search, phased-array (`SPY-1`, `AESA`), or multi-channel radars. | Rotating radars spin `_mountObject` and fixed arrays point along the hull/panel (`SensorSystemRadar.cs:326–363`). |
| 6 | **Never** treat `Mode.Illuminate` or `_isGuiding` alone as CW launch illumination. | Vanilla sets `Mode=Illuminate` on search radars (`SPS-49`, `Top_Plate`) and `Fan_Song_E`; `_isGuiding` is set pre-launch and during SM-2 mid-course. Check `radar._isDatalinkGuidance` and `radar._associatedWeapons` instead. |
| 7 | **Never** strictly reject `S-Band` / `Ku-Band` on `[AircraftRWR]`, `[VesselRWR]`, or `[SPO-15]`. | Every USN fighter (`F-14A`, `F/A-18A`, `EA-6B`, `E-2C`) uses `[AircraftRWR]` (`C, X` only) — would go blind to `SPY-1` and `RGM-84` Harpoon! |
| 8 | **Never** match MAWS by `ThermalProfileCatalog.ModernDualBand`, substring alone, or `HorizontalViewArc`. | Workshop pods (`ATFLIR`, `SNIPER`, `LITENING`, `EOTS`) share `ModernDualBand` and leave `HorizontalViewArc` unset; `L402_101KS-U` is `ESM`; `101KS-L`/`EOTS` are `LaserDesignator`. |
| 9 | **Never** trust `SensorSystemVisual.MaxRangeInMeters` for MAWS range. | Most Workshop MAWS/EODAS leave `MaxRange` unset. Always cap via our physics table. |
| 10 | **Never** mix `UnityBearingDeg` (grid yaw) with `TrueDisplayBearingDeg` (true heading). | `ObjectBase._rwrBearings` uses grid yaw; `PieGeometry.Heading`, OrderLog, voice, and ELINT use true heading (±15–30° LCC convergence error). |
| 11 | **Never** rely on `ObjectBase.ThreateningMissile` setter to dispatch missile alerts. | Setter gates on `!_reportedWeapons.Contains(value) && value.CurrentTarget == this`, blocking escalations and wingman spill alerts. |
| 12 | **Never** use `EwUnitStateManager.IsSensorEffectivelyOn` for passive receivers or skip submarine `_state == State.Run`. | Returns `true` for pending `_requestEnable` and ignores retracted submarine ESM masts (`SensorSystemESM.cs:98–108`). |
| 13 | **Never** key alert cooldowns by `DisplayBearingDeg`. | Slow drift buckets across sector edges re-fire alerts on stationary emitters. Key by `EmitterKey`. |
| 14 | **Never** use `_seekerGimbalFOV` (`90°`) or `RadarCalculator.getSignalStrengthFromWeapon` for active seekers. | `getSignalStrengthFromWeapon` passes the missile instead of the victim and hardcodes a ±5° yaw cone; `_seekerGimbalFOV` is the gimbal envelope, not the beam. |
| 15 | **Never** skip `CurrentIntendedTargetObject == null` when scanning active ARH seekers. | BOL / snake-search AShMs still radiate `PITBULL` with no assigned target. |
| 16 | **Never** bake `Map` zoom into `SecondMap`, mutate stroke/fill without `MarkDirty()`, or gate warning wedges behind `EwConfig.EnableMapOverlay` (`Alt+E`). | Dual maps differ in zoom; missing `MarkDirty()` logs errors at `MapSourceSet.cs:317`; `Alt+E` must not hide threat warnings. |
| 17 | **Never** assume `OptionsManager` has float volume properties or that every nation has a `TargetedByRadar` wav. | Read `OptionsIni` (`MasterVolume`, `SfxVolume`) / route to `SFX` `AudioMixerGroup`; `ar_male_1` has an empty `TargetedByRadar` wav path. |
| 18 | **Never** use `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`, or `(P#)` in C# identifiers, config keys, log tags, or UI labels. | Enforced by `.\scripts\test-offline.ps1`. |
| 19 | **Never** skip `m.ConnectionLostForever.Value` when evaluating active seekers, MAWS plumes, `ThreateningMissile`, or `AdvancedMissileEvasion`. | `Missile.cs:925-931` sets `ConnectionLostForever.Value = true` on `LocalTerminalOnly=True` missiles (e.g., Workshop `usn_aim-120d3.ini`) to sever the **launcher datalink** at `TerminalApproach`, dropping `PITBULL`, `MAWS`, and `Missile Evasion` (`ObjectBase.cs:7450`), and causing `AdvancedMissileEvasion.onFixedUpdate` (`line 102`) to ping-pong back to `Heading to Waypoint`. Keep `ConnectionLostForever` only on launcher-radar guidance beam checks, and reconcile autonomous seekers via `WarningPhysicsMath.IsMissileEligibleAsThreat`. |
| 20 | **Never** trust `seeker.isActive()` alone as proof an active seeker is radiating. | `SeekerBase.cs:255-288` still sets `IsOn.Value = true` after setting `_seekerMalfunction.Value = true`. Always guard with `!m._seekerMalfunction.Value`. |
| 21 | **Never** assume a locked ARH seeker beam aligns with `m.transform.forward`. | Gimbaled/AESA seekers steer toward `seeker._lockedOnTarget` during lead pursuit/loft dive (30°+ off-boresight on `AIM-260`). Aim at `LockedTarget` when non-null. |
| 22 | **Never** promote a wide-FOV `DirectedSearch`/`Search` radar (`AN/APG-65`, `Fan Song`) to `LOCK`/`LAUNCH` across its search FOV arc. | Gate `LOCK`/`LAUNCH` strictly to each guided target's narrow beam cone and skip idle `Targeting` illuminators. |

### Suggested Day / Night Map Wedge Palette (ARGB)
*(Tunable during live QA screenshots; keep subtle enough for saturation raids.)*

| State | Day Stroke / Fill | Night Stroke / Fill | Base / Pulse Alpha |
| --- | --- | --- | --- |
| `Lock` | `(220, 217, 119, 6)` / `(60, 217, 119, 6)` | `(235, 251, 191, 36)` / `(65, 251, 191, 36)` | Steady (`1.0×` selected, `0.60×` fleet) |
| `Launch` | `(235, 220, 38, 38)` / `(75, 220, 38, 38)` | `(245, 248, 113, 113)` / `(80, 239, 68, 68)` | Pulse ~1.8 Hz (`0.45..1.0×`) |
| `Pitbull` | `(250, 185, 28, 28)` / `(95, 239, 68, 68)` | `(255, 255, 80, 80)` / `(100, 255, 60, 60)` | Fast pulse ~3.5 Hz (`0.40..1.0×`) |
| `MawsPlume` | `(235, 194, 65, 12)` / `(75, 234, 88, 12)` | `(245, 244, 114, 182)` / `(80, 217, 70, 239)` | Pulse ~2.4 Hz (`0.45..1.0×`) |

*(Note: verify `MapStroke`/`MapFill` equality & `MarkDirty()` behavior at ~10–12 Hz; quantize pulse phase to ~8–10 steps if needed to avoid redundant GPU uploads.)*

---

## Verification Plan

1. **Offline Unit Tests** (`tests/SPEAR.EW.Tests/Program.cs`):
   - Wraparound angular math across `359°`/`001°` and `0°`/`180°`.
   - Bearing quantization driven by `esm._ep._angularResolutionDegrees` (`SPO-3` = 180°, `SPO-10` = 90°, `SPO-15` = 45°, `AircraftRWR` = 25°, `SLQ-32` = 10°), deterministic per `(emitterSeed, timeBucket)`, plus `FormatSectorBearing` sector rounding for coarse receivers (`>= 45°`).
   - Strict RF SARH mid-course datalink silence (`_isDatalinkGuidance` and `MidCourseCorrection.Datalink`) vs CW terminal illumination `LAUNCH` vs non-datalink HATW SARH `LAUNCH` vs `RadioCommand` `LAUNCH` vs ARH `PITBULL` (including BOL / `CurrentIntendedTargetObject == null`).
   - Mainlobe geometry including ~5° slew-lag grace on assigned target, non-target wingman spill, and close-range sidelobes.
   - Band mismatch gating: explicit blind spots (`SPO-2` X-only, `WLR-1` missing Ku/Ka, `AN/SLQ-32_RWR` missing S) vs generic vanilla placeholder normalization (`[AircraftRWR]`, `[VesselRWR]`, `[SPO-15]` cover `S, C, X, Ku`).
   - Analog TWS/LPI detection suppression.
   - Equipment-gated MAWS: motor burn vs post-burnout glide with UV/MWIR vs dual-band EODAS; unequipped units always silent; targeting pods (`ATFLIR`, `SNIPER`, `LITENING`, `EOTS`), laser designators (`101KS-L`), and ESM (`L402_101KS-U`) never grant MAWS.
   - `CounterArmMath` isolation: `IsActiveSeekerDetectedByUnit` returns `false` for `MawsPlume` and external CW `Launch`, `true` only for active RF seeker `Pitbull`.
   - Per-unit, per-`EmitterKey` cooldown with state-escalation override (`Lock` → `Launch` → `Pitbull` breaks cooldown immediately; equal/lower state stays suppressed), plus voice anti-pileup floor for cross-unit `TargetedByRadar`.
   - Warning entry expiry, `Taskforce.updateDataLinkStart` re-sync, and `EwPlugin.ResetMission` cleanup.
   - `ElintJournalStore.Alert` includes `LOCK`, `LAUNCH`, `PITBULL`, `MAWS`; `ElintJournalStore` labels `PITBULL` as seeker and `MAWS` as plume (never `"Unknown jammer"`).
   - `ComputeAdaptiveWedgeRangeDeg` across zoom levels `2..16` and latitudes `0°..70°` (clamped `[0.004°, 12.0°]`).
2. **Multi-Pass Verification**:
   - Pass 1: Core math, units, boundaries, and state ordering.
   - Pass 2: Lifecycle, mission resets, submarine mast gating, pause/time-scale audio safety, config toggles, and Harmony non-collision (`EsmInterceptPatch` IL assertions intact!).
   - Pass 3: Cross-pillar seams (`SPEAR.CEC` `EgBridge.IsActive` guard, `SPEAR.IR` `DircmEquipmentCatalog`, `EwAutoCrewManager`, `EwCounterArmManager`, `EwWarningMapRenderable` dual-map + `Alt+E` independence, `EwElintWindow`, `EwUnitStatusTabPatch`).
   - Pass 4: `.\scripts\build-package.ps1` (never concurrent with another `.NET` run) → auto-deploy `dist\SPEAR\SPEAR.Game.dll` to `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\SPEAR\SPEAR.Game.dll` → create manual QA mission `.ini` (e.g., `SPEAR-RWR-01-Warnings.ini` covering SM-2 silent mid-course vs terminal `LAUNCH`, HATW SARH/SA-6 `LAUNCH`, BOL Harpoon `PITBULL`, IR SAM vs MAWS vs unequipped aircraft, wingman spill, and submerged sub mast retraction) and copy to `...\StreamingAssets\user\missions\` → open & merge PR from `feat/ew-rwr-warning-overhaul` into `main`.
