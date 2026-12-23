#nullable disable
using HarmonyLib;
using SeaPower;

namespace SPEAR.CIC.Patches
{
    /// <summary>
    /// Hooks ObjectBase save/load to persist CIC orient state cleanly inside existing unit sections
    /// without altering vanilla save compatibility.
    /// </summary>
    [HarmonyPatch]
    internal static class CicSaveLoadPatch
    {
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.SaveStateToFile))]
        [HarmonyPostfix]
        private static void SaveState(ObjectBase __instance, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (!CicPlugin.IsActive)
                return;

            CicPersistenceManager.Save(__instance, ini, sectionName, isCampaignStateSave);
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.LoadStateFromFile))]
        [HarmonyPostfix]
        private static void LoadState(ObjectBase __instance, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (!CicPlugin.IsActive)
                return;

            CicPersistenceManager.StageLoad(__instance, ini, sectionName, isCampaignStateSave);
        }
    }
}
