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

            // Record optional Workshop countermeasure metadata flags (e.g. IsAirDecoy, MatchLauncherRCS).
            if (__instance._type == Ammunition.Type.Chaff || __instance._type == Ammunition.Type.Noisemaker)
            {
                if (ini != null)
                {
                    bool isAirDecoy = ini.readValue("AirDecoy", "IsAirDecoy", false)
                        || ini.readValue("ECM", "IsAirDecoy", false);
                    bool matchLauncherRcs = ini.readValue("AirDecoy", "MatchLauncherRCS", false)
                        || ini.readValue("ECM", "MatchLauncherRCS", false);
                    if (isAirDecoy || matchLauncherRcs)
                        SeekerStateManager.RecordCountermeasureIniFlags(__instance._ammunitionFileName, isAirDecoy, matchLauncherRcs);
                }
                return;
            }

            if (SeekerStateManager.IsIrSeekerAmmo(__instance))
            {
                if (SeekerPlugin.YieldIrHooks)
                    return;

                SeekerExternalProfileLoader.EnsureLoaded();
                IrSeekerProfile irProf = SeekerStateManager.ResolveIrProfile(__instance);
                if (irProf.IsExcludedNonThermal)
                    return;

                // Normalize missing AntiCountermeasuresBonus (vanilla silently defaults missing keys to 1.0 = 100% flare immune).
                if (ini != null && !ini.doesKeyExist("Guidance", "AntiCountermeasuresBonus") && __instance._antiChaffBonus > 0.999f)
                {
                    __instance._antiChaffBonus = irProf.MissingAntiCmBaseline;
                    SeekerStateManager.MarkIrAntiCmNormalized(__instance._ammunitionFileName);
                    if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                    {
                        SeekerPlugin.Log.LogInfo(
                            $"[Seeker] Normalized missing IR AntiCountermeasuresBonus on '{__instance._ammunitionFileName}' ({irProf.Generation}): 1.00 -> {irProf.MissingAntiCmBaseline:0.00}");
                    }
                }
                return;
            }

            if (!SeekerStateManager.IsRfSeekerAmmo(__instance))
                return;

            SeekerExternalProfileLoader.EnsureLoaded();
            if (ini != null)
                SeekerStateManager.RecordIniFlags(__instance._ammunitionFileName,
                    ini.doesKeyExist("Guidance", "SeekerGimbalFOV"), ini.doesKeyExist("Guidance", "InsDrift"));

            bool hadExisting = SeekerStateManager.Catalog.TryGetRfSeekerProfile(__instance, out _);
            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(__instance);

            // Normalize missing AntiCountermeasuresBonus (vanilla silently defaults missing keys to 1.0 = 100% immune).
            if (ini != null && !ini.doesKeyExist("Guidance", "AntiCountermeasuresBonus") && __instance._antiChaffBonus > 0.999f)
            {
                float baseline = ChaffPhysicsMath.GetGateForProfile(in profile).DefaultAntiChaffBaseline;
                __instance._antiChaffBonus = baseline;
                SeekerStateManager.NormalizedAntiChaffCount++;
                if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                {
                    SeekerPlugin.Log.LogInfo(
                        $"[Seeker] Normalized missing AntiCountermeasuresBonus on '{__instance._ammunitionFileName}' ({profile.Generation}): 1.00 -> {baseline:0.00}");
                }
            }

            if (!hadExisting && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] Classified {__instance._ammunitionFileName}: {profile.Generation} ({RfSeekerProfile.ToShortBadge(in profile)}, {profile.Antenna}[{profile.AntennaProvenance}], {profile.Band}, gimbal=±{profile.EffectiveGimbalHalfDeg:F0}°[{profile.GimbalProvenance}], imu={profile.MidCourseInsDriftDegPerMin:F3}°/min[{profile.ImuProvenance}], gps={profile.HasGpsAidedIns}, swarm={profile.HasCollaborativeSwarm})");
            }
        }
    }
}
