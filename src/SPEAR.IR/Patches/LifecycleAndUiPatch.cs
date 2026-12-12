#nullable disable
using DynamicIrMod.Thermal;
using DynamicIrMod.UI;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Cleans up per-unit cached profiles on object destruction and adds the
    /// "Dynamic IR" button in DM.MenuWindow at Row 8 Col 0 (x=15, y=295, w=92, h=20).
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
                    SunSeekerSpoofPatch.RemoveMissile(__instance.UniqueID);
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
                    SunSeekerSpoofPatch.RemoveMissile(__instance.UniqueID);
                }
            }
        }

        [HarmonyPatch(typeof(DM), "MenuWindow")]
        private static class DmMenuWindowPatch
        {
            private static void Postfix()
            {
                if (!DynamicIrConfig.EnableOverlay)
                    return;

                // Row 8 Col 0 inside DM.MenuWindow GUI.Box (10..591, 45..320)
                // Avoids CecMod (Row 7 Col 4) and SP_DynamicRCS (Row 7 Col 5).
                string label = DynamicIrOverlay.IsVisible ? "<color=cyan>Dynamic IR</color>" : "Dynamic IR";
                if (GUI.Button(new Rect(15f, 295f, 92f, 20f), label))
                {
                    DynamicIrOverlay.IsVisible = !DynamicIrOverlay.IsVisible;
                }
            }
        }
    }
}
