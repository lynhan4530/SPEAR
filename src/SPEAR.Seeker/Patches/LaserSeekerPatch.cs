#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Enforces historically verified daylight-only laser pod night limits and
    /// two-leg 1.064 um atmospheric/cloud-deck extinction across SensorSystemLaserDesignator,
    /// LaserSeeker (fixing double-TransformPoint & 0-range weapons), HighlightWithLaserTask
    /// (blocking manual laser orders through overcast/fog/night), and WeaponSystem.GetStatus()
    /// (surfacing the specific optical block reason instead of generic "Laser can not paint target").
    /// Leaves mission-script _isLasedByTrigger targets completely untouched.
    /// </summary>
    [HarmonyPatch(typeof(SensorSystemLaserDesignator), nameof(SensorSystemLaserDesignator.LoadFromInI))]
    internal static class LaserDesignatorAuditPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SensorSystemLaserDesignator __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null)
                return;

            bool iniNight = __instance._nightCapable;
            bool effectiveNight = SeekerStateManager.OpticalClassifier.ResolveLaserPodNightCapable(
                __instance._systemName, iniNight);

            if (iniNight && !effectiveNight)
            {
                __instance._nightCapable = false;
                SeekerStateManager.LaserDayOnlyPodAuditedCount++;
                if (SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
                {
                    SeekerPlugin.Log.LogInfo(
                        $"[Seeker] Audited daylight-only laser designator '{__instance._systemName}' on '{__instance._baseObject?.DisplayNameShort}': NightCapable true -> false");
                }
            }
        }
    }

    [HarmonyPatch(typeof(SensorSystemLaserDesignator), nameof(SensorSystemLaserDesignator.CanLaserHitTarget))]
    internal static class LaserDesignatorCanHitPatch
    {
        [HarmonyPostfix]
        private static void Postfix(SensorSystemLaserDesignator __instance, ObjectBase targetObject, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || !__result || __instance == null || targetObject == null)
                return;

            if (targetObject._isLasedByTrigger)
                return;

            Vector3 desPos = __instance.SensorPosition;
            Vector3 targetPos = targetObject.transform.position;
            if (__instance._baseObject != null && !__instance._baseObject.isAirTarget())
                targetPos.y += 0.024f;

            int ownerUid = __instance._baseObject != null ? __instance._baseObject.UniqueID : 0;
            if (LaserSeekerHelpers.IsPodMasked(__instance._baseObject, desPos, targetPos))
            {
                __result = false;
                LaserSeekerHelpers.RecordFailure(ownerUid, targetObject.UniqueID, OpticalStatusFlags.PodMasked);
                return;
            }

            float slantM = (targetPos - desPos).magnitude * SpearUnits.MetersPerUnity;
            float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();

            LaserLinkEvalResult eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                slantM, desAltM, tgtAltM, __instance._nightCapable, in env);

            if (!eval.Allowed)
            {
                __result = false;
                LaserSeekerHelpers.RecordFailure(ownerUid, targetObject.UniqueID, eval.Flags);
            }
            else
            {
                LaserSeekerHelpers.ClearFailure(ownerUid, targetObject.UniqueID);
            }
        }
    }

    [HarmonyPatch(typeof(SensorSystemLaserDesignator), nameof(SensorSystemLaserDesignator.HasLaserDesignationSucceeded))]
    internal static class LaserDesignatorSucceedPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(
            SensorSystemLaserDesignator __instance,
            ObjectBase targetObject,
            WeaponBase guidingWeapon,
            ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || targetObject == null)
                return true;

            // Preserve mission triggers completely.
            if (targetObject._isLasedByTrigger)
                return true;

            // Let vanilla handle powered-off, inoperable, destroyed, or unassociated fast-fails.
            if (!__instance.IsOn.Value || __instance.Inoperable.Value || targetObject.IsDestroyed ||
                !__instance._associatedTargets.Contains(targetObject))
                return true;

            Vector3 desPos = __instance.SensorPosition;
            Vector3 targetPos = targetObject.transform.position;
            if (__instance._baseObject != null && !__instance._baseObject.isAirTarget())
                targetPos.y += 0.024f;

            float desSlantM = (targetPos - desPos).magnitude * SpearUnits.MetersPerUnity;
            float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();

            LaserLinkEvalResult eval;
            bool isBeamRider = guidingWeapon != null && guidingWeapon._ap != null &&
                               OpticalSeekerClassifier.IsBeamRiderAmmoId(guidingWeapon._ap._ammunitionFileName);

            if (guidingWeapon != null && !isBeamRider)
            {
                Vector3 seekerPos = guidingWeapon.getUnityPosition();
                float seekerSlantM = (targetPos - seekerPos).magnitude * SpearUnits.MetersPerUnity;
                float seekerAltM = Mathf.Max(0f, seekerPos.y * SpearUnits.MetersPerUnity);
                eval = OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(
                    desSlantM, desAltM, tgtAltM, seekerSlantM, seekerAltM, __instance._nightCapable, in env);
            }
            else
            {
                eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    desSlantM, desAltM, tgtAltM, __instance._nightCapable, in env);
            }

            if (isBeamRider)
            {
                eval = new LaserLinkEvalResult(
                    eval.Allowed,
                    eval.DesignatorToTargetTransmittance,
                    eval.TargetToSeekerTransmittance,
                    eval.CombinedTransmittance,
                    eval.Flags | OpticalStatusFlags.BeamRider,
                    eval.WorstCloudRelation);
            }

            int ownerUid = __instance._baseObject != null ? __instance._baseObject.UniqueID : 0;
            int weaponUid = guidingWeapon != null ? guidingWeapon.UniqueID : 0;
            if (LaserSeekerHelpers.IsPodMasked(__instance._baseObject, desPos, targetPos))
            {
                OpticalStatusFlags maskedFlags = OpticalStatusFlags.PodMasked | (isBeamRider ? OpticalStatusFlags.BeamRider : OpticalStatusFlags.None);
                if (guidingWeapon != null)
                {
                    LaserSeekerHelpers.RecordLaserTelemetry(
                        guidingWeapon,
                        targetObject.DisplayNameShort,
                        __instance._systemName,
                        desSlantM * (1f / SpearUnits.MetersPerNmi),
                        0f,
                        maskedFlags,
                        false);
                    guidingWeapon.ConnectionLost.Value = true;
                }
                LaserSeekerHelpers.RecordFailure(ownerUid, targetObject.UniqueID, maskedFlags, weaponUid);
                __result = false;
                return false;
            }

            if (guidingWeapon != null)
            {
                LaserSeekerHelpers.RecordLaserTelemetry(
                    guidingWeapon,
                    targetObject.DisplayNameShort,
                    __instance._systemName,
                    desSlantM * (1f / SpearUnits.MetersPerNmi),
                    eval.CombinedTransmittance,
                    eval.Flags,
                    eval.Allowed);
            }

            if (!eval.Allowed)
            {
                LaserSeekerHelpers.RecordFailure(ownerUid, targetObject.UniqueID, eval.Flags, weaponUid);
                if (guidingWeapon != null)
                    guidingWeapon.ConnectionLost.Value = true;
                __result = false;
                return false;
            }

            LaserSeekerHelpers.ClearFailure(ownerUid, targetObject.UniqueID, weaponUid);
            return true;
        }
    }

    [HarmonyPatch(typeof(LaserSeeker), nameof(LaserSeeker.isInRange), new[] { typeof(Vector3) })]
    internal static class LaserSeekerIsInRangePatch
    {
        private static readonly AccessTools.FieldRef<LaserSeeker, ObjectBase> TargetObjectRef =
            AccessTools.FieldRefAccess<LaserSeeker, ObjectBase>("_targetObject");
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");
        private static readonly AccessTools.FieldRef<SeekerBase, AmmunitionParameters> ApRef =
            AccessTools.FieldRefAccess<SeekerBase, AmmunitionParameters>("_ap");
        private static readonly AccessTools.FieldRef<SeekerBase, GameObject> MountObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, GameObject>("_mountObject");

        [HarmonyPrefix]
        private static bool Prefix(LaserSeeker __instance, Vector3 targetPosition, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null ||
                TargetObjectRef == null || AmmoObjectRef == null || ApRef == null || MountObjectRef == null)
                return true;

            ObjectBase targetObj = TargetObjectRef(__instance);
            // Leave mission-script trigger lasing completely untouched.
            if (targetObj != null && targetObj._isLasedByTrigger)
                return true;

            WeaponBase ammoObj = AmmoObjectRef(__instance);
            AmmunitionParameters ap = ApRef(__instance);
            if (ammoObj == null || ap == null)
                return true;

            SensorSystemLaserDesignator des = __instance.GuidingDesignator?.Value;
            if (des == null || des.Inoperable.Value)
            {
                __result = false;
                return false;
            }

            GameObject mount = des._mountObject;
            MountObjectRef(__instance) = mount;
            if (mount == null)
            {
                __result = false;
                return false;
            }

            // Fix vanilla double-TransformPoint bug (was mount.TransformPoint(mount.localPosition)).
            Vector3 desPos = des.SensorPosition;
            Vector3 seekerPos = ammoObj.getUnityPosition();
            float desDistU = (targetPosition - desPos).magnitude;
            float seekerDistU = (targetPosition - seekerPos).magnitude;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveLaserProfile(ap, ammoObj);
            bool usedRangeFallback = ap._seekerPassiveRange <= 0.05f;
            float effSeekerRangeU = usedRangeFallback
                ? profile.FallbackPassiveRangeNm * SpearUnits.UnityPerNmi
                : ap._seekerPassiveRange;

            if (desDistU >= des._maxRange || seekerDistU >= effSeekerRangeU)
            {
                __result = false;
                return false;
            }

            int ownerUid = des._baseObject != null ? des._baseObject.UniqueID : 0;
            int targetUid = targetObj != null ? targetObj.UniqueID : 0;
            float seekerSlantM = seekerDistU * SpearUnits.MetersPerUnity;
            if (LaserSeekerHelpers.IsPodMasked(des._baseObject, desPos, targetPosition))
            {
                OpticalStatusFlags maskedFlags = OpticalStatusFlags.PodMasked;
                if (profile.IsBeamRider) maskedFlags |= OpticalStatusFlags.BeamRider;
                if (usedRangeFallback) maskedFlags |= OpticalStatusFlags.RangeFallback;
                LaserSeekerHelpers.RecordLaserTelemetry(
                    ammoObj,
                    targetObj != null ? targetObj.DisplayNameShort : "Target",
                    des._systemName,
                    seekerSlantM * (1f / SpearUnits.MetersPerNmi),
                    0f,
                    maskedFlags,
                    false);
                LaserSeekerHelpers.RecordFailure(ownerUid, targetUid, maskedFlags, ammoObj.UniqueID);
                __result = false;
                return false;
            }

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            float desSlantM = desDistU * SpearUnits.MetersPerUnity;
            float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
            float tgtAltM = Mathf.Max(0f, targetPosition.y * SpearUnits.MetersPerUnity);
            float seekerAltM = Mathf.Max(0f, seekerPos.y * SpearUnits.MetersPerUnity);

            LaserLinkEvalResult eval = profile.IsBeamRider
                ? OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    desSlantM, desAltM, tgtAltM, des._nightCapable, in env)
                : OpticalSeekerPhysicsMath.EvaluateTwoLegLaserLink(
                    desSlantM, desAltM, tgtAltM, seekerSlantM, seekerAltM, des._nightCapable, in env);

            OpticalStatusFlags flags = eval.Flags;
            if (profile.IsBeamRider) flags |= OpticalStatusFlags.BeamRider;
            if (usedRangeFallback) flags |= OpticalStatusFlags.RangeFallback;

            LaserSeekerHelpers.RecordLaserTelemetry(
                ammoObj,
                targetObj != null ? targetObj.DisplayNameShort : "Target",
                des._systemName,
                seekerSlantM * (1f / SpearUnits.MetersPerNmi),
                eval.CombinedTransmittance,
                flags,
                eval.Allowed);

            if (!eval.Allowed)
                LaserSeekerHelpers.RecordFailure(ownerUid, targetUid, flags, ammoObj.UniqueID);
            else
                LaserSeekerHelpers.ClearFailure(ownerUid, targetUid, ammoObj.UniqueID);

            __result = eval.Allowed;
            return false;
        }
    }

    /// <summary>
    /// Prevents manual "Designate with Laser" orders from latching a channel onto a target
    /// when clouds, fog/weather, or daylight-only night limits block every eligible pod on the unit.
    /// Turning OFF an existing designation (StopLaser) always passes through untouched.
    /// </summary>
    [HarmonyPatch(typeof(HighlightWithLaserTask), "OnExecute")]
    internal static class HighlightWithLaserTaskPatch
    {
        private static readonly AccessTools.FieldRef<ExtActionTask, ObjectBase> BaseObjectRef =
            AccessTools.FieldRefAccess<ExtActionTask, ObjectBase>("_baseObject");
        private static readonly MethodInfo FinishMethod =
            AccessTools.Method(typeof(HighlightWithLaserTask), "finish");

        [HarmonyPrefix]
        private static bool Prefix(HighlightWithLaserTask __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || BaseObjectRef == null)
                return true;

            ObjectBase source = BaseObjectRef(__instance);
            ObjectBase target = __instance._targetObject;
            if (source == null || target == null || source._obp == null || target._isLasedByTrigger)
                return true;

            // Never block turning OFF an existing laser designation.
            if (source._obp._laserSystems != null)
            {
                for (int i = 0; i < source._obp._laserSystems.Count; i++)
                {
                    SensorSystemLaserDesignator ls = source._obp._laserSystems[i];
                    if (ls != null && ls._associatedTargets != null && ls._associatedTargets.Contains(target))
                        return true;
                }
            }

            if (source._obp._sensorSystems == null)
                return true;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            Vector3 targetPos = target.transform.position;
            if (!source.isAirTarget())
                targetPos.y += 0.024f;
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);

            bool anyEligiblePod = false;
            bool anyAllowed = false;
            OpticalStatusFlags blockFlags = OpticalStatusFlags.None;

            for (int i = 0; i < source._obp._sensorSystems.Count; i++)
            {
                if (source._obp._sensorSystems[i] is not SensorSystemLaserDesignator des ||
                    !des.IsOn.Value || des.Inoperable.Value || des._mountObject == null)
                    continue;

                Vector3 desPos = des.SensorPosition;
                float distU = Vector3.Distance(targetPos, desPos);
                if (distU > des._maxRange)
                    continue;

                if (!des.IsObjectInFOV(desPos, des._mountObject.transform.forward, targetPos))
                    continue;

                anyEligiblePod = true;
                if (LaserSeekerHelpers.IsPodMasked(source, desPos, targetPos))
                {
                    blockFlags |= OpticalStatusFlags.PodMasked;
                    continue;
                }
                float slantM = distU * SpearUnits.MetersPerUnity;
                float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
                LaserLinkEvalResult eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    slantM, desAltM, tgtAltM, des._nightCapable, in env);

                if (eval.Allowed)
                {
                    anyAllowed = true;
                    break;
                }
                blockFlags |= eval.Flags;
            }

            if (anyEligiblePod && !anyAllowed)
            {
                LaserSeekerHelpers.RecordFailure(source.UniqueID, target.UniqueID, blockFlags);
                if (__instance._displayOrderText)
                {
                    string reason = LaserSeekerHelpers.DescribeBlockReason(blockFlags);
                    string msg = string.IsNullOrEmpty(reason)
                        ? Singleton<LanguageResourceHandler>.Instance.getText("OrderLog", "CannotLaser")
                        : $"Cannot laser — {reason}";
                    Globals._mainGameViewModel?.RaiseAlert(source, target, msg);
                    Singleton<VoiceMessage>.Instance?.PlayVoiceSequence("CannotLaser", source, target.GetMapContactID());
                }
                FinishMethod?.Invoke(__instance, null);
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Rejects manual player Attack orders for laser-guided weapons (AGM-123, LGBs, CLGP) upfront
    /// when no active taskforce buddy designator can paint the target and every operable pod on the
    /// shooter is blocked by overcast clouds, day-only night limits, or in-range weather/fog.
    /// Prevents units from getting stuck orbiting in MoveToEngagementPosition / LevelAttack.
    /// Leaves mission-script _isLasedByTrigger targets completely untouched.
    /// </summary>
    [HarmonyPatch(typeof(AttackTask), "OnExecute")]
    internal static class AttackTaskLaserGatePatch
    {
        private static readonly AccessTools.FieldRef<ExtActionTask, ObjectBase> BaseObjectRef =
            AccessTools.FieldRefAccess<ExtActionTask, ObjectBase>("_baseObject");
        private static readonly MethodInfo FinishMethod =
            AccessTools.Method(typeof(AttackTask), "finish");

        [HarmonyPrefix]
        private static bool Prefix(AttackTask __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || BaseObjectRef == null)
                return true;

            ObjectBase source = BaseObjectRef(__instance);
            ObjectBase target = __instance.targetObject?.value;
            string ammoName = __instance.ammunitionForEngage?.value;
            if (source == null || target == null || string.IsNullOrEmpty(ammoName) || target._isLasedByTrigger)
                return true;

            Ammunition ammo = source.getAmmunitionByName(ammoName);
            AmmunitionParameters ap = ammo?._ap;
            if (ap == null || !ap._requiresGuidance ||
                ap.GuidanceTypeForTarget(target) != AmmunitionParameters.GuidanceType.LaserHoming)
                return true;

            // Allow if any active taskforce buddy designator already paints this target cleanly
            // (matches WeaponSystem.PrepareLaserDesignator() — LOAL buddy-lasing stays intact).
            if (source._taskforce?._sensorSystemsLink != null &&
                source._taskforce._sensorSystemsLink.findLaserDesignatorFromTaskForceLink(target) != null)
                return true;

            if (source._obp?._sensorSystems == null)
                return true;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            Vector3 targetPos = target.transform.position;
            if (!source.isAirTarget())
                targetPos.y += 0.024f;
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);

            bool anyOperablePod = false;
            bool anyAllowed = false;
            OpticalStatusFlags blockFlags = OpticalStatusFlags.None;

            for (int i = 0; i < source._obp._sensorSystems.Count; i++)
            {
                if (source._obp._sensorSystems[i] is not SensorSystemLaserDesignator des ||
                    !des.IsOn.Value || des.Inoperable.Value || des._mountObject == null)
                    continue;

                anyOperablePod = true;
                Vector3 desPos = des.SensorPosition;
                float distU = Vector3.Distance(targetPos, desPos);
                float slantM = distU * SpearUnits.MetersPerUnity;
                float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);

                LaserLinkEvalResult eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    slantM, desAltM, tgtAltM, des._nightCapable, in env);

                // Cloud deck & day-only night limits block regardless of horizontal range;
                // precipitation/fog attenuation rejects upfront only when already inside pod range.
                bool hardBlocked = (eval.Flags & (OpticalStatusFlags.CloudBlocked | OpticalStatusFlags.DayOnlyPodNight)) != 0;
                bool weatherBlockedInRange = !eval.Allowed && distU <= des._maxRange &&
                                             (eval.Flags & OpticalStatusFlags.WeatherAttenuated) != 0;

                if (!hardBlocked && !weatherBlockedInRange)
                {
                    anyAllowed = true;
                    break;
                }

                blockFlags |= eval.Flags;
            }

            if (anyOperablePod && !anyAllowed)
            {
                LaserSeekerHelpers.RecordFailure(source.UniqueID, target.UniqueID, blockFlags);
                if (__instance._displayOrderText)
                {
                    string reason = LaserSeekerHelpers.DescribeBlockReason(blockFlags);
                    string weaponLabel = !string.IsNullOrEmpty(ap._displayedName) ? ap._displayedName : ammoName;
                    string msg = string.IsNullOrEmpty(reason)
                        ? Singleton<LanguageResourceHandler>.Instance.getText("OrderLog", "CannotLaser")
                        : $"Cannot engage with {weaponLabel} — {reason}";
                    Globals._mainGameViewModel?.RaiseAlert(source, target, msg);
                    Singleton<VoiceMessage>.Instance?.PlayVoiceSequence("CannotLaser", source, target.GetMapContactID());
                }
                FinishMethod?.Invoke(__instance, null);
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Surfaces the specific optical block reason ("Laser blocked by overcast clouds", etc.)
    /// in the weapon hardpoint/launcher tooltip instead of vanilla's generic "Laser can not paint target".
    /// </summary>
    [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.GetStatus))]
    internal static class WeaponSystemLaserStatusPatch
    {
        private static string _cachedVanillaText;

        [HarmonyPostfix]
        private static void Postfix(WeaponSystem __instance, ref string __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || string.IsNullOrEmpty(__result))
                return;

            if (__instance._engageState != WeaponSystem.EngageState.LaserCantPaintTarget)
                return;

            ObjectBase owner = __instance._baseObject;
            ObjectBase target = __instance._targetObject;
            if (owner == null || target == null)
                return;

            if (!LaserSeekerHelpers.TryGetActiveBlockReason(owner.UniqueID, target.UniqueID, out OpticalStatusFlags flags))
                return;

            string reason = LaserSeekerHelpers.DescribeBlockReason(flags);
            if (string.IsNullOrEmpty(reason))
                return;

            if (_cachedVanillaText == null && Singleton<LanguageResourceHandler>.InstanceExists())
                _cachedVanillaText = Singleton<LanguageResourceHandler>.Instance.getText("Status", "Weapon_LaserCantPaintTarget");

            if (!string.IsNullOrEmpty(_cachedVanillaText) && __result.Contains(_cachedVanillaText))
            {
                __result = __result.Replace(_cachedVanillaText, reason);
            }
        }
    }

    /// <summary>
    /// Adds smooth gimbal tracking (reusing SeekerKinematicsMath.StepLookDirection) and
    /// extended blind ballistic coast/reacquire (5.0 s SALH, 2.0 s beam-rider) to LaserSeeker.
    /// Leaves mission-script _isLasedByTrigger targets functional without interfering.
    /// </summary>
    [HarmonyPatch(typeof(LaserSeeker), "searchForTarget")]
    internal static class LaserSeekerSearchForTargetPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");
        private static readonly AccessTools.FieldRef<SeekerBase, AmmunitionParameters> ApRef =
            AccessTools.FieldRefAccess<SeekerBase, AmmunitionParameters>("_ap");
        private static readonly AccessTools.FieldRef<SeekerBase, double> TargetLastSeenTimeRef =
            AccessTools.FieldRefAccess<SeekerBase, double>("_targetLastSeenTime");
        private static readonly AccessTools.FieldRef<SeekerBase, List<ObjectBase>> IgnoredObjectsRef =
            AccessTools.FieldRefAccess<SeekerBase, List<ObjectBase>>("_ignoredObjects");
        private static readonly AccessTools.FieldRef<LaserSeeker, ObjectBase> TargetObjectRef =
            AccessTools.FieldRefAccess<LaserSeeker, ObjectBase>("_targetObject");
        private static readonly Func<LaserSeeker, ObjectBase, SensorEcho> CreateEchoFn =
            CreateDelegate<Func<LaserSeeker, ObjectBase, SensorEcho>>("createSensorEchoForLaserSeeker");
        private static readonly Func<LaserSeeker, SensorSystemLaserDesignator> AssignNewDesignatorFn =
            CreateDelegate<Func<LaserSeeker, SensorSystemLaserDesignator>>("assignNewDesignator");

        private static T CreateDelegate<T>(string name) where T : Delegate
        {
            MethodInfo mi = AccessTools.Method(typeof(LaserSeeker), name);
            return mi != null ? (T)Delegate.CreateDelegate(typeof(T), mi) : null;
        }

        [HarmonyPrefix]
        private static bool Prefix(LaserSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null ||
                AmmoObjectRef == null || ApRef == null || TargetLastSeenTimeRef == null ||
                IgnoredObjectsRef == null || TargetObjectRef == null || CreateEchoFn == null)
                return true;

            WeaponBase ammoObj = AmmoObjectRef(__instance);
            AmmunitionParameters ap = ApRef(__instance);
            if (ammoObj == null || ap == null)
                return true;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveLaserProfile(ap, ammoObj);
            var optRec = SeekerStateManager.GetOrCreateOpticalRecord(ammoObj, in profile);

            __instance._contactsInRange.Clear();
            Vector3 unityPosition = ammoObj.getUnityPosition();
            SensorEcho prevBest = __instance._strongestSensorEcho;
            // Trap fix: never fall back to TargetObjectRef ground truth while blind/coasting.
            ObjectBase prevLocked = __instance._lockedOnTarget ?? prevBest?._objectBase;
            __instance._lockedOnTarget = null;

            bool gimbalLimited = false;
            Vector3 lookDir = optRec != null
                ? OpticalGimbalHelper.StepLookDir(
                    optRec, ammoObj, in profile, unityPosition,
                    prevLocked, out gimbalLimited, out _)
                : ammoObj.transform.forward;

            for (int i = 0; i < __instance._potentialContacts.Count; i++)
            {
                ObjectBase candidate = __instance._potentialContacts[i];
                if (candidate != null && __instance.isInSensorFOV(unityPosition, lookDir, candidate))
                    __instance._contactsInRange.Add(candidate);
            }

            List<ObjectBase> ignored = IgnoredObjectsRef(__instance);
            float bestScore = 0f;
            __instance._strongestSensorEcho = null;

            for (int i = 0; i < __instance._contactsInRange.Count; i++)
            {
                ObjectBase item = __instance._contactsInRange[i];
                if (item == null || (ignored != null && ignored.Contains(item)))
                    continue;

                bool triggerLased = item._isLasedByTrigger;
                if (!triggerLased &&
                    (__instance.GuidingDesignator.Value == null ||
                     __instance.GuidingDesignator.Value._mountObject == null ||
                     !__instance.GuidingDesignator.Value.HasLaserDesignationSucceeded(item, ammoObj)))
                {
                    continue;
                }

                ammoObj.ConnectionLost.Value = false;
                SensorEcho echo = CreateEchoFn(__instance, item);
                if (echo == null)
                    continue;

                __instance._sensorEchoesInRange.Add(echo);
                if (__instance._lockedOnCountermeasure != null || echo._rcs > bestScore)
                {
                    bestScore = echo._rcs;
                    __instance._lockedOnTarget = item;
                    TargetLastSeenTimeRef(__instance) = GameTime.missionElapsedTime;
                    __instance._strongestSensorEcho = echo;
                    if (__instance._lockedOnCountermeasure != null)
                        break;
                }
            }

            bool hasFreshLock = __instance._strongestSensorEcho != null;
            if (optRec != null)
            {
                OpticalStatusFlags coastFlags = OpticalGimbalHelper.UpdateCoastAndReacquire(
                    optRec, in profile, hasFreshLock, out bool allowCoastHold);

                OpticalStatusFlags merged = optRec.Flags & ~(OpticalStatusFlags.GimbalLimited | OpticalStatusFlags.Coasting | OpticalStatusFlags.Reacquired);
                if (gimbalLimited)
                    merged |= OpticalStatusFlags.GimbalLimited;
                merged |= coastFlags;
                optRec.Flags = merged;
                optRec.LastEvalTime = GameTime.missionElapsedTime;

                if (!hasFreshLock)
                {
                    if (allowCoastHold)
                    {
                        __instance._strongestSensorEcho = prevBest;
                        return false;
                    }
                    __instance.GuidingDesignator.Value = null;
                    ammoObj.ConnectionLost.Value = true;
                    ammoObj._lostGuidanceTime = GameTime.missionElapsedTime;
                    if (AssignNewDesignatorFn != null)
                        __instance.GuidingDesignator.Value = AssignNewDesignatorFn(__instance);
                    return false;
                }
            }
            else if (!hasFreshLock)
            {
                if (GameTime.missionElapsedTime - TargetLastSeenTimeRef(__instance) < 2.0)
                {
                    __instance._strongestSensorEcho = prevBest;
                    return false;
                }
                __instance.GuidingDesignator.Value = null;
                ammoObj.ConnectionLost.Value = true;
                ammoObj._lostGuidanceTime = GameTime.missionElapsedTime;
                if (AssignNewDesignatorFn != null)
                    __instance.GuidingDesignator.Value = AssignNewDesignatorFn(__instance);
                return false;
            }

            if (prevBest == null || __instance._strongestSensorEcho._objectBase != prevBest._objectBase)
                __instance.OffsetStrongestEchoPosition();
            else
                __instance._strongestSensorEcho._localOffset = prevBest._localOffset;

            return false;
        }
    }

    /// <summary>
    /// Removes vanilla's IsHoldingLaserGuardFor early-return bypass so self-designating
    /// aircraft must still satisfy FOV, night capability, visual horizon, and LOS raycast checks.
    /// </summary>
    [HarmonyPatch(typeof(SensorSystemLaserDesignator), "TryDesignateTargetWithLaser")]
    internal static class LaserDesignatorTryDesignatePatch
    {
        private static readonly AccessTools.FieldRef<SensorSystemLaserDesignator, RaycastHit[]> HitAllRef =
            AccessTools.FieldRefAccess<SensorSystemLaserDesignator, RaycastHit[]>("_hitAll");

        [HarmonyPrefix]
        private static bool Prefix(
            SensorSystemLaserDesignator __instance,
            ObjectBase targetObject,
            bool initiating,
            ref ObjectBase __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || HitAllRef == null)
                return true;

            if (!__instance.IsOn.Value || __instance.Inoperable.Value || targetObject == null ||
                __instance._baseObject == null || __instance._mountObject == null)
            {
                __result = null;
                return false;
            }

            if (!initiating && (__instance._associatedTargets == null || !__instance._associatedTargets.Contains(targetObject)))
            {
                __result = null;
                return false;
            }

            Vector3 sensorPosition = __instance.SensorPosition;
            Vector3 targetPosition = targetObject.transform.position;
            if (!__instance._baseObject.isAirTarget())
                targetPosition.y += 0.024f;

            float slantU = (sensorPosition - targetPosition).magnitude;
            if (slantU > __instance._maxRange)
            {
                __result = null;
                return false;
            }

            if (!__instance.IsObjectInFOV(sensorPosition, __instance._mountObject.transform.forward, targetObject.transform.position))
            {
                __result = null;
                return false;
            }

            if (!__instance._nightCapable && Singleton<DynamicSky>.InstanceExists() &&
                Singleton<DynamicSky>.Instance.getSunlightIntensity() < OpticalSeekerPhysicsMath.DaylightSunlightThreshold)
            {
                __result = null;
                return false;
            }

            float horizonU = RadarCalculator.getRadarHorizon(
                sensorPosition.y,
                targetObject.VisibleAltitude,
                visual: true,
                Utils.TerrainAltForHorizon(__instance._baseObject, targetObject));
            Vector3 flatSensorPos = new Vector3(sensorPosition.x, targetPosition.y, sensorPosition.z);
            if ((flatSensorPos - targetPosition).magnitude > horizonU)
            {
                __result = null;
                return false;
            }

            RaycastHit[] hitAll = HitAllRef(__instance);
            if (hitAll == null || hitAll.Length == 0)
            {
                __result = null;
                return false;
            }

            Vector3 direction = targetPosition - sensorPosition;
            int hitCount = Physics.RaycastNonAlloc(sensorPosition, direction, hitAll, slantU + 0.1f, -131073);
            ObjectBase hitObj = null;
            for (int i = 0; i < hitCount; i++)
            {
                Transform hitRoot = hitAll[i].collider != null ? hitAll[i].collider.transform.root : null;
                if (hitRoot == null)
                    continue;
                ObjectBase candidate = hitRoot.GetComponentInChildren<ObjectBase>();
                if (candidate != null &&
                    (candidate.isUnit() || candidate._type == ObjectBase.ObjectType.Chaff) &&
                    candidate != __instance._baseObject)
                {
                    hitObj = candidate;
                    break;
                }
            }

            __result = hitObj;
            return false;
        }
    }

    /// <summary>
    /// Removes vanilla's duplicate TryToAddTarget(_targetObject) call in PrepareLaserDesignator()
    /// because FindHardpointLaserDesignatorForEngage() already registers the target on the pod.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSystem), "PrepareLaserDesignator")]
    internal static class WeaponSystemPrepareLaserDesignatorPatch
    {
        private static readonly Func<WeaponSystem, SensorSystemLaserDesignator> FindExternalFn =
            CreateDelegate("FindExternalLaserDesignatorForEngage");
        private static readonly Func<WeaponSystem, SensorSystemLaserDesignator> FindHardpointFn =
            CreateDelegate("FindHardpointLaserDesignatorForEngage");

        private static Func<WeaponSystem, SensorSystemLaserDesignator> CreateDelegate(string name)
        {
            MethodInfo mi = AccessTools.Method(typeof(WeaponSystem), name);
            return mi != null
                ? (Func<WeaponSystem, SensorSystemLaserDesignator>)Delegate.CreateDelegate(
                    typeof(Func<WeaponSystem, SensorSystemLaserDesignator>), mi)
                : null;
        }

        [HarmonyPrefix]
        private static bool Prefix(WeaponSystem __instance, ref bool __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || FindExternalFn == null || FindHardpointFn == null)
                return true;

            ObjectBase target = __instance._targetObject;
            if (target == null)
            {
                __instance._engageState = WeaponSystem.EngageState.LaserCantPaintTarget;
                __result = false;
                return false;
            }

            if (target._isLasedByTrigger)
            {
                __result = true;
                return false;
            }

            SensorSystemLaserDesignator des = FindExternalFn(__instance);
            if (des == null)
                des = FindHardpointFn(__instance); // Already calls TryToAddTarget(_targetObject).

            __instance._engageLaserDesignator = des;
            if (des == null)
            {
                __instance._engageState = WeaponSystem.EngageState.LaserCantPaintTarget;
                __result = false;
                return false;
            }

            __result = true;
            return false;
        }
    }

    /// <summary>
    /// Fixes vanilla LaserSeeker.setGuidingSystem() calling HasLaserDesignationSucceeded
    /// (which requires _associatedTargets membership) before TryToAddTarget.
    /// Atomically rolls back channel registration and any evicted target if two-leg check fails.
    /// </summary>
    [HarmonyPatch(typeof(LaserSeeker), nameof(LaserSeeker.setGuidingSystem))]
    internal static class LaserSeekerSetGuidingSystemPatch
    {
        private static readonly AccessTools.FieldRef<SeekerBase, WeaponBase> AmmoObjectRef =
            AccessTools.FieldRefAccess<SeekerBase, WeaponBase>("_ammoObject");
        private static readonly AccessTools.FieldRef<LaserSeeker, ObjectBase> TargetObjectRef =
            AccessTools.FieldRefAccess<LaserSeeker, ObjectBase>("_targetObject");

        [HarmonyPrefix]
        private static bool Prefix(LaserSeeker __instance)
        {
            if (!SeekerPlugin.IsActive || __instance == null || AmmoObjectRef == null || TargetObjectRef == null)
                return true;

            WeaponBase ammoObj = AmmoObjectRef(__instance);
            ObjectBase targetObj = TargetObjectRef(__instance);
            if (ammoObj == null || targetObj == null)
                return false;

            // Leave mission-script trigger lasing completely untouched.
            if (targetObj._isLasedByTrigger)
                return true;

            SensorSystemLaserDesignator tfDes = ammoObj._taskforce?._sensorSystemsLink != null
                ? ammoObj._taskforce._sensorSystemsLink.findLaserDesignatorFromTaskForceLink(targetObj, ammoObj)
                : null;
            __instance.GuidingDesignator.Value = tfDes;

            if (__instance.GuidingDesignator.Value == null &&
                ammoObj._launchPlatform != null &&
                ammoObj._launchPlatform._obp?._sensorSystems != null)
            {
                var sensors = ammoObj._launchPlatform._obp._sensorSystems;
                for (int i = 0; i < sensors.Count; i++)
                {
                    if (sensors[i] is not SensorSystemLaserDesignator ls || ls._systemType != BaseSystem.SystemType.SensorLaserDesignator)
                        continue;

                    bool wasAssociated = ls._associatedTargets != null && ls._associatedTargets.Contains(targetObj);
                    if (!wasAssociated && !ls.CanLaserHitTarget(targetObj, initiating: true))
                        continue;

                    ObjectBase evicted = null;
                    if (!wasAssociated && ls._associatedTargets != null)
                    {
                        int maxCh = ls._targetChannels > 0 ? ls._targetChannels : 1;
                        if (ls._associatedTargets.Count >= maxCh && ls._associatedTargets.Count > 0)
                            evicted = ls._associatedTargets[0];
                        ls.TryToAddTarget(targetObj);
                    }

                    if (ls.HasLaserDesignationSucceeded(targetObj, ammoObj))
                    {
                        __instance.GuidingDesignator.Value = ls;
                        ammoObj._laserDesignatorOnTheLaunchPlatform = true;
                        break;
                    }

                    if (!wasAssociated && ls._associatedTargets != null)
                    {
                        ls._associatedTargets.Remove(targetObj);
                        if (evicted != null && !ls._associatedTargets.Contains(evicted))
                            ls._associatedTargets.Insert(0, evicted);
                    }
                }
            }

            if (__instance.GuidingDesignator.Value != null)
                ammoObj.ConnectionLost.Value = false;

            return false;
        }
    }

    /// <summary>
    /// Caps LaserHoming missiles (AGM-123, AGM-65E, Kh-25L/29L, etc.) to own operable
    /// laser designator range when neither an external taskforce designator nor a mission
    /// _isLasedByTrigger designator is active (matching vanilla's Bomb-only cap).
    /// </summary>
    [HarmonyPatch(typeof(ObjectBase), "GetWeaponSeekerLimit")]
    internal static class ObjectBaseLaserMissileRangeCapPatch
    {
        [HarmonyPostfix]
        private static void Postfix(
            ObjectBase __instance,
            ObjectBase targetObject,
            Ammunition ammo,
            AmmunitionParameters.GuidanceType guidanceType,
            ref float __result)
        {
            if (!SeekerPlugin.IsActive || __instance == null || ammo?._ap == null)
                return;

            if (guidanceType != AmmunitionParameters.GuidanceType.LaserHoming ||
                ammo._ap._type != Ammunition.Type.Missile ||
                ammo._ap._midCourseCorrection.AllowsLauncherGuidance)
            {
                return;
            }

            if (targetObject != null && targetObject._isLasedByTrigger)
                return;

            if (targetObject != null &&
                __instance._taskforce?._sensorSystemsLink != null &&
                __instance._taskforce._sensorSystemsLink.findLaserDesignatorFromTaskForceLink(targetObject) != null)
            {
                return;
            }

            float ownRangeU = __instance.BestOperableLaserDesignatorRange();
            float passiveRangeU = ammo._ap._seekerPassiveRange > 0f
                ? ammo._ap._seekerPassiveRange
                : SeekerStateManager.ResolveLaserProfile(ammo._ap).FallbackPassiveRangeNm * SpearUnits.UnityPerNmi;

            __result = Mathf.Min(passiveRangeU, ownRangeU);
        }
    }

    /// <summary>
    /// Relaxes WeaponSystemHardpoint.CheckRange()'s strict nose-cone _seekerFOV * 0.5f check
    /// to a forward ballistic/glide release basket strictly for LOAL laser-guided bombs
    /// (Paveway I/II/III, KAB-500L/1500L, etc.). LOBL munitions (AGM-65E, non-DL TV bombs)
    /// retain vanilla's strict seeker FOV check.
    /// </summary>
    [HarmonyPatch(typeof(WeaponSystemHardpoint), "CheckRange")]
    internal static class WeaponSystemHardpointCheckRangePatch
    {
        private static readonly MethodInfo MethodVector3Angle =
            AccessTools.Method(typeof(Vector3), nameof(Vector3.Angle), new[] { typeof(Vector3), typeof(Vector3) });
        private static readonly MethodInfo MethodEffectiveAngle =
            AccessTools.Method(typeof(WeaponSystemHardpointCheckRangePatch), nameof(EffectiveBombFovAngle));

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int replaced = 0;

            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].Calls(MethodVector3Angle))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = MethodEffectiveAngle;
                    codes.Insert(i, new CodeInstruction(OpCodes.Ldarg_1)); // targetPosition
                    codes.Insert(i, new CodeInstruction(OpCodes.Ldarg_0)); // this (WeaponSystemHardpoint)
                    replaced++;
                    break;
                }
            }

            if (replaced == 0 && SeekerPlugin.Log != null)
                SeekerPlugin.Log.LogWarning("[Seeker] CheckRange Vector3.Angle site not found; LOAL bomb basket transpiler skipped.");

            return codes;
        }

        private static float EffectiveBombFovAngle(
            Vector3 from,
            Vector3 to,
            WeaponSystemHardpoint instance,
            Vector3 targetPosition)
        {
            float rawAngleDeg = Vector3.Angle(from, to);
            if (!SeekerPlugin.IsActive || instance == null || instance._baseObject == null || instance._ammoForEngage?._ap == null)
                return rawAngleDeg;

            AmmunitionParameters ap = instance._ammoForEngage._ap;
            if (ap._type != Ammunition.Type.Bomb)
                return rawAngleDeg;

            if (ap.GuidanceTypeForTarget(instance._targetObject) != AmmunitionParameters.GuidanceType.LaserHoming)
                return rawAngleDeg;

            if (!SeekerStateManager.OpticalClassifier.IsLoalLaserBomb(ap._ammunitionFileName, isBomb: true))
                return rawAngleDeg;

            Vector3 ownerPos = instance._baseObject.transform.position;
            float dx = targetPosition.x - ownerPos.x;
            float dz = targetPosition.z - ownerPos.z;
            float horizDistM = Mathf.Sqrt(dx * dx + dz * dz) * SpearUnits.MetersPerUnity;
            float altOverTargetM = Mathf.Max(0f, (ownerPos.y - Mathf.Max(0f, targetPosition.y)) * SpearUnits.MetersPerUnity);
            float speedMps = instance._baseObject._velocityInUnity * SpearUnits.MetersPerUnity;
            float nominalMaxM = ap._launchRangesInUnity.y * SpearUnits.MetersPerUnity;
            float glideRatio = AiWeatherStrikeMath.ResolveBombGlideRatio(ap._ammunitionFileName, isGuided: true);

            return AiWeatherStrikeMath.IsWithinLoalBombReleaseBasket(
                rawAngleDeg, horizDistM, altOverTargetM, speedMps, nominalMaxM, glideRatio)
                ? 0f
                : 180f;
        }
    }

    internal static class LaserSeekerHelpers
    {
        private readonly struct FailureKey : IEquatable<FailureKey>
        {
            internal readonly int OwnerUid;
            internal readonly int TargetUid;
            internal readonly int WeaponUid; // 0 = single-leg designator, >0 = two-leg weapon-specific

            internal FailureKey(int ownerUid, int targetUid, int weaponUid)
            {
                OwnerUid = ownerUid;
                TargetUid = targetUid;
                WeaponUid = weaponUid;
            }

            public bool Equals(FailureKey other) =>
                OwnerUid == other.OwnerUid && TargetUid == other.TargetUid && WeaponUid == other.WeaponUid;

            public override bool Equals(object obj) => obj is FailureKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = OwnerUid;
                    h = (h * 397) ^ TargetUid;
                    h = (h * 397) ^ WeaponUid;
                    return h;
                }
            }
        }

        private struct FailureEntry
        {
            internal OpticalStatusFlags ReasonCategory;
            internal OpticalStatusFlags RawFlags;
            internal double LastSeenTime;
        }

        // Deduplicates per-tick retries into unique blocked engagements per (owner, target, weapon).
        // Keeping weaponUid=0 separate from weaponUid>0 prevents single-leg buddy CanLaserHitTarget()
        // passes from clearing a two-leg weapon's CloudBlocked entry and re-incrementing Cloud Block.
        private static readonly Dictionary<FailureKey, FailureEntry> _activeFailures = new Dictionary<FailureKey, FailureEntry>(32);

        internal static void ClearFailureState()
        {
            _activeFailures.Clear();
        }

        internal static void RecordFailure(int ownerUid, int targetUid, OpticalStatusFlags flags, int weaponUid = 0)
        {
            OpticalStatusFlags category = NormalizeReasonCategory(flags);
            if (category == OpticalStatusFlags.None)
                return;

            var key = new FailureKey(ownerUid, targetUid, weaponUid);
            double now = GameTime.missionElapsedTime;
            bool isNewTransition = true;
            if (_activeFailures.TryGetValue(key, out FailureEntry existing))
            {
                if (existing.ReasonCategory == category && (now - existing.LastSeenTime) <= 10.0)
                    isNewTransition = false;
            }

            _activeFailures[key] = new FailureEntry
            {
                ReasonCategory = category,
                RawFlags = flags,
                LastSeenTime = now
            };

            if (!isNewTransition)
                return;

            if (category == OpticalStatusFlags.DayOnlyPodNight)
                SeekerStateManager.LaserDayOnlyBlockedEvents++;
            else if (category == OpticalStatusFlags.CloudBlocked)
                SeekerStateManager.LaserCloudBlockedEvents++;
            else if (category == OpticalStatusFlags.PodMasked)
                SeekerStateManager.LaserPodMaskedEvents++;
            else if (category == OpticalStatusFlags.WeatherAttenuated)
                SeekerStateManager.LaserWeatherBlockedEvents++;
        }

        /// <summary>
        /// Zero-allocation pre-launch query checking whether a unit carries an operable,
        /// powered-on laser designator with a free channel (or already painting target)
        /// that can lase target through current range, horizon, night, cloud deck, weather,
        /// and 12-deg ventral pod-masking constraints. Leaves _isLasedByTrigger untouched.
        /// </summary>
        internal static bool CanUnitDesignateTarget(
            ObjectBase designatorUnit,
            ObjectBase target,
            out OpticalStatusFlags flags,
            out SensorSystemLaserDesignator bestPod)
        {
            flags = OpticalStatusFlags.None;
            bestPod = null;

            if (designatorUnit == null || target == null || designatorUnit.IsDestroyed || target.IsDestroyed)
                return false;

            List<SensorSystemLaserDesignator> laserSystems = designatorUnit._obp?._laserSystems;
            if (laserSystems == null || laserSystems.Count == 0)
                return false;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            Vector3 targetPos = target.transform.position;
            if (!designatorUnit.isAirTarget())
                targetPos.y += 0.024f;
            float tgtAltM = Mathf.Max(0f, targetPos.y * SpearUnits.MetersPerUnity);

            bool foundExisting = false;
            float bestRangeU = -1f;
            OpticalStatusFlags combinedBlockFlags = OpticalStatusFlags.None;

            for (int i = 0; i < laserSystems.Count; i++)
            {
                SensorSystemLaserDesignator pod = laserSystems[i];
                if (pod == null || pod.IsDestroyed || pod.Inoperable.Value || !pod.IsOn.Value || pod._mountObject == null)
                    continue;

                bool alreadyOnTarget = pod._associatedTargets != null && pod._associatedTargets.Contains(target);
                int maxChannels = pod._targetChannels > 0 ? pod._targetChannels : 1;
                int usedChannels = pod._associatedTargets != null ? pod._associatedTargets.Count : 0;
                if (!alreadyOnTarget && usedChannels >= maxChannels)
                    continue;

                Vector3 desPos = pod.SensorPosition;
                float distU = Vector3.Distance(targetPos, desPos);
                if (distU > pod._maxRange)
                    continue;

                float horizonU = RadarCalculator.getRadarHorizon(
                    desPos.y, target.VisibleAltitude, visual: true, Utils.TerrainAltForHorizon(designatorUnit, target));
                float flatDistU = Vector3.Distance(new Vector3(desPos.x, targetPos.y, desPos.z), targetPos);
                if (flatDistU > horizonU)
                    continue;

                if (IsPodMasked(designatorUnit, desPos, targetPos))
                {
                    combinedBlockFlags |= OpticalStatusFlags.PodMasked;
                    continue;
                }

                float slantM = distU * SpearUnits.MetersPerUnity;
                float desAltM = Mathf.Max(0f, desPos.y * SpearUnits.MetersPerUnity);
                LaserLinkEvalResult eval = OpticalSeekerPhysicsMath.EvaluateDesignatorLeg(
                    slantM, desAltM, tgtAltM, pod._nightCapable, in env);
                if (!eval.Allowed)
                {
                    combinedBlockFlags |= eval.Flags;
                    continue;
                }

                bool takeThis = bestPod == null ||
                                (alreadyOnTarget && !foundExisting) ||
                                (alreadyOnTarget == foundExisting && pod._maxRange > bestRangeU);
                if (takeThis)
                {
                    bestPod = pod;
                    foundExisting = alreadyOnTarget;
                    bestRangeU = pod._maxRange;
                    flags = eval.Flags;
                }
            }

            if (bestPod != null)
                return true;

            flags = combinedBlockFlags;
            return false;
        }

        internal static void ClearFailure(int ownerUid, int targetUid, int weaponUid = 0)
        {
            _activeFailures.Remove(new FailureKey(ownerUid, targetUid, weaponUid));
        }

        internal static bool TryGetActiveBlockReason(int ownerUid, int targetUid, out OpticalStatusFlags flags)
        {
            var key = new FailureKey(ownerUid, targetUid, 0);
            if (_activeFailures.TryGetValue(key, out FailureEntry entry) &&
                (GameTime.missionElapsedTime - entry.LastSeenTime) <= 5.0)
            {
                flags = entry.RawFlags;
                return true;
            }
            flags = OpticalStatusFlags.None;
            return false;
        }

        internal static bool IsPodMasked(ObjectBase owner, Vector3 designatorPos, Vector3 targetPos)
        {
            if (owner == null || !owner.isAirTarget())
                return false;

            Vector3 toTarget = targetPos - designatorPos;
            if (toTarget.sqrMagnitude < 1e-6f)
                return false;

            Vector3 localDir = owner.transform.InverseTransformDirection(toTarget.normalized);
            return OpticalSeekerPhysicsMath.IsAirborneLaserPodMasked(localDir.y);
        }

        internal static string DescribeBlockReason(OpticalStatusFlags flags)
        {
            if ((flags & OpticalStatusFlags.DayOnlyPodNight) != 0)
                return "Day-only laser pod (night)";
            if ((flags & OpticalStatusFlags.CloudBlocked) != 0)
                return "Laser blocked by overcast clouds";
            if ((flags & OpticalStatusFlags.PodMasked) != 0)
                return "Laser pod masked by aircraft body";
            if ((flags & OpticalStatusFlags.WeatherAttenuated) != 0)
                return "Laser blocked by weather/fog";
            return string.Empty;
        }

        internal static void RecordLaserTelemetry(
            WeaponBase weapon,
            string targetName,
            string designatorName,
            float slantRangeNm,
            float transmittance,
            OpticalStatusFlags flags,
            bool allowed)
        {
            if (weapon == null || weapon._ap == null)
                return;

            OpticalSeekerProfile profile = SeekerStateManager.ResolveLaserProfile(weapon._ap, weapon);
            var rec = SeekerStateManager.GetOrCreateOpticalRecord(weapon, in profile);
            if (rec == null)
                return;

            bool wasBlocked = rec.LastBlocked;
            rec.TargetName = targetName ?? string.Empty;
            rec.SourceName = designatorName ?? string.Empty;
            rec.SlantRangeNm = slantRangeNm;
            rec.Transmittance = transmittance;
            rec.Flags = flags;
            rec.LastBlocked = !allowed;
            rec.LastEvalTime = GameTime.missionElapsedTime;

            if (!wasBlocked && !allowed && SeekerConfig.VerboseLogging && SeekerPlugin.Log != null)
            {
                SeekerPlugin.Log.LogInfo(
                    $"[Seeker] Laser link blocked for '{rec.AmmoName}' ({designatorName}): flags={flags}, T={transmittance:F2}");
            }
        }

        private static OpticalStatusFlags NormalizeReasonCategory(OpticalStatusFlags flags)
        {
            if ((flags & OpticalStatusFlags.DayOnlyPodNight) != 0)
                return OpticalStatusFlags.DayOnlyPodNight;
            if ((flags & OpticalStatusFlags.CloudBlocked) != 0)
                return OpticalStatusFlags.CloudBlocked;
            if ((flags & OpticalStatusFlags.PodMasked) != 0)
                return OpticalStatusFlags.PodMasked;
            if ((flags & OpticalStatusFlags.WeatherAttenuated) != 0)
                return OpticalStatusFlags.WeatherAttenuated;
            return OpticalStatusFlags.None;
        }
    }
}
