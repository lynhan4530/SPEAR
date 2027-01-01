#nullable disable
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using DynamicEwMod.Patches;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine;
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
        private static GameObject _hostObject;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            AiAwsRuntimeState.BindConfig(config);
            _harmony = PillarHooks.Install("AI", OwnerId, typeof(AiPlugin), logger, PatchErrors);
            if (_harmony == null)
            {
                AiAwsRuntimeState.UnbindConfig();
                return;
            }

            _hostObject = new GameObject("SPEAR.AI.RuntimeHost");
            Object.DontDestroyOnLoad(_hostObject);
            _hostObject.AddComponent<AiAwsHotkeyBehaviour>();

            WarningOverhaulPatch.DelegateEvasionToAi = true;
            RacetrackOrbitPatch.DelegateJammerPositioningToAi = true;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            IsActive = true;
            Patches.AewAndTankerSupportPatch.ClearRefuelingCapabilityCache();
            PillarHooks.ReportActive("AI", _harmony, logger);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            AiRuntimeState.Reset();
            AiAwsRuntimeState.Reset();
            AiAswRuntimeState.Reset();
            AiAawcCoordinator.Reset();
            Patches.CountermeasureGatingPatch.ResetFlareBudget();
            Patches.SignatureDisciplinePatch.Reset();
            Patches.EwStandoffAndAntiArmPatch.Reset();
            Patches.WeatherStrikePatch.Reset();
            Patches.LaserGuardAndBuddyPatch.Reset();
            Patches.SeadAndEscortPatch.Reset();
            Patches.JammerAndStrikeFixesPatch.Reset();
            Patches.AewAndTankerSupportPatch.Reset();
            Patches.SupportSelfDefensePatch.Reset();
        }

        internal static void Shutdown()
        {
            IsActive = false;
            WarningOverhaulPatch.DelegateEvasionToAi = false;
            RacetrackOrbitPatch.DelegateJammerPositioningToAi = false;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            AiRuntimeState.Reset();
            AiAwsRuntimeState.Reset();
            AiAswRuntimeState.Reset();
            AiAawcCoordinator.Reset();
            AiAwsRuntimeState.UnbindConfig();
            Patches.CountermeasureGatingPatch.ResetFlareBudget();
            Patches.SignatureDisciplinePatch.Reset();
            Patches.EwStandoffAndAntiArmPatch.Reset();
            Patches.WeatherStrikePatch.Reset();
            Patches.LaserGuardAndBuddyPatch.Reset();
            Patches.SeadAndEscortPatch.Reset();
            Patches.JammerAndStrikeFixesPatch.Reset();
            Patches.AewAndTankerSupportPatch.Reset();
            Patches.SupportSelfDefensePatch.Reset();

            if (_hostObject != null)
            {
                Object.Destroy(_hostObject);
                _hostObject = null;
            }

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
            Patches.AewAndTankerSupportPatch.ClearRefuelingCapabilityCache();
        }
    }
}
