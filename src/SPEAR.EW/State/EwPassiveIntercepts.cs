#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicEwMod.Config;
using SeaPower;
using Unity.Entities;

namespace DynamicEwMod.State
{
    internal static class EwPassiveIntercepts
    {
        private const int MaxContactsPerReceiver = 32;
        private static readonly ConditionalWeakTable<ESM, Receiver> Receivers = new ConditionalWeakTable<ESM, Receiver>();

        internal struct Contact
        {
            internal SensorSystemECM Emitter;
            internal float Bearing;
            internal Globals.Frequency Band;
            internal InterceptProgress Clock;
            internal double LastHeard => Clock.LastHeard;
            internal ulong Scan => Clock.Scan;

            internal Entity Platform;
            internal string PlatformName;
            internal string EmitterName;
            internal float Progress => Clock.Fraction;
            internal bool Classified => Progress >= 1f;
        }

        private sealed class Receiver
        {
            internal readonly Contact[] Contacts = new Contact[MaxContactsPerReceiver];
            internal int Count;
            internal double FreshUntil;
            internal ulong Scan;
            internal double LastScan = double.NegativeInfinity;
        }

        internal static void Initialize(ESM esm)
        {
            if (IsPassiveReceiver(esm))
                Receivers.GetValue(esm, static _ => new Receiver());
        }

        internal static bool HasPassiveReceiver(ObjectBase unit)
        {
            var sensors = unit?._obp?._esmSystems;
            if (sensors == null)
                return false;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (IsPassiveReceiver(sensors[i]?._esm))
                    return true;
            }
            return false;
        }

        internal static bool IsPassiveReceiver(ESM esm)
        {
            return esm?._ep != null && !esm._ep._isRWR && !esm._ep._isTargeting;
        }

        internal static void ObserveScan(ESM esm, float updateRate, List<SensorEcho> readings)
        {
            if (!Receivers.TryGetValue(esm, out Receiver receiver))
                return;

            double now = GameTime.missionElapsedTime;
            if (now < receiver.LastScan || !EwConfig.EnableMod)
            {
                Array.Clear(receiver.Contacts, 0, receiver.Count);
                receiver.Count = 0;
            }
            if (!EwConfig.EnableMod)
                return;

            // Age out snapshots by mission time, never by hidden platform destruction.
            int retention = EwConfig.InterceptRetentionSeconds;
            for (int i = receiver.Count - 1; i >= 0; i--)
            {
                ref Contact c = ref receiver.Contacts[i];
                if ((c.Scan == receiver.Scan && now <= receiver.FreshUntil) || !c.Clock.Expired(now, retention))
                    continue;
                receiver.Contacts[i] = receiver.Contacts[--receiver.Count];
                receiver.Contacts[receiver.Count] = default;
            }

            ulong scan = ++receiver.Scan;
            float interval = (float)(now - receiver.LastScan);
            receiver.LastScan = now;
            bool continuous = now <= receiver.FreshUntil;
            receiver.FreshUntil = now + Math.Max(1f, updateRate * 2f);
            if (!Listening(esm._parentESMSystem))
                return;
            float rate = esm._homeObject._crew == null ? 1f :
                esm._homeObject._crew._esmIdentificationSpeed * esm._ep._identificationRate;
            float elapsed = !continuous ? 0f : Math.Min(Math.Max(0f, interval), Math.Max(0f, updateRate)) * Math.Max(0f, rate);

            for (int i = 0; i < readings.Count; i++)
            {
                SensorEcho echo = readings[i];
                List<SensorSystem> emitters = echo._emittingSensorSystems;
                if (emitters == null)
                    continue;
                for (int j = 0; j < emitters.Count; j++)
                {
                    if (emitters[j] is SensorSystemECM emitter)
                        Observe(esm, receiver, emitter, scan, now, elapsed, heardDirectly: true);
                }
            }

            List<SensorSystemECM> incoming = esm._homeObject._ECMSystemsTryingToJamMe;
            for (int i = 0; i < incoming.Count; i++)
                Observe(esm, receiver, incoming[i], scan, now, elapsed, heardDirectly: false);
        }

