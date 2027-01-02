#nullable disable
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine.SceneManagement;

namespace SPEAR.CIC
{
    internal static class CicPlugin
    {
        internal const string OwnerId = "com.spear.seapower.cic";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsActive { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();

        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            _harmony = PillarHooks.Install("CIC", OwnerId, typeof(CicPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            SceneManager.sceneUnloaded += OnSceneUnloaded;
            IsActive = true;
            PillarHooks.ReportActive("CIC", _harmony, logger);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            CicSurfaceOrientLane.Reset();
            CicPersistenceManager.Reset();
            VlsLaunchPacingRuntime.Reset();
        }

        internal static void Shutdown()
        {
            IsActive = false;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            CicSurfaceOrientLane.Reset();
            CicPersistenceManager.Reset();
            VlsLaunchPacingRuntime.Reset();

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }
    }
}
