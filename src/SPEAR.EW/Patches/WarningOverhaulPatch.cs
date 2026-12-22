#nullable disable
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SeapowerUI;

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
