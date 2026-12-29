# Manual QA: SPEAR AI 03B — Signature Discipline, EW Standoff/Anti-ARM, Ship Chaff Turn & Helo Evasion

**Mission file:** `SPEAR-AI-03B-SignatureEwShipHelo.ini` (vanilla-only)
**Issue:** [#94](https://github.com/lynhan4530/SPEAR/issues/94) (Wave 3B)
**Target build:** Sea Power `[stable]` (`0.9.3-261216b+`)

## Verified Vanilla Roster
- **Blue (Player):** `usn_cg_ticonderoga` (AAW), `usn_dd_spruance` (ASW/ASuW picket, Mk 36 SRBOC), `usn_f-14a` (`AirToAir`, spawned at `Telegraph=5` AB), `usn_a-7e` (`SEADAdvanced`, AGM-88A), `usn_sh-3h` (`ASW`, `US_AIR_CHAFF_DISP`), `usn_e-2c` (`AEW`), `usn_s-3a` (`Strike`, internal `Bomb Bays`).
- **Red (Hostile AI):** `wp_bpk_kashin_mod` (AAW), `wp_bpk_udaloy` (ASW/ASuW picket, Mk 36 SRBOC), `wp_tu-16p` (`EW`), `wp_su-24m` (`SEAD`), `wp_ka-27` (`ASW`, `WP_AIR_CHAFF_DISP`).
- **Environment:** SeaState `4`, Wind FROM **West (`W`)** (blowing East for strong cross-LOS chaff drift test).

## Automated Live QA Results (`2026-12-29`, Sea Power `[stable]`)

**Patch status:** `64/64` `[AI]` methods patched, `0` patch errors, `0` runtime exceptions. (`SPEAR-AI-03B-SignatureEwShipHelo.ini` loaded cleanly: `unitCount: 12`, `lastLoadWarnings: []`, `delegateJammerPositioningToAi: true`.)

| Row | Status | Measured Evidence |
| --- | --- | --- |
| **1. IR dry-thrust clamping** | **PASS (Live)** | `F-14A` (`146`, `maxDryStep=3`, `hasAfterburner=true`) forced to AB (`telegraph=4`) with `allowCombatSpeedControl=true` clamped back to dry MIL (`telegraph=3`, `speedRequestStep=3`) within `3 s`. With `allowCombatSpeedControl=false`, held AB (`telegraph=4`, `thrustPercent=1.69`) for `20 s` untouched. |
| **2. RCS stealth aspect & bay-door hold** | **PASS (Live bay) / Offline (stealth aspect)** | Vanilla `S-3A` (`167`, `internalBayCount=1`, `WeaponSystem1: Bomb Bays`, `isInternalBay=true`) held `systemState=SystemClosed`, `engageState=TargetTooFarToOpenSystem`, `lastBayOpen=false` (`maxRangeNm=1.97`) outside envelope. Frontal-aspect steering for `IsStealthAirframe` verified offline in `SPEAR.Core.Tests` (no vanilla 5th-gen stealth fighter; optional Workshop F-35C/F-22 check remains). |
| **3. EW standoff & RWR pullback** | **PASS (Live — fixed)** | Caught & fixed runaway `safeDist + 8 nm` pullback ratchet + appended `EwAiStandoffShift` waypoints (`waypointCount=17`). After fix (`safeWez + 10 nm` bounded target + `6 s` cooldown + `RemoveWaypoints()`), `TU-16P` (`178`) stabilized cleanly into `EwRacetrackOrbit` (`isGroupActiveInRacetrack=true`, `waypointCount=4`, `ewLastShift=1`). |
| **4. AI-only anti-ARM blinking** | **Partial Live (Offline Verified)** | Verified AAW `Sderzhanny` (`53`) and player `Spruance` (`12`) stayed lit (`antiArmBlink.active=false`). Fired `AGM-88A` (`161` hit water at `00:49` before ID; `2×` follow-up still in flight at end of window). Core blink phase/exclusion rules verified in `SPEAR.Core.Tests`; optional live verification of non-AAW `Fregat` (`88`) entering `antiArmBlink.active=true` remains. |
| **5. AI ship chaff-seduction wind turn** | **PASS (Live — fixed)** | Caught & fixed missing `_vessel.setRudderAngle(...)` in `ShipChaffSeductionTurn` (heading previously stuck at `185.6°` because `Vessel` only applies `CourseCommand` inside `AlignToTargets()`). After fix, `Sderzhanny` (`53`) vs `RGM-84C` (`#26`, `windOriginDeg=270°`, `windSpeedKt=13.5`) entered `ShipChaffSeductionTurn`, commanded `SetCourse=244.9°`, and physically turned `181.6° → 191.3° → 208.7°` (`+27.1°` smooth starboard turn). Broadside chaff firing after completion & `AvoidingCollision`/`TorpedoEvasion` yield remain optional manual checks. |
| **6. Helicopter NOE/flare missile evasion** | **PASS (Live)** | `SH-3H` (`186`, carries `AircraftRWR`) vs `SA-N-1C` (`#251`) entered `HeloMissileEvasion`, dropped `desiredAltMeters` from `304.8 m` (`1000 ft`) → **`15.0 m` (`49.2 ft` NOE sea floor)**, latched `cmFiredForMissileId=251`, commanded dash (`speedRequestStep=4`), and saved `savedAltUnity=4.53571`. On `set_player_override=true`, exited immediately to `Default`, cleared `evasionStateCounts`, and restored `desiredAltMeters=304.8 m` (climbing back to `297.0 m`). *(Minor note: `speedRequestStep` stayed `4` on exit because initial `SpeedRequest.Kind` was `None`.)* Red `Ka-27PL` (no RWR in vanilla `.ini`) honestly did not dodge blindly. |

## Test Checklist
1. **IR dry-thrust clamping (`SignatureDisciplinePatch`):**
   - Spawned `usn_f-14a` starts at `Telegraph=5` (AB) on transit/CAP; verify `_telegraph` clamps to `<= MaxDryStep` (`<= 3`) during CAP/patrol/loiter/AEW (`usn_e-2c`) when not manually speed-locked.
   - Order an active intercept or wait for RF missile evasion: verify AB remains permitted for intercepts and RF `Drag`/`Beam`.
   - Manually set a player speed command on `usn_f-14a` and confirm SPEAR.AI stops overriding speed.
2. **RCS stealth aspect & bay-door hold:**
   - Optional Workshop check (e.g., F-35C / F-22 or vanilla `usn_s-3a` internal bay): confirm internal bay doors stay closed (`TargetTooFarToOpenSystem`) outside `max(1.02 * MaxRange, MaxRange + 0.5 nm)` and open cleanly once in envelope without deadlocking weapon release.
3. **EW standoff & RWR pullback (`EwStandoffAndAntiArmPatch`):**
   - Observe Red `wp_tu-16p` approaching `usn_cg_ticonderoga`: once locked/tracked (`PlottingTable` / RWR), verify `EwAiStandoffShift` pulls it back beyond estimated SAM WEZ instead of flying straight into SM-2 range.
   - Confirm `SPEAR.EW`'s `LandUnit` `EwCounterArmManager` remains unaffected (load a land-SAM scenario if desired).
4. **AI-only anti-ARM blinking:**
   - Fire `AGM-88A` from Blue `usn_a-7e` at Red `wp_bpk_udaloy` (non-AAW picket) with no AShM inbound: once identified as ARM, verify Udaloy blinks its air-search radar OFF/ON (~12 s / 5 s) and re-energizes afterward.
   - Fire `AGM-88A` or Harpoon/AShM at Red `wp_bpk_kashin_mod` (AAW) or alongside an AShM against Udaloy: verify radars stay lit while defending against AShMs/AAW threats.
5. **AI ship chaff-seduction wind turn (`ShipChaffTurnPatch`):**
   - Fire a Harpoon/RF missile at Red `wp_bpk_udaloy` with Wind FROM West (`W`): verify Udaloy executes a broadside turn biased across the seeker LOS (`CourseCommand` / `Heading`), deploys chaff honoring `SoftKillReadyAfter` and reload cooldown, and restores prior course afterward.
   - Confirm it yields to `PerformingAirOps`, `TorpedoEvasion`, and `AvoidingCollision`.
6. **Helicopter NOE/flare missile evasion (`HeloMissileEvasionPatch`):**
   - Engage Blue `usn_sh-3h` and Red `wp_ka-27` with SAM/AAM: verify both drop to safe NOE floor (`>= 15 m` sea / `>= 25 m` above terrain peak), execute a hard lateral break turn, fire suitable chaff/flares honoring `SoftKillReadyAfter` & `WeaponStatus.Hold`, and restore prior altitude/command when the threat clears.
   - Override `usn_sh-3h` manually (`_playerCommandOverride`) and verify evasion yields immediately.
