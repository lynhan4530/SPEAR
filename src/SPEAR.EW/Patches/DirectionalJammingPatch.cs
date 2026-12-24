#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SPEAR.Game;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class DirectionalJammingPatch
    {
        private const float RadToDeg = 57.29578f;

        [HarmonyPatch(typeof(SearchRadar), "createRadarEchoes")]
        [HarmonyPrefix]
        private static void SearchRadarPrefix(SearchRadar __instance, out EwEvalSnapshot __state)
        {
            __state = EwEvalContext.Push(__instance?._parentRadarSystem, null, isSearchRadar: true, explicitIgnoreSelfScreening: false);
        }

        [HarmonyPatch(typeof(SearchRadar), "createRadarEchoes")]
        [HarmonyFinalizer]
        private static void SearchRadarFinalizer(EwEvalSnapshot __state)
        {
            EwEvalContext.Pop(in __state);
        }

        [HarmonyPatch(typeof(WeaponSystem), "FCRDetectionRange")]
        [HarmonyPrefix]
        private static void WeaponFcrPrefix(
            ObjectBase targetObject,
            ObjectBase.SensorRangeOptions options,
            out EwEvalSnapshot __state)
        {
            __state = EwEvalContext.Push(EwEvalContext.CurrentRadar, targetObject, isSearchRadar: false, options.IgnoreSelfScreeningJammers);
        }

        [HarmonyPatch(typeof(WeaponSystem), "FCRDetectionRange")]
        [HarmonyFinalizer]
        private static void WeaponFcrFinalizer(EwEvalSnapshot __state)
        {
            EwEvalContext.Pop(in __state);
        }

        [HarmonyPatch(typeof(SeapowerUI.MapUnitViewModel), "GetJammedRadarRangeNm")]
        [HarmonyPrefix]
        private static void MapGetJammedRadarRangePrefix(ObjectBase obj, out EwEvalSnapshot __state)
        {
            SensorSystemRadar bestRadar = null;
            if (obj?._obp != null)
            {
                float bestRange = -1f;
                var airSearch = obj._obp._airSearchRadars;
                if (airSearch != null && airSearch.Count > 0)
                {
                    for (int i = 0; i < airSearch.Count; i++)
                    {
                        SensorSystemRadar r = airSearch[i];
                        if (r?._radar?._rp != null && r._radar._rp._maxRange > bestRange)
                        {
                            bestRange = r._radar._rp._maxRange;
                            bestRadar = r;
                        }
                    }
                }
                else
                {
                    var search = obj._obp._searchRadarSystems;
                    if (search != null)
                    {
                        for (int i = 0; i < search.Count; i++)
                        {
                            SensorSystemRadar r = search[i];
                            if (r?._radar?._rp != null && r._radar._rp._maxRange > bestRange)
                            {
                                bestRange = r._radar._rp._maxRange;
                                bestRadar = r;
                            }
                        }
                    }
                }
            }

            __state = EwEvalContext.Push(bestRadar, null, isSearchRadar: true, explicitIgnoreSelfScreening: false);
        }

        [HarmonyPatch(typeof(SeapowerUI.MapUnitViewModel), "GetJammedRadarRangeNm")]
        [HarmonyFinalizer]
        private static void MapGetJammedRadarRangeFinalizer(EwEvalSnapshot __state)
        {
            EwEvalContext.Pop(in __state);
        }

        [HarmonyPatch(typeof(ObjectBase), "GetSensorRange", new[]
        {
            typeof(ObjectBase),
            typeof(Ammunition),
            typeof(ObjectBase.SensorRangeOptions),
            typeof(bool)
        })]
        [HarmonyPrefix]
        private static void GetSensorRangePrefix(
            ObjectBase targetObject,
            Ammunition ammo,
            ref ObjectBase.SensorRangeOptions options)
        {
            if (!EwConfig.EnableMod || targetObject == null || ammo?._ap == null)
                return;

            AmmunitionParameters.GuidanceType g = ammo._ap.GuidanceTypeForTarget(targetObject);
            bool isNonRadarOrArm =
                g == AmmunitionParameters.GuidanceType.IRHoming ||
                g == AmmunitionParameters.GuidanceType.TVHoming ||
                g == AmmunitionParameters.GuidanceType.LaserHoming ||
                g == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                ammo._ap._secondaryPassiveRadarGuidanceType == AmmunitionParameters.SecondaryPassiveRadarGuidanceType.Full;

            if (isNonRadarOrArm && !ammo._ap._midCourseCorrection.AllowsLauncherGuidance)
            {
                options.IgnoreSelfScreeningJammers = true;
                options.IgnoreTargetJamming = true;
                options.IgnoreAllOffensiveJamming = true;
            }
        }

        [HarmonyPatch(typeof(ObjectBase), "AddEngagementIssues")]
        [HarmonyPostfix]
        private static void AddEngagementIssuesPostfix(
            ObjectBase __instance,
            ObjectBase targetObject,
            Ammunition ammo,
            AmmunitionParameters.GuidanceType guidanceType,
            ObjectBase.SensorRangeOptions options,
            ref ObjectBase.EstimatedSensorRangeData launchSensorLimit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDirectionalJamming)
                return;

            var issues = launchSensorLimit.EngagementIssues;
            if (issues == null || __instance == null || targetObject == null)
                return;

            if (guidanceType == AmmunitionParameters.GuidanceType.IRHoming ||
                guidanceType == AmmunitionParameters.GuidanceType.TVHoming ||
                guidanceType == AmmunitionParameters.GuidanceType.LaserHoming ||
                guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                EwTerminalState.IsAntiRadiationOrDualModeArm(ammo?._ap))
            {
                for (int i = issues.Count - 1; i >= 0; i--)
                {
                    if (issues[i] == ObjectBase.EngagementIssue.Jammed ||
                        issues[i] == ObjectBase.EngagementIssue.DefensiveJamming)
                    {
                        issues.RemoveAt(i);
                    }
                }
                return;
            }

            int jammedIdx = -1;
            for (int i = 0; i < issues.Count; i++)
            {
                if (issues[i] == ObjectBase.EngagementIssue.Jammed)
                {
                    jammedIdx = i;
                    break;
                }
            }
            if (jammedIdx < 0)
                return;

            Vector3 toTarget = targetObject.transform.position - __instance.transform.position;
            float targetSqr = toTarget.sqrMagnitude;
            if (targetSqr <= 1e-6f)
                return;

            Vector3 targetDir = toTarget / Mathf.Sqrt(targetSqr);

            float corridorThresholdDeg = 20f;
            var searchRadars = __instance._obp?._searchRadarSystems;
            if (searchRadars != null)
            {
                for (int i = 0; i < searchRadars.Count; i++)
                {
                    SensorSystemRadar r = searchRadars[i];
                    if (r != null && EwUnitStateManager.IsSensorEffectivelyOn(r) && r._radar?._rp != null)
                    {
                        CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: false);
                        if (meta != null && meta.Profile.Tier == RadarEccmTier.LegacyMechanical)
                            corridorThresholdDeg = 35f;
                        break;
                    }
                }
            }

            bool anyInCorridor = false;
            List<SensorSystemECM> jammers = __instance._ECMSystemsTryingToJamMe;
            if (jammers != null)
            {
                for (int i = 0; i < jammers.Count; i++)
                {
                    SensorSystemECM ecm = jammers[i];
                    if (EwReceiverModel.InPause(ecm) || !EwUnitStateManager.IsJammerRadiatingNoise(ecm) || !ecm.Jams.Value)
                        continue;

                    if (options.IgnoreTargetJamming && ecm._baseObject == targetObject)
                        continue;

                    ECMParameters.ECMType jType = ecm._ecm._ep._type;
                    if (jType != ECMParameters.ECMType.Offensive && jType != ECMParameters.ECMType.Universal)
                        continue;

                    if (EwUnitStateManager.GetEffectiveEaMode(ecm._baseObject) == AirborneEaMode.C2Attack ||
                        !EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(ecm, ecm._baseObject,
                            __instance.transform.position, out var face, out _, out _, out _)) continue;
                    Vector3 toJammer = face.SensorPosition - __instance.transform.position;
                    float jamSqr = toJammer.sqrMagnitude;
                    if (jamSqr <= 1e-6f)
                    {
                        anyInCorridor = true;
                        break;
                    }

                    Vector3 jamDir = toJammer / Mathf.Sqrt(jamSqr);
                    float dot = Mathf.Clamp(Vector3.Dot(targetDir, jamDir), -1f, 1f);
                    float offAxisDeg = Mathf.Acos(dot) * RadToDeg;
                    if (offAxisDeg <= corridorThresholdDeg)
                    {
                        anyInCorridor = true;
                        break;
                    }

                    if (EwConfig.EnableEscortCoverBubbles &&
                        ecm._baseObject != null &&
                        ecm._baseObject._taskforce == targetObject._taskforce &&
                        EwMultiPodAndSurgeManager.IsDomainCompatibleForEscort(ecm._baseObject, targetObject) &&
                        EwMultiPodAndSurgeManager.TryGetEscortBubbleInfo(ecm, out float coverNm))
                    {
                        float distNm = Vector3.Distance(targetObject.transform.position, ecm.SensorPosition) / EscortAndSurgeMath.UnityPerNmi;
                        if (distNm < Math.Min(coverNm, EscortAndSurgeMath.TightFormationRadiusNm))
                        {
                            anyInCorridor = true;
                            break;
                        }
                    }
                }
            }

            if (!anyInCorridor)
            {
                for (int i = issues.Count - 1; i >= 0; i--)
                {
                    if (issues[i] == ObjectBase.EngagementIssue.Jammed)
                        issues.RemoveAt(i);
                }
            }
        }

        [HarmonyPatch(typeof(RadarCalculator), "createRadarEcho", new[]
        {
            typeof(Vector3),
            typeof(ObjectBase),
            typeof(SensorSystemRadar),
            typeof(SensorEcho),
            typeof(bool),
            typeof(ObjectBase.SensorRangeOptions),
            typeof(SensorEcho),
            typeof(float)
        }, new[]
        {
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Out,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal
        })]
        [HarmonyPrefix]
        private static void CreateRadarEchoSensorPrefix(
            ObjectBase potentialContact,
            SensorSystemRadar radarSystem,
            ObjectBase.SensorRangeOptions options,
            out EwEvalSnapshot __state)
        {
            bool isSearch = radarSystem != null && radarSystem._type != SensorSystemRadar.RadarType.Targeting;
            __state = EwEvalContext.Push(radarSystem, potentialContact, isSearch, options.IgnoreSelfScreeningJammers);
        }

        [HarmonyPatch(typeof(RadarCalculator), "createRadarEcho", new[]
        {
            typeof(Vector3),
            typeof(ObjectBase),
            typeof(SensorSystemRadar),
            typeof(SensorEcho),
            typeof(bool),
            typeof(ObjectBase.SensorRangeOptions),
            typeof(SensorEcho),
            typeof(float)
        }, new[]
        {
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Out,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal
        })]
        [HarmonyFinalizer]
        private static void CreateRadarEchoSensorFinalizer(EwEvalSnapshot __state)
        {
            EwEvalContext.Pop(in __state);
        }

        [HarmonyPatch(typeof(RadarCalculator), "GetFCRDetectionRange", new[]
        {
            typeof(Vector3),
            typeof(float),
            typeof(SensorSystemRadar),
            typeof(ObjectBase),
            typeof(ObjectBase.SensorRangeOptions)
        })]
        [HarmonyPrefix]
        private static void GetFcrDetectionRangePrefix(
            SensorSystemRadar radarSystem,
            ObjectBase targetObject,
            ObjectBase.SensorRangeOptions options,
            out EwEvalSnapshot __state)
        {
            __state = EwEvalContext.Push(radarSystem, targetObject, isSearchRadar: false, options.IgnoreSelfScreeningJammers);
        }

        [HarmonyPatch(typeof(RadarCalculator), "GetFCRDetectionRange", new[]
        {
            typeof(Vector3),
            typeof(float),
            typeof(SensorSystemRadar),
            typeof(ObjectBase),
            typeof(ObjectBase.SensorRangeOptions)
        })]
        [HarmonyFinalizer]
        private static void GetFcrDetectionRangeFinalizer(EwEvalSnapshot __state)
        {
            EwEvalContext.Pop(in __state);
        }

        [HarmonyPatch(typeof(RadarCalculator), "createRadarEcho", new[]
        {
            typeof(Vector3),
            typeof(ObjectBase),
            typeof(float),
            typeof(float),
            typeof(float),
            typeof(List<SensorSystemECM>),
            typeof(Globals.Frequency),
            typeof(Crew),
            typeof(SensorEcho),
            typeof(bool),
            typeof(float),
            typeof(bool),
            typeof(ObjectBase),
            typeof(bool),
            typeof(SensorEcho),
            typeof(RadarParameters),
            typeof(float)
        }, new[]
        {
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Out,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal
        })]
        [HarmonyPrefix]
        private static void CreateRadarEchoFullPrefix(
            ObjectBase potentialContact,
            ref bool ignoreSelfScreening,
            out EwEvalSnapshot __state)
        {
            __state = EwEvalContext.Push(EwEvalContext.CurrentRadar, potentialContact, EwEvalContext.IsSearchRadar, EwEvalContext.ExplicitIgnoreSelfScreening);

            if (EwConfig.EnableMod &&
                EwConfig.EnableSearchRadarSelfScreening &&
                EwEvalContext.IsSearchRadar &&
                !EwEvalContext.ExplicitIgnoreSelfScreening)
            {
                ignoreSelfScreening = false;
            }
        }

        [HarmonyPatch(typeof(RadarCalculator), "createRadarEcho", new[]
        {
            typeof(Vector3),
            typeof(ObjectBase),
            typeof(float),
            typeof(float),
            typeof(float),
            typeof(List<SensorSystemECM>),
            typeof(Globals.Frequency),
            typeof(Crew),
            typeof(SensorEcho),
            typeof(bool),
            typeof(float),
            typeof(bool),
            typeof(ObjectBase),
            typeof(bool),
            typeof(SensorEcho),
            typeof(RadarParameters),
            typeof(float)
        }, new[]
        {
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Out,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal,
            ArgumentType.Normal
        })]
        [HarmonyFinalizer]
        private static void CreateRadarEchoFullFinalizer(EwEvalSnapshot __state)
        {
            EwEvalContext.Pop(in __state);
        }

        [HarmonyPatch(typeof(RadarCalculator), "ApplyJammingToDetectionRange")]
        [HarmonyPrefix]
        private static bool ApplyJammingPrefix(
            float maxDetectionRangeMeter,
            float rcs,
            Vector3 sourcePosition,
            Globals.Frequency frequency,
            float peakPower,
            float gainFactor,
            List<SensorSystemECM> attackingJammers,
            Crew crew,
            float jamResistanceDb,
            ObjectBase selfScreeningTarget,
            ObjectBase ignoreJammersOwnedBy,
            bool ignoreSupportJammers,
            ref float __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableDirectionalJamming)
                return true;

            float jamResistance = SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(jamResistanceDb);

            SensorSystemRadar radar = EwEvalContext.CurrentRadar;
            ObjectBase target = EwEvalContext.CurrentTarget ?? selfScreeningTarget;
            ObjectBase radarHost = radar?._baseObject;

            RadarEwProfile profile;
            float beamWidth = 4.0f;
            if (radar?._radar?._rp != null)
            {
                RadarParameters rp = radar._radar._rp;
                CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, radar._type == SensorSystemRadar.RadarType.Targeting);
                profile = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, jamResistance);
                beamWidth = rp._beamWidth > 0.1f ? rp._beamWidth : 1.0f;
            }
            else
            {
                profile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, jamResistance);
            }

            float effJamResistance = Math.Max(jamResistance, profile.BaseJamResistance);
            RadarEnergyMode radarMode = EwUnitStateManager.GetEffectiveRadarMode(radarHost, radar, in profile);

            bool hasTargetDir = false;
            Vector3 targetDir = Vector3.zero;
            if (target != null)
            {
                Vector3 delta = target.transform.position - sourcePosition;
                float sqrMag = delta.sqrMagnitude;
                if (sqrMag > 1e-6f)
                {
                    targetDir = delta / Mathf.Sqrt(sqrMag);
                    hasTargetDir = true;
                }
            }

            double supportNoiseFactor = 0.0;
            double escortSsjNoise = 0.0;
            bool targetInJamCorridor = false;
            int activeJammerCount = 0;
            double dominantNoise = 0.0;
            float dominantBearingDeg = 0f;

            if (!ignoreSupportJammers && attackingJammers != null)
            {
                for (int i = 0; i < attackingJammers.Count; i++)
                {
                    SensorSystemECM jammer = attackingJammers[i];
                    if (jammer == null || EwReceiverModel.InPause(jammer) || !EwUnitStateManager.IsJammerRadiatingNoise(jammer) || !jammer.Jams.Value || jammer._mountObject == null)
                        continue;

                    ObjectBase jamHost = jammer._baseObject;
                    if ((ignoreJammersOwnedBy != null && jamHost == ignoreJammersOwnedBy) ||
                        (selfScreeningTarget != null && jamHost == selfScreeningTarget))
                        continue;

                    float radarShare = C2AttackMath.GetRadarEaPowerMultiplier(EwUnitStateManager.GetEffectiveEaMode(jamHost));
                    if (radarShare <= 0 || !EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(jammer, jamHost,
                        sourcePosition, out var face, out var ep, out _, out _)) continue;
                    if (!ep._frequencies.Contains(frequency))
                        continue;

                    CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                    EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                    EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                    float effResidual = EwPhysicsMath.ComputeEffectiveEccmResidual(
                        SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb),
                        effJamResistance, arch);
                    if (effResidual <= 0f)
                        continue;

                    Vector3 toJammer = face.SensorPosition - sourcePosition;
                    float jamDistSq = toJammer.sqrMagnitude;
                    float offAxisDeg = 0f;
                    float angAtten;
                    if (hasTargetDir && jamDistSq > 1e-6f)
                    {
                        Vector3 jamDir = toJammer / Mathf.Sqrt(jamDistSq);
                        float dot = Mathf.Clamp(Vector3.Dot(targetDir, jamDir), -1f, 1f);
                        offAxisDeg = Mathf.Acos(dot) * RadToDeg;

                        if (EwConfig.Enable3DJammingVectors)
                        {
                            Vector3 toTargetDelta = target.transform.position - sourcePosition;
                            angAtten = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(
                                toTargetDelta.x, toTargetDelta.y, toTargetDelta.z,
                                toJammer.x, toJammer.y, toJammer.z,
                                beamWidth, in profile);
                        }
                        else
                        {
                            angAtten = EwPhysicsMath.ComputeAngularAttenuation(offAxisDeg, beamWidth, in profile);
                        }
                    }
                    else
                    {
                        angAtten = EwPhysicsMath.ComputeAngularAttenuation(0f, beamWidth, in profile);
                    }

                    float bandFactor = 1.0f;
                    if (EwConfig.EnableFiniteBandPower && ecmMeta != null)
                    {
                        bandFactor = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, jamHost, frequency, in ecmMeta.Profile);
                    }

                    float surgeMult = EwMultiPodAndSurgeManager.GetUnitSurgePowerMult(jamHost);
                    float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                        face, jamHost, in ecmProfile, sourcePosition, includeBankAnd3D: true, out float clampedPeakKw);
                    combinedMult *= radarShare;
                    if (EwConfig.EnableEscortCoverBubbles &&
                        target != null &&
                        jamHost != null &&
                        target != jamHost &&
                        target._taskforce == jamHost._taskforce &&
                        EwMultiPodAndSurgeManager.IsDomainCompatibleForEscort(jamHost, target) &&
                        EwMultiPodAndSurgeManager.TryGetEscortBubbleInfo(jammer, out float coverNm))
                    {
                        float targetToEscortNm = Vector3.Distance(target.transform.position, jammer.SensorPosition) / EscortAndSurgeMath.UnityPerNmi;
                        float sidelobeCoupling = EscortAndSurgeMath.ComputeEscortCoupling(targetToEscortNm, coverNm);
                        float tightCoupling = targetToEscortNm < coverNm
                            ? EscortAndSurgeMath.ComputeTightFormationCoupling(targetToEscortNm)
                            : 0f;
                        if (sidelobeCoupling > 0.001f || tightCoupling > 0.001f)
                        {
                            angAtten = EscortAndSurgeMath.ComputeEffectiveEscortAngularAtten(
                                angAtten, tightCoupling, sidelobeCoupling, in profile, surgeMult);
                            if (tightCoupling > 0.001f)
                            {
                                escortSsjNoise += EscortAndSurgeMath.ComputeEscortSelfScreenEquivalentPower(
                                    clampedPeakKw, ep._gainFactor, effResidual, bandFactor, tightCoupling, combinedMult);
                                targetInJamCorridor = true;
                            }
                        }
                    }

                    double noise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                        clampedPeakKw * combinedMult, ep._gainFactor, effResidual, bandFactor, angAtten, jamDistSq);

                    if (noise <= 0.0)
                        continue;

                    activeJammerCount++;
                    if (offAxisDeg <= 15f)
                        targetInJamCorridor = true;

                    if (noise > dominantNoise)
                    {
                        dominantNoise = noise;
                        if (jamDistSq > 1e-6f)
                        {
                            dominantBearingDeg = Mathf.Atan2(toJammer.x, toJammer.z) * RadToDeg;
                            if (dominantBearingDeg < 0f) dominantBearingDeg += 360f;
                        }
                    }

                    supportNoiseFactor = Globals._useCombinedJammers
                        ? supportNoiseFactor + noise
                        : Math.Max(supportNoiseFactor, noise);
                }
            }

            // Friendly Co-Band EMI
            double emiNoiseFactor = 0.0;
            string emiSourceName = string.Empty;
            if (EwConfig.EnableFriendlyCoBandEmi && !ignoreSupportJammers && radarHost != null && radarHost._taskforce != null)
            {
                List<SensorSystemECM> allActive = EwJammerRegistry.ActiveJammers;
                for (int i = 0; i < allActive.Count; i++)
                {
                    SensorSystemECM fj = allActive[i];
                    if (fj == null || EwReceiverModel.InPause(fj) || !EwUnitStateManager.IsSensorEffectivelyOn(fj) || fj._ecm == null)
                        continue;

                    ObjectBase fjHost = fj._baseObject;
                    if (fjHost == null || fjHost._taskforce != radarHost._taskforce)
                        continue;

                    if (EwUnitStateManager.GetEffectiveEaMode(fjHost) == AirborneEaMode.C2Attack &&
                        !EwUnitStateManager.IsPrimaryC2Frequency(frequency)) continue;
                    if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(fj, fjHost, sourcePosition,
                        out var face, out var ep, out _, out _)) continue;
                    bool isOffensiveEmitting = fj.Jams.Value &&
                        (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal);
                    if (!isOffensiveEmitting || !ep._frequencies.Contains(frequency))
                        continue;

                    CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                    EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                    EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                    float effResidual = EwPhysicsMath.ComputeEffectiveEccmResidual(
                        SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb),
                        effJamResistance, arch);
                    if (effResidual <= 0f)
                        continue;

                    float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                        face, fjHost, in ecmProfile, sourcePosition, includeBankAnd3D: fjHost != radarHost, out float clampedPeakKw);
                    float radPowerKw = clampedPeakKw * combinedMult;
                    if (radPowerKw <= 0f)
                        continue;

                    float bandFactor = 1.0f;
                    if (EwConfig.EnableFiniteBandPower && ecmMeta != null)
                    {
                        bandFactor = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, fjHost, frequency, in ecmMeta.Profile);
                    }

                    double emiNoise = 0.0;
                    if (fjHost == radarHost)
                    {
                        emiNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                            radPowerKw, ep._gainFactor, effResidual, bandFactor, profile.OwnShipBlankingFactor, 2.0);
                    }
                    else
                    {
                        Vector3 toFj = face.SensorPosition - sourcePosition;
                        float distSq = toFj.sqrMagnitude;
                        float maxEmiRange = isOffensiveEmitting ? ep._maxRange : 25f;
                        if (distSq > maxEmiRange * maxEmiRange)
                            continue;

                        float distUnity = Mathf.Sqrt(distSq);
                        float horizon = RadarCalculator.getRadarHorizon(face.SensorPosition.y, sourcePosition.y, visual: false, 0f);
                        if (distUnity > horizon)
                            continue;

                        float jammerTxFactor = 1.0f;
                        if (isOffensiveEmitting && distSq > 1e-4f)
                        {
                            float halfFov = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                            float angleDeg = EwMultiPodAndSurgeManager.GetBestBeamAngleDeg(fj, fjHost, sourcePosition, use3DAngle: true);
                            jammerTxFactor = EwPhysicsMath.ComputeFriendlyEmiTxCoupling(angleDeg, halfFov, arch);
                        }

                        if (!EwMultiPodAndSurgeManager.IsJammerFocusedOnBand(fj, fjHost, frequency))
                            jammerTxFactor *= 0.003f;

                        if (jammerTxFactor <= 0f)
                            continue;

                        float angAtten = 1.0f;
                        if (hasTargetDir && distSq > 1e-6f)
                        {
                            if (EwConfig.Enable3DJammingVectors)
                            {
                                Vector3 toTargetDelta = target.transform.position - sourcePosition;
                                angAtten = AirborneAnd3DEwMath.ComputeRadar3DAngularAttenuation(
                                    toTargetDelta.x, toTargetDelta.y, toTargetDelta.z,
                                    toFj.x, toFj.y, toFj.z,
                                    beamWidth, in profile);
                            }
                            else
                            {
                                Vector3 fjDir = toFj / Mathf.Sqrt(distSq);
                                float dot = Mathf.Clamp(Vector3.Dot(targetDir, fjDir), -1f, 1f);
                                angAtten = EwPhysicsMath.ComputeAngularAttenuation(Mathf.Acos(dot) * RadToDeg, beamWidth, in profile);
                            }
                        }

                        emiNoise = EwPhysicsMath.ComputeStandoffNoiseFactor(
                            radPowerKw, ep._gainFactor, effResidual, bandFactor, angAtten * jammerTxFactor, distSq);
                    }

                    if (emiNoise > 0.0)
                    {
                        emiNoiseFactor += emiNoise;
                        if (string.IsNullOrEmpty(emiSourceName))
                            emiSourceName = fjHost.DisplayNameShort ?? fj.DisplayName.Value;
                    }
                }

                if (emiNoiseFactor > 0.0)
                {
                    supportNoiseFactor = Globals._useCombinedJammers
                        ? supportNoiseFactor + emiNoiseFactor
                        : Math.Max(supportNoiseFactor, emiNoiseFactor);
                }
            }

            EwPhysicsMath.ComputeRadarModeFactors(
                radarMode,
                in profile,
                targetInJamCorridor,
                out float sigMult,
                out float rangeMult,
                out _);

            double adjustedMaxRange = maxDetectionRangeMeter * rangeMult;
            double adjustedPeakPower = peakPower * sigMult;
            double ssjNoise = selfScreeningTarget != null
                ? SelfScreenEmconPatch.ComputeSelfScreenNoisePower(selfScreeningTarget, frequency, effJamResistance)
                : 0.0;
            ssjNoise += escortSsjNoise;
            double crewRed = CrewAdapter.Read(crew).BurnThroughRangeReduction;

            double finalRange = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                supportNoiseFactor,
                ssjNoise,
                rcs,
                adjustedPeakPower,
                gainFactor,
                Globals.RcsValues._jamToSignalBurnThroughRatio,
                crewRed,
                adjustedMaxRange);

            if (radarHost != null && maxDetectionRangeMeter > 1e-3f)
            {
                float jamLossPct = (activeJammerCount > 0 && finalRange < adjustedMaxRange)
                    ? (float)((1.0 - finalRange / adjustedMaxRange) * 100.0)
                    : 0f;

                float emiLossPct = 0f;
                if (emiNoiseFactor > 0.0)
                {
                    double emiOnlyRange = EwPhysicsMath.ComputeCombinedBurnThroughMeters(
                        emiNoiseFactor, 0.0, rcs, adjustedPeakPower, gainFactor,
                        Globals.RcsValues._jamToSignalBurnThroughRatio, crewRed, adjustedMaxRange);
                    if (emiOnlyRange < adjustedMaxRange)
                        emiLossPct = (float)((1.0 - emiOnlyRange / adjustedMaxRange) * 100.0);
                }

                if (activeJammerCount > 0 || emiLossPct >= 5f)
                {
                    EwUnitStateManager.RecordRadarEvalTelemetry(
                        radarHost,
                        GameTime.missionElapsedTime,
                        activeJammerCount,
                        jamLossPct,
                        dominantBearingDeg,
                        emiLossPct,
                        emiSourceName,
                        radar != null ? radar.DisplayName.Value : string.Empty);
                }
            }

            __result = (float)finalRange;
            return false;
        }

        private static bool IsPrimaryRadarBand(ObjectBase victimUnit, Globals.Frequency jamBand)
        {
            if (victimUnit == null || victimUnit._obp == null)
                return true;

            var searchRadars = victimUnit._obp._searchRadarSystems;
            if (searchRadars != null)
            {
                for (int i = 0; i < searchRadars.Count; i++)
                {
                    var r = searchRadars[i];
                    if (r != null && r.IsOn.Value && !r.IsDestroyed && r._radar?._rp != null)
                    {
                        return r._radar._rp._frequency == jamBand;
                    }
                }
            }
            return true;
        }
    }
}
