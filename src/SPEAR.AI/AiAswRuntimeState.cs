#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;

namespace SPEAR.Ai
{
    /// <summary>
    /// Zero-GC per-unit ASW runtime tracking for internally owned baffle-clear CourseCommand
    /// references and strictly observable torpedo evasion history (first-seen time for
    /// ReactionTime.SoftKillReadyAfter, range/closing trend, non-closing timer, noisemaker
    /// cooldown/bias, and panic/depth state).
    /// </summary>
    internal static class AiAswRuntimeState
    {
        internal struct OwnedBaffleCourseEntry
        {
            public SetCourse Command;
            public bool IsStandalone;
        }

        internal struct TfTargetKey : IEquatable<TfTargetKey>
        {
            public int TaskforceKey;
            public int TargetUnitId;

            public TfTargetKey(int taskforceKey, int targetUnitId)
            {
                TaskforceKey = taskforceKey;
                TargetUnitId = targetUnitId;
            }

            public bool Equals(TfTargetKey other)
            {
                return TaskforceKey == other.TaskforceKey && TargetUnitId == other.TargetUnitId;
            }

            public override bool Equals(object obj)
            {
                return obj is TfTargetKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (TaskforceKey * 397) ^ TargetUnitId;
                }
            }
        }

        internal struct InvestigatorPair
        {
            public int PrimaryUnitId;
            public int SecondaryUnitId;

            public int Count
            {
                get
                {
                    int c = 0;
                    if (PrimaryUnitId != 0) c++;
                    if (SecondaryUnitId != 0) c++;
                    return c;
                }
            }

            public bool Contains(int unitId)
            {
                return unitId != 0 && (PrimaryUnitId == unitId || SecondaryUnitId == unitId);
            }

            public bool TryAdd(int unitId)
            {
                if (unitId == 0)
                    return false;
                if (Contains(unitId))
                    return true;
                if (PrimaryUnitId == 0)
                {
                    PrimaryUnitId = unitId;
                    return true;
                }
                if (SecondaryUnitId == 0)
                {
                    SecondaryUnitId = unitId;
                    return true;
                }
                return false;
            }

            public bool Remove(int unitId)
            {
                if (unitId == 0)
                    return false;
                if (PrimaryUnitId == unitId)
                {
                    PrimaryUnitId = SecondaryUnitId;
                    SecondaryUnitId = 0;
                    return true;
                }
                if (SecondaryUnitId == unitId)
                {
                    SecondaryUnitId = 0;
                    return true;
                }
                return false;
            }
        }

        internal struct ApGainSnapshot
        {
            public bool Valid;
            public float HeadingGain;
            public float BankGain;
        }

        internal struct MaritimePatrolTelemetry
        {
            public string ActiveSubState;
            public string LastSonobuoyType;
            public bool LastSonobuoyActive;
            public int TotalSonobuoyDrops;
            public double LastDropTime;
            public bool HasPassiveDropTime;
            public double LastPassiveDropTime;
            public bool HasActiveDropTime;
            public double LastActiveDropTime;
        }

        internal struct TorpedoEvasionObs
        {
            public bool Active;
            public int TorpedoId;
            public double FirstObservedTime;
            public double LastRangeSampleTime;
            public double LastNoisemakerTime;
            public double NonClosingSinceTime;
            public bool HasLastRange;
            public float LastRangeNm;
            public bool LastIsClosing;
            public bool HasLastBearing;
            public float LastBearingOffBowDeg;
            public double LastBearingSampleTime;
            public float LastBearingRateDegPerSec;
            public float TurnBiasDeg;
            public bool PanicMode;
            public bool HasEntryAlt;
            public float EntryAltUnity;
            public bool UseDeepTestDepth;
            public bool SeabedClamped;
            public float LastEstimatedRangeNm;
            public bool LastActivePing;
        }

        private sealed class StateMachineHookRecord
        {
            public StateMachine Machine;
            public EventHandler<OnStateChangedEventArgs> Handler;
        }

