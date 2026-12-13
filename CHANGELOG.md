# SPEAR changelog

## Unreleased

- Added **Compass Call C2 Attack, Conformal `ArrayGroup` Body-Sector Routing & External `ew_profiles.ini` Bridge** ([guide](docs/EW/COMPASS_CALL_C2_ATTACK.md), [manual test sheet](docs/EW/COMPASS_CALL_MANUAL_TEST.md), [template](workshop/ew_profiles.template.ini)):
  - Added **EA MISSION MODE** (`C2 Attack` default | `Hybrid` | `Radar EA`) in **Radio Routine → Electronic Warfare** for C2-capable EW aircraft (hidden on non-C2 units), dedicated pure-`C2 Attack` band power allocation (`VHF`/`UHF`/`L`/`S` active, high radar bands inactive), incoming **C2 disruption** badges in **Incoming Spectrum Picture**, distinct tactical map beam colors, and F10 live target/face telemetry, reload diagnostics, and verbose `[DynamicEW][C2]` logging.
  - Added 4-layer C2 Attack simulation (`C2AttackMath`, `EwC2AttackManager`, `C2AttackPatch`): bounded native `ReactionTime` OODA slowdown & slot reduction (respecting native OODA difficulty OFF and capping automatic CIWS mounts at `1.15×`), Heavy/Severe remote-orient/datalink-source/deconfliction blocking and Severe local-plot isolation (SATCOM capped at `Light`), boosted standoff VHF/UHF/L/S datalink & missile-uplink jamming with pitbull active-seeker isolation, Counter-ARM reaction/blink/umbrella disruption, bounded AI CAP/airstrike launch and taskforce-alert sensor deferral, and AI `C2Attack`↔`Hybrid` mode evaluation (supporting both unit-targeted and `Weapons Free` geo-targeted jamming).
  - Added conformal multi-face **`ArrayGroup`** + body-relative **`SectorDeg`** routing (handling `±180°` wrap-around without fake multi-pod stacking), plus `<ModRoot>/ew_profiles.ini` / `ew/*.ini` external mod loading and the public `DynamicEwMod.Data.EwCapabilityBridge` C# API.
  - Fixed radar-off AI offensive EW aircraft being deadlocked from `Weapons Free` auto-jamming / standoff positioning under strict EMCON (now blocked only by explicit forced EMCON `_excludeFromAIRadarRoutine`), and fixed `:0.1` range formatting typos in EW debug/3D overlays.
