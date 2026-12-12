#nullable disable
using System;
using System.Collections.Generic;

namespace DynamicIrMod.Thermal
{
    internal static class DircmEquipmentCatalog
    {
        private const string Daircm = "AN/AAQ-45 DAIRCM";
        private const string Laircm = "AN/AAQ-24 LAIRCM";

        // Key entries by the exact game unit ID. Equipment can differ by operator and variant.
        private static readonly Dictionary<string, string> _suiteByUnitId =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "usmc_ah-1z", Daircm },
                { "usmc_uh-1y", Daircm },
                { "usn_mh-60s", Daircm },
                { "usn_p-8a", Laircm },
                { "usn_p_8a", Laircm },
                { "usmc_mv-22b", Laircm },
                { "usmc_kc-130j", Laircm },
                { "usa_ah-64e", "CIRCM" },
                { "wp_su-57", "101KS-O" }
            };

        public static string GetSuiteName(string unitId)
        {
            return unitId != null && _suiteByUnitId.TryGetValue(unitId, out string suite) ? suite : null;
        }
    }
}
