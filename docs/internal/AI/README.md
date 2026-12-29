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
2. **Multi-ship deconfliction, salvo sizing & AWS doctrine statements ([#93](https://github.com/lynhan4530/SPEAR/issues/93) — closed; Wave 2A in `0.38.0.0`, Wave 2B in `0.39.0.0`):**
   - **Wave 2A (`PR #99` — merged in `0.38.0.0`, live QA verified `12/16 PASS`, `1 Partial Live`, `3 Offline-Verified`):** Fixed `CheckIfAlreadyHandled` double-count, taskforce ownership filter, residual salvo math (honoring explicit WRA overrides and primary-`ASuW` restriction), `ReactionTime.CanDeconflictTargets` Tier-4 formation leak, `HandleEngageTasks` nested-leave OOB fallthrough on `[stable]`, TEWA layered SAM selection against `currentDist` + `ignoreAspect: false` burn-through, `AntiStructures` `Port → Bridge`, `TacticalDoctrineViewModel.Dispose()`, 8 exposed `*Telegraph` items (`0..5` clamp), multi-turret gun overwrite guard, and unit-aware localized alert propagation. See [SPEAR-AI-02A-DeconflictionAndTewa.md](../../../tests/manual/SPEAR-AI-02A-DeconflictionAndTewa.md).
   - **Wave 2B (`PR #101` — merged in `0.39.0.0`, live QA verified `9/9 PASS`):** Added native Tactical Doctrine **Air Defense / AWS** UI (runtime Noesis `DataTemplate` for `SpearDoctrineDropdownItem`, `usersettings.ini` `[Tactics] Spear*` & mission/save `TacticalDoctrine_Spear*` persistence, `ResetToDefaults`), AWS Doctrine Modes (`Auto-Special`, `Auto-Semi-Auto`, `Auto-SM`, `Manual`) with Tier 4–5 Act-phase discounts and configurable `Ctrl+Shift+A` (`[AI] SemiAutoAuthorizeKey`) persistent `(shipId, targetId)` TAO clearance, per-threat `SLS`/`SSL`/`SSS` wave cadence separate from `[stable]` WRA ceilings (`HasCompletedSalvoWave`), FEZ/MEZ airspace deconfliction (`Joint (Free)`, `MEZ / FEZ Split`, `Hold Outside MEZ`, clamped `5..150` nm, vampire exemption, `5°` + `1.5 nm` / `1.0 nm` friendly-fighter corridor guard), and 0.75 s cached zero-GC Area-AAW Coordinator (`AiAawcCoordinator.cs`) with `6 s` C2 handover, capacity-aware allocation, and self-defense leaker overrides. Also added `tools/SPEAR.QA/AiProbe.cs` (`get_ai_report`, `authorize_semi_auto`). See [SPEAR-AI-02B-AwsFezAawc.md](../../../tests/manual/SPEAR-AI-02B-AwsFezAawc.md). *(Only physical `Ctrl+Shift+A` keypress remains an optional human check.)*
3. **RWR-gated defensive notching & signature discipline ([#94](https://github.com/lynhan4530/SPEAR/issues/94) — planned):** Seeker-aware `AdvancedMissileEvasion` (coordinated with `SPEAR.EW`): dynamic drag-then-notch vs. Pulse-Doppler ARH/SARH, kinematic/chaff vs. CW/RC, dry/idle throttle + flares vs. IR/IIR, non-psychic exit; stealth aspect/bay discipline (`SPEAR.RCS`), IR/afterburner discipline (`SPEAR.IR`), and threat-WEZ-aware EW/anti-ARM cooperation (`SPEAR.EW`).
4. **Weather-aware strike, precision envelopes, buddy-lasing & support ([#95](https://github.com/lynhan4530/SPEAR/issues/95) — planned):** Cloud-deck/night-aware loadout filtering and below-overcast ingress/release (`SPEAR.Seeker` Phase 4); fix `LaserHoming` missile range (`AGM-123` etc.), LOAL LGB release, glide envelopes, and ventral-masking-safe `Aligning` Laser Guard; AI buddy-lasing; implement `AirStrikeStates/SEAD`, fighter escorts, standoff `JammerAttack`, offset AEW, and AI tanker/refueling.
5. **ASW tactics & future-pillar hooks ([#96](https://github.com/lynhan4530/SPEAR/issues/96) — planned):** Fix vanilla ASW state bugs (8× slow port turns, sub baffle-clear course wipe, helo/MPA sonobuoy deployment, omniscient torpedo evasion) coordinated with `SPEAR.Sonar`; reserve clean seams for `SPEAR.BMD` shoot-look-shoot and `SPEAR.AirOps`.

## Realism & Compatibility Policy

- Never implement omniscient or instant arcade dodging; AI reacts only to information its sensors/RWR/datalinks actually possess, after crew reaction delay.
- Never silently override manual player course, speed, EMCON, or Weapons Hold orders.
- Do not add cross-mod compatibility with *ExtendedGuidance*.
