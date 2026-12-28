using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using UnityEngine;
using static SPEAR.Guns.CheckedBody;
using static System.Reflection.Emit.OpCodes;

namespace SPEAR.Guns
{
    [HarmonyPatch(typeof(Projectile), nameof(Projectile.fire), new[] { typeof(Vector3), typeof(Vector3) })]
    internal static class ProjectileFireResetPatch
    {
        internal static void Postfix(Projectile __instance) =>
            ProjectileCoordinator.OnProjectileFired(__instance);
    }

    [HarmonyPatch(typeof(Projectile), "IsInsideFuzeGate", new[] { typeof(float) })]
    internal static class ProjectileFuzeGatePatch
    {
        internal static bool Prefix(Projectile __instance, float dt, ref bool __result)
        {
            __result = ProjectileCoordinator.EvaluateIsInsideFuzeGate(__instance, dt);
            return false;
        }
    }

    [HarmonyPatch(typeof(Projectile), nameof(Projectile.MoveProjectile))]
    internal static class ProjectileMoveCollisionPatch
    {
        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase original)
        {
            var body = Read(original, instructions);

            int gateCall = Site(body, Call, "IsInsideFuzeGate");
            int procCall = Site(body, Call, "ProcessCollision");
            int stFlag2 = gateCall + 3;
            int spanStart = stFlag2 + 1;

            FieldInfo newPosField = AccessTools.Field(typeof(Projectile), "_newPos")
                ?? throw new MissingFieldException(typeof(Projectile).FullName, "_newPos");
            FieldInfo stateField = AccessTools.Field(typeof(Projectile), "_state")
                ?? throw new MissingFieldException(typeof(Projectile).FullName, "_state");

            Require(gateCall > 1 &&
                    (body[stFlag2].opcode == Stloc_S || body[stFlag2].opcode == Stloc) &&
                    spanStart < procCall &&
                    body[spanStart].opcode == Ldarg_0 &&
                    body[spanStart + 1].LoadsField(newPosField));

            // Find the post-collision `if (_state != State.ToBeDestroyed)` guard (`ldarg.0; ldfld _state; ldc.i4.2; beq`).
            int spanEnd = -1;
            for (int i = procCall + 1; i + 3 < body.Count; i++)
            {
                if (body[i].opcode == Ldarg_0 &&
                    body[i + 1].LoadsField(stateField) &&
                    body[i + 2].opcode == Ldc_I4_2 &&
                    (body[i + 3].opcode == Beq || body[i + 3].opcode == Beq_S))
                {
                    spanEnd = i;
                    break;
                }
            }
            Require(spanEnd > procCall && spanEnd < body.Count);

            // Ensure no instruction outside [spanStart, spanEnd) branches into the interior (spanStart, spanEnd).
            var interiorLabels = new HashSet<Label>();
            for (int i = spanStart + 1; i < spanEnd; i++)
            {
                foreach (Label lbl in Labels(body[i]))
                    interiorLabels.Add(lbl);
            }
            for (int i = 0; i < body.Count; i++)
            {
                if (i >= spanStart && i < spanEnd)
                    continue;
                object? op = body[i].operand;
                if (op is Label singleLabel)
                    Require(!interiorLabels.Contains(singleLabel));
                else if (op is Label[] switchLabels)
                {
                    for (int k = 0; k < switchLabels.Length; k++)
                        Require(!interiorLabels.Contains(switchLabels[k]));
                }
            }

            CodeInstruction loadElapsed = new CodeInstruction(body[gateCall - 1].opcode, body[gateCall - 1].operand);
            CodeInstruction loadFlag2 = body[stFlag2].opcode == Stloc_S
                ? new CodeInstruction(Ldloc_S, body[stFlag2].operand)
                : new CodeInstruction(Ldloc, body[stFlag2].operand);

            MethodInfo resolveMethod = AccessTools.Method(
                typeof(ProjectileCoordinator),
                nameof(ProjectileCoordinator.ResolveFlightCollisionStep),
                new[] { typeof(Projectile), typeof(float), typeof(bool) })
                ?? throw new MissingMethodException(typeof(ProjectileCoordinator).FullName, "ResolveFlightCollisionStep");

            var savedStartLabels = new List<Label>(Labels(body[spanStart]));
            body.RemoveRange(spanStart, spanEnd - spanStart);

            var ldThis = new CodeInstruction(Ldarg_0);
            Labels(ldThis).AddRange(savedStartLabels);
            body.InsertRange(spanStart, new[]
            {
                ldThis,
                loadElapsed,
                loadFlag2,
                new CodeInstruction(Call, resolveMethod)
            });

            return body;
        }
    }

    [HarmonyPatch(typeof(Projectile), "ProcessCollision", new[] { typeof(RaycastHit) })]
    internal static class ProjectileProcessCollisionGuardPatch
    {
        internal static void Postfix(Projectile __instance, RaycastHit actualHit) =>
            ProjectileCoordinator.GuardPostProcessCollision(__instance, actualHit);
    }
}
