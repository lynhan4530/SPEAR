#nullable disable
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.CIC
{
    /// <summary>
    /// Pre-computes per-ship and per-farm VLS launch pacing profiles once at ship spawn
    /// and enforces a shared stopwatch at active VLS launch time with zero idle cost and 0 B GC.
    /// </summary>
    internal static class VlsLaunchPacingRuntime
    {
        private const int FlatScanThreshold = 16;
        private const float VerticalForwardUpDotMin = 0.90f;
        private const double ReadyTieEpsilonSec = 0.01;

        private struct LauncherSlot
        {
            public WeaponSystemLauncher Launcher;
            public VlsLauncherProfile Profile;
        }

        private sealed class ShipVlsState
        {
            public double LastShipLaunchTime = double.NegativeInfinity;
            public double LastFwdFarmLaunchTime = double.NegativeInfinity;
            public double LastAftFarmLaunchTime = double.NegativeInfinity;
            public LauncherSlot[] Slots;
            public Dictionary<WeaponSystemLauncher, int> IndexByLauncher;

            public bool TryGetProfile(WeaponSystemLauncher launcher, out VlsLauncherProfile profile)
            {
                LauncherSlot[] slots = Slots;
                if (slots == null || slots.Length == 0)
                {
                    profile = default;
                    return false;
                }

                if (IndexByLauncher != null)
                {
                    if (IndexByLauncher.TryGetValue(launcher, out int idx))
                    {
                        profile = slots[idx].Profile;
                        return true;
                    }

                    profile = default;
                    return false;
                }

                for (int i = 0; i < slots.Length; i++)
                {
                    if (ReferenceEquals(slots[i].Launcher, launcher))
                    {
                        profile = slots[i].Profile;
                        return true;
                    }
                }

                profile = default;
                return false;
            }

            public double GetFarmLastLaunchTime(VlsFarmZone zone) =>
                zone == VlsFarmZone.Forward ? LastFwdFarmLaunchTime : LastAftFarmLaunchTime;

            public void StampLaunch(VlsFarmZone zone, double now)
            {
                LastShipLaunchTime = now;
                if (zone == VlsFarmZone.Forward)
                    LastFwdFarmLaunchTime = now;
                else
                    LastAftFarmLaunchTime = now;
            }

            public void ResetTimers()
            {
                LastShipLaunchTime = double.NegativeInfinity;
                LastFwdFarmLaunchTime = double.NegativeInfinity;
                LastAftFarmLaunchTime = double.NegativeInfinity;
            }
        }

        private static readonly Dictionary<int, ShipVlsState> Ships = new Dictionary<int, ShipVlsState>(64);

        internal static void RegisterVessel(Vessel vessel, VesselParameters vesselParameters)
        {
            if (!CicPlugin.IsActive || vessel == null)
                return;

            int shipId = vessel.GetInstanceID();
            ObjectBaseParameters obp = vesselParameters != null ? (ObjectBaseParameters)vesselParameters : vessel._obp;
            List<WeaponSystemLauncher> launchers = obp?._launcherWeapons;
            if (launchers == null || launchers.Count == 0)
            {
                Ships.Remove(shipId);
                return;
            }

            Transform root = vesselParameters != null && vesselParameters._rootGameObject != null
                ? vesselParameters._rootGameObject.transform
                : (vessel.VP != null && vessel.VP._rootGameObject != null
                    ? vessel.VP._rootGameObject.transform
                    : vessel.transform);

            // First pass: identify managed VLS launchers and detect whether ship has both Fwd & Aft farms.
            List<WeaponSystemLauncher> matchedLaunchers = null;
            List<VlsLauncherSpec> matchedSpecs = null;
            bool hasFwd = false;
            bool hasAft = false;

            for (int i = 0; i < launchers.Count; i++)
            {
                WeaponSystemLauncher wsl = launchers[i];
                if (wsl == null || wsl._vwp == null)
                    continue;

                VlsLauncherSpec spec = BuildSpec(vessel, root, wsl);
                VlsCadenceClass cadence = VlsLaunchPacingMath.ClassifyCadence(in spec);
                if (cadence == VlsCadenceClass.None)
                    continue;

                VlsFarmZone zone = VlsLaunchPacingMath.ClassifyFarmZone(spec.LocalZ, spec.FarmHint);
                if (zone == VlsFarmZone.Forward)
                    hasFwd = true;
                else
                    hasAft = true;

                if (matchedLaunchers == null)
                {
                    matchedLaunchers = new List<WeaponSystemLauncher>(8);
                    matchedSpecs = new List<VlsLauncherSpec>(8);
                }

                matchedLaunchers.Add(wsl);
                matchedSpecs.Add(spec);
            }

            if (matchedLaunchers == null || matchedLaunchers.Count == 0)
            {
                Ships.Remove(shipId);
                return;
            }

            bool hasMultipleFarms = hasFwd && hasAft;
            int count = matchedLaunchers.Count;
            var slots = new LauncherSlot[count];
            Dictionary<WeaponSystemLauncher, int> indexMap = count > FlatScanThreshold
                ? new Dictionary<WeaponSystemLauncher, int>(count)
                : null;

            for (int i = 0; i < count; i++)
            {
                WeaponSystemLauncher wsl = matchedLaunchers[i];
                VlsLauncherSpec spec = matchedSpecs[i];
                VlsLauncherProfile profile = VlsLaunchPacingMath.ComputeProfile(in spec, hasMultipleFarms);

                if (profile.NormalizedFireRatePerMinute > 0 && wsl._vwp != null)
                    wsl._vwp._fireRatePerMinute = profile.NormalizedFireRatePerMinute;

                slots[i] = new LauncherSlot { Launcher = wsl, Profile = profile };
                if (indexMap != null)
                    indexMap[wsl] = i;
            }

            Ships[shipId] = new ShipVlsState
            {
                Slots = slots,
                IndexByLauncher = indexMap
            };
        }

        /// <summary>
        /// Active-launch gate called from WeaponSystemLauncher.OnUpdate immediately after
        /// setting EngageState.SharedLaunchDelay. Idle launchers never execute this path.
        /// </summary>
        internal static bool ShouldDelayLaunch(WeaponSystemLauncher launcher)
        {
            if (!CicPlugin.IsActive || launcher == null || launcher._weaponType != WeaponSystem.WeaponType.Missile)
                return false;

            WeaponParameters vwp = launcher._vwp;
            if (vwp == null || vwp._isMountRotatable)
                return false;

            ObjectBase host = launcher._baseObject;
            if (host == null || !Ships.TryGetValue(host.GetInstanceID(), out ShipVlsState state))
                return false;

            if (!state.TryGetProfile(launcher, out VlsLauncherProfile profile))
                return false;

            double now = GameTime.missionElapsedTime;
            double farmLast = state.GetFarmLastLaunchTime(profile.FarmZone);
            return VlsLaunchPacingMath.ShouldDelayLaunch(now, state.LastShipLaunchTime, farmLast, in profile);
        }

        /// <summary>
        /// Stamps the ship-wide and farm stopwatches immediately when a managed VLS launcher
        /// completes an actual missile launch.
        /// </summary>
        internal static void RecordLaunch(WeaponSystemLauncher launcher)
        {
            if (!CicPlugin.IsActive || launcher == null || launcher._weaponType != WeaponSystem.WeaponType.Missile)
                return;

            ObjectBase host = launcher._baseObject;
            if (host == null || !Ships.TryGetValue(host.GetInstanceID(), out ShipVlsState state))
                return;

            if (!state.TryGetProfile(launcher, out VlsLauncherProfile profile))
                return;

            double now = GameTime.missionElapsedTime;
            if (double.IsNaN(now) || double.IsInfinity(now))
                return;

            state.StampLaunch(profile.FarmZone, now);
        }

        /// <summary>
        /// When multiple VLS launchers can fire the requested ammo, promotes the idle VLS launcher
        /// with the earliest next-ready launch time into the first idle VLS slot so multi-farm and
        /// multi-module ships naturally stagger instead of queuing repeatedly on module index 0.
        /// Zero allocations.
        /// </summary>
        internal static void PrioritizeReadyVlsLauncher(ObjectBase host, List<WeaponSystem> candidates)
        {
            if (!CicPlugin.IsActive || host == null || candidates == null || candidates.Count <= 1)
                return;

            if (!Ships.TryGetValue(host.GetInstanceID(), out ShipVlsState state))
                return;

            double now = GameTime.missionElapsedTime;
            if (double.IsNaN(now) || double.IsInfinity(now))
                return;

            int firstIdleVlsIdx = -1;
            double firstIdleReady = double.PositiveInfinity;
            int bestIdx = -1;
            double bestReady = double.PositiveInfinity;

            for (int i = 0; i < candidates.Count; i++)
            {
                if (!(candidates[i] is WeaponSystemLauncher wsl))
                    continue;

                if (wsl._isOffline || wsl._executingEngageTask || wsl._isReloading)
                    continue;

                if (wsl.Inoperable != null && wsl.Inoperable.Value)
                    continue;

                if (!state.TryGetProfile(wsl, out VlsLauncherProfile profile))
                    continue;

                int fireRate = wsl._vwp != null ? wsl._vwp._fireRatePerMinute : 0;
                double farmLast = state.GetFarmLastLaunchTime(profile.FarmZone);
                double ready = VlsLaunchPacingMath.ComputeEarliestReadyTime(
                    now,
                    wsl._lastLaunchTime,
                    fireRate,
                    state.LastShipLaunchTime,
                    farmLast,
                    in profile);

                if (firstIdleVlsIdx < 0)
                {
                    firstIdleVlsIdx = i;
                    firstIdleReady = ready;
                    bestIdx = i;
                    bestReady = ready;
                }
                else if (ready + ReadyTieEpsilonSec < bestReady)
                {
                    bestIdx = i;
                    bestReady = ready;
                }
            }

            if (firstIdleVlsIdx >= 0 && bestIdx > firstIdleVlsIdx && bestReady + ReadyTieEpsilonSec < firstIdleReady)
            {
                WeaponSystem tmp = candidates[firstIdleVlsIdx];
                candidates[firstIdleVlsIdx] = candidates[bestIdx];
                candidates[bestIdx] = tmp;
            }
        }

        internal static void OnObjectDestroyed(ObjectBase obj)
        {
            if (obj == null)
                return;

            Ships.Remove(obj.GetInstanceID());
        }

        internal static void OnUnitStateLoaded(ObjectBase obj)
        {
            if (obj == null)
                return;

            if (Ships.TryGetValue(obj.GetInstanceID(), out ShipVlsState state))
                state.ResetTimers();
        }

        internal static void Reset()
        {
            Ships.Clear();
        }

        private static VlsLauncherSpec BuildSpec(Vessel vessel, Transform root, WeaponSystemLauncher wsl)
        {
            WeaponParameters vwp = wsl._vwp;
            string sysName = !string.IsNullOrEmpty(vwp._systemName) ? vwp._systemName : wsl._systemName;
            string moduleName = !string.IsNullOrEmpty(vwp._moduleName) ? vwp._moduleName : wsl._moduleName;
            int containerCount = wsl._containers != null ? wsl._containers.Count : 0;

            float authoredSli = 0f;
            if (!string.IsNullOrEmpty(sysName) &&
                vessel._sharedLaunchIntervals != null &&
                vessel._sharedLaunchIntervals.TryGetValue(sysName, out float sli))
            {
                authoredSli = sli;
            }

            ComputeGeometry(root, wsl, out float localZ, out bool isVertical);
            string farmHint = ResolveFarmHint(wsl);

            return new VlsLauncherSpec(
                isSurfaceVessel: true,
                isMissileLauncher: wsl._weaponType == WeaponSystem.WeaponType.Missile,
                isMountRotatable: vwp._isMountRotatable,
                areContainersRotatable: vwp._areContainersRotatable,
                moduleName: moduleName,
                systemName: sysName,
                containerCount: containerCount,
                localZ: localZ,
                isVerticallyOriented: isVertical,
                authoredFireRatePerMinute: vwp._fireRatePerMinute,
                authoredSharedLaunchIntervalSec: authoredSli,
                farmHint: farmHint);
        }

        private static void ComputeGeometry(Transform root, WeaponSystemLauncher wsl, out float localZ, out bool isVertical)
        {
            localZ = 0f;
            isVertical = false;
            if (root == null)
                return;

            List<WeaponContainer> containers = wsl._containers;
            if (containers != null && containers.Count > 0)
            {
                float zSum = 0f;
                int zCount = 0;
                int verticalCount = 0;
                for (int i = 0; i < containers.Count; i++)
                {
                    GameObject gunObj = containers[i]?._gunObject;
                    if (gunObj == null)
                        continue;

                    Transform t = gunObj.transform;
                    Vector3 localPos = root.InverseTransformPoint(t.position);
                    if (!float.IsNaN(localPos.z) && !float.IsInfinity(localPos.z))
                    {
                        zSum += localPos.z;
                        zCount++;
                    }

                    Vector3 localFwd = root.InverseTransformDirection(t.forward);
                    if (Vector3.Dot(localFwd.normalized, Vector3.up) >= VerticalForwardUpDotMin)
                        verticalCount++;
                }

                if (zCount > 0)
                {
                    localZ = zSum / zCount;
                    isVertical = verticalCount * 2 >= zCount;
                    return;
                }
            }

            WeaponParameters vwp = wsl._vwp;
            GameObject fallbackObj = vwp._containerBaseObject != null ? vwp._containerBaseObject : vwp._mountObject;
            if (fallbackObj != null)
            {
                Vector3 localPos = root.InverseTransformPoint(fallbackObj.transform.position);
                if (!float.IsNaN(localPos.z) && !float.IsInfinity(localPos.z))
                    localZ = localPos.z;
            }
        }

        private static string ResolveFarmHint(WeaponSystemLauncher wsl)
        {
            if (wsl._colliderNames != null && wsl._colliderNames.Count > 0 && !string.IsNullOrEmpty(wsl._colliderNames[0]))
                return wsl._colliderNames[0];

            WeaponParameters vwp = wsl._vwp;
            if (vwp?._containerBaseObject != null && !string.IsNullOrEmpty(vwp._containerBaseObject.name))
                return vwp._containerBaseObject.name;

            return wsl._sectionName;
        }
    }
}
