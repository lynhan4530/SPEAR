#nullable disable
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch(typeof(Aircraft), "UpdateFuelConsumption")]
    internal static class AircraftFuelDragPatch
    {
        internal static void RefreshAircraftFuelDisplayImmediate(ObjectBase unit)
        {
            if (unit is Aircraft ac && !ac.IsDestroyed && !ac._unlimitedFuel)
            {
                ac.UpdateFuelConsumption(0f);
            }
        }

        [HarmonyPrefix]
        private static void Prefix(Aircraft __instance, ref float deltaDistanceInMeters, out float __state)
        {
            __state = 1.0f;
            if (!EwConfig.EnableMod || !EwConfig.EnableAirbornePowerManagement || __instance == null || __instance._unlimitedFuel)
                return;

            float dragMult = EwMultiPodAndSurgeManager.GetUnitFuelDragMultiplier(__instance);
            if (dragMult > 1.001f)
            {
                __state = dragMult;
                deltaDistanceInMeters *= dragMult;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(Aircraft __instance, float __state)
        {
            if (__state <= 1.001f || __instance == null || __instance._unlimitedFuel)
                return;

            float coeff = __instance._consumptionCoefficient * __state;
            if (coeff < 1f) coeff = 1f;
            __instance._consumptionCoefficient = coeff;

            if (!__instance.VirtualRecovery.HasDestination)
            {
                __instance.ActualRangeInKm.Value = __instance.RangeInKm.Value / coeff;
                __instance.RangeOnMap.Value = __instance.ActualRangeInKm.Value * 1000f * 0.0148809375f;
            }
            else
            {
                float loadFactor = 1f + __instance.Ap._loadoutMass / __instance.Ap._emptyMass;
                float distKm = __instance.VirtualRecovery.DistanceKm;
                __instance.ActualRangeInKm.Value = (__instance.RangeInKm.Value - distKm * loadFactor) / coeff;
                float reserveKm = distKm * loadFactor;
                float mapRangeKm = (__instance.RangeInKm.Value - reserveKm) / (loadFactor + coeff);
                __instance.RangeOnMap.Value = mapRangeKm * 1000f * 0.0148809375f;
            }

            if (__instance.Motioncontroller != null && __instance.Motioncontroller.Velocity > 0.1f)
            {
                __instance.FlightTimeLeftInSec.Value = 1000f * __instance.ActualRangeInKm.Value / __instance.Motioncontroller.Velocity;
            }
        }
    }
}
