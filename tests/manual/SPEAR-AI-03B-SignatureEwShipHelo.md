# Manual QA: SPEAR AI 03B — Signature Discipline, EW Standoff/Anti-ARM, Ship Chaff Turn & Helo Evasion

**Mission file:** `SPEAR-AI-03B-SignatureEwShipHelo.ini` (vanilla-only)
**Issue:** [#94](https://github.com/lynhan4530/SPEAR/issues/94) (Wave 3B)
**Target build:** Sea Power `[stable]` (`0.9.3-261216b+`)

## Verified Vanilla Roster
- **Blue (Player):** `usn_cg_ticonderoga` (AAW), `usn_dd_spruance` (ASW/ASuW picket, Mk 36 SRBOC), `usn_f-14a` (`AirToAir`, spawned at `Telegraph=5` AB), `usn_a-7e` (`SEADAdvanced`, AGM-88A), `usn_sh-3h` (`ASW`, `US_AIR_CHAFF_DISP`), `usn_e-2c` (`AEW`), `usn_s-3a` (`Strike`, internal `Bomb Bays`).
- **Red (Hostile AI):** `wp_bpk_kashin_mod` (AAW), `wp_bpk_udaloy` (ASW/ASuW picket, Mk 36 SRBOC), `wp_tu-16p` (`EW`), `wp_su-24m` (`SEAD`), `wp_ka-27` (`ASW`, `WP_AIR_CHAFF_DISP`).
- **Environment:** SeaState `4`, Wind FROM **West (`W`)** (blowing East for strong cross-LOS chaff drift test).

## Automated Live QA Results (`2026-12-29`, Sea Power `[stable]`)

**Patch status:** `64/64` `[AI]` methods patched, `0` patch errors, `0` runtime exceptions. Both the vanilla mission (`SPEAR-AI-03B-SignatureEwShipHelo.ini`, `unitCount=12`) and a Workshop follow-up mission (`usn_f-35c`, `usaf_f-22`, isolated `wp_bpk_udaloy`, `wp_bpk_kashin_mod`, `unitCount=7`) loaded with `lastLoadWarnings: []`.

| Row | Status | Measured Evidence |
| --- | --- | --- |
| **1. IR dry-thrust clamping** | **PASS (Live)** | `F-14A` (`146`, `maxDryStep=3`) forced to AB (`telegraph=4`) with `allowCombatSpeedControl=true` clamped to dry MIL (`telegraph=3`) in `3 s`; speed-locked held AB (`telegraph=4`, `thrustPercent=1.69`) for `20 s`. Workshop `F-35C` (`155`) AB spawn (`786.5 kt`) clamped to `telegraph=2`. `F-22A` (`156`) returned from `EngageAirContact` (`telegraph=4` AB) to `Default` (`telegraph=3` dry MIL, `irAbPlume=0.0`). |
| **2. RCS stealth aspect & bay-door hold** | **PASS (Live)** | Vanilla `S-3A` (`167`, `Bomb Bays`) held `SystemClosed` / `TargetTooFarToOpenSystem` (`maxRangeNm=1.97`). Workshop **`F-35C`** (`155`) detected `isStealthAirframe=true`, `internalBayCount=2` (`BombBay1` ×2, `SystemClosed`). Workshop **`F-22A`** (`156`) detected `isStealthAirframe=true`, `internalBayCount=3`, opened `Main_Bay` right at `Launch` (`35.8 nm`), fired `AIM-120C-5`, and cleanly closed `Main_Bay` (`SystemClosed`, `lastBayOpen=false`). |
| **3. EW standoff & RWR pullback** | **PASS (Live — fixed)** | Fixed runaway `safeDist + 8 nm` pullback ratchet + appended waypoints (`waypointCount=17`). After fix (`safeWez + 10 nm`, `6 s` cooldown, `RemoveWaypoints()`), `TU-16P` (`178`) stabilized in `EwRacetrackOrbit` (`isGroupActiveInRacetrack=true`, `waypointCount=4`, `ewLastShift=1`). |
| **4. AI-only anti-ARM blinking** | **PASS (Live — fixed)** | Switched `DisableNonEssentialAirSearchRadars` to native `unit._obp?._airSearchRadars` (excluding `Targeting` FCRs `Cross_Sword`/`Kite_Screech`; not filtering on `_associatedWeaponSystemParameters` because `ObjectBaseLoader` also adds `AssociatedSearchSensors`) and bounded `_dangerousMissiles` with `IsMissileWithinDefenseEnvelope` (`85 nm` ARM / `25 nm` non-ARM self-defense). In `SPEAR-AI-03B-PreemptionAndBlink.ini` vs `2× AGM-88A` (`#191`, `#194`), non-AAW `Fregat` (`129`) blinked **only** `disabledCount=4` (`["Strut_Pair", "Cross_Sword_Search", "Cross_Sword_Search", "Top_Plate"]`, `activeRadarCount: 14 → 10`) while `Cross Sword` FCRs stayed lit and actively guided `SA-N-9` salvos against `#191`, `A-7E`, and `SH-3H`. `RGM-84C` `#11` `63 nm` away did not suppress blinking, and `Strut_Pair` returned ON inside the `5 s` ON window (`activeRadarCount: 10 → 11` by `t=77.57 s`, zero exceptions). Prior isolated run also confirmed full cycle expiry (`active=false`, `antiArmBlinkStates=0`, `antiArmPool=1`). AAW `Sderzhanny` & player `Spruance` stayed lit (`active=false`). |
| **5. AI ship chaff-seduction wind turn** | **PASS (Live — fixed)** | Fixed missing `_vessel.setRudderAngle(...)` in `ShipChaffSeductionTurn` and added `IsMissileWithinDefenseEnvelope` (`18 nm` max range, `dot > 0.25` beyond `3 nm`). Against `RGM-84C` (`#22`, `windOriginDeg=270°`, `13.5 kt`), `Sderzhanny` (`53`) turned `183.9° → 233.7°` toward `267.3°`, **fired both `Mk_36_SRBOC` launchers (`35 → 34`, `reloadTimeSec=60 s`)**, and exited cleanly to `Default` (`courseCommandType=""`). Against `#26`, re-entered cleanly (`chaffTriggeredForMissileId=26`, turned to `257.9°` vs `272.3°`). **`TorpedoEvasion` preemption (live):** `Sderzhanny` (`83`) entered `ShipChaffSeductionTurn` vs `RGM-84C` (`#11`) then cleanly switched to `TorpedoEvasion` (`inChaffTurnState=false`, `courseCommandType=""`, `24.5 kt`) after `Spruance #2` fired `Mk 46 Mod 5` (`2.1 nm` South). **`AvoidingCollision` tie preemption (live):** `Sderzhanny` (`94`) stayed in `AvoidingCollision` (`inChaffTurnState=false`, `courseCommandType=""`) with `Spruance #2` `0.45 nm` ahead despite active `RGM-84C` `#11`. **Datalink range-filter regression (live):** before fix `Fregat` (`118`) entered `ShipChaffSeductionTurn` for `#11` `63 nm` away; after fix `Fregat` (`129`) stayed `Default` (`inChaffTurnState=false`, `entryFirstSeen=0`). |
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
4. **AI-only anti-ARM blinking:**
   - Fire `AGM-88A` from Blue `usn_a-7e` at Red `wp_bpk_udaloy` (non-AAW picket) with no AShM inbound: once identified as ARM, verify Udaloy blinks its air-search radar OFF/ON (~12 s / 5 s) and re-energizes afterward.
   - Fire `AGM-88A` or Harpoon/AShM at Red `wp_bpk_kashin_mod` (AAW) or alongside an AShM against Udaloy: verify radars stay lit while defending against AShMs/AAW threats.
5. **AI ship chaff-seduction wind turn (`ShipChaffTurnPatch`):**
   - Fire a Harpoon/RF missile at Red `wp_bpk_udaloy` with Wind FROM West (`W`): verify Udaloy executes a broadside turn biased across the seeker LOS (`CourseCommand` / `Heading`), deploys chaff honoring `SoftKillReadyAfter` and reload cooldown, and restores prior course afterward.
   - Confirm it yields to `PerformingAirOps`, `TorpedoEvasion`, and `AvoidingCollision`.
6. **Helicopter NOE/flare missile evasion (`HeloMissileEvasionPatch`):**
   - Engage Blue `usn_sh-3h` and Red `wp_ka-27` with SAM/AAM: verify both drop to safe NOE floor (`>= 15 m` sea / `>= 25 m` above terrain peak), execute a hard lateral break turn, fire suitable chaff/flares honoring `SoftKillReadyAfter` & `WeaponStatus.Hold`, and restore prior altitude/command when the threat clears.
   - Override `usn_sh-3h` manually (`_playerCommandOverride`) and verify evasion yields immediately.
