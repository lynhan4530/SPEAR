#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    internal static partial class CecCapability
    {
        public static Func<ObjectBase, bool> ExternalRelayEnabledCheck;
        public static Func<ObjectBase, ObjectBase, float, bool> ExternalDirectHopJammedCheck;
        internal static Func<ObjectBase, ObjectBase, ObjectBase, DatalinkStandard, float> ExternalRouteLoad;
        internal static Action<ObjectBase, ObjectBase, ObjectBase, DatalinkStandard> ExternalRouteUsed;
        internal static Action ExternalRelayStateInvalidated;

        private struct RouteCache
        {
            internal ObjectBase Relay;
            internal double Until;
            internal float Factor, HubFactor;
        }

        private static readonly Dictionary<(int, int, DatalinkStandard), RouteCache> Routes = new(2048);
        private static readonly Dictionary<(int, int), RouteCache> LocalSlots = new(512);
        private static double _lastRouteTime;

        internal static void InvalidateRelayChoices() => Routes.Clear();

        internal static void NotifyDamageStateChanged()
        {
            Routes.Clear();
            ExternalRelayStateInvalidated?.Invoke();
        }

        internal static void ResetRelays()
        {
            Routes.Clear();
            LocalSlots.Clear();
            ProfileKeys.Clear();
            _lastRouteTime = 0;
        }

        public static CecRelayTier GetRelayTier(ObjectBase unit)
        {
            if (unit?._obp == null || unit._obp._isCivilian || unit._type == ObjectBase.ObjectType.Decoy ||
                unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)) return CecRelayTier.None;
            var p = GetPlatformProfile(unit);
            var tier = CecRelayMath.ClassifyRelayTierFromMetadata(unit is Aircraft, unit is Helicopter,
                unit is Vessel, p.IsGateway, p.CecTier, unit._obp._objectIniName);
            if (unit is Aircraft && tier != CecRelayTier.TierA_DedicatedAirGateway &&
                CecRelayMath.ClassifyRelayTierFromMetadata(true, false, false, p.IsGateway, p.CecTier, p.DisplayName)
                    == CecRelayTier.TierA_DedicatedAirGateway) return CecRelayTier.TierA_DedicatedAirGateway;
            return tier;
        }

        public static bool IsEligibleRelayNode(ObjectBase unit) =>
            unit != null && !unit.IsDestroyed && !unit.isSubmerged() &&
            !(unit is Aircraft ac && !ac._isInFlight) && !(unit is Helicopter helo && !helo._isInFlight) &&
            GetRelayTier(unit) != CecRelayTier.None && !CecModuleSimulation.BlocksSender(unit) &&
            (ExternalRelayEnabledCheck != null ? ExternalRelayEnabledCheck(unit) : !unit.Emcon.Value);

        private static bool IsEndpointGateway(ObjectBase unit, PlatformProfile profile)
            => profile.IsGateway && IsEligibleRelayNode(unit);

        public static float GetDirectReachForStandardUnity(ObjectBase p1, ObjectBase p2, DatalinkStandard std)
        {
            if (!CecConfig.RealisticDatalinkHorizon) return LegacyReach(p1, p2);
            if (p1 == null || p2 == null || std == DatalinkStandard.None ||
                CecModuleSimulation.IsOffline(p1) || CecModuleSimulation.IsOffline(p2)) return -1;
            bool ships = p1 is Vessel && p2 is Vessel;
            float cap = Mathf.Max(GetMaxDatalinkRange(p1), GetMaxDatalinkRange(p2));
            float horizon = cap;
            if (!CecRelayMath.IsSatcom(std) && (!ships || CecRelayMath.IsStrictLosMicrowave(std) || CecRelayMath.IsStrictLosTactical(std)))
            {
                float a = DatalinkMastHeight(p1, false), b = DatalinkMastHeight(p2, false);
                if (a < 0 || b < 0) return -1;
                horizon = Mathf.Min(cap, RadarCalculator.getRadarHorizon(Mathf.Max(a, MinDatalinkMastUnity),
                    Mathf.Max(b, MinDatalinkMastUnity), false, Utils.TerrainAltForHorizon(p1, p2)));
            }
            return CecRelayMath.Reach(std, ships, horizon, CecModuleSimulation.PairFactor(p1, p2), false, cap);
        }

        public static bool ArePlatformsInDirectDatalinkReach(ObjectBase p1, ObjectBase p2, float linkDist, DatalinkStandard std)
            => linkDist >= 0 && !CecModuleSimulation.BlocksSender(p2) &&
               linkDist <= GetDirectReachForStandardUnity(p1, p2, std);

        private static float DirectMaximum(ObjectBase a, ObjectBase b)
        {
            if (a == null || b == null) return -1;
            var common = GetPlatformProfile(a).Datalinks & GetPlatformProfile(b).Datalinks;
            if ((CecRelayMath.IsStrictLosTactical(common) || CecRelayMath.IsSatcom(GetPlatformProfile(a).Datalinks | GetPlatformProfile(b).Datalinks)) &&
                HasSatcomTransceiver(a) && HasSatcomTransceiver(b))
                return GetDirectReachForStandardUnity(a, b, DatalinkStandard.SatcomUplink);
            var hf = common & (DatalinkStandard.Link11 | DatalinkStandard.Hn900 | DatalinkStandard.RuNavalTactical);
            return GetDirectReachForStandardUnity(a, b, hf != 0 ? hf : DatalinkStandard.Link16);
        }

        private static (int, int) Pair(ObjectBase a, ObjectBase b) => a.UniqueID < b.UniqueID
            ? (a.UniqueID, b.UniqueID) : (b.UniqueID, a.UniqueID);

        private static void CommitRoute(ObjectBase a, ObjectBase b, ObjectBase r, DatalinkStandard std)
        {
            if (ExternalRouteUsed != null) ExternalRouteUsed(a, b, r, std);
            else LocalSlots[Pair(a, b)] = new RouteCache { Relay = r, Until = GameTime.missionElapsedTime + 2 };
        }

        internal static bool SupportsRelay(ObjectBase a, ObjectBase b, ObjectBase r, DatalinkStandard standard)
        {
            var profile = GetPlatformProfile(r);
            if (CecRelayMath.IsSatcom(standard) || standard == 0 ||
                (GetPlatformProfile(a).Datalinks & standard) == 0 || (GetPlatformProfile(b).Datalinks & standard) == 0) return false;
            if ((standard & (DatalinkStandard.Madl | DatalinkStandard.Ifdl)) != 0 && !profile.IsGateway) return false;
            var links = profile.Datalinks & standard;
            if ((links & GetPlatformProfile(a).Datalinks) != 0 && (links & GetPlatformProfile(b).Datalinks) != 0)
                return true;
            // A translating gateway can terminate the stealth leg on its other local protocol.
            return profile.IsGateway && links != 0 && (standard & (DatalinkStandard.Madl | DatalinkStandard.Ifdl)) != 0;
        }

        private static bool HasLocalSlot(ObjectBase a, ObjectBase b, ObjectBase r)
        {
            if (ExternalRouteLoad != null) return true;
            int count = 0;
            var pair = Pair(a, b);
            foreach (var slot in LocalSlots)
                if (slot.Value.Until > _lastRouteTime && slot.Value.Relay == r && slot.Key != pair) count++;
            return count < CecRelayMath.GetRelayMaxConcurrentLinks(GetRelayTier(r));
        }

        public static bool TryFindOthRelay(ObjectBase p1, ObjectBase p2, DatalinkStandard requiredStd, out ObjectBase bestRelay)
        {
            bestRelay = null;
            var tf = p1?._taskforce;
            if (!CecConfig.EnableOthDatalinkRelay || tf == null || p2 == null || p2._taskforce != tf ||
                p1 == p2 || p1.IsDestroyed || p2.IsDestroyed || CecModuleSimulation.BlocksSender(p2)) return false;
            double now = GameTime.missionElapsedTime;
            if (now < _lastRouteTime) ResetRelays();
            _lastRouteTime = now;
            var (lo, hi) = Pair(p1, p2);
            var key = (lo, hi, requiredStd);
            float factor = CecModuleSimulation.PairFactor(p1, p2);
            if (Routes.TryGetValue(key, out var cached) && cached.Until > now && cached.Factor == factor)
            {
                var r = cached.Relay;
                if (ReferenceEquals(r, null)) return false;
                if (IsEligibleRelayNode(r) && r._taskforce == tf && CecModuleSimulation.GetState(r).Factor == cached.HubFactor &&
                    HasLocalSlot(p1, p2, r) && (ExternalRouteLoad == null || ExternalRouteLoad(p1, p2, r, requiredStd) < 1))
                {
                    bestRelay = r;
                    return true;
                }
            }

            float score = float.PositiveInfinity;
            for (int group = 0; group < 3; group++)
            {
                var units = group == 0 ? tf._taskforceAircraft : group == 1 ? tf._taskforceHelicopters : tf._taskforceVessels;
                if (units == null) continue;
                for (int i = 0; i < units.Count; i++)
                {
                    var r = units[i];
                    if (r == p1 || r == p2 || !IsEligibleRelayNode(r) || r._taskforce != tf || !SupportsRelay(p1, p2, r, requiredStd)
                        || !HasLocalSlot(p1, p2, r)) continue;
                    float d1 = HorizontalDistance(p1.transform.position, r.transform.position);
                    float d2 = HorizontalDistance(p2.transform.position, r.transform.position);
                    if (!ArePlatformsInDirectDatalinkReach(p1, r, d1, requiredStd) ||
                        !ArePlatformsInDirectDatalinkReach(r, p2, d2, requiredStd)) continue;
                    float load = ExternalRouteLoad?.Invoke(p1, p2, r, requiredStd) ?? 0;
                    if (load >= 1 || (ExternalRouteLoad == null && ExternalDirectHopJammedCheck != null &&
                        (ExternalDirectHopJammedCheck(p1, r, d1) || ExternalDirectHopJammedCheck(r, p2, d2)))) continue;
                    float candidate = CecRelayMath.ComputeRelayScore(load, GetRelayTier(r), (d1 + d2) / 27.559496f);
                    if (CecRelayMath.Prefer(candidate, r.UniqueID, score, bestRelay?.UniqueID ?? int.MaxValue))
                    {
                        bestRelay = r;
                        score = candidate;
                    }
                }
            }
            Routes[key] = new RouteCache { Relay = bestRelay, Until = now + .5, Factor = factor,
                HubFactor = CecModuleSimulation.GetState(bestRelay).Factor };
            return bestRelay != null;
        }
    }
}
