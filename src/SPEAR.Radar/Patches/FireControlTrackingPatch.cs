#nullable disable
using System;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Radar.State;
using Unity.Entities;
using UnityEngine;

namespace SPEAR.Radar.Patches
{
    /// <summary>
    /// Evaluates active FireControlRadar tracks against clutter, Doppler notch, multipath,
    /// wave-crest shadowing, and weather with class-scaled time-based coast memory.
    /// Pitfall #12: NEVER removes targets from _associatedTargets; slaved CW illuminators
    /// (e.g., AN/SPG-62) pass straight through following their primary tracker.
    /// </summary>
    [HarmonyPatch(typeof(FireControlRadar), nameof(FireControlRadar.CalculateRawSensorContacts))]
    internal static class FireControlTrackingPatch
    {
        private static readonly AccessTools.FieldRef<FireControlRadar, UniRx.Subject<Entity>> RefSubscribers =
            AccessTools.FieldRefAccess<FireControlRadar, UniRx.Subject<Entity>>("_subscribersImpl");

        private delegate Entity CreateRadarTrackDelegate(
            SeaPower.Radar instance,
            SensorSystem.SensorType sensorType,
            ObjectBase target,
            Vector3 knownPosition,
            float rangeErrorInMeters,
            float bearingError);

        private static readonly CreateRadarTrackDelegate InvokeCreateRadarTrack =
            AccessTools.MethodDelegate<CreateRadarTrackDelegate>(
                AccessTools.Method(typeof(SeaPower.Radar), "CreateRadarTrack"));

        [HarmonyPrefix]
        private static bool Prefix(FireControlRadar __instance)
        {
            if (!RadarPlugin.IsActive || !RadarConfig.EnableFireControlTracking ||
                __instance?._parentRadarSystem == null || InvokeCreateRadarTrack == null)
                return true;

            SensorSystemRadar ssr = __instance._parentRadarSystem;
            if (ssr._type != SensorSystemRadar.RadarType.Targeting)
                return false;

            for (int num = ssr._associatedTargets.Count - 1; num >= 0; num--)
            {
                if (ssr._associatedTargets[num] == null)
                    ssr._associatedTargets.RemoveAt(num);
            }

            ssr._detectedObjects.Clear();
            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();
            Vector3 sensorPos = ssr.SensorPosition;
            var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
            if (world == null)
                return true;
            var subscribers = RefSubscribers != null ? RefSubscribers(__instance) : null;

            for (int i = 0; i < ssr._associatedTargets.Count; i++)
            {
                ObjectBase target = ssr._associatedTargets[i];
                if (target == null)
                    continue;

                bool hardFail = target._isUndetectable
                    || target.isSubmerged()
                    || !__instance.IsDetectableTarget_Unconditional(target)
                    || !__instance.IsDetectableTarget_Conditional(target);

                if (hardFail)
                {
                    RadarStateManager.EvaluateFcrCoast(ssr, target, in profile, false, hardFailure: true, out _);
                    RadarStateManager.ClearTrackEval(ssr, target);
                    RadarStateManager.UpdateSelectedContactCoastFlag(ssr, target, false);
                    continue;
                }

                bool bypassPropagation = RadarPropagationPatch.ShouldBypassRadar(ssr, in profile)
                    || RadarStateManager.IsFriendlyTarget(__instance._homeObject, target)
                    || target._sensorData == null;

                if (!bypassPropagation)
                {
                    RadarEvalSnapshot snap = RadarEvalScope.Push(
                        ssr,
                        in profile,
                        target,
                        sensorPos,
                        in env,
                        useInstantWaveShadow: true,
                        skipTargetPropagation: false,
                        vanillaSeaStateApplied: false);
                    float maxRangeUnity;
                    bool hardAntennaBlind;
                    try
                    {
                        maxRangeUnity = RadarCalculator.GetFCRDetectionRange(
                            sensorPos,
                            target._sensorData._maxRCS,
                            ssr,
                            target);
                        // Capture hard antenna blind flag BEFORE Pop restores the outer scope!
                        hardAntennaBlind = RadarEvalScope.HadLastEval && RadarEvalScope.LastIsHardAntennaBlind;
                    }
                    finally
                    {
                        RadarEvalScope.Pop(in snap);
                    }

                    float distUnity = (target.transform.position - sensorPos).magnitude;
                    bool detected = !hardAntennaBlind && distUnity <= maxRangeUnity;
                    bool keepAlive = RadarStateManager.EvaluateFcrCoast(
                        ssr, target, in profile, detected, hardFailure: hardAntennaBlind, out bool isCoasting);
                    RadarStateManager.UpdateSelectedContactCoastFlag(ssr, target, isCoasting);

                    if (!keepAlive)
                    {
                        RadarStateManager.ClearTrackEval(ssr, target);
                        continue;
                    }
                }

                float rangeError = 0f;
                float bearingError = 0f;
                if (ssr.CurrentDamageType > DamageValues.DamageType.No)
                {
                    if (ssr.CurrentDamageType == DamageValues.DamageType.Light) { rangeError = 5f; bearingError = 5f; }
                    else if (ssr.CurrentDamageType == DamageValues.DamageType.Medium) { rangeError = 10f; bearingError = 10f; }
                    else if (ssr.CurrentDamageType == DamageValues.DamageType.Severe) { rangeError = 20f; bearingError = 15f; }
                    else if (ssr.CurrentDamageType == DamageValues.DamageType.Destroyed) { rangeError = 115f; bearingError = 20f; }
                    rangeError *= 1851.9999f;
                }

                Entity entity = InvokeCreateRadarTrack(__instance, SensorSystem.SensorType.FCR, target, target.transform.position, rangeError, bearingError);
                world.EntityManager.AddComponentData(entity, new IncomingSignalData
                {
                    _sensorType = SensorSystem.SensorType.FCR,
                    _contactType = "RadarContact",
                    _incomingSignalValue = ssr._radar._rp._gain
                });
                if (target.isWeapon())
                {
                    world.EntityManager.AddComponentData(entity, default(ClassInformation));
                    if (target._taskforce != null)
                        world.EntityManager.AddComponentData(entity, new DetectedSide(target._taskforce.Entity));
                }
                subscribers?.OnNext(entity);
            }

            return false;
        }
    }
}
