# Manual QA: SPEAR AI 03B — Signature Discipline, EW Standoff/Anti-ARM, Ship Chaff Turn & Helo Evasion

**Mission file:** `SPEAR-AI-03B-SignatureEwShipHelo.ini` (vanilla-only)
**Issue:** [#94](https://github.com/lynhan4530/SPEAR/issues/94) (Wave 3B)
**Target build:** Sea Power `[stable]` (`0.9.3-261216b+`)

## Verified Vanilla Roster
- **Blue (Player):** `usn_cg_ticonderoga` (AAW), `usn_dd_spruance` (ASW/ASuW picket, Mk 36 SRBOC), `usn_f-14a` (`AirToAir`, spawned at `Telegraph=4`), `usn_a-7e` (`SEADAdvanced`, AGM-88A), `usn_sh-3h` (`ASW`, `US_AIR_CHAFF_DISP`), `usn_e-2c` (`AEW`).
- **Red (Hostile AI):** `wp_bpk_kashin_mod` (AAW), `wp_bpk_udaloy` (ASW/ASuW picket, Mk 36 SRBOC), `wp_tu-16p` (`EW`), `wp_su-24m` (`SEAD`), `wp_ka-27` (`ASW`, `WP_AIR_CHAFF_DISP`).
- **Environment:** SeaState `4`, Wind FROM **West (`W`)** (blowing East for strong cross-LOS chaff drift test).

## Test Checklist
1. **IR dry-thrust clamping (`SignatureDisciplinePatch`):**
   - Spawned `usn_f-14a` starts at `Telegraph=4` on transit/CAP; verify `_telegraph` clamps to `<= MaxDryStep` (`<= 3`) during CAP/patrol/loiter/AEW (`usn_e-2c`) when not manually speed-locked.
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
