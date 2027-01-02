using System;

namespace SPEAR.Core
{
    public enum AirOpsLoadoutWeightTier
    {
        Light = 0,
        Medium = 1,
        Heavy = 2
    }

    public readonly struct AirOpsRelativeWind
    {
        public readonly float HeadwindKt;
        public readonly float CrosswindKt;
        public readonly float ApparentWindSpeedKt;

        public AirOpsRelativeWind(float headwindKt, float crosswindKt, float apparentWindSpeedKt)
        {
            HeadwindKt = float.IsFinite(headwindKt) ? headwindKt : 0f;
            CrosswindKt = float.IsFinite(crosswindKt) ? crosswindKt : 0f;
            ApparentWindSpeedKt = float.IsFinite(apparentWindSpeedKt) && apparentWindSpeedKt > 0f ? apparentWindSpeedKt : 0f;
        }
    }

    public readonly struct AirOpsWodEnvelope
    {
        public readonly float MinLightLaunchWodKt;
        public readonly float MinHeavyLaunchWodKt;
        public readonly float MinRecoveryWodKt;
        public readonly float MaxCrosswindKt;
        public readonly float MaxTailwindKt;
        public readonly float MaxHeadwindKt;

        public AirOpsWodEnvelope(
            float minLightLaunchWodKt,
            float minHeavyLaunchWodKt,
            float minRecoveryWodKt,
            float maxCrosswindKt,
            float maxTailwindKt,
            float maxHeadwindKt)
        {
            MinLightLaunchWodKt = minLightLaunchWodKt;
            MinHeavyLaunchWodKt = minHeavyLaunchWodKt;
            MinRecoveryWodKt = minRecoveryWodKt;
            MaxCrosswindKt = maxCrosswindKt;
            MaxTailwindKt = maxTailwindKt;
            MaxHeadwindKt = maxHeadwindKt;
        }
    }

    public readonly struct AirOpsWindTurnCommand
    {
        public readonly bool ShouldTurn;
        public readonly float TargetHeadingDeg;
        public readonly float TargetSpeedKt;

        public AirOpsWindTurnCommand(bool shouldTurn, float targetHeadingDeg, float targetSpeedKt)
        {
            ShouldTurn = shouldTurn;
            TargetHeadingDeg = float.IsFinite(targetHeadingDeg) ? AirOpsWodAndWeatherMath.Normalize360(targetHeadingDeg) : 0f;
            TargetSpeedKt = float.IsFinite(targetSpeedKt) && targetSpeedKt > 0f ? targetSpeedKt : 0f;
        }
    }

    public readonly struct AirOpsCadenceEnvelope
    {
        public readonly float LaunchIntervalSec;
        public readonly float RecoverySpacingSec;
        public readonly bool AllowPairedStaggeredLaunch;
        public readonly float EstimatedCycleDelaySec;

        public AirOpsCadenceEnvelope(
            float launchIntervalSec,
            float recoverySpacingSec,
            bool allowPairedStaggeredLaunch,
            float estimatedCycleDelaySec)
        {
            LaunchIntervalSec = float.IsFinite(launchIntervalSec) && launchIntervalSec >= 0.1f ? launchIntervalSec : 0.1f;
            RecoverySpacingSec = float.IsFinite(recoverySpacingSec) && recoverySpacingSec >= 0.1f ? recoverySpacingSec : 0.1f;
            AllowPairedStaggeredLaunch = allowPairedStaggeredLaunch;
            EstimatedCycleDelaySec = float.IsFinite(estimatedCycleDelaySec) && estimatedCycleDelaySec >= 0.1f ? estimatedCycleDelaySec : 0.1f;
        }
    }

    /// <summary>
    /// Relative Wind-Over-Deck (WOD), crosswind, loadout weight tier,
    /// Case I-III weather classification, and automatic wind-turn math.
    /// </summary>
    public static class AirOpsWodAndWeatherMath
    {
        private const float DegToRad = MathF.PI / 180f;
        public const float LightRatioMax = 0.12f;
        public const float MediumRatioMax = 0.25f;
        public const float DeadCalmWindKt = 0.25f;
        public const float GaleMaxTotalWodKt = 45f;
        public const float FixedWingMinSteerageKt = 12f;
        public const float FixedWingLaunchMinSpeedKt = 15f;
        public const float HeloBowQuarterArcDeg = 30f;

