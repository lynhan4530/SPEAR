# SPEAR.Radar Phase 2 — Manual Verification Sheet

> **Test Mission:** [SPEAR-Radar-02-Phase2.ini](../../../tests/manual/SPEAR-Radar-02-Phase2.ini) *(vanilla units only)*  
> **Prerequisites:** Build installed via `.\scripts\build-package.ps1` (or copied `dist\SPEAR\SPEAR.Game.dll`), Sea Power launched with `SPEAR` enabled, open **`Ctrl+Shift+F6`** (`RadarDebugOverlay`).  
> **Related Spec:** [Phase 2 Spec — Antenna Scan Loss, Scan Cadence & Elevation Envelope](PHASE_2_ANTENNA_AND_SCAN.md)  
> **Status:** Signed off by player in live Sea Power (`RD2-01`–`RD2-08` passed 2026-12-21; `Loaded 1254 radar catalog profiles.`, `Game methods patched: 16. Patch errors: 0.` verified in `BepInEx/LogOutput.log`; post-test CIWS `+85°` + overlay polish packaged at SHA-256 `095AA00B0756878B14D97E77FCAE9CE2AFEB4075CE4F0ACC99B970C027551EF1`)

## Quick Setup
Copy `tests/manual/SPEAR-Radar-02-Phase2.ini` into Sea Power's `Sea Power_Data/StreamingAssets/user/missions/` folder (or load via Mission Editor / F10 loader). All ships and aircraft are placed with radars ON and `WeaponStatus=Hold`.

## Verification Checklist (`RD2-01` – `RD2-08`)

| ID | Check | Expected Result (`Ctrl+Shift+F6` + Tactical Map) | Status |
| --- | --- | --- | --- |
| `RD2-01` | Boot, catalog load & overlay layout | Log shows `Loaded 1254 radar catalog profiles.` and `Patch errors: 0.` Overlay (`1280 px` wide) displays `Catalog: 1254` and renders cleanly with **no clipping/wrapping** on `Topo`, `Sweep`, `Scan`, `El°`, and `Flags`. | `[x]` |
| `RD2-02` | `SPY-1A` 4-face scalloping (`±45°/±135°`, `+15°` cant) | Select `Ticonderoga` (`Heading=0`). Target on quarter (`45°`) shows higher `Scan` (`~0.98`) than target dead ahead (`0°`, `Scan ≈ 0.78–0.80`) with `[SCAN]`. `Sweep=2.0s/1h` (`1-sweep confirm`). | `[x]` |
| `RD2-03` | `USS Enterprise` `SPS-32`/`SPS-33` (`0°` offset billboards) | Select `Enterprise` (`Heading=0`). `SPS-32` & `SPS-33` show `Topo=4-Face`. Target dead ahead (`0°`) shows **higher** `Scan` (`~1.00`) than target on quarter (`45°`, `~0.80`) — exact opposite of Aegis! | `[x]` |
| `RD2-04` | 2D ship radar zenith cone (`55°`) | Select `Knox` (`SPS-40` `2D/Pulse`, `Dish`). Overhead high-altitude `Tu-22M` / `MiG-23` crossing above `55°` elevation drops to `Scan=BLIND`, `Final=0.0`, **`[ZENITH]`** flag, and `Zenith Blind` counter increments. Below `40°` shows `1.00`. | `[x]` |
| `RD2-05` | `F-14A` `AN/AWG-9` mechanical bar-scan vs. `SPY-1A` | Select `F-14A` (`AN/AWG-9`, `3D/PD`, `Dish`). Equipped list shows **`Sweep=3.5s/1h`** (or `2h` when Reaction Time / OODA Observe is ON). Targets do NOT blink out between sweeps (`TrackComponent.MaxAge` synced). | `[x]` |
| `RD2-06` | `E-2C` `AN/APS-138` AWACS symmetric `±30°` cone | Select `E-2C` (`25,000 ft`). `Kara` surface ship directly underneath (`|El| > 30°`) shows `Scan=BLIND` and **`[ZENITH]`**. Targets at normal standoff range (`|El| < 20°`) show full `Scan=1.00`. | `[x]` |
| `RD2-07` | EMCON shutdown/resume & `100×` time compression | Toggle `Knox` radars OFF, wait 5 s, toggle ON -> stale 2-sweep memory clears cleanly (`Radar.setActive` transition guard). Run at `100×` time compression -> 2-sweep radars **continue confirming contacts normally** (never permanently blinded!). | `[x]` |
| `RD2-08` | Config toggles & `Reload Profiles` | Toggle `EnableArrayScanLoss` / `EnableElevationEnvelope` / `EnableAntennaScanCadence` in `BepInEx/config/com.spear.seapower.cfg` (`[Radar.Antenna]`) and confirm neutral behavior when OFF. Verify zero errors in `BepInEx/LogOutput.log`. | `[x]` |
