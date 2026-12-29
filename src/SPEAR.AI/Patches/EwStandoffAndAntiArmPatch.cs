#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Handles threat-WEZ-aware EW aircraft standoff positioning (taking over from
    /// RacetrackOrbitPatch via DelegateJammerPositioningToAi). Leaves SPEAR.EW's
    /// LandUnit EwCounterArmManager completely untouched.
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class EwStandoffAndAntiArmPatch
    {
        private const double JammerEvalIntervalSec = 1.5;
        private const float NormalShiftDeltaNm = 6.0f;
        private const float PullbackShiftDeltaNm = 4.0f;
        private const double MinShiftCooldownSec = 6.0;

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, double> RefAiJammerPosCheckTime =
            CreateFieldRef<AI, double>("_jammerPosCheckTime");

        private static readonly Dictionary<int, double> _lastStandoffShiftTime = new Dictionary<int, double>(32);
        private static double _lastGlobalTime = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _lastStandoffShiftTime.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void RemoveUnit(int unitId)
        {
            _lastStandoffShiftTime.Remove(unitId);
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. Threat-WEZ-aware EW aircraft standoff positioning (non-player)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "UpdateJammerPositioning")]
        [HarmonyPrefix]
        private static bool AiUpdateJammerPositioningPrefix(AI __instance)
        {
            if (!AiPlugin.IsActive || !EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit || !EwConfig.EnableEnemyAiEwRacetrack)
                return true;

            if (__instance == null || RefAiBaseObject == null || RefAiJammerPosCheckTime == null)
                return true;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            RefAiJammerPosCheckTime(__instance) = now + JammerEvalIntervalSec;

            ObjectBase owner = RefAiBaseObject(__instance);
            if (owner == null || owner.IsDestroyed || owner._taskforce == Globals._playerTaskforce)
                return true;

            if (DcmEwBridge.ShouldYieldPositioning(owner, count: true))
                return false;

            if (!(owner is Aircraft ac) || !ac._isInFlight || !owner.HasRole(ObjectBaseParameters.UnitRoles.EW))
                return true;

            SensorSystemECM primaryEcm = FindPrimaryOffensiveEcm(owner);
            if (primaryEcm == null)
                return false;

            float maxRangeNm = primaryEcm._ecm._ep._maxRange * RacetrackAndShotCallerMath.UnityToNmi;

            // Strict fog-of-war parity: live PlottingTable tracks only (never hidden enemy ammo counts).
            bool hasLiveTrack = TryFindClosestLiveEnemySamThreat(
                owner,
                out ObjectBase closestThreat,
                out Vector3 closestKnownPos,
                out bool closestIsIdentified,
                out float closestDistNm);

            bool hasRwrLockOrLaunch = HasActiveRwrLockOrLaunch(
                ac,
                out bool rwrHasKnownPos,
                out Vector3 rwrKnownPos,
                out bool rwrIdentified,
                out float rwrCatalogRangeNm,
                out bool rwrIsVessel,
                out float rwrDistNm,
                out float rwrBearingDeg);

            if (!hasLiveTrack && !hasRwrLockOrLaunch)
                return false;

            float estSamWezNm;
            Vector3 anchorThreatPos;
            float evalDistNm;
            bool useBearingOnlyPullback = false;

            if (hasRwrLockOrLaunch && !rwrHasKnownPos)
            {
                // Bearing-only RWR lock/launch (no plotted track yet): pull back opposite the RWR bearing
                // using conservative fallback WEZ — never peek hidden emitter coordinates.
                estSamWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(false, isVessel: true, 0f);
                evalDistNm = hasLiveTrack ? closestDistNm : estSamWezNm * 0.75f;
                float toThreatRad = AiSignatureAndDefenseMath.Wrap360(rwrBearingDeg) * Mathf.Deg2Rad;
                Vector3 myPosNow = ac.transform.position;
                anchorThreatPos = new Vector3(
                    myPosNow.x + Mathf.Sin(toThreatRad) * (estSamWezNm * RacetrackAndShotCallerMath.NmiToUnity),
                    myPosNow.y,
                    myPosNow.z + Mathf.Cos(toThreatRad) * (estSamWezNm * RacetrackAndShotCallerMath.NmiToUnity));
                useBearingOnlyPullback = true;
            }
            else if (hasRwrLockOrLaunch && (!hasLiveTrack || rwrDistNm < closestDistNm))
            {
                estSamWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(
                    rwrIdentified, rwrIsVessel, rwrCatalogRangeNm);
                anchorThreatPos = rwrKnownPos;
                evalDistNm = rwrDistNm;
            }
            else
            {
                float catalogSamRangeNm = closestIsIdentified ? ReadStaticSamMaxRangeNm(closestThreat) : 0f;
                estSamWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(
                    closestIsIdentified, closestThreat is Vessel, catalogSamRangeNm);
                anchorThreatPos = closestKnownPos;
                evalDistNm = closestDistNm;
            }

            EwStandoffDecision decision = AiSignatureAndDefenseMath.ComputeEwStandoffDecision(
                hasRwrLockOrLaunch,
                evalDistNm,
                estSamWezNm,
                maxRangeNm);

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(ac);
            if (cfg == null)
                return false;

            cfg.EnabledAtLastWaypoint = true;
            cfg.Preset = decision.UseTightPreset ? RacetrackSizePreset.Tight : RacetrackSizePreset.Standard;
            cfg.OrientationMode = RacetrackOrientationMode.Auto;

            Vector3 myPos = ac.transform.position;
            float dx = myPos.x - anchorThreatPos.x;
            float dz = myPos.z - anchorThreatPos.z;
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            float dirX = len > 0.01f ? dx / len : 0f;
            float dirZ = len > 0.01f ? dz / len : 1f;

            float desiredUnity = decision.DesiredStandoffNm * RacetrackAndShotCallerMath.NmiToUnity;
            Vector3 desiredAnchor = new Vector3(
                anchorThreatPos.x + dirX * desiredUnity,
                Mathf.Max(ac.DesiredAltitude.Value, 22000f * RacetrackAndShotCallerMath.FeetToUnityY),
                anchorThreatPos.z + dirZ * desiredUnity);

            if (!cfg.IsGroupActiveInRacetrack && ac.GetNumberOfWaypoints() == 0 && !useBearingOnlyPullback)
            {
                cfg.CenterUnity = desiredAnchor;
                cfg.AnchorAltitudeUnity = desiredAnchor.y;
                cfg.HasLiveCenter = true;
            }
            else if (decision.Action == EwStandoffAction.EmergencyPullback ||
                     decision.Action == EwStandoffAction.ShiftBack ||
                     decision.Action == EwStandoffAction.ShiftForward)
            {
                bool shiftReady = !_lastStandoffShiftTime.TryGetValue(ac.UniqueID, out double lastShift) ||
                                  (now - lastShift) >= MinShiftCooldownSec;
                float minDelta = decision.Action == EwStandoffAction.EmergencyPullback
                    ? PullbackShiftDeltaNm
                    : NormalShiftDeltaNm;
                float deltaCenterNm = Vector3.Distance(cfg.CenterUnity, desiredAnchor) * RacetrackAndShotCallerMath.UnityToNmi;
                if (shiftReady && deltaCenterNm >= minDelta)
                {
                    GeoPosition anchorGeo = Utils.worldPositionFromUnityToLongLat(desiredAnchor, Globals._currentCenterTile);
                    anchorGeo._height = desiredAnchor.y;
                    cfg.CenterUnity = desiredAnchor;
                    cfg.AnchorAltitudeUnity = desiredAnchor.y;
                    cfg.HasLiveCenter = true;
                    _lastStandoffShiftTime[ac.UniqueID] = now;

                    EwRacetrackManager.OnExitRacetrack(ac, isPermanentExit: false);
                    // Replace stale shift waypoints instead of appending unboundedly.
                    ac.RemoveWaypoints();
                    ac.setWaypointTask(anchorGeo, "EwAiStandoffShift", WaypointData.WaypointHeightState.Number);
                }
            }

            if (hasLiveTrack && owner._weaponStatus != ObjectBase.WeaponStatus.Hold && closestDistNm <= maxRangeNm * 1.05f)
            {
                if (!primaryEcm.IsOn.Value)
                    primaryEcm.IsOn.Value = true;
                if (primaryEcm._associatedTarget == null && !primaryEcm._geoPositionTargeted)
                {
                    primaryEcm._associatedTarget = closestThreat;
                    primaryEcm.Jams.Value = true;
                }
            }

            return false;
        }

        private static bool HasActiveRwrLockOrLaunch(
            Aircraft ac,
            out bool hasKnownPos,
            out Vector3 knownPos,
            out bool isIdentified,
            out float catalogRangeNm,
            out bool isVessel,
            out float distNm,
            out float bearingDeg)
        {
            hasKnownPos = false;
            knownPos = Vector3.zero;
            isIdentified = false;
            catalogRangeNm = 0f;
            isVessel = true;
            distNm = float.PositiveInfinity;
            bearingDeg = 0f;
            if (!AiObservationHelper.IsEwWarningActive)
                return false;

            List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
            warnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(ac, warnings);

            Vector3 myPos = ac.transform.position;
            bool found = false;
            int bestRank = -1;
            float bestStrength = float.NegativeInfinity;

            for (int i = 0; i < warnings.Count; i++)
            {
                RadarWarningSnapshot snap = warnings[i];
                if (snap.State != WarningThreatState.Lock &&
                    snap.State != WarningThreatState.Launch &&
                    snap.State != WarningThreatState.Pitbull)
                {
                    continue;
                }

                // Only read emitter position from own taskforce PlottingTable — never peek unplotted enemy coordinates.
                ObjectBase src = snap.SourceRadar?._baseObject;
                Vehicle plot = (src != null && !src.IsDestroyed && ac._taskforce != null)
                    ? src.GetMapVehicle(ac._taskforce)
                    : null;

                bool plotted = plot != null && plot.HasLiveTrack && plot.KnownUnityPosition.HasValue;
                if (plotted)
                {
                    Vector3 p = plot.KnownUnityPosition.Value;
                    float dNm = Vector3.Distance(myPos, p) * RacetrackAndShotCallerMath.UnityToNmi;
                    int rank = (int)snap.State;
                    if (!hasKnownPos || rank > bestRank || (rank == bestRank && dNm < distNm))
                    {
                        hasKnownPos = true;
                        knownPos = p;
                        distNm = dNm;
                        isVessel = src is Vessel;
                        isIdentified = plot.Identified.Value;
                        catalogRangeNm = isIdentified ? ReadStaticSamMaxRangeNm(src) : 0f;
                        bearingDeg = snap.TrueDisplayBearingDeg;
                        bestRank = rank;
                        bestStrength = snap.Strength;
                        found = true;
                    }
                }
                else if (!hasKnownPos && float.IsFinite(snap.TrueDisplayBearingDeg))
                {
                    int rank = (int)snap.State;
                    if (rank > bestRank || (rank == bestRank && snap.Strength > bestStrength))
                    {
                        bearingDeg = snap.TrueDisplayBearingDeg;
                        bestRank = rank;
                        bestStrength = snap.Strength;
                        found = true;
                    }
                }
            }
            warnings.Clear();
            return found;
        }

        private static SensorSystemECM FindPrimaryOffensiveEcm(ObjectBase owner)
        {
            var ecms = owner?._obp?._ecmSystems;
            if (ecms == null)
                return null;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && !e.IsDestroyed && !e.Inoperable.Value && e._ecm?._ep != null)
                {
                    var t = e._ecm._ep._type;
                    if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                        return e;
                }
            }
            return null;
        }

        private static bool IsIdentifiedOnPlottingTable(ObjectBase observer, ObjectBase target)
        {
            if (observer?._taskforce == null || target == null)
                return false;
            Vehicle v = target.GetMapVehicle(observer._taskforce);
            return v != null && v.Identified.Value;
        }

        private static bool TryFindClosestLiveEnemySamThreat(
            ObjectBase owner,
            out ObjectBase closest,
            out Vector3 closestKnownPos,
            out bool closestIdentified,
            out float closestDistNm)
        {
            closest = null;
            closestKnownPos = Vector3.zero;
            closestIdentified = false;
            closestDistNm = float.MaxValue;
            var vehicles = owner?._taskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return false;

            Vector3 myPos = owner.transform.position;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle v = kv.Value;
                if (candidate == null || candidate.IsDestroyed || candidate._taskforce == owner._taskforce ||
                    v == null || !v.HasLiveTrack || !v.KnownUnityPosition.HasValue)
                {
                    continue;
                }
                if (!(candidate is Vessel) && !(candidate is LandUnit))
                    continue;

                Vector3 p = v.KnownUnityPosition.Value;
                float dx = p.x - myPos.x;
                float dz = p.z - myPos.z;
                float distNm = Mathf.Sqrt(dx * dx + dz * dz) * RacetrackAndShotCallerMath.UnityToNmi;
                if (distNm < closestDistNm)
                {
                    closestDistNm = distNm;
                    closest = candidate;
                    closestKnownPos = p;
                    closestIdentified = v.Identified.Value;
                }
            }
            return closest != null;
        }

        /// <summary>
        /// Reads only static catalog missile launch range metadata for an identified platform;
        /// never inspects remaining magazine/container ammo counts.
        /// </summary>
        private static float ReadStaticSamMaxRangeNm(ObjectBase identifiedTarget)
        {
            var launchers = identifiedTarget?._obp?._launcherWeapons;
            if (launchers == null)
                return 0f;

            float maxNm = 0f;
            for (int i = 0; i < launchers.Count; i++)
            {
                WeaponSystemLauncher launcher = launchers[i];
                AmmunitionParameters ap = launcher?._ammunitionOnWeapon?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;

                bool isSam = ap._targetType == Ammunition.Target.AAW ||
                             (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
                if (!isSam)
                    continue;

                float rangeNm = ap._maxLaunchRangeInMiles;
                if (float.IsFinite(rangeNm) && rangeNm > maxNm)
                    maxNm = rangeNm;
            }
            return maxNm;
        }
    }
}
