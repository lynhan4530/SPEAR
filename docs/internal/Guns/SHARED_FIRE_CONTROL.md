# Shared fire-control radar · source findings

**G4 decision.** Preserve two mounts firing at one target. Investigate two defects separately. Vanilla can give two different targets the benefit of the same single-target radar. When a gun stops, it can also erase shared radar state needed by another weapon. The source establishes both paths. It does not establish how often either occurred in the [earlier screening](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md) or whether any particular missile lost guidance.

This is an offline review of the installed game. The assembly, weapons and sensors match the [discovery hashes](GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits). Code references are relative to `.game-ref/Seapower-Scripts/Seapower/`, stock records to `StreamingAssets/original/`. Channel limits here describe this build's data. They do not establish historical capacity for every radar variant.

## Why two guns firing together can be correct

The key question is how many **different targets** receive help from one radar. Two guns can use one target track. The stock `Bass_Tilt` and `Drum_Tilt` each have one target channel. Their separate weapon channel concerns guided weapons. Counting every gun barrel against it would incorrectly prevent the paired engagement.

| Stock example | What the wiring tells us |
| --- | --- |
| Udaloy, `vessels/wp_bpk_udaloy.ini:349–360,865–966` | Port AK-630s 10 and 11 share sensor 14. The narrower arc sits inside the wider one. Both can select the same nearest contact without needing any coordination. Starboard guns 12 and 13 have a different physical radar, sensor 15. |
| Tarantul, `vessels/wp_ptg_tarantul.ini:163–170,274–347` | AK-630s 4 and 5 cover disjoint arcs of −150° to −35° and +35° to +150°. Both list sensor 5, as does the AK-176 gun. This is the clearest stock example for separating two targets from two mounts. |
| Kanin, `vessels/wp_bpk_kanin.ini:182–195,470–564` | AK-230s 11 and 12 share Drum Tilt 7. Guns 9 and 10 share Drum Tilt 8. Same channel question, different equipment. |
| Ticonderoga and Bunker Hill | Their Phalanx mounts have no shared external director. Both Mk 15 records explicitly specify closed-loop control in `systems/weapons.ini:3766–3789`. Keep the mounts independent. |

**A counterexample from the code.** Consider two otherwise eligible hostile aircraft on opposite beams of Tarantul. Each aircraft is in only one AK-630's arc. With automatic defense active, the two mounts can choose different aircraft. Both then ask the same radar for its performance characteristics without passing a target or checking capacity. When sensor 5 is available, both can receive its director benefit. The radar's target list need never show two entries. This is a missing check in the accuracy calculation, not evidence that the radar itself created two tracks.

## Where the channel check is bypassed

1. **Link the sensor.** `ObjectBaseLoader.cs:2531–2566` resolves associated sensors through the ship's dictionary. References to one section point to one sensor object. `SensorSystem.cs:452–470` loads channel counts, any per-unit additions and the fire-control profile. `systems/sensors.ini:3594–3645` defines the two directors. Bass Tilt has a gain of 1.5 and does not track outgoing rounds. Gain is an input to the error model, not a 50% increase in hit probability.
2. **Select a target.** `ObjectBase.cs:2330–2336` updates each system. In `WeaponSystemCIWS.cs:1977–2066`, an explicit task follows `ProcessEngageTask` (377–453). Otherwise `AquireTarget` (531–726) makes a per-mount choice. The aircraft path checks relationship, eligibility, range and arc. `HoldsCurrentEngagement` (455–479) can retain a valid target. `WeaponSystem.cs:1341–1387` applies each arc. There is no shared radar reservation in this autonomous path.
3. **Point the mount.** `FireAtTarget` (1697–1843) still checks acquisition, alignment, reaction and firing discipline. `alignToTarget` (2374–2397) marks associated radars guiding and rotates their transforms. It neither calls `TryToAddTarget` nor sets the radar's target to the mount's contact. Two consumers can write different bearings. The guiding flag alone cannot establish support. See also `SensorSystemRadar.cs:338–362` and `SensorSystem.cs:1481–1497`.
4. **Calculate accuracy.** Nominal calibration ignores damage (729–746). The firing calculation calls `FireControl.Classify` again (799–888). `FireControl.cs:7–30,54–86` selects an available director, preferring radar and then higher gain. `CanProduceContacts` in `SensorSystem.cs:245–259` checks power, operability, transitions and host control. None of these checks asks which contact the radar tracks, whether its beam covers that contact, or whether its channel is occupied. The mount's tracking check uses motion and mount limits. The resulting profile affects shot error and expected hits in `CiwsBallistics.cs:274–310,741–753` through `ResolveFireTick` (1195–1272).
5. **Handle loss.** With linked directors but none available, the live classifier falls back to manual control. A powered, busy director still looks available. An absent external director is a third case. An authored self-contained mode can survive, while an unspecified mode with no links defaults to director. Avoid using the weapon category alone to infer an integral radar.

