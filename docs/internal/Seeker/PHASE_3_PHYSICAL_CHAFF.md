# SPEAR.Seeker Phase 3 — Zero-Dice Physical Expanding Chaff Clouds & Active RF Decoys

> **Status:** Implemented & Live-QA Verified (2026-12-16)  
> **Scope:** Unified SPEAR RF Seeker Engine (`ARH`, `SARH`, `RadioCommand`) + Direct `SPEAR.EW` / `SPEAR.RCS` / `SPEAR.CEC` Integration  
> **Non-Goals:** No `WeaponSystemChaff` auto-launch rewrites (preserves vanilla & `SPEAR.IR` flare timing), no search-radar chaff corridors (deferred to `SPEAR.Radar` / EW Bucket #7), no *ExtendedGuidance* compatibility, and zero phase-numbered identifiers or per-milestone config toggles in code.

---

## 1. Live Engine Audit Summary

Verified directly against `.game-ref/Seapower-Scripts/Seapower/`:

1. **Static Vanilla `ChaffCloud` (`ChaffCloud.cs`, `RCSValues.cs`):**
   - Spawns a fixed sphere collider (`localScale = 7` → `~235 m` radius) at the launcher mount that never moves, drifts, or sinks, and holds constant `Large` (`10,000 m²`) for air chaff or `VeryLarge` (`100,000 m²`) for ship chaff for its entire `_defensiveEffectTime` (`10–120 s`).
   - Live wind already exists in the engine via `CloudsManager.GetWindSpeedInKnots()` and `CloudsManager.GetWindDirectionVector()` (`CameraManager.cs:1151-1152`).
2. **Split & Dice-Driven Vanilla RF Chaff (`ActiveRadarSeeker.cs`, `SeekerBase.cs`, `Missile.cs`):**
   - `ARH` calls `SeekerBase.CheckCountermeasureLock(ObjectBase)` inside `_contactsInRange`, using a random dice roll + `35 s` lockout + `300 s` `_ignoredObjects` ban + player-only `_playerMissilesSpoofed` cap, immediately `break;`ing away from the real target if the roll succeeds.
   - `SARH` (`SemiActiveRadarSeeker.cs`) never includes chaff in `_potentialContacts`. Instead, `Missile.CheckRadioConnection` (`Missile.cs:4005-4065`) and `RadioCommandTargetIllumination` (`Missile.cs:4080-4146`) only trigger chaff if a straight-line Unity `Physics.RaycastNonAlloc` from the guiding radar hits a chaff sphere collider — ignoring chaff blooming beside or behind a target.
   - `AmmunitionParameters.loadWeaponParameters` (`AmmunitionParameters.cs:2070`) defaults missing `AntiCountermeasuresBonus` keys to `1.0f` (`100%` chaff immunity in vanilla), affecting `27` RF missiles in `02_RF_Seekers.csv`.
3. **Countermeasure Catalog Audit (`data/seeker_tables/07_Countermeasures.csv`, 27 entries):**
   - All `27` entries share `Type=Chaff` (including `usn_mk234_nulka` / `usn_mk234_nulka_adap`, which ship with `IsAirDecoy=False` in Euromod).
   - `chaff_dircm` (Apache mod) has `RcsRaw=0`, `IrSignatureRaw=VeryLarge`, and `SpoofChance=20` — it must return `0 m²` RF RCS while keeping its `ChaffCloud` lifecycle intact for IR.

---

## 2. Locked Unified Design

### 2.1 Zero-Dice Physical Cell Competition (`SPEAR.Core.ChaffPhysicsMath`)
- Replaces random `CheckCountermeasureLock` rolls, `35 s` lockout, `300 s` permanent ignore list, and player-only spoof caps for all `564` RF seekers (`ARH`, `SARH`, `RadioCommand`; true `AntiRadiationHoming` ARMs remain immune; `IR`/`TV`/`Laser`/`Sonar` untouched).
- Honors `DM._chaffOverride` (`1` = always spoof, `2` = always reject) for QA.
- Each seeker generation defines physical resolution cell and rejection gates (`RfSeekerChaffGate` `[Gameplay Estimate]`):

| Generation | Range Gate (±m) | Angle Cell (±°) | Doppler Sep Threshold (kt) | Passive Chaff Doppler Atten | Trailing Leading-Edge Factor | Active Repeater Factor | Missing `AntiCountermeasuresBonus` Baseline |
|---|---:|---:|---:|---:|---:|---:|---:|
| `ConicalScan` | 220 | 5.0 | 120 | 0.85 | 0.95 | 1.00 | 0.10 |
| `EarlyMonopulsePd` | 120 | 3.0 | 45 | 0.04 | 0.46 | 0.95 | 0.25 |
| `ModernMonopulsePd` | 65 | 1.8 | 30 | 0.02 | 0.36 | 0.80 | 0.45 |
| `AesaDigital` | 35 | 1.2 | 22 | 0.008 | 0.18 | 0.62 | 0.65 |

### 2.2 Physical World-Space Cloud Motion & 3-Class Taxonomy (`SPEAR.Core.RfCountermeasureCatalog`)
> **Recalibration Invariant (`#52`, `0.27.1.0`):** Sea Power's `sensors.ini` compresses ship RCS logarithmically (`Meager=50`, `Medium=100` [Alvand], `SemiLarge=1,000` [Perry], `Large=10,000` [Spruance], `VeryLarge=100,000` [CVN]). Because `RadarChaffMath` calibrates clutter attenuation directly against `RfCountermeasureCatalog`'s physical `2,200–7,500 m²` passive ship chaff RCS, **do NOT shrink passive ship chaff `PeakRcsSqm`** — instead, map vessel RCS to physical X-band m² via `ChaffPhysicsMath.MapSeaPowerVesselRcsToPhysicalSqm` inside RF chaff competition and `ChaffCloudRegistry` Nulka host-RCS initialization.
>
> **Break-Lock & Multi-Tick Invariants (`#52` live QA):**
> - **Per-missile glint hash** (`RfPropagationMath.Hash01(missileUid, 0x7A3D)`, `[0.72, 1.28]`): never hash by `(missileUid, cloudUid)`, which gives a 6-cloud SRBOC salvo 6 independent max-rerolls per missile.
> - **Ship `rangeWeightRatio` clamp `[0.65, 1.05]`** (airborne `[0.50, 1.20]`): surface SRBOC blooms ~100–300 m off-hull must not dominate terminal `1/R^4` physics.
> - **Passive ship break-lock hysteresis `+0.8 dB` (`1.20×`)**: separated passive chaff competing against a locked surface ship must exceed `1.20 × targetReturn` so transient `~1.01×` ticks across a 20–30 s terminal run do not permanently snap lock. Active RF repeaters (Nulka/Sealem) and airborne targets keep `1.00×`.
> - **Pre-terminal co-band DECM floor** (`PhysicalChaffHelpers.QueryEwTerminalState`): `ConicalScan 0.22`, `EarlyMonopulsePd 0.16`, `ModernMonopulsePd 0.10`, `AesaDigital 0.05`.
> - **EW stacking bounds (`0.27.3.0`):** `targetSnrFactor = max(0.50, (1 - 0.20*noise)*(1 - 0.20*pull))`, ahead/abeam passive ship chaff `×1.12`, discrimination lift `0.30 * pull`, `ewCaptureBoost = 1 + 0.10 * pull`. Vessel physical RCS mapping (`3600 * (base/100)^0.37`, `aspect^0.42` bow compression) keeps `Krivak`/`Alvand` (`Medium=100`) at `3,600 m²` broadside / `1,906 m²` bow while leaving `RfCountermeasureCatalog` (`2,200–7,500 m²`) untouched for `SPEAR.Radar` clutter.
> - **High-peak passive ship chaff cell scaling (`#61`, `0.27.4.0`):** `ChaffPhysicsMath.ComputeEffectivePassiveShipChaffCellRcsSqm` leaves vanilla clouds `<= 3,800 m²` (`all_ship_chaff_early` `2,200 m²`, `all_ship_chaff` `3,800 m²`) unchanged and leaves `RfCountermeasureCatalog` peak RCS and `SPEAR.Radar` `RadarChaffMath` clutter untouched. Above `3,800 m²`, wide multi-spectral/high-peak passive clouds (`PK-10`/`Mk 214` `5,500 m²`, `726-4`/`SYLENA` `6,500 m²`, `MASS` `7,500 m²`) scale sublinearly inside the missile's tracking resolution gate as `3800 * (cloudRcs / 3800)^exp` (`ConicalScan` `0.85`, `EarlyMonopulsePd` `0.55`, `ModernMonopulsePd` `0.30`, `AesaDigital` `0.25`) so a single passive cloud does not create a `100%` spoof cliff on bow-on `Medium=100` Workshop frigates + ECM against `ModernMonopulsePd`. Active RF repeaters (`Nulka`/`Sealem`) bypass this helper as coherent point sources.

Every active `ChaffCloud` is tracked in zero-GC state (`ChaffCloudManager`) and moved safely in world space (`RelocationHandler`-compatible, synced `GeoPosition`, clamped above sea surface):

1. **Aircraft Passive Chaff (`PassiveAirChaff`):**
   - Inherits launcher velocity, rapidly decelerates via aerodynamic drag (`DragCoeffPerSec ≈ 1.8/s`) into `CloudsManager` wind velocity + gentle sink (`~1.5 m/s`).
   - Fast bloom (`~0.8 s`), calibrated peak RCS `~22–45 m²` (`[Gameplay Estimate]`), smoothly decaying over `_defensiveEffectTime`.
   - Rewards stealth aspect (`SPEAR.RCS`), beam-aspect Doppler notching into wind velocity, and stacked bursts.
2. **Ship Passive Chaff (`PassiveShipChaff`):**
   - Blooms offset off-hull (`~70–110 m` cross-track/off-beam over `~1.5 s` so it separates cleanly from the ship's hull), blooms over `~2.5 s`, drifts with wind + slow sink (`~0.45 m/s`).
   - Calibrated peak RCS `~2,200–7,500 m²` by era/round on Sea Power's `RCSValues` scale (`Frigate SemiLarge = 1,000 m²`, `DD/CG Large = 10,000 m²`): `all_ship_chaff_early` `2,200 m²` → `all_ship_chaff` `3,800 m²` → `RR-144` `4,800 m²` → `Mk 182`/`Mk 214`/`PK-10` `5,500 m²` → `726-4`/`SYLENA`/`Mk 216` `6,500 m²` → `MASS` `7,500 m²` (consistent with published X-band SRBOC bloom estimates, `[Gameplay Estimate]`).
   - Direct `SPEAR.RCS` synergy: turning bow-on lowers ship aspect RCS so seduction chaff physically outshines the hull; broadside carriers need stacked blooms, DECM, or Nulka.
3. **Active Off-Board RF Repeaters (`ActiveRfRepeater`):**
   - Matches `usn_mk234_nulka*`, `fr_ngds_sealem_chaff`, `siren`, `c-gem`, `britecloud`, or any `IsAirDecoy=True` / `MatchLauncherRCS=True` / external override.
   - Launches off-beam (`~110 m` over `~2.0 s`), then sustains rocket-powered hovering flight matching `~0.90×` launcher forward velocity + `~5 kt` lateral walk-off — **preserving ship-like Doppler** to challenge Pulse-Doppler and AESA velocity filters.
   - Electronic repeater RCS scales with launcher baseline (`1.85×` launcher physical RCS, floored at `2,500–3,200 m²`, capped at `95,000–110,000 m²` ERP ceiling `[Gameplay Estimate]`).
4. **Non-RF / Mislabeled Entries (`NonRf`):**
   - Entries with `RcsRaw=0` (e.g., `chaff_dircm`) return `0 m²` RF RCS without disturbing their `ChaffCloud` lifecycle or `SPEAR.IR` behavior.

### 2.3 Bistatic `SARH` & `RadioCommand` Chaff Competition
- Suppresses vanilla's straight-line `Physics.Raycast` chaff capture in `CheckCountermeasureLock` and replaces it with bistatic illumination cell competition in `SarhAndCommandChaffPatch` (`SarhPhysicalChaffCompetitionPatch` checks `SeekerKinematicsHelpers.IsRadarTrackableTarget(...)` so ASuW SARH missiles keep tracking burning floating hulls until submerged, matching ARH):
  - Evaluates all active `ChaffCloud`s inside the guiding radar's illumination cone (`±4.5°` around target bearing) and the seeker's FOV (`SARH`), using bistatic radial velocity ($v_{\text{illum}} + v_{\text{seeker}}$) and honoring `SPEAR.CEC` Forward-Pass illuminators (`missile._guidingRadarSystem`).

### 2.4 Unified `SPEAR.EW` Seduction & Honest HOJ (Single Owner)
- `SPEAR.EW`'s legacy `ChaffSynergyPatch` dice roll is retired from `CheckCountermeasureLock` (`HasActiveCoBandDefensiveEcm` remains as a shared helper called directly in C# from `SPEAR.Seeker` inside `SPEAR.Game.dll`).
- `SPEAR.Seeker` reads live `EwTerminalState` directly in C#:
  - **`DeceptionPullLevel` (RGPO/VGPO):** Walks the seeker's tracked range & velocity gate off the target toward nearby chaff/Nulka — attenuating Doppler & leading-edge rejection and boosting nearby cloud capture weight (classic dump-to-chaff seduction).
  - **`NoiseDegradationLevel`:** Lowers the target's effective echo SNR (`1 - 0.65 * noiseDeg`), helping bloomed chaff or active repeaters win the cell.
  - **`InHojFallback` (Honest HOJ):** Passive HOJ homing on active jammer radiation ignores non-emitting passive chaff (`0` return), while emitting `ActiveRfRepeater`s (`Nulka`/`Sealem`) still compete; cutting jamming returns the missile to active radar straight into the bloomed cloud.

### 2.5 Continuous Centroid Pull, Separation & Blind INS Reacquire
- **Overlap (`CentroidPull`):** While target and a competing cloud sit inside the same angular & range resolution cell (`angle <= AngleCellHalfDeg` and `|ΔR| <= RangeGateHalfMeters`), the missile's aimpoint shifts smoothly toward the RCS-weighted centroid between target and cloud (`CentroidWeight01 ∈ [0.20, 0.85]`).
- **Separation (`Countermeasure`):** Once ship/aircraft turn, wind drift, or Nulka walk-off separates them and the cloud dominates the tracked gate, the seeker locks onto the cloud (`_lockedOnCountermeasure = cloud`, `missile._wasSpoofed = true`) and tracks it continuously.
- **Decay / Fly-Past → Reacquire:** When the captured cloud decays below threshold or leaves gimbal FOV, `_lockedOnCountermeasure` clears cleanly into blind 3D INS coast & reacquire search — early chaff lets modern seekers reacquire, while properly timed terminal chaff + turn pulls the missile past gimbal limits.

### 2.6 UI, Telemetry & External Modder Overrides (`seeker_profiles.ini`)
- **Native `SeekerStatusViewModel` priority tags:** `[JAM+CHAFF]`, `[DECOY]`, `[CHAFF]`, `[CENTROID]` integrated cleanly alongside `[GIMBAL LIMIT]`, `[DL CUE]`, `[COASTING]`, `[NOTCH]`, `[REACQ]`, etc.
- **Diagnostics (`Ctrl+Shift+F7`):** Live wind speed/heading, active physical cloud count, chaff captures, active-repeater captures, EW-assisted seductions, centroid pulls, and normalized `AntiCountermeasuresBonus` count.
- **External `seeker_profiles.ini`:** Supports per-missile `ChaffRejectionScale` (`0.25..2.50`) and `[Countermeasure:<ammo_id>]` overrides (`Kind`, `PeakRcsSqm`, `BloomSec`, `SustainSec`, `DecaySec`, `RepeaterRcsMult`, `RepeaterMaxRcsSqm`, `LaunchOffsetMeters`).
