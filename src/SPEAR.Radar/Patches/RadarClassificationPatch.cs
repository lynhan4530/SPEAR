#nullable disable
using HarmonyLib;
using SeaPower;
using SPEAR.Radar.State;

namespace SPEAR.Radar.Patches
{
    /// <summary>
    /// Classifies every SensorSystemRadar on load and neutralizes vanilla's flat _lookDownMultiplier
    /// strictly on radars (leaving SensorSystemVisual._lookDownMultiplier 100% untouched).
    /// </summary>
    [HarmonyPatch(typeof(SensorSystemRadar), nameof(SensorSystemRadar.LoadSensorSystemRadar))]
    internal static class RadarClassificationPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(SensorSystemRadar __instance)
        {
            if (!RadarPlugin.IsActive || __instance?._radar?._rp == null)
                return;

            float originalIniLookDown = __instance._lookDownMultiplier;
            CachedRadarMeta meta = RadarStateManager.RegisterRadar(__instance, originalIniLookDown);

            // Pitfall #5: Neutralize all 4 vanilla SensorSystemRadar._lookDownMultiplier read sites
            // while preserving originalIniLookDown in CachedRadarMeta for diagnostics/heuristics.
            __instance._lookDownMultiplier = 1f;
            __instance._lookDownRange = __instance._radar._rp._maxRange;

            if (RadarConfig.VerboseLogging && meta != null && RadarPlugin.Log != null)
            {
                RadarPlugin.Log.LogInfo(
                    $"[Radar] {meta.SectionName} -> {meta.Profile.ToShortBadge()} " +
                    $"band={meta.Profile.Band} wl={meta.Profile.WavelengthMeters:F3}m " +
                    $"notch={meta.Profile.NotchHalfWidthKt:F0}kt fcrCoast={meta.Profile.FcrCoastSeconds:F1}s " +
                    $"origLD={originalIniLookDown:F2} src={meta.Profile.Provenance}");
            }
        }
    }
}
