# SPEAR.Seeker Phase 4 — Optical Seekers (`TV / EO Contrast` & `Laser` Atmospheric Extinction)

> **Branch:** `feat/seeker-optical-tv-laser` (3 test-gated commits)  
> **Scope:** `SPEAR.Core` + `SPEAR.Seeker` (`TVSeeker`, `LaserSeeker`, `SensorSystemLaserDesignator`) + `SeekerStatusViewModel` / `Ctrl+Shift+F7` diagnostics  
> **Status:** Complete on `feat/seeker-optical-tv-laser` (Laser `LS-01`–`LS-04` live-passed; TV `TV-01` live-passed + `TV-02`/`TV-03` live flight clean; Gimbal/Coast offline-passed — awaiting final PR manual QA)

## 1. Intent & Why

Stage 2's RF and IR seekers model real atmospheric, clutter, and gimbal physics, while vanilla *Sea Power*'s optical seekers remain flat:
- **Laser (`67` munitions, `59` designators):** Completely ignores clouds, fog, rain, snow, and sea spray on both legs (`designator → target` and `target → seeker`), uses raw nose `forward` (no gimbal), double-offsets `_mountObject.localPosition` in `LaserSeeker.isInRange`, leaves `0`-range weapons broken (`usn_cal_203mm_clgp`, `ger_cal_127mm_vulcano_glr_sal`, `usn_agm-65e`), and marks **59/59** designators `NightCapable=True` (including Cold War daylight-only pods).
- **TV / EO (`36` munitions, `0/36` explicit `SeekerGimbalFOV`):** Uses raw nose `forward` (no gimbal), lacks target-to-background optical contrast / sun glare / dusk washout, and leaks zero-error `TVSeeker` tracks via `_sharedSensorLink`.

## 2. Approaches Considered & Locked Decision

- **Option A — Strict Realism + Future `SPEAR.AI` Pillar *(Approved)*:** Solid `Overcast` hard-blocks both laser designation and TV/EO sightlines across the cloud deck with clear UI tags explaining why. Tactical AI weather-avoidance (popping below clouds for LGB/TV, picking all-weather ordnance) is intentionally deferred to a future `SPEAR.AI` pillar rather than scattered into Seeker hooks.
- **Option B — Strict Realism + Inline AI Cloud-Dip *(Rejected)*:** Coupling flight-task mutations into `SPEAR.Seeker` widens regression risk across vanilla AI tasks and belongs in `SPEAR.AI`.

## 3. Goals, Non-Goals & Anti-Goals

- **Goals:**
  - Two-leg Beer-Lambert + cloud-deck extinction (`designator → target` and `target → seeker`) for 1.064 µm lasers across rain, snow, fog, sea spray, and clouds.
  - Fix `LaserSeeker.isInRange` double-`TransformPoint` bug and `0`-range fallback.
  - Audit and override historically daylight-only pods (`AN/AVQ-23`, `ATLIS`, `SU-25_Laser`, `Kaira-23L`) to `_nightCapable = false` so `HighlightWithLaserTask` rejects night lasing cleanly.
  - Flag laser beam-riders (`rn_starstreak`, `rn_starstreak_air`, `uk_starstreak`) accurately rather than pretending they are coded spot SALH.
  - Era-separated TV/EO contrast (`EarlyTvContrast` vs. `ModernEoDsmac`), background contrast (sky/sea/land), sun glare, haze/dusk washout, and realistic datalink track uncertainty.
  - Shared gimbal tracking & blind ballistic coast/reacquire for both `LaserSeeker` and `TVSeeker` (reusing `SeekerKinematicsMath`).
  - Clear native badges on `SeekerStatusViewModel` and `Ctrl+Shift+F7` diagnostics.
- **Non-Goals:**
  - No AI flight-profile / altitude rewriting (parked for future `SPEAR.AI`).
  - No changes to mission-script `_isLasedByTrigger` behavior.
  - No *ExtendedGuidance* compatibility.
