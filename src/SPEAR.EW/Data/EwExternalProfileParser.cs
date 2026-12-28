#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace DynamicEwMod.Data
{
    public readonly struct EwExternalIniSource
    {
        public readonly string ModName, FilePath, Content;
        public EwExternalIniSource(string modName, string filePath, string content)
        {
            ModName = modName;
            FilePath = filePath;
            Content = content;
        }
    }

    public sealed class EwExternalLoadSummary
    {
        public bool Enabled, AllowOverrides;
        public int ScannedModCount, LoadedModCount, LoadedFileCount, EcmCount, EsmCount, AirframeCount, RadarCount;
        public int ClampedCount, BlockedOverrideCount;
        internal readonly List<string> Messages = new();
        public IReadOnlyList<string> Warnings => Messages;

        public override string ToString() => $"External EW profiles {(Enabled ? "enabled" : "disabled")} · mods {LoadedModCount}/{ScannedModCount}, files {LoadedFileCount}, ECM {EcmCount}, ESM {EsmCount}, radars {RadarCount}, airframes {AirframeCount}, clamped {ClampedCount}, blocked {BlockedOverrideCount}";
    }

    public static class EwExternalProfileParser
    {
        private static readonly char[] Comments = { ';', '#' };

        public static EwExternalLoadSummary ParseAndApply(IReadOnlyList<EwExternalIniSource> sources,
            bool allowOverrides, int scannedModCount = 0)
        {
            var result = new EwExternalLoadSummary { Enabled = true, AllowOverrides = allowOverrides };
            var mods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (sources != null)
            foreach (var source in sources)
            {
                mods.Add(source.ModName);
                result.LoadedFileCount++;
                using var reader = new StringReader(source.Content ?? "");
                var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string section = null, line;
                int number = 0;
                while ((line = reader.ReadLine()) != null)
                {
                    number++;
                    int comment = line.IndexOfAny(Comments);
                    line = (comment < 0 ? line : line.Substring(0, comment)).Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == '[')
                    {
                        if (section != null) Apply(source.FilePath, section, fields, result);
                        fields.Clear();
                        section = null;
                        if (line.EndsWith("]", StringComparison.Ordinal) && line.IndexOf(':') > 1)
                        {
                            section = line.Substring(1, line.Length - 2);
                            continue;
                        }
                    }
                    int eq = line.IndexOf('=');
                    if (section == null || eq <= 0)
                        result.Messages.Add($"{source.FilePath} line {number} ignored");
                    else
                        fields[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                if (section != null) Apply(source.FilePath, section, fields, result);
            }
            result.LoadedModCount = mods.Count;
            result.ScannedModCount = Math.Max(scannedModCount, mods.Count);
            return result;
        }

        internal static bool TryEnum<T>(string text, out T value) where T : struct =>
            Enum.TryParse(text, true, out value) && Enum.IsDefined(typeof(T), value) &&
            string.Equals(text, value.ToString(), StringComparison.OrdinalIgnoreCase);

        private static bool Number(string s, out float value) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            !float.IsInfinity(value) && !float.IsNaN(value);

        private static void Apply(string path, string section, Dictionary<string, string> fields, EwExternalLoadSummary result)
        {
            void Warn(string message) => result.Messages.Add($"{path} [{section}] {message}");
            void ClampWarning(string key)
            {
                result.ClampedCount++;
                Warn(key + " clamped");
            }
            T Read<T>(string key, T fallback) where T : struct
            {
                if (!fields.TryGetValue(key, out string text)) return fallback;
                if (TryEnum(text, out T value)) return value;
                Warn("Invalid " + key);
                return fallback;
            }
            float Bounded(string key, float fallback, float min, float max, bool integer = false)
            {
                if (!fields.TryGetValue(key, out string text)) return fallback;
                if (!Number(text, out float n) || (integer && n != Math.Truncate(n)))
                {
                    Warn("Invalid " + key);
                    return fallback;
                }
                if (n < min || n > max) ClampWarning(key);
                return Math.Clamp(n, min, max);
            }

            int split = section.IndexOf(':');
            string kind = section.Substring(0, split).Trim().ToUpperInvariant();
            string id = section.Substring(split + 1).Trim();
            if (id.Length == 0 || (kind != "ECM" && kind != "ESM" && kind != "AIRFRAME" && kind != "RADAR"))
            {
                Warn("Invalid section");
                return;
            }
            if (kind == "RADAR")
            {
                bool hasCopy = fields.TryGetValue("CopyFrom", out string copy);
                EwTableDatabase.RadarTableEntry parent = default;
                if (hasCopy && !EwTableDatabase.TryGetRawRadarEntry(copy, out parent))
                {
                    Warn("Unknown CopyFrom " + copy);
                    return;
                }

                RadarEccmTier tier;
                if (fields.TryGetValue("Tier", out string tierText))
                {
                    if (!TryEnum(tierText, out tier))
                    {
                        Warn("Invalid Tier");
                        return;
                    }
                }
                else if (hasCopy)
                {
                    tier = parent.Tier;
                }
                else
                {
                    Warn("Missing Tier");
                    return;
                }

                bool is3D = hasCopy ? parent.Is3D : tier >= RadarEccmTier.PESA;
                bool is3DExplicit = false;
                if (fields.TryGetValue("Is3D", out string is3DText))
                {
                    if (bool.TryParse(is3DText, out bool parsed3D))
                    {
                        is3D = parsed3D;
                        is3DExplicit = true;
                    }
                    else
                    {
                        Warn("Invalid Is3D");
                    }
                }

                float defaultVbw = hasCopy && (!is3DExplicit || is3D == parent.Is3D) && parent.VerticalBeamWidthDeg > 0.1f
                    ? parent.VerticalBeamWidthDeg
                    : EwTableDatabase.DefaultRadarVerticalBeamWidth(tier, is3D);
                float vbw = Bounded("VerticalBeamWidthDeg", defaultVbw, 0.5f, 90f);
                float jamRes = Bounded("JamResistance", hasCopy ? parent.IniJamResistance : 0f, 0f, 0.95f);

                var entry = new EwTableDatabase.RadarTableEntry(tier, hasCopy ? parent.NormalizedBand : string.Empty, jamRes, is3D, vbw);
                if (EwTableDatabase.RegisterExternalRadar(id, entry, result.AllowOverrides))
                {
                    result.RadarCount++;
                    return;
                }
            }
            else if (kind == "ESM")
            {
                if (!fields.TryGetValue("Tier", out string text) || !TryEnum(text, out ReceiverTier tier))
                {
                    Warn("Invalid Tier");
                    return;
                }
                string key = EwTableDatabase.ReceiverKey(id);
                if (key.Length == 0 || key == "@")
                {
                    Warn("Invalid receiver ID");
                    return;
                }
                if (EwTableDatabase.RegisterExternalReceiver(id, tier, result.AllowOverrides))
                {
                    result.EsmCount++;
                    return;
                }
            }
            else
            {
                var parent = new EcmEwProfile(EcmArchitecture.Barrage, 1);
                if (kind == "ECM" && fields.TryGetValue("CopyFrom", out string copy) &&
                    !EwTableDatabase.TryGetRawEcmProfile(copy, out parent))
                {
                    Warn("Unknown CopyFrom " + copy);
                    return;
                }
                var caps = parent.Capabilities;
                if (fields.TryGetValue("Capabilities", out string flags))
                {
                    caps = EcmCapabilities.None;
                    foreach (string flag in flags.Split(','))
                        if (TryEnum(flag.Trim(), out EcmCapabilities value)) caps |= value;
                        else Warn("Invalid capability " + flag);
                }
                var mode = Read("DefaultEaMode", parent.DefaultEaMode);
                if (mode != AirborneEaMode.RadarEa && (caps & EcmCapabilities.C2Attack) == 0)
                {
                    ClampWarning("DefaultEaMode");
                    mode = AirborneEaMode.RadarEa;
                }
                if (kind == "AIRFRAME")
                {
                    EwTableDatabase.RegisterExternalAirframe(id, new AirframeEwProfile(
                        Read("BusClass", AirframeEwBusClass.None), caps, mode));
                    result.AirframeCount++;
                    return;
                }

                bool sector = parent.HasBodySector;
                float min = parent.SectorMinDeg, max = parent.SectorMaxDeg;
                if (fields.TryGetValue("SectorDeg", out string angles))
                {
                    var pair = angles.Split(',');
                    sector = pair.Length == 2 && Number(pair[0], out min) && Number(pair[1], out max);
                    float span = max - min;
                    if (span < 0) span += 360;
                    if (!sector || !(span > .1f && span <= 360f))
                    {
                        Warn("Invalid SectorDeg");
                        sector = false;
                        min = -180;
                        max = 180;
                    }
                }
                var profile = new EcmEwProfile(Read("Architecture", parent.Architecture),
                    (int)Bounded("SimultaneousBands", parent.SimultaneousBands, 1, 4, true),
                    Bounded("DefaultCoverRangeNm", parent.DefaultCoverRangeNm, 0, 20),
                    Read("PowerSource", parent.PowerSource), caps, mode,
                    Bounded("C2PowerScale", parent.C2PowerScale, .5f, 1.5f),
                    fields.TryGetValue("ArrayGroup", out string group) ? group : parent.ArrayGroup, sector, min, max);
                if (EwTableDatabase.RegisterExternalEcm(id, profile, result.AllowOverrides))
                {
                    result.EcmCount++;
                    return;
                }
            }
            result.BlockedOverrideCount++;
            Warn("Built-in override blocked");
        }
    }
}
