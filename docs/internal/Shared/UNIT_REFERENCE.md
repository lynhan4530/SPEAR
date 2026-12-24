# Unit Reference Stat Cards & Sensor Info Parity

Internal engineering spec for SPEAR's runtime enrichment of *Sea Power*'s native **Unit Reference** / **Sensor Reference** popups and in-mission **Sensor Info** panels (`Refs #26`, PR #42, `v0.26.0.0`).

## Scope & Files

| File | Responsibility |
| --- | --- |
| `src/SPEAR.Core/UnitReferenceModels.cs` | Pure-C# formatter, XML escaper (`EscapeXml`), idempotent `FormatSectionBlock`, `UpsertFact`/`RemoveFactByLabel`, and all domain section headers (`HeaderArh`, `HeaderSarh`, `HeaderRadioCommand`, `HeaderArm`, `HeaderIr`, `HeaderTv`, `HeaderLaserSalh`, `HeaderLaserBeamRider`, `HeaderChaff`, `HeaderRadarSearch`, `HeaderRadarAwacs`, `HeaderRadarFcr`, `HeaderRadarIlluminator`, `HeaderEcm`, `HeaderEsm`, `HeaderIrSensor`, `HeaderLaserPod`). Zero Unity/SeaPower deps. |
| `src/SPEAR.Game/UnitReference/UnitReferencePlugin.cs` | Harmony owner `com.spear.seapower.unitref`, `[UI] EnableUnitReferenceCards` config binding (default `true`), and `Generation` cache-invalidation counter. |
| `src/SPEAR.Game/UnitReference/UnitReferenceMetadataCache.cs` | Lazy read-only cache populated from `UnitMetadataProvider.Instance.UnitData` and `Utils.openVirtualIniFile("systems", "sensors", "sensors")` (zero `.ini` writes, covers Vanilla + Workshop). |
| `src/SPEAR.Game/UnitReference/UnitReferencePatches.cs` | Harmony patches for `MuseumObjectEntry`, `MuseumRadarEntry`, `MuseumEcmEntry`, `MuseumEsmEntry`, `MuseumVisualEntry`, `MuseumLaserDesignatorEntry`, `MuseumWeaponEntry`, `MuseumEntry.Description`, and `SensorInfoTabViewModel.RebuildInfo` (`Visual`/`Esm`). |
| `src/SPEAR.Radar/Patches/RadarSensorInfoUiPatch.cs` | Existing live `Radar` Sensor Info text + 251-point `PlotRadar` graph, extended with `ECCM` tier via `EwDbCompat.JamResistanceDbToLegacy`. |
| `src/SPEAR.IR/Thermal/ThermalProfileCatalog.cs` | Shared string-based helpers (`IsKnownInfraredSystemName`, `ClassifyAircraftTier`, `ClassifyHelicopterTier`, `ClassifyVesselTier`, `ClassifyIrSensorSpecs`) so pattern lists are never duplicated. |
| `src/SPEAR.RCS/DynamicRcsPlugin.cs`, `src/SPEAR.IR/DynamicIrPlugin.cs`, `src/SPEAR.CEC/CecPlugin.cs`, `src/SPEAR.EW/EwPlugin.cs` | Expose `internal static bool IsActive => _harmony != null;` matching `RadarPlugin`, `SeekerPlugin`, and `CicPlugin`. |

## Key Architecture Rules & Pitfalls

1. **Both `DetailFacts` AND `Description` must be populated for sensors:** *Sea Power*'s standalone **Sensor Reference** popup renders fixed XAML property rows plus `MuseumEntry.Description` — it does **not** render `MuseumSensorEntry.DetailFacts`. Both paths share the exact same builders (`BuildRadarCard`, `BuildEcmCard`, `BuildEsmCard`, `BuildVisualCard`, `BuildLaserPodCard`).
2. **Never corrupt backing `description`:** `MuseumEntryDescriptionPatch` modifies only the returned `__result` string of `MuseumEntry.get_Description`. Toggling `[UI] EnableUnitReferenceCards` off restores vanilla descriptions immediately with zero stale text or duplication.
3. **Idempotent XML-escaped section blocks:** `FormatSectionBlock` escapes the section header, labels, and values (never escaping vanilla `baseDescription`, which may already contain `<LineBreak/>` or markup), and checks **both** raw and XML-escaped headers to avoid duplicating blocks containing `&`.
4. **Doctrinal template separation (never merge guidance types):**
   - `ARH` is the **only** guidance type allowed to display `Post-Pitbull DL`.
   - `SARH` displays `Guidance` (`Midcourse Datalink + Terminal Illum.` vs. `Home-All-The-Way (Continuous Illum.)`) and `Illuminator` (`SarhIllumFamily`), **never** `Post-Pitbull DL`.
   - `RadioCommand` (`GuidanceType == None && MidCourseCorrection.IsRadioCommand`) displays command-link guidance and `Link ECCM` — **never** `Post-Pitbull DL` or onboard `Seeker`/`Gimbal`.
   - `ARM` displays `Passive RF Receiver`, `Gimbal`, and `ECCM` — **never** `Post-Pitbull DL`, `Doppler`, or `Chaff Reject` (`ChaffResistanceText` also excludes `ARM`).
   - `IR/IIR`, `TV/EO`, and `Laser` (`SALH` / `Beam-Rider`) display their own optical/thermal rows and `RF Jam Immune`.
   - `CW Illuminator` (`IsSlavedIlluminator`) displays `Mode`, `Band`, `Elevation`, `ECCM`, and `SARH Family` — **never** `Scan`, `2-sweep`, or `3D Altitude` search traits.
5. **Loadout reactivity:** `MuseumObjectDetailFactsGetterPatch` tracks `(Generation, ActiveWeaponSystemLoadout)` via `ConditionalWeakTable`, and `RefreshSensorEntries` / `RefreshWeaponSystemEntries` postfixes clear `_detailFacts` and raise `PropertyChanged("DetailFacts")`.
6. **Sea Power `[stable]` compatibility:** Always read `RadarParameters._jamResistanceDb` and `sensors.ini` `JamResistanceDB` through `SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(...)` (preferring `JamResistanceDB` over legacy `JamResistance` when authored, matching `RadarRecord.cs`).
7. **Turboprop detection:** Match `AircraftLoader.cs` (`EngineType` defaulting to `"Turboprop"` when `[Engine] PerEngineMaxPower` exists).
8. **Pillar gating:** Each pillar contributes only while its own `IsActive` is true; disabled or standalone-yielded pillars leave vanilla facts untouched.

## Config & UI

- **Config key:** `[UI] EnableUnitReferenceCards` (`bool`, default `true`) in `BepInEx/config/com.spear.seapower.cfg`.
- **In-game menu:** Toggle checkbox in **F10 → SPEAR** (**Ctrl+Shift+F8**), which bumps `UnitReferencePlugin.Generation` immediately.

## Verification

- **Offline:** `CheckUnitReferenceFormatting` in `tests/SPEAR.Core.Tests/Program.cs` (XML escaping, `m²` RCS formatting, clean vs. loaded store deltas, `Upsert`/`Remove`, AWACS cone, `SARH` pitbull exclusion, per-header idempotency, sensor `Description` rendering). All suites green via `scripts\build-package.ps1` (`SPEAR.Core.Tests`, `SPEAR.Radar.Tests` 382/382, `SPEAR.Seeker.Tests`, `SPEAR.CEC.Tests`, 29 Python tests, domain naming check, dual-payload build).
- **Live `[stable]` (`0.9.3-261216b`, `buildid 27444012`):** Verified `com.spear.seapower: 0.26.0.0`, `SPEAR.stable.bin`, 0 SPEAR/Noesis exceptions, `SPG-62` live Sensor Info (`ECCM: Monopulse (Moderate)` + Signal Excess graph), `SPEAR-AIO-Network` PASS (86.1 FPS), and `SPEAR-CIC-TiersAndSave` PASS (53.5 FPS).

## Future Extensions

- Plug `SPEAR.Guns` (`MuseumGunEntry` / `MuseumWeaponSystemEntry`) and `SPEAR.Sonar` (`MuseumSonarEntry` / `MuseumMadEntry`) into the same `UnitReferencePatches` builders and `UnitReferenceModels` headers when those pillars land.
- Note: `data/radar_tables/01_Radar_Profiles.csv` currently classifies `SPG-62` as `Mechanical3D,Mti`, which affects its Sensor Info `Class` line (pre-existing catalog row, tracked separately from Unit Reference).
