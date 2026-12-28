#nullable disable
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Fixes vanilla ECM bugs:
    /// 1. ECM.stopJammmingTarget operator-precedence bug (!_parentECMSystem._associatedTarget == (bool)target).
    /// 2. SensorSystemECM.OnUpdate / OnFixedUpdate reading the enemy's PlottingTable instead of own _baseObject._taskforce.
    /// (ECM.SelfScreenNoisePower is already owned by SPEAR.EW SelfScreenEmconPatch.)
    /// </summary>
    [HarmonyPatch]
    internal static class EcmBugfixPatch
    {
        private static readonly MethodInfo MethodGetMapVehicle =
            AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.GetMapVehicle), new[] { typeof(Taskforce) });
        private static readonly FieldInfo FieldAssociatedTarget =
            AccessTools.Field(typeof(SensorSystemECM), nameof(SensorSystemECM._associatedTarget));
        private static readonly FieldInfo FieldBaseObject =
            AccessTools.Field(typeof(BaseSystem), nameof(BaseSystem._baseObject));
        private static readonly MethodInfo MethodGetTaskforce =
            AccessTools.PropertyGetter(typeof(ObjectBase), nameof(ObjectBase._taskforce));

        [HarmonyPatch(typeof(ECM), nameof(ECM.stopJammmingTarget))]
        [HarmonyPrefix]
        private static bool StopJammingTargetPrefix(ECM __instance, ObjectBase target)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            SensorSystemECM parent = __instance._parentECMSystem;
            if (parent != null && target != null && parent._associatedTarget == target)
            {
                target._ECMSystemsTryingToJamMe?.Remove(parent);
                parent._associatedTarget = null;
            }

            return false;
        }

        [HarmonyPatch(typeof(SensorSystemECM), nameof(SensorSystemECM.OnUpdate))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> SensorSystemEcmOnUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceEnemyTaskforceLookup(instructions, "SensorSystemECM.OnUpdate");
        }

        [HarmonyPatch(typeof(SensorSystemECM), nameof(SensorSystemECM.OnFixedUpdate))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> SensorSystemEcmOnFixedUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceEnemyTaskforceLookup(instructions, "SensorSystemECM.OnFixedUpdate");
        }

        private static IEnumerable<CodeInstruction> ReplaceEnemyTaskforceLookup(IEnumerable<CodeInstruction> instructions, string label)
        {
            var codes = new List<CodeInstruction>(instructions);
            int patched = 0;

            for (int i = 3; i < codes.Count; i++)
            {
                if (codes[i].Calls(MethodGetMapVehicle) &&
                    MethodGetTaskforce != null && codes[i - 1].Calls(MethodGetTaskforce) &&
                    FieldAssociatedTarget != null && codes[i - 2].LoadsField(FieldAssociatedTarget) &&
                    FieldBaseObject != null)
                {
                    codes[i - 2].operand = FieldBaseObject;
                    patched++;
                }
            }

            if (patched == 0)
                AiPlugin.Log?.LogWarning($"[AI] {label} enemy-taskforce plotting lookup anchor not found; fix skipped.");

            return codes;
        }
    }
}
