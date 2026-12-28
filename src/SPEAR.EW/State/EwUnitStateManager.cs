#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal sealed class CachedRadarMeta
    {
        internal int Generation;
        internal RadarEwProfile Profile;
        internal int NameHash;
    }

    internal sealed class CachedEcmMeta
    {
        internal int Generation;
        internal EcmEwProfile Profile;
    }

    internal sealed class UnitEwTelemetry
    {
        internal ObjectBase UnitRef;
        internal bool IsPlayerUnit;
        internal double LastJammedTime = -1000.0;
        internal int ActiveJammerCount;
        internal float WorstRangeLossPct;
        internal float DominantJammerBearingDeg;
        internal double LastEmiTime = -1000.0;
        internal double LastEmiAlertTime = -1000.0;
        internal float WorstEmiLossPct;
        internal string EmiSourceName = string.Empty;
        internal string EmiVictimRadarName = string.Empty;

        internal bool IsCurrentlyJammed(double now) => now - LastJammedTime < 15.0;
        internal bool HasCurrentEmi(double now) => now - LastEmiTime < 15.0;
    }

    internal static class EwUnitStateManager
    {
        internal static RadarEnergyMode MacroRadarMode = RadarEnergyMode.Balanced;
        internal static JammerEnergyMode MacroJammerMode = JammerEnergyMode.Wide;
        internal static JammerFocusBand MacroJammerFocusBand = JammerFocusBand.Auto;
        internal static ObjectBase UiFocusedUnit;
        internal static event Action StateChanged;
        internal static event Action MapOverlayChanged;
        internal static int JammerStateVersion { get; private set; } = 1;

        internal static void BumpJammerStateVersion()
        {
            unchecked { JammerStateVersion++; }
        }

        internal static void NotifyStateChanged()
        {
            BumpJammerStateVersion();
            StateChanged?.Invoke();
        }

        private static readonly ConditionalWeakTable<RadarParameters, CachedRadarMeta> _radarMetaCache =
            new ConditionalWeakTable<RadarParameters, CachedRadarMeta>();

        private static readonly ConditionalWeakTable<ECMParameters, CachedEcmMeta> _ecmMetaCache =
            new ConditionalWeakTable<ECMParameters, CachedEcmMeta>();

        private static readonly Dictionary<long, RadarEnergyMode> _perRadarOverrides =
            new Dictionary<long, RadarEnergyMode>();

        private static readonly Dictionary<int, JammerEnergyMode> _perUnitJammerOverrides =
            new Dictionary<int, JammerEnergyMode>();

        private static readonly Dictionary<int, JammerFocusBand> _perUnitJammerFocusBands =
            new Dictionary<int, JammerFocusBand>();

        private static readonly Dictionary<int, AirbornePodStrategy> _perUnitPodStrategies =
            new Dictionary<int, AirbornePodStrategy>();

        private static readonly Dictionary<int, AirframeEwBusClass> _airframeBusCache =
            new Dictionary<int, AirframeEwBusClass>();

        private static readonly Dictionary<int, UnitEwTelemetry> _telemetryByUnitId =
            new Dictionary<int, UnitEwTelemetry>();

        private static readonly List<long> _keysToRemove = new List<long>();

        private static readonly AccessTools.FieldRef<SensorSystem, bool> RefRequestEnable =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestEnable");

        private static readonly AccessTools.FieldRef<SensorSystem, bool> RefRequestDisable =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestDisable");

        private static readonly string[] HeavyEwAirframeKeywords =
        {
            "ea-37", "ec-37", "ea37", "ec37", "compass call", "compass_call", "y-9g", "il-22pp",
            "b-52", "tu-16", "tu-22", "tu-95", "tu-142",
            "y-8", "y-9", "ec-130", "rc-135", "ep-3",
            "p-3", "p-8", "il-20", "il-38", "an-12",
            "e-2", "e-3", "kj-", "eka-3", "ka-3"
        };

        private static readonly string[] PointDefenseKeywords =
        {
            "mk15", "mk 15", "phalanx", "ciws", "goalkeeper",
            "ak-630", "ak630", "kashtan", "kortik", "meroka",
            "dardo", "bass tilt", "mr-123", "vympel", "searam",
            "type 730", "type 1130", "h/pj-11", "h/pj-12"
        };

        internal static bool IsSensorEffectivelyOn(SensorSystem sensor)
        {
            if (sensor == null || sensor.IsDestroyed || sensor.Inoperable.Value)
                return false;
            if (RefRequestDisable != null && RefRequestDisable(sensor))
                return false;
            if (RefRequestEnable != null && RefRequestEnable(sensor))
                return true;
            return sensor.IsOn.Value;
        }

        internal static bool IsJammerRadiatingNoise(SensorSystemECM ecm)
        {
            if (ecm == null || !IsSensorEffectivelyOn(ecm) || ecm._ecm?._ep == null)
                return false;

            if (CarrierLaunchStandby.IsSilent(ecm))
                return false;

            ECMParameters ep = ecm._ecm._ep;
            if (ep._noiseJamPower > 0f)
                return true;

            if (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal)
                return ecm.Jams.Value && ep._peakPower > 0f;

            return false;
        }

        internal static bool IsPointDefenseRadar(ObjectBase unit, SensorSystemRadar radar)
        {
            if (radar?._radar?._rp == null)
                return false;

            string sysName = radar._systemName ?? string.Empty;
            string dispName = radar.DisplayName.Value ?? string.Empty;
            for (int i = 0; i < PointDefenseKeywords.Length; i++)
            {
                string kw = PointDefenseKeywords[i];
                if (sysName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    dispName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            const double unityToNmi = 1.0 / 27.559496;
            double rangeNm = radar._radar._rp._maxRange * unityToNmi;
            if (rangeNm <= 12.0 && unit?._obp?._searchRadarSystems != null)
            {
                var list = unit._obp._searchRadarSystems;
                for (int i = 0; i < list.Count; i++)
                {
                    SensorSystemRadar other = list[i];
                    if (other != null && other != radar && !other.IsDestroyed && other._radar?._rp != null &&
                        other._radar._rp._maxRange * unityToNmi > 12.0)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        internal static CachedRadarMeta GetOrCreateRadarMeta(RadarParameters rp, bool isTargetingRadar)
        {
            if (rp == null)
                return null;

            EwExternalProfileLoader.EnsureLoaded();
            string sysName = rp._systemName ?? string.Empty;
            if (!_radarMetaCache.TryGetValue(rp, out CachedRadarMeta meta))
            {
                meta = new CachedRadarMeta
                {
                    NameHash = StringComparer.OrdinalIgnoreCase.GetHashCode(sysName)
                };
                _radarMetaCache.Add(rp, meta);
            }

            if (meta.Generation != _profileCacheGen)
            {
                meta.Profile = EwTableDatabase.GetRadarProfile(sysName, SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb), isTargetingRadar);
                meta.Generation = _profileCacheGen;
            }
            return meta;
        }

        private static int _profileCacheGen = 1;
        internal static int ProfileGeneration => _profileCacheGen;
        private static readonly Dictionary<int, AirborneEaMode> _perUnitEaModes = new(128);
        private static readonly Dictionary<int, (int Count, bool Capable, AirborneEaMode Mode)> _defaultEaModes = new(512);
        private static readonly HashSet<int> _manualEaModeUnits = new();

        internal static void InvalidateProfileCaches()
        {
            _profileCacheGen++;
            _airframeBusCache.Clear();
            _defaultEaModes.Clear();
            BumpJammerStateVersion();
            NotifyMapOverlayChanged();
        }

        internal static ObjectBase FindUnit(int id)
        {
            var all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all != null)
                for (int i = 0; i < all.Count; i++)
                    if (all[i] != null && all[i].UniqueID == id) return all[i];
            return null;
        }

        private static bool TryDefaultMode(ObjectBase unit, out AirborneEaMode mode)
        {
            mode = AirborneEaMode.RadarEa;
            if (unit == null || unit.IsDestroyed || unit._obp == null) return false;
            EwExternalProfileLoader.EnsureLoaded();
            int count = unit._obp._ecmSystems?.Count ?? 0;
            if (_defaultEaModes.TryGetValue(unit.UniqueID, out var cached) && cached.Count == count)
            {
                mode = cached.Mode;
                return cached.Capable;
            }
            bool capable = ResolveDefaultMode(unit, out mode);
            _defaultEaModes[unit.UniqueID] = (count, capable, mode);
            return capable;
        }

        private static bool ResolveDefaultMode(ObjectBase unit, out AirborneEaMode mode)
        {
            mode = AirborneEaMode.RadarEa;
            string id = unit._obp._objectIniName;
            bool hasFrame = EwTableDatabase.TryGetAirframeProfile(id, out var frame);
            if (hasFrame && (frame.Capabilities & EcmCapabilities.C2Attack) != 0)
            {
                mode = frame.DefaultEaMode;
                return true;
            }
            var pods = unit._obp._ecmSystems;
            if (pods != null)
                for (int i = 0; i < pods.Count; i++)
                {
                    var ep = pods[i]?._ecm?._ep;
                    if (ep == null || ep._type == ECMParameters.ECMType.Defensive) continue;
                    var profile = GetOrCreateEcmMeta(ep).Profile;
                    if (!profile.IsC2AttackCapable) continue;
                    mode = profile.DefaultEaMode;
                    return true;
                }
            if (hasFrame || !EwTableDatabase.IsKnownC2AttackPlatformName(id)) return false;
            mode = AirborneEaMode.C2Attack;
            return true;
        }

        internal static bool HasUnitC2AttackCapability(ObjectBase unit) => TryDefaultMode(unit, out _);

        internal static AirborneEaMode GetEffectiveEaMode(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || !TryDefaultMode(unit, out var fallback))
                return AirborneEaMode.RadarEa;
            return _perUnitEaModes.TryGetValue(unit.UniqueID, out var mode) ? mode : fallback;
        }

        internal static bool SetUnitEaMode(ObjectBase unit, AirborneEaMode mode, bool isManual = true)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || (uint)mode > 2 ||
                !HasUnitC2AttackCapability(unit) || (!isManual && HasManualEaModeOverride(unit))) return false;
            AirborneEaMode prev = GetEffectiveEaMode(unit);
            if (isManual) _manualEaModeUnits.Add(unit.UniqueID);
            _perUnitEaModes[unit.UniqueID] = mode;
            if (prev != mode && EwConfig.VerboseLogging)
            {
                EwPlugin.Log?.LogInfo(
                    $"[DynamicEW][C2] EA mode {(isManual ? "manual" : "AI")}: {unit.DisplayNameShort} {prev} -> {mode}");
            }
            NotifyStateChanged();
            NotifyMapOverlayChanged();
            return true;
        }

        internal static bool HasManualEaModeOverride(ObjectBase unit) =>
            unit != null && _manualEaModeUnits.Contains(unit.UniqueID);

        internal static void ResetMission()
        {
            ClearEaModes();
            UiFocusedUnit = null;
            _perRadarOverrides.Clear();
            _perUnitJammerOverrides.Clear();
            _perUnitJammerFocusBands.Clear();
            _perUnitPodStrategies.Clear();
            _airframeBusCache.Clear();
            _telemetryByUnitId.Clear();
            _liveJammerScratch.Clear();
            _manualSinglePodWakeUnits.Clear();
            BumpJammerStateVersion();
        }

        internal static void ClearEaModes()
        {
            _manualEaModeUnits.Clear();
            _defaultEaModes.Clear();
            _perUnitEaModes.Clear();
        }

        internal static bool IsPrimaryC2Frequency(Globals.Frequency freq) =>
            DoesFrequencyMatchFocusBand(freq, JammerFocusBand.AirSearch);

        internal static C2BandClass ClassifyC2Band(Globals.Frequency freq) => freq switch
        {
            Globals.Frequency.VHF_Band or Globals.Frequency.UHF_Band or Globals.Frequency.L_Band => C2BandClass.PrimaryCommsVhUhfL,
            Globals.Frequency.S_Band => C2BandClass.MidCommsS,
            Globals.Frequency.C_Band => C2BandClass.UpperCommsC,
            Globals.Frequency.X_Band or Globals.Frequency.Ku_Band => C2BandClass.HighRadarXKu,
            _ => C2BandClass.None
        };

        internal static CachedEcmMeta GetOrCreateEcmMeta(ECMParameters ep)
        {
            if (ep == null)
                return null;

            EwExternalProfileLoader.EnsureLoaded();
            if (!_ecmMetaCache.TryGetValue(ep, out CachedEcmMeta meta))
            {
                meta = new CachedEcmMeta();
                _ecmMetaCache.Add(ep, meta);
            }
            if (meta.Generation != _profileCacheGen)
            {
                meta.Profile = EwTableDatabase.GetEcmProfile(ep._systemName, ep._type == ECMParameters.ECMType.Defensive);
                meta.Generation = _profileCacheGen;
            }
            return meta;
        }

        private static long MakeRadarKey(int unitId, int nameHash)
        {
            return ((long)unitId << 32) | (uint)nameHash;
        }

        internal static RadarEnergyMode GetEffectiveRadarMode(ObjectBase unit, SensorSystemRadar radar, in RadarEwProfile profile)
        {
            if (!profile.CanElectronicSteer)
                return RadarEnergyMode.Balanced;

            RadarEnergyMode resolved = unit != null && !unit.IsPlayerObject ? RadarEnergyMode.Balanced : MacroRadarMode;
            if (unit != null && radar != null && radar._radar?._rp != null)
            {
                CachedRadarMeta meta = GetOrCreateRadarMeta(radar._radar._rp, radar._type == SensorSystemRadar.RadarType.Targeting);
                if (meta != null && _perRadarOverrides.TryGetValue(MakeRadarKey(unit.UniqueID, meta.NameHash), out RadarEnergyMode ov))
                    resolved = ov;
            }

            if (EwAutoCrewManager.TryGetOrders(unit, AutoEwKnob.RadarPosture, out var crew))
                resolved = crew.Posture;

            if (resolved == RadarEnergyMode.BurnThrough && IsRadarBurnThroughCappedByJamBus(unit))
                return RadarEnergyMode.Balanced;

            return resolved;
        }

        internal static bool IsRadarBurnThroughCappedByJamBus(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableAirbornePowerManagement || unit == null || unit.IsDestroyed || unit is not Aircraft)
                return false;

            if (ClassifyAirframeBusClass(unit) != AirframeEwBusClass.TacticalFighterBus)
                return false;

            return EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(unit);
        }

        internal static AirframeEwBusClass ClassifyAirframeBusClass(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || unit is not Aircraft ac)
                return AirframeEwBusClass.None;

            EwExternalProfileLoader.EnsureLoaded();
            int uid = ac.UniqueID;
            if (_airframeBusCache.TryGetValue(uid, out AirframeEwBusClass cached))
                return cached;

            AirframeEwBusClass cls = AirframeEwBusClass.TacticalFighterBus;
            if (EwTableDatabase.TryGetAirframeProfile(ac._obp?._objectIniName, out var frame) && frame.BusClass != AirframeEwBusClass.None)
                cls = frame.BusClass;
            else if (ac.Ap != null && ac.Ap._isLarge)
            {
                cls = AirframeEwBusClass.HeavyApuBus;
            }
            else
            {
                string typeName = ac._obp?._objectIniName + " " + ac.DisplayNameShort + " " + ac.name;
                for (int i = 0; i < HeavyEwAirframeKeywords.Length; i++)
                {
                    if (typeName.IndexOf(HeavyEwAirframeKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        cls = AirframeEwBusClass.HeavyApuBus;
                        break;
                    }
                }
            }

            _airframeBusCache[uid] = cls;
            return cls;
        }

        internal static JammerPowerSource ResolveEffectivePowerSource(ObjectBase host, in EcmEwProfile profile)
        {
            if (host is not Aircraft && host is not Helicopter)
                return JammerPowerSource.ShipOrLand;

            if (profile.PowerSource != JammerPowerSource.ShipOrLand)
                return profile.PowerSource;

            return ClassifyAirframeBusClass(host) == AirframeEwBusClass.HeavyApuBus
                ? JammerPowerSource.AirborneInternalGen
                : JammerPowerSource.AirborneRatPod;
        }

        internal static bool HasActiveNoseRadar(ObjectBase unit)
        {
            if (unit?._obp == null)
                return false;

            var search = unit._obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r != null && IsSensorEffectivelyOn(r) && !IsPointDefenseRadar(unit, r))
                        return true;
                }
            }

            var tgt = unit._obp._targetingRadarSystems;
            if (tgt != null)
            {
                for (int i = 0; i < tgt.Count; i++)
                {
                    SensorSystemRadar r = tgt[i];
                    if (r != null && IsSensorEffectivelyOn(r) && !IsPointDefenseRadar(unit, r))
                        return true;
                }
            }

            return false;
        }

        internal static AirbornePodStrategy GetEffectivePodStrategy(ObjectBase unit)
        {
            if (EwAutoCrewManager.TryGetOrders(unit, AutoEwKnob.PodStrategy, out var crew))
                return crew.Pods;
            if (unit != null && _perUnitPodStrategies.TryGetValue(unit.UniqueID, out AirbornePodStrategy st))
                return st;
            return AirbornePodStrategy.AutoSplit;
        }

        internal static void SetPerUnitPodStrategy(ObjectBase unit, AirbornePodStrategy strategy)
        {
            if (unit == null)
                return;
            _perUnitPodStrategies[unit.UniqueID] = strategy;
            BumpJammerStateVersion();
            EwMultiPodAndSurgeManager.MarkSenseDirtyAndRefreshFuel(unit);
            StateChanged?.Invoke();
        }

        internal static void SetPerRadarOverride(ObjectBase unit, SensorSystemRadar radar, RadarEnergyMode mode)
        {
            if (unit == null || radar?._radar?._rp == null)
                return;

            CachedRadarMeta meta = GetOrCreateRadarMeta(radar._radar._rp, radar._type == SensorSystemRadar.RadarType.Targeting);
            if (meta != null)
            {
                _perRadarOverrides[MakeRadarKey(unit.UniqueID, meta.NameHash)] = mode;
                StateChanged?.Invoke();
            }
        }

        internal static void ClearPerRadarOverride(ObjectBase unit, SensorSystemRadar radar)
        {
            if (unit == null || radar?._radar?._rp == null)
                return;

            CachedRadarMeta meta = GetOrCreateRadarMeta(radar._radar._rp, radar._type == SensorSystemRadar.RadarType.Targeting);
            if (meta != null && _perRadarOverrides.Remove(MakeRadarKey(unit.UniqueID, meta.NameHash)))
            {
                StateChanged?.Invoke();
            }
        }

        internal static bool HasPerRadarOverride(ObjectBase unit, SensorSystemRadar radar)
        {
            if (unit == null || radar?._radar?._rp == null)
                return false;

            CachedRadarMeta meta = GetOrCreateRadarMeta(radar._radar._rp, radar._type == SensorSystemRadar.RadarType.Targeting);
            return meta != null && _perRadarOverrides.ContainsKey(MakeRadarKey(unit.UniqueID, meta.NameHash));
        }

        internal static JammerEnergyMode GetEffectiveJammerMode(ObjectBase unit)
        {
            if (EwAutoCrewManager.TryGetOrders(unit, AutoEwKnob.JammerFocusAndMode, out var crew))
                return crew.Mode;
            if (unit != null && _perUnitJammerOverrides.TryGetValue(unit.UniqueID, out JammerEnergyMode mode))
                return mode;

            return unit != null && !unit.IsPlayerObject ? JammerEnergyMode.Wide : MacroJammerMode;
        }

        internal static void SetPerUnitJammerOverride(ObjectBase unit, JammerEnergyMode mode)
        {
            if (unit == null)
                return;
            _perUnitJammerOverrides[unit.UniqueID] = mode;
            BumpJammerStateVersion();
            StateChanged?.Invoke();
        }

        internal static void ClearPerUnitJammerOverride(ObjectBase unit)
        {
            if (unit != null && _perUnitJammerOverrides.Remove(unit.UniqueID))
            {
                BumpJammerStateVersion();
                StateChanged?.Invoke();
            }
        }

        internal static bool HasPerUnitJammerOverride(ObjectBase unit)
        {
            return unit != null && _perUnitJammerOverrides.ContainsKey(unit.UniqueID);
        }

        internal static JammerFocusBand GetEffectiveJammerFocusBand(ObjectBase unit)
        {
            if (EwAutoCrewManager.TryGetOrders(unit, AutoEwKnob.JammerFocusAndMode, out var crew))
                return crew.Band;
            if (unit != null && _perUnitJammerFocusBands.TryGetValue(unit.UniqueID, out JammerFocusBand band))
                return band;

            return unit != null && !unit.IsPlayerObject ? JammerFocusBand.Auto : MacroJammerFocusBand;
        }

        internal static void SetPerUnitJammerFocusBand(ObjectBase unit, JammerFocusBand band)
        {
            if (unit == null)
                return;

            _perUnitJammerFocusBands[unit.UniqueID] = band;
            BumpJammerStateVersion();
            StateChanged?.Invoke();
        }

        internal static void SetMacroJammerFocusBand(JammerFocusBand band)
        {
            if (MacroJammerFocusBand == band)
                return;
            MacroJammerFocusBand = band;
            BumpJammerStateVersion();
            StateChanged?.Invoke();
        }

        internal static void SetAllUnitRadarsOverride(ObjectBase unit, RadarEnergyMode mode)
        {
            if (unit == null || unit._obp == null)
                return;

            SetRadarListOverride(unit, unit._obp._searchRadarSystems, mode);
            SetRadarListOverride(unit, unit._obp._targetingRadarSystems, mode);
            StateChanged?.Invoke();
        }

        private static void SetRadarListOverride(ObjectBase unit, List<SensorSystemRadar> list, RadarEnergyMode mode)
        {
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r == null || r._radar?._rp == null)
                    continue;
                CachedRadarMeta meta = GetOrCreateRadarMeta(r._radar._rp, r._type == SensorSystemRadar.RadarType.Targeting);
                if (meta != null && meta.Profile.CanElectronicSteer)
                {
                    _perRadarOverrides[MakeRadarKey(unit.UniqueID, meta.NameHash)] = mode;
                }
            }
        }

        internal static void ClearAllUnitOverrides(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            bool changed = _perUnitJammerOverrides.Remove(uid);
            changed |= _manualEaModeUnits.Remove(uid);
            changed |= _perUnitEaModes.Remove(uid);
            changed |= _perUnitJammerFocusBands.Remove(uid);
            changed |= _perUnitPodStrategies.Remove(uid);

            _keysToRemove.Clear();
            foreach (long key in _perRadarOverrides.Keys)
            {
                if ((int)(key >> 32) == uid)
                    _keysToRemove.Add(key);
            }
            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _perRadarOverrides.Remove(_keysToRemove[i]);
                changed = true;
            }
            _keysToRemove.Clear();

            if (changed)
            {
                BumpJammerStateVersion();
                StateChanged?.Invoke();
            }
        }

        internal static bool HasAnyUnitOverride(ObjectBase unit)
        {
            if (unit == null)
                return false;

            int uid = unit.UniqueID;
            if (_manualEaModeUnits.Contains(uid) || _perUnitJammerOverrides.ContainsKey(uid) || _perUnitJammerFocusBands.ContainsKey(uid) || _perUnitPodStrategies.ContainsKey(uid))
                return true;

            foreach (long key in _perRadarOverrides.Keys)
            {
                if ((int)(key >> 32) == uid)
                    return true;
            }
            return false;
        }

        internal static bool DoesFrequencyMatchFocusBand(Globals.Frequency freq, JammerFocusBand band)
        {
            switch (band)
            {
                case JammerFocusBand.Auto:
                    return true;
                case JammerFocusBand.AirSearch:
                    return freq == Globals.Frequency.VHF_Band ||
                           freq == Globals.Frequency.UHF_Band ||
                           freq == Globals.Frequency.L_Band ||
                           freq == Globals.Frequency.S_Band;
                case JammerFocusBand.FireControl:
                    return freq == Globals.Frequency.C_Band ||
                           freq == Globals.Frequency.X_Band;
                case JammerFocusBand.MissileSeekers:
                    return freq == Globals.Frequency.X_Band ||
                           freq == Globals.Frequency.Ku_Band ||
                           freq == Globals.Frequency.K_Band ||
                           freq == Globals.Frequency.Ka_Band;
                default:
                    return true;
            }
        }

        internal static void NotifyMapOverlayChanged()
        {
            MapOverlayChanged?.Invoke();
            StateChanged?.Invoke();
        }

        internal static void GetFormationShips(ObjectBase unit, List<ObjectBase> into, out string formationName)
        {
            into.Clear();
            formationName = string.Empty;

            if (unit is not Vessel || unit.IsDestroyed || unit.Formation == null || unit.Formation.Stations == null)
                return;

            formationName = string.IsNullOrWhiteSpace(unit.Formation.Name) ? "Task Group" : unit.Formation.Name;
            var stations = unit.Formation.Stations;
            for (int i = 0; i < stations.Count; i++)
            {
                ObjectBase u = stations[i]?.UnitObject;
                if (u is Vessel && u.Formation == unit.Formation && !u.IsDestroyed && u.IsPlayerObject && !into.Contains(u))
                    into.Add(u);
            }

            if (into.Count > 1)
            {
                double now = GameTime.missionElapsedTime;
                ObjectBase leader = unit.Formation.LeaderStation?.UnitObject;
                into.Sort((a, b) =>
                {
                    bool aJam = TryGetTelemetry(a.UniqueID, out var ta) && ta.IsCurrentlyJammed(now);
                    bool bJam = TryGetTelemetry(b.UniqueID, out var tb) && tb.IsCurrentlyJammed(now);
                    if (aJam != bJam) return aJam ? -1 : 1;
                    bool aLead = a == leader;
                    bool bLead = b == leader;
                    if (aLead != bLead) return aLead ? -1 : 1;
                    return string.CompareOrdinal(a.DisplayNameShort, b.DisplayNameShort);
                });
            }
        }

        internal static void GetAirFormationMembers(ObjectBase unit, List<ObjectBase> into, out string formationName)
        {
            into.Clear();
            formationName = string.Empty;

            if (unit == null || unit.IsDestroyed || (unit is not Aircraft && unit is not Helicopter))
                return;

            if (unit.Formation == null || unit.Formation.Stations == null)
            {
                into.Add(unit);
                return;
            }

            formationName = string.IsNullOrWhiteSpace(unit.Formation.Name) ? "Air Flight" : unit.Formation.Name;
            var stations = unit.Formation.Stations;
            for (int i = 0; i < stations.Count; i++)
            {
                ObjectBase u = stations[i]?.UnitObject;
                if (u != null && !u.IsDestroyed && u.IsPlayerObject && u.Formation == unit.Formation && (u is Aircraft || u is Helicopter) && !into.Contains(u))
                    into.Add(u);
            }
        }

        internal static void GetAirborneEwQuickRoster(List<ObjectBase> into)
        {
            into.Clear();
            var allPlayer = Singleton<ObjectsManager>.Instance?._listOfAllPlayerObjects;
            if (allPlayer == null)
                return;

            for (int i = 0; i < allPlayer.Count; i++)
            {
                ObjectBase u = allPlayer[i];
                if (u == null || u.IsDestroyed || (u is not Aircraft && u is not Helicopter) || u._obp == null)
                    continue;

                if (HasOffensiveEcmHardware(u))
                    into.Add(u);
            }

            if (into.Count > 1)
            {
                into.Sort((a, b) =>
                {
                    string fa = a.Formation != null && !string.IsNullOrWhiteSpace(a.Formation.Name) ? a.Formation.Name : "\x7F";
                    string fb = b.Formation != null && !string.IsNullOrWhiteSpace(b.Formation.Name) ? b.Formation.Name : "\x7F";
                    int fCmp = string.CompareOrdinal(fa, fb);
                    if (fCmp != 0) return fCmp;

                    bool aJam = EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(a);
                    bool bJam = EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(b);
                    if (aJam != bJam) return aJam ? -1 : 1;

                    return string.CompareOrdinal(a.DisplayNameShort, b.DisplayNameShort);
                });
            }
        }

        private static bool HasOffensiveEcmHardware(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null) return false;
            for (int i = 0; i < ecms.Count; i++)
            {
                ECMParameters ep = ecms[i]?._ecm?._ep;
                if (ep != null && (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal))
                    return true;
            }
            return false;
        }

        private static readonly AccessTools.FieldRef<SensorSystem, bool> RequestEnableRef =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestEnable");

        private static readonly AccessTools.FieldRef<SensorSystem, bool> RequestDisableRef =
            AccessTools.FieldRefAccess<SensorSystem, bool>("_requestDisable");

        internal static bool IsSensorCommandedOn(SensorSystem sensor)
        {
            if (sensor == null || sensor.IsDestroyed || sensor.Inoperable.Value)
                return false;
            if (RequestDisableRef != null && RequestDisableRef(sensor))
                return false;
            if (RequestEnableRef != null && RequestEnableRef(sensor))
                return true;
            return IsSensorEffectivelyOn(sensor);
        }

        private static readonly HashSet<int> _manualSinglePodWakeUnits = new HashSet<int>();
        internal static bool SuppressAutoWakeAllPods { get; private set; }

        internal static bool HasManualSinglePodWake(ObjectBase unit) =>
            unit != null && _manualSinglePodWakeUnits.Contains(unit.UniqueID);

        internal static bool HasPendingSearchRadarEnable(ObjectBase unit)
        {
            var search = unit?._obp?._searchRadarSystems;
            if (search == null || RequestEnableRef == null)
                return false;
            for (int i = 0; i < search.Count; i++)
            {
                var r = search[i];
                if (r != null && !r.IsDestroyed && !IsPointDefenseRadar(unit, r) && RequestEnableRef(r))
                    return true;
            }
            return false;
        }

        internal static void ClearManualSinglePodWake(ObjectBase unit)
        {
            if (unit != null)
                _manualSinglePodWakeUnits.Remove(unit.UniqueID);
        }

        internal static void ClearAllManualSinglePodWakes() => _manualSinglePodWakeUnits.Clear();

        internal static bool IsUnitEmconCommanded(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed)
                return false;
            var obp = unit._obp;
            if (obp == null)
                return unit.Emcon.Value;

            bool anySearch = false;
            bool anyCommandedOn = false;
            bool anyPendingDisable = false;
            var search = obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    var r = search[i];
                    if (r == null || r.IsDestroyed || IsPointDefenseRadar(unit, r))
                        continue;
                    anySearch = true;
                    if (RequestEnableRef != null && RequestEnableRef(r))
                        return false;
                    if (IsSensorCommandedOn(r))
                        anyCommandedOn = true;
                    if (RequestDisableRef != null && RequestDisableRef(r))
                        anyPendingDisable = true;
                }
            }

            if (anyCommandedOn)
                return false;

            if (_manualSinglePodWakeUnits.Contains(unit.UniqueID))
            {
                var mEcms = obp._ecmSystems;
                bool anyManualPodOn = false;
                if (mEcms != null)
                {
                    for (int i = 0; i < mEcms.Count; i++)
                    {
                        var ecm = mEcms[i];
                        if (ecm != null && !ecm.IsDestroyed &&
                            CarrierLaunchStandby.IsOffensiveCapable(ecm) &&
                            !CarrierLaunchStandby.Contains(ecm) &&
                            IsSensorCommandedOn(ecm))
                        {
                            anyManualPodOn = true;
                            break;
                        }
                    }
                }
                if (anyManualPodOn)
                    return false;
                _manualSinglePodWakeUnits.Remove(unit.UniqueID);
            }

            if (anySearch && anyPendingDisable)
                return true;

            var ecms = obp._ecmSystems;
            if (ecms != null)
            {
                for (int i = 0; i < ecms.Count; i++)
                {
                    var ecm = ecms[i];
                    if (ecm == null || ecm.IsDestroyed || CarrierLaunchStandby.IsSilent(ecm))
                        continue;
                    if (RequestEnableRef != null && RequestEnableRef(ecm))
                        return false;
                }
            }

            return unit.Emcon.Value;
        }

        internal static void ApplyUnitEmcon(ObjectBase unit, bool enableEmcon, bool message)
        {
            if (unit == null || unit.IsDestroyed)
                return;

            unit.setEMCON(enableEmcon, message);
            if (unit._obp == null)
                return;

            if (enableEmcon)
            {
                EwMultiPodAndSurgeManager.OnUnitEmconEnabled(unit);
                var ecms = unit._obp._ecmSystems;
                if (ecms != null)
                {
                    for (int i = 0; i < ecms.Count; i++)
                    {
                        SensorSystemECM ecm = ecms[i];
                        if (ecm == null || ecm.IsDestroyed)
                            continue;

                        if (CarrierLaunchStandby.IsOffensiveCapable(ecm))
                        {
                            ecm._ecm?.ceaseOffensiveJam();
                            CarrierLaunchStandby.Mark(ecm);
                        }
                        else
                        {
                            CarrierLaunchStandby.Release(ecm);
                            ecm.Disable();
                        }
                    }
                }

                var search = unit._obp._searchRadarSystems;
                if (search != null)
                {
                    for (int i = 0; i < search.Count; i++)
                    {
                        SensorSystemRadar r = search[i];
                        if (r != null && !r.IsDestroyed)
                            r.Disable();
                    }
                }
            }
            else
            {
                bool anyAir = false;
                var air = unit._obp._airSearchRadars;
                if (air != null)
                {
                    for (int i = 0; i < air.Count; i++)
                    {
                        SensorSystemRadar r = air[i];
                        if (r != null && !r.IsDestroyed && !r.Inoperable.Value)
                        {
                            r.Enable();
                            anyAir = true;
                        }
                    }
                }
                unit.IsAirSearchRadarsOn.Value = anyAir;

                bool anySurf = false;
                var surf = unit._obp._surfaceSearchRadars;
                if (surf != null)
                {
                    for (int i = 0; i < surf.Count; i++)
                    {
                        SensorSystemRadar r = surf[i];
                        if (r != null && !r.IsDestroyed && !r.Inoperable.Value)
                        {
                            r.Enable();
                            anySurf = true;
                        }
                    }
                }
                unit.IsSurfaceSearchRadarsOn.Value = anySurf;

                var ecms = unit._obp._ecmSystems;
                if (ecms != null)
                {
                    for (int i = 0; i < ecms.Count; i++)
                    {
                        SensorSystemECM ecm = ecms[i];
                        if (ecm != null && !ecm.IsDestroyed && !ecm.Inoperable.Value && ecm._ecm?._ep != null &&
                            (ecm._ecm._ep.CanNoiseJam || ecm._ecm._ep._type != ECMParameters.ECMType.Defensive))
                        {
                            ecm.Enable();
                        }
                    }
                }
            }

        }

        internal static void SetFormationEmcon(ObjectBase referenceShip, bool enableEmcon)
        {
            if (referenceShip is not Vessel || referenceShip.Formation == null)
            {
                if (referenceShip != null && !referenceShip.IsDestroyed)
                {
                    ApplyUnitEmcon(referenceShip, enableEmcon, message: false);
                    NotifyMapOverlayChanged();
                }
                return;
            }

            var list = new List<ObjectBase>(8);
            GetFormationShips(referenceShip, list, out _);
            for (int i = 0; i < list.Count; i++)
            {
                ApplyUnitEmcon(list[i], enableEmcon, message: false);
            }
            NotifyMapOverlayChanged();
        }

        internal static void SetFormationRadarMode(ObjectBase referenceShip, RadarEnergyMode mode, bool wakeFromEmcon)
        {
            if (referenceShip is not Vessel || referenceShip.Formation == null)
                return;

            var list = new List<ObjectBase>(8);
            GetFormationShips(referenceShip, list, out _);
            for (int i = 0; i < list.Count; i++)
            {
                ObjectBase ship = list[i];
                if (wakeFromEmcon && ship.Emcon.Value)
                    ApplyUnitEmcon(ship, false, message: false);

                if (ship._obp != null)
                {
                    EwAutoCrewManager.OnPlayerManualControl(ship, AutoEwKnob.RadarPosture);
                    SetRadarListOverride(ship, ship._obp._searchRadarSystems, mode);
                    SetRadarListOverride(ship, ship._obp._targetingRadarSystems, mode);
                }
            }
            NotifyMapOverlayChanged();
        }

        internal static void ToggleUnitEmcon(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed)
                return;

            ApplyUnitEmcon(unit, !IsUnitEmconCommanded(unit), message: true);
            NotifyMapOverlayChanged();
        }

        internal static void ToggleUnitAirSearchRadars(ObjectBase unit)
        {
            if (unit?._obp?._airSearchRadars == null || unit._obp._airSearchRadars.Count == 0)
                return;

            var list = unit._obp._airSearchRadars;
            bool anyOn = false;
            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r != null && !IsPointDefenseRadar(unit, r) && IsSensorCommandedOn(r))
                {
                    anyOn = true;
                    break;
                }
            }

            bool turnOn = !anyOn;
            bool wasEmcon = IsUnitEmconCommanded(unit);
            if (!turnOn)
                EwDatalinkRelayManager.PreserveRelayAcrossRadarShutoff(unit);
            if (turnOn && unit.Emcon.Value)
            {
                unit.Emcon.Value = false;
                if (unit._ai != null) unit._ai._excludeFromAIRadarRoutine = false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r == null) continue;
                if (turnOn) r.Enable(); else r.Disable();
            }
            unit.IsAirSearchRadarsOn.Value = turnOn;
            if (turnOn && wasEmcon)
                EwDatalinkRelayManager.OnEmconChanged(unit, false);
            NotifyMapOverlayChanged();
        }

        internal static void ToggleUnitSurfaceSearchRadars(ObjectBase unit)
        {
            if (unit?._obp?._surfaceSearchRadars == null || unit._obp._surfaceSearchRadars.Count == 0)
                return;

            var list = unit._obp._surfaceSearchRadars;
            bool anyOn = false;
            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r != null && !IsPointDefenseRadar(unit, r) && IsSensorCommandedOn(r))
                {
                    anyOn = true;
                    break;
                }
            }

            bool turnOn = !anyOn;
            bool wasEmcon = IsUnitEmconCommanded(unit);
            if (!turnOn)
                EwDatalinkRelayManager.PreserveRelayAcrossRadarShutoff(unit);
            if (turnOn && unit.Emcon.Value)
            {
                unit.Emcon.Value = false;
                if (unit._ai != null) unit._ai._excludeFromAIRadarRoutine = false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r == null) continue;
                if (turnOn) r.Enable(); else r.Disable();
            }
            unit.IsSurfaceSearchRadarsOn.Value = turnOn;
            if (turnOn && wasEmcon)
                EwDatalinkRelayManager.OnEmconChanged(unit, false);
            NotifyMapOverlayChanged();
        }

        internal static void ToggleSingleSensor(ObjectBase unit, SensorSystem sensor)
        {
            if (unit == null || unit.IsDestroyed || sensor == null)
                return;

            bool isSilentStandbyEcm = sensor is SensorSystemECM ecmToggle && CarrierLaunchStandby.IsSilent(ecmToggle);
            bool currentlyOn = IsSensorCommandedOn(sensor) && !isSilentStandbyEcm;
            bool turnOn = !currentlyOn;
            bool wasEmcon = IsUnitEmconCommanded(unit);
            if (!turnOn && sensor is SensorSystemRadar)
                EwDatalinkRelayManager.PreserveRelayAcrossRadarShutoff(unit);
            if (turnOn)
            {
                bool isOffensivePod = sensor is SensorSystemECM wakeOff && CarrierLaunchStandby.IsOffensiveCapable(wakeOff);
                if (isOffensivePod)
                    _manualSinglePodWakeUnits.Add(unit.UniqueID);
                if (unit.Emcon.Value)
                {
                    unit.Emcon.Value = false;
                    if (unit._ai != null) unit._ai._excludeFromAIRadarRoutine = false;
                }
                if (sensor is SensorSystemECM wakeEcm)
                    CarrierLaunchStandby.Release(wakeEcm);
                SuppressAutoWakeAllPods = isOffensivePod;
                try
                {
                    sensor.Enable();
                }
                finally
                {
                    SuppressAutoWakeAllPods = false;
                }
                if (wasEmcon)
                    EwDatalinkRelayManager.OnEmconChanged(unit, false);
            }
            else
            {
                if (sensor is SensorSystemECM offEcm && CarrierLaunchStandby.IsOffensiveCapable(offEcm))
                {
                    CarrierLaunchStandby.Release(offEcm);
                    // Re-check if any other offensive pod remains manually woken.
                    bool anyOtherOn = false;
                    var allEcms = unit._obp?._ecmSystems;
                    if (allEcms != null)
                    {
                        for (int i = 0; i < allEcms.Count; i++)
                        {
                            var other = allEcms[i];
                            if (other != null && other != offEcm && !other.IsDestroyed &&
                                CarrierLaunchStandby.IsOffensiveCapable(other) &&
                                !CarrierLaunchStandby.Contains(other) &&
                                IsSensorCommandedOn(other))
                            {
                                anyOtherOn = true;
                                break;
                            }
                        }
                    }
                    if (!anyOtherOn)
                        _manualSinglePodWakeUnits.Remove(unit.UniqueID);
                }
                sensor.Disable();
            }

            if (unit._obp?._airSearchRadars != null && unit._obp._airSearchRadars.Count > 0)
            {
                bool anyAir = false;
                for (int i = 0; i < unit._obp._airSearchRadars.Count; i++)
                {
                    SensorSystemRadar r = unit._obp._airSearchRadars[i];
                    if (r != null && !IsPointDefenseRadar(unit, r) && IsSensorEffectivelyOn(r))
                    {
                        anyAir = true;
                        break;
                    }
                }
                unit.IsAirSearchRadarsOn.Value = anyAir;
            }

            if (unit._obp?._surfaceSearchRadars != null && unit._obp._surfaceSearchRadars.Count > 0)
            {
                bool anySurf = false;
                for (int i = 0; i < unit._obp._surfaceSearchRadars.Count; i++)
                {
                    SensorSystemRadar r = unit._obp._surfaceSearchRadars[i];
                    if (r != null && !IsPointDefenseRadar(unit, r) && IsSensorEffectivelyOn(r))
                    {
                        anySurf = true;
                        break;
                    }
                }
                unit.IsSurfaceSearchRadarsOn.Value = anySurf;
            }

            NotifyMapOverlayChanged();
        }

        internal static void SetMacroRadarMode(RadarEnergyMode mode)
        {
            if (MacroRadarMode == mode)
                return;
            MacroRadarMode = mode;
            StateChanged?.Invoke();
        }

        internal static void SetMacroJammerMode(JammerEnergyMode mode)
        {
            if (MacroJammerMode == mode)
                return;
            MacroJammerMode = mode;
            BumpJammerStateVersion();
            StateChanged?.Invoke();
        }

        internal static void CycleMacroRadarMode()
        {
            MacroRadarMode = MacroRadarMode switch
            {
                RadarEnergyMode.Lpi => RadarEnergyMode.Balanced,
                RadarEnergyMode.Balanced => RadarEnergyMode.BurnThrough,
                _ => RadarEnergyMode.Lpi
            };
            StateChanged?.Invoke();
        }

        internal static void ToggleMacroJammerMode()
        {
            MacroJammerMode = MacroJammerMode == JammerEnergyMode.Wide
                ? JammerEnergyMode.Spot
                : JammerEnergyMode.Wide;
            BumpJammerStateVersion();
            StateChanged?.Invoke();
        }

        internal static void RecordRadarEvalTelemetry(
            ObjectBase radarHost,
            double now,
            int activeJammerCount,
            float jamLossPct,
            float dominantJammerBearingDeg,
            float emiLossPct,
            string emiSourceName,
            string emiVictimRadarName)
        {
            if (radarHost == null || (activeJammerCount <= 0 && emiLossPct < 5f))
                return;

            int uid = radarHost.UniqueID;
            if (!_telemetryByUnitId.TryGetValue(uid, out UnitEwTelemetry tel))
            {
                tel = new UnitEwTelemetry();
                _telemetryByUnitId[uid] = tel;
            }

            tel.UnitRef = radarHost;
            tel.IsPlayerUnit = radarHost.IsPlayerObject;

            if (activeJammerCount > 0)
            {
                if (now - tel.LastJammedTime > 1.5 || jamLossPct >= tel.WorstRangeLossPct)
                {
                    tel.WorstRangeLossPct = jamLossPct;
                    tel.DominantJammerBearingDeg = dominantJammerBearingDeg;
                }
                tel.LastJammedTime = now;
                tel.ActiveJammerCount = activeJammerCount;
            }

            if (emiLossPct >= 5f)
            {
                if (now - tel.LastEmiTime > 1.5 || emiLossPct >= tel.WorstEmiLossPct)
                {
                    tel.WorstEmiLossPct = emiLossPct;
                    tel.EmiSourceName = emiSourceName ?? string.Empty;
                    tel.EmiVictimRadarName = emiVictimRadarName ?? string.Empty;
                }
                tel.LastEmiTime = now;
                if (tel.IsPlayerUnit && now - tel.LastEmiAlertTime >= 30.0)
                {
                    tel.LastEmiAlertTime = now;
                    Globals._mainGameViewModel?.RaiseAlert(
                        radarHost,
                        $"Friendly Interference: {tel.EmiSourceName} is disrupting {tel.EmiVictimRadarName} (-{tel.WorstEmiLossPct:0}%)");
                }
            }
        }

        private static readonly List<SensorSystemECM> _liveJammerScratch = new List<SensorSystemECM>(16);
        private const int MaxElevScratchJammers = 16;
        private static readonly double[] _elevJamBaseNoise = new double[MaxElevScratchJammers];
        private static readonly float[] _elevJamDx = new float[MaxElevScratchJammers];
        private static readonly float[] _elevJamDy = new float[MaxElevScratchJammers];
        private static readonly float[] _elevJamDz = new float[MaxElevScratchJammers];

        /// <summary>
        /// Converts a Unity grid-space horizontal yaw (deg clockwise from +Z) to a normalized [0, 360)
        /// true compass bearing at <paramref name="at"/>, accounting for Sea Power's LCC grid convergence.
        /// </summary>
        internal static float UnityYawToDisplayTrueBearing(float unityYawDeg, GeoPosition at)
        {
            float trueDeg = Utils.UnityYawToTrueHeading(unityYawDeg, at);
            trueDeg %= 360f;
            if (trueDeg < 0f) trueDeg += 360f;
            return trueDeg;
        }

        internal static bool EvaluateLiveIncomingJammers(
            ObjectBase unit,
            SensorSystemRadar radar,
            in RadarEwProfile profile,
            out int activeJammerCount,
            out string dominantSourceName,
            out float dominantBearingDeg,
            out float dominantRangeNm,
            out float corridorLossPct)
        {
            return EvaluateLiveIncomingJammers(
                unit, radar, in profile,
                out activeJammerCount, out dominantSourceName, out dominantBearingDeg,
                out dominantRangeNm, out corridorLossPct,
                out _, out _);
        }

        internal static bool EvaluateLiveIncomingJammers(
            ObjectBase unit,
            SensorSystemRadar radar,
            in RadarEwProfile profile,
            out int activeJammerCount,
            out string dominantSourceName,
            out float dominantBearingDeg,
            out float dominantRangeNm,
            out float corridorLossPct,
            out float dominantElevDeg,
            out float lookUnderLossPct)
        {
            activeJammerCount = 0;
            dominantSourceName = string.Empty;
            dominantBearingDeg = 0f;
            dominantRangeNm = 0f;
            corridorLossPct = 0f;
            dominantElevDeg = 0f;
            lookUnderLossPct = 0f;

            if (unit == null || unit.IsDestroyed)
                return false;

            _liveJammerScratch.Clear();

            List<SensorSystemECM> list = unit._ECMSystemsTryingToJamMe;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    SensorSystemECM j = list[i];
                    if (IsValidIncomingJammer(j, unit))
                        _liveJammerScratch.Add(j);
                }
            }

            List<SensorSystemECM> reg = EwJammerRegistry.ActiveJammers;
            Vector3 unitPos = unit.transform.position;
            for (int i = 0; i < reg.Count; i++)
            {
                SensorSystemECM j = reg[i];
                if (!IsValidIncomingJammer(j, unit) || _liveJammerScratch.Contains(j))
                    continue;

                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(j, j._baseObject, unitPos,
                    out var face, out var ep, out _, out _)) continue;
                if (ep._type == ECMParameters.ECMType.Defensive || !j.Jams.Value)
                    continue;

                Vector3 toUnit = unitPos - face.SensorPosition;
                float distSq = toUnit.sqrMagnitude;
                if (distSq > ep._maxRange * ep._maxRange)
                    continue;

                if (distSq > 1e-4f)
                {
                    float halfCone = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                    if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(j, j._baseObject, unitPos, halfCone + 10f, out _, out _))
                        continue;
                }

                _liveJammerScratch.Add(j);
            }

            RadarParameters rp = radar?._radar?._rp;
            float effJr = rp != null ? Math.Max(SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb), profile.BaseJamResistance) : profile.BaseJamResistance;
            float bw = (rp != null && rp._beamWidth > 0.1f) ? rp._beamWidth : 4.0f;
            double supportNoise = 0.0;
            double lookUnderNoise = 0.0;
            double dominantNoise = -1.0;

            for (int i = 0; i < _liveJammerScratch.Count; i++)
            {
                SensorSystemECM j = _liveJammerScratch[i];
                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(j, j._baseObject, unitPos,
                    out var face, out var ep, out _, out _)) continue;
                if (rp != null && !ep._frequencies.Contains(rp._frequency))
                    continue;

                CachedEcmMeta ecmMeta = GetOrCreateEcmMeta(ep);
                EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                float effRes = EwPhysicsMath.ComputeEffectiveEccmResidual(SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb), effJr, arch);
                if (effRes <= 0f)
                    continue;

                Vector3 delta = face.SensorPosition - unitPos;
                float distSq = delta.sqrMagnitude;
                float bandFactor = 1.0f;
                if (EwConfig.EnableFiniteBandPower)
                {
                    if (ecmMeta != null)
                    {
                        bandFactor = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, j._baseObject, rp != null ? rp._frequency : Globals.Frequency.X_Band, in ecmMeta.Profile);
                    }
                }

                float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                    face, j._baseObject, in ecmProfile, unitPos, includeBankAnd3D: true, out float clampedPeakKw);
                combinedMult *= C2AttackMath.GetRadarEaPowerMultiplier(GetEffectiveEaMode(j._baseObject));
                double noise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                    clampedPeakKw * combinedMult, ep._gainFactor, effRes, bandFactor, 1.0, distSq);
                if (noise <= 0.0)
                    continue;

                activeJammerCount++;
                supportNoise = Globals._useCombinedJammers
                    ? supportNoise + noise
                    : Math.Max(supportNoise, noise);

                double luNoise = noise;
                if (EwConfig.Enable3DJammingVectors && rp != null)
                {
                    float lookUnderAtten = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(
                        delta.x, 0f, delta.z,
                        delta.x, delta.y, delta.z,
                        bw, in profile);
                    luNoise = noise * lookUnderAtten;
                }
                lookUnderNoise = Globals._useCombinedJammers
                    ? lookUnderNoise + luNoise
                    : Math.Max(lookUnderNoise, luNoise);

                if (noise > dominantNoise)
                {
                    dominantNoise = noise;
                    dominantSourceName = $"{j._baseObject.DisplayNameShort} ({j.DisplayName.Value})";
                    float distM = Mathf.Sqrt(distSq) * (float)EwPhysicsMath.UnityToMeters;
                    dominantRangeNm = distM / 1852f;
                    float brg = Mathf.Atan2(delta.x, delta.z) * 57.29578f;
                    if (brg < 0f) brg += 360f;
                    dominantBearingDeg = brg;
                    float horiz = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
                    dominantElevDeg = Mathf.Atan2(delta.y, horiz > 1e-4f ? horiz : 1e-4f) * 57.29578f;
                }
            }

            if (activeJammerCount > 0 && rp != null && supportNoise > 0.0)
            {
                const double refRcs = 50.0;
                double fourPiCubed = Math.Pow(Math.PI * 4.0, 3.0);
                double baseDetM = Math.Pow(
                    (rp._peakPower * 1000.0 * (rp._gainFactor * rp._gainFactor) * (rp._waveLength * rp._waveLength) * refRcs) /
                    (Globals.RcsValues._minDetectableReturnPowerRadar * 1000.0 * fourPiCubed), 0.25);
                double maxRangeM = Math.Min(baseDetM, rp._maxRange * EwPhysicsMath.UnityToMeters);
                if (maxRangeM > 1.0)
                {
                    RadarEnergyMode effMode = GetEffectiveRadarMode(unit, radar, in profile);
                    EwPhysicsMath.ComputeRadarModeFactors(effMode, in profile, targetInJamCorridor: true, out float sigMult, out float rngMult, out _);
                    double btM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                        supportNoise,
                        0.0,
                        refRcs,
                        rp._peakPower * sigMult,
                        rp._gainFactor,
                        Globals.RcsValues._jamToSignalBurnThroughRatio,
                        1.0,
                        maxRangeM * rngMult);
                    if (btM < maxRangeM)
                        corridorLossPct = (float)((1.0 - btM / maxRangeM) * 100.0);

                    if (lookUnderNoise > 0.0)
                    {
                        double luBtM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                            lookUnderNoise,
                            0.0,
                            refRcs,
                            rp._peakPower * sigMult,
                            rp._gainFactor,
                            Globals.RcsValues._jamToSignalBurnThroughRatio,
                            1.0,
                            maxRangeM * rngMult);
                        if (luBtM < maxRangeM)
                            lookUnderLossPct = (float)((1.0 - luBtM / maxRangeM) * 100.0);
                    }
                }
            }

            // Keep the crew's recent scan history separate from this radar's live spectrum.
            _liveJammerScratch.Clear();
            return activeJammerCount > 0;
        }

        internal struct IncomingJammerSnapshot
        {
            internal int HostUid;
            internal string SourceName;
            internal float RangeNm;
            internal float AltFeet;
            internal float BearingDeg;
            internal float ElevDeg;
            internal bool IsAirborne;
            internal EcmArchitecture Architecture;
            internal double NoiseScore;
        }

        internal static void CollectIncomingJammersAndAltSlices(
            ObjectBase unit,
            SensorSystemRadar radar,
            in RadarEwProfile profile,
            IncomingJammerSnapshot[] into,
            out int count,
            out float baseRangeNm,
            out float highAirLossPct,
            out float midAirLossPct,
            out float seaLevelLossPct,
            float[] outElevRangeNm = null,
            float elevStepDeg = 0.5f)
        {
            count = 0;
            baseRangeNm = 0f;
            highAirLossPct = 0f;
            midAirLossPct = 0f;
            seaLevelLossPct = 0f;

            if (unit == null || unit.IsDestroyed || into == null || into.Length == 0)
            {
                if (outElevRangeNm != null)
                {
                    for (int e = 0; e < outElevRangeNm.Length; e++)
                        outElevRangeNm[e] = 0f;
                }
                return;
            }

            RadarParameters rp = radar?._radar?._rp;
            float rawBaseRangeNm = rp != null ? rp._maxRange * (float)EwPhysicsMath.UnityToMeters / 1852f : 0f;
            float clearRangeNm = rawBaseRangeNm;
            if (rp != null && rawBaseRangeNm > 0f)
            {
                RadarEnergyMode clearMode = GetEffectiveRadarMode(unit, radar, in profile);
                EwPhysicsMath.ComputeRadarModeFactors(clearMode, in profile, targetInJamCorridor: false, out _, out float clearRngMult, out _);
                clearRangeNm = rawBaseRangeNm * clearRngMult;
                baseRangeNm = clearRangeNm;
            }

            float maxElevDeg = profile.Is3DPencilBeam ? 64f : Mathf.Clamp(profile.VerticalBeamWidthDeg, 15f, 64f);
            if (outElevRangeNm != null)
            {
                for (int e = 0; e < outElevRangeNm.Length; e++)
                {
                    float deg = e * elevStepDeg;
                    outElevRangeNm[e] = (rp != null && deg <= maxElevDeg) ? clearRangeNm : 0f;
                }
            }

            _liveJammerScratch.Clear();
            List<SensorSystemECM> list = unit._ECMSystemsTryingToJamMe;
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    SensorSystemECM j = list[i];
                    if (IsValidIncomingJammer(j, unit))
                        _liveJammerScratch.Add(j);
                }
            }

            List<SensorSystemECM> reg = EwJammerRegistry.ActiveJammers;
            Vector3 unitPos = unit.transform.position;
            for (int i = 0; i < reg.Count; i++)
            {
                SensorSystemECM j = reg[i];
                if (!IsValidIncomingJammer(j, unit) || _liveJammerScratch.Contains(j))
                    continue;

                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(j, j._baseObject, unitPos,
                    out var face, out var ep, out _, out _)) continue;
                if (ep._type == ECMParameters.ECMType.Defensive || !j.Jams.Value)
                    continue;

                Vector3 toUnit = unitPos - face.SensorPosition;
                float distSq = toUnit.sqrMagnitude;
                if (distSq > ep._maxRange * ep._maxRange)
                    continue;

                if (distSq > 1e-4f)
                {
                    float halfCone = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                    if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(j, j._baseObject, unitPos, halfCone + 10f, out _, out _))
                        continue;
                }

                _liveJammerScratch.Add(j);
            }

            float effJr = rp != null ? Math.Max(SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb), profile.BaseJamResistance) : profile.BaseJamResistance;
            float bw = (rp != null && rp._beamWidth > 0.1f) ? rp._beamWidth : 4.0f;

            // Pass 1: collect up to into.Length strongest unique hostile jammer hosts
            Vector3 domDelta = Vector3.zero;
            double domScore = -1.0;

            for (int i = 0; i < _liveJammerScratch.Count; i++)
            {
                SensorSystemECM j = _liveJammerScratch[i];
                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(j, j._baseObject, unitPos,
                    out var face, out var ep, out _, out _)) continue;
                if (rp != null && !ep._frequencies.Contains(rp._frequency))
                    continue;

                CachedEcmMeta ecmMeta = GetOrCreateEcmMeta(ep);
                EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                float effRes = EwPhysicsMath.ComputeEffectiveEccmResidual(SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb), effJr, arch);
                if (effRes <= 0f)
                    continue;

                Vector3 delta = face.SensorPosition - unitPos;
                float distSq = delta.sqrMagnitude;
                float bandFactor = 1.0f;
                if (EwConfig.EnableFiniteBandPower && ecmMeta != null)
                {
                    bandFactor = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(
                        face, j._baseObject, rp != null ? rp._frequency : Globals.Frequency.X_Band, in ecmMeta.Profile);
                }

                float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                    face, j._baseObject, in ecmProfile, unitPos, includeBankAnd3D: true, out float clampedPeakKw);
                combinedMult *= C2AttackMath.GetRadarEaPowerMultiplier(GetEffectiveEaMode(j._baseObject));
                double noise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                    clampedPeakKw * combinedMult, ep._gainFactor, effRes, bandFactor, 1.0, distSq);
                if (noise <= 0.0)
                    continue;

                int hostUid = j._baseObject.UniqueID;
                int existingIdx = -1;
                for (int k = 0; k < count; k++)
                {
                    if (into[k].HostUid == hostUid)
                    {
                        existingIdx = k;
                        break;
                    }
                }

                if (existingIdx >= 0)
                {
                    into[existingIdx].NoiseScore = Globals._useCombinedJammers
                        ? into[existingIdx].NoiseScore + noise
                        : Math.Max(into[existingIdx].NoiseScore, noise);
                    if (into[existingIdx].NoiseScore > domScore)
                    {
                        domScore = into[existingIdx].NoiseScore;
                        domDelta = delta;
                    }
                    continue;
                }

                float horiz = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
                float rangeNm = horiz * (float)EwPhysicsMath.UnityToMeters / 1852f;
                float altFeet = (j._baseObject is Aircraft ac) ? ac.getHeightInFeet() : Math.Max(0f, j.SensorPosition.y * (float)EwPhysicsMath.UnityToMeters / 0.3048f);
                float brg = Mathf.Atan2(delta.x, delta.z) * 57.29578f;
                if (brg < 0f) brg += 360f;
                float elevDeg = Mathf.Atan2(delta.y, horiz > 1e-4f ? horiz : 1e-4f) * 57.29578f;

                var snap = new IncomingJammerSnapshot
                {
                    HostUid = hostUid,
                    SourceName = j._baseObject.DisplayNameShort ?? j.DisplayName.Value ?? "Jammer",
                    RangeNm = rangeNm,
                    AltFeet = altFeet,
                    BearingDeg = brg,
                    ElevDeg = elevDeg,
                    IsAirborne = j._baseObject is Aircraft || j._baseObject is Helicopter,
                    Architecture = arch,
                    NoiseScore = noise
                };

                if (count < into.Length)
                {
                    into[count++] = snap;
                }
                else
                {
                    int minIdx = 0;
                    for (int k = 1; k < count; k++)
                    {
                        if (into[k].NoiseScore < into[minIdx].NoiseScore)
                            minIdx = k;
                    }
                    if (noise > into[minIdx].NoiseScore)
                        into[minIdx] = snap;
                }

                if (noise > domScore)
                {
                    domScore = noise;
                    domDelta = delta;
                }
            }

            // Sort descending by NoiseScore (insertion sort on <= 3 items)
            for (int a = 0; a < count - 1; a++)
            {
                for (int b = a + 1; b < count; b++)
                {
                    if (into[b].NoiseScore > into[a].NoiseScore)
                    {
                        IncomingJammerSnapshot tmp = into[a];
                        into[a] = into[b];
                        into[b] = tmp;
                    }
                }
            }

            // Pass 2: Evaluate 3 altitude slices on dominant jammer's azimuth
            if (count > 0 && rp != null)
            {
                float domHoriz = Mathf.Sqrt(domDelta.x * domDelta.x + domDelta.z * domDelta.z);
                if (domHoriz < 1f) domHoriz = 1f;
                float highAltUnity = Math.Max(domDelta.y, 30000f * 0.3048f / (float)EwPhysicsMath.UnityToMeters);
                float midAltUnity = 10000f * 0.3048f / (float)EwPhysicsMath.UnityToMeters;

                double highNoise = 0.0;
                double midNoise = 0.0;
                double seaNoise = 0.0;
                int elevScratchCount = 0;

                for (int i = 0; i < _liveJammerScratch.Count; i++)
                {
                    SensorSystemECM j = _liveJammerScratch[i];
                    if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(j, j._baseObject, unitPos,
                        out var face, out var ep, out _, out _)) continue;
                    if (!ep._frequencies.Contains(rp._frequency))
                        continue;

                    CachedEcmMeta ecmMeta = GetOrCreateEcmMeta(ep);
                    EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                    EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                    float effRes = EwPhysicsMath.ComputeEffectiveEccmResidual(SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb), effJr, arch);
                    if (effRes <= 0f)
                        continue;

                    Vector3 delta = face.SensorPosition - unitPos;
                    float distSq = delta.sqrMagnitude;
                    float bandFactor = EwConfig.EnableFiniteBandPower && ecmMeta != null
                        ? EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, j._baseObject, rp._frequency, in ecmMeta.Profile)
                        : 1.0f;

                    float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                        face, j._baseObject, in ecmProfile, unitPos, includeBankAnd3D: true, out float clampedPeakKw);
                    combinedMult *= C2AttackMath.GetRadarEaPowerMultiplier(GetEffectiveEaMode(j._baseObject));
                    double baseN = EwPhysicsMath.ComputeStandoffNoiseFactor(
                        clampedPeakKw * combinedMult, ep._gainFactor, effRes, bandFactor, 1.0, distSq);
                    if (baseN <= 0.0)
                        continue;

                    if (outElevRangeNm != null && elevScratchCount < MaxElevScratchJammers)
                    {
                        _elevJamBaseNoise[elevScratchCount] = baseN;
                        _elevJamDx[elevScratchCount] = delta.x;
                        _elevJamDy[elevScratchCount] = delta.y;
                        _elevJamDz[elevScratchCount] = delta.z;
                        elevScratchCount++;
                    }

                    float attHigh = EwConfig.Enable3DJammingVectors
                        ? AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(domDelta.x, highAltUnity, domDelta.z, delta.x, delta.y, delta.z, bw, in profile)
                        : 1.0f;
                    float attMid = EwConfig.Enable3DJammingVectors
                        ? AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(domDelta.x, midAltUnity, domDelta.z, delta.x, delta.y, delta.z, bw, in profile)
                        : 1.0f;
                    float attSea = EwConfig.Enable3DJammingVectors
                        ? AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(domDelta.x, 0f, domDelta.z, delta.x, delta.y, delta.z, bw, in profile)
                        : 1.0f;

                    if (Globals._useCombinedJammers)
                    {
                        highNoise += baseN * attHigh;
                        midNoise += baseN * attMid;
                        seaNoise += baseN * attSea;
                    }
                    else
                    {
                        highNoise = Math.Max(highNoise, baseN * attHigh);
                        midNoise = Math.Max(midNoise, baseN * attMid);
                        seaNoise = Math.Max(seaNoise, baseN * attSea);
                    }
                }

                const double refRcs = 50.0;
                double fourPiCubed = Math.Pow(Math.PI * 4.0, 3.0);
                double baseDetM = Math.Pow(
                    (rp._peakPower * 1000.0 * (rp._gainFactor * rp._gainFactor) * (rp._waveLength * rp._waveLength) * refRcs) /
                    (Globals.RcsValues._minDetectableReturnPowerRadar * 1000.0 * fourPiCubed), 0.25);
                double maxRangeM = Math.Min(baseDetM, rp._maxRange * EwPhysicsMath.UnityToMeters);
                if (maxRangeM > 1.0)
                {
                    RadarEnergyMode effMode = GetEffectiveRadarMode(unit, radar, in profile);
                    EwPhysicsMath.ComputeRadarModeFactors(effMode, in profile, targetInJamCorridor: true, out float sigMult, out float rngMult, out _);

                    if (highNoise > 0.0)
                    {
                        double bt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                            highNoise, 0.0, refRcs, rp._peakPower * sigMult, rp._gainFactor,
                            Globals.RcsValues._jamToSignalBurnThroughRatio, 1.0, maxRangeM * rngMult);
                        if (bt < maxRangeM) highAirLossPct = (float)((1.0 - bt / maxRangeM) * 100.0);
                    }
                    if (midNoise > 0.0)
                    {
                        double bt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                            midNoise, 0.0, refRcs, rp._peakPower * sigMult, rp._gainFactor,
                            Globals.RcsValues._jamToSignalBurnThroughRatio, 1.0, maxRangeM * rngMult);
                        if (bt < maxRangeM) midAirLossPct = (float)((1.0 - bt / maxRangeM) * 100.0);
                    }
                    if (seaNoise > 0.0)
                    {
                        double bt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                            seaNoise, 0.0, refRcs, rp._peakPower * sigMult, rp._gainFactor,
                            Globals.RcsValues._jamToSignalBurnThroughRatio, 1.0, maxRangeM * rngMult);
                        if (bt < maxRangeM) seaLevelLossPct = (float)((1.0 - bt / maxRangeM) * 100.0);
                    }

                    if (outElevRangeNm != null && elevScratchCount > 0)
                    {
                        for (int e = 0; e < outElevRangeNm.Length; e++)
                        {
                            float deg = e * elevStepDeg;
                            if (deg > maxElevDeg)
                                continue;

                            float rayY = domHoriz * Mathf.Tan(deg * Mathf.Deg2Rad);
                            double elevNoise = 0.0;
                            for (int s = 0; s < elevScratchCount; s++)
                            {
                                float att = EwConfig.Enable3DJammingVectors
                                    ? AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(
                                        domDelta.x, rayY, domDelta.z,
                                        _elevJamDx[s], _elevJamDy[s], _elevJamDz[s],
                                        bw, in profile)
                                    : 1.0f;
                                double contrib = _elevJamBaseNoise[s] * att;
                                elevNoise = Globals._useCombinedJammers
                                    ? (elevNoise + contrib)
                                    : Math.Max(elevNoise, contrib);
                            }

                            if (elevNoise > 0.0)
                            {
                                double bt = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                                    elevNoise, 0.0, refRcs, rp._peakPower * sigMult, rp._gainFactor,
                                    Globals.RcsValues._jamToSignalBurnThroughRatio, 1.0, maxRangeM * rngMult);
                                float ratio = (float)Math.Min(1.0, Math.Max(0.0, bt / maxRangeM));
                                outElevRangeNm[e] = rawBaseRangeNm * ratio;
                            }
                            else
                            {
                                outElevRangeNm[e] = clearRangeNm;
                            }
                        }
                    }
                }
            }

            _liveJammerScratch.Clear();
        }

        internal static bool EvaluateLiveFriendlyEmi(
            ObjectBase unit,
            out string emiSourceName,
            out string emiVictimRadarName,
            out float emiBearingDeg,
            out float emiRangeNm,
            out float emiLossPct,
            SensorSystemRadar onlyRadar = null)
        {
            emiSourceName = string.Empty;
            emiVictimRadarName = string.Empty;
            emiBearingDeg = 0f;
            emiRangeNm = 0f;
            emiLossPct = 0f;

            if (!EwConfig.EnableMod || !EwConfig.EnableFriendlyCoBandEmi ||
                unit == null || unit.IsDestroyed || unit._taskforce == null || unit._obp == null)
            {
                return false;
            }

            List<SensorSystemRadar> searchRadars = unit._obp._searchRadarSystems;
            if (searchRadars == null || searchRadars.Count == 0)
                return false;

            List<SensorSystemECM> allActive = EwJammerRegistry.ActiveJammers;
            if (allActive == null || allActive.Count == 0)
                return false;

            Vector3 unitPos = unit.transform.position;
            float worstLossPct = 0f;

            for (int rIdx = 0; rIdx < searchRadars.Count; rIdx++)
            {
                SensorSystemRadar r = searchRadars[rIdx];
                if (onlyRadar != null && r != onlyRadar)
                    continue;
                if (r == null || !IsSensorEffectivelyOn(r) || IsPointDefenseRadar(unit, r) || r._radar?._rp == null)
                    continue;

                RadarParameters rp = r._radar._rp;
                CachedRadarMeta meta = GetOrCreateRadarMeta(rp, isTargetingRadar: false);
                float legacyJr = SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb);
                RadarEwProfile profile = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, legacyJr);
                float effJr = Math.Max(legacyJr, profile.BaseJamResistance);

                double totalEmiNoise = 0.0;
                double bestSrcNoise = 0.0;
                string bestSrcName = string.Empty;
                float bestSrcBrg = 0f;
                float bestSrcRangeNm = 0f;

                for (int jIdx = 0; jIdx < allActive.Count; jIdx++)
                {
                    SensorSystemECM fj = allActive[jIdx];
                    if (fj == null || EwReceiverModel.InPause(fj) || !IsSensorEffectivelyOn(fj) || fj._ecm?._ep == null ||
                        fj._baseObject == null || fj._baseObject._taskforce != unit._taskforce)
                    {
                        continue;
                    }

                    if (GetEffectiveEaMode(fj._baseObject) == AirborneEaMode.C2Attack && !IsPrimaryC2Frequency(rp._frequency)) continue;
                    if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(fj, fj._baseObject, unitPos,
                        out var face, out var ep, out _, out _)) continue;
                    bool isOff = fj.Jams.Value &&
                        (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal);
                    if (!isOff || !ep._frequencies.Contains(rp._frequency))
                        continue;

                    CachedEcmMeta ecmMeta = GetOrCreateEcmMeta(ep);
                    EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                    EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                    float effRes = EwPhysicsMath.ComputeEffectiveEccmResidual(SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb), effJr, arch);
                    if (effRes <= 0f)
                        continue;

                    float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                        face, fj._baseObject, in ecmProfile, unitPos, includeBankAnd3D: fj._baseObject != unit, out float clampedPeakKw);
                    float radPowerKw = clampedPeakKw * combinedMult;
                    if (radPowerKw <= 0f)
                        continue;

                    float bandFactor = 1.0f;
                    if (EwConfig.EnableFiniteBandPower && ecmMeta != null)
                    {
                        bandFactor = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, fj._baseObject, rp._frequency, in ecmMeta.Profile);
                    }

                    double noise;
                    float distSq = 0f;
                    Vector3 toFj = Vector3.zero;
                    if (fj._baseObject == unit)
                    {
                        noise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                            radPowerKw, ep._gainFactor, effRes, bandFactor, profile.OwnShipBlankingFactor, 2.0);
                    }
                    else
                    {
                        toFj = face.SensorPosition - unitPos;
                        distSq = toFj.sqrMagnitude;
                        if (distSq > ep._maxRange * ep._maxRange)
                            continue;

                        float distUnity = Mathf.Sqrt(distSq);
                        float horizon = RadarCalculator.getRadarHorizon(face.SensorPosition.y, r.SensorPosition.y, visual: false, 0f);
                        if (distUnity > horizon)
                            continue;

                        float halfFov = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                        float angleDeg = EwMultiPodAndSurgeManager.GetBestBeamAngleDeg(fj, fj._baseObject, unitPos, use3DAngle: true);
                        float jammerTxFactor = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(angleDeg, halfFov, arch);

                        if (!EwMultiPodAndSurgeManager.IsJammerFocusedOnBand(fj, fj._baseObject, rp._frequency))
                            jammerTxFactor *= 0.003f;

                        if (jammerTxFactor <= 0f)
                            continue;

                        float radarElevAtten = 1.0f;
                        if (EwConfig.Enable3DJammingVectors)
                        {
                            float bw = rp._beamWidth > 0.1f ? rp._beamWidth : 4.0f;
                            radarElevAtten = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(
                                toFj.x, 0f, toFj.z,
                                toFj.x, toFj.y, toFj.z,
                                bw, in profile);
                        }

                        noise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                            radPowerKw, ep._gainFactor, effRes, bandFactor, jammerTxFactor * radarElevAtten, distSq);
                    }

                    if (noise > 0.0)
                    {
                        totalEmiNoise += noise;
                        if (noise > bestSrcNoise)
                        {
                            bestSrcNoise = noise;
                            bestSrcName = fj._baseObject.DisplayNameShort ?? fj.DisplayName.Value ?? "Friendly Jammer";
                            if (distSq > 1e-4f)
                            {
                                bestSrcRangeNm = Mathf.Sqrt(distSq) * (float)EwPhysicsMath.UnityToMeters / 1852f;
                                float brg = Mathf.Atan2(toFj.x, toFj.z) * 57.29578f;
                                if (brg < 0f) brg += 360f;
                                bestSrcBrg = brg;
                            }
                            else
                            {
                                bestSrcRangeNm = 0f;
                                bestSrcBrg = 0f;
                            }
                        }
                    }
                }

                if (totalEmiNoise > 0.0)
                {
                    const double refRcs = 50.0;
                    double fourPiCubed = Math.Pow(Math.PI * 4.0, 3.0);
                    double baseDetM = Math.Pow(
                        (rp._peakPower * 1000.0 * (rp._gainFactor * rp._gainFactor) * (rp._waveLength * rp._waveLength) * refRcs) /
                        (Globals.RcsValues._minDetectableReturnPowerRadar * 1000.0 * fourPiCubed), 0.25);
                    double maxRangeM = Math.Min(baseDetM, rp._maxRange * EwPhysicsMath.UnityToMeters);
                    if (maxRangeM > 1.0)
                    {
                        RadarEnergyMode effMode = GetEffectiveRadarMode(unit, r, in profile);
                        EwPhysicsMath.ComputeRadarModeFactors(effMode, in profile, targetInJamCorridor: true, out float sigMult, out float rngMult, out _);
                        double btM = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                            totalEmiNoise,
                            0.0,
                            refRcs,
                            rp._peakPower * sigMult,
                            rp._gainFactor,
                            Globals.RcsValues._jamToSignalBurnThroughRatio,
                            1.0,
                            maxRangeM * rngMult);
                        if (btM < maxRangeM)
                        {
                            float lossPct = (float)((1.0 - btM / maxRangeM) * 100.0);
                            if (lossPct > worstLossPct)
                            {
                                worstLossPct = lossPct;
                                emiSourceName = bestSrcName;
                                emiVictimRadarName = r.DisplayName.Value ?? rp._systemName ?? "Radar";
                                emiBearingDeg = bestSrcBrg;
                                emiRangeNm = bestSrcRangeNm;
                            }
                        }
                    }
                }
            }

            emiLossPct = worstLossPct;
            return worstLossPct >= 5f;
        }

        private static bool IsValidIncomingJammer(SensorSystemECM j, ObjectBase victim)
        {
            return j != null && !EwReceiverModel.InPause(j) &&
                   IsJammerRadiatingNoise(j) && j.Jams.Value &&
                   j._baseObject != null &&
                   !j._baseObject.IsDestroyed &&
                j._baseObject._taskforce != victim._taskforce &&
                GetEffectiveEaMode(j._baseObject) != AirborneEaMode.C2Attack;
        }

        internal static bool TryGetTelemetry(int unitId, out UnitEwTelemetry telemetry)
        {
            return _telemetryByUnitId.TryGetValue(unitId, out telemetry);
        }

        internal static void GetJammedOrEmiPlayerUnits(List<ObjectBase> reusableList, double now)
        {
            reusableList.Clear();
            foreach (var kv in _telemetryByUnitId)
            {
                UnitEwTelemetry tel = kv.Value;
                if (tel.UnitRef == null || tel.UnitRef.IsDestroyed || !tel.UnitRef.IsPlayerObject)
                    continue;

                if (tel.IsCurrentlyJammed(now) || tel.HasCurrentEmi(now))
                {
                    reusableList.Add(tel.UnitRef);
                }
            }
        }

        internal static Dictionary<int, UnitEwTelemetry> GetAllTelemetryUnsafe() => _telemetryByUnitId;

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            if (UiFocusedUnit == unit) UiFocusedUnit = null;
            _defaultEaModes.Remove(uid);
            _perUnitEaModes.Remove(uid);
            _manualEaModeUnits.Remove(uid);
            _perUnitJammerOverrides.Remove(uid);
            _perUnitJammerFocusBands.Remove(uid);
            _perUnitPodStrategies.Remove(uid);
            _airframeBusCache.Remove(uid);
            _telemetryByUnitId.Remove(uid);

            _keysToRemove.Clear();
            foreach (long key in _perRadarOverrides.Keys)
            {
                if ((int)(key >> 32) == uid)
                    _keysToRemove.Add(key);
            }
            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _perRadarOverrides.Remove(_keysToRemove[i]);
            }
            _keysToRemove.Clear();
        }
    }
}
