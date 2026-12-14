# Auto-EW Crew manual verification

Open **Single Missions → SPEAR EW 06 - Auto-EW Crew & AI Doctrine**. This 100% base-game [manual fixture](../../tests/manual/SPEAR-EW-AutoCrew-01.ini) uses the Gulf of Sidra map (`1989`) with zero Workshop dependencies. For the optional Compass Call sub-checks (`AE-04` C2 slowdown and `AE-07` pure `C2Attack` band retention), use [SPEAR-EW-CompassCall-01-C2Attack.ini](../../tests/manual/SPEAR-EW-CompassCall-01-C2Attack.ini).

## Setup

1. Install the local package from `dist/SPEAR` and copy [SPEAR-EW-AutoCrew-01.ini](../../tests/manual/SPEAR-EW-AutoCrew-01.ini) to `Sea Power/Sea Power_Data/StreamingAssets/user/missions/`.
2. Disable standalone **Sea Power Dynamic EW** (`DynamicEwMod`) in the mod list and restart Sea Power. Check `BepInEx/LogOutput.log` for `[EW] Built-in active`.
3. Keep the mission clock at `1×–2×`. Open **Radio Routine → Electronic Warfare** and **Ctrl+Shift+F12** (or **F10 → Dynamic EW**) to inspect live Auto-EW counters, unit countdowns, and locks. Use F10 **©** to issue Red orders when stepping through each test. Allow a full [review interval](EPIC_2_AUTO_EW_CREW.md#simulation-rules) before scoring. All cases start with a **clear Blue plot at `t = 0`** (all aircraft begin at `400 ft` below horizon, separated `48–98 nm` from Red).

## Fixture Roster

| Side | Group / Unit | Skill | Role in Test Sheet |
|---|---|---|---|
| **Blue** | `Blue SAG`: `Ticonderoga` (`usn_cg_ticonderoga`) | `Ultra` (Tier 4 · 14 s / 4 s) | Eligible (`SPY-1A` PESA + `SLQ-32(V)3`); fast cadence, Posture, Focus Band, Shot Caller, Surge |
| **Blue** | `Blue SAG`: `Bunker Hill` (`usn_cg_bunker_hill`) | `Green` (Tier 0 · 30 s / 8 s) | Eligible (`SPY-1A` + `SLQ-32(V)3`); slow cadence comparison (`AE-04`) + `Apply Grp` + Shot Caller |
| **Blue** | `Blue SAG`: `Knox` (`usn_ff_knox`) | `Trained` | **Ineligible** control ship (mechanical radars only, no offensive/universal jammer) — `AE-01`, `AE-02` |
| **Blue** | `Prowler Flight`: `EA-6B` #1 & #2 (`usn_ea-6b`, `EW`) | `Veterans` / `Trained` | `TacticalFighterBus` + `3× AN/ALQ-99` + `AN/APQ-148` nose radar — Pod Strategy, Quiet Jamming, Shot Caller, Surge |
| **Blue** | `F/A-18A` (`usn_fa-18a`, `SEAD`) | `Trained` | Friendly escorted strike/SEAD (`AGM-88A`) inside Prowler bubble (`AE-08`, `AE-10`) and Part A overlap vs `SA-10` (`AE-06`) |
| **Red** | `Red SAG`: `Slava` (`wp_rkr_slava`) + `Udaloy` (`wp_bpk_udaloy`) | `Trained` | AI Auto-EW default ON & Fleet-Policy isolation (`AE-01`); `SS-N-12` RF salvo via F10 **©** (`AE-07`, `AE-10`) |
| **Red** | `Tu-16P` (`wp_tu-16p`, `EW`) | `Veterans` | Climb to `26,000 ft` & jam `Ticonderoga` via F10 **©** for `>= 25%` loss → `Burn-Through` (`AE-05`) |
| **Red** | `Su-24M` (`wp_su-24m`, `SEAD`) | `Trained` | Climb & fire `AS-11` ARM at `Ticonderoga` via F10 **©** for urgent `Burn-Through` → `Balanced` (`AE-06`) |
| **Red** | `MiG-23MLD` (`wp_mig-23mld`, `AirToAir`) | `Trained` | Positioned `~90°` South of East jam corridor: climb for off-axis `Burn-Through` step-down (`AE-05`) or vector `<= 15 nm` of Prowlers for Quiet Jamming restore (`AE-08`) |
| **Red** | `SA-8` (`wp_sa-8_launcher`) & `SA-10` (`wp_sam_site_sa-10`) | `Trained` / `Veterans` | Two land SAM bearings `~29°` apart (`AE-08` `Auto Split` vs `Full Corridor`); `SA-10` (`Flap Lid` PESA) tests Part A + Part B coexistence (`AE-06`) |

## Manual Test Table

| Case | Action | Expected evidence | Actual / pass / fail |
|---|---|---|---|
| AE-01 | At `t = 0`, select `Ticonderoga`, `Bunker Hill`, and `Knox`. Change all three Fleet Default Policy buttons. Select Red `Slava` via F10 (`Ctrl+Shift+F12`). | `Ticonderoga` and `Bunker Hill` show `Auto-EW: OFF`. `Knox` has no `Auto-EW` toggle. Red `Slava` has AI Auto-EW active automatically and does not inherit Blue's Fleet Policy bar. | |
| AE-02 | Enable `Auto-EW: ON` on `Ticonderoga`, hover over the button, then click `Apply Grp`. Repeat with `OFF`. | Amber `Auto-EW: ON`, ticking countdown, and last action display cleanly without clipping or new scrollbars. `Bunker Hill` toggles with `Apply Grp`; `Knox` is untouched. | |
| AE-03 | With `Auto-EW: ON` on `Ticonderoga` and `EA-6B` #1, manually click Posture, Mode/Focus, Pod Strategy, Surge (tab & HUD), and toggle `AN/APQ-148` in Sensors. Test `Unlock`, `Reset to Fleet Policy`, and `OFF → ON`. | Only clicked controls lock (Mode & Focus share one lock). `Unlock` appears and clears locks; `Reset to Fleet Policy` and `OFF → ON` also release locks cleanly. | |
| AE-04 | Enable `Auto-EW: ON` on `Ticonderoga` (`Ultra`) and `Bunker Hill` (`Green`). Pause and resume. *(Optional: test C2 slowdown in `SPEAR-EW-CompassCall-01-C2Attack.ini`.)* | Countdown freezes on pause. `Ticonderoga` reviews much sooner (`~14 s`) than `Bunker Hill` (`~30 s`). Under C2 attack, `C2 slowed` flag appears and remaining wait grows. | |
| AE-05 | At `t = 0` (clear plot), let `Ticonderoga` complete a review (`Stealth`). Climb `EA-6B` #1 to `24,000 ft` so ELINT populates Red contacts (`Balanced`). Via F10 **©**, climb `Tu-16P` to `26,000 ft` and jam `Ticonderoga` (`Burn-Through`). Climb `MiG-23MLD` South (`>= 45°` off-axis). | `Ticonderoga` transitions `Stealth` → `Balanced` → `Burn-Through`, then drops back to `Balanced` when off-axis `MiG-23MLD` is detected inside radar range. | |
| AE-06 | While `Ticonderoga` is in `Burn-Through`, fire Red `Su-24M` `AS-11` ARM at it via F10 **©**. Also fire Blue `F/A-18A` `AGM-88A` at Red `SA-10`. | Unidentified closing ARM cues trigger urgent `Balanced` step-down (`~4 s`) without hidden peeking. Red `SA-10` obeys Part A Counter-ARM dark/warm-up phases without Part B re-enabling radars. | |
| AE-07 | With Blue SAG Shot Caller active and `SLQ-32` jamming Red `Slava`, fire Red `Slava` `SS-N-12` salvo at Blue SAG via F10 **©**; watch ranges `25`, `15`, and `12 nm`, then let salvo clear. *(Optional: check pure `C2Attack` in `SPEAR-EW-CompassCall-01-C2Attack.ini`.)* | Solo jammer shifts to `Spot / Seekers` at `<= 25 nm`. Shot Caller-assigned consort yields until `<= 12 nm`, overrides to `Seekers`, then hands back once clear. Pure `C2Attack` retains its bands. | |
| AE-08 | Enable `Auto-EW: ON` on `EA-6B` #1 (turn `AN/APQ-148` ON first). Watch idle (`Eco Loiter`), then jam Red `SA-8`/`SA-10` with `F/A-18A` nearby (`Full Corridor` / `Auto Split` across 2 SAM bearings). Vector `MiG-23MLD` inside `15 nm`, then cease jamming. | `Eco Loiter`, `Full Corridor`, and `Auto Split` engage as expected. `AN/APQ-148` silences automatically while jamming (`Quiet Jamming`) and restores when `MiG-23MLD` closes `<= 15 nm` or jamming ceases. | |
| AE-09 | Repeat Quiet Jamming on `EA-6B` #1 with `AN/APQ-148` starting OFF, after manually locking `QuietJamming`, and after enabling strict `EMCON`. | Never turns ON a radar that started OFF, never overrides manual radar lock, never breaks EMCON, and crew sensor toggles do not create false player locks. | |
| AE-10 | Observe Jammer Surge on `Ticonderoga` / `EA-6B` during inbound `SS-N-12` salvo or `SA-10` strike escort (`<= 40%` start, hold `40–85%`, early cutoff at `85%`). Destroy a unit and reload the mission. | Surge starts only when radiating with threat/escort need, cuts off cleanly at `85%` heat before overheat lockout, and counters/locks reset cleanly on destroy and mission reload. | |
