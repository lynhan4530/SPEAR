#nullable disable
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class DatalinkEwPatch
    {
        [HarmonyPatch(typeof(Missile), "CheckRadioConnection")]
        [HarmonyPostfix]
        private static void CheckRadioConnectionPostfix(Missile __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming)
                return;
            if (__instance == null || __instance.IsDestroyed)
                return;
            if (EgEwBridge.IsMissileManagedByEg(__instance))
                return;
            if (__instance.ConnectionLost.Value || __instance.ConnectionLostForever.Value)
                return;

            if (EwDatalinkManager.IsMissileUplinkJammed(__instance))
            {
                __instance.ConnectionLost.Value = true;
            }
        }
    }
}
