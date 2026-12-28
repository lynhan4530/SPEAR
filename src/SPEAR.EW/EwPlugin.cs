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
        internal static bool IsActive => _harmony != null;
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

            EwCapabilityBridge.Invalidate = State.EwUnitStateManager.InvalidateProfileCaches;
            EwCapabilityBridge.Load = State.EwC2AttackManager.GetLoad;
            EwCapabilityBridge.Mode = id => State.EwUnitStateManager.GetEffectiveEaMode(State.EwUnitStateManager.FindUnit(id));
            EwCapabilityBridge.SetMode = (id, mode) => State.EwUnitStateManager.SetUnitEaMode(State.EwUnitStateManager.FindUnit(id), mode);
            if (EwConfig.EnableExternalEwProfiles)
                EwExternalProfileLoader.LoadFromActiveMods(message => Log.LogInfo(message));
            else
                EwExternalProfileLoader.Reload();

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

            try
            {
                DcmEwBridge.Initialize(Log);
            }
            catch (Exception ex)
            {
                Log.LogWarning($"[EW] Dynamic Campaign Mod bridge initialization failed: {ex}");
            }

            _host = new GameObject("SpearEwUiHost") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(_host);
            _host.AddComponent<EwDebugOverlay>();
            _host.AddComponent<EwEnergyStripHud>();
            _host.AddComponent<EwMapOverlayManager>();
            EwDrawerShell.RegisterView(EwDrawerTab.Ew, "ELECTRONIC WARFARE", "EW", EwIconKind.Sliders, new EwControlsView());
            EwDrawerShell.RegisterView(EwDrawerTab.Profile3D, "3D ELEVATION PROFILE", "3D", EwIconKind.Scope, new Ew3DProfileView());
            EwDrawerShell.RegisterView(EwDrawerTab.Elint, "ELINT INTERCEPTS", "ELINT", EwIconKind.Elint, new EwElintView());
            EwDrawerShell.RegisterView(EwDrawerTab.Orbit, "RACETRACK ORBIT", "ORBIT", EwIconKind.Orbit, new EwOrbitView());
            _host.AddComponent<EwDrawerHost>();
            _host.AddComponent<EwWarningAudio>();
            IsLoaded = true;
            PillarHooks.ReportActive("EW", _harmony, logger);
        }

        internal static void ResetMission(bool releaseOrders = false)
        {
            // IDs and formation keys are mission-local. A clock comparison misses
            // same-time restarts and loading a save later than the previous one.
            State.EwAutoCrewManager.ClearAll(releaseOrders);
            State.EwC2AttackManager.ClearAll();
            State.EwCounterArmManager.ClearAll();
            State.EwShotCallerManager.ResetOnMissionLoad();
            State.EwRacetrackManager.ResetMission();
            State.EwMultiPodAndSurgeManager.ResetMission();
            State.EwJammerRegistry.ResetMission();
            State.CarrierLaunchStandby.ResetMission();
            State.EwUnitStateManager.ResetMission();
            State.EwTerminalState.ResetMission();
            Patches.DirectionalJammingPatch.ResetSeekerJamCache();
            State.EwDatalinkRelayManager.Reset();
            State.EwTriangulationManager.ResetMission();
            UI.EwTriangulationEllipseStyle.Reset();
            State.EwElintJournal.ClearAll();
            State.EwWarningManager.ResetMission();
            UI.EwWarningAudio.ResetMission();
            UI.EwDrawerShell.ResetMission();
            DcmEwBridge.ResetMission();
        }

        internal static void Shutdown()
        {
            EwCapabilityBridge.Invalidate = null;
            EwCapabilityBridge.Load = null;
            EwCapabilityBridge.Mode = null;
            EwCapabilityBridge.SetMode = null;
            CecEwBridge.Shutdown();
            DcmEwBridge.Shutdown();
            ResetMission(releaseOrders: true);
            if (_harmony == null)
                return;

            _harmony.UnpatchSelf();
            _harmony = null;
            UI.EwDrawerShell.Shutdown();
            if (_host != null)
            {
                UnityEngine.Object.Destroy(_host);
                _host = null;
            }
            IsLoaded = false;
        }
    }
}
