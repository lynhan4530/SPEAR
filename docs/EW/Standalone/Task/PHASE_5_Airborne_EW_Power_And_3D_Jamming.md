# Phase 5 — Airborne EW Power Management & True 3D Jamming Vectors

> **Status**: `[x] Complete` (`v0.5.0` — In-Game Verified on `P5-TC01` & `P5-TC02`, Offline Checks 1–28 Passed, Release Built & Staged)  
> **Prerequisites**: Phases 1–4 complete and verified in-game.  
> **Milestone Goal**: Add realistic airborne EW power budgets (RAT airspeed-to-power, modest symmetrical pod fuel drag, shared radar/jammer electrical bus, altitude cooling, 3-way Pod Strategy) and true 3D jamming geometry (3D elevation cones / overhead cone of silence, 2D fan vs. 3D pencil radar altitude separation, gentle airframe bank masking).  
> **Reference**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md)

---

## 1. EW Plane Power Management (100% Symmetrical Player & AI)
- [x] **RAT Airspeed & Pod Fuel Classification (`ecm_system_profiles.csv`)**: Classify RAT-powered pods (`AN/ALQ-99`, `AN/ALQ-249 NGJ`, `L004`, etc.) vs. internal engine-generator jammers (`Tu-16P Buket`, `B-52`, `Khibiny`, `Y-9G`) in `data/ew_tables/ecm_system_profiles.csv`.
- [x] **RAT Airspeed-to-Power Curve (`[Gameplay Estimate]`)**: Below `~240 kts` (Mach `< 0.40`), RAT pod output sags to `~75%–85%`; `350–450+ kts` (Mach `0.65+`) delivers `100%` rated power. Internal generator jammers remain speed-independent.
- [x] **Pod Fuel Drag (`Aircraft.UpdateFuelConsumption`, `[Gameplay Estimate]`)**: Hook `Aircraft.UpdateFuelConsumption(ref float deltaDistanceInMeters)` (zero-GC, preserves `_unlimitedFuel`, map range rings, and Bingo-Fuel return) with modest symmetrical fuel burn:
  - [x] RAT pods: `+3%` in `Eco Loiter`, `+8–12%` normal active jamming, `+22–25%` during `Jammer Surge`.
  - [x] Internal engine-generator jammers: `+4%` normal bleed-fuel, `+12%` during `Jammer Surge`.
- [x] **Shared Aircraft Electrical & Cooling Bus (`[Gameplay Estimate]`)**:
  - [x] Tactical EW fighters (`EA-18G`, `EA-6B`, `J-16D`, `EF-111`): active jamming caps nose radar at `Balanced` (no simultaneous `Burn-Through` + `Surge`) and adds `+25%` Surge heat rate if nose radar is ON; turning nose radar OFF (`Quiet Jamming`) grants `+15%` slower heat rise & faster cooldown.
  - [x] Heavy EW airframes (`Tu-16P`, `B-52`, `Y-9G`, `EC-130`): dedicated APU headroom (no nose-radar penalty and slower heat rise).
- [x] **Altitude Cooling (`[Gameplay Estimate]`)**: Freezing high altitude (`>= 25,000 ft`) slows Surge heat buildup & speeds cooldown by `~25%`; warm sea-level air (`< 5,000 ft`) increases Surge heat buildup by `~15%`.
- [x] **3-Way Airborne Pod Strategy & Airborne EW Quick-Roster (`Unit Status → Electronic Warfare`)**:
  - [x] Add `Auto Split` (default), `Full Corridor` (locks all pods onto primary bearing), and `Eco Loiter` (`65%` power `[Gameplay Estimate]`, `+3%` fuel, quieter ESM) controls for multi-pod EW aircraft.
  - [x] Add a compact **Airborne EW Quick-Roster / Flight Switcher** in `Unit Status → Electronic Warfare` (complementing the ships-only Task Group Roster) so players can rapidly switch between airborne EW platforms (`EA-18G`, `EA-6B`, `Tu-16P`) without hunting on the map.

