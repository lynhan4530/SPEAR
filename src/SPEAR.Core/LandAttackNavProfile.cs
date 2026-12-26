using System;
using System.Collections.Generic;

namespace SPEAR.Core
{
    [Flags]
    public enum LandAttackNavModes
    {
        None = 0,
        Ins = 1 << 0,
        Gnss = 1 << 1,
        Tercom = 1 << 2,
        Dsmac = 1 << 3,
        TerminalIir = 1 << 4
    }

    public enum GnssAntiJamTier
    {
        None = 0,
        EarlyMilitaryOrCommercial = 1,
        ModernCrpaMCode = 2
    }

    public readonly struct LandAttackNavProfile
    {
        public readonly LandAttackNavModes Modes;
        public readonly GnssAntiJamTier GnssTier;
        public readonly float ImuDriftMetersPerSec;
        public readonly float NominalCepMeters;
        public readonly float TercomCepMeters;
        public readonly float DsmacCepMeters;
        public readonly float MaxDriftMeters;

        public bool IsLandAttackNavCapable => Modes != LandAttackNavModes.None;
        public bool HasGnss => (Modes & LandAttackNavModes.Gnss) != 0;
        public bool HasTercom => (Modes & LandAttackNavModes.Tercom) != 0;
        public bool HasDsmac => (Modes & LandAttackNavModes.Dsmac) != 0;
        public bool HasTerminalIir => (Modes & LandAttackNavModes.TerminalIir) != 0;

        public static readonly LandAttackNavProfile None = default;

        public LandAttackNavProfile(
            LandAttackNavModes modes,
            GnssAntiJamTier gnssTier,
            float imuDriftMetersPerSec,
            float nominalCepMeters,
            float tercomCepMeters,
            float dsmacCepMeters,
            float maxDriftMeters)
        {
            Modes = modes;
            GnssTier = gnssTier;
            ImuDriftMetersPerSec = imuDriftMetersPerSec;
            NominalCepMeters = nominalCepMeters;
            TercomCepMeters = tercomCepMeters;
            DsmacCepMeters = dsmacCepMeters;
            MaxDriftMeters = maxDriftMeters;
        }

        public static string ToShortBadge(in LandAttackNavProfile p)
        {
            if (!p.IsLandAttackNavCapable)
                return string.Empty;

            bool ins = (p.Modes & LandAttackNavModes.Ins) != 0;
            bool gnss = p.HasGnss;
            bool tercom = p.HasTercom;
            bool dsmac = p.HasDsmac;
            bool iir = p.HasTerminalIir;

            string suffix = gnss
                ? (p.GnssTier == GnssAntiJamTier.ModernCrpaMCode ? " (M-Code)" : " (Early)")
                : string.Empty;

            if (ins && gnss && tercom && dsmac) return "INS/GNSS/TERCOM/DSMAC" + suffix;
            if (ins && gnss && tercom && iir) return "INS/GNSS/TERCOM/IIR" + suffix;
            if (ins && tercom && dsmac) return "INS/TERCOM/DSMAC";
            if (ins && gnss && iir) return "INS/GNSS/IIR" + suffix;
            if (ins && tercom) return "INS/TERCOM";
            if (ins && gnss) return "INS/GNSS" + suffix;
            return "INS";
        }
    }

    public struct LandAttackNavExternalOverride
    {
        public bool? HasGnss;
        public bool? HasTercom;
        public bool? HasDsmac;
        public bool? HasTerminalIir;
        public GnssAntiJamTier? GnssAntiJamTier;
        public float? ImuDriftMetersPerSec;
        public float? NominalCepMeters;

        public bool HasValues =>
            HasGnss.HasValue || HasTercom.HasValue || HasDsmac.HasValue || HasTerminalIir.HasValue
            || GnssAntiJamTier.HasValue || ImuDriftMetersPerSec.HasValue || NominalCepMeters.HasValue;

        public void Overlay(in LandAttackNavExternalOverride other)
        {
            HasGnss = other.HasGnss ?? HasGnss;
            HasTercom = other.HasTercom ?? HasTercom;
            HasDsmac = other.HasDsmac ?? HasDsmac;
            HasTerminalIir = other.HasTerminalIir ?? HasTerminalIir;
            GnssAntiJamTier = other.GnssAntiJamTier ?? GnssAntiJamTier;
            ImuDriftMetersPerSec = other.ImuDriftMetersPerSec ?? ImuDriftMetersPerSec;
            NominalCepMeters = other.NominalCepMeters ?? NominalCepMeters;
        }
    }

