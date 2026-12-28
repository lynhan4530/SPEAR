# AI

[All SPEAR documentation](../../README.md)

Add AI doctrine design notes, reference files, and test reports directly to this folder.

[Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#3-suite-architecture-spear-core--13-modular-pillars) · [Discovery & vanilla audit](AI_DISCOVERY_AND_ANALYSIS.md) · [CIC boundary](../CIC/README.md) · [BMD boundary](../BMD/README.md) · [AirOps](../AirOps/README.md) · [Shared crew skill contract](../Shared/CREW_SKILL.md)

## Boundary with `SPEAR.CIC`

`SPEAR.AI` and `SPEAR.CIC` are separate pillars:

- **`SPEAR.CIC`** owns **perception, prioritization, and delay** — *when and in what order* a crew (player or AI) reacts, orient/threat queues, and autonomous-mount vs. CIC-directed weapon gates.
- **`SPEAR.AI`** owns **active tactical execution and doctrine** — *what* AI-controlled units choose to do to exploit or survive SPEAR's physics across all pillars (without silently overriding manual player orders).

## Phased Rollout Status (Parent [#36](https://github.com/lynhan4530/SPEAR/issues/36))

1. **Foundation, player-order safety & honest threat/CM gating ([#92](https://github.com/lynhan4530/SPEAR/issues/92) — merged in `0.37.0.0`, live & manually verified):** Register `SPEAR.AI` pillar + small cross-pillar helpers (`SPEAR.EW`, `SPEAR.CIC`, `SPEAR.Game`); fix `PlayerOverride`/waypoint vs. evasion deadlock, `AllowCombatSpeedControl`, EMCON leaks (`CAP`, `CombatAirPatrol`, `EngageAirContact`), `ECM.stopJammmingTarget` bug (`SelfScreenNoisePower` is already handled by `SPEAR.EW`), and `CheckForRadarScan` `= 3.0` timer bug; strip remaining `CurrentTarget` omniscience from AI engagement/evasion/defensive-jam and `SensorSystemECM` enemy-table lookup; gate chaff/flare auto-dispense on `ReactionTime.SoftKillReadyAfter` and RF-vs-IR threat type.
2. **Multi-ship deconfliction, salvo sizing & AWS doctrine statements ([#93](https://github.com/lynhan4530/SPEAR/issues/93) — next):** Fix `CheckIfAlreadyHandled` double-count, taskforce ownership, residual salvo math, and Tier-4 formation leak; add AWS Doctrine Statements (`Auto-Special`, `Auto-Semi-Auto`, `Auto-SM`, SLS/SSL per threat class, WRA, FEZ/MEZ); fix blind longest-range SAM selection and surface AShM 1-per-tick trickle fire; apply doctrine to AI taskforces; fix `TacticalDoctrineViewModel.Dispose()` and missing telegraph/submarine UI items.
3. **RWR-gated defensive notching & signature discipline ([#94](https://github.com/lynhan4530/SPEAR/issues/94) — planned):** Seeker-aware `AdvancedMissileEvasion` (coordinated with `SPEAR.EW`): dynamic drag-then-notch vs. Pulse-Doppler ARH/SARH, kinematic/chaff vs. CW/RC, dry/idle throttle + flares vs. IR/IIR, non-psychic exit; stealth aspect/bay discipline (`SPEAR.RCS`), IR/afterburner discipline (`SPEAR.IR`), and threat-WEZ-aware EW/anti-ARM cooperation (`SPEAR.EW`).
4. **Weather-aware strike, precision envelopes, buddy-lasing & support ([#95](https://github.com/lynhan4530/SPEAR/issues/95) — planned):** Cloud-deck/night-aware loadout filtering and below-overcast ingress/release (`SPEAR.Seeker` Phase 4); fix `LaserHoming` missile range (`AGM-123` etc.), LOAL LGB release, glide envelopes, and ventral-masking-safe `Aligning` Laser Guard; AI buddy-lasing; implement `AirStrikeStates/SEAD`, fighter escorts, standoff `JammerAttack`, offset AEW, and AI tanker/refueling.
5. **ASW tactics & future-pillar hooks ([#96](https://github.com/lynhan4530/SPEAR/issues/96) — planned):** Fix vanilla ASW state bugs (8× slow port turns, sub baffle-clear course wipe, helo/MPA sonobuoy deployment, omniscient torpedo evasion) coordinated with `SPEAR.Sonar`; reserve clean seams for `SPEAR.BMD` shoot-look-shoot and `SPEAR.AirOps`.

## Realism & Compatibility Policy

- Never implement omniscient or instant arcade dodging; AI reacts only to information its sensors/RWR/datalinks actually possess, after crew reaction delay.
- Never silently override manual player course, speed, EMCON, or Weapons Hold orders.
- Do not add cross-mod compatibility with *ExtendedGuidance*.
