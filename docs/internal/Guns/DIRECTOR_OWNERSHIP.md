# Shared fire-control director ownership

**Stable candidate (`0.30.0.0`), manual QA pending.** [Implementation plan](PHASE_2_IMPLEMENTATION_PLAN.md) · [Source findings](SHARED_FIRE_CONTROL.md) · [Issue #25](https://github.com/lynhan4530/SPEAR/issues/25)

## Architecture

- **Pure state machines** (`src/SPEAR.Guns/FireControl/`):
  - `DirectorLease.cs` — tracks gun and CIWS leases per physical director with deterministic canonical ordering (`WeaponSystem<N>` numeric suffix, then ordinal name), single-writer-per-tick locking, end-of-tick arbitration for simultaneous idle claims, read-only preview queries, native reconciliation, and provenance-checked release. Zero steady-state allocations.
  - `GunSplashLedger.cs` — fixed 64-slot ring buffer paired 1:1 with `WeaponSystemGun._pendingSplashes`, rejecting delayed splash credit when target or engagement generation changes (including `A → B → A`).
- **Runtime coordinator** (`src/SPEAR.Guns/Runtime/DirectorCoordinator.cs`):
  - `ConditionalWeakTable` tracking per physical `SensorSystem`, `ObjectBase`, `WeaponSystemCIWS`, and `WeaponSystemGun` (zero fleet polling, zero per-tick allocations).
  - Never writes CIWS leases into `_associatedTargets`, keeping `SPEAR.Radar` (`FireControlRadar.CalculateRawSensorContacts`) and `SPEAR.EW` (`EwPassiveIntercepts`) free of phantom tracks or warnings.
  - Always preserves `FireControl.HasAuthoredDirector` on the unfiltered `_vwp._associatedSensors` list so a busy director falls back to `Manual` (or an available optical backup), never a fictional integral director.
  - Snapshots launch-time `FireControlClass` onto both `CiwsFlight` and `CiwsDirectorState` so delayed/detached arrivals never acquire a channel or borrow a newer target's radar.
- **Harmony patches** (`src/SPEAR.Guns/Patches/`):
  - `DirectorReleasePatches.cs` — guards `EndEngageTask`, `ClearEngageTask`, `StopEngage`, `StopFire`, and `FreeSensors`; observes `FreeChannels`, `DropTarget`, `Disable`, and `LoadStateFromFile`.
  - `DirectorControlPatches.cs` — scopes `ObjectBase.OnFixedUpdate`, CIWS `alignToTarget`, `FireControl.Classify` (via caller scopes on `BeginEngagement`, `ResolveFireTick`, `CurrentHoldFireTargetRangeUnity`, `DebugAirGunState`, `GetPressFireTargetRangeUnity`, `PredictEngagementExpectedHits`), and `WeaponSystemGun` (`activatePreLaunchGuidance`, `OnUpdate`, `fire`, `CleanData`, `GetFireControlSensor`, `GetRoundTrackingSensor`, `CanObserveFallOfShot`, `PredictCombinedKillChance`).
  - `FiringLoop.cs` — extended in place (descending index order) to guard all three `ClearGuiding()` loops in `WeaponSystemCIWS.OnFixedUpdate` (rest, empty, reload).
  - `MountLifecycle.cs` — resets weapon director/splash state on `WeaponSystem.LoadStateFromFile`.

## Qualification & Invariants

- **Safe release** applies to all `WeaponSystemGun` and `WeaponSystemCIWS` call sites on all hulls. Launcher/hardpoint cancellation remains authoritative.
- **Exclusive single-target leasing** applies only to verified direct single-channel targeting radars: `SensorSystemRadar._type == RadarType.Targeting`, `_targetChannels == 1`, `!_isTargetTrackingSystem`, and `_targetTrackingSystems.Count == 0`.
- Multi-channel targeting radars (e.g., Ticonderoga), search/directed-search radars, delegated trackers, optical directors, and self-contained mounts (e.g., Phalanx Mk 15) retain native capacity behavior.
- Deferred gun requests retry cleanly in `DirectorCoordinator.AfterGunUpdate` without spamming `Enable()` on busy radars.

## Offline Verification

`dotnet run --project .\tests\SPEAR.Guns.Tests -c Release` passed:
- `DirectorLease + GunSplashLedger, 10,000 cycles: 0 B, 1 ms`
- `8 ledgers, 80,000 charges with warm report rows: 0 B, 11 ms`
- `Guns isolated detours passed (139 assertions)` (all 35 Harmony hooks installed, rolled back on conflict, reinstalled, and exercised end-to-end across safe release, order-independent arbitration, fictional-director fallback, optical backup, launch-time FC snapshot isolation, and gun target-change/disable resets)
- `Guns accounting and installed IL passed (50937 assertions)` (includes mutation-rejection checks for all 9 director transpilers)

### Manual QA Focus

Recommended live checks on Steam `[stable]` (paired with `seapower-qa` or manual play):
1. Udaloy port AK-630 pair (`WS10`/`WS11`, Bass Tilt `14`) sharing one aircraft, then splitting or ending either mount first.
2. Tarantul `WS4`/`WS5` on opposite beams (Bass Tilt `5`), confirming denied mount falls back cleanly and recovers after winner releases.
3. Perry `Mk 75` + `Mk 13` on `SPG-60` (sensor `5`) during pre-launch, active guidance, and release in both orders.
4. Grisha III `WS6` (AK-725) + `WS7` (AK-630) on Bass Tilt `6`.
5. Udaloy `AK-100` pair (`WS8`/`WS9`, Kite Screech `13`) target switch `A → B → A` verifying no stale splash/solution carry-over.
