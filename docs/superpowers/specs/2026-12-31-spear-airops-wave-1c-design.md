# SPEAR.AirOps Phase 1 — Wave 1C Design Specification (Dynamic Multi-Role Air Wing Allocator, Cyclical Wave Adaptation & LHA/LHD Doctrine)

**Issue:** [#134](https://github.com/lynhan4530/SPEAR/issues/134) · Parent tracker: [#118](https://github.com/lynhan4530/SPEAR/issues/118) (under [#39](https://github.com/lynhan4530/SPEAR/issues/39))
**Parent Specs:** [2026-12-29-spear-airops-phase1-design.md](2026-12-29-spear-airops-phase1-design.md) (Wave 1A, `PR #122`, `0.46.0.0`) · [2026-12-31-spear-airops-wave-1b-design.md](2026-12-31-spear-airops-wave-1b-design.md) (Wave 1B, `0.48.0.0`)
**Target Game Branch:** Sea Power `[stable]` (`0.9.3-261216b+`, `.game-ref/stable/Seapower-Scripts/`)
**Status:** Approved by user — moving to implementation plan

---

## 1. Intent & The Why

Waves 1A and 1B made single-base launch reach, strike selection, Alert-5 reserves, multi-carrier TOT, spotted deck barriers, real marshaling fuel, and multi-axis EW work reliably on conventional carriers and land airbases. However, multi-role air wings (`F/A-18E/F`, `EA-18G`, `Su-30SM`, `Rafale`, `J-16`, `F-35B`, Workshop units), multi-wave attrition/rearm cycles, and amphibious decks (`LHA`/`LHD`/STOVL) still hit real structural bottlenecks:

- **Hardcoded loadout-name pools break universal & Workshop units:** Vanilla `AssigningAircraft.FormLoadoutsList()` (`AssigningAircraft.cs:204-280`) only recognizes literal names (`"SEAD"`, `"EW"`, `"AntiShip"`, `"Strike"`), and `CsgPackageAndTotPatch.CountAvailableLoadoutAcrossBases()` queries `"EW"` / `"SEAD"` by string. Loadouts named `"SEADAdvanced"`, `"SEADLongRange"`, `"EW_SEAD"`, or custom Workshop names fail to match.
- **No opportunity-cost or shared-magazine dry-run:** `AirOpsAtoCoordinator` does not simulate airframe, squadron (`sq.Numbers >= launchCount`), `LaunchPoint`/`VTOL_AllowedLoadouts`/`DeckParking`, or shared shipboard magazines (`_currentAmmo` + `_accountableAmmunition` in `FlightDeck.cs:1664-1700`) across all roles in a single planning pass. Support launches can starve the main strike, swing-role jets can burn the deck's last `AIM-120`s needed for Alert-5, and `AewAndTankerSupportPatch` can grab a buddy-tanker `F/A-18F` without checking strike opportunity cost.
- **Wave 2+ dribble feeds & dishonest lost-track BDA:** Per-airbase `_airstrikeAllowedTime` timers allow one carrier to dribble out a weak Wave 2 while another is turning aircraft around. Conversely, dropping a hostile SAM escort off live tracks without distinguishing **confirmed sunk** from **`IsDormant` / lost contact** risks sending bombers straight into a silent Aegis cruiser.
- **LHA / LHD / amphibious & rotary-wing gaps:** `AirOpsAtoCoordinator` hard-skips all helicopters and treats `UnitRoles.Landing` ships purely as generic escorts on defense/target priority while letting embarked Harriers behave like fleet CVN strike wings instead of MEU amphibious doctrine.

---

## 2. Goals, Non-Goals & Anti-Goals

### Goals
- **Zero permanent airframe-to-role assignments:** Re-score live deck availability fresh on every planning pass purely from capability flags (`HasAAM`, `HasMLRAAM`, `CanTank`, `_hasJammer`, `_hasARM`, `_hasAShM`, `HasAGM`, `_hasBombs`, `_hasCluster`, `_hasRockets`, `_hasSRAGM`), weapon target-type compatibility, weather/night optical feasibility, and real reach.
- **Direct capability-driven pre-assignment (Option A):** Bypass vanilla `AssigningAircraft`'s hardcoded loadout-name pool for dynamic ATO strikes (preserving `Trigger.CreateAirStrike` scripted raids untouched) while keeping `_airstrikeChosenLoadout` and `_airstrikeVehicleTypesToLaunch` populated for native save/load compatibility.
- **Atomic scratch-state dry-run:** Reserve shared defense floor (`CAP + Alert-5`) first, then dry-run **airframes, squadrons, `LaunchPoint`/`VTOL_AllowedLoadouts`/`DeckParking`, and shared `_currentAmmo` / `_accountableAmmunition` magazines** before committing any launch.
- **Opportunity-cost scoring ("specialist theft" guard), dual-hatted `EW + SEAD`, swing-role BVR self-escort, and buddy-tanker gating.**
- **Cyclical turnaround lookahead (`CoolDownTask` + `RecoveryTask`)** with monotonic deadline, post-cooldown ammo verification, taskforce/cluster-scoped hold state, and emergency override.
- **Honest BDA & DEAD-only waves:** Confirmed-sunk downgrade vs. 20-minute stale-track threat memory for lost/dormant tracks; DEAD-only suppression waves when standoff AShMs are exhausted against intact area-SAM screens.
- **Amphibious `LHA`/`LHD` & attack-helo doctrine:** Restrain `UnitRoles.Landing` decks without long-range standoff AShMs/ARMs to CAP, land/infra ground-pound, and close self-defense against undefended/`PointDefense` hostile vessels; integrate armed attack helicopters (`AH-1W/Z`, etc.) as separate low-altitude wings strictly against undefended/`PointDefense` land/infra targets or closing ARG self-defense threats.
- **Consolidated `<= 50 nmi` CAP/Alert-5 umbrella** so a CVN covers fleet BVR CAP while freeing an accompanying LHA's Harriers.

### Non-Goals
- No Phase 2 flight-deck weather/WOD/crosswind/sea-state/Case I–III deck physics (`#119`) or player deck HUD.
- No Phase 3 bolters, bring-back weight, or aircrew sortie fatigue (`#120`).
- No takeover of player taskforces or alteration of mission-scripted `Trigger.CreateAirStrike` raids.
- No *ExtendedGuidance* compatibility or vanilla/Workshop `.ini` edits.

### Anti-Goals
- **Specialist theft or empty-magazine surprises:** Never commit a package that fails mid-launch due to shared `_accountableAmmunition`, `_ammoPoints`, squadron fragmentation (`1 + 1`), or `VTOL_AllowedLoadouts`/`DeckParking` rejection.
- **Suicidal BDA downgrades:** Never downgrade an area-SAM cluster immediately because an escort went `IsDormant` or left radar coverage.
- **Weather regression:** Never bypass Wave 4A's `WeatherStrikePatch` optical/night filter when skipping `FormLoadoutsList()`.
- **Mixed-speed / high-altitude helo bugs:** Never mix `130 kt` attack helicopters into `450 kt` fixed-wing `AirStrike` wings or command helicopters above their ceiling.
- **Infinite Wave 2 stall:** Never reset the turnaround lookahead deadline when another aircraft lands.
- **Omniscience or domain-naming violations:** Strictly `PlottingTable.LocalVehicles` + static catalog data; zero `Phase*`, `Stage*`, `Wave*`, `Epic*`, `Bucket*`, or `[P#]` in C# identifiers, config keys, log tags, or UI strings.

---

## 3. Approaches Considered

| Approach | Summary | Tradeoffs | Decision |
| --- | --- | --- | --- |
| **A. Full Capability-Driven Pre-Assignment (`Selected`)** | `AirOpsAtoCoordinator` scores every `(airbase, vtob, squadron, loadout)` strictly by capability flags + `LaunchPoint`/`DeckParking` + shared-ammo dry-run, calls `WeatherStrikePatch`'s optical filter directly, and hands explicit per-wing assignments to the launch layer (spawning sibling `AirStrike` wings for heterogeneous Wave 2 composites). Populates vanilla `_airstrikeChosenLoadout` / `_airstrikeVehicleTypesToLaunch` for save/load. | Slightly larger `AssigningAircraft` bypass surface for ATO strikes, **but** unlocks Workshop/custom loadout names cleanly, eliminates dry-run vs. launch mismatch on shared magazines & squadrons, handles dual-hatted `EA-18G` and attack helos cleanly, and avoids mixed-speed single `Vic` formations. | **Selected** |
| **B. Vanilla `AssigningAircraft` Name-Pool + Capability Wrapper** | Score capabilities in coordinator, then steer vanilla `AssigningAircraft` via `PreferredLoadoutName` and `_airstrikeLoadoutsPool`. | Smaller patch surface, **but** fails on non-vanilla Workshop loadout names, desyncs on shared `_accountableAmmunition` / squadron counts, and cannot cleanly compose heterogeneous Wave 2 wings or helo wings. | Rejected |
| **C. Hard-Assigned Airframe Roles at Mission Start** | Tag airframes as permanent CAP / Strike / SEAD / Tanker pools. | Simple bookkeeping, **but** directly violates #134's core principle: breaks Wave 2+ attrition adaptation and Lightning Carrier single-airframe wings (`F-35B`). | Rejected |

---

## 4. Verified Engine Facts & Seams (`.game-ref/stable/Seapower-Scripts/`)

1. **Shared magazine pools (`FlightDeck.cs:1664-1700, 2536-2615`):** `Loadout.Available.Value` is computed dynamically from shared `_currentAmmo / _ammoPoints` and `_accountableAmmunition[key] / item.Value`. `createLaunchTask` subtracts `_ammoPoints * launchCount` and `_accountableAmmunition[key] * launchCount`, then calls `UpdateLoadoutsAvailability()`. Dry-run must mirror this exact shared deduction per deck.
2. **Squadron launch atomicity (`FlightDeck.cs:2560-2615`):** Each `PendingLaunchTask` draws `ltp._launchCount` aircraft from **one** `Squadron` (`sq.Numbers >= launchCount`). Two squadrons with `1` aircraft each cannot form a 2-ship `PendingLaunchTask` (they require two 1-ship tasks).
3. **VTOL / LHA / DeckParking compatibility (`FlightDeck.cs:136, 2316-2348, 2566`):** `FlightDeck.LaunchesRolling(vtob, loadoutName)` and `LaunchesVertical(vtob, loadoutName)` enforce `LaunchPoint._allowedTypes` and `VTOL_AllowedLoadouts`. `DeckParking.AvailableCount(vtob, sq, loadoutName, missionPreparation)` gates parked decks.
4. **Turnaround states (`CoolDownTask.cs`, `RecoveryTask.cs`, `ReturnTask.cs`):**
   - `CoolDownTask`: exposes exact `RemainingCooldownSeconds` (`_duration / timingsMult`) and `iniRef` / `squadronRef`.
   - `RecoveryTask`: aircraft on approach/rollout/elevator (`_coolDownTime` on its `Loadout` / `VehicleParameters` begins once despawned).
   - `ReturnTask`: still airborne RTB/holding — **excluded** from `turningAroundSoon` per agreed doctrine.
- **Confirmed-sunk vs. lost-contact BDA (`PlottingTable.cs:450-476`, `ObjectBase.cs:1890-1903`, `Vehicle.cs:155, 205, 803-811`):**
   - `key.IsDestroyed` is the live ground-truth flag on `ObjectBase`, and `Vehicle.Step()` stays `true` while the ECS entity exists — meaning dormant/stale entries remain in `LocalVehicles` and can flip `key.IsDestroyed == true` even when no friendly sensor sees the ship sink.
   - Confirmed-kill recording must therefore require **`track.HasLiveTrack && !track.IsDormant.Value && key.IsDestroyed`** at observation time *(design call — strict FoW)*. Unmonitored OTH kills stay in 20-minute threat memory until re-scouted or decayed.
6. **Attack helicopter `AirStrike` compatibility (`LoadoutSummary.cs:267-317`, `AirStrikeStates/BombingRun.cs:196-200`, `MissileAttack.cs:193-197`, `Launch.cs:45`, `Transition.cs:103`):**
   - `LoadoutSummary.GetCombatRadiusNmi` already computes rotorcraft radius via `RotorcraftPerformance.CruiseDistance`.
   - `BombingRun` and `MissileAttack` already read `helicopter._hp._presetAltitudes[0]`.
   - **Must patch/handle:** `Launch.cs:45` & `Transition.cs:103` (command fixed-wing altitudes above helo ceiling), `AirOpsFuelAndReachHelper` (currently skips `Helicopter` and assumes `"aircraft"` INI folder instead of `"helicopters"`), and `CsgPackageAndTotPatch` marshal fuel checks (`Helicopter._hp` vs `Aircraft.Ap`).

---

## 5. Detailed Design

### 5.1 Shared Capability Snapshot & Target-Type Weapon Matching (`AirWingAllocatorMath` + `AirOpsDeckInventorySnapshot`)
Build a fresh, zero-GC per-pass inventory snapshot across all operational friendly bases in the taskforce (re-evaluated fresh each planning pass; zero persistent airframe-to-role locks):

- **Per-deck shared resources:**
  - `CurrentAmmoPoints` (`deck._currentAmmo`)
  - `AccountableAmmo` scratch dictionary (`deck._accountableAmmunition` copied into reusable scratch storage)
  - `FreeDeckParkCount` (if `deck.DeckParking != null`)
  - `IsAmphibiousDeck` (`airbase.HasRole(UnitRoles.Landing)` and no `Carrier`/`CVL`/`CVS` role)
  - Per-`(vtob, squadron)` live `Numbers` counters and `IsHelicopter` flag
- **Per-loadout capability profile (name-agnostic):**
  - Derived strictly from `Loadout._loadoutCapabilities` + cached `AmmunitionParameters` (never literal loadout names):
    - `CanCapOrAlert`: `HasAAM` (preferring `HasMLRAAM`/pure-AA first; night-filtered via `LoadoutSummary.HasNightCapableSensors` when dark). Allows multi-role/Workshop fighters even if the loadout carries secondary ordnance when no pure-AA loadout remains.
    - `CanEscort`: `HasAAM` with **BVR range `>= 25 nmi`** (`_hasMRAAM || _hasLRAAM` or max AAM range `>= 25 nmi`) or dedicated pure-fighter escort. Short-range IR self-defense missiles (`AA-8`, `AIM-9`) yield **0** escort credit.
    - `CanTank`: `AerialRefuelingCapability.ForAircraft(vtob._fileName, ld.Name).CanTank`. **Buddy-tanker loadouts carry zero strike credit.**
    - `CanJam`: `ld._loadoutCapabilities._hasJammer` (or explicit `UnitRoles.EW` pod loadout with operable offensive jammer).
    - `ArmCount` & `MaxArmRangeNm`: counted from `AmmunitionParameters` (`GuidanceType.AntiRadiationHoming`).
    - `AntiShipMissileCount` & `MaxAntiShipMissileRangeNm`: `ASuW` / secondary `ASuW` missiles (`_hasAShM` or ASuW-capable AGM).
    - `LandAttackMissileCount` & `MaxLandAttackMissileRangeNm`: missiles with non-`None` `_landAttack`.
    - `HasGroundPound`: `_hasBombs || _hasCluster || _hasRockets || _hasSRAGM || HasAGM`.
    - `IsDualEwSead`: `CanJam && ArmCount > 0`.
    - `IsDeckLaunchSupported`: for `VehicleType.VTOL`, requires `deck.LaunchesRolling(vtob, ld.Name) || deck.LaunchesVertical(vtob, ld.Name)` (respecting `VTOL_AllowedLoadouts`); for `DeckParking != null`, requires `DeckParking.AvailableCount(vtob, sq, ld.Name, false) >= 1`.
    - `WeatherStatus`: computed by invoking `WeatherStrikePatch`'s optical/night feasibility helper directly (public/internal seam in `SPEAR.AI`, zero duplicated optical classification logic).
- **Strict target-type weapon matching:**
  - **Naval targets:** require `AntiShipMissileCount > 0` (for standoff `Missile`) or anti-ship-capable bombs/SRAGMs (only vs. undefended/`PointDefense` or suppressed clusters). Never assign land-only AGMs to ships.
  - **Land / infra targets:** accept `LandAttackMissileCount > 0`, bombs, cluster, rockets (`_hasRockets`), and point `SRAGM` (Hellfire/TOW/Maverick). Never assign pure radar-homing AShMs (`LandAttack.None`) to land targets.
- **Role-pool validity:** Check `vtob._permittedUsages` (respecting `None`, `CAP`, `Airstrike`, `All`) and exclude `Recon`-only loadouts from CAP/Alert-5/Escort via `AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout` (expanded to allow multi-role swing-role loadouts when pure-AA is unavailable on Wave 2+).

### 5.2 Consolidated `<= 50 nmi` CAP / Alert-5 Umbrella & Defense-First Reservation
- Group operational friendly carriers/airbases in the same `Taskforce` into **mutual-defense umbrellas** using a **`50 nmi`** proximity threshold (`CapUmbrellaRadiusNm = 50f` — e.g., `Vilnius + Riga`, `CVN + LHA` inside one battlegroup). Bases `> 50 nmi` apart budget their own independent Alert-5 and CAP floor.
- **Within an umbrella:**
  - Pool total serviceable fighter count to compute the shared umbrella `Alert5Quota` and sustainable peacetime/threat `CAP` demand.
  - Score CAP/Alert-5 providers favoring **dedicated BVR / night-capable fighters first** (so a CVN's `F-14`/`F/A-18E` cover the shared umbrella and free an accompanying LHA's short-legged Harriers for beachhead/ground-pound).
  - Deduct the reserved `CAP + Alert-5` aircraft **and their required `_ammoPoints` / `_accountableAmmunition` (e.g., `AIM-120`/`AIM-7`)** from the scratch inventory *before* running strike package allocation.
  - **Failover & station anchor *(design call)*:** If the covering CVN's deck closes (`!CanLaunchFixedWing`), sinks, or moves `> 50 nmi` away, immediately fail over the umbrella `Alert5Quota` / `CAP` reservation back to the accompanying LHA/sibling base. Umbrella CAP stations remain anchored on the **covering CVN** (never a drifting centroid) so vanilla `Formation.Stations` works natively.

### 5.3 Opportunity-Cost Multi-Role Scoring ("Specialist Theft" Guard)
On every planning pass, once defense floors are reserved:
1. Compute the **demand vector** for the target cluster right now: `NeedAntiShip` / `NeedLandStrike`, `NeedSeadWeight`, `NeedEwCount`, `NeedEscortCredit`, `NeedTanker`.
2. For each candidate `(base, vtob, squadron, loadout)` matching a role `R`, compute:
   $$\text{Score} = \text{RoleFit}(R) - \sum_{Q \ne R,\,\text{Need}(Q) > 0} \text{OpportunityPenalty}(Q)$$
   - `RoleFit(R)`: weapon standoff/suitability, night/weather match, organic reach (preferring no-tanker over tanker), sortie spot time, and role specialization bonus (e.g., `F/A-18F` dual-crew strike/tanker, `EA-18G` EW/SEAD, dedicated `Tanker` role over buddy-tanker).
   - `OpportunityPenalty(Q)`: escalates sharply if committing this `(vtob, loadout)` drops the umbrella's remaining free providers of another *currently needed* role `Q` below `Need(Q)` (and spikes highest if it takes the deck's **last** provider of `Q`).
   - **Result:** Wave 1 naturally preserves scarce specialists (e.g., `F/A-18F` for `AntiShip`/buddy-tanker, `F/A-18E` for CAP/SEAD); Wave 2 automatically promotes surviving `F/A-18E`s into `AntiShip`/buddy-tanker when `F/A-18F`s are lost or in cooldown—with **zero** hardcoded airframe names.
