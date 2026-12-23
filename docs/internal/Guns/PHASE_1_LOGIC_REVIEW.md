# Guns and CIWS · Phase 1 logic review

**Recommendation — revise before coding.** Begin with an isolated counting model and independent observations. The first draft let current firing, delayed damage and reporting share too much state. The [revised plan](PHASE_1_IMPLEMENTATION_PLAN.md) separates those decisions. A correct ammunition total alone cannot establish that the right target took a hit.

This is a static review of the [same build](GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits). File references are relative to `.game-ref/Seapower-Scripts/Seapower/` unless noted. **Source** means the control flow or data operation is visible in vanilla. **Risk** means a proposed change or a particular sequence could cause the result. **Example** means a worked counterexample, never a measured game result. The [implementation record](CIWS_FIRING.md) tracks the response to this review. The [original screening](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) and its verdicts stand.

## Four decisions before integrating the firing loop

| Decision | Failure if overlooked | Required safeguard |
| --- | --- | --- |
| Which step spent ammunition? | An interception can stop the gun before a later hook counts the shot. | Capture the authorized step before resolution. Settle it exactly once regardless of subsequent target changes. |
| Which earlier shots can arrive? | A restart can cause immediate hits or the final partial step can reduce damage from an earlier full step. | Keep the firing quantity separate from arrival eligibility. Do not replace the resolver's shared local with the current grant. |
| Which target owns the consequences? | Killing A after switching to B can terminate B and release its radar. | Keep overlap handling separate. Prove original context, single kill credit and survival of B before changing it. |
| Which ammunition number is authoritative? | A ship total can jump on restore. Combining two report counters can double expenditure. | Use actual mount loads plus unique reserves for conservation. Verify ship totals and the report independently. |

## Release blockers and checks

### 1. Count the step that began, even if the gun stops inside it

**Source.** `WeaponSystemCIWS.cs:2064–2088` enters the firing block before `ResolveFireTick`. A successful resolution can call `InterceptAirTarget` (1368–1384), notify destruction and run `StopEngage` (1960–1974). That can stop fire and clear the target (351–366, 2279–2302) before the outer block resumes.

**Risk.** A postfix checking only the final firing flag can miss a valid discharge. A stop hook that charges immediately can duplicate the outer debit. Re-reading the target may skip the final cycle increment. Changing the callback order can also change kill reporting.

**Check A01, A05 and B02.** Arrange a kill, final loaded round and volley boundary on the same step in the offline fixture. Cover an ordinary miss and a stop before authorization. Capture mount, ammo, reporting source, entry load, target, applicable discipline band and step identity at authorization. One owner commits once. A stop never creates a debit. Verify one depletion transition and the correct cooling decision even if the target disappears. Do not force a second stop on a gun that has already stopped.

### 2. A firing flag can outlive the decision that set it

**Source.** `WeaponSystemCIWS.cs:1697–1808` can return on distance or missing acquisition without clearing a previous firing flag. The arc and reaction paths explicitly stop. New-start checks occur after alignment. Acquisition can also switch the current and burst targets during fire (689–715). The fixed loop then examines the flag (2044–2066). `BeginEngagement` (957–978) can record an attempt before actual fire.

**Risk.** Treating a retained flag as fresh permission can charge a stale engagement. Re-running native aim or acquisition in a patch can alter random draws, tracking and reaction. Returning early from the whole fixed update can strand reloads or suppress pending arrivals.

**Check A02, B04 and B06.** Use an already-firing mount, then lose range, alignment or acquisition, change target, disable and restore it. Include automatic and explicit tasks. Observe the native action and any continuing stream separately. Block fresh starts while unavailable at both the direct and normal entry points. If an otherwise available mount continues firing after a failed check, record the native discrepancy. Do not silently waive its debit while effects continue or introduce new aim rules in G1.

### 3. The air calculation is a delayed stream

**Source.** `WeaponSystemCIWS.cs:1195–1268,2121–2124` uses one rate-times-step quantity for fresh logging and eligible arrivals. It computes a first-arrival time and has one in-flight target. A gap greater than 0.5 s or a different target resets that timing on fresh fire. An arrivals-only visit can refresh the last-resolve timestamp. A stopped stream also has a travel-time cutoff measured from the stop.

**Example.** A full earlier interval is due while only 0.25 round equivalent remains available for new fire. Replacing both quantities with 0.25 reduces the older interval. In the reverse case, restarting at full rate must not expand an earlier partial interval. Also consider a same-target restart after the preceding tail ended but within the 0.5 s reset threshold. A stale first-arrival time can already be in the past.

