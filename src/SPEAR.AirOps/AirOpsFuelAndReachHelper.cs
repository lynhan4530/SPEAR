#nullable disable
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps
{
    internal struct LoadoutReachProfile
    {
        public bool Valid;
        public bool IsHelicopter;
        public float OrganicCombatRadiusNm;
        public float OneWayOrganicReachNm;
        public float CruiseFuelKgPerNm;
        public float MaxStandoffWeaponNm;
        public float MaxStandoffWeaponSpeedKt;
        public float MaxStandoffMinLaunchAltFt;
        public float MaxStandoffMaxLaunchAltFt;
        public float MaxStandoffTypicalFiringAltFt;
        public int ArmCount;
        public float MaxArmRangeNm;
        public float MaxArmSpeedKt;
        public float MaxArmMinLaunchAltFt;
        public float MaxArmMaxLaunchAltFt;
        public float MaxArmTypicalFiringAltFt;
        public int AntiShipMissileCount;
        public bool HasDedicatedAntiShipMissile;
        public float MaxAntiShipMissileRangeNm;
        public float AntiShipMissileSpeedKt;
        public float AntiShipMinLaunchAltFt;
        public float AntiShipMaxLaunchAltFt;
        public float AntiShipTypicalFiringAltFt;
        public int LandAttackMissileCount;
        public bool HasDedicatedLandAttackMissile;
        public float MaxLandAttackMissileRangeNm;
        public float LandAttackMissileSpeedKt;
        public float LandAttackMinLaunchAltFt;
        public float LandAttackMaxLaunchAltFt;
        public float LandAttackTypicalFiringAltFt;
        public float MaxAamRangeNm;
        public bool HasBombs;
        public bool HasCluster;
        public bool HasRockets;
        public bool HasSragm;
        public bool HasAgm;
        public bool HasJammer;
        public bool IsAswOnly;
        public bool IsDeckLaunchSupported;
        public bool IsWeatherFeasible;
        public bool IsAmphibiousCapableStandoff;
        public bool CanReceiveRefuel;
        public AerialRefuelingEquipment ReceiverEquipment;
    }

    /// <summary>
    /// Bridges VehicleTypeOnBoard/Loadout metadata to native FuelPlanning.CombatRadiusKm
    /// (via LoadoutSummary), weapon standoff envelopes, and AerialRefuelingEquipment compatibility.
    /// </summary>
    internal static class AirOpsFuelAndReachHelper
    {
        private static readonly Dictionary<string, AmmunitionParameters> _ammoParamCache =
            new Dictionary<string, AmmunitionParameters>(64, System.StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<(string FileName, string Loadout, string Nation), float> _combatRadiusNmCache =
            new Dictionary<(string, string, string), float>(64);
        private static readonly Dictionary<(string FileName, string Loadout), bool> _offensiveJammerCache =
            new Dictionary<(string, string), bool>(64);

        internal static void ResetCache()
        {
            _ammoParamCache.Clear();
            _combatRadiusNmCache.Clear();
            _offensiveJammerCache.Clear();
        }

        /// <summary>
        /// Checks whether a deck Loadout carries an active Offensive or Universal ECM pod
        /// (cached per aircraft+loadout, zero hardcoded loadout-name strings).
        /// Excludes Defensive-only DECM pods (e.g. AircraftDECM_Med).
        /// </summary>
        internal static bool LoadoutHasOffensiveJammer(VehicleTypeOnBoard vtob, Loadout loadout)
        {
            if (vtob == null || loadout == null)
                return false;

            if (AirOpsCapAndAlertMath.IsEwLoadoutCapable(loadout._loadoutCapabilities._hasJammer))
                return true;

            string fileName = vtob._fileName ?? string.Empty;
            string loadoutName = loadout.Name ?? string.Empty;
            var key = (fileName, loadoutName);
            if (_offensiveJammerCache.TryGetValue(key, out bool cached))
                return cached;

            bool hasOffensive = false;
            try
            {
                IniHandler unitIni = loadout.OwnerIni ?? (!string.IsNullOrEmpty(fileName) ? Utils.GetSOP("aircraft", fileName)?._ini : null);
                if (unitIni != null)
                {
                    List<int> sensorsToRemove = !string.IsNullOrEmpty(loadoutName) && loadoutName != "None"
                        ? unitIni.readValue("WeaponSystems", loadoutName + "_SensorsToRemove", new List<int>(), performLogging: false)
                        : null;

                    int numSensors = unitIni.readValue("SensorSystems", "NumberOfSensorSystems", 0, performLogging: false);
                    for (int s = 1; s <= System.Math.Max(numSensors, 16); s++)
                    {
                        string section = "SensorSystem" + s;
                        string type = unitIni.readValue(section, "Type", string.Empty, performLogging: false);
                        if (!string.Equals(type, "ECM", System.StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (sensorsToRemove != null && sensorsToRemove.Contains(s))
                            continue;

                        string avail = unitIni.readValue(section, "AvailableLoadouts", string.Empty, performLogging: false);
                        if (!string.IsNullOrEmpty(avail) && !IsLoadoutListed(avail, loadoutName))
                            continue;

                        string sysName = unitIni.readValue(section, "SystemName", string.Empty, performLogging: false);
                        if (string.IsNullOrEmpty(sysName))
                            continue;

                        EcmRecord rec = SystemLibraries.Sensor<EcmRecord>(sysName);
                        if (rec != null && !string.IsNullOrEmpty(rec.Type) &&
                            (string.Equals(rec.Type, "offensive", System.StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(rec.Type, "universal", System.StringComparison.OrdinalIgnoreCase)))
                        {
                            hasOffensive = true;
                            break;
                        }
                    }
                }
            }
            catch
            {
                hasOffensive = false;
            }

            _offensiveJammerCache[key] = hasOffensive;
            return AirOpsCapAndAlertMath.IsEwLoadoutCapable(hasOffensive);
        }

        private static bool IsLoadoutListed(string csv, string loadoutName)
        {
            if (string.IsNullOrEmpty(csv) || string.IsNullOrEmpty(loadoutName))
                return false;

            int start = 0;
            while (start <= csv.Length)
            {
                int comma = csv.IndexOf(',', start);
                int end = comma >= 0 ? comma : csv.Length;
                string token = csv.Substring(start, end - start).Trim();
                if (string.Equals(token, loadoutName, System.StringComparison.OrdinalIgnoreCase))
                    return true;
                if (comma < 0)
                    break;
                start = comma + 1;
            }
            return false;
        }

        /// <summary>
        /// Counts available aircraft on an airbase carrying any loadout satisfying the SEAD
        /// (_hasARM) or EW (Offensive/Universal ECM) capability flag — never hardcoded loadout names.
        /// </summary>
        internal static int CountAvailableSupportCapabilityOnBase(
            ObjectBase airbase,
            bool isSead,
            bool allowLarge = true,
            bool allowSmall = true,
            bool allowVeryLarge = true)
        {
            FlightDeck deck = airbase?._obp?._flightDeck;
            if (airbase == null || airbase.IsDestroyed || deck?._vehiclesOnBoard == null)
                return 0;

            deck.UpdateLoadoutsAvailability();
            int total = 0;
            for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
            {
                VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                    vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                {
                    continue;
                }
                if ((vtob._isVeryLarge && !allowVeryLarge) || (vtob._isLarge && !allowLarge) || (!vtob._isLarge && !allowSmall))
                    continue;
                if (vtob._permittedUsages != null && vtob._permittedUsages.Count > 0 &&
                    (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None) ||
                     (!vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) &&
                      !vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.Airstrike))))
                {
                    continue;
                }

                int bestForVtob = 0;
                for (int l = 0; l < vtob.Loadouts.Count; l++)
                {
                    Loadout ld = vtob.Loadouts[l];
                    if (ld == null || ld.Available.Value < 1)
                        continue;

                    bool match = isSead
                        ? AirOpsCapAndAlertMath.IsSeadLoadoutCapable(ld._loadoutCapabilities._hasARM)
                        : LoadoutHasOffensiveJammer(vtob, ld);
                    if (!match)
                        continue;

                    int count = Mathf.Min(vtob.Numbers, ld.Available.Value);
                    if (count > bestForVtob)
                        bestForVtob = count;
                }
                total += bestForVtob;
            }
            return total;
        }

        /// <summary>
        /// Collects unique capability-matching loadout names across bases (sorted by ARM range
        /// descending for SEAD so AGM-88A SEADAdvanced beats AGM-45 SEAD).
        /// </summary>
        internal static void CollectSupportLoadoutNames(
            List<ObjectBase> bases,
            bool isSead,
            bool allowLarge,
            bool allowSmall,
            bool allowVeryLarge,
            List<string> outNames,
            List<float> scratchRanges)
        {
            outNames.Clear();
            scratchRanges.Clear();
            if (bases == null)
                return;

            for (int b = 0; b < bases.Count; b++)
            {
                ObjectBase ab = bases[b];
                FlightDeck deck = ab?._obp?._flightDeck;
                if (ab == null || ab.IsDestroyed || deck?._vehiclesOnBoard == null)
                    continue;

                deck.UpdateLoadoutsAvailability();
                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                    {
                        continue;
                    }
                    if ((vtob._isVeryLarge && !allowVeryLarge) || (vtob._isLarge && !allowLarge) || (!vtob._isLarge && !allowSmall))
                        continue;
                    if (vtob._permittedUsages != null && vtob._permittedUsages.Count > 0 &&
                        (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None) ||
                         (!vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) &&
                          !vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.Airstrike))))
                    {
                        continue;
                    }

                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1 || string.IsNullOrEmpty(ld.Name))
                            continue;

                        bool match = isSead
                            ? AirOpsCapAndAlertMath.IsSeadLoadoutCapable(ld._loadoutCapabilities._hasARM)
                            : LoadoutHasOffensiveJammer(vtob, ld);
                        if (!match)
                            continue;

                        float score = 0f;
                        if (isSead && ld.AmmunitionAmounts != null)
                        {
                            foreach (KeyValuePair<string, int> kv in ld.AmmunitionAmounts)
                            {
                                if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                                    continue;
                                AmmunitionParameters ap = GetCachedAmmoParams(kv.Key);
                                if (ap != null && ap._type == Ammunition.Type.Missile &&
                                    (ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                     ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                     ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming))
                                {
                                    float rng = ap._launchRangesInUnity.y * AirOpsReachMath.NmiPerUnity;
                                    if (rng > score)
                                        score = rng;
                                }
                            }
                        }
                        else if (!isSead)
                        {
                            // Strictly prefer dedicated EW loadouts (no ARMs) over dual-role SEAD/SEADLongRange
                            // loadouts so vanilla AssigningAircraft never fills Type.Jam with non-jammer aircraft
                            // that happen to share the same loadout name (e.g. wp_taifun SEAD vs wp_taifun_ew SEAD).
                            bool hasArm = ld._loadoutCapabilities._hasARM;
                            bool hasEwRole = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.EW);
                            score = (!hasArm ? 100f : 10f) + (hasEwRole ? 50f : 0f);
                        }

                        int existingIdx = -1;
                        for (int e = 0; e < outNames.Count; e++)
                        {
                            if (string.Equals(outNames[e], ld.Name, System.StringComparison.OrdinalIgnoreCase))
                            {
                                existingIdx = e;
                                break;
                            }
                        }

                        if (existingIdx >= 0)
                        {
                            if (score > scratchRanges[existingIdx])
                                scratchRanges[existingIdx] = score;
                        }
                        else
                        {
                            outNames.Add(ld.Name);
                            scratchRanges.Add(score);
                        }
                    }
                }
            }

            // Simple insertion sort descending by range score (tiny list, 0 B GC).
            for (int i = 1; i < outNames.Count; i++)
            {
                string nm = outNames[i];
                float sc = scratchRanges[i];
                int j = i - 1;
                while (j >= 0 && scratchRanges[j] < sc)
                {
                    outNames[j + 1] = outNames[j];
                    scratchRanges[j + 1] = scratchRanges[j];
                    j--;
                }
                outNames[j + 1] = nm;
                scratchRanges[j + 1] = sc;
            }
        }

        /// <summary>
        /// Computes cruise fuel required for <paramref name="distanceKm"/> using the aircraft's
        /// planned cruise altitude (not current climb/marshal altitude, which vanilla
        /// Aircraft.RefreshFuelRates() substitutes once airborne) reconciled with
        /// LoadoutSummary.GetCombatRadiusNmi().
        /// </summary>
        internal static float EstimateFuelForDistanceAtPlannedCruiseKg(Aircraft ac, float distanceKm)
        {
            if (ac == null || ac.Ap == null || float.IsNaN(distanceKm) || float.IsInfinity(distanceKm) || distanceKm <= 0f)
                return 0f;

            float peakAltUnity = ac.PeakEfficiencyAltitude();
            float cruiseAltM = peakAltUnity >= 0f
                ? peakAltUnity * SpearUnits.MetersPerUnity
                : ac.Ap._cruiseAltitudeFeet * 0.3048f;
            if (float.IsNaN(cruiseAltM) || float.IsInfinity(cruiseAltM) || cruiseAltM < 0f)
                cruiseAltM = Mathf.Max(0f, ac.Ap._cruiseAltitudeFeet * 0.3048f);

            float ceilUnity = ac.ReachableCeilingAltitude();
            if (ceilUnity > 0f && !float.IsNaN(ceilUnity) && !float.IsInfinity(ceilUnity))
            {
                float ceilM = ceilUnity * SpearUnits.MetersPerUnity;
                if (cruiseAltM > ceilM)
                    cruiseAltM = ceilM;
            }

            AircraftPerfData perf = ac.Ap.Perf;
            float cruiseKgPerKm = FuelPlanning.CruiseKgPerKm(ac.Ap, in perf, cruiseAltM, ac.Ap.Mass, ac.UsesThrottleSpeedSteps);

            float organicRadiusNm = GetCachedCombatRadiusNm(ac);
            float reconciledRate = AirOpsReachMath.ReconcileCruiseFuelKgPerKm(
                cruiseKgPerKm, ac.Ap._maxFuel, ac.ReserveFuelKg, organicRadiusNm);

            if (reconciledRate > 0f && !float.IsNaN(reconciledRate) && !float.IsInfinity(reconciledRate))
                return distanceKm * reconciledRate;

            return ac.FuelForDistanceAtCruise(distanceKm);
        }

        private static float GetCachedCombatRadiusNm(Aircraft ac)
        {
            if (ac?._obp == null)
                return 0f;

            string fileName = ac._obp._objectIniName ?? string.Empty;
            string loadout = ac._obp._loadoutVariant ?? string.Empty;
            string nation = ac._obp._nation ?? string.Empty;
            var key = (fileName, loadout, nation);
            if (_combatRadiusNmCache.TryGetValue(key, out float cached))
                return cached;

            string folder = !string.IsNullOrEmpty(ac._obp._objectIniFolder) ? ac._obp._objectIniFolder : "aircraft";
            IniHandler unitIni = !string.IsNullOrEmpty(fileName)
                ? Utils.GetSOP(folder, fileName)?._ini
                : null;

            float radiusNm = unitIni != null
                ? LoadoutSummary.GetCombatRadiusNmi(unitIni, loadout, nation, verticalLaunch: false, keepTanks: false)
                : 0f;
            if (float.IsNaN(radiusNm) || float.IsInfinity(radiusNm) || radiusNm < 0f)
                radiusNm = 0f;

            _combatRadiusNmCache[key] = radiusNm;
            return radiusNm;
        }

        /// <summary>
        /// Estimates fuel (kg) for a mixed high/low altitude profile, querying Sea Power's real
        /// FuelPlanning.FuelPerKm at low penetration altitude (never capped down to the high-alt
        /// combat radius rate) so penetrating/low-alt dashes trigger tanker or RTB aborts honestly.
        /// </summary>
        internal static float EstimateFuelForProfileDistanceKg(
            Aircraft ac,
            float highAltKm,
            float lowAltKm,
            float lowAltFt = AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt)
        {
            if (ac == null || ac.Ap == null)
                return 0f;

            float safeHighKm = AirOpsReachMath.SanitizePositive(highAltKm);
            float safeLowKm = AirOpsReachMath.SanitizePositive(lowAltKm);
            if (safeHighKm <= 0f && safeLowKm <= 0f)
                return 0f;

            float highFuelKg = safeHighKm > 0f ? EstimateFuelForDistanceAtPlannedCruiseKg(ac, safeHighKm) : 0f;
            if (safeLowKm <= 0f)
                return highFuelKg;

            float cruiseRatePerKm = safeHighKm > 0f
                ? (highFuelKg / safeHighKm)
                : (EstimateFuelForDistanceAtPlannedCruiseKg(ac, 1f));

            float clampedAltFt = (float.IsNaN(lowAltFt) || float.IsInfinity(lowAltFt) || lowAltFt < 50f)
                ? AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt
                : Mathf.Clamp(lowAltFt, 50f, 15000f);
            float lowAltM = clampedAltFt * 0.3048f;
            AircraftPerfData perf = ac.Ap.Perf;
            float lowSpeedMps = ac.UsesThrottleSpeedSteps
                ? FuelPlanning.StepSpeed(ac.Ap, in perf, 2, lowAltM, ac.Ap.Mass)
                : FuelPlanning.StepSpeedMps(ac.Ap, 2, lowAltM);
            float minSafeSpeed = 1.2f * AircraftPerformance.StallSpeed(in perf, lowAltM, ac.Ap.Mass);
            float lowKgPerKm = FuelPlanning.FuelPerKm(in perf, Mathf.Max(lowSpeedMps, minSafeSpeed), lowAltM, ac.Ap.Mass);

            return highFuelKg + AirOpsReachMath.EstimateProfileFuelKg(
                highAltKm: 0f,
                lowAltKm: safeLowKm,
                cruiseKgPerKm: cruiseRatePerKm,
                lowAltKgPerKm: lowKgPerKm,
                reserveFuelKg: 0f,
                lowAltBurnMultiplier: AirOpsReachMath.DefaultLowAltFuelBurnMultiplier);
        }

        /// <summary>
        /// Estimates the one-way low-altitude ingress leg (nmi) for ATO reach and tanker gating.
        /// True standoff cruise profiles (e.g., JSM/LRASM/Kh-22/SEAD) fly high and return 0.
        /// </summary>
        internal static float EstimateMissionLowAltLegNm(
            AirOpsStrikeKind strikeKind,
            float maxWeaponRangeNm,
            float minLaunchAltFt,
            float maxLaunchAltFt,
            float typicalFiringAltFt,
            float targetDistNm,
            float targetAreaSamNm,
            float cruiseAltFt = AirOpsFlightProfileMath.DefaultCruiseAltitudeFt)
        {
            float distNm = AirOpsReachMath.SanitizePositive(targetDistNm);
            float samNm = AirOpsReachMath.SanitizePositive(targetAreaSamNm);
            if (distNm <= 0f || samNm <= 0f)
                return 0f;

            AirOpsFlightProfileMode mode = AirOpsFlightProfileMath.ClassifyProfileMode(
                strikeKind, maxWeaponRangeNm, samNm, minLaunchAltFt, maxLaunchAltFt, typicalFiringAltFt);
            if (mode == AirOpsFlightProfileMode.StandoffHigh)
                return 0f;

            float releaseNm = strikeKind == AirOpsStrikeKind.Bomb
                ? System.Math.Min(maxWeaponRangeNm, 4f)
                : AirOpsThreatRoutingMath.ComputeStandoffReleaseDistanceNm(
                    maxWeaponRangeNm, samNm, isStandoffHighProfile: false, AirOpsThreatRoutingMath.DefaultThreatMarginNm);
            float descentLeadNm = AirOpsFlightProfileMath.ComputeDescentLeadNm(
                cruiseAltFt, AirOpsFlightProfileMath.DefaultLowPenetrationAltitudeFt);

            float maxLowReachNm = samNm + descentLeadNm;
            if (strikeKind == AirOpsStrikeKind.Missile &&
                maxWeaponRangeNm >= AirOpsFlightProfileMath.LongRangeStandoffMinRangeNm)
            {
                maxLowReachNm = System.Math.Min(maxLowReachNm, maxWeaponRangeNm + AirOpsFlightProfileMath.LongRangeCruiseHoldBufferNm);
            }

            float entryDistNm = System.Math.Min(distNm, maxLowReachNm);
            return System.Math.Max(0f, entryDistNm - System.Math.Max(0f, releaseNm));
        }

        internal static AmmunitionParameters GetCachedAmmoParams(string ammoKey)
        {
            if (string.IsNullOrEmpty(ammoKey))
                return null;
            if (_ammoParamCache.TryGetValue(ammoKey, out AmmunitionParameters cached))
                return cached;
            AmmunitionParameters loaded = null;
            try
            {
                loaded = new Ammunition(ammoKey, 0, null)?._ap;
            }
            catch
            {
                loaded = null;
            }
            _ammoParamCache[ammoKey] = loaded;
            return loaded;
        }

        /// <summary>
        /// Computes helicopter fuel required for <paramref name="distanceKm"/> using Helicopter._hp
        /// rotorcraft performance (never reading Aircraft.Ap).
        /// </summary>
        internal static float EstimateHeloFuelForDistanceKg(Helicopter h, float distanceKm)
        {
            if (h == null || h._hp == null || float.IsNaN(distanceKm) || float.IsInfinity(distanceKm) || distanceKm <= 0f)
                return 0f;

            float altM = h._isInFlight ? Mathf.Max(h.getHeightInMeters(), 0f) : 150f;
            float mass = h._hp.Mass;
            RotorcraftPerformance.BestSpeeds(in h._hp._rotorPerf, altM, mass, out _, out float bestRangeSpeed);
            if (bestRangeSpeed > 0f)
            {
                float kgPerKm = RotorcraftPerformance.FuelPerKm(in h._hp._rotorPerf, bestRangeSpeed, altM, mass);
                if (kgPerKm > 0f && !float.IsNaN(kgPerKm) && !float.IsInfinity(kgPerKm))
                    return distanceKm * kgPerKm;
            }

            float rangeKm = h.ActualRangeInKm.Value;
            float usable = Mathf.Max(h._hp._currentFuelMass - h._hp._rotorPerf.ReserveFuelKg, 0f);
            if (rangeKm > 1f && usable > 0f)
                return distanceKm * (usable / rangeKm);

            return 0f;
        }

        internal static bool TryEvaluateLoadoutProfile(
            ObjectBase airbase,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            out LoadoutReachProfile profile)
        {
            return TryEvaluateLoadoutProfile(
                airbase,
                vtob,
                loadout,
                allowHelicopter: false,
                isDark: SensorUtils.IsTooDarkForVisualOnlySensors(),
                targetTerrainAltM: 0f,
                out profile);
        }

        internal static bool TryEvaluateLoadoutProfile(
            ObjectBase airbase,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            bool allowHelicopter,
            bool isDark,
            float targetTerrainAltM,
            out LoadoutReachProfile profile)
        {
            profile = default;
            if (airbase == null || vtob == null || loadout == null)
                return false;

            bool isHelicopter = vtob._type == VehicleType.Helicopter;
            if (isHelicopter)
            {
                if (!allowHelicopter)
                    return false;
            }
            else if (vtob._objectType != ObjectBase.ObjectType.Aircraft)
            {
                return false;
            }

            string folder = isHelicopter ? "helicopters" : "aircraft";
            IniHandler unitIni = loadout.OwnerIni ?? Utils.GetSOP(folder, vtob._fileName)?._ini;
            if (unitIni == null)
                return false;

            FlightDeck deck = airbase._obp?._flightDeck;
            bool isDeckLaunchSupported = true;
            if (deck != null)
            {
                if (vtob._type == VehicleType.VTOL)
                {
                    isDeckLaunchSupported = deck.LaunchesRolling(vtob, loadout.Name) ||
                                            deck.LaunchesVertical(vtob, loadout.Name);
                }
                if (isDeckLaunchSupported && deck.DeckParking != null && vtob.Squadrons != null)
                {
                    bool anySqParked = false;
                    for (int s = 0; s < vtob.Squadrons.Count; s++)
                    {
                        Squadron sq = vtob.Squadrons[s];
                        if (sq != null && sq.Numbers >= 1 &&
                            deck.DeckParking.AvailableCount(vtob, sq, loadout.Name, authored: false) >= 1)
                        {
                            anySqParked = true;
                            break;
                        }
                    }
                    isDeckLaunchSupported = anySqParked;
                }
            }

            string nation = airbase._obp?._nation ?? string.Empty;
            bool verticalLaunch = isHelicopter ||
                                  (deck != null &&
                                   vtob._type == VehicleType.VTOL &&
                                   deck.LaunchesVertical(vtob, loadout.Name));

            float organicRadiusNm = LoadoutSummary.GetCombatRadiusNmi(unitIni, loadout.Name, nation, verticalLaunch, keepTanks: false);
            if (float.IsNaN(organicRadiusNm) || float.IsInfinity(organicRadiusNm) || organicRadiusNm <= 0f)
                return false;

            float cruiseKgPerNm = 0f;
            float oneWayNm = isHelicopter ? organicRadiusNm : organicRadiusNm * AirOpsReachMath.MaxSingleLegTankerMultiplier;
            if (!isHelicopter &&
                LoadoutSummary.TryGetAircraftFuelPlanningData(unitIni, loadout.Name, out LoadoutSummary.AircraftFuelPlanningData fuelData, nation, verticalLaunch))
            {
                if (fuelData.KgPerCruiseKm > 0f)
                {
                    float coef = fuelData.LoadoutCoefficient > 0f ? fuelData.LoadoutCoefficient : 1f;
                    cruiseKgPerNm = fuelData.KgPerCruiseKm * coef * AirOpsReachMath.NmiToKm;
                }
                if (fuelData.MaxRangeKm > 0f)
                {
                    float rangeNm = fuelData.MaxRangeKm * AirOpsReachMath.KmToNmi;
                    float usableOneWay = rangeNm * 0.85f;
                    if (usableOneWay > organicRadiusNm && usableOneWay < oneWayNm)
                        oneWayNm = usableOneWay;
                }
            }

            if (cruiseKgPerNm <= 0f)
            {
                float maxFuel = isHelicopter
                    ? unitIni.readValue("Physics", "MaxFuel", 0f)
                    : unitIni.readValue("Performance", "MaxFuel", 0f);
                if (maxFuel > 0f)
                    cruiseKgPerNm = (maxFuel * 0.40f) / organicRadiusNm;
            }

            int armCount = 0;
            float maxArmNm = 0f;
            float maxArmSpeedKt = 0f;
            float maxArmMinAltFt = 0f;
            float maxArmMaxAltFt = 0f;
            float maxArmTypicalAltFt = -1f;
            int asuwMissileCount = 0;
            bool hasDedicatedAntiShip = false;
            float maxAsuwNm = 0f;
            float asuwSpeedKt = 0f;
            float asuwMinAltFt = 0f;
            float asuwMaxAltFt = 0f;
            float asuwTypicalAltFt = -1f;
            int landMissileCount = 0;
            bool hasDedicatedLandAttack = false;
            float maxLandNm = 0f;
            float landSpeedKt = 0f;
            float landMinAltFt = 0f;
            float landMaxAltFt = 0f;
            float landTypicalAltFt = -1f;
            float maxAamNm = 0f;
            const float UnityYToFeet = 1f / 0.00453571f;

            if (loadout.AmmunitionAmounts != null)
            {
                foreach (KeyValuePair<string, int> kv in loadout.AmmunitionAmounts)
                {
                    if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                        continue;

                    AmmunitionParameters ap = GetCachedAmmoParams(kv.Key);
                    if (ap == null || ap._type != Ammunition.Type.Missile)
                        continue;

                    float rangeNm = ap._launchRangesInUnity.y * AirOpsReachMath.NmiPerUnity;
                    if (rangeNm <= 0f)
                        continue;

                    float avgSpeedKt = AirOpsThreatRoutingMath.EstimateWeaponAverageSpeedKt(
                        ap._maxVelocityInKnots, ap._terminalVelocityInKnots, fallbackSpeedKt: 550f);
                    float minAltFt = Mathf.Max(0f, ap._launchAltitudesInUnity.x * UnityYToFeet);
                    float maxAltFt = Mathf.Max(0f, ap._launchAltitudesInUnity.y * UnityYToFeet);
                    float typicalAltFt = ap._typicalFiringAlt;

                    bool isAam = ap._targetType == Ammunition.Target.AAW ||
                                 ap._secondaryTargetType == Ammunition.Target.AAW;
                    if (isAam && rangeNm > maxAamNm)
                        maxAamNm = rangeNm;

                    bool isArm = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                    if (isArm)
                    {
                        armCount += kv.Value;
                        if (rangeNm > maxArmNm)
                        {
                            maxArmNm = rangeNm;
                            maxArmSpeedKt = avgSpeedKt;
                            maxArmMinAltFt = minAltFt;
                            maxArmMaxAltFt = maxAltFt;
                            maxArmTypicalAltFt = typicalAltFt;
                        }
                        continue;
                    }

                    bool isAsuw = ap._targetType == Ammunition.Target.ASuW ||
                                  ap._secondaryTargetType == Ammunition.Target.ASuW;
                    bool isLandAttack = ap._landAttack != null && ap._landAttack.Count > 0 &&
                                        !(ap._landAttack.Count == 1 && ap._landAttack[0] == Ammunition.LandAttack.None);
                    if (isAsuw)
                    {
                        asuwMissileCount += kv.Value;
                        if (!isLandAttack)
                            hasDedicatedAntiShip = true;
                        if (rangeNm > maxAsuwNm)
                        {
                            maxAsuwNm = rangeNm;
                            asuwSpeedKt = avgSpeedKt;
                            asuwMinAltFt = minAltFt;
                            asuwMaxAltFt = maxAltFt;
                            asuwTypicalAltFt = typicalAltFt;
                        }
                    }

                    if (isLandAttack)
                    {
                        landMissileCount += kv.Value;
                        if (!isAsuw)
                            hasDedicatedLandAttack = true;
                        if (rangeNm > maxLandNm)
                        {
                            maxLandNm = rangeNm;
                            landSpeedKt = avgSpeedKt;
                            landMinAltFt = minAltFt;
                            landMaxAltFt = maxAltFt;
                            landTypicalAltFt = typicalAltFt;
                        }
                    }
                }
            }

            if (maxAsuwNm <= 0f && loadout._loadoutCapabilities.Range_ASuW > 0f)
                maxAsuwNm = loadout._loadoutCapabilities.Range_ASuW * AirOpsReachMath.NmiPerUnity;

            bool useAsuwAsMax = maxAsuwNm >= maxLandNm;
            float maxStandoffNm = useAsuwAsMax ? maxAsuwNm : maxLandNm;
            float maxStandoffSpeedKt = useAsuwAsMax ? asuwSpeedKt : landSpeedKt;
            float maxStandoffMinAltFt = useAsuwAsMax ? asuwMinAltFt : landMinAltFt;
            float maxStandoffMaxAltFt = useAsuwAsMax ? asuwMaxAltFt : landMaxAltFt;
            float maxStandoffTypicalAltFt = useAsuwAsMax ? asuwTypicalAltFt : landTypicalAltFt;

            ObjectBase.LoadoutCapabilities caps = loadout._loadoutCapabilities;
            bool hasBombs = caps._hasBombs;
            bool hasCluster = caps._hasCluster;
            bool hasRockets = caps._hasRockets;
            bool hasSragm = caps._hasSRAGM;
            bool hasAgm = caps.HasAGM;
            bool hasJammer = LoadoutHasOffensiveJammer(vtob, loadout);
            bool hasAnyStrikeOrArm = hasBombs || hasCluster || hasRockets || hasSragm || hasAgm ||
                                     asuwMissileCount > 0 || landMissileCount > 0 || armCount > 0;
            bool isAswOnly = !hasAnyStrikeOrArm;

            bool isWeatherFeasible = true;
            if (!isHelicopter && hasAnyStrikeOrArm)
                isWeatherFeasible = SPEAR.Ai.Patches.WeatherStrikePatch.IsLoadoutWeatherFeasible(vtob, loadout, isDark, targetTerrainAltM);

            AerialRefuelingEquipment receiverEq = isHelicopter ? null : AerialRefuelingEquipment.LoadFromIni(unitIni, loadout.Name);
            profile = new LoadoutReachProfile
            {
                Valid = true,
                IsHelicopter = isHelicopter,
                OrganicCombatRadiusNm = organicRadiusNm,
                OneWayOrganicReachNm = oneWayNm,
                CruiseFuelKgPerNm = cruiseKgPerNm,
                MaxStandoffWeaponNm = maxStandoffNm,
                MaxStandoffWeaponSpeedKt = maxStandoffSpeedKt,
                MaxStandoffMinLaunchAltFt = maxStandoffMinAltFt,
                MaxStandoffMaxLaunchAltFt = maxStandoffMaxAltFt,
                MaxStandoffTypicalFiringAltFt = maxStandoffTypicalAltFt,
                ArmCount = armCount,
                MaxArmRangeNm = maxArmNm,
                MaxArmSpeedKt = maxArmSpeedKt,
                MaxArmMinLaunchAltFt = maxArmMinAltFt,
                MaxArmMaxLaunchAltFt = maxArmMaxAltFt,
                MaxArmTypicalFiringAltFt = maxArmTypicalAltFt,
                AntiShipMissileCount = asuwMissileCount,
                HasDedicatedAntiShipMissile = hasDedicatedAntiShip,
                MaxAntiShipMissileRangeNm = maxAsuwNm,
                AntiShipMissileSpeedKt = asuwSpeedKt,
                AntiShipMinLaunchAltFt = asuwMinAltFt,
                AntiShipMaxLaunchAltFt = asuwMaxAltFt,
                AntiShipTypicalFiringAltFt = asuwTypicalAltFt,
                LandAttackMissileCount = landMissileCount,
                HasDedicatedLandAttackMissile = hasDedicatedLandAttack,
                MaxLandAttackMissileRangeNm = maxLandNm,
                LandAttackMissileSpeedKt = landSpeedKt,
                LandAttackMinLaunchAltFt = landMinAltFt,
                LandAttackMaxLaunchAltFt = landMaxAltFt,
                LandAttackTypicalFiringAltFt = landTypicalAltFt,
                MaxAamRangeNm = maxAamNm,
                HasBombs = hasBombs,
                HasCluster = hasCluster,
                HasRockets = hasRockets,
                HasSragm = hasSragm,
                HasAgm = hasAgm,
                HasJammer = hasJammer,
                IsAswOnly = isAswOnly,
                IsDeckLaunchSupported = isDeckLaunchSupported,
                IsWeatherFeasible = isWeatherFeasible,
                IsAmphibiousCapableStandoff = maxAsuwNm >= 30f || maxArmNm >= 30f,
                CanReceiveRefuel = receiverEq != null && receiverEq.CanReceive,
                ReceiverEquipment = receiverEq
            };
            return true;
        }

        internal static bool FindCompatibleTankerSupport(
            Taskforce taskforce,
            AerialRefuelingEquipment receiverEq,
            out bool airborneAvailable,
            out bool embarkedAvailable,
            out float usableOffloadKg,
            out ObjectBase embarkedAirbase,
            out VehicleTypeOnBoard embarkedVtob,
            out Loadout embarkedLoadout,
            out Squadron embarkedSquadron)
        {
            airborneAvailable = false;
            embarkedAvailable = false;
            usableOffloadKg = 0f;
            embarkedAirbase = null;
            embarkedVtob = null;
            embarkedLoadout = null;
            embarkedSquadron = null;

            if (taskforce == null || receiverEq == null || !receiverEq.CanReceive)
                return false;

            if (taskforce._taskforceAircraft != null)
            {
                for (int i = 0; i < taskforce._taskforceAircraft.Count; i++)
                {
                    if (!(taskforce._taskforceAircraft[i] is Aircraft tanker) || tanker.IsDestroyed || !tanker._isInFlight)
                        continue;

                    AerialRefuelingEquipment tankerEq = tanker._obp?._aerialRefuelingEquipment;
                    if (tankerEq == null || !tankerEq.CanTanker)
                        continue;

                    if (!AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                        continue;

                    SupplySystem supply = SupplySystem.FindAerialRefuelSystem(tanker);
                    if (supply == null)
                        continue;

                    float unclaimed = supply.Budget != null ? supply.Budget.UnclaimedKg : 0f;
                    if (unclaimed <= 0f)
                        continue;

                    airborneAvailable = true;
                    if (unclaimed > usableOffloadKg)
                        usableOffloadKg = unclaimed;
                }
            }

            // Check embarked compatible tankers on friendly operational carriers and land airbases.
            CheckTaskforceBaseListForTankers(
                taskforce._taskforceVessels, receiverEq, ref airborneAvailable, ref embarkedAvailable,
                ref usableOffloadKg, ref embarkedAirbase, ref embarkedVtob, ref embarkedLoadout, ref embarkedSquadron);
            CheckTaskforceBaseListForTankers(
                taskforce._taskforceLandUnits, receiverEq, ref airborneAvailable, ref embarkedAvailable,
                ref usableOffloadKg, ref embarkedAirbase, ref embarkedVtob, ref embarkedLoadout, ref embarkedSquadron);

            return airborneAvailable || embarkedAvailable;
        }

        private static void CheckTaskforceBaseListForTankers(
            List<ObjectBase> bases,
            AerialRefuelingEquipment receiverEq,
            ref bool airborneAvailable,
            ref bool embarkedAvailable,
            ref float usableOffloadKg,
            ref ObjectBase embarkedAirbase,
            ref VehicleTypeOnBoard embarkedVtob,
            ref Loadout embarkedLoadout,
            ref Squadron embarkedSquadron)
        {
            if (bases == null)
                return;

            for (int i = 0; i < bases.Count; i++)
            {
                ObjectBase ab = bases[i];
                if (ab == null || ab.IsDestroyed || ab._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = ab._obp._flightDeck;
                if (!AirOpsDeckGateService.Evaluate(deck).CanLaunchFixedWing)
                    continue;

                if (deck._vehiclesOnBoard == null)
                    continue;

                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                        continue;

                    Squadron sq = FindAvailableSquadron(vtob);
                    if (sq == null)
                        continue;

                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld == null || ld.Available.Value < 1)
                            continue;

                        AerialRefuelingCapability cap = AerialRefuelingCapability.ForAircraft(vtob._fileName, ld.Name);
                        if (!cap.CanTank)
                            continue;

                        AerialRefuelingEquipment tankerEq = cap.Equipment;
                        if (tankerEq == null || !tankerEq.CanTanker)
                            continue;

                        if (!AerialRefuelingEquipment.TryGetCompatibleSystem(tankerEq, receiverEq, out _))
                            continue;

                        embarkedAvailable = true;
                        float estOffload = cap.OffloadKg;
                        if (estOffload <= 0f)
                        {
                            IniHandler tankerIni = ld.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                            estOffload = tankerIni != null ? tankerIni.readValue("Performance", "MaxFuel", 0f) * 0.45f : 0f;
                        }
                        if (estOffload <= 0f)
                            estOffload = 6000f;
                        if (!airborneAvailable && estOffload > usableOffloadKg)
                            usableOffloadKg = estOffload;

                        if (embarkedVtob == null)
                        {
                            embarkedAirbase = ab;
                            embarkedVtob = vtob;
                            embarkedLoadout = ld;
                            embarkedSquadron = sq;
                        }
                    }
                }
            }
        }

        internal static Squadron FindAvailableSquadron(VehicleTypeOnBoard vtob)
        {
            if (vtob?.Squadrons == null)
                return null;
            for (int i = 0; i < vtob.Squadrons.Count; i++)
            {
                Squadron sq = vtob.Squadrons[i];
                if (sq != null && sq.Numbers >= 1 && sq.Callsigns != null && sq.Callsigns.Count > 0)
                    return sq;
            }
            return null;
        }

        internal static float GetFlightDeckTimingsMultiplier()
        {
            if (Singleton<OptionsManager>.Instance == null)
                return 1f;
            if (Globals._multipliers != null &&
                Globals._multipliers.TryGetValue(Singleton<OptionsManager>.Instance.FlightDeckTimingsMode, out float mult))
            {
                return AirOpsStrikePlanMath.SanitizeTimingsMultiplier(mult);
            }
            return 1f;
        }
    }
}
