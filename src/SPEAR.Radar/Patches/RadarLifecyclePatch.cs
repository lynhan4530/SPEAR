#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Radar.State;

namespace SPEAR.Radar.Patches
{
    [HarmonyPatch(typeof(ObjectBase), "OnDestroy")]
    internal static class RadarObjectOnDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectBase __instance)
        {
            if (__instance != null)
                RadarStateManager.RemoveUnit(__instance);
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.destroyObject))]
    internal static class RadarObjectDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectBase __instance)
        {
            if (__instance != null)
                RadarStateManager.RemoveUnit(__instance);
        }
    }
}
