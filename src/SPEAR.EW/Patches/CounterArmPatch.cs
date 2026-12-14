#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class CounterArmPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> RefSeekerAmmo =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<SeekerBase, double> RefSeekerLastSeen =
            AccessTools.FieldRefAccess<SeekerBase, double>("_targetLastSeenTime");

        [HarmonyPatch(typeof(ObjectBase), "EnableAllActiveSensors", new[] { typeof(bool) })]
        [HarmonyPrefix]
        private static bool EnableAllActiveSensorsPrefix(ObjectBase __instance)
        {
            if (EwCounterArmManager.IsCounterArmInternalSensorOrder)
                return true;

            if (EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable(__instance))
                return false;

            return true;
        }

        [HarmonyPatch(typeof(SensorSystem), "Enable", new[] { typeof(bool), typeof(bool) })]
        [HarmonyPostfix]
        private static void SensorSystemEnablePostfix(SensorSystem __instance)
        {
            if (!EwConfig.EnableMod || EwCounterArmManager.IsCounterArmInternalSensorOrder ||
                EwAutoCrewManager.IsAutoCrewInternalOrder || __instance is not SensorSystemRadar radar)
                return;

            EwAutoCrewManager.OnManualRadarOrder(radar);
            if (EwConfig.EnableCounterArmDoctrine && radar._baseObject != null && radar._baseObject.IsPlayerObject)
                EwCounterArmManager.OnManualRadarCommand(radar._baseObject);
        }

        [HarmonyPatch(typeof(SensorSystem), "Disable", new[] { typeof(bool) })]
        [HarmonyPostfix]
        private static void SensorSystemDisablePostfix(SensorSystem __instance)
        {
            if (EwConfig.EnableMod && !EwCounterArmManager.IsCounterArmInternalSensorOrder &&
                !EwAutoCrewManager.IsAutoCrewInternalOrder && __instance is SensorSystemRadar radar)
                EwAutoCrewManager.OnManualRadarOrder(radar);
        }

        [HarmonyPatch(typeof(RadiationSeeker), "createListOfPotentialContacts")]
        [HarmonyPostfix]
        private static void RadiationSeekerPotentialContactsPostfix(RadiationSeeker __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableThreeGenArmSeeker || __instance == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || missile == null || missile.IsDestroyed ||
                missile._ap == null || missile._seeker == null || __instance._ap == null ||
                missile.CurrentIntendedTargetObject == null)
                return;

            List<ObjectBase> all = EwCounterArmManager.GetAllObjects();
            UnitSensorCache cache = Singleton<UnitSensorCache>.Instance;
            if (all == null || cache == null || __instance._ignoredObjects == null ||
                __instance._potentialContacts == null)
                return;

            Vector3 refPos = __instance._lastKnownGeoPos.ToUnity();
            if (refPos == Vector3.zero)
                refPos = missile.CurrentIntendedTargetObject.transform.position;

            float maxOffsetUnity = CounterArmMath.BlinkingPartnerMaxNm * CounterArmMath.UnityPerNmi;
            float maxOffsetSq = maxOffsetUnity * maxOffsetUnity;

            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase cand = all[i];
                if (cand == null || cand.IsDestroyed || cand == missile.CurrentIntendedTargetObject)
                    continue;
                if (cand._taskforce == missile._taskforce || cand.isSubmerged() || cand.IsAirUnit)
                    continue;
                if (!(cand is Vessel) && !(cand is LandUnit))
                    continue;
                if (__instance._ignoredObjects.Contains(cand) || __instance._potentialContacts.Contains(cand))
                    continue;

                if ((cand.transform.position - refPos).sqrMagnitude > maxOffsetSq)
                    continue;

                Vector3 candPos = cand.getUnityPosition();
                if (!__instance.isInRange(candPos))
                    continue;

                float losDist = Vector3.Distance(missile.transform.position, cand.transform.position);
                if (!cache.UnitsHaveDirectlLOS(missile, cand, losDist))
                    continue;

                __instance._potentialContacts.Add(cand);
            }
        }

        [HarmonyPatch(typeof(RadiationSeeker), "searchForTarget")]
        [HarmonyPostfix]
        private static void RadiationSeekerSearchPostfix(RadiationSeeker __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableThreeGenArmSeeker || __instance == null || RefSeekerAmmo == null)
                return;

            WeaponBase wb = RefSeekerAmmo(__instance);
            if (wb is not Missile missile || missile == null || missile.IsDestroyed ||
                missile._ap == null || missile._seeker == null || __instance._ap == null)
                return;

            ArmGeneration gen = EwTerminalState.GetArmGeneration(missile._ap);
            if (gen == ArmGeneration.None)
                return;

            ArmFlightState arm = EwCounterArmManager.GetOrCreateArmState(missile);
            if (arm == null)
                return;

            double now = GameTime.missionElapsedTime;
            Vector3 missilePos = missile.transform.position;
            Vector3 missileFwd = missile.transform.forward;

            if (__instance._lockedOnTarget != null)
            {
                arm.EverLockedEmitter = true;
                arm.LastPassiveLockTime = now;
                arm.LostLockTime = -1.0;

                int targetUid = __instance._lockedOnTarget.UniqueID;
                if (arm.LastLockedTargetUid != 0 && arm.LastLockedTargetUid != targetUid)
                {
                    arm.BlinkSwitchCount++;
                    EwCounterArmManager.TotalBlinkSeductions++;
                }
                arm.LastLockedTargetUid = targetUid;
                arm.LastLockedPosUnity = __instance._lockedOnTarget.transform.position;
                return;
            }

            // Missing contact data during initialization is not a confirmed lock loss.
            if (__instance._potentialContacts == null || __instance._sensorEchoesInRange == null)
                return;

            Vector3 lastKnownPos = __instance._lastKnownGeoPos.ToUnity();
            if (lastKnownPos == Vector3.zero && missile.CurrentIntendedTargetObject != null)
                lastKnownPos = missile.CurrentIntendedTargetObject.transform.position;

            // 1. 2-Site Radar Blinking Seduction (Gen 1 wide, Gen 2 narrow).
            if ((gen == ArmGeneration.Gen1NoMemory || gen == ArmGeneration.Gen2InsMemory) &&
                __instance._potentialContacts.Count > 0)
            {
                ObjectBase bestBlinkTarget = null;
                var rcs = Globals.RcsValues;
                if (rcs == null || missile._ap._passiveRadarHomingFrequencies == null)
                    return;

                double bestSig = rcs._minDetectableReturnPowerESM;
                Vector3 bestPos = Vector3.zero;

                for (int i = 0; i < __instance._potentialContacts.Count; i++)
                {
                    ObjectBase cand = __instance._potentialContacts[i];
                    if (cand == null || cand.IsDestroyed || cand == missile.CurrentIntendedTargetObject)
                        continue;

                    if (!__instance.isInSensorFOV(missilePos, missileFwd, cand))
                        continue;

                    float offBoresight = Vector3.Angle(missileFwd, cand.transform.position - missilePos);
                    float distFromLastNm = Vector3.Distance(cand.transform.position, lastKnownPos) / CounterArmMath.UnityPerNmi;
                    if (!CounterArmMath.CanBlinkSeduce(gen, offBoresight, distFromLastNm))
                        continue;

                    double sig = RadarCalculator.getSignalStrength(
                        cand,
                        missile,
                        missilePos,
                        missile._ap._gainFactor,
                        missile._ap._passiveRadarHomingFrequencies,
                        out _);

                    if (sig >= bestSig)
                    {
                        bestSig = sig;
                        bestBlinkTarget = cand;
                        bestPos = cand.transform.position;
                    }
                }

                if (bestBlinkTarget != null)
                {
                    // Acquire the pooled echo before committing any lock or counter changes.
                    bool switched = arm.LastLockedTargetUid != 0 && arm.LastLockedTargetUid != bestBlinkTarget.UniqueID;
                    int switchCount = arm.BlinkSwitchCount + (switched ? 1 : 0);
                    Vector3 aimPos = bestPos;
                    if (gen == ArmGeneration.Gen1NoMemory && switchCount >= 2 && arm.LastLockedPosUnity != Vector3.zero)
                    {
                        // Gen 1 oscillation between blinking sites pulls aimpoint toward the gap between emitters.
                        aimPos = Vector3.Lerp(bestPos, arm.LastLockedPosUnity, 0.35f);
                    }

                    SensorEcho echo = PopulatePooledEcho(missilePos, bestBlinkTarget, bestSig, aimPos);
                    if (echo == null)
                        return;

                    if (switched)
                        EwCounterArmManager.TotalBlinkSeductions++;
                    arm.BlinkSwitchCount = switchCount;
                    arm.EverLockedEmitter = true;
                    arm.LastPassiveLockTime = now;
                    arm.LostLockTime = -1.0;
                    arm.LastLockedTargetUid = bestBlinkTarget.UniqueID;
                    arm.LastLockedPosUnity = bestPos;
                    __instance._lastKnownGeoPos = new GeoPosition(aimPos);
                    __instance._strongestSensorEcho = echo;
                    __instance._sensorEchoesInRange.Add(echo);
                    __instance._lockedOnTarget = bestBlinkTarget;
                    if (RefSeekerLastSeen != null)
                        RefSeekerLastSeen(__instance) = now;
                    return;
                }
            }

            // 2. Gen 3 Terminal Active MMW Radar Fallback (AGM-88G, Kh-31PD, LD-10).
            float distToLastNm = Vector3.Distance(missilePos, lastKnownPos) / CounterArmMath.UnityPerNmi;
            bool isSpoofed = now <= __instance._spoofEndTime;
            if (CounterArmMath.ShouldActivateGen3Mmw(gen, distToLastNm, isSpoofed))
            {
                ObjectBase mmwTarget = FindGen3MmwTarget(missile, __instance._potentialContacts, missilePos, missileFwd, lastKnownPos);
                if (mmwTarget != null)
                {
                    Vector3 mmwPos = mmwTarget.transform.position;
                    SensorEcho echo = PopulatePooledEcho(missilePos, mmwTarget, 1.0, mmwPos);
                    if (echo == null)
                        return;

                    __instance._lastKnownGeoPos = new GeoPosition(mmwPos);
                    __instance._strongestSensorEcho = echo;
                    __instance._sensorEchoesInRange.Add(echo);
                    __instance._lockedOnTarget = mmwTarget;
                    if (RefSeekerLastSeen != null)
                        RefSeekerLastSeen(__instance) = now;

                    arm.MmwTerminalActive = true;
                    if (!arm.MmwCounted)
                    {
                        arm.MmwCounted = true;
                        EwCounterArmManager.TotalGen3MmwAcquisitions++;
                    }
                    return;
                }
            }

            // 3. Gen 1 No-Memory Lock Loss (no INS coast to true target position).
            if (gen == ArmGeneration.Gen1NoMemory && arm.EverLockedEmitter)
            {
                if (arm.LostLockTime < 0.0)
                {
                    arm.LostLockTime = now;
                    Vector3 right = Vector3.Cross(Vector3.up, missileFwd);
                    right.y = 0f;
                    if (right.sqrMagnitude < 1e-4f)
                        right = Vector3.right;
                    else
                        right.Normalize();
                    float sign = (missile.UniqueID & 1) == 0 ? 1f : -1f;
                    arm.Gen1MissLateralDir = right * sign;
                }

                if (!arm.Gen1LossCounted)
                {
                    arm.Gen1LossCounted = true;
                    EwCounterArmManager.TotalGen1LockLossMisses++;
                }
            }
        }

        [HarmonyPatch(typeof(Missile), "CalcEstimatedTargetPosition")]
        [HarmonyPostfix]
        private static void CalcEstimatedTargetPositionPostfix(Missile __instance)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableThreeGenArmSeeker || __instance == null)
                return;

            if (__instance.IsDestroyed || __instance._ap == null ||
                __instance._seeker is not RadiationSeeker rs || rs._lockedOnTarget != null)
                return;

            if (!EwCounterArmManager.TryGetArmState(__instance.UniqueID, out ArmFlightState arm))
                return;

            if (arm.Gen != ArmGeneration.Gen1NoMemory || !arm.EverLockedEmitter || arm.LostLockTime < 0.0)
                return;

            float elapsedDark = (float)(GameTime.missionElapsedTime - arm.LostLockTime);
            float offsetNm = CounterArmMath.ComputeGen1MissOffsetNm(elapsedDark, arm.BlinkSwitchCount);
            if (offsetNm <= 0f)
                return;

            Vector3 displaced = __instance._currentKnownTargetPosition +
                                arm.Gen1MissLateralDir * (offsetNm * CounterArmMath.UnityPerNmi);
            if (displaced.y < 0.1f)
                displaced.y = 0.1f;

            __instance._currentKnownTargetPosition = displaced;
            __instance._lastKnownTargetVelocity = Vector3.zero;
        }

        private static ObjectBase FindGen3MmwTarget(
            Missile missile,
            List<ObjectBase> potentialContacts,
            Vector3 missilePos,
            Vector3 missileFwd,
            Vector3 lastKnownPos)
        {
            ObjectBase intended = missile.CurrentIntendedTargetObject;
            if (IsValidMmwCandidate(missile, intended, missilePos, missileFwd, lastKnownPos))
                return intended;

            ObjectBase nearest = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < potentialContacts.Count; i++)
            {
                ObjectBase cand = potentialContacts[i];
                if (!IsValidMmwCandidate(missile, cand, missilePos, missileFwd, lastKnownPos))
                    continue;

                float dSq = (cand.transform.position - lastKnownPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearest = cand;
                }
            }
            return nearest;
        }

        private static bool IsValidMmwCandidate(
            Missile missile,
            ObjectBase cand,
            Vector3 missilePos,
            Vector3 missileFwd,
            Vector3 lastKnownPos)
        {
            if (cand == null || cand.IsDestroyed || cand._taskforce == missile._taskforce)
                return false;
            if (cand.isSubmerged() || cand.IsAirUnit)
                return false;
            if (!(cand is Vessel) && !(cand is LandUnit))
                return false;

            float distToMissileNm = Vector3.Distance(missilePos, cand.transform.position) / CounterArmMath.UnityPerNmi;
            if (distToMissileNm > CounterArmMath.MmwTerminalRangeNm)
                return false;

            float distToBasketNm = Vector3.Distance(lastKnownPos, cand.transform.position) / CounterArmMath.UnityPerNmi;
            if (distToBasketNm > CounterArmMath.MmwBasketRadiusNm)
                return false;

            float offBoresight = Vector3.Angle(missileFwd, cand.transform.position - missilePos);
            if (offBoresight > CounterArmMath.MmwFovHalfDeg)
                return false;

            float distUnity = Vector3.Distance(missilePos, cand.transform.position);
            UnitSensorCache cache = Singleton<UnitSensorCache>.Instance;
            return cache != null && cache.UnitsHaveDirectlLOS(missile, cand, distUnity);
        }

        private static SensorEcho PopulatePooledEcho(Vector3 missilePos, ObjectBase target, double signal, Vector3 aimPos)
        {
            SensorEcho echo = Globals._sensorEchoes?.getFreeInstance();
            if (echo == null)
                return null;

            echo._objectUID = target.UniqueID;
            echo._objectBase = target;
            echo._unitySpeedVector = target.UnityVelocityVector;
            echo._directionToTarget = aimPos - missilePos;
            echo._distanceToSensorInUnity = echo._directionToTarget.magnitude;
            echo._distanceToSensorInM = echo._distanceToSensorInUnity * 67.200066f;
            echo._toTargetAngleRad = Utils.atan2ToMinusPiToPlusPi(Mathf.Atan2(echo._directionToTarget.z, echo._directionToTarget.x));
            echo._rcs = target._sensorData != null ? target._sensorData._maxRCS : 1f;
            echo._signalValue = signal;
            echo._unityPosition = aimPos;
            return echo;
        }
    }
}
