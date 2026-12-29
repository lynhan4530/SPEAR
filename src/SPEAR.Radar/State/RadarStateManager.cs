#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game.Chaff;
using SPEAR.Radar.Data;
using SPEAR.Radar.UI;
using UnityEngine;

namespace SPEAR.Radar.State
{
    internal sealed class CachedRadarMeta
    {
        internal RadarProfile Profile;
        internal float OriginalIniLookDownMult = 1f;
        internal string SectionName = string.Empty;
    }

    internal struct FcrCoastEntry
    {
        internal bool IsCoasting;
        internal double CoastStartSec;
        internal double LastSeenMissionSec;
        internal int HostTaskforceHash;
        internal string TargetName;
        internal string RadarName;
    }

    internal struct RadarTrackEvalEntry
    {
        internal float R0Meters;
        internal float RFinalMeters;
        internal float DistMeters;
        internal float BroadenedBeamWidthDeg;
        internal bool IsJammed;
        internal float SigmaThetaDeg;
        internal float SigmaRangeMeters;
        internal bool Has3DAltitude;
        internal double EvalMissionSec;
    }

    internal sealed class RadarContactRecord
    {
        internal string RadarName = string.Empty;
        internal string TargetName = string.Empty;
        internal int TargetUid;
        internal int TargetAltFt;
        internal RadarTargetDomain Domain;
        internal float DistNm;
        internal float R0Nm;
        internal float RJamNm;
        internal float ClutterMult = 1f;
        internal float ChaffClutterMult = 1f;
        internal float ChaffAttenDb;
        internal float MultipathMult = 1f;
        internal float WeatherMult = 1f;
        internal float WaveFactor = 1f;
        internal float RadialKt;
        internal float ScanMult = 1f;
        internal float ElevationMult = 1f;
        internal float OffBoresightDeg;
        internal float ElevationDeg;
        internal float FinalNm;
        internal float SigmaBrgDeg;
        internal float SigmaRngM;
        internal bool Has3DAltitude = true;
        internal bool IsNotched;
        internal bool IsWaveShadowed;
        internal bool IsChaffDegraded;
        internal bool IsFcrCoasting;
        internal bool IsZenithBlind;
        internal bool IsForeAftBlind;
        internal bool IsScanLossDegraded;
        internal double LastTime;
    }

    internal static class RadarStateManager
    {
        internal static readonly RadarProfileCatalog Catalog = new RadarProfileCatalog();

        private static ConditionalWeakTable<RadarParameters, CachedRadarMeta> _metaCache =
            new ConditionalWeakTable<RadarParameters, CachedRadarMeta>();

        // Persists each radar's original INI _lookDownMultiplier across profile reloads so
        // Reload Profiles never reclassifies neutralized (1.0f) radars as ModernDigitalPd.
        private static ConditionalWeakTable<RadarParameters, StrongBox<float>> _originalIniLookDown =
            new ConditionalWeakTable<RadarParameters, StrongBox<float>>();

        private static readonly CompositeKeyTable<FcrCoastEntry> _fcrCoast =
            new CompositeKeyTable<FcrCoastEntry>(64, indexHighKey: true);

        private static readonly CompositeKeyTable<RadarTrackEvalEntry> _trackEvals =
            new CompositeKeyTable<RadarTrackEvalEntry>(128, indexHighKey: true);

        private static readonly CompositeKeyTable<double> _tmaSeedLastSec =
            new CompositeKeyTable<double>(64, indexHighKey: false);

        private static readonly Dictionary<long, RadarContactRecord> _selectedContacts =
            new Dictionary<long, RadarContactRecord>(64);

        private static readonly AccessTools.FieldRef<CloudsManager, CloudParameters> RefCloudParams =
            AccessTools.FieldRefAccess<CloudsManager, CloudParameters>("_cloudParameters");

        private static double _cachedEnvTime = double.NegativeInfinity;
        private static EnvironmentSnapshot _cachedEnv;

