using HarmonyLib;
using SeaPower;

namespace SPEAR.Guns
{
    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.init))]
    internal static class MountInit
    {
        private static readonly AccessTools.FieldRef<CIWS, float> Speed =
            AccessTools.FieldRefAccess<CIWS, float>("_muzzleVelocityInUnity");

        internal static void VerifyBinding() => _ = Speed;

        private static void Postfix(WeaponSystemCIWS __instance)
        {
            if (GunsPlugin.Active && __instance._ciws != null)
                CiwsMountState.Initialize(__instance, Speed(__instance._ciws));
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.StartFire))]
    internal static class StartGuard
    {
        private static bool Prefix(WeaponSystemCIWS __instance) => CiwsMountState.CanStart(__instance);
    }

    [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.SaveStateToFile))]
    internal static class SaveProgress
    {
        private static readonly AccessTools.FieldRef<WeaponSystem, double> ReloadStart =
            AccessTools.FieldRefAccess<WeaponSystem, double>("_reloadStartTime");
        internal const string Key = "SpearCiwsCarryV1";
        private static void Postfix(WeaponSystem __instance, IniHandler __0, string __1, bool __2)
        {
            if (__2 || !(__instance is WeaponSystemCIWS gun)) return;
            var state = CiwsMountState.Find(gun);
            if (state == null) return;
            __0.writeValue(__1, Key, state.Ledger.Save(state.Ammo));
            // StartReload stamps the start immediately. The native remaining-time field is
            // populated one update later, so a save in that gap otherwise restores as idle.
            if (gun._isReloading && gun._remainingReloadTime <= 0 && !state.Onboard &&
                (gun._vwp._associatedMagazine == null || !gun._vwp._associatedMagazine.IsEmpty()))
            {
                float duration = gun._vwp._magazineReloadTime;
                float left = duration - (float)(GameTime.missionElapsedTime - ReloadStart(gun));
                if (left > 0 && left <= duration) __0.writeValue(__1, "RemainingReloadTime", left);
            }
        }
    }

    [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.LoadStateFromFile))]
    internal static class RestoreProgress
    {
        private static void Postfix(WeaponSystem __instance, IniHandler __0, string __1, bool __2)
        {
            DirectorCoordinator.OnWeaponLoaded(__instance);
            if (!(__instance is WeaponSystemCIWS gun)) return;
            var state = CiwsMountState.Find(gun);
            if (state == null) return;
            string? saved = __2 || !gun._loadedAmmunitionCount.ContainsKey(state.Ammo)
                ? null : __0.readValue(__1, SaveProgress.Key, "", performLogging: false);
            state.Ledger.Reset(state.Ammo, saved);
            state.ClearFlights();
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.RefillAmmo))]
    internal static class FullRefill
    {
        private static void Postfix(WeaponSystemCIWS __instance)
        {
            var state = CiwsMountState.Find(__instance);
            state?.Ledger.Refill();
        }
    }
}
