#nullable disable
using System;
using System.Reflection;
using DynamicIrMod;
using DynamicIrMod.Thermal;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.Patches
{
    /// <summary>
    /// Appends live calibrated IR seeker lock-range and limiting-factor feedback (e.g.
    /// "IR Lock: 2.5/7.0 nm - NO LOCK (head-on, dry, look-down)") to the contact hover tooltip
    /// when a player selects an LOBL IR air missile and hovers over a target.
    /// Runs only during active weapon-targeting hover (zero per-frame simulation overhead).
    /// </summary>
    [HarmonyPatch]
    internal static class IrLockRangeUiPatch
    {
        private static readonly Type AttackingStateType = AccessTools.TypeByName("SeapowerUI.ViewModels.AttackingState");
        private static readonly MethodInfo SourceGetter = AttackingStateType != null
            ? AccessTools.PropertyGetter(AttackingStateType, "Source")
            : null;

        internal static int HoverUpdateCount;
        internal static string LastFormattedLine = string.Empty;
        internal static bool LastInLock;

        internal static void ResetDiagnostics()
        {
            HoverUpdateCount = 0;
            LastFormattedLine = string.Empty;
            LastInLock = false;
        }

        private static MethodBase TargetMethod()
        {
            return AttackingStateType != null
                ? AccessTools.Method(AttackingStateType, "UpdateDisplayedRange", new[] { typeof(object), typeof(Ammunition) })
                : null;
        }

        [HarmonyPostfix]
        private static void Postfix(object __instance, object v, Ammunition ammo)
        {
            if (!SeekerPlugin.IsActive || SeekerPlugin.YieldIrHooks
                || !DynamicIrConfig.EnableDynamicIR || !SeekerConfig.EnableNativeSeekerUiBadges)
            {
                return;
            }

            if (__instance == null || SourceGetter == null || ammo == null || ammo._ap == null)
                return;

            ObjectBase source = SourceGetter.Invoke(__instance, null) as ObjectBase;
            if (source == null)
                return;

            if (v is not MapUnitViewModel mapVm || mapVm.Unit == null || mapVm.Unit.BaseObject == null)
                return;

            ObjectBase target = mapVm.Unit.BaseObject;
            if (target == source || !target.isAirTarget())
                return;

            AmmunitionParameters ap = ammo._ap;
            if (!SeekerStateManager.IsLoblAirIrMissile(ap) || !ThermalProfileCatalog.IsCoveredTarget(target))
                return;

            if (ap.GuidanceTypeForTarget(target) != AmmunitionParameters.GuidanceType.IRHoming)
                return;

            if (SeekerStateManager.ResolveIrProfile(ap).IsExcludedNonThermal)
                return;

            string existing = mapVm.ContactMouseoverInfo ?? string.Empty;
            if (existing.IndexOf("IR Lock:", StringComparison.Ordinal) >= 0
                || existing.IndexOf("IR/RF Lock:", StringComparison.Ordinal) >= 0)
            {
                return;
            }

            Vector3 observerPos = source.transform.position;
            float effectiveUnity = IrSeekerPropagationPatch.ComputeCalibratedAirSeekerRangeUnity(
                ap, observerPos, target, out IrLockReasonFlags flags, out float aspectDeg);
            float effectiveNm = effectiveUnity * ThermalPhysicsMath.UnityToNM;
            float baseNm = ap._seekerPassiveRange * ThermalPhysicsMath.UnityToNM;
            float distNm = Vector3.Distance(observerPos, target.transform.position) * ThermalPhysicsMath.UnityToNM;

            string line = IrSeekerPhysicsMath.FormatIrLockSummary(
                effectiveNm, baseNm, distNm, aspectDeg, flags, out bool inLock);
            string color = inLock ? "#7CFF7C" : "#FFD166";
            string richLine = "<Run Foreground=\"" + color + "\">" + line + "</Run>";

            mapVm.ContactMouseoverInfo = string.IsNullOrEmpty(existing)
                ? richLine
                : existing + "<LineBreak/>" + richLine;

            LastFormattedLine = line;
            LastInLock = inLock;
            HoverUpdateCount++;
        }
    }
}
