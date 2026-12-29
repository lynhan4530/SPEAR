#nullable disable
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps
{
    internal sealed class AirOpsStrikeTag
    {
        public bool IsScripted;
        public bool IsAtoPlanned;
        public bool RequiresTanker;
        public int RequestedSeadAircraft;
        public string LastPlanReason = string.Empty;
    }

    internal sealed class AirbaseAirOpsState
    {
        public int AirbaseUid;
        public string AirbaseName = string.Empty;
        public bool Initialized;
        public int Alert5Quota;
        public int ReadyAlert5Count;
        public readonly List<double> ReplenishReadyTimes = new List<double>(4);
        public int DesiredCapCount;
        public int ActiveStrikeCount;
        public int ScrubCount;
        public string LastScrubReason = string.Empty;
        public double LastScrubTime = -1.0;
        public string LastStrikeKind = string.Empty;
        public double LastTankerRequestTime = -9999.0;
        public double LastEvaluatedTime = -1.0;
    }

    internal struct PairedSectionMember
    {
        public int LeadUid;
        public StationRole Role;
        public float BaseBearingDeg;
        public float BaseRangeUnity;
        public float AltUnity;
        public bool RotatesWithLeader;
    }

    /// <summary>
    /// Tracks per-airbase Alert-5 reserves, replenishment timers, scrub diagnostics,
    /// scripted/ATO strike tags, and paired 2-ship CAP/Intercept spawn assignments.
    /// Cleared on scene unload and mission clock rewind.
    /// </summary>
    internal static class AirOpsRuntimeState
    {
        private static readonly Dictionary<int, AirbaseAirOpsState> _airbases = new Dictionary<int, AirbaseAirOpsState>(16);
        private static readonly ConditionalWeakTable<AirStrike, AirOpsStrikeTag> _strikeTags = new ConditionalWeakTable<AirStrike, AirOpsStrikeTag>();
        private static readonly Dictionary<int, AirOpsStrikeTag> _strikeTagsById = new Dictionary<int, AirOpsStrikeTag>(32);
        private static readonly Dictionary<int, PairedSectionMember> _pairedByUnitUid = new Dictionary<int, PairedSectionMember>(32);
        private static readonly ConditionalWeakTable<LaunchTaskParameters, PairedSectionMemberBox> _pairedByLtp =
            new ConditionalWeakTable<LaunchTaskParameters, PairedSectionMemberBox>();
        private static double _lastMissionTime = -1.0;

        private sealed class PairedSectionMemberBox
        {
            public PairedSectionMember Info;
        }

        internal static void Reset()
        {
            _airbases.Clear();
            _strikeTagsById.Clear();
            _pairedByUnitUid.Clear();
            _lastMissionTime = -1.0;
        }

        internal static void CheckClockReset(double now)
        {
            if (now < _lastMissionTime)
                Reset();
            _lastMissionTime = now;
        }

        internal static AirbaseAirOpsState GetOrCreateAirbaseState(ObjectBase airbase, double now)
        {
            CheckClockReset(now);
            if (airbase == null)
                return null;

            int uid = airbase.UniqueID;
            if (!_airbases.TryGetValue(uid, out AirbaseAirOpsState state))
            {
                state = new AirbaseAirOpsState
                {
                    AirbaseUid = uid,
                    AirbaseName = airbase.DisplayNameFull ?? airbase.name ?? uid.ToString(CultureInfo.InvariantCulture)
                };
                _airbases[uid] = state;
            }
            return state;
        }

        internal static void TickAlert5Replenishment(AirbaseAirOpsState state, double now, int totalFighters, int availableDeckFighters)
        {
            if (state == null)
                return;

            int quota = AirOpsCapAndAlertMath.ComputeAlert5Quota(totalFighters, availableDeckFighters);
            state.Alert5Quota = quota;

            if (!state.Initialized)
            {
                state.Initialized = true;
                state.ReadyAlert5Count = quota;
                state.ReplenishReadyTimes.Clear();
                return;
            }

            for (int i = state.ReplenishReadyTimes.Count - 1; i >= 0; i--)
            {
                if (now >= state.ReplenishReadyTimes[i])
                {
                    state.ReplenishReadyTimes.RemoveAt(i);
                    if (state.ReadyAlert5Count < state.Alert5Quota)
                        state.ReadyAlert5Count++;
                }
            }

            // Never claim more Alert-5 ready fighters than physically available on deck or above quota.
            int cap = quota < availableDeckFighters ? quota : availableDeckFighters;
            if (state.ReadyAlert5Count > cap)
                state.ReadyAlert5Count = cap < 0 ? 0 : cap;

            // Keep pending replenishment queue aligned if quota grew or dropped.
            while (state.ReadyAlert5Count + state.ReplenishReadyTimes.Count > state.Alert5Quota && state.ReplenishReadyTimes.Count > 0)
            {
                state.ReplenishReadyTimes.RemoveAt(state.ReplenishReadyTimes.Count - 1);
            }
        }

        internal static int ConsumeAlert5ForScramble(AirbaseAirOpsState state, int requestedCount, double now, float timingsMultiplier)
        {
            if (state == null || requestedCount <= 0 || state.ReadyAlert5Count <= 0)
                return 0;

            int consumed = requestedCount <= state.ReadyAlert5Count ? requestedCount : state.ReadyAlert5Count;
            state.ReadyAlert5Count -= consumed;

            float replenishDelay = AirOpsCapAndAlertMath.ComputeAlert5ReplenishSec(
                AirOpsCapAndAlertMath.DefaultAlert5ReplenishSec, timingsMultiplier);
            double readyAt = now + replenishDelay;
            for (int i = 0; i < consumed; i++)
                state.ReplenishReadyTimes.Add(readyAt);

            return consumed;
        }

        internal static void RecordScrub(ObjectBase airbase, double now, string reason)
        {
            AirbaseAirOpsState state = GetOrCreateAirbaseState(airbase, now);
            if (state == null)
                return;
            state.ScrubCount++;
            state.LastScrubReason = reason ?? string.Empty;
            state.LastScrubTime = now;
        }

        internal static void RecordPlannedStrike(ObjectBase airbase, double now, AirOpsStrikeKind kind, string reason)
        {
            AirbaseAirOpsState state = GetOrCreateAirbaseState(airbase, now);
            if (state == null)
                return;
            state.ActiveStrikeCount++;
            state.LastStrikeKind = kind.ToString();
            if (!string.IsNullOrEmpty(reason))
                state.LastScrubReason = string.Empty;
        }

        internal static AirOpsStrikeTag GetOrCreateStrikeTag(AirStrike strike)
        {
            if (strike == null)
                return null;

            if (!_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
            {
                if (strike._id > 0 && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                {
                    tag = byId;
                }
                else
                {
                    tag = new AirOpsStrikeTag();
                }
                _strikeTags.Add(strike, tag);
            }
            if (strike._id > 0)
                _strikeTagsById[strike._id] = tag;
            return tag;
        }

        internal static void MarkScripted(AirStrike strike)
        {
            AirOpsStrikeTag tag = GetOrCreateStrikeTag(strike);
            if (tag != null)
            {
                tag.IsScripted = true;
                tag.IsAtoPlanned = false;
            }
        }

        internal static void MarkAtoPlanned(AirStrike strike, bool requiresTanker, string reason, int requestedSeadAircraft = 0)
        {
            AirOpsStrikeTag tag = GetOrCreateStrikeTag(strike);
            if (tag != null && !tag.IsScripted)
            {
                tag.IsAtoPlanned = true;
                tag.RequiresTanker = requiresTanker;
                tag.RequestedSeadAircraft = requestedSeadAircraft;
                tag.LastPlanReason = reason ?? string.Empty;
            }
        }

        internal static bool TryGetRequestedSeadAircraft(AirStrike strike, out int requestedCount)
        {
            requestedCount = 0;
            if (strike == null || IsScriptedStrike(strike))
                return false;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag) && tag.RequestedSeadAircraft > 0)
            {
                requestedCount = tag.RequestedSeadAircraft;
                return true;
            }
            if (strike._id > 0 && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId) && byId.RequestedSeadAircraft > 0)
            {
                requestedCount = byId.RequestedSeadAircraft;
                return true;
            }
            return false;
        }

        internal static bool IsScriptedStrike(AirStrike strike)
        {
            if (strike == null)
                return false;

            if (strike._forceVehicles != null && strike._forceVehicles.Count > 0)
                return true;
            if (strike._forceloadouts != null && strike._forceloadouts.Count > 0)
                return true;
            if (strike._skipReadyUp)
                return true;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag) && tag.IsScripted)
                return true;
            if (strike._id > 0 && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId) && byId.IsScripted)
                return true;

            return false;
        }

        internal static bool IsAtoPlannedStrike(AirStrike strike)
        {
            if (strike == null || IsScriptedStrike(strike))
                return false;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
                return tag.IsAtoPlanned;
            if (strike._id > 0 && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                return byId.IsAtoPlanned;

            return false;
        }

        internal static bool StrikeRequiresTanker(AirStrike strike)
        {
            if (strike == null || IsScriptedStrike(strike))
                return false;

            if (_strikeTags.TryGetValue(strike, out AirOpsStrikeTag tag))
                return tag.RequiresTanker;
            if (strike._id > 0 && _strikeTagsById.TryGetValue(strike._id, out AirOpsStrikeTag byId))
                return byId.RequiresTanker;

            return false;
        }

        internal static void RegisterPairedLead(LaunchTaskParameters ltp, in PairedSectionMember info)
        {
            if (ltp == null)
                return;
            _pairedByLtp.Remove(ltp);
            _pairedByLtp.Add(ltp, new PairedSectionMemberBox { Info = info });
        }

        internal static bool TryGetPairedLead(LaunchTaskParameters ltp, out PairedSectionMember info)
        {
            if (ltp != null && _pairedByLtp.TryGetValue(ltp, out PairedSectionMemberBox box) && box != null)
            {
                info = box.Info;
                return true;
            }
            info = default;
            return false;
        }

        internal static void RegisterPairedSection(UnitFormation vicFormation, int leadUid, StationRole role, float baseBearingDeg, float baseRangeUnity, float altUnity, bool rotatesWithLeader)
        {
            if (vicFormation == null || vicFormation.Stations == null)
                return;

            var info = new PairedSectionMember
            {
                LeadUid = leadUid,
                Role = role,
                BaseBearingDeg = baseBearingDeg,
                BaseRangeUnity = baseRangeUnity,
                AltUnity = altUnity,
                RotatesWithLeader = rotatesWithLeader
            };

            for (int i = 0; i < vicFormation.Stations.Count; i++)
            {
                ObjectBase member = vicFormation.Stations[i]?.UnitObject;
                if (member != null && !member.IsDestroyed && member.UniqueID != leadUid)
                {
                    _pairedByUnitUid[member.UniqueID] = info;
                }
            }
        }

        internal static bool TryConsumePairedSection(int unitUid, out PairedSectionMember memberInfo)
        {
            if (_pairedByUnitUid.TryGetValue(unitUid, out memberInfo))
            {
                _pairedByUnitUid.Remove(unitUid);
                return true;
            }
            memberInfo = default;
            return false;
        }

        internal static string BuildQaSnapshotJson()
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"active\":");
            sb.Append(AirOpsPlugin.IsActive ? "true" : "false");
            sb.Append(",\"missionTime\":");
            sb.Append(_lastMissionTime.ToString("0.0", CultureInfo.InvariantCulture));
            sb.Append(",\"airbases\":[");
            bool first = true;
            foreach (KeyValuePair<int, AirbaseAirOpsState> kv in _airbases)
            {
                AirbaseAirOpsState s = kv.Value;
                if (!first)
                    sb.Append(',');
                first = false;
                sb.Append("{\"uid\":");
                sb.Append(s.AirbaseUid);
                sb.Append(",\"name\":\"");
                AppendJsonEscaped(sb, s.AirbaseName);
                sb.Append("\",\"alert5Quota\":");
                sb.Append(s.Alert5Quota);
                sb.Append(",\"readyAlert5\":");
                sb.Append(s.ReadyAlert5Count);
                sb.Append(",\"replenishing\":");
                sb.Append(s.ReplenishReadyTimes.Count);
                sb.Append(",\"desiredCap\":");
                sb.Append(s.DesiredCapCount);
                sb.Append(",\"scrubCount\":");
                sb.Append(s.ScrubCount);
                sb.Append(",\"lastStrikeKind\":\"");
                AppendJsonEscaped(sb, s.LastStrikeKind);
                sb.Append("\",\"lastScrubReason\":\"");
                AppendJsonEscaped(sb, s.LastScrubReason);
                sb.Append("\"}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendJsonEscaped(StringBuilder sb, string value)
        {
            if (string.IsNullOrEmpty(value))
                return;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\\')
                    sb.Append("\\\\");
                else if (c == '"')
                    sb.Append("\\\"");
                else if (c == '\n')
                    sb.Append("\\n");
                else if (c == '\r')
                    sb.Append("\\r");
                else if (c == '\t')
                    sb.Append("\\t");
                else if (c >= ' ')
                    sb.Append(c);
            }
        }
    }
}
