#nullable disable
using System;
using System.IO;
using System.Reflection;
using DynamicEwMod;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game.Chaff;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Ai
{
    /// <summary>
    /// Shared zero-allocation observability and countermeasure-suitability helpers.
    /// Enforces strict sensor gating (RWR/MAWS warning, own-taskforce PlottingTable track,
    /// or close daylight visual lookout) — never pure-geometry isDangerous() fallbacks.
    /// </summary>
    internal static class AiObservationHelper
    {
        private const float UnityPerNmi = 27.559496f;
        private const float VisualLookoutFallbackMaxUnity = 3.0f * UnityPerNmi;

        private static readonly IrDecoyCatalog _fallbackIrDecoys = new IrDecoyCatalog();
        private static readonly RfCountermeasureCatalog _fallbackRfCountermeasures = new RfCountermeasureCatalog();
        private static bool _fallbackCatalogsLoaded;

        internal static bool IsEwWarningActive => EwPlugin.IsActive && EwConfig.EnableMod;

        internal static bool IsMissileObservable(ObjectBase observer, Missile missile)
        {
            if (observer == null || missile == null || missile.IsDestroyed)
                return false;

            bool rwrOrMaws = IsEwWarningActive && EwWarningManager.IsMissileDetectedByUnit(observer, missile);
            bool plotted = TryGetPlottedPosition(observer, missile, out _);
            bool visual = !rwrOrMaws && !plotted && IsWithinDaylightVisualLookout(observer, missile);
            return AiSafetyMath.IsMissileTrackObservable(rwrOrMaws, plotted, visual);
        }

        internal static bool TryGetPlottedPosition(ObjectBase observer, ObjectBase target, out Vector3 knownUnityPos)
        {
            knownUnityPos = Vector3.zero;
            if (observer == null || target == null || observer._taskforce?.PlottingTable == null)
                return false;

            Vehicle mapVehicle = target.GetMapVehicle(observer._taskforce);
            if (mapVehicle == null || !mapVehicle.KnownUnityPosition.HasValue)
                return false;

            knownUnityPos = mapVehicle.KnownUnityPosition.Value;
            return true;
        }

        internal static bool IsWithinDaylightVisualLookout(ObjectBase observer, Missile missile)
        {
            if (observer == null || missile == null || missile.IsDestroyed)
                return false;

            // Blind/night/fog/snow conditions block unaided visual lookout.
            if (SensorUtils.IsBlindingConditions())
                return false;

            float distSq = (missile.transform.position - observer.transform.position).sqrMagnitude;
            if (distSq > VisualLookoutFallbackMaxUnity * VisualLookoutFallbackMaxUnity)
                return false;

            float visualRange = SensorUtils.CalculateVisualRange(observer, missile, 0f);
            if (float.IsNaN(visualRange) || visualRange <= 0f)
                return false;

            float cap = visualRange < VisualLookoutFallbackMaxUnity ? visualRange : VisualLookoutFallbackMaxUnity;
            return distSq <= cap * cap;
        }

        internal static CountermeasureKind ClassifyDispenser(AmmunitionParameters ap, bool isAirborneLauncher)
        {
            if (ap == null)
                return CountermeasureKind.Unknown;

            EnsureFallbackCatalogsIfNeeded();

            IrDecoyCatalog irCatalog = SeekerStateManager.IrDecoys.BuiltInCount > 0
                ? SeekerStateManager.IrDecoys
                : _fallbackIrDecoys;

            RfCountermeasureCatalog rfCatalog = SeekerStateManager.Countermeasures.BuiltInCount > 0
                ? SeekerStateManager.Countermeasures
                : _fallbackRfCountermeasures;

            string ammoId = ap._ammunitionFileName ?? string.Empty;
            ChaffCloudRegistry.GetCountermeasureIniFlags(ammoId, out bool isAirDecoyFlag, out bool matchLauncherFlag);
            IrCountermeasureProfile irProfile = irCatalog.Resolve(ammoId, isAirborneLauncher);
            RfCountermeasureProfile rfProfile = rfCatalog.Resolve(
                ammoId,
                isAirborneLauncher,
                isAirDecoyFlag,
                matchLauncherFlag,
                ap._defensiveEffectTime > 0f ? ap._defensiveEffectTime : (isAirborneLauncher ? 15f : 50f),
                ap._maxRCS);

            return AiSafetyMath.ClassifyDispenserFromCatalog(irProfile.Kind, rfProfile.Kind);
        }

        internal static ThreatGuidanceClass ClassifyMissileThreat(ObjectBase observer, Missile missile)
        {
            if (missile == null || missile._ap == null)
                return ThreatGuidanceClass.Unknown;

            // Only classify guidance when the seeker type is genuinely observable (active RF RWR warning)
            // or when the unit has identified the weapon track on its own plotting table.
            if (IsEwWarningActive && EwWarningManager.IsActiveSeekerDetectedByUnit(observer, missile))
                return ThreatGuidanceClass.Rf;

            Vehicle plot = observer?._taskforce != null ? missile.GetMapVehicle(observer._taskforce) : null;
            if (plot == null || !plot.Identified.Value)
                return ThreatGuidanceClass.Unknown;

            switch (missile._ap._guidanceType)
            {
                case AmmunitionParameters.GuidanceType.ActiveRadarHoming:
                case AmmunitionParameters.GuidanceType.SemiActiveRadarHoming:
                    return ThreatGuidanceClass.Rf;
                case AmmunitionParameters.GuidanceType.IRHoming:
                    return ThreatGuidanceClass.Ir;
                case AmmunitionParameters.GuidanceType.TVHoming:
                case AmmunitionParameters.GuidanceType.LaserHoming:
                case AmmunitionParameters.GuidanceType.AntiRadiationHoming:
                    return ThreatGuidanceClass.OpticalOrArm;
                case AmmunitionParameters.GuidanceType.None:
                    return (missile._ap._midCourseCorrection.IsRadioCommand || missile._ap._inertialGuidance)
                        ? ThreatGuidanceClass.Rf
                        : ThreatGuidanceClass.Unknown;
                default:
                    return ThreatGuidanceClass.Unknown;
            }
        }

        private static void EnsureFallbackCatalogsIfNeeded()
        {
            if (_fallbackCatalogsLoaded)
                return;
            if (SeekerStateManager.IrDecoys.BuiltInCount > 0 && SeekerStateManager.Countermeasures.BuiltInCount > 0)
            {
                _fallbackCatalogsLoaded = true;
                return;
            }

            _fallbackCatalogsLoaded = true;
            try
            {
                Assembly asm = typeof(AiObservationHelper).Assembly;
                using (Stream s1 = asm.GetManifestResourceStream("SPEAR.Seeker.Data.07_Countermeasures.csv"))
                {
                    if (s1 != null)
                    {
                        using (var reader = new StreamReader(s1))
                            _fallbackIrDecoys.LoadCsv(reader);
                    }
                }
                using (Stream s2 = asm.GetManifestResourceStream("SPEAR.Seeker.Data.07_Countermeasures.csv"))
                {
                    if (s2 != null)
                    {
                        using (var reader = new StreamReader(s2))
                            _fallbackRfCountermeasures.LoadCsv(reader);
                    }
                }
            }
            catch (Exception ex)
            {
                AiPlugin.Log?.LogWarning($"[AI] Failed loading fallback countermeasure catalog: {ex.Message}");
            }
        }
    }
}
