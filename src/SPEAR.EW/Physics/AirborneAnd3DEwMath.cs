#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public static class AirborneAnd3DEwMath
    {
        private const float RadToDeg = 57.29578f;

        public static float ComputeRatPowerMultiplier(JammerPowerSource powerSource, float airspeedKnots)
        {
            if (powerSource != JammerPowerSource.AirborneRatPod)
                return 1.0f;

            if (airspeedKnots <= 180f)
                return 0.75f;

            if (airspeedKnots < 240f)
                return 0.75f + (airspeedKnots - 180f) / 60f * 0.10f;

            if (airspeedKnots < 350f)
                return 0.85f + (airspeedKnots - 240f) / 110f * 0.15f;

            return 1.00f;
        }

        public static float ComputePodStrategyPowerMultiplier(AirbornePodStrategy strategy)
        {
            return strategy == AirbornePodStrategy.EcoLoiter ? 0.65f : 1.00f;
        }

        public static float ComputePodFuelDragMultiplier(
            JammerPowerSource powerSource,
            bool isActivelyJamming,
            AirbornePodStrategy strategy,
            bool isSurging,
            int activePodCount)
        {
            if (!isActivelyJamming || powerSource == JammerPowerSource.ShipOrLand)
                return 1.00f;

            int extraPods = activePodCount > 1 ? activePodCount - 1 : 0;

            if (powerSource == JammerPowerSource.AirborneRatPod)
            {
                if (isSurging)
                {
                    float bonus = Math.Min(0.03f, extraPods * 0.015f);
                    return 1.22f + bonus;
                }
                if (strategy == AirbornePodStrategy.EcoLoiter)
                    return 1.03f;

                float normalBonus = Math.Min(0.04f, extraPods * 0.02f);
                return 1.08f + normalBonus;
            }

            // AirborneInternalGen
            if (isSurging)
                return 1.12f;
            if (strategy == AirbornePodStrategy.EcoLoiter)
                return 1.02f;
            return 1.04f;
        }

        public static void ComputeAltitudeCoolingModifiers(
            float altitudeFeet,
            out float heatRiseMult,
            out float cooldownRateMult)
        {
            if (altitudeFeet >= 25000f)
            {
                heatRiseMult = 0.75f;
                cooldownRateMult = 1.25f;
                return;
            }
            if (altitudeFeet <= 5000f)
            {
                heatRiseMult = 1.15f;
                cooldownRateMult = 0.90f;
                return;
            }

            float t = (altitudeFeet - 5000f) / 20000f;
            heatRiseMult = 1.15f + (0.75f - 1.15f) * t;
            cooldownRateMult = 0.90f + (1.25f - 0.90f) * t;
        }

        public static void ComputeBusThermalModifiers(
            AirframeEwBusClass busClass,
            bool noseRadarOn,
            out float heatRiseMult,
            out float cooldownRateMult)
        {
            switch (busClass)
            {
                case AirframeEwBusClass.TacticalFighterBus:
                    if (noseRadarOn)
                    {
                        heatRiseMult = 1.25f;
                        cooldownRateMult = 0.90f;
                    }
                    else
                    {
                        heatRiseMult = 0.85f;
                        cooldownRateMult = 1.15f;
                    }
                    break;

                case AirframeEwBusClass.HeavyApuBus:
                    heatRiseMult = 0.85f;
                    cooldownRateMult = 1.15f;
                    break;

                case AirframeEwBusClass.None:
                default:
                    heatRiseMult = 1.00f;
                    cooldownRateMult = 1.00f;
                    break;
            }
        }

        public static float ComputeClampedJammerPeakPowerKw(
            float rawPeakPowerKw,
            float gainFactor,
            bool isAirborne,
            EcmArchitecture arch)
        {
            if (rawPeakPowerKw <= 0f || gainFactor <= 0f)
                return rawPeakPowerKw;

            float kneeErp;
            float capErp;
            if (isAirborne)
            {
                if (arch == EcmArchitecture.MultiBeamAESA)
                {
                    kneeErp = 1200f;
                    capErp = 2500f;
                }
                else
                {
                    kneeErp = 600f;
                    capErp = 1500f;
                }
            }
            else
            {
                if (arch == EcmArchitecture.MultiBeamAESA)
                {
                    kneeErp = 2500f;
                    capErp = 6000f;
                }
                else
                {
                    kneeErp = 1500f;
                    capErp = 3500f;
                }
            }

            double rawErp = (double)rawPeakPowerKw * (double)gainFactor;
            if (rawErp <= kneeErp)
                return rawPeakPowerKw;

            double headroom = capErp - kneeErp;
            double excess = rawErp - kneeErp;
            double clampedErp = kneeErp + headroom * (excess / (excess + headroom));
            return (float)(clampedErp / gainFactor);
        }

        public static float ComputeErpClampScale(
            float rawPeakPowerKw,
            float gainFactor,
            bool isAirborne,
            EcmArchitecture arch)
        {
            if (rawPeakPowerKw <= 1e-6f || gainFactor <= 0f)
                return 1.0f;

            float clamped = ComputeClampedJammerPeakPowerKw(rawPeakPowerKw, gainFactor, isAirborne, arch);
            return clamped / rawPeakPowerKw;
        }

        public static float ComputeJammer3DElevationFactor(
            float dx,
            float dy,
            float dz,
            bool isAirborne,
            EcmArchitecture arch)
        {
            float horiz = (float)Math.Sqrt((double)dx * dx + (double)dz * dz);
            float elevDeg = (float)Math.Atan2(dy, horiz > 1e-4f ? horiz : 1e-4f) * RadToDeg;

            if (isAirborne)
            {
                float depDeg = -elevDeg;
                if (depDeg > 0f)
                {
                    if (arch == EcmArchitecture.MultiBeamAESA)
                    {
                        if (depDeg <= 60f)
                            return 1.0f;
                        if (depDeg >= 80f)
                            return 0.025118864f; // -16 dB
                        float t = (depDeg - 60f) / 20f;
                        float db = -14.0f * t;
                        return (float)Math.Pow(10.0, db * 0.1);
                    }
                    else
                    {
                        if (depDeg <= 40f)
                            return 1.0f;
                        if (depDeg >= 70f)
                            return 0.01f; // -20 dB
                        float t = (depDeg - 40f) / 30f;
                        float db = -18.0f * t;
                        return (float)Math.Pow(10.0, db * 0.1);
                    }
                }

                // Gentle dorsal shadowing above aircraft
                if (elevDeg > 45f)
                {
                    float t = Math.Min(1.0f, (elevDeg - 45f) / 45f);
                    float db = -6.0f - 8.0f * t;
                    return (float)Math.Pow(10.0, db * 0.1);
                }

                return 1.0f;
            }

            // Ship / land jammer: zenith cone of silence above mast
            float zenithStart = arch == EcmArchitecture.MultiBeamAESA ? 75f : 65f;
            if (elevDeg <= zenithStart)
                return 1.0f;

            float zt = Math.Min(1.0f, (elevDeg - zenithStart) / (90f - zenithStart));
            float zdb = -14.0f * zt;
            return (float)Math.Pow(10.0, zdb * 0.1);
        }

        public static float ComputeRadar3DAngularAttenuation(
            float tgtDx,
            float tgtDy,
            float tgtDz,
            float jamDx,
            float jamDy,
            float jamDz,
            float azBeamWidthDeg,
            in RadarEwProfile profile)
        {
            double tgtHoriz = Math.Sqrt((double)tgtDx * tgtDx + (double)tgtDz * tgtDz);
            double jamHoriz = Math.Sqrt((double)jamDx * jamDx + (double)jamDz * jamDz);

            float deltaAzDeg = 0f;
            if (tgtHoriz > 1e-4 && jamHoriz > 1e-4)
            {
                double dotAz = ((double)tgtDx * jamDx + (double)tgtDz * jamDz) / (tgtHoriz * jamHoriz);
                if (dotAz > 1.0) dotAz = 1.0;
                else if (dotAz < -1.0) dotAz = -1.0;
                deltaAzDeg = (float)Math.Acos(dotAz) * RadToDeg;
            }

            float elTgtDeg = (float)Math.Atan2(tgtDy, tgtHoriz > 1e-4 ? tgtHoriz : 1e-4) * RadToDeg;
            float elJamDeg = (float)Math.Atan2(jamDy, jamHoriz > 1e-4 ? jamHoriz : 1e-4) * RadToDeg;
            float deltaElDeg = elTgtDeg - elJamDeg;
            if (deltaElDeg < 0f) deltaElDeg = -deltaElDeg;

            float azHalf = azBeamWidthDeg * 0.5f;
            if (azHalf < 0.5f) azHalf = 0.5f;
            else if (azHalf > 12.0f) azHalf = 12.0f;

            float elHalf = profile.VerticalBeamWidthDeg * 0.5f;
            if (profile.Is3DPencilBeam)
            {
                if (elHalf < 0.5f) elHalf = 0.5f;
                else if (elHalf > 8.0f) elHalf = 8.0f;
            }
            else
            {
                if (elHalf < 10.0f) elHalf = 10.0f;
                else if (elHalf > 20.0f) elHalf = 20.0f;
            }

            float azRatio = deltaAzDeg / azHalf;
            float elRatio = deltaElDeg / elHalf;
            float combinedRatio = (float)Math.Sqrt((double)azRatio * azRatio + (double)elRatio * elRatio);
            return EwPhysicsMath.ComputeAngularAttenuation(combinedRatio * azHalf, azBeamWidthDeg, in profile);
        }

        public static float ComputeAirframeBankMaskingFactor(
            float upY,
            float rightX,
            float rightY,
            float rightZ,
            float dirToVictimX,
            float dirToVictimY,
            float dirToVictimZ)
        {
            return ComputeAirframeBankMaskingFactor(
                upY, rightX, rightY, rightZ,
                dirToVictimX, dirToVictimY, dirToVictimZ,
                EcmArchitecture.Barrage);
        }

        public static float ComputeAirframeBankMaskingFactor(
            float upY,
            float rightX,
            float rightY,
            float rightZ,
            float dirToVictimX,
            float dirToVictimY,
            float dirToVictimZ,
            EcmArchitecture arch)
        {
            float clampedUpY = upY > 1f ? 1f : (upY < -1f ? -1f : upY);
            float rollDeg = (float)Math.Acos(clampedUpY) * RadToDeg;
            if (rollDeg <= 35f)
                return 1.0f;

            float sideDot = rightX * dirToVictimX + rightY * dirToVictimY + rightZ * dirToVictimZ;
            bool shadowed = (sideDot * rightY) > 0.08f;
            bool dualPodAesa = arch == EcmArchitecture.MultiBeamAESA;

            if (shadowed)
            {
                float db;
                if (dualPodAesa)
                {
                    if (rollDeg <= 60f)
                    {
                        float t = (rollDeg - 35f) / 25f;
                        db = -3.0f * t;
                    }
                    else
                    {
                        float t = Math.Min(1.0f, (rollDeg - 60f) / 25f);
                        db = -3.0f - 3.0f * t;
                    }
                }
                else
                {
                    if (rollDeg <= 60f)
                    {
                        float t = (rollDeg - 35f) / 25f;
                        db = -6.0f * t;
                    }
                    else
                    {
                        float t = Math.Min(1.0f, (rollDeg - 60f) / 25f);
                        db = -6.0f - 6.0f * t;
                    }
                }
                return (float)Math.Pow(10.0, db * 0.1);
            }

            if (rollDeg <= 55f)
                return 1.0f;

            float lt = Math.Min(1.0f, (rollDeg - 55f) / 30f);
            float ldb = (dualPodAesa ? -2.0f : -4.0f) * lt;
            return (float)Math.Pow(10.0, ldb * 0.1);
        }

        public static float ComputeMultiBeamPowerFactor(int activeBeams)
        {
            if (activeBeams <= 1)
                return 1.0f;
            int m = activeBeams >= 3 ? 3 : 2;
            return (float)Math.Pow(m, -1.4);
        }

        public static int ComputeDecmChannelCapacity(EcmArchitecture arch, int simultaneousBands)
        {
            switch (arch)
            {
                case EcmArchitecture.MultiBeamAESA:
                    return simultaneousBands >= 3 ? 6 : 4;
                case EcmArchitecture.Barrage:
                    return 1;
                case EcmArchitecture.Spot:
                case EcmArchitecture.Deceptive:
                default:
                    return 2;
            }
        }

        public static float ComputeDecmSalvoSaturationFactor(int simultaneousMissiles, int channelCapacity)
        {
            if (channelCapacity <= 0)
                return 0f;
            if (simultaneousMissiles <= channelCapacity)
                return 1.0f;
            return (float)channelCapacity / simultaneousMissiles;
        }
    }
}
