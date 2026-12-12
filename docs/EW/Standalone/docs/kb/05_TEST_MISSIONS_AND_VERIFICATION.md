# 05 — Per-Phase Test Missions & In-Game Verification (`SP_DynamicEW`)

> **Mandatory Standard for All Chats & Phases**: Every playable milestone (**Phases 1–5**) **must** include runnable Sea Power test mission `.ini` files stored in `G:\Project\DynamicEW\tests\missions\` and deployed to `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\`, paired with step-by-step test cases and PASS/FAIL criteria below.

---

## 1. Test Mission Authoring Standard

1. **Naming Convention**: `DynamicEW-P<Phase>-TC<Number>-<ShortTopic>.ini`
   - Example: `DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini`
2. **Dual Storage**:
   - Author the source mission in `G:\Project\DynamicEW\tests\missions\`.
   - Copy it to `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\` so it appears immediately in *Sea Power*'s **Missions → User Missions** menu.
3. **100%-Vanilla Baseline Units First**:
   - Baseline test cases **must** use 100%-Vanilla ships, aircraft, and weapons (`usn_cg_ticonderoga`, `usn_dd_spruance`, `usn_e-2c`, `usn_ea-6b`, `usaf_b-52g`, `wp_rkr_slava`, `wp_tu-16p`, `wp_tu-22m2`) so missions load cleanly regardless of Workshop load order.
   - Add clearly labeled Workshop-dependent missions only when testing Workshop-only systems (e.g., `AN/ALQ-249 NGJ`, `AN/SPY-6`, `SAMPSON`).
4. **Known Working Lambert Open-Water Frame**:
   - Use the South China Sea open-water projection (`MapCenterLatitude=10.39`, `MapCenterLongitude=111.96`, `LoadBackgroundData=False`) verified in `DynamicIR-TC*` and `DynamicRCS-TC*` missions.

---

## 2. Phase 1 Test Cases & Walkthroughs (Ready In-Game)

> **Prerequisite**: Enable **Sea Power Dynamic EW (Phase 1)** in *Sea Power*'s Mod Manager (`StreamingAssets\DynamicEwMod\`). Open the F10 debug overlay via `F10 → Dynamic EW` (Row 8 Col 1) or `Ctrl+Shift+F12`.

### P1-TC01 — Directional Jamming Corridor, Off-Axis Clarity, Era Contrast & Bottom-Bar Energy Strip
- **Mission File**: [DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P1-TC01-Corridor-OffAxis-CEC.ini`
- **Order of Battle**:
  - **Blue (Player)**: `usn_cg_ticonderoga` (`SPY-1A` PESA, steerable), `usn_dd_spruance` (`SPS-40`/`SPS-55` Cold War mechanical, fixed), `usn_e-2c` (off-axis East AEW/CEC consort).
  - **Red (Enemy)**: `wp_tu-16p` (`Buket_OECM` standoff jammer due North creating a `000°` corridor), `wp_tu-22m2` #1 (flying inside the North corridor behind the jammer), `wp_tu-22m2` #2 (flying `90°` off-axis from the West).
