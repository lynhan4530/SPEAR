# Phase 4 — Networked EW & `CecMod` Deep Synergy

> **Status**: `[x] Complete` (`v0.4.0` — In-Game Verified on `P4-TC01` & `P4-TC02`)  
> **Prerequisites**: Phase 3 verified in-game (`P3-TC01` & `P3-TC02`).  
> **Milestone Goal**: Close Phase 3's ESM multi-pod sync gap, extend EW to datalinks and command-guided weapon uplinks tied to `CecMod`'s 4-Tier doctrine (`CecEwBridge`), and fuse bearing-only jamming strobes across networked ships/AWACS into native fuzzy tactical-map tracks.  
> **Reference**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md#L254-L270) | [01_Core_CEC_matrix.csv](file:///G:/Project/DynamicEW/data/reference_catalog/cec_reference/01_Core_CEC_matrix.csv)

---

## 1. Phase 3 Carryover Hygiene
- [x] **Sync Multi-Pod & Smart-Focus ESM (`EsmVisibilityPatch.cs`)**: Update `RadarCalculator.getSignalStrength` postfix to use `EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer` instead of Phase 1's single-pod `ComputeBandPowerFactor` so multi-pod stacking and `Focused Band` (`Auto`) emissions reflect identically on enemy ESM receivers.

## 2. Datalink & Command-Uplink Jamming (`CecEwBridge` + Vanilla Fallback)
- [x] **Reflective `CecEwBridge` (`Compat/CecEwBridge.cs`)**: Bind cleanly to `CecMod.CecCapability` (`GetPlatformProfile`, `GetMissileProfile`, `EvaluateInteraction`, `ResolveBestDatalinkPair`, `ArePlatformsInDatalinkReach`) with zero hard assembly dependency.
- [x] **Map `DatalinkStandard` Tiers to Jamming Resistance (`Physics/NetworkEwMath.cs`, `State/EwDatalinkManager.cs`)**:
  - [x] **Tier 3 (`RadioCommand` / `Link11` / `RuNavalTactical` / `Hn900`)**: Heavy degradation under co-band jamming (dropped/delayed mid-course updates and remote handoffs).
  - [x] **Tier 2 (`Link16` / `Jsidls` / `Tks2Apd518` / `RuFortTvm`)**: Strong frequency-hopping resistance; degrades only under heavy close-range or multi-band barrage pressure.
  - [x] **Tier 1 (`Usg2Cec` / `Ttnt` / `Madl` / `Ifdl` / `SatcomUplink`)**: Directional / LPI / SATCOM links remain highly resistant to standoff jamming.
- [x] **Vanilla Fallback & `HandoffPatch` Ordering (`Patches/DatalinkEwPatch.cs`, `Compat/EgEwBridge.cs`)**: Hook `Missile.CheckRadioConnection()` cleanly (respecting `CecMod.Patches.HandoffPatch` `_launchPlatform` aliasing on `Missile.OnFixedUpdate`) plus *ExtendedGuidance* `RadioPath` postfix, while strictly keeping `IRHoming`/`TVHoming`/`LaserHoming` isolated.

## 3. Networked Strobe Triangulation (Native ECS Error Ellipse)
- [x] **Cross-Bearing Fusion (`State/EwTriangulationManager.cs`, `Physics/NetworkEwMath.cs`)**: Fuse bearing-only jamming strobes across `2+` `CecMod`-linked ships and AWACS (`CecEwBridge.CanShareNetworkTracks`, with same-taskforce horizon fallback when `CecMod` is absent) when receivers observe the same jammer from separated bearings (`>= 5.0°`).
- [x] **Native `TrackComponent` Map Output (Zero Ghost Entities)**: Emit a GDOP-scaled `PointEstimate` (`rangeErrorMeters` / `bearingErrorDeg`, tightening with wider cross-angle geometry and rejecting `> 300 nmi` / collinear rays) via `TrackComponent.MakeEmptyTrack` targeting the real jammer `ObjectBase` (`jamHost.Entity`) and `PlottingTable.OnNext(entity)`, plus optional dashed amber strobe lines (`EwMapOverlayManager`) and F10 Window `8944` telemetry (`EwDebugOverlay`).

## 4. Offline Verification, Staging & Test Missions
- [x] Extend `Tools/EwCalibrationTest` with unit tests (`Check18`–`Check22`) for Tier 0–3 datalink jamming attenuation, 2-ship / 3-receiver cross-bearing GDOP triangulation geometry, era-separated RFL backlobe EMI, deterministic packet duty cycles, and `0 bytes` GC hot-path compliance (`22/22` checks passed).
- [x] Build `DynamicEwMod.csproj` (`Release`, `0` warnings / `0` errors), re-stage to `dist\DynamicEwMod\` and `StreamingAssets\DynamicEwMod\`, and deploy `DynamicEW-P4-TC01-DatalinkTiers-And-Triangulation.ini` & `DynamicEW-P4-TC02-Modern-CEC-Vs-Link16.ini` (`tests/missions/` + `StreamingAssets\user\missions\` + [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).

## 5. In-Game Test Checklist (Phase 4 Milestone Gate)
- [x] **Uplink Jamming**: Jam an older command-guided SAM ship vs. a modern Link 16 / CEC AEGIS destroyer; verify clear mid-course guidance contrast.
- [x] **Map Triangulation**: Position two `CecMod`-linked ships (or ship + E-2D AWACS) at wide angles to an enemy standoff jammer; confirm a fuzzy track appears on the tactical map and tightens as the cross-angle widens.
- [x] **Multi-Pod ESM Parity**: Verify enemy ESM detection range scales consistently when switching a multi-pod Growler between `Wide Coverage` and `Focused Band` (`Auto`).
