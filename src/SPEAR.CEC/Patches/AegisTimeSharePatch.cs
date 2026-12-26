#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;

namespace SPEAR.CEC.Patches
{
    /// <summary>
    /// Harmony seams for native own-ship SPY-1 / SPY-6 / SPY-7 mid-course datalink handoff
    /// to per-dish time-shared SPG-62 X-band CW terminal illuminators.
    /// Completely independent of legacy ExtendedGuidance (dormant when EgBridge.IsActive is true).
    /// </summary>
    [HarmonyPatch]
    internal static class AegisTimeSharePatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> SeekerAmmoRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");

        private static readonly AccessTools.FieldRef<WeaponSystem, float> HorizonRangeRef =
            AccessTools.FieldRefAccess<WeaponSystem, float>("_horizonRange");

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeGuidingSensors),
            new[] { typeof(Ammunition), typeof(ObjectBase), typeof(bool) })]
        [HarmonyPrefix]
        private static bool EnsureAegisMidCourseChannels(
            WeaponSystem __instance,
            Ammunition ammo,
            ObjectBase targetObject,
            bool canTurnOnSensor,
            ref bool __result)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null || ammo?._ap == null)
                return true;

            if (!__instance._baseObject.DoesEngageRequiresSensor(ammo._ap, targetObject))
                return true;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ammo._ap,
                requireArrayOn: false,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                CecCapability.EnsureMidCourseChannels(midCourseArray);
                bool hasChannels = midCourseArray.CanGuideAmmo(ammo._ap)
                    && (midCourseArray.HasFreeTargetChannels() || midCourseArray.IsAimedAtTarget(targetObject))
                    && midCourseArray.HasFreeWeaponChannels();

                // Short-circuit when SPY-1/SPY-6/SPY-7 is already ON with free channels so vanilla
                // does not iterate SPG-62 #1..4 (listed ahead of SPY-1 in AssociatedSensors) and
                // prematurely wake X-band CW dishes at launch.
                if (midCourseArray.IsOn.Value && hasChannels)
                {
                    __result = true;
                    return false;
                }

                // When SPY-1/6/7 starts OFF (e.g. ship waking from EMCON without Forward Pass),
                // enable ONLY the mid-course phased array instead of letting vanilla wake all 4 SPG-62 dishes.
                if (!midCourseArray.IsOn.Value)
                {
                    bool emconRemote = LaunchTimeCecPatch.IsEmconProtected(__instance._baseObject)
                        || (targetObject != null
                            && CecCapability.IsPlatformInAirRadarEmcon(__instance._baseObject)
                            && CecCapability.HasForwardPassIlluminatorCoverage(__instance._baseObject, ammo._ap, targetObject));
                    if (!emconRemote)
                    {
                        if (canTurnOnSensor && midCourseArray._allowTurnOn && hasChannels)
                        {
                            __result = true;
                            return false;
                        }
                        if (!canTurnOnSensor && __instance._vwp._autoEnableSensor && midCourseArray._allowTurnOn)
                        {
                            if (!midCourseArray.isBusy())
                                midCourseArray.Enable(allowMessage: false, turnOffAfterEngage: true);
                            __result = false;
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeWeaponChannels),
            new[] { typeof(AmmunitionParameters) })]
        [HarmonyPrefix]
        private static bool EnsureAegisMidCourseChannelsForWeaponCheck(
            WeaponSystem __instance,
            AmmunitionParameters ap,
            ref bool __result)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null || ap == null)
                return true;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ap,
                requireArrayOn: false,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                CecCapability.EnsureMidCourseChannels(midCourseArray);
                if (midCourseArray.IsOn.Value
                    && midCourseArray.CanGuideAmmo(ap)
                    && midCourseArray.HasFreeWeaponChannels())
                {
                    __result = true;
                    return false;
                }
                if (!midCourseArray.IsOn.Value)
                {
                    bool emconRemote = LaunchTimeCecPatch.IsEmconProtected(__instance._baseObject)
                        || (__instance._targetObject != null
                            && CecCapability.IsPlatformInAirRadarEmcon(__instance._baseObject)
                            && CecCapability.HasForwardPassIlluminatorCoverage(__instance._baseObject, ap, __instance._targetObject));
                    if (!emconRemote && __instance._vwp._autoEnableSensor && midCourseArray._allowTurnOn)
                    {
                        if (!midCourseArray.isBusy())
                            midCourseArray.Enable(allowMessage: false, turnOffAfterEngage: true);
                        __result = false;
                        return false;
                    }
                }
            }

            return true;
        }

        [HarmonyPatch(typeof(WeaponSystem), "isAimedAtObject")]
        [HarmonyPostfix]
        private static void AllowOwnShipAegisArrayAimedCheck(
            WeaponSystem __instance,
            ObjectBase targetObject,
            ref bool __result)
        {
            if (__result || !CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null || targetObject == null)
                return;

            AmmunitionParameters ap = __instance._ammoForEngage?._ap;
            if (ap == null || !AegisTimeShareManager.IsQualifyingMissile(ap))
                return;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ap,
                requireArrayOn: true,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                if (midCourseArray.IsOn.Value
                    && midCourseArray.CanGuideAmmo(ap)
                    && (midCourseArray.IsAimedAtTarget(targetObject)
                        || (midCourseArray.HasFreeTargetChannels(targetObject)
                            && midCourseArray.HasFreeWeaponChannels())))
                {
                    __result = true;
                }
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.hasFreeWeaponChannel))]
        [HarmonyPrefix]
        private static bool EnsureAegisMidCourseChannelsForActiveEngage(WeaponSystem __instance, ref bool __result)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null)
                return true;

            AmmunitionParameters ap = __instance._ammoForEngage?._ap;
            if (ap == null)
                return true;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ap,
                requireArrayOn: false,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                CecCapability.EnsureMidCourseChannels(midCourseArray);
                if (midCourseArray.IsOn.Value
                    && midCourseArray.CanGuideAmmo(ap)
                    && midCourseArray.HasFreeWeaponChannels())
                {
                    __result = true;
                    return false;
                }
                if (!midCourseArray.IsOn.Value)
                {
                    bool emconRemote = LaunchTimeCecPatch.IsEmconProtected(__instance._baseObject)
                        || (__instance._targetObject != null
                            && CecCapability.IsPlatformInAirRadarEmcon(__instance._baseObject)
                            && CecCapability.HasForwardPassIlluminatorCoverage(__instance._baseObject, ap, __instance._targetObject));
                    if (!emconRemote && __instance._vwp._autoEnableSensor && midCourseArray._allowTurnOn)
                    {
                        if (!midCourseArray.isBusy())
                            midCourseArray.Enable(allowMessage: false, turnOffAfterEngage: true);
                        __result = false;
                        return false;
                    }
                }
            }

            return true;
        }

        [HarmonyPatch(typeof(WeaponSystemLauncher), nameof(WeaponSystemLauncher.activatePreLaunchGuidance))]
        [HarmonyPrefix]
        private static bool PreLaunchAlignAegisArray(WeaponSystemLauncher __instance, ObjectBase targetObject)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null || targetObject == null)
                return true;

            AmmunitionParameters ap = __instance._ammoForEngage?._ap;
            if (ap == null || !AegisTimeShareManager.IsQualifyingMissile(ap))
                return true;

            if (!AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ap,
                requireArrayOn: false,
                out SensorSystemRadar array,
                out _))
            {
                return true;
            }

            if (!array.IsOn.Value)
            {
                if (!__instance._vwp._autoEnableSensor
                    || !array._allowTurnOn
                    || array.isBusy()
                    || LaunchTimeCecPatch.IsEmconProtected(__instance._baseObject)
                    || (CecCapability.IsPlatformInAirRadarEmcon(__instance._baseObject)
                        && CecCapability.HasForwardPassIlluminatorCoverage(__instance._baseObject, ap, targetObject)))
                {
                    return true;
                }
                array.Enable(allowMessage: false, turnOffAfterEngage: true);
            }

            CecCapability.EnsureMidCourseChannels(array);
            __instance._sensorPreLaunchAligned = true;
            array._restPositionReached = false;
            if (array._preLaunchTargetObject == null)
                array.SetPrelaunchObject(targetObject);

            if (array._mountObject != null)
            {
                float horizon = RadarCalculator.getRadarHorizon(
                    array._mountObject.transform.position.y,
                    ap.FcrTrackedAltitude(targetObject),
                    visual: false,
                    Utils.TerrainAltForHorizon(array._baseObject, targetObject));
                HorizonRangeRef(__instance) = horizon;
                if (__instance._baseObject._alignmentTasks != null)
                {
                    var tasks = __instance._baseObject._alignmentTasks;
                    for (int i = 0; i < tasks.Count; i++)
                    {
                        if (tasks[i]._uid == __instance._alignmentUID)
                        {
                            tasks[i].ApplyHorizon(horizon);
                            break;
                        }
                    }
                }
            }
            return false;
        }

        [HarmonyPatch(typeof(WeaponBase), "ActivateNonLaserGuidanceSystem")]
        [HarmonyPrefix]
        private static bool LaunchOnAegisMidCourseArray(WeaponBase __instance)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null || __instance._weaponSystem == null)
                return true;

            ObjectBase target = __instance.CurrentIntendedTargetObject;
            ObjectBase host = __instance._launchPlatform ?? __instance._weaponSystem._baseObject;
            if (target == null || host == null || !AegisTimeShareManager.IsQualifyingMissile(__instance._ap))
                return true;

            if (!AegisTimeShareManager.TryFindOwnShipAegisPair(
                host,
                __instance._weaponSystem,
                __instance._ap,
                requireArrayOn: false,
                out SensorSystemRadar array,
                out _))
            {
                return true;
            }

            if (!array.IsOn.Value)
            {
                if (!__instance._weaponSystem._vwp._autoEnableSensor
                    || !array._allowTurnOn
                    || LaunchTimeCecPatch.IsEmconProtected(host)
                    || (CecCapability.IsPlatformInAirRadarEmcon(host)
                        && CecCapability.HasForwardPassIlluminatorCoverage(host, __instance._ap, target)))
                {
                    return true;
                }
                CecCapability.ForceEnableRadarSynchronous(array);
                if (!array.IsOn.Value)
                    return true;
            }

            CecCapability.EnsureMidCourseChannels(array);
            if (!array.HasFreeWeaponChannels())
                return true;
            if (!array.TryToAddTarget(target))
                return true;
            if (!array.TryToAddWeapon(__instance))
                return true;

            __instance._weaponSystem._sensorPreLaunchAligned = false;
            __instance._guidingRadarSystem = array;
            array._isGuiding = true;
            array._restPositionReached = false;
            array._preLaunchTargetObject = null;
            array.setTargetObject(array.getMode() == SensorSystemRadar.Mode.Illuminate ? target : (ObjectBase)__instance);
            __instance._seeker?.setGuidingSystem(array);
            __instance._seeker?.setCurrentTarget(target);

            if (!array._requiresAlignment && host != null)
                host.DelayedEndAlignment(__instance._alignmentUID, 0f, "AegisMidCourseLaunch");

            if (__instance is Missile missile)
                AegisTimeShareManager.RegisterLaunchOnMidCourse(host, missile, array);

            return false;
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.OnFixedUpdate))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static void TickAegisTimeShare()
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive)
                return;

            AegisTimeShareManager.TickIfNeeded(GameTime.missionElapsedTime);
        }

        [HarmonyPatch(typeof(SeekerBase), nameof(SeekerBase.setActive))]
        [HarmonyPrefix]
        private static bool BlockSarhSeekerActivationWithoutCw(SeekerBase __instance, bool active)
        {
            if (!active || !CecPlugin.IsLoaded || EgBridge.IsActive || !(__instance is SemiActiveRadarSeeker))
                return true;

            if (!(SeekerAmmoRef(__instance) is Missile missile))
                return true;

            return !AegisTimeShareManager.ShouldBlockSarhSeeker(missile);
        }

        [HarmonyPatch(typeof(SemiActiveRadarSeeker), "createListOfPotentialContacts")]
        [HarmonyPrefix]
        private static bool BlockSarhLockWithoutCwIllumination(SemiActiveRadarSeeker __instance)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null)
                return true;

            if (!(SeekerAmmoRef(__instance) is Missile missile))
                return true;

            if (!AegisTimeShareManager.ShouldBlockSarhSeeker(missile))
                return true;

            __instance._potentialContacts.Clear();
            __instance._strongestSensorEcho = null;
            __instance._lockedOnTarget = null;
            return false;
        }

        [HarmonyPatch(typeof(SemiActiveRadarSeeker), "searchForTarget")]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.High)]
        private static bool BlockSarhSearchWithoutCwIllumination(SemiActiveRadarSeeker __instance)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null)
                return true;

            if (!(SeekerAmmoRef(__instance) is Missile missile))
                return true;

            if (!AegisTimeShareManager.ShouldBlockSarhSeeker(missile))
                return true;

            __instance._potentialContacts.Clear();
            __instance._contactsInRange.Clear();
            __instance._strongestSensorEcho = null;
            __instance._lockedOnTarget = null;
            __instance._lockedOnCountermeasure = null;
            return false;
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.IsGivingRWRWarning))]
        [HarmonyPrefix]
        private static bool SuppressRwrLaunchWarningWithoutCw(Missile __instance, ref bool __result)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null)
                return true;

            if (!AegisTimeShareManager.ShouldBlockSarhSeeker(__instance))
                return true;

            __result = false;
            return false;
        }

        [HarmonyPatch(typeof(Missile), "CheckIntendedTargetProximity")]
        [HarmonyPrefix]
        private static bool BlockUnilluminatedProximityDetonation(Missile __instance, ref bool __result)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null)
                return true;

            if (!AegisTimeShareManager.ShouldBlockSarhSeeker(__instance))
                return true;

            // Also guard against WeaponBase.CheckCollision's own 15 m proximity sphere-cast
            // running immediately after CheckIntendedTargetProximity returns false.
            AegisTimeShareManager.ApplyUnilluminatedCommitMissIfNeeded(__instance, __instance.CurrentIntendedTargetObject);
            __result = false;
            return false;
        }
    }

    /// <summary>
    /// Prevents unilluminated Aegis SARH missiles (mid-course, waiting for SPG-62, or mid-slew)
    /// from rolling a free hit on S-band mid-course updates inside 1 nmi: defers the vanilla
    /// interception roll while a dish can still settle, and forces a miss if CPA is reached
    /// without settled CW illumination.
    /// </summary>
    [HarmonyPatch]
    internal static class AegisUnilluminatedInterceptPatch
    {
        private const float MetersPerUnityUnit = 67.200066f;
        private static FieldInfo _stateMissileField;

        private struct DeferState
        {
            public Missile Missile;
            public ObjectBase TempTarget;
        }

        [HarmonyTargetMethod]
        private static MethodBase TargetMethod()
        {
            Type terminalType = AccessTools.Inner(typeof(Missile), "TerminalApproach");
            if (terminalType == null)
                return null;

            _stateMissileField = AccessTools.Field(terminalType, "_missile");
            return AccessTools.Method(terminalType, "ApproachTarget");
        }

        [HarmonyPrefix]
        private static void Prefix(object __instance, out DeferState __state)
        {
            __state = default;
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null || _stateMissileField == null)
                return;

            if (!(_stateMissileField.GetValue(__instance) is Missile missile) || !missile._isTargetAirborne)
                return;

            if (!AegisTimeShareManager.ShouldBlockSarhSeeker(missile))
                return;

            ObjectBase target = missile.CurrentTarget;
            if (target == null || target.IsDestroyed || target._type == ObjectBase.ObjectType.Chaff)
                return;

            if (missile._interceptionData.ContainsKey(target))
                return;

            float distU = (target.transform.position - missile.transform.position).magnitude;
            if (distU >= 28.0f)
                return;

            float distM = distU * MetersPerUnityUnit;
            if (AegisTimeShareMath.ShouldForceUnilluminatedMiss(distM, isBlockedFromCwLock: true))
            {
                missile._interceptionData[target] = false;
                missile._ignoreCollisions = true;
            }
            else
            {
                // Temporarily occupy _interceptionData[target] so vanilla skips CalculateInterceptionChance
                // (zero DM log spam, zero premature RNG roll) until CW illumination settles.
                missile._interceptionData[target] = true;
                __state.Missile = missile;
                __state.TempTarget = target;
            }
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(DeferState __state, Exception __exception)
        {
            if (__state.Missile != null && __state.TempTarget != null)
                __state.Missile._interceptionData.Remove(__state.TempTarget);
            return __exception;
        }
    }

    /// <summary>
    /// Prevents vanilla TerminalApproach.CheckSelfDestruct from aborting a mid-course SM-2/ESSM
    /// while it is healthily guided by own-ship SPY-1/SPY-6/SPY-7 datalink or slewing SPG-62.
    /// </summary>
    [HarmonyPatch]
    internal static class AegisMidCourseSelfDestructPatch
    {
        private static FieldInfo _stateMissileField;

        [HarmonyTargetMethod]
        private static MethodBase TargetMethod()
        {
            Type terminalType = AccessTools.Inner(typeof(Missile), "TerminalApproach");
            if (terminalType == null)
                return null;

            _stateMissileField = AccessTools.Field(terminalType, "_missile");
            return AccessTools.Method(terminalType, "CheckSelfDestruct");
        }

        [HarmonyPrefix]
        private static bool Prefix(object __instance)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance == null || _stateMissileField == null)
                return true;

            if (!(_stateMissileField.GetValue(__instance) is Missile missile))
                return true;

            return !AegisTimeShareManager.IsMidCourseOrWaiting(missile);
        }
    }
}
