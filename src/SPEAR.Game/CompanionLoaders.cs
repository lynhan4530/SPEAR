using System;
using System.IO;
using System.Reflection;
using BepInEx.Bootstrap;
using DynamicRcsMod;
using HarmonyLib;
using SeaPower;

namespace SPEAR.Game
{
    internal static class CompanionLoaders
    {
        private const string KeelStubId = "dev.sewerlabs.seapowerkeel.stub";
        private static MethodInfo? _keelGetState;
        private static PropertyInfo? _keelStartupComplete;
        private static bool _keelReady;

        internal static bool KeelStarting()
        {
            if (_keelReady)
                return false;

            if (_keelGetState == null)
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.GetName().Name != "SeaPowerKeel")
                        continue;

                    _keelGetState = assembly.GetType("SeaPowerKeel.Keel")?.GetMethod("GetUiState",
                        BindingFlags.Public | BindingFlags.Static);
                    _keelStartupComplete = assembly.GetType("SeaPowerKeel.KeelUiState")?
                        .GetProperty("StartupComplete", BindingFlags.Public | BindingFlags.Instance);
                    break;
                }
            }

            if (_keelGetState == null || _keelStartupComplete == null)
                return Chainloader.PluginInfos.ContainsKey(KeelStubId);

            object? state = _keelGetState.Invoke(null, null);
            _keelReady = state != null && _keelStartupComplete.GetValue(state) is true;
            return !_keelReady;
        }

        internal static bool StandaloneRcsOwnsHooks()
        {
            if (Harmony.HasAnyPatches(DynamicRcsPlugin.StandaloneId) ||
                Chainloader.PluginInfos.ContainsKey(DynamicRcsPlugin.StandaloneId))
                return true;

            // Older Anchor Chain versions can start enabled Workshop plugins after
            // the host component starts. Reserve those installs their hook ownership.
            var directories = Singleton<FileManager>.Instance?.Directories;
            if (directories == null)
                return false;

            foreach (SearchDirectory entry in directories)
            {
                if (entry?.IsChecked == true && entry.DirectoryInfo != null &&
                    File.Exists(Path.Combine(entry.DirectoryInfo.FullName, "DynamicRcsMod.dll")))
                    return true;
            }

            return false;
        }
    }
}
