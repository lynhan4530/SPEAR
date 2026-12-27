using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Structural IR/IIR seeker hardware generation (calibrated to published capability classes).
    /// </summary>
    public enum IrSeekerGeneration
    {
        RearAspectUncooled = 0,
        RearAspectCooled = 1,
        AllAspectCooledMwir = 2,
        DualBandIir = 3,
        ThermalContrastAsuw = 4,
        ImagingIirAsuwLand = 5
    }

    public enum IrSeekerRole
    {
        AirToAir = 0,
        DualAirSurface = 1,
        AntiShipIir = 2,
        LandIirTerminal = 3,
        DualPassiveRfIir = 4,
        ExcludedNonThermal = 5
    }

    public enum IrFlareCcmTier
    {
        None = 0,
        BasicSlope = 1,
        TwoColorRosette = 2,
        ImagingFpa = 3
    }

    public enum IrDecoyKind
    {
        None = 0,
        AirMtvFlare = 1,
        AirSpectralFlare = 2,
        ShipIrDecoy = 3,
        ShipMultiSpectralDecoy = 4,
        RfOnlyDecoy = 5,
        InvalidDircmHack = 6
    }

    public enum IrCloudRelation
    {
        Clear = 0,
        Scattered = 1,
        BrokenInside = 2,
        BrokenAcross = 3,
        OvercastInside = 4,
        OvercastAcross = 5
    }

    public enum DircmSuiteKind
    {
        None = 0,
        LaircmAaq24 = 1,
        DaircmAaq45 = 2,
        Circm = 3,
        President101KsO = 4,
        LegacyReticleIrcm = 5
    }

    public enum IrFlareCompetitionOutcome
    {
        Target = 0,
        CentroidPull = 1,
        DecoyCaptured = 2
    }

    public enum IrCoastMode
    {
        None = 0,
        InsCoast = 1,
        BallisticCoast = 2
    }

    public readonly struct IrSeekerProfile
    {
        public readonly IrSeekerGeneration Generation;
        public readonly IrSeekerRole Role;
        public readonly IrFlareCcmTier CcmTier;
        public readonly float MwirWeight;
        public readonly float LwirWeight;
        public readonly float BackgroundRejection;
        public readonly float HotCapMultiplier;
        public readonly float SlewRateDegPerSec;
        public readonly float EffectiveGimbalHalfDeg;
        public readonly float TrackIfovHalfDeg;
        public readonly float TwoColorRatioReject;
        public readonly float RiseTimeReject;
        public readonly float KinematicReject;
        public readonly float SunCaptureConeDeg;
        public readonly float SunDwellSeconds;
        public readonly float SunResistanceFactor;
        public readonly float MissingAntiCmBaseline;
        public readonly float DircmResist;
        public readonly float FlareResist;
        public readonly bool HasPassiveRfMode;
        public readonly bool HasInsLoalMemory;
        public readonly float InsDriftDegPerMin;
        public readonly SeekerDataProvenance GimbalProvenance;
        public readonly SeekerDataProvenance ProfileProvenance;

        public bool IsExcludedNonThermal => Role == IrSeekerRole.ExcludedNonThermal;
        public bool IsAsuwOrLand => Role == IrSeekerRole.AntiShipIir || Role == IrSeekerRole.LandIirTerminal ||
            Generation == IrSeekerGeneration.ThermalContrastAsuw || Generation == IrSeekerGeneration.ImagingIirAsuwLand;

        public IrSeekerProfile(
            IrSeekerGeneration generation,
            IrSeekerRole role,
            IrFlareCcmTier ccmTier,
            float mwirWeight,
            float lwirWeight,
            float backgroundRejection,
            float hotCapMultiplier,
            float slewRateDegPerSec,
            float effectiveGimbalHalfDeg,
            float trackIfovHalfDeg,
            float twoColorRatioReject,
            float riseTimeReject,
            float kinematicReject,
            float sunCaptureConeDeg,
            float sunDwellSeconds,
            float sunResistanceFactor,
            float missingAntiCmBaseline,
            float dircmResist = 1.0f,
            float flareResist = 1.0f,
            bool hasPassiveRfMode = false,
            bool hasInsLoalMemory = false,
            float insDriftDegPerMin = 0f,
            SeekerDataProvenance gimbalProvenance = SeekerDataProvenance.Cited,
            SeekerDataProvenance profileProvenance = SeekerDataProvenance.Cited)
        {
            Generation = generation;
            Role = role;
            CcmTier = ccmTier;
            MwirWeight = mwirWeight;
            LwirWeight = lwirWeight;
            BackgroundRejection = backgroundRejection;
            HotCapMultiplier = hotCapMultiplier;
            SlewRateDegPerSec = slewRateDegPerSec;
            EffectiveGimbalHalfDeg = effectiveGimbalHalfDeg;
            TrackIfovHalfDeg = trackIfovHalfDeg;
            TwoColorRatioReject = twoColorRatioReject;
            RiseTimeReject = riseTimeReject;
            KinematicReject = kinematicReject;
            SunCaptureConeDeg = sunCaptureConeDeg;
            SunDwellSeconds = sunDwellSeconds;
            SunResistanceFactor = sunResistanceFactor;
            MissingAntiCmBaseline = missingAntiCmBaseline;
            DircmResist = dircmResist;
            FlareResist = flareResist;
            HasPassiveRfMode = hasPassiveRfMode;
            HasInsLoalMemory = hasInsLoalMemory;
            InsDriftDegPerMin = insDriftDegPerMin;
            GimbalProvenance = gimbalProvenance;
            ProfileProvenance = profileProvenance;
        }

        public static string ToShortBadge(in IrSeekerProfile profile) => profile.Role == IrSeekerRole.ExcludedNonThermal
            ? "EXCL"
            : profile.Generation switch
            {
                IrSeekerGeneration.RearAspectUncooled => "IR-G1",
                IrSeekerGeneration.RearAspectCooled => "IR-G2",
                IrSeekerGeneration.AllAspectCooledMwir => "IR-G3",
                IrSeekerGeneration.DualBandIir => profile.HasPassiveRfMode ? "RF+IIR" : "IIR-G4",
                IrSeekerGeneration.ThermalContrastAsuw => "IR-ASuW",
                IrSeekerGeneration.ImagingIirAsuwLand => profile.HasPassiveRfMode ? "ESM+IIR" : "IIR-ASuW",
                _ => "IR"
            };

        public static string ToBandLabel(in IrSeekerProfile profile) => profile.Generation switch
        {
            IrSeekerGeneration.RearAspectUncooled => "SWIR/MWIR",
            IrSeekerGeneration.RearAspectCooled => "MWIR",
            IrSeekerGeneration.AllAspectCooledMwir => "2C-MWIR",
            IrSeekerGeneration.DualBandIir => "MW/LW FPA",
            IrSeekerGeneration.ThermalContrastAsuw => "MW/LW",
            IrSeekerGeneration.ImagingIirAsuwLand => "LW/MW FPA",
            _ => "IR"
        };
    }

    public readonly struct IrCountermeasureProfile
    {
        public readonly IrDecoyKind Kind;
        public readonly float PeakIntensity;
        public readonly float MwirShare;
        public readonly float LwirShare;
        public readonly float RiseSec;
        public readonly float SustainSec;
        public readonly float DecaySec;
        public readonly float DragCoeffPerSec;
        public readonly float SinkSpeedMps;
        public readonly float LaunchOffsetMeters;
        public readonly SeekerDataProvenance Provenance;

        public bool HasIrReturn => Kind != IrDecoyKind.None &&
            Kind != IrDecoyKind.RfOnlyDecoy &&
            Kind != IrDecoyKind.InvalidDircmHack &&
            PeakIntensity > 0f;

        public bool IsShipDecoy => Kind == IrDecoyKind.ShipIrDecoy || Kind == IrDecoyKind.ShipMultiSpectralDecoy;

        public IrCountermeasureProfile(
            IrDecoyKind kind,
            float peakIntensity,
            float mwirShare,
            float riseSec,
            float sustainSec,
            float decaySec,
            float dragCoeffPerSec,
            float sinkSpeedMps,
            float launchOffsetMeters,
            SeekerDataProvenance provenance = SeekerDataProvenance.Cited)
        {
            Kind = kind;
            if (kind == IrDecoyKind.None || kind == IrDecoyKind.RfOnlyDecoy || kind == IrDecoyKind.InvalidDircmHack)
            {
                PeakIntensity = 0f;
                MwirShare = 0f;
                LwirShare = 0f;
            }
            else
            {
                PeakIntensity = peakIntensity < 0f ? 0f : peakIntensity;
                MwirShare = Math.Clamp(mwirShare, 0f, 1f);
                LwirShare = 1f - MwirShare;
            }
            RiseSec = riseSec > 0.01f ? riseSec : 0.15f;
            SustainSec = sustainSec >= 0f ? sustainSec : 0f;
            DecaySec = decaySec > 0.1f ? decaySec : 1.0f;
            DragCoeffPerSec = dragCoeffPerSec >= 0f ? dragCoeffPerSec : 0f;
            SinkSpeedMps = sinkSpeedMps >= 0f ? sinkSpeedMps : 0f;
            LaunchOffsetMeters = launchOffsetMeters >= 0f ? launchOffsetMeters : 0f;
            Provenance = provenance;
        }
    }

    public readonly struct DircmSuiteProfile
    {
        public readonly DircmSuiteKind Kind;
        public readonly string DisplayName;
        public readonly float MaxRangeMeters;
        public readonly float MinRangeMeters;
        public readonly float MinElevationDeg;
        public readonly float MaxElevationDeg;
        public readonly int MaxSimultaneousThreats;
        public readonly float DwellMultiplier;
        public readonly bool IsActiveLaser;

        public bool IsValid => Kind != DircmSuiteKind.None;

        public DircmSuiteProfile(
            DircmSuiteKind kind,
            string displayName,
            float maxRangeMeters,
            float minRangeMeters,
            float minElevationDeg,
            float maxElevationDeg,
            int maxSimultaneousThreats,
            float dwellMultiplier,
            bool isActiveLaser)
        {
            Kind = kind;
            DisplayName = displayName ?? string.Empty;
            MaxRangeMeters = maxRangeMeters;
            MinRangeMeters = minRangeMeters;
            MinElevationDeg = minElevationDeg;
            MaxElevationDeg = maxElevationDeg;
            MaxSimultaneousThreats = maxSimultaneousThreats;
            DwellMultiplier = dwellMultiplier;
            IsActiveLaser = isActiveLaser;
        }
    }

    public readonly struct IrDecoyCandidate
    {
        public readonly int CloudUid;
        public readonly float AngleToTargetDeg;
        public readonly float RangeMeters;
        public readonly float RelativeSpeedMps;
        public readonly float AgeSec;
        public readonly float EffectiveMwir;
        public readonly float EffectiveLwir;
        public readonly float RiseSec;
        public readonly bool IsShipDecoy;

        public IrDecoyCandidate(
            int cloudUid,
            float angleToTargetDeg,
            float rangeMeters,
            float relativeSpeedMps,
            float ageSec,
            float effectiveMwir,
            float effectiveLwir,
            float riseSec,
            bool isShipDecoy)
        {
            CloudUid = cloudUid;
            AngleToTargetDeg = angleToTargetDeg;
            RangeMeters = rangeMeters;
            RelativeSpeedMps = relativeSpeedMps;
            AgeSec = ageSec;
            EffectiveMwir = effectiveMwir;
            EffectiveLwir = effectiveLwir;
            RiseSec = riseSec;
            IsShipDecoy = isShipDecoy;
        }
    }

    public readonly struct IrFlareCompetitionResult
    {
        public readonly IrFlareCompetitionOutcome Outcome;
        public readonly int BestCandidateIndex;
        public readonly float TargetPower;
        public readonly float TotalEffectiveDecoyPower;
        public readonly float CentroidWeight01;
        public readonly float BestColorFactor;
        public readonly float BestRiseFactor;
        public readonly float BestKinematicFactor;

        public IrFlareCompetitionResult(
            IrFlareCompetitionOutcome outcome,
            int bestCandidateIndex,
            float targetPower,
            float totalEffectiveDecoyPower,
            float centroidWeight01,
            float bestColorFactor,
            float bestRiseFactor,
            float bestKinematicFactor)
        {
            Outcome = outcome;
            BestCandidateIndex = bestCandidateIndex;
            TargetPower = targetPower;
            TotalEffectiveDecoyPower = totalEffectiveDecoyPower;
            CentroidWeight01 = centroidWeight01;
            BestColorFactor = bestColorFactor;
            BestRiseFactor = bestRiseFactor;
            BestKinematicFactor = bestKinematicFactor;
        }
    }

    public struct IrSeekerExternalOverride
    {
        public IrSeekerGeneration? Generation;
        public IrSeekerRole? Role;
        public float? SlewRateDegPerSec;
        public float? GimbalHalfDeg;
        public float? TrackIfovHalfDeg;
        public float? TwoColorRatioReject;
        public float? RiseTimeReject;
        public float? KinematicReject;
        public float? SunCaptureConeDeg;
        public float? DircmResist;
        public float? FlareResist;

        public bool HasValues => Generation.HasValue || Role.HasValue || SlewRateDegPerSec.HasValue ||
            GimbalHalfDeg.HasValue || TrackIfovHalfDeg.HasValue || TwoColorRatioReject.HasValue ||
            RiseTimeReject.HasValue || KinematicReject.HasValue || SunCaptureConeDeg.HasValue ||
            DircmResist.HasValue || FlareResist.HasValue;

        internal void Overlay(in IrSeekerExternalOverride other)
        {
            Generation = other.Generation ?? Generation;
            Role = other.Role ?? Role;
            SlewRateDegPerSec = other.SlewRateDegPerSec ?? SlewRateDegPerSec;
            GimbalHalfDeg = other.GimbalHalfDeg ?? GimbalHalfDeg;
            TrackIfovHalfDeg = other.TrackIfovHalfDeg ?? TrackIfovHalfDeg;
            TwoColorRatioReject = other.TwoColorRatioReject ?? TwoColorRatioReject;
            RiseTimeReject = other.RiseTimeReject ?? RiseTimeReject;
            KinematicReject = other.KinematicReject ?? KinematicReject;
            SunCaptureConeDeg = other.SunCaptureConeDeg ?? SunCaptureConeDeg;
            DircmResist = other.DircmResist ?? DircmResist;
            FlareResist = other.FlareResist ?? FlareResist;
        }
    }

    public struct IrSeekerCatalogRow
    {
        public string FileName;
        public string DisplayName;
        public bool IsAawIr;
        public bool IsAsuwOrLandIir;
        public bool IsRearAspectOnly;
        public bool HasExplicitGimbalFov;
        public float SeekerGimbalFovDeg;
        public bool HasExplicitAntiCmBonus;
        public float AntiCmBonus;
        public bool TargetMemory;
        public bool HasMidCourse;
        public bool HasExplicitInsDrift;
        public float InsDriftDegPerMin;
    }
}
