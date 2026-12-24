## Summary
<!-- Briefly describe what this PR changes and why. Link any related Issue (e.g. Fixes #123). -->

## Affected Pillar(s)
- [ ] `Core` / `SPEAR.Game`
- [ ] `RCS`
- [ ] `IR`
- [ ] `CEC`
- [ ] `EW`
- [ ] `Radar`
- [ ] `Seeker`
- [ ] `Guns`
- [ ] `CIC`
- [ ] `Docs` / `Workshop` / `CI`

## Realism & Doctrine Check
<!-- For physics/sensor/weapon/data changes: briefly state the real-world basis and link public sources. For docs/UI/tooling PRs, write N/A. -->

## 4-Digit Version Check (`MAJOR.MINOR.PATCH.COSMETIC`)
- Current `SpearPlugin.Version`: `0.25.3.2`
- Bump tier: <!-- MAJOR / MINOR / PATCH / COSMETIC -->
- Target version: <!-- M.m.p.c (do not edit SpearPlugin.cs for pure COSMETIC docs/CI/Workshop PRs) -->

## Verification
- [ ] Targeted offline tests pass (`dotnet run --project .\tests\SPEAR.<Pillar>.Tests -c Release`)
- [ ] Full offline suite passes if non-trivial (`.\scripts\test-offline.ps1`)
- [ ] Manual in-game QA completed (or explicitly noted as pending below)
- [ ] No unintended `.ini` overrides, Workshop files, or unrelated edits included
