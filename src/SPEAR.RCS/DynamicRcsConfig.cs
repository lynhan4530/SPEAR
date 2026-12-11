#nullable disable
using System.IO;
using BepInEx;
using BepInEx.Configuration;

namespace DynamicRcsMod
{
    /// <summary>
    /// BepInEx configuration entries for <c>SP_DynamicRCS</c>, exposing live toggles for
    /// external store penalties, pylon floors, bay-door bloom, 3D aspect, FCR aspect, and UI.
    /// </summary>
    internal static class DynamicRcsConfig
    {
        private static ConfigFile _config;

        public static ConfigEntry<bool> EnableMod { get; private set; }
        public static ConfigEntry<bool> EnableExternalStoresRcs { get; private set; }
        public static ConfigEntry<bool> EnablePylonFloorRcs { get; private set; }
        public static ConfigEntry<bool> F35WingtipSidewinderStealthException { get; private set; }
        public static ConfigEntry<bool> EnableBayDoorBloom { get; private set; }
        public static ConfigEntry<float> BayDoorMinBloomSeconds { get; private set; }
        public static ConfigEntry<float> BayDoorBloomRcsM2 { get; private set; }
        public static ConfigEntry<float> StealthBayDoorCloseDelaySeconds { get; private set; }
        public static ConfigEntry<bool> Enable3DAspectAndBankGlint { get; private set; }
        public static ConfigEntry<float> BankGlintStartDegrees { get; private set; }
        public static ConfigEntry<float> TailAspectMultiplier { get; private set; }
        public static ConfigEntry<bool> EnableFcrAspectRealism { get; private set; }
        public static ConfigEntry<bool> EnableCuratedCleanBaselines { get; private set; }
        public static ConfigEntry<bool> EnableMissilePlumeRcs { get; private set; }
        public static ConfigEntry<float> MissilePlumeStrengthMultiplier { get; private set; }
        public static ConfigEntry<bool> EnableVesselAspectRealism { get; private set; }
        public static ConfigEntry<bool> EnableVesselDamageAndFireRcs { get; private set; }
        public static ConfigEntry<float> VesselDamageSeverityMultiplier { get; private set; }
        public static ConfigEntry<bool> EnableExtendedGuidanceBridge { get; private set; }
        public static ConfigEntry<bool> EnableF10Overlay { get; private set; }
        public static ConfigEntry<bool> DebugLogging { get; private set; }

        public static void Initialize(ConfigFile hostConfig)
        {
            if (_config != null)
                return;

            _config = hostConfig;
            EnableMod = _config.Bind("RCS", "Enabled", true);

            string legacyPath = Path.Combine(Paths.ConfigPath, "com.dynamicrcs.seapower.cfg");
            ConfigFile legacy = File.Exists(legacyPath) ? new ConfigFile(legacyPath, saveOnInit: false) : null;
            if (legacy != null)
                legacy.SaveOnConfigSet = false;

            ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description)
            {
                T initialValue = legacy == null ? defaultValue : legacy.Bind(section, key, defaultValue).Value;
                return _config.Bind($"RCS.{section}", key, initialValue, description);
            }

            EnableCuratedCleanBaselines = Bind(
                "Airframe",
                "EnableCuratedCleanBaselines",
                true,
                "Use curated clean airframe RCS baselines (so 4th-gen fighters drop RCS when flying clean instead of keeping baked-in combat RCS).");

            EnableExternalStoresRcs = Bind(
                "Stores",
                "EnableExternalStoresRcs",
                true,
                "Add electromagnetic scattering from external missiles, bombs, drop tanks, pods, and racks.");

            EnablePylonFloorRcs = Bind(
                "Stores",
                "EnablePylonFloorRcs",
                true,
                "Retain residual corner-reflector RCS on empty visible external pylons/rails after weapons are expended.");

            F35WingtipSidewinderStealthException = Bind(
                "Stores",
                "F35WingtipSidewinderStealthException",
                true,
                "Gameplay compromise: treat F-35B and F-35C loadouts carrying ONLY external wingtip Sidewinders (AIM-9) with no other external weapons, pods, or inner/mid pylons as fully clean stealth.");

