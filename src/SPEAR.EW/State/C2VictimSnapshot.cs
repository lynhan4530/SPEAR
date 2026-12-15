#nullable disable
using System;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;

namespace DynamicEwMod.State
{
    internal readonly struct C2VictimSnapshot
    {
        internal readonly float C2Load, OrientMult;
        internal readonly C2DisruptionLevel Level, LocalLevel;
        internal readonly bool RelayRelievedIsolation;
        internal readonly string ReliefRelayName;
        internal bool NoRemoteOrient => Level >= C2DisruptionLevel.Heavy;
        internal bool NoDatalinkSource => !RelayRelievedIsolation && Level >= C2DisruptionLevel.Heavy;
        internal bool NoDeconflict => Level >= C2DisruptionLevel.Heavy;
        internal bool LocalPlotOnly => Level == C2DisruptionLevel.Severe;

        internal C2VictimSnapshot(float load, string relayName = null)
        {
            C2Load = DatalinkRelayMath.ComputeRelievedC2Snapshot(load, relayName != null, out bool relieved);
            RelayRelievedIsolation = relieved;
            ReliefRelayName = relieved ? relayName : null;
            Level = C2AttackMath.ClassifyDisruption(C2Load);
            LocalLevel = C2AttackMath.ClassifyDisruption(load);
            OrientMult = C2AttackMath.ComputeOrientDelayMultiplier(load);
        }
    }
}
