using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.Loader
{
    /// <summary>
    /// Version-agnostic bootstrapper shipped as SPEAR.Game.dll.
    /// Selects the matching game-branch payload (SPEAR.default.bin or SPEAR.stable.bin)
    /// using reflection-only API checks so one Workshop package runs cleanly on both
    /// Sea Power default (0.9.3-261116) and [stable] (0.9.3-261216b+).
    /// Payloads use a .bin extension in the mod root so Keel/BepInEx never double-load
    /// them and Assembly.Location resolves next to rcs_tables/.
    /// </summary>
    [BepInPlugin(PluginId, "SPEAR", PluginVersion)]
    [BepInDependency("com.dynamicrcs.seapower", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.dynamicir.seapower", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.cecmod.seapower", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.dynamicew.seapower", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class SpearLoaderPlugin : BaseUnityPlugin
    {
        internal const string PluginId = "com.spear.seapower";
        internal const string PluginVersion = "0.30.0.0";
        internal const string DefaultPayloadFile = "SPEAR.default.bin";
        internal const string StablePayloadFile = "SPEAR.stable.bin";
        private const string PayloadEntryType = "SPEAR.Game.SpearPlugin";

        private static bool _bootstrapped;
        private Component? _payloadComponent;

        private void Awake()
        {
            if (_bootstrapped)
                return;

            _bootstrapped = true;

            string? modDir = Path.GetDirectoryName(typeof(SpearLoaderPlugin).Assembly.Location);
            if (string.IsNullOrEmpty(modDir))
            {
                Logger.LogError("[Loader] Could not determine SPEAR mod directory.");
                return;
            }

            bool isStableApi = IsStableJammingDbBuild();
            string payloadName = isStableApi ? StablePayloadFile : DefaultPayloadFile;
            string payloadPath = Path.Combine(modDir, payloadName);

            Logger.LogInfo(
                $"[Loader] Detected Sea Power API: {(isStableApi ? "[stable] (JammingDb)" : "default (0.9.3-261116)")}. Loading payload '{payloadName}'.");

            if (!File.Exists(payloadPath))
            {
                Logger.LogError($"[Loader] Missing payload file: '{payloadPath}'. Reinstall or rebuild SPEAR.");
                return;
            }

            try
            {
                Assembly payloadAsm = Assembly.LoadFrom(payloadPath);
                Type? entryType = payloadAsm.GetType(PayloadEntryType, throwOnError: false);
                if (entryType == null)
                {
                    Logger.LogError($"[Loader] Entry type '{PayloadEntryType}' not found in '{payloadName}'.");
                    return;
                }

                // BaseUnityPlugin's constructor reuses Chainloader.PluginInfos[PluginId]
                // and initializes its ConfigFile pointing at com.spear.seapower.cfg.
                _payloadComponent = gameObject.AddComponent(entryType);
                if (_payloadComponent == null)
                    Logger.LogError($"[Loader] Failed to attach '{PayloadEntryType}' from '{payloadName}'.");
            }
            catch (Exception ex)
            {
                Logger.LogError($"[Loader] Failed to load payload '{payloadName}': {ex}");
            }
        }

        private static bool IsStableJammingDbBuild()
        {
            Type? radarParams = typeof(RadarParameters);
            Type? ecmParams = typeof(ECMParameters);
            return AccessTools.Field(radarParams, "_jamResistanceDb") != null &&
                   AccessTools.Field(ecmParams, "_jamEffectivenessDb") != null;
        }
    }
}
