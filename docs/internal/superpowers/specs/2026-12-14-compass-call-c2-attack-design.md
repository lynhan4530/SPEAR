# Compass Call Capability & C2 Attack — Design Specification

> **Date:** 2026-12-14  
> **Target Pillar:** `SPEAR.EW` (with read-only awareness of `SPEAR.CEC` datalink tiers & module simulation)  
> **Status:** Approved (Builder-Checked & User-Confirmed 2026-12-14)  
> **Related Docs:** [SPEAR Vision & Architecture](../../Shared/SPEAR_VISION_AND_ARCHITECTURE.md), [EW README](../../EW/README.md), [CEC Profile Template](../../../workshop/cec_profiles.template.ini)

---

## 1. Intent & Why

A partner modder is building a pure-`.ini` aircraft/sensor mod for the latest **EA-37B Compass Call** standoff Electronic Attack (EA) aircraft, with SPEAR as a dependency. Today, `SPEAR.EW` models tactical radar jamming (Growler/Prowler-class `MultiBeamAESA`, standoff/escort noise, 3D geometry, heavy-APU airborne power) and peer/missile datalink jamming, **but lacks**:

1. **Compass Call's signature Command-and-Control (C2) Attack capability** — disrupting enemy decision loops (OODA), severing fleet/IADS coordination and target deconfliction, and slowing higher-level AI command tempo from deep standoff.
2. **A third-party mod bridge for `SPEAR.EW`** — unlike `SPEAR.CEC` (`cec_profiles.ini`), `SPEAR.EW` currently has no external profile contract or public capability API that a dependent aircraft/sensor mod can target without waiting on SPEAR DLL edits.

This feature builds both: a general, doctrine-grounded **C2 Attack** capability inside `SPEAR.EW` (symmetrical for Player and AI) and a clean **EW Capability Bridge** so any dependent Workshop EW aircraft mod (starting with the EA-37B Compass Call `.ini` mod) can declare and use it immediately.

---

## 2. Goals, Non-Goals, and Anti-Goals

