# First ESM pass — manual test sheet

Open **Single Missions → SPEAR ESM 01 - Passive Intercepts**. This [manual fixture](../../tests/manual/SPEAR-ESM-01-Passive-Intercepts.ini) adapts DynamicEW P8-TC01. Blue has one Ticonderoga and Red has one Tu-16P. The mission does not start jamming automatically.

Enable SPEAR, disable **Sea Power Dynamic EW** (DynamicEwMod) in the mod list and restart Sea Power. Check the latest startup in `BepInEx/LogOutput.log` for `[EW] Built-in active`. If it says `[EW] Standalone detected`, stop here. The SPEAR card numbers its rows and shows the progress percentage without opening details. Avoid revealing all contacts. Use the mission clock at 1× and leave both sides on weapons hold.

Right-click Ticonderoga and open **Radio Routine → Electronic Warfare**. Find **Passive intercepts** below **Incoming Spectrum Picture**. Use the F10 **©** control to give the Red aircraft its jammer order toward Ticonderoga or cancel it. Return to Blue before reading the card and map. If the aircraft is already jamming, cancel first and reload for a clean start.

| ID | Action | Expected result | Actual / pass / fail |
|---|---|---|---|
| 01 | Start with Blue listening and the jammer off. | **No jammer intercepts**. | |
| 02 | Start the jammer. Pause on the first report and record the time. | **Unknown jammer**, bearing and **Signal detected**. No aircraft name or exact distance from the spectrum card. A band or **Band unconfirmed** is valid. | |
| 03 | Resume until progress appears. Open **Intercept details**. | Percentage rises in the summary and agrees with details. No duplicate report for the same emitter. | |
| 04 | Cancel before completion. Wait several scans. Record the first paused percentage and bearing, then wait another 10 mission seconds. | **Last heard** age increases. Paused percentage and bearing stay fixed. | |
| 05 | Restart before the retention limit. | Progress resumes without credit for silence. | |
| 06 | Continue reception until classification completes. Record the time. | The emitter name appears. Platform stays unknown without separate evidence. | |
| 07 | Inspect the native map while the passive report is the displayed source. | **Unknown jammer** before classification and **Jammer classified** afterwards. If another source owns the label, mark this check inconclusive. | |
| 08 | Cancel and watch **Last heard**. Wait for the row to disappear before restarting. | Default expiry is 120 mission seconds from last reception. Fresh reporting starts without the previous percentage. If the row persists, record the displayed age and the configured retention. | |
| 09 | Reload. Establish independent platform identification before starting the jammer. | The known aircraft name survives. Once classified, the emitter name is also shown. | |

## First pass accepted on 2026-12-12

The player accepted the jammer identification fix and Passive intercepts card. A dedicated receiver switch is outside this pass.

| Cases | Result | Build tested |
|---|---|---|
| TC-01 through TC-07 and TC-09 | Player reported passes | Standalone DynamicEW 0.6.1. SPEAR yielded EW ownership on this run. |
| TC-08 | Player confirmed expiry and fresh progress after retest | Built-in SPEAR EW, 65 patched methods and zero patch errors. The earlier standalone run lacked the retention setting. |

The SPEAR retest screenshot shows the same bearing as 338° in Incoming Spectrum Picture and -022° in Passive intercepts. This is a separate display discrepancy.

For the separate multiple-listener regression, use the existing **DynamicEW P4-TC01: Datalink Tiers & Strobe Triangulation** mission with SPEAR still active. A location estimate alone should not identify the aircraft. The single-receiver fixture cannot demonstrate this or guarantee simultaneous reports from multiple emitters on one platform.

For failures, capture the test ID, mission time, card and native contact label. Record the relevant EW errors from `BepInEx/LogOutput.log` if the card is missing.
