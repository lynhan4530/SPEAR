#nullable disable
using System;

namespace DynamicEwMod.Data
{
    public enum RadarEccmTier
    {
        LegacyMechanical,
        Monopulse,
        PESA,
        AESA,
        LPI
    }

    public enum EcmArchitecture
    {
        Barrage,
        Spot,
        Deceptive,
        MultiBeamAESA
    }

    public enum SeekerEccmTier
    {
        ConicalScan,
        EarlyMonopulse,
        ModernMonopulse,
        AESA_Imaging
    }

    [Flags]
    public enum AutoEwKnob
    {
        None = 0,
        RadarPosture = 1 << 0,
        JammerFocusAndMode = 1 << 1,
        PodStrategy = 1 << 2,
        QuietJamming = 1 << 3,
        Surge = 1 << 4,
        All = RadarPosture | JammerFocusAndMode | PodStrategy | QuietJamming | Surge
    }

    public enum RadarEnergyMode
    {
        Lpi,
        Balanced,
        BurnThrough
    }

    public enum JammerEnergyMode
    {
        Wide,
        Spot
    }

    public enum JammerFocusBand
    {
        Auto,
        AirSearch,
        FireControl,
        MissileSeekers
    }

    public enum EwMapScope
    {
        Ship,
        Group,
        Fleet
    }

    public enum JammerPowerSource
    {
        ShipOrLand = 0,
        AirborneInternalGen = 1,
        AirborneRatPod = 2
    }

    [Flags]
    public enum EcmCapabilities { None = 0, C2Attack = 1 << 0 }
    public enum AirborneEaMode { RadarEa = 0, Hybrid = 1, C2Attack = 2 }
    public enum C2DisruptionLevel { None, Light, Heavy, Severe }
    public enum C2BandClass { None, PrimaryCommsVhUhfL, MidCommsS, UpperCommsC, HighRadarXKu }

    public readonly struct AirframeEwProfile
    {
        public readonly AirframeEwBusClass BusClass;
        public readonly EcmCapabilities Capabilities;
        public readonly AirborneEaMode DefaultEaMode;

        public AirframeEwProfile(AirframeEwBusClass busClass, EcmCapabilities capabilities = EcmCapabilities.None,
            AirborneEaMode defaultEaMode = AirborneEaMode.RadarEa)
        {
            BusClass = busClass;
            Capabilities = capabilities;
            DefaultEaMode = (capabilities & EcmCapabilities.C2Attack) != 0 && (uint)defaultEaMode <= 2
                ? defaultEaMode : AirborneEaMode.RadarEa;
        }
    }

    public enum AirbornePodStrategy
    {
        AutoSplit = 0,
        FullCorridor = 1,
        EcoLoiter = 2
    }

    public enum AirframeEwBusClass
    {
        None = 0,
        TacticalFighterBus = 1,
        HeavyApuBus = 2
    }

    public enum ArmGeneration
    {
        None = 0,
        Gen1NoMemory = 1,
        Gen2InsMemory = 2,
        Gen3DualModeMmw = 3
    }

    public enum CounterArmMode
    {
        Off = 0,
        AutoShutoff = 1,
        Blinking = 2
    }

    public enum CounterArmUnitPhase
    {
        Inactive = 0,
        Standby = 1,
        Reacting = 2,
        Dark = 3,
        BlinkTransmit = 4,
        TriageHoldActive = 5,
        WarmingUp = 6,
        ManualOverride = 7
    }

