# EW audit and regression checklist

Scope covers the integrated [EW source](../../../src/SPEAR.EW/), [embedded tables](../../../data/ew_tables/), [offline suite](../../../tests/SPEAR.EW.Tests/) and their Sea Power, Radar and CEC interfaces. Baseline `4c38e99`. Each row describes a failure path found by inspection or an offline counterexample. A case in the last column is a way to verify the fix. It does not imply a recorded gameplay pass.

## Signals and passive reporting

Sea Power's `Globals.Frequency` is already a bit mask. The installed assembly and local decompile agree on values 1 through 256 in powers of two. C# masks a 32-bit shift count to five bits. The old encoding therefore mapped 32, 64, 128 and 256 to the same value, while shifting 16 to a bit outside the selector's loop.

| ID | Failure and correction | Regression case |
|---|---|---|
| 01 | High bands collided across focus, relay, link checks and panel labels. All producers and consumers use `EwBands.Mask`. | `Band.*` checks all nine flags, isolated labels, mixed links and C-band selection. |
| 02 | Native jam bearings and fallback tracks bypassed receiver band checks. `EsmInterceptPatch` supplies a filtered receiver-local list at both sites. | Give two receivers different bands. Only an overlapping receiver may report the fallback. |
| 03 | A conformal array reported the commanding slot's bands instead of the visible face. `JammerReception` resolves the face before assigning band and progress. | Rotate between two faces with different bands. |
| 04 | A strong emitter promoted sub-threshold emitters in the same pooled echo. `EsmVisibilityPatch` removes weak entries in the passive scan context. | Combine one strong and one below-threshold radar. |
| 05 | A zero-power band stayed in the emitter list when another system produced the signal. Drop entries with no positive weighted wavelength. | Check a composite radar and muted ECM echo. |
| 06 | RWR capture ran before native filtering and recorded search radars. `HasRadarWarning` applies the game's guiding, target and warning gates. | Use an RWR-only unit near a search emitter. No SEARCH row should appear. |
| 07 | Radar buffer overflow treated unseen emitters as classified. Missing observations now fail closed. | Fill 64 radar slots, then present an unseen emitter. |
| 08 | Current-report queries accepted stale or switched-off receiver data until another scan. `CurrentReceiver` checks power, pending shutdown and freshness. | Switch off after classification and check current reports against history. |
| 09 | Two simultaneous reports with different expiry times could shorten the journal's live interval. Keep the latest deadline. | `Journal.Union` |
| 10 | A same-tick RWR observation could overwrite partial passive identification. Preserve the passive progress and source type. | `Journal.Passive` |
| 11 | Installed but inactive wideband hardware suppressed automatic listening pauses on an operating legacy receiver. Use the active receiver set. | Disable only the wideband receiver and check Look-through availability. |
| 12 | Self-screening continued through listening pauses. Both screening power and radiating queries now observe the pause. | Compare Continuous and Auto during the same pause interval. |
| 13 | `HasNoiseJammer(requireRadiating: false)` treated a switched-off pod as absent. Leave equipment queries to native code. | Compare installed and emitting queries in standby. |

## Fixes and information available to the player

