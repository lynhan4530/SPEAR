namespace SPEAR.Core
{
    /// <summary>
    /// Normalized crew skill tiers matching Sea Power's ObjectBase.CrewSkill scale.
    /// </summary>
    public enum CrewSkillTier
    {
        Green = 0,
        Trained = 1,
        Seasoned = 2,
        Veterans = 3,
        Ultra = 4
    }

    /// <summary>
    /// Stack-only, allocation-free snapshot of a unit's native crew skill and modifiers.
    /// Reports OodaEnabled neutrally so each pillar decides whether to gate on native OODA settings.
    /// </summary>
    public readonly struct CrewSnapshot
    {
        public static CrewSnapshot Default { get; } =
            new CrewSnapshot(CrewSkillTier.Trained, 1f, 1f, oodaEnabled: false, hasCrewData: false);

        public CrewSkillTier Tier { get; }
        public float EsmIdSpeed { get; }
        public float BurnThroughRangeReduction { get; }
        public bool OodaEnabled { get; }
        public bool HasCrewData { get; }
        public int TierIndex => (int)Tier;

        public CrewSnapshot(
            CrewSkillTier tier,
            float esmIdSpeed,
            float burnThroughRangeReduction,
            bool oodaEnabled,
            bool hasCrewData = true)
        {
            Tier = CrewSkillMath.Clamp(tier);
            EsmIdSpeed = esmIdSpeed;
            BurnThroughRangeReduction = burnThroughRangeReduction;
            OodaEnabled = oodaEnabled;
            HasCrewData = hasCrewData;
        }
    }

    /// <summary>
    /// Pure, allocation-free crew tier normalization, interpolation, and deterministic variance helpers.
    /// </summary>
    public static class CrewSkillMath
    {
        public const int MinTierIndex = 0;
        public const int MaxTierIndex = 4;

        public static int ClampIndex(int tierIndex)
        {
            if (tierIndex < MinTierIndex) return MinTierIndex;
            if (tierIndex > MaxTierIndex) return MaxTierIndex;
            return tierIndex;
        }

        public static CrewSkillTier Clamp(int tierIndex)
        {
            return (CrewSkillTier)ClampIndex(tierIndex);
        }

        public static CrewSkillTier Clamp(CrewSkillTier tier)
        {
            return Clamp((int)tier);
        }

        public static string ToDisplayName(CrewSkillTier tier)
        {
            return Clamp(tier) switch
            {
                CrewSkillTier.Green => "Green",
                CrewSkillTier.Trained => "Trained",
                CrewSkillTier.Seasoned => "Seasoned",
                CrewSkillTier.Veterans => "Veterans",
                _ => "Ultra"
            };
        }

        public static float Normalized01(CrewSkillTier tier)
        {
            return (int)Clamp(tier) * 0.25f;
        }

        public static float Lerp(CrewSkillTier tier, float greenValue, float ultraValue)
        {
            return greenValue + (ultraValue - greenValue) * Normalized01(tier);
        }

        /// <summary>
        /// Deterministic hash in [0, 1] from unitSeed for intra-tier crew variance (maps 0 to 0).
        /// </summary>
        public static float UnitVariance01(int unitSeed)
        {
            unchecked
            {
                uint h = (uint)unitSeed;
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return (h & 0xFFFFu) / 65535.0f;
            }
        }

        /// <summary>
        /// Salted deterministic hash in [0, 1] for independent intra-tier crew rolls on the same unit.
        /// </summary>
        public static float UnitVariance01(int unitSeed, int salt)
        {
            return UnitVariance01(unitSeed ^ salt);
        }

        /// <summary>
        /// Deterministic hash in [0, 1] for repeated per-step crew cadence jitter.
        /// </summary>
        public static float StepVariance01(int unitSeed, int step)
        {
            unchecked
            {
                uint h = (uint)unitSeed * 2654435761u + (uint)step * 2246822519u;
                h = (h ^ (h >> 16)) * 3266489917u;
                return ((h ^ (h >> 16)) & 0xFFFFu) / 65535.0f;
            }
        }
    }
}
