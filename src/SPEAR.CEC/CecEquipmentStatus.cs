namespace SPEAR.CEC
{
    // One observation per sensor slot. Do not deduplicate by profile or infer link health.
    internal struct CecEquipmentStatus
    {
        internal int On, Off, Inoperable, Destroyed, Unknown;
        internal int Known => On + Off + Inoperable + Destroyed;

        internal enum State { On, Off, Inoperable, Destroyed }

        internal static State Classify(bool on, bool inoperable, bool destroyed)
            => destroyed ? State.Destroyed : inoperable ? State.Inoperable : on ? State.On : State.Off;

        internal void Add(State state)
        {
            switch (state)
            {
                case State.Destroyed: Destroyed++; break;
                case State.Inoperable: Inoperable++; break;
                case State.On: On++; break;
                case State.Off: Off++; break;
            }
        }

        internal string Summary()
        {
            if (Known == 0) return "Sensor state unknown";
            string counts = $"{Known} sensor entries\n{On} on   |   {Off} off\n{Inoperable} inoperable   |   {Destroyed} destroyed";
            return Unknown == 0 ? counts : counts + $"\n{Unknown} unknown";
        }

        internal static string GameSummary(int? entries, int? tier)
        {
            string count = entries?.ToString() ?? "Unknown";
            string configured = !tier.HasValue ? "Unknown" : tier.Value < 0 ? "Fallback (no configured tier)" : tier.Value.ToString();
            return $"<b>Game configuration</b>  |  Records: {count}  |  Game tier: {configured}";
        }

        internal static string ActivityLabel(int? count, int active)
        {
            if (!count.HasValue) return "Unknown";
            if (count.Value == 0) return "N/A";
            return $"{active}/{count.Value} Active";
        }

        internal static string ReachLabel(float miles)
        {
            if (float.IsPositiveInfinity(miles)) return "Unlimited (Fallback assumption)";
            if (miles <= 0f) return "Unknown";
            return $"{miles:F1} nmi (Fallback estimate)";
        }
    }
}