3. Decrement only local **scratch** counters (`vtob/sq` counts, `_currentAmmo`, `_accountableAmmunition`, `DeckParkCount`) inside the planning pass so no airframe or missile is double-booked across roles.

### 5.4 Dual-Hatted `EW + SEAD` & Swing-Role BVR Self-Escort Credit
- **Dual-hatted `EW + ARM` platforms (`EA-18G`, `EA-6B SEADAdvanced`, Workshop equivalents):**
  - Contribute **full `1.0` `EW` credit** plus **ARM-count-weighted `SEAD` credit** (`Clamp(armCount / 4.0f, 0.25f, 1.0f)`, e.g., a 2-HARM `EA-18G` = `0.5×` of a 4-HARM dedicated SEAD jet) **only when `maxArmRangeNm` can reach the target SAM from the safe standoff EW orbit** (never counting a short-range ARM inside a `HeavyAreaSam` bubble).
  - **Flight execution seam:** Spawn dual-hatted jets in the package's `EW` element and keep them strictly on their safe `EwRacetrackManager` paired/multi-axis standoff orbit outside enemy WEZ — never pulling a jammer inward inside SAM WEZ. Enable opportunistic standoff ARM firing inside `JammerAndStrikeFixesPatch` / `SeadAndEscortPatch` helper (strictly honest ESM/RWR emitter query, emitter inside `maxArmRangeNm`, zero orbit tearing) *before* ARMs run out — no longer waiting until Winchester to turn on the jammer.
