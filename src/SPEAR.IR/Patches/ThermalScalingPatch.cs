#nullable disable
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Feeds the unified Target Thermal Engine into SensorUtils.CalculateIRScalingFactor
    /// so target thermal physics remains the single contract for IRST, IR/IIR seekers,
    /// and legacy ExtendedGuidance IR/IIR signal intensity.
    /// Missile seeker range hooks (GetWeaponSeekerLimit, UnboundedSensorRange, IRSeeker.isInRange)
    /// live in SPEAR.Seeker.Patches.IrSeekerPropagationPatch.
    /// </summary>
    internal static class ThermalScalingPatch
    {
        [HarmonyPatch(typeof(SensorUtils), nameof(SensorUtils.CalculateIRScalingFactor))]
        private static class CalculateIrScalingFactorPatch
        {
            private static bool Prefix(ObjectBase obj, Vector3 ownPosition, ref float __result)
            {
                if (!DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableSeekerSynergy)
                    return true;

                if (!ThermalProfileCatalog.IsCoveredTarget(obj))
                    return true;

                ThermalBreakdown breakdown = TargetThermalEngine.EvaluateTarget(obj, ownPosition);
                __result = breakdown.SeekerScaling;
                return false;
            }
        }
    }
}
