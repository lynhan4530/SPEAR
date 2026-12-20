#nullable disable
using System;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Radar.State
{
    internal struct RadarEvalSnapshot
    {
        public SensorSystemRadar CurrentRadar;
        public RadarProfile CurrentProfile;
        public ObjectBase CurrentTarget;
        public Vector3 TrueSensorPos;
        public EnvironmentSnapshot CurrentEnv;
        public bool VanillaSeaStateApplied;
        public bool UseInstantWaveShadow;
        public bool SkipTargetPropagation;
        public float UnadjustedFreeSpaceRangeMeters;
        public bool HadLastEval;
        public float LastLookdownMult;
        public bool LastIsNotched;
    }

    /// <summary>
    /// Thread-static nested-safe evaluation scope dedicated to SPEAR.Radar.
    /// Never borrows EwEvalContext; keeps ActiveRadarSeeker isolated when CurrentRadar == null.
    /// </summary>
    internal static class RadarEvalScope
    {
        [ThreadStatic] internal static SensorSystemRadar CurrentRadar;
        [ThreadStatic] internal static RadarProfile CurrentProfile;
        [ThreadStatic] internal static ObjectBase CurrentTarget;
        [ThreadStatic] internal static Vector3 TrueSensorPos;
        [ThreadStatic] internal static EnvironmentSnapshot CurrentEnv;
        [ThreadStatic] internal static bool VanillaSeaStateApplied;
        [ThreadStatic] internal static bool UseInstantWaveShadow;
        [ThreadStatic] internal static bool SkipTargetPropagation;
        [ThreadStatic] internal static float UnadjustedFreeSpaceRangeMeters;
        [ThreadStatic] internal static bool HadLastEval;
        [ThreadStatic] internal static float LastLookdownMult;
        [ThreadStatic] internal static bool LastIsNotched;

        internal static RadarEvalSnapshot Capture()
        {
            return new RadarEvalSnapshot
            {
                CurrentRadar = CurrentRadar,
                CurrentProfile = CurrentProfile,
                CurrentTarget = CurrentTarget,
                TrueSensorPos = TrueSensorPos,
                CurrentEnv = CurrentEnv,
                VanillaSeaStateApplied = VanillaSeaStateApplied,
                UseInstantWaveShadow = UseInstantWaveShadow,
                SkipTargetPropagation = SkipTargetPropagation,
                UnadjustedFreeSpaceRangeMeters = UnadjustedFreeSpaceRangeMeters,
                HadLastEval = HadLastEval,
                LastLookdownMult = LastLookdownMult,
                LastIsNotched = LastIsNotched
            };
        }

        internal static RadarEvalSnapshot Push(
            SensorSystemRadar radar,
            in RadarProfile profile,
            ObjectBase target,
            Vector3 trueSensorPos,
            in EnvironmentSnapshot env,
            bool useInstantWaveShadow,
            bool skipTargetPropagation,
            bool vanillaSeaStateApplied = false)
        {
            RadarEvalSnapshot prev = Capture();
            CurrentRadar = radar;
            CurrentProfile = profile;
            CurrentTarget = target;
            TrueSensorPos = trueSensorPos;
            CurrentEnv = env;
            VanillaSeaStateApplied = vanillaSeaStateApplied;
            UseInstantWaveShadow = useInstantWaveShadow;
            SkipTargetPropagation = skipTargetPropagation;
            UnadjustedFreeSpaceRangeMeters = 0f;
            HadLastEval = false;
            LastLookdownMult = 1f;
            LastIsNotched = false;
            return prev;
        }

        internal static void Pop(in RadarEvalSnapshot prev)
        {
            CurrentRadar = prev.CurrentRadar;
            CurrentProfile = prev.CurrentProfile;
            CurrentTarget = prev.CurrentTarget;
            TrueSensorPos = prev.TrueSensorPos;
            CurrentEnv = prev.CurrentEnv;
            VanillaSeaStateApplied = prev.VanillaSeaStateApplied;
            UseInstantWaveShadow = prev.UseInstantWaveShadow;
            SkipTargetPropagation = prev.SkipTargetPropagation;
            UnadjustedFreeSpaceRangeMeters = prev.UnadjustedFreeSpaceRangeMeters;
            HadLastEval = prev.HadLastEval;
            LastLookdownMult = prev.LastLookdownMult;
            LastIsNotched = prev.LastIsNotched;
        }
    }
}
