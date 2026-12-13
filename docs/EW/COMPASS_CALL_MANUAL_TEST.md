# Compass Call C2 Attack & Conformal Arrays — Manual Test Sheet

Use these two manual fixtures with **SPEAR** and **EA-37B Compass Call** enabled:

- **Mission 1 — Maritime C2, Conformal Sectors & Symmetrical OODA:** [SPEAR EW 04 - Compass Call C2 Attack](../../tests/manual/SPEAR-EW-CompassCall-01-C2Attack.ini)
- **Mission 2 — Land IADS, Counter-ARM & Alert Deferral:** [SPEAR EW 05 - Compass Call vs Land IADS](../../tests/manual/SPEAR-EW-CompassCall-02-IADS.ini)

## Setup

1. Ensure both **SPEAR** and **EA-37B Compass Call** are checked in Mod Manager (and disable standalone `DynamicEwMod` so SPEAR owns the EW hooks).
2. Confirm both missions are present in `Sea Power/Sea Power_Data/StreamingAssets/user/missions/`.
3. Launch with *Sea Power*'s native **OODA / Reaction Time** enabled for `CC-01`–`CC-14`, then optionally re-run `CC-15` with native OODA disabled in difficulty settings.
4. Keep time compression at `1×–2×`. Open **Radio Routine → Electronic Warfare** (`EW` tab), **Alt+E** for the tactical EW map overlay, and **Ctrl+Shift+F12** (or **F10 → Dynamic EW**) for live C2 target/face telemetry (check **Verbose Diagnostics** in F10 if you also want `[DynamicEW][C2]` mode and face transitions written to `BepInEx/LogOutput.log`). Use F10 **©** when issuing Red orders or switching perspective to inspect Red ships.

## Mission 1 Roster (`SPEAR EW 04 - Compass Call C2 Attack`)

| Side | Unit | Position / Heading | Purpose |
|---|---|---|---|
| **Blue** | `EA-37B Compass Call` (`37,000 ft`, `Hdg 090°`) | Broadside Port cheek (`-90°`) toward Red fleet | Primary Compass Call test aircraft (4 conformal faces + Wideband ESM) |
| **Blue** | `EA-6B Prowler` (`EW`) | Nearby south-west | Control EW aircraft — confirms non-C2 jammers hide `EA MISSION MODE` |
| **Blue** | `E-2C Hawkeye` (`AEW`) | Nearby east (`UHF` radar ON) | Tests Friendly Co-Band EMI during pure `C2 Attack` + off-axis tracking |
| **Blue** | `F/A-18A` (`AntiShip`) | `~45 nmi` south of Red SAG | Tests Radar EA (`0%` vs `65%` vs `100%`) detection & Red salvo deconfliction |
| **Blue** | `Ticonderoga` + `Bunker Hill` | `~50 nmi` south | Friendly CEC pair — receives hostile C2 Attack from Red `EA-37B` |
| **Red** | `Kiev` (`CVHG`, `Free`) | `~66 nmi` North of Blue `EA-37B` | Tests AI CAP/airstrike launch throttle, C2 virtual beams & OODA slowdown |
| **Red** | `Slava` + `Udaloy` (`Free`) | `~63–64 nmi` NNW / NNE | Paired Red SAG — tests broken deconfliction, local plot & datalink jamming |
| **Red** | `Sovremenny` (`Hold`) | `~171 nmi` North (**Far Picket**) | Inside `250 nmi` Port/Starboard cheek range, **outside** `150 nmi` Nose/Tail range |
| **Red** | `EA-37B Compass Call` (`37,000 ft`, `Hold`) | `~70 nmi` NW of Blue ships | Symmetrical hostile C2 Attack (tests Blue incoming C2 badge & Engagement Board) |

## Mission 2 Roster (`SPEAR EW 05 - Compass Call vs Land IADS`)

| Side | Unit | Position | Purpose |
|---|---|---|---|
| **Blue** | `EA-37B Compass Call` (`37,000 ft`, `Hdg 090°`) | `~55 nmi` North (Starboard cheek toward coast) | Standoff C2 Attack against coastal SAM network |
| **Blue** | `A-7E` (`AGM-45` Shrike) + `F/A-18A` (`AGM-88A` HARM) | `~30–35 nmi` North | Triggers Counter-ARM shutoff/blinking and umbrella triage under C2 Attack |
| **Red** | `SA-8` #1 + `SA-8` #2 (`Free`, `~5.9 nmi` apart) | Coastal SAM pair (`> 5 nmi` remote link) | Tests C2 blinking handoff delay & remote link disruption |
| **Red** | `P-35` (`RadarsActive=False`, `Hold`) + `SA-10` (`Free`) | Coastal radar + anti-missile umbrella (`~19 nmi` apart) | Tests `RaiseAlert` sensor deferral & remote umbrella disruption |