- **Swing-role BVR self-escort credit:**
  - Strikers carrying **BVR AAMs (`>= 25 nmi`, e.g., `AIM-120`, `R-77`)** contribute **`0.5` escort credit each**, **capped at `50%` of the package's required escort credit**, when dedicated fighter escorts are scarce on Wave 2+ (or after dedicated escort slots are exhausted).
  - Short-range IR self-defense missiles (`AIM-9`, `AA-8`) contribute **`0`** escort credit.
  - Buddy-tanker loadouts contribute **`0`** strike credit.

### 5.5 Atomic Dry-Run Package Sizing & Heterogeneous Wave 2 Sibling Wings
- Dry-run the **complete package** against scratch counters in priority order:
  1. Required `Tanker` (if any wing needs tanker extension; dedicated `Tanker` role first, then buddy-tanker paying opportunity cost)
  2. Required `EW` + `SEAD` (counting dual-hatted `EW + ARM` once across both pools, weighted by `armCount / 4`)
  3. Main strike saturation salvo (`ComputeAsuwMissileSalvoAircraftCount` for naval, or cluster-sized land salvo)
  4. Escort fighters (subtracting swing-role BVR self-escort credit capped at 50% when dedicated fighters are short)
- **If dry-run fails:**
  1. Try **trimming optional support** within safe minimums (e.g., `4 -> 2` SEAD on `MediumAreaSam`, or `2 -> 1` EW if still viable).
  2. Try **borrowing support/escorts/tankers** from another operational base in the taskforce within the `1200 s` CSG delta.
  3. Otherwise **do not launch** any partial trickle—hand off to **Cyclical Turnaround Lookahead** (§5.6).
