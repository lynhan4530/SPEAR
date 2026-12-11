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
using UnityEngine;

namespace DynamicRcsMod
{
    // The module is started and owned by SPEAR's single game plugin.
    internal static class DynamicRcsPlugin
    {
        internal const string StandaloneId = "com.dynamicrcs.seapower";
        internal const string OwnerId = "com.spear.seapower.rcs";

        internal static ManualLogSource Log { get; private set; }
        internal static readonly List<string> PatchErrors = new List<string>();
        private static Harmony _harmony;

        internal static void InitializeCore(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            PatchErrors.Clear();
            DynamicRcsConfig.Initialize(config);

            string assemblyDir = Path.GetDirectoryName(typeof(DynamicRcsPlugin).Assembly.Location);
            RcsTables.Initialize(assemblyDir);
            _harmony = new Harmony(OwnerId);
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(DynamicRcsPlugin).Assembly))
            {
                if (type?.Namespace == null ||
                    !type.Namespace.StartsWith("DynamicRcsMod.", StringComparison.Ordinal) ||
                    !type.IsDefined(typeof(HarmonyPatch), inherit: true))
                    continue;

                try
                {
                    _harmony.CreateClassProcessor(type).Patch();
                }
                catch (Exception ex)
                {
                    PatchErrors.Add(type.Name);
                    Log.LogError($"[RCS] Harmony patch failed for {type.FullName}: {ex}");
                }
            }

            if (PatchErrors.Count != 0)
            {
                Shutdown();
                Log.LogError("[RCS] Built-in initialization failed. RCS hooks were rolled back.");
                return;
            }

            try
            {
                EgBridge.Initialize(_harmony);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[RCS] ExtendedGuidance bridge initialization failed: {ex.Message}");
            }

            DynamicRcsOverlay.EnsureHostExists();
            int patchedMethods = 0;
            foreach (var method in _harmony.GetPatchedMethods())
                patchedMethods++;

            Log.LogInfo($"[RCS] Built-in DynamicRCS active. Patch owner: {OwnerId}. Game methods patched: {patchedMethods}. Patch errors: 0.");
        }

        internal static void Shutdown()
        {
            if (_harmony == null)
                return;

            EgBridge.Detach();
            _harmony.UnpatchSelf();
            _harmony = null;
            if (DynamicRcsOverlay.Instance != null)
                UnityEngine.Object.Destroy(DynamicRcsOverlay.Instance.gameObject);
        }
    }
}
