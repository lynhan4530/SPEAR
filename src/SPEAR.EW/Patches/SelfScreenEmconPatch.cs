#nullable disable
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
    [HarmonyPatch(typeof(ECM), "SelfScreenNoisePower", new[] { typeof(ObjectBase), typeof(Globals.Frequency), typeof(float) })]
    internal static class SelfScreenEmconPatch
    {
        [HarmonyPriority(Priority.High)]
        private static bool Prefix(ObjectBase target, Globals.Frequency frequency, float jamResistanceDb, ref float __result)
        {
            if (!EwConfig.EnableMod)
                return true;

            float effJr = SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(jamResistanceDb);
            SensorSystemRadar currentRadar = EwEvalContext.CurrentRadar;
            if (currentRadar?._radar?._rp != null)
            {
                CachedRadarMeta radarMeta = EwUnitStateManager.GetOrCreateRadarMeta(
                    currentRadar._radar._rp,
                    currentRadar._type == SensorSystemRadar.RadarType.Targeting);
                if (radarMeta != null && radarMeta.Profile.BaseJamResistance > effJr)
                    effJr = radarMeta.Profile.BaseJamResistance;
            }

            __result = ComputeSelfScreenNoisePower(target, frequency, effJr);
            return false;
        }

        internal static float ComputeSelfScreenNoisePower(ObjectBase target, Globals.Frequency frequency, float effectiveJamResistance)
        {
            if (target == null || target._obp == null || target._obp._ecmSystems == null)
                return 0f;

            float total = 0f;
            List<SensorSystemECM> ecmSystems = target._obp._ecmSystems;
            JammerEnergyMode jammerMode = EwUnitStateManager.GetEffectiveJammerMode(target);
            ObjectBase victimObj = EwEvalContext.CurrentRadar?._baseObject ?? EwTerminalState.ActiveSeekerMissile;

            for (int i = 0; i < ecmSystems.Count; i++)
            {
                SensorSystemECM sEcm = ecmSystems[i];
                if (!EwUnitStateManager.IsJammerRadiatingNoise(sEcm) || EwReceiverModel.InPause(sEcm))
                    continue;

                Vector3 victimPos = victimObj != null ? victimObj.transform.position : sEcm.SensorPosition;
                var face = sEcm;
                var ep = sEcm._ecm._ep;
                // Dedicated defensive gear has its own envelope and may lack offensive range data.
                if (ep._type != ECMParameters.ECMType.Defensive &&
                    !EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(sEcm, target, victimPos,
                        out face, out ep, out _, out _)) continue;
                float share = ep._type == ECMParameters.ECMType.Defensive ? 1f :
                    C2AttackMath.GetRadarEaPowerMultiplier(EwUnitStateManager.GetEffectiveEaMode(target));
                if (share <= 0) continue;
                if (!ep._frequencies.Contains(frequency))
                    continue;

                if (victimObj != null &&
                    (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal) &&
                    (sEcm.Jams.Value || sEcm._associatedTarget != null || sEcm._geoPositionTargeted))
                {
                    float halfFov = (ep._jamConeFov > 1f ? ep._jamConeFov : 30f) * 0.5f;
                    if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(sEcm, target, victimObj.transform.position, halfFov, out _, out _))
                        continue;
                }

                CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                EcmArchitecture arch = ecmMeta != null ? ecmMeta.Profile.Architecture : EcmArchitecture.Barrage;
                EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : EcmEwProfile.FromArchitecture(arch, 1);
                float residual = EwPhysicsMath.ComputeEffectiveEccmResidual(
                    SPEAR.Core.EwDbCompat.JamEffectivenessDbToLegacy(ep._jamEffectivenessDb),
                    effectiveJamResistance, arch);
                if (residual <= 0f)
                    continue;

                float bandFactor = 1.0f;
                if (EwConfig.EnableFiniteBandPower && ecmMeta != null)
                {
                    bandFactor = EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, target, frequency, in ecmMeta.Profile);
                }

                float combinedMult = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(
                    face, target, in ecmProfile, victimPos, includeBankAnd3D: victimObj != null, out float clampedPeakKw);
                float baseSelfPower = ep._noiseJamPower > 0f ? ep._noiseJamPower : clampedPeakKw;
                total += share * baseSelfPower * combinedMult * 1000f * ep._gainFactor * residual * bandFactor;
            }

            return total;
        }
    }

    [HarmonyPatch(typeof(ObjectBase), "HasNoiseJammer")]
    internal static class HasNoiseJammerPatch
    {
        private static bool Prefix(ObjectBase __instance, List<Globals.Frequency> frequencies, bool requireRadiating, ref bool __result)
        {
            // Equipment queries include operational but silent hardware.
            if (!EwConfig.EnableMod || !requireRadiating)
                return true;

            __result = false;
            var ecms = __instance?._obp?._ecmSystems;
            if (ecms == null)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM ecm = ecms[i];
                if (!EwUnitStateManager.IsJammerRadiatingNoise(ecm) || EwReceiverModel.InPause(ecm))
                    continue;

                if (frequencies == null)
                {
                    __result = true;
                    return false;
                }

                var ecmFreqs = ecm._ecm._ep._frequencies;
                for (int j = 0; j < ecmFreqs.Count; j++)
                {
                    if (frequencies.Contains(ecmFreqs[j]))
                    {
                        __result = true;
                        return false;
                    }
                }
            }

            return false;
        }
    }
}
