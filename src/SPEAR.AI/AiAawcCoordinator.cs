#nullable disable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using DynamicEwMod.State;
using SeaPower;
using SPEAR.Ai.Doctrine;
using SPEAR.CEC;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai
{
    /// <summary>
    /// Cached, zero-GC Area-AAW Coordinator (AAWC) and taskforce FEZ/MEZ active zone snapshot.
    /// Refreshed every 0.75 s keyed on GameTime.missionElapsedTime.
    /// - One AAWC per Formation under Auto (standalone Tier 4-5 vessels join nearest linked
    ///   formation AAWC within 40 nm, or operate autonomously beyond 40 nm).
    /// - Unit-tab Off opts that ship out; specific ship selection designates that AAWC.
    /// - 6 s C2 handover window when an active AAWC dies, drops below Tier 4, or is C2-isolated.
    /// - Capacity-aware primary + secondary soft target allocation from the AAWC's plotting table.
    /// - Self-defense / leaker override always exempts close-in threats and unavailable primaries.
    /// </summary>
    internal static class AiAawcCoordinator
    {
        private const float UnityPerNmi = 27.559496f;
        private const float KnotsToUnityPerSec = 0.0076554087f;
        private const float NominalSamSpeedKnots = 1500f;

        internal struct TrackAssignment
        {
            public int TargetId;
            public int PrimaryShooterId;
            public int SecondaryShooterId;
            public ObjectBase PrimaryShooter;
            public ObjectBase SecondaryShooter;
        }

        internal struct ActiveMezZone
        {
            public Vector3 AnchorPos;
            public float EffectiveRadiusNm;
            public FezMezMode Mode;
            public UnitFormation Formation;
            public int StandaloneShipId;
        }

        private sealed class GroupPlan
        {
            public UnitFormation Formation;
            public int StandaloneOwnerId;
            public int ActiveAawcId;
            public ObjectBase ActiveAawc;
            public double HandoverStartTime = -1.0;
            public bool InHandover;
            public readonly List<Vessel> Members = new List<Vessel>(16);
            public readonly Dictionary<int, int> AssignedLoad = new Dictionary<int, int>(16);
            public readonly Dictionary<int, TrackAssignment> Assignments = new Dictionary<int, TrackAssignment>(64);

            public void ClearForRefresh()
            {
                Members.Clear();
                AssignedLoad.Clear();
                Assignments.Clear();
            }
        }

        private sealed class TaskforceCache
        {
            public double LastRefreshTime = -1.0;
            public readonly List<GroupPlan> Groups = new List<GroupPlan>(8);
            public readonly List<ActiveMezZone> ActiveMezZones = new List<ActiveMezZone>(12);
            public readonly Dictionary<int, GroupPlan> MemberToGroup = new Dictionary<int, GroupPlan>(32);
            public readonly List<Vessel> StandaloneEligible = new List<Vessel>(12);
            public readonly List<ObjectBase> TrackScratch = new List<ObjectBase>(64);
            public readonly List<UnitFormation> SeenFormations = new List<UnitFormation>(8);
        }

        private static readonly Dictionary<Taskforce, TaskforceCache> Caches = new Dictionary<Taskforce, TaskforceCache>(4);
        private static readonly List<GroupPlan> GroupPool = new List<GroupPlan>(16);
        private static readonly List<Taskforce> RemoveTfScratch = new List<Taskforce>(4);
        private static double _lastGlobalTime = -1.0;

        internal static void Reset()
        {
            Caches.Clear();
            GroupPool.Clear();
            RemoveTfScratch.Clear();
            _lastGlobalTime = -1.0;
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        private static TaskforceCache EnsureRefreshed(Taskforce tf)
        {
            if (tf == null || tf._taskforceUnits == null)
                return null;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            if (!Caches.TryGetValue(tf, out TaskforceCache cache))
            {
                cache = new TaskforceCache();
                Caches[tf] = cache;
            }

            if (cache.LastRefreshTime >= 0.0 && now - cache.LastRefreshTime < AiAwsMath.AawcRefreshIntervalSec)
                return cache;

            cache.LastRefreshTime = now;
            RefreshTaskforce(tf, cache, now);
            return cache;
        }

        internal static bool ShouldYieldToAawc(ObjectBase unit, ObjectBase target)
        {
            if (unit is not Vessel vessel || vessel.IsDestroyed || target == null || !target.isAirTarget())
                return false;

            Taskforce tf = vessel._taskforce;
            if (tf == null)
                return false;

            // Opted out explicitly on Unit tab.
            AwsDoctrineSnapshot unitDoc = SpearAwsDoctrineManager.Resolve(vessel);
            if (unitDoc.IsCoordinatorOverrideSet &&
                string.Equals(unitDoc.CoordinatorSetting, AiAwsMath.CoordinatorOffValue, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // Only Tier 4-5 non-C2-isolated ships participate in AAWC delegation.
            if (!IsVesselEligible(vessel))
                return false;

            TaskforceCache cache = EnsureRefreshed(tf);
            if (cache == null || !cache.MemberToGroup.TryGetValue(vessel.UniqueID, out GroupPlan plan))
                return false;

            if (plan.InHandover || plan.ActiveAawc == null || plan.ActiveAawc.IsDestroyed)
                return false;

            if (!plan.Assignments.TryGetValue(target.UniqueID, out TrackAssignment assignment))
                return false;

            bool isOwnAssigned = assignment.PrimaryShooterId == vessel.UniqueID ||
                                 assignment.SecondaryShooterId == vessel.UniqueID;
            if (isOwnAssigned)
                return false;

            // Self-defense / leaker override on own ship.
            bool isSelfDefense = EvaluateOwnSelfDefense(vessel, target);

            // Check if assigned primary is unavailable/destroyed/C2-isolated or has no free director channels.
            bool primaryUnavailable = !IsVesselEligible(assignment.PrimaryShooter) ||
                                      !HasAnyOperableFreeDirectorChannel(assignment.PrimaryShooter);

            return AiAwsMath.ShouldConsortYieldToAawc(
                hasActiveAawcAssignment: true,
                isOwnUnitAssigned: false,
                isWithinOwnSelfDefenseEnvelope: isSelfDefense,
                isAssignedShooterUnavailableOrFailed: primaryUnavailable);
        }

        internal static bool IsTargetInsideAnyActiveMezUnion(Taskforce friendlyTf, Vector3 targetPos)
        {
            if (friendlyTf == null)
                return false;

            TaskforceCache cache = EnsureRefreshed(friendlyTf);
            if (cache == null || cache.ActiveMezZones.Count == 0)
                return false;

            for (int i = 0; i < cache.ActiveMezZones.Count; i++)
            {
                ActiveMezZone z = cache.ActiveMezZones[i];
                if (z.EffectiveRadiusNm <= 0f)
                    continue;

                float dx = targetPos.x - z.AnchorPos.x;
                float dz = targetPos.z - z.AnchorPos.z;
                float distNm = Mathf.Sqrt(dx * dx + dz * dz) / UnityPerNmi;
                if (AiAwsMath.ShouldCapAvoidInsideMez(z.Mode, isManualOrder: false, isSelfDefense: false, distNm, z.EffectiveRadiusNm))
                    return true;
            }

            return false;
        }

        internal static bool TryGetMezAnchorAndConfig(
            ObjectBase ship,
            out Vector3 anchorPos,
            out int configuredRadiusNm,
            out FezMezMode mode)
        {
            anchorPos = ship != null ? ship.transform.position : Vector3.zero;
            AwsDoctrineSnapshot doc = SpearAwsDoctrineManager.Resolve(ship);
            configuredRadiusNm = doc.MezRadiusNm;
            mode = doc.FezMezMode;

            if (ship == null)
                return false;

            if (ship.Formation != null && ship.Formation.Stations != null && ship.Formation.Stations.Count > 0)
            {
                anchorPos = ComputeWeightedFormationCenter(ship.Formation);
            }
            return true;
        }

        internal static bool IsVesselEligible(ObjectBase unit)
        {
            if (unit is not Vessel v || v.IsDestroyed)
                return false;

            int tier = ReactionTime.DatalinkTier(v);
            bool c2Isolated = IsUnitC2Isolated(v);
            return tier >= 4 && !c2Isolated;
        }

        internal static bool IsUnitC2Isolated(ObjectBase unit)
        {
            if (unit == null)
                return false;

            return EwC2AttackManager.TryGetVictimState(unit, out var snap) &&
                   (snap.LocalPlotOnly || snap.NoDeconflict);
        }

        private static void RefreshTaskforce(Taskforce tf, TaskforceCache cache, double now)
        {
            // Keep existing handover/active state indexed temporarily by formation/owner ID.
            cache.SeenFormations.Clear();
            cache.MemberToGroup.Clear();
            cache.StandaloneEligible.Clear();
            cache.ActiveMezZones.Clear();

            ObservableCollection<ObjectBase> units = tf._taskforceUnits;

            // 1. Collect formations & standalone vessels; build active FEZ/MEZ union zones.
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is not Vessel v || v.IsDestroyed)
                    continue;

                UnitFormation fm = v.Formation;
                if (fm != null)
                {
                    if (!cache.SeenFormations.Contains(fm))
                        cache.SeenFormations.Add(fm);
                }
                else
                {
                    // Standalone ship MEZ zone (only when Split or Hold Outside MEZ is active).
                    AwsDoctrineSnapshot sDoc = SpearAwsDoctrineManager.Resolve(v);
                    if (sDoc.FezMezMode == FezMezMode.MezFezSplit || sDoc.FezMezMode == FezMezMode.HoldOutsideMez)
                    {
                        float samRangeNm = ComputeUnitMaxOperableWraSamRangeNm(v);
                        float effNm = AiAwsMath.ComputeEffectiveMezRadiusNm(sDoc.MezRadiusNm, samRangeNm);
                        if (effNm > 0f)
                        {
                            cache.ActiveMezZones.Add(new ActiveMezZone
                            {
                                AnchorPos = v.transform.position,
                                EffectiveRadiusNm = effNm,
                                Mode = sDoc.FezMezMode,
                                Formation = null,
                                StandaloneShipId = v.UniqueID
                            });
                        }
                    }

                    AwsDoctrineSnapshot unitDoc = SpearAwsDoctrineManager.Resolve(v);
                    bool optedOut = unitDoc.IsCoordinatorOverrideSet &&
                                    string.Equals(unitDoc.CoordinatorSetting, AiAwsMath.CoordinatorOffValue, StringComparison.OrdinalIgnoreCase);
                    if (!optedOut && IsVesselEligible(v))
                        cache.StandaloneEligible.Add(v);
                }
            }

            // Build formation MEZ zones.
            for (int f = 0; f < cache.SeenFormations.Count; f++)
            {
                UnitFormation fm = cache.SeenFormations[f];
                AwsDoctrineSnapshot fDoc = SpearAwsDoctrineManager.Resolve(fm);
                if (fDoc.FezMezMode != FezMezMode.MezFezSplit && fDoc.FezMezMode != FezMezMode.HoldOutsideMez)
                    continue;

                float maxSamNm = ComputeFormationMaxOperableWraSamRangeNm(fm);
                float effNm = AiAwsMath.ComputeEffectiveMezRadiusNm(fDoc.MezRadiusNm, maxSamNm);
                if (effNm > 0f)
                {
                    cache.ActiveMezZones.Add(new ActiveMezZone
                    {
                        AnchorPos = ComputeWeightedFormationCenter(fm),
                        EffectiveRadiusNm = effNm,
                        Mode = fDoc.FezMezMode,
                        Formation = fm,
                        StandaloneShipId = 0
                    });
                }
            }

            // 2. Prune dead formation groups back to pool.
            for (int g = cache.Groups.Count - 1; g >= 0; g--)
            {
                GroupPlan plan = cache.Groups[g];
                bool stillPresent = false;
                if (plan.Formation != null)
                {
                    stillPresent = cache.SeenFormations.Contains(plan.Formation);
                }
                else if (plan.StandaloneOwnerId != 0)
                {
                    for (int s = 0; s < cache.StandaloneEligible.Count; s++)
                    {
                        if (cache.StandaloneEligible[s].UniqueID == plan.StandaloneOwnerId)
                        {
                            stillPresent = true;
                            break;
                        }
                    }
                }

                if (!stillPresent)
                {
                    plan.ClearForRefresh();
                    plan.Formation = null;
                    plan.StandaloneOwnerId = 0;
                    plan.ActiveAawc = null;
                    plan.ActiveAawcId = 0;
                    plan.HandoverStartTime = -1.0;
                    plan.InHandover = false;
                    GroupPool.Add(plan);
                    cache.Groups.RemoveAt(g);
                }
            }

            // 3. Ensure one GroupPlan per active formation and populate eligible members.
            for (int f = 0; f < cache.SeenFormations.Count; f++)
            {
                UnitFormation fm = cache.SeenFormations[f];
                AwsDoctrineSnapshot fDoc = SpearAwsDoctrineManager.Resolve(fm);
                if (string.Equals(fDoc.CoordinatorSetting, AiAwsMath.CoordinatorOffValue, StringComparison.OrdinalIgnoreCase))
                    continue;

                GroupPlan plan = FindOrCreateFormationPlan(cache, fm);
                plan.ClearForRefresh();

                if (fm.Stations != null)
                {
                    for (int i = 0; i < fm.Stations.Count; i++)
                    {
                        if (fm.Stations[i]?.UnitObject is not Vessel v || v.IsDestroyed)
                            continue;
                        AwsDoctrineSnapshot uDoc = SpearAwsDoctrineManager.Resolve(v);
                        if (uDoc.IsCoordinatorOverrideSet &&
                            string.Equals(uDoc.CoordinatorSetting, AiAwsMath.CoordinatorOffValue, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (!IsVesselEligible(v))
                            continue;

                        plan.Members.Add(v);
                        cache.MemberToGroup[v.UniqueID] = plan;
                    }
                }

                ElectAawc(plan, fDoc.CoordinatorSetting, now, tf);
            }

            // 4. Attach standalone Tier 4-5 vessels to nearest formation AAWC within 40 nm,
            //    or let them honor manual unit coordinator / operate autonomously beyond 40 nm.
            float maxLinkDistSq = (AiAwsMath.AawcDatalinkHorizonNm * UnityPerNmi) * (AiAwsMath.AawcDatalinkHorizonNm * UnityPerNmi);
            for (int s = 0; s < cache.StandaloneEligible.Count; s++)
            {
                Vessel standalone = cache.StandaloneEligible[s];
                AwsDoctrineSnapshot uDoc = SpearAwsDoctrineManager.Resolve(standalone);

                // If the standalone unit explicitly names a coordinator ship, try attaching to that ship's group.
                if (uDoc.IsCoordinatorOverrideSet &&
                    !string.Equals(uDoc.CoordinatorSetting, AiAwsMath.CoordinatorAutoValue, StringComparison.OrdinalIgnoreCase))
                {
                    GroupPlan targetGroup = FindGroupByVesselName(cache, uDoc.CoordinatorSetting);
                    if (targetGroup != null)
                    {
                        targetGroup.Members.Add(standalone);
                        cache.MemberToGroup[standalone.UniqueID] = targetGroup;
                        continue;
                    }
                }

                GroupPlan nearestPlan = null;
                float bestDistSq = maxLinkDistSq;
                for (int g = 0; g < cache.Groups.Count; g++)
                {
                    GroupPlan gp = cache.Groups[g];
                    if (gp.Formation == null || gp.ActiveAawc == null || gp.ActiveAawc.IsDestroyed)
                        continue;

                    float dSq = (gp.ActiveAawc.transform.position - standalone.transform.position).sqrMagnitude;
                    if (dSq <= bestDistSq)
                    {
                        bestDistSq = dSq;
                        nearestPlan = gp;
                    }
                }

                if (nearestPlan != null)
                {
                    nearestPlan.Members.Add(standalone);
                    cache.MemberToGroup[standalone.UniqueID] = nearestPlan;
                }
            }

            // 5. Run capacity-aware soft target allocation for each active group.
            for (int g = 0; g < cache.Groups.Count; g++)
            {
                GroupPlan plan = cache.Groups[g];
                if (!plan.InHandover && plan.ActiveAawc != null && plan.Members.Count >= 2)
                {
                    AllocateTracks(plan, cache.TrackScratch);
                }
            }
        }

        private static void ElectAawc(GroupPlan plan, string setting, double now, Taskforce tf)
        {
            if (plan.Members.Count == 0)
            {
                plan.ActiveAawc = null;
                plan.ActiveAawcId = 0;
                plan.HandoverStartTime = -1.0;
                plan.InHandover = false;
                return;
            }

            bool isManual = !string.IsNullOrEmpty(setting) &&
                            !string.Equals(setting, AiAwsMath.CoordinatorAutoValue, StringComparison.OrdinalIgnoreCase);

            // Check if current active AAWC is still valid AND still a participating member of this group
            // (so opting out via Unit-tab "Off" cleanly triggers the 6 s C2 handover window).
            if (plan.ActiveAawc != null && plan.ActiveAawcId != 0)
            {
                bool stillInMembers = false;
                for (int i = 0; i < plan.Members.Count; i++)
                {
                    if (ReferenceEquals(plan.Members[i], plan.ActiveAawc))
                    {
                        stillInMembers = true;
                        break;
                    }
                }

                bool stillValid = stillInMembers &&
                                  IsVesselEligible(plan.ActiveAawc) &&
                                  (!isManual || string.Equals(plan.ActiveAawc.DisplayNameFull, setting, StringComparison.Ordinal));
                if (stillValid)
                {
                    plan.InHandover = false;
                    plan.HandoverStartTime = -1.0;
                    return;
                }

                // Active AAWC lost -> start or continue 6 s C2 handover window.
                if (plan.HandoverStartTime < 0.0)
                    plan.HandoverStartTime = now;

                plan.ActiveAawc = null;
                plan.ActiveAawcId = 0;
                if (!AiAwsMath.IsHandoverComplete(plan.HandoverStartTime, now))
                {
                    plan.InHandover = true;
                    return;
                }
            }

            // Perform election.
            Vessel elected = null;
            int bestScore = int.MinValue;

            if (isManual)
            {
                for (int i = 0; i < plan.Members.Count; i++)
                {
                    Vessel m = plan.Members[i];
                    if (string.Equals(m.DisplayNameFull, setting, StringComparison.Ordinal))
                    {
                        elected = m;
                        break;
                    }
                }
                if (elected == null && tf._taskforceUnits != null)
                {
                    for (int i = 0; i < tf._taskforceUnits.Count; i++)
                    {
                        if (tf._taskforceUnits[i] is Vessel v && IsVesselEligible(v) &&
                            string.Equals(v.DisplayNameFull, setting, StringComparison.Ordinal))
                        {
                            elected = v;
                            break;
                        }
                    }
                }
            }

            if (elected == null && !isManual)
            {
                for (int i = 0; i < plan.Members.Count; i++)
                {
                    Vessel m = plan.Members[i];
                    var input = BuildElectionInput(m);
                    int score = AiAwsMath.ComputeAawcElectionScore(in input);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        elected = m;
                    }
                }
            }

            plan.ActiveAawc = elected;
            plan.ActiveAawcId = elected != null ? elected.UniqueID : 0;
            plan.HandoverStartTime = -1.0;
            plan.InHandover = false;
        }

        private static void AllocateTracks(GroupPlan plan, List<ObjectBase> trackScratch)
        {
            ObjectBase aawc = plan.ActiveAawc;
            if (aawc?._ai?._possibleTargetsWithPriorities == null)
                return;

            trackScratch.Clear();
            foreach (KeyValuePair<ObjectBase, int> kv in aawc._ai._possibleTargetsWithPriorities)
            {
                ObjectBase t = kv.Key;
                if (t == null || t.IsDestroyed || !t.isAirTarget())
                    continue;
                trackScratch.Add(t);
            }

            for (int i = 0; i < trackScratch.Count; i++)
            {
                ObjectBase target = trackScratch[i];
                Vessel primary = null;
                float primaryScore = float.NegativeInfinity;
                Vessel secondary = null;
                float secondaryScore = float.NegativeInfinity;
                int primaryCap = 2;

                for (int m = 0; m < plan.Members.Count; m++)
                {
                    Vessel member = plan.Members[m];
                    if (member == null || member.IsDestroyed || member._ai == null)
                        continue;

                    float maxRangeUnity = member._ai.MaxRangeForObject(target);
                    float distUnity = (target.transform.position - member.transform.position).magnitude;
                    bool canEngage = maxRangeUnity > 0f && distUnity <= maxRangeUnity &&
                                     member._weaponStatus != ObjectBase.WeaponStatus.Hold;
                    if (!canEngage)
                        continue;

                    bool hasFreeDir = HasAnyOperableFreeDirectorChannel(member);
                    float rangeMarginFrac = maxRangeUnity > 1f ? Mathf.Clamp01(1f - distUnity / maxRangeUnity) : 0f;
                    float interceptTimeSec = distUnity / (NominalSamSpeedKnots * KnotsToUnityPerSec);
                    plan.AssignedLoad.TryGetValue(member.UniqueID, out int currentLoad);

                    var cInput = new AawcConsortInput(
                        member.UniqueID,
                        canEngageTarget: true,
                        hasFreeDirectorChannel: hasFreeDir,
                        rangeMarginFraction: rangeMarginFrac,
                        interceptTimeSec: interceptTimeSec,
                        currentAssignedCount: currentLoad,
                        simultaneousCapacity: 2);

                    float score = AiAwsMath.ComputeConsortAssignmentScore(in cInput);
                    if (score > primaryScore)
                    {
                        secondary = primary;
                        secondaryScore = primaryScore;
                        primary = member;
                        primaryScore = score;
                        primaryCap = Mathf.Max(1, member.FreeSolutionChannels());
                    }
                    else if (score > secondaryScore)
                    {
                        secondary = member;
                        secondaryScore = score;
                    }
                }

                if (primary == null)
                    continue;

                int required = Mathf.Max(1, Mathf.CeilToInt(target.MissilesToSaturateValue));
                Vessel assignedSecondary = AiAwsMath.NeedsSecondaryConsort(required, primaryCap) ? secondary : null;

                plan.Assignments[target.UniqueID] = new TrackAssignment
                {
                    TargetId = target.UniqueID,
                    PrimaryShooterId = primary.UniqueID,
                    SecondaryShooterId = assignedSecondary != null ? assignedSecondary.UniqueID : 0,
                    PrimaryShooter = primary,
                    SecondaryShooter = assignedSecondary
                };

                plan.AssignedLoad.TryGetValue(primary.UniqueID, out int pLoad);
                plan.AssignedLoad[primary.UniqueID] = pLoad + 1;
                if (assignedSecondary != null)
                {
                    plan.AssignedLoad.TryGetValue(assignedSecondary.UniqueID, out int sLoad);
                    plan.AssignedLoad[assignedSecondary.UniqueID] = sLoad + 1;
                }
            }

            trackScratch.Clear();
        }

        private static AawcElectionInput BuildElectionInput(Vessel vessel)
        {
            int cecRank = 0;
            try
            {
                CecTier tier = CecCapability.GetPlatformProfile(vessel).CecTier;
                if (tier == CecTier.Tier1) cecRank = 2;
                else if (tier == CecTier.Tier2) cecRank = 1;
            }
            catch
            {
                cecRank = 0;
            }

            int operableDirs = CountOperableDirectorChannels(vessel);
            int aawCap = vessel._obp != null ? vessel._obp._aawCapability : 0;
            int hullScore = AiAwsMath.GetHullRoleScore(vessel._obp?._typeAbbr);

            return new AawcElectionInput(
                vessel.UniqueID,
                !vessel.IsDestroyed,
                true,
                IsUnitC2Isolated(vessel),
                ReactionTime.DatalinkTier(vessel),
                cecRank,
                aawCap,
                operableDirs,
                hullScore);
        }

        private static int CountOperableDirectorChannels(Vessel vessel)
        {
            if (vessel?._obp?._sensorSystems == null)
                return 0;

            int count = 0;
            var sensors = vessel._obp._sensorSystems;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (sensors[i] is SensorSystemRadar radar && !radar.Inoperable.Value && radar.IsOn.Value)
                    count++;
            }
            return count;
        }

        private static bool HasAnyOperableFreeDirectorChannel(ObjectBase unit)
        {
            if (unit?._obp?._sensorSystems == null)
                return false;

            var sensors = unit._obp._sensorSystems;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (sensors[i] is SensorSystemRadar radar && !radar.Inoperable.Value && radar.IsOn.Value &&
                    radar.HasFreeTargetChannels() && radar.HasFreeWeaponChannels())
                {
                    return true;
                }
            }
            return false;
        }

        private static bool EvaluateOwnSelfDefense(Vessel vessel, ObjectBase target)
        {
            Vector3 toVessel = vessel.transform.position - target.transform.position;
            float distUnity = toVessel.magnitude;
            if (distUnity <= 1e-4f)
                return true;

            float closing = Vector3.Dot(target._velocityVecInUnity - vessel._velocityVecInUnity, toVessel / distUnity);
            bool isClosing = closing > 0.05f;
            float distNm = distUnity / UnityPerNmi;
            float ttiSec = isClosing ? distUnity / closing : float.PositiveInfinity;
            return AiAwsMath.IsWithinSelfDefenseEnvelope(isClosing, distNm, ttiSec);
        }

        private static Vector3 ComputeWeightedFormationCenter(UnitFormation fm)
        {
            if (fm?.Stations == null || fm.Stations.Count == 0)
                return Vector3.zero;

            Vector3 sum = Vector3.zero;
            float totalWeight = 0f;
            for (int i = 0; i < fm.Stations.Count; i++)
            {
                if (fm.Stations[i]?.UnitObject is not Vessel v || v.IsDestroyed)
                    continue;

                float w = 1f;
                string abbr = v._obp?._typeAbbr;
                if (!string.IsNullOrEmpty(abbr) &&
                    (abbr.StartsWith("CV", StringComparison.OrdinalIgnoreCase) ||
                     abbr.StartsWith("LH", StringComparison.OrdinalIgnoreCase)))
                {
                    w = 3f;
                }
                else if (v._obp?._flightDeck != null)
                {
                    w = 2f;
                }

                sum += v.transform.position * w;
                totalWeight += w;
            }

            return totalWeight > 0f ? sum / totalWeight : Vector3.zero;
        }

        private static float ComputeFormationMaxOperableWraSamRangeNm(UnitFormation fm)
        {
            if (fm?.Stations == null)
                return 0f;

            float maxNm = 0f;
            for (int i = 0; i < fm.Stations.Count; i++)
            {
                if (fm.Stations[i]?.UnitObject is not Vessel v || v.IsDestroyed)
                    continue;

                float r = ComputeUnitMaxOperableWraSamRangeNm(v);
                if (r > maxNm)
                    maxNm = r;
            }
            return maxNm;
        }

        private static float ComputeUnitMaxOperableWraSamRangeNm(Vessel v)
        {
            if (v == null || v.IsDestroyed || v._weaponStatus == ObjectBase.WeaponStatus.Hold || v._obp?._launcherWeapons == null)
                return 0f;

            // Check that at least one search/fire-control radar is on (EMCON collapses effective MEZ).
            bool anyRadarOn = false;
            var sensors = v._obp._sensorSystems;
            if (sensors != null)
            {
                for (int s = 0; s < sensors.Count; s++)
                {
                    if (sensors[s] is SensorSystemRadar radar && !radar.Inoperable.Value && radar.IsOn.Value)
                    {
                        anyRadarOn = true;
                        break;
                    }
                }
            }
            if (!anyRadarOn)
                return 0f;

            float maxRangeUnity = 0f;
            var launchers = v._obp._launcherWeapons;
            IReadOnlyList<AutoEngageRule> wraRules = v.TacticalDoctrine?.AutoEngageRuleSet?.ResolvedRules;
            AutoEngageShooterDomain domain = AutoEngageRules.DomainOf(v);

            for (int i = 0; i < launchers.Count; i++)
            {
                WeaponSystemLauncher wsl = launchers[i];
                if (wsl == null || wsl.Inoperable.Value || wsl._isOffline || wsl._vwp == null)
                    continue;

                List<string> ammoList = wsl._associatedAmmunitionNames;
                if (ammoList == null)
                    continue;

                for (int a = 0; a < ammoList.Count; a++)
                {
                    string ammoName = ammoList[a];
                    if (v.getAmmunitionAmountByName(ammoName) <= 0)
                        continue;

                    Ammunition ammo = v.getAmmunitionByName(ammoName);
                    if (ammo?._ap == null || ammo._ap._type != Ammunition.Type.Missile || ammo._ap._targetType != Ammunition.Target.AAW)
                        continue;

                    float baseRangeNm = ammo._ap._launchRangesInUnity.y / UnityPerNmi;
                    float allowedNm = baseRangeNm;

                    if (wraRules != null && wraRules.Count > 0)
                    {
                        AutoEngageWeaponClass? wc = AutoEngageRules.ClassifyAmmo(ammo._ap, v);
                        if (wc.HasValue)
                        {
                            allowedNm = 0f;
                            for (int c = 0; c < 3; c++)
                            {
                                AutoEngageTargetCategory cat = c == 0
                                    ? AutoEngageTargetCategory.LargeAircraft
                                    : (c == 1 ? AutoEngageTargetCategory.MediumAircraft : AutoEngageTargetCategory.SmallAircraft);

                                AutoEngageConditionContext ctx = default;
                                if (!AutoEngageRules.Permits(wraRules, domain, wc.Value, cat, v._weaponStatus, ref ctx, anyConditionOutcome: true, ammoName: ammoName, rangeNm: baseRangeNm))
                                    continue;

                                float catNm = baseRangeNm;
                                for (int ri = 0; ri < wraRules.Count; ri++)
                                {
                                    AutoEngageRule rule = wraRules[ri];
                                    if (rule != null && rule.MaxRangeNm > 0f &&
                                        rule.Matches(domain, wc.Value, cat, ammoName, baseRangeNm) &&
                                        rule.MaxRangeNm < catNm)
                                    {
                                        catNm = rule.MaxRangeNm;
                                    }
                                }
                                if (catNm > allowedNm)
                                    allowedNm = catNm;
                            }
                        }
                    }

                    float r = allowedNm * UnityPerNmi;
                    if (r > maxRangeUnity)
                        maxRangeUnity = r;
                }
            }

            return maxRangeUnity / UnityPerNmi;
        }

        private static GroupPlan FindOrCreateFormationPlan(TaskforceCache cache, UnitFormation fm)
        {
            for (int i = 0; i < cache.Groups.Count; i++)
            {
                if (ReferenceEquals(cache.Groups[i].Formation, fm))
                    return cache.Groups[i];
            }

            GroupPlan plan;
            if (GroupPool.Count > 0)
            {
                int last = GroupPool.Count - 1;
                plan = GroupPool[last];
                GroupPool.RemoveAt(last);
            }
            else
            {
                plan = new GroupPlan();
            }

            plan.Formation = fm;
            plan.StandaloneOwnerId = 0;
            cache.Groups.Add(plan);
            return plan;
        }

        private static GroupPlan FindGroupByVesselName(TaskforceCache cache, string vesselName)
        {
            for (int g = 0; g < cache.Groups.Count; g++)
            {
                GroupPlan gp = cache.Groups[g];
                for (int m = 0; m < gp.Members.Count; m++)
                {
                    if (string.Equals(gp.Members[m].DisplayNameFull, vesselName, StringComparison.Ordinal))
                        return gp;
                }
            }
            return null;
        }
    }
}
