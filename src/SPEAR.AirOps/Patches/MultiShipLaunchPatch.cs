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
        private const float FeetToUnityY = 0.00453571f;
        private const float EscortAssembleAltFt = 22000f;
        private const double AtoAssembleIntervalSec = 5.0;
        private const double DefaultAssembleIntervalSec = 30.0;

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

            bool isAtoPlanned = AirOpsRuntimeState.IsAtoPlannedStrike(strike);
            double now = GameTime.missionElapsedTime;
            if (now < RefAssembleUpdateTime(__instance))
                return false;
            RefAssembleUpdateTime(__instance) = now + (isAtoPlanned ? AtoAssembleIntervalSec : DefaultAssembleIntervalSec);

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

            bool allAirborneAssembled = false;
            if (strike._attackAircraftToLaunch <= 0 && strike._escortFightersToLaunch <= 0)
            {
                if (strike._attackAircraft == null || strike._attackAircraft.Count == 0)
                {
                    strike.Finish();
                    return false;
                }

                allAirborneAssembled = true;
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
                    {
                        allAirborneAssembled = false;
                        break;
                    }
                }
            }

            if (isAtoPlanned)
            {
                AirOpsAssembleDecision decision = CsgPackageAndTotPatch.EvaluateAssembleAndDepartHoldAndBailout(
                    strike, now, allAirborneAssembled);
                if (decision != AirOpsAssembleDecision.ProceedToDepart)
                    return false;
            }
            else if (!allAirborneAssembled)
            {
                return false;
            }

            if (strike._attackAircraft == null || strike._attackAircraft.Count == 0)
            {
                strike.Finish();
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

            // Clear any leftover assemble waypoint on the leader before early departure so it turns straight on route.
            if (!allAirborneAssembled && !leaderObject._playerCommandOverride && leaderObject.GetNumberOfWaypoints() > 0)
                leaderObject.RemoveWaypoints();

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
            bool isAtoPlanned = isDynamicAi && AirOpsRuntimeState.IsAtoPlannedStrike(strike);
            AirOpsStrikeTag tag = isAtoPlanned ? AirOpsRuntimeState.GetOrCreateStrikeTag(strike) : null;
            bool holdOnDeck = isAtoPlanned && tag != null && !tag.DeckReleased &&
                              AirOpsRuntimeState.HasValidStrikeId(strike) &&
                              (tag.ElementKind == AirOpsPackageElementKind.Jam ||
                               tag.ElementKind == AirOpsPackageElementKind.Sead ||
                               tag.ElementKind == AirOpsPackageElementKind.MainStrike ||
                               tag.ElementKind == AirOpsPackageElementKind.Escort);
            strike._isOrdered = true;

            float heading = strike._participatingAirBases[0]._geoPosition.HeadingToPosition(strike._targetGeoPos);
            if (isAtoPlanned && tag != null && tag.HasAssignedBearingOffset)
            {
                strike._airstrikeBearingOffset = tag.AssignedBearingOffsetDeg;
            }
            else
            {
                int roll = Globals._rnd.Next(0, 100);
                strike._airstrikeBearingOffset = roll < 60 ? 90 : -90;
                if (roll < 10)
                    strike._airstrikeBearingOffset = 180;
            }

            GeoPosition assembleWp = strike._airstrikeBearingOffset != 180
                ? strike._participatingAirBases[0]._geoPosition.GeoOffsetByDistanceOnHeading(10f, heading + strike._airstrikeBearingOffset)
                : strike._participatingAirBases[0]._geoPosition.GeoOffsetByDistanceOnHeading(5f, heading);
            assembleWp._height = (tag != null && tag.IsHelicopterWing)
                ? 700f * FeetToUnityY
                : 45.35710144042969;

            var template = new LaunchTaskParameters
            {
                _missionType = strike._airstrikeMissionType,
                _airStrike = strike,
                _skipReadyUp = strike._skipReadyUp
            };
            template._waypoints.Add(assembleWp);

            // Option A pre-assigned launch path: launches exact (airbase, vtob, squadron, loadout, count)
            // entries with launch-time drift viability verification.
            if (isAtoPlanned && tag?.PreAssignedLaunches != null && tag.PreAssignedLaunches.Count > 0)
            {
                ExecutePreAssignedLaunches(strike, tag, template, heading, assembleWp, holdOnDeck);
                return false;
            }

            int totalRequestedForBalance = strike._airstrikeVehiclesToLaunch;
            int eligibleEwBaseCount = 0;
            if (isAtoPlanned && tag != null && tag.ElementKind == AirOpsPackageElementKind.Jam &&
                strike._participatingAirBases.Count > 1 && totalRequestedForBalance > 1)
            {
                for (int eb = 0; eb < strike._participatingAirBases.Count; eb++)
                {
                    ObjectBase eBase = strike._participatingAirBases[eb];
                    if (eBase == null || eBase.IsDestroyed || eBase._obp?._flightDeck == null)
                        continue;
                    if (HasAvailableLoadoutOnBase(eBase, strike._airstrikeChosenLoadout))
                        eligibleEwBaseCount++;
                }
            }
            int perBaseJamCap = eligibleEwBaseCount > 1
                ? Math.Max(1, (totalRequestedForBalance + eligibleEwBaseCount - 1) / eligibleEwBaseCount)
                : int.MaxValue;

            for (int b = 0; b < strike._participatingAirBases.Count && strike._airstrikeVehiclesToLaunch > 0; b++)
            {
                ObjectBase airbase = strike._participatingAirBases[b];
                if (airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = airbase._obp._flightDeck;
                int launchedFromThisBase = 0;
                for (int t = 0; t < strike._airstrikeVehicleTypesToLaunch.Count && strike._airstrikeVehiclesToLaunch > 0 && launchedFromThisBase < perBaseJamCap; t++)
                {
                    string fileName = strike._airstrikeVehicleTypesToLaunch[t];
                    while (strike._airstrikeVehiclesToLaunch > 0 && launchedFromThisBase < perBaseJamCap)
                    {
                        int remainingAllowed = Math.Min(strike._airstrikeVehiclesToLaunch, perBaseJamCap - launchedFromThisBase);
                        int desiredCount = isDynamicAi
                            ? ComputeSectionSizeForDeck(deck, fileName, strike._airstrikeChosenLoadout, remainingAllowed)
                            : 1;
                        if (desiredCount < 1)
                            break;

                        LaunchTaskParameters cloned = CloneParameters(template, desiredCount);
                        if (!TryLaunchStrikeSection(airbase, deck, fileName, cloned, strike._airstrikeChosenLoadout, isAtoPlanned, holdOnDeck, strike._id))
                        {
                            // Retry as single if multi-ship task failed due to ammo/deck-park limits.
                            if (desiredCount > 1)
                            {
                                LaunchTaskParameters singleClone = CloneParameters(template, 1);
                                if (TryLaunchStrikeSection(airbase, deck, fileName, singleClone, strike._airstrikeChosenLoadout, isAtoPlanned, holdOnDeck, strike._id))
                                {
                                    strike._attackAircraftToLaunch += 1;
                                    strike._airstrikeVehiclesToLaunch -= 1;
                                    launchedFromThisBase += 1;
                                    continue;
                                }
                            }
                            break;
                        }

                        strike._attackAircraftToLaunch += desiredCount;
                        strike._airstrikeVehiclesToLaunch -= desiredCount;
                        launchedFromThisBase += desiredCount;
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
                if (!TryLaunchStrikeSection(airbase, deck, primaryType, cloned, strike._airstrikeChosenLoadout, isAtoPlanned, holdOnDeck, strike._id))
                {
                    if (desiredCount > 1 && TryLaunchStrikeSection(airbase, deck, primaryType, CloneParameters(template, 1), strike._airstrikeChosenLoadout, isAtoPlanned, holdOnDeck, strike._id))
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

            if (isAtoPlanned)
            {
                if (!strike._isSupportingAirstrike && tag != null &&
                    !tag.HasPreAssignedEscorts &&
                    tag.ElementKind == AirOpsPackageElementKind.MainStrike &&
                    strike._attackAircraftToLaunch > 0)
                {
                    LaunchPlannedEscorts(strike, heading, assembleWp, holdOnDeck);
                }

                for (int b = 0; b < strike._participatingAirBases.Count; b++)
                {
                    FlightDeck deck = strike._participatingAirBases[b]?._obp?._flightDeck;
                    if (deck != null)
                        CsgPackageAndTotPatch.EnqueueDeckPriorityOrder(deck);
                }
            }

            return false;
        }

        private static void ExecutePreAssignedLaunches(
            AirStrike strike,
            AirOpsStrikeTag tag,
            LaunchTaskParameters template,
            float approachHeadingDeg,
            GeoPosition bomberAssembleWp,
            bool holdOnDeck)
        {
            int requestedStrikers = 0;
            int viableStrikers = 0;

            // Pre-flight launch-time drift check: verify live deck counts before committing tasks.
            for (int i = 0; i < tag.PreAssignedLaunches.Count; i++)
            {
                AirOpsPreAssignedLaunch entry = tag.PreAssignedLaunches[i];
                if (entry.IsEscort || entry.Count <= 0)
                    continue;
                requestedStrikers += entry.Count;
                viableStrikers += CountLivePreAssignedAvailability(strike, in entry);
            }

            AirOpsRuntimeState.TryGetPackage(tag.PackageId, out AtoPackageState pkg);
            bool requiredSupportIntact = !tag.RequiredSupportFailed &&
                                         !CsgPackageAndTotPatch.HasRequiredPackageSupportFailed(strike, tag, pkg);
            bool isStandoffMissile = strike._type == AirStrike.Type.Missile &&
                                     tag.PlannedStandoffNm >= AirOpsStrikePlanMath.MinStandoffHoldThresholdNm;
            AirOpsSamThreatTier tier = pkg != null ? pkg.SamTier : tag.PlannedSamTier;

            if (!AirWingAllocatorMath.IsLaunchDriftViable(
                viableStrikers, requestedStrikers, requiredSupportIntact, tier, isStandoffMissile))
            {
                AirOpsPlugin.Log?.LogInfo(
                    $"[AirOps] AirStrike {strike._id}: launch-time drift aborted package ({viableStrikers}/{requestedStrikers} viable, supportIntact={requiredSupportIntact}, tier={tier}).");
                strike._airstrikeVehiclesToLaunch = 0;
                strike.Finish();
                return;
            }

            int escortSlot = 0;
            for (int i = 0; i < tag.PreAssignedLaunches.Count; i++)
            {
                AirOpsPreAssignedLaunch entry = tag.PreAssignedLaunches[i];
                if (entry.Count <= 0)
                    continue;

                ObjectBase airbase = FindParticipatingBaseByUid(strike, entry.AirbaseUid);
                FlightDeck deck = airbase?._obp?._flightDeck;
                if (airbase == null || airbase.IsDestroyed || deck == null)
                    continue;

                int remaining = entry.Count;
                while (remaining > 0)
                {
                    int sectionMax = entry.IsHelicopter ? Math.Min(remaining, 2) : remaining;
                    int launched = TryLaunchExactPreAssigned(
                        airbase, deck, in entry, sectionMax, template, approachHeadingDeg,
                        bomberAssembleWp, holdOnDeck, strike, ref escortSlot);
                    if (launched <= 0)
                        break;

                    remaining -= launched;
                    if (entry.IsEscort)
                    {
                        strike._escortFightersToLaunch += launched;
                    }
                    else
                    {
                        strike._attackAircraftToLaunch += launched;
                        if (strike._airstrikeVehiclesToLaunch > 0)
                            strike._airstrikeVehiclesToLaunch = Math.Max(0, strike._airstrikeVehiclesToLaunch - launched);
                    }
                }
            }

            for (int b = 0; b < strike._participatingAirBases.Count; b++)
            {
                FlightDeck deck = strike._participatingAirBases[b]?._obp?._flightDeck;
                if (deck != null)
                    CsgPackageAndTotPatch.EnqueueDeckPriorityOrder(deck);
            }
        }

        private static ObjectBase FindParticipatingBaseByUid(AirStrike strike, int uid)
        {
            if (strike._participatingAirBases != null)
            {
                for (int i = 0; i < strike._participatingAirBases.Count; i++)
                {
                    ObjectBase ab = strike._participatingAirBases[i];
                    if (ab != null && ab.UniqueID == uid)
                        return ab;
                }
            }
            if (strike._ownTaskforce != null)
            {
                if (strike._ownTaskforce._taskforceVessels != null)
                {
                    for (int i = 0; i < strike._ownTaskforce._taskforceVessels.Count; i++)
                    {
                        ObjectBase v = strike._ownTaskforce._taskforceVessels[i];
                        if (v != null && v.UniqueID == uid)
                            return v;
                    }
                }
                if (strike._ownTaskforce._taskforceLandUnits != null)
                {
                    for (int i = 0; i < strike._ownTaskforce._taskforceLandUnits.Count; i++)
                    {
                        ObjectBase l = strike._ownTaskforce._taskforceLandUnits[i];
                        if (l != null && l.UniqueID == uid)
                            return l;
                    }
                }
            }
            return null;
        }

        private static int CountLivePreAssignedAvailability(AirStrike strike, in AirOpsPreAssignedLaunch entry)
        {
            ObjectBase ab = FindParticipatingBaseByUid(strike, entry.AirbaseUid);
            FlightDeck deck = ab?._obp?._flightDeck;
            if (ab == null || ab.IsDestroyed || deck?._vehiclesOnBoard == null)
                return 0;

            deck.UpdateLoadoutsAvailability();
            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || !string.Equals(vtob._fileName, entry.VtobFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (vtob.Numbers < 1 || vtob.Loadouts == null || vtob.Squadrons == null)
                    return 0;

                Loadout ld = SelectLoadoutForStrike(vtob, entry.LoadoutName);
                if (ld == null || ld.Available.Value < 1)
                    return 0;

                int sqAvail = 0;
                for (int s = 0; s < vtob.Squadrons.Count; s++)
                {
                    Squadron sq = vtob.Squadrons[s];
                    if (sq != null && sq.Numbers > 0 &&
                        (string.IsNullOrEmpty(entry.SquadronName) ||
                         string.Equals(sq._name, entry.SquadronName, StringComparison.OrdinalIgnoreCase)))
                    {
                        sqAvail += sq.Numbers;
                    }
                }
                return Math.Min(entry.Count, Math.Min(vtob.Numbers, Math.Min(ld.Available.Value, sqAvail)));
            }
            return 0;
        }

        private static int TryLaunchExactPreAssigned(
            ObjectBase airbase,
            FlightDeck deck,
            in AirOpsPreAssignedLaunch entry,
            int desiredMax,
            LaunchTaskParameters template,
            float approachHeadingDeg,
            GeoPosition bomberAssembleWp,
            bool holdOnDeck,
            AirStrike strike,
            ref int escortSlot)
        {
            if (deck?._vehiclesOnBoard == null || desiredMax <= 0)
                return 0;

            deck.UpdateLoadoutsAvailability();
            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || !string.Equals(vtob._fileName, entry.VtobFileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (vtob.Numbers < 1 || vtob.Loadouts == null || vtob.Squadrons == null)
                    return 0;

                Loadout ld = SelectLoadoutForStrike(vtob, entry.LoadoutName);
                if (ld == null || ld.Available.Value < 1)
                    return 0;

                for (int s = 0; s < vtob.Squadrons.Count; s++)
                {
                    Squadron sq = vtob.Squadrons[s];
                    if (sq == null || sq.Numbers < 1 || sq.Callsigns == null || sq.Callsigns.Count == 0)
                        continue;
                    if (!string.IsNullOrEmpty(entry.SquadronName) &&
                        !string.Equals(sq._name, entry.SquadronName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    int ready = Math.Min(desiredMax, Math.Min(vtob.Numbers, Math.Min(ld.Available.Value, sq.Numbers)));
                    int launchPoints = CountFixedWingLaunchPoints(deck);
                    int sectionSize = entry.IsHelicopter
                        ? Math.Min(ready, 2)
                        : AirOpsCapAndAlertMath.ComputeStrikeSectionSize(desiredMax, ready, launchPoints);
                    if (sectionSize < 1)
                        sectionSize = 1;
                    while (sectionSize > 1 && !deck.CanLaunchVehicle(ld, sectionSize))
                        sectionSize--;
                    if (!deck.CanLaunchVehicle(ld, sectionSize))
                        continue;

                    LaunchTaskParameters ltp;
                    if (entry.IsEscort)
                    {
                        AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(escortSlot, out float fwdNm, out float latNm);
                        GeoPosition escortWp = bomberAssembleWp.GeoOffsetByDistanceOnHeading(fwdNm, approachHeadingDeg);
                        escortWp = escortWp.GeoOffsetByDistanceOnHeading(Math.Abs(latNm), approachHeadingDeg + (latNm >= 0f ? 90f : -90f));
                        escortWp._height = EscortAssembleAltFt * FeetToUnityY;
                        ltp = new LaunchTaskParameters
                        {
                            _missionType = FlightDeckTask.MissionType.CAP,
                            _airStrike = strike,
                            _launchCount = sectionSize,
                            _skipReadyUp = strike._skipReadyUp
                        };
                        ltp._waypoints.Add(escortWp);
                        escortSlot += sectionSize;
                    }
                    else
                    {
                        ltp = CloneParameters(template, sectionSize);
                    }

                    PendingLaunchTask task = deck.createLaunchTask(
                        vtob, ld, sq, sq.Callsigns[0], ltp, allowLaunch: !holdOnDeck);
                    if (task == null)
                        continue;

                    if (holdOnDeck)
                        AirOpsRuntimeState.RegisterDeckHeldTask(strike._id, task);
                    return sectionSize;
                }
            }
            return 0;
        }

        private static bool TryLaunchStrikeSection(
            ObjectBase airbase,
            FlightDeck deck,
            string fileName,
            LaunchTaskParameters ltp,
            string loadoutName,
            bool isAtoPlanned,
            bool holdOnDeck,
            int strikeId)
        {
            if (!isAtoPlanned)
                return airbase.FlightDeckLaunchUnit(fileName, ltp, loadoutName);

            if (deck == null || deck.TotalVehiclesOnBoard() < 1 || deck._vehiclesOnBoard == null)
                return false;

            int reqCount = Math.Max(1, ltp._launchCount);
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || !string.Equals(vtob._fileName, fileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (vtob.Numbers < reqCount || vtob.Loadouts == null || vtob.Loadouts.Count == 0 || vtob.Squadrons == null)
                    continue;

                Loadout loadout = SelectLoadoutForStrike(vtob, loadoutName);
                if (loadout == null || loadout.Available.Value < reqCount || !deck.CanLaunchVehicle(loadout, reqCount))
                    continue;

                for (int s = 0; s < vtob.Squadrons.Count; s++)
                {
                    Squadron sq = vtob.Squadrons[s];
                    if (sq == null || sq.Numbers < reqCount || sq.Callsigns == null || sq.Callsigns.Count == 0)
                        continue;

                    PendingLaunchTask task = deck.createLaunchTask(
                        vtob, loadout, sq, sq.Callsigns[0], ltp, allowLaunch: !holdOnDeck);
                    if (task == null)
                        return false;

                    if (holdOnDeck)
                        AirOpsRuntimeState.RegisterDeckHeldTask(strikeId, task);
                    return true;
                }
            }
            return false;
        }

        private static bool HasAvailableLoadoutOnBase(ObjectBase airbase, string loadoutName)
        {
            FlightDeck deck = airbase?._obp?._flightDeck;
            if (deck?._vehiclesOnBoard == null)
                return false;

            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                    vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                {
                    continue;
                }
                Loadout ld = SelectLoadoutForStrike(vtob, loadoutName);
                if (ld != null && ld.Available.Value >= 1 &&
                    string.Equals(ld.Name, loadoutName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static Loadout SelectLoadoutForStrike(VehicleTypeOnBoard vtob, string loadoutName)
        {
            if (vtob?.Loadouts == null || vtob.Loadouts.Count == 0)
                return null;

            for (int l = 0; l < vtob.Loadouts.Count; l++)
            {
                if (string.Equals(vtob.Loadouts[l]?.Name, loadoutName, StringComparison.OrdinalIgnoreCase))
                    return vtob.Loadouts[l];
            }
            for (int l = 0; l < vtob.Loadouts.Count; l++)
            {
                if (vtob.Loadouts[l]?.Name == "Default")
                    return vtob.Loadouts[l];
            }
            return vtob.Loadouts[0];
        }

        private static void LaunchPlannedEscorts(AirStrike strike, float approachHeadingDeg, GeoPosition bomberAssembleWp, bool holdOnDeck)
        {
            if (strike._participatingAirBases == null || strike._participatingAirBases.Count == 0)
                return;

            bool airThreatPlausible = CsgPackageAndTotPatch.IsEnemyAirThreatPlausible(strike);
            int desiredEscorts = AiSupportAndStrikeMath.ComputeEscortPackageSize(
                strike._attackAircraftToLaunch, airThreatPlausible, strikeEligibleForEscort: true);
            if (desiredEscorts <= 0)
                return;

            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            int launched = 0;

            for (int b = 0; b < strike._participatingAirBases.Count && launched < desiredEscorts; b++)
            {
                ObjectBase airbase = strike._participatingAirBases[b];
                if (airbase == null || airbase.IsDestroyed || airbase._taskforce == Globals._playerTaskforce ||
                    airbase._obp?._flightDeck == null)
                {
                    continue;
                }

                FlightDeck deck = airbase._obp._flightDeck;
                if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing || deck._vehiclesOnBoard == null)
                    continue;

                // Respect Alert-5 reserves strictly when allocating ATO escorts.
                int routineBudget = CapAndAlertPatch.GetAvailableRoutineFighters(airbase);
                if (routineBudget <= 0)
                    continue;

                int launchPoints = CountFixedWingLaunchPoints(deck);
                int launchedOnBase = 0;

                for (int v = 0; v < deck._vehiclesOnBoard.Count && launched < desiredEscorts && launchedOnBase < routineBudget; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    {
                        continue;
                    }

                    if (vtob._permittedUsages != null && vtob._permittedUsages.Count > 0 &&
                        (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None) ||
                         (!vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) &&
                          !vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.CAP))))
                    {
                        continue;
                    }
                    if (vtob._unitRoles == null || !vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter))
                        continue;

                    Loadout chosen = SelectBestEscortLoadout(vtob, isDark);
                    if (chosen == null || chosen.Available.Value < 1 || vtob.Squadrons == null)
                        continue;
                    if (AirOpsPlugin.EnableDeckPhysicsGates &&
                        !AirOpsDeckGateService.EvaluateLoadoutLaunch(deck, vtob, chosen, out _, out _, out _))
                    {
                        continue;
                    }

                    for (int s = 0; s < vtob.Squadrons.Count && launched < desiredEscorts && launchedOnBase < routineBudget; s++)
                    {
                        Squadron sq = vtob.Squadrons[s];
                        if (sq == null || sq.Numbers < 1 || sq.Callsigns == null || sq.Callsigns.Count == 0)
                            continue;

                        while (launched < desiredEscorts && launchedOnBase < routineBudget &&
                               vtob.Numbers > 0 && sq.Numbers > 0 && chosen.Available.Value > 0)
                        {
                            int remaining = Math.Min(desiredEscorts - launched, routineBudget - launchedOnBase);
                            int ready = Math.Min(vtob.Numbers, Math.Min(sq.Numbers, chosen.Available.Value));
                            int sectionSize = AirOpsCapAndAlertMath.ComputeStrikeSectionSize(remaining, ready, launchPoints);
                            if (sectionSize < 1)
                                sectionSize = 1;
                            if (sectionSize == 3)
                                sectionSize = 2;

                            while (sectionSize > 1 && !deck.CanLaunchVehicle(chosen, sectionSize))
                                sectionSize = sectionSize >= 4 ? 2 : 1;
                            if (!deck.CanLaunchVehicle(chosen, sectionSize))
                                break;

                            // Keep escorts strictly outside the bomber Vic formation assemble point.
                            AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(launched, out float fwdNm, out float latNm);
                            GeoPosition escortWp = bomberAssembleWp.GeoOffsetByDistanceOnHeading(fwdNm, approachHeadingDeg);
                            escortWp = escortWp.GeoOffsetByDistanceOnHeading(Math.Abs(latNm), approachHeadingDeg + (latNm >= 0f ? 90f : -90f));
                            escortWp._height = EscortAssembleAltFt * FeetToUnityY;

                            var ltp = new LaunchTaskParameters
                            {
                                _missionType = FlightDeckTask.MissionType.CAP,
                                _airStrike = strike,
                                _launchCount = sectionSize,
                                _skipReadyUp = strike._skipReadyUp
                            };
                            ltp._waypoints.Add(escortWp);

                            PendingLaunchTask task = deck.createLaunchTask(
                                vtob, chosen, sq, sq.Callsigns[0], ltp, allowLaunch: !holdOnDeck);
                            if (task == null)
                                break;

                            if (holdOnDeck)
                                AirOpsRuntimeState.RegisterDeckHeldTask(strike._id, task);

                            strike._escortFightersToLaunch += sectionSize;
                            launched += sectionSize;
                            launchedOnBase += sectionSize;
                        }
                    }
                }
            }

            if (launched > 0)
            {
                AirOpsPlugin.Log?.LogInfo(
                    $"[AirOps] AirStrike {strike._id}: planned {launched}/{desiredEscorts} escort fighter(s) outside bomber Vic (held={holdOnDeck}).");
            }
        }

        private static Loadout SelectBestEscortLoadout(VehicleTypeOnBoard vtob, bool isDark)
        {
            Loadout best = null;
            float bestRange = -1f;
            bool bestPureAa = false;

            bool hasFighterRole = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter);
            if (!hasFighterRole)
                return null;

            for (int i = 0; i < vtob.Loadouts.Count; i++)
            {
                Loadout l = vtob.Loadouts[i];
                if (l == null || l.Available.Value < 1 ||
                    !AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(true, l.Name) ||
                    !l._loadoutCapabilities.HasAAM)
                    continue;

                if (isDark)
                {
                    IniHandler ini = l.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                    if (!LoadoutSummary.HasNightCapableSensors(ini, l.Name, airTargets: true))
                        continue;
                }

                bool pureAa = !l._loadoutCapabilities.CanStrike;
                float range = l._loadoutCapabilities._totalAAMRange;
                if (best == null || (pureAa && !bestPureAa) || (pureAa == bestPureAa && range > bestRange))
                {
                    best = l;
                    bestPureAa = pureAa;
                    bestRange = range;
                }
            }
            return best;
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