**Check A03 and B06.** Compare uninterrupted fire, a short burst ending before first arrival, a gap shorter than flight time, a gap longer than flight time but shorter than 0.5 s, and gaps just below, at and above 0.5 s since the last resolver visit. Include tracking loss and a changing range. Account for quantities before random sampling. No new debit on arrival, no damage in the gap from an invented interval and no extra random draw for an empty interval. Do not compare the scaled observation counter or sampled hits directly with ammunition spent.

### 4. Replaying a hit on A can stop B

**Source.** `BuildBurstContext` reads current geometry, mount and sensor state (`WeaponSystemCIWS.cs:799–888`). `BeginEngagement` resets current engagement statistics and takes a random draw. `InterceptAirTarget` checks destruction but ends the mount's current engagement and calls `StopEngage` (1865–1869, 1960–1974). That cleanup can [clear a shared director](SHARED_FIRE_CONTROL.md).

**Risk.** Temporarily swapping the target, calling the native resolver for A and restoring B cannot undo score, destruction notifications, random draws or cleared radar state.

**Check B06 and D01–E03.** A pending hit on A coincides with B starting. Repeat with A already destroyed by another mount and with A surviving as a wreck. Demand one terminal credit, no new attempt, no changed B tracking or cooldown and no extra director clear. Keep overlap repairs out of the first accounting change. If preservation is unproven, report B06 open.

### 5. The attachment updates before the firing decision

**Source.** `WeaponSystemCIWS.cs:1991–2066` runs the initial stop checks, then updates the mount at 2020, then selects and validates the current target. `CIWS.cs:159–194,237–241,342–365` can emit using the previous firing state and advance existing tracers. It records the target and velocity at creation. The active ammunition is consulted again during flight and collision (193–195, 273–280).

**Risk.** An effect can be emitted before the next decision or spend its remaining flight after firing ends. Disabling the whole attachment loses old tracers. Updating it twice to compensate advances them twice. Changing ammunition underneath a tracer can affect its later handling.

**Check B02, B04 and C01.** Distinguish birth, update and impact by tracer ID. Inspect last round, target loss, reload and disable on an emission boundary. A new tracer needs a valid originating interval. An older tracer may still hit. Do not equate individual tracers or particle emissions with ammunition. Verify the velocity fix once on the original attachment. `CIWS.setMuzzleVelocity` (369–399) also configures particles and caches sub-emitter probabilities.

### 6. Surface impacts have two independent collision risks

**Source.** `CIWS.cs:259–266` skips some colliders and passes a selected hit to `ProcessCollision`. The target check uses that hit, but the explosion point and effect data can use result zero (273–325). After the call, the update stores the tracer again (237–241). No consumed flag is set by the shown hit path.

**Risk.** If the first result was skipped, the accepted target and explosion point may differ. One tracer can remain eligible for another collision on a later step. This does not establish repeated damage in play. Velocity changes can alter which geometry the step crosses.

**Check C01.** Compare one collider with a skipped first collider and a valid second one, then consecutive intersections with one hull. Record selected index, target, blast position, tracer ID and hit-report increments. Separate a pre-existing collision defect from a speed regression. Defer any collision or penetration rule change to a dedicated review.

### 7. Saved ship totals can count onboard ammunition twice

**Source.** `ResourceLoader.cs:1872–1879` sets the onboard reference. `WeaponSystemCIWS.cs:329–338` copies the internal count into the loaded store. `WeaponSystem.cs:692–713` changes loaded ammunition and the ship aggregate. A normal debit does not decrement the internal starting count. On restore, `ObjectBase.cs:11189–11195,11251–11318` rebuilds the ship aggregate from the internal count **plus** loaded entries when the onboard reference exists. A scenario loadout override can also trigger this calculation (`SceneCreator.cs:4890–4914`).

**Example.** An onboard AK-630 with internal count 2,000 and loaded count 1,900 contributes 3,900 to that reconstruction if both fields remain populated. Its loaded store still contains 1,900. This is an aggregate discrepancy. It does not demonstrate that the gun can fire 3,900 rounds.

**Check Q01 and B05.** Compare fresh, partially spent, empty, restored and overridden loads on Udaloy against magazine-fed Kara. Record internal, loaded, unique reserve, ship aggregate and task-force report separately. Do not zero the internal field to fix a display. `WeaponSystemCIWS.RefillAmmo` (2472–2489) uses it to restore onboard ammunition. Isolate any aggregate correction from the firing debit.

### 8. A partial reload is not a new mount

