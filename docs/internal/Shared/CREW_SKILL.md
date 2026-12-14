# Shared Crew Skill Contract (`SPEAR.Core` + `SPEAR.Game`)

[Shared internal docs](README.md) · [All SPEAR documentation](../../README.md)

All pillars must read Sea Power's native crew skill and crew modifiers through the shared contract rather than accessing `ObjectBase._crew` directly or duplicating tier mappings.

## Architecture & Ownership

| Layer | File | Responsibility |
| --- | --- | --- |
| **Pure Core contract** | [`src/SPEAR.Core/CrewSkill.cs`](../../../src/SPEAR.Core/CrewSkill.cs) | Zero-dependency, `.NET Standard 2.1` types testable in `.NET 8`: `CrewSkillTier` (`Green = 0` .. `Ultra = 4`), stack-only `readonly struct CrewSnapshot`, and zero-GC `CrewSkillMath` (`Clamp`, `ClampIndex`, `ToDisplayName`, `Normalized01`, `Lerp`, `UnitVariance01`, `StepVariance01`). |
| **Game runtime adapter** | [`src/SPEAR.Game/CrewAdapter.cs`](../../../src/SPEAR.Game/CrewAdapter.cs) | Single authoritative runtime reader mapping `ObjectBase.CrewSkill`, `Crew._esmIdentificationSpeed`, `Crew._burntroughRangeReduction`, and `ReactionTime.EnabledFor(unit)` into `CrewSnapshot` with zero heap allocations. |

## Contract Semantics

- **Tier mapping:** `Green = 0`, `Trained = 1`, `Seasoned = 2`, `Veterans = 3`, `Ultra = 4`. Missing or unrecognized crew data falls back to `CrewSkillTier.Trained` (`1`).
- **Snapshot fallbacks:** `CrewSnapshot.Default` sets `Tier = Trained`, `EsmIdSpeed = 1f`, `BurnThroughRangeReduction = 1f`, `OodaEnabled = false`, and `HasCrewData = false`. Callers whose behavior distinguishes missing `_crew` from an attached `Crew` (such as `EwPassiveIntercepts`) check `HasCrewData`.
- **Neutral `OodaEnabled` reporting:** `CrewAdapter.Read(ObjectBase?)` reports `ReactionTime.EnabledFor(unit)` neutrally without overriding `Tier` or floats. Native `ReactionTime` patches gate on `OodaEnabled`, while domain crew loops (`Counter-ARM`, `Auto-EW`) continue scaling by `Tier`.
- **Domain timings stay local:** Feature-specific timing curves remain in their own pure math modules (`CounterArmMath`, `AutoEwMath`, `C2AttackMath`) rather than a global crew tuning table.

## Current Consumers

- **`SPEAR.EW`:**
  - `EwCounterArmManager`, `EwAutoCrewManager`, and `EwC2AttackManager` call `CrewAdapter.GetSkillTierIndex(unit)`.
  - `DirectionalJammingPatch` calls `CrewAdapter.Read(crew).BurnThroughRangeReduction`.
  - `EwPassiveIntercepts` calls `CrewAdapter.Read(esm._homeObject)` (`HasCrewData` + `EsmIdSpeed`).
- **Planned Stage 3 reuse:** `SPEAR.CIC` and `SPEAR.Guns` will extend `CrewSnapshot` and `CrewAdapter` as additional native `Crew` / `ReactionTime` fields are needed.

## Verification

- **Offline (`SPEAR.Core.Tests`):** `CheckCrewSkillContract` and `CheckCrewSkillAllocations` (`100,000` iterations, `0` bytes allocated) in [`tests/SPEAR.Core.Tests/Program.cs`](../../../tests/SPEAR.Core.Tests/Program.cs).
- **Live QA (2026-12-14):** Verified on Release `SPEAR.Game.dll` (`SHA-256: DFBAC888D8B10FD2924442E7614B3993E60C2E3F860A7A542433F20EC925B0F8`) across `SPEAR-EW-AutoCrew-01`, `SPEAR-EW-CounterARM-01`, and `SPEAR-EW-CompassCall-01-C2Attack` (`0` patch errors, `0` SPEAR/EW exceptions, `66.8–74.6 FPS`).