        public static float Normalize360(float deg)
        {
            if (!float.IsFinite(deg))
                return 0f;
            float a = deg % 360f;
            if (a < 0f)
                a += 360f;
            return a;
        }

        public static float DeltaAngleDeg(float fromDeg, float toDeg)
        {
            if (!float.IsFinite(fromDeg) || !float.IsFinite(toDeg))
                return 0f;
            float diff = (toDeg - fromDeg) % 360f;
            if (diff > 180f) diff -= 360f;
            if (diff < -180f) diff += 360f;
            return diff;
        }

        public static AirOpsRelativeWind ComputeRelativeWind(
            float shipHeadingDeg,
            float shipSpeedKt,
            float windOriginDeg,
            float windSpeedKt,
            float deckAxisOffsetDeg = 0f)
        {
            if (!float.IsFinite(shipHeadingDeg) || !float.IsFinite(shipSpeedKt) ||
                !float.IsFinite(windOriginDeg) || !float.IsFinite(windSpeedKt) ||
                !float.IsFinite(deckAxisOffsetDeg))
            {
                return new AirOpsRelativeWind(0f, 0f, 0f);
            }

            float vs = shipSpeedKt > 0f ? shipSpeedKt : 0f;
            float vw = windSpeedKt > 0f ? windSpeedKt : 0f;

            float shipRad = shipHeadingDeg * DegToRad;
            float windRad = windOriginDeg * DegToRad;
            float axisRad = (shipHeadingDeg + deckAxisOffsetDeg) * DegToRad;

            float wn = vw * MathF.Cos(windRad) + vs * MathF.Cos(shipRad);
            float we = vw * MathF.Sin(windRad) + vs * MathF.Sin(shipRad);

            float cosAxis = MathF.Cos(axisRad);
            float sinAxis = MathF.Sin(axisRad);

            float headwind = wn * cosAxis + we * sinAxis;
            float crosswind = -wn * sinAxis + we * cosAxis;
            float apparent = MathF.Sqrt(wn * wn + we * we);

            return new AirOpsRelativeWind(headwind, crosswind, apparent);
        }

        public static float ComputeExternalMassRatio(float emptyMassKg, float loadoutMassKg, float loadoutFuelKg)
        {
            float safeEmpty = float.IsFinite(emptyMassKg) && emptyMassKg > 1f ? emptyMassKg : 10000f;
            float safeMass = float.IsFinite(loadoutMassKg) && loadoutMassKg > 0f ? loadoutMassKg : 0f;
            float safeFuel = float.IsFinite(loadoutFuelKg) && loadoutFuelKg > 0f ? loadoutFuelKg : 0f;
            return (safeMass + safeFuel) / safeEmpty;
        }

        public static AirOpsLoadoutWeightTier ComputeLoadoutWeightTier(
            float emptyMassKg,
            float loadoutMassKg,
            float loadoutFuelKg,
            bool hasSurfaceOrdnance,
            bool isLarge,
            bool isVeryLarge)
        {
            if (isLarge || isVeryLarge)
                return AirOpsLoadoutWeightTier.Heavy;

            float ratio = ComputeExternalMassRatio(emptyMassKg, loadoutMassKg, loadoutFuelKg);
            if (ratio > MediumRatioMax)
                return AirOpsLoadoutWeightTier.Heavy;
            if (!hasSurfaceOrdnance && ratio <= LightRatioMax)
                return AirOpsLoadoutWeightTier.Light;
            return AirOpsLoadoutWeightTier.Medium;
        }

