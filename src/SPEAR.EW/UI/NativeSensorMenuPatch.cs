#nullable disable
using DynamicEwMod.Config;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;

namespace DynamicEwMod.UI
{
    [HarmonyPatch(typeof(ObjectSensorViewModel), "GetContextMenuItems")]
    internal static class NativeSensorMenuPatch
    {
        private static void Postfix(
            ObjectSensorViewModel __instance,
            ref TrulyObservableCollection<ContextMenuItem> __result)
        {
            if (!EwConfig.EnableMod || __result == null || __instance?.ObjectBase == null || !__instance.ObjectBase.IsPlayerObject)
                return;

            ObjectBase unit = __instance.ObjectBase;
            var ewMenuItem = new ContextMenuItem(
                "Electronic Warfare",
                (TrulyObservableCollection<ContextMenuItem>)null,
                command: new DelegateCommand(delegate
                {
                    EwPlugin.Log?.LogInfo($"[DynamicEW][UI] Radio Routine -> Electronic Warfare clicked for '{unit.DisplayNameShort}'.");
                    EwUnitStatusTabPatch.OpenEwTab(Globals._mainGameViewModel, unit);
                }),
                tooltip: "Open the Electronic Warfare tab to adjust radar emissions and jammer focus.");

            int insertIdx = __result.Count > 0 ? __result.Count - 1 : 0;
            __result.Insert(insertIdx, ewMenuItem);
        }
    }
}
