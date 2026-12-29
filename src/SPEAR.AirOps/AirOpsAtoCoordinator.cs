#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Ai;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps
{
    /// <summary>
    /// Single-base AI taskforce ATO coordinator: clusters PlottingTable.LocalVehicles contacts,
    /// performs honest SAM/ESM threat assessment, checks dynamic reach + 1-leg egress tanker
    /// extension, selects strike type (or scrubs suicide runs), launches embarked tankers when
    /// required, and assigns dynamic cooldowns.
    /// </summary>
    internal static class AirOpsAtoCoordinator
    {
        private const double TankerRequestDebounceSec = 120.0;
        private const float TankerOrbitAltFt = 22000f;
        private const float FeetToUnityY = 0.00453571f;

        private static readonly List<ObjectBase> _scratchCandidates = new List<ObjectBase>(32);
        private static readonly List<ObjectBase> _scratchCluster = new List<ObjectBase>(16);

        internal static bool EvaluateAndPlanStrike(ObjectBase airbase, out double nextAllowedTime)
        {
            double now = GameTime.missionElapsedTime;
            nextAllowedTime = now + 60.0;

            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null || airbase._obp?._flightDeck == null)
                return false;

            Taskforce tf = airbase._taskforce;
            if (tf == Globals._playerTaskforce)
                return false;

            FlightDeck deck = airbase._obp._flightDeck;
            AirOpsDeckGateSnapshot gate = AirOpsDeckGateService.Evaluate(deck);
            if (!gate.CanLaunchFixedWing)
            {
                nextAllowedTime = now + AirOpsStrikePlanMath.ComputeReevalCooldownSec(AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier());
                return true;
            }

            PlottingTable plottingTable = tf.PlottingTable;
            if (plottingTable?.LocalVehicles == null || plottingTable.LocalVehicles.Count == 0)
                return true;

            _scratchCandidates.Clear();
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in plottingTable.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null || track.IsDormant.Value)
                    continue;
                if (tf.RelationshipTo(candidate._taskforce) != RelationsState.Hostile)
                    continue;
                if (!candidate.isUnit() || candidate.IsAirUnit || candidate.isSubmerged() || !track.IsClassified)
                    continue;
                if (tf._taskforceAirstrikeTargets != null && tf._taskforceAirstrikeTargets.Contains(candidate))
                    continue;

                _scratchCandidates.Add(candidate);
            }

            if (_scratchCandidates.Count == 0)
                return true;

            // Sort/select highest-priority viable target cluster.
            float timingsMult = AirOpsFuelAndReachHelper.GetFlightDeckTimingsMultiplier();
            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            ObjectBase bestSeed = null;
            int bestSeadRequest = 0;
            AirOpsTargetPriority bestPriority = AirOpsTargetPriority.Low;
            float bestDistNm = float.MaxValue;
            AirOpsStrikePlanDecision bestDecision = default;
            AirOpsReachResult bestReach = default;
            float bestClusterRadiusNm = AirOpsStrikePlanMath.MinClusterRadiusNm;
            ObjectBase bestTankerBase = null;
            VehicleTypeOnBoard bestTankerVtob = null;
            Loadout bestTankerLoadout = null;
            Squadron bestTankerSq = null;
            bool anyScrubbed = false;
            string lastScrubReason = string.Empty;

            GeoPosition bestTargetGeoPos = default;
            for (int i = 0; i < _scratchCandidates.Count; i++)
            {
                ObjectBase seed = _scratchCandidates[i];
                if (!plottingTable.LocalVehicles.TryGetValue(seed, out Vehicle seedTrack) || seedTrack == null || !seedTrack.KnownUnityPosition.HasValue)
                    continue;

                Vector3 seedPos = seedTrack.KnownUnityPosition.Value;
                float distNm = Vector3.Distance(airbase.transform.position, seedPos) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= 0f || float.IsNaN(distNm) || float.IsInfinity(distNm))
                    continue;

                AirOpsTargetPriority priority = EstimateTargetPriority(seed, seedTrack);
                if (bestSeed != null && (priority < bestPriority || (priority == bestPriority && distNm >= bestDistNm)))
                    continue;

                // Cluster co-located hostile surface/land contacts from the same target taskforce.
                float maxSpreadNm = 0f;
                int clusterSize = 1;
                AirOpsSamThreatTier maxTier = AirOpsSamThreatTier.None;
                float maxSamRangeNm = 0f;

                _scratchCluster.Clear();
                _scratchCluster.Add(seed);
                EvaluateContactSamThreat(seed, seedTrack, ref maxTier, ref maxSamRangeNm);

                for (int j = 0; j < _scratchCandidates.Count; j++)
                {
                    if (j == i)
                        continue;
                    ObjectBase other = _scratchCandidates[j];
                    if (other._taskforce != seed._taskforce)
                        continue;

                    if (!plottingTable.LocalVehicles.TryGetValue(other, out Vehicle otherTrack) || otherTrack == null || !otherTrack.KnownUnityPosition.HasValue)
                        continue;

                    Vector3 otherPos = otherTrack.KnownUnityPosition.Value;
                    float sepNm = Vector3.Distance(seedPos, otherPos) * AirOpsReachMath.NmiPerUnity;
                    if (sepNm > AirOpsStrikePlanMath.MaxClusterRadiusNm)
                        continue;

                    _scratchCluster.Add(other);
                    clusterSize++;
                    if (sepNm > maxSpreadNm)
                        maxSpreadNm = sepNm;

                    EvaluateContactSamThreat(other, otherTrack, ref maxTier, ref maxSamRangeNm);
                }

                float clusterRadiusNm = AirOpsStrikePlanMath.ComputeClusterRadiusNm(maxSpreadNm, clusterSize);
                bool canSupportJam = HasAvailableLoadoutKind(airbase, deck, isDark, SupportLoadoutKind.Jam, out _, out _, out _);

                EvaluateDeckCapabilities(
                    airbase, deck, tf, distNm, isDark,
                    out bool hasBomb, out AirOpsReachResult bombReach, out TankerLaunchOption bombTanker,
                    out bool hasMissile, out float maxMissileStandoffNm, out AirOpsReachResult missileReach, out TankerLaunchOption missileTanker,
                    out bool hasArm, out float maxArmRangeNm, out int seadAircraftCount, out AirOpsReachResult seadReach, out TankerLaunchOption seadTanker);

                if (!hasBomb && !hasMissile && !hasArm)
                {
                    anyScrubbed = true;
                    lastScrubReason = $"No reachable strike loadout for {distNm:0} nmi target";
                    continue;
                }

                var input = new AirOpsStrikePlanInput(
                    targetSamTier: maxTier,
                    targetMaxSamRangeNm: maxSamRangeNm,
                    targetPriority: priority,
                    isNavalTarget: seed is Vessel,
                    hasViableBomb: hasBomb,
                    hasViableMissile: hasMissile,
                    maxMissileStandoffNm: maxMissileStandoffNm,
                    hasViableArmLoadout: hasArm,
                    maxArmRangeNm: maxArmRangeNm,
                    availableSeadAircraft: seadAircraftCount,
                    aiPluginActive: AiPlugin.IsActive,
                    canAttachSeadAndJamSupport: hasArm && canSupportJam,
                    favorStandoffOnHighValue: priority >= AirOpsTargetPriority.HighValue,
                    flightDeckTimingsMultiplier: timingsMult);

                AirOpsStrikePlanDecision decision = AirOpsStrikePlanMath.SelectStrikePlan(in input);
                if (decision.Scrubbed || decision.SelectedKind == AirOpsStrikeKind.None)
                {
                    anyScrubbed = true;
                    lastScrubReason = $"{decision.Reason} (tier={maxTier}, sam={maxSamRangeNm:0}nm, dist={distNm:0}nm)";
                    continue;
                }

                AirOpsReachResult chosenReach = decision.SelectedKind == AirOpsStrikeKind.Missile
                    ? missileReach
                    : (decision.SelectedKind == AirOpsStrikeKind.Sead ? seadReach : bombReach);
                TankerLaunchOption chosenTanker = decision.SelectedKind == AirOpsStrikeKind.Missile
                    ? missileTanker
                    : (decision.SelectedKind == AirOpsStrikeKind.Sead ? seadTanker : bombTanker);

                bestSeed = seed;
                bestTargetGeoPos = Utils.worldPositionFromUnityToLongLat(seedPos, Globals._currentCenterTile);
                bestPriority = priority;
                bestDistNm = distNm;
                bestDecision = decision;
                bestSeadRequest = decision.SelectedKind == AirOpsStrikeKind.Sead
                    ? (maxTier == AirOpsSamThreatTier.HeavyAreaSam
                        ? Math.Min(seadAircraftCount, AirOpsStrikePlanMath.MinSeadMassForHeavySam)
                        : Math.Min(seadAircraftCount, 2))
                    : 0;
                bestReach = chosenReach;
                bestClusterRadiusNm = clusterRadiusNm;
                bestTankerBase = chosenTanker.Base;
                bestTankerVtob = chosenTanker.Vtob;
                bestTankerLoadout = chosenTanker.Loadout;
                bestTankerSq = chosenTanker.Squadron;
            }

            _scratchCandidates.Clear();
            _scratchCluster.Clear();

            if (bestSeed == null)
            {
                if (anyScrubbed)
                {
                    AirOpsRuntimeState.RecordScrub(airbase, now, lastScrubReason);
                    AirOpsPlugin.Log?.LogInfo($"[AirOps] {airbase.getUIDAndName()}: scrubbed strike — {lastScrubReason}.");
                    nextAllowedTime = now + AirOpsStrikePlanMath.ComputeReevalCooldownSec(timingsMult);
                }
                return true;
            }

            AirStrike.Type strikeType = bestDecision.SelectedKind switch
            {
                AirOpsStrikeKind.Missile => AirStrike.Type.Missile,
                AirOpsStrikeKind.Sead => AirStrike.Type.SEAD,
                _ => AirStrike.Type.Bomb
            };

            AirStrike strike = new AirStrike
            {
                _type = strikeType,
                _airstrikeRadius = bestClusterRadiusNm * AirOpsReachMath.UnityPerNmi,
                _targetGeoPos = bestTargetGeoPos,
                _allowPartial = deck._allowPartialAirstrikes,
                _skipReadyUp = false,
                _allowLarge = true
            };
            strike._participatingAirBases.Add(airbase);
            strike._initialTargets.Add(bestSeed);

            AirOpsRuntimeState.MarkAtoPlanned(strike, bestReach.RequiresTanker, bestDecision.Reason, bestSeadRequest);
            tf._airStrikes.Add(strike);
            strike.init();

            if (bestReach.RequiresTanker)
            {
                EnableTankerRelianceOnStrike(strike);
                if (bestReach.NeedsEmbarkedTankerLaunch)
                {
                    TryLaunchEmbarkedTanker(bestTankerBase, bestTankerVtob, bestTankerLoadout, bestTankerSq, now);
                }
            }

            AirOpsRuntimeState.RecordPlannedStrike(airbase, now, bestDecision.SelectedKind, bestDecision.Reason);
            int remainingReady = CountRemainingStrikeAircraft(deck);
            float cooldownSec = bestDecision.CooldownTier == AirOpsCooldownTier.ScrubOrUnreachable
                ? bestDecision.CooldownSeconds
                : AirOpsStrikePlanMath.ComputeDynamicCooldownSec(bestDecision.CooldownTier, timingsMult, remainingReady, 4);
            nextAllowedTime = now + cooldownSec;

            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] {airbase.getUIDAndName()}: planned {strikeType} strike vs {bestSeed.DisplayNameShort} " +
                $"({bestDistNm:0} nmi, radius={bestClusterRadiusNm:0} nmi, tanker={bestReach.RequiresTanker}, cd={cooldownSec:0}s) — {bestDecision.Reason}");
            return true;
        }

        internal static void EnableTankerRelianceOnStrike(AirStrike strike)
        {
            if (strike == null || AirOpsRuntimeState.IsScriptedStrike(strike))
                return;
            if (strike._ownTaskforce == Globals._playerTaskforce)
                return;

            TacticalDoctrine doctrine = strike._attackFormation?.TacticalDoctrine;
            if (doctrine?.AircraftFuelRange != null)
                doctrine.AircraftFuelRange.Value = TacticalDoctrine.FuelRangeRule.AllowTankerReliance;

            if (strike._escortFighters != null)
            {
                for (int i = 0; i < strike._escortFighters.Count; i++)
                {
                    TacticalDoctrine escortDoc = strike._escortFighters[i]?.Formation?.TacticalDoctrine;
                    if (escortDoc?.AircraftFuelRange != null)
                        escortDoc.AircraftFuelRange.Value = TacticalDoctrine.FuelRangeRule.AllowTankerReliance;
                }
            }
        }

        internal static bool HasActiveOrPendingTanker(Taskforce tf, FlightDeck deck)
        {
            if (tf?._taskforceAircraft != null)
            {
                for (int i = 0; i < tf._taskforceAircraft.Count; i++)
                {
                    if (tf._taskforceAircraft[i] is Aircraft ac && !ac.IsDestroyed && ac._isInFlight &&
                        ac._obp?._aerialRefuelingEquipment != null && ac._obp._aerialRefuelingEquipment.CanTanker)
                    {
                        return true;
                    }
                }
            }

            if (deck?.FlightDeckTasks != null)
            {
                for (int i = 0; i < deck.FlightDeckTasks.Count; i++)
                {
                    FlightDeckTask t = deck.FlightDeckTasks[i];
                    if (t == null || t._isCancelled || t._isRTB || t.VehicleType == null)
                        continue;
                    if (t.VehicleType._unitRoles != null && t.VehicleType._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Tanker))
                        return true;
                    int li = t is PendingLaunchTask plt ? plt._loadoutIndex : (t._ltp != null ? t._ltp._loadoutIndex : -1);
                    if (li >= 0 && t.VehicleType.Loadouts != null && li < t.VehicleType.Loadouts.Count)
                    {
                        string ldName = t.VehicleType.Loadouts[li]?.Name ?? string.Empty;
                        if (!string.IsNullOrEmpty(ldName) && AerialRefuelingCapability.ForAircraft(t.VehicleType._fileName, ldName).CanTank)
                            return true;
                    }
                }
            }
            return false;
        }

        private static void TryLaunchEmbarkedTanker(
            ObjectBase tankerBase,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            Squadron squadron,
            double now)
        {
            if (tankerBase == null || vtob == null || loadout == null || squadron == null)
                return;
            if (tankerBase._taskforce == Globals._playerTaskforce || tankerBase._obp?._flightDeck == null)
                return;

            FlightDeck deck = tankerBase._obp._flightDeck;
            if (HasActiveOrPendingTanker(tankerBase._taskforce, deck))
                return;

            AirbaseAirOpsState state = AirOpsRuntimeState.GetOrCreateAirbaseState(tankerBase, now);
            if (state != null && (now - state.LastTankerRequestTime) < TankerRequestDebounceSec)
                return;

            float bearingDeg = deck._threatBearing <= 360f ? (deck._threatBearing + 180f) % 360f : 180f;
            float orbitNm = 20f;
            GeoPosition orbitPos = tankerBase._geoPosition.GeoOffsetByDistanceOnHeading(orbitNm, bearingDeg);
            orbitPos._height = TankerOrbitAltFt * FeetToUnityY;

            var ltp = new LaunchTaskParameters
            {
                _missionType = FlightDeckTask.MissionType.None,
                _launchCount = 1
            };
            ltp._waypoints.Add(orbitPos);

            PendingLaunchTask task = deck.createLaunchTask(vtob, loadout, squadron, squadron.Callsigns[0], ltp);
            if (task != null)
            {
                deck._flightDeckTasksToPrioritise.Add(task);
                if (state != null)
                    state.LastTankerRequestTime = now;
                AirOpsPlugin.Log?.LogInfo(
                    $"[AirOps] {tankerBase.getUIDAndName()}: prioritized embarked tanker {vtob.DisplayName} ({loadout.Name}) for tanker-extended strike.");
            }
        }

        private static void EvaluateContactSamThreat(
            ObjectBase contact,
            Vehicle track,
            ref AirOpsSamThreatTier maxTier,
            ref float maxSamRangeNm)
        {
            bool isIdentified = track.Identified.Value;
            bool isClassified = track.IsClassified;
            bool isCivilianOrAux = false;
            float idSamNm = 0f;
            bool esmHeavy = false;
            bool esmMedium = false;

            if (isIdentified && contact._obp != null)
            {
                idSamNm = ReadUnitSamMaxRangeNm(contact);
                isCivilianOrAux = contact._obp._isCivilian ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.RAS) ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.Transport) ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.Merchant) ||
                                  contact.HasRole(ObjectBaseParameters.UnitRoles.Passenger);
            }
            else if (isClassified)
            {
                isCivilianOrAux = contact is Vessel v && v.VP != null && v.VP._isCivilian;
            }

            // Honest ESM emitter classification from PlottingTable Vehicle only (no hidden silent radar peeks).
            if ((track.DetectingSensors & SensorSystem.SensorTypeSet.ESM) != 0)
            {
                string info = track.IncomingEmissionsInfo.Value;
                if (!string.IsNullOrEmpty(info))
                {
                    if (ContainsIgnoreCase(info, "SPY-1") || ContainsIgnoreCase(info, "Top Dome") ||
                        ContainsIgnoreCase(info, "Flap Lid") || ContainsIgnoreCase(info, "Tomb Stone") ||
                        ContainsIgnoreCase(info, "MPQ-53") || ContainsIgnoreCase(info, "30N6") ||
                        ContainsIgnoreCase(info, "SPG-62") || ContainsIgnoreCase(info, "S-300"))
                    {
                        esmHeavy = true;
                        if (maxSamRangeNm < AirOpsStrikePlanMath.HeavySamFallbackRangeNm)
                            maxSamRangeNm = AirOpsStrikePlanMath.HeavySamFallbackRangeNm;
                    }
                    else if (ContainsIgnoreCase(info, "Head Lights") || ContainsIgnoreCase(info, "Pop Group") ||
                             ContainsIgnoreCase(info, "Front Dome") || ContainsIgnoreCase(info, "SPG-51") ||
                             ContainsIgnoreCase(info, "SPG-55") || ContainsIgnoreCase(info, "Sea Dart") ||
                             ContainsIgnoreCase(info, "Peel Group"))
                    {
                        esmMedium = true;
                    }
                }
            }

            AirOpsSamThreatTier tier = AirOpsStrikePlanMath.ClassifyContactSamTier(
                isIdentified, isClassified, isCivilianOrAux, idSamNm, esmHeavy, esmMedium);
            if (tier > maxTier)
                maxTier = tier;
            if (idSamNm > maxSamRangeNm)
                maxSamRangeNm = idSamNm;
        }

        private static float ReadUnitSamMaxRangeNm(ObjectBase unit)
        {
            if (unit?.AmmunitionAmountDictionary == null)
                return 0f;

            float maxUnity = 0f;
            foreach (KeyValuePair<string, int> kv in unit.AmmunitionAmountDictionary)
            {
                if (kv.Value < 1)
                    continue;
                Ammunition ammo = unit.getAmmunitionByName(kv.Key);
                if (ammo?._ap != null && ammo._ap._type == Ammunition.Type.Missile &&
                    (ammo._ap._targetType == Ammunition.Target.AAW || ammo._ap._secondaryTargetType == Ammunition.Target.AAW) &&
                    ammo._ap._launchRangesInUnity.y > maxUnity)
                {
                    maxUnity = ammo._ap._launchRangesInUnity.y;
                }
            }
            return maxUnity * AirOpsReachMath.NmiPerUnity;
        }

        private static AirOpsTargetPriority EstimateTargetPriority(ObjectBase target, Vehicle track)
        {
            if (!track.Identified.Value)
                return target is Vessel ? AirOpsTargetPriority.Escort : AirOpsTargetPriority.Auxiliary;

            if (target.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Airfield) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.SAM) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.AAW))
            {
                return AirOpsTargetPriority.HighValue;
            }
            if (target.HasRole(ObjectBaseParameters.UnitRoles.ASuW) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.ASuW_VLR) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Port))
            {
                return AirOpsTargetPriority.MajorSurface;
            }
            if (target.HasRole(ObjectBaseParameters.UnitRoles.RAS) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Transport) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Merchant) ||
                target.HasRole(ObjectBaseParameters.UnitRoles.Passenger))
            {
                return AirOpsTargetPriority.Auxiliary;
            }
            return AirOpsTargetPriority.Escort;
        }

        private enum SupportLoadoutKind
        {
            Bomb,
            Missile,
            Sead,
            Jam
        }

        private static bool HasAvailableLoadoutKind(
            ObjectBase airbase,
            FlightDeck deck,
            bool isDark,
            SupportLoadoutKind kind,
            out VehicleTypeOnBoard foundVtob,
            out Loadout foundLoadout,
            out LoadoutReachProfile foundProfile)
        {
            foundVtob = null;
            foundLoadout = null;
            foundProfile = default;
            if (deck?._vehiclesOnBoard == null)
                return false;

            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;
                if (!IsPermittedForAirstrike(vtob))
                    continue;

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1)
                        continue;

                    bool match = kind switch
                    {
                        SupportLoadoutKind.Bomb => ld._loadoutCapabilities._hasBombs || ld._loadoutCapabilities._hasCluster,
                        SupportLoadoutKind.Missile => ld._loadoutCapabilities._hasAShM || ld._loadoutCapabilities.HasAGM,
                        SupportLoadoutKind.Sead => ld._loadoutCapabilities._hasARM,
                        SupportLoadoutKind.Jam => ld._loadoutCapabilities._hasJammer,
                        _ => false
                    };
                    if (!match)
                        continue;
                    if (isDark && kind == SupportLoadoutKind.Bomb &&
                        LoadoutSummary.HasNightDegradedBombing(ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini, ld))
                        continue;

                    if (AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(airbase, vtob, ld, out LoadoutReachProfile prof))
                    {
                        foundVtob = vtob;
                        foundLoadout = ld;
                        foundProfile = prof;
                        return true;
                    }
                }
            }
            return false;
        }

        private struct TankerLaunchOption
        {
            public ObjectBase Base;
            public VehicleTypeOnBoard Vtob;
            public Loadout Loadout;
            public Squadron Squadron;
        }

        private static void EvaluateDeckCapabilities(
            ObjectBase airbase,
            FlightDeck deck,
            Taskforce tf,
            float targetDistNm,
            bool isDark,
            out bool hasBomb,
            out AirOpsReachResult bombReach,
            out TankerLaunchOption bombTanker,
            out bool hasMissile,
            out float maxMissileStandoffNm,
            out AirOpsReachResult missileReach,
            out TankerLaunchOption missileTanker,
            out bool hasArm,
            out float maxArmRangeNm,
            out int seadAircraftCount,
            out AirOpsReachResult seadReach,
            out TankerLaunchOption seadTanker)
        {
            hasBomb = false;
            bombReach = default;
            bombTanker = default;
            hasMissile = false;
            maxMissileStandoffNm = 0f;
            missileReach = default;
            missileTanker = default;
            hasArm = false;
            maxArmRangeNm = 0f;
            seadAircraftCount = 0;
            seadReach = default;
            seadTanker = default;

            if (deck?._vehiclesOnBoard == null)
                return;

            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    continue;
                if (!IsPermittedForAirstrike(vtob))
                    continue;

                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1)
                        continue;

                    if (!AirOpsFuelAndReachHelper.TryEvaluateLoadoutProfile(airbase, vtob, ld, out LoadoutReachProfile prof))
                        continue;

                    bool airborneTanker = false;
                    bool embarkedTanker = false;
                    float offloadKg = 0f;
                    ObjectBase tBase = null;
                    VehicleTypeOnBoard tVtob = null;
                    Loadout tLoadout = null;
                    Squadron tSq = null;

                    float usableNm = AirOpsReachMath.ComputeUsableCombatRadiusNm(prof.OrganicCombatRadiusNm);
                    if (prof.CanReceiveRefuel && targetDistNm > usableNm)
                    {
                        AirOpsFuelAndReachHelper.FindCompatibleTankerSupport(
                            tf, prof.ReceiverEquipment,
                            out airborneTanker, out embarkedTanker, out offloadKg,
                            out tBase, out tVtob, out tLoadout, out tSq);
                    }

                    bool isBomb = (ld._loadoutCapabilities._hasBombs || ld._loadoutCapabilities._hasCluster) &&
                                  (!isDark || !LoadoutSummary.HasNightDegradedBombing(ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini, ld));
                    bool isMissile = ld._loadoutCapabilities._hasAShM || ld._loadoutCapabilities.HasAGM;
                    bool isArm = ld._loadoutCapabilities._hasARM;

                    if (isBomb)
                    {
                        var r = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, prof.OrganicCombatRadiusNm, 0f,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            prof.CruiseFuelKgPerNm, packageCount: 2, oneWayOrganicReachNm: prof.OneWayOrganicReachNm));
                        if (r.IsReachable && (!hasBomb || (!r.RequiresTanker && bombReach.RequiresTanker)))
                        {
                            hasBomb = true;
                            bombReach = r;
                            bombTanker = r.NeedsEmbarkedTankerLaunch
                                ? new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq }
                                : default;
                        }
                    }

                    if (isMissile)
                    {
                        var r = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, prof.OrganicCombatRadiusNm, prof.MaxStandoffWeaponNm,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            prof.CruiseFuelKgPerNm, packageCount: 2, oneWayOrganicReachNm: prof.OneWayOrganicReachNm));
                        if (r.IsReachable && (!hasMissile || prof.MaxStandoffWeaponNm > maxMissileStandoffNm))
                        {
                            hasMissile = true;
                            maxMissileStandoffNm = prof.MaxStandoffWeaponNm;
                            missileReach = r;
                            missileTanker = r.NeedsEmbarkedTankerLaunch
                                ? new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq }
                                : default;
                        }
                    }

                    if (isArm)
                    {
                        var r = AirOpsReachMath.EvaluateStrikeReach(new AirOpsReachInput(
                            targetDistNm, prof.OrganicCombatRadiusNm, prof.MaxArmRangeNm,
                            prof.CanReceiveRefuel, airborneTanker, embarkedTanker, offloadKg,
                            prof.CruiseFuelKgPerNm, packageCount: 2, oneWayOrganicReachNm: prof.OneWayOrganicReachNm));
                        if (r.IsReachable)
                        {
                            hasArm = true;
                            seadAircraftCount += Mathf.Min(vtob.Numbers, ld.Available.Value);
                            if (prof.MaxArmRangeNm > maxArmRangeNm)
                            {
                                maxArmRangeNm = prof.MaxArmRangeNm;
                                seadReach = r;
                                seadTanker = r.NeedsEmbarkedTankerLaunch
                                    ? new TankerLaunchOption { Base = tBase, Vtob = tVtob, Loadout = tLoadout, Squadron = tSq }
                                    : default;
                            }
                        }
                    }
                }
            }
        }

        private static bool IsPermittedForAirstrike(VehicleTypeOnBoard vtob)
        {
            if (vtob._permittedUsages == null || vtob._permittedUsages.Count == 0)
                return true;
            if (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None))
                return false;
            return vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) ||
                   vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.Airstrike);
        }

        private static int CountRemainingStrikeAircraft(FlightDeck deck)
        {
            if (deck?._vehiclesOnBoard == null)
                return 0;

            int count = 0;
            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[i];
                if (vtob != null && vtob._objectType == ObjectBase.ObjectType.Aircraft && vtob._type != VehicleType.Helicopter &&
                    IsPermittedForAirstrike(vtob))
                {
                    count += vtob.Numbers;
                }
            }
            return count;
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            return haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
