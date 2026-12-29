using System;

namespace SPEAR.Core
{
    public enum OpticalSeekerClass
    {
        Unknown = 0,
        EarlyTvContrast = 1,
        ModernEoDsmac = 2,
        LaserSalh = 3,
        LaserBeamRider = 4
    }

    public enum LaserPodNightCapability
    {
        FlirNightCapable = 0,
        DayOnly = 1
    }

    [Flags]
    public enum OpticalStatusFlags
    {
        None = 0,
        CloudBlocked = 1 << 0,
        WeatherAttenuated = 1 << 1,
        DayOnlyPodNight = 1 << 2,
        LowContrast = 1 << 3,
        SunGlare = 1 << 4,
        BeamRider = 1 << 5,
        GimbalLimited = 1 << 6,
        Coasting = 1 << 7,
        Reacquired = 1 << 8,
        RangeFallback = 1 << 9,
        PodMasked = 1 << 10
    }

    public readonly struct OpticalSeekerProfile
    {
        public readonly string Id;
        public readonly OpticalSeekerClass SeekerClass;
        public readonly float NightVisionLevel;
        public readonly float Zoom;
        public readonly float EffectiveGimbalHalfDeg;
        public readonly string GimbalProvenance;
        public readonly float FallbackPassiveRangeNm;
        public readonly bool HasSharedSensorLink;
        public readonly bool IsBeamRider;
        public readonly bool IsBomb;
        public readonly bool IsProjectile;
        public readonly bool IsLoalCapable;

        public OpticalSeekerProfile(
            string id,
            OpticalSeekerClass seekerClass,
            float nightVisionLevel,
            float zoom,
            float effectiveGimbalHalfDeg,
            string gimbalProvenance,
            float fallbackPassiveRangeNm,
            bool hasSharedSensorLink,
            bool isBeamRider,
            bool isBomb,
            bool isProjectile,
            bool isLoalCapable = false)
        {
            Id = id ?? string.Empty;
            SeekerClass = seekerClass;
            NightVisionLevel = nightVisionLevel;
            Zoom = zoom > 0f ? zoom : 1f;
            EffectiveGimbalHalfDeg = effectiveGimbalHalfDeg > 0f ? effectiveGimbalHalfDeg : 30f;
            GimbalProvenance = gimbalProvenance ?? "Fallback";
            FallbackPassiveRangeNm = fallbackPassiveRangeNm > 0f ? fallbackPassiveRangeNm : 10f;
            HasSharedSensorLink = hasSharedSensorLink;
            IsBeamRider = isBeamRider;
            IsBomb = isBomb;
            IsProjectile = isProjectile;
            IsLoalCapable = isLoalCapable;
        }

        public static string ToShortBadge(in OpticalSeekerProfile profile) => profile.SeekerClass switch
        {
            OpticalSeekerClass.EarlyTvContrast => "TV-Contrast",
            OpticalSeekerClass.ModernEoDsmac => "EO/DSMAC",
            OpticalSeekerClass.LaserSalh => "SALH",
            OpticalSeekerClass.LaserBeamRider => "Beam-Rider",
            _ => "Optical"
        };
    }

    public readonly struct LaserLegResult
    {
        public readonly float Transmittance;
        public readonly float ExtinctionPerKm;
        public readonly bool CloudBlocked;
        public readonly bool WeatherAttenuated;
        public readonly IrCloudRelation CloudRelation;

        public LaserLegResult(
            float transmittance,
            float extinctionPerKm,
            bool cloudBlocked,
            bool weatherAttenuated,
            IrCloudRelation cloudRelation)
        {
            Transmittance = transmittance;
            ExtinctionPerKm = extinctionPerKm;
            CloudBlocked = cloudBlocked;
            WeatherAttenuated = weatherAttenuated;
            CloudRelation = cloudRelation;
        }
    }

    public enum TvBackgroundKind
    {
        Sky = 0,
        Sea = 1,
        Land = 2
    }

    public readonly struct TvEoContrastEvalResult
    {
        public readonly float ContrastMultiplier;
        public readonly float BackgroundFactor;
        public readonly float DuskWashoutFactor;
        public readonly float SunGlareFactor;
        public readonly float SeaSprayFactor;
        public readonly bool CloudBlocked;
        public readonly OpticalStatusFlags Flags;
        public readonly IrCloudRelation CloudRelation;

        public TvEoContrastEvalResult(
            float contrastMultiplier,
            float backgroundFactor,
            float duskWashoutFactor,
            float sunGlareFactor,
            float seaSprayFactor,
            bool cloudBlocked,
            OpticalStatusFlags flags,
            IrCloudRelation cloudRelation)
        {
            ContrastMultiplier = contrastMultiplier;
            BackgroundFactor = backgroundFactor;
            DuskWashoutFactor = duskWashoutFactor;
            SunGlareFactor = sunGlareFactor;
            SeaSprayFactor = seaSprayFactor;
            CloudBlocked = cloudBlocked;
            Flags = flags;
            CloudRelation = cloudRelation;
        }
    }

    public readonly struct TvDatalinkError
    {
        public readonly float BearingErrorDeg;
        public readonly float RangeErrorMeters;
        public readonly float AltitudeErrorMeters;

        public TvDatalinkError(float bearingErrorDeg, float rangeErrorMeters, float altitudeErrorMeters)
        {
            BearingErrorDeg = bearingErrorDeg;
            RangeErrorMeters = rangeErrorMeters;
            AltitudeErrorMeters = altitudeErrorMeters;
        }
    }

    public readonly struct LaserLinkEvalResult
    {
        public readonly bool Allowed;
        public readonly float DesignatorToTargetTransmittance;
        public readonly float TargetToSeekerTransmittance;
        public readonly float CombinedTransmittance;
        public readonly OpticalStatusFlags Flags;
        public readonly IrCloudRelation WorstCloudRelation;

        public LaserLinkEvalResult(
            bool allowed,
            float designatorToTargetTransmittance,
            float targetToSeekerTransmittance,
            float combinedTransmittance,
            OpticalStatusFlags flags,
            IrCloudRelation worstCloudRelation)
        {
            Allowed = allowed;
            DesignatorToTargetTransmittance = designatorToTargetTransmittance;
            TargetToSeekerTransmittance = targetToSeekerTransmittance;
            CombinedTransmittance = combinedTransmittance;
            Flags = flags;
            WorstCloudRelation = worstCloudRelation;
        }
    }
}
