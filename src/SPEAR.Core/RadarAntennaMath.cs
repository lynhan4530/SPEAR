using System;

namespace SPEAR.Core
{
    public readonly struct AntennaEval
    {
        public readonly float ScanLossMultiplier;
        public readonly float ElevationMultiplier;
        public readonly float OffBoresightDeg;
        public readonly float ElevationDeg;
        public readonly float BroadenedBeamWidthDeg;
        public readonly bool IsInZenithBlindCone;
        public readonly bool IsInForeAftBlindZone;
        public readonly bool IsHardBlind;
        public readonly bool IsScanLossDegraded;

        public AntennaEval(
            float scanLossMultiplier,
            float elevationMultiplier,
            float offBoresightDeg,
            float elevationDeg,
            float broadenedBeamWidthDeg,
            bool isInZenithBlindCone,
            bool isInForeAftBlindZone,
            bool isHardBlind,
            bool isScanLossDegraded)
        {
            ScanLossMultiplier = scanLossMultiplier;
            ElevationMultiplier = elevationMultiplier;
            OffBoresightDeg = offBoresightDeg;
            ElevationDeg = elevationDeg;
            BroadenedBeamWidthDeg = broadenedBeamWidthDeg;
            IsInZenithBlindCone = isInZenithBlindCone;
            IsInForeAftBlindZone = isInForeAftBlindZone;
            IsHardBlind = isHardBlind;
            IsScanLossDegraded = isScanLossDegraded;
        }

        public static AntennaEval Neutral(float nominalBeamWidthDeg = 1.5f) =>
            new AntennaEval(1f, 1f, 0f, 0f, MathF.Max(0.1f, nominalBeamWidthDeg), false, false, false, false);
    }

    /// <summary>
    /// Pure zero-GC antenna geometry, planar phased-array scan-loss, elevation zenith envelope,
    /// and scan/confirmation cadence math for SPEAR.Radar.
    /// Coordinate convention matches Unity left-handed Y-up (+Z fwd, +X starboard/right, +Y up).
    /// </summary>
    public static class RadarAntennaMath
    {
        private const float DegToRad = MathF.PI / 180f;
        private const float RadToDeg = 180f / MathF.PI;
        private const float ScanLossExponent = 0.65f;
        private const float MinCosTheta = 0.05f;
        private const float RepositionableTiltDeg = 35f;
        private const float SingleFaceMaxOffBoresightDeg = 75f;
        private const float RepositionableMaxElectronicDeg = 70f;
        private const float SideLookingDualMaxAzFromBeamDeg = 75f;
        private const float SideLookingEndfireRangeFactor = 0.68f;
        private const float SideLookingEndfireHalfAngleDeg = 35f;

        /// <summary>
        /// Modular wrap-around ViewArc width and center (Sea Power uses +deg starboard, -deg port,
        /// and allows wrap-around stern sectors where arcMinDeg &gt; arcMaxDeg, e.g. 135,-135).
        /// </summary>
        public static void ComputeArcWidthAndCenter(float arcMinDeg, float arcMaxDeg, out float widthDeg, out float centerDeg)
        {
            float minA = SanitizeFinite(arcMinDeg);
            float maxA = SanitizeFinite(arcMaxDeg);
            if (minA < -180f && maxA > 180f)
            {
                widthDeg = 360f;
                centerDeg = 0f;
                return;
            }

            if (minA <= maxA)
                widthDeg = maxA - minA;
            else
                widthDeg = 360f - minA + maxA;

            widthDeg = Clamp(widthDeg, 0f, 360f);
            centerDeg = Normalize180(minA + 0.5f * widthDeg);
        }

