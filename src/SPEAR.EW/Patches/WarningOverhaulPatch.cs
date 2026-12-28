#nullable disable
using AircraftStates;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    /// <summary>
    /// Harmony seams for the unified RWR / ESM / MAWS warning overhaul.
    /// Deliberately uses NO transpilers on ESM.createPassiveESMContacts or AI.AIDetection
    /// so EsmInterceptPatch's strict IL assertions stay completely untouched.
    /// </summary>
    [HarmonyPatch]
    internal static class WarningOverhaulPatch
    {
        [HarmonyPatch(typeof(ESM), nameof(ESM.createPassiveESMContacts))]
        [HarmonyPostfix]
        private static void EsmCreatePassiveContactsPostfix(ESM __instance)
        {
            if (!EwConfig.EnableMod || __instance?._homeObject == null)
                return;

            if (__instance._homeObject.IsPlayerObject)
            {
                EwWarningManager.SyncNativeFields(__instance._homeObject);
            }
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.IsGivingRWRWarning))]
        [HarmonyPostfix]
        private static void MissileIsGivingRwrWarningPostfix(Missile __instance, ObjectBase target, ref bool __result)
        {
            if (!EwConfig.EnableMod)
                return;

            __result = EwWarningManager.IsMissileDetectedByUnit(target, __instance);
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.CheckForThreateningMissile))]
        [HarmonyPostfix]
        private static void ObjectBaseCheckForThreateningMissilePostfix(ObjectBase __instance)
        {
            if (!EwConfig.EnableMod || __instance == null)
                return;

            EwWarningManager.ReconcileAutonomousThreateningMissile(__instance);
        }

        internal static bool DelegateEvasionToAi;

        private static readonly AccessTools.FieldRef<AdvancedMissileEvasion, Missile> RefEvasionMissile =
            AccessTools.FieldRefAccess<AdvancedMissileEvasion, Missile>("_missileToEvade");
        private static readonly AccessTools.FieldRef<AdvancedMissileEvasion, bool> RefEvasionGoingCold =
            AccessTools.FieldRefAccess<AdvancedMissileEvasion, bool>("_goingCold");

        /// <summary>
        /// Vanilla AdvancedMissileEvasion.onFixedUpdate (line 102) immediately sets IsFinished = true whenever
        /// _missileToEvade.ConnectionLostForever.Value is true, causing LocalTerminalOnly=True ARH missiles
        /// (e.g. AIM-120D3) to ping-pong between Missile Evasion and Heading to Waypoint every physics tick.
        /// Mirrors vanilla's cold/beam steering only for eligible autonomous lost-link missiles.
        /// When SPEAR.AI is active, it sets DelegateEvasionToAi = true and runs the single unified prefix.
        /// </summary>
        [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool AdvancedMissileEvasionOnFixedUpdatePrefix(AdvancedMissileEvasion __instance)
        {
            if (DelegateEvasionToAi || !EwConfig.EnableMod || __instance == null)
                return true;

            Aircraft aircraft = __instance._aircraft;
            if (aircraft == null || aircraft.Motioncontroller == null || RefEvasionMissile == null || RefEvasionGoingCold == null)
                return true;

            Missile missileToEvade = RefEvasionMissile(__instance);
            Missile threatening = aircraft.ThreateningMissile;
            if (threatening != null && !threatening.IsDestroyed)
            {
                missileToEvade = threatening;
                RefEvasionMissile(__instance) = missileToEvade;
            }

            if (missileToEvade == null || missileToEvade.IsDestroyed || missileToEvade._targetLost ||
                (missileToEvade.CurrentTarget != null && missileToEvade.CurrentTarget != aircraft))
            {
                return true;
            }

            if (!EwWarningManager.IsEligibleAutonomousThreat(missileToEvade))
                return true;

            bool goingCold = RefEvasionGoingCold(__instance);
            if (goingCold)
            {
                Vector3 away = Vector3.ProjectOnPlane(aircraft.transform.position - missileToEvade.transform.position, Vector3.up);
                if (away.sqrMagnitude > 0.001f)
                    aircraft.Motioncontroller.CommandPosition = aircraft.transform.position + away.normalized * 10000f * 0.0148809375f;
                return false;
            }

            Vector3 missileVelFlat = Vector3.ProjectOnPlane(missileToEvade._velocityVecInUnity, Vector3.up);
            Vector3 beamDir;
            if (missileVelFlat.sqrMagnitude > 0.001f)
            {
                Vector3 perp = Vector3.Cross(Vector3.up, missileVelFlat.normalized);
                beamDir = Vector3.Dot(Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up), perp) >= 0f ? perp : -perp;
            }
            else
            {
                Vector3 toMissile = missileToEvade.transform.position - aircraft.transform.position;
                Vector3 perp = Vector3.Cross(Vector3.up, toMissile.normalized);
                beamDir = Vector3.Dot(Vector3.ProjectOnPlane(aircraft.transform.forward, Vector3.up), perp) >= 0f ? perp : -perp;
            }
            aircraft.Motioncontroller.CommandPosition = aircraft.transform.position + beamDir * 10000f * 0.0148809375f;
            return false;
        }

        [HarmonyPatch(typeof(Taskforce), nameof(Taskforce.updateDataLinkStart))]
        [HarmonyPostfix]
        private static void TaskforceUpdateDataLinkStartPostfix(Taskforce __instance)
        {
            if (!EwConfig.EnableMod || __instance?.TaskforceObjects == null)
                return;

            var objects = __instance.TaskforceObjects;
            for (int i = 0; i < objects.Count; i++)
            {
                ObjectBase obj = objects[i];
                if (obj != null && !obj.IsDestroyed)
                    EwWarningManager.SyncRwrBearingsForUnit(obj);
            }
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.RaiseMissileAlert))]
        [HarmonyPrefix]
        private static bool ObjectBaseRaiseMissileAlertPrefix()
        {
            return !EwConfig.EnableMod;
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.RaiseMissileAlert))]
        [HarmonyPrefix]
        private static bool AircraftRaiseMissileAlertPrefix()
        {
            return !EwConfig.EnableMod;
        }

        [HarmonyPatch(typeof(Vessel), nameof(Vessel.RaiseMissileAlert))]
        [HarmonyPrefix]
        private static bool VesselRaiseMissileAlertPrefix()
        {
            return !EwConfig.EnableMod;
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.RegisterRadarLockWarningSource))]
        [HarmonyPrefix]
        private static bool RegisterRadarLockWarningSourcePrefix()
        {
            return !EwConfig.EnableMod;
        }

        [HarmonyPatch(typeof(RadarIlluminationWarning), nameof(RadarIlluminationWarning.Update))]
        [HarmonyPrefix]
        private static bool RadarIlluminationWarningUpdatePrefix(RadarIlluminationWarning __instance)
        {
            if (!EwConfig.EnableMod)
                return true;

            // Suppress vanilla's hardcoded red cone without clearing unit._rwrBearings
            // (AI evasion and EwAutoCrewManager still read _rwrBearings).
            if (__instance?.Arcs != null && __instance.Arcs.Count > 0)
                __instance.Arcs.Clear();

            return false;
        }
    }
}
