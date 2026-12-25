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

        /// <summary>
        /// Returns true only when the aircraft has not dropped tanks, has no hardpoint
        /// fuel-tank store already covering the aircraft (prevents double-counting nodes
        /// like F-14A <c>Drop_Tanks</c> or F-4J <c>Tank_600</c>), is not a bare pylon
        /// submodel (e.g. <c>Fueltanks_Pylons</c>), and exists as an active, unhidden GameObject.
        /// </summary>
        public static bool ShouldCountSubmodelTankPart(
            bool fuelTanksDropped,
            string partName,
            bool hasDictionaryEntry,
            bool isObjectAlive,
            bool isActiveSelf,
            bool isHiddenByLoadout,
            bool hasHardpointFuelTank)
        {
            if (fuelTanksDropped || hasHardpointFuelTank || string.IsNullOrWhiteSpace(partName))
                return false;

            if (partName.IndexOf("pylon", StringComparison.OrdinalIgnoreCase) >= 0)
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