- **Upfront atomic spawn & pre-assignment handoff (Option A):**
  - **`AirOpsAtoCoordinator` spawns and pre-assigns ALL package elements upfront** immediately after the dry-run passes (`MainStrike` sibling wings, `Jam`, `SEAD`, `Escort` assignments, and `Tanker`). Retire `WaitForSupportStrikeOnEnterPrefix`'s recount and `MultiShipLaunchPatch.LaunchPlannedEscorts`'s ad-hoc fighter picker for ATO packages (keeping both strictly untouched for non-ATO / scripted raids).
  - When a passing dry-run combines different `(airbase, vtob, loadout)` pairs (e.g., `2× F/A-18E` with `"AntiShip"` + `2× A-6E` with `"AntiShipLongRange"`), spawn **separate linked sibling `AirStrike` wings** under one shared `AtoPackageId` with locked TOT and per-wing cruise speed/loadout/flank axis.
  - Attach `List<AirOpsPreAssignedLaunch>` (`Airbase`, `VtobFileName`, `SquadronName`, `LoadoutName`, `Count`, `IsEscort`) to `AirOpsStrikeTag`. In `AssigningAircraft.onEnter()` (prefix/postfix for `IsAtoPlanned`), populate vanilla `_airstrikeChosenLoadout` (primary loadout name for save/load), `_airstrikeVehicleTypesToLaunch`, `_airstrikeMissionType`, and `_airstrikeVehiclesToLaunch`, and finish `AssigningAircraft` immediately when the pre-assigned batch is valid.
  - **Launch-time drift handling (`MultiShipLaunchPatch`):** If deck state shifts between planning and `LaunchAircraftPrefix` (e.g., an Alert-5 scramble consumed reserved ammo or aircraft), verify what still fits: proceed if remaining viable strikers meet minimum viability (`>= 2` OR `>= 50%` of requested AND required `SEAD`/`EW` support remains intact); otherwise abort/re-hold the package cleanly without launching an under-strength trickle.
  - **Mid-mission save/load safety:** Persist `AirOpsStrikeTag` metadata (as Wave 1B already does) plus `PreAssignedLoadoutName` fallback; if loaded mid-flight, let vanilla state resume from live `_attackAircraft` / `FlightDeckTasks` and run fresh allocator scoring on the next planning pass.

