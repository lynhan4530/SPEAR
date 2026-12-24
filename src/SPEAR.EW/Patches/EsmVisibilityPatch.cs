#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch(typeof(RadarCalculator), "getSignalStrength", new[]
    {
        typeof(ObjectBase),
        typeof(ObjectBase),
        typeof(Vector3),
        typeof(float),
        typeof(List<Globals.Frequency>),
        typeof(List<SensorSystem>),
        typeof(float),
        typeof(bool)
    }, new[]
    {
        ArgumentType.Normal,
        ArgumentType.Normal,
        ArgumentType.Normal,
        ArgumentType.Normal,
        ArgumentType.Normal,
        ArgumentType.Out,
        ArgumentType.Normal,
        ArgumentType.Normal
    })]
    internal static class EsmVisibilityPatch
    {
        private static void Postfix(
            ObjectBase targetObject,
            Vector3 ownPosition,
            float gainFactor,
            List<Globals.Frequency> frequencies,
            List<SensorSystem> detectedEmittingSensorSystems,
            ref double __result)
        {
            if (!EwConfig.EnableMod ||
                targetObject == null ||
                detectedEmittingSensorSystems == null ||
                detectedEmittingSensorSystems.Count == 0 ||
                __result <= 0.0)
            {
                return;
            }

            float distUnity = (targetObject.transform.position - ownPosition).magnitude;
            double distM = distUnity * EwPhysicsMath.UnityToMeters;
            if (distM < 1.0)
                distM = 1.0;
            double fourPiDistSq = Math.Pow(Math.PI * 4.0 * distM, 2.0);

            double maxSignal = 0.0;

            for (int i = detectedEmittingSensorSystems.Count - 1; i >= 0; i--)
            {
                SensorSystem sys = detectedEmittingSensorSystems[i];
                if (sys is SensorSystemRadar sRadar && sRadar._radar?._rp != null)
                {
                    RadarParameters rp = sRadar._radar._rp;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, sRadar._type == SensorSystemRadar.RadarType.Targeting);
                    RadarEwProfile profile = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(rp._jamResistanceDb));
                    RadarEnergyMode rMode = EwUnitStateManager.GetEffectiveRadarMode(targetObject, sRadar, in profile);

                    EwPhysicsMath.ComputeRadarModeFactors(rMode, in profile, targetInJamCorridor: false, out _, out _, out float esmPowerMult);
                    double sig = (rp._peakPower * esmPowerMult) * 1000.0 * rp._gainFactor * gainFactor * (rp._waveLength * rp._waveLength) / fourPiDistSq / 1000.0;
                    if (EsmReadingPatch.FilteringPassiveEcho && !(sig >= Globals.RcsValues._minDetectableReturnPowerESM))
                    {
                        detectedEmittingSensorSystems.RemoveAt(i);
                        continue;
                    }
                    if (sig > maxSignal)
                        maxSignal = sig;
                }
                else if (sys is SensorSystemECM sEcm && sEcm._ecm != null)
                {
                    if (EwReceiverModel.InPause(sEcm) || !EwUnitStateManager.IsJammerRadiatingNoise(sEcm))
                    {
                        detectedEmittingSensorSystems.RemoveAt(i);
                        continue;
                    }

                    if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(sEcm, targetObject, ownPosition,
                        out var face, out var ep, out var esmEcmProfile, out _, enforceRange: false))
                    {
                        detectedEmittingSensorSystems.RemoveAt(i);
                        continue;
                    }
                    bool c2Only = ep._type != ECMParameters.ECMType.Defensive &&
                        EwUnitStateManager.GetEffectiveEaMode(targetObject) == AirborneEaMode.C2Attack;
                    bool isOff = sEcm.Jams.Value &&
                        (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal);
                    float powerKw = isOff ? ep._peakPower : ep._noiseJamPower;
                    if (powerKw <= 0f || ep._waveLengths.Count == 0)
                    {
                        detectedEmittingSensorSystems.RemoveAt(i);
                        continue;
                    }

                    CachedEcmMeta ecmMeta = EwConfig.EnableFiniteBandPower
                        ? EwUnitStateManager.GetOrCreateEcmMeta(ep)
                        : null;

                    int freqCount = Math.Min(ep._frequencies.Count, ep._waveLengths.Count);
                    double bestBandWlSq = 0.0;
                    bool anyOverlap = false;

                    for (int j = 0; j < freqCount; j++)
                    {
                        Globals.Frequency freq = ep._frequencies[j];
                        if (c2Only && !EwUnitStateManager.IsPrimaryC2Frequency(freq)) continue;
                        if (frequencies != null && !frequencies.Contains(freq))
                            continue;

                        anyOverlap = true;
                        float bf = 1.0f;
                        if (EwConfig.EnableFiniteBandPower && ecmMeta != null)
                        {
                            bf = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(
                                face,
                                targetObject,
                                freq,
                                in ecmMeta.Profile);
                        }

                        float wl = ep._waveLengths[j];
                        double weightedWlSq = (double)bf * wl * wl;
                        if (weightedWlSq > bestBandWlSq)
                            bestBandWlSq = weightedWlSq;
                    }

                    if (!anyOverlap || !(bestBandWlSq > 0))
                    {
                        detectedEmittingSensorSystems.RemoveAt(i);
                        continue;
                    }

                    float esmScale = EwMultiPodAndSurgeManager.GetUnitEsmEmissionScale(
                        face, targetObject, in esmEcmProfile, out float clampedPeakKw);
                    float effKw = isOff ? clampedPeakKw : powerKw;
                    double sig = (effKw * esmScale) * 1000.0 * ep._gainFactor * gainFactor * bestBandWlSq / fourPiDistSq / 1000.0;
                    if (EsmReadingPatch.FilteringPassiveEcho && !(sig >= Globals.RcsValues._minDetectableReturnPowerESM))
                    {
                        detectedEmittingSensorSystems.RemoveAt(i);
                        continue;
                    }
                    if (sig > maxSignal)
                        maxSignal = sig;
                }
            }

            __result = maxSignal;
        }
    }
}
