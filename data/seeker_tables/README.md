# SPEAR Seeker Catalog Tables (`data/seeker_tables/`)

Generated from Vanilla *Sea Power* + installed Steam Workshop `ammunition/*.ini` and `systems/sensors.ini` files (plus active load order from `usersettings.ini`) by [tools/scan_seeker_catalog.py](../../tools/scan_seeker_catalog.py).

## Regenerate

```powershell
python tools/scan_seeker_catalog.py
```

Optional overrides: `--game-dir <path>`, `--workshop-dir <path>`, `--out-dir <path>`.

## Snapshot Summary (2026-12-16 — 116 Content Roots, 2,639 Ammo INIs, 128 Sensor INIs, 127 Active Mods)

| File | Scope | Unique Entries | Key Audit Notes |
|---|---|---:|---|
| [01_All_Guided_Munitions.csv](01_All_Guided_Munitions.csv) | Master inventory of all guided air/surface missiles, bombs, rockets, and projectiles (excludes torpedoes/sonar/wake/chaff/sonobuoys) | **990** | `792` in active load order (`173` Vanilla); includes explicit INI flags (`HasExplicitGimbalFov`, `HasExplicitInsDrift`, `HasExplicitAntiCmBonus`) and cross-mod `GuidanceConflict` (`15` entries). |
| [02_RF_Seekers.csv](02_RF_Seekers.csv) | `ActiveRadarHoming`, `SemiActiveRadarHoming`, `None + RadioCommand` (Phases 1–3; **runtime source for Phase 2+**) | **564** | **True AESA:** `23` · **Adv Digital Mechanical:** `83` · **Gimbal provenance:** `INI=124`, `Cited=46`, `Fallback=394` · **Explicit `InsDrift`:** `0/564` · **Missing `AntiCountermeasuresBonus`:** `27` · includes both `SeekerFovWideDeg` and `SeekerFovNarrowDeg`. |
| [03_IR_IIR_Seekers.csv](03_IR_IIR_Seekers.csv) | `IRHoming` + dual-mode IR land/vessel weapons (Phase 5) | **247** | **ASuW/Land IIR:** `108` · **Missing `AntiCountermeasuresBonus`:** `42` (defaulting to `1.0` = 100% flare immune in vanilla) · includes `SeekerFovWideDeg` / `SeekerFovNarrowDeg`. |
| [04_TV_EO_Seekers.csv](04_TV_EO_Seekers.csv) | `TVHoming` + dual-mode TV weapons (Phase 4) | **36** | **Explicit `SeekerGimbalFOV`:** `0/36` · captures `NightVisionLevel`, `Zoom`, `SharedSensorLink`, and wide/narrow `SeekerFOV`. |
| [05_Laser_Seekers.csv](05_Laser_Seekers.csv) | `LaserHoming` + dual-mode laser weapons (Phase 4) | **67** | **Explicit `SeekerGimbalFOV`:** `4/67` · captures `MaxGuidedCorrectionM` (25 bombs, 40 missiles, 2 guided projectiles). |
| [06_ARM_Seekers.csv](06_ARM_Seekers.csv) | `AntiRadiationHoming` + `SecondaryPassiveRadarGuidanceType=Full` dual-mode ARMs | **112** | Captures `PassiveRadarGuidanceFrequencies`, `ARSeekerDeviationCoefficient`, and `TargetMemory`. |
| [07_Countermeasures.csv](07_Countermeasures.csv) | Chaff, Flares & Active RF Decoys (`Nulka`, `MASS`, `SYLENA`, `MK-214/216`, `726-4`, etc.) (Phases 3 & 5) | **27** | Captures `SpoofChance`, `DefensiveEffectTimeSec`, `ReactionRangeNm`, `LifeTimeSec`, `RcsRaw`, `IrSignatureRaw`, and `IsAirDecoy` / `MatchLauncherRCS`. |
| [08_Laser_Designators.csv](08_Laser_Designators.csv) | Platform `Kind=LaserDesignator` sensors from `systems/sensors.ini` (Phase 4) | **59** | Captures `MaxRangeNm`, `NightCapable`, `TargetChannels`, `WeaponChannels`, and active load-order status. |
