# Handover Context: Sea Power CEC (`CecMod` v0.4.1)

## 1. Key Paths & Environment
- **Repository**: `G:\Project\CEC_mod` (read `AGENTS.md` first, then `docs/kb/01`–`05` as needed)
- **Active Local Mod Deployment Path**: `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\CecMod\CecMod.dll`
- **Staged Dist Path**: `G:\Project\CEC_mod\dist\CecMod\CecMod.dll`
- **Build Output Path**: `G:\Project\CEC_mod\CecMod\bin\Release\CecMod.dll`
- **Active Test Scenarios**:
  - `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\_temp\_TempMission.ini`
  - `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\user\missions\CEC test-TC-10.ini`
- **BepInEx Log**: `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\BepInEx\LogOutput.log`
- **Decompiler Tool**: `G:\Project\CEC_mod\scratch\Decompiler\bin\Debug\net8.0\Decompiler.exe`

---

## 2. Completed Work History

### Phase A: Ship-to-Ship SARH Forward Pass, Protocol Telemetry & Unlimited Ship SATCOM Datalink (`8613f41` — SOLVED & VERIFIED)
1. **Issues Fixed**:
   - `DDG-80 Roosevelt` firing `RIM-66M-5` (SM-2MR) in EMCON / OTH with `CG-70 Lake Erie` 40.25 nm ahead (radar ON) showed `Can't See Target` and no Forward Pass UI hint.
   - Ship-to-ship (`Vessel`-to-`Vessel`) datalink reach made unlimited (`ArePlatformsInDatalinkReach()` in `CecMod/CecCapability.cs`) to represent naval SATCOM / OTH relay (aircraft/land still obey radar horizon and max range).
   - Replaced hardcoded `NIFC-CA / USG-2` UI string with dynamic `FormatDatalinkName()`.
   - Fixed `"SARH"` before `"ARH"` substring bug in `tools/generate_cec_tables.py` (`parse_guidance_family()`), fixed `KLC-500 (P2027)` / `KLC-600 (P2027)` `AWACS=True` in `data/cec_tables/05_Radars.csv`, and regenerated `CecMod/CecDataTables.g.cs`.
   - Bridged `ExtendedGuidance.Runtime.PlanningLaunchVisibility`, `ReadNativeContact`, and `ReadyRemoteGuide` in `CecMod/EgBridge.cs` so standby consort `Targeting` illuminators (`SPG-62`) qualify.

### Phase B: Air Platform Launch-on-Remote Pre-Launch Alignment & Initial EG Hooks (`64bcbb2` — COMMITTED)
1. **Issues Fixed**:
   - `F/A-18F Block III` (`usn_fa-18f_blk3`) in EMCON with `E-2D Hawkeye` (`usn_e-2d`, `AN/APY-9 (P2027)` ON) was previously stuck in `PrelaunchSensorAlignment` and never fired `AIM-174B` / `AIM-120D3`.
   - Added `RemoteTransport_Postfix`, `FcrRange_Postfix`, `LauncherObservation_Postfix`, `RemotePrelaunchReady_Postfix`, and `CanRadarSee_Postfix` to `CecMod/EgBridge.cs`.
   - Added `EnsureRemotePreLaunchTargetAssigned` in `CecMod/Patches/LaunchTimeCecPatch.cs` and `IsAimedAtObject_Postfix` in `CecMod/Patches/RemoteEngagementPatch.cs`.
   - Removed the mismatched `GameTime.missionElapsedTime - supUpdated > 4.0` check from `EgBridge.IsDatalinkStaleOrLost`.
   - AddedKnowledge Base (`AGENTS.md` + `docs/kb/01`–`05`).
2. **Result of Phase B**:
   - The `F/A-18F Block III` now fires `AIM-174B` / `AIM-120D3` on the remote `E-2D` track (`[CEC] Launch-on-Remote: 'usn_aim-174b' from 'F/A-18F VFA-102 'Diamondbacks'' bound directly to 'E-2D VAW-117 'Wallbangers'' (AN/APY-9 (P2027))`), **but two in-flight/EMCON bugs remain (Phase C below)**.

