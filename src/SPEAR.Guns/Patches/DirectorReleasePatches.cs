using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using static SPEAR.Guns.CheckedBody;
using static System.Reflection.Emit.OpCodes;

namespace SPEAR.Guns
{
    internal static class DirectorPatchHelpers
    {
        private static readonly MethodInfo ReleaseMethod =
            AccessTools.Method(typeof(DirectorCoordinator), nameof(DirectorCoordinator.ReleaseDirector));
        private static readonly MethodInfo ClearPreLaunchMethod =
            AccessTools.Method(typeof(DirectorCoordinator), nameof(DirectorCoordinator.ClearPreLaunchIfOwned));

        internal static void ReplaceClearGuiding(List<CodeInstruction> body, int expectedCount)
        {
            for (int occ = expectedCount - 1; occ >= 0; occ--)
            {
                int idx = Site(body, Callvirt, "ClearGuiding", expectedCount, occ);
                Require(body[idx].blocks.Count == 0);
                body[idx].opcode = Call;
                body[idx].operand = ReleaseMethod;
                body.Insert(idx, new CodeInstruction(Ldarg_0));
            }
        }

        internal static void ReplaceClearPreLaunch(List<CodeInstruction> body, int expectedCount)
        {
            for (int occ = expectedCount - 1; occ >= 0; occ--)
            {
                int idx = Site(body, Stfld, "_preLaunchTargetObject", expectedCount, occ);
                Require(body[idx].blocks.Count == 0);
                body[idx].opcode = Call;
                body[idx].operand = ClearPreLaunchMethod;
                body.Insert(idx, new CodeInstruction(Ldarg_0));
            }
        }
    }

    [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.EndEngageTask))]
    internal static class EndEngagePreLaunchGuard
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            DirectorPatchHelpers.ReplaceClearPreLaunch(body, 1);
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.ClearEngageTask))]
    internal static class ClearEngageDirectorGuard
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            int clearIdx = Site(body, Callvirt, "ClearGuiding");
            int preLaunchIdx = Site(body, Stfld, "_preLaunchTargetObject");
            Require(preLaunchIdx < clearIdx);
            DirectorPatchHelpers.ReplaceClearGuiding(body, 1);
            DirectorPatchHelpers.ReplaceClearPreLaunch(body, 1);
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "StopEngage")]
    internal static class CiwsStopEngageDirectorGuard
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            DirectorPatchHelpers.ReplaceClearGuiding(body, 1);
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.StopFire))]
    internal static class CiwsStopFireDirectorGuard
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            DirectorPatchHelpers.ReplaceClearGuiding(body, 1);
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.FreeSensors))]
    internal static class GunFreeSensorsDirectorGuard
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            DirectorPatchHelpers.ReplaceClearGuiding(body, 1);
            return body;
        }
    }

    [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.FreeChannels))]
    internal static class SensorFreeChannelsObserver
    {
        private static void Postfix(SensorSystem __instance) => DirectorCoordinator.OnMissileReleased(__instance);
    }

    [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.DropTarget))]
    internal static class SensorDropTargetObserver
    {
        private static void Postfix(SensorSystem __instance) => DirectorCoordinator.OnMissileReleased(__instance);
    }

    [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.Disable))]
    internal static class SensorDisableObserver
    {
        private static void Postfix(SensorSystem __instance) => DirectorCoordinator.OnSensorDisabled(__instance);
    }

    [HarmonyPatch(typeof(SensorSystem), nameof(SensorSystem.LoadStateFromFile))]
    internal static class SensorLoadObserver
    {
        private static void Postfix(SensorSystem __instance) => DirectorCoordinator.OnSensorLoaded(__instance);
    }
}
