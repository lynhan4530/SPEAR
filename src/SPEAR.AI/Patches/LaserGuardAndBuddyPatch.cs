#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.Patches;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// 1. Replaces vanilla Aligning.onFixedUpdate() Laser Guard 180-deg overfly allowance
    ///    with pod-masking-safe standoff orbit geometry keeping targets outside the 12-deg
    ///    ventral fuselage/wing mask (IsAirborneLaserPodMasked) and within operable pod range.
    ///    Applies to both AI and player self-designators while never overriding explicit
    ///    PlayerOverride manual course orders.
    /// 2. Coordinates AI buddy-lasing via HighlightWithLaserTask when an AI striker lacks
    ///    an operable self-designator: same AirStrike/formation wingman first, then nearby
    ///    non-player AI aircraft/helicopters with a spare operable pod. Strictly excludes
    ///    player units, evading/RTB/Bingo aircraft, and self-designators.
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class LaserGuardAndBuddyPatch
    {
        private const double BuddyAssignCooldownSec = 2.0;
        private const double BuddyReleaseGraceSec = 8.0;

        private struct BuddyAssignment
        {
            public int BuddyUnitId;
            public int TargetUnitId;
            public ObjectBase TargetObject;
            public SensorSystemLaserDesignator Pod;
            public double LastWeaponSeenTime;
        }

        private static readonly Dictionary<int, BuddyAssignment> _buddyAssignments = new Dictionary<int, BuddyAssignment>(16);
        private static readonly Dictionary<int, double> _lastBuddySearchTime = new Dictionary<int, double>(32);
        private static readonly List<ObjectBase> _candidateScratch = new List<ObjectBase>(32);
        private static readonly List<bool> _sameGroupScratch = new List<bool>(32);
        private static double _lastGlobalTime = -1.0;

        private static readonly AccessTools.FieldRef<WeaponSystem, SensorSystemLaserDesignator> RefEngageLaserDesignator =
            AccessTools.FieldRefAccess<WeaponSystem, SensorSystemLaserDesignator>("_engageLaserDesignator");

        internal static void Reset()
        {
            _buddyAssignments.Clear();
            _lastBuddySearchTime.Clear();
            _candidateScratch.Clear();
            _sameGroupScratch.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void RemoveUnit(int unitId)
        {
            _buddyAssignments.Remove(unitId);
            _lastBuddySearchTime.Remove(unitId);
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. Non-overfly Laser Guard standoff geometry (AI + player self-designators)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aligning), nameof(Aligning.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool AligningOnFixedUpdatePrefix(Aligning __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance._aircraft == null)
                return true;

            Aircraft ac = __instance._aircraft;
            if (ac._alignmentTasks == null || ac._alignmentTasks.Count < 1)
                return true;

            AlignUnitToTarget task = ac._alignmentTasks[ac._alignmentTasks.Count - 1];
            if (task == null || !IsLaserGuardTask(task))
                return true;

            // Never override explicit PlayerOverride manual course orders.
            if (ac.IsPlayerObject && (ac._playerCommandOverride || ac.StateMachine?.CurrentState is PlayerOverride))
                return true;

            if (__instance.currentAlignment != task)
                __instance.currentAlignment = task;

            task.AlignUnit();
            ac.Motioncontroller._gunTracking = false;

            float maxPodRangeU = ac.BestOperableLaserDesignatorRange();
            if (maxPodRangeU <= 1f)
                return false;

            Vector3 targetPos = task._targetObject != null ? task._targetObject.transform.position : task._targetPosition;
            Vector3 ownPos = ac.transform.position;
            Vector3 toTarget = targetPos - ownPos;
            float localDirY = toTarget.sqrMagnitude > 1e-6f
                ? ac.transform.InverseTransformDirection(toTarget.normalized).y
                : 0f;

            Vector3 prefDir = ResolvePreferredExitDirection(ac);
            LaserGuardOrbitResult orbit = AiWeatherStrikeMath.ComputeLaserGuardStandoffOrbit(
                ownX: ownPos.x * SpearUnits.MetersPerUnity,
                ownAltMeters: ownPos.y * SpearUnits.MetersPerUnity,
                ownZ: ownPos.z * SpearUnits.MetersPerUnity,
                fwdX: ac.transform.forward.x,
                fwdZ: ac.transform.forward.z,
                prefX: prefDir.x,
                prefZ: prefDir.z,
                targetX: targetPos.x * SpearUnits.MetersPerUnity,
                targetAltMeters: targetPos.y * SpearUnits.MetersPerUnity,
                targetZ: targetPos.z * SpearUnits.MetersPerUnity,
                maxPodRangeMeters: maxPodRangeU * SpearUnits.MetersPerUnity,
                currentLocalDirY: localDirY,
                lookaheadMeters: AiWeatherStrikeMath.LaserGuardLookaheadMeters);

            if (!orbit.Valid)
                return false;

            ac.Motioncontroller.commandPositionOverride = true;
            ac.Motioncontroller.CommandPosition = new Vector3(
                orbit.SteerX * SpearUnits.UnityPerMeter,
                ownPos.y,
                orbit.SteerZ * SpearUnits.UnityPerMeter);
            return false;
        }

        private static bool IsLaserGuardTask(AlignUnitToTarget task)
        {
            if (task != null && task._isGuidingWeapon && task._guidedWeapon != null)
                return task._guidedWeapon.IsSelfDesignatedLaserShot;
            return false;
        }

        private static Vector3 ResolvePreferredExitDirection(Aircraft ac)
        {
            Vector3 ownPos = ac.transform.position;
            if (ac.IsPlayerObject && ac.HasWaypoints())
            {
                Vector3 wp = ac.GetCurrentActiveWaypointGeoPos().ToUnity();
                return new Vector3(wp.x - ownPos.x, 0f, wp.z - ownPos.z);
            }
            if (!ac.IsPlayerObject && ac.CommandPosition.HasValue)
            {
                Vector3 cmd = ac.CommandPosition.Value.ToUnity();
                return new Vector3(cmd.x - ownPos.x, 0f, cmd.z - ownPos.z);
            }
            return new Vector3(ac.transform.forward.x, 0f, ac.transform.forward.z);
        }

        // -----------------------------------------------------------------
        // 2. AI Buddy-Lasing assignment when shooter lacks operable designator
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(WeaponSystem), "PrepareLaserDesignator")]
        [HarmonyPostfix]
        private static void PrepareLaserDesignatorPostfix(WeaponSystem __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __result || __instance == null)
                return;

            ObjectBase shooter = __instance._baseObject;
            ObjectBase target = __instance._targetObject;
            if (shooter == null || target == null || shooter.IsDestroyed || target.IsDestroyed)
                return;

            // Only coordinate AI buddies for non-player taskforce aircraft/helicopters.
            if (shooter.IsPlayerObject || shooter._taskforce == null || shooter._taskforce == Globals._playerTaskforce)
                return;
            if (!(shooter is Aircraft) && !(shooter is Helicopter))
                return;
            if (target._isLasedByTrigger)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            int shooterUid = shooter.UniqueID;
            if (_lastBuddySearchTime.TryGetValue(shooterUid, out double lastSearch) &&
                (now - lastSearch) < BuddyAssignCooldownSec)
            {
                return;
            }
            _lastBuddySearchTime[shooterUid] = now;

            // First check if an existing buddy assignment is already painting this target.
            foreach (KeyValuePair<int, BuddyAssignment> kv in _buddyAssignments)
            {
                BuddyAssignment existing = kv.Value;
                if (existing.TargetUnitId == target.UniqueID && existing.Pod != null &&
                    !existing.Pod.IsDestroyed && !existing.Pod.Inoperable.Value && existing.Pod.IsOn.Value)
                {
                    if (existing.Pod._associatedTargets != null && existing.Pod._associatedTargets.Contains(target))
                    {
                        existing.LastWeaponSeenTime = now;
                        _buddyAssignments[kv.Key] = existing;
                        if (RefEngageLaserDesignator != null)
                            RefEngageLaserDesignator(__instance) = existing.Pod;
                        if (__instance._engageState == WeaponSystem.EngageState.LaserCantPaintTarget)
                            __instance._engageState = WeaponSystem.EngageState.Idle;
                        __result = true;
                        return;
                    }
                }
            }

            if (TryAssignBuddyDesignator(shooter, target, now, out SensorSystemLaserDesignator assignedPod))
            {
                if (RefEngageLaserDesignator != null)
                    RefEngageLaserDesignator(__instance) = assignedPod;
                if (__instance._engageState == WeaponSystem.EngageState.LaserCantPaintTarget)
                    __instance._engageState = WeaponSystem.EngageState.Idle;
                __result = true;
            }
        }

        private static bool TryAssignBuddyDesignator(
            ObjectBase shooter,
            ObjectBase target,
            double now,
            out SensorSystemLaserDesignator bestPod)
        {
            bestPod = null;
            Taskforce tf = shooter._taskforce;
            if (tf == null || tf == Globals._playerTaskforce || tf.TaskforceObjects == null)
                return false;

            AirStrike shooterStrike = FindActiveAirStrikeForUnit(tf, shooter);
            UnitFormation shooterFormation = shooter.Formation;

            _candidateScratch.Clear();
            _sameGroupScratch.Clear();

            for (int i = 0; i < tf.TaskforceObjects.Count; i++)
            {
                ObjectBase unit = tf.TaskforceObjects[i];
                if (unit == null || unit == shooter || unit.IsDestroyed)
                    continue;
                if (!(unit is Aircraft) && !(unit is Helicopter))
                    continue;
                if (IsHardExcludedBuddy(unit, target))
                    continue;

                bool sameGroup = (shooterFormation != null && unit.Formation == shooterFormation) ||
                                 (shooterStrike != null && shooterStrike._attackAircraft != null &&
                                  shooterStrike._attackAircraft.Contains(unit));

                _candidateScratch.Add(unit);
                _sameGroupScratch.Add(sameGroup);
            }

            ObjectBase bestUnit = null;
            float bestScore = float.PositiveInfinity;

            for (int i = 0; i < _candidateScratch.Count; i++)
            {
                ObjectBase candidate = _candidateScratch[i];
                if (!LaserSeekerHelpers.CanUnitDesignateTarget(candidate, target, out _, out SensorSystemLaserDesignator pod) || pod == null)
                    continue;

                int maxCh = pod._targetChannels > 0 ? pod._targetChannels : 1;
                int usedCh = pod._associatedTargets != null ? pod._associatedTargets.Count : 0;
                bool alreadyOnTarget = pod._associatedTargets != null && pod._associatedTargets.Contains(target);
                int freeCh = alreadyOnTarget ? Math.Max(1, maxCh - usedCh) : Math.Max(0, maxCh - usedCh);

                float distM = Vector3.Distance(candidate.transform.position, target.transform.position) * SpearUnits.MetersPerUnity;
                float maxPodRangeM = pod._maxRange * SpearUnits.MetersPerUnity;

                var info = new BuddyLaseCandidate(
                    eligible: true,
                    sameStrikeOrFormation: _sameGroupScratch[i],
                    distanceMeters: distM,
                    maxPodRangeMeters: maxPodRangeM,
                    freeChannels: freeCh,
                    isPlayerControlled: candidate.IsPlayerObject,
                    isEvadingOrRtbOrBingo: IsUnitEvadingRtbOrBingo(candidate),
                    isSelfDesignating: IsUnitSelfDesignating(candidate));

                float score = AiWeatherStrikeMath.ScoreBuddyLaseCandidate(in info);
                if (score < bestScore)
                {
                    bestScore = score;
                    bestUnit = candidate;
                    bestPod = pod;
                }
            }

            _candidateScratch.Clear();
            _sameGroupScratch.Clear();

            if (bestUnit == null || bestPod == null)
                return false;

            // Avoid HighlightWithLaserTask's toggle-OFF behavior and prevent spurious CannotLaser alerts
            // if the buddy's pod mount is not currently pointed within FOV of the target.
            if (bestPod._associatedTargets == null || !bestPod._associatedTargets.Contains(target))
            {
                if (bestPod._mountObject == null ||
                    !bestPod.IsObjectInFOV(bestPod.SensorPosition, bestPod._mountObject.transform.forward, target.transform.position))
                {
                    return false;
                }
                new HighlightWithLaserTask(bestUnit, target, displayOrderText: false, executeOnInit: true);
            }

            if (bestPod._associatedTargets == null || !bestPod._associatedTargets.Contains(target))
                return false;

            _buddyAssignments[bestUnit.UniqueID] = new BuddyAssignment
            {
                BuddyUnitId = bestUnit.UniqueID,
                TargetUnitId = target.UniqueID,
                TargetObject = target,
                Pod = bestPod,
                LastWeaponSeenTime = now
            };

            if (AiPlugin.Log != null)
            {
                AiPlugin.Log.LogInfo(
                    $"[AI] Buddy-lase assigned: '{bestUnit.DisplayNameShort}' painting '{target.DisplayNameShort}' for '{shooter.DisplayNameShort}' via '{bestPod._systemName}'.");
            }
            return true;
        }

        // -----------------------------------------------------------------
        // 3. Buddy-designator non-overfly standoff orbit & clean release
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void BuddyAircraftOnFixedUpdatePostfix(Aircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || _buddyAssignments.Count == 0)
                return;

            StepBuddyOrbit(__instance);
        }

        [HarmonyPatch(typeof(Helicopter), nameof(Helicopter.OnFixedUpdate))]
        [HarmonyPostfix]
        private static void BuddyHelicopterOnFixedUpdatePostfix(Helicopter __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || _buddyAssignments.Count == 0)
                return;

            StepBuddyOrbit(__instance);
        }

        private static void StepBuddyOrbit(ObjectBase buddy)
        {
            int uid = buddy.UniqueID;
            if (!_buddyAssignments.TryGetValue(uid, out BuddyAssignment assign))
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            // Abort cleanly if buddy became ineligible (destroyed, player-hijacked, evading, RTB, Bingo, self-designating).
            if (buddy.IsDestroyed || IsHardExcludedBuddy(buddy, assign.TargetObject) ||
                assign.TargetObject == null || assign.TargetObject.IsDestroyed ||
                assign.Pod == null || assign.Pod.IsDestroyed || assign.Pod.Inoperable.Value)
            {
                ReleaseBuddy(buddy, assign);
                return;
            }

            if (HasLiveFriendlyLaserWeaponTargeting(buddy._taskforce, assign.TargetObject))
            {
                assign.LastWeaponSeenTime = now;
                _buddyAssignments[uid] = assign;
            }
            else if ((now - assign.LastWeaponSeenTime) > BuddyReleaseGraceSec)
            {
                ReleaseBuddy(buddy, assign);
                return;
            }

            if (buddy is not Aircraft ac || ac.Motioncontroller == null)
                return;

            float maxPodRangeU = assign.Pod._maxRange;
            if (maxPodRangeU <= 1f)
                return;

            Vector3 targetPos = assign.TargetObject.transform.position;
            Vector3 ownPos = ac.transform.position;
            Vector3 toTarget = targetPos - ownPos;
            float localDirY = toTarget.sqrMagnitude > 1e-6f
                ? ac.transform.InverseTransformDirection(toTarget.normalized).y
                : 0f;

            LaserGuardOrbitResult orbit = AiWeatherStrikeMath.ComputeLaserGuardStandoffOrbit(
                ownX: ownPos.x * SpearUnits.MetersPerUnity,
                ownAltMeters: ownPos.y * SpearUnits.MetersPerUnity,
                ownZ: ownPos.z * SpearUnits.MetersPerUnity,
                fwdX: ac.transform.forward.x,
                fwdZ: ac.transform.forward.z,
                prefX: ac.transform.forward.x,
                prefZ: ac.transform.forward.z,
                targetX: targetPos.x * SpearUnits.MetersPerUnity,
                targetAltMeters: targetPos.y * SpearUnits.MetersPerUnity,
                targetZ: targetPos.z * SpearUnits.MetersPerUnity,
                maxPodRangeMeters: maxPodRangeU * SpearUnits.MetersPerUnity,
                currentLocalDirY: localDirY,
                lookaheadMeters: AiWeatherStrikeMath.LaserGuardLookaheadMeters);

            if (!orbit.Valid)
                return;

            ac.Motioncontroller.commandPositionOverride = true;
            ac.Motioncontroller.CommandPosition = new Vector3(
                orbit.SteerX * SpearUnits.UnityPerMeter,
                ownPos.y,
                orbit.SteerZ * SpearUnits.UnityPerMeter);
        }

        private static void ReleaseBuddy(ObjectBase buddy, in BuddyAssignment assign)
        {
            _buddyAssignments.Remove(buddy.UniqueID);
            if (assign.Pod != null && assign.Pod._associatedTargets != null && assign.TargetObject != null)
                assign.Pod._associatedTargets.Remove(assign.TargetObject);
            if (buddy is Aircraft ac && ac.Motioncontroller != null && !IsUnitSelfDesignating(buddy))
                ac.Motioncontroller.commandPositionOverride = false;
        }

        private static bool IsHardExcludedBuddy(ObjectBase unit, ObjectBase target)
        {
            if (unit == null || unit.IsDestroyed)
                return true;
            if (unit.IsPlayerObject || unit._taskforce == Globals._playerTaskforce)
                return true;
            if (unit is Aircraft ac && !ac._isInFlight)
                return true;
            if (unit is Helicopter helo && !helo._isInFlight)
                return true;
            if (IsUnitEvadingRtbOrBingo(unit))
                return true;
            if (IsUnitSelfDesignating(unit))
                return true;
            if (_buddyAssignments.TryGetValue(unit.UniqueID, out BuddyAssignment existing) &&
                existing.TargetObject != null && existing.TargetObject != target)
            {
                return true;
            }
            return false;
        }

        private static bool IsUnitEvadingRtbOrBingo(ObjectBase unit)
        {
            if (unit.StateMachine?.CurrentState != null)
            {
                IState st = unit.StateMachine.CurrentState;
                if (st is PlayerOverride ||
                    st is AdvancedMissileEvasion ||
                    st is HeloMissileEvasion ||
                    st is BingoFuel ||
                    st is AircraftStates.ReturnToBase ||
                    st is HelicopterStates.BingoFuel ||
                    st is HelicopterStates.ReturnToBase)
                {
                    return true;
                }
            }

            if (unit.CurrentOrder.Value != null &&
                Order.IsFlightDeckRecoveryOrder(unit.CurrentOrder.Value.OrderType))
            {
                return true;
            }

            if (unit is Aircraft ac && ac._playerCommandOverride)
                return true;

            return false;
        }

        private static bool IsUnitSelfDesignating(ObjectBase unit)
        {
            if (unit._alignmentTasks == null)
                return false;

            for (int i = 0; i < unit._alignmentTasks.Count; i++)
            {
                AlignUnitToTarget t = unit._alignmentTasks[i];
                if (t != null && t._isGuidingWeapon && t._guidedWeapon != null &&
                    t._guidedWeapon.IsSelfDesignatedLaserShot &&
                    !t._guidedWeapon.IsDestroyed && !t._guidedWeapon._externalDestructionNotified)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasLiveFriendlyLaserWeaponTargeting(Taskforce tf, ObjectBase target)
        {
            if (target == null || target._incomingWeapons == null)
                return false;

            for (int i = 0; i < target._incomingWeapons.Count; i++)
            {
                WeaponBase wb = target._incomingWeapons[i];
                if (wb == null || wb.IsDestroyed || wb._externalDestructionNotified)
                    continue;
                if (tf != null && wb._taskforce != tf)
                    continue;
                if (wb._seeker != null && wb._seeker._guidanceType == AmmunitionParameters.GuidanceType.LaserHoming)
                    return true;
            }
            return false;
        }

        private static AirStrike FindActiveAirStrikeForUnit(Taskforce tf, ObjectBase unit)
        {
            if (tf._airStrikes == null)
                return null;

            for (int i = 0; i < tf._airStrikes.Count; i++)
            {
                AirStrike s = tf._airStrikes[i];
                if (s != null && !s._isFinished && s._attackAircraft != null && s._attackAircraft.Contains(unit))
                    return s;
            }
            return null;
        }
    }
}
