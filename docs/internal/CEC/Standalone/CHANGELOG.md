# Changelog

All notable changes to **Sea Power CEC (`CecMod`)** are documented in this file.

## [0.9.8] - 2026-12-10

### Added
- **Kirov II Refits (2016 and 2025) (`3853106462`) & Companion Russian Naval SAM/Sensor Support (+32 entities -> 514 ships & SAMs, 268 aircraft, 557 radars, 410 missiles)**:
  - **Ships (`data/cec_tables/03_Ships.csv`, +2 -> 514)**:
    - `wp_rkr_varyag_refit_2016` (*Kirov II-class (2016 refit)*: `Varyag RKR-100`, `Grozny RKR-108`) — **Tier 2** (`RuNaval`, `RuNaval (Fort-TVM / Link)`, `RuFortTvm`), equipped with `Tombstone` (30N6E2 Fort-M) + `wp_sa-n-20c` (48N6DM), Kinzhal, and Kortik.
    - `wp_rkr_varyag_refit_2025` (*Kirov II-class (2025 refit)*: `Varyag RKR-100`, `Grozny RKR-108`) — **Tier 1** (`RuJoint`, `RuNaval C4I / TKS-2`, `RuFortTvm`), equipped with `k2_Poliment_FCR` (5P20K Poliment), `k2_Grave_Stone` (92N6E Grave Stone), `k2_sa-n-21b` (40N6 ARH), and `wp_sa-n-28c` (9M96DM ARH).
  - **Radars & Synthetic Proxy Nodes (`data/cec_tables/05_Radars.csv`, +12 -> 557)**:
    - Custom Kirov II radars: `k2_Poliment_FCR` (Tier 1 MFR), `k2_Grave_Stone` (Tier 1 MFR, `RuFortTvm`), `k2_Mars_Passat` (Tier 2), `k2_MR650` (Tier 2), `k2_Kortik_Director` (Tier 3).
    - Companion donor radars: `eu_Fregat_M2EM` (Tier 2), `Tombstone` (Tier 3, `RuFortTvm`), `3R95_1` (Tier 3), `rfn_5p10` (Tier 3), plus Red Storm Arsenal synthetic proxy nodes `GLONASS`, `Lesorub-44`, and `Bell_Push` (marked `Synthetic Net Node` and registered in `SYNTHETIC_KNOWN`).
  - **Missiles (`data/cec_tables/06_Missiles.csv`, +18 -> 410)**:
    - Custom Kirov II munitions: `k2_sa-n-21b` (Tier 1 ARH 40N6), `k2_rfn_3m54` (Tier 1 ARH Kalibr, 8 waypoints), `k2_rfn_3m14` (Tier 1 Command Kalibr, 8 waypoints).
    - Companion Georgia Campaign / Euromod / Red Storm Arsenal munitions carried by default or via Stores Editor: `wp_sa-n-20b`, `wp_sa-n-20c`, `wp_sa-21a`, `wp_sa_n_20`, `wp_sa_n_20b` (Tier 2 `TVM`, `RuFortTvm`), `wp_sa-n-28b`, `wp_sa-n-28c`, `wp_sa_n_28a`, `wp_sa_n_28n` (Tier 1 `ARH`), `wp_sa-n-28d` (Tier 3 short-range `IR`), `wp_sa-n-11`, `wp_sa_n_11`, `wp_sa_n_9a` (Tier 3 `Command`), and `wp_ss-n-26a` / `wp_ss-n-26b` (Tier 2 `ARH` Oniks/Oniks-M).
  - **EMCON / Helper-Sensor Guard (`CecCapability.cs`)**: Added `"GLONASS"` to `IsNonAirSearchHelperSensor()` alongside `GPS_Receiver` / `GPS_Link` so high-altitude `GLONASS` synthetic helper nodes (e.g., `y=3500` in Red Storm Arsenal vessels) can never fake organic air-radar sight or act as remote guiders during EMCON.
  - Bumped `CecPlugin.PluginVersion` to `"0.9.8"` and regenerated `CecMod/CecDataTables.g.cs` and `docs/index.html`.

## [0.9.7] - 2026-12-10

### Added
- **External Modder CEC Profile Support (`CecConfig.cs`, `CecExternalProfileLoader.cs`)**:
  - Added automatic scanning of enabled *Sea Power* Mod Manager directories (`FileManager.Instance.Directories`, verified highest-priority-first order: index `0` = `user`/`Mod1`..`ModN`, skipping `LayerKind.Base`) for `<ModRoot>/cec_profiles.ini` and `<ModRoot>/cec/*.ini` (alphabetical order within a mod; higher-priority mods override lower-priority mods).
  - Supports `[Platform:<id>]`, `[Radar:<id>]`, and `[Missile:<id>]` INI sections with optional `CopyFrom=<id>` inheritance (from built-in `CecDataTables` entries or external profiles across files/mods, with self-cycle, multi-node cycle, max-depth-16, and missing-target guards).
  - Added real-world **doctrinal sanity clamping** on external profiles with clear warnings: blocks AWACS CW/SARH illumination (`IsAwacs` clamps `IsPureCwIlluminator=false` and `SarhIllumFamily=None`), prevents synthetic datalinks from acting as AWACS/CW illuminators, prevents pure CW dishes from claiming `IsMfr=true`, enforces Tier 0/2/3 missile Launch-on-Remote & Tier 0/3 handoff restrictions, clamps SARH/TVM blind LOR and non-SARH `RequiredSarhFamily`, and prevents Tier 0/3 platforms from claiming `IsGateway=true`.
  - Added resilient INI parsing with UTF-8 BOM stripping, `;`/`#`/`//` full-line & inline comments, quoted strings, `" (P2027)"` key normalization, case-insensitive keys/enums/booleans, and common key/enum shorthand aliases without aborting on typos or malformed lines.
  - Added BepInEx configuration (`BepInEx/config/com.cecmod.seapower.cfg`, `[ExternalProfiles]`): `EnableExternalProfiles = true` (default) and `AllowExternalOverrides = false` (default — protects built-in verified `CecDataTables` entries unless explicitly enabled by the user).
  - Added O(1) lock-free volatile snapshot lookups in `CecCapability` (`TryGetPlatformProfile`, `TryGetRadarProfile`, `TryGetMissileProfile`) with `EnsureLoaded()` lazy startup deferral for early BepInEx `Awake()` timing plus `FileManagerRefreshPatch` auto-refresh on `FileManager.RefreshSearchDirectories()`.
- **Enhanced `CecDebugOverlay` (`Alt+F10` / `Ctrl+F10`)**:
  - Added External Profiles status banner (loaded `P/R/M` counts, file/mod count, `Built-ins: Protected/Allowed`) and collapsible **External Load Warnings** list.
  - Added color-coded **Profile Source** tags (`Built-in` / `External: <Mod>` / `Default Tier 3`) for the selected Shooter, Shooter Radars, Cooperative Consort, evaluated Ammo, and `"Log Snapshot to F10 Event Log"` entries.
  - Added **"Reload External Profiles"** hot-reload button (reloads `com.cecmod.seapower.cfg` and rescans enabled Mod Manager folders live without restarting *Sea Power*).
- **Modder Documentation & Offline Unit Test Suite**:
  - Added `docs/MODDER_GUIDE.md` and `docs/cec_profiles.example.ini`.
  - Added `CecMod.Tests/` (`.NET 8` standalone unit test suite covering parsing, directory priority, built-in protection, `CopyFrom=` inheritance/cycles/missing targets, doctrinal clamping, BOM/comments/aliases, P2027 normalization, config disable toggle, and O(1) fast-path throughput).
  - Bumped `CecPlugin.PluginVersion` to `"0.9.7"`.

## [0.9.6] - 2026-12-10

