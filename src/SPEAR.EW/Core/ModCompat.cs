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
        internal static bool HasDynamicCampaignMod { get; private set; }
        internal static bool HasPacific2027 { get; private set; }
        internal static bool HasNinesixDcm { get; private set; }
        internal static bool HasAnyDcm => HasDynamicCampaignMod || HasPacific2027 || HasNinesixDcm;

        internal static void Detect(ManualLogSource log)
        {
            HasCecMod = SPEAR.CEC.CecPlugin.IsLoaded || Harmony.HasAnyPatches(SPEAR.CEC.CecPlugin.StandaloneId);
            HasDynamicRcs = Harmony.HasAnyPatches(DynamicRcsMod.DynamicRcsPlugin.OwnerId)
                || Harmony.HasAnyPatches(DynamicRcsMod.DynamicRcsPlugin.StandaloneId);
            HasDynamicIr = DynamicIrMod.DynamicIrPlugin.IsLoaded
                || Harmony.HasAnyPatches(DynamicIrMod.DynamicIrPlugin.StandaloneId);
            HasExtendedGuidanceAssembly = false;
            HasDynamicCampaignMod = false;
            HasPacific2027 = false;
            HasNinesixDcm = false;

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                string name = assemblies[i].GetName().Name ?? string.Empty;
                if (name.IndexOf("ExtendedGuidance", StringComparison.OrdinalIgnoreCase) >= 0)
                    HasExtendedGuidanceAssembly = true;
                else if (name.IndexOf("DynamicCampaignModFork", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         name.IndexOf("DynamicCampaignMod.Fork", StringComparison.OrdinalIgnoreCase) >= 0)
                    HasPacific2027 = true;
                else if (name.Equals("DynamicCampaignMod", StringComparison.OrdinalIgnoreCase))
                    HasDynamicCampaignMod = true;
                else if (name.IndexOf("NinesixEngine", StringComparison.OrdinalIgnoreCase) >= 0)
                    HasNinesixDcm = true;
            }

            if (!HasExtendedGuidanceAssembly && Type.GetType("ExtendedGuidance.Runtime, ExtendedGuidance") != null)
                HasExtendedGuidanceAssembly = true;

            log?.LogInfo($"[DynamicEW] ModCompat: CecMod={HasCecMod}, DynamicRCS={HasDynamicRcs}, DynamicIR={HasDynamicIr}, ExtendedGuidanceAssembly={HasExtendedGuidanceAssembly}, DCM={HasDynamicCampaignMod}, Pacific2027={HasPacific2027}, Ninesix={HasNinesixDcm}");
        }
    }
}
