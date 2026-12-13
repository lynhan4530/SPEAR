# CEC 03 — Progressive Degradation

Open **Single Missions → SPEAR CEC 03 - Progressive Degradation** and pause. Use the current SPEAR build with built-in CEC and EW active. The **SPEAR simulation** block under **Alt+F10** shows the intact count, configured and effective roles, and delay. Use **Radio Routine → Electronic Warfare → Incoming Spectrum Picture → Datalink / CEC** for EW status. [Mission INI](../../tests/manual/SPEAR-CEC-03-Progressive-Degradation.ini)

## Starting lineup

| Unit | Starting position | Use |
| --- | --- | --- |
| Nimitz (CVN-68) | Center | Three-radar test subject. Expected air-search entries are SPS-48, SPS-49 and SPN-43. Use SPS-67 and an MK-95 as exclusion controls. |
| Ticonderoga (CG-47) | About 13 nmi east | Intact power-off control and near peer. Turn its search radar on when it should supply the track. |
| Yorktown (CG-48) | About 110 nmi west | Far peer for the range cutoff. Keep its search radar off during comparisons that use Nimitz as the source. |
| Belknap-class DLG | About 6 nmi west | Stock Tier 3 and exact-half control. Expected air-search entries are SPS-48 and SPS-37. |
| Los Angeles-class SSN | South of the formation | Unknown control. Its BPS-14/15 is surface-search. |
| Tu-22M2 and Tu-16P | Approaching from the north | Use the Tu-22M2 as the air contact and the Tu-16P for the EW comparison. |

The stock definitions supply the expected roster and radar counts. Check the actual counts at startup since active mods can override equipment. The ships start undamaged. Run the clean checks before creating damage.

## Apply damage and repair

1. Select the ship and pause. Open **F10 → Menu → Damage → UI: Off** to turn on **Damage Control (Test UI)**. Move the panel if it overlaps the CEC diagnostics. Use **Manual** in that panel if automatic repairs are clearing the states during the comparison.
2. Right-click the specific system row until its observed damage grade changes from undamaged. The control applies one damage unit per click. Use the grade rather than a fixed click count. Middle-click the same row to repair it. These controls come from the installed game's Damage Control Test UI.
3. Confirm each changed system in the game, then check the SPEAR simulation. For the network rows, advance at **1×** and keep the same air contact in **Target Evaluation**. If the debug panel is unavailable, use a save with independently verified system damage and mark any unreproduced rows **Inconclusive**.

## Automated CEC 03

Use a dedicated QA session after the player has released the game and Sea Power is closed. The [matrix runner](../../tools/run_qa_matrix.py) refuses to replace a running session. From the SPEAR root, run

```powershell
python -B tools/run_qa_matrix.py --case SPEAR-CEC-03
```

This runs all twelve rows in one integrated mission. The [runner case](../../tests/qa/SPEAR-CEC-03.json) starts the [QA copy of the mission](../../tests/qa/SPEAR-CEC-03.ini) and checks startup health. The [capture and replay code](../../tools/cec_qa.py) then drives the [temporary bridge](../../tools/CecProbe.cs). Running the JSON by itself covers startup only.

- The bridge checks the process, paused mission, roster and selected system index. It applies native light damage and repairs one instance at a time. It records the actual grades, power, SPEAR state and rendered simulation labels. It restores automatic damage control and the CEC window setting during cleanup.
- TC-06 and TC-08 sample SPEAR's shared track query at each advancing frame at 1×. TC-06 also verifies that an already-held shared track stays visible across the `3/3 → 2/3` transition before resetting to a fresh acquisition for the 4 s trace. The trace starts in the same paused mission instant as the acquisition start. TC-06 also waits five wall seconds at +2 mission seconds. The checks require the intended source, no local sight, a stable band and first visibility on the first sample at or after the deadline. A gap above 0.25 mission seconds makes the trace inconclusive.
- TC-12 compares both endpoint loads and the actual pair result at the same paused instant. Missing active interference, a zero baseline, an immune link or changed inputs leave the numeric comparison inconclusive.