### Fixed
- **Fixed Land SAMs (e.g., MIM-23 Hawk) Failing to Pair with External FCR (`"No fire-control channel"` / ARMs Not Targeting FCR) & External Battery FCR Edge Cases**:
  - `LaunchTimeCecPatch.CheckExternalRadarGuidance_Prefix` previously returned `false` for all non-`Vessel`/non-`Aircraft` units, completely blocking vanilla `WeaponSystem.CheckExternalRadarGuidance()` / `SearchForExternalGuidance()`. Land SAM launchers without local `AssociatedSensors` (such as `usa_mim-23_launcher` / `roc_sam_mim23_launcher` relying on `ExternalGuidingSystems=AN/MPQ-46`) never bound their battery FCR, causing `"No fire-control channel"` errors and keeping `AN/MPQ-46` out of `_isGuiding` (so enemy ARMs also could not target it).
  - Updated `LaunchTimeCecPatch.CheckExternalRadarGuidance_Prefix` to return `true` for land units (allowing vanilla `SearchForExternalGuidance()` to pair battery FCRs) while keeping the vanilla skip (`return false`) for `Vessel` and `Aircraft`, and added `CheckExternalRadarGuidance_Postfix` to run `CecCapability.EnsureConsortRadarsFresh` for Tier 1 land SAMs.
  - Replaced `ws._lastSearchForSensorTime` writes in `CecCapability.EnsureConsortRadarsFresh` with an independent `ConditionalWeakTable<WeaponSystem, ConsortRefreshState>` (`_consortRefreshStates`) so CEC consort refreshes never collide with vanilla's 30s `_lastSearchForSensorTime` cooldown on Tier 1 land SAMs.
  - Added `CecCapability.IsNativeExternalBatteryFcr` to recognize native vanilla land-battery external FCRs and fixed four related edge cases:
    - **`ExtendedGuidance` interop**: `RemoteEngagementPatch.CanGuideAmmo_Postfix` and `CecCapability.CanRadarIlluminateSarh` now treat a land launcher's own native battery FCR as local rather than rejecting it as an unmapped/incompatible remote cooperator during `ExtendedGuidance.Runtime.Illuminator` (preventing Tier 2/3 external-FCR SAMs like Hawk, SA-2/3/6, and PAC-1/2 from losing illumination when `ExtendedGuidance` is loaded).
    - **Tier 1 land SAM battery discovery & name preservation**: `CecCapability.EnsureNativeLandBatteryRadarsBound` ensures native battery FCRs bind before CEC consort radars are injected (preventing vanilla `CheckExternalRadarGuidance` from skipping `SearchForExternalGuidance`), `RemoveInjectedExternalNameIfUnused` ensures native `ExternalGuidingSystems` names are never stripped during consort pruning, `HasActiveRemoteAssociatedRadar` ignores native battery FCRs, and `RemoteEngagementPatch.IsAimedAtObject_Postfix` skips native battery FCRs so vanilla dish slewing is preserved.
    - **In-flight guidance range**: `HandoffPatch` skips `_launchPlatform` aliasing for native battery FCRs while the launcher is alive, avoiding `MaxLaunchRange` clamping during `CheckRadioConnection()` so guidance continues out to full FCR range/horizon.
    - **HUD telemetry**: `CecCapability.FormatMissileDatalinkUiString` treats native battery FCRs as local so Tier 3 external-FCR SAMs display `[Local FCR | Tier 3]` instead of `[Datalink | Tier 3]`.
- **Fixed `usn_cvn_ford` Tiering & Generator SARH/Synthetic Rules**:
  - Upgraded `usn_cvn_ford` from `Tier 3` (`Link 11`) to `Tier 1` (`USG-2 CEC / Link 16`, `UsNatoXBandCw`) and added `UsNatoXBandCw` to `usn_cvn_ford_jsf` / `usn_cvn_ford_legacy` in `data/cec_tables/03_Ships.csv`.
  - Updated `tools/generate_cec_tables.py`: added `eu_ELM-2248_guidance` to `SYNTHETIC_KNOWN`, added `STIR-I`, `STIR-K`, `eu_RTN-30X`, `RTN-30X` to `PURE_CW_KNOWN`, and expanded `resolve_missile_sarh_family` fallbacks for `mim-23`/`skyflash`/`slyflash`/`seadart` (`UsNatoXBandCw`) and `sa-n-20` (`RuFortTvm`).
  - Bumped `CecPlugin.PluginVersion` to `"0.9.6"`.

### Added
- **Steam Workshop Scan & Dataset Expansion (+315 entities total: 512 ships & SAMs, 268 aircraft, 545 radars, 392 missiles)**:
  - **High-Priority Ground SAM / SPAA / Workshop Update (+83 entities)** across `data/cec_tables/03_Ships.csv` (+33 -> 512), `05_Radars.csv` (+26 -> 545), and `06_Missiles.csv` (+24 -> 392):
    - **Land SAM TELs & SPAA (`03_Ships.csv`)**: Added S-300PMU2 vehicles (`wp_kraz_tel`, `wp_tombstone`, `wp_96l6e`, `wp_big_bird`), SPAA / NASAMS HMMWV (`usa_slm_tel_hmmwv`, `usa_slm_tads_hmmwv`, `wp_9k331`, `wp_9k332`, `wp_spaa_sa-19`/`a`, `ru_spaa_mt-lb_sosna`, `swe_spaa_ito_90m`, `usa_spaa_adats`, `brd_spaa_flarakpz_1`, `pla_spaa_pgz-09`), Patriot PAC-1/PAC-2 1990 (`usa_pac-1_launcher`, `usa_pac-2_1990_launcher`, `usa_sam_site_pac-1_small`), Chinese Ground Pack (`pla_hq-64_tel`/`_search_radar`/`_small`, `pla_sam_site_hq-11_small`, `pla_hq-7b_*`, `pla_9k331`, `pla_ld-2000`/`3000`, `pla_df-21d_tel`, `pla_df-26b_tel`, `pla_cj-10_tel`, `pla_cj-100_tel`), and French `fr_ffg_floréal`.
    - **Radars (`05_Radars.csv`)**: Added `spaam-4` & `spamraam` (F-2A), `eu_SPS-67(V3)`, `spa_ARIES_PAR`, `spa_ARIES_NAV`, French Navy `R-ESM`, `PASEO-XLR`, `DRBV-15`, `DRBV-26`, `SCANTER-6000`, plus SPAA / PLA ground radars (`Scrum_Half*`, `1RL144*`, `PGZ-09_*`, `TR47C`, `HQ-17_Search`, `HQ-7_Search`, `ADATS_Radar`, `Crotale_TT`, `Thomson-CSF_Domino_30`).
    - **Missiles (`06_Missiles.csv`)**: Added `fr__sm40` & `fr__mdcn` (matching `3567256221` double-underscore IDs), F-2A `aces_aim-7m_hvaa`, `aces_agm-88a_lagm`, `jp_asm-2`, `jp_asm-2_lasm`, PLAAF `plaaf_ld-8a_s`, Chinese Ground Pack (`pla_hq-64`, `pla_hq-7b`, `pla_hq-17`, `pla_9m331`, `pla_df-21d`, `pla_df-26b_ship`/`_ground`, `pla_cj-10`, `pla_cj-100`), and SPAA (`wp_9m331`, `wp_9m338`, `ru_9m340e`, `fr_vt-1`, `brd_roland-3`, `usa_mim-146`, `wp_spaa_sa-n-11`/`a`).
  - **Initial Workshop Mod Pack Expansion (+232 entities)** across `03_Ships.csv` (+23 -> 479), `04_Aircraft.csv` (+43 -> 268), `05_Radars.csv` (+81 -> 519), and `06_Missiles.csv` (+85 -> 368):
    - **Ships & Coastal/SAM Sites (+23)**: `usn_cvn_ford_easr` (EASR `eu_SPY-6(V3)` Tier 1), `ran_ffg_mogami_improved` (Tier 1), PLAN `plan_956e_2000` / `plan_956em_2005` (`RuNaval` Tier 2) and `plan_956e_2019` / `plan_956em_2026` (`JSIDLS` Tier 2 MLUs), `fr_ffg_lafayette_version_opv` (Tier 3) & `_modernized` (Tier 2), `rn_ff_type23_early` (Tier 3) & `rn_opv_river_batch2` (Tier 2), `mm_ffg_maestrale`, `rn_dd_type42_refit`, `rn_cv_invincible_refit` / `_late`, Japanese coastal SSM batteries (`fork_jp_12ssm_site`, `jp_12ssmht` Tier 2; `jp_88ssm74` Tier 3), and ROCAF coastal AShM / I-HAWK batteries (`roc_asc_hf2`/`hf2e`/`hf3` Tier 2; `roc_sam_mim23_*` Tier 3).
    - **Aircraft & Helicopters (+43)**: `usa_ah-64e`, `roc_ah-64e_noradar` (`MUM-T / Link 16` Tier 2), `usn_mh-60s`, `usn_sh-60b_late`, `be_nh90`/`de_nh90`/`fr_nh90`/`nl_nh90` (`ENR` Link 16 Tier 2), `rn_merlin_hma`, `usmc_mv-22b`, `jgsdf_mv-22b`, `usmc_kc-130j`, `usmc_uh-1y`, `usaf_kc-46a_boom`/`warp`, `rn_nimrod_aew3` (`Thorn EMI Skymaster` Tier 2 AEW&C), `am_tornado_adv` (Link 16 Tier 2), PLAN `plan_z-18y` / `_pg`, `planaf_z-20j` / `_pg`, `plaaf_jh7a` (Tier 2), plus Tier 3 legacy variants (`usa_ah-64d`, `uk_ah_mk_1`, `raac_ah_mk_1`, `usn_sh-60b`/`60f`/`hh-60h`, `jmsdf_sh-60j`, `spa_sh-60b*`, `rn_merlin_hm1`, `rn_sea_lynx_mk8`, `bra_sh-16`, `usn_f-14b`, `usn_ep-3e`, `usn_es-3a`, `am_tornado_ecr`/`ids*`, `bra_f-5em`, `wp_tu95ms`, `wp_mig-29a`).
    - **Radars (+81)**: PLAN `KLC-500A` / `KLC-500A_low-band_mode` (AWACS Tier 2), `LJG-318` (Tier 1 synthetic net node), `H/LJQ-364`, `LJQ-370`, `LJQ-3XX`, `LJQ-360`, `LJQ-366`, `LJQ-381A`, `LJQ-362`, `LJP-344`/`344A`/`345`/`347`/`349A`, `RATEP_FCR`, `CMRC_Radio`, `HQ-17_FC`, `HQ-64_*`, `HQ-7_FCR`, `JL10`/`JL10A`; Western/Allied `Sea-fire-500`, `eu_ELM-2248` / `_guidance`, `FFM_Missile_Datalink_Proxy`, `DD115_FCS3A_Illuminator`, `Thorn EMI Skymaster`, `eu_lanza-n`, `eu_SeaGiraffe_1X`, `eu_SMART-S`, `eu_SPEXER_2000_3D_MkIII_Naval`, `eu_SPQ-9B`, `eu_RAN-30x`, `eu_type_1048`, `eu_SCANTER-6000`, `eu_ELM-2238`, `eu_APS-784`, `eu_mw08`, `ENR`, `spa_PRISMA_25X`, `spa_ARIES_SAAS`/`SCH`, `SCANTER_RAN`, `Sea_Spray_3000`, `RBE2_AA_F4+`, CW illuminators (`eu_RTN-30X`, `RTN-30X`, `STIR-I`, `STIR-K`, `eu_NA-25X`, `eu_wm22`/`28`/`29`), and legacy/search radars; Russian `rfn_3ts-25e`, `rfn_34k1`, `rfn_5p26`/`5p26m`, `rfn_3r87`/`3r87m`/`3r89`/`3r95m_FCR`, and `N001_Guide`.
    - **Missiles (+85)**: Tier 1 (`usn_aim-260`, `mbda_meteor`, `usn_rim-161c`, `plan_hhq-9b_early`, `plaaf_j36_pl15`, `plaaf_j36_pl17`, `plaaf_pl-15_S_LQS`, `su_r-77m`, `su_r37`, `usn_rgm-109e`/`e5`/`e5a`/`e5b`/`m`, `dts_agm-158c-3`, `f16_agm-158b-2`/`c-3`, `b-2_lrasm_ER`, `usaf_agm-158c_f-2a`, `raaf_agm-158a`, `f16_gbu-53`, `spa_jsm-sl`, `plan_yj-18`/`18a`/`19`, `plaaf_yj-21`/`_LQS`); Tier 2 (`su_r-77-1`, `wp_aa-12_mi`, `su_aa-10c`, `wp_sa-n-20` `RuFortTvm`, `wp_sa-n-12b` `RuShtilCw`, `bra_derby`, `is_derby`, `usn_agm-88e`, `usn_gbu-31_qcsk`/`38_qcsk`/`75_jdam_lr`, `usn_ircps`/`_asm`, `plan_yj-12a`/`62`/`83`/`83a`/`cj-10`/`cj-20`, `plaaf_yj-12`/`ld-8a*`, `fork_jp_12ssm`/`jp_12ssm`/`jp_asm-3`, `fr_mm-40_block3`/`3c`/`fr_mdcn`/`fr_sm-40`, `wp_ss-n-26`/`33`/`3m22_mw`/`3M22`/`3m14k_mw`/`KH-555S`/`wp_k-47m2_kinzhal`, `roc_hf-2_blk2`/`hf-2e`/`hf-3*`/`tc2a`/`f16v_agm84l`, `roc_ah64_agm114l`/`usa_agm-114l_misaka`/`uk_brimstone_mmw_heli`/`eu_brimstone_mmw`); Tier 3 (`ac_aim-120c`, `usaf_aim-120a`/`b`, `roc_hf-2_blk1`, `plan_9m38`, `usa_mim-23`, `am_aspide_1_air`, `am_slyflash`, `rn_skyflash`, `rn_seadart_mod2`).
