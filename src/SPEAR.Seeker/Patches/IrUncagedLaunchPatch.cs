#nullable disable
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using DynamicIrMod;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Allows uncaged all-aspect IR missiles (AIM-9L/M/X, R-73, R-27ET, IRIS-T, etc.)
    /// on aircraft rails to cue and engage out to their true thermal seeker lock-on range
    /// in EMCON without being capped down to pilot eyeball range by ApplyLocalAirVisibilityLimit.
    /// Early rear-aspect IR missiles, radar missiles, and guns remain untouched.
    /// </summary>
    [HarmonyPatch]
    internal static class IrUncagedLaunchPatch
    {
        internal static int BypassCount;
        internal static int PassthroughCount;
        internal static string LastGateSummary = string.Empty;

        private static double _nextHpLogTime;
        private static readonly StringBuilder DiagSb = new StringBuilder(256);

        internal static void ResetDiagnostics()
        {
            BypassCount = 0;
            PassthroughCount = 0;
            _nextHpLogTime = 0.0;
            LastGateSummary = string.Empty;
        }

        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(ObjectBase), "ApplyLocalAirVisibilityLimit");
        }

        private static bool Prefix(
            ObjectBase __instance,
            ObjectBase targetObject,
            Ammunition ammo,
            ref ObjectBase.EstimatedSensorRangeData launchSensorLimit)
        {
            if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                return true;

            if (!(__instance is Aircraft) || targetObject == null || !targetObject.isAirTarget())
                return true;

            if (ammo == null || ammo._ap == null || ammo._ap._type != Ammunition.Type.Missile)
                return true;

            if (ammo._ap.GuidanceTypeForTarget(targetObject) != AmmunitionParameters.GuidanceType.IRHoming)
                return true;

            if (SeekerStateManager.ResolveIrProfile(ammo._ap).IsExcludedNonThermal)
                return true;

            bool isPlayer = __instance.IsPlayerObject;

            if (ammo._ap._isRearAspectOnly)
            {
                if (isPlayer) PassthroughCount++;
                return true;
            }

            // Require the missile's own IR seeker to actually have a usable lock (> 0.75 nmi).
            if (launchSensorLimit.WeaponSensorLimit < 20.669622f)
            {
                if (isPlayer) PassthroughCount++;
                return true;
            }

            if (isPlayer) BypassCount++;
            return false;
        }

        internal static string FormatRangeNm(float unityDist)
        {
            if (float.IsNaN(unityDist) || float.IsInfinity(unityDist) || unityDist > 9999f || unityDist >= float.MaxValue * 0.5f)
                return "INF";
            if (unityDist < 0f)
                return "N/A";
            return (unityDist * ThermalPhysicsMath.UnityToNM).ToString("F2") + "nm";
        }

        internal static string FormatGateInfo(
            string tag,
            double missionTime,
            string launcherName,
            string targetName,
            string ammoName,
            float dist3dUnity,
            float distFlatUnity,
            string stateStr,
            in ObjectBase.EngagementRange er,
            bool inArc,
            bool preAlign)
        {
            DiagSb.Clear();
            DiagSb.Append('[').Append(tag).Append("] t=").Append(missionTime.ToString("F1")).Append("s ");
            DiagSb.Append(launcherName).Append(" -> ").Append(targetName).Append(" (").Append(ammoName).Append(") ");
            DiagSb.Append("Dist=").Append(FormatRangeNm(dist3dUnity));
            DiagSb.Append(" Flat=").Append(FormatRangeNm(distFlatUnity));
            DiagSb.Append(" | State=").Append(stateStr);
            DiagSb.Append(" | Kin=").Append(FormatRangeNm(er.KinematicRange));
            DiagSb.Append(" Sens=").Append(FormatRangeNm(er.SensorRange));
            DiagSb.Append(" WpnSeeker=").Append(FormatRangeNm(er.SensorData.WeaponSensorLimit));
            string limSensName = er.SensorData.Sensor != null ? er.SensorData.Sensor._systemName : "None";
            DiagSb.Append(" LimSens=").Append(limSensName).Append('(').Append(FormatRangeNm(er.SensorData.SensorData.Distance)).Append(')');
            DiagSb.Append(" Terr=").Append(FormatRangeNm(er.TerrainRange));
            DiagSb.Append(" | InArc=").Append(inArc ? "Y" : "N");
            DiagSb.Append(" PreAlign=").Append(preAlign ? "Y" : "N");
            DiagSb.Append(" Uncaged=").Append(BypassCount).Append('/').Append(PassthroughCount);
            DiagSb.Append(" Issues=");

            List<ObjectBase.EngagementIssue> issues = er.SensorData.EngagementIssues;
            if (issues == null || issues.Count == 0)
            {
                DiagSb.Append("None");
            }
            else
            {
                for (int i = 0; i < issues.Count; i++)
                {
                    if (i > 0) DiagSb.Append(',');
                    DiagSb.Append(issues[i].ToString());
                }
            }

            return DiagSb.ToString();
        }

        [HarmonyPatch(typeof(ObjectBase), "GetMaxRangeForFCR")]
        private static class IrFcrUnlimitedSafeguardPatch
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(
                ObjectBase __instance,
                Ammunition ammo,
                ObjectBase targetObject,
                ref ObjectBase.FcrRangeData __result)
            {
                if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks || !DynamicIrConfig.EnableDynamicIR)
                    return;

                if (__result.Range < 0f)
                    return;

                if (!(__instance is Aircraft) || targetObject == null || !targetObject.isAirTarget())
                    return;

                if (ammo == null || ammo._ap == null || ammo._ap._type != Ammunition.Type.Missile || ammo._ap._isRearAspectOnly)
                    return;

                if (ammo._ap.GuidanceTypeForTarget(targetObject) != AmmunitionParameters.GuidanceType.IRHoming)
                    return;

                if (ammo._ap._midCourseCorrection != null && ammo._ap._midCourseCorrection.AllowsLauncherGuidance)
                    return;

                if (SeekerStateManager.ResolveIrProfile(ammo._ap).IsExcludedNonThermal)
                    return;

                __result.Range = -1f;
                __result.Issue = null;
            }
        }

        [HarmonyPatch(typeof(WeaponSystemHardpoint), "OnUpdate")]
        private static class IrLaunchGateDiagnosticPatch
        {
            private static void Postfix(WeaponSystemHardpoint __instance)
            {
                if (!SeekerPlugin.IsActive
                    || SeekerPlugin.YieldIrHooks
                    || !DynamicIrConfig.EnableDynamicIR
                    || __instance == null
                    || !__instance._executingEngageTask
                    || __instance._baseObject == null
                    || !__instance._baseObject.IsPlayerObject
                    || __instance._targetObject == null
                    || __instance._ammoForEngage == null
                    || __instance._ammoForEngage._ap == null)
                {
                    return;
                }

                if (__instance._ammoForEngage._ap.GuidanceTypeForTarget(__instance._targetObject) != AmmunitionParameters.GuidanceType.IRHoming)
                    return;

                double now = GameTime.missionElapsedTime;
                bool isLaunch = __instance._engageState == WeaponSystem.EngageState.Launch;
                if (!isLaunch && now < _nextHpLogTime)
                    return;

                _nextHpLogTime = now + 1.0;

                Vector3 ownPos = __instance._baseObject.transform.position;
                Vector3 tgtPos = __instance._targetObject.transform.position;
                float dist3d = Vector3.Distance(ownPos, tgtPos);
                float dx = tgtPos.x - ownPos.x;
                float dz = tgtPos.z - ownPos.z;
                float distFlat = Mathf.Sqrt(dx * dx + dz * dz);

                string launcherName = __instance._baseObject.Name != null ? __instance._baseObject.Name.Value : __instance._baseObject.name;
                string targetName = __instance._targetObject.Name != null ? __instance._targetObject.Name.Value : __instance._targetObject.name;
                string ammoName = __instance._ammoForEngage._ap._ammunitionFileName ?? "?";

                bool inArc = __instance.targetIsInFiringArc(tgtPos);
                string summary = FormatGateInfo(
                    "IRGate-HP",
                    now,
                    launcherName,
                    targetName,
                    ammoName,
                    dist3d,
                    distFlat,
                    __instance._engageState.ToString(),
                    in __instance._calculatedRange,
                    inArc,
                    __instance._sensorPreLaunchAligned);

                LastGateSummary = summary;
                if (isLaunch && SeekerConfig.VerboseLogging)
                {
                    SeekerPlugin.Log?.LogInfo(summary);
                }
            }
        }
    }
}