Each capture writes `integrated/cec03/results.json` under its `dist/qa-<batch>` folder, with one **PASS**, **FAIL** or **INCONCLUSIVE** per row. Review `observations.json` and the adjacent screenshots for the raw readings and layout. The checks read UI text and do not judge clipping or overlap. A partial run cannot pass. The matrix runner closes its dedicated session and verifies restoration of staged files. See [recovery instructions](../Shared/AIO_INTEGRATION.md#unattended-matrix) if interrupted.

Replay a completed capture offline with

```powershell
python -B tools/spear_qa.py replay dist/qa-<batch>/integrated integrated --case SPEAR-CEC-03
```

### Automated live results · 2026-12-13

**12 passed, 0 failed, 0 inconclusive** on the earlier build before the held-track preservation and `LaunchTimeCecPatch` fixes (a live re-run of TC-06 for the updated held-track behavior is pending; offline tests and simulated runner checks pass). The integrated mission ran at 1× in process 22316 with SPEAR.Game SHA-256 prefix `729A4FC8EB93` and temporary QA bridge prefix `F23C87919A5C`. The first launch failed before the mission because Mono initialized the CEC lookup before SPEAR loaded. The bridge now defers that lookup. The corrected launch registered all four pillars with zero patch errors. BepInEx reported its existing Unity log writer error. The game log, screenshots and bridge observations were available.

| Case | Verdict | Live observation |
| --- | --- | --- |
| TC-01 | PASS | Nimitz showed 3/3, 100%, Tier 2, ×1 and +0 s. |
| TC-02 | PASS | CG-47 had 0, 3 and 0 active as power changed. Availability stayed at 3/3 and Tier 2. |
| TC-03 | PASS | Light damage and repair on SPS-67 and one MK-95 separately left availability at 3/3. |
| TC-04 | PASS | Baton Rouge had zero qualifying entries and showed Unknown, ×1 and no added delay. |
| TC-05 | PASS | Light damage on SPN-43 produced 2/3, 66.7%, Tier 3, ×0.667 and +4 s. |
| TC-06 | PASS | Last hidden at +3.994 s, first visible at +4.002 s across 474 samples. The clock held at +2.003 s for 5.00 real seconds and the track remained hidden. |
| TC-07 | PASS | Both peers were in range at 3/3. At 2/3 the limit was 100.0 nmi. The 13.0 nmi peer was inside and the 110.1 nmi peer was outside. |
| TC-08 | PASS | At 1/3, Receive-Only blocked outgoing sharing. The incoming track was hidden at +11.994 s and visible at +12.001 s across 1,270 samples. |
| TC-09 | PASS | Belknap showed 1/2, exactly 50.0%, configured Tier 3, effective Receive-Only and +12 s. Repair restored Tier 3. |
| TC-10 | PASS | At 0/3, Offline blocked both directions and the EW card identified a simulated outage. |
| TC-11 | PASS | With power off, repairs restored 1/3, 2/3 and 3/3 with delays of 12, 4 and 0 s. Full recovery restored unlimited reach and immediate track visibility. |
| TC-12 | PASS | At the same paused instant the Nimitz load changed from 0.04248535 to 0.06372803 (1.50×). The peer stayed at 0.00315750. Both EW tooltip percentages matched. |

The two timing traces queried the Tu-22M2 (ID 61) on every advancing frame. The receiver had no local sight and the intended source maintained sight throughout. The screenshots show the overlay's automatic nearest contact, Tu-16P (ID 60). They document the displayed roles and delays. Timing comes from the shared track query, so the exact frame when the UI would display ID 61 remains unverified.

The runner closed the QA session and verified all 16 original file states. Replay reproduced all twelve verdicts. Local evidence is in `dist/qa-cec03-1797130955260/integrated/cec03/` with 27 screenshots, `observations.json` and `results.json`. The batch root contains `restored.json` and `focused.json`.

## Earlier manual run · 2026-12-13

Session 8856 ran CEC 03 from the game's temporary mission file. The initial roster and mission name matched. The log recorded 31 built-in CEC patches and 66 EW patches with zero patch errors. The session stayed open. CG-47's power test advanced the clock by 2.025 mission seconds at 1×. The final observation was paused at 10:03:56Z with CG-47 selected and its search radars off.

The bridge loaded in session 8856 exposed power, inoperability and destruction flags. It lacked per-system damage grades, damage controls and the SPEAR timer. The CEC overlay was closed in the bridge captures. The bridge queried DynamicEwMod.dll for EW and peer reports while SPEAR hosted the active EW code. Local captures and telemetry are under `dist/qa-cec03-session-8856/`.

**Offline checks.** All 21 CEC tests passed on a DLL with the same hash as the installed file. With simulated count inputs, 3/3 → 2/3 → 1/3 → 0/3 returned Tier 2 → Tier 3 → Receive-Only → Offline. The reverse input sequence restored the roles. At 1/2, Tier 3 became Receive-Only. Timer checks passed at 4 and 12 s. The 2/3 range calculation returned 100 nmi and a synthetic EW load of 0.4 became 0.6. The table below records live evidence only.

## Test table

Record the selected unit, observed system grades, mission time, and actual result. Use **Pass**, **Fail**, or **Inconclusive**.

| ID | Action | Expected result | Actual / verdict |
| --- | --- | --- | --- |
| 01 | Select intact Nimitz. Check configured and effective roles. | **3/3, 100%**, configured Tier 2 effective Tier 2, EW resistance and range ×1, +0 s. | Partial. Nimitz selected. SPS-48 and SPS-49 on, SPN-43 off. The live 3/3 line was unavailable. |
| 02 | Select CG-47 and verify its radars are off. Turn its search radars on, read availability again, then turn them back off. | The observed power changes. Both states show **100%** and retain the configured tier. | Partial. CG-47 air-search active counts were 0 → 3 → 0. EMCON returned to On. The simulation percentage was unavailable during the power cycle. |
| 03 | On Nimitz damage only SPS-67, then one MK-95. Verify each grade separately and repair both before continuing. | **3/3, 100%** for both controls. | Untested. The bridge exposed no per-system damage or repair command. |
| 04 | Select the Los Angeles-class submarine. | **Unknown** because it has zero qualifying entries. | Partial. Baton Rouge SSN-689 had only BPS-14_15. The Unknown label was unavailable. |
| 05 | On Nimitz damage SPN-43 only. Keep SPS-48 and SPS-49 intact and on. | **2/3, 66.7%**, Tier 2 → Tier 3, EW resistance and range ×0.667, +4 s. | Inconclusive. SPN-43 was off, operable and present. Its damage grade was unavailable. No confirmed 2/3 state. |
| 06 | While paused, confirm **2/3** on Nimitz. Select CG-47 with its search off and only Nimitz tracking the Tu-22M2. Keep **Target Evaluation** on that contact and time the first eligible update. | Nimitz appears after +4 mission seconds. Pause midway and verify the timer stays at the same mission time. | Partial. At 10:03:54Z the player capture showed CG-47 local sight false, Nimitz at 13.0 nmi and unlimited maximum. [Live timing inconclusive](#tc-06-timing). |
| 07 | Compare the reach shown from CG-47 and CG-48 while Nimitz tracks the contact. Repeat at 3/3 and restore 2/3 before the next row. | At 2/3, the ship-to-ship maximum is about **100 nmi**. CG-47 is in reach and CG-48 is out of reach. At 3/3, both pass the range check. | Partial. Live coordinates gave 13.0 and 110.0 nmi. The degraded reach cutoff was unobserved. |
| 08 | Damage SPS-49 on Nimitz as well. For outgoing, keep CG-47's search off and confirm Nimitz still sees the target. For incoming, turn CG-47's search on, turn Nimitz's search off, and select Nimitz. | **1/3, 33.3%, Receive-Only, +12 s**. Nimitz stops supplying the track. With CG-47 as the only eligible source, Nimitz can receive it after +12 mission seconds from the first observed eligible update. | Untested. No confirmed 1/3 state or timed reverse direction. |
| 09 | On the Belknap-class DLG, damage one of its two qualifying radars. | **1/2, 50.0%, Receive-Only, +12 s**. Configured Tier 3 remains visible. | Untested. Belknap present with both search radars off. No confirmed 1/2 damage state. |
| 10 | Damage SPS-48 on Nimitz while the other two still show damage. | **0/3, 0%, Offline**. CEC peer sharing stops in both directions. EW identifies the simulated outage separately from interference. | Untested. No confirmed 0/3 state or offline card. |
| 11 | Middle-click repair SPS-48, then SPS-49, then SPN-43 one at a time. Leave power off when checking condition and re-enable the source radar for the track check. | Availability returns through **1/3 → 2/3 → 3/3**. The delay changes **12 s → 4 s → 0 s**. At full recovery, the next eligible track update has no added delay. | Untested. No live repair sequence. |
| 12 | Use the QA bridge's `order_jam` with the Tu-16P targeting Nimitz. Repeat the Nimitz-to-CG-47 comparison with jamming active. Compare 3/3 with 2/3 at matching positions and jammer settings. | A nonzero EW load at Nimitz is **1.5×** its baseline when its resistance falls to 2/3. CG-47 keeps its own resistance factor. The tooltip shows Nimitz's availability. If observing pair-wide worst load, use the 1.5× check only when Nimitz is the limiting receiver in both runs. | Blocked. Both EW telemetry queries failed on the standalone DLL lookup. No matched live load measurements. |

For rows 06–08, keep the other Blue search radars off and verify the intended source is the consort shown. Compare effective reach only after the added delay. Start the timing run with the target already visible to the source and keep the receiver's **Local Radar Sight** false. For row 12, an EW-clear peer list alone does not measure resistance. Use numeric EW diagnostics with an active, non-immune link or record the quantitative check as inconclusive.

### TC-06 timing

The +0 s at the top of CG-47's panel describes CG-47. Select Nimitz to check its own **SPEAR simulation** line. Two powered radars alone cannot establish 2/3 availability. The QA bridge reported SPN-43 off and exposed no damage grade. The screenshot showed an unlimited maximum and Tier2_MidcourseRescue. With Nimitz at 2/3, expect about 100 nmi maximum and Tier3_TrackRelay.

For a fresh run, confirm Nimitz at 3/3 first. Pause, repeat row 05, then check for 2/3 and +4 s before switching to CG-47. At the same paused mission time, verify the Tu-22M2 is the evaluated contact and the consort is initially absent. Resume at 1×. Pause at +2 s, wait five real seconds, then resume. Record the mission clock when Nimitz appears. If the pair was already being evaluated before the clock was recorded, repeat from a fresh transition.

**Offline timing passed.** On the DLL matching the installed file (SHA-256 prefix `729A4FC8EB93`), the 2/3 delay held visibility false at repeated +2 s samples and +3.999 s, then true at +4.000 s. The subsequent automated live run measured the first visible sample at +4.002 s.
