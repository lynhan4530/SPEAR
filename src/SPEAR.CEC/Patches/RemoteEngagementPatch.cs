#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using UnityEngine;

namespace SPEAR.CEC.Patches
{
    [HarmonyPatch]
    internal static class AttackingStateUpdateDisplayedRangePatch
    {
        private static PropertyInfo _sourceProp;
        private static PropertyInfo _ammunitionProp;
        private static int _lastLoggedTargetId = -1;

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            Type t = AccessTools.TypeByName("SeapowerUI.ViewModels.AttackingState");
            if (t != null)
            {
                _sourceProp = AccessTools.Property(t, "Source");
                _ammunitionProp = AccessTools.Property(t, "Ammunition");

                MethodInfo m = AccessTools.Method(t, "UpdateDisplayedRange", new Type[] { typeof(object), typeof(Ammunition) });
                if (m != null) yield return m;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(object __instance, object v, Ammunition ammo)
        {
            try
            {
                if (__instance == null || !(v is MapUnitViewModel muvm) || muvm.Unit == null)
                    return;

                ObjectBase shooter = _sourceProp?.GetValue(__instance) as ObjectBase;
                ObjectBase target = muvm.Unit.BaseObject;
                if (shooter == null || target == null || shooter == target)
                    return;

                Ammunition effectiveAmmo = ammo;
                if (effectiveAmmo?._ap == null && _ammunitionProp != null)
                {
                    string ammoName = _ammunitionProp.GetValue(__instance) as string;
                    if (!string.IsNullOrEmpty(ammoName))
                        effectiveAmmo = shooter.getAmmunitionByName(ammoName);
                }

                if (effectiveAmmo?._ap == null)
                    return;

                CecDebugOverlay.RecordAttackHover(shooter, target, effectiveAmmo);

                bool localSight = CecCapability.HasLocalRadarSight(shooter, target);
                if (localSight)
                    return;

                string tag = CecCapability.GetHoverTelemetryTag(shooter, effectiveAmmo._ap, target);
                if (string.IsNullOrEmpty(tag))
                    return;

                if (target.UniqueID != _lastLoggedTargetId)
                {
                    _lastLoggedTargetId = target.UniqueID;
                    string cleanTag = tag.Replace("<LineBreak/>", " ")
                        .Replace("<Run Foreground=\"#FF00FF00\">", "[")
                        .Replace("<Run Foreground=\"#FFFFFF00\">", "[")
                        .Replace("<Run Foreground=\"#FF00FFFF\">", "[")
                        .Replace("</Run>", "]");
                    CecDebugOverlay.LogToDm($"[CEC Target Hover] Shooter: {shooter.FullIDData()} -> Target: {target.FullIDData()} | LocalSight: {localSight} | Telemetry: {cleanTag}", "lime");
                }

                string current = muvm.ContactMouseoverInfo;
                if (string.IsNullOrEmpty(current))
                {
                    muvm.ContactMouseoverInfo = tag.EndsWith("<LineBreak/>", StringComparison.Ordinal)
                        ? tag.Substring(0, tag.Length - "<LineBreak/>".Length)
                        : tag;
                }
                else if (!current.Contains(tag))
                {
                    muvm.ContactMouseoverInfo = tag + current;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] AttackingStateUpdateDisplayedRangePatch exception: {ex}");
            }
        }
    }

