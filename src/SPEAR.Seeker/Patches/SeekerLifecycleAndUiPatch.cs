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
            else if (__instance is ChaffCloud)
                ChaffCloudManager.Remove(__instance.UniqueID);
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
            else if (__instance is ChaffCloud)
                ChaffCloudManager.Remove(__instance.UniqueID);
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
            if (wb is not Missile missile || !SeekerStateManager.IsRfSeekerMissile(missile))
                return;

            RfSeekerProfile profile = SeekerStateManager.ResolveProfile(missile._ap);
            if (SetSeekerInfoText != null && !string.IsNullOrEmpty(__instance.SeekerInfoText))
            {
                string badge = SeekerStateManager.DisplayBadge(missile._ap._ammunitionFileName, in profile);
                SetSeekerInfoText(__instance, __instance.SeekerInfoText + "  ·  " + badge);
            }

            if (SetStateText == null || string.IsNullOrEmpty(__instance.StateText))
                return;

            if (!SeekerStateManager.TryGetRecord(missile.UniqueID, out SeekerTelemetryRecord rec))
                return;

            double now = GameTime.missionElapsedTime;
            bool airEvalFresh = (now - rec.LastEvalTime) <= 2.5;
            bool touchFresh = (now - rec.LastTouchTime) <= 2.5;
            bool chaffFresh = (now - rec.LastChaffEvalTime) <= 2.5;
            if (!airEvalFresh && !touchFresh && !chaffFresh && !rec.Coast.IsCoasting && !rec.BolGateApplied && (now - rec.LastReacquireTime) >= 2.0)
                return;

            string tag = null;
            if (chaffFresh && rec.LockedCountermeasureActive)
            {
                tag = rec.LockedCountermeasureEwAssisted
                    ? " [JAM+CHAFF]"
                    : (rec.LockedCountermeasureIsRepeater ? " [DECOY]" : " [CHAFF]");
            }
            else if (rec.IsGimbalLimited && touchFresh)
                tag = " [GIMBAL LIMIT]";
            else if (rec.Coast.IsCoasting && rec.Coast.DatalinkCued)
                tag = " [DL CUE]";
            else if (rec.Coast.IsCoasting)
                tag = $" [COASTING {rec.Coast.LastCoastElapsedSec:0.0}s]";
            else if (chaffFresh && rec.CentroidActive)
                tag = " [CENTROID]";
            else if (airEvalFresh && rec.ActiveLockBlocked)
                tag = " [WAVE SHADOW]";
            else if (airEvalFresh && rec.LastEval.Lookdown.IsNotched)
                tag = " [NOTCH]";
            else if (now - rec.LastReacquireTime < 2.0)
                tag = " [REACQ]";
            else if (touchFresh && rec.Profile.Antenna == AntennaKind.ElectronicallySteered && rec.LastAesaScanLossMult < 0.92f)
                tag = " [SCAN LOSS]";
            else if (airEvalFresh && rec.LastEval.Multipath.IsMultipathDegraded)
                tag = " [MULTIPATH]";
            else if (airEvalFresh && rec.LastEval.Lookdown.InLookdown && rec.LastEval.Lookdown.RangeMultiplier < 0.92f)
                tag = " [LOOK-DOWN]";
            else if (rec.BolGateApplied)
                tag = rec.Profile.HasCollaborativeSwarm ? " [SWARM]" : " [BOL GATE]";

            if (tag != null)
                SetStateText(__instance, __instance.StateText + tag);
        }
    }
}
