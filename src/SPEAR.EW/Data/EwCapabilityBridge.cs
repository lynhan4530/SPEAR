#nullable disable
using System;
using System.Collections.Generic;

namespace DynamicEwMod.Data
{
    // Main-thread registrations survive an INI reload. Game types stay out of this contract.
    public static class EwCapabilityBridge
    {
        private static readonly Dictionary<string, (EcmEwProfile Profile, bool Override)> Ecms = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, (ReceiverTier Tier, bool Override)> Receivers = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, AirframeEwProfile> Frames = new(StringComparer.OrdinalIgnoreCase);
        internal static Action Invalidate { get; set; }
        internal static Func<int, float> Load { get; set; }
        internal static Func<int, AirborneEaMode> Mode { get; set; }
        internal static Func<int, AirborneEaMode, bool> SetMode { get; set; }

        public static bool RegisterEcmProfile(string systemName, EcmEwProfile profile, bool allowOverride = false)
        {
            if (!EwTableDatabase.RegisterExternalEcm(systemName, profile, allowOverride)) return false;
            Ecms[systemName] = (profile, allowOverride);
            Invalidate?.Invoke();
            return true;
        }

        public static bool RegisterEsmReceiverTier(string systemName, string tierName, bool allowOverride = false)
        {
            if (!EwExternalProfileParser.TryEnum(tierName, out ReceiverTier tier) ||
                !EwTableDatabase.RegisterExternalReceiver(systemName, tier, allowOverride)) return false;
            Receivers[EwTableDatabase.ReceiverKey(systemName)] = (tier, allowOverride);
            Invalidate?.Invoke();
            return true;
        }

        public static void RegisterAirframeProfile(string platformName, AirframeEwProfile profile)
        {
            if (string.IsNullOrWhiteSpace(platformName)) return;
            Frames[platformName] = profile;
            EwTableDatabase.RegisterExternalAirframe(platformName, profile);
            Invalidate?.Invoke();
        }

        internal static void Reapply()
        {
            foreach (var p in Ecms) EwTableDatabase.RegisterExternalEcm(p.Key, p.Value.Profile, p.Value.Override);
            foreach (var p in Receivers) EwTableDatabase.RegisterExternalReceiver(p.Key, p.Value.Tier, p.Value.Override);
            foreach (var p in Frames) EwTableDatabase.RegisterExternalAirframe(p.Key, p.Value);
        }

        public static bool TryGetEcmProfile(string systemName, out EcmEwProfile profile)
        {
            if (EwTableDatabase.TryGetRawEcmProfile(systemName, out profile)) return true;
            if (!EwTableDatabase.IsKnownC2AttackPlatformName(systemName)) return false;
            profile = EwTableDatabase.GetEcmProfile(systemName, false);
            return true;
        }

        public static bool HasC2AttackCapability(string systemName, string platformName = null) =>
            (TryGetEcmProfile(systemName, out var p) && p.IsC2AttackCapable) ||
            (EwTableDatabase.TryGetAirframeProfile(platformName, out var a)
                ? (a.Capabilities & EcmCapabilities.C2Attack) != 0
                : EwTableDatabase.IsKnownC2AttackPlatformName(platformName));

        public static float GetUnitC2DisruptionLoad(int unitUniqueId) => Load?.Invoke(unitUniqueId) ?? 0f;
        public static AirborneEaMode GetUnitEaMode(int unitUniqueId) => Mode?.Invoke(unitUniqueId) ?? AirborneEaMode.RadarEa;
        public static bool SetUnitEaMode(int unitUniqueId, AirborneEaMode mode) => SetMode?.Invoke(unitUniqueId, mode) ?? false;
    }
}
