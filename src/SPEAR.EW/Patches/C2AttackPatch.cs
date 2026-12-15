#nullable disable
using DynamicEwMod.Config;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class C2AttackPatch
    {
        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.OrientDelay))]
        [HarmonyPostfix]
        private static void OrientDelay(ObjectBase unit, ref float __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (__result > 0f && EwC2AttackManager.TryGetVictimState(unit, out var snap))
                __result *= snap.OrientMult;
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.ConcurrentOrientLimit))]
        [HarmonyPostfix]
        private static void ConcurrentOrientLimit(ObjectBase unit, ref int __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (EwC2AttackManager.TryGetVictimState(unit, out var snap))
                __result = C2AttackMath.ComputeDegradedOrientLimit(__result, snap.LocalLevel);
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.Acquisition))]
        [HarmonyPostfix]
        private static void Acquisition(ObjectBase unit, WeaponParameters vwp, ref float __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (__result > 0f && EwC2AttackManager.TryGetVictimState(unit, out var snap))
                __result *= C2AttackMath.ComputeAcquisitionMultiplier(snap.C2Load, vwp != null && vwp._automatic);
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.CanOrientRemoteTracks))]
        [HarmonyPostfix]
        private static void CanOrientRemoteTracks(ObjectBase unit, ref bool __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (EwC2AttackManager.TryGetVictimState(unit, out var snap) && snap.NoRemoteOrient)
                __result = false;
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.IsDatalinkSource))]
        [HarmonyPostfix]
        private static void IsDatalinkSource(ObjectBase unit, ref bool __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (EwC2AttackManager.TryGetVictimState(unit, out var snap) && snap.NoDatalinkSource)
                __result = false;
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.CanDeconflictTargets))]
        [HarmonyPostfix]
        private static void CanDeconflictTargets(ObjectBase unit, ref bool __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (EwC2AttackManager.TryGetVictimState(unit, out var snap) && snap.NoDeconflict)
                __result = false;
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.UsesLocalPlotOnly))]
        [HarmonyPostfix]
        private static void UsesLocalPlotOnly(ObjectBase unit, ref bool __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableC2Attack || unit == null || !ReactionTime.EnabledFor(unit)) return;
            if (EwC2AttackManager.TryGetVictimState(unit, out var snap) && snap.LocalPlotOnly && ReactionTime.OrientActive(unit))
                __result = true;
        }

        private static readonly AccessTools.FieldRef<AI, ObjectBase> Host =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
        private static bool _inTaskforceRaiseAlert;

        [HarmonyPatch(typeof(AI), "CheckCAPLaunch")]
        [HarmonyPrefix]
        private static bool CheckCap(AI __instance, ref int __result)
        {
            if (!EwC2AttackManager.ShouldThrottleAiAirLaunch(Host(__instance))) return true;
            __result = 0;
            return false;
        }

        [HarmonyPatch(typeof(AI), "CheckAirstrikeLaunch")]
        [HarmonyPrefix]
        private static bool CheckAirstrike(AI __instance) =>
            !EwC2AttackManager.ShouldThrottleAiAirLaunch(Host(__instance), strike: true);

        [HarmonyPatch(typeof(Taskforce), "RaiseAlert", new[] { typeof(bool) })]
        [HarmonyPrefix]
        private static void EnterAlert(out bool __state)
        {
            __state = _inTaskforceRaiseAlert;
            _inTaskforceRaiseAlert = true;
        }

        [HarmonyPatch(typeof(Taskforce), "RaiseAlert", new[] { typeof(bool) })]
        [HarmonyFinalizer]
        private static void LeaveAlert(bool __state) => _inTaskforceRaiseAlert = __state;

        [HarmonyPatch(typeof(ObjectBase), "EnableAllActiveSensors", new[] { typeof(bool) })]
        [HarmonyPrefix]
        private static bool EnableSensors(ObjectBase __instance) =>
            !_inTaskforceRaiseAlert || !EwC2AttackManager.TryDeferAiRaiseAlertSensor(__instance);

        [HarmonyPatch(typeof(AI), nameof(AI.UpdateTaskforceCuedMissileTargets))]
        [HarmonyPostfix]
        private static void ClearTaskforceCuedTargets(AI __instance) =>
            EwC2AttackManager.ClearTaskforceCuedTargetsIfIsolated(__instance, Host(__instance));

        [HarmonyPatch(typeof(AI), "GetPossibleTargetsList")]
        [HarmonyPostfix]
        private static void FilterOffboardTargets(AI __instance) =>
            EwC2AttackManager.StripOffboardTargetsIfIsolated(__instance, Host(__instance));
    }
}
