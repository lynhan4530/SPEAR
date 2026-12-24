#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.Game.UnitReference
{
    internal sealed class UnitMeta
    {
        public string IniName;
        public string ClassName;
        public string ObjectName;
        public ObjectBase.ObjectType ObjectType;
        public float Displacement;
        public float MinRcs;
        public float MaxRcs;
        public float FrontalAreaM2;
        public float SideAreaM2;
        public BaseSystem.PowerplantType MainPlant;
        public bool HasAfterburner;
        public bool IsTurboprop;
        public int ServiceEntryYear;
        public int AuthoredDatalinkTier;
        public bool DatalinkSource;
        public readonly List<string> SensorSystemNames = new List<string>();
        public readonly Dictionary<string, List<KeyValuePair<string, int>>> LoadoutStores =
            new Dictionary<string, List<KeyValuePair<string, int>>>(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class RadarIniMeta
    {
        public bool IsTargeting;
        public bool IsDirectedSearch;
        public bool CanDetectAir;
        public bool CanDetectPeriscope;
        public float JamResistance;
        public float LookDownMult = 1f;
        public float BeamWidthDeg;
        public float MaxRangeKm;
        public bool IsAirborneHint;
    }

    internal sealed class EcmIniMeta
    {
        public bool IsOffensive;
        public bool IsDefensiveOnly;
        public float DefaultCoverRangeNm;
    }

    internal sealed class SensorIniSnapshot
    {
        public readonly Dictionary<string, RadarIniMeta> Radars =
            new Dictionary<string, RadarIniMeta>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, EcmIniMeta> Ecms =
            new Dictionary<string, EcmIniMeta>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> AirborneRadarRefs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Lazy, read-only metadata cache backed by Sea Power's loaded UnitMetadataProvider
    /// and virtual merged sensors.ini (covers Vanilla and Workshop content with zero .ini writes).
    /// </summary>
    internal static class UnitReferenceMetadataCache
    {
        private static Dictionary<string, UnitMeta> _units;
        private static SensorIniSnapshot _sensors;
        private static readonly Dictionary<string, string> _platformByKey =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal static void Reset()
        {
            _units = null;
            _sensors = null;
            _platformByKey.Clear();
        }

        internal static void InvalidateComputed()
        {
            // Raw INI metadata remains valid across UI toggle flips; clear only if needed later.
        }

        internal static UnitMeta GetUnitMeta(string iniRef)
        {
            if (string.IsNullOrEmpty(iniRef))
                return null;

            EnsureUnitsLoaded();
            if (_units != null && _units.TryGetValue(iniRef, out UnitMeta meta))
                return meta;

            return null;
        }

        internal static RadarIniMeta GetRadarMeta(string sectionName)
        {
            if (string.IsNullOrEmpty(sectionName))
                return null;

            EnsureSensorsLoaded();
            if (_sensors != null && _sensors.Radars.TryGetValue(sectionName, out RadarIniMeta meta))
                return meta;

            return null;
        }

        internal static EcmIniMeta GetEcmMeta(string sectionName)
        {
            if (string.IsNullOrEmpty(sectionName))
                return null;

            EnsureSensorsLoaded();
            if (_sensors != null && _sensors.Ecms.TryGetValue(sectionName, out EcmIniMeta meta))
                return meta;

            return null;
        }

        internal static bool IsAirborneRadarRef(string sectionName)
        {
            if (string.IsNullOrEmpty(sectionName))
                return false;

            EnsureUnitsLoaded();
            EnsureSensorsLoaded();
            return _sensors != null && _sensors.AirborneRadarRefs.Contains(sectionName);
        }

        private static void EnsureUnitsLoaded()
        {
            if (_units != null)
                return;

            var dict = new Dictionary<string, UnitMeta>(StringComparer.OrdinalIgnoreCase);
            var airborneRadars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (!Singleton<UnitMetadataProvider>.InstanceExists())
                    return;

                var unitData = Singleton<UnitMetadataProvider>.Instance.UnitData;
                if (unitData == null)
                    return;

                foreach (var kv in unitData)
                {
                    SimpleObjectParameters sop = kv.Value.Item2;
                    if (sop == null || string.IsNullOrEmpty(sop._objectIniName))
                        continue;

                    string iniName = sop._objectIniName;
                    if (dict.ContainsKey(iniName))
                        continue;

                    IniHandler ini = sop._ini;
                    SensorData sd = sop._sensorData;
                    bool isAir = sop._objectType == ObjectBase.ObjectType.Aircraft;
                    bool isHelo = sop._objectType == ObjectBase.ObjectType.Helicopter;

                    var meta = new UnitMeta
                    {
                        IniName = iniName,
                        ClassName = sop._typeFullName ?? string.Empty,
                        ObjectName = sop.DefaultName ?? iniName,
                        ObjectType = sop._objectType,
                        Displacement = sop._displacement > 0f ? sop._displacement : (sd != null ? sd._displacement : 0f),
                        MinRcs = sd != null ? sd._minRCS : -1f,
                        MaxRcs = sd != null ? sd._maxRCS : -1f,
                        FrontalAreaM2 = sd != null ? sd._frontalAreaM2 : -1f,
                        SideAreaM2 = sd != null ? sd._sideAreaM2 : -1f,
                        MainPlant = sd != null ? sd._mainPlant : BaseSystem.PowerplantType.None,
                        AuthoredDatalinkTier = ini != null ? ini.readValue("General", "DatalinkTier", -1, performLogging: false) : -1,
                        DatalinkSource = ini != null ? ini.readValue("General", "DatalinkSource", true, performLogging: false) : true,
                        ServiceEntryYear = ParseServiceYear(ini)
                    };

                    if (ini != null)
                    {
                        if (meta.MinRcs <= 0f)
                            meta.MinRcs = ini.readValue("SensorData", "MinRCS", -1f, performLogging: false);
                        if (meta.MaxRcs <= 0f)
                            meta.MaxRcs = ini.readValue("SensorData", "MaxRCS", -1f, performLogging: false);
                        if (isAir)
                        {
                            float dry = ini.readValue("Engine", "MaxDryThrust", 0f, performLogging: false);
                            float wet = ini.readValue("Engine", "MaxWetThrust", 0f, performLogging: false);
                            bool abFlag = ini.readValue("Engine", "HasAfterburner", false, performLogging: false);
                            string engType = ini.readValue("Engine", "EngineType",
                                ini.doesKeyExist("Engine", "PerEngineMaxPower") ? "Turboprop" : "Jet", performLogging: false);
                            meta.IsTurboprop = engType.IndexOf("Turboprop", StringComparison.OrdinalIgnoreCase) >= 0;
                            meta.HasAfterburner = !meta.IsTurboprop && (abFlag || (dry > 0f && wet > dry * 1.05f));
                        }

                        int sensorCount = ini.readValue("SensorSystems", "NumberOfSensorSystems", 0, performLogging: false);
                        for (int i = 1; i <= sensorCount; i++)
                        {
                            string sysName = ini.readValue($"SensorSystem{i}", "SystemName", "", performLogging: false);
                            if (string.IsNullOrEmpty(sysName))
                                continue;
                            meta.SensorSystemNames.Add(sysName);
                            if (isAir || isHelo)
                                airborneRadars.Add(sysName);
                        }
                    }

                    if (sop._loadouts != null)
                    {
                        foreach (var lkv in sop._loadouts)
                        {
                            Loadout lo = lkv.Value;
                            if (lo == null || lo.AmmunitionAmounts == null || lo.AmmunitionAmounts.Count == 0)
                                continue;
                            var list = new List<KeyValuePair<string, int>>(lo.AmmunitionAmounts.Count);
                            foreach (var akv in lo.AmmunitionAmounts)
                            {
                                if (!string.IsNullOrEmpty(akv.Key) && akv.Value > 0)
                                    list.Add(new KeyValuePair<string, int>(akv.Key, akv.Value));
                            }
                            if (list.Count > 0)
                                meta.LoadoutStores[lkv.Key] = list;
                        }
                    }

                    dict[iniName] = meta;
                }
            }
            catch (Exception ex)
            {
                UnitReferencePlugin.Log?.LogWarning($"[UnitReference] Failed to read unit metadata: {ex.Message}");
            }

            _units = dict;
            if (_sensors != null)
            {
                foreach (string r in airborneRadars)
                    _sensors.AirborneRadarRefs.Add(r);
            }
            else
            {
                EnsureSensorsLoaded();
                if (_sensors != null)
                {
                    foreach (string r in airborneRadars)
                        _sensors.AirborneRadarRefs.Add(r);
                }
            }
        }

        private static void EnsureSensorsLoaded()
        {
            if (_sensors != null)
                return;

            var snap = new SensorIniSnapshot();
            try
            {
                IniHandler ini = Utils.openVirtualIniFile("systems", "sensors", "sensors");
                if (ini != null)
                {
                    foreach (string section in ini.getNamesOfAllSections())
                    {
                        string kind = ini.readValue(section, "Kind", "", performLogging: false).Trim().ToLowerInvariant();
                        if (kind == "radar")
                        {
                            string typeStr = ini.readValue(section, "Type", "", performLogging: false);
                            string roleStr = ini.readValue(section, "Role", "", performLogging: false).ToLowerInvariant();
                            bool canDetectAir = roleStr != "surface";
                            bool canDetectPeriscope = ini.readValue(section, "CanDetectPeriscope", false, performLogging: false);
                            float jamRes = ini.doesKeyExist(section, "JamResistanceDB")
                                ? EwDbCompat.JamResistanceDbToLegacy(ini.readValue(section, "JamResistanceDB", 0f, performLogging: false))
                                : ini.readValue(section, "JamResistance", 0f, performLogging: false);
                            float lookDown = ini.readValue(section, "LookDownMultiplier", 1f, performLogging: false);
                            float beam = ini.readValue(section, "BeamWidth", 0f, performLogging: false);
                            float maxRangeKm = ini.readValue(section, "MaxRange", 0f, performLogging: false);
                            bool isTargeting = typeStr.Equals("Targeting", StringComparison.OrdinalIgnoreCase);
                            bool isDir = typeStr.Equals("DirectedSearch", StringComparison.OrdinalIgnoreCase);
                            snap.Radars[section] = new RadarIniMeta
                            {
                                IsTargeting = isTargeting,
                                IsDirectedSearch = isDir,
                                CanDetectAir = canDetectAir,
                                CanDetectPeriscope = canDetectPeriscope,
                                JamResistance = jamRes,
                                LookDownMult = lookDown,
                                BeamWidthDeg = beam,
                                MaxRangeKm = maxRangeKm
                            };
                        }
                        else if (kind == "ecm")
                        {
                            string typeStr = ini.readValue(section, "Type", "", performLogging: false).Trim();
                            bool isOffensive = typeStr.Equals("Offensive", StringComparison.OrdinalIgnoreCase) ||
                                typeStr.Equals("Universal", StringComparison.OrdinalIgnoreCase);
                            bool isDefensiveOnly = typeStr.Equals("Defensive", StringComparison.OrdinalIgnoreCase) ||
                                typeStr.Equals("SelfProtection", StringComparison.OrdinalIgnoreCase);
                            float cover = ini.readValue(section, "CoverRange", 0f, performLogging: false);
                            snap.Ecms[section] = new EcmIniMeta
                            {
                                IsOffensive = isOffensive,
                                IsDefensiveOnly = isDefensiveOnly,
                                DefaultCoverRangeNm = cover
                            };
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                UnitReferencePlugin.Log?.LogWarning($"[UnitReference] Failed to read virtual sensors.ini: {ex.Message}");
            }

            _sensors = snap;
        }

        private static int ParseServiceYear(IniHandler ini)
        {
            if (ini == null)
                return 0;
            string raw = ini.readValue("General", "ServiceDate", "", performLogging: false);
            if (string.IsNullOrEmpty(raw))
                return 0;
            int bar = raw.IndexOf('|');
            string part = bar >= 0 ? raw.Substring(0, bar) : raw;
            return int.TryParse(part.Trim(), out int year) ? year : 0;
        }
    }
}
