#nullable disable
using BepInEx.Configuration;

namespace SPEAR.Seeker
{
    internal static class SeekerConfig
    {
        internal static ConfigEntry<bool> EnableLookdownAndDopplerEntry;
        internal static ConfigEntry<bool> EnableSeaSkimmerMultipathEntry;
        internal static ConfigEntry<bool> EnableWaveShadowingEntry;
        internal static ConfigEntry<bool> ReplaceStaticLowAltPenaltyEntry;
        internal static ConfigEntry<bool> EnableGimbalAndAntennaPhysicsEntry;
        internal static ConfigEntry<bool> EnableBlindInsCoastAndDriftEntry;
        internal static ConfigEntry<bool> EnablePreLaunchBolSalvoSpreadEntry;
        internal static ConfigEntry<bool> EnableNativeSeekerUiBadgesEntry;
        internal static ConfigEntry<bool> VerboseLoggingEntry;
        internal static ConfigEntry<bool> EnableExternalProfilesEntry;
        internal static ConfigEntry<bool> AllowExternalOverridesEntry;

        internal static bool EnableLookdownAndDoppler => EnableLookdownAndDopplerEntry == null || EnableLookdownAndDopplerEntry.Value;
        internal static bool EnableSeaSkimmerMultipath => EnableSeaSkimmerMultipathEntry == null || EnableSeaSkimmerMultipathEntry.Value;
        internal static bool EnableWaveShadowing => EnableWaveShadowingEntry == null || EnableWaveShadowingEntry.Value;
        internal static bool ReplaceStaticLowAltPenalty => ReplaceStaticLowAltPenaltyEntry == null || ReplaceStaticLowAltPenaltyEntry.Value;
        internal static bool EnableGimbalAndAntennaPhysics => EnableGimbalAndAntennaPhysicsEntry == null || EnableGimbalAndAntennaPhysicsEntry.Value;
        internal static bool EnableBlindInsCoastAndDrift => EnableBlindInsCoastAndDriftEntry == null || EnableBlindInsCoastAndDriftEntry.Value;
        internal static bool EnablePreLaunchBolSalvoSpread => EnablePreLaunchBolSalvoSpreadEntry == null || EnablePreLaunchBolSalvoSpreadEntry.Value;
        internal static bool EnableNativeSeekerUiBadges => EnableNativeSeekerUiBadgesEntry == null || EnableNativeSeekerUiBadgesEntry.Value;
        internal static bool VerboseLogging => VerboseLoggingEntry != null && VerboseLoggingEntry.Value;
        internal static bool EnableExternalProfiles => EnableExternalProfilesEntry?.Value ?? true;
        internal static bool AllowExternalOverrides => AllowExternalOverridesEntry?.Value ?? false;

        internal static void Bind(ConfigFile config)
        {
            EnableExternalProfilesEntry = config.Bind(
                "Seeker.ExternalProfiles", "EnableExternalProfiles", true,
                "Read optional seeker profile overrides from seeker_profiles.ini and seeker/*.ini in enabled mods.");
            AllowExternalOverridesEntry = config.Bind(
                "Seeker.ExternalProfiles", "AllowExternalOverrides", false,
                "Allow external profiles to replace fields on built-in catalog entries.");

            EnableLookdownAndDopplerEntry = config.Bind(
                "Seeker.Physics",
                "EnableLookdownAndDoppler",
                true,
                "Apply look-down sea/land clutter and monostatic/bistatic Doppler notch physics to RF missile seekers.");

            EnableSeaSkimmerMultipathEntry = config.Bind(
                "Seeker.Physics",
                "EnableSeaSkimmerMultipath",
                true,
                "Apply grazing-angle Rayleigh specular multipath fading and elevation glint against sea-skimming airborne targets.");

            EnableWaveShadowingEntry = config.Bind(
                "Seeker.Physics",
                "EnableWaveShadowing",
                true,
                "Apply deterministic wave-crest shadowing dropouts against low sea-skimmers in Sea State 3 and above.");

            ReplaceStaticLowAltPenaltyEntry = config.Bind(
                "Seeker.Physics",
                "ReplaceStaticLowAltPenalty",
                true,
                "Replace vanilla's static low-altitude intercept dice penalty for RF missiles with live clutter and multipath hit retention.");

            EnableGimbalAndAntennaPhysicsEntry = config.Bind(
                "Seeker.Physics",
                "EnableGimbalAndAntennaPhysics",
                true,
                "Enforce cited RF seeker gimbal limits (External > INI > Cited > Fallback) and textbook cos^0.625 off-boresight scan loss on verified AESA seekers.");

            EnableBlindInsCoastAndDriftEntry = config.Bind(
                "Seeker.Physics",
                "EnableBlindInsCoastAndDrift",
                true,
                "Replace live-position mid-course/terminal peeks with blind 3D INS extrapolation, published tactical IMU drift, and unjammed post-pitbull datalink cueing.");

            EnablePreLaunchBolSalvoSpreadEntry = config.Bind(
                "Seeker.Physics",
                "EnablePreLaunchBolSalvoSpread",
                true,
                "Apply pre-launch fire-control search-box staggering to Bearing-Only (BOL) non-group anti-ship salvos and collaborative observed-RCS deconfliction to LRASM.");

            EnableNativeSeekerUiBadgesEntry = config.Bind(
                "Seeker.UI",
                "EnableNativeSeekerUiBadges",
                true,
                "Show seeker generation and live clutter/notch/multipath/wave-shadow tags in the native missile seeker status panel.");

            VerboseLoggingEntry = config.Bind(
                "Seeker.Diagnostics",
                "VerboseLogging",
                false,
                "Log RF seeker classification and lock-degradation transitions to BepInEx log.");
        }
    }
}
