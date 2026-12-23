# Guns and CIWS · Phase 0 verification plan

**[Vanilla screening results](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) · SPEAR unrun.** The decision is whether the first Guns release should correct ammunition accounting, director sharing, both, or neither. Preserve useful native behavior. A surprising result earns an investigation, never an automatic change to weapon effectiveness.

[Case sheet and blank scorecard](../../../tests/manual/SPEAR-Guns-00-Verification.md) · [Discovery and evidence](GUNS_DISCOVERY_AND_ANALYSIS.md) · [Roadmap](GUNS_ROADMAP.md)

## What the player should be able to trust

| Decision | What we will look for | What would change the roadmap |
| --- | --- | --- |
| Can I trust ammunition and readiness? | Compare short and uninterrupted fire, last rounds, reloads, pause and damage. | Repeated missing debits, extra shots or firing from an unavailable mount justify a narrow Phase 1 fix. |
| Does each gun depend on the right equipment? | Compare independent Phalanx mounts with AK-630 pairs and a gun sharing a radar with a launcher. | Proven simultaneous use beyond a director's capacity or clearing another user's support justifies Phase 2 work. |
| Is an apparent miss, delay or leak surprising? | Separate lack of a track, time to train, deliberate hold, cooling, launch, arrival and damage. | Document the cause. A missed interception alone cannot justify a probability or timing change. |
| Should we expand into gunnery and fuzes? | Measure sustained fire, correction after switching targets and terminal effects. | Carry only repeatable discrepancies or documented design limitations into Phases 3–5. |

## Scope and order

1. **Qualify the evidence.** Start with Q01–Q02. Confirm we can see what changed while a known mount fires. Stop the affected comparison if we cannot identify the shooter, ammunition, time or competing defenses.
2. **First review.** Run A01–A03, B01, D01–D03 and G01 after qualification. This short list covers interruption, readiness, a shared director and the first Mk 45 reload. Return a one-page summary before investing in large series. It is a screening pass.
3. **Complete the launch decision.** Finish groups A–E including controls, then I01–I02. This is the minimum review for the first release. An unresolved risk remains visible against its own case even if another case passes.
4. **Characterize the later work.** Finish F–H as evidence allows. These cases establish comparison points for the next phases. Defer any conclusion that requires unavailable internal information. Do not delay a confirmed independent accounting fix on that account.

### Two comparable profiles

| Profile | Definition | Purpose |
| --- | --- | --- |
| V · Vanilla | Installed game, original content, no SPEAR, other gameplay mods, ExtendedGuidance or developer outcome overrides. Record any observation bridge. | Establish what the stock build does. If the bridge cannot be isolated from gameplay, label this assisted and repeat decisive observations in clean stock manually. |
| S · SPEAR baseline | Same game, scenario and options, with one identified existing SPEAR build and no Guns changes. Record enabled features and exact DLL or package hash. | Detect a current interaction. Treat a SPEAR-only finding separately from a vanilla defect. |

Use a fixed build pair throughout. Recheck the [discovery hashes](GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits) and actual loaded platform variant, magazines, sensors and ammo at the start. If the build or mission changes, start a new series. Do not mix results from active Radar development. Run the same saved **scenario definition** from a fresh start in each profile. Never carry a running save between profiles. Only the save/load case restores a run.

For later automated work use the shared Sea Power QA connection only, after the game is available. Record mission identity and pause state at both ends. A profile switch requires verifying the actual loaded mod set. The [first review guide](../../../tests/manual/SPEAR-Guns-00-First-Review.md) documents the scripted conditions and differences from the generic setup. Staging mission files gives no live results.

### Standard trial

- Use a daylight, clear, open-water scene with sea state 2, stationary undamaged defender, heading 000°, standard trained crew where available, native command delays enabled and default side bonuses recorded. Use the same side, identification, alert level and permissions each time. Keep settings fixed except for the named variable. Record actual settings if the build uses different labels.
- Begin paused. Capture the initial inventory, active sensors and weapon status. Allow a quiet 30 mission seconds at 1× with no eligible target, or start outside eligibility and verify a settled state. Record the first known track separately from entry into range. Introduce only the test contact or order. Confirm the mount actually engaged.
- Isolate the test weapon by arc and order where possible. Record every other firing unit, decoy, jammer or intercept. Reject contaminated trials for the affected question. Weapons Hold alone cannot establish that automatic defense was inactive. Apply identical isolation measures to both runs in each pair.
- Record times in **mission seconds**. Observe first discharge, cause of stop, last arrival, inventory after settling and next eligibility. Wait at least 20 mission seconds after the last burst and until all relevant shots resolve. If measuring cooldown or reload, continue through the next legitimate shot or record why it never happened. Reset fully between trials.
- Capture the displayed time scale and actual step if available. Repeat selected cases at requested 5× only after 1×. If the game forces a slower speed, label it with the effective scale. A clamped run cannot validate 5×. No timing assumptions from wall-clock video alone.

## Evidence the tester can collect

**Start with the player view.** Open **Pause menu → Weapon Report → Our Weapons → By Combat Units**. Use **Values** and the relevant unit and ammunition row. Save before/after images or use **Export to CSV** if available. Record the mount status, ammo and target from the selected ship. Look for ranging bursts, volley progress, barrels cooling and reload messages when present.

