#nullable disable
using BepInEx.Configuration;

namespace DynamicIrMod
{
    /// <summary>
    /// Runtime and BepInEx config toggles for Sea Power Dynamic IR.
    /// </summary>
    internal static class DynamicIrConfig
    {
        private static ConfigEntry<bool> _enableDynamicIR;
        private static ConfigEntry<bool> _enableIrstOverhaul;
        private static ConfigEntry<bool> _enableSeekerSynergy;
        private static ConfigEntry<bool> _enableUncagedIrSeeker;
        private static ConfigEntry<bool> _enableDynamicFlares;
        private static ConfigEntry<bool> _enablePhase2VesselsAndHelos;
        private static ConfigEntry<bool> _enableEnvironmentalEffects;
        private static ConfigEntry<bool> _enableSunSpoofing;
        private static ConfigEntry<bool> _enableNumericIrSignatureFix;
        private static ConfigEntry<bool> _enableOverlay;

        private static bool _fallbackDynamicIR = true;
        private static bool _fallbackIrstOverhaul = true;
        private static bool _fallbackSeekerSynergy = true;
        private static bool _fallbackUncagedIrSeeker = true;
        private static bool _fallbackDynamicFlares = true;
        private static bool _fallbackPhase2VesselsAndHelos = true;
        private static bool _fallbackEnvironmentalEffects = true;
        private static bool _fallbackSunSpoofing = true;
        private static bool _fallbackNumericFix = true;
        private static bool _fallbackOverlay = true;

        public static bool EnableDynamicIR
        {
            get => _enableDynamicIR != null ? _enableDynamicIR.Value : _fallbackDynamicIR;
            set
            {
                _fallbackDynamicIR = value;
                if (_enableDynamicIR != null) _enableDynamicIR.Value = value;
            }
        }

        public static bool EnableIrstOverhaul
        {
            get => _enableIrstOverhaul != null ? _enableIrstOverhaul.Value : _fallbackIrstOverhaul;
            set
            {
                _fallbackIrstOverhaul = value;
                if (_enableIrstOverhaul != null) _enableIrstOverhaul.Value = value;
            }
        }

        public static bool EnableSeekerSynergy
        {
            get => _enableSeekerSynergy != null ? _enableSeekerSynergy.Value : _fallbackSeekerSynergy;
            set
            {
                _fallbackSeekerSynergy = value;
                if (_enableSeekerSynergy != null) _enableSeekerSynergy.Value = value;
            }
        }

        public static bool EnableUncagedIrSeeker
        {
            get => _enableUncagedIrSeeker != null ? _enableUncagedIrSeeker.Value : _fallbackUncagedIrSeeker;
            set
            {
                _fallbackUncagedIrSeeker = value;
                if (_enableUncagedIrSeeker != null) _enableUncagedIrSeeker.Value = value;
            }
        }

        public static bool EnableDynamicFlares
        {
            get => _enableDynamicFlares != null ? _enableDynamicFlares.Value : _fallbackDynamicFlares;
            set
            {
                _fallbackDynamicFlares = value;
                if (_enableDynamicFlares != null) _enableDynamicFlares.Value = value;
            }
        }

        public static bool EnablePhase2VesselsAndHelos
        {
            get => _enablePhase2VesselsAndHelos != null ? _enablePhase2VesselsAndHelos.Value : _fallbackPhase2VesselsAndHelos;
            set
            {
                _fallbackPhase2VesselsAndHelos = value;
                if (_enablePhase2VesselsAndHelos != null) _enablePhase2VesselsAndHelos.Value = value;
            }
        }

        public static bool EnableEnvironmentalEffects
        {
            get => _enableEnvironmentalEffects != null ? _enableEnvironmentalEffects.Value : _fallbackEnvironmentalEffects;
            set
            {
                _fallbackEnvironmentalEffects = value;
                if (_enableEnvironmentalEffects != null) _enableEnvironmentalEffects.Value = value;
            }
        }

        public static bool EnableSunSpoofing
        {
            get => _enableSunSpoofing != null ? _enableSunSpoofing.Value : _fallbackSunSpoofing;
            set
            {
                _fallbackSunSpoofing = value;
                if (_enableSunSpoofing != null) _enableSunSpoofing.Value = value;
            }
        }

        public static bool EnableNumericIrSignatureFix
        {
            get => _enableNumericIrSignatureFix != null ? _enableNumericIrSignatureFix.Value : _fallbackNumericFix;
            set
            {
                _fallbackNumericFix = value;
                if (_enableNumericIrSignatureFix != null) _enableNumericIrSignatureFix.Value = value;
            }
        }

        public static bool EnableOverlay
        {
            get => _enableOverlay != null ? _enableOverlay.Value : _fallbackOverlay;
            set
            {
                _fallbackOverlay = value;
                if (_enableOverlay != null) _enableOverlay.Value = value;
            }
        }

        public static void Initialize(ConfigFile config)
        {
            if (config == null)
                return;

            var settings = new SPEAR.Game.PillarSettings(config, "IR", "com.dynamicir.seapower");

            _enableDynamicIR = settings.Bind(
                "General",
                "EnableDynamicIR",
                true,
                "Master toggle for Sea Power Dynamic IR thermal physics.");

            _enablePhase2VesselsAndHelos = settings.Bind(
                "General",
                "EnablePhase2VesselsAndHelos",
                true,
                "Enable Phase 2 thermal physics for surface vessels, surfaced submarines, shipboard fires, and helicopters.");

            _enableEnvironmentalEffects = settings.Bind(
                "Environment",
                "EnableEnvironmentalEffects",
                true,
                "Model day/night thermal contrast, band-accurate look-down sea clutter, and solar glare for IRST/FLIR sensors and IR seekers.");

            _enableSunSpoofing = settings.Bind(
                "Environment",
                "EnableSunSpoofing",
                true,
                "Enable true Chase-the-Sun IR seeker spoofing for early/mid-gen IR missiles when an unobscured daytime sun enters their seeker FOV/gimbal.");

            _enableIrstOverhaul = settings.Bind(
                "Sensors",
                "EnableIrstOverhaul",
                true,
                "Overhaul IRST and FLIR sensors (SystemType.SensorInfrared) with dual-band MWIR/LWIR thermal detection.");

            _enableSeekerSynergy = settings.Bind(
                "Seekers",
                "EnableSeekerSynergy",
                true,
                "Feed unified thermal physics into SensorUtils.CalculateIRScalingFactor for vanilla IR and ExtendedGuidance IR/IIR seekers.");

            _enableUncagedIrSeeker = settings.Bind(
                "Seekers",
                "EnableUncagedIrSeeker",
                true,
                "Allow all-aspect IR missiles (AIM-9L/M/X, R-73, R-27ET, etc.) on aircraft rails to lock out to their real IR seeker range in EMCON without being capped by pilot eyeball range.");

            _enableDynamicFlares = settings.Bind(
                "Countermeasures",
                "EnableDynamicFlares",
                true,
                "Scale vanilla flare spoof resistance by afterburner/throttle/IR stealth (auto-disables when ExtendedGuidance is present).");

            _enableNumericIrSignatureFix = settings.Bind(
                "Parsing",
                "EnableNumericIrSignatureFix",
                true,
                "Parse numeric IRSignature values in unit/missile .ini files instead of falling back to Medium (100.0).");

            _enableOverlay = settings.Bind(
                "UI",
                "EnableOverlay",
                true,
                "Enable the F10 Developer Menu button (Row 8 Col 0) and Ctrl+Shift+F11 Dynamic IR thermal inspector.");
        }
    }
}
