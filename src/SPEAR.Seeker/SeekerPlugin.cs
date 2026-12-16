#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;
using SPEAR.Seeker.Data;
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
            SeekerExternalProfileLoader.Reset();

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
            SeekerExternalProfileLoader.Reset();
            SeekerStateManager.ClearIniFlags();
            SeekerStateManager.Catalog.Clear();
            SeekerStateManager.Classifier.Clear();
            SeekerStateManager.Countermeasures.Clear();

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
            var classifier = SeekerStateManager.Classifier;
            classifier.Clear();
            var assembly = typeof(SeekerPlugin).Assembly;
            // Keep the existing simulation table. It doubles as the display fallback.
            try
            {
                using Stream stream = assembly.GetManifestResourceStream("DynamicEwMod.Data.missile_eccm_profiles.csv");
                if (stream == null)
                    logger?.LogWarning("[Seeker] Embedded missile_eccm_profiles.csv not found; using pattern and INI heuristics.");
                else
                {
                    using var reader = new StreamReader(stream);
                    classifier.LoadCsv(reader);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Failed to load embedded missile table: {ex.Message}");
            }
            try
            {
                using Stream stream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.07_Countermeasures.csv");
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    int cmCount = SeekerStateManager.Countermeasures.LoadCsv(reader);
                    if (cmCount > 0)
                        logger?.LogInfo($"[Seeker] Loaded {cmCount} countermeasure catalog entries.");
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Failed to load countermeasure catalog: {ex.Message}");
            }
            try
            {
                using Stream stream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.02_RF_Seekers.csv");
                if (stream != null)
                {
                    using var reader = new StreamReader(stream);
                    int count = classifier.LoadSeekerCsv(reader);
                    if (count > 0)
                    {
                        logger?.LogInfo($"[Seeker] Loaded {count} RF catalog entries.");
                        return;
                    }
                }
                logger?.LogWarning("[Seeker] RF catalog missing or empty. Using legacy labels.");
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Using legacy labels after RF catalog error: {ex.Message}");
            }
        }
    }
}