    /// <summary>
    /// Classifies land-attack cruise missiles and GNSS/INS precision munitions into
    /// historically accurate navigation suites (INS, GNSS, TERCOM, DSMAC, Terminal IIR).
    /// </summary>
    public sealed class LandAttackNavClassifier
    {
        private static readonly string[] ExcludedPatterns =
        {
            "fr_as11", "fr_as12", "gre_as11", "gre_as12", "ss12", "milan", "hj-73",
            "usa_bgm-71", "bgm_71", "wp_at-", "usn_agm-12b", "wp_as-7",
            "9m113", "9m114", "9m117", "9m119", "9m14",
            "rim-", "rim_", "sa-n-", "sa_n_", "sa-11", "sa-10", "sa_20", "sa_21",
            "seadart", "seacat", "hq-", "hq15", "hq16", "48n6", "9m311", "9m317",
            "mm-38", "am-39", "sm-39",
            "rgm-84a", "rgm-84b", "rgm-84c", "rgm-84d",
            "agm-84a", "agm-84b", "agm-84c", "agm-84d",
            "ugm-84a", "ugm-84b", "ugm-84c", "ugm-84d",
            "rgm-109b", "rgm_109b", "ugm-109b", "ugm_109b", "agm-109b", "agm_109b",
            "sea_skua", "penguin", "gabriel", "otomat", "asm-1",
            "ss-n-22", "ss-n-19", "ss-n-12", "ss-n-2", "ss-n-3", "ss-n-7", "ss-n-9",
            "hy-1", "hy-2", "hy-3", "hy-4", "sy-1"
        };

        private readonly Dictionary<string, LandAttackNavExternalOverride> _external =
            new Dictionary<string, LandAttackNavExternalOverride>(StringComparer.OrdinalIgnoreCase);

        public int ExternalCount => _external.Count;

        public void Clear() => _external.Clear();

        public void ResetExternalEntries() => _external.Clear();

        public bool SetExternalOverride(string id, in LandAttackNavExternalOverride ov, bool allowOverrides)
        {
            if (string.IsNullOrWhiteSpace(id) || !ov.HasValues)
                return false;

            if (_external.ContainsKey(id) && !allowOverrides)
                return false;

            _external.TryGetValue(id, out var current);
            current.Overlay(in ov);
            _external[id] = current;
            return true;
        }

        public bool HasBuiltInMatch(string? ammoId)
        {
            return ClassifyBuiltIn(ammoId, false, false, false, 0, 0f, false, false, false, false).IsLandAttackNavCapable;
        }

        public LandAttackNavProfile Classify(
            string? ammoId,
            bool isGuidanceNone,
            bool terrainFollowFlight,
            bool hasLandAttackCapability,
            int iocYear,
            float maxLaunchRangeNm,
            bool isAaw = false,
            bool isRadioCommand = false,
            bool isAntiRadiation = false,
            bool isProjectile = false)
        {
            LandAttackNavProfile profile = ClassifyBuiltIn(
                ammoId, isGuidanceNone, terrainFollowFlight, hasLandAttackCapability, iocYear, maxLaunchRangeNm,
                isAaw, isRadioCommand, isAntiRadiation, isProjectile);

            if (!string.IsNullOrEmpty(ammoId) && _external.TryGetValue(ammoId!, out var ov))
                profile = ApplyOverride(in profile, in ov);

            return profile;
        }

