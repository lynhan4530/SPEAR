#nullable disable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using DynamicEwMod.Config;
using DynamicEwMod.Core;
using DynamicEwMod.Data;
using DynamicEwMod.Patches;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Compat
{
    internal static class EgEwBridge
    {
        private struct EgChaffContextSnapshot
        {
            internal float RcsBoost;
            internal float SpreadScale;
            internal float AntiCmRetention;
        }

        private struct CaptureNoiseState
        {
            internal int InitialCount;
            internal double EffectiveResistance;
            internal ObjectBase Receiver;
        }

        [ThreadStatic]
        private static float _egChaffRcsBoost;

        [ThreadStatic]
        private static float _egChaffSpreadScale;

        [ThreadStatic]
        private static float _egAntiCmRetention;

        private static FieldInfo _boresightNoiseField;
        private static Func<IList, int, double, double> _scaleNoiseEmitterAt;
        private static Action<IList, Vector3, double> _addVirtualEscortEmitter;
        private static Func<Missile, bool, object> _egRuntimeGet;
        private static Func<object, Missile> _getStateMissile;
        private static Func<object, bool> _getStateStatusDecoy;
        private static Func<object, bool> _getStateIsHoj;
        private static Func<object, double> _getSampleAntiCm;
        private static Action<object, double> _setSampleAntiCm;
        private static Func<bool> _getEgStatusActive;
        private static Func<bool> _getEgApiDiscardedReady;
        private static bool _hasAnyActiveProbe;
        private static bool _egRuntimeFaulted;
        private static ManualLogSource _log;

        internal static bool IsEgRuntimeFaulted => _egRuntimeFaulted;

        internal static bool IsEgRuntimeActive
        {
            get
            {
                if (!ModCompat.HasExtendedGuidanceAssembly || _egRuntimeFaulted || !_hasAnyActiveProbe)
                    return false;

                if (_getEgStatusActive != null && !_getEgStatusActive())
                    return false;

                if (_getEgApiDiscardedReady != null && !_getEgApiDiscardedReady())
                    return false;

                return true;
            }
        }

        internal static bool IsHybridBridgeActive =>
            IsEgRuntimeActive && EwConfig.EnableEgBridge && _egRuntimeGet != null;

        internal static bool HasChaffSynergyHook { get; private set; }
        internal static bool HasRadioPathHook { get; private set; }
        internal static bool HasHojStateAccessor => _getStateIsHoj != null;

        private static object TryGetEgState(Missile missile)
        {
            if (!IsHybridBridgeActive || missile == null)
                return null;

            try
            {
                return _egRuntimeGet(missile, false);
            }
            catch (Exception ex)
            {
                _egRuntimeFaulted = true;
                _log?.LogWarning(
                    $"[DynamicEW] EgEwBridge disabled after ExtendedGuidance.Runtime.Get threw {ex.GetType().Name}: {ex.Message}. Falling back to standalone vanilla EW mode.");
                return null;
            }
        }

        internal static bool IsMissileManagedByEg(Missile missile)
        {
            return TryGetEgState(missile) != null;
        }

        internal static bool IsEgMissileTrackingDecoy(Missile missile)
        {
            if (_getStateStatusDecoy == null)
                return false;

            object state = TryGetEgState(missile);
            return state != null && _getStateStatusDecoy(state);
        }

        internal static bool IsEgMissileInHoj(Missile missile)
        {
            if (_getStateIsHoj == null)
                return false;

            object state = TryGetEgState(missile);
            return state != null && _getStateIsHoj(state);
        }

        internal static void Initialize(Harmony harmony, ManualLogSource log)
        {
            _log = log;
            _egRuntimeFaulted = false;
            _getEgStatusActive = null;
            _getEgApiDiscardedReady = null;
            _hasAnyActiveProbe = false;
            HasChaffSynergyHook = false;
            HasRadioPathHook = false;
            if (!ModCompat.HasExtendedGuidanceAssembly)
                return;

            Type runtimeType = FindType("ExtendedGuidance.Runtime");
            Type emitterType = FindType("ExtendedGuidance.NoiseEmitter");
            Type stateType = FindType("ExtendedGuidance.State");
            Type sampleType = FindType("ExtendedGuidance.Sample");
            Type chaffModelType = FindType("ExtendedGuidance.ChaffModel");
            Type statusApiType = FindType("ExtendedGuidance.MissileStatusApi");
            Type apiType = FindType("ExtendedGuidance.Api");

            if (statusApiType != null)
            {
                _getEgStatusActive = BuildStaticBoolFieldGetter(statusApiType, "Active");
            }
            if (apiType != null)
            {
                _getEgApiDiscardedReady = BuildStaticRefNotNullGetter(apiType, "DiscardedFromLauncher");
            }
            _hasAnyActiveProbe = _getEgStatusActive != null || _getEgApiDiscardedReady != null;

            if (!_hasAnyActiveProbe)
            {
                log?.LogWarning("[DynamicEW] ExtendedGuidance assembly found, but neither MissileStatusApi.Active nor Api.DiscardedFromLauncher could be bound — EG bridge disabled for safety.");
                return;
            }

            bool runtimeActiveNow = IsEgRuntimeActive;
            if (!runtimeActiveNow)
            {
                log?.LogInfo("[DynamicEW] ExtendedGuidance assembly is loaded in AppDomain, but EG runtime is INACTIVE (disabled in submods.ini or not yet initialized). Bridge will stay dormant unless EG activates.");
            }

            if (runtimeType == null || emitterType == null)
            {
                log?.LogWarning("[DynamicEW] ExtendedGuidance detected but Runtime/NoiseEmitter types were not found.");
                return;
            }

            MethodInfo getMethod = AccessTools.Method(runtimeType, "Get", new[] { typeof(Missile), typeof(bool) });
            if (getMethod != null)
            {
                _egRuntimeGet = BuildRuntimeGetDelegate(getMethod);
            }

            // Compile zero-GC Expression accessors once during initialization.
            if (stateType != null)
            {
                _getStateMissile = BuildFieldGetter<Missile>(stateType, "Missile");
                _getStateStatusDecoy = BuildFieldGetter<bool>(stateType, "StatusDecoy");
                _getStateIsHoj = BuildStateIsHojGetter(stateType);
            }
            if (sampleType != null)
            {
                _getSampleAntiCm = BuildFieldGetter<double>(sampleType, "AntiCountermeasures");
                _setSampleAntiCm = BuildFieldSetter<double>(sampleType, "AntiCountermeasures");
            }

            _boresightNoiseField = AccessTools.Field(emitterType, "BoresightNoise");
            _scaleNoiseEmitterAt = BuildNoiseEmitterScaler(emitterType);
            _addVirtualEscortEmitter = BuildVirtualEscortEmitterAdder(runtimeType, emitterType);
            MethodInfo captureMethod = AccessTools.Method(runtimeType, "CaptureNoiseEmitter");
            if (_boresightNoiseField != null && captureMethod != null)
            {
                var prefix = new HarmonyMethod(typeof(EgEwBridge), nameof(CaptureNoiseEmitterPrefix));
                var postfix = new HarmonyMethod(typeof(EgEwBridge), nameof(CaptureNoiseEmitterPostfix));
                harmony.Patch(captureMethod, prefix: prefix, postfix: postfix);
                log?.LogInfo($"[DynamicEW] EgEwBridge patched ExtendedGuidance.Runtime.CaptureNoiseEmitter (RuntimeActive={runtimeActiveNow}, HybridBridge={_egRuntimeGet != null}, HOJ={_getStateIsHoj != null}, ZeroGcEscort={_addVirtualEscortEmitter != null}).");
            }
            else
            {
                log?.LogWarning("[DynamicEW] ExtendedGuidance CaptureNoiseEmitter or BoresightNoise not found.");
            }

            Type emissionModelType = FindType("ExtendedGuidance.JammerEmissionModel");
            MethodInfo resolveMethod = emissionModelType != null ? AccessTools.Method(emissionModelType, "Resolve") : null;
            if (resolveMethod != null)
            {
                harmony.Patch(resolveMethod, prefix: new HarmonyMethod(typeof(EgEwBridge), nameof(JammerEmissionModelResolvePrefix)));
                log?.LogInfo("[DynamicEW] EgEwBridge patched ExtendedGuidance.JammerEmissionModel.Resolve.");
            }

            // Option A: Hybrid EG RF Chaff Synergy — hooks Runtime.Capture (RF-only, NEVER CaptureIR)
            // + ChaffModel.Strength & ChaffModel.Spread (all primitive double, literal 0-byte GC).
            if (stateType != null && chaffModelType != null && _getStateMissile != null)
            {
                MethodInfo rfCaptureMethod = AccessTools.Method(runtimeType, "Capture", new[] { stateType, typeof(double) });
                MethodInfo chaffStrengthMethod = AccessTools.Method(chaffModelType, "Strength", new[] { typeof(double), typeof(double), typeof(double) });
                MethodInfo chaffSpreadMethod = AccessTools.Method(chaffModelType, "Spread", new[] { typeof(double) });

                if (rfCaptureMethod != null && chaffStrengthMethod != null && chaffSpreadMethod != null)
                {
                    harmony.Patch(
                        rfCaptureMethod,
                        prefix: new HarmonyMethod(typeof(EgEwBridge), nameof(RfCapturePrefix)),
                        postfix: new HarmonyMethod(typeof(EgEwBridge), nameof(RfCapturePostfix)),
                        finalizer: new HarmonyMethod(typeof(EgEwBridge), nameof(RfCaptureFinalizer)));

                    harmony.Patch(
                        chaffStrengthMethod,
                        postfix: new HarmonyMethod(typeof(EgEwBridge), nameof(ChaffModelStrengthPostfix)));

                    harmony.Patch(
                        chaffSpreadMethod,
                        postfix: new HarmonyMethod(typeof(EgEwBridge), nameof(ChaffModelSpreadPostfix)));

                    HasChaffSynergyHook = true;
                    log?.LogInfo("[DynamicEW] EgEwBridge patched ExtendedGuidance RF Capture + ChaffModel (Hybrid Jammer+Chaff Synergy active).");
                }
            }

            if (stateType != null && _getStateMissile != null)
            {
                MethodInfo radioPathMethod = AccessTools.Method(runtimeType, "RadioPath", new[] { stateType, typeof(bool) });
                if (radioPathMethod != null)
                {
                    harmony.Patch(
                        radioPathMethod,
                        postfix: new HarmonyMethod(typeof(EgEwBridge), nameof(RadioPathPostfix)));
                    HasRadioPathHook = true;
                    log?.LogInfo("[DynamicEW] EgEwBridge patched ExtendedGuidance.Runtime.RadioPath (Datalink/Uplink EW active).");
                }
            }
        }

        private static Func<Missile, bool, object> BuildRuntimeGetDelegate(MethodInfo getMethod)
        {
            try
            {
                var dm = new DynamicMethod(
                    "DynamicEw_Call_EgRuntimeGet",
                    typeof(object),
                    new[] { typeof(Missile), typeof(bool) },
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, getMethod);
                il.Emit(OpCodes.Ret);
                return (Func<Missile, bool, object>)dm.CreateDelegate(typeof(Func<Missile, bool, object>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<bool> BuildStaticBoolFieldGetter(Type declaringType, string fieldName)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(declaringType, fieldName);
                if (fi == null || !fi.IsStatic || fi.FieldType != typeof(bool))
                    return null;

                var dm = new DynamicMethod(
                    $"DynamicEw_GetStatic_{declaringType.Name}_{fieldName}",
                    typeof(bool),
                    Type.EmptyTypes,
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldsfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<bool>)dm.CreateDelegate(typeof(Func<bool>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<bool> BuildStaticRefNotNullGetter(Type declaringType, string fieldName)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(declaringType, fieldName);
                if (fi == null || !fi.IsStatic || fi.FieldType.IsValueType)
                    return null;

                var dm = new DynamicMethod(
                    $"DynamicEw_HasStatic_{declaringType.Name}_{fieldName}",
                    typeof(bool),
                    Type.EmptyTypes,
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldsfld, fi);
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Cgt_Un);
                il.Emit(OpCodes.Ret);
                return (Func<bool>)dm.CreateDelegate(typeof(Func<bool>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<object, TField> BuildFieldGetter<TField>(Type declaringType, string fieldName)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(declaringType, fieldName);
                if (fi == null || fi.FieldType != typeof(TField))
                    return null;

                // Use DynamicMethod with skipVisibility: true so cross-assembly internal types/fields work on Mono.
                var dm = new DynamicMethod(
                    $"DynamicEw_Get_{declaringType.Name}_{fieldName}",
                    typeof(TField),
                    new[] { typeof(object) },
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, declaringType);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<object, TField>)dm.CreateDelegate(typeof(Func<object, TField>));
            }
            catch
            {
                return null;
            }
        }

        private static Action<object, TField> BuildFieldSetter<TField>(Type declaringType, string fieldName)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(declaringType, fieldName);
                if (fi == null || fi.FieldType != typeof(TField))
                    return null;

                var dm = new DynamicMethod(
                    $"DynamicEw_Set_{declaringType.Name}_{fieldName}",
                    typeof(void),
                    new[] { typeof(object), typeof(TField) },
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);
                ILGenerator il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, declaringType);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Stfld, fi);
                il.Emit(OpCodes.Ret);
                return (Action<object, TField>)dm.CreateDelegate(typeof(Action<object, TField>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<IList, int, double, double> BuildNoiseEmitterScaler(Type emitterType)
        {
            try
            {
                if (emitterType == null)
                    return null;

                FieldInfo boresightField = AccessTools.Field(emitterType, "BoresightNoise");
                Type listType = typeof(List<>).MakeGenericType(emitterType);
                MethodInfo getItem = listType.GetMethod("get_Item", new[] { typeof(int) });
                MethodInfo setItem = listType.GetMethod("set_Item", new[] { typeof(int), emitterType });
                if (boresightField == null || getItem == null || setItem == null)
                    return null;

                var dm = new DynamicMethod(
                    "DynamicEw_ScaleNoiseEmitterAt",
                    typeof(double),
                    new[] { typeof(IList), typeof(int), typeof(double) },
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);

                ILGenerator il = dm.GetILGenerator();
                LocalBuilder locElem = il.DeclareLocal(emitterType);
                LocalBuilder locScaled = il.DeclareLocal(typeof(double));

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, listType);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Callvirt, getItem);
                il.Emit(OpCodes.Stloc, locElem);

                il.Emit(OpCodes.Ldloca_S, locElem);
                il.Emit(OpCodes.Ldloca_S, locElem);
                il.Emit(OpCodes.Ldfld, boresightField);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Mul);
                il.Emit(OpCodes.Dup);
                il.Emit(OpCodes.Stloc, locScaled);
                il.Emit(OpCodes.Stfld, boresightField);

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, listType);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Ldloc, locElem);
                il.Emit(OpCodes.Callvirt, setItem);

                il.Emit(OpCodes.Ldloc, locScaled);
                il.Emit(OpCodes.Ret);

                return (Func<IList, int, double, double>)dm.CreateDelegate(typeof(Func<IList, int, double, double>));
            }
            catch
            {
                return null;
            }
        }

        private static Action<IList, Vector3, double> BuildVirtualEscortEmitterAdder(Type runtimeType, Type emitterType)
        {
            try
            {
                if (runtimeType == null || emitterType == null)
                    return null;

                MethodInfo vecMethod = AccessTools.Method(runtimeType, "Vec", new[] { typeof(Vector3) });
                FieldInfo posField = AccessTools.Field(emitterType, "Position");
                FieldInfo boresightField = AccessTools.Field(emitterType, "BoresightNoise");
                Type listType = typeof(List<>).MakeGenericType(emitterType);
                MethodInfo addMethod = listType.GetMethod("Add", new[] { emitterType });
                if (vecMethod == null || posField == null || boresightField == null || addMethod == null)
                    return null;

                var dm = new DynamicMethod(
                    "DynamicEw_AddVirtualEscortEmitter",
                    typeof(void),
                    new[] { typeof(IList), typeof(Vector3), typeof(double) },
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);

                ILGenerator il = dm.GetILGenerator();
                LocalBuilder locElem = il.DeclareLocal(emitterType);

                il.Emit(OpCodes.Ldloca_S, locElem);
                il.Emit(OpCodes.Initobj, emitterType);

                il.Emit(OpCodes.Ldloca_S, locElem);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, vecMethod);
                il.Emit(OpCodes.Stfld, posField);

                il.Emit(OpCodes.Ldloca_S, locElem);
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Stfld, boresightField);

                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, listType);
                il.Emit(OpCodes.Ldloc, locElem);
                il.Emit(OpCodes.Callvirt, addMethod);
                il.Emit(OpCodes.Ret);

                return (Action<IList, Vector3, double>)dm.CreateDelegate(typeof(Action<IList, Vector3, double>));
            }
            catch
            {
                return null;
            }
        }

        private static Func<object, bool> BuildStateIsHojGetter(Type stateType)
        {
            try
            {
                FieldInfo navTrackField = AccessTools.Field(stateType, "NavigationTrack");
                if (navTrackField == null)
                    return null;

                Type trackType = navTrackField.FieldType;
                FieldInfo passiveKindField = AccessTools.Field(trackType, "PassiveKind");
                FieldInfo bearingOnlyField = AccessTools.Field(trackType, "BearingOnly");
                if (passiveKindField == null || bearingOnlyField == null)
                    return null;

                // Emits zero-GC, zero-copy IL (skipVisibility: true for internal ExtendedGuidance.State):
                //   return s.NavigationTrack.BearingOnly && (int)s.NavigationTrack.PassiveKind == 1;
                // Requires BearingOnly == true on NavigationTrack so Sloppy HOJ wander NEVER applies once
                // an EG missile has burned through to a full 3D radar lock (or has a 3D support track).
                var dm = new DynamicMethod(
                    "DynamicEw_GetStateIsHoj",
                    typeof(bool),
                    new[] { typeof(object) },
                    typeof(EgEwBridge).Module,
                    skipVisibility: true);

                ILGenerator il = dm.GetILGenerator();
                Label returnFalseLabel = il.DefineLabel();

                // if (!s.NavigationTrack.BearingOnly) return false;
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, stateType);
                il.Emit(OpCodes.Ldflda, navTrackField);
                il.Emit(OpCodes.Ldfld, bearingOnlyField);
                il.Emit(OpCodes.Brfalse_S, returnFalseLabel);

                // return (int)s.NavigationTrack.PassiveKind == 1; (PassiveKind.Jammer == 1)
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, stateType);
                il.Emit(OpCodes.Ldflda, navTrackField);
                il.Emit(OpCodes.Ldfld, passiveKindField);
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Ceq);
                il.Emit(OpCodes.Ret);

                il.MarkLabel(returnFalseLabel);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ret);

                return (Func<object, bool>)dm.CreateDelegate(typeof(Func<object, bool>));
            }
            catch
            {
                return null;
            }
        }

        private static Type FindType(string fullName)
        {
            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type t = assemblies[i].GetType(fullName, throwOnError: false);
                if (t != null)
                    return t;
            }
            return null;
        }

        private static void RfCapturePrefix(object state, out EgChaffContextSnapshot __state)
        {
            __state = new EgChaffContextSnapshot
            {
                RcsBoost = _egChaffRcsBoost,
                SpreadScale = _egChaffSpreadScale,
                AntiCmRetention = _egAntiCmRetention
            };

            _egChaffRcsBoost = 1.0f;
            _egChaffSpreadScale = 1.0f;
            _egAntiCmRetention = 1.0f;

            if (!EwConfig.EnableMod || !EwConfig.EnableEgBridge || !IsEgRuntimeActive || !EwConfig.EnableChaffJammerSynergy || state == null || _getStateMissile == null)
                return;

            Missile missile = _getStateMissile(state);
            if (missile == null ||
                !EwTerminalState.IsStrictRfMissile(missile) ||
                EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap))
            {
                return;
            }

            CachedMissileMeta meta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
            MissileEwProfile profile = meta != null
                ? meta.Profile
                : MissileEwProfile.FromTier(SeekerEccmTier.ModernMonopulse);

            float pull = 0f;
            float noise = 0f;
            if (EwTerminalState.TryGetRecord(missile.UniqueID, out TerminalMissileRecord rec))
            {
                pull = rec.DeceptionPullLevel;
                noise = rec.NoiseDegradationLevel;
            }

            // If target is actively deceptive-jamming right now even early in terminal approach, supply synergy floor.
            if (pull < 0.25f)
            {
                ObjectBase target = missile.CurrentTarget ?? missile.CurrentIntendedTargetObject;
                if (target != null && ChaffSynergyPatch.HasActiveCoBandDefensiveEcm(target, missile))
                {
                    pull = Mathf.Max(pull, 0.30f);
                }
            }

            if (pull <= 0.001f && noise <= 0.001f)
                return;

            TerminalEwMath.ComputeEgChaffSynergyScales(
                pull,
                noise,
                in profile,
                isPoweredDecoy: false,
                out float rcsMult,
                out float spreadScale,
                out float antiCmRet);

            _egChaffRcsBoost = rcsMult;
            _egChaffSpreadScale = spreadScale;
            _egAntiCmRetention = antiCmRet;
        }

        private static void RfCapturePostfix(object __result)
        {
            if (__result == null || _egAntiCmRetention >= 0.999f || _getSampleAntiCm == null || _setSampleAntiCm == null)
                return;

            double current = _getSampleAntiCm(__result);
            if (current > 0.0 && current < 0.999)
            {
                _setSampleAntiCm(__result, current * _egAntiCmRetention);
            }
        }

        private static void RfCaptureFinalizer(EgChaffContextSnapshot __state)
        {
            _egChaffRcsBoost = __state.RcsBoost;
            _egChaffSpreadScale = __state.SpreadScale;
            _egAntiCmRetention = __state.AntiCmRetention;
        }

        private static void ChaffModelStrengthPostfix(ref double __result)
        {
            if (_egChaffRcsBoost > 1.001f && __result > 0.0)
            {
                __result *= _egChaffRcsBoost;
            }
        }

        private static void ChaffModelSpreadPostfix(ref double __result)
        {
            if (_egChaffSpreadScale > 0.1f && _egChaffSpreadScale < 0.999f && __result > 0.0)
            {
                __result *= _egChaffSpreadScale;
            }
        }

        private static bool JammerEmissionModelResolvePrefix(SensorSystemECM sensor)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableEgBridge || !IsEgRuntimeActive || sensor == null)
                return true;

            return !EwReceiverModel.InPause(sensor) && EwUnitStateManager.IsJammerRadiatingNoise(sensor);
        }

        private static bool CaptureNoiseEmitterPrefix(
            object output,
            SensorSystemECM sensor,
            ObjectBase receiver,
            Globals.Frequency frequency,
            ref double resistance,
            ObjectBase queryTarget,
            out CaptureNoiseState __state)
        {
            __state = new CaptureNoiseState
            {
                InitialCount = output is IList list ? list.Count : 0,
                EffectiveResistance = resistance,
                Receiver = receiver
            };

            if (!EwConfig.EnableMod || !EwConfig.EnableEgBridge || !IsEgRuntimeActive)
                return true;

            // Enforce EMCON & non-radiating standoff jammer check
            if (sensor != null && (EwReceiverModel.InPause(sensor) || !EwUnitStateManager.IsJammerRadiatingNoise(sensor)))
                return false;

            // Prevent off-target directional pods (e.g. Pod #3 aimed at Sovremenny) from leaking SSJ onto Slava
            if (sensor != null &&
                sensor._ecm?._ep != null &&
                receiver != null &&
                sensor._baseObject == queryTarget)
            {
                ECMParameters ep = sensor._ecm._ep;
                if ((ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal) &&
                    (sensor.Jams.Value || sensor._associatedTarget != null || sensor._geoPositionTargeted))
                {
                    float halfFov = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                    if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(sensor, sensor._baseObject, receiver.transform.position, halfFov, out _, out _))
                        return false;
                }
            }

            // Sync missile seeker ECCM resistance (checked first in case a Workshop missile sets _obp) or ship/aircraft radar ECCM tier
            if (receiver != null)
            {
                if (receiver is Missile missile && EwTerminalState.IsStrictRfMissile(missile))
                {
                    CachedMissileMeta mMeta = EwTerminalState.GetOrCreateMissileMeta(missile._ap);
                    if (mMeta != null)
                    {
                        double seekerRes = mMeta.Profile.BaseDeceptionResistance * 0.65;
                        if (seekerRes > resistance)
                            resistance = seekerRes;
                    }
                }
                else if (receiver._obp != null)
                {
                    double maxTierJr = GetMaxRadarTierResistance(receiver, frequency);
                    if (maxTierJr > resistance)
                        resistance = maxTierJr;
                }
            }

            __state.EffectiveResistance = resistance;
            return true;
        }

        private static void CaptureNoiseEmitterPostfix(
            object output,
            SensorSystemECM sensor,
            Globals.Frequency frequency,
            ObjectBase queryTarget,
            CaptureNoiseState __state)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableEgBridge || !IsEgRuntimeActive)
                return;

            if (output is not IList list || list.Count <= __state.InitialCount || sensor?._ecm == null)
                return;

            ECMParameters ep = sensor._ecm._ep;
            if (ep == null)
                return;

            CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
            if (ecmMeta == null)
                return;

            ObjectBase jamHost = sensor._baseObject;
            float bandFactor = EwConfig.EnableFiniteBandPower
                ? EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(sensor, jamHost, frequency, in ecmMeta.Profile)
                : 1.0f;
            Vector3 receiverPos = __state.Receiver != null ? __state.Receiver.transform.position : sensor.SensorPosition + Vector3.forward * 100f;
            float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                sensor, jamHost, in ecmMeta.Profile, receiverPos, includeBankAnd3D: __state.Receiver != null, out float clampedPeakKw);
            float erpScale = ep._peakPower > 1e-6f ? (clampedPeakKw / ep._peakPower) : 1.0f;

            // Sync ExtendedGuidance's linear (jamEff - resistance) to SP_DynamicEW's real-world logarithmic ECCM processing gain
            double eccmSyncMult = 1.0;
            if (__state.Receiver != null && !(__state.Receiver is Missile) && __state.EffectiveResistance > 0.001)
            {
                float legacyJamEff = SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb);
                double egLinearNum = Math.Max(0.01, (double)legacyJamEff - __state.EffectiveResistance);
                double realResidual = EwPhysicsMath.ComputeEffectiveEccmResidual(
                    legacyJamEff,
                    (float)__state.EffectiveResistance,
                    ecmMeta.Profile.Architecture);
                eccmSyncMult = realResidual / egLinearNum;
            }

            double baseMult = bandFactor * combinedMult * erpScale * eccmSyncMult;

            int idx = list.Count - 1;
            double scaledBoresight = 0.0;
            if (_scaleNoiseEmitterAt != null)
            {
                scaledBoresight = _scaleNoiseEmitterAt(list, idx, baseMult);
            }
            else if (_boresightNoiseField != null)
            {
                object boxed = list[idx];
                if (boxed != null)
                {
                    double raw = (double)_boresightNoiseField.GetValue(boxed);
                    scaledBoresight = raw * baseMult;
                    if (Math.Abs(baseMult - 1.0f) >= 0.001f)
                    {
                        _boresightNoiseField.SetValue(boxed, scaledBoresight);
                        list[idx] = boxed;
                    }
                }
            }

            if (EwConfig.EnableEscortCoverBubbles &&
                _addVirtualEscortEmitter != null &&
                scaledBoresight > 0.0 &&
                queryTarget != null &&
                jamHost != null &&
                queryTarget != jamHost &&
                queryTarget._taskforce == jamHost._taskforce &&
                EwMultiPodAndSurgeManager.IsDomainCompatibleForEscort(jamHost, queryTarget) &&
                EwMultiPodAndSurgeManager.TryGetEscortBubbleInfo(sensor, out float coverNm))
            {
                float distNm = Vector3.Distance(queryTarget.transform.position, sensor.SensorPosition) / EscortAndSurgeMath.UnityPerNmi;
                if (distNm < Math.Min(coverNm, EscortAndSurgeMath.TightFormationRadiusNm))
                {
                    float tightCoupling = EscortAndSurgeMath.ComputeTightFormationCoupling(distNm);
                    if (tightCoupling > 0.001f)
                    {
                        _addVirtualEscortEmitter(list, queryTarget.transform.position, scaledBoresight * (0.55 * tightCoupling));
                    }
                }
            }
        }

        private static double GetMaxRadarTierResistance(ObjectBase receiver, Globals.Frequency frequency)
        {
            double maxJr = 0.0;

            var search = receiver._obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    var r = search[i];
                    if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || r._radar?._rp == null)
                        continue;
                    if (r._radar._rp._frequency != frequency)
                        continue;

                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, false);
                    if (meta != null && meta.Profile.BaseJamResistance > maxJr)
                        maxJr = meta.Profile.BaseJamResistance;
                }
            }

            var targeting = receiver._obp._targetingRadarSystems;
            if (targeting != null)
            {
                for (int i = 0; i < targeting.Count; i++)
                {
                    var r = targeting[i];
                    if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || r._radar?._rp == null)
                        continue;
                    if (r._radar._rp._frequency != frequency)
                        continue;

                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, true);
                    if (meta != null && meta.Profile.BaseJamResistance > maxJr)
                        maxJr = meta.Profile.BaseJamResistance;
                }
            }

            return maxJr;
        }

        private static void RadioPathPostfix(object s, ref bool __result)
        {
            if (!__result || !EwConfig.EnableMod || !EwConfig.EnableDatalinkJamming || !EwConfig.EnableEgBridge || !IsEgRuntimeActive)
                return;
            if (s == null || _getStateMissile == null)
                return;

            Missile missile = _getStateMissile(s);
            if (missile == null || missile.IsDestroyed)
                return;

            if (EwDatalinkManager.IsMissileUplinkJammed(missile))
                __result = false;
        }
    }
}
