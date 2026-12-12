#nullable disable
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class CarrierLaunchStandbySensorPatch
    {
        private const string SaveKey = "DynamicEWCarrierLaunchStandby";

        [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.Enable), new[] { typeof(bool), typeof(bool) })]
        [HarmonyPostfix]
        private static void ReleaseOnEnable(SensorSystem __instance)
        {
            if (__instance is SensorSystemECM pod)
                CarrierLaunchStandby.Release(pod);
        }

        [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.Disable), new[] { typeof(bool) })]
        [HarmonyPostfix]
        private static void ReleaseOnDisable(SensorSystem __instance)
        {
            if (__instance is SensorSystemECM pod)
                CarrierLaunchStandby.Release(pod);
        }

        [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.SaveStateToFile))]
        [HarmonyPostfix]
        private static void SaveStandby(SensorSystem __instance, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (!isCampaignStateSave && __instance is SensorSystemECM pod &&
                CarrierLaunchStandby.IsSilent(pod) && CarrierLaunchStandby.IsEligible(pod))
                ini.writeValue(sectionName, SaveKey, true);
        }

        [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.LoadStateFromFile))]
        [HarmonyPostfix]
        private static void LoadStandby(SensorSystem __instance, IniHandler ini, string sectionName, bool isCampaignStateSave)
        {
            if (isCampaignStateSave || __instance is not SensorSystemECM pod)
                return;

            CarrierLaunchStandby.Release(pod);
            if (EwConfig.EnableMod && EwConfig.EnableStrictDefensiveEmcon && CarrierLaunchStandby.IsEligible(pod) &&
                ini.readValue(sectionName, SaveKey, defaultValue: false, performLogging: false))
                CarrierLaunchStandby.Mark(pod);
        }
    }
}