---

## Manual Test Table

| ID | Mission | Action | Expected Result | Actual / Pass / Fail |
|---|---|---|---|---|
| **CC-01** | M1 | Open **F10 → Dynamic EW** (`Ctrl+Shift+F12`) right after loading. | External EW summary shows `EA-37B-Compass-Call` loaded with `ECM 4`, `ESM 1`, `airframes 1`, `clamped 0`, `blocked 0`, and **0 warnings**. | |
| **CC-02** | M1 | Select Blue `EA-37B`, then Blue `EA-6B`, and open **Electronic Warfare** + **ELINT**. | `EA-37B` shows **EA MISSION MODE** defaulting to **`C2 Attack`**, `HeavyApuBus` / internal gen cooling, single unified suite (no fake 4-pod stacking), and **Wideband** ESM receiver populating Passive Intercepts / ELINT. `EA-6B` does **not** show **EA MISSION MODE**. | |
| **CC-03** | M1 | Order Blue `EA-37B` (`Hdg 090°`, Port cheek facing North) to jam `Kiev` in **`C2 Attack`** mode. Enable **Alt+E** map overlay. | Jam beam renders in **amber/violet** (`C2 Attack`), status line shows `C2 Attack (100% C2 · 0% Radar) · Disrupting 3–4 hostile (... isolated)`, and F10 `C2 Attack` jammer/disrupted counters climb. Red radars still detect Blue `F/A-18A` at normal range (`0%` Radar EA). | |
| **CC-04** | M1 | While Blue `EA-37B` stays in **`C2 Attack`**, check **EW tab band bars**, **F10 → Live C2 Attack Targets**, and Red `Kiev`/`Slava`/`Udaloy` radar range vs. Blue `F/A-18A`, then switch Blue `EA-37B` to **`Hybrid`**, then **`Radar EA`**. | **`C2 Attack`**: `Air Search (Low/Mid)` shows full C2 band power (`~87%` Wide / `100%` Focused) while `Fire Control` & `Missile Seekers` show `0% (inactive)`; `0%` radar range loss; full C2 disruption in F10. **`Hybrid`**: beam turns **teal/amber**, all bands active, both radar blinding (`65%`) and C2 disruption (`65%`) active. **`Radar EA`**: beam returns to standard EW cyan/purple, full Growler-equivalent radar blinding (`100%`), C2 disrupted count drops to `0`. | |
| **CC-05** | M1 | In **`C2 Attack`** mode (`Hdg 090°`, Port cheek toward North), open **F10 → Dynamic EW** and check **Selected Unit (`Active Face`)** and **Live C2 Attack Targets** (`Sovremenny` at `171 nmi` disrupted via `usaf_ea37b_bl3_port`). Now turn Blue `EA-37B` to **`Hdg 000°`** (Nose toward North, `60°` / `150 nmi` / reduced power), then **`Hdg 180°`** (Tail toward North), then **`Hdg 270°`** (Starboard cheek toward North). | Broadside (`Hdg 090°` `usaf_ea37b_bl3_port` & `Hdg 270°` `usaf_ea37b_bl3_starboard`): `Sovremenny` at `171 nmi` is **disrupted** and `Kiev`/`Slava`/`Udaloy` suffer peak load (`P=35kW G=12 R=250nm`). Nose-on (`000°`, `usaf_ea37b_bl3_nose`) & Tail-on (`180°`, `usaf_ea37b_bl3_tail`): `Sovremenny` drops **out of range** (`> 150 nmi`) and disruption severity on the `~65 nmi` SAG drops noticeably (`P=10kW G=8 R=150nm`). | |
| **CC-06** | M1 | Keep Blue `EA-37B` in **`C2 Attack`** close to Blue `E-2C` (`UHF` radar ON) and check `E-2C` **Incoming Spectrum Picture** (Friendly EMI), then compare against a friendly X-band radar. | `E-2C` (`UHF` primary C2 band) shows Friendly Co-Band EMI when inside the active beam, while higher non-transmitted X/Ku bands take zero EMI from pure `C2 Attack`. | |
| **CC-07** | M1 | Use F10 **©** to order Red `EA-37B` to jam Blue `Ticonderoga` & `Bunker Hill` in **`C2 Attack`** mode. Inspect Blue `Ticonderoga` **Electronic Warfare → Incoming Spectrum Picture** and *Sea Power*'s native **Engagement Board**. | Blue `Ticonderoga` displays the **`C2 disruption · Light / Heavy / Severe [hover]`** badge with Orient/Acquisition multipliers, Local Plot, and Deconfliction status. Native **Engagement Board** reflects stretched Orient/Acquisition times, fewer concurrent orient slots (min `1`), and lost deconfliction/datalink tier; automatic CIWS mounts (`Phalanx`) remain capped at `<= 1.15×`. | |
| **CC-08** | M1 | Cease jamming on Red `EA-37B` (or toggle it to `Radar EA`). | Blue `Ticonderoga`'s incoming **C2 disruption** badge clears within `~1 s` and Engagement Board timings/deconfliction immediately recover. | |
| **CC-09** | M1 | Jam Red `Kiev` (`66 nmi` North) in **`C2 Attack`** (`Heavy`/`Severe`) while Blue `F/A-18A` approaches inside detection range. Watch F10 `launch delays` counter and `Kiev` flight deck. | F10 `launch delays` increments as AI CAP/airstrike launch checks are throttled (`20 s` Heavy / `45 s` Severe), slowing carrier response without permanently bricking the deck. | |
| **CC-10** | M1 | Jam Red `Slava` + `Udaloy` (`Free`) in **`C2 Attack`** (`Heavy`/`Severe`) while flying Blue `F/A-18A` into missile range and checking Red peer datalink & salvo allocation. | Red peer datalink degrades/severs (`Datalink / CEC` & `PeerJam` in F10), and `Slava` + `Udaloy` lose target deconfliction (both engage independently rather than coordinating). | |
| **CC-11** | M1 | On Red `EA-37B`, leave it under AI control (`Auto` / jamming Blue `Ticonderoga`), and fly a Red/friendly strike aircraft within `40 nmi` of `Ticonderoga` (`AAW > 0`). Wait `~20 s`. | AI `EA-37B` starts in `C2 Attack`, automatically shifts to `Hybrid` while friendly aircraft are inside `40 nmi` of the AAW target, and returns to `C2 Attack` once clear. | |
| **CC-12** | M2 | Order Blue `EA-37B` (`Hdg 090°`, Starboard cheek South) to jam Red `SA-8` #1 / #2 (`~5.9 nmi` apart) in **`C2 Attack`**, then fire Blue `A-7E` `AGM-45` at `SA-8` #1. | `SA-8` sites suffer extra Counter-ARM reaction & blink handoff delay (`+2–8 s`) and remote link disruption (`> 5 nmi`), degrading blinking coordination. | |
| **CC-13** | M2 | In M2, jam Red `P-35` (`RadarsActive=False`) and `SA-10` in **`C2 Attack`** (`Severe`), then fire `AGM-88A` from `F/A-18A` to trigger Red `RaiseAlert` and umbrella checks. | F10 `deferred alerts` increments as `P-35` delays alert-driven radar activation (`15–30 s`, unless an inbound weapon is locally observed), and remote `SA-10` umbrella cover (`> 5 nmi`) breaks under Heavy/Severe C2 disruption. | |
| **CC-14** | M1 | Click **Reload External Profiles** in **F10 → Dynamic EW** while Blue `EA-37B` is manually set to **`Hybrid`**. | Profiles reload cleanly (`0` warnings), manual **`Hybrid`** mode survives reload, and toggling **`C2 Attack`** OFF in F10 immediately restores standard `Radar EA` behavior with zero errors in `BepInEx/LogOutput.log`. | |
| **CC-15** | M1 | Disable native **OODA / Reaction Time** in *Sea Power* difficulty settings, reload M1, and run Red `EA-37B` against Blue `Ticonderoga` (`C2 Attack`). | Hover tooltip on Blue C2 badge confirms `Reaction time disabled by difficulty. Local plot and deconfliction unchanged.` (SPEAR never forces OODA on), while datalink/CEC jamming, Counter-ARM penalties, and AI launch/alert delays still operate normally. | |
