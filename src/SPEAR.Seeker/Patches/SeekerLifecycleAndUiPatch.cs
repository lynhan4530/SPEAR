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
            if (__instance is WeaponBase)
                SeekerStateManager.RemoveWeapon(__instance.UniqueID);
            else if (__instance is ChaffCloud)
                ChaffCloudManager.Remove(__instance.UniqueID);
            else if (__instance is Aircraft || __instance is Helicopter)
                IrDircmManager.RemoveUnit(__instance.UniqueID);
            else if (__instance is Vessel || __instance is Submarine)
                SeekerStateManager.RemoveFloatingWreck(__instance);
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.destroyObject))]
    internal static class SeekerObjectDestroyPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectBase __instance)
        {
            if (__instance is WeaponBase)
                SeekerStateManager.RemoveWeapon(__instance.UniqueID);
            else if (__instance is ChaffCloud)
                ChaffCloudManager.Remove(__instance.UniqueID);
            else if (__instance is Aircraft || __instance is Helicopter)
                IrDircmManager.RemoveUnit(__instance.UniqueID);
            else if (__instance is Vessel || __instance is Submarine)
                SeekerStateManager.RemoveFloatingWreck(__instance);
        }
    }

    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.setDestroyedFlag))]
    internal static class SeekerFloatingWreckRegisterPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ObjectBase __instance)
        {
            if (__instance is Vessel || __instance is Submarine)
                SeekerStateManager.RegisterFloatingWreck(__instance);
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
            if (wb == null)
                return;

            if (SeekerStateManager.IsLaserSeekerWeapon(wb) || SeekerStateManager.IsTvSeekerWeapon(wb))
            {
                OpticalSeekerProfile optProfile = SeekerStateManager.IsTvSeekerWeapon(wb)
                    ? SeekerStateManager.ResolveTvProfile(wb._ap, wb)
                    : SeekerStateManager.ResolveLaserProfile(wb._ap, wb);
                if (SetSeekerInfoText != null && !string.IsNullOrEmpty(__instance.SeekerInfoText))
                {
                    SetSeekerInfoText(__instance, __instance.SeekerInfoText + "  ·  " + OpticalSeekerProfile.ToShortBadge(in optProfile));
                }

                if (SetStateText != null && !string.IsNullOrEmpty(__instance.StateText))
                {
                    string combined = string.Empty;
                    if (SeekerStateManager.TryGetOpticalRecord(wb.UniqueID, out var optRec) &&
                        (GameTime.missionElapsedTime - optRec.LastEvalTime) <= 3.0)
                    {
                        string optTag = OpticalSeekerPhysicsMath.FormatStatusBadge(optRec.Flags);
                        if (!string.IsNullOrEmpty(optTag))
                            combined += optTag;
                    }
                    if (wb is Missile optMissile
                        && SeekerStateManager.TryGetLandNavRecord(optMissile.UniqueID, out var optNavRec)
                        && (GameTime.missionElapsedTime - optNavRec.LastEvalTime) <= 2.5
                        && (optNavRec.State.Flags & LandAttackNavFlags.TerminalIirYielded) == 0)
                    {
                        string navTag = LandAttackNavMath.FormatStatusBadge(optNavRec.State.Flags, optNavRec.State.PositionErrorMeters);
                        if (!string.IsNullOrEmpty(navTag))
                            combined += navTag;
                    }
                    if (!string.IsNullOrEmpty(combined))
                        SetStateText(__instance, __instance.StateText + combined);
                }
                return;
            }

            if (wb is not Missile missile)
                return;

            double nowUi = GameTime.missionElapsedTime;
            string waveTag = null;
            if (SeekerStateManager.TryGetWaveHazardRecord(missile.UniqueID, out var waveRec)
                && (nowUi - waveRec.LastEvalTime) <= 2.5)
            {
                if (waveRec.LastEval.IsAtRisk)
                    waveTag = " [WAVE RISK]";
                else if (waveRec.State.AdaptiveFloorApplied)
                    waveTag = " [RADALT LIFT]";
            }

            if (SeekerStateManager.TryGetLandNavRecord(missile.UniqueID, out var navRec)
                && (nowUi - navRec.LastEvalTime) <= 2.5
                && (navRec.State.Flags & LandAttackNavFlags.TerminalIirYielded) == 0)
            {
                if (SetSeekerInfoText != null && !string.IsNullOrEmpty(__instance.SeekerInfoText))
                {
                    string navBadge = LandAttackNavProfile.ToShortBadge(in navRec.Profile);
                    if (!string.IsNullOrEmpty(navBadge))
                        SetSeekerInfoText(__instance, __instance.SeekerInfoText + "  ·  " + navBadge);
                }
                if (SetStateText != null && !string.IsNullOrEmpty(__instance.StateText))
                {
                    string navTag = LandAttackNavMath.FormatStatusBadge(navRec.State.Flags, navRec.State.PositionErrorMeters);
                    string combined = (navTag ?? string.Empty) + (waveTag ?? string.Empty);
                    if (!string.IsNullOrEmpty(combined))
                        SetStateText(__instance, __instance.StateText + combined);
                }
                return;
            }

            if (SeekerStateManager.IsIrSeekerMissile(missile) && !SeekerPlugin.YieldIrHooks)
            {
                IrSeekerProfile irProfile = SeekerStateManager.ResolveIrProfile(missile._ap);
                if (irProfile.IsExcludedNonThermal)
                {
                    if (waveTag != null && SetStateText != null && !string.IsNullOrEmpty(__instance.StateText))
                        SetStateText(__instance, __instance.StateText + waveTag);
                    return;
                }

                if (SetSeekerInfoText != null && !string.IsNullOrEmpty(__instance.SeekerInfoText))
                {
                    string irBadge = IrSeekerProfile.ToShortBadge(in irProfile);
                    SetSeekerInfoText(__instance, __instance.SeekerInfoText + "  ·  " + irBadge);
                }

                if (SetStateText == null || string.IsNullOrEmpty(__instance.StateText))
                    return;

                if (!SeekerStateManager.TryGetIrRecord(missile.UniqueID, out var irRec))
                {
                    if (waveTag != null)
                        SetStateText(__instance, __instance.StateText + waveTag);
                    return;
                }

                double irNow = GameTime.missionElapsedTime;
                string irTag = null;
                if (irRec.IsDircmBroken && irNow < irRec.DircmBreakEndTime)
                    irTag = " [DIRCM]";
                else if (irRec.IsChasingSun)
                    irTag = " [SUN LOCK]";
                else if (irRec.DecoyCaptured)
                    irTag = irRec.DecoyIsShip ? " [IR DECOY]" : " [FLARE]";
                else if (irRec.CentroidActive)
                    irTag = " [CENTROID]";
                else if (irRec.WeatherDegraded)
                    irTag = " [WX EXT]";
                else if (irRec.GimbalLimited)
                    irTag = " [GIMBAL LIMIT]";
                else if (irRec.Coast.IsCoasting || irRec.BallisticCoastActive)
                    irTag = " [COASTING]";
                else if (irNow - irRec.LastReacquireTime < 2.0)
                    irTag = " [REACQ]";

                string combinedIr = (irTag ?? string.Empty) + (waveTag ?? string.Empty);
                if (!string.IsNullOrEmpty(combinedIr))
                    SetStateText(__instance, __instance.StateText + combinedIr);
                return;
            }

            if (!SeekerStateManager.IsRfSeekerMissile(missile))
            {
                if (waveTag != null && SetStateText != null && !string.IsNullOrEmpty(__instance.StateText))
                    SetStateText(__instance, __instance.StateText + waveTag);
                return;
            }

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

            string combinedRf = (tag ?? string.Empty) + (waveTag ?? string.Empty);
            if (!string.IsNullOrEmpty(combinedRf))
                SetStateText(__instance, __instance.StateText + combinedRf);
        }
    }
}
