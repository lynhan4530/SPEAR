# Phase 3 — Escort Jamming Bubbles & Multi-Pod Smart Focusing

> **Status**: `[x] Complete & Verified In-Game (v0.3.0)` — Verified in `P3-TC01` & `P3-TC02`  
> **Prerequisites**: Phase 2 complete and verified in-game.  
> **Milestone Goal**: Activate escort cover bubbles (`_coverRange`) so EW aircraft protect nearby strike packages, add smart multi-pod/multi-band threat focusing, and expand the Bottom-Bar EW Energy Strip with Jammer Surge thermal management.  
> **Reference**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md)

---

## 1. Escort Cover Geometry (`_coverRange`)
- [x] Activate `ECMParameters._coverRange` (already set on `51` Workshop jammers in [all_ecm_systems.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_ecm_systems.csv), clamped `[3.0, 20.0]` nmi + curated defaults for `0`-cover systems like `AN/ALQ-99`, `AN/ALQ-249`, `Buket_OECM`, `B-52G_OECM`) using analytical distance/domain geometry (zero extra raycasts).
- [x] Screen friendly strike aircraft flying inside an active escort jammer's protective bubble against enemy radars covered by the jammer's active corridor and bands (Vanilla + `EgEwBridge`).

## 2. Smart Multi-Pod / Multi-Band Threat Focusing
- [x] Bypass vanilla's 1-jam-channel cap (`UpdateNumberOfFreeJamChannels` / `MapUnitViewModel`) internally in `SP_DynamicEW` without breaking vanilla UI bindings.
- [x] Automatically concentrate multi-pod / multi-band EA power onto the enemy radar bands actively painting the strike package (`JammerFocusBand.Auto` + `ManagedSecondaryPod` secondary bearing steering).

## 3. Unit Status EW Tab & Tactical Map — Phase 3 Expansion
- [x] Add **Jammer Surge** button + thermal gauge (`~45s` high-duty overdrive burst followed by automatic cooldown step-down) to `Unit Status → Electronic Warfare` and opt-in `EwEnergyStripHud`.
- [x] Show active pod / threat-band allocation & escort bubble summary on the selected EW aircraft or ship, plus dashed escort bubble & secondary pod cones on `EwMapOverlayManager`.

## 4. Offline Verification, Staging & Test Missions
- [x] Add unit tests (Checks 13–17) for `_coverRange` escort geometry, smart threat-band focusing, Jammer Surge thermal state transitions, and `0 bytes` GC allocation.
- [x] Build `DynamicEwMod.csproj` (`Release`), re-stage to `StreamingAssets\DynamicEwMod\`, and deploy `DynamicEW-P3-TC01-EscortBubble-And-SurgeCooldown.ini` (`StreamingAssets\user\missions\` + [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).

## 5. In-Game Test Checklist (Phase 3 Milestone Gate)
- [x] **Escort Bubble Test**: Verified in `P3-TC01` (`EA-6B` + `Slava`/`Sovremenny`) & `P3-TC02` (`EA-18G 2020` `AN/ALQ-249` + `Type 055`/`Type 052D`); jets inside the tight escort corridor/bubble are screened while off-axis stragglers outside are detected and engaged earlier.
- [x] **Smart Focusing**: Verified in `P3-TC01` & `P3-TC02`; multi-pod `EA-6B`/`EA-18G` splits spare pods onto secondary threats (dashed magenta cone) and `Focused` (`Auto`) senses active threat radar bands.
- [x] **Jammer Surge Cooldown**: Verified in `P3-TC01` & `P3-TC02`; `SURGE` boosts short-term screening, climbs thermal bar to `100%` (~45s), steps down automatically into `COOLING`, and recovers cleanly at `<= 35%`.
