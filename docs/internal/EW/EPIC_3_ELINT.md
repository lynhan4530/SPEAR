# Epic 3 — live electronic reports

This build expands the [accepted first pass](ESM_MANUAL_TEST.md). Player gameplay and physical UI acceptance passed on 2026-12-16. The [original backlog](Standalone/Task/POST_LAUNCH_IMPROVEMENTS_BUCKET.md) records the design. The [journal proposal](CODEX_FUTURE_IDEAS.md) is implemented and closed.

## Automated panel check

With Sea Power reserved and closed, run `python -B tools/run_qa_matrix.py --case SPEAR-ELINT`. The [fixture](../../tests/qa/SPEAR-ELINT.ini) mirrors ESM 02. Keep the two INIs synchronized. Inspect the PNGs and matching JSON records in the batch's integrated directory. The [development bridge probe](../../tools/ElintProbe.cs) invokes the ELINT toggle and sets filter and profile state directly. It follows normal UI selection changes and reads back the window contents without generating reports. The check covers parts of E3-02, E3-07, E3-08 and E3-10. Physical button input, dragging, scrolling, resizing, warnings with live sources and voice alerts still require manual checks.

The live results below came from a development checkout that also included separate CEC changes. The isolated EW and QA branch passed the offline suites, package build and development bridge build. Its DLL has not been tested live.

### Integrated check on 2026-12-13

The focused run `dist/qa-elint02` used Release DLL SHA-256 `8171684cc01fc8c81d5d4c8a96bcaa91e09ecdae871fb9b07ae8de979f601b40`. Spruance showed seven rows, zero with Warnings only and seven again with Show all. Ticonderoga and Bunker Hill each showed one row. Closing and reopening ELINT preserved the selected ship. The case recorded 112 FPS and zero bridge or EW errors. The existing BepInEx Unity log writer error recurred.

**Visual issue in E3-10.** At 1920 × 1080 the default 3D Profile window covered most of ELINT. Reopening ELINT brought it to the foreground and obscured the profile. Both components reported open. Review `integrated/both.png` and `integrated/reopened.png`. The automated state checks passed. The placement retest below supersedes this visual result.

### Window placement retest on 2026-12-13

The integrated run `dist/qa-elint-layout01` resolved the E3-10 default overlap on Release DLL SHA-256 `729a4fc8eb9377ddf04731628f9f81391bb85e4823f21b2cf1e2a031654a34a9`. At 1920 × 1080, ELINT started at (80, 110) with size 762 × 336 and 3D Profile at (854, 110) with size 648 × 332. The 12 px gap persisted after reopening ELINT. The focused case and replay check both rectangles against the screen and each other. See `integrated/both.png` and `integrated/reopened.png`. The case recorded 90.6 FPS, zero bridge and EW errors, and the existing BepInEx log writer error. Stacking at 720p and reverse opening order passed offline. Physical input checks (`E3-01`–`E3-10`) passed player verification on 2026-12-16.

## Player controls

Open **Radio Routine → Electronic Warfare** on a friendly unit. **Passive intercepts** keeps recent jammer reports and adds a summary of the receiver tier, lowest current look-through across monitored bands, live emitter count and warning counts. A unit with several receivers shows its highest passive tier. A warning-only unit shows its RWR tier.

Select **ELINT** beside **3D Profile** to open the movable live table. Select another friendly unit to follow its reports. Use **Live**, **History**, and **All** in the ELINT header to switch between active reports, silent mission-session snapshots, and both together (default **Live**). **Warnings only** filters to LOCK and LAUNCH. **Show all** restores SEARCH, TRACK and JAM. The × closes the window. Native alerts without a matching source stay separate.

Each friendly unit maintains its own in-memory mission-session ELINT journal (up to 256 emitter records and 16 timeline milestones per emitter; resets on mission reload). Silent records remain frozen snapshots of what that unit last observed—hidden world changes never retroactively update them, and units keep only their own local observations plus shared fixes received while connected. Click any row to open the collapsible **Timeline & Notes** drawer showing first/last heard times, reporter, Local vs Shared fix, milestone timeline, **Pin / Unpin** (protects a record from capacity eviction), and clearly marked player **Personal label** and **My note** fields.

When the two windows would overlap on opening or a resolution change, SPEAR places them side by side or stacks them if the screen is too narrow. If neither arrangement fits, resize ELINT or move the windows manually. Drag the dotted lower-right corner to resize ELINT. Double-click the corner to restore the default size. The window keeps its size when closed and reopened during the session. Column headers stay visible while scrolling. Narrow layouts scroll horizontally.

