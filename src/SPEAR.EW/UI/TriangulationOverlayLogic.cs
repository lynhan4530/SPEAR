#nullable disable
using System;

namespace DynamicEwMod.UI
{
    internal enum TriangulationSourceKind : byte
    {
        RadarEsm = 0,
        Jammer = 1,
        DatalinkRelay = 2
    }

    internal enum TriangulationRelation : byte
    {
        Unknown = 0,
        Hostile = 1,
        Neutral = 2,
        Friendly = 3
    }

    internal enum TriangulationScope : byte
    {
        Ship = 0,
        Group = 1,
        Fleet = 2
    }

    internal enum TriangulationDisplayMode : byte
    {
        Hidden = 0,
        TicksAndCep = 1,
        Expanded = 2
    }

    internal struct TriangulationFilterInput
    {
        internal bool FixLayerEnabled;
        internal bool HideNeutralOrFriendly;
        internal bool HideRadarTracked;
        internal TriangulationScope Scope;
        internal TriangulationSourceKind SourceKind;
        internal TriangulationRelation Relation;
        internal bool HasActiveRadarTrack;
        internal bool HasSelectedFriendly;
        internal bool HasSelectedContact;
        internal bool IsSelectedContact;
        internal bool LinkedToSelectedFriendlyScope;
    }

    /// <summary>
    /// Pure, allocation-free filtering, sizing, and geometry helpers for the EW triangulation map overlay.
    /// Zero Unity/SeaPower dependencies so all rules are covered directly by offline tests.
    /// </summary>
    internal static class TriangulationOverlayLogic
    {
        internal const float MetersPerDegreeLat = 111120.0f;
        internal const float MetersPerNm = 1852.0f;
        internal const float DefaultMinCepDisplayNm = 0.35f;
        internal const float DefaultMaxCepDisplayNm = 18.0f;
        private const double DegToRad = Math.PI / 180.0;

        /// <summary>
        /// Evaluates how a triangulated fix should render on the tactical display (Option A):
        /// - Idle map shows only high-value fixes (jammers, bearing-only ESM, datalink relays) as CEP + short ticks.
        /// - Clicking a friendly unit expands its Ship/Group/Fleet cross-fix chords.
        /// - Clicking any contact always expands all receivers triangulating it (even neutral/radar-tracked).
        /// </summary>
        internal static TriangulationDisplayMode EvaluateDisplayMode(in TriangulationFilterInput input)
        {
            if (!input.FixLayerEnabled)
                return TriangulationDisplayMode.Hidden;

            if (input.IsSelectedContact)
                return TriangulationDisplayMode.Expanded;

            if (input.HideNeutralOrFriendly &&
                (input.Relation == TriangulationRelation.Neutral || input.Relation == TriangulationRelation.Friendly))
                return TriangulationDisplayMode.Hidden;

            if (input.HideRadarTracked && input.HasActiveRadarTrack && input.SourceKind != TriangulationSourceKind.Jammer)
                return TriangulationDisplayMode.Hidden;

            if (input.HasSelectedFriendly)
            {
                if (input.Scope == TriangulationScope.Fleet)
                    return input.LinkedToSelectedFriendlyScope
                        ? TriangulationDisplayMode.Expanded
                        : TriangulationDisplayMode.TicksAndCep;

                return input.LinkedToSelectedFriendlyScope
                    ? TriangulationDisplayMode.Expanded
                    : TriangulationDisplayMode.Hidden;
            }

            // Whether another contact is selected or nothing is selected, keep unselected
            // high-value fixes quiet as outer CEP + short bearing ticks.
            return TriangulationDisplayMode.TicksAndCep;
        }

        internal static bool ShouldExpandChordForReceiver(in TriangulationFilterInput input, bool receiverInSelectedScope)
        {
            if (input.IsSelectedContact)
                return true;

            if (input.HasSelectedFriendly && input.Scope != TriangulationScope.Fleet)
                return receiverInSelectedScope;

            return true;
        }

