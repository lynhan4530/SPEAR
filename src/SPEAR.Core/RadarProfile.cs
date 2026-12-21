using System;

namespace SPEAR.Core
{
    public enum RadarAntennaKind
    {
        Mechanical2D = 0,
        Mechanical3D = 1,
        Pesa = 2,
        Aesa = 3
    }

    public enum RadarSignalClass
    {
        NonCoherentPulse = 0,
        Mti = 1,
        EarlyPulseDoppler = 2,
        ModernDigitalPd = 3
    }

    public enum RadarDataProvenance
    {
        Fallback = 0,
        Ini = 1,
        Catalog = 2,
        External = 3
    }

    public enum RadarTargetDomain
    {
        NonCombat = 0,
        Airborne = 1,
        SurfaceVessel = 2,
        SubmarinePeriscope = 3,
        LandUnit = 4
    }

    public enum RadarArrayTopology
    {
        None = 0,
        SingleFixedFace = 1,
        RepositionableFace = 2,
        FourFaceFixed = 3,
        SixFaceFixed = 4,
        ThreeFaceFixed = 5,
        SideLookingEndfire = 6,
        SideLookingDual = 7,
        RotatingPhasedArray = 8
    }

    public enum RadarConfirmMode
    {
        Default = 0,
        SingleSweep = 1,
        TwoSweep = 2
    }

