# SPEAR Guns · First ten checks

**[Vanilla screening results · 23 December 2026](SPEAR-Guns-00-Vanilla-Results.md)** · P means passed in this screen, I means inconclusive and M means measured. SPEAR remains unrun. Find **SPEAR Guns 00-01** through **00-14** in Sea Power's user missions. Each file is a separate exercise. The numbers in the table link to the mission files.

## Quick start

1. Start with **00-01 Quiet ship**, then **00-02 Phalanx port pass**. Select your ship. Keep it stopped, facing north. Leave radar, weapons permissions and routes as loaded. Use **1×** throughout.
2. Note the starting ammunition. In the air scenarios let the ship defend itself. The contacts are identified by script so you can focus on the guns. Do not order a manual attack. If another weapon joins in, record it and exclude that comparison.
3. Watch the mount status and clock. Port is left when facing the bow. Starboard is right. In **Pause menu → Weapon Report → Our Weapons → By Combat Units**, choose **Values** and record the ammunition row for your ship. For example, **120 (2)** means 120 reported rounds and two attempts. Two mounts can share one row.
4. After the final burst, allow at least 20 mission seconds for the result to settle. Record the final inventory, status and report. End the exercise manually and load the next file fresh. These are open-ended exercises without scripted victory or defeat.

## Mission list and result sheet

Use the same mission in each profile. **V** means vanilla and **S** means the existing SPEAR build. NR means unrun. Enter pass, fail, measured, inconclusive or blocked separately. The [full sheet](SPEAR-Guns-00-Verification.md) has a blank evidence record. The [verification plan](../../docs/internal/Guns/PHASE_0_VERIFICATION_PLAN.md) explains repeat counts and how to judge uncertainty.

| Test case | Mission | How to test | Condition | Expected result or observation | V | S |
| --- | --- | --- | --- | --- | --- | --- |
| Q01 · Quiet state | [01](SPEAR-Guns-00-01-Quiet.ini) | Let Ticonderoga sit for 30 mission seconds. Note stores, then restart once. | No other ship or aircraft. Weapons Hold. | No firing or consumption. The fresh start restores the same inventory. | P · 30.01 s stable, reload matched | NR |
| Q02 · Evidence | [02](SPEAR-Guns-00-02-Port-Pass.ini) | Compare the port Phalanx status, inventory and report before and after the pass. | One aircraft flies north 0.62 nm west of the ship, passing the port beam without crossing to starboard. | Identify the active mount and what the report can show. Record missing timing or reserve details. | I · port flash, 80 spent, report unavailable | NR |
| A01 · Normal fire | [02](SPEAR-Guns-00-02-Port-Pass.ini) | Run again uninterrupted. Watch a complete burst, then record the change in ammunition. | Only the port Mk 15 Block 0 fires. If the target falls too soon, record early termination. | Compare with 50 rounds per second of actual fire. A normal burst and a full volley are different events. | I · 150 spent, active time unknown | NR |
| A02 · Short and long stops | [03](SPEAR-Guns-00-03-Short-Long.ini) | Watch from 35 to 41 mission seconds. Record actual starts, stops and any later deductions. | Two opportunities of different duration. Use only bursts known to fall on opposite sides of 0.2 seconds. | No unexplained missing rounds. A window with no confirmed firing tells us nothing about consumption. | I · 10 spent, short shot unconfirmed | NR |
| A03 · Repeated stops | [04](SPEAR-Guns-00-04-Continuous.ini) then [05](SPEAR-Guns-00-05-Interrupted.ini) | Compare one continuous opportunity with four short opportunities. Start each file fresh. | Same aircraft and approach. Match actual firing time before comparing expenditure. | Check for increasing uncounted rounds across restarts. If elapsed fire is unknown, record inconclusive. | I · 10 vs 0, firing time unmatched | NR |
| B01 · Pause and resume | [02](SPEAR-Guns-00-02-Port-Pass.ini) and [06](SPEAR-Guns-00-06-Cooling.ini) | In 02 pause during fire. In 06 try again during cooling. Take two readings ten real seconds apart while paused. Repeat both without pauses. | Three staggered approaches in 06 give the mount additional chances to show cooling. | Clock, ammunition and cooldown remain fixed during pause. Resume once. If cooling never appears, leave that part unverified. | I · two stable pauses, cooling timer hidden | NR |
| D01 · One shared track | [07](SPEAR-Guns-00-07-Shared.ini) then [08](SPEAR-Guns-00-08-Outer-Arc.ini) | Watch Udaloy's two port guns against a single aircraft. Compare the beam approach with the approach near the stern. | At −90° both guns bear. Near −165° only the wider port arc should bear. Evaluate before the aircraft crosses overhead. | One target may use both guns. Record the active mounts at the actual observed bearing. | P · two flashes at −90°, aft only at −165° | NR |
| D02 · Two targets | [09](SPEAR-Guns-00-09-Two-Tracks.ini) then [10](SPEAR-Guns-00-10-Staggered.ini) | Follow each aircraft and each port gun. Compare with 07. In 10 the first aircraft approaches through the wider arc, the second through the overlap. | The guns share one Bass Tilt radar. Confirm whether they actually split targets and which tracking mode each uses. | Two guns firing alone cannot prove simultaneous radar support on two targets. If support or assignments are unclear, mark inconclusive. | I · both targets engaged, radar allocation hidden | NR |
| D03 · Independent sides | [11](SPEAR-Guns-00-11-Udaloy-Beams.ini) / [12](SPEAR-Guns-00-12-Ticonderoga-Beams.ini) / [13](SPEAR-Guns-00-13-Bunker-Hill-Beams.ini) | Watch both beams before the aircraft cross. Record first fire and overlap by side on each ship. | Udaloy has separate port and starboard directors. Ticonderoga and Bunker Hill have Block 0 and Block 1 Phalanx respectively. | Look for independent operation on each side. Check arcs, status and timing before interpreting any delay. Record each hull separately. | I · overlap seen on two ships, third uncertain | NR |
| G01 · Ready loader | [14](SPEAR-Guns-00-14-Mk45.ini) | Watch the forward Mk 45. Record mission times for shots 16–25 and any reload message. | One order with a salvo value of 30 is scheduled at 35 seconds. Vanilla continued past 30. A stationary support ship is 4 nm away, 30° right of the bow. | Compare the gap from shot 20 to 21 with adjacent shot intervals. Report the observed pause without assuming how long it must be. | M · 59.94 s gap vs 3.01 s typical | NR |