    public readonly struct RadarEwProfile
    {
        public readonly RadarEccmTier Tier;
        public readonly float BaseJamResistance;
        public readonly float FirstSidelobeDb;
        public readonly float FarSidelobeDb;
        public readonly float AdaptiveNullingDb;
        public readonly bool CanElectronicSteer;
        public readonly float OwnShipBlankingFactor;
        public readonly float BaselineEsmPowerMult;
        public readonly bool Is3DPencilBeam;
        public readonly float VerticalBeamWidthDeg;

        public RadarEwProfile(
            RadarEccmTier tier,
            float baseJamResistance,
            float firstSidelobeDb,
            float farSidelobeDb,
            float adaptiveNullingDb,
            bool canElectronicSteer,
            float ownShipBlankingFactor,
            float baselineEsmPowerMult)
            : this(
                tier,
                baseJamResistance,
                firstSidelobeDb,
                farSidelobeDb,
                adaptiveNullingDb,
                canElectronicSteer,
                ownShipBlankingFactor,
                baselineEsmPowerMult,
                tier >= RadarEccmTier.PESA,
                tier >= RadarEccmTier.PESA ? 3.5f : 30.0f)
        {
        }

        public RadarEwProfile(
            RadarEccmTier tier,
            float baseJamResistance,
            float firstSidelobeDb,
            float farSidelobeDb,
            float adaptiveNullingDb,
            bool canElectronicSteer,
            float ownShipBlankingFactor,
            float baselineEsmPowerMult,
            bool is3DPencilBeam,
            float verticalBeamWidthDeg)
        {
            Tier = tier;
            BaseJamResistance = baseJamResistance;
            FirstSidelobeDb = firstSidelobeDb;
            FarSidelobeDb = farSidelobeDb;
            AdaptiveNullingDb = adaptiveNullingDb;
            CanElectronicSteer = canElectronicSteer;
            OwnShipBlankingFactor = ownShipBlankingFactor;
            BaselineEsmPowerMult = baselineEsmPowerMult;
            Is3DPencilBeam = is3DPencilBeam;
            VerticalBeamWidthDeg = verticalBeamWidthDeg > 0.1f ? verticalBeamWidthDeg : (is3DPencilBeam ? 3.5f : 30.0f);
        }

        public static RadarEwProfile FromTier(
            RadarEccmTier tier,
            float iniJamResistance,
            bool? is3DOverride = null,
            float verticalBeamWidthDeg = 0f)
        {
            float baseJr;
            float firstSl;
            float farSl;
            float nullDb;
            bool canSteer;
            float ownBlank;
            float baseEsm;

            switch (tier)
            {
                case RadarEccmTier.LegacyMechanical:
                    baseJr = 0.00f;
                    firstSl = -18f;
                    farSl = -24f;
                    nullDb = 0f;
                    canSteer = false;
                    ownBlank = 0.60f;
                    baseEsm = 1.00f;
                    break;
                case RadarEccmTier.Monopulse:
                    baseJr = 0.25f;
                    firstSl = -24f;
                    farSl = -30f;
                    nullDb = 3f;
                    canSteer = false;
                    ownBlank = 0.40f;
                    baseEsm = 1.00f;
                    break;
                case RadarEccmTier.PESA:
                    baseJr = 0.50f;
                    firstSl = -32f;
                    farSl = -38f;
                    nullDb = 6f;
                    canSteer = true;
                    ownBlank = 0.20f;
                    baseEsm = 1.00f;
                    break;
                case RadarEccmTier.AESA:
                    baseJr = 0.74f;
                    firstSl = -42f;
                    farSl = -48f;
                    nullDb = 12f;
                    canSteer = true;
                    ownBlank = 0.08f;
                    baseEsm = 0.85f;
                    break;
                case RadarEccmTier.LPI:
                default:
                    baseJr = 0.82f;
                    firstSl = -48f;
                    farSl = -55f;
                    nullDb = 14f;
                    canSteer = true;
                    ownBlank = 0.06f;
                    baseEsm = 0.42f;
                    break;
            }

            float jr = Math.Max(iniJamResistance, baseJr);
            if (iniJamResistance < 0.999f)
            {
                jr = Math.Min(0.95f, Math.Max(0f, jr));
            }
            else
            {
                jr = 1.0f;
            }

            bool is3D = is3DOverride ?? (tier >= RadarEccmTier.PESA);
            float vbw = verticalBeamWidthDeg > 0.1f
                ? verticalBeamWidthDeg
                : (is3D ? (tier >= RadarEccmTier.AESA ? 3.0f : 3.5f) : 30.0f);

            return new RadarEwProfile(tier, jr, firstSl, farSl, nullDb, canSteer, ownBlank, baseEsm, is3D, vbw);
        }
    }

