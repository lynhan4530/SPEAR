#nullable disable
namespace DynamicIrMod.Thermal
{
    internal enum IrStealthTier
    {
        Standard4thGen = 0,
        ReducedIr45Gen = 1,
        Stealth5thGen = 2,
        FlyingWingDorsal = 3,
        TurbopropOrPiston = 4,
        MissileStandard = 5,
        MissileStealthCruise = 6,
        NonPhase1Vanilla = 7,
        HelicopterStandard = 8,
        HelicopterHirss = 9,
        VesselConventional = 10,
        VesselNuclear = 11,
        VesselStealthIr = 12,
        SubmarineSurfaced = 13
    }

    internal enum IrSensorBandClass
    {
        EarlyMwir = 0,
        MidGenBalanced = 1,
        ModernDualBand = 2
    }

    internal enum IrSeekerGeneration
    {
        RearAspectEarlyMwir = 0,
        AllAspectCooledMwir = 1,
        ModernDualBandIir = 2
    }

    internal enum IrCloudRelation
    {
        Clear = 0,
        Scattered = 1,
        BrokenInside = 2,
        BrokenAcross = 3,
        OvercastInside = 4,
        OvercastAcross = 5
    }

    internal readonly struct IrSeekerProfile
    {
        public readonly IrSeekerGeneration Generation;
        public readonly float MwirWeight;
        public readonly float LwirWeight;
        public readonly float BackgroundRejection;
        public readonly float HotCapMultiplier;
        public readonly bool HasPassiveRfAntiMissileMode;
        public readonly float SunCaptureConeDeg;
        public readonly float SunDwellSeconds;
        public readonly float SunResistanceFactor;

        public IrSeekerProfile(
            IrSeekerGeneration generation,
            float mwirWeight,
            float lwirWeight,
            float backgroundRejection,
            float hotCapMultiplier,
            bool hasPassiveRfAntiMissileMode = false,
            float sunCaptureConeDeg = 0f,
            float sunDwellSeconds = 0.5f,
            float sunResistanceFactor = 1f)
        {
            Generation = generation;
            MwirWeight = mwirWeight;
            LwirWeight = lwirWeight;
            BackgroundRejection = backgroundRejection;
            HotCapMultiplier = hotCapMultiplier;
            HasPassiveRfAntiMissileMode = hasPassiveRfAntiMissileMode;
            SunCaptureConeDeg = sunCaptureConeDeg;
            SunDwellSeconds = sunDwellSeconds;
            SunResistanceFactor = sunResistanceFactor;
        }
    }

    internal enum VesselPlantClass
    {
        Unknown = 0,
        GasTurbine = 1,
        Steam = 2,
        Diesel = 3,
        NuclearOrElectric = 4
    }

    internal readonly struct TargetThermalProfile
    {
        public readonly IrStealthTier StealthTier;
        public readonly float NoseShield;
        public readonly float BeamShield;
        public readonly float TailDryShield;
        public readonly float AbShield;
        public readonly float SkinEmissivity;
        public readonly bool HasDorsalExhaust;
        public readonly float EngineScale;
        public readonly float WetDryRatio;
        public readonly bool HasAfterburner;
        public readonly float SizeFactor;
        public readonly bool IsStealthCruiseMissile;
        public readonly float MissileScale;
        public readonly bool IsCovered;
        public readonly VesselPlantClass PlantClass;
        public readonly float PlantMwirFactor;

        public TargetThermalProfile(
            IrStealthTier stealthTier,
            float noseShield,
            float beamShield,
            float tailDryShield,
            float abShield,
            float skinEmissivity,
            bool hasDorsalExhaust,
            float engineScale,
            float wetDryRatio,
            bool hasAfterburner,
            float sizeFactor,
            bool isStealthCruiseMissile,
            float missileScale,
            bool isCovered,
            VesselPlantClass plantClass = VesselPlantClass.Unknown,
            float plantMwirFactor = 1.0f)
        {
            StealthTier = stealthTier;
            NoseShield = noseShield;
            BeamShield = beamShield;
            TailDryShield = tailDryShield;
            AbShield = abShield;
            SkinEmissivity = skinEmissivity;
            HasDorsalExhaust = hasDorsalExhaust;
            EngineScale = engineScale;
            WetDryRatio = wetDryRatio;
            HasAfterburner = hasAfterburner;
            SizeFactor = sizeFactor;
            IsStealthCruiseMissile = isStealthCruiseMissile;
            MissileScale = missileScale;
            IsCovered = isCovered;
            PlantClass = plantClass;
            PlantMwirFactor = plantMwirFactor;
        }
    }

    internal readonly struct IrSensorProfile
    {
        public readonly IrSensorBandClass BandClass;
        public readonly float MwirWeight;
        public readonly float LwirWeight;
        public readonly float SensitivityFactor;
        public readonly float LiftedMaxRangeUnity;
        public readonly float BackgroundRejection;

        public IrSensorProfile(
            IrSensorBandClass bandClass,
            float mwirWeight,
            float lwirWeight,
            float sensitivityFactor,
            float liftedMaxRangeUnity,
            float backgroundRejection = -1f)
        {
            BandClass = bandClass;
            MwirWeight = mwirWeight;
            LwirWeight = lwirWeight;
            SensitivityFactor = sensitivityFactor;
            LiftedMaxRangeUnity = liftedMaxRangeUnity;
            if (backgroundRejection >= 0f)
            {
                BackgroundRejection = backgroundRejection;
            }
            else if (bandClass == IrSensorBandClass.ModernDualBand)
            {
                BackgroundRejection = 0.85f;
            }
            else if (bandClass == IrSensorBandClass.MidGenBalanced)
            {
                BackgroundRejection = 0.55f;
            }
            else
            {
                BackgroundRejection = 0.15f;
            }
        }
    }

    internal readonly struct ThermalBreakdown
    {
        public readonly float MwirIntensity;
        public readonly float LwirIntensity;
        public readonly float SeekerScaling;
        public readonly float AspectDeg;
        public readonly float ElevationDeg;
        public readonly float Mach;
        public readonly float ThrustPercent;
        public readonly bool IsAfterburner;
        public readonly bool IsMotorBurning;
        public readonly IrStealthTier StealthTier;
        public readonly bool IsCovered;
        public readonly float FireUnits;

        public ThermalBreakdown(
            float mwirIntensity,
            float lwirIntensity,
            float seekerScaling,
            float aspectDeg,
            float elevationDeg,
            float mach,
            float thrustPercent,
            bool isAfterburner,
            bool isMotorBurning,
            IrStealthTier stealthTier,
            bool isCovered,
            float fireUnits = 0f)
        {
            MwirIntensity = mwirIntensity;
            LwirIntensity = lwirIntensity;
            SeekerScaling = seekerScaling;
            AspectDeg = aspectDeg;
            ElevationDeg = elevationDeg;
            Mach = mach;
            ThrustPercent = thrustPercent;
            IsAfterburner = isAfterburner;
            IsMotorBurning = isMotorBurning;
            StealthTier = stealthTier;
            IsCovered = isCovered;
            FireUnits = fireUnits;
        }
    }
}
