#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UniRx;
using Unity.Collections;
using Unity.Entities;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch(typeof(ESM), nameof(ESM.createPassiveESMContacts))]
    internal static class EsmInterceptPatch
    {
        internal const string UnknownRelaySignal = "DynamicEwUnknownRelay";
        internal const string ClassifiedRelaySignal = "DynamicEwClassifiedRelay";
        internal const string UnknownSignal = "DynamicEwUnknownJammer";
        internal const string ClassifiedSignal = "DynamicEwClassifiedJammer";

        private static readonly List<SensorSystemECM> NoAutoIdentification = new List<SensorSystemECM>(0);

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var incoming = typeof(ObjectBase).GetField(nameof(ObjectBase._ECMSystemsTryingToJamMe));
            var subscribers = typeof(ESM).GetField("_subscribersImpl", BindingFlags.Instance | BindingFlags.NonPublic);
            var raw = typeof(ESM).GetField("_rawESMReadings", BindingFlags.Instance | BindingFlags.NonPublic);
            var detections = typeof(SensorSystem).GetField(nameof(SensorSystemESM._detectedObjects));
            var emitterData = typeof(SensorSystem).GetField(nameof(SensorSystem._dataEntity));
            var identify = typeof(SensorUtils).GetMethod(nameof(SensorUtils.CheckClassificationOrIdentification));
            var publish = typeof(Subject<Entity>).GetMethod(nameof(Subject<Entity>.OnNext));
            var observe = typeof(EwPassiveIntercepts).GetMethod(nameof(EwPassiveIntercepts.ObserveScan),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (subscribers?.FieldType != typeof(Subject<Entity>) || incoming == null || raw == null || detections == null || emitterData == null ||
                identify == null || publish == null || observe == null)
                throw new InvalidOperationException("Passive ESM scan members changed.");

            int incomingSites = 0;
            int scanSites = 0;
            int signatureSites = 0;
            int identifySites = 0;
            int publishSites = 0;
            for (int i = 0; i < code.Count; i++)
            {
                CodeInstruction instruction = code[i];
                if (Equals(instruction.operand, incoming))
                {
                    incomingSites++;
                    WithReceiver(code, ref i, incomingSites == 2 ? nameof(SkipForcedIdentification) : nameof(ObservableJammers));
                }
                else if (Equals(instruction.operand, detections) && i + 1 < code.Count &&
                         code[i + 1].operand is MethodInfo clear && clear.Name == "Clear")
                {
                    scanSites++;
                    code.InsertRange(i + 2, new[]
                    {
                        new CodeInstruction(OpCodes.Ldarg_0),
                        new CodeInstruction(OpCodes.Ldarg_1),
                        new CodeInstruction(OpCodes.Ldarg_0),
                        new CodeInstruction(OpCodes.Ldfld, raw),
                        new CodeInstruction(OpCodes.Ldarg_0),
                        new CodeInstruction(OpCodes.Ldfld, subscribers),
                        new CodeInstruction(OpCodes.Call, observe)
                    });
                }
                else if (instruction.operand is MethodInfo signature &&
                         signature.DeclaringType == typeof(ClassInfoUtils) && signature.Name == nameof(ClassInfoUtils.SetBit))
                {
                    signatureSites++;
                    // Both native SetBit sites read the signature from the emitting sensor's data entity.
                    int fieldLoad = code.FindLastIndex(i - 1, Math.Min(i, 8), candidate => Equals(candidate.operand, emitterData));
                    if (fieldLoad < 1 || !IsLocalLoad(code[fieldLoad - 1].opcode))
                        throw new InvalidOperationException("Passive ESM signature source layout changed.");
                    instruction.opcode = code[fieldLoad - 1].opcode;
                    instruction.operand = code[fieldLoad - 1].operand;
                    code.Insert(++i, new CodeInstruction(OpCodes.Ldarg_0));
                    code.Insert(++i, NewCall(nameof(SetObservedSignature)));
                }
                else if (Equals(instruction.operand, identify) && ++identifySites == 2)
                {
                    WithReceiver(code, ref i, nameof(SkipFallbackIdentification));
                }
                else if (Equals(instruction.operand, publish))
                {
                    publishSites++;
                    instruction.opcode = OpCodes.Ldarg_0;
                    instruction.operand = null;
                    code.Insert(++i, NewCall(nameof(PublishBearing)));
                }
            }

            if (incomingSites != 3 || scanSites != 1 || signatureSites != 2 || identifySites != 2 || publishSites != 2)
                throw new InvalidOperationException("Passive ESM scan layout changed. The intercept patch was skipped.");
            return code;
        }

        private static bool IsLocalLoad(OpCode opcode)
        {
            return opcode == OpCodes.Ldloc || opcode == OpCodes.Ldloc_S || opcode == OpCodes.Ldloc_0 ||
                opcode == OpCodes.Ldloc_1 || opcode == OpCodes.Ldloc_2 || opcode == OpCodes.Ldloc_3;
        }

        private static void WithReceiver(List<CodeInstruction> code, ref int index, string name)
        {
            // Keep branch labels on the first instruction of the replacement.
            code[index].opcode = OpCodes.Ldarg_0;
            code[index].operand = null;
            code.Insert(++index, NewCall(name));
        }

        private static CodeInstruction NewCall(string name) => new CodeInstruction(OpCodes.Call, Helper(name));

        private static MethodInfo Helper(string name) => typeof(EsmInterceptPatch).GetMethod(name,
            BindingFlags.Static | BindingFlags.NonPublic);

        private static List<SensorSystemECM> ObservableJammers(ObjectBase observer, ESM esm)
        {
            if (!Handles(esm)) return observer._ECMSystemsTryingToJamMe;
            return EwPassiveIntercepts.IncomingFor(esm) ?? NoAutoIdentification;
        }

        private static List<SensorSystemECM> SkipForcedIdentification(ObjectBase observer, ESM esm)
        {
            return Handles(esm) ? NoAutoIdentification : observer._ECMSystemsTryingToJamMe;
        }

        private static bool Handles(ESM esm) => EwConfig.EnableMod && EwPassiveIntercepts.IsPassiveReceiver(esm);

        private static bool SetObservedSignature(ref DetectedSignature signature, int id, SensorSystem emitter, ESM esm)
        {
            return (!Handles(esm) || !(emitter is SensorSystemECM || emitter is SensorSystemRadar) ||
                EwPassiveIntercepts.IsClassified(esm, emitter)) && ClassInfoUtils.SetBit(ref signature, id);
        }

        private static void SkipFallbackIdentification(Entity track, ObjectBase observer, ObjectBase target,
            bool identified, float distance, float truthDistance, bool canRevealDisguise, ESM esm)
        {
            if (!Handles(esm))
                SensorUtils.CheckClassificationOrIdentification(track, observer, target, identified, distance, truthDistance, canRevealDisguise);
        }

        private static void PublishBearing(Subject<Entity> subscribers, Entity track, ESM esm)
        {
            if (Handles(esm))
            {
                var manager = Unity.Entities.World.DefaultGameObjectInjectionWorld.EntityManager;
                var detection = manager.GetComponentData<TrackComponent>(track);
                if (EwPassiveIntercepts.TryGetCurrent(esm, detection.DetectedObject, out bool classified) &&
                    manager.HasComponent<IncomingSignalData>(track))
                {
                    var signal = manager.GetComponentData<IncomingSignalData>(track);
                    signal._contactType = classified ? ClassifiedSignal : UnknownSignal;
                    manager.SetComponentData(track, signal);
                }
            }
            subscribers.OnNext(track);
        }
    }

    [HarmonyPatch(typeof(ESM), nameof(ESM.init))]
    internal static class EsmInterceptReceiverPatch
    {
        private static void Postfix(ESM __instance) => EwPassiveIntercepts.Initialize(__instance);
    }

    [HarmonyPatch(typeof(Vehicle), "FormatSignalDescription")]
    internal static class EsmInterceptSignalLabelPatch
    {
        private static bool Prefix(IncomingSignalData data, ref string __result)
        {
            if (data._contactType.Equals((FixedString64Bytes)EsmInterceptPatch.UnknownRelaySignal))
            {
                __result = "Unknown datalink";
                return false;
            }
            if (data._contactType.Equals((FixedString64Bytes)EsmInterceptPatch.ClassifiedRelaySignal))
            {
                __result = "Datalink relay";
                return false;
            }
            if (data._contactType.Equals((FixedString64Bytes)EsmInterceptPatch.UnknownSignal))
            {
                __result = "Unknown jammer";
                return false;
            }
            if (data._contactType.Equals((FixedString64Bytes)EsmInterceptPatch.ClassifiedSignal))
            {
                __result = "Jammer classified";
                return false;
            }
            return true;
        }
    }
}
