#nullable disable
using System;
using SeaPower;

namespace DynamicEwMod.State
{
    internal struct EwEvalSnapshot
    {
        internal SensorSystemRadar Radar;
        internal ObjectBase Target;
        internal bool IsSearchRadar;
        internal bool ExplicitIgnoreSelfScreening;
    }

    internal static class EwEvalContext
    {
        [ThreadStatic]
        internal static SensorSystemRadar CurrentRadar;

        [ThreadStatic]
        internal static ObjectBase CurrentTarget;

        [ThreadStatic]
        internal static bool IsSearchRadar;

        [ThreadStatic]
        internal static bool ExplicitIgnoreSelfScreening;

        internal static EwEvalSnapshot Push(
            SensorSystemRadar radar,
            ObjectBase target,
            bool isSearchRadar,
            bool explicitIgnoreSelfScreening)
        {
            var prev = new EwEvalSnapshot
            {
                Radar = CurrentRadar,
                Target = CurrentTarget,
                IsSearchRadar = IsSearchRadar,
                ExplicitIgnoreSelfScreening = ExplicitIgnoreSelfScreening
            };
            CurrentRadar = radar;
            CurrentTarget = target;
            IsSearchRadar = isSearchRadar;
            ExplicitIgnoreSelfScreening = explicitIgnoreSelfScreening;
            return prev;
        }

        internal static void Pop(in EwEvalSnapshot prev)
        {
            CurrentRadar = prev.Radar;
            CurrentTarget = prev.Target;
            IsSearchRadar = prev.IsSearchRadar;
            ExplicitIgnoreSelfScreening = prev.ExplicitIgnoreSelfScreening;
        }
    }
}
