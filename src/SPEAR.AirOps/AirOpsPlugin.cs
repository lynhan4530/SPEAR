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

        private static ConfigEntry<bool> _enableDeckPhysicsGates;
        private static ConfigEntry<bool> _autoTurnPlayerCarriersIntoWind;
        private static ConfigEntry<bool> _enableSeaStateAndRastLimits;
        private static ConfigEntry<bool> _enableFlightDeckStatusBar;
        private static ConfigEntry<bool> _enableRastHaulDownAnimation;

        internal static bool EnableDeckPhysicsGates => _enableDeckPhysicsGates?.Value ?? true;
        internal static bool AutoTurnPlayerCarriersIntoWind => _autoTurnPlayerCarriersIntoWind?.Value ?? true;
        internal static bool EnableSeaStateAndRastLimits => _enableSeaStateAndRastLimits?.Value ?? true;
        internal static bool EnableFlightDeckStatusBar => _enableFlightDeckStatusBar?.Value ?? true;
        internal static bool EnableRastHaulDownAnimation => _enableRastHaulDownAnimation?.Value ?? true;

        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            if (config != null)
            {
                _enableDeckPhysicsGates = config.Bind("AirOps", "EnableDeckPhysicsGates", true,
                    "Enable Wind-Over-Deck, crosswind, sea-state/RAST, sustained list, and fire flight-deck physics gates.");
                _autoTurnPlayerCarriersIntoWind = config.Bind("AirOps", "AutoTurnPlayerCarriersIntoWind", true,
                    "Automatically turn player-controlled carriers into the wind during air ops. Any manual course or waypoint order immediately yields helm.");
                _enableSeaStateAndRastLimits = config.Bind("AirOps", "EnableSeaStateAndRastLimits", true,
                    "Enforce realistic 3-tier sea-state and RAST/Beartrap recovery-assist limits independent of vanilla RestrictAirOpsBySeaState.");
                _enableFlightDeckStatusBar = config.Bind("AirOps", "EnableFlightDeckStatusBar", true,
                    "Show the compact single-row native NoesisGUI takeoff/landing status bar inside the Flight Deck window.");
                _enableRastHaulDownAnimation = config.Bind("AirOps", "EnableRastHaulDownAnimation", true,
                    "Render a procedural steel RAST/Beartrap haul-down cable and deck-matched touchdown winching for compatible ship/helicopter pairs.");
            }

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
            AirOpsDeckRuntimeState.Reset();
            AirOpsPackageAllocator.Reset();
            AirOpsFuelAndReachHelper.ResetCache();
            Patches.CsgPackageAndTotPatch.Reset();
            Patches.CapAndAlertPatch.Reset();
            Patches.AirOpsFlightProfilePatch.Reset();
            Patches.FlightDeckStatusUiPatch.Reset();
            Patches.RastHaulDownVisualPatch.Reset();
        }

        internal static void Shutdown()
        {
            IsActive = false;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            AirOpsRuntimeState.Reset();
            AirOpsDeckRuntimeState.Reset();
            AirOpsPackageAllocator.Reset();
            AirOpsFuelAndReachHelper.ResetCache();
            Patches.CsgPackageAndTotPatch.Reset();
            Patches.CapAndAlertPatch.Reset();
            Patches.AirOpsFlightProfilePatch.Reset();
            Patches.FlightDeckStatusUiPatch.Reset();
            Patches.RastHaulDownVisualPatch.Reset();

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