### 5.6 Cyclical Turnaround Lookahead & Taskforce-Scoped Hold State
- **Track `turningAroundSoon` per `(base, vtob, loadoutCapability)`:**
  - Include **`CoolDownTask`** (`RemainingCooldownSeconds <= remainingLookaheadWindow`) and **`RecoveryTask`** (estimated `taxi/elevator_remainder + loadout._coolDownTime / timingsMult <= remainingLookaheadWindow`).
  - **Exclude airborne `ReturnTask`** (too variable/uncertain to stall a deck).
  - **Post-cooldown ammo gate:** Verify that the deck's current unreserved `_currentAmmo` / `_accountableAmmunition` can actually rearm those returning aircraft into the needed loadout; returning jets with `0` Harpoons left do **not** count toward `turningAroundSoon` for an AShM strike.
- **Lookahead decision rule (taskforce + cluster scoped):**
  - If `readyNow` already passes the atomic dry-run minimum viable package check → **launch now**.
  - Else if `readyNow + turningAroundSoon` passes the dry-run **and** remaining wait `<= 900 s / timingsMult` *(clamped sensibly under `Realistic` vs `Cheater`, with a **monotonic deadline** `FirstLookaheadHoldTime + MaxLookaheadWaitSec` that never resets when another jet lands)* → **HOLD** the taskforce's strike planning for that cluster (`ALLOC_DRYRUN_HOLD` / `WAVE_HOLD_LOOKAHEAD`).
  - **Non-blocking defense:** Holding strikers never freezes CAP relief, Alert-5 replenishment/scrambles, or ASW/AEW launches.
- **Taskforce-wide hold sync & concurrent secondary target rule:**
  - Store hold state and cooldowns per `(TaskforceId, ClusterKey)` in `AirOpsRuntimeState` so Carrier B honors Carrier A's lookahead hold instead of dribbling out an under-strength launch on its own `_airstrikeAllowedTime` timer.
  - **Secondary target rule:** While the primary highest-priority target cluster is in turnaround lookahead hold, block secondary strikes unless the remaining ready pool **independently passes a full dry-run** *after* subtracting the primary target's full planned package + the shared defense floor.
