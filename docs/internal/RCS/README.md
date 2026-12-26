# DynamicRCS

[All SPEAR documentation](../README.md)

Add RCS design notes, reference files, and test reports directly to this folder.

- [SPEAR source](../../src/SPEAR.RCS/)
- [Four-mod integration and QA](../Shared/AIO_INTEGRATION.md)
- [DynamicRCS integration](INTEGRATION.md)
- [RCS tables](../../data/rcs_tables/)
- [Offline suites and live QA](../Shared/AIO_INTEGRATION.md#verify)

## Frequency-Band RCS Scaling & Invariants

- Pure math lives in `src/SPEAR.Core/RcsBandMath.cs` (`StealthShapeClass`: `None`, `ReducedLo`, `TailedVlo`, `TaillessVlo`).
- `data/rcs_tables/aircraft_clean_baselines.csv` uses a 9-column schema ending with `StealthShape`. Legacy 8-column CSVs remain supported via `RcsBandMath.InferStealthShape`, which uses whole-word boundary matching for `RAM` (never matching `"airframe"`).
- Band scaling applies **only** to `clean3D` (`clean3D * bandFactor + extBase + bayBloom`) so non-LO external stores and open weapon bays are never inflated.
- **Upstream yield guard:** When `|incomingRcs / vanillaAspectRcs - 1.0| > 0.02`, SPEAR yields to the upstream multiplier (e.g., Pacific 2027 `BandRcsPatch`) instead of double-multiplying.
- `RadarEvalContext.EvalBand` is cleared on `Depth == 0` in `Finalizer` so no radar band leaks across sweeps.
- **F10 menu placement:** `PillarMenu.cs` draws the **SPEAR** button at Row 3 Col 5 (`495, 120`) in `DM.MenuWindow` — empty on both `default` (`0.9.3`) and `stable`.

## Submodel-Only Drop Tanks (`[stable]` Beta, `#51`)

- Pure gating & default constants live in `src/SPEAR.Core/SubmodelTankRcsHelper.cs` (matching `RcsTables` Drop Tank defaults: `0.35` nose / `1.25` broadside / `0.20` pylon floor).
- `StoreCatalogResolver.ResolveSubmodelTank(string)` resolves tank submodels under an isolated `submodel_tank:` cache key (respecting `RcsTables` CSV overrides first).
- `DynamicRcsManager.RecomputeUnitProfile` counts active, unhidden parts from `AircraftParameters._shownTankParts` **only** when:
  - `!unit._fuelTanksDropped`
  - `hasExtraLoadoutFuel` (`aircraftParams._maxFuel > aircraftParams._defaultMaxFuel + 0.5f`, matching vanilla `ObjectBase.UpdateEmptyDropTanks`)
  - `!hasHardpointFuelTank` (vanilla `StoreDrag.LoadoutParts` inserts tank nodes into `_shownTankParts` *before* checking `TankStoreMeshes`, so checking hardpoint tanks prevents double-counting aircraft like `usn_f-14a`, `usn_f-4j`, `usn_ea-6b`, `usn_a-6e`, and `usn_s-3a`)
  - `!SubmodelTankRcsHelper.IsNonDropTankSubmodelName(partName)` (zero-allocation case-insensitive exclusion for `pylon`, `bay`, `internal`, `cargo`, `turret`, `barrel`, `gun`, `point`, `hanging`, `rack`, `adapter`, `door`, `hatch`, `probe`, `hose`, `boom`, and `tanker` — catches `CargoTank1..2_*`, `Bay_tank`, `fule_tank_point`, `f18_fuletank_Hanging`, `Tank_Pylon_l`/`r`, and `Fueltanks_Pylons` across Workshop mods)
- `LifecycleAndStoresPatches` hooks `ObjectBase.DropFueltanks(bool)` and `ObjectBase.LoadDropTankState(IniHandler, string)` (the only two callers of `AircraftParameters.JettisonTankParts()` in `0.9.3-261216b`) to recompute and clear external-store RCS immediately on jettison or save reload.
- Targets `[stable]` beta (`SPEAR.stable.bin`) only; `release/default-0.9.3` is not rebuilt for this beta-only feature.

## Standalone documentation

Snapshot from [SP_DynamicRCS](Standalone/) on 2026-12-12. Build instructions and links to source files may depend on the original checkout.

- [Documentation and supporting files](Standalone/docs/)
- [Knowledge base](Standalone/docs/kb/)
- [CHANGELOG.md](Standalone/CHANGELOG.md)
- [TASK_DYNAMIC_RCS.md](Standalone/TASK_DYNAMIC_RCS.md)
- [data/reference_catalog/README.md](Standalone/data/reference_catalog/README.md)
- [tests/TEST_SUITE_DYNAMIC_RCS.md](Standalone/tests/TEST_SUITE_DYNAMIC_RCS.md)
- [workshop/STEAM_DESCRIPTION.txt](Standalone/workshop/STEAM_DESCRIPTION.txt)
