using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SPEAR.Core
{
    public readonly struct SeekerExternalIniSource
    {
        public readonly string ModName, FilePath, Content;

        public SeekerExternalIniSource(string modName, string filePath, string content)
        {
            ModName = modName;
            FilePath = filePath;
            Content = content;
        }
    }

    public sealed class SeekerExternalLoadSummary
    {
        public bool Enabled, AllowOverrides;
        public int ScannedModCount, LoadedModCount, LoadedFileCount, RfSeekerCount, CountermeasureCount;
        public int ClampedCount, BlockedOverrideCount;
        internal readonly List<string> Messages = new();
        public IReadOnlyList<string> Warnings => Messages;

        public override string ToString() => !Enabled ? "External profiles disabled" :
            $"External profiles | Mods {LoadedModCount}/{ScannedModCount} | Files {LoadedFileCount} | " +
            $"RF {RfSeekerCount} | CM {CountermeasureCount} | Clamped {ClampedCount} | Blocked {BlockedOverrideCount} | Warnings {Warnings.Count}";
    }

    public static class SeekerExternalProfileParser
    {
        private static readonly char[] Comments = { ';', '#' };

        internal static bool TryName<T>(string text, out T value) where T : struct, Enum =>
            Enum.TryParse(text, true, out value) && Enum.IsDefined(typeof(T), value) &&
            string.Equals(text, value.ToString(), StringComparison.OrdinalIgnoreCase);

        internal static bool TryNumber(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsInfinity(value) && !float.IsNaN(value);

        public static SeekerExternalLoadSummary ParseAndApply(RfSeekerClassifier classifier,
            IReadOnlyList<SeekerExternalIniSource> sources, bool allowOverrides, int scannedModCount = 0,
            RfCountermeasureCatalog? countermeasures = null)
        {
            var result = new SeekerExternalLoadSummary { Enabled = true, AllowOverrides = allowOverrides };
            var mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            classifier.ResetExternalEntries();
            countermeasures?.ResetExternalEntries();
            for (int i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                mods.Add(source.ModName);
                result.LoadedFileCount++;
                ParseFile(classifier, countermeasures, source, result);
            }
            result.LoadedModCount = mods.Count;
            result.ScannedModCount = Math.Max(scannedModCount, mods.Count);
            return result;
        }

        private static void ParseFile(RfSeekerClassifier classifier, RfCountermeasureCatalog? countermeasures,
            SeekerExternalIniSource source, SeekerExternalLoadSummary result)
        {
            using var reader = new StringReader(source.Content ?? "");
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string? id = null, sectionKind = null, line;
            int number = 0;
            while ((line = reader.ReadLine()) != null)
            {
                number++;
                int comment = line.IndexOfAny(Comments);
                line = (comment < 0 ? line : line.Substring(0, comment)).Trim();
                if (line.Length == 0) continue;
                if (line[0] == '[')
                {
                    if (id != null && sectionKind != null)
                        ApplySection(classifier, countermeasures, source.FilePath, sectionKind, id, fields, result);
                    id = null;
                    sectionKind = null;
                    fields.Clear();
                    int split = line.IndexOf(':');
                    if (split < 1)
                        continue;
                    string kind = line.Substring(1, split - 1).Trim();
                    bool isRf = kind.Equals("RfSeeker", StringComparison.OrdinalIgnoreCase);
                    bool isCm = kind.Equals("Countermeasure", StringComparison.OrdinalIgnoreCase);
                    if (!isRf && !isCm)
                        continue;
                    if (line.EndsWith("]", StringComparison.Ordinal))
                        id = line.Substring(split + 1, line.Length - split - 2).Trim();
                    if (string.IsNullOrEmpty(id))
                    {
                        result.Messages.Add($"{source.FilePath} line {number} invalid {kind} section");
                        id = null;
                    }
                    else
                    {
                        sectionKind = isRf ? "RfSeeker" : "Countermeasure";
                    }
                    continue;
                }
                if (id == null) continue;
                int equals = line.IndexOf('=');
                if (equals <= 0) result.Messages.Add($"{source.FilePath} line {number} ignored");
                else fields[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
            }
            if (id != null && sectionKind != null)
                ApplySection(classifier, countermeasures, source.FilePath, sectionKind, id, fields, result);
        }

        private static void ApplySection(RfSeekerClassifier classifier, RfCountermeasureCatalog? countermeasures,
            string path, string sectionKind, string id, Dictionary<string, string> fields, SeekerExternalLoadSummary result)
        {
            if (sectionKind == "Countermeasure")
            {
                if (countermeasures != null)
                    ApplyCountermeasure(countermeasures, path, id, fields, result);
                return;
            }

            Apply(classifier, path, id, fields, result);
        }

        private static void ApplyCountermeasure(RfCountermeasureCatalog countermeasures, string path, string id,
            Dictionary<string, string> fields, SeekerExternalLoadSummary result)
        {
            void Warn(string message) => result.Messages.Add($"{path} [Countermeasure:{id}] {message}");

            RfCountermeasureKind? Kind()
            {
                if (!fields.TryGetValue("Kind", out var token)) return null;
                if (TryName(token, out RfCountermeasureKind value) && value != RfCountermeasureKind.Unknown) return value;
                Warn("Invalid Kind");
                return null;
            }

            float? Bounded(string key, float min, float max)
            {
                if (!fields.TryGetValue(key, out var token)) return null;
                if (!TryNumber(token, out float value))
                {
                    Warn("Invalid " + key);
                    return null;
                }
                if (value >= min && value <= max) return value;
                result.ClampedCount++;
                Warn(key + " clamped");
                return Math.Clamp(value, min, max);
            }

            var ov = new CountermeasureExternalOverride
            {
                Kind = Kind(),
                PeakRcsSqm = Bounded("PeakRcsSqm", 0f, 100000f),
                BloomSec = Bounded("BloomSec", 0.05f, 30f),
                SustainSec = Bounded("SustainSec", 0f, 300f),
                DecaySec = Bounded("DecaySec", 0.5f, 300f),
                LaunchOffsetMeters = Bounded("LaunchOffsetMeters", 0f, 500f),
                RepeaterRcsMult = Bounded("RepeaterRcsMult", 0.25f, 5f),
                RepeaterMaxRcsSqm = Bounded("RepeaterMaxRcsSqm", 100f, 150000f)
            };
            if (!ov.HasValues) return;
            if (countermeasures.SetExternalOverride(id, in ov, result.AllowOverrides)) result.CountermeasureCount++;
            else
            {
                result.BlockedOverrideCount++;
                Warn("Built-in override blocked");
            }
        }

        private static void Apply(RfSeekerClassifier classifier, string path, string id,
            Dictionary<string, string> fields, SeekerExternalLoadSummary result)
        {
            void Warn(string message) => result.Messages.Add($"{path} [RfSeeker:{id}] {message}");

            T? Name<T>(string key) where T : struct, Enum
            {
                if (!fields.TryGetValue(key, out var token)) return null;
                if (TryName(token, out T value) && !EqualityComparer<T>.Default.Equals(value, default)) return value;
                Warn("Invalid " + key);
                return null;
            }

            RfBand? Band()
            {
                if (!fields.TryGetValue("Band", out var token)) return null;
                if (!TryName(token, out RfBand value)) value = RfSeekerClassifier.ParseBand(token);
                if (value != RfBand.Unknown) return value;
                Warn("Invalid Band");
                return null;
            }

            bool? Flag(string key)
            {
                if (!fields.TryGetValue(key, out var token)) return null;
                if (bool.TryParse(token, out bool value)) return value;
                Warn("Invalid " + key);
                return null;
            }

            float? Bounded(string key, float min, float max)
            {
                if (!fields.TryGetValue(key, out var token)) return null;
                if (!TryNumber(token, out float value))
                {
                    Warn("Invalid " + key);
                    return null;
                }
                if (value >= min && value <= max) return value;
                result.ClampedCount++;
                Warn(key + " clamped");
                return Math.Clamp(value, min, max);
            }

            var row = new SeekerProfileMetadata
            {
                Generation = Name<RfSeekerGeneration>("Generation"),
                Antenna = Name<AntennaKind>("Antenna"),
                Band = Band(),
                GimbalHalfAngleDeg = Bounded("GimbalHalfAngleDeg", 10f, 85f),
                InsDriftDegPerMin = Bounded("InsDriftDegPerMin", 0f, 1f),
                ChaffRejectionScale = Bounded("ChaffRejectionScale", 0.25f, 2.5f),
                HasGpsAidedIns = Flag("HasGpsAidedIns"),
                HasCollaborativeSwarm = Flag("HasCollaborativeSwarm")
            };
            if (!row.HasValues) return;
            if (classifier.SetExternalEntries(id, in row, result.AllowOverrides)) result.RfSeekerCount++;
            else
            {
                result.BlockedOverrideCount++;
                Warn("Built-in override blocked");
            }
        }
    }
}
