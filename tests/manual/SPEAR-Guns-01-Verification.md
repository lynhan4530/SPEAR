# CIWS firing and ammunition · Live review

## Stable 0.29.0.0 · automated live QA (2026-12-26)

Tested `c6af832` (merged with `origin/main` `604d41f` / `0.28.1.0`, bumped to `0.29.0.0`, including forensic fixes to `CiwsMountState.Available` and `CiwsMountState.Settle` / `CiwsFlight.Arrived`) on Steam `[stable]` build `27444012` via `seapower-qa` (Keel `0.9.1` + SPEAR `0.29.0.0`, `SPEAR.stable.bin` selected, 10/10 Guns hooks installed, 0 patch errors, 0 SPEAR errors). Full 174-mod Workshop smoke test confirmed clean `StockMount.Supported` skip when third-party mods (`Euromod - Anchorchain Expansion Pack`, `helicopter_loading`) override stock hulls/ammo. Original `usersettings.ini` and `Keel-modlist.ini` restored with matching SHA-256 hashes. Frozen `release/default-0.9.3` payload untouched.

| Case | Evidence from seapower-qa (0.29.0.0) | Status |
| --- | --- | --- |
| A03 · [Interrupted windows](SPEAR-Guns-00-05-Interrupted.ini) | Both `usn_cg_ticonderoga/WeaponSystem9` & `WeaponSystem10` qualified. Ran through `38.00..39.32 s` at `1×` with 0 overlap-capacity warnings and 0 Guns/SPEAR errors (`Il-38` held fire on `[stable]` inside that window, matching prior note). | **PASS** (0 errors; stream retention verified offline across 8 interruptions) |
| B06 · [Phalanx switch](SPEAR-Guns-01-PhalanxSwitch.ini) | Both Ticonderoga mounts qualified. Engaged `[7001] Il-38`, switched to `[7002] Il-38`, fired `265` rounds (`1978 -> 1713` loaded, ship UI `19735 20mm APDS`, magazine `36044` untouched). Screenshot `224356_901.png`. | **PASS** |
| B06 · [Bristol overlap](SPEAR-Guns-01-Overlap.ini) | Both `rn_ddg_bristol/WeaponSystem4` & `WeaponSystem5` qualified. Engaged `[7002] Il-38`, fired `35` rounds (`120 -> 85` loaded, magazine `15760` untouched), 0 Guns errors. | **PASS** |
| B04 · [Bristol offline](SPEAR-Guns-01-Offline.ini) | Fired `29` rounds before `14 s` disable (`120 -> 91`), paused completely (`02:34 -> 02:40` hit gap), resumed after `18 s` enable (`91 -> 79`, `41` total fired), 0 Guns errors. | **PASS** |
| B03 / B05 · [Bristol partial reload + save/load](SPEAR-Guns-01-Partial.ini) | Started `120` loaded + `7` shared reserve (`127` total). Emptied port to `60` loaded + `7` reserve, saved `qa_guns_partial.sav` (`RemainingReloadTime=4.130465`, `SpearCiwsCarryV1=usn_cal_20mm|0`, `WeaponReport` `60` fired / `27` hits), loaded save, reloaded once to **`67` aboard / `0` reserve** (UI `67 20mm`). Pre-existing vanilla duplicate targetless orders on reload observed as documented below. Screenshot `224657_639.png`. | **PASS** for accounting & reload |
| C01 · [Udaloy onboard total](SPEAR-Guns-01-UdaloyFree.ini) | All 4 `wp_bpk_udaloy/WeaponSystem10..13 AK630 wp_cal_30mm` mounts qualified. Ship total **`8000`** (not doubled to `16000`), 0 Guns errors. | **PASS** |
| H03 · [Late Harpoon](SPEAR-Guns-01-LateHarpoon.ini) | Port Phalanx enabled at `88.75 s`, fired `60` rounds (`1978 -> 1918` loaded, UI `19940 20mm APDS`). Single clean impact event (`HIT`), 0 false interception credits, `127.5 FPS` (`7.86 ms` avg / `11.58 ms` max), 0 SPEAR/Guns errors. Screenshot `224817_589.png`. | **PASS** |

