#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace DynamicEwMod.Data
{
    internal enum ReceiverTier { Analog, EarlyDigital, Wideband }

    public static class EwTableDatabase
    {
        private static readonly Dictionary<string, ReceiverTier> Receivers =
            new Dictionary<string, ReceiverTier>(StringComparer.OrdinalIgnoreCase);

        private static readonly List<(string Pattern, ReceiverTier Tier)> PlatformReceivers =
            new List<(string, ReceiverTier)>(32);

        private static readonly List<(string Key, ReceiverTier Tier)> SystemReceivers =
            new List<(string, ReceiverTier)>(64);

        private sealed class ReceiverCacheKeyComparer : IEqualityComparer<(string Name, string Platform)>
        {
            public static readonly ReceiverCacheKeyComparer Instance = new ReceiverCacheKeyComparer();

            public bool Equals((string Name, string Platform) x, (string Name, string Platform) y) =>
                string.Equals(x.Name, y.Name, StringComparison.Ordinal) &&
                string.Equals(x.Platform, y.Platform, StringComparison.Ordinal);

            public int GetHashCode((string Name, string Platform) obj)
            {
                unchecked
                {
                    return (StringComparer.Ordinal.GetHashCode(obj.Name) * 397) ^
                           StringComparer.Ordinal.GetHashCode(obj.Platform);
                }
            }
        }

        private static readonly Dictionary<(string Name, string Platform), ReceiverTier> _receiverProfileCache =
            new Dictionary<(string, string), ReceiverTier>(128, ReceiverCacheKeyComparer.Instance);

        private static void RebuildReceiverIndices()
        {
            PlatformReceivers.Clear();
            SystemReceivers.Clear();
            _receiverProfileCache.Clear();
            foreach (var pair in Receivers)
            {
                if (pair.Key.Length > 1 && pair.Key[0] == '@')
                    PlatformReceivers.Add((pair.Key.Substring(1), pair.Value));
                else
                    SystemReceivers.Add((pair.Key, pair.Value));
            }
        }

        internal static string ReceiverKey(string name) =>
            (name ?? "").Replace("AN/", "", StringComparison.OrdinalIgnoreCase)
                .Replace("_", "").Replace("-", "").Replace(" ", "").Replace("(", "").Replace(")", "");

        // Prefer exact game IDs over Workshop aliases; memoized per (name, platform) for zero-GC lookups.
        internal static int ReceiverCount => Receivers.Count;

        internal static ReceiverTier ReceiverProfile(string name, string platform = null)
        {
            string normName = name ?? string.Empty;
            string normPlatform = platform ?? string.Empty;
            var cacheKey = (normName, normPlatform);
            if (_receiverProfileCache.TryGetValue(cacheKey, out ReceiverTier cached))
                return cached;

            ReceiverTier result = ComputeReceiverProfile(normName, normPlatform);
            if (_receiverProfileCache.Count >= 1024)
                _receiverProfileCache.Clear();
            _receiverProfileCache[cacheKey] = result;
            return result;
        }

        private static ReceiverTier ComputeReceiverProfile(string name, string platform)
        {
            string key = ReceiverKey(name);
            // Only generic systems inherit an aircraft-specific profile.
            if (key.Length == 0 || key.Equals("USAircraftESM", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("AircraftRWR", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("ESM", StringComparison.OrdinalIgnoreCase))
            {
                string unit = ReceiverKey(platform);
                int best = 0;
                ReceiverTier match = default;
                for (int i = 0; i < PlatformReceivers.Count; i++)
                {
                    var pair = PlatformReceivers[i];
                    if (pair.Pattern.Length + 1 <= best ||
                        unit.IndexOf(pair.Pattern, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    best = pair.Pattern.Length + 1;
                    match = pair.Tier;
                }
                if (best != 0) return match;
            }
            if (Receivers.TryGetValue(key, out var tier)) return tier;
            int longest = 0;
            tier = ReceiverTier.EarlyDigital;
            for (int i = 0; i < SystemReceivers.Count; i++)
            {
                var pair = SystemReceivers[i];
                if (pair.Key.Length > longest && key.IndexOf(pair.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    tier = pair.Tier;
                    longest = pair.Key.Length;
                }
            }
            if (longest == 0 && (key.IndexOf("wideband", StringComparison.OrdinalIgnoreCase) >= 0 ||
                key.IndexOf("digitalELINT", StringComparison.OrdinalIgnoreCase) >= 0))
                return ReceiverTier.Wideband;
            return tier;
        }

        private static void LoadReceivers(Assembly assembly, string path)
        {
            Receivers.Clear();
            PlatformReceivers.Clear();
            SystemReceivers.Clear();
            _receiverProfileCache.Clear();
            using var stream = OpenTableStream(assembly, path, "DynamicEwMod.Data.esm_system_profiles.csv");
            if (stream == null)
                throw new InvalidDataException("Missing ESM receiver profiles");
            using var reader = new StreamReader(stream);
            reader.ReadLine();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] fields = line.Split(',');
                if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) || !Enum.TryParse(fields[1].Trim(), out ReceiverTier tier))
                    throw new InvalidDataException("Bad ESM profile " + line);
                string key = ReceiverKey(fields[0]);
                Receivers.Add(key, tier);
                if (key.Length > 1 && key[0] == '@')
                    PlatformReceivers.Add((key.Substring(1), tier));
                else
                    SystemReceivers.Add((key, tier));
            }
        }

        internal readonly struct RadarTableEntry
        {
            public readonly RadarEccmTier Tier;
            public readonly string NormalizedBand;
            public readonly float IniJamResistance;
            public readonly bool Is3D;
            public readonly float VerticalBeamWidthDeg;

            public RadarTableEntry(RadarEccmTier tier, string normalizedBand, float iniJamResistance, bool is3D, float verticalBeamWidthDeg)
            {
                Tier = tier;
                NormalizedBand = normalizedBand;
                IniJamResistance = iniJamResistance;
                Is3D = is3D;
                VerticalBeamWidthDeg = verticalBeamWidthDeg;
            }
        }

        internal static float DefaultRadarVerticalBeamWidth(RadarEccmTier tier, bool is3D) =>
            is3D ? (tier >= RadarEccmTier.AESA ? 3.0f : 3.5f) : 30.0f;

        private static readonly Dictionary<string, RadarTableEntry> _radars =
            new Dictionary<string, RadarTableEntry>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, EcmEwProfile> _ecms =
            new Dictionary<string, EcmEwProfile>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, MissileEwProfile> _missiles =
            new Dictionary<string, MissileEwProfile>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] _aesaMissilePatterns = new[]
        {
            "lrasm", "agm-158c", "rim-174", "aim-174", "sm-6",
            "aim-120d", "aim-120c-8", "aim120c8", "aim-260", "aim-424", "meteor",
            "siaw", "agm-88e", "agm-88g",
            "rim-162h", "rim-66p", "pac3_mse", "mim-104f",
            "rgm-109e5a", "rgm-109m", "gbu-53", "ircps",
            "mica-ng", "aster_30_b1nt", "aster_30_blk1_nt",
            "mm-40_block3c", "fr_sm-40", "fr_sm40", "fr__sm40",
            "3sm_tyrfing", "mbda_aquila", "otomat_mk2e",
            "type23_sam", "type23_asam", "type17_ssm2", "type25_ssm", "jp_asm-3", "aam-4b",
            "rok_hgv", "hycore",
            "pl-15", "pl-16", "pl-17",
            "hq-9b", "hq-9c", "hhq-9b", "hhq-9c",
            "yj-17", "yj-19", "yj-20", "yj-21",
            "df-21d", "df-26b", "cm401",
            "40n6", "sa-21b", "sa-n-28",
            "r-77m", "su_aa-12_m", "aa-12_pd",
            "r-37", "aa-13",
            "3m22", "ss-n-33", "zircon", "brahmos-2", "brahmos_2"
        };

        private static readonly string[] _conicalMissilePatterns = new[]
        {
            "ss-n-2", "hy-1j", "plan_hy-1", "plan_sy-1",
            "as-1", "as-2", "as-4", "as-5", "kelt", "as-7",
            "wp_ss-n-3", "ss-n-14a",
            "sa-2", "sa-3", "sa-4", "sa-n-1", "9m17p",
            "aa-2c", "aa-3e", "aa-6a",
            "pla_yj-6", "plan_hq-61",
            "aim-7d", "aim-7e", "rim-7", "aim-9c",
            "rim-24", "rim-2f", "rim-8", "mim-14",
            "agm-12b", "agm-45", "rgm-8h",
            "seacat", "seaslug", "ikara",
            "r511", "r530", "r-530",
            "gabriel_2", "seakiller_2", "gw2_hf1"
        };

        private static readonly string[] _notConicalMissileExceptions = new[]
        {
            "ss-n-22", "ss-n-26", "ss-n-27", "ss-n-3b", "ss-n-33",
            "as-11", "as-12", "as-17", "as-20",
            "sa-n-11", "sa-n-12", "sa-n-1d",
            "sa-21", "sa-n-20", "sa-n-22", "sa-n-28",
            "rim-7m", "rim-7p",
            "super-530",
            "hy-1a", "sy-1a", "hq-61b",
            "seacat_mk2",
            "yj-62"
        };

        private static readonly string[] _modernMissileOverrides = new[]
        {
            "am-39_b2", "am-39_block2", "am-39_blk2", "sm-39_block2",
            "mm-40_block2", "mm-40_block3",
            "otomat_mk2_blk4", "am_as34_2",
            "mim-23e", "mim-23f", "mim-23j", "mim-23k", "mim-23l", "mim-23m",
            "yj-83", "yj-82", "as-11a_lqs",
            "yj-12", "yj-15", "yj-18", "yj-91", "yj-98"
        };

        private static readonly string[] _earlyMissilePatterns = new[]
        {
            "mm-38", "mm-39", "fr_am-39", "fr_sm-39", "fr_sm39",
            "ch_mm-40", "fr_mm-40", "mm-40_block1",
            "agm-84a", "rgm-84a", "ugm-84a", "ugm-84b",
            "agm-84c", "rgm-84c", "ugm-84c",
            "rim-66a", "rim-66b", "rim-67a",
            "aim-7f", "aim-54a", "rgm-109b", "ugm-109b", "agm-109b",
            "agm-78", "agm-122",
            "mim-23", "mim-23c", "mim-23d",
            "seadart", "seawolf", "sea_skua", "skyflash", "slyflash", "rb71",
            "rapier", "roland", "fra_r440", "super-530",
            "aspide", "otomat_mk1", "otomat_mk2", "marte_mk2",
            "gabriel_3", "am_as34", "jasdf_asm-1", "jp_88ssm", "rbs15_mk1",
            "rn_as-37", "ch_barak", "barak_1", "seacat_mk2",
            "sa-5", "sa-6", "sa-8", "sa-11", "sa-n-1d", "sa-n-3", "sa-n-4", "sa-n-7", "9m38",
            "ss-n-3b", "ss-n-7", "ss-n-9", "ss-n-12", "as-6",
            "aa-6c", "aa-7c", "r-33", "as-11", "as-12",
            "hq-61b", "hq-64", "hq-7b",
            "hy-1a", "hy-2", "hy-4", "sy-1a", "hy-3", "yj-1", "yj-8", "yj-9"
        };

        private static readonly string[] _modernMissilePatterns = new[]
        {
            "84d", "84g", "84l", "84n",
            "aim-120", "aim120", "amraam",
            "rim-66", "rim-67", "rim-156", "rim-162",
            "aim-7m", "aim-7p", "rim-7m", "rim-7p", "aim-54c",
            "mim-104", "agm-88", "harm", "rgm-109e", "gbu-75",
            "brimstone", "agm-114l", "agm114l",
            "aster", "camm", "mica-em", "mica_em", "crotale", "vt-1", "asmp",
            "sea_eagle", "rbs15_mk2", "rbs15_mk3", "rbs15f", "mto_85", "mm_marte",
            "derby", "barak_8", "stil-1", "mansup", "dart", "vulcano",
            "12ssm", "aam-4", "asm-2", "ssm-1b",
            "antiship_2", "k-sam", "saam-400k", "ssm-700k", "ssm-750k",
            "hf-2", "hf-3", "tc2", "tc-2", "tk3",
            "brahmos", "ss-n-19", "ss-n-22", "ss-n-26", "ss-n-27",
            "3m54", "3m55", "3m24", "kalibr", "oniks", "kh35", "kh-35", "kh-38", "kh-31", "kh-101", "kh-555",
            "9m96", "48n6", "9m317", "9m331", "9m338", "9m311",
            "sa-n-6", "sa-n-9", "sa-n-11", "sa-n-12", "sa-n-20", "sa-n-22",
            "aa-10", "aa-12", "r-77", "as-17", "as-20",
            "pl-12", "hq-9", "hq-11", "hq-16", "hq-17", "hq-22", "hhq-7",
            "df-10", "yj-12", "yj-15", "yj-18", "yj-62", "yj-82", "yj-83", "yj-91", "yj-98",
            "ld-10", "ld-8a", "akf-98", "kd-63b", "cm-400akg", "wz-8"
        };

        private static readonly Dictionary<string, string> _bandAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "vhf-band", "VHF-Band" },
                { "uhf-band", "UHF-Band" },
                { "l-band", "L-Band" },
                { "s-band", "S-Band" },
                { "c-band", "C-Band" },
                { "x-band", "X-Band" },
                { "ku-band", "Ku-Band" },
                { "k-band", "K-Band" },
                { "ka-band", "Ka-Band" },
                { "d-band", "L-Band" },
                { "e-band", "S-Band" },
                { "f-band", "S-Band" },
                { "g-band", "C-Band" },
                { "h-band", "C-Band" },
                { "i-band", "X-Band" },
                { "i/j-band", "X-Band" },
                { "j-band", "Ku-Band" },
                { "uhf", "UHF-Band" },
                { "vhf", "VHF-Band" },
            };

        public static int RadarEntryCount => _radars.Count;
        public static int EcmEntryCount => _ecms.Count;
        public static int MissileEntryCount => _missiles.Count;
        public static int MissingBonusMissileCount { get; private set; }
        public static int MissingBonusNonArmMissileCount { get; private set; }
        public static int NormalizedBandFixCount { get; private set; }

        public static void Initialize(Action<string> logInfo = null, Assembly resourceAssembly = null)
        {
            _radars.Clear();
            _ecms.Clear();
            _airframes.Clear();
            _missiles.Clear();
            MissingBonusMissileCount = 0;
            MissingBonusNonArmMissileCount = 0;
            NormalizedBandFixCount = 0;

            Assembly asm = resourceAssembly ?? typeof(EwTableDatabase).Assembly;
            string asmDir = string.IsNullOrEmpty(asm.Location) ? string.Empty : (Path.GetDirectoryName(asm.Location) ?? string.Empty);

            LoadReceivers(asm, Path.Combine(asmDir, "ew_tables", "esm_system_profiles.csv"));
            LoadRadarCsv(asm, Path.Combine(asmDir, "ew_tables", "radar_eccm_profiles.csv"));
            LoadEcmCsv(asm, Path.Combine(asmDir, "ew_tables", "ecm_system_profiles.csv"));
            LoadMissileCsv(asm, Path.Combine(asmDir, "ew_tables", "missile_eccm_profiles.csv"));
            _builtInRadars = new Dictionary<string, RadarTableEntry>(_radars, StringComparer.OrdinalIgnoreCase);
            _builtInEcms = new Dictionary<string, EcmEwProfile>(_ecms, StringComparer.OrdinalIgnoreCase);
            _builtInReceivers = new Dictionary<string, ReceiverTier>(Receivers, StringComparer.OrdinalIgnoreCase);

            logInfo?.Invoke($"[DynamicEW] EwTableDatabase loaded {ReceiverCount} receiver profiles, {_radars.Count} radars, {_ecms.Count} ECMs, and {_missiles.Count} RF missiles ({MissingBonusNonArmMissileCount} missing-bonus RF/Command).");
        }

        private static Stream OpenTableStream(Assembly asm, string diskPath, string resourceName)
        {
            if (!string.IsNullOrEmpty(diskPath) && File.Exists(diskPath))
            {
                return File.OpenRead(diskPath);
            }
            return asm.GetManifestResourceStream(resourceName);
        }

        private static void LoadRadarCsv(Assembly asm, string diskPath)
        {
            using Stream stream = OpenTableStream(asm, diskPath, "DynamicEwMod.Data.radar_eccm_profiles.csv");
            if (stream == null)
                return;

            using var reader = new StreamReader(stream);
            string header = reader.ReadLine();
            if (header == null)
                return;

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] cols = line.Split(',');
                if (cols.Length < 4)
                    continue;

                string section = cols[0].Trim();
                if (string.IsNullOrEmpty(section))
                    continue;

                if (!Enum.TryParse(cols[1].Trim(), true, out RadarEccmTier tier))
                    tier = RadarEccmTier.LegacyMechanical;

                string normBand = cols[2].Trim();
                float iniJr = 0f;
                float.TryParse(cols[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out iniJr);

                if (float.IsNaN(iniJr) || float.IsInfinity(iniJr)) iniJr = 0;
                bool is3D = tier >= RadarEccmTier.PESA;
                if (cols.Length >= 6 && bool.TryParse(cols[5].Trim(), out bool parsedIs3D))
                    is3D = parsedIs3D;

                float vbw = DefaultRadarVerticalBeamWidth(tier, is3D);
                if (cols.Length >= 7 && float.TryParse(cols[6].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedVbw) && parsedVbw > 0.1f && parsedVbw <= 360f)
                    vbw = parsedVbw;

                _radars[section] = new RadarTableEntry(tier, normBand, iniJr, is3D, vbw);
            }
        }

        private static void LoadEcmCsv(Assembly asm, string diskPath)
        {
            using Stream stream = OpenTableStream(asm, diskPath, "DynamicEwMod.Data.ecm_system_profiles.csv");
            if (stream == null)
                return;

            using var reader = new StreamReader(stream);
            string header = reader.ReadLine();
            if (header == null)
                return;

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] cols = line.Split(',');
                if (cols.Length < 3)
                    continue;

                string section = cols[0].Trim();
                if (string.IsNullOrEmpty(section))
                    continue;

                if (!Enum.TryParse(cols[1].Trim(), true, out EcmArchitecture arch))
                    arch = EcmArchitecture.Barrage;

                int simBands = 1;
                if (!int.TryParse(cols[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out simBands))
                    simBands = 1;

                float defaultCoverNm = 0f;
                if (cols.Length >= 8)
                {
                    float.TryParse(cols[7].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out defaultCoverNm);
                }

                JammerPowerSource powerSource = JammerPowerSource.ShipOrLand;
                if (cols.Length >= 9 && Enum.TryParse(cols[8].Trim(), true, out JammerPowerSource parsedPs))
                {
                    powerSource = parsedPs;
                }

                EcmCapabilities caps = default;
                AirborneEaMode mode = default;
                if (cols.Length > 9) Enum.TryParse(cols[9].Trim(), true, out caps);
                if (cols.Length > 10) Enum.TryParse(cols[10].Trim(), true, out mode);
                _ecms[section] = new EcmEwProfile(arch, simBands, defaultCoverNm, powerSource, caps, mode);
            }
        }

        private static void LoadMissileCsv(Assembly asm, string diskPath)
        {
            using Stream stream = OpenTableStream(asm, diskPath, "DynamicEwMod.Data.missile_eccm_profiles.csv");
            if (stream == null)
                return;

            using var reader = new StreamReader(stream);
            string header = reader.ReadLine();
            if (header == null)
                return;

            string line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] cols = line.Split(',');
                if (cols.Length < 9)
                    continue;

                string fileName = cols[0].Trim();
                if (string.IsNullOrEmpty(fileName))
                    continue;

                if (fileName.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                    fileName = fileName.Substring(0, fileName.Length - 4);

                if (!Enum.TryParse(cols[1].Trim(), true, out SeekerEccmTier tier))
                    tier = SeekerEccmTier.ModernMonopulse;

                bool wasMissingBonus = false;
                bool.TryParse(cols[6].Trim(), out wasMissingBonus);

                bool isAntiRadiation = false;
                bool.TryParse(cols[8].Trim(), out isAntiRadiation);

                MissileEwProfile profile = MissileEwProfile.FromTier(tier, wasMissingBonus, isAntiRadiation);

                if (float.TryParse(cols[7].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float csvDefaultAjb)
                    && csvDefaultAjb >= -0.5f && csvDefaultAjb < 0.999f)
                {
                    profile = new MissileEwProfile(
                        profile.Tier,
                        csvDefaultAjb,
                        profile.BaseDeceptionResistance,
                        profile.BurnThroughFactor,
                        profile.ChaffSusceptibility,
                        profile.HojJitterMultiplier,
                        wasMissingBonus,
                        isAntiRadiation);
                }

                if (!_missiles.ContainsKey(fileName))
                {
                    if (wasMissingBonus)
                    {
                        MissingBonusMissileCount++;
                        if (!isAntiRadiation)
                            MissingBonusNonArmMissileCount++;
                    }
                }

                _missiles[fileName] = profile;
            }
        }

        public static bool TryNormalizeBandString(string rawFreq, out string canonicalBandName)
        {
            canonicalBandName = string.Empty;
            if (string.IsNullOrWhiteSpace(rawFreq))
                return false;

            int hashIdx = rawFreq.IndexOf('#');
            string cleaned = (hashIdx >= 0 ? rawFreq.Substring(0, hashIdx) : rawFreq).Trim();
            if (string.IsNullOrEmpty(cleaned))
                return false;

            int start = 0;
            while (start <= cleaned.Length)
            {
                int commaIdx = cleaned.IndexOf(',', start);
                string token = (commaIdx >= 0 ? cleaned.Substring(start, commaIdx - start) : cleaned.Substring(start)).Trim();
                if (!string.IsNullOrEmpty(token) && _bandAliases.TryGetValue(token, out string matched))
                {
                    canonicalBandName = matched;
                    NormalizedBandFixCount++;
                    return true;
                }

                if (commaIdx < 0)
                    break;
                start = commaIdx + 1;
            }

            return false;
        }

        public static RadarEwProfile GetRadarProfile(string systemName, float iniJamResistance, bool isTargetingRadar)
        {
            if (float.IsNaN(iniJamResistance) || float.IsInfinity(iniJamResistance)) iniJamResistance = 0;
            if (!string.IsNullOrEmpty(systemName))
            {
                if (_radars.TryGetValue(systemName, out RadarTableEntry entry))
                {
                    float jr = Math.Max(iniJamResistance, entry.IniJamResistance);
                    return RadarEwProfile.FromTier(entry.Tier, jr, entry.Is3D, entry.VerticalBeamWidthDeg);
                }

                // Strip trailing parenthetical variant tags such as Pacific 2027's " (P2027)"
                int parenIdx = systemName.LastIndexOf(" (", StringComparison.Ordinal);
                if (parenIdx > 0)
                {
                    string stripped = systemName.Substring(0, parenIdx).Trim();
                    if (_radars.TryGetValue(stripped, out entry))
                    {
                        float jr = Math.Max(iniJamResistance, entry.IniJamResistance);
                        return RadarEwProfile.FromTier(entry.Tier, jr, entry.Is3D, entry.VerticalBeamWidthDeg);
                    }
                }
            }

            RadarEccmTier fallbackTier = ClassifyFallbackRadarTier(systemName, isTargetingRadar);
            bool fallback3D = isTargetingRadar || fallbackTier >= RadarEccmTier.PESA;
            float fallbackVbw = isTargetingRadar ? 2.5f : (fallback3D ? 3.5f : 30.0f);
            return RadarEwProfile.FromTier(fallbackTier, iniJamResistance, fallback3D, fallbackVbw);
        }

        private static Dictionary<string, RadarTableEntry> _builtInRadars = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, EcmEwProfile> _builtInEcms = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, ReceiverTier> _builtInReceivers = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, AirframeEwProfile> _airframes = new(StringComparer.OrdinalIgnoreCase);
        private static readonly string[] CompassNames = { "ea-37", "ec-37", "ea37", "ec37", "ec-130h", "ec130h",
            "compass call", "compass_call", "saber_ea", "rivet_fire" };

        public static bool IsKnownC2AttackPlatformName(string name) =>
            !string.IsNullOrEmpty(name) && ContainsAnyArray(name, CompassNames);

        internal static bool TryGetRawRadarEntry(string systemName, out RadarTableEntry entry) =>
            _radars.TryGetValue(systemName ?? "", out entry);

        public static bool TryGetRawEcmProfile(string systemName, out EcmEwProfile profile) =>
            _ecms.TryGetValue(systemName ?? "", out profile);

        public static bool TryGetAirframeProfile(string platformName, out AirframeEwProfile profile) =>
            _airframes.TryGetValue(platformName ?? "", out profile);

        internal static void ResetExternalEntries()
        {
            _radars.Clear();
            _ecms.Clear();
            Receivers.Clear();
            _airframes.Clear();
            foreach (var pair in _builtInRadars) _radars.Add(pair.Key, pair.Value);
            foreach (var pair in _builtInEcms) _ecms.Add(pair.Key, pair.Value);
            foreach (var pair in _builtInReceivers) Receivers.Add(pair.Key, pair.Value);
            RebuildReceiverIndices();
        }

        internal static bool RegisterExternalRadar(string name, RadarTableEntry entry, bool allowOverride)
        {
            if (string.IsNullOrWhiteSpace(name) || (!allowOverride && _builtInRadars.ContainsKey(name))) return false;
            _radars[name] = entry;
            return true;
        }

        internal static bool RegisterExternalEcm(string name, EcmEwProfile profile, bool allowOverride)
        {
            if (string.IsNullOrWhiteSpace(name) || (!allowOverride && _builtInEcms.ContainsKey(name))) return false;
            _ecms[name] = profile;
            return true;
        }

        internal static bool RegisterExternalReceiver(string name, ReceiverTier tier, bool allowOverride)
        {
            string key = ReceiverKey(name);
            if (key.Length == 0 || key == "@" || (!allowOverride && _builtInReceivers.ContainsKey(key))) return false;
            Receivers[key] = tier;
            RebuildReceiverIndices();
            return true;
        }

        internal static void RegisterExternalAirframe(string name, AirframeEwProfile profile)
        {
            if (!string.IsNullOrWhiteSpace(name)) _airframes[name] = profile;
        }

        public static EcmEwProfile GetEcmProfile(string systemName, bool isDefensiveOnly)
        {
            if (!string.IsNullOrEmpty(systemName) && _ecms.TryGetValue(systemName, out EcmEwProfile profile))
            {
                return profile;
            }

            if (!isDefensiveOnly && IsKnownC2AttackPlatformName(systemName))
                return new EcmEwProfile(EcmArchitecture.MultiBeamAESA, 3, 12f, JammerPowerSource.AirborneInternalGen,
                    EcmCapabilities.C2Attack, AirborneEaMode.C2Attack);

            if (isDefensiveOnly)
                return EcmEwProfile.FromArchitecture(EcmArchitecture.Deceptive, 1, 0f);

            return EcmEwProfile.FromArchitecture(EcmArchitecture.Barrage, 1, 6.0f);
        }

        public static bool TryGetMissileProfile(string ammunitionFileName, out MissileEwProfile profile)
        {
            if (string.IsNullOrEmpty(ammunitionFileName))
            {
                profile = default;
                return false;
            }

            // Hot path: AmmunitionParameters._ammunitionFileName has no ".ini" suffix -> O(1), 0-byte GC.
            if (_missiles.TryGetValue(ammunitionFileName, out profile))
            {
                return true;
            }

            if (ammunitionFileName.Length > 4 && ammunitionFileName.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
            {
                string stripped = ammunitionFileName.Substring(0, ammunitionFileName.Length - 4);
                if (_missiles.TryGetValue(stripped, out profile))
                {
                    return true;
                }
            }

            profile = default;
            return false;
        }

        public static MissileEwProfile ResolveMissileProfile(string ammunitionFileName, bool isAntiRadiation = false)
        {
            if (TryGetMissileProfile(ammunitionFileName, out MissileEwProfile profile))
            {
                if (isAntiRadiation && !profile.IsAntiRadiation)
                {
                    return new MissileEwProfile(
                        profile.Tier,
                        profile.DefaultAntiJammerBonus,
                        profile.MinAntiJammerBonus,
                        profile.MaxAntiJammerBonus,
                        profile.BaseDeceptionResistance,
                        profile.BurnThroughFactor,
                        profile.ChaffSusceptibility,
                        profile.HojJitterMultiplier,
                        profile.WasMissingIniBonus,
                        isAntiRadiation: true);
                }
                return profile;
            }

            SeekerEccmTier tier = ClassifyFallbackMissileTier(ammunitionFileName, float.NaN);
            return MissileEwProfile.FromTier(tier, wasMissingIniBonus: false, isAntiRadiation: isAntiRadiation);
        }

        public static MissileEwProfile ResolveMissileProfile(string ammunitionFileName, float iniAntiJammerBonus, bool isAntiRadiation = false)
        {
            if (TryGetMissileProfile(ammunitionFileName, out MissileEwProfile profile))
            {
                if (isAntiRadiation && !profile.IsAntiRadiation)
                {
                    return new MissileEwProfile(
                        profile.Tier,
                        profile.DefaultAntiJammerBonus,
                        profile.MinAntiJammerBonus,
                        profile.MaxAntiJammerBonus,
                        profile.BaseDeceptionResistance,
                        profile.BurnThroughFactor,
                        profile.ChaffSusceptibility,
                        profile.HojJitterMultiplier,
                        profile.WasMissingIniBonus,
                        isAntiRadiation: true);
                }
                return profile;
            }

            SeekerEccmTier tier = ClassifyFallbackMissileTier(ammunitionFileName, iniAntiJammerBonus);
            bool looksMissing = !float.IsNaN(iniAntiJammerBonus) && iniAntiJammerBonus > 0.999f;
            return MissileEwProfile.FromTier(tier, wasMissingIniBonus: looksMissing, isAntiRadiation: isAntiRadiation);
        }

        private static SeekerEccmTier ClassifyFallbackMissileTier(string ammunitionFileName, float iniAntiJammerBonus)
        {
            if (!string.IsNullOrEmpty(ammunitionFileName))
            {
                if (ContainsAnyArray(ammunitionFileName, _aesaMissilePatterns))
                    return SeekerEccmTier.AESA_Imaging;

                if (ContainsAnyArray(ammunitionFileName, _conicalMissilePatterns)
                    && !ContainsAnyArray(ammunitionFileName, _notConicalMissileExceptions))
                {
                    return SeekerEccmTier.ConicalScan;
                }

                if (ContainsAnyArray(ammunitionFileName, _modernMissileOverrides))
                    return SeekerEccmTier.ModernMonopulse;

                if (ContainsAnyArray(ammunitionFileName, _earlyMissilePatterns))
                    return SeekerEccmTier.EarlyMonopulse;

                if (ContainsAnyArray(ammunitionFileName, _modernMissilePatterns))
                    return SeekerEccmTier.ModernMonopulse;
            }

            if (!float.IsNaN(iniAntiJammerBonus) && iniAntiJammerBonus < 0.999f)
            {
                if (iniAntiJammerBonus <= 0.05f)
                    return SeekerEccmTier.ConicalScan;
                if (iniAntiJammerBonus <= 0.25f)
                    return SeekerEccmTier.EarlyMonopulse;
                if (iniAntiJammerBonus <= 0.65f)
                    return SeekerEccmTier.ModernMonopulse;
                return SeekerEccmTier.AESA_Imaging;
            }

            return SeekerEccmTier.ModernMonopulse;
        }

        private static readonly string[] _armGen3Patterns =
        {
            "agm-88e", "agm88e", "agm-88g", "agm88g", "aargm", "siaw",
            "kh-31pd", "kh31pd", "kh-31pm", "kh31pm", "cm-102", "cm102",
            "ld-10", "ld10"
        };

        private static readonly string[] _armGen1Patterns =
        {
            "agm-45", "agm45", "shrike", "agm-122", "agm122", "sidearm",
            "kh-28", "kh28", "as-9", "as9", "kh-25mp", "kh25mp",
            "as-12", "as12", "as-37", "as37", "martel", "rgm-8h", "rgm8h"
        };

        private static readonly string[] _armGen2Patterns =
        {
            "agm-78", "agm78", "agm-88", "agm88", "harm",
            "kh-31", "kh31", "as-17", "as17", "kh-58", "kh58",
            "as-11", "as11", "yj-91", "yj91", "ld-8", "ld8",
            "tc2a", "sea_eagle_arm", "sea_eagle_rd", "jsow_sead", "alarm"
        };

        public static bool IsKnownArmOrDualModeName(string ammunitionFileName)
        {
            if (string.IsNullOrEmpty(ammunitionFileName))
                return false;

            return ContainsAnyArray(ammunitionFileName, _armGen3Patterns)
                || ContainsAnyArray(ammunitionFileName, _armGen2Patterns)
                || ContainsAnyArray(ammunitionFileName, _armGen1Patterns);
        }

        public static ArmGeneration ClassifyArmGeneration(
            string ammunitionFileName,
            bool isAntiRadiation,
            bool hasFullSecondaryPassive = false,
            bool hasTargetMemory = false)
        {
            bool isTrueArm = isAntiRadiation || (hasFullSecondaryPassive && IsKnownArmOrDualModeName(ammunitionFileName));
            if (!isTrueArm)
                return ArmGeneration.None;

            if (hasFullSecondaryPassive)
                return ArmGeneration.Gen3DualModeMmw;

            if (!string.IsNullOrEmpty(ammunitionFileName))
            {
                if (ContainsAnyArray(ammunitionFileName, _armGen3Patterns))
                    return ArmGeneration.Gen3DualModeMmw;

                if (ContainsAnyArray(ammunitionFileName, _armGen1Patterns))
                    return ArmGeneration.Gen1NoMemory;

                if (ContainsAnyArray(ammunitionFileName, _armGen2Patterns))
                    return ArmGeneration.Gen2InsMemory;
            }

            if (hasTargetMemory)
                return ArmGeneration.Gen2InsMemory;

            MissileEwProfile fallback = ResolveMissileProfile(ammunitionFileName, isAntiRadiation: true);
            if (fallback.Tier == SeekerEccmTier.ConicalScan)
                return ArmGeneration.Gen1NoMemory;
            if (fallback.Tier == SeekerEccmTier.AESA_Imaging)
                return ArmGeneration.Gen3DualModeMmw;

            return ArmGeneration.Gen2InsMemory;
        }

        private static bool ContainsAnyArray(string text, string[] patterns)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                if (text.IndexOf(patterns[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static RadarEccmTier ClassifyFallbackRadarTier(string systemName, bool isTargetingRadar)
        {
            if (string.IsNullOrEmpty(systemName))
                return isTargetingRadar ? RadarEccmTier.Monopulse : RadarEccmTier.LegacyMechanical;

            if (ContainsAny(systemName, "APG-77", "APG-81", "N036", "Byelka", "SCOUT", "SharpEye", "APQ-181"))
                return RadarEccmTier.LPI;

            if (ContainsAny(systemName,
                "AESA", "346", "SPY-6", "SPY-7", "SPY-4", "AMDR", "EASR",
                "APG-79", "APG-80", "APG-82", "APG-83", "SAMPSON", "APAR",
                "HERAKLES", "SEA_FIRE", "SeaFire", "Kronos", "MFRA", "SMART-L",
                "S1850M", "CEAFAR", "ELM-2248", "MF-STAR", "OPS-24", "FCS-3",
                "OPY-", "Captor-E", "RBE2", "EL/M-2052", "E/LM-2052", "APY-9",
                "TRS-4D", "NS100", "NS200", "Artisan", "Erieye", "MESA",
                "KLJ-10", "KLJ-11", "KLJ-15", "KLJ-16", "KLJ-35", "KLJ-5",
                "KLC-500", "KLC-600"))
            {
                return RadarEccmTier.AESA;
            }

            if (ContainsAny(systemName,
                "PESA", "SPY-1", "SPY-3", "30N6", "92N6", "Tombstone",
                "Top_Plate", "Fregat", "Zaslon", "Irbis", "N035", "Bars",
                "N011", "EMPAR", "ARABEL", "MPQ-53", "MPQ-65", "SPS-48",
                "SPQ-9B", "HT-233", "MW-08", "SMART-S", "APG-70", "APG-71",
                "APG-73", "AWG-9"))
            {
                return RadarEccmTier.PESA;
            }

            return isTargetingRadar ? RadarEccmTier.Monopulse : RadarEccmTier.LegacyMechanical;
        }

        private static bool ContainsAny(string text, params string[] patterns)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                if (text.IndexOf(patterns[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