### What the upstream checks actually protect

`ObjectBase.cs:3817–3895` can count pending targets and reuse a held solution for guidance-dependent tasks. The claim path is conditional on ammunition guidance, with a separate null-parameter case. Ordinary `wp_cal_30mm` projectiles do not request that guidance (`AmmunitionParameters.cs:1642–1649,1741–1746`). Other task paths can screen candidates for free sensors (`WeaponSelector.cs:257–296`, `WeaponSystem.cs:1019–1064`, `ObjectBase.cs:9936–9950`). The multi-candidate branch explicitly permits conventional guns to skip that check (`ObjectBase.cs:4137–4145`). None of these queue checks governs every autonomous CIWS update.

## Conventional guns and shared equipment

**A failed request can still influence aim.** `WeaponSystemGun.cs:355–438,836–879` sets the pre-launch flag before trying each linked sensor, can request power, and sets the sensor target on success. On a direct sensor `SensorSystem.TryToAddTarget` (1258–1284) accepts the same target again but can refuse a different target when full. A refusal does not remove the sensor from the gun's list or necessarily stop the gun. The naval path takes the highest active linked solution and can add spotting feedback to multiple active sensors. The director and round-tracking selectors (1125–1166) also lack a target-match condition. A solution can therefore benefit a different contact. This overlaps G6.

**Releasing one gun can clear another user's state.** `WeaponSystem.EndEngageTask` (1498–1521) calls gun cleanup. `WeaponSystemGun.CleanData` and `FreeSensors` (977–998,881–888) clear every linked sensor, including a sensor which refused the gun. The base clear path also resets radar state (`WeaponSystem.cs:1604–1625`). CIWS has similar calls on disengagement, return to rest, depletion, reload and some firing stops (`WeaponSystemCIWS.cs:351–366,2021–2030,2133–2180,2279–2302`). A routine burst stop with a surviving target need not clear the radar.

`SensorSystem.ClearGuiding` (1329–1345) clears all associated targets and weapons, guiding state, target, pre-launch target and solution. It receives no departing consumer identity. By contrast, `FreeChannels` and `DropTarget` (1386–1431) check remaining weapon users. Those routines alone cannot account for every gun, since guns are not registered as guided missiles.

| Exposure | Consequence and limit |
| --- | --- |
| Grisha III, gun 6 and CIWS 7 share Bass Tilt 6 | Ending either path can affect the other's sensor. A CIWS can still calculate director quality after the target list has been cleared. |
| Udaloy AK-100 guns 8 and 9 share single-target Kite Screech 13 | Use this pair for a conventional-gun capacity check. Ticonderoga's Mk 45s share sensors 2 and 10 with 16 and 2 authored target channels respectively. Use Ticonderoga for release behavior. |
| Perry Mk 75 uses 8/5 and Mk 13 uses 4/5 | If a missile uses SPG-60 sensor 5, ending the gun can erase that registration even if the gun only obtained sensor 8. `WeaponBase.cs:1167–1181` registers radar support. `Missile.cs:2080–2149,3915–3968` has conditional recovery and loss paths. Clearing registration alone proves neither permanent loss nor a miss. |

## Stock exposure and decision

Using the [numbered ship inventory](GUNS_DISCOVERY_AND_ANALYSIS.md#stock-ship-inventory), group direct `AssociatedSensors` references by hull file and sensor section, joining `SystemName` to `systems/sensors.ini` where `Kind=Radar`. Count a numbered weapon once per linked sensor. Exclude suffixed loadout sections. Use full-line bracketed vessel headers after comment removal. In the sensor catalog, a bracketed header can have a trailing note. End the previous record there. Include other numbered weapon types only to identify shared consumers.

| Shared radar groups | Records | Hull files |
| --- | ---: | ---: |
| Two CIWS mounts | 43 | 21 |
| At least two conventional guns | 71 | 48 |
| Conventional gun and CIWS | 4 | 4 |
| Gun or CIWS and missile launcher | 28 | 22 |

Groups overlap. There are 134 distinct shared radar sections across 76 hull files, including 126 targeting, six search and two directed-search sections. All 43 CIWS pairs have one authored target channel each, split between 31 Bass Tilt and 12 Drum Tilt. These are wiring counts. They do not establish simultaneous use, compatibility with a given missile, or an affected engagement count.

**[Phase 2 priority](PHASE_2_IMPLEMENTATION_PLAN.md)** Protect existing users when one consumer releases a director. Then require target-specific support before granting director quality. Preserve same-target sharing, correct alternatives when a director is busy or damaged, independent directors, self-contained mounts and existing missile guidance. Keep the [earlier D and E cases](../../../tests/manual/SPEAR-Guns-00-Verification.md#d--shared-and-independent-control--g4) separate from the source findings. No new live verdicts or gameplay changes are included.
