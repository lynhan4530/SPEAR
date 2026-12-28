using System;

namespace SPEAR.Core
{
    public enum CountermeasureKind
    {
        Unknown = 0,
        None = 1,
        ChaffOnly = 2,
        FlareOnly = 3,
        Combined = 4
    }

    public enum ThreatGuidanceClass
    {
        Unknown = 0,
        Rf = 1,
        Ir = 2,
        OpticalOrArm = 3
    }

    /// <summary>
    /// Pure game-independent safety, observability, countermeasure suitability,
    /// and missile-axis association rules shared by SPEAR.AI and offline tests.
    /// Zero allocations on all paths.
    /// </summary>
    public static class AiSafetyMath
    {
        public static bool ShouldAllowStateRadarEnable(bool emconValue, bool excludeFromAiRadarRoutine)
        {
            return !emconValue && !excludeFromAiRadarRoutine;
        }

        public static bool ShouldAllowStateSpeedChange(bool isPlayerObject, bool playerSpeedSet)
        {
            return !isPlayerObject || !playerSpeedSet;
        }

        public static double ResolveAirScanShutoffTime(double missionElapsedTime, double pulseSeconds)
        {
            double safeNow = (double.IsNaN(missionElapsedTime) || double.IsInfinity(missionElapsedTime) || missionElapsedTime < 0.0)
                ? 0.0
                : missionElapsedTime;
            double safePulse = (double.IsNaN(pulseSeconds) || double.IsInfinity(pulseSeconds) || pulseSeconds < 0.0)
                ? 0.0
                : pulseSeconds;
            return safeNow + safePulse;
        }

        public static bool ShouldYieldEvasionToPlayerOverride(bool playerCommandOverride)
        {
            return playerCommandOverride;
        }

        public static bool IsMissileTrackObservable(
            bool rwrOrMawsDetected,
            bool hasPlottingTableTrack,
            bool withinVisualLookout)
        {
            return rwrOrMawsDetected || hasPlottingTableTrack || withinVisualLookout;
        }

        public static bool EvaluateMissileTrackExit(
            bool destroyed,
            bool isObservableThreat,
            bool isClosing,
            double secondsSinceLastObserved,
            double maxCoastSeconds)
        {
            if (destroyed)
                return true;

            double safeMaxCoast = (double.IsNaN(maxCoastSeconds) || double.IsInfinity(maxCoastSeconds) || maxCoastSeconds < 0.0)
                ? 0.0
                : maxCoastSeconds;
            double safeElapsed = (double.IsNaN(secondsSinceLastObserved) || double.IsInfinity(secondsSinceLastObserved) || secondsSinceLastObserved < 0.0)
                ? 0.0
                : secondsSinceLastObserved;

            if (isObservableThreat)
            {
                // Still seen by RWR/MAWS/track/visual: exit only once it is clearly past CPA / receding.
                return !isClosing;
            }

            return safeElapsed >= safeMaxCoast;
        }

        public static CountermeasureKind ClassifyDispenserFromCatalog(IrDecoyKind irKind, RfCountermeasureKind rfKind)
        {
            if (irKind == IrDecoyKind.InvalidDircmHack)
                return CountermeasureKind.None;

            bool supportsIr = irKind == IrDecoyKind.AirMtvFlare ||
                              irKind == IrDecoyKind.AirSpectralFlare ||
                              irKind == IrDecoyKind.ShipIrDecoy ||
                              irKind == IrDecoyKind.ShipMultiSpectralDecoy;

            bool supportsRf = rfKind == RfCountermeasureKind.PassiveAirChaff ||
                              rfKind == RfCountermeasureKind.PassiveShipChaff ||
                              rfKind == RfCountermeasureKind.ActiveRfRepeater;

            if (supportsRf && supportsIr)
                return CountermeasureKind.Combined;
            if (supportsRf)
                return CountermeasureKind.ChaffOnly;
            if (supportsIr)
                return CountermeasureKind.FlareOnly;

            if (rfKind == RfCountermeasureKind.NonRf &&
                (irKind == IrDecoyKind.None || irKind == IrDecoyKind.RfOnlyDecoy))
            {
                return CountermeasureKind.None;
            }

            return CountermeasureKind.Unknown;
        }

        public static bool IsDispenserSuitableForThreat(CountermeasureKind dispenser, ThreatGuidanceClass threat)
        {
            switch (dispenser)
            {
                case CountermeasureKind.None:
                    return false;
                case CountermeasureKind.Combined:
                    return threat != ThreatGuidanceClass.OpticalOrArm;
                case CountermeasureKind.ChaffOnly:
                    return threat == ThreatGuidanceClass.Rf || threat == ThreatGuidanceClass.Unknown;
                case CountermeasureKind.FlareOnly:
                    return threat == ThreatGuidanceClass.Ir || threat == ThreatGuidanceClass.Unknown;
                default:
                    // Unknown dispenser (e.g. uncatalogued mod ammo): fail-open for RF/IR/Unknown so valid pods still fire.
                    return threat != ThreatGuidanceClass.OpticalOrArm;
            }
        }

        public static bool IsCountermeasureDispenseAllowed(
            bool weaponStatusIsHold,
            bool softKillReady,
            bool hasSuitableObservedThreat,
            bool withinReactionRange)
        {
            return !weaponStatusIsHold && softKillReady && hasSuitableObservedThreat && withinReactionRange;
        }

        public static bool IsVesselAlongMissileAxis(
            float missilePosX,
            float missilePosZ,
            float missileDirX,
            float missileDirZ,
            float vesselPosX,
            float vesselPosZ,
            float maxConeDeg,
            float maxLateralCpaUnity)
        {
            if (float.IsNaN(missilePosX) || float.IsNaN(missilePosZ) ||
                float.IsNaN(missileDirX) || float.IsNaN(missileDirZ) ||
                float.IsNaN(vesselPosX) || float.IsNaN(vesselPosZ) ||
                float.IsNaN(maxConeDeg) || float.IsNaN(maxLateralCpaUnity) ||
                maxConeDeg <= 0f || maxLateralCpaUnity < 0f)
            {
                return false;
            }

            float dirLenSq = missileDirX * missileDirX + missileDirZ * missileDirZ;
            if (dirLenSq <= 1e-8f || float.IsInfinity(dirLenSq))
                return false;

            float invDirLen = 1f / (float)Math.Sqrt(dirLenSq);
            float dx = missileDirX * invDirLen;
            float dz = missileDirZ * invDirLen;

            float toX = vesselPosX - missilePosX;
            float toZ = vesselPosZ - missilePosZ;
            float distSq = toX * toX + toZ * toZ;
            if (float.IsInfinity(distSq))
                return false;
            if (distSq <= 1e-6f)
                return true;

            float forward = toX * dx + toZ * dz;
            if (forward <= 0f)
                return false;

            float dist = (float)Math.Sqrt(distSq);
            float cosAngle = forward / dist;
            if (cosAngle > 1f) cosAngle = 1f;
            float clampedCone = maxConeDeg >= 90f ? 90f : maxConeDeg;
            float minCos = (float)Math.Cos(clampedCone * (Math.PI / 180.0));
            if (cosAngle < minCos)
                return false;

            float crossAbs = Math.Abs(toX * dz - toZ * dx);
            return crossAbs <= maxLateralCpaUnity;
        }
    }
}
