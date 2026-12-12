# 05 — Developer Workflows & Roadmap

## 1. Updating Unit, Radar, Missile, or Matrix Data

The authoritative real-world capability datasets live in [data/cec_tables/](file:///G:/Project/CEC_mod/data/cec_tables):
- `00_Glossary.csv` — Reference definitions
- `01_Core_CEC_matrix.csv` — Core architecture reference
- `02_Datalink_Compatibility_Matrix.csv` — 10x10 standard-to-standard interaction matrix
- `03_Ships.csv` — 514 ships & land SAM/radar batteries
- `04_Aircraft.csv` — 268 aircraft
- `05_Radars.csv` — 557 radars
- `06_Missiles.csv` — 410 missiles

### Workflow
1. Edit the CSV files in `data/cec_tables/` (**never** edit [CecDataTables.g.cs](file:///G:/Project/CEC_mod/CecMod/CecDataTables.g.cs) manually).
2. Validate CSV parsing and matrix completeness:
   ```powershell
   python G:\Project\CEC_mod\tools\generate_cec_tables.py --verify
   ```
   Confirm `Verification: 0 unmapped entities, 0 missing matrix pairs.`
3. Regenerate `CecMod/CecDataTables.g.cs` and the GitHub Pages interactive database viewer (`docs/index.html`):
   ```powershell
   python G:\Project\CEC_mod\tools\generate_cec_tables.py
   python G:\Project\CEC_mod\tools\generate_github_pages.py
   ```
4. **Known Generator Pitfall**: In `tools/generate_cec_tables.py` (`parse_guidance_family`), `"SARH"` **must** be checked before `"ARH"` because `"ARH"` is a substring of `"SARH"` (fixed in v0.4.1).

## 2. Building & Staging the Mod

- **Run Automated Unit Tests (`CecMod.Tests`)**:
  ```powershell
  dotnet run --project G:\Project\CEC_mod\CecMod.Tests\CecMod.Tests.csproj -c Release
  ```
  Exercises external profile INI scanning, Mod Manager priority order, built-in override protection, `CopyFrom=` inheritance + cycle/missing-target guards, doctrinal sanity clamping, BOM/comment/typo tolerance, and O(1) lookup performance without requiring Unity or Sea Power runtime assemblies.
- **Release Compile Only**:
  ```powershell
  dotnet build G:\Project\CEC_mod\CecMod\CecMod.csproj -c Release
  ```
  Override game path if needed via `-p:GameDir="..."` (default: `G:\Program Files (x86)\Steam\steamapps\common\Sea Power`).
- **Build + Package `dist\CecMod\` + Stage to Sea Power `StreamingAssets`**:
  ```powershell
  powershell -ExecutionPolicy Bypass -File G:\Project\CEC_mod\stage_workshop.ps1
  ```
  `stage_workshop.ps1` copies `CecMod.dll`, `CecMod.pdb`, `workshop/_info.ini`, `workshop/preview.jpg` (enforcing Sea Power's `< 1,000,000` byte Workshop preview limit), `docs/cec_profiles.template.ini`, and `docs/MODDER_GUIDE.md` into `dist/CecMod` and `<GameDir>\Sea Power_Data\StreamingAssets\CecMod`.
- **Regenerate Steam Workshop 8-Image Gallery (`workshop/workshop_images_*.jpg`)**:
  ```powershell
  python G:\Project\CEC_mod\tools\generate_workshop_gallery.py
  ```
  Renders 8 `1920x1080` gallery slides (`< 2,000,000` bytes each) combining text-free naval artwork backdrops, real in-game screenshot callouts, and HTML/SVG tactical diagrams via headless Microsoft Edge.

## 3. In-Game Verification & Logging
- Open Sea Power's Developer Menu (`F10`) and click **CEC Datalink** (or **CEC** on the top developer toolbar, or press `Alt + F10` / `Ctrl + F10`) to open `CecDebugOverlay` and inspect live Shooter Tier, Datalinks, EMCON state, Consort reach, Hover Telemetry, live Weapon State (`_engageState`, `Target Bearing` vs `Firing Arc`), and `AUTONOMOUS AI (WEAPONS FREE)` diagnostics.
- Inspect `BepInEx/LogOutput.log` for `[CEC]` runtime entries (`Launch-on-Remote`, `Handoff`, `Terminal-Illum Handoff`, `Detected ExtendedGuidance assembly`) as well as snapshots mirrored from clicking `"Log Snapshot to F10 Event Log"`.

## 4. Roadmap & Active Specs
- **Current Release (`v0.9.8`)**: 4-Tier CEC qualification engine, 10x10 datalink matrix, Project Mountain Top Forward Pass SARH, Own-Ship Terminal Illumination CEC LOR, stealth MADL/IFDL intra-flight isolation & airborne gateway bridging, 4/3-earth radio-horizon reach & strict SATCOM gating, autonomous `Weapons Free` EMCON protection, 15-hook `ExtendedGuidance` runtime compatibility bridge, contextual hover telemetry, `CecDebugOverlay` (`Alt+F10` / `Ctrl+F10`), and **External Modder CEC Profile Support** (`<ModRoot>/cec_profiles.ini` & `<ModRoot>/cec/*.ini`, `CopyFrom=` inheritance, doctrinal clamping, BepInEx config protection, and live F10 reload), covering 782 built-in platforms (514 ships & SAM batteries including `Kirov II Refits (2016 and 2025)`, 268 aircraft), 557 radars, and 410 missiles across all major Steam Workshop packs.
- **Planned / Approved Next Module (Not Yet Implemented in `CecMod/`)**:
  - [TASK_DYNAMIC_RCS.md](file:///G:/Project/CEC_mod/TASK_DYNAMIC_RCS.md) — **Dynamic Radar Cross Section (RCS) Engine**: Event-driven external weapon & pylon RCS delta on aircraft, incremental RCS shedding on weapon release, residual pylon floor RCS, 3D yaw/pitch/bank aspect projection, stealth weapon bay door bloom, and FCR aspect correction.
