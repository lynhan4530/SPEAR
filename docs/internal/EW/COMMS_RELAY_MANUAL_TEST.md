# Bucket #8 — Anti-Jam Comms Relay & Realistic CEC Horizon Test Table

> **Build Verified:** `SPEAR.Game.dll` Release SHA-256 `899EFCBCA6B9E6B962698399EF7C22E2DA9D1FFA1EC2B7B4EA75600DE4558D5F` (2026-12-15)  
> **Primary Test Mission (100% Vanilla Base Game):** [SPEAR-EW-CommsRelay-01.ini](../../../tests/manual/SPEAR-EW-CommsRelay-01.ini)  
> **Focused M03/M04 Mission (requires `EA-37B-Compass-Call`):** [SPEAR-EW-CommsRelay-02-M03M04.ini](../../../tests/manual/SPEAR-EW-CommsRelay-02-M03M04.ini)  
> **Companion C2 Mission:** [SPEAR-EW-CompassCall-01-C2Attack.ini](../../../tests/manual/SPEAR-EW-CompassCall-01-C2Attack.ini)  
> **Design Spec:** [ANTI_JAM_COMMS_RELAY.md](ANTI_JAM_COMMS_RELAY.md) · **Player Guide:** [Comms Relay Guide](https://github.com/lynhan4530/SPEAR/wiki/EW-Comms-Relay)

---

## 1. Automated Verification Results (Offline + Live `SeaPowerAgyMCP`)

| ID | Verification Check | Scope | Status | Evidence / Measured Result |
|---|---|---|---|---|
| **CR-A01** | Release build & full offline suites (`Core`, `Seeker`, `IR`, `EW`, `CEC`, `spear_qa`, `generate_cec_tables`) | Offline | **PASS** | `build-package.ps1` exited `0`; `SPEAR.CEC.Tests` 23/23 passed (incl. `Relay propagation and legacy mode`, `Relay tiers, score and allocation`), `SPEAR.EW.Tests` all passed (`Relay.Spatial`, `Capacity`, `Score`, `SelfJam`, `Uplink`, `Load`, `C2`, `ESM`, `Journal`, `Relay.GC: 0 bytes`), `test_spear_qa.py` 25/25 passed. |
| **CR-A02** | Live startup ownership, Harmony patch registration & zero errors | Live (`SeaPowerAgyMCP`) | **PASS** | `RCS: 17`, `CEC: 31`, `EW: 81`, `Seeker: 10` patched methods; **0 patch errors**, **0 SPEAR errors/exceptions**, `lastLoadWarnings: []`, `43.9–118.0 FPS`. |
| **CR-A03** | Realistic ship-to-ship LOS horizon + HF `Link 11` fallback (with `E-2C` in EMCON) | Live (`SPEAR-EW-CommsRelay-01.ini`) | **PASS** | `Ticonderoga ↔ Daniels` (`~13 nmi`) = **`Link 16` (`Tier 2`)**; `Ticonderoga ↔ Bunker Hill` (`~59 nmi`) & `Daniels ↔ Bunker Hill` (`~46 nmi`) = **`Link 11` (`Tier 3`)** (no infinite ship `Link 16`). |
| **CR-A04** | 1-hop airborne OTH relay upgrade (`VAW-112` clears EMCON / covert relay ON) | Live (`SPEAR-EW-CommsRelay-01.ini`) | **PASS** | Immediately after enabling relay on `VAW-112`, `Ticonderoga ↔ Bunker Hill` & `Daniels ↔ Bunker Hill` upgraded `Link 11` → **`Link 16` (`Tier 2`)** with `totalPeerCount = 4` intact; `Ticonderoga` EW tab showed `Datalink / CEC: 1 peer relayed · EW clear [hover]`. |
| **CR-A05** | Anti-jam bypass under active `Tu-16P` Buket jamming + honest receiver saturation | Live (`SPEAR-EW-CommsRelay-01.ini`) | **PASS** | With `Tu-16P` jamming `Ticonderoga` (`-85%` SPY-1A corridor loss), `Ticonderoga ↔ Bunker Hill` stayed **`Link 16`, `jamLoad = 0.34`, `jammed = false`** via `VAW-112` (`● Relay: ON (2/10)`), while `Ticonderoga ↔ VAQ-138` (`Link 11`) remained honestly **`JAMMED` (`jamLoad = 12.55`)**. |
| **CR-A06** | Strict EMCON veto collapses active relay links | Live (`SPEAR-EW-CommsRelay-01.ini`) | **PASS** | Putting `VAW-112` back into `EMCON = true` dropped `Ticonderoga ↔ Bunker Hill` (`0.34 → 46.23 JAMMED`, `Link 11`) and `Daniels ↔ Bunker Hill` (`0.009 → 1.37 JAMMED`, `Link 11`). |
| **CR-A07** | Compact 4-button `EMITTER POWER` layout & `Datalink / CEC` summary rendering (1080p) | Live (Screenshot verified) | **PASS** | Verified on `Ticonderoga` (`Relay: ON (0/6)`, `1 peer relayed · 1 disrupted`) and `VAW-112` (`1 Radar(s) Active · Relaying 2`, `● Relay: ON (2/10)`). Zero new tall cards or overlap. |

---

## 2. Live Manual & Regression Verification Results

All seven follow-up checks have now been verified live in Sea Power (2026-12-15):

| ID | Check | Scope | Status | Evidence / Measured Result |
|---|---|---|---|---|
| **CR-M01** | Click **`Relay: ON/OFF/EMCON`**, covert radar-silent relay & hover **`Datalink / CEC`** tooltip | Live (Manual) | **PASS** | Confirmed instant commanded UI updates (even paused), no `EMCON` + `Air: ON` clash, covert radar-silent relaying (`Air: OFF` + `● Relay: ON`), live slot counts (`● Relay: ON (2/10)` / `● Relay: ON (1/6)`), and `RELAYED (1-HOP)` tooltip breakdown. |
| **CR-M02** | Tactical Map Overlay (`SelectedOnly` / `AntiJamOnly` / `Off`) & zero map clutter | Live (Manual) | **PASS** | Confirmed dashed cyan relay arcs + hub diamond render strictly for the selected friendly unit with zero fleet-wide clutter. |
| **CR-M03** | Live Missile Mid-Course Uplink Relay (`SM-2MR` Anti-Jam & OTH vs `RadioCommand` exclusion) | Live (Manual, `SPEAR-EW-CommsRelay-02-M03M04.ini`) | **PASS** | Verified `Ticonderoga` `RIM-66C` mid-course uplink routed via `VAW-114` under Red `EA-37B` broadside `C2Attack` jamming (with `DatalinkEwPatch` mid-course rescue guarding terminal SARH illumination honestly). |
| **CR-M04** | Compass Call `Severe` → `Heavy` C2 Isolation Relief badge & off-board targeting | Live (Manual, `SPEAR-EW-CommsRelay-02-M03M04.ini`) | **PASS** | Verified Red `EA-37B` broadside (`27 nmi`, `C2Attack`) drove `Ticonderoga` into red `C2 disruption · Severe` (`Local plot only forced`), and enabling `VAW-112` (`35 nmi`, non-isolated) stepped `Ticonderoga` to amber `C2 disruption · Heavy (Relay holding off-board link · local OODA slowed)` with `Network link via VAW-112` while keeping local OODA slowdown active. |
| **CR-M05** | Huntable Hostile Relay ESM (`ELINT` Window + Journal + Receiver Tiers) | Live (Manual) | **PASS** | Verified at `50 nmi`: `43rd ECS` (`Wideband`) detected active radar-silent hostile relay as **`Datalink relay | Known | 355° | L Band | RELAY | Weak | Bearing only`**, while `VAQ-138` (`Early digital`, ~34–40 nmi max) stayed quiet at `50 nmi`, idle `0/10` relays emitted zero ESM, and `Analog` receivers stayed blind. |
| **CR-M06** | Surface Ship Tier B OTH Relay (`Leyte Gulf`) & CEC Damage **`Relay: DMG`** lockout | Live (Manual) | **PASS** | Verified 3-ship picket chain (`Ticonderoga` — `16.4 nmi` — `Leyte Gulf` — `19.4 nmi` — `Bunker Hill`) bridged covertly (`● Relay: ON (1/6)`, `Radar quiet · Relaying 1`), and damaging `Leyte Gulf` air-search radars flipped the button to amber `Relay: DMG` cleanly with zero crash/freeze. |
| **CR-M07** | `SPEAR-CEC-03` progressive degradation matrix (12 cases) | Live (Unattended `run_qa_matrix.py --case SPEAR-CEC-03`) | **PASS** | **12/12 PASS** (`103.2 FPS`, `PatchErr=0`, `BridgeErr=0`, `DynEwErr=0`, `Restored and verified 16 file states`): `TC-06` `+4.007s` (paused `+2.006s` held 5.00 s), `TC-07` `250.00 nmi → 166.67 nmi` (`13.0 nmi` in, `110.1 nmi` in on `Link 11` HF groundwave), `TC-08` `+12.001s` Receive-Only, `TC-11` full recovery to `250.00 nmi`, `TC-12` `Nimitz 0.0152975 → 0.0229462` (`1.5×` exact). |

---

## 3. Issues Caught & Fixed During Live / Manual Verification

1. **Read-only OTH peer visibility (`EwDatalinkManager.cs`):** Clearing EMCON on `VAW-112` dropped `Bunker Hill` from `Ticonderoga`'s read-only UI peer list because `!commit && hub != null` returned `Incompatible`. Fixed read-only OTH/anti-jam evaluation without committing or emitting ESM.
2. **Covert radar-silent relay & instant UI feedback (`EwDatalinkRelayManager.cs`, `CecCapability.Relay.cs`, `EwUnitStateManager.cs`, `EwUnitStatusTabPatch.cs`):** Vanilla `ObjectBase.CheckEMCON()` forces `Emcon = true` whenever radars are OFF; added per-unit covert-relay override so clicking `Relay: EMCON` enables radar-silent forwarding without waking radars, fixed `EMCON` + `Air: ON` highlight clash via commanded sensor state (`_requestEnable`/`_requestDisable`), and refreshed UI immediately on click even while paused.
3. **Live taskforce relay synchronization (`EwDatalinkRelayManager.cs`, `EwDatalinkManager.cs`):** Active relay ledger previously populated only during active weapon engagement checks, leaving `VAW-112` at `(0/10)` and Tactical Map relay lines empty during normal fleet surveillance. Added zero-GC `0.75s` periodic taskforce relay sync + immediate re-sync on button toggles.
4. **Live `Relay: DMG` refresh & re-entrancy fix (`CecModuleSimulation.cs`, `CecCapability.Relay.cs`, `CecEwBridge.cs`, `EwUnitStatusTabPatch.cs`):** Wired `RefreshLiveStatus()` to refresh `EMITTER POWER`, prioritized `Relay: DMG` over `Relay: EMCON`, and wrote `Samples[targetIdx]` *before* firing `NotifyDamageStateChanged()` to prevent a `StackOverflowException` when radar damage occurred.
5. **Mid-course missile uplink rescue (`DatalinkEwPatch.cs`, `EwDatalinkManager.cs`):** Allowed mid-course datalink missiles dropped by vanilla horizon/jamming `CheckRadioConnection()` to attempt 1-hop relay rescue while strictly excluding terminal SARH illumination.
6. **`SPEAR-CEC-03` QA alignment (`tools/cec_qa.py`, `tools/CecProbe.cs`, `tools/run_qa_matrix.py`, `tools/spear_qa.py`, `tests/fake_cec.py`, `tests/test_spear_qa.py`):** Updated `TC-07`/`TC-11` expectations for `250 nmi` `Link 11` HF groundwave scaling (`250 → 166.67 nmi`), cleared `EwDatalinkManager` direct cache inside `CecProbe.EwLoads` for exact `TC-12` timestamp parity, added `-ExecutionPolicy Bypass` for Windows PowerShell runners, and added a `2s` radar sweep settle in `TC-06`.
