# Radar and Seeker foundation

This design and prototype carry forward to Stage 2 after the four-mod AIO. [SPEAR rollout roadmap](../../SPEAR_VISION_AND_ARCHITECTURE.md#4-phased-rollout-roadmap)

## Standalone integration

Each standalone has both a BepInEx plugin and an Anchor Chain entry point with a duplicate-load guard. Its plugin GUID also identifies its Harmony patches. These are representative junctions from the current sibling sources.

| Standalone | Harmony owner | Integration to preserve |
| --- | --- | --- |
| DynamicRCS | `com.dynamicrcs.seapower` | Aspect and signature patches use `RadarCalculator.createRadarEcho` and fire-control range paths. Radar must consume the game result at a verified boundary so DynamicRCS's contribution is included once. |
| DynamicEW | `com.dynamicew.seapower` | Patches radar calculation and `ActiveRadarSeeker.searchForTarget`. It also touches loading and countermeasure paths. Seeker must preserve EW's existing effect on the game result. |
| DynamicIR | `com.dynamicir.seapower` | Patches IR methods and shared methods including `SeekerBase.CheckCountermeasureLock`. Keep Seeker dispatch scoped to RF so its behavior remains independent. |
| CecMod | `com.cecmod.seapower` | Wraps `Missile.OnFixedUpdate` and patches fire-control range and engagement paths. Keep its handoff and launch paths intact when selecting Seeker and Radar hooks. |

Use the BepInEx registry and loaded assemblies for discovery and diagnostics. A Workshop assembly can be loaded with its mod disabled, and a legacy companion entry point can add a component outside BepInEx's normal registry. Inspect the exact resolved method's Harmony patch owners after the other entries initialize. Two owners can patch the same method and apply different effects. Validate their execution order before treating effects as compatible. Reconcile hook registration if the host can load an owner later. A duplicate effect suppresses only the affected SPEAR hook. **No ExtendedGuidance support:** Stage 2 (`Radar` and `Seeker`) and all new SPEAR implementations do not support cross-mod compatibility with *ExtendedGuidance* (existing Stage 1 EG bridges remain untouched); always develop and validate without *ExtendedGuidance*.

## Shared contracts

| Area | Core responsibility | Seeker and Radar consumption |
| --- | --- | --- |
| Classification | Publish a read-only-in-use profile keyed by the resolved game definition within the current loaded content set. Populate from verified game metadata and replace the catalog on content reload. | Seeker reads the profile for its equipment definition. Radar uses the same lookup for platform sensors. Both preserve the game's behavior for unknown profiles. |
| Environment and geometry | Capture shared environment data once per simulation tick. Cache observer/target geometry on demand using an ordered pair of mission-local identities and the tick. Discard mission data on exit. Use the game clock and explicitly documented units at the adapter boundary. | Both read the same snapshot and geometry where the inputs match. Radar keeps platform detection state. Seeker keeps per-instance state. Each owns how it uses the inputs. |
| Hook lifecycle | Resolve supported game signatures once, check patch ownership per effect, and reconcile only SPEAR's registrations when settings or owners change. Expose activation status and claim conflicts in shared diagnostics. | Both register their own game effects through Core. Disabling either removes its exclusive work. Shared hooks remain only while an enabled consumer needs them. |

## First Seeker increment

Core currently provides a definition identity catalog, an explicit unknown classification, and a per-hook activation check. The `.NET Standard 2.1` library has no game assembly dependency. The offline runner checks identical display IDs, replacement catalogs, absent profiles, hook conflicts, and allocation-free lookup on .NET 8.

```powershell
dotnet build src/SPEAR.Core/SPEAR.Core.csproj -c Release
dotnet run --project tests/SPEAR.Core.Tests/SPEAR.Core.Tests.csproj -c Release
```

## Seeker game adapter

`SPEAR.Game` hosts Core as a native BepInEx plugin loaded by Keel. It observes `AmmunitionParameters.loadWeaponParameters(IniHandler)` after the game loads a definition. The adapter checks the loaded guidance type and records the supported profiles from DynamicEW's audited gameplay table. The first profiles are the Workshop `plaaf_pl-16_LQS` and vanilla `usn_aim-54a`. Other definitions retain the Core catalog's unknown classification. The adapter records classification and source diagnostics during content loading. Seeker guidance itself remains a later game integration step.

```powershell
dotnet build src/SPEAR.Game/SPEAR.Game.csproj -c Release
```

The project defaults to the local Steam installation used by the sibling mods. Override `GameDir` as needed. The module is compiled into the SPEAR game DLL so the same prototype can run from the AIO package.

The prototype now defaults to disabled. Set `[Seeker] EnablePrototype = true` in `BepInEx/config/com.spear.seapower.cfg` and restart to run the [classification fixture](../../tests/qa/SPEAR-Seeker-Classification.ini) through the [SeaPowerAgyMCP case](../../tests/qa/SPEAR-Seeker-Classification.json). Check `BepInEx/LogOutput.log` for both classification results and their content sources. With the prototype off, expect zero SPEAR classification entries from the same mission.

Use the Seeker slice to determine the first environment and geometry data to implement. When Radar joins, verify shared lookups, independent toggles, and coexistence with all four standalones.
