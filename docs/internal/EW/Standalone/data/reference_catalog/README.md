# Reference Entity, CEC & RCS Catalog (`data/reference_catalog/`)

The CSV files in this directory are **read-only cross-reference catalogs** copied from `CecMod`, `SP_DynamicRCS`, and `SP_DynamicIR` spanning Vanilla *Sea Power* and major installed Steam Workshop packs (*Pacific 2027*, *PLAN Pack*, *PLAAF Aircraft Pack*, *Euromod*, *ROCAF/ROCN*, *F-22*, *F-35*, *J-20A*, *Su-57*, etc.).

For live-scanned EW/ECCM/ECM/missile INI audits, see [data/ew_audit/](file:///G:/Project/DynamicEW/data/ew_audit).

## 1. Base Entity Inventory

| File | Rows (excl. header) | Key Columns Useful for `SP_DynamicEW` |
|---|---|---|
| [03_Ships.csv](file:///G:/Project/DynamicEW/data/reference_catalog/03_Ships.csv) | 401 vessels & SAM/radar sites | `EntityId`, `DisplayName`, `Category`, `Role`, `Nations`, `LinkedSensors`, `SourceModName`, `SourceWorkshopId`, `InVanillaBaseGame` |
| [04_Aircraft.csv](file:///G:/Project/DynamicEW/data/reference_catalog/04_Aircraft.csv) | 170 fixed-wing & rotary aircraft | `EntityId`, `DisplayName`, `Category`, `Role`, `Nations`, `LinkedSensors`, `LinkedWeapons`, `OtherWeaponsOrNotes`, `SourceModName`, `SourceWorkshopId`, `InVanillaBaseGame` |
| [05_Radars.csv](file:///G:/Project/DynamicEW/data/reference_catalog/05_Radars.csv) | 392 sensor systems | `EntityId`, `DisplayName`, `SecondaryName`, `Category`, `Role`, `SourceModName`, `SourceWorkshopId` |
| [06_Missiles.csv](file:///G:/Project/DynamicEW/data/reference_catalog/06_Missiles.csv) | 248 missiles/munitions | `EntityId`, `DisplayName`, `Category`, `Role`, `GuidanceFamily`, `LinkedWeapons`, `SourceModName`, `SourceWorkshopId` |

## 2. CEC & Datalink Reference (`cec_reference/`)

Copied from `CecMod` (`data/cec_tables/`) so `SP_DynamicEW` can align datalink jamming vulnerability and networked strobe triangulation directly with `CecMod` tiers:

| File | Purpose |
|---|---|
| [00_Glossary.csv](file:///G:/Project/DynamicEW/data/reference_catalog/cec_reference/00_Glossary.csv) | CEC tier definitions, datalink standards, and terminology |
| [01_Core_CEC_matrix.csv](file:///G:/Project/DynamicEW/data/reference_catalog/cec_reference/01_Core_CEC_matrix.csv) | Verified platform/radar CEC tier assignments |
| [02_Datalink_Compatibility_Matrix.csv](file:///G:/Project/DynamicEW/data/reference_catalog/cec_reference/02_Datalink_Compatibility_Matrix.csv) | 10x10 datalink interoperability & AJ/LPI compatibility rules |

## 3. Dynamic RCS Reference (`rcs_reference/`)

Copied from `SP_DynamicRCS` (`data/rcs_tables/`) so `SP_DynamicEW` burn-through calibration matches live 3D/Beast-Mode/bay-door/plume RCS baselines:

| File | Purpose |
|---|---|
| [aircraft_clean_baselines.csv](file:///G:/Project/DynamicEW/data/reference_catalog/rcs_reference/aircraft_clean_baselines.csv) | Curated clean stealth & 4th/4.5-gen aircraft RCS baselines |
| [missile_rcs_profiles.csv](file:///G:/Project/DynamicEW/data/reference_catalog/rcs_reference/missile_rcs_profiles.csv) | Missile stealth/RCS & rocket plume profiles |
| [store_rcs_profiles.csv](file:///G:/Project/DynamicEW/data/reference_catalog/rcs_reference/store_rcs_profiles.csv) | External store/pylon/pod RCS penalties |
| [vessel_rcs_profiles.csv](file:///G:/Project/DynamicEW/data/reference_catalog/rcs_reference/vessel_rcs_profiles.csv) | Vessel RCS shaping & stealth hull tiers |

## 4. Live EW INI Audit (`../ew_audit/`)

- [all_ecm_systems.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_ecm_systems.csv) — Every vanilla + Workshop ECM system parsed from `sensors.ini`
- [all_radar_eccm.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_radar_eccm.csv) — Every vanilla + Workshop radar (`BeamWidth`, `JamResistance`, `Frequency`, etc.)
- [all_missile_ew.csv](file:///G:/Project/DynamicEW/data/ew_audit/all_missile_ew.csv) — Every vanilla + Workshop RF-guided missile, HOJ weapon, and chaff/decoy munition

## Important Notes

1. **Keep Reference Catalogs Read-Only**: When `SP_DynamicEW` builds its own verified runtime EW tables (e.g., radar ECCM classes, jammer power/channel/technique profiles, missile seeker ECCM generations, datalink AJ profiles), create dedicated CSVs under `data/ew_tables/` and keep `data/reference_catalog/` as read-only reference inventory.
2. **Workshop `SourceWorkshopId` Formatting**: Some CSV rows exported from Excel/pandas store large workshop IDs in scientific notation (e.g., `3.73727e+09`). Always resolve exact Workshop folder IDs under `<Steam>\steamapps\workshop\content\1286220\` using `EntityId` INI filenames rather than rounded float strings.
