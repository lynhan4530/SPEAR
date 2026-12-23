#nullable disable
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SPEAR.CEC.Patches;
using SPEAR.Core;
using SPEAR.Game.Chaff;
using SPEAR.Radar.State;
using UnityEngine;

namespace SPEAR.Radar.Patches
{
    [HarmonyPatch]
    internal static class RadarPropagationPatch
    {
        internal static bool ShouldBypassRadar(SensorSystemRadar ssr, in RadarProfile profile)
        {
            if (profile.IsSlavedIlluminator
                || SPEAR.CEC.CecCapability.IsSyntheticDatalinkSensor(ssr)
                || SPEAR.CEC.CecCapability.IsNonAirSearchHelperSensor(ssr))
            {
                return true;
            }
            RadarParameters rp = ssr?._radar?._rp;
            if (rp != null && (rp._peakPower <= 0f || rp._maxRange <= 0f))
                return true;
            return RadarProfileCatalog.IsSyntheticOrNonRadarHelper(ssr?._systemName);
        }

        [HarmonyPatch(typeof(SearchRadar), "createRadarEchoes")]
        [HarmonyPrefix]
        private static void SearchRadarPrefix(SearchRadar __instance, out RadarEvalSnapshot __state)
        {
            if (!RadarPlugin.IsActive || __instance?._parentRadarSystem == null)
            {
                __state = RadarEvalScope.Capture();
                return;
            }

            SensorSystemRadar ssr = __instance._parentRadarSystem;
            // Pitfall #15: Resolve RadarProfile and EnvironmentSnapshot ONCE per sweep (0 lookup in loop).
            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();
            bool skipRadar = ShouldBypassRadar(ssr, in profile);
            __state = RadarEvalScope.Push(
                ssr,
                in profile,
                null,
                ssr.SensorPosition,
                in env,
                useInstantWaveShadow: true,
                skipTargetPropagation: skipRadar);
        }

        [HarmonyPatch(typeof(SearchRadar), "createRadarEchoes")]
        [HarmonyFinalizer]
        private static void SearchRadarFinalizer(RadarEvalSnapshot __state)
        {
            RadarEvalScope.Pop(in __state);
        }

        [HarmonyPatch(typeof(SensorSystemRadar), "GetRangeInternal")]
        [HarmonyPrefix]
        private static void GetRangeInternalPrefix(
            SensorSystemRadar __instance,
            ObjectBase targetObject,
            ObjectBase.SensorRangeOptions options,
            bool boundOnly,
            out RadarEvalSnapshot __state)
        {
            if (!RadarPlugin.IsActive || __instance == null)
            {
                __state = RadarEvalScope.Capture();
                return;
            }

            RadarProfile profile = RadarStateManager.ResolveProfile(__instance);
            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();

            // Pitfall #6, #10, #11: Capture true unflattened SensorPosition, use smooth wave duty cycle
            // so UI firing rings never strobe to 0 nm, and isolate in-flight missile uplink/SARH checks.
            bool skip = boundOnly
                || options.IgnoreLookdownPenalty
                || HandoffPatch.IsCheckingRadioConnection
                || targetObject == null
                || ShouldBypassRadar(__instance, in profile)
                || RadarStateManager.IsFriendlyTarget(__instance._baseObject, targetObject);

            __state = RadarEvalScope.Push(
                __instance,
                in profile,
                targetObject,
                __instance.SensorPosition,
                in env,
                useInstantWaveShadow: false,
                skipTargetPropagation: skip,
                vanillaSeaStateApplied: false,
                isRangeEstimate: true);
        }

