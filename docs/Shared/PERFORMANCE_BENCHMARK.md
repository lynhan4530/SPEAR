# Stage 1 performance and acceptance

On 2026-12-12 the integrated package averaged **106.37 FPS**, down **1.55%** from the four standalone mods on this fixture. The difference stayed below the 5% investigation threshold. The range of the three standalone windows includes the integrated mean. This single mission does not establish a performance difference across other hardware or larger scenarios.

## Measurements

| Profile | FPS by 60 s window | Mean FPS | vs baseline | Mean frame ms | Peak frame ms | Heap MiB | Used MiB | GC 0 / 1 / 2 |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| baseline | 109.90 / 105.26 / 108.96 | 108.04 | reference | 9.36 | 173.76 | 624.40 | 573.57 | 16 / 16 / 16 |
| disabled | 103.57 / 109.49 / 106.05 | 106.37 | -1.55% | 9.46 | 192.34 | 603.94 | 585.61 | 16 / 16 / 16 |
| mixed | 109.10 / 109.54 / 109.03 | 109.23 | 1.10% | 9.22 | 153.39 | 621.41 | 604.49 | 16 / 16 / 16 |
| integrated | 106.21 / 106.31 / 106.59 | 106.37 | -1.55% | 9.45 | 122.33 | 637.80 | 618.05 | 15 / 15 / 15 |

- Live build [eb0f722](https://github.com/lynhan4530/SPEAR/commit/eb0f722fc4beb5dbeeba84729d8f20c87e5c5982) (checkout at QA time was d419c11, with documentation updates only), Release `SPEAR.Game.dll` SHA-256 `DAE102C643FBB6D80D436400A7149830DF0758819217BDD75828173EFC0D9352`.
- Intel Core i5-11400F, NVIDIA GeForce RTX 4060, 1920 × 1080. Sea Power 0.9.3-261116, Unity 6000.0.85, BepInEx 5.4.23.2, Keel 0.9.0. Each launch used the same saved graphics settings and the same supporting mods.
- Restart for each row in table order. Load [SPEAR-AIO-Network](../../tests/qa/SPEAR-AIO-Network.ini) paused through SeaPowerAgyMCP, dismiss briefing, select Ticonderoga and capture the initial view. Screenshots confirmed matching ship framing and tactical inset. Run the untouched mission at 1× for 30 seconds, then three consecutive 60-second windows. Run scripted case actions separately.
- Poll `get_perf_snapshot` on a one-second wall-clock schedule. Use the initial reading for GC counters, then average 180 current FPS, rolling average frame time and Mono heap and used memory readings per profile. Peak is the largest reported rolling maximum. GC values are final minus initial collection counts. Percentages use unrounded means. Sampling jitter reached 1.16 seconds. Windows share one launch per profile and are not independent trials.

## Regression matrix

| Profile | Active owners | Passing cases |
| --- | --- | --- |
| Baseline | All four standalones, all four SPEAR pillars yielded | Network, RCS, IR |
| Disabled | No standalone or built-in hooks | IR smoke check |
| Mixed | Built-in CEC and EW only | IR smoke check, Network |
| Integrated | All four built-ins, no standalones | RCS, Network, IR |

All nine final cases passed using the [paired fixtures](../../tests/qa/) and SeaPowerAgyMCP’s `run_qa.ps1 -File`. The first baseline attempt reloaded the same network mission after timing and reached the main menu with zero units. The failed unit lookup left a bridge error for both subsequent cases. A fresh baseline process passed all three unchanged cases. Switch fixtures first or restart after timing.

- Integrated RCS, IR, CEC and EW reported 17, 18, 31 and 62 patched methods respectively with zero patch errors. The mixed profile registered only the latter two. The disabled and mixed IR reports confirmed inactive IR.
- Five RCS loadout records matched standalone after ignoring instance IDs. IR returned Listed for P-8A and NoEntry for SH-60B in both active profiles. All three network checks showed three player participants with two peers each. The bridge’s global jammed-link counter varied between snapshots.
- BepInEx logged `Unable to start Unity log writer` across profiles, also present in earlier logs. The BepInEx output log remained readable. Final case assertions reported zero bridge and DynamicEW errors.
- A temporary offline harness exercised the RCS overlay’s Update method with 256 simulated key and setting combinations, held frames and a second press. Physical Ctrl+Shift+F9 acceptance remains [pending](../RCS/INTEGRATION.md). The MCP bridge cannot inject keys.
- Closed the test process and restored the previous load order, configuration, local installation, mission files and bridge. Verified restored files by SHA-256. Temporary baseline mods and QA artifacts stay outside the package.
