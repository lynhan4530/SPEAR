using System;
using SPEAR.Core;

namespace SPEAR.Game
{
    internal static class SeekerProfiles
    {
        internal static AntennaKind Resolve(string id)
        {
            // Initial gameplay profiles come from DynamicEW's audited in-game
            // catalog. Other active radar definitions have no inferred profile.
            if (string.Equals(id, "plaaf_pl-16_LQS", StringComparison.OrdinalIgnoreCase))
                return AntennaKind.ElectronicallySteered;

            if (string.Equals(id, "usn_aim-54a", StringComparison.OrdinalIgnoreCase))
                return AntennaKind.Mechanical;

            return AntennaKind.Unknown;
        }
    }
}
