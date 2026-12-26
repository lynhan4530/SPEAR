using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Converts Sea Power [stable] additive dB jamming parameters (JammingDb) back to
    /// SPEAR's legacy normalized linear scales so existing EW tables and math remain intact.
    /// </summary>
    public static class EwDbCompat
    {
        public const float ImmuneDbThreshold = 999f;
        public const float DisabledEffectivenessDbThreshold = -200f;
        public const float MaxNonImmuneLegacyResistance = 0.998f;
        public const float MaxEffectivenessDb = 60f;

        /// <summary>
        /// Inverse of vanilla JammingDb.FromLegacyResistance(r) = (r &gt;= 1f) ? 1000f : -10f * log10(1f - r).
        /// Non-immune values clamp to 0.998f so high finite dB values never trigger the &gt;= 0.999f immunity sentinel.
        /// </summary>
        public static float JamResistanceDbToLegacy(float jamResistanceDb)
        {
            if (float.IsNaN(jamResistanceDb) || jamResistanceDb <= 0f)
                return 0f;

            if (jamResistanceDb >= ImmuneDbThreshold)
                return 1.0f;

            float linear = 1.0f - (float)Math.Pow(10.0, -jamResistanceDb / 10.0);
            if (linear > MaxNonImmuneLegacyResistance)
                return MaxNonImmuneLegacyResistance;
            return linear < 0f ? 0f : linear;
        }

        /// <summary>
        /// Inverse of vanilla JammingDb.FromLegacyEffectiveness(e) = (e &gt; 0f) ? 10f * log10(e) : -1000f.
        /// </summary>
        public static float JamEffectivenessDbToLegacy(float jamEffectivenessDb)
        {
            if (float.IsNaN(jamEffectivenessDb) || jamEffectivenessDb <= DisabledEffectivenessDbThreshold)
                return 0f;

            float clamped = jamEffectivenessDb > MaxEffectivenessDb ? MaxEffectivenessDb : jamEffectivenessDb;
            return (float)Math.Pow(10.0, clamped / 10.0);
        }
    }
}