- **Dynamic GitHub Pages Counts (`tools/generate_github_pages.py`)**: Replaced hardcoded header/tab entity counts in `docs/index.html` with dynamic counts computed directly from `data/cec_tables/*.csv` (`v0.9.6`).

## [0.9.5] - 2026-12-02

### Fixed
- **Fixed Fighter SARH Missiles (`AIM-7M`, `AIM-7P`, etc.) & Unmapped Native Ship Illuminators Getting Stuck in `ILLUM WAIT` under `ExtendedGuidance`**:
  - `CecCapability.CanRadarIlluminateSarh` previously rejected any radar whose `_type != RadarType.Targeting` and `SarhIllumFamily == None`, and rejected own-launcher radars with `SarhIllumFamily == None` whenever the missile had a `RequiredSarhFamily`. Under `ExtendedGuidance.Runtime.Illuminator` (`EgBridge.ActiveEgIlluminatorMissile`), this blocked fighter nose fire-control radars (`RadarType.DirectedSearch` + `Mode.Illuminate`, such as `AN/APG-63`, `AN/APG-70`, `AN/APG-73`, `AN/AWG-9`, `N001`) as well as own-ship native `Targeting` dishes not listed in `05_Radars.csv` (`FCS-2_FCR`, `eu_wm22`, `eu_RTN-30X`, `DD115_FCS3A_Illuminator`).
  - Updated `CecCapability.CanRadarIlluminateSarh` in `CecMod/CecCapability.cs` to also reject `IsNonAirSearchHelperSensor`, allow own-platform `Aircraft`/`Helicopter` `DirectedSearch` + `Mode.Illuminate` FCRs, and allow own-platform native illuminators when `SarhIllumFamily == None` (provided there is no conflicting family), while keeping naval S-band `DirectedSearch` MFRs (`SPY-1D(V)`, `SPY-6`), AWACS, synthetic datalinks, and remote unmapped radars strictly rejected.
  - Added `UsNatoXBandCw` to `eu_SPY-3` and `SPY-3` in `data/cec_tables/05_Radars.csv` and regenerated `CecMod/CecDataTables.g.cs` and `docs/index.html`.

## [0.9.4] - 2026-11-29

### Added
- **Iowa-class VLS Refit (2020s) (`3845034691`)**: Added `usn_bb_iowa_vls_2030s` (*Iowa BBGN-61* through *Wisconsin BBGN-64*) to `data/cec_tables/03_Ships.csv` (456 ships) as **Tier 1 (`USG-2 CEC / Link 16`, `WesternJoint`, `UsNatoXBandCw`)** with `SPS-48E`, `eu_TRS-3D_16`, `eu_SPQ-9B`, `eu_SPG-62`, `eu_UYK-43`, `SM-6`, `SM-3`, `ESSM`, `SM-2`, and `CAMM/CAMM-ER` support.
- Expanded verified CEC, Link 16, JSIDLS, and RuNaval/Fort-TVM dataset coverage by **190 entities** across `data/cec_tables/03_Ships.csv` (+54 -> 455), `04_Aircraft.csv` (+55 -> 225), `05_Radars.csv` (+46 -> 438), and `06_Missiles.csv` (+35 -> 283):
  - **F-35B/C Block 4 & US Naval Aviation (`3737267013`, `3607989779`, `3390330875`)**: `usmc_f-35b_blk4` and `usn_f-35c_blk4` (Tier 1 `MADL / Link 16` + `AN/APG-85`), `usmc_av-8b+`, `usn_mh-60r`, `usn_mh-60r_p2`, `usn_ep-3e_late`, `usn_lha_tarawa_y2k`, radars `AN/APS-153(V) AIR`/`ISAR`, `APS-147`, `AN/APS-137`, and Tier 1/3 munitions (`usn_agm-154c-1`, `usn_agm-158b-2`, `usn_jsm_land`, `usn_agm-88g`, `usn_aim-9xb2+`, `b-2_jassm`, `usn_aim-120a`/`120c`/`7p`).
  - **Modern European & Allied Warships (`3575847216`, `3812454152`, `3488139470`, `3567256221`, `3599752717`, `3642656500`)**: German `ger_ffg_f126` / `ger_ffg_f126_ffbnw` (*Niedersachsen*-class) and ROKN `ko_ffx-batch-IV` (*Ulsan* FFX Batch IV) as Tier 1 (`USG-2 CEC / Link 16`, `UsNatoXBandCw` with `eu_apar_block2` / `eu_sm400` / `eu_TRS-4D_NR`); Norwegian `knm_cor_skjold`, Italian `ita_fs_ppx`, French `fr_lhd_mistral` / `fr_ffg_lafayette_modernized`, and Royal Navy `rn_ff_type23_mlu` as Tier 2 (`Link 16`).
  - **Land IAMD & Split-Battery SAMs (`3437105712`, `3736147136`, `3392434750`, `3733719765`, `3820759806`, `3642656500`, `3508275114`)**:
    - **NASAMS (Tier 1 Remote-Sensor Firing)**: `adf_nasams_launcher`, `adf_ceaops` (`CEAOPS`, `CEAOPS_FCR`), `nor_nasams_launcher`, `nor_mpq64f1_sentinel` (`scn_AN_MPQ64F1`), `AN/MPQ-64A3`, plus `eu_amraam_er`, `adf_nasams_aim120c7`/`9x`, `scn_nasams_aim120c7`/`9x`, and `usa_aim-120c-5_ground` so radarless launchers fire cooperatively via Sentinel/CEAOPS/Link 16 FDC tracks.
    - **SAMP/T & SAMP/T NG (Tier 1)**: `fr_samp-t_tel`, `fr_samp-t_ng_tel`, `fr_samp-t_radar`, `fr_sam_site_samp-t_small`, `fr_sam_site_samp-t_ng_small`, `fr_samp-t`, plus `Arabel_mi` and `GF300`; VL-MICA (`fr_vl-mica_tel`, `fr_mica-em_vls`, `fr_mica-ir_vls`); and Patriot `usa_mim-104b_mi` (`Tier 2`).
    - **Russian S-400 & Buk-M2/M3**: Split-battery S-400 TELs/Flap Lid (`wp_sa-21_40n6_tel`, `wp_sa-21_48n6e3_tel`, `wp_sa-21_9m96e2_tel`, `wp_sa-21_9m96e_tel`, `wp_sa-21_flaplid`, Tier 1) and Buk-M2/M3 (`wp_sa-17_launcher`, `wp_sa-27_launcher`, sites, `9S36`/`9S36M`, `ru_9m317m`, Tier 2).
    - **PLA Ground Pack**: Split-battery `HQ-9B`/`9C`/`19`/`22A` TELs, `SLC-14`, `YLC-XX` (Tier 1), plus `HQ-9`/`11`/`16A/B`/`17`/`17A`, engagement/search radars, and `YJ-12B`/`YJ-62` coastal AShM batteries (Tier 2).
  - **Euromod Main Pack & Dingtools Weapons (`3629144864`, `3760871384`)**: `knm_3sm_tyrfing`, `knm_nsm_1a`, `swe_rbs15_mk4`, `usn_ugm-84n` (Tier 1), `swe_rbs15_mk3`, `dts_gbu-39`, `dts_gbu-53` (StormBreaker SDB II Tier 1), `dts_aim-120b/c-5/c-7` (Tier 3), and European search/FCR radars (`CEAMOUNT` in `PURE_CW_KNOWN` + `UsNatoXBandCw`, `Seaspray_7500E`/`GE_SEASPRAY_7500E` GlobalEye maritime radars Tier 1, `eu_SeaSpray5000E`, `eu_MRR3D_NG`, `eu_smart-smk2`, `eu_columbus_mk3`, `eu_NA-30S_mk2`, `eu_CEROS-200`/`Ceros_200`).
  - **Allied, PLAN & Russian Aircraft/Naval (`3813033771`, `3695809489`, `3456859157`, `3764140910`, `3505420313`, `3789208859`, `3731208477`, `3758943352`, `3505388387`, `3758320372`, `3652097318`, `3741944366`, `3459682829`, `3448133380`, `3775128499`, `3417446309`, `3509329205`, `3799742828`, `3597650470`)**: JASDF `jasdf_ec-2`, `js_sh-60l`, `jmsdf_sh-60k`; RCAF `rcaf_cf-18`, `rcaf_ef-188b`, `rcaf_cp-140_late`, `rcaf_ep-140b`; MMI/Armada `mm_av-8b_plus`, `spa_av-8b_plus`, `spa_f-18a`/`f-18m`, `ita_sh-101a`/`sh90`, `fr_atl2`, `rn_merlin_hm2`; RAAF/ROKN `raaf_ap-3c`, `ran_mh-60r`, `rok_p-3c`, `rok_mh60`, `usaf_f-16c_blk40`; Mirage 2000-5/9/D RMV (`fr_m2k-5f`, `gre_m2k-5_mk2*`, `fr_m2kd_rmv`, `uae_m2k-9*`, `qeaf_m2k-5eda_late`, `ukr_m2k-5f`, `iaf_m2ki`, `fr_mq-9a`); Israeli `idaf_f-16d_barak`, `idaf_f-16i_sufa`, `iaf_f-16c-barakII` (`E/LM-2052`, `idaf_derby`); USAF `usaf_b-1b_dts`, `dts_b-52h`, `usa_a-10c`, `usaf_mq-9`, `usaf_rq-170`; PLAN `plaaf_y-9dz`/`y-9jz`/`y-9lg`; and Russian `wp_r-77me` (Tier 1), `wp_mig-29k/m/smt`, `wp_tu-160`, `rfn_cvt_21631` (Buyan-M), `rfn_9m100e`, and `rfn_3r90m`.
