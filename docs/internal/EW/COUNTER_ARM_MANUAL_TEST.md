# Epic 2 (Part A) — Counter-ARM & Blinking manual test sheet

Open **Single Missions → SPEAR EW 03 - Counter-ARM & Blinking**. This [manual fixture](../../tests/manual/SPEAR-EW-CounterARM-01.ini) uses base-game units on the Gulf of Sidra map (`1989`) with real SAM sites, ground radars, and an offshore control ship.

## Setup

1. Install the local package from `dist/SPEAR` and copy [SPEAR-EW-CounterARM-01.ini](../../tests/manual/SPEAR-EW-CounterARM-01.ini) to `Sea Power/Sea Power_Data/StreamingAssets/user/missions/`.
2. Disable standalone **Sea Power Dynamic EW** (`DynamicEwMod`) in the mod list and restart Sea Power. Check `BepInEx/LogOutput.log` for `[EW] Built-in active`.
3. Keep the mission clock at `1×–2×`. Open **Radio Routine → Electronic Warfare** on Blue units, use F10 **©** to issue Red launch orders, and press **Ctrl+Shift+F12** (or **F10 → Dynamic EW**) to watch live Counter-ARM counters.

## Fixture Roster

| Side | Unit | Weapon / Loadout | Role |
|---|---|---|---|
| **Blue** | `Ticonderoga` | Offshore Cruiser | Control unit — verifies ships do **not** get Counter-ARM UI/shutoff |
| **Blue** | `Nike Hercules` (`Trained`) | `usa_sam_site_nike_hercules` | Player SAM site (`Off` / `Auto-Shutoff` / `Blinking`) |
| **Blue** | `TPS-43` (`Veterans`, ~4 nmi W) | `usa_radar_tps-43` | Player pure ground radar & Blinking partner |
| **Blue** | `A-7E` (`SEAD`) | Gen 1 `AGM-45` Shrike (`S/C/X-Band`) | Tests AI `CheckForRaiseAlert` fix & Gen 1 miss vs. `SA-8` (`X-Band`) / `P-35` (`S-Band`) |
| **Blue** | `F/A-18A` (`SEAD`) | Gen 2 `AGM-88A` HARM (`All` bands) | Tests Gen 2 INS coast & `SA-10` self-defense ARM intercept |
| **Blue** | `A-6E` (`StrikePrecision`) | `GBU-10` LGB | Combined non-ARM strike + ARM self-defense hold on `SA-8` |
| **Red** | `SA-8` #1 (`Trained`, `Free`) | `wp_sa-8_launcher` (`X-Band`) | Legacy AI SAM #1 (blinks with `SA-8` #2, `~5.9 nmi` apart) |
| **Red** | `SA-8` #2 (`Veterans`, `Free`) | `wp_sa-8_launcher` (`X-Band`) | Legacy AI SAM #2 (`~5.9 nmi` NE) |
| **Red** | `P-35` (`Trained`, `Hold`) | `wp_p-35_radar` (`S-Band` Bar Lock) | Isolated pure ground radar (>8 nmi from SAMs — solo Auto-Shutoff) |
| **Red** | `SA-10` (`Veterans`, `Free`) | `wp_sam_site_sa-10` (`S-Band`) | Modern anti-missile SAM (holds radar ON to intercept inbound ARMs) |
| **Red** | `Su-24M` (`SEADLongRange`) | Gen 1 `AS-12` | Attacks Blue land units via F10 **©** |
| **Red** | `Su-24M` (`SEAD`) | Gen 2 `AS-11` | Attacks Blue land units via F10 **©** |

## Manual Test Table

