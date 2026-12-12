#nullable disable
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Dynamically adjusts vanilla IRSeeker flare resistance based on target afterburner/throttle/stealth.
    /// Automatically yields when ExtendedGuidance is loaded (since ExtendedGuidance models flare envelopes).
    /// </summary>
    [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.CheckCountermeasureLock), new[] { typeof(ObjectBase) })]
    internal static class DynamicFlarePatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        internal struct FlareState
        {
            public bool Modified;
            public AmmunitionParameters Ap;
            public float OriginalAntiChaffBonus;
        }

        private static void Prefix(SeekerBase __instance, ObjectBase obj, out FlareState __state)
        {
            __state = default;

            if (!DynamicIrConfig.EnableDynamicIR
                || !DynamicIrConfig.EnableDynamicFlares
                || ExtendedGuidanceDetector.IsLoaded)
            {
                return;
            }

            if (!(__instance is IRSeeker) || __instance._ap == null || obj == null || obj._type != ObjectBase.ObjectType.Chaff)
                return;

            WeaponBase ammo = AmmoObjectRef(__instance);
            Aircraft target = __instance._lockedOnTarget as Aircraft
                ?? (ammo != null ? ammo.CurrentIntendedTargetObject as Aircraft : null);

            if (target == null)
                return;

            TargetThermalProfile profile = ThermalProfileCatalog.GetOrCreateUnitProfile(target);
            TargetThermalEngine.AircraftThermalState state = TargetThermalEngine.GetOrUpdateAircraftThermalState(target, in profile);
            bool isHotAb = state.AbPlume > 0.25f || state.NozzleHeat > 0.45f;

            float delta = 0f;
            if (isHotAb)
            {
                delta = 0.22f * Mathf.Clamp01(Mathf.Max(state.AbPlume, state.NozzleHeat * 0.75f));
            }
            else if (profile.StealthTier == IrStealthTier.Stealth5thGen
                  || profile.StealthTier == IrStealthTier.FlyingWingDorsal)
            {
                delta = -0.16f;
            }

            if (!isHotAb && (!target.engineOn || state.SmoothedDry < 0.65f))
            {
                delta -= 0.14f;
            }

            if (Mathf.Abs(delta) < 0.001f)
                return;

            __state.Modified = true;
            __state.Ap = __instance._ap;
            __state.OriginalAntiChaffBonus = __instance._ap._antiChaffBonus;

            // Clamp <= 0.95f so we never trip vanilla's > 0.999f total-immunity bypass.
            __instance._ap._antiChaffBonus = Mathf.Clamp(__state.OriginalAntiChaffBonus + delta, 0f, 0.95f);
        }

        private static void Finalizer(FlareState __state)
        {
            if (__state.Modified && __state.Ap != null)
            {
                __state.Ap._antiChaffBonus = __state.OriginalAntiChaffBonus;
            }
        }
    }
}
