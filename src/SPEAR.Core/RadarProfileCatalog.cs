using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SPEAR.Core
{
    public struct RadarCatalogEntry
    {
        public RadarAntennaKind? Antenna;
        public RadarSignalClass? SignalClass;
        public RfBand? Band;
        public bool? Is3D;
        public bool? IsAwacs;
        public bool? IsSlavedIlluminator;
        public bool? IsMaritimePeriscopeOptimized;
        public float? NotchHalfWidthKt;
        public float? LookdownSeaScale;
        public float? LookdownLandScale;
        public float? MultipathResistance;
        public float? FcrCoastSeconds;
        public RadarArrayTopology? ArrayTopology;
        public float? FaceAzimuthOffsetDeg;
        public float? FaceCantDeg;
        public float? ElevationRollOffStartDeg;
        public float? MaxElevationDeg;
        public float? NominalSweepPeriodSec;
        public RadarConfirmMode? ConfirmMode;
        public RadarDataProvenance Provenance;

        public bool HasAnyOverride =>
            Antenna.HasValue ||
            SignalClass.HasValue ||
            Band.HasValue ||
            Is3D.HasValue ||
            IsAwacs.HasValue ||
            IsSlavedIlluminator.HasValue ||
            IsMaritimePeriscopeOptimized.HasValue ||
            NotchHalfWidthKt.HasValue ||
            LookdownSeaScale.HasValue ||
            LookdownLandScale.HasValue ||
            MultipathResistance.HasValue ||
            FcrCoastSeconds.HasValue ||
            ArrayTopology.HasValue ||
            FaceAzimuthOffsetDeg.HasValue ||
            FaceCantDeg.HasValue ||
            ElevationRollOffStartDeg.HasValue ||
            MaxElevationDeg.HasValue ||
            NominalSweepPeriodSec.HasValue ||
            ConfirmMode.HasValue;
    }

    /// <summary>
    /// Embedded catalog + external override layer + runtime heuristics for Vanilla and Workshop radars.
    /// Zero-GC lookup at runtime via case-insensitive dictionary keyed by sensors.ini section name.
    /// </summary>
    public sealed class RadarProfileCatalog
    {
        private readonly Dictionary<string, RadarCatalogEntry> _baseEntries =
            new Dictionary<string, RadarCatalogEntry>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, RadarCatalogEntry> _externalEntries =
            new Dictionary<string, RadarCatalogEntry>(StringComparer.OrdinalIgnoreCase);

        public int BaseCount => _baseEntries.Count;
        public int ExternalCount => _externalEntries.Count;

        public void Clear()
        {
            _baseEntries.Clear();
            _externalEntries.Clear();
        }

        public void ResetExternalEntries()
        {
            _externalEntries.Clear();
        }

        public bool SetExternalOverride(string sectionName, in RadarCatalogEntry entry, bool allowOverrideBuiltIn)
        {
            if (string.IsNullOrWhiteSpace(sectionName) || !entry.HasAnyOverride)
                return false;

            string key = sectionName.Trim();
            if (!allowOverrideBuiltIn && _baseEntries.ContainsKey(key))
                return false;

            if (_externalEntries.TryGetValue(key, out RadarCatalogEntry merged))
            {
                if (entry.Antenna.HasValue) merged.Antenna = entry.Antenna;
                if (entry.SignalClass.HasValue) merged.SignalClass = entry.SignalClass;
                if (entry.Band.HasValue) merged.Band = entry.Band;
                if (entry.Is3D.HasValue) merged.Is3D = entry.Is3D;
                if (entry.IsAwacs.HasValue) merged.IsAwacs = entry.IsAwacs;
                if (entry.IsSlavedIlluminator.HasValue) merged.IsSlavedIlluminator = entry.IsSlavedIlluminator;
                if (entry.IsMaritimePeriscopeOptimized.HasValue) merged.IsMaritimePeriscopeOptimized = entry.IsMaritimePeriscopeOptimized;
                if (entry.NotchHalfWidthKt.HasValue) merged.NotchHalfWidthKt = entry.NotchHalfWidthKt;
                if (entry.LookdownSeaScale.HasValue) merged.LookdownSeaScale = entry.LookdownSeaScale;
                if (entry.LookdownLandScale.HasValue) merged.LookdownLandScale = entry.LookdownLandScale;
                if (entry.MultipathResistance.HasValue) merged.MultipathResistance = entry.MultipathResistance;
                if (entry.FcrCoastSeconds.HasValue) merged.FcrCoastSeconds = entry.FcrCoastSeconds;
                if (entry.ArrayTopology.HasValue) merged.ArrayTopology = entry.ArrayTopology;
                if (entry.FaceAzimuthOffsetDeg.HasValue) merged.FaceAzimuthOffsetDeg = entry.FaceAzimuthOffsetDeg;
                if (entry.FaceCantDeg.HasValue) merged.FaceCantDeg = entry.FaceCantDeg;
                if (entry.ElevationRollOffStartDeg.HasValue) merged.ElevationRollOffStartDeg = entry.ElevationRollOffStartDeg;
                if (entry.MaxElevationDeg.HasValue) merged.MaxElevationDeg = entry.MaxElevationDeg;
                if (entry.NominalSweepPeriodSec.HasValue) merged.NominalSweepPeriodSec = entry.NominalSweepPeriodSec;
                if (entry.ConfirmMode.HasValue) merged.ConfirmMode = entry.ConfirmMode;
                merged.Provenance = RadarDataProvenance.External;
                _externalEntries[key] = merged;
            }
            else
            {
                RadarCatalogEntry copy = entry;
                copy.Provenance = RadarDataProvenance.External;
                _externalEntries[key] = copy;
            }
            return true;
        }

        public int LoadCsv(TextReader reader)
        {
            if (reader == null)
                return 0;

            string? header = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(header))
                return 0;

            string[] cols = SplitCsvLine(header);
            int idxName = FindColumn(cols, "SectionName");
            int idxAnt = FindColumn(cols, "AntennaKind");
            int idxSig = FindColumn(cols, "SignalClass");
            int idxBand = FindColumn(cols, "NormalizedBand");
            int idx3D = FindColumn(cols, "Is3D");
            int idxAwacs = FindColumn(cols, "IsAwacs");
            int idxSlaved = FindColumn(cols, "IsSlavedIlluminator");
            int idxMpa = FindColumn(cols, "IsMaritimePeriscopeOptimized");
            int idxTopo = FindColumn(cols, "ArrayTopology");
            int idxAzOff = FindColumn(cols, "FaceAzimuthOffsetDeg");
            int idxCant = FindColumn(cols, "FaceCantDeg");
            int idxMaxEl = FindColumn(cols, "MaxElevationDeg");
            if (idxName < 0)
                return 0;

            int loaded = 0;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                string[] parts = SplitCsvLine(line);
                if (idxName >= parts.Length)
                    continue;
                string name = parts[idxName].Trim();
                if (name.Length == 0)
                    continue;

                RadarCatalogEntry entry = new RadarCatalogEntry
                {
                    Provenance = RadarDataProvenance.Catalog
                };
                if (idxAnt >= 0 && idxAnt < parts.Length && TryParseAntenna(parts[idxAnt], out var ant))
                    entry.Antenna = ant;
                if (idxSig >= 0 && idxSig < parts.Length && TryParseSignalClass(parts[idxSig], out var sig))
                    entry.SignalClass = sig;
                if (idxBand >= 0 && idxBand < parts.Length && TryParseBand(parts[idxBand], out var b))
                    entry.Band = b;
                if (idx3D >= 0 && idx3D < parts.Length && TryParseBool(parts[idx3D], out var is3d))
                    entry.Is3D = is3d;
                if (idxAwacs >= 0 && idxAwacs < parts.Length && TryParseBool(parts[idxAwacs], out var isAwacs))
                    entry.IsAwacs = isAwacs;
                if (idxSlaved >= 0 && idxSlaved < parts.Length && TryParseBool(parts[idxSlaved], out var isSlaved))
                    entry.IsSlavedIlluminator = isSlaved;
                if (idxMpa >= 0 && idxMpa < parts.Length && TryParseBool(parts[idxMpa], out var isMpa))
                    entry.IsMaritimePeriscopeOptimized = isMpa;
                if (idxTopo >= 0 && idxTopo < parts.Length && TryParseArrayTopology(parts[idxTopo], out var topo))
                    entry.ArrayTopology = topo;
                if (idxAzOff >= 0 && idxAzOff < parts.Length &&
                    float.TryParse(parts[idxAzOff].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var azOff) &&
                    float.IsFinite(azOff))
                    entry.FaceAzimuthOffsetDeg = azOff;
                if (idxCant >= 0 && idxCant < parts.Length &&
                    float.TryParse(parts[idxCant].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var cant) &&
                    float.IsFinite(cant))
                    entry.FaceCantDeg = cant;
                if (idxMaxEl >= 0 && idxMaxEl < parts.Length &&
                    float.TryParse(parts[idxMaxEl].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var maxEl) &&
                    float.IsFinite(maxEl))
                    entry.MaxElevationDeg = maxEl;

                _baseEntries[name] = entry;
                loaded++;
            }

            return loaded;
        }

        public RadarProfile Classify(
            string sectionName,
            RfBand band,
            float wavelengthMeters,
            bool isTargeting,
            bool isDirectedSearch,
            bool canDetectAir,
            bool canDetectPeriscope,
            float jamResistance,
            float iniLookDownMult,
            float beamWidthDeg,
            float maxRangeKm,
            bool isAirborneHost)
        {
            string key = sectionName?.Trim() ?? string.Empty;
            RadarCatalogEntry baseEntry = default;
            RadarCatalogEntry extEntry = default;
            bool hasBase = key.Length > 0 && _baseEntries.TryGetValue(key, out baseEntry);
            bool hasExt = key.Length > 0 && _externalEntries.TryGetValue(key, out extEntry);

            // Heuristic baseline for unlisted Workshop radars.
            RadarAntennaKind ant = InferAntenna(key, isTargeting, isDirectedSearch, beamWidthDeg);
            RadarSignalClass sig = InferSignalClass(key, ant, isTargeting, isDirectedSearch, canDetectAir, jamResistance, iniLookDownMult, isAirborneHost);
            RfBand resolvedBand = band != RfBand.Unknown ? band : (isTargeting ? RfBand.X : (canDetectAir ? RfBand.S : RfBand.X));
            bool is3D = isTargeting || isDirectedSearch ||
                ant == RadarAntennaKind.Mechanical3D || ant == RadarAntennaKind.Pesa || ant == RadarAntennaKind.Aesa;
            // Never misclassify unlisted MaxRange >= 250 km fighters (DirectedSearch) as AWACS.
            bool isAwacs = isAirborneHost && canDetectAir && !isTargeting &&
                ((!isDirectedSearch && maxRangeKm >= 250f) ||
                 ContainsToken(key, "awacs") || ContainsToken(key, "aew") ||
                 ContainsToken(key, "mesa") || ContainsToken(key, "erieye") ||
                 ContainsToken(key, "klc-5"));
            bool isSlaved = ContainsToken(key, "spg-62") || ContainsToken(key, "spg62");
            bool isMpa = canDetectPeriscope && isAirborneHost && !isTargeting;
            RadarArrayTopology topo = InferTopology(ant, isDirectedSearch, isTargeting, isAirborneHost, isAwacs, isMpa, out float azOffset, out float cantDeg);
            float maxElDeg = -1f;
            RadarDataProvenance prov = RadarDataProvenance.Fallback;

            if (hasBase)
            {
                if (baseEntry.Antenna.HasValue) ant = baseEntry.Antenna.Value;
                if (baseEntry.SignalClass.HasValue) sig = baseEntry.SignalClass.Value;
                if (baseEntry.Band.HasValue && baseEntry.Band.Value != RfBand.Unknown) resolvedBand = baseEntry.Band.Value;
                if (baseEntry.Is3D.HasValue) is3D = baseEntry.Is3D.Value;
                if (baseEntry.IsAwacs.HasValue) isAwacs = baseEntry.IsAwacs.Value;
                if (baseEntry.IsSlavedIlluminator.HasValue) isSlaved = baseEntry.IsSlavedIlluminator.Value;
                if (baseEntry.IsMaritimePeriscopeOptimized.HasValue) isMpa = baseEntry.IsMaritimePeriscopeOptimized.Value;
                if (baseEntry.ArrayTopology.HasValue)
                    topo = baseEntry.ArrayTopology.Value;
                else
                    topo = InferTopology(ant, isDirectedSearch, isTargeting, isAirborneHost, isAwacs, isMpa, out azOffset, out cantDeg);
                if (baseEntry.FaceAzimuthOffsetDeg.HasValue) azOffset = baseEntry.FaceAzimuthOffsetDeg.Value;
                if (baseEntry.FaceCantDeg.HasValue) cantDeg = baseEntry.FaceCantDeg.Value;
                if (baseEntry.MaxElevationDeg.HasValue) maxElDeg = baseEntry.MaxElevationDeg.Value;
                prov = RadarDataProvenance.Catalog;
            }

            float effWl = (resolvedBand == band && float.IsFinite(wavelengthMeters) && wavelengthMeters > 0.001f)
                ? wavelengthMeters
                : RadarProfile.GetNominalWavelengthMeters(resolvedBand);

            RadarProfile profile = RadarProfile.Create(
                ant, sig, resolvedBand, effWl, is3D, isAwacs, isSlaved, isMpa, isTargeting, prov,
                topo, azOffset, cantDeg, -1f, maxElDeg, 0f, RadarConfirmMode.Default);

            if (hasExt)
            {
                profile = profile.WithOverrides(
                    extEntry.Antenna,
                    extEntry.SignalClass,
                    extEntry.Band,
                    extEntry.Is3D,
                    extEntry.IsAwacs,
                    extEntry.IsSlavedIlluminator,
                    extEntry.IsMaritimePeriscopeOptimized,
                    extEntry.NotchHalfWidthKt,
                    extEntry.LookdownSeaScale,
                    extEntry.LookdownLandScale,
                    extEntry.MultipathResistance,
                    extEntry.FcrCoastSeconds,
                    RadarDataProvenance.External,
                    extEntry.ArrayTopology,
                    extEntry.FaceAzimuthOffsetDeg,
                    extEntry.FaceCantDeg,
                    extEntry.ElevationRollOffStartDeg,
                    extEntry.MaxElevationDeg,
                    extEntry.NominalSweepPeriodSec,
                    extEntry.ConfirmMode);
            }

            return profile;
        }

        private static RadarArrayTopology InferTopology(
            RadarAntennaKind ant,
            bool isDirectedSearch,
            bool isTargeting,
            bool isAirborneHost,
            bool isAwacs,
            bool isMpa,
            out float azOffsetDeg,
            out float cantDeg)
        {
            azOffsetDeg = 0f;
            cantDeg = 0f;
            if (ant == RadarAntennaKind.Mechanical2D || ant == RadarAntennaKind.Mechanical3D)
                return RadarArrayTopology.None;

            if (isAirborneHost && !isAwacs && !isMpa)
                return RadarArrayTopology.SingleFixedFace;

            if (isMpa || (!isDirectedSearch && !isTargeting))
            {
                cantDeg = (isAwacs || isMpa) ? 0f : 15f;
                return RadarArrayTopology.RotatingPhasedArray;
            }

            // Non-aircraft DirectedSearch/Targeting falls back to RotatingPhasedArray;
            // upgraded to SingleFixedFace at eval time only if !rp._mountRotatable && arcWidth < 200 deg.
            cantDeg = isAwacs ? 0f : 15f;
            return RadarArrayTopology.RotatingPhasedArray;
        }

        private static RadarAntennaKind InferAntenna(string name, bool isTargeting, bool isDirectedSearch, float beamWidthDeg)
        {
            if (ContainsToken(name, "aesa") || ContainsToken(name, "spy-6") || ContainsToken(name, "346") ||
                ContainsToken(name, "apg-77") || ContainsToken(name, "apg-79") || ContainsToken(name, "apg-81") ||
                ContainsToken(name, "sampson") || ContainsToken(name, "ceafar") || ContainsToken(name, "klc-5"))
                return RadarAntennaKind.Aesa;

            if (ContainsToken(name, "pesa") || ContainsToken(name, "spy-1") || ContainsToken(name, "top_dome") ||
                ContainsToken(name, "big_bird") || ContainsToken(name, "zaslon") || ContainsToken(name, "30n6") ||
                ContainsToken(name, "92n6") || ContainsToken(name, "arabel") || ContainsToken(name, "empar") ||
                ContainsToken(name, "herakles"))
                return RadarAntennaKind.Pesa;

            if (isTargeting || isDirectedSearch ||
                ContainsToken(name, "3d") || ContainsToken(name, "top_steer") ||
                ContainsToken(name, "top_plate") || ContainsToken(name, "top_sail") ||
                ContainsToken(name, "head_net_c") || ContainsToken(name, "type_382") ||
                ContainsToken(name, "type 382") || ContainsToken(name, "sps-48") ||
                ContainsToken(name, "sps-52") || ContainsToken(name, "smart-s") ||
                ContainsToken(name, "mw-08"))
                return RadarAntennaKind.Mechanical3D;

            return RadarAntennaKind.Mechanical2D;
        }

        private static RadarSignalClass InferSignalClass(
            string name,
            RadarAntennaKind ant,
            bool isTargeting,
            bool isDirectedSearch,
            bool canDetectAir,
            float jamResistance,
            float iniLookDownMult,
            bool isAirborneHost)
        {
            if (ant == RadarAntennaKind.Aesa)
                return RadarSignalClass.ModernDigitalPd;

            if (ant == RadarAntennaKind.Pesa)
                return jamResistance >= 1.5f ? RadarSignalClass.ModernDigitalPd : RadarSignalClass.EarlyPulseDoppler;

            // Sea Power defaults LookDownMultiplier to 1.0f when omitted (common on legacy Pulse ship radars),
            // so only treat explicit authored airborne lookdown values (< 0.999f) as PD/MTI upgrade hints.
            bool hasExplicitLookdown = iniLookDownMult < 0.999f && iniLookDownMult > 0.01f;
            if (jamResistance >= 2.0f || (isDirectedSearch && isAirborneHost && hasExplicitLookdown && iniLookDownMult >= 0.80f))
                return RadarSignalClass.ModernDigitalPd;

            if (isDirectedSearch && isAirborneHost && hasExplicitLookdown && iniLookDownMult >= 0.60f)
                return RadarSignalClass.EarlyPulseDoppler;

            if (isTargeting || jamResistance >= 0.5f || (isDirectedSearch && isAirborneHost && hasExplicitLookdown && iniLookDownMult >= 0.35f))
                return RadarSignalClass.Mti;

            return RadarSignalClass.NonCoherentPulse;
        }

        public static bool TryParseAntenna(string raw, out RadarAntennaKind kind)
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "mechanical2d":
                case "mech2d":
                case "2d":
                    kind = RadarAntennaKind.Mechanical2D;
                    return true;
                case "mechanical3d":
                case "mech3d":
                case "3d":
                    kind = RadarAntennaKind.Mechanical3D;
                    return true;
                case "pesa":
                    kind = RadarAntennaKind.Pesa;
                    return true;
                case "aesa":
                    kind = RadarAntennaKind.Aesa;
                    return true;
                default:
                    kind = RadarAntennaKind.Mechanical2D;
                    return false;
            }
        }

        public static bool TryParseSignalClass(string raw, out RadarSignalClass cls)
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "noncoherentpulse":
                case "pulse":
                    cls = RadarSignalClass.NonCoherentPulse;
                    return true;
                case "mti":
                    cls = RadarSignalClass.Mti;
                    return true;
                case "earlypulsedoppler":
                case "earlypd":
                case "pd":
                    cls = RadarSignalClass.EarlyPulseDoppler;
                    return true;
                case "moderndigitalpd":
                case "digitalpd":
                case "digpd":
                    cls = RadarSignalClass.ModernDigitalPd;
                    return true;
                default:
                    cls = RadarSignalClass.NonCoherentPulse;
                    return false;
            }
        }

        public static bool TryParseBand(string raw, out RfBand band)
        {
            string s = (raw ?? string.Empty).Trim();
            int comma = s.IndexOf(',');
            if (comma >= 0)
                s = s.Substring(0, comma).Trim();
            s = s.ToLowerInvariant().Replace("_", "-").Replace(" ", string.Empty);
            switch (s)
            {
                case "vhf-band": case "vhf": case "a-band": case "b-band": case "a/b-band": band = RfBand.Vhf; return true;
                case "uhf-band": case "uhf": case "c-band-nato": band = RfBand.Uhf; return true;
                case "l-band": case "l": case "d-band": band = RfBand.L; return true;
                case "s-band": case "s": case "e-band": case "f-band": case "e/f-band": band = RfBand.S; return true;
                case "c-band": case "c": case "g-band": case "h-band": case "g/h-band": band = RfBand.C; return true;
                case "x-band": case "x": case "i-band": case "j-band": case "i/j-band": band = RfBand.X; return true;
                case "ku-band": case "ku": band = RfBand.Ku; return true;
                case "k-band": case "k": band = RfBand.K; return true;
                case "ka-band": case "ka": case "mmw": band = RfBand.Ka; return true;
                default: band = RfBand.Unknown; return false;
            }
        }

        public static bool TryParseBool(string raw, out bool val)
        {
            string s = (raw ?? string.Empty).Trim().ToLowerInvariant();
            if (s == "true" || s == "1" || s == "yes") { val = true; return true; }
            if (s == "false" || s == "0" || s == "no") { val = false; return true; }
            val = false;
            return false;
        }

        public static bool TryParseArrayTopology(string raw, out RadarArrayTopology topo)
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant().Replace("_", "").Replace("-", ""))
            {
                case "none":
                case "dish":
                case "mechanical":
                    topo = RadarArrayTopology.None; return true;
                case "singlefixedface":
                case "singleface":
                    topo = RadarArrayTopology.SingleFixedFace; return true;
                case "repositionableface":
                case "swashplate":
                    topo = RadarArrayTopology.RepositionableFace; return true;
                case "fourfacefixed":
                case "fourface":
                case "4face":
                    topo = RadarArrayTopology.FourFaceFixed; return true;
                case "sixfacefixed":
                case "sixface":
                case "6face":
                    topo = RadarArrayTopology.SixFaceFixed; return true;
                case "threefacefixed":
                case "threeface":
                case "3face":
                    topo = RadarArrayTopology.ThreeFaceFixed; return true;
                case "sidelookingendfire":
                case "mesa":
                    topo = RadarArrayTopology.SideLookingEndfire; return true;
                case "sidelookingdual":
                case "erieye":
                    topo = RadarArrayTopology.SideLookingDual; return true;
                case "rotatingphasedarray":
                case "rotatingpa":
                case "rotpa":
                    topo = RadarArrayTopology.RotatingPhasedArray; return true;
                default:
                    topo = RadarArrayTopology.None; return false;
            }
        }

        private static bool ContainsToken(string haystack, string token)
            => !string.IsNullOrEmpty(haystack) && haystack.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

        private static int FindColumn(string[] cols, string name)
        {
            for (int i = 0; i < cols.Length; i++)
            {
                if (string.Equals(cols[i].Trim(), name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private static string[] SplitCsvLine(string line)
        {
            var result = new List<string>(16);
            bool inQuotes = false;
            int start = 0;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                    inQuotes = !inQuotes;
                else if (c == ',' && !inQuotes)
                {
                    result.Add(Unquote(line.Substring(start, i - start)));
                    start = i + 1;
                }
            }
            result.Add(Unquote(line.Substring(start)));
            return result.ToArray();
        }

        private static readonly string[] SyntheticOrNonRadarSubstrings =
        {
            "datalink",
            "strikelink",
            "airlink",
            "weaponlink",
            "groundlink",
            "famm_link",
            "famm_groundlink",
            "brahmos_link",
            "rapiddragon_bms",
            "aegis_bl",
            "link-16",
            "link16",
            "link_16",
            "gps_receiver",
            "gps_link",
            "gpslink",
            "glonass",
            "beidou",
            "cmrc_radio",
            "guidancepod",
            "aww_13",
            "aww-13",
            "arw-77",
            "arw_77",
            "uyk-43",
            "uyk-44",
            "iff_",
            "mssr_2000",
            "type1010",
            "upa-43",
            "transponder",
            "spaam-4",
            "spamraam",
            "irst",
            "paseo-xlr",
            "leonardo_dss",
            "eoms"
        };

        /// <summary>
        /// True when a sensor mounted as SensorSystemRadar is actually a synthetic datalink, GPS/command
        /// receiver, weapon guidance pod, IFF transponder, or fake-radar IRST/electro-optical sight
        /// (e.g. eu_IRST, eu_AEGIS_BL10, GuidancePodNoAlignment, Link-16_Receiver, GPS_Receiver, FAMM_Link).
        /// </summary>
        public static bool IsSyntheticOrNonRadarHelper(string systemName)
        {
            if (string.IsNullOrEmpty(systemName))
                return false;
            if (string.Equals(systemName, "GPS", StringComparison.OrdinalIgnoreCase))
                return true;
            for (int i = 0; i < SyntheticOrNonRadarSubstrings.Length; i++)
            {
                if (systemName.IndexOf(SyntheticOrNonRadarSubstrings[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static string Unquote(string s)
        {
            string t = s.Trim();
            if (t.Length >= 2 && t[0] == '"' && t[t.Length - 1] == '"')
                return t.Substring(1, t.Length - 2).Replace("\"\"", "\"");
            return t;
        }
    }
}
