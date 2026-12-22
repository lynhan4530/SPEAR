#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Physics;

namespace DynamicEwMod.State
{
    internal enum JournalView { Live, History, All }
    internal enum SourceKind { Local, SharedFix }
    internal enum JournalEvent { Detected, Classified, StateChanged, SharedFix, Reacquired }

    // Only values copied from an observation. No sensor or platform references.
    internal struct ElintObservation
    {
        internal int EmitterKey, PlatformKey, BearingDeg;
        internal string BandLabel, State, StrengthLabel, EmitterLabel, PlatformLabel, ReporterName;
        internal bool IsRadar, WarningOnly, Classified;
        internal WarningSourceKind SourceKind;
        internal float Progress;
        internal SourceKind Source;
    }

    internal sealed class ElintJournalStore
    {
        internal const int Capacity = 256, TimelineLimit = 16, LabelLimit = 48, NoteLimit = 160;

        internal sealed class Record
        {
            private readonly (double Time, JournalEvent Kind, string State)[] _events =
                new (double, JournalEvent, string)[TimelineLimit];
            private int _start;
            private string _label = "", _note = "";

            internal ElintObservation Snapshot { get; private set; }
            internal double FirstHeard { get; private set; }
            internal double LastHeard { get; private set; }
            internal double FreshUntil;
            internal ulong LastSeenScan;
            internal int EventCount { get; private set; }

            internal bool Pinned;
            internal string PersonalLabel { get => _label; set => _label = Limit(value, LabelLimit); }
            internal string Note { get => _note; set => _note = Limit(value, NoteLimit); }

            private static string Limit(string value, int length) =>
                value == null ? "" : value.Length <= length ? value : value.Substring(0, length);

            internal (double Time, JournalEvent Kind, string State) EventAt(int index)
            {
                if ((uint)index >= EventCount) throw new ArgumentOutOfRangeException(nameof(index));
                return _events[(_start + index) % TimelineLimit];
            }

            private void Add(double now, JournalEvent kind, string state)
            {
                _events[(_start + EventCount) % TimelineLimit] = (now, kind, state);
                if (EventCount < TimelineLimit) EventCount++;
                else _start = (_start + 1) % TimelineLimit;
            }

            internal void Reset()
            {
                Snapshot = default;
                Array.Clear(_events, 0, TimelineLimit);
                _start = EventCount = 0;
                _label = _note = "";
                Pinned = false;
                LastSeenScan = 0;
                FirstHeard = LastHeard = FreshUntil = 0;
            }

            internal void Update(ElintObservation next, double now, bool live)
            {
                bool first = EventCount == 0;
                if (first)
                {
                    FirstHeard = now;
                    Add(now, JournalEvent.Detected, next.State);
                }
                else
                {
                    if (!live) Add(now, JournalEvent.Reacquired, next.State);
                    if (string.IsNullOrEmpty(next.PlatformLabel)) next.PlatformLabel = Snapshot.PlatformLabel;
                    if (live && next.WarningOnly && !Snapshot.WarningOnly && now == LastHeard)
                    {
                        // A same-tick warning must not overwrite a passive receiver's progress.
                        next.WarningOnly = false;
                        next.Progress = Snapshot.Progress;
                    }
                    // A second receiver cannot undo this unit's earned identification.
                    if (Snapshot.Classified && !next.Classified)
                    {
                        next.Classified = true;
                        next.EmitterLabel = Snapshot.EmitterLabel;
                        next.Progress = Snapshot.Progress;
                    }
                }
                if (next.State == "RELAY")
                {
                    next.PlatformLabel = null;
                    next.EmitterLabel = next.Classified ? "Datalink relay" : "Unknown datalink";
                }
                else if (!next.Classified || string.IsNullOrEmpty(next.EmitterLabel))
                {
                    if (next.SourceKind == WarningSourceKind.ActiveSeeker || next.State == "PITBULL")
                        next.EmitterLabel = "Unknown seeker";
                    else if (next.SourceKind == WarningSourceKind.MawsPlume || next.State == "MAWS")
                        next.EmitterLabel = "IR/UV plume";
                    else
                        next.EmitterLabel = next.IsRadar ? "Unknown radar" : "Unknown jammer";
                }
                if (next.Classified && !Snapshot.Classified) Add(now, JournalEvent.Classified, next.State);
                if (!first && Snapshot.State != next.State) Add(now, JournalEvent.StateChanged, next.State);
                UpdateSource(next, now);
                next.BearingDeg = (next.BearingDeg % 360 + 360) % 360;
                LastHeard = now;
                Snapshot = next;
            }

