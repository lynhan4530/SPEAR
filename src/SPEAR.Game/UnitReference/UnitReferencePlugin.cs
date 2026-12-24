using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SPEAR.Game;

namespace SPEAR.Game.UnitReference
{
    internal static class UnitReferencePlugin
    {
        internal const string OwnerId = "com.spear.seapower.unitref";

        private static Harmony? _harmony;
        private static ConfigEntry<bool>? _enabled;
        private static int _generation = 1;

        internal static ManualLogSource? Log { get; private set; }
        internal static int Generation => _generation;
        internal static bool IsActive => _harmony != null && (_enabled?.Value ?? true);
        internal static bool IsEnabled => _enabled?.Value ?? true;

        internal static void BindConfig(ConfigFile config)
        {
            _enabled = config.Bind("UI", "EnableUnitReferenceCards", true,
                "Enrich Sea Power's native Unit Reference stat cards and live Sensor Info panels with active SPEAR specs (zero .ini modifications).");
            _enabled.SettingChanged += (_, _) => InvalidateAll();
        }

        internal static void SetEnabled(bool enabled)
        {
            if (_enabled != null && _enabled.Value != enabled)
                _enabled.Value = enabled;
            else
                InvalidateAll();
        }

        internal static void Initialize(ManualLogSource logger, ConfigFile config)
        {
            if (_harmony != null)
                return;

            Log = logger;
            if (_enabled == null)
                BindConfig(config);

            var errors = new List<string>();
            _harmony = PillarHooks.Install("UnitReference", OwnerId, typeof(UnitReferencePlugin), logger, errors);
            if (_harmony == null)
                return;

            UnitReferenceMetadataCache.Reset();
            InvalidateAll();
            PillarHooks.ReportActive("UnitReference", _harmony, logger);
        }

        internal static void InvalidateAll()
        {
            _generation++;
            UnitReferenceMetadataCache.InvalidateComputed();
        }

        internal static void Shutdown()
        {
            _generation++;
            UnitReferenceMetadataCache.Reset();

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }
    }
}
