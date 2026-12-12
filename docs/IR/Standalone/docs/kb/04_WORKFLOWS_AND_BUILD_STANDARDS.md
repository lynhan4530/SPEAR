# 04 — Developer Workflows, Build Standards & Zero-GC Rules

## 1. Project & Build Setup

Use the reference `.csproj` and staging scripts in [docs/reference_templates/](file:///G:/Project/DynamicIR/docs/reference_templates) when initializing C# mod source:
- **Target Framework**: `netstandard2.1` (`<LangVersion>latest</LangVersion>`, `<AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>`).
- **Default Game Paths**:
  - `GameDir`: `G:\Program Files (x86)\Steam\steamapps\common\Sea Power`
  - `ManagedDir`: `$(GameDir)\Sea Power_Data\Managed` (`Seapower-Scripts.dll`, `UnityEngine*.dll`, `UniRx.dll`)
  - `BepInExCore`: `$(GameDir)\BepInEx\core` (`BepInEx.dll`, `0Harmony.dll`)
  - `AnchorChainDll`: `$(GameDir)\..\..\workshop\content\1286220\3380210757\AnchorChain.dll`
  - Mark all game/BepInEx/AnchorChain `<Reference>` entries `<Private>false</Private>`.
- **Build Command**:
  ```powershell
  dotnet build G:\Project\DynamicIR\DynamicIrMod\DynamicIrMod.csproj -c Release
  ```
- **Workshop & StreamingAssets Staging** (see [stage_workshop.ps1.ref](file:///G:/Project/DynamicIR/docs/reference_templates/stage_workshop.ps1.ref) and [_info.ini.ref](file:///G:/Project/DynamicIR/docs/reference_templates/_info.ini.ref)):
  - Package compiled `.dll`, `.pdb`, `_info.ini`, and `preview.jpg` (must be `< 1,000,000` bytes for Steam Workshop) into `dist\<ModName>\` and `<GameDir>\Sea Power_Data\StreamingAssets\<ModName>\`.

## 2. Inspecting & Decompiling Live `Seapower-Scripts.dll`

Never guess game assembly internals. Run the prebuilt `Decompiler.exe` in `scratch/Decompiler/` directly (works offline without NuGet restore) or build `scratch/Decompiler/Decompiler.csproj` (keep `scratch/Decompiler/bin/` and `obj/` gitignored):
```powershell
# Search types matching pattern
G:\Project\DynamicIR\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe list "G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll" "Sensor"

# Search string usage across all methods in assembly
G:\Project\DynamicIR\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe search "G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll" "CalculateIRScalingFactor"

# Decompile a single class cleanly
G:\Project\DynamicIR\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe decompile "G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\Managed\Seapower-Scripts.dll" "SeaPower.IRSeeker" "G:\Project\DynamicIR\scratch\IRSeeker.cs"
```

## 3. Zero-GC & Main-Thread Performance Standards

`SensorSystemVisual.CheckObjectDetection`, `SensorUtils.CalculateVisualRange`, `SensorUtils.CalculateTargetIRValue`, `SensorUtils.CalculateIRScalingFactor`, and `IRSeeker.isInRange` / `IRSeeker.searchForTarget` run synchronously on Unity's **main thread**. Follow these strict invariants in all hot-path code:

1. **Zero Heap Allocations in Hot Paths**:
   - No `new` reference objects, no temporary `List<>` / `Dictionary<>` / `float[]`, no string interpolation or `ToLowerInvariant()` calls inside `CheckObjectDetection`, `CalculateTargetIRValue`, `CalculateIRScalingFactor`, or `IRSeeker.isInRange`.
   - Reuse `scratch ?? Globals._sensorEchoes.getFreeInstance()` identically to vanilla.
2. **No LINQ or Enumerator Boxing**:
   - Never use `.Where()`, `.Sum()`, `.Any()`, `.Select()`, or interface `IEnumerable` iteration inside IR sensor or seeker loops.
   - Pre-compute static platform thermal profiles (IR stealth tier, nozzle shielding class, helicopter HIRSS flag, ship powerplant class) once at initialization (`Aircraft.init`, `Helicopter.init`, `Vessel` / `ObjectBase` init, `SensorData.ReadSensorData`).
3. **No Physics Raycasts in IR Patches**:
   - Aspect, dorsal-exhaust shielding, and plume geometry must use analytical `Vector3.Dot` math against `targetTransform.forward`, `targetTransform.up`, and `targetTransform.right`, never `Physics.Raycast` (let existing `UnitSensorCache.UnitsHaveDirectlLOS` handle terrain/horizon LOS).
4. **`O(1)` State Lookups & Lifecycle Cleanup**:
   - Key per-unit cached thermal state dictionaries by `int UniqueID` (or `ConditionalWeakTable<ObjectBase, ...>`).
   - Remove destroyed/despawned objects on `ObjectBase.OnDestroy` and `ObjectBase.destroyObject` so dictionaries never leak across long missions or campaigns.
5. **Preserve Visual & Radar Isolation**:
   - Visual sensors (`SensorSystemVisual._systemType == SystemType.SensorVisual`) and radar echoes (`SensorUtils.calculateTargetReflectionValue`) must remain 100% isolated from IR-only thermal range math.
