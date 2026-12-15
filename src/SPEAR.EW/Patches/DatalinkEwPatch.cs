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
            if (__instance.ConnectionLostForever.Value)
                return;

            if (__instance.ConnectionLost.Value)
            {
                bool sarhTerminal = __instance._seeker != null &&
                    __instance._seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming &&
                    __instance._seeker.isActive();
                if (!sarhTerminal && EwConfig.EnableAntiJamRelay &&
                    __instance._launchPlatform != null && !__instance._launchPlatform.IsDestroyed &&
                    __instance._guidingRadarSystem != null && __instance._guidingRadarSystem.IsOn.Value &&
                    __instance._guidingRadarSystem.IsGuidingWeapon(__instance) &&
                    __instance.CurrentIntendedTargetObject != null && !__instance.CurrentIntendedTargetObject.IsDestroyed &&
                    EwDatalinkRelayManager.IsMidcourse(__instance) &&
                    EwDatalinkManager.TryRescueMissileUplink(__instance))
                {
                    __instance.ConnectionLost.Value = false;
                }
                return;
            }

            if (EwDatalinkManager.IsMissileUplinkJammed(__instance))
            {
                __instance.ConnectionLost.Value = true;
            }
        }
    }
}
