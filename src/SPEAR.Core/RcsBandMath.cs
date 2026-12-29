using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Airframe radar-scattering shape class used for frequency-band RCS scaling.
    /// Differentiates tailed VLO fighters (which experience strong VHF/UHF tail-fin resonance)
    /// from tailless/flying-wing VLO platforms and 4.5-gen reduced-LO airframes.
    /// </summary>
    public enum StealthShapeClass
    {
        None = 0,
        ReducedLo = 1,
        TailedVlo = 2,
        TaillessVlo = 3
    }

    /// <summary>
    /// Pure, allocation-free radar frequency-band RCS scaling math for clean airframes.
    /// Applies only to the clean LO airframe; non-LO external stores and open weapon bays
    /// are excluded by the caller.
    /// </summary>
    public static class RcsBandMath
    {
        /// <summary>
        /// Threshold around 1.0 beyond which an incoming RCS ratio is treated as an
        /// intentional upstream band multiplier (e.g., Pacific 2027's BandRcsPatch).
        /// </summary>
        public const float UpstreamOverrideEpsilon = 0.02f;

        /// <summary>
        /// Fallback stealth tier for surface vessels not matched in vessel_rcs_profiles.csv:
        /// 0 = Conventional (default, incl. Medium 100 m^2 Cold War frigates like Alvand),
        /// 1 = ReducedLO (uncurated modern >=4,000 t ships authored at Medium/<=150 m^2),
        /// 2 = Stealth (uncurated VLO warships <=55 m^2 and >=1,000 t).
        /// </summary>
        public static int ClassifyFallbackVesselStealthTier(float vanillaMaxRcs, float vesselDisplacementTons)
        {
            if (float.IsNaN(vanillaMaxRcs) || float.IsInfinity(vanillaMaxRcs) ||
                float.IsNaN(vesselDisplacementTons) || float.IsInfinity(vesselDisplacementTons))
                return 0;

            if (vanillaMaxRcs <= 55f && vesselDisplacementTons >= 1000f)
                return 2;

            if (vanillaMaxRcs <= 150f && vesselDisplacementTons >= 4000f)
                return 1;

            return 0;
        }

        /// <summary>
        /// Returns the physics-informed clean-airframe RCS multiplier relative to X-band (1.0x).
        /// Values reflect moderate L-band RAM/edge degradation versus stronger VHF/UHF
        /// structural resonance on tailed VLO fighters; tailless/flying-wing VLO platforms
        /// avoid vertical-tail resonance and scale far more gently at low frequencies.
        /// </summary>
        public static float GetAirframeBandMultiplier(StealthShapeClass shape, RfBand band)
        {
            if (shape == StealthShapeClass.None)
                return 1.0f;

            switch (band)
            {
                case RfBand.C:
                    return shape switch
                    {
                        StealthShapeClass.TailedVlo => 1.25f,
                        StealthShapeClass.TaillessVlo => 1.10f,
                        StealthShapeClass.ReducedLo => 1.05f,
                        _ => 1.0f
                    };

                case RfBand.S:
                    return shape switch
                    {
                        StealthShapeClass.TailedVlo => 2.0f,
                        StealthShapeClass.TaillessVlo => 1.35f,
                        StealthShapeClass.ReducedLo => 1.15f,
                        _ => 1.0f
                    };

                case RfBand.L:
                    return shape switch
                    {
                        StealthShapeClass.TailedVlo => 4.5f,
                        StealthShapeClass.TaillessVlo => 2.2f,
                        StealthShapeClass.ReducedLo => 1.35f,
                        _ => 1.0f
                    };

                case RfBand.Uhf:
                    return shape switch
                    {
                        StealthShapeClass.TailedVlo => 12.0f,
                        StealthShapeClass.TaillessVlo => 4.0f,
                        StealthShapeClass.ReducedLo => 1.6f,
                        _ => 1.0f
                    };

                case RfBand.Vhf:
                    return shape switch
                    {
                        StealthShapeClass.TailedVlo => 25.0f,
                        StealthShapeClass.TaillessVlo => 6.5f,
                        StealthShapeClass.ReducedLo => 1.8f,
                        _ => 1.0f
                    };

                default:
                    // X, Ku, K, Ka, Unknown stay at baseline 1.0x
                    return 1.0f;
            }
        }

        /// <summary>
        /// Resolves the effective clean-airframe band factor while preventing double-multiplication
        /// when an upstream mod (such as Pacific 2027's BandRcsPatch) has already scaled the echo.
        /// </summary>
        public static float ResolveEffectiveBandFactor(
            float upstreamBandFactor,
            bool enableNativeBandScaling,
            StealthShapeClass shape,
            RfBand band,
            out bool usedUpstreamOverride,
            float[]? bandMultipliers = null)
        {
            float safeUpstream = IsFinitePositive(upstreamBandFactor) ? upstreamBandFactor : 1.0f;
            if (Math.Abs(safeUpstream - 1.0f) > UpstreamOverrideEpsilon)
            {
                usedUpstreamOverride = true;
                return safeUpstream;
            }

            usedUpstreamOverride = false;
            if (!enableNativeBandScaling)
                return safeUpstream;

            int index = (int)band;
            if (bandMultipliers != null && index > 0 && index < bandMultipliers.Length &&
                IsFinitePositive(bandMultipliers[index]))
                return bandMultipliers[index];

            if (shape == StealthShapeClass.None)
                return safeUpstream;

            return GetAirframeBandMultiplier(shape, band);
        }

        public static bool TryParseStealthShape(string value, out StealthShapeClass shape)
        {
            shape = StealthShapeClass.None;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            string token = value.Trim();
            if (token.Equals("None", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Conventional", StringComparison.OrdinalIgnoreCase))
            {
                shape = StealthShapeClass.None;
                return true;
            }

            if (token.Equals("ReducedLo", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Reduced-LO", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Reduced_LO", StringComparison.OrdinalIgnoreCase))
            {
                shape = StealthShapeClass.ReducedLo;
                return true;
            }

            if (token.Equals("TailedVlo", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Tailed-VLO", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Tailed_VLO", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Tailed", StringComparison.OrdinalIgnoreCase))
            {
                shape = StealthShapeClass.TailedVlo;
                return true;
            }

            if (token.Equals("TaillessVlo", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Tailless-VLO", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Tailless_VLO", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Tailless", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("FlyingWing", StringComparison.OrdinalIgnoreCase))
            {
                shape = StealthShapeClass.TaillessVlo;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Fallback inference for legacy 8-column aircraft CSVs that omit the StealthShape column.
        /// </summary>
        public static StealthShapeClass InferStealthShape(string pattern, bool isStealthAirframe, string notes)
        {
            if (isStealthAirframe)
            {
                if (!string.IsNullOrEmpty(notes) &&
                    (notes.IndexOf("tailless", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     notes.IndexOf("flying-wing", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     notes.IndexOf("flying wing", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return StealthShapeClass.TaillessVlo;
                }

                if (!string.IsNullOrEmpty(pattern))
                {
                    string key = pattern.Trim().ToLowerInvariant();
                    if (key == "b-2" || key == "b-21" || key == "j-50" || key == "j36")
                        return StealthShapeClass.TaillessVlo;
                }

                return StealthShapeClass.TailedVlo;
            }

            if (!string.IsNullOrEmpty(notes) &&
                (notes.IndexOf("reduced-rcs", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 notes.IndexOf("have glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 ContainsWholeWord(notes, "ram")))
            {
                return StealthShapeClass.ReducedLo;
            }

            return StealthShapeClass.None;
        }

        private static bool ContainsWholeWord(string text, string word)
        {
            int start = 0;
            while (start < text.Length)
            {
                int idx = text.IndexOf(word, start, StringComparison.OrdinalIgnoreCase);
                if (idx < 0)
                    return false;

                bool leftBoundary = idx == 0 || !char.IsLetterOrDigit(text[idx - 1]);
                int end = idx + word.Length;
                bool rightBoundary = end >= text.Length || !char.IsLetterOrDigit(text[end]);
                if (leftBoundary && rightBoundary)
                    return true;

                start = end;
            }
            return false;
        }

        public static string FormatBandLabel(RfBand band)
        {
            switch (band)
            {
                case RfBand.Vhf: return "VHF-Band";
                case RfBand.Uhf: return "UHF-Band";
                case RfBand.L: return "L-Band";
                case RfBand.S: return "S-Band";
                case RfBand.C: return "C-Band";
                case RfBand.X: return "X-Band";
                case RfBand.Ku: return "Ku-Band";
                case RfBand.K: return "K-Band";
                case RfBand.Ka: return "Ka-Band";
                default: return "Unknown";
            }
        }

        private static bool IsFinitePositive(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
