# Dynamic Campaign Mod (DCM) Compatibility & Integration Plan

> **Status:** `SPEAR.EW` jammer guard live on `main` (`PR #19`); cross-pillar shared bridge & campaign integration planned  
> **Supported DCM Engines:** **Dynamic Campaign Mod** (`DynamicCampaignMod`, Workshop `3813157776`), **Pacific 2027** (`DynamicCampaignModFork`, Workshop `3820272150`), and **Ninesix's BDC Tweaks** (`NinesixEngine`, Workshop `3817762106`)  
> **Related:** [All SPEAR documentation](../../README.md) · [EW audit #56](../EW/EW_AUDIT.md) · [EW DCM notes](../EW/README.md#dynamic-campaign-mod-compatibility) · [Shared crew skill contract](CREW_SKILL.md)

---

## 1. Architecture Boundary

SPEAR maintains **zero hard compile-time dependencies** on any Dynamic Campaign Mod engine:

- **Inside `SPEAR.Game.dll` (Core SPEAR):** Keep only lightweight, zero-GC runtime coexistence guards and optional read-only battle-context hooks (shared `DcmBridge`, yielding macro orders to DCM-owned units, and ingesting battle-start intel/veterancy if present). Standalone SPEAR users pay zero runtime or maintenance overhead.
- **Outside `SPEAR.Game.dll` (Optional Companion Mod, e.g., `SPEAR.DCM`):** Put deep campaign-map hooks that patch DCM internals (`AutoResolve`, `BaseStrikes`, `SatelliteWatch`, `OTH-SW` propagation, `DCM Buildings` installations, and save-file subsystem persistence) into an independent optional companion mod so DCM updates never break standalone SPEAR. *(**OTH-B skywave** is deferred to **Woodpecker**; see Phase B below.)*

---

## 2. Shared DCM Engine Contract (Verified)

All three DCM campaign engines expose the same static `BattleSession` contract in their respective root namespaces:

| Engine | Assembly | `BattleSession` Type | Verified Members |
| --- | --- | --- | --- |
| Dynamic Campaign Mod | `DynamicCampaignMod.dll` | `DynamicCampaignMod.Game.Battle.BattleSession` | `public static bool Active`, `internal static bool OwnsJammer(ObjectBase)`, `static readonly HashSet<ObjectBase> JamOwned`, `static readonly HashSet<ObjectBase> JamOn`, `static readonly Dictionary<ObjectBase, AlliedJam> AlliedJams` |
| Pacific 2027 | `DynamicCampaignMod.Fork.dll` | `DynamicCampaignModFork.Game.Battle.BattleSession` | Identical |
| Ninesix's BDC Tweaks | `NinesixEngine.dll` | `NinesixEngine.Game.Battle.BattleSession` | Identical |

**Zero-GC binding invariant:** Never call `AppDomain.CurrentDomain.GetAssemblies()` or `MethodInfo.Invoke()` inside per-tick loops. Bind once at init and re-scan only when `AppDomain.CurrentDomain.AssemblyLoad` flips a dirty flag, compiling `Func<bool>` / `Func<ObjectBase, bool>` delegates and caching static readonly collection references (`JamOn`, `AlliedJams`). Fail closed per engine if a future DCM update renames a member.

---

## 3. Implemented Coexistence: `SPEAR.EW` (`DcmEwBridge`)

Implemented in [DcmEwBridge.cs](../../../src/SPEAR.EW/Compat/DcmEwBridge.cs) and [EwCoordinationRules.cs](../../../src/SPEAR.EW/State/EwCoordinationRules.cs) (`[EW.Compatibility] YieldJammerControlToDcm = true`), verified offline with `0 B` steady-state GC (`DcmCompat.*` in [EwAudit.cs](../../../tests/SPEAR.EW.Tests/EwAudit.cs)):

| Seam | DCM Behavior | SPEAR Guard |
| --- | --- | --- |
| `AI.UpdateJammerPositioning` | `JammerPatch.Positioning` Prefix returns `false` when `OwnsJammer(unit)`. | `RacetrackOrbitPatch.AiUpdateJammerPositioningPrefix` yields immediately (returns `false`) before mutating waypoints, racetracks, or `IsOn`/`Jams` — independent of Harmony patch order. |
| `EwRacetrackOrbit` & `"Jammer"` waypoints | `BattleSession.ApplyEw` issues `"Jammer"` station waypoints and holds strikes via `JamHold`. | `EwRacetrackManager.ShouldEnterRacetrack` returns `false`, `IsUnitInRacetrack` exits cleanly if DCM takes ownership mid-flight, and `ObjectBaseSetWaypointTaskPrefix` cancels any active SPEAR racetrack before DCM's `"Jammer"` waypoint is queued. |
| `AI.UpdateAutoJamming` / ON-OFF control | `JammerPatch.AutoJamming` disables vanilla auto-jam; `AlliedJams` / `JamHeldClear` holds allied jammers off when player units enter the jammer cone. | `HojAndDefensiveEmconPatch.AllowAiJamming` yields on DCM-managed units; `EwShotCallerManager` skips Weapons-Free auto-engage and wingman start/stop mutations on `Owned \| ActiveJam \| AlliedConed` units. |
| Off-axis secondary pod splits | `AlliedJams` polices the jammer cone for friendly-fire clearance on allied jammers. | `EwMultiPodAndSurgeManager` suppresses off-axis secondary pod splits (and releases split pods back onto DCM's cleared primary aimpoint) whenever `AlliedConed` is set. |

**Retained on DCM-managed jammers:** SPEAR directional mainlobe/sidelobe physics, finite band power, conformal `ArrayGroup` sectors, continuous burn-through, RGPO/VGPO/Cross-Eye deception, HOJ, chaff synergy, Focus Band, thermal-safe Surge, C2 Attack, and passive ESM/ELINT remain active. Live bridge status and yield counters appear in `Ctrl+Shift+F12` (`Compat: ... | DCM=...`).

---

## 4. Audited & Upcoming Cross-Pillar Harmony Seams

Audited against `DynamicCampaignMod.Game.Patches.*` as of SPEAR Stage 2 (`Radar` Phases 1–4, `Seeker` Phases 1–4) and `SPEAR.CIC`:

| DCM Patch | Target Method(s) | Affected SPEAR Pillar(s) | Risk & Action |
| --- | --- | --- | --- |
| `JammerPatch` | `AI.UpdateJammerPositioning`, `AI.UpdateAutoJamming`, `WaitForSupportStrike.*` | `SPEAR.EW` | **Resolved (`PR #19`)** via `DcmEwBridge`. |
| `CapEngagePatch` | `AI.ProcessContacts` (Postfix), `AI.GetPossibleTargetsList` (Postfix) | `SPEAR.CIC` (`CicThreatPerceptionPatch`), `SPEAR.EW` (`C2AttackPatch`) | **Low / Audit Needed:** Both DCM hooks are non-short-circuiting Postfixes (`FilterCapTargets`, `FilterCapPossible`) that prune targets inside known SAM rings. Verify `FilterCapTargets` composes cleanly with `SPEAR.CIC` orient-slot state when `CapEngagePatch` runs after `CicThreatPerceptionPatch`. |
| `SunlightGuardPatch` | `DynamicSky.getSunlightIntensity` | `SPEAR.Seeker` (TV/EO & Laser), `SPEAR.IR` | **Low / Audit Needed:** Guards null `_sunLight` during campaign/battle scene transitions. Verify `SPEAR.Core.EnvironmentSnapshot` clamps cleanly on DCM battle entry frame 0. |
| `AlliedCiwsKillPatch` / `AlliedGunKillPatch` | `WeaponSystemCIWS.InterceptAirTarget`, `Projectile.ProcessCollision` | `SPEAR.Guns` *(Stage 3)* | **Design Constraint:** Preserve native return/callback paths (or avoid suppressing kill attribution) so DCM battle debriefs still credit allied CIWS and naval gun kills. |
| `SalvoHoldPatch`, `DeckLaunchPatch`, `EvasionHelmPatch`, `ShipEvasionPatch`, `SubmarineEvasionPatch`, `SubHelmPatch`, `ConvoyBafflesPatch` | `AI.ShipAntiShipMissileAutoEngagementBlocked`, `AI.CheckAEWLaunch`, `AI.CheckMPALaunch`, `ObjectBase.FlightDeckLaunchCAP/Interceptor`, helm/evasion hooks | `SPEAR.AI`, `SPEAR.AirOps`, `SPEAR.Sonar` *(Future)* | **Design Constraint:** Promote `DcmEwBridge` into a shared `SPEAR.Game.DcmBridge` so future AI/AirOps/Sonar pillars yield macro helm, launch, and salvo holds to DCM-owned units cleanly. |

---

## 5. Planned Integration Roadmap

### Phase A — Core SPEAR Shared Interop (`SPEAR.Game.dll`)
1. **Promote `DcmEwBridge` → `SPEAR.Game.DcmBridge`:** Single zero-GC binder for `DynamicCampaignMod`, `Pacific 2027`, and `NinesixEngine` shared across `EW`, `Radar`, `CIC`, and Stage 3+ pillars.
2. **Verify `CapEngagePatch` & `SunlightGuardPatch`:** Run a targeted compatibility check against `SPEAR.CIC` (`ProcessContacts`) and `SPEAR.Seeker` Optical (`EnvironmentSnapshot`) on DCM battle entry.
3. **DCM Crew Veterancy → `SPEAR.Core` `CrewAdapter`:** Read DCM’s battle-veterancy / Naval Academy crew levels and commander traits into SPEAR’s unified crew skill tier so veteran ships gain authentic `SPEAR.EW` and `SPEAR.CIC` OODA cadence.
4. **Honest Starting Intel → `SPEAR.Radar` ECS Track Uncertainty:** Map DCM’s battle-triggering detection source (`Satellite`, `OTH`, `ESM`, `MPA`) to realistic initial `SPEAR.Radar` track ambiguity ellipses (`TrackBearing`, `TrackRangeInMeters`, 2D altitude omission) at battle start instead of pristine contacts.

### Phase B — Optional Campaign Companion (`SPEAR.DCM` Separate Mod)
1. **Two-Way Subsystem & EOB Persistence (`MissionWriter` ↔ `BattleExitPatch`):**
   - Carry damaged air-search radars, CEC availability, FCRs, and EW pods across consecutive battles so damaged ships fight in SPEAR’s progressive **degraded CEC / Receive-Only** and degraded `SPEAR.CIC` datalink states until repaired in port.
   - Persist emitters classified in SPEAR’s tactical **ELINT Journal** back into DCM’s `IntelBoard` as a theater Electronic Order of Battle.
2. **SPEAR Physics in Off-Screen `AutoResolve` & `BaseStrikes`:** Inject lightweight `SPEAR.Core` modifiers for stealth/external-stores RCS, standoff EW / Compass Call C2 suppression, CEC AAW envelopes, and heavy sea-state clutter so off-screen AI engagements match live tactical SPEAR outcomes.
3. **Theater Sensor & EW Upgrades:**
   - ~~**OTH-B skywave** (`500–700 nmi` blind skip zone, `60°–120°` sector arcs, coarse `10–30 nmi` ambiguity, day/night & auroral degradation)~~ — **Deferred to Woodpecker** (by Wicaeed; planned MIT-licensed DCM / Pacific 2027 mod providing paired TX/RX sites, skip zone, position errors, solar/geomagnetic/storm ionosphere effects, and rough marked-area battle reports). Do not duplicate inside `SPEAR.Game.dll` or `SPEAR.DCM`; verify coexistence once released.
   - Upgrade coastal **OTH-SW** (`0–250 nmi`, saltwater-only, zero skip zone).
   - Add hull-RCS / sea-state gating to `SatelliteWatch` radar passes (`RORSAT`), deceptive EMCON / fake fleet emission modes, and theater HF/DF + comms jamming isolation.
