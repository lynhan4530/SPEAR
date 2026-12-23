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
        internal const string Key = "SpearCiwsCarryV1";
        private static void Postfix(WeaponSystem __instance, IniHandler __0, string __1, bool __2)
        {
            if (__2 || !(__instance is WeaponSystemCIWS gun)) return;
            var state = CiwsMountState.Find(gun);
            if (state != null) __0.writeValue(__1, Key, state.Ledger.Save(state.Ammo));
        }
    }

    [HarmonyPatch(typeof(WeaponSystem), nameof(WeaponSystem.LoadStateFromFile))]
    internal static class RestoreProgress
    {
        private static void Postfix(WeaponSystem __instance, IniHandler __0, string __1, bool __2)
        {
            if (!(__instance is WeaponSystemCIWS gun)) return;
            var state = CiwsMountState.Find(gun);
            if (state == null) return;
            string? saved = __2 || !gun._loadedAmmunitionCount.ContainsKey(state.Ammo)
                ? null : __0.readValue(__1, SaveProgress.Key, "", performLogging: false);
            state.Ledger.Reset(state.Ammo, saved);
            state.Flight.Clear();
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