        private static readonly Dictionary<int, OwnedBaffleCourseEntry> _ownedBaffleCourses =
            new Dictionary<int, OwnedBaffleCourseEntry>(64);
        private static readonly Dictionary<int, TorpedoEvasionObs> _torpedoEvasions =
            new Dictionary<int, TorpedoEvasionObs>(64);
        private static readonly Dictionary<int, StateMachineHookRecord> _stateMachineHooks =
            new Dictionary<int, StateMachineHookRecord>(128);

        // Taskforce-scoped submarine-contact investigator tracking (never reads cross-taskforce
        // target._ai._enemiesInvestigatingThisUnit).
        private static readonly Dictionary<Taskforce, int> _taskforceKeys =
            new Dictionary<Taskforce, int>(16);
        private static readonly Dictionary<TfTargetKey, InvestigatorPair> _aswAssignments =
            new Dictionary<TfTargetKey, InvestigatorPair>(64);
        private static readonly Dictionary<int, TfTargetKey> _unitAssignedTarget =
            new Dictionary<int, TfTargetKey>(128);
        private static readonly Dictionary<int, ApGainSnapshot> _apGainSnapshots =
            new Dictionary<int, ApGainSnapshot>(32);
        private static readonly Dictionary<int, MaritimePatrolTelemetry> _patrolTelemetry =
            new Dictionary<int, MaritimePatrolTelemetry>(64);
        private static int _nextTaskforceKey = 1;

        private static double _lastTime = -1.0;

        internal static int OwnedBaffleCourseCount => _ownedBaffleCourses.Count;
        internal static int TorpedoEvasionCount => _torpedoEvasions.Count;
        internal static int AswAssignmentTrackCount => _aswAssignments.Count;
        internal static int AswAssignedUnitCount => _unitAssignedTarget.Count;

        internal static void Reset()
        {
            foreach (KeyValuePair<int, StateMachineHookRecord> kv in _stateMachineHooks)
            {
                if (kv.Value?.Machine != null && kv.Value.Handler != null)
                    kv.Value.Machine.OnStateChanged -= kv.Value.Handler;
            }
            _stateMachineHooks.Clear();
            _ownedBaffleCourses.Clear();
            _torpedoEvasions.Clear();
            _taskforceKeys.Clear();
            _aswAssignments.Clear();
            _unitAssignedTarget.Clear();
            _apGainSnapshots.Clear();
            _patrolTelemetry.Clear();
            _nextTaskforceKey = 1;
            _lastTime = -1.0;
        }

        internal static void CheckClockReset(double now)
        {
            if (now < _lastTime)
            {
                _ownedBaffleCourses.Clear();
                _torpedoEvasions.Clear();
                _taskforceKeys.Clear();
                _aswAssignments.Clear();
                _unitAssignedTarget.Clear();
                _apGainSnapshots.Clear();
                _patrolTelemetry.Clear();
                _nextTaskforceKey = 1;
            }
            _lastTime = now;
        }

        internal static void RemoveUnit(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            _ownedBaffleCourses.Remove(uid);
            _torpedoEvasions.Remove(uid);
            _apGainSnapshots.Remove(uid);
            _patrolTelemetry.Remove(uid);
            ClearUnitAswAssignment(uid);
            ClearTargetAswAssignments(uid);
            if (_stateMachineHooks.TryGetValue(uid, out StateMachineHookRecord rec))
            {
                if (rec?.Machine != null && rec.Handler != null)
                    rec.Machine.OnStateChanged -= rec.Handler;
                _stateMachineHooks.Remove(uid);
            }
        }

        internal static void RegisterStateMachineHook(
            int unitId,
            StateMachine machine,
            EventHandler<OnStateChangedEventArgs> handler)
        {
            if (machine == null || handler == null)
                return;

            if (_stateMachineHooks.TryGetValue(unitId, out StateMachineHookRecord existing))
            {
                if (existing?.Machine != null && existing.Handler != null)
                    existing.Machine.OnStateChanged -= existing.Handler;
            }

            machine.OnStateChanged += handler;
            _stateMachineHooks[unitId] = new StateMachineHookRecord
            {
                Machine = machine,
                Handler = handler
            };
        }