        internal static int RegisteredRadarCount;
        internal static int LookdownEvents;
        internal static int DopplerNotchEvents;
        internal static int MultipathEvents;
        internal static int WaveShadowEvents;
        internal static int SurfaceSeaClutterEvents;
        internal static int WeatherAttenEvents;
        internal static int ChaffClutterEvents;
        internal static int FcrCoastEvents;
        internal static int FcrBreakEvents;
        internal static int ScanLossEvents;
        internal static int ZenithBlindEvents;
        internal static int Altitude2DMaskedEvents;
        internal static int FcrTightLockEvents;
        internal static int DatalinkCueUncertaintyEvents;

        private static int _lastSelectedUnitUid;

        internal static int ActiveFcrCoastCount => _fcrCoast.Count;
        internal static EnvironmentSnapshot LastEnvironment => _cachedEnv;

        internal static void ClearMissionState()
        {
            _fcrCoast.Clear();
            _trackEvals.Clear();
            _tmaSeedLastSec.Clear();
            _selectedContacts.Clear();
            _lastSelectedUnitUid = 0;
            _cachedEnvTime = double.NegativeInfinity;
            LookdownEvents = 0;
            DopplerNotchEvents = 0;
            MultipathEvents = 0;
            WaveShadowEvents = 0;
            SurfaceSeaClutterEvents = 0;
            WeatherAttenEvents = 0;
            ChaffClutterEvents = 0;
            FcrCoastEvents = 0;
            FcrBreakEvents = 0;
            ScanLossEvents = 0;
            ZenithBlindEvents = 0;
            Altitude2DMaskedEvents = 0;
            FcrTightLockEvents = 0;
            DatalinkCueUncertaintyEvents = 0;
            if (!SPEAR.Seeker.SeekerPlugin.IsActive)
                ChaffCloudRegistry.ClearAll();
        }

        internal static void ClearRadarMetaCache()
        {
            _metaCache = new ConditionalWeakTable<RadarParameters, CachedRadarMeta>();
            RegisteredRadarCount = 0;
        }

        internal static void ClearAllCaches()
        {
            _metaCache = new ConditionalWeakTable<RadarParameters, CachedRadarMeta>();
            _originalIniLookDown = new ConditionalWeakTable<RadarParameters, StrongBox<float>>();
            _fcrCoast.Clear();
            _trackEvals.Clear();
            _tmaSeedLastSec.Clear();
            _selectedContacts.Clear();
            _lastSelectedUnitUid = 0;
            RegisteredRadarCount = 0;
        }

        private static readonly List<long> _pruneKeys = new List<long>(16);

        internal static void RemoveUnit(ObjectBase unit)
        {
            if (unit == null)
                return;

            RemoveTarget(unit.UniqueID);

            if (unit.UniqueID == _lastSelectedUnitUid)
            {
                _selectedContacts.Clear();
                _lastSelectedUnitUid = 0;
            }

            if (unit is WeaponBase || unit._obp == null || (_fcrCoast.Count == 0 && _trackEvals.Count == 0))
                return;

            var targetingRadars = unit._obp._targetingRadarSystems;
            if (targetingRadars != null)
            {
                for (int i = 0; i < targetingRadars.Count; i++)
                {
                    SensorSystemRadar radar = targetingRadars[i];
                    if (radar == null)
                        continue;
                    int rId = radar.GetHashCode();
                    if (_fcrCoast.Count > 0)
                        _fcrCoast.RemoveByHighKey(rId);
                    if (_trackEvals.Count > 0)
                        _trackEvals.RemoveByHighKey(rId);
                }
            }

            var searchRadars = unit._obp._searchRadarSystems;
            if (searchRadars != null && _trackEvals.Count > 0)
            {
                for (int i = 0; i < searchRadars.Count; i++)
                {
                    SensorSystemRadar radar = searchRadars[i];
                    if (radar == null)
                        continue;
                    _trackEvals.RemoveByHighKey(radar.GetHashCode());
                }
            }
        }