        /// <summary>
        /// Resolves effective topology respecting mount rotatability and live horizontal ViewArcs.
        /// Never treats rotatable turrets or 360-deg-authored land SAMs as fixed SingleFixedFace.
        /// </summary>
        public static RadarArrayTopology ResolveEffectiveTopology(
            in RadarProfile profile,
            bool isAirborneHost,
            bool isMountRotatable,
            float horizArcWidthDeg)
        {
            RadarArrayTopology topo = profile.ArrayTopology;
            if (topo == RadarArrayTopology.None)
                return RadarArrayTopology.None;

            if (!isAirborneHost)
            {
                if (topo == RadarArrayTopology.SingleFixedFace || topo == RadarArrayTopology.RepositionableFace)
                {
                    if (isMountRotatable || horizArcWidthDeg >= 200f)
                        return RadarArrayTopology.RotatingPhasedArray;
                }
                else if (topo == RadarArrayTopology.RotatingPhasedArray)
                {
                    if (!isMountRotatable && horizArcWidthDeg > 1f && horizArcWidthDeg < 200f)
                        return RadarArrayTopology.SingleFixedFace;
                }
            }

            return topo;
        }

        public static AntennaEval EvaluateAntennaGainAndElevation(
            in RadarProfile profile,
            Vec3 sensorPosU,
            Vec3 targetPosU,
            Vec3 hostForward,
            Vec3 hostUp,
            Vec3 mountForward,
            bool isAirborneHost,
            bool isMountRotatable,
            float horizArcMinDeg,
            float horizArcMaxDeg,
            float vertArcMaxDeg,
            float nominalBeamWidthDeg,
            RadarTargetDomain domain,
            bool isRangeEstimate,
            bool enableArrayScanLoss,
            bool enableElevationEnvelope)
        {
            float baseBw = MathF.Max(0.1f, SanitizeFinite(nominalBeamWidthDeg));
            Vec3 deltaU = new Vec3(targetPosU.X - sensorPosU.X, targetPosU.Y - sensorPosU.Y, targetPosU.Z - sensorPosU.Z);
            float distSqU = deltaU.X * deltaU.X + deltaU.Y * deltaU.Y + deltaU.Z * deltaU.Z;
            if (distSqU < 1e-8f)
                return AntennaEval.Neutral(baseBw);

            float distU = MathF.Sqrt(distSqU);
            Vec3 dir3D = new Vec3(deltaU.X / distU, deltaU.Y / distU, deltaU.Z / distU);
            float horizSqU = deltaU.X * deltaU.X + deltaU.Z * deltaU.Z;
            float horizMagU = MathF.Sqrt(horizSqU);
            float horizM = horizMagU * SpearUnits.MetersPerUnity;
            float dzM = deltaU.Y * SpearUnits.MetersPerUnity;

            // Curved-earth radar elevation angle (4/3 R_earth).
            float elRad = MathF.Atan2(dzM, MathF.Max(1f, horizM)) - horizM / (2f * SpearUnits.EarthRadiusRadarMeters);
            float elDeg = Clamp(elRad * RadToDeg, -90f, 90f);

            float scanLossMult = 1f;
            float offBoresightDeg = 0f;
            float cosThetaEff = 1f;
            bool isHardBlind = false;
            bool isForeAftBlind = false;
            bool isZenithBlind = false;

            if (enableArrayScanLoss && profile.ArrayTopology != RadarArrayTopology.None)
            {
                ComputeArcWidthAndCenter(horizArcMinDeg, horizArcMaxDeg, out float arcWidthDeg, out float arcCenterDeg);
                RadarArrayTopology topo = ResolveEffectiveTopology(in profile, isAirborneHost, isMountRotatable, arcWidthDeg);

                bool bypassAirborneNoseEstimate = isRangeEstimate && isAirborneHost &&
                    (topo == RadarArrayTopology.SingleFixedFace || topo == RadarArrayTopology.RepositionableFace);

                if (!bypassAirborneNoseEstimate)
                {
                    Vec3 flatFwd = NormalizeHorizontal(hostForward, out bool hasFlatFwd);
                    if (!hasFlatFwd)
                        flatFwd = new Vec3(0f, 0f, 1f);
                    // Unity left-handed Y-up: Cross(up, fwd) = (fwd.z, 0, -fwd.x) points starboard (+X when fwd=+Z).
                    Vec3 flatRight = new Vec3(flatFwd.Z, 0f, -flatFwd.X);

                    float cantRad = profile.FaceCantDeg * DegToRad;
                    float cosCant = MathF.Cos(cantRad);
                    float sinCant = MathF.Sin(cantRad);

                    switch (topo)
                    {
                        case RadarArrayTopology.SingleFixedFace:
                        case RadarArrayTopology.RepositionableFace:
                        {
                            Vec3 normal;
                            if (isAirborneHost)
                            {
                                Vec3 fwd3 = Normalize3(hostForward, new Vec3(0f, 0f, 1f));
                                Vec3 up3 = Normalize3(hostUp, new Vec3(0f, 1f, 0f));
                                normal = Normalize3(new Vec3(
                                    fwd3.X * cosCant + up3.X * sinCant,
                                    fwd3.Y * cosCant + up3.Y * sinCant,
                                    fwd3.Z * cosCant + up3.Z * sinCant), fwd3);
                            }
                            else
                            {
                                Vec3 mFwd = NormalizeHorizontal(mountForward, out bool hasMountFwd);
                                if (!hasMountFwd)
                                    mFwd = flatFwd;
                                Vec3 mRight = new Vec3(mFwd.Z, 0f, -mFwd.X);
                                float cRad = arcCenterDeg * DegToRad;
                                float cCos = MathF.Cos(cRad);
                                float cSin = MathF.Sin(cRad);
                                Vec3 hDir = new Vec3(mFwd.X * cCos + mRight.X * cSin, 0f, mFwd.Z * cCos + mRight.Z * cSin);
                                normal = new Vec3(hDir.X * cosCant, sinCant, hDir.Z * cosCant);
                            }

                            float dot = Clamp(Dot(normal, dir3D), -1f, 1f);
                            float rawThetaDeg = MathF.Acos(dot) * RadToDeg;
                            float effThetaDeg = topo == RadarArrayTopology.RepositionableFace
                                ? MathF.Max(0f, rawThetaDeg - RepositionableTiltDeg)
                                : rawThetaDeg;
                            float maxDeg = topo == RadarArrayTopology.RepositionableFace
                                ? RepositionableMaxElectronicDeg
                                : SingleFaceMaxOffBoresightDeg;

                            offBoresightDeg = effThetaDeg;
                            if (effThetaDeg > maxDeg)
                            {
                                scanLossMult = 0f;
                                cosThetaEff = MinCosTheta;
                                isForeAftBlind = true;
                                isHardBlind = true;
                            }
                            else
                            {
                                cosThetaEff = Clamp(MathF.Cos(effThetaDeg * DegToRad), MinCosTheta, 1f);
                                scanLossMult = MathF.Pow(cosThetaEff, ScanLossExponent);
                            }
                            break;
                        }

                        case RadarArrayTopology.FourFaceFixed:
                        case RadarArrayTopology.SixFaceFixed:
                        case RadarArrayTopology.ThreeFaceFixed:
                        {
                            int faceCount = topo == RadarArrayTopology.FourFaceFixed ? 4 : (topo == RadarArrayTopology.SixFaceFixed ? 6 : 3);
                            float stepDeg = 360f / faceCount;
                            float bestDot = -1f;
                            for (int i = 0; i < faceCount; i++)
                            {
                                float azRad = (profile.FaceAzimuthOffsetDeg + stepDeg * i) * DegToRad;
                                float ca = MathF.Cos(azRad);
                                float sa = MathF.Sin(azRad);
                                float nx = (flatFwd.X * ca + flatRight.X * sa) * cosCant;
                                float nz = (flatFwd.Z * ca + flatRight.Z * sa) * cosCant;
                                float d = nx * dir3D.X + sinCant * dir3D.Y + nz * dir3D.Z;
                                if (d > bestDot)
                                    bestDot = d;
                            }

                            // ElevationEnvelope owns the zenith cutoff on multi-face arrays.
                            cosThetaEff = Clamp(bestDot, MinCosTheta, 1f);
                            offBoresightDeg = MathF.Acos(Clamp(bestDot, 0f, 1f)) * RadToDeg;
                            scanLossMult = MathF.Pow(cosThetaEff, ScanLossExponent);
                            break;
                        }

                        case RadarArrayTopology.SideLookingDual:
                        {
                            if (horizMagU < 1e-4f)
                            {
                                // Target directly overhead/underneath: let ElevationEnvelope own |el| = 90 deg.
                                cosThetaEff = Clamp(MathF.Cos(MathF.Abs(elRad)), MinCosTheta, 1f);
                                offBoresightDeg = MathF.Abs(elDeg);
                                scanLossMult = MathF.Pow(cosThetaEff, ScanLossExponent);
                            }
                            else
                            {
                                float hx = deltaU.X / horizMagU;
                                float hz = deltaU.Z / horizMagU;
                                float fwdComp = hx * flatFwd.X + hz * flatFwd.Z;
                                float rightComp = hx * flatRight.X + hz * flatRight.Z;
                                float relAzDeg = MathF.Atan2(rightComp, fwdComp) * RadToDeg;
                                float azFromBeam = MathF.Min(MathF.Abs(relAzDeg - 90f), MathF.Abs(relAzDeg + 90f));
                                if (azFromBeam > SideLookingDualMaxAzFromBeamDeg)
                                {
                                    offBoresightDeg = azFromBeam;
                                    cosThetaEff = MinCosTheta;
                                    scanLossMult = 0f;
                                    isForeAftBlind = true;
                                    isHardBlind = true;
                                }
                                else
                                {
                                    Vec3 beamNormal = rightComp >= 0f ? flatRight : new Vec3(-flatRight.X, 0f, -flatRight.Z);
                                    float dot = Clamp(Dot(beamNormal, dir3D), MinCosTheta, 1f);
                                    cosThetaEff = dot;
                                    offBoresightDeg = MathF.Acos(dot) * RadToDeg;
                                    scanLossMult = MathF.Pow(cosThetaEff, ScanLossExponent);
                                }
                            }
                            break;
                        }

                        case RadarArrayTopology.SideLookingEndfire:
                        {
                            if (horizMagU < 1e-4f)
                            {
                                cosThetaEff = Clamp(MathF.Cos(MathF.Abs(elRad)), MinCosTheta, 1f);
                                offBoresightDeg = MathF.Abs(elDeg);
                                scanLossMult = MathF.Pow(cosThetaEff, ScanLossExponent);
                            }
                            else
                            {
                                float hx = deltaU.X / horizMagU;
                                float hz = deltaU.Z / horizMagU;
                                float fwdComp = hx * flatFwd.X + hz * flatFwd.Z;
                                float rightComp = hx * flatRight.X + hz * flatRight.Z;
                                float absRelAz = MathF.Abs(MathF.Atan2(rightComp, fwdComp) * RadToDeg);

                                Vec3 beamNormal = rightComp >= 0f ? flatRight : new Vec3(-flatRight.X, 0f, -flatRight.Z);
                                float sideDot = Clamp(Dot(beamNormal, dir3D), 0f, 1f);
                                float sideMult = sideDot > 0f ? MathF.Pow(MathF.Max(sideDot, MinCosTheta), ScanLossExponent) : 0f;

                                bool inEndfire = absRelAz <= SideLookingEndfireHalfAngleDeg || absRelAz >= (180f - SideLookingEndfireHalfAngleDeg);
                                float endfireMult = inEndfire
                                    ? SideLookingEndfireRangeFactor * MathF.Pow(Clamp(MathF.Cos(MathF.Abs(elRad)), MinCosTheta, 1f), ScanLossExponent)
                                    : 0f;

                                if (endfireMult > sideMult)
                                {
                                    scanLossMult = endfireMult;
                                    cosThetaEff = Clamp(MathF.Pow(MathF.Max(endfireMult, 1e-4f), 1f / ScanLossExponent), MinCosTheta, 1f);
                                    offBoresightDeg = MathF.Acos(Clamp(cosThetaEff, 0f, 1f)) * RadToDeg;
                                }
                                else
                                {
                                    scanLossMult = sideMult;
                                    cosThetaEff = Clamp(sideDot, MinCosTheta, 1f);
                                    offBoresightDeg = MathF.Acos(Clamp(sideDot, 0f, 1f)) * RadToDeg;
                                }
                            }
                            break;
                        }

                        case RadarArrayTopology.RotatingPhasedArray:
                        {
                            float elOffDeg = MathF.Abs(elDeg - profile.FaceCantDeg);
                            offBoresightDeg = elOffDeg;
                            cosThetaEff = Clamp(MathF.Cos(elOffDeg * DegToRad), MinCosTheta, 1f);
                            scanLossMult = MathF.Pow(cosThetaEff, ScanLossExponent);
                            break;
                        }
                    }
                }
            }

            float elMult = 1f;
            // Always evaluate ElevationEnvelope even if ArrayScanLoss already set IsHardBlind,
            // so a target inside both a horizontal blind zone and zenith cone reports ZenithBlind (MaxAlt).
            if (enableElevationEnvelope && domain != RadarTargetDomain.NonCombat)
            {
                bool isAircraftNoseRadar = isAirborneHost && !profile.IsAwacs;
                bool symmetricAwacs = profile.IsAwacs && !profile.IsMaritimePeriscopeOptimized;
                // Symmetric AWACS underbelly/overhead cone applies to ALL combat domains (incl. ships underneath);
                // non-AWACS radars apply zenith limits strictly to Airborne targets at positive elevation.
                if (!isAircraftNoseRadar && (symmetricAwacs || domain == RadarTargetDomain.Airborne))
                {
                    float checkEl = symmetricAwacs ? MathF.Abs(elDeg) : elDeg;
                    if (checkEl > 0f)
                    {
                        float effMaxEl = (float.IsFinite(vertArcMaxDeg) && vertArcMaxDeg > 0f && vertArcMaxDeg < 90f)
                            ? MathF.Min(profile.MaxElevationDeg, vertArcMaxDeg)
                            : profile.MaxElevationDeg;
                        float effRollStart = MathF.Min(profile.ElevationRollOffStartDeg, MathF.Max(0f, effMaxEl - 1f));

                        if (checkEl > effMaxEl)
                        {
                            elMult = 0f;
                            isZenithBlind = true;
                            isHardBlind = true;
                        }
                        else if (checkEl > effRollStart)
                        {
                            float span = MathF.Max(1f, effMaxEl - effRollStart);
                            float t = Clamp01((checkEl - effRollStart) / span);
                            // Raised-cosine taper from 1.00 down to 0.25 at the blind-cone boundary.
                            elMult = 0.25f + 0.75f * 0.5f * (1f + MathF.Cos(MathF.PI * t));
                        }
                    }
                }
            }

            float broadenedBw = baseBw / MathF.Max(cosThetaEff, 0.25f);
            bool degraded = isHardBlind || scanLossMult < 0.96f || elMult < 0.96f;
            return new AntennaEval(
                scanLossMult,
                elMult,
                offBoresightDeg,
                elDeg,
                broadenedBw,
                isZenithBlind,
                isForeAftBlind,
                isHardBlind,
                degraded);
        }