- **Read the numbers correctly.** For a CIWS row such as `120 (2)`, the first number is reported fire and the number in parentheses is attempts. Neither is a hit count. The CSV uses the same display. The game aggregates by source and ammunition. Two mounts firing the same ammunition can share one row. An absent row is unknown until confirmed.
- **What that cannot prove.** The game records reported rounds at the ammunition debit. A matching report and inventory can both miss the same interrupted burst. To test missing fire, seek an independent observation of active firing steps, complete native fire logs or unambiguous volley-counter changes. Rounded or incomplete observations can flag a risk but cannot establish an exact discrepancy.
- **Optional native evidence.** If readable non-campaign saves are available, compare copies read-only. Look for `LoadedAmmunitions`, magazine `AmmunitionN_Count`, `SharedLoadedRounds`, `RemainingReloadTime`, `IsOffline` and sensor `AssociatedTargets`. Confirm section identity. A sensor snapshot alone cannot establish continuous ownership or effective radar assistance. Missing fields may be omitted by design.
- **Optional QA evidence.** Check available fields in `list_units` with full detail, `get_combat_events`, `get_recent_logs` and `take_game_screenshot`. These can corroborate identity, state and events. No dedicated per-step gun trace or per-consumer director report was established. CIWS fire summaries are developer-conditional, rounded and can span stops. An empty log is not a zero. Collect no new instrumentation in this phase.

Evidence anchors in the matched reference under `.game-ref/Seapower-Scripts/` include `SeapowerUI/ViewModels/PauseMenuViewModel.cs`, `WeaponReportAmmoRow.FiredDisplay`, `WeaponReportCsvExporter`, `TaskforceWeaponReportExtensions.RecordCiwsRoundsFired`, `WeaponSystemCIWS.OnFixedUpdate`, `FlushFireLog` and the individual weapon, magazine and sensor `SaveStateToFile` methods. The test sheet uses stronger evidence only where required.

## How to count and decide

**Account for each round once.** Use the difference between start and end stores for a single ammunition type. For magazine-fed CIWS include the common reserve once plus all connected loaded mounts. For onboard-only mounts use the loaded count. For magazine-fed conventional guns use magazine total alone because ready rounds are already included. Record any transfers, losses and refills separately or repeat the trial without them.

**Check the missing-burst hypothesis.** For a valid, fully supplied firing interval, expected nominal rounds equal the rate per minute divided by 60 times the sum of active firing-step durations. Exclude idle time, arrivals after stopping and unsupported modes. Carry fractions across the matched total before rounding. Compare similar accumulated firing times with different numbers of stops. At 3,000 rpm, 0.10 s represents five nominal rounds. Ten such intervals and a single second both represent 50 nominal rounds. This is an illustration, not a claim that a tester can command 0.10 s intervals.

Use the earliest and latest possible start and stop times to bound each interval. Sum those bounds, convert to rounds and allow one round for the aggregate fractional boundary when full step data exists. Add documented display rounding if using coarse measurements. If the observed debit overlaps that range, timing evidence alone cannot demonstrate missing rounds. Never count tracers, hits or destroyed missiles as discharged rounds.

**Compare outcomes fairly.** Start with one setup check per condition, excluded from results. For repeatable mechanics collect three valid fresh trials per condition in each applicable profile. Confirm the relevant controls, such as an idle interval and a normal firing interval. Require the same unexplained failure in at least two independent trials with adequate evidence before recommending a fix. A single event or mixed controls calls for investigation. Record all exceptions. These are proposed QA rules, not historical performance standards.

For I01 collect 20 independent single-inbound opportunities per profile after setup. Use one designated mount and the same entry conditions. Count valid opportunities, attempts, actual discharges, CIWS-attributed interceptions, damaging wrecks and impacts separately. Show raw counts and a 95% Wilson interval for the proportion of valid opportunities intercepted by CIWS. If repeated starts reproduce the same random sequence, report them as repeats of one sequence and flag independence as unverified. No pass threshold on kill rate. Escalate a pattern for controlled follow-up without treating the pilot as a calibration target.

### Outcome rules and handoff

| Result | Meaning |
| --- | --- |
| NR | No run yet. Every case begins here. |
| Pass | Valid controls and adequate observations support the stated check within measurement precision. |
| Fail | The stated invariant is contradicted by adequate observations. Preserve even a single failure and apply the repeat rule before a fix. |
| Measured | A descriptive result such as a reload interval or interception rate. No agreed correct number exists. |
| Inconclusive | The trial ran but the distinguishing evidence was insufficient. Name the missing observation. |
| Blocked | A necessary setup, control or measurement could not be achieved. Record the dependency. |

Discard invalid runs from rates and retain their reason and count. A profile difference can arise because a threat arrives differently under SPEAR. Compare the engagement conditions at the mount before assigning responsibility. The same result in both profiles supports a shared behavior. A discrepancy only in S needs integration review. A discrepancy only in V needs a repeat and a check for masking.

**Deliver the decision by gap.** For each of G1–G8 provide case IDs, V and S results, strongest evidence, confidence, uncertainty and one recommendation — preserve, investigate, propose a scoped fix or defer. Close the baseline only when every case has a recorded disposition and open limitations are explicit. A blocked case stays unverified. Any change to gameplay, new diagnostic capability or playable mission is a separate decision.
