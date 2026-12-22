#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.Patches;
using UniRx;
using SPEAR.Core;
using SPEAR.Game;
using SeaPower;
using Unity.Entities;

namespace DynamicEwMod.State
{
    internal static class EwPassiveIntercepts
    {
        private const int MaxRelays = 32;
        private static readonly ActiveRelayRecord[] RelayScratch = new ActiveRelayRecord[256];
        private static readonly ComponentType[] BearingTypes =
            { typeof(TrackComponent), typeof(TrackBearing), typeof(DetectedSignature) };
        private const int MaxJammers = 32;
        private const int MaxRadars = 64;
        private static readonly ConditionalWeakTable<ESM, Receiver> Receivers = new ConditionalWeakTable<ESM, Receiver>();

        internal struct Contact
        {
            internal SensorSystem Emitter;
            internal int EmitterKey;
            internal bool Radar;
            internal bool Relay;
            internal ObjectBase RelayUnit;
            internal ObjectBase Host => Relay ? RelayUnit : Emitter?._baseObject;
            internal bool WarningOnly;
            internal string State;
            internal double Signal;
            internal string Label => EmitterName ?? (Relay ? "Unknown datalink" : Radar ? "Unknown radar" : "Unknown jammer");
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
            internal readonly Contact[] Contacts = new Contact[MaxJammers + MaxRadars + MaxRelays];
            internal readonly List<SensorSystemECM> Incoming = new(8);
            internal ReceiverTier Tier;
            internal int Generation;
            internal readonly Dictionary<Globals.Frequency, float> Bands = new(32);
            internal double CachedAt = double.NegativeInfinity;
            internal int RadarCount, RelayCount;
            internal int Count;
            internal double FreshUntil;
            internal ulong Scan;
            internal double LastScan = double.NegativeInfinity;
        }

        internal static void Initialize(ESM esm)
        {
            if (esm?._ep == null || esm._ep._isTargeting) return;
            EwExternalProfileLoader.EnsureLoaded();
            var receiver = Receivers.GetValue(esm, static _ => new Receiver());
            receiver.Generation = EwUnitStateManager.ProfileGeneration;
            receiver.CachedAt = double.NegativeInfinity;
            receiver.Tier = EwTableDatabase.ReceiverProfile(esm._ep._systemName, esm._homeObject?._obp?._objectIniName);
            EwReceiverModel.Register(esm);
        }

        private static bool TryReceiver(ESM esm, out Receiver receiver)
        {
            if (!Receivers.TryGetValue(esm, out receiver)) return false;
            if (receiver.Generation != EwUnitStateManager.ProfileGeneration) Initialize(esm);
            return true;
        }

        internal static ReceiverTier Tier(ESM esm) =>
            esm != null && TryReceiver(esm, out var receiver) ? receiver.Tier : ReceiverTier.EarlyDigital;

        private static float Reception(ESM esm, Receiver receiver, Globals.Frequency band)
        {
            double now = GameTime.missionElapsedTime;
            if (receiver.CachedAt != now)
            {
                receiver.CachedAt = now;
                receiver.Bands.Clear();
            }
            if (!receiver.Bands.TryGetValue(band, out float value))
            {
                value = EwReceiverModel.Reception(esm._homeObject, receiver.Tier, band);
                receiver.Bands[band] = value;
            }
            return value;
        }

