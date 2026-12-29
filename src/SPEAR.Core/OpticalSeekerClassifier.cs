using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SPEAR.Core
{
    /// <summary>
    /// Classifies Laser/SALH seekers and laser designator pods from embedded catalogs
    /// with historically verified daylight-only pod overrides and beam-rider identification.
    /// </summary>
    public sealed class OpticalSeekerClassifier
    {
        private readonly Dictionary<string, OpticalSeekerProfile> _laserProfiles =
            new Dictionary<string, OpticalSeekerProfile>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, OpticalSeekerProfile> _tvProfiles =
            new Dictionary<string, OpticalSeekerProfile>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, bool> _designatorCsvNightCapable =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        // Historically verified daylight-only Cold War optical/TV laser designator pods (no thermal/FLIR channel).
        private static readonly HashSet<string> DaylightOnlyDesignatorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AN/AVQ-23",    // USAF/RAF Pave Spike — EO/TV daylight-only pod
            "ATLIS",        // Thomson-CSF ATLIS / ATLIS II — daylight TV/laser pod
            "SU-25_Laser",  // Klen-PS — nose-mounted daylight optical laser rangefinder/designator
            "Kaira-23L"     // Kaira-23K/L — TV/laser targeting pod without FLIR
        };

        // Munitions authored as LaserHoming in Workshop packs that are actually laser beam-riders.
        private static readonly HashSet<string> BeamRiderIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "rn_starstreak",
            "rn_starstreak_air",
            "uk_starstreak"
        };

        public int LaserCount => _laserProfiles.Count;
        public int TvCount => _tvProfiles.Count;
        public int DesignatorCount => _designatorCsvNightCapable.Count;

        public void Clear()
        {
            _laserProfiles.Clear();
            _tvProfiles.Clear();
            _designatorCsvNightCapable.Clear();
        }

        public static bool IsDaylightOnlyPodName(string? sensorName)
        {
            if (string.IsNullOrEmpty(sensorName))
                return false;

            string trimmed = sensorName!.Trim();
            return DaylightOnlyDesignatorIds.Contains(trimmed);
        }

        public bool ResolveLaserPodNightCapable(string? sensorName, bool iniNightCapable)
        {
            if (!iniNightCapable)
                return false;

            if (string.IsNullOrEmpty(sensorName))
                return true;

            if (IsDaylightOnlyPodName(sensorName))
                return false;

            if (_designatorCsvNightCapable.TryGetValue(sensorName!.Trim(), out bool csvNight))
                return csvNight;

            return true;
        }

        public static bool IsBeamRiderAmmoId(string? ammoId)
        {
            if (string.IsNullOrEmpty(ammoId))
                return false;
            return BeamRiderIds.Contains(ammoId!.Trim());
        }

        /// <summary>
        /// Returns true for munitions that strictly require lock-on before launch (LOBL)
        /// on the rail/pylon (e.g., AGM-65E Laser Maverick, AGM-65 TV Mavericks, non-datalink
        /// TV/EO bombs such as KAB-500Kr / KAB-1500Kr / Walleye I / GBU-15).
        /// </summary>
        public static bool IsStrictlyLoblAmmoId(string? ammoId)
        {
            if (string.IsNullOrEmpty(ammoId))
                return false;

            string id = ammoId!.Trim();
            return id.IndexOf("agm-65", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("agm_65", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("agm65", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("maverick", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("kab-500kr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("kab_500kr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("kab-1500kr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("kab_1500kr", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("walleye1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("agm-62a", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   id.IndexOf("gbu-15", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// Classifies whether a LaserHoming weapon is a LOAL-capable laser-guided bomb
        /// (e.g. Paveway I/II/III/IV GBU-10/12/16/24/27/49/54/57, KAB-500L/1500L, GB-250/500/1000).
        /// Strictly LOBL missiles (AGM-65E) and beam-riders always return false.
        /// </summary>
        public bool IsLoalLaserBomb(string? ammoId, bool isBomb)
        {
            if (!isBomb || string.IsNullOrEmpty(ammoId))
                return false;

            string id = ammoId!.Trim();
            if (_laserProfiles.TryGetValue(id, out OpticalSeekerProfile cached))
                return cached.IsLoalCapable;

            return !IsBeamRiderAmmoId(id) && !IsStrictlyLoblAmmoId(id);
        }

        public int LoadLaserSeekersCsv(TextReader reader)
        {
            if (reader == null)
                return 0;

            string? header = reader.ReadLine();
            if (string.IsNullOrEmpty(header))
                return 0;

            string[] cols = header!.Split(',');
            int idxFile = IndexOf(cols, "FileName");
            int idxType = IndexOf(cols, "Type");
            int idxFovWide = IndexOf(cols, "SeekerFovWideDeg");
            int idxGimbal = IndexOf(cols, "SeekerGimbalFovDeg");
            int idxExplicitGimbal = IndexOf(cols, "HasExplicitGimbalFov");
            int idxPassive = IndexOf(cols, "SeekerPassiveRangeNm");
            if (idxFile < 0)
                return 0;

            int loaded = 0;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                string[] parts = line.Split(',');
                if (idxFile >= parts.Length)
                    continue;

                string id = parts[idxFile].Trim();
                if (id.Length == 0)
                    continue;

                string typeStr = GetCol(parts, idxType);
                bool isBomb = typeStr.Equals("Bomb", StringComparison.OrdinalIgnoreCase);
                bool isProjectile = typeStr.Equals("Projectile", StringComparison.OrdinalIgnoreCase);
                bool isBeamRider = IsBeamRiderAmmoId(id);

                float passiveNm = ParseFloat(GetCol(parts, idxPassive), 0f);
                float fallbackNm = ResolveFallbackLaserRangeNm(id, isBomb, isProjectile, passiveNm);

                bool hasExplicitGimbal = GetCol(parts, idxExplicitGimbal).Equals("True", StringComparison.OrdinalIgnoreCase);
                float gimbalDeg = ParseFloat(GetCol(parts, idxGimbal), 0f);
                float fovWideDeg = ParseFloat(GetCol(parts, idxFovWide), 0f);
                float effGimbalHalf;
                string gimbalProv;
                if (hasExplicitGimbal && gimbalDeg > 1f)
                {
                    effGimbalHalf = Math.Clamp(gimbalDeg * 0.5f, 5f, 80f);
                    gimbalProv = "INI";
                }
                else
                {
                    effGimbalHalf = ResolveDefaultLaserGimbalHalfDeg(isBomb, isProjectile, isBeamRider, fovWideDeg);
                    gimbalProv = "Class";
                }

                bool isLoalCapable = isBomb && !isBeamRider && !IsStrictlyLoblAmmoId(id);

                var profile = new OpticalSeekerProfile(
                    id,
                    isBeamRider ? OpticalSeekerClass.LaserBeamRider : OpticalSeekerClass.LaserSalh,
                    nightVisionLevel: 0f,
                    zoom: 1f,
                    effectiveGimbalHalfDeg: effGimbalHalf,
                    gimbalProvenance: gimbalProv,
                    fallbackPassiveRangeNm: fallbackNm,
                    hasSharedSensorLink: false,
                    isBeamRider: isBeamRider,
                    isBomb: isBomb,
                    isProjectile: isProjectile,
                    isLoalCapable: isLoalCapable);

                _laserProfiles[id] = profile;
                loaded++;
            }

            return loaded;
        }

        public int LoadLaserDesignatorsCsv(TextReader reader)
        {
            if (reader == null)
                return 0;

            string? header = reader.ReadLine();
            if (string.IsNullOrEmpty(header))
                return 0;

            string[] cols = header!.Split(',');
            int idxName = IndexOf(cols, "SensorName");
            int idxNight = IndexOf(cols, "NightCapable");
            if (idxName < 0 || idxNight < 0)
                return 0;

            int loaded = 0;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                string[] parts = line.Split(',');
                if (idxName >= parts.Length || idxNight >= parts.Length)
                    continue;

                string name = parts[idxName].Trim();
                if (name.Length == 0)
                    continue;

                bool iniNight = parts[idxNight].Trim().Equals("True", StringComparison.OrdinalIgnoreCase);
                bool effectiveNight = iniNight && !IsDaylightOnlyPodName(name);
                _designatorCsvNightCapable[name] = effectiveNight;
                loaded++;
            }

            return loaded;
        }

        public int LoadTvSeekersCsv(TextReader reader)
        {
            if (reader == null)
                return 0;

            string? header = reader.ReadLine();
            if (string.IsNullOrEmpty(header))
                return 0;

            string[] cols = header!.Split(',');
            int idxFile = IndexOf(cols, "FileName");
            int idxDisplay = IndexOf(cols, "DisplayName");
            int idxType = IndexOf(cols, "Type");
            int idxNvl = IndexOf(cols, "NightVisionLevel");
            int idxZoom = IndexOf(cols, "Zoom");
            int idxFovWide = IndexOf(cols, "SeekerFovWideDeg");
            int idxGimbal = IndexOf(cols, "SeekerGimbalFovDeg");
            int idxExplicitGimbal = IndexOf(cols, "HasExplicitGimbalFov");
            int idxPassive = IndexOf(cols, "SeekerPassiveRangeNm");
            int idxShared = IndexOf(cols, "SharedSensorLink");
            if (idxFile < 0)
                return 0;

            int loaded = 0;
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                string[] parts = line.Split(',');
                if (idxFile >= parts.Length)
                    continue;

                string id = parts[idxFile].Trim();
                if (id.Length == 0)
                    continue;

                string displayName = GetCol(parts, idxDisplay);
                string typeStr = GetCol(parts, idxType);
                bool isBomb = typeStr.Equals("Bomb", StringComparison.OrdinalIgnoreCase);
                bool isProjectile = typeStr.Equals("Projectile", StringComparison.OrdinalIgnoreCase);
                float nvl = ParseFloat(GetCol(parts, idxNvl), 0f);
                float zoom = ParseFloat(GetCol(parts, idxZoom), 1f);
                float passiveNm = ParseFloat(GetCol(parts, idxPassive), 0f);
                bool hasShared = GetCol(parts, idxShared).Equals("True", StringComparison.OrdinalIgnoreCase);
                bool isModernEo = IsModernEoDsmac(id, displayName, nvl, zoom);

                bool hasExplicitGimbal = GetCol(parts, idxExplicitGimbal).Equals("True", StringComparison.OrdinalIgnoreCase);
                float gimbalDeg = ParseFloat(GetCol(parts, idxGimbal), 0f);
                float fovWideDeg = ParseFloat(GetCol(parts, idxFovWide), 0f);
                float effGimbalHalf;
                string gimbalProv;
                if (hasExplicitGimbal && gimbalDeg > 1f)
                {
                    effGimbalHalf = Math.Clamp(gimbalDeg * 0.5f, 5f, 80f);
                    gimbalProv = "INI";
                }
                else
                {
                    effGimbalHalf = ResolveDefaultTvGimbalHalfDeg(isModernEo, isBomb, fovWideDeg);
                    gimbalProv = "Class";
                }

                var profile = new OpticalSeekerProfile(
                    id,
                    isModernEo ? OpticalSeekerClass.ModernEoDsmac : OpticalSeekerClass.EarlyTvContrast,
                    nightVisionLevel: nvl,
                    zoom: zoom > 0f ? zoom : 1f,
                    effectiveGimbalHalfDeg: effGimbalHalf,
                    gimbalProvenance: gimbalProv,
                    fallbackPassiveRangeNm: passiveNm > 0.05f ? passiveNm : 15f,
                    hasSharedSensorLink: hasShared,
                    isBeamRider: false,
                    isBomb: isBomb,
                    isProjectile: isProjectile);

                _tvProfiles[id] = profile;
                loaded++;
            }

            return loaded;
        }

        public OpticalSeekerProfile ResolveTvProfile(
            string? ammoId,
            string? displayName,
            bool isBomb,
            float nightVisionLevel,
            float zoom,
            bool hasSharedSensorLink,
            float rawPassiveRangeNm)
        {
            if (!string.IsNullOrEmpty(ammoId) && _tvProfiles.TryGetValue(ammoId!.Trim(), out OpticalSeekerProfile cached))
                return cached;

            bool isModernEo = IsModernEoDsmac(ammoId, displayName, nightVisionLevel, zoom);
            float effGimbalHalf = ResolveDefaultTvGimbalHalfDeg(isModernEo, isBomb, 0f);

            return new OpticalSeekerProfile(
                ammoId ?? string.Empty,
                isModernEo ? OpticalSeekerClass.ModernEoDsmac : OpticalSeekerClass.EarlyTvContrast,
                nightVisionLevel: nightVisionLevel,
                zoom: zoom > 0f ? zoom : 1f,
                effectiveGimbalHalfDeg: effGimbalHalf,
                gimbalProvenance: "Heuristic",
                fallbackPassiveRangeNm: rawPassiveRangeNm > 0.05f ? rawPassiveRangeNm : 15f,
                hasSharedSensorLink: hasSharedSensorLink,
                isBeamRider: false,
                isBomb: isBomb,
                isProjectile: false);
        }

        private static bool IsModernEoDsmac(string? id, string? displayName, float nightVisionLevel, float zoom)
        {
            if (nightVisionLevel >= 1f)
                return true;

            string combined = (id ?? string.Empty) + " " + (displayName ?? string.Empty);
            if (combined.IndexOf("mdcn", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("109m", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("84k", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("kd-88", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("agm-142", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("popeye", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("agm-130", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("pgm2000", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("pgm500", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("kh-59m", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("as-18", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("agm-62e", StringComparison.OrdinalIgnoreCase) >= 0 ||
                combined.IndexOf("pars_3", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return zoom >= 3.5f;
        }

        private static float ResolveDefaultTvGimbalHalfDeg(bool isModernEo, bool isBomb, float fovWideDeg)
        {
            if (isBomb) return isModernEo ? 30f : 22f;
            if (isModernEo) return 35f;
            if (fovWideDeg > 0f && fovWideDeg <= 40f) return Math.Max(18f, fovWideDeg * 0.75f);
            return 27f; // Early contrast TV (AGM-65B ~±27°, Kh-29T ~±25-27°)
        }

        public OpticalSeekerProfile ResolveLaserProfile(string? ammoId, bool isBomb, bool isProjectile, float rawPassiveRangeNm)
        {
            if (!string.IsNullOrEmpty(ammoId) && _laserProfiles.TryGetValue(ammoId!.Trim(), out OpticalSeekerProfile cached))
                return cached;

            bool isBeamRider = IsBeamRiderAmmoId(ammoId);
            float fallbackNm = ResolveFallbackLaserRangeNm(ammoId, isBomb, isProjectile, rawPassiveRangeNm);
            float effGimbalHalf = ResolveDefaultLaserGimbalHalfDeg(isBomb, isProjectile, isBeamRider, 0f);
            bool isLoalCapable = isBomb && !isBeamRider && !IsStrictlyLoblAmmoId(ammoId);

            return new OpticalSeekerProfile(
                ammoId ?? string.Empty,
                isBeamRider ? OpticalSeekerClass.LaserBeamRider : OpticalSeekerClass.LaserSalh,
                nightVisionLevel: 0f,
                zoom: 1f,
                effectiveGimbalHalfDeg: effGimbalHalf,
                gimbalProvenance: "Heuristic",
                fallbackPassiveRangeNm: fallbackNm,
                hasSharedSensorLink: false,
                isBeamRider: isBeamRider,
                isBomb: isBomb,
                isProjectile: isProjectile,
                isLoalCapable: isLoalCapable);
        }

        private static float ResolveFallbackLaserRangeNm(string? ammoId, bool isBomb, bool isProjectile, float rawPassiveNm)
        {
            if (rawPassiveNm > 0.05f)
                return rawPassiveNm;

            if (!string.IsNullOrEmpty(ammoId))
            {
                string id = ammoId!;
                if (id.IndexOf("agm-65e", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 12f;
                if (id.IndexOf("clgp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    id.IndexOf("vulcano", StringComparison.OrdinalIgnoreCase) >= 0)
                    return 8f;
            }

            if (isProjectile) return 8f;
            if (isBomb) return 10f;
            return 10f;
        }

        private static float ResolveDefaultLaserGimbalHalfDeg(bool isBomb, bool isProjectile, bool isBeamRider, float fovWideDeg)
        {
            if (isBeamRider) return 15f;
            if (isProjectile) return 20f;
            if (isBomb) return 25f; // Paveway bang-bang/proportional gimbal ~±25-30 deg
            if (fovWideDeg > 0f && fovWideDeg <= 30f) return Math.Max(15f, fovWideDeg);
            return 30f; // AGM-114 / Kh-25L / AGM-65E SALH seekers
        }

        private static int IndexOf(string[] cols, string target)
        {
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i].Trim().Equals(target, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private static string GetCol(string[] parts, int idx) =>
            idx >= 0 && idx < parts.Length ? parts[idx].Trim() : string.Empty;

        private static float ParseFloat(string raw, float fallback) =>
            float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }
}