        [HarmonyPatch(typeof(SensorSystemRadar), "GetRangeInternal")]
        [HarmonyPostfix]
        private static void GetRangeInternalPostfix(
            bool boundOnly,
            ref SensorSystem.SensorDistanceData __result)
        {
            if (!RadarPlugin.IsActive || boundOnly)
                return;

            if (RadarEvalScope.HadLastEval && RadarEvalScope.LastIsZenithBlind && __result.Distance <= 1e-3f)
            {
                __result.Issue = SensorSystem.SensorIssue.MaxAlt;
                return;
            }

            // Clear vanilla's spurious LookDown issue flag when modern PD/AESA has minimal loss.
            if (__result.Issue == SensorSystem.SensorIssue.LookDown &&
                RadarEvalScope.HadLastEval &&
                !RadarEvalScope.LastIsNotched &&
                RadarEvalScope.LastLookdownMult >= 0.92f)
            {
                __result.Issue = SensorSystem.SensorIssue.None;
            }
        }

        [HarmonyPatch(typeof(SensorSystemRadar), "GetRangeInternal")]
        [HarmonyFinalizer]
        private static void GetRangeInternalFinalizer(RadarEvalSnapshot __state)
        {
            RadarEvalScope.Pop(in __state);
        }

        [HarmonyPatch(
            typeof(WeaponSystem),
            nameof(WeaponSystem.CheckTargetIsDetectableByRadar),
            new[] { typeof(SensorSystemRadar), typeof(ObjectBase), typeof(ObjectBase.SensorRangeOptions) })]
        [HarmonyPrefix]
        private static void CheckTargetDetectablePrefix(
            SensorSystemRadar ssr,
            ObjectBase targetObject,
            ObjectBase.SensorRangeOptions options,
            out RadarEvalSnapshot __state)
        {
            if (!RadarPlugin.IsActive || ssr == null)
            {
                __state = RadarEvalScope.Capture();
                return;
            }

            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();
            bool skip = options.IgnoreLookdownPenalty
                || HandoffPatch.IsCheckingRadioConnection
                || targetObject == null
                || ShouldBypassRadar(ssr, in profile)
                || RadarStateManager.IsFriendlyTarget(ssr._baseObject, targetObject);

            __state = RadarEvalScope.Push(
                ssr,
                in profile,
                targetObject,
                ssr.SensorPosition,
                in env,
                useInstantWaveShadow: false,
                skipTargetPropagation: skip);
        }

        [HarmonyPatch(
            typeof(WeaponSystem),
            nameof(WeaponSystem.CheckTargetIsDetectableByRadar),
            new[] { typeof(SensorSystemRadar), typeof(ObjectBase), typeof(ObjectBase.SensorRangeOptions) })]
        [HarmonyFinalizer]
        private static void CheckTargetDetectableFinalizer(RadarEvalSnapshot __state)
        {
            RadarEvalScope.Pop(in __state);
        }

        [HarmonyPatch]
        internal static class CreateRadarEchoSensorScope
        {
            private static MethodBase TargetMethod()
            {
                MethodInfo[] methods = typeof(RadarCalculator).GetMethods(
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m.Name != nameof(RadarCalculator.createRadarEcho))
                        continue;
                    ParameterInfo[] ps = m.GetParameters();
                    for (int j = 0; j < ps.Length; j++)
                    {
                        if (ps[j].ParameterType == typeof(SensorSystemRadar))
                            return m;
                    }
                }
                return null;
            }

            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(
                ObjectBase potentialContact,
                SensorSystemRadar radarSystem,
                ObjectBase.SensorRangeOptions options,
                out RadarEvalSnapshot __state)
            {
                if (!RadarPlugin.IsActive || radarSystem == null)
                {
                    __state = RadarEvalScope.Capture();
                    return;
                }

                // If already inside an enclosing scope for this radar (e.g. GetRangeInternal / CheckTargetIsDetectableByRadar),
                // keep the enclosing TrueSensorPos & flags intact; otherwise push a fresh scope for direct 7-param callers.
                if (RadarEvalScope.CurrentRadar == radarSystem)
                {
                    __state = RadarEvalScope.Capture();
                    RadarEvalScope.CurrentTarget = potentialContact;
                    return;
                }

                RadarProfile profile = RadarStateManager.ResolveProfile(radarSystem);
                EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();
                bool skip = options.IgnoreLookdownPenalty
                    || HandoffPatch.IsCheckingRadioConnection
                    || potentialContact == null
                    || ShouldBypassRadar(radarSystem, in profile)
                    || RadarStateManager.IsFriendlyTarget(radarSystem._baseObject, potentialContact);

                __state = RadarEvalScope.Push(
                    radarSystem,
                    in profile,
                    potentialContact,
                    radarSystem.SensorPosition,
                    in env,
                    useInstantWaveShadow: false,
                    skipTargetPropagation: skip);
            }

