#nullable disable
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    // SPEAR gameplay convention only. No native state or profile is modified.
    internal enum CecModuleState { Unknown, Disabled, NoDamage, Damaged }

    internal static class CecModuleSimulation
    {
        // Bounded main-thread cache, no retained Unity objects. Collisions recompute.
        private struct Sample
        {
            internal int InstanceId, Frame;
            internal double Time;
            internal CecModuleState State;
        }

        private static readonly Sample[] Samples = new Sample[1024];

        internal static void Reset() => System.Array.Clear(Samples, 0, Samples.Length);

        internal static bool IsOffline(ObjectBase unit) => GetState(unit) == CecModuleState.Damaged;

        internal static CecModuleState GetState(ObjectBase unit)
        {
            if (!CecPlugin.IsLoaded || !CecConfig.SimulateRadarDamage) return CecModuleState.Disabled;
            if (unit == null) return CecModuleState.Unknown;
            var sensors = unit._obp?._sensorSystems;
            if (sensors == null || sensors.Count == 0) return CecModuleState.Unknown;

            int id = unit.GetInstanceID();
            int frame = Time.frameCount;
            double now = GameTime.missionElapsedTime;
            ref Sample sample = ref Samples[id & (Samples.Length - 1)];
            if (sample.InstanceId == id && sample.Frame == frame && sample.Time == now)
                return sample.State;

            var state = CecModuleState.Unknown;
            for (int i = 0; i < sensors.Count; i++)
            {
                if (!(sensors[i] is SensorSystemRadar radar) ||
                    CecExternalProfileLoader.IsSyntheticName(radar._systemName) || CecCapability.IsNonAirSearchHelperSensor(radar))
                    continue;

                // Off or temporarily unavailable does not by itself establish damage.
                if (radar.CurrentDamageType != DamageValues.DamageType.No)
                {
                    state = CecModuleState.Damaged;
                    break;
                }
                state = CecModuleState.NoDamage;
            }
            sample = new Sample { InstanceId = id, Frame = frame, Time = now, State = state };
            return state;
        }
    }
}
