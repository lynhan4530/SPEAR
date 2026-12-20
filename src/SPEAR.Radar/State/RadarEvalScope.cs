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
        public bool IsRangeEstimate;
        public bool SkipTargetPropagation;
        public float UnadjustedFreeSpaceRangeMeters;
        public bool HadLastEval;
        public float LastLookdownMult;
        public bool LastIsNotched;
        public bool LastIsHardAntennaBlind;
        public bool LastIsZenithBlind;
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
        [ThreadStatic] internal static bool IsRangeEstimate;
        [ThreadStatic] internal static bool SkipTargetPropagation;
        [ThreadStatic] internal static float UnadjustedFreeSpaceRangeMeters;
        [ThreadStatic] internal static bool HadLastEval;
        [ThreadStatic] internal static float LastLookdownMult;
        [ThreadStatic] internal static bool LastIsNotched;
        [ThreadStatic] internal static bool LastIsHardAntennaBlind;
        [ThreadStatic] internal static bool LastIsZenithBlind;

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
                IsRangeEstimate = IsRangeEstimate,
                SkipTargetPropagation = SkipTargetPropagation,
                UnadjustedFreeSpaceRangeMeters = UnadjustedFreeSpaceRangeMeters,
                HadLastEval = HadLastEval,
                LastLookdownMult = LastLookdownMult,
                LastIsNotched = LastIsNotched,
                LastIsHardAntennaBlind = LastIsHardAntennaBlind,
                LastIsZenithBlind = LastIsZenithBlind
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
            bool vanillaSeaStateApplied = false,
            bool isRangeEstimate = false)
        {
            RadarEvalSnapshot prev = Capture();
            CurrentRadar = radar;
            CurrentProfile = profile;
            CurrentTarget = target;
            TrueSensorPos = trueSensorPos;
            CurrentEnv = env;
            VanillaSeaStateApplied = vanillaSeaStateApplied;
            UseInstantWaveShadow = useInstantWaveShadow;
            IsRangeEstimate = isRangeEstimate;
            SkipTargetPropagation = skipTargetPropagation;
            UnadjustedFreeSpaceRangeMeters = 0f;
            HadLastEval = false;
            LastLookdownMult = 1f;
            LastIsNotched = false;
            LastIsHardAntennaBlind = false;
            LastIsZenithBlind = false;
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
            IsRangeEstimate = prev.IsRangeEstimate;
            SkipTargetPropagation = prev.SkipTargetPropagation;
            UnadjustedFreeSpaceRangeMeters = prev.UnadjustedFreeSpaceRangeMeters;
            HadLastEval = prev.HadLastEval;
            LastLookdownMult = prev.LastLookdownMult;
            LastIsNotched = prev.LastIsNotched;
            LastIsHardAntennaBlind = prev.LastIsHardAntennaBlind;
            LastIsZenithBlind = prev.LastIsZenithBlind;
        }
    }
}
