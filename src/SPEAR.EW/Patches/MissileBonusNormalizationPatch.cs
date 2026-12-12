#nullable disable
using System;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch(typeof(AmmunitionParameters), "loadWeaponParameters", new[] { typeof(IniHandler) })]
    internal static class MissileBonusNormalizationPatch
    {
        private static void Postfix(AmmunitionParameters __instance, IniHandler ini)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableMissileBonusNormalization || __instance == null)
                return;

            // Strict IR / optical / sonar isolation: only touch RF-guided & pure RadioCommand munitions.
            if (!EwTerminalState.IsStrictRfAmmo(__instance))
                return;

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(__instance);
            if (meta == null)
                return;

            float raw = __instance._antiJammerBonus;
            bool keyExists = ini != null && ini.doesKeyExist("Guidance", "AntiJammerBonus");

            if (!keyExists && raw > 0.999f)
            {
                // Missing INI key defaulted to 1.0f total immunity -> assign verified era baseline.
                __instance._antiJammerBonus = meta.Profile.DefaultAntiJammerBonus;
                meta.WasNormalizedAtLoad = true;
                EwTerminalState.NormalizedMissileBonusCount++;

                if (EwConfig.VerboseLogging)
                {
                    EwPlugin.Log?.LogInfo(
                        $"[DynamicEW] Normalized missing AntiJammerBonus on '{__instance._ammunitionFileName}' " +
                        $"({meta.Profile.Tier}): {raw:0.00} -> {__instance._antiJammerBonus:0.00}");
                }
                return;
            }

            // Clamp extreme Workshop INI outliers (e.g. 1.30, 0.01, 0.05, 0.95) into real-world seeker tier bounds.
            float clamped = TerminalEwMath.ComputeEffectiveAntiJammerBonus(raw, in meta.Profile);
            if (Math.Abs(clamped - raw) > 0.0005f)
            {
                __instance._antiJammerBonus = clamped;
                meta.WasNormalizedAtLoad = true;
                EwTerminalState.ClampedMissileBonusCount++;

                if (EwConfig.VerboseLogging)
                {
                    EwPlugin.Log?.LogInfo(
                        $"[DynamicEW] Clamped outlier AntiJammerBonus on '{__instance._ammunitionFileName}' " +
                        $"({meta.Profile.Tier} [{meta.Profile.MinAntiJammerBonus:0.00}..{meta.Profile.MaxAntiJammerBonus:0.00}]): " +
                        $"{raw:0.00} -> {clamped:0.00}");
                }
            }
        }
    }
}