- Added `"GPS_Receiver"` and `"PLA_LargeUnit_Datalink"` to `SYNTHETIC_KNOWN` and `"CEAMOUNT"` to `PURE_CW_KNOWN` in `tools/generate_cec_tables.py`, and bumped `CecPlugin.PluginVersion` to `"0.9.4"`.

### Fixed
- **Fixed EMCON / Launch-on-Remote FCR Clamping Breaking Standalone IR Missiles (`EgBridge.FcrRange_Postfix`)**:
  - `ExtendedGuidance.Runtime.FcrRange` intentionally returns `-1f` (unlimited FCR range) for non-FCR-guided air-to-air missiles such as `AIM-9L/M/X` and `R-73` (`GuidanceType = IRHoming`, `MidCourseCorrection = None`).
  - `CecMod.EgBridge.FcrRange_Postfix` in `CecMod/EgBridge.cs` checked `if (__result > 0f) return;` without guarding on `RemoteEngagementPatch.SupportsCooperativeGuidance(ammo._ap)` (unlike `PlanningLaunchVisibility_Postfix`, `GetMaxRangeForFCR_Postfix`, `GetSensorRange_Postfix`, and `FCRDetectionRange_Postfix`). As a result, whenever a shooter was in EMCON or lacked local radar sight (`!HasLocalRadarSight`), `FcrRange_Postfix` overwrote `-1f` with `GetLocalOrganicFcrHorizonRange` clamped to `distToTarget - 1f` (`Dist - 0.036 nm`), causing the missile's red engagement ring to shrink linearly head-on and keeping `WeaponSystemHardpoint` stuck in `TargetTooFar` until `<= 0.76 nm`.
  - Added `if (!RemoteEngagementPatch.SupportsCooperativeGuidance(ammo._ap)) return;` so standalone IR and non-cooperative weapons keep `-1f` unlimited FCR range.

## [0.9.2] - 2026-11-28

### Fixed
- Hardened `CecDebugOverlay` rendering, startup Harmony patch isolation, hotkey compatibility, and version declaration (`_info.ini`):
  - Updated `CecPlugin.InitializeCore` in `CecMod/Plugin.cs` to apply each `[HarmonyPatch]` class inside an individual `try/catch` (recording any failures in `CecPlugin.PatchErrors`) instead of aborting `harmony.PatchAll()` partway through before `EgBridge` and `CecDebugOverlay` initialize.
  - Added `DmIntegrationPatches.DrawAllPostfix` on `DM.drawAll` in `CecMod/CecDebugOverlay.cs` so the diagnostic window renders directly inside Sea Power's `DM.drawAll` loop (with `CecDebugOverlay.OnGUI()` as a fallback if `DM.drawAll` hasn't run recently), added `GUI.BringWindowToFront(8899)` via `ToggleOpen()`, set `HideFlags.HideAndDontSave` on `CecDebugHost` (clearing `Instance` in `OnDestroy`), wrapped `DrawWindowStatic` in `try/catch/finally` with `PatchErrors`/runtime error display and 5s throttled logging, guarded `LocalVehicles` against destroyed Unity objects (`!obj || obj.transform == null`), and moved hotkey detection (`Alt+F10` / `Ctrl+F10`, avoiding `Ctrl+F10` conflicts with other mods) into IMGUI `Event.current` inside `RenderOverlayGui`.
  - Updated `workshop/_info.ini` `[Compatibility]` from `ApproximateVersion=0.8.7` to `GreaterThanEqualToVersion=0.8.7` so Sea Power `0.8.7` and `0.9.x+` (including `0.9.3`) no longer trigger Keel's version mismatch popup.

## [0.9.1] - 2026-11-23

