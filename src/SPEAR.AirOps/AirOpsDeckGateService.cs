#nullable disable
using SeaPower;
using SPEAR.Core;

namespace SPEAR.AirOps
{
    /// <summary>
    /// Evaluates AirOpsDeckGateSnapshot from native FlightDeck flags.
    /// Future wind, sea-state, list, fire, and cyclic-tempo gates plug in here.
    /// </summary>
    internal static class AirOpsDeckGateService
    {
        internal static AirOpsDeckGateSnapshot Evaluate(FlightDeck deck)
        {
            if (deck == null)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.DeckUnavailable);
            if (deck.DisabledByMission)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.DisabledByMission);
            if (deck.LaunchesDisabled)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.LaunchesDisabled);
            if (!deck.AirOpsAllowed)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.AirOpsDisallowed);

            float cycleDelay = deck._spawnInterval > 0f ? deck._spawnInterval : 0f;
            return AirOpsDeckGateSnapshot.Open(cycleDelay);
        }
    }
}
