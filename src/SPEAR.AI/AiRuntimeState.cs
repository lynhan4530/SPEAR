#nullable disable
using System.Collections.Generic;
using DynamicEwMod.State;
using SeaPower;

namespace SPEAR.Ai
{
    /// <summary>
    /// Tracks per-mount soft-kill reaction timers, per-unit evasion coast timestamps,
    /// and evasion SpeedRequest snapshots. Reusable scratch lists keep hot loops zero-GC.
    /// </summary>
    internal static class AiRuntimeState
    {
        internal struct EvasionSpeedSnapshot
        {
            public bool HasEntry;
            public bool OverrodeSpeed;
            public SpeedRequest OriginalRequest;
            public SpeedRequest CommandedRequest;
        }

        internal struct LastSaturationSnapshot
        {
            public bool Valid;
            public int TargetId;
            public int CommittedRounds;
            public float CommittedMissileValue;
            public float CommittedTorpedoValue;
            public int CommittedAshmRounds;
        }

        private static readonly Dictionary<int, double> _chaffThreatFirstSeen = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _defensiveJamFirstSeen = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, double> _evasionThreatLastSeen = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, EvasionSpeedSnapshot> _evasionSpeeds = new Dictionary<int, EvasionSpeedSnapshot>(64);
        private static readonly Dictionary<int, double> _evasionEntryFirstSeen = new Dictionary<int, double>(64);
        private static readonly Dictionary<int, LastSaturationSnapshot> _lastSaturation = new Dictionary<int, LastSaturationSnapshot>(128);
        private static readonly List<int> _removeScratch = new List<int>(16);

        // Main-thread reusable scratch buffers (zero-GC hot paths).
        internal static readonly List<RadarWarningSnapshot> ScratchRadarWarnings = new List<RadarWarningSnapshot>(16);
        internal static readonly List<TracklessWarningSnapshot> ScratchTracklessWarnings = new List<TracklessWarningSnapshot>(16);

        private static double _lastTime = -1.0;

        internal static void Reset()
        {
            _chaffThreatFirstSeen.Clear();
            _defensiveJamFirstSeen.Clear();
            _evasionThreatLastSeen.Clear();
            _evasionSpeeds.Clear();
            _evasionEntryFirstSeen.Clear();
            _lastSaturation.Clear();
            _removeScratch.Clear();
            ScratchRadarWarnings.Clear();
            ScratchTracklessWarnings.Clear();
            _lastTime = -1.0;
        }

        internal static void CheckClockReset(double now)
        {
            if (now < _lastTime)
                Reset();
            _lastTime = now;
        }

        internal static double GetOrSetChaffFirstSeen(int mountKey, double now)
        {
            CheckClockReset(now);
            if (!_chaffThreatFirstSeen.TryGetValue(mountKey, out double firstSeen))
            {
                firstSeen = now;
                _chaffThreatFirstSeen[mountKey] = firstSeen;
            }
            return firstSeen;
        }

        internal static void ClearChaffFirstSeen(int mountKey)
        {
            _chaffThreatFirstSeen.Remove(mountKey);
        }

        internal static double GetOrSetDefensiveJamFirstSeen(int unitId, double now)
        {
            CheckClockReset(now);
            if (!_defensiveJamFirstSeen.TryGetValue(unitId, out double firstSeen))
            {
                firstSeen = now;
                _defensiveJamFirstSeen[unitId] = firstSeen;
            }
            return firstSeen;
        }

        internal static void ClearDefensiveJamFirstSeen(int unitId)
        {
            _defensiveJamFirstSeen.Remove(unitId);
        }

        internal static double GetOrSetEvasionFirstSeen(int unitId, double now)
        {
            CheckClockReset(now);
            if (!_evasionEntryFirstSeen.TryGetValue(unitId, out double firstSeen))
            {
                firstSeen = now;
                _evasionEntryFirstSeen[unitId] = firstSeen;
            }
            return firstSeen;
        }

        internal static void RecordEvasionLastSeen(int unitId, double now)
        {
            CheckClockReset(now);
            _evasionThreatLastSeen[unitId] = now;
        }

        internal static bool TryGetEvasionLastSeen(int unitId, out double lastSeen)
        {
            return _evasionThreatLastSeen.TryGetValue(unitId, out lastSeen);
        }

        internal static void ClearEvasion(int unitId)
        {
            _evasionThreatLastSeen.Remove(unitId);
            _evasionEntryFirstSeen.Remove(unitId);
        }

        internal static void CaptureEvasionSpeed(
            int unitId,
            bool overrodeSpeed,
            in SpeedRequest originalRequest,
            in SpeedRequest commandedRequest)
        {
            _evasionSpeeds[unitId] = new EvasionSpeedSnapshot
            {
                HasEntry = true,
                OverrodeSpeed = overrodeSpeed,
                OriginalRequest = originalRequest,
                CommandedRequest = commandedRequest
            };
        }

        internal static bool TryConsumeEvasionSpeedRestore(
            int unitId,
            in SpeedRequest currentRequest,
            out SpeedRequest originalRequest)
        {
            originalRequest = default;
            if (!_evasionSpeeds.TryGetValue(unitId, out EvasionSpeedSnapshot snap))
                return false;

            _evasionSpeeds.Remove(unitId);
            if (!snap.HasEntry || !snap.OverrodeSpeed)
                return false;

            // Only restore if the current command still matches what evasion wrote (never clobber mid-evasion player edits).
            if (!currentRequest.Equals(snap.CommandedRequest))
                return false;

            originalRequest = snap.OriginalRequest;
            return true;
        }

        internal static void RemoveUnit(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            _defensiveJamFirstSeen.Remove(uid);
            _evasionThreatLastSeen.Remove(uid);
            _evasionEntryFirstSeen.Remove(uid);
            _evasionSpeeds.Remove(uid);
            _lastSaturation.Remove(uid);

            // Chaff mounts are keyed by (unit.UniqueID << 8) ^ (mountIndex & 0xFF) — prune matching prefix.
            _removeScratch.Clear();
            foreach (KeyValuePair<int, double> kv in _chaffThreatFirstSeen)
            {
                if ((kv.Key >> 8) == uid)
                    _removeScratch.Add(kv.Key);
            }
            for (int i = 0; i < _removeScratch.Count; i++)
                _chaffThreatFirstSeen.Remove(_removeScratch[i]);
            _removeScratch.Clear();
        }

        internal static void RecordLastSaturation(
            int unitId,
            int targetId,
            int committedRounds,
            float committedMissileValue,
            float committedTorpedoValue,
            int committedAshmRounds)
        {
            _lastSaturation[unitId] = new LastSaturationSnapshot
            {
                Valid = true,
                TargetId = targetId,
                CommittedRounds = committedRounds,
                CommittedMissileValue = committedMissileValue,
                CommittedTorpedoValue = committedTorpedoValue,
                CommittedAshmRounds = committedAshmRounds
            };
        }

        internal static bool TryGetLastSaturation(int unitId, int targetId, out LastSaturationSnapshot snapshot)
        {
            if (_lastSaturation.TryGetValue(unitId, out snapshot) && snapshot.Valid && snapshot.TargetId == targetId)
                return true;

            snapshot = default;
            return false;
        }

        internal static int MakeMountKey(ObjectBase host, int mountIndex)
        {
            int uid = host != null ? host.UniqueID : 0;
            return (uid << 8) ^ (mountIndex & 0xFF);
        }
    }
}
