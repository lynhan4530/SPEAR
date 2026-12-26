using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace SPEAR.QA
{
    internal static class SeekerProbe
    {
        internal static object Run(UnitQueryPayload req)
        {
            Assembly game = ProbeHelpers.FindSpearGameAssembly();
            Type plugin = game?.GetType("SPEAR.Seeker.SeekerPlugin", false);
            Type mgr = game?.GetType("SPEAR.Seeker.State.SeekerStateManager", false);
            if (mgr == null)
            {
                return new
                {
                    seekerActive = false,
                    patchErrors = 0,
                    activeOpticalCount = 0
                };
            }

            bool active = plugin != null && ProbeHelpers.GetStaticMember(plugin, "_harmony") != null;
            int patchErrors = ProbeHelpers.CountEnumerable(ProbeHelpers.GetStaticMember(plugin, "PatchErrors"));

            var rfRecords = new List<object>();
            if (ProbeHelpers.GetStaticMember(mgr, "_records") is IDictionary rfDict)
            {
                foreach (DictionaryEntry kv in rfDict)
                {
                    object r = kv.Value;
                    if (r == null) continue;
                    rfRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "MissileUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        state = ProbeHelpers.GetString(r, "GuidanceLabel"),
                        flags = BuildRfFlags(r),
                        offBoresightDeg = ProbeHelpers.GetFloat(r, "LastOffBoresightDeg"),
                        isCoasting = ProbeHelpers.GetBool(r, "HasTerminalCoastFrozenGeoPos"),
                        isGimbalLimited = ProbeHelpers.GetBool(r, "IsGimbalLimited")
                    });
                }
            }

            var opticalRecords = new List<object>();
            if (ProbeHelpers.GetStaticMember(mgr, "_opticalRecords") is IDictionary optDict)
            {
                foreach (DictionaryEntry kv in optDict)
                {
                    object r = kv.Value;
                    if (r == null) continue;
                    opticalRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "WeaponUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        guidanceKind = ProbeHelpers.GetString(r, "GuidanceKind"),
                        flags = BuildOpticalFlags(r),
                        offBoresightDeg = ProbeHelpers.GetFloat(r, "OffBoresightDeg"),
                        isGimbalLimited = ProbeHelpers.GetBool(r, "GimbalLimited"),
                        isCoasting = ProbeHelpers.GetBool(r, "Coasting"),
                        reacquired = ProbeHelpers.GetBool(r, "HadPreviousLock") && !ProbeHelpers.GetBool(r, "Coasting"),
                        guidanceLabel = ProbeHelpers.GetString(r, "TargetName")
                    });
                }
            }

            var waveHazardRecords = new List<object>();
            if (ProbeHelpers.GetStaticMember(mgr, "_waveHazardRecords") is IDictionary waveDict)
            {
                foreach (DictionaryEntry kv in waveDict)
                {
                    object r = kv.Value;
                    if (r == null) continue;
                    waveHazardRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "MissileUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        radaltTier = ProbeHelpers.GetString(r, "RadaltTier"),
                        altMeters = ProbeHelpers.GetFloat(r, "LastAltMeters")
                    });
                }
            }

            var landNavRecords = new List<object>();
            if (ProbeHelpers.GetStaticMember(mgr, "_landNavRecords") is IDictionary navDict)
            {
                foreach (DictionaryEntry kv in navDict)
                {
                    object r = kv.Value;
                    if (r == null) continue;
                    landNavRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "MissileUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        targetName = ProbeHelpers.GetString(r, "TargetName")
                    });
                }
            }

            bool compact = req == null || req.Compact;
            return new
            {
                seekerActive = active,
                patchErrors,
                activeOpticalCount = opticalRecords.Count,
                laserCloudBlockedEvents = ProbeHelpers.GetStaticInt(mgr, "LaserCloudBlockedEvents"),
                laserWeatherBlockedEvents = ProbeHelpers.GetStaticInt(mgr, "LaserWeatherBlockedEvents"),
                laserDayOnlyBlockedEvents = ProbeHelpers.GetStaticInt(mgr, "LaserDayOnlyBlockedEvents"),
                laserPodMaskedEvents = ProbeHelpers.GetStaticInt(mgr, "LaserPodMaskedEvents"),
                laserDayOnlyPodAuditedCount = ProbeHelpers.GetStaticInt(mgr, "LaserDayOnlyPodAuditedCount"),
                tvCloudBlockedEvents = ProbeHelpers.GetStaticInt(mgr, "TvCloudBlockedEvents"),
                tvSunGlareEvents = ProbeHelpers.GetStaticInt(mgr, "TvSunGlareEvents"),
                tvLowContrastEvents = ProbeHelpers.GetStaticInt(mgr, "TvLowContrastEvents"),
                opticalGimbalLimitEvents = ProbeHelpers.GetStaticInt(mgr, "OpticalGimbalLimitEvents"),
                opticalCoastEvents = ProbeHelpers.GetStaticInt(mgr, "OpticalCoastEvents"),
                opticalReacquireEvents = ProbeHelpers.GetStaticInt(mgr, "OpticalReacquireEvents"),
                waveCrestRiskEvents = ProbeHelpers.GetStaticInt(mgr, "WaveCrestRiskEvents"),
                waveCrestStrikeEvents = ProbeHelpers.GetStaticInt(mgr, "WaveCrestStrikeEvents"),
                adaptiveRadaltLiftEvents = ProbeHelpers.GetStaticInt(mgr, "AdaptiveRadaltLiftEvents"),
                gnssJammedEvents = ProbeHelpers.GetStaticInt(mgr, "GnssJammedEvents"),
                tercomFixEvents = ProbeHelpers.GetStaticInt(mgr, "TercomFixEvents"),
                tercomFlatDeniedEvents = ProbeHelpers.GetStaticInt(mgr, "TercomFlatDeniedEvents"),
                dsmacLockEvents = ProbeHelpers.GetStaticInt(mgr, "DsmacLockEvents"),
                dsmacWeatherDegradedEvents = ProbeHelpers.GetStaticInt(mgr, "DsmacWeatherDegradedEvents"),
                rfRecords = (!compact || rfRecords.Count > 0) ? rfRecords : null,
                opticalRecords = (!compact || opticalRecords.Count > 0) ? opticalRecords : null,
                waveHazardRecords = (!compact || waveHazardRecords.Count > 0) ? waveHazardRecords : null,
                landNavRecords = (!compact || landNavRecords.Count > 0) ? landNavRecords : null
            };
        }

        private static string BuildRfFlags(object r)
        {
            var flags = new List<string>();
            if (ProbeHelpers.GetBool(r, "IsSeekerActive")) flags.Add("Active");
            if (ProbeHelpers.GetBool(r, "IsEwJammed")) flags.Add("Jammed");
            if (ProbeHelpers.GetBool(r, "IsGimbalLimited")) flags.Add("GimbalLimited");
            if (ProbeHelpers.GetBool(r, "PrevInLookdown")) flags.Add("Lookdown");
            if (ProbeHelpers.GetBool(r, "PrevIsNotched")) flags.Add("Notched");
            return string.Join(",", flags);
        }

        private static string BuildOpticalFlags(object r)
        {
            var flags = new List<string>();
            if (ProbeHelpers.GetBool(r, "LastBlocked")) flags.Add("Blocked");
            if (ProbeHelpers.GetBool(r, "GimbalLimited")) flags.Add("GimbalLimited");
            if (ProbeHelpers.GetBool(r, "Coasting")) flags.Add("Coasting");
            return string.Join(",", flags);
        }
    }
}