    public readonly struct EcmEwProfile
    {
        public readonly EcmArchitecture Architecture;
        public readonly int SimultaneousBands;
        public readonly float DefaultCoverRangeNm;
        public readonly JammerPowerSource PowerSource;
        public readonly EcmCapabilities Capabilities;
        public readonly AirborneEaMode DefaultEaMode;
        public readonly float C2PowerScale;
        public readonly string ArrayGroup;
        public readonly bool HasBodySector;
        public readonly float SectorMinDeg, SectorMaxDeg;
        public bool HasArrayGroup => !string.IsNullOrEmpty(ArrayGroup);
        public bool IsC2AttackCapable => (Capabilities & EcmCapabilities.C2Attack) != 0;

        public EcmEwProfile(EcmArchitecture architecture, int simultaneousBands)
            : this(architecture, simultaneousBands, 0f, JammerPowerSource.ShipOrLand)
        {
        }

        public EcmEwProfile(EcmArchitecture architecture, int simultaneousBands, float defaultCoverRangeNm)
            : this(architecture, simultaneousBands, defaultCoverRangeNm, JammerPowerSource.ShipOrLand)
        {
        }

        public EcmEwProfile(
            EcmArchitecture architecture,
            int simultaneousBands,
            float defaultCoverRangeNm,
            JammerPowerSource powerSource)
            : this(architecture, simultaneousBands, defaultCoverRangeNm, powerSource, EcmCapabilities.None) { }

        public EcmEwProfile(EcmArchitecture architecture, int simultaneousBands, float defaultCoverRangeNm,
            JammerPowerSource powerSource, EcmCapabilities capabilities, AirborneEaMode defaultEaMode = AirborneEaMode.RadarEa,
            float c2PowerScale = 1f, string arrayGroup = null, bool hasBodySector = false,
            float sectorMinDeg = -180f, float sectorMaxDeg = 180f)
        {
            Capabilities = capabilities;
            DefaultEaMode = (capabilities & EcmCapabilities.C2Attack) != 0 && (uint)defaultEaMode <= 2
                ? defaultEaMode : AirborneEaMode.RadarEa;
            C2PowerScale = c2PowerScale > 0 ? Math.Min(1.5f, Math.Max(.5f, c2PowerScale)) : 1f;
            ArrayGroup = arrayGroup ?? string.Empty;
            HasBodySector = hasBodySector;
            SectorMinDeg = sectorMinDeg;
            SectorMaxDeg = sectorMaxDeg;
            Architecture = architecture;
            SimultaneousBands = Math.Clamp(simultaneousBands, 1, 4);
            DefaultCoverRangeNm = defaultCoverRangeNm > 0f ? Math.Min(defaultCoverRangeNm, 20f) : 0f;
            PowerSource = powerSource;
        }

        public static EcmEwProfile FromArchitecture(
            EcmArchitecture arch,
            int simultaneousBands,
            float defaultCoverRangeNm = 0f,
            JammerPowerSource powerSource = JammerPowerSource.ShipOrLand)
        {
            return new EcmEwProfile(arch, simultaneousBands, defaultCoverRangeNm, powerSource);
        }

        public static float ResolveEffectiveCoverRangeNm(float iniCoverRangeNm, in EcmEwProfile profile, bool isOffensiveOrUniversal)
        {
            if (!isOffensiveOrUniversal)
                return 0f;

            if (iniCoverRangeNm > 0.01f)
            {
                if (iniCoverRangeNm < 3.0f) return 3.0f;
                if (iniCoverRangeNm > 20.0f) return 20.0f;
                return iniCoverRangeNm;
            }

            return profile.DefaultCoverRangeNm > 0.01f ? profile.DefaultCoverRangeNm : 6.0f;
        }
    }

