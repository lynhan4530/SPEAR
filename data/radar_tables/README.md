# SPEAR.Radar Data Catalogs

Generated deterministically by `python tools/scan_radar_catalog.py` from Vanilla *Sea Power* `systems/sensors.ini`, installed Steam Workshop `sensors.ini` files, `data/ew_tables/radar_eccm_profiles.csv`, and `data/cec_tables/05_Radars.csv`.

## Summary

- **Total radar profiles:** 1253 (278 Vanilla, 975 Workshop)
- **By `AntennaKind`:**
  - `Mechanical2D`: 506
  - `Mechanical3D`: 531
  - `Pesa`: 78
  - `Aesa`: 138
- **By `SignalClass`:**
  - `NonCoherentPulse`: 503
  - `Mti`: 395
  - `EarlyPulseDoppler`: 77
  - `ModernDigitalPd`: 278
- **Capability flags:** `IsSlavedIlluminator` = 3, `IsMaritimePeriscopeOptimized` = 28, `IsAwacs` = 38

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

## Regenerate

```powershell
python tools/scan_radar_catalog.py
```
