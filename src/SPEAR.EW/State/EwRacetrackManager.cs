#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal sealed class RacetrackGroupConfig
    {
        public int GroupKey;
        public bool EnabledAtLastWaypoint;
        public RacetrackSizePreset Preset = EwConfig.DefaultRacetrackPreset;
        public RacetrackPattern Pattern = EwConfig.DefaultRacetrackPattern;
        public bool StaggerAltitude;
        public bool EcoLoiter;
        public RacetrackAnchorMode AnchorMode = RacetrackAnchorMode.FixedMapPoint;
        public int FollowCarrierId;
        public RacetrackFleetStation FollowStation = RacetrackFleetStation.Ahead;
        public float FollowDistanceNm = 25.0f;
        public float StandoffRangeNm = 60.0f;
        public bool IsStandoffAnchored;
        public Vector3 FollowCustomOffsetUnity;
        public RacetrackOrientationMode OrientationMode = RacetrackOrientationMode.Auto;
        public GeoPosition AimPointGeo;
        public bool HasAimPoint;
        public float ManualAxisDeg;

        public bool HasLiveCenter;
        public Vector3 CenterUnity;
        public Vector3 LastAppliedCenterUnity;
        public float AnchorAltitudeUnity;
        public float AxisX = 1f;
        public float AxisZ;
        public float ColdNormalX;
        public float ColdNormalZ = -1f;
        public RacetrackCornerPoints Corners;
        public bool IsGroupActiveInRacetrack;
        public int ActiveSlotCount;
    }

    internal sealed class AircraftRacetrackRuntime
    {
        public int UnitId;
        public int GroupKey;
        public bool IsInRacetrack;
        public bool IsInOrbitState;
        public bool OrbitCw = true;
        public int CornerIndex;
        public int NextCornerToAppend;
        public float SlotAltitudeUnity;
        public float BaseAltitudeUnity;
        public bool HasBaseAltitude;
        public int SavedTelegraph = -1;
        public int PairedLeaderId;
        public bool IsPairedWingman;
        public bool SavedUnitActsIndependently;
        public bool ModifiedUnitActsIndependently;
        public float LastGeoUpdateTime;
        public float LastSpeedCheckTime;
    }

    internal struct FollowTetherRenderData
    {
        public Vector3 CarrierPosUnity;
        public Vector3 AnchorPosUnity;
        public RacetrackFleetStation Station;
    }

    internal struct RacetrackOverlaySummary
    {
        public string LeaderName;
        public int MemberCount;
        public int SlotCount;
        public RacetrackSizePreset Preset;
        public RacetrackPattern Pattern;
        public RacetrackAnchorMode AnchorMode;
        public RacetrackFleetStation FollowStation;
        public bool StaggerAlt;
        public bool IsActive;
    }

    internal static class EwRacetrackManager
    {
        public const string WaypointTagPrefix = "EwRT_";

        private static readonly string[] CornerWaypointNames =
        {
            "EwRT_WP1",
            "EwRT_WP2",
            "EwRT_WP3",
            "EwRT_WP4"
        };

        internal static bool _isIssuingRacetrackWaypoint;

        private static readonly Dictionary<int, RacetrackGroupConfig> _groupConfigs =
            new Dictionary<int, RacetrackGroupConfig>(64);

        private static readonly Dictionary<int, AircraftRacetrackRuntime> _runtimes =
            new Dictionary<int, AircraftRacetrackRuntime>(128);

        private static readonly List<Aircraft> _scratchMembers = new List<Aircraft>(16);
        private static readonly List<int> _scratchKeysToRemove = new List<int>(16);

        public static RacetrackMapPickMode ActiveMapPickMode { get; private set; }
        public static bool IsAwaitingMapClick => ActiveMapPickMode != RacetrackMapPickMode.None;
        public static bool IsAwaitingAimPointClick => IsAwaitingMapClick;
        public static int AimPointGroupKey { get; private set; }

        internal static void ResetMission()
        {
            ActiveMapPickMode = RacetrackMapPickMode.None;
            AimPointGroupKey = 0;
            _groupConfigs.Clear();
            _runtimes.Clear();
            _scratchMembers.Clear();
            _scratchKeysToRemove.Clear();
        }

        public static int GetGroupKey(Aircraft ac)
        {
            if (ac == null)
                return 0;

            if (ac.Formation != null)
            {
                int h = ac.Formation.GetHashCode() & 0x7FFFFFFF;
                return h == 0 ? -1 : -h;
            }

            return ac.UniqueID;
        }

        public static bool IsEwAutoRacetrackEligible(Aircraft ac)
        {
            if (ac == null || ac.IsDestroyed)
                return false;

            if (ac.HasRole(ObjectBaseParameters.UnitRoles.EW))
                return true;

            var ecms = ac._obp?._ecmSystems;
            if (ecms == null)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && !e.IsDestroyed && e._ecm?._ep != null)
                {
                    var ep = e._ecm._ep;
                    if ((ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal) &&
                        ep._maxRange * RacetrackAndShotCallerMath.UnityToNmi >= 40f)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static RacetrackGroupConfig GetOrCreateConfig(Aircraft ac)
        {
            int key = GetGroupKey(ac);
            if (key == 0)
                return null;

            if (!_groupConfigs.TryGetValue(key, out RacetrackGroupConfig cfg))
            {
                bool autoArm = IsEwAutoRacetrackEligible(ac);
                cfg = new RacetrackGroupConfig
                {
                    GroupKey = key,
                    EnabledAtLastWaypoint = autoArm,
                    Preset = EwConfig.DefaultRacetrackPreset,
                    Pattern = EwConfig.DefaultRacetrackPattern,
                    StaggerAltitude = EwConfig.DefaultRacetrackPattern == RacetrackPattern.CounterRotate
                };
                _groupConfigs[key] = cfg;
            }
            return cfg;
        }

        public static bool TryGetConfig(Aircraft ac, out RacetrackGroupConfig cfg)
        {
            cfg = null;
            int key = GetGroupKey(ac);
            if (key == 0)
                return false;
            return _groupConfigs.TryGetValue(key, out cfg);
        }

        public static bool TryGetRuntime(Aircraft ac, out AircraftRacetrackRuntime rt)
        {
            rt = null;
            if (ac == null)
                return false;
            return _runtimes.TryGetValue(ac.UniqueID, out rt);
        }

        public static bool IsUnitInRacetrack(Aircraft ac)
        {
            if (ac == null || !_runtimes.TryGetValue(ac.UniqueID, out AircraftRacetrackRuntime rt) || !rt.IsInRacetrack)
                return false;

            if (Compat.DcmEwBridge.ShouldYieldRacetrack(ac, count: true))
            {
                OnExitRacetrack(ac, isPermanentExit: true);
                RefreshGroupActiveFlag(rt.GroupKey);
                return false;
            }

            return true;
        }

        public static void CollectGroupMembers(Aircraft ac, List<Aircraft> results)
        {
            results.Clear();
            if (ac == null || ac.IsDestroyed)
                return;

            if (ac.Formation != null && ac.Formation.Stations != null && ac.Formation.Stations.Count > 0)
            {
                for (int i = 0; i < ac.Formation.Stations.Count; i++)
                {
                    Station st = ac.Formation.Stations[i];
                    if (st != null && st.UnitObject is Aircraft member && !member.IsDestroyed && member._isInFlight &&
                        member.Formation == ac.Formation && member._taskforce == ac._taskforce)
                    {
                        results.Add(member);
                    }
                }
            }

            if (results.Count == 0 && ac._isInFlight)
            {
                results.Add(ac);
            }
        }

        private static Aircraft GetGroupLeader(List<Aircraft> members, Aircraft fallback)
        {
            if (members.Count == 0)
                return fallback;

            if (fallback?.Formation?.LeaderStation?.UnitObject is Aircraft leader && members.Contains(leader))
                return leader;

            return members[0];
        }

        private static AircraftRacetrackRuntime GetOrCreateRuntime(Aircraft ac, int groupKey)
        {
            if (!_runtimes.TryGetValue(ac.UniqueID, out AircraftRacetrackRuntime rt))
            {
                rt = new AircraftRacetrackRuntime { UnitId = ac.UniqueID, GroupKey = groupKey };
                _runtimes[ac.UniqueID] = rt;
            }
            else
            {
                rt.GroupKey = groupKey;
            }
            return rt;
        }

        public static void SetEnabledAtLastWaypoint(Aircraft ac, bool enabled)
        {
            if (ac == null || !EwConfig.EnableRacetrackOrbit)
                return;

            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.EnabledAtLastWaypoint = enabled;
            if (!enabled && cfg.IsGroupActiveInRacetrack)
            {
                CancelRacetrackNow(ac, clearArmedFlag: false);
            }
            else if (enabled && ac._isInFlight && ac.GetNumberOfWaypoints() == 0 && !cfg.IsGroupActiveInRacetrack)
            {
                if (RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromPosition(cfg.HasLiveCenter))
                {
                    cfg.CenterUnity = ac.transform.position;
                    cfg.AnchorAltitudeUnity = Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                    cfg.HasLiveCenter = true;
                }
                RecomputeGeometry(ac, cfg);
            }
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void SetSizePreset(Aircraft ac, RacetrackSizePreset preset)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.Preset = preset;
            if (cfg.HasLiveCenter)
            {
                RecomputeGeometry(ac, cfg);
                if (cfg.IsGroupActiveInRacetrack)
                    RefreshActiveGroupWaypoints(ac, cfg);
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void SetPattern(Aircraft ac, RacetrackPattern pattern)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.Pattern = pattern;
            if (pattern == RacetrackPattern.CounterRotate)
                cfg.StaggerAltitude = true;

            if (cfg.IsGroupActiveInRacetrack)
            {
                ApplySlotsToGroup(ac, cfg);
                RefreshActiveGroupWaypoints(ac, cfg);
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void ToggleStaggerAltitude(Aircraft ac)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.StaggerAltitude = !cfg.StaggerAltitude;
            if (cfg.IsGroupActiveInRacetrack)
            {
                ApplySlotsToGroup(ac, cfg, preserveLiveCorner: true);
                RefreshActiveGroupWaypoints(ac, cfg);
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void ToggleEcoLoiter(Aircraft ac)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.EcoLoiter = !cfg.EcoLoiter;
            if (cfg.IsGroupActiveInRacetrack)
            {
                CollectGroupMembers(ac, _scratchMembers);
                for (int i = 0; i < _scratchMembers.Count; i++)
                {
                    ApplyRoleSmartCruise(_scratchMembers[i], cfg);
                }
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static ObjectBase FindBestFriendlyCarrierAnchor()
        {
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null)
                return null;

            ObjectBase bestNonCarrier = null;
            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase obj = all[i];
                if (obj == null || obj.IsDestroyed || obj._taskforce != Globals._playerTaskforce)
                    continue;
                if (!(obj is Vessel))
                    continue;
                if (obj.HasRole(ObjectBaseParameters.UnitRoles.Carrier))
                    return obj;
                if (bestNonCarrier == null)
                    bestNonCarrier = obj;
            }
            return bestNonCarrier;
        }

        public static void SetAnchorMode(
            Aircraft ac,
            RacetrackAnchorMode mode,
            int followCarrierId = 0,
            RacetrackFleetStation station = RacetrackFleetStation.Ahead,
            bool commitImmediately = false)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.AnchorMode = mode;

            if (mode == RacetrackAnchorMode.FollowCarrier)
            {
                cfg.FollowStation = station;
                cfg.IsStandoffAnchored = false;
                if (followCarrierId != 0)
                {
                    cfg.FollowCarrierId = followCarrierId;
                }
                else
                {
                    ObjectBase existing = FindObjectById(cfg.FollowCarrierId);
                    if (existing == null || existing.IsDestroyed)
                    {
                        ObjectBase best = FindBestFriendlyCarrierAnchor();
                        if (best != null)
                            cfg.FollowCarrierId = best.UniqueID;
                    }
                }

                ObjectBase carrier = FindObjectById(cfg.FollowCarrierId);
                if (carrier != null && !carrier.IsDestroyed)
                {
                    if (cfg.AnchorAltitudeUnity < 1f && ac != null)
                        cfg.AnchorAltitudeUnity = Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);

                    if (station == RacetrackFleetStation.CustomLastWaypoint)
                    {
                        CaptureFollowCustomOffset(cfg, carrier, ac);
                    }

                    UpdateCenterFromCarrier(cfg, carrier);
                    RecomputeGeometry(ac, cfg);
                    if (commitImmediately)
                    {
                        cfg.EnabledAtLastWaypoint = true;
                        StartOrRouteGroupNow(ac, cfg);
                    }
                    else if (cfg.IsGroupActiveInRacetrack)
                    {
                        RefreshActiveGroupWaypoints(ac, cfg);
                    }
                }
            }
            else if (mode == RacetrackAnchorMode.Standoff)
            {
                cfg.FollowCarrierId = 0;
                cfg.IsStandoffAnchored = true;
                if (cfg.HasAimPoint && ac != null)
                {
                    UpdateCenterFromStandoffTarget(ac, cfg);
                    RecomputeGeometry(ac, cfg);
                    if (commitImmediately)
                    {
                        cfg.EnabledAtLastWaypoint = true;
                        StartOrRouteGroupNow(ac, cfg);
                    }
                    else if (cfg.IsGroupActiveInRacetrack)
                    {
                        RefreshActiveGroupWaypoints(ac, cfg);
                    }
                }
            }
            else
            {
                cfg.FollowCarrierId = 0;
                cfg.IsStandoffAnchored = false;
                if (cfg.HasLiveCenter && cfg.IsGroupActiveInRacetrack)
                {
                    RecomputeGeometry(ac, cfg);
                    RefreshActiveGroupWaypoints(ac, cfg);
                }
            }

            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void SetFollowDistanceNm(Aircraft ac, float distanceNm)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.FollowDistanceNm = Mathf.Clamp(distanceNm, 10f, 120f);
            if (cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier)
            {
                ObjectBase carrier = FindObjectById(cfg.FollowCarrierId);
                if (carrier == null || carrier.IsDestroyed)
                {
                    carrier = FindBestFriendlyCarrierAnchor();
                    if (carrier != null)
                        cfg.FollowCarrierId = carrier.UniqueID;
                }

                if (carrier != null && !carrier.IsDestroyed)
                {
                    if (cfg.AnchorAltitudeUnity < 1f && ac != null)
                        cfg.AnchorAltitudeUnity = Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                    UpdateCenterFromCarrier(cfg, carrier);
                    RecomputeGeometry(ac, cfg);
                    if (cfg.IsGroupActiveInRacetrack)
                        RefreshActiveGroupWaypoints(ac, cfg);
                }
            }
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void SetStandoffRangeNm(Aircraft ac, float rangeNm)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.StandoffRangeNm = Mathf.Clamp(rangeNm, 20f, 150f);
            if ((cfg.AnchorMode == RacetrackAnchorMode.Standoff || cfg.IsStandoffAnchored) && cfg.HasAimPoint && ac != null)
            {
                UpdateCenterFromStandoffTarget(ac, cfg);
                RecomputeGeometry(ac, cfg);
                if (cfg.IsGroupActiveInRacetrack)
                    RefreshActiveGroupWaypoints(ac, cfg);
            }
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void ApplyAndStartRacetrackNow(Aircraft ac)
        {
            if (ac == null || ac.IsDestroyed || !EwConfig.EnableRacetrackOrbit)
                return;

            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            ObjectBase carrier = null;
            if (cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier)
            {
                carrier = FindObjectById(cfg.FollowCarrierId);
                if (carrier == null || carrier.IsDestroyed)
                {
                    carrier = FindBestFriendlyCarrierAnchor();
                    if (carrier != null)
                        cfg.FollowCarrierId = carrier.UniqueID;
                }
            }

            RacetrackApplyAction action = RacetrackAndShotCallerMath.ResolveApplyStartAction(
                cfg.AnchorMode,
                cfg.IsGroupActiveInRacetrack,
                cfg.HasLiveCenter,
                cfg.HasAimPoint,
                carrier != null && !carrier.IsDestroyed);

            if (action == RacetrackApplyAction.EnterStandoffMapPick)
            {
                BeginStandoffFromPointSelection(ac);
                return;
            }

            if (ActiveMapPickMode != RacetrackMapPickMode.None && AimPointGroupKey == cfg.GroupKey)
            {
                ActiveMapPickMode = RacetrackMapPickMode.None;
                AimPointGroupKey = 0;
            }

            CollectGroupMembers(ac, _scratchMembers);
            Aircraft leader = GetGroupLeader(_scratchMembers, ac);
            if (leader == null || leader.IsDestroyed)
                leader = ac;

            if (cfg.AnchorAltitudeUnity < 1f)
                cfg.AnchorAltitudeUnity = Mathf.Max(leader.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);

            switch (action)
            {
                case RacetrackApplyAction.RefreshActive:
                    if (cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && carrier != null && !carrier.IsDestroyed)
                    {
                        UpdateCenterFromCarrier(cfg, carrier);
                    }
                    else if (cfg.AnchorMode == RacetrackAnchorMode.Standoff && cfg.HasAimPoint)
                    {
                        UpdateCenterFromStandoffTarget(leader, cfg);
                    }
                    RecomputeGeometry(leader, cfg);
                    ApplySlotsToGroup(leader, cfg, preserveLiveCorner: true);
                    RefreshActiveGroupWaypoints(leader, cfg);
                    CollectGroupMembers(leader, _scratchMembers);
                    for (int i = 0; i < _scratchMembers.Count; i++)
                    {
                        ApplyRoleSmartCruise(_scratchMembers[i], cfg);
                    }
                    break;

                case RacetrackApplyAction.StartAtFollowCarrier:
                    cfg.FollowCarrierId = carrier.UniqueID;
                    cfg.IsStandoffAnchored = false;
                    if (cfg.FollowStation == RacetrackFleetStation.CustomLastWaypoint && cfg.FollowCustomOffsetUnity.sqrMagnitude < 1f)
                    {
                        CaptureFollowCustomOffset(cfg, carrier, leader);
                    }
                    UpdateCenterFromCarrier(cfg, carrier);
                    cfg.EnabledAtLastWaypoint = true;
                    RecomputeGeometry(leader, cfg);
                    StartOrRouteGroupNow(leader, cfg);
                    break;

                case RacetrackApplyAction.StartAtStandoff:
                    cfg.FollowCarrierId = 0;
                    cfg.IsStandoffAnchored = true;
                    UpdateCenterFromStandoffTarget(leader, cfg);
                    cfg.EnabledAtLastWaypoint = true;
                    RecomputeGeometry(leader, cfg);
                    StartOrRouteGroupNow(leader, cfg);
                    break;

                case RacetrackApplyAction.StartAtExistingCenter:
                    cfg.EnabledAtLastWaypoint = true;
                    RecomputeGeometry(leader, cfg);
                    StartOrRouteGroupNow(leader, cfg);
                    break;

                case RacetrackApplyAction.CaptureCurrentAndStart:
                default:
                    cfg.CenterUnity = leader.transform.position;
                    cfg.AnchorAltitudeUnity = Mathf.Max(leader.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                    cfg.HasLiveCenter = true;
                    cfg.EnabledAtLastWaypoint = true;
                    RecomputeGeometry(leader, cfg);
                    StartOrRouteGroupNow(leader, cfg);
                    break;
            }

            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        private static void CaptureFollowCustomOffset(RacetrackGroupConfig cfg, ObjectBase carrier, Aircraft ac)
        {
            Vector3 anchorWorld = cfg.HasLiveCenter ? cfg.CenterUnity : (ac != null ? ac.transform.position : carrier.transform.position);
            Vector3 delta = anchorWorld - carrier.transform.position;
            float hdgRad = carrier.getHeading() * Mathf.Deg2Rad;
            float fwdX = Mathf.Sin(hdgRad);
            float fwdZ = Mathf.Cos(hdgRad);
            float rightX = fwdZ;
            float rightZ = -fwdX;
            cfg.FollowCustomOffsetUnity = new Vector3(
                delta.x * rightX + delta.z * rightZ,
                0f,
                delta.x * fwdX + delta.z * fwdZ);
        }

        private static void UpdateCenterFromStandoffTarget(Aircraft rep, RacetrackGroupConfig cfg)
        {
            Vector3 targetUnity = Utils.longLatToLocalV3(cfg.AimPointGeo, Globals._currentCenterTile);
            Vector3 refUnity = cfg.HasLiveCenter ? cfg.CenterUnity : rep.transform.position;
            float fallbackBearing = (rep.getHeading() + 180f) % 360f;
            RacetrackAndShotCallerMath.ComputeStandoffAnchorFromTargetUnity(
                targetUnity.x,
                targetUnity.z,
                refUnity.x,
                refUnity.z,
                fallbackBearing,
                cfg.StandoffRangeNm,
                out float ax,
                out float az);

            float alt = cfg.AnchorAltitudeUnity >= 1f
                ? cfg.AnchorAltitudeUnity
                : Mathf.Max(rep.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
            cfg.CenterUnity = new Vector3(ax, alt, az);
            cfg.AnchorAltitudeUnity = alt;
            cfg.HasLiveCenter = true;
        }

        private static void StartOrRouteGroupNow(Aircraft rep, RacetrackGroupConfig cfg)
        {
            if (rep == null || rep.IsDestroyed || cfg == null || !cfg.HasLiveCenter)
                return;

            if (cfg.IsGroupActiveInRacetrack)
            {
                RefreshActiveGroupWaypoints(rep, cfg);
                return;
            }

            CollectGroupMembers(rep, _scratchMembers);
            Aircraft leader = GetGroupLeader(_scratchMembers, rep);
            if (leader == null || leader.IsDestroyed)
                return;

            Vector3 pos = leader.transform.position;
            float dx = cfg.CenterUnity.x - pos.x;
            float dz = cfg.CenterUnity.z - pos.z;
            float distNm = Mathf.Sqrt(dx * dx + dz * dz) * RacetrackAndShotCallerMath.UnityToNmi;
            if (distNm <= 1.5f)
            {
                // Already on station: clear waypoints so EwRacetrackOrbit enters cleanly on the next physics tick
                // while Bugfix 1 preserves cfg.CenterUnity with zero drift.
                ClearAllWaypointsInternal(leader);
            }
            else
            {
                RouteGroupToCenterOrRefresh(leader, cfg);
            }
        }

        public static void SetOrientationAuto(Aircraft ac)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            cfg.OrientationMode = RacetrackOrientationMode.Auto;
            if (cfg.HasLiveCenter)
            {
                RecomputeGeometry(ac, cfg);
                if (cfg.IsGroupActiveInRacetrack)
                    RefreshActiveGroupWaypoints(ac, cfg);
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void RotateAxisDegrees(Aircraft ac, float deltaDeg)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            if (cfg.OrientationMode != RacetrackOrientationMode.ManualAngle)
            {
                if (!cfg.HasLiveCenter && ac != null)
                {
                    cfg.CenterUnity = ac.transform.position;
                    cfg.AnchorAltitudeUnity = Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                    cfg.HasLiveCenter = true;
                    RecomputeGeometry(ac, cfg);
                }
                float currentDeg = Mathf.Atan2(cfg.AxisX, cfg.AxisZ) * Mathf.Rad2Deg;
                if (currentDeg < 0f) currentDeg += 360f;
                cfg.ManualAxisDeg = currentDeg;
                cfg.OrientationMode = RacetrackOrientationMode.ManualAngle;
            }

            cfg.ManualAxisDeg = (cfg.ManualAxisDeg + deltaDeg) % 360f;
            if (cfg.ManualAxisDeg < 0f)
                cfg.ManualAxisDeg += 360f;

            if (cfg.HasLiveCenter)
            {
                RecomputeGeometry(ac, cfg);
                if (cfg.IsGroupActiveInRacetrack)
                    RefreshActiveGroupWaypoints(ac, cfg);
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void BeginFaceMapPointSelection(Aircraft ac)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            ActiveMapPickMode = RacetrackMapPickMode.FaceMapPoint;
            AimPointGroupKey = cfg.GroupKey;
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void BeginPlaceAndAimSelection(Aircraft ac)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            ActiveMapPickMode = RacetrackMapPickMode.PlaceAndAim_Center;
            AimPointGroupKey = cfg.GroupKey;
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void BeginStandoffFromPointSelection(Aircraft ac)
        {
            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            ActiveMapPickMode = RacetrackMapPickMode.StandoffFromPoint;
            AimPointGroupKey = cfg.GroupKey;
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static bool CompleteFaceMapPointSelection(GeoPosition clickedGeo)
        {
            return CompleteMapClickSelection(clickedGeo);
        }

        public static bool CompleteMapClickSelection(GeoPosition clickedGeo)
        {
            if (ActiveMapPickMode == RacetrackMapPickMode.None || AimPointGroupKey == 0)
                return false;

            RacetrackMapPickMode mode = ActiveMapPickMode;
            int targetKey = AimPointGroupKey;

            if (!_groupConfigs.TryGetValue(targetKey, out RacetrackGroupConfig cfg))
            {
                ActiveMapPickMode = RacetrackMapPickMode.None;
                AimPointGroupKey = 0;
                EwUnitStateManager.NotifyMapOverlayChanged();
                EwUnitStateManager.NotifyStateChanged();
                return false;
            }

            Aircraft rep = FindGroupRepresentative(cfg.GroupKey);
            float defaultAlt = rep != null
                ? Mathf.Max(rep.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY)
                : (cfg.AnchorAltitudeUnity >= 1f ? cfg.AnchorAltitudeUnity : 20000f * RacetrackAndShotCallerMath.FeetToUnityY);

            if (mode == RacetrackMapPickMode.PlaceAndAim_Center)
            {
                Vector3 clickedUnity = Utils.longLatToLocalV3(clickedGeo, Globals._currentCenterTile);
                cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
                cfg.FollowCarrierId = 0;
                cfg.IsStandoffAnchored = false;
                cfg.EnabledAtLastWaypoint = true;
                cfg.CenterUnity = new Vector3(clickedUnity.x, defaultAlt, clickedUnity.z);
                cfg.AnchorAltitudeUnity = defaultAlt;
                cfg.HasLiveCenter = true;

                // Advance to Click 2/2 so the player sees the jammer/radar reach circle centered on Click 1.
                ActiveMapPickMode = RacetrackMapPickMode.PlaceAndAim_Aim;
                AimPointGroupKey = targetKey;
                EwUnitStateManager.NotifyMapOverlayChanged();
                EwUnitStateManager.NotifyStateChanged();
                return true;
            }

            ActiveMapPickMode = RacetrackMapPickMode.None;
            AimPointGroupKey = 0;

            if (mode == RacetrackMapPickMode.StandoffFromPoint)
            {
                Vector3 targetUnity = Utils.longLatToLocalV3(clickedGeo, Globals._currentCenterTile);
                Vector3 refUnity = rep != null ? rep.transform.position : (cfg.HasLiveCenter ? cfg.CenterUnity : targetUnity);
                float fallbackBearing = rep != null ? ((rep.getHeading() + 180f) % 360f) : 180f;
                RacetrackAndShotCallerMath.ComputeStandoffAnchorFromTargetUnity(
                    targetUnity.x,
                    targetUnity.z,
                    refUnity.x,
                    refUnity.z,
                    fallbackBearing,
                    cfg.StandoffRangeNm,
                    out float ax,
                    out float az);

                cfg.AnchorMode = RacetrackAnchorMode.Standoff;
                cfg.FollowCarrierId = 0;
                cfg.IsStandoffAnchored = true;
                cfg.EnabledAtLastWaypoint = true;
                cfg.CenterUnity = new Vector3(ax, defaultAlt, az);
                cfg.AnchorAltitudeUnity = defaultAlt;
                cfg.HasLiveCenter = true;
                cfg.OrientationMode = RacetrackOrientationMode.AimPoint;
                cfg.AimPointGeo = clickedGeo;
                cfg.HasAimPoint = true;

                if (rep != null)
                {
                    RecomputeGeometry(rep, cfg);
                    StartOrRouteGroupNow(rep, cfg);
                }

                EwUnitStateManager.NotifyMapOverlayChanged();
                EwUnitStateManager.NotifyStateChanged();
                return true;
            }

            // PlaceAndAim_Aim or FaceMapPoint
            cfg.OrientationMode = RacetrackOrientationMode.AimPoint;
            cfg.AimPointGeo = clickedGeo;
            cfg.HasAimPoint = true;

            if (rep != null)
            {
                if (!cfg.HasLiveCenter)
                {
                    cfg.CenterUnity = rep.transform.position;
                    cfg.AnchorAltitudeUnity = defaultAlt;
                    cfg.HasLiveCenter = true;
                }
                RecomputeGeometry(rep, cfg);
                if (mode == RacetrackMapPickMode.PlaceAndAim_Aim)
                    StartOrRouteGroupNow(rep, cfg);
                else if (cfg.IsGroupActiveInRacetrack)
                    RefreshActiveGroupWaypoints(rep, cfg);
            }
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
            return true;
        }

        public static void CancelFaceMapPointSelection()
        {
            CancelMapClickSelection();
        }

        public static void CancelMapClickSelection()
        {
            RacetrackMapPickMode prevMode = ActiveMapPickMode;
            int prevKey = AimPointGroupKey;
            ActiveMapPickMode = RacetrackMapPickMode.None;
            AimPointGroupKey = 0;

            // If user already picked Click 1 (Center) and cancelled Click 2 (Aim), honor Click 1 with Auto heading!
            if (prevMode == RacetrackMapPickMode.PlaceAndAim_Aim &&
                prevKey != 0 &&
                _groupConfigs.TryGetValue(prevKey, out RacetrackGroupConfig cfg) &&
                cfg.HasLiveCenter)
            {
                cfg.OrientationMode = RacetrackOrientationMode.Auto;
                Aircraft rep = FindGroupRepresentative(cfg.GroupKey);
                if (rep != null)
                {
                    RecomputeGeometry(rep, cfg);
                    StartOrRouteGroupNow(rep, cfg);
                }
            }

            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static bool TryGetAimPointPreview(out GeoPosition originGeo, out float maxRangeNm)
        {
            return TryGetMapPickPreview(out originGeo, out maxRangeNm, out _, out _);
        }

        public static bool TryGetMapPickPreview(
            out GeoPosition originGeo,
            out float ringRangeNm,
            out bool showCenterMarker,
            out bool isStandoffRuler)
        {
            originGeo = default;
            ringRangeNm = 0f;
            showCenterMarker = false;
            isStandoffRuler = false;

            if (ActiveMapPickMode == RacetrackMapPickMode.None || AimPointGroupKey == 0)
                return false;

            Aircraft rep = FindGroupRepresentative(AimPointGroupKey);
            if (rep == null || rep.IsDestroyed)
                return false;

            bool hasCfg = _groupConfigs.TryGetValue(AimPointGroupKey, out RacetrackGroupConfig cfg);

            if (ActiveMapPickMode == RacetrackMapPickMode.PlaceAndAim_Aim && hasCfg && cfg.HasLiveCenter)
            {
                originGeo = Utils.worldPositionFromUnityToLongLat(cfg.CenterUnity, Globals._currentCenterTile);
                showCenterMarker = true;
            }
            else if (ActiveMapPickMode == RacetrackMapPickMode.FaceMapPoint && hasCfg && cfg.HasLiveCenter)
            {
                originGeo = Utils.worldPositionFromUnityToLongLat(cfg.CenterUnity, Globals._currentCenterTile);
                showCenterMarker = true;
            }
            else
            {
                originGeo = rep._geoPosition;
            }

            if (ActiveMapPickMode == RacetrackMapPickMode.StandoffFromPoint && hasCfg)
            {
                ringRangeNm = cfg.StandoffRangeNm;
                isStandoffRuler = true;
                return true;
            }

            float bestRangeNm = 0f;
            var ecms = rep._obp?._ecmSystems;
            if (ecms != null)
            {
                for (int i = 0; i < ecms.Count; i++)
                {
                    SensorSystemECM e = ecms[i];
                    if (e != null && !e.IsDestroyed && e._ecm?._ep != null &&
                        (e._ecm._ep._type == ECMParameters.ECMType.Offensive || e._ecm._ep._type == ECMParameters.ECMType.Universal))
                    {
                        float rNm = e._ecm._ep._maxRange * RacetrackAndShotCallerMath.UnityToNmi;
                        if (rNm > bestRangeNm)
                            bestRangeNm = rNm;
                    }
                }
            }

            if (bestRangeNm < 5f)
            {
                var search = rep._obp?._searchRadarSystems;
                if (search != null)
                {
                    for (int i = 0; i < search.Count; i++)
                    {
                        SensorSystemRadar sr = search[i];
                        if (sr != null && !sr.IsDestroyed && sr._radar?._rp != null)
                        {
                            float rNm = sr._radar._rp._maxRange * RacetrackAndShotCallerMath.UnityToNmi;
                            if (rNm > bestRangeNm)
                                bestRangeNm = rNm;
                        }
                    }
                }
            }

            ringRangeNm = bestRangeNm >= 5f ? Mathf.Min(bestRangeNm, 180f) : 45f;
            return true;
        }

        private static void RouteGroupToCenterOrRefresh(Aircraft rep, RacetrackGroupConfig cfg)
        {
            if (rep == null || rep.IsDestroyed || cfg == null || !cfg.HasLiveCenter)
                return;

            if (cfg.IsGroupActiveInRacetrack)
            {
                RefreshActiveGroupWaypoints(rep, cfg);
                return;
            }

            CollectGroupMembers(rep, _scratchMembers);
            Aircraft leader = GetGroupLeader(_scratchMembers, rep);
            if (leader == null || leader.IsDestroyed)
                return;

            float alt = cfg.AnchorAltitudeUnity >= 1f
                ? cfg.AnchorAltitudeUnity
                : Mathf.Max(leader.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
            Vector3 worldUnity = new Vector3(cfg.CenterUnity.x, alt, cfg.CenterUnity.z);
            GeoPosition anchorGeo = Utils.worldPositionFromUnityToLongLat(worldUnity, Globals._currentCenterTile);
            anchorGeo._height = alt;

            ClearAllWaypointsInternal(leader);
            _isIssuingRacetrackWaypoint = true;
            try
            {
                AppendAutogeneratedWaypointTail(leader, anchorGeo, "EwRT_Anchor");
            }
            finally
            {
                _isIssuingRacetrackWaypoint = false;
            }
        }

        public static void CancelRacetrackNow(Aircraft ac, bool clearArmedFlag = true)
        {
            if (ac == null)
                return;

            if (TryGetConfig(ac, out RacetrackGroupConfig cfg))
            {
                if (clearArmedFlag)
                    cfg.EnabledAtLastWaypoint = false;
                cfg.IsGroupActiveInRacetrack = false;
                cfg.ActiveSlotCount = 0;
            }

            CollectGroupMembers(ac, _scratchMembers);
            for (int i = 0; i < _scratchMembers.Count; i++)
            {
                OnExitRacetrack(_scratchMembers[i], isPermanentExit: true);
            }
            EwUnitStateManager.NotifyMapOverlayChanged();
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void NotifyPlayerWaypointIssued(Aircraft ac, GeoPosition wpGeo)
        {
            if (_isIssuingRacetrackWaypoint || ac == null || ac.IsDestroyed)
                return;

            if (!TryGetConfig(ac, out RacetrackGroupConfig cfg))
                return;

            // Option A: Keep EnabledAtLastWaypoint armed, exit current racetrack cleanly
            // so the aircraft flies the new player route and re-enters at the new last waypoint.
            if (cfg.IsGroupActiveInRacetrack)
            {
                cfg.IsGroupActiveInRacetrack = false;
                CollectGroupMembers(ac, _scratchMembers);
                for (int i = 0; i < _scratchMembers.Count; i++)
                {
                    OnExitRacetrack(_scratchMembers[i], isPermanentExit: false);
                }
            }

            cfg.CenterUnity = Utils.longLatToLocalV3(wpGeo, Globals._currentCenterTile);
            cfg.AnchorAltitudeUnity = wpGeo._height > 0.1
                ? (float)wpGeo._height
                : Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
            cfg.HasLiveCenter = true;
            cfg.IsStandoffAnchored = false;
            if (cfg.AnchorMode == RacetrackAnchorMode.Standoff)
                cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
        }

        public static bool IsInAirStrikeAssemblyOrTransition(Aircraft ac)
        {
            var strikes = ac?._taskforce?._airStrikes;
            if (strikes == null)
                return false;

            for (int i = 0; i < strikes.Count; i++)
            {
                AirStrike s = strikes[i];
                if (s == null || s._isFinished || s._retreating || s._attackAircraft == null)
                    continue;
                if (!s._attackAircraft.Contains(ac))
                    continue;
                IState st = s.StateMachine?.CurrentState;
                if (st is AirStrikeStates.AssembleAndDepart || st is AirStrikeStates.Transition)
                    return true;
            }
            return false;
        }

        public static bool ShouldEnterRacetrack(Aircraft ac)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit || ac == null || ac.IsDestroyed || !ac._isInFlight || !ac.HasControl)
                return false;

            if (ac._taskforce != Globals._playerTaskforce)
            {
                if (Compat.DcmEwBridge.ShouldYieldRacetrack(ac, count: true))
                    return false;

                if (!EwConfig.EnableEnemyAiEwRacetrack || !IsEwAutoRacetrackEligible(ac))
                    return false;
            }

            // Safety guards: never hijack RTB, Refuel, PatrolZone, vanilla AEW/CAP/MPA/Intercept, or low-altitude takeoff/landing
            var order = ac.CurrentOrder?.Value;
            if (order != null && (order.OrderType == Order.Type.ReturnToBase || order.OrderType == Order.Type.Refuel))
                return false;

            if (ac._patrolZone != null)
                return false;

            if (IsInAirStrikeAssemblyOrTransition(ac))
                return false;

            if (ac.Altitude.Value < 1000f)
                return false;

            if (ac.FormationStation != null)
            {
                StationRole role = ac.FormationStation.Role;
                if (role == StationRole.AEW || role == StationRole.CAP || role == StationRole.MPA || role == StationRole.Intercept)
                    return false;
            }

            if (_runtimes.TryGetValue(ac.UniqueID, out AircraftRacetrackRuntime existingRt) && existingRt.IsInOrbitState)
                return false;

            int key = GetGroupKey(ac);
            if (key == 0)
                return false;

            bool hasCfg = _groupConfigs.TryGetValue(key, out RacetrackGroupConfig cfg);
            if (hasCfg)
            {
                if (!cfg.EnabledAtLastWaypoint)
                    return false;
            }
            else
            {
                if (!IsEwAutoRacetrackEligible(ac))
                    return false;
            }

            // If the group is already active in racetrack, allow independent slot-leaders (and units resuming after evasion) to enter immediately
            if (hasCfg && cfg.IsGroupActiveInRacetrack)
            {
                if (existingRt != null && existingRt.IsPairedWingman)
                    return false;

                return true;
            }

            // For initiating a new group racetrack, only the group leader (or solo aircraft) triggers entry
            if (ac.Formation?.LeaderStation?.UnitObject is Aircraft formLeader &&
                formLeader != ac && !formLeader.IsDestroyed && formLeader._isInFlight)
            {
                return false;
            }

            int wpCount = ac.GetNumberOfWaypoints();
            if (wpCount == 0)
                return true;

            if (wpCount == 1 && ac.GetDistToCurrentActiveWaypointInMiles() <= 1.5f)
                return true;

            return false;
        }

        public static void OnEnterRacetrack(Aircraft ac)
        {
            if (ac == null || ac.IsDestroyed)
                return;

            RacetrackGroupConfig cfg = GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            if (!cfg.IsGroupActiveInRacetrack)
            {
                if (cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && cfg.FollowCarrierId != 0)
                {
                    ObjectBase carrier = FindObjectById(cfg.FollowCarrierId);
                    if (carrier != null && !carrier.IsDestroyed)
                    {
                        cfg.AnchorAltitudeUnity = Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                        UpdateCenterFromCarrier(cfg, carrier);
                    }
                    else
                    {
                        cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
                        cfg.FollowCarrierId = 0;
                        CaptureAnchorFromAircraft(ac, cfg);
                    }
                }
                else
                {
                    CaptureAnchorFromAircraft(ac, cfg);
                }

                RecomputeGeometry(ac, cfg);
                ApplySlotsToGroup(ac, cfg);
                cfg.IsGroupActiveInRacetrack = true;
            }

            AircraftRacetrackRuntime rt = GetOrCreateRuntime(ac, cfg.GroupKey);
            if (!rt.HasBaseAltitude)
            {
                ApplySlotsToGroup(ac, cfg);
            }

            rt.IsInRacetrack = true;
            rt.IsInOrbitState = true;
            if (rt.SavedTelegraph <= 0)
                rt.SavedTelegraph = ac.getTelegraph() + 1;

            ApplyRoleSmartCruise(ac, cfg);
            ac.DesiredAltitude.Value = rt.SlotAltitudeUnity;
            ac.CurrentOrderText.Value = IsEwAutoRacetrackEligible(ac) ? "EW Racetrack" : "Racetrack";

            if (!rt.IsPairedWingman)
            {
                ClearAllWaypointsInternal(ac);
                QueueFullRacetrackLoop(ac, cfg, rt);
            }

            EwUnitStateManager.NotifyStateChanged();
        }

        public static void OnFixedUpdateRacetrack(Aircraft ac)
        {
            if (ac == null || ac.IsDestroyed || !TryGetConfig(ac, out RacetrackGroupConfig cfg) || !TryGetRuntime(ac, out AircraftRacetrackRuntime rt))
                return;

            if (!rt.IsInRacetrack)
                return;

            float now = (float)GameTime.missionElapsedTime;

            // Update Follow Carrier moving anchor every 1.0s (group leader updates group geometry)
            if (cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && now - rt.LastGeoUpdateTime >= 1.0f)
            {
                rt.LastGeoUpdateTime = now;
                CollectGroupMembers(ac, _scratchMembers);
                Aircraft leader = GetGroupLeader(_scratchMembers, ac);
                if (leader == ac)
                {
                    ObjectBase carrier = FindObjectById(cfg.FollowCarrierId);
                    if (carrier != null && !carrier.IsDestroyed)
                    {
                        UpdateCenterFromCarrier(cfg, carrier);
                        float shiftNm = Vector3.Distance(cfg.CenterUnity, cfg.LastAppliedCenterUnity) * RacetrackAndShotCallerMath.UnityToNmi;
                        if (shiftNm >= 0.5f)
                        {
                            RecomputeGeometry(ac, cfg);
                            RefreshActiveGroupWaypoints(ac, cfg);
                        }
                    }
                    else
                    {
                        cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
                        cfg.FollowCarrierId = 0;
                    }
                }
            }

            // Periodic RAT airspeed protection for EW aircraft (avoid RAT power sag below 355 kt)
            if (now - rt.LastSpeedCheckTime >= 3.0f)
            {
                rt.LastSpeedCheckTime = now;
                if (!cfg.EcoLoiter && IsEwAutoRacetrackEligible(ac) && ac._velocityInKnots < 345f)
                {
                    int curTel = ac.getTelegraph() + 1; // 1-based
                    if (curTel < 3)
                        ac.setTelegraph(3);
                }
            }

            if (rt.IsPairedWingman)
            {
                ObjectBase leaderObj = FindObjectById(rt.PairedLeaderId);
                if (leaderObj == null || leaderObj.IsDestroyed)
                {
                    rt.IsPairedWingman = false;
                    rt.PairedLeaderId = 0;
                    ac.ClearTemporaryFormationReference();
                    ClearAllWaypointsInternal(ac);
                    QueueFullRacetrackLoop(ac, cfg, rt);
                }
                else
                {
                    ac.CurrentOrderText.Value = IsEwAutoRacetrackEligible(ac) ? "EW Racetrack" : "Racetrack";
                }
                return;
            }

            // Keep all 4 real corners queued continuously so the map always shows the full racetrack box
            // and the aircraft advances cleanly Corner0 -> Corner1 -> Corner2 -> Corner3 -> Corner0...
            int wpCount = ac.GetNumberOfWaypoints();
            if (wpCount > 0)
            {
                SyncFrontCornerIndexFromQueue(ac, rt);
            }
            int guard = 0;
            while (wpCount < 4 && guard < 4)
            {
                QueueCornerWaypoint(ac, cfg, rt, rt.NextCornerToAppend);
                rt.NextCornerToAppend = AdvanceCornerIndex(rt.NextCornerToAppend, rt.OrbitCw);
                wpCount++;
                guard++;
            }
        }

        public static void OnExitRacetrackState(Aircraft ac)
        {
            if (ac == null)
                return;

            if (!_runtimes.TryGetValue(ac.UniqueID, out AircraftRacetrackRuntime rt))
                return;

            rt.IsInOrbitState = false;

            var order = ac.CurrentOrder?.Value;
            bool isPermanentOrder = ac.IsDestroyed ||
                                    (order != null && (order.OrderType == Order.Type.ReturnToBase || order.OrderType == Order.Type.Refuel));

            if (isPermanentOrder || !rt.IsInRacetrack)
            {
                OnExitRacetrack(ac, isPermanentExit: isPermanentOrder);
                RefreshGroupActiveFlag(rt.GroupKey);
            }
            else
            {
                // Temporary interrupt (e.g. EvadeMissile / Engage / PlayerOverride):
                // Clear IsInRacetrack & stale EwRT_ waypoints so evasion flies freely,
                // while leaving cfg.EnabledAtLastWaypoint & cfg.IsGroupActiveInRacetrack armed for auto-resume.
                rt.IsInRacetrack = false;
                if (!ac.IsDestroyed)
                    RemoveRacetrackWaypoints(ac);
            }
        }

        public static void OnExitRacetrack(Aircraft ac, bool isPermanentExit)
        {
            if (ac == null)
                return;

            if (_runtimes.TryGetValue(ac.UniqueID, out AircraftRacetrackRuntime rt))
            {
                rt.IsInRacetrack = false;
                rt.IsInOrbitState = false;

                if (rt.IsPairedWingman)
                {
                    if (!ac.IsDestroyed)
                        ac.ClearTemporaryFormationReference();
                    rt.IsPairedWingman = false;
                    rt.PairedLeaderId = 0;
                }

                if (rt.ModifiedUnitActsIndependently && ac.Formation != null)
                {
                    Station st = ac.Formation.GetStationForUnit(ac);
                    if (st != null && st != ac.Formation.LeaderStation)
                    {
                        st.UnitActsIndependently.Value = rt.SavedUnitActsIndependently;
                    }
                    rt.ModifiedUnitActsIndependently = false;
                }

                if (isPermanentExit && rt.HasBaseAltitude && !ac.IsDestroyed)
                {
                    ac.DesiredAltitude.Value = rt.BaseAltitudeUnity;
                }

                if (rt.SavedTelegraph > 0 && !ac.IsDestroyed)
                {
                    ac.setTelegraph(rt.SavedTelegraph);
                    rt.SavedTelegraph = -1;
                }
            }

            if (!ac.IsDestroyed)
            {
                RemoveRacetrackWaypoints(ac);
            }
        }

        public static void CopyFollowTethersForMap(List<FollowTetherRenderData> outList)
        {
            outList.Clear();
            foreach (KeyValuePair<int, RacetrackGroupConfig> kv in _groupConfigs)
            {
                RacetrackGroupConfig cfg = kv.Value;
                if (cfg == null || !cfg.EnabledAtLastWaypoint || cfg.AnchorMode != RacetrackAnchorMode.FollowCarrier || cfg.FollowCarrierId == 0)
                    continue;

                ObjectBase carrier = FindObjectById(cfg.FollowCarrierId);
                if (carrier == null || carrier.IsDestroyed)
                    continue;

                if (!cfg.HasLiveCenter)
                    UpdateCenterFromCarrier(cfg, carrier);

                outList.Add(new FollowTetherRenderData
                {
                    CarrierPosUnity = carrier.transform.position,
                    AnchorPosUnity = cfg.CenterUnity,
                    Station = cfg.FollowStation
                });
            }
        }

        public static void CopyActiveRacetracksForOverlay(List<RacetrackOverlaySummary> outList, int maxCount)
        {
            outList.Clear();
            foreach (KeyValuePair<int, RacetrackGroupConfig> kv in _groupConfigs)
            {
                if (outList.Count >= maxCount)
                    break;

                RacetrackGroupConfig cfg = kv.Value;
                if (cfg == null || (!cfg.IsGroupActiveInRacetrack && !cfg.EnabledAtLastWaypoint))
                    continue;

                Aircraft rep = FindGroupRepresentative(cfg.GroupKey);
                if (rep == null || rep.IsDestroyed)
                    continue;

                CollectGroupMembers(rep, _scratchMembers);
                Aircraft leader = GetGroupLeader(_scratchMembers, rep);
                outList.Add(new RacetrackOverlaySummary
                {
                    LeaderName = leader != null ? leader.DisplayNameShort : rep.DisplayNameShort,
                    MemberCount = _scratchMembers.Count,
                    SlotCount = cfg.ActiveSlotCount > 0 ? cfg.ActiveSlotCount : _scratchMembers.Count,
                    Preset = cfg.Preset,
                    Pattern = cfg.Pattern,
                    AnchorMode = cfg.AnchorMode,
                    FollowStation = cfg.FollowStation,
                    StaggerAlt = cfg.StaggerAltitude,
                    IsActive = cfg.IsGroupActiveInRacetrack
                });
            }
        }

        public static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            int groupKey = 0;
            if (_runtimes.TryGetValue(uid, out AircraftRacetrackRuntime removedRt))
            {
                groupKey = removedRt.GroupKey;
                _runtimes.Remove(uid);
            }

            _scratchKeysToRemove.Clear();
            foreach (KeyValuePair<int, RacetrackGroupConfig> kv in _groupConfigs)
            {
                RacetrackGroupConfig cfg = kv.Value;
                if (cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && cfg.FollowCarrierId == uid)
                {
                    cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
                    cfg.FollowCarrierId = 0;
                }
                if (kv.Key == uid)
                {
                    _scratchKeysToRemove.Add(kv.Key);
                }
            }
            for (int i = 0; i < _scratchKeysToRemove.Count; i++)
            {
                _groupConfigs.Remove(_scratchKeysToRemove[i]);
            }

            if (IsAwaitingMapClick && (AimPointGroupKey == uid ||
                (unit is Aircraft plane && AimPointGroupKey == GetGroupKey(plane) && FindGroupRepresentative(AimPointGroupKey) == null)))
                CancelMapClickSelection();

            if (groupKey != 0)
                RefreshGroupActiveFlag(groupKey);
        }

        private static void RefreshGroupActiveFlag(int groupKey)
        {
            if (groupKey == 0 || !_groupConfigs.TryGetValue(groupKey, out RacetrackGroupConfig cfg))
                return;

            foreach (KeyValuePair<int, AircraftRacetrackRuntime> kv in _runtimes)
            {
                if (kv.Value.GroupKey == groupKey && kv.Value.IsInRacetrack)
                    return;
            }
            cfg.IsGroupActiveInRacetrack = false;
            cfg.ActiveSlotCount = 0;
        }

        private static bool IsFrontWaypointRacetrackTag(Aircraft ac)
        {
            var tasks = ac?._userRoot?.TaskViewModels;
            if (tasks == null)
                return false;

            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i]?.Task is GoToWaypointTask wp)
                {
                    string name = wp.wpName.value;
                    return name != null && name.StartsWith(WaypointTagPrefix, StringComparison.Ordinal);
                }
            }
            return false;
        }

        private static bool SyncFrontCornerIndexFromQueue(Aircraft ac, AircraftRacetrackRuntime rt)
        {
            if (rt == null)
                return false;

            var tasks = ac?._userRoot?.TaskViewModels;
            if (tasks == null)
                return false;

            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i]?.Task is GoToWaypointTask wp)
                {
                    if (RacetrackAndShotCallerMath.TryParseRacetrackCornerIndex(wp.wpName.value, out int parsedCorner))
                    {
                        rt.CornerIndex = parsedCorner;
                        return true;
                    }
                }
            }
            return false;
        }

        private static void CaptureAnchorFromAircraft(Aircraft ac, RacetrackGroupConfig cfg)
        {
            int wpCount = ac.GetNumberOfWaypoints();
            bool frontIsEwRt = IsFrontWaypointRacetrackTag(ac);
            if (RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromWaypoint(cfg.HasLiveCenter, wpCount, frontIsEwRt))
            {
                GeoPosition wpGeo = ac.GetCurrentActiveWaypointGeoPos();
                Vector3 wpLocal = Utils.longLatToLocalV3(wpGeo, Globals._currentCenterTile);
                cfg.CenterUnity = wpLocal;
                cfg.AnchorAltitudeUnity = wpGeo._height > 0.1
                    ? (float)wpGeo._height
                    : Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                cfg.HasLiveCenter = true;
            }
            else if (RacetrackAndShotCallerMath.ShouldRecaptureAnchorFromPosition(cfg.HasLiveCenter))
            {
                cfg.CenterUnity = ac.transform.position;
                cfg.AnchorAltitudeUnity = Mathf.Max(ac.DesiredAltitude.Value, 1500f * RacetrackAndShotCallerMath.FeetToUnityY);
                cfg.HasLiveCenter = true;
            }
        }

        private static void RecomputeGeometry(Aircraft rep, RacetrackGroupConfig cfg)
        {
            Vector3 center = cfg.CenterUnity;
            float aimX = 0f;
            float aimZ = 0f;
            if (cfg.OrientationMode == RacetrackOrientationMode.AimPoint && cfg.HasAimPoint)
            {
                Vector3 aimUnity = Utils.longLatToLocalV3(cfg.AimPointGeo, Globals._currentCenterTile);
                aimX = aimUnity.x;
                aimZ = aimUnity.z;
            }

            bool hasThreat = TryFindNearestThreatVector(rep, center, out float threatX, out float threatZ);
            bool isFollow = cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && cfg.FollowCarrierId != 0;
            float followCourseDeg = 0f;
            if (isFollow)
            {
                ObjectBase carrier = FindObjectById(cfg.FollowCarrierId);
                if (carrier != null && !carrier.IsDestroyed)
                    followCourseDeg = carrier.getHeading();
            }

            float approachHeadingDeg = rep != null ? rep.getHeading() : 0f;

            RacetrackAndShotCallerMath.ComputeSmartAxisAndColdNormal(
                center.x,
                center.z,
                hasThreat,
                threatX,
                threatZ,
                isFollow,
                followCourseDeg,
                approachHeadingDeg,
                cfg.OrientationMode,
                cfg.ManualAxisDeg,
                aimX,
                aimZ,
                out cfg.AxisX,
                out cfg.AxisZ,
                out cfg.ColdNormalX,
                out cfg.ColdNormalZ);

            RacetrackAndShotCallerMath.GetPresetDimensionsNm(cfg.Preset, out float legNm, out float widthNm);
            RacetrackAndShotCallerMath.ComputeRacetrackCornersUnity(
                center.x, center.z, cfg.AxisX, cfg.AxisZ, cfg.ColdNormalX, cfg.ColdNormalZ, legNm, widthNm, true, out cfg.Corners);
            cfg.LastAppliedCenterUnity = center;
        }

        private static void ApplySlotsToGroup(Aircraft rep, RacetrackGroupConfig cfg, bool preserveLiveCorner = false)
        {
            CollectGroupMembers(rep, _scratchMembers);
            int count = _scratchMembers.Count;
            if (count == 0)
                return;

            float baseAltFt = (cfg.AnchorAltitudeUnity > 0.1f ? cfg.AnchorAltitudeUnity : rep.DesiredAltitude.Value) * 220.47266f;
            if (baseAltFt < 1500f)
                baseAltFt = 25000f;

            float maxAltFt = 42000f;
            if (rep.Ap?._presetAltitudes != null && rep.Ap._presetAltitudes.Length > 0)
            {
                float apMax = rep.Ap._presetAltitudes[rep.Ap._presetAltitudes.Length - 1] * 220.47266f;
                if (apMax > 1500f)
                    maxAltFt = apMax;
            }

            Aircraft groupLeader = GetGroupLeader(_scratchMembers, rep);
            int maxElemCount = 1;

            for (int i = 0; i < count; i++)
            {
                Aircraft m = _scratchMembers[i];
                AircraftRacetrackRuntime rt = GetOrCreateRuntime(m, cfg.GroupKey);
                if (!rt.HasBaseAltitude)
                {
                    rt.BaseAltitudeUnity = m.DesiredAltitude.Value;
                    rt.HasBaseAltitude = true;
                }

                RacetrackAndShotCallerMath.ComputeFormationSlotAllocation(
                    i, count, cfg.Pattern, cfg.StaggerAltitude, baseAltFt,
                    EwConfig.RacetrackAltitudeStepFt, 1500f, maxAltFt,
                    out RacetrackSlotAssignment slot);

                if (slot.ElementCount > maxElemCount)
                    maxElemCount = slot.ElementCount;

                bool keepCorner = preserveLiveCorner && rt.IsInRacetrack && !slot.IsPairedFollower && !rt.IsPairedWingman && rt.OrbitCw == slot.Clockwise;
                if (keepCorner)
                {
                    SyncFrontCornerIndexFromQueue(m, rt);
                }

                rt.IsPairedWingman = slot.IsPairedFollower;
                rt.OrbitCw = slot.Clockwise;
                if (!keepCorner)
                {
                    rt.CornerIndex = slot.StartCornerIndex;
                    rt.NextCornerToAppend = slot.StartCornerIndex;
                }
                rt.SlotAltitudeUnity = slot.TargetAltFeet * RacetrackAndShotCallerMath.FeetToUnityY;
                m.DesiredAltitude.Value = rt.SlotAltitudeUnity;

                if (slot.IsPairedFollower && slot.ElementLeaderIndex >= 0 && slot.ElementLeaderIndex < count)
                {
                    Aircraft pairLead = _scratchMembers[slot.ElementLeaderIndex];
                    rt.PairedLeaderId = pairLead.UniqueID;
                    rt.IsInRacetrack = true;
                    m.SetTemporaryFormationReference(pairLead, new Vector3(12f, 0f, -12f));
                }
                else
                {
                    rt.PairedLeaderId = 0;
                    m.ClearTemporaryFormationReference();
                    if (m.Formation != null && m.Formation.LeaderStation != null)
                    {
                        Station st = m.Formation.GetStationForUnit(m);
                        if (st != null && st != m.Formation.LeaderStation)
                        {
                            if (!rt.ModifiedUnitActsIndependently)
                            {
                                rt.SavedUnitActsIndependently = st.UnitActsIndependently.Value;
                                rt.ModifiedUnitActsIndependently = true;
                            }
                            st.UnitActsIndependently.Value = true;
                        }
                    }
                }
            }

            cfg.ActiveSlotCount = maxElemCount;
            if (groupLeader != null && TryGetRuntime(groupLeader, out AircraftRacetrackRuntime glRt))
                glRt.IsPairedWingman = false;
        }

        private static void RefreshActiveGroupWaypoints(Aircraft rep, RacetrackGroupConfig cfg)
        {
            CollectGroupMembers(rep, _scratchMembers);
            for (int i = 0; i < _scratchMembers.Count; i++)
            {
                Aircraft m = _scratchMembers[i];
                if (!TryGetRuntime(m, out AircraftRacetrackRuntime rt) || !rt.IsInRacetrack || rt.IsPairedWingman)
                    continue;

                // Bugfix 2: Preserve live leg progress from the front EwRT_WP<1..4> task before clearing & re-queueing.
                SyncFrontCornerIndexFromQueue(m, rt);
                m.DesiredAltitude.Value = rt.SlotAltitudeUnity;
                RemoveRacetrackWaypoints(m);
                QueueFullRacetrackLoop(m, cfg, rt);
            }
        }

        private static void QueueFullRacetrackLoop(Aircraft ac, RacetrackGroupConfig cfg, AircraftRacetrackRuntime rt)
        {
            int c = rt.CornerIndex & 3;
            for (int step = 0; step < 4; step++)
            {
                QueueCornerWaypoint(ac, cfg, rt, c);
                c = AdvanceCornerIndex(c, rt.OrbitCw);
            }
            // After queueing 4 corners (C0, C1, C2, C3), the next corner to append when C0 finishes is C0 again
            rt.NextCornerToAppend = c;
        }

        private static GoToWaypointTask AppendAutogeneratedWaypointTail(Aircraft ac, GeoPosition geo, string wpName)
        {
            if (ac == null)
                return null;

            // Bugfix 3: Append directly to tail via _userRoot.AddTask(task), bypassing _userRoot.SelectedTask
            // so selecting an earlier waypoint on the map never causes mid-queue criss-crossing insertions.
            if (ac._userRoot != null && ac._userRoot.graph != null)
            {
                GoToWaypointTask task = NodeCanvas.Framework.Task.Create<GoToWaypointTask>(ac._userRoot.graph);
                task._baseObject = ac;
                task._waypointGeoPos.value = new GeoPosition
                {
                    _latitude = geo._latitude,
                    _longitude = geo._longitude,
                    _height = geo._height
                };
                task.wpName = wpName;
                task._isReachable = true;
                task._heightState = WaypointData.WaypointHeightState.Number;
                task._isAutogenerated = true;
                ac._userRoot.AddTask(task);
                return task;
            }

            GoToWaypointTask fallback = ac.setWaypointTask(geo, wpName, WaypointData.WaypointHeightState.Number);
            if (fallback != null)
                fallback._isAutogenerated = true;
            return fallback;
        }

        private static void QueueCornerWaypoint(Aircraft ac, RacetrackGroupConfig cfg, AircraftRacetrackRuntime rt, int cornerIdx)
        {
            int masked = cornerIdx & 3;
            GetCornerUnity(cfg.Corners, masked, out float cx, out float cz);
            Vector3 worldUnity = new Vector3(cx, rt.SlotAltitudeUnity, cz);
            GeoPosition geo = Utils.worldPositionFromUnityToLongLat(worldUnity, Globals._currentCenterTile);
            geo._height = rt.SlotAltitudeUnity;

            string wpName = CornerWaypointNames[masked];
            _isIssuingRacetrackWaypoint = true;
            try
            {
                AppendAutogeneratedWaypointTail(ac, geo, wpName);
            }
            finally
            {
                _isIssuingRacetrackWaypoint = false;
            }
        }

        private static void ClearAllWaypointsInternal(Aircraft ac)
        {
            _isIssuingRacetrackWaypoint = true;
            try
            {
                ac.RemoveWaypoints();
            }
            finally
            {
                _isIssuingRacetrackWaypoint = false;
            }
        }

        private static void RemoveRacetrackWaypoints(Aircraft ac)
        {
            if (ac?._userRoot?.TaskViewModels == null)
                return;

            for (int i = ac._userRoot.TaskViewModels.Count - 1; i >= 0; i--)
            {
                ITaskViewModel vm = ac._userRoot.TaskViewModels[i];
                if (vm?.Task is GoToWaypointTask wp && wp.wpName.value != null && wp.wpName.value.StartsWith(WaypointTagPrefix, StringComparison.Ordinal))
                {
                    ac._userRoot.DeleteTask(vm.Task);
                }
            }
        }

        private static int AdvanceCornerIndex(int cornerIdx, bool orbitCw)
        {
            return orbitCw ? ((cornerIdx + 1) & 3) : ((cornerIdx + 3) & 3);
        }

        private static void GetCornerUnity(in RacetrackCornerPoints corners, int idx, out float x, out float z)
        {
            switch (idx & 3)
            {
                case 0: x = corners.Wp1X; z = corners.Wp1Z; break;
                case 1: x = corners.Wp2X; z = corners.Wp2Z; break;
                case 2: x = corners.Wp3X; z = corners.Wp3Z; break;
                default: x = corners.Wp4X; z = corners.Wp4Z; break;
            }
        }

        private static void UpdateCenterFromCarrier(RacetrackGroupConfig cfg, ObjectBase carrier)
        {
            float hdgRad = carrier.getHeading() * Mathf.Deg2Rad;
            RacetrackAndShotCallerMath.ComputeFollowCarrierOffsetUnity(
                cfg.FollowStation,
                cfg.FollowDistanceNm,
                Mathf.Sin(hdgRad),
                Mathf.Cos(hdgRad),
                cfg.FollowCustomOffsetUnity.x,
                cfg.FollowCustomOffsetUnity.z,
                out float offX,
                out float offZ);

            Vector3 cPos = carrier.transform.position;
            cfg.CenterUnity = new Vector3(cPos.x + offX, cfg.AnchorAltitudeUnity, cPos.z + offZ);
            cfg.HasLiveCenter = true;
        }

        private static void ApplyRoleSmartCruise(Aircraft ac, RacetrackGroupConfig cfg)
        {
            if (ac == null || ac.IsDestroyed)
                return;

            // Role-smart cruise:
            // - EW aircraft: maintain >= 355 kts (100% RAT pod power) via Cruise/Mil telegraph unless EcoLoiter is explicitly toggled ON.
            // - Non-EW aircraft (CAP, Tankers, AEW): preserve player's currently set speed/telegraph.
            if (IsEwAutoRacetrackEligible(ac))
            {
                if (cfg.EcoLoiter)
                {
                    int loiterTel = ac.TacticalDoctrine != null ? ac.TacticalDoctrine.AircraftLoiterTelegraph.ResolvedValue : 1;
                    ac.setTelegraph(Mathf.Max(1, loiterTel));
                }
                else
                {
                    // Pick lowest telegraph >= 2 (Cruise) that keeps speed >= 355 kts for full RAT output
                    int targetTel = 2;
                    float[] machs = ac.Ap?._speedValuesInMach;
                    if (machs != null && machs.Length >= 3)
                    {
                        // Approximate speed of sound at 20,000-30,000 ft (~600 kts)
                        if (machs[1] * 600f < 355f)
                            targetTel = 3;
                    }
                    else if (ac._velocityInKnots > 10f && ac._velocityInKnots < 355f)
                    {
                        targetTel = 3;
                    }
                    ac.setTelegraph(targetTel);
                }
            }
        }

        private static bool TryFindNearestThreatVector(Aircraft rep, Vector3 center, out float threatX, out float threatZ)
        {
            threatX = 0f;
            threatZ = 0f;
            if (rep == null || rep._taskforce?.PlottingTable?.LocalVehicles == null)
                return false;

            var vehicles = rep._taskforce.PlottingTable.LocalVehicles;
            float bestDistSq = float.MaxValue;
            bool found = false;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase target = kv.Key;
                Vehicle v = kv.Value;
                if (target == null || target.IsDestroyed || target._taskforce == rep._taskforce || v == null || !v.HasLiveTrack)
                    continue;
                if (target.isSubmerged() || v.CurrentRelationship() != RelationsState.Hostile ||
                    v.KnownUnityPosition is not Vector3 vPos) continue;

                float dx = vPos.x - center.x;
                float dz = vPos.z - center.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    threatX = vPos.x;
                    threatZ = vPos.z;
                    found = true;
                }
            }
            return found;
        }

        private static ObjectBase FindObjectById(int uniqueId)
        {
            if (uniqueId == 0)
                return null;
            return Singleton<SceneCreator>.Instance?.FindObjectById(uniqueId);
        }

        private static Aircraft FindGroupRepresentative(int groupKey)
        {
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null)
                return null;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is Aircraft ac && ac._isInFlight && !ac.IsDestroyed && GetGroupKey(ac) == groupKey)
                    return ac;
            }
            return null;
        }
    }
}
