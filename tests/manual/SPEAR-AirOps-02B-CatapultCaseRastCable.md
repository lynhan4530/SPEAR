# Manual QA Checklist — SPEAR.AirOps Catapult Geometry, STOVL Run-Lengths, Case I–III Cadence & Procedural RAST Haul-Down Cable (`#146`, closes `#119`)

**Mission:** `tests/manual/SPEAR-AirOps-02B-CatapultCaseRastCable.ini` (auto-deployed to `StreamingAssets\user\missions\`)
**Build:** `0.53.0.0` (Sea Power `[stable]` `0.9.3-261216b+`, vanilla-only units)
**Environment:** `SeaState=5`, `WindDirection=SW` (`225° @ 19.0 kt`), `Clouds=Broken` (`CASE I`), `Date=1986-10-14 11:00` (Blue ships start aligned into the SW wind at `225°`)

## Verified Vanilla Units Placed
- `usn_cvn_nimitz` (`Variant1`) — 4-catapult angled-deck CATOBAR carrier (`F-14A`, `A-7E`, `A-6E`, `E-2C`, `EA-6B`, `S-3A`, `SH-3H`)
- `usn_lha_tarawa` (`Variant1`) — straight-deck STOVL amphibious assault ship (`usmc_av-8a`, `usn_ch-46`, `usmc_ah-1t`)
- `usn_ffg_oliver_hazard_perry_longhull` (`Variant1`) — `RAST`-tagged hull carrying vanilla unassisted `usn_sh-2f` (`#usn_sh-60b` is commented out in vanilla / Workshop-only)
- `usn_ff_knox` (`Variant1`) — unassisted frigate carrying `usn_sh-2f`
- `airfield_small_1` (`Variant1`) — friendly land airbase near Keflavik
- Opposing `wp_bpk_udaloy` + `wp_em_sovremenny` (`WeaponStatus=Hold`)

> **Workshop note for visual RAST cable winching:** Vanilla Sea Power ships carry unassisted `usn_sh-2f`. To visually observe the procedural steel `LineRenderer` haul-down cable (`EnableRastHaulDownAnimation = true`), launch/recover a RAST-compatible ship+helo pair (e.g., Workshop `usn_sh-60b` on OHP/Burke/Ticonderoga or `plan_z-9c` on Type 054A).

---

## Core, Regression & Edge-Case Test Table

| Test Case (ID / Scenario) | How to Test / Inputs | Condition | Expected Result | Status |
| --- | --- | --- | --- | --- |
| **AP2B-01** 4-Cat CVN Simultaneous Cat-1 Launch+Recovery | Recover an aircraft on Nimitz while launching a 2-ship `F-14A` section | `usn_cvn_nimitz`, active arrested recovery | Only **Cat 1** (starboard bow) launches during active recovery; Cats 2, 3, and 4 are blocked (`IsBlockedByPoint`) and `Elevator2` does not jam | Offline verified (`AirOpsDeckClassifierTests` across all 4 vanilla CVNs) / Live Pending |
| **AP2B-02** Catapult-Pair Interlocks (`1–2`, `1–3`, `1–4` vs `2–3`, `2–4`, `3–4`) | Launch a 4-ship wave on Nimitz in `CASE I` (`Realistic` timings) | Clear daylight, `SS 5` | Safe pairs `1–2`, `1–3`, `1–4` stagger cleanly at `20 s`; converging/fouling pairs `2–3`, `2–4`, `3–4` interlock at shot release until the earlier aircraft clears the bow | Offline verified (`AirOpsDeckClassifierTests`) / Live Pending |
| **AP2B-03** Mid-Spotting Recovery Start Hold | Spot a jet onto waist Cat 3/4, then start a fixed-wing recovery before it fires | Waist jet stationary on Cat 3/4 | Waist jet holds shot release cleanly without firing across the landing strip; recovery completes and jet then launches | Pending *(Live check)* |
| **AP2B-04** Non-4-Cat Carrier Generalization (2-cat / 3-cat) | Offline matrix sweep across 2-cat (*Clemenceau*/*CdG*) and 3-cat (*Midway*/*Essex*) fixtures | Synthetic real-scale geometry | Zero OOB indexing; starboard bow cat cleared during recovery, waist cat blocked, safe/conflicting pairs consistent | Offline verified (`AirOpsDeckClassifierTests`) |
| **AP2B-05** STOVL Run-Length Tooltip & Selection (`usmc_av-8a`) | Open Flight Deck bar on Tarawa, hover tooltip for `AirToAir` (Light) vs armed strike (Medium/Heavy) | `STOVL` deck, `SS 5` | Tooltip displays `run 0/703 ft` (Light, rolling-first to keep full fuel) vs `run 250–450/703 ft` (Medium/Heavy); short spots blocked for heavy loads | Offline verified (`AirOpsDeckClassifierTests`) / Live Pending |
| **AP2B-06** Small-Deck Fixed-Wing / Helo Separation | On Tarawa, queue both `usmc_av-8a` launch and `usn_ch-46` launch/recovery simultaneously | `IsSmallMixedDeck == true` | Opposite domain defers spotting/recovery start while the active domain finishes launch/recovery | Offline verified (`AirOpsDeckClassifierTests`) / Live Pending |
| **AP2B-07** Case I vs Case III Cadence & `FlightDeckTimingsMode` Scaling | Inspect Flight Deck tooltip and launch cadence in `Broken` daylight (`CASE I`) vs night/Storm (`CASE III`) | `Realistic` (1×) vs `Casual` (5×) vs `Arcade` (10×) vs `Cheater` | Case I: `20 s` launch / `50 s` recovery; Case II: `45/65 s`; Case III: `60/80 s` (scaled inversely by timings multiplier, `>= 0.1 s` floor, zero NaN) | Offline verified (`AirOpsWodAndWeatherTests`) / Live Pending |
| **AP2B-08** Amber Unassisted Helo Quiescent Deck-Lull | Recover vanilla `usn_sh-2f` onto OHP or Knox in `SS 5` (`AMBER`) | `SeaState=5`, unassisted helo | Helo briefly holds hover above deck (`<= 20 s` ceiling), leveling tilt, waiting for a calm pitch/roll window before final touchdown | Offline verified (`AirOpsWodAndWeatherTests`) / Live Pending |
| **AP2B-09** Procedural RAST Haul-Down Cable & Safe Detach | Recover Workshop `SH-60B`/`Z-9C` onto RAST ship with `EnableRastHaulDownAnimation = true`; abort/reload mid-landing | `RAST` / `Beartrap` / `ASIST` pair (not `HarpoonGrid`) | Steel `LineRenderer` cable connects belly to `_recoveryPoint._position`, winches straight down with deck-matched pitch/roll, snaps cleanly, detaches immediately on exit/abort/wave-off/reload | Pending *(Live Workshop check)* |
| **AP2B-10** Hot-Loop `0 B` GC & Config Toggle | Offline 1,000-iter benchmarks + toggle `EnableRastHaulDownAnimation = false` | Release build | `0 B` GC allocated in conflict-matrix, Case cadence, and deck-lull math; disabling config hides cable cleanly | Offline verified (`0 B GC`) / Live Pending |
| **AP2B-11** Companion Mod Coexistence (`VERTREP` / `Carrier Mishaps`) | Load `VERTREP` (`3843863472`) & `Carrier Mishaps` (`3863204387`) under Keel on `[stable]` before updating Workshop description | `[stable]` beta | Verify clean load & wave-off cable detach before advertising compatibility in `workshop/steam_workshop_description.txt` | Pending *(Gated before Workshop publish)* |
