#nullable disable
using System.Reflection;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class ShotCallerPatch
    {
        private static readonly AccessTools.FieldRef<object, ObjectBase> RefJamTaskBaseObject =
            CreateJamTaskBaseObjectRef();

        private static AccessTools.FieldRef<object, ObjectBase> CreateJamTaskBaseObjectRef()
        {
            FieldInfo fi = AccessTools.Field(typeof(JamTask), "_baseObject");
            return fi != null ? AccessTools.FieldRefAccess<object, ObjectBase>(fi) : null;
        }

        [HarmonyPatch(typeof(JamTask), "OnExecute")]
        [HarmonyPostfix]
        private static void JamTaskOnExecutePostfix(object __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableCooperativeShotCaller)
                return;

            if (__instance == null || RefJamTaskBaseObject == null)
                return;

            ObjectBase owner = RefJamTaskBaseObject(__instance);
            if (owner != null && !owner.IsDestroyed)
            {
                EwShotCallerManager.OnManualJamCommand(owner);
            }
        }

        [HarmonyPatch(typeof(ECM), "ceaseOffensiveJam")]
        [HarmonyPostfix]
        private static void EcmCeaseOffensiveJamPostfix(ECM __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableCooperativeShotCaller)
                return;

            EwShotCallerManager.OnCeaseOffensiveJam(__instance?._parentECMSystem);
        }

        [HarmonyPatch(typeof(ObjectBase), "setEMCON")]
        [HarmonyPostfix]
        private static void ObjectBaseSetEmconPostfix(ObjectBase __instance, bool emcon)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableCooperativeShotCaller)
                return;

            if (__instance != null && !__instance.IsDestroyed &&
                !CarrierLaunchEmconPatch.IsInheritingEmcon(__instance))
                EwShotCallerManager.OnManualEmconCommand(__instance, emcon);
        }
    }
}
