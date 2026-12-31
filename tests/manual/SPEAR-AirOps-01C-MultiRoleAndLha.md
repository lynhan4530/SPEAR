# SPEAR AirOps Wave 1C Manual QA Checklist — Multi-Role Allocator, Cyclical Wave Adaptation & LHA/LHD Doctrine

**Mission:** `tests/manual/SPEAR-AirOps-01C-MultiRoleAndLha.ini`
**Deployed to:** `...\Sea Power\Sea Power_Data\StreamingAssets\user\missions\SPEAR-AirOps-01C-MultiRoleAndLha.ini`
**Target Issue:** [#134](https://github.com/lynhan4530/SPEAR/issues/134) · **Version:** `0.49.0.0`

## Test Case Table

| Test Case (ID / Scenario) | How to Test / Inputs | Condition | Expected Result | Status |
| --- | --- | --- | --- | --- |
| **1C-01: Option A Upfront Pre-Assignment** | Start mission, let Blue AI detect Red SAG (`Slava` + `Udaloy`). Check `BepInEx\LogOutput.log` and `get_airops_report`. | `[AirOps] Enabled = true` | `AirOpsAtoCoordinator` spawns `MainStrike` + `Jam` + `SEAD` upfront with `Option A Pkg #...` and bypasses vanilla `AssigningAircraft` name pool. | Offline verified (`SPEAR.Game` build + unit tests) / Pending live |
| **1C-02: Shared-Ammo CAP/Alert-5 Reservation** | Observe Blue `usn_cvn_nimitz` CAP + Alert-5 vs strike allocation. | Nimitz within `<= 50 nmi` of Tarawa | Defense floor (`CAP + Alert-5`) airframes and shared AAM ammo reserved first before strike dry-run. | Offline verified (`AirWingAllocatorTests.TestSharedAmmoDryRunAndUnderflowGuard`) / Pending live |
| **1C-03: `<= 50 nmi` CAP Umbrella & Failover** | Keep `Nimitz` and `Tarawa` ~21 nmi apart; check `umbrellaSummary` in `get_airops_report`. Optionally sink/disable Nimitz deck or move > 50 nmi away. | Same taskforce, `<= 50 nmi` | Nimitz covers shared CAP/Alert-5 freeing Tarawa's `AV-8A`s. Closing/sinking Nimitz or opening > 50 nmi fails over local quota immediately back to Tarawa. | Offline verified (`TestCapUmbrellaProximityAndFallback`) / Pending live |
| **1C-04: Dual-Hatted `EW + ARM` Safe Orbit Shot** | Let Blue `EA-6B` (if ARM-equipped) enter `Type.Jam` racetrack orbit vs emitting `Slava`. | Live ESM/RWR emitter inside ARM range | `EA-6B` remains outside WEZ on `EwRacetrackManager` orbit while firing opportunistic standoff ARMs without tearing waypoints. | Offline verified (`TestDualHattedSeadCredit`) / Pending live |
| **1C-05: Swing-Role BVR Self-Escort Cap** | Check allocator math & multi-role Wave 2+ escort shortfall. | Dedicated fighters scarce | BVR strikers (`>= 25 nm`) provide `0.5` escort credit capped at `50%`; IR-only = `0`; buddy-tanker = `0` strike credit. | Offline verified (`TestSwingRoleEscortCreditAndCap`) / Pending live |
| **1C-06: LHA/LHD Restraint & ARG Self-Defense** | Observe `usn_lha_tarawa` (`usmc_av-8a`) vs Red `Slava` (`HeavyAreaSam`) vs Red `wp_ptg_osa2` (closing inside 60 nmi) & `wp_p-15_radar`. | Non-standoff LHA deck | Logs `AMPHIB_HOLD_AREA_SAM` vs `Slava`, allows land/infra (`wp_p-15_radar`) and closing undefended `Osa II` (`<= 60 nmi`). | Offline verified (`TestAmphibiousAndAttackHeloDoctrine`) / Pending live |
| **1C-07: Standalone Attack Helo Wing (`usmc_ah-1t`)** | Observe `usmc_ah-1t` launch vs `wp_p-15_radar` or closing `wp_ptg_osa2`. | Armed helo (`!IsAswOnly`) | Launches as standalone `HELO_STRIKE_LAUNCH` wing at low-alt/NOE (`500–1,000 ft` AGL), never mixed into fixed-wing `AirStrike` wings; uses `Helicopter._hp` fuel checks. | Offline verified (`TestAmphibiousAndAttackHeloDoctrine`) / Pending live |
| **1C-08: BDA Memory vs Confirmed Kill** | Drop radar contact on `Slava` (turn off `E-2C` / leave range) vs sinking `Slava` while live-tracked. | Strict FoW (`HasLiveTrack && !IsDormant`) | Lost/dormant track retains remembered SAM tier for `1200 s`; confirmed sunk while live-tracked downgrades immediately and emits `BDA_ESCORT_SUNK_DOWNGRADE`. | Offline verified (`TestBdaThreatMemory`) / Pending live |
| **1C-09: Turnaround Lookahead & Emergency Override** | Let Wave 1 expend munitions; observe Wave 2 hold while jets are in `CoolDownTask`/`RecoveryTask`, then move Red `Osa II` inside `80 nmi`. | `MaxLookaheadWaitSec = 900 s` monotonic | Holds with `WAVE_HOLD_LOOKAHEAD` (never resetting deadline, excluding airborne `ReturnTask`, checking post-cooldown ammo); fires `WAVE_LAUNCH_EMERGENCY` when `Osa II` closes inside `80 nmi`. | Offline verified (`TestLookaheadMonotonicDeadlineAndAmmoGate`, `TestConcurrentSecondaryGate`) / Pending live |
| **1C-10: DEAD-Only Fallback** | Exhaust standoff missiles against intact `HeavyAreaSam` with ARMs remaining vs no ARMs remaining. | `standoffExhausted = true` | Launches `DEAD_ONLY_FALLBACK` (`SEAD`) if viable ARMs remain; otherwise scrubs cleanly (never unescorted `Bomb`). | Offline verified (`TestTargetDomainMatchingAndDeadOnlyFallback`) / Pending live |
| **1C-11: Player Isolation & `[AirOps] Enabled = false`** | Issue manual orders to Red `Slava`/`Osa II`/`P-42`; toggle `[AirOps] Enabled = false`. | Player taskforce / toggle off | Red player units remain 100% manual; disabling `[AirOps]` cleanly skips all Wave 1C hooks and falls back to `SPEAR.AI`. | Offline verified (`IsActive` guards) / Pending live |
| **1C-12: Zero-GC Hot-Path & Domain-Naming Hygiene** | Run `.\scripts\test-offline.ps1`. | 100 warmed-up scoring/dry-run passes | `0 bytes` allocated; `0` domain-naming leaks across `src/` and `tests/`. | Offline verified (`PASS: 0 bytes`, `0 leaks`) |

## Verified `[AI-DECISION]` Codes
- `ALLOC_DRYRUN_HOLD`
- `WAVE_HOLD_LOOKAHEAD`
- `WAVE_LAUNCH_EMERGENCY`
- `BDA_ESCORT_SUNK_DOWNGRADE`
- `DEAD_ONLY_FALLBACK`
- `AMPHIB_HOLD_AREA_SAM`
- `HELO_STRIKE_LAUNCH`
- `BUDDY_TANKER_DEFER`
