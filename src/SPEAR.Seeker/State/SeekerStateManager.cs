#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Seeker.State
{
    internal sealed class SeekerTelemetryRecord
    {
        internal int MissileUid;
        internal string AmmoName = string.Empty;
        internal string TargetName = string.Empty;
        internal string GuidanceLabel = string.Empty;
        internal RfSeekerProfile Profile;
        internal RfSeekerEvalResult LastEval;
        internal double LastEvalTime;
        internal double LastTouchTime;
        internal float SlantRangeNm;
        internal float TargetAltMeters;
        internal bool TargetIsAirborne;
        internal float LiveRadialVelocityKt;
        internal float IllumChaffAttenDb;
        internal float ChaffLossAccumSec;
        internal double LastChaffCheckTime;
        internal double LastSarhTryLockEvalTime = -1000.0;
        internal int LastSarhTryLockTargetUid;
        internal int LastSarhTryLockRadarHash;
        internal int LastSarhTryLockChaffCount;
        internal RfSeekerEvalResult CachedSarhTryLockEval;
        internal float CachedSarhTryLockIllumAttenDb;
        internal float CachedSarhTryLockMissileAttenDb;
        internal float CachedSarhTryLockChaffLegMult = 1f;
        internal double LastConnEvalTime = -1000.0;
        internal int LastConnTargetUid;
        internal int LastConnRadarHash;
        internal int LastConnChaffCount;
        internal RfSeekerEvalResult CachedConnEval;
        internal float CachedConnUplinkAttenDb;
        internal float CachedConnTargetLegAttenDb;
        internal float CachedConnChaffMult = 1f;
        internal bool IsBistatic;
        internal bool ActiveLockBlocked;

        internal bool PrevInLookdown;
        internal bool PrevIsNotched;
        internal bool PrevIsMultipath;
        internal bool PrevIsWaveShadowed;

        // Kinematics, blind 3D INS coast, [DL CUE], BOL/swarm, and physical chaff telemetry
        internal InsCoastState Coast;
        internal GeoPosition MidCourseFrozenGeoPos;
        internal bool HasMidCourseFrozenGeoPos;
        internal GeoPosition TerminalCoastFrozenGeoPos;
        internal bool HasTerminalCoastFrozenGeoPos;
        internal GeoPosition TerminalCoastPredictedGeoPos;
        internal bool HasTerminalCoastPredictedGeoPos;
        internal double LastHojTime;
        internal double LastReacquireTime;
        internal float LastOffBoresightDeg;
        internal float LastAesaScanLossMult;
        internal bool IsSeekerActive;
        internal bool IsEwJammed;
        internal bool IsGimbalLimited;
        internal bool BolGateApplied;
        internal int BolStickyTargetUid;
        internal int SalvoSlotIndex;
        internal int SwarmTargetUid;
        internal bool PrevIsGimbalLimited;
        internal bool PrevAesaScanLoss;

        internal bool LockedCountermeasureActive;
        internal bool LockedCountermeasureIsRepeater;
        internal bool LockedCountermeasureEwAssisted;
        internal int LockedCountermeasureUid;
        internal bool CentroidActive;
        internal Vector3 CentroidOffsetWorld;
        internal double LastCentroidLogTime;
        internal ObjectBase OriginalTargetBeforeChaff;
        internal double LastChaffEvalTime;
        internal bool BallisticAbortActive;
        internal bool HasEverBeenAheadOfTarget;
        internal bool WasChaffCaptured;
        private int _passedChaffUid0;
        private int _passedChaffUid1;
        private int _passedChaffUid2;
        private int _passedChaffUid3;
        private int _passedChaffUid4;
        private int _passedChaffUid5;
        private int _passedChaffUid6;
        private int _passedChaffUid7;
        private int _passedChaffCursor;

        internal void MarkChaffPassed(int uid)
        {
            if (uid == 0 || IsChaffPassed(uid))
                return;
            switch (_passedChaffCursor & 7)
            {
                case 0: _passedChaffUid0 = uid; break;
                case 1: _passedChaffUid1 = uid; break;
                case 2: _passedChaffUid2 = uid; break;
                case 3: _passedChaffUid3 = uid; break;
                case 4: _passedChaffUid4 = uid; break;
                case 5: _passedChaffUid5 = uid; break;
                case 6: _passedChaffUid6 = uid; break;
                default: _passedChaffUid7 = uid; break;
            }
            _passedChaffCursor++;
        }

        internal bool IsChaffPassed(int uid)
        {
            return uid != 0 && (
                uid == _passedChaffUid0 || uid == _passedChaffUid1 || uid == _passedChaffUid2 || uid == _passedChaffUid3 ||
                uid == _passedChaffUid4 || uid == _passedChaffUid5 || uid == _passedChaffUid6 || uid == _passedChaffUid7);
        }

        internal void Reset(int missileUid, string ammoName, string guidanceLabel, in RfSeekerProfile profile)
        {
            MissileUid = missileUid;
            AmmoName = ammoName ?? string.Empty;
            TargetName = string.Empty;
            GuidanceLabel = guidanceLabel ?? string.Empty;
            Profile = profile;
            LastEval = default;
            LastEvalTime = -1000.0;
            LastTouchTime = -1000.0;
            SlantRangeNm = 0f;
            TargetAltMeters = 0f;
            TargetIsAirborne = false;
            LiveRadialVelocityKt = 0f;
            IllumChaffAttenDb = 0f;
            ChaffLossAccumSec = 0f;
            LastChaffCheckTime = -1000.0;
            LastSarhTryLockEvalTime = -1000.0;
            LastSarhTryLockTargetUid = 0;
            LastSarhTryLockRadarHash = 0;
            LastSarhTryLockChaffCount = 0;
            CachedSarhTryLockEval = default;
            CachedSarhTryLockIllumAttenDb = 0f;
            CachedSarhTryLockMissileAttenDb = 0f;
            CachedSarhTryLockChaffLegMult = 1f;
            LastConnEvalTime = -1000.0;
            LastConnTargetUid = 0;
            LastConnRadarHash = 0;
            LastConnChaffCount = 0;
            CachedConnEval = default;
            CachedConnUplinkAttenDb = 0f;
            CachedConnTargetLegAttenDb = 0f;
            CachedConnChaffMult = 1f;
            IsBistatic = false;
            ActiveLockBlocked = false;
            PrevInLookdown = false;
            PrevIsNotched = false;
            PrevIsMultipath = false;
            PrevIsWaveShadowed = false;
            Coast.Reset();
            MidCourseFrozenGeoPos = default;
            HasMidCourseFrozenGeoPos = false;
            TerminalCoastFrozenGeoPos = default;
            HasTerminalCoastFrozenGeoPos = false;
            TerminalCoastPredictedGeoPos = default;
            HasTerminalCoastPredictedGeoPos = false;
            LastHojTime = -1000.0;
            LastReacquireTime = -1000.0;
            LastOffBoresightDeg = 0f;
            LastAesaScanLossMult = 1f;
            IsSeekerActive = false;
            IsEwJammed = false;
            IsGimbalLimited = false;
            BolGateApplied = false;
            BolStickyTargetUid = 0;
            SalvoSlotIndex = 0;
            SwarmTargetUid = 0;
            PrevIsGimbalLimited = false;
            PrevAesaScanLoss = false;
            LockedCountermeasureActive = false;
            LockedCountermeasureIsRepeater = false;
            LockedCountermeasureEwAssisted = false;
            LockedCountermeasureUid = 0;
            CentroidActive = false;
            CentroidOffsetWorld = Vector3.zero;
            LastCentroidLogTime = -1000.0;
            OriginalTargetBeforeChaff = null;
            LastChaffEvalTime = -1000.0;
            BallisticAbortActive = false;
            HasEverBeenAheadOfTarget = false;
            WasChaffCaptured = false;
            _passedChaffUid0 = 0;
            _passedChaffUid1 = 0;
            _passedChaffUid2 = 0;
            _passedChaffUid3 = 0;
            _passedChaffUid4 = 0;
            _passedChaffUid5 = 0;
            _passedChaffUid6 = 0;
            _passedChaffUid7 = 0;
            _passedChaffCursor = 0;
        }

        internal void SetMidCourseGeoAnchor(Vector3 posU)
        {
            MidCourseFrozenGeoPos = new GeoPosition(posU);
            HasMidCourseFrozenGeoPos = true;
        }

        internal void SyncMidCourseAnchorFromGeo()
        {
            if (HasMidCourseFrozenGeoPos)
                Coast.MidCourseFrozenPosU = SeekerStateManager.ToVec3(MidCourseFrozenGeoPos.ToUnity());
        }

        internal void SetTerminalLockGeoAnchor(Vector3 posU)
        {
            TerminalCoastFrozenGeoPos = new GeoPosition(posU);
            HasTerminalCoastFrozenGeoPos = true;
            TerminalCoastPredictedGeoPos = TerminalCoastFrozenGeoPos;
            HasTerminalCoastPredictedGeoPos = true;
        }

        internal void SyncTerminalFrozenAnchorFromGeo()
        {
            if (HasTerminalCoastFrozenGeoPos)
                Coast.FrozenPosU = SeekerStateManager.ToVec3(TerminalCoastFrozenGeoPos.ToUnity());
        }

        internal void SaveTerminalPredictedGeoAnchor()
        {
            TerminalCoastPredictedGeoPos = new GeoPosition(SeekerStateManager.ToVector3(in Coast.PredictedPosU));
            HasTerminalCoastPredictedGeoPos = true;
        }

        internal Vector3 ResolveTerminalPredictedUnityPos()
        {
            return HasTerminalCoastPredictedGeoPos
                ? TerminalCoastPredictedGeoPos.ToUnity()
                : SeekerStateManager.ToVector3(in Coast.PredictedPosU);
        }

        internal void ClearTerminalGeoAnchors(bool clearPriorLock)
        {
            HasTerminalCoastPredictedGeoPos = false;
            if (clearPriorLock)
                HasTerminalCoastFrozenGeoPos = false;
        }
    }

    internal static class SeekerStateManager
    {
        internal static readonly SensorCatalog Catalog = new SensorCatalog();
        internal static readonly RfSeekerClassifier Classifier = new RfSeekerClassifier();
        internal static readonly RfCountermeasureCatalog Countermeasures = SPEAR.Game.Chaff.ChaffCloudRegistry.Countermeasures;
        internal static readonly IrSeekerClassifier IrClassifier = new IrSeekerClassifier();
        internal static readonly IrDecoyCatalog IrDecoys = new IrDecoyCatalog();
        internal static readonly OpticalSeekerClassifier OpticalClassifier = new OpticalSeekerClassifier();
        internal static readonly LandAttackNavClassifier LandNavClassifier = new LandAttackNavClassifier();

        internal sealed class WaveHazardRecord
        {
            internal int MissileUid;
            internal string AmmoName = string.Empty;
            internal RadaltGuidanceTier RadaltTier;
            internal WaveCrestRiskState State;
            internal WaveCrestHazardEval LastEval;
            internal double LastEvalTime = -1000.0;
            internal double LastWaterCheckTime = -1000.0;
            internal bool LastIsOverWater = true;
            internal float LastAltMeters;
            internal bool PrevAtRisk;
            internal bool PrevRadaltLift;

            internal void Reset(int missileUid, string ammoName, RadaltGuidanceTier tier)
            {
                MissileUid = missileUid;
                AmmoName = ammoName ?? string.Empty;
                RadaltTier = tier;
                State.Reset();
                LastEval = default;
                LastEvalTime = -1000.0;
                LastWaterCheckTime = -1000.0;
                LastIsOverWater = true;
                LastAltMeters = 0f;
                PrevAtRisk = false;
                PrevRadaltLift = false;
            }
        }

        internal sealed class LandAttackNavRecord
        {
            internal int MissileUid;
            internal string AmmoName = string.Empty;
            internal string TargetName = string.Empty;
            internal LandAttackNavProfile Profile;
            internal LandAttackNavState State;
            internal double LastEvalTime = -1000.0;
            internal double LastJamCheckTime = -1000.0;
            internal double LastTerrainSampleTime = -1000.0;
            internal float LastTerrainHeightMeters;
            internal double LastDriftGroundSampleTime = -1000.0;
            internal float LastDriftSampleX;
            internal float LastDriftSampleZ;
            internal float CachedDriftGroundY;
            internal bool CachedGnssJammed;
            internal float CachedGnssJamMarginDb = -99f;
            internal bool PrevGnssJammed;
            internal bool PrevTercomFix;
            internal bool PrevTercomFlat;
            internal bool PrevDsmacLock;
            internal bool PrevDsmacWx;

            internal void Reset(int missileUid, string ammoName, in LandAttackNavProfile profile)
            {
                MissileUid = missileUid;
                AmmoName = ammoName ?? string.Empty;
                TargetName = string.Empty;
                Profile = profile;
                State.Reset();
                LastEvalTime = -1000.0;
                LastJamCheckTime = -1000.0;
                LastTerrainSampleTime = -1000.0;
                LastTerrainHeightMeters = 0f;
                LastDriftGroundSampleTime = -1000.0;
                LastDriftSampleX = 0f;
                LastDriftSampleZ = 0f;
                CachedDriftGroundY = 0f;
                CachedGnssJammed = false;
                CachedGnssJamMarginDb = -99f;
                PrevGnssJammed = false;
                PrevTercomFix = false;
                PrevTercomFlat = false;
                PrevDsmacLock = false;
                PrevDsmacWx = false;
            }
        }

        private static readonly Dictionary<int, WaveHazardRecord> _waveHazardRecords =
            new Dictionary<int, WaveHazardRecord>(64);

        private static readonly Stack<WaveHazardRecord> _waveHazardPool =
            new Stack<WaveHazardRecord>(64);

        private static readonly Dictionary<int, LandAttackNavRecord> _landNavRecords =
            new Dictionary<int, LandAttackNavRecord>(32);

        private static readonly Stack<LandAttackNavRecord> _landNavPool =
            new Stack<LandAttackNavRecord>(32);

        private static System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, RadaltTierBox> _radaltTierCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, RadaltTierBox>();

        private sealed class RadaltTierBox
        {
            public readonly RadaltGuidanceTier Tier;
            public RadaltTierBox(RadaltGuidanceTier tier) => Tier = tier;
        }

        private static System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, LandNavProfileBox> _landNavProfileCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, LandNavProfileBox>();

        private sealed class LandNavProfileBox
        {
            public readonly LandAttackNavProfile Profile;
            public LandNavProfileBox(in LandAttackNavProfile profile) => Profile = profile;
        }

        internal static void ClearHazardAndLandNavCaches()
        {
            _radaltTierCache = new System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, RadaltTierBox>();
            _landNavProfileCache = new System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, LandNavProfileBox>();
        }

        internal static void RecordCountermeasureIniFlags(string id, bool isAirDecoy, bool matchLauncherRcs)
        {
            SPEAR.Game.Chaff.ChaffCloudRegistry.RecordCountermeasureIniFlags(id, isAirDecoy, matchLauncherRcs);
        }

        internal static void GetCountermeasureIniFlags(string id, out bool isAirDecoy, out bool matchLauncherRcs)
        {
            SPEAR.Game.Chaff.ChaffCloudRegistry.GetCountermeasureIniFlags(id, out isAirDecoy, out matchLauncherRcs);
        }

        private readonly struct IniSeekerFlags
        {
            internal readonly bool HasExplicitGimbalFov, HasExplicitInsDrift;

            internal IniSeekerFlags(bool gimbal, bool drift)
            {
                HasExplicitGimbalFov = gimbal;
                HasExplicitInsDrift = drift;
            }
        }

        // The game's definition clones retain the file name but have a new object identity.
        private static readonly Dictionary<string, IniSeekerFlags> _iniFlagsByAmmoName =
            new(StringComparer.OrdinalIgnoreCase);

        internal static void RecordIniFlags(string id, bool gimbal, bool drift)
        {
            if (!string.IsNullOrEmpty(id)) _iniFlagsByAmmoName[id] = new IniSeekerFlags(gimbal, drift);
        }

        internal static void ClearIniFlags()
        {
            _iniFlagsByAmmoName.Clear();
            if (!SPEAR.Radar.RadarPlugin.IsActive)
                SPEAR.Game.Chaff.ChaffCloudRegistry.ClearIniFlags();
        }

        internal static string DisplayBadge(string id, in RfSeekerProfile profile)
        {
            if (!Classifier.TryGetMetadata(id, out var row)) return RfSeekerProfile.ToShortBadge(in profile);
            return RfSeekerProfile.ToShortBadge(row.Generation ?? profile.Generation, row.Antenna ?? profile.Antenna);
        }

        internal static void GetDisplaySources(string id, out string gimbal, out string imu)
        {
            Classifier.TryGetMetadata(id, out var row);
            if (!string.IsNullOrEmpty(id) && _iniFlagsByAmmoName.TryGetValue(id, out var flags))
            {
                if (flags.HasExplicitGimbalFov && row.GimbalProvenance != SeekerDataProvenance.External)
                    row.GimbalProvenance = SeekerDataProvenance.Ini;
                if (flags.HasExplicitInsDrift && row.ImuProvenance != SeekerDataProvenance.External)
                    row.ImuProvenance = SeekerDataProvenance.Ini;
            }
            gimbal = SourceLabel(row.GimbalProvenance);
            imu = SourceLabel(row.ImuProvenance);
        }

        internal static string SourceLabel(SeekerDataProvenance source) => source switch
        {
            SeekerDataProvenance.External => "[Ext]",
            SeekerDataProvenance.Ini => "[INI]",
            SeekerDataProvenance.Cited => "[Cited]",
            _ => "[Fallback]"
        };

        internal static string ShortSourceLabel(SeekerDataProvenance source) => source switch
        {
            SeekerDataProvenance.External => "[Ext]",
            SeekerDataProvenance.Ini => "[INI]",
            SeekerDataProvenance.Cited => "[Cit]",
            _ => "[Fb]"
        };

        private static readonly Dictionary<int, SeekerTelemetryRecord> _records =
            new Dictionary<int, SeekerTelemetryRecord>(256);

        private static readonly Stack<SeekerTelemetryRecord> _pool =
            new Stack<SeekerTelemetryRecord>(256);

        internal struct ArhPropagationCacheEntry
        {
            internal double EvalTime;
            internal int SeaState;
            internal RfSeekerEvalResult Eval;
        }

        internal const double ArhPropagationCacheTtlSec = 0.20;
        private const int MaxArhPropagationCacheEntries = 4096;
        private static readonly CompositeKeyTable<ArhPropagationCacheEntry> _arhPropCache =
            new CompositeKeyTable<ArhPropagationCacheEntry>(capacity: 512, indexHighKey: true);

        internal static bool TryGetCachedArhPropagation(
            int missileUid,
            int contactUid,
            double now,
            int seaState,
            out RfSeekerEvalResult eval)
        {
            if (_arhPropCache.TryGetValue(missileUid, contactUid, out ArhPropagationCacheEntry cached)
                && now >= cached.EvalTime
                && (now - cached.EvalTime) < ArhPropagationCacheTtlSec
                && cached.SeaState == seaState)
            {
                eval = cached.Eval;
                return true;
            }

            eval = default;
            return false;
        }

        internal static void StoreCachedArhPropagation(
            int missileUid,
            int contactUid,
            double now,
            int seaState,
            in RfSeekerEvalResult eval)
        {
            if (_arhPropCache.Count >= MaxArhPropagationCacheEntries)
                _arhPropCache.Clear();

            ArhPropagationCacheEntry entry = new ArhPropagationCacheEntry
            {
                EvalTime = now,
                SeaState = seaState,
                Eval = eval
            };
            _arhPropCache.Set(missileUid, contactUid, in entry);
        }

        internal static void RemoveTargetPropagationCaches(int targetUid)
        {
            _arhPropCache.RemoveByLowKey(targetUid);
        }

        internal sealed class OpticalWeaponRecord
        {
            internal int WeaponUid;
            internal string AmmoName = string.Empty;
            internal string TargetName = string.Empty;
            internal string SourceName = string.Empty;
            internal OpticalSeekerProfile Profile;
            internal float SlantRangeNm;
            internal float Transmittance = 1f;
            internal OpticalStatusFlags Flags;
            internal bool LastBlocked;
            internal bool HasSunTelemetry;
            internal float LastSunAngleDeg;
            internal float LastGlintAngleDeg;
            internal float LastSunlight;
            internal double LastEvalTime = -1000.0;
            internal Vec3 GimbalLookDirUnit;
            internal bool HasGimbalLookDir;
            internal float OffBoresightDeg;
            internal bool GimbalLimited;
            internal bool Coasting;
            internal double CoastStartTime = -1000.0;
            internal double LastGimbalUpdateTime = -1000.0;
            internal double LastReacquireTime = -1000.0;
            internal bool HadPreviousLock;

            internal void Reset(int weaponUid, string ammoName, in OpticalSeekerProfile profile)
            {
                WeaponUid = weaponUid;
                AmmoName = ammoName ?? string.Empty;
                TargetName = string.Empty;
                SourceName = string.Empty;
                Profile = profile;
                SlantRangeNm = 0f;
                Transmittance = 1f;
                Flags = profile.IsBeamRider ? OpticalStatusFlags.BeamRider : OpticalStatusFlags.None;
                LastBlocked = false;
                HasSunTelemetry = false;
                LastSunAngleDeg = 0f;
                LastGlintAngleDeg = 0f;
                LastSunlight = 0f;
                LastEvalTime = -1000.0;
                GimbalLookDirUnit = default;
                HasGimbalLookDir = false;
                OffBoresightDeg = 0f;
                GimbalLimited = false;
                Coasting = false;
                CoastStartTime = -1000.0;
                LastGimbalUpdateTime = -1000.0;
                LastReacquireTime = -1000.0;
                HadPreviousLock = false;
            }
        }

        private static readonly Dictionary<int, OpticalWeaponRecord> _opticalRecords =
            new Dictionary<int, OpticalWeaponRecord>(32);

        private static readonly Stack<OpticalWeaponRecord> _opticalPool =
            new Stack<OpticalWeaponRecord>(32);

        // IR/IIR seeker state (separate pooled table so RF telemetry stays untouched)
        internal sealed class IrMissileRecord
        {
            internal int MissileUid;
            internal string AmmoName = string.Empty;
            internal string TargetName = string.Empty;
            internal IrSeekerProfile Profile;
            internal float EffectiveAntiCmNorm;
            internal Vec3 LookDirWorld = new Vec3(0f, 0f, 1f);
            internal bool HasLookDir;
            internal double LastUpdateTime = -1000.0;
            internal double LastSearchTime = -1000.0;
            internal double LastReacquireTime = -1000.0;
            internal float SlantRangeNm;
            internal float OffBoresightDeg;
            internal float WeatherFactor = 1f;
            internal float SeaClutterFactor = 1f;
            internal bool WeatherDegraded;
            internal bool GimbalLimited;
            internal bool CentroidActive;
            internal Vector3 CentroidOffsetWorld;
            internal float CentroidWeight;
            internal bool DecoyCaptured;
            internal int LockedDecoyUid;
            internal bool DecoyIsShip;
            internal bool LoggedDecoyCapture;
            internal float SunLockProgress;
            internal bool IsChasingSun;
            internal bool LoggedSunLock;
            internal float LastSunOffLookDeg = 180f;
            internal float DircmProgress;
            internal bool IsDircmBroken;
            internal double DircmBreakEndTime = -1000.0;
            internal Vector3 DircmDriftDir;
            internal bool DircmSaturated;
            internal string ActiveDircmSuite = string.Empty;
            internal bool LoggedDircmBreak;
            internal InsCoastState Coast;
            internal GeoPosition CoastFrozenGeoPos;
            internal bool HasCoastFrozenGeoPos;
            internal GeoPosition CoastPredictedGeoPos;
            internal bool HasCoastPredictedGeoPos;
            internal ObjectBase OriginalTarget;
            internal bool BallisticCoastActive;
            internal double BallisticCoastStartTime = -1000.0;
            internal Vector3 BallisticCoastPosU;
            internal Vector3 BallisticCoastVelU;
            internal bool HadPriorIrLock;
            internal bool WasDecoyCaptured;
            internal bool UsingPassiveRfMode;

            internal void Reset(int uid, string ammoName, in IrSeekerProfile profile, float antiCmNorm)
            {
                MissileUid = uid;
                AmmoName = ammoName ?? string.Empty;
                TargetName = string.Empty;
                Profile = profile;
                EffectiveAntiCmNorm = antiCmNorm;
                LookDirWorld = new Vec3(0f, 0f, 1f);
                HasLookDir = false;
                LastUpdateTime = -1000.0;
                LastSearchTime = -1000.0;
                LastReacquireTime = -1000.0;
                SlantRangeNm = 0f;
                OffBoresightDeg = 0f;
                WeatherFactor = 1f;
                SeaClutterFactor = 1f;
                WeatherDegraded = false;
                GimbalLimited = false;
                CentroidActive = false;
                CentroidOffsetWorld = Vector3.zero;
                CentroidWeight = 0f;
                DecoyCaptured = false;
                LockedDecoyUid = 0;
                DecoyIsShip = false;
                LoggedDecoyCapture = false;
                SunLockProgress = 0f;
                IsChasingSun = false;
                LoggedSunLock = false;
                LastSunOffLookDeg = 180f;
                DircmProgress = 0f;
                IsDircmBroken = false;
                DircmBreakEndTime = -1000.0;
                DircmDriftDir = Vector3.zero;
                DircmSaturated = false;
                ActiveDircmSuite = string.Empty;
                LoggedDircmBreak = false;
                Coast.Reset();
                CoastFrozenGeoPos = default;
                HasCoastFrozenGeoPos = false;
                CoastPredictedGeoPos = default;
                HasCoastPredictedGeoPos = false;
                OriginalTarget = null;
                BallisticCoastActive = false;
                BallisticCoastStartTime = -1000.0;
                BallisticCoastPosU = Vector3.zero;
                BallisticCoastVelU = Vector3.zero;
                HadPriorIrLock = false;
                WasDecoyCaptured = false;
                UsingPassiveRfMode = false;
            }
        }

        private static readonly Dictionary<int, IrMissileRecord> _irRecords =
            new Dictionary<int, IrMissileRecord>(64);

        private static readonly Stack<IrMissileRecord> _irPool =
            new Stack<IrMissileRecord>(64);

        private static System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, IrProfileBox> _irProfileCache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, IrProfileBox>();

        private sealed class IrProfileBox
        {
            public readonly IrSeekerProfile Profile;
            public IrProfileBox(in IrSeekerProfile p) => Profile = p;
        }

        private static readonly HashSet<string> _normalizedIrAntiCmIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _countedIrExcludedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static double _cachedEnvTime = double.NegativeInfinity;
        private static EnvironmentSnapshot _cachedEnv;

        // Thread-static contexts for ActiveRadarSeeker -> RadarCalculator.createRadarEcho
        [ThreadStatic]
        internal static Missile ActiveSeekerMissile;

        [ThreadStatic]
        internal static RfSeekerProfile ActiveSeekerProfile;

        [ThreadStatic]
        internal static EnvironmentSnapshot ActiveSeekerEnv;

        // Thread-static contexts for Phase 2 real-position antenna / gimbal FOV scope
        [ThreadStatic]
        internal static bool ActiveAntennaScopeActive;

        [ThreadStatic]
        internal static Missile ActiveAntennaMissile;

        [ThreadStatic]
        internal static Vector3 ActiveLookDirWorld;

        [ThreadStatic]
        internal static float ActiveEffectiveGimbalHalfDeg;

        [ThreadStatic]
        internal static bool ActiveIsPoppingUp;

        [ThreadStatic]
        internal static bool ActiveBallisticAbortActive;

        // Thread-static contexts for Utils.GetInterceptionChance outer -> inner overload
        [ThreadStatic]
        internal static Missile InterceptMissile;

        [ThreadStatic]
        internal static ObjectBase InterceptTarget;

        // Session telemetry counters (F10 SeekerDebugOverlay)
        internal static int TotalClassifiedCount;
        internal static int LookdownEvents;
        internal static int DopplerNotchEvents;
        internal static int MultipathEvents;
        internal static int WaveShadowEvents;
        internal static int StaticLowAltReplacements;
        internal static int GimbalLimitEvents;
        internal static int AesaScanLossEvents;
        internal static int InsCoastEvents;
        internal static int DatalinkCueEvents;
        internal static int ReacquireSuccessEvents;
        internal static int BolGateEvents;
        internal static int NormalizedAntiChaffCount;
        internal static int ChaffCaptureEvents;
        internal static int ActiveRepeaterCaptureEvents;
        internal static int EwAssistedChaffEvents;
        internal static int CentroidPullEvents;

        // IR/IIR telemetry counters
        internal static int IrClassifiedCount;
        internal static int FlareCaptureEvents;
        internal static int AsuwDecoyCaptureEvents;
        internal static int IrCentroidPullEvents;
        internal static int DircmBreakEvents;
        internal static int SunSpoofEvents;
        internal static int IrExcludedNonThermalCount;
        internal static int IrNormalizedAntiCmCount;
        internal static string LastSunSpoofSummary = string.Empty;

        // Optical / Laser & TV/EO telemetry counters
        internal static int LaserCloudBlockedEvents;
        internal static int LaserWeatherBlockedEvents;
        internal static int LaserDayOnlyBlockedEvents;
        internal static int LaserPodMaskedEvents;
        internal static int LaserDayOnlyPodAuditedCount;
        internal static int TvCloudBlockedEvents;
        internal static int TvSunGlareEvents;
        internal static int TvLowContrastEvents;
        internal static int OpticalGimbalLimitEvents;
        internal static int OpticalCoastEvents;
        internal static int OpticalReacquireEvents;

        // Sea-skimmer wave-crest hazard & land-attack nav telemetry counters
        internal static int WaveCrestRiskEvents;
        internal static int WaveCrestStrikeEvents;
        internal static int AdaptiveRadaltLiftEvents;
        internal static int GnssJammedEvents;
        internal static int TercomFixEvents;
        internal static int TercomFlatDeniedEvents;
        internal static int DsmacLockEvents;
        internal static int DsmacWeatherDegradedEvents;
        internal static int LandNavDriftAppliedEvents;

        internal static int ActiveTrackedCount => _records.Count;
        internal static int ActiveIrTrackedCount => _irRecords.Count;
        internal static int ActiveOpticalTrackedCount => _opticalRecords.Count;
        internal static int ActiveWaveHazardCount => _waveHazardRecords.Count;
        internal static int ActiveLandNavCount => _landNavRecords.Count;
        internal static EnvironmentSnapshot LastEnvironment => _cachedEnv;

        private const int MaxFloatingWrecks = 32;
        internal static readonly List<ObjectBase> FloatingWrecks = new List<ObjectBase>(MaxFloatingWrecks);

        private const double WaterCheckCacheIntervalSec = 0.25;
        private const float DirectLosHeightOffsetUnity = 0.0453571f;
        private const int TerrainLayerMask = 1024;
        private const double FloatingWreckLosCacheIntervalSec = 0.30;

        private struct WaterCheckCacheEntry
        {
            internal double Time;
            internal bool IsOverWater;
        }

        private struct AimpointLandCacheEntry
        {
            internal double Lat;
            internal double Lon;
            internal bool IsOverLand;
        }

        private struct FloatingWreckLosCacheEntry
        {
            internal double Time;
            internal bool HasLos;
        }

        private static readonly Dictionary<int, WaterCheckCacheEntry> _waterCheckCache =
            new Dictionary<int, WaterCheckCacheEntry>(64);

        private static readonly Dictionary<int, AimpointLandCacheEntry> _aimpointOverLandCache =
            new Dictionary<int, AimpointLandCacheEntry>(32);

        private static readonly Dictionary<long, FloatingWreckLosCacheEntry> _floatingWreckLosCache =
            new Dictionary<long, FloatingWreckLosCacheEntry>(32);

        private static readonly List<long> _losPruneKeys = new List<long>(16);

        internal static bool ResolveMissileIsOverWater(Missile missile, double now)
        {
            if (missile == null)
                return true;

            if (now >= missile._launchTime + 0.25
                && missile._hasControl
                && missile.NeedsTerrainHeightCalculation
                && float.IsFinite(missile.TerrainHeightInUnity)
                && MathF.Abs(missile.TerrainHeightInUnity) > 1e-6f)
            {
                return missile.TerrainHeightInUnity <= 0.001f;
            }

            int uid = missile.UniqueID;
            if (_waterCheckCache.TryGetValue(uid, out WaterCheckCacheEntry cached)
                && now >= cached.Time
                && (now - cached.Time) < WaterCheckCacheIntervalSec)
            {
                return cached.IsOverWater;
            }

            bool isOverWater = TerrainUtils.GetHeightAt(missile._geoPosition) <= 0.001f;
            if (_waterCheckCache.Count >= 512)
                _waterCheckCache.Clear();
            _waterCheckCache[uid] = new WaterCheckCacheEntry { Time = now, IsOverWater = isOverWater };
            return isOverWater;
        }

        internal static bool ResolveAimpointOverLand(Missile missile)
        {
            if (missile == null)
                return false;

            GeoPosition aim = missile.AimPointGeoPosition;
            int uid = missile.UniqueID;
            if (_aimpointOverLandCache.TryGetValue(uid, out AimpointLandCacheEntry cached)
                && Math.Abs(aim._latitude - cached.Lat) <= 1e-6
                && Math.Abs(aim._longitude - cached.Lon) <= 1e-6)
            {
                return cached.IsOverLand;
            }

            bool isOverLand = TerrainUtils.GetHeightAt(aim) > 0.001f;
            if (_aimpointOverLandCache.Count >= 512)
                _aimpointOverLandCache.Clear();
            _aimpointOverLandCache[uid] = new AimpointLandCacheEntry
            {
                Lat = aim._latitude,
                Lon = aim._longitude,
                IsOverLand = isOverLand
            };
            return isOverLand;
        }

        internal static bool HasFloatingWreckDirectLos(WeaponBase weapon, ObjectBase wreck)
        {
            if (weapon == null || wreck == null)
                return false;

            double now = GameTime.missionElapsedTime;
            long key = CompositeKeyTable<int>.Pack(weapon.UniqueID, wreck.UniqueID);
            if (_floatingWreckLosCache.TryGetValue(key, out FloatingWreckLosCacheEntry cached)
                && now >= cached.Time
                && (now - cached.Time) < FloatingWreckLosCacheIntervalSec)
            {
                return cached.HasLos;
            }

            Vector3 p1 = weapon.transform.position;
            Vector3 p2 = wreck.transform.position;
            float distU = (p2 - p1).magnitude;
            p1.y += DirectLosHeightOffsetUnity;
            p2.y += DirectLosHeightOffsetUnity;
            bool hasLos = !(distU > 1e-4f && Physics.Raycast(p1, p2 - p1, distU * 0.999f, TerrainLayerMask));

            if (_floatingWreckLosCache.Count >= 512)
                _floatingWreckLosCache.Clear();
            _floatingWreckLosCache[key] = new FloatingWreckLosCacheEntry { Time = now, HasLos = hasLos };
            return hasLos;
        }

        internal static void RegisterFloatingWreck(ObjectBase obj)
        {
            if (obj == null || !(obj is Vessel || obj is Submarine))
                return;

            for (int i = FloatingWrecks.Count - 1; i >= 0; i--)
            {
                ObjectBase existing = FloatingWrecks[i];
                if (existing == null || !existing._hasControl || existing.isSubmerged())
                {
                    FloatingWrecks.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(existing, obj))
                    return;
            }

            if (FloatingWrecks.Count < MaxFloatingWrecks)
                FloatingWrecks.Add(obj);
        }

        internal static void RemoveFloatingWreck(ObjectBase obj)
        {
            if (obj == null)
                return;

            int wreckUid = obj.UniqueID;
            if (_floatingWreckLosCache.Count > 0)
            {
                uint uid = (uint)wreckUid;
                _losPruneKeys.Clear();
                foreach (var kv in _floatingWreckLosCache)
                {
                    if ((uint)kv.Key == uid)
                        _losPruneKeys.Add(kv.Key);
                }
                for (int i = 0; i < _losPruneKeys.Count; i++)
                    _floatingWreckLosCache.Remove(_losPruneKeys[i]);
            }

            for (int i = FloatingWrecks.Count - 1; i >= 0; i--)
            {
                ObjectBase existing = FloatingWrecks[i];
                if (existing == null || ReferenceEquals(existing, obj))
                    FloatingWrecks.RemoveAt(i);
            }
        }

        internal static void ClearAll()
        {
            FloatingWrecks.Clear();
            _waterCheckCache.Clear();
            _aimpointOverLandCache.Clear();
            _floatingWreckLosCache.Clear();
            _arhPropCache.Clear();
            foreach (var kv in _records)
            {
                if (_pool.Count < 256)
                    _pool.Push(kv.Value);
            }
            _records.Clear();
            foreach (var kv in _irRecords)
            {
                if (_irPool.Count < 128)
                    _irPool.Push(kv.Value);
            }
            _irRecords.Clear();
            foreach (var kv in _opticalRecords)
            {
                if (_opticalPool.Count < 64)
                    _opticalPool.Push(kv.Value);
            }
            _opticalRecords.Clear();
            SalvoCoordinator.ClearAll();
            if (!SPEAR.Radar.RadarPlugin.IsActive)
                ChaffCloudManager.ClearAll();
            else
                ChaffCloudManager.ClearEntriesOnly();
            IrDircmManager.ClearAll();
            _cachedEnvTime = double.NegativeInfinity;
            LookdownEvents = 0;
            DopplerNotchEvents = 0;
            MultipathEvents = 0;
            WaveShadowEvents = 0;
            StaticLowAltReplacements = 0;
            GimbalLimitEvents = 0;
            AesaScanLossEvents = 0;
            InsCoastEvents = 0;
            DatalinkCueEvents = 0;
            ReacquireSuccessEvents = 0;
            BolGateEvents = 0;
            ChaffCaptureEvents = 0;
            ActiveRepeaterCaptureEvents = 0;
            EwAssistedChaffEvents = 0;
            CentroidPullEvents = 0;
            FlareCaptureEvents = 0;
            AsuwDecoyCaptureEvents = 0;
            IrCentroidPullEvents = 0;
            DircmBreakEvents = 0;
            SunSpoofEvents = 0;
            LastSunSpoofSummary = string.Empty;
            LaserCloudBlockedEvents = 0;
            LaserWeatherBlockedEvents = 0;
            LaserDayOnlyBlockedEvents = 0;
            LaserPodMaskedEvents = 0;
            TvCloudBlockedEvents = 0;
            TvSunGlareEvents = 0;
            TvLowContrastEvents = 0;
            OpticalGimbalLimitEvents = 0;
            OpticalCoastEvents = 0;
            OpticalReacquireEvents = 0;
            foreach (var kv in _waveHazardRecords)
            {
                if (_waveHazardPool.Count < 128)
                    _waveHazardPool.Push(kv.Value);
            }
            _waveHazardRecords.Clear();
            foreach (var kv in _landNavRecords)
            {
                if (_landNavPool.Count < 64)
                    _landNavPool.Push(kv.Value);
            }
            _landNavRecords.Clear();
            WaveCrestRiskEvents = 0;
            WaveCrestStrikeEvents = 0;
            AdaptiveRadaltLiftEvents = 0;
            GnssJammedEvents = 0;
            TercomFixEvents = 0;
            TercomFlatDeniedEvents = 0;
            DsmacLockEvents = 0;
            DsmacWeatherDegradedEvents = 0;
            LandNavDriftAppliedEvents = 0;
            SPEAR.Seeker.Patches.LaserSeekerHelpers.ClearFailureState();
            SPEAR.Seeker.Patches.TvSeekerHelpers.ClearFailureState();
        }

        internal static void RemoveWeapon(int weaponUid)
        {
            _waterCheckCache.Remove(weaponUid);
            _aimpointOverLandCache.Remove(weaponUid);
            if (_floatingWreckLosCache.Count > 0)
            {
                _losPruneKeys.Clear();
                foreach (var kv in _floatingWreckLosCache)
                {
                    if ((int)(kv.Key >> 32) == weaponUid)
                        _losPruneKeys.Add(kv.Key);
                }
                for (int i = 0; i < _losPruneKeys.Count; i++)
                    _floatingWreckLosCache.Remove(_losPruneKeys[i]);
            }
            if (_opticalRecords.TryGetValue(weaponUid, out OpticalWeaponRecord optRec))
            {
                _opticalRecords.Remove(weaponUid);
                if (_opticalPool.Count < 64)
                    _opticalPool.Push(optRec);
            }
            if (_waveHazardRecords.TryGetValue(weaponUid, out WaveHazardRecord waveRec))
            {
                _waveHazardRecords.Remove(weaponUid);
                if (_waveHazardPool.Count < 128)
                    _waveHazardPool.Push(waveRec);
            }
            if (_landNavRecords.TryGetValue(weaponUid, out LandAttackNavRecord navRec))
            {
                _landNavRecords.Remove(weaponUid);
                if (_landNavPool.Count < 64)
                    _landNavPool.Push(navRec);
            }
            RemoveMissile(weaponUid);
        }

        internal static RadaltGuidanceTier ResolveRadaltTier(AmmunitionParameters ap)
        {
            if (ap == null)
                return RadaltGuidanceTier.None;

            if (_radaltTierCache.TryGetValue(ap, out RadaltTierBox box))
                return box.Tier;

            float seaSkimFt = ap._seaSkimmingAltFeet;
            float termFt = ap._terminalAltUnity > 0f ? ap._terminalAltUnity * SpearUnits.MetersPerUnity * 3.28084f : -1f;
            float finalFt = ap._finalFlightPhaseAltUnity > 0f ? ap._finalFlightPhaseAltUnity * SpearUnits.MetersPerUnity * 3.28084f : -1f;
            bool isModern = false;
            if (IsRfSeekerAmmo(ap))
                isModern = ResolveProfile(ap).Generation >= RfSeekerGeneration.ModernMonopulsePd;
            else if (IsIrSeekerAmmo(ap))
                isModern = ResolveIrProfile(ap).Generation >= IrSeekerGeneration.ImagingIirAsuwLand;

            bool isAswSubmunition = ap._targetType == Ammunition.Target.ASW || ap._submunitionType == Ammunition.Type.Torpedo;
            RadaltGuidanceTier tier = SeaSkimmerHazardMath.ClassifyRadaltTier(
                ap._ammunitionFileName, seaSkimFt, termFt, finalFt, ap._iocDate, isModern, isAswSubmunition);
            _radaltTierCache.Add(ap, new RadaltTierBox(tier));
            return tier;
        }

        internal static LandAttackNavProfile ResolveLandAttackNavProfile(AmmunitionParameters ap)
        {
            if (ap == null)
                return LandAttackNavProfile.None;

            if (_landNavProfileCache.TryGetValue(ap, out LandNavProfileBox box))
                return box.Profile;

            bool isNone = ap._guidanceType == AmmunitionParameters.GuidanceType.None;
            bool hasLandCap = ap._landAttack != null && ap._landAttack.Count > 0;
            float maxRangeNm = ap._launchRangesInUnity.y * SpearUnits.NmiPerUnity;
            bool isAaw = ap._targetType == Ammunition.Target.AAW;
            bool isRadioCommand = ap._midCourseCorrection != null && ap._midCourseCorrection.IsRadioCommand;
            bool isAntiRadiation = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
            bool isProjectile = ap._type == Ammunition.Type.Projectile;
            LandAttackNavProfile profile = LandNavClassifier.Classify(
                ap._ammunitionFileName, isNone, ap._terrainFollowFlight, hasLandCap, ap._iocDate, maxRangeNm,
                isAaw, isRadioCommand, isAntiRadiation, isProjectile);
            _landNavProfileCache.Add(ap, new LandNavProfileBox(in profile));
            return profile;
        }

        internal static WaveHazardRecord GetOrCreateWaveHazardRecord(Missile missile, RadaltGuidanceTier tier)
        {
            if (missile == null)
                return null;
            int uid = missile.UniqueID;
            if (!_waveHazardRecords.TryGetValue(uid, out WaveHazardRecord rec))
            {
                rec = _waveHazardPool.Count > 0 ? _waveHazardPool.Pop() : new WaveHazardRecord();
                string ammoName = missile._ap != null ? missile._ap._ammunitionFileName : missile.DisplayNameShort;
                rec.Reset(uid, ammoName, tier);
                _waveHazardRecords[uid] = rec;
            }
            return rec;
        }

        internal static bool TryGetWaveHazardRecord(int uid, out WaveHazardRecord rec)
        {
            return _waveHazardRecords.TryGetValue(uid, out rec);
        }

        internal static void CopyActiveWaveHazardRecords(List<WaveHazardRecord> dest)
        {
            dest.Clear();
            double now = GameTime.missionElapsedTime;
            foreach (var kv in _waveHazardRecords)
            {
                WaveHazardRecord rec = kv.Value;
                if (now - rec.LastEvalTime <= 15.0 || rec.State.AdaptiveFloorApplied)
                    dest.Add(rec);
            }
        }

        internal static LandAttackNavRecord GetOrCreateLandNavRecord(Missile missile, in LandAttackNavProfile profile)
        {
            if (missile == null)
                return null;
            int uid = missile.UniqueID;
            if (!_landNavRecords.TryGetValue(uid, out LandAttackNavRecord rec))
            {
                rec = _landNavPool.Count > 0 ? _landNavPool.Pop() : new LandAttackNavRecord();
                string ammoName = missile._ap != null ? missile._ap._ammunitionFileName : missile.DisplayNameShort;
                rec.Reset(uid, ammoName, in profile);
                _landNavRecords[uid] = rec;
            }
            return rec;
        }

        internal static bool TryGetLandNavRecord(int uid, out LandAttackNavRecord rec)
        {
            return _landNavRecords.TryGetValue(uid, out rec);
        }

        internal static void CopyActiveLandNavRecords(List<LandAttackNavRecord> dest)
        {
            dest.Clear();
            double now = GameTime.missionElapsedTime;
            foreach (var kv in _landNavRecords)
            {
                LandAttackNavRecord rec = kv.Value;
                if (now - rec.LastEvalTime <= 15.0)
                    dest.Add(rec);
            }
        }

        internal static OpticalSeekerProfile ResolveLaserProfile(AmmunitionParameters ap, WeaponBase weapon = null)
        {
            if (ap == null)
                return default;
            bool isBomb = ap._type == Ammunition.Type.Bomb || weapon is Bomb;
            bool isProjectile = ap._type == Ammunition.Type.Projectile;
            float rawPassiveNm = ap._seekerPassiveRange * SpearUnits.NmiPerUnity;
            return OpticalClassifier.ResolveLaserProfile(ap._ammunitionFileName, isBomb, isProjectile, rawPassiveNm);
        }

        internal static bool IsLaserSeekerWeapon(WeaponBase wb)
        {
            if (wb == null || wb._ap == null)
                return false;
            return wb._seeker is LaserSeeker || wb._ap._guidanceType == AmmunitionParameters.GuidanceType.LaserHoming;
        }

        internal static bool IsTvSeekerWeapon(WeaponBase wb)
        {
            if (wb == null || wb._ap == null)
                return false;
            return wb._seeker is TVSeeker || wb._ap._guidanceType == AmmunitionParameters.GuidanceType.TVHoming;
        }

        internal static OpticalSeekerProfile ResolveTvProfile(AmmunitionParameters ap, WeaponBase weapon = null)
        {
            if (ap == null)
                return default;
            bool isBomb = ap._type == Ammunition.Type.Bomb || weapon is Bomb;
            float rawPassiveNm = ap._seekerPassiveRange * SpearUnits.NmiPerUnity;
            return OpticalClassifier.ResolveTvProfile(
                ap._ammunitionFileName,
                ap._displayedName,
                isBomb,
                ap._nightVisionLevel,
                ap._zoom,
                ap._sharedSensorLink,
                rawPassiveNm);
        }

        internal static OpticalWeaponRecord GetOrCreateOpticalRecord(WeaponBase weapon, in OpticalSeekerProfile profile)
        {
            if (weapon == null)
                return null;

            int uid = weapon.UniqueID;
            if (!_opticalRecords.TryGetValue(uid, out OpticalWeaponRecord rec))
            {
                rec = _opticalPool.Count > 0 ? _opticalPool.Pop() : new OpticalWeaponRecord();
                string ammoName = weapon._ap != null ? weapon._ap._ammunitionFileName : weapon.DisplayNameShort;
                rec.Reset(uid, ammoName, in profile);
                rec.LastEvalTime = GameTime.missionElapsedTime;
                _opticalRecords[uid] = rec;
            }
            else
            {
                rec.Profile = profile;
            }
            return rec;
        }

        internal static bool TryGetOpticalRecord(int weaponUid, out OpticalWeaponRecord rec)
        {
            return _opticalRecords.TryGetValue(weaponUid, out rec);
        }

        internal static void CopyActiveOpticalRecords(List<OpticalWeaponRecord> dest)
        {
            dest.Clear();
            double now = GameTime.missionElapsedTime;
            foreach (var kv in _opticalRecords)
            {
                OpticalWeaponRecord rec = kv.Value;
                if (now - rec.LastEvalTime <= 15.0)
                    dest.Add(rec);
            }
        }

        internal static void RemoveMissile(int missileUid)
        {
            SalvoCoordinator.RemoveMissile(missileUid);
            _arhPropCache.RemoveByHighKey(missileUid);
            _arhPropCache.RemoveByLowKey(missileUid);
            if (_records.TryGetValue(missileUid, out SeekerTelemetryRecord rec))
            {
                _records.Remove(missileUid);
                if (_pool.Count < 256)
                    _pool.Push(rec);
            }
            if (_irRecords.TryGetValue(missileUid, out IrMissileRecord irRec))
            {
                _irRecords.Remove(missileUid);
                if (_irPool.Count < 128)
                    _irPool.Push(irRec);
            }
        }

        internal static void ClearIrProfileCache()
        {
            _irProfileCache = new System.Runtime.CompilerServices.ConditionalWeakTable<AmmunitionParameters, IrProfileBox>();
            _normalizedIrAntiCmIds.Clear();
            _countedIrExcludedIds.Clear();
            IrClassifiedCount = 0;
            IrExcludedNonThermalCount = 0;
            IrNormalizedAntiCmCount = 0;
        }

        internal static void MarkIrAntiCmNormalized(string ammoId)
        {
            if (!string.IsNullOrEmpty(ammoId) && _normalizedIrAntiCmIds.Add(ammoId))
                IrNormalizedAntiCmCount++;
        }

        internal static bool TryGetIrRecord(int missileUid, out IrMissileRecord rec)
        {
            return _irRecords.TryGetValue(missileUid, out rec);
        }

        internal static IrMissileRecord GetOrCreateIrRecord(Missile missile, in IrSeekerProfile profile)
        {
            if (missile == null)
                return null;

            int uid = missile.UniqueID;
            if (!_irRecords.TryGetValue(uid, out IrMissileRecord rec))
            {
                rec = _irPool.Count > 0 ? _irPool.Pop() : new IrMissileRecord();
                string ammoName = missile._ap != null ? missile._ap._ammunitionFileName : missile.DisplayNameShort;
                float antiCm = ResolveEffectiveIrAntiCm(missile._ap, in profile);
                rec.Reset(uid, ammoName, in profile, antiCm);
                rec.LastUpdateTime = GameTime.missionElapsedTime;
                _irRecords[uid] = rec;
            }
            else
            {
                rec.Profile = profile;
                rec.EffectiveAntiCmNorm = ResolveEffectiveIrAntiCm(missile._ap, in profile);
            }
            return rec;
        }

        internal static void CopyActiveIrRecords(List<IrMissileRecord> dest)
        {
            dest.Clear();
            double now = GameTime.missionElapsedTime;
            foreach (var kv in _irRecords)
            {
                IrMissileRecord rec = kv.Value;
                if (now - rec.LastSearchTime <= 15.0 || now - rec.LastUpdateTime <= 15.0 || rec.Coast.IsCoasting || rec.BallisticCoastActive)
                    dest.Add(rec);
            }
        }

        internal static float ResolveEffectiveIrAntiCm(AmmunitionParameters ap, in IrSeekerProfile profile)
        {
            if (ap == null)
                return profile.MissingAntiCmBaseline;

            string ammoId = ap._ammunitionFileName;
            if (!string.IsNullOrEmpty(ammoId) && IrClassifier.TryGetRow(ammoId, out IrSeekerCatalogRow row) && !row.HasExplicitAntiCmBonus)
            {
                return profile.MissingAntiCmBaseline;
            }

            return Mathf.Clamp(ap._antiChaffBonus, 0f, 0.95f);
        }

        internal static bool IsIrSeekerAmmo(AmmunitionParameters ap)
        {
            if (ap == null || ap._type != Ammunition.Type.Missile && ap._type != Ammunition.Type.Bomb)
                return false;

            return ap._guidanceType == AmmunitionParameters.GuidanceType.IRHoming;
        }

        internal static bool IsTorpedoDeliveryShot(Missile missile)
        {
            if (missile == null)
                return false;

            if (missile._ap != null)
                return missile._ap.IsTorpedoDeliveryShot(missile.CurrentIntendedTargetObject);

            return missile._usingSubmunition;
        }

        internal static bool HasActiveIrLauncherGuidance(Missile missile)
        {
            if (missile == null || missile.ConnectionLost.Value || missile.ConnectionLostForever.Value)
                return false;

            if (missile._onWire)
                return true;

            return missile._ap != null
                && missile._ap._midCourseCorrection != null
                && missile._ap._midCourseCorrection.AllowsLauncherGuidance;
        }

        internal static void StandDownIrSeekerForTorpedoDelivery(Missile missile, IRSeeker seeker = null)
        {
            if (missile == null)
                return;

            IRSeeker irSeeker = seeker ?? (missile._seeker as IRSeeker);
            if (irSeeker != null)
            {
                if (irSeeker.IsOn != null && irSeeker.IsOn.Value)
                    irSeeker.setActive(false);
                irSeeker._strongestSensorEcho = null;
                irSeeker._lockedOnTarget = null;
                irSeeker._lockedOnCountermeasure = null;
            }

            if (_irRecords.TryGetValue(missile.UniqueID, out IrMissileRecord rec))
            {
                rec.Coast.CancelCoast(clearPriorLock: true);
                rec.HasCoastFrozenGeoPos = false;
                rec.HasCoastPredictedGeoPos = false;
                rec.BallisticCoastActive = false;
                rec.BallisticCoastStartTime = -1000.0;
                rec.BallisticCoastPosU = Vector3.zero;
                rec.BallisticCoastVelU = Vector3.zero;
                rec.DecoyCaptured = false;
                rec.LockedDecoyUid = 0;
                rec.DecoyIsShip = false;
                rec.LoggedDecoyCapture = false;
                rec.CentroidActive = false;
                rec.CentroidOffsetWorld = Vector3.zero;
                rec.CentroidWeight = 0f;
                rec.HadPriorIrLock = false;
                rec.WasDecoyCaptured = false;
                rec.IsChasingSun = false;
                rec.SunLockProgress = 0f;
                rec.IsDircmBroken = false;
                rec.DircmProgress = 0f;
                rec.GimbalLimited = false;
                rec.OriginalTarget = null;
            }
        }

        internal static bool IsIrSeekerMissile(Missile missile)
        {
            if (missile == null || missile._ap == null)
                return false;

            if (missile._seeker is IRSeeker)
                return true;

            return missile._ap._guidanceType == AmmunitionParameters.GuidanceType.IRHoming &&
                missile._seeker is not ActiveRadarSeeker &&
                missile._seeker is not SemiActiveRadarSeeker &&
                missile._seeker is not RadiationSeeker &&
                missile._seeker is not TVSeeker &&
                missile._seeker is not LaserSeeker;
        }

        internal static bool IsLoblAirIrMissile(AmmunitionParameters ap)
        {
            if (ap == null || ap._type != Ammunition.Type.Missile)
                return false;
            bool airCapable = ap._targetType == Ammunition.Target.AAW ||
                (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
            if (!airCapable || ap._guidanceType != AmmunitionParameters.GuidanceType.IRHoming || !ap._targetRequired)
                return false;
            if (ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance)
                return false;
            return ap._seekerPassiveRange > 0f && ap._maxLaunchRangeInMiles <= 80f;
        }

        internal static IrSeekerProfile ResolveIrProfile(AmmunitionParameters ap)
        {
            if (ap == null)
                return IrClassifier.Classify(null);

            if (_irProfileCache.TryGetValue(ap, out IrProfileBox boxed))
                return boxed.Profile;

            string ammoName = ap._ammunitionFileName ?? string.Empty;
            bool isAaw = ap._targetType == Ammunition.Target.AAW ||
                (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
            bool isAsuw = ap._targetType == Ammunition.Target.ASuW ||
                (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.ASuW);
            bool hasMidCourse = ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance;

            bool hasExplicitGimbal = ap._seekerGimbalFOV > 0.1f;
            bool hasExplicitAntiCm = true;
            if (IrClassifier.TryGetRow(ammoName, out IrSeekerCatalogRow row))
                hasExplicitAntiCm = row.HasExplicitAntiCmBonus;

            IrSeekerProfile profile = IrClassifier.Classify(
                ammoName,
                ap._natoDisplayedName,
                isAaw,
                isAsuw,
                ap._isRearAspectOnly,
                hasExplicitGimbal,
                ap._seekerGimbalFOV,
                hasExplicitAntiCm,
                ap._antiChaffBonus,
                hasTargetMemory: false,
                hasMidCourse: hasMidCourse,
                hasExplicitInsDrift: false,
                insDriftDegPerMin: ap._insDrift);

            _irProfileCache.Add(ap, new IrProfileBox(in profile));
            IrClassifiedCount++;
            if (profile.IsExcludedNonThermal && !string.IsNullOrEmpty(ammoName) && _countedIrExcludedIds.Add(ammoName))
                IrExcludedNonThermalCount++;
            return profile;
        }

        internal static bool TryGetRecord(int missileUid, out SeekerTelemetryRecord rec)
        {
            return _records.TryGetValue(missileUid, out rec);
        }

        internal static SeekerTelemetryRecord GetOrCreateRecord(Missile missile, in RfSeekerProfile profile)
        {
            if (missile == null)
                return null;

            int uid = missile.UniqueID;
            if (!_records.TryGetValue(uid, out SeekerTelemetryRecord rec))
            {
                rec = _pool.Count > 0 ? _pool.Pop() : new SeekerTelemetryRecord();
                string ammoName = missile._ap != null ? missile._ap._ammunitionFileName : missile.DisplayNameShort;
                string gLabel = ResolveGuidanceLabel(missile._ap);
                rec.Reset(uid, ammoName, gLabel, in profile);
                rec.SalvoSlotIndex = SalvoCoordinator.GetSlotIndex(uid);
                rec.LastTouchTime = GameTime.missionElapsedTime;
                _records[uid] = rec;
            }
            else
            {
                rec.Profile = profile;
                rec.LastTouchTime = GameTime.missionElapsedTime;
            }

            return rec;
        }

        internal static void CopyActiveRecords(List<SeekerTelemetryRecord> dest)
        {
            dest.Clear();
            double now = GameTime.missionElapsedTime;

            // Read-only snapshot for diagnostics UI: never mutate or prune live mid-course / surface
            // records here (missile destruction & mission reload already handle lifecycle removal).
            foreach (var kv in _records)
            {
                SeekerTelemetryRecord rec = kv.Value;
                double latest = rec.LastEvalTime > rec.LastTouchTime ? rec.LastEvalTime : rec.LastTouchTime;
                if (now - latest <= 15.0 || rec.Coast.IsCoasting)
                    dest.Add(rec);
            }
        }

        internal static EnvironmentSnapshot CaptureEnvironmentSnapshot(bool forceRefresh = false)
        {
            double now = GameTime.missionElapsedTime;
            if (!double.IsNegativeInfinity(_cachedEnvTime))
            {
                if (now < _cachedEnvTime - 0.5)
                {
                    // Mission reloaded / restarted
                    ClearAll();
                }
                else if (!forceRefresh && Math.Abs(now - _cachedEnvTime) < 1e-6)
                {
                    return _cachedEnv;
                }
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
            float cloudBaseMeters = 1067f;
            float cloudTopMeters = 1158f;
            if (clouds == CloudCoverKind.Scattered)
            {
                cloudBaseMeters = 15.874985f * SpearUnits.MetersPerUnity;
                cloudTopMeters = 43.089245f * SpearUnits.MetersPerUnity;
            }
            else if (clouds == CloudCoverKind.Broken)
            {
                cloudBaseMeters = 15.874985f * SpearUnits.MetersPerUnity;
                cloudTopMeters = 65.76779f * SpearUnits.MetersPerUnity;
            }
            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudsManager cm = Singleton<CloudsManager>.Instance;
                windKnots = cm.GetWindSpeedInKnots();
                Vector3 wd = cm.GetWindDirectionVector();
                windDirX = wd.x;
                windDirZ = wd.z;
                if (clouds == CloudCoverKind.Overcast)
                {
                    CloudParameters cp = cm.getCloudParameters();
                    if (cp != null && cp._cloudLayerBlendEndHeight > cp._cloudLayerBlendStartHeight)
                    {
                        cloudBaseMeters = cp._cloudLayerBlendStartHeight * SpearUnits.MetersPerUnity;
                        cloudTopMeters = cp._cloudLayerBlendEndHeight * SpearUnits.MetersPerUnity;
                    }
                }
            }

            _cachedEnv = EnvironmentSnapshot.FromSeaState(
                seaState,
                now,
                isRaining,
                isSnowing,
                isFog,
                clouds,
                cloudBaseMeters: cloudBaseMeters,
                cloudTopMeters: cloudTopMeters,
                sunlightIntensity: sunlight,
                windSpeedKnots: windKnots,
                windDirX: windDirX,
                windDirZ: windDirZ);
            if (env != null)
                _cachedEnvTime = now;
            return _cachedEnv;
        }

        internal static bool IsRfSeekerAmmo(AmmunitionParameters ap)
        {
            if (ap == null)
                return false;

            // Strict isolation: only ARH, SARH, and pure RadioCommand RF missiles.
            // AntiRadiationHoming (RadiationSeeker), IR, TV, Laser, Sonar, and Wake are excluded.
            // Note: ActiveRadarHoming missiles with SecondaryPassiveRadarGuidanceType=Full
            // (e.g. PL-15, AIM-260, AIM-120D-3, LRASM, SM-6, SS-N-12/19/22, TASM) are genuine active
            // RF seekers whose passive fallback is handled safely by SeekerPassiveHojScopePatch.
            AmmunitionParameters.GuidanceType g = ap._guidanceType;
            if (g == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                g == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
                return true;

            return g == AmmunitionParameters.GuidanceType.None &&
                   ap._midCourseCorrection != null &&
                   ap._midCourseCorrection.IsRadioCommand;
        }

        internal static bool IsRfSeekerMissile(Missile missile)
        {
            if (missile == null || missile._ap == null)
                return false;

            SeekerBase seeker = missile._seeker;
            if (seeker is IRSeeker || seeker is RadiationSeeker || seeker is TVSeeker || seeker is LaserSeeker)
                return false;

            return IsRfSeekerAmmo(missile._ap);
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

        internal static RfSeekerProfile ResolveProfile(AmmunitionParameters ap)
        {
            if (ap == null)
                return RfSeekerProfile.FromGeneration(RfSeekerGeneration.ModernMonopulsePd, RfBand.X);

            if (Catalog.TryGetRfSeekerProfile(ap, out RfSeekerProfile cached))
                return cached;

            RfBand band = ConvertFrequency(ap._frequency);
            // Many Workshop modern ARH INIs (AIM-120C/D, Meteor, PL-15, Aster, R-77) author
            // MidCourseCorrection=RadioCommand instead of Datalink; AllowsLauncherGuidance covers both.
            bool hasDatalink = ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance;
            bool isPureRadioCommand = ap._guidanceType == AmmunitionParameters.GuidanceType.None
                && ap._midCourseCorrection != null
                && ap._midCourseCorrection.IsRadioCommand;

            bool hasExplicitGimbal = false;
            bool hasExplicitInsDrift = false;
            string ammoName = ap._ammunitionFileName;
            if (!string.IsNullOrEmpty(ammoName) && _iniFlagsByAmmoName.TryGetValue(ammoName, out IniSeekerFlags flags))
            {
                hasExplicitGimbal = flags.HasExplicitGimbalFov;
                hasExplicitInsDrift = flags.HasExplicitInsDrift;
            }

            RfSeekerProfile profile = Classifier.Classify(
                ammoName,
                band,
                ap._waveLength,
                ap._antiJammerBonus,
                hasDatalink,
                hasExplicitGimbal,
                ap._seekerGimbalFOV,
                ap._wideSeekerFOV > 0f ? ap._wideSeekerFOV : ap._seekerFOV,
                hasExplicitInsDrift,
                ap._insDrift,
                isPureRadioCommand,
                ap._antiChaffBonus < 0.999f ? ap._antiChaffBonus : float.NaN);

            Catalog.SetRfSeekerProfile(ap, profile);
            TotalClassifiedCount++;
            return profile;
        }

        internal static void RecordEval(
            Missile missile,
            ObjectBase target,
            in RfSeekerProfile profile,
            in RfSeekerEvalResult eval,
            bool isBistatic,
            bool lockBlocked)
        {
            if (missile == null)
                return;

            SeekerTelemetryRecord rec = GetOrCreateRecord(missile, in profile);
            if (rec == null)
                return;

            rec.LastEval = eval;
            rec.LastEvalTime = GameTime.missionElapsedTime;
            rec.LastTouchTime = rec.LastEvalTime;
            rec.IsBistatic = isBistatic;
            rec.ActiveLockBlocked = lockBlocked;

            if (target != null)
            {
                UpdateTargetTelemetry(rec, missile, target, Patches.SeekerKinematicsHelpers.UseHorizontalSeekerGeometry(missile));
            }

            bool inLd = eval.Lookdown.InLookdown && eval.Lookdown.RangeMultiplier < 0.95f;
            if (inLd && !rec.PrevInLookdown) LookdownEvents++;
            if (eval.Lookdown.IsNotched && !rec.PrevIsNotched) DopplerNotchEvents++;
            if (eval.Multipath.IsMultipathDegraded && !rec.PrevIsMultipath) MultipathEvents++;
            if (lockBlocked && !rec.PrevIsWaveShadowed) WaveShadowEvents++;

            rec.PrevInLookdown = inLd;
            rec.PrevIsNotched = eval.Lookdown.IsNotched;
            rec.PrevIsMultipath = eval.Multipath.IsMultipathDegraded;
            rec.PrevIsWaveShadowed = lockBlocked;
        }

        internal static void UpdateTargetTelemetry(
            SeekerTelemetryRecord rec,
            Missile missile,
            ObjectBase target,
            bool isPoppingUp)
        {
            if (rec == null || missile == null || !Patches.SeekerKinematicsHelpers.IsRadarTrackableTarget(target))
                return;

            Vector3 mPos = missile.transform.position;
            Vector3 tPos = target.transform.position;
            rec.TargetName = target.DisplayNameShort ?? string.Empty;
            rec.SlantRangeNm = (tPos - mPos).magnitude * SpearUnits.NmiPerUnity;
            rec.TargetAltMeters = target.AltitudeOverClutter * SpearUnits.MetersPerUnity;
            rec.TargetIsAirborne = target.isAirTarget() && target is not ChaffCloud;
            rec.LiveRadialVelocityKt = rec.TargetIsAirborne
                ? RfPropagationMath.ComputeMonostaticRadialSpeedKt(
                    ToVec3(mPos), ToVec3(tPos), ToVec3(target.UnityVelocityVector))
                : 0f;

            Vector3 fwd = missile.transform.forward;
            Vector3 toTarget = tPos - mPos;
            if (isPoppingUp)
            {
                fwd.y = 0f;
                toTarget.y = 0f;
            }
            rec.LastOffBoresightDeg = toTarget.sqrMagnitude > 1e-6f ? Vector3.Angle(fwd, toTarget) : 0f;
        }

        internal static bool TryEvaluateNotchFeasibility(
            Missile missile,
            ObjectBase target,
            float minSafeDiveAltM,
            out DopplerNotchFeasibility result)
        {
            if (missile == null || missile.IsDestroyed || missile._ap == null ||
                target == null || target.IsDestroyed || !IsRfSeekerAmmo(missile._ap))
            {
                result = DopplerNotchFeasibility.NotCapable(minSafeDiveAltM);
                return false;
            }

            RfSeekerProfile profile = ResolveProfile(missile._ap);
            EnvironmentSnapshot env = CaptureEnvironmentSnapshot();

            Vector3 mPos = missile.transform.position;
            Vector3 tPos = target.transform.position;
            float sensorAltM = float.IsFinite(mPos.y) && mPos.y > 0f ? mPos.y * SpearUnits.MetersPerUnity : 0f;
            float targetAltM = float.IsFinite(tPos.y) && tPos.y > 0f ? tPos.y * SpearUnits.MetersPerUnity : 0f;
            float rawTerrainU = target.TerrainHeightInUnity;
            float terrainAltM = float.IsFinite(rawTerrainU) && rawTerrainU > 0f ? rawTerrainU * SpearUnits.MetersPerUnity : 0f;
            bool isOverLand = terrainAltM > 0.05f;

            float dx = tPos.x - mPos.x;
            float dz = tPos.z - mPos.z;
            float horizDistSqU = dx * dx + dz * dz;
            float horizDistM = float.IsFinite(horizDistSqU) && horizDistSqU > 0f
                ? MathF.Sqrt(horizDistSqU) * SpearUnits.MetersPerUnity
                : 1f;

            float radialKt = target.isAirTarget()
                ? RfPropagationMath.ComputeMonostaticRadialSpeedKt(
                    ToVec3(mPos), ToVec3(tPos), ToVec3(target.UnityVelocityVector))
                : 0f;

            result = AiEvasionMath.EvaluateDopplerNotchFeasibility(
                profile.HasDoppler,
                profile.NotchHalfWidthKt,
                sensorAltM,
                targetAltM,
                terrainAltM,
                horizDistM,
                isOverLand,
                env.SeaState,
                minSafeDiveAltM,
                radialKt,
                useRadarGeometry: false);
            return true;
        }

        internal static Vec3 ToVec3(Vector3 v) => new Vec3(v.x, v.y, v.z);
        internal static Vector3 ToVector3(in Vec3 v) => new Vector3(v.X, v.Y, v.Z);

        private static string ResolveGuidanceLabel(AmmunitionParameters ap)
        {
            if (ap == null) return "RF";
            if (ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming) return "ARH";
            if (ap._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming) return "SARH";
            if (ap._midCourseCorrection != null && ap._midCourseCorrection.IsRadioCommand) return "CMD";
            return "RF";
        }
    }
}
