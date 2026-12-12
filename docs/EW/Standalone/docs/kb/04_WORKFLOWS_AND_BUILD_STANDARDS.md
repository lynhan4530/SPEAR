# 04 — Developer Workflows, Build Standards & Zero-GC Rules (`SP_DynamicEW`)

## 1. Project & Build Setup

Use the reference `.csproj` and staging scripts in [docs/reference_templates/](file:///G:/Project/DynamicEW/docs/reference_templates) when initializing C# mod source (`DynamicEwMod/`):
- **Target Framework**: `netstandard2.1` (`<LangVersion>latest</LangVersion>`, `<AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>`).
- **Default Game Paths**:
  - `GameDir`: `G:\Program Files (x86)\Steam\steamapps\common\Sea Power`
  - `ManagedDir`: `$(GameDir)\Sea Power_Data\Managed` (`Seapower-Scripts.dll`, `UnityEngine*.dll`, `UniRx.dll`)
  - `BepInExCore`: `$(GameDir)\BepInEx\core` (`BepInEx.dll`, `0Harmony.dll`)
  - `AnchorChainDll`: `$(GameDir)\..\..\workshop\content\1286220\3380210757\AnchorChain.dll`
  - Mark all game/BepInEx/AnchorChain `<Reference>` entries `<Private>false</Private>`.
- **Build Command**:
  ```powershell
  # Standard shell:
  dotnet build G:\Project\DynamicEW\DynamicEwMod\DynamicEwMod.csproj -c Release

  # Inside sandboxed AI terminals where %APPDATA%\NuGet is blocked:
  $env:APPDATA='G:\Project\DynamicEW\scratch'; dotnet build G:\Project\DynamicEW\DynamicEwMod\DynamicEwMod.csproj -c Release
  $env:APPDATA='G:\Project\DynamicEW\scratch'; dotnet run --project G:\Project\DynamicEW\Tools\EwCalibrationTest\EwCalibrationTest.csproj -c Release
  ```
- **Workshop & `StreamingAssets` Staging (Mandatory After Every Playable Phase)**:
  - Run [stage_workshop.ps1](file:///G:/Project/DynamicEW/stage_workshop.ps1) (or copy `DynamicEwMod.dll`, `DynamicEwMod.pdb`, [workshop/_info.ini](file:///G:/Project/DynamicEW/workshop/_info.ini), and [workshop/preview.jpg](file:///G:/Project/DynamicEW/workshop/preview.jpg) `< 1,000,000` bytes) into `dist\DynamicEwMod\` and `<GameDir>\Sea Power_Data\StreamingAssets\DynamicEwMod\` so Anchor Chain / *Sea Power* Mod Manager loads `DynamicEwMod` identically to `CecMod`, `DynamicIrMod`, and `SP_DynamicRCS`.
  - Also deploy the phase's `DynamicEW-P<N>-TC*` test mission `.ini` files from `tests\missions\` into `<GameDir>\Sea Power_Data\StreamingAssets\user\missions\` (see [05_TEST_MISSIONS_AND_VERIFICATION.md](file:///G:/Project/DynamicEW/docs/kb/05_TEST_MISSIONS_AND_VERIFICATION.md)).
- **Headless Steam Workshop Publishing (No Game Launch Required)**:
  - Run [publish_workshop.ps1](file:///G:/Project/DynamicEW/publish_workshop.ps1) to build, stage, run pre-flight safety checks (blocking `SeaPowerTestBridge.dll` or oversized `preview.jpg`), and push `dist\DynamicEwMod\` directly to Steam Workshop via the standalone [Tools/WorkshopUploader](file:///G:/Project/DynamicEW/Tools/WorkshopUploader/WorkshopUploader.csproj) tool (reads [workshop/publish.json](file:///G:/Project/DynamicEW/workshop/publish.json) and piggybacks on the open Steam desktop client using `<GameDir>\Sea Power_Data\Plugins\x86_64\steam_api64.dll` — no password, no Steam Guard prompt, and *Sea Power* stays closed):
  ```powershell
  # Safe pre-flight + Steam connection check (no upload):
  powershell -NoProfile -ExecutionPolicy Bypass -File "G:\Project\DynamicEW\publish_workshop.ps1" -DryRun

  # Live Workshop update (files + changelog only; keeps Workshop page title/description/thumbnail intact):
  powershell -NoProfile -ExecutionPolicy Bypass -File "G:\Project\DynamicEW\publish_workshop.ps1" -Note "v0.5.1: Fixed ARM mid-air freeze and dual-mode ARM EW isolation"

  # Also update the Steam Workshop thumbnail from preview.jpg:
  powershell -NoProfile -ExecutionPolicy Bypass -File "G:\Project\DynamicEW\publish_workshop.ps1" -UpdatePreview -Note "v0.5.1: ..."
  ```

## 2. Inspecting & Decompiling Live `Seapower-Scripts.dll`

Never guess game assembly internals. Run the prebuilt `Decompiler.exe` in `scratch/Decompiler/` directly (works offline without NuGet restore):
```powershell
# Search types matching pattern
G:\Project\DynamicEW\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe list "G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll" "ECM"

# Search string usage across all methods in assembly
G:\Project\DynamicEW\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe search "G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll" "StandoffNoiseFactor"

# Decompile a single class cleanly
G:\Project\DynamicEW\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe decompile "G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll" "SeaPower.ECM" "G:\Project\DynamicEW\scratch\live_ECM.cs"
```

## 3. Zero-GC & Main-Thread Performance Standards

`RadarCalculator.createRadarEcho`, `RadarCalculator.ApplyJammingToDetectionRange`, `ECM.StandoffNoiseFactor`, `ECM.SelfScreenNoisePower`, `SensorSystemECM.OnFixedUpdate`, and `Missile.CalculateDeviation` run synchronously on Unity's **main thread**. Follow these strict invariants in all hot-path code:

1. **Zero Heap Allocations in Hot Paths**:
   - No `new` reference objects, no temporary `List<>` / `Dictionary<>` / `float[]`, no string interpolation or `ToLowerInvariant()` calls inside radar/ECM evaluation loops.
2. **No LINQ or Enumerator Boxing**:
   - Never use `.Where()`, `.Sum()`, `.Any()`, `.Select()`, or interface `IEnumerable` iteration inside hot EW loops.
   - Pre-compute static radar ECCM tiers, jammer power/band/technique profiles, and missile seeker ECCM generations once at initialization.
3. **Analytical Geometry Only (No Extra Raycasts)**:
   - Mainlobe vs. sidelobe off-axis angles and escort cover sectors must use analytical `Vector3.Dot` math, never extra `Physics.Raycast` calls (let vanilla `SensorSystemECM.OnFixedUpdate` and `UnitSensorCache` handle terrain/horizon LOS).
4. **`O(1)` State Lookups & Lifecycle Cleanup**:
   - Key per-unit / per-weapon cached EW state dictionaries by `int UniqueID` (or `ConditionalWeakTable<,>`).
   - Remove destroyed/despawned objects on `ObjectBase.OnDestroy` and `ObjectBase.destroyObject` so dictionaries never leak across long missions or campaigns.
5. **Strict Cross-Mod Isolation**:
   - Never mutate `_sensorData._minRCS` / `_maxRCS` (owned by `SP_DynamicRCS` / `BandRcsPatch`) and never alter `IRSeeker` / `SensorInfrared` behavior (owned by `SP_DynamicIR`).