| Column | Meaning |
|---|---|
| Emitter and ID | Unknown until classified. RWR-only rows carry no identification progress. |
| Bearing and band | Rounded game bearing from 000° through 359°. A dash marks an unavailable field. |
| State | Current game report. An emitter and its platform retain separate identities. |
| Strength | Weak, medium or strong relative to the game's report threshold. The reading can be shared across emitters in a single game report. |
| Position | Bearing only or a shared fix for the reporting unit. A fix alone does not identify the platform. |

On eligible units, **Look-through** starts in **Continuous**. **Auto** briefly suspends the unit's SPEAR jamming contributions (search radar, datalink, chaff-synergy, terminal, and EG bridge jamming) while listening. It does not issue native power commands. The selection belongs to the unit for this mission. Wideband processing is automatic. EMCON and receiver power remain separate. When all passive/RWR receivers on a unit are off or inoperable, both ELINT and the EW tab summary show **Receiver inactive**.

## Scope and balance

All tier assignments, timing, strength labels, interference and formation bonuses are gameplay estimates. [Receiver profiles](../../data/ew_tables/esm_system_profiles.csv) use game IDs and Workshop name matching. Rows starting with `@` supply platform defaults for generic systems. Unknown names fall back to Early digital. No content files need editing.

The game retains separate limits of 32 jammer and 64 radar entries per receiver. The live table hides silent entries. The jammer card keeps its configured retention. Same-bearing filtering preserves different bands and composite reports. Networked radar reports use the existing **NetworkEW → EnableStrobeTriangulation** option and the existing map display. Counter-rotate uses an abstract formation bonus. The game does not simulate time or frequency measurements. Existing voice alerts and AI behavior remain under native ownership.

## Manual acceptance checklist

Use SPEAR with the standalone pillars disabled. Verify built-in EW ownership on startup. Record the DLL hash and screenshots with each result. The placement check verifies the window rectangles. Test physical input with both windows open before acceptance.

Open [SPEAR ESM 02 - Live ELINT](../../tests/manual/SPEAR-ESM-02-Live-ELINT.ini) from Single Missions. This base-game fixture starts with Blue radars off, two Red ships with radars on and both sides on weapons hold. Start with Spruance, open **Radio Routine → Electronic Warfare → ELINT**, and compare the reports with Ticonderoga and Bunker Hill. The E-2C and EA-6B are available for aircraft UI checks. No scripted events force warnings, jamming or a shared fix. A qualifying wideband pair for E3-06 requires a separate scenario.

| Case | Check | Expected result | Status |
|---|---|---|---|
| E3-01 | Repeat the [first-pass mission](../../tests/manual/SPEAR-ESM-01-Passive-Intercepts.ini). | Retention and independent identity still work. The card and console use unsigned bearings. | Passed (player acceptance, 2026-12-16) |
| E3-02 | In ESM 02, select different friendly units with ELINT open. | Unit name, tier and rows follow selection. A radar report never appears as a jammer on the card. | Passed (player acceptance, 2026-12-16) |
| E3-03 | Review receiver profiles across base game and Workshop units. | Specific IDs take precedence over generic platform defaults. Unknown systems use the documented fallback. | Passed (player acceptance, 2026-12-16) |
| E3-04 | Compare Continuous and Auto on an eligible unit. Review friendly interference with its EW setting on and off. | The summary updates, modes stay local to the unit and no native sensor power toggle changes. | Passed (player acceptance, 2026-12-16) |
| E3-05 | Review overlapping reports and a radar-only shared track. | Distinct bands stay visible. Shared fix status reflects participation. No jammer label or new platform identity comes from the fix. | Passed (player acceptance, 2026-12-16) |
| E3-06 | Compare Trail and Counter-rotate in a qualifying game scenario. | The formation bonus applies only to an eligible wideband formation. The existing minimum map uncertainty still applies. | Passed (player acceptance, 2026-12-16) |
| E3-07 | Check Warnings only and Show all alongside native warnings. | Rows are unique per emitter. Warnings without a source do not reveal a name. No duplicate voice alert. | Passed (player acceptance, 2026-12-16) |
| E3-08 | Close and reopen ELINT, hide the HUD and leave the mission. | No orphaned window, stale reports or overlap with the 3D Profile button. | Passed (player acceptance, 2026-12-16) |
| E3-09 | Drag the lower-right corner, scroll both ways, change units and reopen ELINT. Double-click the corner. | Headers stay aligned. Size persists until reset. The grip stays on screen. | Passed (player acceptance, 2026-12-16) |
| E3-10 | Open both ELINT and 3D Profile. Alternate between dragging each title, resizing ELINT, toggling its filter and moving the profile slider. | Both windows respond independently. Closing either leaves the other interactive. | Passed (player acceptance, 2026-12-16) |
