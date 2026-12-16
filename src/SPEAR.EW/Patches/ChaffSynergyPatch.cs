#nullable disable
using System.Collections.Generic;
using DynamicEwMod.State;
using SeaPower;

namespace DynamicEwMod.Patches
{
    /// <summary>
    /// Shared defensive-ECM co-band helper consumed directly by SPEAR's unified physical chaff solver.
    /// Legacy dice-based CheckCountermeasureLock patching has been retired in favor of SPEAR.Seeker.Patches.PhysicalChaffPatch.
    /// </summary>
    internal static class ChaffSynergyPatch
    {
        internal static bool HasActiveCoBandDefensiveEcm(ObjectBase target, Missile missile)
        {
            List<SensorSystemECM> ecms = target._obp?._ecmSystems;
            if (ecms == null || ecms.Count == 0)
                return false;

            Globals.Frequency freq = TerminalMissileJammingPatch.ResolveMissileRfFrequency(missile);
            if (freq == Globals.Frequency.Undefined)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM ecm = ecms[i];
                if (ecm == null || CarrierLaunchStandby.IsSilent(ecm) ||
                    EwReceiverModel.InPause(ecm) ||
                    !EwUnitStateManager.IsSensorEffectivelyOn(ecm) || ecm._ecm?._ep == null)
                    continue;

                ECMParameters ep = ecm._ecm._ep;
                if ((ep._type == ECMParameters.ECMType.Defensive || ep._type == ECMParameters.ECMType.Universal) &&
                    ep._frequencies.Contains(freq))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