## Special handling

**03–05 · Timing.** The same aircraft starts 3 nm to port and approaches on the beam. At 26 seconds the exercise changes the opposing side to neutral. The scenario then briefly restores hostile status at the times below and returns to neutral after each window. The ship retains Weapons Free. Avoid fast-forward. Use the mission clock, not time since the file was selected.

| Mission | Scheduled hostile intervals in mission seconds | Combined opportunity |
| --- | --- | --- |
| 03 | 38.00–38.12 and 39.00–39.36 | 0.48 s |
| 04 | 38.00–38.48 | 0.48 s |
| 05 | 38.00–38.12, 38.40–38.52, 38.80–38.92 and 39.20–39.32 | 0.48 s |

One Block 0 mount would fire about **24 rounds** if it fired at full speed throughout 0.48 s. Use this as a reference only. The timers change permission and the ship can take time to aim or reacquire a target. See [how to interpret the 10-round result](SPEAR-Guns-00-Vanilla-Results.md#phalanx-block-0-and-the-10-round-result).

Frame timing, cooling and early target loss can shorten or erase a burst. If the mount fires before 26 seconds, record that separately. If the timers or interface cannot resolve a short burst, save the evidence and mark it inconclusive. The report and inventory both use the same debit, so agreement between them cannot rule out a missing burst.

**07–13 · Radar checks.** Watch the approach, before targets cross the ship. The wider Udaloy port arc contains the narrower one. The staggered mission encourages a split but cannot force one. The scenario identifies contacts for both player and AI comparisons. It cannot establish that the ship discovered them independently. In each two-aircraft exercise, one aircraft flies at 500 ft and the other at 650 ft.

**14 · Gun order.** Leave Ticonderoga on Hold. The trigger requests an explicit gun engagement. End the observation manually after collecting the required shots and allowing any relevant impacts to resolve. The salvo value did not stop the gun at 30 in the vanilla screen. Wait for the order and any training delay. If no task appears after the target is identified and the trigger has passed, record the automatic case as blocked. For a separate manual observation, select the 127 mm gun and order 30 rounds against the support ship only after confirming no pending order. Never stack the two orders. If the target is lost or a new order is needed around shot 20, exclude that interval.

## What the files change

- Original game units only. No extra mod or Guns implementation is required by these scenarios. Daylight, clear weather, sea state 2 and trained crews are common to the set.
- Air missions use a common Il-38 with the Empty loadout and Weapons Hold, including on the opposing exercise side against Udaloy. The aircraft use the stock loiter setting. Record actual speed and route. Same-nation opposition is intentional for a matched comparison.
- Air missions request the ship's missile launchers used for air defense and conventional guns offline at mission start. The ship keeps its CIWS and sensors. In 14 the aft gun and competing launchers are disabled, and the target's propulsion is disabled. Check those states after unpausing.
- The scripts provide contacts and opportunities. They do not score a test, guarantee a shot or expose internal director ownership. The other 27 Phase 0 cases remain outside this mission pack.