**Source.** `WeaponSystem.cs:603–629` allows a forced reload to return remaining loaded rounds to the magazine first. The UI can call this path in `../SeapowerUI/ViewModels/EngagementMountViewModel.cs:114–116`. `StartReload` (2199–2217) can also mark a linked system reloading. Sharing a magazine alone does not establish linked reloads. Full refill follows a different path in `WeaponSystemCIWS.cs:2472–2489`.

**Risk.** Resetting a 0.75 remainder on every temporary zero lets repeated forced reloads discard fractional expenditure. A second mount can consume the returned stock. A pending fraction must never debit the wrong mount or make a negative supply.

**Check B02–B05.** Force reload with part of a round carried, divert the remaining reserve to the other mount, then restore supply. Retain the fraction with the original mount and ammunition through temporary unloading. Grant zero while unloaded. Verify the transfer separately from true exhaustion, replacement and external resupply. Never initiate an extra reload from the patch.

### 9. A timestamp is not a physics step

**Source.** `GameTime.cs:335–365,391–418` advances mission time on frame updates and increments a 64-bit simulation tick on fixed updates. `GameFixedUpdater.cs:13–18` advances that tick before the task-force update. `GameMain.cs:148–173` can enforce a fixed update. Pause can request one before changing speed (`GameTime.cs:287–309`), and scene initialization forces one (`SceneCreator.cs:683–689`).

**Risk.** Frame timestamps can collapse distinct firing steps. A positive fixed duration alone cannot prove that a paused scene is actively firing. Saved tick numbers are insufficient identifiers across loads.

**Check B01, B05 and I02.** Use live mount identity, a fresh mission/load generation and the simulation tick. Do not persist the duplicate-step marker. Reject duplicate processing before every Guns side effect. Distinguish a final valid step before pause from a repeated paused update. Include 30 to 60 Hz transitions. Three steps at the authored 0.0333333 s and 50 rounds/s give about 4.999995 equivalents. Preserve a genuine remainder. Do not round each step to a whole round or assume every three low-rate steps represent exactly 0.10 s.

### 10. A zero allowance must still end a cycle

**Source.** `WeaponSystemCIWS.cs:1589–1610,1682–1695,1797–1822,2086–2128,2235–2240` reuses one floating-point cycle counter for ranging and volley fire. The applicable band depends on the aim point. Ranging, cooldown and a long restart can reset this counter.

**Risk.** A cap of 40 applied to a cycle already at 60 after leaving the volley band gives a negative allowance. Clamping to zero and returning early can leave the mount firing indefinitely. Resetting the entire counter can erase cooling progress. A fresh start after the 0.5 s boundary can also occur before the later cooldown check.

**Check A05–A06.** Move the aim point across the band in both directions at 39.9, 40 and 60 equivalent rounds. Clamp available allowance at zero. If already at the limit, run the appropriate end transition once, without a fresh grant. Confirm no negative counter, stalled firing state or free restart. Include the 0.5 s boundary, a kill on the final step and simultaneous depletion. Preserve fractional ammunition independently of all cycle resets.

### 11. One expenditure appears in multiple report fields

**Source.** `TaskforceWeaponReportExtensions.cs:232–245,309–335,452–485` updates both `CiwsRoundsFired` and `ProjectileFired`, plus a legacy count. The unit report groups by source and ammunition. It cannot distinguish two identical mounts on the same ship. The helper reads the current ammunition and builds source information on each call.

**Risk.** Adding the report fields doubles a single charge. A correct combined total can hide an incorrect split between two guns. Calling the helper on every positive step increases callback and allocation costs. A delayed flush against a different load can attribute the charge to the wrong round.

**Check Q02, A03 and B02.** Use one mount first, then two mounts firing the same ammunition. Compare a single appropriate field delta with the matching sum of individual debits. Record mixed projectile use separately. Check attribution across saves, source changes and teardown. Measure report cost before choosing any batching. Reject unbounded pending writes or missing settlement.

## Review outcome

The immediate design changes are to separate debit from arrival, preserve fractional progress across temporary reloads, specify zero-allowance transitions and reconcile distinct ammunition views. Keep the [Phase 0 case IDs](../../../tests/manual/SPEAR-Guns-00-Verification.md) and add the boundary conditions above to their future evidence. The existing cases have no new verdicts.

A source discrepancy in the ship total or impact point deserves separate investigation. It does not authorize a global inventory rewrite, collision rewrite or radar change. Treat a new regression in any of those paths as a release blocker. Where direct evidence is unavailable, leave the affected claim open.
