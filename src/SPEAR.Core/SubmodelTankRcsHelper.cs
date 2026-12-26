using System;

namespace SPEAR.Core
{
    /// <summary>
    /// Pure helper for deciding whether an optional submodel tank entry in
    /// <c>AircraftParameters._shownTankParts</c> should contribute external drop-tank RCS.
    /// Keeps submodel tank lifecycle rules testable offline without Unity references.
    /// </summary>
    public static class SubmodelTankRcsHelper
    {
        // Matches built-in Drop Tank rule in RcsTables.SeedDefaultStoreRules().
        public const float DefaultNoseRcs = 0.35f;
        public const float DefaultBroadsideRcs = 1.25f;
        public const float DefaultPylonCavityFloor = 0.20f;

        private static readonly string[] NonDropTankTokens =
        {
            "pylon",
            "bay",
            "internal",
            "cargo",
            "turret",
            "barrel",
            "gun",
            "point",
            "hanging",
            "rack",
            "adapter",
            "door",
            "hatch",
            "probe",
            "hose",
            "boom",
            "tanker"
        };

        /// <summary>
        /// Returns true when <paramref name="partName"/> is blank or contains a token
        /// indicating it is not an external jettisonable drop tank (e.g., cargo armored tanks,
        /// internal bomb-bay tanks, pylons/brackets, racks/adapters, or tanker hardware).
        /// Zero-allocation lookup using <see cref="StringComparison.OrdinalIgnoreCase"/>.
        /// </summary>
        public static bool IsNonDropTankSubmodelName(string partName)
        {
            if (string.IsNullOrWhiteSpace(partName))
                return true;

            for (int i = 0; i < NonDropTankTokens.Length; i++)
            {
                if (partName.IndexOf(NonDropTankTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Returns true only when the aircraft has not dropped tanks, carries extra loadout fuel
        /// (<c>_maxFuel &gt; _defaultMaxFuel</c>, matching vanilla <c>UpdateEmptyDropTanks</c>),
        /// has no hardpoint fuel-tank store already covering the aircraft (prevents double-counting
        /// nodes like F-14A <c>Drop_Tanks</c> or F-4J <c>Tank_600</c>), is not a non-drop-tank
        /// submodel (e.g., <c>CargoTank*</c>, <c>Bay_tank</c>, <c>fule_tank_point</c>,
        /// <c>f18_fuletank_Hanging</c>, <c>Fueltanks_Pylons</c>), and exists as an active,
        /// unhidden GameObject.
        /// </summary>
        public static bool ShouldCountSubmodelTankPart(
            bool fuelTanksDropped,
            string partName,
            bool hasDictionaryEntry,
            bool isObjectAlive,
            bool isActiveSelf,
            bool isHiddenByLoadout,
            bool hasHardpointFuelTank,
            bool hasExtraLoadoutFuel)
        {
            if (fuelTanksDropped || hasHardpointFuelTank || !hasExtraLoadoutFuel)
                return false;

            if (IsNonDropTankSubmodelName(partName))
                return false;

            if (!hasDictionaryEntry || !isObjectAlive)
                return false;

            if (!isActiveSelf || isHiddenByLoadout)
                return false;

            return true;
        }

        /// <summary>
        /// Returns true when a fuel-tank drop or save-load restore hook should trigger
        /// an RCS profile recompute for the unit.
        /// </summary>
        public static bool ShouldRecomputeAfterDropTankEvent(bool isAirUnit, bool fuelTanksDropped)
        {
            return isAirUnit && fuelTanksDropped;
        }
    }
}
