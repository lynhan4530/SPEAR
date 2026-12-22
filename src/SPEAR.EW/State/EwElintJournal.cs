#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicEwMod.Physics;
using SeaPower;

namespace DynamicEwMod.State
{
    internal static class EwElintJournal
    {
        // Reference identity survives receiver expiry without retaining a sensor or its host.
        private sealed class EmitterId { internal readonly int Key = ++_nextKey; }
        private sealed class TracklessId { internal readonly int Key; internal TracklessId(int key) { Key = key; } }
        private static int _nextKey;
        private static int _nextTracklessSeq;
        private static ConditionalWeakTable<SensorSystem, EmitterId> _ids = new();
        private static ConditionalWeakTable<object, TracklessId> _tracklessIds = new();
        private static ConditionalWeakTable<ObjectBase, ElintJournalStore> _units = new();
        private static readonly Dictionary<Globals.Frequency, string> Bands = new(32);
        private static double _lastTime;

        internal static void ClearAll()
        {
            _units = new();
            _ids = new();
            _tracklessIds = new();
            _nextTracklessSeq = 0;
            _lastTime = 0;
        }

        // Negative key space disjoint from positive SensorSystem keys and Relay keys (0x40000000 bit).
        internal static int GetOrAllocateTracklessKey(object source)
        {
            if (source == null) return 0;
            return _tracklessIds.GetValue(source, static _ => new TracklessId(-(0x20000000 | (++_nextTracklessSeq)))).Key;
        }

        internal static int ObserveWarningRadar(ObjectBase unit, in RadarWarningSnapshot warning, double now)
        {
            if (unit == null || !unit.IsPlayerObject || warning.SourceRadar == null) return 0;
            Advance(now);
            var journal = _units.GetValue(unit, static _ => new ElintJournalStore());
            int key = _ids.GetValue(warning.SourceRadar, static _ => new EmitterId()).Key;
            var existing = journal.Find(key);
            // Do not overwrite a live passive ESM intercept (which tracks classification progress).
            if (existing != null && journal.IsLive(existing) && !existing.Snapshot.WarningOnly)
                return key;

            string stateLabel = WarningPhysicsMath.StateLabel(warning.State);
            string strengthLabel = warning.Strength >= 0.66f ? "Strong" : warning.Strength >= 0.33f ? "Medium" : "Weak";
            var observation = new ElintObservation
            {
                EmitterKey = key,
                PlatformKey = warning.PlatformKey,
                BearingDeg = WarningPhysicsMath.RoundBearingForDisplay(warning.TrueDisplayBearingDeg, warning.AngularResolutionDeg),
                BandLabel = Band(warning.Band),
                State = stateLabel,
                StrengthLabel = strengthLabel,
                IsRadar = true,
                WarningOnly = true,
                Classified = false,
                SourceKind = warning.SourceKind,
                Progress = 0f,
                EmitterLabel = "Unknown radar",
                PlatformLabel = null,
                ReporterName = warning.ReporterName ?? unit.DisplayNameShort,
                Source = SourceKind.Local
            };
            journal.Observe(observation, now, warning.ExpiresAt);
            return key;
        }

        internal static int ObserveTracklessWarning(ObjectBase unit, in TracklessWarningSnapshot warning, double now)
        {
            if (unit == null || !unit.IsPlayerObject || warning.SourceObject == null) return 0;
            Advance(now);
            var journal = _units.GetValue(unit, static _ => new ElintJournalStore());
            int key = GetOrAllocateTracklessKey(warning.SourceObject);
            string stateLabel = WarningPhysicsMath.StateLabel(warning.State);
            string strengthLabel = warning.Strength >= 0.66f ? "Strong" : warning.Strength >= 0.33f ? "Medium" : "Weak";
            string bandLabel = warning.SourceKind == WarningSourceKind.MawsPlume ? "IR/UV" : Band(warning.Band);
            var observation = new ElintObservation
            {
                EmitterKey = key,
                PlatformKey = warning.PlatformKey,
                BearingDeg = (int)Math.Round(warning.TrueDisplayBearingDeg),
                BandLabel = bandLabel,
                State = stateLabel,
                StrengthLabel = strengthLabel,
                IsRadar = false,
                WarningOnly = true,
                Classified = false,
                SourceKind = warning.SourceKind,
                Progress = 0f,
                EmitterLabel = warning.SourceKind == WarningSourceKind.ActiveSeeker ? "Unknown seeker" : "IR/UV plume",
                PlatformLabel = null,
                ReporterName = warning.ReporterName ?? unit.DisplayNameShort,
                Source = SourceKind.Local
            };
            journal.Observe(observation, now, warning.ExpiresAt);
            return key;
        }

        internal static void Advance(double now)
        {
            if (now < _lastTime) ClearAll();
            _lastTime = now;
        }

        internal static ElintJournalStore ForUnit(ObjectBase unit, double now)
        {
            if (unit == null || !unit.IsPlayerObject) return null;
            Advance(now);
            _units.TryGetValue(unit, out var journal);
            return journal;
        }

        internal static string Band(Globals.Frequency band)
        {
            if (band == Globals.Frequency.Undefined) return "—";
            if (!Bands.TryGetValue(band, out string text))
                Bands[band] = text = band.ToString().Replace("_", " ");
            return text;
        }

        internal static string Strength(double signal)
        {
            double relative = signal / Math.Max(1e-30, Globals.RcsValues._minDetectableReturnPowerESM);
            return signal <= 0 ? "—" : relative >= 100 ? "Strong" : relative >= 10 ? "Medium" : "Weak";
        }

        internal static void Observe(ObjectBase unit, ObjectBase host, ref EwPassiveIntercepts.Contact c,
            double now, double freshUntil)
        {
            if (unit == null || !unit.IsPlayerObject) return;
            Advance(now);
            var journal = _units.GetValue(unit, static _ => new ElintJournalStore());
            if (!c.Relay) c.EmitterKey = _ids.GetValue(c.Emitter, static _ => new EmitterId()).Key;
            var previous = journal.Find(c.EmitterKey);
            // Resolve the source once the whole unit's scan is reconciled, passive receivers first.
            var observation = new ElintObservation
            {
                EmitterKey = c.EmitterKey, PlatformKey = host.UniqueID,
                BearingDeg = (int)Math.Round(c.Bearing), BandLabel = Band(c.Band), State = c.State,
                StrengthLabel = Strength(c.Signal), IsRadar = c.Radar, WarningOnly = c.WarningOnly,
                Classified = c.Classified, Progress = c.Progress, EmitterLabel = c.Label,
                PlatformLabel = c.PlatformName, ReporterName = previous?.Snapshot.ReporterName ?? unit.DisplayNameShort,
                Source = previous != null && journal.IsLive(previous) ? previous.Snapshot.Source : SourceKind.Local
            };
            journal.Observe(observation, now, freshUntil);
        }
    }
}
