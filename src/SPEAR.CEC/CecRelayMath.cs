#nullable disable
using System;

namespace SPEAR.CEC
{
    public enum CecRelayTier { None = 0, TierC_HeloOrFighter = 1, TierB_SurfaceShip = 2, TierA_DedicatedAirGateway = 3 }

    public static class CecRelayMath
    {
        private static readonly string[] GatewayNames =
        {
            "e-2", "e-3", "a-50", "kj-", "globaleye", "e-7", "bacn", "e-11",
            "eq-4", "ec-130", "p-8", "p-3", "il-38", "tu-142", "s-3"
        };

        public static bool IsStrictLosMicrowave(DatalinkStandard std) =>
            (std & (DatalinkStandard.Usg2Cec | DatalinkStandard.Ttnt | DatalinkStandard.Madl | DatalinkStandard.Ifdl)) != 0;
        public static bool IsStrictLosTactical(DatalinkStandard std) =>
            (std & (DatalinkStandard.Link16 | DatalinkStandard.Jsidls | DatalinkStandard.Tks2Apd518 | DatalinkStandard.RuFortTvm)) != 0;
        public static bool IsHfGroundwave(DatalinkStandard std) =>
            (std & (DatalinkStandard.Link11 | DatalinkStandard.Hn900 | DatalinkStandard.RuNavalTactical)) != 0;
        public static bool IsSatcom(DatalinkStandard std) => (std & DatalinkStandard.SatcomUplink) != 0;

        // Mixed pairs are constrained by the shorter leg. Distances are in Unity units.
        internal static float Reach(DatalinkStandard std, bool ships, float horizon, float factor, bool legacyUnlimited, float cap)
        {
            if (!CecConfig.RealisticDatalinkHorizon)
                return CecAvailability.Range(legacyUnlimited ? float.PositiveInfinity : horizon, cap, factor);
            if (IsSatcom(std)) return CecAvailability.Range(float.PositiveInfinity, 300f * 27.559496f, factor);
            if (ships && IsHfGroundwave(std) && !IsStrictLosMicrowave(std) && !IsStrictLosTactical(std))
                return 250f * 27.559496f * factor;
            return horizon * factor;
        }

        internal static InteractionTier SatelliteTier => CecConfig.RealisticDatalinkHorizon
            ? InteractionTier.Tier2_CueOnly : InteractionTier.SatcomGlobal;

        public static CecRelayTier ClassifyRelayTierFromMetadata(bool isAir, bool isHelo, bool isVessel,
            bool isGateway, CecTier cecTier, string idOrName)
        {
            if (cecTier == CecTier.Tier0) return CecRelayTier.None;
            if (isAir)
            {
                if (isGateway) return CecRelayTier.TierA_DedicatedAirGateway;
                if (idOrName != null)
                    for (int i = 0; i < GatewayNames.Length; i++)
                        if (idOrName.IndexOf(GatewayNames[i], StringComparison.OrdinalIgnoreCase) >= 0)
                            return CecRelayTier.TierA_DedicatedAirGateway;
            }
            if (isVessel) return CecRelayTier.TierB_SurfaceShip;
            return isHelo || (isAir && (cecTier == CecTier.Tier1 || cecTier == CecTier.Tier2))
                ? CecRelayTier.TierC_HeloOrFighter : CecRelayTier.None;
        }

        public static int GetRelayMaxConcurrentLinks(CecRelayTier tier) => tier switch
        {
            CecRelayTier.TierA_DedicatedAirGateway => 10,
            CecRelayTier.TierB_SurfaceShip => 6,
            CecRelayTier.TierC_HeloOrFighter => 3,
            _ => 0
        };

        public static float GetRelayTierBias(CecRelayTier tier) => tier switch
        {
            CecRelayTier.TierA_DedicatedAirGateway => -.25f,
            CecRelayTier.TierB_SurfaceShip => -.10f,
            _ => 0f
        };

        internal static bool Prefer(float score, int id, float bestScore, int bestId) =>
            score < bestScore || (score == bestScore && id < bestId);

        public static float ComputeRelayScore(float worstHopLoad, CecRelayTier tier, float totalDistNm)
            => worstHopLoad + GetRelayTierBias(tier) + .0005f * totalDistNm;
    }
}
