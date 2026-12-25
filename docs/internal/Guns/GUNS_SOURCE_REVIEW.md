# Guns and CIWS · what the source settles

The two strongest findings concern [rounds that escape the ammunition count](CIWS_AMMUNITION_ACCOUNTING.md) (G1) and [weapons sharing a radar](SHARED_FIRE_CONTROL.md) (G4). The next two concerns are a speed error that reaches surface collision checks and a missing stop condition for disabled CIWS mounts. Keep the existing [roadmap](GUNS_ROADMAP.md) sequence. There is no case here for a general change to accuracy, rate of fire or damage.

This review uses the [same build and stock data](GUNS_DISCOVERY_AND_ANALYSIS.md#evidence-and-limits). Source paths start at `.game-ref/Seapower-Scripts/Seapower/` and data paths at `StreamingAssets/original/`. Case IDs refer to the [Phase 0 sheet](../../../tests/manual/SPEAR-Guns-00-Verification.md). They identify future comparisons. No additional runs or changes to the scorecard were made.

## G2 · The speed discrepancy reaches surface hits

**Confirmed input error.** Udaloy's onboard AK-630 uses about 1,100 m/s in the tracer calculation. Its round specifies 900 m/s, a difference of about 22% relative to the ammunition value. The magazine-fed path used by Kara reads the round's speed. This difference can change when and where the game checks for a surface hit. It gives no percentage change in hit probability.

- `WeaponSystemCIWS.cs:290–338` configures the attachment. The onboard branch uses 16.369032 game units per second at about 67.2 metres per unit. See `ammunition/wp_cal_30mm.ini:12`.
- `WeaponSystemCIWS.cs:2020` and `WeaponMount.cs:18–27` update the attachment. `CIWS.cs:342–376,159–241` sets velocity, adds shooter motion where applicable and advances the trajectory. Surviving tracers older than 0.01 seconds enter a collision check even with debug drawing off.
- `CIWS.cs:247–326` checks the swept path and matches the stored target. A qualifying surface hit can create an explosion and register a hit. Air units and weapons skip that damage branch. The statistical path in `WeaponSystemCIWS.cs:872,1195–1268` uses ammunition speed.

**Decision for C01–C02.** Compare surface arrival and collision separately from air interception. A cosmetic change alone would leave the collision input wrong. Preserve the air calculation.

## G3 · A disabled mount can reach the firing code again

**Confirmed control flow, conditional outcome.** Marking an intact mount offline stops its current burst. The same physics step can proceed to target selection and a fresh firing decision. An already open, loaded mount with an eligible target still has to pass aim, reaction, doctrine and pause checks. A disabled mount actually discharging remains unobserved in this review.

1. `Trigger.cs:4269–4270,4293–4297` changes power and the offline flag. `ObjectBase.cs:2330–2336` and `BaseSystem.cs:635–649` do not impose a general offline veto on fixed updates. `WeaponSystem.cs:480–488` sets an offline engagement state in the regular update.
2. In `WeaponSystemCIWS.cs:1977–2007` the stop includes offline, empty and reloading. Only inoperability or diving returns from that block. The conventional gun has an explicit offline return in `WeaponSystemGun.cs:307–313`.
3. The CIWS loop can still call `AquireTarget`, `FireAtTarget` and `ResolveFireTick` (2032–2066). The offline checks at 1088 and 1671 belong to prediction and status. Ship hold-fire range uses a stored value (1575–1586). The firing branches at 1697–1837 lead to `StartFire` (2227–2242), which checks loaded rounds and resets the ammunition timer. Repeated restarts could therefore interact with G1.

**Pending rounds.** A change during fire can replace the burst target. The statistical calculation keeps one in-flight target and resets its arrival clock on a new target or a long gap. The stopped-fire path requires matching targets. Pending arrivals for A can be cut short when B takes over. This does not show hits transferring to B. See `WeaponSystemCIWS.cs:709–715,957–975,1244–1256,2121–2124,2279–2289`. Physical tracers retain their own target.

**One concern narrowed.** A partial CIWS reload requests a full magazine deduction, but the common helper caps it at the amount available (`WeaponSystemCIWS.cs:2303–2313`, `WeaponSystem.cs:647–658`). That request alone cannot establish an overdraw. For group B, distinguish a new discharge after disable from rounds already travelling, and keep the short supply case as a control.

## G5 · What the mount knows

**Confirmed use of hidden information.** Two otherwise similar incoming contacts can be treated differently because the game knows which ship the seeker prefers. The mount still depends on a list of contacts.

- `ObjectBase.CalculateIncomingThreats` (3252–3273) rebuilds the threat list at most once per half second from the ship or task force's local plot according to `ReactionTime.UsesLocalPlotOnly`. Candidates pass a danger check.
- `WeaponSystemCIWS.cs:545–611` can inspect the strongest seeker echo or intended target as well as direction and range. The advanced extra-target path reads task force local vehicles (612–642). The weapons-free aircraft and surface path reads task force vehicles with further eligibility checks (644–686). True position and motion also enter the firing model (809–833).

**Decision for F.** Separate being told about a contact, holding a usable track and knowing a missile's intended victim. Compare decisions with the same observable approach. Preserve true geometry for collision and damage and respect the game's local-plot difficulty rules.

## G6 · Who earned the correction

**Feedback already exists.** A naval gun can use the best active linked solution and feed corrections to several active sensors. The round-tracking selector can find a capable sensor without checking its target (`WeaponSystemGun.cs:369–427,1125–1206`). CIWS separately counts observations after its arrival clock and models statistical improvement (`WeaponSystemCIWS.cs:1244–1268`, `CiwsBallistics.cs:278–310,741–753`).

**Decision for F and G03–G04.** Address conventional gun feedback attribution with G4. Check which sensor observed A and whether B inherited any gain. Retain native improvements and avoid adding a second correction or a universal kill-assessment delay.

## G7 · Why the Mk 45 paused

**Native batch loading explains the pattern.** The stock Mk 45 specifies 20 rounds per minute, 20 ready and 60 seconds to reload. The Mk 75 specifies 80, 80 and 60 respectively (`systems/weapons.ini:3682–3688,3734–3740`). This is consistent with the [earlier Mk 45 pause](../../../tests/manual/SPEAR-Guns-00-Vanilla-Results.md). Exact shot spacing also depends on when the next shot is requested.

For a magazine-fed gun, firing reduces both the ready allowance and the selected ammunition total. They must not be added together as separate stores. When a new shot needs an empty ready allowance, the gun starts a timed reload. With reserve available it refills up to the lesser of capacity and total remaining rounds. See `WeaponSystemGun.cs:200–221,961–975,1000–1027,1695–1707` and `WeaponSystem.cs:502–524`. The queue's remaining-shot decrement excludes conventional guns (`ObjectBase.cs:4468–4478`). Do not rely on that queue count to end a measured salvo.

**Decision for G01–G02.** Compare the first shot after depletion with the last shot before it, and record remaining reserve. The code establishes a batch model. A sustainable replacement rate still needs evidence for the specific fit and crew.

## G8 · Fuzes and late damage

**Existing distinctions confirmed.** The stock 57 mm round explicitly selects timed fire (`ammunition/wp_cal_57mm.ini:30`). The 76 mm round specifies gated proximity, 2 m and 0.2 s (`ammunition/usn_cal_76mm.ini:27–29`). `AmmunitionParameters.cs:1547–1557` defaults timed fire to 0.02 s. Ordinary impact and ungated proximity disable the time gate.

`Projectile.cs:218,472–513,649–661` applies a random timing offset to timed rounds, checks a window around the predicted event and interpolates within the step. When proximity is active, gated proximity can use a sphere sweep inside its window. Outside the window a direct hit is still possible. A timed burst and a proximity detection need different evidence.

Late CIWS damage can leave a wreck (`WeaponSystemCIWS.cs:1269–1292,1369–1395`, `WeaponBase.cs:670–676`). In the damage calculation at `Blastzone.cs:1440–1448`, a damaged weapon can receive a reduction up to 30%, with a separate 0.5 multiplier replacing that factor for a flagged wreck. This affects that calculation only. It does not predict total ship damage.

**Decision for H.** Keep impact, timed fire, gated proximity and residual wreck damage separate. The source supports retaining native behavior pending a specific discrepancy.
