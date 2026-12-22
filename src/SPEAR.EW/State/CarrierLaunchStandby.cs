#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Physics;
using SeaPower;

namespace DynamicEwMod.State
{
    internal static class CarrierLaunchStandby
    {
        private static readonly HashSet<SensorSystemECM> Pods = new HashSet<SensorSystemECM>();

        internal static void ResetMission()
        {
            Pods.Clear();
        }

        internal static bool Contains(SensorSystemECM pod) => pod != null && Pods.Contains(pod);

        internal static bool IsOffensiveCapable(SensorSystemECM pod)
        {
            ECMParameters parameters = pod?._ecm?._ep;
            return parameters != null &&
                (parameters._type == ECMParameters.ECMType.Offensive ||
                 parameters._type == ECMParameters.ECMType.Universal);
        }

        internal static bool IsActivelyOffensivelyJamming(SensorSystemECM pod) =>
            pod != null && (pod.Jams.Value || pod._associatedTarget != null || pod._geoPositionTargeted);

        internal static bool IsSilent(SensorSystemECM pod)
        {
            if (pod == null)
                return false;

            return TerminalEwMath.IsOffensiveEcmSilentStandby(
                EwConfig.EnableMod && EwConfig.EnableStrictDefensiveEmcon,
                IsOffensiveCapable(pod),
                IsActivelyOffensivelyJamming(pod),
                pod._baseObject != null && pod._baseObject.Emcon.Value,
                Contains(pod));
        }

        internal static bool IsEligible(SensorSystemECM pod)
        {
            return pod != null && pod.IsOn.Value &&
                EwUnitStateManager.IsSensorEffectivelyOn(pod) &&
                IsOffensiveCapable(pod);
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