        internal static void RemoveTarget(int targetUid)
        {
            if (targetUid == 0)
                return;

            if (_fcrCoast.Count > 0)
                _fcrCoast.RemoveByLowKey(targetUid);

            if (_trackEvals.Count > 0)
                _trackEvals.RemoveByLowKey(targetUid);

            if (_tmaSeedLastSec.Count > 0)
                _tmaSeedLastSec.RemoveByLowKey(targetUid);

            if (_selectedContacts.Count > 0)
            {
                uint uid = (uint)targetUid;
                _pruneKeys.Clear();
                foreach (var kv in _selectedContacts)
                {
                    if ((uint)kv.Key == uid)
                        _pruneKeys.Add(kv.Key);
                }
                for (int i = 0; i < _pruneKeys.Count; i++)
                    _selectedContacts.Remove(_pruneKeys[i]);
            }
        }

        internal static RfBand ConvertFrequency(Globals.Frequency freq)
        {
            switch (freq)
            {
                case Globals.Frequency.VHF_Band: return RfBand.Vhf;
                case Globals.Frequency.UHF_Band: return RfBand.Uhf;
                case Globals.Frequency.L_Band: return RfBand.L;
                case Globals.Frequency.S_Band: return RfBand.S;
                case Globals.Frequency.C_Band: return RfBand.C;
                case Globals.Frequency.X_Band: return RfBand.X;
                case Globals.Frequency.Ku_Band: return RfBand.Ku;
                case Globals.Frequency.K_Band: return RfBand.K;
                case Globals.Frequency.Ka_Band: return RfBand.Ka;
                default: return RfBand.Unknown;
            }
        }

        internal static CachedRadarMeta RegisterRadar(SensorSystemRadar ssr, float originalIniLookDownMult)
        {
            if (ssr?._radar?._rp == null)
                return null;

            RadarExternalProfileLoader.EnsureLoaded();
            RadarParameters rp = ssr._radar._rp;
            if (!_originalIniLookDown.TryGetValue(rp, out StrongBox<float> storedLookDown))
            {
                storedLookDown = new StrongBox<float>(originalIniLookDownMult);
                _originalIniLookDown.Add(rp, storedLookDown);
            }
            float trueIniLookDown = storedLookDown.Value;

            bool isTargeting = ssr._type == SensorSystemRadar.RadarType.Targeting;
            bool isDirected = ssr._type == SensorSystemRadar.RadarType.DirectedSearch;
            bool canDetectAir = rp._role != RadarParameters.Role.Surface;
            bool isAirHost = ssr._baseObject != null && ssr._baseObject.IsAirUnit;
            float maxRangeKm = rp._maxRange * SpearUnits.MetersPerUnity * 0.001f;

            RadarProfile profile = Catalog.Classify(
                rp._systemName,
                ConvertFrequency(rp._frequency),
                rp._waveLength,
                isTargeting,
                isDirected,
                canDetectAir,
                rp._canDetectPeriscope,
                EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb),
                trueIniLookDown,
                rp._beamWidth,
                maxRangeKm,
                isAirHost);

            if (_metaCache.TryGetValue(rp, out CachedRadarMeta existing))
            {
                existing.Profile = profile;
                existing.OriginalIniLookDownMult = trueIniLookDown;
                existing.SectionName = rp._systemName ?? string.Empty;
                return existing;
            }

            var meta = new CachedRadarMeta
            {
                Profile = profile,
                OriginalIniLookDownMult = trueIniLookDown,
                SectionName = rp._systemName ?? string.Empty
            };
            _metaCache.Add(rp, meta);
            RegisteredRadarCount++;
            return meta;
        }

        internal static RadarProfile ResolveProfile(SensorSystemRadar ssr)
        {
            if (ssr?._radar?._rp == null)
                return RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.X);

            RadarParameters rp = ssr._radar._rp;
            if (_metaCache.TryGetValue(rp, out CachedRadarMeta meta))
                return meta.Profile;

