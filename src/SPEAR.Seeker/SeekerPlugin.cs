#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;
using SPEAR.Seeker.State;
using SPEAR.Seeker.UI;
using UnityEngine;

namespace SPEAR.Seeker
{
    internal static class SeekerPlugin
    {
        internal const string OwnerId = "com.spear.seapower.seeker";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsActive { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();

        private static Harmony _harmony;
        private static GameObject _host;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            SeekerConfig.Bind(config);
            LoadEmbeddedMissileProfiles(logger);

            _harmony = PillarHooks.Install("Seeker", OwnerId, typeof(SeekerPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            _host = new GameObject("SpearSeekerUiHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<SeekerDebugOverlay>();

            IsActive = true;
            PillarHooks.ReportActive("Seeker", _harmony, logger);
        }

        internal static void Shutdown()
        {
            IsActive = false;
            SeekerStateManager.ClearAll();
            SeekerStateManager.Catalog.Clear();
            SeekerStateManager.Classifier.Clear();

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }

            if (_host != null)
            {
                UnityEngine.Object.Destroy(_host);
                _host = null;
            }
        }

        private static void LoadEmbeddedMissileProfiles(ManualLogSource logger)
        {
            SeekerStateManager.Classifier.Clear();
            try
            {
                using Stream stream = typeof(SeekerPlugin).Assembly
                    .GetManifestResourceStream("DynamicEwMod.Data.missile_eccm_profiles.csv");
                if (stream == null)
                {
                    logger?.LogWarning("[Seeker] Embedded missile_eccm_profiles.csv not found; using pattern and INI heuristics.");
                    return;
                }

                using var reader = new StreamReader(stream);
                int count = SeekerStateManager.Classifier.LoadCsv(reader);
                logger?.LogInfo($"[Seeker] Loaded {count} RF missile seeker profiles from embedded table.");
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Failed to load embedded missile table: {ex.Message}");
            }
        }
    }
}
