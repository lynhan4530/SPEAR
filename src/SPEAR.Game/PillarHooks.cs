using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;

namespace SPEAR.Game
{
    internal static class PillarHooks
    {
        internal static Harmony? Install(
            string pillar, string ownerId, Type moduleType, ManualLogSource log, List<string> errors)
        {
            errors.Clear();
            var harmony = new Harmony(ownerId);
            string scope = moduleType.Namespace!;
            foreach (Type type in AccessTools.GetTypesFromAssembly(moduleType.Assembly))
            {
                string? ns = type?.Namespace;
                if (ns == null || (ns != scope && !ns.StartsWith(scope + ".", StringComparison.Ordinal))
                    || !type!.IsDefined(typeof(HarmonyPatch), inherit: true))
                    continue;

                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                }
                catch (Exception ex)
                {
                    errors.Add(type.Name + ": " + ex.Message);
                    log.LogError($"[{pillar}] Harmony patch failed for {type.FullName}: {ex}");
                }
            }

            if (errors.Count == 0)
                return harmony;

            harmony.UnpatchSelf();
            log.LogError($"[{pillar}] Built-in initialization failed. Its hooks were rolled back.");
            return null;
        }

        internal static void ReportActive(string pillar, Harmony harmony, ManualLogSource log)
        {
            int patchedMethods = 0;
            foreach (MethodBase method in harmony.GetPatchedMethods())
                patchedMethods++;

            log.LogInfo($"[{pillar}] Built-in active. Patch owner: {harmony.Id}. Game methods patched: {patchedMethods}. Patch errors: 0.");
        }
    }
}
