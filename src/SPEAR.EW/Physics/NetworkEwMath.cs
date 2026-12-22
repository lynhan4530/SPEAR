#nullable disable
using System;
using DynamicEwMod.Data;

namespace DynamicEwMod.Physics
{
    public static class NetworkEwMath
    {
        private const double DegToRad = Math.PI / 180.0;
        private const double RadToDeg = 180.0 / Math.PI;
        private const float SatcomRxAttenLinear = 0.00031622776f; // 10^(-35 / 10)

        public static DatalinkJamTier ClassifyDatalinkTier(EwDatalinkFlags standard, int platformCecTier)
        {
            if ((standard & EwDatalinkFlags.SatcomUplink) != 0)
                return DatalinkJamTier.Tier0_SatcomImmune;

            if ((standard & (EwDatalinkFlags.Usg2Cec | EwDatalinkFlags.Ttnt | EwDatalinkFlags.Madl | EwDatalinkFlags.Ifdl)) != 0)
                return DatalinkJamTier.Tier1_DirectionalLpi;

            if ((standard & (EwDatalinkFlags.Link16 | EwDatalinkFlags.Jsidls | EwDatalinkFlags.Tks2Apd518 | EwDatalinkFlags.RuFortTvm)) != 0)
                return DatalinkJamTier.Tier2_FhssTactical;

            if (platformCecTier == 1 && standard != EwDatalinkFlags.None)
                return DatalinkJamTier.Tier1_DirectionalLpi;

            return DatalinkJamTier.Tier3_LegacyNarrowband;
        }

        public static float ComputeCommsJamEraFactor(EcmArchitecture arch)
        {
            return arch switch
            {
                EcmArchitecture.Barrage => 0.45f,
                EcmArchitecture.Spot => 0.70f,
                EcmArchitecture.Deceptive => 0.85f,
                EcmArchitecture.MultiBeamAESA => 1.00f,
                _ => 0.50f
            };
        }

        public static float ComputeDatalinkJamLoad(
            in DatalinkEwProfile link,
            float linkRangeKm,
            float jammerToRxRangeKm,
            float jammerPeakPowerKw,
            float jammerGainFactor,
            float jammerBandFactor,
            float surgeMult,
            EcmArchitecture jammerArch,
            float jammerOffAxisDeg,
            float jammerHalfFovDeg,
            float jammerFromLinkAxisDeg)
        {
            if (jammerPeakPowerKw <= 0f || jammerGainFactor <= 0f || jammerBandFactor <= 0f || surgeMult <= 0f)
                return 0f;

            double rLink = linkRangeKm < 0.5f ? 0.5 : linkRangeKm;
            double rJam = jammerToRxRangeKm < 0.5f ? 0.5 : jammerToRxRangeKm;

            double txPower = link.TxPowerKw > 0.001f ? link.TxPowerKw : 0.2;
            double txGain = link.TxGainFactor > 0.1f ? link.TxGainFactor : 1.5;
            double signal = (txPower * txGain) / (rLink * rLink);

            float jamEmission = EwPhysicsMath.ComputeJammerOffBoresightEmission(jammerOffAxisDeg, jammerHalfFovDeg, jammerArch);
            float eraFactor = ComputeCommsJamEraFactor(jammerArch);

            float rxAntAtten;
            if (link.IsSatcom)
            {
                rxAntAtten = SatcomRxAttenLinear;
            }
            else
            {
                float absLinkAngle = jammerFromLinkAxisDeg < 0f ? -jammerFromLinkAxisDeg : jammerFromLinkAxisDeg;
                float halfBeam = link.DirectionalHalfBeamDeg > 1f ? link.DirectionalHalfBeamDeg : 15f;
                if (absLinkAngle <= halfBeam)
                {
                    rxAntAtten = 1.0f;
                }
                else
                {
                    float sidelobeLinear = (float)Math.Pow(10.0, link.RxSidelobeDb * 0.1);
                    float transitionSpan = halfBeam * 2.0f;
                    float t = (absLinkAngle - halfBeam) / transitionSpan;
                    if (t >= 1.0f)
                    {
                        rxAntAtten = sidelobeLinear;
                    }
                    else
                    {
                        double db = t * link.RxSidelobeDb;
                        rxAntAtten = (float)Math.Pow(10.0, db * 0.1);
                    }
                }
            }

            double jamPower = ((double)jammerPeakPowerKw * jammerGainFactor * jammerBandFactor * surgeMult * eraFactor * jamEmission * rxAntAtten) / (rJam * rJam);
            double ajLinear = Math.Pow(10.0, -link.AjMarginDb * 0.1);
            return (float)((jamPower / signal) * ajLinear);
        }