        public static float ResolveEffectiveSweepPeriod(
            in RadarProfile profile,
            bool isDirectedSearch,
            float iniScanPeriodSec,
            bool observeActive,
            float oodaScale)
        {
            float basePeriod;
            if (profile.NominalSweepPeriodSec > 0.01f)
            {
                basePeriod = profile.NominalSweepPeriodSec;
            }
            else if (profile.ArrayTopology == RadarArrayTopology.FourFaceFixed ||
                     profile.ArrayTopology == RadarArrayTopology.SixFaceFixed ||
                     profile.ArrayTopology == RadarArrayTopology.ThreeFaceFixed ||
                     profile.ArrayTopology == RadarArrayTopology.SideLookingDual ||
                     profile.ArrayTopology == RadarArrayTopology.SideLookingEndfire ||
                     profile.ArrayTopology == RadarArrayTopology.SingleFixedFace ||
                     profile.ArrayTopology == RadarArrayTopology.RepositionableFace)
            {
                basePeriod = profile.Antenna == RadarAntennaKind.Aesa ? 1.5f : 2.0f;
            }
            else if (profile.ArrayTopology == RadarArrayTopology.RotatingPhasedArray)
            {
                if (iniScanPeriodSec > 0.01f)
                    basePeriod = iniScanPeriodSec;
                else if (profile.IsMaritimePeriscopeOptimized)
                    basePeriod = 2.0f;
                else
                    basePeriod = 4.0f;
            }
            else if (isDirectedSearch)
            {
                // Mechanical DirectedSearch: fast maritime periscope radar vs fighter bar-scan frame.
                basePeriod = profile.IsMaritimePeriscopeOptimized ? 2.0f : 3.5f;
            }
            else
            {
                basePeriod = iniScanPeriodSec > 0.01f ? iniScanPeriodSec : 4.0f;
            }

            float scale = observeActive ? MathF.Max(0.1f, SanitizeFinite(oodaScale)) : 1f;
            return Clamp(basePeriod * scale, 0.5f, 30.0f);
        }

