# Phase 6 — EW AI, Cooperative Formations & Racetrack Patterns

> **Status**: `[~] Code Complete & Staged` (`v0.6.0` — Pending In-Game QA)  
> **Prerequisites**: Phases 1–5 complete and verified in-game.  
> **Milestone Goal**: Add configurable last-waypoint Racetrack Orbits (`Tight 12×4` / `Standard 20×5` / `Wide 35×8 nm`, modeled on vanilla `AirborneEarlyWarningOrbit` / `AirborneEarlyWarningLine`) with automatic broadside legs for Player & AI EW aircraft plus an optional 1-click `Racetrack Orbit` for any player air group (`Option A`), cooperative Air-Flight and Ship-Group "Shot Caller" target/band deconfliction (`1A / 2A / 3A`, 100% symmetrical Player & AI), close-range ship backlobe EMI mitigation, and strict Player Override Priority with a 1-click `Return to Shot Caller` reset.  
> **Reference**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md)

---

## 1. Last-Waypoint Configurable Racetrack Orbit (`EwRacetrackOrbit` — Option A)
- [x] **Last-Waypoint `StateMachine` Integration**: Mirror vanilla `AirborneEarlyWarningOrbit` (`live_Aircraft.cs:493-499`, last-waypoint trigger `GetNumberOfWaypoints() == 1` within trigger distance & above minimum altitude) and `AirborneEarlyWarningLine` (`live_AEWLine.cs`, perpendicular straight legs `Vector3.Cross(dir, Vector3.up)`).
- [x] **Configurable Size Presets**: Support `Tight (12×4 nm)`, `Standard (20×5 nm, default)`, and `Wide (35×8 nm)` presets selectable in `Unit Status → Electronic Warfare` (plus optional custom leg length/width bounds in `EwConfig.cs` / F10; `[Gameplay Estimate]` presets aligned with open-source `20–30 nmi × 5–8 nmi` USN/USAF racetrack doctrine and vanilla `AirborneEarlyWarningLine`'s `25×5 nm` legs).
- [x] **Broadside Wings-Level Legs & Gentler `MultiBeamAESA` Dual-Pod Bank Masking (EW Aircraft)**: Fly two straight wings-level legs (`90°` broadside to the active jam target) at brisk standoff cruise speed so RAT pods stay at `100%` power with zero bank masking on the legs (`~80–85%` of orbit time), executing brief `180°` turns only at leg ends. Refine Phase 5 bank masking (`AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor`) so dual-pod `MultiBeamAESA` aircraft (`EA-18G` with `AN/ALQ-249 NGJ-MB`) suffer gentler bank masking (`~-3` to `-6 dB` vs. `-6` to `-12 dB` on legacy single-horn pods `[Gameplay Estimate]`) reflecting digital beam handoff to the unshadowed wing pod while preserving real metal-airframe shadowing & AESA scan loss.
- [x] **2+ Aircraft Racetrack Patterns (`Trail` vs. `Counter-Rotate` / `Revert`)**:
  - [x] **`Trail` (Default — Same Direction, Same Altitude, Half-Lap Stagger)**: Jets fly the same direction around the oval spaced half a lap apart so while Lead banks into an end-turn, Wingman #2 remains straight and wings-level for uninterrupted jamming coverage.
  - [x] **`Counter-Rotate` (`Revert` — Opposite Directions, Staggered Altitude `±1,500–2,000 ft`)**: Plane 1 flies clockwise while Plane 2 flies counter-clockwise with automatic `±1,500–2,000 ft` vertical separation (zero head-on collision risk), keeping broadside legs and maximizing velocity/Doppler opposition for passive geolocation (`TDOA`/`FDOA` synergy in Post-1.0 Section 3).
- [x] **Any-Air-Group Optional Mode (`Option A`)**: Provide a simple optional 1-click **`Racetrack Orbit`** toggle at the last waypoint for **any player air group** (CAP, AEW, Tankers, MPA, or Strike loiter — useful when you want a quick orbit without drawing a vanilla Patrol Zone), orienting legs perpendicular to final approach heading (or a chosen threat axis) and breaking out cleanly on any new move/attack order.
- [x] **Player Control & Symmetrical Enemy AI**:
  - [x] Immediately exit (`IsFinished = true`) on any new player move/waypoint/attack order; expose `Auto Racetrack: ON/OFF`, preset selector (`Tight` / `Standard` / `Wide`), and pattern selector (`Trail` / `Counter-Rotate`) in `Unit Status → Electronic Warfare`.
  - [x] Symmetrically replace Enemy AI **EW aircraft's** tight circular `JammerHold` loiter (`AI.cs:6216-6226`) with `EwRacetrackOrbit` (defaulting to `Standard 20×5 nm` or auto-stepping down to `Tight 12×4 nm` when standoff room is constrained, with staggered legs for `2+` AI EW flights). Leave vanilla AI AEW (`AirborneEarlyWarningLine`) and AI CAP/Patrol Zone orbits untouched so existing mission AI is never disrupted.

## 2. Cooperative "Shot Caller" EW Assignment (Air Flights & Ship Groups — `1A / 2A / 3A`)
- [x] **Group Scope & Trigger (`Flight/Group Coord: ON/OFF`)**: Support both **Air Flight Groups** (`Aircraft.Formation` / `ActiveFormationLeader`) and **Ship Task Groups** (`UnitFormation`), activating automatically when Lead starts jamming or the group is `Weapons Free` (default ON; strict EMCON and fog-of-war `PlottingTable.LocalVehicles` only; 100% symmetrical for Player & AI).
- [x] **Multi-Threat Deconfliction**: Lead holds the primary player/AI target; wingmen/consorts automatically pick the highest-priority uncovered hostile SAM/FCR bearings (balancing Phase 5 `MultiBeamAESA` beam loads so 2 Growlers split cleanly instead of saturating at `3/3`).
- [x] **Single-Threat Smart Band Split + Stack**: When no uncovered flanking threats exist, wingmen/consorts stack on the primary enemy group while splitting priority bands (`Lead → Fire Control/SAM`, `Consort → Air Search`) to avoid redundant band dilution.
- [x] **Ship-Group Forward-Cone + Backlobe Friendly EMI Mitigation**:
  - [x] Avoid aiming auto-assigned ship jammer cones across nearby friendly consort hulls.
  - [x] **Backlobe Mitigation (Zero Ship Movement)**: Never moves ships or alters formation spacing — purely assigns *which already-positioned ship jams which target/band*. Because close-range shipboard jammers radiate `-15` to `-20 dB` backlobe bleed (`ComputeJammerOffBoresightEmission`), Shot Caller automatically deconflicts close-escort focus bands away from nearby consorts' active search bands (e.g., keeping close escorts on `X-Band` FCRs/seekers if a nearby `SPY-6`/`Type 346A` ship runs `S-Band`) and assigns the existing ship furthest out from the main body as the `S-Band` search jammer; if all ships are tightly packed, it deconflicts bands where possible and surfaces an EMI warning.

## 3. Strict Player Override Priority & Shot Caller UI (`Unit Status → Electronic Warfare`)
- [x] **Strict Player Priority**: Any manual jam order issued by the player to an individual aircraft or ship immediately sets `ManualOverride = true` and locks Shot Caller out of that unit (even if the player intentionally aims two units at the exact same target).
- [x] **`Return to Shot Caller` & Live Role/Band Readouts**: Add a 1-click **`Return to Shot Caller`** button (per-unit + group-wide reset) in `Unit Status → Electronic Warfare`, and clearly display each active unit's live Shot Caller role, assigned target/band, and backlobe-safety status while jamming (e.g., `DDG-125 [Outer Picket → Slava (S-Band)]`, `DDG-84 [Close Escort → Slava (X-Band, Backlobe Safe)]`, `Wing #3 [MANUAL]`, plus an amber `! Tight Formation Backlobe EMI` notice when ships are too close to avoid bleed).

## 4. Phase 6 UI / UX Redesign & Racetrack Distance-Drift Bugfix Spec (`Unit Status → Electronic Warfare`)

> **Why Redesign**: Live in-game review of `v0.6.0` revealed that the initial `RACETRACK ORBIT` and `COOPERATIVE SHOT CALLER` cards clashed with the rest of the `Electronic Warfare` tab (bright neon mint-teal `BrushBtnActiveTeal` buttons, 8 ragged auto-sized button rows forcing left-column scrollbars while ~45% of the right column sat empty on fighters, broken empty `Role: None · Band: Auto ·` Shot Caller rows on non-EW fighters, and no explicit "Apply / Start Now" button to commit selected orbit settings immediately).

### 4.1 Visual Language & Native Theme Parity (Hard Rules)
- [x] **Remove Neon Mint-Teal (`BrushBtnActiveTeal`)**: Replace all Phase 6 active mint-green fills with the existing EW tab's strict 4-color tactical hierarchy:
  - **Tactical Sky Blue (`BrushCyan`, dark text)**: Selected state inside mutually exclusive segmented bars (`Tight | Standard | Wide`, `Trail | Counter-Rotate`, `Fixed Map | Standoff | Follow Carrier`, `Ahead | Port | Stbd | Offset`, distance steps, `Auto` heading).
  - **Amber Gold (`BrushBtnActive`, dark text)**: Primary commitment CTA (**`✓ Start Orbit`**), active map-pick prompts (`Click 1: Center...`, `Click Target...`), and ON state for independent behavioral toggles (`Last WP`, `Alt Stagger`, `Eco`, `Coord: ON`).
  - **Emerald Green (`BrushGreen`, dark text)**: Reserved strictly for the header status badge pill when an orbit is live (`ACTIVE · 2 SLOTS`), matching `SPECTRUM CLEAR`. (`ARMED` uses Amber; `STANDBY` uses muted dark charcoal.)
  - **Subtle Crimson Outline (`BrushRed` border/text on dark bg)**: Used for **`✕ Stop`** / **`✕ Cancel Pick`** only while an orbit is Active, Armed, or Map-Picking (dimmed inactive slate when `Standby`).
- [x] **Full-Width Equal-Column Segmented Bars**: Replace every horizontal chip `StackPanel` (`MakeActionButton`) with edge-to-edge `Grid` segmented bars (`1*` columns, `4px` gaps, compact `22–24px` row height), matching `EMITTER POWER`, `RADAR EMISSION POSTURE`, `JAMMER POWER SPLIT`, and `Map Overlay Scope`.
- [x] **Consistent Outside Card Headers**: Place uppercase section headers (`RACETRACK ORBIT`, `COOPERATIVE SHOT CALLER`) *outside* their card borders with a right-aligned live status or master toggle pill, matching every other card in the tab.

### 4.2 Smart Two-Column Placement & Visibility (Zero Lopsided Scrolling)
- [x] **Non-Offensive-EW Aircraft (`F/A-18E`, CAP, AEW, Tanker, MPA)**:
  - Place `RACETRACK ORBIT` in the **Right Column** directly below `TACTICAL MAP LAYERS` — filling the empty ~45% bottom-right space so **neither column scrolls**.
  - **Hide `COOPERATIVE SHOT CALLER` completely** (zero offensive jammers in the flight).
- [x] **Offensive EW Aircraft (`EA-18G`, `EA-6B`, `EF-111`, `Tu-16PP`, etc.)**:
  - Place `RACETRACK ORBIT` in the **Left Column** below `Incoming Spectrum Picture` (keeping Left & Right columns height-balanced alongside the tall `JAMMER POWER SPLIT` + Surge + Escort telemetry column).
  - Show `COOPERATIVE SHOT CALLER` directly below it **only when the formation has `2+` offensive/escort EW-capable units**.
- [x] **Surface Ships**:
  - Never show `RACETRACK ORBIT`.
  - Show `COOPERATIVE SHOT CALLER` in the **Left Column** below `Incoming Spectrum Picture` **when the Task Group has `2+` ships and at least `1` noise-jammer-capable ship** (so players always see live backlobe EMI protection & `Coord: ON/OFF` even when 1 cruiser/destroyer jams alongside radar-only escorts).

### 4.3 Redesigned `RACETRACK ORBIT` Card & Explicit `✓` Commit UX ("Configure → Commit")
- [x] **Unified 3-Way Anchor Mode** (`[ Fixed Map | Standoff | Follow Carrier ]`): Eliminates contradictory buttons (`Standoff 60nm` dangling during `Follow Carrier`, etc.) so only controls relevant to the selected anchor mode are shown:
  1. **Outside Header Strip**: `RACETRACK ORBIT` (left) + Status Badge Pill (right: `STANDBY` | `ARMED` | `ACTIVE · N SLOTS` | `PICKING ON MAP`).
  2. **1-Line Live Summary** (top of card): e.g. `Wide (35×8 nm) · Trail · Follow Ahead 25nm · Auto Hdg` (turns amber bold with step instructions during map-pick mode).
  3. **Size Preset Bar** (3 equal columns, Sky Blue active): `[ Tight 12×4 | Standard 20×5 | Wide 35×8 ]`.
  4. **Pattern & Modifier Strip** (clean full-width split):
     - Left segmented selector (Sky Blue active): `[ Trail | Counter-Rotate ]`
     - Right compact ON/OFF flags (Amber active): `[ Alt Stagger ]` `[ Last WP ]` *(+ `[ Eco ]` on EW-eligible aircraft only)*.
  5. **Anchor Mode Bar** (3 equal columns, Sky Blue active): `[ Fixed Map | Standoff | Follow Carrier ]`.
  6. **Contextual Anchor Sub-Row(s)** *(only the active mode's controls render)*:
     - **`Fixed Map`**: Full-width map action button `[ Place & Aim on Map (2-Click) ]`.
     - **`Standoff`**: Range bar `[ 40nm | 60nm | 80nm | 100nm | 120nm ]` + map action button `[ Pick Standoff Target on Map ]`.
     - **`Follow Carrier`**: Station bar `[ Ahead | Port | Stbd | Keep Offset ]` + Distance bar `[ 15nm | 25nm | 40nm | 60nm | 80nm ]` *(Distance bar auto-hides when `Keep Offset` is selected)*.
  7. **Compact Heading Trim Strip** (works across all 3 anchor modes, including facing a threat while following a carrier): `Hdg:` `[ -15° | Auto | +15° | Face Pt ]`.
  8. **Primary Commit / Stop Footer** (separated by a `1px` hairline divider, `~70% / ~30%` split):
     - **Left — Primary Check / Apply Button (`✓ Start Orbit` when Standby/Armed; `✓ Apply` when Active)** (Amber Gold primary CTA):
       - Immediately forces the flight into **Racetrack mode right now** (`EwRacetrackManager.ApplyAndStartRacetrackNow(ac)`) using all currently selected settings — never leaving the user stuck in `Standby` after picking options or clicking `Cancel` earlier:
         - **`Follow Carrier`**: Resolves carrier/flagship anchor (re-acquiring flagship if cleared), computes the exact live station (`Ahead`/`Port`/`Stbd`/`Keep Offset` at `FollowDistanceNm`), sets `EnabledAtLastWaypoint = true`, and immediately routes/engages the group into the racetrack.
         - **`Standoff`**: If an aim point already exists, immediately recomputes the anchor at `StandoffRangeNm` and routes/engages; if no aim point is set yet, automatically enters 1-click `Standoff` map-pick mode with an amber prompt (never a dead click).
         - **`Fixed Map`**: Immediately enters the racetrack using the existing live center — or, if none is set yet (or the flight is in open air / mid-transit and the player wants to orbit *now*), immediately captures the group leader's **current position** as anchor and starts orbiting immediately! *(To delay orbit until the end of a plotted route instead, toggle `Last WP` without forcing `✓ Start Orbit`.)*
         - **When already `Active`**: Clicking `✓ Apply` forces an immediate geometry recompute + slot/altitude/waypoint re-sync across the flight.
       - Also expose **`✓ Start / Apply Racetrack Now`** at the top of the right-click `Racetrack Orbit ▸` context menu for parity.
     - **Right — Stop / Cancel Button (`✕ Stop` / `✕ Cancel Pick`)**: Immediately cancels active map picking or exits & disarms the racetrack cleanly.
- [x] **Decoupled Standby Editing**: While `Standby`, clicking `Preset`, `Pattern`, `Follow Carrier`, `Station`, `Distance`, `Alt Stagger`, or `Eco` cleanly updates the pending configuration (without jerking aircraft off-course on every intermediate click) until the player commits via **`✓ Start Orbit`** or a map-pick click. While already `Active`, live adjustments smoothly update the running orbit (and `✓ Apply` force-syncs on demand).

### 4.4 Redesigned `COOPERATIVE SHOT CALLER` Card
- [x] **Visibility Gate (`2+` EW Units)**: Only render when the formation/task group contains at least `2` offensive/escort EW-capable units (`IsEwCoordinatorEligible`), eliminating empty `Role: None · Band: Auto ·` cards on standard fighter flights.
- [x] **Outside Header + Right-Aligned Toggle Pill**: `COOPERATIVE SHOT CALLER` on the left + **`Coord: ON` / `Coord: OFF`** Amber/Slate toggle pill on the right (matching `EMCON` / `Map Overlay: ON`).
- [x] **Clean Status & Roster Formatting**:
  - Never emit trailing `·` separators or empty `UnitName:` lines; show `Standby — Waiting for Lead Jam Order` when idle.
  - Format active members cleanly: `▸ EA-18G #1 · Lead · Fire Ctrl (X) → Slava`, `• EA-18G #2 · Flank Cover · Search (S) → Udaloy`, `• EA-18G #3 · [MANUAL]`, `▲ DDG-84 · Tight Backlobe EMI (-12%)`.
- [x] **Full-Width 2-Column Override Reset Bar**: `[ Return Unit to Auto | Return Group to Auto ]` (highlighted only when the unit or group actually has an active `MANUAL` override; muted slate otherwise).

### 4.5 Verified Racetrack Distance-Drift & Waypoint-Queue Bugfixes (Code Audit Findings)
- [x] **Bugfix 1 — Cold-Side Anchor Drift (`+widthNm` Added on Every Racetrack Re-Entry / Restart)**:
  - *Root cause*: `RacetrackAndShotCallerMath.ComputeRacetrackCornersUnity(..., coldTurn: true)` places the hot leg (`WP1`–`WP2`) at `CenterUnity` (`nHot = 0`) and the cold leg (`WP3`–`WP4`) **`+widthNm` (`+4 / +5 / +8 nm`) further back** (`nCold = +widthU`). If a flight exits/cancels or resumes on the cold leg (or with 1 remaining `EwRT_WP3`/`WP4` corner), `CaptureAnchorFromAircraft` (`EwRacetrackManager.cs:1241-1257`) overwrites `cfg.CenterUnity` with that cold-leg position, pushing the racetrack another `+4 / +5 / +8 nm` further away every cycle.
  - *Fix*: Never overwrite an existing `cfg.HasLiveCenter` with an `EwRT_` waypoint or cold-leg position during re-entry/resume (only recapture `CenterUnity` on an explicit new non-`EwRT_` player waypoint, explicit map placement, or first-time engagement with `!cfg.HasLiveCenter`), and ensure `Keep Offset` (`CustomLastWaypoint`) anchors to the true logical `CenterUnity` rather than a cold corner.
- [x] **Bugfix 2 — `Follow Carrier` `0.5 nm` Refresh Resets `CornerIndex` Back to Corner `0`**:
  - *Root cause*: `rt.CornerIndex` is assigned once in `ApplySlotsToGroup` and never advanced as corners complete in `OnFixedUpdateRacetrack` (`EwRacetrackManager.cs:1046-1054`). Whenever the carrier sails `>= 0.5 nm`, `RefreshActiveGroupWaypoints` clears all `EwRT_` waypoints and calls `QueueFullRacetrackLoop` from `rt.CornerIndex` (`WP1`), causing the flight to break off mid-leg and turn back toward Corner `0` repeatedly.
  - *Fix*: Track the live front corner index (`rt.CornerIndex`) by reading the active front `EwRT_WP<N>` task (or advancing `rt.CornerIndex` each time a corner is consumed) so moving-anchor refreshes preserve the aircraft's current leg smoothly.
- [x] **Bugfix 3 — `setWaypointTask` Inserts After `SelectedTask` Instead of Appending to Queue Tail**:
  - *Root cause*: Vanilla `ObjectBase.setWaypointTask` checks `_userRoot.SelectedTask` and calls `_userRoot.AddTask(task, selectedTask)`, inserting newly queued `EwRT_` corners into the **middle** of `TaskViewModels` whenever an earlier waypoint is selected — scrambling loop order into criss-crossing legs with inflated plotted route distances.
  - *Fix*: Deselect `TaskViewModels` (`vm.Selected = false`) before queuing `EwRT_` corners (or append directly via `ac._userRoot.AddTask(task)`) so every corner always appends strictly to the tail of the 4-corner queue.
- [x] **Bugfix 4 — Post-Cancel `Follow Carrier` Dead State**:
  - *Root cause*: `CancelRacetrackNow(ac, clearArmedFlag: true)` disarms `EnabledAtLastWaypoint` while leaving `AnchorMode = FollowCarrier`, displaying `Standby · Follow (Ahead 25nm)` with no commit button to re-engage it.
  - *Fix*: Resolved cleanly by the new **`✓ Start Orbit`** (`ApplyAndStartRacetrackNow`) button and decoupled Standby configuration (Section 4.3).

## 5. Offline Verification, Staging & Test Mission
- [x] Extend `Tools/EwCalibrationTest` with Phase 6 checks (racetrack broadside geometry, `Tight`/`Standard`/`Wide` preset leg/width sizing, `Trail` vs. `Counter-Rotate` staggered altitude separation, gentler `MultiBeamAESA` dual-pod bank masking, non-EW approach-heading racetrack orientation, Air + Ship deconfliction, single-target band split, ship forward+backlobe EMI mitigation, `ManualOverride` lock, `0 bytes` GC).
- [x] Extend `Tools/EwCalibrationTest` with regression checks for Bugfix 1 (repeated re-entry / restart zero anchor drift), Bugfix 2 (`Follow Carrier` refresh preserves active `CornerIndex`), and `ApplyAndStartRacetrackNow` across all 3 anchor modes.
- [x] Build `DynamicEwMod.csproj` (`Release`), stage via `stage_workshop.ps1`, and deploy 100%-Vanilla `DynamicEW-P6-TC01` test mission (`tests/missions/` + `StreamingAssets/user/missions/` + [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).

## 6. In-Game Test Checklist (Phase 6 Milestone Gate)
- [ ] **Redesigned Phase 6 UI, `✓ Start Orbit` Commit & Zero Distance Drift**: Select a non-EW fighter (`F/A-18E`), confirm `RACETRACK ORBIT` sits cleanly in the bottom-right column with native Sky Blue / Amber / Slate full-width segmented bars (zero mint-green, zero scrollbar, `COOPERATIVE SHOT CALLER` hidden); pick `Wide` + `Follow Carrier` + `Ahead` + `25nm` and click **`✓ Start Orbit`** to confirm immediate engagement; run multiple full laps + a `Cancel` → **`✓ Start Orbit`** cycle + carrier movement (`>= 1 nm`) and verify zero distance/anchor drift, zero mid-leg Corner-0 resets, and clean 4-corner waypoint ordering.
- [ ] **Last-Waypoint Configurable Racetrack (EW + Any Air Group + Enemy AI)**: Give a 2-ship `EA-18G` flight a single standoff waypoint + jam order; confirm both jets automatically enter staggered broadside racetrack legs at the last waypoint (wings-level RAT `100%`, gentler dual-pod `MultiBeamAESA` bank masking during end-turns), switch `Tight (12×4)` / `Standard (20×5)` / `Wide (35×8 nm)` presets and `Trail` vs. `Counter-Rotate` (`±1,500–2,000 ft` alt stagger) cleanly, and break out immediately if given a new waypoint. Also verify the optional 1-click `Racetrack Orbit` on a non-EW aircraft (e.g., CAP/tanker) and confirm an Enemy AI EW aircraft flies broadside racetrack legs instead of tight `JammerHold` circles.
- [ ] **Air Flight Shot Caller & Manual Override**: Order Flight Lead to jam against spread enemy ships; confirm Wing #2 automatically covers the flanking SAM ship, manually aim Wing #2 onto Lead's target to confirm strict player priority (`MANUAL`), then click `Return to Shot Caller` to hand it back.
- [ ] **Ship Group Shot Caller & Backlobe EMI Mitigation**: Order a 2-ship task group (e.g., `DDG` + picket escort) to jam; confirm zero ship movement/formation changes, outer/forward picket handles search-band jamming while close consorts avoid backlobe/forward-cone Friendly EMI onto nearby `S-Band` radars, and `Unit Status → Electronic Warfare` clearly displays each ship's live Shot Caller role, band, and backlobe-safety status (`Outer Picket`, `Close Escort · Backlobe Safe`, or `! Tight Formation Backlobe EMI`).
