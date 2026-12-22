using System.Collections.Generic;
using SeaPower;

namespace DynamicEwMod.Data
{
    // Globals.Frequency already contains bit flags, not ordinal shift counts.
    internal static class EwBands
    {
        internal static uint Mask(Globals.Frequency frequency) => (uint)frequency;

        internal static uint Datalink(EwDatalinkFlags flags, DatalinkJamTier tier)
        {
            uint mask = 0u;
            if ((flags & (EwDatalinkFlags.Link11 | EwDatalinkFlags.RuNavalTactical | EwDatalinkFlags.Hn900)) != 0)
                mask |= EwBands.Mask(Globals.Frequency.UHF_Band) | EwBands.Mask(Globals.Frequency.L_Band);
            if ((flags & (EwDatalinkFlags.Link16 | EwDatalinkFlags.Jsidls | EwDatalinkFlags.Tks2Apd518)) != 0)
                mask |= EwBands.Mask(Globals.Frequency.L_Band);
            if ((flags & EwDatalinkFlags.RuFortTvm) != 0)
                mask |= EwBands.Mask(Globals.Frequency.X_Band) | EwBands.Mask(Globals.Frequency.C_Band);
            if ((flags & EwDatalinkFlags.Usg2Cec) != 0)
                mask |= EwBands.Mask(Globals.Frequency.C_Band);
            if ((flags & (EwDatalinkFlags.Ttnt | EwDatalinkFlags.Madl | EwDatalinkFlags.Ifdl)) != 0)
                mask |= EwBands.Mask(Globals.Frequency.Ku_Band) | EwBands.Mask(Globals.Frequency.X_Band);

            if (mask == 0u)
            {
                if (tier == DatalinkJamTier.Tier1_DirectionalLpi)
                    mask = EwBands.Mask(Globals.Frequency.C_Band);
                else if (tier == DatalinkJamTier.Tier2_FhssTactical)
                    mask = EwBands.Mask(Globals.Frequency.L_Band);
                else
                    mask = EwBands.Mask(Globals.Frequency.UHF_Band) | EwBands.Mask(Globals.Frequency.L_Band) | EwBands.Mask(Globals.Frequency.X_Band);
            }
            return mask;
        }

        internal static string Format(uint mask)
        {
            if (mask == 0u) return string.Empty;
            var list = new List<string>(9);
            if ((mask & EwBands.Mask(Globals.Frequency.VHF_Band)) != 0u) list.Add("VHF");
            if ((mask & EwBands.Mask(Globals.Frequency.UHF_Band)) != 0u) list.Add("UHF");
            if ((mask & EwBands.Mask(Globals.Frequency.L_Band)) != 0u) list.Add("L");
            if ((mask & EwBands.Mask(Globals.Frequency.S_Band)) != 0u) list.Add("S");
            if ((mask & EwBands.Mask(Globals.Frequency.C_Band)) != 0u) list.Add("C");
            if ((mask & EwBands.Mask(Globals.Frequency.X_Band)) != 0u) list.Add("X");
            if ((mask & EwBands.Mask(Globals.Frequency.Ku_Band)) != 0u) list.Add("Ku");
            if ((mask & EwBands.Mask(Globals.Frequency.K_Band)) != 0u) list.Add("K");
            if ((mask & EwBands.Mask(Globals.Frequency.Ka_Band)) != 0u) list.Add("Ka");
            return string.Join(", ", list);
        }
    }
}
