# CEC 02 — Module Damage

[Mission INI](../../tests/manual/SPEAR-CEC-02-Module-Damage.ini) · [Simulation rule](README.md#simulated-cec-module) · Player reported 9 passes and one fixture failure on 2026-12-13

Open **Single Missions → SPEAR CEC 02 - Module Damage**. Pause as soon as the five friendly ships appear. No opposing units or aircraft are present. All five ships start on Hold. Read the table from west to east. The intended build is **d15f987**, DLL SHA-256 `D260FAD12E04FD2B17804D217E648887B20390E7B5098987BD0E093FBA108619`.

**Build check.** Enable SPEAR with built-in CEC and EW, and disable their standalone counterparts. Select CG-47 and open **Alt+F10** or **Ctrl+F10**. Look for **Simulated CEC module**. If that line is absent, stop and check the build and CEC ownership. If it says **Simulation disabled**, check `[CEC.Simulation]` → `RadarDamageDisablesLink = true` and restart. The older CEC 01 acceptance is separate.

## First manual run · 2026-12-13

- **Case 03 — preset ineffective in the reported run.** The five ships loaded. The player reported that the requested starting damage did not appear and applied damage manually to CG-49. The two screenshots show the later state only. Use the presets as labels for comparison, not proof of initial damage.
- **Simulation acceptance pending.** The installed DLL matched the earlier CEC 01 build (`1187E23B…`). The log showed built-in CEC and EW active. The EW screenshot shows the older “Clear (4/4 peers linked)” label. This run cannot establish a pass or failure for the simulated module.
- **Retest:** Preserve a separate save of the manually damaged state if possible. After loading the intended build, verify the module line and recheck the native condition after loading the save. If the condition did not persist, mark the corresponding comparison inconclusive.

## Player retest · 2026-12-13

The player reported all module checks passed after the build update. The starting damage presets still failed, so damage was applied manually. The player also found the all-or-nothing rule too severe. These results describe the original rule only. No individual starting conditions are inferred from the report.

## Starting lineup

| From west | Hull | Requested starting damage | Initial radar setting | Purpose |
|---|---|---|---|---|
| 1 | CG-47 | None | On | Intact control |
| 2 | CG-48 | None | Off | Power-off control |
| 3 | CG-49 | Minor | On | Preset check A |
| 4 | CG-50 | Medium | On | Preset check B |
| 5 | CG-51 | Heavy | On | Preset check C |

**Check the actual state first.** In the installed game assembly, `SceneCreator.ReadAndParseSharedUnitData` parses `Damage` into `SharedUnitData._damage`. The managed code scan found no subsequent direct read of that field. A preset may have no effect and never guarantees damage to a particular entry. The five hull references use the first five variants of the same stock class. Workshop overrides may change their labels or equipment.

For each ship, compare the game's **Damage Control** panel with **Simulated CEC module** and **Electronic Warfare → Incoming Spectrum Picture**. Record the game evidence before reading the simulated verdict. A unit-wide damage label or an entry marked Off alone is insufficient. The separate **Native link health unknown** text is expected. Keep EW interference out of the comparison. No fixed peer count is required.

## Test table

Use **Pass**, **Fail**, **N/A** or **Inconclusive**. Do not award a damage pass for an intact ship. If the presets have no visible effect, record that in 03, finish the control checks, and use an existing save with independently visible damage for 04–07 and 10. If no such save exists, mark those checks N/A.

| ID | Action or prerequisite | Expected result | Actual / verdict |
|---|---|---|---|
| 01 | Select intact CG-47. | **No radar damage**. The configured profile and observed counts are visible. | **Pass — player report** |
| 02 | Select intact CG-48. Confirm the off setting took effect. | Entries may read Off. **No radar damage** remains. If the game ignored the off setting, mark this comparison inconclusive. | **Pass — player report** |
| 03 | Inspect CG-49, CG-50 and CG-51 separately. Record starting conditions below. | Record whether presets applied. No change to the simulated module for hull-only damage. This row checks the fixture. | **Fail — preset** |
| 04 | Find a unit with one independently confirmed damaged radar and other entries intact. | **Offline (radar damage)** even when that entry remains powered. The configured profile stays unchanged. | **Pass — player report** |
| 05 | For the same unit, compare the EW card and hover text. | **Simulated CEC offline** appears separately from EW interference. A clear peer count is not presented as an established connection. | **Pass — player report** |
| 06 | Observe partial recovery while another qualifying damage grade remains. | The simulated module stays offline. | **Pass — player report** |
| 07 | Observe the last qualifying grade clear. | **No radar damage** returns. A powered-off entry may remain off. No connection is promised. | **Pass — player report** |
| 08 | Switch between the affected unit and an intact control, then reopen the panel. | The display follows the selected unit. No stale outage carries over. | **Pass — player report** |
| 09 | Reload CEC 02 and inspect CG-47 again. | Current condition determines the display even when unit IDs repeat. | **Pass — player report** |
| 10 | Optional. Compare the same damaged save after disabling the simulation and restarting. Restore the original setting afterward. | **Simulation disabled**. No simulated outage appears on the EW card. | **Pass — player report** |

| Hull | Game condition / time | Simulated CEC module | EW card | Verdict |
|---|---|---|---|---|
| CG-47 | | | | |
| CG-48 | | | | |
| CG-49 | | | | |
| CG-50 | | | | |
| CG-51 | | | | |

For a discrepancy, include the case ID, hull, game time and a screenshot of the native condition beside the CEC overlay. Record any use of a different save. This fixture does not independently verify connection health, Workshop coverage or standalone ownership.
