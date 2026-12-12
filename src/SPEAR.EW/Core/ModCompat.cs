#nullable disable
using System;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace DynamicEwMod.Core
{
    internal static class ModCompat
    {
        internal static bool HasCecMod { get; private set; }
        internal static bool HasDynamicRcs { get; private set; }
        internal static bool HasDynamicIr { get; private set; }
        internal static bool HasExtendedGuidanceAssembly { get; private set; }
        internal static bool HasExtendedGuidance => HasExtendedGuidanceAssembly && Compat.EgEwBridge.IsEgRuntimeActive;
        internal static bool HasPacific2027 { get; private set; }

        internal static void Detect(ManualLogSource log)
        {
            HasCecMod = SPEAR.CEC.CecPlugin.IsLoaded || Harmony.HasAnyPatches(SPEAR.CEC.CecPlugin.StandaloneId);
            HasDynamicRcs = Harmony.HasAnyPatches(DynamicRcsMod.DynamicRcsPlugin.OwnerId)
                || Harmony.HasAnyPatches(DynamicRcsMod.DynamicRcsPlugin.StandaloneId);
            HasDynamicIr = DynamicIrMod.DynamicIrPlugin.IsLoaded
                || Harmony.HasAnyPatches(DynamicIrMod.DynamicIrPlugin.StandaloneId);
            HasExtendedGuidanceAssembly = false;
            HasPacific2027 = false;

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                string name = assemblies[i].GetName().Name ?? string.Empty;
                if (name.IndexOf("ExtendedGuidance", StringComparison.OrdinalIgnoreCase) >= 0)
                    HasExtendedGuidanceAssembly = true;
                else if (name.IndexOf("DynamicCampaignModFork", StringComparison.OrdinalIgnoreCase) >= 0)
                    HasPacific2027 = true;
            }

            if (!HasExtendedGuidanceAssembly && Type.GetType("ExtendedGuidance.Runtime, ExtendedGuidance") != null)
                HasExtendedGuidanceAssembly = true;

            log?.LogInfo($"[DynamicEW] ModCompat: CecMod={HasCecMod}, DynamicRCS={HasDynamicRcs}, DynamicIR={HasDynamicIr}, ExtendedGuidanceAssembly={HasExtendedGuidanceAssembly}, Pacific2027={HasPacific2027}");
        }
    }
}
