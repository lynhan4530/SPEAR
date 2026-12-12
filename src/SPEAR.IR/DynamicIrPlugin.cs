#nullable disable
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using DynamicIrMod.Patches;
using DynamicIrMod.Thermal;
using DynamicIrMod.UI;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine.SceneManagement;

namespace DynamicIrMod
{
    internal static class DynamicIrPlugin
    {
        internal const string StandaloneId = "com.dynamicir.seapower";
        internal const string OwnerId = "com.spear.seapower.ir";
        public const string PluginVersion = "1.2.0";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsLoaded { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();
        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            Log = logger;
            DynamicIrConfig.Initialize(config);
            ExtendedGuidanceDetector.Refresh();
            _harmony = PillarHooks.Install("IR", OwnerId, typeof(DynamicIrPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            EgIrSeekerBridge.Initialize(_harmony);
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            DynamicIrOverlay.EnsureHostExists();
            IsLoaded = true;
            PillarHooks.ReportActive("IR", _harmony, logger);
        }

        internal static void Shutdown()
        {
            if (_harmony == null)
                return;

            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            EgIrSeekerBridge.Detach();
            _harmony.UnpatchSelf();
            _harmony = null;
            DynamicIrOverlay.ReleaseHost();
            IsLoaded = false;
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            ThermalProfileCatalog.ClearAll();
            DynamicIrOverlay.ClearTelemetry();
            UncagedIrSeekerPatch.ResetDiagnostics();
            SunSeekerSpoofPatch.ClearAll();
            SunSeekerSpoofPatch.ResetDiagnostics();
            ExtendedGuidanceDetector.Refresh();
        }
    }
}