    /// <summary>
    /// Enables real-world CEC / NIFC-CA / APAR / Russian / PLAN cooperative engagement capabilities:
    /// <list type="bullet">
    ///   <item>
    ///     <b>Synthetic Datalink Compatibility (<see cref="SensorSystem.CanGuideAmmo"/>):</b>
    ///     Allows compatible AWACS / ship search radars to provide mid-course datalink updates to
    ///     ARH + MidCourseCorrection missiles and enforces doctrinal SARH illuminator matching.
    ///   </item>
    ///   <item>
    ///     <b>Engage-on-Remote / Launch-on-Remote (OTH &amp; EMCON):</b>
    ///     Gates pre-launch vision and FCR range gates behind <see cref="CecCapability.CanPerformLaunchOnRemote"/>
    ///     so Tier 1 ARH missiles and Forward Pass SARH engagements succeed while Tier 2 Cue Only contacts
    ///     require local radar lock to leave the rail.
    ///   </item>
    /// </list>
    /// </summary>
    [HarmonyPatch]
    internal static class RemoteEngagementPatch
    {
        [ThreadStatic]
        internal static AmmunitionParameters ActiveSensorRangeAmmo;

        internal static bool SupportsCooperativeGuidance(AmmunitionParameters ap)
        {
            if (ap == null)
                return false;

            if (CecCapability.IsSarhMissile(ap))
                return true;

            return ap._midCourseCorrection != null
                   && ap._midCourseCorrection.AllowsLauncherGuidance;
        }

