# IR Discovery & Live-Engine Analysis (`SP_DynamicIR`)

> **Status**: Public Release `v1.1.1` (Phases 1–4 + Chase the Sun + Cloud/Weather Seeker Fix — Aircraft, Missiles, 217-Missile Seeker Calibration, Ships/Fires/Helos, Uncaged IR EMCON, Environmental Look-Down Clutter & Solar Glare, True "Chase the Sun" Seeker Spoofing, Overcast Burn-Through Fix, F10 Overlay)  
> **Target Project**: `SP_DynamicIR` (`DynamicIrMod.dll`, standalone BepInEx + Anchor Chain companion mod to `SP_DynamicRCS`, zero `.ini` overrides)  
> **Target Game**: *Sea Power: Naval Combat in the Missile Age* (`Seapower-Scripts.dll`, Unity 2022.3 Mono, .NET Standard 2.1, BepInEx 5.4.21, Harmony 2.2)

---

## 1. Executive Summary

An exhaustive audit of live `Seapower-Scripts.dll`, vanilla and Workshop `.ini` files, and installed Workshop mods (notably *ExtendedGuidance*) reveals that *Sea Power*'s Infrared (IR) simulation is split across **three disconnected pipelines**:

1. **IRST & FLIR Unit Sensors** (`SensorSystemVisual` with `SystemType.SensorInfrared` — covering `EOTS`, `EODAS`, `OLS-27/30/35`, `101KS-V`, `TP-23M/26`, `AN/AAS-33`, `AN/AAQ-6/16`, and naval/land `FLIR`s):
   - **Currently broken for thermal physics.** They compute `SensorUtils.CalculateTargetIRValue`, **discard `_irEmission`**, hardcode `obj2._rcs = 1f`, and return static `VisualIdentificationRange * 1f` (minus sunlight/night penalties). Afterburner, throttle, Mach skin heating, aspect, and IR stealth have **zero effect** on any IRST or FLIR in the game.
2. **Vanilla IR-Homing Missiles** (`IRSeeker`, `ObjectBase.GetWeaponSeekerLimit`, `SensorUtils.CalculateIRScalingFactor`):
   - Ignore `_sensorData._irSignatureValue` for lock-on range, provide zero IR-stealth differentiation for 5th-gen platforms, invert head-on vs. beam aspect (`0.32` nose vs. `0.165` beam), evaluate aspect from `_launchPosition` instead of live missile position in flight, turn negative above `120,000 ft`, and leave ships/fires, burning rocket motors, and helicopters flat (`1.0x`).
3. ***ExtendedGuidance* (`3784474738`) IR / IIR Missile Seekers**:
   - Already models altitude/humidity IR transmission, sea/land background clutter, flare burn-decay curves, and IIR brightness/shape countermeasure rejection—**but still calls vanilla `SensorUtils.CalculateIRScalingFactor` and reads `target._sensorData._irSignatureValue`** to determine target thermal intensity!

Additionally, a critical `.ini` parsing bug in `IRSignatureValues.getIRSignatureValue` silently converts numeric Workshop `IRSignature=` entries (such as `IRSignature=0.00001` on stealth cruise missiles like `LRASM`) into **`Medium` (`100.0`)**.

**Architectural Conclusion — "IR Missile Synergy":**  
By building **one unified, zero-GC Target Thermal Engine** in `SP_DynamicIR`, we can simultaneously:
- Overhaul **IRST & FLIR sensors** (`SensorInfrared`) to detect targets by real thermal intensity, aspect, stealth shaping, afterburner, Mach skin heating, rocket burn, and ship powerplant/fire heat; and
- Feed the exact same physically accurate thermal intensity and numeric `IRSignature` fix through `CalculateIRScalingFactor` + `_irSignatureValue` so **both vanilla IR missiles and *ExtendedGuidance* IR/IIR missiles** automatically share the same thermal truth without conflicting with *ExtendedGuidance*'s seeker tracking, atmosphere, or flare rejection math.

---

## 2. Verified Live Game Engine Audit (`Seapower-Scripts.dll`)

