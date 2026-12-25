using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using static SPEAR.Guns.CheckedBody;
using static System.Reflection.Emit.OpCodes;

namespace SPEAR.Guns
{
    // A second input to the existing ResolveFireTick body, only for a due older burst.
    // Never store its target, clock, fire log or observation on the live mount.
    internal static class DetachedArrival
    {
        internal static void Apply(List<CodeInstruction> b, ILGenerator generator)
        {
            var prior = generator.DeclareLocal(typeof(CiwsFlight));
            Label Mark(int index)
            {
                var label = generator.DefineLabel();
                Labels(b[index]).Add(label);
                return label;
            }

            // These sites are in the shared hit path, after the one native sampler.
            // Leave target hit totals, wreck handling and terminal credit intact.
            int flush = Site(b, Call, "FlushFireLog", 4, 3);
            int kill = Site(b, Call, "FlushFireLog", 4, 2);
            int log = Site(b, Ldfld, "_fireLogLateE") - 4;
            int end = Site(b, Stfld, "_fireLogLastMeet", 2, 1) + 1;
            int engagement = Site(b, Ldfld, "_engagementTarget");
            Require(b[flush - 3].opcode == Ldarg_0 && b[flush + 1].opcode == Ret &&
                b[kill - 7].opcode == Ldarg_0 && b[kill + 1].opcode == Ldloc_0 &&
                b[log + 1].opcode == Brfalse && b[end].opcode == Ldloc_0 &&
                b[engagement - 2].opcode == Ldloc_0 && b[engagement + 2].opcode == Brfalse);
            Before(b, flush - 3, new(Ldloc, prior), new(Brtrue, Mark(flush + 1)));
            Before(b, kill - 7, new(Ldloc, prior), new(Brtrue, Mark(kill + 1)));
            Before(b, engagement - 2, new(Ldloc, prior), new(Brtrue, b[engagement + 2].operand));
            Before(b, log, new(Ldloc, prior), new(Brtrue, Mark(end)));

            // A's stream has its own native clustering draw. Do not sample again or read B's draw.
            int held = Site(b, Call, "ExpectedHitsForBurstHeld") - 2;
            var liveDraw = generator.DefineLabel();
            var drawStart = b[held];
            Before(b, held, new(Ldloc, prior), new(Brfalse, liveDraw), new(Ldloc, prior),
                new(Ldfld, AccessTools.Field(typeof(CiwsFlight), "HeldDraw")), new(Br, Mark(held + 2)));
            Labels(drawStart).Add(liveDraw);

            int sample = Site(b, Stfld, "_roundsObservedAtTarget", 2, 1) + 1;
            int travel = Site(b, Ldfld, "_firePauseSimTime") - 7;
            int track = Site(b, Ldfld, "_canTrack");
            int valid = Site(b, Ldfld, "_valid");
            int age = Site(b, Stfld, "_initialTrackAge");
            int sim = age - 7;
            int observed = Site(b, Ldfld, "_initialRoundsObserved", 2, 0);
            int factor = Site(b, Ldfld, "_roundsObservedAtTarget") + 2;
            Require(b[sample].opcode == Ldloca_S || b[sample].opcode == Ldloca);
            Require(b[travel].opcode == Ldarg_1 &&
                (b[travel - 1].opcode == Stloc_S || b[travel - 1].opcode == Stloc));
            Require(b[valid + 2].opcode == Ret && b[valid + 3].opcode == Ldarg_1 &&
                b[track + 1].opcode == Brtrue && b[sim - 1].opcode == b[sample].opcode &&
                b[sim].opcode == Ldflda && b[sim].operand is FieldInfo field && field.Name == "_sim" &&
                (b[factor].opcode == Ldloc_S || b[factor].opcode == Ldloc));
            // Context and range were computed by the game for the original target.
            // The old stream has already passed its due time. No new native clock or sigma display.
            var live = generator.DefineLabel();
            var liveStart = b[travel];
            Before(b, travel,
                new(Ldloc, prior), new(Brfalse, live),
                new(b[sim - 1].opcode, b[sim - 1].operand), new(Ldflda, b[sim].operand),
                new(Ldloc, prior), Hook(nameof(CiwsMountState.PriorAge)), new(Stfld, b[age].operand),
                new(b[sim - 1].opcode, b[sim - 1].operand), new(Ldflda, b[sim].operand),
                new(Ldloc, prior), new(Ldfld, AccessTools.Field(typeof(CiwsFlight), "Observed")),
                new(Stfld, b[observed].operand),
                new(Ldarg_0), new(Ldloc, prior), new(b[factor].opcode, b[factor].operand),
                Hook(nameof(CiwsMountState.PriorAmount)), new(Stloc_1), new(Ldloc_1), new(Ldc_R4, 0f),
                new(Bgt, Mark(sample)), new(Ret));
            Labels(liveStart).Add(live);

            // Require the same native validity and tracking checks while bypassing log writes.
            var normal = generator.DefineLabel();
            var normalStart = b[valid + 3];
            Before(b, valid + 3, new(Ldloc, prior), new(Brfalse, normal), new(Ldloc_2),
                new(Ldfld, b[track].operand), new(Brtrue, b[track + 1].operand), new(Ret));
            Labels(normalStart).Add(normal);

            int target = Site(b, Ldfld, "_burstTarget");
            Require(target == 1 && b[target + 1].opcode == Stloc_0);
            var own = generator.DefineLabel();
            var ownStart = b[0];
            Before(b, 0, new(Ldarg_0), Hook(nameof(CiwsMountState.Detached)), new(Stloc, prior),
                new(Ldloc, prior), new(Brfalse, own), new(Ldloc, prior),
                new(Call, AccessTools.PropertyGetter(typeof(CiwsFlight), "Target")),
                new(Castclass, typeof(ObjectBase)), new(Br, Mark(target + 1)));
            Labels(ownStart).Add(own);
        }


    }
}