    /// <summary>
    /// Immutable orthogonal radar profile shared across SearchRadar, FireControlRadar,
    /// and launch/firing-gate range checks. Antenna steering is decoupled from DSP class.
    /// </summary>
    public readonly struct RadarProfile
    {
        public readonly RadarAntennaKind Antenna;
        public readonly RadarSignalClass SignalClass;
        public readonly RfBand Band;
        public readonly float WavelengthMeters;
        public readonly bool Is3D;
        public readonly bool IsAwacs;
        public readonly bool IsSlavedIlluminator;
        public readonly bool IsMaritimePeriscopeOptimized;
        public readonly bool IsTargeting;

        public readonly bool HasDopplerNotch;
        public readonly float NotchHalfWidthKt;
        public readonly float LookdownSeaSS0;
        public readonly float LookdownSeaSS6;
        public readonly float LookdownLand;
        public readonly float NotchFloorSea;
        public readonly float NotchFloorLand;
        public readonly float MultipathResistance;
        public readonly float SurfaceClutterRejection;
        public readonly float FcrCoastSeconds;
        public readonly RadarArrayTopology ArrayTopology;
        public readonly float FaceAzimuthOffsetDeg;
        public readonly float FaceCantDeg;
        public readonly float ElevationRollOffStartDeg;
        public readonly float MaxElevationDeg;
        public readonly float NominalSweepPeriodSec;
        public readonly RadarConfirmMode ConfirmMode;
        public readonly RadarDataProvenance Provenance;

        public RadarProfile(
            RadarAntennaKind antenna,
            RadarSignalClass signalClass,
            RfBand band,
            float wavelengthMeters,
            bool is3D,
            bool isAwacs,
            bool isSlavedIlluminator,
            bool isMaritimePeriscopeOptimized,
            bool isTargeting,
            bool hasDopplerNotch,
            float notchHalfWidthKt,
            float lookdownSeaSS0,
            float lookdownSeaSS6,
            float lookdownLand,
            float notchFloorSea,
            float notchFloorLand,
            float multipathResistance,
            float surfaceClutterRejection,
            float fcrCoastSeconds,
            RadarDataProvenance provenance,
            RadarArrayTopology arrayTopology = RadarArrayTopology.None,
            float faceAzimuthOffsetDeg = 0f,
            float faceCantDeg = 0f,
            float elevationRollOffStartDeg = -1f,
            float maxElevationDeg = -1f,
            float nominalSweepPeriodSec = 0f,
            RadarConfirmMode confirmMode = RadarConfirmMode.Default)
        {
            Antenna = antenna;
            SignalClass = signalClass;
            Band = band;
            WavelengthMeters = MathF.Max(0.005f, float.IsFinite(wavelengthMeters) && wavelengthMeters > 0.001f
                ? wavelengthMeters
                : GetNominalWavelengthMeters(band));
            Is3D = is3D;
            IsAwacs = isAwacs;
            IsSlavedIlluminator = isSlavedIlluminator;
            IsMaritimePeriscopeOptimized = isMaritimePeriscopeOptimized;
            IsTargeting = isTargeting;
            HasDopplerNotch = hasDopplerNotch;
            NotchHalfWidthKt = MathF.Max(0f, float.IsFinite(notchHalfWidthKt) ? notchHalfWidthKt : 0f);
            LookdownSeaSS0 = Clamp(lookdownSeaSS0, 0.15f, 1f);
            LookdownSeaSS6 = Clamp(lookdownSeaSS6, 0.15f, LookdownSeaSS0);
            LookdownLand = Clamp(lookdownLand, 0.12f, 1f);
            NotchFloorSea = Clamp(notchFloorSea, 0.10f, 1f);
            NotchFloorLand = Clamp(notchFloorLand, 0.10f, 1f);
            MultipathResistance = Clamp(multipathResistance, 0f, 0.95f);
            SurfaceClutterRejection = Clamp(surfaceClutterRejection, 0f, 0.95f);
            FcrCoastSeconds = Clamp(fcrCoastSeconds, 0.5f, 6.0f);
            ArrayTopology = (antenna == RadarAntennaKind.Mechanical2D || antenna == RadarAntennaKind.Mechanical3D)
                ? RadarArrayTopology.None
                : arrayTopology;
            FaceAzimuthOffsetDeg = float.IsFinite(faceAzimuthOffsetDeg) ? faceAzimuthOffsetDeg : 0f;
            FaceCantDeg = Clamp(faceCantDeg, -30f, 45f);
            DeriveDefaultElevationEnvelope(
                antenna, ArrayTopology, isAwacs, isMaritimePeriscopeOptimized, isTargeting,
                out float defRollStart, out float defMaxEl);
            float effMaxEl = (float.IsFinite(maxElevationDeg) && maxElevationDeg > 1f)
                ? Clamp(maxElevationDeg, 10f, 90f)
                : defMaxEl;
            float effRollStart = (float.IsFinite(elevationRollOffStartDeg) && elevationRollOffStartDeg >= 0f)
                ? Clamp(elevationRollOffStartDeg, 0f, effMaxEl - 1f)
                : DeriveRollOffStartForMaxEl(effMaxEl, defRollStart, defMaxEl);
            MaxElevationDeg = effMaxEl;
            ElevationRollOffStartDeg = MathF.Min(effRollStart, MathF.Max(0f, effMaxEl - 1f));
            NominalSweepPeriodSec = (float.IsFinite(nominalSweepPeriodSec) && nominalSweepPeriodSec > 0.01f)
                ? Clamp(nominalSweepPeriodSec, 0.5f, 30.0f)
                : 0f;
            ConfirmMode = confirmMode;
            Provenance = provenance;
        }

        public static void DeriveDefaultElevationEnvelope(
            RadarAntennaKind antenna,
            RadarArrayTopology topology,
            bool isAwacs,
            bool isMaritimePeriscopeOptimized,
            bool isTargeting,
            out float rollOffStartDeg,
            out float maxElDeg)
        {
            if (isAwacs && !isMaritimePeriscopeOptimized)
            {
                rollOffStartDeg = 20f;
                maxElDeg = 30f;
                return;
            }

            if (isTargeting)
            {
                if (topology == RadarArrayTopology.FourFaceFixed ||
                    topology == RadarArrayTopology.SixFaceFixed ||
                    topology == RadarArrayTopology.ThreeFaceFixed)
                {
                    rollOffStartDeg = 72f;
                    maxElDeg = 80f;
                    return;
                }
                rollOffStartDeg = 78f;
                maxElDeg = 85f;
                return;
            }

            switch (topology)
            {
                case RadarArrayTopology.FourFaceFixed:
                case RadarArrayTopology.SixFaceFixed:
                case RadarArrayTopology.ThreeFaceFixed:
                case RadarArrayTopology.SingleFixedFace:
                case RadarArrayTopology.RepositionableFace:
                    rollOffStartDeg = 72f;
                    maxElDeg = 80f;
                    return;
                case RadarArrayTopology.RotatingPhasedArray:
                    rollOffStartDeg = 65f;
                    maxElDeg = 78f;
                    return;
            }

            if (antenna == RadarAntennaKind.Mechanical3D)
            {
                rollOffStartDeg = 55f;
                maxElDeg = 70f;
            }
            else
            {
                rollOffStartDeg = 40f;
                maxElDeg = 55f;
            }
        }

        private static float DeriveRollOffStartForMaxEl(float maxEl, float defRollStart, float defMaxEl)
        {
            if (MathF.Abs(maxEl - defMaxEl) < 0.01f)
                return defRollStart;
            if (MathF.Abs(maxEl - 83f) < 0.5f)
                return 72f;
            if (MathF.Abs(maxEl - 30f) < 0.5f)
                return 20f;
            return MathF.Max(0f, maxEl - 12f);
        }

        public static float GetNominalWavelengthMeters(RfBand band) => band switch
        {
            RfBand.Vhf => 1.50f,
            RfBand.Uhf => 0.60f,
            RfBand.L => 0.23f,
            RfBand.S => 0.10f,
            RfBand.C => 0.055f,
            RfBand.X => 0.030f,
            RfBand.Ku => 0.020f,
            RfBand.K => 0.0136f,
            RfBand.Ka => 0.0086f,
            _ => 0.030f
        };

        public static RadarProfile Create(
            RadarAntennaKind antenna,
            RadarSignalClass signalClass,
            RfBand band,
            float wavelengthMeters = 0f,
            bool is3D = false,
            bool isAwacs = false,
            bool isSlavedIlluminator = false,
            bool isMaritimePeriscopeOptimized = false,
            bool isTargeting = false,
            RadarDataProvenance provenance = RadarDataProvenance.Fallback,
            RadarArrayTopology arrayTopology = RadarArrayTopology.None,
            float faceAzimuthOffsetDeg = 0f,
            float faceCantDeg = 0f,
            float elevationRollOffStartDeg = -1f,
            float maxElevationDeg = -1f,
            float nominalSweepPeriodSec = 0f,
            RadarConfirmMode confirmMode = RadarConfirmMode.Default)
        {
            bool hasDoppler = signalClass != RadarSignalClass.NonCoherentPulse;
            float notchKt;
            float sea0;
            float sea6;
            float land;
            float nfSea;
            float nfLand;
            float mpRes;
            float surfRej;
            float fcrCoast;

            switch (signalClass)
            {
                case RadarSignalClass.NonCoherentPulse:
                    notchKt = 0f;
                    sea0 = 0.62f;
                    sea6 = 0.34f;
                    land = 0.24f;
                    nfSea = 0.34f;
                    nfLand = 0.24f;
                    mpRes = 0.15f;
                    surfRej = 0.25f;
                    fcrCoast = 1.5f;
                    break;

                case RadarSignalClass.Mti:
                    notchKt = 40f;
                    sea0 = 0.80f;
                    sea6 = 0.56f;
                    land = 0.48f;
                    nfSea = 0.42f;
                    nfLand = 0.30f;
                    mpRes = 0.35f;
                    surfRej = 0.45f;
                    fcrCoast = 1.5f;
                    break;

                case RadarSignalClass.EarlyPulseDoppler:
                    notchKt = 60f;
                    sea0 = 0.90f;
                    sea6 = 0.76f;
                    land = 0.72f;
                    nfSea = 0.26f;
                    nfLand = 0.18f;
                    mpRes = 0.55f;
                    surfRej = 0.55f;
                    fcrCoast = 2.5f;
                    break;

                default: // ModernDigitalPd
                    notchKt = antenna == RadarAntennaKind.Aesa ? 28f : 32f;
                    sea0 = antenna == RadarAntennaKind.Aesa ? 0.98f : 0.96f;
                    sea6 = antenna == RadarAntennaKind.Aesa ? 0.90f : 0.88f;
                    land = antenna == RadarAntennaKind.Aesa ? 0.88f : 0.86f;
                    nfSea = antenna == RadarAntennaKind.Aesa ? 0.38f : 0.34f;
                    nfLand = antenna == RadarAntennaKind.Aesa ? 0.28f : 0.24f;
                    mpRes = antenna == RadarAntennaKind.Aesa ? 0.80f : 0.72f;
                    surfRej = antenna == RadarAntennaKind.Aesa ? 0.80f : 0.72f;
                    fcrCoast = 3.5f;
                    break;
            }

            if (antenna == RadarAntennaKind.Pesa && fcrCoast < 3.0f)
                fcrCoast = 3.0f;

            if (isMaritimePeriscopeOptimized)
                surfRej = MathF.Min(0.92f, surfRej + 0.25f);

            float wl = (float.IsFinite(wavelengthMeters) && wavelengthMeters > 0.001f)
                ? MathF.Max(0.005f, wavelengthMeters)
                : GetNominalWavelengthMeters(band);

            return new RadarProfile(
                antenna,
                signalClass,
                band,
                wl,
                is3D || antenna == RadarAntennaKind.Mechanical3D || antenna == RadarAntennaKind.Pesa || antenna == RadarAntennaKind.Aesa || isTargeting,
                isAwacs,
                isSlavedIlluminator,
                isMaritimePeriscopeOptimized,
                isTargeting,
                hasDoppler,
                notchKt,
                sea0,
                sea6,
                land,
                nfSea,
                nfLand,
                mpRes,
                surfRej,
                fcrCoast,
                provenance,
                arrayTopology,
                faceAzimuthOffsetDeg,
                faceCantDeg,
                elevationRollOffStartDeg,
                maxElevationDeg,
                nominalSweepPeriodSec,
                confirmMode);
        }

        public RadarProfile WithOverrides(
            RadarAntennaKind? antenna = null,
            RadarSignalClass? signalClass = null,
            RfBand? band = null,
            bool? is3D = null,
            bool? isAwacs = null,
            bool? isSlavedIlluminator = null,
            bool? isMaritimePeriscopeOptimized = null,
            float? notchHalfWidthKt = null,
            float? lookdownSeaScale = null,
            float? lookdownLandScale = null,
            float? multipathResistance = null,
            float? fcrCoastSeconds = null,
            RadarDataProvenance provenance = RadarDataProvenance.External,
            RadarArrayTopology? arrayTopology = null,
            float? faceAzimuthOffsetDeg = null,
            float? faceCantDeg = null,
            float? elevationRollOffStartDeg = null,
            float? maxElevationDeg = null,
            float? nominalSweepPeriodSec = null,
            RadarConfirmMode? confirmMode = null)
        {
            RadarAntennaKind effAnt = antenna ?? Antenna;
            RadarSignalClass effSig = signalClass ?? SignalClass;
            RfBand effBand = band ?? Band;
            bool effMpa = isMaritimePeriscopeOptimized ?? IsMaritimePeriscopeOptimized;
            bool effAwacs = isAwacs ?? IsAwacs;
            bool effIsMech = effAnt == RadarAntennaKind.Mechanical2D || effAnt == RadarAntennaKind.Mechanical3D;
            RadarArrayTopology effTopo = arrayTopology ?? (effIsMech
                ? RadarArrayTopology.None
                : (ArrayTopology != RadarArrayTopology.None ? ArrayTopology : RadarArrayTopology.RotatingPhasedArray));

            bool rederive = antenna.HasValue || signalClass.HasValue || band.HasValue ||
                isMaritimePeriscopeOptimized.HasValue || isAwacs.HasValue || arrayTopology.HasValue;
            bool topologyOrAwacsChanged = (effTopo != ArrayTopology) || (effAwacs != IsAwacs) || (effMpa != IsMaritimePeriscopeOptimized);

            float effAzOffset = faceAzimuthOffsetDeg ?? (topologyOrAwacsChanged
                ? (effTopo == RadarArrayTopology.FourFaceFixed ? 45f : (effTopo == RadarArrayTopology.SixFaceFixed ? 30f : 0f))
                : FaceAzimuthOffsetDeg);
            float effCant = faceCantDeg ?? (topologyOrAwacsChanged
                ? (effTopo == RadarArrayTopology.FourFaceFixed || effTopo == RadarArrayTopology.SixFaceFixed || effTopo == RadarArrayTopology.ThreeFaceFixed
                    ? (effAwacs ? 0f : 15f)
                    : (effTopo == RadarArrayTopology.RotatingPhasedArray && !effAwacs && !effMpa ? 15f : 0f))
                : FaceCantDeg);
            float effRollOff = elevationRollOffStartDeg ?? (topologyOrAwacsChanged ? -1f : ElevationRollOffStartDeg);
            float effMaxEl = maxElevationDeg ?? (topologyOrAwacsChanged ? -1f : MaxElevationDeg);
            float effSweep = nominalSweepPeriodSec ?? NominalSweepPeriodSec;
            RadarConfirmMode effConfirm = confirmMode ?? ConfirmMode;

            bool effIs3D = is3D ?? (antenna.HasValue
                ? (effAnt != RadarAntennaKind.Mechanical2D || IsTargeting)
                : Is3D);

            RadarProfile b = rederive
                ? Create(
                    effAnt, effSig, effBand,
                    band.HasValue ? GetNominalWavelengthMeters(effBand) : WavelengthMeters,
                    effIs3D,
                    effAwacs,
                    isSlavedIlluminator ?? IsSlavedIlluminator,
                    effMpa,
                    IsTargeting,
                    provenance,
                    effTopo,
                    effAzOffset,
                    effCant,
                    effRollOff,
                    effMaxEl,
                    effSweep,
                    effConfirm)
                : this;

            float seaScale = lookdownSeaScale.HasValue ? Clamp(lookdownSeaScale.Value, 0.25f, 1.5f) : 1f;
            float landScale = lookdownLandScale.HasValue ? Clamp(lookdownLandScale.Value, 0.25f, 1.5f) : 1f;
            float effNotch = notchHalfWidthKt.HasValue ? MathF.Max(0f, notchHalfWidthKt.Value) : b.NotchHalfWidthKt;
            bool effHasDoppler = notchHalfWidthKt.HasValue ? effNotch > 0.1f : b.HasDopplerNotch;

            return new RadarProfile(
                b.Antenna,
                b.SignalClass,
                b.Band,
                b.WavelengthMeters,
                effIs3D,
                effAwacs,
                isSlavedIlluminator ?? b.IsSlavedIlluminator,
                effMpa,
                b.IsTargeting,
                effHasDoppler,
                effNotch,
                Clamp(b.LookdownSeaSS0 * seaScale, 0.15f, 1f),
                Clamp(b.LookdownSeaSS6 * seaScale, 0.15f, 1f),
                Clamp(b.LookdownLand * landScale, 0.12f, 1f),
                b.NotchFloorSea,
                b.NotchFloorLand,
                multipathResistance ?? b.MultipathResistance,
                b.SurfaceClutterRejection,
                fcrCoastSeconds ?? b.FcrCoastSeconds,
                provenance,
                effTopo,
                effAzOffset,
                effCant,
                elevationRollOffStartDeg ?? (topologyOrAwacsChanged ? -1f : b.ElevationRollOffStartDeg),
                maxElevationDeg ?? (topologyOrAwacsChanged ? -1f : b.MaxElevationDeg),
                effSweep,
                effConfirm);
        }

        public string ToShortTopologyLabel() => ArrayTopology switch
        {
            RadarArrayTopology.FourFaceFixed => "4-Face",
            RadarArrayTopology.SixFaceFixed => "6-Face",
            RadarArrayTopology.ThreeFaceFixed => "3-Face",
            RadarArrayTopology.SingleFixedFace => "1-Face",
            RadarArrayTopology.RepositionableFace => "Swash",
            RadarArrayTopology.SideLookingDual => "Side",
            RadarArrayTopology.SideLookingEndfire => "MESA",
            RadarArrayTopology.RotatingPhasedArray => "RotPA",
            _ => "Dish"
        };

        public string ToShortBadge()
        {
            string ant = Antenna switch
            {
                RadarAntennaKind.Aesa => "AESA",
                RadarAntennaKind.Pesa => "PESA",
                RadarAntennaKind.Mechanical3D => "3D",
                _ => "2D"
            };
            string sig = SignalClass switch
            {
                RadarSignalClass.ModernDigitalPd => "DigPD",
                RadarSignalClass.EarlyPulseDoppler => "PD",
                RadarSignalClass.Mti => "MTI",
                _ => "Pulse"
            };
            if (IsSlavedIlluminator)
                return $"{ant}/{sig} [Slaved CW]";
            if (IsMaritimePeriscopeOptimized)
                return $"{ant}/{sig} [MPA]";
            return $"{ant}/{sig}";
        }

        private static float Clamp(float v, float min, float max)
        {
            if (!float.IsFinite(v)) return min;
            return v < min ? min : (v > max ? max : v);
        }
    }
}