        /// <summary>
        /// Filters <see cref="SensorSystem.CanGuideAmmo"/> through <see cref="CecCapability.CanSensorGuideAmmo"/>,
        /// and scopes <c>ExtendedGuidance.Runtime.Illuminator</c> searches to compatible non-EMCON illuminators.
        /// </summary>
        [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.CanGuideAmmo))]
        [HarmonyPostfix]
        private static void CanGuideAmmo_Postfix(SensorSystem __instance, AmmunitionParameters ap, ref bool __result)
        {
            try
            {
                if (!__result)
                    return;

                __result = CecCapability.CanSensorGuideAmmo(__instance, ap);
                if (!__result || EgBridge.ActiveEgIlluminatorMissile == null || !(__instance is SensorSystemRadar illumRadar))
                    return;

                Missile illumMissile = EgBridge.ActiveEgIlluminatorMissile;
                ObjectBase trueLauncher = illumMissile._weaponSystem?._baseObject ?? illumMissile._launchPlatform;
                AmmunitionParameters effectiveAp = illumMissile._ap ?? ap;
                bool isNativeBatteryFcr = trueLauncher != null
                    && CecCapability.IsNativeExternalBatteryFcr(trueLauncher, illumRadar, illumMissile._weaponSystem);

                if (!CecCapability.CanRadarIlluminateSarh(illumRadar, effectiveAp, trueLauncher, illumMissile._weaponSystem))
                {
                    __result = false;
                    return;
                }

                ObjectBase illumHost = illumRadar._baseObject;
                if (illumHost != null)
                {
                    bool allowOwnTerminalLor = trueLauncher != null
                        && (illumHost == trueLauncher || isNativeBatteryFcr)
                        && CecCapability.GetPlatformProfile(trueLauncher).CecTier == CecTier.Tier1
                        && illumMissile.CurrentIntendedTargetObject != null
                        && !CecCapability.HasForwardPassIlluminatorCoverage(trueLauncher, effectiveAp, illumMissile.CurrentIntendedTargetObject);

                    var hostTier = CecCapability.GetPlatformProfile(illumHost).CecTier;
                    if (!allowOwnTerminalLor
                        && (hostTier == CecTier.Tier1 || hostTier == CecTier.Tier2)
                        && CecCapability.IsPlatformInAirRadarEmcon(illumHost))
                    {
                        __result = false;
                        return;
                    }
                }

                if (trueLauncher != null && illumHost != null && illumHost != trueLauncher && !isNativeBatteryFcr)
                {
                    var interaction = CecCapability.EvaluateInteraction(trueLauncher, illumHost);
                    if (interaction != InteractionTier.Tier1_FullCec
                        && interaction != InteractionTier.Tier2_MidcourseRescue
                        && interaction != InteractionTier.SatcomGlobal
                        && interaction != InteractionTier.Tier1_IntraFlightOnly)
                    {
                        __result = false;
                        return;
                    }

                    if (!trueLauncher.IsDestroyed)
                    {
                        float linkDist = CecCapability.HorizontalDistance(
                            trueLauncher.transform.position,
                            illumHost.transform.position);
                        if (!CecCapability.ArePlatformsInDatalinkReach(trueLauncher, illumHost, linkDist))
                        {
                            __result = false;
                            return;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] CanGuideAmmo_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// When a CEC-capable platform checks <c>ObjectBase.GetLocalAirTargetVisibilityRange</c>
        /// (with <c>excludeRadars == false</c>) and its own local sensors cannot reach the air target
        /// (due to OTH radar horizon or EMCON), allow a cooperative radar track to satisfy visibility
        /// if the platform qualifies for Launch-on-Remote.
        /// </summary>
        [HarmonyPatch(typeof(ObjectBase), "GetLocalAirTargetVisibilityRange")]
        [HarmonyPostfix]
        private static void GetLocalAirTargetVisibilityRange_Postfix(
            ObjectBase __instance,
            ObjectBase targetObject,
            ObjectBase.SensorRangeOptions options,
            bool excludeRadars,
            ref float __result)
        {
            try
            {
                if (excludeRadars || __instance == null || targetObject == null || !targetObject.isAirTarget())
                    return;

                float distToTarget = CecCapability.HorizontalDistance(
                    __instance.transform.position,
                    targetObject.transform.position);

                if (__result >= distToTarget)
                    return;

                AmmunitionParameters activeAp = ActiveSensorRangeAmmo;
                if (activeAp != null && !SupportsCooperativeGuidance(activeAp))
                    return;

                if (CecCapability.CanPerformLaunchOnRemote(__instance, activeAp, targetObject))
                {
                    __result = float.MaxValue;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] GetLocalAirTargetVisibilityRange_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Extends <see cref="ObjectBase.GetMaxRangeForFCR"/> for two critical CEC cases:
        /// <list type="number">
        ///   <item>
        ///     When a consort or AWACS is guiding a missile it does not carry in its own magazine,
        ///     evaluate the platform's own sensors directly.
        ///   </item>
        ///   <item>
        ///     When a firing platform is checking pre-launch FCR range and its local FCRs are horizon-limited
        ///     or in EMCON, check <see cref="CecCapability.CanPerformLaunchOnRemote"/>.
        ///   </item>
        /// </list>
        /// </summary>
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetMaxRangeForFCR))]
        [HarmonyPostfix]
        private static void GetMaxRangeForFCR_Postfix(
            ObjectBase __instance,
            Ammunition ammo,
            ObjectBase targetObject,
            float maxRangeOverride,
            ObjectBase.SensorRangeOptions options,
            ref ObjectBase.FcrRangeData __result)
        {
            try
            {
                if (__instance == null || ammo == null || ammo._ap == null || targetObject == null)
                    return;

                AmmunitionParameters ap = ammo._ap;
                bool isSarh = CecCapability.IsSarhMissile(ap);
                bool hasMidCourseDatalink = ap._midCourseCorrection != null
                                            && ap._midCourseCorrection.AllowsLauncherGuidance;
                if (!isSarh && !hasMidCourseDatalink)
                    return;

                // Case 1: Direct sensor evaluation on __instance when __instance doesn't carry 'ammo'
                // in its own weapon systems (e.g. an E-2D Hawkeye or consort ship guiding another unit's missile).
                if (__result.Range <= 0f && __instance._obp?._sensorSystems != null)
                {
                    bool isAirTarget = targetObject.isAirTarget();
                    bool hasLocalAirSight = !isAirTarget || CecCapability.HasLocalRadarSight(__instance, targetObject);
                    float bestDirectRange = 0f;
                    foreach (SensorSystem s in __instance._obp._sensorSystems)
                    {
                        if (!(s is SensorSystemRadar radar))
                            continue;
                        if (radar.IsDestroyed || radar.Inoperable.Value || !radar.IsOn.Value)
                            continue;
                        if (isAirTarget && CecCapability.IsNonAirSearchHelperSensor(radar))
                            continue;
                        if (isAirTarget && !hasLocalAirSight && CecCapability.IsSyntheticDatalinkSensor(radar))
                            continue;
                        if (!radar.CanGuideAmmo(ap))
                            continue;

                        float r = radar.GetRange(targetObject, options).Distance;
                        if (isSarh)
                        {
                            float horizon = RadarCalculator.getRadarHorizon(
                                radar.SensorPosition.y,
                                targetObject.VisibleAltitude,
                                visual: false,
                                Utils.TerrainAltForHorizon(__instance, targetObject));
                            r = Mathf.Min(r, horizon);
                        }

                        if (r > bestDirectRange)
                            bestDirectRange = r;
                    }

                    if (bestDirectRange > 0f)
                    {
                        float maxAllowed = maxRangeOverride > 0f ? maxRangeOverride : ap._launchRangesInUnity.y;
                        __result.Range = Mathf.Min(maxAllowed, bestDirectRange);
                        if (__result.Range > 0f)
                            __result.Issue = null;
                    }
                }

                // Case 2: Pre-launch OTH / EMCON remote FCR coverage across the CEC network.
                if (!HandoffPatch.IsCheckingRadioConnection)
                {
                    RefreshAndSyncConsortRadars(__instance, ap);

                    float distToTarget = CecCapability.HorizontalDistance(
                        __instance.transform.position,
                        targetObject.transform.position);

                    if (__result.Range < distToTarget
                        && CecCapability.CanPerformLaunchOnRemote(__instance, ap, targetObject))
                    {
                        float maxAllowed = maxRangeOverride > 0f ? maxRangeOverride : ap._launchRangesInUnity.y;
                        __result.Range = maxAllowed > 0f
                            ? Mathf.Max(__result.Range, maxAllowed)
                            : float.MaxValue;
                        __result.Issue = null;
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] GetMaxRangeForFCR_Postfix exception: {ex}");
            }
        }

        private static void RefreshAndSyncConsortRadars(ObjectBase instance, AmmunitionParameters ap)
        {
            var wsList = instance?._obp?._weaponSystems;
            if (wsList == null || CecCapability.GetPlatformProfile(instance).CecTier != CecTier.Tier1)
                return;

            for (int i = 0; i < wsList.Count; i++)
            {
                var ws = wsList[i];
                if (ws == null)
                    continue;

                CecCapability.EnsureConsortRadarsFresh(ws, ap);
            }
        }

        /// <summary>
        /// Captures the active <see cref="Ammunition"/> around <see cref="ObjectBase.GetSensorRange"/>
        /// so nested <c>GetLocalAirTargetVisibilityRange</c> and <c>AnySensorSeesAirTargetAt</c> calls
        /// evaluate the specific weapon rather than leaking cooperative visibility onto pure-IR munitions.
        /// </summary>
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetSensorRange))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void GetSensorRange_Prefix(Ammunition ammo, out AmmunitionParameters __state)
        {
            __state = ActiveSensorRangeAmmo;
            ActiveSensorRangeAmmo = ammo?._ap;
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetSensorRange))]
        [HarmonyFinalizer]
        [HarmonyPriority(Priority.Last)]
        private static Exception GetSensorRange_Finalizer(AmmunitionParameters __state, Exception __exception)
        {
            ActiveSensorRangeAmmo = __state;
            return __exception;
        }