---

## Earlier stable 0.27.1.0 live QA (2026-12-25)

**Stable 0.27.1.0 · live QA on 2026-12-25 · manual approval pending.** Tested `11672a4` with main through PR #50. The loader selected `SPEAR.stable.bin` on Steam build `27444012`. Keel reported SPEAR 0.27.1.0 and all ten Guns hooks with zero patch errors. The frozen default binary was unchanged.

## Stable results

| Case | Evidence from seapower-qa | Status |
| --- | --- | --- |
| B06 · [Bristol overlap](SPEAR-Guns-01-Overlap.ini) | In two runs, all 21 pending steps arrived on A on 21 distinct ticks after B took the flight slot. A retained its original aim error in each run. The first full load gave 864 firing steps, 864 arrival steps, 60 rounds spent and 60 reported. The [single target](SPEAR-Guns-01-Single.ini) gave 20 of 20. | **PASS** |
| B06 · [Phalanx switch](SPEAR-Guns-01-PhalanxSwitch.ini) | B was selected before A’s first arrival. A received 16.66670 round equivalents from 20 steps on both runs. B fired after the native reaction period. The [control](SPEAR-Guns-01-PhalanxAlone.ini) delivered 18 of 18. | **PASS** |
| B05 · Save when reload starts | Bristol restored 5.000 s, carry 0.805559, 7,999 aboard and one fired. After reissuing the order, 50 firing steps added 3.47223 round equivalents and debited four including carry. | **PASS** for accounting |
| B05 · [Partial reserve](SPEAR-Guns-01-Partial.ini) | Restored 3.135062 s, zero ready on port and seven in reserve. Port then loaded seven once. The ship retained 67 aboard and 60 fired. | **PASS** |
| B02–03 · Transfer | Forced reload returned 59 to the magazine. Ready changed from 59 to zero and reserve from 7,880 to 7,939. Total 7,999 and report one stayed fixed. | **PASS** |
| B04 · [Offline](SPEAR-Guns-01-Offline.ini) and damage | Port held 31 ready and 29 fired for 4.018 s offline. Inoperability stopped another burst after six steps. Repair and a new order resumed firing. | **PASS** for these states |
| H03 · [Late Harpoon](SPEAR-Guns-01-LateHarpoon.ini) | In a controlled late-fire run, a wreck reached the ship with two hits on the missile, one ship impact event, no CIWS credit and a native damage input of 24.75 against 49.50 intact. In another run a fourth hit destroyed the wreck and generated one credit. | **PASS** for both observed outcomes |
| Post-kill fire | A Phalanx kill at 197 reported rounds continued to the 250-round limit. The report rose to 250, stock fell to 19,750, cooldown started at 10 s and the sampled quantity stayed at 150.00026. | **PASS** |
| C01–02 · [Udaloy](SPEAR-Guns-01-UdaloyFree.ini) and [Kara](SPEAR-Guns-01-KaraFree.ini) | All four Udaloy mount speeds changed from 1,100 to 900 m/s. All four magazine-fed Kara mounts stayed at 900 m/s. The tanker orders remained idle in both versions. | **Partial** · speed at initialization only |
| Restored targeting orders | The forced-reload save produced repeated orders without a target. A separate save made and loaded with 0.27.0.0 also restored three tasks sharing one ID without a target. | **Open** · reproduced without Guns |

### Test conditions and limits