        // -----------------------------------------------------------------
        // Owned baffle-clear CourseCommand tracking
        // -----------------------------------------------------------------
        internal static void RecordOwnedBaffleCourse(int unitId, SetCourse command, bool isStandalone)
        {
            if (command == null)
            {
                _ownedBaffleCourses.Remove(unitId);
                return;
            }

            _ownedBaffleCourses[unitId] = new OwnedBaffleCourseEntry
            {
                Command = command,
                IsStandalone = isStandalone
            };
        }

        internal static bool IsOwnedBaffleCourse(int unitId, ICourseCommand current)
        {
            if (current == null)
                return false;

            return _ownedBaffleCourses.TryGetValue(unitId, out OwnedBaffleCourseEntry entry) &&
                   ReferenceEquals(entry.Command, current);
        }

        internal static bool HasOwnedBaffleCourse(ObjectBase unit)
        {
            if (unit == null || unit.CourseCommand == null)
                return false;

            return IsOwnedBaffleCourse(unit.UniqueID, unit.CourseCommand.Value);
        }

        internal static bool HasForeignCourseCommand(ObjectBase unit)
        {
            if (unit == null || unit.CourseCommand == null)
                return false;

            ICourseCommand current = unit.CourseCommand.Value;
            if (current == null)
                return false;

            return !IsOwnedBaffleCourse(unit.UniqueID, current);
        }

        internal static void ClearOwnedBaffleCourse(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            if (!_ownedBaffleCourses.TryGetValue(uid, out OwnedBaffleCourseEntry entry))
                return;

            _ownedBaffleCourses.Remove(uid);

            // Never clobber a foreign/player CourseCommand that replaced ours.
            if (unit.CourseCommand != null && ReferenceEquals(unit.CourseCommand.Value, entry.Command))
                unit.CourseCommand.Value = null;
        }

        // -----------------------------------------------------------------
        // Observable torpedo evasion state tracking
        // -----------------------------------------------------------------
        internal static void BeginTorpedoEvasion(int unitId, int torpedoId, double now)
        {
            CheckClockReset(now);
            _torpedoEvasions[unitId] = new TorpedoEvasionObs
            {
                Active = true,
                TorpedoId = torpedoId,
                FirstObservedTime = now,
                LastRangeSampleTime = now,
                LastNoisemakerTime = -1000.0,
                NonClosingSinceTime = now,
                HasLastRange = false,
                LastRangeNm = -1f,
                LastIsClosing = true,
                HasLastBearing = false,
                LastBearingOffBowDeg = 0f,
                LastBearingSampleTime = now,
                LastBearingRateDegPerSec = 0f,
                TurnBiasDeg = 0f,
                PanicMode = false,
                UseDeepTestDepth = false,
                SeabedClamped = false,
                LastEstimatedRangeNm = -1f,
                LastActivePing = false
            };
        }

        internal static bool TryGetTorpedoEvasion(int unitId, out TorpedoEvasionObs obs)
        {
            return _torpedoEvasions.TryGetValue(unitId, out obs);
        }

        internal static void SetTorpedoEvasion(int unitId, in TorpedoEvasionObs obs)
        {
            _torpedoEvasions[unitId] = obs;
        }

        internal static void ClearTorpedoEvasion(int unitId)
        {
            _torpedoEvasions.Remove(unitId);
        }

        // -----------------------------------------------------------------
        // Taskforce-scoped ASW contact investigator assignments
        // -----------------------------------------------------------------
        private static readonly List<TfTargetKey> _tmpRemoveTargetKeys = new List<TfTargetKey>(16);

        internal static int GetTaskforceKey(Taskforce taskforce)
        {
            if (taskforce == null)
                return 0;
            if (_taskforceKeys.TryGetValue(taskforce, out int existing))
                return existing;
            int id = _nextTaskforceKey++;
            _taskforceKeys[taskforce] = id;
            return id;
        }