        public static bool ShouldDropLinkPacket(float jamLoad, int entityHash, double missionTimeSeconds)
        {
            if (jamLoad < 0.35f)
                return false;
            if (jamLoad >= 1.00f)
                return true;

            float norm = (jamLoad - 0.35f) / 0.65f;
            float dropFraction = 0.25f + 0.65f * norm;

            const double period = 2.0;
            double phaseOffset = ((entityHash & 0xFF) / 256.0) * period;
            double t = (missionTimeSeconds + phaseOffset) % period;
            if (t < 0.0)
                t += period;
            double cyclePos = t / period;
            return cyclePos < dropFraction;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        public static TriangulationSolution SolveStrobeTriangulation(
            StrobeObservation[] obs,
            int count,
            double anchorX,
            double anchorZ)
        {
            TriangulationSolution empty = default;
            if (obs == null || count < 2 || count > obs.Length || !Finite(anchorX) || !Finite(anchorZ))
                return empty;

            int n = count;

            double maxCrossRad = 0.0;
            for (int i = 0; i < n; i++)
            {
                if (!Finite(obs[i].BearingRad) || !Finite(obs[i].BearingStdDevRad) ||
                    obs[i].BearingStdDevRad < 0 || !Finite(obs[i].RxX) || !Finite(obs[i].RxZ)) return empty;
                double dx1 = Math.Sin(obs[i].BearingRad);
                double dz1 = Math.Cos(obs[i].BearingRad);
                for (int j = i + 1; j < n; j++)
                {
                    double dx2 = Math.Sin(obs[j].BearingRad);
                    double dz2 = Math.Cos(obs[j].BearingRad);
                    double dot = dx1 * dx2 + dz1 * dz2;
                    if (dot > 1.0) dot = 1.0;
                    if (dot < -1.0) dot = -1.0;
                    double angle = Math.Acos(Math.Abs(dot));
                    if (angle > maxCrossRad)
                        maxCrossRad = angle;
                }
            }

            float maxCrossDeg = (float)(maxCrossRad * RadToDeg);
            if (maxCrossDeg < 5.0f)
                return empty;

            double m00 = 0.0;
            double m01 = 0.0;
            double m11 = 0.0;
            double rhs0 = 0.0;
            double rhs1 = 0.0;

            for (int i = 0; i < n; i++)
            {
                double b = obs[i].BearingRad;
                double sigma = obs[i].BearingStdDevRad > 0.005 ? obs[i].BearingStdDevRad : 0.005;
                double w = 1.0 / (sigma * sigma);

                // Line-of-bearing unit normal to (sin b, cos b): n = (cos b, -sin b)
                double nx = Math.Cos(b);
                double nz = -Math.Sin(b);
                double c = nx * obs[i].RxX + nz * obs[i].RxZ;

                m00 += w * nx * nx;
                m01 += w * nx * nz;
                m11 += w * nz * nz;
                rhs0 += w * nx * c;
                rhs1 += w * nz * c;
            }

            double det = m00 * m11 - m01 * m01;
            if (det <= 1e-12)
                return empty;

            double fixX = (m11 * rhs0 - m01 * rhs1) / det;
            double fixZ = (m00 * rhs1 - m01 * rhs0) / det;
            if (double.IsNaN(fixX) || double.IsNaN(fixZ) || double.IsInfinity(fixX) || double.IsInfinity(fixZ))
                return empty;

            int forwardCount = 0;
            for (int i = 0; i < n; i++)
            {
                double dx = fixX - obs[i].RxX;
                double dz = fixZ - obs[i].RxZ;
                double dirX = Math.Sin(obs[i].BearingRad);
                double dirZ = Math.Cos(obs[i].BearingRad);
                if (dx * dirX + dz * dirZ > 0.0)
                    forwardCount++;
            }

            // A tie includes the two-bearing case with one intersection behind its receiver.
            if (forwardCount * 2 <= n)
                return empty;

            double anchorDx = fixX - anchorX;
            double anchorDz = fixZ - anchorZ;
            double anchorDistM = Math.Sqrt(anchorDx * anchorDx + anchorDz * anchorDz);
            if (anchorDistM > 555600.0) // 300 nmi sanity bound
                return empty;

            // Range-weighted Fisher Information Matrix for 2D positional covariance
            double f00 = 0.0;
            double f01 = 0.0;
            double f11 = 0.0;
            for (int i = 0; i < n; i++)
            {
                double dx = fixX - obs[i].RxX;
                double dz = fixZ - obs[i].RxZ;
                double r = Math.Sqrt(dx * dx + dz * dz);
                if (r < 1000.0) r = 1000.0;

                double sigma = obs[i].BearingStdDevRad > 0.005 ? obs[i].BearingStdDevRad : 0.005;
                double crossStdM = r * sigma;
                double fisherW = 1.0 / (crossStdM * crossStdM);

                double nx = Math.Cos(obs[i].BearingRad);
                double nz = -Math.Sin(obs[i].BearingRad);
                f00 += fisherW * nx * nx;
                f01 += fisherW * nx * nz;
                f11 += fisherW * nz * nz;
            }

            double fDet = f00 * f11 - f01 * f01;
            if (fDet <= 1e-24)
                return empty;

            // Covariance = F^-1
            double cov00 = f11 / fDet;
            double cov01 = -f01 / fDet;
            double cov11 = f00 / fDet;

            double trace = cov00 + cov11;
            double diff = cov00 - cov11;
            double disc = Math.Sqrt(Math.Max(0.0, diff * diff + 4.0 * cov01 * cov01));
            double lambdaMax = Math.Max(0.0, 0.5 * (trace + disc));
            double lambdaMin = Math.Max(0.0, 0.5 * (trace - disc));

            double majorStdDevM = Math.Sqrt(lambdaMax);
            double minorStdDevM = Math.Sqrt(lambdaMin);

            double sinCross = Math.Sin(maxCrossRad);
            if (sinCross < 0.05) sinCross = 0.05;
            double gdop = (1.0 / sinCross) / Math.Sqrt(Math.Max(1, n - 1));
            if (gdop < 1.0) gdop = 1.0;
            if (gdop > 12.0) gdop = 12.0;

            float rangeErrM = (float)majorStdDevM;
            if (rangeErrM < 800f) rangeErrM = 800f;
            if (rangeErrM > 45000f) rangeErrM = 45000f;

            double effDist = anchorDistM > 1000.0 ? anchorDistM : 1000.0;
            float bearingErrDeg = (float)(Math.Atan2(minorStdDevM, effDist) * RadToDeg);
            if (bearingErrDeg < 1.5f) bearingErrDeg = 1.5f;
            if (bearingErrDeg > 12.0f) bearingErrDeg = 12.0f;

            return new TriangulationSolution
            {
                Valid = true,
                FixX = fixX,
                FixZ = fixZ,
                RangeErrorMeters = rangeErrM,
                BearingErrorDeg = bearingErrDeg,
                MaxCrossAngleDeg = maxCrossDeg,
                Gdop = (float)gdop,
                ReceiverCount = n
            };
        }
    }
}
