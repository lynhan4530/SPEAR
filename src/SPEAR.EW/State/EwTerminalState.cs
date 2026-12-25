#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal sealed class CachedMissileMeta
    {
        internal MissileEwProfile Profile;
        internal bool IsStrictRf;
        internal bool WasNormalizedAtLoad;
        internal bool IsPoweredRfDecoy;
        internal ArmGeneration ArmGen;
    }

    internal sealed class TerminalMissileRecord
    {
        internal int MissileUid;
        internal int TargetUid;
        internal string AmmoName = string.Empty;
        internal string ActiveJammerName = string.Empty;
        internal SeekerEccmTier Tier;

        internal TerminalSoftKillStage Stage;
        internal float DeceptionProgress;
        internal float DeceptionPullLevel;
        internal float NoiseDegradationLevel;
        internal double LastEvalTime;
        internal double LockBreakUntilTime;
        internal double LastHojTime;
        internal bool InHojFallback;
        internal bool SoftKillLogged;
        internal bool HasPassedTarget;
        internal bool HasLockBreakOccurred;
        internal bool EgChaffSynergyCounted;

        internal float MissSideSign;
        internal float TargetMissOffsetUnity;
        internal float CurrentMissOffsetUnity;
        internal Vector3 LateralMissDir;
        internal Vector3 CoastFrozenPos;
        internal GeoPosition CoastFrozenGeoPos;
        internal bool HasCoastFrozenGeoPos;
        internal Vector3 PassedTargetDir;
        internal float HojPhaseRad;
        internal TerminalSoftKillStage LastLoggedStage;
        internal double LastAimOffsetLogTime;

        internal void Reset(int missileUid, string ammoName, SeekerEccmTier tier)
        {
            MissileUid = missileUid;
            TargetUid = 0;
            AmmoName = ammoName ?? string.Empty;
            ActiveJammerName = string.Empty;
            Tier = tier;

            Stage = TerminalSoftKillStage.None;
            DeceptionProgress = 0f;
            DeceptionPullLevel = 0f;
            NoiseDegradationLevel = 0f;
            LastEvalTime = -1000.0;
            LockBreakUntilTime = -1000.0;
            LastHojTime = -1000.0;
            InHojFallback = false;
            SoftKillLogged = false;
            HasPassedTarget = false;
            HasLockBreakOccurred = false;
            EgChaffSynergyCounted = false;

            // Deterministic per-missile port/starboard side (mixed hash) and HOJ wander phase (zero RNG needed).
            MissSideSign = TerminalEwMath.ComputeWideMissSideSign(missileUid);
            TargetMissOffsetUnity = 0f;
            CurrentMissOffsetUnity = 0f;
            LateralMissDir = Vector3.zero;
            CoastFrozenPos = Vector3.zero;
            CoastFrozenGeoPos = default;
            HasCoastFrozenGeoPos = false;
            PassedTargetDir = Vector3.zero;
            HojPhaseRad = ((missileUid * 1103515245 + 12345) & 0x7FFF) / 32767f * (Mathf.PI * 2f);
            LastLoggedStage = TerminalSoftKillStage.None;
            LastAimOffsetLogTime = -1000.0;
        }
    }

    internal sealed class DefensiveEcmAutoState
    {
        internal SensorSystemECM Ecm;
        internal ObjectBase HostUnit;
        internal int HostUnitUid;
        internal bool AutoTriggered;
        internal double LastThreatTime;
        internal int LastThreatMissileUid;
    }

    internal sealed class DefendingUnitSalvoState
    {
        internal int[] MissileUids = new int[32];
        internal double[] LastSeenTimes = new double[32];
        internal int ActiveCount;
        internal int ChannelCap = 2;
    }

    internal static class EwTerminalState
    {
        // Thread-static context pushed around ActiveRadarSeeker.searchForTarget for continuous SSJ burn-through.
        [ThreadStatic]
        internal static Missile ActiveSeekerMissile;

        [ThreadStatic]
        internal static MissileEwProfile ActiveSeekerProfile;

        [ThreadStatic]
        internal static float ActiveSeekerAntiJammerBonus;

        // O(1) zero-GC cached metadata per AmmunitionParameters instance.
        private static readonly ConditionalWeakTable<AmmunitionParameters, CachedMissileMeta> _missileMetaCache =
            new ConditionalWeakTable<AmmunitionParameters, CachedMissileMeta>();

        // O(1) per-missile terminal EW state keyed by Missile.UniqueID, pooled to avoid GC during large salvos.
        private static readonly Dictionary<int, TerminalMissileRecord> _missileRecords =
            new Dictionary<int, TerminalMissileRecord>(64);

        private static readonly Stack<TerminalMissileRecord> _recordPool =
            new Stack<TerminalMissileRecord>(64);

        // Per-ECM auto-shutoff state keyed by SensorSystemECM reference.
        private static readonly Dictionary<SensorSystemECM, DefensiveEcmAutoState> _autoEcmStates =
            new Dictionary<SensorSystemECM, DefensiveEcmAutoState>(32);

        private static readonly Dictionary<int, DefendingUnitSalvoState> _salvoStatesByTargetUid =
            new Dictionary<int, DefendingUnitSalvoState>(32);

        private static readonly List<SensorSystemECM> _ecmCleanupScratch = new List<SensorSystemECM>(16);

        private static readonly string[] _poweredDecoyKeywords =
        {
            "nulka", "mk214", "mk216", "sealem", "siren", "ale-50", "ale-55",
            "britecloud", "towed", "decoy", "canto", "mk234"
        };

        // Telemetry counters for F10 Debug Overlay
        internal static int NormalizedMissileBonusCount;
        internal static int ClampedMissileBonusCount;
        internal static int TotalSoftKillsWideMiss;
        internal static int TotalEgHybridSoftKills;
        internal static int TotalChaffSynergySpoofs;
        internal static int TotalHojFallbackTicks;
        internal static int TotalDefensiveAutoShutoffs;

        internal static int ActiveTrackedMissileCount => _missileRecords.Count;
        internal static int AutoTriggeredEcmCount => _autoEcmStates.Count;

        internal static bool IsStrictRfAmmo(AmmunitionParameters ap)
        {
            if (ap == null)
                return false;

            // Strict SP_DynamicIR & optical/sonar isolation: NEVER match IR, TV, Laser, Sonar, or Wake.
            AmmunitionParameters.GuidanceType g = ap._guidanceType;
            if (g == AmmunitionParameters.GuidanceType.IRHoming ||
                g == AmmunitionParameters.GuidanceType.TVHoming ||
                g == AmmunitionParameters.GuidanceType.LaserHoming ||
                g == AmmunitionParameters.GuidanceType.ActiveSonarHoming ||
                g == AmmunitionParameters.GuidanceType.PassiveSonarHoming ||
                g == AmmunitionParameters.GuidanceType.ActivePassiveSonarHoming ||
                g == AmmunitionParameters.GuidanceType.WakeHoming)
            {
                return false;
            }

            if (g == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                g == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
            {
                return true;
            }

            return g == AmmunitionParameters.GuidanceType.None &&
                   ap._midCourseCorrection == AmmunitionParameters.MidCourseCorrection.RadioCommand;
        }

        /// <summary>
        /// True for dedicated passive ARMs (GuidanceType=AntiRadiationHoming, e.g. AGM-88A/B/C/G)
        /// AND verified dual-mode active+ARM seekers (e.g. AGM-88E AARGM, SiAW, Kh-31PD, LD-10).
        /// Excludes ESM-cued AShMs and SAMs (e.g. SS-N-12/19/22, TASM, 3M55, YJ-62, AIM-120D, PL-15)
        /// that set SecondaryPassiveRadarGuidanceType=Full without being broadband ARMs.
        /// </summary>
        internal static bool IsAntiRadiationOrDualModeArm(AmmunitionParameters ap)
        {
            if (ap == null)
                return false;

            if (ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming)
                return true;

            return ap._secondaryPassiveRadarGuidanceType == AmmunitionParameters.SecondaryPassiveRadarGuidanceType.Full &&
                   EwTableDatabase.IsKnownArmOrDualModeName(ap._ammunitionFileName);
        }

        internal static bool IsStrictRfMissile(Missile missile)
        {
            if (missile == null || missile._ap == null)
                return false;

            if (missile._seeker is IRSeeker)
                return false;

            return IsStrictRfAmmo(missile._ap);
        }

        internal static bool IsStrictRfSeeker(SeekerBase seeker)
        {
            if (seeker == null || seeker._ap == null)
                return false;

            if (seeker is IRSeeker || seeker._guidanceType == AmmunitionParameters.GuidanceType.IRHoming)
                return false;

            if (seeker is ActiveRadarSeeker || seeker is SemiActiveRadarSeeker)
                return true;

            if (seeker._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming ||
                seeker._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
            {
                return true;
            }

            return seeker._guidanceType == AmmunitionParameters.GuidanceType.None &&
                   seeker._ap._midCourseCorrection == AmmunitionParameters.MidCourseCorrection.RadioCommand;
        }

        internal static CachedMissileMeta GetOrCreateMissileMeta(AmmunitionParameters ap)
        {
            if (ap == null)
                return null;

            if (_missileMetaCache.TryGetValue(ap, out CachedMissileMeta existing))
                return existing;

            bool isRf = IsStrictRfAmmo(ap);
            bool isArm = IsAntiRadiationOrDualModeArm(ap);
            MissileEwProfile profile = (isRf || isArm)
                ? EwTableDatabase.ResolveMissileProfile(ap._ammunitionFileName, ap._antiJammerBonus, isArm)
                : default;
            ArmGeneration armGen = isArm
                ? EwTableDatabase.ClassifyArmGeneration(
                    ap._ammunitionFileName,
                    isArm,
                    hasFullSecondaryPassive: ap._secondaryPassiveRadarGuidanceType == AmmunitionParameters.SecondaryPassiveRadarGuidanceType.Full,
                    hasTargetMemory: ap._targetMemory)
                : ArmGeneration.None;

            bool isPoweredDecoy = false;
            string fname = ap._ammunitionFileName ?? string.Empty;
            if (!string.IsNullOrEmpty(fname))
            {
                for (int i = 0; i < _poweredDecoyKeywords.Length; i++)
                {
                    if (fname.IndexOf(_poweredDecoyKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isPoweredDecoy = true;
                        break;
                    }
                }
            }

            var meta = new CachedMissileMeta
            {
                Profile = profile,
                IsStrictRf = isRf,
                WasNormalizedAtLoad = false,
                IsPoweredRfDecoy = isPoweredDecoy,
                ArmGen = armGen
            };
            _missileMetaCache.Add(ap, meta);
            return meta;
        }

        internal static ArmGeneration GetArmGeneration(AmmunitionParameters ap)
        {
            return GetOrCreateMissileMeta(ap)?.ArmGen ?? ArmGeneration.None;
        }

        internal static TerminalMissileRecord GetOrCreateRecord(Missile missile, in MissileEwProfile profile)
        {
            int uid = missile.UniqueID;
            if (_missileRecords.TryGetValue(uid, out TerminalMissileRecord rec))
                return rec;

            rec = _recordPool.Count > 0 ? _recordPool.Pop() : new TerminalMissileRecord();
            rec.Reset(uid, missile._ap?._ammunitionFileName ?? missile.DisplayNameShort, profile.Tier);
            _missileRecords[uid] = rec;
            return rec;
        }

        internal static int RecordAndGetActiveSalvoLoad(int targetUid, int missileUid, int channelCap, double now)
        {
            if (!_salvoStatesByTargetUid.TryGetValue(targetUid, out DefendingUnitSalvoState st))
            {
                st = new DefendingUnitSalvoState();
                _salvoStatesByTargetUid[targetUid] = st;
            }
            st.ChannelCap = channelCap > 0 ? channelCap : 1;

            int freeSlot = -1;
            int oldestSlot = 0;
            double oldestTime = double.MaxValue;
            int active = 0;
            bool updated = false;

            for (int i = 0; i < st.MissileUids.Length; i++)
            {
                int id = st.MissileUids[i];
                double t = st.LastSeenTimes[i];
                if (id != 0 && (now - t) > 1.25)
                {
                    st.MissileUids[i] = 0;
                    id = 0;
                }

                if (id == missileUid)
                {
                    st.LastSeenTimes[i] = now;
                    updated = true;
                    active++;
                }
                else if (id != 0)
                {
                    active++;
                    if (t < oldestTime)
                    {
                        oldestTime = t;
                        oldestSlot = i;
                    }
                }
                else if (freeSlot < 0)
                {
                    freeSlot = i;
                }
            }

            if (!updated)
            {
                if (freeSlot < 0 && st.MissileUids.Length < 512)
                {
                    int oldLen = st.MissileUids.Length;
                    int newLen = Math.Min(512, oldLen * 2);
                    Array.Resize(ref st.MissileUids, newLen);
                    Array.Resize(ref st.LastSeenTimes, newLen);
                    freeSlot = oldLen;
                }
                int slot = freeSlot >= 0 ? freeSlot : oldestSlot;
                st.MissileUids[slot] = missileUid;
                st.LastSeenTimes[slot] = now;
                if (freeSlot >= 0)
                    active++;
            }

            st.ActiveCount = active;
            return active;
        }

        internal static void GetUnitDecmChannelStatus(
            int targetUid,
            double now,
            out int activeMissiles,
            out int channelCap,
            out bool isSaturated)
        {
            activeMissiles = 0;
            channelCap = 2;
            isSaturated = false;
            if (!_salvoStatesByTargetUid.TryGetValue(targetUid, out DefendingUnitSalvoState st))
                return;

            int active = 0;
            for (int i = 0; i < st.MissileUids.Length; i++)
            {
                if (st.MissileUids[i] != 0 && (now - st.LastSeenTimes[i]) <= 1.25)
                    active++;
            }
            st.ActiveCount = active;
            activeMissiles = active;
            channelCap = st.ChannelCap;
            isSaturated = active > channelCap;
        }

        internal static bool TryGetRecord(int missileUid, out TerminalMissileRecord rec)
        {
            return _missileRecords.TryGetValue(missileUid, out rec);
        }

        internal static void MarkDefensiveEcmAutoTriggered(SensorSystemECM ecm, ObjectBase hostUnit, int threatMissileUid, double now)
        {
            if (ecm == null || hostUnit == null)
                return;

            if (!_autoEcmStates.TryGetValue(ecm, out DefensiveEcmAutoState state))
            {
                state = new DefensiveEcmAutoState
                {
                    Ecm = ecm,
                    HostUnit = hostUnit,
                    HostUnitUid = hostUnit.UniqueID,
                    AutoTriggered = true,
                    LastThreatTime = now,
                    LastThreatMissileUid = threatMissileUid
                };
                _autoEcmStates[ecm] = state;
            }
            else
            {
                state.HostUnit = hostUnit;
                state.HostUnitUid = hostUnit.UniqueID;
                state.AutoTriggered = true;
                state.LastThreatTime = now;
                state.LastThreatMissileUid = threatMissileUid;
            }
        }

        internal static void RefreshDefensiveEcmThreat(SensorSystemECM ecm, int threatMissileUid, double now)
        {
            if (ecm != null && _autoEcmStates.TryGetValue(ecm, out DefensiveEcmAutoState state) && state.AutoTriggered)
            {
                state.LastThreatTime = now;
                state.LastThreatMissileUid = threatMissileUid;
            }
        }

        internal static void ClearAutoTriggeredForUnit(ObjectBase unit)
        {
            if (unit == null || _autoEcmStates.Count == 0)
                return;

            int uid = unit.UniqueID;
            _ecmCleanupScratch.Clear();
            foreach (var kv in _autoEcmStates)
            {
                if (kv.Value.HostUnitUid == uid || kv.Value.HostUnit == unit)
                {
                    _ecmCleanupScratch.Add(kv.Key);
                }
            }

            for (int i = 0; i < _ecmCleanupScratch.Count; i++)
            {
                _autoEcmStates.Remove(_ecmCleanupScratch[i]);
            }
            _ecmCleanupScratch.Clear();
        }

        internal static bool TryUpdateDefensiveAutoShutoff(SensorSystemECM ecm, double now, float shutoffDelaySeconds)
        {
            if (ecm == null || !_autoEcmStates.TryGetValue(ecm, out DefensiveEcmAutoState state) || !state.AutoTriggered)
                return false;

            ObjectBase host = ecm._baseObject;
            if (host == null || host.IsDestroyed || ecm.IsDestroyed)
            {
                _autoEcmStates.Remove(ecm);
                return false;
            }

            // If the host entered EMCON, shut off defensive-only ECM immediately or keep offensive-capable pods in silent standby.
            if (host.Emcon.Value)
            {
                _autoEcmStates.Remove(ecm);
                if (EwUnitStateManager.IsSensorEffectivelyOn(ecm))
                {
                    if (TerminalEwMath.ShouldDisableEcmInEmcon(CarrierLaunchStandby.IsOffensiveCapable(ecm)))
                        ecm.Disable();
                    else
                        CarrierLaunchStandby.Mark(ecm);
                    TotalDefensiveAutoShutoffs++;
                    return true;
                }
                return false;
            }

            bool hasOffensiveTask = ecm._associatedTarget != null || ecm._geoPositionTargeted;
            if (hasOffensiveTask)
            {
                // Unit took manual/AI offensive jam task on this Universal ECM; release auto-shutoff ownership.
                _autoEcmStates.Remove(ecm);
                return false;
            }

            if (!EwUnitStateManager.IsSensorEffectivelyOn(ecm))
            {
                _autoEcmStates.Remove(ecm);
                return false;
            }

            if (TerminalEwMath.ShouldAutoShutoffDefensiveEcm(
                now, state.LastThreatTime, shutoffDelaySeconds, isManuallyOverridden: false, hasOffensiveTask: false))
            {
                _autoEcmStates.Remove(ecm);
                if (TerminalEwMath.ShouldDisableEcmInEmcon(CarrierLaunchStandby.IsOffensiveCapable(ecm)))
                    ecm.Disable();
                TotalDefensiveAutoShutoffs++;
                return true;
            }

            return false;
        }

        internal static void ResetMission()
        {
            _missileRecords.Clear();
            _recordPool.Clear();
            _autoEcmStates.Clear();
            _salvoStatesByTargetUid.Clear();
            _ecmCleanupScratch.Clear();
            ActiveSeekerMissile = null;
            ActiveSeekerProfile = default;
            ActiveSeekerAntiJammerBonus = 0;
            TotalSoftKillsWideMiss = TotalEgHybridSoftKills = TotalChaffSynergySpoofs = 0;
            TotalHojFallbackTicks = TotalDefensiveAutoShutoffs = 0;
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            _salvoStatesByTargetUid.Remove(uid);
            if (_missileRecords.TryGetValue(uid, out TerminalMissileRecord rec))
            {
                _missileRecords.Remove(uid);
                if (_recordPool.Count < 128)
                    _recordPool.Push(rec);
            }

            ClearAutoTriggeredForUnit(unit);
        }

        internal static void CopyActiveRecordsForOverlay(List<TerminalMissileRecord> into, int maxCount)
        {
            into.Clear();
            int added = 0;
            foreach (var kv in _missileRecords)
            {
                if (added >= maxCount)
                    break;
                into.Add(kv.Value);
                added++;
            }
        }

        internal static void CopyAutoEcmStatesForOverlay(List<DefensiveEcmAutoState> into, int maxCount)
        {
            into.Clear();
            int added = 0;
            foreach (var kv in _autoEcmStates)
            {
                if (added >= maxCount)
                    break;
                into.Add(kv.Value);
                added++;
            }
        }
    }
}
