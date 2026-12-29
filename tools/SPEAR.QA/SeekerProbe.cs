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
                    string sourceName = ProbeHelpers.GetString(r, "SourceName");
                    opticalRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "WeaponUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        sourceName,
                        guidanceKind = sourceName,
                        slantRangeNm = ProbeHelpers.GetFloat(r, "SlantRangeNm"),
                        transmittance = ProbeHelpers.GetFloat(r, "Transmittance"),
                        rawFlags = ProbeHelpers.GetString(r, "Flags"),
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
                    object st = ProbeHelpers.GetMember(r, "State");
                    object ev = ProbeHelpers.GetMember(r, "LastEval");
                    waveHazardRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "MissileUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        radaltTier = ProbeHelpers.GetString(r, "RadaltTier"),
                        altMeters = ProbeHelpers.GetFloat(r, "LastAltMeters"),
                        isOverWater = ProbeHelpers.GetBool(r, "LastIsOverWater"),
                        isAtRisk = ev != null && ProbeHelpers.GetBool(ev, "IsAtRisk"),
                        hazardRatePerSec = ev != null ? ProbeHelpers.GetFloat(ev, "HazardRatePerSec") : 0f,
                        tenSecStrikeProb = ev != null ? ProbeHelpers.GetFloat(ev, "TenSecStrikeProb") : 0f,
                        adaptiveFloorMeters = ev != null ? ProbeHelpers.GetFloat(ev, "AdaptiveFloorMeters") : 0f,
                        hsMeters = ev != null ? ProbeHelpers.GetFloat(ev, "SignificantWaveHeightMeters") : 0f,
                        adaptiveFloorApplied = st != null && ProbeHelpers.GetBool(st, "AdaptiveFloorApplied"),
                        struckWave = st != null && ProbeHelpers.GetBool(st, "StruckWave"),
                        hazardAccum = st != null ? ProbeHelpers.GetFloat(st, "HazardAccum") : 0f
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
                    object prof = ProbeHelpers.GetMember(r, "Profile");
                    object st = ProbeHelpers.GetMember(r, "State");
                    landNavRecords.Add(new
                    {
                        weaponUid = ProbeHelpers.GetInt(r, "MissileUid"),
                        ammoName = ProbeHelpers.GetString(r, "AmmoName"),
                        targetName = ProbeHelpers.GetString(r, "TargetName"),
                        gnssTier = prof != null ? ProbeHelpers.GetString(prof, "GnssTier") : string.Empty,
                        hasTercom = prof != null && ProbeHelpers.GetBool(prof, "HasTercom"),
                        hasDsmac = prof != null && ProbeHelpers.GetBool(prof, "HasDsmac"),
                        hasTerminalIir = prof != null && ProbeHelpers.GetBool(prof, "HasTerminalIir"),
                        flags = st != null ? ProbeHelpers.GetString(st, "Flags") : string.Empty,
                        gnssJammed = ProbeHelpers.GetBool(r, "CachedGnssJammed"),
                        gnssJamMarginDb = ProbeHelpers.GetFloat(r, "CachedGnssJamMarginDb"),
                        tercomReliefMeters = st != null ? ProbeHelpers.GetFloat(st, "TercomReliefMeters") : 0f,
                        dsmacQuality = st != null ? ProbeHelpers.GetFloat(st, "DsmacQuality") : 0f,
                        cepMeters = st != null ? ProbeHelpers.GetFloat(st, "PositionErrorMeters") : 0f,
                        appliedOffsetMeters = st != null ? ProbeHelpers.GetFloat(st, "AppliedOffsetMeters") : 0f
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
            string rawFlags = ProbeHelpers.GetString(r, "Flags");
            if (!string.IsNullOrEmpty(rawFlags) && !string.Equals(rawFlags, "None", StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = rawFlags.Split(',');
                for (int i = 0; i < parts.Length; i++)
                {
                    string p = parts[i].Trim();
                    if (p.Length > 0 && !flags.Contains(p))
                        flags.Add(p);
                }
            }
            return string.Join(",", flags);
        }
    }
}
