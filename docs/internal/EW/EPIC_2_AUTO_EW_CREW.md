# Epic 2 Part B — Auto-EW Crew and AI EW Commander

## Controls

Open **Radio Routine → Electronic Warfare** on an eligible player unit. **Auto-EW** starts **OFF**. Amber means **ON**. Hover for the next regular CIC review, last change, C2 delay and manual locks. **Apply Grp** copies the switch to eligible player members of the formation. Already enabled members keep their locks.

Changing posture, jammer mode or focus, pod strategy, Surge or a fighter nose radar reserves that control for the player. Mode and focus share one lock. **Unlock** releases all locks. **Reset to Fleet Policy** also clears custom policy choices. Enabled crews resume at the next applicable review. Switching off and back on starts a fresh delegation.

In `BepInEx/config/com.spear.seapower.cfg`, section `[EW.AutoEwCrew]`, both `EnableAutoEwCrew` and `EnableAiAutoEwCrew` default to true. The first gates both sides. The second enrolls non-player units automatically. Non-player units without overrides default to Balanced, Wide and Auto independently of the player's Fleet Policy.

Live vessels, aircraft, helicopters and land units qualify with a steerable radar, an offensive/universal jammer, or a ship self-screening noise jammer (`_noiseJamPower > 0`, e.g., `AN/SLQ-32(V)3` — eligible for Focus Band & `Wide`/`Spot`, while Surge remains restricted to offensive/universal pods). Land sites receive posture decisions only. The crew never initiates a jam task or changes EA mission mode.

## Simulation rules

All numbers below are **[Gameplay Estimate]**. Both sides use `src/SPEAR.EW/Physics/AutoEwMath.cs`. The manager in `src/SPEAR.EW/State/EwAutoCrewManager.cs` ticks after C2 Attack every 0.5 mission seconds, freezes on pause and discards state on rewind.

| Part A crew index | Normal review (s) | Urgent review (s) |
| --- | ---: | ---: |
| 0 Conscripts | 30 | 8 |
| 1 Untrained | 26 | 7 |
| 2 Trained | 22 | 6 |
| 3 Veterans | 18 | 5 |
| 4 Elite | 14 | 4 |

Normal reviews include deterministic ±1.5 s jitter from unit ID and review number. Compass Call victim `OrientMult` scales both clocks and the remaining wait, bounded to 1–3.5×. Urgent reviews handle only probable ARM step-down, RF inbound within 15 nm and thermal cutoff. They leave the normal clock running.

| Control | Decision |
| --- | --- |
| Posture | Stealth while clear. Balanced on contact or warning. Burn-Through needs ≥25% jamming loss, no probable inbound ARM, no hostile track ≥45° off the dominant jammer inside steerable radar range and no fighter bus cap. |
| Focus and mode | Spot / Seekers for inbound RF within 25 nm, then Spot / Fire Control for observed tracking or a close identified SAM, otherwise Wide / Auto. Standby allocation leaves emissions unchanged. |
| Airborne pods | Eco Loiter while idle. While jamming, two pods and two threat bearings favor Auto Split. Otherwise use Full Corridor with screened friendlies or a SAM within 55 nm, Auto Split elsewhere. |
| Quiet Jamming | On the tactical fighter bus, silence active non-point-defense nose radars while jamming with no hostile air track within 15 nm. Restore only saved, operable sensors when jamming stops or air closes to 15 nm. |
| Surge | Require radiation plus inbound RF within 25 nm or screened friendlies with a SAM within 55 nm. Start at ≤40% heat, hold below 85% and stop on loss of need, silence, overheating or ≥85% heat. Between reviews the tick checks the cutoff after the urgent order cooldown. |

## Observation and precedence

- The roster supplies crew owners. The manager uses live hostile `LocalVehicles` from the owner's taskforce plot, `KnownUnityPosition`, plotted velocity and receiver warnings. Severe C2 isolation restricts the crew to its unit plot. Only positively identified tracks use `GetMapType()` or a missile profile.
- [Part A](EPIC_2_COUNTER_ARM.md) supplies `CounterArmMath.ClassifyObservedMissileThreat`. Unidentified closing tracks use speed, alignment, altitude, own emissions and RWR cues. Airborne estimates use plotted speed above 100 kt, or height above one Unity unit with speed above 25 kt (preventing stationary hilltop land radars from triggering aircraft restoration). Bearings separated by 15° count as distinct. Plotted identified SAM sites, identified SAM-armed warships (`_aawCapability > 0`), and live ELINT-classified targeting/tracking emitters count toward the `55 nm` SAM threat envelope.
- Strict EMCON, AI radar exclusion and the Part A Dark, WarmingUp and BlinkTransmit phases veto restoration. Explicit EMCON and manual radar locks discard the saved list. Crew sensor calls use the internal order guard.
- Shot Caller retains current band assignments except at ≤12 nm for terminal self-defense. Air flight leads retain crew choice. The next eligible assignment resumes control after the exception. Player locks take precedence.
- [Compass Call](COMPASS_CALL_C2_ATTACK.md) retains pure C2 Attack allocation. Only missile defense can trigger Surge in that mode. The legacy AI Surge loop yields while AI automation is enabled.
- Crew policy choices overlay existing unit settings. Disabling releases those choices and stops crew-started Surge. Destroyed units leave the crew registry.

## Verification

The F10 EW overlay (**Ctrl+Shift+F12**) shows active crews, shifts, quiet toggles, Surge starts and thermal cutoffs, plus selected unit status. The dispatcher's `scripts/test-offline.ps1` runs `tests/SPEAR.EW.Tests/Program.cs` checks 58–59, including a 100,000-iteration allocation assertion for the pure engine. Runtime behavior needs [manual verification](AUTO_EW_CREW_MANUAL_TEST.md).
