# SPEAR.Radar Phase 4 — Manual Verification Sheet

**Mission:** `tests/manual/SPEAR-Radar-04-Chaff.ini` (100% base-game vanilla assets; deployed to `...\StreamingAssets\user\missions\`)  
**Diagnostics:** `Ctrl+Shift+F6` (**SPEAR Radar Diagnostics**) and `Ctrl+Shift+F7` (**SPEAR Seeker Diagnostics**)  
**Spec:** [PHASE_4_CHAFF_CLUTTER.md](PHASE_4_CHAFF_CLUTTER.md)

## Setup
1. Launch `SPEAR Radar 04 - Passive Chaff Clutter, Shadowing & CW Illuminator Attenuation`.
2. Open `Ctrl+Shift+F6` and `Ctrl+Shift+F7`. Confirm:
   - `Chaff: 0 (clouds=0)` in `Ctrl+Shift+F6`.
   - `Active Clouds: 0 (passive=0)` in `Ctrl+Shift+F7`.
3. Select **Ticonderoga** (`usn_cg_ticonderoga`) and fire manual chaff (`SRBOC` / `usn_rr144_chaff` or `all_ship_chaff`) toward the east bearing where the Red targets sit (note: you can also switch `WeaponStatus` to trigger defensive chaff during an incoming missile test).

## Checklist

| ID | Check | Expected Result | Status |
|---|---|---|---|
| `RD4-01` | Shared passive chaff registry | Firing ship chaff immediately increments `clouds=` in `Ctrl+Shift+F6` and `Active Clouds: ... (passive=...)` in `Ctrl+Shift+F7`. | Pending |
| `RD4-02` | Legacy pulse vs. PESA PD fast target | Looking across the same passive chaff bearing at **MiG-23MLD #2** (fast inbound low target), **Knox** (`SPS-10`/`SPS-40`) loses far more effective range / shows `[CHAFF -XdB]` than **Ticonderoga** (`SPY-1A` S-band PD). | Pending |
| `RD4-03` | 3D elevation cone (own-ship vs. escort) | For **MiG-23MLD #1** (~8.1 nmi / 32,800 ft ≈ 33.6° el), own-ship **Ticonderoga** looking through a close bloom can show `[CHAFF -XdB]`, while **Knox** ~1.2 nmi west stays clear of high-elevation shadowing (only intersecting low-elevation surface/horizon paths like **Kara** / **MiG-23MLD #2**). | Pending |
| `RD4-04` | CW illuminator path loss (`AN/SPG-62`) | Engage a Red aircraft with `SM-2` (`WeaponStatus=Free` on Ticonderoga) through own-ship fresh chaff bloom. `Ctrl+Shift+F7` displays `Illum -X.XdB` on the SARH missile when the `AN/SPG-62` X-band beam traverses the passive cloud volume. | Pending |
| `RD4-05` | Beaming / Doppler-matched target | On **MiG-23MLD #3** (perpendicular heading `000`), even **Ticonderoga** (`SPY-1A`) sees stronger chaff clutter degradation than against the fast closing target because relative radial velocity drops into the turbulent dipole spread. | Pending |
| `RD4-06` | Active RF repeater (`Nulka`) exclusion *(if using Euromod)* | Launching `Nulka` (`usn_mk234_nulka`) increments `Active Clouds` but keeps `passive=0` and triggers zero search-radar `[CHAFF]` degradation or `Illum -dB`. | Pending |
| `RD4-07` | Mission reload & toggle cleanliness | Setting `EnableChaffClutter = false` under `[Radar.Propagation]` in `com.spear.seapower.cfg` returns neutral radar/illuminator output; reloading the mission clears `clouds=0` cleanly. | Pending |
