#nullable disable
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using DynamicEwMod.Patches;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine.SceneManagement;

namespace SPEAR.Ai
{
    internal static class AiPlugin
    {
        internal const string OwnerId = "com.spear.seapower.ai";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsActive { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();

        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            _harmony = PillarHooks.Install("AI", OwnerId, typeof(AiPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            WarningOverhaulPatch.DelegateEvasionToAi = true;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            IsActive = true;
            PillarHooks.ReportActive("AI", _harmony, logger);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            AiRuntimeState.Reset();
            Patches.CountermeasureGatingPatch.ResetFlareBudget();
        }

        internal static void Shutdown()
        {
            IsActive = false;
            WarningOverhaulPatch.DelegateEvasionToAi = false;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            AiRuntimeState.Reset();
            Patches.CountermeasureGatingPatch.ResetFlareBudget();

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }
    }
}
