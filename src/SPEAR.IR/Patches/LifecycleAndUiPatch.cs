#nullable disable
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Cleans up per-unit cached thermal profiles on object destruction.
    /// </summary>
    internal static class LifecycleAndUiPatch
    {
        [HarmonyPatch(typeof(ObjectBase), "OnDestroy")]
        private static class ObjectBaseOnDestroyPatch
        {
            private static void Postfix(ObjectBase __instance)
            {
                if (__instance != null)
                {
                    ThermalProfileCatalog.RemoveUnit(__instance.UniqueID);
                }
            }
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.destroyObject))]
        private static class ObjectBaseDestroyObjectPatch
        {
            private static void Postfix(ObjectBase __instance)
            {
                if (__instance != null)
                {
                    ThermalProfileCatalog.RemoveUnit(__instance.UniqueID);
                }
            }
        }
    }
}