All file paths and line numbers below refer to verified decompiled sources in `G:\Project\DynamicIR\scratch\`.

### 2.1 IRST & FLIR Detection Pipeline (`SensorSystemVisual.cs`, `live_SensorUtils.cs`, `VisualRecord.cs`)

1. **Sensor Type Routing**:
   - `ObjectBaseLoader` (`live_ObjectBaseLoader.cs:1983-1985`) and `WeaponSystemHardpoint` (`live_WeaponSystemHardpoint.cs:434-436`) instantiate `Type=Infrared` sensors as `SensorSystemVisual` with `_systemType = BaseSystem.SystemType.SensorInfrared`.
   - In `sensors.ini`, entries like `[1st_Gen_FLIR]`, `[2nd_Gen_FLIR]`, `[3rd_Gen_FLIR]`, `[TP-23M]`, `[TP-26]`, and `[IRSight]` use `Kind=Visual` and `UseIRValues=True` (noted in `sensors.ini` comments as `"Affects only Encyclopedia. For correct type display"`, stored in `VisualRecord.UseIRValues` at `VisualRecord.cs:20-21`). Some Workshop mods (e.g., `plaaf_j-20a` `EORD-31 EOTS`, `wp_su-57` `101KS-V`) write `Infrared=True` alongside `Kind=Visual`, while several Workshop aircraft (`wp_su-33` `oeps-27k`, `wp_su-27` `oeps-27`, `wp_su-35s` `oeps-35`, `usn_f-35c` `AN/AAQ-40 EOTS` / `AN/AAQ-37 EODAS`, `usaf_b-2_spirit` `EOIS`) author `Type=Visual` in their aircraft `.ini`—which `IrstSensorPatch` + `ThermalProfileCatalog.IsKnownInfraredSystem` automatically promotes to `SystemType.SensorInfrared` at load time.
2. **Why IRST & FLIR Ignore Heat Today**:
   - Both `SensorSystemVisual.GetRange` (`SensorSystemVisual.cs:201`) and `SensorSystemVisual.CheckObjectDetection` (`SensorSystemVisual.cs:339`) call:
     ```csharp
     SensorUtils.CalculateVisualRange(_baseObject, targetObject, _nightVisionLevel, out rcs,
         _systemType == SystemType.SensorInfrared, ...)
     ```
   - Inside `SensorUtils.CalculateVisualRangeFromPosition` (`live_SensorUtils.cs:360-399`):
     - Line `374`: Starts with `num = targetObject._sensorData.VisualIdentificationRange` (or weapon `maxRCS` tier at `368-369`).
     - Line `391`: Calls `ModifyVisualIdentificationRangeByEnvironmentalConditions(..., useIrLevels, ignoreClouds)`. Because `useIrLevels == true`, lines `489-525` (`if (!useIrLevels)`) skip sunlight/moonlight/night-vision darkness scaling—so IRST sees equally far day or night, while still taking cloud (`scattered 0.5x`, `broken 0.25x`, `overcast 0.001x`) and precipitation (`rain 0.75x`, `snow 0.5x`, `fog 0.33x`) attenuation (`406-456`).
     - Line `392`: Calls `CalculateTargetIRValue(targetObject, ownPosition, scratch)` (`live_SensorUtils.cs:169-183`), which computes `_irEmission` **and then hardcodes `obj2._rcs = 1f;` (`line 181`)**.
     - Lines `393-398`: `rcs = sensorEcho._rcs;` (`1f`) -> **`return num * rcs;`** (`VisualIdentificationRange * 1f`).
   - Result: `_irEmission` is completely thrown away! `SensorSystemVisual` only multiplies `VisualIdentificationRange` by `_maxRangeMultiplier` (and `_lookDownMultiplier` when `IsInLookDown` triggers at `SensorSystemVisual.cs:381-389`).
3. **Hard `15 nmi * MaxRangeMultiplier` Ceiling (`SensorSystemVisual.cs:57, 85-86, 322`)**:
   - `SensorSystemVisual.MaxRangeInMeters` is a hardcoded constant `413.39243f` Unity units (`15.0 nmi`).
   - During `LoadFromInI`, line `85-86` computes `_absoluteMaxRangeSq = (MaxRangeInMeters * _maxRangeMultiplier)^2`.
   - During `CheckObjectDetection`, line `322` immediately rejects any target beyond `_absoluteMaxRangeSq` (`45 nmi` for a `3.0x` sensor, `52.5 nmi` for a `3.5x` sensor).
   - **Implication for `SP_DynamicIR`:** Long-range IRST detection of afterburning fighters and boosting rocket motors (`50–70+ nmi` horizon-permitting) will require lifting or bypassing `_absoluteMaxRangeSq` when `_systemType == SystemType.SensorInfrared` (and checking `UnitSensorCache.VisualHorizon` / `UnitsHaveDirectlLOS` rather than `15 nmi * _maxRangeMultiplier`).
4. **Telemetry & F10 DM Sensors (`live_DM_Sensors.cs:526, 1217, 1631-1655`)**:
   - `DM_Sensors` already formats IR debug lines (`Own IR Signature = ...`, `Return = ...`, `IR base ID range = ...`) using `debugVisualDatum._signalValue` (`rcs`). Returning a meaningful thermal range multiplier into `rcs` (or patching `SensorSystemVisual` directly) integrates cleanly with existing debug telemetry.

---

### 2.2 Vanilla IR Heat Formula (`SensorUtils.CalculateIRScalingFactor`, `live_SensorUtils.cs:185-239`)

Live decompiled formula (`live_SensorUtils.cs:185-239`):

```csharp
float result = 1f;
if (obj.isAirTarget())
{
    // 1. Kinetic / aerodynamic term
    result = Mathf.Pow(obj.UnityVelocityVector.magnitude, 2.5f) / 140f
           * ((120000f - obj.transform.position.y * 220.47266f) / 120000f);

    if (obj._type == ObjectBase.ObjectType.Aircraft)
    {
        // 2. Engine thrust term
        float num = 3f * ((float)aircraft.Ap._engineCount / 80000f);
        // telegraph 0..4 => 0.5x / 0.8x / 0.9x / 1.0x _maxDryThrust, or 1.5x _maxWetThrust (telegraph == 4)
        // 3. Aspect term (Utils.GetShotAspect(ownPosition, obj), folded to [0..180])
        // >= 160°: num3 = 1f
        // <  160°: num3 = 0.04f + 0.28f * Mathf.Pow(Mathf.Max(0f, Mathf.Cos(rad)), 1.5f) + Mathf.Pow(angleDeg / 180f, 3f)
        result += num * num3;
    }
    else
    {
        result += 1f;
    }
}
return result;
```

#### Six Verified Bugs & Physics Gaps in `CalculateIRScalingFactor`:
1. **Unit `IRSignature` (`_sensorData._irSignatureValue`) Ignored for Detection Range**:
   - `IRSeeker.isInRange` (`IRSeeker.cs:29`) and `ObjectBase.GetWeaponSeekerLimit` (`live_ObjectBase.cs:8570`) compute `_seekerPassiveRange * CalculateIRScalingFactor(...)`. They **never read `_irSignatureValue`**.
   - `_irSignatureValue` is only multiplied inside `CalculateTargetIRValue` (`live_SensorUtils.cs:177`) to compare brightness between contacts already inside the FOV (`IRSeeker.searchForTarget`).
2. **Zero IR-Stealth Differentiation**:
   - Engine term scales linearly with `engineCount * thrust`. Comparing live `.ini` parameters:
     - **F-35C** (`usn_f-35c.ini`: 1 engine, `125,000 N` dry / `191,000 N` wet) vs. **F-15C** (`usaf_f-15c.ini`: 2 engines, `64,900 N` dry / `105,700 N` wet):
       - Dry Cruise (Mach 0.9 / `~4.38` Unity units at 30k ft): F-35C evaluates to `4.22` vs. F-15C `4.38` (nearly identical!).
       - Full Afterburner (`telegraph=4`, Mach 1.6): F-35C evaluates to `10.74` vs. F-15C `11.89` (still nearly identical!).
   - Serpentine S-duct intakes, cooled 2D/chevron nozzles, top-mounted dorsal exhausts (`B-2 Spirit`), and LO coatings confer **zero** reduction in `CalculateIRScalingFactor`.
3. **Inverted Nose-vs-Beam Aspect Curve**:
   - At `0°` (dead nose-on): `0.04 + 0.28 * 1^1.5 + 0 = 0.32`.
   - At `90°` (pure broadside/beam): `0.04 + 0 + (90/180)^3 = 0.165`.
   - Vanilla makes a fighter **~1.94× thermally brighter nose-on than beam-on** at subsonic speeds—the opposite of real-world IR physics where shielded compressor faces are cool from the nose while rear-swept exhaust plumes and nozzle exteriors radiate strongly into the beam/rear-quarter.
4. **`_telegraph` vs. Real Thrust & Turboprop Edge Case**:
   - Vanilla switches on `aircraft._telegraph` (`0..4`) rather than live thrust (`mainThrustPercent` in `live_Aircraft.cs:30, 1396`), meaning an aircraft decelerating out of afterburner or throttling down during landing/VTOL lags or misreads, and turboprops (`PerEngineMaxPower` instead of `PerEngineMaxThrust`, e.g., `usn_p-3c.ini`) have no jet thrust entries.
5. **High-Altitude Negative Kinetic Term (`> 120,000 ft`)**:
   - At `alt > 120,000 ft` (`obj.transform.position.y * 220.47266f > 120000f`), `(120000 - alt_ft) / 120000` turns **negative** (affecting high-apogee ballistic/hypersonic missiles). *(Note: `ExtendedGuidance.Infrared.SignalScaling` explicitly works around this bug for >120,000 ft at `EG_Infrared.cs:13-16`!)*
6. **Non-Aircraft Units Frozen at Flat Baselines**:
   - **Missiles** get flat `kinetic + 1.0`, completely ignoring active boost/sustainer burn (`Missile.IsMotorBurning` in `live_Missile.cs:1556-1566`).
   - **Helicopters** get flat `kinetic + 1.0`, ignoring turbine exhaust aspect and IR suppressors (e.g., HIRSS on `MH-60R`/`SH-60B`/`AH-1W`).
   - **Surface Vessels** get flat `1.0`, ignoring speed/engine load, propulsion type (`SensorData._mainPlant` / `_auxPlant`: hot gas-turbine/steam funnels vs. nuclear vs. IR-suppressed stealth hulls), and **active shipboard fires** (`Compartments._currentFires` in `Compartments.cs:256`).

---

### 2.3 `IRSignatureValues` Numeric Parsing Bug (`IRSignatureValues.cs`, `live_SensorData.cs`)

In `live_SensorData.cs:217-234`:
- `[SensorData] RCS` tries `float.TryParse(_size, out _maxRCS)` first, and only falls back to `Globals.RcsValues.getRCSValue(...)` for keyword strings.
- **`[SensorData] IRSignature` skips `float.TryParse` entirely:**
  ```csharp
  _irSignatureValue = Globals.IrValues.getIRSignatureValue(ini.readValue("SensorData", "IRSignature", "Medium").ToLower());
  ```
- Inside `IRSignatureValues.getIRSignatureValue` (`IRSignatureValues.cs:40-84`), it only matches the 11 strings `"none"`, `"verytiny"`, `"tiny"`, `"verysmall"`, `"small"`, `"semismall"`, `"meager"`, `"medium"`, `"semilarge"`, `"large"`, `"verylarge"`. Everything else hits `default:` (`IRSignatureValues.cs:78-81`), logs a warning, and assigns **`_medium` (`100.0f`)**!
- **Real Workshop Impact Verified on Disk:**
  - `b-2_lrasm.ini` (`IRSignature=0.00001`), `b-2_gbu_31.ini` (`IRSignature=0.00000000000001`), `b-2_jsow.ini` (`IRSignature=0.00000000000001`) all fail string lookup and silently receive **`100.0`** (equal to a B-52 or frigate)!
- Also note `IRSignatureValues.cs:31`: code default for `Small` is `0.1f`, though `sensors.ini` overrides `Small=1.0` at runtime.

---

### 2.4 IR Missile Seekers & Countermeasures (`IRSeeker.cs`, `SeekerBase.cs`, `live_ObjectBase.cs`, `ChaffCloud.cs`)

1. **Launch-Position Aspect Bug (`IRSeeker.cs:24-29`)**:
   - In `IRSeeker.isInRange(ObjectBase targetObject)`, if `_mountObject` is null (as happens after missile launch), it sets `ownPosition = _ammoObject._launchPosition.ToUnity()` and passes `ownPosition` to `CalculateIRScalingFactor(targetObject, ownPosition)`.
   - Thus, target aspect during terminal homing is evaluated relative to where the shooter launched the missile rather than the missile's live position!
2. **Pre-Launch Seeker Limit (`live_ObjectBase.cs:8568-8571`)**:
   - `GetWeaponSeekerLimit` computes `MathF.Min(ammo._ap._seekerPassiveRange * SensorUtils.CalculateIRScalingFactor(targetObject, base.transform.position), num);` (when `ammo._ap._targetRequired` or `Bomb`).
3. **Rear-Aspect-Only Gate (`Utils.cs:1841-1852`, `live_WeaponSystemHardpoint.cs:741`)**:
   - Early IR missiles (`AIM-9B/D/E/G/H/J/P`, `PL-2/5B`, `R-550`, `AA-2`) set `IsRearAspectOnly=True`, enforced via `Utils.isInRearAspect` (`Vector3.Angle(-targetForward, refPos - targetPos) < _targetRearCone / 2f`), and notice line `1843`: `if (!(targetObject is Aircraft)) return true;` (only gates `Aircraft`, not missiles/helicopters).
4. **Flares & Countermeasures (`SeekerBase.cs:420-545`, `ChaffCloud.cs`, `all_air_chaff_standard.ini`)**:
   - Aircraft flares use `Type=Chaff` (`ObjectType.Chaff`) in `all_air_chaff_standard.ini` (`SpoofChance=0.4`, `DefensiveEffectTime=10`, `IRSignature=Large`).
   - `IRSeeker.searchForTarget` (`IRSeeker.cs:73-84`) checks `CheckCountermeasureLock(item)`—which runs a flat dice roll against `_decoySpoofChance - _antiChaffBonus` with difficulty modifiers (`SeekerBase.cs:477-504`), **ignoring whether the aircraft is in full afterburner vs. dry/idle thrust**—and if spoofed, breaks out immediately (`if (_lockedOnCountermeasure != null) break;`).
5. **`CalculateTargetIRValue` Range Formula Quirk (`live_SensorUtils.cs:177-179`)**:
   - Computes `num2 = (targetPos - ownPos).magnitude * 0.036285132f` (nautical miles) and divides `num` by `Mathf.Pow(num2 / 1000f * 0.5399568f, 2f)`. This means at close ranges `< ~1,852 nmi` denominator scaling behaves as an inverse-square ratio purely used to compare relative brightness among FOV candidates in `IRSeeker.searchForTarget`.

---

### 2.5 Verified Vanilla & Workshop `.ini` Inventory Samples

| Category / File | `VisualIdentificationRange` | `IRSignature` | Sensor / Propulsion Notes |
|---|---|---|---|
| **Vanilla `TP-23M`** (`sensors.ini:5179`) | — | — | `Kind=Visual`, `UseIRValues=True`, `VIDRangeMultiplier=0`, `MaxRangeMultiplier=3.0`, `LookDownMultiplier=0.15` |
| **Vanilla `1st/2nd/3rd_Gen_FLIR`** (`sensors.ini:569-594`) | — | — | `VIDRangeMultiplier=1.5 / 2.0 / 3.0`, `MaxRangeMultiplier=1.5 / 2.0 / 3.0`, `LookDownMultiplier=1.0` |
| **Workshop `oeps-27 / -30 / -35`** (`3434072450`) | — | — | `MaxRangeMultiplier=1.5 / 2.0 / 2.5`, `LookDownMultiplier=0.3 / 0.5 / 0.7`, `NightVisionLevel=0.9` |
| **Workshop `EORD-31 EOTS`** (`3591563716`, J-20A) | — | — | `Kind=Visual`, `Infrared=True`, `VIDRangeMultiplier=2.0`, `MaxRangeMultiplier=3.5`, `LookDownMultiplier=0.95` |
| **Workshop `101KS-V`** (`3503594612`, Su-57) | — | — | `Kind=Visual`, `Infrared=True`, `VIDRangeMultiplier=2.0`, `MaxRangeMultiplier=3.0`, `LookDownMultiplier=0.95` |
| **Workshop `AN/AAQ-40 EOTS` / `AAQ-37 EODAS`** (`3607989779`, F-35C) | — | — | Attached on `usn_f-35c.ini` (`SystemName=AN/AAQ-40 EOTS`, `AN/AAQ-37 EODAS`) |
| **Vanilla `usn_f-14a.ini`** | `6.0 nmi` | `SemiSmall` (`10`) | 2 engines, `54,960 N` dry / `93,000 N` wet, Mach `0.91` cruise / `2.34` AB |
| **Vanilla `usaf_f-15c.ini`** | `6.0 nmi` | `SemiSmall` (`10`) | 2 engines, `64,900 N` dry / `105,700 N` wet, Mach `0.95` cruise / `2.5` AB |
| **Vanilla `usaf_b-52g.ini`** | `9.0 nmi` | `Medium` (`100`) | 8 engines, `61,200 N` dry, no AB |
| **Vanilla `usn_p-3c.ini`** | `7.0 nmi` | `Medium` (`100`) | 4 turboprops (`PerEngineMaxPower=3611000` Watts, no `PerEngineMaxThrust`) |
| **Workshop `usn_f-35c.ini`** (`3607989779`) | `5.0 nmi` | `SemiSmall` (`10`) | 1 engine, `125,000 N` dry / `191,000 N` wet |
| **Workshop `usaf_f-22.ini`** (`3418252667`) | `5.7 nmi` | `SemiSmall` (`10`) | 2 engines, `104,000 N` dry / `156,000 N` wet |
| **Workshop `plaaf_j-20a.ini`** (`3591563716`) | `5.0 nmi` | `SemiSmall` (`10`) | 2 engines, `142,000 N` dry / `145,000 N` wet |
| **Workshop `wp_su-57.ini`** (`3503594612`) | `6.0 nmi` | `SemiSmall` (`10`) | 2 engines, `104,000 N` dry / `156,000 N` wet |
| **Workshop `usaf_b-2_spirit.ini`** (`3480965706`) | `6.0 nmi` | `VerySmall` (`0.1`) | Subsonic flying wing with buried dorsal exhausts |
| **Workshop `b-2_lrasm.ini`** (`3480965706` / `3607989779`) | `3.0 nmi` | `0.00001` *(bug -> `100`!)* | Stealth cruise missile; hits `IRSignatureValues` string fallback bug |

---

## 3. Cross-Mod Ecosystem & "IR Missile Synergy" Architecture

### 3.1 *ExtendedGuidance* (`3784474738`) Verified IR Behavior
Decompiled from `ExtendedGuidance.dll` (`EG_IREnvironment.cs`, `EG_IRScene.cs`, `EG_IRFlight.cs`, `EG_Infrared.cs`, `EG_Runtime.cs`):
- **What *ExtendedGuidance* Already Replaces (Do NOT Duplicate/Fight):**
  - **Atmospheric IR Transmission** (`IREnvironment.MeanDensity` / `Transmission` / `Calibration`, `EG_IREnvironment.cs:9-69`): Two-layer exponential water-vapor/density model (`2000 m` and `8000 m` scale heights).
  - **Sea & Land Thermal Background Clutter** (`IREnvironment.Background`, `EG_IREnvironment.cs:71-114`): 25-step ray trace behind target checking sea vs. terrain elevation and sensor angular resolution.
  - **Flare Burn-Decay Curve & IIR Rejection** (`Infrared.FlareEnvelope` & `Infrared.Step`, `EG_Infrared.cs:61-68, 170-196`): Models flare ignition/decay over `_defensiveEffectTime` and rejects flares using `IRBrightnessRejection` and `IRShapeRejection` (comparing `IRSize` / `_obp._length`).
  - **High-Altitude Fix** (`Infrared.SignalScaling`, `EG_Infrared.cs:7-18`): Adds back kinetic heating above `120,000 ft`.
- **Where *ExtendedGuidance* Depends on Vanilla (`EG_Runtime.cs:7584, 9391-9400, 9465-9467`):**
  - Both pre-launch range (`EG_Runtime.cs:7584`) and in-flight seeker sweeps (`EG_Runtime.cs:9465-9467`) compute:
    ```csharp
    target._sensorData._irSignatureValue * IRScaling(target, observerPos)
    ```
    where `IRScaling` calls **`SensorUtils.CalculateIRScalingFactor(target, observer)`** directly!
  - *ExtendedGuidance* does **not** touch `SensorSystemVisual` (unit IRST/FLIR sensors).

### 3.2 Unified Target Thermal Engine ("IR Missile Synergy")
Instead of building conflicting seeker logic, `SP_DynamicIR` builds **one unified Target Thermal Engine**:
1. **Fixes `SensorData._irSignatureValue` parsing** at load time (`float.TryParse` support + clean platform baseline normalization so `LRASM` `0.00001` does not become `100.0`).
2. **Replaces/enhances `SensorUtils.CalculateIRScalingFactor`** with real-world thermal physics (dry/afterburner plume + nozzle shielding + 3D aspect + Mach² skin heating + missile `IsMotorBurning` + ship propulsion/fires + helicopter HIRSS + >120k ft fix).
3. **Overhauls `SensorSystemVisual` when `_systemType == SystemType.SensorInfrared`** (and lifts the `15 nmi` `_absoluteMaxRangeSq` cap for IR sensors) so IRST/FLIR range uses the **same Target Thermal Engine** combined with sensor band capability (`MWIR` vs `Dual-Band/LWIR`), weather/cloud attenuation, and look-down/background clutter.
4. **Result:** IRST/FLIR sensors, vanilla IR missiles (with the launch-position aspect bug fixed), and *ExtendedGuidance* IR/IIR missiles all agree automatically on every unit's real-time heat signature.

### 3.3 Coexistence with `SP_DynamicRCS`, *Pacific 2027*, and *CecMod*
- **Separate Mod (`DynamicIrMod.dll`)**: Zero edits to `SP_DynamicRCS`, zero RCS field mutations, and strict `SystemType.SensorInfrared` / IR-seeker scoping so visual ID and radar detection are 100% untouched.
- **Dedicated F10 Overlay Slot**: Reserve `DM.MenuWindow` Row 8 Col 0 (`x=15, y=295, w=92, h=20`) and Window ID `8943` (avoiding `CecMod` Row 7 Col 4 and `SP_DynamicRCS` Row 7 Col 5 / Window ID `8942`).

### 2.6 Verified `AIM-9M` Launch-Gate Chain, `CecMod 0.9.4` FCR-Clamp Bug & Workshop `3505388387`
- **Root Cause of Head-On `TargetTooFar` / Shrinking `AIM-9M` Range Ring (`CecMod 0.9.4` `EgBridge.FcrRange_Postfix`)**:
  - Live `[IRGate-PreHP]` / `[IRGate-HP]` telemetry in `DynamicIR-TC01` (`F-15C` EMCON vs `Su-35S`, `Kin=14.57 nm`, `WpnSeeker=5.00 nm`, `Uncaged=8696/0`) proved `UncagedIrSeekerPatch` bypassed `ApplyLocalAirVisibilityLimit` cleanly, while **`LimSens=None(...)` (`SensorData.Distance` from `EvaluateLimitingSensor` / `GetMaxRangeForFCR`) was locked at `Dist - 0.0363 nm` (`Dist - 1.0` Unity unit)** from `9.45 nm` down to `3.21 nm`, keeping `SensorRange < Dist` and forcing `WeaponSystemHardpoint` into `EngageState.TargetTooFar`.
  - Decompiling `CecMod.dll` (`0.9.4`) confirmed `CecMod.EgBridge.FcrRange_Postfix` hooks `ExtendedGuidance.Runtime.FcrRange` (which correctly returns `-1f` for standalone `IRHoming` missiles) without checking `RemoteEngagementPatch.SupportsCooperativeGuidance(ammo._ap)`. When `!HasLocalRadarSight`, `CecMod` clamped `organicFcr = Mathf.Min(organicFcr, distToTarget - 1f)` (`distToTarget > 21f` ≈ `0.76 nm`).
  - **Dual Fix**: Added `IrFcrUnlimitedSafeguardPatch` (`[HarmonyPatch(typeof(ObjectBase), "GetMaxRangeForFCR")]`, `Priority.Last` Postfix) in `UncagedIrSeekerPatch.cs` to restore `Range = -1f` / `Issue = null` for standalone all-aspect `IRHoming` aircraft missiles (`!AllowsLauncherGuidance`), alongside fixing the missing guard directly in `CEC_mod` (`0.9.5`).
- **Root Cause & Fix of `Waiting for mount` in Overcast / Broken Clouds (`v1.1.1`)**:
  - Decompiling `SeapowerUI.ViewModels.EngagementBoardViewModel.FillDecide` confirmed `"Waiting for mount"` is displayed for an aircraft `EngageTask` whenever `mount == null`. In `ObjectBase.HandleEngageTasks` (`live_ObjectBase.cs:3905`), `Aircraft.EngageTaskBeyondShotRange` (`live_Aircraft.cs:637`) blocks hardpoint assignment whenever `distance > GetMaxRangeForAmmo * 1.05`.
  - Calling vanilla `SensorUtils.ModifyVisualIdentificationRangeByEnvironmentalConditions(..., ignoreClouds: false)` inside `ThermalScalingPatch.ComputeCalibratedAirSeekerRangeUnity` triggered Sea Power's `0.001x` overcast cliff (`live_SensorUtils.cs:427`), collapsing `AIM-9L` `WeaponSensorLimit` to ~`0.005 nmi` (~10 m) and leaving fighters stuck in `MoveToEngage` / `"Waiting for mount"` even at point-blank range.
  - Replaced that call for missile seekers with `TargetThermalEngine.SampleIrSeekerWeather` + `ThermalPhysicsMath.ApplyIrSeekerWeatherNM` (smooth cloud/precipitation attenuation down to `0.22x` with a `0.80 nmi` dry / `1.15 nmi` hot-plume burn-through floor, capped at clear range for stealth targets).
- **Workshop `usn_aim-9m.ini` Override Note (`3505388387`, `F-16D Barak`)**: Installed Workshop mod `3505388387` defines an alternate `ammunition\usn_aim-9m.ini` with `TypicalFiringAlt=40000`, `TypicalLaunchVelocity=850`, `TypicalTargetSpeed=850`, `AccelerationTime=5.0`, `Acceleration=12.8`, `MaxVelocity=1300` (raising auto-fitted drag from `4.96` to `11.24` and halving `30,000 ft` flyout to `6.1 nmi` if loaded last), though in the active `DynamicIR-TC01` load order live telemetry (`Kin=14.57 nm`, `Precise=15.48 nm`) confirmed vanilla AIM-9M kinematics were active.
- **Missile Launch Gate Pipeline**: `ObjectBase.HandleEngageTasks` (`live_ObjectBase.cs:3905`) holds an air missile task in `MoveToEngage` while `Aircraft.EngageTaskBeyondShotRange` (`dist > GetMaxRangeForAmmo * 1.05f`) is `true`; once inside, `WeaponSystemHardpoint.CheckMaxRange` (`live_WeaponSystemHardpoint.cs:1162-1222`) and `CheckFiringConstraints` (`870-980`) check `KinematicRange`, `SensorRange`, `TerrainRange`, `HandlePreLaunchAlignment`, `targetIsInFiringArc`, `MissileCanTurnToReachAirTarget`, and `SeekerCanSeeAirTarget`. Live `[IRGate-HP]` (launch-logged) + `DynamicIrOverlay` launch-gate inspector capture every gate without 1 Hz log spam.

### 2.7 Full IR Missile Audit (`217` Unique Definitions) & Seeker Calibration (`v0.2.2`)
- **Audit Scope (`scratch/all_ir_missiles.csv`)**: Scanned all Vanilla and Workshop `ammunition/*.ini` files (`291` files / `217` unique IR missile/bomb definitions with `GuidanceType=1` or `SecondaryGuidanceType=1`), confirming six distinct categories:
  1. Early Rear-Aspect IR AAMs (`IsRearAspectOnly=True`, `MCC=0`: `AIM-9B/D/E/G/H/J/P-3`, `R-3S/R-13M`, `PL-2/5B`, `Magic 1`, `Firestreak`, `Shafrir-2`, `RB24/J`, `R530E`).
  2. All-Aspect Cooled-MWIR LOBL AAMs (`IsRearAspectOnly=False`, `MCC=0`: `AIM-9L/M/P-4/5/S`, `R-60/73`, `R-27T/ET`, `PL-5C/8`, `Python-3`, `AAM-3`, `Magic 2`).
  3. Modern Dual-Band IIR AAMs — LOBL (`AIM-9X`, `IRIS-T`, `AIM-132`, `Python-4/5`, `PL-10`) vs LOAL+Datalink (`MCC=1/3`: `AIM-9X Block II+`, `MICA-IR/NG`, `IRIS-T SLM/SLX`, `9M100`).
  4. Short-Range IR SAMs & MANPADS (`MCC=0`: `Stinger`, `Mistral`, `Igla`, `Strela`, `SA-13`, `Chaparral`, `RIM-116`, `HQ-10`).
  5. Ballistic / Long-Range LOAL SAMs (`MCC=1/3`, `TgtReq=False`: `SM-3`, `HQ-19`, `L-SAM`).
  6. Surface/Land AShMs, Cruise Missiles, ASROCs & GPS Bombs (`Penguin`, `NSM`, `JSM`, `LRASM`, `JASSM`, `AGM-65`, `YJ-83`, `GBU-31/32/39/53`, `RUM-139`).
- **Root Cause Fixed**: Vanilla `GetWeaponSeekerLimit` scaled linearly (`5.0 * 15x = 75 nm` on AB), whereas *ExtendedGuidance* used `IRReferenceSignature = 1.0` against `_irSignatureValue = 10`, saturating every fighter (`F-35C` dry nose to Mach 2 AB `Su-27P`) into EG's hard `Math.Min(..., 5.0 nm)` ceiling, while untargeted `AIM-9M` displayed raw ballistic flyout (`12.3 nm`).
- **Calibrated Lock-On Benchmarks (`tools/ThermalCalibrationTest/`, `30,000 ft` clear sky unless noted)**:
  - **`AIM-9M` (`5.0/10`)**: vs `F-15C` dry Nose `2.46 nm` / Beam `3.59 nm` / Tail `5.30 nm`, AB Nose `5.91 nm` / AB Tail `9.25 nm`; vs `F-35C` dry Nose `1.44 nm` / Tail `3.41 nm`, AB Tail `8.04 nm`; vs `B-2` level Tail `1.17 nm`.
  - **`AIM-9X` (`8.0/12.5`)**: vs `F-35C` dry Nose `2.83 nm`, AB Tail `12.50 nm`; retains `>85%` in 30° look-down (`104%` relative to sea level due to thinner high-alt air vs `AIM-9M` `88%` and `AIM-9B` `67%`).
  - **`AIM-9B` (`2.0/5.5`)**: `2.00 nm` 20k dry tail / `3.30 nm` 30k AB tail; **`R-73` (`6.0/16.2`)**: `2.95–11.10 nm`; **`R-27ET` (`8.0/55.0`)**: `3.93–14.80 nm`; **`FIM-92` (`2.16/3.78`)**: `0.89 nm` (`Ka-27`) vs `0.56 nm` (`MH-60R` HIRSS); **`RIM-116` (`5.0/4.9`)**: `4.66 nm` burning supersonic AShM vs `0.52 nm` stealth `LRASM` (plus full `5.0 nm` via passive RF mode against active-radar seekers).
- **Guardrails Preserved**: Strictly scoped to `targetObject.isAirTarget()`, `Ammunition.Type.Missile`, `GuidanceType.IRHoming`, `_targetRequired == true`, `!AllowsLauncherGuidance`, `_maxLaunchRangeInMiles <= 80f`, leaving all LOAL SAMs/AAMs, AShMs, cruise missiles, ASROCs, bombs, and *ExtendedGuidance* flare `Echo.IRIntensity` ratios untouched.
- **Full Vanilla + Workshop Catalog Audit (`v0.2.3`)**: Audited all `918` installed vessels, `529` aircraft, `189` helicopters, and `182` IR/EO sensors; removed historical false-positive ship tokens (`"bergamini"`, `"daring"`), promoted `F-117` to `Stealth5thGen`, and expanded coverage for regional/hyphenless stealth aircraft (`KF-21`, `J-50`, `J-36`, `J-10C`, `J-16`, `F-15E SE`), stealth ships (`FDI`, `Orizzonte`, `PPA`, `Skjold`, `F127`, `K130`, `Iver Huitfeldt`, `Hobart`, `Asahi`/`Akizuki`/`Maya`/`ASEV`, `KDX-III`/`KDDX`, `Type 054/052D/056`, `21631`/`21956`), HIRSS helos (`EC665/EC725`, `UH-1Y`, `KUH-1`, `SH-16`, hyphenless `SH60`/`SH90`/`MRH90`), and Workshop `Kind=Visual` EO/IR pods (`OFS`, `Skyward-G`, `OLS-M`, `OEPS29`, `Sniper`, `ATFLIR`, `LANTIRN`, `Damocles`, `Talios`, `Litening`, `SOLT-25_IR`).
- **Helicopter FLIR/IRST Generation Audit (`v1.1.0`)**: Audited Vanilla and Workshop helicopter `[SensorSystems]` entries; added `Kind=Visual` helicopter thermal sights (`strix`, `sea_owl`, `osiris`, with `"Laser"` variants excluded), assigned 3rd/4th-gen **`ModernDualBand`** (`55% MWIR / 45% LWIR, 1.00`) to `4th_Gen_FLIR`, `eu_merlin_flir`, and `M-TADS`/`MTADS` (Apache Arrowhead), assigned 2nd-gen **`MidGenBalanced`** (`68% MWIR / 32% LWIR, 0.76`) to legacy `TADS`/`PNVS`, `STRIX`, `OSIRIS`, `SEA_OWL`, `eu_lynx_flir`, `FLIR-2000`, and `AdvancedOptics_FLIR`, and removed the non-thermal `KPS-53` daylight optical sight.
- **Phase 4 Environmental IR (`v0.3.0`)**: Added `DynamicSky`-driven day/night background contrast (`+8–11%` night advantage), band-accurate look-down sea clutter + daytime sun glint (canceling vanilla's static `_lookDownMultiplier` cleanly to prevent double-penalties), and solar glare / sun-blinding cones (`6–20°` based on `BackgroundRejection`, disabled when broken/overcast clouds cover the sun): IRST/FLIR sensors retain full blinding glare (`0.31–0.56x`), while IR missile seekers apply softened range glare (`0.74–0.84x` in `v1.1.0`) so pilots can launch into the sun and let Chase-the-Sun spoof early/mid-gen seekers in flight (`EnableEnvironmentalEffects`, `LD`/`SUN` overlay tags).

---

## 4. Real-World IR Physics Doctrine & Suggested Range Benchmarks

### 4.1 Two Distinct Physical Bands & Heat Sources
1. **MWIR (`3–5 µm` — Hot Exhaust Plumes, Tailpipes & Rocket Motors)**:
   - Driven by jet exhaust gas temperature, exposed hot turbine/tailpipe metal, afterburner flames (`5x–10x+` jump in intensity), and actively burning missile rocket motors (`Missile.IsMotorBurning`).
   - Strongly directional into the **rear hemisphere** (`120°–180°` aspect), and strongly reducible in dry thrust via S-duct intakes, cooled 2D/chevron nozzles (`F-22`, `F-35`, `J-20`), or dorsal shielding (`B-2`).
   - Dominates **1970s–80s 1st-gen IRSTs** (`TP-23M`, `TP-26`, `OLS-27`, `1st_Gen_FLIR`).
2. **LWIR (`8–12 µm` — Aerodynamic Skin Heating & Hull Radiation)**:
   - Aerodynamic stagnation heating rises rapidly with Mach squared ($T_{\text{aw}} \propto T_{\infty}(1 + 0.2 r M^2)$): negligible below Mach `0.85`, moderate at Mach `1.0–1.2`, and a bright **all-aspect beacon above Mach `1.5–2.0`** that stealth nozzle shaping cannot hide.
   - Also captures cooler subsonic airframes, surface ship hulls/superstructures, and coasting missiles.
   - Dominates **modern dual-band / LWIR IRST & EOTS** (`AN/AAQ-40 EOTS`, `EORD-31`, `OLS-35`, `101KS-V`, `3rd_Gen_FLIR`).

### 4.2 Suggested Detection Range Benchmarks (Modern Dual-Band IRST / EOTS)
*Reference conditions: clear sky, high altitude, co-altitude / look-up against cold sky background; detection range scales roughly with $\sqrt{\text{Intensity}}$ modified by atmospheric attenuation, clouds/rain/fog, and look-down clutter.*

| Target Class | Nose-On (Dry Mach 0.85) | Beam / Side (Dry Mach 0.85) | Tail-On (Dry Cruise) | Supersonic Dry (Mach 1.5+) | Full Afterburner (Tail / Beam) |
|---|---|---|---|---|---|
| **4th-Gen Fighter** *(F-15C, F-14, Su-27)* | **18 – 24 nmi** | **22 – 28 nmi** | **35 – 45 nmi** | **32 – 42 nmi** *(all-aspect)* | **50 – 70 nmi** *(35–45 nmi nose)* |
| **4.5-Gen / Reduced-IR** *(Rafale, Typhoon, Super Hornet, Su-57\*)* | **14 – 19 nmi** | **18 – 23 nmi** | **28 – 36 nmi** | **30 – 38 nmi** *(all-aspect)* | **45 – 62 nmi** |
| **5th-Gen IR-Stealth** *(F-35, F-22, J-20)* | **9 – 14 nmi** | **13 – 18 nmi** | **20 – 28 nmi** | **26 – 35 nmi** *(skin heat!)* | **42 – 58 nmi** *(breaks IR stealth)* |
| **Stealth Flying Wing** *(B-2 Spirit, dorsal exhaust)* | **5 – 8 nmi** *(level/below)* | **6 – 9 nmi** *(level/below)* | **7 – 10 nmi** *(14–18 nmi from above)* | *Subsonic only* | *No afterburner* |
| **Missiles** *(vs. EOTS / EODAS / Ship IRST)* | **Boosting rocket motor:** **25 – 45 nmi** *(all-aspect)* | **Mach 2.5–4+ coast/ramjet:** **15 – 25 nmi** | **Subsonic stealth cruise (LRASM/JASSM) coasting:** **3 – 6 nmi** | — | — |

*\*Su-57 note: Current production Su-57 airframes retain round AL-41F1 nozzles rather than flat 2D/serrated cooled nozzles, warranting a 4.5-gen/intermediate rear-aspect IR tier rather than full F-22/F-35 rear suppression.*

### 4.3 Older IRSTs, Ships, Fires & Helicopters
- **1970s–80s MWIR IRSTs (`TP-23M`, `OLS-27`, `1st_Gen_FLIR`)**: Derive band weighting + sensitivity naturally from INI `MaxRangeMultiplier` and `LookDownMultiplier`—strong on afterburners/tail-on (`15–35 nmi`), short-ranged against cool subsonic nose-on jets (`5–10 nmi`), and heavily degraded looking down over warm ocean/terrain.
- **Surface Vessels**: Differentiate uncooled gas-turbine/steam funnels (`Large` thermal) vs. nuclear/electric-drive carriers & cruisers vs. modern IR-suppressed stealth frigates/destroyers (eductor-diffuser/water-cooled exhausts); scale moderately with ship speed (`_telegraph` / velocity); and apply a major thermal bloom when compartments have active **moderate/severe fires** (`Compartments._currentFires`).
- **Helicopters**: Account for hot exposed turbine exhausts vs. **HIRSS / hover IR suppressors** on modern naval & attack helicopters.

---

## 5. Locked Design Decisions (Phase 1 Confirmed)

1. **IRST Tuning Preset — Strict Real-World Physics (Option A)**:
   - Calibrated to the benchmarks in Section 4.2 and verified via `tools/ThermalCalibrationTest/` (`F-15C` dry `19.4 / 25.5 / 35.5 nmi`, AB tail `68.8 nmi`; `F-35C` dry `12.4 / 16.7 / 23.1 nmi` vs Modern IRST, `5.9 / 14.7 nmi` vs `OLS-27`; `B-2` dorsal shielding `8.5 nmi` level vs `16.0 nmi` from `+28°` above).
2. **Rollout Scope (Phase 1 & Phase 2 Complete)**:
   - **Phase 1 (`v0.1.0`, implemented)**: Aircraft & Missiles — IRST/FLIR overhaul, `CalculateIRScalingFactor` synergy, `IRSeeker.isInRange` live-position fix, numeric `IRSignature` `.ini` parsing fix, dynamic flare resistance, thermal inertia (2.5s AB spool-up / 8–9s nozzle cool-down), uncaged all-aspect IR EMCON (`UncagedIrSeekerPatch`), and diagnostic overlay.
   - **Phase 2 (`v0.2.0`, implemented)**: Surface Vessels & Surfaced Submarines (powerplant classes `GasTurbine`/`Steam`/`Diesel`/`NuclearOrElectric`, hull aspect, speed/telegraph load, IR-suppressed stealth hulls, and `Compartments._currentFires` thermal bloom) plus Helicopters (`HelicopterStandard` vs `HelicopterHirss` IR suppressors). Submerged submarines remain on vanilla underwater logic.
3. **Vanilla Flare / Afterburner Coupling (Option A)**:
   - `DynamicFlarePatch` scales `SeekerBase.CheckCountermeasureLock` flare resistance upward (`+0.22`) for targets in afterburner and downward (`-0.16` for stealth airframes, `-0.14` for low/idle dry throttle), restoring `_ap._antiChaffBonus` in a Harmony `Finalizer`, and **automatically yields** whenever `ExtendedGuidance` is detected.
4. **F10 Diagnostic Overlay (`DynamicIrOverlay`, Option A)**:
   - Dedicated F10 `DM.MenuWindow` button at **Row 8 Col 0** (`x=15, y=295, w=92, h=20`, inside vanilla's 6-column `GUI.Box` and non-overlapping with `CecMod` Row 7 Col 4 / `SP_DynamicRCS` Row 7 Col 5) + `Ctrl+Shift+F11` hotkey, ImGUI Window ID **`8943`**.

The v1.2.0 DIRCM equipment milestone adds a readout to the F10 Dynamic IR inspector. It matches the selected aircraft or helicopter's exact game unit ID and shows the assigned suite or `No catalog entry`. In-game checks confirmed the P-8A, MH-60S, and SH-60B readouts. The [architecture notes](docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md#6-dircm-equipment-roster-and-inspector) include the full equipment roster.

### 5.1 True "Chase the Sun" Seeker Spoofing (Implemented in `v1.1.0`)
- **How Sea Power Renders & Aligns the Sun in 3D (`DynamicSky.cs`)**:
  - `DynamicSky.Instance` computes astronomical `_sunAltitude` and `_sunAzimuth` from mission date/time and lat/lon, sets `_sunLightTransform.eulerAngles = new Vector3(_sunAltitude, _sunAzimuth, 0f)`, places the visible 3D sun flare along `_sunLightTransform` (`updateFlarePosition(..., 900f)`), passes `sunDir = -_sunLightTransform.forward` to cloud shaders (`DynamicSky.cs:481`), and exposes `GetMainLightDir()` (`DynamicSky.cs:326`).
  - Checking `Vector3.Dot((targetPos - seekerPos).normalized, (-sky.GetMainLightDir()).normalized)` matches the exact 3D vector where the player visually sees the sun disc in the sky.
- **Cloud-Deck-Aware Solar Visibility (`TargetThermalEngine.ResolveCloudSunVisibility`)**:
  - Uses Sea Power's exact cloud layer heights (`SensorUtils.ModifyVisualIdentificationRangeByEnvironmentalConditions`: scattered top `43.09` Unity units, broken top `65.77` Unity units, overcast `CloudsManager.getCloudParameters()._cloudLayerBlendStartHeight..EndHeight`) so aircraft and missiles climbing **above** broken/overcast cloud decks cleanly regain full solar glare and Chase-the-Sun susceptibility, while units below overcast/broken decks are shielded.
- **4-Tier Seeker Solar Susceptibility (`ThermalProfileCatalog.BuildSeekerProfile` & `ThermalPhysicsMath.ComputeSunSpoofBuildRate`)**:
  1. `RearAspectEarlyMwir` (`AIM-9B/D/E/G/H/J/P-3`, `R-3S/R-13M`, `PL-2/5B`, `Magic 1`, etc.): `15°` capture cone, `0.30s` dwell, `0.00` resistance.
  2. Early Gen 3 (`AIM-9L`, `AIM-9P-4/5/S`, `R-60`, `PL-5C`, `Strela`, `SA-13`, `Chaparral`, `TC-1`): `6°` cone, `0.50s` dwell, `0.45` resistance.
  3. IRCCM Gen 3 (`AIM-9M`, `R-73`, `R-27T/ET`, `PL-8`, `Python-3`, `Magic 2`, `Stinger`, `Mistral`, `Igla`): `3°` tight solar-disc cone, `0.70s` dwell, `0.75` resistance (guarded against close-range `< 2 nm` AB targets unless dead-center).
  4. `ModernDualBandIir` (`AIM-9X`, `IRIS-T`, `AIM-132`, `Python-4/5`, `PL-10`, `MICA-IR`, `9M100`, `RIM-116`, `HQ-10`): `0°` cone, 100% immune.
- **Unified Vanilla + *ExtendedGuidance* Execution (`SunSeekerSpoofPatch` & `EgIrSeekerBridge`)**:
  - `SunSeekerSpoofPatch` hooks `Missile.CalculateInterceptAimPoint` (`Priority.High` Prefix, running ahead of both *ExtendedGuidance* `IRIntercept` and vanilla steering) to call `setCourseTowardsPosition(pos + dirToSun * 1000f)` once sun lock latches, plus `IRSeeker.searchForTarget` Postfix for vanilla seeker lock clearing and map-cone alignment (`SeekerLookDirection`).
  - `EgIrSeekerBridge` injects a synthetic Sun decoy `Echo` (`Id = -999999`, `Position = Receiver + dirToSun * 50000`, `MaxRange = 100000`, `IRIntensity = 1000000`, `IRSize = 460`, `Decoy = true`, `Visible = true`, `RearAspectAllowed = true`) via zero-GC `DynamicMethod` inside `CaptureIR_Postfix` when sun-spoofed, and suppresses EG's redundant `"tracking IR decoy [-999999]"` log in `Emit_Prefix` while `SunSeekerSpoofPatch` emits a crisp yellow `SUN LOCK:` event.

See [01_THERMAL_PHYSICS_AND_ARCHITECTURE.md](file:///G:/Project/DynamicIR/docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md) for full Phase 1 implementation details.

---

## 6. Post-Launch / Future Enhancements Bucket

### 6.1 EO/IR DIRCM (Directional Infrared Countermeasures)
*(Moved from `SP_DynamicEW` backlog to `SP_DynamicIR` so all IR seeker / countermeasure ownership remains strictly inside `DynamicIrMod.dll` with zero cross-mod conflict.)*

- **Target Platforms**: Modern helicopters, transports, tankers, and maritime patrol aircraft equipped with laser-based DIRCM turrets (e.g., `AN/AAQ-24 Nemesis`, `AN/ALQ-212 ATIRCM`, `President-S` / `Vitebsk`, `Miysis`) — classified in a zero-`.ini`-override runtime profile table.
- **Core Physics (Discovery)**:
  - **Closed-Loop Laser Jamming vs. IR Seekers**: Unlike expendable flares (decoy seduction), DIRCM detects an inbound IR missile launch via Missile Approach Warning (MAW) and aims a modulated IR laser straight into the missile seeker's optics to break lock / force a wide miss.
  - **Era & Seeker Differentiation**: Extremely effective against Gen 1–3 reticle/rosette-scan seekers (`SA-7`/`14`/`16`/`18`, `Stinger`, `AIM-9M`, `R-73`); significantly lower effectiveness against modern imaging dual-band IIR seekers (`AIM-9X`, `IRIS-T`, `PL-10`, `RIM-116` Block 2).
  - **Simultaneous Turret Channel Cap & Blind Arcs**: Each DIRCM turret tracks `1` (or `2` on dual-turret heavies) inbound missiles at a time — saturable by multi-missile salvos — and respects turret azimuth/elevation coverage arcs and heavy cloud/rain attenuation.
  - **Clean Companion Isolation**: Lives strictly in `SP_DynamicIR` (`IRSeeker` / `EgIrSeekerBridge`), leaving `SP_DynamicEW` 100% focused on RF / Radar / Radio EW.