            [HarmonyFinalizer]
            private static void Finalizer(RadarEvalSnapshot __state)
            {
                bool hadEval = RadarEvalScope.HadLastEval;
                float lastMult = RadarEvalScope.LastLookdownMult;
                bool lastNotch = RadarEvalScope.LastIsNotched;
                bool lastHardBlind = RadarEvalScope.LastIsHardAntennaBlind;
                bool lastZenithBlind = RadarEvalScope.LastIsZenithBlind;
                RadarEvalScope.Pop(in __state);
                if (hadEval)
                {
                    RadarEvalScope.HadLastEval = true;
                    RadarEvalScope.LastLookdownMult = lastMult;
                    RadarEvalScope.LastIsNotched = lastNotch;
                    RadarEvalScope.LastIsHardAntennaBlind = lastHardBlind;
                    RadarEvalScope.LastIsZenithBlind = lastZenithBlind;
                }
            }
        }

        [HarmonyPatch]
        internal static class CreateRadarEchoScope
        {
            private static MethodBase TargetMethod()
            {
                MethodInfo[] methods = typeof(RadarCalculator).GetMethods(
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m.Name != nameof(RadarCalculator.createRadarEcho))
                        continue;
                    ParameterInfo[] ps = m.GetParameters();
                    for (int j = 0; j < ps.Length; j++)
                    {
                        if (ps[j].ParameterType == typeof(Globals.Frequency) && ps[j].Name == "frequency")
                            return m;
                    }
                }
                return null;
            }

            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(ObjectBase potentialContact, out RadarEvalSnapshot __state)
            {
                __state = RadarEvalScope.Capture();
                // Pitfall #1: ActiveRadarSeeker calls createRadarEcho with NO SensorSystemRadar -> do NOTHING!
                if (!RadarPlugin.IsActive || RadarEvalScope.CurrentRadar == null)
                    return;

                RadarEvalScope.CurrentTarget = potentialContact;
                // Pitfall #2: createRadarEcho applies vanilla's (1 - 0.05 * SeaState) on vessels/surfaced subs.
                RadarEvalScope.VanillaSeaStateApplied = true;
            }

