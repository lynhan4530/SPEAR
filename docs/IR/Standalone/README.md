# Sea Power Dynamic IR (`SP_DynamicIR`)

![Sea Power Dynamic IR](workshop/preview.jpg)

A zero-INI-override BepInEx plugin for *Sea Power: Naval Combat in the Missile Age* built **100% ready for Vanilla Cold War scenarios** (plus full modern stealth & Workshop mod support). It replaces flat `1.0x` infrared signatures and uncalibrated IR missile scaling with one unified, real-world **dual-band MWIR (`3–5 µm`) / LWIR (`8–12 µm`) Target Thermal Engine** across **Vanilla Sea Power** and **ExtendedGuidance**.

---

## Core Features (Vanilla Sea Power Out of the Box)

- **Dual-Band MWIR & LWIR IRST/FLIR Engine:** Models dry vs. afterburning exhausts (`F-14`, `F-15C`, `F-4`, `MiG-23`, `Su-27`, `Tu-22M`), ~2.5s AB spool-up & ~8–9s residual nozzle cool-down thermal inertia, Mach 1.5+ aerodynamic skin heating, turboprops (`P-3C`, `Tu-95`, `E-2C`), actively burning rocket motors, and lifts the vanilla `15 nmi` cap on `OLS-27`, `TP-23M/26`, `AN/AAS-33`, and `FLIR` sensors (`50–88 nmi`).
- **Calibrated Vanilla IR Missile Seekers & Flares:** Real $\sqrt{\text{Intensity}}$ scaling across Gen 1/2 Rear-Aspect MWIR (`AIM-9B/D/E/G/H/J`, `R-3S`, `Magic 1`) and Gen 3 All-Aspect Cooled MWIR (`AIM-9L/M`, `R-60`, `R-73`, `R-27T/ET`, `SA-N-5/10`, `SA-13`), live-position aspect checks, Uncaged All-Aspect IR EMCON launch, and dynamic flare resistance (afterburner resists flares; dry/idle helps flares spoof).
- **Vanilla Warships, Fires & Helicopters:** Differentiates `GasTurbine` (`Spruance`, `Slava`, `Krivak`), `Steam` (`Kirov`, `Sovremenny`, `Knox`), `Diesel`, and `Nuclear/Electric/AIP` (`Nimitz`, `Virginia`, `Long Beach`) hulls, telegraph/speed load, compartment fire thermal blooms turning damaged ships into IR beacons, and helicopters (`Ka-27`, `SH-2F`, `SH-3H`, `Mi-14` vs. `SH-60B` HIRSS).
- **Environmental Tactical IR & Chase the Sun:** Models night vs. day background contrast (`+8–11%` night bonus), look-down sea clutter & daytime sun-glint (`OLS-27` drops over sunlit ocean vs. night sea), weather/cloud attenuation, cloud-deck-aware 3D solar glare (`6–20°`), and true **Chase-the-Sun IR seeker spoofing** (Gen 1/2 `AIM-9B/P`/`R-3S` `15°` cone, Early Gen 3 `AIM-9L`/`R-60` `6°`, IRCCM Gen 3 `AIM-9M`/`R-73` `3°` tight disc, Gen 4/5 IIR `AIM-9X`/`IRIS-T` 100% immune).

---

## Modern Units & Workshop Mod Support

`SP_DynamicIR` automatically derives thermal physics from any custom `.ini` and includes verified coverage across **918 vessels, 529 aircraft, 189 helicopters, 217 IR missiles, and 182 IR/EO sensors**:

- **Stealth & 4.5 / 5th / 6th-Gen Jets:** Reduced-IR (`Rafale`, `Typhoon`, `F/A-18E/F`, `J-10C`, `J-16`, `Su-57`), 5th/6th-gen S-duct/cooled nozzles (`F-35`, `F-22`, `F-117`, `J-20`, `J-35`, `J-36`, `J-50`, `KF-21`), and dorsal-shielded flying wings (`B-2`, `B-21`, `RQ-170/180`).
- **Modern IIR Missiles & Stealth Warships:** Gen 4/5 Dual-Band IIR (`AIM-9X`, `IRIS-T`, `ASRAAM`, `Python-4/5`, `PL-10`, `MICA-IR`), dual-mode RF+IIR (`RIM-116`, `HQ-10` vs. radar AShMs vs. stealth `LRASM`), numeric `IRSignature` decimal parsing fix, stealth ships (`Zumwalt`, `Type 055/054/052D`, `FREMM`, `FDI`, `Visby`, `Type 45`, `F124–F127`, `Mogami`, `KDX-III`), HIRSS helos (`MH-60R`, `AH-64`, `NH90`, `Tiger`, `Z-20`), and Workshop EO/IR pods (`EOTS`, `EODAS`, `OLS-35/M`, `PIRATE`, `Skyward-G`, `Sniper`, `ATFLIR`, `Litening`, `Damocles`, `Talios`).
- **Ecosystem Synergy:** Zero-GC *ExtendedGuidance* `CaptureIR` seeker sync + synthetic Sun echo spoofing + auto-yielding flare hook + standalone IR FCR-clamp safeguard; full coexistence with `SP_DynamicRCS` and `CEC_mod`.

---

## Calibrated Reference Ranges (`30,000 ft` Clear Sky)

| Platform / Missile | Dry Nose | Dry Beam | Dry Tail | AB Nose | AB Tail |
|---|---:|---:|---:|---:|---:|
| **`F-15C` vs. Modern Dual-Band IRST** | `19.4 nm` | `25.5 nm` | `35.5 nm` | `43.9 nm` | `68.8 nm` |
| **`F-35C` vs. Modern Dual-Band IRST** | `12.4 nm` | `16.7 nm` | `23.1 nm` | — | `54.7 nm` |
| **`F-35C` vs. `OLS-27` (Early MWIR)** | `5.9 nm` | — | `14.7 nm` | `19.9 nm` | `34.5 nm` |
| **`AIM-9M` (`5.0/10`) vs. `F-15C`** | `2.39 nm` | `3.48 nm` | `5.15 nm` | `5.74 nm` | `9.25 nm` |
| **`AIM-9M` (`5.0/10`) vs. `F-35C`** | `1.40 nm` | — | `3.31 nm` | — | `7.82 nm` |
| **`AIM-9X` (`8.0/12.5`) vs. `F-35C` / `F-15C`** | `2.76 nm` (`F-35C`) | — | — | — | `12.50 nm` (`F-15C`) |

---

## Installation

1. Subscribe to and install **[Keel](https://steamcommunity.com/sharedfiles/filedetails/?id=3835527459)** *(required mod)*.
2. Enable **Sea Power Dynamic IR** **below Keel** in Sea Power's Mod Manager, click Apply, and **restart the game**.
3. *(In-Game Inspector)* Press **`Ctrl + Shift + F11`** (or click **`Dynamic IR`** in the F10 Developer Menu) to inspect live thermal breakdowns, telemetry (`HOT`, `FIRE`, `LD`, `SUN`), and toggles.

---

## Build & Calibration Tests

```powershell
# Offline physics calibration suite (net8.0)
dotnet run --project tools/ThermalCalibrationTest/ThermalCalibrationTest.csproj

# Release build + stage into Sea Power StreamingAssets\DynamicIrMod
powershell -ExecutionPolicy Bypass -File stage_workshop.ps1
```

See [CHANGELOG.md](CHANGELOG.md) and [docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md](docs/kb/01_THERMAL_PHYSICS_AND_ARCHITECTURE.md) for full release notes and physics documentation.
