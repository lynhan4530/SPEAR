# Auto-EW Crew & AI EW Doctrine

## Why This Exists

Managing radar emission postures, jammer focus bands, airborne pod splits, nose-radar silence, and thermal Jammer Surge across a full carrier strike group is rewarding on a single destroyer—but overwhelming in a 30-unit battle. Meanwhile, AI warships and EW aircraft in vanilla *Sea Power* never adjust radar posture, focus their jammers against incoming missile salvos, or protect their pods from overheating.

**Auto-EW Crew** solves both sides fairly. Eligible enemy AI units automatically run a realistic, crew-paced EW doctrine, and player units can opt into the **exact same crew automation** with one click—complete with human decision delays, crew-skill scaling, strict fog-of-war rules, and instant per-control player overrides.

<!-- Future screenshot: Electronic Warfare tab header policy row showing Policy: Crew, Auto-EW: ON (amber), Apply Grp, and Unlock -->

## How It Works

### Human-Paced Crew Cadence

Auto-EW Crew never cheats with instant robotic reflexes. Every crew reviews its tactical picture on a realistic Combat Information Center (CIC) cadence scaled by the unit's **Crew Skill**, with a faster urgent reaction loop reserved strictly for safety-critical events (an inbound anti-radiation missile while in Burn-Through, a close-in RF missile salvo inside 15 nmi, or Jammer Surge approaching overheat):

| Crew Skill | Regular CIC Review | Urgent Safety Reaction |
| --- | ---: | ---: |
| **Green** | ~30 s | 8 s |
| **Trained** | ~26 s | 7 s |
| **Seasoned** | ~22 s | 6 s |
| **Veterans** | ~18 s | 5 s |
| **Ultra** | ~14 s | 4 s |

If a friendly or enemy unit is hit by **Compass Call C2 Attack**, its Auto-EW countdown stretches proportionally—just like its native reaction time—and displays a **C2 disruption slows decisions** notice while jammed.

### The Four Tactical Controls

Auto-EW Crew only adjusts controls that a platform's real hardware supports, and never initiates a jam order on its own or breaks strict **EMCON**:

| Control Area | Eligible Platforms | Crew Doctrine |
| --- | --- | --- |
| **Radar Emission Posture** | Ships, aircraft, and land sites with PESA, AESA, or LPI radars | Patrols in **Stealth** when the plot is clear, steps up to **Balanced** on contact or RWR warning, and pushes to **Burn-Through** when jammed by ≥ 25%. Immediately steps back down to **Balanced** if an inbound anti-radiation missile is observed or if a hostile contact appears ≥ 45° off the jam corridor (avoiding Burn-Through's flank blind-spot penalty). |
| **Dynamic Focus Band & Mode** | Warships with noise jammers (including `SLQ-32(V)3` self-screeners) and offensive EW aircraft | Stays in **Wide / Auto** at standoff, narrows to **Spot / Fire Control** when tracking radars or close SAM threats appear, and urgently shifts to **Spot / Seekers** when RF missiles close inside 25 nmi. Yields to active **Cooperative Shot Caller** band splits unless a terminal missile salvo closes inside 12 nmi. Pure **Compass Call C2 Attack** aircraft keep their dedicated comms bands untouched. |
| **Airborne Pods & Quiet Jamming** | Offensive EW aircraft (such as EA-6B and EA-18G) | Saves fuel in **Eco Loiter** while idle, switches to **Auto Split** against multi-bearing threats with multiple pods, or concentrates into **Full Corridor** when screening friendly strike jets or approaching SAM envelopes. On tactical fighter-bus EW jets, automatically silences active nose radars (**Quiet Jamming**) while jamming outside 15 nmi of enemy aircraft to cut thermal heat, and restores only the radars it silenced once jamming stops or hostile air closes in. |
| **Thermal-Safe Jammer Surge** | Ships and aircraft with actively radiating offensive/universal jammers | Activates **Jammer Surge** (+85% power) during inbound RF missile salvos (≤ 25 nmi) or while escorting friendly aircraft inside a 55 nmi SAM/AEGIS envelope when thermal load is ≤ 40%. Cuts Surge off early at **85% heat** to avoid tripping the 35-second overheat penalty. |

### Strict Fog-of-War & Precedence

- **Zero hidden peeking:** Both player and AI crews rely strictly on their taskforce's live plot, RWR/ESM warnings, and observable kinematics (and drop to local-plot-only when isolated under Severe C2 disruption).
- **EMCON & Counter-ARM first:** Strict **EMCON** always wins—Auto-EW Crew never turns on a silenced radar or triggers Surge while silent. On land SAM sites, Counter-ARM's dark, blinking, and warm-up phases always take precedence.
- **Independent AI defaults:** Enemy AI units never inherit your Fleet Default Policy bar; if AI Auto-EW is turned off in settings, AI units stay on a clean **Balanced / Wide / Auto** baseline.

## Tactical Impact

- **Delegate the busywork, keep the big calls:** In large carrier battles, click **Auto-EW: ON** and **Apply Grp** on your escort screen and EW flight so your crews automatically shift into Burn-Through, focus on inbound sea-skimmers, cool their pods at 85%, and silence Prowler nose radars—while you stay focused on strike timing and maneuvering.
- **Override any single knob without losing the rest:** Need your flagship locked in **Burn-Through** for a specific corridor? Click **Burn-Through** once—only **Radar Posture** locks to manual, while your CIC crew keeps managing Focus Band and Surge automatically.
- **Train and target crew quality:** An **Ultra** destroyer reacts more than twice as fast as a **Green** crew, and hitting an enemy task group with **Compass Call** visibly drags down their Auto-EW response loops alongside their weapon fire control.

## In-Game Controls & What You'll See

1. Select any eligible friendly ship, aircraft, or land radar site and open **Radio Routine → Electronic Warfare**.
2. Look in the top **Policy** row right next to **Reset to Fleet Policy**:
   - **Auto-EW: OFF / ON** *(player default: OFF)* — Turns amber when active and switches the unit badge to **Crew**. Hover over the button to see the live countdown to the next CIC review, last action taken, C2 slowdown notice, and any manually locked controls.
   - **Apply Grp** *(multi-unit formations)* — Copies your current **ON** or **OFF** setting to all eligible friendly units in that formation or task group (skipping ineligible ships like Cold War frigates without PESA/AESA radars or noise jammers).
   - **Unlock** *(appears when one or more controls are manually locked)* — Releases all manual locks so the crew resumes full control at its next review. Clicking **Reset to Fleet Policy** or cycling **Auto-EW** OFF → ON also clears locks.
3. Open **Ctrl+Shift+F12** (or **F10 → Dynamic EW**) to view live Auto-EW counters and the selected unit's countdown, C2 slowdown state, manual locks, and last action.
4. Optional settings live under `[EW.AutoEwCrew]` in `BepInEx/config/com.spear.seapower.cfg`:
   - `EnableAutoEwCrew` *(default `true`)* — Master switch for both player and AI Auto-EW Crew.
   - `EnableAiAutoEwCrew` *(default `true`)* — Automatically runs human-paced EW doctrine on eligible non-player units.

---

[← Back to DynamicEW Guide](../ew.md) · [Technical Reference (Auto-EW Crew Spec)](../../internal/EW/EPIC_2_AUTO_EW_CREW.md)
