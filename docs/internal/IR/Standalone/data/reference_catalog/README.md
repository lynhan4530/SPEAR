# Reference Entity Catalog (`data/reference_catalog/`)

The four CSV files in this directory were copied from `SP_DynamicRCS` (originally derived from `CEC_mod`) as an **entity discovery and cross-reference catalog** spanning Vanilla *Sea Power* and major installed Steam Workshop packs (*Pacific 2027*, *PLAN Pack*, *PLAAF Aircraft Pack*, *Euromod*, *ROCAF/ROCN*, *F-22*, *F-35*, *J-20A*, *SU-57*, etc.).

## File Inventory

| File | Rows (excl. header) | Key Columns Useful for `SP_DynamicIR` |
|---|---|---|
| [03_Ships.csv](file:///G:/Project/DynamicIR/data/reference_catalog/03_Ships.csv) | 401 vessels & SAM/radar sites | `EntityId`, `DisplayName`, `Category`, `Role`, `Nations`, `LinkedSensors`, `SourceModName`, `SourceWorkshopId`, `InVanillaBaseGame` |
| [04_Aircraft.csv](file:///G:/Project/DynamicIR/data/reference_catalog/04_Aircraft.csv) | 170 fixed-wing & rotary aircraft | `EntityId`, `DisplayName`, `Category`, `Role`, `Nations`, `LinkedSensors`, `LinkedWeapons`, `OtherWeaponsOrNotes`, `SourceModName`, `SourceWorkshopId`, `InVanillaBaseGame` |
| [05_Radars.csv](file:///G:/Project/DynamicIR/data/reference_catalog/05_Radars.csv) | 392 sensor systems | `EntityId`, `DisplayName`, `SecondaryName`, `Category`, `Role`, `SourceModName`, `SourceWorkshopId` |
| [06_Missiles.csv](file:///G:/Project/DynamicIR/data/reference_catalog/06_Missiles.csv) | 248 missiles/munitions | `EntityId`, `DisplayName`, `Category`, `Role`, `GuidanceFamily`, `LinkedWeapons`, `SourceModName`, `SourceWorkshopId` |

## Important Notes

1. **CEC-Specific Columns Are Legacy Metadata Only**: Columns such as `ArchitectureGroup`, `CecTier`, `NetworkScope`, `CecNetworks`, `DataLinkType`, and `CecRoleOrCapability` belong to `CecMod`'s datalink qualification engine and have **no direct effect on IR signatures**.
2. **Do Not Edit These Files Directly as Runtime Tables**: When `SP_DynamicIR` builds its own verified IR tables (e.g., aircraft IR stealth/nozzle profiles, IRST sensor band profiles, missile propulsion/seeker classifications, ship propulsion/IR-suppression baselines, or helicopter HIRSS flags), create dedicated CSVs under `data/ir_tables/` and keep `data/reference_catalog/` as read-only reference inventory.
3. **Workshop `SourceWorkshopId` Formatting**: Some CSV rows exported from Excel/pandas store large workshop IDs in scientific notation (e.g., `3.73727e+09`). Always resolve exact Workshop folder IDs under `<Steam>\steamapps\workshop\content\1286220\` using `EntityId` INI filenames rather than rounded float strings.