            CachedRadarMeta created = RegisterRadar(ssr, ssr._lookDownMultiplier);
            return created != null
                ? created.Profile
                : RadarProfile.Create(RadarAntennaKind.Mechanical2D, RadarSignalClass.NonCoherentPulse, RfBand.X);
        }

        internal static EnvironmentSnapshot CaptureEnvironmentSnapshot(bool forceRefresh = false)
        {
            double now = GameTime.missionElapsedTime;
            if (!double.IsNegativeInfinity(_cachedEnvTime))
            {
                if (now < _cachedEnvTime - 1e-4)
                {
                    ClearMissionState();
                    ChaffCloudRegistry.ClearAll();
                }
                else if (!forceRefresh && Math.Abs(now - _cachedEnvTime) < 1e-6)
                    return _cachedEnv;
            }

            SeaPower.Environment env = Singleton<SeaPower.Environment>.InstanceExists()
                ? Singleton<SeaPower.Environment>.Instance
                : null;
            int seaState = env != null ? env.SeaState : 0;
            bool isRaining = env != null && env.IsRaining;
            bool isSnowing = env != null && env.IsSnowing;
            bool isFog = env != null && env.IsFog;
            CloudCoverKind clouds = env != null
                ? EnvironmentSnapshot.ParseCloudsCoverage(env.CloudsCoverage)
                : CloudCoverKind.Clear;

            float sunlight = 1f;
            if (Singleton<DynamicSky>.InstanceExists())
                sunlight = Singleton<DynamicSky>.Instance.getSunlightIntensity();

            float windKnots = 0f;
            float windDirX = 1f;
            float windDirZ = 0f;
            float cloudBaseM = 914f;
            float cloudTopM = 3000f;
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudsManager cm = Singleton<CloudsManager>.Instance;
                windKnots = cm.GetWindSpeedInKnots();
                Vector3 wd = cm.GetWindDirectionVector();
                windDirX = wd.x;
                windDirZ = wd.z;

                // Pitfall #8: Read live CloudsManager._cloudParameters (Unity -> meters, default ~9000 ft / 2743 m).
                CloudParameters cp = RefCloudParams != null ? RefCloudParams(cm) : null;
                if (cp != null)
                {
                    if (cp._cloudLayerBaseHeight > 0f)
                        cloudBaseM = cp._cloudLayerBaseHeight * SpearUnits.MetersPerUnity;
                    float endM = cp._cloudLayerBlendEndHeight * SpearUnits.MetersPerUnity;
                    if (endM > cloudBaseM)
                        cloudTopM = endM;
                }
            }

            _cachedEnv = EnvironmentSnapshot.FromSeaState(
                seaState,
                now,
                isRaining,
                isSnowing,
                isFog,
                clouds,
                cloudBaseM,
                cloudTopM,
                sunlight,
                windKnots,
                windDirX,
                windDirZ);
            if (env != null)
                _cachedEnvTime = now;
            return _cachedEnv;
        }

        internal static RadarTargetDomain ClassifyTargetDomain(ObjectBase target)
        {
            if (target == null)
                return RadarTargetDomain.NonCombat;
            if (target._type == ObjectBase.ObjectType.Chaff ||
                target._type == ObjectBase.ObjectType.Noisemaker ||
                target is LaunchTransient)
                return RadarTargetDomain.NonCombat;
            if (target.isAirTarget())
                return RadarTargetDomain.Airborne;
            if (target is LandUnit)
                return RadarTargetDomain.LandUnit;
            if (target is Submarine sub)
                return sub.isSubmerged() ? RadarTargetDomain.SubmarinePeriscope : RadarTargetDomain.SurfaceVessel;
            if (target is Vessel)
                return RadarTargetDomain.SurfaceVessel;
            return RadarTargetDomain.NonCombat;
        }

        internal static bool IsFriendlyTarget(ObjectBase host, ObjectBase target)
            => host != null && target != null && host._taskforce != null && target._taskforce == host._taskforce;

        internal static bool EvaluateFcrCoast(
            SensorSystemRadar radar,
            ObjectBase target,
            in RadarProfile profile,
            bool currentlyDetected,
            bool hardFailure,
            out bool isCoasting)
        {
            int rId = radar != null ? radar.GetHashCode() : 0;
            int tId = target != null ? target.UniqueID : 0;
            if (!_fcrCoast.TryGetValue(rId, tId, out FcrCoastEntry entry))
            {
                entry = new FcrCoastEntry
                {
                    HostTaskforceHash = radar._baseObject?._taskforce != null ? radar._baseObject._taskforce.GetHashCode() : 0,
                    TargetName = target.DisplayNameShort ?? string.Empty,
                    RadarName = radar._systemName ?? string.Empty
                };
            }

            bool wasCoasting = entry.IsCoasting;
            double now = GameTime.missionElapsedTime;
            bool keepAlive = RadarPropagationMath.EvaluateFcrCoastDecision(
                currentlyDetected,
                hardFailure,
                now,
                ref entry.IsCoasting,
                ref entry.CoastStartSec,
                profile.FcrCoastSeconds);
            entry.LastSeenMissionSec = now;
            _fcrCoast.Set(rId, tId, in entry);

            if (entry.IsCoasting && !wasCoasting)
                FcrCoastEvents++;
            else if (!keepAlive && wasCoasting)
                FcrBreakEvents++;

            isCoasting = entry.IsCoasting;
            return keepAlive;
        }

        internal static void RecordTelemetry(
            SensorSystemRadar radar,
            ObjectBase target,
            RadarTargetDomain domain,
            float distNm,
            float r0Meters,
            float rJamMeters,
            in RadarPropagationResult res,
            bool isFcrCoasting)
        {
            if (res.InLookdown && res.ClutterMultiplier < 0.95f) LookdownEvents++;
            if (res.IsNotched) DopplerNotchEvents++;
            if (res.IsMultipathDegraded) MultipathEvents++;
            if (res.IsWaveShadowed) WaveShadowEvents++;
            if (res.IsSurfaceSeaClutter) SurfaceSeaClutterEvents++;
            if (res.IsWeatherDegraded) WeatherAttenEvents++;
            if (res.IsChaffDegraded) ChaffClutterEvents++;
            if (res.AntennaScanMultiplier < 0.96f || res.IsInForeAftBlindZone) ScanLossEvents++;
            if (res.IsInZenithBlindCone) ZenithBlindEvents++;

            if (!RadarDebugOverlay.IsOpen || radar?._baseObject == null || target == null)
                return;

            ObjectBase selected = Singleton<RenderPosition>.InstanceExists()
                ? Singleton<RenderPosition>.Instance.getSelectedObject()
                : null;
            if (selected == null || radar._baseObject != selected)
                return;

            if (selected.UniqueID != _lastSelectedUnitUid)
            {
                _selectedContacts.Clear();
                _lastSelectedUnitUid = selected.UniqueID;
            }

            long key = MakeKey(radar, target);
            if (!_selectedContacts.TryGetValue(key, out RadarContactRecord rec))
            {
                if (_selectedContacts.Count >= 96)
                    return;
                rec = new RadarContactRecord();
                _selectedContacts[key] = rec;
            }

            rec.RadarName = radar._systemName ?? string.Empty;
            rec.TargetName = target.DisplayNameShort ?? string.Empty;
            rec.TargetUid = target.UniqueID;
            rec.TargetAltFt = Mathf.RoundToInt(Mathf.Max(0f, target.transform.position.y * SpearUnits.MetersPerUnity * 3.28084f));
            rec.Domain = domain;
            if (rec.SigmaBrgDeg <= 0f)
                rec.Has3DAltitude = (radar._type == SensorSystemRadar.RadarType.Targeting) || RadarEvalScope.CurrentProfile.Is3D;
            rec.DistNm = distNm;
            rec.R0Nm = r0Meters * SpearUnits.UnityPerMeter * SpearUnits.NmiPerUnity;
            rec.RJamNm = rJamMeters * SpearUnits.UnityPerMeter * SpearUnits.NmiPerUnity;
            rec.ClutterMult = res.ClutterMultiplier;
            rec.ChaffClutterMult = res.ChaffClutterRangeMult;
            rec.ChaffAttenDb = res.ChaffAttenDb;
            rec.MultipathMult = res.MultipathMultiplier;
            rec.WeatherMult = res.WeatherMultiplier;
            rec.WaveFactor = res.WaveShadowFactor;
            rec.RadialKt = res.RadialVelocityKt;
            rec.ScanMult = res.AntennaScanMultiplier;
            rec.ElevationMult = res.ElevationMultiplier;
            rec.OffBoresightDeg = res.OffBoresightDeg;
            rec.ElevationDeg = res.ElevationDeg;
            rec.FinalNm = res.FinalRangeMeters * SpearUnits.UnityPerMeter * SpearUnits.NmiPerUnity;
            rec.IsNotched = res.IsNotched;
            rec.IsWaveShadowed = res.IsWaveShadowed;
            rec.IsChaffDegraded = res.IsChaffDegraded;
            rec.IsFcrCoasting = isFcrCoasting;
            rec.IsZenithBlind = res.IsInZenithBlindCone;
            rec.IsForeAftBlind = res.IsInForeAftBlindZone;
            rec.IsScanLossDegraded = res.AntennaScanMultiplier < 0.96f || res.ElevationMultiplier < 0.96f;
            rec.LastTime = GameTime.missionElapsedTime;
        }

        internal static void CopySelectedContacts(int selectedUnitUid, List<RadarContactRecord> dest)
        {
            dest.Clear();
            if (selectedUnitUid == 0)
            {
                if (_lastSelectedUnitUid != 0)
                {
                    _selectedContacts.Clear();
                    _lastSelectedUnitUid = 0;
                }
                return;
            }

            if (selectedUnitUid != _lastSelectedUnitUid)
            {
                _selectedContacts.Clear();
                _lastSelectedUnitUid = selectedUnitUid;
                return;
            }

            double now = GameTime.missionElapsedTime;
            foreach (var kv in _selectedContacts)
            {
                if (now - kv.Value.LastTime <= 12.0)
                    dest.Add(kv.Value);
            }
        }

        internal static bool IsFcrCoasting(SensorSystemRadar radar, ObjectBase target)
        {
            long key = MakeKey(radar, target);
            return _fcrCoast.TryGetValue(key, out FcrCoastEntry entry) && entry.IsCoasting;
        }

        internal static void TryGetFcrCoastState(
            SensorSystemRadar radar,
            ObjectBase target,
            in RadarProfile profile,
            out bool isCoasting,
            out float coastFrac)
        {
            isCoasting = false;
            coastFrac = 0f;
            if (profile.IsSlavedIlluminator || radar == null || target == null)
                return;

            long key = MakeKey(radar, target);
            if (!_fcrCoast.TryGetValue(key, out FcrCoastEntry entry) || !entry.IsCoasting)
                return;

            isCoasting = true;
            double now = GameTime.missionElapsedTime;
            float maxCoast = profile.FcrCoastSeconds > 0.1f ? profile.FcrCoastSeconds : 1.5f;
            float elapsed = (float)(now - entry.CoastStartSec);
            if (elapsed < 0f) elapsed = 0f;
            coastFrac = elapsed >= maxCoast ? 1f : elapsed / maxCoast;
        }

        internal static bool IsAnyFcrCoastingOnTarget(Taskforce reportingSide, ObjectBase target)
        {
            if (target == null || _fcrCoast.Count == 0)
                return false;

            if (!_fcrCoast.TryGetKeysForLowKey(target.UniqueID, out HashSet<long> keys) || keys == null)
                return false;

            int tfHash = reportingSide != null ? reportingSide.GetHashCode() : 0;
            bool filterByTf = reportingSide != null;
            double now = GameTime.missionElapsedTime;
            foreach (long key in keys)
            {
                if (_fcrCoast.TryGetValue(key, out FcrCoastEntry entry) &&
                    entry.IsCoasting &&
                    (!filterByTf || entry.HostTaskforceHash == tfHash) &&
                    (now - entry.LastSeenMissionSec) <= 4.5)
                {
                    return true;
                }
            }
            return false;
        }

        internal static void RecordTrackEval(
            SensorSystemRadar radar,
            ObjectBase target,
            float r0Meters,
            float rFinalMeters,
            float distMeters,
            float broadenedBeamWidthDeg,
            bool isJammed)
        {
            if (radar == null || target == null)
                return;

            int rId = radar.GetHashCode();
            int tId = target.UniqueID;
            if (!_trackEvals.TryGetValue(rId, tId, out RadarTrackEvalEntry entry))
                entry = default;

            entry.R0Meters = r0Meters;
            entry.RFinalMeters = rFinalMeters;
            entry.DistMeters = distMeters;
            entry.BroadenedBeamWidthDeg = broadenedBeamWidthDeg;
            entry.IsJammed = isJammed;
            entry.EvalMissionSec = GameTime.missionElapsedTime;
            _trackEvals.Set(rId, tId, in entry);
        }

        internal static bool TryGetTrackEval(
            SensorSystemRadar radar,
            ObjectBase target,
            out RadarTrackEvalEntry entry)
        {
            entry = default;
            if (radar == null || target == null)
                return false;
            return _trackEvals.TryGetValue(radar.GetHashCode(), target.UniqueID, out entry);
        }

        internal static void ClearTrackEval(SensorSystemRadar radar, ObjectBase target)
        {
            if (radar == null || target == null)
                return;
            _trackEvals.Remove(radar.GetHashCode(), target.UniqueID);
        }

        internal static void UpdateTrackEvalUncertainty(
            SensorSystemRadar radar,
            ObjectBase target,
            in RadarTrackingResult tr)
        {
            if (radar == null || target == null)
                return;

            int rId = radar.GetHashCode();
            int tId = target.UniqueID;
            if (!_trackEvals.TryGetValue(rId, tId, out RadarTrackEvalEntry entry))
            {
                // Upsert so propagation-bypassed slaved illuminators (e.g. AN/SPG-62) still feed [DL CUE].
                entry = default;
            }
            // Always refresh timestamp so active slaved CW illuminators never expire after 15 s.
            entry.EvalMissionSec = GameTime.missionElapsedTime;
            entry.SigmaThetaDeg = tr.SigmaThetaDeg;
            entry.SigmaRangeMeters = tr.SigmaRangeMeters;
            entry.Has3DAltitude = tr.Has3DAltitude;
            _trackEvals.Set(rId, tId, in entry);

            if (RadarDebugOverlay.IsOpen && _selectedContacts.TryGetValue(CompositeKeyTable<RadarTrackEvalEntry>.Pack(rId, tId), out RadarContactRecord rec))
            {
                rec.SigmaBrgDeg = tr.SigmaThetaDeg;
                rec.SigmaRngM = tr.SigmaRangeMeters;
                rec.Has3DAltitude = tr.Has3DAltitude;
            }
        }

        internal static bool TryMarkTmaSeeded(Taskforce tf, int targetUid)
        {
            int tfHash = tf != null ? tf.GetHashCode() : 0;
            double now = GameTime.missionElapsedTime;
            if (_tmaSeedLastSec.TryGetValue(tfHash, targetUid, out double lastSec) && (now - lastSec) >= 0.0 && (now - lastSec) < 1.0)
                return false;
            _tmaSeedLastSec.Set(tfHash, targetUid, in now);
            return true;
        }

        /// <summary>
        /// Zero-GC query used directly in C# by SPEAR.Seeker post-pitbull [DL CUE] uplinks.
        /// Returns the tightest recent (&lt;= 15 s) physical bearing/range uncertainty from guidingUnit's radars.
        /// </summary>
        internal static bool TryGetBestTrackUncertainty(
            ObjectBase guidingUnit,
            ObjectBase target,
            double nowSec,
            out float sigmaThetaDeg,
            out float sigmaRangeMeters)
        {
            sigmaThetaDeg = 0f;
            sigmaRangeMeters = 0f;
            if (guidingUnit?._obp == null || target == null || _trackEvals.Count == 0)
                return false;

            bool found = false;
            float bestTheta = float.MaxValue;
            float bestRange = float.MaxValue;

            ScanRadarsForUncertainty(guidingUnit._obp._targetingRadarSystems, target, nowSec, isTargeting: true, ref found, ref bestTheta, ref bestRange);
            ScanRadarsForUncertainty(guidingUnit._obp._searchRadarSystems, target, nowSec, isTargeting: false, ref found, ref bestTheta, ref bestRange);

            if (!found)
                return false;

            sigmaThetaDeg = bestTheta;
            sigmaRangeMeters = bestRange;
            return true;
        }

        private static void ScanRadarsForUncertainty(
            List<SensorSystemRadar> radars,
            ObjectBase target,
            double nowSec,
            bool isTargeting,
            ref bool found,
            ref float bestTheta,
            ref float bestRange)
        {
            if (radars == null)
                return;
            // Dropped FCR tracks must expire rapidly (2.5 s) so stale crisp floors never outrank live search radars.
            double maxAgeSec = isTargeting ? 2.5 : 15.0;
            for (int i = 0; i < radars.Count; i++)
            {
                SensorSystemRadar r = radars[i];
                if (r == null || !r.IsOn.Value || r.Inoperable.Value)
                    continue;
                if (_trackEvals.TryGetValue(MakeKey(r, target), out RadarTrackEvalEntry entry) &&
                    entry.SigmaThetaDeg > 0f &&
                    (nowSec - entry.EvalMissionSec) <= maxAgeSec)
                {
                    if (!found || entry.SigmaThetaDeg < bestTheta)
                    {
                        found = true;
                        bestTheta = entry.SigmaThetaDeg;
                        bestRange = entry.SigmaRangeMeters;
                    }
                }
            }
        }

        internal static void UpdateSelectedContactCoastFlag(SensorSystemRadar radar, ObjectBase target, bool isCoasting)
        {
            if (!RadarDebugOverlay.IsOpen || radar == null || target == null)
                return;
            long key = MakeKey(radar, target);
            if (_selectedContacts.TryGetValue(key, out RadarContactRecord rec))
                rec.IsFcrCoasting = isCoasting;
        }

        internal static bool TryEvaluateNotchFeasibility(
            SensorSystemRadar radar,
            ObjectBase target,
            float minSafeDiveAltM,
            out DopplerNotchFeasibility result)
        {
            if (radar == null || radar._radar?._rp == null ||
                radar._baseObject == null || radar._baseObject.IsDestroyed ||
                target == null || target.IsDestroyed)
            {
                result = DopplerNotchFeasibility.NotCapable(minSafeDiveAltM);
                return false;
            }

            RadarProfile profile = ResolveProfile(radar);
            EnvironmentSnapshot env = CaptureEnvironmentSnapshot();

            Vector3 rPos = radar._baseObject.transform.position;
            Vector3 tPos = target.transform.position;
            float sensorAltM = float.IsFinite(rPos.y) && rPos.y > 0f ? rPos.y * SpearUnits.MetersPerUnity : 0f;
            float targetAltM = float.IsFinite(tPos.y) && tPos.y > 0f ? tPos.y * SpearUnits.MetersPerUnity : 0f;
            float rawTerrainU = target.TerrainHeightInUnity;
            float terrainAltM = float.IsFinite(rawTerrainU) && rawTerrainU > 0f ? rawTerrainU * SpearUnits.MetersPerUnity : 0f;
            bool isOverLand = terrainAltM > 0.05f;

            float dx = tPos.x - rPos.x;
            float dz = tPos.z - rPos.z;
            float horizDistSqU = dx * dx + dz * dz;
            float horizDistM = float.IsFinite(horizDistSqU) && horizDistSqU > 0f
                ? MathF.Sqrt(horizDistSqU) * SpearUnits.MetersPerUnity
                : 1f;

            Vector3 tVel = target.UnityVelocityVector;
            float radialKt = target.isAirTarget()
                ? RfPropagationMath.ComputeMonostaticRadialSpeedKt(
                    new Vec3(rPos.x, rPos.y, rPos.z),
                    new Vec3(tPos.x, tPos.y, tPos.z),
                    new Vec3(tVel.x, tVel.y, tVel.z))
                : 0f;

            result = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                profile.HasDopplerNotch,
                profile.NotchHalfWidthKt,
                sensorAltM,
                targetAltM,
                terrainAltM,
                horizDistM,
                isOverLand,
                env.SeaState,
                minSafeDiveAltM,
                radialKt,
                useRadarGeometry: true);
            return true;
        }

        private static long MakeKey(SensorSystemRadar radar, ObjectBase target)
        {
            int rId = radar != null ? radar.GetHashCode() : 0;
            int tId = target != null ? target.UniqueID : 0;
            return ((long)rId << 32) | (uint)tId;
        }
    }
}