- Added **EW Epic #2 Part A (Counter-ARM SEAD, 2-Site Blinking & 3-Gen ARMs)** ([design](docs/EW/EPIC_2_COUNTER_ARM.md), [manual test sheet](docs/EW/COUNTER_ARM_MANUAL_TEST.md)): crew-delayed `Off` / `Auto-Shutoff` / `Blinking` controls in **Electronic Warfare** strictly for land SAM sites and ground radars (`LandUnit` only — ships and aircraft excluded), strict observable-kinematics + RWR "Probable ARM" classification (no hidden missile-type peeking before positive ID), self-defense radar-hold triage (anti-missile SAMs intercepting inbound ARMs, defending against non-ARM strikes or close attackers, and completing active SAM engagements), AI `CheckForRaiseAlert` radar-enable suppression when triage decides `GoDark`, and 3-generation ARM seeker behavior (Gen 1 no-memory/blinking seduction, Gen 2 INS coast, Gen 3 terminal MMW fallback). Offline-verified including 0-byte steady-state GC; live in-game verification pending player testing.
- Fixed Offensive/Universal ECM pods (such as the EA-6B Prowler's `AN/ALQ-99` and Workshop pods with `NoiseJamPower > 0`) showing `"0"` / no ammunition and disappearing from the weapon bar during EMCON: `SPEAR.EW` no longer disables `Offensive` or `Universal` pods during carrier or airbase EMCON launches, manual/formation/waypoint EMCON, secondary-pod release, or defensive auto-shutoff, keeping them in silent standby (zero noise, ESM, EG, or defensive deception) until given an offensive jam order or leaving EMCON, and restoring any disabled pods when EMCON is turned off.
- Documented that SPEAR no longer adds cross-mod compatibility with *ExtendedGuidance* for new implementations going forward (existing Stage 1 EG bridges remain in place as-is).
- Added a mission-session, per-unit **ELINT Journal** inside the [ELINT window](docs/EW/EPIC_3_ELINT.md#player-controls) with **Live**, **History**, and **All** tabs, frozen silent snapshots (respecting EMCON and CEC isolation), milestone timeline drawer, pinning (protected from 256-entry eviction), and clearly marked player labels/notes (offline-verified including 0-byte steady-state GC).
- Removed the compile-time AnchorChain dependency and `AnchorChainEntry`; `SPEAR.Game.dll` now loads directly as a BepInEx plugin under Keel and builds with `-GameDir` only.
- Fixed progressive CEC shared-track transitions so already-held shared tracks stay visible across band changes and repairs (delaying only new acquisitions, loss updates, and post-Offline/outgoing-Receive-Only reacquisitions), fixed 4-way sample-cache collisions, routed remote CW illuminator checks through `SharedTrackVisible`, and updated the missile HUD tier label to reflect degraded effective roles (offline-verified; live TC-06 re-check pending).
- Fixed EW Look-through · Auto (`InPause`) to pause datalink, chaff-synergy, terminal, and EG bridge jamming alongside search-radar jamming, kept Receive-Only peers visible in intact ships' EW peer lists, hardened null-safety in `EwPassiveIntercepts`, aligned the EW tab summary with `"Receiver inactive"`, and cleared EW UI host/window state cleanly on shutdown (offline-verified).
- Replaced the all-or-nothing CEC outage with [progressive air-search availability](docs/CEC/README.md#simulated-cec-module). Open **Alt+F10** or **Ctrl+F10** and look for **SPEAR simulation**. Intact radars still count when switched off. Surface-only and fire-control-only radars are excluded. Repairs restore availability. Units without qualifying radars show **Unknown** and keep their existing behavior.
- Partial damage reduces sharing range and EW resistance. Above half availability, a damaged unit drops one tier and shared tracks take 4 extra mission seconds to refresh. At half or below, the unit becomes Receive-Only with a 12-second delay. Zero intact radars means Offline. Tier 3 drops to Receive-Only and Tier 0 stays Offline.
- Added a [CEC 03 mission and automated QA checks](docs/CEC/PROGRESSIVE_CEC_QA.md#automated-cec-03). All 12 checks passed in Sea Power on 2026-12-13, including damage, repair and pause behavior. The temporary QA bridge measured first shared-track visibility at +4.002 s and +12.001 s. The bridge stays outside the player package.

- CEC diagnostics now show the game's configuration separately from the SPEAR profile and observed equipment. Empty categories show N/A. The Electronic Warfare card and tooltip describe peers evaluated for disruption without claiming an established connection. [Manual follow-up](docs/CEC/CEC_MANUAL_TEST.md#reporting-follow-up) is pending.

- Added side-by-side configured profiles and observed sensor counts to CEC diagnostics (Alt+F10 or Ctrl+F10). Expand **Show sensor details** to inspect individual entries. Estimates and default profiles carry a **Fallback** label. The player passed all 11 [CEC manual checks](docs/CEC/CEC_MANUAL_TEST.md).

- Open **Radio Routine → Electronic Warfare → ELINT** to view live reports for the selected friendly unit. The table includes warning states and shared fixes. Use **Warnings only** to filter it, or drag the lower-right corner to resize. Double-click that corner to reset the size.
- ELINT and **3D Profile** now open side by side when space allows and stack on narrower screens. Existing non-overlapping positions are preserved. See the [layout retest and manual checks](docs/EW/EPIC_3_ELINT.md).
- Added receiver profiles, Auto and Continuous look-through, friendly interference and shared radar reports. The EW summary shows receiver tier, look-through and warning counts.
- Added an [unattended QA runner](docs/Shared/AIO_INTEGRATION.md#unattended-matrix) with backup recovery, profile comparisons and a focused ELINT check for overlapping or off-screen windows.

- Added **Radio Routine → Electronic Warfare → Passive intercepts** for passive ESM units. Jammer reception starts as **Unknown jammer** and classification progresses while heard. The card groups emitters by platform, shows identification progress and retains silent entries for two minutes by default. Independent platform identification is preserved.

- Passed the nine-case regression matrix after a baseline rerun. The [four-profile benchmark](docs/Shared/PERFORMANCE_BENCHMARK.md) measured 106.37 FPS integrated and 108.04 FPS standalone.

- Changed built-in RCS diagnostics to poll Ctrl+Shift+F9 once per press. Physical keyboard acceptance is pending. F10 → SPEAR → RCS Diagnostics remains available.
- Moved CEC generation and the IR, EW and CEC offline suites into SPEAR. Packaging checks generated source and all four suites before staging.

## 0.3.0 — 2026-12-12

- Integrated DynamicIR, CEC, and DynamicEW alongside DynamicRCS. One SPEAR installation supplies all four pillars. The shared settings menu shows active ownership and controls which pillars register on the next restart.
- Preserved the RCS and EW tables, CEC profile import, IR equipment catalog, and the standalone-derived tuning defaults. EW connects to the active CEC implementation.
- Passed nine Sea Power QA cases across standalone, disabled, mixed, and fully integrated profiles. All four pillars yielded to the corresponding standalone in the baseline. With standalone copies disabled, SPEAR registered 17 RCS, 18 IR, 31 CEC, and 62 EW patched methods with zero patch errors.
- Matched all five RCS loadout records, both IR catalog results, and the network participant and link counts against the standalone run. Core, thermal, and EW calibration checks and all 12 CEC profile checks passed.
- Verified the shared settings menu and its RCS Diagnostics button in-game. The direct RCS shortcut remains unreliable in the tested load profile.

See [four-mod integration](docs/Shared/AIO_INTEGRATION.md) for the imported revisions, settings, and QA workflow.

## 0.2.0 — 2026-12-12

- Made the four-mod AIO the first release milestone. The integration order is RCS, IR, CEC, then EW. Radar and Seeker follow the first release.
- Integrated DynamicRCS as the first built-in pillar. Its simulation code and four profile tables come from standalone revision `ec6a888208e8593f2b52a7de1143d8e9c88d298c`. SPEAR owns its startup, settings, and hooks.
- Added the `[RCS] Enabled` restart toggle. SPEAR yields hook ownership when the standalone RCS mod is active. The built-in diagnostics use `Ctrl+Shift+F9` to avoid CEC's shortcut.
- Kept the Seeker classification prototype available through `[Seeker] EnablePrototype`, which defaults to off.
- Verified the standalone baseline, the disabled profile, and the built-in profile in Sea Power. The five fixture aircraft produced identical RCS diagnostics in the standalone and built-in runs. The built-in registered 17 patched methods with zero patch errors. The build with the updated shortcut passed the automated fixture again. Manual verification of the updated shortcut is pending.

See the [RCS integration notes](docs/RCS/INTEGRATION.md) for packaging, configuration, and the QA fixture.
