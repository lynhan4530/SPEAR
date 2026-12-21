using System;
using System.Collections.Generic;
using System.Globalization;

namespace SPEAR.Core
{
    public readonly struct RadarExternalIniSource
    {
        public readonly string ModRoot;
        public readonly string FilePath;
        public readonly string Content;

        public RadarExternalIniSource(string modRoot, string filePath, string content)
        {
            ModRoot = modRoot ?? string.Empty;
            FilePath = filePath ?? string.Empty;
            Content = content ?? string.Empty;
        }
    }

    public sealed class RadarExternalLoadSummary
    {
        public bool Enabled;
        public bool AllowOverrides;
        public int ModsScanned;
        public int FilesRead;
        public int ProfilesApplied;
        public readonly List<string> Warnings = new List<string>();

        public override string ToString()
        {
            if (!Enabled)
                return "External radar profiles disabled";
            return $"Files={FilesRead}, Applied={ProfilesApplied}, Warnings={Warnings.Count}";
        }
    }

    /// <summary>Parses [Radar:SectionName] external profile fragments into RadarProfileCatalog.</summary>
    public static class RadarExternalProfileParser
    {
        public static RadarExternalLoadSummary ParseAndApply(
            RadarProfileCatalog catalog,
            IReadOnlyList<RadarExternalIniSource> sources,
            bool allowOverrides,
            int modsScanned = 0,
            IReadOnlyList<string>? initialWarnings = null)
        {
            var summary = new RadarExternalLoadSummary
            {
                Enabled = true,
                AllowOverrides = allowOverrides,
                ModsScanned = modsScanned
            };
            if (initialWarnings != null)
            {
                for (int i = 0; i < initialWarnings.Count; i++)
                    summary.Warnings.Add(initialWarnings[i]);
            }

            if (catalog == null || sources == null)
                return summary;

            for (int s = 0; s < sources.Count; s++)
            {
                RadarExternalIniSource src = sources[s];
                summary.FilesRead++;
                string currentSection = string.Empty;
                bool hasEntry = false;
                RadarCatalogEntry entry = default;

                void Flush()
                {
                    if (hasEntry && currentSection.Length > 0)
                    {
                        if (catalog.SetExternalOverride(currentSection, in entry, allowOverrides))
                            summary.ProfilesApplied++;
                    }
                    hasEntry = false;
                    entry = default;
                }

                string[] lines = src.Content.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
                for (int i = 0; i < lines.Length; i++)
                {
                    string srcLine = (i == 0 && lines[i].Length > 0 && lines[i][0] == '\uFEFF')
                        ? lines[i].Substring(1)
                        : lines[i];
                    string raw = StripComment(srcLine).Trim();
                    if (raw.Length == 0)
                        continue;

                    if (raw[0] == '[' && raw[raw.Length - 1] == ']')
                    {
                        Flush();
                        string header = raw.Substring(1, raw.Length - 2).Trim();
                        if (header.StartsWith("Radar:", StringComparison.OrdinalIgnoreCase))
                        {
                            currentSection = header.Substring(6).Trim();
                            hasEntry = currentSection.Length > 0;
                        }
                        else
                        {
                            currentSection = string.Empty;
                        }
                        continue;
                    }

                    if (!hasEntry)
                        continue;

                    int eq = raw.IndexOf('=');
                    if (eq <= 0)
                        continue;

                    string k = raw.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = raw.Substring(eq + 1).Trim();
                    ApplyKey(ref entry, k, v, src.FilePath, i + 1, summary.Warnings);
                }

                Flush();
            }

            return summary;
        }

