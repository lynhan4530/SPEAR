# DynamicEW

[All SPEAR documentation](../../README.md)

Add EW design notes, reference files, and test reports directly to this folder.

- [SPEAR source](../../../src/SPEAR.EW/)
- [EW audit and regression checklist](EW_AUDIT.md)
- [RWR & missile launch warning overhaul](RWR_AND_MISSILE_WARNINGS.md) — strict RF physics, MAWS, AI parity, 2D map wedges, and alert cadence (radial RWR scope deferred)
- [Four-mod integration and QA](../Shared/AIO_INTEGRATION.md)
- [Peer link discovery](../Shared/CEC_LINK_DISCOVERY.md) — what CEC, EW and QA can verify
- [Compass Call C2 Attack, conformal arrays and external EW profiles](COMPASS_CALL_C2_ATTACK.md) ([manual test sheet](COMPASS_CALL_MANUAL_TEST.md))
- [EW tables](../../../data/ew_tables/)
- [Offline tests](../../../tests/SPEAR.EW.Tests/)
- [Epic 2 (Part A) — Counter-ARM, Blinking & 3-Gen ARMs](EPIC_2_COUNTER_ARM.md) ([manual test sheet](COUNTER_ARM_MANUAL_TEST.md))
- [Epic 2 (Part B) — Auto-EW Crew and AI EW Commander](EPIC_2_AUTO_EW_CREW.md) ([manual test sheet](AUTO_EW_CREW_MANUAL_TEST.md))
- [Bucket #8 — Anti-Jamming Comms, Airborne/Ship Relay & Realistic CEC Horizon](ANTI_JAM_COMMS_RELAY.md) ([test table](COMMS_RELAY_MANUAL_TEST.md))
- [Codex's ideas for the future — optional ELINT journal](CODEX_FUTURE_IDEAS.md)

## Dynamic Campaign Mod compatibility

When running alongside **Dynamic Campaign Mod** (`DynamicCampaignMod`), **Pacific 2027** (`DynamicCampaignModFork`), or **Ninesix's BDC Tweaks** (`NinesixEngine`), `SPEAR.EW` automatically detects the active campaign `BattleSession` via `DcmEwBridge` (`[EW.Compatibility] YieldJammerControlToDcm = true`). For DCM-managed jammers (`OwnsJammer`, `JamOn`, and `AlliedJams` cone holds), SPEAR yields positioning, racetrack orbit entry, ON/OFF/aim automation, and allied off-axis secondary pod splits to DCM so strike holds and friendly-cone safety never fight `SPEAR.EW`, while keeping SPEAR directional jamming physics, finite band power, burn-through, RGPO/VGPO, C2 Attack, Surge, and passive ESM/ELINT active. Live bridge status and yield counters appear in `Ctrl+Shift+F12` under `Compat: ... | DCM=...`. See finding 56 in the [EW audit and regression checklist](EW_AUDIT.md) and the cross-pillar [DCM compatibility & integration plan](../Shared/DCM_COMPATIBILITY.md).

## Live EW Drawer (`EwDrawerShell`)

The legacy Unit Status EW tab (`EwUnitStatusTabPatch`), IMGUI `Ew3DProfileWindow`, `EwElintWindow`, and `EwWindowLayout` were replaced by a native Noesis **4-tab dockable rail** (`EW`, `3D`, `ELINT`, `ORBIT`) mounted on `MainGameView.OverlayCanvasNew` with native `SeapowerUI.Window` pinning via `WindowHost`:

- **Draggable Dock/Detach Rail (`v0.37.1.0`, PR #98):** Defaults to upper-right (`Dock = Right`, `Y = 80`) to clear the top clock bar and mid-screen popup corners (Encyclopedia, Flight Deck, etc.). Drag the top 6-dot handle (`EwTheme.Transparent`, never `null`) to slide along Y while docked, pull `≥ 36 px` horizontally to detach into `Floating` mode, or drag within `28 px` of the Left/Right edge to snap magnetically with a `2 px` sand-gold guide and flipped latch/border styling. Double-click the handle (or click **Reset EW Rail Position** in the EW debug overlay) to reset. Open drawers flip side across the viewport midpoint, clamp width on the opening side, stay below `Y = 80`, and nudge up near the bottom. Persisted on release/reset under `[UI]` (`RailDockEdge`, `RailPosX`, `RailPosY`) with resolution-shrink clamping; pure math lives in `EwDrawerState.StepRailDrag` / `ComputeRailAndDrawerLayout`.

- **Shared Header Map Overlays popover (`EwDrawerShell`):** Accessible from all 4 tabs via the header `Layers` (`ON`/`OFF`) button (`SHIP | GROUP | FLEET` recessed tray + 5 LED push-keys `RDR | ESM | JAM | ESC | FIX`).
  - **Triangulation Overlay (`v0.36.0.0`, PR #87):** Replaced the dashed yellow strobe mesh with the Option A contextual overlay (`TriangulationOverlayLogic`, `EwTriangulationEllipseStyle`, `ErrorEllipseRestylePatch` — also backported to `release/default-0.9.3`). Uses a `192`-slot scratch buffer before filtering/scoping, prioritizes explicit enemy/unknown contact selection over stale `UiFocusedUnit`, and selectively restyles vanilla `ErrorEllipseViewModel` only for player contacts with an active EW triangulation fix (leaving sonar TMA, non-EW tracks, replay recorder, AI, and `BombingRun` untouched).
- **Hybrid Console Primitives (`EwTheme`, `EwIcons`, `EwUiPrimitives`):** Icon-over-label push-keys with top LED strips, labeled recessed mode trays (`EwSegButton` uses cached `EwTheme.Transparent` — **never `Background = null`**, which skips Noesis hit-testing outside text glyphs), unified vanilla Sand active state (semantic colors reserved for live alerts/status), borderless `● STATUS` readouts, flat LCD telemetry strips (dormant placeholders hidden, e.g., no `POD 0/0` on defensive-only ships), and split circular-LED emitter mini-switches (`#1/#2/#3` deduplicated, trailing `Jammer`/`OECM`/`DECM`/`ECM`/`OE` stripped).
- **`EW` (`EwControlsView`, 412 px):** 1:1 hardware console over existing EW APIs (`MODE: WIDE|SPOT`, `PODS: SPLIT|CORR|ECO`, `FOCUS`, `EA MODE: RDR|C2|MIX`, vertical `SURGE` key w/ `HEAT %`, 4 radar master keys `EMCON|AIR|SURF|RELAY`, `POSTURE: LPI|BAL|BURN` w/ `FIXED` sub-label on non-steerable radars like `AN/APQ-148`, split emitters per card, optional `COUNTER-ARM` card, and slim inline `ESM · N LIVE  OPEN ELINT ▸` + `LT` strip). Fleet defaults, Group Quick Actions, Auto-EW (`Apply Grp` / `Unlock`), Shot Caller, and Task Group quick-jump roster live inside the **`⚙` Gear Hub**.
- **Single-Sensor Wake / `CheckEMCON` Invariant:** `EwUnitStateManager.ToggleSingleSensor` preserves `Emcon = false` during pending search-radar spin-up (`HasPendingSearchRadarEnable`) and player-commanded single-pod wakes (`_manualSinglePodWakeUnits`, with `SuppressAutoWakeAllPods` preventing `SetEmconPostfix` from waking sibling pods). `ObjectBase.CheckEMCON` postfix respects both; clearing occurs on `setEMCON(true)`, turning off the last woken pod, or `ResetMission()`.
- **`3D` (`Ew3DProfileView` + `Ew3DProfileRenderer`, 648 px):** Native `Noesis.Image` + `TextureSource` wrapping the `620×188` elevation rasterizer (preserving Audit #21/#22/#23) with flat LCD header strip.
- **`ELINT` (`EwElintView` + `EwElintSummary`, 740 px / min 520 px, 460 px docked height):** Live/History/All/Alerts filter bar, recessed summary LCD strip, 7-column pooled table with horizontal scroll fallback, 4-bar signal meters, and Timeline & Notes `TextBox` editors wired to `InputHandler.typingActive`/`typingElement` (`IsKeyboardFocusWithin`).
  - **Fog-of-war-safe track correlation & double-click:** `ID` column shows the real plotting-table `Vehicle.Id` (e.g., `7001`, `7002`) only when classified **and** correlated to a `Vehicle` with `PositionEstimate.HasValue` (`Known` otherwise); `Fix` column shows `Tracked`, `Shared fix`, or `Bearing only`. Double-click pans `DisplayMap.Center` to that estimated/triangulated position **without** changing `SelectedObject`.
  - **Pinned-top ordering:** `PromotePinnedEntries()` runs a stable zero-GC insertion sort so pinned rows float to the top across `LIVE`, `HIST`, and `ALL`.
- **`ORBIT` (`EwOrbitView`, 412 px):** Enabled for every player `Aircraft` accepting orders when `EwConfig.EnableRacetrackOrbit` is true (never requires opening `EW`), paired with the streamlined `RacetrackContextMenuPatch` submenu.
- **Entry points:** Right-edge rail tabs, `Radio Routine → Electronic Warfare / ELINT Intercepts / 3D Elevation Profile` (`NativeSensorMenuPatch`), and bottom-right `EW !` EMI alert button (`EwBottomBarButton.cs`).

## First ESM pass

The first pass of [post-launch Epic 3](Standalone/Task/POST_LAUNCH_IMPROVEMENTS_BUCKET.md) is complete.

Use the [manual test table](ESM_MANUAL_TEST.md) with [SPEAR ESM 01 - Passive Intercepts](../../../tests/manual/SPEAR-ESM-01-Passive-Intercepts.ini).

Open **Radio Routine → Electronic Warfare → Passive intercepts** on a unit with a passive ESM receiver. The card appears below **Incoming Spectrum Picture**. The detailed card lists jammers. The summary and ELINT window also include radar reports. An inactive receiver and an active receiver with no reports have different messages.

The first report shows **Unknown jammer** and a bearing. Subsequent observations advance the percentage. A single confirmed band is displayed when available. **Band unconfirmed** covers ambiguous reports. The emitter name appears on classification. A separately identified platform can appear alongside it. A position estimate alone does not establish identity.

The card shows up to four platform groups, live first. **Intercept details** lists their individual emitters. Each receiver retains up to 32 jammer records. Missed observations pause progress and preserve the last bearing. Reacquisition before expiry resumes progress. After expiry, a new report starts fresh.

Set `InterceptRetentionSeconds` under `[EW.ESM]` in `BepInEx/config/com.spear.seapower.cfg`. The default is 120 mission seconds, with an effective range of 1–3600.

The [offline EW suite](../../../tests/SPEAR.EW.Tests/Program.cs) checks the [observation timer](../../../src/SPEAR.EW/State/InterceptProgress.cs). The player accepted the first pass on 2026-12-12. The [manual results](ESM_MANUAL_TEST.md) distinguish standalone checks from the SPEAR retest. The separate multiple-listener regression remains unverified.

## Standalone documentation

Snapshot from [DynamicEW](Standalone/) on 2026-12-12. Build instructions and links to source files may depend on the original checkout.

- [Documentation and supporting files](Standalone/docs/)
- [Knowledge base](Standalone/docs/kb/)
- [Development phases](Standalone/Task/OVERVIEW.md)
- [CHANGELOG.md](Standalone/CHANGELOG.md)
- [EW_DISCOVERY_AND_ANALYSIS.md](Standalone/EW_DISCOVERY_AND_ANALYSIS.md)
- [data/reference_catalog/README.md](Standalone/data/reference_catalog/README.md)
