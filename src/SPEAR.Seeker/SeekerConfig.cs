#nullable disable
using BepInEx.Configuration;

namespace SPEAR.Seeker
{
    internal static class SeekerConfig
    {
        internal static ConfigEntry<bool> EnableNativeSeekerUiBadgesEntry;
        internal static ConfigEntry<bool> VerboseLoggingEntry;
        internal static ConfigEntry<bool> EnableExternalProfilesEntry;
        internal static ConfigEntry<bool> AllowExternalOverridesEntry;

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

            EnableNativeSeekerUiBadgesEntry = config.Bind(
                "Seeker.UI",
                "EnableNativeSeekerUiBadges",
                true,
                "Show seeker generation and live clutter/notch/multipath/wave-shadow/kinematics tags in the native missile seeker status panel.");

            VerboseLoggingEntry = config.Bind(
                "Seeker.Diagnostics",
                "VerboseLogging",
                false,
                "Log RF seeker classification and lock-degradation transitions to BepInEx log.");
        }
    }
}
