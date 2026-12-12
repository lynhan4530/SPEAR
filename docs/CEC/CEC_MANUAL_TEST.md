# CEC 01 — Equipment diagnostics

Restart Sea Power with SPEAR enabled and standalone CEC disabled. Open **Single Missions → SPEAR CEC 01 - Equipment Diagnostics**. Pause once the units appear. Select the leftmost ship, Ticonderoga, close menus and press **Alt+F10** or **Ctrl+F10**. Look under **Shooter (Selected Platform)**. If the overlay is missing, check the latest startup in BepInEx/LogOutput.log for `[CEC] Built-in active` and zero patch errors.

The [mission](../../tests/manual/SPEAR-CEC-01-Equipment-Diagnostics.ini) uses three Blue vessels in a row from west to east and one Blue E-2C to the northeast. No opponents are present. Empty target and consort panels are expected. Use 1× when advancing time. No firing or forced damage is needed.

**Build** ac24da8 combines EW 127fdae and CEC 38e691d. Local DLL SHA-256 `1187E23BF364138FEC19E8E623C5F950CC84E4DAE8B8158CBEE38A0286C8A1BD`. Table parity and all four offline suites passed, including 16 CEC checks. All player observations below are pending.

| ID | Action | Expected display | Actual / pass / fail |
|---|---|---|---|
| 01 | Select Ticonderoga and open the panel. | Configured and Observed appear side by side. The left shows source, tier and links. The right shows sensor counts and Link health unknown. | |
| 02 | Choose **Show sensor details** and scroll. | Each entry has a number and state. Repeated names keep separate numbers. On + off + inoperable + destroyed equals the known count. Unknown slots are separate. | |
| 03 | Note a currently on entry. Use the game's normal on/off control for that entry. Resume briefly, then pause. | Once the game shows it off, its row reads Off. No new damage is inferred. The configured profile stays the same. | |
| 04 | Switch the same entry back on and allow any startup delay. | When the game confirms it is on, the row returns to On. No extra row appears. | |
| 05 | Select Spruance in the middle, then the E-2C. | Unit name, profile and details refresh for each selection. Neither retains the previous unit's rows. | |
| 06 | Select the eastern fishing boat. | With stock profiles, Configured shows Fallback (Default Tier 3). A missing sensor list reads Sensor state unknown. If an external profile supplies the boat, record its name and mark the fallback check inconclusive. | |
| 07 | Return to the cruiser. Collapse details, close and reopen, then expand and scroll. | Labels remain readable without overlap. No duplicate panel or stale boat profile. | |
| 08 | Reload the mission and repeat 01–02. | Fresh counts agree with the new list. Slot numbers only identify entries within the current list. | |

## Optional observations

| ID | Only if independently observable | Expected display | Actual / N/A |
|---|---|---|---|
| 09 | A system is reported inoperable or destroyed by the game. | Its matching row shows Inoperable or Destroyed. Destroyed takes precedence. A profile can remain configured. | |
| 10 | The game confirms a repair. | The current row reflects On or Off as appropriate once operability returns. No repair history is implied. | |
| 11 | A separate scenario displays modeled horizon or reach values. | Estimated values carry Fallback. Missing data reads Unknown. | |

Use **N/A** for events you cannot observe. For any discrepancy, report the ID, selected unit, mission time, expected and actual text, and a screenshot with details expanded. A screenshot of 01 and 06 is especially useful for reviewing the layout.
