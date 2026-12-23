using System;

namespace SPEAR.Core
{
    public enum CicDatalinkRole
    {
        Offline = 0,
        Cooperative = 1,
        AutomatedC2 = 2,
        TrackRelay = 3,
        ReceiveOnly = 4
    }

    public readonly struct CicDatalinkDecision
    {
        public int ReactionTier { get; }
        public CicDatalinkRole Role { get; }
        public bool CanSend { get; }

        public CicDatalinkDecision(int reactionTier, CicDatalinkRole role, bool canSend)
        {
            ReactionTier = reactionTier;
            Role = role;
            CanSend = canSend;
        }
    }

    /// <summary>
    /// Pure, allocation-free mapping from CEC platform tier and live radar-damage state
    /// to Sea Power's native ReactionTime datalink tier (0..5) and broadcast permission.
    /// Unlisted platforms with no authored tier and no service entry year default to standalone Tier 0.
    /// </summary>
    public static class CicDatalinkMath
    {
        public const int StandaloneTier = 0;
        public const int EarlyManualTier = 1;
        public const int ReceiveOnlyTier = 2;
        public const int TrackRelayTier = 3;
        public const int AutomatedC2Tier = 4;
        public const int CooperativeTier = 5;

        public static CicDatalinkDecision Resolve(
            bool hasCecProfile,
            int cecTierValue,
            bool availabilityOffline,
            bool availabilityReduced,
            int availabilityDelaySeconds,
            int authoredDatalinkTier,
            int serviceEntryYear)
        {
            if (hasCecProfile)
            {
                CicDatalinkRole role = MapCecRole(
                    cecTierValue,
                    availabilityOffline,
                    availabilityReduced,
                    availabilityDelaySeconds);
                return new CicDatalinkDecision(
                    ToReactionTier(role),
                    role,
                    CanTransmit(role));
            }

            int baseTier = ResolveUnlistedBaseTier(authoredDatalinkTier, serviceEntryYear);
            return ApplyDamageToUnlistedTier(baseTier, availabilityOffline, availabilityReduced, availabilityDelaySeconds);
        }

        public static CicDatalinkRole MapCecRole(
            int cecTierValue,
            bool offline,
            bool reduced,
            int delaySeconds)
        {
            if (cecTierValue <= 0 || offline)
                return CicDatalinkRole.Offline;

            if (!reduced)
            {
                return cecTierValue switch
                {
                    1 => CicDatalinkRole.Cooperative,
                    2 => CicDatalinkRole.AutomatedC2,
                    3 => CicDatalinkRole.TrackRelay,
                    _ => CicDatalinkRole.Offline
                };
            }

            if (delaySeconds >= 12 || cecTierValue == 3)
                return CicDatalinkRole.ReceiveOnly;

            return cecTierValue == 1
                ? CicDatalinkRole.AutomatedC2
                : CicDatalinkRole.TrackRelay;
        }

        public static int ToReactionTier(CicDatalinkRole role)
        {
            return role switch
            {
                CicDatalinkRole.Cooperative => CooperativeTier,
                CicDatalinkRole.AutomatedC2 => AutomatedC2Tier,
                CicDatalinkRole.TrackRelay => TrackRelayTier,
                CicDatalinkRole.ReceiveOnly => ReceiveOnlyTier,
                _ => StandaloneTier
            };
        }

        public static bool CanTransmit(CicDatalinkRole role)
        {
            return role != CicDatalinkRole.Offline && role != CicDatalinkRole.ReceiveOnly;
        }

        public static int ResolveUnlistedBaseTier(int authoredDatalinkTier, int serviceEntryYear)
        {
            if (authoredDatalinkTier >= 0)
                return Math.Min(CooperativeTier, authoredDatalinkTier);

            if (serviceEntryYear <= 0)
                return StandaloneTier;

            if (serviceEntryYear < 1970)
                return EarlyManualTier;

            if (serviceEntryYear < 1985)
                return AutomatedC2Tier;

            return CooperativeTier;
        }

        private static CicDatalinkDecision ApplyDamageToUnlistedTier(
            int baseTier,
            bool offline,
            bool reduced,
            int delaySeconds)
        {
            if (baseTier <= StandaloneTier || offline)
                return new CicDatalinkDecision(StandaloneTier, CicDatalinkRole.Offline, canSend: false);

            if (!reduced)
            {
                CicDatalinkRole intactRole = baseTier >= CooperativeTier
                    ? CicDatalinkRole.Cooperative
                    : baseTier == AutomatedC2Tier
                        ? CicDatalinkRole.AutomatedC2
                        : CicDatalinkRole.TrackRelay;
                return new CicDatalinkDecision(baseTier, intactRole, canSend: true);
            }

            if (delaySeconds >= 12 || baseTier <= TrackRelayTier)
                return new CicDatalinkDecision(
                    Math.Min(baseTier, ReceiveOnlyTier),
                    CicDatalinkRole.ReceiveOnly,
                    canSend: false);

            int degraded = baseTier - 1;
            CicDatalinkRole role = degraded >= AutomatedC2Tier
                ? CicDatalinkRole.AutomatedC2
                : CicDatalinkRole.TrackRelay;
            return new CicDatalinkDecision(degraded, role, canSend: true);
        }
    }
}
