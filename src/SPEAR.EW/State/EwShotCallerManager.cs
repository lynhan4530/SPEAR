#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal sealed class ShotCallerGroupState
    {
        public int GroupKey;
        public bool CoordinationEnabled = true;
    }

    internal struct ShotCallerMemberView
    {
        public int UnitId;
        public string UnitName;
        public ShotCallerRole Role;
        public JammerFocusBand AssignedBand;
        public ShotCallerBacklobeStatus BacklobeStatus;
        public float RealEmiLossPct;
        public bool IsManualOverride;
        public string StatusNote;
        public string TargetName;
    }

    internal struct ShotCallerOverlaySummary
    {
        public string GroupName;
        public bool IsShipGroup;
        public int MemberCount;
        public int ActiveJammers;
        public bool HasTightEmi;
        public float MaxRealEmiLossPct;
    }

    internal static class EwShotCallerManager
    {
        internal static bool IsShotCallerInternalOrder;

        private static readonly Dictionary<int, ShotCallerGroupState> _groups =
            new Dictionary<int, ShotCallerGroupState>(64);

        private static readonly Dictionary<int, ShotCallerUnitState> _units =
            new Dictionary<int, ShotCallerUnitState>(128);

        private static readonly Dictionary<int, float> _lastVoiceWarnTime = new Dictionary<int, float>(32);
        private static readonly Dictionary<int, float> _lastToastWarnTime = new Dictionary<int, float>(32);

        private static readonly List<ObjectBase> _scratchMembers = new List<ObjectBase>(16);
        private static readonly List<ObjectBase> _scratchThreats = new List<ObjectBase>(32);
        private static readonly List<ObjectBase> _scratchCovered = new List<ObjectBase>(16);
        private static readonly List<int> _scratchProcessedGroups = new List<int>(32);

        private static float _lastTickTime = -10f;

        public static bool HasActivePlayerTightFormationEmi { get; private set; }
        public static string ActivePlayerEmiSummary { get; private set; } = string.Empty;
        public static int PrimaryTightEmiUnitId { get; private set; }
        public static float PrimaryTightEmiLossPct { get; private set; }

        public static bool IsEwCoordinatorEligible(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed)
                return false;

            if (unit is Aircraft)
                return FindPrimaryOffensiveEcm(unit) != null;

            if (unit is Vessel)
                return FindAnyShipNoiseJammer(unit) != null;

            return false;
        }

        public static bool IsGroupShotCallerEligible(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || unit.Formation == null)
                return false;

            CollectAnyGroupMembers(unit, _scratchMembers);
            if (_scratchMembers.Count < 2)
                return false;

            // Air flights need 2+ offensive EW aircraft to coordinate target/band splits.
            // Ship task groups (2+ ships) actively run Ship Shot Caller with 1+ noise-jammer ship
            // to mitigate backlobe/forward-cone Friendly EMI onto non-jamming radar consorts.
            int requiredJammers = unit is Vessel ? 1 : 2;
            int eligibleCount = 0;
            for (int i = 0; i < _scratchMembers.Count; i++)
            {
                if (IsEwCoordinatorEligible(_scratchMembers[i]))
                {
                    eligibleCount++;
                    if (eligibleCount >= requiredJammers)
                        return true;
                }
            }
            return false;
        }

        public static bool HasUnitManualOverride(ObjectBase unit)
        {
            return unit != null && _units.TryGetValue(unit.UniqueID, out ShotCallerUnitState st) && st.IsManualOverride;
        }

        public static bool HasAnyManualOverrideInGroup(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || unit.Formation == null)
                return false;

            CollectAnyGroupMembers(unit, _scratchMembers);
            for (int i = 0; i < _scratchMembers.Count; i++)
            {
                if (_units.TryGetValue(_scratchMembers[i].UniqueID, out ShotCallerUnitState st) && st.IsManualOverride)
                    return true;
            }
            return false;
        }

        public static ShotCallerGroupState GetOrCreateGroupState(ObjectBase unit)
        {
            int key = GetGroupKey(unit);
            if (key == 0)
                return null;

            if (!_groups.TryGetValue(key, out ShotCallerGroupState st))
            {
                st = new ShotCallerGroupState { GroupKey = key, CoordinationEnabled = true };
                _groups[key] = st;
            }
            return st;
        }

        public static bool TryGetUnitState(ObjectBase unit, out ShotCallerUnitState state)
        {
            state = null;
            if (unit == null)
                return false;
            return _units.TryGetValue(unit.UniqueID, out state);
        }

        public static bool TryGetPrimaryTightEmiAlertUnit(out ObjectBase ship, out float realLossPct)
        {
            ship = null;
            realLossPct = PrimaryTightEmiLossPct;
            if (!HasActivePlayerTightFormationEmi || PrimaryTightEmiUnitId == 0)
                return false;

            ship = Singleton<SceneCreator>.Instance?.FindObjectById(PrimaryTightEmiUnitId);
            return ship != null && !ship.IsDestroyed;
        }

        public static void SetGroupCoordinationEnabled(ObjectBase unit, bool enabled)
        {
            ShotCallerGroupState grp = GetOrCreateGroupState(unit);
            if (grp == null)
                return;

            grp.CoordinationEnabled = enabled;
            if (!enabled)
            {
                CollectAnyGroupMembers(unit, _scratchMembers);
                for (int i = 0; i < _scratchMembers.Count; i++)
                {
                    if (_units.TryGetValue(_scratchMembers[i].UniqueID, out ShotCallerUnitState ust))
                    {
                        StopManagedWing(_scratchMembers[i], ust);
                        ust.ClearAssignment("Coord OFF");
                    }
                }
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void ReturnUnitToShotCaller(ObjectBase unit)
        {
            if (unit == null)
                return;

            if (_units.TryGetValue(unit.UniqueID, out ShotCallerUnitState ust))
            {
                ust.ManualTask = false;
                ust.EmconHold = unit.Emcon.Value;
                ust.ClearAssignment(ust.EmconHold ? "EMCON" : "Auto");
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void ReturnGroupToShotCaller(ObjectBase unit)
        {
            CollectAnyGroupMembers(unit, _scratchMembers);
            for (int i = 0; i < _scratchMembers.Count; i++)
            {
                ReturnUnitToShotCaller(_scratchMembers[i]);
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void OnManualJamCommand(ObjectBase unit)
        {
            if (IsShotCallerInternalOrder || unit == null || unit.IsDestroyed)
                return;

            // Ordering the group leader to jam activates Shot Caller normally;
            // ordering a non-leader wingman/consort marks that specific unit as MANUAL override.
            if (unit.Formation?.LeaderStation?.UnitObject == unit)
                return;

            ShotCallerUnitState ust = GetOrCreateUnitState(unit);
            ust.ManualTask = true;
            ust.ClearAssignment("MANUAL");
            ust.Role = ShotCallerRole.ManualOverride;
            ust.IsManagedJamming = false;
            EwUnitStateManager.NotifyStateChanged();
        }

        public static void OnManualEmconCommand(ObjectBase unit, bool emcon)
        {
            if (IsShotCallerInternalOrder || unit == null || unit.IsDestroyed)
                return;

            ShotCallerUnitState st = GetOrCreateUnitState(unit);
            if (emcon)
            {
                if (unit.Formation != null)
                {
                    CollectAnyGroupMembers(unit, _scratchMembers);
                    ObjectBase lead = FindGroupLead(_scratchMembers);
                    if (lead != null && lead != unit)
                    {
                        st.EmconHold = true;
                        st.IsManagedJamming = false;
                        st.ClearAssignment("EMCON");
                        EwUnitStateManager.NotifyStateChanged();
                    }
                }
            }
            else if (st.EmconHold)
            {
                st.EmconHold = false;
                st.ClearAssignment(st.ManualTask ? "MANUAL" : "Auto");
                EwUnitStateManager.NotifyStateChanged();
            }
        }

        public static void OnCeaseOffensiveJam(SensorSystemECM ecm)
        {
            if (IsShotCallerInternalOrder || ecm?._baseObject == null)
                return;

            ObjectBase owner = ecm._baseObject;
            if (_units.TryGetValue(owner.UniqueID, out ShotCallerUnitState ust))
            {
                ust.IsManagedJamming = false;
            }
        }

        public static void CopyGroupMembersStatus(ObjectBase unit, List<ShotCallerMemberView> outList)
        {
            outList.Clear();
            if (unit == null || unit.IsDestroyed || unit.Formation == null)
                return;

            CollectAnyGroupMembers(unit, _scratchMembers);
            for (int i = 0; i < _scratchMembers.Count; i++)
            {
                ObjectBase m = _scratchMembers[i];
                _units.TryGetValue(m.UniqueID, out ShotCallerUnitState st);
                outList.Add(new ShotCallerMemberView
                {
                    UnitId = m.UniqueID,
                    UnitName = m.DisplayNameShort ?? m.name,
                    Role = st != null ? st.Role : ShotCallerRole.None,
                    AssignedBand = st != null ? st.AssignedBand : JammerFocusBand.Auto,
                    BacklobeStatus = st != null ? st.BacklobeStatus : ShotCallerBacklobeStatus.NotApplicable,
                    RealEmiLossPct = st != null ? st.EstimatedEmiPenaltyPct : 0f,
                    IsManualOverride = st != null && st.IsManualOverride,
                    StatusNote = (st != null && !string.IsNullOrEmpty(st.StatusNote)) ? st.StatusNote : "Standby",
                    TargetName = st != null ? st.TargetName : string.Empty
                });
            }
        }

        public static void CopyActiveGroupsForOverlay(List<ShotCallerOverlaySummary> outList, int maxCount)
        {
            outList.Clear();
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null)
                return;

            _scratchProcessedGroups.Clear();
            for (int i = 0; i < all.Count && outList.Count < maxCount; i++)
            {
                ObjectBase obj = all[i];
                if (obj == null || obj.IsDestroyed || obj.Formation == null)
                    continue;
                if (!(obj is Aircraft) && !(obj is Vessel))
                    continue;
                if (obj is Aircraft ac && !ac._isInFlight)
                    continue;

                int gKey = GetGroupKey(obj);
                if (gKey == 0 || _scratchProcessedGroups.Contains(gKey))
                    continue;
                _scratchProcessedGroups.Add(gKey);

                CollectAnyGroupMembers(obj, _scratchMembers);
                if (_scratchMembers.Count < 2)
                    continue;

                int activeJammers = 0;
                bool hasTight = false;
                float maxLoss = 0f;
                for (int m = 0; m < _scratchMembers.Count; m++)
                {
                    if (_units.TryGetValue(_scratchMembers[m].UniqueID, out ShotCallerUnitState ust))
                    {
                        if (FindRadiatingJammer(_scratchMembers[m]) != null)
                            activeJammers++;
                        if (ust.BacklobeStatus == ShotCallerBacklobeStatus.TightFormationWarning)
                            hasTight = true;
                        if (ust.EstimatedEmiPenaltyPct > maxLoss)
                            maxLoss = ust.EstimatedEmiPenaltyPct;
                    }
                }

                if (activeJammers == 0 && !hasTight)
                    continue;

                outList.Add(new ShotCallerOverlaySummary
                {
                    GroupName = !string.IsNullOrEmpty(obj.Formation.Name) ? obj.Formation.Name : obj.DisplayNameShort,
                    IsShipGroup = obj is Vessel,
                    MemberCount = _scratchMembers.Count,
                    ActiveJammers = activeJammers,
                    HasTightEmi = hasTight,
                    MaxRealEmiLossPct = maxLoss
                });
            }
        }

        public static void Tick(float missionTime)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableCooperativeShotCaller)
            {
                HasActivePlayerTightFormationEmi = false;
                ActivePlayerEmiSummary = string.Empty;
                PrimaryTightEmiUnitId = 0;
                PrimaryTightEmiLossPct = 0f;
                return;
            }

            if (missionTime < _lastTickTime) ResetOnMissionLoad();
            if (GameTime.IsPaused()) return;
            if (missionTime - _lastTickTime < 1.0f && missionTime >= _lastTickTime)
                return;
            _lastTickTime = missionTime;

            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null)
                return;

            _scratchProcessedGroups.Clear();
            bool anyPlayerTightEmi = false;
            string firstEmiSummary = string.Empty;
            int firstEmiShipId = 0;
            float worstEmiLossPct = 0f;

            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase obj = all[i];
                if (obj == null || obj.IsDestroyed || obj.Formation == null)
                    continue;

                if (!(obj is Aircraft) && !(obj is Vessel))
                    continue;

                if (obj is Aircraft ac && !ac._isInFlight)
                    continue;

                int gKey = GetGroupKey(obj);
                if (gKey == 0 || _scratchProcessedGroups.Contains(gKey))
                    continue;
                _scratchProcessedGroups.Add(gKey);

                ShotCallerGroupState grp = GetOrCreateGroupState(obj);
                if (grp == null || !grp.CoordinationEnabled)
                    continue;

                CollectAnyGroupMembers(obj, _scratchMembers);
                if (_scratchMembers.Count < 2)
                    continue;

                if (obj is Aircraft)
                {
                    EvaluateAirFlightGroup(_scratchMembers);
                }
                else if (obj is Vessel)
                {
                    EvaluateShipTaskGroup(
                        _scratchMembers,
                        missionTime,
                        ref anyPlayerTightEmi,
                        ref firstEmiSummary,
                        ref firstEmiShipId,
                        ref worstEmiLossPct);
                }
            }

            HasActivePlayerTightFormationEmi = anyPlayerTightEmi;
            ActivePlayerEmiSummary = firstEmiSummary;
            PrimaryTightEmiUnitId = firstEmiShipId;
            PrimaryTightEmiLossPct = worstEmiLossPct;
        }

        public static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;
            _units.Remove(unit.UniqueID);
            _lastVoiceWarnTime.Remove(unit.UniqueID);
            _lastToastWarnTime.Remove(unit.UniqueID);
        }

        public static void ResetOnMissionLoad()
        {
            _scratchMembers.Clear();
            _scratchThreats.Clear();
            _scratchCovered.Clear();
            _scratchProcessedGroups.Clear();
            _groups.Clear();
            _units.Clear();
            _lastVoiceWarnTime.Clear();
            _lastToastWarnTime.Clear();
            _lastTickTime = -10f;
            HasActivePlayerTightFormationEmi = false;
            ActivePlayerEmiSummary = string.Empty;
            PrimaryTightEmiUnitId = 0;
            PrimaryTightEmiLossPct = 0f;
        }

        private static void StopManagedWing(ObjectBase wing, ShotCallerUnitState wSt)
        {
            if (!wSt.IsManagedJamming || wSt.IsManualOverride || Compat.DcmEwBridge.ShouldYieldJamControl(wing, count: true)) return;
            var wingEcms = wing._obp?._ecmSystems;
            if (wingEcms != null)
            {
                IsShotCallerInternalOrder = true;
                try
                {
                    for (int p = 0; p < wingEcms.Count; p++)
                    {
                        SensorSystemECM pod = wingEcms[p];
                        if (pod == null || pod.IsDestroyed || pod._ecm?._ep == null)
                            continue;
                        var t = pod._ecm._ep._type;
                        if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                            pod._ecm.ceaseOffensiveJam();
                    }
                }
                finally
                {
                    IsShotCallerInternalOrder = false;
                }
            }
            wSt.IsManagedJamming = false;
        }

        private static void EvaluateAirFlightGroup(List<ObjectBase> members)
        {
            ObjectBase lead = FindGroupLead(members);
            if (lead == null)
                return;

            SensorSystemECM leadEcm = FindPrimaryOffensiveEcm(lead);
            if (HasUnitManualOverride(lead)) return;
            bool available = leadEcm != null && !lead.Emcon.Value;
            bool leadJamming = available && EwUnitStateManager.IsSensorEffectivelyOn(leadEcm) &&
                ((leadEcm._associatedTarget != null && !leadEcm._associatedTarget.IsDestroyed) || leadEcm._geoPositionTargeted);

            CollectPrioritizedThreats(lead, _scratchThreats);
            int threatCount = _scratchThreats.Count;

            // Also auto-engage when Flight Lead is on Weapons Free with a live threat in jammer range (and not in EMCON)
            if (available && !leadJamming && !CarrierLaunchStandby.IsSilent(leadEcm) &&
                lead._weaponStatus == ObjectBase.WeaponStatus.Free && threatCount > 0 &&
                !Compat.DcmEwBridge.ShouldYieldJamControl(lead, count: true))
            {
                ObjectBase bestThreat = _scratchThreats[0];
                if (InRange(lead, leadEcm, bestThreat))
                {
                    EngageConsortJammer(lead, leadEcm, bestThreat, false, default);
                    leadJamming = true;
                }
            }

            ShotCallerUnitState leadSt = GetOrCreateUnitState(lead);
            if (!leadJamming)
            {
                leadSt.ClearAssignment("Standby");

                for (int i = 0; i < members.Count; i++)
                {
                    ObjectBase m = members[i];
                    if (m == lead)
                        continue;

                    if (_units.TryGetValue(m.UniqueID, out ShotCallerUnitState wSt) && wSt.IsManagedJamming && !wSt.IsManualOverride)
                    {
                        StopManagedWing(m, wSt);
                        wSt.ClearAssignment("Standby");
                    }
                }
                return;
            }

            // Active Flight Lead jamming: collect already-covered threats starting with Lead's target
            _scratchCovered.Clear();
            ObjectBase primaryTarget = leadEcm._associatedTarget;
            bool primaryUseGeo = leadEcm._geoPositionTargeted;
            GeoPosition primaryGeo = leadEcm._associatedTargetPosition;
            if (primaryTarget != null)
                _scratchCovered.Add(primaryTarget);

            int ewWingCount = 0;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] != lead && FindPrimaryOffensiveEcm(members[i]) != null)
                    ewWingCount++;
            }

            bool multiThreatDeconflict = threatCount >= 2;
            JammerFocusBand leadBand = EwUnitStateManager.GetEffectiveJammerFocusBand(lead);
            bool c2Lead = EwUnitStateManager.GetEffectiveEaMode(lead) == AirborneEaMode.C2Attack;
            if (!c2Lead && !multiThreatDeconflict && ewWingCount >= 1 && leadBand == JammerFocusBand.Auto)
                leadBand = JammerFocusBand.AirSearch;

            leadSt.Role = ShotCallerRole.FlightLead;
            leadSt.AssignedBand = leadBand;
            leadSt.BacklobeStatus = ShotCallerBacklobeStatus.NotApplicable;
            leadSt.TargetName = primaryTarget != null ? (ContactLabel(lead, primaryTarget)) : "Sector";

            if (!c2Lead && !multiThreatDeconflict && ewWingCount >= 1)
            {
                leadSt.StatusNote = FormatBandSplitNote(leadBand);
                ApplyBandSplit(lead, leadBand, airLead: true);
            }
            else
            {
                leadSt.StatusNote = "Lead Corridor";
            }

            bool inboundMissiles = HasInboundRfMissiles(lead);
            int wingSlot = 1;
            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase wing = members[i];
                if (wing == lead)
                    continue;

                SensorSystemECM wingEcm = FindPrimaryOffensiveEcm(wing);
                if (wingEcm == null)
                    continue;

                ShotCallerUnitState wSt = GetOrCreateUnitState(wing);
                if (wSt.IsManualOverride)
                {
                    wSt.Role = ShotCallerRole.ManualOverride;
                    wSt.StatusNote = wSt.EmconHold ? "EMCON" : "MANUAL";
                    wingSlot++;
                    continue;
                }

                if (CarrierLaunchStandby.IsSilent(wingEcm) || wing.Emcon.Value)
                {
                    wSt.ClearAssignment("EMCON");
                    wingSlot++;
                    continue;
                }

                if (Compat.DcmEwBridge.ShouldYieldJamControl(wing, count: true))
                {
                    wSt.ClearAssignment("DCM");
                    wingSlot++;
                    continue;
                }

                // Multi-threat deconfliction for BOTH legacy EW (EA-6B, Tu-16P) and modern MultiBeamAESA (EA-18G)
                ObjectBase secondaryThreat = multiThreatDeconflict
                    ? PickUncoveredThreat(wing, _scratchThreats, _scratchCovered, wingEcm._ecm._ep._maxRange)
                    : null;

                if (secondaryThreat != null)
                {
                    _scratchCovered.Add(secondaryThreat);
                    EngageConsortJammer(wing, wingEcm, secondaryThreat, false, default);
                    wSt.IsManagedJamming = true;
                    wSt.Role = ShotCallerRole.FlankCover;
                    wSt.AssignedBand = JammerFocusBand.Auto;
                    wSt.StatusNote = "Deconflicted Threat";
                    wSt.TargetName = ContactLabel(lead, secondaryThreat);
                }
                else
                {
                    if (primaryTarget != null && !InRange(wing, wingEcm, primaryTarget))
                    {
                        StopManagedWing(wing, wSt);
                        wSt.ClearAssignment("Out of range");
                        wingSlot++;
                        continue;
                    }
                    JammerFocusBand wingBand = RacetrackAndShotCallerMath.SelectSingleThreatBandSplit(wingSlot, inboundMissiles, leadBand);
                    EngageConsortJammer(wing, wingEcm, primaryTarget, primaryUseGeo, primaryGeo);
                    bool c2Wing = EwUnitStateManager.GetEffectiveEaMode(wing) == AirborneEaMode.C2Attack;
                    if (!c2Wing) ApplyBandSplit(wing, wingBand);
                    wSt.IsManagedJamming = true;
                    wSt.Role = c2Wing ? ShotCallerRole.FlankCover : ShotCallerRole.BandSplitStack;
                    wSt.AssignedBand = c2Wing ? JammerFocusBand.Auto : wingBand;
                    wSt.StatusNote = c2Wing ? "C2 Attack" : FormatBandSplitNote(wingBand);
                    wSt.TargetName = primaryTarget != null ? (ContactLabel(lead, primaryTarget)) : "Sector";
                }

                wingSlot++;
            }
        }

        private static void EvaluateShipTaskGroup(
            List<ObjectBase> members,
            float missionTime,
            ref bool anyPlayerTightEmi,
            ref string firstEmiSummary,
            ref int firstEmiShipId,
            ref float worstEmiLossPct)
        {
            ObjectBase lead = FindGroupLead(members);
            if (lead == null)
                return;

            // Detect ANY active ship noise jammer (Offensive, Universal, OR active Vanilla SSJ like AN/SLQ-32 / Gurzuf)
            ObjectBase activeJamShip = null;
            SensorSystemECM activeJamEcm = null;
            bool anyOffensiveJamming = false;
            bool anySsjActive = false;

            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase ship = members[i];
                SensorSystemECM offEcm = FindPrimaryOffensiveEcm(ship);
                if (EwUnitStateManager.IsJammerRadiatingNoise(offEcm) && !EwReceiverModel.InPause(offEcm) && (offEcm.Jams.Value || offEcm._associatedTarget != null || offEcm._geoPositionTargeted))
                {
                    activeJamShip = ship;
                    activeJamEcm = offEcm;
                    anyOffensiveJamming = true;
                    break;
                }
            }

            if (!anyOffensiveJamming)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    ObjectBase ship = members[i];
                    SensorSystemECM ssj = FindRadiatingJammer(ship);
                    if (ssj != null)
                    {
                        activeJamShip = ship;
                        activeJamEcm = ssj;
                        anySsjActive = true;
                        break;
                    }
                }
            }

            // Also check Weapons Free auto-engagement for Workshop Offensive/Universal jammer ships
            CollectPrioritizedThreats(lead, _scratchThreats);
            bool anyWeaponsFreeTrigger = !anyOffensiveJamming && !anySsjActive && _scratchThreats.Count > 0;
            bool canAutoAssign = false;
            if (anyWeaponsFreeTrigger)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (!CanAutoAssign(members[i], _scratchThreats[0])) continue;
                    canAutoAssign = true;
                    break;
                }
            }

            if (!anyOffensiveJamming && !anySsjActive && !canAutoAssign)
            {
                for (int i = 0; i < members.Count; i++)
                {
                    if (_units.TryGetValue(members[i].UniqueID, out ShotCallerUnitState ust) && !ust.IsManualOverride)
                    {
                        ust.ClearAssignment("Standby");
                    }
                }
                return;
            }

            Vector3 threatDir = GetGroupThreatDir(lead);
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < members.Count; i++)
                centroid += members[i].transform.position;
            centroid /= members.Count;

            float maxGroupDistNm = 0f;
            int outerMostIdx = 0;
            float maxProjForward = float.MinValue;
            for (int i = 0; i < members.Count; i++)
            {
                Vector3 rel = members[i].transform.position - centroid;
                float dNm = Mathf.Sqrt(rel.x * rel.x + rel.z * rel.z) * RacetrackAndShotCallerMath.UnityToNmi;
                if (dNm > maxGroupDistNm)
                    maxGroupDistNm = dNm;
                float proj = rel.x * threatDir.x + rel.z * threatDir.z;
                if (proj > maxProjForward)
                {
                    maxProjForward = proj;
                    outerMostIdx = i;
                }
            }

            int bestPicketIdx = -1;
            float bestPicketScore = float.MinValue;

            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase ship = members[i];
                SensorSystemECM ecm = FindAnyShipNoiseJammer(ship);
                if (ecm == null || ship.Emcon.Value || HasUnitManualOverride(ship) ||
                    (canAutoAssign ? !CanAutoAssign(ship, _scratchThreats[0]) : FindRadiatingJammer(ship) == null))
                    continue;

                Vector3 rel = ship.transform.position - centroid;
                float shipDistNm = Mathf.Sqrt(rel.x * rel.x + rel.z * rel.z) * RacetrackAndShotCallerMath.UnityToNmi;
                float projForwardNm = (rel.x * threatDir.x + rel.z * threatDir.z) * RacetrackAndShotCallerMath.UnityToNmi;
                float minSiblingNm = ComputeMinSiblingDistNm(ship, members);
                bool hasThreatInCone = DoesForwardConeCrossConsort(ship, threatDir, members);

                GetConsortActiveRadarBands(ship, members, out bool consortS, out bool consortX);
                bool canX = JammerSupportsBand(ecm, Globals.Frequency.X_Band) || JammerSupportsBand(ecm, Globals.Frequency.Ku_Band);
                bool canS = JammerSupportsBand(ecm, Globals.Frequency.S_Band) || JammerSupportsBand(ecm, Globals.Frequency.L_Band);

                RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(
                    shipDistNm,
                    maxGroupDistNm,
                    i == outerMostIdx,
                    minSiblingNm,
                    hasThreatInCone,
                    consortS,
                    consortX,
                    canS,
                    canX,
                    out _,
                    out _,
                    out _,
                    out float penalty);

                float score = projForwardNm * 10f + minSiblingNm * 4f - penalty;
                if (score > bestPicketScore)
                {
                    bestPicketScore = score;
                    bestPicketIdx = i;
                }
            }

            // If Weapons Free triggered, activate the chosen outer picket ship against the top threat
            if (canAutoAssign && bestPicketIdx >= 0)
            {
                ObjectBase chosen = members[bestPicketIdx];
                SensorSystemECM chosenOff = FindPrimaryOffensiveEcm(chosen);
                if (chosenOff != null)
                {
                    EngageConsortJammer(chosen, chosenOff, _scratchThreats[0], false, default);
                    activeJamShip = chosen;
                    activeJamEcm = chosenOff;
                    anyOffensiveJamming = true;
                }
            }

            // Evaluate REAL friendly co-band EMI across every consort in the task group
            float groupMaxRealEmiLoss = 0f;
            ObjectBase worstVictimShip = null;
            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase ship = members[i];
                if (EwUnitStateManager.EvaluateLiveFriendlyEmi(ship, out _, out _, out _, out _, out float lossPct))
                {
                    if (lossPct > groupMaxRealEmiLoss)
                    {
                        groupMaxRealEmiLoss = lossPct;
                        worstVictimShip = ship;
                    }
                }
            }

            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase ship = members[i];
                ShotCallerUnitState st = GetOrCreateUnitState(ship);
                if (st.IsManualOverride)
                {
                    st.Role = ShotCallerRole.ManualOverride;
                    st.StatusNote = st.EmconHold ? "EMCON" : "MANUAL";
                    continue;
                }

                SensorSystemECM ecm = FindAnyShipNoiseJammer(ship);
                bool shipIsJamming = FindRadiatingJammer(ship) != null;
                st.TargetName = string.Empty;
                st.AssignedBand = JammerFocusBand.Auto;

                if (ecm == null)
                {
                    st.Role = ShotCallerRole.CloseEscort;
                    st.BacklobeStatus = groupMaxRealEmiLoss >= 5f ? ShotCallerBacklobeStatus.TightFormationWarning : ShotCallerBacklobeStatus.Clear;
                    st.EstimatedEmiPenaltyPct = groupMaxRealEmiLoss;
                    st.StatusNote = groupMaxRealEmiLoss >= 5f ? "EMI Affected (Radar Guard)" : "Radar Guard";
                    continue;
                }

                Vector3 rel = ship.transform.position - centroid;
                float shipDistNm = Mathf.Sqrt(rel.x * rel.x + rel.z * rel.z) * RacetrackAndShotCallerMath.UnityToNmi;
                float minSiblingNm = ComputeMinSiblingDistNm(ship, members);
                bool hasThreatInCone = DoesForwardConeCrossConsort(ship, threatDir, members);
                GetConsortActiveRadarBands(ship, members, out bool consortS, out bool consortX);
                bool canX = JammerSupportsBand(ecm, Globals.Frequency.X_Band) || JammerSupportsBand(ecm, Globals.Frequency.Ku_Band);
                bool canS = JammerSupportsBand(ecm, Globals.Frequency.S_Band) || JammerSupportsBand(ecm, Globals.Frequency.L_Band);

                RacetrackAndShotCallerMath.EvaluateShipShotCallerAssignment(
                    shipDistNm,
                    maxGroupDistNm,
                    i == outerMostIdx,
                    minSiblingNm,
                    hasThreatInCone,
                    consortS,
                    consortX,
                    canS,
                    canX,
                    out _,
                    out JammerFocusBand recBand,
                    out ShotCallerBacklobeStatus blStatus,
                    out _);

                if (i == bestPicketIdx)
                {
                    st.Role = ShotCallerRole.OuterPicket;
                    st.AssignedBand = recBand;
                    st.TargetName = activeJamShip == ship && activeJamEcm?._associatedTarget != null
                        ? (ContactLabel(ship, activeJamEcm._associatedTarget))
                        : (anySsjActive ? "SSJ Active" : string.Empty);

                    // Apply true Focused Band (Spot) mitigation whenever backlobe band-split is requested
                    if (shipIsJamming && EwConfig.EnableShipBacklobeEmiMitigation && recBand != JammerFocusBand.Auto)
                    {
                        ApplyBandSplit(ship, recBand);
                    }

                    // Re-evaluate whether tight formation EMI is genuinely affecting consorts:
                    // Fire tight-formation EMI warning only when real consort EMI >= 5% OR an Offensive/Universal ship jammer is tightly packed (<1.5 nm).
                    bool realTightEmi = shipIsJamming &&
                        (groupMaxRealEmiLoss >= 5f || (anyOffensiveJamming && blStatus == ShotCallerBacklobeStatus.TightFormationWarning));
                    float displayLossPct = groupMaxRealEmiLoss >= 1f ? groupMaxRealEmiLoss : 0f;

                    st.BacklobeStatus = realTightEmi
                        ? ShotCallerBacklobeStatus.TightFormationWarning
                        : (recBand != JammerFocusBand.Auto ? ShotCallerBacklobeStatus.BacklobeSafe : ShotCallerBacklobeStatus.Clear);
                    st.EstimatedEmiPenaltyPct = displayLossPct;

                    if (realTightEmi)
                    {
                        st.StatusNote = displayLossPct >= 1f
                            ? FormatTightEmiNote(displayLossPct)
                            : "Tight Form EMI (<1.5nm)";
                    }
                    else
                    {
                        st.StatusNote = FormatOuterPicketNote(recBand);
                    }

                    if (realTightEmi && ship._taskforce == Globals._playerTaskforce)
                    {
                        anyPlayerTightEmi = true;
                        ObjectBase focusUnit = worstVictimShip ?? ship;
                        if (displayLossPct >= worstEmiLossPct)
                        {
                            worstEmiLossPct = displayLossPct;
                            firstEmiShipId = focusUnit.UniqueID;
                            firstEmiSummary = displayLossPct >= 1f
                                ? $"{ship.DisplayNameShort} jamming causes -{displayLossPct:0}% consort radar EMI — spread ships >1.5 nm"
                                : $"{ship.DisplayNameShort} jamming in tight formation (<1.5 nm) — spread ships >1.5 nm";
                        }

                        if (EwConfig.EnableOutOfPanelEmiWarnings)
                        {
                            TriggerOutOfPanelEmiAlert(ship, displayLossPct, missionTime);
                        }
                    }
                }
                else
                {
                    st.Role = ShotCallerRole.CloseEscort;
                    st.AssignedBand = recBand;
                    if (EwConfig.EnableShipBacklobeEmiMitigation && recBand != JammerFocusBand.Auto && shipIsJamming)
                    {
                        ApplyBandSplit(ship, recBand);
                    }
                    st.BacklobeStatus = groupMaxRealEmiLoss >= 5f
                        ? ShotCallerBacklobeStatus.TightFormationWarning
                        : ShotCallerBacklobeStatus.BacklobeSafe;
                    st.EstimatedEmiPenaltyPct = groupMaxRealEmiLoss;
                    st.StatusNote = groupMaxRealEmiLoss >= 5f
                        ? FormatConsortEmiNote(groupMaxRealEmiLoss)
                        : "Rear Guard (Clear)";
                }
            }
        }

        internal static bool ControlsBand(ObjectBase unit) =>
            EwConfig.EnableCooperativeShotCaller && unit.Formation != null &&
            _units.TryGetValue(unit.UniqueID, out var st) && !st.IsManualOverride &&
            st.BandGroup == GetGroupKey(unit) && EwCoordinationRules.RecentOrder(_lastTickTime, st.BandOrderTime) &&
            _groups.TryGetValue(st.BandGroup, out var group) &&
            group.CoordinationEnabled;

        private static void ApplyBandSplit(ObjectBase unit, JammerFocusBand band, bool airLead = false)
        {
            if (unit == null || EwUnitStateManager.GetEffectiveEaMode(unit) == AirborneEaMode.C2Attack)
                return;

            if (!airLead)
            {
                var state = GetOrCreateUnitState(unit);
                state.BandOrderTime = _lastTickTime;
                state.BandGroup = GetGroupKey(unit);
            }
            if (EwAutoCrewManager.HoldBandOrder(unit, airLead)) return;

            if (EwUnitStateManager.GetEffectiveJammerFocusBand(unit) != band)
                EwUnitStateManager.SetPerUnitJammerFocusBand(unit, band);

            if (band != JammerFocusBand.Auto && EwUnitStateManager.GetEffectiveJammerMode(unit) != JammerEnergyMode.Spot)
                EwUnitStateManager.SetPerUnitJammerOverride(unit, JammerEnergyMode.Spot);
        }

        private static void TriggerOutOfPanelEmiAlert(ObjectBase ship, float realLossPct, float missionTime)
        {
            int uid = ship.UniqueID;
            if (!_lastToastWarnTime.TryGetValue(uid, out float lastToast) || missionTime - lastToast >= 45f)
            {
                _lastToastWarnTime[uid] = missionTime;
                string msg = realLossPct >= 1f
                    ? $"Tight Formation EMI: {ship.DisplayNameShort} jamming degrading consort radar (-{realLossPct:0}%) — spread ships >1.5 nm"
                    : $"Tight Formation EMI: {ship.DisplayNameShort} jamming within 1.5 nm of consorts — spread ships >1.5 nm";
                Globals._mainGameViewModel?.RaiseAlert(ship, msg);
            }

            if (!_lastVoiceWarnTime.TryGetValue(uid, out float lastVoice) || missionTime - lastVoice >= 90f)
            {
                _lastVoiceWarnTime[uid] = missionTime;
                try
                {
                    Singleton<VoiceMessage>.Instance?.PlayVoiceSequence("BeingJammed", ship, -1);
                }
                catch
                {
                    // Graceful fallback if voice clip is unavailable
                }
            }
        }

        private static void EngageConsortJammer(ObjectBase unit, SensorSystemECM primaryEcm, ObjectBase target, bool useGeo, GeoPosition geo)
        {
            if (unit == null || primaryEcm == null || unit._obp == null || unit.Emcon.Value ||
                HasUnitManualOverride(unit) || Compat.DcmEwBridge.ShouldYieldJamControl(unit, count: true) ||
                ((target == null || target.IsDestroyed) && !useGeo))
                return;

            var ecms = unit._obp._ecmSystems;
            IsShotCallerInternalOrder = true;
            try
            {
                int count = ecms != null ? ecms.Count : 0;
                for (int i = 0; i < count; i++)
                {
                    SensorSystemECM ecm = ecms[i];
                    if (ecm == null || ecm.IsDestroyed || ecm.Inoperable.Value || ecm._ecm?._ep == null)
                        continue;

                    ECMParameters.ECMType t = ecm._ecm._ep._type;
                    if (t != ECMParameters.ECMType.Offensive && t != ECMParameters.ECMType.Universal)
                        continue;

                    if (!ecm.IsOn.Value)
                        ecm.IsOn.Value = true;

                    if (target != null && !target.IsDestroyed)
                    {
                        if (ecm._associatedTarget != null && ecm._associatedTarget != target)
                            ecm._associatedTarget._ECMSystemsTryingToJamMe?.Remove(ecm);

                        ecm._associatedTarget = target;
                        ecm._geoPositionTargeted = false;
                        if (target._ECMSystemsTryingToJamMe != null && !target._ECMSystemsTryingToJamMe.Contains(ecm))
                            target._ECMSystemsTryingToJamMe.Add(ecm);
                        ecm.Jams.Value = true;
                    }
                    else if (useGeo)
                    {
                        if (ecm._associatedTarget != null)
                            ecm._associatedTarget._ECMSystemsTryingToJamMe?.Remove(ecm);

                        ecm._associatedTarget = null;
                        ecm._associatedTargetPosition = geo;
                        ecm._geoPositionTargeted = true;
                        ecm.Jams.Value = true;
                    }
                }
            }
            finally
            {
                IsShotCallerInternalOrder = false;
            }
        }

        private static ShotCallerUnitState GetOrCreateUnitState(ObjectBase unit)
        {
            if (!_units.TryGetValue(unit.UniqueID, out ShotCallerUnitState st))
            {
                st = new ShotCallerUnitState { UnitId = unit.UniqueID };
                _units[unit.UniqueID] = st;
            }
            return st;
        }

        private static int GetGroupKey(ObjectBase unit)
        {
            if (unit?.Formation == null)
                return 0;
            int h = unit.Formation.GetHashCode() & 0x7FFFFFFF;
            return h == 0 ? -1 : -h;
        }

        private static void CollectAnyGroupMembers(ObjectBase unit, List<ObjectBase> into)
        {
            into.Clear();
            if (unit?.Formation?.Stations == null)
                return;

            var stations = unit.Formation.Stations;
            for (int i = 0; i < stations.Count; i++)
            {
                Station s = stations[i];
                if (s?.UnitObject != null && !s.UnitObject.IsDestroyed && s.UnitObject.Formation == unit.Formation &&
                    s.UnitObject._taskforce == unit._taskforce && (unit is Aircraft ? s.UnitObject is Aircraft : s.UnitObject is Vessel))
                {
                    if (s.UnitObject is Aircraft ac && !ac._isInFlight)
                        continue;
                    into.Add(s.UnitObject);
                }
            }
        }

        private static ObjectBase FindGroupLead(List<ObjectBase> members)
        {
            if (members.Count == 0)
                return null;

            ObjectBase first = members[0];
            if (first.Formation?.LeaderStation?.UnitObject != null && !first.Formation.LeaderStation.UnitObject.IsDestroyed)
            {
                ObjectBase l = first.Formation.LeaderStation.UnitObject;
                if (members.Contains(l))
                    return l;
            }
            return first;
        }

        private static SensorSystemECM FindPrimaryOffensiveEcm(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null)
                return null;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && !e.IsDestroyed && !e.Inoperable.Value && e._ecm?._ep != null)
                {
                    var t = e._ecm._ep._type;
                    if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                        return e;
                }
            }
            return null;
        }

        private static SensorSystemECM FindRadiatingJammer(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null)
                return null;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (EwUnitStateManager.IsJammerRadiatingNoise(e) && !EwReceiverModel.InPause(e))
                    return e;
            }
            return null;
        }

        private static SensorSystemECM FindAnyShipNoiseJammer(ObjectBase unit)
        {
            SensorSystemECM off = FindPrimaryOffensiveEcm(unit);
            if (off != null)
                return off;

            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null)
                return null;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && !e.IsDestroyed && !e.Inoperable.Value && e._ecm?._ep != null && e._ecm._ep.CanNoiseJam)
                    return e;
            }
            return null;
        }

        internal static string ContactLabel(ObjectBase observer, ObjectBase target)
        {
            var tracks = observer._taskforce?.PlottingTable?.LocalVehicles;
            return tracks != null && tracks.TryGetValue(target, out var track) && track?.Identified?.Value == true
                ? target.DisplayNameShort ?? "Contact" : "Unidentified contact";
        }

        internal static bool TryTrackPosition(ObjectBase observer, ObjectBase target, out Vector3 position)
        {
            position = default;
            var tracks = observer?._taskforce?.PlottingTable?.LocalVehicles;
            if (target == null || tracks == null || !tracks.TryGetValue(target, out var track) ||
                track == null || !track.HasLiveTrack || track.KnownUnityPosition is not Vector3 known) return false;
            position = known;
            if (track.Altitude.HasValue) position.y = track.Altitude.Value.Value.Estimate;
            return true;
        }

        private static bool InRange(ObjectBase unit, SensorSystemECM ecm, ObjectBase target) =>
            TryTrackPosition(unit, target, out var position) &&
            EwCoordinationRules.InRange((unit.transform.position - position).sqrMagnitude, ecm._ecm._ep._maxRange);

        private static bool CanAutoAssign(ObjectBase ship, ObjectBase target)
        {
            if (Compat.DcmEwBridge.ShouldYieldJamControl(ship, count: true))
                return false;
            var pod = FindPrimaryOffensiveEcm(ship);
            return pod != null && EwCoordinationRules.CanAssign(ship._weaponStatus == ObjectBase.WeaponStatus.Free,
                ship.Emcon.Value || CarrierLaunchStandby.IsSilent(pod), HasUnitManualOverride(ship), InRange(ship, pod, target));
        }

        private static void CollectPrioritizedThreats(ObjectBase origin, List<ObjectBase> into)
        {
            into.Clear();
            var vehicles = origin?._taskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return;

            // Pass 1: Hostile surface warships and land SAM sites (highest EW priority)
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase c = kv.Key;
                if (c != null && !c.IsDestroyed && c._taskforce != origin._taskforce &&
                    kv.Value != null && kv.Value.HasLiveTrack && kv.Value.CurrentRelationship() == RelationsState.Hostile && !c.isSubmerged() &&
                    (c is Vessel || c is LandUnit))
                {
                    into.Add(c);
                }
            }

            // Pass 2: Hostile airborne threats if no surface threats exist
            if (into.Count == 0)
            {
                foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
                {
                    ObjectBase c = kv.Key;
                    if (c != null && !c.IsDestroyed && c._taskforce != origin._taskforce &&
                        kv.Value != null && kv.Value.HasLiveTrack && kv.Value.CurrentRelationship() == RelationsState.Hostile && !c.isSubmerged() && c is Aircraft)
                    {
                        into.Add(c);
                    }
                }
            }

            // Simple in-place insertion sort by distance from origin (zero allocation)
            Vector3 oPos = origin.transform.position;
            for (int i = 1; i < into.Count; i++)
            {
                ObjectBase cur = into[i];
                if (!TryTrackPosition(origin, cur, out var observed)) continue;
                float curSq = (observed - oPos).sqrMagnitude;
                int j = i - 1;
                while (j >= 0 && TryTrackPosition(origin, into[j], out var prev) && (prev - oPos).sqrMagnitude > curSq)
                {
                    into[j + 1] = into[j];
                    j--;
                }
                into[j + 1] = cur;
            }
        }

        private static ObjectBase PickUncoveredThreat(
            ObjectBase wing,
            List<ObjectBase> threats,
            List<ObjectBase> covered,
            float maxRangeUnity)
        {
            Vector3 wPos = wing.transform.position;

            // Prefer uncovered threat separated by >= 15 deg bearing from already-covered threats
            for (int i = 0; i < threats.Count; i++)
            {
                ObjectBase cand = threats[i];
                if (covered.Contains(cand))
                    continue;

                if (!TryTrackPosition(wing, cand, out var observed)) continue;
                Vector3 dCand = observed - wPos;
                if (!EwCoordinationRules.InRange(dCand.sqrMagnitude, maxRangeUnity)) continue;
                dCand.y = 0f;
                if (dCand.sqrMagnitude < 0.01f)
                    continue;

                Vector3 dirCand = dCand.normalized;
                bool separated = true;
                for (int c = 0; c < covered.Count; c++)
                {
                    if (!TryTrackPosition(wing, covered[c], out var prior)) continue;
                    Vector3 dCov = prior - wPos;
                    dCov.y = 0f;
                    if (dCov.sqrMagnitude < 0.01f)
                        continue;
                    float dot = Vector3.Dot(dirCand, dCov.normalized);
                    if (dot > 0.9659f) // cos(15 deg)
                    {
                        separated = false;
                        break;
                    }
                }

                if (separated)
                    return cand;
            }

            return null;
        }

        private static Vector3 GetGroupThreatDir(ObjectBase lead)
        {
            var vehicles = lead?._taskforce?.PlottingTable?.LocalVehicles;
            if (vehicles != null)
            {
                float bestSq = float.MaxValue;
                Vector3 bestDir = Vector3.zero;
                Vector3 lPos = lead.transform.position;
                foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
                {
                    ObjectBase c = kv.Key;
                    if (c == null || c.IsDestroyed || c._taskforce == lead._taskforce || kv.Value == null || !kv.Value.HasLiveTrack ||
                        kv.Value.CurrentRelationship() != RelationsState.Hostile)
                        continue;

                    if (!TryTrackPosition(lead, c, out var observed)) continue;
                    Vector3 d = observed - lPos;
                    d.y = 0f;
                    float sq = d.sqrMagnitude;
                    if (sq > 1e-4f && sq < bestSq)
                    {
                        bestSq = sq;
                        bestDir = d.normalized;
                    }
                }
                if (bestSq < float.MaxValue)
                    return bestDir;
            }

            float rad = lead.getHeading() * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private static float ComputeMinSiblingDistNm(ObjectBase ship, List<ObjectBase> members)
        {
            float minNm = 999f;
            Vector3 p = ship.transform.position;
            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase other = members[i];
                if (other == null || other == ship || other.IsDestroyed)
                    continue;

                float dNm = Vector3.Distance(p, other.transform.position) * RacetrackAndShotCallerMath.UnityToNmi;
                if (dNm < minNm)
                    minNm = dNm;
            }
            return minNm;
        }

        private static bool HasInboundRfMissiles(ObjectBase unit)
        {
            var all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null || unit == null)
                return false;

            for (int i = 0; i < all.Count; i++)
            {
                if (all[i] is Missile m &&
                    !m.IsDestroyed &&
                    m._taskforce != unit._taskforce &&
                    m.CurrentIntendedTargetObject == unit &&
                    EwTerminalState.IsStrictRfMissile(m) &&
                    !EwTerminalState.IsAntiRadiationOrDualModeArm(m._ap))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool DoesForwardConeCrossConsort(ObjectBase ship, Vector3 aimDir, List<ObjectBase> members)
        {
            Vector3 p = ship.transform.position;
            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase other = members[i];
                if (other == null || other == ship || other.IsDestroyed)
                    continue;

                Vector3 d = other.transform.position - p;
                d.y = 0f;
                float dist = d.magnitude;
                if (dist < 0.01f)
                    continue;
                float dot = (d.x * aimDir.x + d.z * aimDir.z) / dist;
                if (dot > 0.866f && dist * RacetrackAndShotCallerMath.UnityToNmi < 8.0f)
                    return true;
            }
            return false;
        }

        private static void GetConsortActiveRadarBands(ObjectBase self, List<ObjectBase> members, out bool hasS, out bool hasX)
        {
            hasS = false;
            hasX = false;
            for (int i = 0; i < members.Count; i++)
            {
                ObjectBase other = members[i];
                if (other == null || other == self || other.IsDestroyed)
                    continue;

                CheckRadarListBands(other._obp?._searchRadarSystems, ref hasS, ref hasX);
                CheckRadarListBands(other._obp?._targetingRadarSystems, ref hasS, ref hasX);
            }
        }

        private static void CheckRadarListBands(List<SensorSystemRadar> radars, ref bool hasS, ref bool hasX)
        {
            if (radars == null)
                return;

            for (int r = 0; r < radars.Count; r++)
            {
                SensorSystemRadar sr = radars[r];
                if (sr == null || !EwUnitStateManager.IsSensorEffectivelyOn(sr) || sr._radar?._rp == null)
                    continue;

                var f = sr._radar._rp._frequency;
                if (f == Globals.Frequency.S_Band || f == Globals.Frequency.L_Band || f == Globals.Frequency.UHF_Band)
                    hasS = true;
                else if (f == Globals.Frequency.X_Band || f == Globals.Frequency.C_Band || f == Globals.Frequency.Ku_Band)
                    hasX = true;
            }
        }

        private static bool JammerSupportsBand(SensorSystemECM ecm, Globals.Frequency freq)
        {
            var freqs = ecm?._ecm?._ep?._frequencies;
            return freqs != null && freqs.Contains(freq);
        }

        private static string FormatBandSplitNote(JammerFocusBand band) => band switch
        {
            JammerFocusBand.AirSearch => "Split: Search (S/L)",
            JammerFocusBand.FireControl => "Split: FCR (X/Ku)",
            JammerFocusBand.MissileSeekers => "Split: Seeker",
            _ => "Split: Auto"
        };

        private static string FormatOuterPicketNote(JammerFocusBand band) => band switch
        {
            JammerFocusBand.AirSearch => "Outer Picket · Search",
            JammerFocusBand.FireControl => "Outer Picket · FCR (X/Ku)",
            JammerFocusBand.MissileSeekers => "Outer Picket · Seeker",
            _ => "Outer Picket · Clear"
        };

        private static string FormatTightEmiNote(float lossPct)
        {
            if (lossPct >= 40f) return "Tight Form EMI (Severe)";
            if (lossPct >= 15f) return "Tight Form EMI (Moderate)";
            return "Tight Form EMI (Minor)";
        }

        private static string FormatConsortEmiNote(float lossPct)
        {
            if (lossPct >= 40f) return "Rear Guard (EMI Severe)";
            if (lossPct >= 15f) return "Rear Guard (EMI Moderate)";
            return "Rear Guard (EMI Minor)";
        }
    }
}
