#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal struct ActiveJammedUplinkRecord
    {
        internal int MissileId;
        internal ObjectBase Guider;
        internal Missile Missile;
        internal bool Relayed;
        internal string AmmoName;
        internal string GuiderName;
        internal DatalinkJamTier Tier;
        internal float JamLoad;
        internal bool Dropped;
        internal double Timestamp;
    }

    internal struct ActiveJammedPeerRecord
    {
        internal long PairKey;
        internal string PairLabel;
        internal DatalinkJamTier Tier;
        internal float JamLoad;
        internal double Timestamp;
    }

    internal struct LivePeerLinkRecord
    {
        internal string PeerName;
        internal bool IsRelayed;
        internal RelayReason RelayKind;
        internal int RelayUnitId;
        internal string RelayName;
        internal float DistanceNm;
        internal EwDatalinkFlags LinkFlags;
        internal DatalinkJamTier Tier;
        internal float JamLoad;
        internal bool Jammed;
    }

    internal struct LiveUplinkSummary
    {
        internal bool Relayed;
        internal RelayReason RelayKind;
        internal string RelayName;
        internal string AmmoName;
        internal bool Dropped;
    }

    internal static class EwDatalinkManager
    {
        private struct PeerCacheEntry
        {
            internal bool Jammed;
            internal bool Incompatible;
            internal double ExpiresAt;
            internal float FactorA, FactorB;
            internal bool IsRelayed;
            internal RelayReason RelayKind;
            internal int RelayUnitId;
            internal string RelayName;
            internal float Load, HubFactor, DistanceNm;
            internal DatalinkJamTier Tier;
            internal EwDatalinkFlags Flags;
        }

        // Fixed direct-mapped scratch cache, separate from full routes. A collision just recomputes a leg.
        private struct DirectSample
        {
            internal long Pair;
            internal EwDatalinkFlags Flags;
            internal float FactorA, FactorB, Load;
            internal double Until;
        }
        private static readonly DirectSample[] Direct = new DirectSample[2048];

        private const float RadToDeg = 57.29578f;
        private const int MaxOverlayRecords = 12;

        private static readonly Dictionary<long, PeerCacheEntry> _peerJamCache =
            new Dictionary<long, PeerCacheEntry>(1024);

        private static readonly Dictionary<int, ActiveJammedUplinkRecord> _activeUplinksByMissileId =
            new Dictionary<int, ActiveJammedUplinkRecord>(32);

        private static readonly Dictionary<long, ActiveJammedPeerRecord> _activePeerJams =
            new Dictionary<long, ActiveJammedPeerRecord>(32);

        private static readonly List<int> _staleIntKeys = new List<int>(16);
        private static readonly List<long> _staleLongKeys = new List<long>(16);

        internal static int TotalMissileUplinkDrops { get; private set; }
        internal static int TotalPeerLinksJammed { get; private set; }

        internal static bool IsMissileUplinkJammed(Missile missile)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming || missile == null || missile.IsDestroyed)
                return false;

            if (!EvaluateMissileUplinkJamLoad(missile, out DatalinkJamTier tier, out float jamLoad, out bool shouldDrop))
                return false;

            double now = GameTime.missionElapsedTime;
            var guider = missile._guidingRadarSystem?._baseObject ?? missile._launchPlatform;
            bool relayed = EwDatalinkRelayManager.TryGetHop(guider, missile, out _);
            if (jamLoad >= 0.25f || relayed)
            {
                string guiderName = missile._guidingRadarSystem?._baseObject?.DisplayNameShort
                    ?? missile._launchPlatform?.DisplayNameShort
                    ?? "?";
                _activeUplinksByMissileId[missile.UniqueID] = new ActiveJammedUplinkRecord
                {
                    MissileId = missile.UniqueID,
                    Guider = guider, Missile = missile, Relayed = relayed,
                    AmmoName = missile._ap?._ammunitionFileName ?? missile.DisplayNameShort,
                    GuiderName = guiderName,
                    Tier = tier,
                    JamLoad = jamLoad,
                    Dropped = shouldDrop,
                    Timestamp = now
                };
            }
            else
                _activeUplinksByMissileId.Remove(missile.UniqueID);

            if (shouldDrop)
                TotalMissileUplinkDrops++;

            return shouldDrop;
        }

        internal static bool TryRescueMissileUplink(Missile missile)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming || !EwConfig.EnableAntiJamRelay ||
                missile == null || missile.IsDestroyed)
                return false;

            if (!EvaluateMissileUplinkJamLoad(missile, out DatalinkJamTier tier, out float jamLoad, out bool shouldDrop, forceRelayAttempt: true))
                return false;

            var guider = missile._guidingRadarSystem?._baseObject ?? missile._launchPlatform;
            bool relayed = EwDatalinkRelayManager.TryGetHop(guider, missile, out _);
            if (!relayed || shouldDrop)
                return false;

            double now = GameTime.missionElapsedTime;
            string guiderName = missile._guidingRadarSystem?._baseObject?.DisplayNameShort
                ?? missile._launchPlatform?.DisplayNameShort
                ?? "?";
            _activeUplinksByMissileId[missile.UniqueID] = new ActiveJammedUplinkRecord
            {
                MissileId = missile.UniqueID,
                Guider = guider, Missile = missile, Relayed = true,
                AmmoName = missile._ap?._ammunitionFileName ?? missile.DisplayNameShort,
                GuiderName = guiderName,
                Tier = tier,
                JamLoad = jamLoad,
                Dropped = false,
                Timestamp = now
            };
            return true;
        }

        internal static bool EvaluateMissileUplinkJamLoad(
            Missile missile,
            out DatalinkJamTier tier,
            out float jamLoad,
            out bool shouldDrop,
            bool forceRelayAttempt = false)
        {
            tier = DatalinkJamTier.Tier3_LegacyNarrowband;
            jamLoad = 0f;
            shouldDrop = false;
            if (missile?._seeker is ActiveRadarSeeker ars && ars.isActive() && ars._strongestSensorEcho != null) return false;

            AmmunitionParameters ap = missile?._ap;
            if (ap == null || ap._midCourseCorrection == null || !ap._midCourseCorrection.AllowsLauncherGuidance)
                return false;

            // Strict IR / TV / Laser isolation unless it is a pure RadioCommand missile (GuidanceType.None).
            AmmunitionParameters.GuidanceType gType = ap._guidanceType;
            if (gType == AmmunitionParameters.GuidanceType.IRHoming ||
                gType == AmmunitionParameters.GuidanceType.TVHoming ||
                gType == AmmunitionParameters.GuidanceType.LaserHoming)
            {
                return false;
            }

            ObjectBase guider = missile._guidingRadarSystem?._baseObject ?? missile._launchPlatform;
            if (guider == null || guider.IsDestroyed)
                return false;

            bool isPureRadioCommand = gType == AmmunitionParameters.GuidanceType.None && ap._midCourseCorrection.IsRadioCommand;
            DatalinkEwProfile linkProfile = ResolveMissileLinkProfile(missile, guider, isPureRadioCommand);
            tier = linkProfile.Tier;

            if (linkProfile.IsSatcom)
                return false;

            uint linkBandMask = ResolveMissileLinkBandMask(missile, guider, linkProfile.Tier, isPureRadioCommand);
            if (linkBandMask == 0u)
                return false;

            Vector3 txPos = missile._guidingRadarSystem != null
                ? missile._guidingRadarSystem.SensorPosition
                : guider.transform.position;
            Vector3 rxPos = missile.transform.position;

            float linkRangeKm = Vector3.Distance(txPos, rxPos) * (float)(EwPhysicsMath.UnityToMeters / 1000.0);
            jamLoad = ComputeReceiverBandJamLoad(
                rxPos,
                txPos,
                missile._taskforce ?? guider._taskforce,
                in linkProfile,
                linkRangeKm,
                linkBandMask);

            EwDatalinkRelayManager.Tick(GameTime.missionElapsedTime);
            bool oth = false;
            if (EwConfig.EnableAntiJamRelay && EwDatalinkRelayManager.IsMidcourse(missile))
            {
                oth = !EwDatalinkRelayManager.InHorizon(guider, missile, txPos);
                if ((oth || forceRelayAttempt || jamLoad >= .35f) && EwDatalinkRelayManager.TryFindMissileUplinkRelay(
                    guider, missile, in linkProfile, linkBandMask, jamLoad, oth, out float effective, forceRescue: forceRelayAttempt))
                {
                    jamLoad = effective;
                    oth = false;
                }
                else EwDatalinkRelayManager.Release(guider, missile);
            }
            if (oth) jamLoad = Math.Max(jamLoad, 1f);
            shouldDrop = oth || NetworkEwMath.ShouldDropLinkPacket(jamLoad, missile.UniqueID, GameTime.missionElapsedTime);
            return true;
        }

        internal static bool IsPeerDatalinkJammed(ObjectBase p1, ObjectBase p2, float linkDistUnity)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming || p1 == null || p2 == null || p1 == p2)
                return false;
            if (p1.IsDestroyed || p2.IsDestroyed)
                return false;

            var status = EvaluatePeerStatus(p1, p2, linkDistUnity, true);
            long key = MakePairKey(p1.UniqueID, p2.UniqueID);
            if (status.Incompatible) return SPEAR.CEC.CecPlugin.IsLoaded && SPEAR.CEC.CecConfig.RealisticDatalinkHorizon;
            bool jammed = status.Jammed;
            if (!jammed) _activePeerJams.Remove(key);
            if (jammed)
            {
                if (!_activePeerJams.TryGetValue(key, out var previous))
                    TotalPeerLinksJammed++;
                _activePeerJams[key] = new ActiveJammedPeerRecord
                {
                    PairKey = key,
                    PairLabel = previous.PairLabel ?? $"{p1.DisplayNameShort} <-> {p2.DisplayNameShort}",
                    Tier = status.Tier,
                    JamLoad = status.Load,
                    Timestamp = GameTime.missionElapsedTime
                };
            }

            return jammed;
        }

        internal static void SyncPeerRelay(ObjectBase a, ObjectBase b, float linkDistUnity)
        {
            if (!EwConfig.EnableMod || a == null || b == null || a == b || a.IsDestroyed || b.IsDestroyed)
                return;

            var status = EvaluatePeerStatus(a, b, linkDistUnity, true);
            if (status.Incompatible)
                EvaluatePeerStatus(b, a, linkDistUnity, true);
        }

        internal static void ResetPeerCache()
        {
            _peerJamCache.Clear();
            Array.Clear(Direct, 0, Direct.Length);
        }

        internal static void ResetMission()
        {
            _peerJamCache.Clear();
            _activeUplinksByMissileId.Clear();
            _activePeerJams.Clear();
            TotalPeerLinksJammed = TotalMissileUplinkDrops = 0;
        }

        private static PeerCacheEntry EvaluatePeerStatus(ObjectBase p1, ObjectBase p2, float distance, bool commit)
        {
            double now = GameTime.missionElapsedTime;
            EwDatalinkRelayManager.Tick(now);
            long key = MakePairKey(p1.UniqueID, p2.UniqueID);
            float a = SPEAR.CEC.CecModuleSimulation.GetState(p1).Factor;
            float b = SPEAR.CEC.CecModuleSimulation.GetState(p2).Factor;
            if (p1.UniqueID > p2.UniqueID) (a, b) = (b, a);
            if (_peerJamCache.TryGetValue(key, out var cached) && now < cached.ExpiresAt &&
                cached.FactorA == a && cached.FactorB == b && (!cached.IsRelayed ||
                (EwDatalinkRelayManager.TryGetHop(p1, p2, out var live) && live.Hub.UniqueID == cached.RelayUnitId &&
                 SPEAR.CEC.CecModuleSimulation.GetState(live.Hub).Factor == cached.HubFactor))) return cached;

            EwDatalinkFlags flags = 0;
            ObjectBase hub = null;
            if (SPEAR.CEC.CecPlugin.IsLoaded)
            {
                var result = SPEAR.CEC.CecCapability.ResolveRoute(p1, p2, out var s1, out var s2, out _, out hub, distance);
                if (result == SPEAR.CEC.InteractionTier.Incompatible && !commit)
                    result = SPEAR.CEC.CecCapability.ResolveRoute(p2, p1, out s1, out s2, out _, out hub, distance);
                if (result == SPEAR.CEC.InteractionTier.Incompatible)
                    return new PeerCacheEntry { Incompatible = true };
                flags = (EwDatalinkFlags)(s1 | s2);
            }
            else if (CecEwBridge.IsActive &&
                CecEwBridge.TryResolvePairDatalink(p1, p2, out flags, out var inter, out _) &&
                inter == EwCecInteractionTier.Incompatible &&
                (!CecEwBridge.TryResolvePairDatalink(p2, p1, out flags, out inter, out _) ||
                 inter == EwCecInteractionTier.Incompatible))
                return new PeerCacheEntry { Incompatible = true };

            float load;
            RelayReason reason = RelayReason.None;
            // A UI read can observe traffic (and evaluate available relays read-only) without starting forwarding or emitting.
            if (!commit && EwDatalinkRelayManager.TryGetHop(p1, p2, out var active))
            {
                hub = active.Hub;
                reason = active.Reason;
                load = active.Load;
            }
            else if (hub != null)
            {
                reason = RelayReason.Oth;
                load = EwDatalinkRelayManager.RouteLoad(p1, p2, hub, (SPEAR.CEC.DatalinkStandard)flags);
                if (commit)
                {
                    if (load < 1) EwDatalinkRelayManager.RecordOthLoad(p1, p2, hub, load, (SPEAR.CEC.DatalinkStandard)flags);
                    else EwDatalinkRelayManager.Release(p1, p2);
                }
            }
            else
            {
                load = EvaluateDirectPeerJamLoad(p1, p2, distance, flags);
                if (load >= 1 && EwConfig.EnableAntiJamRelay &&
                    EwDatalinkRelayManager.TryFindAntiJamPeerRelay(p1, p2, flags, out hub, out float via))
                {
                    load = via;
                    reason = RelayReason.AntiJam;
                    if (commit) EwDatalinkRelayManager.RecordAntiJam(p1, p2, hub, load, flags);
                }
                else if (commit) EwDatalinkRelayManager.Release(p1, p2);
            }
            var status = new PeerCacheEntry
            {
                FactorA = a, FactorB = b, ExpiresAt = now + .5, Tier = DatalinkEwProfile.FromDatalinkStandard(flags, 3).Tier, Flags = flags,
                Load = load, Jammed = load >= 1, IsRelayed = hub != null && load < 1,
                RelayKind = reason, RelayUnitId = hub?.UniqueID ?? 0, RelayName = hub?.DisplayNameShort,
                HubFactor = SPEAR.CEC.CecModuleSimulation.GetState(hub).Factor,
                DistanceNm = distance / EscortAndSurgeMath.UnityPerNmi
            };
            if (commit) _peerJamCache[key] = status;
            return status;
        }

        // CecProbe reads these by reflection to compare unrelayed endpoint loads.
        internal static float EvaluatePeerJamLoad(ObjectBase p1, ObjectBase p2, float linkDistUnity, out DatalinkJamTier tier)
            => EvaluatePeerJamLoad(p1, p2, linkDistUnity, out tier, out _);

        internal static float EvaluatePeerJamLoad(ObjectBase p1, ObjectBase p2, float linkDistUnity,
            out DatalinkJamTier tier, out EwDatalinkFlags bestFlags)
        {
            tier = ResolvePeerLinkProfile(p1, p2, out bestFlags).Tier;
            return EvaluateDirectPeerJamLoad(p1, p2, linkDistUnity, bestFlags);
        }

        private static DatalinkEwProfile ResolvePeerLinkProfile(ObjectBase p1, ObjectBase p2, out EwDatalinkFlags bestFlags)
        {
            bestFlags = EwDatalinkFlags.None;
            if (CecEwBridge.IsActive &&
                CecEwBridge.TryResolvePairDatalink(p1, p2, out bestFlags, out EwCecInteractionTier inter, out _))
            {
                if (inter == EwCecInteractionTier.Incompatible)
                    CecEwBridge.TryResolvePairDatalink(p2, p1, out bestFlags, out _, out _);
                CecEwBridge.TryGetPlatformDatalinkInfo(p1, out _, out int t1);
                CecEwBridge.TryGetPlatformDatalinkInfo(p2, out _, out int t2);
                return DatalinkEwProfile.FromDatalinkStandard(bestFlags, Math.Min(t1, t2));
            }

            return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier3_LegacyNarrowband);
        }

        internal static bool IsDirectPeerHopJammed(ObjectBase a, ObjectBase b, float distance)
        {
            var s1 = SPEAR.CEC.CecCapability.GetPlatformProfile(a).Datalinks;
            var s2 = SPEAR.CEC.CecCapability.GetPlatformProfile(b).Datalinks;
            return EvaluateDirectPeerJamLoad(a, b, distance, (EwDatalinkFlags)(s1 & s2)) >= 1;
        }

        internal static float EvaluateDirectPeerJamLoad(ObjectBase p1, ObjectBase p2, float linkDistUnity, EwDatalinkFlags bestFlags)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming) return 0;
            if (EwJammerRegistry.ActiveJammers.Count == 0) return 0;
            long key = MakePairKey(p1.UniqueID, p2.UniqueID);
            int bucket = unchecked((int)key * 397 ^ (int)(key >> 32) ^ (int)bestFlags) & (Direct.Length - 1);
            ref var sample = ref Direct[bucket];
            double now = GameTime.missionElapsedTime;
            var first = SPEAR.CEC.CecModuleSimulation.GetState(p1);
            var second = SPEAR.CEC.CecModuleSimulation.GetState(p2);
            float a = first.Factor, b = second.Factor;
            if (p1.UniqueID > p2.UniqueID) (a, b) = (b, a);
            if (sample.Pair == key && sample.Flags == bestFlags && sample.Until > now &&
                sample.FactorA == a && sample.FactorB == b) return sample.Load;
            int tier = 3;
            if (CecEwBridge.IsActive)
            {
                CecEwBridge.TryGetPlatformDatalinkInfo(p1, out _, out int t1);
                CecEwBridge.TryGetPlatformDatalinkInfo(p2, out _, out int t2);
                tier = Math.Min(t1, t2);
            }
            var profile = DatalinkEwProfile.FromDatalinkStandard(bestFlags, tier);
            if (profile.IsSatcom)
                return 0f;

            uint bandMask = GetBandMaskForDatalinkFlags(bestFlags, profile.Tier);
            Vector3 pos1 = p1.transform.position;
            Vector3 pos2 = p2.transform.position;
            float distUnity = linkDistUnity > 1f ? linkDistUnity : Vector3.Distance(pos1, pos2);
            float linkRangeKm = distUnity * (float)(EwPhysicsMath.UnityToMeters / 1000.0);

            float load1 = ComputeReceiverBandJamLoad(pos1, pos2, p1._taskforce, in profile, linkRangeKm, bandMask);
            float load2 = ComputeReceiverBandJamLoad(pos2, pos1, p2._taskforce, in profile, linkRangeKm, bandMask);
            sample = new DirectSample { Pair = key, Flags = bestFlags, FactorA = a, FactorB = b,
                Load = Math.Max(first.PeerLoad(load1), second.PeerLoad(load2)), Until = now + .5 };
            return sample.Load;
        }

        // A false evaluation result means no disruption OR no evaluation.
        // Keep the existing QA bridge signature and share its availability check with the UI.
        internal static bool CanEvaluatePeerStatus(ObjectBase unit) =>
            EwConfig.EnableMod && EwConfig.EnableDatalinkJamming && unit != null && !unit.IsDestroyed && unit._taskforce != null;

        internal static bool EvaluateLiveUnitDatalinkStatus(
            ObjectBase unit,
            out int jammedPeerCount,
            out int totalPeerCount,
            out float worstLoad,
            out DatalinkJamTier worstTier,
            out int activeJammedUplinkCount,
            out int tier1JammedCount,
            out int tier1TotalCount,
            List<LivePeerLinkRecord> peersOut = null,
            List<LiveUplinkSummary> uplinksOut = null)
        {
            peersOut?.Clear();
            uplinksOut?.Clear();

            jammedPeerCount = 0;
            totalPeerCount = 0;
            worstLoad = 0f;
            worstTier = DatalinkJamTier.Tier3_LegacyNarrowband;
            activeJammedUplinkCount = 0;
            tier1JammedCount = 0;
            tier1TotalCount = 0;

            if (!CanEvaluatePeerStatus(unit))
                return false;

            Taskforce tf = unit._taskforce;
            EvaluatePeerList(unit, tf._taskforceVessels, ref jammedPeerCount, ref totalPeerCount, ref worstLoad, ref worstTier, ref tier1JammedCount, ref tier1TotalCount, peersOut);
            EvaluatePeerList(unit, tf._taskforceAircraft, ref jammedPeerCount, ref totalPeerCount, ref worstLoad, ref worstTier, ref tier1JammedCount, ref tier1TotalCount, peersOut);
            EvaluatePeerList(unit, tf._taskforceHelicopters, ref jammedPeerCount, ref totalPeerCount, ref worstLoad, ref worstTier, ref tier1JammedCount, ref tier1TotalCount, peersOut);

            double now = GameTime.missionElapsedTime;
            EwDatalinkRelayManager.Tick(now);
            foreach (var kv in _activeUplinksByMissileId)
            {
                ActiveJammedUplinkRecord rec = kv.Value;
                if (now - rec.Timestamp <= 4.0 && rec.Guider == unit)
                {
                    bool relayed = EwDatalinkRelayManager.TryGetHop(unit, rec.Missile, out var hop);
                    if (rec.Relayed && !relayed) continue;
                    if (!relayed) activeJammedUplinkCount++;
                    uplinksOut?.Add(new LiveUplinkSummary
                    {
                        AmmoName = string.IsNullOrEmpty(rec.AmmoName) ? "Missile" : rec.AmmoName,
                        Relayed = relayed, RelayName = hop.Hub?.DisplayNameShort, RelayKind = hop.Reason,
                        Dropped = rec.Dropped
                    });
                }
            }

            return jammedPeerCount > 0 || activeJammedUplinkCount > 0;
        }

        private static void EvaluatePeerList<T>(
            ObjectBase unit,
            List<T> peers,
            ref int jammedPeerCount,
            ref int totalPeerCount,
            ref float worstLoad,
            ref DatalinkJamTier worstTier,
            ref int tier1JammedCount,
            ref int tier1TotalCount,
            List<LivePeerLinkRecord> peersOut) where T : ObjectBase
        {
            if (peers == null)
                return;

            for (int i = 0; i < peers.Count; i++)
            {
                ObjectBase peer = peers[i];
                if (peer == null || peer == unit || peer.IsDestroyed || peer.isSubmerged())
                    continue;

                float distUnity = SPEAR.CEC.CecCapability.HorizontalDistance(unit.transform.position, peer.transform.position);
                var status = EvaluatePeerStatus(unit, peer, distUnity, false);
                if (status.Incompatible) continue;
                totalPeerCount++;
                float load = status.Load;
                var pTier = status.Tier;
                var pFlags = status.Flags;
                bool jammed = status.Jammed;
                bool isTier1OrSat = pTier == DatalinkJamTier.Tier1_DirectionalLpi || pTier == DatalinkJamTier.Tier0_SatcomImmune;
                if (isTier1OrSat)
                    tier1TotalCount++;

                if (jammed)
                {
                    jammedPeerCount++;
                    if (isTier1OrSat)
                        tier1JammedCount++;
                }

                if (load > worstLoad)
                {
                    worstLoad = load;
                    worstTier = pTier;
                }

                if (peersOut != null)
                {
                    peersOut.Add(new LivePeerLinkRecord
                    {
                        PeerName = !string.IsNullOrEmpty(peer.DisplayNameShort) ? peer.DisplayNameShort : peer.name,
                        IsRelayed = status.IsRelayed, RelayName = status.RelayName, RelayKind = status.RelayKind,
                        RelayUnitId = status.RelayUnitId, DistanceNm = status.DistanceNm,
                        LinkFlags = pFlags,
                        Tier = pTier,
                        JamLoad = load,
                        Jammed = jammed
                    });
                }
            }
        }

        internal static string FormatDatalinkStandardName(EwDatalinkFlags flags, DatalinkJamTier tier)
        {
            if ((flags & EwDatalinkFlags.SatcomUplink) != 0)
                return "SATCOM";
            if ((flags & EwDatalinkFlags.Usg2Cec) != 0)
                return "USG-2 CEC";
            if ((flags & EwDatalinkFlags.Ttnt) != 0)
                return "TTNT";
            if ((flags & EwDatalinkFlags.Madl) != 0)
                return "MADL";
            if ((flags & EwDatalinkFlags.Ifdl) != 0)
                return "IFDL";
            if ((flags & EwDatalinkFlags.Link16) != 0)
                return "Link 16";
            if ((flags & EwDatalinkFlags.Jsidls) != 0)
                return "JSIDLS";
            if ((flags & EwDatalinkFlags.Tks2Apd518) != 0)
                return "TKS-2";
            if ((flags & EwDatalinkFlags.RuFortTvm) != 0)
                return "Fort-TVM";
            if ((flags & EwDatalinkFlags.Link11) != 0)
                return "Link 11";
            if ((flags & EwDatalinkFlags.RuNavalTactical) != 0)
                return "RuNaval";
            if ((flags & EwDatalinkFlags.Hn900) != 0)
                return "HN-900";

            return tier switch
            {
                DatalinkJamTier.Tier0_SatcomImmune => "SATCOM",
                DatalinkJamTier.Tier1_DirectionalLpi => "Tier 1 CEC",
                DatalinkJamTier.Tier2_FhssTactical => "Tactical FHSS",
                _ => "Legacy Datalink"
            };
        }

        internal static void CopyOverlayTelemetry(
            List<ActiveJammedUplinkRecord> uplinks,
            List<ActiveJammedPeerRecord> peers,
            int maxItems)
        {
            uplinks.Clear();
            peers.Clear();
            double now = GameTime.missionElapsedTime;

            _staleIntKeys.Clear();
            foreach (var kv in _activeUplinksByMissileId)
            {
                if (now - kv.Value.Timestamp > 4.0)
                {
                    _staleIntKeys.Add(kv.Key);
                    continue;
                }
                if (uplinks.Count < maxItems)
                    uplinks.Add(kv.Value);
            }
            for (int i = 0; i < _staleIntKeys.Count; i++)
                _activeUplinksByMissileId.Remove(_staleIntKeys[i]);

            _staleLongKeys.Clear();
            foreach (var kv in _activePeerJams)
            {
                if (now - kv.Value.Timestamp > 4.0)
                {
                    _staleLongKeys.Add(kv.Key);
                    continue;
                }
                if (peers.Count < maxItems)
                    peers.Add(kv.Value);
            }
            for (int i = 0; i < _staleLongKeys.Count; i++)
                _activePeerJams.Remove(_staleLongKeys[i]);
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            EwDatalinkRelayManager.OnUnitDestroyed(unit);
            _activeUplinksByMissileId.Remove(uid);
            _staleIntKeys.Clear();
            foreach (var entry in _activeUplinksByMissileId)
                if (entry.Value.Guider == unit) _staleIntKeys.Add(entry.Key);
            for (int i = 0; i < _staleIntKeys.Count; i++) _activeUplinksByMissileId.Remove(_staleIntKeys[i]);

            _staleLongKeys.Clear();
            foreach (var kv in _peerJamCache)
            {
                int a = (int)(kv.Key >> 32);
                int b = (int)(kv.Key & 0xFFFFFFFFL);
                if (a == uid || b == uid || (kv.Value.IsRelayed && kv.Value.RelayUnitId == uid))
                    _staleLongKeys.Add(kv.Key);
            }
            for (int i = 0; i < _staleLongKeys.Count; i++)
                _peerJamCache.Remove(_staleLongKeys[i]);

            _staleLongKeys.Clear();
            foreach (var kv in _activePeerJams)
            {
                int a = (int)(kv.Key >> 32);
                int b = (int)(kv.Key & 0xFFFFFFFFL);
                if (a == uid || b == uid)
                    _staleLongKeys.Add(kv.Key);
            }
            for (int i = 0; i < _staleLongKeys.Count; i++)
                _activePeerJams.Remove(_staleLongKeys[i]);
        }

        private static DatalinkEwProfile ResolveMissileLinkProfile(Missile missile, ObjectBase guider, bool isPureRadioCommand)
        {
            if (isPureRadioCommand)
                return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier3_LegacyNarrowband);

            if (CecEwBridge.IsActive)
            {
                EwDatalinkFlags flags = EwDatalinkFlags.None;
                int cecTier = 3;
                if (missile._launchPlatform != null && missile._launchPlatform != guider &&
                    CecEwBridge.TryResolvePairDatalink(missile._launchPlatform, guider, out EwDatalinkFlags pairFlags, out _, out _))
                {
                    flags = pairFlags;
                    CecEwBridge.TryGetPlatformDatalinkInfo(guider, out _, out cecTier);
                }
                else
                {
                    CecEwBridge.TryGetPlatformDatalinkInfo(guider, out flags, out cecTier);
                }

                int missileTier = CecEwBridge.GetMissileCecTier(missile._ap);
                if (missileTier == 0 || missileTier == 3)
                    return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier3_LegacyNarrowband);

                DatalinkEwProfile resolved = DatalinkEwProfile.FromDatalinkStandard(flags, cecTier);
                if (missileTier == 2 && resolved.Tier == DatalinkJamTier.Tier1_DirectionalLpi)
                    return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier2_FhssTactical);

                return resolved;
            }

            // Vanilla fallback without CecMod
            SensorSystemRadar r = missile._guidingRadarSystem;
            if (r?._radar?._rp != null)
            {
                CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, r._type == SensorSystemRadar.RadarType.Targeting);
                if (meta != null)
                {
                    if (meta.Profile.Tier == RadarEccmTier.AESA || meta.Profile.Tier == RadarEccmTier.LPI)
                        return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier1_DirectionalLpi);
                    if (meta.Profile.Tier == RadarEccmTier.PESA)
                        return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier2_FhssTactical);
                }
            }
            return DatalinkEwProfile.FromTier(DatalinkJamTier.Tier3_LegacyNarrowband);
        }

        private static uint ResolveMissileLinkBandMask(
            Missile missile,
            ObjectBase guider,
            DatalinkJamTier tier,
            bool isPureRadioCommand)
        {
            uint mask = 0u;
            if (missile._guidingRadarSystem?._radar?._rp != null)
            {
                Globals.Frequency f = missile._guidingRadarSystem._radar._rp._frequency;
                if (f != Globals.Frequency.Undefined)
                    mask |= 1u << (int)f;
            }

            if (isPureRadioCommand)
            {
                if (mask == 0u)
                    mask = (1u << (int)Globals.Frequency.X_Band) | (1u << (int)Globals.Frequency.C_Band);
                return mask;
            }

            EwDatalinkFlags flags = EwDatalinkFlags.None;
            if (CecEwBridge.IsActive)
                CecEwBridge.TryGetPlatformDatalinkInfo(guider, out flags, out _);

            mask |= GetBandMaskForDatalinkFlags(flags, tier);
            return mask;
        }

        internal static uint GetBandMaskForDatalinkFlags(EwDatalinkFlags flags, DatalinkJamTier tier)
        {
            uint mask = 0u;
            if ((flags & (EwDatalinkFlags.Link11 | EwDatalinkFlags.RuNavalTactical | EwDatalinkFlags.Hn900)) != 0)
                mask |= (1u << (int)Globals.Frequency.UHF_Band) | (1u << (int)Globals.Frequency.L_Band);
            if ((flags & (EwDatalinkFlags.Link16 | EwDatalinkFlags.Jsidls | EwDatalinkFlags.Tks2Apd518)) != 0)
                mask |= 1u << (int)Globals.Frequency.L_Band;
            if ((flags & EwDatalinkFlags.RuFortTvm) != 0)
                mask |= (1u << (int)Globals.Frequency.X_Band) | (1u << (int)Globals.Frequency.C_Band);
            if ((flags & EwDatalinkFlags.Usg2Cec) != 0)
                mask |= 1u << (int)Globals.Frequency.C_Band;
            if ((flags & (EwDatalinkFlags.Ttnt | EwDatalinkFlags.Madl | EwDatalinkFlags.Ifdl)) != 0)
                mask |= (1u << (int)Globals.Frequency.Ku_Band) | (1u << (int)Globals.Frequency.X_Band);

            if (mask == 0u)
            {
                if (tier == DatalinkJamTier.Tier1_DirectionalLpi)
                    mask = 1u << (int)Globals.Frequency.C_Band;
                else if (tier == DatalinkJamTier.Tier2_FhssTactical)
                    mask = 1u << (int)Globals.Frequency.L_Band;
                else
                    mask = (1u << (int)Globals.Frequency.UHF_Band) | (1u << (int)Globals.Frequency.L_Band) | (1u << (int)Globals.Frequency.X_Band);
            }
            return mask;
        }

        internal static float ComputeReceiverBandJamLoad(
            Vector3 rxPos,
            Vector3 txPos,
            Taskforce friendlyTf,
            in DatalinkEwProfile profile,
            float linkRangeKm,
            uint linkBandMask)
        {
            List<SensorSystemECM> jammers = EwJammerRegistry.ActiveJammers;
            if (jammers.Count == 0)
                return 0f;

            Vector3 rxToTx = txPos - rxPos;
            float rxToTxLen = rxToTx.magnitude;
            Vector3 rxToTxDir = rxToTxLen > 1e-4f ? rxToTx / rxToTxLen : Vector3.forward;

            float totalLoad = 0f;
            for (int i = 0; i < jammers.Count; i++)
            {
                SensorSystemECM jammer = jammers[i];
                if (jammer == null || EwReceiverModel.InPause(jammer) || jammer._baseObject == null || jammer._baseObject.IsDestroyed)
                    continue;
                if (friendlyTf != null && jammer._baseObject._taskforce == friendlyTf)
                    continue;

                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(jammer, jammer._baseObject, rxPos,
                    out var face, out var ep, out var ecmProfile, out _)) continue;
                if (ep == null || ep._frequencies == null || ep._frequencies.Count == 0)
                    continue;

                bool isOff = jammer.Jams.Value &&
                    (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal);
                float powerKw = isOff ? ep._peakPower : ep._noiseJamPower;
                if (powerKw <= 0f)
                    continue;

                Vector3 jamPos = face.SensorPosition;
                Vector3 jamToRx = rxPos - jamPos;
                float distSq = jamToRx.sqrMagnitude;
                if (distSq > ep._maxRange * ep._maxRange)
                    continue;

                float distUnity = Mathf.Sqrt(distSq);
                float horizon = RadarCalculator.getRadarHorizon(jamPos.y, Mathf.Max(rxPos.y, 0.30f), visual: false, 0f);
                if (distUnity > horizon)
                    continue;

                var mode = isOff ? EwUnitStateManager.GetEffectiveEaMode(jammer._baseObject) : AirborneEaMode.RadarEa;
                var caps = mode == AirborneEaMode.RadarEa ? ecmProfile.Capabilities : EcmCapabilities.C2Attack;

                float bestBandFactor = 0f;
                for (int fIdx = 0; fIdx < ep._frequencies.Count; fIdx++)
                {
                    Globals.Frequency freq = ep._frequencies[fIdx];
                    if ((linkBandMask & (1u << (int)freq)) == 0u)
                        continue;

                    float bf = EwConfig.EnableFiniteBandPower
                        ? EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, jammer._baseObject, freq, in ecmProfile)
                        : 1.0f;
                    bf *= C2AttackMath.GetCommsJamMultiplier(caps, mode, ecmProfile.C2PowerScale,
                        EwUnitStateManager.IsPrimaryC2Frequency(freq));
                    if (bf > bestBandFactor)
                        bestBandFactor = bf;
                }

                if (bestBandFactor <= 0f)
                    continue;

                float jamOffAxisDeg = 0f;
                float halfFov = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                if (isOff && distUnity > 1e-4f)
                {
                    EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(jammer, jammer._baseObject, rxPos, halfFov, out _, out jamOffAxisDeg);
                }
                else if (!isOff)
                {
                    halfFov = 180f;
                }

                float jamFromLinkAxisDeg = 0f;
                if (distUnity > 1e-4f)
                {
                    Vector3 rxToJamDir = -jamToRx / distUnity;
                    float dotRx = Mathf.Clamp(Vector3.Dot(rxToTxDir, rxToJamDir), -1f, 1f);
                    jamFromLinkAxisDeg = Mathf.Acos(dotRx) * RadToDeg;
                }

                float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                    face, jammer._baseObject, in ecmProfile, rxPos, includeBankAnd3D: true, out float clampedPeakKw);
                float effPowerKw = isOff ? clampedPeakKw : powerKw;
                float jamRangeKm = distUnity * (float)(EwPhysicsMath.UnityToMeters / 1000.0);

                totalLoad += NetworkEwMath.ComputeDatalinkJamLoad(
                    in profile,
                    linkRangeKm,
                    jamRangeKm,
                    effPowerKw,
                    ep._gainFactor,
                    bestBandFactor,
                    combinedMult,
                    ecmProfile.Architecture,
                    jamOffAxisDeg,
                    halfFov,
                    jamFromLinkAxisDeg);
            }

            return totalLoad;
        }

        private static Vector3 GetJammerAimDir3D(SensorSystemECM ecm, ObjectBase owner)
        {
            if (ecm._geoPositionTargeted)
            {
                Vector3 dir = GeoPosition.getDirection(ecm._associatedTargetPosition, owner._geoPosition);
                if (dir.sqrMagnitude > 1e-4f)
                    return dir.normalized;
            }
            else if (ecm._associatedTarget != null && !ecm._associatedTarget.IsDestroyed)
            {
                Vector3 dir = ecm._associatedTarget.transform.position - ecm.SensorPosition;
                if (dir.sqrMagnitude > 1e-4f)
                    return dir.normalized;
            }

            float rad = ecm.HeadingOfJam.Value * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        private static long MakePairKey(int id1, int id2)
        {
            int min = id1 < id2 ? id1 : id2;
            int max = id1 < id2 ? id2 : id1;
            return ((long)min << 32) | (uint)max;
        }
    }
}
