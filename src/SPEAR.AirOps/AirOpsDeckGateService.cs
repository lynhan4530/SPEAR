#nullable disable
using System;
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace SPEAR.AirOps
{
    /// <summary>
    /// Cached per-deck runtime evaluator bridging Sea Power FlightDeck, CloudsManager,
    /// Environment, DynamicSky, Compartments, and LoadoutSummary into SPEAR.Core math.
    /// Zero per-tick allocations on steady-state reads.
    /// </summary>
    internal static class AirOpsDeckGateService
    {
        private const double EvalThrottleSec = 0.25;
        private const float DefaultEmptyMassKg = 10000f;
        private static AirOpsLaunchPointMeta[] _launchScratch = new AirOpsLaunchPointMeta[16];
        private static AirOpsRecoveryPointMeta[] _recoveryScratch = new AirOpsRecoveryPointMeta[16];

        internal static AirOpsDeckProfile GetDeckProfile(FlightDeck deck)
        {
            if (deck == null || deck._baseObject == null)
                return default;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            if (entry != null && entry.ProfileCached)
                return entry.Profile;

            AirOpsDeckProfile profile = BuildDeckProfile(deck);
            if (entry != null)
            {
                entry.Profile = profile;
                entry.ProfileCached = true;
            }
            return profile;
        }

        internal static AirOpsDeckConflictMatrix GetConflictMatrix(FlightDeck deck)
        {
            if (deck == null || deck._baseObject == null)
                return AirOpsDeckConflictMatrix.Empty;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            if (entry != null && entry.ConflictMatrixCached && entry.ConflictMatrix != null)
                return entry.ConflictMatrix;

            AirOpsDeckProfile profile = GetDeckProfile(deck);
            AirOpsDeckConflictMatrix matrix = BuildConflictMatrix(deck, in profile);
            if (entry != null)
            {
                entry.ConflictMatrix = matrix;
                entry.ConflictMatrixCached = true;
            }
            return matrix;
        }

        internal static int FindLaunchPointIndex(FlightDeck deck, LaunchPoint lp)
        {
            if (deck == null || lp == null || deck._launchPoints == null)
                return -1;
            for (int i = 0; i < deck._launchPoints.Count; i++)
            {
                if (ReferenceEquals(deck._launchPoints[i], lp))
                    return i;
            }
            return -1;
        }

        internal static bool EvaluateStovlRunGate(
            FlightDeck deck,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            float bowWodKt,
            out float requiredRunFt,
            out float maxAvailableRunFt,
            out AirOpsLoadoutWeightTier weightTier)
        {
            requiredRunFt = 0f;
            maxAvailableRunFt = 0f;
            weightTier = AirOpsLoadoutWeightTier.Light;

            if (deck == null || deck._baseObject == null || deck._baseObject is LandUnit || vtob == null || vtob._type != VehicleType.VTOL)
                return true;

            AirOpsDeckProfile profile = GetDeckProfile(deck);
            if (profile.DeckKind != AirOpsDeckKind.Stovl)
                return true;

            CachedLoadoutMassInfo mass = GetOrComputeLoadoutMass(vtob, loadout);
            weightTier = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(
                mass.EmptyMassKg, mass.LoadoutMassKg, mass.LoadoutFuelKg,
                mass.HasSurfaceOrdnance, vtob._isLarge, vtob._isVeryLarge);

            requiredRunFt = AirOpsDeckClassifierMath.GetRequiredStovlRunFeet(weightTier, bowWodKt);
            AirOpsDeckConflictMatrix matrix = GetConflictMatrix(deck);
            string loadoutName = loadout?.Name ?? string.Empty;

            bool requireRolling = matrix.HasAnyRollingVtolPoint && requiredRunFt > 0f;
            if (deck._launchPoints != null)
            {
                for (int i = 0; i < deck._launchPoints.Count; i++)
                {
                    LaunchPoint lp = deck._launchPoints[i];
                    if (lp == null || lp._allowedTypes == null || !lp._allowedTypes.Contains(VehicleType.VTOL))
                        continue;
                    if (requireRolling && !FlightDeck.IsRollingLaunch(lp))
                        continue;
                    if (!lp.CheckSupport(vtob._fileName, vtob._unitRoles, vtob._isLarge, vtob._isVeryLarge, loadoutName))
                        continue;

                    float runFt = matrix.GetAvailableRunFeet(i);
                    if (runFt > maxAvailableRunFt)
                        maxAvailableRunFt = runFt;
                }
            }

            return requiredRunFt <= 0f || maxAvailableRunFt >= requiredRunFt;
        }

        internal static AirOpsRastSystemKind GetShipRastSystem(FlightDeck deck, out int catalogMaxSs)
        {
            catalogMaxSs = 4;
            if (deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return AirOpsRastSystemKind.None;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            if (entry != null && entry.RastCached)
            {
                catalogMaxSs = entry.RastCatalogMaxSs;
                return entry.RastSystem;
            }

            string iniName = deck._baseObject._obp?._objectIniName;
            string nativeTag = deck._recoveryAssistSystem;
            AirOpsRastCatalogLoader.Catalog.TryMatchShip(iniName, nativeTag, out AirOpsRastSystemKind sys, out int maxSs);
            if (entry != null)
            {
                entry.RastSystem = sys;
                entry.RastCatalogMaxSs = maxSs;
                entry.RastCached = true;
            }
            catalogMaxSs = maxSs;
            return sys;
        }

        internal static bool IsHeloRastCompatible(FlightDeck deck, string heloIniName, Dictionary<string, int> assistedSeaStates, out AirOpsRastSystemKind shipSystem)
        {
            shipSystem = GetShipRastSystem(deck, out _);
            if (shipSystem == AirOpsRastSystemKind.None)
                return false;

            bool nativeMatch = !string.IsNullOrWhiteSpace(deck._recoveryAssistSystem) &&
                               assistedSeaStates != null &&
                               assistedSeaStates.ContainsKey(deck._recoveryAssistSystem);

            return AirOpsRastCatalogLoader.Catalog.TryMatchHelo(heloIniName, shipSystem, nativeMatch);
        }

        internal static void ReadEnvironment(
            out int seaState,
            out float windOriginDeg,
            out float windSpeedKt,
            out AirOpsRecoveryCase recoveryCase)
        {
            seaState = 0;
            windOriginDeg = 0f;
            windSpeedKt = 0f;
            bool isNight = false;
            bool isDawnOrTwilight = false;
            bool isFog = false;
            int fogAmount = 0;
            string cloudsRaw = null;
            float sunlight = 1f;

            SeaPower.Environment env = Singleton<SeaPower.Environment>.InstanceExists() ? Singleton<SeaPower.Environment>.Instance : null;
            if (env != null)
            {
                seaState = env.SeaState;
                isFog = env.IsFog;
                fogAmount = env.FogAmount;
                cloudsRaw = env.CloudsCoverage;
                isNight = env.DayTimeSetting == DayTimeSetting.Night;
                isDawnOrTwilight = env.DayTimeSetting == DayTimeSetting.Dawn ||
                                   env.DayTimeSetting == DayTimeSetting.Twilight ||
                                   env.DayTimeSetting == DayTimeSetting.Sunrise;
            }

            if (Singleton<CloudsManager>.InstanceExists())
            {
                CloudsManager cm = Singleton<CloudsManager>.Instance;
                windOriginDeg = cm.GetWindOriginAzimuth();
                windSpeedKt = cm.GetWindSpeedInKnots();
            }

            if (Singleton<DynamicSky>.InstanceExists())
            {
                sunlight = Singleton<DynamicSky>.Instance.getSunlightIntensity();
            }

            try
            {
                if (LowLevelFlight.IsNight())
                    isNight = true;
            }
            catch
            {
                // Ignore if LowLevelFlight singleton not initialized in early scene load.
            }

            recoveryCase = AirOpsWodAndWeatherMath.ClassifyRecoveryCase(
                isNight, isDawnOrTwilight, fogAmount, isFog, cloudsRaw, sunlight);
        }

        internal static float GetEffectiveMaxSpeedKt(Vessel vessel, int seaState)
        {
            if (vessel == null || vessel.IsDestroyed)
                return 0f;
            if (vessel._compartments != null && vessel._compartments._immobile)
                return 0f;
            if (vessel.VP == null)
                return vessel.MaxForwardSpeedInKnots;

            float maxFwd = vessel.VP._maxForwardVelocityInKnots;
            if (seaState > 3)
            {
                float reduced = maxFwd - (seaState - 3f) * vessel.VP._displacementCoeff;
                maxFwd = reduced > 5f ? reduced : 5f;
            }
            return maxFwd > 0f ? Math.Min(maxFwd, vessel.MaxForwardSpeedInKnots) : 0f;
        }

        internal static void UpdateVesselListSample(Vessel vessel, double nowSec)
        {
            if (vessel == null || vessel.IsDestroyed)
                return;

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(vessel);
            if (entry == null)
                return;

            float dt = 0f;
            if (entry.LastListUpdateTime >= 0.0 && nowSec >= entry.LastListUpdateTime)
                dt = (float)(nowSec - entry.LastListUpdateTime);
            entry.LastListUpdateTime = nowSec;

            float heading = vessel.Heading.Value;
            float turnRate = 0f;
            if (entry.HasLastHeading && dt > 0.01f)
                turnRate = Math.Abs(AirOpsWodAndWeatherMath.DeltaAngleDeg(entry.LastHeadingDeg, heading)) / dt;
            entry.LastHeadingDeg = heading;
            entry.HasLastHeading = true;

            float rawRoll = Utils.WrapAngle(vessel.transform.localEulerAngles.z);
            bool asymmetricFlood = HasAsymmetricFlooding(vessel._compartments);

            entry.SustainedListDeg = AirOpsSeaStateAndRastMath.UpdateSustainedListDeg(
                rawRoll,
                turnRate,
                asymmetricFlood,
                dt,
                ref entry.SmoothedListDeg,
                ref entry.ExcessListDurationSec);
        }

        internal static AirOpsDeckDamageState ReadDamageState(ObjectBase owner, DeckRuntimeEntry entry)
        {
            if (owner is not Vessel vessel || vessel._compartments == null)
                return default;

            Compartments comp = vessel._compartments;
            int maxFire = 0;

            if (comp._currentFires != null)
            {
                for (int i = 0; i < comp._currentFires.Length; i++)
                {
                    int sev = (int)comp._currentFires[i];
                    if (sev > maxFire) maxFire = sev;
                }
            }

            if (comp._systemCompartments != null)
            {
                for (int i = 0; i < comp._systemCompartments.Length; i++)
                {
                    SystemCompartment sc = comp._systemCompartments[i];
                    if (sc != null)
                    {
                        int sev = (int)sc.FireState;
                        if (sev > maxFire) maxFire = sev;
                    }
                }
            }

            float rawPitch = Utils.WrapAngle(vessel.transform.localEulerAngles.x);
            float listDeg = entry != null ? entry.SustainedListDeg : Utils.WrapAngle(vessel.transform.localEulerAngles.z);
            return new AirOpsDeckDamageState(listDeg, rawPitch, maxFire, flightDeckDamaged: false);
        }

        internal static AirOpsDeckGateSnapshot Evaluate(FlightDeck deck)
        {
            if (deck == null || deck._baseObject == null)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.DeckUnavailable);

            // Fast fallback when deck physics gates are disabled via config.
            if (!AirOpsPlugin.EnableDeckPhysicsGates)
                return EvaluateVanillaFlags(deck);

            double now = GameTime.missionElapsedTime;
            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            if (entry != null && entry.HasCachedSnapshot && now >= entry.LastEvalTime && (now - entry.LastEvalTime) < EvalThrottleSec)
                return entry.CachedSnapshot;

            AirOpsDeckGateSnapshot snapshot = EvaluateFresh(deck, entry, now);
            if (entry != null)
            {
                entry.CachedSnapshot = snapshot;
                entry.LastEvalTime = now;
                entry.HasCachedSnapshot = true;
            }
            return snapshot;
        }

        internal static bool EvaluateLoadoutLaunch(
            FlightDeck deck,
            VehicleTypeOnBoard vtob,
            Loadout loadout,
            out AirOpsDeckClosureFlags blockFlags,
            out float requiredWodKt,
            out AirOpsLoadoutWeightTier weightTier)
        {
            blockFlags = AirOpsDeckClosureFlags.None;
            requiredWodKt = 0f;
            weightTier = AirOpsLoadoutWeightTier.Light;

            if (deck == null || deck._baseObject == null)
            {
                blockFlags = AirOpsDeckClosureFlags.DeckUnavailable;
                return false;
            }

            if (!AirOpsPlugin.EnableDeckPhysicsGates)
                return !deck.DisabledByMission && !deck.LaunchesDisabled;

            if (deck.DisabledByMission)
            {
                blockFlags = AirOpsDeckClosureFlags.DisabledByMission;
                return false;
            }
            if (deck.LaunchesDisabled)
            {
                blockFlags = AirOpsDeckClosureFlags.LaunchesDisabled;
                return false;
            }

            if (deck._baseObject is LandUnit)
                return true;

            AirOpsDeckProfile profile = GetDeckProfile(deck);
            bool isHelo = vtob != null && vtob._type == VehicleType.Helicopter;
            ReadEnvironment(out int seaState, out _, out float windSpeedKt, out _);

            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            AirOpsDeckDamageState damage = ReadDamageState(deck._baseObject, entry);
            if (AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in damage, isHelo, out bool listLock, out bool fireLock))
            {
                if (fireLock) blockFlags |= AirOpsDeckClosureFlags.ActiveDeckFire;
                if (listLock) blockFlags |= AirOpsDeckClosureFlags.SustainedList;
            }

            AirOpsSeaStateResult ssRes = EvaluateDeckSeaStateForVehicle(deck, profile, isHelo, seaState, vtob);
            if (AirOpsPlugin.EnableSeaStateAndRastLimits && ssRes.Tier == AirOpsSeaStateTier.Red)
            {
                blockFlags |= AirOpsDeckClosureFlags.SeaStateRed;
            }

            if (!isHelo)
            {
                CachedLoadoutMassInfo mass = GetOrComputeLoadoutMass(vtob, loadout);
                float ratio = AirOpsWodAndWeatherMath.ComputeExternalMassRatio(mass.EmptyMassKg, mass.LoadoutMassKg, mass.LoadoutFuelKg);
                weightTier = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(
                    mass.EmptyMassKg, mass.LoadoutMassKg, mass.LoadoutFuelKg,
                    mass.HasSurfaceOrdnance,
                    vtob != null && vtob._isLarge,
                    vtob != null && vtob._isVeryLarge);

                if (AirOpsPlugin.EnableSeaStateAndRastLimits &&
                    ssRes.Tier == AirOpsSeaStateTier.Amber &&
                    weightTier == AirOpsLoadoutWeightTier.Heavy)
                {
                    blockFlags |= AirOpsDeckClosureFlags.AmberHeavyCap;
                }

                requiredWodKt = AirOpsWodAndWeatherMath.GetRequiredLaunchWodKt(profile.DeckKind, false, weightTier, ratio);
                float maxShipSpd = deck._baseObject is Vessel v ? GetEffectiveMaxSpeedKt(v, seaState) : 0f;
                if (!AirOpsWodAndWeatherMath.CanAchieveLaunchWod(profile.DeckKind, false, maxShipSpd, windSpeedKt, requiredWodKt))
                {
                    blockFlags |= AirOpsDeckClosureFlags.UnachievableWod;
                }

                if (profile.DeckKind == AirOpsDeckKind.Stovl && vtob != null && vtob._type == VehicleType.VTOL)
                {
                    float maxAchievableBowWod = maxShipSpd + Math.Max(0f, windSpeedKt);
                    if (!EvaluateStovlRunGate(deck, vtob, loadout, maxAchievableBowWod, out _, out _, out _))
                        blockFlags |= AirOpsDeckClosureFlags.InsufficientStovlRun;
                }
            }

            return blockFlags == AirOpsDeckClosureFlags.None;
        }

        internal static bool EvaluateLiveTakeoffRelease(
            FlightDeck deck,
            ObjectBase vehicle,
            out AirOpsDeckClosureFlags holdFlags)
        {
            holdFlags = AirOpsDeckClosureFlags.None;
            if (!AirOpsPlugin.EnableDeckPhysicsGates || deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            if (deck.DisabledByMission) { holdFlags = AirOpsDeckClosureFlags.DisabledByMission; return false; }
            if (deck.LaunchesDisabled) { holdFlags = AirOpsDeckClosureFlags.LaunchesDisabled; return false; }

            bool isHelo = vehicle is Helicopter;
            AirOpsDeckProfile profile = GetDeckProfile(deck);
            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            AirOpsDeckDamageState damage = ReadDamageState(deck._baseObject, entry);

            if (AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in damage, isHelo, out bool listLock, out bool fireLock))
            {
                if (fireLock) holdFlags |= AirOpsDeckClosureFlags.ActiveDeckFire;
                if (listLock) holdFlags |= AirOpsDeckClosureFlags.SustainedList;
            }

            ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out _);
            AirOpsRastSystemKind shipRast = GetShipRastSystem(deck, out _);
            bool heloRastOk = isHelo && vehicle is Helicopter h &&
                              IsHeloRastCompatible(deck, h._obp?._objectIniName, h._hp?._assistedLandingSeaStates, out _);

            CrewSkillTier crewTier = CrewAdapter.GetSkillTier(deck._baseObject);
            int iniMax = deck._maxLandingSeaState;
            int iniAssist = deck._recoveryAssistMaxLandingSeaState;
            if (isHelo && vehicle is Helicopter hh && hh._hp != null)
                iniMax = Math.Min(iniMax, hh._hp._maxLandingSeaState);

            AirOpsSeaStateResult ssRes = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, isHelo, seaState, iniMax, iniAssist, shipRast, heloRastOk, crewTier);

            if (AirOpsPlugin.EnableSeaStateAndRastLimits && ssRes.Tier == AirOpsSeaStateTier.Red)
                holdFlags |= AirOpsDeckClosureFlags.SeaStateRed;

            // Live bow WOD and crosswind check
            float shipHdg = deck._baseObject.Heading.Value;
            float shipSpd = deck._baseObject._velocityInKnots;
            AirOpsRelativeWind bowWind = AirOpsWodAndWeatherMath.ComputeRelativeWind(shipHdg, shipSpd, windOriginDeg, windSpeedKt, 0f);
            AirOpsWodEnvelope env = AirOpsWodAndWeatherMath.GetWodEnvelope(profile.DeckKind, isHelo, heloRastOk, ssRes.Tier);

            float reqWod = 0f;
            if (!isHelo && vehicle is Aircraft ac && ac.Ap != null)
            {
                var caps = ac._currentLoadoutCapabilities;
                bool hasSurf = caps._hasBombs || caps._hasCluster || caps._hasAShM ||
                               caps._hasSRAGM || caps._hasMRAGM || caps._hasLRAGM ||
                               caps._hasARM || caps._hasRockets;
                float ratio = AirOpsWodAndWeatherMath.ComputeExternalMassRatio(ac.Ap._emptyMass, ac.Ap._loadoutMass, 0f);
                AirOpsLoadoutWeightTier tier = AirOpsWodAndWeatherMath.ComputeLoadoutWeightTier(
                    ac.Ap._emptyMass, ac.Ap._loadoutMass, 0f, hasSurf, ac.Ap._isLarge, ac.Ap._isVeryLarge);
                reqWod = AirOpsWodAndWeatherMath.GetRequiredLaunchWodKt(profile.DeckKind, false, tier, ratio);
            }

            bool windOk = AirOpsWodAndWeatherMath.EvaluateLiveLaunchWind(in bowWind, in env, reqWod, out bool lowWod, out bool xw, out bool tw);
            if (!windOk)
            {
                if (lowWod) holdFlags |= AirOpsDeckClosureFlags.LiveLowWod;
                if (xw) holdFlags |= AirOpsDeckClosureFlags.LiveCrosswind;
                if (tw) holdFlags |= AirOpsDeckClosureFlags.LiveTailwind;
            }

            // Amber quiescent-lull cadence spacing between launches
            if (holdFlags == AirOpsDeckClosureFlags.None &&
                AirOpsPlugin.EnableSeaStateAndRastLimits &&
                ssRes.Tier == AirOpsSeaStateTier.Amber &&
                entry != null &&
                deck._launchDelay > 0f)
            {
                double requiredSpacing = deck._launchDelay * ssRes.CadenceMultiplier;
                if ((GameTime.missionElapsedTime - entry.LastLaunchReleaseTime) < requiredSpacing)
                    holdFlags |= AirOpsDeckClosureFlags.LiveLowWod; // wait for lull interval
            }

            return holdFlags == AirOpsDeckClosureFlags.None;
        }

        internal static bool EvaluateRecoveryGate(
            FlightDeck deck,
            ObjectBase vehicle,
            bool isHifrHover,
            out AirOpsDeckClosureFlags blockFlags,
            out bool isStructuralClosure)
        {
            blockFlags = AirOpsDeckClosureFlags.None;
            isStructuralClosure = false;

            if (!AirOpsPlugin.EnableDeckPhysicsGates || deck == null || deck._baseObject == null || deck._baseObject is LandUnit)
                return true;

            if (deck.DisabledByMission) { blockFlags = AirOpsDeckClosureFlags.DisabledByMission; isStructuralClosure = true; return false; }
            if (!deck.AirOpsAllowed) { blockFlags = AirOpsDeckClosureFlags.AirOpsDisallowed; isStructuralClosure = true; return false; }

            bool isHelo = vehicle is Helicopter || isHifrHover;
            AirOpsDeckProfile profile = GetDeckProfile(deck);
            DeckRuntimeEntry entry = AirOpsDeckRuntimeState.GetOrCreate(deck._baseObject);
            AirOpsDeckDamageState damage = ReadDamageState(deck._baseObject, entry);

            if (AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in damage, isHelo, out bool listLock, out bool fireLock))
            {
                if (fireLock) blockFlags |= AirOpsDeckClosureFlags.ActiveDeckFire;
                if (listLock) blockFlags |= AirOpsDeckClosureFlags.SustainedList;
                isStructuralClosure = true;
            }

            ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out _);
            AirOpsRastSystemKind shipRast = GetShipRastSystem(deck, out _);
            bool heloRastOk = isHelo && vehicle is Helicopter h &&
                              IsHeloRastCompatible(deck, h._obp?._objectIniName, h._hp?._assistedLandingSeaStates, out _);

            CrewSkillTier crewTier = CrewAdapter.GetSkillTier(deck._baseObject);
            int iniMax = deck._maxLandingSeaState;
            int iniAssist = deck._recoveryAssistMaxLandingSeaState;
            if (isHelo && vehicle is Helicopter hh && hh._hp != null)
                iniMax = Math.Min(iniMax, hh._hp._maxLandingSeaState);

            AirOpsSeaStateResult ssRes = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, isHelo, seaState, iniMax, iniAssist, shipRast, heloRastOk, crewTier);

            // HIFR hover ops are exempt from touchdown-only landing sea-state closures (still respect fire/list).
            if (!isHifrHover && AirOpsPlugin.EnableSeaStateAndRastLimits && ssRes.Tier == AirOpsSeaStateTier.Red)
            {
                blockFlags |= AirOpsDeckClosureFlags.SeaStateRed;
                isStructuralClosure = true;
            }

            if (isStructuralClosure)
                return false;

            float shipHdg = deck._baseObject.Heading.Value;
            float shipSpd = deck._baseObject._velocityInKnots;
            float axisOffset = isHelo ? 0f : profile.AngledDeckOffsetDeg;
            AirOpsRelativeWind recWind = AirOpsWodAndWeatherMath.ComputeRelativeWind(shipHdg, shipSpd, windOriginDeg, windSpeedKt, axisOffset);
            AirOpsWodEnvelope env = AirOpsWodAndWeatherMath.GetWodEnvelope(profile.DeckKind, isHelo, heloRastOk, ssRes.Tier);

            if (!AirOpsWodAndWeatherMath.EvaluateLiveRecoveryWind(in recWind, in env, isHelo, out bool lowWod, out bool xw, out bool tw))
            {
                if (lowWod) blockFlags |= AirOpsDeckClosureFlags.LiveLowWod;
                if (xw) blockFlags |= AirOpsDeckClosureFlags.LiveCrosswind;
                if (tw) blockFlags |= AirOpsDeckClosureFlags.LiveTailwind;
                return false;
            }

            // Amber quiescent-lull cadence spacing between recoveries
            if (!isHifrHover &&
                AirOpsPlugin.EnableSeaStateAndRastLimits &&
                ssRes.Tier == AirOpsSeaStateTier.Amber &&
                entry != null &&
                deck._recoveryPoints != null && deck._recoveryPoints.Count > 0)
            {
                float baseInterval = deck._recoveryPoints[0]._landingInterval;
                if (baseInterval > 0f && (GameTime.missionElapsedTime - entry.LastRecoveryReleaseTime) < (baseInterval * ssRes.CadenceMultiplier))
                {
                    blockFlags |= AirOpsDeckClosureFlags.LiveLowWod;
                    return false;
                }
            }

            return true;
        }

        internal static AirOpsSeaStateResult EvaluateDeckSeaStateForVehicle(
            FlightDeck deck,
            in AirOpsDeckProfile profile,
            bool isHelo,
            int seaState,
            VehicleTypeOnBoard vtob)
        {
            CrewSkillTier crewTier = CrewAdapter.GetSkillTier(deck._baseObject);
            int iniMax = deck._maxLandingSeaState;
            int iniAssist = deck._recoveryAssistMaxLandingSeaState;
            if (isHelo && vtob != null)
                iniMax = Math.Min(iniMax, vtob._maxLandingSeaState);

            AirOpsRastSystemKind shipRast = isHelo ? GetShipRastSystem(deck, out _) : AirOpsRastSystemKind.None;
            bool heloOk = isHelo && vtob != null &&
                          IsHeloRastCompatible(deck, vtob._fileName, vtob._assistedLandingSeaStates, out _);

            return AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, isHelo, seaState, iniMax, iniAssist, shipRast, heloOk, crewTier);
        }

        private static AirOpsDeckGateSnapshot EvaluateVanillaFlags(FlightDeck deck)
        {
            if (deck.DisabledByMission)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.DisabledByMission);
            if (deck.LaunchesDisabled)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.LaunchesDisabled);
            if (!deck.AirOpsAllowed)
                return AirOpsDeckGateSnapshot.Closed(AirOpsDeckClosureReason.AirOpsDisallowed);
            float cycleDelay = deck._spawnInterval > 0f ? deck._spawnInterval : 0f;
            return AirOpsDeckGateSnapshot.Open(cycleDelay);
        }

        private static AirOpsDeckGateSnapshot EvaluateFresh(FlightDeck deck, DeckRuntimeEntry entry, double now)
        {
            AirOpsDeckProfile profile = GetDeckProfile(deck);
            ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out AirOpsRecoveryCase recCase);

            float cycleDelay = deck._spawnInterval > 0f ? deck._spawnInterval : 0f;

            if (deck.DisabledByMission)
            {
                return new AirOpsDeckGateSnapshot(false, false, false, cycleDelay, AirOpsDeckClosureReason.DisabledByMission,
                    profile.DeckKind, AirOpsSeaStateTier.Green, recCase, AirOpsDeckClosureFlags.DisabledByMission,
                    false, false, false, 0f, 0f, 0f, 0f, 12, 0f, false, 1f);
            }
            if (deck.LaunchesDisabled)
            {
                return new AirOpsDeckGateSnapshot(false, false, false, cycleDelay, AirOpsDeckClosureReason.LaunchesDisabled,
                    profile.DeckKind, AirOpsSeaStateTier.Green, recCase, AirOpsDeckClosureFlags.LaunchesDisabled,
                    false, false, false, 0f, 0f, 0f, 0f, 12, 0f, false, 1f);
            }
            if (!deck.AirOpsAllowed)
            {
                return new AirOpsDeckGateSnapshot(false, false, false, cycleDelay, AirOpsDeckClosureReason.AirOpsDisallowed,
                    profile.DeckKind, AirOpsSeaStateTier.Green, recCase, AirOpsDeckClosureFlags.AirOpsDisallowed,
                    false, false, false, 0f, 0f, 0f, 0f, 12, 0f, false, 1f);
            }

            if (profile.DeckKind == AirOpsDeckKind.LandAirbase)
            {
                return new AirOpsDeckGateSnapshot(true, true, true, cycleDelay, AirOpsDeckClosureReason.None,
                    AirOpsDeckKind.LandAirbase, AirOpsSeaStateTier.Green, recCase, AirOpsDeckClosureFlags.None,
                    true, true, false, 0f, 0f, 0f, 0f, 12, 0f, false, 1f);
            }

            AirOpsDeckDamageState damage = ReadDamageState(deck._baseObject, entry);
            bool fwDamageLock = AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in damage, false, out bool fwList, out bool fwFire);
            bool heloDamageLock = AirOpsSeaStateAndRastMath.EvaluateDamageLockout(in damage, true, out bool heloList, out bool heloFire);

            CrewSkillTier crewTier = CrewAdapter.GetSkillTier(deck._baseObject);
            AirOpsRastSystemKind shipRast = GetShipRastSystem(deck, out _);
            bool anyRastHelo = HasAnyRastCompatibleHeloOnBoard(deck, shipRast);

            bool isHeloOnly = profile.DeckKind == AirOpsDeckKind.HeloOnly;
            AirOpsSeaStateResult fwSs = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, false, seaState, deck._maxLandingSeaState, deck._recoveryAssistMaxLandingSeaState,
                AirOpsRastSystemKind.None, false, crewTier);
            AirOpsSeaStateResult heloSs = AirOpsSeaStateAndRastMath.EvaluateSeaState(
                profile.DeckKind, profile.DisplacementTons, true, seaState, deck._maxLandingSeaState, deck._recoveryAssistMaxLandingSeaState,
                shipRast, anyRastHelo, crewTier);

            AirOpsSeaStateResult primarySs = isHeloOnly ? heloSs : fwSs;
            bool seaRedFw = AirOpsPlugin.EnableSeaStateAndRastLimits && fwSs.Tier == AirOpsSeaStateTier.Red;
            bool seaRedHelo = AirOpsPlugin.EnableSeaStateAndRastLimits && heloSs.Tier == AirOpsSeaStateTier.Red;

            float shipHdg = deck._baseObject.Heading.Value;
            float shipSpd = deck._baseObject._velocityInKnots;
            float maxShipSpd = deck._baseObject is Vessel v ? GetEffectiveMaxSpeedKt(v, seaState) : 0f;

            AirOpsRelativeWind bowWind = AirOpsWodAndWeatherMath.ComputeRelativeWind(shipHdg, shipSpd, windOriginDeg, windSpeedKt, 0f);
            AirOpsRelativeWind recWind = AirOpsWodAndWeatherMath.ComputeRelativeWind(shipHdg, shipSpd, windOriginDeg, windSpeedKt, isHeloOnly ? 0f : profile.AngledDeckOffsetDeg);

            AirOpsWodEnvelope launchEnv = AirOpsWodAndWeatherMath.GetWodEnvelope(profile.DeckKind, isHeloOnly, anyRastHelo, primarySs.Tier);
            float lightWod = isHeloOnly ? 0f : launchEnv.MinLightLaunchWodKt;
            float heavyWod = isHeloOnly ? 0f : launchEnv.MinHeavyLaunchWodKt;

            bool canAchieveLight = isHeloOnly ? false : AirOpsWodAndWeatherMath.CanAchieveLaunchWod(profile.DeckKind, false, maxShipSpd, windSpeedKt, lightWod);
            bool canAchieveHeavy = isHeloOnly ? false : AirOpsWodAndWeatherMath.CanAchieveLaunchWod(profile.DeckKind, false, maxShipSpd, windSpeedKt, heavyWod);

            bool canLaunchFw = !isHeloOnly && !fwDamageLock && !seaRedFw && canAchieveLight;
            bool canLaunchHelo = !heloDamageLock && !seaRedHelo;
            bool canLaunchHeavy = canLaunchFw && canAchieveHeavy &&
                                  !(AirOpsPlugin.EnableSeaStateAndRastLimits && fwSs.Tier == AirOpsSeaStateTier.Amber);

            bool liveLaunchOk = AirOpsWodAndWeatherMath.EvaluateLiveLaunchWind(in bowWind, in launchEnv, lightWod, out bool lowL, out bool xwL, out bool twL);
            bool liveRecOk = AirOpsWodAndWeatherMath.EvaluateLiveRecoveryWind(in recWind, in launchEnv, isHeloOnly, out bool lowR, out bool xwR, out bool twR);
            bool windTurnReq = (canLaunchFw || canLaunchHelo) && (!liveLaunchOk || !liveRecOk);

            AirOpsDeckClosureFlags flags = AirOpsDeckClosureFlags.None;
            if (fwFire || heloFire) flags |= AirOpsDeckClosureFlags.ActiveDeckFire;
            if (fwList || (isHeloOnly && heloList)) flags |= AirOpsDeckClosureFlags.SustainedList;
            if (primarySs.Tier == AirOpsSeaStateTier.Red && AirOpsPlugin.EnableSeaStateAndRastLimits) flags |= AirOpsDeckClosureFlags.SeaStateRed;
            if (!isHeloOnly && !canAchieveLight) flags |= AirOpsDeckClosureFlags.UnachievableWod;
            if (!isHeloOnly && canLaunchFw && !canLaunchHeavy && AirOpsPlugin.EnableSeaStateAndRastLimits && fwSs.Tier == AirOpsSeaStateTier.Amber)
                flags |= AirOpsDeckClosureFlags.AmberHeavyCap;
            if (lowL || lowR) flags |= AirOpsDeckClosureFlags.LiveLowWod;
            if (xwL || xwR) flags |= AirOpsDeckClosureFlags.LiveCrosswind;
            if (twL || twR) flags |= AirOpsDeckClosureFlags.LiveTailwind;

            AirOpsDeckClosureReason reason = AirOpsDeckGateSnapshot.PrimaryReasonFromFlags(flags);
            float effDelay = cycleDelay * primarySs.CadenceMultiplier;

            return new AirOpsDeckGateSnapshot(
                canLaunchFw,
                canLaunchHelo,
                canLaunchHeavy,
                effDelay,
                reason,
                profile.DeckKind,
                primarySs.Tier,
                recCase,
                flags,
                liveLaunchOk,
                liveRecOk,
                windTurnReq,
                bowWind.HeadwindKt,
                bowWind.CrosswindKt,
                recWind.HeadwindKt,
                recWind.CrosswindKt,
                primarySs.AmberMaxSs,
                damage.SustainedListDeg,
                fwFire || heloFire,
                primarySs.CadenceMultiplier);
        }

        private static bool HasAnyRastCompatibleHeloOnBoard(FlightDeck deck, AirOpsRastSystemKind shipRast)
        {
            if (shipRast == AirOpsRastSystemKind.None || deck._vehiclesOnBoard == null)
                return false;

            for (int i = 0; i < deck._vehiclesOnBoard.Count; i++)
            {
                VehicleTypeOnBoard v = deck._vehiclesOnBoard[i];
                if (v != null && v._type == VehicleType.Helicopter &&
                    IsHeloRastCompatible(deck, v._fileName, v._assistedLandingSeaStates, out _))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasAsymmetricFlooding(Compartments comp)
        {
            if (comp == null || comp._portCompartments == null || comp._starboardCompartments == null)
                return false;

            int count = Math.Min(comp._portCompartments.Length, comp._starboardCompartments.Length);
            float portSum = 0f;
            float stbdSum = 0f;
            for (int i = 0; i < count; i++)
            {
                FloodingCompartment p = comp._portCompartments[i];
                FloodingCompartment s = comp._starboardCompartments[i];
                if (p != null && p.CurrentFloodingType > DamageValues.FloodingType.No)
                    portSum += Math.Max(0f, p._currentWaterLevel);
                if (s != null && s.CurrentFloodingType > DamageValues.FloodingType.No)
                    stbdSum += Math.Max(0f, s._currentWaterLevel);
            }
            return Math.Abs(portSum - stbdSum) > 0.05f;
        }

        private static AirOpsDeckConflictMatrix BuildConflictMatrix(FlightDeck deck, in AirOpsDeckProfile profile)
        {
            int lpCount = FillLaunchScratch(deck);
            int rpCount = FillRecoveryScratch(deck);

            float bowExtentZ = 0f;
            if (deck._baseObject is Vessel v)
            {
                if (v.VP != null && v.VP._bowWavePosition.z > 0.1f)
                    bowExtentZ = v.VP._bowWavePosition.z;
                else if (v._obp != null && v._obp._length > 1f)
                    bowExtentZ = 0.5f * (v._obp._length / AirOpsDeckClassifierMath.MetersPerUnityUnit);
            }

            return AirOpsDeckClassifierMath.ComputeDeckConflictMatrix(
                in profile,
                bowExtentZ,
                new ReadOnlySpan<AirOpsLaunchPointMeta>(_launchScratch, 0, lpCount),
                new ReadOnlySpan<AirOpsRecoveryPointMeta>(_recoveryScratch, 0, rpCount));
        }

        private static AirOpsDeckProfile BuildDeckProfile(FlightDeck deck)
        {
            bool isLand = deck._baseObject is LandUnit;
            float disp = deck._baseObject is Vessel v && v.VP != null ? v.VP._displacement : 0f;

            int lpCount = FillLaunchScratch(deck);
            int rpCount = FillRecoveryScratch(deck);

            return AirOpsDeckClassifierMath.ClassifyDeck(
                isLand,
                disp,
                new ReadOnlySpan<AirOpsLaunchPointMeta>(_launchScratch, 0, lpCount),
                new ReadOnlySpan<AirOpsRecoveryPointMeta>(_recoveryScratch, 0, rpCount));
        }

        private static int FillLaunchScratch(FlightDeck deck)
        {
            int lpCount = deck._launchPoints != null ? deck._launchPoints.Count : 0;
            if (lpCount > _launchScratch.Length)
                _launchScratch = new AirOpsLaunchPointMeta[lpCount];

            for (int i = 0; i < lpCount; i++)
            {
                LaunchPoint lp = deck._launchPoints[i];
                if (lp == null)
                {
                    _launchScratch[i] = default;
                    continue;
                }
                bool isTrueCatapult = lp._hasCatapult && !lp._hasSkijump &&
                                      (lp._catapultParticles != null || lp._allowedTypes == null || !lp._allowedTypes.Contains(VehicleType.VTOL));
                _launchScratch[i] = new AirOpsLaunchPointMeta(
                    isTrueCatapult,
                    lp._hasSkijump,
                    lp._allowedTypes != null && (lp._allowedTypes.Contains(VehicleType.Plane) || lp._allowedTypes.Contains(VehicleType.STOL)),
                    lp._allowedTypes != null && lp._allowedTypes.Contains(VehicleType.VTOL),
                    lp._allowedTypes != null && lp._allowedTypes.Contains(VehicleType.Helicopter),
                    lp._position.x,
                    lp._position.z,
                    lp._rotation,
                    lp._catapultLength);
            }
            return lpCount;
        }

        private static int FillRecoveryScratch(FlightDeck deck)
        {
            int rpCount = deck._recoveryPoints != null ? deck._recoveryPoints.Count : 0;
            if (rpCount > _recoveryScratch.Length)
                _recoveryScratch = new AirOpsRecoveryPointMeta[rpCount];

            for (int i = 0; i < rpCount; i++)
            {
                RecoveryPoint rp = deck._recoveryPoints[i];
                if (rp == null)
                {
                    _recoveryScratch[i] = default;
                    continue;
                }
                _recoveryScratch[i] = new AirOpsRecoveryPointMeta(
                    rp._isArrested,
                    rp._allowedTypes != null && (rp._allowedTypes.Contains(VehicleType.Plane) || rp._allowedTypes.Contains(VehicleType.STOL)),
                    rp._allowedTypes != null && rp._allowedTypes.Contains(VehicleType.VTOL),
                    rp._allowedTypes != null && rp._allowedTypes.Contains(VehicleType.Helicopter),
                    rp._position.x,
                    rp._position.z,
                    rp._exitPosition.x,
                    rp._exitPosition.z,
                    rp._rotation);
            }
            return rpCount;
        }

        internal static CachedLoadoutMassInfo GetOrComputeLoadoutMass(VehicleTypeOnBoard vtob, Loadout loadout)
        {
            if (vtob == null || loadout == null)
                return new CachedLoadoutMassInfo { Valid = false, EmptyMassKg = DefaultEmptyMassKg };

            string fileName = vtob._fileName ?? string.Empty;
            string loadoutName = loadout.Name ?? string.Empty;
            if (AirOpsDeckRuntimeState.TryGetLoadoutMass(fileName, loadoutName, out CachedLoadoutMassInfo cached))
                return cached;

            float emptyMass = DefaultEmptyMassKg;
            float loadoutMass = 0f;
            float loadoutFuel = 0f;
            try
            {
                IniHandler unitIni = loadout.OwnerIni ?? (!string.IsNullOrEmpty(fileName) ? Utils.GetSOP("aircraft", fileName)?._ini : null);
                if (unitIni != null)
                {
                    float readEmpty = unitIni.readValue("General", "EmptyMass", 0f, performLogging: false);
                    if (readEmpty > 100f)
                        emptyMass = readEmpty;
                    LoadoutSummary.ComputeLoadoutStores(unitIni, loadoutName, out loadoutFuel, out loadoutMass, excludeFuelTanks: false, nation: null);
                }
            }
            catch
            {
                // Fall back to capability flags and default mass when INI data is unavailable.
            }

            var caps = loadout._loadoutCapabilities;
            bool hasSurfaceOrdnance =
                caps._hasBombs || caps._hasCluster || caps._hasRockets ||
                caps._hasSRAGM || caps._hasMRAGM || caps._hasLRAGM ||
                caps._hasAShM || caps._hasARM || caps._hasASWTorpedoes || caps._hasASuWTorpedoes;

            var info = new CachedLoadoutMassInfo
            {
                Valid = true,
                EmptyMassKg = emptyMass,
                LoadoutMassKg = loadoutMass,
                LoadoutFuelKg = loadoutFuel,
                HasSurfaceOrdnance = hasSurfaceOrdnance
            };
            AirOpsDeckRuntimeState.SetLoadoutMass(fileName, loadoutName, in info);
            return info;
        }
    }
}
