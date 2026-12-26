#nullable disable
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine.SceneManagement;

namespace SPEAR.CEC
{
    internal static class CecPlugin
    {
        internal const string StandaloneId = "com.cecmod.seapower";
        internal const string OwnerId = "com.spear.seapower.cec";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsLoaded { get; private set; }
        internal static bool IsActive => _harmony != null;
        internal static readonly List<string> PatchErrors = new List<string>();
        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            Log = logger;
            CecConfig.Bind(config);
            _harmony = PillarHooks.Install("CEC", OwnerId, typeof(CecPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            try
            {
                CecExternalProfileLoader.EnsureLoaded();
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[CEC] External profile startup scan failed: {ex}");
            }

            try
            {
                EgBridge.Initialize(_harmony);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[CEC] ExtendedGuidance bridge initialization failed: {ex}");
            }

            CecDebugOverlay.EnsureHostExists();
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            IsLoaded = true;
            PillarHooks.ReportActive("CEC", _harmony, logger);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            AegisTimeShareManager.Reset();
        }

        internal static void Shutdown()
        {
            if (_harmony == null)
                return;

            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            AegisTimeShareManager.Reset();
            CecModuleSimulation.Reset();
            EgBridge.Detach();
            _harmony.UnpatchSelf();
            _harmony = null;
            if (CecDebugOverlay.Instance != null)
                UnityEngine.Object.Destroy(CecDebugOverlay.Instance.gameObject);
            IsLoaded = false;
        }
    }
}