## 2. True 3D Jamming Vector Geometry
- [x] **3D Jammer Elevation Cone & Overhead Cone of Silence (`[Gameplay Estimate]`)**: Upgrade jammer transmit beams, Phase 3 `ManagedSecondaryPod` steering, and Friendly EMI off-boresight checks from 2D (`y = 0`) to true 3D vectors. Tactical pods (`ALQ-99`, `Buket`) roll off steeply past `-40°` to `-45°` look-down (`-60°` for AESA `NGJ`), creating a `-12` to `-20 dB` overhead cone of silence and eliminating false high-altitude overhead Friendly EMI.
- [x] **2D Fan-Beam vs. 3D Pencil-Beam Radar Altitude Separation (`radar_eccm_profiles.csv`)**: Classify our `1,013` curated radars with vertical beamwidth / 2D-vs-3D flag:
  - [x] **2D Air-Search Radars** (`SPS-40`, `SPS-49`, `LW-08`, `Top Steer`): Narrow azimuth, tall `~30°` vertical fan (`[Gameplay Estimate]`) — high-altitude jammers on the same bearing still blind them against sea-skimmers below.
  - [x] **3D Radars & FCRs** (`SPY-1`, `SPY-6`, `Type 346A`, `SPS-48`, `Top Plate`, fighter AESA, targeting radars): Narrow pencil beam in both azimuth and elevation — can look underneath high-altitude jammers to spot low sea-skimmers.
- [x] **Gentle Airframe Banking / Wing Masking (`[Gameplay Estimate]`)**: Read aircraft live 3D roll (`transform.up` / `transform.right`); hard banking (`> 35°`) that shadows the pod toward the victim radar applies a smooth `-6` to `-12 dB` dip (never total blackout), recovering immediately wings-level.
- [x] **`EgEwBridge` & UI Telemetry**: Feed 3D elevation roll-off, bank masking, RAT airspeed factor, and bus state cleanly into `EgEwBridge` (`0 bytes` GC), and display a compact 1-line 3D Geometry & Power readout (`RAT % | Elev° | Bank Mask | Alt Cool`) on `Unit Status → Electronic Warfare` + F10 `EwDebugOverlay`.

## 3. Era-Scaled Architecture Trade-Offs & Workshop Outlier Hygiene
- [x] **Preserve Honest `.ini` ERP Baselines**: Do **not** stack extra passive Cold War vs. Modern kW multipliers on top of Vanilla/Workshop `.ini` values (e.g., `AN/ALQ-249` `421.8 kW` vs. `AN/ALQ-99` `34.8 kW` = `12.1x`; `eu_SPY-6(V1)` `1,584,893 MW` vs. `SPY-1A` `100,475 MW` = `15.8x`), letting `.ini` ERP + Phase 1 ECCM tiers handle raw baseline power without double-counting.
- [x] **PESA vs. AESA / LPI Burn-Through Trade-Offs** (`[Gameplay Estimate]` — real-world parameters classified, grounded in centralized TWT time-sharing vs. distributed AESA sub-arrays):
  - [x] `PESA` Burn-Through pays a heavier off-axis flank search loss and louder ESM spike than `AESA` / `LPI` Burn-Through (`LegacyMechanical` remains locked out of electronic burn-through).
- [x] **Tube/TWT vs. GaN AESA Jammer Surge Thermal Profiles** (`[Gameplay Estimate]` — exact timers classified, grounded in TWT thermal limits vs. liquid-cooled GaN AESA):
  - [x] `Barrage` (tube/TWT) runs shorter Surge bursts with slower cooldown & lower overheat throttle; `Spot` mid-tier; `MultiBeamAESA` (GaN solid-state) sustains longer bursts with faster cooldown & gentler throttle.
- [x] **Soft Workshop Ship Jammer ERP Outlier Clamping**: Clamp extreme Workshop ship jammer ERP outliers (e.g., `eu_AN/SLQ-32(V7)` and `RJZ-XXX_OECM` at `94,868 kW` ERP = `225x` `AN/ALQ-249`) to realistic upper bounds per platform class without mutating `.ini` files.
- [x] **Single-Pod `MultiBeamAESA` Beam Splitting (Option A — Up to 3 Beams, Cognitive Blend `[Gameplay Estimate]`)**:
  - [x] Allow a single `MultiBeamAESA` Offensive/Universal sensor (`AN/ALQ-249`, `SLQ-32(V)7`, `L175M`, `NETTUNO-4100`, `RJZ-XXX_OECM`) to form up to **3 independent beams** (`1` primary + up to `2` automatic off-axis threat beams via zero-GC fixed virtual beam slots in `Auto Split`; collapses to **1 full-power beam** in `Full Corridor`).
  - [x] Apply cognitive blend power scaling (`~1/M^{1.4}` `[Gameplay Estimate]`: `1 beam = 100%` EIRP, `2 beams = ~38%` EIRP / `~78%` standoff reach each, `3 beams = ~21%` EIRP / `~68%` standoff reach each; grounded in phased-array $1/M$ time-sharing vs. $1/M^2$ sub-array physics).
  - [x] **`N > 3` Threat Handling**: Ships sharing the same beam cone are covered together by 1 beam; if `4+` separate bearings appear, Beams #2–#3 prioritize highest-threat active SAM/FCR bearings first and leave excess bearings uncovered rather than over-diluting.
