#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using SPEAR.Seeker.State;

namespace SPEAR.Seeker.Patches
{
    [HarmonyPatch(typeof(ObjectBase), "OnDestroy")]
    internal static class SeekerObjectOnDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectBase __instance)
        {
            if (__instance is Missile)
                SeekerStateManager.RemoveMissile(__instance.UniqueID);
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.destroyObject))]
    internal static class SeekerObjectDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectBase __instance)
        {
            if (__instance is Missile)
                SeekerStateManager.RemoveMissile(__instance.UniqueID);
        }
    }

    [HarmonyPatch(typeof(SeekerStatusViewModel), "RefreshHeader", new[] { typeof(SeekerBase) })]
    internal static class SeekerStatusViewModelBadgePatch
    {
        private static readonly AccessTools.FieldRef<SeekerStatusViewModel, WeaponBase> RefWeapon =
            AccessTools.FieldRefAccess<SeekerStatusViewModel, WeaponBase>("_weapon");

        private static readonly Action<SeekerStatusViewModel, string> SetStateText =
            CreateSetter(nameof(SeekerStatusViewModel.StateText));

        private static readonly Action<SeekerStatusViewModel, string> SetSeekerInfoText =
            CreateSetter(nameof(SeekerStatusViewModel.SeekerInfoText));

        private static Action<SeekerStatusViewModel, string> CreateSetter(string propName)
        {
            MethodInfo setter = AccessTools.PropertySetter(typeof(SeekerStatusViewModel), propName);
            if (setter == null)
                return null;
            return (Action<SeekerStatusViewModel, string>)Delegate.CreateDelegate(
                typeof(Action<SeekerStatusViewModel, string>), setter);
        }

        [HarmonyPostfix]
        private static void Postfix(SeekerStatusViewModel __instance, SeekerBase seeker)
        {
            if (!SeekerPlugin.IsActive || !SeekerConfig.EnableNativeSeekerUiBadges ||
                __instance == null || seeker == null || RefWeapon == null)
                return;

            WeaponBase wb = RefWeapon(__instance);
            if (wb is not Missile missile || !SeekerStateManager.IsPhase1RfMissile(missile))
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            if (SetSeekerInfoText != null && !string.IsNullOrEmpty(__instance.SeekerInfoText))
            {
                string badge = RfSeekerProfile.ToShortBadge(profile.Generation);
                SetSeekerInfoText(__instance, __instance.SeekerInfoText + "  ·  " + badge);
            }

            if (SetStateText == null || string.IsNullOrEmpty(__instance.StateText))
                return;

            if (!SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec))
                return;

            if (GameTime.missionElapsedTime - rec.LastEvalTime > 2.5)
                return;

            string tag = null;
            if (rec.ActiveLockBlocked)
                tag = " [WAVE SHADOW]";
            else if (rec.LastEval.Lookdown.IsNotched)
                tag = " [NOTCH]";
            else if (rec.LastEval.Multipath.IsMultipathDegraded)
                tag = " [MULTIPATH]";
            else if (rec.LastEval.Lookdown.InLookdown && rec.LastEval.Lookdown.RangeMultiplier < 0.92f)
                tag = " [LOOK-DOWN]";

            if (tag != null)
                SetStateText(__instance, __instance.StateText + tag);
        }
    }
}
