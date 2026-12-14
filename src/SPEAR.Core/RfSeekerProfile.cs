using System;
using System.Collections.Generic;
using System.IO;

namespace SPEAR.Core
{
    public enum RfSeekerGeneration
    {
        Unknown = 0,
        ConicalScan = 1,
        EarlyMonopulsePd = 2,
        ModernMonopulsePd = 3,
        AesaDigital = 4
    }

    public enum RfBand
    {
        Unknown = 0,
        Vhf = 1,
        Uhf = 2,
        L = 3,
        S = 4,
        C = 5,
        X = 6,
        Ku = 7,
        K = 8,
        Ka = 9
    }

    public readonly struct RfSeekerProfile
    {
        public readonly RfSeekerGeneration Generation;
        public readonly AntennaKind Antenna;
        public readonly RfBand Band;
        public readonly float WavelengthMeters;
        public readonly bool HasDoppler;
        public readonly float NotchHalfWidthKt;
        public readonly float LookdownSeaSS0;
        public readonly float LookdownSeaSS6;
        public readonly float LookdownLand;
        public readonly float NotchFloorSea;
        public readonly float NotchFloorLand;
        public readonly float MultipathMaxGrazingDegXBand;
        public readonly float MultipathResistance;

        public RfSeekerProfile(
            RfSeekerGeneration generation,
            AntennaKind antenna,
            RfBand band,
            float wavelengthMeters,
            bool hasDoppler,
            float notchHalfWidthKt,
            float lookdownSeaSS0,
            float lookdownSeaSS6,
            float lookdownLand,
            float notchFloorSea,
            float notchFloorLand,
            float multipathMaxGrazingDegXBand,
            float multipathResistance)
        {
            Generation = generation;
            Antenna = antenna;
            Band = band;
            WavelengthMeters = wavelengthMeters;
            HasDoppler = hasDoppler;
            NotchHalfWidthKt = notchHalfWidthKt;
            LookdownSeaSS0 = lookdownSeaSS0;
            LookdownSeaSS6 = lookdownSeaSS6;
            LookdownLand = lookdownLand;
            NotchFloorSea = notchFloorSea;
            NotchFloorLand = notchFloorLand;
            MultipathMaxGrazingDegXBand = multipathMaxGrazingDegXBand;
            MultipathResistance = multipathResistance;
        }

        public RfSeekerProfile WithWavelengthOverride(float wavelengthMeters)
        {
            if (wavelengthMeters <= 0.001f || wavelengthMeters >= 10f)
                return this;

            return new RfSeekerProfile(
                Generation, Antenna, Band, wavelengthMeters, HasDoppler, NotchHalfWidthKt,
                LookdownSeaSS0, LookdownSeaSS6, LookdownLand, NotchFloorSea, NotchFloorLand,
                MultipathMaxGrazingDegXBand, MultipathResistance);
        }

        public static RfSeekerProfile FromGeneration(
            RfSeekerGeneration generation,
            RfBand band,
            float wavelengthMeters = 0f)
        {
            float lambda = (wavelengthMeters > 0.001f && wavelengthMeters < 10f)
                ? wavelengthMeters
                : RfSeekerClassifier.DefaultWavelengthMeters(band);

            switch (generation)
            {
                case RfSeekerGeneration.ConicalScan:
                    return new RfSeekerProfile(
                        RfSeekerGeneration.ConicalScan,
                        AntennaKind.Mechanical,
                        band,
                        lambda,
                        hasDoppler: false,
                        notchHalfWidthKt: 0f,
                        lookdownSeaSS0: 0.70f,
                        lookdownSeaSS6: 0.34f,
                        lookdownLand: 0.28f,
                        notchFloorSea: 0.34f,
                        notchFloorLand: 0.28f,
                        multipathMaxGrazingDegXBand: 4.0f,
                        multipathResistance: 0.05f);

                case RfSeekerGeneration.EarlyMonopulsePd:
                    return new RfSeekerProfile(
                        RfSeekerGeneration.EarlyMonopulsePd,
                        AntennaKind.Mechanical,
                        band,
                        lambda,
                        hasDoppler: true,
                        notchHalfWidthKt: 75f,
                        lookdownSeaSS0: 0.88f,
                        lookdownSeaSS6: 0.68f,
                        lookdownLand: 0.62f,
                        notchFloorSea: 0.22f,
                        notchFloorLand: 0.15f,
                        multipathMaxGrazingDegXBand: 3.2f,
                        multipathResistance: 0.30f);

                case RfSeekerGeneration.AesaDigital:
                    return new RfSeekerProfile(
                        RfSeekerGeneration.AesaDigital,
                        AntennaKind.ElectronicallySteered,
                        band,
                        lambda,
                        hasDoppler: true,
                        notchHalfWidthKt: 24f,
                        lookdownSeaSS0: 0.98f,
                        lookdownSeaSS6: 0.90f,
                        lookdownLand: 0.88f,
                        notchFloorSea: 0.45f,
                        notchFloorLand: 0.35f,
                        multipathMaxGrazingDegXBand: 1.5f,
                        multipathResistance: 0.85f);

                case RfSeekerGeneration.ModernMonopulsePd:
                case RfSeekerGeneration.Unknown:
                default:
                    return new RfSeekerProfile(
                        generation == RfSeekerGeneration.Unknown
                            ? RfSeekerGeneration.ModernMonopulsePd
                            : generation,
                        AntennaKind.Mechanical,
                        band,
                        lambda,
                        hasDoppler: true,
                        notchHalfWidthKt: 42f,
                        lookdownSeaSS0: 0.95f,
                        lookdownSeaSS6: 0.82f,
                        lookdownLand: 0.78f,
                        notchFloorSea: 0.32f,
                        notchFloorLand: 0.24f,
                        multipathMaxGrazingDegXBand: 2.2f,
                        multipathResistance: 0.62f);
            }
        }

        public static string ToShortBadge(RfSeekerGeneration generation)
        {
            switch (generation)
            {
                case RfSeekerGeneration.ConicalScan: return "Conical";
                case RfSeekerGeneration.EarlyMonopulsePd: return "Early PD";
                case RfSeekerGeneration.ModernMonopulsePd: return "Modern PD";
                case RfSeekerGeneration.AesaDigital: return "AESA";
                default: return "RF";
            }
        }
    }

