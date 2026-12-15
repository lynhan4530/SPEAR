#nullable disable
using System;
using System.IO;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;

namespace SPEAR.CEC
{
    /// <summary>
    /// Configuration values for Sea Power CEC (<c>BepInEx/config/com.cecmod.seapower.cfg</c>).
    /// Backing values are stored as plain static booleans so hot-path lookups and standalone
    /// unit tests have zero BepInEx runtime dependency.
    /// </summary>
    public static class CecConfig
    {
        internal static bool SimulateRadarDamage { get; set; } = true;

        public static volatile bool RealisticDatalinkHorizon = true;
        public static volatile bool EnableOthDatalinkRelay = true;

        private static volatile bool _enableExternalProfiles = true;
        private static volatile bool _allowExternalOverrides = false;

        /// <summary>
        /// When true (default), CecMod scans enabled Mod Manager folders for
        /// <c>cec_profiles.ini</c> and <c>cec/*.ini</c> external profile definitions.
        /// </summary>
        public static bool EnableExternalProfiles
        {
            get => _enableExternalProfiles;
            internal set => _enableExternalProfiles = value;
        }

        /// <summary>
        /// When false (default), built-in verified <see cref="CecDataTables"/> entries are
        /// protected and external mods can only add new entity IDs.
        /// Set to true to allow external mods to override built-in profiles.
        /// </summary>
        public static bool AllowExternalOverrides
        {
            get => _allowExternalOverrides;
            internal set => _allowExternalOverrides = value;
        }

        /// <summary>
        /// True once bound to a BepInEx <see cref="ConfigFile"/>.
        /// </summary>
        public static bool IsBound { get; private set; }

        /// <summary>
        /// Path of the active BepInEx config file, if bound.
        /// </summary>
        public static string ConfigFilePath { get; private set; } = string.Empty;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Bind(ConfigFile config)
        {
            CecBepInExConfigBinder.Bind(config);
            IsBound = CecBepInExConfigBinder.IsBound;
            ConfigFilePath = CecBepInExConfigBinder.ConfigFilePath;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ReloadFromDisk()
        {
            if (!IsBound)
                return;

            CecBepInExConfigBinder.Reload();
        }

        /// <summary>
        /// Resets configuration flags directly for standalone unit tests without touching BepInEx.
        /// </summary>
        public static void ResetForTests(bool enableExternalProfiles = true, bool allowExternalOverrides = false,
            bool realisticDatalinkHorizon = true, bool enableOthDatalinkRelay = true)
        {
            _enableExternalProfiles = enableExternalProfiles;
            _allowExternalOverrides = allowExternalOverrides;
            RealisticDatalinkHorizon = realisticDatalinkHorizon;
            EnableOthDatalinkRelay = enableOthDatalinkRelay;
            IsBound = false;
            ConfigFilePath = string.Empty;
        }
    }

    /// <summary>
    /// Isolated BepInEx <see cref="ConfigFile"/> binder so <see cref="CecConfig"/> can be used
    /// in standalone .NET tests without loading <c>BepInEx.dll</c>.
    /// </summary>
    internal static class CecBepInExConfigBinder
    {
        private const string ExternalProfilesSection = "ExternalProfiles";

        private static ConfigFile _configFile;
        private static ConfigEntry<bool> _horizon, _relay;
        private static ConfigEntry<bool> _simulateRadarDamage;
        private static ConfigEntry<bool> _enableExternalProfilesEntry;
        private static ConfigEntry<bool> _allowExternalOverridesEntry;

        internal static bool IsBound => _configFile != null;
        internal static string ConfigFilePath => _configFile?.ConfigFilePath ?? string.Empty;

        internal static void Bind(ConfigFile config)
        {
            try
            {
                _configFile = config;

                var settings = new SPEAR.Game.PillarSettings(config, "CEC", "com.cecmod.seapower");

                _horizon = settings.Bind("Relay", "RealisticDatalinkHorizon", true, "Use per-standard reach and cue-only satellite links.");
                _relay = settings.Bind("Relay", "EnableOthDatalinkRelay", true, "Allow one intermediate relay beyond direct reach.");
                _simulateRadarDamage = settings.Bind("Simulation", "RadarDamageDisablesLink", true,
                    "SPEAR gameplay rule: air-search damage progressively reduces CEC sharing and peer resistance. Switching off alone has no effect.");

                _enableExternalProfilesEntry = settings.Bind(
                    ExternalProfilesSection,
                    "EnableExternalProfiles",
                    true,
                    "Scan enabled Sea Power Mod Manager folders for <ModRoot>/cec_profiles.ini and <ModRoot>/cec/*.ini external CEC profile definitions.");

                _allowExternalOverridesEntry = settings.Bind(
                    ExternalProfilesSection,
                    "AllowExternalOverrides",
                    false,
                    "Allow external mods to override built-in verified CecMod database entries. Keep false (default) to protect verified real-world profiles while still loading new custom mod entities.");

                SyncFromEntries();
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] Failed to bind BepInEx config ({ex.Message}); using defaults.");
            }
        }

        internal static void Reload()
        {
            if (_configFile == null)
                return;

            try
            {
                _configFile.Reload();
                SyncFromEntries();
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] Failed to reload BepInEx config ({ex.Message}).");
            }
        }

        private static void SyncFromEntries()
        {
            CecConfig.RealisticDatalinkHorizon = _horizon?.Value ?? true;
            CecConfig.EnableOthDatalinkRelay = _relay?.Value ?? true;
            if (_simulateRadarDamage != null)
                CecConfig.SimulateRadarDamage = _simulateRadarDamage.Value;
            if (_enableExternalProfilesEntry != null)
                CecConfig.EnableExternalProfiles = _enableExternalProfilesEntry.Value;
            if (_allowExternalOverridesEntry != null)
                CecConfig.AllowExternalOverrides = _allowExternalOverridesEntry.Value;
        }
    }
}
