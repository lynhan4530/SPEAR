#nullable disable
using System;
using System.Reflection;
using System.Reflection.Emit;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Zero-dependency, zero-allocation reflection bridge into ExtendedGuidance.Runtime.CaptureIR.
    /// Synchronizes in-flight EG IR/IIR echo MaxRange (lossReason |= LossReason.Range) with
    /// SP_DynamicIR's calibrated air-target seeker lock-on range without mutating Echo.IRIntensity,
    /// keeping ExtendedGuidance flare decoy brightness ratios 100% authentic.
    /// </summary>
    internal static class EgIrSeekerBridge
    {
        internal const int SunEchoId = -999999;

        private delegate void SyncSampleDelegate(object state, object sample);
        private delegate Missile GetStateMissileDelegate(object state);
        private delegate void InjectSunEchoDelegate(object sample, double dirX, double dirY, double dirZ);

        private static Harmony _harmony;
        private static bool _assemblyHookInstalled;
        private static bool _boundAndPatched;
        private static bool _loggedError;
        private static SyncSampleDelegate _syncSample;
        private static GetStateMissileDelegate _getStateMissile;
        private static InjectSunEchoDelegate _injectSunEcho;
        private static FieldInfo _eventObjectIdField;

        internal static bool IsActive => _boundAndPatched;

        internal static void Initialize(Harmony harmony)
        {
            _harmony = harmony;
            if (!_assemblyHookInstalled)
            {
                _assemblyHookInstalled = true;
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
            TryBindAndPatch();
        }

        internal static void Detach()
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            _assemblyHookInstalled = false;
            _boundAndPatched = false;
            _harmony = null;
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            if (_boundAndPatched)
                return;

            try
            {
                string asmName = args?.LoadedAssembly?.GetName()?.Name;
                if (string.Equals(asmName, "ExtendedGuidance", StringComparison.OrdinalIgnoreCase))
                {
                    TryBindAndPatch();
                }
            }
            catch
            {
                // Ignore assembly inspection issues during background loads.
            }
        }

        internal static bool TryBindAndPatch()
        {
            if (_boundAndPatched || _harmony == null)
                return _boundAndPatched;

            try
            {
                Type runtimeType = AccessTools.TypeByName("ExtendedGuidance.Runtime");
                if (runtimeType == null)
                    return false;

                MethodInfo captureIr = AccessTools.Method(runtimeType, "CaptureIR");
                Type stateType = AccessTools.TypeByName("ExtendedGuidance.State");
                Type sampleType = AccessTools.TypeByName("ExtendedGuidance.Sample");
                Type echoType = AccessTools.TypeByName("ExtendedGuidance.Echo");

                if (captureIr == null || stateType == null || sampleType == null || echoType == null || !echoType.IsValueType)
                    return false;

                FieldInfo stateMissile = stateType.GetField("Missile", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo stateIntended = stateType.GetField("Intended", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo sampleEchoes = sampleType.GetField("Echoes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo echoId = echoType.GetField("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo echoMaxRange = echoType.GetField("MaxRange", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo echoDecoy = echoType.GetField("Decoy", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                if (stateMissile == null || stateIntended == null || sampleEchoes == null
                    || echoId == null || echoMaxRange == null || echoDecoy == null)
                {
                    return false;
                }

                MethodInfo computeMethod = typeof(EgIrSeekerBridge).GetMethod(
                    nameof(ComputeEchoMaxRangeMeters),
                    BindingFlags.Static | BindingFlags.NonPublic);
                if (computeMethod == null)
                    return false;

                _syncSample = BuildSyncDelegate(
                    stateType,
                    sampleType,
                    echoType,
                    stateMissile,
                    stateIntended,
                    sampleEchoes,
                    echoId,
                    echoMaxRange,
                    echoDecoy,
                    computeMethod);

                MethodInfo postfix = typeof(EgIrSeekerBridge).GetMethod(
                    nameof(CaptureIR_Postfix),
                    BindingFlags.Static | BindingFlags.NonPublic);

                _harmony.Patch(captureIr, postfix: new HarmonyMethod(postfix));

                try
                {
                    _getStateMissile = BuildGetStateMissileDelegate(stateType, stateMissile);
                    _injectSunEcho = BuildInjectSunEchoDelegate(sampleType, echoType, echoId, echoMaxRange, echoDecoy);

                    MethodInfo emitMethod = AccessTools.Method(runtimeType, "Emit");
                    Type guidanceEventType = AccessTools.TypeByName("ExtendedGuidance.GuidanceEvent");
                    if (emitMethod != null && guidanceEventType != null)
                    {
                        _eventObjectIdField = guidanceEventType.GetField("ObjectId", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        if (_eventObjectIdField != null)
                        {
                            MethodInfo emitPrefix = typeof(EgIrSeekerBridge).GetMethod(
                                nameof(Emit_Prefix),
                                BindingFlags.Static | BindingFlags.NonPublic);
                            _harmony.Patch(emitMethod, prefix: new HarmonyMethod(emitPrefix));
                        }
                    }
                }
                catch (Exception sunEx)
                {
                    DynamicIrPlugin.Log?.LogWarning($"[DynamicIR] Optional EG sun-spoof echo sync unavailable: {sunEx.Message}");
                }

                _boundAndPatched = true;
                DynamicIrPlugin.Log?.LogInfo("[DynamicIR] Bound ExtendedGuidance.Runtime.CaptureIR seeker sync bridge.");
                return true;
            }
            catch (Exception ex)
            {
                DynamicIrPlugin.Log?.LogWarning($"[DynamicIR] Could not bind ExtendedGuidance.CaptureIR bridge (pre-launch gate still active): {ex.Message}");
                return false;
            }
        }

        private static SyncSampleDelegate BuildSyncDelegate(
            Type stateType,
            Type sampleType,
            Type echoType,
            FieldInfo stateMissile,
            FieldInfo stateIntended,
            FieldInfo sampleEchoes,
            FieldInfo echoId,
            FieldInfo echoMaxRange,
            FieldInfo echoDecoy,
            MethodInfo computeMethod)
        {
            Type echoArrayType = sampleEchoes.FieldType;
            var dm = new DynamicMethod(
                "DynamicIr_SyncEgIrSample",
                typeof(void),
                new[] { typeof(object), typeof(object) },
                typeof(EgIrSeekerBridge).Module,
                skipVisibility: true);

            ILGenerator il = dm.GetILGenerator();

            LocalBuilder missileLocal = il.DeclareLocal(typeof(Missile));
            LocalBuilder intendedLocal = il.DeclareLocal(typeof(ObjectBase));
            LocalBuilder echoesLocal = il.DeclareLocal(echoArrayType);
            LocalBuilder indexLocal = il.DeclareLocal(typeof(int));
            LocalBuilder updatedLocal = il.DeclareLocal(typeof(double));

            Label returnLabel = il.DefineLabel();
            Label loopCheckLabel = il.DefineLabel();
            Label loopBodyLabel = il.DefineLabel();

            // missile = ((State)state).Missile; intended = ((State)state).Intended;
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, stateType);
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldfld, stateMissile);
            il.Emit(OpCodes.Stloc, missileLocal);
            il.Emit(OpCodes.Ldfld, stateIntended);
            il.Emit(OpCodes.Stloc, intendedLocal);

            // echoes = ((Sample)sample).Echoes; if (echoes == null) return;
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Castclass, sampleType);
            il.Emit(OpCodes.Ldfld, sampleEchoes);
            il.Emit(OpCodes.Stloc, echoesLocal);
            il.Emit(OpCodes.Ldloc, echoesLocal);
            il.Emit(OpCodes.Brfalse, returnLabel);

            // index = 0; goto loopCheck;
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Stloc, indexLocal);
            il.Emit(OpCodes.Br, loopCheckLabel);

            // loopBody:
            il.MarkLabel(loopBodyLabel);

            // updated = ComputeEchoMaxRangeMeters(missile, intended, echoes[i].Id, echoes[i].Decoy, echoes[i].MaxRange);
            il.Emit(OpCodes.Ldloc, missileLocal);
            il.Emit(OpCodes.Ldloc, intendedLocal);

            il.Emit(OpCodes.Ldloc, echoesLocal);
            il.Emit(OpCodes.Ldloc, indexLocal);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldfld, echoId);

            il.Emit(OpCodes.Ldloc, echoesLocal);
            il.Emit(OpCodes.Ldloc, indexLocal);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldfld, echoDecoy);

            il.Emit(OpCodes.Ldloc, echoesLocal);
            il.Emit(OpCodes.Ldloc, indexLocal);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldfld, echoMaxRange);

            il.Emit(OpCodes.Call, computeMethod);
            il.Emit(OpCodes.Stloc, updatedLocal);

            // echoes[i].MaxRange = updated;
            il.Emit(OpCodes.Ldloc, echoesLocal);
            il.Emit(OpCodes.Ldloc, indexLocal);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldloc, updatedLocal);
            il.Emit(OpCodes.Stfld, echoMaxRange);

            // index++;
            il.Emit(OpCodes.Ldloc, indexLocal);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Stloc, indexLocal);

            // loopCheck: if (index < echoes.Length) goto loopBody;
            il.MarkLabel(loopCheckLabel);
            il.Emit(OpCodes.Ldloc, indexLocal);
            il.Emit(OpCodes.Ldloc, echoesLocal);
            il.Emit(OpCodes.Ldlen);
            il.Emit(OpCodes.Conv_I4);
            il.Emit(OpCodes.Blt, loopBodyLabel);

            il.MarkLabel(returnLabel);
            il.Emit(OpCodes.Ret);

            return (SyncSampleDelegate)dm.CreateDelegate(typeof(SyncSampleDelegate));
        }

        private static GetStateMissileDelegate BuildGetStateMissileDelegate(Type stateType, FieldInfo stateMissile)
        {
            var dm = new DynamicMethod(
                "DynamicIr_GetEgStateMissile",
                typeof(Missile),
                new[] { typeof(object) },
                typeof(EgIrSeekerBridge).Module,
                skipVisibility: true);

            ILGenerator il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, stateType);
            il.Emit(OpCodes.Ldfld, stateMissile);
            il.Emit(OpCodes.Ret);
            return (GetStateMissileDelegate)dm.CreateDelegate(typeof(GetStateMissileDelegate));
        }

        private static InjectSunEchoDelegate BuildInjectSunEchoDelegate(
            Type sampleType,
            Type echoType,
            FieldInfo echoId,
            FieldInfo echoMaxRange,
            FieldInfo echoDecoy)
        {
            Type vType = AccessTools.TypeByName("ExtendedGuidance.V");
            if (vType == null)
                return null;

            ConstructorInfo vCtor = vType.GetConstructor(new[] { typeof(double), typeof(double), typeof(double) });
            FieldInfo vX = vType.GetField("X", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo vY = vType.GetField("Y", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo vZ = vType.GetField("Z", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo sampleReceiver = sampleType.GetField("Receiver", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo sampleEchoes = sampleType.GetField("Echoes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoPosition = echoType.GetField("Position", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoForward = echoType.GetField("Forward", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoIrIntensity = echoType.GetField("IRIntensity", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoIrSize = echoType.GetField("IRSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoIrBackground = echoType.GetField("IRBackground", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoRearAspect = echoType.GetField("RearAspectAllowed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            FieldInfo echoVisible = echoType.GetField("Visible", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (vCtor == null || vX == null || vY == null || vZ == null
                || sampleReceiver == null || sampleEchoes == null
                || echoPosition == null || echoForward == null
                || echoIrIntensity == null || echoIrSize == null || echoIrBackground == null
                || echoRearAspect == null || echoVisible == null)
            {
                return null;
            }

            var dm = new DynamicMethod(
                "DynamicIr_InjectEgSunEcho",
                typeof(void),
                new[] { typeof(object), typeof(double), typeof(double), typeof(double) },
                typeof(EgIrSeekerBridge).Module,
                skipVisibility: true);

            ILGenerator il = dm.GetILGenerator();
            LocalBuilder sampleLocal = il.DeclareLocal(sampleType);
            LocalBuilder receiverLocal = il.DeclareLocal(vType);
            LocalBuilder arrLocal = il.DeclareLocal(sampleEchoes.FieldType);

            // sampleLocal = (Sample)sample;
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, sampleType);
            il.Emit(OpCodes.Stloc, sampleLocal);

            // receiverLocal = sampleLocal.Receiver;
            il.Emit(OpCodes.Ldloc, sampleLocal);
            il.Emit(OpCodes.Ldfld, sampleReceiver);
            il.Emit(OpCodes.Stloc, receiverLocal);

            // arrLocal = new Echo[1];
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Newarr, echoType);
            il.Emit(OpCodes.Stloc, arrLocal);

            // arrLocal[0].Id = SunEchoId;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_I4, SunEchoId);
            il.Emit(OpCodes.Stfld, echoId);

            // arrLocal[0].Position = new V(receiver.X + dirX * 50000.0, receiver.Y + dirY * 50000.0, receiver.Z + dirZ * 50000.0);
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldloca, receiverLocal);
            il.Emit(OpCodes.Ldfld, vX);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldc_R8, 50000.0);
            il.Emit(OpCodes.Mul);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ldloca, receiverLocal);
            il.Emit(OpCodes.Ldfld, vY);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldc_R8, 50000.0);
            il.Emit(OpCodes.Mul);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Ldloca, receiverLocal);
            il.Emit(OpCodes.Ldfld, vZ);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Ldc_R8, 50000.0);
            il.Emit(OpCodes.Mul);
            il.Emit(OpCodes.Add);
            il.Emit(OpCodes.Newobj, vCtor);
            il.Emit(OpCodes.Stfld, echoPosition);

            // arrLocal[0].Forward = new V(-dirX, -dirY, -dirZ);
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Neg);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Neg);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Neg);
            il.Emit(OpCodes.Newobj, vCtor);
            il.Emit(OpCodes.Stfld, echoForward);

            // arrLocal[0].MaxRange = 100000.0;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_R8, 100000.0);
            il.Emit(OpCodes.Stfld, echoMaxRange);

            // arrLocal[0].IRIntensity = 1000000.0;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_R8, 1000000.0);
            il.Emit(OpCodes.Stfld, echoIrIntensity);

            // arrLocal[0].IRSize = 460.0;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_R8, 460.0);
            il.Emit(OpCodes.Stfld, echoIrSize);

            // arrLocal[0].IRBackground = 0.0;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_R8, 0.0);
            il.Emit(OpCodes.Stfld, echoIrBackground);

            // arrLocal[0].Visible = true;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stfld, echoVisible);

            // arrLocal[0].Decoy = true;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stfld, echoDecoy);

            // arrLocal[0].RearAspectAllowed = true;
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, echoType);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Stfld, echoRearAspect);

            // sampleLocal.Echoes = arrLocal;
            il.Emit(OpCodes.Ldloc, sampleLocal);
            il.Emit(OpCodes.Ldloc, arrLocal);
            il.Emit(OpCodes.Stfld, sampleEchoes);
            il.Emit(OpCodes.Ret);

            return (InjectSunEchoDelegate)dm.CreateDelegate(typeof(InjectSunEchoDelegate));
        }

        private static bool Emit_Prefix(object ev)
        {
            if (ev != null && _eventObjectIdField != null)
            {
                try
                {
                    if ((int)_eventObjectIdField.GetValue(ev) == SunEchoId)
                        return false;
                }
                catch
                {
                    // Ignore reflection inspection failures.
                }
            }

            return true;
        }

        private static void CaptureIR_Postfix(object state, object __result)
        {
            if (!DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableSeekerSynergy)
                return;

            if (state == null || __result == null || _syncSample == null)
                return;

            try
            {
                if (_getStateMissile != null && _injectSunEcho != null)
                {
                    Missile missile = _getStateMissile(state);
                    if (missile != null && SPEAR.Seeker.Patches.IrSunAndDircmPatch.TryGetActiveSunChaseDirection(missile, out UnityEngine.Vector3 dirToSun))
                    {
                        _injectSunEcho(__result, dirToSun.x, dirToSun.y, dirToSun.z);
                        return;
                    }
                }

                _syncSample(state, __result);
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    DynamicIrPlugin.Log?.LogWarning($"[DynamicIR] EG CaptureIR sync warning: {ex.Message}");
                }
            }
        }

        private static double ComputeEchoMaxRangeMeters(
            Missile missile,
            ObjectBase intended,
            int echoId,
            bool isDecoy,
            double currentMaxRangeMeters)
        {
            if (isDecoy || missile == null || missile._ap == null)
                return currentMaxRangeMeters;

            AmmunitionParameters ap = missile._ap;
            if (ap._type != Ammunition.Type.Missile || ap._seekerPassiveRange <= 0f || ap._maxLaunchRangeInMiles > 80f)
                return currentMaxRangeMeters;

            ObjectBase target = ResolveObjectById(intended, echoId);
            if (target == null || !target.isAirTarget() || !ThermalProfileCatalog.IsCoveredTarget(target))
                return currentMaxRangeMeters;

            float calibratedUnity = SPEAR.Seeker.Patches.IrSeekerPropagationPatch.ComputeCalibratedAirSeekerRangeUnity(
                ap,
                missile.transform.position,
                target);

            return (double)calibratedUnity * ThermalPhysicsMath.UnityToMeters;
        }

        private static ObjectBase ResolveObjectById(ObjectBase intended, int echoId)
        {
            if (intended != null && intended.UniqueID == echoId)
                return intended;

            var mgr = Singleton<ObjectsManager>.Instance;
            if (mgr == null || mgr._listOfAllObjects == null)
                return null;

            var list = mgr._listOfAllObjects;
            for (int i = 0; i < list.Count; i++)
            {
                ObjectBase candidate = list[i];
                if (candidate != null && candidate.UniqueID == echoId)
                    return candidate;
            }

            return null;
        }
    }
}
