# SPEAR Unified Brand Icon Design

**Issue:** #103  
**Branch:** `feat/spear-brand-icon`  
**Date:** 2026-12-29

## Intent & Why
Players should immediately recognize every SPEAR-owned panel and every SPEAR-injected section inside native *Sea Power* windows as part of the SPEAR mod—not vanilla UI or generic bullet text.

## Source Mark
Derived directly from `workshop/branding/spear_monogram_512.svg`:
- Outer chevron (6-vertex spearhead polygon, brand red `#BA2619`)
- Inner dart (4-vertex arrow polygon, pure white `#FFFFFF`)
- Background box (`#0D1014`) and corner ticks stripped so the mark floats cleanly on any panel.

## Approaches Considered
1. **Shared vector mark + Noesis template/visual injection + embedded/procedural RGBA32 texture for IMGUI *(Selected)***
   - One canonical geometry source in `SPEAR.Core/SpearBrandMark.cs` normalized to `0..16` (matching `EwIcons.cs`).
   - Pure vector `Noesis.Path` in all Noesis UI (razor sharp at every DPI, zero blurriness, clean foreground tinting).
   - 4×4 supersampled software-rasterized `Texture2D` for Unity IMGUI (zero new assembly references such as `UnityEngine.ImageConversionModule`).
   - Two variants: **brand color** (`#BA2619` + `#FFFFFF`) on SPEAR-owned chrome, and **foreground-tinted monochrome** on injected sections inside native *Sea Power* panels.
2. **Single embedded PNG sprite everywhere** — simpler asset pipeline, but harder to tint for native/hover/disabled states, skips the cached `Noesis.Path` pattern `EwIcons.cs` already uses, and softens at odd scales.
3. **Real icon on SPEAR panels + Unicode triangle (`▲`) in stat cards** — zero risk on native views, but generic glyphs do not read as the SPEAR brand mark.

## Surface Coverage
| Surface | System | Variant |
| --- | --- | --- |
| `F10 → SPEAR` button | IMGUI | Brand color (`13×13`) |
| `PillarMenu` settings window title bar | IMGUI | Brand color (`14×14`) via `SpearOverlayUi` |
| All 6 pillar debug overlays (`EW`, `CEC`, `RCS`, `IR`, `Radar`, `Seeker`) | IMGUI | Brand color (`14×14`) via `SpearOverlayUi.DrawTitleBarCloseButton` |
| `EwEnergyStripHud` flyout header | IMGUI | Brand color (`13×13`) |
| `EwBottomBarButton` (`EW` / `EW !`) | Noesis | Brand color (`11×11`) |
| `EwDrawerShell` top rail brand cap, drawer header & pinned window headers | Noesis | Brand color (`12×12`) |
| Tactical Doctrine *Air Defense / AWS* category header | Noesis | Monochrome tint (`13×13`) replacing borrowed `AutoEngage` icon |
| Unit Reference stat cards (`ObjectInformationView`) — SPEAR `DetailFacts` rows & `── Header ──` blocks | Noesis | Monochrome tint (`9×9` on fact rows, `11×11` on section headers) |
| In-mission Sensor Info (`SensorInfoContentView` / `SensorInfoTabViewModel`) | Noesis | Monochrome tint (`10×10`) compact `SPEAR` divider header |

## Non-Goals / Constraints
- Do not modify vanilla `.ini` files or break `MuseumDetailFact` / `SensorInfoTabViewModel.InfoText` compatibility for any caller or test.
- Do not add `UnityEngine.ImageConversionModule` dependency (keep `SPEAR.Game.csproj` references untouched).
- Keep Noesis visual-tree decorators debounced/dirty-flagged and tracked via `ConditionalWeakTable` so they never allocate per frame or duplicate icons.
- Offline unit tests cover vector geometry, symmetry, supersampled rasterizer output, and text-block splitting. In-game visual appearance stays pending manual QA on the open PR before merge.
