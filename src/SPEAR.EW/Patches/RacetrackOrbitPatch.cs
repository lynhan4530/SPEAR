#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    internal sealed class EwRacetrackOrbit : StateTemplate
    {
        public EwRacetrackOrbit(Aircraft aircraft, int priority)
            : base(aircraft, priority)
        {
        }

        public override void onEnter()
        {
            base.IsFinished = false;
            EwRacetrackManager.OnEnterRacetrack(_aircraft);
        }

        public override void onFixedUpdate()
        {
            if (_aircraft == null || _aircraft.IsDestroyed || !EwRacetrackManager.IsUnitInRacetrack(_aircraft))
            {
                base.IsFinished = true;
                return;
            }
            EwRacetrackManager.OnFixedUpdateRacetrack(_aircraft);
        }

        public override void onExit()
        {
            base.onExit();
            EwRacetrackManager.OnExitRacetrackState(_aircraft);
        }
    }

    [HarmonyPatch]
    internal static class RacetrackOrbitPatch
    {
        internal static bool DelegateJammerPositioningToAi;

        private static readonly AccessTools.FieldRef<Aircraft, Default> RefStateDefault =
            CreateFieldRef<Aircraft, Default>("state_default");

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");

        private static readonly AccessTools.FieldRef<AI, double> RefAiJammerPosCheckTime =
            CreateFieldRef<AI, double>("_jammerPosCheckTime");

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        [HarmonyPatch(typeof(Aircraft), "initStates")]
        [HarmonyPostfix]
        private static void AircraftInitStatesPostfix(Aircraft __instance)
        {
            if (__instance == null || __instance.StateMachine == null || RefStateDefault == null)
                return;

            Default defaultState = RefStateDefault(__instance);
            if (defaultState == null)
                return;

            EwRacetrackOrbit rtState = new EwRacetrackOrbit(__instance, 8);
            __instance.StateMachine.addAnyTransition(rtState, () =>
                __instance.StateMachine.CurrentState != rtState &&
                __instance.StateMachine.CurrentState != null &&
                __instance.StateMachine.CurrentState.Priority >= 9 &&
                EwRacetrackManager.ShouldEnterRacetrack(__instance));

            __instance.StateMachine.addTransition(rtState, defaultState, () =>
                rtState.IsFinished || !EwRacetrackManager.IsUnitInRacetrack(__instance));
        }

        [HarmonyPatch(typeof(ObjectBase), "setWaypointTask", typeof(GeoPosition), typeof(string), typeof(WaypointData.WaypointHeightState))]
        [HarmonyPrefix]
        private static void ObjectBaseSetWaypointTaskPrefix(ObjectBase __instance, GeoPosition geoPos, string name)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit)
                return;

            if (EwRacetrackManager._isIssuingRacetrackWaypoint)
                return;

            if (name != null && name.StartsWith(EwRacetrackManager.WaypointTagPrefix, StringComparison.Ordinal))
                return;

            if (DcmEwBridge.ShouldIgnoreWaypointForRacetrack(__instance, name))
            {
                if (__instance is Aircraft dcmAc && !dcmAc.IsDestroyed && EwRacetrackManager.IsUnitInRacetrack(dcmAc))
                    EwRacetrackManager.CancelRacetrackNow(dcmAc, clearArmedFlag: true);
                return;
            }

            if (__instance is Aircraft ac && !ac.IsDestroyed)
            {
                EwRacetrackManager.NotifyPlayerWaypointIssued(ac, geoPos);
            }
        }

        [HarmonyPatch(typeof(ObjectBase), "setOrder", typeof(Order.Type), typeof(ObjectBase), typeof(bool))]
        [HarmonyPostfix]
        private static void ObjectBaseSetOrderObjPostfix(ObjectBase __instance, Order.Type type)
        {
            HandleOrderCancelRacetrack(__instance, type);
        }

        [HarmonyPatch(typeof(ObjectBase), "setOrder", typeof(Order.Type), typeof(GeoPosition), typeof(bool))]
        [HarmonyPostfix]
        private static void ObjectBaseSetOrderGeoPostfix(ObjectBase __instance, Order.Type type)
        {
            HandleOrderCancelRacetrack(__instance, type);
        }

        private static void HandleOrderCancelRacetrack(ObjectBase unit, Order.Type type)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit)
                return;

            if (unit is Aircraft ac && !ac.IsDestroyed &&
                (type == Order.Type.ReturnToBase || type == Order.Type.Refuel))
            {
                EwRacetrackManager.CancelRacetrackNow(ac, clearArmedFlag: true);
            }
        }

        [HarmonyPatch(typeof(AI), "UpdateJammerPositioning")]
        [HarmonyPrefix]
        private static bool AiUpdateJammerPositioningPrefix(AI __instance)
        {
            if (DelegateJammerPositioningToAi || !EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit || !EwConfig.EnableEnemyAiEwRacetrack)
                return true;

            if (__instance == null || RefAiBaseObject == null || RefAiJammerPosCheckTime == null)
                return true;

            RefAiJammerPosCheckTime(__instance) = GameTime.missionElapsedTime + 2.0;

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

            float maxRangeUnity = primaryEcm._ecm._ep._maxRange;
            float maxRangeNm = maxRangeUnity * RacetrackAndShotCallerMath.UnityToNmi;

            // Strict fog-of-war parity: use only PlottingTable.LocalVehicles with live tracks
            if (!TryFindClosestLiveEnemyShip(owner, out ObjectBase closestShip, out float closestDistNm))
            {
                return false;
            }

            float estSamWezNm = EstimateEnemySamWezNm(closestShip);
            RacetrackAndShotCallerMath.ComputeEnemyAiStandoffDecision(
                closestDistNm,
                maxRangeNm,
                estSamWezNm,
                out bool shiftBack,
                out bool shiftForward,
                out float desiredStandoffNm,
                out RacetrackSizePreset aiPreset);

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(ac);
            if (cfg == null)
                return false;

            cfg.EnabledAtLastWaypoint = true;
            cfg.Preset = aiPreset;
            cfg.OrientationMode = RacetrackOrientationMode.Auto;

            Vector3 shipPos = closestShip.transform.position;
            Vector3 myPos = ac.transform.position;
            float dx = myPos.x - shipPos.x;
            float dz = myPos.z - shipPos.z;
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            float dirX = len > 0.01f ? dx / len : 0f;
            float dirZ = len > 0.01f ? dz / len : 1f;

            float desiredUnity = desiredStandoffNm * RacetrackAndShotCallerMath.NmiToUnity;
            Vector3 desiredAnchor = new Vector3(
                shipPos.x + dirX * desiredUnity,
                Mathf.Max(ac.DesiredAltitude.Value, 22000f * RacetrackAndShotCallerMath.FeetToUnityY),
                shipPos.z + dirZ * desiredUnity);

            if (!cfg.IsGroupActiveInRacetrack && ac.GetNumberOfWaypoints() == 0)
            {
                cfg.CenterUnity = desiredAnchor;
                cfg.AnchorAltitudeUnity = desiredAnchor.y;
                cfg.HasLiveCenter = true;
            }
            else if (shiftBack || shiftForward)
            {
                float deltaCenter = Vector3.Distance(cfg.CenterUnity, desiredAnchor) * RacetrackAndShotCallerMath.UnityToNmi;
                if (deltaCenter >= 6.0f)
                {
                    GeoPosition anchorGeo = Utils.worldPositionFromUnityToLongLat(desiredAnchor, Globals._currentCenterTile);
                    anchorGeo._height = desiredAnchor.y;
                    cfg.CenterUnity = desiredAnchor;
                    cfg.AnchorAltitudeUnity = desiredAnchor.y;
                    cfg.HasLiveCenter = true;

                    EwRacetrackManager.OnExitRacetrack(ac, isPermanentExit: false);
                    ac.setWaypointTask(anchorGeo, "EwAiStandoffShift", WaypointData.WaypointHeightState.Number);
                }
            }

            if (owner._weaponStatus != ObjectBase.WeaponStatus.Hold && closestDistNm <= maxRangeNm * 1.05f)
            {
                if (!primaryEcm.IsOn.Value)
                    primaryEcm.IsOn.Value = true;
                if (primaryEcm._associatedTarget == null && !primaryEcm._geoPositionTargeted)
                {
                    primaryEcm._associatedTarget = closestShip;
                    primaryEcm.Jams.Value = true;
                }
            }

            return false;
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

        private static bool TryFindClosestLiveEnemyShip(ObjectBase owner, out ObjectBase closest, out float closestDistNm)
        {
            closest = null;
            closestDistNm = float.MaxValue;
            var vehicles = owner?._taskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return false;

            Vector3 myPos = owner.transform.position;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle v = kv.Value;
                if (candidate == null || candidate.IsDestroyed || candidate._taskforce == owner._taskforce || v == null || !v.HasLiveTrack)
                    continue;
                if (!(candidate is Vessel) && !(candidate is LandUnit))
                    continue;

                Vector3 p = candidate.transform.position;
                float dx = p.x - myPos.x;
                float dz = p.z - myPos.z;
                float distNm = Mathf.Sqrt(dx * dx + dz * dz) * RacetrackAndShotCallerMath.UnityToNmi;
                if (distNm < closestDistNm)
                {
                    closestDistNm = distNm;
                    closest = candidate;
                }
            }
            return closest != null;
        }

        private static float EstimateEnemySamWezNm(ObjectBase ship)
        {
            if (ship == null)
                return 24.0f;

            // Fog-of-war safe fleet air-defense envelope estimate without reading hidden enemy ammo counts
            if (ship is Vessel)
                return 28.0f;
            return 16.0f;
        }
    }
}
