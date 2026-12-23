#nullable disable
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;

namespace SPEAR.CIC.Patches
{
    /// <summary>
    /// Supplies authoritative CEC-backed datalink tiers, live radar-damage degradation,
    /// standalone fallback for undated unlisted units, and null-safe orient cost fallback.
    /// Runs at Priority.High so active electronic-attack disruption in SPEAR.EW layers cleanly on top.
    /// </summary>
    [HarmonyPatch]
    internal static class CicReactionPatch
    {
        private static readonly AccessTools.FieldRef<AI, ObjectBase> AiHost =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");

        private static readonly AccessTools.FieldRef<AI, Dictionary<int, float>> AiOrientCosts =
            AccessTools.FieldRefAccess<AI, Dictionary<int, float>>("_orientCosts");

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.DatalinkTier))]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void DatalinkTier(ObjectBase unit, ref int __result)
        {
            if (!CicPlugin.IsActive || unit == null || !ReactionTime.EnabledFor(unit))
                return;

            __result = CicDatalinkResolver.Resolve(unit).ReactionTier;
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.IsDatalinkSource))]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void IsDatalinkSource(ObjectBase unit, ref bool __result)
        {
            if (!CicPlugin.IsActive || !__result || unit == null || !ReactionTime.EnabledFor(unit))
                return;

            if (!CicDatalinkResolver.Resolve(unit).CanSend)
                __result = false;
        }

        [HarmonyPatch(typeof(AI), nameof(AI.GetOrientCost))]
        [HarmonyPrefix]
        private static bool GetOrientCost(AI __instance, ObjectBase obj, ref float __result)
        {
            if (!CicPlugin.IsActive || __instance == null)
                return true;

            Dictionary<int, float> costs = AiOrientCosts(__instance);
            if (obj != null && costs != null && costs.TryGetValue(obj.UniqueID, out float cached))
            {
                __result = cached;
                return false;
            }

            ObjectBase host = AiHost(__instance);
            if (host != null && host._crew != null)
                return true;

            __result = ReactionTime.OrientDelay(ReactionTime.OrientBaseSeconds(host), host);
            return false;
        }
    }
}
