#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SPEAR.Core;

namespace DynamicRcsMod.Core
{
    // Built only on profile reload. Resolved rules and band arrays are read-only during play.
    internal sealed class RcsExternalProfiles
    {
        internal readonly List<(int Layer, AircraftBaselineRule Rule)> Aircraft = new();
        internal readonly List<(int Layer, StoreProfileRule Rule)> Stores = new();
        internal readonly List<(int Layer, MissileProfileRule Rule)> Missiles = new();
        internal readonly List<(int Layer, VesselProfileRule Rule)> Vessels = new();
        internal readonly List<string> Warnings = new();
        internal bool AllowOverrides;
        internal int Files;
        internal int Rules => Aircraft.Count + Stores.Count + Missiles.Count + Vessels.Count;

        // Sea Power gives index zero highest priority. Parse low to high so a later
        // exact section can inherit fields from an earlier matching profile.
        internal static void Load(IReadOnlyList<string> enabledRoots, bool allowOverrides)
        {
            var profiles = new RcsExternalProfiles { AllowOverrides = allowOverrides };
            RcsTables.External = profiles;
            for (int i = enabledRoots.Count - 1; i >= 0; i--)
            {
                string root = enabledRoots[i];
                try
                {
                    string main = Path.Combine(root, "rcs_profiles.ini");
                    if (File.Exists(main))
                        profiles.Read(main, i);

                    string folder = Path.Combine(root, "rcs");
                    if (!Directory.Exists(folder))
                        continue;

                    string[] paths = Directory.GetFiles(folder);
                    Array.Sort(paths, (a, b) =>
                    {
                        int order = StringComparer.OrdinalIgnoreCase.Compare(a, b);
                        return order != 0 ? order : StringComparer.Ordinal.Compare(a, b);
                    });
                    foreach (string path in paths)
                        if (path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase) &&
                            !path.EndsWith(".template.ini", StringComparison.OrdinalIgnoreCase))
                            profiles.Read(path, i);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
                {
                    profiles.Warnings.Add($"{root}: {ex.Message}");
                }
            }
        }

        private void Read(string path, int layer)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(path);
                Files++;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Warnings.Add($"{path}: {ex.Message}");
                return;
            }

            Section current = null;
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                int comment = line.IndexOf(';');
                if (comment >= 0)
                    line = line.Substring(0, comment);
                line = line.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                int number = index + 1;
                if (line[0] == '[')
                {
                    current?.Apply(this, layer);
                    current = null;
                    int dot = line.IndexOf('.');
                    if (!line.EndsWith("]", StringComparison.Ordinal) || dot < 2 || dot >= line.Length - 2 ||
                        line.IndexOf(']') != line.Length - 1 || line.IndexOf('[', 1) >= 0)
                    {
                        Warnings.Add($"{path}:{number}: expected [Type.pattern]");
                        continue;
                    }
                    string pattern = line.Substring(dot + 1, line.Length - dot - 2).Trim().ToLowerInvariant();
                    if (pattern.Length == 0 || pattern.Contains('*'))
                    {
                        Warnings.Add($"{path}:{number}: use a literal pattern and MatchMode");
                        continue;
                    }
                    current = new Section(path, number, line.Substring(1, dot - 1).Trim(), pattern);
                    continue;
                }

