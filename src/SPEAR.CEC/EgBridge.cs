#nullable disable
using System;
using System.Reflection;
using SPEAR.CEC.Patches;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    /// <summary>
    /// Zero-hard-dependency runtime reflection bridge to Anchor Chain's <c>ExtendedGuidance.dll</c>
    /// (<c>euromod.extended-guidance</c>, Workshop ID 3784474738).
    /// <para>
    /// Because Anchor Chain loads submods dynamically after BepInEx <c>Awake()</c> and allows toggling
    /// <c>euromod.extended-guidance</c> via <c>ACSubmods.PreferenceStore</c>, all detection and delegate
    /// binding in this class is lazy and live rather than cached once at startup.
    /// </para>
    /// </summary>
    internal static class EgBridge
    {
        public const string EgHarmonyId = "euromod.extended-guidance";
        private const string EgAssemblyName = "ExtendedGuidance";
        private const int ProbeIntervalTicks = 2000;

        private static Harmony _harmony;
        private static volatile bool _probePending = true;
        private static int _lastProbeTick = System.Environment.TickCount - ProbeIntervalTicks;

        private static bool _bound;
        private static bool _runtimeHooksApplied;
        private static bool _egSeekerRadarConflictWarned;
        private static Type _runtimeType;

        private static AccessTools.FieldRef<bool> _activeFieldRef;
        private static Func<SensorSystemRadar, bool> _datalinkCarrierFn;
        private static Func<SensorSystemRadar, bool> _canIlluminateFn;
        private static FastInvokeHandler _getStateInvoker;
        private static FastInvokeHandler _terminalDueInvoker;
        private static FastInvokeHandler _releaseIlluminatorInvoker;
        private static AccessTools.FieldRef<object, SensorSystemRadar> _stateIlluminatorRef;
        private static AccessTools.FieldRef<object, bool> _stateLinkAvailableRef;
        private static AccessTools.FieldRef<object, double> _stateSupportUpdatedRef;
        private static AccessTools.FieldRef<object, Missile> _stateMissileRef;

        [ThreadStatic]
        internal static Missile ActiveEgIlluminatorMissile;

        /// <summary>
        /// Initializes assembly-load watching so <c>ExtendedGuidance</c> is detected immediately if
        /// Anchor Chain loads it after the pillar starts.
        /// </summary>
        public static void Initialize(Harmony harmony)
        {
            _harmony = harmony;
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            _ = IsActive;
        }

        internal static void Detach()
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            _harmony = null;
            _egSeekerRadarConflictWarned = false;
        }

        /// <summary>
        /// Emits a single clear runtime warning if Anchor Chain's legacy <c>ExtendedGuidance</c>
        /// submod is actively patching alongside SPEAR's built-in Radar/Seeker engine.
        /// Safe to call from both <see cref="ApplyRuntimeHooks"/> (late dynamic load) and
        /// <c>SpearPlugin</c> startup (after Radar/Seeker initialize).
        /// </summary>
        internal static void WarnIfSeekerOrRadarConflict(BepInEx.Logging.ManualLogSource fallbackLog = null)
        {
            if (_egSeekerRadarConflictWarned)
                return;

            if (!IsActive)
                return;

            EmitSeekerOrRadarConflictWarningIfNeeded(fallbackLog);
        }

        private static void EmitSeekerOrRadarConflictWarningIfNeeded(BepInEx.Logging.ManualLogSource fallbackLog = null)
        {
            if (_egSeekerRadarConflictWarned)
                return;

            bool radarActive = SPEAR.Radar.RadarPlugin.IsActive;
            bool seekerActive = SPEAR.Seeker.SeekerPlugin.IsActive;
            if (!radarActive && !seekerActive)
                return;

            var log = CecPlugin.Log ?? fallbackLog;
            if (log == null)
                return;

            _egSeekerRadarConflictWarned = true;
            log.LogWarning(
                "[SPEAR] Active Anchor Chain submod 'ExtendedGuidance' (euromod.extended-guidance) detected alongside " +
                "SPEAR's built-in Radar/Seeker/Aegis engine. SPEAR provides its own native Aegis CW time-sharing, radar, " +
                "and seeker simulation and does not support ExtendedGuidance in Radar/Seeker; overlapping missile guidance " +
                "hooks may cause SARH illumination stalls or misfires. Disable 'euromod.extended-guidance' in AC Pack " +
                "(submods.ini) when running SPEAR.");
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            try
            {
                string loadedName = args?.LoadedAssembly?.GetName()?.Name;
                if (string.Equals(loadedName, EgAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    _probePending = true;
                }
            }
            catch
            {
                // Never throw inside AppDomain.AssemblyLoad.
            }
        }

        /// <summary>
        /// True when <c>ExtendedGuidance.dll</c> is loaded and actively patching Sea Power.
        /// </summary>
        public static bool IsActive
        {
            get
            {
                EnsureBound();

                bool active = false;
                if (_bound)
                {
                    try
                    {
                        active = _activeFieldRef != null
                            ? _activeFieldRef()
                            : Harmony.HasAnyPatches(EgHarmonyId);
                    }
                    catch
                    {
                        active = false;
                    }
                }

                if (active && !_runtimeHooksApplied)
                {
                    ApplyRuntimeHooks();
                }

                if (active && !_egSeekerRadarConflictWarned)
                {
                    EmitSeekerOrRadarConflictWarningIfNeeded();
                }

                return active;
            }
        }

        /// <summary>
        /// True when <paramref name="radar"/> is treated by <c>ExtendedGuidance</c> as a mid-course
        /// datalink carrier (either native <c>_isDatalinkGuidance</c> or an EG link-role transceiver
        /// such as <c>eu_AEGIS_BL9</c>).
        /// </summary>
        public static bool IsDatalinkCarrier(SensorSystemRadar radar)
        {
            if (radar == null)
                return false;

            if (IsActive && _datalinkCarrierFn != null)
            {
                try
                {
                    return _datalinkCarrierFn(radar);
                }
                catch
                {
                    // Fall through to structural check.
                }
            }

            return radar._isDatalinkGuidance || CecCapability.IsSyntheticDatalinkSensor(radar);
        }

        /// <summary>
        /// True when <paramref name="radar"/> is capable of terminal SARH CW/IWI illumination.
        /// </summary>
        public static bool CanEgIlluminate(SensorSystemRadar radar)
        {
            if (radar == null)
                return false;

            if (IsActive && _canIlluminateFn != null)
            {
                try
                {
                    return _canIlluminateFn(radar);
                }
                catch
                {
                    // Fall through to doctrinal check.
                }
            }

            return !CecCapability.IsSyntheticDatalinkSensor(radar) && !CecCapability.IsAwacsRadar(radar);
        }

        /// <summary>
        /// Returns the terminal SARH illuminator currently reserved by <c>ExtendedGuidance.Runtime.Illuminator</c>
        /// for <paramref name="m"/> (<c>State.Illuminator</c>), or <c>null</c> if none is reserved or operational.
        /// </summary>
        public static SensorSystemRadar GetActiveEgIlluminator(Missile m)
        {
            if (!IsActive || m == null || _getStateInvoker == null || _stateIlluminatorRef == null)
                return null;

            try
            {
                object state = _getStateInvoker(null, m, false);
                if (state == null)
                    return null;

                SensorSystemRadar illum = _stateIlluminatorRef(state);
                if (illum != null
                    && !illum.IsDestroyed
                    && !illum.Inoperable.Value
                    && illum.IsOn.Value
                    && illum._baseObject != null
                    && !illum._baseObject.IsDestroyed)
                {
                    return illum;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogDebug($"[CEC] EgBridge.GetActiveEgIlluminator reflection fallback: {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Explicitly syncs the active terminal illuminator into <c>ExtendedGuidance.State.Illuminator</c>
        /// when a mid-flight CEC handoff or terminal promotion assigns a consort radar.
        /// </summary>
        public static void SetActiveEgIlluminator(Missile m, SensorSystemRadar illuminator)
        {
            if (!IsActive || m == null || _getStateInvoker == null || _stateIlluminatorRef == null)
                return;

            try
            {
                object state = _getStateInvoker(null, m, false);
                if (state != null)
                {
                    _stateIlluminatorRef(state) = illuminator;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogDebug($"[CEC] EgBridge.SetActiveEgIlluminator reflection fallback: {ex.Message}");
            }
        }

        /// <summary>
        /// True when <c>ExtendedGuidance</c> determines that <paramref name="m"/> has reached the
        /// terminal SARH illumination window (<c>Runtime.TerminalIlluminationDue</c>).
        /// </summary>
        public static bool IsTerminalIlluminationDue(Missile m)
        {
            if (!IsActive || m == null)
                return true;

            if (_getStateInvoker != null && _terminalDueInvoker != null)
            {
                try
                {
                    object state = _getStateInvoker(null, m, false);
                    if (state != null)
                    {
                        return (bool)_terminalDueInvoker(null, state, GameTime.missionElapsedTime);
                    }
                }
                catch (Exception ex)
                {
                    CecPlugin.Log.LogDebug($"[CEC] EgBridge.IsTerminalIlluminationDue reflection fallback: {ex.Message}");
                }
            }

            return m.getFlightStage() == WeaponBase.FlightStage.TerminalApproach;
        }

        /// <summary>
        /// True when <c>ExtendedGuidance</c> is flying a SARH+Datalink missile mid-course on a live
        /// <c>DatalinkCarrier</c> and terminal CW/IWI illumination is not yet due.
        /// </summary>
        public static bool IsWaitingForTerminalIllumination(Missile m)
        {
            if (!IsActive || m == null || m._ap == null)
                return false;

            if (!CecCapability.IsSarhMissile(m._ap))
                return false;

            if (m._ap._midCourseCorrection == null || !m._ap._midCourseCorrection.IsDatalink)
                return false;

            if (!IsDatalinkCarrier(m._guidingRadarSystem))
                return false;

            if (m.ConnectionLost.Value || m.ConnectionLostForever.Value)
                return false;

            return !IsTerminalIlluminationDue(m);
        }

        /// <summary>
        /// True when <c>ExtendedGuidance</c> has marked the missile's datalink as lost (<c>!LinkAvailable</c>).
        /// </summary>
        public static bool IsDatalinkStaleOrLost(Missile m)
        {
            if (!IsActive || m == null)
                return false;

            if (m.ConnectionLost.Value || m.ConnectionLostForever.Value)
                return true;

            if (_getStateInvoker == null)
                return false;

            try
            {
                object state = _getStateInvoker(null, m, false);
                if (state == null)
                    return false;

                if (_stateLinkAvailableRef != null && !_stateLinkAvailableRef(state))
                    return true;
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogDebug($"[CEC] EgBridge.IsDatalinkStaleOrLost fallback: {ex.Message}");
            }

            return false;
        }

        private static void EnsureBound()
        {
            if (_bound)
                return;

            int nowTicks = System.Environment.TickCount;
            if (!_probePending && unchecked(nowTicks - _lastProbeTick) < ProbeIntervalTicks)
                return;

            _probePending = false;
            _lastProbeTick = nowTicks;

            try
            {
                Assembly egAsm = null;
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    Assembly asm = assemblies[i];
                    if (asm != null && string.Equals(asm.GetName().Name, EgAssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        egAsm = asm;
                        break;
                    }
                }

                if (egAsm == null)
                    return;

                const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                const BindingFlags AllInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                Type statusApiType = egAsm.GetType("ExtendedGuidance.MissileStatusApi", throwOnError: false);
                if (statusApiType != null)
                {
                    FieldInfo activeField = statusApiType.GetField("Active", AllStatic);
                    if (activeField != null && activeField.FieldType == typeof(bool))
                    {
                        _activeFieldRef = AccessTools.StaticFieldRefAccess<bool>(activeField);
                    }
                }

                _runtimeType = egAsm.GetType("ExtendedGuidance.Runtime", throwOnError: false);
                Type stateType = egAsm.GetType("ExtendedGuidance.State", throwOnError: false);

                if (_runtimeType != null)
                {
                    MethodInfo dlCarrier = _runtimeType.GetMethod(
                        "DatalinkCarrier",
                        AllStatic,
                        binder: null,
                        types: new[] { typeof(SensorSystemRadar) },
                        modifiers: null);
                    if (dlCarrier != null && dlCarrier.ReturnType == typeof(bool))
                    {
                        _datalinkCarrierFn = AccessTools.MethodDelegate<Func<SensorSystemRadar, bool>>(dlCarrier);
                    }

                    MethodInfo canIllum = _runtimeType.GetMethod(
                        "CanIlluminate",
                        AllStatic,
                        binder: null,
                        types: new[] { typeof(SensorSystemRadar) },
                        modifiers: null);
                    if (canIllum != null && canIllum.ReturnType == typeof(bool))
                    {
                        _canIlluminateFn = AccessTools.MethodDelegate<Func<SensorSystemRadar, bool>>(canIllum);
                    }

                    if (stateType != null)
                    {
                        MethodInfo getState = _runtimeType.GetMethod(
                            "Get",
                            AllStatic,
                            binder: null,
                            types: new[] { typeof(Missile), typeof(bool) },
                            modifiers: null);
                        if (getState != null)
                        {
                            _getStateInvoker = MethodInvoker.GetHandler(getState);
                        }

                        MethodInfo termDue = _runtimeType.GetMethod(
                            "TerminalIlluminationDue",
                            AllStatic,
                            binder: null,
                            types: new[] { stateType, typeof(double) },
                            modifiers: null);
                        if (termDue != null && termDue.ReturnType == typeof(bool))
                        {
                            _terminalDueInvoker = MethodInvoker.GetHandler(termDue);
                        }

                        MethodInfo releaseIllum = _runtimeType.GetMethod(
                            "ReleaseIlluminator",
                            AllStatic,
                            binder: null,
                            types: new[] { stateType },
                            modifiers: null);
                        if (releaseIllum != null)
                        {
                            _releaseIlluminatorInvoker = MethodInvoker.GetHandler(releaseIllum);
                        }

                        FieldInfo illumField = stateType.GetField("Illuminator", AllInstance);
                        if (illumField != null && illumField.FieldType == typeof(SensorSystemRadar))
                        {
                            _stateIlluminatorRef = AccessTools.FieldRefAccess<object, SensorSystemRadar>(illumField);
                        }

                        FieldInfo linkAvailField = stateType.GetField("LinkAvailable", AllInstance);
                        if (linkAvailField != null && linkAvailField.FieldType == typeof(bool))
                        {
                            _stateLinkAvailableRef = AccessTools.FieldRefAccess<object, bool>(linkAvailField);
                        }

                        FieldInfo supUpdatedField = stateType.GetField("SupportUpdated", AllInstance);
                        if (supUpdatedField != null && supUpdatedField.FieldType == typeof(double))
                        {
                            _stateSupportUpdatedRef = AccessTools.FieldRefAccess<object, double>(supUpdatedField);
                        }

                        FieldInfo missileField = stateType.GetField("Missile", AllInstance);
                        if (missileField != null && missileField.FieldType == typeof(Missile))
                        {
                            _stateMissileRef = AccessTools.FieldRefAccess<object, Missile>(missileField);
                        }
                    }
                }

                _bound = true;
                CecPlugin.Log.LogInfo("[CEC] Detected ExtendedGuidance assembly — reflection bridge bound.");
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogWarning($"[CEC] EgBridge binding failed (continuing in standalone mode): {ex}");
            }
        }

        private static void ApplyRuntimeHooks()
        {
            _runtimeHooksApplied = true;
            if (_harmony == null || _runtimeType == null)
                return;

            const BindingFlags AllStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

            try
            {
                // 1. Bridge FcrAcquisitionAdapter's transpiled pre-launch visibility checks
                //    (DoesAmmoMatchTarget, HandleEngageTasks, ApplyLocalAirVisibilityLimit) so OTH & EMCON
                //    cooperative engagements pass ExtendedGuidance's PlanningLaunchVisibility / PlanningLaunchCantSee.
                MethodInfo planningVis = _runtimeType.GetMethod("PlanningLaunchVisibility", AllStatic);
                if (planningVis != null)
                {
                    MethodInfo prefix = typeof(EgBridge).GetMethod(
                        nameof(PlanningLaunchVisibility_Prefix),
                        AllStatic);
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(PlanningLaunchVisibility_Postfix),
                        AllStatic);
                    MethodInfo finalizer = typeof(EgBridge).GetMethod(
                        nameof(PlanningLaunchVisibility_Finalizer),
                        AllStatic);
                    _harmony.Patch(
                        planningVis,
                        prefix: new HarmonyMethod(prefix),
                        postfix: new HarmonyMethod(postfix),
                        finalizer: new HarmonyMethod(finalizer));
                }

                MethodInfo planningCantSee = _runtimeType.GetMethod("PlanningLaunchCantSee", AllStatic);
                if (planningCantSee != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(PlanningLaunchCantSee_Postfix),
                        AllStatic);
                    _harmony.Patch(planningCantSee, postfix: new HarmonyMethod(postfix));
                }

                MethodInfo planningMatchCantSeeMemo = _runtimeType.GetMethod("PlanningMatchCantSeeMemo", AllStatic);
                if (planningMatchCantSeeMemo != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(PlanningMatchCantSee_Postfix),
                        AllStatic);
                    _harmony.Patch(planningMatchCantSeeMemo, postfix: new HarmonyMethod(postfix));
                }

                MethodInfo planningMatchCantSee = _runtimeType.GetMethod("PlanningMatchCantSee", AllStatic);
                if (planningMatchCantSee != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(PlanningMatchCantSee_Postfix),
                        AllStatic);
                    _harmony.Patch(planningMatchCantSee, postfix: new HarmonyMethod(postfix));
                }

                // 2. Bridge ReadNativeContact so CEC missiles launched in EMCON/OTH or guided by a
                //    remote AWACS/consort can consume shared taskforce PlottingTable radar measurements
                //    instead of being rejected by the firing launcher's local ContactSensorAssignment.
                MethodInfo readContact = _runtimeType.GetMethod("ReadNativeContact", AllStatic);
                if (readContact != null)
                {
                    MethodInfo prefix = typeof(EgBridge).GetMethod(
                        nameof(ReadNativeContact_Prefix),
                        AllStatic);
                    _harmony.Patch(readContact, prefix: new HarmonyMethod(prefix));
                }

                // 3. Bridge ReadyRemoteGuide so injected Tier-1 consort illuminators and idle
                //    Targeting illuminators are permitted during remote/Forward Pass planning & launch.
                MethodInfo readyRemote = _runtimeType.GetMethod("ReadyRemoteGuide", AllStatic);
                if (readyRemote != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(ReadyRemoteGuide_Postfix),
                        AllStatic);
                    _harmony.Patch(readyRemote, postfix: new HarmonyMethod(postfix));
                }

                // 4. Bridge RemoteTransport so AWACS search radars with HasDataLink=True (e.g. AN/APY-9)
                //    qualify as remote transport carriers for ARH/SARH missiles with RequiresMissileTracking=false (e.g. AIM-174B, AIM-120D3).
                MethodInfo remoteTransport = _runtimeType.GetMethod("RemoteTransport", AllStatic);
                if (remoteTransport != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(RemoteTransport_Postfix),
                        AllStatic);
                    _harmony.Patch(remoteTransport, postfix: new HarmonyMethod(postfix));
                }

                // 5. Bridge FcrRange, LauncherObservation, RemotePrelaunchReady, and CanRadarSee so aircraft
                //    and ships in EMCON/OTH can align, pass pre-launch checks, and fire on remote AWACS/consort tracks.
                MethodInfo fcrRange = _runtimeType.GetMethod("FcrRange", AllStatic);
                if (fcrRange != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(FcrRange_Postfix),
                        AllStatic);
                    _harmony.Patch(fcrRange, postfix: new HarmonyMethod(postfix));
                }

                MethodInfo launcherObs = _runtimeType.GetMethod("LauncherObservation", AllStatic);
                if (launcherObs != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(LauncherObservation_Postfix),
                        AllStatic);
                    _harmony.Patch(launcherObs, postfix: new HarmonyMethod(postfix));
                }

                MethodInfo remotePrelaunchReady = _runtimeType.GetMethod("RemotePrelaunchReady", AllStatic);
                if (remotePrelaunchReady != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(RemotePrelaunchReady_Postfix),
                        AllStatic);
                    _harmony.Patch(remotePrelaunchReady, postfix: new HarmonyMethod(postfix));
                }

                MethodInfo canRadarSee = _runtimeType.GetMethod("CanRadarSee", AllStatic);
                if (canRadarSee != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(CanRadarSee_Postfix),
                        AllStatic);
                    _harmony.Patch(canRadarSee, postfix: new HarmonyMethod(postfix));
                }

                // 9. Bridge CommandTracking so Tier-1/Tier-2 datalink-capable missiles guided by an active
                //    remote AWACS/consort radar are not rejected by the launcher's local ContactSensorAssignment check.
                MethodInfo commandTracking = _runtimeType.GetMethod("CommandTracking", AllStatic);
                if (commandTracking != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(CommandTracking_Postfix),
                        AllStatic);
                    _harmony.Patch(commandTracking, postfix: new HarmonyMethod(postfix));
                }

                // 10. Scope ExtendedGuidance.Runtime.Illuminator so EMCON ships and non-CW/mismatched
                //     radars are never picked or retained for terminal SARH illumination.
                MethodInfo illuminator = _runtimeType.GetMethod("Illuminator", AllStatic);
                if (illuminator != null)
                {
                    MethodInfo prefix = typeof(EgBridge).GetMethod(
                        nameof(Illuminator_Prefix),
                        AllStatic);
                    MethodInfo finalizer = typeof(EgBridge).GetMethod(
                        nameof(Illuminator_Finalizer),
                        AllStatic);
                    _harmony.Patch(
                        illuminator,
                        prefix: new HarmonyMethod(prefix),
                        finalizer: new HarmonyMethod(finalizer));
                }

                // 11. Gate ExtendedGuidance.Runtime.RemoteLaunch on air targets through CecMod's
                //     4-tier Launch-on-Remote rules so Tier 2/3 platforms never bypass CEC gating,
                //     and align ForecastRemoteIllumination with CecMod's own-ship terminal LOR check.
                MethodInfo remoteLaunch = _runtimeType.GetMethod("RemoteLaunch", AllStatic);
                if (remoteLaunch != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(RemoteLaunch_Postfix),
                        AllStatic);
                    _harmony.Patch(remoteLaunch, postfix: new HarmonyMethod(postfix));
                }

                MethodInfo forecastIllum = _runtimeType.GetMethod("ForecastRemoteIllumination", AllStatic);
                if (forecastIllum != null)
                {
                    MethodInfo postfix = typeof(EgBridge).GetMethod(
                        nameof(ForecastRemoteIllumination_Postfix),
                        AllStatic);
                    _harmony.Patch(forecastIllum, postfix: new HarmonyMethod(postfix));
                }

                CecPlugin.Log.LogInfo("[CEC] ExtendedGuidance active — hybrid CEC + ExtendedGuidance realism bridge enabled.");
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogWarning($"[CEC] EgBridge runtime hook installation warning: {ex}");
            }
        }

        private static void PlanningLaunchVisibility_Prefix(Ammunition ammo, out AmmunitionParameters __state)
        {
            __state = RemoteEngagementPatch.ActiveSensorRangeAmmo;
            RemoteEngagementPatch.ActiveSensorRangeAmmo = ammo?._ap;
        }

        private static Exception PlanningLaunchVisibility_Finalizer(AmmunitionParameters __state, Exception __exception)
        {
            RemoteEngagementPatch.ActiveSensorRangeAmmo = __state;
            return __exception;
        }

        private static void PlanningLaunchVisibility_Postfix(
            ObjectBase host,
            ObjectBase target,
            ObjectBase.SensorRangeOptions options,
            bool excludeRadars,
            Ammunition ammo,
            ref float __result)
        {
            try
            {
                if (!IsActive
                    || HandoffPatch.IsCheckingRadioConnection
                    || excludeRadars
                    || host == null
                    || target == null
                    || !target.isAirTarget()
                    || ammo == null
                    || ammo._ap == null)
                {
                    return;
                }

                AmmunitionParameters ap = ammo._ap;
                if (!RemoteEngagementPatch.SupportsCooperativeGuidance(ap))
                    return;

                float distToTarget = CecCapability.HorizontalDistance(
                    host.transform.position,
                    target.transform.position);

                // PlanningLaunchCantSee checks PlanningLaunchVisibility < 20.669622f.
                float requiredVisibility = Mathf.Max(distToTarget, 21f);
                if (__result >= requiredVisibility)
                    return;

                if (CecCapability.CanPerformLaunchOnRemote(host, ap, target))
                {
                    __result = float.MaxValue;
                    return;
                }

                if (__result < 20.669622f)
                {
                    float organic = CecCapability.GetLocalOrganicAirHorizonRange(host, target, options);
                    if (organic >= 20.669622f)
                    {
                        if (distToTarget > 21f && !CecCapability.HasLocalRadarSight(host, target))
                        {
                            organic = Mathf.Min(organic, distToTarget - 1f);
                        }
                        __result = Mathf.Max(__result, organic);
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] PlanningLaunchVisibility_Postfix exception: {ex}");
            }
        }

        private static void PlanningLaunchCantSee_Postfix(
            ObjectBase host,
            ObjectBase target,
            Ammunition ammo,
            ref bool __result)
        {
            try
            {
                if (!__result
                    || !IsActive
                    || HandoffPatch.IsCheckingRadioConnection
                    || host == null
                    || target == null
                    || !target.isAirTarget()
                    || ammo?._ap == null)
                {
                    return;
                }

                if (CecCapability.CanPerformLaunchOnRemote(host, ammo._ap, target)
                    || CecCapability.GetLocalOrganicAirHorizonRange(host, target) >= 20.669622f)
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] PlanningLaunchCantSee_Postfix exception: {ex}");
            }
        }

        private static void PlanningMatchCantSee_Postfix(
            ObjectBase host,
            ObjectBase target,
            AmmunitionParameters ap,
            ref bool __result)
        {
            try
            {
                if (!__result
                    || !IsActive
                    || HandoffPatch.IsCheckingRadioConnection
                    || host == null
                    || target == null
                    || !target.isAirTarget()
                    || ap == null)
                {
                    return;
                }

                if (CecCapability.CanPerformLaunchOnRemote(host, ap, target)
                    || CecCapability.GetLocalOrganicAirHorizonRange(host, target) >= 20.669622f)
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] PlanningMatchCantSee_Postfix exception: {ex}");
            }
        }

        private static void ReadNativeContact_Prefix(
            ObjectBase launcher,
            ObjectBase target,
            ref SensorSystemRadar guide,
            ref WeaponBase weapon)
        {
            try
            {
                if (!IsActive || !(weapon is Missile m) || m._ap == null || launcher == null || target == null)
                    return;

                AmmunitionParameters ap = m._ap;
                bool isSarh = CecCapability.IsSarhMissile(ap);
                bool hasMidCourseDatalink = ap._midCourseCorrection != null
                                            && ap._midCourseCorrection.AllowsLauncherGuidance;
                if (!isSarh && !hasMidCourseDatalink)
                    return;

                if (CecCapability.GetPlatformNetwork(launcher) == CecCapability.CecNetwork.None)
                    return;

                ObjectBase trueLauncher = m._weaponSystem?._baseObject ?? m._launchPlatform;
                SensorSystemRadar activeGuider = GetActiveEgIlluminator(m) ?? m._guidingRadarSystem;
                bool guidedRemotely = (trueLauncher != null && launcher != trueLauncher)
                                      || (activeGuider?._baseObject != null && activeGuider._baseObject != trueLauncher);

                if (guidedRemotely)
                {
                    // Missile is guided by a consort/AWACS whose sensors are not in trueLauncher's WeaponParameters.
                    guide = null;
                    weapon = null;
                    return;
                }

                // Launcher is guiding on its own DatalinkCarrier (e.g. eu_AEGIS_BL9), but own-ship air radars
                // are in EMCON or horizon-blocked (OTH). Allow consuming the cooperative taskforce track
                // if the engagement qualifies for Launch-on-Remote, or if an in-flight mid-course missile
                // still has a qualifying Tier 1/2 cooperative tracker (e.g. Own-Ship LOR).
                if (!CecCapability.HasLocalRadarSight(launcher, target))
                {
                    bool canUseSharedTrack = CecCapability.CanPerformLaunchOnRemote(launcher, ap, target);
                    if (!canUseSharedTrack
                        && m.isLaunched()
                        && CecCapability.GetMissileProfile(ap).AllowMidCourseHandoff)
                    {
                        ObjectBase coop = CecCapability.FindBestTrackingCooperator(launcher, target);
                        if (coop != null)
                        {
                            var tier = CecCapability.EvaluateInteraction(launcher, coop);
                            canUseSharedTrack = tier != InteractionTier.Incompatible
                                                && tier != InteractionTier.Tier3_TrackRelay;
                        }
                    }

                    if (canUseSharedTrack)
                    {
                        guide = null;
                        weapon = null;
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] ReadNativeContact_Prefix exception: {ex}");
            }
        }

        private static void ReadyRemoteGuide_Postfix(
            SensorSystemRadar radar,
            WeaponSystem weapon,
            AmmunitionParameters ap,
            ObjectBase target,
            bool planning,
            ref bool __result)
        {
            try
            {
                if (__result
                    || !IsActive
                    || radar == null
                    || weapon?._vwp == null
                    || weapon._baseObject == null
                    || ap == null
                    || target == null)
                {
                    return;
                }

                if (radar.IsDestroyed
                    || radar.Inoperable.Value
                    || radar._radar == null
                    || radar._baseObject == null
                    || radar._baseObject.IsDestroyed)
                {
                    return;
                }

                if (!radar.CanGuideAmmo(ap))
                    return;

                bool sameHost = radar._baseObject == weapon._baseObject;
                if (!sameHost)
                {
                    if (weapon._vwp._associatedSensors == null || !weapon._vwp._associatedSensors.Contains(radar))
                        return;

                    var tier = CecCapability.EvaluateInteraction(weapon._baseObject, radar._baseObject);
                    if (tier != InteractionTier.Tier1_FullCec
                        && tier != InteractionTier.SatcomGlobal
                        && tier != InteractionTier.Tier1_IntraFlightOnly)
                    {
                        return;
                    }

                    float linkDist = CecCapability.HorizontalDistance(
                        weapon._baseObject.transform.position,
                        radar._baseObject.transform.position);
                    if (!CecCapability.ArePlatformsInDatalinkReach(weapon._baseObject, radar._baseObject, linkDist))
                        return;
                }

                bool powerReady = radar.IsOn.Value
                                  || ((planning || radar._type == SensorSystemRadar.RadarType.Targeting)
                                      && weapon._vwp._autoEnableSensor
                                      && !radar.isBusy());
                if (!powerReady)
                    return;

                if (radar._preLaunchTargetObject != null && radar._preLaunchTargetObject != target)
                    return;

                if (radar.HasFreeTargetChannels(target) && radar.HasFreeWeaponChannels())
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] ReadyRemoteGuide_Postfix exception: {ex}");
            }
        }

        private static void RemoteTransport_Postfix(
            SensorSystemRadar radar,
            AmmunitionParameters ap,
            ref bool __result)
        {
            try
            {
                if (__result || !IsActive || radar == null || radar.IsDestroyed || radar.Inoperable.Value)
                    return;

                if (radar._radar?._rp == null || !radar._radar._rp._hasDataLink)
                    return;

                if (radar._baseObject != null
                    && CecCapability.GetPlatformNetwork(radar._baseObject) != CecCapability.CecNetwork.None)
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] RemoteTransport_Postfix exception: {ex}");
            }
        }

        private static void FcrRange_Postfix(
            WeaponSystem weapon,
            ObjectBase target,
            Ammunition ammo,
            ObjectBase.SensorRangeOptions options,
            ref float __result)
        {
            try
            {
                if (__result > 0f
                    || !IsActive
                    || HandoffPatch.IsCheckingRadioConnection
                    || weapon?._baseObject == null
                    || ammo?._ap == null
                    || target == null
                    || !target.isAirTarget())
                {
                    return;
                }

                // Standalone IR / fire-and-forget weapons (e.g. AIM-9M, R-73) require no FCR or
                // launcher datalink; preserve ExtendedGuidance's -1f (unlimited FCR) return value.
                if (!RemoteEngagementPatch.SupportsCooperativeGuidance(ammo._ap))
                {
                    return;
                }

                if (CecCapability.CanPerformLaunchOnRemote(weapon._baseObject, ammo._ap, target))
                {
                    __result = float.MaxValue;
                    return;
                }

                float organicFcr = CecCapability.GetLocalOrganicFcrHorizonRange(weapon, ammo._ap, target, options);
                if (organicFcr >= 20.669622f)
                {
                    float distToTarget = CecCapability.HorizontalDistance(
                        weapon._baseObject.transform.position,
                        target.transform.position);
                    if (distToTarget > 21f && !CecCapability.HasLocalRadarSight(weapon._baseObject, target))
                    {
                        organicFcr = Mathf.Min(organicFcr, distToTarget - 1f);
                    }
                    __result = organicFcr;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] FcrRange_Postfix exception: {ex}");
            }
        }

        private static void LauncherObservation_Postfix(
            WeaponSystem weapon,
            ObjectBase target,
            AmmunitionParameters ap,
            ref bool __result)
        {
            try
            {
                if (__result
                    || !IsActive
                    || HandoffPatch.IsCheckingRadioConnection
                    || weapon?._baseObject == null
                    || ap == null
                    || target == null
                    || !target.isAirTarget())
                {
                    return;
                }

                if (CecCapability.CanPerformLaunchOnRemote(weapon._baseObject, ap, target))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] LauncherObservation_Postfix exception: {ex}");
            }
        }

        private static void RemotePrelaunchReady_Postfix(
            WeaponSystem weapon,
            ObjectBase target,
            ref bool __result)
        {
            try
            {
                if (__result
                    || !IsActive
                    || weapon?._baseObject == null
                    || target == null
                    || !target.isAirTarget())
                {
                    return;
                }

                AmmunitionParameters ap = weapon._ammoForEngage?._ap;
                if (ap == null && weapon is WeaponSystemHardpoint hp && hp._weapons != null && hp._weapons.Count > 0)
                    ap = hp._weapons[0]?._ap;
                if (ap == null)
                    ap = weapon._ammunitionOnWeapon?._ap;

                if (ap != null && CecCapability.CanPerformLaunchOnRemote(weapon._baseObject, ap, target))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] RemotePrelaunchReady_Postfix exception: {ex}");
            }
        }

        private static void CanRadarSee_Postfix(
            SensorSystemRadar radar,
            ObjectBase target,
            ref bool __result)
        {
            try
            {
                if (__result
                    || !IsActive
                    || radar?._baseObject == null
                    || target == null
                    || !target.isAirTarget())
                {
                    return;
                }

                if (radar.IsOn.Value
                    && !radar.IsDestroyed
                    && !radar.Inoperable.Value
                    && CecCapability.RadarCanSee(radar, target))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] CanRadarSee_Postfix exception: {ex}");
            }
        }

        private static void CommandTracking_Postfix(
            object s,
            ref bool __result)
        {
            try
            {
                if (__result || !IsActive || s == null || _stateMissileRef == null)
                    return;

                Missile m = _stateMissileRef(s);
                SensorSystemRadar guider = m?._guidingRadarSystem;
                if (m == null
                    || m._ap == null
                    || guider == null
                    || guider.IsDestroyed
                    || guider.Inoperable.Value
                    || !guider.IsOn.Value)
                {
                    return;
                }

                var mProfile = CecCapability.GetMissileProfile(m._ap);
                if (mProfile.CecTier <= CecTier.Tier2
                    && guider.CanGuideAmmo(m._ap)
                    && CecCapability.RadarCanReachMissile(guider, m))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] CommandTracking_Postfix exception: {ex}");
            }
        }

        private static void Illuminator_Prefix(object s, out Missile __state)
        {
            __state = ActiveEgIlluminatorMissile;
            Missile m = (s != null && _stateMissileRef != null) ? _stateMissileRef(s) : null;
            ActiveEgIlluminatorMissile = m;

            try
            {
                if (s != null && m != null && _stateIlluminatorRef != null && _releaseIlluminatorInvoker != null)
                {
                    SensorSystemRadar currentIllum = _stateIlluminatorRef(s);
                    if (currentIllum != null && currentIllum._baseObject != null)
                    {
                        ObjectBase trueLauncher = m._weaponSystem?._baseObject ?? m._launchPlatform;
                        bool allowOwnTerminalLor = trueLauncher != null
                            && currentIllum._baseObject == trueLauncher
                            && CecCapability.GetPlatformProfile(trueLauncher).CecTier == CecTier.Tier1
                            && m.CurrentIntendedTargetObject != null
                            && !CecCapability.HasForwardPassIlluminatorCoverage(trueLauncher, m._ap, m.CurrentIntendedTargetObject);

                        var tier = CecCapability.GetPlatformProfile(currentIllum._baseObject).CecTier;
                        if (!allowOwnTerminalLor
                            && (tier == CecTier.Tier1 || tier == CecTier.Tier2)
                            && CecCapability.IsPlatformInAirRadarEmcon(currentIllum._baseObject))
                        {
                            _releaseIlluminatorInvoker(null, s);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] Illuminator_Prefix exception: {ex}");
            }
        }

        private static Exception Illuminator_Finalizer(Missile __state, Exception __exception)
        {
            ActiveEgIlluminatorMissile = __state;
            return __exception;
        }

        private static void RemoteLaunch_Postfix(
            WeaponSystem weapon,
            ObjectBase target,
            AmmunitionParameters ap,
            ref bool __result)
        {
            try
            {
                if (!__result
                    || !IsActive
                    || weapon?._baseObject == null
                    || target == null
                    || !target.isAirTarget()
                    || ap == null)
                {
                    return;
                }

                if (!CecCapability.HasLocalRadarSight(weapon._baseObject, target)
                    && !CecCapability.CanPerformLaunchOnRemote(weapon._baseObject, ap, target))
                {
                    __result = false;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] RemoteLaunch_Postfix exception: {ex}");
            }
        }

        private static void ForecastRemoteIllumination_Postfix(
            WeaponSystem weapon,
            ObjectBase target,
            AmmunitionParameters ap,
            ref bool __result)
        {
            try
            {
                if (__result
                    || !IsActive
                    || weapon?._baseObject == null
                    || target == null
                    || !target.isAirTarget()
                    || ap == null)
                {
                    return;
                }

                if (CecCapability.CanPerformLaunchOnRemote(weapon._baseObject, ap, target))
                {
                    __result = true;
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log.LogError($"[CEC] ForecastRemoteIllumination_Postfix exception: {ex}");
            }
        }
    }
}