        private static LandAttackNavProfile ApplyOverride(in LandAttackNavProfile baseProf, in LandAttackNavExternalOverride ov)
        {
            LandAttackNavModes modes = baseProf.Modes == LandAttackNavModes.None
                ? LandAttackNavModes.Ins
                : baseProf.Modes;

            if (ov.HasGnss.HasValue)
                modes = ov.HasGnss.Value ? (modes | LandAttackNavModes.Gnss) : (modes & ~LandAttackNavModes.Gnss);
            if (ov.HasTercom.HasValue)
                modes = ov.HasTercom.Value ? (modes | LandAttackNavModes.Tercom) : (modes & ~LandAttackNavModes.Tercom);
            if (ov.HasDsmac.HasValue)
                modes = ov.HasDsmac.Value ? (modes | LandAttackNavModes.Dsmac) : (modes & ~LandAttackNavModes.Dsmac);
            if (ov.HasTerminalIir.HasValue)
                modes = ov.HasTerminalIir.Value ? (modes | LandAttackNavModes.TerminalIir) : (modes & ~LandAttackNavModes.TerminalIir);

            GnssAntiJamTier tier = ov.GnssAntiJamTier ?? baseProf.GnssTier;
            if ((modes & LandAttackNavModes.Gnss) == 0)
                tier = GnssAntiJamTier.None;
            else if (tier == GnssAntiJamTier.None)
                tier = GnssAntiJamTier.EarlyMilitaryOrCommercial;

            float imu = ov.ImuDriftMetersPerSec ?? (baseProf.ImuDriftMetersPerSec > 0f ? baseProf.ImuDriftMetersPerSec : 0.65f);
            float nomCep = ov.NominalCepMeters ?? (baseProf.NominalCepMeters > 0f ? baseProf.NominalCepMeters : 10f);
            float tercomCep = baseProf.TercomCepMeters > 0f ? baseProf.TercomCepMeters : 35f;
            float dsmacCep = baseProf.DsmacCepMeters > 0f ? baseProf.DsmacCepMeters : 8f;
            float maxDrift = baseProf.MaxDriftMeters > 0f ? baseProf.MaxDriftMeters : 550f;

            return new LandAttackNavProfile(modes, tier, imu, nomCep, tercomCep, dsmacCep, maxDrift);
        }

        private static LandAttackNavProfile ClassifyBuiltIn(
            string? ammoId,
            bool isGuidanceNone,
            bool terrainFollowFlight,
            bool hasLandAttackCapability,
            int iocYear,
            float maxLaunchRangeNm,
            bool isAaw,
            bool isRadioCommand,
            bool isAntiRadiation,
            bool isProjectile)
        {
            if (isAaw || isRadioCommand || isAntiRadiation || isProjectile || string.IsNullOrEmpty(ammoId))
                return LandAttackNavProfile.None;

            string id = ammoId!;

            // Strict exclusions: ATGMs, SAMs, ARMs, and pure ASuW missiles.
            if (ContainsAny(id, ExcludedPatterns) || Contains(id, "sead"))
                return LandAttackNavProfile.None;

            // Tomahawk family — order most-specific first (Block IV/V -> Block III -> Block II).
            if (Contains(id, "109e") || Contains(id, "109m") || Contains(id, "tlam"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.Tercom | LandAttackNavModes.Dsmac,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.40f, 7f, 30f, 6f, 550f);
            }
            if (Contains(id, "109c3"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.Tercom | LandAttackNavModes.Dsmac,
                    GnssAntiJamTier.EarlyMilitaryOrCommercial,
                    0.45f, 10f, 35f, 8f, 550f);
            }
            if (Contains(id, "rgm-109c") || Contains(id, "ugm-109c") || Contains(id, "rgm_109c") || Contains(id, "ugm_109c"))
            {
                // Historically TLAM-C Block II had NO GPS (INS + TERCOM + DSMAC only).
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Tercom | LandAttackNavModes.Dsmac,
                    GnssAntiJamTier.None,
                    0.45f, 10f, 35f, 8f, 550f);
            }

            // CALCM (historically GPS + INS only; TERCOM removed in conversion).
            if (Contains(id, "agm-86c") || Contains(id, "agm_86c") || Contains(id, "calcm"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss,
                    GnssAntiJamTier.EarlyMilitaryOrCommercial,
                    0.85f, 12f, 0f, 0f, 650f);
            }

            // Kh-101 / Kh-555 / Kalibr 3M-14 / CJ-10 / SSM-750K / YJ-18C / YJ-18B sub.
            if (Contains(id, "kh-101") || Contains(id, "kh101")
                || Contains(id, "kh-555") || Contains(id, "kh555")
                || Contains(id, "3m14") || Contains(id, "3m-14")
                || Contains(id, "ss_n_30") || Contains(id, "ss-n-30")
                || Contains(id, "kalibr")
                || Contains(id, "cj_10") || Contains(id, "cj-10") || Contains(id, "cj10") || Contains(id, "dh-10")
                || Contains(id, "ssm-750k") || Contains(id, "yj-18c") || Contains(id, "yj-18_sub"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.Tercom | LandAttackNavModes.Dsmac,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.45f, 8f, 32f, 7f, 550f);
            }