            EnableBayDoorBloom = Bind(
                "StealthBays",
                "EnableBayDoorBloom",
                true,
                "Spike RCS when internal stealth weapon bay doors open before and during weapon release.");

            BayDoorMinBloomSeconds = Bind(
                "StealthBays",
                "BayDoorMinBloomSeconds",
                5.0f,
                "Minimum seconds to hold the bay-door RCS spike so brief animations cannot slip between search radar sweeps.");

            BayDoorBloomRcsM2 = Bind(
                "StealthBays",
                "BayDoorBloomRcsM2",
                0.50f,
                "Additional cavity scattering RCS (m^2) added while internal stealth weapon bays are open.");

            StealthBayDoorCloseDelaySeconds = Bind(
                "StealthBays",
                "StealthBayDoorCloseDelaySeconds",
                3.0f,
                "Override vanilla 30s MoveToRestPositionTime on stealth aircraft internal weapon bays so doors close promptly after weapon release (0 or negative disables override).");

            Enable3DAspectAndBankGlint = Bind(
                "Aspect",
                "Enable3DAspectAndBankGlint",
                true,
                "Enable 3D aircraft wing-planform bank/elevation glint and rear-quarter exhaust aspect multiplier.");

            BankGlintStartDegrees = Bind(
                "Aspect",
                "BankGlintStartDegrees",
                25.0f,
                "Elevation/bank angle (degrees) at which wing-planform RCS glint begins ramping toward broadside.");

            TailAspectMultiplier = Bind(
                "Aspect",
                "TailAspectMultiplier",
                1.8f,
                "Default rear-quarter exhaust multiplier applied to clean nose RCS on tail-on radar hits.");

            EnableFcrAspectRealism = Bind(
                "FireControl",
                "EnableFcrAspectRealism",
                true,
                "Replace hardcoded broadside (_maxRCS / ignoreAspect) on FCR and multifunction launch checks with aspect-aware 3D RCS.");

            EnableMissilePlumeRcs = Bind(
                "Missiles",
                "EnableMissilePlumeRcs",
                true,
                "Add aspect-dependent ionized exhaust plume RCS while missile rocket motors are actively burning.");

            MissilePlumeStrengthMultiplier = Bind(
                "Missiles",
                "MissilePlumeStrengthMultiplier",
                1.0f,
                "Multiplier applied to missile motor exhaust plume RCS delta (1.0 = physics-calibrated default).");

            EnableVesselAspectRealism = Bind(
                "Vessels",
                "EnableVesselAspectRealism",
                true,
                "Lock surface ship RCS to the horizontal plane (preventing AWACS look-down distortion), fix missing Workshop bow ratios, and model beam flash & stern asymmetry.");

            EnableVesselDamageAndFireRcs = Bind(
                "Vessels",
                "EnableVesselDamageAndFireRcs",
                true,
                "Degrade warship RCS (especially stealth/reduced-LO hulls) as hull integrity drops and active onboard fires burn.");

            VesselDamageSeverityMultiplier = Bind(
                "Vessels",
                "VesselDamageSeverityMultiplier",
                1.0f,
                "Multiplier applied to warship battle-damage and fire RCS degradation (1.0 = stealth-sensitive default).");

            EnableExtendedGuidanceBridge = Bind(
                "Compatibility",
                "EnableExtendedGuidanceBridge",
                true,
                "Feed dynamic RCS bounds into ExtendedGuidance worker-thread missile seekers via runtime reflection bridge.");

            EnableF10Overlay = Bind(
                "UI",
                "EnableF10Overlay",
                true,
                "Integrate the Dynamic RCS live diagnostics button into the F10 Developer Menu (hotkey: Ctrl+Shift+F9).");

            DebugLogging = Bind(
                "Diagnostics",
                "DebugLogging",
                false,
                "Emit detailed per-unit RCS recomputation logs to BepInEx/LogOutput.log.");
        }

        public static void Save()
        {
            _config?.Save();
        }
    }
}
