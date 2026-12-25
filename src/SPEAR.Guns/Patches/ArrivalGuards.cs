using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using static SPEAR.Guns.CheckedBody;
using static System.Reflection.Emit.OpCodes;

namespace SPEAR.Guns
{
    [HarmonyPatch(typeof(WeaponSystemCIWS), "ResolveFireTick")]
    internal static class ArrivalGuards
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original, ILGenerator generator)
        {
            var resume = generator.DefineLabel();
            var b = Read(original, instructions);
            int cutoff = Site(b, Ldfld, "_firePauseSimTime");
            int tracked = Site(b, Stfld, "_lastResolveTime");
            int arrival = Site(b, Stfld, "_roundsObservedTarget", 2, 1) - 2;
            int quantity = Site(b, Ldfld, "_roundsObservedAtTarget") + 1;
            int expected = Site(b, Call, "ExpectedHitsForBurstHeld");
            Require(b[cutoff - 4].opcode == Ldarg_1 && b[cutoff - 3].opcode == Brfalse &&
                (b[cutoff + 2].opcode == Ldloc || b[cutoff + 2].opcode == Ldloc_S) && b[cutoff + 4].opcode == Ble_Un &&
                b[cutoff + 5].opcode == Ret && Destination(b, (Label)b[cutoff - 3].operand) == cutoff + 6 &&
                cutoff < tracked && tracked < arrival && b[arrival].opcode == Ldarg_0 &&
                b[arrival + 1].opcode == Ldloc_0 && b[quantity].opcode == Ldloc_1 &&
                quantity < expected && b[expected - 3].opcode == Ldloc_1 &&
                b[expected - 2].opcode == Ldarg_0 && b[expected - 1].LoadsField(AccessTools.Field(typeof(WeaponSystemCIWS), "_streamHeldDraw")));
            // Both observation and the single native sampler consume the same delayed quantity.
            Before(b, arrival, new(Ldarg_0), new(Ldloc_1), Hook(nameof(CiwsMountState.ArrivalAmount)),
                new(Stloc_1), new(Ldloc_1), new(Ldc_R4, 0f), new(Bgt, resume), new(Ret));
            Labels(b[arrival + 8]).Add(resume);
            Before(b, tracked + 1, new(Ldarg_0), new(Ldarg_1), new(b[cutoff + 2].opcode, b[cutoff + 2].operand),
                Hook(nameof(CiwsMountState.TrackFire)));
            // Preserve A's original track start only in this local context. The mount tracks B.
            int sigma = cutoff + 10;
            Require(b[sigma + 1].opcode == Ldflda && b[sigma + 2].opcode == Ldloc_2 &&
                b[sigma + 4].operand is FieldInfo ageField && ageField.Name == "_initialTrackAge");
            Before(b, sigma, new(b[sigma].opcode, b[sigma].operand), new(Ldflda, b[sigma + 1].operand),
                new(Ldloc_2), new(Ldfld, b[sigma + 3].operand), new(Ldfld, b[sigma + 4].operand),
                new(Ldarg_0), new(Ldloc_0), Hook(nameof(CiwsMountState.TrackAge)), new(Stfld, b[sigma + 4].operand));
            // A closing target shortens the recomputed cutoff. Keep the original outbound interval.
            Before(b, cutoff - 2, new(Ldarg_0), Hook(nameof(CiwsMountState.PendingFire)),
                new(Brtrue, b[cutoff - 3].operand));
            DetachedArrival.Apply(b, generator);
            return b;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.InterceptAirTarget))]
    internal static class InterceptCleanup
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original, ILGenerator generator)
        {
            var resume = generator.DefineLabel();
            var b = Read(original, instructions);
            int credit = Site(b, Callvirt, "notifyOfExternalDestruction");
            int end = Site(b, Call, "MarkEngagementEnded");
            Require(end == credit + 2 && b[end - 1].opcode == Ldarg_0 &&
                Site(b, Call, "StopEngage") == b.Count - 6 &&
                Site(b, Call, "BeginOverkill") == b.Count - 2 && b[b.Count - 1].opcode == Ret);
            // Credit and notification belong to A. Do not clear B's target, radar or reaction timer.
            Before(b, credit + 1, new(Ldarg_0), new(Ldarg_1), Hook(nameof(CiwsMountState.CanEndEngagement)),
                new(Brtrue, resume), new(Ret));
            Labels(b[credit + 6]).Add(resume);
            return b;
        }
    }
}