- [x] **DRFM / Defensive Jammer Missile Salvo Saturation (Option A `[Gameplay Estimate]`)**:
  - [x] Cap full-strength simultaneous terminal deception channels per defending jammer era (`1–2` simultaneous missiles on Cold War `Barrage`/`Spot`/legacy `Deceptive`; `4–6` simultaneous missiles on modern `MultiBeamAESA` DRFM), degrading smoothly (`cap / count`) when larger salvos overwhelm the jammer.
- [x] **UI Board & Tactical Map Saturation Readouts (`Unit Status → Electronic Warfare` & `EwMapOverlayManager`)**:
  - [x] Display `Active Beams: X / 3` + per-beam target/bearing summary + reach %, turning amber with **`SATURATED — K Threats Uncovered`** when `N > 3` separate bearings exceed beam capacity.
  - [x] Display **`DECM Channels: X / Cap (SATURATED)`** when inbound missile salvos exceed defensive jammer channel capacity.
  - [x] Render primary + split virtual beam cones on `EwMapOverlayManager` so uncovered enemy bearings are visually obvious on the map.

## 4. Offline Verification, Staging & Test Mission
- [x] Extend `Tools/EwCalibrationTest` with Phase 5 math (RAT speed/fuel, 3D cones/2D-vs-3D separation, bank masking, PESA-vs-AESA Burn-Through, Tube-vs-GaN Surge, Workshop ERP clamping, `MultiBeamAESA` 1/2/3-beam power curve, `N > 3` threat selection, and DECM salvo saturation) & `0 bytes` GC checks.
- [x] Build `DynamicEwMod.csproj` (`Release`), stage via `stage_workshop.ps1`, and deploy 100%-Vanilla `DynamicEW-P5-TC01` test mission (`tests/missions/` + `StreamingAssets/user/missions/` + [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).

## 5. In-Game Test Checklist (Phase 5 Milestone Gate)
- [x] **RAT Speed & Endurance**: Compare an `EA-18G` in `Eco Loiter` vs. `Jammer Surge` at slow loiter vs. `400+ kts` cruise; verify RAT power output, fuel range ring updates, and altitude cooling at `30,000 ft` vs. `2,000 ft`.
- [x] **Shared Bus & Airborne Quick-Roster**: Toggle nose radar OFF on an actively jamming `EA-18G` and confirm slower Surge heat rise; confirm `Burn-Through` is capped while actively jamming; switch between airborne EW flights cleanly using the Airborne EW Quick-Roster in `Unit Status → Electronic Warfare`.
- [x] **Overhead Cone of Silence & 3D EMI**: Fly a high-altitude Growler directly over a friendly carrier and an enemy SAM ship; verify no overhead Friendly EMI and steep look-down signal drop.
- [x] **2D Fan vs. 3D Pencil Look-Under**: Jam an `SPS-49` (2D) ship vs. a `SPY-6` / AESA (3D) ship from `32,000 ft` while a sea-skimmer approaches low underneath; confirm the 3D radar looks under the high-altitude jammer much better than the 2D radar.
- [x] **Racetrack Bank Masking**: Watch a hard-banking jet (`> 35°` roll) momentarily dip jammer power smoothly without a total blackout, recovering immediately wings-level.
- [x] **Era Trade-Offs, `MultiBeamAESA` Splitting & Salvo Saturation**: Compare `SPY-1A` (PESA) vs. `SPY-6`/`Type 346A` (AESA) Burn-Through flank/ESM penalties, `Buket`/`ALQ-99` vs. `NGJ` Surge endurance, and verify Workshop `3,000 kW` ship jammer outliers stay balanced. Test 1 `AN/ALQ-249` Growler against `4+` spread enemy ships (`Auto Split` 3/3 `SATURATED` UI warning + map cones vs. `Full Corridor` 1-beam focus) and compare a `1`-missile shot vs. an `8`-missile saturation salvo against a defending ship (`DECM Channels` saturation readout).
