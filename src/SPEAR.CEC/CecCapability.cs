#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    /// <summary>
    /// Real-world Cooperative Engagement Capability (CEC), NIFC-CA, NATO Link 16 / Link 11,
    /// Soviet/Russian Fort/Poliment-Redut/Zaslon/TKS-2, and PLA/PLAN JSIDLS/HN-900 multi-tier
    /// qualification and combat datalink network engine for Sea Power.
    /// </summary>
    internal static partial class CecCapability
    {
        [Flags]
        public enum CecNetwork
        {
            None = 0,
            /// <summary>USN / JMSDF / RAN / ROKN / RCN / Spanish AEGIS, AN/USG-2B CEC &amp; NIFC-CA.</summary>
            UsAlliedNaval = 1 << 0,
            /// <summary>NATO / European APAR (ICWI), PAAMS (SAMPSON / EMPAR / MFRA / Herakles / Sea Fire 500) &amp; Link 16.</summary>
            NatoEuroNaval = 1 << 1,
            /// <summary>Soviet / Russian Fort (S-300F/FM), Poliment-Redut (5P-20K), Shtil-1 &amp; A-50/Ka-31 network.</summary>
            RuNaval = 1 << 2,
            /// <summary>PLA / PLAN Integrated Naval Datalink ("A-Shoot-B-Guide": Type 346/A/B, KJ-500/600/3000, Z-18J).</summary>
            PlanNaval = 1 << 3,
            /// <summary>US / NATO Air-to-Air Link 16 / MADL / IFDL &amp; AWACS cooperative guidance.</summary>
            UsNatoAir = 1 << 4,
            /// <summary>Soviet / Russian APD-518 / AK-RLDN (MiG-31 Zaslon, Su-35/Su-57, A-50 Shmel).</summary>
            RuAirZaslon = 1 << 5,
            /// <summary>PLA Air-to-Air &amp; AWACS "A-Shoot-B-Guide" (J-20, J-16, J-15T/D, J-35, KJ-500/2000/3000).</summary>
            PlaAir = 1 << 6,

            WesternJoint = UsAlliedNaval | NatoEuroNaval | UsNatoAir,
            RuJoint = RuNaval | RuAirZaslon,
            PlaJoint = PlanNaval | PlaAir
        }

        private static readonly ConditionalWeakTable<WeaponSystem, HashSet<SensorSystem>> _injectedSensors =
            new ConditionalWeakTable<WeaponSystem, HashSet<SensorSystem>>();

        private static readonly ConditionalWeakTable<WeaponSystem, HashSet<string>> _injectedExternalNames =
            new ConditionalWeakTable<WeaponSystem, HashSet<string>>();

        private sealed class ConsortRefreshState
        {
            public double NextRefreshTime;
            public int ConsortVersion;
            public AmmunitionParameters LastSyncedAp;
            public int LastSyncedVersion = -1;
            public double LastSyncTime = -1000.0;
        }

        private static readonly ConditionalWeakTable<WeaponSystem, ConsortRefreshState> _consortRefreshStates =
            new ConditionalWeakTable<WeaponSystem, ConsortRefreshState>();

        private readonly struct LorCacheKey : IEquatable<LorCacheKey>
        {
            public readonly int ShooterUid;
            public readonly int TargetUid;
            public readonly int AmmoHash;

            public LorCacheKey(int shooterUid, int targetUid, int ammoHash)
            {
                ShooterUid = shooterUid;
                TargetUid = targetUid;
                AmmoHash = ammoHash;
            }

            public bool Equals(LorCacheKey other) =>
                ShooterUid == other.ShooterUid && TargetUid == other.TargetUid && AmmoHash == other.AmmoHash;

            public override bool Equals(object obj) => obj is LorCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = ShooterUid;
                    h = (h * 397) ^ TargetUid;
                    h = (h * 397) ^ AmmoHash;
                    return h;
                }
            }
        }

        private struct LorCacheEntry
        {
            public double Time;
            public int Gen;
            public bool Result;
        }

        private struct SightCacheEntry
        {
            public double Time;
            public int RadarStateMask;
            public bool CanSee;
        }

        private const double LorCacheTtlSec = 0.25;
        private const double CooperatorSightCacheTtlSec = 0.30;
        private const int MaxDynamicCacheEntries = 2048;

        private static readonly Dictionary<LorCacheKey, LorCacheEntry> _lorCache =
            new Dictionary<LorCacheKey, LorCacheEntry>(256);

        private static readonly Dictionary<long, SightCacheEntry> _cooperatorSightCache =
            new Dictionary<long, SightCacheEntry>(256);

        private static readonly List<SensorSystem> _staleAmmoSensors = new List<SensorSystem>(8);
        private static int _cecCacheGen;
        private static double _cecCacheLastTime = double.NegativeInfinity;

        internal static void ResetMissionCaches()
        {
            _lorCache.Clear();
            _cooperatorSightCache.Clear();
            _cecCacheGen++;
            _cecCacheLastTime = double.NegativeInfinity;
        }

        internal static void InvalidateDynamicCaches()
        {
            _cooperatorSightCache.Clear();
            _cecCacheGen++;
        }

        private static double CheckCacheClock()
        {
            double now = GameTime.missionElapsedTime;
            if (!double.IsNegativeInfinity(_cecCacheLastTime) && now < _cecCacheLastTime - 0.1)
            {
                _lorCache.Clear();
                _cooperatorSightCache.Clear();
                _cecCacheGen++;
            }
            _cecCacheLastTime = now;
            return now;
        }

        private static bool TryResolveQualifiedDatalink(
            ObjectBase shooter,
            ObjectBase consort,
            float linkDist,
            bool requireTier1OrSatcom)
        {
            if (CecConfig.RealisticDatalinkHorizon)
            {
                InteractionTier interaction = ResolveRoute(
                    shooter, consort, out var s1, out var s2, out _, out var relay, linkDist);
                bool tierOk = requireTier1OrSatcom
                    ? (interaction == InteractionTier.Tier1_FullCec ||
                       interaction == InteractionTier.SatcomGlobal ||
                       interaction == InteractionTier.Tier1_IntraFlightOnly)
                    : interaction != InteractionTier.Incompatible;
                if (!tierOk)
                    return false;
                if (relay != null)
                    CommitRoute(shooter, consort, relay, s1 | s2);
                return true;
            }

            InteractionTier legacyTier = EvaluateInteraction(shooter, consort);
            bool legacyOk = requireTier1OrSatcom
                ? (legacyTier == InteractionTier.Tier1_FullCec ||
                   legacyTier == InteractionTier.SatcomGlobal ||
                   legacyTier == InteractionTier.Tier1_IntraFlightOnly)
                : legacyTier != InteractionTier.Incompatible;
            return legacyOk && linkDist >= 0f && linkDist <= LegacyReach(shooter, consort);
        }

        // =========================================================================================
        // 1. PROFILE RESOLVERS & LOOKUPS ($O(1)$ fast path via CecExternalProfileLoader + CecDataTables)
        // =========================================================================================

        // Avoid repeatedly allocating the stripped "(P2027)" suffix during route scans.
        private static readonly Dictionary<string, string> ProfileKeys = new(4096, StringComparer.Ordinal);
        public static string NormalizeRadarKey(string systemName)
        {
            if (string.IsNullOrEmpty(systemName)) return string.Empty;
            if (!ProfileKeys.TryGetValue(systemName, out var normalized))
                ProfileKeys[systemName] = normalized = CecExternalProfileLoader.NormalizeKey(systemName);
            return normalized;
        }

        public static PlatformProfile GetPlatformProfile(ObjectBase platform)
        {
            if (platform?._obp == null || string.IsNullOrEmpty(platform._obp._objectIniName))
                return PlatformProfile.DefaultTier3;

            string key = NormalizeRadarKey(platform._obp._objectIniName);
            if (CecExternalProfileLoader.TryGetPlatformProfile(key, out var p))
                return p;

            return PlatformProfile.DefaultTier3;
        }

        public static ProfileSourceInfo GetPlatformProfileSource(ObjectBase platform)
        {
            if (platform?._obp == null || string.IsNullOrEmpty(platform._obp._objectIniName))
                return ProfileSourceInfo.DefaultTier3;

            return CecExternalProfileLoader.GetPlatformProfileSource(platform._obp._objectIniName);
        }

        public static RadarProfile GetRadarProfile(SensorSystemRadar radar)
        {
            if (radar == null || string.IsNullOrEmpty(radar._systemName))
                return RadarProfile.DefaultTier3;

            string key = NormalizeRadarKey(radar._systemName);
            if (CecExternalProfileLoader.TryGetRadarProfile(key, out var r))
                return r;

            return RadarProfile.DefaultTier3;
        }

        public static ProfileSourceInfo GetRadarProfileSource(SensorSystem radar)
        {
            if (radar == null || string.IsNullOrEmpty(radar._systemName))
                return ProfileSourceInfo.DefaultTier3;

            return CecExternalProfileLoader.GetRadarProfileSource(radar._systemName);
        }

        public static MissileProfile GetMissileProfile(AmmunitionParameters ap)
        {
            if (ap == null || string.IsNullOrEmpty(ap._ammunitionFileName))
                return MissileProfile.DefaultTier3;

            string key = NormalizeRadarKey(ap._ammunitionFileName);
            if (CecExternalProfileLoader.TryGetMissileProfile(key, out var m))
                return m;

            return MissileProfile.DefaultTier3;
        }

        public static ProfileSourceInfo GetMissileProfileSource(AmmunitionParameters ap)
        {
            if (ap == null || string.IsNullOrEmpty(ap._ammunitionFileName))
                return ProfileSourceInfo.DefaultTier3;

            return CecExternalProfileLoader.GetMissileProfileSource(ap._ammunitionFileName);
        }

        public static bool IsPureCwDishIlluminator(string systemName)
        {
            if (string.IsNullOrEmpty(systemName)) return false;
            string key = NormalizeRadarKey(systemName);
            if (CecExternalProfileLoader.TryGetRadarProfile(key, out var r))
                return r.IsPureCwIlluminator;
            return false;
        }

        public static bool IsSyntheticDatalinkSensor(SensorSystem s)
        {
            if (s == null || string.IsNullOrEmpty(s._systemName)) return false;
            string key = NormalizeRadarKey(s._systemName);
            if (CecExternalProfileLoader.TryGetRadarProfile(key, out var r))
                return r.IsSyntheticDatalink;
            return false;
        }

        /// <summary>
        /// True when <paramref name="s"/> is a non-radar GPS receiver, weapon command radio helper, or air-to-ground guidance pod
        /// (e.g. <c>GPS_Receiver</c>, <c>GPS_Link</c>, <c>ROC_F16V_GPSLink</c>, <c>CMRC_Radio</c>, <c>GuidancePodNoAlignment</c>) that stays ON
        /// during EMCON and must never fake organic air-radar sight or act as a remote air-to-air guider.
        /// </summary>
        public static bool IsNonAirSearchHelperSensor(SensorSystem s)
        {
            if (s == null || string.IsNullOrEmpty(s._systemName)) return false;
            string name = s._systemName;
            return name.IndexOf("GPS_Receiver", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("GPS_Link", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("GPSLink", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("GLONASS", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("CMRC_Radio", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("GuidancePod", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsAwacsRadar(SensorSystem s)
        {
            if (s == null || string.IsNullOrEmpty(s._systemName)) return false;
            string key = NormalizeRadarKey(s._systemName);
            if (CecExternalProfileLoader.TryGetRadarProfile(key, out var r))
                return r.IsAwacs;
            return false;
        }

        public static SarhIllumFamily GetSarhFamily(SensorSystemRadar r)
        {
            if (r == null || string.IsNullOrEmpty(r._systemName)) return SarhIllumFamily.None;
            string key = NormalizeRadarKey(r._systemName);
            if (CecExternalProfileLoader.TryGetRadarProfile(key, out var prof))
                return prof.SarhIllumFamily;
            return SarhIllumFamily.None;
        }

        public static SarhIllumFamily GetRequiredSarhFamily(ObjectBase launcher, WeaponSystem ws = null)
        {
            if (ws?._ammoForEngage?._ap != null)
            {
                var mp = GetMissileProfile(ws._ammoForEngage._ap);
                if (mp.RequiredSarhFamily != SarhIllumFamily.None)
                    return mp.RequiredSarhFamily;
            }

            if (ws?._vwp?._associatedSensors != null)
            {
                foreach (var s in ws._vwp._associatedSensors)
                {
                    if (s is SensorSystemRadar r && s._baseObject == launcher)
                    {
                        var fam = GetSarhFamily(r);
                        if (fam != SarhIllumFamily.None) return fam;
                    }
                }
            }
            if (launcher?._obp?._sensorSystems != null)
            {
                foreach (var s in launcher._obp._sensorSystems)
                {
                    if (s is SensorSystemRadar r)
                    {
                        var fam = GetSarhFamily(r);
                        if (fam != SarhIllumFamily.None) return fam;
                    }
                }
            }
            return SarhIllumFamily.None;
        }

        public static CecNetwork GetSensorNetwork(SensorSystem s)
        {
            if (s == null || string.IsNullOrEmpty(s._systemName)) return CecNetwork.None;
            var prof = s is SensorSystemRadar r ? GetRadarProfile(r) : null;
            if (prof == null || prof.CecTier == CecTier.Tier0) return CecNetwork.None;

            if ((prof.Datalinks & (DatalinkStandard.Usg2Cec | DatalinkStandard.Ttnt | DatalinkStandard.Link16 | DatalinkStandard.Link11 | DatalinkStandard.Ifdl | DatalinkStandard.Madl)) != 0)
                return CecNetwork.WesternJoint;
            if ((prof.Datalinks & (DatalinkStandard.Jsidls | DatalinkStandard.Hn900)) != 0)
                return CecNetwork.PlaJoint;
            if ((prof.Datalinks & (DatalinkStandard.RuFortTvm | DatalinkStandard.Tks2Apd518 | DatalinkStandard.RuNavalTactical)) != 0)
                return CecNetwork.RuJoint;

            return CecNetwork.WesternJoint;
        }

        public static CecNetwork GetPlatformNetwork(ObjectBase platform)
        {
            if (platform == null) return CecNetwork.None;
            var p = GetPlatformProfile(platform);
            if (p.CecTier == CecTier.Tier0) return CecNetwork.None;

            if ((p.Datalinks & (DatalinkStandard.Usg2Cec | DatalinkStandard.Ttnt | DatalinkStandard.Link16 | DatalinkStandard.Link11 | DatalinkStandard.Ifdl | DatalinkStandard.Madl)) != 0)
                return CecNetwork.WesternJoint;
            if ((p.Datalinks & (DatalinkStandard.Jsidls | DatalinkStandard.Hn900)) != 0)
                return CecNetwork.PlaJoint;
            if ((p.Datalinks & (DatalinkStandard.RuFortTvm | DatalinkStandard.Tks2Apd518 | DatalinkStandard.RuNavalTactical)) != 0)
                return CecNetwork.RuJoint;

            return CecNetwork.WesternJoint;
        }

        // =========================================================================================
        // 2. PAIRWISE INTERACTION & FLIGHT ISOLATION
        // =========================================================================================

        public static bool IsSarhMissile(AmmunitionParameters ap)
        {
            if (ap == null) return false;
            if (ap._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming)
                return true;
            var mp = GetMissileProfile(ap);
            return mp.GuidanceFamily == GuidanceFamily.SARH
                || mp.GuidanceFamily == GuidanceFamily.TVM
                || mp.RequiredSarhFamily != SarhIllumFamily.None;
        }

        public static void ForceEnableRadarSynchronous(SensorSystemRadar r)
        {
            if (r == null || r.Inoperable.Value) return;
            if (!r.IsOn.Value)
            {
                r.Enable(allowMessage: false, turnOffAfterEngage: true);
                r.IsOn.Value = true;
                r._wasSetOn = true;
            }
        }

        public static bool HasAwacsRadar(ObjectBase unit)
        {
            var systems = unit?._obp?._sensorSystems;
            if (systems == null) return false;
            for (int i = 0; i < systems.Count; i++)
            {
                if (systems[i] is SensorSystemRadar r && IsAwacsRadar(r))
                    return true;
            }
            return false;
        }

        private static int GetEffectiveInteractionRank(InteractionTier tier)
        {
            return tier switch
            {
                InteractionTier.SatcomGlobal => 6,
                InteractionTier.Tier1_FullCec => 5,
                InteractionTier.Tier1_IntraFlightOnly => 4,
                InteractionTier.Tier2_MidcourseRescue => 3,
                InteractionTier.Tier2_CueOnly => 2,
                InteractionTier.Tier3_TrackRelay => 1,
                _ => 0
            };
        }

        public static InteractionTier ResolveBestDatalinkPair(ObjectBase shooter, ObjectBase consort,
            out DatalinkStandard bestS1, out DatalinkStandard bestS2, out bool usedGateway)
            => ResolveRoute(shooter, consort, out bestS1, out bestS2, out usedGateway, out _);

        internal static InteractionTier ResolveRoute(ObjectBase shooter, ObjectBase consort,
            out DatalinkStandard bestS1, out DatalinkStandard bestS2, out bool usedGateway,
            out ObjectBase relay, float distance = -1f, bool directOnly = false)
        {
            relay = null;
            bestS1 = DatalinkStandard.None;
            bestS2 = DatalinkStandard.None;
            usedGateway = false;

            if (shooter == null || consort == null)
                return InteractionTier.Incompatible;

            var p1 = GetPlatformProfile(shooter);
            var p2 = GetPlatformProfile(consort);

            if (shooter == consort)
            {
                for (int bits = 1; bits <= (int)DatalinkStandard.SatcomUplink; bits <<= 1)
                {
                    var s = (DatalinkStandard)bits;
                    if ((p1.Datalinks & s) == 0) continue;
                    bestS1 = s;
                    bestS2 = s;
                    if (s != DatalinkStandard.SatcomUplink)
                        break;
                }
                return p1.CecTier == CecTier.Tier0 ? InteractionTier.Incompatible :
                    CecRelayMath.IsSatcom(bestS1) ? CecRelayMath.SatelliteTier : InteractionTier.Tier1_FullCec;
            }

            if (p1.CecTier == CecTier.Tier0 || p2.CecTier == CecTier.Tier0)
                return InteractionTier.Incompatible;

            // Pair order is receiver, sender. Only cap existing permissions.
            var receiving = CecModuleSimulation.GetState(shooter);
            var sending = CecModuleSimulation.GetState(consort);
            if (receiving.Offline || !sending.CanSend(p2.CecTier))
                return InteractionTier.Incompatible;

            if (distance < 0) distance = HorizontalDistance(shooter.transform.position, consort.transform.position);
            bool realistic = CecConfig.RealisticDatalinkHorizon;
            bool satellite = CecRelayMath.IsSatcom(p1.Datalinks | p2.Datalinks);
            float losReach = -1f, hfReach = -1f;
            if (!realistic && satellite)
            {
                bestS1 = DatalinkStandard.SatcomUplink;
                bestS2 = DatalinkStandard.SatcomUplink;
                return receiving.Limit(sending.Limit(InteractionTier.SatcomGlobal, p2.CecTier), p1.CecTier);
            }

            bool sameFlight = IsSameFlightGroup(shooter, consort);
            bool hasAwacs = (p1.Datalinks & p2.Datalinks & DatalinkStandard.Tks2Apd518) != 0 &&
                (HasAwacsRadar(shooter) || HasAwacsRadar(consort));
            bool hasGateway = !directOnly && !realistic && TaskforceHasActiveGateway(shooter._taskforce, shooter, consort);
            bool tacticalFallback = false;
            bool involvesStealthLink = ((p1.Datalinks | p2.Datalinks) & (DatalinkStandard.Madl | DatalinkStandard.Ifdl)) != 0;

            InteractionTier bestTier = InteractionTier.Incompatible;
            int bestRank = 0;

            for (int bits1 = 1; bits1 <= (int)DatalinkStandard.SatcomUplink; bits1 <<= 1)
            {
                var s1 = (DatalinkStandard)bits1;
                if ((p1.Datalinks & s1) == 0) continue;
                for (int bits2 = 1; bits2 <= (int)DatalinkStandard.SatcomUplink; bits2 <<= 1)
                {
                    var s2 = (DatalinkStandard)bits2;
                    if ((p2.Datalinks & s2) == 0) continue;
                    InteractionTier raw = CecDataTables.QueryDatalinkMatrix(s1, s2);
                    if (realistic && (raw == InteractionTier.GatewayRequired ||
                        (raw == InteractionTier.Tier1_IntraFlightOnly && !sameFlight && (s1 == DatalinkStandard.Madl || s1 == DatalinkStandard.Ifdl))))
                        hasGateway = !directOnly && (IsEndpointGateway(shooter, p1) || IsEndpointGateway(consort, p2) ||
                            TryFindOthRelay(shooter, consort, s1 | s2, out _));
                    InteractionTier effective = raw;
                    bool pairUsedGw = false;

                    if (raw == InteractionTier.Tier1_IntraFlightOnly)
                    {
                        // TKS-2 / APD-518 links Russian fighters with A-50U AWACS across flight groups
                        bool tksAwacsLink = s1 == DatalinkStandard.Tks2Apd518 && s2 == DatalinkStandard.Tks2Apd518 && hasAwacs;
                        bool stealthGatewayBridge = !sameFlight
                            && hasGateway
                            && (s1 == DatalinkStandard.Madl || s1 == DatalinkStandard.Ifdl)
                            && s1 == s2;

                        if (tksAwacsLink)
                        {
                            effective = InteractionTier.Tier1_FullCec;
                        }
                        else if (sameFlight)
                        {
                            effective = InteractionTier.Tier1_IntraFlightOnly;
                        }
                        else if (stealthGatewayBridge)
                        {
                            effective = InteractionTier.Tier1_FullCec;
                            pairUsedGw = true;
                        }
                        else
                        {
                            effective = InteractionTier.Incompatible;
                        }
                    }
                    else if (raw == InteractionTier.GatewayRequired)
                    {
                        if (hasGateway)
                        {
                            effective = InteractionTier.Tier1_FullCec;
                            pairUsedGw = true;
                        }
                        else
                        {
                            effective = InteractionTier.Tier2_CueOnly;
                        }
                    }
                    else if (raw == InteractionTier.Tier2_MidcourseRescue
                             && s1 == DatalinkStandard.Link16 && s2 == DatalinkStandard.Link16
                             && p1.CecTier == CecTier.Tier1 && p2.CecTier == CecTier.Tier1
                             && !involvesStealthLink)
                    {
                        // Tier 1 Link 16 platforms (e.g. GlobalEye, Eurofighter, Rafale Late, JAS-39, KF-21)
                        // Stealth MADL/IFDL platforms (F-35/F-22) must NOT bypass intra-flight isolation or gateway rules via Link 16.
                        effective = InteractionTier.Tier1_FullCec;
                    }

                    if (effective == InteractionTier.Incompatible || effective == InteractionTier.SatcomGlobal) continue;
                    var standard = s1 | s2;
                    bool hf = CecRelayMath.IsHfGroundwave(standard) && !CecRelayMath.IsStrictLosMicrowave(standard)
                        && !CecRelayMath.IsStrictLosTactical(standard);
                    ref float reach = ref (hf ? ref hfReach : ref losReach);
                    if (realistic && reach < 0) reach = GetDirectReachForStandardUnity(shooter, consort, standard);
                    bool direct = !realistic || distance <= reach;
                    ObjectBase via = null;
                    if (!direct || (realistic && pairUsedGw && !IsEndpointGateway(shooter, p1) && !IsEndpointGateway(consort, p2)))
                    {
                        tacticalFallback |= CecRelayMath.IsStrictLosTactical(standard) && !CecRelayMath.IsStrictLosMicrowave(standard);
                        if (directOnly || GetEffectiveInteractionRank(effective) * 2 < bestRank ||
                            !TryFindOthRelay(shooter, consort, standard, out via)) continue;
                    }

                    int rank = GetEffectiveInteractionRank(effective) * 2 + (via == null ? 1 : 0);
                    bool isBetter = rank > bestRank
                        || (rank == bestRank && rank > 0 && s1 == s2 && bestS1 != bestS2)
                        || (rank == bestRank && rank > 0 && !pairUsedGw && usedGateway);

                    if (isBetter)
                    {
                        bestRank = rank;
                        bestTier = effective;
                        bestS1 = s1;
                        bestS2 = s2;
                        usedGateway = pairUsedGw;
                        relay = via;
                    }
                }
            }

            if (realistic && !directOnly && bestTier == InteractionTier.Incompatible &&
                (satellite || tacticalFallback) && HasSatcomTransceiver(shooter) && HasSatcomTransceiver(consort) &&
                ArePlatformsInDirectDatalinkReach(shooter, consort, distance, DatalinkStandard.SatcomUplink))
            {
                bestS1 = bestS2 = DatalinkStandard.SatcomUplink;
                bestTier = CecRelayMath.SatelliteTier;
            }
            return receiving.Limit(sending.Limit(bestTier, p2.CecTier), p1.CecTier);
        }

        public static InteractionTier EvaluateInteraction(ObjectBase shooter, ObjectBase consort)
        {
            if (shooter == null || consort == null || shooter == consort)
                return InteractionTier.Incompatible;

            return ResolveBestDatalinkPair(shooter, consort, out _, out _, out _);
        }

        public static bool IsSameFlightGroup(ObjectBase a1, ObjectBase a2)
        {
            if (a1 == null || a2 == null) return false;
            if (a1 == a2) return true;
            if (!(a1 is Aircraft ac1) || !(a2 is Aircraft ac2)) return false;

            if (ac1.Formation != null && !ac1.Formation._isDisbanded && ac1.Formation == ac2.Formation)
                return true;

            ObjectBase leader1 = ac1.ActiveFormationLeader ?? ac1.Formation?.LeaderStation?.UnitObject;
            ObjectBase leader2 = ac2.ActiveFormationLeader ?? ac2.Formation?.LeaderStation?.UnitObject;

            if (leader1 != null && !leader1.IsDestroyed && (leader1 == ac2 || (leader2 != null && !leader2.IsDestroyed && leader1 == leader2)))
                return true;

            if (leader2 != null && !leader2.IsDestroyed && leader2 == ac1)
                return true;

            return false;
        }

        private static bool IsGatewayInRadioReach(ObjectBase gw, ObjectBase peer)
        {
            if (!IsEligibleRelayNode(gw) || CecModuleSimulation.IsOffline(peer))
                return false;
            if (gw == null || peer == null || gw == peer)
                return true;

            if (CecConfig.RealisticDatalinkHorizon)
                return ArePlatformsInDirectDatalinkReach(peer, gw, HorizontalDistance(gw.transform.position, peer.transform.position), DatalinkStandard.Link16);
            if ((gw is Vessel && peer is Vessel) || HasSatcomTransceiver(gw) || HasSatcomTransceiver(peer))
                return CecModuleSimulation.PairFactor(gw, peer) >= 1f ||
                    HorizontalDistance(gw.transform.position, peer.transform.position) <= ScaledReach(gw, peer, float.PositiveInfinity);

            // A quiet radar alone does not imply EMCON.
            float hGw = DatalinkMastHeight(gw, requireRadarOn: false);
            float hPeer = DatalinkMastHeight(peer, requireRadarOn: false);
            if (hGw < 0f || hPeer < 0f)
                return false;

            float dist = HorizontalDistance(gw.transform.position, peer.transform.position);
            return dist <= ComputeHorizonReachUnity(gw, peer, hGw, hPeer);
        }

        public static bool TaskforceHasActiveGateway(Taskforce tf, ObjectBase shooter = null, ObjectBase consort = null)
        {
            if (tf == null) return false;

            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    if (tf._taskforceAircraft[i] is Aircraft ac
                        && !ac.IsDestroyed
                        && ac._isInFlight
                        && GetPlatformProfile(ac).IsGateway
                        && IsGatewayInRadioReach(ac, shooter)
                        && IsGatewayInRadioReach(ac, consort))
                    {
                        return true;
                    }
                }
            }

            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                {
                    var v = tf._taskforceVessels[i];
                    if (v != null && !v.IsDestroyed && GetPlatformProfile(v).IsGateway
                        && IsGatewayInRadioReach(v, shooter) && IsGatewayInRadioReach(v, consort))
                        return true;
                }
            }

            return false;
        }

        // =========================================================================================
        // 3. RANGE & HORIZON PHYSICS
        // =========================================================================================

        internal const float MinDatalinkMastUnity = 0.30f; // ~20.2 m (~66 ft) in Unity Y units (1 unit = 67.200065 m)

        private static float ComputeHorizonReachUnity(ObjectBase p1, ObjectBase p2, float h1, float h2)
        {
            float horizon = RadarCalculator.getRadarHorizon(
                Mathf.Max(h1, MinDatalinkMastUnity), Mathf.Max(h2, MinDatalinkMastUnity), visual: false, 0f);
            float maxInstrumented = Mathf.Max(GetMaxDatalinkRange(p1), GetMaxDatalinkRange(p2));
            return ScaledReach(p1, p2, Mathf.Min(horizon, maxInstrumented));
        }

        private static float ScaledReach(ObjectBase p1, ObjectBase p2, float baseline)
        {
            if (p1 == p2) return baseline;
            return CecAvailability.Range(baseline, Mathf.Max(GetMaxDatalinkRange(p1), GetMaxDatalinkRange(p2)),
                CecModuleSimulation.PairFactor(p1, p2));
        }

        private static float LegacyReach(ObjectBase p1, ObjectBase p2)
        {
            if (p1 == null || p2 == null) return -1f;
            if (p1 != p2 && (CecModuleSimulation.IsOffline(p1) || CecModuleSimulation.BlocksSender(p2))) return -1f;
            float h1 = DatalinkMastHeight(p1, requireRadarOn: false);
            float h2 = DatalinkMastHeight(p2, requireRadarOn: true);
            if (h1 < 0f || h2 < 0f) return -1f;

            if ((p1 is Vessel && p2 is Vessel) || HasSatcomTransceiver(p1) || HasSatcomTransceiver(p2))
                return CecRelayMath.Reach(DatalinkStandard.None, false, 0, CecModuleSimulation.PairFactor(p1, p2),
                    true, Mathf.Max(GetMaxDatalinkRange(p1), GetMaxDatalinkRange(p2)));

            return ComputeHorizonReachUnity(p1, p2, h1, h2);
        }

        public static bool ArePlatformsInDatalinkReach(ObjectBase p1, ObjectBase p2, float linkDist)
        {
            if (p1 == null || p2 == null) return false;
            if (p1 == p2) return true;
            if (!CecConfig.RealisticDatalinkHorizon)
                return linkDist >= 0 && linkDist <= LegacyReach(p1, p2);
            if (ResolveRoute(p1, p2, out var s1, out var s2, out _, out var relay, linkDist) == InteractionTier.Incompatible)
                return false;
            if (relay != null) CommitRoute(p1, p2, relay, s1 | s2);
            return true;
        }

        /// <summary>
        /// Returns maximum cooperative datalink reach between <paramref name="p1"/> and
        /// <paramref name="p2"/> in nautical miles (<c>+Infinity</c> for unlimited direct links,
        /// <c>0</c> if either platform lacks an eligible antenna).
        /// </summary>
        public static float GetDatalinkMaxReachNm(ObjectBase p1, ObjectBase p2)
        {
            float maxReach = CecConfig.RealisticDatalinkHorizon ? DirectMaximum(p1, p2) : LegacyReach(p1, p2);
            if (maxReach < 0f) return 0f;
            return float.IsPositiveInfinity(maxReach) ? float.PositiveInfinity : maxReach * 0.036285132f;
        }

        public static float GetMaxDatalinkRange(ObjectBase p)
        {
            if (p == null) return 0f;
            if (p is Aircraft || p is Helicopter)
                return 300f * 27.559496f; // ~300 nmi in Unity world units
            return 150f * 27.559496f; // ~150 nmi surface LOS cap
        }

        public static bool HasSatcomTransceiver(ObjectBase p)
        {
            if (p == null) return false;
            var prof = GetPlatformProfile(p);
            if ((prof.Datalinks & DatalinkStandard.SatcomUplink) != 0) return true;

            var systems = p._obp?._sensorSystems;
            if (systems != null)
            {
                for (int i = 0; i < systems.Count; i++)
                {
                    var sys = systems[i];
                    if (sys == null || sys.IsDestroyed || sys.Inoperable.Value) continue;
                    string sysName = sys._systemName;
                    if (!string.IsNullOrEmpty(sysName) &&
                        sysName.IndexOf("SATCOM", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            return false;
        }

        public static float DatalinkMastHeight(ObjectBase platform, bool requireRadarOn)
        {
            var systems = platform?._obp?._sensorSystems;
            if (systems == null) return -1f;

            float best = -1f;
            for (int i = 0; i < systems.Count; i++)
            {
                if (!(systems[i] is SensorSystemRadar r)) continue;
                if (IsNonAirSearchHelperSensor(r) || IsSyntheticDatalinkSensor(r)) continue;
                if (r.Inoperable.Value || r._radar?._rp == null || r._mountObject == null) continue;
                if (requireRadarOn && !r.IsOn.Value) continue;

                var rProf = GetRadarProfile(r);
                if (r._radar._rp._hasDataLink || rProf.CecTier != CecTier.Tier0 || rProf.Datalinks != DatalinkStandard.None || rProf.IsSyntheticDatalink)
                {
                    float y = r._mountObject.transform.position.y;
                    if (platform != null && y - platform.transform.position.y > 5f) continue;
                    if (y > best) best = y;
                }
            }

            if (best < 0f && platform != null && (platform is Aircraft || platform is Helicopter || platform is Vessel))
            {
                best = Mathf.Max(platform.transform.position.y, MinDatalinkMastUnity);
            }

            return best;
        }

        public static bool InLinkHorizon(float nearAntennaY, float farAntennaY, float horizontalDist)
        {
            float horizon = RadarCalculator.getRadarHorizon(
                Mathf.Max(nearAntennaY, MinDatalinkMastUnity), Mathf.Max(farAntennaY, MinDatalinkMastUnity), visual: false, 0f);
            return horizontalDist <= horizon;
        }

        /// <summary>
        /// Checks whether a radar's domain role can physically guide or update a missile of the given
        /// <see cref="Ammunition.Target"/> domain. Surface-only radars cannot guide AAW missiles and
        /// air-only radars cannot guide ASuW missiles.
        /// </summary>
        public static bool CanRadarRoleGuideTargetType(RadarParameters.Role role, Ammunition.Target targetType)
        {
            if (targetType == Ammunition.Target.AAW && role == RadarParameters.Role.Surface)
                return false;
            if (targetType == Ammunition.Target.ASuW && role == RadarParameters.Role.Air)
                return false;
            return true;
        }

        /// <summary>
        /// Returns true when an airborne target's altitude satisfies a radar's Unity-unit
        /// <c>_minAltitude</c> / <c>_maxAltitude</c> bounds. Non-positive values mean unset
        /// (matching vanilla <see cref="SensorSystemRadar"/> sentinel behavior).
        /// </summary>
        public static bool IsWithinRadarAltitudeBounds(
            float minAltitudeUnity,
            float maxAltitudeUnity,
            float targetAltitudeOverClutterUnity,
            float targetWorldYUnity)
        {
            if (minAltitudeUnity > 0f && targetAltitudeOverClutterUnity < minAltitudeUnity)
                return false;
            if (maxAltitudeUnity > 0f && targetWorldYUnity > maxAltitudeUnity)
                return false;
            return true;
        }

        /// <summary>
        /// Ranks eligible mid-course handoff radars so purpose-built MFR/datalink nodes and AWACS
        /// are preferred over fighter/FCR directed-search dishes, which in turn beat plain rotating
        /// search radars. Distance to target breaks ties within the same priority tier.
        /// </summary>
        public static int GetHandoffRadarPriority(
            SensorSystemRadar.RadarType radarType,
            bool isMfr,
            bool isSyntheticDatalink,
            bool isAwacs)
        {
            if (isMfr || isSyntheticDatalink)
                return 4;
            if (isAwacs)
                return 3;
            if (radarType == SensorSystemRadar.RadarType.DirectedSearch
                || radarType == SensorSystemRadar.RadarType.Targeting)
                return 2;
            return 1;
        }

        public static bool RadarCanSee(SensorSystemRadar r, ObjectBase obj)
        {
            var mount = r?._mountObject;
            var rp = r?._radar?._rp;
            if (mount == null || rp == null || obj == null || obj.IsDestroyed) return false;

            bool isAirTarget = obj.isAirTarget();
            if (isAirTarget && !CanRadarRoleGuideTargetType(rp._role, Ammunition.Target.AAW))
                return false;
            if (!isAirTarget && !CanRadarRoleGuideTargetType(rp._role, Ammunition.Target.ASuW))
                return false;

            if (isAirTarget
                && r._type != SensorSystemRadar.RadarType.Targeting
                && !IsWithinRadarAltitudeBounds(rp._minAltitude, rp._maxAltitude, obj.AltitudeOverClutter, obj.transform.position.y))
            {
                return false;
            }

            float range = rp._maxRange;
            float horizon = RadarCalculator.getRadarHorizon(
                mount.transform.position.y, obj.VisibleAltitude, visual: false,
                Utils.TerrainAltForHorizon(r._baseObject, obj));
            if (horizon < range) range = horizon;
            if (HorizontalDistance(mount.transform.position, obj.transform.position) > range)
                return false;

            bool enforceFov = r._type == SensorSystemRadar.RadarType.DirectedSearch
                              || (!IsAwacsRadar(r) && (r._baseObject is Aircraft || r._baseObject is Helicopter));
            if (enforceFov &&
                !r.IsObjectInFOV(r.SensorPosition, mount.transform.forward, obj.transform.position))
                return false;

            return true;
        }

        public static bool RadarCanReachMissile(SensorSystemRadar r, Missile m)
        {
            var mount = r?._mountObject;
            if (mount == null || m == null || m.IsDestroyed) return false;
            float horizon = RadarCalculator.getRadarHorizon(
                mount.transform.position.y, m.VisibleAltitude, visual: false,
                Utils.TerrainAltForHorizon(r._baseObject, m));
            return HorizontalDistance(mount.transform.position, m.transform.position) <= horizon;
        }

        public static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            a.y = b.y;
            return (a - b).magnitude;
        }

        public static bool UsableGuidanceRadar(SensorSystemRadar r)
        {
            if (r == null || r._baseObject == null || r._baseObject.IsDestroyed) return false;
            if (r.Inoperable.Value || !r.IsOn.Value) return false;
            return r._radar?._rp != null;
        }

        public static bool IsPlatformInAirRadarEmcon(ObjectBase platform)
        {
            var radars = platform?._obp?._airSearchRadars;
            if (radars != null && radars.Count > 0)
            {
                for (int i = 0; i < radars.Count; i++)
                {
                    var r = radars[i];
                    if (r != null && !r.Inoperable.Value && r.IsOn.Value)
                        return false;
                }
                return true;
            }
            return false;
        }

        public static bool IsPlatformInSurfaceRadarEmcon(ObjectBase platform)
        {
            var radars = platform?._obp?._surfaceSearchRadars;
            if (radars != null && radars.Count > 0)
            {
                for (int i = 0; i < radars.Count; i++)
                {
                    var r = radars[i];
                    if (r != null && !r.Inoperable.Value && r.IsOn.Value)
                        return false;
                }
                return true;
            }
            return false;
        }

        public static bool HasLocalRadarSight(ObjectBase platform, ObjectBase target)
        {
            if (platform == null || platform.IsDestroyed || target == null || target.IsDestroyed) return false;

            // If platform is in air EMCON and target is airborne, local radar sight is impossible
            if (target.isAirTarget() && IsPlatformInAirRadarEmcon(platform))
                return false;

            // If platform is in surface EMCON and target is on the surface, local radar sight is impossible
            bool isSurface = !target.isAirTarget() && !(target is Submarine);
            if (isSurface && IsPlatformInSurfaceRadarEmcon(platform))
                return false;

            // If the platform has not even spotted the object organically, it cannot have local radar sight
            if (platform._spottedObjects != null && !platform._spottedObjects.Contains(target))
                return false;

            var systems = platform._obp?._sensorSystems;
            if (systems == null) return false;

            float distToTarget = HorizontalDistance(platform.transform.position, target.transform.position);
            for (int i = 0; i < systems.Count; i++)
            {
                if (!(systems[i] is SensorSystemRadar r)) continue;
                if (!UsableGuidanceRadar(r) || IsSyntheticDatalinkSensor(r) || IsNonAirSearchHelperSensor(r)) continue;
                if (target.isAirTarget() && !r.CanSeeAirTargets) continue;
                if (!RadarCanSee(r, target)) continue;

                var rangeData = r.GetRange(target);
                if (rangeData.Distance > 0f && distToTarget <= rangeData.Distance)
                    return true;
            }
            return false;
        }

        public static float GetLocalOrganicAirHorizonRange(
            ObjectBase host,
            ObjectBase target,
            ObjectBase.SensorRangeOptions options = default)
        {
            if (host?._obp?._sensorSystems == null || target == null)
                return 0f;

            options.IgnoreCloudCover = true;
            float best = 0f;
            var systems = host._obp._sensorSystems;
            for (int i = 0; i < systems.Count; i++)
            {
                SensorSystem s = systems[i];
                if (s == null || s.IsDestroyed || s.Inoperable.Value)
                    continue;
                if (IsSyntheticDatalinkSensor(s) || IsNonAirSearchHelperSensor(s))
                    continue;

                if (s is SensorSystemRadar r)
                {
                    if (!r.CanSeeAirTargets || r._radar?._rp == null)
                        continue;
                    float d = r.GetRange(target, options).Distance;
                    if (d > best) best = d;
                }
                else if (s is SensorSystemVisual)
                {
                    float d = s.GetRange(target, options).Distance;
                    if (d > best) best = d;
                }
            }
            return best;
        }

        public static float GetLocalOrganicFcrHorizonRange(
            WeaponSystem weapon,
            AmmunitionParameters ap,
            ObjectBase target,
            ObjectBase.SensorRangeOptions options = default)
        {
            if (weapon?._vwp?._associatedSensors == null || weapon._baseObject == null || ap == null || target == null)
                return 0f;

            options.IgnoreAltitudeBrackets = true;
            bool isSarh = IsSarhMissile(ap);
            float best = 0f;
            var sensors = weapon._vwp._associatedSensors;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (!(sensors[i] is SensorSystemRadar r) || r._baseObject != weapon._baseObject)
                    continue;
                if (r.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null)
                    continue;
                if (IsSyntheticDatalinkSensor(r) || IsNonAirSearchHelperSensor(r))
                    continue;
                if (!r.CanGuideAmmo(ap))
                    continue;
                if (isSarh && !CanRadarIlluminateSarh(r, ap, weapon._baseObject))
                    continue;

                float d = Mathf.Min(r.GetRange(target, options).Distance, r._radar._rp._maxRange);
                if (d > best) best = d;
            }
            return best;
        }

        // =========================================================================================
        // 4. STRICT 4-TIER GATING ENGINE
        // =========================================================================================

        /// <summary>
        /// Evaluates whether <paramref name="shooter"/> can fire <paramref name="ap"/> at
        /// <paramref name="target"/> using remote CEC/NIFC-CA or Mountain Top Forward Pass guidance.
        /// </summary>
        public static bool CanPerformLaunchOnRemote(ObjectBase shooter, AmmunitionParameters ap, ObjectBase target)
        {
            if (shooter == null || shooter.IsDestroyed || target == null || target.IsDestroyed)
                return false;

            var shooterProfile = GetPlatformProfile(shooter);
            bool shooterSatcom = (shooterProfile.Datalinks & DatalinkStandard.SatcomUplink) != 0;
            if (shooterProfile.CecTier != CecTier.Tier1 && !shooterSatcom)
                return false;

            if (ap == null)
            {
                var wsList = shooter._obp?._weaponSystems;
                if (wsList != null)
                {
                    for (int i = 0; i < wsList.Count; i++)
                    {
                        var ws = wsList[i];
                        if (ws?._ammoForEngage?._ap != null && CanPerformLaunchOnRemote(shooter, ws._ammoForEngage._ap, target))
                            return true;
                        if (ws?._ammunitionOnWeapon?._ap != null && CanPerformLaunchOnRemote(shooter, ws._ammunitionOnWeapon._ap, target))
                            return true;

                        var magList = ws?._vwp?._associatedMagazine?._ammunitionList;
                        if (magList != null)
                        {
                            for (int j = 0; j < magList.Count; j++)
                            {
                                if (magList[j]?._ap != null && CanPerformLaunchOnRemote(shooter, magList[j]._ap, target))
                                    return true;
                            }
                        }

                        if (ws is WeaponSystemHardpoint hp && hp._weapons != null)
                        {
                            for (int j = 0; j < hp._weapons.Count; j++)
                            {
                                if (hp._weapons[j]?._ap != null && CanPerformLaunchOnRemote(shooter, hp._weapons[j]._ap, target))
                                    return true;
                            }
                        }
                    }
                }
                return false;
            }

            var missileProfile = GetMissileProfile(ap);
            if (missileProfile.CecTier == CecTier.Tier3 || missileProfile.CecTier == CecTier.Tier0)
                return false;

            var tf = shooter._taskforce;
            if (tf == null)
                return false;

            double now = CheckCacheClock();
            bool isSarh = IsSarhMissile(ap);
            LorCacheKey lorKey = default;
            // Do not cache SARH LOR because live illuminator channel availability changes per shot.
            if (!isSarh)
            {
                lorKey = new LorCacheKey(shooter.UniqueID, target.UniqueID, RuntimeHelpers.GetHashCode(ap));
                if (_lorCache.TryGetValue(lorKey, out LorCacheEntry cachedLor)
                    && cachedLor.Gen == _cecCacheGen
                    && now >= cachedLor.Time
                    && (now - cachedLor.Time) < LorCacheTtlSec)
                {
                    return cachedLor.Result;
                }
            }

            bool result = false;

            // 1. Tier 1 ARH / IR / ARM / Command blind Launch-on-Remote
            if (!isSarh && missileProfile.AllowLaunchOnRemote)
            {
                result = HasTrackingCooperatorForRemoteLaunch(shooter, target);
            }
            // 2. Tier 1/2 SARH: Forward Pass consort illuminator OR own-ship terminal illumination CEC LOR
            else if (isSarh)
            {
                result = HasForwardPassIlluminatorCoverage(shooter, ap, target)
                    || HasOwnShipTerminalIlluminationForLor(shooter, ap, target);
            }

            if (!isSarh)
            {
                if (_lorCache.Count >= MaxDynamicCacheEntries)
                    _lorCache.Clear();
                _lorCache[lorKey] = new LorCacheEntry { Time = now, Gen = _cecCacheGen, Result = result };
            }
            return result;
        }

        public static bool HasTrackingCooperatorForRemoteLaunch(ObjectBase shooter, ObjectBase target)
        {
            var tf = shooter._taskforce;
            if (tf == null) return false;

            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    if (QualifiesAsRemoteTracker(shooter, tf._taskforceAircraft[i], target))
                        return true;
                }
            }
            if (tf._taskforceHelicopters != null)
            {
                for (int i = 0; i < tf._taskforceHelicopters.Count; i++)
                {
                    if (QualifiesAsRemoteTracker(shooter, tf._taskforceHelicopters[i], target))
                        return true;
                }
            }
            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                {
                    if (QualifiesAsRemoteTracker(shooter, tf._taskforceVessels[i], target))
                        return true;
                }
            }

            return false;
        }

        private static bool QualifiesAsRemoteTracker(ObjectBase shooter, ObjectBase cooperator, ObjectBase target)
        {
            if (cooperator == null || cooperator == shooter || cooperator.IsDestroyed) return false;

            var coopProfile = GetPlatformProfile(cooperator);
            bool coopSatcom = (coopProfile.Datalinks & DatalinkStandard.SatcomUplink) != 0;
            if (coopProfile.CecTier != CecTier.Tier1 && !coopSatcom) return false;

            float linkDist = HorizontalDistance(shooter.transform.position, cooperator.transform.position);
            if (!TryResolveQualifiedDatalink(shooter, cooperator, linkDist, requireTier1OrSatcom: true)) return false;

            return SharedTrackVisible(shooter, cooperator, target);
        }

        public static bool HasForwardPassIlluminatorCoverage(ObjectBase shooter, AmmunitionParameters ap, ObjectBase target)
        {
            var tf = shooter._taskforce;
            if (tf == null) return false;

            SarhIllumFamily reqFam = GetMissileProfile(ap).RequiredSarhFamily;
            if (reqFam == SarhIllumFamily.None) reqFam = GetRequiredSarhFamily(shooter);

            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                {
                    if (ConsortHasIlluminatorForTarget(shooter, tf._taskforceVessels[i], reqFam, target))
                        return true;
                }
            }
            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    if (ConsortHasIlluminatorForTarget(shooter, tf._taskforceAircraft[i], reqFam, target))
                        return true;
                }
            }

            return false;
        }

        private static float SolveInterceptTime(
            Vector3 shooterPos,
            Vector3 shooterVel,
            Vector3 targetPos,
            Vector3 targetVel,
            float missileSpeedUnity,
            float maxFlightTime)
        {
            if (missileSpeedUnity <= 0.0001f)
                return -1f;

            float t = HorizontalDistance(shooterPos, targetPos) / missileSpeedUnity;
            for (int i = 0; i < 3; i++)
            {
                Vector3 rel = (targetPos + targetVel * t) - shooterPos;
                t = rel.magnitude / missileSpeedUnity;
            }

            if (t <= 0f || float.IsNaN(t) || float.IsInfinity(t) || t > maxFlightTime)
                return -1f;

            return t;
        }

        private static bool CheckPredictedOwnIlluminatorLos(
            ObjectBase shooter,
            SensorSystemRadar r,
            ObjectBase target,
            AmmunitionParameters ap,
            float t)
        {
            if (r?._radar?._rp == null)
                return false;

            Vector3 targetVelHoriz = new Vector3(target.UnityVelocityVector.x, 0f, target.UnityVelocityVector.z);
            Vector3 shooterVelHoriz = new Vector3(shooter.UnityVelocityVector.x, 0f, shooter.UnityVelocityVector.z);
            Vector3 predTarget = target.transform.position + targetVelHoriz * t;
            Vector3 predShooter = shooter.transform.position + shooterVelHoriz * t;
            float predDist = HorizontalDistance(predShooter, predTarget);
            float targetAlt = Mathf.Max(0f, target.VisibleAltitude);

            var rp = r._radar._rp;
            if (predDist < rp._minRange || predDist > rp._maxRange || predDist > ap._launchRangesInUnity.y)
                return false;

            if (rp._maxAltitude > 0f && targetAlt > rp._maxAltitude)
                return false;

            float horizon = RadarCalculator.getRadarHorizon(
                r.SensorPosition.y,
                targetAlt,
                visual: false,
                Utils.TerrainAltForHorizon(shooter, target));
            return predDist <= horizon;
        }

        public static SensorSystemRadar FindOwnShipTerminalIlluminatorForLor(
            ObjectBase shooter,
            AmmunitionParameters ap,
            ObjectBase target)
        {
            if (shooter == null || shooter.IsDestroyed || ap == null || target == null || target.IsDestroyed || !target.isAirTarget())
                return null;

            if (!IsSarhMissile(ap) || ap._midCourseCorrection == null || !ap._midCourseCorrection.AllowsLauncherGuidance)
                return null;

            var shooterProfile = GetPlatformProfile(shooter);
            bool shooterSatcom = (shooterProfile.Datalinks & DatalinkStandard.SatcomUplink) != 0;
            if (shooterProfile.CecTier != CecTier.Tier1 && !shooterSatcom)
                return null;

            var missileProfile = GetMissileProfile(ap);
            if (missileProfile.CecTier == CecTier.Tier3 || missileProfile.CecTier == CecTier.Tier0)
                return null;

            var systems = shooter._obp?._sensorSystems;
            if (systems == null)
                return null;

            if (!HasTrackingCooperatorForRemoteLaunch(shooter, target))
                return null;

            Vector3 shooterPos = shooter.transform.position;
            Vector3 targetPos = target.transform.position;
            Vector3 shooterVelHoriz = new Vector3(shooter.UnityVelocityVector.x, 0f, shooter.UnityVelocityVector.z);
            Vector3 targetVelHoriz = new Vector3(target.UnityVelocityVector.x, 0f, target.UnityVelocityVector.z);

            float maxFlight = ap._maxFlightTime > 0f ? ap._maxFlightTime : 300f;
            float tIntercept = -1f;
            var analytical = Missile.CalculateMissileInterceptTimeAnalytical(
                ap,
                shooterPos,
                shooter.IsAirUnit ? shooter._velocityInKnots : 0f,
                targetPos,
                targetVelHoriz,
                ap.GetDragFactor(shooter.IsAirUnit));
            if (analytical.canIntercept
                && analytical.interceptTime > 0f
                && !float.IsNaN(analytical.interceptTime)
                && !float.IsInfinity(analytical.interceptTime))
            {
                tIntercept = analytical.interceptTime;
            }
            else
            {
                float fallbackSpeedUnity = (ap._maxVelocityInKnots * 0.514444444f * 0.7f) / 67.200066f;
                if (fallbackSpeedUnity <= 0.01f)
                    return null;

                tIntercept = SolveInterceptTime(
                    shooterPos,
                    shooterVelHoriz,
                    targetPos,
                    targetVelHoriz,
                    fallbackSpeedUnity,
                    maxFlight);
            }

            if (tIntercept <= 0f || tIntercept > maxFlight)
                return null;

            float currentHorizDist = HorizontalDistance(shooterPos, targetPos);
            float avgClosureUnity = Mathf.Max(currentHorizDist / Mathf.Max(tIntercept, 1f), 5f);
            float termWindow = Mathf.Clamp(
                ap._terminalApproachDist > 0f ? (ap._terminalApproachDist / avgClosureUnity) + 3f : 12f,
                8f,
                20f);
            float tIllumStart = Mathf.Max(0f, tIntercept - termWindow);

            SensorSystemRadar fallback = null;
            for (int i = 0; i < systems.Count; i++)
            {
                if (!(systems[i] is SensorSystemRadar r))
                    continue;
                if (!CanRadarIlluminateSarh(r, ap, shooter) || r._mountObject == null)
                    continue;
                if (!r.HasFreeTargetChannels(target) || !r.HasFreeWeaponChannels())
                    continue;

                if (!EgBridge.IsActive && !(tIllumStart <= 8f || RadarCanSee(r, target)))
                    continue;

                if (!CheckPredictedOwnIlluminatorLos(shooter, r, target, ap, tIllumStart)
                    || !CheckPredictedOwnIlluminatorLos(shooter, r, target, ap, tIntercept))
                    continue;

                if (r._type == SensorSystemRadar.RadarType.Targeting)
                    return r;

                if (fallback == null)
                    fallback = r;
            }

            return fallback;
        }

        public static bool HasOwnShipTerminalIlluminationForLor(
            ObjectBase shooter,
            AmmunitionParameters ap,
            ObjectBase target)
        {
            return FindOwnShipTerminalIlluminatorForLor(shooter, ap, target) != null;
        }

        private static bool ConsortHasIlluminatorForTarget(ObjectBase shooter, ObjectBase consort, SarhIllumFamily reqFam, ObjectBase target)
        {
            if (consort == null || consort == shooter || consort.IsDestroyed) return false;
            if (IsPlatformInAirRadarEmcon(consort)) return false;

            float linkDist = HorizontalDistance(shooter.transform.position, consort.transform.position);
            if (!TryResolveQualifiedDatalink(shooter, consort, linkDist, requireTier1OrSatcom: true)) return false;

            var systems = consort._obp?._sensorSystems;
            if (systems == null) return false;

            for (int j = 0; j < systems.Count; j++)
            {
                if (!(systems[j] is SensorSystemRadar r)) continue;
                if (r.Inoperable.Value || r._radar?._rp == null || r._mountObject == null) continue;
                if (IsSyntheticDatalinkSensor(r) || IsAwacsRadar(r)) continue;

                SarhIllumFamily rFam = GetSarhFamily(r);
                if (r._type != SensorSystemRadar.RadarType.Targeting && rFam == SarhIllumFamily.None) continue;
                if (reqFam != SarhIllumFamily.None && rFam != reqFam) continue;

                if (GetRadarProfile(r).IsMfr)
                    EnsureMidCourseChannels(r);

                if (!r.HasFreeChannels()) continue;
                bool canSee = RadarCanSee(r, target)
                    && (!IsPureCwDishIlluminator(r._systemName) || SharedTrackVisible(shooter, consort, target));
                if (canSee)
                    return true;
            }

            return false;
        }

        public static bool CanRadarGuideWeapon(SensorSystemRadar r)
        {
            return CanRadarGuideWeapon(r, null);
        }

        public static bool CanRadarGuideWeapon(SensorSystemRadar r, AmmunitionParameters ap)
        {
            if (r == null || r._baseObject == null || r._baseObject.IsDestroyed)
                return false;
            var rp = r._radar?._rp;
            if (r.Inoperable.Value || rp == null)
                return false;
            if (IsPlatformInAirRadarEmcon(r._baseObject))
                return false;
            if (ap != null && !CanRadarRoleGuideTargetType(rp._role, ap._targetType))
                return false;
            return true;
        }

        /// <summary>
        /// True when <paramref name="sensor"/> is a vanilla external battery FCR bound (or eligible to be bound)
        /// to land unit <paramref name="ws"/> via its native <c>_externalGuidingSystems</c> list rather than
        /// injected by CecMod.
        /// </summary>
        public static bool IsNativeExternalBatteryFcr(WeaponSystem ws, SensorSystem sensor)
        {
            if (ws == null || sensor == null || ws._baseObject == null || sensor._baseObject == null)
                return false;

            ObjectBase launcher = ws._baseObject;
            ObjectBase sensorHost = sensor._baseObject;
            if (sensorHost == launcher || launcher is Vessel || launcher is Aircraft)
                return false;

            if (ws._vwp == null || ws._vwp._externalGuidingSystems == null || ws._vwp._externalGuidingSystems.Count == 0)
                return false;

            if (_injectedSensors.TryGetValue(ws, out var injected) && injected != null && injected.Contains(sensor))
                return false;

            string sysName = sensor._systemName;
            if (string.IsNullOrEmpty(sysName) || !ws._vwp._externalGuidingSystems.Contains(sysName))
                return false;

            if (_injectedExternalNames.TryGetValue(ws, out var injectedExt) && injectedExt != null && injectedExt.Contains(sysName))
                return false;

            if (ws._vwp._associatedSensors != null && ws._vwp._associatedSensors.Contains(sensor))
                return true;

            if (launcher._taskforce != null && sensorHost._taskforce == launcher._taskforce
                && !launcher.IsDestroyed && !sensorHost.IsDestroyed)
            {
                float radius = ws._vwp._externalSensorSearchRadius;
                if (radius > 0f && (sensorHost.transform.position - launcher.transform.position).sqrMagnitude <= radius * radius)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Overload for callers that only hold the launch <see cref="ObjectBase"/> (and optional <see cref="WeaponSystem"/>).
        /// </summary>
        public static bool IsNativeExternalBatteryFcr(ObjectBase launcher, SensorSystem sensor, WeaponSystem ws = null)
        {
            if (ws != null)
                return IsNativeExternalBatteryFcr(ws, sensor);

            if (launcher == null || sensor == null || sensor._baseObject == null || sensor._baseObject == launcher)
                return false;
            if (launcher is Vessel || launcher is Aircraft)
                return false;

            var weapons = launcher._obp?._weaponSystems;
            if (weapons == null)
                return false;

            for (int i = 0; i < weapons.Count; i++)
            {
                if (IsNativeExternalBatteryFcr(weapons[i], sensor))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// True when <paramref name="r"/> is a physical SARH targeting/CW illuminator (not AWACS or synthetic datalink)
        /// compatible with <paramref name="ap"/>'s required SARH illumination family.
        /// </summary>
        public static bool CanRadarIlluminateSarh(SensorSystemRadar r, AmmunitionParameters ap, ObjectBase launcher = null, WeaponSystem ws = null)
        {
            if (r == null || r.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null)
                return false;
            if (IsAwacsRadar(r) || IsSyntheticDatalinkSensor(r) || IsNonAirSearchHelperSensor(r))
                return false;
            if (!CanRadarRoleGuideTargetType(r._radar._rp._role, Ammunition.Target.AAW))
                return false;

            SarhIllumFamily rFam = GetSarhFamily(r);
            bool isOwnLauncher = launcher != null && r._baseObject == launcher;
            bool isLocalOrNativeBattery = isOwnLauncher || IsNativeExternalBatteryFcr(launcher, r, ws);
            bool isOwnAircraftFcr = isOwnLauncher
                && (r._baseObject is Aircraft || r._baseObject is Helicopter)
                && r._type == SensorSystemRadar.RadarType.DirectedSearch
                && r._mode == SensorSystemRadar.Mode.Illuminate;

            if (r._type != SensorSystemRadar.RadarType.Targeting
                && rFam == SarhIllumFamily.None
                && !isOwnAircraftFcr)
            {
                return false;
            }

            SarhIllumFamily reqFam = ap != null ? GetMissileProfile(ap).RequiredSarhFamily : SarhIllumFamily.None;
            if (reqFam == SarhIllumFamily.None && launcher != null)
                reqFam = GetRequiredSarhFamily(launcher);

            if (reqFam != SarhIllumFamily.None)
            {
                if (rFam != SarhIllumFamily.None)
                {
                    if (rFam != reqFam)
                        return false;
                }
                else if (!isLocalOrNativeBattery)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool CanPerformMidCourseHandoff(Missile m, SensorSystemRadar candidateRadar)
        {
            if (m == null || m.IsDestroyed || candidateRadar == null)
                return false;

            var missileProfile = GetMissileProfile(m._ap);
            if (!missileProfile.AllowMidCourseHandoff)
                return false;

            ObjectBase shooter = m._launchPlatform;
            ObjectBase candidateHost = candidateRadar._baseObject;
            if (candidateHost == null || candidateHost.IsDestroyed)
                return false;

            if (shooter != null)
            {
                InteractionTier tier = EvaluateInteraction(shooter, candidateHost);
                if (tier != InteractionTier.Tier1_FullCec
                    && tier != InteractionTier.Tier2_MidcourseRescue
                    && tier != InteractionTier.SatcomGlobal
                    && tier != InteractionTier.Tier1_IntraFlightOnly)
                {
                    return false;
                }

                if (!shooter.IsDestroyed)
                {
                    float linkDist = HorizontalDistance(shooter.transform.position, candidateHost.transform.position);
                    if (!ArePlatformsInDatalinkReach(shooter, candidateHost, linkDist))
                        return false;
                }
            }

            if (!CanRadarGuideWeapon(candidateRadar, m._ap))
                return false;

            if (IsAwacsRadar(candidateRadar) || GetRadarProfile(candidateRadar).IsMfr)
                EnsureMidCourseChannels(candidateRadar);

            if (!CanSensorGuideAmmo(candidateRadar, m._ap))
                return false;

            ObjectBase target = m.CurrentIntendedTargetObject;
            if (target == null || target.IsDestroyed)
                return false;

            if (!candidateRadar.HasFreeTargetChannels(target) && !candidateRadar.IsAimedAtTarget(target))
                return false;
            if (!candidateRadar.HasFreeWeaponChannels() && !candidateRadar.IsGuidingWeapon(m))
                return false;

            bool canSee = RadarCanSee(candidateRadar, target)
                && (candidateRadar.IsOn.Value || !IsPureCwDishIlluminator(candidateRadar._systemName) || HasLocalRadarSight(candidateHost, target));
            if (!canSee)
                return false;

            if (!RadarCanReachMissile(candidateRadar, m))
                return false;

            bool isSarh = IsSarhMissile(m._ap);
            if (!isSarh && IsPureCwDishIlluminator(candidateRadar._systemName) && candidateHost != shooter)
                return false;

            if (isSarh)
            {
                bool hasMccDatalink = m._ap._midCourseCorrection != null && m._ap._midCourseCorrection.IsDatalink;
                bool inTerminal = EgBridge.IsActive
                    ? EgBridge.IsTerminalIlluminationDue(m)
                    : (m.getFlightStage() == WeaponBase.FlightStage.TerminalApproach);
                bool needsTerminalNow = !hasMccDatalink || inTerminal;

                if (needsTerminalNow)
                {
                    if (!CanRadarIlluminateSarh(candidateRadar, m._ap, shooter))
                        return false;
                }
                else
                {
                    SarhIllumFamily rFam = GetSarhFamily(candidateRadar);
                    SarhIllumFamily reqFam = missileProfile.RequiredSarhFamily;
                    if (reqFam == SarhIllumFamily.None && shooter != null)
                        reqFam = GetRequiredSarhFamily(shooter);

                    if (reqFam != SarhIllumFamily.None && !IsSyntheticDatalinkSensor(candidateRadar) && rFam != reqFam)
                        return false;
                }
            }

            return true;
        }

        public static SensorSystemRadar FindHandoffRadar(Missile missile, bool requireTerminalIlluminator = false, ObjectBase excludeHost = null)
        {
            if (missile == null || missile.IsDestroyed || missile._ap == null)
                return null;

            var missileProfile = GetMissileProfile(missile._ap);
            if (!missileProfile.AllowMidCourseHandoff)
                return null;

            ObjectBase target = missile.CurrentIntendedTargetObject;
            if (target == null || target.IsDestroyed)
                return null;

            ObjectBase shooter = missile._launchPlatform;
            bool isPlayer = missile.IsPlayerObject || (shooter != null && shooter.IsPlayerObject);

            Taskforce tf = shooter?._taskforce
                           ?? missile._taskforce
                           ?? (isPlayer ? Globals._playerTaskforce : null)
                           ?? missile.UnitTaskforce?.Value;

            if (tf == null && Singleton<TaskforceManager>.InstanceExists() && Singleton<TaskforceManager>.Instance._taskForces != null)
            {
                var allTfs = Singleton<TaskforceManager>.Instance._taskForces;
                for (int i = 0; i < allTfs.Count; i++)
                {
                    if (allTfs[i] != null && ((isPlayer && allTfs[i].Side == Taskforce.TfType.Player) || (!isPlayer && allTfs[i].Side != Taskforce.TfType.Player)))
                    {
                        tf = allTfs[i];
                        break;
                    }
                }
            }

            if (tf == null)
                return null;

            SensorSystemRadar best = null;
            int bestPriority = -1;
            float bestDistSq = float.MaxValue;

            void CheckCooperator(ObjectBase cooperator)
            {
                if (cooperator == null || cooperator.IsDestroyed || (excludeHost != null && cooperator == excludeHost)) return;
                var systems = cooperator._obp?._sensorSystems;
                if (systems == null) return;

                for (int i = 0; i < systems.Count; i++)
                {
                    if (!(systems[i] is SensorSystemRadar r)) continue;
                    if (requireTerminalIlluminator && !CanRadarIlluminateSarh(r, missile._ap, shooter))
                        continue;
                    if (!CanPerformMidCourseHandoff(missile, r))
                        continue;

                    if (r._mountObject == null)
                        continue;

                    var rProf = GetRadarProfile(r);
                    int priority = GetHandoffRadarPriority(
                        r._type,
                        rProf.IsMfr,
                        rProf.IsSyntheticDatalink,
                        rProf.IsAwacs);
                    float distSq = (r._mountObject.transform.position - target.transform.position).sqrMagnitude;
                    if (priority > bestPriority || (priority == bestPriority && distSq < bestDistSq))
                    {
                        bestPriority = priority;
                        bestDistSq = distSq;
                        best = r;
                    }
                }
            }

            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                    CheckCooperator(tf._taskforceVessels[i]);
            }
            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                    CheckCooperator(tf._taskforceAircraft[i]);
            }
            if (tf._taskforceHelicopters != null)
            {
                for (int i = 0; i < tf._taskforceHelicopters.Count; i++)
                    CheckCooperator(tf._taskforceHelicopters[i]);
            }

            return best;
        }

        // =========================================================================================
        // 5. LAUNCH-TIME POOL INJECTION & SYNC
        // =========================================================================================

        public static void RefreshConsortRadars(WeaponSystem ws)
        {
            if (ws == null || ws._vwp == null || ws._baseObject == null) return;

            ObjectBase launcher = ws._baseObject;
            var launcherProfile = GetPlatformProfile(launcher);
            if (launcherProfile.CecTier == CecTier.Tier3 || launcherProfile.CecTier == CecTier.Tier0)
                return;

            AmmunitionParameters ap = ws._ammoForEngage?._ap;
            if (ap != null)
            {
                var mProfile = GetMissileProfile(ap);
                if (mProfile.CecTier == CecTier.Tier3 || mProfile.CecTier == CecTier.Tier0)
                    return;
            }

            var tf = launcher._taskforce;
            if (tf == null) return;

            GetLauncherGuidanceNeeds(ws, out bool needsSarh, out bool needsMidCourse, out bool needsAawMidCourse, out bool needsSurfaceMidCourse);
            if (!needsSarh && !needsMidCourse) return;

            SarhIllumFamily launcherSarhFamily = GetRequiredSarhFamily(launcher, ws);

            var nativeRadarNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (launcher._obp?._sensorSystems != null)
            {
                foreach (var s in launcher._obp._sensorSystems)
                {
                    if (s is SensorSystemRadar r && !string.IsNullOrEmpty(r._systemName))
                    {
                        nativeRadarNames.Add(r._systemName);
                        nativeRadarNames.Add(NormalizeRadarKey(r._systemName));
                    }
                }
            }

            if (!_injectedSensors.TryGetValue(ws, out var injected))
            {
                injected = new HashSet<SensorSystem>();
                _injectedSensors.Add(ws, injected);
            }
            if (!_injectedExternalNames.TryGetValue(ws, out var injectedExt))
            {
                injectedExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _injectedExternalNames.Add(ws, injectedExt);
            }

            var associated = ws._vwp._associatedSensors;
            var externalGuidingSystems = ws._vwp._externalGuidingSystems;

            for (int i = associated.Count - 1; i >= 0; i--)
            {
                SensorSystem s = associated[i];
                if (injected.Contains(s))
                {
                    bool remove = s == null
                        || s._baseObject == null
                        || s._baseObject.IsDestroyed
                        || s.Inoperable.Value
                        || (s is SensorSystemRadar injectedRadar && injectedRadar._radar?._rp == null)
                        || IsPlatformInAirRadarEmcon(s._baseObject);

                    if (!remove)
                    {
                        InteractionTier tier = EvaluateInteraction(launcher, s._baseObject);
                        if (tier != InteractionTier.Tier1_FullCec
                            && tier != InteractionTier.SatcomGlobal
                            && tier != InteractionTier.Tier1_IntraFlightOnly)
                        {
                            remove = true;
                        }
                        else
                        {
                            float linkDist = HorizontalDistance(launcher.transform.position, s._baseObject.transform.position);
                            if (!ArePlatformsInDatalinkReach(launcher, s._baseObject, linkDist))
                                remove = true;
                        }
                    }

                    if (remove)
                    {
                        associated.RemoveAt(i);
                        injected.Remove(s);
                        RemoveInjectedExternalNameIfUnused(ws, injected, injectedExt, s?._systemName);
                    }
                }
            }

            var deferredIdleIlluminators = new List<SensorSystemRadar>();

            void TryInject(ObjectBase cooperator)
            {
                if (cooperator == null || cooperator == launcher || cooperator.IsDestroyed) return;
                if (IsPlatformInAirRadarEmcon(cooperator)) return;

                InteractionTier interaction = EvaluateInteraction(launcher, cooperator);
                if (interaction != InteractionTier.Tier1_FullCec &&
                    interaction != InteractionTier.SatcomGlobal &&
                    interaction != InteractionTier.Tier1_IntraFlightOnly)
                {
                    return;
                }

                float linkDist = HorizontalDistance(launcher.transform.position, cooperator.transform.position);
                if (!ArePlatformsInDatalinkReach(launcher, cooperator, linkDist)) return;

                var systems = cooperator._obp?._sensorSystems;
                if (systems == null) return;

                for (int j = 0; j < systems.Count; j++)
                {
                    if (!(systems[j] is SensorSystemRadar r)) continue;
                    if (r.Inoperable.Value || r._radar?._rp == null) continue;

                    var role = r._radar._rp._role;
                    bool canSupportAaw = CanRadarRoleGuideTargetType(role, Ammunition.Target.AAW);
                    string rKey = NormalizeRadarKey(r._systemName);
                    if (!r.IsOn.Value)
                    {
                        if (!needsSarh || !canSupportAaw || r._type != SensorSystemRadar.RadarType.Targeting) continue;
                        if (IsSyntheticDatalinkSensor(r) || IsAwacsRadar(r)) continue;

                        SarhIllumFamily idleFam = GetSarhFamily(r);
                        bool idleMatch = (launcherSarhFamily != SarhIllumFamily.None && idleFam == launcherSarhFamily) ||
                                         nativeRadarNames.Contains(r._systemName) ||
                                         nativeRadarNames.Contains(rKey);
                        if (!idleMatch || !r.HasFreeChannels()) continue;

                        deferredIdleIlluminators.Add(r);
                        continue;
                    }

                    if (needsSarh && canSupportAaw && !IsSyntheticDatalinkSensor(r) && !IsAwacsRadar(r))
                    {
                        SarhIllumFamily rFam = GetSarhFamily(r);
                        bool familyMatch = (launcherSarhFamily != SarhIllumFamily.None && rFam == launcherSarhFamily) ||
                                           nativeRadarNames.Contains(r._systemName) ||
                                           nativeRadarNames.Contains(rKey);
                        if (familyMatch && r.HasFreeChannels())
                        {
                            if (!associated.Contains(r))
                            {
                                associated.Add(r);
                                injected.Add(r);
                            }
                            if (externalGuidingSystems != null && !string.IsNullOrEmpty(r._systemName) &&
                                !externalGuidingSystems.Contains(r._systemName))
                            {
                                externalGuidingSystems.Add(r._systemName);
                                injectedExt.Add(r._systemName);
                            }
                            continue;
                        }
                    }

                    if (needsMidCourse && !IsPureCwDishIlluminator(r._systemName))
                    {
                        if (IsNonAirSearchHelperSensor(r)) continue;
                        bool roleOk = (needsAawMidCourse && canSupportAaw)
                                      || (needsSurfaceMidCourse && CanRadarRoleGuideTargetType(role, Ammunition.Target.ASuW));
                        if (!roleOk) continue;
                        if (IsAwacsRadar(r) || GetRadarProfile(r).IsMfr)
                            EnsureMidCourseChannels(r);

                        if (r.HasFreeChannels())
                        {
                            if (!associated.Contains(r))
                            {
                                associated.Add(r);
                                injected.Add(r);
                            }
                            if (externalGuidingSystems != null && !string.IsNullOrEmpty(r._systemName) &&
                                !externalGuidingSystems.Contains(r._systemName))
                            {
                                externalGuidingSystems.Add(r._systemName);
                                injectedExt.Add(r._systemName);
                            }
                        }
                    }
                }
            }

            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                    TryInject(tf._taskforceVessels[i]);
            }
            if (tf._taskforceAircraft != null)
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                    TryInject(tf._taskforceAircraft[i]);
            if (tf._taskforceHelicopters != null)
                for (int i = 0; i < tf._taskforceHelicopters.Count; i++)
                    TryInject(tf._taskforceHelicopters[i]);

            for (int i = 0; i < deferredIdleIlluminators.Count; i++)
            {
                var r = deferredIdleIlluminators[i];
                if (!associated.Contains(r))
                {
                    associated.Add(r);
                    injected.Add(r);
                }
                if (externalGuidingSystems != null && !string.IsNullOrEmpty(r._systemName) &&
                    !externalGuidingSystems.Contains(r._systemName))
                {
                    externalGuidingSystems.Add(r._systemName);
                    injectedExt.Add(r._systemName);
                }
            }
        }

        private static readonly ConditionalWeakTable<AmmunitionParameters, HashSet<SensorSystem>> _injectedAmmoSensors =
            new ConditionalWeakTable<AmmunitionParameters, HashSet<SensorSystem>>();

        public static void SyncConsortIlluminatorsToAmmo(WeaponSystem ws, AmmunitionParameters ap)
        {
            if (ws?._vwp?._associatedSensors == null) return;
            if (!_injectedSensors.TryGetValue(ws, out var injected) || injected == null || injected.Count == 0)
                return;

            _injectedExternalNames.TryGetValue(ws, out var injectedExt);

            if (ap == null) return;

            var missileProfile = GetMissileProfile(ap);
            if (missileProfile.CecTier == CecTier.Tier3 || missileProfile.CecTier == CecTier.Tier0)
            {
                var assocList = ws._vwp._associatedSensors;
                bool removedAny = false;
                for (int i = assocList.Count - 1; i >= 0; i--)
                {
                    var s = assocList[i];
                    if (injected.Contains(s))
                    {
                        assocList.RemoveAt(i);
                        injected.Remove(s);
                        removedAny = true;
                        RemoveInjectedExternalNameIfUnused(ws, injected, injectedExt, s?._systemName);
                    }
                }
                if (removedAny && _consortRefreshStates.TryGetValue(ws, out var refreshState))
                    refreshState.NextRefreshTime = 0.0;
                return;
            }

            bool isSarh = IsSarhMissile(ap);
            SarhIllumFamily targetFam = isSarh ? missileProfile.RequiredSarhFamily : SarhIllumFamily.None;
            if (isSarh && targetFam == SarhIllumFamily.None)
                targetFam = GetRequiredSarhFamily(ws._baseObject, ws);

            if (isSarh)
            {
                var associated = ws._vwp._associatedSensors;
                for (int i = associated.Count - 1; i >= 0; i--)
                {
                    SensorSystem s = associated[i];
                    if (!injected.Contains(s)) continue;

                    if (s is SensorSystemRadar r && !IsSyntheticDatalinkSensor(r) && !IsAwacsRadar(r))
                    {
                        if (targetFam != SarhIllumFamily.None && GetSarhFamily(r) != SarhIllumFamily.None && GetSarhFamily(r) != targetFam)
                        {
                            associated.RemoveAt(i);
                            injected.Remove(s);
                            RemoveInjectedExternalNameIfUnused(ws, injected, injectedExt, r._systemName);
                        }
                    }
                }

                // Register compatible consort targeting/CW illuminators in ap._associatedSensors
                // so ExtendedGuidance's Illuminator runtime can discover and reserve them on Forward Pass.
                if (ap._associatedSensors != null)
                {
                    var ammoInjected = _injectedAmmoSensors.GetOrCreateValue(ap);
                    _staleAmmoSensors.Clear();
                    foreach (var s in ammoInjected)
                    {
                        if (s is not SensorSystemRadar sr || sr._baseObject == null || sr._baseObject.IsDestroyed || sr.Inoperable.Value)
                            _staleAmmoSensors.Add(s);
                    }
                    for (int i = 0; i < _staleAmmoSensors.Count; i++)
                    {
                        var stale = _staleAmmoSensors[i];
                        ap._associatedSensors.Remove(stale);
                        ammoInjected.Remove(stale);
                    }
                    _staleAmmoSensors.Clear();

                    foreach (var s in injected)
                    {
                        if (s is not SensorSystemRadar r) continue;
                        if (r._baseObject == null || r._baseObject.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null) continue;
                        if (IsSyntheticDatalinkSensor(r) || IsAwacsRadar(r)) continue;
                        if (!CanRadarRoleGuideTargetType(r._radar._rp._role, Ammunition.Target.AAW)) continue;

                        SarhIllumFamily rFam = GetSarhFamily(r);
                        if (r._type != SensorSystemRadar.RadarType.Targeting && rFam == SarhIllumFamily.None) continue;
                        if (targetFam != SarhIllumFamily.None && rFam != targetFam) continue;

                        if (!ap._associatedSensors.Contains(r))
                        {
                            ap._associatedSensors.Add(r);
                            ammoInjected.Add(r);
                        }
                    }
                }
            }

            // Ensure compatible injected remote radars (both SARH illuminators and AWACS/MFR datalink
            // radars) pass vanilla SensorSystem.CanGuideAmmo's _compatibleGuidanceSystems whitelist.
            if (ap._compatibleGuidanceSystems != null && ap._compatibleGuidanceSystems.Count > 0)
            {
                var associated = ws._vwp._associatedSensors;
                for (int i = 0; i < associated.Count; i++)
                {
                    if (associated[i] is SensorSystemRadar r
                        && injected.Contains(r)
                        && !string.IsNullOrEmpty(r._systemName)
                        && CanSensorGuideAmmo(r, ap)
                        && !ap._compatibleGuidanceSystems.Contains(r._systemName))
                    {
                        ap._compatibleGuidanceSystems.Add(r._systemName);
                    }
                }
            }
        }

        private static void GetLauncherGuidanceNeeds(
            WeaponSystem ws,
            out bool needsSarh,
            out bool needsMidCourse,
            out bool needsAawMidCourse,
            out bool needsSurfaceMidCourse)
        {
            needsSarh = false;
            needsMidCourse = false;
            needsAawMidCourse = false;
            needsSurfaceMidCourse = false;
            if (ws?._vwp == null) return;

            InspectAmmoGuidanceNeeds(ws._ammoForEngage?._ap, ref needsSarh, ref needsMidCourse, ref needsAawMidCourse, ref needsSurfaceMidCourse);
            InspectAmmoGuidanceNeeds(ws._ammunitionOnWeapon?._ap, ref needsSarh, ref needsMidCourse, ref needsAawMidCourse, ref needsSurfaceMidCourse);

            var magList = ws._vwp._associatedMagazine?._ammunitionList;
            if (magList != null)
            {
                for (int i = 0; i < magList.Count; i++)
                {
                    InspectAmmoGuidanceNeeds(magList[i]?._ap, ref needsSarh, ref needsMidCourse, ref needsAawMidCourse, ref needsSurfaceMidCourse);
                }
            }

            if (ws is WeaponSystemHardpoint hp && hp._weapons != null)
            {
                for (int i = 0; i < hp._weapons.Count; i++)
                {
                    InspectAmmoGuidanceNeeds(hp._weapons[i]?._ap, ref needsSarh, ref needsMidCourse, ref needsAawMidCourse, ref needsSurfaceMidCourse);
                }
            }
        }

        private static void InspectAmmoGuidanceNeeds(
            AmmunitionParameters ap,
            ref bool needsSarh,
            ref bool needsMidCourse,
            ref bool needsAawMidCourse,
            ref bool needsSurfaceMidCourse)
        {
            if (ap == null) return;
            if (IsSarhMissile(ap))
                needsSarh = true;

            if (ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance)
            {
                needsMidCourse = true;
                if (ap._targetType == Ammunition.Target.AAW)
                    needsAawMidCourse = true;
                else if (ap._targetType == Ammunition.Target.ASuW)
                    needsSurfaceMidCourse = true;
                else
                {
                    needsAawMidCourse = true;
                    needsSurfaceMidCourse = true;
                }
            }
        }

        public static bool IsCecMultifunctionRadar(SensorSystemRadar r)
        {
            if (r == null) return false;
            return GetRadarProfile(r).IsMfr;
        }

        public static void EnsureMidCourseChannels(SensorSystemRadar r)
        {
            if (r == null) return;
            if (r._targetChannels < 32) r._targetChannels = 32;
            if (r._weaponChannels < 32) r._weaponChannels = 32;
        }

        public static AmmunitionParameters ResolveWeaponAmmunitionParameters(WeaponSystem ws)
        {
            if (ws == null) return null;
            if (ws._ammoForEngage?._ap != null)
                return ws._ammoForEngage._ap;
            if (ws is WeaponSystemHardpoint hp && hp._weapons != null && hp._weapons.Count > 0)
            {
                for (int i = 0; i < hp._weapons.Count; i++)
                {
                    if (hp._weapons[i]?._ap != null)
                        return hp._weapons[i]._ap;
                }
            }
            return ws._ammunitionOnWeapon?._ap;
        }

        private static void RemoveInjectedExternalNameIfUnused(
            WeaponSystem ws,
            HashSet<SensorSystem> injected,
            HashSet<string> injectedExt,
            string systemName)
        {
            if (ws?._vwp?._externalGuidingSystems == null
                || injectedExt == null
                || string.IsNullOrEmpty(systemName)
                || !injectedExt.Contains(systemName))
            {
                return;
            }

            if (injected != null)
            {
                foreach (var remaining in injected)
                {
                    if (remaining != null
                        && string.Equals(remaining._systemName, systemName, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
            }

            injectedExt.Remove(systemName);
            ws._vwp._externalGuidingSystems.Remove(systemName);
        }

        private static bool HasActiveNativeAssociatedRadar(WeaponSystem ws)
        {
            var sensors = ws?._vwp?._associatedSensors;
            if (sensors == null) return false;
            _injectedSensors.TryGetValue(ws, out var injected);
            for (int i = 0; i < sensors.Count; i++)
            {
                var s = sensors[i];
                if (s != null
                    && !s.IsDestroyed
                    && !s.Inoperable.Value
                    && (injected == null || !injected.Contains(s)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Ensures a land SAM launcher with native <c>ExternalGuidingSystems</c> binds its own battery FCR
        /// before CecMod injects any remote Tier 1 consort radars (which would otherwise cause vanilla
        /// <c>CheckExternalRadarGuidance</c> to see an active sensor and skip <c>SearchForExternalGuidance</c>).
        /// </summary>
        private static void EnsureNativeLandBatteryRadarsBound(WeaponSystem ws)
        {
            if (ws?._baseObject == null || ws._vwp == null) return;
            ObjectBase launcher = ws._baseObject;
            if (launcher is Vessel || launcher is Aircraft) return;

            var extNames = ws._vwp._externalGuidingSystems;
            var associated = ws._vwp._associatedSensors;
            if (extNames == null || extNames.Count == 0 || associated == null) return;
            if (launcher._taskforce?.TaskforceObjects == null) return;
            if (HasActiveNativeAssociatedRadar(ws)) return;

            if (!_injectedExternalNames.TryGetValue(ws, out var injectedExt) || injectedExt == null || injectedExt.Count == 0)
            {
                ws.SearchForExternalGuidance();
                return;
            }

            float radiusSq = ws._vwp._externalSensorSearchRadius * ws._vwp._externalSensorSearchRadius;
            if (radiusSq <= 0f) return;

            bool addedAny = false;
            var tfObjects = launcher._taskforce.TaskforceObjects;
            for (int i = 0; i < tfObjects.Count; i++)
            {
                ObjectBase obj = tfObjects[i];
                if (obj == null || obj.IsDestroyed || !obj.isUnit())
                    continue;
                if ((obj.transform.position - launcher.transform.position).sqrMagnitude > radiusSq)
                    continue;

                var systems = obj._obp?._sensorSystems;
                if (systems == null) continue;
                for (int j = 0; j < systems.Count; j++)
                {
                    SensorSystem s = systems[j];
                    if (s == null || string.IsNullOrEmpty(s._systemName)) continue;
                    if (!extNames.Contains(s._systemName) || injectedExt.Contains(s._systemName)) continue;
                    if (!associated.Contains(s))
                    {
                        associated.Add(s);
                        addedAny = true;
                    }
                }
            }

            if (addedAny)
            {
                ws.SortAssociatedSensors();
            }
        }

        public static bool HasActiveRemoteAssociatedRadar(WeaponSystem ws)
        {
            if (ws?._vwp?._associatedSensors == null || ws._baseObject == null) return false;
            var sensors = ws._vwp._associatedSensors;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (sensors[i] is SensorSystemRadar r
                    && r._baseObject != null
                    && r._baseObject != ws._baseObject
                    && !r._baseObject.IsDestroyed
                    && !r.IsDestroyed
                    && !r.Inoperable.Value
                    && r.IsOn.Value
                    && !IsNativeExternalBatteryFcr(ws, r))
                {
                    return true;
                }
            }
            return false;
        }

        public static void EnsureConsortRadarsFresh(WeaponSystem ws, AmmunitionParameters ap = null)
        {
            if (ws?._baseObject == null || ws._vwp == null) return;
            double now = GameTime.missionElapsedTime;
            var refreshState = _consortRefreshStates.GetOrCreateValue(ws);
            if (now < refreshState.NextRefreshTime - 6.0 || now < refreshState.LastSyncTime)
            {
                refreshState.NextRefreshTime = 0.0;
                refreshState.LastSyncTime = -1000.0;
            }
            if (GetPlatformProfile(ws._baseObject).CecTier == CecTier.Tier1)
            {
                bool missingRemote = !HasActiveRemoteAssociatedRadar(ws);
                if (now >= refreshState.NextRefreshTime || (missingRemote && now >= refreshState.NextRefreshTime - 4.75))
                {
                    EnsureNativeLandBatteryRadarsBound(ws);
                    RefreshConsortRadars(ws);
                    refreshState.ConsortVersion++;
                    refreshState.NextRefreshTime = now + (HasActiveRemoteAssociatedRadar(ws) ? 5.0 : 0.25);
                }
            }

            if (ap != null)
            {
                if (!ReferenceEquals(refreshState.LastSyncedAp, ap)
                    || refreshState.LastSyncedVersion != refreshState.ConsortVersion
                    || now < refreshState.LastSyncTime
                    || (now - refreshState.LastSyncTime) >= 1.0)
                {
                    SyncConsortIlluminatorsToAmmo(ws, ap);
                    refreshState.LastSyncedAp = ap;
                    refreshState.LastSyncedVersion = refreshState.ConsortVersion;
                    refreshState.LastSyncTime = now;
                }
            }
        }

        // =========================================================================================
        // 6. SITUATIONAL AWARENESS & TELEMETRY
        // =========================================================================================

        public static bool CanSensorGuideAmmo(SensorSystem sensor, AmmunitionParameters ap)
        {
            if (sensor == null || ap == null) return true;

            var mp = GetMissileProfile(ap);
            bool isSarh = IsSarhMissile(ap);

            if (IsAwacsRadar(sensor))
            {
                if (isSarh) return false;
                if (mp.CecTier == CecTier.Tier0 || mp.CecTier == CecTier.Tier3) return false;
                return ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance;
            }

            if (IsNonAirSearchHelperSensor(sensor))
            {
                // Passive GPS/GLONASS/command weapon helpers never guide air-defense missiles,
                // while remaining valid for their own surface/land weapons.
                return ap._targetType != Ammunition.Target.AAW;
            }

            if (IsSyntheticDatalinkSensor(sensor))
            {
                if (mp.CecTier == CecTier.Tier0)
                    return false;
                // Vanilla SensorSystem.CanGuideAmmo already enforced _isDatalinkGuidance -> IsDatalink
                // and _compatibleGuidanceSystems. Allow both Datalink and RadioCommand mid-course
                // missiles on own-ship synthetic guidance nodes regardless of ExtendedGuidance presence
                // or Tier 3 local-only classification.
                return ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance;
            }

            if (sensor is SensorSystemRadar roleRadar)
            {
                var rp = roleRadar._radar?._rp;
                if (rp == null || !CanRadarRoleGuideTargetType(rp._role, ap._targetType))
                    return false;
            }

            if (IsPureCwDishIlluminator(sensor._systemName))
            {
                if (!isSarh)
                {
                    // Prefer dedicated MFR / synthetic mid-course nodes when available so CW illuminators
                    // are not wasted on Terminal ARH / Command missiles, but do not hard-block mid-era or
                    // legacy ships whose only compatible FCR for the launcher is a tracking/CW dish
                    // (e.g. STIR / Mk 92 / CEROS-200 / LJG-316 / RTN-30X guiding ESSM Blk II, HQ-16C, etc.).
                    return !PlatformHasDedicatedMidCourseSensor(sensor._baseObject, ap._associatedSensors, ap);
                }
                if (sensor is SensorSystemRadar cwRadar && mp.RequiredSarhFamily != SarhIllumFamily.None)
                {
                    SarhIllumFamily rFam = GetSarhFamily(cwRadar);
                    if (rFam != SarhIllumFamily.None && rFam != mp.RequiredSarhFamily)
                        return false;
                }
                return true;
            }

            if (isSarh && sensor is SensorSystemRadar sarhRadar && mp.RequiredSarhFamily != SarhIllumFamily.None)
            {
                SarhIllumFamily rFam = GetSarhFamily(sarhRadar);
                if (rFam != SarhIllumFamily.None && rFam != mp.RequiredSarhFamily)
                    return false;
            }

            return true;
        }

        private static bool PlatformHasDedicatedMidCourseSensor(
            ObjectBase platform,
            List<SensorSystem> associated,
            AmmunitionParameters ap)
        {
            if (platform?._obp?._sensorSystems == null) return false;
            bool filterByAssociated = associated != null && associated.Count > 0;
            var systems = platform._obp._sensorSystems;
            for (int i = 0; i < systems.Count; i++)
            {
                if (systems[i] is SensorSystemRadar r)
                {
                    if (r.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null) continue;
                    if (IsNonAirSearchHelperSensor(r)) continue;
                    if (IsSyntheticDatalinkSensor(r) || GetRadarProfile(r).IsMfr)
                    {
                        if (filterByAssociated && !associated.Contains(r)) continue;
                        if (ap != null)
                        {
                            if (r._isDatalinkGuidance && (ap._midCourseCorrection == null || !ap._midCourseCorrection.IsDatalink))
                                continue;
                            if (IsSyntheticDatalinkSensor(r) && (ap._midCourseCorrection == null || !ap._midCourseCorrection.AllowsLauncherGuidance))
                                continue;
                            if (ap._compatibleGuidanceSystems != null
                                && ap._compatibleGuidanceSystems.Count > 0
                                && !ap._compatibleGuidanceSystems.Contains(r._systemName))
                                continue;
                        }
                        return true;
                    }
                }
            }
            return false;
        }

        public static bool HasCooperativeAirTrack(ObjectBase shooter, ObjectBase target, ObjectBase.SensorRangeOptions options = default)
        {
            if (shooter == null || shooter.IsDestroyed || target == null || target.IsDestroyed) return false;
            if (!target.isAirTarget()) return false;

            var tf = shooter._taskforce;
            if (tf == null) return false;

            var shooterProfile = GetPlatformProfile(shooter);
            if (shooterProfile.CecTier == CecTier.Tier0) return false;

            float shooterAntennaY = DatalinkMastHeight(shooter, requireRadarOn: false);
            if (shooterAntennaY < 0f) return false;

            var shooterPos = shooter.transform.position;

            bool CheckCoop(ObjectBase coop)
            {
                if (coop == null || coop == shooter || coop.IsDestroyed) return false;
                float linkDist = HorizontalDistance(shooterPos, coop.transform.position);
                if (!TryResolveQualifiedDatalink(shooter, coop, linkDist, requireTier1OrSatcom: false)) return false;

                return SharedTrackVisible(shooter, coop, target);
            }

            if (tf._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                    if (CheckCoop(tf._taskforceAircraft[i])) return true;
            }
            if (tf._taskforceHelicopters != null)
            {
                for (int i = 0; i < tf._taskforceHelicopters.Count; i++)
                    if (CheckCoop(tf._taskforceHelicopters[i])) return true;
            }
            if (tf._taskforceVessels != null)
            {
                for (int i = 0; i < tf._taskforceVessels.Count; i++)
                    if (CheckCoop(tf._taskforceVessels[i])) return true;
            }

            return false;
        }

        public static bool HasCooperativeTrack(ObjectBase shooter, ObjectBase target)
        {
            if (shooter == null || shooter.IsDestroyed || target == null || target.IsDestroyed) return false;
            return HasCooperativeAirTrack(shooter, target);
        }

        public static bool HasRemoteFcrCoverage(ObjectBase shooter, AmmunitionParameters ap, ObjectBase target)
        {
            return CanPerformLaunchOnRemote(shooter, ap, target);
        }

        internal static bool SharedTrackVisible(ObjectBase receiver, ObjectBase sender, ObjectBase target)
            => receiver == null || receiver == sender
                ? CooperatorSeesTarget(sender, target)
                : CecModuleSimulation.SharedTrack(receiver, sender, target, CooperatorSeesTarget(sender, target));

        internal static bool CooperatorSeesTarget(ObjectBase cooperator, ObjectBase target)
        {
            if (cooperator?._obp?._sensorSystems == null || target == null || target.IsDestroyed)
                return false;
            if (target.isAirTarget() && IsPlatformInAirRadarEmcon(cooperator))
                return false;

            var systems = cooperator._obp._sensorSystems;
            int radarStateMask = 0;
            int sysCount = systems.Count < 32 ? systems.Count : 32;
            for (int i = 0; i < sysCount; i++)
            {
                if (systems[i] is SensorSystemRadar rm && UsableGuidanceRadar(rm))
                    radarStateMask |= 1 << i;
            }

            double now = CheckCacheClock();
            long sightKey = ((long)cooperator.UniqueID << 32) | (uint)target.UniqueID;
            if (_cooperatorSightCache.TryGetValue(sightKey, out SightCacheEntry cachedSight)
                && cachedSight.RadarStateMask == radarStateMask
                && now >= cachedSight.Time
                && (now - cachedSight.Time) < CooperatorSightCacheTtlSec)
            {
                return cachedSight.CanSee;
            }

            bool canSee = false;
            float distToTarget = HorizontalDistance(cooperator.transform.position, target.transform.position);
            var unjammedOptions = new ObjectBase.SensorRangeOptions
            {
                IgnoreSelfScreeningJammers = true,
                IgnoreTargetJamming = true,
                IgnoreAllOffensiveJamming = true
            };

            for (int i = 0; i < systems.Count; i++)
            {
                if (!(systems[i] is SensorSystemRadar r)) continue;
                if (IsSyntheticDatalinkSensor(r) || IsNonAirSearchHelperSensor(r)) continue;
                if (r._type != SensorSystemRadar.RadarType.Search
                    && r._type != SensorSystemRadar.RadarType.DirectedSearch
                    && r._type != SensorSystemRadar.RadarType.Targeting)
                    continue;
                if (!UsableGuidanceRadar(r)) continue;
                if (target.isAirTarget() && !r.CanSeeAirTargets) continue;
                if (!RadarCanSee(r, target)) continue;

                if ((cooperator._spottedObjects != null && cooperator._spottedObjects.Contains(target))
                    || (r._detectedObjects != null && r._detectedObjects.Contains(target)))
                {
                    canSee = true;
                    break;
                }

                var rangeData = r.GetRange(target);
                if (rangeData.Distance > 0f && distToTarget <= rangeData.Distance)
                {
                    canSee = true;
                    break;
                }

                var unjammedData = r.GetRange(target, unjammedOptions);
                if (unjammedData.Distance > 0f && distToTarget <= unjammedData.Distance)
                {
                    canSee = true;
                    break;
                }
            }

            if (_cooperatorSightCache.Count >= MaxDynamicCacheEntries)
                _cooperatorSightCache.Clear();
            _cooperatorSightCache[sightKey] = new SightCacheEntry
            {
                Time = now,
                RadarStateMask = radarStateMask,
                CanSee = canSee
            };
            return canSee;
        }

        // =========================================================================================
        // 7. HOVER TELEMETRY & UI FORMATTERS
        // =========================================================================================

        public static ObjectBase FindBestTrackingCooperator(ObjectBase shooter, ObjectBase target, bool enforceReach = true)
        {
            if (shooter == null || target == null || target.IsDestroyed) return null;
            var tf = shooter._taskforce ?? Globals._playerTaskforce;
            if (tf == null) return null;

            ObjectBase best = null;
            bool bestInReach = false;
            int bestRank = -1;
            bool bestIsTier1 = false;
            float bestDistSq = float.MaxValue;

            void Check(ObjectBase coop)
            {
                if (coop == null || coop == shooter || coop.IsDestroyed) return;
                InteractionTier tier = EvaluateInteraction(shooter, coop);
                if (tier == InteractionTier.Incompatible || !SharedTrackVisible(shooter, coop, target)) return;

                bool inReach = true;
                if (!shooter.IsDestroyed)
                {
                    float linkDist = HorizontalDistance(shooter.transform.position, coop.transform.position);
                    inReach = enforceReach ? ArePlatformsInDatalinkReach(shooter, coop, linkDist)
                        : CecConfig.RealisticDatalinkHorizon || linkDist <= LegacyReach(shooter, coop);
                    if (enforceReach && !inReach) return;
                }

                int rank = GetEffectiveInteractionRank(tier);
                bool isTier1 = CecModuleSimulation.GetState(coop).Role(GetPlatformProfile(coop).CecTier) == CecRole.Tier1;
                float distSq = (coop.transform.position - target.transform.position).sqrMagnitude;

                bool isBetter = (inReach && !bestInReach)
                    || (inReach == bestInReach && (rank > bestRank
                        || (rank == bestRank && isTier1 && !bestIsTier1)
                        || (rank == bestRank && isTier1 == bestIsTier1 && distSq < bestDistSq)));

                if (isBetter)
                {
                    bestInReach = inReach;
                    bestRank = rank;
                    bestIsTier1 = isTier1;
                    bestDistSq = distSq;
                    best = coop;
                }
            }

            if (tf._taskforceAircraft != null)
                for (int i = 0; i < tf._taskforceAircraft.Count; i++) Check(tf._taskforceAircraft[i]);

            if (tf._taskforceHelicopters != null)
                for (int i = 0; i < tf._taskforceHelicopters.Count; i++) Check(tf._taskforceHelicopters[i]);

            if (tf._taskforceVessels != null)
                for (int i = 0; i < tf._taskforceVessels.Count; i++) Check(tf._taskforceVessels[i]);

            return best;
        }

        public static SensorSystemRadar FindConsortIlluminatorForTarget(ObjectBase shooter, AmmunitionParameters ap, ObjectBase target)
        {
            if (shooter == null || ap == null || target == null || target.IsDestroyed) return null;
            var tf = shooter._taskforce;
            if (tf == null) return null;

            var shooterProfile = GetPlatformProfile(shooter);
            bool shooterSatcom = (shooterProfile.Datalinks & DatalinkStandard.SatcomUplink) != 0;
            if (shooterProfile.CecTier != CecTier.Tier1 && !shooterSatcom) return null;

            var missileProfile = GetMissileProfile(ap);
            if (missileProfile.CecTier == CecTier.Tier3 || missileProfile.CecTier == CecTier.Tier0) return null;

            SensorSystemRadar best = null;
            float bestDistSq = float.MaxValue;

            void Check(ObjectBase consort)
            {
                if (consort == null || consort == shooter || consort.IsDestroyed) return;
                if (IsPlatformInAirRadarEmcon(consort)) return;
                InteractionTier tier = EvaluateInteraction(shooter, consort);
                if (tier != InteractionTier.Tier1_FullCec && tier != InteractionTier.SatcomGlobal && tier != InteractionTier.Tier1_IntraFlightOnly)
                    return;

                float linkDist = HorizontalDistance(shooter.transform.position, consort.transform.position);
                if (!ArePlatformsInDatalinkReach(shooter, consort, linkDist)) return;

                var systems = consort._obp?._sensorSystems;
                if (systems == null) return;

                for (int i = 0; i < systems.Count; i++)
                {
                    if (!(systems[i] is SensorSystemRadar r)) continue;
                    if (!CanRadarIlluminateSarh(r, ap, shooter) || r._mountObject == null) continue;

                    if (GetRadarProfile(r).IsMfr)
                        EnsureMidCourseChannels(r);

                    if (!r.HasFreeChannels()) continue;
                    bool canSee = RadarCanSee(r, target)
                        && (!IsPureCwDishIlluminator(r._systemName) || SharedTrackVisible(shooter, consort, target));
                    if (!canSee) continue;

                    float distSq = (r._mountObject.transform.position - target.transform.position).sqrMagnitude;
                    if (distSq < bestDistSq)
                    {
                        bestDistSq = distSq;
                        best = r;
                    }
                }
            }

            if (tf._taskforceVessels != null)
                for (int i = 0; i < tf._taskforceVessels.Count; i++) Check(tf._taskforceVessels[i]);

            if (tf._taskforceAircraft != null)
                for (int i = 0; i < tf._taskforceAircraft.Count; i++) Check(tf._taskforceAircraft[i]);

            return best;
        }

        private static string FormatSingleDatalinkStandard(DatalinkStandard s)
        {
            return s switch
            {
                DatalinkStandard.Usg2Cec => "USG-2/3 CEC",
                DatalinkStandard.Ttnt => "TTNT",
                DatalinkStandard.Jsidls => "JSIDLS",
                DatalinkStandard.Hn900 => "HN-900",
                DatalinkStandard.RuFortTvm => "Fort-TVM",
                DatalinkStandard.Tks2Apd518 => "TKS-2 / APD-518",
                DatalinkStandard.RuNavalTactical => "RU Naval Link",
                DatalinkStandard.Ifdl => "IFDL",
                DatalinkStandard.Madl => "MADL",
                DatalinkStandard.Link16 => "Link 16",
                DatalinkStandard.Link11 => "Link 11",
                DatalinkStandard.SatcomUplink => "SATCOM",
                _ => null
            };
        }

        public static string GetDatalinkProtocolDisplayName(DatalinkStandard d1, DatalinkStandard d2)
        {
            DatalinkStandard shared = d1 & d2;

            if ((shared & DatalinkStandard.Usg2Cec) != 0) return "USG-2/3 CEC";
            if ((shared & DatalinkStandard.Ttnt) != 0) return "TTNT";
            if ((shared & DatalinkStandard.Jsidls) != 0) return "JSIDLS";
            if ((shared & DatalinkStandard.Hn900) != 0) return "HN-900";
            if ((shared & DatalinkStandard.RuFortTvm) != 0) return "Fort-TVM";
            if ((shared & DatalinkStandard.Tks2Apd518) != 0) return "TKS-2 / APD-518";
            if ((shared & DatalinkStandard.RuNavalTactical) != 0) return "RU Naval Link";
            if ((shared & DatalinkStandard.Madl) != 0) return "MADL";
            if ((shared & DatalinkStandard.Ifdl) != 0) return "IFDL";
            if ((shared & DatalinkStandard.Link16) != 0) return "Link 16";
            if ((shared & DatalinkStandard.Link11) != 0) return "Link 11";
            if ((shared & DatalinkStandard.SatcomUplink) != 0) return "SATCOM";

            DatalinkStandard combined = d1 | d2;
            if ((combined & (DatalinkStandard.Ifdl | DatalinkStandard.Madl)) != 0
                && (combined & (DatalinkStandard.Usg2Cec | DatalinkStandard.Ttnt)) != 0)
                return "MADL/IFDL GW";
            if ((combined & DatalinkStandard.Usg2Cec) != 0 && (combined & DatalinkStandard.Ttnt) != 0)
                return "USG-2/3 / TTNT";
            if ((combined & DatalinkStandard.Jsidls) != 0 && (combined & DatalinkStandard.Hn900) != 0)
                return "JSIDLS / HN-900";
            if ((combined & DatalinkStandard.RuFortTvm) != 0 && (combined & DatalinkStandard.RuNavalTactical) != 0)
                return "Fort-TVM / RU Link";

            foreach (DatalinkStandard s in CecDataTables.GetIndividualStandards(combined))
            {
                string label = FormatSingleDatalinkStandard(s);
                if (label != null) return label;
            }

            return "Datalink";
        }

        public static string GetDatalinkProtocolDisplayName(ObjectBase u1, ObjectBase u2)
        {
            if (u1 == null && u2 == null) return "Datalink";
            if (u1 == null)
            {
                var p2 = GetPlatformProfile(u2);
                return GetDatalinkProtocolDisplayName(p2.Datalinks, p2.Datalinks);
            }
            if (u2 == null || u1 == u2)
            {
                var p1 = GetPlatformProfile(u1);
                return GetDatalinkProtocolDisplayName(p1.Datalinks, p1.Datalinks);
            }

            ResolveBestDatalinkPair(u1, u2, out DatalinkStandard s1, out DatalinkStandard s2, out bool usedGateway);
            if (s1 != DatalinkStandard.None && s2 != DatalinkStandard.None)
            {
                string n1 = FormatSingleDatalinkStandard(s1);
                string n2 = FormatSingleDatalinkStandard(s2);
                if (s1 == s2 && n1 != null)
                    return usedGateway ? $"{n1} (GW)" : n1;
                if (n1 != null && n2 != null)
                    return usedGateway ? $"{n1} / {n2} (GW)" : $"{n1} / {n2}";
            }

            var prof1 = GetPlatformProfile(u1);
            var prof2 = GetPlatformProfile(u2);
            return GetDatalinkProtocolDisplayName(prof1.Datalinks, prof2.Datalinks);
        }

        public static string GetHoverTelemetryTag(ObjectBase shooter, AmmunitionParameters ap, ObjectBase target)
        {
            if (shooter == null || ap == null || target == null || target.IsDestroyed)
                return null;

            var shooterProfile = GetPlatformProfile(shooter);
            var missileProfile = GetMissileProfile(ap);

            ObjectBase tracker = FindBestTrackingCooperator(shooter, target);
            if (tracker == null)
                return null;

            var trackerProfile = GetPlatformProfile(tracker);
            InteractionTier interaction = EvaluateInteraction(shooter, tracker);
            string protocol = GetDatalinkProtocolDisplayName(shooter, tracker);

            bool isSarh = IsSarhMissile(ap);
            bool canUseTier1Remote =
                (shooterProfile.CecTier == CecTier.Tier1 || (shooterProfile.Datalinks & DatalinkStandard.SatcomUplink) != 0)
                && missileProfile.CecTier != CecTier.Tier3
                && missileProfile.CecTier != CecTier.Tier0;

            bool hasTier1Link =
                canUseTier1Remote
                && (trackerProfile.CecTier == CecTier.Tier1 || (trackerProfile.Datalinks & DatalinkStandard.SatcomUplink) != 0)
                && (interaction == InteractionTier.Tier1_FullCec
                    || interaction == InteractionTier.SatcomGlobal
                    || interaction == InteractionTier.Tier1_IntraFlightOnly);

            // Tier 1 Forward Pass / Own-Ship Terminal LOR (SARH, e.g. SM-2MR)
            if (isSarh)
            {
                SensorSystemRadar illum = canUseTier1Remote
                    ? FindConsortIlluminatorForTarget(shooter, ap, target)
                    : null;
                if (illum != null)
                {
                    string shipName = illum._baseObject?.getName() ?? "Consort";
                    string radarName = illum._systemName ?? "CW";
                    return $"<Run Foreground=\"#81C784\">Forward Pass: {shipName} [{radarName}]</Run><LineBreak/>";
                }

                string trackerName = Patches.DatalinkUiPatch.FormatCleanUnitName(tracker)
                    .Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;");
                string safeProtocol = (protocol ?? "CEC")
                    .Replace("&", "&amp;")
                    .Replace("<", "&lt;")
                    .Replace(">", "&gt;");

                SensorSystemRadar ownIllum = canUseTier1Remote
                    ? FindOwnShipTerminalIlluminatorForLor(shooter, ap, target)
                    : null;
                if (ownIllum != null)
                {
                    string illumName = (ownIllum._systemName ?? "CW")
                        .Replace("&", "&amp;")
                        .Replace("<", "&lt;")
                        .Replace(">", "&gt;");
                    return $"<Run Foreground=\"#4FC3F7\">CEC LOR: {trackerName} [{safeProtocol} | Own {illumName} Terminal]</Run><LineBreak/>";
                }

                if (hasTier1Link)
                {
                    if (HasAwacsRadar(tracker))
                    {
                        if (ap._midCourseCorrection != null && ap._midCourseCorrection.AllowsLauncherGuidance)
                        {
                            return $"<Run Foreground=\"#FFF176\">Cued via {safeProtocol}: {trackerName} (Below own CW horizon at intercept)</Run><LineBreak/>";
                        }

                        return $"<Run Foreground=\"#FFF176\">Cued via {safeProtocol}: {trackerName} (Own radar/CW LOS required for SARH)</Run><LineBreak/>";
                    }

                    return $"<Run Foreground=\"#FFF176\">Cued via {safeProtocol}: No CW illuminator LOS (Local radar lock required)</Run><LineBreak/>";
                }

                return $"<Run Foreground=\"#FFF176\">Cued via {safeProtocol} (Local radar lock required to fire)</Run><LineBreak/>";
            }

            // Tier 1 Blind OTH / EMCON (ARH, e.g. SM-6)
            if (shooterProfile.CecTier == CecTier.Tier1 &&
                trackerProfile.CecTier == CecTier.Tier1 &&
                (interaction == InteractionTier.Tier1_FullCec || interaction == InteractionTier.SatcomGlobal || interaction == InteractionTier.Tier1_IntraFlightOnly) &&
                missileProfile.AllowLaunchOnRemote)
            {
                string guiderName = tracker.getName();
                return $"<Run Foreground=\"#4FC3F7\">CEC Track: {guiderName} [{protocol} | Tier 1]</Run><LineBreak/>";
            }

            // Tier 2 Cue Only
            if (interaction == InteractionTier.Tier2_CueOnly ||
                interaction == InteractionTier.Tier2_MidcourseRescue ||
                shooterProfile.CecTier >= CecTier.Tier2 ||
                missileProfile.CecTier >= CecTier.Tier2)
            {
                return $"<Run Foreground=\"#FFF176\">Cued via {protocol} (Local radar lock required to fire)</Run><LineBreak/>";
            }

            return null;
        }

        public static string FormatMissileDatalinkUiString(Missile m, SensorSystemRadar activeRadar, ObjectBase guider, ObjectBase launcher)
        {
            if (guider == null) return string.Empty;

            string guiderName = Patches.DatalinkUiPatch.FormatCleanUnitName(guider);
            var guiderProfile = GetPlatformProfile(guider);

            bool isNativeBatteryFcr = launcher != null && activeRadar != null
                && IsNativeExternalBatteryFcr(launcher, activeRadar, m?._weaponSystem);
            bool isRemote = launcher != null && guider != launcher && !isNativeBatteryFcr;
            bool isAwacs = (guider is Aircraft || guider is Helicopter) && (activeRadar != null && IsAwacsRadar(activeRadar));
            bool isSynth = activeRadar != null && IsSyntheticDatalinkSensor(activeRadar);
            bool isSarh = IsSarhMissile(m?._ap);
            bool isRescue = m != null && (m.ConnectionLost.Value || (launcher != null && (launcher.IsDestroyed || IsPlatformInAirRadarEmcon(launcher))));

            InteractionTier interaction = isRemote
                ? EvaluateInteraction(launcher, guider)
                : (guiderProfile.CecTier == CecTier.Tier1 ? InteractionTier.Tier1_FullCec : InteractionTier.Tier2_MidcourseRescue);

            string baseProto = isRemote
                ? GetDatalinkProtocolDisplayName(launcher, guider)
                : GetDatalinkProtocolDisplayName(guider, guider);

            string protocol;
            string tierStr;
            var guiderRole = CecModuleSimulation.GetState(guider).Role(guiderProfile.CecTier);

            if (guiderRole == CecRole.Tier1
                && (interaction == InteractionTier.Tier1_FullCec
                    || interaction == InteractionTier.Tier1_IntraFlightOnly
                    || interaction == InteractionTier.SatcomGlobal))
            {
                protocol = baseProto;
                if (isAwacs)
                    tierStr = "Tier 1 AWACS";
                else if (isSarh && !isSynth)
                    tierStr = "Tier 1 SARH";
                else
                    tierStr = "Tier 1";
            }
            else if ((guiderRole == CecRole.Tier1 || guiderRole == CecRole.Tier2)
                     && (!isRemote || interaction >= InteractionTier.Tier2_CueOnly))
            {
                protocol = (isRemote && isRescue) ? $"{baseProto} Rescue" : baseProto;
                tierStr = isAwacs ? "Tier 2 AWACS" : "Tier 2";
            }
            else
            {
                protocol = isRemote ? baseProto : "Local FCR";
                tierStr = "Tier 3";
            }

            int mapId = Patches.DatalinkUiPatch.GetUnitContactId(guider);
            string idTag = mapId > 0 ? $"{mapId} " : "";
            if (AegisTimeShareManager.TryGetStatusLabel(m, out string aegisLabel))
                return $"{idTag}{guiderName} [{protocol} | {tierStr} | {aegisLabel}]";
            return $"{idTag}{guiderName} [{protocol} | {tierStr}]";
        }
    }
}