        public static AirOpsWodEnvelope GetWodEnvelope(
            AirOpsDeckKind deckKind,
            bool isHelicopter,
            bool hasRastAssist,
            AirOpsSeaStateTier seaStateTier)
        {
            bool isAmber = seaStateTier == AirOpsSeaStateTier.Amber;

            if (deckKind == AirOpsDeckKind.LandAirbase)
                return new AirOpsWodEnvelope(0f, 0f, 0f, 60f, 15f, 80f);

            if (isHelicopter)
            {
                if (hasRastAssist)
                {
                    return new AirOpsWodEnvelope(
                        0f, 0f, 0f,
                        maxCrosswindKt: isAmber ? 18f : 35f,
                        maxTailwindKt: isAmber ? 8f : 15f,
                        maxHeadwindKt: 50f);
                }

                return new AirOpsWodEnvelope(
                    0f, 0f, 0f,
                    maxCrosswindKt: isAmber ? 12f : 25f,
                    maxTailwindKt: isAmber ? 5f : 10f,
                    maxHeadwindKt: 45f);
            }

            return deckKind switch
            {
                AirOpsDeckKind.Catobar => new AirOpsWodEnvelope(
                    minLightLaunchWodKt: 18f,
                    minHeavyLaunchWodKt: 25f,
                    minRecoveryWodKt: 22f,
                    maxCrosswindKt: isAmber ? 6f : 12f,
                    maxTailwindKt: 0f,
                    maxHeadwindKt: 55f),
                AirOpsDeckKind.Stobar => new AirOpsWodEnvelope(
                    minLightLaunchWodKt: 15f,
                    minHeavyLaunchWodKt: 25f,
                    minRecoveryWodKt: 22f,
                    maxCrosswindKt: isAmber ? 6f : 12f,
                    maxTailwindKt: 0f,
                    maxHeadwindKt: 55f),
                AirOpsDeckKind.Stovl => new AirOpsWodEnvelope(
                    minLightLaunchWodKt: 0f,
                    minHeavyLaunchWodKt: 24f,
                    minRecoveryWodKt: 0f,
                    maxCrosswindKt: isAmber ? 8f : 15f,
                    maxTailwindKt: isAmber ? 2f : 5f,
                    maxHeadwindKt: 50f),
                _ => new AirOpsWodEnvelope(
                    0f, 0f, 0f,
                    maxCrosswindKt: isAmber ? 12f : 25f,
                    maxTailwindKt: isAmber ? 5f : 10f,
                    maxHeadwindKt: 45f)
            };
        }

        public static float GetRequiredLaunchWodKt(
            AirOpsDeckKind deckKind,
            bool isHelicopter,
            AirOpsLoadoutWeightTier tier,
            float externalMassRatio)
        {
            if (isHelicopter || deckKind == AirOpsDeckKind.LandAirbase || deckKind == AirOpsDeckKind.HeloOnly)
                return 0f;

            AirOpsWodEnvelope env = GetWodEnvelope(deckKind, false, false, AirOpsSeaStateTier.Green);
            if (tier == AirOpsLoadoutWeightTier.Light)
                return env.MinLightLaunchWodKt;
            if (tier == AirOpsLoadoutWeightTier.Heavy)
                return env.MinHeavyLaunchWodKt;

            float safeRatio = float.IsFinite(externalMassRatio) ? Math.Clamp(externalMassRatio, LightRatioMax, MediumRatioMax) : MediumRatioMax;
            float t = (safeRatio - LightRatioMax) / (MediumRatioMax - LightRatioMax);

            if (deckKind == AirOpsDeckKind.Stovl)
                return 12f + (env.MinHeavyLaunchWodKt - 12f) * t;

            return env.MinLightLaunchWodKt + (env.MinHeavyLaunchWodKt - env.MinLightLaunchWodKt) * t;
        }

        public static bool CanAchieveLaunchWod(
            AirOpsDeckKind deckKind,
            bool isHelicopter,
            float maxShipSpeedKt,
            float windSpeedKt,
            float requiredWodKt)
        {
            if (isHelicopter || deckKind == AirOpsDeckKind.LandAirbase || deckKind == AirOpsDeckKind.HeloOnly)
                return true;
            if (!float.IsFinite(requiredWodKt) || requiredWodKt <= 0f)
                return true;

            float maxSpd = float.IsFinite(maxShipSpeedKt) && maxShipSpeedKt > 0f ? maxShipSpeedKt : 0f;
            float wind = float.IsFinite(windSpeedKt) && windSpeedKt > 0f ? windSpeedKt : 0f;
            return (maxSpd + wind) >= (requiredWodKt - 0.5f);
        }