### Added
- Added 205 verified platforms, radars, and missiles across `data/cec_tables/03_Ships.csv` (+57), `04_Aircraft.csv` (+35), `05_Radars.csv` (+97), and `06_Missiles.csv` (+16):
  - **Republic of China Armed Forces (`ROCAF`, Workshop ID `3836580322` & `3584490776`)**: `roc_e-2k` (`E-2K Hawkeye 2000`), `roc_f-16v` / `roc_f-16v_noslep` / `roc_f-16v_twoseat` / `roc_f-16v_twoseat_new` (`F-16V Block 20 & Block 70`), `roc_f-16a/b_mlu` (`F-16A/B Block 20 MLU`), `roc_idf` / `roc_idf_twoseat` (`F-CK-1C/D Ching-Kuo`), `tw_m2k-5di` / `tw_m2k-5ei` (`Mirage 2000-5DI/EI`), `roc_p3c` variants, `roc_sh_s70c` (`S-70C(M)-2`), `roc_ah-64e` (`AH-64E`), `roc_ddg_keelung_class`, `roc_pfg_chengkung_*` / `mingchuan` / `tiendan_*`, `roc_ffg_chi_yang_class`, `roc_ffg_kangding_1996`/`2016`, `roc_pgg_tuojiang`, `roc_cga_anping_wartime`, `roc_lpd_yushan`, `roc_ddg_gearing_wuchin2/3_visual`, `roc_sam_site_tk3` / `roc_sam_tk3` / `roc_radar_tk3_pesa` / `roc_radar_cangqiong` / `roc_radar_mpq112x` / `roc_radar_coastal_lowlevel` / `roc_car_tc1l`, plus all associated ROCAF radars (`ROC_F16V_APG83`, `ROC_F16MLU_APG66V3`, `ROC_IDF_GD53`, `ROC_Mirage_Thomson_RDY`, `ROC_TK3_*`, `ROC_MPQ112X_*`, `ROC_Cangqiong_Search`, `ROC_Yushan_MPQ90`, `ROC_TJ_SeaBee_*`, `ROC_CY_STIR180`, `ROC_GW3_STIR180`, etc.) and missiles (`roc_f16v_aim120c7`, `roc_f16v_aim120c8`, `roc_tc2`, `roc_yushan_tc2n`, `roc_tk3`, `roc_mirage_mica-em`/`ir`, `roc_rgm-84l`).
  - **Pacific 2027 (`3820272150`) & Allied / PLAN / Russian Workshop Units**: JASDF `jp_f-2a` / `jp_f-2a_late` / `ace_f-2a` (`F-2A` + `J/APG-2` + `jp_aam-4`), `usn_p-8a` / `raaf_p8` / `rnzaf_p8` (`P-8A Poseidon` + `AN/APY-10` + `fork_agm-158c-1`), `usn_fa-18a+`, `usaf_b-2_spirit` (`B-2A` + `AN/APQ-181`), `planaf_j-15` / `plan_j-15`, `plan_z-9d_pg`, `plaaf_j-11a`, `plaaf_j36` (`J-36`), `plan_j-50` (`J-50`), `wp_su-30sm2`, `wp_su-33`, `wp_su-27`, JMSDF `jmsdf_cg_asev` / `js_cg_asev` (`ASEV` + `SPY-7(V1) (P2027)`), `jmsdf_ffg_mogami` / `_improved` / `js_ffg_mogami` / `_improved` / `ran_ffg_mogami_yarra` (`OPY-2`), `jmsdf_murasame` / `takanami` (and `_essm`), `usn_cvn_gerald_r_ford` / `_easr`, `plan_cv17_shandong` / `_ly1` (`H/LJG-346A`), `plan_cv16_liaoning` (`H/LJG-346`), `plan_lpd_type_071`, `plan_type_056a`, and US/PLA/Russian land SAM batteries (`usa_sam_site_pac-2_small` / `pac-3_small` / launchers / `AN/MPQ-53`/`65` + `usa_mim-104c/d/e_mi`, `pla_sam_site_hq-9` / `hq-9_morden` / `hq-19` / `hq-16a/b` / `hq-22a` + `pla_hq-19` / `pla_hq-22a`, `wp_sam_site_sa-21` S-400, `wp_s-300pmu2_site` / `fork_s-300pmu2_site`), plus all remaining *Pacific 2027* `fork_radars.ini` entries.
  - Added `ROC_F16V_GPSLink`, `FFM_Missile_Datalink_Proxy`, and `CMRC_Radio` to `SYNTHETIC_KNOWN` (and `GPSLink` / `CMRC_Radio` to `CecCapability.IsNonAirSearchHelperSensor`), and added `ROC_CY_STIR180`, `ROC_GW3_STIR180`, and `DD115_FCS3A_Illuminator` to `PURE_CW_KNOWN` in `tools/generate_cec_tables.py`.

### Changed
- Added `rok_f15k` (`F-15K Slam Eagle`, Tier 2 Link 16 MIDS-LVT) to `data/cec_tables/04_Aircraft.csv` and `AN/APG-63(V)1` (Tier 3 Dedicated FCR) to `data/cec_tables/05_Radars.csv`, regenerating `CecMod/CecDataTables.g.cs` and `docs/index.html`.

### Fixed
- Fixed cooperative launch range shrinking linearly to `distToTarget + 1.81 nm` and prevented pure-IR / Tier 3 visibility leaks during pre-launch checks:
  - Replaced `distToTarget + 50f` overrides in `CecMod/Patches/RemoteEngagementPatch.cs` (`GetLocalAirTargetVisibilityRange_Postfix`, `GetMaxRangeForFCR_Postfix`, `GetSensorRange_Postfix`, `FCRDetectionRange_Postfix`) and `CecMod/EgBridge.cs` (`PlanningLaunchVisibility_Postfix`) with non-shrinking cooperative limits (`float.MaxValue` for visibility; `maxAllowed` / `ap._launchRangesInUnity.y` for FCR and sensor ranges, with `float.MaxValue` unbounded fallback).
  - Added `[ThreadStatic] RemoteEngagementPatch.ActiveSensorRangeAmmo` scoped by `GetSensorRange` and `ExtendedGuidance.Runtime.PlanningLaunchVisibility` Prefix/Finalizer pairs so `GetLocalAirTargetVisibilityRange_Postfix` and `AnySensorSeesAirTargetAt_Postfix` evaluate the active weapon via `SupportsCooperativeGuidance` instead of passing `null` (which could apply cooperative visibility to pure-IR weapons like `AIM-9X` when `ExtendedGuidance` is disabled).

## [0.9.0] - 2026-11-23

### Added
- Added `tools/generate_workshop_gallery.py` and generated 8 `1920x1080` Steam Workshop gallery slides (`workshop/workshop_images_1_intro.jpg` through `workshop/workshop_images_8_ingame_bridge_install.jpg`, each under 2 MB) covering the introduction, 6 core features, and real in-game `Ctrl+F10` / Attack Hover / Keel install showcase.
- Added `tools/generate_github_pages.py` and generated an interactive GitHub Pages database & 10x10 Datalink Compatibility Matrix viewer (`docs/index.html`) covering all 401 ships & land SAM/radar units, 170 aircraft, 392 radars, 248 missiles, and glossary terms.

### Changed
- Added 7 missing Pacific 2027 (`3820272150`) PLA radar entries (`KJ-3000 AESA (P2027)`, `LJG-XX-054B-S (P2027)`, `LJQ-368 054B (P2027)`, `Type 346 (P2027)`, `Type 346A (P2027)`, `Type 346B (P2027)`, `Type 382 (P2027)`), populated `PlaJoint` on `KLC-500` / `KLC-500 (P2027)` / `KLC-600` / `KLC-600 (P2027)` / `KLC-600_low-band_mode`, and added `PlanHhq9` to `LJG-346 (P2027)` in `data/cec_tables/05_Radars.csv`, regenerating `CecMod/CecDataTables.g.cs` (`TC-04`).

### Fixed
- Fixed autonomous `Weapons Free` EMCON radar wake-up and added autonomous AI overlay diagnostics (`TC-20`):
  - Added `AI.SelectLauncherAmmoForAutoEngage` prefix (`Priority.First`) / finalizer (`Priority.Last`) and `AiBaseObjectRef` in `CecMod/Patches/LaunchTimeCecPatch.cs` to keep `_emconProtectedUnit` (and `_allowEmconSyntheticDatalink` for Own-Ship Terminal LOR) active during Tier 1 / SATCOM air-radar EMCON auto-engage ammo selection, blocking vanilla `associatedSearchSensor.Enable(true, true)` under `RequireVisionToEngage=AssociatedSensors` or SARH checks while leaving Tier 2 units unchanged.
  - Updated `CecMod/CecDebugOverlay.cs` with nearest non-friendly air contact fallback in `GetAimedOrHoveredTarget` (`(Nearest Air Contact)`, preferring Hostile contacts), `=== AUTONOMOUS AI (WEAPONS FREE) ===` live diagnostics (`DrawAutoEngageDiagnostics`, `GetBestAawAmmoForDiagnostics`, `IsTargetBeingProcessed`, `FormatRangeNm`), and `SendSnapshotToDmLog` `AI[...]` telemetry mirrored to `BepInEx/LogOutput.log`.
- Fixed datalink radio-horizon physics, strict SATCOM gating, and `Ctrl+F10` diagnostic overlay (`TC-15`):
  - Restricted `DatalinkStandard.SatcomUplink` in `tools/generate_cec_tables.py` (regenerating `CecMod/CecDataTables.g.cs`) and `CecCapability.HasSatcomTransceiver` to dedicated `"SATCOM"` transceivers (skipping destroyed/inoperable sensors), removing passive GPS weapon helpers (`eu_GPS_Receiver`, `GPS_Receiver`, `GPS_Link`, `F16_GPS_Link`, `IAF_GPS_Link`) while retaining unlimited `Vessel <-> Vessel` naval SATCOM.
  - Fixed sea-level antenna height clamp in `CecCapability.cs` (`MinDatalinkMastUnity = 0.30f` ≈ 66 ft in Unity Y units instead of `20f`/`10f`), skipped helper/synthetic/orbital dummy mounts (`y - platform.transform.position.y > 5f`) in `DatalinkMastHeight`, consolidated horizon/reach calculations into `ComputeHorizonReachUnity` / `GetDatalinkMaxReachUnity` / `GetDatalinkMaxReachNm`, and added `enforceReach = true` to `FindBestTrackingCooperator`.
  - Fixed `CecDebugOverlay.cs` and `RemoteEngagementPatch.cs`: released `MouseControlState.setMouseIsOverUIWindow(false)` via tracked `SetMouseOver` (preventing UI click freeze after `Ctrl+F10`), moved overlapping F10 buttons to Row 7 Col 4 (`CEC Datalink`) and `DoToolbarWindowPrefix` `Rect(535f, 25f, 46f, 20f)` (`CEC`), fixed blank `TARGET EVALUATION` (`StateManager.CurrentState?.Value`, `RecordAttackHover`, and executing-weapon fallback), added `Consort Range (Max)` / `Horizon Reach` display, and added live `Weapon State` (`_engageState`, `Exec`, `Aligned`) + `Target Bearing` vs `Firing Arc` diagnostics (also logged in F10 snapshots).