    public readonly struct MissileEwProfile
    {
        public readonly SeekerEccmTier Tier;
        public readonly float DefaultAntiJammerBonus;
        public readonly float MinAntiJammerBonus;
        public readonly float MaxAntiJammerBonus;
        public readonly float BaseDeceptionResistance;
        public readonly float BurnThroughFactor;
        public readonly float ChaffSusceptibility;
        public readonly float HojJitterMultiplier;
        public readonly bool WasMissingIniBonus;
        public readonly bool IsAntiRadiation;

        public MissileEwProfile(
            SeekerEccmTier tier,
            float defaultAntiJammerBonus,
            float baseDeceptionResistance,
            float burnThroughFactor,
            float chaffSusceptibility,
            float hojJitterMultiplier,
            bool wasMissingIniBonus,
            bool isAntiRadiation = false)
            : this(
                tier,
                defaultAntiJammerBonus,
                GetTierMinAntiJammerBonus(tier),
                GetTierMaxAntiJammerBonus(tier),
                baseDeceptionResistance,
                burnThroughFactor,
                chaffSusceptibility,
                hojJitterMultiplier,
                wasMissingIniBonus,
                isAntiRadiation)
        {
        }

        public MissileEwProfile(
            SeekerEccmTier tier,
            float defaultAntiJammerBonus,
            float minAntiJammerBonus,
            float maxAntiJammerBonus,
            float baseDeceptionResistance,
            float burnThroughFactor,
            float chaffSusceptibility,
            float hojJitterMultiplier,
            bool wasMissingIniBonus,
            bool isAntiRadiation = false)
        {
            Tier = tier;
            DefaultAntiJammerBonus = defaultAntiJammerBonus;
            MinAntiJammerBonus = minAntiJammerBonus;
            MaxAntiJammerBonus = maxAntiJammerBonus;
            BaseDeceptionResistance = baseDeceptionResistance;
            BurnThroughFactor = burnThroughFactor;
            ChaffSusceptibility = chaffSusceptibility;
            HojJitterMultiplier = hojJitterMultiplier;
            WasMissingIniBonus = wasMissingIniBonus;
            IsAntiRadiation = isAntiRadiation;
        }

        public static float GetTierMinAntiJammerBonus(SeekerEccmTier tier)
        {
            return tier switch
            {
                SeekerEccmTier.ConicalScan => 0.00f,
                SeekerEccmTier.EarlyMonopulse => 0.10f,
                SeekerEccmTier.ModernMonopulse => 0.32f,
                SeekerEccmTier.AESA_Imaging => 0.58f,
                _ => 0.32f
            };
        }

        public static float GetTierMaxAntiJammerBonus(SeekerEccmTier tier)
        {
            return tier switch
            {
                SeekerEccmTier.ConicalScan => 0.20f,
                SeekerEccmTier.EarlyMonopulse => 0.38f,
                SeekerEccmTier.ModernMonopulse => 0.65f,
                SeekerEccmTier.AESA_Imaging => 0.88f,
                _ => 0.65f
            };
        }

        public float ClampAntiJammerBonus(float rawAntiJammerBonus)
        {
            if (float.IsNaN(rawAntiJammerBonus))
                return DefaultAntiJammerBonus;
            if (rawAntiJammerBonus < MinAntiJammerBonus)
                return MinAntiJammerBonus;
            if (rawAntiJammerBonus > MaxAntiJammerBonus)
                return MaxAntiJammerBonus;
            return rawAntiJammerBonus;
        }

        public static MissileEwProfile FromTier(
            SeekerEccmTier tier,
            bool wasMissingIniBonus = false,
            bool isAntiRadiation = false)
        {
            switch (tier)
            {
                case SeekerEccmTier.ConicalScan:
                    return new MissileEwProfile(
                        tier,
                        defaultAntiJammerBonus: 0.00f,
                        minAntiJammerBonus: 0.00f,
                        maxAntiJammerBonus: 0.20f,
                        baseDeceptionResistance: 0.10f,
                        burnThroughFactor: 0.75f,
                        chaffSusceptibility: 1.35f,
                        hojJitterMultiplier: 2.20f,
                        wasMissingIniBonus: wasMissingIniBonus,
                        isAntiRadiation: isAntiRadiation);

                case SeekerEccmTier.EarlyMonopulse:
                    return new MissileEwProfile(
                        tier,
                        defaultAntiJammerBonus: 0.20f,
                        minAntiJammerBonus: 0.10f,
                        maxAntiJammerBonus: 0.38f,
                        baseDeceptionResistance: 0.32f,
                        burnThroughFactor: 1.00f,
                        chaffSusceptibility: 1.00f,
                        hojJitterMultiplier: 1.65f,
                        wasMissingIniBonus: wasMissingIniBonus,
                        isAntiRadiation: isAntiRadiation);

                case SeekerEccmTier.ModernMonopulse:
                    return new MissileEwProfile(
                        tier,
                        defaultAntiJammerBonus: 0.45f,
                        minAntiJammerBonus: 0.32f,
                        maxAntiJammerBonus: 0.65f,
                        baseDeceptionResistance: 0.62f,
                        burnThroughFactor: 1.35f,
                        chaffSusceptibility: 0.65f,
                        hojJitterMultiplier: 1.20f,
                        wasMissingIniBonus: wasMissingIniBonus,
                        isAntiRadiation: isAntiRadiation);

                case SeekerEccmTier.AESA_Imaging:
                default:
                    return new MissileEwProfile(
                        SeekerEccmTier.AESA_Imaging,
                        defaultAntiJammerBonus: 0.72f,
                        minAntiJammerBonus: 0.58f,
                        maxAntiJammerBonus: 0.88f,
                        baseDeceptionResistance: 0.84f,
                        burnThroughFactor: 1.75f,
                        chaffSusceptibility: 0.38f,
                        hojJitterMultiplier: 0.85f,
                        wasMissingIniBonus: wasMissingIniBonus,
                        isAntiRadiation: isAntiRadiation);
            }
        }
    }

