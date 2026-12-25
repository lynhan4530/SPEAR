# Guns and CIWS · Phase 1 implementation plan

**Original plan.** The [implementation record](CIWS_FIRING.md) supersedes the proposed delivery and verification status. The aim is to make ammunition, firing permission and projectile travel agree with what the mount actually did. A player should be able to interrupt a burst, disable a gun or reload a save without gaining free fire or losing ammunition twice.

[Roadmap](GUNS_ROADMAP.md) · [Ammunition evidence](CIWS_AMMUNITION_ACCOUNTING.md) · [Collision and lifecycle evidence](GUNS_SOURCE_REVIEW.md) · [Phase 0 results](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) · [Case sheet](../../../tests/manual/SPEAR-Guns-00-Verification.md)

**Design review.** Apply the [11 logic checks](PHASE_1_LOGIC_REVIEW.md) before integration. Prove the counting model independently. The first accounting change must leave the delayed hit calculation intact. A discrepancy in pending arrivals requires separate evidence and a separate decision before changing that code.

## Decisions and limits

| Priority | What the player could notice | Proposed change | Evidence required for acceptance |
| --- | --- | --- | --- |
| G1 · First | Short bursts may spend too little ammunition. A corrected mount may run out sooner. | Count actual active physics steps, keep fractional progress through stops and report each whole round once. | Independent firing timeline, inventory, report and cooling agree through interruptions and depletion. |
| G3 · Alongside G1 | A disabled mount can reach a fresh firing decision. | Prevent a new discharge after disable. Preserve legitimate earlier fire, reload and normal return to service. | Separate new fire from earlier arrivals under both automatic and ordered engagements. |
| G2 · Independent correction | Some onboard AK-630s send tracers through the surface collision calculation at about 1,100 m/s instead of 900 m/s. | Use the loaded round's speed for that path. | Match the magazine-fed control at launch and preserve the air calculation. |
| G3 · Conditional work | A target switch may cut short the previous target's pending arrivals. | First establish whether any arrival is lost, duplicated or credited to the wrong target. Isolate any required change. | Follow A and B separately. No lost valid arrivals, transfer of credit, extra debit or second resolution. |

The [first screening](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) did not measure 0.48 seconds of actual firing. Ten rounds spent cannot establish how many were missing. A full 0.48 seconds of active Block 0 fire would represent 24 nominal rounds. Correcting the accounting does not require increasing the rate.

