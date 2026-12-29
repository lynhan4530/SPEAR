#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;
using DynamicRcsMod.Bridges;
using DynamicRcsMod.Core;
using DynamicRcsMod.UI;
using HarmonyLib;
using SPEAR.Game;

namespace DynamicRcsMod
{
    // The module is started and owned by SPEAR's single game plugin.
    internal static class DynamicRcsPlugin
    {
        internal const string StandaloneId = "com.dynamicrcs.seapower";
        internal const string OwnerId = "com.spear.seapower.rcs";

        internal static ManualLogSource Log { get; private set; }
        internal static bool IsActive => _harmony != null;
        internal static readonly List<string> PatchErrors = new List<string>();
        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            DynamicRcsConfig.Initialize(config);

            string assemblyDir = Path.GetDirectoryName(typeof(DynamicRcsPlugin).Assembly.Location);
            RcsTables.Initialize(assemblyDir, message => logger.LogInfo(message), message => logger.LogWarning(message));
            _harmony = PillarHooks.Install("RCS", OwnerId, typeof(DynamicRcsPlugin), logger, PatchErrors);
            if (_harmony == null)
                return;

            try
            {
                EgBridge.Initialize(_harmony);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[RCS] ExtendedGuidance bridge initialization failed: {ex.Message}");
            }

            RcsExternalProfileLoader.Reload(newMission: true);
            DynamicRcsOverlay.EnsureHostExists();
            PillarHooks.ReportActive("RCS", _harmony, logger);
        }

        internal static void Shutdown()
        {
            if (_harmony == null)
                return;

            EgBridge.Detach();
            _harmony.UnpatchSelf();
            _harmony = null;
            RcsExternalProfileLoader.Reset();
            if (DynamicRcsOverlay.Instance != null)
                UnityEngine.Object.Destroy(DynamicRcsOverlay.Instance.gameObject);
        }
    }
}
