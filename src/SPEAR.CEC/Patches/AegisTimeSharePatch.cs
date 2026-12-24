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
        private static void EnsureAegisMidCourseChannels(WeaponSystem __instance, Ammunition ammo)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null || ammo?._ap == null)
                return;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ammo._ap,
                requireArrayOn: false,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                CecCapability.EnsureMidCourseChannels(midCourseArray);
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeWeaponChannels),
            new[] { typeof(AmmunitionParameters) })]
        [HarmonyPrefix]
        private static void EnsureAegisMidCourseChannelsForWeaponCheck(WeaponSystem __instance, AmmunitionParameters ap)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null || ap == null)
                return;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ap,
                requireArrayOn: false,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                CecCapability.EnsureMidCourseChannels(midCourseArray);
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.hasFreeWeaponChannel))]
        [HarmonyPrefix]
        private static void EnsureAegisMidCourseChannelsForActiveEngage(WeaponSystem __instance)
        {
            if (!CecPlugin.IsLoaded || EgBridge.IsActive || __instance?._baseObject == null)
                return;

            AmmunitionParameters ap = __instance._ammoForEngage?._ap;
            if (ap == null)
                return;

            if (AegisTimeShareManager.TryFindOwnShipAegisPair(
                __instance._baseObject,
                __instance,
                ap,
                requireArrayOn: false,
                out SensorSystemRadar midCourseArray,
                out _))
            {
                CecCapability.EnsureMidCourseChannels(midCourseArray);
            }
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
                HorizonRangeRef(__instance) = RadarCalculator.getRadarHorizon(
                    array._mountObject.transform.position.y,
                    ap.FcrTrackedAltitude(targetObject),
                    visual: false,
                    Utils.TerrainAltForHorizon(array._baseObject, targetObject));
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
            array.setTargetObject(target);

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
