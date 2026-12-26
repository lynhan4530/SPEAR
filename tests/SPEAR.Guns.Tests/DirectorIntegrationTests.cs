using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using SPEAR.Guns;
using UniRx;

internal static partial class Program
{
    private static SensorSystemRadar MakeTestRadar(ObjectBase ship, string section, int channels = 1)
    {
        ship._hasControl = true;
        var r = Blank<SensorSystemRadar>();
        r._baseObject = ship;
        r._sectionName = section;
        r._type = SensorSystemRadar.RadarType.Targeting;
        r._targetChannels = channels;
        r._isTargetTrackingSystem = false;
        r._targetTrackingSystems = new List<SensorSystem>();
        r._associatedTargets = new List<ObjectBase>();
        r._associatedWeapons = new List<ObjectBase>();
        r._fcSolutionGainRate = 1.5f;
        r._fcTracksRounds = false;
        Set(r, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
        Set(r, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
        return r;
    }

    private static WeaponSystemCIWS MakeTestCiws(ObjectBase ship, string section, List<SensorSystem> sensors)
    {
        var c = Blank<WeaponSystemCIWS>();
        c._baseObject = ship;
        c._sectionName = section;
        c._vwp = Blank<WeaponParameters>();
        c._vwp._associatedSensors = sensors;
        Set(c, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
        Set(c, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
        return c;
    }

    private static WeaponSystemGun MakeTestGun(ObjectBase ship, string section, List<SensorSystem> sensors)
    {
        var g = Blank<WeaponSystemGun>();
        g._baseObject = ship;
        g._sectionName = section;
        g._vwp = Blank<WeaponParameters>();
        g._vwp._associatedSensors = sensors;
        Set(g, "_pendingSplashes", new List<UnityEngine.Vector2>());
        Set(g, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
        Set(g, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
        return g;
    }

    private static void DirectorFixture()
    {
        DirectorCoordinator.Clear();

        // 1. Safe release & launcher pre-launch protection (E01)
        {
            var ship = Blank<Vessel>();
            ship._obp = Blank<ObjectBaseParameters>();
            ship._obp._systems = new List<BaseSystem>();
            ship._obp._weaponSystems = new List<WeaponSystem>();

            var radar = MakeTestRadar(ship, "SensorSystem5", channels: 1);
            var target = Blank<Aircraft>();
            radar._preLaunchTargetObject = target;
            radar._associatedTargets.Add(target);
            var missile = Blank<Missile>();
            radar._associatedWeapons.Add(missile);

            var gun = MakeTestGun(ship, "WeaponSystem1", new List<SensorSystem> { radar });
            ship._obp._systems.Add(radar);
            ship._obp._systems.Add(gun);
            ship._obp._weaponSystems.Add(gun);

            // ClearPreLaunchIfOwned protects launcher pre-launch from gun/CIWS clears.
            DirectorCoordinator.ClearPreLaunchIfOwned(radar, null, gun);
            Check(ReferenceEquals(radar._preLaunchTargetObject, target), "gun cannot clear launcher pre-launch target");

            // Authoritative launcher clear still clears _preLaunchTargetObject.
            var launcher = Blank<WeaponSystemLauncher>();
            DirectorCoordinator.ClearPreLaunchIfOwned(radar, null, launcher);
            Check(radar._preLaunchTargetObject is null, "launcher clear remains authoritative");

            // Refused/unleased gun calling FreeSensors does not clear live missile.
            radar._preLaunchTargetObject = target;
            gun.FreeSensors();
            Check(radar._associatedWeapons.Count == 1 && ReferenceEquals(radar._preLaunchTargetObject, target),
                "unleased gun FreeSensors preserves live missile and pre-launch");

            // Orphan native target preserved on Save/Load restore.
            radar._associatedWeapons.Clear();
            radar._preLaunchTargetObject = null;
            DirectorCoordinator.OnSensorLoaded(radar);
            Check(radar._associatedTargets.Count == 1 && ReferenceEquals(radar._associatedTargets[0], target),
                "sensor load does not erase unattributed target");
        }

        // 2. Order-independent arbitration across two CIWS mounts sharing one single-channel radar (D02)
        //    plus fictional-director trap check & optical backup (D05)
        {
            void RunOrder(bool reverse)
            {
                DirectorCoordinator.Clear();
                var ship = Blank<Vessel>();
                ship._obp = Blank<ObjectBaseParameters>();
                ship._obp._systems = new List<BaseSystem>();
                ship._obp._weaponSystems = new List<WeaponSystem>();

                var radar = MakeTestRadar(ship, "SensorSystem5", channels: 1);
                var sensors = new List<SensorSystem> { radar };
                var ws4 = MakeTestCiws(ship, "WeaponSystem4", sensors);
                var ws5 = MakeTestCiws(ship, "WeaponSystem5", sensors);
                var targetA = Blank<Aircraft>();
                var targetB = Blank<Aircraft>();
                ws4._currentClosestTarget = targetA;
                ws5._currentClosestTarget = targetB;

                ship._obp._systems.Add(radar);
                if (reverse)
                {
                    ship._obp._systems.Add(ws5);
                    ship._obp._systems.Add(ws4);
                    ship._obp._weaponSystems.Add(ws5);
                    ship._obp._weaponSystems.Add(ws4);
                }
                else
                {
                    ship._obp._systems.Add(ws4);
                    ship._obp._systems.Add(ws5);
                    ship._obp._weaponSystems.Add(ws4);
                    ship._obp._weaponSystems.Add(ws5);
                }

                AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 100L);
                DirectorCoordinator.BeginShipStep(ship);
                if (reverse)
                {
                    DirectorCoordinator.BeforeCiwsFireAtTarget(ws5);
                    DirectorCoordinator.AfterCiwsUpdate(ws5);
                    DirectorCoordinator.BeforeCiwsFireAtTarget(ws4);
                    DirectorCoordinator.AfterCiwsUpdate(ws4);
                }
                else
                {
                    DirectorCoordinator.BeforeCiwsFireAtTarget(ws4);
                    DirectorCoordinator.AfterCiwsUpdate(ws4);
                    DirectorCoordinator.BeforeCiwsFireAtTarget(ws5);
                    DirectorCoordinator.AfterCiwsUpdate(ws5);
                }
                DirectorCoordinator.EndShipStep(ship);

                string orderLabel = reverse ? "reverse" : "forward";
                Check(DirectorCoordinator.CanSteerDirector(radar, ws4), orderLabel + ": WS4 wins canonical ownership");
                Check(!DirectorCoordinator.CanSteerDirector(radar, ws5), orderLabel + ": WS5 denied while WS4 holds A");

                // Verify fictional-director trap: busy radar MUST fall back to Manual (NOT Director!).
                var prevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.LiveFire);
                var fcDenied = DirectorCoordinator.ClassifyCiws(null, sensors, false, ws5, targetB);
                var fcWinner = DirectorCoordinator.ClassifyCiws(null, sensors, false, ws4, targetA);
                DirectorCoordinator.ExitCiwsScope(prevScope);
                Check(fcDenied._mode == FireControlMode.Manual, orderLabel + ": busy radar falls back to Manual");
                Check(fcWinner._mode == FireControlMode.Director, orderLabel + ": winner gets Director");

                // Optical backup still works when radar is busy.
                var optical = Blank<SensorSystemVisual>();
                optical._baseObject = ship;
                optical._fcSolutionGainRate = 1.1f;
                optical._fcTracksRounds = false;
                Set(optical, "<Inoperable>k__BackingField", new ReactiveProperty<bool>(false));
                Set(optical, "<IsOn>k__BackingField", new ReactiveProperty<bool>(true));
                var withOptical = new List<SensorSystem> { radar, optical };
                prevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.LiveFire);
                var fcOptical = DirectorCoordinator.ClassifyCiws(null, withOptical, false, ws5, targetB);
                DirectorCoordinator.ExitCiwsScope(prevScope);
                Check(fcOptical._mode == FireControlMode.Director && fcOptical._gain == 1.1f,
                    orderLabel + ": denied mount falls back to optical backup");

                // Self-contained mount (empty sensors, authored ClosedLoop) stays ClosedLoop.
                var phalanx = MakeTestCiws(ship, "WeaponSystem9", new List<SensorSystem>());
                var fcPhalanx = DirectorCoordinator.ClassifyCiws(FireControlMode.ClosedLoop, new List<SensorSystem>(), false, phalanx, targetA);
                Check(fcPhalanx._mode == FireControlMode.ClosedLoop, orderLabel + ": self-contained mount unaffected");

                // Releasing WS4 allows WS5 to recover on next tick.
                ws4._currentClosestTarget = null;
                DirectorCoordinator.ReleaseDirector(radar, ws4);
                AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 101L);
                DirectorCoordinator.BeginShipStep(ship);
                DirectorCoordinator.BeforeCiwsFireAtTarget(ws5);
                DirectorCoordinator.AfterCiwsUpdate(ws5);
                DirectorCoordinator.EndShipStep(ship);
                Check(DirectorCoordinator.CanSteerDirector(radar, ws5), orderLabel + ": WS5 recovers after WS4 releases");

                // Bug #2 regression: out-of-arc WS5 does NOT call BeforeCiwsFireAtTarget on tick 102 ->
                // AfterCiwsUpdate releases WS5's lease immediately so WS4 can acquire.
                ws4._currentClosestTarget = targetA;
                AccessTools.Property(typeof(GameTime), "simulationTick").SetValue(null, 102L);
                DirectorCoordinator.BeginShipStep(ship);
                DirectorCoordinator.AfterCiwsUpdate(ws5);
                DirectorCoordinator.BeforeCiwsFireAtTarget(ws4);
                DirectorCoordinator.AfterCiwsUpdate(ws4);
                DirectorCoordinator.EndShipStep(ship);
                Check(DirectorCoordinator.CanSteerDirector(radar, ws4) && !DirectorCoordinator.CanSteerDirector(radar, ws5),
                    orderLabel + ": out-of-arc CIWS releases lease so in-arc sibling acquires");
            }

            RunOrder(false);
            RunOrder(true);
        }

        // 3. Launch-time FC snapshot isolation across target switches
        {
            DirectorCoordinator.Clear();
            var ship = Blank<Vessel>();
            var radar = MakeTestRadar(ship, "SensorSystem14", channels: 1);
            var sensors = new List<SensorSystem> { radar };
            var ciws = MakeTestCiws(ship, "WeaponSystem10", sensors);
            var targetA = Blank<Aircraft>();
            var targetB = Blank<Aircraft>();
            var flightA = new CiwsFlight();

            // Simulate target A firing with Director (gain 1.5).
            ciws._currentClosestTarget = targetA;
            DirectorCoordinator.BeforeCiwsFireAtTarget(ciws);
            var prevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.LiveFire);
            var fcA = DirectorCoordinator.ClassifyCiws(null, sensors, false, ciws, targetA);
            DirectorCoordinator.ExitCiwsScope(prevScope);
            Check(fcA._mode == FireControlMode.Director && fcA._gain == 1.5f, "target A fires with Director");
            DirectorCoordinator.CopyBurstFcToFlight(ciws, targetA, flightA);

            // Switch to target B which is denied (Manual), verify flightA retains Director snapshot.
            var flightB = new CiwsFlight();
            prevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.LiveFire);
            var fcB = DirectorCoordinator.ClassifyCiws(null, sensors, false, ciws, targetB);
            DirectorCoordinator.ExitCiwsScope(prevScope);
            Check(fcB._mode == FireControlMode.Manual, "target B denied while A holds lease");
            DirectorCoordinator.CopyBurstFcToFlight(ciws, targetB, flightB);

            Check(flightA.HasLaunchFc && flightA.LaunchFcMode == (int)FireControlMode.Director && flightA.LaunchFcGain == 1.5f,
                "flightA retains Director FC snapshot after target B switch");
            Check(flightB.HasLaunchFc && flightB.LaunchFcMode == (int)FireControlMode.Manual,
                "flightB records its own Manual FC snapshot");
        }

        // 4. Conventional gun target change & clean-data release (E02)
        {
            DirectorCoordinator.Clear();
            var ship = Blank<Vessel>();
            ship._obp = Blank<ObjectBaseParameters>();
            ship._obp._systems = new List<BaseSystem>();
            ship._obp._weaponSystems = new List<WeaponSystem>();

            var radar = MakeTestRadar(ship, "SensorSystem13", channels: 1);
            var sensors = new List<SensorSystem> { radar };
            var gun = MakeTestGun(ship, "WeaponSystem8", sensors);
            var targetA = Blank<Aircraft>();
            var targetB = Blank<Aircraft>();
            gun._executingEngageTask = true;
            gun._targetObject = targetA;
            ship._obp._systems.Add(radar);
            ship._obp._systems.Add(gun);
            ship._obp._weaponSystems.Add(gun);

            // Verify transpiled activatePreLaunchGuidance is installed and invoke real detoured GetFireControlSensor + CleanData.
            Check(Harmony.GetPatchInfo(AccessTools.Method(typeof(WeaponSystemGun), nameof(WeaponSystemGun.activatePreLaunchGuidance)))
                .Transpilers.Any(t => t.owner == "com.spear.seapower.guns"),
                "WeaponSystemGun.activatePreLaunchGuidance transpiler installed");
            DirectorCoordinator.ActivateGunDirectors(gun, targetA);
            gun._sensorPreLaunchAligned = true;
            Check(gun._sensorPreLaunchAligned && ReferenceEquals(gun.GetFireControlSensor(), radar),
                "detoured GetFireControlSensor resolves leased radar for target A");

            // Bug #1 regression: Tick-1 OnGunTargetChanged while _targetObject == targetA MUST keep
            // the freshly claimed radar lease and _sensorPreLaunchAligned intact.
            Set(gun, "_solution", 0.5f);
            DirectorCoordinator.OnGunTargetChanged(gun);
            Check(gun._sensorPreLaunchAligned && ReferenceEquals(gun.GetFireControlSensor(), radar),
                "tick-1 OnGunTargetChanged preserves freshly acquired lease for same target");
            Check((float)AccessTools.Field(typeof(WeaponSystemGun), "_solution").GetValue(gun) == 0f,
                "tick-1 OnGunTargetChanged still resets stale solution");

            // Switching target releases old lease and clears _sensorPreLaunchAligned immediately.
            gun._targetObject = targetB;
            Set(gun, "_solution", 0.9f);
            DirectorCoordinator.OnGunTargetChanged(gun);
            Check(!gun._sensorPreLaunchAligned && (float)AccessTools.Field(typeof(WeaponSystemGun), "_solution").GetValue(gun) == 0f,
                "gun target switch resets pre-launch alignment and stale solution");
            Check(gun.GetFireControlSensor() is null, "old lease released on target change");

            // Sensor disable clears leases cleanly.
            DirectorCoordinator.ActivateGunDirectors(gun, targetB);
            DirectorCoordinator.OnSensorDisabled(radar);
            Check(gun.GetFireControlSensor() is null, "disabled sensor clears gun lease");

            // Detoured CleanData releases and resets gun state cleanly.
            radar._associatedTargets.Clear();
            DirectorCoordinator.ActivateGunDirectors(gun, targetB);
            gun.CleanData();
            Check(gun.GetFireControlSensor() is null, "detoured CleanData releases lease");

            // Auto-enable spin-up regression: gun1 claims while radar is warming up (_wasSetOn = true,
            // IsOn = false); gun2 joining the same target during spin-up MUST NOT wipe gun1's lease,
            // and radar._isGuiding / _targetObject MUST be set immediately on auto-enable.
            var gun2 = MakeTestGun(ship, "WeaponSystem9", sensors);
            ship._obp._systems.Add(gun2);
            ship._obp._weaponSystems.Add(gun2);
            radar._associatedTargets.Clear();
            radar._isGuiding = false;
            radar._targetObject = null;
            radar.IsOn.Value = true;
            gun._targetObject = targetA;
            gun._executingEngageTask = true;
            gun2._targetObject = targetA;
            gun2._executingEngageTask = true;
            DirectorCoordinator.ActivateGunDirectors(gun, targetA);
            radar.IsOn.Value = false;
            radar._wasSetOn = true;
            DirectorCoordinator.BeginShipStep(ship);
            DirectorCoordinator.EndShipStep(ship);
            Check(gun.GetFireControlSensor() is null, "warming-up radar does not grant accuracy prematurely");
            // Simulate gun2 activating on the same target while radar is still warming up.
            radar.IsOn.Value = true; // bypass Unity Enable() cctor in offline fixture
            radar._wasSetOn = true;
            DirectorCoordinator.ActivateGunDirectors(gun2, targetA);
            Check(ReferenceEquals(gun.GetFireControlSensor(), radar) && ReferenceEquals(gun2.GetFireControlSensor(), radar),
                "both guns retain lease after radar finishes spin-up");
            Check(radar._isGuiding && ReferenceEquals(radar._targetObject, targetA),
                "auto-enabled radar sets _isGuiding and _targetObject cleanly");
        }

        DirectorCoordinator.Clear();
    }
}