        public static bool EvaluateLiveLaunchWind(
            in AirOpsRelativeWind bowWind,
            in AirOpsWodEnvelope envelope,
            float requiredWodKt,
            out bool lowWod,
            out bool excessiveCrosswind,
            out bool excessiveTailwind)
        {
            float req = float.IsFinite(requiredWodKt) && requiredWodKt > 0f ? requiredWodKt : 0f;
            lowWod = bowWind.HeadwindKt < req;
            excessiveCrosswind = MathF.Abs(bowWind.CrosswindKt) > envelope.MaxCrosswindKt;
            excessiveTailwind = bowWind.HeadwindKt < -envelope.MaxTailwindKt;
            return !lowWod && !excessiveCrosswind && !excessiveTailwind;
        }

        public static bool EvaluateLiveRecoveryWind(
            in AirOpsRelativeWind recoveryWind,
            in AirOpsWodEnvelope envelope,
            bool isHelicopter,
            out bool lowWod,
            out bool excessiveCrosswind,
            out bool excessiveTailwind)
        {
            float req = isHelicopter ? 0f : envelope.MinRecoveryWodKt;
            lowWod = !isHelicopter && recoveryWind.HeadwindKt < req;
            excessiveCrosswind = MathF.Abs(recoveryWind.CrosswindKt) > envelope.MaxCrosswindKt;
            excessiveTailwind = recoveryWind.HeadwindKt < -envelope.MaxTailwindKt;
            return !lowWod && !excessiveCrosswind && !excessiveTailwind;
        }

