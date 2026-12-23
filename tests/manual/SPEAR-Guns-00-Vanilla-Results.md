# Guns and CIWS · Vanilla screening results

**23 December 2026 · First ten cases · SPEAR unrun.** This was the first comparison pass at 1×. Two checks passed in this screen, one produced a measured reload interval and seven remain partly or fully inconclusive. Confirm any proposed correction in independent repeats under the [verification plan](../../docs/internal/Guns/PHASE_0_VERIFICATION_PLAN.md). The [mission guide](SPEAR-Guns-00-First-Review.md) has the controls and the [full sheet](SPEAR-Guns-00-Verification.md) retains the other 27 cases.

## What we learned

- **The Mk 45 paused for a minute after 20 rounds.** It also continued past the scripted salvo value of 30. We observed 60 rounds before ending the exercise.
- **The short-burst question remains open.** One 0.48 s opportunity reduced inventory by 10 rounds. Four 0.12 s opportunities made no change. Full-speed fire throughout 0.48 s would give 24 rounds. We could not measure actual firing duration.
- **Keep the Udaloy arcs.** Both port guns visibly fired on one beam contact and the aft gun alone was visible firing close to the stern. Both Bass Tilt radars reported on and operable. The bridge cannot tell which radar supported a specific firing mount at each instant.
- **Pause checks were stable.** The clock, physics tick and ammunition held while paused during firing and in a gap between bursts. The barrel timer itself was unavailable.

## Run log

The aircraft scenarios used a stationary defender on Free with unarmed Il-38 contacts on Hold. Distances and bearings come from the reported positions. Times below are samples of the first count change, relative to the previous paused mission end when available. Allow for sampling, loading and trigger scheduling. The bridge clock accumulates across mission loads. It does not reset to zero on every reload.

| File and run | Observation | Interpretation |
| --- | --- | --- |
| 01 quiet | 30.010 s elapsed, zero events, all eight ammo rows unchanged. Reload matched all eight rows, including 1,978 loaded 20 mm and 40 ready 127 mm. | Q01 passed this screen. |
| 02 qualification | Port flash at about 1.06 nm, 1,978 → 1,898 loaded. A transient connection error led to a pause at 2.23 nm before firing. Resumed and settled for over 33 s after the final change. | Q02 identified the gun and inventory change. The QA interface cannot open the Weapon Report. |
| 02 uninterrupted engagement | 1,978 → 1,828. Fifteen measured drops of 10 over 3.46 s from first to last change. Only the 20 mm count fell. | A01 measured expenditure. Active firing duration, burst boundaries and last fractional rounds remain unknown. |
| 02 pause during fire | 1,968 loaded at both readings, tick 18,731 at 314.223 s. Ended at 1,778 loaded. | B01 resumed firing. Both pause checks waited at least 10 real seconds. |
| 03 mixed windows | 1,978 → 1,968. First observed drop near 39.24 s in the longer scheduled window. | A02 has no independent proof of a discharge during the short window. |
| 04 continuous | 1,978 → 1,968. First drop near 38.38 s. | A03 control. No change in shared reserve. |
| 05 interrupted | 1,978 → 1,978 after four short opportunities. All three timed runs had zero combat log entries, including the two with observed deductions. | An empty event log cannot establish zero fire. |
| 06 pause between bursts | 1,778 at both readings, tick 36,204 at 606.957 s. Ended at 1,543. | B01 resumed and engaged additional contacts. Cooling state unconfirmed. |
| 06 uninterrupted engagement | 1,978 → 1,616. Both runs had engagement orders against all three contacts. | Different engagement lengths and later changes of side prevent attributing the difference to pause. |
| 07 beam | 8,000 → 7,830. First sampled decrease 36 at −90°. Both port mounts flashed together. | D01 two guns on one contact. |
| 08 near stern | 8,000 → 7,826. First sampled decrease 16 at −165°. Aft port gun flashed. | D01 matches the wider arc. The longer engagement shows why totals alone are misleading. |
| 09 two on port | 8,000 → 7,658. The tasks for the two tracks were logged four seconds apart. | D02 both targets destroyed. A task timestamp cannot establish a mount assignment. |
| 10 staggered | 8,000 → 7,689. The tasks were logged twelve seconds apart. | D02 both targets destroyed. Neither run establishes concurrent radar support for distinct targets. |
| 11 Udaloy | 8,000 → 7,410. First change 72 rounds. | D03 simultaneous opposing streams visible. |
| 12 Ticonderoga | 1,978 → 1,636. First change 20 rounds. | D03 port and starboard flashes together. |
| 13 Bunker Hill | 3,100 → 2,538. First change 15 rounds. | D03 both targets destroyed. Check the timing evidence below. |
| 13 fresh repeat | 3,100 → 2,576. First change 31 rounds. Both targets destroyed again. | The first drop varied. Neither run resolves exact overlap by mount. |
| 14 Mk 45 | 1,200 → 1,140 observed. One explicit salvo value of 30 against Boris Chilikin, stationary at 4 nm. No further order issued. | G01 forward gun flash and 60 single-round deductions. The observation stopped after the third group of 20. |

