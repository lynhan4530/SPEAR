#nullable disable
using BepInEx.Configuration;
using SPEAR.Game;

namespace SPEAR.Radar
{
    internal static class RadarConfig
    {
        private static ConfigEntry<bool> _enableLookdownAndDoppler;
        private static ConfigEntry<bool> _enableMultipathAndWaveShadow;
        private static ConfigEntry<bool> _enableSurfaceSeaClutter;
        private static ConfigEntry<bool> _enableWeatherAttenuation;
        private static ConfigEntry<bool> _enableChaffClutter;
        private static ConfigEntry<bool> _enableFireControlTracking;
        private static ConfigEntry<bool> _enableArrayScanLoss;
        private static ConfigEntry<bool> _enableAntennaScanCadence;
        private static ConfigEntry<bool> _enableElevationEnvelope;
        private static ConfigEntry<bool> _enableTrackUncertainty;
        private static ConfigEntry<bool> _enable2DAltitudeMasking;
        private static ConfigEntry<bool> _enableSensorInfoPanel;
        private static ConfigEntry<bool> _enableSensorInfoGraph;
        private static ConfigEntry<bool> _enableExternalProfiles;
        private static ConfigEntry<bool> _allowExternalOverrides;
        private static ConfigEntry<bool> _verboseLogging;

        internal static bool EnableLookdownAndDoppler => _enableLookdownAndDoppler?.Value ?? true;
        internal static bool EnableMultipathAndWaveShadow => _enableMultipathAndWaveShadow?.Value ?? true;
        internal static bool EnableSurfaceSeaClutter => _enableSurfaceSeaClutter?.Value ?? true;
        internal static bool EnableWeatherAttenuation => _enableWeatherAttenuation?.Value ?? true;
        internal static bool EnableChaffClutter => _enableChaffClutter?.Value ?? true;
        internal static bool EnableFireControlTracking => _enableFireControlTracking?.Value ?? true;
        internal static bool EnableArrayScanLoss => _enableArrayScanLoss?.Value ?? true;
        internal static bool EnableAntennaScanCadence => _enableAntennaScanCadence?.Value ?? true;
        internal static bool EnableElevationEnvelope => _enableElevationEnvelope?.Value ?? true;
        internal static bool EnableTrackUncertainty => _enableTrackUncertainty?.Value ?? true;
        internal static bool Enable2DAltitudeMasking => _enable2DAltitudeMasking?.Value ?? true;
        internal static bool EnableSensorInfoPanel => _enableSensorInfoPanel?.Value ?? true;
        internal static bool EnableSensorInfoGraph => _enableSensorInfoGraph?.Value ?? true;
        internal static bool EnableExternalProfiles => _enableExternalProfiles?.Value ?? true;
        internal static bool AllowExternalOverrides => _allowExternalOverrides?.Value ?? true;
        internal static bool VerboseLogging => _verboseLogging?.Value ?? false;

        internal static void Bind(ConfigFile config)
        {
            var settings = new PillarSettings(config, "Radar", "com.spear.seapower.radar");
            _enableLookdownAndDoppler = settings.Bind("Propagation", "EnableLookdownAndDoppler", true,
                "Apply sea/land look-down clutter and fixed-width clutter-gated MLC Doppler notch to airborne targets.");
            _enableMultipathAndWaveShadow = settings.Bind("Propagation", "EnableMultipathAndWaveShadow", true,
                "Apply wavelength- and mast-height-driven Rayleigh multipath fading and wave-crest shadowing over water.");
            _enableSurfaceSeaClutter = settings.Bind("Propagation", "EnableSurfaceSeaClutter", true,
                "Replace vanilla's flat sea-state penalty with RCS-, mast-height-, band-, and maritime-radar-aware sea clutter.");
            _enableWeatherAttenuation = settings.Bind("Propagation", "EnableWeatherAttenuation", true,
                "Apply exact range-dependent ITU-R P.838-3 two-way rain/snow/fog attenuation below cloud top and Pulse rain clutter.");
            _enableChaffClutter = settings.Bind("Propagation", "EnableChaffClutter", true,
                "Apply symmetric 3D passive chaff clutter, STC/sidelobe saturation, two-way radar path attenuation, and one-way CW/SARH illuminator shadowing.");
            _enableFireControlTracking = settings.Bind("Propagation", "EnableFireControlTracking", true,
                "Evaluate active FireControlRadar tracking against clutter, notch, multipath, and weather with class-scaled coast memory.");
            _enableArrayScanLoss = settings.Bind("Antenna", "EnableArrayScanLoss", true,
                "Apply planar phased-array off-boresight cos^0.65 scan loss and fixed-face topology blind zones.");
            _enableAntennaScanCadence = settings.Bind("Antenna", "EnableAntennaScanCadence", true,
                "Enforce physical antenna scan periods, electronic single-sweep confirmation, and track-hold synchronization.");
            _enableElevationEnvelope = settings.Bind("Antenna", "EnableElevationEnvelope", true,
                "Apply elevation beam roll-off and overhead/AWACS zenith blind cones (cone of silence).");
            _enableTrackUncertainty = settings.Bind("Tracking", "EnableTrackUncertainty", true,
                "Apply beamwidth-, range-resolution-, and SNR/EW-driven bearing and range uncertainty to radar tracks, including FCR lock tightening and coast expansion.");
            _enable2DAltitudeMasking = settings.Bind("Tracking", "Enable2DAltitudeMasking", true,
                "Hide altitude on airborne contacts tracked exclusively by 2D search radars until a 3D radar, FCR, visual/IRST, or CEC-shared 3D track measures it.");
            _enableSensorInfoPanel = settings.Bind("UI", "EnableSensorInfoPanel", true,
                "Show SPEAR radar class, array topology, scan cadence, elevation ceiling, and capability traits in the live Sensor Info window.");
            _enableSensorInfoGraph = settings.Bind("UI", "EnableSensorInfoGraph", true,
                "Drive the live Sensor Info radar detection-range graph with SPEAR weather, sea clutter, look-down, multipath, and zenith blind-cone physics.");
            _enableExternalProfiles = settings.Bind("External", "EnableExternalProfiles", true,
                "Load [Radar:<SectionName>] overrides from <ModRoot>/radar_profiles.ini and <ModRoot>/radar/*.ini.");
            _allowExternalOverrides = settings.Bind("External", "AllowExternalOverrides", true,
                "Allow external mod profiles to override built-in catalog entries.");
            _verboseLogging = settings.Bind("Diagnostics", "VerboseLogging", false,
                "Emit detailed radar classification and FCR coast transition logs.");
        }
    }
}
