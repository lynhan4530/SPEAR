using System;
using System.Globalization;

namespace SPEAR.Core
{
    /// <summary>
    /// Canonical geometry, brand colors, software supersampled rasterizer, and native-card
    /// section-splitting helpers for the SPEAR monogram (derived from
    /// <c>workshop/branding/spear_monogram_512.svg</c>, stripped of background box and corner ticks).
    /// Zero Unity/Noesis dependencies so every asset invariant is offline-testable.
    /// </summary>
    public static class SpearBrandMark
    {
        public const float ViewBoxSize = 16f;

        // Brand red (#BA2619) and pure white dart (#FFFFFF)
        public const byte BrandRedR = 186;
        public const byte BrandRedG = 38;
        public const byte BrandRedB = 25;

        public const byte DartWhiteR = 255;
        public const byte DartWhiteG = 255;
        public const byte DartWhiteB = 255;

        // Exact normalized vertices in 0..16 square viewbox (symmetric about x = 8.0).
        // Derived from SVG group scale with aspect ratio preserved (14/110 = 0.12727273).
        public static readonly float[] OuterChevronX = { 8.00f, 13.73f, 10.55f, 8.00f, 5.45f, 2.27f };
        public static readonly float[] OuterChevronY = { 1.00f, 15.00f, 15.00f, 8.00f, 15.00f, 15.00f };

        public static readonly float[] InnerDartX = { 8.00f, 9.53f, 8.00f, 6.47f };
        public static readonly float[] InnerDartY = { 10.29f, 14.49f, 13.35f, 14.49f };

        public const string OuterChevronPathData =
            "M8,1 L13.73,15 L10.55,15 L8,8 L5.45,15 L2.27,15 Z";

        public const string InnerDartPathData =
            "M8,10.29 L9.53,14.49 L8,13.35 L6.47,14.49 Z";

        public const string CombinedMonoPathData =
            OuterChevronPathData + " " + InnerDartPathData;

        public const string SensorInfoDivider = "─────────────────────────";

        private static readonly string[] KnownSectionHeaders =
        {
            UnitReferenceFormat.WeaponBlockMarker,
            UnitReferenceFormat.HeaderArh,
            UnitReferenceFormat.HeaderSarh,
            UnitReferenceFormat.HeaderRadioCommand,
            UnitReferenceFormat.HeaderArm,
            UnitReferenceFormat.HeaderIr,
            UnitReferenceFormat.HeaderTv,
            UnitReferenceFormat.HeaderLaserSalh,
            UnitReferenceFormat.HeaderLaserBeamRider,
            UnitReferenceFormat.HeaderChaff,
            UnitReferenceFormat.HeaderRadarSearch,
            UnitReferenceFormat.HeaderRadarAwacs,
            UnitReferenceFormat.HeaderRadarFcr,
            UnitReferenceFormat.HeaderRadarIlluminator,
            UnitReferenceFormat.HeaderEcm,
            UnitReferenceFormat.HeaderEsm,
            UnitReferenceFormat.HeaderIrSensor,
            UnitReferenceFormat.HeaderLaserPod
        };

        /// <summary>
        /// Rasterizes the canonical SPEAR monogram into a bottom-up RGBA32 buffer (size * size * 4 bytes)
        /// ready for Unity <c>Texture2D.LoadRawTextureData</c>. Uses 4x4 stratified supersampling for
        /// crisp anti-aliased edges at small UI sizes (12-64 px).
        /// </summary>
        public static byte[] RasterizeRgba32(int size, bool colorVariant)
        {
            if (size <= 0)
                throw new ArgumentOutOfRangeException(nameof(size), "Icon size must be positive.");

            const int samplesPerAxis = 4;
            const float invSamples = 1f / (samplesPerAxis * samplesPerAxis);
            byte[] rgba = new byte[size * size * 4];
            float invSize = ViewBoxSize / size;

            for (int row = 0; row < size; row++)
            {
                // Unity Texture2D raw data is bottom-up, while our SVG viewBox Y increases downward.
                float yTopBase = (size - 1 - row) * invSize;
                for (int col = 0; col < size; col++)
                {
                    float xLeftBase = col * invSize;
                    float accumR = 0f;
                    float accumG = 0f;
                    float accumB = 0f;
                    float accumA = 0f;

                    for (int sy = 0; sy < samplesPerAxis; sy++)
                    {
                        float py = yTopBase + ((sy + 0.5f) / samplesPerAxis) * invSize;
                        for (int sx = 0; sx < samplesPerAxis; sx++)
                        {
                            float px = xLeftBase + ((sx + 0.5f) / samplesPerAxis) * invSize;
                            if (PointInPolygon(px, py, OuterChevronX, OuterChevronY))
                            {
                                if (colorVariant)
                                {
                                    accumR += BrandRedR;
                                    accumG += BrandRedG;
                                    accumB += BrandRedB;
                                }
                                else
                                {
                                    accumR += 255f;
                                    accumG += 255f;
                                    accumB += 255f;
                                }
                                accumA += 1f;
                            }
                            else if (PointInPolygon(px, py, InnerDartX, InnerDartY))
                            {
                                accumR += DartWhiteR;
                                accumG += DartWhiteG;
                                accumB += DartWhiteB;
                                accumA += 1f;
                            }
                        }
                    }

                    int idx = (row * size + col) * 4;
                    if (accumA <= 0f)
                    {
                        rgba[idx] = 0;
                        rgba[idx + 1] = 0;
                        rgba[idx + 2] = 0;
                        rgba[idx + 3] = 0;
                    }
                    else
                    {
                        // Straight (non-premultiplied) RGB for standard Unity alpha blending.
                        float invHit = 1f / accumA;
                        rgba[idx] = ClampToByte(accumR * invHit);
                        rgba[idx + 1] = ClampToByte(accumG * invHit);
                        rgba[idx + 2] = ClampToByte(accumB * invHit);
                        rgba[idx + 3] = ClampToByte(accumA * invSamples * 255f);
                    }
                }
            }

            return rgba;
        }