        internal static bool AcceptEcho(ESM esm, SensorEcho echo)
        {
            if (!TryReceiver(esm, out var receiver) || echo._emittingSensorSystems == null)
                return true;
            var list = echo._emittingSensorSystems;
            float best = 0f;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!(list[i] is SensorSystemRadar radar) || radar._radar?._rp == null)
                {
                    best = 1f;
                    continue;
                }
                float factor = Reception(esm, receiver, radar._radar._rp._frequency)
                    * Math.Min(1f, EwReceiverModel.ReadingRate(receiver.Tier, radar));
                if (echo._signalValue * factor < Globals.RcsValues._minDetectableReturnPowerESM)
                    list.RemoveAt(i);
                else
                    best = Math.Max(best, factor);
            }
            echo._signalValue *= best;
            return list.Count > 0;
        }

        internal static bool HasReceiver(ObjectBase unit, out ReceiverTier tier, out float reception)
        {
            tier = ReceiverTier.Analog;
            reception = 1f;
            var sensors = unit?._obp?._esmSystems;
            if (sensors == null) return false;
            bool found = false, passive = false;
            for (int i = 0; i < sensors.Count; i++)
            {
                var esm = sensors[i]?._esm;
                if (esm == null || !TryReceiver(esm, out var r)) continue;
                bool primary = IsPassiveReceiver(esm);
                if (!found || (primary && !passive) || (primary == passive && r.Tier > tier)) tier = r.Tier;
                passive |= primary;
                found = true;
                if (!Listening(sensors[i]) || !primary) continue;
                var bands = esm._ep?._frequencies;
                if (bands == null) continue;
                for (int b = 0; b < bands.Count; b++)
                    reception = Math.Min(reception, Reception(esm, r, bands[b]));
            }
            return found;
        }

        internal static bool ListeningOnUnit(ObjectBase unit) => HasPassiveReceiver(unit, true);

        internal static bool NeedsListeningPause(ObjectBase unit)
        {
            bool listening = false;
            var sensors = unit?._obp?._esmSystems;
            for (int i = 0; sensors != null && i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!Listening(sensor) || !IsPassiveReceiver(sensor._esm)) continue;
                if (Tier(sensor._esm) == ReceiverTier.Wideband) return false;
                listening = true;
            }
            return listening;
        }

        internal static bool HasPassiveReceiver(ObjectBase unit, bool requireActive = false)
        {
            var sensors = unit?._obp?._esmSystems;
            if (sensors == null)
                return false;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (IsPassiveReceiver(sensors[i]?._esm) && (!requireActive || Listening(sensors[i])))
                    return true;
            }
            return false;
        }

        internal static bool IsPassiveReceiver(ESM esm)
        {
            return esm?._ep != null && !esm._ep._isRWR && !esm._ep._isTargeting;
        }

        // Both native fallback paths bypass the normal echo filter. Give them
        // the same receiver-local snapshot without modifying the ship's list.
        internal static List<SensorSystemECM> IncomingFor(ESM esm)
        {
            if (!TryReceiver(esm, out var receiver)) return null;
            var result = receiver.Incoming;
            result.Clear();
            var unit = esm._homeObject;
            var incoming = unit?._ECMSystemsTryingToJamMe;
            if (incoming == null || !Listening(esm._parentESMSystem)) return result;
            for (int i = 0; i < incoming.Count; i++)
            {
                var jammer = incoming[i];
                var host = jammer?._baseObject;
                if (host == null || host.IsDestroyed || host._taskforce == unit._taskforce || !jammer.Jams.Value ||
                    !EwUnitStateManager.IsJammerRadiatingNoise(jammer) || EwReceiverModel.InPause(jammer)) continue;
                if (JammerReception(esm, receiver, jammer, true, out _) >= 0) result.Add(jammer);
            }
            return result;
        }

        private static float JammerReception(ESM esm, Receiver receiver, SensorSystemECM jammer,
            bool enforceRange, out Globals.Frequency single)
        {
            single = Globals.Frequency.Undefined;
            var rx = esm._ep._frequencies;
            var host = jammer._baseObject;
            if (rx == null || !EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(jammer, host,
                esm._homeObject.transform.position, out var face, out var ep, out var profile, out _, enforceRange))
                return -1;
            bool c2 = ep._type != ECMParameters.ECMType.Defensive &&
                EwUnitStateManager.GetEffectiveEaMode(host) == AirborneEaMode.C2Attack;
            var bands = ep._frequencies;
            float best = -1;
            bool multiple = false;
            for (int i = 0; bands != null && i < bands.Count; i++)
            {
                var band = bands[i];
                if (band == Globals.Frequency.Undefined || !rx.Contains(band) ||
                    (c2 && !EwUnitStateManager.IsPrimaryC2Frequency(band)) ||
                    (EwConfig.EnableFiniteBandPower &&
                     EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, host, band, in profile) <= 0f)) continue;
                best = Math.Max(best, Reception(esm, receiver, band));
                if (single != Globals.Frequency.Undefined && single != band) multiple = true;
                single = band;
            }
            if (multiple) single = Globals.Frequency.Undefined;
            return best;
        }

        internal static void ObserveScan(ESM esm, float updateRate, List<SensorEcho> readings, Subject<Entity> subscribers)
        {
            if (!TryReceiver(esm, out Receiver receiver))
                return;

            double now = GameTime.missionElapsedTime;
            if (now < receiver.LastScan || !EwConfig.EnableMod)
            {
                Array.Clear(receiver.Contacts, 0, receiver.Count);
                receiver.Count = receiver.RadarCount = receiver.RelayCount = 0;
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
                if (c.Radar) receiver.RadarCount--;
                if (c.Relay) receiver.RelayCount--;
                receiver.Contacts[i] = receiver.Contacts[--receiver.Count];
                receiver.Contacts[receiver.Count] = default;
            }

            ulong scan = ++receiver.Scan;
            float interval = (float)(now - receiver.LastScan);
            receiver.LastScan = now;
            bool continuous = now <= receiver.FreshUntil;
            receiver.FreshUntil = now + Math.Max(1f, Math.Max(esm._ep._scanPeriod, updateRate) * 2f);
            if (!Listening(esm._parentESMSystem))
            {
                SyncJournal(esm._homeObject, now);
                return;
            }
            CrewSnapshot crew = CrewAdapter.Read(esm._homeObject);
            float rate = !crew.HasCrewData ? 1f :
                crew.EsmIdSpeed * esm._ep._identificationRate;
            float elapsed = !continuous ? 0f : Math.Min(Math.Max(0f, interval), Math.Max(0f, updateRate)) * Math.Max(0f, rate);

            for (int i = 0; i < readings.Count; i++)
            {
                SensorEcho echo = readings[i];
                List<SensorSystem> emitters = echo._emittingSensorSystems;
                if (emitters == null)
                    continue;
                for (int j = 0; j < emitters.Count; j++)
                {
                    if (emitters[j] is SensorSystemRadar || (emitters[j] is SensorSystemECM && !esm._ep._isRWR))
                        Observe(esm, receiver, emitters[j], scan, now, elapsed, true, echo._signalValue);
                }
            }

            if (!esm._ep._isRWR)
            {
                if (EwConfig.EnableRelayEsmSignature && IsPassiveReceiver(esm) && receiver.Tier != ReceiverTier.Analog)
                    ObserveRelays(esm, receiver, now, elapsed, subscribers);
                List<SensorSystemECM> incoming = receiver.Incoming;
                for (int i = 0; i < incoming.Count; i++)
                    Observe(esm, receiver, incoming[i], scan, now, elapsed, heardDirectly: false);
            }
            SyncJournal(esm._homeObject, now);
        }

        private static void ObserveRelays(ESM esm, Receiver receiver, double now, float elapsed, Subject<Entity> subscribers)
        {
            var observer = esm._homeObject;
            var sensor = esm._parentESMSystem;
            var bands = esm._ep._frequencies;
            if (observer == null || bands == null || subscribers == null) return;
            int count = EwDatalinkRelayManager.CopyActiveHostileRelays(observer, RelayScratch);
            for (int i = 0; i < count; i++)
            {
                var hub = RelayScratch[i];
                var host = hub.Unit;
                if (host == null || host.IsDestroyed || host.Entity == Entity.Null ||
                    !EwDatalinkRelayManager.InHorizon(observer, host, sensor.SensorPosition)) continue;
                float best = -1;
                var band = Globals.Frequency.Undefined;
                for (int j = 0; j < bands.Count; j++)
                {
                    var f = bands[j];
                    if (f == Globals.Frequency.Undefined || (hub.RelayedBandMask & EwBands.Mask(f)) == 0) continue;
                    float reception = Reception(esm, receiver, f);
                    if (reception > best) { best = reception; band = f; }
                }
                if (best < 0) continue;
                float nm = UnityEngine.Vector3.Distance(sensor.SensorPosition, host.transform.position) / EscortAndSurgeMath.UnityPerNmi;
                float strength = DatalinkRelayMath.ComputeRelayEsmSignal(receiver.Tier, hub.TxPowerKw, nm, best, out _, out float speed);
                if (strength <= 0) continue;

                int key = -(host.UniqueID ^ 0x40000000);
                int index = 0;
                for (; index < receiver.Count; index++)
                    if (receiver.Contacts[index].Relay && receiver.Contacts[index].EmitterKey == key) break;
                if (index == receiver.Count)
                {
                    if (receiver.RelayCount < MaxRelays)
                    {
                        receiver.RelayCount++;
                        receiver.Count++;
                    }
                    else
                    {
                        double oldest = double.PositiveInfinity;
                        for (int j = 0; j < receiver.Count; j++)
                        {
                            ref var old = ref receiver.Contacts[j];
                            if (!old.Relay || old.Scan == receiver.Scan || old.LastHeard >= oldest) continue;
                            oldest = old.LastHeard;
                            index = j;
                        }
                        if (index == receiver.Count) continue;
                    }
                    receiver.Contacts[index] = new Contact { EmitterKey = key, Platform = host.Entity,
                        Relay = true, RelayUnit = host, State = "RELAY" };
                }
                ref var c = ref receiver.Contacts[index];
                if (!c.Clock.Observe(receiver.Scan, now, elapsed * speed, 12f)) continue;
                float unityBrg = (observer._geoPosition.HeadingRangeMeters(host.Position.Value).heading + 360f) % 360f;
                c.Bearing = EwUnitStateManager.UnityYawToDisplayTrueBearing(unityBrg, observer._geoPosition);
                c.Band = band;
                c.Signal = strength * Globals.RcsValues._minDetectableReturnPowerESM;
                if (c.Classified) c.EmitterName = "Datalink relay";
                EwElintJournal.Observe(observer, host, ref c, now, receiver.FreshUntil);

                var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
                if (world == null) continue;
                var track = TrackComponent.MakeEmptyTrack(world, observer, host, sensor.DisplayName.Value,
                    SensorSystem.SensorType.ESM, sensor.InstanceEntity, BearingTypes);
                var em = world.EntityManager;
                em.SetComponentData(track, new TrackBearing { Estimate = new PointEstimate { Estimate = unityBrg, Error = 3f } });
                em.SetComponentData(track, default(DetectedSignature));
                em.AddComponentData(track, new IncomingSignalData
                {
                    _sensorType = SensorSystem.SensorType.ESM,
                    _contactType = c.Classified ? EsmInterceptPatch.ClassifiedRelaySignal : EsmInterceptPatch.UnknownRelaySignal,
                    _incomingSignalValue = c.Signal
                });
                if (!sensor._detectedObjects.Contains(host)) sensor._detectedObjects.Add(host);
                subscribers.OnNext(track);
                EwDatalinkRelayManager.TotalRelayEsmDetections++;
            }
        }

        internal static bool TryGetRelayReport(SensorSystemESM sensor, ObjectBase host, out bool classified)
        {
            classified = false;
            if (!CurrentReceiver(sensor?._esm, out var r)) return false;
            for (int i = 0; i < r.Count; i++)
            {
                ref var c = ref r.Contacts[i];
                if (!c.Relay || c.Scan != r.Scan || c.RelayUnit != host) continue;
                classified = c.Classified;
                return true;
            }
            return false;
        }

        private static void Observe(ESM esm, Receiver receiver, SensorSystem emitter, ulong scan,
            double now, float elapsed, bool heardDirectly, double signal = 0)
        {
            var radar = emitter as SensorSystemRadar;
            var jammer = emitter as SensorSystemECM;
            ObjectBase target = emitter?._baseObject;
            if (target == null || target.IsDestroyed || target._taskforce == esm._homeObject._taskforce ||
                (jammer != null && (!EwUnitStateManager.IsJammerRadiatingNoise(jammer) || EwReceiverModel.InPause(jammer))))
                return;

            // Capture runs before the native RWR warning filter.
            if (esm._ep._isRWR && !HasRadarWarning(esm._homeObject, radar)) return;
            var single = Globals.Frequency.Undefined;
            float reception = jammer == null ? 1f : JammerReception(esm, receiver, jammer, !heardDirectly, out single);
            if (reception < 0) return;
            Entity key = target.Entity;
            if (key == Entity.Null)
                return;

            int index = 0;
            for (; index < receiver.Count; index++)
                if (ReferenceEquals(receiver.Contacts[index].Emitter, emitter))
                    break;

            if (index == receiver.Count)
            {
                bool isRadar = radar != null;
                // Keep radar traffic from evicting the first pass's retained jammer reports.
                if (isRadar ? receiver.RadarCount >= MaxRadars : receiver.Count - receiver.RadarCount - receiver.RelayCount >= MaxJammers)
                {
                    double oldest = double.PositiveInfinity;
                    for (int i = 0; i < receiver.Count; i++)
                    {
                        ref Contact candidate = ref receiver.Contacts[i];
                        if (!candidate.Relay && candidate.Radar == isRadar && candidate.Scan != scan && candidate.LastHeard < oldest)
                        {
                            index = i;
                            oldest = candidate.LastHeard;
                        }
                    }
                    if (index == receiver.Count) return;
                }
                else
                {
                    if (isRadar) receiver.RadarCount++;
                    receiver.Count++;
                }
                receiver.Contacts[index] = new Contact { Emitter = emitter, Platform = key };
            }

            ref Contact contact = ref receiver.Contacts[index];
            bool warningOnly = esm._ep._isRWR;
            float quality = EwReceiverModel.ReadingRate(receiver.Tier, radar);
            quality *= reception;
            if (radar?._radar?._rp != null && !warningOnly)
                quality *= Reception(esm, receiver, radar._radar._rp._frequency);
            elapsed *= warningOnly ? 0f : quality;
            if (!contact.Clock.Observe(scan, now, elapsed, emitter._identificationTime))
                return; // Direct report already processed before the fallback.
            contact.Radar = radar != null;
            contact.WarningOnly = warningOnly;
            contact.Signal = signal;
            contact.State = radar == null ? "JAM" : RadarState(esm._homeObject, radar);
            if (contact.Classified && contact.EmitterName == null)
                contact.EmitterName = emitter.DisplayName.Value;
            if (HasPlatformIdentity(esm._homeObject, target))
                contact.PlatformName = target.DisplayNameShort;
            float unityBrg = esm._homeObject._geoPosition.HeadingRangeMeters(target.Position.Value).heading;
            float trueBrg = EwUnitStateManager.UnityYawToDisplayTrueBearing(unityBrg, esm._homeObject._geoPosition);
            contact.Bearing = (float)((Math.Round(trueBrg) + 360d) % 360d);
            contact.Band = radar?._radar?._rp?._frequency ?? (heardDirectly ? single : Globals.Frequency.Undefined);
            EwElintJournal.Observe(esm._homeObject, target, ref contact, now, receiver.FreshUntil);
        }

        private static readonly List<TracklessWarningSnapshot> TracklessSyncScratch = new(16);
        private static readonly List<RadarWarningSnapshot> RadarWarningSyncScratch = new(32);

        // A missed scan on one receiver must not silence another receiver's fresh report.
        internal static ElintJournalStore SyncJournal(ObjectBase unit, double now)
        {
            var journal = EwElintJournal.ForUnit(unit, now);
            if (journal == null) return null;
            journal.BeginScan(now);
            var sensors = unit._obp?._esmSystems;
            if (sensors != null)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < sensors.Count; i++)
                    {
                        var sensor = sensors[i];
                        var esm = sensor?._esm;
                        if (esm?._ep == null || esm._ep._isRWR != (pass == 1) || !Listening(sensor) ||
                            !Receivers.TryGetValue(esm, out var r) || now < r.LastScan || now > r.FreshUntil)
                            continue;
                        for (int j = 0; j < r.Count; j++)
                        {
                            ref Contact c = ref r.Contacts[j];
                            if (c.Scan != r.Scan) continue;
                            var record = journal.MarkLive(c.EmitterKey, r.FreshUntil);
                            if (record == null) continue;
                            bool shared = !c.WarningOnly && EwTriangulationManager.HasFix(unit, c.Host);
                            record.SetSource(shared ? SourceKind.SharedFix : SourceKind.Local, now);
                        }
                    }
                }
            }

            EwWarningManager.CopyLiveRadarWarnings(unit, RadarWarningSyncScratch);
            for (int i = 0; i < RadarWarningSyncScratch.Count; i++)
            {
                var rw = RadarWarningSyncScratch[i];
                EwElintJournal.ObserveWarningRadar(unit, in rw, now);
            }

            EwWarningManager.CopyLiveTracklessWarnings(unit, TracklessSyncScratch);
            for (int i = 0; i < TracklessSyncScratch.Count; i++)
            {
                var w = TracklessSyncScratch[i];
                EwElintJournal.ObserveTracklessWarning(unit, in w, now);
            }

            return journal;
        }

        private static bool HasRadarWarning(ObjectBase unit, SensorSystemRadar radar)
        {
            if (radar == null || !radar._isGuiding || !radar._associatedTargets.Contains(unit)) return false;
            bool targeted = false;
            for (int i = 0; i < radar._associatedWeapons.Count; i++)
            {
                if (radar._associatedWeapons[i] is not Missile m || m.CurrentIntendedTargetObject != unit) continue;
                targeted = true;
                if (m.IsGivingRWRWarning(unit)) return true;
            }
            return !targeted;
        }

        private static string RadarState(ObjectBase unit, SensorSystemRadar radar)
        {
            if (EwWarningManager.TryGetWarningState(unit, radar, out WarningThreatState ws) && ws != WarningThreatState.None)
                return WarningPhysicsMath.StateLabel(ws);
            if (!radar._associatedTargets.Contains(unit)) return "SEARCH";
            if (!radar._isGuiding) return "TRACK";
            for (int i = 0; i < radar._associatedWeapons.Count; i++)
                if (radar._associatedWeapons[i] is Missile missile &&
                    unit._dangerousMissiles.Contains(missile))
                    return "LAUNCH";
            return "LOCK";
        }

        private static bool Listening(SensorSystemESM sensor) =>
            sensor != null && sensor.IsOn.Value && EwUnitStateManager.IsSensorEffectivelyOn(sensor);

        private static bool CurrentReceiver(ESM esm, out Receiver receiver)
        {
            receiver = null;
            if (esm == null || !Listening(esm._parentESMSystem) || !Receivers.TryGetValue(esm, out receiver)) return false;
            double now = GameTime.missionElapsedTime;
            return now >= receiver.LastScan && now <= receiver.FreshUntil;
        }

        internal static bool IsClassified(ESM esm, SensorSystem emitter)
        {
            if (!CurrentReceiver(esm, out Receiver receiver))
                return false;
            for (int i = 0; i < receiver.Count; i++)
            {
                ref Contact c = ref receiver.Contacts[i];
                if (ReferenceEquals(c.Emitter, emitter))
                    return c.Scan == receiver.Scan && c.Classified;
            }
            // A full display buffer provides no evidence of identification.
            return false;
        }

        internal static bool TryGetCurrent(ESM esm, Entity target, out bool classified)
        {
            classified = false;
            if (!CurrentReceiver(esm, out Receiver receiver))
                return false;
            bool found = false;
            for (int i = 0; i < receiver.Count; i++)
            {
                ref Contact c = ref receiver.Contacts[i];
                if (c.Relay || c.Radar || c.Scan != receiver.Scan || c.Platform != target)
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
                    if (!c.Relay && !c.Radar && c.Platform == target && c.Classified && !c.Clock.Expired(now, retention))
                        return true;
                }
            }
            return false;
        }

        internal static void CollectRadarReports(ObjectBase unit, double now)
        {
            var sensors = unit?._obp?._esmSystems;
            if (sensors == null) return;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (!Listening(sensor) || !IsPassiveReceiver(sensor._esm) ||
                    !Receivers.TryGetValue(sensor._esm, out var r) || now < r.LastScan || now > r.FreshUntil)
                    continue;
                for (int j = 0; j < r.Count; j++)
                {
                    ref Contact c = ref r.Contacts[j];
                    if ((c.Radar || (c.Relay && EwConfig.EnableRelayEsmSignature && r.Tier == ReceiverTier.Wideband)) && c.Scan == r.Scan)
                        EwTriangulationManager.AddRadarReport(c.Host, unit, sensor);
                }
            }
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
                if (sensor?._esm?._ep == null || sensor._esm._ep._isTargeting)
                    continue;
                bool active = Listening(sensor);
                listening |= active;
                if (!Receivers.TryGetValue(sensor._esm, out Receiver receiver) || now < receiver.LastScan)
                    continue;
                for (int j = 0; j < receiver.Count; j++)
                {
                    Contact c = receiver.Contacts[j];
                    bool live = active && c.Scan == receiver.Scan && now <= receiver.FreshUntil;
                    if (!live && (c.Radar || c.Clock.Expired(now, retention)))
                        continue;
                    int index = 0;
                    for (; index < results.Count; index++)
                        if (c.Relay ? results[index].Contact.EmitterKey == c.EmitterKey : ReferenceEquals(results[index].Contact.Emitter, c.Emitter))
                            break;
                    if (index == results.Count)
                        results.Add((c, live));
                    else
                    {
                        var previous = results[index];
                        bool prefer = live != previous.Live ? live :
                            c.WarningOnly != previous.Contact.WarningOnly ? !c.WarningOnly :
                            c.Progress != previous.Contact.Progress ? c.Progress > previous.Contact.Progress :
                            c.LastHeard > previous.Contact.LastHeard;
                        if (prefer) results[index] = (c, live);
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
