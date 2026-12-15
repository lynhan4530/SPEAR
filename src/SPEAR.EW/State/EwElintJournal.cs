#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SeaPower;

namespace DynamicEwMod.State
{
    internal static class EwElintJournal
    {
        // Reference identity survives receiver expiry without retaining a sensor or its host.
        private sealed class EmitterId { internal readonly int Key = ++_nextKey; }
        private static int _nextKey;
        private static ConditionalWeakTable<SensorSystem, EmitterId> _ids = new();
        private static ConditionalWeakTable<ObjectBase, ElintJournalStore> _units = new();
        private static readonly Dictionary<Globals.Frequency, string> Bands = new(32);
        private static double _lastTime;

        internal static void ClearAll()
        {
            _units = new();
            _ids = new();
            _lastTime = 0;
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
