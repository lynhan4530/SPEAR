# Sea-Skimmer Wave-Crest Hazard & Land-Attack Nav — Comprehensive Test Table

[Seeker Docs](README.md) | [Design Spec](SEA_SKIMMER_HAZARDS_AND_LAND_ATTACK_NAV.md) | [Issue #32](https://github.com/lynhan4530/SPEAR/issues/32)

> **Automated QA status:** Held per user request. All unit/catalog/regression assertions run offline via `tests/SPEAR.Seeker.Tests/WaveHazardAndLandNavTests.cs` (`0 B GC`, 990-munition sweep).

---

## Table A — Core Sea-Skimmer Wave-Crest Hazard Cases

| ID | Scenario / Edge Case | Inputs / Conditions | Expected Result | Verified |
|---|---|---|---|---|
| `WH-01` | Calm & slight seas | `SS0–SS3`, `7 ft` (`2.13 m`) `MM38` Exocet, `620 kt` | Strictly `HazardRatePerSec == 0` | Offline |
| `WH-02` | Heavy sea legacy terminal | `SS5` (`Hs = 3.25 m`), `7 ft` `MM38`, `620 kt`, `23 s` | Realistic strike risk (`8% < P23 < 85%`), `IsAtRisk = true` | Offline |
| `WH-03` | Very rough sea monotonicity | `SS6` (`Hs = 5.0 m`) vs `SS5`, `7 ft` `MM38` | `P23(SS6) > P23(SS5)` | Offline |
| `WH-04` | Cruise altitude safety | `33 ft` & `50 ft` cruise in `SS6` | Strictly `HazardRatePerSec == 0` | Offline |
| `WH-05` | `15 ft` Harpoon 1C scaling | `15 ft` (`4.57 m`), `540 kt` in `SS5` vs `SS7` | `SS5 < 0.005/s`; `SS7 > 10× SS5` | Offline |
| `WH-06` | Supersonic pitch-lag scaling | `7 ft`, `1555 kt` (`P-270M`) vs `600 kt` in `SS6` | Supersonic hazard `> 3×` subsonic | Offline |
| `WH-07` | Legacy analog no adaptive lift | `fr_mm-38` / `fr_mm-40_block1/2` in `SS6` | `ComputeAdaptiveMinAltMeters == 0` | Offline |
| `WH-08` | Modern digital adaptive floor | `fr_mm-40_block3`, `NSM`, `LRASM` in `SS3` vs `SS6` | `0 m` in `SS3`; `>= 0.85*Hs + 1.5 m` (`>= 5.75 m`) in `SS6` | Offline |
| `WH-09` | Modern digital lower residual risk | `ModernDigital` vs `LegacyAnalog` at same `7 ft`, `SS6` | Modern `< 0.35×` legacy hazard | Offline |
| `WH-10` | Safety guards (all 6) | Over-land, `flightTime < 4 s`, `_poppingUp`, `|pitch| > 15°`, `dist < 220 m`, `alt <= 0` | Strictly `HazardRatePerSec == 0` | Offline |
| `WH-11` | ASW torpedo-delivery exclusion | `wp_ss-n-14a` (`URPK-4`, `isAswSubmunition=true`) | `RadaltGuidanceTier.None` | Offline |
| `WH-12` | Era fallback boundary | Unmatched modern ASM `1997` vs `2005` | `1997` = `LegacyAnalog`; `2005` = `ModernDigital` | Offline |
| `WH-13` | Cox time-step invariance | `dt = 0.02 s × 1000` vs `dt = 0.2 s × 100` (`uid=4242`) | Identical `SurvivalBudget`, `HazardAccum` (`< 1e-4`), and strike result | Offline |
| `WH-14` | Adaptive floor clear on sea drop | Lower `SeaState` from `6` → `< 4` via F10 | `AdaptiveFloorApplied` & `PrevRadaltLift` reset (`[RADALT LIFT]` cleared) | Code Audit |

---

## Table B — Core Land-Attack Navigation Cases

| ID | Scenario / Edge Case | Inputs / Conditions | Expected Result | Verified |
|---|---|---|---|---|
| `LN-01` | Friis L1 GNSS jammer (Early) | `Buket_OECM` (`15 kW`, `5 dB`, 7 bands = `6.78 kW/band`) @ `35 nm` | `EarlyMilitaryOrCommercial` jammed (`J/S ≈ 63.7 > 58 dB`) | Offline |
| `LN-02` | Friis L1 GNSS jammer (M-Code) | Same `Buket_OECM` @ `35 nm` vs `10 nm` | Resists @ `35 nm` (`< 72 dB`); jammed @ `10 nm` (`≈ 74.6 > 72 dB`) | Offline |
| `LN-03` | No-GPS Block II immunity | `usn_rgm-109c` (`GnssAntiJamTier.None`) @ any jammer | Never jammed (`margin = -99 dB`) | Offline |
| `LN-04` | Off-axis sidelobe attenuation | `Buket_OECM` `80°` off-axis (`-25 dB` sidelobe) @ `10 nm` | Does NOT jam `EarlyMilitaryOrCommercial` | Offline |
| `LN-05` | EW focus-band attenuation | `FireControl` / `MidBand` focus (`0.03×` = `-15 dB`) @ `35 nm` | Does NOT jam `EarlyMilitaryOrCommercial` | Offline |
| `LN-06` | Jammer LOS occlusion | `HasLineOfSight = false` @ `8 nm` | Strictly zero jamming | Offline |
| `LN-07` | Geo-targeted jammer aiming | `ecm._geoPositionTargeted = true` (no `_associatedTarget`) | Aims beam toward `ecm._associatedTargetPosition` | Code Audit |
| `LN-08` | TERCOM over water / flat | `isOverLand = false`; `relief = 6 m` (`< 12 m`) | `0` quality; `TercomOverWater` / `TercomDeniedFlat` | Offline |
| `LN-09` | TERCOM two-bucket midpoint | Climb `10→110 m` (bucket 1), fly flat `60 m` (bucket 2, `1 km`) | Relief stays `>= 90 m` (`TercomFixActive`, never collapses) | Offline |
| `LN-10` | TERCOM desert exit | Continue flat `60 m` for `> 5 km` (both buckets rotated) | Drops cleanly to `TercomDeniedFlat` (`relief < 12 m`) | Offline |
| `LN-11` | Low coastal elevation | `terrainHeight = 0.2 m` vs `-10000 m` | `0.2 m` = land; `-10000 m` / `0 m` = water | Offline |
| `LN-12` | DSMAC day / night strobe | Clear day `100 m`; night `100 m` AGL vs `320 m` AGL | Day `> 0.9`; night `< 250 m` locks (`>= 0.7`); `>= 250 m` degrades | Offline |
| `LN-13` | DSMAC MSL cloud plateau | `80 m` AGL on `1200 m` plateau (`1280 m` MSL) vs sea level, `1067 m` cloud base | Plateau degraded (`< 0.45`, `wx`); sea level clear (`> 0.9`) | Offline |
| `LN-14` | Tri-mode fallback chain | `usn_rgm-109e`: jammed+flat+fog → hills → clear terminal | Drifts `> 100 m` → TERCOM pulls `< 60 m` → DSMAC pulls `< 20 m` | Offline |
| `LN-15` | Terminal IIR / TV yield | `eu_scalp-eg` / `kd-63` once `_seeker._lockedOnTarget != null` | `TerminalIirYielded`, `AppliedOffsetMeters = 0` | Offline |
| `LN-16` | Ground-impact offset clamp | `LandAttackNavAimpointOffsetPatch` on `AppliedOffsetMeters > 0.5 m` | `pos.y = max(0, groundY - 0.03f)` (clean ground impact) | Code Audit |
| `LN-17` | DSMAC rain equilibrium | `usn_rgm-109e`, rain (`q = 0.60`), `500` terminal steps | Converges to `~DsmacCep / 0.60` (`~10 m`), never collapses to `6 m` | Offline |
| `LN-18` | Strict L-band jammer filter | Non-L-band DECM pod on C2-capable aircraft | Ignored — strictly requires `Globals.Frequency.L_Band` | Code Audit |

---

## Table C — Vanilla + Workshop Missile Coverage Matrix (990 Munitions Audited)

| Category | Verified Vanilla & Workshop IDs | Expected Classification |
|---|---|---|
| **TLAM-C Block II** | `usn_rgm-109c`, `usn_ugm-109c` | `INS/TERCOM/DSMAC` (`GnssTier.None`) |
| **TLAM-C Block III** | `usn_rgm_109c3`, `usn_ugm_109c3` | `INS/GNSS/TERCOM/DSMAC` (`EarlyMilitaryOrCommercial`) |
| **TLAM Block IV/V** | `usn_rgm-109e`, `usn_rgm-109e5*`, `usn_ugm-109e*`, `usn_rgm-109m` | `INS/GNSS/TERCOM/DSMAC` (`ModernCrpaMCode`) + `ModernDigital` radalt |
| **CALCM** | `usaf_agm-86c` | `INS/GNSS` (`EarlyMilitaryOrCommercial`) — no TERCOM |
| **Soviet/Ru/CN LACMs** | `wp_kh-55` (no GNSS, TERCOM only), `KH-101`, `KH-555S`, `wp_ss_n_30a` (Kalibr), `plan_cj_10a`, `plan_cj10k`, `rok_ssm-750k`, `plan_yj-18c`, `fork_plan_yj-18_sub` | Verified exact suite per generation |
| **European / US IIR & TV** | `eu_scalp-eg`, `fr_scalp-eg`, `eu_kepd_350`, `fr__mdcn`, `b-2_jassm`, `usn_agm-154c`, `usn_agm_84k`, `plaaf_kd-63`, `plaaf_kd-88`, `idaf_popeye_tv` | Yields to active IR/IIR or TV seeker lock (`TerminalIir`) |
| **GNSS Bombs / Drones** | `dts_gbu-31/32/38` (Early), `usn_gbu-75_jdam_lr` (Modern), `dts_gbu-39` (Modern), `dts_gbu-53` / `fr_sbu-54` (Modern+IIR), `Shahed_136_black` (high IMU `2.2 m/s`) | Verified exact suite |
| **Harpoon Block II** | `agm-84l`, `usn_rgm-84l`, `roc_f16v_agm84l` | `INS/GNSS` (land-attack only) + `ModernDigital` radalt |
| **Legacy Sea-Skimmers** | `fr_mm-38`, `fr_am-39`, `fr_sm-39`, `fr_mm-40_block1/2`, `usn_rgm-84a/c/d`, `rn_sea_skua`, `knm_penguin_mk2`, `wp_ss-n-22b`, `it_seakiller_2` | `LegacyAnalog` (no adaptive floor) |
| **Modern Sea-Skimmers** | `fr_mm-40_block3/3c`, `fr_sm40_mw`, `fr_am-39_blk2_mod2`, `knm_nsm_1a`, `usn_rgm_184a`, `usn_jsm`, `usn_agm-158c`, `usn_agm_158c`, `b-2_lrasm`, `b-2_jassm`, `swe_rbs15_mk3/4`, `plan_yj-83/83a`, `jp_asm-2/3`, `jp_12ssm`, `it_marte_mk2`, `rfn_3m24ud`, `rfn_3m55`, `su_as-20_LQS`, `wp_as_20`, `wp_ss_n_25`, `wp_ss-n-26a_mw`, `wp_ss-n-27a_mw`, `roc_hf-3`, `knm_3sm_tyrfing`, `ko_Antiship_2_ship` | `ModernDigital` (adaptive floor in `SS4+`) |
| **Strict Exclusions (0 FP)** | All `AAW` SAMs (`usn_rim-66e`, `usn_rim_156a`, `plan_hq15/16`, `wp_sa_20/21`, `wp_48n6e3`, `rfn_9m311/317`), all `ARM` (`b-2_jsow_sead`, `usn_agm-88a`), all `RadioCommand`, all `Projectile` (`leo_cal_127mm_vulcano`), all ATGMs (`fr_as11/12`, `usa_bgm-71*`, `gre_as11/12`, `pla_hj-73e`, `wp_9m113/114/117/119`), all TASM (`usn_rgm-109b`, `b-2_agm-109b`), all ASW (`wp_ss-n-14a`) | Strictly `None` (0 false positives across all 990 rows) |

---

## Table D — Regression, Lifecycle, UI, External Overrides & Zero-GC Edge Cases

| ID | Case | Verification |
|---|---|---|
| `RG-01` | `NaN` / `Infinity` inputs to `EvaluateWaveStrikeHazard`, `EvaluateGnssJammingMarginDb`, `StepNavigation` | Offline — all finite, zero hazard/jam |
| `RG-02` | Huge hitch `dtSec = 500 s` or `NaN` in `StepHazardAccum` | Offline — clamped to `[0, 1.0] s` |
| `RG-03` | External `[LandAttackNav:...]` INI parsing, clamping, and `allowOverrides=false` protection | Offline |
| `RG-04` | `TVHoming` LACM badge coexistence (`fr__mdcn`, `kd-63`, `popeye`) | Code audit — shows both optical & LandNav tags until optical lock |
| `RG-05` | `IRHoming` LACM badge handoff (`SCALP-EG`, `KEPD-350`, `JASSM`) | Code audit — falls through to IR/IIR badges when `TerminalIirYielded` |
| `RG-06` | Non-skimming flight stages (`Launch`, `SurfaceWaterEntry`, `ASROCFlight`, `Debris`, etc.) skipped | Code audit |
| `RG-07` | Scene unload / mission restart / `RemoveWeapon` cleans pooled records & counters | Code audit |
| `RG-08` | `SPEAR.Seeker` steady-state hot loop allocation (`10,000` iterations) | Offline — **0 B allocated** |
| `RG-09` | Domain naming hygiene (no `Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`) | `scripts/test-offline.ps1` — 0 leaks |
| `RG-10` | Regression across all other pillars (`Core`, `Radar`, `IR`, `EW`, `Guns`, `CEC`, Python QA) | `scripts/test-offline.ps1` — 100% pass |
| `RG-11` | `SPEAR.Loader` & `SPEAR.Game` version parity (`0.32.0.0`) | Release build check |
| `RG-12` | Manual QA mission units (`usn_bb_iowa` carries `RGM-109C`, `ara_ddg_hercules` carries `MM38`, `usaf_b-52g` `LandAttack` carries `AGM-86C`, `wp_tu-16p` active `Buket_OECM`) | Verified against vanilla INIs |
| `RG-13` | Throttled `0.25 s` over-water `TerrainUtils.GetHeightAt` cache in 50 Hz sea-skimmer & adaptive radalt loops | Code audit — avoids global terrain lock contention in saturation salvos |