            // Kh-55 / RK-55 / SS-N-21 / AS-15 (must come after kh-555).
            if (Contains(id, "kh-55") || Contains(id, "kh55")
                || Contains(id, "rk-55") || Contains(id, "ss-n-21") || Contains(id, "as-15"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Tercom,
                    GnssAntiJamTier.None,
                    0.55f, 35f, 35f, 0f, 600f);
            }

            // SCALP-EG / Storm Shadow / TAURUS KEPD-350 / MdCN.
            if (Contains(id, "scalp") || Contains(id, "storm_shadow")
                || Contains(id, "kepd") || Contains(id, "taurus") || Contains(id, "mdcn"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.Tercom | LandAttackNavModes.TerminalIir,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.40f, 7f, 30f, 0f, 500f);
            }

            // JASSM / JSOW-C / SLAM-ER.
            if (Contains(id, "agm-158a") || Contains(id, "agm-158b") || Contains(id, "jassm")
                || Contains(id, "agm-154c") || Contains(id, "agm-84k") || Contains(id, "agm_84k")
                || Contains(id, "slam"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.TerminalIir,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.45f, 8f, 0f, 0f, 500f);
            }

            // SDB / StormBreaker / AASM Hammer / PrSM / ATACMS.
            if (Contains(id, "gbu-53") || Contains(id, "sbu-54"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.TerminalIir,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.55f, 6f, 0f, 0f, 450f);
            }
            if (Contains(id, "gbu-39") || Contains(id, "prsm") || Contains(id, "atacms"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.65f, 6f, 0f, 0f, 450f);
            }

            // JDAM-LR / Harpoon Block II land-attack mode.
            if (Contains(id, "gbu-75") || Contains(id, "rgm-84l") || Contains(id, "agm-84l") || Contains(id, "agm84l"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss,
                    GnssAntiJamTier.ModernCrpaMCode,
                    0.60f, 8f, 0f, 0f, 500f);
            }

            // EO/TV stand-off land-attack missiles (yield to active TV seeker lock).
            if (Contains(id, "kd-63") || Contains(id, "kd-88") || Contains(id, "popeye"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.TerminalIir,
                    GnssAntiJamTier.EarlyMilitaryOrCommercial,
                    0.65f, 10f, 0f, 0f, 500f);
            }

            // JDAM / JSOW-A.
            if (Contains(id, "gbu-31") || Contains(id, "gbu-32") || Contains(id, "gbu-38")
                || Contains(id, "jdam") || Contains(id, "agm-154a") || Contains(id, "b-2_jsow"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss,
                    GnssAntiJamTier.EarlyMilitaryOrCommercial,
                    0.90f, 10f, 0f, 0f, 500f);
            }

            // Shahed-136 / Geran.
            if (Contains(id, "shahed_136") || Contains(id, "geran"))
            {
                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Gnss,
                    GnssAntiJamTier.EarlyMilitaryOrCommercial,
                    2.20f, 15f, 0f, 0f, 1200f);
            }

            // Generic fallback strictly for long-range terrain-following GuidanceType.None land-attack missiles.
            if (isGuidanceNone && terrainFollowFlight && hasLandAttackCapability && maxLaunchRangeNm >= 25f)
            {
                if (iocYear >= 1995)
                {
                    return new LandAttackNavProfile(
                        LandAttackNavModes.Ins | LandAttackNavModes.Gnss | LandAttackNavModes.Tercom | LandAttackNavModes.Dsmac,
                        GnssAntiJamTier.ModernCrpaMCode,
                        0.45f, 8f, 32f, 7f, 550f);
                }

                return new LandAttackNavProfile(
                    LandAttackNavModes.Ins | LandAttackNavModes.Tercom | LandAttackNavModes.Dsmac,
                    GnssAntiJamTier.None,
                    0.50f, 10f, 35f, 8f, 550f);
            }

            return LandAttackNavProfile.None;
        }

        private static bool Contains(string haystack, string needle) =>
            haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool ContainsAny(string haystack, string[] needles)
        {
            for (int i = 0; i < needles.Length; i++)
            {
                if (haystack.IndexOf(needles[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }
    }
}
