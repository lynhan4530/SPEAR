# Bucket #8 — Anti-Jamming Comms, Airborne/Ship Datalink Relay & Realistic CEC Horizon

> **Status:** Implemented, offline-verified (`SPEAR.CEC.Tests` 23/23 + `SPEAR.EW.Tests` `Relay.*` 0-byte GC + `test_spear_qa.py` 25/25), and fully live-verified in Sea Power across `CR-A01`–`CR-A07`, `CR-M01`–`CR-M06`, and `CR-M07` (`SPEAR-CEC-03` 12/12 pass, `103.2 FPS`, 2026-12-15). See [COMMS_RELAY_MANUAL_TEST.md](COMMS_RELAY_MANUAL_TEST.md) and [Comms Relay Guide](https://github.com/lynhan4530/SPEAR/wiki/EW-Comms-Relay).  
> **Pillars Touched:** `SPEAR.CEC` (realistic datalink horizon & 1-hop OTH reach) + `SPEAR.EW` (anti-jam 1-hop peer/uplink bypass, Compass Call C2 isolation relief, huntable relay ESM signature, compact UI & anti-clutter map overlay)  
> **Origin:** [Post-Launch Improvements Bucket §8](Standalone/Task/POST_LAUNCH_IMPROVEMENTS_BUCKET.md#8-anti-jamming-communication--airborne-datalink-relay-blueprint-locked-via-grill-me), expanded with real-world `SPEAR.CEC` propagation physics and ship relays.  
> **Policy:** Zero `.ini` overrides · 100% Player-AI symmetry · Zero-GC hot loops · Independent pillar operation · No new *ExtendedGuidance* cross-mod support.

---

## 1. Real-World Physics & Doctrine Grounding

### 1.1 Why Relays Work Physically (Zero Magic "Anti-Jam" Flags)

In SPEAR, [NetworkEwMath.ComputeDatalinkJamLoad](../../../src/SPEAR.EW/Physics/NetworkEwMath.cs) already evaluates full 3D geometry and antenna directionality:

$$\text{JamLoad} = \frac{P_{\text{jam}} \cdot G_{\text{jam}} \cdot B_{\text{band}} \cdot M_{\text{surge}} \cdot E_{\text{arch}} \cdot F_{\text{jamCone}}(\theta_{\text{jam}}) \cdot A_{\text{rx}}(\theta_{\text{link}})}{R_{\text{jam}}^2} \div \frac{P_{\text{tx}} \cdot G_{\text{tx}}}{R_{\text{link}}^2} \cdot 10^{-\text{AJ}_{\text{dB}}/10}$$

Routing a link `A ↔ B` through a 1-hop relay `A ↔ R ↔ B` naturally overcomes both horizon loss and standoff jamming through **three real physical mechanisms**:

1. **Line-of-Sight Horizon Lift:** C-Band `AN/USG-2/3 CEC` and L-Band `Link 16` (`960–1215 MHz`) are strictly Line-of-Sight (LOS). Two surface warships with ~80–110 ft masts see a direct radio horizon of only **~22–28 nmi**, whereas an airborne relay at 25,000–30,000 ft (`E-2D`, `A-50`, `KJ-500`, `E-11A/EQ-4B BACN`) extends LOS to **180–250+ nmi**, and an intermediate picket ship doubles surface reach to **~45–55 nmi**. *(Public sources: U.S. Navy / JHU-APL CEC & NIFC-CA briefs; NATO Link 16 JTIDS/MIDS technical specs.)*
2. **Directional Receive-Null Geometry (`jammerFromLinkAxisDeg`):** Directional `Tier 1` links (`USG-2 CEC`, `TTNT`, `MADL`, `IFDL`) carry a `12°` half-beam with `-28 dB` (`0.0016×`) sidelobes ([EwTypes.cs](../../../src/SPEAR.EW/Data/EwTypes.cs)); `Fort-TVM` carries `25°` / `-12 dB`. Pointing `A → R` off-axis (laterally or upward) moves an inline standoff jammer out of the receiver mainbeam into its `-28 dB` sidelobe and pulls `R` outside the jammer's `±15°–30°` forward cone.
3. **Short-Hop `1/R²` Burn-Through:** Splitting a `120 nmi` link into two `65 nmi` hops raises desired signal power by `~3.4× (+5.3 dB)` on each leg.

**Honesty Invariant (No Cheese):** If a jammer sits close enough to victim `A` to flood an omnidirectional `Link 16` (`180°`, `0 dB` sidelobe) receiver in mainlobe, hop `R → A` is **still jammed** unless `R` gets close enough for `1/R_link²` burn-through or operates on a directional/less-jammed standard.

### 1.2 Real-World Behavior Against Compass Call (`EC-130H` / `EA-37B`) C2 Attack

In real-world Counter-C2 doctrine *(public sources: USAF / BAE Systems EA-37B Compass Call & BACN program summaries; OSD DOT&E reports)*, standoff C2 jamming attacks two separate layers:

| Layer | Real-World Mechanism | Can an Off-Axis Relay Solve It? |
|---|---|---|
| **Layer 1: Network Isolation & Link Severing** | Severs inter-unit tactical datalinks, remote cueing, and long-haul C2 nets; isolates a unit onto its local plot only. | **Yes (while the relay hop survives):** Airborne gateways (`E-2D`, `BACN`, `A-50`) and flanking ships re-establish off-axis digital connectivity and bridge contested nets onto surviving FHSS/directional hops. |
| **Layer 2: Local Receiver Saturation & CIC Friction** | High-power mainlobe noise drives local VHF/UHF/L-band receiver front-ends/AGC into saturation and disrupts bridge/CIC voice coordination. | **No:** A distant relay cannot pull RF noise out of the victim's own local radios. Local OODA friction (`ReactionTime` slowdown, retries, launch hesitation) persists while Compass Call hammers the unit directly. |

**Design Rule for `EwC2AttackManager`:**
- **No flat magic `C2Load` discount.** Relief applies **if and only if** the C2-disrupted victim has an active, unjammed 1-hop relay path (`hopLoad < 1.00`) connecting it to at least one **non-isolated** friendly peer (preferring AEW/BACN/C2 nodes).
- **Effect while relay holds:** Breaks **`Severe` network isolation** — lifts `LocalPlotOnly` (restoring off-board AI targeting & `PlottingTable` sharing) and `NoDatalinkSource` by clamping effective C2 network isolation at `Heavy`.
- **What stays degraded:** Local OODA slowdown (`OrientMult`), `NoRemoteOrient` / `NoDeconflict` friction, and AI air-launch throttling remain governed by the victim's direct `C2Load` (capped at `Heavy` ceiling while relayed `[Gameplay Estimate]`).
- **Attacker Counterplay:** If Compass Call or a Growler jams the `R → Victim` hop directly, or spots `R` on ELINT and splits a beam / vectors CAP onto `R`, the relay drops and the victim immediately returns to full `Severe` isolation.

---

## 2. `SPEAR.CEC` Realistic Horizon & 1-Hop OTH Reach Overhaul

### 2.1 Existing Shortcut to Replace

Currently [CecCapability.GetDatalinkMaxReachUnity](../../../src/SPEAR.CEC/CecCapability.cs) grants every ship-to-ship pair infinite range:

```csharp
// Current shortcut in CecCapability.cs:545-549
if (p1 is Vessel && p2 is Vessel) return ScaledReach(p1, p2, float.PositiveInfinity);
if (HasSatcomTransceiver(p1) || HasSatcomTransceiver(p2)) return ScaledReach(p1, p2, float.PositiveInfinity);
```

In real life, **GEO SATCOM latency (~250–500 ms) disqualifies SATCOM from fire-control-grade CEC** *(U.S. Navy / JHU-APL)*, while `Link 11` (`2–30 MHz` HF groundwave) genuinely reaches `200–300 nmi` ship-to-ship without an aircraft at the cost of low throughput and weak jamming resistance *(NATO TADIL-A / STANAG 5511)*.

### 2.2 Per-Standard Direct Propagation Matrix

When `[CEC.Relay] RealisticDatalinkHorizon = true` (default `true`), direct reach is evaluated **per `DatalinkStandard`** inside `CecCapability.ResolveBestDatalinkPair` / `GetDatalinkMaxReachUnity`:

| Standard Group | `DatalinkStandard` Flags | Direct Ship↔Ship Reach | Direct Air↔Ship / Air↔Air Reach | Beyond-Horizon Behavior |
|---|---|---|---|---|
| **Directional Microwave Fire-Control LOS** | `Usg2Cec`, `Ttnt`, `Madl`, `Ifdl` | Strict radio horizon (`~22–28 nmi` for ~80–110 ft masts, terrain-aware) | Radio horizon capped by instrumented max (`300 nmi`) | **1-hop relay required** (`E-2D`, gateway aircraft, or intermediate ship). **Never** degrades to SATCOM for fire-control CEC. |
| **Tactical UHF/L-Band LOS** | `Link16`, `Jsidls`, `Tks2Apd518`, `RuFortTvm` | Strict radio horizon (`~22–28 nmi`) | Radio horizon capped by instrumented max (`300 nmi`) | **1-hop relay** keeps full tier (`Tier2_MidcourseRescue` / `Tier1_FullCec` for Tier-1 Link 16). If no relay exists and **both** endpoints have SATCOM (`JREAP`/`STDL`), falls back to **`Tier2_CueOnly`** (situational awareness / cueing only; never `Tier1_FullCec` or CW illumination). |
| **HF Groundwave Maritime Link** | `Link11`, `Hn900`, `RuNavalTactical` | **`250 nmi` HF groundwave** `[Gameplay Estimate]` (real-world `200–300 nmi`), scaled by `CecModuleSimulation.PairFactor` | Radio horizon or `250 nmi` (`[Gameplay Estimate]`) | Works OTH ship-to-ship naturally with zero relay, but capped at `Tier3_TrackRelay` and vulnerable to HF/UHF jamming (`Tier3_LegacyNarrowband`). |
| **Explicit SATCOM** | `SatcomUplink` | Theater-wide (`+Infinity`, scaled to `300 nmi` base on CEC damage) | Theater-wide | Strategic/cueing tracks (`SatcomGlobal` / `Tier2_CueOnly`); immune to terrestrial LOS horizon and terrestrial RF jamming, **never** provides fire-control CEC or remote CW illumination. |

### 2.3 Progressive CEC Module Damage Compatibility (`SPEAR-CEC-03`)

- `CecModuleSimulation.PairFactor(p1, p2)` continues to scale each standard's baseline reach (and scales relay-hop reach per leg using `PairFactor(A, R)` and `PairFactor(R, B)`).
- **Existing QA Fixture Audit ([SPEAR-CEC-03.ini](../../../tests/qa/SPEAR-CEC-03.ini)):**
  - `Nimitz` ↔ `Ticonderoga 1` (`~13 nmi`): Inside direct `Link 16` ship horizon (`~25 nmi`) → unchanged (`Tier 2 Link 16`).
  - `Nimitz` ↔ `Ticonderoga 2` (`~110 nmi`): Both carry `Link 16 | Link 11`. Beyond direct `Link 16` horizon (`~25 nmi`), they remain linked via **`Link 11` HF groundwave (`250 nmi` baseline)**, which degrades proportionally under `PairFactor` (dropping below `110 nmi` at `<= 0.44` or Receive-Only). Verify exact tier assertions in [tools/cec_qa.py](../../../tools/cec_qa.py) during implementation and update/document any expected `Link 11` tier shift cleanly.
- **Fallback Config Escape Hatch:** `[CEC.Relay] RealisticDatalinkHorizon` (default `true`) allows reverting to legacy unlimited ship-to-ship reach if needed for baseline comparison.

---

## 3. Unified 1-Hop Relay Architecture (`SPEAR.CEC` + `SPEAR.EW`)

```mermaid
flowchart LR
    A["Unit A (Shooter / Track Consumer)"]
    B["Unit B (Sensor / Consort / Missile)"]
    R["Relay R (E-2D / Ship / SH-60 / Fighter)"]
    J["Enemy Jammer (Compass Call / Growler)"]

    A -. "Direct Link (Blocked by Horizon OR JamLoad >= 1.0)" .-> B
    J ==> |"Mainbeam / Inline Jamming"| A
    A === |"Hop 1: A ↔ R (In LOS + JamLoad < 1.0)"| R
    R === |"Hop 2: R ↔ B (In LOS + JamLoad < 1.0)"| B
    R -. "Modest Band ESM (0.2–0.5 kW)" .-> E["Enemy Wideband ELINT (ALQ-218 / SLQ-32(V)6+)"]
```

### 3.1 Relay Eligibility & Channel Capacities (Air + Ship, Auto-Classified)

Zero `.ini` overrides. Classified once per unit from runtime type, `ObjectBaseParameters`, and `SPEAR.CEC` `PlatformProfile` (with fallback heuristics when `SPEAR.CEC` is disabled):

| Relay Tier | Platform Class | Runtime Classification Signals | Concurrent Relayed Links Cap `[Gameplay Estimate]` | Selection Priority Bonus |
|---|---|---|---|---|
| **Tier A — Dedicated AEW / BACN / Gateway** | `E-2C/D`, `E-3`, `A-50`, `KJ-500`, `KJ-200/2000`, `GlobalEye`, `E-7`, `E-11A`/`EQ-4B BACN`, `EC-130`, `P-8`/`P-3`/`Il-38`/`Tu-142`, CEC `IsGateway` aircraft | `CecProfile.IsGateway && IsAirUnit`, OR `UnitRoles` AEW/MPA, OR name token match (`e-2`, `e-3`, `a-50`, `kj-`, `globaleye`, `e-7`, `bacn`, `e-11`, `eq-4`, `p-8`, `p-3`, `il-38`, `tu-142`) | **`10`** (`8–12`) | Highest (`-0.25` tie-break preference) |
| **Tier B — Networked Surface Warships** | `CG`, `DDG`, `FFG`, `CVN`, `LHD`, `Cruiser`/`Destroyer`/`Frigate` | `unit is Vessel` with `CecTier != Tier0` (or armed warship with air-search radar when CEC disabled) | **`6`** (`4–6`) | Medium (`-0.10`) |
| **Tier C — LAMPS Helos & Tactical Fighters** | `SH-60`, `MH-60R`, `SH-2`, `Ka-27/31`, `Merlin`, `NH90`, `Z-18/Z-20`, `Tier 1`/`Tier 2` fighters (`F/A-18`, `F-35`, `Rafale`, `Typhoon`, `J-16`, `Su-35`) | `Helicopter` with datalink/LAMPS capability OR `Aircraft` with `CecTier <= Tier2` (or modern radar when CEC disabled) | **`3`** (`2–4`) | Base (`0.00`) |

### 3.2 Hard Disqualifiers (Always Enforced)

A candidate `R` **cannot** relay if ANY of the following holds:
1. `R == A`, `R == B`, `R == null`, `R.IsDestroyed`, `R.isSubmerged()`, or `R._taskforce != A._taskforce` (same taskforce; allied taskforce support optional if `RelationshipTo == Friendly`).
2. `R is Aircraft ac && !ac._isInFlight` (parked/grounded aircraft cannot relay).
3. `R` is civilian, decoy (`UnitRoles.Deco`), sea mine (`UnitRoles.SeaMine`), or `CecTier == Tier0`.
4. **Strict EMCON:** `R.Emcon.Value == true` (EMCON always enforces radio silence).
5. **Manual Quiet Switch:** Player toggled **`Comms Relay: OFF`** on `R`.
6. **CEC Module Damage:** `CecModuleSimulation.BlocksSender(R)` (`Offline` or `Receive-Only` damaged ships cannot retransmit).
7. **Co-Band Self-Jamming (`SPEAR.EW` active):** If `R` is actively radiating noise jamming on the relayed band and its jammer architecture is NOT `MultiBeamAESA` (e.g., an `EA-6B` or `Barrage`/`Spot` jammer blasting `L-Band` noise deafens its own `L-Band` receiver). `MultiBeamAESA` (`AN/ALQ-249 NGJ`, `AN/SLQ-32(V)7`) or non-overlapping bands remain eligible.
8. **Protocol Integrity (`SPEAR.CEC` active):** Both `A ↔ R` and `R ↔ B` must resolve to compatible standards (`!= Incompatible`). Stealth `MADL`/`IFDL` still requires `R` to be an active `IsGateway` (a `Link 11` helo never illegally translates `F-35 MADL`).

### 3.3 Strict 1-Hop Solver & Zero-GC Caching

- **Strict 1-Hop Invariant (`A ↔ R ↔ B`):** Direct hop evaluation (`EvaluateDirectPeerJamLoad` / `ArePlatformsInDirectReach`) **never** recurses into relay lookup. Multi-hop chains are structurally impossible.
- **Fast Path (Zero Overhead When Direct Link Succeeds):**
  - If direct `A ↔ B` is in horizon/reach **and** direct `jamLoad < 1.00f`, return immediately with zero candidate scan.
- **Candidate Selection (Only When Direct Fails Horizon OR Direct `jamLoad >= 1.00f`):**
  1. Scan taskforce vessels, in-flight aircraft, and helicopters using pre-allocated static scratch buffers (zero heap allocation).
  2. Filter by §3.2 disqualifiers and verify `R` has free concurrent relay slots (rebuilt per `0.5 s` tick or counted in a fixed dictionary keyed by `R.UniqueID`).
  3. Verify **both legs** `A ↔ R` and `R ↔ B` satisfy:
     - Standard-specific radio horizon & instrumented range (`SPEAR.CEC`),
     - Terrain LOS (`TerrainUtils` / `RadarCalculator.getRadarHorizon`),
     - When `SPEAR.EW` is active: direct `hopLoad(A↔R) < 1.00f` AND direct `hopLoad(R↔B) < 1.00f`.
  4. Score valid relays by:
     $$\text{Score}(R) = \max(\text{load}_{AR}, \text{load}_{RB}) + \text{TierBias}(R) + 0.0005 \cdot (d_{AR} + d_{RB})_{\text{nmi}}$$
     Lowest score wins (deterministic tie-break on lowest `R.UniqueID`).
  5. Cache `(Relayed, Reason [Oth | AntiJam], RelayUnitId, EffectiveStandard, WorstHopLoad, ExpiresAt = now + 0.5)` in `_peerJamCache` / CEC reach cache.

### 3.4 Mid-Course Missile Uplink Relay (`SPEAR.EW`)

- **Trigger:** Inside [EwDatalinkManager.EvaluateMissileUplinkJamLoad](../../../src/SPEAR.EW/State/EwDatalinkManager.cs), when direct `Guider → Missile` jam load `>= 0.35f` (the packet-drop onset in `NetworkEwMath.ShouldDropLinkPacket`) OR missile is beyond guider's direct radio horizon while an eligible relay has LOS.
- **Strict Weapon Gate:**
  - **Eligible:** RF mid-course datalink weapons (`ap._midCourseCorrection.AllowsLauncherGuidance && !isPureRadioCommand`, e.g., `SM-2`, `SM-6`, `AIM-120`, `PL-15`, `Aster`, `HHQ-9`, `48N6`).
  - **Excluded:** Pure `RadioCommand` FCR-beam missiles (`GuidanceType.None && IsRadioCommand` like `SA-2`, `SA-3`, `SA-N-1`, `Sea Dart`), active pitbull seekers (`ActiveRadarSeeker.isActive()`), and `IR` / `TV` / `Laser` munitions.
- **Evaluation:** Find best eligible relay `R` where `Guider ↔ R` is in reach & unjammed (`hopLoad < 1.00f`) and `R → Missile` is within radio horizon (`RadarCalculator.getRadarHorizon`). Effective missile jam load becomes `max(hopLoad_GR * 0.5f, uplinkLoad_RM)` (`[Gameplay Estimate]`), cached per missile every `0.5 s`. If relayed load improves over direct load, route through `R` and record `R` as active.

---

## 4. Huntable Relay ESM Signature (Symmetrical Player & AI)

### 4.1 Verified Sea Power Engine Constraint

In [.game-ref/Seapower-Scripts/Seapower/ESM.cs](../../../.game-ref/Seapower-Scripts/Seapower/ESM.cs), `ESM.performESMCalculations` calls `RadarCalculator.getSignalStrength`, which **only** evaluates active `SensorSystemRadar` and `SensorSystemECM` mounts. Sea Power has no native comms/datalink emitter component—so a radar-silent `E-2D`, `SH-60`, or `DDG` relaying traffic would be 100% invisible to vanilla ESM.

### 4.2 Zero-Hack Passive ESM Injection

- **Active-Only Emission:** Only units in `EwDatalinkRelayManager.ActiveRelays` (actively carrying `>= 1` relayed peer link or missile uplink within the last `2.0 s`) emit a relay signature. Idle standby relays stay radio-silent.
- **Emitted Band & Power (`[Gameplay Estimate]`):**
  - Uses the actual relayed standard's frequency band (`C-Band` for `USG-2 CEC`, `L-Band` for `Link 16`/`JSIDLS`, `UHF/L` for `Link 11`/`HN-900`, `X/Ku-Band` for `TTNT`/`MADL`).
  - Effective radiated power `P_tx = 0.20–0.50 kW` (`DatalinkEwProfile.TxPowerKw`) — roughly **200×–1000× weaker** than a search radar or standoff jammer, yielding realistic tactical intercept ranges rather than map-wide beacons.
- **Era-Gated Receiver Sensitivity (`[Gameplay Estimate]`):**
  - **`ModernWidebandELINT`** (`AN/ALQ-218`, `AN/SLQ-32(V)6/7`, `EP-3E`, `RC-135`, modern fighter EW): Clean bearing detection out to **`~45–90 nmi`** (LOS-limited, attenuated by own-jammer look-through deafness).
  - **`EarlyDigital`** (`SLQ-32(V)4-5`, 1980s–90s digital ESM): Short-range detection only (**`~20–35 nmi`**), slower classification (`2.0×` observation time).
  - **`Analog`** (1960s–70s `Watch Dog`, `WLR-1`, `SLQ-32(V)1-3`): **Cannot detect** digital datalink relays (radar/jammer receivers only).
- **ELINT, Journal & Triangulation Integration:**
  - Publishes a native `TrackBearing` + `IncomingSignalData` on eligible hostile passive ESM scans (inside [EsmInterceptPatch.cs](../../../src/SPEAR.EW/Patches/EsmInterceptPatch.cs) / [EwPassiveIntercepts.cs](../../../src/SPEAR.EW/State/EwPassiveIntercepts.cs)) with custom signal labels: **`"Unknown datalink"`** → classified **`"Datalink relay"`** (never leaks hidden platform identity!).
  - Appears in **ELINT Window (`EwElintWindow`)** and **ELINT Journal (`ElintJournalStore`)** with state `RELAY`.
  - Feeds **Networked Strobe Triangulation (`EwTriangulationManager`)**: `2+` networked enemy wideband ELINT receivers can triangulate the radar-silent relay aircraft and send CAP or a jammer beam onto it.
  - **100% Player & AI Symmetrical:** Hostile AI receives the exact same native passive bearing track as a human player.

---

## 5. UI & Anti-Clutter Map Overlay Mockup Design

> **Anti-Clutter Mandate:** The EW tactical map already renders radar envelopes, Burn-Through wedges, ESM exposure rings, jammer corridors, escort bubbles, racetrack orbits, and triangulation strobes. **Bucket #8 MUST NOT add fleet-wide line spaghetti or a new tall card in the EW tab.**

### 5.1 Unit Status → Electronic Warfare (Zero New Tall Cards)

#### Mockup A — Compact `EMITTER POWER` Card (Adds 1 Pill Button Only on Eligible Relays)

Today [BuildEmitterPowerCard](../../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs) has 3 buttons (`EMCON | Air: ON | Surf: ON`). On relay-eligible units, it expands cleanly into a **4-button single row**—no extra vertical height:

```text
┌─────────────────────────────────────────────────────────────────────────┐
│ EMITTER POWER                                        SILENT (EMCON)     │
│ ┌──────────┐  ┌──────────┐  ┌──────────┐  ┌──────────────────────────┐  │
│ │  EMCON   │  │ Air: OFF │  │ Surf:OFF │  │ Relay: EMCON (Muted)     │  │
│ └──────────┘  └──────────┘  └──────────┘  └──────────────────────────┘  │
└─────────────────────────────────────────────────────────────────────────┘

When radar-silent but NOT in EMCON (active stealth/covert relay):
┌─────────────────────────────────────────────────────────────────────────┐
│ EMITTER POWER                             0 Radars · Relaying 3 (L/C)   │
│ ┌──────────┐  ┌──────────┐  ┌──────────┐  ┌──────────────────────────┐  │
│ │  EMCON   │  │ Air: OFF │  │ Surf:OFF │  │ ● Relay: ON (3/10)       │  │
│ └──────────┘  └──────────┘  └──────────┘  └──────────────────────────┘  │
│  Tooltip on Relay button:                                               │
│  "Comms Relay (Tier A · Dedicated AEW/Gateway · 3/10 links active)      │
│   Bridges OTH and jammed friendly datalinks (1-hop max).                │
│   ACTIVE RELAYING emits L/C-Band RF detectable by modern enemy ELINT.   │
│   Click to turn OFF for radio silence without full EMCON."              │
└─────────────────────────────────────────────────────────────────────────┘
```

- **Button states:**
  - `Relay: ON` (idle, 0 links): muted cyan outline (`BrushCardBorder` / `BrushTextLight`) — zero ESM emission.
  - `● Relay: ON (3/10)` (actively relaying): bright cyan-teal border (`BrushCyan`), pill header appends `Relaying 3 (L/C)`.
  - `Relay: OFF` (player muted): dark gray (`BrushBtnInactive`, `BrushTextMuted`).
  - `Relay: EMCON` (forced silent by EMCON): amber muted, disabled visual cue (`Opacity = 0.55`).
  - `Relay: DMG` (CEC `Offline` / `Receive-Only`): amber/red muted with tooltip explaining air-search/CEC damage.
- Non-eligible units (`Tier 0`, submarines, land sites without relay capability) keep the exact existing 3-button row.

#### Mockup B — `INCOMING SPECTRUM PICTURE` Row & Hover Tooltip

Reuses the existing `Datalink / CEC` line and [UpdateDatalinkTooltip](../../../src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs):

```text
Summary line variants (1 line, fits existing slot):
  • Direct clear:   "Datalink / CEC: EW clear · 4 peers evaluated  [hover]"
  • Relayed clear:  "Datalink / CEC: Clear (2 relayed) · 4 peers evaluated  [hover]"
  • Anti-jam save:  "Datalink / CEC: 2 anti-jam relayed · 1 jammed  [hover]"
  • C2 relieved:    "C2 Disruption: HEAVY (Relay holding off-board link · local OODA slowed)"

Hover Tooltip (when hovering Datalink / CEC on DDG-51 Arleigh Burke):
┌─────────────────────────────────────────────────────────────────────────┐
│ EW assessment — DDG-51 Arleigh Burke                                    │
│ SPEAR simulation · Air-search 100.0%                                    │
│                                                                         │
│ DIRECT CLEAR:                                                           │
│ ● CG-67 Shiloh [USG-2 CEC] — EW clear (direct 14 nmi)                   │
│                                                                         │
│ RELAYED (1-HOP):                                                        │
│ ⇄ DDG-79 Oscar Austin [USG-2 CEC] — via E-2D #1 (OTH · 84 nmi)          │
│ ⇄ CVN-71 Roosevelt [Link 16] — via E-2D #1 (Anti-Jam · max load 0.31)   │
│                                                                         │
│ DISRUPTED:                                                              │
│ ✕ FFG-41 McClusky [Link 11] — JAMMED (no unjammed relay in reach)       │
│                                                                         │
│ MISSILE UPLINKS:                                                        │
│ • SM-6 (RIM-174) — Relayed via E-2D #1 (Anti-Jam)                       │
│ • SM-2MR — degraded (direct)                                            │
└─────────────────────────────────────────────────────────────────────────┘
```

#### Mockup C — `ELINT` Window Row (Enemy Perspective Hunting a Radar-Silent Relay)

```text
┌───────────────────┬────────────┬─────────┬──────────┬──────────────────┐
│ Emitter & ID      │ Brg · Band │ State   │ Strength │ Position         │
├───────────────────┼────────────┼─────────┼──────────┼──────────────────┤
│ Unknown datalink  │ 074° · L   │ RELAY   │ Weak     │ Bearing only     │
│   Identifying 62% │            │         │          │                  │
│ Datalink relay    │ 074° · C   │ RELAY   │ Medium   │ Shared fix ±4 nm │
└───────────────────┴────────────┴─────────┴──────────┴──────────────────┘
```

---

### 5.2 Anti-Clutter Tactical Map Overlay Design

To prevent map spaghetti while still giving immediate visual clarity when you need it, Relay Map Overlay obeys **five strict anti-clutter rules**:

1. **Selected-Unit Scoped ALWAYS (Ignores `Fleet` / `Group` Scope Expansion):**
   - Even if the player's main `MapOverlayScope` is set to `Group` or `Fleet`, **relay lines NEVER draw fleet-wide**. They ONLY draw for the **currently selected friendly unit**.
2. **Three Explicit Density Modes (`[UI] MapRelayOverlayMode`, Default = `SelectedOnly`):**
   - `SelectedOnly` *(default)*: Shows active 1-hop relay legs **only** for the currently selected friendly unit (if it is an active relay OR a relayed endpoint).
   - `AntiJamOnly`: Even quieter — draws **only** when a relay is actively defeating an enemy jammer (hides routine unjammed OTH CEC hops).
   - `Off`: Zero relay lines on the map (tooltip & EW tab still show full relay telemetry).
3. **Strict Per-Unit Line Cap:**
   - When selecting an **Endpoint** (e.g., `DDG-51`): draw at most **4 peer hops** + **2 missile uplink hops** (prioritizing Anti-Jam saves first, then highest-tier CEC OTH hops).
   - When selecting a **Relay Hub** (e.g., `E-2D #1`): draw at most **8 spoke lines** from the hub to its active served endpoints.
4. **Zero Idle / Zero Direct / Zero Enemy Lines / Zero Map Text Labels:**
   - Direct unjammed links draw **nothing**.
   - Idle relays (0 active links) draw **nothing**.
   - Enemy relays draw **nothing** (fog of war preserved; must be spotted via ELINT/ESM!).
   - **No floating text tags** on the map—names, bands, and jam loads live strictly in the EW tab tooltip.
5. **Subtle, Non-Competing Visual Styling (Distinct from Jammer Beams & Triangulation Strobes):**

| Visual Element | Stroke Style | Color (RGBA) | Width | Meaning |
|---|---|---|---|---|
| **OTH Relay Hop** | Fine dashed (`dash=6, gap=6`) | Muted Cyan-Teal `(79, 209, 197, 145)` (`57%` alpha) | `1.5 px` | Unjammed over-the-horizon 1-hop CEC / Link 16 bridge |
| **Anti-Jam Bypass Hop** | Crisp dashed (`dash=8, gap=4`) | Bright Sky-Cyan `(56, 189, 248, 205)` (`80%` alpha) | `2.0 px` | Active 1-hop bypass defeating an enemy jammer |
| **Active Relay Hub Marker** | Small diamond / open ring around `R` | Sky-Cyan `(56, 189, 248, 190)` | `1.5 px` | Instantly identifies which unit is acting as the relay hub |

#### Map Visual Mockup (Selected-Unit Only — Zero Fleet Spaghetti)

```text
CASE 1: Player selects ENDPOINT [DDG-51] (84 nm from DDG-79, jammed by EC-37B)

                   [EC-37B] (Red Jammer Beam -> amber cone)
                      \ \ \
                       \ \ \  (Direct link jammed)
                        v v v
   [DDG-51*]  ·······(nothing drawn on blocked direct path)·······  [DDG-79]
        \                                                          /
         \  -- -- -- -- (2.0px bright sky-cyan dash) -- -- -- --  /
          \                                                      /
           `----------->  ◇ [E-2D #1]  <------------------------'
                          (4px hub marker; NO text clutter;
                           other ships' relays stay HIDDEN)


CASE 2: Player selects RELAY HUB [E-2D #1] (serving 3 ships + 1 SM-6 uplink)

        [DDG-51]          [CG-67]          [CVN-71]
            \                |                /
             \  (1.5px teal) | (2.0px cyan)  / (1.5px teal)
              \              |              /
               `----->  ◇ [E-2D #1*]  <----'
                             |
                             : (2.0px cyan dash)
                             v
                         [SM-6 #4]

(Zero lines drawn between unrelated ships; toggling Off or selecting another unit clears instantly.)
```

---

## 6. Pillar Independence, Configuration & File Ownership

### 6.1 Clean Pillar Independence

| Active Configuration | Behavior |
|---|---|
| **`SPEAR.CEC` + `SPEAR.EW` (Integrated AIO)** | Full experience: realistic per-standard CEC horizon + 1-hop OTH relay + anti-jam peer & missile uplink bypass + Compass Call C2 isolation relief + huntable relay ESM + compact UI & selected-only map lines. |
| **`SPEAR.CEC` ON, `SPEAR.EW` OFF** | Realistic per-standard ship horizon (`USG-2`/`Link 16` LOS vs `Link 11` HF `250 nmi` vs `SATCOM` cue-only) + 1-hop OTH relay via airborne/ship relays works cleanly with zero EW dependency (respects `Emcon.Value` and `CecModuleSimulation.BlocksSender`). |
| **`SPEAR.EW` ON, `SPEAR.CEC` OFF** | Anti-jam 1-hop peer relay (for EW triangulation & Counter-ARM), mid-course missile uplink relay, Compass Call C2 isolation relief, relay ESM signature, UI toggle, and map overlay all work cleanly via runtime heuristics. |

### 6.2 Configuration Keys (`BepInEx/config/com.spear.seapower.cfg`)

- Under `[CEC.Relay]` (in `SPEAR.CEC/CecConfig.cs`):
  - `RealisticDatalinkHorizon = true` — Enforces real-world per-standard horizon (`CEC`/`Link 16` LOS vs `Link 11` HF groundwave vs `SATCOM` cue-only) instead of legacy infinite ship-to-ship reach.
  - `EnableOthDatalinkRelay = true` — Enables 1-hop airborne/ship over-the-horizon datalink relaying in CEC.
- Under `[EW.CommsRelay]` (in `SPEAR.EW/Config/EwConfig.cs`):
  - `EnableAntiJamRelay = true` — Enables 1-hop anti-jam bypass for jammed peer links, missile uplinks, and Compass Call C2 isolation relief.
  - `EnableRelayEsmSignature = true` — Emits modest detectable RF datalink signatures from actively relaying units onto eligible enemy passive ESM/ELINT receivers.
  - `MapRelayOverlayMode = SelectedOnly` (`Off` | `SelectedOnly` | `AntiJamOnly`) — Controls anti-clutter tactical map relay line rendering.

### 6.3 Exact Implementation Touchpoints

| Pillar | New / Modified Files | Responsibility |
|---|---|---|
| **`SPEAR.CEC`** | `src/SPEAR.CEC/CecConfig.cs` | Add `[CEC.Relay]` settings (`RealisticDatalinkHorizon`, `EnableOthDatalinkRelay`). |
| **`SPEAR.CEC`** | `src/SPEAR.CEC/CecRelayMath.cs` *(new, pure)* | Pure propagation reach helpers (`Usg2Cec`/`Link16` LOS vs `Link11` `250 nmi` HF vs `SatcomUplink`), relay tier/capacity classification, deterministic 1-hop scoring. |
| **`SPEAR.CEC`** | `src/SPEAR.CEC/CecCapability.cs` | Replace blanket `Vessel ↔ Vessel = +Infinity` with per-standard reach; add 1-hop OTH relay resolution in `ArePlatformsInDatalinkReach` & `ResolveBestDatalinkPair`; respect `Emcon.Value`, `CecModuleSimulation.BlocksSender`, and an optional EW callback delegate for manual `CommsRelay: OFF` / jam-load filtering. |
| **`SPEAR.CEC`** | `src/SPEAR.CEC/CecDebugOverlay.cs` | Display active OTH relay status in CEC diagnostics (`Alt+F10` / `Ctrl+F10`). |
| **`SPEAR.EW`** | `src/SPEAR.EW/Physics/DatalinkRelayMath.cs` *(new, pure)* | Pure 1-hop anti-jam scoring, co-band self-jamming check, C2 isolation relief clamp, and relay ESM signal/era-range math (zero Unity deps). |
| **`SPEAR.EW`** | `src/SPEAR.EW/State/EwDatalinkRelayManager.cs` *(new)* | Per-unit `CommsRelay` toggle state, active relay registry (`ActiveRelays`, slot counts, `2.0 s` expiry), peer & missile 1-hop relay solver, zero-GC snapshot export for UI/map/ESM. |
| **`SPEAR.EW`** | `src/SPEAR.EW/State/EwDatalinkManager.cs` | Call `EwDatalinkRelayManager` on jammed direct peer (`>= 1.00f`) and degraded/OTH missile uplink (`>= 0.35f`); extend `PeerCacheEntry` & `LivePeerLinkRecord` with `RelayUnitId`, `RelayName`, `RelayReason`. |
| **`SPEAR.EW`** | `src/SPEAR.EW/Compat/CecEwBridge.cs` | Wire `SPEAR.CEC` relay eligibility/override hook (so manual `Comms Relay: OFF` and jammed relay legs coordinate cleanly across built-in CEC & EW without double-scanning). |
| **`SPEAR.EW`** | `src/SPEAR.EW/State/EwC2AttackManager.cs` | Apply Layer-1 isolation relief when victim has an active unjammed relay to a non-isolated friendly peer (lift `LocalPlotOnly`/`NoDatalinkSource` while preserving local OODA friction). |
| **`SPEAR.EW`** | `src/SPEAR.EW/State/EwPassiveIntercepts.cs` + `Patches/EsmInterceptPatch.cs` + `State/EwTriangulationManager.cs` | Inject active-relay RF intercepts into hostile passive ESM (`ModernWidebandELINT` / short-range `EarlyDigital`), `"Unknown datalink"` → `"Datalink relay"`, ELINT window/journal `RELAY` state, and triangulation participation. |
| **`SPEAR.EW`** | `src/SPEAR.EW/UI/EwUnitStatusTabPatch.cs` | 4th `Relay: ON/OFF` pill button in `EMITTER POWER` card (eligible units only) + `RELAYED (1-HOP)` section in Datalink hover tooltip + C2 relief badge. |
| **`SPEAR.EW`** | `src/SPEAR.EW/UI/EwMapOverlayManager.cs` | Pre-allocated zero-GC selected-unit-only dashed relay polyline pool (`MaxRelayLines = 8` hub / `6` endpoint) + subtle relay hub diamond; respects `MapRelayOverlayMode`. |
| **`SPEAR.EW`** | `src/SPEAR.EW/UI/EwDebugOverlay.cs` + `Config/EwConfig.cs` | Add `[EW.CommsRelay]` config keys and F10 telemetry counters (`activeRelays`, `relayedPeers`, `relayedUplinks`, `c2ReliefCount`, `relayEsmDetections`). |

---

## 7. Verification & QA Plan

### 7.1 Offline Calibration & Zero-GC Checks (`.\scripts\test-offline.ps1`)
1. **`SPEAR.CEC.Tests`:**
   - Per-standard direct reach: `Usg2Cec` / `Link16` capped at ship LOS (`~22–28 nmi`), `Link11` reaches `250 nmi` HF groundwave (scaled by `CecModuleSimulation.PairFactor`), `SatcomUplink` never promotes to `Tier1_FullCec`.
   - 1-hop OTH relay bridges `80 nmi` ship-to-ship `Usg2Cec` via airborne `E-2D` or `45 nmi` via middle picket `DDG`; fails if relay is in EMCON, grounded, submerged, `Tier 0`, or `Receive-Only`/`Offline` damaged.
   - Stealth protocol integrity: `Link 11` helo cannot bridge `F-35 MADL`; only `IsGateway` can.
   - Zero-GC allocation check (`0 bytes` steady-state) on direct & relayed evaluations.
2. **`SPEAR.EW.Tests`:**
   - Inline jammer jams direct `A ↔ B` (`>= 1.00`), off-axis relay `R` yields `max(load_AR, load_RB) < 1.00` via directional sidelobe nulling / cone escape / `1/R²`; close-in omnidirectional flooding on `A` still blocks `R → A` (honesty test).
   - Strict 1-hop invariant (2-hop chains rejected) and per-tier capacity caps (`Tier A: 10`, `Tier B: 6`, `Tier C: 3`).
   - Co-band non-AESA self-jamming disqualifies `R`; `MultiBeamAESA` or non-overlapping band stays eligible.
   - Missile uplink relay: `SM-6`/`SM-2` eligible; pure `RadioCommand` (`SA-2`/`SA-3`), pitbull ARH, and IR missiles excluded.
   - Compass Call C2 isolation relief: active unjammed relay to non-isolated peer lifts `Severe` `LocalPlotOnly` while preserving `OrientMult` local OODA slowdown; jammed relay gives zero relief.
   - Relay ESM signature: `ModernWidebandELINT` detects at `45–90 nmi`, `EarlyDigital` at `20–35 nmi`, `Analog` returns `0`; idle relay emits `0`.
   - Zero-GC steady-state allocation benchmark (`0 bytes`).

### 7.2 Live In-Game Verification (Batched Upon Implementation)
- **Existing Regression:** Re-run `SPEAR-CEC-03` (`python -B tools/run_qa_matrix.py --case SPEAR-CEC-03`) and `SPEAR-ELINT` to verify zero regressions and expected `Link 11` HF groundwave behavior.
- **New Manual / Automated Mission (`tests/manual/SPEAR-EW-CommsRelay-01.ini`):**
  1. Two `Burke`/`Tico` ships `75 nmi` apart without aircraft → verify direct `USG-2 CEC` out of horizon, `Link 11` HF active; launch/orbit `E-2D` → verify `USG-2 CEC` restored via `E-2D` (`OTH`), selected-only teal dashed line appears ONLY when `DDG` or `E-2D` is selected.
  2. Bring Red `EC-37B` / `EA-18G` inline to jam `DDG ↔ CG` + `SM-6` uplink + inflict `Severe` C2 isolation → verify off-axis `E-2D` / flanking `DDG` switches to bright sky-cyan `Anti-Jam` bypass, saves `SM-6` uplink, and relieves `Severe` off-board isolation while keeping local OODA slowdown.
  3. Toggle `Relay: OFF` or `EMCON` on `E-2D` → verify link immediately drops back to jammed/isolated and relay ESM emission ceases.
  4. Switch to Red wideband ELINT (`ALQ-218` / `SLQ-32(V)7`) → verify radar-silent relaying `E-2D` appears in ELINT as `Unknown datalink` → `Datalink relay` (and disappears when idle/EMCON).
  5. Inspect screenshots at 1080p to confirm zero map spaghetti (`SelectedOnly` vs `AntiJamOnly` vs `Off`) and clean 4-button `EMITTER POWER` alignment.