        private static void ApplyKey(ref RadarCatalogEntry e, string k, string v, string file, int line, List<string> warnings)
        {
            switch (k)
            {
                case "antennakind":
                    if (RadarProfileCatalog.TryParseAntenna(v, out var ant)) e.Antenna = ant;
                    else warnings.Add($"{file}:{line} invalid AntennaKind '{v}'");
                    break;
                case "signalclass":
                    if (RadarProfileCatalog.TryParseSignalClass(v, out var sig)) e.SignalClass = sig;
                    else warnings.Add($"{file}:{line} invalid SignalClass '{v}'");
                    break;
                case "band":
                    if (RadarProfileCatalog.TryParseBand(v, out var b)) e.Band = b;
                    else warnings.Add($"{file}:{line} invalid Band '{v}'");
                    break;
                case "is3d":
                    if (RadarProfileCatalog.TryParseBool(v, out var b3d)) e.Is3D = b3d;
                    else warnings.Add($"{file}:{line} invalid Is3D '{v}'");
                    break;
                case "isawacs":
                    if (RadarProfileCatalog.TryParseBool(v, out var aw)) e.IsAwacs = aw;
                    else warnings.Add($"{file}:{line} invalid IsAwacs '{v}'");
                    break;
                case "isslavedilluminator":
                    if (RadarProfileCatalog.TryParseBool(v, out var sl)) e.IsSlavedIlluminator = sl;
                    else warnings.Add($"{file}:{line} invalid IsSlavedIlluminator '{v}'");
                    break;
                case "ismaritimeperiscopeoptimized":
                    if (RadarProfileCatalog.TryParseBool(v, out var mpa)) e.IsMaritimePeriscopeOptimized = mpa;
                    else warnings.Add($"{file}:{line} invalid IsMaritimePeriscopeOptimized '{v}'");
                    break;
                case "notchhalfwidthkt":
                    if (TryFloat(v, out var nk)) e.NotchHalfWidthKt = nk;
                    else warnings.Add($"{file}:{line} invalid NotchHalfWidthKt '{v}'");
                    break;
                case "lookdownseascale":
                    if (TryFloat(v, out var ls)) e.LookdownSeaScale = ls;
                    else warnings.Add($"{file}:{line} invalid LookdownSeaScale '{v}'");
                    break;
                case "lookdownlandscale":
                    if (TryFloat(v, out var ll)) e.LookdownLandScale = ll;
                    else warnings.Add($"{file}:{line} invalid LookdownLandScale '{v}'");
                    break;
                case "multipathresistance":
                    if (TryFloat(v, out var mp)) e.MultipathResistance = mp;
                    else warnings.Add($"{file}:{line} invalid MultipathResistance '{v}'");
                    break;
                case "fcrcoastseconds":
                    if (TryFloat(v, out var fc)) e.FcrCoastSeconds = fc;
                    else warnings.Add($"{file}:{line} invalid FcrCoastSeconds '{v}'");
                    break;
                case "arraytopology":
                    if (RadarProfileCatalog.TryParseArrayTopology(v, out var topo)) e.ArrayTopology = topo;
                    else warnings.Add($"{file}:{line} invalid ArrayTopology '{v}'");
                    break;
                case "faceazimuthoffsetdeg":
                    if (TryFloat(v, out var azOff)) e.FaceAzimuthOffsetDeg = azOff;
                    else warnings.Add($"{file}:{line} invalid FaceAzimuthOffsetDeg '{v}'");
                    break;
                case "facecantdeg":
                    if (TryFloat(v, out var cant)) e.FaceCantDeg = cant;
                    else warnings.Add($"{file}:{line} invalid FaceCantDeg '{v}'");
                    break;
                case "elevationrolloffstartdeg":
                    if (TryFloat(v, out var rollStart)) e.ElevationRollOffStartDeg = rollStart;
                    else warnings.Add($"{file}:{line} invalid ElevationRollOffStartDeg '{v}'");
                    break;
                case "maxelevationdeg":
                    if (TryFloat(v, out var maxEl)) e.MaxElevationDeg = maxEl;
                    else warnings.Add($"{file}:{line} invalid MaxElevationDeg '{v}'");
                    break;
                case "nominalsweepperiodsec":
                    if (TryFloat(v, out var sweepSec)) e.NominalSweepPeriodSec = sweepSec;
                    else warnings.Add($"{file}:{line} invalid NominalSweepPeriodSec '{v}'");
                    break;
                case "usessinglesweepconfirm":
                    if (RadarProfileCatalog.TryParseBool(v, out var single))
                        e.ConfirmMode = single ? RadarConfirmMode.SingleSweep : RadarConfirmMode.TwoSweep;
                    else warnings.Add($"{file}:{line} invalid UsesSingleSweepConfirm '{v}'");
                    break;
            }
        }

        private static bool TryFloat(string raw, out float val)
            => float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out val) && float.IsFinite(val);

        private static string StripComment(string line)
        {
            int semi = line.IndexOf(';');
            int hash = line.IndexOf('#');
            int slash = line.IndexOf("//", StringComparison.Ordinal);
            int cut = line.Length;
            if (semi >= 0 && semi < cut) cut = semi;
            if (hash >= 0 && hash < cut) cut = hash;
            if (slash >= 0 && slash < cut) cut = slash;
            return cut < line.Length ? line.Substring(0, cut) : line;
        }
    }
}
