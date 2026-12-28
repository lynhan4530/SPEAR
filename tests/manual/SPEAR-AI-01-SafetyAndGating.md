# Manual QA Sheet: `SPEAR.AI` Phase 1 — Safety, EMCON, ECM & Honest Gating (#92)

**Build target:** Sea Power `[stable]` (`0.9.3-261216b+`), `SPEAR.Game.dll` (`[AI] Enabled = true`).

## Pre-Check
- Verify `BepInEx\LogOutput.log` contains `[SPEAR] [AI] Built-in active` with **zero** `[AI] ... anchor not found` warnings and **zero** Harmony patch errors.

## Test Cases

| # | Scenario | Action | Expected Result |
| --- | --- | --- | --- |
| 1 | **Player course/rudder preempts evasion** | Fly a player fighter under missile threat until `Missile Evasion` activates, then issue a manual course/rudder order (`OrderSetCourse` or rudder key). | Fighter exits `AdvancedMissileEvasion` immediately and follows manual course. |
| 2 | **Manual map waypoint preempts evasion** | Repeat #1, but click a new map waypoint instead of rudder keys. | Evasion cancels immediately, the active missile is added to `_ignoredMissiles`, and the fighter flies toward the new waypoint. |
| 3 | **Player speed lock preserved (knots & Mach)** | Set a player fighter speed explicitly (`_speedSetByPlayer = true`, test once in knots and once in Mach). Enter `CAP`, `EngageAirContact`, and missile evasion (and exit evasion). | Locked speed is never overwritten. If unlocked on entry in Mach and untouched during evasion, exit restores Mach mode. If edited manually mid-evasion, exit keeps the mid-evasion speed. |
| 4 | **EMCON aircraft stay dark** | Put a player or AI fighter in `EMCON` (`Emcon.Value == true`), then transition into `CAP` / `CombatAirPatrol` / `EngageAirContact`. | Air-search radars stay OFF and `Emcon.Value` stays `true`. |
| 5 | **Air-search scan pulse timer & rotation** | Observe an AI surface formation executing `CheckForRadarScan(Air)` after mission time > 3 s. | Selected ship turns air-search radar ON, turns it OFF ~3 s later (not 1 frame later), and rotates across eligible ships on subsequent scans. |
| 6 | **ECM `stopJammmingTarget` & own plotting table** | Start offensive ECM jamming against a hostile ship, then click Stop Jam. Repeat with an unplotted hostile. | Stop Jam immediately clears `_associatedTarget` and removes the jammer from the target's `_ECMSystemsTryingToJamMe`. Jamming reads own taskforce plotting table only. |
| 7 | **Honest defensive jam & geo-jamming** | Send an ARH/SARH missile from an unplotted launcher against an AI EW/fighter aircraft (not in forced EMCON). | Defensive jam waits for RWR/MAWS warning + `SoftKillReadyAfter`, then geo-jams along the RWR bearing (`_geoPositionTargeted = true`) without assigning an unplotted `_associatedTarget`. Stops once the live RF threat expires. |
| 8 | **Honest evasion & `ThreateningMissile`** | Fire a missile at a sensorless/blind unit vs an RWR-equipped fighter in `Realistic` OODA. | Sensorless unit does not evade or dump CM before plotting/daylight visual detection. RWR fighter evades on RWR warning; brief dropouts coast up to `4.0 s` without instant omniscient drop on `_targetLost`/`ConnectionLostForever`. |
| 9 | **OODA & `Weapons Hold` CM discipline** | Set `Weapons Hold` on a ship/aircraft under inbound missile attack; repeat at `Weapons Tight`/`Free` with `OODA = Realistic`. | Zero auto-chaff/flare on `Weapons Hold`; under `Tight`/`Free`, chaff/flare waits for `ReactionTime.SoftKillReadyAfter`, matches `[stable]` `DecoyBand` (`Chaff` vs `Flare`), and obeys `07_Countermeasures.csv` catalog suitability (`chaff_dircm` never fires, `Nulka` skips IR, dual pods fire for RF/IR). |
| 10 | **AAW SLS & CAP intercept corridor** | Fire an AShM past an escort toward a carrier vs perpendicular across the fleet edge. | Only vessels inside the forward missile axis (`20°` cone, `2 nmi` lateral CPA) match `CanWaitForPlayerAawSalvoResolution` and `GetAamMissileInterceptPriority`; passing/unrelated missiles return `false` / `100`. |

## Regression Checks
- Confirm `[stable]` IR defence (`_irDefence`, endgame flare at `<= 6 s`), `EnergyLimitedTurns`, `Preflare()`, and `LayCorridor()` still behave normally.
- Confirm standoff EW aircraft with search radars off (not forced EMCON) still perform offensive jamming normally.
- Confirm toggling `[AI] Enabled = false` cleanly disables `SPEAR.AI` and restores `SPEAR.EW`'s fallback `WarningOverhaulPatch` evasion handler.
