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

        private static double _lastTime = -1.0;

        internal static int OwnedBaffleCourseCount => _ownedBaffleCourses.Count;
        internal static int TorpedoEvasionCount => _torpedoEvasions.Count;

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
            _lastTime = -1.0;
        }

        internal static void CheckClockReset(double now)
        {
            if (now < _lastTime)
            {
                _ownedBaffleCourses.Clear();
                _torpedoEvasions.Clear();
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
    }
}
