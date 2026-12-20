# SPEAR.Radar Data Catalogs

Generated deterministically by `python tools/scan_radar_catalog.py` from Vanilla *Sea Power* `systems/sensors.ini`, installed Steam Workshop `sensors.ini` files, `data/ew_tables/radar_eccm_profiles.csv`, and `data/cec_tables/05_Radars.csv`.

## Summary

- **Total radar profiles:** 1254 (278 Vanilla, 976 Workshop)
- **By `AntennaKind`:**
  - `Mechanical2D`: 470
  - `Mechanical3D`: 513
  - `Pesa`: 106
  - `Aesa`: 165
- **By `SignalClass`:**
  - `NonCoherentPulse`: 477
  - `Mti`: 380
  - `EarlyPulseDoppler`: 87
  - `ModernDigitalPd`: 310
- **By `ArrayTopology`:**
  - `FourFaceFixed`: 83
  - `None`: 983
  - `RepositionableFace`: 4
  - `RotatingPhasedArray`: 108
  - `SideLookingDual`: 2
  - `SideLookingEndfire`: 3
  - `SingleFixedFace`: 55
  - `SixFaceFixed`: 2
  - `ThreeFaceFixed`: 14
- **Capability flags:** `IsSlavedIlluminator` = 3, `IsMaritimePeriscopeOptimized` = 29, `IsAwacs` = 39

## `01_Radar_Profiles.csv` Schema

| Column | Description |
| --- | --- |
| `SectionName` | Exact `[Section]` name in `sensors.ini`. |
| `AntennaKind` | Orthogonal antenna architecture: `Mechanical2D`, `Mechanical3D`, `Pesa`, `Aesa`. |
| `SignalClass` | Orthogonal signal-processing class: `NonCoherentPulse`, `Mti`, `EarlyPulseDoppler`, `ModernDigitalPd`. |
| `NormalizedBand` | Canonical band (`VHF-Band` .. `Ka-Band`). |
| `Role` | `Air`, `Surface`, or `AirAndSurface`. |
| `RadarType` | `Search`, `DirectedSearch`, or `Targeting`. |
| `Is3D` | True for 3D search, directed search, targeting, PESA, and AESA radars. |
| `IsAwacs` | True for airborne early warning & control radars. |
| `IsSlavedIlluminator` | True for pure slaved CW illuminators (`AN/SPG-62` family) that follow their primary tracker instead of independently breaking lock. |
| `IsMaritimePeriscopeOptimized` | True for specialized maritime/periscope-search radars (`APS-116`, `APS-137`, `Sea Spray`, `Searchwater`, etc.). |
| `IniLookDownMult` | Original vanilla/Workshop `LookDownMultiplier` retained for audit and fallback heuristics. |
| `MaxRangeKm` | Nominal `MaxRange` from `sensors.ini`. |
| `BeamWidthDeg` | Nominal azimuth `BeamWidth` from `sensors.ini`. |
| `SourceMod` | `Vanilla` or originating Workshop mod name. |
| `ArrayTopology` | Phased-array geometry (`None`, `SingleFixedFace`, `RepositionableFace`, `FourFaceFixed`, `SixFaceFixed`, `ThreeFaceFixed`, `SideLookingEndfire`, `SideLookingDual`, `RotatingPhasedArray`). |
| `FaceAzimuthOffsetDeg` | Azimuth offset of first fixed array face relative to platform forward (`0`, `30`, or `45` deg). |
| `FaceCantDeg` | Upward tilt angle of the array face normal (`0` or `15` deg). |
| `MaxElevationDeg` | Hard elevation zenith cutoff angle in degrees (`30` AWACS, `55` 2D, `70` 3D, `78` rotating PA, `80`/`83` fixed PA/BMD, `85` independent FCR). |

## Regenerate

```powershell
python tools/scan_radar_catalog.py
```
