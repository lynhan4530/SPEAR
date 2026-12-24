using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace SPEAR.QA
{
    internal static class RadarProbe
    {
        internal static object Run(UnitQueryPayload req)
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type plugin = game?.GetType("SPEAR.Radar.RadarPlugin", false);
            Type mgr = game?.GetType("SPEAR.Radar.State.RadarStateManager", false);
            if (mgr == null)
            {
                return new
                {
                    radarActive = false,
                    patchErrors = 0,
                    registeredRadarCount = 0
                };
            }

            bool active = plugin != null && ProbeHelpers.GetStaticMember(plugin, "_harmony") != null;
            int patchErrors = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(plugin, "PatchErrors"));

            var contacts = new List<object>();
            if (ProbeHelpers.GetStaticMember(mgr, "_selectedContacts") is IDictionary dict)
            {
                foreach (DictionaryEntry kv in dict)
                {
                    object c = kv.Value;
                    if (c == null) continue;
                    contacts.Add(new
                    {
                        radarName = ProbeHelpers.GetString(c, "RadarName"),
                        targetName = ProbeHelpers.GetString(c, "TargetName"),
                        distNm = ProbeHelpers.GetFloat(c, "DistNm"),
                        r0Nm = ProbeHelpers.GetFloat(c, "R0Nm"),
                        finalNm = ProbeHelpers.GetFloat(c, "FinalNm"),
                        clutterMult = ProbeHelpers.GetFloat(c, "ClutterMult"),
                        chaffAttenDb = ProbeHelpers.GetFloat(c, "ChaffAttenDb"),
                        isNotched = ProbeHelpers.GetBool(c, "IsNotched"),
                        isWaveShadowed = ProbeHelpers.GetBool(c, "IsWaveShadowed"),
                        isFcrCoasting = ProbeHelpers.GetBool(c, "IsFcrCoasting")
                    });
                }
            }

            bool compact = req == null || req.Compact;
            return new
            {
                radarActive = active,
                patchErrors,
                registeredRadarCount = ProbeHelpers.GetStaticInt(mgr, "RegisteredRadarCount"),
                lookdownEvents = ProbeHelpers.GetStaticInt(mgr, "LookdownEvents"),
                dopplerNotchEvents = ProbeHelpers.GetStaticInt(mgr, "DopplerNotchEvents"),
                multipathEvents = ProbeHelpers.GetStaticInt(mgr, "MultipathEvents"),
                waveShadowEvents = ProbeHelpers.GetStaticInt(mgr, "WaveShadowEvents"),
                surfaceSeaClutterEvents = ProbeHelpers.GetStaticInt(mgr, "SurfaceSeaClutterEvents"),
                weatherAttenEvents = ProbeHelpers.GetStaticInt(mgr, "WeatherAttenEvents"),
                chaffClutterEvents = ProbeHelpers.GetStaticInt(mgr, "ChaffClutterEvents"),
                fcrCoastEvents = ProbeHelpers.GetStaticInt(mgr, "FcrCoastEvents"),
                fcrBreakEvents = ProbeHelpers.GetStaticInt(mgr, "FcrBreakEvents"),
                scanLossEvents = ProbeHelpers.GetStaticInt(mgr, "ScanLossEvents"),
                contacts = (!compact || contacts.Count > 0) ? contacts : null
            };
        }
    }
}
