# Guns and CIWS · Phase 0 test sheet

**[Vanilla screening results · 23 December 2026](SPEAR-Guns-00-Vanilla-Results.md)** · First ten attempted. SPEAR remains unrun. The [first ten cases](SPEAR-Guns-00-First-Review.md) have 14 mission files. The other cases are proposed scenarios. Use the [verification plan](../../docs/internal/Guns/PHASE_0_VERIFICATION_PLAN.md) for repeat counts, evidence rules and release decisions. [Discovery gap register](../../docs/internal/Guns/GUNS_DISCOVERY_AND_ANALYSIS.md#gap-register)

**First review** — Q01, Q02, A01, A02, A03, B01, D01, D02, D03 and G01. The first two qualify the setup. Keep a separate row in the run log for every trial, including failed setups. The status columns below summarize vanilla (V) and the current SPEAR build (S).

**Status** — NR unrun · P pass · F fail · M measured · I inconclusive · B blocked. Rows marked **measure** have no prescribed numeric outcome. Rows marked **trace** need evidence beyond the visible outcome to settle their central question. If that evidence is missing, retain any useful observation and mark the question I or B. For a row with several conditions, record each separately and never give a blanket pass if a condition is unresolved.

## Setup cards

All examples use original content. The cards give general starting points. For the first ten cases use the mission-specific routes, scripted target eligibility and controls in the [first review guide](SPEAR-Guns-00-First-Review.md). Confirm the loaded variant, line of sight, actual arcs and permissions. Use a stationary ship heading north. Bearings below are relative to its bow, port negative and starboard positive. Distances are nautical miles unless marked otherwise.

| Card | Proposed setup | Check before counting |
| --- | --- | --- |
| Air | One hostile `wp_il-38` or `usn_p-3c` with no attack orders. Start 5 nm off the selected beam at 500 ft and 200 kt. Fly level toward the beam and turn away after the measurement. For sustained passes use a parallel leg inside the observed opening range. | Confirm the actual speed and altitude are maintained. Use the same aircraft for a matched pair. Verify an eligible track and which mounts bear. No opposing fire or other defenders. |
| Inbound | A hostile `usn_dd_spruance` with `usn_rgm-84a` at 12 nm on the chosen beam. Order one launch at the defender after settling. Reset for every single-inbound trial. Add a second shooter only for explicitly paired cases. | Verify the actual ammunition ID and target. Reject a malfunction, decoy, SAM or other defender's action before the test window. A launch order alone does not establish an inbound. Same-nationality opposing sides are synthetic test fixtures. |
| Surface | A stationary opposing `wp_vt_boris_chilikin` test ship. Start at 0.5 nm for short-range gun checks or 4 nm for conventional gunnery. Use a fresh undamaged target each trial. Add a separately identified target only for switching. | Verify the order is accepted for the selected weapon. Abort the affected timing comparison on loss, sinking, maneuver, depleted reserve or interruption by another weapon. Never infer aircraft-defense behavior from surface mode. |
| Director | Use two Air contacts on different headings, timed to overlap inside the observed engagement window. On Udaloy use −90° and −60° for overlap, −165° for the wider port arc alone, and +90° as an independent side. | Confirm bearings **at firing time** and record actual target IDs. Try separate explicit tasks if supported, recorded separately from automatic selection. Both guns picking the nearer contact does not test channel enforcement. |
| Feed | Use Surface at 4 nm, +30° for Ticonderoga's forward gun alone, +90° for Perry. Order enough rounds to cross the ready-load boundary. Maintain an authorized target and reserve beyond the next shot. | Confirm the other gun never fires. If the order size is capped, record every re-order gap and exclude an interval containing one. A target lost before the boundary makes the trial invalid. |

For automatic defense confirm the intended hostile classification and weapons permissions. Keep defensive systems that could interfere inactive where independently possible. For a deliberate firing order use the selected ammo and record acceptance. If isolation or a required state cannot be achieved, do not change stock data to force it.

### Equipment key

Numbers after WS refer to the ship file's WeaponSystem sections. The numbers identify the planned fit. Verify them again after loading.

| Ship ID under original/vessels | Test equipment and controls |
| --- | --- |
| `usn_cg_ticonderoga` | WS9/10 Mk 15 Block 0, 989 ready each, 3,000 rpm, common reserve. WS7/8 Mk 45, 20 ready each, separate magazines. |
| `usn_cg_bunker_hill` | WS9/10 Mk 15 Block 1, 1,550 ready each, 4,500 rpm. Both Phalanx examples use `usn_cal_20mm_apds`. |
| `wp_bpk_udaloy` | WS10/11 port share sensor 14, WS12/13 starboard share 15. Each Bass Tilt has one authored target channel. AK-630 uses onboard `wp_cal_30mm`. |
| `wp_bpk_kara` | WS14–17 AK-630 draw from a common magazine with the same `wp_cal_30mm`. |
| `wp_bpk_kanin` | WS9/10 starboard and WS11/12 port AK-230 pairs use Drum Tilt 8 and 7 respectively. |
| `rn_ddg_bristol` | WS4/5 Oerlikon 20 mm use sensor 1, Optics. Light-gun control with 60 loaded and a 5 s authored reload. |
| `usn_ffg_oliver_hazard_perry` | WS4 Mk 75 has 80 ready and sensors 8/5. Mk 13 references 4/5. Confirm active launcher variant and missile. |
| `wp_mpk_grisha3` | WS6 AK-725 with timed `wp_cal_57mm` and WS7 AK-630 share sensor 6. Isolate the gun for fuze testing. |
| `plan_pt_shanghai2` | WS2/3 Type 61 guns share `wp_cal_37mm`. Verify default impact mode. Separate the 25 mm CIWS. |

## Q · Qualify the run

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| Q01 · Quiet state | Start paused, record the build, options, fit and initial stores. Observe 30 mission seconds with no contact. Restart once. | Ticonderoga, 1×, no orders. Repeat the fit check for every ship substitution. | Stable inventory after initialization, no fire or active target and repeatable starting conditions. Explain any variant difference before proceeding. | P · 30.01 s stable, reload matched | NR |
| Q02 · Evidence check | Use Air at −90°. Capture before, firing, stopped and settled states. Open Pause menu → Weapon Report → By Combat Units. Compare the unit's Fired row with the weapon status and loaded rounds. | Only WS9 participates. Identify whether independent firing duration and separate reserve counts are available. | A firing mount, time window and matching ammunition row can be identified. Record missing fields explicitly. A successful report check alone cannot pass A02. | I · port flash, 80 spent, report unavailable | NR |

## A · Discharge, burst and cooling · G1

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| A01 · Normal burst | Repeat Q02 with a sustained eligible pass. Capture the firing intervals, normal burst end, loaded and reserve counts and report delta. | Mk 15 Block 0, full stores. Exclude target loss before a normal end. | Compare observed discharge time at 50 rounds/s against the actual debit. Report and physical loss agree within their respective observation bounds. Distinguish a firing window from a full volley. | I · 150 spent, active time unknown | NR |
| A02 · Interrupted burst · trace | Collect early target-loss or arc-exit events. Measure from first firing step to stop. Seek one burst clearly shorter than 0.2 s and one clearly longer. Record any debit inside each burst and the remaining tail separately. Repeat with a restart. | Same Mk 15 and supply. Exclude intervals whose measurement error crosses the boundary. No requirement to time a manual click to a fraction of a second. | Every independently supported discharge is accounted for after settling. Record a short interval with no debit, check for a later debit and preserve the timing bounds. Missing timing makes this inconclusive. | I · 10 spent, short shot unconfirmed | NR |
| A03 · Repeated stops · trace | Pair a longer burst with several interrupted bursts adding to the same active time within measured precision. Start fresh for each arm. Track cumulative differences after each restart. | Same mount, fire mode and starting state. Keep the reserve adequate. Match actual active duration, excluding cooling. | No repeatable growing shortfall with additional stops beyond rounding and timing uncertainty. Report the difference in rounds and number of interruptions. | I · 10 vs 0, firing time unmatched | NR |
| A04 · Higher rate | Repeat A01–A03 on Bunker Hill. Confirm the loaded variant before comparing. | Block 1, 75 rounds/s. Use its own continuous control. | Account at the correct rate and load. Identify whether any discrepancy changes with rate. Do not compare kill rates between hulls here. | NR | NR |
| A05 · Full and partial cooldown | Keep an Air target eligible through a full volley if possible. Repeat with an interrupted volley and another eligible contact. Record status and earliest resumption. | Mk 15 Block 0 then Block 1. Authored limits 250 and 375 rounds respectively, both with 10 s full cooling. | Check the cooling state against the observed fraction of a volley. Time from native cooling onset, allowing for end detection. No early discharge while cooling. Record other reasons for later resumption. | NR | NR |
| A06 · Ranging to volley | Follow an inbound Air contact on Udaloy from outside to inside the 1,600 m authored volley band. Repeat on Kanin. | A valid tracked air target. Identify one mount's status separately. | Look for AK-630 ranging cycles of 40 rounds with 2 s between starts, then a capped volley. Compare the 400-round and 30 s settings with AK-230's 100 and 10 s. Do not require AK-630 ranging on AK-230. | NR | NR |

## B · Lifecycle and ammunition supply · G1, G3

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| B01 · Pause and resume | Pause during firing, capture state twice ten wall seconds apart, resume and compare with uninterrupted fire. Repeat while cooling. | Mk 15. Check that the mission clock actually stopped. | No simulation progress, consumption or cooldown countdown while paused. Only one continuation after resuming. | I · two stable pauses, cooling timer hidden | NR |
| B02 · Empty and reload | Fire Bristol's port Oerlikon through its last loaded round under a valid sustained order. Observe transfer and first subsequent discharge. Repeat with an onboard-only AK-630 at exhaustion if reachable. | Surface, −90°. Use genuine depletion. Check both mounts sharing a reserve. | No fire while empty. A transfer decreases reserve and increases loaded rounds equally. No refill from a nonexistent reserve. A stock reload can take longer than its timer if another gate remains. | NR | NR |
| B03 · Partial reserve | Repeat B02 when the common reserve is positive but smaller than a full load. Check the second mount before and after. | Require a provable remaining reserve. If the fit cannot reach this state through normal play, mark B. | Load no more than the remaining reserve. No negative balance or second withdrawal from exhausted stock. | NR | NR |
| B04 · Offline, damage and recovery | Compare a working aligned mount with a confirmed scenario-disabled mount and, separately, a damaged one. Restore only the disabled case, then recheck eligibility. | Air. Require explicit evidence of offline versus inoperable states. A cease-fire order or radar switch is neither. | No fresh rounds while unavailable. Count already-fired arrivals separately. After restoration no stale order bypasses current permissions. | NR | NR |
| B05 · Save and restart | Save separately during reload and after stopping with a partial load. Compare a continued run, restored save and fresh scenario. | Same build and profile. Record saved timer and counts where present. | Reload preserves documented persistent inventory. No duplicate debit or target from a previous mission. Record any reset of transient cooling separately. | NR | NR |
| B06 · Target switch · trace | Observe two contacts. Let A leave the arc after fire starts while B becomes eligible before all arrivals. Repeat without B. | Verify distinct target IDs, actual switch and an overlapping flight window. | B receives no damage or credit transferred from A's burst. Record whether pending arrivals against A were retained, lost or unobservable. | NR | NR |

## C · Tracer and interception paths · G2

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| C01 · Surface transit · trace | Run Surface broadside on Udaloy and Kara. Identify the firing mount and measure initial tracer movement over the same known distance and corresponding collision time if available. | Same ammo, stationary geometry and range. Require known world distance and mission clock. A screen-space streak is insufficient. | Measure against the 900 m/s ammunition input. Specifically check for an approximately 1,100 m/s initial speed on Udaloy. Separate visual speed from evidence of a changed collision. | NR | NR |
| C02 · Air control · trace | Repeat with Air. Compare first emission, first possible arrival and any confirmed resolver evidence between the two feed types. | Match relative motion, range at discharge and ammo. Separate mounts. | The air calculation should use the ammunition speed in both cases. A visible tracer difference or first random hit cannot verify the resolver speed. | NR | NR |

## D · Shared and independent control · G4

**Future D02 comparison.** The [source review](../../docs/internal/Guns/SHARED_FIRE_CONTROL.md) identifies a useful alternative to Udaloy. On Tarantul, put one eligible aircraft on each beam. WS4 and WS5 have separate arcs but share sensor 5. Record whether WS3 also uses it. Confirm distinct targets and the assistance each receives. This variant has no prepared mission or result.

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| D01 · One track, two mounts | Run one Air contact at −90° against Udaloy. Observe WS10/11 and sensor 14. Repeat at −165° as an arc control. | Confirm target remains within the intended arc at observation. Both mounts ready and undamaged. | Both may share one solution in overlap. At −165° only WS11 of the pair bears. Firing by only one in overlap does not prove sharing was blocked. | P · two flashes at −90°, aft only at −165° | NR |
| D02 · Two tracks, one director · trace | Use Director. Confirm two distinct simultaneous assignments to WS10/11 and observe actual sensor support, including any fallback. Repeat with one target removed. | Sensor 14 active, both contacts eligible. WS10's −160° to −30° lies inside WS11's −175° to −20°. Geometry alone cannot force a split. | At most one distinct target receives that radar's single channel at any instant. Time-sharing, local aiming or two mounts firing are insufficient evidence of a violation. If targets never split mark I. | I · both targets engaged, radar allocation hidden | NR |
| D03 · Two independent sides | Repeat D02 at −90° and +90°. Then repeat on Ticonderoga and Bunker Hill. | Udaloy sensors 14 and 15 available. Phalanx mounts have separate arcs and no assigned external director. | Look for independent simultaneous engagement when both sides are eligible. Absence of overlap needs a timing and assignment check before attributing a shared limit. | I · overlap seen on two ships, third uncertain | NR |
| D04 · Director unavailable | Repeat D01 and D03 with only sensor 14 switched off. Restore and repeat. Separately compare a confirmed damaged director if available. | Confirm actual identity and state throughout. Reject automatic reactivation as an off trial. Do not disable both same-name sensors together. | WS10/11 cannot retain assistance from the unavailable director. Record fallback mode, if any. The opposite side retains its own director. Radar silence is not evidence of hardware damage. | NR | NR |
| D05 · Older and optical controls | Repeat D01–D02 on Kanin's port pair with sensor 7. Compare Bristol's port Oerlikon with optics under the same lighting. | Kanin sensor 8 remains available on starboard. Check actual equipment and mode. | Measure distinct assignments and guidance by fit. Bristol must not be credited with an unobserved integral tracking radar merely because it appears under CIWS. | NR | NR |

## E · Releasing equipment safely · G4

**Future release comparisons.** For E01 include a gun refused by sensor 5 while the missile still uses it. Record registration immediately before and after the gun stops, then any reacquisition and actual guidance interruption. For E02 add Udaloy's AK-100 pair on sensor 13 to isolate a single-target limit.

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| E01 · Gun and missile support · trace | On Perry, observe the Mk 13 supporting an eligible airborne engagement. Add a Mk 75 task and end only the gun task while support is needed. Compare launcher alone. | Confirm the actual missile, guidance interval and use of common sensor 5. Sensor 4 or 8 alone does not exercise this overlap. | A refusal to grant a busy channel may be correct. A gun task ending must not clear continuing missile support. Record lost support directly, not just a missile miss. | NR | NR |
| E02 · Two conventional guns · trace | Order both Ticonderoga Mk 45s against one broadside target. End one task while the other continues. Repeat with distinct targets if assigned. | Check actual common director and surviving consumer, then use a one-gun control. | Surviving ownership and the matching solution persist. A rejected second assignment cannot receive another target's solution. Verify release after the last user ends. | NR | NR |
| E03 · Mixed gun and CIWS · trace | On Grisha III exercise WS6 and WS7 separately, then together against eligible contacts. End each first in separate runs. | Both list sensor 6. Verify engagement mode and actual ownership. | Record allowed sharing, refusal or fallback. Clearing one task must not disrupt another eligible user's valid support. | NR | NR |

## F · Information, reaction and assessment · G5, G6

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| F01 · Cue versus local track · measure | Compare a single Inbound with local sensing, then a plot shared by a second friendly observer. Remove and restore the observer's contribution. Repeat Mk 15 and AK-630. | Establish the actual source, freshness and local track status. Avoid extra firing units. | Log first cue, local observation, first fire and hold reason. A shared symbol does not prove local precision. If independent sensing cannot be excluded, leave cue-only behavior unresolved. | NR | NR |
| F02 · Crew and command delay · measure | Repeat F01 with native command delays off and on. In S only repeat the enabled case with verified EW command disruption and its clean control. | Same crew, readiness, target geometry and automatic mode. Verify the disruption actually applied. | Separate detection, order, acquisition, training and cooling delays. Record zero delay when observed. Do not treat the configured retarget time as a first-shot requirement. | NR | NR |
| F03 · Threat diversion · trace | Compare uninterrupted Inbound with a pass that diverts or changes apparent destination. Capture target heading, track change, abandonment and transfer to the next candidate. | Record observable differences and any evidence of seeker or intended-target change separately. | Measure when the gun releases the target. A causal claim about hidden information requires matched observable histories. A change in course alone confounds that claim. | NR | NR |
| F04 · Re-engagement · measure | Compare a surviving contact, lost track with reacquisition, and confirmed destruction followed by another threat. | Keep separate IDs for old and new contacts. Identify pending rounds and thermal cooldown. | Distinguish the last shot, last arrival, apparent kill, lost track and next shot. No fixed assessment delay is assumed. | NR | NR |

## G · Feed and observed corrections · G6, G7

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| G01 · Mk 45 feed · measure | Use Feed with at least 25 discharges. Record shots 16–25 individually. Compare 20→21 with the median of the other adjacent intervals. | Start with 20 ready, ample reserve and continuous authorization. Confirm WS7 alone fires. | Record whether a reload begins, its displayed time and the actual gap. Compare with 3 s nominal spacing and the authored 60 s reload. Neither proves a historical sustained rate. | M · 59.94 s gap vs 3.01 s typical | NR |
| G02 · Mk 75 feed · measure | Repeat on Perry with at least 85 discharges. Record shots 76–85. Compare 80→81 with adjacent intervals. | Start with 80 ready. Use the same target conditions, WS4 only. | Compare with 0.75 s nominal spacing and the authored 60 s reload. Separate pauses for spotting, lost track or order exhaustion. | NR | NR |
| G03 · Observing fall of shot · measure | Repeat a short surface salvo by day and in low light. Within each lighting condition compare an available and unavailable observation sensor. | Keep gun, range, motion and initial track comparable. Confirm which sensor can observe rounds. | Record shot, expected arrival, actual observable splash and any displayed solution improvement. Separate scheduled gain from a measured correction. Hit totals alone cannot establish either. | NR | NR |
| G04 · Target change · trace | Fire at A, switch to B before A's rounds arrive. Compare with a fresh engagement of B and a case with no switch. | Require verified assignment times, separate IDs and an observation attributable to A. | B should not improve because of an unrelated splash at A. Without target-specific evidence this remains inconclusive. | NR | NR |

## H · Projectile effects · G8

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| H01 · Impact control | Use Shanghai II's forward 37 mm gun against an eligible aircraft ahead, then Surface. Separate a direct contact and a clear miss. | Confirm impact mode and exclude the other 37 mm and 25 mm mounts. | A clean miss produces no proximity aircraft hit. Trace any ground or water effects separately. A direct hit need not destroy its target. | NR | NR |
| H02 · Timed versus gated · trace | Compare Grisha's AK-725 timed shell with Perry's 76 mm and Ticonderoga's 127 mm gated shells against eligible Air targets. Repeat each against Surface. | Verify the selected round, flight time, air-target branch and closest pass. Include a clear miss. | Distinguish timed initiation and a target-dependent gate. Record initiation separately from damage. No duplicate resolution of one shell. A visible flash cannot prove gate timing. | NR | NR |
| H03 · Late missile damage · measure | Classify Inbound trials with a confirmed CIWS hit near the end of flight. Compare a clear intercept, a damaged weapon continuing and an intact impact where observed. | Require consistent missile ID and defender damage record. Do not force a specific outcome. | Separate CIWS hit, credited destruction and damage to the ship. A wreck may still cause damage. Check for duplicate destruction or blast credit. | NR | NR |

## I · Cross-checks before recommending changes

| Test case | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- |
| I01 · Interception baseline · measure | Run Inbound at −90° against Ticonderoga WS9. Collect 20 valid independent opportunities per profile. Repeat separately for other fits only if needed. | One inbound per fresh start. Qualify at first inward crossing of 2,000 m slant range inside the port arc with a functioning, supplied mount, regardless of detection or fire. | Report eligibility, attempts, firing, attributed interceptions, wreck damage and impacts separately. Count eligible no-fire trials. Compare matched conditions with uncertainty. No kill quota. | NR | NR |
| I02 · Time compression | Repeat A01, A03, G01 and H02 at requested 5× after completing the 1× series. | Log effective speed through each critical interval. Keep the same orders, profile and equipment. | Accounting and single resolution still hold. Compare timing in mission seconds. If clamped to 1×, mark compressed behavior unverified. | NR | NR |

## Blank scorecard

Copy the following per trial into the later evidence record. Keep original files and link to them by run ID. Do not write unknown values as zeros.

| Field | Record |
| --- | --- |
| Identity | Case, condition, profile, trial number, build and mission revision, loaded mods, time and scenario start or restore |
| Setup | Ship and variant, side, WS, ammunition, sensors, target IDs, bearing, range, weather, crew, command options, effective time scale |
| Before | Loaded per mount, common reserve, report row, readiness, selected track and controlling sensor |
| Timeline | Mission times for track, order, first shot, stop and cause, last arrival, cooldown, reload, switch and next shot |
| After | Loaded, reserve, report delta, attempts, effects, other weapons, target and ship outcome |
| Verdict | Valid or excluded with reason, measurement bounds, P/F/M/I/B, missing evidence, screenshot/report/log or save references |

| Review question | V evidence | S evidence | Decision |
| --- | --- | --- | --- |
| G1 · Missing rounds | Pending | Pending | Pending |
| G2 · Tracer speed and collision | Pending | Pending | Pending |
| G3 · Availability and pending rounds | Pending | Pending | Pending |
| G4 · Director sharing and release | Pending | Pending | Pending |
| G5 · Information used by the mount | Pending | Pending | Pending |
| G6 · Feedback and assessment | Pending | Pending | Pending |
| G7 · Sustained fire | Pending | Pending | Pending |
| G8 · Fuzes and damage | Pending | Pending | Pending |

For each summary include valid and excluded counts, the strongest counterexample, uncertainty and the smallest justified next step. Keep “unobservable” separate from “working correctly”.
