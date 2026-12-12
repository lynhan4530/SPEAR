#nullable disable
using System;
using System.Reflection;
using DynamicIrMod.Thermal;
using DynamicIrMod.UI;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Overhauls SensorSystemVisual when _systemType == SystemType.SensorInfrared:
    /// lifts the 15 nmi * MaxRangeMultiplier ceiling and computes physical dual-band
    /// MWIR/LWIR detection range while keeping visual and radar sensors 100% untouched.
    /// </summary>
    internal static class IrstSensorPatch
    {
        private static readonly AccessTools.FieldRef<SensorSystemVisual, float> AbsoluteMaxRangeSqRef =
            AccessTools.FieldRefAccess<SensorSystemVisual, float>("_absoluteMaxRangeSq");

        [ThreadStatic]
        private static SensorSystemVisual _activeIrSensor;

        [ThreadStatic]
        private static bool _isDetectionScan;

        private struct IrScanContextState
        {
            public SensorSystemVisual PreviousSensor;
            public bool PreviousIsDetectionScan;
        }

        [HarmonyPatch(typeof(SensorSystemVisual), nameof(SensorSystemVisual.LoadFromInI))]
        private static class LoadFromIniPatch
        {
            private static void Postfix(SensorSystemVisual __instance)
            {
                if (__instance == null || !ThermalProfileCatalog.IsKnownInfraredSystem(__instance))
                    return;

                if (__instance._systemType != BaseSystem.SystemType.SensorInfrared)
                {
                    __instance._systemType = BaseSystem.SystemType.SensorInfrared;
                }

                IrSensorProfile profile = ThermalProfileCatalog.GetOrCreateSensorProfile(__instance);
                float liftedSq = profile.LiftedMaxRangeUnity * profile.LiftedMaxRangeUnity;
                if (liftedSq > AbsoluteMaxRangeSqRef(__instance))
                {
                    AbsoluteMaxRangeSqRef(__instance) = liftedSq;
                }
            }
        }

        [HarmonyPatch(typeof(SensorSystemVisual), nameof(SensorSystemVisual.CheckObjectDetection))]
        private static class CheckObjectDetectionContextPatch
        {
            private static void Prefix(SensorSystemVisual __instance, out IrScanContextState __state)
            {
                __state = new IrScanContextState
                {
                    PreviousSensor = _activeIrSensor,
                    PreviousIsDetectionScan = _isDetectionScan
                };
                if (DynamicIrConfig.EnableDynamicIR
                    && DynamicIrConfig.EnableIrstOverhaul
                    && __instance != null
                    && __instance._systemType == BaseSystem.SystemType.SensorInfrared)
                {
                    _activeIrSensor = __instance;
                    _isDetectionScan = true;
                }
            }

            private static void Finalizer(IrScanContextState __state)
            {
                _activeIrSensor = __state.PreviousSensor;
                _isDetectionScan = __state.PreviousIsDetectionScan;
            }
        }

        [HarmonyPatch(
            typeof(SensorSystemVisual),
            nameof(SensorSystemVisual.GetRange),
            new[] { typeof(ObjectBase), typeof(ObjectBase.SensorRangeOptions) })]
        private static class GetRangeContextPatch
        {
            private static void Prefix(SensorSystemVisual __instance, out IrScanContextState __state)
            {
                __state = new IrScanContextState
                {
                    PreviousSensor = _activeIrSensor,
                    PreviousIsDetectionScan = _isDetectionScan
                };
                if (DynamicIrConfig.EnableDynamicIR
                    && DynamicIrConfig.EnableIrstOverhaul
                    && __instance != null
                    && __instance._systemType == BaseSystem.SystemType.SensorInfrared)
                {
                    _activeIrSensor = __instance;
                    _isDetectionScan = false;
                }
            }

            private static void Finalizer(IrScanContextState __state)
            {
                _activeIrSensor = __state.PreviousSensor;
                _isDetectionScan = __state.PreviousIsDetectionScan;
            }
        }

        [HarmonyPatch]
        private static class CalculateVisualRangeFromPositionPatch
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.Method(
                    typeof(SensorUtils),
                    "CalculateVisualRangeFromPosition",
                    new[]
                    {
                        typeof(Vector3),
                        typeof(ObjectBase),
                        typeof(float),
                        typeof(float).MakeByRefType(),
                        typeof(bool),
                        typeof(bool),
                        typeof(bool),
                        typeof(SensorEcho)
                    });
            }

            private static bool Prefix(
                Vector3 ownPosition,
                ObjectBase targetObject,
                float nightVisionLevel,
                ref float rcs,
                bool useIrLevels,
                bool ignoreClouds,
                ref float __result)
            {
                if (!useIrLevels || !DynamicIrConfig.EnableDynamicIR || !DynamicIrConfig.EnableIrstOverhaul)
                    return true;

                SensorSystemVisual sensor = _activeIrSensor;
                if (sensor == null || sensor._systemType != BaseSystem.SystemType.SensorInfrared)
                    return true;

                if (!ThermalProfileCatalog.IsCoveredTarget(targetObject))
                    return true;

                IrSensorProfile sensorProfile = ThermalProfileCatalog.GetOrCreateSensorProfile(sensor);
                ThermalBreakdown breakdown = TargetThermalEngine.EvaluateTarget(targetObject, ownPosition);

                float observerAltM = Mathf.Max(0f, ownPosition.y * ThermalPhysicsMath.UnityToMeters);
                Vector3 targetPos = targetObject.getUnityPosition();
                float targetAltM = Mathf.Max(0f, targetPos.y * ThermalPhysicsMath.UnityToMeters);

                float envFactor = 1.0f;
                bool isLookDown = false;
                bool sunGlareActive = false;
                bool gameWillApplyLookDown = false;

                if (DynamicIrConfig.EnableEnvironmentalEffects)
                {
                    isLookDown = sensor.IsInLookDown(sensor.SensorPosition, targetObject, visual: true);
                    bool flag2 = _isDetectionScan
                        ? ((targetObject is Vessel || targetObject is Submarine)
                            ? (Mathf.Abs(targetObject._velocityInKnots) > 1f)
                            : (sensor._baseObject != null && sensor._baseObject.IsAirUnit))
                        : ((targetObject is Vessel || targetObject is Submarine)
                            || (sensor._baseObject != null && sensor._baseObject.IsAirUnit));
                    gameWillApplyLookDown = flag2 && isLookDown;

                    float slantDistM = (targetPos - ownPosition).magnitude * ThermalPhysicsMath.UnityToMeters;
                    float lookDownSin = observerAltM > targetAltM
                        ? Mathf.Clamp01((observerAltM - targetAltM) / Mathf.Max(500f, slantDistM))
                        : 0f;

                    TargetThermalEngine.SampleIrEnvironment(ownPosition, targetPos, out float sunlight, out float cosSun, out bool sunObscured);
                    envFactor = ThermalPhysicsMath.ComputeIrEnvironmentFactor(
                        sensorProfile.BackgroundRejection,
                        sensorProfile.MwirWeight,
                        sunlight,
                        isLookDown,
                        lookDownSin,
                        cosSun,
                        sunObscured,
                        out sunGlareActive);
                }

                float rangeNM = ThermalPhysicsMath.ComputeIrstRangeNM(
                    in sensorProfile,
                    in breakdown,
                    observerAltM,
                    targetAltM,
                    envFactor);

                float rawUnity = rangeNM * ThermalPhysicsMath.NMToUnity;
                float envRangeUnity = SensorUtils.ModifyVisualIdentificationRangeByEnvironmentalConditions(
                    targetObject,
                    nightVisionLevel,
                    ownPosition,
                    targetPos,
                    rawUnity,
                    submarineMastsDetection: false,
                    useIrLevels: true,
                    ignoreClouds: ignoreClouds);

                // SensorSystemVisual multiplies the returned base range by _maxRangeMultiplier (and by
                // _lookDownMultiplier when gameWillApplyLookDown is true); normalize both so the final
                // effective range matches envRangeUnity cleanly with zero double-penalty.
                float denom = Mathf.Max(0.01f, sensor._maxRangeMultiplier);
                if (gameWillApplyLookDown && sensor._lookDownMultiplier > 0.05f)
                {
                    denom *= sensor._lookDownMultiplier;
                }
                __result = envRangeUnity / denom;
                rcs = breakdown.SeekerScaling;

                if (DynamicIrOverlay.IsVisible
                    && _isDetectionScan
                    && sensor._baseObject != null
                    && targetObject._taskforce != sensor._baseObject._taskforce)
                {
                    float distNM = (targetPos - ownPosition).magnitude * ThermalPhysicsMath.UnityToNM;
                    DynamicIrOverlay.RecordTelemetry(
                        sensor._systemName ?? "IR",
                        targetObject.Name != null ? targetObject.Name.Value : targetObject.name,
                        distNM,
                        envRangeUnity * ThermalPhysicsMath.UnityToNM,
                        breakdown.AspectDeg,
                        breakdown.Mach,
                        breakdown.IsAfterburner || (targetObject is Missile && breakdown.IsMotorBurning),
                        breakdown.SeekerScaling,
                        breakdown.FireUnits >= 0.25f,
                        isLookDown,
                        sunGlareActive);
                }

                return false;
            }
        }
    }
}
