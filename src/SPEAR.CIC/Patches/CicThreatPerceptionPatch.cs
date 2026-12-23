#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.CIC.Patches
{
    /// <summary>
    /// Removes psychic missile/torpedo target peeking from ObjectBase.isDangerous,
    /// fixes AI.OrientPriority so passing/receding weapons cannot cut ahead of ordered targets,
    /// runs the separate surface/subsurface orient lane, and guards AI.ProcessContacts against
    /// a null SensorEcho._objectBase dereference.
    /// </summary>
    [HarmonyPatch]
    internal static class CicThreatPerceptionPatch
    {
        private static readonly AccessTools.FieldRef<AI, ObjectBase> AiHost =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");

        private static readonly AccessTools.FieldRef<AI, HashSet<int>> AiOrderedTargets =
            AccessTools.FieldRefAccess<AI, HashSet<int>>("_orderedTargets");

        private static readonly FieldInfo EchoObjectField =
            AccessTools.Field(typeof(SensorEcho), nameof(SensorEcho._objectBase));

        private static readonly FieldInfo ObjectTaskforceField =
            AccessTools.Field(typeof(ObjectBase), nameof(ObjectBase._taskforce));

        private static readonly MethodInfo SafeEchoTaskforceMethod =
            AccessTools.Method(typeof(CicThreatPerceptionPatch), nameof(SafeEchoTaskforce));

        private static Taskforce SafeEchoTaskforce(SensorEcho echo)
        {
            return echo != null && echo._objectBase != null ? echo._objectBase._taskforce : null;
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.isDangerous))]
        [HarmonyPrefix]
        private static bool IsDangerous(ObjectBase __instance, ObjectBase target, Vehicle threatVehicle, ref bool __result)
        {
            if (!CicPlugin.IsActive)
                return true;

            if (__instance == null || target == null || target.IsDestroyed)
            {
                __result = false;
                return false;
            }

            if (__instance is Missile missile)
            {
                __result = EvaluateObservableMissileThreat(missile, target);
                return false;
            }

            if (__instance._type == ObjectBase.ObjectType.Torpedo && __instance is Torpedo torpedo)
            {
                __result = EvaluateObservableTorpedoThreat(torpedo, target);
                return false;
            }

            // Aircraft check in vanilla is already pure observable geometry.
            return true;
        }

        private static bool EvaluateObservableMissileThreat(Missile missile, ObjectBase target)
        {
            AmmunitionParameters ap = missile._ap;
            if (ap == null || missile.transform == null || target.transform == null)
                return false;

            bool targetIsSubmerged = target is Submarine sub && sub.isSubmerged();
            bool targetIsAirUnit = target.IsAirUnit;
            bool missileCanTargetAir = ap._targetType == Ammunition.Target.AAW
                || ap._secondaryTargetType == Ammunition.Target.AAW;
            bool sameTaskforce = missile._taskforce == target._taskforce;
            bool seekerActive = missile._seeker != null && missile._seeker.isActive();

            Vector3 toTarget = target.transform.position - missile.transform.position;
            Vector3 fwd = missile.transform.forward;
            Vector3 relVel = missile._velocityVecInUnity - target._velocityVecInUnity;
            float maxEnvelope = ap._seekerActiveRange > ap._seekerPassiveRange
                ? ap._seekerActiveRange
                : ap._seekerPassiveRange;

            return CicThreatMath.IsMissileObservableThreat(
                sameTaskforce,
                seekerActive,
                targetIsSubmerged,
                targetIsAirUnit,
                missile._isTargetAirborne,
                missileCanTargetAir,
                toTarget.x, toTarget.y, toTarget.z,
                fwd.x, fwd.y, fwd.z,
                relVel.x, relVel.y, relVel.z,
                maxEnvelope);
        }

        private static bool EvaluateObservableTorpedoThreat(Torpedo torpedo, ObjectBase target)
        {
            AmmunitionParameters ap = torpedo._ap;
            if (ap == null || torpedo.transform == null || target.transform == null)
                return false;

            if (torpedo.transform.position.y > 0f || ap._subType == Ammunition.Type.MOSS)
                return false;

            // Keep own wire-guided safety without reading seeker._strongestSensorEcho or _lockedOnTarget.
            if (torpedo._onWire && torpedo._taskforce == target._taskforce)
                return false;

            bool targetSubmerged = target is Submarine sub && sub.isSubmerged();
            if (ap._targetType != Ammunition.Target.ASuW && ap._secondaryTargetType != Ammunition.Target.ASuW && !targetSubmerged)
                return false;

            if (ap._targetType != Ammunition.Target.ASW && ap._secondaryTargetType != Ammunition.Target.ASW && targetSubmerged)
                return false;

            if (ap._guidanceType == AmmunitionParameters.GuidanceType.None)
            {
                if (target._obp == null || target._obp._length <= 0f)
                    return false;

                Vector3 forward = torpedo.transform.forward;
                forward.y = 0f;
                if (forward.sqrMagnitude < 1e-6f)
                    return false;

                forward.Normalize();
                Vector3 toTarget = target.transform.position - torpedo.transform.position;
                toTarget.y = 0f;
                float proj = Vector3.Dot(toTarget, forward);
                if (proj <= 0f)
                    return false;

                float halfLen = target._obp._length * 0.0148809375f * 0.5f;
                if ((toTarget - forward * proj).sqrMagnitude <= halfLen * halfLen)
                    return true;

                if (torpedo._velocityInUnity <= 0f)
                    return false;

                float tof = toTarget.magnitude / torpedo._velocityInUnity;
                Vector3 lead = toTarget + target.transform.forward * (target._velocityInUnity * tof);
                lead.y = 0f;
                float leadProj = Vector3.Dot(lead, forward);
                if (leadProj <= 0f)
                    return false;

                return (lead - forward * leadProj).sqrMagnitude <= halfLen * halfLen;
            }

            bool circleSearch = false;
            bool snakeSearch = false;
            switch (torpedo.getFlightStage())
            {
                case WeaponBase.FlightStage.PerformSnakeSearch:
                    snakeSearch = true;
                    break;
                case WeaponBase.FlightStage.EnterSpiralSearch:
                case WeaponBase.FlightStage.SpiralSearchDown:
                case WeaponBase.FlightStage.SpiralSearchUp:
                case WeaponBase.FlightStage.EnterCircleSearch:
                case WeaponBase.FlightStage.PerformCircleSearch:
                case WeaponBase.FlightStage.Reattack:
                case WeaponBase.FlightStage.ReattackCircle:
                    circleSearch = ap._reattackMode == AmmunitionParameters.ReattackMode.Circle;
                    break;
            }

            float maxRange = ap._seekerActiveRange > ap._seekerPassiveRange
                ? ap._seekerActiveRange
                : ap._seekerPassiveRange;
            float dist = (torpedo.getUnityPosition() - target.getUnityPosition()).magnitude;
            if (circleSearch && dist <= maxRange + 0.4f)
                return true;

            Vector3 fromTorp = target.transform.position - torpedo.transform.position;
            float angle = Vector3.Angle(fromTorp, torpedo.transform.forward);
            float halfFov = ap._seekerFOV * 0.5f + 5f;
            if (snakeSearch)
            {
                halfFov += ap._snakeSearchAngle;
                Vector3 searchAxis = Quaternion.Euler(0f, torpedo.EstimatedTargetHeading, 0f) * Vector3.forward;
                angle = Vector3.Angle(fromTorp, searchAxis);
            }

            if (angle > halfFov)
                return false;

            if (dist <= maxRange)
                return true;

            float sinFov = Mathf.Sin(halfFov * (Mathf.PI / 180f));
            float cosFov = Mathf.Cos(halfFov * (Mathf.PI / 180f));
            float envelopeDeg = Mathf.Atan2(maxRange * sinFov, dist - maxRange * (1f - cosFov)) * (180f / Mathf.PI);
            if (angle > envelopeDeg)
            {
                if (torpedo._velocityInUnity <= 0f)
                    return false;

                float tof = fromTorp.magnitude / torpedo._velocityInUnity;
                Vector3 lead = target.transform.position + target._velocityVecInUnity * tof - torpedo.transform.position;
                float leadAngle = snakeSearch
                    ? Vector3.Angle(lead, Quaternion.Euler(0f, torpedo.EstimatedTargetHeading, 0f) * Vector3.forward)
                    : Vector3.Angle(lead, torpedo.transform.forward);
                if (leadAngle > envelopeDeg)
                    return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(AI), "OrientPriority")]
        [HarmonyPrefix]
        private static bool OrientPriority(AI __instance, ObjectBase obj, ref float __result)
        {
            if (!CicPlugin.IsActive || __instance == null)
                return true;

            ObjectBase host = AiHost(__instance);
            if (host == null || host.transform == null || obj == null || obj.IsDestroyed || obj.transform == null)
            {
                __result = float.MaxValue;
                return false;
            }

            Vector3 relPos = obj.transform.position - host.transform.position;
            Vector3 relVel = obj.UnityVelocityVector - host.UnityVelocityVector;
            HashSet<int> ordered = AiOrderedTargets(__instance);
            bool isOrdered = ordered != null && ordered.Contains(obj.UniqueID);

            __result = CicThreatMath.ComputeOrientPriority(
                obj.isWeapon(),
                isOrdered,
                relPos.x, relPos.y, relPos.z,
                relVel.x, relVel.y, relVel.z,
                out _);
            return false;
        }

        [HarmonyPatch(typeof(AI), "ProcessContacts")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> GuardProcessContactsEchoNull(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            if (EchoObjectField == null || ObjectTaskforceField == null || SafeEchoTaskforceMethod == null)
                return list;

            for (int i = 0; i < list.Count - 1; i++)
            {
                if (list[i].LoadsField(EchoObjectField) && list[i + 1].LoadsField(ObjectTaskforceField))
                {
                    list[i].opcode = OpCodes.Call;
                    list[i].operand = SafeEchoTaskforceMethod;
                    list.RemoveAt(i + 1);
                    break;
                }
            }
            return list;
        }

        [HarmonyPatch(typeof(AI), "ProcessContacts")]
        [HarmonyPrefix]
        private static void ApplyPendingCicRestore(AI __instance)
        {
            if (!CicPlugin.IsActive || __instance == null)
                return;

            CicPersistenceManager.TryApplyPending(AiHost(__instance), __instance);
        }

        [HarmonyPatch(typeof(AI), "ProcessContacts")]
        [HarmonyPostfix]
        private static void UpdateSurfaceOrientLane(AI __instance)
        {
            if (!CicPlugin.IsActive || __instance == null)
                return;

            CicSurfaceOrientLane.Update(AiHost(__instance), __instance);
        }

        [HarmonyPatch(typeof(AI), nameof(AI.IsProcessed))]
        [HarmonyPostfix]
        private static void GatePendingSurfaceContact(AI __instance, ObjectBase targetObject, ref bool __result)
        {
            if (!CicPlugin.IsActive || !__result || __instance == null || targetObject == null || targetObject.isAirTarget())
                return;

            ObjectBase host = AiHost(__instance);
            if (host == null || targetObject._taskforce == host._taskforce)
                return;

            if (!ReactionTime.OrientActive(host) || !ReactionTime.UsesOodaLoop(host))
                return;

            if (CicSurfaceOrientLane.IsPending(host, targetObject))
                __result = false;
        }
    }
}