        public static AirOpsWindTurnCommand ComputeWindTurnCommand(
            in AirOpsDeckProfile profile,
            float currentHeadingDeg,
            float currentSpeedKt,
            float maxShipSpeedKt,
            float windOriginDeg,
            float windSpeedKt,
            float requiredLaunchWodKt,
            bool hasActiveLaunch,
            bool hasActiveRecovery,
            bool isHeloOnlyActive,
            bool hasRastAssist,
            AirOpsSeaStateTier seaStateTier)
        {
            if (profile.DeckKind == AirOpsDeckKind.LandAirbase || profile.DeckKind == AirOpsDeckKind.Unknown)
                return new AirOpsWindTurnCommand(false, currentHeadingDeg, currentSpeedKt);
            if (!float.IsFinite(maxShipSpeedKt) || maxShipSpeedKt <= 0.1f)
                return new AirOpsWindTurnCommand(false, currentHeadingDeg, 0f);
            if (!hasActiveLaunch && !hasActiveRecovery)
                return new AirOpsWindTurnCommand(false, currentHeadingDeg, currentSpeedKt);

            float safeHeading = Normalize360(currentHeadingDeg);
            float safeWindDir = Normalize360(windOriginDeg);
            float safeWindKt = float.IsFinite(windSpeedKt) && windSpeedKt > 0f ? windSpeedKt : 0f;
            float safeSpeed = float.IsFinite(currentSpeedKt) && currentSpeedKt > 0f ? currentSpeedKt : 0f;

            // Helo-only escort or helo-only active ops: do not alter course if already in green envelope.
            if (profile.DeckKind == AirOpsDeckKind.HeloOnly || isHeloOnlyActive)
            {
                AirOpsWodEnvelope heloEnv = GetWodEnvelope(profile.DeckKind, true, hasRastAssist, seaStateTier);
                AirOpsRelativeWind currentRel = ComputeRelativeWind(safeHeading, safeSpeed, safeWindDir, safeWindKt, 0f);
                bool ok = EvaluateLiveRecoveryWind(in currentRel, in heloEnv, isHelicopter: true, out _, out _, out _);
                if (ok)
                    return new AirOpsWindTurnCommand(false, safeHeading, safeSpeed);

                if (safeWindKt <= DeadCalmWindKt)
                    return new AirOpsWindTurnCommand(false, safeHeading, Math.Clamp(safeSpeed, 0f, maxShipSpeedKt));

                float optA = Normalize360(safeWindDir - HeloBowQuarterArcDeg);
                float optB = Normalize360(safeWindDir + HeloBowQuarterArcDeg);
                float chosenHeading = MathF.Abs(DeltaAngleDeg(safeHeading, optA)) <= MathF.Abs(DeltaAngleDeg(safeHeading, optB))
                    ? optA
                    : optB;
                float targetHeloSpeed = Math.Clamp(safeSpeed > 1f ? safeSpeed : 12f, MathF.Min(10f, maxShipSpeedKt), MathF.Min(15f, maxShipSpeedKt));
                return new AirOpsWindTurnCommand(true, chosenHeading, targetHeloSpeed);
            }

            AirOpsWodEnvelope fwEnv = GetWodEnvelope(profile.DeckKind, false, false, seaStateTier);
            float targetWod = 0f;
            if (hasActiveLaunch)
                targetWod = MathF.Max(targetWod, float.IsFinite(requiredLaunchWodKt) ? requiredLaunchWodKt : 0f);
            if (hasActiveRecovery)
                targetWod = MathF.Max(targetWod, fwEnv.MinRecoveryWodKt);

            // Dead calm: hold current heading (never spin to 000°), ramp speed to meet required WOD.
            if (safeWindKt <= DeadCalmWindKt)
            {
                float desiredCalmSpeed = targetWod > 0f
                    ? Math.Clamp(targetWod + 2f, MathF.Min(FixedWingMinSteerageKt, maxShipSpeedKt), maxShipSpeedKt)
                    : Math.Clamp(safeSpeed, MathF.Min(FixedWingMinSteerageKt, maxShipSpeedKt), maxShipSpeedKt);
                return new AirOpsWindTurnCommand(true, safeHeading, desiredCalmSpeed);
            }

            float targetHeading = hasActiveRecovery
                ? Normalize360(safeWindDir - profile.AngledDeckOffsetDeg)
                : safeWindDir;

            float minSteer = MathF.Min(hasActiveLaunch ? FixedWingLaunchMinSpeedKt : FixedWingMinSteerageKt, maxShipSpeedKt);
            float neededSpeed = targetWod + 2f - safeWindKt;
            float maxForGale = MathF.Max(MathF.Min(FixedWingMinSteerageKt, maxShipSpeedKt), GaleMaxTotalWodKt - safeWindKt);
            float maxAllowed = MathF.Min(maxShipSpeedKt, maxForGale);
            float targetSpeed = Math.Clamp(neededSpeed, MathF.Min(minSteer, maxAllowed), maxAllowed);

            return new AirOpsWindTurnCommand(true, targetHeading, targetSpeed);
        }

