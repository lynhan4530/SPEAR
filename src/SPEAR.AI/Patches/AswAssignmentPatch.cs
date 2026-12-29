#nullable disable
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Replaces Taskforce.CheckASWAssignment() and UnitFormation.CheckASWAssignment() with
    /// taskforce-scoped, strictly zero-GC assignment across Air, Helo, Vessel, and Submarine pools:
    /// - Priority: ASW Helicopter -> MPA Aircraft -> Screen Vessel -> Friendly Submarine.
    /// - Excludes carriers/CVS/CVL/ASuW_VLR, AEW, tanker, fighter/CAP, active strike-loaded
    ///   non-MPA aircraft, SSBN/SSB, evading, RTB/Bingo, and player-commanded/overridden units.
    /// - Caps investigators at 1-2 per submarine track per taskforce.
    /// - Ranks distance strictly using PlottingTable.LocalVehicles KnownUnityPosition.
    /// - Zero reads or writes of cross-taskforce target._ai._enemiesInvestigatingThisUnit.
    /// </summary>
    [HarmonyPatch]
    internal static class AswAssignmentPatch
    {
        private const float FormationAswMaxRangeSqUnity =
            (AiAswAssignmentMath.FormationAswMaxRangeNm * AiAswMath.UnityPerNmi) *
            (AiAswAssignmentMath.FormationAswMaxRangeNm * AiAswMath.UnityPerNmi);

        private static readonly AccessTools.FieldRef<UnitFormation, Taskforce> RefFormationTaskforce =
            AccessTools.FieldRefAccess<UnitFormation, Taskforce>("_taskforce");

        private static readonly List<int> _tmpStaleUnits = new List<int>(32);

        [HarmonyPatch(typeof(Taskforce), nameof(Taskforce.CheckASWAssignment))]
        [HarmonyPrefix]
        private static bool TaskforceCheckAswAssignmentPrefix(Taskforce __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            if (!Globals._allowEnemyUnitsAttackPlayer || __instance == Globals._playerTaskforce || __instance.IsCivilian)
                return false;

            PlottingTable table = __instance.PlottingTable;
            if (table?.LocalVehicles == null)
                return false;

            PruneStaleAssignments(__instance, table);

            int idleEligibleCount = CountEligibleTaskforceAssets(__instance);
            if (idleEligibleCount <= 0)
                return false;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase target = kv.Key;
                Vehicle veh = kv.Value;
                if (!IsValidSubmarineTrack(__instance, target, veh, out Vector3 knownPos))
                    continue;

                RelationsState rel = veh.CurrentRelationship();
                bool isConfirmedHostile = rel == RelationsState.Hostile;
                int currentCount = AiAswRuntimeState.GetTaskforceInvestigatorCount(__instance, target.UniqueID);

                while (AiAswAssignmentMath.CanAssignMoreInvestigators(
                    currentCount,
                    isConfirmedHostile,
                    idleEligibleCount >= 2))
                {
                    ObjectBase best = FindBestTaskforceCandidate(__instance, knownPos);
                    if (best == null)
                        break;

                    if (!ApplyAssignment(__instance, target, veh, best))
                        break;

                    currentCount++;
                    idleEligibleCount--;
                    if (idleEligibleCount <= 0)
                        return false;
                }
            }

            return false;
        }

        [HarmonyPatch(typeof(UnitFormation), nameof(UnitFormation.CheckASWAssignment))]
        [HarmonyPrefix]
        private static bool UnitFormationCheckAswAssignmentPrefix(UnitFormation __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefFormationTaskforce == null)
                return true;

            Taskforce tf = RefFormationTaskforce(__instance);
            if (tf == null || !Globals._allowEnemyUnitsAttackPlayer || tf == Globals._playerTaskforce || tf.IsCivilian)
                return false;

            PlottingTable table = tf.PlottingTable;
            if (table?.LocalVehicles == null || __instance.Stations == null || __instance.Stations.Count == 0)
                return false;

            PruneStaleAssignments(tf, table);

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase target = kv.Key;
                Vehicle veh = kv.Value;
                if (!IsValidSubmarineTrack(tf, target, veh, out Vector3 knownPos))
                    continue;

                int inRangeEligible = CountEligibleFormationAssetsInRange(__instance, knownPos);
                if (inRangeEligible <= 0)
                    continue;

                RelationsState rel = veh.CurrentRelationship();
                bool isConfirmedHostile = rel == RelationsState.Hostile;
                int currentCount = AiAswRuntimeState.GetTaskforceInvestigatorCount(tf, target.UniqueID);

                while (AiAswAssignmentMath.CanAssignMoreInvestigators(
                    currentCount,
                    isConfirmedHostile,
                    inRangeEligible >= 2))
                {
                    ObjectBase best = FindBestFormationCandidate(__instance, knownPos);
                    if (best == null)
                        break;

                    if (!ApplyAssignment(tf, target, veh, best))
                        break;

                    currentCount++;
                    inRangeEligible--;
                    if (inRangeEligible <= 0)
                        break;
                }
            }

            return false;
        }

        private static bool IsValidSubmarineTrack(Taskforce tf, ObjectBase target, Vehicle veh, out Vector3 knownPos)
        {
            knownPos = Vector3.zero;
            if (tf == null || target == null || target.IsDestroyed || !(target is Submarine) || target._taskforce == null)
                return false;
            if (target._taskforce == tf || tf.RelationshipTo(target._taskforce) == RelationsState.Friendly)
                return false;
            if (veh == null || !veh.KnownUnityPosition.HasValue)
                return false;

            RelationsState rel = veh.CurrentRelationship();
            if (rel == RelationsState.Friendly || rel == RelationsState.Neutral)
                return false;

            knownPos = veh.KnownUnityPosition.Value;
            return IsFinite(knownPos.x) && IsFinite(knownPos.y) && IsFinite(knownPos.z);
        }

        private static void PruneStaleAssignments(Taskforce tf, PlottingTable table)
        {
            _tmpStaleUnits.Clear();
            PruneUnitList(tf, table, tf._taskforceHelicopters);
            PruneUnitList(tf, table, tf._taskforceAircraft);
            PruneUnitList(tf, table, tf._taskforceVessels);
            PruneUnitList(tf, table, tf._taskforceSubmarines);

            for (int i = 0; i < _tmpStaleUnits.Count; i++)
                AiAswRuntimeState.ClearUnitAswAssignment(_tmpStaleUnits[i]);
            _tmpStaleUnits.Clear();
        }

        private static void PruneUnitList(Taskforce tf, PlottingTable table, List<ObjectBase> units)
        {
            if (units == null)
                return;

            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase unit = units[i];
                if (unit == null)
                    continue;
                int uid = unit.UniqueID;
                if (!AiAswRuntimeState.TryGetUnitAssignedTarget(uid, out int targetUid))
                    continue;

                if (unit.IsDestroyed || !unit.HasControl || unit.IsPlayerObject || unit._playerCommandOverride ||
                    !IsAirborneIfAirUnit(unit) || IsEvadingOrRtb(unit))
                {
                    _tmpStaleUnits.Add(uid);
                    continue;
                }

                // Check if the assigned target still exists as a plotted submarine contact in this taskforce.
                bool stillTracked = false;
                if (unit._ai?._contactsToInvestigate != null)
                {
                    List<ObjectBase> list = unit._ai._contactsToInvestigate;
                    for (int c = list.Count - 1; c >= 0; c--)
                    {
                        ObjectBase obj = list[c];
                        if (obj == null || obj.IsDestroyed)
                        {
                            list.RemoveAt(c);
                            continue;
                        }
                        if (obj.UniqueID == targetUid &&
                            table.LocalVehicles.TryGetValue(obj, out Vehicle v) &&
                            v != null &&
                            v.KnownUnityPosition.HasValue &&
                            v.CurrentRelationship() != RelationsState.Friendly &&
                            v.CurrentRelationship() != RelationsState.Neutral)
                        {
                            stillTracked = true;
                        }
                        else if (obj.UniqueID == targetUid)
                        {
                            list.RemoveAt(c);
                        }
                    }
                }

                if (!stillTracked)
                    _tmpStaleUnits.Add(uid);
            }
        }

        private static int CountEligibleTaskforceAssets(Taskforce tf)
        {
            int count = 0;
            count += CountEligibleInList(tf._taskforceHelicopters, allowFormationAswAir: true);
            count += CountEligibleInList(tf._taskforceAircraft, allowFormationAswAir: true);
            count += CountEligibleInList(tf._taskforceVessels, allowFormationAswAir: false);
            count += CountEligibleInList(tf._taskforceSubmarines, allowFormationAswAir: false);
            return count;
        }

        private static int CountEligibleInList(List<ObjectBase> units, bool allowFormationAswAir)
        {
            if (units == null)
                return 0;

            int count = 0;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase unit = units[i];
                if (!CanTaskforceConsiderUnit(unit, allowFormationAswAir))
                    continue;
                AswCandidateFacts facts = BuildCandidateFacts(unit, 0f);
                if (AiAswAssignmentMath.ClassifyCandidate(in facts) != AswAssetClass.None)
                    count++;
            }
            return count;
        }

        private static int CountEligibleFormationAssetsInRange(UnitFormation formation, Vector3 knownSubPos)
        {
            var stations = formation.Stations;
            int count = 0;
            for (int i = 0; i < stations.Count; i++)
            {
                Station st = stations[i];
                if (!CanFormationConsiderStation(st))
                    continue;
                float distSq = (st.UnitObject.transform.position - knownSubPos).sqrMagnitude;
                if (distSq > FormationAswMaxRangeSqUnity)
                    continue;
                AswCandidateFacts facts = BuildCandidateFacts(st.UnitObject, distSq);
                if (AiAswAssignmentMath.ClassifyCandidate(in facts) != AswAssetClass.None)
                    count++;
            }
            return count;
        }

        private static ObjectBase FindBestTaskforceCandidate(Taskforce tf, Vector3 knownSubPos)
        {
            ObjectBase bestUnit = null;
            AswAssetClass bestClass = AswAssetClass.None;
            float bestDistSq = float.MaxValue;
            int bestUid = int.MaxValue;

            // Priority sweep order is handled by AiAswAssignmentMath.Outranks (Helo -> MPA -> Vessel -> Sub).
            ConsiderList(tf._taskforceHelicopters, knownSubPos, allowFormationAswAir: true, ref bestUnit, ref bestClass, ref bestDistSq, ref bestUid);
            ConsiderList(tf._taskforceAircraft, knownSubPos, allowFormationAswAir: true, ref bestUnit, ref bestClass, ref bestDistSq, ref bestUid);
            ConsiderList(tf._taskforceVessels, knownSubPos, allowFormationAswAir: false, ref bestUnit, ref bestClass, ref bestDistSq, ref bestUid);
            ConsiderList(tf._taskforceSubmarines, knownSubPos, allowFormationAswAir: false, ref bestUnit, ref bestClass, ref bestDistSq, ref bestUid);
            return bestUnit;
        }

        private static void ConsiderList(
            List<ObjectBase> units,
            Vector3 knownSubPos,
            bool allowFormationAswAir,
            ref ObjectBase bestUnit,
            ref AswAssetClass bestClass,
            ref float bestDistSq,
            ref int bestUid)
        {
            if (units == null)
                return;

            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase unit = units[i];
                if (!CanTaskforceConsiderUnit(unit, allowFormationAswAir))
                    continue;

                float distSq = (unit.transform.position - knownSubPos).sqrMagnitude;
                AswCandidateFacts facts = BuildCandidateFacts(unit, distSq);
                AswAssetClass cls = AiAswAssignmentMath.ClassifyCandidate(in facts);
                if (AiAswAssignmentMath.Outranks(cls, distSq, unit.UniqueID, bestClass, bestDistSq, bestUid))
                {
                    bestUnit = unit;
                    bestClass = cls;
                    bestDistSq = distSq;
                    bestUid = unit.UniqueID;
                }
            }
        }

        private static ObjectBase FindBestFormationCandidate(UnitFormation formation, Vector3 knownSubPos)
        {
            ObjectBase bestUnit = null;
            AswAssetClass bestClass = AswAssetClass.None;
            float bestDistSq = float.MaxValue;
            int bestUid = int.MaxValue;

            var stations = formation.Stations;
            for (int i = 0; i < stations.Count; i++)
            {
                Station st = stations[i];
                if (!CanFormationConsiderStation(st))
                    continue;

                ObjectBase unit = st.UnitObject;
                float distSq = (unit.transform.position - knownSubPos).sqrMagnitude;
                if (distSq > FormationAswMaxRangeSqUnity)
                    continue;

                AswCandidateFacts facts = BuildCandidateFacts(unit, distSq);
                AswAssetClass cls = AiAswAssignmentMath.ClassifyCandidate(in facts);
                if (AiAswAssignmentMath.Outranks(cls, distSq, unit.UniqueID, bestClass, bestDistSq, bestUid))
                {
                    bestUnit = unit;
                    bestClass = cls;
                    bestDistSq = distSq;
                    bestUid = unit.UniqueID;
                }
            }

            return bestUnit;
        }

        private static bool CanTaskforceConsiderUnit(ObjectBase unit, bool allowFormationAswAir)
        {
            if (unit == null || unit.IsDestroyed || !unit.HasControl || unit.IsPlayerObject || unit._playerCommandOverride)
                return false;

            if (unit.Formation == null)
                return true;

            Station st = unit.FormationStation;
            if (st == null || st.UnitActsIndependently.Value)
                return true;

            if (allowFormationAswAir)
                return st.Role == StationRole.HeloASW || st.Role == StationRole.MPA;

            return false;
        }

        private static bool CanFormationConsiderStation(Station st)
        {
            if (st?.UnitObject == null || st.Disabled)
                return false;

            ObjectBase unit = st.UnitObject;
            if (unit.IsDestroyed || !unit.HasControl || unit.IsPlayerObject || unit._playerCommandOverride)
                return false;

            if (unit is Helicopter)
                return st.Role == StationRole.HeloASW || st.Role == StationRole.ASW || st.Role == StationRole.Default;

            if (unit is Aircraft)
                return st.Role == StationRole.MPA || st.Role == StationRole.ASW;

            if (unit is Vessel)
                return st.Role == StationRole.ASW;

            if (unit is Submarine)
                return st.Role == StationRole.BattlegroupSSN || st.Role == StationRole.ASW;

            return false;
        }

        private static bool ApplyAssignment(Taskforce tf, ObjectBase target, Vehicle veh, ObjectBase unit)
        {
            if (tf == null || target == null || unit?._ai == null)
                return false;

            if (!AiAswRuntimeState.TryAssignInvestigator(tf, target.UniqueID, unit.UniqueID))
                return false;

            if (unit._ai._contactsToInvestigate != null && !unit._ai._contactsToInvestigate.Contains(target))
                unit._ai._contactsToInvestigate.Add(target);

            // For unknown contacts, let aircraft/helo VID smoothly via plotted position.
            if (veh != null && veh.CurrentRelationship() == RelationsState.Unknown &&
                unit is Aircraft && unit._ai._objectToIdentify == null && unit._ai._objectToClassify == null)
            {
                unit._ai._objectToIdentify = target;
            }
            // For standalone airborne ASW helo/MPA pouncers on a hostile/confirmed track with no active
            // waypoint (or distant waypoint), steer to the plotted datum at surface-level y=0 (never
            // copy a submarine's negative submerged depth into an aircraft/helo waypoint!).
            else if (veh != null && veh.KnownUnityPosition.HasValue &&
                     (unit is Helicopter || unit is Aircraft) &&
                     (unit.Formation == null || unit.FormationStation == null || unit.FormationStation.UnitActsIndependently.Value))
            {
                Vector3 datumLocal = veh.KnownUnityPosition.Value;
                float minSafeAlt = unit is Helicopter ? 0.907142f : 4.53571f; // >= 200 ft helo, >= 1000 ft fixed-wing MPA
                float desiredAlt = unit.DesiredAltitude != null ? unit.DesiredAltitude.Value : 0f;
                float currentAlt = unit.transform.position.y;
                float safeAlt = desiredAlt > currentAlt ? desiredAlt : currentAlt;
                datumLocal.y = safeAlt > minSafeAlt ? safeAlt : minSafeAlt;
                GeoPosition datum = Utils.worldPositionFromUnityToLongLat(datumLocal, Globals._currentCenterTile);
                if (unit.GetNumberOfWaypoints() == 0)
                {
                    unit.setWaypointTask(datum, "ASW_Datum", WaypointData.WaypointHeightState.Current);
                }
                else
                {
                    Vector3 wpLocal = Utils.longLatToLocalV3(unit.GetCurrentActiveWaypointGeoPos(), Globals._currentCenterTile);
                    float dx = wpLocal.x - datumLocal.x;
                    float dz = wpLocal.z - datumLocal.z;
                    const float maxOffsetUnity = 5f * AiAswMath.UnityPerNmi;
                    if (dx * dx + dz * dz > maxOffsetUnity * maxOffsetUnity)
                    {
                        unit.RemoveWaypoints();
                        unit.setWaypointTask(datum, "ASW_Datum", WaypointData.WaypointHeightState.Current);
                    }
                }
            }

            return true;
        }

        private static AswCandidateFacts BuildCandidateFacts(ObjectBase unit, float distSq)
        {
            bool isHelo = unit is Helicopter;
            bool isAc = unit is Aircraft;
            bool isVessel = unit is Vessel;
            bool isSub = unit is Submarine;

            bool isAirborne = true;
            if (unit is Helicopter h)
                isAirborne = h._isInFlight;
            else if (unit is Aircraft a)
                isAirborne = a._isInFlight;

            List<ObjectBaseParameters.UnitRoles> roles = unit._obp?._unitRoles;
            bool isCarrierOrHvu = HasRole(roles, ObjectBaseParameters.UnitRoles.Carrier) ||
                                  HasRole(roles, ObjectBaseParameters.UnitRoles.CVS) ||
                                  HasRole(roles, ObjectBaseParameters.UnitRoles.CVL) ||
                                  HasRole(roles, ObjectBaseParameters.UnitRoles.ASuW_VLR);
            bool isAew = HasRole(roles, ObjectBaseParameters.UnitRoles.AEW);
            bool isTanker = HasRole(roles, ObjectBaseParameters.UnitRoles.Tanker);
            bool isFighterOrCap = HasRole(roles, ObjectBaseParameters.UnitRoles.Fighter);
            bool isMpa = HasRole(roles, ObjectBaseParameters.UnitRoles.MPA);
            bool isMpaOrAsw = isMpa || HasRole(roles, ObjectBaseParameters.UnitRoles.ASW);
            bool isAttackSub = HasRole(roles, ObjectBaseParameters.UnitRoles.SS) ||
                               HasRole(roles, ObjectBaseParameters.UnitRoles.SSN) ||
                               HasRole(roles, ObjectBaseParameters.UnitRoles.SSG) ||
                               HasRole(roles, ObjectBaseParameters.UnitRoles.SSGN);

            bool hasHullSonar = unit._obp?._sonarSystems != null && unit._obp._sonarSystems.Count > 0;
            bool hasDippingOrTowed = unit.HasTowedSonar();
            bool hasSonar = hasHullSonar || hasDippingOrTowed;
            bool hasSonobuoys = (isHelo || isAc) && AswMaritimePatrolPatch.HasAnySonobuoy(unit);
            bool hasAswOrdnance = HasAswOrdnance(unit);
            bool hasActiveStrikeLoadout = (isAc || isHelo) && HasActiveStrikeLoadout(unit);

            bool alreadyInvestigating =
                AiAswRuntimeState.IsUnitAssignedToAsw(unit.UniqueID) ||
                (unit._ai?._contactsToInvestigate != null && unit._ai._contactsToInvestigate.Count > 0);

            bool isEvading = IsEvading(unit);
            bool isRtbOrBingo = IsRtbOrBingo(unit);
            bool isBusyHigher = IsBusyHigherPriority(unit);

            return new AswCandidateFacts(
                unit.UniqueID,
                isHelo,
                isAc,
                isVessel,
                isSub,
                isAlive: !unit.IsDestroyed,
                hasControl: unit.HasControl,
                isPlayerObject: unit.IsPlayerObject,
                isPlayerOverride: unit._playerCommandOverride,
                isAirborne: isAirborne,
                isEvading: isEvading,
                isRtbOrBingo: isRtbOrBingo,
                isBusyHigherPriority: isBusyHigher,
                alreadyInvestigating: alreadyInvestigating,
                isCarrierOrHighValueRole: isCarrierOrHvu,
                isAewRole: isAew,
                isTankerRole: isTanker,
                isFighterOrCapRole: isFighterOrCap,
                isMpaOrAswRole: isMpaOrAsw,
                isMpaRole: isMpa,
                isAttackSubRole: isAttackSub,
                hasActiveStrikeLoadout: hasActiveStrikeLoadout,
                hasSonar: hasSonar,
                hasDippingOrTowedSonar: hasDippingOrTowed,
                hasSonobuoys: hasSonobuoys,
                hasAswOrdnance: hasAswOrdnance,
                distanceSqUnity: distSq);
        }

        private static bool HasRole(List<ObjectBaseParameters.UnitRoles> roles, ObjectBaseParameters.UnitRoles role)
        {
            if (roles == null)
                return false;
            for (int i = 0; i < roles.Count; i++)
            {
                if (roles[i] == role)
                    return true;
            }
            return false;
        }

        private static bool HasAswOrdnance(ObjectBase unit)
        {
            if (unit?.AmmunitionNameToAmmunitionDictionary == null)
                return false;
            foreach (KeyValuePair<string, Ammunition> kv in unit.AmmunitionNameToAmmunitionDictionary)
            {
                AmmunitionParameters ap = kv.Value?._ap;
                if (ap == null)
                    continue;
                if (ap._subType == Ammunition.Type.Torpedo ||
                    ap._subType == Ammunition.Type.ASROC ||
                    ap._subType == Ammunition.Type.RBU ||
                    ap._subType == Ammunition.Type.AirDepthCharge)
                {
                    if (unit.getAmmunitionAmountByName(kv.Key) > 0)
                        return true;
                }
            }
            return false;
        }

        private static bool HasActiveStrikeLoadout(ObjectBase unit)
        {
            if (unit?.AmmunitionNameToAmmunitionDictionary == null)
                return false;
            foreach (KeyValuePair<string, Ammunition> kv in unit.AmmunitionNameToAmmunitionDictionary)
            {
                AmmunitionParameters ap = kv.Value?._ap;
                if (ap == null || unit.getAmmunitionAmountByName(kv.Key) <= 0)
                    continue;
                if (ap._subType == Ammunition.Type.Bomb ||
                    ap._subType == Ammunition.Type.Cluster ||
                    ap._subType == Ammunition.Type.AerialRocket)
                {
                    return true;
                }
                if (ap._subType == Ammunition.Type.Missile &&
                    (ap._targetType == Ammunition.Target.ASuW || (ap._landAttack != null && ap._landAttack.Count > 0)))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsEvading(ObjectBase unit)
        {
            IState s = unit?.StateMachine?.CurrentState;
            if (s == null)
                return false;
            return s is VesselStates.TorpedoEvasion ||
                   s is SubmarineStates.TorpedoEvasion ||
                   s is AircraftStates.AdvancedMissileEvasion ||
                   s is AircraftStates.DefendAgainstFighter ||
                   s is HeloMissileEvasion;
        }

        private static bool IsRtbOrBingo(ObjectBase unit)
        {
            if (unit == null)
                return false;
            Order order = unit.CurrentOrder?.Value;
            if (order != null && Order.IsFlightDeckRecoveryOrder(order.OrderType))
                return true;

            IState s = unit.StateMachine?.CurrentState;
            if (s == null)
                return false;
            return s is AircraftStates.BingoFuel ||
                   s is AircraftStates.Winchester ||
                   s is AircraftStates.ReturnToBase ||
                   s is HelicopterStates.BingoFuel ||
                   s is HelicopterStates.Winchester ||
                   s is HelicopterStates.ReturnToBase;
        }

        private static bool IsEvadingOrRtb(ObjectBase unit)
        {
            return IsEvading(unit) || IsRtbOrBingo(unit);
        }

        private static bool IsAirborneIfAirUnit(ObjectBase unit)
        {
            if (unit is Helicopter h)
                return h._isInFlight;
            if (unit is Aircraft a)
                return a._isInFlight;
            return true;
        }

        private static bool IsBusyHigherPriority(ObjectBase unit)
        {
            IState s = unit?.StateMachine?.CurrentState;
            if (s == null)
                return false;

            if (s is VesselStates.AvoidingCollision ||
                s is VesselStates.CounterLaunch ||
                s is SubmarineStates.AvoidingCollision ||
                s is SubmarineStates.CounterLaunch ||
                s is SubmarineStates.BuildContactSolution ||
                s is AircraftStates.AerialRefueling ||
                s is AircraftStates.TankerAnchor ||
                s is AircraftStates.AirborneEarlyWarningOrbit ||
                s is AircraftStates.AirborneEarlyWarningLine)
            {
                return true;
            }

            if (unit is Submarine sub && sub.CurrentOrder?.Value?.OrderType == Order.Type.Attack)
                return true;

            return false;
        }

        private static bool IsFinite(float v)
        {
            return !float.IsNaN(v) && !float.IsInfinity(v);
        }
    }
}
