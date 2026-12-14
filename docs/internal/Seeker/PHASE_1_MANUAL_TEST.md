# SPEAR.Seeker Phase 1 — Manual In-Game Verification Sheet

> **Mission:** [SPEAR-Seeker-01-Phase1.ini](../../../tests/manual/SPEAR-Seeker-01-Phase1.ini) (100% vanilla base-game units, Sea State 5)  
> **Prerequisites:** Stage `dist\SPEAR\SPEAR.Game.dll` into Sea Power, ensure `[Seeker] Enabled = true` in `BepInEx/config/com.spear.seapower.cfg`, and disable standalone mods.  
> **Tools to Open In-Game:**
> - **F10 → SPEAR** (`Ctrl+Shift+F8`) to confirm `Seeker: Built-in active`
> - **`Ctrl+Shift+F7`** to open `SPEAR Seeker Diagnostics` overlay
> - **F10 → Event Log** (enable `Interception` & `Debug` filters) to inspect `SeekerClutter` / `SeekerMultipath` factors
> - Click any in-flight RF missile to inspect the native **Seeker Status** panel

---

## Test Cases

| ID | Feature Under Test | Setup / Player Action | Expected Result (Pass Criteria) |
|---|---|---|---|
| **SK-01** | **Startup, Zero Patch Errors & F10 Hub** | Launch mission; open `BepInEx/LogOutput.log`, `Ctrl+Shift+F8`, and `Ctrl+Shift+F7`. | Log shows `[Seeker] Loaded 496 RF missile seeker profiles` and `[Seeker] Built-in active. Patch owner: com.spear.seapower.seeker. Game methods patched: ... Patch errors: 0.`; `Ctrl+Shift+F7` shows `SeaState 5 (Hs=3.25m, sigma=0.81m, Tp=7.8s)`. |
| **SK-02** | **Look-Down Clutter & Monostatic/Bistatic Doppler Notch** | Select **Blue F-14A #1** (25,000 ft) and fire **AIM-54A** (ARH) and **AIM-7F** (SARH) at **Red MiG-23MLD** (800 ft, beaming `000`). Select the missile in flight. | `Ctrl+Shift+F7` shows `Early PD`, `LD` / `NOTCH`, radial speed near `0 kt`; native Seeker Status panel appends `· Early PD` and `[NOTCH]` or `[LOOK-DOWN]`; missile degrades or drops lock while MiG-23 holds beam in look-down. |
| **SK-03** | **Look-Up Immunity (No False Notch)** | Select **Blue F-14A #2** (1,000 ft) and fire **AIM-54A** / **AIM-7F** upward at **Red Tu-16P** (28,000 ft, beaming `000`). | `Ctrl+Shift+F7` shows `Look-Up`, `Clear`, `Retain 100%`; native Seeker Status panel shows NO `[NOTCH]` and NO `[LOOK-DOWN]` despite the Tu-16 beaming at `90°`. |
| **SK-04** | **Surface Ship Non-Notching** | Select **Blue Ticonderoga** and fire **RGM-84 Harpoon** salvo at **Red Slava** (heading `000`, beam-on at ~15 kt). | Harpoon tracks and homes on Slava normally; `Ctrl+Shift+F7` does **not** flag `[NOTCH]` or sea-skimmer multipath against the surface vessel. |
| **SK-05** | **Sea-Skimmer Multipath & Wave-Crest Shadowing (SS5)** | Watch Red **Slava** (`SA-N-6` / `SA-N-4`) and **Udaloy** (`SA-N-9` Command) engage Blue's incoming sea-skimming **Harpoons** (`33–50 ft` in Sea State 5). Click an intercepting SAM and watch `Ctrl+Shift+F7`. | `Ctrl+Shift+F7` increments `Multipath` and `Wave Shadow` counters; low-grazing SAMs show `MP/Glint` (`x0.xx X.Xm`) or `WAVE SHADOW` and native Seeker Status panel displays `[MULTIPATH]` / `[WAVE SHADOW]`. |
| **SK-06** | **Static Low-Alt Replacement & Combat Log Factors** | Open **F10 → Event Log (`Interception`)** during **SK-05** (and optionally change Sea State to `1` via F10 Environment and re-test). | `Ctrl+Shift+F7` increments `LowAlt Replaced`; `INTERCEPT` / `MISS` event log entries print `SeekerMultipath:` (and `SeekerClutter:` when applicable) instead of silently applying vanilla's flat low-altitude penalty. |
| **SK-07** | **Independent Toggle OFF** | Uncheck `Seeker` in `Ctrl+Shift+F8` (sets `[Seeker] Enabled = false`), restart Sea Power, reload mission. | Log shows `[Seeker] Disabled. No hooks or overlay registered.`; `Ctrl+Shift+F7` does not open; native Seeker Status panel shows unmodified vanilla text. |

---

## Live QA Verification Record (2026-12-15)

- **Build & Profile:** `dist\SPEAR\SPEAR.Game.dll` (`com.spear.seapower` `0.3.0`, all 4 Stage 1 pillars + `SPEAR.Seeker` active under Keel `0.9.0`, Sea Power `SPEAR-Seeker-01-Phase1.ini`, Sea State 5).
- **Offline Suites:** `scripts/build-package.ps1` exited `0` — `SPEAR.Core.Tests` (9/9, 0 B GC), `SPEAR.Seeker.Tests` (9/9, 496 CSV profiles, 0 B GC across 100k evals, including diving SARH vs diving ARH bistatic illuminator-leg multipath check), `SPEAR.IR.Tests`, `SPEAR.EW.Tests`, `SPEAR.CEC.Tests` (21/21), and `test_spear_qa.py` (25/25).
- **Live Telemetry & Logs:**
  - **SK-01 (Startup & Stability):** PASS — `[Seeker] Loaded 496 RF missile seeker profiles from embedded table.`, `[Seeker] Built-in active. Patch owner: com.spear.seapower.seeker. Game methods patched: 10. Patch errors: 0.`, zero SPEAR warnings/errors/exceptions, `55.3 FPS` (`18.5 ms` avg frame time) at `249.5 s` elapsed.
  - **SK-02 (Look-Down Clutter):** PASS — Blue High `F-14A` (`25,000 ft`) `AIM-54A` vs Red Low `MiG-23MLD` (`800 ft`) logged `SeekerClutter: 95.7%` (`[39]`) and `SeekerClutter: 95.6%` (`[40]`).
  - **SK-03 (Look-Up Immunity):** PASS — Blue Low `F-14A` (`1,000 ft`) `AIM-54A` vs Red High `Tu-16P` (`28,000 ft`) logged `Altitude: 100%` (`[31]`) with zero `SeekerClutter` and zero `SeekerMultipath`.
  - **SK-05 & SK-06 (Bistatic SARH Sea-Skimmer Multipath & Static Low-Alt Replacement):** PASS — Red `Slava` `SA-N-6` vs Blue sea-skimming `RGM-84C` in Sea State 5 logged `Altitude: 100%` (vanilla static low-altitude dice penalty cleanly suppressed) and `SeekerMultipath: 88.8–88.9%` (`[76]`, `[92]`, `[126]`).
  - **Live QA Finding Fixed:** Initial run revealed that diving lofted `SA-N-6` missiles escaped seeker-only multipath; added bistatic shipboard illuminator-leg multipath & wave-crest shadowing to `RfPropagationMath.EvaluateFull` and wired both `SARH` and `RadioCommand` shipboard radar geometry in `InterceptionCalibrationPatch`, then rebuilt and re-verified live.