        /// <summary>
        /// Lifts local mast horizon clamps and <see cref="ObjectBase.EstimatedSensorRangeData.WeaponSensorLimit"/>
        /// in <see cref="ObjectBase.GetSensorRange"/> when <see cref="CecCapability.CanPerformLaunchOnRemote"/> succeeds.
        /// </summary>
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetSensorRange))]
        [HarmonyPostfix]
        private static void GetSensorRange_Postfix(
            ObjectBase __instance,
            ObjectBase targetObject,
            Ammunition ammo,
            ObjectBase.SensorRangeOptions options,
            ref ObjectBase.EstimatedSensorRangeData __result)
        {
            try
            {
                if (HandoffPatch.IsCheckingRadioConnection
                    || __instance == null
                    || targetObject == null
                    || !targetObject.isAirTarget()
                    || ammo == null
                    || ammo._ap == null)
                {
                    return;
                }

                AmmunitionParameters ap = ammo._ap;
                if (!SupportsCooperativeGuidance(ap))
                    return;

                RefreshAndSyncConsortRadars(__instance, ap);

                float distToTarget = CecCapability.HorizontalDistance(
                    __instance.transform.position,
                    targetObject.transform.position);

                float effectiveDistance = Mathf.Min(__result.WeaponSensorLimit, __result.SensorData.Distance);
                bool hasVisionIssue = __result.EngagementIssues != null
                                      && (__result.EngagementIssues.Contains(ObjectBase.EngagementIssue.CantSeeTarget)
                                          || __result.EngagementIssues.Contains(ObjectBase.EngagementIssue.NotEmitting));
                if (effectiveDistance >= distToTarget && !hasVisionIssue)
                    return;

                if (CecCapability.CanPerformLaunchOnRemote(__instance, ap, targetObject))
                {
                    float cooperativeRange = ap._launchRangesInUnity.y > 0f
                        ? ap._launchRangesInUnity.y
                        : float.MaxValue;
                    if (__result.SensorData.Distance < cooperativeRange)
                        __result.SensorData.Distance = cooperativeRange;
                    if (__result.UnscreenedSensorDistance < cooperativeRange)
                        __result.UnscreenedSensorDistance = cooperativeRange;
                    if (__result.WeaponSensorLimit < cooperativeRange)
                        __result.WeaponSensorLimit = cooperativeRange;
                    if (__result.UnscreenedWeaponSensorLimit < cooperativeRange)
                        __result.UnscreenedWeaponSensorLimit = cooperativeRange;

                    __result.SensorData.Issue = SensorSystem.SensorIssue.None;

                    if (__result.EngagementIssues != null)
                    {
                        __result.EngagementIssues.Remove(ObjectBase.EngagementIssue.CantSeeTarget);
                        __result.EngagementIssues.Remove(ObjectBase.EngagementIssue.NotEmitting);
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] GetSensorRange_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Allows <see cref="WeaponSystem.IsVisionRequirementMet"/> to succeed for air targets
        /// during Launch-on-Remote cooperative engagements.
        /// </summary>
        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.IsVisionRequirementMet))]
        [HarmonyPostfix]
        private static void IsVisionRequirementMet_Postfix(
            WeaponSystem __instance,
            ObjectBase targetObject,
            ref float guidanceSystemPenalty,
            ObjectBase.SensorRangeOptions options,
            AmmunitionParameters engageAp,
            ref bool __result)
        {
            try
            {
                if (__result || __instance == null || __instance._baseObject == null || targetObject == null)
                    return;

                if (!targetObject.isAirTarget())
                    return;

                AmmunitionParameters ap = engageAp ?? __instance._ammoForEngage?._ap ?? __instance._ammunitionOnWeapon?._ap;
                if (CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, ap, targetObject))
                {
                    __result = true;
                    guidanceSystemPenalty = 0f;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] IsVisionRequirementMet_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Allows <see cref="ObjectBase.AnySensorSeesAirTargetAt"/> (and thus <c>CantSeeAirTarget</c>)
        /// to succeed for air targets when cooperative Launch-on-Remote coverage exists.
        /// </summary>
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.AnySensorSeesAirTargetAt))]
        [HarmonyPostfix]
        private static void AnySensorSeesAirTargetAt_Postfix(
            ObjectBase __instance,
            ObjectBase targetObject,
            float distance,
            ObjectBase.SensorRangeOptions options,
            bool excludeRadars,
            ref bool __result)
        {
            try
            {
                if (__result
                    || HandoffPatch.IsCheckingRadioConnection
                    || excludeRadars
                    || __instance == null
                    || targetObject == null
                    || !targetObject.isAirTarget())
                {
                    return;
                }

                AmmunitionParameters activeAp = ActiveSensorRangeAmmo;
                if (activeAp != null && !SupportsCooperativeGuidance(activeAp))
                    return;

                if (CecCapability.CanPerformLaunchOnRemote(__instance, activeAp, targetObject))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] AnySensorSeesAirTargetAt_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Allows <see cref="WeaponSystem.CanSearchSensorsSeeTarget"/> to succeed for air targets
        /// during Launch-on-Remote cooperative engagements.
        /// </summary>
        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.CanSearchSensorsSeeTarget))]
        [HarmonyPostfix]
        private static void CanSearchSensorsSeeTarget_Postfix(
            WeaponSystem __instance,
            ObjectBase targetObject,
            ref float guidanceSystemPenalty,
            ObjectBase.SensorRangeOptions options,
            ref bool __result)
        {
            try
            {
                if (__result || __instance == null || __instance._baseObject == null || targetObject == null)
                    return;

                if (!targetObject.isAirTarget())
                    return;

                AmmunitionParameters ap = __instance._ammoForEngage?._ap;
                if (CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, ap, targetObject))
                {
                    __result = true;
                    guidanceSystemPenalty = 0f;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] CanSearchSensorsSeeTarget_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Lifts <see cref="WeaponSystem.FCRDetectionRange"/> during pre-launch OTH / EMCON checks
        /// when <see cref="CecCapability.CanPerformLaunchOnRemote"/> succeeds.
        /// </summary>
        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.FCRDetectionRange))]
        [HarmonyPostfix]
        private static void FCRDetectionRange_Postfix(
            WeaponSystem __instance,
            ObjectBase targetObject,
            Ammunition ammo,
            ref ObjectBase.EngagementIssue? issue,
            ref float __result)
        {
            try
            {
                if (HandoffPatch.IsCheckingRadioConnection
                    || __instance == null
                    || __instance._baseObject == null
                    || targetObject == null
                    || ammo == null
                    || ammo._ap == null)
                {
                    return;
                }

                AmmunitionParameters ap = ammo._ap;
                if (!SupportsCooperativeGuidance(ap))
                    return;

                float distToTarget = CecCapability.HorizontalDistance(
                    __instance._baseObject.transform.position,
                    targetObject.transform.position);

                if (__result < distToTarget
                    && CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, ap, targetObject))
                {
                    __result = ap._launchRangesInUnity.y > 0f
                        ? Mathf.Max(__result, ap._launchRangesInUnity.y)
                        : float.MaxValue;
                    issue = null;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] FCRDetectionRange_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Refreshes consort/AWACS radars and protects EMCON before
        /// <see cref="WeaponSystem.HasFreeGuidingSensors(Ammunition, ObjectBase, bool)"/>
        /// auto-enables a local radar on an EMCON shooter with valid remote coverage.
        /// </summary>
        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeGuidingSensors), new Type[] { typeof(Ammunition), typeof(ObjectBase), typeof(bool) })]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void HasFreeGuidingSensors_Prefix(
            WeaponSystem __instance,
            Ammunition ammo,
            ObjectBase targetObject,
            out LaunchTimeCecPatch.PreLaunchEmconState __state)
        {
            __state = default;
            __state.PreviousProtectedUnit = LaunchTimeCecPatch.PushEmconProtection(null);
            __state.PreviousAllowSyntheticDatalink = LaunchTimeCecPatch.AllowEmconSyntheticDatalink;
            try
            {
                if (__instance == null
                    || __instance._baseObject == null
                    || ammo?._ap == null
                    || targetObject == null
                    || !targetObject.isAirTarget())
                {
                    return;
                }

                CecCapability.EnsureConsortRadarsFresh(__instance, ammo._ap);
                __state = LaunchTimeCecPatch.CapturePreLaunchEmconState(__instance, __instance._baseObject, ammo._ap, targetObject);
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] HasFreeGuidingSensors_Prefix exception: {ex}");
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeGuidingSensors), new Type[] { typeof(Ammunition), typeof(ObjectBase), typeof(bool) })]
        [HarmonyPostfix]
        private static void HasFreeGuidingSensors_Postfix(
            WeaponSystem __instance,
            Ammunition ammo,
            ObjectBase targetObject,
            ref bool __result,
            LaunchTimeCecPatch.PreLaunchEmconState __state)
        {
            try
            {
                LaunchTimeCecPatch.RestorePreLaunchEmconState(__instance?._baseObject, __state);

                if (__result
                    || __instance == null
                    || __instance._baseObject == null
                    || ammo?._ap == null
                    || targetObject == null
                    || !targetObject.isAirTarget())
                {
                    return;
                }

                if (CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, ammo._ap, targetObject))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] HasFreeGuidingSensors_Postfix exception: {ex}");
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeGuidingSensors), new Type[] { typeof(Ammunition), typeof(ObjectBase), typeof(bool) })]
        [HarmonyFinalizer]
        private static Exception HasFreeGuidingSensors_Finalizer(LaunchTimeCecPatch.PreLaunchEmconState __state, Exception __exception)
        {
            LaunchTimeCecPatch.PopEmconProtection(__state.PreviousProtectedUnit, __state.PreviousAllowSyntheticDatalink);
            return __exception;
        }

        /// <summary>
        /// Refreshes consort/AWACS radars and prevents <see cref="WeaponSystem.hasFreeWeaponChannel"/>
        /// from auto-enabling local radars when an active EMCON shooter has Launch-on-Remote coverage.
        /// </summary>
        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.hasFreeWeaponChannel))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void HasFreeWeaponChannel_Prefix(
            WeaponSystem __instance,
            out LaunchTimeCecPatch.PreLaunchEmconState __state)
        {
            __state = default;
            __state.PreviousProtectedUnit = LaunchTimeCecPatch.PushEmconProtection(null);
            __state.PreviousAllowSyntheticDatalink = LaunchTimeCecPatch.AllowEmconSyntheticDatalink;
            try
            {
                if (__instance == null
                    || __instance._baseObject == null
                    || __instance._targetObject == null
                    || !__instance._targetObject.isAirTarget())
                {
                    return;
                }

                AmmunitionParameters ap = CecCapability.ResolveWeaponAmmunitionParameters(__instance);
                CecCapability.EnsureConsortRadarsFresh(__instance, ap);
                __state = LaunchTimeCecPatch.CapturePreLaunchEmconState(__instance, __instance._baseObject, ap, __instance._targetObject);
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] HasFreeWeaponChannel_Prefix exception: {ex}");
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.hasFreeWeaponChannel))]
        [HarmonyPostfix]
        private static void HasFreeWeaponChannel_Postfix(
            WeaponSystem __instance,
            ref bool __result,
            LaunchTimeCecPatch.PreLaunchEmconState __state)
        {
            try
            {
                LaunchTimeCecPatch.RestorePreLaunchEmconState(__instance?._baseObject, __state);

                if (__result
                    || __instance == null
                    || __instance._baseObject == null
                    || __instance._targetObject == null
                    || !__instance._targetObject.isAirTarget())
                {
                    return;
                }

                AmmunitionParameters ap = CecCapability.ResolveWeaponAmmunitionParameters(__instance);
                if (ap != null && CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, ap, __instance._targetObject))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] HasFreeWeaponChannel_Postfix exception: {ex}");
            }
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.hasFreeWeaponChannel))]
        [HarmonyFinalizer]
        private static Exception HasFreeWeaponChannel_Finalizer(LaunchTimeCecPatch.PreLaunchEmconState __state, Exception __exception)
        {
            LaunchTimeCecPatch.PopEmconProtection(__state.PreviousProtectedUnit, __state.PreviousAllowSyntheticDatalink);
            return __exception;
        }

        [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.HasFreeWeaponChannels), new Type[] { typeof(AmmunitionParameters) })]
        [HarmonyPostfix]
        private static void HasFreeWeaponChannels_Postfix(
            WeaponSystem __instance,
            AmmunitionParameters ap,
            ref bool __result)
        {
            try
            {
                if (__result
                    || __instance == null
                    || __instance._baseObject == null
                    || __instance._targetObject == null
                    || !__instance._targetObject.isAirTarget())
                {
                    return;
                }

                AmmunitionParameters effectiveAp = ap ?? CecCapability.ResolveWeaponAmmunitionParameters(__instance);
                if (effectiveAp != null && CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, effectiveAp, __instance._targetObject))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] HasFreeWeaponChannels_Postfix exception: {ex}");
            }
        }

        /// <summary>
        /// Ensures <c>WeaponSystem.isAimedAtObject</c> succeeds for <see cref="WeaponSystemHardpoint"/>
        /// and <see cref="WeaponSystemLauncher"/> when local radars are OFF (EMCON) or OTH-blind and
        /// an injected remote AWACS/consort radar in <c>_associatedSensors</c> is active and capable.
        /// </summary>
        [HarmonyPatch(typeof(WeaponSystem), "isAimedAtObject")]
        [HarmonyPriority(Priority.First)]
        [HarmonyPostfix]
        private static void IsAimedAtObject_Postfix(
            WeaponSystem __instance,
            ObjectBase targetObject,
            ref bool __result)
        {
            try
            {
                if (__result
                    || __instance == null
                    || __instance._baseObject == null
                    || targetObject == null
                    || !targetObject.isAirTarget())
                {
                    return;
                }

                AmmunitionParameters ap = CecCapability.ResolveWeaponAmmunitionParameters(__instance);
                if (ap == null || __instance._vwp?._associatedSensors == null)
                    return;

                if (!CecCapability.HasActiveRemoteAssociatedRadar(__instance))
                {
                    CecCapability.EnsureConsortRadarsFresh(__instance, ap);
                }

                foreach (SensorSystem sensor in __instance._vwp._associatedSensors)
                {
                    if (sensor is SensorSystemRadar ssr
                        && ssr._baseObject != __instance._baseObject
                        && ssr.IsOn.Value
                        && !ssr.IsDestroyed
                        && !ssr.Inoperable.Value
                        && !CecCapability.IsNativeExternalBatteryFcr(__instance, ssr))
                    {
                        if (CecCapability.IsAwacsRadar(ssr) || CecCapability.IsCecMultifunctionRadar(ssr))
                        {
                            CecCapability.EnsureMidCourseChannels(ssr);
                        }

                        if (ssr.CanGuideAmmo(ap)
                            && ssr.HasFreeTargetChannels(targetObject)
                            && ssr.HasFreeWeaponChannels()
                            && CecCapability.RadarCanSee(ssr, targetObject))
                        {
                            if (ssr._preLaunchTargetObject != targetObject)
                            {
                                ssr.SetPrelaunchObject(targetObject);
                                ssr._restPositionReached = false;
                            }
                            __instance._sensorPreLaunchAligned = true;
                            __result = true;
                            return;
                        }
                    }
                }

                if (CecCapability.CanPerformLaunchOnRemote(__instance._baseObject, ap, targetObject))
                {
                    __instance._sensorPreLaunchAligned = true;
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] IsAimedAtObject_Postfix exception: {ex}");
            }
        }
    }
}