            private void UpdateSource(in ElintObservation next, double now)
            {
                if (next.Source == SourceKind.SharedFix && Snapshot.Source != next.Source)
                    Add(now, JournalEvent.SharedFix, next.State);
            }

            internal void SetSource(SourceKind source, double now)
            {
                var next = Snapshot;
                if (next.Source == source) return;
                next.Source = source;
                UpdateSource(next, now);
                Snapshot = next;
            }
        }

        private readonly Dictionary<int, Record> _records = new(Capacity);
        private ulong _scan;
        internal double LastMissionTime { get; private set; }
        internal int Count => _records.Count;
        internal Record Find(int key) => _records.TryGetValue(key, out var record) ? record : null;
        internal bool IsLive(Record record) =>
            record.EventCount != 0 && record.LastSeenScan == _scan && LastMissionTime <= record.FreshUntil;

        internal void Advance(double now)
        {
            if (now < LastMissionTime)
            {
                foreach (var record in _records.Values) record.Reset();
                _records.Clear();
                _scan = 0;
            }
            LastMissionTime = now;
        }

        internal Record Observe(in ElintObservation observation, double now, double freshUntil)
        {
            Advance(now);
            var record = Find(observation.EmitterKey);
            if (record == null)
            {
                record = Count < Capacity ? new Record() : Evict();
                _records.Add(observation.EmitterKey, record);
            }
            bool wasLive = IsLive(record);
            record.Update(observation, now, wasLive);
            record.LastSeenScan = _scan;
            record.FreshUntil = wasLive ? Math.Max(record.FreshUntil, freshUntil) : freshUntil;
            return record;
        }

        // Mark the union of active receivers without advancing observation times.
        internal void BeginScan(double now)
        {
            Advance(now);
            _scan++;
        }

        // Return the first match only, so a secondary receiver cannot demote a passive fix.
        internal Record MarkLive(int key, double freshUntil)
        {
            var record = Find(key);
            if (record == null || freshUntil < LastMissionTime) return null;
            bool first = record.LastSeenScan != _scan;
            record.FreshUntil = first ? freshUntil : Math.Max(freshUntil, record.FreshUntil);
            record.LastSeenScan = _scan;
            return first ? record : null;
        }

        private Record Evict()
        {
            Record oldest = null;
            int best = int.MaxValue;
            foreach (var candidate in _records.Values)
            {
                int rank = (candidate.Pinned ? 2 : 0) + (IsLive(candidate) ? 1 : 0);
                if (rank < best || (rank == best && candidate.LastHeard < oldest.LastHeard))
                {
                    oldest = candidate;
                    best = rank;
                }
            }
            _records.Remove(oldest.Snapshot.EmitterKey);
            oldest.Reset();
            return oldest;
        }

        internal static bool Alert(string state) =>
            state == "LOCK" || state == "LAUNCH" || state == "PITBULL" || state == "MAWS";

        internal void Query(JournalView view, bool alertsOnly, List<Record> results)
        {
            results.Clear();
            foreach (var record in _records.Values)
            {
                if (view != JournalView.All && IsLive(record) != (view == JournalView.Live)) continue;
                if (!alertsOnly || Alert(record.Snapshot.State)) results.Add(record);
            }
        }
    }
}
