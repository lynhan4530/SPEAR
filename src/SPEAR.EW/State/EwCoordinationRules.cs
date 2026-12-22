using DynamicEwMod.Data;

namespace DynamicEwMod.State
{
    internal sealed class ShotCallerUnitState
    {
        public int UnitId;
        internal float BandOrderTime = float.NegativeInfinity;
        public ShotCallerRole Role = ShotCallerRole.None;
        public JammerFocusBand AssignedBand = JammerFocusBand.Auto;
        public ShotCallerBacklobeStatus BacklobeStatus = ShotCallerBacklobeStatus.NotApplicable;
        public float EstimatedEmiPenaltyPct;
        public bool ManualTask;
        public bool EmconHold;
        public bool IsManualOverride => ManualTask || EmconHold;
        public int BandGroup;

        internal void ClearAssignment(string note)
        {
            Role = ShotCallerRole.None;
            AssignedBand = JammerFocusBand.Auto;
            BacklobeStatus = ShotCallerBacklobeStatus.NotApplicable;
            EstimatedEmiPenaltyPct = 0f;
            StatusNote = note;
            TargetName = string.Empty;
            BandOrderTime = float.NegativeInfinity;
            BandGroup = 0;
        }

        public bool IsManagedJamming;
        public string StatusNote = string.Empty;
        public string TargetName = string.Empty;
    }

    internal static class EwCoordinationRules
    {
        internal static bool InRange(float distanceSquared, float limit) =>
            limit > 0 && !float.IsInfinity(limit) && distanceSquared >= 0 && distanceSquared <= limit * limit;

        internal static bool HoldSecondary(double now, double issued) => now >= issued && now - issued < 2.5;

        internal static bool RecentOrder(float now, float issued) => now >= issued && now - issued <= 2.5f;

        internal static bool CanAssign(bool free, bool silent, bool manual, bool inRange) =>
            free && !silent && !manual && inRange;
    }
}
