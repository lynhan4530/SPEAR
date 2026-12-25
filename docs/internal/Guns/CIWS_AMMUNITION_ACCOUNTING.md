# Phalanx Block 0 ammunition accounting

**Conclusion from the game code.** Vanilla can count firing toward a volley while charging fewer rounds to the ship. The missing step is to account for the remaining firing time at the end of a burst. The size of the discrepancy in [missions 03–05](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md#phalanx-block-0-and-the-10-round-result) remains unknown.

**Scope.** This review used the decompiled game only. The installed `Seapower-Scripts.dll` matched the local ILSpy manifest and the [discovery hashes](GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits) for the assembly and stock weapon table still match. Source locations below are relative to `.game-ref/Seapower-Scripts/Seapower/`. Data locations are relative to `StreamingAssets/original/`. The examples are calculations, with no new gameplay runs or patches.

## What ten rounds means

One stock Block 0 mount uses **50 rounds per second** from its first active firing step. The firing calculation has no gradual barrel acceleration. If the active steps total 0.48 seconds, the nominal volley count is **24 rounds**. In the earlier run the contact was scheduled to be hostile for 0.48 seconds. That schedule alone does not give the active duration.

At full supply a single 10-round deduction means the ammunition timer saw a little over 0.20 s and less than about 0.22 s at one update. The game can continue to count firing after that update without another deduction. Neither the inventory change nor the weapon report measures the total time the gun fired.

## Follow one engagement

1. **Permission.** [Mission 04](../../../tests/manual/SPEAR-Guns-00-04-Continuous.ini) changes side relations at 38.00 and 38.48 s. `Trigger.cs:4085–4087` applies the changes. For an identified contact, `Vehicle.cs:276–295` reads the relationship. The automatic aircraft search in `WeaponSystemCIWS.cs:531–545,644–726` checks for hostile status. When no candidate remains, an automatic engagement ends through `StopEngage` (351–366). The script never commands a 0.48 s burst.
2. **Start.** `WeaponSystemCIWS.cs:1977–2066,1697–1837` checks availability, target, system state, range, acquisition, arc, reaction, alignment and firing discipline. `BeginEngagement` (957–978) can record an attempt before alignment permits firing. `StartFire` (2227–2243) starts the ammunition timer and marks the gun firing. The same fixed update can count the first firing step while the timer is still at zero.
3. **Volley and effects.** While firing at an aircraft, the stock Mk 15 adds `50 × GameTime.fixedDeltaTime` to its volley count (2086–2102). `ResolveFireTick` (1195–1283) uses the same nominal rate. A valid track and arrival timing still govern hit calculations, which use fractional rounds in `CiwsBallistics.cs:741–753`. Fire does not guarantee hits. Later arrival processing (2121–2124) does not represent new fire.
4. **Inventory and report.** `WeaponSystemCIWS.cs:2072–2085` waits until elapsed mission time **exceeds** 0.20 s, truncates the rate-times-duration product to whole rounds, charges that amount and restarts the timer. `WeaponSystem.cs:692–702` adjusts the loaded and ship counts. `TaskforceWeaponReportExtensions.cs:232–245` receives the same charged quantity, capped by available rounds. Agreement between the report and inventory cannot detect a skipped charge.
5. **Stop and restart.** `StopFire` (2279–2302) does not settle elapsed time since the last charge. The next `StartFire` overwrites the timer. The separate settlement path at 2103–2118 depends on a **configured** burst shorter than 0.20 s. Block 0 has a configured burst of 1.0 s even if interrupted sooner. Fractions truncated at each normal charge also have no carry. Cooling can still use the larger volley count (1682–1695,2125–2128).

## Why the counts can disagree

These examples assume one supplied, aligned mount, no reload, an aircraft target and normal firing discipline. For the arithmetic, assume the active physics time matches the stated duration and the inventory timer is checked at the indicated times. Actual update boundaries vary. `GameTime.cs:335–365,391–402` advances mission time on frame updates and simulation time on fixed steps.

| Illustrative active firing | Nominal volley count | What inventory can deduct |
| --- | ---: | --- |
| Six active steps of about 1/60 s, then stop before the first charge | 5 | 0. The timer never crosses 0.20 s while firing. |
| 0.32 s, one check that charges at 0.21 s | 16 | 10. The game truncates 10.5 and does not settle the last 0.11 s. |
| 0.48 s, charges at 0.21 and 0.42 s | 24 | 20. Two deductions of 10 leave the last 0.06 s and both fractions uncharged. |
| Four separate 0.12 s bursts, each actually firing throughout | 24 | 0 if each stops before a charge and the timer restarts each time. |

The first row alone establishes that the two counts can diverge. For the continuous case, ten rounds would be unusually low for a full 0.48 s of uninterrupted firing with regular updates. The 0.32 s example shows one possible explanation for ten. It is not a reconstruction of the original run. The four-burst example is conditional on the mount actually firing in every window.

## What the stock settings rule out

- `vessels/usn_cg_ticonderoga.ini:660–683` sets the port mount to automatic, standalone `MK15`. `systems/weapons.ini:3766–3784` gives it 3,000 rpm, a 1 s burst, 250-round volley, 10 s full cooldown and 3 s reaction setting. `WeaponSystemCIWS.cs:274–288,1207,2088` uses a constant rate. `CIWS.cs:378–381,403–445` controls the visual stream separately. Counting tracers cannot recover rounds.
- No positive automatic acquisition delay is specified for this fit. See `ObjectBaseLoader.cs:2598–2602,2794–2803`, `WeaponSystemRecord.cs:68–69`, `WeaponSystem.cs:2034–2037` and `ReactionTime.cs:441–490`. The separate 3 s reaction setting applies conditionally when switching targets. `WeaponSystemCIWS.cs:481–515` clears that delay for the last engaged target. Neither setting represents barrel spin-up. Alignment, hold-fire range and cooling can still limit firing.

**Decision.** Record a confirmed accounting defect for G1. Retain the earlier A02 and A03 observations as inconclusive on the number of rounds lost. A future correction should use one accumulated discharge count for ammunition and reporting, preserve fractional progress across short stops, respect available ammunition and never charge arrivals twice. Keep recoil, accuracy, damage, historical spin-up and weapon effectiveness outside this finding.
