#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Fixes vanilla's shared mutable LaunchTaskParameters bug in AirStrikeStates.Launch
    /// by cloning LaunchTaskParameters per task, and groups dynamic AI strike aircraft into
    /// 2-ship sections (&lt;= 2 launch points) or 4-ship divisions (&gt;= 4 identical ready &amp; &gt; 2 launch points).
    /// Escorts remain strictly outside the bomber Vic.
    /// </summary>
    [HarmonyPatch]
    internal static class MultiShipLaunchPatch
    {
        private static readonly AccessTools.FieldRef<AirStrikeStates.Launch, AirStrike> RefLaunchAirStrike =
            CreateFieldRef<AirStrikeStates.Launch, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AssembleAndDepart, AirStrike> RefAssembleAirStrike =
            CreateFieldRef<AssembleAndDepart, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AssembleAndDepart, double> RefAssembleUpdateTime =
            CreateFieldRef<AssembleAndDepart, double>("_updateTime");

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        /// <summary>
        /// Multi-ship Vic wingmen launched via _launchCount &gt; 1 hold a persistent relative
        /// follow-Lead waypoint (GetNumberOfWaypoints() &gt;= 1). Vanilla AssembleAndDepart.onUpdate()
        /// waits for EVERY attack aircraft to reach 0 waypoints, causing multi-ship strikes to orbit
        /// forever. Only wait on non-wingman leads (or wingmen whose leader is not in _attackAircraft).
        /// </summary>
        [HarmonyPatch(typeof(AssembleAndDepart), nameof(AssembleAndDepart.onUpdate))]
        [HarmonyPrefix]
        private static bool AssembleAndDepartOnUpdatePrefix(AssembleAndDepart __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssembleAirStrike == null || RefAssembleUpdateTime == null)
                return true;

            AirStrike strike = RefAssembleAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == Globals._playerTaskforce || AirOpsRuntimeState.IsScriptedStrike(strike))
                return true;

            double now = GameTime.missionElapsedTime;
            if (now < RefAssembleUpdateTime(__instance))
                return false;
            RefAssembleUpdateTime(__instance) = now + 30.0;

            if (strike._participatingAirBases == null || strike._participatingAirBases.Count == 0)
            {
                if (strike._attackAircraft != null)
                {
                    for (int i = 0; i < strike._attackAircraft.Count; i++)
                    {
                        if (strike._attackAircraft[i] != null)
                            strike._attackAircraft[i]._weaponStatus = ObjectBase.WeaponStatus.Free;
                    }
                }
                strike.Finish();
                return false;
            }

            if (strike._attackAircraftToLaunch > 0 || strike._escortFightersToLaunch > 0)
                return false;

            if (strike._attackAircraft == null || strike._attackAircraft.Count == 0)
            {
                strike.Finish();
                return false;
            }

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase ac = strike._attackAircraft[i];
                if (ac == null || ac.IsDestroyed)
                    continue;

                // Skip Vic wingmen following a leader that is also part of this strike's attack group.
                ObjectBase vicLeader = ac.IsFormationWingman ? ac.Formation?.LeaderStation?.UnitObject : null;
                if (vicLeader != null && vicLeader != ac && !vicLeader.IsDestroyed && strike._attackAircraft.Contains(vicLeader))
                    continue;

                if (ac.GetNumberOfWaypoints() > 0)
                    return false;
            }

            ObjectBase leaderObject = null;
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase candidate = strike._attackAircraft[i];
                if (candidate != null && !candidate.IsDestroyed)
                {
                    leaderObject = candidate;
                    break;
                }
            }
            if (leaderObject == null)
            {
                strike.Finish();
                return false;
            }

            // Pick a live non-wingman leader first so existing Vic order is preserved cleanly.
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase candidate = strike._attackAircraft[i];
                if (candidate != null && !candidate.IsDestroyed && !candidate.IsFormationWingman)
                {
                    leaderObject = candidate;
                    break;
                }
            }

            // Reuse the existing Vic formation when leader already leads one; otherwise create a new Vic.
            UnitFormation attackForm = leaderObject.Formation != null &&
                                       !leaderObject.Formation._isDisbanded &&
                                       leaderObject.Formation.Pattern == UnitFormation.FormationPattern.Vic &&
                                       leaderObject.Formation.LeaderStation?.UnitObject == leaderObject
                ? leaderObject.Formation
                : new UnitFormation(new UnitFormationParameters(leaderObject._type == ObjectBase.ObjectType.Aircraft)
                {
                    _name = Singleton<LanguageResourceHandler>.Instance.getText("Formation", "FormationName")
                        .Replace("${Callsign}", leaderObject.DisplayNameShort),
                    _leaderObject = leaderObject,
                    _pattern = UnitFormation.FormationPattern.Vic
                });
            strike._attackFormation = attackForm;
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase member = strike._attackAircraft[i];
                if (member != null && !member.IsDestroyed && member != leaderObject &&
                    attackForm.GetStationForUnit(member) == null)
                {
                    attackForm.AddUnit(member);
                }
            }

            // Ensure AssembleAndDepart.onExit() assigns transition waypoints to the formation leader.
            int leaderIdx = strike._attackAircraft.IndexOf(leaderObject);
            if (leaderIdx > 0)
            {
                ObjectBase prev = strike._attackAircraft[0];
                strike._attackAircraft[0] = leaderObject;
                strike._attackAircraft[leaderIdx] = prev;
            }

            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] AirStrike {strike._id} ({strike._type}): assembled {strike._attackAircraft.Count} aircraft — departing AssembleAndDepart to Transition.");
            __instance.IsFinished = true;
            return false;
        }

        [HarmonyPatch(typeof(AirStrikeStates.Launch), "LaunchAircraft")]
        [HarmonyPrefix]
        private static bool LaunchAircraftPrefix(AirStrikeStates.Launch __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefLaunchAirStrike == null)
                return true;

            AirStrike strike = RefLaunchAirStrike(__instance);
            if (strike == null || strike._participatingAirBases == null || strike._participatingAirBases.Count == 0 ||
                strike._airstrikeVehicleTypesToLaunch == null || strike._airstrikeVehicleTypesToLaunch.Count == 0)
            {
                return true;
            }

            bool isDynamicAi = strike._ownTaskforce != Globals._playerTaskforce && !AirOpsRuntimeState.IsScriptedStrike(strike);
            strike._isOrdered = true;

            float heading = strike._participatingAirBases[0]._geoPosition.HeadingToPosition(strike._targetGeoPos);
            int roll = Globals._rnd.Next(0, 100);
            strike._airstrikeBearingOffset = roll < 60 ? 90 : -90;
            if (roll < 10)
                strike._airstrikeBearingOffset = 180;

            GeoPosition assembleWp = strike._airstrikeBearingOffset != 180
                ? strike._participatingAirBases[0]._geoPosition.GeoOffsetByDistanceOnHeading(10f, heading + strike._airstrikeBearingOffset)
                : strike._participatingAirBases[0]._geoPosition.GeoOffsetByDistanceOnHeading(5f, heading);
            assembleWp._height = 45.35710144042969;

            var template = new LaunchTaskParameters
            {
                _missionType = strike._airstrikeMissionType,
                _airStrike = strike,
                _skipReadyUp = strike._skipReadyUp
            };
            template._waypoints.Add(assembleWp);

            for (int b = 0; b < strike._participatingAirBases.Count && strike._airstrikeVehiclesToLaunch > 0; b++)
            {
                ObjectBase airbase = strike._participatingAirBases[b];
                if (airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = airbase._obp._flightDeck;
                for (int t = 0; t < strike._airstrikeVehicleTypesToLaunch.Count && strike._airstrikeVehiclesToLaunch > 0; t++)
                {
                    string fileName = strike._airstrikeVehicleTypesToLaunch[t];
                    while (strike._airstrikeVehiclesToLaunch > 0)
                    {
                        int desiredCount = isDynamicAi
                            ? ComputeSectionSizeForDeck(deck, fileName, strike._airstrikeChosenLoadout, strike._airstrikeVehiclesToLaunch)
                            : 1;
                        if (desiredCount < 1)
                            break;

                        LaunchTaskParameters cloned = CloneParameters(template, desiredCount);
                        if (!airbase.FlightDeckLaunchUnit(fileName, cloned, strike._airstrikeChosenLoadout))
                        {
                            // Retry as single if multi-ship task failed due to ammo/deck-park limits.
                            if (desiredCount > 1)
                            {
                                LaunchTaskParameters singleClone = CloneParameters(template, 1);
                                if (airbase.FlightDeckLaunchUnit(fileName, singleClone, strike._airstrikeChosenLoadout))
                                {
                                    strike._attackAircraftToLaunch += 1;
                                    strike._airstrikeVehiclesToLaunch -= 1;
                                    continue;
                                }
                            }
                            break;
                        }

                        strike._attackAircraftToLaunch += desiredCount;
                        strike._airstrikeVehiclesToLaunch -= desiredCount;
                    }
                }
            }

            // Remainder fallback on first aircraft type (cloning LaunchTaskParameters per task).
            int baseIdx = 0;
            while (strike._airstrikeVehiclesToLaunch > 0 && baseIdx < strike._participatingAirBases.Count)
            {
                ObjectBase airbase = strike._participatingAirBases[baseIdx];
                if (airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null)
                {
                    baseIdx++;
                    continue;
                }

                FlightDeck deck = airbase._obp._flightDeck;
                string primaryType = strike._airstrikeVehicleTypesToLaunch[0];
                int desiredCount = isDynamicAi
                    ? ComputeSectionSizeForDeck(deck, primaryType, strike._airstrikeChosenLoadout, strike._airstrikeVehiclesToLaunch)
                    : 1;

                LaunchTaskParameters cloned = CloneParameters(template, Math.Max(1, desiredCount));
                if (!airbase.FlightDeckLaunchUnit(primaryType, cloned, strike._airstrikeChosenLoadout))
                {
                    if (desiredCount > 1 && airbase.FlightDeckLaunchUnit(primaryType, CloneParameters(template, 1), strike._airstrikeChosenLoadout))
                    {
                        strike._attackAircraftToLaunch += 1;
                        strike._airstrikeVehiclesToLaunch -= 1;
                        continue;
                    }
                    baseIdx++;
                    continue;
                }

                strike._attackAircraftToLaunch += cloned._launchCount;
                strike._airstrikeVehiclesToLaunch -= cloned._launchCount;
            }

            return false;
        }

        private static int ComputeSectionSizeForDeck(FlightDeck deck, string fileName, string loadoutName, int remaining)
        {
            if (deck?._vehiclesOnBoard == null || remaining <= 0)
                return 0;

            int maxReady = 0;
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || !string.Equals(vtob._fileName, fileName, StringComparison.OrdinalIgnoreCase) || vtob.Numbers < 1)
                    continue;

                Loadout ld = null;
                if (vtob.Loadouts != null)
                {
                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        if (string.Equals(vtob.Loadouts[l]?.Name, loadoutName, StringComparison.OrdinalIgnoreCase))
                        {
                            ld = vtob.Loadouts[l];
                            break;
                        }
                    }
                    if (ld == null)
                    {
                        for (int l = 0; l < vtob.Loadouts.Count; l++)
                        {
                            if (vtob.Loadouts[l]?.Name == "Default")
                            {
                                ld = vtob.Loadouts[l];
                                break;
                            }
                        }
                    }
                    if (ld == null && vtob.Loadouts.Count > 0)
                        ld = vtob.Loadouts[0];
                }

                if (ld == null || ld.Available.Value < 1)
                    continue;

                int sqMax = 0;
                if (vtob.Squadrons != null)
                {
                    for (int s = 0; s < vtob.Squadrons.Count; s++)
                    {
                        if (vtob.Squadrons[s] != null && vtob.Squadrons[s].Numbers > sqMax)
                            sqMax = vtob.Squadrons[s].Numbers;
                    }
                }

                int ready = Math.Min(vtob.Numbers, Math.Min(ld.Available.Value, sqMax));
                if (ready > maxReady)
                    maxReady = ready;
            }

            if (maxReady <= 0)
                return 0;

            int launchPoints = CountFixedWingLaunchPoints(deck);
            return AirOpsCapAndAlertMath.ComputeStrikeSectionSize(remaining, maxReady, launchPoints);
        }

        private static int CountFixedWingLaunchPoints(FlightDeck deck)
        {
            if (deck?._launchPoints == null || deck._launchPoints.Count == 0)
                return 1;

            int rollingCount = 0;
            for (int i = 0; i < deck._launchPoints.Count; i++)
            {
                LaunchPoint lp = deck._launchPoints[i];
                if (lp != null && FlightDeck.IsRollingLaunch(lp))
                    rollingCount++;
            }

            // Pure-VTOL/helo decks have 0 rolling catapult/ski-jump points -> cap at 2-ship sections.
            return rollingCount > 0 ? rollingCount : 1;
        }

        private static LaunchTaskParameters CloneParameters(LaunchTaskParameters src, int launchCount)
        {
            var copy = new LaunchTaskParameters
            {
                _vehicleIndex = src._vehicleIndex,
                _squadronIndex = src._squadronIndex,
                _loadoutIndex = src._loadoutIndex,
                _callsignIndex = src._callsignIndex,
                _launchCount = launchCount,
                _missionType = src._missionType,
                _civRoute = src._civRoute,
                _airStrike = src._airStrike,
                _patrolZoneID = src._patrolZoneID,
                _fromScript = src._fromScript,
                _fromSave = src._fromSave,
                _skipReadyUp = src._skipReadyUp
            };

            if (src._waypoints != null && src._waypoints.Count > 0)
            {
                for (int i = 0; i < src._waypoints.Count; i++)
                    copy._waypoints.Add(src._waypoints[i]);
            }

            if (src._groundCargo != null && src._groundCargo.Count > 0)
            {
                for (int i = 0; i < src._groundCargo.Count; i++)
                    copy._groundCargo.Add(src._groundCargo[i]);
            }

            return copy;
        }
    }
}
