using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using AnchorChain;
using BepInEx;
using BepInEx.Bootstrap;
using DynamicRcsMod;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Game
{
    [BepInPlugin(Id, "SPEAR", Version)]
    [BepInDependency(DynamicRcsPlugin.StandaloneId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class SpearPlugin : BaseUnityPlugin
    {
        internal const string Id = "com.spear.seapower";
        internal const string Version = "0.2.0";

        private static SpearPlugin? _instance;
        private SensorCatalog? _catalog;
        private Harmony? _harmony;
        private MethodInfo? _seekerLoadMethod;

        private void Awake()
        {
            if (_instance != null)
                return;

            _instance = this;
            var rcsEnabled = Config.Bind("RCS", "Enabled", true,
                "Load the built-in DynamicRCS pillar. Changes to hook registration apply on restart.");
            if (rcsEnabled.Value)
                StartCoroutine(StartRcsAfterLoaders());
            else
                Logger.LogInfo("[RCS] Disabled. No RCS hooks or overlay registered.");

            if (Config.Bind("Seeker", "EnablePrototype", false,
                "Enable the experimental load-time Seeker diagnostics. Changes apply on restart.").Value)
                InstallSeekerPrototype();
        }

        private IEnumerator StartRcsAfterLoaders()
        {
            // BepInEx and Anchor Chain can enter the same session at different times.
            // Wait for Keel to finish so the standalone gets first claim on its hooks.
            yield return null;
            var wait = new WaitForSecondsRealtime(0.25f);
            float deadline = Time.realtimeSinceStartup + 300f;
            while (CompanionLoaders.KeelStarting() && Time.realtimeSinceStartup < deadline)
                yield return wait;

            if (CompanionLoaders.KeelStarting())
            {
                Logger.LogWarning("[RCS] Keel startup did not finish. Built-in RCS was skipped.");
                yield break;
            }

            if (CompanionLoaders.StandaloneRcsOwnsHooks())
            {
                Logger.LogInfo("[RCS] Standalone detected. Built-in RCS hooks and overlay were skipped.");
                yield break;
            }

            DynamicRcsPlugin.InitializeCore(Logger, Config);
        }

        private void InstallSeekerPrototype()
        {
            _seekerLoadMethod = AccessTools.Method(typeof(AmmunitionParameters), "loadWeaponParameters",
                new[] { typeof(IniHandler) });

            // The DynamicEW postfix on this target modifies a separate gameplay effect.
            // SPEAR only observes the loaded definition and never changes the game object.
            IEnumerable<string>? owners =
                _seekerLoadMethod == null ? null : Harmony.GetPatchInfo(_seekerLoadMethod)?.Owners;
            var activation = HookActivation.Evaluate(true, _seekerLoadMethod != null,
                owners ?? Array.Empty<string>(), Array.Empty<string>());
            if (activation.Status != HookStatus.Ready || _seekerLoadMethod == null)
            {
                Logger.LogInfo($"[Seeker] Classification adapter: {activation.Status}");
                return;
            }

            var postfix = new HarmonyMethod(typeof(SpearPlugin), nameof(RecordSeekerProfile));
            _catalog = new SensorCatalog();
            _harmony = new Harmony(Id);
            _harmony.Patch(_seekerLoadMethod, postfix: postfix);
            Logger.LogInfo("[Seeker] Classification adapter: Ready");
        }

        private static void RecordSeekerProfile(AmmunitionParameters __instance, IniHandler __0)
        {
            if (__instance._guidanceType != AmmunitionParameters.GuidanceType.ActiveRadarHoming)
                return;

            string id = __instance._ammunitionFileName;
            AntennaKind kind = SeekerProfiles.Resolve(id);
            SensorCatalog? catalog = _instance?._catalog;
            if (kind == AntennaKind.Unknown || catalog == null)
                return;

            if (catalog.GetAntennaKind(__instance) == kind)
                return;

            catalog.SetAntennaKind(__instance, kind);
            _instance!.Logger.LogInfo($"[Seeker] Classified {id} as {kind}; source={__0.getFilePath()}");
        }

        private void OnDestroy()
        {
            if (_instance != this)
                return;

            if (_harmony != null && _seekerLoadMethod != null)
                _harmony.Unpatch(_seekerLoadMethod, HarmonyPatchType.Postfix, Id);

            DynamicRcsPlugin.Shutdown();
            _instance = null;
        }
    }

    [ACPlugin(SpearPlugin.Id, "SPEAR", SpearPlugin.Version)]
    public sealed class AnchorChainEntry : IAnchorChainMod
    {
        public void TriggerEntryPoint()
        {
            var manager = Chainloader.ManagerObject;
            if (manager != null && !Chainloader.PluginInfos.ContainsKey(SpearPlugin.Id)
                && manager.GetComponent<SpearPlugin>() == null)
            {
                manager.AddComponent<SpearPlugin>();
            }
        }
    }
}
