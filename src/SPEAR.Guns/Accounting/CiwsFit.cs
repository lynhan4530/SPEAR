namespace SPEAR.Guns
{
    internal static class CiwsFit
    {
        internal static bool Matches(string hull, string section, string system, string ammo, string? magazine,
            int rpm, int capacity, int ranging, int volley, float speed)
        {
            bool phalanx = (section == "WeaponSystem9" || section == "WeaponSystem10") &&
                ammo == "usn_cal_20mm_apds" && magazine == "WeaponMagazineCIWS" && ranging == 0 && speed == 1113;
            bool sharedSections = section == "WeaponSystem10" || section == "WeaponSystem11" || section == "WeaponSystem12";
            bool gatling = system == "AK630" && ammo == "wp_cal_30mm" && rpm == 5000 && capacity == 2000 &&
                ranging == 40 && volley == 400 && speed == 900;
            switch (hull)
            {
                case "usn_cg_ticonderoga":
                    return phalanx && system == "MK15" && rpm == 3000 && capacity == 989 && volley == 250;
                case "usn_cg_bunker_hill":
                    return phalanx && system == "MK15_Blk1" && rpm == 4500 && capacity == 1550 && volley == 375;
                case "wp_bpk_udaloy":
                    return gatling && magazine == null && (sharedSections || section == "WeaponSystem13");
                case "wp_bpk_kara":
                    return gatling && magazine == "WeaponMagazineCIWS" && (section == "WeaponSystem14" ||
                        section == "WeaponSystem15" || section == "WeaponSystem16" || section == "WeaponSystem17");
                case "wp_bpk_kanin":
                    return system == "AK230" && magazine == null && (sharedSections || section == "WeaponSystem9") &&
                        ammo == "wp_cal_30mm_ak230" && rpm == 2000 && capacity == 1000 && ranging == 0 &&
                        volley == 100 && speed == 1050;
                case "rn_ddg_bristol":
                    return system == "Oerlikon_20mm" && magazine == "WeaponMagazine20mm" &&
                        (section == "WeaponSystem4" || section == "WeaponSystem5") && ammo == "usn_cal_20mm" &&
                        rpm == 250 && capacity == 60 && ranging == 0 && volley == 0 && speed == 1112;
                default:
                    return false;
            }
        }

        internal static bool CorrectSpeed(bool onboard, float currentSpeed, float ammoSpeed) =>
            onboard && ammoSpeed > 0 && !float.IsInfinity(ammoSpeed) && currentSpeed != ammoSpeed;

        internal static bool Available(bool offline, bool inoperable, bool diving, bool empty, bool reloading, int loaded)
            => !offline && !inoperable && !diving && !empty && !reloading && loaded > 0;

        internal static bool CoolingDue(bool active, bool firing, double stoppedSeconds)
            => active && !firing && stoppedSeconds > 0.5;

        internal static bool CanArrive(object? burst, object? current, object? engagement)
            => burst != null && (current == null || ReferenceEquals(burst, current)) &&
                (engagement == null || ReferenceEquals(burst, engagement));
    }
}
