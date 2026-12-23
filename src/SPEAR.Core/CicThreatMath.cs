using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Pure, allocation-free math for CIC observable threat evaluation, inbound-vs-passing
    /// orient priority sorting, and separate surface/subsurface orient timing.
    /// </summary>
    public static class CicThreatMath
    {
        public const float MetersPerUnityUnit = 67.200066f;
        public const float InboundCpaThresholdMeters = 3000f;
        public const float DefaultMissileEnvelopeUnits = 1500f / MetersPerUnityUnit;
        public const float HostileMissileConeCos = 0.86603f;   // 30 deg half-angle
        public const float FriendlyActiveConeCos = 0.93969f;   // 20 deg half-angle
        public const float RadToDeg = 57.29578f;

        public const float InboundWeaponBandCap = 900f;
        public const float OrderedTargetBandBase = 1000f;
        public const float OrderedTargetBandCap = 99999f;
        public const float ClosingAreaWeaponBandBase = 100000f;
        public const float ClosingAreaWeaponBandCap = 499000f;
        public const float RoutineBandBase = 1000000f;

        public const float OwnOrientedDiscount = 0.3f;
        public const float SurfaceCostFraction = 0.5f;
        public const float TorpedoCostFraction = 0.15f;
        public const float TorpedoMaxBaseSeconds = 3f;
        public const float TorpedoMinBaseSeconds = 0.5f;

        public static float DatalinkOrientFactor(int effectiveTier)
        {
            return effectiveTier switch
            {
                0 => 1f,
                1 => 0.75f,
                2 => 0.55f,
                3 => 0.35f,
                4 => 0.2f,
                _ => 0.1f
            };
        }

        /// <summary>
        /// Computes an orient queue sort key (lower = higher priority).
        /// Relative position is (target - host); relative velocity is (targetVel - hostVel).
        /// Weapons only outrank ordered targets when closing inside the self-defense CPA envelope.
        /// </summary>
        public static float ComputeOrientPriority(
            bool isWeapon,
            bool isOrderedTarget,
            float relPosX, float relPosY, float relPosZ,
            float relVelX, float relVelY, float relVelZ,
            out bool isInboundThreat)
        {
            isInboundThreat = false;
            float distSq = relPosX * relPosX + relPosY * relPosY + relPosZ * relPosZ;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq) || distSq <= 1e-8f)
            {
                if (isWeapon)
                {
                    isInboundThreat = true;
                    return 0f;
                }
                return isOrderedTarget ? OrderedTargetBandBase : RoutineBandBase;
            }

            float dist = (float)Math.Sqrt(distSq);
            if (isWeapon)
            {
                float dotRV = relPosX * relVelX + relPosY * relVelY + relPosZ * relVelZ;
                float closing = -dotRV / dist;
                if (closing > 0.0001f)
                {
                    float speedSq = relVelX * relVelX + relVelY * relVelY + relVelZ * relVelZ;
                    float tCpa = speedSq > 1e-8f ? -dotRV / speedSq : 0f;
                    if (tCpa < 0f)
                        tCpa = 0f;

                    float cpaX = relPosX + relVelX * tCpa;
                    float cpaY = relPosY + relVelY * tCpa;
                    float cpaZ = relPosZ + relVelZ * tCpa;
                    float cpaMeters = (float)Math.Sqrt(cpaX * cpaX + cpaY * cpaY + cpaZ * cpaZ) * MetersPerUnityUnit;
                    float distMeters = dist * MetersPerUnityUnit;

                    if (cpaMeters <= InboundCpaThresholdMeters || distMeters <= InboundCpaThresholdMeters)
                    {
                        isInboundThreat = true;
                        float urgency = Math.Min(tCpa, dist / closing);
                        if (urgency < 0f)
                            urgency = 0f;
                        return Math.Min(urgency, InboundWeaponBandCap);
                    }

                    if (isOrderedTarget)
                        return Math.Min(OrderedTargetBandBase + dist, OrderedTargetBandCap);

                    float areaUrgency = Math.Min(tCpa, ClosingAreaWeaponBandCap - ClosingAreaWeaponBandBase);
                    if (areaUrgency < 0f)
                        areaUrgency = 0f;
                    return ClosingAreaWeaponBandBase + areaUrgency;
                }

                if (isOrderedTarget)
                    return Math.Min(OrderedTargetBandBase + dist, OrderedTargetBandCap);

                return RoutineBandBase + dist;
            }

            if (isOrderedTarget)
                return Math.Min(OrderedTargetBandBase + dist, OrderedTargetBandCap);

            return RoutineBandBase + dist;
        }

        /// <summary>
        /// Observable-only missile threat check: uses domain compatibility, relative bearing
        /// against the missile's flight axis, closing speed, envelope angle, and active RF emission.
        /// Never inspects private missile target assignments or seeker echoes.
        /// </summary>
        public static bool IsMissileObservableThreat(
            bool sameTaskforce,
            bool seekerIsActive,
            bool targetIsSubmerged,
            bool targetIsAirUnit,
            bool missileIsTargetAirborne,
            bool missileCanTargetAir,
            float toTargetX, float toTargetY, float toTargetZ,
            float missileFwdX, float missileFwdY, float missileFwdZ,
            float relVelX, float relVelY, float relVelZ,
            float maxEnvelopeUnits)
        {
            if (targetIsSubmerged)
                return false;

            if (!targetIsAirUnit && missileIsTargetAirborne)
                return false;

            if (targetIsAirUnit && !missileCanTargetAir)
                return false;

            if (sameTaskforce && !seekerIsActive)
                return false;

            float distSq = toTargetX * toTargetX + toTargetY * toTargetY + toTargetZ * toTargetZ;
            if (float.IsNaN(distSq) || float.IsInfinity(distSq) || distSq <= 1e-8f)
                return !sameTaskforce || seekerIsActive;

            float dist = (float)Math.Sqrt(distSq);
            float fwdLenSq = missileFwdX * missileFwdX + missileFwdY * missileFwdY + missileFwdZ * missileFwdZ;
            if (fwdLenSq <= 1e-8f)
                return false;

            float invFwdLen = 1f / (float)Math.Sqrt(fwdLenSq);
            float fDot = (toTargetX * missileFwdX + toTargetY * missileFwdY + toTargetZ * missileFwdZ) * invFwdLen;
            float coneCos = sameTaskforce ? FriendlyActiveConeCos : HostileMissileConeCos;
            if (fDot < coneCos * dist)
                return false;

            // Relative velocity here is (missileVel - targetVel); closing is positive when approaching target.
            float closing = (toTargetX * relVelX + toTargetY * relVelY + toTargetZ * relVelZ) / dist;
            if (closing <= 0.0001f)
                return false;

            float envelope = maxEnvelopeUnits > 0f ? maxEnvelopeUnits : DefaultMissileEnvelopeUnits;
            if (dist <= envelope)
                return true;

            if (sameTaskforce)
                return false;

            float cosAngle = fDot / dist;
            if (cosAngle > 1f) cosAngle = 1f;
            else if (cosAngle < -1f) cosAngle = -1f;

            float bearingDeg = (float)Math.Acos(cosAngle) * RadToDeg;
            float y = envelope * 0.5f;
            float x = dist - envelope * 0.13397f;
            float coneDeg = (float)Math.Atan2(y, x) * RadToDeg;
            return bearingDeg <= coneDeg;
        }

        public static float ComputeSurfaceOrientBaseSeconds(
            float hostOrientBaseSeconds,
            bool isTorpedo,
            bool ownPreviouslyOriented,
            bool hasSharedOriented,
            int sharedSourceTier,
            int ownEffectiveTier)
        {
            if (hostOrientBaseSeconds <= 0f)
                return 0f;

            float baseSec;
            if (isTorpedo)
            {
                baseSec = hostOrientBaseSeconds * TorpedoCostFraction;
                if (baseSec > TorpedoMaxBaseSeconds) baseSec = TorpedoMaxBaseSeconds;
                if (baseSec < TorpedoMinBaseSeconds) baseSec = TorpedoMinBaseSeconds;
            }
            else
            {
                baseSec = hostOrientBaseSeconds * SurfaceCostFraction;
            }

            float discount = 1f;
            if (ownPreviouslyOriented)
                discount = OwnOrientedDiscount;

            if (hasSharedOriented)
            {
                int effective = Math.Min(ownEffectiveTier, sharedSourceTier);
                float dlFactor = DatalinkOrientFactor(effective);
                if (dlFactor < discount)
                    discount = dlFactor;
            }

            return baseSec * discount;
        }
    }
}
