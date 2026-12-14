using SPEAR.Core;
using SeaPower;

namespace SPEAR.Game
{
    /// <summary>
    /// Single runtime adapter reading Sea Power's native Crew and ReactionTime state into SPEAR.Core types.
    /// Zero allocations; safe defaults when a unit or its crew is absent.
    /// </summary>
    public static class CrewAdapter
    {
        public static CrewSkillTier MapSkill(ObjectBase.CrewSkill skill)
        {
            return skill switch
            {
                ObjectBase.CrewSkill.Green => CrewSkillTier.Green,
                ObjectBase.CrewSkill.Trained => CrewSkillTier.Trained,
                ObjectBase.CrewSkill.Seasoned => CrewSkillTier.Seasoned,
                ObjectBase.CrewSkill.Veterans => CrewSkillTier.Veterans,
                ObjectBase.CrewSkill.Ultra => CrewSkillTier.Ultra,
                _ => CrewSkillTier.Trained
            };
        }

        public static CrewSkillTier GetSkillTier(ObjectBase? unit)
        {
            return unit?._crew == null
                ? CrewSkillTier.Trained
                : MapSkill(unit._crew.OverallSkill);
        }

        public static int GetSkillTierIndex(ObjectBase? unit)
        {
            return (int)GetSkillTier(unit);
        }

        public static bool IsOodaEnabled(ObjectBase? unit)
        {
            return unit != null && ReactionTime.EnabledFor(unit);
        }

        public static CrewSnapshot Read(ObjectBase? unit)
        {
            if (unit == null)
                return CrewSnapshot.Default;

            return Read(unit._crew, ReactionTime.EnabledFor(unit));
        }

        public static CrewSnapshot Read(Crew? crew, bool oodaEnabled = false)
        {
            if (crew == null)
            {
                return new CrewSnapshot(
                    CrewSkillTier.Trained,
                    1f,
                    1f,
                    oodaEnabled,
                    hasCrewData: false);
            }

            return new CrewSnapshot(
                MapSkill(crew.OverallSkill),
                crew._esmIdentificationSpeed,
                crew._burntroughRangeReduction,
                oodaEnabled,
                hasCrewData: true);
        }
    }
}
