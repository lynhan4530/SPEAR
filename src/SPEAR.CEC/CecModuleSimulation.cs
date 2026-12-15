#nullable disable
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    internal enum CecRole { Offline = 0, Tier1 = 1, Tier2 = 2, Tier3 = 3, ReceiveOnly = 4 }

    internal readonly struct CecAvailability
    {
        internal readonly int Intact, Total;
        internal CecAvailability(int intact, int total) { Intact = intact; Total = total; }
        internal bool Known => Total > 0;
        internal bool Offline => Known && Intact == 0;
        internal bool Reduced => Known && Intact < Total;
        internal float Factor => Known ? (float)Intact / Total : 1f;
        // Compare counts before formatting the UI percentage.
        internal int Delay => !Reduced || Offline ? 0 : Intact <= Total / 2 ? 12 : 4;
        internal CecRole Role(CecTier tier)
        {
            if (tier == CecTier.Tier0 || Offline) return CecRole.Offline;
            if (!Reduced) return (CecRole)tier;
            if (Delay == 12 || tier == CecTier.Tier3) return CecRole.ReceiveOnly;
            return tier == CecTier.Tier1 ? CecRole.Tier2 : CecRole.Tier3;
        }

        internal bool CanSend(CecTier tier)
        {
            var role = Role(tier);
            return role != CecRole.Offline && role != CecRole.ReceiveOnly;
        }

        internal InteractionTier Limit(InteractionTier original, CecTier tier)
        {
            if (!Reduced || original == InteractionTier.Incompatible) return original;
            var role = Role(tier);
            if (role == CecRole.Offline) return InteractionTier.Incompatible;
            if (role == CecRole.ReceiveOnly || role == CecRole.Tier3) return InteractionTier.Tier3_TrackRelay;
            return original > InteractionTier.Tier2_MidcourseRescue ? InteractionTier.Tier2_MidcourseRescue : original;
        }

        // EW load is normalized against resistance. Offline is handled by membership.
        internal float PeerLoad(float load) => Reduced && !Offline ? load / Factor : load;
        internal static float Range(float baseline, float finiteCap, float factor)
            => factor >= 1f ? baseline : (float.IsPositiveInfinity(baseline) ? finiteCap : baseline) * factor;
    }

    // A delayed boolean snapshot of SPEAR's shared track, never the local observation.
    internal struct CecTrackRefresh
    {
        private int _delay;
        private double _since;
        private bool _current, _waiting, _initialized;

        internal bool Update(bool observed, double now, int delay)
        {
            if (delay == 0)
            {
                _delay = 0;
                _since = 0;
                _current = observed;
                _waiting = false;
                _initialized = true;
                return observed;
            }

            if (!_initialized)
            {
                _initialized = true;
                _delay = delay;
                _current = false;
                _waiting = observed;
                _since = observed ? now : 0;
                return false;
            }

            // Preserve already-held tracks across band transitions and repairs;
            // only new acquisitions, loss updates, or post-Offline/outgoing-ReceiveOnly reacquisitions wait.
            _delay = delay;
            if (_waiting && now >= _since + _delay)
            {
                _current = !_current;
                _waiting = false;
            }
            if (observed == _current)
                _waiting = false;
            else if (!_waiting)
            {
                _waiting = true;
                _since = now;
            }
            return _current;
        }
    }

    internal static class CecModuleSimulation
    {
        private struct Sample
        {
            internal int InstanceId, Frame;
            internal double Time;
            internal CecAvailability State;
        }
        private struct Track
        {
            internal int Receiver, Sender, Target;
            internal double Last;
            internal CecTrackRefresh Refresh;
        }

        private static readonly Sample[] Samples = new Sample[1024];
        private static readonly Track[] Tracks = new Track[16384];
        private static double _lastTime;

        internal static void Reset()
        {
            CecCapability.ResetRelays();
            System.Array.Clear(Samples, 0, Samples.Length);
            System.Array.Clear(Tracks, 0, Tracks.Length);
            _lastTime = 0;
        }

        // Called only on an observed band transition, outside the normal track lookup.
        internal static void InvalidateTracks(int id)
        {
            for (int i = 0; i < Tracks.Length; i++)
                if (Tracks[i].Receiver == id || Tracks[i].Sender == id) Tracks[i] = default;
        }

        internal static void InvalidateOutgoingTracks(int senderId)
        {
            for (int i = 0; i < Tracks.Length; i++)
                if (Tracks[i].Sender == senderId) Tracks[i] = default;
        }

        internal static bool IsOffline(ObjectBase unit) => GetState(unit).Offline;

        internal static bool BlocksSender(ObjectBase unit)
        {
            var state = GetState(unit);
            return state.Reduced && !state.CanSend(CecCapability.GetPlatformProfile(unit).CecTier);
        }

        internal static float PairFactor(ObjectBase a, ObjectBase b)
            => Mathf.Min(GetState(a).Factor, GetState(b).Factor);

        internal static CecAvailability GetState(ObjectBase unit)
        {
            if (!CecPlugin.IsLoaded || !CecConfig.SimulateRadarDamage || unit == null) return default;
            var radars = unit._obp?._airSearchRadars;
            int count = radars?.Count ?? 0;
            int id = unit.GetInstanceID();
            int frame = Time.frameCount;
            double now = GameTime.missionElapsedTime;
            if (now < _lastTime) Reset();
            _lastTime = now;

            // 4-way set-associative sample cache (256 buckets x 4 slots) to avoid direct-mapped collisions.
            int bucketStart = (id & 255) * 4;
            int targetIdx = -1;
            int oldestIdx = bucketStart;
            bool found = false;
            for (int i = bucketStart; i < bucketStart + 4; i++)
            {
                ref Sample s = ref Samples[i];
                if (s.InstanceId == id)
                {
                    if (s.Frame == frame && s.Time == now)
                        return s.State;
                    targetIdx = i;
                    found = true;
                    break;
                }
                if (s.InstanceId == 0 && targetIdx < 0)
                    targetIdx = i;
                if (Samples[oldestIdx].InstanceId != 0 && s.Frame < Samples[oldestIdx].Frame)
                    oldestIdx = i;
            }
            if (targetIdx < 0) targetIdx = oldestIdx;

            int intact = 0, total = 0;
            for (int i = 0; i < count; i++)
            {
                var radar = radars[i];
                if (radar == null || CecExternalProfileLoader.IsSyntheticName(radar._systemName)
                    || CecCapability.IsNonAirSearchHelperSensor(radar)) continue;
                bool duplicate = false;
                for (int j = 0; j < i; j++)
                    if (ReferenceEquals(radars[j], radar)) { duplicate = true; break; }
                if (duplicate) continue;
                total++;
                if (!radar.IsDestroyed && radar.CurrentDamageType == DamageValues.DamageType.No) intact++;
            }
            var state = new CecAvailability(intact, total);
            bool factorChanged = false;
            bool offlineChanged = false;
            bool becameReceiveOnly = false;
            if (found)
            {
                var prevState = Samples[targetIdx].State;
                factorChanged = prevState.Factor != state.Factor;
                offlineChanged = prevState.Offline != state.Offline;
                if (!offlineChanged && prevState.Delay != state.Delay)
                {
                    var tier = CecCapability.GetPlatformProfile(unit).CecTier;
                    becameReceiveOnly = prevState.CanSend(tier) && !state.CanSend(tier);
                }
            }
            // Write the new sample BEFORE firing any invalidation callbacks so re-entrant GetState() sees the updated state.
            Samples[targetIdx] = new Sample { InstanceId = id, Frame = frame, Time = now, State = state };
            if (offlineChanged)
            {
                InvalidateTracks(id);
            }
            else if (becameReceiveOnly)
            {
                InvalidateOutgoingTracks(id);
            }
            if (factorChanged)
            {
                CecCapability.NotifyDamageStateChanged();
            }
            return state;
        }

        internal static bool SharedTrack(ObjectBase receiver, ObjectBase sender, ObjectBase target, bool observed)
        {
            if (!CecPlugin.IsLoaded || !CecConfig.SimulateRadarDamage || receiver == sender) return observed;
            var a = GetState(receiver);
            var b = GetState(sender);
            if (a.Offline || b.Offline) return false; // Direction was checked during pair resolution.
            int delay = System.Math.Max(a.Delay, b.Delay);
            return Refresh(receiver.GetInstanceID(), sender.GetInstanceID(), target.GetInstanceID(),
                observed, GameTime.missionElapsedTime, delay);
        }

        // Eight slots per bucket. Compare all IDs before reuse, evict the oldest on overflow.
        internal static bool Refresh(int receiver, int sender, int target, bool observed, double now, int delay)
        {
            int start = unchecked(receiver * 73856093 ^ sender * 19349663 ^ target * 83492791);
            start = ((start ^ (int)((uint)start >> 16)) & (Tracks.Length / 8 - 1)) * 8;
            int oldest = start;
            for (int i = start; i < start + 8; i++)
            {
                ref Track slot = ref Tracks[i];
                if (slot.Receiver == receiver && slot.Sender == sender && slot.Target == target)
                {
                    if (delay == 0 && !observed) { slot = default; return false; }
                    if (now < slot.Last) slot.Refresh = default;
                    slot.Last = now;
                    return slot.Refresh.Update(observed, now, delay);
                }
                if (slot.Receiver == 0 || Tracks[oldest].Receiver != 0 && slot.Last < Tracks[oldest].Last)
                    oldest = i;
            }
            if (delay == 0 && !observed) return false;
            Tracks[oldest] = new Track { Receiver = receiver, Sender = sender, Target = target, Last = now };
            return Tracks[oldest].Refresh.Update(observed, now, delay);
        }
    }
}
