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
                    EwDrawerShell.OpenTab(EwDrawerTab.Ew, unit);
                }),
                tooltip: "Open the Electronic Warfare drawer to adjust radar emissions and jammer focus.");

            var elintMenuItem = new ContextMenuItem(
                "ELINT Intercepts",
                (TrulyObservableCollection<ContextMenuItem>)null,
                command: new DelegateCommand(delegate
                {
                    EwPlugin.Log?.LogInfo($"[DynamicEW][UI] Radio Routine -> ELINT Intercepts clicked for '{unit.DisplayNameShort}'.");
                    EwDrawerShell.OpenTab(EwDrawerTab.Elint, unit);
                }),
                tooltip: "Open the ELINT Intercepts & Journal drawer for this unit.");

            var profileMenuItem = new ContextMenuItem(
                "3D Elevation Profile",
                (TrulyObservableCollection<ContextMenuItem>)null,
                command: new DelegateCommand(delegate
                {
                    EwPlugin.Log?.LogInfo($"[DynamicEW][UI] Radio Routine -> 3D Elevation Profile clicked for '{unit.DisplayNameShort}'.");
                    EwDrawerShell.OpenTab(EwDrawerTab.Profile3D, unit);
                }),
                tooltip: "Open the 3D Elevation Profile scope for terrain and horizon analysis.");

            int insertIdx = __result.Count > 0 ? __result.Count - 1 : 0;
            __result.Insert(insertIdx, ewMenuItem);
            __result.Insert(insertIdx + 1, elintMenuItem);
            __result.Insert(insertIdx + 2, profileMenuItem);
        }
    }
}