- **Anti-Goals:**
  - No fake "see-through overcast" softening.
  - No phase/stage labels (`Phase*`, `Stage*`, `Epic*`, `Bucket*`, `[P#]`) in C# identifiers, config keys, logs, or UI tags.
  - No `is Missile`-only assumptions (must support `Bomb` and `Projectile` too).

## 4. Three Test-Gated Commits

1. **Commit 1 — Laser Extinction, Bug Fixes & Daylight Pod Audit**
   - `OpticalSeekerProfile.cs`, `OpticalSeekerPhysicsMath.cs`, `OpticalSeekerClassifier.cs` (laser subset)
   - `LaserSeekerPatch.cs` (`LoadFromInI` pod audit, `CanLaserHitTarget`, `HasLaserDesignationSucceeded`, `LaserSeeker.isInRange`)
   - Embedded `05_Laser_Seekers.csv` + `08_Laser_Designators.csv`
   - Optical weapon telemetry (`WeaponBase`-scoped), `SeekerStatusViewModel` badges (`[CLOUD BLOCKED]`, `[WEATHER/HAZE]`, `[DAY-ONLY POD]`, `[BEAM RIDER]`), `Ctrl+Shift+F7` section
   - Offline tests + live verification gate before Commit 2.
2. **Commit 2 — TV/EO Contrast, Era Separation & Datalink Fix**
   - Embedded `04_TV_EO_Seekers.csv`, TV/EO classification (`EarlyTvContrast` vs. `ModernEoDsmac`)
   - `TvSeekerPatch.cs` (background contrast, flat overcast/dusk washout, sun glare, replacing `Error = 0f` datalink tracks)
   - Badges: `[LOW CONTRAST]`, `[SUN GLARE]`, `[WEATHER/HAZE]`
   - Offline tests + live verification gate before Commit 3.
3. **Commit 3 — Gimbal Tracking, Ballistic Coasting, Docs & Master Test Mission**
   - Gimbal tracking + blind ballistic coast/reacquire for `LaserSeeker` & `TVSeeker`
   - Base-game manual test mission `tests/manual/SPEAR-Seeker-04-Optical.ini` + `PHASE_4_MANUAL_TEST.md`
   - Update `SPEAR_VISION_AND_ARCHITECTURE.md` (add future `SPEAR.AI` pillar entry) and `docs/internal/Seeker/README.md`
   - Full offline test suite + build/deploy + PR (hold merge until manual QA sign-off).

## 5. Verified Ground-Truth Vanilla Findings

