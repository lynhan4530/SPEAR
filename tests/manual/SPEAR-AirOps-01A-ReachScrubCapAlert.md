# Manual QA Guide — SPEAR.AirOps (Issue #118)

**Mission:** `tests/manual/SPEAR-AirOps-01A-ReachScrubCapAlert.ini`  
**Scope:** Pillar scaffold, dynamic strike reach (+ 1-leg egress tanker extension & embarked tanker launch), honest SAM tiering (`10 nmi` PointDefense cutoff, ARM-vs-SAM viability, AShM conservation, suicide scrub, dynamic cooldowns), mission-scripted preservation, global `_launchCount` counting fix, honest `MaintainAirDefence` Alert-5 scrambles & reserves, and 2/4-ship strike/CAP sections with safe wingman pairing.

## Test Setup

- **Blue (`Taskforce1`, Player):**
  - `usn_cg_bunker_hill` (Aegis `HeavyAreaSam` — `usn_rim-66h`)
  - `usn_ff_knox` (point-defense / gun target)
  - `usn_cv_forrestal_75` (player-controlled carrier — must remain completely manual)
  - `2x usn_f-14a` (`AirToAir`) inbound toward Red to trigger Alert-5 intercept scramble
  - `1x usn_e-2c` (`AEW`)
- **Red (`Taskforce2`, Hostile AI):**
  - `wp_cv_orel` (24 `wp_mig-23a`, 12 `wp_taifun`, 4 `wp_taifun_ew`, 4 `wp_p-42_rldn`, `NumberOfLaunchPoints=8`)
  - `wp_takr_kiev` (16 `wp_yak-38`, short-legged non-standoff jets)

## Checklist

| # | Check | Expected Behavior | Status |
| --- | --- | --- | --- |
| 1 | Pillar toggle & status | `F10 -> SPEAR` shows `AirOps` toggle (`Enabled = true`) with status `Built-in active`. Log shows `[SPEAR] [AirOps] Built-in active` with `0` patch errors. | Pending |
| 2 | Dynamic strike reach (`> 300 nmi`) | Red `wp_cv_orel` evaluates range to Blue `usn_cg_bunker_hill` (~`335 nmi`) using native `FuelPlanning.CombatRadiusKm * 0.85 + standoff` instead of vanilla's hardcoded `300 nmi` cap. Log shows either organic reach or tanker-extended strike with embarked tanker prioritized if needed. | Pending |
| 3 | Honest SAM tiering & suicide scrub | Short-legged / bomb-only `wp_takr_kiev` (`wp_yak-38`) scrubs strike against intact `usn_cg_bunker_hill` (`HeavyAreaSam`) with log `[AirOps] ... scrubbed strike ...` and schedules `120–180 s` re-evaluation (not `2400 s`). Undefended / `PointDefense` (`<= 10 nmi`) target (`usn_ff_knox`) selects `Bomb` to conserve AShMs when viable. | Pending |
| 4 | 2-ship CAP sections & zero orphaned wingmen | Red `wp_cv_orel` launches 2-ship CAP sections (`_launchCount = 2`). Both Lead and Wingman receive paired `StationRole.CAP` carrier stations at `~0.75 nmi` lateral offset and the **exact same altitude** (no orphaned wingman hovering over the carrier, no alternating `15,000 ft` split). | Pending |
| 5 | Alert-5 reserve protection & 5-min scramble | Red `wp_cv_orel` holds `Alert5Quota = 4` (`24` fighters) protected from routine CAP and `SPEAR.AI` escorts. When the inbound `2x usn_f-14a` enter Red's defense zone (honest `PlottingTable` kinematics), Alert-5 unlocks, scrambles 2-ship Intercept with `<= 300 s` ready-up, prioritizes the deck queue, and starts replenishment timer (`1200–1800 s` scaled by `FlightDeckTimingsMode`). | Pending |
| 6 | Multi-ship strike sections & cloned `LaunchTaskParameters` | Dynamic AI strikes group identical ready aircraft into 2-ship (`<= 2` launch points) or 4-ship (`> 2` launch points, `>= 4` ready) tasks with zero shared mutable `LaunchTaskParameters` corruption. Escorts stay strictly outside the bomber `Vic`. | Pending |
| 7 | Player carrier untouched | `usn_cv_forrestal_75` does NOT auto-plan AI strikes, does NOT lock Alert-5 reserves, and accepts manual player flight-deck orders normally (while still benefiting from global `_launchCount` counting accuracy). | Pending |
| 8 | QA probe & clean reload | Calling `invoke_mod_probe` with `get_airops_report` returns valid JSON (`active: true`, tracked airbases, `alert5Quota`, `readyAlert5`, `scrubCount`). Reloading the mission resets state cleanly with zero exceptions. | Pending |
