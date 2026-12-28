# CEC_mod

[All SPEAR documentation](../README.md)

Add CEC design notes, reference files, and test reports directly to this folder.

- [SPEAR source](../../src/SPEAR.CEC/)
- [Four-mod integration and QA](../Shared/AIO_INTEGRATION.md)
- [Peer link discovery](../Shared/CEC_LINK_DISCOVERY.md) — what CEC, EW and QA can verify
- [Realistic CEC horizon & 1-hop airborne/ship datalink relay](../EW/ANTI_JAM_COMMS_RELAY.md) *(design spec — Bucket #8)*
- [Offline tests](../../tests/SPEAR.CEC.Tests/)
- [Module damage discovery](MODULE_DAMAGE_DISCOVERY.md) — equipment state, repair and CEC reporting

## Equipment diagnostics

[CEC 01 manual test table](CEC_MANUAL_TEST.md) · [Mission INI](../../tests/manual/SPEAR-CEC-01-Equipment-Diagnostics.ini)

Select a platform and press **Alt+F10** or **Ctrl+F10**. **Configured** shows the profile source, tier and links. **Observed** summarizes the current sensor list. Open **Show sensor details** to see individual entries. See the [display conventions and acceptance checks](MODULE_DAMAGE_DISCOVERY.md#diagnostics-implementation).

**Game configuration** shows the selected unit's loaded record count and platform tier. **Show game configuration** expands its library entries, including Workshop contributions. The game and SPEAR use different tier scales. An omitted source flag is marked as a default. **Native link health unknown** remains independent of both configuration and EW results.

## Simulated CEC module

Open **Alt+F10** or **Ctrl+F10** and look for **SPEAR simulation**. [CEC](../../src/SPEAR.CEC/CecModuleSimulation.cs) counts distinct entries in the game's air-search list. A combined-role entry counts once. Surface-only, fire-control-only, helper and synthetic entries do not count. Reported damage of any grade or destruction removes an entry from the intact count until restored. Power state alone never changes the count.

| Intact / total | Effective role | Added refresh delay |
| --- | --- | --- |
| All | Configured | 0 s |
| More than half, fewer than all | Tier 1 → 2, Tier 2 → 3, Tier 3 → Receive-Only | 4 s |
| Above zero through exactly half | Receive-Only | 12 s |
| Zero intact | Offline | No sharing |
| No qualifying entries | Unknown, existing behavior | Unchanged |

Tier 0 remains offline. Bands use counts before rounding. Receive-Only can consume eligible peer tracks and cannot contribute or act as gateway. Existing eligibility rules still apply. Local observations and configured profiles stay unchanged. This is a gameplay estimate independent of [native link health](../Shared/CEC_LINK_DISCOVERY.md).

Each endpoint's EW peer resistance scales by its own fraction. Existing immunity is preserved. Pair range uses the lower fraction once. For an otherwise unlimited pair, degradation uses the larger of the two existing platform range caps as its base. Full recovery restores unlimited reach. The longer endpoint delay applies once to new shared-track acquisitions, loss updates, and reacquisitions after Offline or outgoing Receive-Only blocks, measured in mission seconds from the first observation. Already-held shared tracks stay visible across band transitions and repairs. The timer runs on demand and pauses with the game. The bounded cache evicts the oldest record in a full bucket, so a displaced track must wait again.

- To restore prior behavior, set `RadarDamageDisablesLink = false` under `[CEC.Simulation]` in `BepInEx/config/com.spear.seapower.cfg` and restart. The rule defaults to true for built-in CEC. It works independently of EW and is inactive if CEC is disabled or yields to standalone CEC.

[CEC 02 manual test table](CEC_02_MODULE_DAMAGE.md) · [Mission INI](../../tests/manual/SPEAR-CEC-02-Module-Damage.ini) · [Additional coverage](CEC_MANUAL_TEST.md#simulated-module-follow-up). The earlier passes apply only to the binary rule. The initial damage preset failed. Use the [CEC 03 mission and test table](PROGRESSIVE_CEC_QA.md) for progressive degradation.

The [automated CEC 03 run](PROGRESSIVE_CEC_QA.md#automated-cec-03) checks all twelve cases in a dedicated integrated session and saves per-case evidence for offline replay.

## AEGIS Time-Sharing & BMD Uplink

- **Native own-ship `SPY-1`/`SPY-6`/`SPY-7 → SPG-62` time-sharing (shipped on `main`, `v0.31.0.0`, `Closes #27`):** Launches qualifying SARH+Datalink missiles (`MidCourseCorrection=3`, e.g., `RIM-66C/G/H/K/M`, `RIM-67B/C`, `RIM-156A`, `RIM-162A–F`) onto the own-ship S-band phased-array mid-course uplink so all `SPG-62` X-band CW dishes remain free and silent during boost/mid-course. Hands off to a free/preemptable `SPG-62` dish inside the kinematic terminal window (`AegisTimeShareMath` + `AegisTimeShareManager` + `AegisTimeSharePatch`), with shortest-TTI scheduling, same-target salvo sharing, mechanical slew/settle gating, hysteresis + final-seconds commit lock, foreign-busy protection (e.g., Home-All-The-Way `SM-1`), X-band seeker silence + unilluminated intercept/proximity blocking during mid-course/slew, and Forward Pass fallback when all own-ship dishes are lost or horizon-blind. Dormant when legacy `EgBridge.IsActive` is true; zero new *ExtendedGuidance* dependency. Live QA verified (`T1`–`T5` PASS, `0` SPEAR/CEC errors, `95.8 FPS`) plus a 16× `P-500 Bazalt` saturation raid (`13/16` intercepted, `3` leakers, `2` hits sinking *Bunker Hill*): [CEC 04 test sheet](../../tests/manual/SPEAR-CEC-04-Aegis-TimeSharing.md) · [CEC 04 INI](../../tests/manual/SPEAR-CEC-04-Aegis-TimeSharing.ini) · [CEC 05 Saturation INI](../../tests/manual/SPEAR-CEC-05-Aegis-Saturation.ini).
  - **Key invariants & pitfalls (verified against `[stable]` `0.9.3-261216b+`):**
    - `LaunchTimeCecPatch.ActivateNonLaserGuidanceSystem_Postfix` still runs after `AegisTimeSharePatch.LaunchOnAegisMidCourseArray` returns `false`, and `CanRadarIlluminateSarh(SPY-1A, SM-2)` is `false` — `IsManagedOnMidCourse` must short-circuit it (for in-horizon targets) and forbid own-ship `SPG-62` fallback so launches are never stolen onto `SPG-62` on the launch frame.
    - Stock `usn_cg_ticonderoga.ini` / `usn_cg_bunker_hill.ini` list `SPG-62 #1..4` *before* `SPY-1A` in `AssociatedSensors`; `HasFreeGuidingSensors` and `hasFreeWeaponChannel` must short-circuit when the own-ship MFR is already ON with free channels so vanilla does not wake all four `SPG-62` dishes at launch.
    - Vanilla `WeaponBase.CurrentTarget` returns `CurrentIntendedTargetObject` whenever `!_seeker.IsOn.Value`, and `TerminalApproach.ApproachTarget` + `CheckIntendedTargetProximity` would otherwise roll and detonate a hit inside 1 nmi without CW lock; `SeekerBase.setActive`, `SemiActiveRadarSeeker.searchForTarget`, `CheckIntendedTargetProximity`, and `TerminalApproach.ApproachTarget` must all honor `ShouldBlockSarhSeeker` (deferring the intercept roll with zero `DM.Log` spam until CW settles, and forcing a miss inside `275 m`).
    - Trailing salvo missiles outside their own `exitWindow` must be excluded from Loop 2 (`TerminalWindowMissileIds`) so they stay on `SPY-1` instead of ping-ponging between `SPY-1` and `SPG-62` when a lead missile shares the same target.
    - When `SPY-1` is lost (`!arrayAlive`), missiles already riding an operable `SPG-62` must stay in the terminal dish pool rather than exiting back to a dead mid-course array.
    - Suppress vanilla `Missile.IsGivingRWRWarning` while `ShouldBlockSarhSeeker` is true, and wire `EwWarningManager` to `IsActivelyIlluminating` (plus `targetCount <= 1` without `weaponCount <= 1` for single-target salvos) so targets only get CW LAUNCH warnings when an `SPG-62` beam actually settles.
    - Prune `_targetLost` / `_ignoreCollisions` missiles from `UpdateHost` and return `false` from `IsMidCourseOrWaiting` so overshot/missed missiles self-destruct cleanly instead of holding dishes until fuel exhaustion.
    - Cancel pending `SensorSystem` `_requestDisable` / `_shutDownRequest` / `State.Disable` when `EnsureTerminalDishActive` claims an `SPG-62` dish so `SensorSystem.OnUpdate` cannot shut the dish off mid-illumination on the next frame.
    - **Consort Forward Pass rescue & CW wait-reason labels (`v0.36.1.0`, PR #90):**
      - `HandoffPatch` adds `needsAegisConsortRescue` (outside `EgBridge.IsActive`) so when own-ship marks `NeedsConsortFallback = true` (`EligibleDishMask == 0u` while `SPY-1/6/7` stays alive), `CecCapability.FindHandoffRadar(..., requireTerminalIlluminator: true, excludeHost: currentRadar?._baseObject)` hands the missile to an eligible consort with compatible `UsNatoXBandCw` and real local horizon/LOS (preventing ping-pong back to an own-ship dish rejected for FOV), and re-enables the silenced passive SARH seeker on handoff.
      - `AegisTimeShareMath.ClassifyWaitReason` / `FormatWaitLabel` (zero-GC) distinguishes `Wait CW` (own-ship dishes busy with higher-priority or HATW targets), `No CW LOS` (operable free dish exists, target is horizon/terrain-masked or out of range/alt/FOV), and `No CW Dish` (no operable own-ship dish remains).
      - Verified on `qa_wait_cw_repro.sav`: map contact `7044` (`wp_ss-n-14b`) lagged at `533 ft` while its true altitude was `55.37 ft` (`16.88 m`), `37.64 km` from `Ticonderoga` — beyond `SPG-62` (`35.88–36.88 km`) and `SPY-1A` (`32.64 km`) horizons at Sea State 2 while `SPS-49` (`39.29 km`) kept the track alive.
      - Minor pre-existing quirk noted: `HandoffPatch` evaluates `ConnectionLostForever.Value` inside `linkBroken` without early-returning on `ConnectionLostForever || _targetLost || _ignoreCollisions`, so a dead/overshot missile can briefly be re-linked onto a consort dish before cleanup.
- **SM-3 S-band-only IFTU uplink & BMD cueing *(planned)*:** Enforce S-band mid-course uplink from BMD-capable radars (excluding `SPG-62` CW and surface-only radars such as `eu_SPS-67(V3)`, which currently appear in scanned `06_Missiles.csv` associations for `usn_rim-161b`/`d`) and support off-board Engage-on-Remote handoffs from [`SPEAR.BMD`](../BMD/README.md) space/ground sensors.

## Generate CEC tables

Edit the [seven CSVs](../../data/cec_tables/) in SPEAR. Run `python tools/generate_cec_tables.py --verify` for CSV diagnostics, then `python tools/generate_cec_tables.py` to regenerate and `python tools/generate_cec_tables.py --check` to check parity without writing. Commit the generated [SPEAR.CEC source](../../src/SPEAR.CEC/CecDataTables.g.cs) with its inputs. The [external profile template](../../workshop/cec_profiles.template.ini) remains optional.

## Standalone documentation

Snapshot from [CEC_mod](Standalone/) on 2026-12-12. Build instructions and links to source files may depend on the original checkout.

- [Documentation and supporting files](Standalone/docs/)
- [Knowledge base](Standalone/docs/kb/)
- [Modder guide](Standalone/docs/MODDER_GUIDE.md)
- [CHANGELOG.md](Standalone/CHANGELOG.md)
- [HANDOVER.md](Standalone/HANDOVER.md)
- [knowledge.md](Standalone/knowledge.md)
- [README.md](Standalone/README.md)
- [TASK_CEC_MODULE_DAMAGE.md](Standalone/TASK_CEC_MODULE_DAMAGE.md)
- [TASK_DYNAMIC_RCS.md](Standalone/TASK_DYNAMIC_RCS.md)
- [TASK_PLA_DATALINK_REFACTOR.md](Standalone/TASK_PLA_DATALINK_REFACTOR.md)
- [test_case.md](Standalone/test_case.md)
