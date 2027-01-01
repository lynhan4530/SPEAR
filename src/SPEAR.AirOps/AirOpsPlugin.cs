#nullable disable
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine.SceneManagement;

namespace SPEAR.AirOps
{
    public static class AirOpsPlugin
    {
        internal const string OwnerId = "com.spear.seapower.airops";
        internal static ManualLogSource Log { get; private set; }
        public static bool IsActive { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();

        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            _harmony = PillarHooks.Install("AirOps", OwnerId, typeof(AirOpsPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            SceneManager.sceneUnloaded += OnSceneUnloaded;
            IsActive = true;
            PillarHooks.ReportActive("AirOps", _harmony, logger);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            AirOpsRuntimeState.Reset();
            AirOpsPackageAllocator.Reset();
            AirOpsFuelAndReachHelper.ResetCache();
            Patches.CsgPackageAndTotPatch.Reset();
            Patches.CapAndAlertPatch.Reset();
            Patches.AirOpsFlightProfilePatch.Reset();
        }

        internal static void Shutdown()
        {
            IsActive = false;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            AirOpsRuntimeState.Reset();
            AirOpsPackageAllocator.Reset();
            AirOpsFuelAndReachHelper.ResetCache();
            Patches.CsgPackageAndTotPatch.Reset();
            Patches.CapAndAlertPatch.Reset();
            Patches.AirOpsFlightProfilePatch.Reset();

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }

        public static string GetQaSnapshotJson()
        {
            return AirOpsRuntimeState.BuildQaSnapshotJson();
        }
    }
}
