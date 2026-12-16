#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.Data;
using SPEAR.Seeker.State;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(AmmunitionParameters), "loadWeaponParameters", new[] { typeof(IniHandler) })]
    internal static class SeekerClassificationPatch
    {
        [HarmonyPostfix]
        private static void Postfix(AmmunitionParameters __instance, IniHandler ini)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;

            if (!SeekerStateManager.IsPhase1RfAmmo(__instance))
                return;

            SeekerExternalProfileLoader.EnsureLoaded();
            if (ini != null)
                SeekerStateManager.RecordIniFlags(__instance._ammunitionFileName,
                    ini.doesKeyExist("Guidance", "SeekerGimbalFOV"), ini.doesKeyExist("Guidance", "InsDrift"));

            bool hadExisting = SeekerStateManager.Catalog.TryGetRfSeekerProfile(__instance, out _);
            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance);
            if (!hadExisting && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] Classified {__instance._ammunitionFileName}: {profile.Generation} ({RfSeekerProfile.ToShortBadge(in profile)}, {profile.Antenna}[{profile.AntennaProvenance}], {profile.Band}, gimbal=±{profile.EffectiveGimbalHalfDeg:F0}°[{profile.GimbalProvenance}], imu={profile.MidCourseInsDriftDegPerMin:F3}°/min[{profile.ImuProvenance}], gps={profile.HasGpsAidedIns}, swarm={profile.HasCollaborativeSwarm})");
            }
        }
    }
}