            [HarmonyFinalizer]
            private static void Finalizer(RadarEvalSnapshot __state)
            {
                bool hadEval = RadarEvalScope.HadLastEval;
                float lastMult = RadarEvalScope.LastLookdownMult;
                bool lastNotch = RadarEvalScope.LastIsNotched;
                bool lastHardBlind = RadarEvalScope.LastIsHardAntennaBlind;
                bool lastZenithBlind = RadarEvalScope.LastIsZenithBlind;
                RadarEvalScope.Pop(in __state);
                if (hadEval)
                {
                    RadarEvalScope.HadLastEval = true;
                    RadarEvalScope.LastLookdownMult = lastMult;
                    RadarEvalScope.LastIsNotched = lastNotch;
                    RadarEvalScope.LastIsHardAntennaBlind = lastHardBlind;
                    RadarEvalScope.LastIsZenithBlind = lastZenithBlind;
                }
            }
        }

        [HarmonyPatch]
        internal static class GetFcrDetectionRangeScope
        {
            private static MethodBase TargetMethod()
            {
                MethodInfo[] methods = typeof(RadarCalculator).GetMethods(
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo m = methods[i];
                    if (m.Name != nameof(RadarCalculator.GetFCRDetectionRange))
                        continue;
                    ParameterInfo[] ps = m.GetParameters();
                    for (int j = 0; j < ps.Length; j++)
                    {
                        if (ps[j].ParameterType == typeof(SensorSystemRadar))
                            return m;
                    }
                }
                return null;
            }

            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(
                Vector3 sourcePosition,
                SensorSystemRadar radarSystem,
                ObjectBase targetObject,
                ObjectBase.SensorRangeOptions options,
                out RadarEvalSnapshot __state)
            {
                if (!RadarPlugin.IsActive || radarSystem == null)
                {
                    __state = RadarEvalScope.Capture();
                    return;
                }

                bool preserveInstant = RadarEvalScope.CurrentRadar == radarSystem && RadarEvalScope.UseInstantWaveShadow;
                bool preserveRangeEst = RadarEvalScope.CurrentRadar == radarSystem && RadarEvalScope.IsRangeEstimate;
                RadarProfile profile = RadarStateManager.ResolveProfile(radarSystem);
                EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot();
                bool skip = options.IgnoreLookdownPenalty
                    || HandoffPatch.IsCheckingRadioConnection
                    || targetObject == null
                    || ShouldBypassRadar(radarSystem, in profile)
                    || RadarStateManager.IsFriendlyTarget(radarSystem._baseObject, targetObject);

                // Pitfall #2 & #11: GetFCRDetectionRange does NOT apply vanilla's sea-state factor;
                // prefer true unflattened radarSystem.SensorPosition when mount exists.
                Vector3 truePos = radarSystem._mountObject != null ? radarSystem.SensorPosition : sourcePosition;
                __state = RadarEvalScope.Push(
                    radarSystem,
                    in profile,
                    targetObject,
                    truePos,
                    in env,
                    useInstantWaveShadow: preserveInstant,
                    skipTargetPropagation: skip,
                    vanillaSeaStateApplied: false,
                    isRangeEstimate: preserveRangeEst);
            }

            [HarmonyFinalizer]
            private static void Finalizer(RadarEvalSnapshot __state)
            {
                bool hadEval = RadarEvalScope.HadLastEval;
                float lastMult = RadarEvalScope.LastLookdownMult;
                bool lastNotch = RadarEvalScope.LastIsNotched;
                bool lastHardBlind = RadarEvalScope.LastIsHardAntennaBlind;
                bool lastZenithBlind = RadarEvalScope.LastIsZenithBlind;
                RadarEvalScope.Pop(in __state);
                if (hadEval)
                {
                    RadarEvalScope.HadLastEval = true;
                    RadarEvalScope.LastLookdownMult = lastMult;
                    RadarEvalScope.LastIsNotched = lastNotch;
                    RadarEvalScope.LastIsHardAntennaBlind = lastHardBlind;
                    RadarEvalScope.LastIsZenithBlind = lastZenithBlind;
                }
            }
        }

        [HarmonyPatch(typeof(RadarCalculator), "ApplyJammingToDetectionRange")]
        internal static class ApplyJammingPropagationPatch
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(ref float maxDetectionRangeMeter)
            {
                if (!RadarPlugin.IsActive ||
                    RadarEvalScope.CurrentRadar == null ||
                    RadarEvalScope.CurrentTarget == null ||
                    RadarEvalScope.SkipTargetPropagation ||
                    RadarStateManager.IsFriendlyTarget(RadarEvalScope.CurrentRadar._baseObject, RadarEvalScope.CurrentTarget))
                {
                    return;
                }

                ObjectBase target = RadarEvalScope.CurrentTarget;
                EnvironmentSnapshot env = RadarEvalScope.CurrentEnv;

                // Pitfall #2 & #3: Undo vanilla's (1 - 0.05 * SeaState) ONLY when EnableSurfaceSeaClutter is active
                // and createRadarEcho actually applied it, and NEVER on submerged periscope submarines (vanilla skipped them!).
                if (RadarConfig.EnableSurfaceSeaClutter && RadarEvalScope.VanillaSeaStateApplied && env.SeaState > 1)
                {
                    bool vanillaApplied = target is Vessel ||
                        (target is Submarine sub && !sub.IsSubmerged.Value);
                    if (vanillaApplied)
                    {
                        float vanillaFactor = 1f - 0.05f * env.SeaState;
                        if (vanillaFactor > 0.05f)
                            maxDetectionRangeMeter /= vanillaFactor;
                    }
                }

                RadarEvalScope.UnadjustedFreeSpaceRangeMeters = maxDetectionRangeMeter;
            }

            // Pitfall #4: Priority.Last Postfix still executes even when SPEAR.EW's Prefix returns false!
            [HarmonyPostfix]
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(float rcs, ref float __result)
            {
                if (!RadarPlugin.IsActive ||
                    RadarEvalScope.CurrentRadar == null ||
                    RadarEvalScope.CurrentTarget == null ||
                    RadarEvalScope.SkipTargetPropagation ||
                    RadarStateManager.IsFriendlyTarget(RadarEvalScope.CurrentRadar._baseObject, RadarEvalScope.CurrentTarget))
                {
                    return;
                }

                float r0 = RadarEvalScope.UnadjustedFreeSpaceRangeMeters;
                float rJam = __result;
                if (r0 <= 1e-3f || rJam <= 1e-3f)
                    return;

                SensorSystemRadar ssr = RadarEvalScope.CurrentRadar;
                ObjectBase target = RadarEvalScope.CurrentTarget;
                RadarTargetDomain domain = RadarStateManager.ClassifyTargetDomain(target);
                if (domain == RadarTargetDomain.NonCombat)
                    return;

                Vector3 sPos = RadarEvalScope.TrueSensorPos;
                Vector3 tPos = target.transform.position;
                Vector3 tVel = target.UnityVelocityVector;
                float terrainAltU = target.TerrainHeightInUnity;
                bool isOverLand = terrainAltU > 0f;

                // Pitfall #7: Use transform.position.y - SurfaceHeightInUnity (NEVER AltitudeOverClutter!).
                float targetAslM = Mathf.Max(0f, (tPos.y - target.SurfaceHeightInUnity) * SpearUnits.MetersPerUnity);
                float targetMastM = Mathf.Max(0.5f, (target.VisibleAltitude - target.SurfaceHeightInUnity) * SpearUnits.MetersPerUnity);
                if (domain == RadarTargetDomain.SubmarinePeriscope && targetMastM < 2.0f)
                    targetMastM = 3.0f;

                int hostUid = ssr._baseObject != null ? ssr._baseObject.UniqueID : 0;
                bool isAirborneHost = ssr._baseObject != null && ssr._baseObject.IsAirUnit;
                Transform hostTf = ssr._baseObject != null ? ssr._baseObject.transform : null;
                Transform mountTf = ssr._mountObject != null ? ssr._mountObject.transform : hostTf;
                Vector3 hostFwd = hostTf != null ? hostTf.forward : Vector3.forward;
                Vector3 hostUp = hostTf != null ? hostTf.up : Vector3.up;
                Vector3 mountFwd = mountTf != null ? mountTf.forward : hostFwd;
                bool isMountRotatable = ssr._radar?._rp != null && ssr._radar._rp._mountRotatable;
                float nomBw = ssr._radar?._rp != null ? ssr._radar._rp._beamWidth : 1.5f;

                AntennaEval antennaEval = RadarAntennaMath.EvaluateAntennaGainAndElevation(
                    in RadarEvalScope.CurrentProfile,
                    new Vec3(sPos.x, sPos.y, sPos.z),
                    new Vec3(tPos.x, tPos.y, tPos.z),
                    new Vec3(hostFwd.x, hostFwd.y, hostFwd.z),
                    new Vec3(hostUp.x, hostUp.y, hostUp.z),
                    new Vec3(mountFwd.x, mountFwd.y, mountFwd.z),
                    isAirborneHost,
                    isMountRotatable,
                    ssr._horizontalViewArc.x,
                    ssr._horizontalViewArc.y,
                    ssr._verticalViewArc.y,
                    nomBw,
                    domain,
                    RadarEvalScope.IsRangeEstimate,
                    RadarConfig.EnableArrayScanLoss,
                    RadarConfig.EnableElevationEnvelope);

                RadarChaffEval chaffEval = RadarChaffEval.Neutral;
                if (ChaffCloudRegistry.EnableChaffClutter && ChaffCloudRegistry.PassiveSnapshotCount > 0)
                {
                    ChaffCloudRegistry.EnsurePruned();
                    if (ChaffCloudRegistry.PassiveSnapshotCount > 0)
                    {
                        Vector3 sVel = ssr._baseObject != null ? ssr._baseObject.UnityVelocityVector : Vector3.zero;
                        float rangeGateHalfM = RadarChaffMath.ResolveRangeGateHalfMeters(RadarEvalScope.CurrentProfile.SignalClass);
                        chaffEval = RadarChaffMath.EvaluateMonostatic(
                            in RadarEvalScope.CurrentProfile,
                            ChaffCloudRegistry.PassiveSnapshots,
                            ChaffCloudRegistry.PassiveSnapshotCount,
                            new Vec3(sPos.x, sPos.y, sPos.z),
                            new Vec3(sVel.x, sVel.y, sVel.z),
                            new Vec3(tPos.x, tPos.y, tPos.z),
                            new Vec3(tVel.x, tVel.y, tVel.z),
                            antennaEval.BroadenedBeamWidthDeg > 0.1f ? antennaEval.BroadenedBeamWidthDeg : nomBw,
                            rangeGateHalfM);
                    }
                }

                RadarPropagationResult res = RadarPropagationMath.Evaluate(
                    in RadarEvalScope.CurrentProfile,
                    in RadarEvalScope.CurrentEnv,
                    new Vec3(sPos.x, sPos.y, sPos.z),
                    new Vec3(tPos.x, tPos.y, tPos.z),
                    new Vec3(tVel.x, tVel.y, tVel.z),
                    targetAslM,
                    targetMastM,
                    terrainAltU,
                    rcs,
                    isOverLand,
                    domain,
                    hostUid,
                    target.UniqueID,
                    r0,
                    rJam,
                    RadarEvalScope.UseInstantWaveShadow,
                    RadarConfig.EnableLookdownAndDoppler,
                    RadarConfig.EnableMultipathAndWaveShadow,
                    RadarConfig.EnableSurfaceSeaClutter,
                    RadarConfig.EnableWeatherAttenuation,
                    in antennaEval,
                    in chaffEval);

                RadarEvalScope.HadLastEval = true;
                RadarEvalScope.LastLookdownMult = res.ClutterMultiplier;
                RadarEvalScope.LastIsNotched = res.IsNotched;
                RadarEvalScope.LastIsHardAntennaBlind = res.IsHardAntennaBlind;
                RadarEvalScope.LastIsZenithBlind = res.IsInZenithBlindCone;

                __result = res.FinalRangeMeters;

                float distNm = (tPos - sPos).magnitude * SpearUnits.NmiPerUnity;
                // Pitfall #60: Only live SearchRadar/FireControlRadar sweeps populate the track-eval cache
                // (isolates GetRangeInternal AND WeaponSystem.CheckTargetIsDetectableByRadar).
                if (RadarEvalScope.UseInstantWaveShadow && !RadarEvalScope.IsRangeEstimate)
                {
                    RadarStateManager.RecordTrackEval(
                        ssr,
                        target,
                        r0,
                        res.FinalRangeMeters,
                        distNm * 1852f,
                        antennaEval.BroadenedBeamWidthDeg,
                        rJam < r0 * 0.98f);
                }

                bool isCoasting = RadarStateManager.IsFcrCoasting(ssr, target);
                RadarStateManager.RecordTelemetry(ssr, target, domain, distNm, r0, rJam, in res, isCoasting);
            }
        }
    }
}
