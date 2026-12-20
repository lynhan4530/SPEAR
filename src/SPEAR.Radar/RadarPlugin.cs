#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;
using SPEAR.Radar.Data;
using SPEAR.Radar.State;
using SPEAR.Radar.UI;
using UnityEngine;

namespace SPEAR.Radar
{
    internal static class RadarPlugin
    {
        internal const string OwnerId = "com.spear.seapower.radar";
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
            RadarConfig.Bind(config);
            LoadEmbeddedRadarProfiles(logger);
            RadarExternalProfileLoader.Reset();

            _harmony = PillarHooks.Install("Radar", OwnerId, typeof(RadarPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            _host = new GameObject("SpearRadarUiHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<RadarDebugOverlay>();

            IsActive = true;
            PillarHooks.ReportActive("Radar", _harmony, logger);
        }

        internal static void Shutdown()
        {
            IsActive = false;
            RadarStateManager.ClearMissionState();
            RadarStateManager.ClearAllCaches();
            RadarExternalProfileLoader.Reset();
            RadarStateManager.Catalog.Clear();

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

        private static void LoadEmbeddedRadarProfiles(ManualLogSource logger)
        {
            var catalog = RadarStateManager.Catalog;
            catalog.Clear();
            try
            {
                var assembly = typeof(RadarPlugin).Assembly;
                using Stream stream = assembly.GetManifestResourceStream("SPEAR.Radar.Data.01_Radar_Profiles.csv");
                if (stream == null)
                {
                    logger?.LogWarning("[Radar] Embedded 01_Radar_Profiles.csv not found; using runtime heuristics.");
                    return;
                }
                using var reader = new StreamReader(stream);
                int count = catalog.LoadCsv(reader);
                logger?.LogInfo($"[Radar] Loaded {count} radar catalog profiles.");
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Radar] Failed to load radar catalog: {ex.Message}");
            }
        }
    }
}
