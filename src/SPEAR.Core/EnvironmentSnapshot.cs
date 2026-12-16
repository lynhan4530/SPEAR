using System;

namespace SPEAR.Core
{
    public enum CloudCoverKind
    {
        Clear = 0,
        Scattered = 1,
        Broken = 2,
        Overcast = 3
    }

    /// <summary>Conversion factors matching the game's world scale.</summary>
    public static class SpearUnits
    {
        public const float MetersPerUnity = 67.200066f;
        public const float UnityPerMeter = 0.0148809375f;
        public const float UnityPerNmi = 27.559496f;
        public const float NmiPerUnity = 0.036285132f;
        public const float MetersPerNmi = 1852.0f;
        public const float KnotsPerMps = 1.9438445f;
        public const float MpsPerKnot = 0.51444444f;
        public const float UnityPerSecPerKnot = 0.0076554087f;
        public const float EarthRadiusRadarUnity = 126408.77f;
        public const float EarthRadiusVisualUnity = 94806.586f;
        public const float EarthRadiusRadarMeters = EarthRadiusRadarUnity * MetersPerUnity;
    }

    /// <summary>Representative WMO wave heights and periods for Sea Power's sea states.</summary>
    public static class SeaStateTable
    {
        private static readonly float[] SignificantWaveHeightMeters =
            { 0.00f, 0.10f, 0.30f, 0.85f, 1.85f, 3.25f, 5.00f, 7.50f, 11.50f, 14.00f };

        private static readonly float[] WavePeriodSeconds =
            { 2.0f, 3.0f, 3.8f, 4.8f, 6.2f, 7.8f, 9.2f, 11.0f, 13.0f, 14.5f };

        public static int ClampSeaState(int seaState) =>
            Math.Clamp(seaState, 0, SignificantWaveHeightMeters.Length - 1);

        public static float GetSignificantWaveHeightMeters(int seaState) =>
            SignificantWaveHeightMeters[ClampSeaState(seaState)];

        public static float GetWaveRmsHeightMeters(int seaState) =>
            GetSignificantWaveHeightMeters(seaState) * 0.25f;

        public static float GetWavePeriodSeconds(int seaState) =>
            WavePeriodSeconds[ClampSeaState(seaState)];
    }

    /// <summary>Immutable weather and sea conditions at one mission timestamp.</summary>
    public readonly struct EnvironmentSnapshot
    {
        public readonly int SeaState;
        public readonly float SignificantWaveHeightMeters;
        public readonly float WaveRmsHeightMeters;
        public readonly float WavePeriodSeconds;
        public readonly bool IsRaining;
        public readonly bool IsSnowing;
        public readonly bool IsFog;
        public readonly CloudCoverKind Clouds;
        public readonly float CloudBaseMeters;
        public readonly float CloudTopMeters;
        public readonly float SunlightIntensity;
        public readonly double MissionTimeSeconds;
        public readonly float WindSpeedKnots;
        public readonly float WindDirX;
        public readonly float WindDirZ;

        private EnvironmentSnapshot(int seaState, double missionTimeSeconds, bool isRaining,
            bool isSnowing, bool isFog, CloudCoverKind clouds, float cloudBaseMeters,
            float cloudTopMeters, float sunlightIntensity,
            float windSpeedKnots, float windDirX, float windDirZ)
        {
            SeaState = SeaStateTable.ClampSeaState(seaState);
            SignificantWaveHeightMeters = SeaStateTable.GetSignificantWaveHeightMeters(SeaState);
            WaveRmsHeightMeters = SeaStateTable.GetWaveRmsHeightMeters(SeaState);
            WavePeriodSeconds = SeaStateTable.GetWavePeriodSeconds(SeaState);
            IsRaining = isRaining;
            IsSnowing = isSnowing;
            IsFog = isFog;
            Clouds = clouds;
            CloudBaseMeters = cloudBaseMeters;
            CloudTopMeters = cloudTopMeters;
            SunlightIntensity = sunlightIntensity;
            MissionTimeSeconds = missionTimeSeconds;
            WindSpeedKnots = float.IsNaN(windSpeedKnots) || float.IsInfinity(windSpeedKnots)
                ? 0f
                : Math.Clamp(windSpeedKnots, 0f, 120f);
            float dirLenSq = windDirX * windDirX + windDirZ * windDirZ;
            if (dirLenSq > 1e-6f && !float.IsNaN(dirLenSq) && !float.IsInfinity(dirLenSq))
            {
                float inv = 1f / MathF.Sqrt(dirLenSq);
                WindDirX = windDirX * inv;
                WindDirZ = windDirZ * inv;
            }
            else
            {
                WindDirX = 1f;
                WindDirZ = 0f;
            }
        }

        public Vec3 GetWindVelocityUnityPerSec()
        {
            float speedU = WindSpeedKnots * SpearUnits.UnityPerSecPerKnot;
            return new Vec3(WindDirX * speedU, 0f, WindDirZ * speedU);
        }

        public static EnvironmentSnapshot FromSeaState(int seaState, double missionTimeSeconds = 0.0,
            bool isRaining = false, bool isSnowing = false, bool isFog = false,
            CloudCoverKind clouds = CloudCoverKind.Clear, float cloudBaseMeters = 1067f,
            float cloudTopMeters = 1158f, float sunlightIntensity = 1f,
            float windSpeedKnots = 0f, float windDirX = 1f, float windDirZ = 0f) =>
            new EnvironmentSnapshot(seaState, missionTimeSeconds, isRaining, isSnowing, isFog,
                clouds, cloudBaseMeters, cloudTopMeters, sunlightIntensity,
                windSpeedKnots, windDirX, windDirZ);

        public static CloudCoverKind ParseCloudsCoverage(string? raw)
        {
            if (raw == null)
                return CloudCoverKind.Clear;
            if (raw.IndexOf("overcast", StringComparison.OrdinalIgnoreCase) >= 0)
                return CloudCoverKind.Overcast;
            if (raw.IndexOf("broken", StringComparison.OrdinalIgnoreCase) >= 0)
                return CloudCoverKind.Broken;
            if (raw.IndexOf("scattered", StringComparison.OrdinalIgnoreCase) >= 0)
                return CloudCoverKind.Scattered;
            return CloudCoverKind.Clear;
        }
    }
}
