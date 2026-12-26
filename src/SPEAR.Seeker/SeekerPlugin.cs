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
using UnityEngine.SceneManagement;

namespace SPEAR.Seeker
{
    internal static class SeekerPlugin
    {
        internal const string OwnerId = "com.spear.seapower.seeker";
        internal static ManualLogSource Log { get; private set; }
        internal static bool IsActive { get; private set; }
        internal static bool YieldIrHooks { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();

        private static Harmony _harmony;
        private static GameObject _host;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            YieldIrHooks = CompanionLoaders.StandaloneOwnsHooks("com.dynamicir.seapower", "DynamicIrMod.dll");
            if (YieldIrHooks)
                logger?.LogInfo("[Seeker] Standalone DynamicIR detected; IR seeker hooks will yield cleanly.");

            SeekerConfig.Bind(config);
            LoadEmbeddedMissileProfiles(logger);
            SeekerExternalProfileLoader.Reset();

            _harmony = PillarHooks.Install("Seeker", OwnerId, typeof(SeekerPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            _host = new GameObject("SpearSeekerUiHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<SeekerDebugOverlay>();

            SceneManager.sceneUnloaded += OnSceneUnloaded;
            IsActive = true;
            PillarHooks.ReportActive("Seeker", _harmony, logger);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            SeekerStateManager.ClearAll();
            SPEAR.Seeker.Patches.IrUncagedLaunchPatch.ResetDiagnostics();
        }

        internal static void Shutdown()
        {
            IsActive = false;
            YieldIrHooks = false;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SeekerStateManager.ClearAll();
            SeekerStateManager.ClearIrProfileCache();
            SeekerStateManager.ClearHazardAndLandNavCaches();
            SeekerExternalProfileLoader.Reset();
            SeekerStateManager.ClearIniFlags();
            SeekerStateManager.Catalog.Clear();
            SeekerStateManager.Classifier.Clear();
            SeekerStateManager.IrClassifier.Clear();
            SeekerStateManager.IrDecoys.Clear();
            SeekerStateManager.OpticalClassifier.Clear();
            SeekerStateManager.LandNavClassifier.Clear();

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
                if (SeekerStateManager.Countermeasures.BuiltInCount == 0)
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
                using Stream irCmStream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.07_Countermeasures.csv");
                if (irCmStream != null)
                {
                    using var reader = new StreamReader(irCmStream);
                    int irCmCount = SeekerStateManager.IrDecoys.LoadCsv(reader);
                    if (irCmCount > 0)
                        logger?.LogInfo($"[Seeker] Loaded {irCmCount} IR decoy catalog entries.");
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Failed to load countermeasure catalog: {ex.Message}");
            }
            try
            {
                using Stream irStream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.03_IR_IIR_Seekers.csv");
                if (irStream != null)
                {
                    using var reader = new StreamReader(irStream);
                    int irCount = SeekerStateManager.IrClassifier.LoadCsv(reader);
                    if (irCount > 0)
                        logger?.LogInfo($"[Seeker] Loaded {irCount} IR/IIR catalog entries.");
                }
                else
                {
                    logger?.LogWarning("[Seeker] Embedded 03_IR_IIR_Seekers.csv not found; using heuristic IR classification.");
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Failed to load IR/IIR catalog: {ex.Message}");
            }
            try
            {
                SeekerStateManager.OpticalClassifier.Clear();
                using Stream laserStream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.05_Laser_Seekers.csv");
                if (laserStream != null)
                {
                    using var reader = new StreamReader(laserStream);
                    int laserCount = SeekerStateManager.OpticalClassifier.LoadLaserSeekersCsv(reader);
                    if (laserCount > 0)
                        logger?.LogInfo($"[Seeker] Loaded {laserCount} laser seeker catalog entries.");
                }
                using Stream desStream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.08_Laser_Designators.csv");
                if (desStream != null)
                {
                    using var reader = new StreamReader(desStream);
                    int desCount = SeekerStateManager.OpticalClassifier.LoadLaserDesignatorsCsv(reader);
                    if (desCount > 0)
                        logger?.LogInfo($"[Seeker] Loaded {desCount} laser designator catalog entries.");
                }
                using Stream tvStream = assembly.GetManifestResourceStream("SPEAR.Seeker.Data.04_TV_EO_Seekers.csv");
                if (tvStream != null)
                {
                    using var reader = new StreamReader(tvStream);
                    int tvCount = SeekerStateManager.OpticalClassifier.LoadTvSeekersCsv(reader);
                    if (tvCount > 0)
                        logger?.LogInfo($"[Seeker] Loaded {tvCount} TV/EO seeker catalog entries.");
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning($"[Seeker] Failed to load optical/laser catalogs: {ex.Message}");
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