    public enum DatalinkJamTier
    {
        Tier0_SatcomImmune = 0,
        Tier1_DirectionalLpi = 1,
        Tier2_FhssTactical = 2,
        Tier3_LegacyNarrowband = 3
    }

    [Flags]
    public enum EwDatalinkFlags
    {
        None = 0,
        Usg2Cec = 1 << 0,
        Ttnt = 1 << 1,
        Link16 = 1 << 2,
        Link11 = 1 << 3,
        Ifdl = 1 << 4,
        Madl = 1 << 5,
        Jsidls = 1 << 6,
        Hn900 = 1 << 7,
        RuFortTvm = 1 << 8,
        Tks2Apd518 = 1 << 9,
        RuNavalTactical = 1 << 10,
        SatcomUplink = 1 << 11
    }

    public enum EwCecInteractionTier
    {
        Incompatible = 0,
        Tier3_TrackRelay = 1,
        Tier2_CueOnly = 2,
        Tier2_MidcourseRescue = 3,
        Tier1_FullCec = 4,
        Tier1_IntraFlightOnly = 5,
        GatewayRequired = 6,
        SatcomGlobal = 7
    }

    public readonly struct DatalinkEwProfile
    {
        public readonly DatalinkJamTier Tier;
        public readonly float AjMarginDb;
        public readonly float TxPowerKw;
        public readonly float TxGainFactor;
        public readonly float RxSidelobeDb;
        public readonly float DirectionalHalfBeamDeg;
        public readonly bool IsDirectional;
        public readonly bool IsSatcom;

        public DatalinkEwProfile(
            DatalinkJamTier tier,
            float ajMarginDb,
            float txPowerKw,
            float txGainFactor,
            float rxSidelobeDb,
            float directionalHalfBeamDeg,
            bool isDirectional,
            bool isSatcom)
        {
            Tier = tier;
            AjMarginDb = ajMarginDb;
            TxPowerKw = txPowerKw;
            TxGainFactor = txGainFactor;
            RxSidelobeDb = rxSidelobeDb;
            DirectionalHalfBeamDeg = directionalHalfBeamDeg;
            IsDirectional = isDirectional;
            IsSatcom = isSatcom;
        }

        public static DatalinkEwProfile FromTier(DatalinkJamTier tier, bool directionalOverride = false, float txGainOverride = 0f, float bonusAjDb = 0f)
        {
            switch (tier)
            {
                case DatalinkJamTier.Tier0_SatcomImmune:
                    return new DatalinkEwProfile(tier, 50f + bonusAjDb, 0.50f, txGainOverride > 0f ? txGainOverride : 20.0f, -35f, 10f, true, true);
                case DatalinkJamTier.Tier1_DirectionalLpi:
                    return new DatalinkEwProfile(tier, 32f + bonusAjDb, 0.30f, txGainOverride > 0f ? txGainOverride : 16.0f, -28f, 12f, true, false);
                case DatalinkJamTier.Tier2_FhssTactical:
                    return new DatalinkEwProfile(
                        tier,
                        20f + bonusAjDb,
                        0.20f,
                        txGainOverride > 0f ? txGainOverride : 2.0f,
                        directionalOverride ? -12f : 0f,
                        directionalOverride ? 25f : 180f,
                        directionalOverride,
                        false);
                case DatalinkJamTier.Tier3_LegacyNarrowband:
                default:
                    return new DatalinkEwProfile(
                        DatalinkJamTier.Tier3_LegacyNarrowband,
                        4f + bonusAjDb,
                        0.20f,
                        txGainOverride > 0f ? txGainOverride : 1.5f,
                        directionalOverride ? -6f : 0f,
                        directionalOverride ? 45f : 180f,
                        directionalOverride,
                        false);
            }
        }

        public static DatalinkEwProfile FromDatalinkStandard(EwDatalinkFlags standard, int platformCecTier)
        {
            if ((standard & EwDatalinkFlags.SatcomUplink) != 0)
                return FromTier(DatalinkJamTier.Tier0_SatcomImmune);

            if ((standard & (EwDatalinkFlags.Usg2Cec | EwDatalinkFlags.Ttnt | EwDatalinkFlags.Madl | EwDatalinkFlags.Ifdl)) != 0)
                return FromTier(DatalinkJamTier.Tier1_DirectionalLpi);

            if ((standard & (EwDatalinkFlags.Link16 | EwDatalinkFlags.Jsidls | EwDatalinkFlags.Tks2Apd518 | EwDatalinkFlags.RuFortTvm)) != 0)
            {
                float bonusAj = platformCecTier == 1 ? 4f : 0f;
                bool isDir = (standard & EwDatalinkFlags.RuFortTvm) != 0;
                float txGain = isDir ? 8.0f : 2.0f;
                return FromTier(DatalinkJamTier.Tier2_FhssTactical, isDir, txGain, bonusAj);
            }

            return FromTier(DatalinkJamTier.Tier3_LegacyNarrowband);
        }
    }

