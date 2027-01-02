#nullable disable
using System;
using System.Collections.Generic;
using AircraftStates;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Enforces real-world weather and night strike discipline:
    /// - Filters day-only and optical-dependent loadouts in AssigningAircraft.FormLoadoutsList()
    ///   when overcast clouds or night prevent safe optical release and all-weather alternatives exist.
    /// - Cancels/holds strikes cleanly if ONLY optical loadouts exist and overcast ceiling leaves no
    ///   safe below-deck release floor (above MinLaunchAltitude + terrain/sea safety margin).
    /// - Clamps ingress and release altitudes below overcast cloud base for AI or Auto-profile runs
    ///   only (never overriding manual player altitude commands).
    /// </summary>
    [HarmonyPatch]
    internal static class WeatherStrikePatch
    {
        private const float FeetToMeters = 0.3048f;

        private struct CachedAmmoOpticalFacts
        {
            public bool Valid;
            public bool IsLaserHoming;
            public bool IsTvHoming;
            public bool HasDatalinkGuidance;
            public bool HasNightCapableSeeker;
            public float MinLaunchAltMeters;
        }

        private static readonly AccessTools.FieldRef<AssigningAircraft, AirStrike> RefAssigningAirStrike =
            AccessTools.FieldRefAccess<AssigningAircraft, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AssigningAircraft, List<ObjectBase>> RefExpectedTargets =
            AccessTools.FieldRefAccess<AssigningAircraft, List<ObjectBase>>("_expectedTargets");
        private static readonly AccessTools.FieldRef<AirStrikeStates.Transition, AirStrike> RefTransitionAirStrike =
            AccessTools.FieldRefAccess<AirStrikeStates.Transition, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<EngageSurfaceContact.HighLevelIngress, EngageSurfaceContact> RefHighIngressParent =
            AccessTools.FieldRefAccess<EngageSurfaceContact.HighLevelIngress, EngageSurfaceContact>("_parentState");
        private static readonly AccessTools.FieldRef<EngageSurfaceContact.MidLevelIngress, EngageSurfaceContact> RefMidIngressParent =
            AccessTools.FieldRefAccess<EngageSurfaceContact.MidLevelIngress, EngageSurfaceContact>("_parentState");

        private static readonly Dictionary<string, CachedAmmoOpticalFacts> _ammoFactsCache =
            new Dictionary<string, CachedAmmoOpticalFacts>(128, StringComparer.OrdinalIgnoreCase);

        private static readonly List<string> _scratchAllWeather = new List<string>(8);
        private static readonly List<string> _scratchFeasibleOptical = new List<string>(8);
        private static readonly List<string> _scratchBlocked = new List<string>(8);

        internal static void Reset()
        {
            _ammoFactsCache.Clear();
            _scratchAllWeather.Clear();
            _scratchFeasibleOptical.Clear();
            _scratchBlocked.Clear();
        }

        /// <summary>
        /// Direct capability-allocator seam reusing EvaluateVehicleLoadout() with zero
        /// duplicated optical classification logic.
        /// </summary>
        public static OpticalLoadoutWeatherStatus EvaluateLoadoutWeatherStatus(
            Loadout loadout,
            float targetTerrainAltM = 0f)
        {
            if (loadout == null)
                return OpticalLoadoutWeatherStatus.AllWeather;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            bool isPrecisionName = AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName(loadout.Name);
            return EvaluateVehicleLoadout(loadout, isPrecisionName, in env, targetTerrainAltM);
        }

        /// <summary>
        /// Returns true when the given loadout is weather/night feasible for strike tasking.
        /// </summary>
        public static bool IsLoadoutWeatherFeasible(
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            bool isDark,
            float targetTerrainAltM = 0f)
        {
            if (loadout == null)
                return false;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            if (isDark && env.SunlightIntensity >= OpticalSeekerPhysicsMath.DaylightSunlightThreshold)
            {
                env = EnvironmentSnapshot.FromSeaState(
                    env.SeaState,
                    env.MissionTimeSeconds,
                    env.IsRaining,
                    env.IsSnowing,
                    env.IsFog,
                    env.Clouds,
                    env.CloudBaseMeters,
                    env.CloudTopMeters,
                    sunlightIntensity: 0f);
            }

            bool isPrecisionName = AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName(loadout.Name);
            OpticalLoadoutWeatherStatus st = EvaluateVehicleLoadout(loadout, isPrecisionName, in env, targetTerrainAltM);
            return st == OpticalLoadoutWeatherStatus.AllWeather ||
                   st == OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck;
        }

        // -----------------------------------------------------------------
        // 1. AirStrikeStates.AssigningAircraft.FormLoadoutsList()
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AssigningAircraft), "FormLoadoutsList")]
        [HarmonyPostfix]
        private static void FormLoadoutsListPostfix(AssigningAircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAssigningAirStrike == null)
                return;

            AirStrike strike = RefAssigningAirStrike(__instance);
            if (strike == null || strike._airstrikeLoadoutsPool == null || strike._airstrikeLoadoutsPool.Count == 0)
                return;

            // Leave SEAD and Jam strikes untouched (not optical LGB/TV strikes).
            if (strike._type != AirStrike.Type.Bomb && strike._type != AirStrike.Type.Missile)
                return;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            bool isOvercast = env.Clouds == CloudCoverKind.Overcast;
            bool isNight = env.SunlightIntensity < OpticalSeekerPhysicsMath.DaylightSunlightThreshold;
            if (!isOvercast && !isNight)
                return;

            float maxTargetTerrainM = 0f;
            List<ObjectBase> expected = RefExpectedTargets != null ? RefExpectedTargets(__instance) : null;
            if (expected != null)
            {
                for (int i = 0; i < expected.Count; i++)
                {
                    ObjectBase t = expected[i];
                    if (t == null) continue;
                    float terrainM = Mathf.Max(0f, t.transform.position.y * SpearUnits.MetersPerUnity);
                    if (terrainM > maxTargetTerrainM)
                        maxTargetTerrainM = terrainM;
                }
            }

            _scratchAllWeather.Clear();
            _scratchFeasibleOptical.Clear();
            _scratchBlocked.Clear();

            List<string> pool = strike._airstrikeLoadoutsPool;
            for (int i = 0; i < pool.Count; i++)
            {
                string loadoutName = pool[i];
                if (string.IsNullOrEmpty(loadoutName))
                    continue;

                OpticalLoadoutWeatherStatus status = EvaluatePoolLoadoutStatus(
                    strike, loadoutName, in env, maxTargetTerrainM, out bool hasAvailableAircraft);

                if (!hasAvailableAircraft)
                    continue;

                if (status == OpticalLoadoutWeatherStatus.AllWeather)
                    _scratchAllWeather.Add(loadoutName);
                else if (status == OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck)
                    _scratchFeasibleOptical.Add(loadoutName);
                else
                    _scratchBlocked.Add(loadoutName);
            }

            // If we found zero aircraft matching any pool name yet (e.g. bases temporarily busy/empty
            // or flight deck not yet populated), still drop known precision-only names when all-weather
            // names exist — and cancel precision-only pools if overcast leaves no safe below-deck floor.
            if (_scratchAllWeather.Count == 0 && _scratchFeasibleOptical.Count == 0 && _scratchBlocked.Count == 0)
            {
                bool hasNonPrecision = false;
                for (int i = 0; i < pool.Count; i++)
                {
                    if (!AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName(pool[i]))
                    {
                        hasNonPrecision = true;
                        break;
                    }
                }
                if (hasNonPrecision)
                {
                    for (int i = pool.Count - 1; i >= 0; i--)
                    {
                        if (AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName(pool[i]))
                            pool.RemoveAt(i);
                    }
                    return;
                }

                if (isOvercast)
                {
                    WeatherAltitudeDecision deck = AiWeatherStrikeMath.EvaluateWeatherCloudFloor(
                        in env, minLaunchAltMeters: 60.96f, terrainOrSeaAltMeters: maxTargetTerrainM);
                    if (!deck.CanReleaseBelowDeck)
                    {
                        pool.Clear();
                        strike.Finish();
                        if (AiPlugin.Log != null)
                        {
                            AiPlugin.Log.LogInfo(
                                $"[AI] AirStrike {strike._id}: cancelled — precision-only pool blocked by overcast ceiling (base={env.CloudBaseMeters:F0} m).");
                        }
                    }
                }
                return;
            }

            if (_scratchAllWeather.Count > 0)
            {
                pool.Clear();
                for (int i = 0; i < _scratchAllWeather.Count; i++)
                    pool.Add(_scratchAllWeather[i]);
                if (AiPlugin.Log != null)
                {
                    AiPlugin.Log.LogInfo(
                        $"[AI] AirStrike {strike._id}: overcast/night active — filtered loadouts to {_scratchAllWeather.Count} all-weather option(s).");
                }
                return;
            }

            if (_scratchFeasibleOptical.Count > 0)
            {
                pool.Clear();
                for (int i = 0; i < _scratchFeasibleOptical.Count; i++)
                    pool.Add(_scratchFeasibleOptical[i]);
                if (AiPlugin.Log != null)
                {
                    AiPlugin.Log.LogInfo(
                        $"[AI] AirStrike {strike._id}: only optical loadouts available — allowing below-deck release floor (cloudBase={env.CloudBaseMeters:F0} m).");
                }
                return;
            }

            // All available loadouts are blocked by low overcast deck floor or night-only optics.
            // Cancel/hold cleanly instead of climbing into overcast to stall in LaserCantPaintTarget.
            pool.Clear();
            strike.Finish();
            if (AiPlugin.Log != null)
            {
                AiPlugin.Log.LogInfo(
                    $"[AI] AirStrike {strike._id}: cancelled — only optical/day-only loadouts available and weather/night blocks safe release (clouds={env.Clouds}, base={env.CloudBaseMeters:F0} m, sun={env.SunlightIntensity:F2}).");
            }
        }

        private static OpticalLoadoutWeatherStatus EvaluatePoolLoadoutStatus(
            AirStrike strike,
            string loadoutName,
            in EnvironmentSnapshot env,
            float targetTerrainAltM,
            out bool hasAvailableAircraft)
        {
            hasAvailableAircraft = false;
            bool isPrecisionName = AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName(loadoutName);
            bool sawOptical = false;
            bool sawAllWeatherFeasible = false;
            bool sawFeasibleOptical = false;
            OpticalLoadoutWeatherStatus worstBlocked = OpticalLoadoutWeatherStatus.AllWeather;

            if (strike._participatingAirBases == null)
                return isPrecisionName ? OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck : OpticalLoadoutWeatherStatus.AllWeather;

            for (int b = 0; b < strike._participatingAirBases.Count; b++)
            {
                ObjectBase airbase = strike._participatingAirBases[b];
                if (airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = airbase._obp._flightDeck;
                if (deck._vehiclesOnBoard == null)
                    continue;

                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob.Numbers < 1 || vtob._type == VehicleType.Helicopter || vtob.Loadouts == null)
                        continue;
                    if (strike._forceVehicles != null && strike._forceVehicles.Count > 0 && !strike._forceVehicles.Contains(vtob._fileName))
                        continue;

                    Loadout loadout = vtob.GetLoadoutByName(loadoutName);
                    if (loadout == null)
                        continue;

                    hasAvailableAircraft = true;
                    OpticalLoadoutWeatherStatus st = EvaluateVehicleLoadout(
                        loadout, isPrecisionName, in env, targetTerrainAltM);

                    if (st == OpticalLoadoutWeatherStatus.AllWeather)
                        sawAllWeatherFeasible = true;
                    else if (st == OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck)
                    {
                        sawOptical = true;
                        sawFeasibleOptical = true;
                    }
                    else
                    {
                        sawOptical = true;
                        worstBlocked = st;
                    }
                }
            }

            if (sawAllWeatherFeasible)
                return OpticalLoadoutWeatherStatus.AllWeather;
            if (sawFeasibleOptical)
                return OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck;
            if (sawOptical && worstBlocked != OpticalLoadoutWeatherStatus.AllWeather)
                return worstBlocked;
            return isPrecisionName
                ? AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(true, hasNightCapableOptics: false, in env, 300f, targetTerrainAltM)
                : OpticalLoadoutWeatherStatus.AllWeather;
        }

        private static OpticalLoadoutWeatherStatus EvaluateVehicleLoadout(
            Loadout loadout,
            bool isPrecisionName,
            in EnvironmentSnapshot env,
            float targetTerrainAltM)
        {
            Dictionary<string, int> amounts = loadout.FittedAmounts ?? loadout.AmmunitionAmounts;
            if (amounts == null || amounts.Count == 0)
                return isPrecisionName ? OpticalLoadoutWeatherStatus.OpticalFeasibleBelowDeck : OpticalLoadoutWeatherStatus.AllWeather;

            bool hasLaser = false;
            bool hasTv = false;
            bool hasAllWeatherStrikeMunition = false;
            bool hasNightCapableOptics = true;
            float worstMinLaunchAltM = 0f;

            foreach (KeyValuePair<string, int> kv in amounts)
            {
                if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                    continue;

                CachedAmmoOpticalFacts facts = GetAmmoOpticalFacts(kv.Key);
                if (!facts.Valid)
                    continue;

                if (facts.IsLaserHoming)
                {
                    hasLaser = true;
                    if (facts.MinLaunchAltMeters > worstMinLaunchAltM)
                        worstMinLaunchAltM = facts.MinLaunchAltMeters;
                }
                else if (facts.IsTvHoming && !facts.HasDatalinkGuidance)
                {
                    hasTv = true;
                    if (!facts.HasNightCapableSeeker)
                        hasNightCapableOptics = false;
                    if (facts.MinLaunchAltMeters > worstMinLaunchAltM)
                        worstMinLaunchAltM = facts.MinLaunchAltMeters;
                }
                else
                {
                    hasAllWeatherStrikeMunition = true;
                }
            }

            bool isOpticalDependent = isPrecisionName || ((hasLaser || hasTv) && !hasAllWeatherStrikeMunition);
            if (!isOpticalDependent)
                return OpticalLoadoutWeatherStatus.AllWeather;

            if (hasLaser && loadout.OwnerIni != null)
            {
                // Audit actual laser designators (airframe + container pods) so an aircraft's
                // radar cannot falsely mark a daylight-only laser pod as night-capable.
                if (TryEvaluateLaserPodNightCapable(loadout.OwnerIni, loadout.Name, amounts, out bool anyPodFound, out bool anyNightPod))
                {
                    if (anyPodFound && !anyNightPod)
                        hasNightCapableOptics = false;
                }
                else
                {
                    hasNightCapableOptics = LoadoutSummary.HasNightCapableSensors(
                        loadout.OwnerIni, loadout.Name, airTargets: false, loadout.PlanningNation);
                }
            }

            return AiWeatherStrikeMath.ClassifyLoadoutWeatherFeasibility(
                isOpticalDependent: true,
                hasNightCapableOptics: hasNightCapableOptics,
                in env,
                minLaunchAltMeters: worstMinLaunchAltM,
                targetTerrainAltMeters: targetTerrainAltM);
        }

        private static bool TryEvaluateLaserPodNightCapable(
            IniHandler unitIni,
            string loadoutName,
            Dictionary<string, int> amounts,
            out bool anyPodFound,
            out bool anyNightCapablePod)
        {
            anyPodFound = false;
            anyNightCapablePod = false;
            if (unitIni == null)
                return false;

            if (unitIni.doesSectionExist("SensorSystems"))
            {
                HashSet<int> removed = null;
                if (!string.IsNullOrEmpty(loadoutName) && loadoutName != "None")
                {
                    List<int> remList = unitIni.readValue("WeaponSystems", loadoutName + "_SensorsToRemove", new List<int>(), performLogging: false);
                    if (remList != null && remList.Count > 0)
                        removed = new HashSet<int>(remList);
                }

                int maxSensors = unitIni.readValue("SensorSystems", "NumberOfSensorSystems", 1);
                List<string> sections = unitIni.getNamesOfAllSections();
                if (sections != null)
                {
                    for (int i = 0; i < sections.Count; i++)
                    {
                        string sec = sections[i];
                        if (!sec.StartsWith("SensorSystem", StringComparison.OrdinalIgnoreCase))
                            continue;
                        string suffix = sec.Substring("SensorSystem".Length);
                        int us = suffix.IndexOf('_');
                        string idxStr = us >= 0 ? suffix.Substring(0, us) : suffix;
                        if (!int.TryParse(idxStr, out int idx) || idx < 1 || idx > maxSensors)
                            continue;
                        if (removed != null && removed.Contains(idx))
                            continue;

                        CheckLaserDesignatorSection(unitIni, sec, ref anyPodFound, ref anyNightCapablePod);
                    }
                }
            }

            if (amounts != null)
            {
                foreach (KeyValuePair<string, int> kv in amounts)
                {
                    if (kv.Value <= 0 || string.IsNullOrEmpty(kv.Key))
                        continue;

                    IniHandler podIni = Utils.openIniFile("/ammunition", "/" + kv.Key + ".ini", logErrors: false);
                    if (podIni == null || !podIni.doesSectionExist("SensorSystems"))
                        continue;
                    if (!podIni.readValue("General", "Type", "", performLogging: false).Equals("Container", StringComparison.OrdinalIgnoreCase))
                        continue;

                    int maxPodSensors = podIni.readValue("SensorSystems", "NumberOfSensorSystems", 0, performLogging: false);
                    for (int s = 1; s <= maxPodSensors; s++)
                        CheckLaserDesignatorSection(podIni, "SensorSystem" + s, ref anyPodFound, ref anyNightCapablePod);
                }
            }

            return anyPodFound;
        }

        private static void CheckLaserDesignatorSection(
            IniHandler ini,
            string section,
            ref bool anyPodFound,
            ref bool anyNightCapablePod)
        {
            string sysType = ini.readValue(section, "Type", "", performLogging: false);
            string sysName = ini.readValue(section, "SystemName", "", performLogging: false);
            if (string.IsNullOrEmpty(sysName))
                return;

            LaserDesignatorRecord rec = SystemLibraries.Sensors.Get(sysName) as LaserDesignatorRecord;
            bool isLaser = sysType.Equals("SensorLaserDesignator", StringComparison.OrdinalIgnoreCase) || rec != null;
            if (!isLaser)
                return;

            anyPodFound = true;
            bool iniNight = rec != null && rec.NightCapable;
            if (SeekerStateManager.OpticalClassifier.ResolveLaserPodNightCapable(sysName, iniNight))
                anyNightCapablePod = true;
        }

        private static CachedAmmoOpticalFacts GetAmmoOpticalFacts(string ammoRef)
        {
            if (_ammoFactsCache.TryGetValue(ammoRef, out CachedAmmoOpticalFacts cached))
                return cached;

            CachedAmmoOpticalFacts facts = default;
            try
            {
                IniHandler ini = Utils.openIniFile("/ammunition", "/" + ammoRef + ".ini", logErrors: false);
                if (ini != null)
                {
                    int guidIdx = ini.readValue("Guidance", "GuidanceType", 0, performLogging: false);
                    AmmunitionParameters.GuidanceType guid = AmmunitionParameters.GetGuidanceTypeFromIniIndex(guidIdx);
                    int midIdx = ini.readValue("Guidance", "MidCourseCorrection", 0, performLogging: false);
                    float nvl = ini.readValue("Guidance", "NightVisionLevel", 0f, performLogging: false);
                    float minAltFt = ini.readValue("Guidance", "MinLaunchAltitude", 0f, performLogging: false);

                    facts.Valid = true;
                    facts.IsLaserHoming = guid == AmmunitionParameters.GuidanceType.LaserHoming;
                    facts.IsTvHoming = guid == AmmunitionParameters.GuidanceType.TVHoming;
                    // RadioCommand / WireGuided / Datalink mid-course correction allows launcher datalink guidance.
                    facts.HasDatalinkGuidance = midIdx == AmmunitionParameters.MidCourseCorrection.RadioCommand.Index ||
                                                midIdx == AmmunitionParameters.MidCourseCorrection.WireGuided.Index ||
                                                midIdx == AmmunitionParameters.MidCourseCorrection.Datalink.Index;
                    facts.HasNightCapableSeeker = nvl >= 1f;
                    facts.MinLaunchAltMeters = Mathf.Max(0f, minAltFt * FeetToMeters);
                }
            }
            catch
            {
                facts.Valid = false;
            }

            _ammoFactsCache[ammoRef] = facts;
            return facts;
        }

        // -----------------------------------------------------------------
        // 2. AirStrikeStates.Transition.AltitudeForRange()
        //    Clamp ingress altitude below overcast cloud deck for AI strikes only.
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AirStrikeStates.Transition), nameof(AirStrikeStates.Transition.AltitudeForRange))]
        [HarmonyPostfix]
        private static void TransitionAltitudeForRangePostfix(AirStrikeStates.Transition __instance, ref float __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefTransitionAirStrike == null)
                return;

            AirStrike strike = RefTransitionAirStrike(__instance);
            if (strike == null || strike._ownTaskforce == Globals._playerTaskforce)
                return;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            if (env.Clouds != CloudCoverKind.Overcast)
                return;

            if (!StrikeUsesOpticalGuidance(strike))
                return;

            float targetTerrainM = 0f;
            if (strike._initialTargets != null && strike._initialTargets.Count > 0 && strike._initialTargets[0] != null)
                targetTerrainM = Mathf.Max(0f, strike._initialTargets[0].transform.position.y * SpearUnits.MetersPerUnity);

            float desiredAltM = __result * SpearUnits.MetersPerUnity;
            float floorM = targetTerrainM + AiWeatherStrikeMath.DefaultTerrainSafetyMarginMeters;
            float clampedM = AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(desiredAltM, in env, floorM);
            if (clampedM < desiredAltM)
                __result = clampedM * SpearUnits.UnityPerMeter;
        }

        private static bool StrikeUsesOpticalGuidance(AirStrike strike)
        {
            if (AiWeatherStrikeMath.IsPrecisionStrikeLoadoutName(strike._airstrikeChosenLoadout))
                return true;

            if (strike._attackAircraft == null)
                return false;

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase ac = strike._attackAircraft[i];
                if (ac == null || ac.IsDestroyed || ac.AmmunitionNameToAmmunitionDictionary == null)
                    continue;

                foreach (KeyValuePair<string, Ammunition> kv in ac.AmmunitionNameToAmmunitionDictionary)
                {
                    AmmunitionParameters ap = kv.Value?._ap;
                    if (ap == null || ap._subType == Ammunition.Type.Fueltank)
                        continue;

                    if (ap._guidanceType == AmmunitionParameters.GuidanceType.LaserHoming ||
                        (ap._guidanceType == AmmunitionParameters.GuidanceType.TVHoming &&
                         !ap._midCourseCorrection.AllowsLauncherGuidance))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // -----------------------------------------------------------------
        // 3. EngageSurfaceContact HighLevelIngress / MidLevelIngress
        //    Clamp optical/laser release altitude below overcast deck for
        //    AI units or Auto-profile player runs only (never override manual).
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(EngageSurfaceContact.HighLevelIngress), nameof(EngageSurfaceContact.HighLevelIngress.onEnter))]
        [HarmonyPostfix]
        private static void HighLevelIngressOnEnterPostfix(EngageSurfaceContact.HighLevelIngress __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefHighIngressParent == null)
                return;

            EngageSurfaceContact parent = RefHighIngressParent(__instance);
            ClampEngageAltitudeBelowOvercast(parent);
        }

        [HarmonyPatch(typeof(EngageSurfaceContact.MidLevelIngress), nameof(EngageSurfaceContact.MidLevelIngress.onEnter))]
        [HarmonyPostfix]
        private static void MidLevelIngressOnEnterPostfix(EngageSurfaceContact.MidLevelIngress __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefMidIngressParent == null)
                return;

            EngageSurfaceContact parent = RefMidIngressParent(__instance);
            ClampEngageAltitudeBelowOvercast(parent);
        }

        // Guards vanilla dead-check regression in EngageSurfaceContact.ChangeIngress() across branches.
        [HarmonyPatch(typeof(EngageSurfaceContact), "ChangeIngress")]
        [HarmonyPrefix]
        private static bool ChangeIngressPrefix(EngageSurfaceContact __instance, ref int __result)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            Aircraft ac = __instance._aircraft;
            if (__instance.currentAlignment?._ap == null || ac == null || ac.DesiredAltitude == null)
            {
                __result = 0;
                return false;
            }

            float surfaceHeightU = ac.SurfaceHeightInUnity;
            float altU = ac.DesiredAltitude.Value;
            float cruiseU = ac.Ap != null ? ac.Ap._cruiseAltitudeFeet * 0.00453571f : 0f;

            if (altU - surfaceHeightU < 11.339275f)
                __result = 1;
            else if (altU - surfaceHeightU > 11.33474f && altU < cruiseU - 0.226f)
                __result = 2;
            else if (altU > cruiseU - 0.227f)
                __result = 3;
            else
                __result = 0;

            return false;
        }

        private static void ClampEngageAltitudeBelowOvercast(EngageSurfaceContact parent)
        {
            if (parent == null || parent._aircraft == null || parent.currentAlignment?._ap == null)
                return;

            Aircraft ac = parent._aircraft;
            // Never override manual player altitude commands or non-Automatic bomb profiles.
            if (ac.IsPlayerObject)
            {
                if (ac._playerCommandOverride)
                    return;
                TacticalDoctrine.AircraftBombAttackProfile profile = ac.AircraftBombAttackProfileDoctrine.Value;
                if (profile == TacticalDoctrine.AircraftBombAttackProfile.Automatic && ac.TacticalDoctrine != null)
                    profile = ac.TacticalDoctrine.BombAttackProfile.ResolvedValue;
                if (profile != TacticalDoctrine.AircraftBombAttackProfile.Automatic)
                    return;
            }

            AmmunitionParameters ap = parent.currentAlignment._ap;
            ObjectBase tgt = parent.currentAlignment._targetObject;
            AmmunitionParameters.GuidanceType guid = ap.GuidanceTypeForTarget(tgt);
            bool needsOpticalLos = guid == AmmunitionParameters.GuidanceType.LaserHoming ||
                                   (guid == AmmunitionParameters.GuidanceType.TVHoming && !ap._midCourseCorrection.AllowsLauncherGuidance);
            if (!needsOpticalLos)
                return;

            if (tgt != null && tgt._isLasedByTrigger && guid == AmmunitionParameters.GuidanceType.LaserHoming)
                return;

            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot();
            if (env.Clouds != CloudCoverKind.Overcast)
                return;

            float targetTerrainM = Mathf.Max(0f, parent.currentAlignment._targetPosition.y * SpearUnits.MetersPerUnity);
            float minLaunchM = Mathf.Max(0f, ap._launchAltitudesInUnity.x * SpearUnits.MetersPerUnity);
            float minSafeFloorM = Mathf.Max(
                targetTerrainM + AiWeatherStrikeMath.DefaultTerrainSafetyMarginMeters,
                targetTerrainM + minLaunchM);

            float currentDesiredM = ac.DesiredAltitude.Value * SpearUnits.MetersPerUnity;
            float clampedM = AiWeatherStrikeMath.ClampAltitudeBelowCloudDeck(currentDesiredM, in env, minSafeFloorM);
            if (clampedM < currentDesiredM)
                ac.DesiredAltitude.Value = clampedM * SpearUnits.UnityPerMeter;
        }
    }
}
