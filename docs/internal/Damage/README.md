# Damage (Survivability, Underwater Shock & Damage Control)

[All SPEAR documentation](../../README.md)

[Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#3-suite-architecture-spear-core--13-modular-pillars) · [CIC](../CIC/README.md) · [CEC](../CEC/README.md) · [Radar](../Radar/README.md) · [IR](../IR/README.md) · [AirOps](../AirOps/README.md)

## Why a Dedicated `SPEAR.Damage` Pillar Is Needed

Modern naval combat is decided as much by hull shock, utility-bus cascades, aviation/missile fuel fires, under-keel torpedo breaks, and damage-control workload as by hit probability. None of the sensor, seeker, weapon, or AI pillars owns post-impact ship/submarine structural mechanics, utility power/cooling dependencies, or crew damage-control tradeoffs.

## Verified Vanilla Baseline Audit (2026-12-24)

Checked directly against `.game-ref/Seapower-Scripts/Seapower/Blastzone.cs` and `Compartments.cs`:

- **What vanilla already simulates:** Armor penetration (`CalculatePenetrationDamage`, `_isCoveredByMainArmor`), warhead dud rolls (`_warheadReliability`), residual missile fuel (`_remainingFuelPercent = weapon._remainingRangePercent`), secondary explosions (`_isSecondaryExplosion`), port/starboard flooding compartments (`_portCompartments` / `_starboardCompartments`) with list/pitch/capsizing, system-compartment fires (`FireSeverity`, `_fireGrowRate`), propulsion/power damage scaling, and damage-control team disable timers (`_damageControlTeamsDisabledTimers`).
- **Confirmed realism gaps:**
  1. **No under-keel bubble-jet / whipping shock (heavyweight torpedoes):** Torpedoes resolve as localized underwater blasts against side compartments (`Blastzone.cs` + crush-depth scaling for subs). Real magnetic/influence-fuzed torpedoes (Mk 48, Type 65, Spearfish, DM2A4) detonate *under* the keel, generating a gas-bubble pulse that whips and snaps a frigate/destroyer girder in half in one hit.
  2. **No hull-wide shock & utility-bus cascade:** Systems are damaged only inside the local blast/penetration cone. Real hits and near-misses transmit hull shock that trips breakers, knocks unhardened radars/gyros offline, and ruptures **chilled water / electrical distribution** (taking down phased-array radars like SPY-1, VLS electronics, and CIC consoles across the ship until restored).
  3. **Dud hits skip kinetic impact & fuel fires:** When `_warheadReliability` rolls a dud (`Blastzone.cs:149`), vanilla aborts the detonation — ignoring the raw kinetic energy (`½mv²`) of Mach 2.5–4+ multi-ton AShMs and residual rocket/jet fuel fires (*HMS Sheffield* burned out from an unexploded Exocet).
  4. **List, smoke, and fire lack tactical combat-system coupling:** Flooding list tilts the ship visually and can capsize it, but does not lock out VLS/arm launchers, degrade radar elevation/stabilization arcs, or close flight decks (`SPEAR.AirOps`). Heavy topside fires and smoke do not blind own-ship optical/IR/TV directors (`SPEAR.IR` / `SPEAR.Seeker`).
  5. **No crew-vs-DC trade-off or counterflooding decisions:** Damage control does not compete with CIC/weapon crew readiness (`SPEAR.CIC` / `CrewSnapshot`), and ships cannot trade reserve buoyancy via counterflooding to level list and restore launchers or flight decks.
  6. **Submarine pressure-hull & depth-rating degradation:** Hull integrity loss does not dynamically reduce a submarine's safe/crush depth or produce realistic jammed diving planes, loud hull leaks/cavitation, or emergency-blow failures.

## Planned Scope & Cross-Pillar Boundaries

| Coupling | Responsibility |
| --- | --- |
| **`SPEAR.Damage`** *(Pillar #12)* | Under-keel bubble-jet/whipping structural solver, hull-wide shock propagation & chilled-water/power-bus outages, kinetic + residual-fuel impact physics for high-speed duds, list/trim operational lockouts, progressive fire/smoke/magazine cookoff risk, counterflooding buoyancy trade-offs, and submarine dynamic crush-depth degradation. |
| **`SPEAR.CIC`** | Links heavy DC workload and casualties into `CrewSnapshot` reaction delay / orient capacity without replacing vanilla DC UI. |
| **`SPEAR.CEC` / `SPEAR.Radar` / `SPEAR.EW`** | Consumes utility-bus / shock outages and list-induced stabilization/elevation penalties cleanly instead of maintaining separate per-pillar damage hacks. |
| **`SPEAR.IR`** | Combines realistic shipboard fire/smoke plumes with both enemy IR detection and own-ship optical/IR director obscuration. |
| **`SPEAR.AirOps`** | Enforces list, deck-fire, and catapult/arresting-gear damage lockouts on flight operations. |
| **`SPEAR.Sonar`** | Feeds torpedo proximity/under-keel detonation geometry and damaged-submarine acoustic leak/cavitation noise. |

## Realism & Compatibility Policy

- Ground structural shock, chilled-water dependencies, and torpedo whipping in verified naval damage-control doctrine and historical cases (*Sheffield*, *Stark*, *Samuel B. Roberts*, *Cole*, SINKEX data).
- Zero `.ini` modifications to Vanilla or Workshop ship definitions; derive structural resilience, magazine/hangar risk, and utility topology cleanly at runtime.
- Do not add cross-mod compatibility with *ExtendedGuidance*.
