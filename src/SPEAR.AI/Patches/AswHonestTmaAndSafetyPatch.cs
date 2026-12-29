#nullable disable
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Removes ground-truth peeks and _enemiesInvestigatingThisUnit omniscience from submarine
    /// depth/spotted/launch-safety checks and surface/submarine TMA &amp; ASW classification states:
    /// - Submarine.SafeToGoShallow(), AI.NearestThreatDistanceNM(), AI.BelievesSpotted(),
    ///   AI.SafeToFireCruiseMissile(), and AI.LaunchLikelySeen().
    /// - VesselStates.BuildContactSolution, SubmarineStates.BuildContactSolution,
    ///   VesselStates.ClassifySubmergedContact (including EMCON active-sonar gate and safe
    ///   TryGetValue lookup), and VesselStates.IdentifySubmergedContact (including onExit typo fix).
    /// </summary>
    [HarmonyPatch]
    internal static class AswHonestTmaAndSafetyPatch
    {
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");

        private static readonly AccessTools.FieldRef<VesselStates.BuildContactSolution, Vessel> RefVesselBcsVessel =
            AccessTools.FieldRefAccess<VesselStates.BuildContactSolution, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.BuildContactSolution, ObjectBase> RefVesselBcsTarget =
            AccessTools.FieldRefAccess<VesselStates.BuildContactSolution, ObjectBase>("_objectToAttack");
        private static readonly AccessTools.FieldRef<VesselStates.BuildContactSolution, double> RefVesselBcsTurnTime =
            AccessTools.FieldRefAccess<VesselStates.BuildContactSolution, double>("_turnTime");
        private static readonly AccessTools.FieldRef<VesselStates.BuildContactSolution, float> RefVesselBcsTurnInterval =
            AccessTools.FieldRefAccess<VesselStates.BuildContactSolution, float>("_turnInterval");
        private static readonly AccessTools.FieldRef<VesselStates.BuildContactSolution, float> RefVesselBcsAngle =
            AccessTools.FieldRefAccess<VesselStates.BuildContactSolution, float>("_angle");
        private static readonly AccessTools.FieldRef<VesselStates.BuildContactSolution, bool> RefVesselBcsInRange =
            AccessTools.FieldRefAccess<VesselStates.BuildContactSolution, bool>("_inRange");

        private static readonly AccessTools.FieldRef<SubmarineStates.BuildContactSolution, Submarine> RefSubBcsSub =
            AccessTools.FieldRefAccess<SubmarineStates.BuildContactSolution, Submarine>("_submarine");
        private static readonly AccessTools.FieldRef<SubmarineStates.BuildContactSolution, ObjectBase> RefSubBcsTarget =
            AccessTools.FieldRefAccess<SubmarineStates.BuildContactSolution, ObjectBase>("_objectToAttack");
        private static readonly AccessTools.FieldRef<SubmarineStates.BuildContactSolution, double> RefSubBcsTurnTime =
            AccessTools.FieldRefAccess<SubmarineStates.BuildContactSolution, double>("_turnTime");
        private static readonly AccessTools.FieldRef<SubmarineStates.BuildContactSolution, float> RefSubBcsTurnInterval =
            AccessTools.FieldRefAccess<SubmarineStates.BuildContactSolution, float>("_turnInterval");
        private static readonly AccessTools.FieldRef<SubmarineStates.BuildContactSolution, float> RefSubBcsAngle =
            AccessTools.FieldRefAccess<SubmarineStates.BuildContactSolution, float>("_angle");
        private static readonly AccessTools.FieldRef<SubmarineStates.BuildContactSolution, bool> RefSubBcsInRange =
            AccessTools.FieldRefAccess<SubmarineStates.BuildContactSolution, bool>("_inRange");

        private static readonly AccessTools.FieldRef<VesselStates.ClassifySubmergedContact, Vessel> RefClassifyVessel =
            AccessTools.FieldRefAccess<VesselStates.ClassifySubmergedContact, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.ClassifySubmergedContact, ObjectBase> RefClassifyTarget =
            AccessTools.FieldRefAccess<VesselStates.ClassifySubmergedContact, ObjectBase>("_objectToClassify");

        private static readonly AccessTools.FieldRef<VesselStates.IdentifySubmergedContact, Vessel> RefIdentifyVessel =
            AccessTools.FieldRefAccess<VesselStates.IdentifySubmergedContact, Vessel>("_vessel");
        private static readonly AccessTools.FieldRef<VesselStates.IdentifySubmergedContact, ObjectBase> RefIdentifyTarget =
            AccessTools.FieldRefAccess<VesselStates.IdentifySubmergedContact, ObjectBase>("_objectToIdentify");
        private static readonly AccessTools.FieldRef<VesselStates.IdentifySubmergedContact, double> RefIdentifyTurnTime =
            AccessTools.FieldRefAccess<VesselStates.IdentifySubmergedContact, double>("_turnTime");
        private static readonly AccessTools.FieldRef<VesselStates.IdentifySubmergedContact, float> RefIdentifyTurnInterval =
            AccessTools.FieldRefAccess<VesselStates.IdentifySubmergedContact, float>("_turnInterval");
        private static readonly AccessTools.FieldRef<VesselStates.IdentifySubmergedContact, float> RefIdentifyAngle =
            AccessTools.FieldRefAccess<VesselStates.IdentifySubmergedContact, float>("_angle");

        // -----------------------------------------------------------------
        // 1. Honest Submarine / AI threat distance, spotted & launch checks
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), nameof(AI.NearestThreatDistanceNM))]
        [HarmonyPrefix]
        private static bool NearestThreatDistanceNmPrefix(AI __instance, ref float __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null)
            {
                __result = float.MaxValue;
                return false;
            }

            PlottingTable table = host._taskforce?.PlottingTable;
            if (table == null)
            {
                __result = float.MaxValue;
                return false;
            }

            float minDistSq = float.MaxValue;
            Vector3 ownPos = host.transform.position;

            // Strictly own-taskforce PlottingTable estimates (never _enemiesInvestigatingThisUnit or raw transform.position).
            Dictionary<ObjectBase, UnitInternalContact> contacts = __instance._internalContacts;
            if (contacts != null)
            {
                foreach (KeyValuePair<ObjectBase, UnitInternalContact> kv in contacts)
                {
                    ObjectBase key = kv.Key;
                    UnitInternalContact ic = kv.Value;
                    if (key == null || key.IsDestroyed || !key.isUnit() || ic == null)
                        continue;

                    if (!ic._detected && ic._contactLostTimer > 300f)
                        continue;

                    Vehicle v = table.VehicleForObject(key);
                    if (v == null || !v.KnownUnityPosition.HasValue)
                        continue;

                    float distSq = (v.KnownUnityPosition.Value - ownPos).sqrMagnitude;
                    if (distSq < minDistSq)
                        minDistSq = distSq;
                }
            }

            Torpedo torp = host.ThreatingTorpedo;
            if (torp != null && !torp.IsDestroyed)
            {
                Vehicle tv = table.VehicleForObject(torp);
                if (tv != null && tv.KnownUnityPosition.HasValue)
                {
                    float torpDistSq = (tv.KnownUnityPosition.Value - ownPos).sqrMagnitude;
                    if (torpDistSq < minDistSq)
                        minDistSq = torpDistSq;
                }
            }

            __result = minDistSq == float.MaxValue
                ? float.MaxValue
                : Mathf.Sqrt(minDistSq) * AiAswMath.UnityToNmi;
            return false;
        }

        [HarmonyPatch(typeof(AI), nameof(AI.BelievesSpotted))]
        [HarmonyPrefix]
        private static bool BelievesSpottedPrefix(AI __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            __result = host != null && host.ThreatingTorpedo != null && !host.ThreatingTorpedo.IsDestroyed;
            return false;
        }

        [HarmonyPatch(typeof(AI), nameof(AI.SafeToFireCruiseMissile))]
        [HarmonyPrefix]
        private static bool SafeToFireCruiseMissilePrefix(AI __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || (host.ThreatingTorpedo != null && !host.ThreatingTorpedo.IsDestroyed))
            {
                __result = false;
                return false;
            }

            __result = __instance.NearestThreatDistanceNM() > 15f;
            return false;
        }

        [HarmonyPatch(typeof(Submarine), nameof(Submarine.SafeToGoShallow))]
        [HarmonyPrefix]
        private static bool SubmarineSafeToGoShallowPrefix(Submarine __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            AI ai = __instance._ai;
            if (ai == null ||
                ai._objectToAttack != null ||
                ai._objectToClassify != null ||
                ai._objectToIdentify != null)
            {
                __result = false;
                return false;
            }

            __result = ai.NearestThreatDistanceNM() > 20f;
            return false;
        }

        [HarmonyPatch(typeof(AI), nameof(AI.LaunchLikelySeen))]
        [HarmonyPrefix]
        private static bool LaunchLikelySeenPrefix(AI __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            PlottingTable table = host?._taskforce?.PlottingTable;
            if (host == null || table == null || table.LocalVehicles == null)
            {
                __result = false;
                return false;
            }

            Vector3 ownPos = host.transform.position;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase obj = kv.Key;
                Vehicle veh = kv.Value;
                if (obj == null || obj.IsDestroyed || !obj.HasControl || veh == null || !veh.KnownUnityPosition.HasValue)
                    continue;

                if (veh.CurrentRelationship() != RelationsState.Hostile)
                    continue;

                bool isAir = obj.IsAirUnit;
                if (!isAir && !(obj is Vessel))
                    continue;

                float rangeNm = (veh.KnownUnityPosition.Value - ownPos).magnitude * AiAswMath.UnityToNmi;
                if (AiAswMath.IsLaunchLikelySeenFromTrack(isAir, rangeNm))
                {
                    __result = true;
                    return false;
                }
            }

            __result = false;
            return false;
        }

        // -----------------------------------------------------------------
        // 2. VesselStates.BuildContactSolution (plotted track only)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(VesselStates.BuildContactSolution), nameof(VesselStates.BuildContactSolution.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool VesselBuildContactSolutionFixedUpdatePrefix(VesselStates.BuildContactSolution __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefVesselBcsVessel == null)
                return true;

            Vessel vessel = RefVesselBcsVessel(__instance);
            if (vessel == null || vessel._ai == null || vessel._ai._objectToAttack == null)
                return false;

            ObjectBase target = RefVesselBcsTarget != null ? RefVesselBcsTarget(__instance) : null;
            if (target == null || target != vessel._ai._objectToAttack)
            {
                target = vessel._ai._objectToAttack;
                if (RefVesselBcsTarget != null)
                    RefVesselBcsTarget(__instance) = target;
            }

            double now = GameTime.missionElapsedTime;
            float interval = RefVesselBcsTurnInterval != null ? RefVesselBcsTurnInterval(__instance) : 300f;
            if (RefVesselBcsTurnTime != null && RefVesselBcsAngle != null && now - RefVesselBcsTurnTime(__instance) > (double)interval)
            {
                RefVesselBcsTurnTime(__instance) = now;
                RefVesselBcsAngle(__instance) = 0f - RefVesselBcsAngle(__instance);
            }

            EnablePassiveTowedSonar(vessel);

            Vehicle veh = vessel._taskforce?.PlottingTable?.VehicleForObject(target);
            if (veh == null || !veh.KnownUnityPosition.HasValue)
            {
                // No plotted track position: hold current TMA leg cleanly without omniscient homing.
                vessel.setTelegraph(1);
                vessel.setRudderAngle(0f);
                return false;
            }

            bool inRange = RefVesselBcsInRange == null || RefVesselBcsInRange(__instance);
            float estSpeedKts = AiAswMath.ComputeEstimatedSpeedKnots(veh.UnityVelocityVector.magnitude);
            if (inRange)
                vessel.setTelegraph(estSpeedKts > 19.5f ? 2 : 1);
            else
                vessel.setTelegraph(3);

            float angle = RefVesselBcsAngle != null ? RefVesselBcsAngle(__instance) : 90f;
            float yaw = 0f - Utils.calculateYawToTarget(
                vessel.transform.forward,
                vessel.transform.position,
                veh.KnownUnityPosition.Value);
            if (inRange)
                yaw = Utils.WrapAngle(yaw + angle);

            vessel.setRudderAngle(AiAswMath.ApplyRudderDeadbandClamp(yaw, 25f));
            return false;
        }

        // -----------------------------------------------------------------
        // 3. SubmarineStates.BuildContactSolution (plotted track + own layer only)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(SubmarineStates.BuildContactSolution), nameof(SubmarineStates.BuildContactSolution.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool SubmarineBuildContactSolutionFixedUpdatePrefix(SubmarineStates.BuildContactSolution __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSubBcsSub == null)
                return true;

            Submarine sub = RefSubBcsSub(__instance);
            if (sub == null || sub._ai == null || sub._ai._objectToAttack == null)
                return false;

            ObjectBase target = RefSubBcsTarget != null ? RefSubBcsTarget(__instance) : null;
            if (target == null || target != sub._ai._objectToAttack)
            {
                target = sub._ai._objectToAttack;
                if (RefSubBcsTarget != null)
                    RefSubBcsTarget(__instance) = target;
            }

            double now = GameTime.missionElapsedTime;
            float interval = RefSubBcsTurnInterval != null ? RefSubBcsTurnInterval(__instance) : 300f;
            if (RefSubBcsTurnTime != null && RefSubBcsAngle != null && now - RefSubBcsTurnTime(__instance) > (double)interval)
            {
                RefSubBcsTurnTime(__instance) = now;
                RefSubBcsAngle(__instance) = 0f - RefSubBcsAngle(__instance);
            }

            EnablePassiveTowedSonar(sub);

            Vehicle veh = sub._taskforce?.PlottingTable?.VehicleForObject(target);
            if (veh == null || !veh.KnownUnityPosition.HasValue)
            {
                sub.setTelegraph(1);
                sub.setRudderAngle(0f);
                return false;
            }

            bool inRange = RefSubBcsInRange == null || RefSubBcsInRange(__instance);
            float estSpeedKts = AiAswMath.ComputeEstimatedSpeedKnots(veh.UnityVelocityVector.magnitude);
            if (inRange)
                sub.setTelegraph(estSpeedKts > 19.5f ? 2 : 1);
            else
                sub.setTelegraph(3);

            // Own bathythermograph layer depth + contact's detected/classified depth estimate only.
            float ownLayerHeight = Singleton<Environment>.Instance != null
                ? Singleton<Environment>.Instance.getLayerHeight(sub._geoPosition)
                : 0f;
            bool hasDepthEstimate = veh.Altitude.HasValue;
            float estDepthUnity = hasDepthEstimate ? veh.Altitude.Value.Value.Estimate : 0f;

            if (ownLayerHeight < 0f)
            {
                if (hasDepthEstimate)
                {
                    if (estDepthUnity > ownLayerHeight)
                        sub.setPresetDepth(3);
                    else if (estDepthUnity < ownLayerHeight)
                        sub.setPresetDepth(4);
                }
                else
                {
                    sub.setPresetDepth(3);
                }
            }
            else if (hasDepthEstimate && estDepthUnity > -0.1360713f)
            {
                sub.setPresetDepth(2);
            }
            else
            {
                sub.setPresetDepth(3);
            }

            float angle = RefSubBcsAngle != null ? RefSubBcsAngle(__instance) : 90f;
            float yaw = 0f - Utils.calculateYawToTarget(
                sub.transform.forward,
                sub.transform.position,
                veh.KnownUnityPosition.Value);
            if (inRange)
                yaw = Utils.WrapAngle(yaw + angle);

            sub.setRudderAngle(AiAswMath.ApplyRudderDeadbandClamp(yaw, 25f));
            return false;
        }

        // -----------------------------------------------------------------
        // 4. VesselStates.ClassifySubmergedContact (plotted track + EMCON + TryGetValue)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(VesselStates.ClassifySubmergedContact), nameof(VesselStates.ClassifySubmergedContact.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool ClassifySubmergedContactFixedUpdatePrefix(VesselStates.ClassifySubmergedContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefClassifyVessel == null)
                return true;

            Vessel vessel = RefClassifyVessel(__instance);
            if (vessel == null || vessel._ai == null || vessel._ai._objectToClassify == null)
                return false;

            ObjectBase target = RefClassifyTarget != null ? RefClassifyTarget(__instance) : null;
            if (target == null || target != vessel._ai._objectToClassify)
            {
                target = vessel._ai._objectToClassify;
                if (RefClassifyTarget != null)
                    RefClassifyTarget(__instance) = target;
            }

            // Honor EMCON before turning active sonar ON.
            if (!vessel.Emcon.Value && vessel.CanAutomaticallyBreakForcedEmcon() && vessel._obp?._activeSonarSystems != null)
            {
                List<SensorSystemSonar> activeSonars = vessel._obp._activeSonarSystems;
                for (int i = 0; i < activeSonars.Count; i++)
                {
                    SensorSystemSonar sonarSys = activeSonars[i];
                    if (sonarSys != null && !sonarSys.Inoperable.Value && sonarSys._sonar != null && !sonarSys._sonar.IsActive.Value)
                        sonarSys._sonar.IsActive.Value = true;
                }
            }

            EnablePassiveTowedSonar(vessel);

            Vehicle veh = vessel._taskforce?.PlottingTable?.VehicleForObject(target);
            if (veh == null || !veh.KnownUnityPosition.HasValue)
            {
                vessel.setTelegraph(1);
                vessel.setRudderAngle(0f);
                return false;
            }

            Vector3 estPos = veh.KnownUnityPosition.Value;
            Vector3 ownPos = vessel.transform.position;
            bool closeEnough = (estPos - ownPos).sqrMagnitude < __instance._closeToDistSq;
            if (!closeEnough)
            {
                vessel.setTelegraph(5);
            }
            else
            {
                float estSpeedKts = AiAswMath.ComputeEstimatedSpeedKnots(veh.UnityVelocityVector.magnitude);
                vessel.setTelegraph(estSpeedKts > 19.5f ? 2 : 1);
            }

            float yaw = 0f - Utils.calculateYawToTarget(vessel.transform.forward, ownPos, estPos);
            if (closeEnough &&
                vessel._ai._internalContacts != null &&
                vessel._ai._internalContacts.TryGetValue(target, out UnitInternalContact ic) &&
                ic != null &&
                ic._signalValue > 10f)
            {
                if (ic._signalValue > 20f)
                {
                    if (yaw > vessel._sonarBaffles.x - 10f || yaw < vessel._sonarBaffles.y + 10f)
                    {
                        if (yaw > vessel._sonarBaffles.x - 10f)
                            yaw -= vessel._sonarBaffles.x - 5f;
                        else if (yaw < vessel._sonarBaffles.y + 10f)
                            yaw -= vessel._sonarBaffles.y + 5f;
                        yaw /= 2f;
                    }
                    else
                    {
                        yaw = 0f - Utils.calculateYawToTarget(vessel.transform.forward, estPos, ownPos);
                    }
                }
                else if (yaw > vessel._sonarBaffles.x - 10f || yaw < vessel._sonarBaffles.y + 10f)
                {
                    if (yaw > vessel._sonarBaffles.x - 10f)
                        yaw -= vessel._sonarBaffles.x - 5f;
                    else if (yaw < vessel._sonarBaffles.y + 10f)
                        yaw -= vessel._sonarBaffles.y + 5f;
                    yaw /= 2f;
                }
                else
                {
                    // Match estimated track course from PlottingTable velocity (never target.transform.eulerAngles.y).
                    Vector3 estVel = veh.UnityVelocityVector;
                    if (estVel.x * estVel.x + estVel.z * estVel.z > 1e-8f)
                    {
                        float estHeadingDeg = Mathf.Atan2(estVel.x, estVel.z) * Mathf.Rad2Deg;
                        yaw = Utils.WrapAngle(estHeadingDeg - vessel.transform.eulerAngles.y);
                    }
                    else
                    {
                        yaw = 0f;
                    }
                }
            }

            vessel.setRudderAngle(AiAswMath.ApplyRudderDeadbandClamp(yaw, 25f));
            return false;
        }

        // -----------------------------------------------------------------
        // 5. VesselStates.IdentifySubmergedContact (plotted track + onExit typo fix)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(VesselStates.IdentifySubmergedContact), nameof(VesselStates.IdentifySubmergedContact.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool IdentifySubmergedContactFixedUpdatePrefix(VesselStates.IdentifySubmergedContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefIdentifyVessel == null)
                return true;

            Vessel vessel = RefIdentifyVessel(__instance);
            if (vessel == null || vessel._ai == null || vessel._ai._objectToIdentify == null)
                return false;

            ObjectBase target = RefIdentifyTarget != null ? RefIdentifyTarget(__instance) : null;
            if (target == null || target != vessel._ai._objectToIdentify)
            {
                target = vessel._ai._objectToIdentify;
                if (RefIdentifyTarget != null)
                    RefIdentifyTarget(__instance) = target;
            }

            double now = GameTime.missionElapsedTime;
            float interval = RefIdentifyTurnInterval != null ? RefIdentifyTurnInterval(__instance) : 300f;
            if (RefIdentifyTurnTime != null && RefIdentifyAngle != null && now - RefIdentifyTurnTime(__instance) > (double)interval)
            {
                RefIdentifyTurnTime(__instance) = now;
                RefIdentifyAngle(__instance) = 0f - RefIdentifyAngle(__instance);
            }

            EnablePassiveTowedSonar(vessel);

            Vehicle veh = vessel._taskforce?.PlottingTable?.VehicleForObject(target);
            if (veh == null || !veh.KnownUnityPosition.HasValue)
            {
                vessel.setRudderAngle(0f);
                return false;
            }

            float angle = RefIdentifyAngle != null ? RefIdentifyAngle(__instance) : 60f;
            float yaw = Utils.WrapAngle(
                0f - Utils.calculateYawToTarget(
                    vessel.transform.forward,
                    vessel.transform.position,
                    veh.KnownUnityPosition.Value) + angle);

            vessel.setRudderAngle(AiAswMath.ApplyRudderDeadbandClamp(yaw, 25f));
            return false;
        }

        [HarmonyPatch(typeof(VesselStates.IdentifySubmergedContact), nameof(VesselStates.IdentifySubmergedContact.onExit))]
        [HarmonyPrefix]
        private static bool IdentifySubmergedContactOnExitPrefix(VesselStates.IdentifySubmergedContact __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefIdentifyVessel == null || RefIdentifyTarget == null)
                return true;

            Vessel vessel = RefIdentifyVessel(__instance);
            ObjectBase target = RefIdentifyTarget(__instance);
            if (vessel?._ai != null && vessel._ai._objectToIdentify == target)
                vessel._ai._objectToIdentify = null;

            return false;
        }

        private static void EnablePassiveTowedSonar(ObjectBase unit)
        {
            if (unit == null || !unit.HasTowedSonar() || unit._obp?._towedSonarSystems == null)
                return;

            List<SensorSystemSonar> towed = unit._obp._towedSonarSystems;
            for (int i = 0; i < towed.Count; i++)
            {
                SensorSystemSonar s = towed[i];
                if (s != null && !s._wasSetOn && !s.Inoperable.Value && !s.IsActiveSensor)
                    s.Enable();
            }
        }
    }
}
