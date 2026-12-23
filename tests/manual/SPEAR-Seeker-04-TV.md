# SPEAR.Seeker Optical — TV/EO Contrast & Datalink Manual Test Table

**Missions (100% Vanilla Base-Game Assets, deployed to `...\StreamingAssets\user\missions\`):**
- `tests/manual/SPEAR-Seeker-04-TV.ini` (`Clear` noon baseline, `SeaState=3`)
- `tests/manual/SPEAR-Seeker-04-TV-Dusk.ini` (`Clear` equinox dusk, flying **West into the setting sun**)

**Diagnostics:** `Ctrl+Shift+F7` (**SPEAR Seeker Diagnostics** → **Optical / Laser & TV** row & active seeker list)  
**Spec:** [PHASE_4_OPTICAL_TV_LASER.md](../../docs/internal/Seeker/PHASE_4_OPTICAL_TV_LASER.md)

## Era / Equipment Tier Coverage
- **Early Contrast TV (Vanilla in missions):** `usn_agm-65b` (`AGM-65B Maverick`), `usn_walleye2` (`AGM-62B Walleye II`, `SharedSensorLink=True`). Also `wp_as-14b` (`Kh-29T`) and `wp_as-13` (`Kh-59`).
- **Modern EO / DSMAC *(Workshop-only — verified via offline catalog + contrast math)*:** `su_as-18` (`Kh-59M`), `raaf_agm-142e` (`AGM-142E`), `usn_agm-62e` (`AGM-62E`), `fr__mdcn` (`MdCN`), `usn_rgm-109m` (dual-mode DSMAC).

## Test Cases

| Test Case (ID / Scenario) | How to Test | Condition | Expected Result | Status |
|---|---|---|---|---|
| `TV-01` — Clear noon TV acquisition (`AGM-65B` / `Walleye II`) | Load `SPEAR-Seeker-04-TV.ini`. Open `Ctrl+Shift+F7`. Order **F-4E** (`AGM-65B`) and **A-7E** (`Walleye II`) to attack **Kara**. | `Clear`, `12:00`, `SeaState=3`, looking down at sea target. | Both classify as `TV-Contrast`; active list shows `LOCKED` with `T≈0.88–0.92` (mild sea background contrast), no `[SUN GLARE]` or `[CLOUD BLOCKED]`. | **PASS** *(Live 2026-12-23: `Ctrl+Shift+F7` showed `usn_agm-65b (TV-Contrast) \| Src: TV-Contrast -> Nikolayev \| 0.8nm \| T=0.92 \| LOCKED`; automated QA confirmed both `AGM-65B` hit `01:09` and `AGM-62` hit `01:39`, 0 new errors)* |
| `TV-02` — Honest `Walleye II` datalink error (no zero-error truth leak) | While **A-7E**'s `Walleye II` is tracking **Kara** in `SPEAR-Seeker-04-TV.ini`, check the contact track uncertainty on the map/plotting table. | `SharedSensorLink=True` on `usn_walleye2` (`EarlyTvContrast`). | Track publishes non-zero monocular error (`Bearing=0.50°`, `Range=18%` of range, `Alt=10%` of range) instead of vanilla's exact `0.00` truth leak. | Offline verified + live flight clean *(Live 2026-12-23: `AGM-62` launched `00:51`, hit `01:39` with 0 errors/exceptions through `TvSeekerSearchForTargetPatch`; exact `Error` readout verified by `SPEAR.Seeker.Tests`)* |
| `TV-03` — Dusk washout & sun glare into low sun | Load `SPEAR-Seeker-04-TV-Dusk.ini`. Fire **F-4E** (`AGM-65B`) and **A-7E** (`Walleye II`) **West** toward **Kara** into the low equinox sun. | `Clear`, `17:20` equinox, flying heading `270`. | `Ctrl+Shift+F7` increments `Glare` / `LowCtrl` counters; weapon panel shows `[SUN GLARE]` or `[LOW CONTRAST]` and reduced effective acquisition range vs. noon baseline. | Offline verified + live flight clean *(Live 2026-12-23: `SPEAR-Seeker-04-TV-Dusk.ini` at `18:55Z` fired `AGM-65B` `00:19`, hit `00:28`, 0 new errors; exact glare/dusk counters not captured because `Ctrl+Shift+F7` was closed during automated run)* |
| `TV-04` — Overcast hard-block across deck | Swap `Clouds=Overcast` in `SPEAR-Seeker-04-TV.ini` (or test offline). | `Clouds=Overcast`, seeker above `9,000 ft` vs. surface target. | Hard-blocked with `TV Cloud` incrementing and `[CLOUD BLOCKED]` badge (`T=0.00`). | Offline verified (`SPEAR.Seeker.Tests`: `Optical.TvCatalogAndContrast`) |
| `TV-05` — Sky > Sea > Land contrast & Modern EO separation | Verified via offline catalog & physics suite. | `36` TV/EO rows from `04_TV_EO_Seekers.csv`. | `EarlyTvContrast` drops sharply over land/dusk/glare while `ModernEoDsmac` resists clutter & glare cleanly. | Offline verified (`SPEAR.Seeker.Tests`: `Optical.TvCatalogAndContrast`) |
| `TV-06` — Zero-GC steady state | Verified via offline benchmark. | `100,000` contrast + datalink evaluations. | `0 bytes` allocated. | Offline verified (`SPEAR.Seeker.Tests`: `Optical.TvZeroGc`) |