## Phalanx Block 0 and the 10-round result

**Follow-up from the [decompiled game code](../../docs/internal/Guns/CIWS_AMMUNITION_ACCOUNTING.md).** The volley counter can advance without an equivalent ammunition deduction. The game uses a constant rate once firing starts. The earlier observations cannot identify the exact number of uncharged rounds in these missions.

**One mount firing continuously at full speed would fire about 24 rounds in 0.48 seconds.** [US GAO report NSIAD-00-149, Appendix II, p. 38](https://tile.loc.gov/storage-services/master/gdc/gdcebookspublic/20/23/71/00/10/2023710010/2023710010.pdf#page=40) gives Block 0 a cyclic rate of 3,000 rounds per minute. Stock `original/systems/weapons.ini` sets `[MK15]` to the same rate. That gives 3,000 ÷ 60 = 50 rounds per second. Ten rounds correspond to 0.20 seconds at that rate.

| Mission | Scheduled time as hostile | Rounds if firing at full speed throughout | Observed inventory decrease |
| --- | --- | ---: | ---: |
| 03 mixed | 0.12 s + 0.36 s | 6 + 18 = 24 | 10 |
| 04 continuous | 0.48 s | 24 | 10 |
| 05 interrupted | 4 × 0.12 s | 4 × 6 = 24 | 0 |

**Why the counts can differ.** The scenario controls how long the contact is hostile. Aiming or reacquiring it can consume part of that time. Real hardware also needs time to accelerate from rest. [NavWeaps, Gun Characteristics, note 3](https://www.navweaps.com/Weapons/WNUS_Phalanx.php) reports up to half a second for Block 0 to reach full speed. The exact number fired from rest requires a firing profile. Vanilla applies the full configured rate from the first firing step.

**What the game recorded.** In mission 04 the last unchanged sample was near 38.29 s and the first lower sample near 38.38 s. Loaded rounds went from 1,978 to 1,968 and stayed there. These observations bracket an inventory update. They do not establish when firing began or ended.

In the matched `Seapower/WeaponSystemCIWS.cs`, `OnFixedUpdate` (2064–2124) advances the volley count each firing step. It normally deducts whole rounds from inventory and updates the report together once more than 0.20 s has elapsed. `StartFire` resets that timer and `StopFire` has no general final deduction (2227–2302). The special handling for a configured burst under 0.20 s does not apply to the stock 1.0 s setting. One 10-round deduction is consistent with one such update. It cannot tell us whether the gun fired for only part of the window or whether some firing went uncounted.

**Decision for A02 and A03.** Keep both inconclusive. In a repeat, independently measure the mount's active firing steps and compare their accumulated duration with the settled inventory change. Match the active durations across runs before comparing interruptions. Only count 14 rounds as missing if independent evidence confirms 0.48 s of full-rate fire and the final inventory still shows just 10 rounds deducted.

## The Mk 45 gap

The forward gun fired about once every **3.01 seconds** between ordinary neighboring shots in the 16–25 sample. Shot 21 followed shot 20 by **59.94 seconds**. The shot 40 to 41 gap was **60.18 seconds**. These are first-observed magazine changes in simulation seconds, accurate to the sampling interval. The gaps are consistent with a one-minute reload. The bridge did not display the countdown.

| Shot | Session seconds | Seconds since preceding shot | Magazine remaining |
| --- | --- | --- | --- |
| 16 | 1521.867 | 3.001 | 1184 |
| 17 | 1524.937 | 3.070 | 1183 |
| 18 | 1527.948 | 3.011 | 1182 |
| 19 | 1530.983 | 3.035 | 1181 |
| 20 | 1533.992 | 3.009 | 1180 |
| 21 | 1593.932 | 59.940 | 1179 |
| 22 | 1596.864 | 2.932 | 1178 |
| 23 | 1599.866 | 3.002 | 1177 |
| 24 | 1602.926 | 3.060 | 1176 |
| 25 | 1605.903 | 2.977 | 1175 |

The ready count across both guns went from 40 to 20 by shot 20 and back to 39 at shot 21. The target remained present. The log included 58 hit entries across the 60 observed shots. The event log recorded one explicit 127 mm task with `salvo = 30` and `auto = False`. We continued through the next reload after seeing the count go beyond 30. The scenario parameter did not impose a 30-round ceiling. The matched game code passes the parameter into the task in `Trigger.cs` lines 4549–4553. In `ObjectBase.cs` lines 4468–4478 gun systems skip the branch that decrements the requested shot count for subsequent task processing. Keep this observation specific to a scripted gun engagement. A separate check would be needed for player menu orders.

## Opposite-side timing

All three ships destroyed both aircraft before they crossed. Udaloy and Ticonderoga showed opposing fire in one frame. Bunker Hill’s two task messages were four seconds apart in the first run. Its initial 15-round change became 31 in the repeat. A count sampled across both mounts cannot separate simultaneous fire from staggered deductions. Task messages also appeared eight seconds apart on Ticonderoga despite simultaneous visible fire. Keep Bunker Hill overlap open.

## How to read the evidence

- The installed assembly, stock weapon table and sensor table matched the [discovery hashes](../../docs/internal/Guns/GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits). All 14 user files matched their sources. The saved settings had both OODA loops on Full and developer mode off. Side bonuses were not independently observable.
- We temporarily disabled all 130 active entries. Sea Power QA reported only Test Bridge 0.1.0 and inactive Keel stub 1.0.0 in process 15444. The initial automatic load waited for disabled Keel. Direct QA mission loads succeeded from the main menu. BepInEx reported an unavailable Unity log writer. The final check confirmed the same two plugins and zero patch errors. The QA process was closed and the original settings restored with a matching SHA-256 hash.
- Fresh loads began paused after approximately 2–3 simulation seconds. For some missions a 1× approach ended in a brief pause before observation. Uninterrupted means the engagement itself had no deliberate pauses. Each scenario ended paused. The pass covered the first ten questions once with the listed controls. It does not qualify as a three-repeat release decision.
- The bridge sums counts by ammunition ID, including the same shared reserve for each launcher. Ticonderoga displayed 20,000 rounds while the bridge showed 1,978 loaded and 36,044 in magazines. Counting the reserve once gives 1,978 + 18,022 = 20,000. We used loaded changes with stable reserves for CIWS and magazine changes alone for Mk 45. Tracers show direction only.
- Preserve existing behavior pending stronger evidence. The next comparison should keep the same files, game build, timing and settings and identify the SPEAR build separately. Prioritize independent measurement of short-burst firing, the native weapon report and per-mount director support.
- The local QA archive is named `20261223_guns_vanilla_15444` under Documents/SPEAR-QA. It contains change samples, final states, native events and screenshot metadata. The QA tool rotates older runs. We preserved 19 of 50 indexed screenshots before the next session. Earlier images including the first Udaloy arc checks were reviewed live but have expired. The 02 qualification run spans `q2` and `q2b`. The three portions of one continuous Mk 45 order are `g14`, `g14extra` and `g14end`, with pauses between observations after shots 40 and 56.
