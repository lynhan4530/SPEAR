using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using DynamicEwMod;
using DynamicIrMod;
using DynamicRcsMod;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.CEC;
using SPEAR.Game.Chaff;
using SPEAR.Guns;
using SPEAR.CIC;
using SPEAR.Ai;
using SPEAR.AirOps;
using SPEAR.Radar;
using SPEAR.Seeker;
using UnityEngine;

namespace SPEAR.Game
{
    [BepInPlugin(Id, "SPEAR", Version)]
    [BepInDependency(DynamicRcsPlugin.StandaloneId, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(DynamicIrPlugin.StandaloneId, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(CecPlugin.StandaloneId, BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency(EwPlugin.StandaloneId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed partial class SpearPlugin : BaseUnityPlugin
    {
        internal const string Id = "com.spear.seapower";
        internal const string Version = "0.46.0.0";

        private static SpearPlugin? _instance;
        private SensorCatalog? _catalog;
        private Harmony? _harmony;
        private MethodInfo? _seekerLoadMethod;
        private ConfigEntry<bool> _rcsEnabled = null!;
        private ConfigEntry<bool> _irEnabled = null!;
        private ConfigEntry<bool> _cecEnabled = null!;
        private ConfigEntry<bool> _ewEnabled = null!;
        private ConfigEntry<bool> _radarEnabled = null!;
        private ConfigEntry<bool> _seekerEnabled = null!;
        private ConfigEntry<bool> _gunsEnabled = null!;
        private ConfigEntry<bool> _cicEnabled = null!;
        private ConfigEntry<bool> _aiEnabled = null!;
        private ConfigEntry<bool> _airOpsEnabled = null!;

        private void Awake()
        {
            if (_instance != null)
                return;

            _instance = this;
            _rcsEnabled = BindPillar("RCS");
            _irEnabled = BindPillar("IR");
            _cecEnabled = BindPillar("CEC");
            _ewEnabled = BindPillar("EW");
            _radarEnabled = BindPillar("Radar");
            _seekerEnabled = BindPillar("Seeker");
            _gunsEnabled = BindPillar("Guns");
            _cicEnabled = BindPillar("CIC");
            _aiEnabled = BindPillar("AI");
            _airOpsEnabled = BindPillar("AirOps");
            UnitReference.UnitReferencePlugin.BindConfig(Config);
            SpearOverlayUi.Install(Id + ".overlayui");
            InstallSettingsMenu();
            StartCoroutine(StartPillarsAfterLoaders());

            bool enablePrototype = Config.Bind("Seeker", "EnablePrototype", false,
                "Legacy load-time Seeker diagnostics (superseded when [Seeker] Enabled = true). Changes apply on restart.").Value;
            if (!_seekerEnabled.Value && enablePrototype)
                InstallSeekerPrototype();
        }

        private ConfigEntry<bool> BindPillar(string pillar) => Config.Bind(pillar, "Enabled", true,
            $"Load the built-in {pillar} pillar. Hook registration changes apply on restart.");

        private IEnumerator StartPillarsAfterLoaders()
        {
            // BepInEx and Keel can enter the same session at different times.
            // Wait for Keel to finish so any active standalone gets first claim on its hooks.
            yield return null;
            var wait = new WaitForSecondsRealtime(0.25f);
            float deadline = Time.realtimeSinceStartup + 300f;
            while (CompanionLoaders.KeelStarting() && Time.realtimeSinceStartup < deadline)
                yield return wait;

            if (CompanionLoaders.KeelStarting())
            {
                Logger.LogWarning("Keel startup did not finish. Built-in pillar registration was skipped.");
                yield break;
            }

            if (!IsCompatibleGameBuild())
            {
                const string reason = "Incompatible game build";
                Logger.LogError("This SPEAR build targets Sea Power [stable] (0.9.3-261216b+ with JammingDb fields). Built-in pillars disabled.");
                if (_rcsEnabled.Value) _pillarStatuses["RCS"] = reason;
                if (_irEnabled.Value) _pillarStatuses["IR"] = reason;
                if (_cecEnabled.Value) _pillarStatuses["CEC"] = reason;
                if (_ewEnabled.Value) _pillarStatuses["EW"] = reason;
                if (_radarEnabled.Value) _pillarStatuses["Radar"] = reason;
                if (_seekerEnabled.Value) _pillarStatuses["Seeker"] = reason;
                if (_gunsEnabled.Value) _pillarStatuses["Guns"] = reason;
                if (_cicEnabled.Value) _pillarStatuses["CIC"] = reason;
                if (_aiEnabled.Value) _pillarStatuses["AI"] = reason;
                if (_airOpsEnabled.Value) _pillarStatuses["AirOps"] = reason;
                yield break;
            }

            StartPillar(_rcsEnabled, DynamicRcsPlugin.StandaloneId, "DynamicRcsMod.dll",
                DynamicRcsPlugin.InitializeCore, DynamicRcsPlugin.Shutdown);
            StartPillar(_irEnabled, DynamicIrPlugin.StandaloneId, "DynamicIrMod.dll",
                DynamicIrPlugin.InitializeCore, DynamicIrPlugin.Shutdown);
            StartPillar(_cecEnabled, CecPlugin.StandaloneId, "CecMod.dll",
                CecPlugin.InitializeCore, CecPlugin.Shutdown);
            StartPillar(_ewEnabled, EwPlugin.StandaloneId, "DynamicEwMod.dll",
                EwPlugin.InitializeCore, EwPlugin.Shutdown);
            if (_radarEnabled.Value || _seekerEnabled.Value)
            {
                ChaffCloudRegistry.PreloadCatalog(Logger);
                ChaffCloudRegistry.BindSharedConfig(
                    Config.Bind("Radar.Propagation", "EnableChaffClutter", true,
                        "Apply symmetric 3D passive chaff clutter, STC/sidelobe saturation, two-way radar path attenuation, and one-way CW/SARH illuminator shadowing."));
            }
            StartPillar(_radarEnabled, "", "",
                RadarPlugin.InitializeCore, RadarPlugin.Shutdown);
            StartPillar(_seekerEnabled, "", "",
                SeekerPlugin.InitializeCore, SeekerPlugin.Shutdown);
            if (RadarPlugin.IsActive || SeekerPlugin.IsActive)
                EgBridge.WarnIfSeekerOrRadarConflict(Logger);
            if (!_gunsEnabled.Value)
            {
                Logger.LogInfo("[Guns] Disabled. No hooks registered.");
                _pillarStatuses["Guns"] = "Disabled";
            }
            else
            {
                bool overrideOverlappingGunMods = Config.Bind("Guns", "OverrideOverlappingGunMods", true,
                    "Automatically yield overlapping third-party gun fire-control hooks (such as AlternativeWeaponsControl's local solution, spotting bypass, and director channel hooks) to SPEAR while preserving that mod's UI, orders, and missile features. Changes apply on restart.").Value;
                _pillarStatuses["Guns"] = GunsPlugin.Initialize(Logger, overrideOverlappingGunMods) ? "Built-in active" : "Initialization failed";
            }
            StartPillar(_cicEnabled, "", "",
                CicPlugin.InitializeCore, CicPlugin.Shutdown);
            StartPillar(_aiEnabled, "", "",
                AiPlugin.InitializeCore, AiPlugin.Shutdown);
            StartPillar(_airOpsEnabled, "", "",
                AirOpsPlugin.InitializeCore, AirOpsPlugin.Shutdown);
            if (RadarPlugin.IsActive || SeekerPlugin.IsActive)
                ChaffCloudRegistry.Initialize(Logger);
            UnitReference.UnitReferencePlugin.Initialize(Logger, Config);
        }

        private static bool IsCompatibleGameBuild() =>
            AccessTools.Field(typeof(RadarParameters), "_jamResistanceDb") != null &&
            AccessTools.Field(typeof(ECMParameters), "_jamEffectivenessDb") != null;

        private void StartPillar(ConfigEntry<bool> enabled, string standaloneId, string assemblyFile,
            Action<ManualLogSource, ConfigFile> initialize, Action shutdown)
        {
            string pillar = enabled.Definition.Section;
            if (!enabled.Value)
            {
                Logger.LogInfo($"[{pillar}] Disabled. No hooks or overlay registered.");
                _pillarStatuses[pillar] = "Disabled";
                return;
            }

            if (!string.IsNullOrEmpty(standaloneId) && CompanionLoaders.StandaloneOwnsHooks(standaloneId, assemblyFile))
            {
                Logger.LogInfo($"[{pillar}] Standalone detected. Built-in hooks and overlay were skipped.");
                _pillarStatuses[pillar] = "Standalone active";
                return;
            }

            try
            {
                initialize(Logger, Config);
                _pillarStatuses[pillar] = Harmony.HasAnyPatches(Id + "." + pillar.ToLowerInvariant())
                    ? "Built-in active" : "Initialization failed";
            }
            catch (Exception ex)
            {
                shutdown();
                _pillarStatuses[pillar] = "Initialization failed";
                Logger.LogError($"[{pillar}] Built-in initialization failed: {ex}");
            }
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

            GunsPlugin.Shutdown();
            ChaffCloudRegistry.Shutdown();
            UnitReference.UnitReferencePlugin.Shutdown();
            AirOpsPlugin.Shutdown();
            AiPlugin.Shutdown();
            CicPlugin.Shutdown();
            SeekerPlugin.Shutdown();
            RadarPlugin.Shutdown();
            EwPlugin.Shutdown();
            CecPlugin.Shutdown();
            DynamicIrPlugin.Shutdown();
            DynamicRcsPlugin.Shutdown();
            _settingsHarmony?.UnpatchSelf();
            SpearOverlayUi.Uninstall();
            _instance = null;
        }
    }
}
