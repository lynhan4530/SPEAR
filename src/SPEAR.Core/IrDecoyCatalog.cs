using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SPEAR.Core
{
    public struct IrDecoyExternalOverride
    {
        public IrDecoyKind? Kind;
        public float? PeakIntensity;
        public float? MwirShare;
        public float? RiseSec;
        public float? SustainSec;
        public float? DecaySec;

        public bool HasValues => Kind.HasValue || PeakIntensity.HasValue || MwirShare.HasValue ||
            RiseSec.HasValue || SustainSec.HasValue || DecaySec.HasValue;

        internal void Overlay(in IrDecoyExternalOverride other)
        {
            Kind = other.Kind ?? Kind;
            PeakIntensity = other.PeakIntensity ?? PeakIntensity;
            MwirShare = other.MwirShare ?? MwirShare;
            RiseSec = other.RiseSec ?? RiseSec;
            SustainSec = other.SustainSec ?? SustainSec;
            DecaySec = other.DecaySec ?? DecaySec;
        }
    }

    /// <summary>
    /// Maps 07_Countermeasures.csv entries into calibrated IR flare and shipboard IR decoy profiles.
    /// Strict realism guarantees: Nulka active RF decoys and chaff_dircm always return 0.0 IR.
    /// </summary>
    public sealed class IrDecoyCatalog
    {
        private readonly Dictionary<string, IrCountermeasureProfile> _builtIn =
            new Dictionary<string, IrCountermeasureProfile>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, IrDecoyExternalOverride> _external =
            new Dictionary<string, IrDecoyExternalOverride>(StringComparer.OrdinalIgnoreCase);

        public int BuiltInCount => _builtIn.Count;
        public int ExternalCount => _external.Count;

        public void Clear()
        {
            _builtIn.Clear();
            _external.Clear();
        }

        public void ResetExternalEntries() => _external.Clear();

        public bool SetExternalOverride(string id, in IrDecoyExternalOverride ov, bool allowOverrides)
        {
            if (string.IsNullOrWhiteSpace(id) || !ov.HasValues)
                return false;
            if (_builtIn.ContainsKey(id) && !allowOverrides)
                return false;
            _external.TryGetValue(id, out var current);
            current.Overlay(in ov);
            _external[id] = current;
            return true;
        }

        public int LoadCsv(TextReader reader)
        {
            if (reader == null)
                return 0;

            string? header = reader.ReadLine();
            if (string.IsNullOrWhiteSpace(header))
                return 0;

            string[] cols = SplitCsvRow(header!.TrimStart('\uFEFF'));
            int iFile = Array.IndexOf(cols, "FileName");
            int iIrRaw = Array.IndexOf(cols, "IrSignatureRaw");
            if (iFile < 0)
                return 0;

            _builtIn.Clear();
            string? line;
            int loaded = 0;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] cells = SplitCsvRow(line);
                if (cells.Length <= iFile)
                    continue;

                string id = cells[iFile].Trim();
                if (id.Length == 0 || _builtIn.ContainsKey(id))
                    continue;

                string irRaw = iIrRaw >= 0 && iIrRaw < cells.Length ? cells[iIrRaw].Trim() : string.Empty;
                _builtIn[id] = BuildProfile(id, irRaw, isAirborneLauncherHint: false, SeekerDataProvenance.Cited);
                loaded++;
            }

            return loaded;
        }

        public IrCountermeasureProfile Resolve(string? ammoId, bool isAirborneLauncher)
        {
            IrCountermeasureProfile resolved;
            if (!string.IsNullOrEmpty(ammoId) && _builtIn.TryGetValue(ammoId!, out var builtIn))
            {
                resolved = builtIn;
            }
            else
            {
                resolved = BuildProfile(ammoId ?? string.Empty, string.Empty, isAirborneLauncher, SeekerDataProvenance.Fallback);
            }

            if (!string.IsNullOrEmpty(ammoId) && _external.TryGetValue(ammoId!, out var ext))
            {
                resolved = ApplyExternalOverride(in resolved, in ext);
            }

            return resolved;
        }

        private static IrCountermeasureProfile ApplyExternalOverride(
            in IrCountermeasureProfile baseProf,
            in IrDecoyExternalOverride ext)
        {
            IrDecoyKind kind = ext.Kind ?? baseProf.Kind;
            float peak = ext.PeakIntensity ?? baseProf.PeakIntensity;
            return new IrCountermeasureProfile(
                kind: kind,
                peakIntensity: peak,
                mwirShare: ext.MwirShare ?? baseProf.MwirShare,
                riseSec: ext.RiseSec ?? baseProf.RiseSec,
                sustainSec: ext.SustainSec ?? baseProf.SustainSec,
                decaySec: ext.DecaySec ?? baseProf.DecaySec,
                dragCoeffPerSec: baseProf.DragCoeffPerSec,
                sinkSpeedMps: baseProf.SinkSpeedMps,
                launchOffsetMeters: baseProf.LaunchOffsetMeters,
                provenance: SeekerDataProvenance.External);
        }

        private static IrCountermeasureProfile BuildProfile(
            string id,
            string irRaw,
            bool isAirborneLauncherHint,
            SeekerDataProvenance provenance)
        {
            // Strict realism: neutralize ahistorical instant-spoof DIRCM chaff hack.
            if (Contains(id, "chaff_dircm") || Contains(id, "dircm"))
            {
                return new IrCountermeasureProfile(
                    IrDecoyKind.InvalidDircmHack, 0f, 0f, 0.1f, 0f, 1f, 0f, 0f, 0f, provenance);
            }

            // Strict realism: Nulka & Nulka ADAP are pure active RF hovering decoys (zero IR flare).
            if (Contains(id, "nulka") || Contains(id, "mk234"))
            {
                return new IrCountermeasureProfile(
                    IrDecoyKind.RfOnlyDecoy, 0f, 0f, 0.1f, 0f, 1f, 0f, 0f, 110f, provenance);
            }

            if (string.Equals(irRaw, "0", StringComparison.Ordinal))
            {
                return new IrCountermeasureProfile(
                    IrDecoyKind.RfOnlyDecoy, 0f, 0f, 0.1f, 0f, 1f, 0f, 0f, 0f, provenance);
            }

            // Aircraft spectral flares (modern heavy / French aircraft bundles)
            if (Contains(id, "all_air_chaff_heavy") || Contains(id, "fr_aircraft_chaff") || Contains(id, "spectral"))
            {
                return new IrCountermeasureProfile(
                    IrDecoyKind.AirSpectralFlare,
                    peakIntensity: 2.2f,
                    mwirShare: 0.62f,
                    riseSec: 0.35f,
                    sustainSec: 3.2f,
                    decaySec: 2.5f,
                    dragCoeffPerSec: 1.6f,
                    sinkSpeedMps: 2.5f,
                    launchOffsetMeters: 0f,
                    provenance: provenance);
            }

            // Aircraft MTV flares (hot spiky magnesium-Teflon-Viton)
            if (isAirborneLauncherHint || Contains(id, "air_chaff") || Contains(id, "aircraft_chaff") || Contains(id, "flare"))
            {
                return new IrCountermeasureProfile(
                    IrDecoyKind.AirMtvFlare,
                    peakIntensity: 1.8f,
                    mwirShare: 0.92f,
                    riseSec: 0.15f,
                    sustainSec: 2.2f,
                    decaySec: 2.0f,
                    dragCoeffPerSec: 2.2f,
                    sinkSpeedMps: 3.5f,
                    launchOffsetMeters: 0f,
                    provenance: provenance);
            }

            // Modern shipboard multi-spectral broadband IR decoys (scaled to EvaluateVessel 0.39-0.98 output)
            if (Contains(id, "ship_chaff_late") || Contains(id, "mk214") || Contains(id, "mk216") ||
                Contains(id, "mass") || Contains(id, "omnitrap") || Contains(id, "3dds") ||
                Contains(id, "sealem") || Contains(id, "sylena") || Contains(id, "726") ||
                Contains(id, "pk10"))
            {
                float peak = 1.65f;
                if (Contains(id, "mass") || Contains(id, "omnitrap")) peak = 2.05f;
                else if (Contains(id, "mk216") || Contains(id, "sylena") || Contains(id, "726")) peak = 1.85f;
                else if (Contains(id, "ship_chaff_late")) peak = 1.45f;

                return new IrCountermeasureProfile(
                    IrDecoyKind.ShipMultiSpectralDecoy,
                    peakIntensity: peak,
                    mwirShare: 0.56f,
                    riseSec: 0.45f,
                    sustainSec: 18.0f,
                    decaySec: 12.0f,
                    dragCoeffPerSec: 0f,
                    sinkSpeedMps: 0.45f,
                    launchOffsetMeters: 100f,
                    provenance: provenance);
            }

            // Legacy / bundled SRBOC / SeaGnat shipboard IR decoy proxy (scaled to EvaluateVessel 0.39-0.98 output)
            float shipPeak = Contains(id, "ship_chaff_early") ? 0.85f : 1.15f;
            return new IrCountermeasureProfile(
                IrDecoyKind.ShipIrDecoy,
                peakIntensity: shipPeak,
                mwirShare: 0.82f,
                riseSec: 0.60f,
                sustainSec: 12.0f,
                decaySec: 10.0f,
                dragCoeffPerSec: 0f,
                sinkSpeedMps: 0.45f,
                launchOffsetMeters: 80f,
                provenance: provenance);
        }

        private static bool Contains(string haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack) &&
                   haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string[] SplitCsvRow(string line)
        {
            if (line.IndexOf('"') < 0)
                return line.Split(',');

            var cells = new List<string>();
            var current = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = !quoted;
                    }
                }
                else if (c == ',' && !quoted)
                {
                    cells.Add(current.ToString());
                    current.Clear();
                }
                else
                {
                    current.Append(c);
                }
            }
            cells.Add(current.ToString());
            return cells.ToArray();
        }
    }
}