The [ITU spectrum monitoring handbook](https://www.itu.int/dms_pub/itu-r/opb/hdb/R-HDB-53-2008-OAS-PDF-E.pdf#page=55) describes cross bearings from separate direction-finding stations. [Keysight's receiver guidance](https://www.keysight.com/used/rs/en/knowledge/guides/how-to-use-a-spectrum-analyzer) identifies frequency range and sensitivity as detection constraints. These support the qualitative checks. The game thresholds and balance factors remain simulation assumptions.

| ID | Failure and correction | Regression case |
|---|---|---|
| 14 | A jammed unit with no ESM could contribute a synthetic bearing. Require a current passive observation on a working receiver. | Two affected units, only one listening. No shared fix. |
| 15 | A radar detection alone could count as a jammer intercept on the same host. Use emitter-specific observations and avoid labeling radar-only fixes from historical jammer classification. | Turn off a previously classified jammer while the radar continues. |
| 16 | Parked aircraft could participate in airborne fix clusters and C2 disruption. Require flight status. | Repeat with a parked and airborne aircraft. |
| 17 | Triangulation attached the hidden taskforce side to a position fix. Omit the synthetic side component. | Check a new bearing pair before independent affiliation is known. |
| 18 | Unrelated orbits could earn the paired formation bonus. Require a common non-null formation. | Compare opposite headings in different formations. |
| 19 | A pair of bearings intersecting behind one receiver passed a tie. Require a strict forward majority. | `Fix.Behind` and `Fix.Ahead` |
| 20 | An invalid uncertainty became the minimum error. Reject non-finite observations, invalid counts and invalid anchors. | `Fix.Sigma` and `Fix.Bounds` |
| 21 | The 3D profile followed an enemy selection and displayed its private equipment. Limit the plot to friendly units. | Switch from a friendly unit to an enemy. |
| 22 | Beam displays used exact target positions and names before identification. Use live plot estimates and anonymous labels in the profile and group status. | Inspect an unidentified contact, then lose its track. |
| 23 | The 3D profile placed helicopters at sea level. Read altitude from the selected platform. | Select an airborne EW helicopter. |

## Crew, groups, and pod control

| ID | Failure and correction | Regression case |
|---|---|---|
| 24 | One Weapons Free ship authorized another on hold or under manual control. Recheck the chosen candidate's own permissions and range. | `Coordination.Eligibility` plus a mixed-policy formation. |
| 25 | Shot Caller and racetrack orientation treated every other taskforce as hostile. Require a live hostile contact and use plotted geometry. | Place a neutral closer than the hostile. |
| 26 | The lead used a range allowance and a wing used a different squared allowance without vertical separation. Use the inclusive 3D limit. | `Coordination.Range` |
| 27 | A wing could copy a lead target beyond the wing's own range. Release managed assignments that cannot reach the target. | Put only the lead in range. |
| 28 | A bare Jams flag with no object or map point could power up the entire flight. Require a valid assignment. | Clear both target fields while Jams lingers. |
| 29 | Paused Shot Caller ticks could issue new orders. Defer decisions until simulation resumes. | Load paused and examine assignments. |
| 30 | A status label change erased the distinction between temporary EMCON and a manual order. Track both independently. | `Coordination.Manual` |
| 31 | Turning coordination off left managed wing transmissions running. Stop owned tasks and clear the assignment. | Disable coordination during a split, keeping a manual wing active. |
| 32 | A band lease could follow a unit to a new formation or survive a clock reversal. Scope it to the issuing group and valid time window. | `Coordination.Age` |
| 33 | A radar guard or standby member retained the previous target and band. Clear obsolete assignment fields. | `Coordination.Clear` and picket rotation. |
| 34 | The group overlay counted every assigned role as a transmitter, including radar guards. Count radiating equipment. | Compare one jammer and two guards. |
| 35 | Stale formation stations could receive group orders or supply the orbit leader. Validate current membership. | Move a member while the old station still references it. |
| 36 | Destroying the last aircraft during a map pick left the next click captured. Clear orphaned picks. | Destroy the selected solo aircraft before the second click. |
| 37 | Auto-EW could run on parked aircraft or count damaged gear for decisions. Check flight and equipment status. | Park an airframe or disable its only eligible sensor. |
| 38 | Fleet reset retained manual EA mode and hid that override from the policy indicator. Clear both the value and manual latch. | Select a custom mode then reset. |
| 39 | Radar EA could automatically split pods against unseen units. C2 modes could use stale plots and unearned metadata. Gate on live hostile tracks and limit identity-dependent scoring. | Hide the secondary contact, then supply an unidentified track. |
| 40 | Secondary hold used wall time, expiring during pause and ignoring time compression. Use mission seconds and stop holding when splitting is disabled. | `Pod.Hold` |
| 41 | Ceasing a managed pod left its state pointer and count intact. Clear ownership and invalidate sensing. | Stop only the secondary. |
| 42 | A damaged or removed secondary could be replaced while remaining registered. Release the old slot before choosing a spare. | Disable the borrowed pod on a three-pod unit. |
| 43 | Reassigning a previously borrowed secondary to a map point left its old target's incoming list populated. Unlink it before reassignment. | Repeat a native group order while split. |
| 44 | Thermal updates discarded elapsed time above half a second. Integrate elapsed mission time once per unit tick. | Compare equal elapsed intervals across a long frame. |

## Lifecycle, communications and data

| ID | Failure and correction | Regression case |
|---|---|---|
| 45 | Stale incoming entries could continue applying directional noise after cease. Check active radiation and task state in the calculation and panel. | Stop a jammer before the next registry refresh. |
| 46 | Native EMCON bypassed the relay reset used by the EW panel. Handle both in the native order hook and revoke covert permission on transition. | Allow relay while silent, issue native EMCON again. |
| 47 | Relief of C2 isolation could leave a pending alert deferred until the full timer expired. Flush when the effective local-only restriction lifts. | Restore the relay while raw load stays severe. |
| 48 | Losing route compatibility left stale interference in the peer overlay. Remove obsolete jam telemetry. | Jam a pair, then make the link incompatible. |
| 49 | Same-time restarts or later saves could inherit ID-keyed EW state, alert timers, map picks and counters. Reset on `ObjectsManager.Awake` and plugin shutdown. | Reload paused at time zero and compare state. |
| 50 | An empty platform alias matched every generic receiver. Reject empty normalized IDs and bare @. | `Profiles.EmptyAlias` |
| 51 | A broad platform alias shadowed a more specific entry. Select the longest match. | `Profiles.Specific` |
| 52 | Equivalent registration names replayed in the wrong order. Store canonical receiver keys in the bridge. | `Profiles.Replay` |
| 53 | Non-finite resistance could grant full immunity. Ignore invalid numeric input before tier resolution. | `Profiles.NaN` |
| 54 | Code registrations bypassed the INI band and cover limits. Apply bounds in the profile constructor. | `Profiles.Bounds` |
| 55 | A code registration could select an invalid or unsupported EA mode. Use Radar EA when capability or mode is invalid. | `Profiles.Mode` |
| 56 | Dynamic Campaign Mod (`DynamicCampaignMod`), Pacific 2027 (`DynamicCampaignModFork`), and Ninesix (`NinesixEngine`) all install `JammerPatch` prefixes on `AI.UpdateJammerPositioning` / `AI.UpdateAutoJamming` and enforce friendly-cone jammer holds (`AlliedJams`) via `BattleSession`. `SPEAR.EW` raced with DCM on `UpdateJammerPositioning`, hijacked DCM-owned EW aircraft into `EwRacetrackOrbit` at `"Jammer"` waypoints, let `EwShotCallerManager` re-enable held jammers, and allowed off-axis secondary pod splits on allied cone-policed jammers. Added zero-GC `DcmEwBridge` + `DcmJammerPolicy` (`[EW.Compatibility] YieldJammerControlToDcm`, default `true`) yielding positioning, racetrack, ON/OFF/aim control, and allied off-axis splits on DCM-managed units while retaining SPEAR EW physics, band focus, surge, C2 Attack, and ESM/ELINT. | `DcmCompat.Positioning`, `DcmCompat.JamControl`, `DcmCompat.AlliedSplit`, `DcmCompat.Waypoint`, `DcmCompat.GC` |
| 57 | Issue #63 (`0.27.5.0`) AShM terminal tracking audit (`usn_rgm-109e5a` vs `plan_type_055_2020`, `plan_yj-20`, HOJ & salvo saturation): (a) `SelfScreenEmconPatch.ComputeSelfScreenNoisePower` leaked offensive OECM omnidirectionally into active seeker SSJ burn-through when `EwEvalContext.CurrentRadar` was `null` — now falls back to `EwTerminalState.ActiveSeekerMissile`. (b) `EvaluateDefensiveEcmTrigger` let off-axis `Offensive` / tasked `Universal` jammers (`RJZ-XXX_OECM`) hijack terminal DECM telemetry and inflate gate-walk (`237` vs `50`) and lock-break (`24` vs `0`) — now requires `TryMatchAnyBeamForVictim`. (c) `DefendingUnitSalvoState` fixed 16-slot arrays pinned `activeMissiles=16` on large raids — replaced with growable parallel arrays (`32 -> 512`, zero steady-state GC). (d) Upgraded `RJZ-XXX_DECM` from `Deceptive,1,4` (2 ch) to `MultiBeamAESA,3,4` (6 ch). (e) Paused RGPO/VGPO while `inPassiveHoj`; reduced surface HOJ lateral wander (`0.95 -> 0.18 rad/s`); replaced alternating `missileUid & 1` wide-miss side with hash-mixed `ComputeWideMissSideSign`, deterministic per-missile spread (`0.85×–1.35×`), and range-scaled ramp (`3.2 s` > `2.2 nmi`, `1.4 s` close-in); wired `EwConfig.EnableMissileBonusNormalization` via `ResolveRuntimeAntiJammerBonus`. | `CheckAshmTerminalAuditRegression` (256-missile salvo, HOJ RGPO pause, hash-spread wide-miss, bonus toggle, `RJZ-XXX_DECM` tier); live `v0.27.5.0` `[stable]`: OECM OFF `decm={activeMissiles:22, channelCap:6, saturated:true}`; OECM ON `31/32 HIT`, `decm.channelCap=6` (no hijack), `GATE WALK: 237 -> 2`, `LOCK-BREAK COAST: 24 -> 0`, `0` SPEAR errors. |

## Verification

### Live follow-up on finding 45

The initial fix in `ff220d8` still showed interference after a cease order. Sea Power clears the two target fields before refreshing the sensor's `Jams` flag. While paused, that flag could stay true. The live panel also copied the unit's worst recent radar loss for up to 15 seconds, even with no current source. The cease hook now synchronizes the flag after both destinations clear. The live panel and formation indicators evaluate current sources separately from the crew's recent scan history.

The [network case](../../../tests/qa/SPEAR-AIO-Network.json) measures the active count on the paused frame and corridor loss four mission seconds later. On the original build those assertions failed with one active source and 93.28% loss. The expected values are zero for both. The earlier positive checks keep a missing jammer from passing the test.

After rebuilding and deploying the follow-up fix, `SPEAR-AIO-Network` passed (`20261222_142936_849_suite`, 1/1 passed, 27.9s, 55.2 FPS, 0 bridge/DynamicEW/patch errors): `tico_jammed_balanced` = 81.78%, `era_contrast` = 95.55% vs 81.78%, `burn_through_reduces_loss` = 76.03% vs 81.78%, `cease_while_paused` = 0, and `no_historical_loss` = 0. Post-cease UI screenshot (`20261222_143027_325_capture`) confirmed `SPECTRUM CLEAR` and `0%` corridor loss while keeping recent scan history (`Last heard 4 s ago`).

Run `dotnet run --project tests/SPEAR.EW.Tests -c Release` for the portable suite. Run `scripts/build-package.ps1` for all pillars and packaging. Use the [ELINT fixture](../../../tests/manual/SPEAR-ESM-02-Live-ELINT.ini), [passive checks](ESM_MANUAL_TEST.md), [relay checks](COMMS_RELAY_MANUAL_TEST.md) and [crew checks](AUTO_EW_CREW_MANUAL_TEST.md) for integration follow-up. The portable suite uses a mirror of the game's frequency enum. Recheck it when refreshing the game reference.
