using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using static SPEAR.Guns.CheckedBody;
using static System.Reflection.Emit.OpCodes;

namespace SPEAR.Guns
{
    [HarmonyPatch(typeof(WeaponSystemCIWS), "FireAtTarget")]
    internal static class AimPermission
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            int aligned = Site(body, Stfld, "_isAligned", 2, 1);
            int firing = Site(body, Ldfld, "_isFiring", 3, 2);
            Require(firing == aligned + 4 && body[aligned - 1].opcode == Ldc_I4_1 &&
                body[firing - 2].opcode == Brfalse && body[firing + 1].opcode == Brtrue &&
                Destination(body, (Label)body[firing - 2].operand) == Destination(body, (Label)body[firing + 1].operand));
            int reset = Site(body, Stfld, "_fireCycleStartTime") - 2;
            Require(reset > firing && body[reset - 1].opcode == Blt_Un && body[reset].opcode == Ldarg_0 &&
                body[Destination(body, (Label)body[reset - 1].operand)].opcode == Ret);
            // Request shared directors only after prep-margin, acquisition, and firing-arc checks pass
            // (immediately before the reactionReadyTime branch and first alignToTarget / BeginEngagement).
            int reaction = Site(body, Ldfld, "_reactionReadyTime") - 2;
            Require(reaction > 0 && reaction < aligned && body[reaction].opcode == Call &&
                body[reaction].operand is MethodInfo rmi && rmi.Name == "get_missionElapsedTime");
            Before(body, reset, new(Ldarg_0), Hook(nameof(CiwsMountState.CanResetRanging)),
                new(Brfalse, body[reset - 1].operand));
            body[firing].opcode = Call;
            body[firing].operand = Hook(nameof(CiwsMountState.Aligned)).operand;
            Before(body, reaction, new(Ldarg_0),
                new(Call, AccessTools.Method(typeof(DirectorCoordinator), nameof(DirectorCoordinator.BeforeCiwsFireAtTarget))));
            return body;
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.UpdateAmmoCount))]
    internal static class OnboardTotal
    {
        // Only the reconstruction reads capacity as additional ammunition. Keep native refill data intact.
        internal static int Contribution(WeaponSystem weapon) =>
            weapon is WeaponSystemCIWS gun && CiwsMountState.Find(gun) is { Onboard: true } state &&
            gun._loadedAmmunitionCount.ContainsKey(state.Ammo) ? 0 : weapon._vwp._internalAmmoCount;

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            int count = Site(body, Ldfld, "_internalAmmoCount");
            Require(body[count - 1].LoadsField(AccessTools.Field(typeof(WeaponSystem), "_vwp")) &&
                Labels(body[count]).Count == 0 && body[count].blocks.Count == 0);
            body[count - 1].opcode = Call;
            body[count - 1].operand = AccessTools.Method(typeof(OnboardTotal), nameof(Contribution));
            body.RemoveAt(count);
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.OnFixedUpdate))]
    internal static class FiringLoop
    {
        private static void Postfix(WeaponSystemCIWS __instance)
        {
            CiwsMountState.Settle(__instance);
            DirectorCoordinator.AfterCiwsUpdate(__instance);
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
            MethodBase original, ILGenerator generator)
        {
            var b = Read(original, instructions);
            int start = Site(b, Call, "OnFixedUpdate") + 1;
            int damaged = Site(b, Call, "EndEngageTask") + 1;
            int select = Site(b, Call, "ProcessEngageTask") - 3;
            int fire = Site(b, Call, "ResolveFireTick", 2, 0);
            int test = fire - 4;
            int timer = Site(b, Ldfld, "_decreaseRoundsTimer") - 2;
            int duration = Site(b, Ldfld, "_fireStartTime") - 2;
            int shortBurst = Site(b, Ldfld, "_burstTime", 2, 1) - 2;
            int stop = Site(b, Call, "RecordCiwsRoundsFired", 2, 1) + 1;
            int arrival = Site(b, Call, "ResolveFireTick", 2, 1);
            int continuation = Site(b, Stfld, "_cycleRoundsFired", 2, 0) + 1;
            int cycle = Site(b, Stfld, "_cycleRoundsFired", 2, 1);
            Require(b[continuation].Calls(AccessTools.PropertyGetter(typeof(GameTime), "missionElapsedTime")) &&
                b[continuation + 2].LoadsField(AccessTools.Field(typeof(WeaponSystemCIWS), "_overkillUntil")) &&
                Site(b, Call, "FireQuotaSpent") == continuation + 5);
            int debit = Site(b, Call, "decreaseLoadedAmmoCount", 2, 0);
            int second = Site(b, Call, "decreaseLoadedAmmoCount", 2, 1);
            int report = Site(b, Call, "RecordCiwsRoundsFired", 2, 0);
            Require(start == 2 && b[damaged].opcode == Ret && damaged < select &&
                b[select].LoadsField(AccessTools.Field(typeof(WeaponSystem), "_executingEngageTask")) &&
                b[select - 1].opcode == Ldarg_0 && b[test].LoadsField(AccessTools.Field(typeof(WeaponSystemCIWS), "_isFiring")) &&
                b[test + 1].opcode == Brfalse && b[fire - 1].opcode == Ldc_I4_0 && b[arrival - 1].opcode == Ldc_I4_1 &&
                Destination(b, (Label)b[test + 1].operand) == stop + 3 &&
                b[stop + 1].Calls(AccessTools.Method(typeof(WeaponSystemCIWS), "StopFire")) &&
                fire < timer && timer < debit && debit < report && report < continuation && continuation < cycle && cycle < duration &&
                duration < shortBurst && shortBurst < second && second < stop && stop < arrival);
            for (int i = test; i <= arrival; i++) Require(b[i].blocks.Count == 0);

            // Descending edits keep the verified anchors stable. Ownership is local to this call,
            // even when an interception clears the target and stops fire inside ResolveFireTick.
            var owned = generator.DeclareLocal(typeof(bool));
            Label Mark(int index)
            {
                Label label = generator.DefineLabel();
                Labels(b[index]).Add(label);
                return label;
            }
            // Replace the three ClearGuiding calls (rest, empty, reload) in descending order
            // relative to every anchor they precede or follow so indices remain exact.
            int clearReload = Site(b, Callvirt, "ClearGuiding", 3, 2);
            int clearEmpty = Site(b, Callvirt, "ClearGuiding", 3, 1);
            int clearRest = Site(b, Callvirt, "ClearGuiding", 3, 0);
            Require(damaged < clearRest && clearRest < select && arrival < clearEmpty && clearEmpty < clearReload);
            var releaseMethod = AccessTools.Method(typeof(DirectorCoordinator), nameof(DirectorCoordinator.ReleaseDirector));
            foreach (int idx in new[] { clearReload, clearEmpty })
            {
                Require(b[idx].blocks.Count == 0);
                b[idx].opcode = Call;
                b[idx].operand = releaseMethod;
                b.Insert(idx, new CodeInstruction(Ldarg_0));
            }
            var tail = Mark(arrival + 1);
            Before(b, arrival - 2, new(Ldarg_0), Hook(nameof(CiwsMountState.AllowArrival)), new(Brfalse, tail));
            var stopLabel = Mark(stop);
            Before(b, shortBurst, new(Ldloc, owned), new(Brtrue, stopLabel));
            var timeLabel = Mark(duration);
            Label vanilla = generator.DefineLabel();
            // The ledger already advanced the cycle. Keep native overkill timeout and quota cleanup.
            var timerStart = b[timer];
            Before(b, timer, new(Ldloc, owned), new(Brfalse, vanilla), new(Ldarg_0),
                new(Ldfld, AccessTools.Field(typeof(WeaponSystemCIWS), "_overkillActive")),
                new(Brtrue, Mark(continuation)), new(Ldarg_0), Hook(nameof(CiwsMountState.Finish)), new(Br, timeLabel));
            Labels(timerStart).Add(vanilla);
            b[test].opcode = Ldloca;
            b[test].operand = owned;
            b.Insert(test + 1, Hook(nameof(CiwsMountState.Admit)));
            var decision = Mark(test - 1);
            Before(b, select - 1, new(Ldarg_0), Hook(nameof(CiwsMountState.CanProcess)), new(Brfalse, decision));
            Require(b[clearRest].blocks.Count == 0);
            b[clearRest].opcode = Call;
            b[clearRest].operand = releaseMethod;
            b.Insert(clearRest, new CodeInstruction(Ldarg_0));
            Before(b, damaged, new(Ldarg_0), Hook(nameof(CiwsMountState.AfterDamage)));
            var proceed = generator.DefineLabel();
            Before(b, start, new(Ldarg_0), Hook(nameof(CiwsMountState.Begin)), new(Brtrue, proceed), new(Ret));
            Labels(b[start + 4]).Add(proceed);
            return b;
        }
    }
}