---

## 3. Phase C: `F/A-18F Block III` -> `E-2D` AWACS Launch-on-Remote & Mid-Course Datalink (DEPLOYED — PENDING IN-GAME VERIFICATION)

### 3.1 User-Observed Symptoms in `_TempMission.ini`
1. **Brief Radar Blink Breaking EMCON Pre-Launch**:
   - When the `F/A-18F Block III` starts in EMCON (`AN/APG-79(V)` OFF) and receives an Attack order against `7001`, the `F/A-18F` turns its own `AN/APG-79(V)` radar **ON** during pre-launch alignment, fires the missile off the rail, and only then turns `AN/APG-79(V)` **OFF** again.
2. **Missile Immediately Goes `INS | DL LOST` After Launch & Loops 1 Hz Self-Handoff**:
   - Once airborne, the `AIM-174B` / `AIM-120D3` bottom-bar status immediately switches to `INS | DL LOST | HOJ | Inertial estimate` (flying purely on INS without receiving datalink updates from the `E-2D`), even though `E-2D` (`1002`) has `AN/APY-9 (P2027)` ON and tracking target `7001`.
   - `BepInEx\LogOutput.log` (lines `1983–2002`) shows:
     ```text
     [Info   :Sea Power CEC] [CEC] Launch-on-Remote: 'usn_aim-174b' from 'F/A-18F VFA-102 'Diamondbacks'' bound directly to 'E-2D VAW-117 'Wallbangers'' (AN/APY-9 (P2027)).
     [Info   :Sea Power CEC] [CEC] Handoff: missile 'usn_aim-174b' (#9) re-linked from 'E-2D VAW-117 'Wallbangers'' (AN/APY-9 (P2027)) -> 'E-2D VAW-117 'Wallbangers'' (AN/APY-9 (P2027)).
     ```
     repeating every 1.0 second.

---

### 3.2 Verified Root Causes (Proven via Decompiled `ExtendedGuidance.dll`, `Seapower-Scripts.dll`, and *Pacific 2027* INIs)

#### Root Cause 1 — `ExtendedGuidance.Runtime.CommandTracking` Rejects Injected Remote Radars for `MidCourseCorrection=1` Missiles
- In *Pacific 2027* (`3820272150\ammunition_aam\usn_aim-174b.ini` and `usn_aim-120d3.ini`), the AAM consolidation sets:
  ```ini
  [Guidance]
  GuidanceType=3
  MidCourseCorrection=1
  ```
  In Sea Power (`AmmunitionParameters.cs`), `MidCourseCorrection=1` is `RadioCommandMCC`, where `AllowsLauncherGuidance = true`, **`RequiresMissileTracking = true`**, and `IsDatalink = false`.
- On every physics tick, `ExtendedGuidance.Runtime.RefreshExternal(State s, double now)` evaluates:
  ```csharp
  s.LinkAvailable = RadioPath(s, Channel(s)) && CommandTracking(s, now);
  ```
- Inside `ExtendedGuidance.Runtime.CommandTracking(State s, double now)`:
  ```csharp
  Missile missile = s.Missile;
  SensorSystemRadar guidingRadarSystem = ((WeaponBase)missile)._guidingRadarSystem;
  if (!((WeaponBase)missile)._ap._midCourseCorrection.RequiresMissileTracking || (int)((WeaponBase)missile)._ap._guidanceType == 2)
  {
      return true;
  }
  ContactSensorAssignment contactSensorAssignment = MissileContactAssignment((WeaponBase)(object)missile);
  if (contactSensorAssignment.UnknownOwner)
  {
      return false;
  }
  if (!IsLink(guidingRadarSystem))
  {
      if ((!contactSensorAssignment.Explicit || Array.IndexOf(contactSensorAssignment.Ordered, (SensorSystem)(object)guidingRadarSystem) >= 0)
          && RadarEnvelope(guidingRadarSystem, (ObjectBase)(object)missile, ownGuidedMissile: true))
      {
          return ObserveCommandReturn(s, RadarReturn(guidingRadarSystem, (ObjectBase)(object)missile, now));
      }
      return false;
  }
  ```