- **Emergency override (immediate release of ready assets):**
  - Bypass lookahead hold and launch available viable ready assets immediately (`WAVE_LAUNCH_EMERGENCY`) if:
    1. Any plotted hostile surface threat closes within **`max(80 nmi, enemyStaticAShMRangeNm + 20 nmi)`** of a friendly HVU/carrier/airbase, **OR**
    2. The primary target cluster is approaching max reachable strike range (escaping, e.g., `distNm >= 0.92 * maxPackageReachNm` with positive opening range rate).

### 5.7 Honest BDA Memory, Escort-Sunk Downgrade & DEAD-Only Waves
- **Observed-kill tracking (`AirOpsRuntimeState`):**
  - Hook `PlottingTable` update/step (lightweight read-only check) to record `ConfirmedDestroyedUids` **only when `track.HasLiveTrack && !track.IsDormant.Value && key.IsDestroyed == true`** (never peeking ground-truth `IsDestroyed` on dormant/stale entries).
  - Record `LastSeenSamTier`, `LastSeenSamRangeNm`, and `LastLiveTrackTimeSec` per `(TaskforceId, ContactUid)` while `HasLiveTrack && !IsDormant`.
- **Threat-memory rule:**
  - **Confirmed sunk (`ConfirmedDestroyedUids`):** Drop that unit's SAM contribution immediately; if it was the cluster's only area-SAM escort, downgrade the cluster tier right away and emit `BDA_ESCORT_SUNK_DOWNGRADE`, automatically unlocking short-range AShMs (`AS-13`), bombs, and LHA/LHD attack wings on Wave 2+.
  - **Lost contact / `IsDormant` (NOT confirmed sunk):** Hold its remembered `LastSeenSamTier` / `LastSeenSamRangeNm` for **`20 min` (`1200 s`)** before decaying, preventing suicidal bomb runs when an AEW aircraft turns away or a cruiser goes EMCON silent.