**Proposed initial coverage.** Qualify stock ship mounts by resolved vessel, weapon section, system, ammunition and feed. Start with Ticonderoga `MK15`, then Bunker Hill `MK15_Blk1`, Udaloy and Kara `AK630`, Kanin `AK230` and Bristol `Oerlikon_20mm`. Expand each fix only to matching verified records in the [stock inventory](GUNS_DISCOVERY_AND_ANALYSIS.md#stock-ship-inventory). Check actual variant overrides. Use the native path when provenance or fit is uncertain, including unknown Workshop overrides. This avoids silently changing every light gun, aircraft or ground mount that uses the same class. List covered and excluded fits in the release review.

**Outside this phase.** Keep Mk 45 and Mk 75 feed cycles, radar ownership, threat selection, reaction and OODA, crew effects, accuracy, damage, fuzes, kill probabilities and authored rates unchanged. No spin-up simulation, blanket cooldown tuning, new player controls, ExtendedGuidance work or edits to game files. [Shared director ownership](SHARED_FIRE_CONTROL.md) belongs to Phase 2. Record any change in release timing from earlier ammunition exhaustion as a cross-check.

## Delivery order

Each row describes future work. Keep the commits separately reviewable. Release the coupled counting and availability changes together.

| Order | Deliverable | Completion condition |
| --- | --- | --- |
| 1 | Freeze inputs and qualify observations | Record game and SPEAR hashes, supported fits, method signatures and existing patch owners. Reuse Q01–Q02. Establish an independent way to count active steps before accepting any live result. |
| 2 | Build the game-independent accounting model and regression fixtures | Reproduce the two native charge paths in the comparison fixtures. Show the old discrepancy and the proposed invariants on identical step sequences. |
| 3 | Integrate G1 and the G3 availability guard on one Block 0 mount | One source of discharged quantity, both original debit paths excluded, native reload still works, no restart while offline. Verify the last round and stop order before widening coverage. |
| 4 | Extend the same logic to qualified rates and feeds. Apply G2 separately. | Cover the fit matrix, verify save/load and compare Udaloy with Kara. G2 can be assessed independently of the accounting change. |
| 5 | Decide the G3 arrival question, then review the integrated candidate | Resolve B06 with target-specific evidence. If preservation requires a new damage resolver, stop that change and report the remaining limitation. Complete release comparisons and seek manual acceptance. |

## G1 · One count per mount

### Counting rule

Keep one fractional remainder per live mount and ammunition identity. Use the configured rounds per minute and **active fixed simulation time**. Count once inside the final firing branch after native decisions, including the first step that starts firing. An engagement order, a flash, a tracer, elapsed wall time or an arrival after stopping cannot establish a firing step.

For a valid step let `L` be loaded whole rounds, `r` the carried fraction in [0, 1), and `dt` the current simulation step in seconds. Use double precision. Apply the following rules.

- Requested round equivalents equal `rpm × dt / 60`.
- Granted equivalents equal the smaller of the request and `max(0, L − r)`. When native discipline applies, also cap at `max(0, applicable limit − cycle progress)` using the entry aim band. A zero allowance at a limit must still trigger the appropriate stop or cooling transition once. Do not cap an unconfigured mode at zero.
- Debit `floor(r + granted)` whole rounds and retain the rest. Normalize only floating-point noise at an integer boundary, with a documented tolerance validated just above and below it. At true exhaustion, the remainder is zero. Discard excess demand from an exhausted step.
- Use the granted **fractional** quantity for fresh discharge accounting and the applicable cycle increment. Inventory and the report use the resulting **whole** debit. Never substitute this step's grant for an older interval arriving at the target. Treat discrepancies at the last round as an open release issue until independently reconciled.

Identify each admission by load-session generation, live mount and `GameTime.simulationTick` (`GameTime.cs:391–402`). Use the actual fixed duration. Mark the step before callbacks can re-enter. Reject duplicate Guns work, including a second settlement, without suppressing unrelated game updates. Reset the marker on restoration. Reject paused or unavailable fresh fire even if a callback supplies a positive duration. Verify rate, ammunition and step size before selecting the supported path.

| Proposed offline fixture, ample supply unless stated | Expected result starting with zero remainder |
| --- | --- |
| Block 0 at 3,000 rpm, 0.10 / 0.20 / 0.21 / 0.48 active seconds in separate trials | 5 / 10 / 10 / 24 whole rounds. The 0.21 s trial keeps 0.5. No special rule at 0.20 s. |
| Four 0.12 s bursts versus one 0.48 s burst | Both total 24. Time spent stopped adds nothing. |
| Two separate 0.01 s pulses at 3,000 rpm | First leaves 0.5. Second completes one round. Repeated stop calls have no effect. |
| Block 1 at 4,500 rpm for 0.48 active seconds | 36. No Block 0 constant in the calculation. |
| AK-630 at 5,000 rpm, three 0.10 s windows | 25 total, including the carried thirds. |
| One loaded round, 0.75 already carried, two more requested | Grant 0.25, debit one, finish empty with zero carry. Never roll the excess into a reload. |
| Two mounts sharing one reserve | Independent remainders. A transfer changes loaded and reserve equally and creates no fired entry. |
| Forced reload at 0.75 carry, then 0.25 more on the same mount and ammunition | Carry survives the temporary empty store. One debit in total. No charge to the second mount. |
| AK-630 leaves the volley band with 60 equivalents against a 40-round ranging limit | Zero new grant, never negative. Run the native end transition once. |

**Conservation checks.** For each ammunition type, sum all participating loaded stores and count each shared reserve once. Excluding documented outside transfers, starting total minus ending total equals whole debits. Whole debits equal the attributable fired-report delta after settlement. Starting remainder plus all grants equals whole debits plus ending remainder within numerical precision. Verify the step timeline independently of both counters. Record internal count and the rebuilt ship aggregate separately. A rebuild can include both internal and loaded counts. Reconcile the report at source and ammunition level. Never add its CIWS, projectile and legacy views.

### Integration sequence

Source anchors below refer to the [reviewed build](GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits) under `.game-ref/Seapower-Scripts/Seapower/`. Confirm the installed assembly and emitted instructions again before selecting exact Harmony matches.

1. **Authorize.** Retain `WeaponSystemCIWS.OnFixedUpdate` (1977–2064) and the normal target, arc, alignment, reaction, hold-fire, burst and cooling checks. Make one admission decision for each supported firing step. Do not skip the entire method when the grant is zero. Preserve stop, cooldown, reload, pending arrivals and cleanup.
2. **Measure before mutation.** At 2064–2066 capture the authorized mount, ammunition, loaded count, report source, target and applicable band before native hit processing. Compute one grant there. A kill can end the engagement within the same call. Never require the final firing flag to settle an earlier grant. Check retained fire after a failed range or acquisition check separately. No second call to native aim or target selection.
3. **Keep the native resolver.** Leave `ResolveFireTick(bool)` (1195–1272) intact for the initial accounting change. Its shared local can represent two different intervals. Observe fresh grants and delayed eligibility independently, even during active fire. Do not skip an older arrival solely because the current grant is zero. A miss or an early return from tracking cannot cancel a real discharge. Exclude forced outcomes. Require [pending fire checks](#preserve-prior-shots-without-charging-them-again) before release.
4. **Commit once.** Replace the ordinary timer block (2072–2085) and bypass the short-configured-burst debit (2106–2116) only on the owned path. Keep the actual burst stop at 2118. Use `WeaponSystem.decreaseLoadedAmmoCount` (692–702) once for a positive whole debit and pass that same amount to `TaskforceWeaponReportExtensions.RecordCiwsRoundsFired` (232–245). Do not adjust ship totals or report subfields again. No refund, end-of-burst top-up or minimum one-round charge.
5. **Preserve discipline.** Apply the grant once using the captured discipline state at the native cycle increment (2086–2102). Preserve ranging, native reset boundaries, proportional cooling (1682–1695), stop delay and depletion handling (2125–2180). An intervening stop must not erase the last increment or start a second cooldown. Cycle reset must never reset ammunition carry. Confirm actual totals at the last step of a volley and when the last round coincides with a burst stop.
6. **Check costs.** The report helper captures the count in callbacks. Measure its call frequency and allocations against vanilla under simultaneous fire. If necessary, group report writes per source and ammunition while debiting inventory immediately. Flush before report reads, stop, save, reload, ownership change and teardown. Require identical externally visible totals and a bounded flush interval before accepting batching. Do not introduce an unverified second reporting path.

## G3 · Availability and pending fire

### State transitions

| Event | Required behavior | Source or proof |
| --- | --- | --- |
| Offline, inoperable, diving, reloading, empty or no valid load | Stop a running burst through native logic once. Block a fresh start and fresh resolution while unavailable. Preserve legitimate updates to existing effects and timers. | `WeaponSystemCIWS.cs:1991–2007,2044–2066,2227–2242,2269–2302`. Guard `StartFire` as well as the fixed-step branch. The test input path also calls it directly at `InputHandler.cs:1008–1018`. |
| Offline while aligned | No new discharge on that same step, including an automatic reacquisition or an explicit task. On restoration recheck current eligibility. | The offline flag and physical damage are separate. Exercise both. Do not treat a radar switch, cease-fire order or generic power flag alone as a disabled weapon. |
| Target loss, hold fire, cooling, re-aim or pause | Keep the remainder for this load. No new grants during the gap. Keep existing native timing and cooldown semantics. | `StartFire` may reset the vanilla timer. Repeated starts and stops cannot erase or add a debit. |
| Depletion and reload | Native empty or reload handling runs once. With a partial reserve transfer only what exists. Onboard-only mounts stay empty without resupply. | `WeaponSystemCIWS.cs:2129–2180,2303–2313` and `WeaponSystem.cs:647–658` already cap transfers. No replacement magazine logic. |
| Forced partial reload | Preserve the original mount's carry during return to reserve, including temporary zero load. Refuse new grants until ready. Distinguish a full external refill from a transfer. | `WeaponSystem.cs:603–629,2199–2217` and `WeaponSystemCIWS.cs:2472–2489`. Check linked reload and shared reserve independently. |
| Save and restore | Reuse native stores, offline and reload fields. Preserve fractional progress on a normal save, never reapply a committed debit. Reconcile against the saved ammunition identity. | `WeaponSystem.cs:274–351`. Confirm load/init order and shared reserve behavior before writing any extra field. |
| Rearm, replacement, new mission or shutdown | Discard stale state on a genuine replacement or campaign rearm. A routine stop or target switch is never a replacement. Remove state on lifecycle exit. | Verify reused unit IDs, duplicate init, reload from an older save and consecutive missions. |

**Proposed persistence decision.** If native state has no safe field for the fraction, use one optional, versioned Guns entry in the existing weapon section on normal saves. Store ammunition identity and a culture-independent remainder. Validate both on read after native restoration. Missing, mismatched or malformed entries default to zero with no whole-round change. Verify a vanilla reader can ignore the entry before shipping. Do not serialize object references, live targets or report queues. Campaign rearm follows native reset behavior. If save compatibility cannot be established, keep B05 open and bring the trade-off back for review.

### Preserve prior shots without charging them again

The air resolver uses a delayed stream. It can process arrivals during active fire **and** after a stop. The amount reaching the target now may come from an earlier step. Avoid coupling old arrivals to the current empty store, shorter final step or new target.

1. Record the original target, tracked amount, expected first arrival, actual resolution and reason for any discarded tail. Compare a continuous pass, a stopped burst and A switching to B before first arrival. Inspect `WeaponSystemCIWS.cs:709–715,957–975,1233–1268,2121–2124,2279–2289`.
2. Distinguish fresh grants from resolving previous grants. For a continuing stream verify the final fractional grant reaches the correct delayed interval. For `arrivalsOnly` never change the debit, report, remainder or volley. Compare totals in round equivalents, before hit sampling. Native observed-round convergence is scaled by relative motion and cannot serve as the discharge count.
3. If a discrepancy is demonstrated, first try bounding the native delayed stream by the remaining eligible quantity per original target and burst. Retain native eligibility and timing. If overlap requires storage, use bounded, preallocated records for contiguous firing intervals. Verify capacity against the supported flight windows and switch frequency. Never silently evict an unresolved interval or replay a hit. A stopped or destroyed target cannot donate its remaining quantity to B.
4. Gate any overlap change on the ability to retain A's original context and apply native damage once without overwriting B's observation, kill credit or fire log. If that cannot be shown, leave the uncertain path native, document the failing case and submit a separate design. Keep B06 unresolved. No second hit sampler or new per-round game objects. Replaying A via a target swap is unsafe. A kill can call `StopEngage` on B, clear B's radar and change scoring even after restoring the original fields.

## G2 · Correct only the affected velocity

- In `WeaponSystemCIWS.init` (308–347) the onboard constant is assigned **before** the ammunition is looked up. For a verified onboard fit, apply the resolved `_ammoForEngage._ap._muzzleVelocityInUnity` via the existing `CIWS.setMuzzleVelocity` once the attachment and round are valid. Prefer a narrow post-init correction over replacing the loader. Verify repeated initialization is safe and avoid a redundant setter when the value already matches.
- Require a positive finite speed in native units. Do not convert it twice, hard-code 900 for other rounds, change shared ammunition data or edit the magazine branch. On missing or unsupported data retain native initialization and identify the skipped fit once.
- Check `CIWS.cs:159–241,247–326,342–399`. Both the stream and newly created collision tracers must use the intended velocity. Previously launched tracers retain their own velocity, target and motion. Leave inherited ship motion, gravity, collision gates, tracer cadence, blast and particle density alone. The attachment updates before some firing decisions, so verify emission order at stop and depletion. A tracer is a sampled effect and cannot count rounds. In C01 record the selected collider and actual blast point by tracer ID. Check repeated intersections separately before attributing effects to speed.
- In C01 compare initial velocity relative to a stationary shooter, then trajectory and collision separately. Check moving-shooter inheritance once. In C02 verify `BuildBurstContext` still supplies the actual ammunition speed to the air resolver. Use Udaloy and Kara with the same `wp_cal_30mm`. Include a matching-speed control and an unrelated mount.

## Proposed implementation boundaries

These are future file responsibilities. No production files, mission files or diagnostics are part of this planning change.

| Owner | Future files | Responsibility |
| --- | --- | --- |
| Guns | `src/SPEAR.Guns/Accounting/CiwsDischarge.cs`, `src/SPEAR.Guns/Runtime/CiwsMountState.cs` | Pure step calculation and per-instance state. Keep the calculation independent of Unity and use no shared global firing clock. |
| Guns | `src/SPEAR.Guns/GunsPlugin.cs`, `src/SPEAR.Guns/Patches/` | Fit checks, registration and teardown, firing loop, availability, persistence and velocity adapters. Bind private members once. Use domain names throughout. |
| Integrator | `src/SPEAR.Game/SPEAR.Game.csproj`, `src/SPEAR.Game/SpearPlugin.cs` | Compile the Guns sources into the existing DLL. Follow host startup, status and shutdown conventions. Reuse `PillarHooks.Install` rollback. No standalone loader, new milestone switches or cross-pillar reflection bridge. |
| Tests and integrator | `tests/SPEAR.Guns.Tests/SPEAR.Guns.Tests.csproj`, `tests/SPEAR.Guns.Tests/Program.cs`, `scripts/test-offline.ps1` | Link the pure production calculation into the offline suite, add the suite to the existing runner and verify the integration against the referenced assembly. |
| Verification | [Phase 0 case sheet](../../../tests/manual/SPEAR-Guns-00-Verification.md), future candidate results and `CHANGELOG.md` | Keep historical observations. Record new candidate evidence separately. Document player-visible changes only once implemented. |

**Patch safety.** Prefer ordinary guards and post-init hooks. For the coupled fixed-update edits, plan one narrowly anchored Harmony transpiler with explicit native branches for unsupported mounts. Match calls, fields and control flow, never decompiler local names or line numbers. Check the grant site, both debit/report pairs, cycle increment, unchanged resolver call, branch destinations and exception boundaries before applying anything. Verify unmatched, duplicated or already-modified instructions reject the installation and roll back the Guns owner. A partially installed counter can double-charge ammunition. Do not globally patch all magazine deductions, report consumers or radar cleanup.

Keep state on the main thread, preallocate per mount, avoid per-step searches, closures, logging, new raycasts or RNG calls. Inspect integration with the current branch at implementation time, especially lifecycle hooks and shared host changes. Coordinate through the integrator in a dedicated implementation worktree based on current main. Preserve the parallel Radar and Seeker work.

## Evidence and release decision

**Three comparable builds.** Preserve V for stock and S for the pre-Guns SPEAR baseline as defined in the [Phase 0 plan](PHASE_0_VERIFICATION_PLAN.md). Record the candidate separately as C. Keep scenario, stock content, options, difficulty and other SPEAR features matched. Record hashes and effective time speed. Compare V to S for existing interactions and S to C for the proposed change. Exclude ExtendedGuidance and outcome overrides.

**Minimum independent evidence.** A future observation pass should capture run, ship, weapon section, ammunition, target, simulation step and duration, firing branch before debit, availability, start/stop reason, loaded and reserve counts, cycle and cooldown, report deltas and delayed target identity. For C add request, grant, carry and debit. For G2 capture actual initial velocity and the path that handled the collision. Derive expected rounds independently from active steps and the authored rate. If the current observer cannot expose a decisive field, mark the case inconclusive. Any new observation bridge or mission requires separate scope. Never interpret an absent field as zero. Include the simulation tick, authorized entry, state after callbacks, stop/kill order, and report grouping. Qualify the transition cases in the [logic review](PHASE_1_LOGIC_REVIEW.md) under the existing IDs.

| Review | Cases | Pass condition |
| --- | --- | --- |
| Setup and interruptions | Q01–Q02, A01–A04 | Idle stability, known shooter, measured active time, no accumulating shortfall across repeated stops at either Mk 15 rate. |
| Fire discipline | A05–A06 | Preserve authored 250/375-round Mk 15 volleys, proportional cooldown and AK-630 ranging. No early discharge. Keep AK-230 behavior distinct. |
| Availability and supply | B01–B05 | Pause freezes progress. Empty, offline and damaged mounts cannot fire. Shared reserve transfers balance. Restoring a save cannot duplicate a debit. |
| Pending arrivals | B06 | Compare A alone against A followed by B. Show which target received each eligible interval and any explicit termination reason. No transfer or duplication. |
| Velocity | C01–C02 | Correct onboard launch speed, unchanged magazine and air inputs. Check surface collision independently of visual effects. |
| Adjacent systems | D01–D05, E01–E03, G01, H02 | Complete the Phase 0 director checks and retain conventional gun and fuze controls. Record existing G4 failures separately. No new interference with director users or conventional feeds. |
| Outcomes and compression | I01–I02 | Use the existing 20-opportunity baseline per profile with uncertainty. Report changes in attempts, expenditure, interceptions and wrecks. No kill quota. Repeat specified controls at effective 5× where available. |

**Verification order for later work**

1. Run the proposed targeted suite with `dotnet run --project .\tests\SPEAR.Guns.Tests -c Release`. Add split-step and randomized partition checks, actual 30/60 Hz float inputs, multiple updates in one frame, duplicate calls, invalid data, save round-trips, simultaneous users and unsupported fits. Verify an independent arithmetic oracle and the prior defective examples.
2. Check the installed IL and patch ownership, including a negative fixture for an unsupported instruction layout. Run `.\scripts\test-offline.ps1` and then `.\scripts\build-package.ps1` serially for the integration batch. Compare CPU time and allocations under idle and multi-mount fire. Investigate any new recurring allocations or material frame cost before release.
3. When live verification is authorized, use Sea Power QA only. Reuse the [14 initial scenarios](../../../tests/manual/SPEAR-Guns-00-First-Review.md) where applicable. They cover only the first ten cases. Identify missing setups before scheduling the rest. Follow the [Phase 0 repeat and uncertainty rules](PHASE_0_VERIFICATION_PLAN.md#how-to-count-and-decide), including three valid fresh trials per repeatable condition after setup. Keep blocked cases visible.
4. Deliver the fit list, patch verification, before/after evidence per case, performance comparison, unresolved risks and a rollback record. On a conservation failure, fresh offline fire, new wrong-target damage, save corruption or partial patch, withdraw the candidate and restore the prior verified package and pre-trial saves. Never repair a live inventory by guessing missing rounds.

**Ready for review** means each proposed change has a scoped pass or a documented deferral, with no unexplained regression. A deferred item remains open. Do not declare the phase complete while a required invariant is unverified. Keep the implementation PR unmerged until manual QA approval.