    public struct StrobeObservation
    {
        public double RxX;
        public double RxZ;
        public double BearingRad;
        public double BearingStdDevRad;
    }

    public struct TriangulationSolution
    {
        public bool Valid;
        public double FixX;
        public double FixZ;
        public float RangeErrorMeters;
        public float BearingErrorDeg;
        public float MaxCrossAngleDeg;
        public float Gdop;
        public int ReceiverCount;
    }

    public enum RacetrackSizePreset
    {
        Tight = 0,
        Standard = 1,
        Wide = 2
    }

    public enum RacetrackPattern
    {
        Trail = 0,
        CounterRotate = 1
    }

    public enum RacetrackAnchorMode
    {
        FixedMapPoint = 0,
        FollowCarrier = 1,
        Standoff = 2
    }

    public enum RacetrackApplyAction
    {
        StartAtExistingCenter = 0,
        CaptureCurrentAndStart = 1,
        StartAtFollowCarrier = 2,
        StartAtStandoff = 3,
        EnterStandoffMapPick = 4,
        RefreshActive = 5
    }

    public enum RacetrackOrientationMode
    {
        Auto = 0,
        AimPoint = 1,
        ManualAngle = 2
    }

    public enum RacetrackFleetStation
    {
        CustomLastWaypoint = 0,
        Ahead = 1,
        Port = 2,
        Starboard = 3
    }

