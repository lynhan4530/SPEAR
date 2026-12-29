# BMD (Exoatmospheric Ballistic Missile Defense)

[All SPEAR documentation](../../README.md)

[Architecture & pillar map](../Shared/SPEAR_VISION_AND_ARCHITECTURE.md#3-suite-architecture-spear-core--13-modular-pillars) · [CEC](../CEC/README.md) · [Radar](../Radar/README.md) · [IR](../IR/README.md) · [Seeker](../Seeker/README.md) · [CIC](../CIC/README.md) · [AI](../AI/README.md) · [AI future-pillar contracts](../AI/FUTURE_PILLAR_CONTRACTS.md#2-spearbmd-contract-exoatmospheric-ballistic-missile-defense) · [Damage](../Damage/README.md) · [AirOps](../AirOps/README.md)

## Why a Dedicated `SPEAR.BMD` Pillar Is Needed

Standard AAW **AEGIS** capabilities fit inside existing pillars and do **not** require a new pillar:
- Own-ship mid-course datalink → terminal CW handoff and **per-dish `SPG-62` time-sharing** belong in **`SPEAR.CEC`**.
- **`SPY-1`/`SPY-6` adaptive beam/energy scheduling** belongs in **`SPEAR.Radar`**.
- **AWS Doctrine Statements** (*Auto-Special*, *Auto-Semi-Auto*), salvo sizing, and multi-ship overkill deconfliction belong in **`SPEAR.AI`** (gated by **`SPEAR.CIC`**).

Pure-realism **exoatmospheric BMD** (`SM-3` / `RIM-161B/C/D`, ballistic missiles, reentry vehicles, and space-based launch warning) introduces physics that sit outside every existing pillar:
- Multi-stage rocket boost, fairing/stage separation, and spent-booster debris.
- Exoatmospheric atmosphere/vacuum model above ~30–41 km (replacing vanilla `Atmosphere.cs`'s un-clamped linear extrapolation above 25 km and `DensityRatioUnity` zeroing around ~41 km).
- Curved-Earth Keplerian/ballistic trajectories and long-range intercept geometry (500–1,500+ nmi).
- Finite-Δv **Divert & Attitude Control System (DACS)** thruster kinematics in vacuum instead of aerodynamic `MaxTurnG` / `VelocityBleed`.
- **Direct hit-to-kill** kinetic collision resolution (no explosive warhead, no proximity fuze, no `Utils.CalculateInterceptionChance` dice).
- Exoatmospheric **decoy/countermeasure clouds** (balloons, Mylar replicas, separation debris) and atmospheric **reentry aerodynamics/plasma**.
- External **space/forward-based sensor segment** (`SBIRS`/`DSP` launch-warning satellites, `AN/TPY-2` cueing, and theater ocean-surveillance satellites like `RORSAT`/`EORSAT`/`NOSS`) that are not shipboard or airborne units.

Keeping these inside `SPEAR.BMD` prevents polluting `SPEAR.Seeker` (homing seekers), `SPEAR.Radar` (search/FCR RF physics), `SPEAR.IR` (thermal signatures/IRST), or `SPEAR.CEC` (datalinks/illuminator scheduling) with orbital and ballistic vehicle physics.

## Verified Baseline Audit (2026-12-23)

### Workshop `SM-3` Definitions (`Euromod - Main Pack`, Workshop ID `3629144864`)
Checked directly against `ammunition/usn_rim-161b.ini` (`RIM-161B`, Blk IA) and `ammunition/usn_rim-161d.ini` (`RIM-161D`, Blk IIA):
- **Warhead & fuze mismatch:** Both set `WarheadType=1` (Armor Piercing) with `FuzeProximityDistance=23.0` yd. Real SM-3 is pure **hit-to-kill** kinetic impact with no warhead and no proximity fuze.
- **Generic atmospheric IR seeker:** Both set `GuidanceType=1` (`IRHoming`), `SeekerPassiveRange=10` nmi, `SeekerFOV=30°`, `AntiCountermeasuresBonus=1.0`, `AntiJammerBonus=1.0` — no cryogenic LWIR/MWIR imaging kill-vehicle model, Earth-limb clutter, or decoy discrimination.
- **Aerodynamic flight parameters:** `MaxTurnRate=20–35 deg/s`, `MaxTurnG=25–60`, `VelocityBleed=0.6`, and `MaxLoftAlt=300000.0` ft (~91 km) alongside `MinAttackAltitude=220000` ft (~67 km) and `MaxAttackAltitude=1640000–3000000` ft (~500–914 km).
- **Mid-course guidance & CEC table quirks:** Both INIs use `MidCourseCorrection=1` (`RadioCommand`). `data/cec_tables/06_Missiles.csv` lists `usn_rim-161b` as `RadioCommand` and `usn_rim-161c`/`d` as `Datalink`, and inherits `SPG-62` and `eu_SPS-67(V3)` among associated radars from ship loadouts. Real SM-3 uses **S-band in-flight target updates (IFTU) / command uplink** from `SPY-1`/`SPY-6` only — never `SPG-62` X-band CW illumination.

### Vanilla *Sea Power* Engine Limits
- `.game-ref/Seapower-Scripts/Seapower/Atmosphere.cs`: 3-layer model extrapolates `Temperature(height)` linearly above 25 km without clamping; `DensityRatioUnity(altitude)` clamps to `0f` above ~613 unity units (~41 km).
- `.game-ref/Seapower-Scripts/Seapower/Missile.cs`: flat-stepped atmospheric guidance, `Utils.CalculateInterceptGeoPosition`, dice-roll `Utils.CalculateInterceptionChance`, and `_ap._fuzeProximityDistance` proximity checks.
- `src/SPEAR.IR/Thermal/TargetThermalEngine.cs`: aircraft thrust/density scaling clamps altitude at `Mathf.Min(altM, 30000f)` (`30 km`) with no ballistic boost/midcourse/reentry thermal phases.

## Planned Scope & Cross-Pillar Boundaries

| Pillar | Responsibility for Full AEGIS + Exoatmospheric BMD Realism |
| --- | --- |
| **`SPEAR.BMD`** *(new, Pillar #11)* | Exoatmospheric atmosphere/vacuum layer, curved-Earth ballistic/Keplerian kinematics, multistage separation & debris, finite-Δv DACS thruster budget, direct hit-to-kill collision resolution, RV/decoy-cloud physics, reentry aerodynamics/plasma, and space/ground early-warning sensor segment (`SBIRS`/`DSP`/`AN/TPY-2`). |
| **`SPEAR.CEC`** | Native own-ship `SPY-1`/`SPY-6 → SPG-62` terminal-only handoff & **per-dish time-sharing** (independent of legacy `EgBridge`); **SM-3 S-band-only IFTU uplink** (exclude `SPG-62` CW and surface-only radars like `SPS-67`); off-board BMD Launch-on-Remote / Engage-on-Remote handoffs from `SPEAR.BMD` space/ground tracks. |
| **`SPEAR.Radar`** | Dynamic phased-array **beam/energy scheduling** (horizon/volume/cued dwell allocation, burn-through dwells, and BMD-vs-AAW saturation trade-off where ballistic search degrades low-altitude AAW track rate); reentry plasma wake RCS and RV micro-Doppler discrimination hooks. |
| **`SPEAR.IR`** | 3-stage **ballistic target thermal lifecycle** (boost rocket plume → cold post-boost/midcourse RV → reentry plasma heating), separate from aircraft engine/afterburner profiles. |
| **`SPEAR.Seeker`** | Cryogenic **MWIR/LWIR imaging kill-vehicle seeker** against cold space and Earth-limb background, exoatmospheric decoy/debris discrimination, and hit-to-kill guidance handoff to `SPEAR.BMD` DACS/collision solver. |
| **`SPEAR.CIC`** | Threat queuing/reaction tempo for multi-domain AAW + BMD saturation, datalink-tier latency, and OODA board integration. |
| **`SPEAR.AI`** | **AWS Doctrine Statements** (*Auto-Special*, *Auto-Semi-Auto*), salvo sizing, multi-ship overkill deconfliction, and BMD **shoot-look-shoot** across multi-minute flight times. |

## Realism & Compatibility Policy

- Enforce strict real-world physics and historical doctrine: no explosive/proximity-fuze SM-3 intercepts, no `SPG-62` CW illumination of SM-3, no omniscient BMD launch cues without a valid radar/satellite track, and no arcade infinite-Δv vacuum turning.
- Zero `.ini` modifications to Vanilla or Workshop packs: detect and override Workshop SM-3 / ballistic munitions cleanly at runtime (with optional profile overrides only if needed).
- Do not add cross-mod compatibility with *ExtendedGuidance*.
