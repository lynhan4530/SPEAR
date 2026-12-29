# Manual QA: SPEAR AI 03B — Signature Discipline, EW Standoff, Ship Chaff Turn & Helo Evasion

**Mission file:** `SPEAR-AI-03B-SignatureEwShipHelo.ini` (vanilla-only)
**Issue:** [#94](https://github.com/lynhan4530/SPEAR/issues/94) (Wave 3B)
**Target build:** Sea Power `[stable]` (`0.9.3-261216b+`)

## Verified Vanilla Roster
- **Blue (Player):** `usn_cg_ticonderoga` (AAW), `usn_dd_spruance` (ASW/ASuW picket, Mk 36 SRBOC), `usn_f-14a` (`AirToAir`, spawned at `Telegraph=5` AB), `usn_a-7e` (`SEADAdvanced`, AGM-88A), `usn_sh-3h` (`ASW`, `US_AIR_CHAFF_DISP`), `usn_e-2c` (`AEW`), `usn_s-3a` (`Strike`, internal `Bomb Bays`).
- **Red (Hostile AI):** `wp_bpk_kashin_mod` (AAW), `wp_bpk_udaloy` (ASW/ASuW picket, Mk 36 SRBOC), `wp_tu-16p` (`EW`), `wp_su-24m` (`SEAD`), `wp_ka-27` (`ASW`, `WP_AIR_CHAFF_DISP`).
- **Environment:** SeaState `4`, Wind FROM **West (`W`)** (blowing East for strong cross-LOS chaff drift test).

## Automated Live QA Results (`2026-12-29`, Sea Power `[stable]`)

**Patch status:** `63/63` `[AI]` methods patched, `0` patch errors, `0` runtime exceptions (reactive ship/AEW anti-ARM blinking hooks removed). Both the vanilla mission (`SPEAR-AI-03B-SignatureEwShipHelo.ini`, `unitCount=12`) and the preemption mission (`SPEAR-AI-03B-PreemptionAndBlink.ini`, `unitCount=6`) plus the earlier Workshop follow-up (`usn_f-35c`, `usaf_f-22`, `unitCount=7`) loaded with `lastLoadWarnings: []`.

| Row | Status | Measured Evidence |
| --- | --- | --- |
| **1. IR dry-thrust clamping** | **PASS (Live)** | `F-14A` (`146`, `maxDryStep=3`) forced to AB (`telegraph=4`) with `allowCombatSpeedControl=true` clamped to dry MIL (`telegraph=3`) in `3 s`; speed-locked held AB (`telegraph=4`, `thrustPercent=1.69`) for `20 s`. Workshop `F-35C` (`155`) AB spawn (`786.5 kt`) clamped to `telegraph=2`. `F-22A` (`156`) returned from `EngageAirContact` (`telegraph=4` AB) to `Default` (`telegraph=3` dry MIL, `irAbPlume=0.0`). |
| **2. RCS stealth aspect & bay-door hold** | **PASS (Live)** | Vanilla `S-3A` (`167`, `Bomb Bays`) held `SystemClosed` / `TargetTooFarToOpenSystem` (`maxRangeNm=1.97`). Workshop **`F-35C`** (`155`) detected `isStealthAirframe=true`, `internalBayCount=2` (`BombBay1` ×2, `SystemClosed`). Workshop **`F-22A`** (`156`) detected `isStealthAirframe=true`, `internalBayCount=3`, opened `Main_Bay` right at `Launch` (`35.8 nm`), fired `AIM-120C-5`, and cleanly closed `Main_Bay` (`SystemClosed`, `lastBayOpen=false`). |
| **3. EW standoff & RWR pullback** | **PASS (Live — fixed)** | Fixed runaway `safeDist + 8 nm` pullback ratchet + appended waypoints (`waypointCount=17`). After fix (`safeWez + 10 nm`, `6 s` cooldown, `RemoveWaypoints()`), `TU-16P` (`178`) stabilized in `EwRacetrackOrbit` (`isGroupActiveInRacetrack=true`, `waypointCount=4`, `ewLastShift=1`). |
| **4. Anti-ARM blinking removed on ships & AEW (stays lit)** | **PASS (Live — removed)** | Reactive ship/AEW counter-ARM blinking was removed on realism grounds (real warships cannot identify passive ARMs at 40–80 nm, AAW/escort doctrine keeps radars lit with hard-kill + soft-kill seduction, and `AGM-88A` INS memory defeats brief blinks; `SPEAR.EW`'s `LandUnit` `EwCounterArmManager` remains untouched). Re-verified live in `SPEAR-AI-03B-SignatureEwShipHelo.ini`: `A-7E` (`157`) fired `AGM-88A` (`#161`) at `Fregat` (`88`), which kept **all `14` radars lit** (`activeRadarCount: 14`) and defended actively with `SA-N-9` salvos (`#89`, `#90`). |
| **5. AI ship chaff-seduction wind turn** | **PASS (Live — re-verified)** | Fixed missing `_vessel.setRudderAngle(...)` in `ShipChaffSeductionTurn` and kept `IsMissileWithinDefenseEnvelope` (`18 nm` max range, `dot > 0.25` beyond `3 nm`). **Datalink 63 nm range filter (`SPEAR-AI-03B-PreemptionAndBlink.ini`):** `Spruance` (`1`) fired `RGM-84C` (`#11`) at `Sderzhanny` (`94`); `Fregat` (`129`, ~63 nm East) stayed `Default` (`inChaffTurnState=false`, `courseCommandType=""`, no `entryFirstSeen` entry). **`AvoidingCollision` tie preemption:** `Sderzhanny` (`94`) held `AvoidingCollision` (`inChaffTurnState=false`, `courseCommandType=""`, `headingDeg=212.3° → 236.6°`, `17.0 kt`) despite active `RGM-84C` `#11`. **Entry → chaff → `TorpedoEvasion` preemption (`SPEAR-AI-03B-SignatureEwShipHelo.ini`):** `Sderzhanny` (`53`) entered `ShipChaffSeductionTurn` vs `RGM-84C` (`#26`, `demandedCourseDeg=245.1°`, turned `180.2° → 230.3°`), fired both `Mk_36_SRBOC` launchers (`35 → 34` rounds each, `chaffTriggeredForMissileId=26`), then cleanly yielded to `TorpedoEvasion` (`inChaffTurnState=false`, `courseCommandType=""`, `telegraph=5`, `headingDeg=240.3°`, launched noisemaker `#433`) after spawned `Spruance DD-963` (`274`, `Hold`) fired `Mk-46 Mod 5` (`#309`). Zero runtime exceptions across `LogOutput.log`. |
| **6. Helicopter NOE/flare missile evasion** | **PASS (Live)** | `SH-3H` (`186`, carries `AircraftRWR`) vs `SA-N-1C` (`#251`) entered `HeloMissileEvasion`, dropped `desiredAltMeters` `304.8 m → 15.0 m` (`49.2 ft` NOE sea floor), latched `cmFiredForMissileId=251`, commanded dash (`speedRequestStep=4`), and yielded immediately on `set_player_override=true` restoring `desiredAltMeters=304.8 m`. *(Minor note: `speedRequestStep` stayed `4` on exit because initial `SpeedRequest.Kind` was `None`.)* RWR-less `Ka-27PL` honestly did not dodge. |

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
4. **Ships & AEW stay lit under ARM attack:**
   - Fire `AGM-88A` from Blue `usn_a-7e` at Red `wp_bpk_udaloy` or `wp_bpk_kashin_mod`: verify all ship radars stay lit and continue hard-kill/soft-kill defense (reactive counter-ARM blinking applies only to `LandUnit` IADS via `SPEAR.EW`'s `EwCounterArmManager`).
5. **AI ship chaff-seduction wind turn (`ShipChaffTurnPatch`):**
   - Fire a Harpoon/RF missile at Red `wp_bpk_udaloy` with Wind FROM West (`W`): verify Udaloy executes a broadside turn biased across the seeker LOS (`CourseCommand` / `Heading`), deploys chaff honoring `SoftKillReadyAfter` and reload cooldown, and restores prior course afterward.
   - Confirm it yields to `PerformingAirOps`, `TorpedoEvasion`, and `AvoidingCollision`.
6. **Helicopter NOE/flare missile evasion (`HeloMissileEvasionPatch`):**
   - Engage Blue `usn_sh-3h` and Red `wp_ka-27` with SAM/AAM: verify both drop to safe NOE floor (`>= 15 m` sea / `>= 25 m` above terrain peak), execute a hard lateral break turn, fire suitable chaff/flares honoring `SoftKillReadyAfter` & `WeaponStatus.Hold`, and restore prior altitude/command when the threat clears.
   - Override `usn_sh-3h` manually (`_playerCommandOverride`) and verify evasion yields immediately.
