# Phase 2 — Realistic Terminal Missile Defense & Chaff Teamwork

> **Status**: `[x] Complete (v0.2.0 — Verified In-Game)`  
> **Prerequisites**: Phase 1 complete and verified in-game.  
> **Milestone Goal**: Replace vanilla's 3.0 nmi instant ocean-dive coin flip with continuous missile burn-through, realistic wide-miss soft-kill steering, jammer + chaff/decoy teamwork, RTS-friendly sloppy HOJ, and strict EMCON / auto-shutoff defensive ECM.  
> **Reference**: [EW_DISCOVERY_AND_ANALYSIS.md](file:///G:/Project/DynamicEW/EW_DISCOVERY_AND_ANALYSIS.md)

---

## 1. Missile Seeker ECCM Table & Missing-Bonus Fix
- [x] Classify all `496` unique strict-RF / `RadioCommand` / ARM missiles (deduplicated from `591` strict-RF rows in [all_missile_ew.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_missile_ew.csv), strictly excluding IR/TV/Laser including `knm_nsm_1a`) in [missile_eccm_profiles.csv](file:///G:/Project/DynamicEW/data/ew_tables/missile_eccm_profiles.csv) by seeker ECCM generation (`ConicalScan`: `49`, `EarlyMonopulse`: `101`, `ModernMonopulse`: `262`, `AESA_Imaging`: `84`).
- [x] Fix the `64` unique strict-RF/command-guided/ARM missiles (`32` non-ARM RF/Command + `32` ARM; excluding IR/TV/Laser/dummy from the raw `63`-row audit) that omit `AntiJammerBonus`, AND clamp extreme Workshop INI outliers (`pla_yj-12b` `1.30->0.65`, `usaf_agm-158c_f-2a` `0.20->0.58`, `jp_12ssm` `0.01->0.32`, `fr_mica-ng-em` `0.15->0.58`, `fr__sm40` `0.05->0.58`, `pla_yj-83` `0.08->0.32`, `su_kh-35` `0.95->0.65`/`0.01->0.32`, `usaf_aim-120c-8` `0.20->0.58`, `ko_Hycore` `0.15->0.58`) into per-tier `[MinAntiJammerBonus, MaxAntiJammerBonus]` bounds at runtime without `.ini` edits (`MissileBonusNormalizationPatch.cs`).

## 2. Continuous Burn-Through & Soft-Kill Vector Overhaul (Option B + Hybrid EG Bridge)
- [x] Replace the `3.0 nmi` (`82.67849f`) single-roll instant sea-dive in `ECM.jamWeapon` / `Missile.CalculateDeviation` (`TerminalEwMath.cs`, `EwTerminalState.cs`, `TerminalMissileJammingPatch.cs`) with:
  - [x] **Continuous Noise SSJ**: Shrinks active RF seeker lock range continuously until real burn-through (`4,050 m` ConicalScan → `13,230 m` AESA_Imaging on 6 km baseline) or HOJ fallback.
  - [x] **Real Flight-Time Deceptive Soft-Kill (RGPO / VGPO / Cross-Eye / DRFM)**: Tightened `4.8 nmi` surface / `4.0 nmi` air envelope calibrated for real flight time (`AN/SLQ-32` solo: `Styx 74.0%`, `Exocet 43.1%`, `Harpoon 20.3%`, `SS-N-22 7.8%`, `LRASM 11.3%`, `YJ-21 1.7%`; `SLQ-32(V)7` DRFM solo: `Harpoon 46.2%`, `YJ-12 20.0%`, `LRASM 30.9%`, `YJ-21 5.1%`) with zero-GC horizontal lateral steering (`y >= 0.14f`, `PassedTargetDir * 80f`) across **both Vanilla and *ExtendedGuidance* RF missiles** (`Missile.CalcEstimatedTargetPosition` + `SeekerBase.getEstimatedTargetPosition` postfixes).
- [x] Scale outcomes by jammer generation vs. missile seeker ECCM generation (100% symmetrical for player and AI; Option A Hybrid `EgEwBridge` verified against `ExtendedGuidance` `0.10.35`).

## 3. Jammer + Chaff / Decoy Seduction Synergy
- [x] Hook RF `SeekerBase.CheckCountermeasureLock` (`ChaffSynergyPatch.cs`) for Vanilla AND `ExtendedGuidance.Runtime.Capture(State, double)` + `ChaffModel.Strength`/`Spread` (`EgEwBridge.cs`) for *ExtendedGuidance* so active co-band deceptive jamming synergistically boosts nearby chaff, Nulka, and towed decoys (Vanilla `Harpoon D`: `2.9%` → `43.5%` jam+chaff → `48.4%` jam+Nulka; EG actively jammed: `chaffRcs=3.34x`, `nulkaRcs=4.16x`, `spread=0.74x`, `antiCM=0.48x`, unjammed baseline untouched at `1.00x`).
- [x] **Strict `SP_DynamicIR` Isolation**: Verified all Phase 2 hooks and tables filter strictly to RF seekers (`ActiveRadarSeeker`, `SemiActiveRadarSeeker`, pure `RadioCommand`; EG `CaptureIR` untouched) with zero IR entries and zero mutation of `IRSeeker` / `SensorInfrared`.

## 4. RTS-Friendly Home-on-Jam & Strict EMCON Lifecycle
- [x] **Sloppy HOJ Fallback (Option B)**: Implemented sinusoidal AOA bearing wander (`4.7°–9.8°` airborne, `4.5°` surface Modern), velocity degradation, and airborne HOJ hit retention (`18%–45%`) across both Vanilla (`HojAndDefensiveEmconPatch.cs`) and *ExtendedGuidance* (`PassiveKind.Jammer == 1` in `EgEwBridge.cs`, excluding ARMs & IR) so players never need to micromanage turning jammers off during large air engagements.
- [x] **Strict EMCON & Auto-Shutoff**:
  - [x] When a unit is in **EMCON**, keep all defensive and self-screening jammers **strictly OFF** (no auto-breaking EMCON for player or AI).
  - [x] Outside EMCON, allow defensive jammers to auto-trigger when an RF missile targets the unit and **automatically return to OFF** `6.0s` (`DefensiveEcmShutoffDelaySeconds`) after no RF missiles are targeting it (with live F10 `Auto-DECM` countdown telemetry).

## 5. Offline Verification, Staging & Test Missions
- [x] Extended `EwCalibrationTest` (`Checks 1–12`, `94` assertions, `0` failures) verifying missile seeker ECCM curves, missing-`AntiJammerBonus` & Workshop outlier clamping, real flight-time soft-kill curves (`AN/SLQ-32` & `SLQ-32(V)7`), Vanilla + EG Hybrid chaff synergy scales, sloppy HOJ / auto-shutoff, and zero-GC compliance (`0 bytes` over 10,000 hot-loop iterations).
- [x] Built `DynamicEwMod.csproj` (`Release`, `v0.2.0`, `282,624 B`, `0` warnings / `0` errors), staged to `dist\DynamicEwMod\` and `StreamingAssets\DynamicEwMod\`, and authored & deployed 100%-Vanilla `DynamicEW-P2-TC01-Terminal-RGPO-And-Chaff.ini` and `DynamicEW-P2-TC02-SloppyHOJ-And-IR-Isolation.ini` (`StreamingAssets\user\missions\` + [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).

## 6. In-Game Test Checklist (Phase 2 Milestone Gate)
- [x] **3-Way Soft-Kill Test**: Fire Cold War missiles (e.g., Styx, Exocet) and modern missiles (e.g., Harpoon, LRASM, BrahMos) at a defending warship under **(a) jamming only**, **(b) chaff only**, and **(c) jamming + chaff together**.
- [x] **No 3 nmi Sea-Dive**: Confirm fooled anti-ship missiles veer wide past the ship or chase chaff/Nulka clouds rather than diving vertically into the water at 3.0 nmi.
- [x] **63-Missile Fix**: Test previously unjammable Workshop missiles (e.g., `40N6`, `48N6E3`, `SIAW`) and confirm they now respect era-appropriate ECCM.
- [x] **EMCON, DECM UI & Auto-Shutoff**: INI-defined DECM shown on `Electronic Warfare` tab; EMCON keeps both radars and jammers strictly OFF (no AI alert auto-break); outside EMCON, defensive ECM auto-triggers on inbound RF missiles and shuts back off after the threat clears.
- [x] **IR Isolation**: Fire IR-guided missiles with `SP_DynamicIR` active and confirm zero RF jamming interference or `"Jammed"` launch-range limits.
