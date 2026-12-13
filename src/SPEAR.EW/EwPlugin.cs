#nullable disable
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Core;
using DynamicEwMod.Data;
using DynamicEwMod.UI;
using HarmonyLib;
using SPEAR.Game;
using UnityEngine;

namespace DynamicEwMod
{
    internal static class EwPlugin
    {
        internal const string StandaloneId = "com.dynamicew.seapower";
        internal const string OwnerId = "com.spear.seapower.ew";
        public const string PluginVersion = "0.6.1";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsLoaded { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();
        private static Harmony _harmony;
        private static GameObject _host;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            Log = logger;
            EwConfig.Bind(config);
            EwTableDatabase.Initialize(message => Log.LogInfo(message), typeof(EwPlugin).Assembly);
            ModCompat.Detect(Log);
            _harmony = PillarHooks.Install("EW", OwnerId, typeof(EwPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            try
            {
                EgEwBridge.Initialize(_harmony, Log);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[EW] ExtendedGuidance bridge initialization failed: {ex}");
            }

            try
            {
                CecEwBridge.Initialize(_harmony, Log);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[EW] Companion bridge initialization failed: {ex}");
            }

            _host = new GameObject("SpearEwUiHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<EwDebugOverlay>();
            _host.AddComponent<EwEnergyStripHud>();
            _host.AddComponent<EwMapOverlayManager>();
            var profileWindow = _host.AddComponent<Ew3DProfileWindow>();
            _host.AddComponent<EwElintWindow>().ProfileWindow = profileWindow;
            IsLoaded = true;
            PillarHooks.ReportActive("EW", _harmony, logger);
        }

        internal static void Shutdown()
        {
            State.EwElintJournal.ClearAll();
            State.EwCounterArmManager.ClearAll();
            if (_harmony == null)
                return;

            _harmony.UnpatchSelf();
            _harmony = null;
            if (_host != null)
            {
                UnityEngine.Object.Destroy(_host);
                _host = null;
            }
            IsLoaded = false;
        }
    }
}