    public enum RacetrackMapPickMode
    {
        None = 0,
        FaceMapPoint = 1,
        PlaceAndAim_Center = 2,
        PlaceAndAim_Aim = 3,
        StandoffFromPoint = 4
    }

    public enum ShotCallerRole
    {
        None = 0,
        FlightLead = 1,
        FlankCover = 2,
        BandSplitStack = 3,
        OuterPicket = 4,
        CloseEscort = 5,
        ManualOverride = 6
    }

    public enum ShotCallerBacklobeStatus
    {
        NotApplicable = 0,
        Clear = 1,
        BacklobeSafe = 2,
        TightFormationWarning = 3
    }

    public readonly struct RacetrackCornerPoints
    {
        public readonly float Wp1X;
        public readonly float Wp1Z;
        public readonly float Wp2X;
        public readonly float Wp2Z;
        public readonly float Wp3X;
        public readonly float Wp3Z;
        public readonly float Wp4X;
        public readonly float Wp4Z;
        public readonly float LegHeadingDeg;
        public readonly float LegNm;
        public readonly float WidthNm;

        public RacetrackCornerPoints(
            float wp1X, float wp1Z,
            float wp2X, float wp2Z,
            float wp3X, float wp3Z,
            float wp4X, float wp4Z,
            float legHeadingDeg,
            float legNm,
            float widthNm)
        {
            Wp1X = wp1X;
            Wp1Z = wp1Z;
            Wp2X = wp2X;
            Wp2Z = wp2Z;
            Wp3X = wp3X;
            Wp3Z = wp3Z;
            Wp4X = wp4X;
            Wp4Z = wp4Z;
            LegHeadingDeg = legHeadingDeg;
            LegNm = legNm;
            WidthNm = widthNm;
        }
    }

    public readonly struct RacetrackSlotAssignment
    {
        public readonly int ElementIndex;
        public readonly int ElementCount;
        public readonly int ElementSize;
        public readonly bool IsPairedFollower;
        public readonly int ElementLeaderIndex;
        public readonly bool Clockwise;
        public readonly int StartCornerIndex;
        public readonly float TargetAltFeet;
        public readonly float Phase01;

        public RacetrackSlotAssignment(
            int elementIndex,
            int elementCount,
            int elementSize,
            bool isPairedFollower,
            int elementLeaderIndex,
            bool clockwise,
            int startCornerIndex,
            float targetAltFeet,
            float phase01)
        {
            ElementIndex = elementIndex;
            ElementCount = elementCount;
            ElementSize = elementSize;
            IsPairedFollower = isPairedFollower;
            ElementLeaderIndex = elementLeaderIndex;
            Clockwise = clockwise;
            StartCornerIndex = startCornerIndex;
            TargetAltFeet = targetAltFeet;
            Phase01 = phase01;
        }
    }
}