        public static bool RequiresTwoSweepConfirm(
            in RadarProfile profile,
            bool isDirectedSearch,
            bool observeActive)
        {
            if (profile.ConfirmMode == RadarConfirmMode.SingleSweep)
                return false;
            if (profile.ConfirmMode == RadarConfirmMode.TwoSweep)
                return true;

            // Any PESA/AESA (fixed or rotating) confirms on the first sweep via electronic back-scan dwell.
            if (profile.Antenna == RadarAntennaKind.Pesa || profile.Antenna == RadarAntennaKind.Aesa)
                return false;

            // Mechanical DirectedSearch (fighter bar-scan / MPA) confirms on 1 sweep when OODA Observe is off,
            // 2 sweeps when Observe is on. Mechanical rotating Search always requires 2-sweep confirm.
            return !isDirectedSearch || observeActive;
        }

        private static Vec3 NormalizeHorizontal(Vec3 v, out bool valid)
        {
            float sq = v.X * v.X + v.Z * v.Z;
            if (sq < 1e-4f || !float.IsFinite(sq))
            {
                valid = false;
                return new Vec3(0f, 0f, 1f);
            }
            valid = true;
            float inv = 1f / MathF.Sqrt(sq);
            return new Vec3(v.X * inv, 0f, v.Z * inv);
        }

        private static Vec3 Normalize3(Vec3 v, Vec3 fallback)
        {
            float sq = v.X * v.X + v.Y * v.Y + v.Z * v.Z;
            if (sq < 1e-6f || !float.IsFinite(sq))
                return fallback;
            float inv = 1f / MathF.Sqrt(sq);
            return new Vec3(v.X * inv, v.Y * inv, v.Z * inv);
        }

        private static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        private static float Normalize180(float deg)
        {
            if (!float.IsFinite(deg)) return 0f;
            float d = deg % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        private static float SanitizeFinite(float v) => float.IsFinite(v) ? v : 0f;
        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    }
}
