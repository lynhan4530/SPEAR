using System;

namespace SPEAR.Core
{
    public enum AirOpsDeckClosureReason
    {
        None = 0,
        LaunchesDisabled = 1,
        DisabledByMission = 2,
        AirOpsDisallowed = 3,
        DeckUnavailable = 4,
        SeaStateRed = 5,
        SustainedList = 6,
        ActiveDeckFire = 7,
        UnachievableWod = 8,
        LiveLowWod = 9,
        LiveCrosswind = 10,
        LiveTailwind = 11,
        AmberHeavyCap = 12,
        InsufficientStovlRun = 13
    }

    public enum AirOpsDeckKind
    {
        Unknown = 0,
        LandAirbase = 1,
        Catobar = 2,
        Stobar = 3,
        Stovl = 4,
        HeloOnly = 5
    }

    public enum AirOpsSeaStateTier
    {
        Green = 0,
        Amber = 1,
        Red = 2
    }

    public enum AirOpsRecoveryCase
    {
        CaseI = 1,
        CaseII = 2,
        CaseIII = 3
    }

    [Flags]
    public enum AirOpsDeckClosureFlags
    {
        None = 0,
        LaunchesDisabled = 1 << 0,
        DisabledByMission = 1 << 1,
        AirOpsDisallowed = 1 << 2,
        DeckUnavailable = 1 << 3,
        SeaStateRed = 1 << 4,
        SustainedList = 1 << 5,
        ActiveDeckFire = 1 << 6,
        UnachievableWod = 1 << 7,
        LiveLowWod = 1 << 8,
        LiveCrosswind = 1 << 9,
        LiveTailwind = 1 << 10,
        AmberHeavyCap = 1 << 11,
        InsufficientStovlRun = 1 << 12
    }

