using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.Guns
{
    internal enum CiwsResolveScope
    {
        None = 0,
        LiveFire = 1,
        ArrivalsOnly = 2,
        LiveBeginEngagement = 3
    }

    internal sealed class DirectorRecord
    {
        internal readonly DirectorLease Lease = new();
        internal readonly List<WeaponSystem> Consumers = new(4);
        internal int CachedSystemCount = -1;
        internal bool Classified;
        internal bool IsSingleTargetManaged;
        internal Func<int, object?>? NativeTargetAt;
        internal Func<object, bool>? TargetUsedByNativeWeapon;
        internal SensorSystem? Sensor;

        internal void Bind(SensorSystem sensor)
        {
            if (ReferenceEquals(Sensor, sensor))
                return;
            Sensor = sensor;
            NativeTargetAt = index =>
            {
                var list = Sensor?._associatedTargets;
                if (list == null || index < 0 || index >= list.Count)
                    return null;
                return list[index];
            };
            TargetUsedByNativeWeapon = target =>
            {
                var weapons = Sensor?._associatedWeapons;
                if (weapons == null || target == null)
                    return false;
                for (int i = 0; i < weapons.Count; i++)
                {
                    if (weapons[i] is WeaponBase wb)
                    {
                        var intended = wb.CurrentIntendedTargetObject;
                        if (ReferenceEquals(intended, target) ||
                            (intended is null && ReferenceEquals(wb._initialSetTargetObject, target)))
                            return true;
                    }
                }
                return false;
            };
        }
    }

    internal sealed class ShipDirectorTracker
    {
        internal readonly List<SensorSystemRadar> SharedRadars = new(4);
        internal readonly List<WeaponSystem> ManagedMounts = new(8);
        internal bool[] Visited = new bool[8];
        internal int CachedSystemCount = -1;
        internal long CurrentTick = -1;
        internal bool HasManagedRadars;
        internal bool InFixedStep;

        internal void EnsureVisitedCapacity(int count)
        {
            if (Visited.Length < count)
                Visited = new bool[count * 2];
        }

        internal void ResetVisited()
        {
            for (int i = 0; i < ManagedMounts.Count; i++)
                Visited[i] = false;
        }

        internal int IndexOfMount(WeaponSystem mount)
        {
            for (int i = 0; i < ManagedMounts.Count; i++)
            {
                if (ReferenceEquals(ManagedMounts[i], mount))
                    return i;
            }
            return -1;
        }
    }

    internal sealed class CiwsDirectorState
    {
        internal ObjectBase? SnapshotTarget;
        internal double SnapshotClock;
        internal bool HasSnapshot;
        internal FireControlClass SnapshotFc;
        internal long LastRequestTick = -1;

        internal void ClearSnapshot()
        {
            SnapshotTarget = null;
            SnapshotClock = 0;
            HasSnapshot = false;
            SnapshotFc = default;
            LastRequestTick = -1;
        }
    }

    internal sealed class GunDirectorState
    {
        internal readonly GunSplashLedger Splashes = new(64);
        internal bool HasDeferredDirectorRequest;
        internal ObjectBase? LastTrackedTarget;

        internal void Reset()
        {
            Splashes.Clear();
            HasDeferredDirectorRequest = false;
            LastTrackedTarget = null;
        }
    }

    /// <summary>
    /// Coordinates safe director release, single-target director leasing, read-only preview
    /// classification, and gun splash/solution attribution across Guns and CIWS.
    /// Zero fleet polling, zero per-tick allocations, no CIWS writes into _associatedTargets.
    /// </summary>
    internal static class DirectorCoordinator
    {
        private static ConditionalWeakTable<SensorSystem, DirectorRecord> _directors = new();
        private static ConditionalWeakTable<ObjectBase, ShipDirectorTracker> _ships = new();
        private static ConditionalWeakTable<WeaponSystemCIWS, CiwsDirectorState> _ciwsStates = new();
        private static ConditionalWeakTable<WeaponSystemGun, GunDirectorState> _gunStates = new();

        private static CiwsResolveScope _ciwsResolveScope;
        private static ObjectBase? _gunPreviewTarget;
        private static WeaponSystemCIWS? _activeBurstCiws;
        private static ObjectBase? _activeBurstTarget;

        // Cached private field accessors (bound once at startup).
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> CiwsClock =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, double>("_roundsOnTargetTime");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> CiwsBurstTarget =
            AccessTools.FieldRefAccess<WeaponSystemCIWS, ObjectBase>("_burstTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemGun, List<Vector2>> GunPendingSplashes =
            AccessTools.FieldRefAccess<WeaponSystemGun, List<Vector2>>("_pendingSplashes");
        private static readonly AccessTools.FieldRef<WeaponSystemGun, ObjectBase> GunPreviousTarget =
            AccessTools.FieldRefAccess<WeaponSystemGun, ObjectBase>("_previousTargetObject");
        private static readonly AccessTools.FieldRef<WeaponSystemGun, float> GunSolution =
            AccessTools.FieldRefAccess<WeaponSystemGun, float>("_solution");
        private static readonly AccessTools.FieldRef<WeaponSystemGun, float> GunPrevHeading =
            AccessTools.FieldRefAccess<WeaponSystemGun, float>("_prevTargetHeading");
        private static readonly AccessTools.FieldRef<WeaponSystemGun, float> GunPrevSpeed =
            AccessTools.FieldRefAccess<WeaponSystemGun, float>("_prevTargetVelocityInKnots");
        private static readonly AccessTools.FieldRef<WeaponSystemGun, bool> GunFirstCheckDone =
            AccessTools.FieldRefAccess<WeaponSystemGun, bool>("_firstCheckDone");
        private static readonly AccessTools.FieldRef<SensorSystem, bool> SensorFirstCheckDone =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_firstCheckDone");
        private static readonly AccessTools.FieldRef<SensorSystem, bool> SensorRequestDisable =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestDisable");

        internal static void VerifyBindings()
        {
            _ = CiwsClock;
            _ = CiwsBurstTarget;
            _ = GunPendingSplashes;
            _ = GunPreviousTarget;
            _ = GunSolution;
            _ = GunPrevHeading;
            _ = GunPrevSpeed;
            _ = GunFirstCheckDone;
            _ = SensorFirstCheckDone;
            _ = SensorRequestDisable;
        }

        internal static void Clear()
        {
            _directors = new();
            _ships = new();
            _ciwsStates = new();
            _gunStates = new();
            _ciwsResolveScope = CiwsResolveScope.None;
            _gunPreviewTarget = null;
            _activeBurstCiws = null;
            _activeBurstTarget = null;
        }

        internal static void EnterCiwsBurst(
            WeaponSystemCIWS ciws,
            ObjectBase? target,
            out WeaponSystemCIWS? prevCiws,
            out ObjectBase? prevTarget)
        {
            prevCiws = _activeBurstCiws;
            prevTarget = _activeBurstTarget;
            _activeBurstCiws = ciws;
            _activeBurstTarget = target;
        }

        internal static void ExitCiwsBurst(WeaponSystemCIWS? prevCiws, ObjectBase? prevTarget)
        {
            _activeBurstCiws = prevCiws;
            _activeBurstTarget = prevTarget;
        }

        internal static bool TryClassifyActiveCiws(
            FireControlMode? authored,
            List<SensorSystem>? sensors,
            bool ignoreDamage,
            out FireControlClass result)
        {
            if (ignoreDamage || _activeBurstCiws is null || sensors == null)
            {
                result = default;
                return false;
            }
            result = ClassifyCiws(authored, sensors, ignoreDamage: false, _activeBurstCiws, _activeBurstTarget);
            return true;
        }

        internal static CiwsResolveScope EnterCiwsScope(CiwsResolveScope scope)
        {
            var prev = _ciwsResolveScope;
            _ciwsResolveScope = scope;
            return prev;
        }

        internal static void ExitCiwsScope(CiwsResolveScope prev) => _ciwsResolveScope = prev;

        internal static ObjectBase? GetActiveBurstTarget(WeaponSystemCIWS ciws)
        {
            var detached = CiwsMountState.Detached(ciws);
            if (detached != null && detached.Target is ObjectBase dt)
                return dt;
            return CiwsBurstTarget(ciws);
        }

        internal static ObjectBase? EnterGunPreview(ObjectBase? target)
        {
            var prev = _gunPreviewTarget;
            _gunPreviewTarget = target;
            return prev;
        }

        internal static void ExitGunPreview(ObjectBase? prev) => _gunPreviewTarget = prev;

        internal static bool IsManagedSingleTargetDirector(SensorSystem? sensor)
        {
            if (!(sensor is SensorSystemRadar radar))
                return false;
            return radar._type == SensorSystemRadar.RadarType.Targeting &&
                radar._targetChannels == 1 &&
                !radar._isTargetTrackingSystem &&
                (radar._targetTrackingSystems == null || radar._targetTrackingSystems.Count == 0);
        }

        private static bool IsSensorUsable(SensorSystem? sensor) =>
            sensor is not null && !sensor.Inoperable.Value && !sensor.IsDestroyed && sensor.IsOn.Value &&
            sensor.CanProduceContacts;

        private static bool IsSensorAliveAndOn(SensorSystem? sensor) =>
            sensor is not null && !sensor.Inoperable.Value && !sensor.IsDestroyed && sensor.IsOn.Value;

        private static bool IsSensorUsableOrWarming(SensorSystem? sensor) =>
            sensor is not null && !sensor.Inoperable.Value && !sensor.IsDestroyed &&
            (sensor.IsOn.Value || sensor._wasSetOn) && !SensorRequestDisable(sensor);

        private static bool IsMountOperational(WeaponSystem? mount)
        {
            if (mount == null || mount.Inoperable.Value || mount.IsDestroyed)
                return false;
            if (mount is WeaponSystemCIWS ciws)
            {
                bool diving = ciws._baseObject is Submarine sub && sub._divingInProgress;
                return !ciws._isOffline && !ciws._isEmpty && !ciws._isReloading && !diving;
            }
            return true;
        }

        private static bool HasLiveNativeWeapons(SensorSystem sensor)
        {
            var weapons = sensor._associatedWeapons;
            return weapons != null && weapons.Count > 0;
        }

        private static int NativeTargetCount(SensorSystem sensor) =>
            sensor._associatedTargets != null ? sensor._associatedTargets.Count : 0;

        private static bool ContainsRef<T>(List<T>? list, T item) where T : class
        {
            if (list == null)
                return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], item))
                    return true;
            }
            return false;
        }

        private static bool HasOtherLauncherPreLaunch(SensorSystem sensor, ObjectBase? target)
        {
            var owner = sensor._baseObject;
            var systems = owner?._obp?._weaponSystems;
            if (systems == null || target is null)
                return false;
            for (int i = 0; i < systems.Count; i++)
            {
                var ws = systems[i];
                if (ws is null || ws is WeaponSystemGun || ws is WeaponSystemCIWS)
                    continue;
                if (!ws._executingEngageTask)
                    continue;
                if (!ReferenceEquals(ws._targetObject, target))
                    continue;
                var assoc = ws._vwp?._associatedSensors;
                if (ContainsRef(assoc, sensor))
                    return true;
            }
            return false;
        }

        private static DirectorRecord GetOrCreateDirector(SensorSystem sensor)
        {
            if (!_directors.TryGetValue(sensor, out var record))
            {
                record = new DirectorRecord();
                _directors.Add(sensor, record);
            }
            record.Bind(sensor);
            bool managed = IsManagedSingleTargetDirector(sensor);
            if (!record.Classified || record.IsSingleTargetManaged != managed)
            {
                record.Classified = true;
                record.IsSingleTargetManaged = managed;
                record.Lease.IsSingleTargetManaged = managed;
            }
            return record;
        }

        private static ShipDirectorTracker GetOrRefreshShip(ObjectBase unit)
        {
            if (!_ships.TryGetValue(unit, out var tracker))
            {
                tracker = new ShipDirectorTracker();
                _ships.Add(unit, tracker);
            }

            var systems = unit._obp?._systems;
            int count = systems != null ? systems.Count : 0;
            if (tracker.CachedSystemCount == count)
                return tracker;

            tracker.CachedSystemCount = count;
            tracker.SharedRadars.Clear();
            tracker.ManagedMounts.Clear();
            tracker.HasManagedRadars = false;

            var weapons = unit._obp?._weaponSystems;
            if (weapons == null)
                return tracker;

            for (int w = 0; w < weapons.Count; w++)
            {
                var ws = weapons[w];
                if (!(ws is WeaponSystemGun) && !(ws is WeaponSystemCIWS))
                    continue;
                var assoc = ws._vwp?._associatedSensors;
                if (assoc == null)
                    continue;
                for (int s = 0; s < assoc.Count; s++)
                {
                    if (!(assoc[s] is SensorSystemRadar radar) || !IsManagedSingleTargetDirector(radar))
                        continue;

                    var rec = GetOrCreateDirector(radar);
                    if (rec.CachedSystemCount != count)
                    {
                        rec.CachedSystemCount = count;
                        rec.Consumers.Clear();
                    }
                    if (!rec.Consumers.Contains(ws))
                        rec.Consumers.Add(ws);
                    if (rec.Consumers.Count >= 2 && !tracker.SharedRadars.Contains(radar))
                        tracker.SharedRadars.Add(radar);
                }
            }

            // Add EVERY consumer on each shared radar (including Consumers[0]!).
            for (int r = 0; r < tracker.SharedRadars.Count; r++)
            {
                var rec = GetOrCreateDirector(tracker.SharedRadars[r]);
                for (int c = 0; c < rec.Consumers.Count; c++)
                {
                    var consumer = rec.Consumers[c];
                    if (!tracker.ManagedMounts.Contains(consumer))
                        tracker.ManagedMounts.Add(consumer);
                }
            }

            tracker.HasManagedRadars = tracker.SharedRadars.Count > 0;
            tracker.EnsureVisitedCapacity(tracker.ManagedMounts.Count);
            return tracker;
        }

        private static bool HasUnvisitedOperationalSibling(SensorSystem sensor, WeaponSystem requester)
        {
            var owner = sensor._baseObject;
            if (owner is null || !_ships.TryGetValue(owner, out var tracker) || !tracker.HasManagedRadars)
                return false;
            // Only defer during ObjectBase.OnFixedUpdate for CIWS siblings; guns update in OnUpdate().
            if (!tracker.InFixedStep || !(requester is WeaponSystemCIWS))
                return false;
            var rec = GetOrCreateDirector(sensor);
            for (int i = 0; i < rec.Consumers.Count; i++)
            {
                var sibling = rec.Consumers[i];
                if (!(sibling is WeaponSystemCIWS) || ReferenceEquals(sibling, requester))
                    continue;
                if (!IsMountOperational(sibling))
                    continue;
                int idx = tracker.IndexOfMount(sibling);
                if (idx >= 0 && !tracker.Visited[idx])
                    return true;
            }
            return false;
        }

        private static bool HasConventionalGunLease(DirectorRecord rec)
        {
            for (int i = 0; i < rec.Lease.ActiveCount; i++)
            {
                rec.Lease.GetLeaseSnapshot(i, out _, out _, out bool isGun);
                if (isGun)
                    return true;
            }
            return false;
        }

        private static void ExpireStaleLeases(SensorSystem sensor, DirectorRecord rec)
        {
            for (int i = rec.Lease.ActiveCount - 1; i >= 0; i--)
            {
                rec.Lease.GetLeaseSnapshot(i, out var consumerObj, out var targetObj, out bool isGun);
                bool stale = false;
                if (!(consumerObj is WeaponSystem ws))
                {
                    stale = true;
                }
                else if (!IsMountOperational(ws))
                {
                    stale = true;
                }
                else if (isGun)
                {
                    stale = !ws._executingEngageTask || !ReferenceEquals(ws._targetObject, targetObj);
                }
                else if (ws is WeaponSystemCIWS ciws)
                {
                    // Preserve active CIWS lease during normal inter-burst pause while target stays current.
                    stale = !ReferenceEquals(ciws._currentClosestTarget, targetObj);
                }

                if (stale)
                    ApplyRelease(sensor, rec, consumerObj, expectedGeneration: 0);
            }
        }

        private static void ApplyRelease(SensorSystem sensor, DirectorRecord rec, object consumer, int expectedGeneration)
        {
            var outcome = rec.Lease.Release(
                consumer,
                expectedGeneration,
                HasLiveNativeWeapons(sensor),
                sensor._preLaunchTargetObject,
                NativeTargetCount(sensor),
                rec.NativeTargetAt,
                rec.TargetUsedByNativeWeapon);

            if (!outcome.WasLeased)
                return;

            if (outcome.RemoveNativeTarget && outcome.NativeTargetToRemove is ObjectBase removeTarget)
            {
                if (!HasOtherLauncherPreLaunch(sensor, removeTarget) && sensor._associatedTargets != null)
                {
                    for (int i = sensor._associatedTargets.Count - 1; i >= 0; i--)
                    {
                        if (ReferenceEquals(sensor._associatedTargets[i], removeTarget))
                            sensor._associatedTargets.RemoveAt(i);
                    }
                }
            }

            if (outcome.SafeToClearGuiding)
            {
                sensor.ClearGuiding();
                return;
            }

            if (outcome.HasSurvivingUsers && outcome.ResetSolutionOnSwitch && outcome.SurvivingTarget is ObjectBase nextTarget)
            {
                if (!HasLiveNativeWeapons(sensor) && sensor._preLaunchTargetObject == null)
                {
                    sensor._targetObject = nextTarget;
                    sensor._solution = 0f;
                    SensorFirstCheckDone(sensor) = false;
                }
            }
        }

        private static void ResolveRadarPending(SensorSystemRadar radar)
        {
            var rec = GetOrCreateDirector(radar);
            if (!rec.Lease.HasPendingIntents)
                return;

            bool usable = IsSensorUsable(radar);
            if (!rec.Lease.ResolvePending(
                    usable,
                    HasLiveNativeWeapons(radar),
                    radar._preLaunchTargetObject,
                    NativeTargetCount(radar),
                    rec.NativeTargetAt,
                    out var winningTarget))
                return;

            if (winningTarget is not ObjectBase target)
                return;

            // If a conventional gun won the arbitration, attach its native target entry now.
            for (int i = 0; i < rec.Lease.ActiveCount; i++)
            {
                rec.Lease.GetLeaseSnapshot(i, out var consumerObj, out var t, out bool isGun);
                if (!isGun || !ReferenceEquals(t, target) || !(consumerObj is WeaponSystemGun gun))
                    continue;
                ApplyGunClaimToSensor(gun, radar, rec, target);
            }
        }

        internal static void BeginShipStep(ObjectBase unit)
        {
            if (unit is null || unit._obp == null)
                return;
            var tracker = GetOrRefreshShip(unit);
            if (!tracker.HasManagedRadars)
                return;

            long tick = GameTime.simulationTick;
            tracker.CurrentTick = tick;
            tracker.InFixedStep = true;
            tracker.ResetVisited();

            for (int i = 0; i < tracker.SharedRadars.Count; i++)
            {
                var radar = tracker.SharedRadars[i];
                if (radar is null)
                    continue;
                var rec = GetOrCreateDirector(radar);
                bool usable = IsSensorUsable(radar) || (HasConventionalGunLease(rec) && IsSensorUsableOrWarming(radar));
                rec.Lease.ReconcileNative(
                    usable,
                    HasLiveNativeWeapons(radar),
                    radar._preLaunchTargetObject,
                    NativeTargetCount(radar),
                    rec.NativeTargetAt);
                ExpireStaleLeases(radar, rec);
            }
        }

        internal static void EndShipStep(ObjectBase unit)
        {
            if (unit is null || !_ships.TryGetValue(unit, out var tracker) || !tracker.HasManagedRadars)
                return;

            tracker.InFixedStep = false;
            for (int i = 0; i < tracker.SharedRadars.Count; i++)
            {
                var radar = tracker.SharedRadars[i];
                if (radar is not null)
                    ResolveRadarPending(radar);
            }
        }

        private static void MarkMountVisited(WeaponSystem mount)
        {
            var owner = mount._baseObject;
            if (owner is null || !_ships.TryGetValue(owner, out var tracker) || !tracker.HasManagedRadars)
                return;
            int idx = tracker.IndexOfMount(mount);
            if (idx < 0)
                return;
            tracker.Visited[idx] = true;
        }

        internal static void BeforeCiwsFireAtTarget(WeaponSystemCIWS ciws)
        {
            if (ciws is null || ciws._vwp?._associatedSensors == null)
                return;
            if (!_ciwsStates.TryGetValue(ciws, out var ciwsState))
            {
                ciwsState = new CiwsDirectorState();
                _ciwsStates.Add(ciws, ciwsState);
            }
            ciwsState.LastRequestTick = GameTime.simulationTick;
            var target = ciws._currentClosestTarget;
            var sensors = ciws._vwp._associatedSensors;
            var key = new DirectorConsumerKey(ciws._sectionName);
            bool operational = IsMountOperational(ciws);

            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!IsManagedSingleTargetDirector(sensor))
                    continue;
                var rec = GetOrCreateDirector(sensor);
                if (!operational || target is null)
                {
                    ApplyRelease(sensor, rec, ciws, 0);
                    continue;
                }

                bool usable = IsSensorUsable(sensor);
                rec.Lease.ReconcileNative(
                    usable,
                    HasLiveNativeWeapons(sensor),
                    sensor._preLaunchTargetObject,
                    NativeTargetCount(sensor),
                    rec.NativeTargetAt);

                bool waitSibling = HasUnvisitedOperationalSibling(sensor, ciws);
                rec.Lease.Request(
                    ciws,
                    key,
                    target,
                    isConventionalGun: false,
                    usable,
                    HasLiveNativeWeapons(sensor),
                    sensor._preLaunchTargetObject,
                    NativeTargetCount(sensor),
                    rec.NativeTargetAt,
                    waitSibling);
            }
        }

        internal static void AfterCiwsUpdate(WeaponSystemCIWS ciws)
        {
            if (ciws is null)
                return;
            MarkMountVisited(ciws);
            bool requestedThisTick = _ciwsStates.TryGetValue(ciws, out var ciwsState) &&
                ciwsState.LastRequestTick == GameTime.simulationTick;
            if (requestedThisTick && ciws._currentClosestTarget is not null && IsMountOperational(ciws))
                return;
            var sensors = ciws._vwp?._associatedSensors;
            if (sensors == null)
                return;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor != null && _directors.TryGetValue(sensor, out var rec) && rec.Lease.IsLeasedBy(ciws))
                    ApplyRelease(sensor, rec, ciws, 0);
            }
        }

        internal static bool CanSteerDirector(SensorSystemRadar? radar, WeaponSystemCIWS ciws)
        {
            if (radar is null || radar.Inoperable.Value || radar.IsDestroyed || !radar.IsOn.Value)
                return false;
            if (!IsManagedSingleTargetDirector(radar))
                return true;
            if (!_directors.TryGetValue(radar, out var rec))
                return false;
            return rec.Lease.CanWriteDirector(ciws, GameTime.simulationTick, radar.CanProduceContacts);
        }

        internal static FireControlClass ClassifyCiws(
            FireControlMode? authored,
            List<SensorSystem>? sensors,
            bool ignoreDamage,
            WeaponSystemCIWS ciws,
            ObjectBase? target)
        {
            if (ignoreDamage || sensors == null || ciws is null)
                return FireControl.Classify(authored, sensors, ignoreDamage);

            // Detached/delayed arrivals MUST NOT acquire a channel or borrow a newer target's radar.
            var detached = CiwsMountState.Detached(ciws);
            if (detached != null && detached.HasLaunchFc)
                return UnpackFc(detached.LaunchFcMode, detached.LaunchFcGain, detached.LaunchFcSpotFactor);

            if (_ciwsResolveScope == CiwsResolveScope.ArrivalsOnly)
            {
                if (_ciwsStates.TryGetValue(ciws, out var st) && st.HasSnapshot &&
                    ReferenceEquals(st.SnapshotTarget, target) &&
                    st.SnapshotClock == CiwsClock(ciws))
                    return st.SnapshotFc;
                return ClassifyWithFilter(authored, sensors, ciws, target, readOnly: false);
            }

            bool isPreview = _ciwsResolveScope == CiwsResolveScope.None;
            var fc = ClassifyWithFilter(authored, sensors, ciws, target, readOnly: isPreview);

            if (_ciwsResolveScope == CiwsResolveScope.LiveFire && target is not null)
            {
                if (!_ciwsStates.TryGetValue(ciws, out var st))
                {
                    st = new CiwsDirectorState();
                    _ciwsStates.Add(ciws, st);
                }
                st.SnapshotTarget = target;
                st.SnapshotClock = CiwsClock(ciws);
                st.HasSnapshot = true;
                st.SnapshotFc = fc;
            }

            return fc;
        }

        internal static void CopyBurstFcToFlight(WeaponSystemCIWS? ciws, ObjectBase? target, CiwsFlight? flight)
        {
            if (ciws is null || target is null || flight is null)
                return;
            if (!_ciwsStates.TryGetValue(ciws, out var st) || !st.HasSnapshot)
                return;
            if (!ReferenceEquals(st.SnapshotTarget, target))
                return;
            flight.HasLaunchFc = true;
            flight.LaunchFcMode = (int)st.SnapshotFc._mode;
            flight.LaunchFcGain = st.SnapshotFc._gain;
            flight.LaunchFcSpotFactor = st.SnapshotFc._spotFactor;
        }

        private static FireControlClass UnpackFc(int mode, float gain, float spot)
        {
            var fc = default(FireControlClass);
            fc._mode = (FireControlMode)mode;
            fc._gain = gain;
            fc._spotFactor = spot;
            return fc;
        }

        private static FireControlClass ClassifyWithFilter(
            FireControlMode? authored,
            List<SensorSystem> sensors,
            WeaponSystemCIWS ciws,
            ObjectBase? target,
            bool readOnly)
        {
            // CRITICAL: Preserve HasAuthoredDirector on the UNFILTERED list so a busy radar
            // falls back to Manual (or a valid optical backup), never a fictional integral Director!
            bool hasAuthored = FireControl.HasAuthoredDirector(sensors);
            SensorSystem? best = null;
            bool bestIsRadar = false;

            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!IsSensorUsable(sensor))
                    continue;

                if (IsManagedSingleTargetDirector(sensor))
                {
                    var rec = GetOrCreateDirector(sensor);
                    bool allowed = readOnly
                        ? rec.Lease.CanAssistReadOnly(
                            ciws, target, sensorUsable: true,
                            HasLiveNativeWeapons(sensor),
                            sensor._preLaunchTargetObject,
                            NativeTargetCount(sensor),
                            rec.NativeTargetAt)
                        : rec.Lease.HasActiveGrant(ciws, target, sensorUsable: true);
                    if (!allowed)
                        continue;
                }

                sensor.ResolveFireControlProfile();
                bool isRadar = sensor is SensorSystemRadar;
                if (best is null || FireControlProfile.IsBetterDirector(isRadar, sensor._fcSolutionGainRate, bestIsRadar, best._fcSolutionGainRate))
                {
                    best = sensor;
                    bestIsRadar = isRadar;
                }
            }

            FireControlMode mode = authored.HasValue
                ? authored.Value
                : (best is not null ? (best._fcTracksRounds ? FireControlMode.ClosedLoop : FireControlMode.Director) : FireControlMode.Director);

            if (hasAuthored)
            {
                if (best is null)
                    mode = FireControlMode.Manual;
                else if (mode == FireControlMode.ClosedLoop && !best._fcTracksRounds)
                    mode = FireControlMode.Director;
            }

            FireControlClass result = default;
            result._mode = mode;
            result._gain = best is not null
                ? best._fcSolutionGainRate
                : (mode == FireControlMode.Manual ? Globals._gunLocalControlGainRate : 1f);
            if (result._gain <= 0.01f)
                result._gain = 1f;
            result._spotFactor = mode == FireControlMode.Manual ? FireControl.DarknessErrorFactor(best) : 1f;
            return result;
        }

        internal static void ClearPreLaunchIfOwned(SensorSystemRadar? radar, ObjectBase? value, WeaponSystem consumer)
        {
            if (radar is null)
                return;
            // Guns and CIWS never write _preLaunchTargetObject; leave launcher/hardpoint pre-launch intact.
            if (consumer is WeaponSystemGun || consumer is WeaponSystemCIWS)
            {
                if (value is not null)
                    radar._preLaunchTargetObject = value;
                return;
            }
            radar._preLaunchTargetObject = value;
        }

        internal static void ReleaseDirector(SensorSystem? sensor, WeaponSystem consumer)
        {
            if (sensor is null)
                return;
            if (!(consumer is WeaponSystemGun) && !(consumer is WeaponSystemCIWS))
            {
                sensor.ClearGuiding();
                return;
            }

            if (_directors.TryGetValue(sensor, out var rec))
            {
                // Refused request or repeated return-to-rest cleanup: no active lease => NO-OP.
                if (rec.Lease.IsLeasedBy(consumer))
                    ApplyRelease(sensor, rec, consumer, expectedGeneration: 0);
                return;
            }

            // Untracked non-managed sensor: only clear if no live weapon, pre-launch, or sibling owns it.
            if (HasLiveNativeWeapons(sensor) || sensor._preLaunchTargetObject is not null)
                return;
            if (NativeTargetCount(sensor) > 0)
                return;
            sensor.ClearGuiding();
        }

        private static GunDirectorState GetOrCreateGunState(WeaponSystemGun gun)
        {
            if (!_gunStates.TryGetValue(gun, out var state))
            {
                state = new GunDirectorState();
                _gunStates.Add(gun, state);
            }
            return state;
        }

        private static bool ApplyGunClaimToSensor(WeaponSystemGun gun, SensorSystem sensor, DirectorRecord rec, ObjectBase target)
        {
            if (!sensor.IsOn.Value)
                sensor.Enable(allowMessage: false, turnOffAfterEngage: true);

            bool wasPresent = ContainsRef(sensor._associatedTargets, target);
            bool added = (wasPresent && rec.IsSingleTargetManaged && (sensor.IsOn.Value || sensor._wasSetOn))
                || sensor.TryToAddTarget(target);
            if (!added)
            {
                ApplyRelease(sensor, rec, gun, expectedGeneration: 0);
                return false;
            }

            bool nowPresent = ContainsRef(sensor._associatedTargets, target);
            rec.Lease.MarkInsertedNativeTarget(gun, !wasPresent && nowPresent);

            if (!HasLiveNativeWeapons(sensor) &&
                (!rec.IsSingleTargetManaged || rec.Lease.CanWriteDirector(gun, GameTime.simulationTick, IsSensorUsableOrWarming(sensor))))
            {
                sensor._isGuiding = true;
                sensor._restPositionReached = false;
                sensor._targetObject = target;
                sensor._currentShootingMode = gun._currentShootingMode;
            }
            return true;
        }

        internal static void ActivateGunDirectors(WeaponSystemGun gun, ObjectBase? target)
        {
            if (gun is null || gun._vwp?._associatedSensors == null)
                return;
            var gunState = GetOrCreateGunState(gun);
            gunState.HasDeferredDirectorRequest = false;
            if (target is null)
                return;

            var key = new DirectorConsumerKey(gun._sectionName);
            var sensors = gun._vwp._associatedSensors;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor is null || sensor.Inoperable.Value || sensor.IsDestroyed)
                    continue;

                var rec = GetOrCreateDirector(sensor);
                if (rec.IsSingleTargetManaged)
                {
                    bool usable = !sensor.Inoperable.Value && !sensor.IsDestroyed;
                    // Preserve an existing gun lease while the director is spinning up from auto-enable.
                    bool reconcileUsable = IsSensorUsable(sensor) || (HasConventionalGunLease(rec) && IsSensorUsableOrWarming(sensor));
                    rec.Lease.ReconcileNative(
                        reconcileUsable,
                        HasLiveNativeWeapons(sensor),
                        sensor._preLaunchTargetObject,
                        NativeTargetCount(sensor),
                        rec.NativeTargetAt);

                    bool waitSibling = HasUnvisitedOperationalSibling(sensor, gun);
                    bool granted = rec.Lease.Request(
                        gun,
                        key,
                        target,
                        isConventionalGun: true,
                        usable,
                        HasLiveNativeWeapons(sensor),
                        sensor._preLaunchTargetObject,
                        NativeTargetCount(sensor),
                        rec.NativeTargetAt,
                        waitSibling);

                    if (!granted || !ApplyGunClaimToSensor(gun, sensor, rec, target))
                        gunState.HasDeferredDirectorRequest = true;
                }
                else
                {
                    // Multi-channel / delegated / optical director: preserve native capacity while
                    // recording provenance so safe release protects continuing users.
                    if (!sensor.IsOn.Value)
                        sensor.Enable(allowMessage: false, turnOffAfterEngage: true);

                    bool wasPresent = ContainsRef(sensor._associatedTargets, target);
                    if (sensor.TryToAddTarget(target))
                    {
                        bool nowPresent = ContainsRef(sensor._associatedTargets, target);
                        rec.Lease.Request(
                            gun,
                            key,
                            target,
                            isConventionalGun: true,
                            sensorUsable: true,
                            hasLiveWeapons: false,
                            preLaunchTarget: null,
                            nativeTargetCount: 0,
                            nativeTargetAt: null,
                            hasUnvisitedOperationalSibling: false);
                        rec.Lease.MarkInsertedNativeTarget(gun, !wasPresent && nowPresent);

                        if (!HasLiveNativeWeapons(sensor) &&
                            (sensor._targetObject == null || ReferenceEquals(sensor._targetObject, target) ||
                            NativeTargetCount(sensor) <= 1))
                        {
                            sensor._isGuiding = true;
                            sensor._restPositionReached = false;
                            sensor._targetObject = target;
                            sensor._currentShootingMode = gun._currentShootingMode;
                        }
                    }
                }
            }
        }

        internal static void AfterGunUpdate(WeaponSystemGun gun)
        {
            if (gun is null)
                return;
            MarkMountVisited(gun);
            if (!gun._executingEngageTask || gun._targetObject == null || !gun._sensorPreLaunchAligned)
                return;
            if (!_gunStates.TryGetValue(gun, out var gunState) || !gunState.HasDeferredDirectorRequest)
                return;

            var target = gun._targetObject;
            var sensors = gun._vwp?._associatedSensors;
            if (sensors == null)
                return;

            var key = new DirectorConsumerKey(gun._sectionName);
            bool stillDeferred = false;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor is null || sensor.Inoperable.Value || sensor.IsDestroyed)
                    continue;
                if (!IsManagedSingleTargetDirector(sensor))
                    continue;
                var rec = GetOrCreateDirector(sensor);
                bool reconcileUsable = IsSensorUsable(sensor) || (HasConventionalGunLease(rec) && IsSensorUsableOrWarming(sensor));
                rec.Lease.ReconcileNative(
                    reconcileUsable,
                    HasLiveNativeWeapons(sensor),
                    sensor._preLaunchTargetObject,
                    NativeTargetCount(sensor),
                    rec.NativeTargetAt);
                if (rec.Lease.HasActiveGrant(gun, target, sensorUsable: true))
                    continue;

                bool granted = rec.Lease.Request(
                    gun,
                    key,
                    target,
                    isConventionalGun: true,
                    sensorUsable: true,
                    HasLiveNativeWeapons(sensor),
                    sensor._preLaunchTargetObject,
                    NativeTargetCount(sensor),
                    rec.NativeTargetAt,
                    hasUnvisitedOperationalSibling: false);
                if (!granted || !ApplyGunClaimToSensor(gun, sensor, rec, target))
                    stillDeferred = true;
            }
            gunState.HasDeferredDirectorRequest = stillDeferred;
        }

        internal static void OnGunCleanData(WeaponSystemGun gun)
        {
            if (gun is null)
                return;
            if (_gunStates.TryGetValue(gun, out var state))
                state.Reset();
        }

        internal static void OnGunTargetChanged(WeaponSystemGun gun)
        {
            if (gun is null)
                return;
            var state = GetOrCreateGunState(gun);
            state.Splashes.BumpGeneration();
            state.LastTrackedTarget = gun._targetObject;
            GunSolution(gun) = 0f;
            GunFirstCheckDone(gun) = false;
            bool releasedStale = false;
            var sensors = gun._vwp?._associatedSensors;
            if (sensors != null)
            {
                for (int i = 0; i < sensors.Count; i++)
                {
                    var sensor = sensors[i];
                    if (sensor != null && _directors.TryGetValue(sensor, out var rec) &&
                        rec.Lease.TryGetLeaseTarget(gun, out var leasedTarget) &&
                        !ReferenceEquals(leasedTarget, gun._targetObject))
                    {
                        ApplyRelease(sensor, rec, gun, expectedGeneration: 0);
                        releasedStale = true;
                    }
                }
            }
            if (releasedStale)
            {
                gun._sensorPreLaunchAligned = false;
                state.HasDeferredDirectorRequest = false;
            }
        }

        internal static void RecordGunSplash(WeaponSystemGun gun)
        {
            if (gun is null)
                return;
            var state = GetOrCreateGunState(gun);
            var director = ResolveGunDirector(gun);
            bool roundTracking = GetGunRoundTrackingSensor(gun) != null;
            state.Splashes.Enqueue(gun._targetObject, director, roundTracking);
        }

        internal static void ProcessGunSplash(WeaponSystemGun gun)
        {
            var splashes = GunPendingSplashes(gun);
            if (splashes == null || splashes.Count == 0)
                return;

            var splash = splashes[0];
            splashes.RemoveAt(0);

            var state = GetOrCreateGunState(gun);
            if (!state.Splashes.TryDequeueValid(gun._targetObject, out var origDirectorObj, out bool origRoundTracking))
                return;

            var origDirector = origDirectorObj as SensorSystem;
            bool directorStillValid = origDirector != null && IsSensorAliveAndOn(origDirector) &&
                DoesGunHaveSensorSupport(gun, origDirector, gun._targetObject, readOnly: false);

            bool roundTracking = origRoundTracking && directorStillValid && origDirector!._fcTracksRounds;
            bool canVisualObserve = GunFireControlModel.CanObserveFallOfShot(
                Singleton<DynamicSky>.Instance != null ? Singleton<DynamicSky>.Instance.getSunlightIntensity() : 1f,
                anyRadarAssociated: false);

            if (!roundTracking && !directorStillValid && !canVisualObserve)
                return;

            float quality = GunFireControlModel.SpotQuality(splash.y * 67.200066f, roundTracking);
            float bonus = Utils.RandomFloat(0.1f, 0.15f) * quality;

            if (directorStillValid && origDirector is not null && ReferenceEquals(origDirector._targetObject, gun._targetObject))
            {
                origDirector._solution += bonus;
                if (origDirector._solution > 1f)
                    origDirector._solution = 1f;
            }
            else if (directorStillValid || canVisualObserve)
            {
                float sol = GunSolution(gun) + bonus;
                GunSolution(gun) = sol > 1f ? 1f : sol;
            }
        }

        internal static void RefreshGunNavalSolution(WeaponSystemGun gun)
        {
            var sensors = gun._vwp?._associatedSensors;
            var target = gun._targetObject;
            float bestSolution = 0f;
            bool foundSupporting = false;

            if (sensors != null && target != null)
            {
                for (int i = 0; i < sensors.Count; i++)
                {
                    var sensor = sensors[i];
                    if (!IsSensorAliveAndOn(sensor))
                        continue;
                    if (!DoesGunHaveSensorSupport(gun, sensor, target, readOnly: false))
                        continue;
                    if (!ReferenceEquals(sensor._targetObject, target))
                        continue;
                    foundSupporting = true;
                    if (sensor._solution > bestSolution)
                        bestSolution = sensor._solution;
                }
            }

            if (foundSupporting)
            {
                GunSolution(gun) = bestSolution;
                return;
            }

            float crewMult = gun._baseObject?._crew != null ? gun._baseObject._crew._fcSolutionRateMultiplier : 1f;
            SensorUtils.BuildSolution(
                ref GunSolution(gun),
                ref GunPrevHeading(gun),
                ref GunPrevSpeed(gun),
                ref GunFirstCheckDone(gun),
                target,
                gun._mountObject,
                crewMult);
        }

        private static bool DoesGunHaveSensorSupport(WeaponSystemGun gun, SensorSystem sensor, ObjectBase? target, bool readOnly)
        {
            if (target is null)
                return false;
            if (!IsManagedSingleTargetDirector(sensor))
                return true;
            var rec = GetOrCreateDirector(sensor);
            return readOnly
                ? rec.Lease.CanAssistReadOnly(
                    gun, target, sensorUsable: true,
                    HasLiveNativeWeapons(sensor),
                    sensor._preLaunchTargetObject,
                    NativeTargetCount(sensor),
                    rec.NativeTargetAt)
                : rec.Lease.HasActiveGrant(gun, target, sensorUsable: true);
        }

        internal static SensorSystem? ResolveGunDirector(WeaponSystemGun? gun)
        {
            var sensors = gun?._vwp?._associatedSensors;
            if (gun is null || sensors == null)
                return null;
            bool readOnly = _gunPreviewTarget is not null;
            var target = readOnly ? _gunPreviewTarget : gun._targetObject;

            SensorSystem? best = null;
            bool bestIsRadar = false;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!IsSensorUsable(sensor))
                    continue;
                if (IsManagedSingleTargetDirector(sensor) && !DoesGunHaveSensorSupport(gun, sensor, target, readOnly))
                    continue;
                sensor.ResolveFireControlProfile();
                bool isRadar = sensor is SensorSystemRadar;
                if (best is null || FireControlProfile.IsBetterDirector(isRadar, sensor._fcSolutionGainRate, bestIsRadar, best._fcSolutionGainRate))
                {
                    best = sensor;
                    bestIsRadar = isRadar;
                }
            }
            return best;
        }

        internal static SensorSystem? GetGunRoundTrackingSensor(WeaponSystemGun? gun)
        {
            var sensors = gun?._vwp?._associatedSensors;
            if (gun is null || sensors == null)
                return null;
            bool readOnly = _gunPreviewTarget is not null;
            var target = readOnly ? _gunPreviewTarget : gun._targetObject;

            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!IsSensorAliveAndOn(sensor))
                    continue;
                if (IsManagedSingleTargetDirector(sensor) && !DoesGunHaveSensorSupport(gun, sensor, target, readOnly))
                    continue;
                sensor.ResolveFireControlProfile();
                if (sensor._fcTracksRounds)
                    return sensor;
            }
            return null;
        }

        internal static bool CanGunObserveFallOfShot(WeaponSystemGun? gun)
        {
            float sun = Singleton<DynamicSky>.Instance != null ? Singleton<DynamicSky>.Instance.getSunlightIntensity() : 1f;
            if (GunFireControlModel.CanObserveFallOfShot(sun, anyRadarAssociated: false))
                return true;
            var sensors = gun?._vwp?._associatedSensors;
            if (gun == null || sensors == null)
                return false;
            bool readOnly = _gunPreviewTarget != null;
            var target = readOnly ? _gunPreviewTarget : gun._targetObject;

            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor is SensorSystemRadar && IsSensorAliveAndOn(sensor) &&
                    DoesGunHaveSensorSupport(gun, sensor, target, readOnly))
                    return true;
            }
            return false;
        }

        internal static void OnMissileReleased(SensorSystem? sensor)
        {
            if (sensor is null || !_directors.TryGetValue(sensor, out var rec))
                return;

            bool usable = IsSensorAliveAndOn(sensor);
            rec.Lease.ReconcileNative(
                usable && sensor.CanProduceContacts,
                HasLiveNativeWeapons(sensor),
                sensor._preLaunchTargetObject,
                NativeTargetCount(sensor),
                rec.NativeTargetAt);

            if (!usable)
                return;

            // If a surviving gun is still engaged on its leased target, restore its native entry
            // without recreating any departed missile or guidance state.
            for (int i = 0; i < rec.Lease.ActiveCount; i++)
            {
                rec.Lease.GetLeaseSnapshot(i, out var consumerObj, out var targetObj, out bool isGun);
                if (!isGun || !(consumerObj is WeaponSystemGun gun) || !(targetObj is ObjectBase target))
                    continue;
                if (!gun._executingEngageTask || !ReferenceEquals(gun._targetObject, target) || !IsMountOperational(gun))
                    continue;

                bool wasPresent = ContainsRef(sensor._associatedTargets, target);
                if (sensor.TryToAddTarget(target))
                {
                    bool nowPresent = ContainsRef(sensor._associatedTargets, target);
                    rec.Lease.MarkInsertedNativeTarget(gun, !wasPresent && nowPresent);
                    if (!HasLiveNativeWeapons(sensor))
                    {
                        sensor._isGuiding = true;
                        sensor._restPositionReached = false;
                        sensor._targetObject = target;
                        sensor._currentShootingMode = gun._currentShootingMode;
                    }
                }
            }
        }

        internal static void OnSensorDisabled(SensorSystem? sensor)
        {
            if (sensor is null)
                return;
            if (_directors.TryGetValue(sensor, out var rec))
                rec.Lease.Clear();
        }

        internal static void OnSensorLoaded(SensorSystem? sensor)
        {
            if (sensor is null)
                return;
            // Discard stale prior-mission leases. Never adopt or erase unattributed loaded native entries.
            if (_directors.TryGetValue(sensor, out var rec))
                rec.Lease.Clear();
        }

        internal static void OnWeaponLoaded(WeaponSystem? weapon)
        {
            if (weapon == null)
                return;
            if (weapon is WeaponSystemCIWS ciws && _ciwsStates.TryGetValue(ciws, out var st))
                st.ClearSnapshot();
            if (weapon is WeaponSystemGun gun && _gunStates.TryGetValue(gun, out var gst))
                gst.Reset();
        }
    }
}
