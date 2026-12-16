using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SPEAR.Core
{
    public struct CountermeasureExternalOverride
    {
        public RfCountermeasureKind? Kind;
        public float? PeakRcsSqm, BloomSec, SustainSec, DecaySec;
        public float? LaunchOffsetMeters, RepeaterRcsMult, RepeaterMaxRcsSqm;

        public bool HasValues => Kind.HasValue || PeakRcsSqm.HasValue || BloomSec.HasValue ||
            SustainSec.HasValue || DecaySec.HasValue || LaunchOffsetMeters.HasValue ||
            RepeaterRcsMult.HasValue || RepeaterMaxRcsSqm.HasValue;

        internal void Overlay(in CountermeasureExternalOverride other)
        {
            Kind = other.Kind ?? Kind;
            PeakRcsSqm = other.PeakRcsSqm ?? PeakRcsSqm;
            BloomSec = other.BloomSec ?? BloomSec;
            SustainSec = other.SustainSec ?? SustainSec;
            DecaySec = other.DecaySec ?? DecaySec;
            LaunchOffsetMeters = other.LaunchOffsetMeters ?? LaunchOffsetMeters;
            RepeaterRcsMult = other.RepeaterRcsMult ?? RepeaterRcsMult;
            RepeaterMaxRcsSqm = other.RepeaterMaxRcsSqm ?? RepeaterMaxRcsSqm;
        }
    }

    /// <summary>
    /// Classifies Vanilla and Workshop chaff / RF decoy ammunition into calibrated physical profiles.
    /// Zero allocation on steady-state lookups; supports optional seeker_profiles.ini overrides.
    /// </summary>
    public sealed class RfCountermeasureCatalog
    {
        private readonly Dictionary<string, RfCountermeasureProfile> _builtIn =
            new Dictionary<string, RfCountermeasureProfile>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, CountermeasureExternalOverride> _external =
            new Dictionary<string, CountermeasureExternalOverride>(StringComparer.OrdinalIgnoreCase);

        public int BuiltInCount => _builtIn.Count;
        public int ExternalCount => _external.Count;

        public void Clear()
        {
            _builtIn.Clear();
            _external.Clear();
        }

        public void ResetExternalEntries() => _external.Clear();

        public bool SetExternalOverride(string id, in CountermeasureExternalOverride fields, bool allowOverrides)
        {
            if (string.IsNullOrWhiteSpace(id) || !fields.HasValues)
                return false;
            if (_builtIn.ContainsKey(id) && !allowOverrides)
                return false;
            _external.TryGetValue(id, out var current);
            current.Overlay(in fields);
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
            int Col(string name) => Array.IndexOf(cols, name);

            int iFile = Col("FileName");
            int iIsAirDecoy = Col("IsAirDecoy");
            int iMatchRcs = Col("MatchLauncherRCS");
            int iEffectTime = Col("DefensiveEffectTimeSec");
            int iRcsRaw = Col("RcsRaw");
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

                bool isAirDecoy = iIsAirDecoy >= 0 && iIsAirDecoy < cells.Length &&
                    bool.TryParse(cells[iIsAirDecoy].Trim(), out bool ad) && ad;
                bool matchLauncher = iMatchRcs >= 0 && iMatchRcs < cells.Length &&
                    bool.TryParse(cells[iMatchRcs].Trim(), out bool ml) && ml;
                float effectSec = 50f;
                if (iEffectTime >= 0 && iEffectTime < cells.Length)
                    SeekerExternalProfileParser.TryNumber(cells[iEffectTime].Trim(), out effectSec);
                string rcsRaw = iRcsRaw >= 0 && iRcsRaw < cells.Length ? cells[iRcsRaw].Trim() : string.Empty;

                RfCountermeasureProfile profile = BuildCalibratedProfile(
                    id, isAirDecoy, matchLauncher, effectSec, rcsRaw, isAirborneLauncherHint: false, SeekerDataProvenance.Cited);
                _builtIn[id] = profile;
                loaded++;
            }

            return loaded;
        }

        public RfCountermeasureProfile Resolve(
            string? ammoId,
            bool isAirborneLauncher,
            bool isAirDecoyFlag,
            bool matchLauncherRcsFlag,
            float defensiveEffectTimeSec,
            float rawMaxRcsSqm)
        {
            RfCountermeasureProfile resolved;
            if (!string.IsNullOrEmpty(ammoId) && _builtIn.TryGetValue(ammoId!, out var builtIn))
            {
                resolved = builtIn;
            }
            else
            {
                string rcsToken = rawMaxRcsSqm <= 0.0001f ? "0" : string.Empty;
                resolved = BuildCalibratedProfile(
                    ammoId ?? string.Empty,
                    isAirDecoyFlag,
                    matchLauncherRcsFlag,
                    defensiveEffectTimeSec,
                    rcsToken,
                    isAirborneLauncher,
                    SeekerDataProvenance.Fallback);
            }

            if (!string.IsNullOrEmpty(ammoId) && _external.TryGetValue(ammoId!, out var ext))
            {
                resolved = ApplyExternalOverride(in resolved, in ext);
            }

            return resolved;
        }

        private static RfCountermeasureProfile ApplyExternalOverride(
            in RfCountermeasureProfile baseProf,
            in CountermeasureExternalOverride ext)
        {
            RfCountermeasureKind kind = ext.Kind ?? baseProf.Kind;
            float peak = ext.PeakRcsSqm ?? (kind == RfCountermeasureKind.NonRf ? 0f : baseProf.PeakRcsSqm);
            return new RfCountermeasureProfile(
                kind: kind,
                peakRcsSqm: peak,
                bloomSec: ext.BloomSec ?? baseProf.BloomSec,
                sustainSec: ext.SustainSec ?? baseProf.SustainSec,
                decaySec: ext.DecaySec ?? baseProf.DecaySec,
                dragCoeffPerSec: baseProf.DragCoeffPerSec,
                sinkSpeedMps: baseProf.SinkSpeedMps,
                launchOffsetMeters: ext.LaunchOffsetMeters ?? baseProf.LaunchOffsetMeters,
                repeaterRcsMult: ext.RepeaterRcsMult ?? baseProf.RepeaterRcsMult,
                repeaterMaxRcsSqm: ext.RepeaterMaxRcsSqm ?? baseProf.RepeaterMaxRcsSqm,
                dopplerMatchFactor: kind == RfCountermeasureKind.ActiveRfRepeater ? 0.88f : 0f,
                provenance: SeekerDataProvenance.External);
        }

        private static RfCountermeasureProfile BuildCalibratedProfile(
            string id,
            bool isAirDecoyFlag,
            bool matchLauncherRcsFlag,
            float effectTimeSec,
            string rcsRaw,
            bool isAirborneLauncherHint,
            SeekerDataProvenance provenance)
        {
            float life = effectTimeSec > 2f ? effectTimeSec : 50f;

            // Mislabeled IR/DIRCM rounds (e.g., chaff_dircm with RcsRaw=0) return zero RF.
            if (string.Equals(rcsRaw, "0", StringComparison.Ordinal) ||
                ContainsToken(id, "dircm") ||
                (ContainsToken(id, "flare") && !ContainsToken(id, "chaff")))
            {
                return new RfCountermeasureProfile(
                    RfCountermeasureKind.NonRf, 0f, 0.5f, 0f, 1f, 1.5f, 1.5f, 0f, 0f, 0f, 0f, provenance);
            }

            // Active off-board RF repeaters (Nulka, Sealem, Siren, C-GEM, BriteCloud, or IsAirDecoy/MatchLauncherRCS).
            if (isAirDecoyFlag || matchLauncherRcsFlag ||
                ContainsToken(id, "nulka") || ContainsToken(id, "mk234") ||
                ContainsToken(id, "sealem") || ContainsToken(id, "siren") ||
                ContainsToken(id, "c-gem") || ContainsToken(id, "cgem") ||
                ContainsToken(id, "britecloud"))
            {
                bool isAdap = ContainsToken(id, "adap");
                float sustain = Math.Max(15f, life * 0.82f);
                float decay = Math.Max(4f, life - 1.5f - sustain);
                return new RfCountermeasureProfile(
                    RfCountermeasureKind.ActiveRfRepeater,
                    peakRcsSqm: isAdap ? 16000f : 12000f,
                    bloomSec: 1.5f,
                    sustainSec: sustain,
                    decaySec: decay,
                    dragCoeffPerSec: 0f,
                    sinkSpeedMps: 0f,
                    launchOffsetMeters: 110f,
                    repeaterRcsMult: isAdap ? 2.10f : 1.85f,
                    repeaterMaxRcsSqm: isAdap ? 55000f : 45000f,
                    dopplerMatchFactor: 0.88f,
                    provenance: provenance);
            }

            // Aircraft passive chaff bundles.
            bool isAirChaff = isAirborneLauncherHint ||
                ContainsToken(id, "air_chaff") || ContainsToken(id, "aircraft_chaff");
            if (isAirChaff)
            {
                float peak = 28f;
                if (ContainsToken(id, "heavy")) peak = 45f;
                else if (ContainsToken(id, "fr_aircraft")) peak = 35f;
                else if (ContainsToken(id, "wp_aircraft")) peak = 26f;
                else if (ContainsToken(id, "standard")) peak = 22f;

                float bloom = 0.8f;
                float sustain = Math.Max(3f, life * 0.45f);
                float decay = Math.Max(4f, life - bloom - sustain);
                return new RfCountermeasureProfile(
                    RfCountermeasureKind.PassiveAirChaff,
                    peakRcsSqm: peak,
                    bloomSec: bloom,
                    sustainSec: sustain,
                    decaySec: decay,
                    dragCoeffPerSec: 1.8f,
                    sinkSpeedMps: 1.5f,
                    launchOffsetMeters: 0f,
                    repeaterRcsMult: 0f,
                    repeaterMaxRcsSqm: 0f,
                    dopplerMatchFactor: 0f,
                    provenance: provenance);
            }

            // Shipboard passive chaff rockets / mortars (SRBOC, 726-4, PK-10, SYLENA, MASS, DAGAIE, SCLAR).
            // Calibrated to published X-band SRBOC/naval chaff bloom RCS (2,200 - 7,500 m^2) on Sea Power's
            // RCSValues scale (Frigate SemiLarge = 1,000 m^2, DD/CG Large = 10,000 m^2, CVN VeryLarge = 100,000 m^2).
            float shipPeak = 4200f;
            float launchOffset = 85f;
            if (ContainsToken(id, "mass") || ContainsToken(id, "omnitrap"))
            {
                shipPeak = 7500f;
                launchOffset = 95f;
            }
            else if (ContainsToken(id, "mk216") || ContainsToken(id, "sylena") || ContainsToken(id, "726"))
            {
                shipPeak = 6500f;
                launchOffset = 100f;
            }
            else if (ContainsToken(id, "mk214") || ContainsToken(id, "mk182") ||
                     ContainsToken(id, "pk10") || ContainsToken(id, "sclar") ||
                     ContainsToken(id, "dagaie") || ContainsToken(id, "3dds"))
            {
                shipPeak = 5500f;
                launchOffset = 90f;
            }
            else if (ContainsToken(id, "rr144") || ContainsToken(id, "ship_chaff_late"))
            {
                shipPeak = 4800f;
                launchOffset = 85f;
            }
            else if (ContainsToken(id, "ship_chaff_early"))
            {
                shipPeak = 2200f;
                launchOffset = 75f;
            }
            else if (ContainsToken(id, "ship_chaff") || ContainsToken(id, "syllex"))
            {
                shipPeak = 3800f;
                launchOffset = 80f;
            }

            float shipBloom = 2.5f;
            float shipSustain = Math.Max(12f, life * 0.45f);
            float shipDecay = Math.Max(10f, life - shipBloom - shipSustain);
            return new RfCountermeasureProfile(
                RfCountermeasureKind.PassiveShipChaff,
                peakRcsSqm: shipPeak,
                bloomSec: shipBloom,
                sustainSec: shipSustain,
                decaySec: shipDecay,
                dragCoeffPerSec: 0f,
                sinkSpeedMps: 0.45f,
                launchOffsetMeters: launchOffset,
                repeaterRcsMult: 0f,
                repeaterMaxRcsSqm: 0f,
                dopplerMatchFactor: 0f,
                provenance: provenance);
        }

        private static bool ContainsToken(string haystack, string needle)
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