    /// <summary>
    /// Classifies RF missiles from the audited table plus automatic Vanilla/Workshop
    /// name-pattern and INI-cue heuristics. Pure C#, zero game dependencies.
    /// </summary>
    public sealed class RfSeekerClassifier
    {
        private readonly struct TableEntry
        {
            public readonly RfSeekerGeneration Generation;
            public readonly RfBand Band;

            public TableEntry(RfSeekerGeneration generation, RfBand band)
            {
                Generation = generation;
                Band = band;
            }
        }

        private readonly Dictionary<string, TableEntry> _entries =
            new Dictionary<string, TableEntry>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] AesaPatterns =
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
            "3m22", "ss-n-33", "zircon", "brahmos-2", "brahmos_2",
            "aesa"
        };

        private static readonly string[] ModernOverrides =
        {
            "am-39_b2", "am-39_block2", "am-39_blk2", "sm-39_block2",
            "mm-40_block2", "mm-40_block3",
            "otomat_mk2_blk4", "am_as34_2",
            "mim-23e", "mim-23f", "mim-23j", "mim-23k", "mim-23l", "mim-23m",
            "yj-83", "yj-82", "as-11a_lqs",
            "yj-12", "yj-15", "yj-18", "yj-91", "yj-98",
            "aim-7m", "aim-7p", "rim-7m", "rim-7p", "aim-54c"
        };

        private static readonly string[] ConicalPatterns =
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

        private static readonly string[] NotConicalExceptions =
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

        private static readonly string[] EarlyPatterns =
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

        private static readonly string[] ModernPatterns =
        {
            "84d", "84g", "84l", "84n",
            "aim-120", "aim120", "amraam",
            "rim-66", "rim-67", "rim-156", "rim-162", "essm",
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

        public int EntryCount => _entries.Count;

        public void Clear() => _entries.Clear();

        public int LoadCsv(TextReader reader)
        {
            if (reader == null)
                return 0;

            int loaded = 0;
            string? line = reader.ReadLine(); // header
            if (line == null)
                return 0;

            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] cols = line.Split(',');
                if (cols.Length < 2)
                    continue;

                string id = cols[0].Trim();
                if (id.Length == 0)
                    continue;

                RfSeekerGeneration gen = ParseTierToken(cols[1].Trim());
                if (gen == RfSeekerGeneration.Unknown)
                    continue;

                RfBand band = cols.Length >= 5 ? ParseBand(cols[4]) : RfBand.Unknown;
                _entries[id] = new TableEntry(gen, band);
                loaded++;
            }

            return loaded;
        }

        public static RfBand ParseBand(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return RfBand.Unknown;

            // Handle comma-separated bands (e.g., "X-Band,J-band") without allocations.
            int len = raw!.Length;
            int start = 0;
            while (start < len)
            {
                int comma = raw.IndexOf(',', start);
                int end = comma < 0 ? len : comma;
                RfBand parsed = ParseSingleBandToken(raw, start, end);
                if (parsed != RfBand.Unknown)
                    return parsed;
                start = end + 1;
            }

            return RfBand.Unknown;
        }

        public static float DefaultWavelengthMeters(RfBand band)
        {
            switch (band)
            {
                case RfBand.Vhf: return 1.50f;
                case RfBand.Uhf: return 0.50f;
                case RfBand.L: return 0.23f;
                case RfBand.S: return 0.10f;
                case RfBand.C: return 0.05f;
                case RfBand.X: return 0.03f;
                case RfBand.Ku: return 0.02f;
                case RfBand.K: return 0.013f;
                case RfBand.Ka: return 0.0086f;
                case RfBand.Unknown:
                default:
                    return 0.03f;
            }
        }

        public RfSeekerProfile Classify(
            string? id,
            RfBand iniBand,
            float iniWavelengthMeters,
            float iniAntiJammerBonus,
            bool hasDatalinkMcc)
        {
            if (!string.IsNullOrEmpty(id) && _entries.TryGetValue(id!, out TableEntry entry))
            {
                RfBand resolvedBand = iniBand != RfBand.Unknown ? iniBand : entry.Band;
                return RfSeekerProfile.FromGeneration(entry.Generation, resolvedBand, iniWavelengthMeters);
            }

            RfSeekerGeneration gen = ClassifyByPattern(id);
            if (gen == RfSeekerGeneration.Unknown)
                gen = ClassifyByIniHeuristics(iniAntiJammerBonus, hasDatalinkMcc);

            return RfSeekerProfile.FromGeneration(gen, iniBand, iniWavelengthMeters);
        }

        private static RfSeekerGeneration ClassifyByPattern(string? id)
        {
            if (string.IsNullOrEmpty(id))
                return RfSeekerGeneration.Unknown;

            string key = id!;
            if (ContainsAny(key, AesaPatterns))
                return RfSeekerGeneration.AesaDigital;

            if (ContainsAny(key, ModernOverrides))
                return RfSeekerGeneration.ModernMonopulsePd;

            if (ContainsAny(key, ConicalPatterns) && !ContainsAny(key, NotConicalExceptions))
                return RfSeekerGeneration.ConicalScan;

            if (ContainsAny(key, EarlyPatterns))
                return RfSeekerGeneration.EarlyMonopulsePd;

            if (ContainsAny(key, ModernPatterns))
                return RfSeekerGeneration.ModernMonopulsePd;

            return RfSeekerGeneration.Unknown;
        }

        private static RfSeekerGeneration ClassifyByIniHeuristics(float iniAntiJammerBonus, bool hasDatalinkMcc)
        {
            // Sea Power defaults missing AntiJammerBonus to 1.0f; treat > 0.999f as missing/unknown.
            if (iniAntiJammerBonus >= 0f && iniAntiJammerBonus <= 0.999f)
            {
                if (iniAntiJammerBonus >= 0.65f || (iniAntiJammerBonus >= 0.55f && hasDatalinkMcc))
                    return RfSeekerGeneration.AesaDigital;
                if (iniAntiJammerBonus >= 0.30f || hasDatalinkMcc)
                    return RfSeekerGeneration.ModernMonopulsePd;
                if (iniAntiJammerBonus >= 0.12f)
                    return RfSeekerGeneration.EarlyMonopulsePd;
                return RfSeekerGeneration.ConicalScan;
            }

            return hasDatalinkMcc
                ? RfSeekerGeneration.ModernMonopulsePd
                : RfSeekerGeneration.EarlyMonopulsePd;
        }

        private static bool ContainsAny(string text, string[] patterns)
        {
            for (int i = 0; i < patterns.Length; i++)
            {
                if (text.IndexOf(patterns[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static RfSeekerGeneration ParseTierToken(string token)
        {
            if (token.Equals("ConicalScan", StringComparison.OrdinalIgnoreCase))
                return RfSeekerGeneration.ConicalScan;
            if (token.Equals("EarlyMonopulse", StringComparison.OrdinalIgnoreCase)
                || token.Equals("EarlyMonopulsePd", StringComparison.OrdinalIgnoreCase))
                return RfSeekerGeneration.EarlyMonopulsePd;
            if (token.Equals("ModernMonopulse", StringComparison.OrdinalIgnoreCase)
                || token.Equals("ModernMonopulsePd", StringComparison.OrdinalIgnoreCase))
                return RfSeekerGeneration.ModernMonopulsePd;
            if (token.Equals("AESA_Imaging", StringComparison.OrdinalIgnoreCase)
                || token.Equals("AesaDigital", StringComparison.OrdinalIgnoreCase))
                return RfSeekerGeneration.AesaDigital;
            return RfSeekerGeneration.Unknown;
        }

        private static RfBand ParseSingleBandToken(string raw, int start, int end)
        {
            while (start < end && char.IsWhiteSpace(raw[start])) start++;
            while (end > start && char.IsWhiteSpace(raw[end - 1])) end--;
            int len = end - start;
            if (len <= 0)
                return RfBand.Unknown;

            ReadOnlySpan<char> span = raw.AsSpan(start, len);
            // Strip inline comments if present
            int comment = span.IndexOf("//".AsSpan());
            if (comment >= 0)
                span = span.Slice(0, comment).Trim();
            if (span.Length == 0)
                return RfBand.Unknown;

            if (EqualsIgnoreCase(span, "vhf-band") || EqualsIgnoreCase(span, "vhf")) return RfBand.Vhf;
            if (EqualsIgnoreCase(span, "uhf-band") || EqualsIgnoreCase(span, "uhf")) return RfBand.Uhf;
            if (EqualsIgnoreCase(span, "l-band") || EqualsIgnoreCase(span, "d-band")) return RfBand.L;
            if (EqualsIgnoreCase(span, "s-band") || EqualsIgnoreCase(span, "e-band") || EqualsIgnoreCase(span, "f-band")) return RfBand.S;
            if (EqualsIgnoreCase(span, "c-band") || EqualsIgnoreCase(span, "g-band") || EqualsIgnoreCase(span, "h-band")) return RfBand.C;
            if (EqualsIgnoreCase(span, "x-band") || EqualsIgnoreCase(span, "i-band") || EqualsIgnoreCase(span, "i/j-band")) return RfBand.X;
            if (EqualsIgnoreCase(span, "ku-band") || EqualsIgnoreCase(span, "j-band")) return RfBand.Ku;
            if (EqualsIgnoreCase(span, "k-band")) return RfBand.K;
            if (EqualsIgnoreCase(span, "ka-band")) return RfBand.Ka;
            return RfBand.Unknown;
        }

        private static bool EqualsIgnoreCase(ReadOnlySpan<char> span, string literal) =>
            span.Equals(literal.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }
}
