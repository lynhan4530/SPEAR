#nullable disable
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class AircraftFuelDragPatch
    {
        private static readonly AccessTools.FieldRef<Aircraft, float> BurnFlowKgsRef =
            AccessTools.FieldRefAccess<Aircraft, float>("_burnFlowKgs");
        private static readonly AccessTools.FieldRef<Aircraft, float> BurnSpeedMpsRef =
            AccessTools.FieldRefAccess<Aircraft, float>("_burnSpeedMps");

        internal static void RefreshAircraftFuelDisplayImmediate(ObjectBase unit)
        {
            if (unit is Aircraft ac && !ac.IsDestroyed && !ac._unlimitedFuel)
            {
                ac.UpdateFuelConsumption();
            }
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.BurnFuelAtRate))]
        [HarmonyPrefix]
        private static void BurnFuelAtRatePrefix(Aircraft __instance, ref float kgPerSec)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableAirbornePowerManagement || __instance == null || __instance._unlimitedFuel)
                return;

            float dragMult = EwMultiPodAndSurgeManager.GetUnitFuelDragMultiplier(__instance);
            if (dragMult > 1.001f)
            {
                kgPerSec *= dragMult;
            }
        }

        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.UpdateFuelConsumption))]
        [HarmonyPostfix]
        private static void UpdateFuelConsumptionPostfix(Aircraft __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableAirbornePowerManagement || __instance == null || __instance._unlimitedFuel)
                return;

            // In flight, BurnFuelAtRate already scaled _burnFlowKgs so UpdateFuelConsumption's
            // outputs already reflect dragMult. Avoid double-applying.
            if (BurnFlowKgsRef != null && BurnSpeedMpsRef != null &&
                BurnFlowKgsRef(__instance) > 0f && BurnSpeedMpsRef(__instance) > 1f)
            {
                return;
            }

            float dragMult = EwMultiPodAndSurgeManager.GetUnitFuelDragMultiplier(__instance);
            if (dragMult <= 1.001f)
                return;

            float coeff = __instance._consumptionCoefficient * dragMult;
            if (coeff < 1f) coeff = 1f;
            __instance._consumptionCoefficient = coeff;

            __instance.ActualRangeInKm.Value /= dragMult;
            __instance.RangeOnMap.Value /= dragMult;
            __instance.EnduranceInSec.Value /= dragMult;
            __instance.FlightTimeLeftInSec.Value /= dragMult;
        }
    }
}
