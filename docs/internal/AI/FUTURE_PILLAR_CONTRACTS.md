# Future-Pillar Integration Contracts (`SPEAR.Sonar`, `SPEAR.BMD`, `SPEAR.AirOps`)

[All SPEAR documentation](../../README.md) · [AI README](README.md) · [BMD README](../BMD/README.md) · [AirOps README](../AirOps/README.md) · [Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#3-suite-architecture-spear-core--13-modular-pillars)

> [!IMPORTANT]
> **Docs-only contract.** Per the AI Wave 5 design, **no speculative C# seam interfaces, reflection bridges, or config toggles** exist in `SPEAR.Core` or `SPEAR.AI` for unbuilt pillars (`SPEAR.Sonar`, `SPEAR.BMD`, `SPEAR.AirOps`). Wire direct C# calls between pillars only when each target pillar enters active implementation.

This document defines the exact physical, temporal, and tactical boundaries `SPEAR.AI` expects once each future pillar ships. Every contract preserves strict real-world naval/military physics, historical doctrine, and zero-omniscience honesty.

---

## 1. `SPEAR.Sonar` Contract (Underwater Acoustics & ASW)

### Current Pre-`SPEAR.Sonar` Baseline in `SPEAR.AI`
- **Evasion (`AswTorpedoEvasionPatch`):** Reads only own-taskforce `PlottingTable` / `Vehicle.KnownUnityPosition`, audible active-ping flag, own bathythermograph `Environment.getLayerHeight(ownGeoPosition)`, and `ReactionTime.SoftKillReadyAfter`.
- **TMA & safety (`AswHonestTmaAndSafetyPatch`):** `BuildContactSolution`, `ClassifySubmergedContact`, `IdentifySubmergedContact`, `SafeToGoShallow`, `NearestThreatDistanceNM`, `BelievesSpotted`, `SafeToFireCruiseMissile`, and `LaunchLikelySeen` never peek ground-truth positions, enemy seeker state, or cross-taskforce `_enemiesInvestigatingThisUnit`.
- **Patrol & assignment (`AswMaritimePatrolPatch`, `AswAssignmentPatch`):** Helo/MPA `MaritimePatrol` uses passive-first / active-fallback sonobuoy selection (EMCON + `WeaponStatus.Hold` gated), and `CheckASWAssignment()` tracks `1–2` investigators per submarine track per taskforce using `PlottingTable.LocalVehicles` `KnownUnityPosition`.

### Integration Boundary When `SPEAR.Sonar` Ships

| Cue / Data Item | Producer (`SPEAR.Sonar`) | Consumers (`SPEAR.AI`) | Realism & Honesty Contract |
| --- | --- | --- | --- |
| **Acoustic cue fidelity & bearing error** | Passive hull/towed/sonobuoy/dipping sonar solver | `TorpedoEvasion`, `BuildContactSolution`, `CheckASWAssignment` | Provide bearing + angular standard deviation (`sigmaDeg`) derived from array aperture, frequency band, SNR, and self-noise — never exact ground-truth bearing to `0.0°`. |
| **Estimated range & depth band** | Passive TMA / multipath / active echo solver | `BuildContactSolution`, `TorpedoEvasion`, `ClassifySubmergedContact` | Supply range estimate + uncertainty (`rangeMinNm..rangeMaxNm`) and coarse depth band (`above layer` / `below layer` / `deep` / `unknown`). Mark unestimated passive contacts as bearing-only. |
| **Local SVP / thermocline layer depth** | Environmental sound-velocity profile model | `SubmarineStates.TorpedoEvasion`, `BuildContactSolution`, `SafeToGoShallow` | Report own-position layer height (XBT/SVP) and acoustic duct attenuation. `SPEAR.AI` must only ever query *own* `_geoPosition`, never an enemy submarine's or torpedo's position. |
| **Active ping detection flag** | Acoustic intercept / transient detector | `VesselStates.TorpedoEvasion`, `SubmarineStates.TorpedoEvasion`, `BelievesSpotted` | Emit an audible intercept flag + estimated bearing when an active sonar or active torpedo seeker pings above local noise floor (honoring propagation loss and layer masking). |
| **Towed-array & hull baffle geometry** | Platform acoustic array geometry model | `ClearBafflesTurningBack`, `ClearBafflesListening`, `FormationClearBafflesListening`, `TorpedoEvasion` | Provide own-ship blind-sector azimuth half-angle and stabilization settle time after a turn so AI only clears baffles through the real blind cone and accounts for towed-array straightening delay. |
| **Honest TMA contact age & staleness** | Track fusion / sonar contact tracker | `CheckASWAssignment`, `BuildContactSolution`, `NearestThreatDistanceNM` | Expose `lastAcousticUpdateTime` and solution confidence / drift radius so stale passive tracks widen uncertainty and eventually drop off `CheckASWAssignment` instead of holding omniscient locks forever. |

### Non-Negotiable Constraints
- `SPEAR.AI` must **never** read `_torpedoToEvade._seeker`, `_onWire` (on enemy torpedoes), `_ap._seekerFOV`, `_ap._maxDepthUnity`, or raw enemy `transform.position` once `SPEAR.Sonar` exists.
- Passive sensors (towed array, passive sonobuoys) remain usable under EMCON; active sonar pinging and active sonobuoys stay blocked while `Emcon.Value == true`.

---

## 2. `SPEAR.BMD` Contract (Exoatmospheric Ballistic Missile Defense)

### Current Pre-`SPEAR.BMD` Baseline in `SPEAR.AI`
- **`AiAawcCoordinator` & `DeconflictionAndSalvoPatch`:** Coordinates multi-ship AAW allocations on a `0.75 s` cached tick with `6 s` C2 handover, per-threat `SLS` / `SSL` / `SSS` salvo wave cadence, FEZ/MEZ airspace deconfliction (`5..150 nmi`), and `SM-1` / `SM-2` / `SM-6` atmospheric weapon selection (`TEWA`).
- **Existing limitation:** Short-bracket atmospheric AAW re-fire windows (seconds to tens of seconds) cannot safely govern exoatmospheric intercepts (`SM-3` / `RIM-161B/C/D`), whose midcourse flight times span **minutes**.

### Integration Boundary When `SPEAR.BMD` Ships

| Contract Surface | Producer / Owner | Consumer | Behavior & Realism Contract |
| --- | --- | --- | --- |
| **Separate BMD vs. AAW engagement brackets** | `SPEAR.BMD` (munition & trajectory classification) | `AiAawcCoordinator`, `DeconflictionAndSalvoPatch`, `TewaWeaponSelectionPatch` | Classify exoatmospheric hit-to-kill interceptors (e.g., `RIM-161` / `SM-3`) into a dedicated BMD engagement bracket — **never** mix them into short-range atmospheric `AAW` salvo sizing, `MEZ`/`FEZ` fighter corridors, or `SPG-62` CW illumination checks. |
| **Multi-minute shoot-look-shoot windows** | `SPEAR.BMD` (ballistic intercept time-of-flight & kill assessment) | `AiAawcCoordinator`, `DeconflictionAndSalvoPatch` | Provide predicted intercept timestamp + kill-assessment delay window (often `60–300+ s`, spanning boost/midcourse/post-intercept confirmation) so AI waits for observable kill assessment before re-firing `SLS` / `SSL` salvos instead of spamming interceptors every few seconds. |
| **External launch-warning & cue handoff** | `SPEAR.BMD` space/ground segment (`SBIRS`/`DSP`/`AN/TPY-2`) | `SPEAR.AI` (AWS doctrine / threat alert), `SPEAR.CIC` | Feed track quality, launch azimuth/impact-point ellipse, and time-to-impact solely from valid sensor/satellite tracks — never raw engine ballistic projectile lists. Honor `Auto-Special` / `Auto-Semi-Auto` / `Manual` AWS doctrine authorization. |
| **AEGIS radar-budget coupling** | `SPEAR.Radar` (shared dwell scheduler) | `SPEAR.AI` (`AiAawcCoordinator`) | Respect reduced low-altitude AAW track update capacity when ships dedicate phased-array energy to ballistic horizon/volume search so escort AAW assignments balance BMD shooters vs. AAW horizon defenders. |

### Non-Negotiable Constraints
- Zero `SPG-62` CW illumination or proximity-fuze assumptions for `SM-3` (`SPEAR.BMD` uses S-band IFTU uplink + direct hit-to-kill kinetic intercept).
- Atmospheric self-defense leaker overrides (`Priority` inside short range) must always preempt BMD allocation waits when an AShM threatens the shooter.

---

## 3. `SPEAR.AirOps` Contract (Flight Deck, WOD & Carrier Aviation)

### Current Pre-`SPEAR.AirOps` Baseline in `SPEAR.AI`
- **`AewAndTankerSupportPatch`:** Positions AEW aft/lateral (`155°`, `18–40 nmi`), lifts player-only gate on emergency refuel, triggers proactive pre-bingo refuel near `~22%` reserve margin, and scrambles `1` AI tanker to aft orbit (`180°`, `15–35 nmi`).
- **`SeadAndEscortPatch` & `WeatherStrikePatch`:** Coordinates supporting SEAD staging (`<= 120 nmi`), fighter escorts (`<= 180 nmi`), overcast/night precision loadout filtering, and sub-deck cloud ingress clamps.
- **`ShipChaffTurnPatch`:** Already yields to `PerformingAirOps`, `PlayerOverride`, `CounterLaunch`, `TorpedoEvasion`, and `AvoidingCollision`.

### Integration Boundary When `SPEAR.AirOps` Ships

| Contract Surface | Producer (`SPEAR.AirOps`) | Consumers (`SPEAR.AI`) | Behavior & Realism Contract |
| --- | --- | --- | --- |
| **Carrier WOD turn advisory windows** | `SPEAR.AirOps` (relative wind, crosswind, CATOBAR/STOBAR/STOVL & sea-state envelope) | Carrier AI steering (`VesselStates`, `ShipChaffTurnPatch`) | Provide desired WOD course, minimum speed, and active launch/recovery window start/end. **Must yield immediately** to higher-priority safety states (`TorpedoEvasion`, `AvoidingCollision`, `PlayerOverride`) and never override manual player helm orders. |
| **Cyclic deck timing coordination** | `SPEAR.AirOps` (spotting, catapult/wire availability, fouled-deck timers, turnaround queues) | `AewAndTankerSupportPatch`, `SeadAndEscortPatch`, `UnitFormation` ASW helo launch logic | Expose next available launch/recovery window and deck-fouled status so AI batches AEW/tanker/strike/ASW launches into realistic cyclic windows instead of demanding simultaneous launch+recovery or stranding aircraft overhead waiting on a closed deck. |
| **Case I / II / III recovery & bolter reserves** | `SPEAR.AirOps` (visibility/night/sea-state recovery mode, bolter/wave-off probability) | `AewAndTankerSupportPatch` (bingo & tanker scramble) | Supply Case III marshal time overhead and weather-adjusted recovery fuel reserve so AI raises pre-bingo tanker/RTB margins during night/fog/heavy seas instead of running dry after a single wave-off. |
| **Bring-back weight, fuel dump & jettison** | `SPEAR.AirOps` (max carrier trap weight, live external-store mass/drag from `SPEAR.RCS`) | AI strike/recovery & defensive evasion states | Signal `overweightForTrap` + excess kg before final approach so AI prioritizes fuel dumping or controlled jettison of unexpended ordnance (honoring `WeaponStatus.Hold` / player orders and safe drop zones). |
| **Sea-state / list / deck-damage lockout** | `SPEAR.AirOps` + `SPEAR.Damage` (RAST/Beartrap limits, list/trim, damaged wires/cats) | `UnitFormation` helo launch, `AewAndTankerSupportPatch`, `CheckASWAssignment` | Report flight-deck `Open` / `Restricted` / `Closed` state so AI stops scheduling carrier/escort helo launches in hurricane seas or on crippled decks, and diverts recovering aircraft to alternate carriers/airfields when available. |

### Non-Negotiable Constraints
- Carrier WOD maneuvers must never disable self-defense torpedo evasion, collision avoidance, or manual player course/speed commands.
- External-store drag and mass penalties remain anchored to `SPEAR.RCS`'s single pylon/store inventory source of truth.
