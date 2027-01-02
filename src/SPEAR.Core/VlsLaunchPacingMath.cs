using System;

namespace SPEAR.Core
{
    public enum VlsCadenceClass : byte
    {
        None = 0,
        ModernVls = 1,
        RotaryDrum = 2
    }

    public enum VlsFarmZone : byte
    {
        Forward = 0,
        Aft = 1
    }

    public readonly struct VlsLauncherSpec
    {
        public readonly bool IsSurfaceVessel;
        public readonly bool IsMissileLauncher;
        public readonly bool IsMountRotatable;
        public readonly bool AreContainersRotatable;
        public readonly string? ModuleName;
        public readonly string? SystemName;
        public readonly int ContainerCount;
        public readonly float LocalZ;
        public readonly bool IsVerticallyOriented;
        public readonly int AuthoredFireRatePerMinute;
        public readonly float AuthoredSharedLaunchIntervalSec;
        public readonly string? FarmHint;

        public VlsLauncherSpec(
            bool isSurfaceVessel,
            bool isMissileLauncher,
            bool isMountRotatable,
            bool areContainersRotatable,
            string? moduleName,
            string? systemName,
            int containerCount,
            float localZ,
            bool isVerticallyOriented,
            int authoredFireRatePerMinute,
            float authoredSharedLaunchIntervalSec,
            string? farmHint = null)
        {
            IsSurfaceVessel = isSurfaceVessel;
            IsMissileLauncher = isMissileLauncher;
            IsMountRotatable = isMountRotatable;
            AreContainersRotatable = areContainersRotatable;
            ModuleName = moduleName;
            SystemName = systemName;
            ContainerCount = containerCount;
            LocalZ = localZ;
            IsVerticallyOriented = isVerticallyOriented;
            AuthoredFireRatePerMinute = authoredFireRatePerMinute;
            AuthoredSharedLaunchIntervalSec = authoredSharedLaunchIntervalSec;
            FarmHint = farmHint;
        }
    }

    public readonly struct VlsLauncherProfile
    {
        public static readonly VlsLauncherProfile None = default;

        public readonly VlsCadenceClass CadenceClass;
        public readonly VlsFarmZone FarmZone;
        public readonly double ShipIntervalSec;
        public readonly double FarmIntervalSec;
        public readonly int NormalizedFireRatePerMinute;

        public bool IsManaged => CadenceClass != VlsCadenceClass.None;

        public VlsLauncherProfile(
            VlsCadenceClass cadenceClass,
            VlsFarmZone farmZone,
            double shipIntervalSec,
            double farmIntervalSec,
            int normalizedFireRatePerMinute)
        {
            CadenceClass = cadenceClass;
            FarmZone = farmZone;
            ShipIntervalSec = shipIntervalSec;
            FarmIntervalSec = farmIntervalSec;
            NormalizedFireRatePerMinute = normalizedFireRatePerMinute;
        }
    }

    /// <summary>
    /// Pure, zero-GC VLS launch pacing classification and stopwatch evaluation.
    /// Enforces realistic ship-wide and per-farm VLS launch tempos across multi-name
    /// and multi-module launchers without renaming launcher system identifiers.
    /// </summary>
    public static class VlsLaunchPacingMath
    {
        /// <summary>Ship-wide modern VLS ripple interval across staggered modules/farms (50 rpm).</summary>
        public const double ModernShipIntervalSec = 1.2;

        /// <summary>Same-farm modern VLS interval across distinct modules in one well (40 rpm).</summary>
        public const double ModernSameFarmIntervalSec = 1.5;

        /// <summary>Single 8-cell hot-launch module shared-plenum minimum fire rate (30 rpm = 2.0 s).</summary>
        public const int ModernSingleModuleMinRpm = 30;

        /// <summary>Bundled multi-module VLS bank (16+ cells in one launcher) minimum fire rate (40 rpm = 1.5 s).</summary>
        public const int ModernMultiModuleMinRpm = 40;

        /// <summary>Minimum container count to treat a single launcher entry as bundling 2+ VLS modules.</summary>
        public const int ModernMultiModuleMinContainerCount = 16;

        /// <summary>Rotary cold-launch drum cycle per drum bank (S-300F Fort, SA-N-9 Kinzhal, H/AJK-03).</summary>
        public const double RotaryDrumFarmIntervalSec = 3.0;

        /// <summary>Ship-wide stagger floor when a vessel carries multiple separate rotary drum farms.</summary>
        public const double RotaryDrumShipIntervalSec = 1.5;

        /// <summary>Authored shared interval threshold at or above which heavy strike/ASBM VLS fire rate is never raised.</summary>
        public const float HeavyStrikeIntervalThresholdSec = 2.5f;

        private const float LocalZAmbiguityEpsilon = 1e-4f;
        private const double TimeComparisonEpsilonSec = 1e-9;