- **Step-by-Step Test**:
  1. Launch the mission and unpause for ~10–15 seconds until Red `Tu-16P` (`Buket_OECM`) starts jamming North-to-South.
  2. **Corridor vs. Off-Axis**: Select `Ticonderoga` and `Spruance` — confirm the North corridor (`Tu-22M2` #1 behind `Tu-16P`) suffers heavy detection loss while the West flanker (`Tu-22M2` #2 at `90°` off-axis) remains detected cleanly. If `CecMod` is active, confirm `E-2C` shares clean tracks into the network.
  3. **Era Contrast & Fixed-Dish Lockout**: Open **Radio Routine → `Electronic Warfare`** (opens the native **Unit Status → Electronic Warfare** tab).
     - Select `Spruance`: confirm its mechanical radars display `Mechanical Dish (Fixed)` and `Stealth` / `Burn-Through` buttons are disabled with lockout tooltips on hover.
     - Select `Ticonderoga`: confirm `AN/SPY-1A · Phased Array (PESA)` enables `[Stealth]` `[Balanced]` `[Burn-Through]`, shows live **Radar & Signature Impact** bars, and lets you switch `Wide Coverage` vs `Focused Band` (`Search` / `Fire Ctrl` / `Seekers`) with live band-power bars.
  4. **1-by-1 Burn-Through, Emitter Power Chips & Tactical Map EW Overlay**:
     - Click `Burn-Through` on `Ticonderoga` and confirm **Map Overlay: ON** (or press `Alt+E` / click the docked **`EW`** icon in the bottom-right bar). Confirm the tactical map shows the flank radar circle shrink (`-30%`), the amber Burn-Through wedge punch outward (`+34%`) toward the hostile jammer, and the dashed orange Enemy ESM Exposure Ring expand (`+50%`). Switching back to `Balanced` immediately removes the amber wedge; `Stealth` pulls the ring in (`-22%`) with a green dashed ESM ring.
     - Test the **Emitter Power** bar (`EMCON`, `Air`, `Surf`, and individual CIWS-filtered chips): confirm 1-click toggles update chips, `0 nm (Radar OFF)` bars, and map rings immediately even while paused (`x0`), and `EMCON` powers down both radars and jammers.
     - Group `Ticonderoga` + `Spruance` via Formation Manager (or test in a multi-ship formation) to verify the **Task Group** ship roster (ships only, mouse-wheel scrollable, `Group: EMCON/Stealth/Balanced/Burn`) and **`[Group]`** Map Overlay Scope.
  5. **F10 Diagnostics**: Press `Ctrl+Shift+F12` (or `F10 → Dynamic EW`) to verify live radar/jammer diagnostics in Window `8944`.
- **PASS Criteria**: Off-axis target detected while corridor is degraded; `Spruance` suffers noticeably more flank bleed & mainlobe loss than `Ticonderoga` and shows `[FIXED]`; `Ticonderoga` `BURN`/`LPI` buttons toggle cleanly with zero console errors or frame hitches.

### P1-TC02 — EMCON `IsOn.Value` SSJ Fix, Search Radar SSJ & Friendly Co-Band EMI
- **Mission File**: [DynamicEW-P1-TC02-EMCON-SSJ-And-FriendlyEMI.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P1-TC02-EMCON-SSJ-And-FriendlyEMI.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P1-TC02-EMCON-SSJ-And-FriendlyEMI.ini`
- **Order of Battle**:
  - **Blue (Player)**: `usn_cg_ticonderoga`, `usn_dd_spruance`, `usn_ea-6b` (`3x AN/ALQ-99` positioned ahead of Blue ships), `usaf_b-52g` (`B-52G_DECM` with `NoiseJamPower=5`).
  - **Red (Enemy)**: `wp_rkr_slava` (`Gurzuf` SSJ `NoiseJamPower=15`), `wp_tu-16p` (`Buket_OECM`).
- **Step-by-Step Test**:
  1. **Friendly Co-Band EMI (Live Even While Paused)**: Select `EA-6B`, turn its `AN/ALQ-99` offensive jammer **ON** aimed toward Blue ships. Select `Ticonderoga` / `Spruance` and confirm `Incoming Spectrum Picture` immediately shows an amber `EMI @ <bearing>` / `Friendly Interference: <source> -> <radar> (-<pct>%)` warning, the Tactical Map dents the radar ring along the `EA-6B` bearing, and `Ctrl+Shift+F12` lists live `EMI` telemetry (even at `x0` pause).
  2. **F10 EMI Toggle**: In `Ctrl+Shift+F12`, toggle `Friendly Co-Band EMI` **OFF** and confirm the EMI warning, map notch, and telemetry clear immediately; toggle it back **ON** (default).
  3. **EMCON Power-Switch (`IsOn.Value`) & Silent Standoff Jammer HOJ Fix**:
     - Enable F10 `©` (allow control of enemy units) or test directly on Blue `B-52G` (`B-52G_DECM` ON vs. OFF / EMCON) and Red `Slava` (`Gurzuf` ON vs. OFF).
     - Confirm that when a unit's self-screening jammer is **OFF** (EMCON), enemy `SearchRadar` detection range recovers immediately to unjammed baseline; when **ON**, `SearchRadar` suffers realistic $R^2$ self-screening burn-through reduction.
     - Fire an `SM-2MR` (`RIM-66C`) at an idle `Tu-16P` (before `Tu-16P` starts offensive jamming) and confirm it guides on `ILLUM` without false `HOJ | Jammer bearing`.
- **PASS Criteria**: Friendly Co-Band EMI triggers amber HUD + F10 warnings when ON and clears when toggled OFF; turning SSJ OFF immediately restores Search Radar detection range (fixing the vanilla always-on SSJ bug).

---

## 3. Phase 2 Test Cases & Walkthroughs (Ready In-Game)

> **Prerequisite**: Enable **Sea Power Dynamic EW (v0.2.0)** in *Sea Power*'s Mod Manager (`StreamingAssets\DynamicEwMod\`). Open the F10 debug overlay via `F10 → Dynamic EW` (Row 8 Col 1) or `Ctrl+Shift+F12` to watch live Terminal Missile EW, Chaff Synergy, Auto-DECM countdown, and (when *ExtendedGuidance* is loaded) `EG Hybrid Bridge: Active (Chaff=YES, HOJ=YES)` telemetry.

### P2-TC01 — Terminal RGPO Wide-Miss Steering, Continuous Burn-Through, Era Contrast & Chaff Synergy
- **Mission File**: [DynamicEW-P2-TC01-Terminal-RGPO-And-Chaff.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P2-TC01-Terminal-RGPO-And-Chaff.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P2-TC01-Terminal-RGPO-And-Chaff.ini`
- **Order of Battle (100% Vanilla)**:
  - **Blue (Player)** — Three side-by-side defending configurations (`WeaponStatus=Hold` so incoming missiles reach terminal EW range):
    - `usn_aoe_sacramento` (**Jamming Only**: `AN/SLQ-32` X/Ku-Band defensive ECM, **no chaff launchers**).
    - `usn_dd_spruance` (**Chaff Only**: `all_ship_chaff_late` Mk 36 SRBOC, **no ECM installed**; also carries `RGM-84C` Harpoon).
    - `usn_cg_ticonderoga` (**Jamming + Chaff Together**: `AN/SLQ-32` + `all_ship_chaff_late` Mk 36 SRBOC; also carries `RGM-84D` Harpoon).
    - `rn_ff_leander_batch2` (`MM38 Exocet` `EarlyMonopulse` shooter for player-fired era comparison) + `usn_e-2c` (AEW spotter for instant surface picture).
  - **Red (Enemy)** — Three seeker ECCM generations (`OverrideWeaponStatus=Hold`, all inside launch envelopes):
    - `wp_ptg_osa1` (`SS-N-2` P-15 Styx — Cold War **`ConicalScan`**, `X-Band`, `16.8 nmi` North).
    - `fr_super_etendard` (`AntiShipHeavy`, `AM39 Exocet` — **`EarlyMonopulse`**, `X-Band`, `24 nmi` NNW).
    - `wp_em_sovremenny` (`SS-N-22` / `SS-N-22B` Moskit — **`ModernMonopulse`**, `X-Band`, `Start_ECM` + chaff, `18.0 nmi` North).
    - `wp_rkr_slava` (`SS-N-12` P-500 Bazalt — **`ModernMonopulse`**, `X-Band`, `Gurzuf` + chaff, `34.8 nmi` North).
- **Step-by-Step Test**:
  1. Launch the mission, open `Ctrl+Shift+F12` (Window `8944`), and confirm the Phase 2 header shows `496` RF missiles loaded, all Phase 2 toggles enabled (`Terminal Overhaul`, `Chaff Synergy`, `Sloppy HOJ`, `Strict EMCON`), and (if *ExtendedGuidance* is active) `EG Hybrid Bridge: Active (Chaff=YES, HOJ=YES)`. Keep Blue SAMs/CIWS on **Hold**.
  2. **3-Way Defense Comparison & Wide-Miss Steering (No 3.0 nmi Sea-Dive)**: Enable F10 `©` (Control Enemy Units) and fire matching salvos of Cold War `SS-N-2` Styx (`Osa I`), `AM39 Exocet` (`Super Étendard`), and modern `SS-N-22` (`Sovremenny`) / `SS-N-12` (`Slava`) at:
     - **(a) `Sacramento` (Jamming Only)**: Inside `~4.8 nmi`, confirm active `AN/SLQ-32` continuously walks the range/angle gate — fooled anti-ship missiles (both Vanilla and *ExtendedGuidance*) **veer horizontally wide past the ship (`~215–440 m` lateral miss) and fly straight past without turning back or plunging vertically into the sea at `3.0 nmi`**. Expected solo rates across real flight time: `Styx ~74%`, `Exocet ~43%`, `Harpoon ~20%`, supersonic `SS-N-22 ~8%`.
     - **(b) `Spruance` (Chaff Only)**: Confirm Mk 36 SRBOC chaff alone (untouched baseline `1.0x` in EG) seduces Cold War `Styx` reliably while modern `SS-N-22` / `SS-N-12` resist unassisted chaff much better.
     - **(c) `Ticonderoga` (Jamming + Chaff Together)**: Confirm active `AN/SLQ-32` gate-walking synergistically boosts chaff seduction (in both Vanilla and *ExtendedGuidance*'s 3D chaff solver, boosting effective chaff RCS `~3.3x` / Nulka `~4.2x` and tightening cell spread), pulling modern `SS-N-22` / `SS-N-12` onto chaff clouds noticeably more often than `Spruance` (Chaff Only) or `Sacramento` (Jamming Only).
  3. **Era Separation (Symmetrical Player vs. AI)**: Fire Blue's `MM38 Exocet` (`Leander`) and `RGM-84D Harpoon` (`Ticonderoga`) at Red's `Sovremenny` (`Start_ECM` + chaff) and `Slava` (`Gurzuf` + chaff). Confirm AI ships apply identical continuous burn-through, wide-miss steering, and chaff seduction synergy, and `RGM-84D` (`ModernMonopulse`) penetrates markedly better than `MM38` (`EarlyMonopulse`).
- **PASS Criteria**: Zero missiles nose-dive straight into the ocean at `3.0 nmi`; soft-killed ASMs (Vanilla or *ExtendedGuidance*) pass cleanly wide of the hull and keep flying away without orbiting back; `Jamming + Chaff` outperforms either alone; Cold War `Styx` (`ConicalScan`) is fooled far more easily than `Exocet` (`EarlyMonopulse`) and `Harpoon`/`Moskit`/`Bazalt` (`ModernMonopulse`); live `SoftKills (EG:N)` and `ChaffSyn` counters increment cleanly in `Ctrl+Shift+F12` with zero frame hitches.

### P2-TC02 — Sloppy HOJ Fallback, Strict EMCON, Defensive Auto-Shutoff & IR Seeker Isolation
- **Mission File**: [DynamicEW-P2-TC02-SloppyHOJ-And-IR-Isolation.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P2-TC02-SloppyHOJ-And-IR-Isolation.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P2-TC02-SloppyHOJ-And-IR-Isolation.ini`
- **Order of Battle (100% Vanilla)**:
  - **Blue (Player)**:
    - `usn_cg_ticonderoga` (`SM-2MR` SARH+HOJ, `RGM-84D` ARH+HOJ, `AN/SLQ-32` defensive ECM).
    - `knm_ffg_oslo` (`Penguin Mk 2` pure **IR-guided** anti-ship missile, `15.0 nmi` South of `Slava`).
    - `usn_f-14a` (`AirToAirIntercept`: `AIM-54A` ARH+HOJ, `AIM-7M`, `AIM-9M` IR, `AircraftDECM_Med`).
    - `usaf_f-15c` (`AirToAir`: `AircraftDECM_Late`, `AIM-9M` IR, `AIM-7M`, starts `RadarsActive=False`, `16.2 nmi` South of `Slava`).
    - `usn_fa-18a` (`AirToAir`: `AircraftDECM_Late`, `6x AIM-9M` IR, starts `RadarsActive=False`, `7.2 nmi` South of `Tu-22M2`).
  - **Red (Enemy)**:
    - `wp_tu-16p` (`Buket_OECM` offensive/universal jammer, `33 nmi` North — primary air HOJ target).
    - `wp_rkr_slava` (`Gurzuf` SSJ + `SA-N-6` SAMs, `27.6 nmi` NNE — surface HOJ target & SAM threat to `F-15C`).
    - `wp_em_sovremenny` (`Start_ECM`, `SS-N-22` ASMs, `SA-N-7` SAMs — RF threat to `Ticonderoga` & `F/A-18A`).
    - `wp_tu-22m2` (`AircraftDECM_Late` RF jammer, `7.2 nmi` North of `F/A-18A` — air IR isolation target).
- **Step-by-Step Test**:
  1. **Sloppy HOJ Fallback (Air & Surface)**: Enable F10 `©`, switch Red `Tu-16P` (`Buket_OECM`) offensive jamming ON toward Blue and `Slava` (`Gurzuf`) ON. Fire Blue `SM-2MR` (`Ticonderoga`) and `AIM-54A` (`F-14A`) at `Tu-16P`, and `RGM-84D` (`Ticonderoga`) at `Slava`. Confirm missiles forced onto passive HOJ guidance weave noticeably (sloppy bearing-only wander) and miss far more often than clean radar-guided shots (so neither player nor AI needs to micro-toggle jammers OFF during big air battles).
  2. **Strict EMCON (Zero Auto-Break)**: Put Blue `F-15C` (and/or `Ticonderoga`) into **EMCON** via the `Electronic Warfare` tab (`EMCON` button). Fire Red `SA-N-6` from `Slava` at `F-15C` (or `SS-N-22` from `Sovremenny` at `Ticonderoga`). Confirm the unit's defensive jammer (`AircraftDECM_Late` / `AN/SLQ-32`) stays **strictly OFF** and never breaks EMCON.
  3. **Defensive ECM Auto-Trigger & `6.0s` Auto-Shutoff**: Take `F-15C` (or `F/A-18A` / `Ticonderoga`) **out of EMCON** (with defensive ECM initially OFF). Fire a Red RF missile (`SA-N-6` / `SA-N-7` / `SS-N-22`) at it. Confirm:
     - Defensive ECM automatically switches **ON** as the RF missile closes in.
     - Watch `Ctrl+Shift+F12` (`Auto-DECM` telemetry): once the incoming RF missile misses, is destroyed, or loses track, a `6.0s` countdown runs and defensive ECM **automatically shuts back OFF**.
  4. **Strict IR Seeker Isolation (`SP_DynamicIR` Untouched)**:
     - **Air-to-Air IR**: Order `F/A-18A` to fire `AIM-9M` Sidewinders at `Tu-22M2` (with `AircraftDECM_Late` active). Confirm `AIM-9M` tracks cleanly on IR and is 100% unaffected by Phase 2 RF jamming or RF chaff synergy (only flares / `SP_DynamicIR` apply).
     - **Anti-Ship IR**: Order `KNM Oslo` to fire `Penguin Mk 2` (`knm_penguin_mk2`) at `Slava` while `Gurzuf` RF jamming is blasting. Confirm `Penguin` tracks cleanly on IR with zero Phase 2 RF interference and zero entries in `Ctrl+Shift+F12` Terminal RF telemetry.
- **PASS Criteria**: HOJ shots weave visibly and exhibit reduced hit rate; units in EMCON never auto-trigger defensive ECM; non-EMCON units auto-trigger defensive ECM under RF missile attack and auto-shutoff `~6.0s` after the threat clears; `AIM-9M` and `Penguin Mk 2` IR missiles operate with zero RF EW interference (both standalone and alongside `SP_DynamicIR`).

---

## 4. Phase 3 Test Cases & Walkthroughs (Ready In-Game)

> **Prerequisite**: Enable **Sea Power Dynamic EW (v0.4.0)** in *Sea Power*'s Mod Manager (`StreamingAssets\DynamicEwMod\`). Open the F10 debug overlay via `F10 → Dynamic EW` (Row 8 Col 1) or `Ctrl+Shift+F12`, and enable the Tactical Map EW Overlay (`Alt+E` or bottom-right `EW` button).

---

## 5. Phase 4 Test Case & Walkthrough (Ready In-Game)

### P4-TC01 — Datalink Tiers (`Tier 2` vs `Tier 3`), `CecMod` Synergy, Multi-Pod ESM & Strobe Triangulation
- **Mission File**: [DynamicEW-P4-TC01-DatalinkTiers-And-Triangulation.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P4-TC01-DatalinkTiers-And-Triangulation.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P4-TC01-DatalinkTiers-And-Triangulation.ini`
- **Order of Battle (100% Vanilla)**:
  - **Blue (Player)**:
    - `usn_cg_ticonderoga` (SW station, **Tier 2** `WesternJoint` Link 16/11 + `SM-2MR` `Datalink` + `AN/SLQ-32_ESM`, `WeaponStatus=Hold`).
    - `usn_cg_bunker_hill` (SE station, `~44 nmi` East of `Ticonderoga`, **Tier 2** `WesternJoint` Link 16/11 + `RIM-66H` `Datalink` + `AN/SLQ-32_ESM`, `WeaponStatus=Hold`).
    - `usn_clg_oklahoma_city` (South-Center, **Tier 3** `WesternJoint` Link 11 + **`RIM-8J` Talos (`RadioCommand`)** + `SPG-49` + ESM, `WeaponStatus=Hold`).
    - `usn_e-2c` (`AEW`, East flank `~68 nmi` East-Northeast of cruisers, wide cross-bearing baseline + ESM).
    - `usn_ea-6b` (`3x AN/ALQ-99` LoadoutVariant=`EW`, Center advancing North toward `Udaloy` / `Slava`).
  - **Red (Enemy)**:
    - `wp_tu-16p` (`Buket_OECM`, North standoff jammer `~41 nmi` North of Blue cruisers, closing toward `~24 nmi`).
    - `wp_bpk_udaloy` (`Variant1`, **Tier 3** `RuNavalTactical` + `SA-N-9` **`RadioCommand`**, `~16 nmi` NNW of `EA-6B`, `OverrideWeaponStatus=Free`).
    - `wp_rkr_slava` (`Variant1`, **Tier 2** `RuFortTvm` + `SA-N-6` **`Datalink`**, `~25 nmi` NNE of `EA-6B`, `OverrideWeaponStatus=Free`).
- **Step-by-Step Test**:
  1. **Verify Phase 4 Initialization (`Ctrl+Shift+F12`)**: Open Window `8944` and confirm header shows `CEC: ON` (if `CecMod` is loaded; `OFF (Fallback)` works too), `DL-Drops`, `PeerJam`, `TriFixes`, and all three Phase 4 toggles (`Datalink Jamming`, `Strobe Triangulation`, `Triangulation Strobe Rays`) enabled.
  2. **Networked Strobe Triangulation (Cross-Bearing Map Track)**: Enable F10 `©` (or wait for Red `Tu-16P` `Buket_OECM` to radiate South toward Blue) and enable Tactical Map EW Overlay (`Alt+E`). Confirm:
     - Dashed amber triangulation strobe rays (`Triangulation Strobe Rays`) radiate from `Ticonderoga`, `Bunker Hill`, `Oklahoma City`, and `E-2C` onto `Tu-16P`.
     - Blue `PlottingTable` displays a native fuzzy **error-ellipse track** on `Tu-16P` (`TriFixes >= 1` in `Ctrl+Shift+F12`), tightening cleanly when wide East-flank `E-2C` / `Bunker Hill` strokes combine with `Ticonderoga`, without ever crisp-pinning to a solid radar lock.
  3. **Tier 3 vs. Tier 2 Uplink Jamming (Two-Way Symmetry)**:
     - **Blue `EA-6B` vs. Red SAMs**: Order `EA-6B` to jam North toward `Udaloy` & `Slava`. Confirm in `Ctrl+Shift+F12` (`Phase 4 Datalink & Triangulation`) that `Udaloy`'s **Tier 3** `SA-N-9` (`RadioCommand`) accumulates uplink jam drops quickly under `AN/ALQ-99`, while `Slava`'s **Tier 2** `SA-N-6` (`Datalink`, FHSS) resists standoff jamming much better unless closed down tightly or put under `SURGE`.
     - **Blue SAMs vs. Red `Tu-16P`**: While `Tu-16P` (`Buket_OECM`) jams South, fire `RIM-8J` Talos (**Tier 3** `RadioCommand` from `Oklahoma City`) vs. `RIM-66C`/`RIM-66H` (**Tier 2** `Datalink` from `Ticonderoga` / `Bunker Hill`) at `Tu-16P`. Confirm Tier 3 `RIM-8J` suffers noticeable command-link drops while Tier 2 `SM-2MR` holds guidance smoothly.
  4. **Multi-Pod ESM Parity (`EsmVisibilityPatch`)**: Switch `EA-6B` between `Wide Coverage` and `Focused Band` (`Auto`) and toggle `SURGE`; confirm Red ESM detection range / telemetry updates symmetrically with directional corridor stacking.
- **PASS Criteria**: Fuzzy triangulated track converges cleanly across `2+` networked receivers with wide cross-angles and clears cleanly if strobe triangulation is toggled off; Tier 3 (`RadioCommand`/Link 11) uplinks break significantly earlier under co-band jamming than Tier 2 (`Link16`/`RuFortTvm`); `EA-6B` `Wide`/`Focused`/`Surge` changes reflect on enemy ESM; zero frame hitches or console exceptions.

### P4-TC02 — Modern `Tier 1` USG-2 CEC vs. `Tier 2` Link 16, `Tier 3` Link 11 & `NGJ` Backlobe Cleanliness
- **Required Workshop Mods**: *US Naval Aviation* (`3737267013`), *Euromod - Modern US Navy* (`339033xxxx`), and *PLAN Pack* (`3775128499`)
- **Mission File**: [DynamicEW-P4-TC02-Modern-CEC-Vs-Link16.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P4-TC02-Modern-CEC-Vs-Link16.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P4-TC02-Modern-CEC-Vs-Link16.ini`
- **Order of Battle (Workshop Modern)**:
  - **Blue (Player)**:
    - `usn_ddg_burke_f2a_108` (`Variant1`, **Tier 1 `USG-2 CEC`** + `SPY-1D(V)` AESA).
    - `usn_cg_bunker_hill_vls_2014` (`Variant1`, **Tier 1 `USG-2 CEC`** + `SPY-1B(V)`).
    - `usn_cg_ticonderoga` (`Variant1`, **Tier 2 `Link 16`** + `SPY-1A` / `SPS-49`).
    - `usn_clg_oklahoma_city` (`Variant1`, **Tier 3 `Link 11`** + `RIM-8J`).
    - `usn_e-2d` (`Recon`, **Tier 1 `USG-2 CEC`** + `AN/APY-9` AESA, East flank).
    - `usn_ea-18g_2020` (`Default`, `AN/ALQ-249` NGJ-MB).
  - **Red (Enemy)**:
    - `usn_ea-18g_2020` (`Default`, `75 kW` `AN/ALQ-249` NGJ-MB standoff jammer aimed South).
    - `plan_type_055_2020` & `plan_type_052d_p3` (`Tier 1 JSIDLS`).
- **Step-by-Step Test**:
  1. **Verify Modern Clean Rear/Flank EMI**: Order Blue `EA-18G 2020` (`AN/ALQ-249`) to jam North toward `Type 055` / `Type 052D`. Open `Unit Status → Electronic Warfare` on `E-2D` (`AN/APY-9`) and `Arleigh Burke` (`SPY-1D(V)`): confirm **`Friendly Interference: None`** (`0%` EMI) behind and abeam the `EA-18G`.
  2. **Verify `Tier 1` CEC vs. `Tier 2` Link 16 vs. `Tier 3` Link 11 Under `75 kW` `NGJ` Jamming**: Enable F10 `©` (or let Red `EA-18G 2020` jam South toward Blue ships):
     - Open `Electronic Warfare` on `Oklahoma City` (**Tier 3** Link 11) and `Ticonderoga` (**Tier 2** Link 16): confirm `Incoming Spectrum Picture` shows `Datalink / CEC: JAMMED — X/Y peer link(s) disrupted` (omnidirectional Link 11/16 crushed under `75 kW` NGJ).
     - Open `Electronic Warfare` on `Arleigh Burke` / `Bunker Hill` / `E-2D` (**Tier 1** `USG-2 CEC`): confirm directional `USG-2 CEC` links stay **`Clear`** (`Load < 0.05`) and continue sharing cooperative tracks cleanly.
- **PASS Criteria**: `E-2D` and `Arleigh Burke` show `0%` Friendly EMI behind Blue `EA-18G`; under Red `NGJ`, `Ticonderoga` (Link 16) and `Oklahoma City` (Link 11) report jammed peer links in `Electronic Warfare` and `Ctrl+Shift+F12` while `Burke` ↔ `Bunker Hill` ↔ `E-2D` (`USG-2 CEC`) stay clear.

---

## 6. Phase 5 Test Cases & Walkthroughs (Ready In-Game)

### P5-TC01 — Airborne EW Power (RAT, Fuel, Bus, Alt Cooling, Quick-Roster), 3D Cones, 2D-vs-3D & Salvo Saturation (100% Vanilla)
- **Mission File**: [DynamicEW-P5-TC01-AirbornePower-And-3DJamming.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P5-TC01-AirbornePower-And-3DJamming.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P5-TC01-AirbornePower-And-3DJamming.ini`
- **Order of Battle (100% Vanilla)**:
  - **Blue (Player)**:
    - `usn_ea-6b` #1 (`EW`, `30,000 ft` directly over `Ticonderoga`, `RadarsActive=False`).
    - `usn_ea-6b` #2 (`EW`, `2,000 ft`, slow loiter `Telegraph=1` for RAT sag & low-alt heat).
    - `usn_eka-3b` (`HeavyApuBus` + internal generator `AN/ALT-28` offensive ECM).
    - `usn_cg_ticonderoga` (`SPY-1A` 3D PESA + `SPS-49` 2D + `AN/SLQ-32` 2-ch DECM, `WeaponStatus=Hold`).
    - `usn_dd_spruance` (`SPS-40` 2D fan, `WeaponStatus=Hold`).
    - `usn_e-2c` (AEW spotter).
  - **Red (Enemy)**:
    - `wp_tu-16p` (`Buket_OECM`, `32,000 ft` jamming South).
    - `wp_rkr_slava`, `wp_em_sovremenny`, `wp_bpk_udaloy`, and `2x wp_ptg_osa1` (8-missile `SS-N-2` saturation salvo vs. `Ticonderoga`).
- **Step-by-Step Test**:
  1. **Airborne Quick-Roster, RAT Speed, Fuel & Shared Bus**: Select `EA-6B` #1 (`30,000 ft`), open `Unit Status → Electronic Warfare`. Use the **Airborne EW Quick-Roster** at the top to switch between `EA-6B` #1 (`Squadron1`), `EA-6B` #2 (`Squadron2`, `2,000 ft` slow), and `EKA-3B` (internal generator `AN/ALT-28` — DECM-only/AEW aircraft like `E-2C` are filtered out). Order `EA-6B` #1, `EA-6B` #2, and `EKA-3B` to jam `Slava`, compare `RAT %` (`100%` vs sagged vs `EKA-3B` `100%`), `Alt Cool` (`+25%` vs `-10%`), `Eco Loiter` vs `SURGE` live fuel range ring & `Flight time` updates, and confirm `EA-6B`'s `Burn-Through` button is capped while jamming (`Shared Electrical Bus`), while `Quiet Bus` activates when nose radar is OFF.
  2. **Overhead Cone of Silence & 3D Friendly EMI**: Fly `EA-6B` #1 (`30,000 ft`) directly over `Ticonderoga` while jamming North: confirm `Ticonderoga` shows `Friendly Interference: None` (`0%` overhead EMI, zero rear-sector or belly leak).
  3. **Airframe Bank / Wing Masking**: Turn `EA-6B` #1 (`30,000 ft`) into a sharp `> 45°` turn while jamming North: watch `Wings Lvl (100%)` switch to `Bank XX° (MASKED -X.X dB · Y%)` in `Unit Status → Electronic Warfare` while the map jammer cone contracts and recovers to `100%` once wings level out.
  4. **2D Fan vs. 3D Pencil Look-Under & Cold War Tube Surge**: Use F10 `©` to order Red `Tu-16P` (`32,000 ft`) to jam South toward Blue ships, then compare `Spruance` (`SPS-40 · 2D Fan 30°`) vs. `Ticonderoga` (`SPY-1A · 3D Pencil 3.5°`): look at `Incoming Spectrum Picture` (`Jam-Alt (X°) Loss` vs `Sea-Level Look-Under: -Y% (3D Pencil Clear)` vs `(2D Fan Blinded)`). Also compare `EKA-3B` (`Tube Barrage (~30s Surge)`) vs `EA-6B` (`Spot (~45s Surge)`) on `Thermal Load (~30s)` vs `(~45s)`.
  5. **DECM Salvo Saturation**: On `Ticonderoga`, check the right column under `JAMMER POWER SPLIT` → `DECM Mode: AN/SLQ-32(V3)` → `DECM Channels: 0 / 2 (Ready)`. Enable F10 `©` and fire an 8-missile `SS-N-2` salvo from both `Osa I` boats at `Ticonderoga`: confirm `DECM Channels: 8 / 2 (SATURATED)` turns amber in `Electronic Warfare` (and appears in F10 Window `8944`).
- **PASS Criteria**: RAT/fuel/alt-cooling/bus telemetry updates cleanly; zero overhead Friendly EMI; 3D radar looks under high-alt jammer; 8-missile salvo triggers `SATURATED`; zero frame hitches.

### P5-TC02 — Modern `MultiBeamAESA` 3-Beam Splitting, `N > 3` Saturation & 3D Look-Under (Workshop Modern)
- **Required Workshop Mods**: *US Naval Aviation* (`3737267013`), *Euromod - Modern US Navy* (`339033xxxx`), *PLAN Pack* (`3775128499`)
- **Mission File**: [DynamicEW-P5-TC02-Modern-MultiBeamAESA-And-3DLookUnder.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P5-TC02-Modern-MultiBeamAESA-And-3DLookUnder.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P5-TC02-Modern-MultiBeamAESA-And-3DLookUnder.ini`
- **Step-by-Step Test**:
  1. Order Blue `EA-18G 2020` (`AN/ALQ-249`) to jam `Type 055` North with `Auto Split`: confirm `Active Beams: 3/3 (68% reach) — SATURATED (1 Threat(s) Uncovered)` and 3 distinct beams on `EwMapOverlayManager` (`Alt+E`).
  2. Switch `EA-18G 2020` to `Full Corridor`: confirm beams collapse to `1/3 (100% reach)` and 1 full-length beam on the map.
  3. Compare `Burke` (`SPY-6` 3D AESA) vs. `Ticonderoga` (`SPY-1A` PESA) `Burn-Through` flank/ESM penalties and `AN/ALQ-249` GaN (`~65s`) vs. `AN/ALQ-99` (`~45s`) Surge endurance.
  4. Click **`3D Profile`** beside `Map Overlay: ON` on `EA-18G 2020` and `Ticonderoga` to inspect the pop-out side-view elevation window (3-beam split, Escort Bubble, Cone of Silence, and `3D Pencil` sea-level look-under).
- **PASS Criteria**: `Auto Split` forms 3 beams and flags the 4th bearing as uncovered; `Full Corridor` collapses cleanly to 1 beam; AESA pays lower Burn-Through flank/ESM cost than PESA.

### `v0.5.1` Hotfix Verification Checklist — ARM Flight & *ExtendedGuidance*-Disabled Fallback
- **Scenario A (*ExtendedGuidance* installed via Keel/ACPack, disabled in `submods.ini`)**:
  1. Launch *Sea Power* with `ExtendedGuidance.dll` present in `AppDomain` but disabled in `submods.ini`, open F10 → `SP_DynamicEW` (`Ctrl+Shift+F12`), and confirm `EG Hybrid Bridge` displays `Disabled (DLL Loaded)`.
  2. Fire `usn_agm-88g` (AARGM-ER) and `usn_agm-88e` (AARGM) from `EA-18G` / `F/A-18` against a radiating target (both with enemy jamming ON and OFF).
  3. **PASS Criteria**: Missiles accelerate and fly normally without freezing in mid-air; zero `NullReferenceException` entries in `BepInEx\LogOutput.log`; fire-control launch range is not degraded or blocked with `"Jammed"`.
- **Scenario B (*ExtendedGuidance* enabled)**:
  1. Enable *ExtendedGuidance*, confirm Window `8944` shows `Active (...)`, and re-fire `usn_agm-88g` / `usn_agm-88e` at a ship/SAM with Defensive ECM ON (and test `usn_agm-88e` against a dark/EMCON ship popping chaff).
  2. **PASS Criteria**: Clean launch and passive/dual-mode ARM terminal flight with zero Sloppy HOJ wander, zero mid-air freeze, zero `SOFT-KILL (WIDE MISS)` RGPO wide-miss steering, and zero jammer-boosted chaff spoofs against `usn_agm-88e` (while native chaff still works if the target goes dark).

---

## 7. Planned Test Mission Blueprint (Phase 6)

Future chats implementing Phase 6 **must** create and deploy:

| Phase | Planned Mission Filename(s) | Core Behaviors to Verify In-Game |
|---|---|---|
| **Phase 6** | `DynamicEW-P6-TC01-Racetrack-And-ShotCaller.ini` | Staggered `EA-18G` last-waypoint racetrack (`Tight`/`Standard`/`Wide`), 1-click `Racetrack Orbit`, Air/Ship Shot Caller + `MANUAL` override + `Return to Shot Caller`, ship backlobe EMI mitigation |

### P3-TC01 — Escort Cover Bubble (`_coverRange`), Smart Multi-Pod Focusing & Jammer Surge Cooldown
- **Mission File**: [DynamicEW-P3-TC01-EscortBubble-And-SurgeCooldown.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P3-TC01-EscortBubble-And-SurgeCooldown.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P3-TC01-EscortBubble-And-SurgeCooldown.ini`
- **Order of Battle (100% Vanilla)**:
  - **Blue (Player)**:
    - `usn_ea-6b` (`3x AN/ALQ-99`, `8.0 nm` escort bubble, `WeaponStatus=Hold`, `RadarsActive=False`).
    - `usn_fa-18a` #1 (**Inside Escort Corridor**, `~0.95 nm` ahead/NE of `EA-6B` in tight formation along the North jamming radial, inside both `< 1.2 nm` mainlobe tolerance and the `8.0 nm` bubble).
    - `usn_fa-18a` #2 (**Outside Straggler**, `~14.6 nm` West of `EA-6B` at equal range from `Slava`, flying North outside both the `8.0 nm` bubble and the NE secondary pod).
    - `usn_e-2c` (AEW spotter in the rear for instant surface picture).
  - **Red (Enemy)**:
    - `wp_rkr_slava` (Primary SAM cruiser due North with `Top_Pair`/`Top_Steer`/`Top_Dome`, `OverrideWeaponStatus=Free`).
    - `wp_em_sovremenny` (Secondary SAM destroyer offset `~36°` Northeast with `Top_Plate`/`Front_Dome`, `OverrideWeaponStatus=Free`).
- **Step-by-Step Test**:
  1. **Activate Jamming & Verify Escort Bubble**: Select `EA-6B`, issue a manual **Jam** order aimed North at Red `Slava`. Confirm on the Tactical Map (`Alt+E`):
     - `EA-6B` draws its purple primary jammer beam North **plus** a dashed cyan **`8.0 nm` Escort Bubble** enclosing `F/A-18A` #1 while `F/A-18A` #2 remains outside.
     - Open **Radio Routine → `Electronic Warfare`** on `EA-6B`: confirm `Pods: 3/3 active (2 Corridor · 1 Auto-Secondary)`, `Escort Bubble: 8.0 nm (Screening 1 friendly)`, and `Active Threat Bands` listing active Red radar bands.
  2. **Inside-Bubble Screening vs. Straggler**: Unpause and observe Red `Slava` (`SA-N-6`) and `Sovremenny` (`SA-N-7`). Confirm outside straggler `F/A-18A` #2 is detected and engaged markedly earlier than `F/A-18A` #1 inside the `EA-6B`'s `8.0 nm` bubble.
  3. **Smart Multi-Pod Secondary Bearing**: Confirm on the Tactical Map and in `Ctrl+Shift+F12` (`Live Phase 3 Escort & Surge`) that `EA-6B` automatically steers a spare `AN/ALQ-99` pod onto Red `Sovremenny` (the off-axis Northeast SAM threat) without breaking the primary North corridor.
  4. **Jammer Surge (~45s) & Automatic Cooldown**: Switch `EA-6B` to `Focused Band` (`Auto`) and click **`SURGE: OFF`** → **`SURGING!`** in the `Electronic Warfare` tab:
     - Confirm the beam turns amber-orange on the Tactical Map, thermal load climbs toward `100%` over `~45s`, and then automatically trips into **`COOLING`** (`70%` throttle) until heat drops to `<= 35%` (`~23s`), then recovers cleanly.
- **PASS Criteria**: Inside-bubble `F/A-18A` #1 is screened far longer than straggler #2; `EA-6B` automatically allocates spare pod to `Sovremenny` and senses live threat bands in `Auto`; `SURGE` boosts power for `~45s`, auto-cools at `100%` heat, and recovers at `<= 35%` with zero console errors or frame hitches.

### P3-TC02 — Modern AESA (`Type 055` / `Type 052D`) vs. `EA-18G` (`AN/ALQ-249` NGJ-MB & `AN/ALQ-99`)
- **Required Workshop Mods**: *US Naval Aviation* (`3737267013`) and *PLAN Pack* (`3775128499`)
- **Mission File**: [DynamicEW-P3-TC02-Modern-AESA-And-NGJ.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P3-TC02-Modern-AESA-And-NGJ.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P3-TC02-Modern-AESA-And-NGJ.ini`
- **Order of Battle (Workshop Modern)**:
  - **Blue (Player)**:
    - `usn_ea-18g_2020` (`AN/ALQ-249` NGJ-MB, `75 kW` AESA jammer, `12.0 nm` escort bubble, `WeaponStatus=Hold`, `RadarsActive=False`).
    - `usn_fa-18e_blk3` #1 (**Inside Escort Corridor**, `~0.95 nm` ahead of `EA-18G 2020` in tight formation along the North jamming radial).
    - `usn_fa-18e_blk3` #2 (**Outside Straggler**, `~16 nm` West, outside the `12.0 nm` bubble and off-axis from `Type 055`).
    - `usn_e-2d` (`AN/APY-9` AEW spotter in the rear for instant surface picture).
    - `usn_ea-18g` (`2x AN/ALQ-99` legacy pods for side-by-side multi-pod split & NGJ-vs-ALQ-99 comparison).
  - **Red (Enemy)**:
    - `plan_type_055_2020` (`LJG-346A` AESA + `HHQ-9B`, `OverrideWeaponStatus=Free`).
    - `plan_type_052d_p3` (`LJG-346A` AESA + `HHQ-9B`, offset `~35°` NE, `OverrideWeaponStatus=Free`).
- **What to Verify**:
  1. Order `EA-18G 2020` (`AN/ALQ-249`) to jam `Type 055` North: verify its `12.0 nm` cyan escort bubble and much stronger compression of `Type 055`'s `LJG-346A` AESA compared to legacy `AN/ALQ-99` (`EA-18G`).
  2. Unlike `Slava` (whose mechanical `Top_Pair` search radar went blind), `Type 055`'s `LJG-346A` AESA searches and tracks on the same phased array—so it burns through earlier at realistic AESA ranges (`~17 nm` vs `NGJ-MB`, `~36 nm` vs `ALQ-99`), and `F/A-18E` straggler #2 outside the corridor/mainlobe is picked off immediately via AESA `-42/-54 dB` sidelobe rejection.
  3. Order `EA-18G` (`2x AN/ALQ-99`) to jam `Type 055` to see its 2nd pod split dashed magenta onto `Type 052D` Northeast, and test `SURGE` (`~45s` overdrive → automatic `COOLING` at `100%` → recovery at `<= 35%`).

---

## 6. Phase 6 Test Case (`P6-TC01`)

### P6-TC01 — Configurable Last-Waypoint Racetrack Orbit, AI EW Standoff & Cooperative Shot Caller
- **Mission File**: [DynamicEW-P6-TC01-Racetrack-And-ShotCaller.ini](file:///G:/Project/DynamicEW/tests/missions/DynamicEW-P6-TC01-Racetrack-And-ShotCaller.ini)
- **Deployed Path**: `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P6-TC01-Racetrack-And-ShotCaller.ini`
- **Order of Battle (100% Vanilla)**:
  - **Blue (Player)**:
    - `usn_cg_ticonderoga` + `usn_dd_spruance` (closely spaced surface group for Ship Shot Caller & Backlobe EMI / `EW !` testing).
    - `usn_ea-6b` #1 & #2 (`Squadron1`, `EW`, for 2-ship `Trail` vs. `Counter-Rotate` racetrack & Air Shot Caller testing).
    - `usn_eka-3b` (`LoadoutVariant=Empty`, unarmed tanker/support aircraft verifying `Racetrack Orbit` right-click & EW tab availability on unarmed aircraft).
    - `usn_e-2c` (`AEW`, verifying vanilla AEW compatibility) + `usn_ea-6b` #3 (`Squadron4`, solo EW escort).
  - **Red (Enemy)**:
    - `wp_rkr_slava`, `wp_em_sovremenny`, `wp_bpk_udaloy` (spread surface targets for Air Shot Caller multi-threat deconfliction).
    - `wp_tu-16p` (`Buket_OECM`, verifying symmetrical Enemy AI EW standoff racetrack replacing circular `JammerHold`).
- **Step-by-Step Test**:
  1. Right-click `EA-6B` #1 (or open `Unit Status → Electronic Warfare`) → **`Racetrack Orbit → Enable at Last Waypoint`**. Unpause until it reaches its last waypoint and verify status changes to `EW Racetrack` with broadside legs.
  2. Switch **`Counter-Rotate`** (`Revert`) and verify **`Stagger Alt: ON`** auto-enables (`±2,000 ft`), then test `Tight` / `Standard` / `Wide`, `Face Map Point...`, and `Follow Ticonderoga (Ahead)` (verifying the dashed tether on the Tactical Map).
  3. Issue a new manual waypoint to `EA-6B` #1 and confirm it breaks out cleanly and re-enters racetrack at the new last waypoint (Option A).
  4. Right-click unarmed `EKA-3B` (`Empty`) and confirm `Racetrack Orbit ▸` and `Electronic Warfare` tab are both available.
  5. Order `EA-6B` #1 (or `Ticonderoga`) to jam North and confirm Shot Caller auto-coordinates consorts, captures **`MANUAL`** on direct consort jam orders, and hands back via **`Return to Shot Caller`**. Confirm tight ship-group jamming triggers `BeingJammed` VO + alert toast + amber **`EW !`** on the bottom-right button.
- **PASS Criteria**: All racetrack presets, patterns, Follow-Carrier tether, unarmed-aircraft access, Enemy AI standoff racetrack, and Air/Ship Shot Caller + `MANUAL` + `EW !` alerts work with zero console errors or frame hitches.

### P6-TC02 — Offensive ECM After a Silent Carrier Launch

- [Mission file](../../tests/missions/DynamicEW-P6-TC02-Carrier-Launch-Offensive-ECM.ini). Blue has USS Enterprise, an airborne EA-6B Prowler with the EW loadout, and an E-2C Hawkeye without an offensive jammer. Red has a Slava for a surface reference.
- With **Strict EMCON** enabled, put Enterprise in **EMCON** and launch two EA-6Bs with the **EW** loadout from **Flight Deck**. Leave the carrier EW strategy unset.
- Select the lead and wingman individually. Each should show the stock **1 Offensive ECM** command with no jam assignment. Confirm the pods are idle. Save and reload while in standby and repeat the check.
- Use the button or stock shortcut to open targeting. Cancel once and confirm the channel is still free. Then assign a point or contact and confirm it uses one channel. Clear the order and confirm the free channel returns. Apply explicit EMCON and confirm jamming stops and the stock entry disappears after the shutdown. Save and reload and confirm the pods stay off.
- Compare the preplaced EA-6B and an EA-6B launched from Enterprise after leaving EMCON. Both should offer the stock command when a pod is ready. The E-2C or a ferry-loadout EA-6B should have no Offensive ECM command.

## First ESM Pass

### P8-TC01 — Passive Jammer Identification

- **Mission** [DynamicEW-P8-TC01-Passive-Jammer-Identification.ini](../../tests/missions/DynamicEW-P8-TC01-Passive-Jammer-Identification.ini)
- **Deployed mission** `Sea Power_Data\StreamingAssets\user\missions\DynamicEW-P8-TC01-Passive-Jammer-Identification.ini`
- Blue has one Ticonderoga and Red has one EW Tu-16P. Both start with radar off and weapons on hold.

1. Open Ticonderoga's **Radio Routine → Electronic Warfare → Passive intercepts**. Keep the ship's ESM listening. Before the Tu-16P starts jamming, the panel should show **No jammer intercepts**.
2. Use the F10 **©** control to issue a jammer order from the Tu-16P toward Ticonderoga. Return to Ticonderoga and unpause at normal speed. At first intercept, record the mission time. Verify **Unknown jammer**, bearing, and **Signal detected**. Inspect the native map contact while the symbol is current. **Incoming Spectrum Picture** may show the bearing and active count.
3. Open **Intercept details**. When progress rises above zero, use the same enemy control to switch the Tu-16P jammer off, then advance several receiver scans. Ticonderoga should show **Last heard** with an increasing age and the same bearing and progress. Switch the jammer back on and verify progress resumes when the signal is heard again.
4. Repeat with an uninterrupted signal. Record the mission time when classification completes. The same EW entry should show the emitter name. The map can show **Jammer classified** when the native best track is the ESM intercept. A distinct radar or visual identification can supply the platform name.
5. Reload and independently identify the aircraft before checking a jammer intercept. The platform identity should survive the new intercept. To check the existing multi-receiver behavior, run P4-TC01 and verify that the bearing rays and location estimate still appear. A position estimate alone should leave the jammer unidentified.

Pass when first detection and classification occur at separate times, progress holds during silence, and independent identification and positional fixes still work. Record both mission times and any fresh patch or UI errors from the BepInEx log.