### Goals
- **Dual-role Compass Call gameplay:** Support both Growler-equivalent standoff radar jamming and a distinct 4-layer **C2 Attack** role, controlled via an EW tab mode selector (`C2 Attack` | `Hybrid` | `Radar EA`) that defaults to **`C2 Attack`** on Compass Call platforms.
- **Native OODA & C2 integration:** Hook *Sea Power*'s verified live `SeaPower.ReactionTime`, `Taskforce`, and `AI` methods so C2 Attack degrades enemy OODA timing, concurrent evaluation slots, remote-track orienting, datalink-source broadcasting, target deconfliction, and AI alert/air-launch tempo — automatically surfacing live effects on the game's native **Engagement Board** UI.
- **Standalone mod bridge (`.ini` + C#):** Allow pure-`.ini` Workshop mods to opt into SPEAR's C2 Attack capability (and declare custom ECM/ESM profiles) via `<ModRoot>/ew_profiles.ini` (or `ew/*.ini`) with zero C# required, plus a lightweight public C# registration API for scripted mods and built-in keyword recognition for `EA-37B` / `EC-37B` / `EC-130H` / `Compass Call`.
- **Symmetrical Player & AI, zero-GC hot loops:** Work identically for player and AI units, with zero per-frame heap allocations in hot simulation paths and clean fallback when native OODA is turned off in game difficulty settings.

### Non-Goals
- Authoring 3D models, aircraft `.ini`, or sensor `.ini` files for the EA-37B (the partner modder owns those; we only ship a template and optional built-in CSV entries once they provide exact sensor IDs).
- Overhauling friendly/enemy CIC crew management or replacing *Sea Power*'s native OODA system (that belongs to Stage 3 `SPEAR.CIC`).
- Adding or maintaining *ExtendedGuidance* cross-mod compatibility (per SPEAR's no-new-EG policy).
- Replicating every non-EW Compass Call mission (e.g., offensive cyber warfare, leaflet/PSYOP broadcasts, or space-segment SATCOM uplink jamming).

### Anti-Goals (What Would Make This a Failure)
- **Hard OODA freeze / "stun-lock" button:** Completely halting enemy OODA so an isolated ship can never react or fire local CIWS/SAMs on its own radar feels arcade and breaks naval realism. Even fully isolated ships must remain able to fight locally—just slower, uncoordinated, and without shared tracks.
- **Strictly-better-than-Growler power creep:** Giving Compass Call 100% Growler radar blinding *plus* 100% C2 Attack simultaneously with no trade-off would invalidate tactical escort jammers. Mode selection and beam/power budgeting must enforce real tactical choices.
- **Forcing OODA on when the player disabled it:** If a player turns off native OODA in *Sea Power*'s difficulty settings, SPEAR must respect that setting and never override `ReactionTime.EnabledFor` to force OODA back on.
- **Silent failure for third-party modders:** Typos or invalid capability declarations in `ew_profiles.ini` must be logged and surfaced in the F10 EW debug panel (mirroring CEC's external profile diagnostics), never silently ignored.

---

## 3. Constraints & Verified Engine Facts

- **Runtime:** Unity 2022.3 Mono, `.NET Standard 2.1`, BepInEx 5.4.21, Harmony 2.2, Keel (`SPEAR.Game.dll`).
- **Zero `.ini` overrides:** Never edit vanilla or Workshop `.ini` files.
- **Zero-GC hot loops:** All `ReactionTime` / `AI` / `SearchRadar` / `EwDatalinkManager` patch paths must read pre-cached struct/dictionary state (`0` allocations per call; no LINQ or closures).
- **Verified live `Seapower-Scripts.dll` symbols:**
  - `SeaPower.ReactionTime`:
    - `OrientDelay(float nominalSeconds, ObjectBase unit)` ← called by `AI.GetOrientCost`, `AI.OrientCostFor`, `EngagementBoardViewModel.BuildHeader`
    - `ConcurrentOrientLimit(ObjectBase unit)` ← called by `AI.ProcessContacts`, `ReactionTime.FreeOrientSlots`, `ReactionTime.OrientSlots`, `EngagementBoardViewModel.BuildHeader`
    - `Acquisition(ObjectBase unit, WeaponParameters vwp, ObjectBase target)` ← called by `WeaponSystem.AcquisitionComplete`, `WeaponSystem.AcquisitionRemaining`, `AI.FastestLauncherReadyTime`, `EngagementBoardViewModel.FillDecide`, `SolutionRemaining` (checks `vwp._automatic` and `vwp._worksStandalone`)
    - `UsesLocalPlotOnly(ObjectBase unit)` ← called by `AI.ProcessContacts`, `EngagementBoardViewModel.BuildLanes`, `EngagementBoardViewModel.IsEsmBearingOnly`, `ObjectBase.CalculateIncomingThreats`
    - `CanOrientRemoteTracks(ObjectBase unit)` ← called by `AI.ProcessContacts`, `EngagementBoardViewModel.IsEsmBearingOnly`
    - `CanDeconflictTargets(ObjectBase unit)` ← called by `AI.CheckIfAlreadyHandled`, `EngagementBoardViewModel.BuildDatalinkText`
    - `IsDatalinkSource(ObjectBase unit)` ← called by `Taskforce.NotifyContactOriented`, `EngagementBoardViewModel.BuildDatalinkText`
    - `DatalinkTier(ObjectBase unit)` (returns `0..5`) and `EnabledFor(ObjectBase unit)` (checks `ScaleFor(unit) > 0.001f`)
  - `SeaPower.AI`: `CheckCAPLaunch()`, `CheckAirstrikeLaunch()` (reads `_airstrikeAllowedTime`)
  - `SeaPower.Taskforce`: `RaiseAlert(bool panic)` (loops `TaskforceObjects`, calls `EnableAllActiveSensors(false)` and sets `_weaponStatus`)
  - `SeaPower.FileManager`: `Singleton<FileManager>.Instance.Directories` (`SearchDirectory.IsChecked`, `DirectoryInfo.FullName`) — already used by `SPEAR.CEC` and `CompanionLoaders`.

---

## 4. Approaches Considered

| Approach | Summary | Trade-Offs |
|---|---|---|
| **1. Role-Capable EW Suite + External Capability Bridge (Picked)** | Add `C2Attack` capability metadata to `EcmEwProfile`, build the 4-layer `EwC2AttackManager` + `C2AttackMath` + `C2AttackPatch` hooking `ReactionTime`, `AI`, `Taskforce`, `EwDatalinkManager`, and `EwCounterArmManager`, add EW tab `EA Mode` selector (`C2 Attack` default), and expose both `<ModRoot>/ew_profiles.ini` and a public C# capability bridge. | Adds external profile loader plumbing up front, but gives the partner modder a clean zero-code dependency contract right away and scales cleanly to any future Workshop EW aircraft (`EC-130H`, `EA-37B`, `Y-9G`, `Il-22PP`). |
| **2. Built-In Table & Keyword Recognition Only** | Same 4-layer C2 Attack engine and EW tab UI, but recognize Compass Call solely through embedded CSV rows and name-pattern keywords. | Less loader code, but tightly couples the partner's mod to our naming conventions or forces SPEAR DLL updates every time they rename or add a sensor. |
| **3. Lightweight OODA Scalar + Boosted Datalink Only** | Apply a single multiplier to `ReactionTime.ScaleFor` plus boosted `EwDatalinkManager` power; skip deconfliction, local-plot, slot-limit, and AI scramble hooks. | Smallest Harmony footprint, but loses Compass Call's signature IADS/deconfliction disruption and becomes nearly invisible if a player turns native OODA off. |

**Decision:** **Approach 1** — chosen by the user so SPEAR owns the general Compass Call / C2 Attack capability and any EW aircraft mod can bridge to it cleanly.

---

## 5. Detailed Design

### 5.1 External Capability Bridge (`ew_profiles.ini` + C# API + Built-In Fallback)

*(User decided: SPEAR builds the capability and EW aircraft mods bridge to it; partner is building a pure-`.ini` sensor mod. Builder/our call: mirror `SPEAR.CEC`'s proven `cec_profiles.ini` discovery pattern plus a small C# API so both `.ini` and C# mods work seamlessly.)*

1. **Declarative `.ini` Bridge (`EwExternalProfileLoader.cs`):**
   - Scans enabled Workshop/mod directories from `Singleton<FileManager>.Instance.Directories` (in load order) for:
     - `<ModRoot>/ew_profiles.ini`
     - `<ModRoot>/ew/*.ini`
   - If SPEAR is not installed, *Sea Power* ignores these files harmlessly.
   - Supported sections (case-insensitive keys, `;` / `#` comments):
     ```ini
     [ECM:usaf_ea37b_bl3_port]
     CopyFrom = AN/ALQ-249             ; optional: inherit base architecture/bands/cover
     Architecture = MultiBeamAESA      ; Barrage | Spot | Deceptive | MultiBeamAESA
     SimultaneousBands = 3
     DefaultCoverRangeNm = 12.0
     PowerSource = AirborneInternalGen ; ShipOrLand | AirborneInternalGen | AirborneRatPod
     Capabilities = C2Attack           ; comma-separated flags: None, C2Attack
     DefaultEaMode = C2Attack          ; C2Attack | Hybrid | RadarEa
     C2PowerScale = 1.0                ; clamped [0.5, 1.5] doctrinal guardrail
     ArrayGroup = CompassCallBL3       ; optional: unify multi-face conformal arrays as 1 suite
     SectorDeg = -150, -30             ; optional: body-relative azimuth arc (0=nose, +=starboard, -=port)

     [ESM:usaf_ea37b_bl3_esm]
     Tier = Wideband                   ; Analog | EarlyDigital | Wideband

     [Airframe:usaf_ea37b]
     BusClass = HeavyApuBus            ; TacticalFighterBus | HeavyApuBus
     Capabilities = C2Attack           ; optional platform-level fallback if ECM section differs
     DefaultEaMode = C2Attack
     ```
   - **Doctrinal Guardrails (auto-clamped with F10 warning):**
     - `C2PowerScale` clamped to `[0.5, 1.5]` (prevents accidental 100× cheat mods).
     - `SimultaneousBands` clamped to `[1, 4]`; `DefaultCoverRangeNm` clamped to `[0, 20]`.
     - Built-in verified CSV profiles are protected by default unless `AllowExternalEwOverrides = true` in `[EW]` config (mirroring CEC's `AllowExternalOverrides`).
   - Ship a documented starter file at `workshop/ew_profiles.template.ini` (included in `scripts/build-package.ps1` alongside `cec_profiles.template.ini`).

2. **Public C# Capability Bridge (`DynamicEwMod.Data.EwCapabilityBridge` / `SPEAR.EW`):**
   - Static public methods (`RegisterEcmProfile`, `RegisterAirframeCapability`, `HasC2AttackCapability`, `GetUnitC2DisruptionLoad`, `GetUnitEaMode`, `SetUnitEaMode`) so any C# mod can also discover and use SPEAR's C2 Attack capability via assembly reference or reflection.

3. **Built-In Auto-Recognition (Zero-Config Fallback):**
   - Extend `EwUnitStateManager.HeavyEwAirframeKeywords` with `"ea-37"`, `"ec-37"`, `"compass call"`, `"compass_call"`, `"y-9g"`, `"il-22pp"`.
   - Extend `esm_system_profiles.csv` with `@EA-37`, `@EC-37`, `@EC-130H`, `@CompassCall` → `Wideband`.
   - Built-in airframe/ECM pattern fallback marks aircraft/sensors matching `ea-37`, `ec-37`, `ec-130h`, `compass call`, `compass_call`, `saber_ea`, `rivet_fire` as `C2Attack`-capable with `DefaultEaMode = C2Attack` even before an `ew_profiles.ini` is added.
   - Once the partner sends their final sensor `.ini`, exact section names can also be added directly to `data/ew_tables/ecm_system_profiles.csv` (which adds optional trailing columns `Capabilities` and `DefaultEaMode`, backward-compatible with existing 9-column rows).

---

### 5.2 Data Model Extensions (`EwTypes.cs`)

- **`EcmCapabilities` `[Flags]` enum:**
  - `None = 0`
  - `C2Attack = 1 << 0`
- **`AirborneEaMode` enum:**
  - `RadarEa = 0` — Standard Growler/Prowler offensive radar jamming (`100%` Radar EA, `0%` C2 OODA Attack, `1.0×` baseline datalink jamming).
  - `Hybrid = 1` — Split-aperture dual mission (`65%` Radar EA power, `65%` C2 Attack power, `1.4×` comms/datalink jam effectiveness) `[Gameplay Estimate]`.
  - `C2Attack = 2` — Dedicated C2 & communications attack (`0%` radar search/FCR noise blinding, `100%` C2 Attack power, `2.2×` comms/datalink jam effectiveness in VHF/UHF/L/S bands) `[Gameplay Estimate]`.
- **`EcmEwProfile` struct additions** (keeping existing constructor overloads intact so zero existing call sites break):
  - `EcmCapabilities Capabilities`
  - `AirborneEaMode DefaultEaMode`
  - `float C2PowerScale` (default `1.0f`)
  - `string ArrayGroup` (default `null` / empty — empty means standalone pod)
  - `bool HasBodySector` + `float SectorMinDeg` + `float SectorMaxDeg` (body-relative azimuth degrees in `[-180, 180]`, `0° = nose`, `+90° = starboard`, `-90° = port`; wraps cleanly across `±180°` for tail arcs like `150..210` or `150..-150`).
- **Mode resolution per unit (`EwUnitStateManager`):**
  - Non-C2-capable units always resolve to `AirborneEaMode.RadarEa`.
  - C2-capable units default to their profile's `DefaultEaMode` (`AirborneEaMode.C2Attack` for Compass Call).
  - Player selection stored per `UniqueID` in `_perUnitEaModes` (cleared on unit destroy / shutdown).
  - **Radar jamming, beams, self-defense & Friendly EMI integration (`DirectionalJammingPatch`, `EwMultiPodAndSurgeManager`, `EwShotCallerManager`, `SelfScreenEmconPatch`, `TerminalMissileJammingPatch`):**
    - Scale radar standoff noise power by `GetRadarEaPowerMultiplier(mode)`: `RadarEa = 1.0f`, `Hybrid = 0.65f`, `C2Attack = 0.0f`.
    - **Pure `C2Attack` (`0%` Radar EA) subsystem behavior *(our call)*:**
      - *Band focus & Shot Caller:* In `Auto` band focus, bias/lock active band allocation onto the pod's C2/comms bands (`VHF`/`UHF`/`L`/`S` first) rather than active enemy radars; `EwShotCallerManager` skips radar-band splitting (`BandSplitStack`) on pure `C2Attack` units while still allowing sector/target deconfliction.
      - *MultiBeamAESA virtual beams 2–3:* In `C2Attack` mode, score candidate hostile bearings by **C2 priority** (carriers/airbases, AWACS/datalink sources, formation flagships, SAM/radar sites—using known/detected taskforce contacts even if their radars are silent in EMCON) instead of only active radar emitters. In `Hybrid` mode, blend Radar + C2 target scores.
      - *Self-screening, escort bubbles & terminal DECM:* A `Universal` pod in pure `C2Attack` mode provides `0%` radar self-screening (`SelfScreenEmconPatch`), `0%` radar escort-bubble screening (`TryGetEscortBubbleInfo`), and does not run offensive-pod terminal RF seeker jamming (`TerminalMissileJammingPatch`), preventing free Growler cover while in pure C2 mode. Any **separate** dedicated `Defensive` ECM suite on the aircraft continues operating normally for self-protection. In `Hybrid`, escort/radar power scales to `0.65f`; in `RadarEa`, `1.0f`.
      - *EMCON, ESM & Friendly Co-Band EMI:* Pure `C2Attack` still breaks EMCON, emits RF detectable by enemy ESM/ELINT in its active C2 bands, consumes thermal/fuel/Surge budgets normally, and **still causes Friendly Co-Band EMI** against friendly radars/receivers sharing those actively transmitted `VHF`/`UHF`/`L`/`S` bands (while causing zero EMI on non-transmitted higher radar bands like `X`/`Ku`).
    - When `Hybrid` or `RadarEa` is selected, Compass Call gets full Growler-equivalent multi-beam AESA, 3D elevation/bank masking, escort bubble, and Surge behavior (with `Hybrid` scaling radar power to `0.65f`).

---

### 5.3 4-Layer C2 Attack Model (`C2AttackMath.cs`, `EwC2AttackManager.cs`, `C2AttackPatch.cs`)

#### A. Per-Victim C2 Disruption Load (`C2Load`)
Evaluated on a throttled tick (`0.5 s` mission-time cache per active unit, driven from `EwMapOverlayManager.Update()` → `EwC2AttackManager.Tick(now)`, zero allocations in steady state):

- **Eligible jammers:** Active offensive/universal jammers in `EwJammerRegistry.ActiveJammers` where:
  - Jammer is radiating (`IsSensorEffectivelyOn`, `Jams.Value`, not `InPause` look-through, not `CarrierLaunchStandby`),
  - Host unit is hostile to victim (`jammer._baseObject._taskforce != victim._taskforce`),
  - Jammer or host has `EcmCapabilities.C2Attack`,
  - Effective `AirborneEaMode` is `C2Attack` (`modeScale = 1.0f`) or `Hybrid` (`modeScale = 0.65f`).
- **RF, ERP Normalization, Stacking & Off-Beam Geometry *(our call)*:**
  - Within `ep._maxRange`, within `RadarCalculator.getRadarHorizon`, and clear terrain LOS (reusing `UnitSensorCache` / `TerrainUtils` on the 0.5 s cached tick, not every `ReactionTime` query).
  - Applies existing `EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim` (supports `MultiBeamAESA` up to 3 beams) and off-axis sidelobe attenuation via `EwPhysicsMath.ComputeJammerOffBoresightEmission` (consistent with `NetworkEwMath.ComputeDatalinkJamLoad` — victims outside `halfFov` take attenuated sidelobe load rather than an abrupt cliff to zero) plus `GetUnitCombinedPowerMult` (Surge, RAT/InternalGen, 3D elevation & bank masking).
  - **Normalized Clamped ERP Scaling:** Compute `clampedErp = clampedPeakKw * gainFactor` (using `AirborneAnd3DEwMath.ComputeClampedJammerPeakPowerKw`), then normalize gently against a reference EA-37B cheek baseline (`refErp = 420.0` kW-eq, exponent `0.5` → `erpFactor = Clamp(sqrt(clampedErp / refErp), 0.35, 1.50)` `[Gameplay Estimate]`) multiplied by `ecmProfile.C2PowerScale` (`[0.5, 1.5]`) and inverse-square range `(100.0 / max(rangeKm, 1.0))^2`. This honors the partner modder's `.ini` power (preserving the weaker `~0.44×` nose/tail array factor vs. `1.0×` broadside cheeks) while keeping standoff envelopes predictable across Workshop mods without requiring brittle exact kW matching.
  - **Multi-Jammer Stacking:** Multiple hostile C2 jammers affecting the same victim **sum linearly** (matching `NetworkEwMath` / combined-jammer physics), allowing pairs of Compass Calls or Surge bursts to push through Tier 1 LPI/CEC links.
  - **C2 Band Match:** Weighted toward communications/C2 bands (`VHF`, `UHF`, `L-Band` = `1.0×`; `S-Band` = `0.75×`; `C-Band` = `0.60×`; `X`/`Ku`-only pods = `0.25×` `[Gameplay Estimate]`). Uses the best matching frequency in `ep._frequencies` weighted by `GetBandPowerFactorForJammer`.
- **Victim C2 Resilience (`C2Resilience`):**
  - Combines the victim's datalink/C2 modernization tier (from `SPEAR.CEC` `CecEwBridge` when active, else native `ReactionTime.DatalinkTier(victim)`), `Crew` skill tier, and `SPEAR.CEC.CecModuleSimulation.GetState(victim).Factor` (battle-damaged communications/radars degrade faster!):
    - Legacy / Tier 3 (`Link 11`, `RuNaval`, `HN-900`, un-networked voice C2): low resilience → Heavy/Severe disruption out to deep standoff (`~80–150+ nmi` `[Gameplay Estimate]`).
    - Modern FHSS / Tier 2 (`Link 16`, `JSIDLS`, `TKS-2`, `Fort-TVM`): medium resilience → Heavy disruption at medium standoff (`~45–90 nmi` `[Gameplay Estimate]`).
    - Directional LPI / Tier 1 (`USG-2 CEC`, `TTNT`, `MADL`, `IFDL`): high resilience → Light disruption at medium standoff, Heavy/Severe only under close standoff, Surge, or stacked jammers (`~20–50 nmi` `[Gameplay Estimate]`).
    - **SATCOM-backed units *(our call)*:** Capped at **`Light`** (`C2Load` clamped to `<= 0.74f`), matching `EwDatalinkManager`'s existing `Tier0_SatcomImmune` rule — local tactical voice/OODA still feels mild `Light` friction (`1.25×–1.55×`), while strategic SATCOM preserves deconfliction, datalink-source broadcasting, and prevents `Severe` local-plot isolation.
- **Three Severity Bands (`C2DisruptionLevel`, `[Gameplay Estimate]`):**
  - **`None`** (`C2Load < 0.35`): No C2 Attack penalty.
  - **`Light`** (`0.35 <= C2Load < 0.75`): Contested comms.
  - **`Heavy`** (`0.75 <= C2Load < 1.20`): Degraded C2 & broken network deconfliction.
  - **`Severe`** (`C2Load >= 1.20`): Isolated unit — local plot only, maximum capped OODA slowdown.

#### B. Layer 1 — Native OODA & Deconfliction (`C2AttackPatch.cs` on `SeaPower.ReactionTime`)
All `ReactionTime` postfixes first check `EwConfig.EnableMod && EwConfig.EnableC2Attack && ReactionTime.EnabledFor(unit)` *(our call — strict OODA-OFF gating so zero partial OODA hooks leak when a player disables native OODA in difficulty settings)*, then perform an O(1) zero-GC lookup in `EwC2AttackManager.TryGetVictimState(unit, out C2VictimSnapshot snap)`:

| Hooked Method | Light (`0.35–0.74`) | Heavy (`0.75–1.19`) | Severe (`>= 1.20`) | Guardrails |
|---|---|---|---|---|
| `ReactionTime.OrientDelay` | `× 1.25 .. 1.55` | `× 1.55 .. 2.10` | `× 2.10 .. 2.50` (hard cap `2.50×`) | Only when `__result > 0f`. |
| `ReactionTime.ConcurrentOrientLimit` | Unchanged | `Math.Max(1, __result - 1)` | `Math.Max(1, (__result + 1) / 2)` (at least `-1`, floor `1`) | Floor `1` — never deadlocks Orient queue. |
| `ReactionTime.Acquisition` | `× 1.10 .. 1.25` | `× 1.25 .. 1.55` | `× 1.55 .. 1.85` (hard cap `1.85×`) | Only when `__result > 0f`. If `vwp != null && vwp._automatic` (CIWS/autonomous mounts), cap multiplier at `1.15×` so close-in self-defense never freezes! |
| `ReactionTime.CanOrientRemoteTracks` | Unchanged | `false` | `false` | Forces local-sensor orientation under Heavy/Severe C2 Attack. |
| `ReactionTime.IsDatalinkSource` | Unchanged | `false` | `false` | Jammed AWACS/flagship stops broadcasting oriented contacts to taskforce. |
| `ReactionTime.CanDeconflictTargets` | Unchanged | `false` | `false` | Multiple enemy ships/SAMs stop deconflicting salvos and double-shoot targets. |
| `ReactionTime.UsesLocalPlotOnly` | Unchanged | Unchanged | `true` | Isolated unit falls back strictly to local plot (only when native `OrientActive` is true). |

*(Note: When a player disables native OODA in Sea Power's difficulty settings, `ReactionTime.EnabledFor(unit)` is `false`, so all Layer 1 postfixes cleanly no-op without ever forcing OODA ON. Meanwhile Layers 2, 3, and 4—datalink/CEC/missile-uplink severing, Counter-ARM coordination disruption, and AI launch/alert delays—continue working normally!)*

#### C. Layer 2 — Standoff Comms & Datalink Specialist (`EwDatalinkManager.cs` + `NetworkEwMath.cs`)
- Inside `EwDatalinkManager.ComputeReceiverBandJamLoad`:
  - Check jammer `EcmCapabilities.C2Attack` and active `AirborneEaMode`:
    - `C2Attack`: apply `2.2f * ecmProfile.C2PowerScale` comms-jam power multiplier on `VHF`/`UHF`/`L`/`S` bands (`1.35f` on `C`/`X`/`Ku`) `[Gameplay Estimate]`.
    - `Hybrid`: apply `1.4f * ecmProfile.C2PowerScale` on `VHF`/`UHF`/`L`/`S` (`1.15f` on higher bands).
    - `RadarEa`: `1.0f` (standard Growler baseline).
- Result: Compass Call severs enemy CEC/Link 16/Link 11 peer links and mid-course missile radio uplinks at genuine standoff range without breaking Growler balance.
- **Active-Seeker Pitbull Isolation (from EA-37B doctrine):** Inside `EwDatalinkManager.EvaluateMissileUplinkJamLoad`, if an `ActiveRadarSeeker` missile already has its onboard seeker active (`isActive()`), mid-course uplink jamming does **not** sever/drop its connection (once pitbull, the missile tracks autonomously without the launch uplink).

#### D. Layer 3 — Land SAM IADS & Counter-ARM Disruption (`EwCounterArmManager.cs`)
- When a land SAM site or ground radar is under C2 Attack (`C2Load >= 0.35`):
  - Add `+2..8 s` C2 disruption delay (scaled by `C2Load`) to Counter-ARM reaction and blinking handoff timing `[Gameplay Estimate]`.
  - Under `Heavy` / `Severe` C2 Attack (`C2Load >= 0.75`), remote land-to-land umbrella coordination beyond `5 nmi` (`HoldProtectedByUmbrella`) is treated as link-disrupted (matching jammed peer datalink behavior).

#### E. Layer 4 — Higher-Level AI Command Tempo (`C2AttackPatch.cs` on `AI` & `Taskforce`)
- **`AI.CheckCAPLaunch` & `AI.CheckAirstrikeLaunch` (Prefix):**
  - On AI-controlled carriers/airbases under `Heavy` or `Severe` C2 Attack, enforce a bounded C2 comms-delay window (`20 s` Heavy, `45 s` Severe `[Gameplay Estimate]`) between allowed launch checks (using a per-unit timestamp dictionary, reset when jamming lifts). Never blocks player manual flight-deck orders; never permanently bricks an AI airfield (only stretches its scramble/strike reaction tempo).
- **`Taskforce.RaiseAlert` Sensor-Activation Deferral *(our call — AI taskforces only, active timer)*:**
  - Scope: Strictly **AI taskforces only** (`!unit.IsPlayerObject`) and suppresses **only** `EnableAllActiveSensors(false)` inside `Taskforce.RaiseAlert` — never suppresses `_weaponStatus` escalation (so ships with radars already active can always defend themselves) and never interferes with player commands.
  - Mechanism: During `Taskforce.RaiseAlert` on an AI taskforce, any unit currently under `Severe` C2 Attack without `HasObservedIdentifiedInboundWeapon()` defers its `EnableAllActiveSensors(false)` call and stores a per-unit `PendingAlertSensorTime = now + 15..30 s` (`[Gameplay Estimate]`, scaled by crew skill) in `EwC2AttackManager`.
  - Deferred execution: `EwC2AttackManager.Tick` monitors pending timers; as soon as `now >= PendingAlertSensorTime`, `HasObservedIdentifiedInboundWeapon()` becomes true, or C2 disruption drops below `Severe`, it clears the timer and executes `unit.EnableAllActiveSensors(false)` **unless** the unit is destroyed, in explicit EMCON, or currently suppressed by `EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable(unit)`.

#### F. Symmetrical AI Doctrine for Compass Call
- AI units with `EcmCapabilities.C2Attack` start in `DefaultEaMode` (`C2Attack`).
- On a slow human-paced cadence (`20 s` cooldown `[Gameplay Estimate]`), an AI Compass Call may switch to `Hybrid` when friendly strike aircraft are actively closing within hostile SAM envelope (`<= 40 nmi` of its jammed target) and return to `C2Attack` once threats clear. Manual player clicks always lock player control.

---

### 5.4 UI, Map Overlay & Diagnostics

1. **Unit Status → Electronic Warfare (`EwUnitStatusTabPatch.cs`):**
   - **On C2-capable units (e.g., Compass Call):** Add a compact `EA MISSION MODE` selector row (`C2 Attack` | `Hybrid` | `Radar EA`) inside the Jammer / Airborne EW section, hidden completely on non-C2 units (zero clutter for Growlers/ships).
     - Live subtitle under the row: e.g. `C2 Attack (100% C2 · 0% Radar) · Disrupting 4 hostile units (2 isolated)` or `Hybrid (65% C2 · 65% Radar)`.
   - **On friendly units being hit by hostile C2 Attack:** Add a single compact status line inside `Incoming Spectrum Picture` (below `Datalink / CEC`):
     - `C2 / OODA: CONTESTED (Light)` / `DEGRADED (No Deconfliction)` / `ISOLATED (Local Plot Only)` with hover tooltip showing Orient multiplier, Acquisition multiplier, and active slot cap.
2. **Tactical Map Overlay (`EwMapOverlayManager.cs`):**
   - When `MapShowJammerBeams` is enabled and a jammer is in `C2Attack` or `Hybrid` mode, tint its beam/label distinctly (`C2` amber-violet in `C2Attack`, split/teal-amber in `Hybrid`, existing cyan/orange in `RadarEa`) so players see at a glance which mission mode their Compass Call is flying.
3. **F10 EW Debug Overlay (`EwDebugOverlay.cs`) & Config (`EwConfig.cs`):**
   - New config keys under `[EW]`:
     - `EnableC2Attack` (default `true`)
     - `EnableExternalEwProfiles` (default `true`)
     - `AllowExternalEwOverrides` (default `false`)
   - F10 panel displays external `ew_profiles.ini` load summary (loaded mods/files/entries/warnings + `Reload External Profiles` button) and live C2 Attack counters (active C2 jammers, disrupted units by severity, delayed AI launches).

---

### 5.5 Conformal Multi-Face `ArrayGroup` & Body-Sector Routing

*(User confirmed Option 1: keep all 4 conformal faces on the EA-37B with native `ArrayGroup` and body-relative sector routing in `SPEAR.EW`.)*

1. **Unified Suite Accounting (Zero Fake 4× Pod Stacking):**
   - In `EwMultiPodAndSurgeManager.RefreshMultiPodAndThreatSensing`, offensive ECM entries sharing a non-empty `ArrayGroup` on the same unit count as **one logical EW suite** (`TotalOffensivePods` / `CorridorPodCount` counts unique array groups + ungrouped pods, never multiplying `CombinedSimultaneousBands` by 4 and never spawning a fake `SecondaryJammer` on another face of the same group).
2. **Body-Relative Sector Resolution (`ArrayGroup` Routing):**
   - Given a radiating primary jammer in `ArrayGroup G` on `host` and a victim at `victimPos`:
     - Compute the victim's horizontal body-relative bearing `relAzDeg` in `[-180, 180]` (`0° = host.transform.forward`, `+90° = host.transform.right`, `-90° = -host.transform.right`).
     - Resolve the operational (`!IsDestroyed && !Inoperable.Value`) face in `ArrayGroup G` whose `[SectorMinDeg, SectorMaxDeg]` contains `relAzDeg`.
     - If no operational face covers `relAzDeg` (e.g., an uncovered sector or a damaged face on a ship/land host; note aircraft in *Sea Power* have no per-sensor component damage model), or if the victim lies beyond the matching face's `_maxRange`, return **zero** power for that victim!
     - Otherwise, evaluate **that matching face's** `ECMParameters` (`_peakPower`, `_gainFactor`, `_maxRange`, `_jamConeFov`, `_frequencies`) and `EcmEwProfile` — regardless of which single slot in `ArrayGroup G` vanilla `JamTask` toggled `Jams.Value = true` on!
     - **Non-duplicate evaluation:** When multiple entries in the same `ArrayGroup` happen to have `Jams.Value == true` simultaneously (e.g., AI or manual toggle), only the **canonical primary radiating entry** of that `ArrayGroup` contributes per victim (using the bearing-matched face's parameters) so a victim is never double-counted by two slots of the same suite.
   - **Tactical Payoff on EA-37B:** Flying a broadside racetrack keeps targets inside the `120°` Port or Starboard cheek (`35 kW`, `Gain=12`, `250 nmi`). Flying nose-on or tail-on automatically routes through the weaker `60°` Nose or Tail face (`10 kW`, `Gain=8`, `150 nmi`), making broadside racetracks tactically essential!

---

### 5.6 EA-37B Compass Call Mod Updates (`G:\Project\EA-37B-Compass-Call`)

*(User authorized updating the EA-37B mod files directly alongside SPEAR.)*

1. **Remove obsolete `usaf_ea37b_compass_call_ew.dll`:** That DLL was ABI-pinned to standalone `DynamicEW 0.6.1` (`com.dynamicew.seapower`) and actively blocked all 4 arrays under SPEAR. Keep `usaf_ea37b_fan_visuals.dll` untouched.
2. **Update [systems/sensors/usaf_ea37b.ini](file:///G:/Project/EA-37B-Compass-Call/systems/sensors/usaf_ea37b.ini):**
   - Keep `usaf_ea37b_bl3_port` & `usaf_ea37b_bl3_starboard` at strong cheek power (`PeakPower=35`, `Gain=12`, `JamConeViewArcs=120`, `MaxRange=463`).
   - Lower `usaf_ea37b_bl3_nose` & `usaf_ea37b_bl3_tail` to authentically weaker fore/aft power (`PeakPower=10`, `Gain=8`, `JamConeViewArcs=60`, `MaxRange=277.8` — ~19% of cheek ERP).
   - Add a passive Wideband ESM/SIGINT sensor (`[usaf_ea37b_bl3_esm]`, `Kind=ESM`, 360° wideband passive intercept receiver).
3. **Update [aircraft/usaf_ea37b.ini](file:///G:/Project/EA-37B-Compass-Call/aircraft/usaf_ea37b.ini):**
   - Increment `NumberOfSensorSystems=6` and add `[SensorSystem6]` (`Type=ESM`, `SystemName=usaf_ea37b_bl3_esm`).
4. **Add `G:\Project\EA-37B-Compass-Call\ew_profiles.ini`:**
   - Declare all 4 conformal faces (`ArrayGroup = CompassCallBL3`, `Architecture = MultiBeamAESA`, `SimultaneousBands = 3`, `PowerSource = AirborneInternalGen`, `Capabilities = C2Attack`, `DefaultEaMode = C2Attack`, exact `SectorDeg` arcs), `[ESM:usaf_ea37b_bl3_esm]` (`Tier = Wideband`), and `[Airframe:usaf_ea37b]` (`BusClass = HeavyApuBus`, `Capabilities = C2Attack`, `DefaultEaMode = C2Attack`).
5. **Update `_info.ini` and `language_en/` descriptions:** Point to **SPEAR** instead of `DynamicEW 0.6.1` and document the wideband ESM/SIGINT receiver and weaker nose/tail arrays.

---

## 6. Calls Made vs. Left to the Builder

### Calls Made in This Spec (For User Confirmation)
1. **External bridge format:** Mirror `SPEAR.CEC`'s `ew_profiles.ini` / `ew/*.ini` pattern + a small public C# API + built-in `EA-37B`/`EC-37B`/`EC-130H` keyword fallback.
2. **Mode power split & pure `C2Attack` subsystem rules (`[Gameplay Estimate]`):** `C2 Attack` = `100%` C2 / `0%` Radar EA (`2.2×` comms/datalink); `Hybrid` = `65%` C2 / `65%` Radar EA (`1.4×` comms/datalink); `Radar EA` = `0%` C2 / `100%` Radar EA (`1.0×` baseline). In pure `C2Attack`, `Auto` band focus targets `VHF`/`UHF`/`L`/`S`, `MultiBeamAESA` virtual beams 2–3 score C2 targets (flagships/AWACS/carriers/airbases), offensive pods provide `0%` radar self-screening/escort bubbles (while separate dedicated `Defensive` pods stay active), and Friendly Co-Band EMI still applies on active C2 bands.
3. **ERP normalization, stacking & SATCOM ceiling:** `C2Load` normalizes clamped airborne ERP gently (`sqrt(clampedErp / 900)` clamped `[0.5, 1.5]`) × `C2PowerScale` so standoff ranges stay consistent across third-party `.ini` mods; multiple C2 jammers sum linearly with smooth off-beam sidelobes; SATCOM-backed units cap at `Light` (`<= 0.74`, consistent with `Tier0_SatcomImmune`).
4. **Hard OODA caps & CIWS protection:** Orient slowdown capped at `2.50×`, Acquisition capped at `1.85×`, automatic CIWS mounts (`_automatic`) capped at `1.15×`, concurrent orient slots floored at `1`.
5. **Native OODA OFF handling:** All Layer 1 `ReactionTime` postfixes gate on `ReactionTime.EnabledFor(unit)` (never forcing OODA on); Layers 2–4 (datalink/CEC severing, Counter-ARM disruption, AI launch/alert tempo) still function normally.
6. **AI `RaiseAlert` deferral & AI Compass Call switching:** `RaiseAlert` deferral applies only to AI taskforces' `EnableAllActiveSensors` (never `_weaponStatus` or player units) via a bounded `15–30 s` pending timer that respects EMCON and Counter-ARM; AI Compass Call defaults to `C2 Attack` and shifts to `Hybrid` on a slow 20 s cadence only when friendly aircraft enter the jammed target's SAM envelope.

### Left to the Builder (Implementation Details)
- Exact internal struct layouts, dictionary pooling/cleanup hooks (`OnUnitDestroyed`, `ClearAll` on `EwPlugin.Shutdown`), and caching intervals (`~0.5 s`).
- Exact Harmony patch method signatures, reflection helpers for private `AI` fields (`_baseObject`, `_airstrikeAllowedTime`), and safe null-guards.
- Exact NoesisGUI visual styling/colors matching `EwUnitStatusTabPatch.cs` and `EwMapOverlayManager.cs`.
- Offline test suite coverage in `tests/SPEAR.EW.Tests/` (`C2AttackMath`, `EwExternalProfileLoader`, mode splits, CIWS cap, zero-GC allocation check) and `docs/EW/` player/modder documentation updates.