        public static VlsCadenceClass ClassifyCadence(in VlsLauncherSpec spec)
        {
            if (!spec.IsSurfaceVessel || !spec.IsMissileLauncher || spec.IsMountRotatable || spec.AreContainersRotatable)
                return VlsCadenceClass.None;

            string? sys = spec.SystemName;
            bool hasVlsModule = string.Equals(spec.ModuleName, "VLS", StringComparison.OrdinalIgnoreCase);

            if (!hasVlsModule)
            {
                if (!spec.IsVerticallyOriented || string.IsNullOrEmpty(sys))
                    return VlsCadenceClass.None;

                if (IsExcludedNonVlsBox(sys!))
                    return VlsCadenceClass.None;

                if (!ContainsKnownVlsToken(sys!))
                    return VlsCadenceClass.None;
            }

            if (!string.IsNullOrEmpty(sys) && IsRotaryDrumSystem(sys!))
                return VlsCadenceClass.RotaryDrum;

            return VlsCadenceClass.ModernVls;
        }

        public static VlsFarmZone ClassifyFarmZone(float localZ, string? farmHint = null)
        {
            if (IsFinite(localZ) && MathF.Abs(localZ) >= LocalZAmbiguityEpsilon)
                return localZ >= 0f ? VlsFarmZone.Forward : VlsFarmZone.Aft;

            if (!string.IsNullOrEmpty(farmHint))
            {
                if (ContainsIgnoreCase(farmHint!, "aft") ||
                    ContainsIgnoreCase(farmHint!, "rear") ||
                    ContainsIgnoreCase(farmHint!, "stern") ||
                    EndsWithIgnoreCase(farmHint!, "_r") ||
                    ContainsIgnoreCase(farmHint!, "_r_") ||
                    EndsWithIgnoreCase(farmHint!, "_2"))
                {
                    return VlsFarmZone.Aft;
                }

                if (ContainsIgnoreCase(farmHint!, "fwd") ||
                    ContainsIgnoreCase(farmHint!, "front") ||
                    ContainsIgnoreCase(farmHint!, "bow") ||
                    EndsWithIgnoreCase(farmHint!, "_f") ||
                    ContainsIgnoreCase(farmHint!, "_f_") ||
                    EndsWithIgnoreCase(farmHint!, "_1"))
                {
                    return VlsFarmZone.Forward;
                }
            }

            return VlsFarmZone.Forward;
        }

        public static VlsLauncherProfile ComputeProfile(in VlsLauncherSpec spec, bool shipHasMultipleFarms)
        {
            VlsCadenceClass cadence = ClassifyCadence(in spec);
            if (cadence == VlsCadenceClass.None)
                return VlsLauncherProfile.None;

            VlsFarmZone farm = ClassifyFarmZone(spec.LocalZ, spec.FarmHint);

            if (cadence == VlsCadenceClass.RotaryDrum)
            {
                double shipInterval = shipHasMultipleFarms ? RotaryDrumShipIntervalSec : RotaryDrumFarmIntervalSec;
                return new VlsLauncherProfile(
                    VlsCadenceClass.RotaryDrum,
                    farm,
                    shipInterval,
                    RotaryDrumFarmIntervalSec,
                    normalizedFireRatePerMinute: 0);
            }

            int normalizedRpm = 0;
            bool isHeavyStrike = IsFinite(spec.AuthoredSharedLaunchIntervalSec) &&
                                 spec.AuthoredSharedLaunchIntervalSec >= HeavyStrikeIntervalThresholdSec;
            if (!isHeavyStrike && spec.AuthoredFireRatePerMinute > 0)
            {
                int minRpm = spec.ContainerCount >= ModernMultiModuleMinContainerCount
                    ? ModernMultiModuleMinRpm
                    : ModernSingleModuleMinRpm;
                if (spec.AuthoredFireRatePerMinute < minRpm)
                    normalizedRpm = minRpm;
            }

            return new VlsLauncherProfile(
                VlsCadenceClass.ModernVls,
                farm,
                ModernShipIntervalSec,
                ModernSameFarmIntervalSec,
                normalizedRpm);
        }