    /// <summary>
    /// Immutable summary describing whether a flight deck can currently plan and release aircraft.
    /// Separates structural/achievable availability (used by ATO planners and createLaunchTask)
    /// from live wind-over-deck release clearance (used by takeoff states, holding patterns, and UI).
    /// </summary>
    public readonly struct AirOpsDeckGateSnapshot
    {
        public readonly bool CanLaunchFixedWing;
        public readonly bool CanLaunchHelicopter;
        public readonly bool CanLaunchHeavyStrike;
        public readonly float EstimatedDeckCycleDelaySec;
        public readonly AirOpsDeckClosureReason ClosureReason;

        public readonly AirOpsDeckKind DeckKind;
        public readonly AirOpsSeaStateTier SeaStateTier;
        public readonly AirOpsRecoveryCase RecoveryCase;
        public readonly AirOpsDeckClosureFlags ClosureFlags;
        public readonly bool IsLiveLaunchWodGreen;
        public readonly bool IsLiveRecoveryWodGreen;
        public readonly bool IsWindTurnRequired;
        public readonly float BowWodKt;
        public readonly float BowCrosswindKt;
        public readonly float AxialRecoveryWodKt;
        public readonly float AxialRecoveryCrosswindKt;
        public readonly int EffectiveMaxSeaState;
        public readonly float SustainedListDeg;
        public readonly bool HasBlockingFire;
        public readonly float CadenceMultiplier;

        public bool IsOpen => CanLaunchFixedWing || CanLaunchHelicopter;

        public AirOpsDeckGateSnapshot(
            bool canLaunchFixedWing,
            bool canLaunchHelicopter,
            bool canLaunchHeavyStrike,
            float estimatedDeckCycleDelaySec,
            AirOpsDeckClosureReason closureReason)
            : this(
                canLaunchFixedWing,
                canLaunchHelicopter,
                canLaunchHeavyStrike,
                estimatedDeckCycleDelaySec,
                closureReason,
                AirOpsDeckKind.Unknown,
                AirOpsSeaStateTier.Green,
                AirOpsRecoveryCase.CaseI,
                ReasonToFlag(closureReason),
                isLiveLaunchWodGreen: canLaunchFixedWing || canLaunchHelicopter,
                isLiveRecoveryWodGreen: canLaunchFixedWing || canLaunchHelicopter,
                isWindTurnRequired: false,
                bowWodKt: 0f,
                bowCrosswindKt: 0f,
                axialRecoveryWodKt: 0f,
                axialRecoveryCrosswindKt: 0f,
                effectiveMaxSeaState: 12,
                sustainedListDeg: 0f,
                hasBlockingFire: false,
                cadenceMultiplier: 1f)
        {
        }

        public AirOpsDeckGateSnapshot(
            bool canLaunchFixedWing,
            bool canLaunchHelicopter,
            bool canLaunchHeavyStrike,
            float estimatedDeckCycleDelaySec,
            AirOpsDeckClosureReason closureReason,
            AirOpsDeckKind deckKind,
            AirOpsSeaStateTier seaStateTier,
            AirOpsRecoveryCase recoveryCase,
            AirOpsDeckClosureFlags closureFlags,
            bool isLiveLaunchWodGreen,
            bool isLiveRecoveryWodGreen,
            bool isWindTurnRequired,
            float bowWodKt,
            float bowCrosswindKt,
            float axialRecoveryWodKt,
            float axialRecoveryCrosswindKt,
            int effectiveMaxSeaState,
            float sustainedListDeg,
            bool hasBlockingFire,
            float cadenceMultiplier)
        {
            CanLaunchFixedWing = canLaunchFixedWing;
            CanLaunchHelicopter = canLaunchHelicopter;
            CanLaunchHeavyStrike = canLaunchHeavyStrike;
            EstimatedDeckCycleDelaySec = SanitizeNonNegative(estimatedDeckCycleDelaySec);
            ClosureReason = closureReason;
            DeckKind = deckKind;
            SeaStateTier = seaStateTier;
            RecoveryCase = recoveryCase;
            ClosureFlags = closureFlags;
            IsLiveLaunchWodGreen = isLiveLaunchWodGreen;
            IsLiveRecoveryWodGreen = isLiveRecoveryWodGreen;
            IsWindTurnRequired = isWindTurnRequired;
            BowWodKt = SanitizeFinite(bowWodKt);
            BowCrosswindKt = SanitizeFinite(bowCrosswindKt);
            AxialRecoveryWodKt = SanitizeFinite(axialRecoveryWodKt);
            AxialRecoveryCrosswindKt = SanitizeFinite(axialRecoveryCrosswindKt);
            EffectiveMaxSeaState = Math.Clamp(effectiveMaxSeaState, 0, 12);
            SustainedListDeg = SanitizeFinite(sustainedListDeg);
            HasBlockingFire = hasBlockingFire;
            CadenceMultiplier = float.IsFinite(cadenceMultiplier) && cadenceMultiplier > 0f ? cadenceMultiplier : 1f;
        }

        public static AirOpsDeckGateSnapshot Open(float estimatedDeckCycleDelaySec = 0f) =>
            new AirOpsDeckGateSnapshot(
                canLaunchFixedWing: true,
                canLaunchHelicopter: true,
                canLaunchHeavyStrike: true,
                estimatedDeckCycleDelaySec: estimatedDeckCycleDelaySec,
                closureReason: AirOpsDeckClosureReason.None);

        public static AirOpsDeckGateSnapshot Closed(
            AirOpsDeckClosureReason reason,
            float estimatedDeckCycleDelaySec = 0f) =>
            new AirOpsDeckGateSnapshot(
                canLaunchFixedWing: false,
                canLaunchHelicopter: false,
                canLaunchHeavyStrike: false,
                estimatedDeckCycleDelaySec: estimatedDeckCycleDelaySec,
                closureReason: reason);

        public static AirOpsDeckClosureReason PrimaryReasonFromFlags(AirOpsDeckClosureFlags flags)
        {
            if (flags == AirOpsDeckClosureFlags.None) return AirOpsDeckClosureReason.None;
            if ((flags & AirOpsDeckClosureFlags.DeckUnavailable) != 0) return AirOpsDeckClosureReason.DeckUnavailable;
            if ((flags & AirOpsDeckClosureFlags.DisabledByMission) != 0) return AirOpsDeckClosureReason.DisabledByMission;
            if ((flags & AirOpsDeckClosureFlags.LaunchesDisabled) != 0) return AirOpsDeckClosureReason.LaunchesDisabled;
            if ((flags & AirOpsDeckClosureFlags.AirOpsDisallowed) != 0) return AirOpsDeckClosureReason.AirOpsDisallowed;
            if ((flags & AirOpsDeckClosureFlags.ActiveDeckFire) != 0) return AirOpsDeckClosureReason.ActiveDeckFire;
            if ((flags & AirOpsDeckClosureFlags.SustainedList) != 0) return AirOpsDeckClosureReason.SustainedList;
            if ((flags & AirOpsDeckClosureFlags.SeaStateRed) != 0) return AirOpsDeckClosureReason.SeaStateRed;
            if ((flags & AirOpsDeckClosureFlags.UnachievableWod) != 0) return AirOpsDeckClosureReason.UnachievableWod;
            if ((flags & AirOpsDeckClosureFlags.InsufficientStovlRun) != 0) return AirOpsDeckClosureReason.InsufficientStovlRun;
            if ((flags & AirOpsDeckClosureFlags.AmberHeavyCap) != 0) return AirOpsDeckClosureReason.AmberHeavyCap;
            if ((flags & AirOpsDeckClosureFlags.LiveTailwind) != 0) return AirOpsDeckClosureReason.LiveTailwind;
            if ((flags & AirOpsDeckClosureFlags.LiveCrosswind) != 0) return AirOpsDeckClosureReason.LiveCrosswind;
            if ((flags & AirOpsDeckClosureFlags.LiveLowWod) != 0) return AirOpsDeckClosureReason.LiveLowWod;
            return AirOpsDeckClosureReason.None;
        }

        private static AirOpsDeckClosureFlags ReasonToFlag(AirOpsDeckClosureReason reason)
        {
            return reason switch
            {
                AirOpsDeckClosureReason.LaunchesDisabled => AirOpsDeckClosureFlags.LaunchesDisabled,
                AirOpsDeckClosureReason.DisabledByMission => AirOpsDeckClosureFlags.DisabledByMission,
                AirOpsDeckClosureReason.AirOpsDisallowed => AirOpsDeckClosureFlags.AirOpsDisallowed,
                AirOpsDeckClosureReason.DeckUnavailable => AirOpsDeckClosureFlags.DeckUnavailable,
                AirOpsDeckClosureReason.SeaStateRed => AirOpsDeckClosureFlags.SeaStateRed,
                AirOpsDeckClosureReason.SustainedList => AirOpsDeckClosureFlags.SustainedList,
                AirOpsDeckClosureReason.ActiveDeckFire => AirOpsDeckClosureFlags.ActiveDeckFire,
                AirOpsDeckClosureReason.UnachievableWod => AirOpsDeckClosureFlags.UnachievableWod,
                AirOpsDeckClosureReason.InsufficientStovlRun => AirOpsDeckClosureFlags.InsufficientStovlRun,
                AirOpsDeckClosureReason.LiveLowWod => AirOpsDeckClosureFlags.LiveLowWod,
                AirOpsDeckClosureReason.LiveCrosswind => AirOpsDeckClosureFlags.LiveCrosswind,
                AirOpsDeckClosureReason.LiveTailwind => AirOpsDeckClosureFlags.LiveTailwind,
                AirOpsDeckClosureReason.AmberHeavyCap => AirOpsDeckClosureFlags.AmberHeavyCap,
                _ => AirOpsDeckClosureFlags.None
            };
        }

        private static float SanitizeFinite(float value) => float.IsFinite(value) ? value : 0f;

        private static float SanitizeNonNegative(float value) => float.IsFinite(value) && value > 0f ? value : 0f;
    }
}