- Why `CommandTracking` always returns `false`:
  1. `MissileContactAssignment(missile)` looks up `weapon._weaponSystem._vwp` in `ExtendedGuidance.Runtime.contactSensorAssignments`. That table was populated once when the `F/A-18F` INI was loaded (`CaptureContactSensors`), so `contactSensorAssignment.Explicit == true` and `contactSensorAssignment.Ordered` contains **only** the `F/A-18F`'s native `AN/APG-79(V)`.
  2. When `guidingRadarSystem` is the injected `E-2D` `AN/APY-9 (P2027)` (or any injected consort radar), `Array.IndexOf(contactSensorAssignment.Ordered, guidingRadarSystem)` returns **`-1`**, so `CommandTracking` immediately returns **`false`**!
  3. Furthermore, for modern ARH/datalink missiles (`GuidanceType == ActiveRadarHoming` or `CecCapability.GetMissileProfile(ap).CecTier <= CecTier.Tier2`), mid-course guidance is a one-way/two-way datalink update rather than 1960s command-link radar skin-tracking of the outgoing missile body (`RadarEnvelope` + `ObserveCommandReturn` on the missile's `RCS=VerySmall`).
- Cascade effect of `CommandTracking == false`:
  - `s.LinkAvailable` is set to `false` on every tick.
  - `ExtendedGuidance.Runtime.Radio(state)` sets `missile.ConnectionLost.Value = !state.LinkAvailable` (`true`) on every frame.
  - `RefreshExternal` never reaches `ReadNativeContact` or `s.LastRadar = s.Missile._guidingRadarSystem`, so `EnhancedUIMod` / `ExtendedGuidance` displays `INS | DL LOST` and never shows `From 1002 (E-2D)`.
  - In `HandoffPatch.OnUpdateEveryFrame_Postfix` (line `297`), the early-return guard:
    ```csharp
    if (newRadar == currentRadar
        && !__instance.ConnectionLost.Value
        && !__instance.ConnectionLostForever.Value
        && currentRadar.IsGuidingWeapon(__instance))
    ```
    fails because `__instance.ConnectionLost.Value` is `true`! Thus `HandoffPatch` re-links `E-2D -> E-2D` every 1.0 second.

#### Root Cause 2 — Asynchronous `SensorSystem.Enable()` Defeats `ActivatePreLaunchGuidance*_Postfix` EMCON Suppression
- When `WeaponSystemHardpoint.activatePreLaunchGuidance(targetObject)` (or `WeaponSystemLauncher.activatePreLaunchGuidance`) runs, vanilla iterates `_vwp._associatedSensors`, picks `_associatedSensors[0]` (`F/A-18F`'s local `AN/APG-79(V)`), and calls `associatedSensor.Enable(allowMessage: false, turnOffAfterEngage: true)`.
- In `SeaPower.SensorSystem.Enable(bool allowMessage, bool turnOffAfterEngage)`:
  ```csharp
  _requestEnable = true;
  _requestDisable = false;
  _wasSetOn = true;
  _turnedOnTime = GameTime.missionElapsedTime;
  if (turnOffAfterEngage && !base.IsOn.Value && !_baseObject._sensorsToTurnOff.Contains(this))
  {
      _baseObject._sensorsToTurnOff.Add(this);
  }
  if (this is SensorSystemRadar sensorSystemRadar2 &&
      (sensorSystemRadar2._type == SensorSystemRadar.RadarType.Search || sensorSystemRadar2._type == SensorSystemRadar.RadarType.DirectedSearch))
  {
      _baseObject.setEMCON(emcon: false);
  }
  ```
  **Crucially, `Enable()` does NOT set `base.IsOn.Value = true` synchronously!** It only sets `_requestEnable = true; _wasSetOn = true;`, adds the radar to `_baseObject._sensorsToTurnOff`, and calls `_baseObject.setEMCON(false)`. `base.IsOn.Value` only becomes `true` on a later frame when `SensorSystem.OnUpdate()` processes `State.Enable`.
- In `CecMod/Patches/LaunchTimeCecPatch.cs` (lines `138` and `237`), `ActivatePreLaunchGuidance_Postfix` and `ActivatePreLaunchGuidanceHardpoint_Postfix` check:
  ```csharp
  if (r != null && r.IsOn.Value && self?._sensorsToTurnOff != null && self._sensorsToTurnOff.Contains(r))
  {
      r.Disable(allowMessage: false);
      self._sensorsToTurnOff.Remove(r);
      r._preLaunchTargetObject = null;
  }
  ```
- Because `r.IsOn.Value` is still `false` during the Postfix on the frame `Enable()` was called, the `r.IsOn.Value` check evaluates to **`false`**, so `r.Disable()` is **skipped**!
- On the next frame, `SensorSystem.OnUpdate()` processes `_requestEnable == true` and turns `AN/APG-79(V)` **ON** (`IsOn.Value = true`). Once `IsOn.Value` is `true`, `CecCapability.IsPlatformInAirRadarEmcon(self)` returns `false` on subsequent frames, so `AN/APG-79(V)` stays ON until the missile launches and `ActivateNonLaserGuidanceSystem_Postfix` (line `454`) finally disables it via `_sensorsToTurnOff`.

---

### 3.3 Implemented Fix Status
1. **`CecMod/EgBridge.cs`** — Hooked `ExtendedGuidance.Runtime.CommandTracking` (`CommandTracking_Postfix`) and bound `ExtendedGuidance.State.Missile` (`_stateMissileRef`). Returns `true` for Tier 1/Tier 2 datalink-capable missiles (`CecTier <= Tier2`) when `guider` (`m._guidingRadarSystem`) is active, operable, passes `CanGuideAmmo(m._ap)`, and passes `CecCapability.RadarCanReachMissile(guider, m)`.
2. **`CecMod/Patches/LaunchTimeCecPatch.cs`** — Replaced `List<SensorSystemRadar>` `__state` with `PreLaunchEmconState` (`OffLocalRadars` + `WasEmcon`) via shared helpers `CapturePreLaunchEmconState` / `RestorePreLaunchEmconState`. Cancels queued asynchronous enables (`r.IsOn.Value || r._wasSetOn || self._sensorsToTurnOff.Contains(r)`) synchronously (`r.Disable(false)`, `r.IsOn.Value = false`, `_sensorsToTurnOff.Remove(r)`, `r._preLaunchTargetObject = null`) and restores `self.Emcon.Value = true` when `WasEmcon` was true.
3. **Build, Deploy & Verify**:
   - Built Release (`dotnet build CecMod/CecMod.csproj -c Release`): `0 Warning(s)`, `0 Error(s)`.
   - Updated `G:\Project\CEC_mod\dist\CecMod\CecMod.dll` (SHA256 `30761E37EB8FCE3483946E3FD657540AAAE093FBD17B6E5E3B5697EDCD92A38E`) and `CecMod.pdb`.
   - Deployed `CecMod.dll` (SHA256 `30761E37EB8FCE3483946E3FD657540AAAE093FBD17B6E5E3B5697EDCD92A38E`) and `CecMod.pdb` to `G:\Program Files (x86)\Steam\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\CecMod\`.
   - **Remaining verification**: Launch *Sea Power* and run `_TempMission.ini`:
     1. Confirm `F/A-18F` (`1001`) keeps `AN/APG-79(V)` **OFF** from Attack order through rail release.
     2. Confirm `AIM-174B` / `AIM-120D3` shows active datalink guidance from `1002` (`E-2D VAW-117`) on the bottom-bar panel instead of `INS | DL LOST`.
     3. Confirm `BepInEx\LogOutput.log` shows a single `[CEC] Launch-on-Remote` binding with **zero** 1 Hz `re-linked from 'E-2D' -> 'E-2D'` spam.
   - Documentation updated in `docs/kb/02_MOD_ARCHITECTURE.md`, `docs/kb/03_GAME_ENGINE_REFERENCE.md`, `docs/kb/04_ECOSYSTEM_AND_BRIDGES.md`, and `CHANGELOG.md`.
