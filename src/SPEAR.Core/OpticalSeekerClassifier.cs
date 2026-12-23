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
        public int DesignatorCount => _designatorCsvNightCapable.Count;

        public void Clear()
        {
            _laserProfiles.Clear();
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
                    isProjectile: isProjectile);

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

        public OpticalSeekerProfile ResolveLaserProfile(string? ammoId, bool isBomb, bool isProjectile, float rawPassiveRangeNm)
        {
            if (!string.IsNullOrEmpty(ammoId) && _laserProfiles.TryGetValue(ammoId!.Trim(), out OpticalSeekerProfile cached))
                return cached;

            bool isBeamRider = IsBeamRiderAmmoId(ammoId);
            float fallbackNm = ResolveFallbackLaserRangeNm(ammoId, isBomb, isProjectile, rawPassiveRangeNm);
            float effGimbalHalf = ResolveDefaultLaserGimbalHalfDeg(isBomb, isProjectile, isBeamRider, 0f);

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
                isProjectile: isProjectile);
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