                int equals = line.IndexOf('=');
                if (current == null || equals < 1 || line.Substring(0, equals).Trim().Length == 0)
                {
                    Warnings.Add($"{path}:{number}: expected a section and key=value");
                    continue;
                }
                string key = line.Substring(0, equals).Trim();
                if (current.Fields.ContainsKey(key))
                    Warnings.Add($"{path}:{number}: duplicate {key}, using last value");
                current.Fields[key] = (line.Substring(equals + 1).Trim(), number);
            }
            current?.Apply(this, layer);
        }

        private sealed class Section
        {
            internal readonly Dictionary<string, (string Value, int Line)> Fields = new(StringComparer.OrdinalIgnoreCase);
            private readonly string _path, _kind, _pattern;
            private readonly int _header;
            private int _line;
            private bool _inherits;

            internal Section(string path, int header, string kind, string pattern)
            {
                _path = path;
                _header = header;
                _kind = kind;
                _pattern = pattern;
            }

            private string Take(string key, bool optional = false)
            {
                if (!Fields.TryGetValue(key, out var pair))
                {
                    if (optional || _inherits)
                        return null;
                    _line = _header;
                    throw new FormatException($"missing {key}");
                }
                _line = pair.Line;
                Fields.Remove(key);
                if (pair.Value.Length == 0)
                    throw new FormatException($"empty {key}");
                return pair.Value;
            }

            private T Choice<T>(string key, T fallback, bool optional = false) where T : struct, Enum
            {
                string raw = Take(key, optional);
                if (raw == null)
                    return fallback;
                if (Enum.TryParse(raw, true, out T value) && Enum.IsDefined(typeof(T), value) &&
                    raw.Equals(value.ToString(), StringComparison.OrdinalIgnoreCase))
                    return value;
                throw new FormatException($"invalid {key} '{raw}'");
            }

            private bool Flag(string key, bool fallback)
            {
                string raw = Take(key);
                if (raw == null)
                    return fallback;
                if (bool.TryParse(raw, out bool value))
                    return value;
                throw new FormatException($"{key} must be true or false");
            }

            private float Number(string key, float fallback, bool positive = false)
            {
                string raw = Take(key);
                if (raw == null)
                    return fallback;
                if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                    !float.IsInfinity(value) && (positive ? value > 0 : value >= 0))
                    return value;
                throw new FormatException($"invalid {key} '{raw}'");
            }

            private float[] Bands(float[] inherited)
            {
                float[] result = inherited;
                foreach (RfBand band in Enum.GetValues(typeof(RfBand)))
                {
                    string key = "BandMultiplier." + band;
                    if (band == RfBand.Unknown || !Fields.ContainsKey(key))
                        continue;
                    if (ReferenceEquals(result, inherited))
                        result = inherited == null ? new float[(int)RfBand.Ka + 1] : (float[])inherited.Clone();
                    result[(int)band] = Number(key, 0, true);
                }
                return result;
            }

            // Never copy a single unit's values onto an unrelated family.
            private bool CanInherit(IRcsRule rule, MatchMode mode) =>
                mode == MatchMode.Exact || (rule.Pattern == _pattern && rule.Mode == mode);

            internal void Apply(RcsExternalProfiles profiles, int layer)
            {
                _line = _header;
                try
                {
                    MatchMode mode = Choice("MatchMode", MatchMode.Exact, optional: true);
                    int count = Fields.Count;
                    switch (_kind.ToLowerInvariant())
                    {
                        case "aircraft":
                            _inherits = RcsTables.TryResolveAircraftBaseline(_pattern, out var air) && CanInherit(air, mode);
                            if (!_inherits) air = default;
                            air.Pattern = _pattern;
                            air.Mode = mode;
                            air.ExternalNose |= Fields.ContainsKey("CleanNoseRcs");
                            air.ExternalBroadside |= Fields.ContainsKey("CleanBroadsideRcs");
                            air.CleanNoseRcs = Number("CleanNoseRcs", air.CleanNoseRcs, true);
                            air.CleanBroadsideRcs = Number("CleanBroadsideRcs", air.CleanBroadsideRcs, true);
                            air.IsStealthAirframe = Flag("IsStealthAirframe", air.IsStealthAirframe);
                            air.StealthShape = Choice("StealthShape", air.StealthShape);
                            air.TailMultiplier = Number("TailMultiplier", air.TailMultiplier, true);
                            air.EmptyPylonPairRcs = Number("EmptyPylonPairRcs", air.EmptyPylonPairRcs);
                            air.BandMultipliers = Bands(air.BandMultipliers);
                            if (count > Fields.Count) profiles.Aircraft.Add((layer, air));
                            break;
                        case "store":
                            _inherits = RcsTables.TryResolveStoreProfile(_pattern, out var store) && CanInherit(store, mode);
                            store.Pattern = _pattern;
                            store.Mode = mode;
                            store.Category = Take("Category") ?? store.Category;
                            store.NoseRcs = Number("NoseRcs", store.NoseRcs);
                            store.BroadsideRcs = Number("BroadsideRcs", store.BroadsideRcs);
                            store.PylonCavityFloor = Number("PylonCavityFloor", store.PylonCavityFloor);
                            store.IsStealthPod = Flag("IsStealthPod", store.IsStealthPod);
                            if (count > Fields.Count) profiles.Stores.Add((layer, store));
                            break;
                        case "missile":
                            _inherits = RcsTables.TryResolveMissileProfile(_pattern, out var missile) && CanInherit(missile, mode);
                            missile.Pattern = _pattern;
                            missile.Mode = mode;
                            missile.PropulsionClass = Choice("PropulsionClass", missile.PropulsionClass);
                            missile.BoostPlumeMult = Number("BoostPlumeMult", missile.BoostPlumeMult);
                            missile.SustainerPlumeMult = Number("SustainerPlumeMult", missile.SustainerPlumeMult);
                            missile.MaxBoostSeconds = Number("MaxBoostSeconds", missile.MaxBoostSeconds);
                            if (count > Fields.Count) profiles.Missiles.Add((layer, missile));
                            break;
                        case "vessel":
                            _inherits = RcsTables.TryResolveVesselProfile(_pattern, out var vessel) && CanInherit(vessel, mode);
                            vessel.Pattern = _pattern;
                            vessel.Mode = mode;
                            vessel.StealthTier = Choice("StealthTier", vessel.StealthTier);
                            vessel.BowToBeamRatio = Number("BowToBeamRatio", vessel.BowToBeamRatio, true);
                            vessel.SternToBowMult = Number("SternToBowMult", vessel.SternToBowMult, true);
                            vessel.BeamFlashBoost = Number("BeamFlashBoost", vessel.BeamFlashBoost);
                            vessel.MaxDamageRcsMult = Number("MaxDamageRcsMult", vessel.MaxDamageRcsMult, true);
                            if (count > Fields.Count) profiles.Vessels.Add((layer, vessel));
                            break;
                        default:
                            throw new FormatException($"unknown section type '{_kind}'");
                    }
                    if (count == 0)
                        throw new FormatException("empty profile");
                    foreach (var extra in Fields)
                        profiles.Warnings.Add($"{_path}:{extra.Value.Line}: unknown {_kind} key '{extra.Key}'");
                }
                catch (FormatException ex)
                {
                    profiles.Warnings.Add($"{_path}:{_line}: [{_kind}.{_pattern}] ignored: {ex.Message}");
                }
            }
        }
    }
}
