#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using SeaPower;

namespace DynamicEwMod.State
{
    internal static class CarrierLaunchStandby
    {
        private static readonly HashSet<SensorSystemECM> Pods = new HashSet<SensorSystemECM>();

        internal static bool Contains(SensorSystemECM pod) => pod != null && Pods.Contains(pod);

        internal static bool IsSilent(SensorSystemECM pod) =>
            EwConfig.EnableMod && EwConfig.EnableStrictDefensiveEmcon && Contains(pod);

        internal static bool IsEligible(SensorSystemECM pod)
        {
            if (pod == null || !pod.IsOn.Value || !EwUnitStateManager.IsSensorEffectivelyOn(pod))
                return false;

            ECMParameters parameters = pod._ecm?._ep;
            return parameters != null && parameters._noiseJamPower <= 0f &&
                (parameters._type == ECMParameters.ECMType.Offensive || parameters._type == ECMParameters.ECMType.Universal);
        }

        internal static void Mark(SensorSystemECM pod) => Pods.Add(pod);

        internal static void Release(SensorSystemECM pod) => Pods.Remove(pod);

        internal static void OnAssignment(SensorSystemECM pod)
        {
            if ((pod._associatedTarget != null || pod._geoPositionTargeted) && Contains(pod))
                Release(pod);
        }

        internal static void ClearForUnit(ObjectBase unit)
        {
            var pods = unit?._obp?._ecmSystems;
            if (pods == null || Pods.Count == 0)
                return;

            for (int i = 0; i < pods.Count; i++)
                Release(pods[i]);
        }
    }
}