| ID | Action | Expected result | Actual / pass / fail |
|---|---|---|---|
| CA-01 | Select `Ticonderoga`, then select `Nike Hercules` and `TPS-43`, and open **Electronic Warfare** + F10 (`Ctrl+Shift+F12`). | `Ticonderoga` does **not** show **COUNTER-ARM DOCTRINE**. `Nike Hercules` and `TPS-43` show it defaulting to **Off**, with **Apply Nearby** and F10 Epic 2 counters. | Passed (player acceptance, 2026-12-16) |
| CA-02 | On `TPS-43` (or `Nike Hercules` on `Hold`), set **Auto-Shutoff** and fire Red `Su-24M` Gen 1 `AS-12` at it. | Crew reacts in `~4.5–6.0 s` (`Veterans`) / `~6.5–8.5 s` (`Trained`), shuts down radars, and `AS-12` loses lock and misses wide (`Gen1Miss` increments). | Passed (player acceptance, 2026-12-16) |
| CA-03 | Reload. Set **Blinking** on `Nike Hercules` and click **Apply Nearby** (confirm `TPS-43` ~4 nmi away also switches to **Blinking**). Fire Red Gen 1 `AS-12`. | EW tab shows partner name and `14–18 s` swap timer. Radars alternate (`Blinks` increments in F10), restore cleanly once the ARM clears, and `AS-12` is seduced (`BlinkSeduce` increments). | Passed (player acceptance, 2026-12-16) |
| CA-04 | While `TPS-43` or `Nike Hercules` is in `Reacting` or `Dark`, manually toggle a radar ON in **Sensors**. | Status switches to `Manual radar override — Player Priority active` and stays under player control until the ARM threat clears. | Passed (player acceptance, 2026-12-16) |
| CA-05 | Enable **EMCON** on `Nike Hercules` while `Dark` under an inbound ARM. | Counter-ARM clears its restore snapshot, shows `EMCON active`, and never re-enables radars when the ARM passes. | Passed (player acceptance, 2026-12-16) |
| CA-06 | Fire Blue `A-7E` Gen 1 `AGM-45` at isolated Red `P-35` (`S-Band` pure ground radar). Watch `P-35` radar state and F10 counters. | `P-35` does **not** flip radars ON on alert; it goes dark after `4–10 s` (`Shutoffs` increments) and `AGM-45` misses wide (`Gen1Miss` increments). | Passed (player acceptance, 2026-12-16) |
| CA-07 | Fire Blue `A-7E` `AGM-45` at Red `SA-8` #1 / #2 (`X-Band`, `~5.9 nmi` apart, keep `A-6E` > `14 nmi` away). | `SA-8` sites blink/shut down (`Blinks` / `Shutoffs` increment) and `AGM-45` misses or oscillates (`BlinkSeduce` / `Gen1Miss`). | Passed (player acceptance, 2026-12-16) |
| CA-08 | Fire Blue `F/A-18A` Gen 2 `AGM-88A` at Red `SA-10` (`Veterans`, `WeaponStatus=Free`, with `SA-N-6` ammo). | `SA-10` detects ARM inside intercept envelope and **keeps radars ON** (`Defending: intercepting inbound ARM`; `TriageHolds` increments) to shoot down the HARM. | Passed (player acceptance, 2026-12-16) |
| CA-09 | Fly Blue `A-6E` (`GBU-10`) inside `14 nmi` of Red `SA-8` while also firing `AGM-45` from `A-7E`. | While `A-6E` is closing inside `14 nmi` (and ARM > `6 nmi`), `SA-8` holds radars ON (`Defending: holding radars ON vs strike`). | Passed (player acceptance, 2026-12-16) |
| CA-10 | Compare reaction countdown on `Nike Hercules` (`Trained`, `6.5–8.5 s`) vs. `TPS-43` (`Veterans`, `4.5–6.0 s`) under inbound ARMs. | `TPS-43` consistently reacts faster than `Nike Hercules`. | Passed (player acceptance, 2026-12-16) |
| CA-11 | *(Optional Workshop mission: [SPEAR-EW-CounterARM-02-Gen3.ini](../../tests/manual/SPEAR-EW-CounterARM-02-Gen3.ini))* Fire Blue `F-16D Barak` Gen 3 `AGM-88E` at Red `P-35` (or fire Red `MiG-29M` `Kh-31PD` via F10 **©** at darkened Blue `TPS-43`). | Target radar goes **Dark** (`Shutoffs` increments); the Gen 3 ARM coasts on INS to the last known position and locks onto the darkened target via terminal MMW inside `~5 nmi` (`Gen3MMW` increments in F10). | Passed (player acceptance, 2026-12-16) |
| CA-12 | Reload the mission and inspect `BepInEx/LogOutput.log`. | Counter-ARM state resets cleanly and `LogOutput.log` shows zero EW exceptions. | Passed (player acceptance, 2026-12-16) |
| CA-13 | Trigger `Auto-Shutoff` or `Blinking` on Blue `Nike Hercules` / `TPS-43` and keep its **Electronic Warfare** tab open. | Countdown timers tick down smoothly every `0.5 s`, and after `Dark` ends the site enters **`Re-radiating — Xs`** (`~6–9 s` tube/magnetron on `Nike`, `~3.5–5.5 s` monopulse on `TPS-43`) before radars come back ON. | Passed (player acceptance, 2026-12-16) |
| CA-14 | Fire two ARMs simultaneously — one at Red `SA-8` #1 and a second at Red `SA-8` #2. | Blinking detects dual-ARM saturation (`Dual ARM saturation — going dark`) and drops **both** sites dark (with a `+1.5–3.0 s` coordination delay) instead of leaving one site radiating into the second ARM. | Passed (player acceptance, 2026-12-16) |
| CA-15 | Place or move an isolated legacy radar (`P-35`) within umbrella range of active Red `SA-10` and fire 1 `AGM-88A` at `P-35`. | `P-35` holds radars ON (`Protected by SA-10 umbrella`; `Umbrella` increments in F10) while `SA-10` engages; if a leaker crosses `<= 8–10 nmi`, `P-35` aborts (`Umbrella leaker — going dark`) and shuts down. | Passed (player acceptance, 2026-12-16) |
| CA-16 | Jam a land radar (`> 20%` corridor loss) while firing an ARM at it (or jam the datalink between two blinking sites `> 5 nmi` apart). | Jammed radar suffers a longer CIC reaction countdown (`+0..5 s`; `ARM inbound (jammed)`), and datalink-jammed blinking partners suffer `+3–6 s` handoff delay. | Passed (player acceptance, 2026-12-16) |
