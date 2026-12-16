using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SPEAR.Core
{
    // Catalog and Workshop values are display metadata. Keep Phase 1 simulation inputs separate.
    public struct SeekerProfileMetadata
    {
        public RfSeekerGeneration? Generation;
        public AntennaKind? Antenna;
        public RfBand? Band;
        public float? GimbalHalfAngleDeg, InsDriftDegPerMin, ChaffRejectionScale;
        public bool? HasGpsAidedIns, HasCollaborativeSwarm;
        public SeekerDataProvenance AntennaProvenance, GimbalProvenance, ImuProvenance;

        internal bool HasValues => Generation.HasValue || Antenna.HasValue || Band.HasValue ||
            GimbalHalfAngleDeg.HasValue || InsDriftDegPerMin.HasValue || ChaffRejectionScale.HasValue ||
            HasGpsAidedIns.HasValue || HasCollaborativeSwarm.HasValue;

        internal void Overlay(in SeekerProfileMetadata other)
        {
            Generation = other.Generation ?? Generation;
            Band = other.Band ?? Band;
            HasGpsAidedIns = other.HasGpsAidedIns ?? HasGpsAidedIns;
            HasCollaborativeSwarm = other.HasCollaborativeSwarm ?? HasCollaborativeSwarm;
            ChaffRejectionScale = other.ChaffRejectionScale ?? ChaffRejectionScale;
            if (other.Antenna.HasValue)
            {
                Antenna = other.Antenna;
                AntennaProvenance = SeekerDataProvenance.External;
            }
            if (other.GimbalHalfAngleDeg.HasValue)
            {
                GimbalHalfAngleDeg = other.GimbalHalfAngleDeg;
                GimbalProvenance = SeekerDataProvenance.External;
            }
            if (other.InsDriftDegPerMin.HasValue)
            {
                InsDriftDegPerMin = other.InsDriftDegPerMin;
                ImuProvenance = SeekerDataProvenance.External;
            }
        }
    }

    public sealed partial class RfSeekerClassifier
    {
        private Dictionary<string, SeekerProfileMetadata> _catalog = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SeekerProfileMetadata> _external = new(StringComparer.OrdinalIgnoreCase);

        public bool TryGetMetadata(string? id, out SeekerProfileMetadata metadata)
        {
            metadata = default;
            if (string.IsNullOrEmpty(id)) return false;
            bool hasBuiltIn = TryGetBuiltInMetadata(id!, out var builtIn);
            bool hasExternal = _external.TryGetValue(id!, out var ext);
            if (!hasBuiltIn && !hasExternal) return false;
            if (hasBuiltIn)
            {
                metadata = builtIn;
                if (hasExternal)
                    metadata.Overlay(in ext);
            }
            else
            {
                metadata = ext;
            }
            return true;
        }

        private bool TryGetBuiltInMetadata(string id, out SeekerProfileMetadata metadata)
        {
            if (_catalog.TryGetValue(id, out metadata)) return true;
            if (_catalog.Count != 0 || !_entries.TryGetValue(id, out var legacy)) return false;
            metadata.Generation = legacy.Generation;
            metadata.Band = legacy.Band;
            return true;
        }

        public void ResetExternalEntries() => _external.Clear();

        public bool SetExternalEntries(string id, in SeekerProfileMetadata fields, bool allowOverrides)
        {
            if (string.IsNullOrWhiteSpace(id) || !fields.HasValues) return false;
            if (TryGetBuiltInMetadata(id, out _) && !allowOverrides) return false;
            _external.TryGetValue(id, out var row);
            row.Overlay(in fields);
            _external[id] = row;
            return true;
        }

        // Validate every row before replacing the active display index.
        public int LoadSeekerCsv(TextReader reader)
        {
            string? header = reader?.ReadLine();
            if (string.IsNullOrWhiteSpace(header)) return 0;
            string[] columns = SplitRow(header!.TrimStart('\uFEFF'));
            int Column(string name)
            {
                int index = Array.IndexOf(columns, name);
                if (index < 0) throw new InvalidDataException("Missing catalog column " + name);
                return index;
            }

            int id = Column("FileName"), generation = Column("RfEccmGeneration"), band = Column("ResolvedBand");
            int antenna = Column("AntennaKind"), angle = Column("ResolvedGimbalHalfDeg");
            int drift = Column("ResolvedImuDriftDegPerMin"), gps = Column("HasGpsAidedIns");
            int swarm = Column("HasCollaborativeSwarm"), antennaSource = Column("AntennaProvenance");
            int angleSource = Column("GimbalProvenance"), imuSource = Column("ImuProvenance");
            var rows = new Dictionary<string, SeekerProfileMetadata>(StringComparer.OrdinalIgnoreCase);
            string? line;
            int number = 1;
            while ((line = reader!.ReadLine()) != null)
            {
                number++;
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] cells = SplitRow(line);
                if (cells.Length != columns.Length || cells[id].Length == 0 || rows.ContainsKey(cells[id]))
                    throw new InvalidDataException($"Invalid or duplicate catalog row {number}");

                var tier = ParseTierToken(cells[generation]);
                var rfBand = ParseBand(cells[band].Replace(';', ','));
                if (tier == RfSeekerGeneration.Unknown || rfBand == RfBand.Unknown ||
                    !SeekerExternalProfileParser.TryName(cells[antenna], out AntennaKind kind) ||
                    !SeekerExternalProfileParser.TryName(cells[antennaSource], out SeekerDataProvenance a) ||
                    !SeekerExternalProfileParser.TryName(cells[angleSource], out SeekerDataProvenance g) ||
                    !SeekerExternalProfileParser.TryName(cells[imuSource], out SeekerDataProvenance m) ||
                    !SeekerExternalProfileParser.TryNumber(cells[angle], out float degrees) ||
                    !SeekerExternalProfileParser.TryNumber(cells[drift], out float rate) ||
                    !bool.TryParse(cells[gps], out bool gpsFlag) || !bool.TryParse(cells[swarm], out bool swarmFlag))
                    throw new InvalidDataException($"Invalid catalog field on row {number}");

                rows.Add(cells[id], new SeekerProfileMetadata
                {
                    Generation = tier, Band = rfBand, Antenna = kind,
                    GimbalHalfAngleDeg = degrees, InsDriftDegPerMin = rate,
                    HasGpsAidedIns = gpsFlag, HasCollaborativeSwarm = swarmFlag,
                    AntennaProvenance = a, GimbalProvenance = g, ImuProvenance = m
                });
            }
            if (rows.Count == 0) return 0;
            _catalog = rows;
            ResetExternalEntries();
            return rows.Count;
        }

        // The generated file has one record per line. Display names can contain commas and quotes.
        private static string[] SplitRow(string line)
        {
            if (line.IndexOf('"') < 0) return line.Split(',');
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
                    else quoted = !quoted;
                }
                else if (!quoted && c == ',')
                {
                    cells.Add(current.ToString());
                    current.Clear();
                }
                else current.Append(c);
            }
            if (quoted) throw new InvalidDataException("Unterminated quoted CSV field");
            cells.Add(current.ToString());
            return cells.ToArray();
        }
    }
}