- The stable game held fire during the earlier inbound Phalanx window. The revised pair uses outbound aircraft, disables the opposite gun and changes relations at 36.00, 36.35 and 36.43 s. The first switch selected B at about 36.44 s, delivered A at 36.64 s and opened on B at 39.45 s. The two Bristol aim draws for A and B were 2.56005621 and 0.4359273 in the first run, then 0.741674542 and 0.492192149 in the repeat. Neither pair crossed targets.
- The Harpoon reached the ship before the old 96 s trigger. The revised mission enables port at 88.75 s. For the controlled wreck trial the temporary QA bridge marked zero-load chaff launchers empty. The unassisted timing trials ended in water collisions and do not count as impacts. The gun and missile outcomes remain probabilistic. Count combat events, since one hit can invoke the damage helper twice.
- For the independent reload control, SPEAR 0.27.0.0 initially read zero seconds and began reloading on the next update. On the candidate, clearing stale orders and issuing one fresh attack after restore let us measure the carried fraction. No order reconstruction changes were made.
- All live actions used seapower-qa with Keel, US Naval Aviation and SPEAR. Tests used at most 10× with physics approximation off. A temporary bridge logged timing, sampler inputs, inventories and reports and used native actions for forced reload, damage, repair and saves. No invalid-fire or capacity warnings were observed. The BepInEx Unity log writer startup error remained, but bridge observations were available. The original bridge, installed package and settings were restored.
- Still open for manual review are a terminal kill on A after B has already opened fire, coverage beyond six pending streams, other damage grades, simultaneous interceptors, tracer flight and the full control matrix. The [previous mission versions](https://github.com/lynhan4530/SPEAR/tree/f6e18f5/tests/manual) correspond to the historical timings below.

## Earlier live builds

**Draft, manual approval pending.** Testing on 2026-12-23 used seapower-qa with Keel, US Naval Aviation and SPEAR. No manual input or forced hit outcomes. The [vanilla screen](SPEAR-Guns-00-Vanilla-Results.md) is a separate baseline. The remaining comparisons are in the [release matrix](../../docs/internal/Guns/PHASE_0_VERIFICATION_PLAN.md).

- Original accounting build `732eae2` had eight hooks. The retest used code revision `27715e0`, ten active hooks, zero patch errors and packaged DLL SHA-256 `E71599A65480E41B09728F06DBA938C63E22214185E15B7495A96623B71290E0`. Game assembly SHA-256 `5E9D1A19FB48FEFDC1647EEAB028021085DC3F34D6151591EC2C6865503A8B44`.
- A temporary local QA bridge recorded the mount, target IDs, clock, actual fresh resolver steps, loaded and shared stores, ship aggregate and native unit report. The retest also recorded the unscaled quantity entering the native expected-hits calculation. It did not replace the sampler. Force reload, damage, repair and a save used native actions in dedicated test copies. The production DLL contains no observation hooks or test actions.
- Each log time below uses the game's mission clock, which can continue between loads. The Phalanx firing step was 0.0166666955 s. The decisive switch used 1× during engagement. Other screening runs requested 5× or 10× and allowed native time limits. No physics approximation. BepInEx reported a Unity log writer startup error. The bridge and SPEAR logs remained available with no Guns errors or recorded invalid firing. Check actual steps as relationship triggers can straddle simulation ticks.

## Follow-up verification · 2026-12-24

Tested branch revision `7424b41` through seapower-qa, with Keel, US Naval Aviation and SPEAR. The build had ten active Guns hooks and zero installation errors. All seven offline suites, 25 Python checks, 50,838 Guns accounting and IL assertions and 86 isolated detour assertions passed. The rebuilt DLL's SHA-256 was `F42EAEC395B1A22822DDAE11B9F9499A76EAA22AE1A0F51A695DD55E3240883C`. The prior package in the feature worktree had another hash. The compiled instructions for all 103 Guns methods matched. BepInEx logged a Unity log writer startup error and Keel logged a Workshop changelog fetch warning. Bridge logs were available. No invalid fire or overlap-capacity warnings were observed.

| Test case | How to test | Condition | Expected result | Status |
| --- | --- | --- | --- | --- |
| B06 · Replacement | Compare [Bristol alone](SPEAR-Guns-01-Single.ini) with [Bristol overlap](SPEAR-Guns-01-Overlap.ini). | The second contact becomes hostile at 38.78 s. Check the flight slot and the target passed into the native calculation separately. | A's pending burst reaches A while the gun is already firing on B. | **PASS** (live 2026-12-24, 21 of 21 and 14 of 14 intervals reached A after B opened) |
| B05 · Same tick | On a Bristol port gun, force a reload during a burst and save before the next weapon update. | QA bridge used the native actions on the same tick. | Restore the full five-second timer and fractional ammunition. | **PASS** (live 2026-12-24, 5.000 s and 0.805559 restored) |
| B05 · Partial reserve | Save [Bristol partial](SPEAR-Guns-01-Partial.ini) after depletion with seven rounds in reserve. | Check the reload, inventory and unit report after loading. | Continue once and transfer seven without charging. | **PASS** (live 2026-12-24, 3.146 s left, 67 aboard, 60 fired) |
| H03 · Late missile damage | Run [late Harpoon](SPEAR-Guns-01-LateHarpoon.ini). | Track a single missile through wreck state to impact. | No false interception credit or duplicate impact event. | **PASS** (live 2026-12-24, one wreck reached the ship with reduced power) |

In the pre-fix switch the gun began firing at B at 86.616, before A was due at 87.095. None of A's last 19 steps arrived. In the new run Bristol W4 fired 21 steps at A from 38.226 to 38.591. B took the flight slot at 38.993. All 21 delayed intervals were attributed to A from 39.473 to 39.797 while B remained selected. B's first arrival followed at 40.210. The report and native calculation reconciled to 60 rounds across 864 firing steps. A second run delivered all 14 pending intervals to A after B opened. The A-only control delivered 140 intervals for 140 firing steps. No A kill occurred in that overlap. The earlier Phalanx case below demonstrated a terminal A hit during B's reaction.

The immediate reload saved an empty mount with 7,939 rounds in reserve and one spent. On restore the ready load rose to 60 after 5.013 seconds, leaving 7,879 reserve, 7,999 aboard and still one spent. The partial reload transferred seven after 3.162 seconds. Timings are subject to simulation-step rounding.

## H03 · Missile damage and wrecks

The [late Harpoon setup](SPEAR-Guns-01-LateHarpoon.ini) uses a stationary Ticonderoga and a Spruance launching one RGM-84A from the port beam. Variants enabled the port gun at different times. The QA bridge marked the empty chaff launchers empty because the native ready check can still allow a cloud after a zero-ammunition override. This fixture adjustment is absent from the production DLL. Exclude diversions in manual runs. The close timing varied with launch and simulation timing. No hit or wreck was forced.

- A normal interception had one native credit and 167 rounds reported. In a late-fire trial, missile 22 took two hits and then another three before a single terminal credit. The report showed 35 rounds and the ship retained 19,965. Neither trial recorded a wreck transition.
- A separate missile with one recorded hit collided with water. Another run recorded a direct hit on the ship without a CIWS kill. Do not count damage-function calls as impacts. The native blast handler queries weapon damage in two places. Check the combat events and target ID.

**PASS** (live 2026-12-24, one observed wreck impact). With port enable at 96.0 s, missile 22 entered the wreck state at 2071.448 with three hits and 1.555 recorded damage. It received two more hits and remained a wreck at 26 m. The native damage input was 24.75 compared with 49.50 in an intact impact. Event 649 recorded one ship hit, 650 identified collision as the cause and 651 logged object removal. The defender's damage reading rose from 0 to 62.52318. No CIWS interception credit appeared. The unit report showed 59 rounds fired and ship inventory fell from 20,000 to 19,941. Repeated damage-state updates with unchanged hit totals are not additional hits. This single case establishes the observed lifecycle. It cannot establish a kill rate.


## Prior B06 evidence · 2026-12-23

The original [two-track](SPEAR-Guns-00-09-Two-Tracks.ini) and [staggered](SPEAR-Guns-00-10-Staggered.ini) missions switched after a kill or split the targets between guns. For a reproducible switch, [Phalanx control](SPEAR-Guns-01-PhalanxAlone.ini) and [Phalanx switch](SPEAR-Guns-01-PhalanxSwitch.ini) end A's hostile window at 38.55 s. Only the latter makes B hostile at 38.78 s. Use Ticonderoga's port WeaponSystem9. Inspect at least 20 seconds after the last burst.

Before the fix, A was due at 1026.045. The mount selected B at 1025.578 and produced zero A arrivals. B took the flight slot at 1028.599. The A-only control had 18 arrival visits. In the first corrected run A was due at 39.328, and B was selected at 38.782. The first A arrival was at 39.349. At 39.665 the native intercept credited A exactly once and retained B as current. Stores and reported expenditure remained at 966 and 23. B opened at 41.787, received its first arrival at 43.085 and was intercepted at 44.242. The final report showed 147, the ready load 842 and the ship total 19,853. No other mount fired.

| Run | B selected | First A arrival while tracking B | A round equivalents sampled | B began firing | Final debit and report |
| --- | ---: | ---: | ---: | ---: | ---: |
| Phalanx 1 | 38.782 | 39.349 | 16.66670 before A was destroyed | 41.787 | 147 |
| Phalanx 2 | 99.595 | 100.093 | 25.83338 of 25.83338 | 102.655 | 270 |
| Phalanx 3 | 166.860 | 167.360 | 26.66671 of 26.66671 | 169.891 | 245 |
| Udaloy W11 | 312.215 | 314.930 | 40 of 40 | 317.268 | 455 |

The three corrected Phalanx A-only controls delivered 29, 30 and 33 intervals from 29, 30 and 33 firing steps respectively. The Udaloy test adapted 00-10 to keep only WeaponSystem11 active and changed the two contacts' relations at 46.68 and 47.12 s. The matching single-contact run and switch both delivered all 40 rounds in 29 steps. The final fractional amount respected the ranging ceiling.

These earlier runs only covered the native reaction window. The follow-up above covers actual slot replacement. Independent director observations remain open. Do not extrapolate a kill probability from these runs.

## Ammunition and lifecycle evidence

- **Phalanx** · At 24 steps (0.4000007 s), mission 04 and the first three bursts of 05 both left 969 ready, 18,022 in reserve, 19,980 aboard and 20 in the report. The fourth burst took 05 to 31 steps and 25 whole rounds. The corrected resolver delivered 24 and 31 intervals respectively. Before the change a 20-step interrupted run produced 63 arrival increments.
- **Bristol** · The initial 127 rounds were split 60 + 60 + 7. Port reached zero after 864 firing steps. Five seconds later it took seven from reserve. At step 965 the port gun was empty, starboard still held 60 and the report showed 67. In a separate forced reload the port gun returned 59 after spending one. The reserve changed from 7,880 to 7,939 and then 7,879 on reload. Total 7,999 and report one were unchanged through the transfer. A sibling draining that reserve was tested offline only.
- **Availability** · Port held 54 ready and six fired from the disable at 674.471 until re-enable at 678.430. The inoperable test stopped after six steps with no whole debit. Repair completed at 629.342. The previous order had ended, and a new order opened fire at 631.809. These tests did not exercise all damage grades.
- **Velocity** · Both builds recorded 900.00 m/s at tracer creation against surface targets and aircraft. All 36 Udaloy and 30 Kara surface samples on retest measured 900.00 m/s. The round's air input was 900 m/s on each. This does not establish collision attribution or effects on a moving ship.
- **Save and load** · On Udaloy the first build saved 1,980 on the firing gun, 7,980 total, 20 fired and 0.8333693445 carried. Both builds restored those quantities. On Kara the retest saved and restored 1,991 ready, 12,000 in the shared reserve, 19,991 total, nine fired and 0.7222390274 carried. The first fresh step after each load charged two rounds. The next complete 40-round ranging burst brought the reports to 60 and 49 respectively. The Bristol follow-up above covers saves during reload.

## Manual test matrix

Use the [14 baseline missions](SPEAR-Guns-00-First-Review.md) and the linked setups below. Start fresh except for restoration, repeat the controls at 1× and observe the gun after the last shot. Keep the game version, difficulty and loadout fixed for comparisons.

| Test case | How to test | Condition | Expected result | Status |
| --- | --- | --- | --- | --- |
| Q01–02, A01 · Ticonderoga | Run 01, then 02. Compare the port gun, reserve and Weapon Report before and after. | Quiet ship for 30 s, then one Block 0 firing. | No idle change. Expect 50 rounds per second of confirmed firing. | Pending · stable 02 did not fire in the observed window |
| A02–03 · Short bursts | Compare 04 and 05 with measured firing steps. | Block 0 at 50 rounds/s. The four hostile windows can be shorter than requested. | Debit only actual discharge. Each unbroken flight should deliver at most its tracked amount. | Offline only · stable live repeat pending |
| A04–05 · Bunker Hill | Use 13 and compare with 12. Establish one mount’s firing timeline separately. | Block 1 at 75 rounds/s, Block 0 at 50. | At 0.48 s expect 36 versus 24. Full volleys of 375 and 250 each require 10 s cooling. | Partial · Bunker Hill selected targets but did not fire in the observed window |
| A06 · Udaloy and Kanin | Use 07–08 on Udaloy. Repeat with Kanin under the Air card. | Follow the approach through 1,600 m and back out. Kanin setup needed. | AK-630 ranging stops at 40, volley at 400. AK-230 uses 100 without AK-630 ranging. No stalled or negative cycle. | Partial · Udaloy acquired a target. Ranging and Kanin still pending |
| B01, I02 · Clock | Pause during fire in 02 and cooling in 06. Repeat at effective 5×. | Two samples ten real seconds apart. Verify actual time scale. | Frozen while paused. Resume without a repeated charge. A compressed run forced to 1× stays unverified. | Pending · no matched pause and speed comparison |
| B02–03 · Bristol | Use [Bristol partial](SPEAR-Guns-01-Partial.ini) and [Bristol offline](SPEAR-Guns-01-Offline.ini) with a forced reload before the disable. | 60 ready on each mount. Seven reserve in the partial case. | Port fires 67 and retains no reserve. A manual unload transfers ammunition without a debit. | **PASS** (stable live 2026-12-25, transfer conserved 7,999 aboard and one reported) |
| B04 · Availability | Run [Bristol offline](SPEAR-Guns-01-Offline.ini). Repeat with damage and issue another order after repair. | Disable at 14 s, enable at 18 s. For damage, check actual inoperability. | No fresh fire while unavailable. Resume after enable or repair and a valid order. | **PASS** (stable live 2026-12-25, no fire offline or inoperable, fresh order resumed after repair) |
| B05 · Save | Save during partial fire in 07, then repeat with magazine-fed Kara. Load the save and verify the next firing step. | Check the loaded count, shared reserve, aggregate, saved fraction and report before resuming. | No duplicated onboard capacity, missing fraction or repeated debit. | Partial · stable Bristol reload passed. Udaloy and Kara save repeats pending |
| B06 · Target switch | Compare [A alone](SPEAR-Guns-01-PhalanxAlone.ini) and [switch](SPEAR-Guns-01-PhalanxSwitch.ini). | B selected before A arrives. Confirm the original flight slot. | A can arrive without stopping B or charging twice. | **PASS** (stable live 2026-12-25, 20 of 20 steps in both switches, Bristol 21 of 21 twice) |
| C01–02 · Velocity | Compare [Udaloy](SPEAR-Guns-01-UdaloyFree.ini) with [Kara](SPEAR-Guns-01-KaraFree.ini). Repeat against aircraft. | Both at rest. Use the same wp_cal_30mm round. | 900 m/s for both. Preserve the magazine path and air input. | Partial · stable initialization passed, no surface tracer flight observed |
| D01–E03, G01, H02, I01 · Controls | Reuse 07–14 and remaining setups in the full case sheet. | Director sharing, Mk 45, fuzes and 20 eligible inbound trials per profile. | Report interference, changes to attempts, wrecks and outcomes. No kill quota. | Pending · full control matrix |

In **Pause menu → Weapon Report → Our Weapons → By Combat Units → Values**, record the fired count separately from attempts in parentheses. Count a shared reserve once. Use actual firing steps as the independent measure. If only flashes, triggers or inventory changes are observable, mark the timing comparison inconclusive.

Keep this build unmerged until the release checks and manual review are complete.