- Added Own-Ship Terminal Illumination CEC Launch-on-Remote (LOR), unlocked OTH pursuit/attack cursors, and cleaned up AWACS hover naming (`TC-07`):
  - Implemented `CecCapability.FindOwnShipTerminalIlluminatorForLor` / `HasOwnShipTerminalIlluminationForLor` for Tier 1 ships firing SARH+Datalink missiles (`RIM-66M-5`, etc.) on AWACS CEC tracks when no forward consort illuminator covers the target: uses Sea Power's analytical intercept time (`Missile.CalculateMissileInterceptTimeAnalytical`), horizontal-only velocity projection at observed `VisibleAltitude`, and terrain-aware `RadarCalculator.getRadarHorizon` across the terminal illumination window (`tIllumStart` through `tIntercept`).
  - Added the 15th `ExtendedGuidance.Runtime` hook (`EgBridge.ForecastRemoteIllumination_Postfix`) to align EG's SARH remote-illumination forecast with `CecCapability.CanPerformLaunchOnRemote`, plus organic local air/FCR horizon fallbacks (`CecCapability.GetLocalOrganicAirHorizonRange` / `GetLocalOrganicFcrHorizonRange`) in `PlanningLaunchVisibility`, `PlanningLaunchCantSee`, `PlanningMatchCantSee`, and `FcrRange` so targets below own CW horizon at intercept keep the attack cursor unlocked for pursue/engage orders.
  - Updated `LaunchTimeCecPatch`, `RemoteEngagementPatch`, `HandoffPatch`, and `EgBridge` (`_allowEmconSyntheticDatalink`, `allowOwnDatalinkLor`, `allowOwnTerminalLor`, and in-flight `ReadNativeContact_Prefix`) so own-ship synthetic `DatalinkCarrier` (`eu_AEGIS_BL5`) mid-course updates and own-ship terminal `SPG-62` illumination work in both normal and EMCON Own-Ship LOR launches.
  - Updated `CecCapability.GetHoverTelemetryTag` with Cyan `CEC LOR: {tracker} [{protocol} | Own {illum} Terminal]` and Yellow `Cued via {protocol}: {tracker} (Below own CW horizon at intercept)` hover tags, and fixed duplicate unit names (e.g. `VAW-113 E-2D VAW-113`) in `DatalinkUiPatch.FormatCleanUnitName` via substring `IndexOf`.
- Fixed misclassified modern USN Aegis CEC ship variants and `ExtendedGuidance.Runtime.RemoteLaunch` air-target bypass (`TC-02`):
  - Upgraded 18 real-world `AN/USG-2` / `AN/USG-2B` CEC USN Aegis variants in `data/cec_tables/03_Ships.csv` (`usn_ddg_burke_f3_concept`, `usn_cg_bunker_hill_vls_2014`, `usn_ddg_burke_f1_051`, `051_late`, `052_late`, `054_late`, `f2_072_late`, `f2a_079_late`, `080_late`, `084_late`, `085`, `088_laser`, `089`, `091_early`, `091`, `097_early`, `097`, `119`) from `Tier 2` (`Link 16 / Link 11`) to `Tier 1` (`USG-2 CEC / Link 16`) and regenerated `CecMod/CecDataTables.g.cs`.
  - Added the 14th `ExtendedGuidance.Runtime` hook (`EgBridge.RemoteLaunch_Postfix`) so air-target remote launches without local radar sight must pass `CecCapability.CanPerformLaunchOnRemote`.
- Enforced airborne (`Aircraft._isInFlight`) and radio-horizon/instrumented reach checks (`CecCapability.IsGatewayInRadioReach`, using `DatalinkMastHeight(..., requireRadarOn: false)` so an EMCON `E-2D` / gateway still relays radio links) in `CecCapability.TaskforceHasActiveGateway` (`TC-14`).
- Fixed stealth `MADL` / `IFDL` intra-flight isolation, helper-sensor leaks, and missing Block III Super Hornet entries (`TC-13`):
  - Excluded stealth `MADL` / `IFDL` platforms (`F-35` / `F-22`) from the `Link 16 <-> Link 16` Tier 1 upgrade in `CecCapability.ResolveBestDatalinkPair`, returned `Tier1_IntraFlightOnly` for same-flight pairs, and bridged cross-flight `MADL` / `IFDL` pairs to `Tier1_FullCec` (`(GW)`) when an active gateway is present.
  - Replaced stale `_flightGroupLeaders` caching in `CecCapability.IsSameFlightGroup` with live `Formation` / `ActiveFormationLeader` checks.
  - Added `CecCapability.IsNonAirSearchHelperSensor` (`GPS_Receiver`, `GPS_Link`, `GuidancePod`) alongside EMCON and synthetic-datalink guards across `HasLocalRadarSight`, `CooperatorSeesTarget`, `RefreshConsortRadars` (including pruning EMCON, downgraded, or out-of-reach injected sensors), and `LaunchTimeCecPatch.ActivateNonLaserGuidanceSystem_Postfix`.
  - Updated `CecCapability.FindBestTrackingCooperator` to prioritize interaction rank and Tier 1 capability before distance.
  - Added `usn_fa-18e_blk3` (`F/A-18E Block III`) and `usn_fa-18f_blk3c` (`F/A-18F Block III (CFT)`) Tier 1 gateway entries to `data/cec_tables/04_Aircraft.csv` and regenerated `CecMod/CecDataTables.g.cs`.
- Fixed SARH Forward Pass shooters breaking EMCON or keeping local guidance (`TC-06`):
  - Added `[ThreadStatic] _emconProtectedUnit` and `SensorSystem.Enable` (`Priority.First`) guards across `ObjectBase.HandleEngageTasks`, `WeaponSystemLauncher.OnUpdate`, `WeaponSystem.HasFreeGuidingSensors`, `WeaponSystem.hasFreeWeaponChannel`, and `Priority.First` `activatePreLaunchGuidance` (ahead of `ExtendedGuidance.Hooks.RemotePrelaunch`), blocking automatic `turnOffAfterEngage` local radar wake-ups on EMCON CEC shooters.
  - Updated `LaunchTimeCecPatch.ActivateNonLaserGuidanceSystem_Postfix` and `EnsureRemotePreLaunchTargetAssigned` to check `IsPlatformInAirRadarEmcon` so EMCON shooters never retain or slew always-ON local `Targeting` / `DatalinkCarrier` sensors (`eu_AEGIS_BL9`, `SPG-62`), ranking `DatalinkCarrier` ahead of terminal CW illuminators under `ExtendedGuidance` and syncing `EgBridge.SetActiveEgIlluminator` only for valid illuminators.
  - Added `CecCapability.CanRadarIlluminateSarh` (rejecting AWACS, synthetic datalinks, and `DirectedSearch` radars such as `SPY-1D(V) (P2027)`) across `ConsortHasIlluminatorForTarget`, `FindConsortIlluminatorForTarget`, `CanPerformMidCourseHandoff`, `FindHandoffRadar`, and `HandoffPatch.HasOwnShipIlluminatorForTarget`, and guarded EMCON consorts out of SARH illumination.
  - Added the 13th `ExtendedGuidance.Runtime` hook on `Illuminator` (`EgBridge.Illuminator_Prefix` / `Finalizer`) and matching `RemoteEngagementPatch.CanGuideAmmo_Postfix` scoping so `ExtendedGuidance` releases EMCON terminal illuminators and rejects non-SARH, EMCON, or out-of-reach radars.
