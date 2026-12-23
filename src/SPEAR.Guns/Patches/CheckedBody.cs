using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace SPEAR.Guns
{
    // This is startup-only. Compare the whole incoming method to the pinned assembly, including
    // branch destinations and exception regions. Labels and locals belong to different generators.
    internal static class CheckedBody
    {
        // HarmonyX references the Framework mscorlib definitions of Label and ILGenerator.
        // Bind once to Mono's equivalent types, absent from the netstandard mscorlib facade.
        internal static readonly AccessTools.FieldRef<CodeInstruction, List<Label>> Labels =
            AccessTools.FieldRefAccess<CodeInstruction, List<Label>>("labels");
        private static readonly Func<MethodBase, ILGenerator?, List<CodeInstruction>> Original =
            (Func<MethodBase, ILGenerator?, List<CodeInstruction>>)AccessTools.Method(typeof(PatchProcessor),
                "GetOriginalInstructions", new[] { typeof(MethodBase), typeof(ILGenerator) })
                .CreateDelegate(typeof(Func<MethodBase, ILGenerator?, List<CodeInstruction>>));

        internal static List<CodeInstruction> Read(MethodBase original, IEnumerable<CodeInstruction> instructions)
        {
            var actual = new List<CodeInstruction>(instructions);
            var expected = Original(original, null);
            if (actual.Count != expected.Count) throw new InvalidOperationException(original.Name + " length changed");
            for (int i = 0; i < actual.Count; i++)
            {
                var a = actual[i];
                var b = expected[i];
                if (a.opcode != b.opcode || a.blocks.Count != b.blocks.Count ||
                    !Equals(Operand(actual, a.operand), Operand(expected, b.operand)))
                    throw new InvalidOperationException($"Unexpected {original.Name} instruction {i}");
                for (int j = 0; j < a.blocks.Count; j++)
                    if (a.blocks[j].blockType != b.blocks[j].blockType || a.blocks[j].catchType != b.blocks[j].catchType)
                        throw new InvalidOperationException("Exception region changed");
            }
            return actual;
        }

        internal static int Destination(List<CodeInstruction> body, Label label)
        {
            int index = body.FindIndex(x => Labels(x).Contains(label));
            if (index < 0) throw new InvalidOperationException("Unbound branch");
            return index;
        }

        private static object? Operand(List<CodeInstruction> body, object? value)
        {
            if (value is Label branch) return Destination(body, branch);
            if (value is LocalBuilder local) return (local.LocalIndex, local.LocalType);
            return value;
        }

        internal static int Site(List<CodeInstruction> body, OpCode opcode, string name, int count = 1, int occurrence = 0)
        {
            int result = -1, seen = 0;
            for (int i = 0; i < body.Count; i++)
                if (body[i].opcode == opcode && body[i].operand is MemberInfo member && member.Name == name)
                    if (seen++ == occurrence) result = i;
            if (seen != count || result < 0) throw new InvalidOperationException("Unexpected site: " + name);
            return result;
        }

        internal static void Require(bool valid)
        {
            if (!valid) throw new InvalidOperationException("Unexpected CIWS control flow");
        }

        internal static CodeInstruction Hook(string method) =>
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CiwsMountState), method));

        internal static void Before(List<CodeInstruction> body, int index, params CodeInstruction[] code)
        {
            Require(body[index].blocks.Count == 0);
            Labels(code[0]).AddRange(Labels(body[index]));
            Labels(body[index]).Clear();
            body.InsertRange(index, code);
        }
    }
}
