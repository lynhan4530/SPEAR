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
        internal float SlantRangeNm;
        internal float TargetAltMeters;
        internal bool IsBistatic;
        internal bool ActiveLockBlocked;

        internal bool PrevInLookdown;
        internal bool PrevIsNotched;
        internal bool PrevIsMultipath;
        internal bool PrevIsWaveShadowed;

        internal void Reset(int missileUid, string ammoName, string guidanceLabel, in RfSeekerProfile profile)
        {
            MissileUid = missileUid;
            AmmoName = ammoName ?? string.Empty;
            TargetName = string.Empty;
            GuidanceLabel = guidanceLabel ?? string.Empty;
            Profile = profile;
            LastEval = default;
            LastEvalTime = -1000.0;
            SlantRangeNm = 0f;
            TargetAltMeters = 0f;
            IsBistatic = false;
            ActiveLockBlocked = false;
            PrevInLookdown = false;
            PrevIsNotched = false;
            PrevIsMultipath = false;
            PrevIsWaveShadowed = false;
        }
    }

    internal static class SeekerStateManager
    {
        internal static readonly SensorCatalog Catalog = new SensorCatalog();
        internal static readonly RfSeekerClassifier Classifier = new RfSeekerClassifier();

        private static readonly Dictionary<int, SeekerTelemetryRecord> _records =
            new Dictionary<int, SeekerTelemetryRecord>(64);

        private static readonly Stack<SeekerTelemetryRecord> _pool =
            new Stack<SeekerTelemetryRecord>(64);

        private static readonly List<int> _pruneScratch = new List<int>(32);

        private static double _cachedEnvTime = double.NegativeInfinity;
        private static EnvironmentSnapshot _cachedEnv;

        // Thread-static contexts for ActiveRadarSeeker -> RadarCalculator.createRadarEcho
        [ThreadStatic]
        internal static Missile ActiveSeekerMissile;

        [ThreadStatic]
        internal static RfSeekerProfile ActiveSeekerProfile;

        [ThreadStatic]
        internal static EnvironmentSnapshot ActiveSeekerEnv;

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

        internal static int ActiveTrackedCount => _records.Count;
        internal static EnvironmentSnapshot LastEnvironment => _cachedEnv;

        internal static void ClearAll()
        {
            foreach (var kv in _records)
            {
                if (_pool.Count < 128)
                    _pool.Push(kv.Value);
            }
            _records.Clear();
            _cachedEnvTime = double.NegativeInfinity;
            LookdownEvents = 0;
            DopplerNotchEvents = 0;
            MultipathEvents = 0;
            WaveShadowEvents = 0;
            StaticLowAltReplacements = 0;
        }

        internal static void RemoveMissile(int missileUid)
        {
            if (_records.TryGetValue(missileUid, out SeekerTelemetryRecord rec))
            {
                _records.Remove(missileUid);
                if (_pool.Count < 128)
                    _pool.Push(rec);
            }
        }

        internal static bool TryGetRecord(int missileUid, out SeekerTelemetryRecord rec)
        {
            return _records.TryGetValue(missileUid, out rec);
        }

        internal static void CopyActiveRecords(List<SeekerTelemetryRecord> dest)
        {
            dest.Clear();
            double now = GameTime.missionElapsedTime;
            _pruneScratch.Clear();

            foreach (var kv in _records)
            {
                SeekerTelemetryRecord rec = kv.Value;
                if (now - rec.LastEvalTime > 8.0)
                {
                    _pruneScratch.Add(kv.Key);
                }
                else
                {
                    dest.Add(rec);
                }
            }

            for (int i = 0; i < _pruneScratch.Count; i++)
                RemoveMissile(_pruneScratch[i]);
        }

        internal static EnvironmentSnapshot CaptureEnvironmentSnapshot()
        {
            double now = GameTime.missionElapsedTime;
            if (!double.IsNegativeInfinity(_cachedEnvTime))
            {
                if (now < _cachedEnvTime - 0.5)
                {
                    // Mission reloaded / restarted
                    ClearAll();
                }
                else if (Math.Abs(now - _cachedEnvTime) < 1e-6)
                {
                    return _cachedEnv;
                }
            }

            SeaPower.Environment env = Singleton<SeaPower.Environment>.Instance;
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

            _cachedEnv = EnvironmentSnapshot.FromSeaState(
                seaState,
                now,
                isRaining,
                isSnowing,
                isFog,
                clouds,
                sunlightIntensity: sunlight);
            _cachedEnvTime = now;
            return _cachedEnv;
        }

        internal static bool IsPhase1RfAmmo(AmmunitionParameters ap)
        {
            if (ap == null)
                return false;

            // Strict isolation: never touch IR, ARM/dual-mode ARM, TV, Laser, Sonar, or Wake.
            if (ap._secondaryPassiveRadarGuidanceType == AmmunitionParameters.SecondaryPassiveRadarGuidanceType.Full)
                return false;

            AmmunitionParameters.GuidanceType g = ap._guidanceType;
            if (g == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                g == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
                return true;

            return g == AmmunitionParameters.GuidanceType.None &&
                   ap._midCourseCorrection != null &&
                   ap._midCourseCorrection.IsRadioCommand;
        }

        internal static bool IsPhase1RfMissile(Missile missile)
        {
            if (missile == null || missile._ap == null)
                return false;

            SeekerBase seeker = missile._seeker;
            if (seeker is IRSeeker || seeker is RadiationSeeker || seeker is TVSeeker || seeker is LaserSeeker)
                return false;

            return IsPhase1RfAmmo(missile._ap);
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
            bool hasDatalink = ap._midCourseCorrection != null && ap._midCourseCorrection.IsDatalink;
            RfSeekerProfile profile = Classifier.Classify(
                ap._ammunitionFileName,
                band,
                ap._waveLength,
                ap._antiJammerBonus,
                hasDatalink);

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

            int uid = missile.UniqueID;
            if (!_records.TryGetValue(uid, out SeekerTelemetryRecord rec))
            {
                rec = _pool.Count > 0 ? _pool.Pop() : new SeekerTelemetryRecord();
                string ammoName = missile._ap != null ? missile._ap._ammunitionFileName : missile.DisplayNameShort;
                string gLabel = ResolveGuidanceLabel(missile._ap);
                rec.Reset(uid, ammoName, gLabel, in profile);
                _records[uid] = rec;
            }

            rec.Profile = profile;
            rec.LastEval = eval;
            rec.LastEvalTime = GameTime.missionElapsedTime;
            rec.IsBistatic = isBistatic;
            rec.ActiveLockBlocked = lockBlocked;

            if (target != null)
            {
                rec.TargetName = target.DisplayNameShort ?? string.Empty;
                rec.SlantRangeNm = (target.transform.position - missile.transform.position).magnitude * SpearUnits.NmiPerUnity;
                rec.TargetAltMeters = target.AltitudeOverClutter * SpearUnits.MetersPerUnity;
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

        internal static Vec3 ToVec3(Vector3 v) => new Vec3(v.x, v.y, v.z);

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
