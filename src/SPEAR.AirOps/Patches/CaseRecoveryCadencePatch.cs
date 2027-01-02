#nullable disable
using System;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Enforces Case I / II / III sortie launch intervals and recovery touchdown spacing
    /// scaled inversely by FlightDeckTimingsMode and CrewAdapter skill tier, without
    /// mutating vanilla save-serialized _spawnInterval, _launchDelay, or _landingInterval fields.
    /// Invoked from DeckGateEnforcementPatch's single Harmony hooks so __state stays deterministic.
    /// </summary>
    internal static class CaseRecoveryCadencePatch
    {
        internal static AirOpsCadenceEnvelope GetActiveCadence(FlightDeck deck, bool isHelo, AirOpsSeaStateTier seaStateTier)
        {
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            AirOpsDeckGateService.ReadEnvironment(out _, out _, out _, out AirOpsRecoveryCase recCase);
            CrewSkillTier crewTier = CrewAdapter.GetSkillTier(deck?._baseObject);
            float timingsMult = AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier();

            // When evaluating a helo on a mixed deck, use HeloOnly recovery table without mutating deck profile.
            if (isHelo && profile.DeckKind != AirOpsDeckKind.HeloOnly && profile.DeckKind != AirOpsDeckKind.LandAirbase)
            {
                var heloProfile = new AirOpsDeckProfile(
                    AirOpsDeckKind.HeloOnly,
                    0f,
                    profile.IsSmallMixedDeck,
                    0,
                    false,
                    profile.DisplacementTons);
                return AirOpsWodAndWeatherMath.ComputeCaseCadence(in heloProfile, recCase, seaStateTier, crewTier, timingsMult);
            }

            return AirOpsWodAndWeatherMath.ComputeCaseCadence(in profile, recCase, seaStateTier, crewTier, timingsMult);
        }

        internal static bool CanReleaseLaunch(FlightDeck deck, ObjectBase vehicle, out bool allowPairedStaggered)
        {
            allowPairedStaggered = true;
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            bool isHelo = vehicle is Helicopter;
            AirOpsSeaStateTier ssTier = ResolveVehicleSeaStateTier(deck, vehicle, isHelo);
            AirOpsCadenceEnvelope cadence = GetActiveCadence(deck, isHelo, ssTier);
            allowPairedStaggered = cadence.AllowPairedStaggeredLaunch;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            if (entry == null)
                return true;

            entry.LastCadenceLaunchSec = cadence.LaunchIntervalSec;
            entry.LastCadenceRecoverySec = cadence.RecoverySpacingSec;

            double now = GameTime.missionElapsedTime;
            if (now < entry.LastLaunchReleaseTime)
                entry.LastLaunchReleaseTime = -1000.0;

            return (now - entry.LastLaunchReleaseTime) >= (double)cadence.LaunchIntervalSec;
        }

        internal static bool CanReleaseRecovery(FlightDeck deck, ObjectBase vehicle)
        {
            if (!AirOpsPlugin.IsActive || !AirOpsPlugin.EnableDeckPhysicsGates || deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            bool isHelo = vehicle is Helicopter;
            AirOpsSeaStateTier ssTier = ResolveVehicleSeaStateTier(deck, vehicle, isHelo);
            AirOpsCadenceEnvelope cadence = GetActiveCadence(deck, isHelo, ssTier);

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            if (entry == null)
                return true;

            entry.LastCadenceLaunchSec = cadence.LaunchIntervalSec;
            entry.LastCadenceRecoverySec = cadence.RecoverySpacingSec;

            double now = GameTime.missionElapsedTime;
            if (now < entry.LastRecoveryReleaseTime)
                entry.LastRecoveryReleaseTime = -1000.0;

            return (now - entry.LastRecoveryReleaseTime) >= (double)cadence.RecoverySpacingSec;
        }

        internal static void RecordLaunchRelease(FlightDeck deck, LaunchPoint lp)
        {
            if (deck?._baseObject == null)
                return;
            if (AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry))
            {
                entry.LastLaunchReleaseTime = GameTime.missionElapsedTime;
                entry.LastLaunchPointIndex = AirOpsDeckGateService.FindLaunchPointIndex(deck, lp);
            }
        }

        internal static void RecordRecoveryRelease(FlightDeck deck)
        {
            if (deck?._baseObject == null)
                return;
            if (AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry))
                entry.LastRecoveryReleaseTime = GameTime.missionElapsedTime;
        }

        private static AirOpsSeaStateTier ResolveVehicleSeaStateTier(FlightDeck deck, ObjectBase vehicle, bool isHelo)
        {
            if (!AirOpsPlugin.EnableSeaStateAndRastLimits)
                return AirOpsSeaStateTier.Green;

            AirOpsDeckGateService.ReadEnvironment(out int seaState, out _, out _, out _);
            AirOpsDeckProfile profile = AirOpsDeckGateService.GetDeckProfile(deck);
            AirOpsRastSystemKind shipRast = isHelo ? AirOpsDeckGateService.GetShipRastSystem(deck, out _) : AirOpsRastSystemKind.None;
            bool heloRastOk = isHelo && vehicle is Helicopter h &&
                              AirOpsDeckGateService.IsHeloRastCompatible(deck, h._obp?._objectIniName, h._hp?._assistedLandingSeaStates, out _);
            int iniMax = isHelo && vehicle is Helicopter hh && hh._hp != null
                ? Math.Min(deck._maxLandingSeaState, hh._hp._maxLandingSeaState)
                : deck._maxLandingSeaState;

            AirOpsSeaStateResult res = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, isHelo, seaState,
                iniMax, deck._recoveryAssistMaxLandingSeaState,
                shipRast, heloRastOk, CrewAdapter.GetSkillTier(deck._baseObject));
            return res.Tier;
        }
    }
}
