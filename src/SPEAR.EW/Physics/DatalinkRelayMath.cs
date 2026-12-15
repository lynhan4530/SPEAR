#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public enum EwRelayTier { None = 0, TierC_HeloOrFighter = 1, TierB_SurfaceShip = 2, TierA_DedicatedAirGateway = 3 }
    public enum RelayReason { None, Oth, AntiJam }
    public enum MapRelayOverlayMode { Off, SelectedOnly, AntiJamOnly }

    internal static class DatalinkRelayMath
    {
        public static int GetMaxConcurrentLinks(EwRelayTier tier) => tier switch
        {
            EwRelayTier.TierA_DedicatedAirGateway => 10,
            EwRelayTier.TierB_SurfaceShip => 6,
            EwRelayTier.TierC_HeloOrFighter => 3,
            _ => 0
        };

        public static float GetTierBias(EwRelayTier tier) => tier switch
        {
            EwRelayTier.TierA_DedicatedAirGateway => -.25f,
            EwRelayTier.TierB_SurfaceShip => -.10f,
            _ => 0f
        };

        public static float ComputeCandidateScore(float worstHopLoad, EwRelayTier tier, float totalDistNm)
            => worstHopLoad + GetTierBias(tier) + .0005f * totalDistNm;

        public static bool IsCoBandSelfJammingBlocked(bool isActivelyJammingBand, EcmArchitecture jammerArch)
            => isActivelyJammingBand && jammerArch != EcmArchitecture.MultiBeamAESA;

        public static float ComputeRelayedMissileEffectiveLoad(float guiderToRelayLoad, float relayToMissileLoad)
            => Math.Max(guiderToRelayLoad * .5f, relayToMissileLoad);

        public static bool IsMissileEligibleForRelay(bool allowsLauncherGuidance, bool isPureRadioCommand,
            bool isActiveSeekerPitbull, bool isNonRfGuidance)
            => allowsLauncherGuidance && !isPureRadioCommand && !isActiveSeekerPitbull && !isNonRfGuidance;

        public static float ComputeRelievedC2Snapshot(float rawLoad, bool hasUnjammedRelayToNonIsolatedPeer,
            out bool networkIsolationRelieved)
        {
            networkIsolationRelieved = hasUnjammedRelayToNonIsolatedPeer && rawLoad >= C2AttackMath.SevereThreshold;
            return networkIsolationRelieved ? C2AttackMath.SevereThreshold - .05f : rawLoad;
        }

        // Power relative to the game's ESM floor. Convert at the native track boundary.
        public static float ComputeRelayEsmSignal(ReceiverTier receiverTier, float txPowerKw, float rangeNm,
            float lookThroughFactor, out float maxDetectRangeNm, out float idSpeedMult)
        {
            maxDetectRangeNm = idSpeedMult = 0;
            if (receiverTier == ReceiverTier.Analog || txPowerKw <= 0) return 0;
            bool wide = receiverTier == ReceiverTier.Wideband;
            idSpeedMult = wide ? 1f : .5f;
            maxDetectRangeNm = (wide ? 68f : 28f) * (float)Math.Sqrt(Math.Clamp(txPowerKw, .15f, .6f) / .25f)
                * Math.Max(.15f, lookThroughFactor);
            if (rangeNm > maxDetectRangeNm) return 0;
            float ratio = maxDetectRangeNm / Math.Max(.01f, rangeNm);
            return ratio * ratio;
        }
    }
}
