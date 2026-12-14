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
        internal static ConfigEntry<bool> EnableNativeSeekerUiBadgesEntry;
        internal static ConfigEntry<bool> VerboseLoggingEntry;

        internal static bool EnableLookdownAndDoppler => EnableLookdownAndDopplerEntry == null || EnableLookdownAndDopplerEntry.Value;
        internal static bool EnableSeaSkimmerMultipath => EnableSeaSkimmerMultipathEntry == null || EnableSeaSkimmerMultipathEntry.Value;
        internal static bool EnableWaveShadowing => EnableWaveShadowingEntry == null || EnableWaveShadowingEntry.Value;
        internal static bool ReplaceStaticLowAltPenalty => ReplaceStaticLowAltPenaltyEntry == null || ReplaceStaticLowAltPenaltyEntry.Value;
        internal static bool EnableNativeSeekerUiBadges => EnableNativeSeekerUiBadgesEntry == null || EnableNativeSeekerUiBadgesEntry.Value;
        internal static bool VerboseLogging => VerboseLoggingEntry != null && VerboseLoggingEntry.Value;

        internal static void Bind(ConfigFile config)
        {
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
