# `SP_DynamicEW` — Master Task Overview

> **Project Status**: Phase 6 Code Complete & Staged (`v0.6.0` — Pending In-Game QA) | Phases 1–5 Verified In-Game  
> **Target Assembly**: `DynamicEwMod.dll` (Standalone 4th companion mod alongside `CecMod`, `SP_DynamicRCS`, and `SP_DynamicIR`)  
> **Source of Truth**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md) | **Build Standards**: [04_WORKFLOWS_AND_BUILD_STANDARDS.md](file:///G:/Project/DynamicEW/docs/kb/04_WORKFLOWS_AND_BUILD_STANDARDS.md) | **Test Missions**: [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)

---

## 1. Milestone Progress Tracker

Every phase below is an **independently playable and testable in-game milestone**.

| Phase | Status | Core Milestone Goal | Playable In-Game Verification | Checklist |
|---|---|---|---|---|
| **Phase 1** | `[x] Complete` | Directional jamming corridors, True Era Separation, finite band power, SSJ/EMCON/HOJ/EMI fixes, *ExtendedGuidance* bridge, native `Unit Status → Electronic Warfare` tab (Option 1 Emitter Power + Option A Task Group Roster), docked bottom-right `EW` button & Tactical Map EW Overlay | Corridor vs. off-axis target + `CecMod` consort, EMCON off recovery, Cold War vs. AESA burn-through, 1-by-1 Burn-Through trade-off, live Friendly EMI, silent standoff jammer HOJ fix | [PHASE_1_Core_RF_Jamming_And_Energy_Strip.md](file:///G:/Project/DynamicEW/Task/PHASE_1_Core_RF_Jamming_And_Energy_Strip.md) |
| **Phase 2** | `[x] Complete` | Continuous missile burn-through, wide-miss soft-kill overhaul, jammer + chaff/decoy synergy, sloppy HOJ & strict EMCON / 6.0s auto-shutoff (`v0.2.0`) | Cold War vs. modern missiles (jam-only, chaff-only, jam+chaff), no 3 nmi sea-dives, sloppy HOJ, EMCON + auto-shutoff, IR missiles untouched (`P2-TC01` & `P2-TC02`) | [PHASE_2_Terminal_Missile_Defense_And_Chaff.md](file:///G:/Project/DynamicEW/Task/PHASE_2_Terminal_Missile_Defense_And_Chaff.md) |
| **Phase 3** | `[x] Complete` | Escort jamming bubbles (`_coverRange`), smart multi-pod band focusing & Jammer Surge thermal cooldown (`v0.3.0` — `P3-TC01` & `P3-TC02` verified in-game) | EA-6B / EA-18G escorting a strike group vs. SAM cruiser; inside-bubble screening vs. stragglers, Jammer Surge cooldown (`P3-TC01` & `P3-TC02`) | [PHASE_3_Escort_Bubbles_And_Multi_Pod_Focusing.md](file:///G:/Project/DynamicEW/Task/PHASE_3_Escort_Bubbles_And_Multi_Pod_Focusing.md) |
| **Phase 4** | `[x] Complete` | `EsmVisibilityPatch` multi-pod sync, `CecMod` 4-Tier datalink/command-uplink jamming (`CecEwBridge`), live hover peer-link breakdown & native ECS multi-ship/AWACS strobe triangulation (`v0.4.0` — `P4-TC01` & `P4-TC02` verified in-game) | Command-guided SAM ship vs. Link 16 / CEC AEGIS destroyer under jamming; 2+ ships triangulating a fuzzy jammer track (`P4-TC01` & `P4-TC02`) | [PHASE_4_Networked_EW_And_CecMod_Synergy.md](file:///G:/Project/DynamicEW/Task/PHASE_4_Networked_EW_And_CecMod_Synergy.md) |
| **Phase 5** | `[x] Complete` | Airborne EW power management (RAT speed/fuel, shared bus, altitude cooling, 3-way Pod Mode, Airborne Quick-Roster), true 3D jamming vectors (elevation cone, 2D-vs-3D radar separation, bank masking), era-scaled Burn-Through/Surge trade-offs, Workshop ERP clamping, `MultiBeamAESA` 3-beam splitting + salvo saturation & pop-out `3D Profile` window (`v0.5.0` — `P5-TC01` & `P5-TC02` verified in-game) | `EA-18G` / `EA-6B` RAT speed/fuel + Quiet Jamming bus + Quick-Roster, overhead cone of silence, `SPS-49`/`SPS-40` vs. `SPY-6`/`SPY-1A` look-under, `4+` ship `MultiBeamAESA` saturation & 8-missile salvo test (`P5-TC01` & `P5-TC02`) | [PHASE_5_Airborne_EW_Power_And_3D_Jamming.md](file:///G:/Project/DynamicEW/Task/PHASE_5_Airborne_EW_Power_And_3D_Jamming.md) |
| **Phase 6** | `[~] Code Complete & Staged` | EW AI, cooperative Air Flight & Ship Group "Shot Caller" (`1A/2A/3A`), ship backlobe EMI mitigation, out-of-panel EMI alerts (`EW !`), strict Player Priority + `Return to Shot Caller` button, & configurable last-waypoint Racetrack Orbit (`Option A`: Fixed/Follow Carrier, Trail/Counter-Rotate, Stagger Alt, Face Map Point) | Staggered `EA-6B` / `EA-18G` last-waypoint racetrack (`Tight`/`Standard`/`Wide`), `EKA-3B` unarmed `Racetrack Orbit`, AI `Tu-16P` standoff racetrack, Air/Ship Shot Caller + `MANUAL` override + `Return to Shot Caller`, ship backlobe EMI mitigation (`P6-TC01`) | [PHASE_6_EW_AI_Cooperative_Formations_And_Racetrack.md](file:///G:/Project/DynamicEW/Task/PHASE_6_EW_AI_Cooperative_Formations_And_Racetrack.md) |
| **Phase 7** | `[ ] Not Started` | Full 4-mod suite balance, zero-GC stress test, KB sync & Steam Workshop / `StreamingAssets` packaging | Large 1980s & 2020s carrier/land-SAM battles with full 4-mod suite + *ExtendedGuidance* + *Pacific 2027*, clean Workshop package load (`P7-TC01`) | [PHASE_7_Suite_Balance_Stress_Test_And_Release.md](file:///G:/Project/DynamicEW/Task/PHASE_7_Suite_Balance_Stress_Test_And_Release.md) |

---

## 2. Locked-In Design Decisions (Quick Reference)

| # | Topic | Locked-In Rule |
|---|---|---|
| **1** | **Mod Packaging** | Standalone 4th companion mod (`DynamicEwMod.dll`), zero `.ini` overrides, auto-detects `CecMod`, `SP_DynamicRCS`, `SP_DynamicIR`, *ExtendedGuidance*, and *Pacific 2027*. |
| **2** | **Milestones** | 7 phases; every phase is independently playable and testable in-game. |
| **3** | **Search Radar SSJ & Friendly EMI** | Active SSJ degrades Search Radars by default (when ON). Friendly Co-Band EMI is **ON by default** with an F10 toggle and clear warnings. |
| **4** | **Home-on-Jam (HOJ)** | Noticeably sloppy/inaccurate so players never have to micro-toggle jammers off in big air battles. |
| **5** | **Player vs. AI Fairness** | 100% symmetrical rules for player and AI units. |
| **6** | **Phases 1–7 Scope** | Radar & Radio EW only (GPS jamming and EO/IR DIRCM are optional post-1.0 tracks; DRFM ghost tracks deferred). |
| **7** | **UI Separation** | **F10 (`8944`, `Ctrl+Shift+F12`) is strictly for Debug / Telemetry / Global Config**. Gameplay EW controls live in the native **Unit Status → `Electronic Warfare`** tab + docked bottom-right **`EW`** map overlay button (legacy floating bottom bar is retired to an opt-in F10 toggle). |
| **8** | **EMCON & Defensive ECM** | Strict EMCON blocks all jamming (including defensive/SSJ). Outside EMCON, defensive ECM auto-triggers for inbound missiles and auto-shuts off after the threat passes. |
| **9** | **Standoff Balance** | Realistic doctrine: Cold War dishes lose ~70–85% mainlobe + bleed on flanks; modern AESA loses ~35–55% mainlobe with strong sidelobe rejection. |
| **10** | **Terminal Missile Overhaul** | Replace 3.0 nmi sea-dive with lightweight vector steering (wide misses / decoy seduction / re-acquisition). |
| **11** | **Jammer Triangulation** | `CecMod` multi-ship / AWACS cross-bearing fixes feed a fuzzy track onto the normal tactical map. |
| **12** | **Gameplay EW Energy UI** | Native **Unit Status → `Electronic Warfare`** tab (`Radio Routine → Electronic Warfare`) with Task Group Ship Roster, Emitter Power chips (`EMCON`, `Air`, `Surf`, CIWS-filtered), `Stealth`/`Balanced`/`Burn-Through`, `Wide Coverage`/`Focused Band` + Priority Band, Tactical Map EW Overlay (`Ship`/`Group`/`Fleet`), and docked bottom-right **`EW`** toggle (`Alt+E`). |
| **13** | **Airborne EW Power & 3D Vectors (Phase 5)** | Full realistic RAT airspeed-to-power, modest symmetrical pod fuel drag (`[Gameplay Estimate]`: `+3%` Eco / `+8–12%` normal / `+22–25%` Surge, Player & AI), shared radar/jammer bus, altitude cooling, 3-way Pod Strategy (`Auto Split`/`Full Corridor`/`Eco Loiter`), **Airborne EW Quick-Roster / Flight Switcher** in `Unit Status → Electronic Warfare`, plus true 3D elevation cone/cone-of-silence, 2D fan vs. 3D pencil radar separation, and gentle bank masking. |
| **14** | **Era-Scaled Trade-Offs & Outlier Clamping (Phase 5 — Option A)** | Preserve `.ini` ERP baselines (no passive kW double-counting); differentiate `PESA` vs. `AESA`/`LPI` Burn-Through flank/ESM costs and Tube vs. GaN Surge thermal limits (`[Gameplay Estimate]` in docs only); soft-clamp extreme Workshop ship jammer ERP outliers (`eu_AN/SLQ-32(V7)`, `RJZ-XXX_OECM`). |
| **15** | **Single-Pod `MultiBeamAESA` & Salvo Saturation (Phase 5 — `1A/2A/3A`)** | Single `MultiBeamAESA` pods/arrays form up to `3` beams in `Auto Split` (`~1/M^{1.4}` `[Gameplay Estimate]` blend; `1` beam in `Full Corridor`), prioritizing SAM/FCR bearings when `N > 3`. Defensive DECM saturates past `1–2` Cold War / `4–6` modern DRFM missiles (`[Gameplay Estimate]`). UI & map show `Active Beams: X/3 (SATURATED)` and `DECM Channels: X/Cap`. |
| **16** | **EW AI, Shot Caller & Racetrack (Phase 6 — `1A/2A/3A`, Option A)** | Configurable last-waypoint Racetrack Orbit (`Tight 12×4` / `Standard 20×5` / `Wide 35×8 nm`, `[Gameplay Estimate]`) with **`Trail`** (same-dir/same-alt) vs. **`Counter-Rotate`** (opposite-dir, `±1,500–2,000 ft` staggered alt) patterns, modeled on `AirborneEarlyWarningOrbit`/`Line`: auto-broadside for Player/AI EW flights (symmetrically replacing Enemy AI `JammerHold`, leaving vanilla AI AEW/CAP intact, plus gentler `~-3..-6 dB` dual-pod `MultiBeamAESA` bank masking), plus optional 1-click `Racetrack Orbit` for any player air group (`100%` RAT, exits on new waypoint). Cooperative **Shot Caller** (Air Flights & Ship Groups) deconflicts threats/bands (`1A/2A/3A`, symmetrical Player/AI), mitigates ship backlobe EMI via band/picket separation, and obeys strict Player Priority (`MANUAL` lock + `Return to Shot Caller` button). |

---

## 3. Non-Negotiable Technical Guardrails

- **Zero `.ini` Overrides**: All radar/jammer/missile classifications live in `data/ew_tables/` and apply at runtime.
- **Zero-GC Main-Thread Loops**: No LINQ, no closures, no heap allocations, and no extra `Physics.Raycast` calls inside radar/ECM hot paths; clean up `UniqueID` caches on unit destroy.
- **Cross-Mod Isolation**: Never touch `_sensorData._minRCS` / `_maxRCS` (`SP_DynamicRCS` / `BandRcsPatch`) or `IRSeeker` / `SensorInfrared` (`SP_DynamicIR`). Reserve F10 Row 8 Col 1 (`x=113, y=295, w=92, h=20`) / Window ID `8944`.

---

## 4. Known Workshop Compatibility Notes (Public Release Announcement)
When publishing `SP_DynamicEW` to Steam Workshop, explicitly warn players about the following Workshop mods (by the same author) that bundle a stale full copy of `systems/sensors.ini` overwriting vanilla `JamToSignalBurnThroughRatio=30.0` down to **`3.0`**:
- **`KC-135 Stratotanker`** (`3722749887`)
- **`Tu-95MS`** (`3715323261`)
- **`RAN and RCN Sea Kings MOD`** (`3464481818`)

**Why it matters:** Changing `JamToSignalBurnThroughRatio` globally from `30.0` to `3.0` makes **all** hostile and friendly jamming **10× stronger** game-wide, cutting radar burn-through ranges by ~44% and exaggerating friendly co-band EMI (unless those mods remove the global `systems/sensors.ini` override).

---

## 5. Optional Post-1.0 Track (After Phase 7)
All post-launch expansion ideas and discovery items (**Option 1** — keeping Phases 6 & 7 lean for `v1.0.0`) are tracked in [POST_LAUNCH_IMPROVEMENTS_BUCKET.md](file:///G:/Project/DynamicEW/Task/POST_LAUNCH_IMPROVEMENTS_BUCKET.md):
- **DRFM Search/Track Deception (Hybrid Option C + Anti-Magazine-Drain Guardrails)**: Track-pulling / position spoofing first (zero engine risk), followed by opt-in shootable DRFM ghost clones with `1–2` missile probe caps, "Fool Me Once" discard, and modern AESA hold-fire discipline.
- **Advanced AI EW Micro-Tactics & Counter-ARM Blinking (Discovery Only)**: Requires human-like reaction delays and matching player auto-toggles before coding.
- **ESM / ELINT Overhaul**, **GNSS / GPS Jamming**, **Towed & Stand-In RF Decoys (`ALE-50` / `MALD-J`)**, **Chaff Corridors**, **Anti-Jamming Airborne Comms Relay**, **Submarine EW & Periscope-Depth ESM Masts**, **Partial Topside EW & Sensor Battle Damage**, and **Weather / Sea-Clutter EW** *(Note: EO/IR DIRCM belongs in `SP_DynamicIR`)*.