        public static bool ContainsKnownSectionHeader(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            if (text!.IndexOf(SensorInfoDivider, StringComparison.Ordinal) >= 0)
                return true;

            for (int i = 0; i < KnownSectionHeaders.Length; i++)
            {
                if (text.IndexOf(KnownSectionHeaders[i], StringComparison.Ordinal) >= 0)
                    return true;
            }

            return false;
        }

        public static bool IsKnownSectionHeaderLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return false;

            string trimmed = line!.Trim();
            for (int i = 0; i < KnownSectionHeaders.Length; i++)
            {
                if (string.Equals(trimmed, KnownSectionHeaders[i], StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Splits an annotated Sensor Info <c>InfoText</c> block at the SPEAR divider line.
        /// Returns <c>false</c> when no SPEAR block is present.
        /// </summary>
        public static bool TrySplitSensorInfoBlock(string? infoText, out string vanillaText, out string spearText)
        {
            vanillaText = infoText ?? string.Empty;
            spearText = string.Empty;
            if (string.IsNullOrEmpty(infoText))
                return false;

            int idx = infoText!.IndexOf(SensorInfoDivider, StringComparison.Ordinal);
            if (idx < 0)
                return false;

            vanillaText = infoText.Substring(0, idx).TrimEnd('\r', '\n', ' ');
            int after = idx + SensorInfoDivider.Length;
            while (after < infoText.Length && (infoText[after] == '\r' || infoText[after] == '\n'))
                after++;

            spearText = after < infoText.Length ? infoText.Substring(after).TrimEnd('\r', '\n') : string.Empty;
            return spearText.Length > 0;
        }

        /// <summary>
        /// Splits a Unit Reference description (which may contain plain newlines or XAML <c>&lt;LineBreak/&gt;</c>
        /// tokens) at the first recognized SPEAR section header.
        /// </summary>
        public static bool TrySplitSectionBlock(
            string? text,
            out string vanillaText,
            out string spearHeader,
            out string spearBody)
        {
            vanillaText = text ?? string.Empty;
            spearHeader = string.Empty;
            spearBody = string.Empty;
            if (string.IsNullOrEmpty(text))
                return false;

            int bestIdx = -1;
            string bestHeader = string.Empty;
            for (int i = 0; i < KnownSectionHeaders.Length; i++)
            {
                string candidate = KnownSectionHeaders[i];
                int idx = text!.IndexOf(candidate, StringComparison.Ordinal);
                if (idx >= 0 && (bestIdx < 0 || idx < bestIdx))
                {
                    bestIdx = idx;
                    bestHeader = candidate;
                }
            }

            if (bestIdx < 0)
                return false;

            string rawBefore = text!.Substring(0, bestIdx);
            rawBefore = TrimTrailingBreaks(rawBefore);
            vanillaText = rawBefore;
            spearHeader = bestHeader;

            string rawAfter = text.Substring(bestIdx + bestHeader.Length);
            spearBody = TrimLeadingBreaks(rawAfter);
            return true;
        }

        public static string StripSectionDashes(string header)
        {
            if (string.IsNullOrWhiteSpace(header))
                return string.Empty;

            return header.Trim().Trim('─', ' ', '\t');
        }

        private static string TrimTrailingBreaks(string value)
        {
            const string lineBreak = "<LineBreak/>";
            string s = value;
            bool changed = true;
            while (changed && s.Length > 0)
            {
                changed = false;
                string trimmed = s.TrimEnd('\r', '\n', ' ', '\t');
                if (trimmed.Length != s.Length)
                {
                    s = trimmed;
                    changed = true;
                }
                if (s.EndsWith(lineBreak, StringComparison.Ordinal))
                {
                    s = s.Substring(0, s.Length - lineBreak.Length);
                    changed = true;
                }
            }
            return s;
        }

        private static string TrimLeadingBreaks(string value)
        {
            const string lineBreak = "<LineBreak/>";
            string s = value;
            bool changed = true;
            while (changed && s.Length > 0)
            {
                changed = false;
                string trimmed = s.TrimStart('\r', '\n', ' ', '\t');
                if (trimmed.Length != s.Length)
                {
                    s = trimmed;
                    changed = true;
                }
                if (s.StartsWith(lineBreak, StringComparison.Ordinal))
                {
                    s = s.Substring(lineBreak.Length);
                    changed = true;
                }
            }
            return s;
        }

        private static bool PointInPolygon(float px, float py, float[] vx, float[] vy)
        {
            bool inside = false;
            int n = vx.Length;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float yi = vy[i];
                float yj = vy[j];
                if ((yi > py) != (yj > py))
                {
                    float intersectX = (vx[j] - vx[i]) * (py - yi) / (yj - yi) + vx[i];
                    if (px < intersectX)
                        inside = !inside;
                }
            }
            return inside;
        }

        private static byte ClampToByte(float v)
        {
            if (float.IsNaN(v) || v <= 0f)
                return 0;
            if (v >= 255f)
                return 255;
            return (byte)Math.Round(v, MidpointRounding.AwayFromZero);
        }

        public static string ToHexColor(byte r, byte g, byte b)
            => "#" + r.ToString("X2", CultureInfo.InvariantCulture)
                   + g.ToString("X2", CultureInfo.InvariantCulture)
                   + b.ToString("X2", CultureInfo.InvariantCulture);
    }
}
