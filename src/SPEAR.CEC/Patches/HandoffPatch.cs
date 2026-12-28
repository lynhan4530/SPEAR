#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;

namespace SPEAR.CEC.Patches
{
    /// <summary>
    /// Mid-flight CEC handoff, <c>ExtendedGuidance</c> physics-tick aliasing, and terminal illuminator promotion.
    /// <para>
    /// 1. Temporarily aliases <c>_launchPlatform</c> to the active guiding platform
    ///    (<c>EgBridge.GetActiveEgIlluminator(m) ?? m._guidingRadarSystem</c>) during both
    ///    <see cref="Missile.OnUpdateEveryFrame"/> and <see cref="Missile.OnFixedUpdate"/> so vanilla
    ///    <see cref="Missile.CheckRadioConnection"/> and <c>ExtendedGuidance.Runtime.RefreshExternal</c>
    ///    evaluate the guiding consort/AWACS rather than an OTH, EMCON, or sunken launcher.
    /// </para>
    /// <para>
    /// 2. Polls in-flight missiles that have lost connection to their guiding radar — or SARH+Datalink
    ///    missiles under <c>ExtendedGuidance</c> entering terminal illumination when own-ship illuminators
    ///    are horizon-masked, saturated, in EMCON, or sunk — and hands them off to the nearest compatible
    ///    CEC consort or AWACS radar in the same doctrinal network.
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class HandoffPatch
    {
        private const double RetryCooldownSeconds = 1.0;
        private const double HealthyCheckThrottleSeconds = 0.25;

        /// <summary>
        /// True while <see cref="Missile.OnUpdateEveryFrame"/> or <see cref="Missile.OnFixedUpdate"/>
        /// is executing, so <see cref="RemoteEngagementPatch"/> evaluates only the guiding platform's
        /// own sensors rather than recursing into remote network sensors.
        /// </summary>
        internal static bool IsCheckingRadioConnection { get; private set; }

        private static readonly Dictionary<int, double> _lastAttemptByMissile = new Dictionary<int, double>();
        private static readonly Dictionary<int, double> _lastHealthyCheckByMissile = new Dictionary<int, double>();
        private static readonly HashSet<int> _loggedFrameExceptionMissiles = new HashSet<int>();
        private const int MaxLoggedFrameExceptions = 32;
        private static double _lastPruneTime;
        private static bool _frameAliasPending;

        private static double _lastBatchFixedTime = double.NaN;

        internal static void Reset()
        {
            _lastAttemptByMissile.Clear();
            _lastHealthyCheckByMissile.Clear();
            _loggedFrameExceptionMissiles.Clear();
            _lastPruneTime = 0.0;
            _frameAliasPending = false;
            _lastBatchFixedTime = double.NaN;
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.destroyObject))]
        [HarmonyPostfix]
        private static void ObjectBase_DestroyObject_Postfix(ObjectBase __instance)
        {
            if (CecPlugin.IsLoaded
                && (__instance is Vessel || __instance is Aircraft || __instance is Helicopter || __instance is Submarine || __instance is LandUnit))
            {
                CecCapability.InvalidateDynamicCaches();
            }
        }
        private static readonly List<(Missile Missile, ObjectBase OriginalLauncher)> _fixedUpdateAliases =
            new List<(Missile, ObjectBase)>(32);

        private static SensorSystemRadar GetActiveGuiderRadar(Missile m)
        {
            if (m == null)
                return null;
            return EgBridge.GetActiveEgIlluminator(m) ?? m._guidingRadarSystem;
        }

        /// <summary>
        /// Runs before <c>ExtendedGuidance.Hooks.Fixed</c> (<c>Priority.High = 800</c>).
        /// Because <c>ExtendedGuidance.Runtime.Prepare(now)</c> batch-processes all airborne missiles
        /// on the first <see cref="Missile.OnFixedUpdate"/> call of each physics tick, we alias
        /// <c>_launchPlatform</c> across all CEC-guided airborne missiles for that tick and restore
        /// them immediately in <see cref="OnFixedUpdate_Postfix"/> / <see cref="OnFixedUpdate_Finalizer"/>.
        /// </summary>
        [HarmonyPatch(typeof(Missile), nameof(Missile.OnFixedUpdate))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static void OnFixedUpdate_Prefix(Missile __instance)
        {
            IsCheckingRadioConnection = true;
            _fixedUpdateAliases.Clear();

            try
            {
                if (EgBridge.IsActive)
                {
                    double now = GameTime.missionElapsedTime;
                    if (now != _lastBatchFixedTime)
                    {
                        _lastBatchFixedTime = now;
                        var allObjects = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
                        if (allObjects != null)
                        {
                            for (int i = 0; i < allObjects.Count; i++)
                            {
                                if (!(allObjects[i] is Missile m) || m == null || m.IsDestroyed)
                                    continue;

                                if (m._weaponSystem != null && m._ap != null)
                                    CecCapability.SyncConsortIlluminatorsToAmmo(m._weaponSystem, m._ap);

                                SensorSystemRadar guiderRadar = GetActiveGuiderRadar(m);
                                ObjectBase guiderPlatform = guiderRadar != null ? guiderRadar._baseObject : null;
                                if (guiderPlatform != null
                                    && !guiderPlatform.IsDestroyed
                                    && guiderPlatform != m._launchPlatform
                                    && !ShouldSkipLaunchPlatformAlias(m, guiderRadar))
                                {
                                    _fixedUpdateAliases.Add((m, m._launchPlatform));
                                    m._launchPlatform = guiderPlatform;
                                }
                            }
                        }
                    }
                }

                if (__instance != null && !IsAlreadyAliased(__instance))
                {
                    SensorSystemRadar guiderRadar = GetActiveGuiderRadar(__instance);
                    ObjectBase guiderPlatform = guiderRadar != null ? guiderRadar._baseObject : null;
                    if (guiderPlatform != null
                        && !guiderPlatform.IsDestroyed
                        && guiderPlatform != __instance._launchPlatform
                        && !ShouldSkipLaunchPlatformAlias(__instance, guiderRadar))
                    {
                        _fixedUpdateAliases.Add((__instance, __instance._launchPlatform));
                        __instance._launchPlatform = guiderPlatform;
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] OnFixedUpdate_Prefix exception: {ex}");
            }
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.OnFixedUpdate))]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void OnFixedUpdate_Postfix()
        {
            RestoreFixedUpdateAliases();
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.OnFixedUpdate))]
        [HarmonyFinalizer]
        [HarmonyPriority(Priority.Last)]
        private static Exception OnFixedUpdate_Finalizer(Exception __exception)
        {
            RestoreFixedUpdateAliases();
            return __exception;
        }

        private static bool IsAlreadyAliased(Missile m)
        {
            for (int i = 0; i < _fixedUpdateAliases.Count; i++)
            {
                if (ReferenceEquals(_fixedUpdateAliases[i].Missile, m))
                    return true;
            }
            return false;
        }

        private static void RestoreFixedUpdateAliases()
        {
            for (int i = _fixedUpdateAliases.Count - 1; i >= 0; i--)
            {
                var entry = _fixedUpdateAliases[i];
                if (entry.Missile != null)
                {
                    if (entry.OriginalLauncher != null && !entry.OriginalLauncher.IsDestroyed)
                        entry.Missile._launchPlatform = entry.OriginalLauncher;
                    else if (entry.Missile._guidingRadarSystem?._baseObject != null && !entry.Missile._guidingRadarSystem._baseObject.IsDestroyed)
                        entry.Missile._launchPlatform = entry.Missile._guidingRadarSystem._baseObject;
                }
            }
            _fixedUpdateAliases.Clear();
            IsCheckingRadioConnection = false;
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.OnUpdateEveryFrame))]
        [HarmonyPrefix]
        private static void OnUpdateEveryFrame_Prefix(Missile __instance, out ObjectBase __state)
        {
            __state = __instance != null ? __instance._launchPlatform : null;
            _frameAliasPending = false;
            IsCheckingRadioConnection = true;

            try
            {
                if (__instance == null)
                    return;

                SensorSystemRadar guiderRadar = GetActiveGuiderRadar(__instance);
                ObjectBase guiderPlatform = guiderRadar != null ? guiderRadar._baseObject : null;
                if (guiderPlatform != null
                    && !guiderPlatform.IsDestroyed
                    && guiderPlatform != __instance._launchPlatform
                    && !ShouldSkipLaunchPlatformAlias(__instance, guiderRadar))
                {
                    __instance._launchPlatform = guiderPlatform;
                    _frameAliasPending = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] OnUpdateEveryFrame_Prefix exception: {ex}");
            }
        }

        private static bool ShouldSkipLaunchPlatformAlias(Missile m, SensorSystemRadar guiderRadar)
        {
            return m != null
                && m._launchPlatform != null
                && !m._launchPlatform.IsDestroyed
                && guiderRadar != null
                && CecCapability.IsNativeExternalBatteryFcr(m._launchPlatform, guiderRadar, m._weaponSystem);
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.OnUpdateEveryFrame))]
        [HarmonyPostfix]
        private static void OnUpdateEveryFrame_Postfix(Missile __instance, ObjectBase __state)
        {
            if (_frameAliasPending && __instance != null)
            {
                if (__state != null && !__state.IsDestroyed)
                    __instance._launchPlatform = __state;
                else if (__instance._guidingRadarSystem?._baseObject != null && !__instance._guidingRadarSystem._baseObject.IsDestroyed)
                    __instance._launchPlatform = __instance._guidingRadarSystem._baseObject;
            }
            _frameAliasPending = false;
            IsCheckingRadioConnection = false;

            try
            {
                if (__instance == null || __instance.IsDestroyed)
                    return;

                ObjectBase target = __instance.CurrentIntendedTargetObject;
                if (target == null || target.IsDestroyed || __instance._ap == null)
                    return;

                // Terminal seeker already took over (e.g. active radar terminal phase) -> no mid-course handoff needed.
                if (!__instance._requiresExternalGuidance)
                    return;

                // Own-ship native SPY-1/SPY-6/SPY-7 -> SPG-62 CW time-sharing owns this missile while healthy.
                if (!EgBridge.IsActive && AegisTimeShareManager.ShouldSuppressConsortHandoff(__instance))
                    return;

                // Missiles with LocalTerminalOnly=True (e.g., AIM-174B, AIM-120D3) intentionally sever
                // mid-course datalink and free guiding radar channels upon entering TerminalApproach (pitbull).
                // Do not fight terminal severance or re-attach them to a mid-course radar.
                if (__instance._ap._localTerminalOnly
                    && __instance.getFlightStage() == WeaponBase.FlightStage.TerminalApproach)
                {
                    return;
                }

                bool isSarh = CecCapability.IsSarhMissile(__instance._ap);
                bool hasMidCourseDatalink = __instance._ap._midCourseCorrection != null
                                            && __instance._ap._midCourseCorrection.AllowsLauncherGuidance;
                if (!isSarh && !hasMidCourseDatalink)
                    return;

                SensorSystemRadar currentRadar = __instance._guidingRadarSystem;
                ObjectBase launcher = __instance._launchPlatform;

                double now = GameTime.missionElapsedTime;
                int id = __instance.UniqueID;
                if (now < _lastPruneTime - 0.5)
                {
                    _lastPruneTime = now;
                    _lastAttemptByMissile.Clear();
                    _lastHealthyCheckByMissile.Clear();
                }

                bool immediateBreak = __instance.ConnectionLost.Value
                                      || __instance.ConnectionLostForever.Value
                                      || currentRadar == null
                                      || currentRadar.IsDestroyed
                                      || currentRadar.Inoperable.Value
                                      || !currentRadar.IsOn.Value
                                      || currentRadar._baseObject == null
                                      || currentRadar._baseObject.IsDestroyed;

                if (!immediateBreak)
                {
                    if (_lastHealthyCheckByMissile.TryGetValue(id, out double lastHealthy)
                        && now >= lastHealthy
                        && (now - lastHealthy) < HealthyCheckThrottleSeconds)
                    {
                        return;
                    }
                    _lastHealthyCheckByMissile[id] = now;
                }

                bool allowLocalEmconDatalinkMidcourse = EgBridge.IsActive
                    && isSarh
                    && launcher != null
                    && currentRadar != null
                    && currentRadar._baseObject == launcher
                    && CecCapability.GetPlatformProfile(launcher).CecTier == CecTier.Tier1
                    && CecCapability.IsSyntheticDatalinkSensor(currentRadar)
                    && EgBridge.IsDatalinkCarrier(currentRadar)
                    && EgBridge.IsWaitingForTerminalIllumination(__instance)
                    && !CecCapability.HasForwardPassIlluminatorCoverage(launcher, __instance._ap, target)
                    && CecCapability.HasTrackingCooperatorForRemoteLaunch(launcher, target);

                bool currentRadarDead = currentRadar == null
                                        || currentRadar.IsDestroyed
                                        || currentRadar.Inoperable.Value
                                        || !currentRadar.IsOn.Value
                                        || currentRadar._baseObject == null
                                        || currentRadar._baseObject.IsDestroyed
                                        || (!allowLocalEmconDatalinkMidcourse
                                            && currentRadar._baseObject != null
                                            && CecCapability.IsPlatformInAirRadarEmcon(currentRadar._baseObject));

                ObjectBase guidingHost = (!currentRadarDead && currentRadar._baseObject != null)
                    ? currentRadar._baseObject
                    : launcher;

                bool guiderDead = guidingHost == null
                    || guidingHost.IsDestroyed
                    || (!allowLocalEmconDatalinkMidcourse && CecCapability.IsPlatformInAirRadarEmcon(guidingHost));
                bool egStale = EgBridge.IsActive && EgBridge.IsDatalinkStaleOrLost(__instance);

                // Under ExtendedGuidance, a SARH+Datalink missile flying mid-course on an operational
                // DatalinkCarrier (eu_AEGIS_BL9, SYR-1, etc.) before terminal illumination is due is healthy
                // when the current guiding host is alive and the datalink is not stale/lost.
                if (!currentRadarDead && !guiderDead && !egStale && EgBridge.IsWaitingForTerminalIllumination(__instance))
                    return;

                bool currentRadarBlind = false;
                if (!currentRadarDead && !(EgBridge.IsActive && EgBridge.IsWaitingForTerminalIllumination(__instance)))
                {
                    bool useLocalSight = CecCapability.IsPureCwDishIlluminator(currentRadar._systemName)
                                         && !CecCapability.HasLocalRadarSight(currentRadar._baseObject, target);
                    currentRadarBlind = useLocalSight || !CecCapability.RadarCanSee(currentRadar, target);
                }
                else if (currentRadarDead && !guiderDead)
                {
                    currentRadarBlind = !CecCapability.HasLocalRadarSight(guidingHost, target);
                }

                bool isTerminalWindow = EgBridge.IsActive
                    ? EgBridge.IsTerminalIlluminationDue(__instance)
                    : (__instance.getFlightStage() == WeaponBase.FlightStage.TerminalApproach);

                // Under ExtendedGuidance, when terminal SARH illumination IS due on a DatalinkCarrier,
                // check if ExtendedGuidance already reserved an illuminator or own-ship can illuminate;
                // if not (OTH, horizon-masked, saturated, EMCON, or sunk), promote to a forward consort illuminator.
                bool needsTerminalPromotion = EgBridge.IsActive
                                              && isSarh
                                              && !currentRadarDead
                                              && !__instance.ConnectionLost.Value
                                              && EgBridge.IsDatalinkCarrier(currentRadar)
                                              && isTerminalWindow
                                              && EgBridge.GetActiveEgIlluminator(__instance) == null
                                              && !HasOwnShipIlluminatorForTarget(__instance, target);

                bool needsAegisConsortRescue = !EgBridge.IsActive
                                               && isSarh
                                               && !currentRadarDead
                                               && !__instance.ConnectionLost.Value
                                               && AegisTimeShareManager.NeedsConsortFallback(__instance);

                bool linkBroken = __instance.ConnectionLost.Value
                                  || __instance.ConnectionLostForever.Value
                                  || currentRadarDead
                                  || currentRadarBlind
                                  || guiderDead
                                  || egStale;

                if (!linkBroken && !needsTerminalPromotion && !needsAegisConsortRescue)
                    return;

                if (_lastAttemptByMissile.TryGetValue(id, out double last) && now >= last && now - last < RetryCooldownSeconds)
                    return;
                _lastAttemptByMissile[id] = now;

                if (now - _lastPruneTime > 30.0)
                {
                    _lastPruneTime = now;
                    _lastAttemptByMissile.Clear();
                    _lastHealthyCheckByMissile.Clear();
                }

                bool requireIllum = needsTerminalPromotion || needsAegisConsortRescue || (isSarh && isTerminalWindow);
                ObjectBase excludeHost = needsAegisConsortRescue ? currentRadar?._baseObject : null;
                SensorSystemRadar newRadar = CecCapability.FindHandoffRadar(
                    __instance,
                    requireTerminalIlluminator: requireIllum,
                    excludeHost: excludeHost);
                if (newRadar == null)
                    return;

                if (currentRadar != null
                    && newRadar == currentRadar
                    && !__instance.ConnectionLost.Value
                    && !__instance.ConnectionLostForever.Value
                    && currentRadar.IsGuidingWeapon(__instance))
                {
                    EgBridge.SetActiveEgIlluminator(__instance, currentRadar);
                    return;
                }

                bool isSameRadarRepair = currentRadar != null && newRadar == currentRadar;
                if (CecCapability.IsAwacsRadar(newRadar) || CecCapability.IsCecMultifunctionRadar(newRadar))
                {
                    CecCapability.EnsureMidCourseChannels(newRadar);
                }

                if (!newRadar.IsOn.Value)
                {
                    CecCapability.ForceEnableRadarSynchronous(newRadar);
                }

                if (newRadar._associatedTargets != null && !newRadar._associatedTargets.Contains(target))
                {
                    newRadar.setTargetObject(target);
                    newRadar._associatedTargets.Add(target);
                }
                if (newRadar._associatedWeapons != null && !newRadar._associatedWeapons.Contains(__instance))
                {
                    newRadar._associatedWeapons.Add(__instance);
                }

                string oldOwner = currentRadar?._baseObject?.getName() ?? "<none>";
                string oldRadarName = currentRadar?._systemName ?? "<none>";

                if (currentRadar != null && !isSameRadarRepair)
                {
                    currentRadar.FreeChannels(target, __instance);
                }

                __instance._guidingRadarSystem = newRadar;
                newRadar._isGuiding = true;
                newRadar._restPositionReached = false;
                newRadar._preLaunchTargetObject = null;
                newRadar.setTargetObject(target);
                __instance._seeker?.setGuidingSystem(newRadar);
                __instance._seeker?.setCurrentTarget(target);
                if (needsAegisConsortRescue && __instance._seeker != null && !__instance._seeker.IsOn.Value)
                {
                    __instance._seeker.setActive(true);
                }

                EgBridge.SetActiveEgIlluminator(__instance, newRadar);

                __instance.ConnectionLost.Value = false;
                __instance.ConnectionLostForever.Value = false;
                __instance._lostGuidanceTime = now;

                if (isSameRadarRepair)
                {
                    return;
                }

                if ((launcher == null || launcher.IsDestroyed) && newRadar._baseObject != null && !newRadar._baseObject.IsDestroyed)
                {
                    __instance._launchPlatform = newRadar._baseObject;
                }

                string newOwner = newRadar._baseObject?.getName() ?? "<none>";
                string reasonTag = requireIllum ? "Terminal-Illum Handoff" : "Handoff";
                CecPlugin.Log.LogInfo(
                    $"[CEC] {reasonTag}: missile '{__instance.getObjectIniName()}' (#{id}) re-linked from " +
                    $"'{oldOwner}' ({oldRadarName}) -> '{newOwner}' ({newRadar._systemName}).");
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] OnUpdateEveryFrame_Postfix exception: {ex}");
            }
        }

        private static bool HasOwnShipIlluminatorForTarget(Missile m, ObjectBase target)
        {
            ObjectBase host = m._guidingRadarSystem?._baseObject ?? m._launchPlatform;
            if (host == null || host.IsDestroyed || CecCapability.IsPlatformInAirRadarEmcon(host))
                return false;

            var systems = host._obp?._sensorSystems;
            if (systems == null)
                return false;

            for (int i = 0; i < systems.Count; i++)
            {
                if (!(systems[i] is SensorSystemRadar r))
                    continue;
                if (r.IsDestroyed || r.Inoperable.Value || r._radar?._rp == null)
                    continue;
                if (!EgBridge.CanEgIlluminate(r) || !CecCapability.CanRadarIlluminateSarh(r, m._ap, host) || !r.CanGuideAmmo(m._ap))
                    continue;
                if (CecCapability.IsCecMultifunctionRadar(r))
                    CecCapability.EnsureMidCourseChannels(r);
                if (!r.IsGuidingWeapon(m) && (!r.HasFreeTargetChannels(target) || !r.HasFreeWeaponChannels()))
                    continue;
                if (CecCapability.RadarCanSee(r, target))
                    return true;
            }

            return false;
        }

        [HarmonyPatch(typeof(Missile), nameof(Missile.OnUpdateEveryFrame))]
        [HarmonyFinalizer]
        private static Exception OnUpdateEveryFrame_Finalizer(Missile __instance, ObjectBase __state, Exception __exception)
        {
            if (_frameAliasPending && __instance != null)
            {
                if (__state != null && !__state.IsDestroyed)
                    __instance._launchPlatform = __state;
                else if (__instance._guidingRadarSystem?._baseObject != null && !__instance._guidingRadarSystem._baseObject.IsDestroyed)
                    __instance._launchPlatform = __instance._guidingRadarSystem._baseObject;
            }
            _frameAliasPending = false;
            IsCheckingRadioConnection = false;

            if (__exception != null)
            {
                LogOnUpdateEveryFrameExceptionOnce(__instance, __exception);
            }
            return __exception;
        }

        private static void LogOnUpdateEveryFrameExceptionOnce(Missile missile, Exception ex)
        {
            int key = missile != null ? missile.UniqueID : -1;
            if (_loggedFrameExceptionMissiles.Count >= MaxLoggedFrameExceptions || !_loggedFrameExceptionMissiles.Add(key))
                return;

            try
            {
                string ini = missile != null ? (missile._ap?._ammunitionFileName ?? missile.getObjectIniName() ?? "<unknown>") : "<null>";
                string launcher = missile?._launchPlatform != null ? missile._launchPlatform.getName() : "<null>";
                string radar = missile?._guidingRadarSystem != null ? missile._guidingRadarSystem._systemName : "<null>";
                string radarHost = missile?._guidingRadarSystem?._baseObject != null ? missile._guidingRadarSystem._baseObject.getName() : "<null>";
                string target = missile?.CurrentIntendedTargetObject != null ? missile.CurrentIntendedTargetObject.getName() : "<null>";
                CecPlugin.Log.LogError(
                    $"[CEC] Missile.OnUpdateEveryFrame exception captured before Harmony rethrow " +
                    $"(missile='{ini}' #{key}, launcher='{launcher}', radar='{radar}' on '{radarHost}', target='{target}'): {ex}");
            }
            catch
            {
                // Never throw from a finalizer diagnostic path.
            }
        }

        /// <summary>
        /// Prevents a missile actively guided by a live consort/AWACS from being classified as an
        /// unguidable orphan if its original <see cref="WeaponBase._launchPlatform"/> is sunk.
        /// </summary>
        [HarmonyPatch(typeof(WeaponBase), nameof(WeaponBase.IsUnguidableOrphan), MethodType.Getter)]
        [HarmonyPostfix]
        private static void IsUnguidableOrphan_Postfix(WeaponBase __instance, ref bool __result)
        {
            if (!__result || __instance == null)
                return;

            SensorSystemRadar guider = (__instance is Missile m ? GetActiveGuiderRadar(m) : null)
                                       ?? __instance._guidingRadarSystem;
            if (guider != null
                && !guider.IsDestroyed
                && !guider.Inoperable.Value
                && guider.IsOn.Value
                && guider._baseObject != null
                && !guider._baseObject.IsDestroyed)
            {
                __result = false;
            }
        }
    }
}
