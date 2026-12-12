# CEC 01 — Equipment diagnostics

Restart Sea Power with SPEAR enabled and standalone CEC disabled. Open **Single Missions → SPEAR CEC 01 - Equipment Diagnostics**. Pause once the units appear. Select the leftmost ship, Ticonderoga, close menus and press **Alt+F10** or **Ctrl+F10**. Look under **Shooter (Selected Platform)**. If the overlay is missing, check the latest startup in BepInEx/LogOutput.log for `[CEC] Built-in active` and zero patch errors.

The [mission](../../tests/manual/SPEAR-CEC-01-Equipment-Diagnostics.ini) uses three Blue vessels in a row from west to east and one Blue E-2C to the northeast. No opponents are present. Empty target and consort panels are expected. Use 1× when advancing time. No firing or forced damage is needed.

**Build** ac24da8 combines EW 127fdae and CEC 38e691d. Local DLL SHA-256 `1187E23BF364138FEC19E8E623C5F950CC84E4DAE8B8158CBEE38A0286C8A1BD`. Table parity and all four offline suites passed, including 16 CEC checks.

**Accepted 2026-12-12.** The player reported all 11 cases passed. Image numbers refer to the ten screenshots supplied with the acceptance report. The screenshots document selected states. The player confirmed the actions between them.

| ID | Action | Expected display | Actual / pass / fail |
|---|---|---|---|
| 01 | Select Ticonderoga and open the panel. | Configured and Observed appear side by side. The left shows source, tier and links. The right shows sensor counts and Link health unknown. | **Pass** — Images 1–2 show both columns and 13 entries on. |
| 02 | Choose **Show sensor details** and scroll. | Each entry has a number and state. Repeated names keep separate numbers. On + off + inoperable + destroyed equals the known count. Unknown slots are separate. | **Pass** — Image 2 shows 13 numbered rows, including repeated names. |
| 03 | Note a currently on entry. Use the game's normal on/off control for that entry. Resume briefly, then pause. | Once the game shows it off, its row reads Off. No new damage is inferred. The configured profile stays the same. | **Pass** — Image 3 shows six rows off. |
| 04 | Switch the same entry back on and allow any startup delay. | When the game confirms it is on, the row returns to On. No extra row appears. | **Pass** — Image 4 shows five of those rows back on. |
| 05 | Select Spruance in the middle, then the E-2C. | Unit name, profile and details refresh for each selection. Neither retains the previous unit's rows. | **Pass** — Image 5 shows five E-2C entries. Player confirmed Spruance. |
| 06 | Select the eastern fishing boat. | With stock profiles, Configured shows Fallback (Default Tier 3). A missing sensor list reads Sensor state unknown. If an external profile supplies the boat, record its name and mark the fallback check inconclusive. | **Pass** — Image 6 shows Shrimp Boat Blue with Default Tier 3 fallback, one on and one off. |
| 07 | Return to the cruiser. Collapse details, close and reopen, then expand and scroll. | Labels remain readable without overlap. No duplicate panel or stale boat profile. | **Pass** — Player confirmed reopening and scrolling. |
| 08 | Reload the mission and repeat 01–02. | Fresh counts agree with the new list. Slot numbers only identify entries within the current list. | **Pass** — Player confirmed reload. |

## Optional observations

| ID | Only if independently observable | Expected display | Actual / N/A |
|---|---|---|---|
| 09 | A system is reported inoperable or destroyed by the game. | Its matching row shows Inoperable or Destroyed. Destroyed takes precedence. A profile can remain configured. | **Pass** — Images 7–9 show distinct inoperable and destroyed counts. |
| 10 | The game confirms a repair. | The current row reflects On or Off as appropriate once operability returns. No repair history is implied. | **Pass** — Row 5 changes from Inoperable to Off in images 9–10. Player confirmed repair. |
| 11 | A separate scenario displays modeled horizon or reach values. | Estimated values carry Fallback. Missing data reads Unknown. | **Pass** — Player confirmed estimate labels separately. No estimate is visible in the supplied images. |

Use **N/A** for events you cannot observe. For any discrepancy, report the ID, selected unit, mission time, expected and actual text, and a screenshot with details expanded. A screenshot of 01 and 06 is especially useful for reviewing the layout.

## Screenshot observations

The configured profile stayed the same across images 7–10. Each snapshot accounts for all 13 entries.

| Image | On | Off | Inoperable | Destroyed |
|---|---:|---:|---:|---:|
| 7 | 11 | 0 | 1 | 1 |
| 8 | 8 | 0 | 2 | 3 |
| 9 | 5 | 0 | 3 | 5 |
| 10 | 5 | 1 | 0 | 7 |

Images 5 and 6 showed “RADARS ON” beside a category with 0/0 entries. The reporting follow-up addresses this separately from the accepted build.

## Reporting follow-up

The 11 passes above apply to the earlier build. These checks are pending on the new build. Reuse CEC 01 unless the row specifies a different fixture. Use **Alt+F10** or **Ctrl+F10** for CEC and the **Electronic Warfare** tab for EW.

| ID | Action | Expected | Result |
|---|---|---|---|
| R1 | Select the cruiser. Expand **Show game configuration** and **Show sensor details**. | Separate headings for the game records, SPEAR configuration and observed counts. Game records do not claim link health. | Pending |
| R2 | Switch between the aircraft and fishing boat. | Empty categories read N/A. The stock boat has zero game records and a fallback profile. No stale expanded rows. | Pending |
| R3 | Hover over **Datalink / CEC** on a clear pass. | The card counts evaluated peers. The tooltip lists EW assessments without a connected claim. | Pending |
| R4 | In a Workshop scenario, select a unit with multiple game records or a cross-package library entry. | One row per loaded slot. Missing records read unknown. An omitted source flag reads default. Long labels wrap without overlap. | Pending |
| R5 | Compare a single-unit scenario with an unavailable assessment when that setting is disabled. | A valid empty assessment reads No peers evaluated. A skipped assessment reads Unavailable. Tooltip agrees. | Pending |

## Simulated module follow-up

Use the [CEC 02 mission and results table](CEC_02_MODULE_DAMAGE.md) for the five-ship comparison. The original CEC 01 mission does not create damage. Use it for the intact controls. For damage cases use an existing game save with independently visible damage. Record the game condition, simulated status and EW card together. Mark unavailable cases N/A. The 11 earlier passes do not cover this change.

| ID | Observation | Expected | Result |
|---|---|---|---|
| D1 | Intact unit, then an ordinary power-off change | No radar damage in both states. Observed power can change. | Pending |
| D2 | One damaged radar among several intact entries | Simulated CEC module offline. Configured profile stays unchanged. EW identifies the simulated outage separately. | Pending |
| D3 | Multiple damaged entries, then partial recovery | The outage remains while any qualifying entry still has damage, even if operable. | Pending |
| D4 | Last damage grade clears while the entry remains off | No radar damage. Normal eligibility resumes without forcing a connection. | Pending |
| D5 | No radar data, then a different selection or save reload | Unknown without a simulated outage for missing data. No stale state on another unit. | Pending |
| D6 | Compare the same game state with the rule disabled | Simulation disabled and prior peer checks apply. | Pending |
| D7 | Check a Workshop unit, EW disabled, and standalone CEC ownership separately | Same rule for supported Workshop entries. CEC does not require EW. No built-in simulation when standalone CEC owns the pillar. | Pending |