- **Standoff ammo exhausted while SAM escort remains live:**
  - Re-score live remaining magazines: if standoff `AntiShip`/`LandAttack` missiles are exhausted (`0` viable left) while the cluster's remembered/live SAM tier is `MediumAreaSam` or `HeavyAreaSam`:
    - Never send unescorted bomb-trucks or short-range rockets into the intact SAM bubble.
    - If viable ARMs remain (passing Wave 1A's ARM-vs-SAM range/mass gate), launch a **DEAD/SEAD-only suppression wave** (`DEAD_ONLY_FALLBACK`) to degrade the escort.
    - Otherwise hold bombers cleanly and re-evaluate on the operational cadence.

### 5.8 Amphibious `LHA` / `LHD` & Armed Attack Helicopter Doctrine
- **Deck classification:** `IsAmphibiousDeck = airbase.HasRole(UnitRoles.Landing) && !airbase.HasRole(UnitRoles.Carrier) && !airbase.HasRole(UnitRoles.CVL) && !airbase.HasRole(UnitRoles.CVS)`.
- **Target & threat restraint for `LHA`/`LHD` decks lacking long-range standoff AShM/ARM loadouts:**
  - Role priority: local **CAP** (when not already covered by a CVN inside the `<= 50 nmi` umbrella) + **ground-pound on land units / infrastructure** (`UnitRoles.LandUnit` / port / airfield / coastal defense / infra).
  - **Hard SAM restraint:** Always hold back fixed-wing VSTOL (`AV-8B`, `Yak-38`) and attack helicopters (`AH-1W/Z`, etc.) when the target cluster's live or remembered SAM tier is **`MediumAreaSam` or `HeavyAreaSam`**.
  - **ARG self-defense exception:** May engage **undefended or `PointDefense`-only hostile vessels closing inside ARG threat range** (e.g., `<= min(maxReachNm, 60 nmi)` — FACs, patrol boats, landing craft, unescorted transports).
  - **Lightning Carrier natural unlock:** If a `UnitRoles.Landing` deck *does* embark genuine standoff AShM/ARM loadouts (e.g., `F-35B` with `JSM`/long-range standoff missiles or ARMs), capability flags unlock maritime standoff naturally without special-casing ship names.
- **Enemy `LHA`/`LHD` recognition:**
  - Treat identified enemy `UnitRoles.Landing` ships **with a flight deck** (`_obp?._flightDeck != null` — *Tarawa*, *Wasp*, *America*, *Izumo*) as `HighValue` target priority and plausible air-threat triggers for fighter escorts (fixing the Wave 1B gap that only checked `Carrier`/`CVL`/`CVS`/`Airfield`).
- **Armed attack helicopter integration (`AH-1W/Z`, `Lynx`, `SH-60` w/ Penguin/Hellfire/Sea Skua/rockets):**
  - Eligible when carrying `_hasRockets || _hasSRAGM || _hasAGM || _hasAShM || _hasBombs` (and NOT an ASW-only sonar/torpedo/sonobuoy loadout).
  - Reach & fuel computed via `LoadoutSummary.GetCombatRadiusNmi` (native `RotorcraftPerformance.CruiseDistance`) using the `"helicopters"` INI folder.
  - **Strict separation:** Always launch as a **standalone helicopter `AirStrike` wing** (never mixed into a fixed-wing `AirStrike` or allowed to drag a fast-jet CSG package's `1200 s` TOT delta).
  - **Altitude & marshal fixes:**
    - Assembly / transit / ingress waypoints clamped to low-altitude / NOE envelope (`500–1,000 ft` AGL, capped by `helicopter._hp._presetAltitudes` / ceiling) in `MultiShipLaunchPatch` / `AirOpsFlightProfilePatch` / `Transition`.
    - Marshal fuel bailout in `CsgPackageAndTotPatch` reads `Helicopter._hp` fuel/cruise data when `unit is Helicopter`.
  - Respects shared `DeckParkSlots` / elevator headroom so a held STOVL strike never deadlocks concurrent ASW/AEW/assault helo ops on an LHA/LHD.

### 5.9 Buddy-Tanker Opportunity-Cost Gate (`AewAndTankerSupportPatch`)
- When `AirOpsPlugin.IsActive == true`, update `AewAndTankerSupportPatch.TryFindBestTankerLoadout` / auto-launch site:
  - Always select **dedicated `UnitRoles.Tanker` airframes** (`KA-6D`, `S-3B` tanker, `KC-130`, etc.) before multi-role buddy-tanker airframes (e.g., `F/A-18F`).
  - For non-`Tanker`-role buddy-tankers, query `AirOpsAtoCoordinator.AllowBuddyTankerAutoLaunch(tf, deck, vtob, anyCriticalLowFuelAirborne)`:
    - If any airborne friendly aircraft is **critically low on fuel** (below Bingo/emergency threshold), **always allow** immediately (survival first).
    - Otherwise, refuse to steal the deck's **last** unreserved `CAP` or primary `Strike` airframes unless spare capacity remains above the active defense floor and pending package need.

### 5.10 Telemetry & QA Probe Extensions
- Add structured `[AI-DECISION]` event codes:
  - `ALLOC_DRYRUN_HOLD` (reason: ammo / squadron / VTOL-spot / support shortfall)
  - `WAVE_HOLD_LOOKAHEAD` (ready vs. turningAroundSoon, monotonic deadline, missing ammo check)
  - `WAVE_LAUNCH_EMERGENCY` (threat distance vs. emergency threshold, or target escaping)
  - `BDA_ESCORT_SUNK_DOWNGRADE` (confirmed-sunk UID, old → new SAM tier)
  - `DEAD_ONLY_FALLBACK` (standoff exhausted, intact SAM tier, launching ARM suppression)
  - `AMPHIB_HOLD_AREA_SAM` (LHA/LHD held back vs. Medium/Heavy SAM)
  - `HELO_STRIKE_LAUNCH` (attack helo wing vs. PointDefense/undefended land or closing ARG vessel)
  - `BUDDY_TANKER_DEFER` (deferred to avoid stealing scarce multi-role strike/CAP airframes)
- Extend `AirOpsPlugin.GetQaSnapshotJson()` with `umbrellaSummary`, `lookaheadHolds`, `bdaMemoryCount`, `confirmedKillsCount`, and recent allocator decisions.

---

## 6. Module & File Map

```text
src/SPEAR.Core/
├── AirWingAllocatorMath.cs           # NEW: Pure zero-GC capability scoring, opportunity-cost penalty,
│                                     #      dual-hatted EW+SEAD ARM weighting, swing-role BVR escort credit,
│                                     #      shared-ammo/squadron dry-run helpers, turnaround lookahead & emergency
│                                     #      override, BDA 20-min stale-track decay, LHA/LHD restraint rules,
│                                     #      <= 50 nmi CAP/Alert-5 umbrella grouping
├── AirOpsCapAndAlertMath.cs          # EXTEND: Allow multi-role swing-role fallback when pure-AA depleted on Wave 2+
└── AirOpsStrikePlanMath.cs           # EXTEND: Separate naval vs. land-attack standoff matching & DEAD-only fallback

src/SPEAR.AirOps/
├── AirOpsAtoCoordinator.cs           # EXTEND: Build fresh per-pass AirOpsDeckInventorySnapshot (incl. shared ammo,
│                                     #         squadrons, VTOL launch support, helicopters, LHA/LHD role flag),
│                                     #         umbrella defense-first reservation, opportunity-cost scoring,
│                                     #         atomic dry-run, heterogeneous sibling wings, taskforce-wide holds,
│                                     #         AllowBuddyTankerAutoLaunch(...)
├── AirOpsFuelAndReachHelper.cs       # EXTEND: Helicopter combat radius/fuel ("helicopters" folder), separate
│                                     #         ASuW vs. LandAttack standoff ranges, _hasRockets/_hasSRAGM,
│                                     #         ARM count, VTOL LaunchesRolling/LaunchesVertical/DeckParking check
├── AirOpsRuntimeState.cs             # EXTEND: AirOpsPreAssignedLaunch list on AirOpsStrikeTag, taskforce/cluster
│                                     #         lookahead hold registry (monotonic deadline), BDA observed-kill &
│                                     #         20-min stale-track memory, Save/Load persistence
└── Patches/
    ├── AtoStrikePlanningPatch.cs     # EXTEND: PlottingTable confirmed-kill vs. dormant BDA observer,
    │                                 #         taskforce/cluster hold gate before planning, enemy LHA/LHD target priority
    ├── CapAndAlertPatch.cs           # EXTEND: <= 50 nmi consolidated CAP/Alert-5 umbrella (CVN BVR first),
    │                                 #         multi-role CAP fallback when pure-AA depleted
    ├── MultiShipLaunchPatch.cs       # EXTEND: Pre-assigned (vtob, squadron, loadout, count) launch path,
    │                                 #         low-altitude/NOE assembly waypoint clamping for Helicopter wings
    ├── CsgPackageAndTotPatch.cs      # EXTEND: Option A AssigningAircraft pre-assignment handoff (bypassing
    │                                 #         hardcoded name pool for ATO strikes), capability-based EW/SEAD count
    │                                 #         (fixing literal "EW"/"SEAD" strings), Helicopter._hp marshal fuel read,
    │                                 #         save/load preservation, enemy LHA/LHD escort trigger
    └── AirOpsFlightProfilePatch.cs   # EXTEND: NOE/low-alt transit clamping for Helicopter wings

src/SPEAR.AI/Patches/
├── WeatherStrikePatch.cs             # EXTEND: Expose internal helper for direct capability-allocator weather/night check
├── SeadAndEscortPatch.cs             # EXTEND: Allow dual-hatted EW+ARM jets to fire opportunistic ARMs on EW orbit
├── JammerAndStrikeFixesPatch.cs      # EXTEND: Trigger opportunistic standoff ARM shot while maintaining stable EwRacetrack orbit
└── AewAndTankerSupportPatch.cs       # EXTEND: Gate non-Tanker-role buddy-tanker auto-launch via AirOps opportunity cost

tests/SPEAR.Core.Tests/
└── AirWingAllocatorTests.cs          # NEW: Comprehensive offline unit + edge-case + regression + 0 B GC tests
```

---

## 7. Explicitly Left to the Builder

- Exact numerical weights inside `RoleFit(R)` and `OpportunityPenalty(Q)` (keep centralized as named constants in `AirWingAllocatorMath.cs` with clear unit tests verifying Wave 1 specialist preservation and Wave 2 promotion across `F/A-18E/F`, `EA-18G`, `F-35B`, `Su-30SM`, `AV-8B`, and `AH-1W/Z` fixtures).
- Exact `DeckParkSlots` safety cushion for concurrent helo/VTOL ops on LHA/LHD decks (reusing `EvaluateDeckBarrier` reserve semantics).
- Exact `Helicopter` low-altitude/NOE transit height constant (`500–1,000 ft` AGL, always clamped to `helicopter._hp` ceiling and terrain clearance).
- Exact split between existing `CsgPackageAndTotPatch` methods and new helper methods (keep each helper single-purpose, zero-GC on hot paths, and verify no duplicate Harmony patches on `AssigningAircraft.onEnter`, `Launch`, or `AssembleAndDepart.onUpdate`).
- Exact manual QA mission composition for `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini` + `.md` (verified against `[stable]` catalogs).

---

## 8. Verification Plan

1. **Offline unit & regression tests (`tests/SPEAR.Core.Tests/AirWingAllocatorTests.cs` + `.\scripts\test-offline.ps1`):**
   - Opportunity-cost Wave 1 preservation (`F/A-18E` CAP/SEAD, `F/A-18F` AntiShip/tanker) & Wave 2 promotion when `F/A-18F` = 0.
   - Single-airframe Lightning Carrier (`F-35B` only) dividing defense floor + strike + escort cleanly without double-booking.
   - Shared `_currentAmmo` & `_accountableAmmunition` dry-run preventing CAP/Alert-5 `AIM-120` starvation and mid-launch AGM failure.
   - Squadron atomicity (`1 + 1` across two squadrons cannot request `_launchCount = 2`).
   - `VTOL_AllowedLoadouts` / `DeckParking` rejection.
   - Dual-hatted `EA-18G` (1.0 EW + `0.5` SEAD for 2 HARMs; `1.0` for 4 HARMs).
   - Swing-role BVR (`>= 25 nm`) 50% escort credit cap vs. IR-only (`0`) vs. buddy-tanker (`0` strike credit).
   - Target-type splitting (AShM rejected vs. inland base; land-only AGM rejected vs. warship; rockets/Hellfire accepted vs. land/infra).
   - Turnaround lookahead: `CoolDownTask` + `RecoveryTask` counted, `ReturnTask` excluded, `0`-ammo returning jets excluded, monotonic deadline never resets, emergency override (`max(80 nmi, staticAShM + 20 nmi)` + target escaping), concurrent secondary strike gate.
   - BDA memory: confirmed sunk downgrades immediately; `IsDormant` / lost contact holds for `1200 s` before decaying; DEAD-only fallback vs. intact area-SAM when AShMs = 0.
   - `LHA`/`LHD`: non-standoff holds back vs. Medium/Heavy SAM, strikes land/infra & closing `PointDefense`/undefended ARG vessels; Lightning Carrier standoff unlocks naturally; attack helo standalone wing & altitude clamp; `<= 50 nmi` umbrella CVN covers CAP over LHA while `> 50 nmi` budgets independently.
   - Zero-allocation / 0 B GC check on core scoring pass and domain-naming compliance.
2. **Multi-pass forensic audit before PR:**
   - Pass 1: Math, units, `NaN`/zero bounds, monotonic deadlines, shared-ammo integer underflow guards.
   - Pass 2: Lifecycle resets (`Reset()` on scene unload, shutdown, clock rewind, save-load prefix), config toggles (`[AirOps] Enabled = false` clean fallback), buddy-tanker critical-fuel override.
   - Pass 3: Harmony patch signatures vs. `.game-ref/stable/Seapower-Scripts/` (`AssigningAircraft`, `PlottingTable`, `FlightDeck`, `Launch`, `Transition`, `AewAndTankerSupportPatch`, `WeatherStrikePatch`).
3. **Manual QA mission (`tests/manual/`):**
   - Multi-role CVN + LHA/LHD battlegroup facing mixed littoral land/infra + defended Aegis SAG + undefended FACs, validating Wave 1 specialist preservation, Wave 2 promotion & lookahead massing, CVN CAP umbrella over LHA, LHA/attack-helo ground-pound & SAM restraint, BDA memory on lost track, and Workshop/custom loadout names.