        /// <summary>
        /// Evaluates whether an active VLS launcher must hold in SharedLaunchDelay.
        /// NaN/Infinity and mission-clock-reset safe (never deadlocks if clock moves backward).
        /// </summary>
        public static bool ShouldDelayLaunch(
            double now,
            double lastShipLaunchTime,
            double lastFarmLaunchTime,
            in VlsLauncherProfile profile)
        {
            if (!profile.IsManaged || !IsFinite(now))
                return false;

            if (profile.ShipIntervalSec > 0.0 &&
                IsFinite(lastShipLaunchTime) &&
                now >= lastShipLaunchTime &&
                (now - lastShipLaunchTime) + TimeComparisonEpsilonSec < profile.ShipIntervalSec)
            {
                return true;
            }

            if (profile.FarmIntervalSec > 0.0 &&
                IsFinite(lastFarmLaunchTime) &&
                now >= lastFarmLaunchTime &&
                (now - lastFarmLaunchTime) + TimeComparisonEpsilonSec < profile.FarmIntervalSec)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Computes the earliest mission timestamp at which a managed VLS launcher can fire next,
        /// considering its own fire-rate timer, the ship-wide stopwatch, and its farm stopwatch.
        /// Used to stagger multi-module/multi-farm VLS selection without starving idle farms.
        /// </summary>
        public static double ComputeEarliestReadyTime(
            double now,
            double lastLauncherLaunchTime,
            int fireRatePerMinute,
            double lastShipLaunchTime,
            double lastFarmLaunchTime,
            in VlsLauncherProfile profile)
        {
            if (!IsFinite(now))
                return 0.0;

            double ready = now;

            if (fireRatePerMinute > 0 && IsFinite(lastLauncherLaunchTime) && now >= lastLauncherLaunchTime)
            {
                double launcherReady = lastLauncherLaunchTime + 60.0 / fireRatePerMinute;
                if (launcherReady > ready)
                    ready = launcherReady;
            }

            if (!profile.IsManaged)
                return ready;

            if (profile.ShipIntervalSec > 0.0 && IsFinite(lastShipLaunchTime) && now >= lastShipLaunchTime)
            {
                double shipReady = lastShipLaunchTime + profile.ShipIntervalSec;
                if (shipReady > ready)
                    ready = shipReady;
            }

            if (profile.FarmIntervalSec > 0.0 && IsFinite(lastFarmLaunchTime) && now >= lastFarmLaunchTime)
            {
                double farmReady = lastFarmLaunchTime + profile.FarmIntervalSec;
                if (farmReady > ready)
                    ready = farmReady;
            }

            return ready;
        }

        private static bool IsRotaryDrumSystem(string systemName)
        {
            return ContainsIgnoreCase(systemName, "sa-n-6") ||
                   ContainsIgnoreCase(systemName, "san6") ||
                   ContainsIgnoreCase(systemName, "s-300f") ||
                   ContainsIgnoreCase(systemName, "s300f") ||
                   ContainsIgnoreCase(systemName, "b-203") ||
                   ContainsIgnoreCase(systemName, "b-204") ||
                   ContainsIgnoreCase(systemName, "sa-n-9") ||
                   ContainsIgnoreCase(systemName, "san9") ||
                   ContainsIgnoreCase(systemName, "3s95") ||
                   ContainsIgnoreCase(systemName, "kinzhal") ||
                   ContainsIgnoreCase(systemName, "ajk-03") ||
                   ContainsIgnoreCase(systemName, "ajk03") ||
                   ContainsIgnoreCase(systemName, "akj-03");
        }

        private static bool IsExcludedNonVlsBox(string systemName)
        {
            return ContainsIgnoreCase(systemName, "mk141") ||
                   ContainsIgnoreCase(systemName, "ss-n-3") ||
                   ContainsIgnoreCase(systemName, "ss-n-12") ||
                   ContainsIgnoreCase(systemName, "ss-n-19") ||
                   ContainsIgnoreCase(systemName, "nsm") ||
                   ContainsIgnoreCase(systemName, "yj-83") ||
                   ContainsIgnoreCase(systemName, "yj-62") ||
                   ContainsIgnoreCase(systemName, "kt-184") ||
                   ContainsIgnoreCase(systemName, "c_802") ||
                   ContainsIgnoreCase(systemName, "harpoon") ||
                   ContainsIgnoreCase(systemName, "exocet");
        }

        private static bool ContainsKnownVlsToken(string systemName)
        {
            return ContainsIgnoreCase(systemName, "vls") ||
                   ContainsIgnoreCase(systemName, "mk41") ||
                   ContainsIgnoreCase(systemName, "mk48") ||
                   ContainsIgnoreCase(systemName, "mk56") ||
                   ContainsIgnoreCase(systemName, "mk57") ||
                   ContainsIgnoreCase(systemName, "sylver") ||
                   ContainsIgnoreCase(systemName, "ht-1") ||
                   ContainsIgnoreCase(systemName, "gjb5860") ||
                   ContainsIgnoreCase(systemName, "ajk-03") ||
                   ContainsIgnoreCase(systemName, "ajk-16") ||
                   ContainsIgnoreCase(systemName, "akj-16") ||
                   ContainsIgnoreCase(systemName, "sa-n-6") ||
                   ContainsIgnoreCase(systemName, "sa-n-9") ||
                   ContainsIgnoreCase(systemName, "s300f") ||
                   ContainsIgnoreCase(systemName, "s-300f") ||
                   ContainsIgnoreCase(systemName, "b-203") ||
                   ContainsIgnoreCase(systemName, "b-204") ||
                   ContainsIgnoreCase(systemName, "3s95") ||
                   ContainsIgnoreCase(systemName, "3s14") ||
                   ContainsIgnoreCase(systemName, "3s90m") ||
                   ContainsIgnoreCase(systemName, "uksk") ||
                   ContainsIgnoreCase(systemName, "redut") ||
                   ContainsIgnoreCase(systemName, "kvls") ||
                   ContainsIgnoreCase(systemName, "exls") ||
                   ContainsIgnoreCase(systemName, "lmvls");
        }

        private static bool ContainsIgnoreCase(string haystack, string needle) =>
            haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

        private static bool EndsWithIgnoreCase(string haystack, string suffix) =>
            haystack.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
