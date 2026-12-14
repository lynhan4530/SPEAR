#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(AmmunitionParameters), "loadWeaponParameters", new[] { typeof(IniHandler) })]
    internal static class SeekerClassificationPatch
    {
        [HarmonyPostfix]
        private static void Postfix(AmmunitionParameters __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;

            if (!SeekerStateManager.IsPhase1RfAmmo(__instance))
                return;

            bool hadExisting = SeekerStateManager.Catalog.TryGetRfSeekerProfile(__instance, out _);
            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance);
            if (!hadExisting && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] Classified {__instance._ammunitionFileName}: {profile.Generation} ({profile.Antenna}, {profile.Band}, lambda={profile.WavelengthMeters:F3}m)");
            }
        }
    }
}
