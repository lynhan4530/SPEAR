# SPEAR.Radar Phase 1 — Manual In-Game Verification Sheet

> **Test Mission:** [tests/manual/SPEAR-Radar-01-Phase1.ini](../../../tests/manual/SPEAR-Radar-01-Phase1.ini)  
> **Overlay Hotkey:** `Ctrl+Shift+F6` (**SPEAR Radar Diagnostics**)  
> **Settings:** `F10 → SPEAR → Radar` (`[Radar] Enabled = true` in `BepInEx/config/com.spear.seapower.cfg`)  
> **Status:** Signed off by player in live Sea Power (`RD-01`–`RD-08` passed, 2026-12-20; Release DLL SHA-256 `4AA5D6672670EDAE305ED2FC1955AB36F6BD9EE002F28149FFB141D3317ECBDC`)

## Test Checklist

| ID | Scenario | Expected Behavior | Result |
| --- | --- | --- | --- |
| `RD-01` | Boot & `Ctrl+Shift+F6` overlay | Log shows `[Radar] Built-in active. Patch owner: com.spear.seapower.radar. Game methods patched: ... Patch errors: 0.` and `Loaded 1253 radar catalog profiles.` Overlay shows `SPY-1A` (`PESA/PD`), `SPG-62` (`3D/MTI [Slaved CW]`), `SPS-49` (`2D/MTI`), `SPS-40` (`2D/Pulse`), `AN/APS-115` (`3D/MTI [MPA]`), `AN/AWG-9` (`3D/PD`). | `[x]` |
| `RD-02` | Clear-sky look-up non-notch | Select `Ticonderoga` or `Knox` vs high beaming `MiG-23MLD #2` (`28,000 ft`, heading `000`). Shows `Clut=1.00`, no `[NOTCH]` even with `Vr ≈ 0 kt`. | `[x]` |
| `RD-03` | Airborne look-down clutter & beaming notch | Select `F-14A` (`25,000 ft`, `AN/AWG-9` `3D/PD`) vs low beaming `MiG-23MLD #1` (`250 ft`, heading `000`). Shows `Clut < 0.45`, `[NOTCH]` while `|Vr| <= 45 kt`. Turn `F-14A` (or `MiG-23` in F10) so `|Vr| > 100 kt` → `[NOTCH]` clears and `Final` range jumps back up. | `[x]` |
| `RD-04` | Sea-skimmer multipath & wave shadowing | Select `Ticonderoga` vs low `MiG-23MLD #1` (`250 ft / 76 m`) or an inbound sea-skimming missile in `Sea State 5`. Shows `MP < 0.92`, plus intermittent `[WAVE]` sweeps (`Wave=0.00`) on very low sea-skimmers (`<= ~35 ft`) without firing rings strobing to `0 nm`. Switch weather to `Sea State 1–2` in F10 → `[WAVE]` disappears. | `[x]` |
| `RD-05` | Surface & periscope sea clutter | In `Sea State 5`: select `Ticonderoga`/`Knox` vs `Kara CG` (`Clut >= 0.90`, large ship barely degraded). Compare submerged `Oscar SSGN` (`Periscope` depth) on `P-3C` (`AN/APS-115` `[MPA]`) vs `Knox`/`Ticonderoga` standard surface radar (`SPS-10`/`SPS-55`) — standard ship radar suffers heavier `Clut` loss than `P-3C` `[MPA]`. | `[x]` |
| `RD-06` | ITU-R rain attenuation & cloud top | In `Overcast + Rain` (`Top ≈ 2743 m / 9000 ft`): (a) `SPY-1A` (`S-band`) shows `Rain >= 0.90` even at long range; (b) `X-band` radar (`AN/AWG-9`, `SPS-55`) loses noticeably more % at long range than short range (`4 nmi`), and `NonCoherentPulse` (`SPS-40`/`SPS-10`) shows rain clutter; (c) `F-14A` (`25,000 ft`) vs `MiG-23 #2` (`28,000 ft`, both above cloud top) shows **`Rain=1.00`**. | `[x]` |
| `RD-07` | FCR coast hysteresis & slaved `SPG-62` | Engage a low/beaming target with `Knox` (independent FCR) vs `Ticonderoga` (`SPY-1A` + `SPG-62`). Independent FCR shows `[COAST]` for `1.5–2.5 s` before breaking track (never corrupting `_associatedTargets` or wedging launch channels); `SPG-62` passes through cleanly as `[Slaved CW]`. | `[x]` |
| `RD-08` | Zero double-counting with `SPEAR.Seeker` | Fire an active radar missile (`AIM-54A` from `F-14A` or `RGM-84` from `Ticonderoga`). Verify `Ctrl+Shift+F6` shows **zero** entries for active missile seekers (owned strictly by `SPEAR.Seeker` on `Ctrl+Shift+F7`). | `[x]` |