        internal static int GetTaskforceInvestigatorCount(Taskforce taskforce, int targetUnitId)
        {
            if (taskforce == null || targetUnitId == 0)
                return 0;
            if (!_taskforceKeys.TryGetValue(taskforce, out int tfKey))
                return 0;
            return _aswAssignments.TryGetValue(new TfTargetKey(tfKey, targetUnitId), out InvestigatorPair pair)
                ? pair.Count
                : 0;
        }

        internal static bool TryGetTaskforceInvestigators(Taskforce taskforce, int targetUnitId, out InvestigatorPair pair)
        {
            pair = default;
            if (taskforce == null || targetUnitId == 0)
                return false;
            if (!_taskforceKeys.TryGetValue(taskforce, out int tfKey))
                return false;
            return _aswAssignments.TryGetValue(new TfTargetKey(tfKey, targetUnitId), out pair);
        }

        internal static bool IsUnitAssignedToAsw(int unitId)
        {
            return unitId != 0 && _unitAssignedTarget.ContainsKey(unitId);
        }

        internal static bool TryGetUnitAssignedTarget(int unitId, out int targetUnitId)
        {
            if (unitId != 0 && _unitAssignedTarget.TryGetValue(unitId, out TfTargetKey key))
            {
                targetUnitId = key.TargetUnitId;
                return true;
            }
            targetUnitId = 0;
            return false;
        }

        internal static bool TryAssignInvestigator(Taskforce taskforce, int targetUnitId, int investigatorUnitId)
        {
            if (taskforce == null || targetUnitId == 0 || investigatorUnitId == 0)
                return false;

            int tfKey = GetTaskforceKey(taskforce);
            TfTargetKey key = new TfTargetKey(tfKey, targetUnitId);

            if (_unitAssignedTarget.TryGetValue(investigatorUnitId, out TfTargetKey prevKey))
            {
                if (prevKey.Equals(key))
                    return true;
                RemoveInvestigatorFromKey(prevKey, investigatorUnitId);
            }

            _aswAssignments.TryGetValue(key, out InvestigatorPair pair);
            if (!pair.TryAdd(investigatorUnitId))
                return false;

            _aswAssignments[key] = pair;
            _unitAssignedTarget[investigatorUnitId] = key;
            return true;
        }

        internal static void ClearUnitAswAssignment(int investigatorUnitId)
        {
            if (investigatorUnitId == 0)
                return;

            if (!_unitAssignedTarget.TryGetValue(investigatorUnitId, out TfTargetKey key))
                return;

            _unitAssignedTarget.Remove(investigatorUnitId);
            RemoveInvestigatorFromKey(key, investigatorUnitId);
        }

        internal static void ClearTargetAswAssignments(int targetUnitId)
        {
            if (targetUnitId == 0 || _aswAssignments.Count == 0)
                return;

            _tmpRemoveTargetKeys.Clear();
            foreach (KeyValuePair<TfTargetKey, InvestigatorPair> kv in _aswAssignments)
            {
                if (kv.Key.TargetUnitId == targetUnitId)
                    _tmpRemoveTargetKeys.Add(kv.Key);
            }

            for (int i = 0; i < _tmpRemoveTargetKeys.Count; i++)
            {
                TfTargetKey key = _tmpRemoveTargetKeys[i];
                if (_aswAssignments.TryGetValue(key, out InvestigatorPair pair))
                {
                    if (pair.PrimaryUnitId != 0)
                        _unitAssignedTarget.Remove(pair.PrimaryUnitId);
                    if (pair.SecondaryUnitId != 0)
                        _unitAssignedTarget.Remove(pair.SecondaryUnitId);
                    _aswAssignments.Remove(key);
                }
            }
            _tmpRemoveTargetKeys.Clear();
        }