        internal static float ClampCepDisplayRadiusDeg(
            float rangeErrorNm,
            float minClearanceDeg,
            float minDisplayNm = DefaultMinCepDisplayNm,
            float maxDisplayNm = DefaultMaxCepDisplayNm)
        {
            float safeMinNm = float.IsFinite(minDisplayNm) && minDisplayNm > 0f ? minDisplayNm : DefaultMinCepDisplayNm;
            float safeMaxNm = float.IsFinite(maxDisplayNm) && maxDisplayNm >= safeMinNm ? maxDisplayNm : DefaultMaxCepDisplayNm;
            float safeErrNm = float.IsFinite(rangeErrorNm) && rangeErrorNm > 0f ? rangeErrorNm : safeMinNm;
            float clampedNm = safeErrNm < safeMinNm ? safeMinNm : (safeErrNm > safeMaxNm ? safeMaxNm : safeErrNm);
            float radiusDeg = clampedNm * (MetersPerNm / MetersPerDegreeLat);
            float safeClear = float.IsFinite(minClearanceDeg) && minClearanceDeg > 0f ? minClearanceDeg : 0f;
            return radiusDeg < safeClear ? safeClear : radiusDeg;
        }

        /// <summary>
        /// Computes a short tick segment oriented visually from the fix toward a receiver,
        /// accounting for cosine-latitude scaling so ticks stay true at high latitudes.
        /// </summary>
        internal static bool ComputeBearingTick(
            double fixLatDeg,
            double fixLonDeg,
            double rxLatDeg,
            double rxLonDeg,
            double startOffsetDeg,
            double tickLengthDeg,
            out double lat0,
            out double lon0,
            out double lat1,
            out double lon1)
        {
            lat0 = lon0 = lat1 = lon1 = 0.0;
            if (!IsFinite(fixLatDeg) || !IsFinite(fixLonDeg) || !IsFinite(rxLatDeg) || !IsFinite(rxLonDeg) ||
                !IsFinite(startOffsetDeg) || !IsFinite(tickLengthDeg) || tickLengthDeg <= 0.0)
                return false;

            double cosLat = Math.Cos(fixLatDeg * DegToRad);
            if (cosLat < 0.15) cosLat = 0.15;

            double dLon = WrapDeltaLon(rxLonDeg - fixLonDeg) * cosLat;
            double dLat = rxLatDeg - fixLatDeg;
            double dist = Math.Sqrt(dLon * dLon + dLat * dLat);
            if (dist < 1e-6)
                return false;

            double ux = dLon / dist;
            double uy = dLat / dist;

            double r0 = Math.Max(0.0, startOffsetDeg);
            double r1 = r0 + tickLengthDeg;
            // Don't overshoot past the receiver itself.
            if (r0 >= dist * 0.92)
                return false;
            if (r1 > dist * 0.92)
                r1 = dist * 0.92;
            if (r1 - r0 <= 1e-6)
                return false;

            lat0 = fixLatDeg + uy * r0;
            lon0 = fixLonDeg + (ux * r0) / cosLat;
            lat1 = fixLatDeg + uy * r1;
            lon1 = fixLonDeg + (ux * r1) / cosLat;
            return true;
        }

        /// <summary>
        /// Computes a subtle outer corner bracket (3 vertices forming an L) around a fix center
        /// with cosine-latitude scaling so brackets remain visually square at all latitudes.
        /// </summary>
        internal static bool ComputeCornerBracket(
            double centerLatDeg,
            double centerLonDeg,
            double halfSizeDeg,
            double armDeg,
            int cornerIndex,
            out double lat0,
            out double lon0,
            out double lat1,
            out double lon1,
            out double lat2,
            out double lon2)
        {
            lat0 = lon0 = lat1 = lon1 = lat2 = lon2 = 0.0;
            if (!IsFinite(centerLatDeg) || !IsFinite(centerLonDeg) || !IsFinite(halfSizeDeg) || !IsFinite(armDeg) ||
                halfSizeDeg <= 0.0 || armDeg <= 0.0)
                return false;

            double cosLat = Math.Cos(centerLatDeg * DegToRad);
            if (cosLat < 0.15) cosLat = 0.15;

            double sx = (cornerIndex == 1 || cornerIndex == 3) ? 1.0 : -1.0;
            double sy = (cornerIndex == 0 || cornerIndex == 1) ? 1.0 : -1.0;
            double arm = armDeg > halfSizeDeg ? halfSizeDeg : armDeg;

            double cornerLat = centerLatDeg + sy * halfSizeDeg;
            double cornerLon = centerLonDeg + (sx * halfSizeDeg) / cosLat;

            lat0 = centerLatDeg + sy * (halfSizeDeg - arm);
            lon0 = cornerLon;
            lat1 = cornerLat;
            lon1 = cornerLon;
            lat2 = cornerLat;
            lon2 = centerLonDeg + (sx * (halfSizeDeg - arm)) / cosLat;
            return true;
        }

        private static double WrapDeltaLon(double dLon)
        {
            while (dLon > 180.0) dLon -= 360.0;
            while (dLon < -180.0) dLon += 360.0;
            return dLon;
        }

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
