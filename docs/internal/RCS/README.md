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

## Standalone documentation

Snapshot from [SP_DynamicRCS](Standalone/) on 2026-12-12. Build instructions and links to source files may depend on the original checkout.

- [Documentation and supporting files](Standalone/docs/)
- [Knowledge base](Standalone/docs/kb/)
- [CHANGELOG.md](Standalone/CHANGELOG.md)
- [TASK_DYNAMIC_RCS.md](Standalone/TASK_DYNAMIC_RCS.md)
- [data/reference_catalog/README.md](Standalone/data/reference_catalog/README.md)
- [tests/TEST_SUITE_DYNAMIC_RCS.md](Standalone/tests/TEST_SUITE_DYNAMIC_RCS.md)
- [workshop/STEAM_DESCRIPTION.txt](Standalone/workshop/STEAM_DESCRIPTION.txt)