        private static void Observe(ESM esm, Receiver receiver, SensorSystemECM emitter, ulong scan,
            double now, float elapsed, bool heardDirectly)
        {
            ObjectBase target = emitter?._baseObject;
            if (target == null || target.IsDestroyed || target._taskforce == esm._homeObject._taskforce ||
                !EwUnitStateManager.IsJammerRadiatingNoise(emitter))
                return;

            Entity key = target.Entity;
            if (key == Entity.Null)
                return;

            int index = 0;
            for (; index < receiver.Count; index++)
                if (ReferenceEquals(receiver.Contacts[index].Emitter, emitter))
                    break;

            if (index == receiver.Count)
            {
                if (index == MaxContactsPerReceiver)
                {
                    double oldest = double.PositiveInfinity;
                    for (int i = 0; i < receiver.Count; i++)
                    {
                        ref Contact candidate = ref receiver.Contacts[i];
                        if (candidate.Scan != scan && candidate.LastHeard < oldest)
                        {
                            index = i;
                            oldest = candidate.LastHeard;
                        }
                    }
                    if (index == MaxContactsPerReceiver)
                        return;
                }
                else
                    receiver.Count++;
                receiver.Contacts[index] = new Contact { Emitter = emitter, Platform = key };
            }

            ref Contact contact = ref receiver.Contacts[index];
            if (!contact.Clock.Observe(scan, now, elapsed, emitter._identificationTime))
                return; // Direct report already processed before the fallback.
            if (contact.Classified && contact.EmitterName == null)
                contact.EmitterName = emitter.DisplayName.Value;
            if (HasPlatformIdentity(esm._homeObject, target))
                contact.PlatformName = target.DisplayNameShort;
            contact.Band = Globals.Frequency.Undefined;
            contact.Bearing = esm._homeObject._geoPosition.HeadingRangeMeters(target.Position.Value).heading;
            if (heardDirectly)
            {
                var bands = emitter._ecm._ep._frequencies;
                var singleBand = Globals.Frequency.Undefined;
                for (int i = 0; i < bands.Count; i++)
                {
                    var band = bands[i];
                    if (band == Globals.Frequency.Undefined || !esm._ep._frequencies.Contains(band))
                        continue;
                    if (singleBand != Globals.Frequency.Undefined && singleBand != band)
                    {
                        singleBand = Globals.Frequency.Undefined;
                        break;
                    }
                    singleBand = band;
                }
                contact.Band = singleBand;
            }
        }

        private static bool Listening(SensorSystemESM sensor) =>
            sensor != null && !sensor.IsDestroyed && !sensor.Inoperable.Value && sensor.IsOn.Value;

        internal static bool IsClassified(ESM esm, SensorSystemECM emitter)
        {
            if (!Receivers.TryGetValue(esm, out Receiver receiver))
                return false;
            for (int i = 0; i < receiver.Count; i++)
            {
                ref Contact c = ref receiver.Contacts[i];
                if (ReferenceEquals(c.Emitter, emitter))
                    return c.Scan == receiver.Scan && c.Classified;
            }
            return false;
        }

        internal static bool TryGetCurrent(ESM esm, Entity target, out bool classified)
        {
            classified = false;
            if (!Receivers.TryGetValue(esm, out Receiver receiver))
                return false;
            bool found = false;
            for (int i = 0; i < receiver.Count; i++)
            {
                ref Contact c = ref receiver.Contacts[i];
                if (c.Scan != receiver.Scan || c.Platform != target)
                    continue;
                found = true;
                classified |= c.Classified;
            }
            return found;
        }

        internal static bool HasClassification(ObjectBase unit, Entity target)
        {
            var sensors = unit?._obp?._esmSystems;
            if (sensors == null)
                return false;
            double now = GameTime.missionElapsedTime;
            int retention = EwConfig.InterceptRetentionSeconds;
            for (int i = 0; i < sensors.Count; i++)
            {
                var esm = sensors[i]?._esm;
                if (esm == null || !Receivers.TryGetValue(esm, out Receiver receiver) || now < receiver.LastScan)
                    continue;
                for (int j = 0; j < receiver.Count; j++)
                {
                    ref Contact c = ref receiver.Contacts[j];
                    if (c.Platform == target && c.Classified && !c.Clock.Expired(now, retention))
                        return true;
                }
            }
            return false;
        }

        internal static bool GetForUnit(ObjectBase unit, List<(Contact Contact, bool Live)> results)
        {
            results.Clear();
            var sensors = unit?._obp?._esmSystems;
            if (sensors == null)
                return false;
            bool listening = false;
            double now = GameTime.missionElapsedTime;
            int retention = EwConfig.InterceptRetentionSeconds;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!IsPassiveReceiver(sensor?._esm))
                    continue;
                bool active = Listening(sensor);
                listening |= active;
                if (!Receivers.TryGetValue(sensor._esm, out Receiver receiver) || now < receiver.LastScan)
                    continue;
                for (int j = 0; j < receiver.Count; j++)
                {
                    Contact c = receiver.Contacts[j];
                    bool live = active && c.Scan == receiver.Scan && now <= receiver.FreshUntil;
                    if (!live && c.Clock.Expired(now, retention))
                        continue;
                    int index = 0;
                    for (; index < results.Count; index++)
                        if (ReferenceEquals(results[index].Contact.Emitter, c.Emitter))
                            break;
                    if (index == results.Count)
                        results.Add((c, live));
                    else
                    {
                        var previous = results[index];
                        if (live != previous.Live ? live : c.Progress > previous.Contact.Progress ||
                            (c.Progress == previous.Contact.Progress && c.LastHeard > previous.Contact.LastHeard))
                            results[index] = (c, live);
                    }
                }
            }
            return listening;
        }

        internal static bool HasPlatformIdentity(ObjectBase observer, ObjectBase target)
        {
            return observer?._ai != null && target != null &&
                observer._ai._internalContacts.TryGetValue(target, out var contact) && contact._identified;
        }
    }
}
