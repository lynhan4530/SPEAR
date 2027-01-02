#nullable disable
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.CIC.Patches
{
    /// <summary>
    /// Enforces pre-computed ship-wide and per-farm VLS launch pacing at active launch time
    /// without renaming launcher _systemName or adding per-frame idle work.
    /// </summary>
    [HarmonyPatch]
    internal static class CicVlsPacingPatch
    {
        [HarmonyPatch(typeof(Vessel), nameof(Vessel.init), new[] { typeof(VesselParameters) })]
        [HarmonyPostfix]
        private static void OnVesselInit(Vessel __instance, VesselParameters vesselParameters)
        {
            if (!CicPlugin.IsActive)
                return;

            VlsLaunchPacingRuntime.RegisterVessel(__instance, vesselParameters);
        }

        [HarmonyPatch(typeof(WeaponSystemLauncher), nameof(WeaponSystemLauncher.openHatches), new[] { typeof(int) })]
        [HarmonyPostfix]
        private static void OnOpenHatches(WeaponSystemLauncher __instance, ref bool __result)
        {
            if (!__result || !CicPlugin.IsActive)
                return;

            if (VlsLaunchPacingRuntime.ShouldDelayLaunch(__instance))
            {
                __instance._engageState = WeaponSystem.EngageState.SharedLaunchDelay;
                __result = false;
            }
        }

        [HarmonyPatch(typeof(WeaponSystemLauncher), nameof(WeaponSystemLauncher.launch))]
        [HarmonyPostfix]
        private static void OnLauncherLaunch(WeaponSystemLauncher __instance, bool __result)
        {
            if (!__result || !CicPlugin.IsActive)
                return;

            VlsLaunchPacingRuntime.RecordLaunch(__instance);
        }

        [HarmonyPatch(
            typeof(WeaponSelector),
            nameof(WeaponSelector.GetWeaponSystemsForAmmunition),
            new[]
            {
                typeof(ObjectBase),
                typeof(Vector3),
                typeof(string),
                typeof(ObjectBase),
                typeof(List<WeaponSystem>),
                typeof(bool)
            })]
        [HarmonyPostfix]
        private static void OnSelectWeaponSystems(ObjectBase obj, List<WeaponSystem> vwsList, bool __result)
        {
            if (!__result || !CicPlugin.IsActive || vwsList == null || vwsList.Count <= 1)
                return;

            if (obj is Vessel)
                VlsLaunchPacingRuntime.PrioritizeReadyVlsLauncher(obj, vwsList);
        }

        [HarmonyPatch(typeof(ObjectBase), "OnDestroy")]
        [HarmonyPostfix]
        private static void OnObjectDestroy(ObjectBase __instance)
        {
            VlsLaunchPacingRuntime.OnObjectDestroyed(__instance);
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.LoadStateFromFile))]
        [HarmonyPostfix]
        private static void OnLoadState(ObjectBase __instance)
        {
            if (!CicPlugin.IsActive)
                return;

            VlsLaunchPacingRuntime.OnUnitStateLoaded(__instance);
        }
    }
}
