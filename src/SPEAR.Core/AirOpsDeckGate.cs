namespace SPEAR.Core
{
    public enum AirOpsDeckClosureReason
    {
        None = 0,
        LaunchesDisabled = 1,
        DisabledByMission = 2,
        AirOpsDisallowed = 3,
        DeckUnavailable = 4
    }

    /// <summary>
    /// Forward seam describing whether a flight deck can currently launch aircraft.
    /// Populated from vanilla deck flags today and extended later by wind, sea-state,
    /// ship-list, and cyclic deck-tempo evaluators without changing ATO planners.
    /// </summary>
    public readonly struct AirOpsDeckGateSnapshot
    {
        public readonly bool CanLaunchFixedWing;
        public readonly bool CanLaunchHelicopter;
        public readonly bool CanLaunchHeavyStrike;
        public readonly float EstimatedDeckCycleDelaySec;
        public readonly AirOpsDeckClosureReason ClosureReason;

        public bool IsOpen => CanLaunchFixedWing || CanLaunchHelicopter;

        public AirOpsDeckGateSnapshot(
            bool canLaunchFixedWing,
            bool canLaunchHelicopter,
            bool canLaunchHeavyStrike,
            float estimatedDeckCycleDelaySec,
            AirOpsDeckClosureReason closureReason)
        {
            CanLaunchFixedWing = canLaunchFixedWing;
            CanLaunchHelicopter = canLaunchHelicopter;
            CanLaunchHeavyStrike = canLaunchHeavyStrike;
            EstimatedDeckCycleDelaySec =
                float.IsNaN(estimatedDeckCycleDelaySec) || float.IsInfinity(estimatedDeckCycleDelaySec) || estimatedDeckCycleDelaySec < 0f
                    ? 0f
                    : estimatedDeckCycleDelaySec;
            ClosureReason = closureReason;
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
    }
}