- Fixed EMCON `WeaponSystemHardpoint` launch-hold where Tier 1 aircraft (e.g., `F/A-18F Block III` firing `AIM-174B` via `E-2D` `AN/APY-9`) stayed in Pursuit without firing:
  - Updated `CecCapability.EnsureMidCourseChannels` to expand AWACS and MFR radars with `< 32` target/weapon channels (overriding `SensorRecord`'s default of `1`), and ensured `SyncConsortIlluminatorsToAmmo` syncs `_compatibleGuidanceSystems` for all Tier 1/2 missiles with whitelists.
  - Added `CecCapability.EnsureConsortRadarsFresh` (`0.25s` retry while awaiting an active remote radar, `5.0s` steady-state refresh once injected) and hardened `CooperatorSeesTarget` against self-screen jammer / HOJ false negatives.
  - Added EMCON-protected `WeaponSystem.HasFreeGuidingSensors(Ammunition, ObjectBase, bool)`, `WeaponSystem.hasFreeWeaponChannel()`, and `WeaponSystem.HasFreeWeaponChannels(AmmunitionParameters)` hooks in `RemoteEngagementPatch`, boosted `IsAimedAtObject_Postfix` to `Priority.First`, and extended `CapturePreLaunchEmconState` to scan all local radars in `LaunchTimeCecPatch`.
  - Updated `EgBridge.Initialize` to bind eagerly via `_ = IsActive;` at startup and hooked `ExtendedGuidance.Runtime.PlanningLaunchCantSee`, `PlanningMatchCantSeeMemo`, and `PlanningMatchCantSee` directly to defeat Mono JIT inlining.
- Updated `LaunchTimeCecPatch.ActivateNonLaserGuidanceSystem_Postfix` to sync `EgBridge.SetActiveEgIlluminator` and log `[CEC] Launch-on-Remote` even when vanilla binds directly to an already-injected remote radar.
- Fixed 1 Hz `[CEC] Handoff: 'E-2D' -> 'E-2D'` log spam during terminal approach (`Bug 2`):
  - Updated `HandoffPatch.OnUpdateEveryFrame_Postfix` to return early for `LocalTerminalOnly=True` missiles (e.g., `AIM-174B`, `AIM-120D3`) once in `FlightStage.TerminalApproach` instead of fighting intentional pitbull datalink severance.
  - Updated `HandoffPatch.OnUpdateEveryFrame_Postfix` to repair same-radar channel/link state quietly without logging fake `X -> X` self-handoffs, and ensured own-ship MFR channel expansion in `HasOwnShipIlluminatorForTarget`.
- Added `CommandTracking_Postfix` in `EgBridge` (and bound `ExtendedGuidance.State.Missile`) so Tier-1/Tier-2 datalink-capable missiles with `MidCourseCorrection=1` (e.g., `AIM-174B`, `AIM-120D3`) guided by an active remote AWACS/consort radar pass `ExtendedGuidance.Runtime.CommandTracking` instead of falling into immediate `INS | DL LOST` and 1 Hz self-handoff loops.
- Updated `LaunchTimeCecPatch` (`ActivatePreLaunchGuidance_Prefix`/`Postfix` and `ActivatePreLaunchGuidanceHardpoint_Prefix`/`Postfix`) to capture `Emcon.Value` and cancel queued asynchronous `_requestEnable`/`_wasSetOn` radar activations synchronously in the postfix, preventing pre-launch EMCON radar blinks during remote engagements.
- Added `RemoteTransport`, `FcrRange`, `LauncherObservation`, `RemotePrelaunchReady`, and `CanRadarSee` postfixes to `EgBridge` (`ExtendedGuidance.Runtime` hooks) so aircraft and ships in EMCON/OTH align, pass pre-launch checks, and fire cleanly on remote AWACS/consort tracks under `ExtendedGuidance`.
- Added `WeaponSystem.isAimedAtObject` postfix (`RemoteEngagementPatch`) and `EnsureRemotePreLaunchTargetAssigned` (`LaunchTimeCecPatch`) so launchers/hardpoints align on injected remote AWACS/consort radars without breaking local EMCON.
- Updated `HandoffPatch.OnUpdateEveryFrame_Postfix` to sync `EgBridge.SetActiveEgIlluminator` and return early when `FindHandoffRadar` selects the already-guiding radar, and simplified `EgBridge.IsDatalinkStaleOrLost` to check `!LinkAvailable`.

## [0.4.1] - 2026-11-14

### Fixed
- Fixed `tools/generate_cec_tables.py` (`parse_guidance_family`) substring ordering (`"SARH"` checked before `"ARH"`) so SARH missiles in `CecDataTables.g.cs` are classified as `GuidanceFamily.SARH` instead of `ARH`, restoring Tier 1 Forward Pass (Project Mountain Top) SARH gating and hover telemetry.
- Expanded `SyncConsortIlluminatorsToAmmo` in `CecCapability.cs` to register consort illuminator `_systemName` entries into `ap._compatibleGuidanceSystems` and track per-ammo injected sensors via `_injectedAmmoSensors` (`ConditionalWeakTable`), ensuring `ExtendedGuidance` terminal illumination and Forward Pass consort selection succeed reliably.
- Added `WeaponSystemHardpoint.activatePreLaunchGuidance` prefix/postfix hooks in `LaunchTimeCecPatch.cs` for aircraft EMCON and OTH launches.

### Changed
- Upgraded `USG-2/3 CEC` and `TTNT` vs. `Link 16 (MIDS/JTIDS)` in `data/cec_tables/02_Datalink_Compatibility_Matrix.csv` from `Tier 2 - Cue Only` to `Tier 2 - Midcourse Rescue`.
- Marked `KLC-500 (P2027)` and `KLC-600 (P2027)` as `AWACS: True` in `data/cec_tables/05_Radars.csv`.
- Granted unlimited ship-to-ship (`Vessel` <-> `Vessel`) datalink reach in `CecCapability.ArePlatformsInDatalinkReach` (naval SATCOM), and upgraded Tier 1 `Link 16` pairs and Russian `TKS-2 / APD-518` AWACS links in `ResolveBestDatalinkPair`.

## [0.4.0] - 2026-11-09

### Added
- **Real-World Multi-Tier CEC & Datalink Qualification Engine**:
  - Replaced the legacy v0.3.0 broad-network system (`HasDataLink = True` blanket rule) with a strict, 4-tier qualification engine grounded in verified naval and air combat datalink datasets (`data/cec_tables/`).
  - Added auto-generated zero-allocation C# static lookup tables (`CecDataTables.g.cs`) generated by Python CLI tool (`tools/generate_cec_tables.py`) indexing 476 platforms (344 ships, 132 aircraft), 287 radars, and 232 missiles with a 10x10 pairwise protocol interaction matrix.
  - Strict Tier 3 default rule: any unindexed platform, radar, or munition defaults safely to Tier 3 (Local FCR only / Link 11).
  - **4-Tier Capability Engine**:
    - **Tier 1 (Full CEC / NIFC-CA / PLAN "A-Shoot-B-Guide")**: Blind Launch-on-Remote (OTH/EMCON), third-party mid-course & terminal handoff, composite track sharing.
    - **Tier 2 (Mid-Course Cooperative / Link 16 / HN-900 / Fort-TVM)**: Launch-on-Remote strictly blocked (shooter requires local radar lock to fire); supports mid-course handoff and consort track rescue if shooter enters EMCON, is jammed, or loses radar sight.
    - **Tier 3 (Local Guidance Only / Link 11 / Track Relay)**: Launch-on-Remote and mid-course handoffs strictly blocked. Missiles guided exclusively by launching ship's own FCR. Datalink acts as situational track relay only.
    - **Tier 0 (Standalone)**: No datalink, IR / unguided munitions.
  - **10x10 Pairwise Protocol Maximization**:
    - Pairwise interactions between platforms evaluated dynamically across 10 standards (`USG-2/3 CEC`, `TTNT`, `Link 16`, `Link 11`, `IFDL`, `MADL`, `JSIDLS`, `HN-900`, `RuFortTvm`, `TKS-2/APD-518`).
    - Handled stealth intra-flight isolation (IFDL / MADL / APD-518) via formation leadership tracking (`ConditionalWeakTable<Aircraft, ObjectBase>`), requiring active gateway platforms (E-2D Hawkeye) for cross-flight sharing.
  - **Physics-Derived Datalink Reach**:
    - Replaced flat range caps with 4/3-Earth radar horizon physics (`getRadarHorizon`) bounded by instrumented datalink reach and mast/flight altitudes, supporting global reach for SATCOM uplinks (`eu_GPS_Receiver`).
  - **Contextual Attack Hover Telemetry (Zero Map Clutter)**:
    - Zero map clutter during normal map navigation (permanent contact tags `ContactInfoLine1..4` left 100% clean).
    - Datalink telemetry displayed strictly when Attack Hover is active in `AttackingState` (`UpdateContactMouseoverInfo`):
      - Tier 2 Cue Only: Yellow `<Run Foreground="#FFF176">Cued via Link 16 (Local radar lock required to fire)</Run><LineBreak/>`
      - Tier 1 Blind OTH: Cyan `<Run Foreground="#4FC3F7">CEC Track: {Consort} [{Protocol} | Tier 1]</Run><LineBreak/>`
      - Tier 1 Forward Pass: Green `<Run Foreground="#81C784">Forward Pass: {Consort} [{Radar}]</Run><LineBreak/>`
      - Local Shot: Clean (no tag).
    - Preserved vanilla attack cursor (`attackunit`) for Tier 2 Cue Only contacts so players can issue intercept orders without obstruction.
  - **Deliberate Tactical Handoff & Survivor Takeover**:
    - Standby CW illuminators (e.g. `SPG-62`) immediately promoted and energized on consort takeovers, resolving Unity frame delays and channel allocation aborts.
    - Recovered dead-reckoning missiles on stale datalink (`DL STALE`) when the shooting ship is destroyed, jammed, or enters radar EMCON, transferring guidance mid-course to healthy cooperators.
    - Intercepted `ExtendedGuidance.Runtime.Illuminator` to enforce real-world CEC Forward Pass (Mountain Top / NIFC-CA) and prevent ExtendedGuidance from forcefully illuminating with a distant shooter or a shooter in radar EMCON (`Emcon.Value == true`), ensuring forward consorts illuminate when closer to the target.
  - **HUD Missile Control Panel Telemetry**:
    - Upgraded datalink telemetry to include both contact ID and clean platform model/name (e.g. `From 1001 (DDG-51 Arleigh Burke) / 1.7 s` and `Illum: 1004 (CG-67 Shiloh)`).
    - Preserved native Sea Power formatting when ExtendedGuidance is inactive (`Link to [1005] E-2D VAW-113 [NIFC-CA / USG-3 | Tier 1]`).
  - **Autonomous Employment ("Engage Free" / "Weapons Free")**:
    - Unified execution pipeline ensures Tier 1 units autonomously engage remote tracks OTH while Tier 2 units hold fire until local radar horizon crossing.
    - Verified full compliance with Sea Power's positive identification ROE rules before autonomous missile release.

## [0.3.0] - 2026-11-07

### Compatibility
- Added native **Anchor Chain (`IAnchorChainMod` / `[ACPlugin]`)** Workshop entry point (`AnchorChainEntry`) so the mod loads directly from Steam Workshop (`3380210757`) and respects the in-game Sea Power Mod Manager checkbox, while retaining standalone `BepInEx/plugins` support.
- Added full runtime compatibility bridge (`EgBridge`) for Anchor Chain's **`ExtendedGuidance` (`euromod.extended-guidance` v0.10.27, Workshop ID `3784474738`)** with zero compile-time DLL dependency:
  - Dynamically detects `ExtendedGuidance` whether loaded before or after `CecPlugin.Awake()` (`AppDomain.AssemblyLoad` + live `MissileStatusApi.Active` check) and adapts automatically if toggled via Anchor Chain preferences.
  - Preserves `ExtendedGuidance` mid-course `DatalinkCarrier` (`eu_AEGIS_BL9`, `SYR-1`, etc.) and delayed time-shared terminal CW/IWI illumination (`Runtime.Illuminator`) when `ExtendedGuidance` is active, while retaining strict synthetic-datalink SARH channel enforcement when `ExtendedGuidance` is disabled.
- Added full runtime compatibility for **`Pacific 2027 - Dynamic Campaign` (Workshop ID `3820272150`)** with zero `.ini` overrides:
  - Added `CecCapability.NormalizeRadarKey` to transparently strip trailing `" (P2027)"` balance-fork sensor suffixes during doctrinal network, AWACS, multifunction radar, synthetic-datalink, pure-CW illuminator, and SARH family classification while preserving raw `_systemName` bindings for Sea Power's engine.
  - Added full CEC, AWACS, SARH family, and orphaned-ammo network mappings for `Pacific 2027` and allied submod platforms, sensors, and munitions (`Shmel-M`, `KJ-3000 AESA`, `Type 346/A/B`, `Type 382`, `LJQ-368 054B`, `LJG-XX-054B-S`, `LJG-318`, `SLC-14 search`, `SPS-550K`, `AN/MPQ-53`/`65`, `Top Dome`, `91N6E`, `5P-27 Furke`, `MR-760 Fregat`, `Podberezovik`, `rfn_3r90m`, `AN/APG-77(V)1`, `KF-21 AESA`, `B-21 AESA`, `J/APG-2`, `AN/APG-63(V)1`, `EL/M-2032`, `weeb_aesa_radar`, `KLJ-5 (Type 1475)`, `J-36 AESA`, and `jp_*` / `fork_*` munitions).

### Added
- **Hybrid CEC + `ExtendedGuidance` Cooperative Realism**:
  - Pre-launch OTH & EMCON gates bridged across `WeaponSystem.CanSearchSensorsSeeTarget`, `WeaponSystem.FCRDetectionRange`, `WeaponSystem.CheckTargetIsDetectableByFCR`, and `ExtendedGuidance.Runtime.PlanningLaunchVisibility` (`FcrAcquisitionAdapter`).
  - Shared taskforce `PlottingTable` radar measurements bridged into `ExtendedGuidance.Runtime.ReadNativeContact` so OTH, EMCON, and remote-guider launches receive realistic cooperative radar updates during initial INS cueing and mid-course flight.
  - Consort SARH illuminators (including deferred idle `Targeting` illuminators on non-EMCON consorts) synced to per-vessel `AmmunitionParameters._associatedSensors` and promoted via `HandoffPatch` when terminal illumination is due and own-ship illuminators are horizon-masked, saturated, in EMCON, or sunk.
  - Batch physics-tick `_launchPlatform` aliasing in `Missile.OnFixedUpdate` (`Priority.First` / `Priority.Last`) so `ExtendedGuidance.Runtime.Prepare` and `RefreshExternal` survive OTH, EMCON, and sunken-launcher scenarios across multi-missile salvos.

### Changed
- **Unified Guider-Only Bottom-Bar UI (`DatalinkUiPatch`)**:
  - Replaced `GoodConnection`-only postfix with `ObjectMissileControlViewModel.GetState` (`Priority.First`) + `ObjectState` setter hooks so the active guiding unit is shown across both vanilla Sea Power strings (`GoodConnection`, `BadConnection`, `LostConnection`) and `ExtendedGuidance` 0.25s telemetry rows (including terminal consort illuminator reservations).
  - Updated display format from `Launcher -> Guider` to show **only the active guider's name**, skipping redundant `PropertyChanged` events during 0.25s refreshes.

### Fixed
- Updated `RemoteEngagementPatch.CanGuideAmmo_Postfix` to preserve upstream `false` results (respecting `_isDatalinkGuidance` on non-MCC weapons and `_compatibleGuidanceSystems` restrictions) while filtering `true` results through `CecCapability.CanSensorGuideAmmo`.
- Preserved consort SARH illuminator entries across mixed ARH/SARH salvos (`SM-2` + `SM-6`) by inspecting full launcher/magazine guidance needs in `CecCapability.RefreshConsortRadars`.

## [0.2.0] - 2026-11-07

### Compatibility
- Updated for **Sea Power 0.8.7 (Build 261021 Public Release)**:
  - Migrated timers from `Time.time` (`float`) to `GameTime.missionElapsedTime` (`double`) to match 0.8.7's `WeaponSystem._lastSearchForSensorTime` and `Missile._lostGuidanceTime`.
  - Updated `AmmunitionParameters._midCourseCorrection` checks to use 0.8.7's `AllowsLauncherGuidance` extension instead of raw enum comparisons.
  - Updated `DatalinkUiPatch` to hook `SeapowerUI.ViewModels.ObjectMissileControlViewModel.GoodConnection` (replacing the removed `Missile.GetDataLinkInformation` method).
  - Removed obsolete `Assembly-CSharp` reference from `CecMod.csproj`.

### Added
- **4 Real-World Doctrinal CEC Networks**:
  - **US / Allied CEC & NIFC-CA** (Aegis Baselines, NTU, Flight III SPY-6, Australian CEAFAR, Japanese FCS-3A/OPY-1/2, E-2C/D Hawkeye, E-3, E-7A Wedgetail, F-35, F-22, F/A-18E/F, F-15C/EX).
  - **NATO / European PAAMS & APAR** (Horizon/FREMM EMPAR/Herakles, De Zeven Provinciën/Sachsen/Iver Huitfeldt APAR, Type 45 SAMPSON, Type 26 Artisan, Eurofighter/Rafale/Gripen, Erieye).
  - **Soviet / Russian Fort, Poliment & Zaslon** (Slava/Kirov S-300F Fort, Gorshkov Poliment, Shtil-1, A-50U, Ka-31, MiG-31BM, Su-35S, Su-57).
  - **Chinese PLA / PLAN "A-Shoot-B-Guide"** (Type 052C/052D/055 Type 346/A/B, Type 054A/054B, KJ-500, KJ-600, KJ-2000, J-20, J-16, J-15B/T, J-35).
- **Doctrinal SARH Illuminator Families**: Enforces realistic X/C-band CW vs. IWI vs. TVM compatibility so incompatible illuminators never cross-guide SARH missiles.
- **Engage-on-Remote / Launch-on-Remote (OTH & EMCON)** (`RemoteEngagementPatch`, `LaunchTimeCecPatch`):
  - Ships and aircraft can launch beyond their local mast radar horizon or while keeping their own air-search radars switched OFF (EMCON) when an allied AWACS or forward CEC consort tracks the target and provides FCR/datalink coverage.
  - Missiles spawned during OTH or EMCON engagements bind directly to the remote CEC/AWACS radar at launch without forcing local radars out of EMCON.
- **ARH SAM & Air-to-Air CEC Mid-Course Datalink Handoff**:
  - Added mid-course datalink handoff and AWACS/MFR guidance support for ARH+MCC SAMs (`SM-6`, `SM-2 Blk IIIC`, `ESSM Blk 2`, `Aster 15/30`, `CAMM`, `40N6`, `9M96`, `HHQ-9B`) and CEC-capable AAMs (`AIM-120D`, `AIM-260`, `AIM-174B`, `Meteor`, `R-33`/`R-37M`, `PL-15`/`PL-17`).

### Fixed
- Fixed two vanilla consort-guidance bugs in `Missile.CheckRadioConnection` where a guiding consort's own hull colliders blocked its guidance raycast and range/alignment checks evaluated the original `_launchPlatform` instead of the guiding unit.
- Prevented missiles actively guided by a live consort/AWACS from becoming unguidable orphans (`WeaponBase.IsUnguidableOrphan`) when their original launch platform is sunk.
- Added `CanSensorGuideAmmo` safeguard so synthetic datalink dummy sensors (such as Euromod's `eu_AEGIS_BL9` when `ExtendedGuidance.dll` is disabled) cannot bypass SARH illuminator channel limits.

## [0.1.0] - 2026-06-10

### Added
- Initial release with basic ship-to-ship consort radar injection (`LaunchTimeCecPatch`), mid-flight SARH/command handoff (`HandoffPatch`), and bottom-bar `Launcher -> Guider` UI indicator (`DatalinkUiPatch`).
