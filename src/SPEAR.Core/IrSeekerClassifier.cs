using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SPEAR.Core
{
    /// <summary>
    /// Classifies vanilla and Workshop IR/IIR seekers from 03_IR_IIR_Seekers.csv into
    /// calibrated physical profiles, excluding mis-tagged non-thermal weapons (GPS/INS bombs,
    /// ASW rocket boosters, exo-ABM KKVs, MALD decoys, Tomahawk/Kalibr/Kh-101, and ARH missiles).
    /// Zero allocations on cached steady-state lookups.
    /// </summary>
    public sealed class IrSeekerClassifier
    {
        // Verified mis-tagged non-thermal entries (03_IR_IIR_Seekers.csv audit).
        private static readonly HashSet<string> ExcludedNonThermalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // ASW torpedo-carrying boosters
            "jmsdf_type07_vlasroc",
            "jmsdf_ffm_type07_asroc_proxy",
            "usn_rum-139a",
            "usn_rum-139c",
            "usn_rum_139a",
            "usn_rum_139c",
            // Exo/High-Endo ABM & hypersonic/ballistic
            "usn_rim-161b",
            "usn_rim-161c",
            "usn_rim-161d",
            "pla_hq-19",
            "rok_L-sam",
            "usa_prsm",
            "usn_cps",
            "all_tungsten_rod",
            // GPS/INS bombs & decoys
            "dts_agm-154a",
            "dts_b-61",
            "dts_gbu-31",
            "dts_gbu-32",
            "f16_gbu-31",
            "f16_gbu-32",
            "us_gbu-31v3",
            "usn_gbu-31_qcsk",
            "usn_gbu-31v4",
            "usn_gbu-32v2",
            "usn_gbu-38_qcsk",
            "dts_gbu-39",
            "f16_gbu-39",
            "dts_gbu-75",
            "Shahed_136_black",
            "usn_adm-160b",
            "usn_adm-160n",
            "usaf_x-68a",
            "usaf_x-68a_terminal",
            // Tri-mode MMW+IIR+SALH bomb (excluded from flare-only IR spoofing)
            "dts_gbu-53",
            "f16_gbu-53",
            "usn_gbu-53",
            // INS/TERCOM/DSMAC land-attack cruise missiles
            "KH-101",
            "plan_cj_10a",
            "usn_rgm-109e5",
            "usn_rgm-109e5b",
            "usn_rgm_109e",
            "usn_rgm_109e5",
            "usn_rgm_109e_tactical",
            "usn_ugm_109c3",
            "usn_ugm_109e_tactical",
            "wp_ss_n_30a",
            // Workshop ARH missiles mis-tagged as IR
            "swe_rbs15_mk4",
            "plan_yj-83a",
            "plan_yj83a"
        };

        private readonly Dictionary<string, IrSeekerCatalogRow> _rows =
            new Dictionary<string, IrSeekerCatalogRow>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, IrSeekerExternalOverride> _external =
            new Dictionary<string, IrSeekerExternalOverride>(StringComparer.OrdinalIgnoreCase);

        public int BuiltInCount => _rows.Count;
        public int ExternalCount => _external.Count;
        public static int ExcludedIdCount => ExcludedNonThermalIds.Count;

        public void Clear()
        {
            _rows.Clear();
            _external.Clear();
        }

        public void ResetExternalEntries() => _external.Clear();

        public static bool IsExcludedNonThermalId(string? fileName)
        {
            return !string.IsNullOrEmpty(fileName) && ExcludedNonThermalIds.Contains(fileName!);
        }

        public bool SetExternalOverride(string id, in IrSeekerExternalOverride ov, bool allowOverrides)
        {
            if (string.IsNullOrWhiteSpace(id) || !ov.HasValues)
                return false;
            if (_rows.ContainsKey(id) && !allowOverrides)
                return false;
            _external.TryGetValue(id, out var current);
            current.Overlay(in ov);
            _external[id] = current;
            return true;
        }

        public bool TryGetRow(string? fileName, out IrSeekerCatalogRow row)
        {
            if (!string.IsNullOrEmpty(fileName) && _rows.TryGetValue(fileName!, out row))
                return true;
            row = default;
            return false;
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
            int iDisplay = Col("DisplayName");
            int iAaw = Col("IsAawIr");
            int iAsuw = Col("IsAsuwOrLandIir");
            int iRear = Col("IsRearAspectOnly");
            int iGimbal = Col("SeekerGimbalFovDeg");
            int iHasGimbal = Col("HasExplicitGimbalFov");
            int iAntiCm = Col("AntiCountermeasuresBonus");
            int iHasAntiCm = Col("HasExplicitAntiCmBonus");
            int iTargetMem = Col("TargetMemory");
            int iMidCourse = Col("MidCourseCorrection");
            int iInsDrift = Col("InsDriftDegPerMin");
            int iHasInsDrift = Col("HasExplicitInsDrift");

            if (iFile < 0)
                return 0;

            _rows.Clear();
            string? line;
            int loaded = 0;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string[] cells = SplitCsvRow(line);
                if (cells.Length <= iFile)
                    continue;

                string file = cells[iFile].Trim();
                if (file.Length == 0 || _rows.ContainsKey(file))
                    continue;

                bool hasGimbal = ReadBool(cells, iHasGimbal);
                float gimbalDeg = ReadFloat(cells, iGimbal, 0f);
                bool hasAntiCm = ReadBool(cells, iHasAntiCm);
                float antiCm = ReadFloat(cells, iAntiCm, 1f);
                bool hasInsDrift = ReadBool(cells, iHasInsDrift);
                float insDrift = ReadFloat(cells, iInsDrift, 0f);
                string midCourse = iMidCourse >= 0 && iMidCourse < cells.Length ? cells[iMidCourse].Trim() : string.Empty;
                bool hasMidCourse = !string.IsNullOrEmpty(midCourse) &&
                    !string.Equals(midCourse, "None", StringComparison.OrdinalIgnoreCase);

                _rows[file] = new IrSeekerCatalogRow
                {
                    FileName = file,
                    DisplayName = iDisplay >= 0 && iDisplay < cells.Length ? cells[iDisplay].Trim() : string.Empty,
                    IsAawIr = ReadBool(cells, iAaw),
                    IsAsuwOrLandIir = ReadBool(cells, iAsuw),
                    IsRearAspectOnly = ReadBool(cells, iRear),
                    HasExplicitGimbalFov = hasGimbal,
                    SeekerGimbalFovDeg = gimbalDeg,
                    HasExplicitAntiCmBonus = hasAntiCm,
                    AntiCmBonus = antiCm,
                    TargetMemory = ReadBool(cells, iTargetMem),
                    HasMidCourse = hasMidCourse,
                    HasExplicitInsDrift = hasInsDrift,
                    InsDriftDegPerMin = insDrift
                };
                loaded++;
            }

            return loaded;
        }

        public IrSeekerProfile Classify(
            string? fileName,
            string? displayName = null,
            bool isAaw = true,
            bool isAsuwOrLand = false,
            bool isRearAspectOnly = false,
            bool hasExplicitGimbalFov = false,
            float rawGimbalFovDeg = 0f,
            bool hasExplicitAntiCmBonus = true,
            float rawAntiCmBonus = 0.5f,
            bool hasTargetMemory = false,
            bool hasMidCourse = false,
            bool hasExplicitInsDrift = false,
            float insDriftDegPerMin = 0f)
        {
            string file = fileName ?? string.Empty;
            string disp = displayName ?? string.Empty;
            SeekerDataProvenance profileProv = SeekerDataProvenance.Fallback;

            if (!string.IsNullOrEmpty(file) && _rows.TryGetValue(file, out IrSeekerCatalogRow row))
            {
                profileProv = SeekerDataProvenance.Cited;
                if (string.IsNullOrEmpty(disp)) disp = row.DisplayName;
                isAaw = row.IsAawIr;
                isAsuwOrLand = row.IsAsuwOrLandIir;
                isRearAspectOnly = isRearAspectOnly || row.IsRearAspectOnly;
                if (!hasExplicitGimbalFov && row.HasExplicitGimbalFov)
                {
                    hasExplicitGimbalFov = true;
                    rawGimbalFovDeg = row.SeekerGimbalFovDeg;
                }
                if (!hasExplicitInsDrift && row.HasExplicitInsDrift)
                {
                    hasExplicitInsDrift = true;
                    insDriftDegPerMin = row.InsDriftDegPerMin;
                }
                hasTargetMemory = hasTargetMemory || row.TargetMemory;
                hasMidCourse = hasMidCourse || row.HasMidCourse;
            }

            IrSeekerProfile resolved;
            if (IsExcludedNonThermalId(file))
            {
                resolved = BuildExcludedProfile(profileProv);
            }
            else
            {
                resolved = BuildProfile(
                    file,
                    disp,
                    isAaw,
                    isAsuwOrLand,
                    isRearAspectOnly,
                    hasExplicitGimbalFov,
                    rawGimbalFovDeg,
                    hasExplicitAntiCmBonus,
                    rawAntiCmBonus,
                    hasTargetMemory,
                    hasMidCourse,
                    hasExplicitInsDrift,
                    insDriftDegPerMin,
                    profileProv);
            }

            if (!string.IsNullOrEmpty(file) && _external.TryGetValue(file, out IrSeekerExternalOverride ext))
            {
                resolved = ApplyExternalOverride(in resolved, in ext);
            }

            return resolved;
        }

        public static float ClampGimbalHalfDeg(float rawFullFovDeg, float fallbackHalfDeg)
        {
            if (rawFullFovDeg <= 0.1f || float.IsNaN(rawFullFovDeg) || float.IsInfinity(rawFullFovDeg))
                return fallbackHalfDeg;

            // Divide full gimbal cone by 2 for half-angle and clamp Workshop typos (e.g. dts_aim-9x 300° -> 90°).
            float half = rawFullFovDeg * 0.5f;
            return Math.Clamp(half, 5f, 90f);
        }

        public static float GetMissingAntiCmBaseline(IrSeekerGeneration generation) => generation switch
        {
            IrSeekerGeneration.RearAspectUncooled => 0.00f,
            IrSeekerGeneration.RearAspectCooled => 0.05f,
            IrSeekerGeneration.AllAspectCooledMwir => 0.25f,
            IrSeekerGeneration.DualBandIir => 0.70f,
            IrSeekerGeneration.ThermalContrastAsuw => 0.20f,
            IrSeekerGeneration.ImagingIirAsuwLand => 0.75f,
            _ => 0.25f
        };

        private static IrSeekerProfile BuildExcludedProfile(SeekerDataProvenance prov)
        {
            return new IrSeekerProfile(
                generation: IrSeekerGeneration.ImagingIirAsuwLand,
                role: IrSeekerRole.ExcludedNonThermal,
                ccmTier: IrFlareCcmTier.None,
                mwirWeight: 0f,
                lwirWeight: 0f,
                backgroundRejection: 1f,
                hotCapMultiplier: 1f,
                slewRateDegPerSec: 0f,
                effectiveGimbalHalfDeg: 45f,
                trackIfovHalfDeg: 0f,
                twoColorRatioReject: 1f,
                riseTimeReject: 1f,
                kinematicReject: 1f,
                sunCaptureConeDeg: 0f,
                sunDwellSeconds: 0f,
                sunResistanceFactor: 1f,
                missingAntiCmBaseline: 0f,
                dircmResist: 1f,
                flareResist: 1f,
                hasPassiveRfMode: false,
                hasInsLoalMemory: false,
                insDriftDegPerMin: 0f,
                gimbalProvenance: prov,
                profileProvenance: prov);
        }

        private static IrSeekerProfile BuildProfile(
            string file,
            string disp,
            bool isAaw,
            bool isAsuwOrLand,
            bool isRearAspectOnly,
            bool hasExplicitGimbalFov,
            float rawGimbalFovDeg,
            bool hasExplicitAntiCmBonus,
            float rawAntiCmBonus,
            bool hasTargetMemory,
            bool hasMidCourse,
            bool hasExplicitInsDrift,
            float insDriftDegPerMin,
            SeekerDataProvenance profileProv)
        {
            bool isLrasm = MatchesAny(file, disp, "lrasm", "agm-158c");
            bool isPassiveRfSam = MatchesAny(file, disp, "rim-116", "rim_116", "hq-10", "hq10", "hhq-10", "fl-3000");

            // Dual-mode AAW + ASuW check
            bool isDualSurface = isAaw && isAsuwOrLand;

            // Surface/Land ASuW or Land IIR (including wp_ss-n-14b anti-ship IR gondola!)
            if (!isAaw && isAsuwOrLand)
            {
                bool isThermalContrastOnly = MatchesAny(file, disp,
                    "penguin", "p-15", "ss-n-2", "ss-n-14", "ss_n_14", "styx", "termite", "rastrub", "urk-5", "silex");

                if (isThermalContrastOnly)
                {
                    float defaultGimbal = 22f;
                    float gimbal = hasExplicitGimbalFov ? ClampGimbalHalfDeg(rawGimbalFovDeg, defaultGimbal) : defaultGimbal;
                    return new IrSeekerProfile(
                        generation: IrSeekerGeneration.ThermalContrastAsuw,
                        role: IrSeekerRole.AntiShipIir,
                        ccmTier: IrFlareCcmTier.BasicSlope,
                        mwirWeight: 0.45f,
                        lwirWeight: 0.55f,
                        backgroundRejection: 0.45f,
                        hotCapMultiplier: 1.50f,
                        slewRateDegPerSec: 25f,
                        effectiveGimbalHalfDeg: gimbal,
                        trackIfovHalfDeg: 2.0f,
                        twoColorRatioReject: 0.25f,
                        riseTimeReject: 0.20f,
                        kinematicReject: 0.15f,
                        sunCaptureConeDeg: 0f,
                        sunDwellSeconds: 0f,
                        sunResistanceFactor: 1.0f,
                        missingAntiCmBaseline: GetMissingAntiCmBaseline(IrSeekerGeneration.ThermalContrastAsuw),
                        dircmResist: 1.0f,
                        flareResist: 1.0f,
                        hasPassiveRfMode: false,
                        hasInsLoalMemory: hasTargetMemory || hasMidCourse,
                        insDriftDegPerMin: hasExplicitInsDrift ? Math.Clamp(insDriftDegPerMin, 0f, 5f) : 0.05f,
                        gimbalProvenance: hasExplicitGimbalFov ? SeekerDataProvenance.Ini : profileProv,
                        profileProvenance: profileProv);
                }

                bool isLandPrimary = MatchesAny(file, disp,
                    "jassm", "agm-158a", "agm-158b", "scalp", "kepd", "storm_shadow", "black_shaheen",
                    "som-j", "kd-63", "kd-88", "jsow", "agm-154c", "gbu-15", "sbu-54", "spice-");
                IrSeekerRole surfRole = isLrasm
                    ? IrSeekerRole.DualPassiveRfIir
                    : (isLandPrimary ? IrSeekerRole.LandIirTerminal : IrSeekerRole.AntiShipIir);
                float iirGimbal = hasExplicitGimbalFov ? ClampGimbalHalfDeg(rawGimbalFovDeg, 45f) : 45f;

                return new IrSeekerProfile(
                    generation: IrSeekerGeneration.ImagingIirAsuwLand,
                    role: surfRole,
                    ccmTier: IrFlareCcmTier.ImagingFpa,
                    mwirWeight: 0.30f,
                    lwirWeight: 0.70f,
                    backgroundRejection: 0.85f,
                    hotCapMultiplier: 1.75f,
                    slewRateDegPerSec: 45f,
                    effectiveGimbalHalfDeg: iirGimbal,
                    trackIfovHalfDeg: 1.0f,
                    twoColorRatioReject: 0.90f,
                    riseTimeReject: 0.88f,
                    kinematicReject: 0.82f,
                    sunCaptureConeDeg: 0f,
                    sunDwellSeconds: 0f,
                    sunResistanceFactor: 1.0f,
                    missingAntiCmBaseline: GetMissingAntiCmBaseline(IrSeekerGeneration.ImagingIirAsuwLand),
                    dircmResist: 1.0f,
                    flareResist: 1.0f,
                    hasPassiveRfMode: isLrasm,
                    hasInsLoalMemory: true,
                    insDriftDegPerMin: hasExplicitInsDrift ? Math.Clamp(insDriftDegPerMin, 0f, 5f) : 0.02f,
                    gimbalProvenance: hasExplicitGimbalFov ? SeekerDataProvenance.Ini : profileProv,
                    profileProvenance: profileProv);
            }

            // Air-to-Air / Dual AAW IR seekers
            IrSeekerRole aawRole = isPassiveRfSam
                ? IrSeekerRole.DualPassiveRfIir
                : (isDualSurface ? IrSeekerRole.DualAirSurface : IrSeekerRole.AirToAir);

            bool hasLoalIns = hasTargetMemory || hasMidCourse ||
                MatchesAny(file, disp, "mica-ir", "mica_ir", "mica-ng", "iris-t_sl", "iris-t-sl", "r-27et", "r-27t", "aa-10");

            // Gen 4/5 Imaging IR (Dual-band FPA)
            if (isPassiveRfSam
                || MatchesAny(file, disp,
                    "aim-9x", "aim9x", "aim_9x", "iris-t", "irist", "aim-132", "asraam",
                    "python-5", "python5", "python-4", "python4", "pl-10", "pl10",
                    "mica-ir", "mica_ir", "mica-ng", "9m100", "aam-5", "type_04", "type04"))
            {
                float gimbal = hasExplicitGimbalFov ? ClampGimbalHalfDeg(rawGimbalFovDeg, 90f) : 90f;
                return new IrSeekerProfile(
                    generation: IrSeekerGeneration.DualBandIir,
                    role: aawRole,
                    ccmTier: IrFlareCcmTier.ImagingFpa,
                    mwirWeight: 0.55f,
                    lwirWeight: 0.45f,
                    backgroundRejection: 0.88f,
                    hotCapMultiplier: 1.85f,
                    slewRateDegPerSec: 65f,
                    effectiveGimbalHalfDeg: gimbal,
                    trackIfovHalfDeg: 0.75f,
                    twoColorRatioReject: 0.88f,
                    riseTimeReject: 0.85f,
                    kinematicReject: 0.85f,
                    sunCaptureConeDeg: 0f,
                    sunDwellSeconds: 0f,
                    sunResistanceFactor: 1.0f,
                    missingAntiCmBaseline: GetMissingAntiCmBaseline(IrSeekerGeneration.DualBandIir),
                    dircmResist: 1.0f,
                    flareResist: 1.0f,
                    hasPassiveRfMode: isPassiveRfSam,
                    hasInsLoalMemory: hasLoalIns,
                    insDriftDegPerMin: hasExplicitInsDrift ? Math.Clamp(insDriftDegPerMin, 0f, 5f) : (hasLoalIns ? 0.03f : 0f),
                    gimbalProvenance: hasExplicitGimbalFov ? SeekerDataProvenance.Ini : profileProv,
                    profileProvenance: profileProv);
            }

            // Gen 1 Rear-Aspect Uncooled (PbS SWIR/MWIR spinning reticle)
            bool isGen1 = MatchesAny(file, disp,
                "aim-9b", "aim9b", "aim_9b", "pl-2", "pl2", "r-3s", "r3s", "aa-2", "k-13",
                "firestreak", "9m32", "sa-7", "strela-2", "strela_2", "red_eye", "redeye", "fim-43",
                "r-60_early", "shafrir-1", "shafrir1", "r.530_ir");
            if (isGen1)
            {
                float gimbal = hasExplicitGimbalFov ? ClampGimbalHalfDeg(rawGimbalFovDeg, 25f) : 25f;
                return new IrSeekerProfile(
                    generation: IrSeekerGeneration.RearAspectUncooled,
                    role: aawRole,
                    ccmTier: IrFlareCcmTier.None,
                    mwirWeight: 0.95f,
                    lwirWeight: 0.05f,
                    backgroundRejection: 0.12f,
                    hotCapMultiplier: 1.60f,
                    slewRateDegPerSec: 12f,
                    effectiveGimbalHalfDeg: gimbal,
                    trackIfovHalfDeg: 2.5f,
                    twoColorRatioReject: 0.00f,
                    riseTimeReject: 0.00f,
                    kinematicReject: 0.00f,
                    sunCaptureConeDeg: 20.0f,
                    sunDwellSeconds: 0.25f,
                    sunResistanceFactor: 0.00f,
                    missingAntiCmBaseline: GetMissingAntiCmBaseline(IrSeekerGeneration.RearAspectUncooled),
                    dircmResist: 1.0f,
                    flareResist: 1.0f,
                    hasPassiveRfMode: false,
                    hasInsLoalMemory: hasLoalIns,
                    insDriftDegPerMin: 0f,
                    gimbalProvenance: hasExplicitGimbalFov ? SeekerDataProvenance.Ini : profileProv,
                    profileProvenance: profileProv);
            }

            // Gen 2 Rear-Aspect Cooled MWIR
            if (isRearAspectOnly || MatchesAny(file, disp,
                "aim-9d", "aim-9e", "aim-9g", "aim-9h", "aim-9j", "aim-9p", "aim-9n",
                "r-13m", "r13m", "r-60", "r60", "aa-8", "r-550_magic_1", "magic-1", "magic1",
                "pl-5b", "pl-5c", "pl5", "mim-72a", "chaparral", "red_top", "redtop",
                "9m36", "sa-14", "strela-3", "9m31", "sa-9", "shafrir-2", "shafrir2", "r.550"))
            {
                float gimbal = hasExplicitGimbalFov ? ClampGimbalHalfDeg(rawGimbalFovDeg, 40f) : 40f;
                return new IrSeekerProfile(
                    generation: IrSeekerGeneration.RearAspectCooled,
                    role: aawRole,
                    ccmTier: IrFlareCcmTier.BasicSlope,
                    mwirWeight: 0.85f,
                    lwirWeight: 0.15f,
                    backgroundRejection: 0.25f,
                    hotCapMultiplier: 1.70f,
                    slewRateDegPerSec: 20f,
                    effectiveGimbalHalfDeg: gimbal,
                    trackIfovHalfDeg: 2.0f,
                    twoColorRatioReject: 0.10f,
                    riseTimeReject: 0.08f,
                    kinematicReject: 0.05f,
                    sunCaptureConeDeg: 14.0f,
                    sunDwellSeconds: 0.35f,
                    sunResistanceFactor: 0.20f,
                    missingAntiCmBaseline: GetMissingAntiCmBaseline(IrSeekerGeneration.RearAspectCooled),
                    dircmResist: 1.0f,
                    flareResist: 1.0f,
                    hasPassiveRfMode: false,
                    hasInsLoalMemory: hasLoalIns,
                    insDriftDegPerMin: 0f,
                    gimbalProvenance: hasExplicitGimbalFov ? SeekerDataProvenance.Ini : profileProv,
                    profileProvenance: profileProv);
            }

            // Gen 3 All-Aspect Cooled MWIR + two-color/rosette IRCCM (AIM-9L/M, R-73, R-27T/ET, PL-8, Mistral, Stinger)
            bool isR73Class = MatchesAny(file, disp, "r-73", "r73", "r-74", "aa-11");
            bool isAim9mClass = (hasExplicitAntiCmBonus && rawAntiCmBonus >= 0.45f) ||
                MatchesAny(file, disp,
                    "aim-9m", "aim9m", "r-73", "r73", "aa-11", "r-27t", "r-27et", "aa-10",
                    "pl-8", "pl8", "python-3", "python3", "aam-3", "magic_2", "magic-2", "magic2",
                    "stinger", "fim-92", "mistral", "igla", "9k38", "9m39", "sa-18", "sa-16", "sa-24", "verba");
            float defaultGen3Gimbal = isR73Class ? 60f : 45f;
            float gen3Gimbal = hasExplicitGimbalFov ? ClampGimbalHalfDeg(rawGimbalFovDeg, defaultGen3Gimbal) : defaultGen3Gimbal;
            float sunCone = isAim9mClass ? 3.5f : 7.0f;

            return new IrSeekerProfile(
                generation: IrSeekerGeneration.AllAspectCooledMwir,
                role: aawRole,
                ccmTier: IrFlareCcmTier.TwoColorRosette,
                mwirWeight: 0.72f,
                lwirWeight: 0.28f,
                backgroundRejection: isAim9mClass ? 0.62f : 0.50f,
                hotCapMultiplier: 1.85f,
                slewRateDegPerSec: isR73Class ? 45f : 38f,
                effectiveGimbalHalfDeg: gen3Gimbal,
                trackIfovHalfDeg: isR73Class ? 1.0f : 1.5f,
                twoColorRatioReject: isAim9mClass ? 0.58f : 0.42f,
                riseTimeReject: isAim9mClass ? 0.48f : 0.35f,
                kinematicReject: isAim9mClass ? 0.50f : 0.32f,
                sunCaptureConeDeg: sunCone,
                sunDwellSeconds: isAim9mClass ? 0.70f : 0.50f,
                sunResistanceFactor: isAim9mClass ? 0.75f : 0.45f,
                missingAntiCmBaseline: GetMissingAntiCmBaseline(IrSeekerGeneration.AllAspectCooledMwir),
                dircmResist: 1.0f,
                flareResist: 1.0f,
                hasPassiveRfMode: false,
                hasInsLoalMemory: hasLoalIns,
                insDriftDegPerMin: hasExplicitInsDrift ? Math.Clamp(insDriftDegPerMin, 0f, 5f) : (hasLoalIns ? 0.05f : 0f),
                gimbalProvenance: hasExplicitGimbalFov ? SeekerDataProvenance.Ini : profileProv,
                profileProvenance: profileProv);
        }

        private static IrSeekerProfile ApplyExternalOverride(in IrSeekerProfile baseProf, in IrSeekerExternalOverride ext)
        {
            return new IrSeekerProfile(
                generation: ext.Generation ?? baseProf.Generation,
                role: ext.Role ?? baseProf.Role,
                ccmTier: baseProf.CcmTier,
                mwirWeight: baseProf.MwirWeight,
                lwirWeight: baseProf.LwirWeight,
                backgroundRejection: baseProf.BackgroundRejection,
                hotCapMultiplier: baseProf.HotCapMultiplier,
                slewRateDegPerSec: ext.SlewRateDegPerSec ?? baseProf.SlewRateDegPerSec,
                effectiveGimbalHalfDeg: ext.GimbalHalfDeg ?? baseProf.EffectiveGimbalHalfDeg,
                trackIfovHalfDeg: ext.TrackIfovHalfDeg ?? baseProf.TrackIfovHalfDeg,
                twoColorRatioReject: ext.TwoColorRatioReject ?? baseProf.TwoColorRatioReject,
                riseTimeReject: ext.RiseTimeReject ?? baseProf.RiseTimeReject,
                kinematicReject: ext.KinematicReject ?? baseProf.KinematicReject,
                sunCaptureConeDeg: ext.SunCaptureConeDeg ?? baseProf.SunCaptureConeDeg,
                sunDwellSeconds: baseProf.SunDwellSeconds,
                sunResistanceFactor: baseProf.SunResistanceFactor,
                missingAntiCmBaseline: baseProf.MissingAntiCmBaseline,
                dircmResist: ext.DircmResist ?? baseProf.DircmResist,
                flareResist: ext.FlareResist ?? baseProf.FlareResist,
                hasPassiveRfMode: baseProf.HasPassiveRfMode,
                hasInsLoalMemory: baseProf.HasInsLoalMemory,
                insDriftDegPerMin: baseProf.InsDriftDegPerMin,
                gimbalProvenance: ext.GimbalHalfDeg.HasValue ? SeekerDataProvenance.External : baseProf.GimbalProvenance,
                profileProvenance: SeekerDataProvenance.External);
        }

        private static bool MatchesAny(string file, string disp, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i];
                if (!string.IsNullOrEmpty(file) && file.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
                if (!string.IsNullOrEmpty(disp) && disp.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static bool ReadBool(string[] cells, int index)
        {
            return index >= 0 && index < cells.Length && bool.TryParse(cells[index].Trim(), out bool v) && v;
        }

        private static float ReadFloat(string[] cells, int index, float fallback)
        {
            if (index >= 0 && index < cells.Length && SeekerExternalProfileParser.TryNumber(cells[index].Trim(), out float v))
                return v;
            return fallback;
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
