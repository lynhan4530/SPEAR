# SPEAR.Seeker Optical — Laser Atmospheric Extinction Manual Test Table

**Missions (100% Vanilla Base-Game Assets, deployed to `...\StreamingAssets\user\missions\`):**
- `tests/manual/SPEAR-Seeker-04-Laser.ini` (`Overcast` deck `3,500–9,000 ft`, daytime `12:00`)
- `tests/manual/SPEAR-Seeker-04-Laser-Fog.ini` (`Clear` clouds + `Fog`, daytime `12:00`)

**Diagnostics:** `Ctrl+Shift+F7` (**SPEAR Seeker Diagnostics** → **Optical / Laser** row & active seeker list)  
**Spec:** [PHASE_4_OPTICAL_TV_LASER.md](../../docs/internal/Seeker/PHASE_4_OPTICAL_TV_LASER.md)

## Era / Equipment Tier Coverage
- **FLIR Night-Capable Pods (Vanilla in missions):** `AN/AVQ-26` (Pave Tack on `usn_a-6e`), `AN/TVQ-2` (GLLD on `usn_cgn_alaska`).
- **Daylight-Only Cold War Pods *(Workshop-only — verified via offline catalog + `LoadFromInI` audit)*:** `AN/AVQ-23` (Pave Spike), `ATLIS`, `SU-25_Laser` (Klen-PS), `Kaira-23L`.
- **Laser Beam-Riders *(Workshop-only — flagged, not treated as spot SALH)*:** `rn_starstreak`, `rn_starstreak_air`, `uk_starstreak`.
- **Zero-Range Authored Laser Weapons:** `usn_cal_203mm_clgp` (on `usn_cgn_alaska` in mission — fallback `8 nm`), `ger_cal_127mm_vulcano_glr_sal` (`8 nm`), `usn_agm-65e` (`12 nm`).

## Test Cases

| Test Case (ID / Scenario) | How to Test | Condition | Expected Result | Status |
|---|---|---|---|---|
| `LS-01` — Overcast hard-blocks high-altitude laser & `AGM-123` attack order | Load `SPEAR-Seeker-04-Laser.ini`. Open `Ctrl+Shift+F7`. Select **A-6E #1** (`12,000 ft`), click **Designate with Laser** or order **`AGM-123`** on **Kara** while **A-6E #1** is above the deck (with no buddy designator painting Kara). | `Clouds=Overcast` (`3,500–9,000 ft`), shooter/pod at `12,000 ft`, target at sea level (`0 ft`). | Both manual `Designate with Laser` and `AGM-123` attack orders are rejected upfront (unit does **not** get stuck in `LevelAttack` / `MoveToEngagementPosition`), `1 Laser designator` stays `1`, `Cloud Block` increments once (`1`), and OrderLog shows `"Cannot engage with AGM-123 Skipper — Laser blocked by overcast clouds"` / `"Cannot laser — ..."`. For any in-flight/AI task that enters overcast, tooltip shows `Engaging (Laser blocked by overcast clouds)`. | **Retest pending** *(Live 2026-12-23: tooltip verified showing `Engaging (Laser blocked by overcast clouds)` at `11,977 ft`; added `AttackTaskLaserGatePatch` so `AGM-123` orders reject upfront just like manual laser orders)* |
| `LS-02` — Under-deck laser & weapon succeed cleanly | In `SPEAR-Seeker-04-Laser.ini`, select **A-6E #2** (`2,000 ft`, below the `3,500 ft` cloud base) and designate/engage **Kara** with `AGM-123`. | `Clouds=Overcast`, pod + bomb + target all below `3,500 ft`. | Designation succeeds, `AGM-123` tracks and guides onto **Kara** with `LOCKED` in `Ctrl+Shift+F7` and zero `[CLOUD BLOCKED]` tag. | Pending |
| `LS-03` — Shipboard designator + `203mm CLGP` fallback & `SensorPosition` fix | In `SPEAR-Seeker-04-Laser.ini`, select **CGN Alaska** (`6 nmi` SW, sea level) and designate **Kara** with `AN/TVQ-2` / fire `203mm CLGP`. | Surface-to-surface below overcast deck, `SeekerPassiveRangeNm=0` on `usn_cal_203mm_clgp`. | Designator position uses true `SensorPosition` (no double-`TransformPoint` offset); `203mm CLGP` receives `8 nm` fallback range cleanly; designation locks under deck. | Pending |
| `LS-04` — Fog Beer-Lambert extinction vs. close-range pass | Load `SPEAR-Seeker-04-Laser-Fog.ini`. Attempt to designate/fire at **Kara** from `4–6 nmi` in fog, then close below `~1 nmi` (`< 2 km`). | `Clouds=Clear`, `Weather=Fog`, daytime `12:00`. | At medium range (`4–6 nmi`), fog heavily attenuates / blocks the laser (`Wx Block` increments, `[WEATHER/HAZE]` / `BLOCKED`). At close range (`< 1 nmi`), designation passes through fog cleanly. | Pending |
| `LS-05` — Rain / Snow / Fog ordering | Verified via offline math suite (can also swap `Weather=Rain` in mission). | `Clear` vs `Rain` vs `Snow` vs `Fog` at `5 km`. | Strict ordering `Clear > Rain > Snow > Fog` transmittance. | Offline verified (`SPEAR.Seeker.Tests`: `Optical.LaserPhysics`) |
| `LS-06` — Daylight-only Cold War pod blocked at night *(Workshop pods)* | Spawn any Workshop jet carrying `AN/AVQ-23`, `ATLIS`, `SU-25_Laser`, or `Kaira-23L` at night (`Time=00,0`) vs. `AN/AVQ-26` / `AN/TVQ-2`. | `SunlightIntensity < 0.25`. | Daylight-only pods audited to `_nightCapable = false` (`Audited Day Pods > 0`), reject night designation (`[DAY-ONLY POD]`). FLIR pods (`AN/AVQ-26`, `AN/TVQ-2`) stay allowed. | Offline verified (`SPEAR.Seeker.Tests`: `Optical.LaserCatalog` + `Optical.LaserPhysics`) |
| `LS-07` — Beam-rider (`Starstreak`) flag *(Workshop)* | Load/fire `rn_starstreak` / `uk_starstreak` in Euromod/Apache. | Authored as `LaserHoming` in Workshop INI. | Flagged as `Beam-Rider` / `[BEAM RIDER]` rather than 2-leg reflected spot SALH. | Offline verified (`SPEAR.Seeker.Tests`: `Optical.LaserCatalog`) |
| `LS-08` — Mission reload & zero-GC check | Reload mission or click **Reset Counters** in `Ctrl+Shift+F7`. | Active optical/laser records present. | Active count and counters reset cleanly; `100,000` two-leg evaluations allocate `0 bytes`. | Offline verified (`SPEAR.Seeker.Tests`: `Optical.LaserZeroGc`) |