| File & Line | Finding |
|---|---|
| `LaserSeeker.cs:68` | `_mountObject.transform.TransformPoint(_mountObject.transform.localPosition)` double-applies `localPosition`; must use `GuidingDesignator.Value.SensorPosition`. |
| `LaserSeeker.cs:76` | `magnitude2 < _ap._seekerPassiveRange` breaks weapons authored with `SeekerPassiveRangeNm = 0` (`usn_cal_203mm_clgp`, `ger_cal_127mm_vulcano_glr_sal`, `usn_agm-65e`). |
| `SensorSystemLaserDesignator.cs:55–113` | `TryDesignateTargetWithLaser` checks range/FOV/night/horizon/raycast only — zero cloud, fog, rain, snow, or sea-spray extinction. |
| `SensorSystemLaserDesignator.cs:76` | `IsHoldingLaserGuardFor(target)` returns before checking FOV/night/horizon/raycast — our atmospheric extinction prefix still runs honestly for weather/overcast. |
| `SensorSystemLaserDesignator.cs:141` | `MarkRealLaserDesignation()` runs only on success; prefixing `HasLaserDesignationSucceeded` prevents fake laser marks through overcast. |
| `HighlightWithLaserTask.cs:53` | Reads `sensorSystemLaserDesignator._nightCapable` directly — overriding daylight-only pods in `LoadFromInI` makes UI reject night lasing with native `"CannotLaser"`. |
| `08_Laser_Designators.csv` | `59/59` designators have `NightCapable=True`. Historically daylight-only pods: `AN/AVQ-23` (Pave Spike), `ATLIS` (Thomson-CSF), `SU-25_Laser` (Klen-PS), `Kaira-23L` (Kaira-23). `AN/AVQ-26` (Pave Tack) and `AN/TVQ-2` (GLLD + AN/TAS-4) genuinely had thermal night sights. |
| `05_Laser_Seekers.csv` | `rn_starstreak`, `rn_starstreak_air`, `uk_starstreak` are actually laser beam-riders, not coded spot SALH. |
| `Projectile.cs:718`, `WeaponSystem.cs:2138` | `Bomb` and `Projectile` also use `LaserSeeker` / `findLaserDesignatorFromTaskForceLink`, not just `Missile`. |
| `WeaponSystemHardpoint.cs:735`, `WeaponSystem.cs:2175` | `PrepareLaserDesignator()` retries `CanLaserHitTarget()` every tick and sets `EngageState.LaserCantPaintTarget` without aborting. Failure counters must deduplicate per `(owner, target, reason)` transition, and `WeaponSystem.GetStatus()` must replace `Weapon_LaserCantPaintTarget` with the specific optical block reason. |
| `HighlightWithLaserTask.cs:53` | Manual `Designate with Laser` orders never call `CanLaserHitTarget()` — must prefix-check atmospheric/cloud/night blocking (while always allowing toggling OFF an existing designation). |
| `Order.cs:90–96`, `AttackTask.cs:18–67` | Player laser-guided attack orders (`AGM-123`, LGBs, CLGP) go through `AttackTask.OnExecute()`. Prefix-reject upfront when no active taskforce buddy designator paints `target` (checked via `findLaserDesignatorFromTaskForceLink(target)`) and every operable pod on `source` is cloud-blocked, day-only at night, or weather-blocked inside pod range — avoiding stuck `LevelAttack` / `MoveToEngagementPosition` orbits while leaving LOAL buddy-lasing and `_isLasedByTrigger` intact. |
| `TVSeeker.cs:47–197` | Vanilla `CalculateVisualRange` already applies clouds/rain/snow/fog/sunlight/NVL — never double-penalize them. `TvSeekerIsInRangePatch` & `TvSeekerSearchForTargetPatch` add only non-overlapping contrast (sky/sea/land, dusk/flat-overcast washout, forward sun glare, sea-spray haze), explicit overcast deck blocking, and honest monocular datalink error (`Bearing/Range/Alt`). Note `usn_agm-65b` activates at `TerminalApproachDist=5.0 nm` and `usn_walleye2` at `2.0 nm`. |
| `OpticalGimbalHelper.cs` | Both `LaserSeekerSearchForTargetPatch` and `TvSeekerSearchForTargetPatch` reuse `SeekerKinematicsMath.StepLookDirection` (`35°/s` Early TV, `55°/s` Modern EO, `40°/s` LGB/CLGP, `60°/s` SALH missile, `30°/s` beam-rider) and hold last echo during blind coast (`5.0 s` SALH/Modern EO, `3.5 s` Early TV, `2.0 s` beam-rider) without peeking at undetected `_potentialContacts` or `TargetObjectRef` ground truth. Clears `rec.Coasting` on expiry so diagnostics never stick on `COASTING`, and preserves last-seen TV telemetry while coasting with zero contacts. |
| `SensorSystem.cs` (`IsObjectInFOV`), `sensors.ini` | Vanilla authors `AN/AVQ-26` & `AN/AVQ-23` with `ViewArcs=360` and `PNS-24M-2` with `180`, allowing belly pods to shine through the wings/fuselage when banking away. `IsAirborneLaserPodMasked` checks `aircraft.transform.InverseTransformDirection(toTarget).y > sin(12°)` on airborne platforms (excluding mast-mounted ship pods, land units, and `_isLasedByTrigger`), feeding into `5.0 s` SALH coast without prematurely rejecting `AttackTask` orders (since pilots can level/bank back to unmask). |