        public static AirOpsRecoveryCase ClassifyRecoveryCase(
            bool isNight,
            bool isDawnOrTwilight,
            int fogAmount,
            bool isFog,
            string? cloudsCoverageRaw,
            float sunlightIntensity)
        {
            if (isNight || (isFog && fogAmount >= 3) || (float.IsFinite(sunlightIntensity) && sunlightIntensity < 0.08f))
                return AirOpsRecoveryCase.CaseIII;

            if (!string.IsNullOrEmpty(cloudsCoverageRaw))
            {
                if (cloudsCoverageRaw.IndexOf("storm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cloudsCoverageRaw.IndexOf("heavy_rain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cloudsCoverageRaw.IndexOf("heavy_snow", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return AirOpsRecoveryCase.CaseIII;
                }

                if (cloudsCoverageRaw.IndexOf("rain", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cloudsCoverageRaw.IndexOf("snow", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return AirOpsRecoveryCase.CaseII;
                }
            }

            if (isDawnOrTwilight || (isFog && fogAmount >= 1) ||
                EnvironmentSnapshot.ParseCloudsCoverage(cloudsCoverageRaw) == CloudCoverKind.Overcast)
            {
                return AirOpsRecoveryCase.CaseII;
            }

            return AirOpsRecoveryCase.CaseI;
        }

        public static AirOpsCadenceEnvelope ComputeCaseCadence(
            in AirOpsDeckProfile profile,
            AirOpsRecoveryCase recoveryCase,
            AirOpsSeaStateTier seaStateTier,
            CrewSkillTier crewTier,
            float timingsMultiplier)
        {
            float baseLaunch;
            bool allowPaired;
            switch (recoveryCase)
            {
                case AirOpsRecoveryCase.CaseI:
                    baseLaunch = 20f;
                    allowPaired = true;
                    break;
                case AirOpsRecoveryCase.CaseII:
                    baseLaunch = 45f;
                    allowPaired = false;
                    break;
                default:
                    baseLaunch = 60f;
                    allowPaired = false;
                    break;
            }

            float baseRecovery;
            if (profile.DeckKind == AirOpsDeckKind.LandAirbase)
            {
                baseRecovery = recoveryCase switch
                {
                    AirOpsRecoveryCase.CaseI => 25f,
                    AirOpsRecoveryCase.CaseII => 35f,
                    _ => 45f
                };
            }
            else if (profile.DeckKind == AirOpsDeckKind.HeloOnly)
            {
                baseRecovery = recoveryCase switch
                {
                    AirOpsRecoveryCase.CaseI => 45f,
                    AirOpsRecoveryCase.CaseII => 60f,
                    _ => 75f
                };
            }
            else if (profile.DeckKind == AirOpsDeckKind.Catobar && profile.DisplacementTons >= 35000f)
            {
                baseRecovery = recoveryCase switch
                {
                    AirOpsRecoveryCase.CaseI => 50f,
                    AirOpsRecoveryCase.CaseII => 65f,
                    _ => 80f
                };
            }
            else
            {
                baseRecovery = recoveryCase switch
                {
                    AirOpsRecoveryCase.CaseI => 55f,
                    AirOpsRecoveryCase.CaseII => 70f,
                    _ => 85f
                };
            }

            float crewFactor = crewTier switch
            {
                CrewSkillTier.Green => 1.15f,
                CrewSkillTier.Trained => 1.00f,
                CrewSkillTier.Seasoned => 0.96f,
                CrewSkillTier.Veterans => 0.92f,
                CrewSkillTier.Ultra => 0.85f,
                _ => 1.00f
            };

            float amberMult = seaStateTier == AirOpsSeaStateTier.Amber ? 2.0f : 1.0f;
            float safeMult = float.IsFinite(timingsMultiplier) && timingsMultiplier > 0f
                ? Math.Clamp(timingsMultiplier, 0.1f, 1_000_000f)
                : 1f;

            float launchSec = MathF.Max(0.1f, (baseLaunch * amberMult * crewFactor) / safeMult);
            float recoverySec = MathF.Max(0.1f, (baseRecovery * amberMult * crewFactor) / safeMult);
            return new AirOpsCadenceEnvelope(launchSec, recoverySec, allowPaired, launchSec);
        }

        public static bool IsDeckQuiescentForHeloTouchdown(
            float deckPitchDeg,
            float deckRollDeg,
            float elapsedWaitSec,
            float maxWaitSec,
            CrewSkillTier crewTier)
        {
            float pitch = float.IsFinite(deckPitchDeg) ? deckPitchDeg : 0f;
            float roll = float.IsFinite(deckRollDeg) ? deckRollDeg : 0f;
            float safeMax = float.IsFinite(maxWaitSec) && maxWaitSec > 0f ? maxWaitSec : 20f;
            float safeElapsed = float.IsFinite(elapsedWaitSec) && elapsedWaitSec > 0f ? elapsedWaitSec : 0f;

            if (safeElapsed >= safeMax)
                return true;

            float crewMult = crewTier switch
            {
                CrewSkillTier.Green => 0.85f,
                CrewSkillTier.Trained => 1.00f,
                CrewSkillTier.Seasoned => 1.05f,
                CrewSkillTier.Veterans => 1.10f,
                CrewSkillTier.Ultra => 1.20f,
                _ => 1.00f
            };

            float pitchLimit = 2.5f * crewMult;
            float rollLimit = 4.0f * crewMult;
            return MathF.Abs(pitch) <= pitchLimit && MathF.Abs(roll) <= rollLimit;
        }
    }
}
