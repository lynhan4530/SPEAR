# Phase 1 — Core RF Jamming, Power Limits, Bug Fixes & Bottom-Bar Energy Strip

> **Status**: `[x] Complete — In-Game Verified & Staged`  
> **Milestone Goal**: Replace vanilla's 360° blanket jamming with directional mainlobe/sidelobe physics, finite jammer band power, EMCON/Search-Radar SSJ bug fixes, *ExtendedGuidance* parity, and the Macro + 1-by-1 Micro Bottom-Bar EW Energy Strip.  
> **Reference**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md) | [04_WORKFLOWS_AND_BUILD_STANDARDS.md](file:///G:/Project/DynamicEW/docs/kb/04_WORKFLOWS_AND_BUILD_STANDARDS.md)

---

## 1. Project Scaffold & Cross-Mod Infrastructure
- [x] Create `DynamicEwMod/DynamicEwMod.csproj` (`netstandard2.1`, `<Private>false</Private>` references to `Seapower-Scripts.dll`, Unity, `BepInEx.dll`, `0Harmony.dll`, `AnchorChain.dll`).
- [x] Implement `AnchorChainEntry.cs` and `Plugin.cs` (dual BepInEx + Anchor Chain loader, Harmony patching, config toggles).
- [x] Add automatic runtime detection for `CecMod`, `SP_DynamicRCS`, `SP_DynamicIR`, *ExtendedGuidance*, and *Pacific 2027* (`DynamicCampaignModFork`).
- [x] Add `ObjectBase.OnDestroy` / `destroyObject` cache cleanup so per-unit EW state dictionaries never leak across missions.

## 2. Curated EW Data Tables (`data/ew_tables/`, Zero `.ini` Overrides)
- [x] Classify all `1,115` audited radars ([all_radar_eccm.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_radar_eccm.csv)) into ECCM tiers (`LegacyMechanical`, `Monopulse`, `PESA`, `AESA`, `LPI`).
- [x] Classify all `211` audited ECM systems ([all_ecm_systems.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_ecm_systems.csv)) by transmit architecture (`Barrage`, `Spot`, `Deceptive`, `MultiBeamAESA` exceptions such as `AN/ALQ-249 NGJ`, `AN/SLQ-32(V)7`, `Khibiny-M`).
- [x] Implement runtime band normalization for the `25` Workshop radars using unrecognized band strings (`I-Band`, `D-Band`, `E-Band`, `F-Band`, `G-Band`, `X-Band,Ku-Band`) so they map to valid Sea Power bands without `.ini` edits.

## 3. Core RF Jamming Physics & Engine Bug Fixes
- [x] **Mainlobe vs. Sidelobe Geometry (`RadarCalculator` / `ECM`)**: Compute off-axis angle via `Vector3.Dot` between `radar → target` and `radar → jammer`. Apply full boresight noise inside `BeamWidth` and radar-tier sidelobe rejection outside (`Cold War mechanical` ~70–85% mainlobe loss + noticeable flank bleed; `PESA/AESA` ~35–55% mainlobe loss + `-30` to `-50 dB` sidelobe/adaptive nulling).
- [x] **True Era Separation**: dB ECCM processing gain (`10^(-4.5 * jr)`) + jammer architecture era factor (`Barrage=0.25`, `Spot=0.55`, `Deceptive=0.75`, `MultiBeamAESA=1.00`) + square-root multi-band spectral dilution.
- [x] **Off-Axis Weapon Tooltip & FCR Context Fix**: Added `WeaponSystem.FCRDetectionRange` context push and `ObjectBase.AddEngagementIssues` postfix so off-axis targets (`>20°` steerable / `>35°` mechanical) do not falsely display `Jammed` or suffer 360° FCR range loss.
- [x] **Finite Jammer Power (Bandwidth Dilution)**: Divide effective jammer power across active frequency bands (respecting verified `MultiBeamAESA` exceptions) with `Wide Coverage` vs. `Focused Band` (`AirSearch` / `FireControl` / `MissileSeekers`).
- [x] **Self-Screening `IsOn.Value` EMCON Fix & True EMCON Shutdown**: Enforce `IsSensorEffectivelyOn` and `IsJammerRadiatingNoise` in `ECM.SelfScreenNoisePower` and `ObjectBase.HasNoiseJammer`; `ApplyUnitEmcon` disables both search radars and ECM jammers.
- [x] **Search Radar Self-Screening**: Enable active SSJ against `SearchRadar` (`ignoreSelfScreening: false` with realistic $R^2$ burn-through) by default.
- [x] **Friendly Co-Band EMI (Live Evaluation)**: Enable co-band friendly radar interference **ON by default** for actively emitting offensive/universal jammers (preventing defensive `SLQ-32` self-blinding), with live `EvaluateLiveFriendlyEmi` working even while paused (`x0`) and instant F10 toggle response.
- [x] **Silent Standoff Jammer / Phantom HOJ Fix**: Prevent idle `Offensive`/`Universal` standoff jammers (`Buket_OECM`, `AN/ALQ-99`) without dedicated `NoiseJamPower` from triggering Home-on-Jam (`HOJ`), ESM detection, or self-screen noise when `Jams.Value == false`.

## 4. *ExtendedGuidance* Bridge (`EgEwBridge`)
- [x] Sync *ExtendedGuidance* (`CaptureNoiseEmitter` / `ReceiverNoise` / `JammerEmissionModel.Resolve`) with `SP_DynamicEW`'s EMCON + `IsJammerRadiatingNoise` check, multi-band power dilution, normalized Workshop bands, and radar/seeker ECCM tiers.

## 5. UI Split: F10 Debug Overlay + Native `Unit Status → Electronic Warfare` Tab
- [x] **F10 Debug / Telemetry / Config Overlay**: Register at `DM.MenuWindow` **Row 8 Col 1** (`x=113, y=295, w=92, h=20`), Window ID **`8944`**, hotkey **`Ctrl+Shift+F12`**. Include live jamming/EMI telemetry, global feature toggles (Search Radar SSJ, Friendly Co-Band EMI, opt-in legacy Bottom-Bar HUD), and debug diagnostics only.
- [x] **Native `Unit Status → Electronic Warfare` Tab (`EwUnitStatusTabPatch.cs` + `NativeSensorMenuPatch.cs`)**:
  - [x] **Single Context Menu Trigger**: `Radio Routine → Electronic Warfare...` (inserted above `Sensor Information...`) opens `UnitStatusViewModel` directly to the new `Electronic Warfare` tab alongside `Engagement`, `Flight Deck`, `Damage Control`, and `Sensors`.
  - [x] **Plain-English NoesisGUI Workspace (`EwUnitStatusTabPatch.cs`)**: 2-column tactical workspace with Option A **Task Group Ship Roster** (ships-only, 2-row max with mouse-wheel scroll, `Group: EMCON/Stealth/Balanced/Burn`), Option 1 **Emitter Power** bar (`EMCON`, `Air`, `Surf` + CIWS-filtered individual chips with 1-click instant toggle), `Stealth`/`Balanced`/`Burn-Through` posture controls with hover tooltips, live Radar & ESM impact bars, live `Incoming Spectrum Picture`, `Wide Coverage`/`Focused Band` + Priority Band selector, Tactical Map layer toggles (`Ship`/`Group`/`Fleet`), and `Fleet Default` footer.
  - [x] **Docked Bottom-Right `EW` Button & Native Tactical Map EW Overlay (`EwBottomBarButton.cs`, `EwMapOverlayManager.cs`)**: Native Noesis `EW` icon docked in `DisplayAreaGrid` (`Alt+E` shortcut) and native `MapRenderable` overlay (zero R.A.T.S. dependency) drawing notched radar envelopes, Burn-Through wedges, dashed ESM exposure rings, hostile jammer corridors, and Wide/Focused jammer beams/halos.
  - [x] **Physical Burn-Through Costs**: Burn-Through extends corridor burn-through (`~+34%`) while reducing off-axis search range (`~-30%`) and increasing passive detection visibility (`~+50%`). Cold War rotating mechanical dishes display as fixed-rate (no electronic steering).
  - [x] **Legacy IMGUI Bottom-Bar Strip (`EwEnergyStripHud.cs`)**: Kept as an opt-in F10 toggle (`EnableEnergyStripHud = false` by default).

## 6. Offline Verification, Staging & Test Missions
- [x] Create and run offline `EwCalibrationTest` verifying mainlobe/sidelobe attenuation, bandwidth dilution, $R^2$/$R^4$ burn-through curves, and zero-GC hot-path compliance.
- [x] Run `dotnet build G:\Project\DynamicEW\DynamicEwMod\DynamicEwMod.csproj -c Release` with zero errors.
- [x] Stage `DynamicEwMod` (`DynamicEwMod.dll`, `.pdb`, `_info.ini`, `preview.jpg`) to `Sea Power_Data\StreamingAssets\DynamicEwMod\`.
- [x] Create & deploy Phase 1 test missions ([DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini), [DynamicEW-P1-TC02-EMCON-SSJ-And-FriendlyEMI.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P1-TC02-EMCON-SSJ-And-FriendlyEMI.ini)) to `StreamingAssets\user\missions\` and document walkthroughs in [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md).

## 7. In-Game Test Checklist (Phase 1 Milestone Gate)
- [x] **Corridor vs. Off-Axis**: Fly a standoff jammer at a destroyer while a second friendly aircraft flies `90°` off-axis; confirm the destroyer loses track down the jammer corridor while still seeing the off-axis target (and a `CecMod` consort shares clean tracks).
- [x] **EMCON Power-Switch Fix**: Turn a unit's jammer OFF (EMCON) and confirm enemy Search Radars & FCRs recover immediately.
- [x] **Cold War vs. AESA**: Test the same jammer against a Cold War mechanical radar ship vs. an AESA ship; confirm realistic era contrast and fixed-dish lockout on the Cold War ship.
- [x] **1-by-1 Burn-Through & Tactical Map Overlay**: Flip a phased-array ship to `Burn-Through` via the `Electronic Warfare` tab; confirm improved burn-through down the corridor, reduced flank search range, elevated ESM signature, and live Tactical Map wedge/ring updates.
- [x] **Friendly EMI Warning**: Place a friendly jammer near a same-band friendly radar and confirm the live warning badge, map notch & F10 readout trigger cleanly (even while paused).
