#nullable disable
using System;
using System.Collections.Generic;

namespace DynamicEwMod.Data
{
    // Main-thread registrations survive an INI reload. Game types stay out of this contract.
    public static class EwCapabilityBridge
    {
        private static readonly Dictionary<string, (EwTableDatabase.RadarTableEntry Entry, bool Override)> Radars = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, (EcmEwProfile Profile, bool Override)> Ecms = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, (ReceiverTier Tier, bool Override)> Receivers = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, AirframeEwProfile> Frames = new(StringComparer.OrdinalIgnoreCase);
        internal static Action Invalidate { get; set; }
        internal static Func<int, float> Load { get; set; }
        internal static Func<int, AirborneEaMode> Mode { get; set; }
        internal static Func<int, AirborneEaMode, bool> SetMode { get; set; }

        public static bool RegisterRadarProfile(string systemName, RadarEccmTier tier, bool? is3D = null,
            float verticalBeamWidthDeg = 0f, float jamResistanceFloor = 0f, bool allowOverride = false)
        {
            if (string.IsNullOrWhiteSpace(systemName) || !Enum.IsDefined(typeof(RadarEccmTier), tier)) return false;
            string trimmed = systemName.Trim();
            bool resolved3D = is3D ?? (tier >= RadarEccmTier.PESA);
            float resolvedVbw = verticalBeamWidthDeg > 0f && !float.IsNaN(verticalBeamWidthDeg) && !float.IsInfinity(verticalBeamWidthDeg)
                ? Math.Clamp(verticalBeamWidthDeg, 0.5f, 90f)
                : EwTableDatabase.DefaultRadarVerticalBeamWidth(tier, resolved3D);
            float resolvedJr = float.IsNaN(jamResistanceFloor) || float.IsInfinity(jamResistanceFloor)
                ? 0f
                : Math.Clamp(jamResistanceFloor, 0f, 0.95f);
            var entry = new EwTableDatabase.RadarTableEntry(tier, string.Empty, resolvedJr, resolved3D, resolvedVbw);
            if (!EwTableDatabase.RegisterExternalRadar(trimmed, entry, allowOverride)) return false;
            Radars[trimmed] = (entry, allowOverride);
            Invalidate?.Invoke();
            return true;
        }

        public static bool TryGetRadarEccmTier(string systemName, out RadarEccmTier tier)
        {
            if (EwTableDatabase.TryGetRawRadarEntry(systemName, out var entry))
            {
                tier = entry.Tier;
                return true;
            }
            tier = default;
            return false;
        }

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
            foreach (var p in Radars) EwTableDatabase.RegisterExternalRadar(p.Key, p.Value.Entry, p.Value.Override);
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