        private static void RemoveInvestigatorFromKey(TfTargetKey key, int investigatorUnitId)
        {
            if (!_aswAssignments.TryGetValue(key, out InvestigatorPair pair))
                return;
            pair.Remove(investigatorUnitId);
            if (pair.Count == 0)
                _aswAssignments.Remove(key);
            else
                _aswAssignments[key] = pair;
        }

        // -----------------------------------------------------------------
        // Autopilot gain snapshot for LaySonobouys enter/exit hygiene
        // -----------------------------------------------------------------
        internal static void SaveApGainSnapshot(int unitId, float headingGain, float bankGain)
        {
            _apGainSnapshots[unitId] = new ApGainSnapshot
            {
                Valid = true,
                HeadingGain = headingGain,
                BankGain = bankGain
            };
        }

        internal static bool TryConsumeApGainSnapshot(int unitId, out ApGainSnapshot snapshot)
        {
            if (_apGainSnapshots.TryGetValue(unitId, out snapshot))
            {
                _apGainSnapshots.Remove(unitId);
                return snapshot.Valid;
            }
            snapshot = default;
            return false;
        }

        // -----------------------------------------------------------------
        // MaritimePatrol telemetry (for QA probe)
        // -----------------------------------------------------------------
        internal static void SetPatrolSubState(int unitId, string subState)
        {
            if (unitId == 0)
                return;
            _patrolTelemetry.TryGetValue(unitId, out MaritimePatrolTelemetry tel);
            tel.ActiveSubState = subState;
            _patrolTelemetry[unitId] = tel;
        }

        internal static void RecordSonobuoyDrop(int unitId, string ammoType, bool isActive, int count, double now)
        {
            if (unitId == 0 || count <= 0)
                return;
            _patrolTelemetry.TryGetValue(unitId, out MaritimePatrolTelemetry tel);
            tel.LastSonobuoyType = ammoType;
            tel.LastSonobuoyActive = isActive;
            tel.TotalSonobuoyDrops += count;
            tel.LastDropTime = now;
            if (isActive)
            {
                tel.HasActiveDropTime = true;
                tel.LastActiveDropTime = now;
            }
            else
            {
                tel.HasPassiveDropTime = true;
                tel.LastPassiveDropTime = now;
            }
            _patrolTelemetry[unitId] = tel;
        }

        internal static bool IsSonobuoyCooldownElapsed(int unitId, bool isActive, double now, float cooldownSec)
        {
            if (unitId == 0 || !_patrolTelemetry.TryGetValue(unitId, out MaritimePatrolTelemetry tel))
                return true;

            if (isActive)
            {
                if (!tel.HasActiveDropTime)
                    return true;
                return now - tel.LastActiveDropTime >= cooldownSec;
            }

            if (!tel.HasPassiveDropTime)
                return true;
            return now - tel.LastPassiveDropTime >= cooldownSec;
        }

        internal static bool IsAnySonobuoyCooldownElapsed(int unitId, double now, float cooldownSec)
        {
            if (unitId == 0 || !_patrolTelemetry.TryGetValue(unitId, out MaritimePatrolTelemetry tel))
                return true;
            if (!tel.HasPassiveDropTime && !tel.HasActiveDropTime)
                return true;
            double last = tel.LastDropTime;
            return now - last >= cooldownSec;
        }

        internal static void ResetSonobuoyCooldowns(int unitId)
        {
            if (unitId == 0 || !_patrolTelemetry.TryGetValue(unitId, out MaritimePatrolTelemetry tel))
                return;
            tel.HasPassiveDropTime = false;
            tel.HasActiveDropTime = false;
            tel.LastPassiveDropTime = 0.0;
            tel.LastActiveDropTime = 0.0;
            tel.LastDropTime = -9999.0;
            _patrolTelemetry[unitId] = tel;
        }

        internal static bool TryGetPatrolTelemetry(int unitId, out MaritimePatrolTelemetry tel)
        {
            return _patrolTelemetry.TryGetValue(unitId, out tel);
        }
    }
}
