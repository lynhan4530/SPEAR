#nullable disable
using System;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class BandNormalizationPatch
    {
        internal static bool TryMapCanonicalBand(string canonicalBand, out Globals.Frequency freq)
        {
            switch (canonicalBand)
            {
                case "VHF-Band": freq = Globals.Frequency.VHF_Band; return true;
                case "UHF-Band": freq = Globals.Frequency.UHF_Band; return true;
                case "L-Band":   freq = Globals.Frequency.L_Band;   return true;
                case "S-Band":   freq = Globals.Frequency.S_Band;   return true;
                case "C-Band":   freq = Globals.Frequency.C_Band;   return true;
                case "X-Band":   freq = Globals.Frequency.X_Band;   return true;
                case "Ku-Band":  freq = Globals.Frequency.Ku_Band;  return true;
                case "K-Band":   freq = Globals.Frequency.K_Band;   return true;
                case "Ka-Band":  freq = Globals.Frequency.Ka_Band;  return true;
                default:         freq = Globals.Frequency.Undefined; return false;
            }
        }

        [HarmonyPatch(typeof(RadarParameters), MethodType.Constructor, new[] { typeof(string) })]
        [HarmonyPostfix]
        private static void RadarParametersCtorPostfix(RadarParameters __instance, string systemName)
        {
            if (EwConfig.EnableBandNormalization && __instance._frequency == Globals.Frequency.Undefined)
            {
                RadarRecord rec = SystemLibraries.Sensor<RadarRecord>(systemName);
                if (rec != null &&
                    EwTableDatabase.TryNormalizeBandString(rec.Frequency, out string canonical) &&
                    TryMapCanonicalBand(canonical, out Globals.Frequency freq))
                {
                    __instance._frequency = freq;
                    if (Globals._waveLengthsForFrequencyBands.TryGetValue(freq, out float wl))
                    {
                        __instance._waveLength = wl;
                    }
                }
            }

            bool isTargeting = false;
            RadarRecord rRec = SystemLibraries.Sensor<RadarRecord>(systemName);
            if (rRec != null && string.Equals(rRec.Type, "Targeting", StringComparison.OrdinalIgnoreCase))
            {
                isTargeting = true;
            }
            EwUnitStateManager.GetOrCreateRadarMeta(__instance, isTargeting);
        }

        [HarmonyPatch(typeof(ECMParameters), MethodType.Constructor, new[] { typeof(string) })]
        [HarmonyPostfix]
        private static void EcmParametersCtorPostfix(ECMParameters __instance, string systemName)
        {
            if (EwConfig.EnableBandNormalization)
            {
                EcmRecord rec = SystemLibraries.Sensor<EcmRecord>(systemName);
                if (rec != null && !string.IsNullOrWhiteSpace(rec.Frequencies))
                {
                    string[] tokens = rec.Frequencies.Split(',');
                    for (int i = 0; i < tokens.Length; i++)
                    {
                        if (EwTableDatabase.TryNormalizeBandString(tokens[i], out string canonical) &&
                            TryMapCanonicalBand(canonical, out Globals.Frequency freq) &&
                            !__instance._frequencies.Contains(freq))
                        {
                            __instance._frequencies.Add(freq);
                            Globals._waveLengthsForFrequencyBands.TryGetValue(freq, out float wl);
                            __instance._waveLengths.Add(wl);
                        }
                    }
                }
            }

            EwUnitStateManager.GetOrCreateEcmMeta(__instance);
        }

        [HarmonyPatch(typeof(ESMParameters), MethodType.Constructor, new[] { typeof(string) })]
        [HarmonyPostfix]
        private static void EsmParametersCtorPostfix(ESMParameters __instance, string systemName)
        {
            if (!EwConfig.EnableBandNormalization || __instance?._frequencies == null)
                return;

            EsmRecord rec = SystemLibraries.Sensor<EsmRecord>(systemName);
            if (rec == null || string.IsNullOrWhiteSpace(rec.Frequencies))
                return;

            string[] tokens = rec.Frequencies.Split(',');
            for (int i = 0; i < tokens.Length; i++)
            {
                if (EwTableDatabase.TryNormalizeBandString(tokens[i], out string canonical) &&
                    TryMapCanonicalBand(canonical, out Globals.Frequency freq) &&
                    !__instance._frequencies.Contains(freq))
                {
                    __instance._frequencies.Add(freq);
                }
            }
        }
    }
}
