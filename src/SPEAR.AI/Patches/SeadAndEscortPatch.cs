#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AircraftStates;
using AirStrikeStates;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Implements honest ESM/RWR-gated standoff SEAD execution for AirStrikeStates.SEAD
    /// (with bounded loiter, WEZ standoff, Winchester/Bingo retreat, and supporting-SEAD
    /// lead coordination) and threat/availability-gated fighter escorts (AirStrike._escortFighters)
    /// flying forward/flank screens outside the bomber Vic. Zero allocations on hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class SeadAndEscortPatch
    {
        private const float SeadUpdateIntervalSec = 10.0f;
        private const double EscortUpdateIntervalSec = 4.0;
        private const float UnityPerNmi = 27.559496f;
        private const float EscortDefaultAltFt = 22000f;
        private const float FeetToUnityY = 0.00453571f;

        internal struct SeadRuntimeData
        {
            public double LoiterStartTime;
            public double LoiterEndTime;
            public double NextUpdateTime;
            public float ApproachHeadingDeg;
            public bool Initialized;
        }

        private static readonly AccessTools.FieldRef<AirStrikeStates.SEAD, AirStrike> RefSeadAirStrike =
            CreateFieldRef<AirStrikeStates.SEAD, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AssigningAircraft, AirStrike> RefAssigningAirStrike =
            CreateFieldRef<AssigningAircraft, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<WaitForSupportStrike, AirStrike> RefWaitSupportAirStrike =
            CreateFieldRef<WaitForSupportStrike, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AirStrikeStates.Launch, AirStrike> RefLaunchAirStrike =
            CreateFieldRef<AirStrikeStates.Launch, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<Spawn, FlightDeckTask> RefSpawnFlightDeckTask =
            CreateFieldRef<Spawn, FlightDeckTask>("_flightDeckTask");

        internal static readonly Dictionary<int, SeadRuntimeData> _seadStates = new Dictionary<int, SeadRuntimeData>(16);
        private static readonly Dictionary<int, int> _plannedEscortCounts = new Dictionary<int, int>(32);
        private static readonly Dictionary<int, double> _nextEscortUpdateTime = new Dictionary<int, double>(32);
        private static readonly HashSet<int> _escortStagingStrikes = new HashSet<int>();
        private static readonly List<ObjectBase> _scratchEscortTargets = new List<ObjectBase>(16);
        private static double _lastGlobalTime = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _seadStates.Clear();
            _plannedEscortCounts.Clear();
            _nextEscortUpdateTime.Clear();
            _escortStagingStrikes.Clear();
            _scratchEscortTargets.Clear();
            _lastGlobalTime = -1.0;
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. AirStrikeStates.SEAD (honest ESM/RWR-gated standoff SEAD)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AirStrikeStates.SEAD), nameof(AirStrikeStates.SEAD.onEnter))]
        [HarmonyPostfix]
        private static void SeadOnEnterPostfix(AirStrikeStates.SEAD __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSeadAirStrike == null)
                return;

            AirStrike strike = RefSeadAirStrike(__instance);
            if (strike == null)
                return;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            if (strike._loadedFromSave)
            {
                strike._loadedFromSave = false;
                if (!_seadStates.ContainsKey(strike._id))
                {
                    _seadStates[strike._id] = new SeadRuntimeData
                    {
                        LoiterStartTime = now,
                        LoiterEndTime = now + AiSupportAndStrikeMath.DefaultSeadMaxLoiterSec,
                        NextUpdateTime = now,
                        ApproachHeadingDeg = ComputeApproachHeadingDeg(strike),
                        Initialized = true
                    };
                }
                return;
            }

            if (strike._attackFormation != null)
                strike._attackFormation.Disband();

            float heading = ComputeApproachHeadingDeg(strike);
            _seadStates[strike._id] = new SeadRuntimeData
            {
                LoiterStartTime = now,
                LoiterEndTime = now + AiSupportAndStrikeMath.DefaultSeadMaxLoiterSec,
                NextUpdateTime = now,
                ApproachHeadingDeg = heading,
                Initialized = true
            };

            // Stage SEAD flights initially at safe standoff along approach axis (ahead of parent strike).
            float armMaxNm = GetMaxArmRangeNm(strike, out _);
            float estWezNm = EstimateTargetAreaSamWezNm(strike);
            float standoffNm = AiSupportAndStrikeMath.ComputeSeadLeadStandoffNm(estWezNm, armMaxNm);
            float safeFloor = MathF.Max(estWezNm + AiSupportAndStrikeMath.DefaultSeadStandoffBufferNm, AiSupportAndStrikeMath.MinSeadStandoffNm);
            bool marginalPressInOnEnter = armMaxNm > 0f && armMaxNm < safeFloor &&
                                          armMaxNm >= estWezNm * AirOpsStrikePlanMath.MinArmStandoffRatioForHeavySam;
            GeoPosition anchor = strike._targetGeoPos.GeoOffsetByDistanceOnHeading(
                standoffNm, AiSignatureAndDefenseMath.Wrap360(heading + 180f));

            if (strike._attackAircraft != null)
            {
                for (int i = 0; i < strike._attackAircraft.Count; i++)
                {
                    ObjectBase unit = strike._attackAircraft[i];
                    if (unit == null || unit.IsDestroyed || unit._playerCommandOverride)
                        continue;

                    GeoPosition wp = marginalPressInOnEnter
                        ? strike._targetGeoPos.GeoOffsetByDistanceOnHeading(
                            standoffNm, strike._targetGeoPos.HeadingToPosition(unit._geoPosition))
                        : anchor;
                    if (unit is Aircraft ac && ac.Ap != null)
                        wp._height = Mathf.Max(20000f, ac.Ap._cruiseAltitudeFeet) * FeetToUnityY;
                    else
                        wp._height = 25000f * FeetToUnityY;

                    if (!SPEAR.AirOps.Patches.AirOpsFlightProfilePatch.TryApplyThreatDetourWaypoints(
                        unit, strike._ownTaskforce, wp,
                        "WP_SEAD_Detour", "WP_SEAD_Standoff", (float)wp._height,
                        allowGoalInsideBubble: false, AirOpsThreatRoutingMath.DefaultThreatMarginNm))
                    {
                        unit.RemoveWaypoints();
                        unit.setWaypointTask(wp, "WP_SEAD_Standoff");
                    }
                }
            }
        }

        [HarmonyPatch(typeof(AirStrikeStates.SEAD), nameof(AirStrikeStates.SEAD.onUpdate))]
        [HarmonyPrefix]
        private static bool SeadOnUpdatePrefix(AirStrikeStates.SEAD __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSeadAirStrike == null)
                return true;

            AirStrike strike = RefSeadAirStrike(__instance);
            if (strike == null)
                return false;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            if (!_seadStates.TryGetValue(strike._id, out SeadRuntimeData state) || !state.Initialized)
            {
                state = new SeadRuntimeData
                {
                    LoiterStartTime = now,
                    LoiterEndTime = now + AiSupportAndStrikeMath.DefaultSeadMaxLoiterSec,
                    NextUpdateTime = now,
                    ApproachHeadingDeg = ComputeApproachHeadingDeg(strike),
                    Initialized = true
                };
            }

            if (now < state.NextUpdateTime)
                return false;
            state.NextUpdateTime = now + SeadUpdateIntervalSec;

            if (strike._attackAircraft == null || strike._attackAircraft.Count == 0)
            {
                _seadStates.Remove(strike._id);
                strike.Finish();
                __instance.IsFinished = true;
                return false;
            }

            bool anyAlive = false;
            bool anyCombatCapable = false;
            bool anyWithArms = false;
            bool allBingo = true;
            float maxArmNm = GetMaxArmRangeNm(strike, out _);

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase unit = strike._attackAircraft[i];
                if (unit == null || unit.IsDestroyed)
                    continue;

                anyAlive = true;
                bool hasArms = CountRemainingArms(unit, out _) > 0;
                bool hasJammer = HasOperableOffensiveJammer(unit);
                if (hasArms)
                    anyWithArms = true;

                bool isBingo = IsUnitLowFuelOrBingo(unit);
                if (!isBingo)
                    allBingo = false;

                if (!isBingo && (hasArms || hasJammer))
                    anyCombatCapable = true;
            }

            if (!anyAlive)
            {
                _seadStates.Remove(strike._id);
                strike.Finish();
                __instance.IsFinished = true;
                return false;
            }

            double elapsed = now - state.LoiterStartTime;
            double maxLoiter = Math.Max(1.0, state.LoiterEndTime - state.LoiterStartTime);

            // Evaluate Winchester (mixed Winchester+Bingo handled via anyCombatCapable), Bingo, or Loiter timeout.
            if (!anyCombatCapable || elapsed >= maxLoiter)
            {
                strike._retreating = true;
                __instance.IsFinished = true;
                _seadStates.Remove(strike._id);
                if (AiPlugin.Log != null)
                {
                    string reason = elapsed >= maxLoiter
                        ? "loiter window expired"
                        : (allBingo ? "Bingo" : (!anyWithArms ? "Winchester" : "no combat-capable aircraft left"));
                    AiPlugin.Log.LogInfo($"[AI] SEAD strike {strike._id}: retreating ({reason}).");
                }
                return false;
            }

            // Issue standoff ARM shots, transition dual-role EW+ARM aircraft to pure jamming after ARMs expend, and hold WEZ-safe orbits.
            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase unit = strike._attackAircraft[i];
                if (unit == null || unit.IsDestroyed || unit._playerCommandOverride)
                    continue;

                if (unit is Aircraft ac && ac.StateMachine?.CurrentState is AdvancedMissileEvasion)
                    continue;

                if (IsUnitLowFuelOrBingo(unit))
                {
                    unit.setOrder(Order.Type.ReturnToBase, unit._homeBase, displayOrderText: false);
                    continue;
                }

                bool hasArms = CountRemainingArms(unit, out string bestArmAmmo, out float unitArmMaxNm) > 0;
                bool hasJammer = HasOperableOffensiveJammer(unit);
                if (AiSupportAndStrikeMath.ShouldRetreatFromSeadWinchester(hasArms, hasJammer))
                {
                    unit.setOrder(Order.Type.ReturnToBase, unit._homeBase, displayOrderText: false);
                    continue;
                }

                // Strictly honest ESM/RWR emitter query (never silent/hidden radars).
                bool hasEmitting = TryFindBestEmittingSamTarget(
                    strike,
                    unit,
                    hasArms ? bestArmAmmo : null,
                    out ObjectBase emitter,
                    out Vector3 emitterKnownPos,
                    out bool emitterIdentified,
                    out float distNm,
                    out float rwrBearingDeg,
                    out bool bearingOnly);

                float estWezNm;
                if (hasEmitting && !bearingOnly)
                {
                    float catSamNm = emitterIdentified ? ReadStaticSamMaxRangeNm(emitter) : 0f;
                    estWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(
                        emitterIdentified, emitter is Vessel, catSamNm);
                }
                else if (hasEmitting && bearingOnly)
                {
                    estWezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(false, isVessel: true, 0f);
                }
                else
                {
                    estWezNm = EstimateTargetAreaSamWezNm(strike);
                }

                SeadLoiterDecision decision = AiSupportAndStrikeMath.ComputeSeadLoiterDecision(
                    elapsed,
                    maxLoiter,
                    hasArms,
                    isBingoOrLowFuel: false,
                    hasEmitting,
                    distNm,
                    estWezNm,
                    unitArmMaxNm > 0f ? unitArmMaxNm : maxArmNm,
                    hasJammer);

                // Allow marginal press-in flights time to finish climbing & closing the last 20-30 nmi from flank entry.
                float effArmMaxNm = unitArmMaxNm > 0f ? unitArmMaxNm : maxArmNm;
                float effSafeFloorNm = MathF.Max(estWezNm + AiSupportAndStrikeMath.DefaultSeadStandoffBufferNm, AiSupportAndStrikeMath.MinSeadStandoffNm);
                if (hasArms && hasEmitting && !bearingOnly &&
                    effArmMaxNm > 0f && effArmMaxNm < effSafeFloorNm &&
                    effArmMaxNm >= estWezNm * AirOpsStrikePlanMath.MinArmStandoffRatioForHeavySam &&
                    distNm > effArmMaxNm * 0.98f &&
                    state.LoiterEndTime < state.LoiterStartTime + 600.0)
                {
                    state.LoiterEndTime = state.LoiterStartTime + 600.0;
                    _seadStates[strike._id] = state;
                }

                if (decision.Action == SeadAction.RetreatWinchester ||
                    decision.Action == SeadAction.RetreatBingo ||
                    decision.Action == SeadAction.RetreatLoiterExpired)
                {
                    unit.setOrder(Order.Type.ReturnToBase, unit._homeBase, displayOrderText: false);
                    continue;
                }

                bool alreadyTasked = hasArms && HasPendingArmTask(unit);
                if (hasArms && hasEmitting && !bearingOnly && decision.ShouldFireArm && !alreadyTasked &&
                    !string.IsNullOrEmpty(bestArmAmmo) && unit._weaponStatus != ObjectBase.WeaponStatus.Hold)
                {
                    unit.AddEngageTask(new EngageTask(bestArmAmmo, emitter, unit, 1));
                }

                // Dual-role EW+ARM aircraft (EA-18G / EA-6B) shift to active standoff jamming after ARMs are expended.
                if (!hasArms && hasJammer)
                {
                    ActivateOffensiveJamming(unit, hasEmitting && !bearingOnly ? emitter : null, strike._targetGeoPos);
                }

                // Position standoff waypoint along safe arc outside WEZ, or press in when a viable marginal ARM is still outside launch range.
                bool pressingInForMarginalShot = decision.Action == SeadAction.EngageStandoff &&
                                                 !decision.ShouldFireArm &&
                                                 hasEmitting && !bearingOnly &&
                                                 distNm > decision.DesiredStandoffNm + 2.0f;
                if (unit.GetNumberOfWaypoints() == 0 || decision.Action == SeadAction.PullBackOutsideWez || pressingInForMarginalShot)
                {
                    GeoPosition anchorCenter = (hasEmitting && !bearingOnly)
                        ? Utils.worldPositionFromUnityToLongLat(emitterKnownPos, Globals._currentCenterTile)
                        : strike._targetGeoPos;

                    float lateralDeg = (i % 2 == 0 ? -15f : 15f) * ((i / 2) + 1);
                    float orbitBearing;
                    if (pressingInForMarginalShot)
                    {
                        orbitBearing = anchorCenter.HeadingToPosition(unit._geoPosition);
                    }
                    else if (hasEmitting && bearingOnly && float.IsFinite(rwrBearingDeg))
                    {
                        orbitBearing = AiSignatureAndDefenseMath.Wrap360(rwrBearingDeg + 180f + lateralDeg);
                    }
                    else
                    {
                        orbitBearing = AiSignatureAndDefenseMath.Wrap360(state.ApproachHeadingDeg + 180f + lateralDeg);
                    }

                    GeoPosition wp = (hasEmitting && bearingOnly)
                        ? unit._geoPosition.GeoOffsetByDistanceOnHeading(15f, orbitBearing)
                        : anchorCenter.GeoOffsetByDistanceOnHeading(decision.DesiredStandoffNm, orbitBearing);

                    if (unit is Aircraft acWp && acWp.Ap != null)
                        wp._height = Mathf.Max(20000f, acWp.Ap._cruiseAltitudeFeet) * FeetToUnityY;
                    else
                        wp._height = 25000f * FeetToUnityY;

                    if (!SPEAR.AirOps.Patches.AirOpsFlightProfilePatch.TryApplyThreatDetourWaypoints(
                        unit, strike._ownTaskforce, wp,
                        "WP_SEAD_Detour", "WP_SEAD_Standoff", (float)wp._height,
                        allowGoalInsideBubble: false, AirOpsThreatRoutingMath.DefaultThreatMarginNm))
                    {
                        unit.RemoveWaypoints();
                        unit.setWaypointTask(wp, "WP_SEAD_Standoff");
                    }
                }
            }

            _seadStates[strike._id] = state;
            return false;
        }

        [HarmonyPatch(typeof(AirStrikeStates.SEAD), nameof(AirStrikeStates.SEAD.onExit))]
        [HarmonyPostfix]
        private static void SeadOnExitPostfix(AirStrikeStates.SEAD __instance)
        {
            if (__instance == null || RefSeadAirStrike == null)
                return;
            AirStrike strike = RefSeadAirStrike(__instance);
            if (strike != null)
                _seadStates.Remove(strike._id);
        }

        [HarmonyPatch(typeof(AirStrikeStates.SEAD), nameof(AirStrikeStates.SEAD.SaveStateToFile))]
        [HarmonyPostfix]
        private static void SeadSaveStatePostfix(AirStrikeStates.SEAD __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null || RefSeadAirStrike == null)
                return;
            AirStrike strike = RefSeadAirStrike(__instance);
            if (strike == null || !_seadStates.TryGetValue(strike._id, out SeadRuntimeData state))
                return;

            ini.writeValue(sectionName, "SeadLoiterStartTime", state.LoiterStartTime);
            ini.writeValue(sectionName, "SeadLoiterEndTime", state.LoiterEndTime);
            ini.writeValue(sectionName, "SeadApproachHeading", $"{state.ApproachHeadingDeg:0.#}");
        }

        [HarmonyPatch(typeof(AirStrikeStates.SEAD), nameof(AirStrikeStates.SEAD.LoadStateFromFile))]
        [HarmonyPostfix]
        private static void SeadLoadStatePostfix(AirStrikeStates.SEAD __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null || RefSeadAirStrike == null)
                return;
            AirStrike strike = RefSeadAirStrike(__instance);
            if (strike == null)
                return;

            double now = GameTime.missionElapsedTime;
            double start = ini.readValue(sectionName, "SeadLoiterStartTime", (float)now);
            double end = ini.readValue(sectionName, "SeadLoiterEndTime", (float)(now + AiSupportAndStrikeMath.DefaultSeadMaxLoiterSec));
            float hdg = ini.readValue(sectionName, "SeadApproachHeading", ComputeApproachHeadingDeg(strike));

            _seadStates[strike._id] = new SeadRuntimeData
            {
                LoiterStartTime = start,
                LoiterEndTime = end,
                NextUpdateTime = now,
                ApproachHeadingDeg = hdg,
                Initialized = true
            };
        }

        // Keep dual-role EW+ARM aircraft (e.g. EA-18G Growler, EA-6B SEADAdvanced) on station
        // when their ARMs are expended as long as operable offensive/universal jamming pods remain.
        [HarmonyPatch(typeof(Aircraft), "WinchesterByLoadout")]
        [HarmonyPostfix]
        private static void WinchesterByLoadoutKeepActiveJammerPostfix(Aircraft __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || !__result || __instance == null || __instance.IsDestroyed)
                return;

            if (HasOperableOffensiveJammer(__instance))
                __result = false;
        }

        // -----------------------------------------------------------------
        // 2. Keep supporting SEAD staged ahead of its parent strike
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(WaitForSupportStrike), nameof(WaitForSupportStrike.onEnter))]
        [HarmonyPostfix]
        private static void WaitForSupportStrikeOnEnterPostfix(WaitForSupportStrike __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefWaitSupportAirStrike == null)
                return;

            AirStrike strike = RefWaitSupportAirStrike(__instance);
            if (strike == null || strike._loadedFromSave || strike._isSupportingAirstrike)
                return;
            if (SPEAR.AirOps.AirOpsPlugin.IsActive && SPEAR.AirOps.AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return;

            if (strike._type != AirStrike.Type.Bomb && strike._type != AirStrike.Type.Missile)
                return;

            // Check if a supporting SEAD strike is already attached.
            if (strike._supportingAirstrikes != null)
            {
                for (int i = 0; i < strike._supportingAirstrikes.Count; i++)
                {
                    if (strike._supportingAirstrikes[i]?._type == AirStrike.Type.SEAD)
                        return;
                }
            }

            // Spawn supporting SEAD only when an active SAM/radar threat is plausible AND bases carry ARM-capable loadouts.
            if (!HasPlausibleSamThreat(strike) || !HasAvailableArmLoadoutOnBases(strike))
                return;

            __instance.CreateSupportAirStrike(AirStrike.Type.SEAD, 0);
        }

        // -----------------------------------------------------------------
        // 3. Fighter escorts (AirStrike._escortFighters)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AssigningAircraft), nameof(AssigningAircraft.onEnter))]
        [HarmonyPostfix]
        private static void AssigningOnEnterEscortPlanPostfix(AssigningAircraft __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAssigningAirStrike == null)
                return;

            AirStrike strike = RefAssigningAirStrike(__instance);
            if (strike == null || strike._loadedFromSave || strike._isSupportingAirstrike)
                return;
            if (SPEAR.AirOps.AirOpsPlugin.IsActive && SPEAR.AirOps.AirOpsRuntimeState.IsAtoPlannedStrike(strike))
                return;

            bool eligible = strike._type == AirStrike.Type.Bomb ||
                            strike._type == AirStrike.Type.Missile ||
                            strike._type == AirStrike.Type.SEAD;
            bool airThreatPlausible = IsEnemyAirThreatPlausible(strike);
            int desired = AiSupportAndStrikeMath.ComputeEscortPackageSize(
                strike._airstrikeVehiclesToLaunch, airThreatPlausible, eligible);

            if (desired > 0)
                _plannedEscortCounts[strike._id] = desired;
            else
                _plannedEscortCounts.Remove(strike._id);
        }

        [HarmonyPatch(typeof(AirStrikeStates.Launch), "LaunchAircraft")]
        [HarmonyPostfix]
        private static void LaunchAircraftEscortPostfix(AirStrikeStates.Launch __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefLaunchAirStrike == null)
                return;

            AirStrike strike = RefLaunchAirStrike(__instance);
            if (strike == null)
                return;
            if (SPEAR.AirOps.AirOpsPlugin.IsActive && SPEAR.AirOps.AirOpsRuntimeState.IsAtoPlannedStrike(strike))
            {
                _plannedEscortCounts.Remove(strike._id);
                return;
            }
            if (!_plannedEscortCounts.TryGetValue(strike._id, out int desiredCount) || desiredCount <= 0)
                return;

            _plannedEscortCounts.Remove(strike._id);
            if (strike._participatingAirBases == null || strike._participatingAirBases.Count == 0)
                return;
            // Do not waste escort sorties when zero attack aircraft actually launched.
            if (strike._attackAircraftToLaunch <= 0 && (strike._attackAircraft == null || strike._attackAircraft.Count == 0))
                return;

            float heading = ComputeApproachHeadingDeg(strike);
            GeoPosition stagePoint = strike._participatingAirBases[0]._geoPosition.GeoOffsetByDistanceOnHeading(
                10f, AiSignatureAndDefenseMath.Wrap360(heading + strike._airstrikeBearingOffset));
            stagePoint._height = EscortDefaultAltFt * FeetToUnityY;

            bool isDark = SensorUtils.IsTooDarkForVisualOnlySensors();
            int launched = 0;

            for (int b = 0; b < strike._participatingAirBases.Count && launched < desiredCount; b++)
            {
                ObjectBase airbase = strike._participatingAirBases[b];
                if (airbase == null || airbase.IsDestroyed || airbase._obp?._flightDeck == null)
                    continue;

                FlightDeck deck = airbase._obp._flightDeck;
                if (deck._vehiclesOnBoard == null)
                    continue;

                int routineBudget = SPEAR.AirOps.AirOpsPlugin.IsActive
                    ? SPEAR.AirOps.Patches.CapAndAlertPatch.GetAvailableRoutineFighters(airbase)
                    : int.MaxValue;
                if (routineBudget <= 0)
                    continue;

                int launchedOnBase = 0;
                for (int v = 0; v < deck._vehiclesOnBoard.Count && launched < desiredCount && launchedOnBase < routineBudget; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft || vtob.Numbers < 1 || vtob.Loadouts == null)
                        continue;

                    if (vtob._permittedUsages != null && vtob._permittedUsages.Count > 0 &&
                        (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None) ||
                         (!vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) &&
                          !vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.CAP))))
                    {
                        continue;
                    }
                    if (vtob._unitRoles == null || !vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter))
                        continue;

                    Loadout chosen = SelectBestEscortLoadout(vtob, isDark);
                    if (chosen == null)
                        continue;

                    Squadron sq = FindAvailableSquadron(vtob);
                    if (sq == null || sq.Callsigns == null || sq.Callsigns.Count == 0)
                        continue;

                    while (launched < desiredCount && launchedOnBase < routineBudget && sq.Numbers > 0 && chosen.Available.Value >= 1 && vtob.Numbers > 0)
                    {
                        var ltp = new LaunchTaskParameters
                        {
                            _missionType = FlightDeckTask.MissionType.CAP,
                            _airStrike = strike,
                            _skipReadyUp = strike._skipReadyUp
                        };
                        ltp._waypoints.Add(stagePoint);

                        PendingLaunchTask task = deck.createLaunchTask(vtob, chosen, sq, sq.Callsigns[0], ltp);
                        if (task == null)
                            break;

                        strike._escortFightersToLaunch++;
                        launched++;
                        launchedOnBase++;
                    }
                }
            }

            if (launched > 0)
            {
                _escortStagingStrikes.Add(strike._id);
                if (AiPlugin.Log != null)
                    AiPlugin.Log.LogInfo($"[AI] AirStrike {strike._id}: launched {launched}/{desiredCount} escort fighter(s).");
            }
        }

        // Prevent Spawn.SetupCAPLaunch() from assigning strike escorts to the carrier's CAP formation.
        [HarmonyPatch(typeof(Spawn), "SetupCAPLaunch")]
        [HarmonyPrefix]
        private static bool SpawnSetupCapLaunchEscortPrefix(Spawn __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefSpawnFlightDeckTask == null)
                return true;

            FlightDeckTask fdt = RefSpawnFlightDeckTask(__instance);
            if (fdt?._ltp == null || fdt._ltp._airStrike == null)
                return true;

            // Let Spawn.onExit apply _ltp._waypoints instead of pulling the escort into carrier CAP.
            return false;
        }

        // Guide _escortFighters in a forward/flank screen outside the bomber Vic and peel off to intercept air threats.
        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.OnUpdate))]
        [HarmonyPostfix]
        private static void AirStrikeOnUpdateEscortPostfix(AirStrike __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || __instance._isFinished || __instance._retreating)
                return;

            if (__instance._escortFighters == null || __instance._escortFighters.Count == 0)
                return;

            if (__instance.StateMachine?.CurrentState is AssigningAircraft ||
                __instance.StateMachine?.CurrentState is WaitForSupportStrike ||
                __instance.StateMachine?.CurrentState is AirStrikeStates.Launch ||
                __instance.StateMachine?.CurrentState is AssembleAndDepart)
            {
                return;
            }

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);
            if (_nextEscortUpdateTime.TryGetValue(__instance._id, out double next) && now < next)
                return;
            _nextEscortUpdateTime[__instance._id] = now + EscortUpdateIntervalSec;

            ObjectBase leader = __instance._attackFormation?.LeaderStation?.UnitObject;
            if (leader == null || leader.IsDestroyed)
            {
                if (__instance._attackAircraft != null && __instance._attackAircraft.Count > 0)
                    leader = __instance._attackAircraft[0];
            }
            if (leader == null || leader.IsDestroyed)
                return;

            float strikeHeadingDeg = Utils.UnityYawToTrueHeading(leader.Heading.Value, leader._geoPosition);
            FindNearestHostileAirThreats(__instance, leader, AiSupportAndStrikeMath.DefaultEscortInterceptRangeNm, _scratchEscortTargets);

            for (int i = 0; i < __instance._escortFighters.Count; i++)
            {
                ObjectBase escort = __instance._escortFighters[i];
                if (escort == null || escort.IsDestroyed || escort._playerCommandOverride)
                    continue;

                if (escort is Aircraft ac)
                {
                    IState cur = ac.StateMachine?.CurrentState;
                    if (cur is AdvancedMissileEvasion || cur is BingoFuel || cur is Winchester || cur is AircraftStates.ReturnToBase)
                        continue;
                }

                // If hostile air threat is within intercept bubble, peel off to engage.
                if (_scratchEscortTargets.Count > 0 && escort._ai != null &&
                    escort._currentEngageTasks.Count == 0 && escort._ai._objectToDestroy == null)
                {
                    ObjectBase threat = _scratchEscortTargets[i % _scratchEscortTargets.Count];
                    if (threat != null && !threat.IsDestroyed)
                    {
                        if (escort is Aircraft escAc)
                            escAc.ClearTemporaryFormationReference();
                        escort._ai._objectToDestroy = threat;
                        continue;
                    }
                }

                // Otherwise maintain forward/flank screen relative to the strike leader (outside the bomber Vic)
                // and match the strike's active Hi-Lo-Lo-Hi altitude profile (note: low alt breaks shipboard
                // illuminator horizon, not enemy AEW such as E-2C).
                if (escort._currentEngageTasks.Count == 0 && escort._ai?._objectToDestroy == null)
                {
                    float escortAltFt = SPEAR.AirOps.Patches.AirOpsFlightProfilePatch.GetEscortAltitudeFt(__instance, leader);
                    float escortAltUnity = escortAltFt * FeetToUnityY;
                    escort.DesiredAltitude.Value = escortAltUnity;

                    AiSupportAndStrikeMath.ComputeEscortScreenOffsetNm(i, out float fwdNm, out float latNm);
                    float fwdRad = strikeHeadingDeg * Mathf.Deg2Rad;
                    float rightRad = (strikeHeadingDeg + 90f) * Mathf.Deg2Rad;
                    Vector3 relOffset = new Vector3(
                        (Mathf.Sin(fwdRad) * fwdNm + Mathf.Sin(rightRad) * latNm) * UnityPerNmi,
                        escortAltUnity - leader.transform.position.y,
                        (Mathf.Cos(fwdRad) * fwdNm + Mathf.Cos(rightRad) * latNm) * UnityPerNmi);

                    GeoPosition screenGeo = Utils.worldPositionFromUnityToLongLat(
                        leader.transform.position + relOffset, Globals._currentCenterTile);
                    screenGeo._height = escortAltUnity;

                    bool needsWpUpdate = escort.GetNumberOfWaypoints() == 0 || !escort.CommandPosition.HasValue ||
                                         (escort.CommandPosition.Value.GetDistance(screenGeo) / UnityPerNmi) > 1.5;
                    if (needsWpUpdate)
                    {
                        escort.RemoveWaypoints();
                        escort.setWaypointTask(screenGeo, "WP_Escort_Screen");
                    }
                }
            }
            _scratchEscortTargets.Clear();
        }

        // -----------------------------------------------------------------
        // Helpers (strict fog-of-war, zero-GC)
        // -----------------------------------------------------------------
        /// <summary>
        /// Allows dual-hatted EW+ARM aircraft on a Type.Jam strike to fire opportunistic
        /// standoff ARMs against live emitting SAM threats inside ARM range without
        /// modifying or tearing down safe EwRacetrackManager orbit waypoints.
        /// </summary>
        internal static bool TryFireOpportunisticArmFromEwOrbit(AirStrike strike, ObjectBase unit)
        {
            if (strike == null || unit == null || unit.IsDestroyed)
                return false;
            if (unit._playerCommandOverride || unit._weaponStatus == ObjectBase.WeaponStatus.Hold)
                return false;
            if (unit is Aircraft ac && ac.StateMachine?.CurrentState is AdvancedMissileEvasion)
                return false;

            if (CountRemainingArms(unit, out string bestArmAmmo, out float unitArmMaxNm) <= 0)
                return false;
            if (string.IsNullOrEmpty(bestArmAmmo) || unitArmMaxNm <= 0f || HasPendingArmTask(unit))
                return false;

            bool hasEmitting = TryFindBestEmittingSamTarget(
                strike,
                unit,
                bestArmAmmo,
                out ObjectBase emitter,
                out _,
                out _,
                out float distNm,
                out _,
                out bool bearingOnly);

            if (!hasEmitting || bearingOnly || emitter == null || emitter.IsDestroyed)
                return false;
            if (distNm > unitArmMaxNm)
                return false;

            unit.AddEngageTask(new EngageTask(bestArmAmmo, emitter, unit, 1));
            return true;
        }

        private static bool TryFindBestEmittingSamTarget(
            AirStrike strike,
            ObjectBase shooter,
            string armAmmoName,
            out ObjectBase bestEmitter,
            out Vector3 bestKnownPos,
            out bool bestIdentified,
            out float bestDistNm,
            out float bestRwrBearingDeg,
            out bool bearingOnly)
        {
            bestEmitter = null;
            bestKnownPos = Vector3.zero;
            bestIdentified = false;
            bestDistNm = float.MaxValue;
            bestRwrBearingDeg = float.NaN;
            bearingOnly = false;

            var vehicles = strike._ownTaskforce?.PlottingTable?.LocalVehicles;
            Vector3 myPos = shooter.transform.position;
            float radiusUnity = strike._airstrikeRadius > 0f ? strike._airstrikeRadius : 80f * UnityPerNmi;
            float maxSearchUnity = Mathf.Max(radiusUnity, 90f * UnityPerNmi);

            if (vehicles != null)
            {
                foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
                {
                    ObjectBase candidate = kv.Key;
                    Vehicle v = kv.Value;
                    if (candidate == null || candidate.IsDestroyed || candidate._taskforce == null ||
                        candidate._taskforce == strike._ownTaskforce ||
                        strike._ownTaskforce.RelationshipTo(candidate._taskforce) != RelationsState.Hostile ||
                        v == null || !v.HasLiveTrack || !v.KnownUnityPosition.HasValue)
                    {
                        continue;
                    }

                    if (!(candidate is Vessel) && !(candidate is LandUnit))
                        continue;

                    if (!IsUnitActivelyEmittingSamOrFcr(candidate))
                        continue;

                    if (!string.IsNullOrEmpty(armAmmoName) && !shooter.DoesAmmoMatchTarget(armAmmoName, candidate, out _))
                        continue;

                    Vector3 knownPos = v.KnownUnityPosition.Value;
                    float targetDistUnity = (knownPos - Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile)).magnitude;
                    if (targetDistUnity > maxSearchUnity)
                        continue;

                    float dNm = Vector3.Distance(myPos, knownPos) * (1f / UnityPerNmi);
                    if (dNm < bestDistNm)
                    {
                        bestDistNm = dNm;
                        bestEmitter = candidate;
                        bestKnownPos = knownPos;
                        bestIdentified = v.Identified.Value;
                        bearingOnly = false;
                    }
                }
            }

            if (bestEmitter != null)
                return true;

            // Fallback to bearing-only RWR warning for pop-up/unplotted emitters (never peek hidden positions).
            if (AiObservationHelper.IsEwWarningActive && shooter is Aircraft ac)
            {
                List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
                warnings.Clear();
                EwWarningManager.CopyLiveRadarWarnings(ac, warnings);
                int bestRank = -1;
                float bestStrength = float.NegativeInfinity;
                for (int i = 0; i < warnings.Count; i++)
                {
                    RadarWarningSnapshot snap = warnings[i];
                    if (snap.State == WarningThreatState.None || !float.IsFinite(snap.TrueDisplayBearingDeg))
                        continue;

                    int rank = (int)snap.State;
                    if (rank > bestRank || (rank == bestRank && snap.Strength > bestStrength))
                    {
                        bestRank = rank;
                        bestStrength = snap.Strength;
                        bestRwrBearingDeg = snap.TrueDisplayBearingDeg;
                        bearingOnly = true;
                    }
                }
                warnings.Clear();
                if (bearingOnly)
                {
                    bestDistNm = AiSignatureAndDefenseMath.DefaultShipWezFallbackNm * 0.9f;
                    return true;
                }
            }

            return false;
        }

        internal static bool IsUnitActivelyEmittingSamOrFcr(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || unit._obp == null)
                return false;

            bool hasSamRole = unit.HasRole(ObjectBaseParameters.UnitRoles.SAM) ||
                              unit.HasRole(ObjectBaseParameters.UnitRoles.AAW) ||
                              unit.HasRole(ObjectBaseParameters.UnitRoles.Radar);

            var radars = unit._obp._targetingRadarSystems;
            if (radars != null)
            {
                for (int i = 0; i < radars.Count; i++)
                {
                    SensorSystemRadar r = radars[i];
                    if (r != null && AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(
                        r.IsOn.Value, r.Inoperable.Value, r.IsDestroyed, true, hasSamRole))
                    {
                        return true;
                    }
                }
            }

            var search = unit._obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r != null && AiSupportAndStrikeMath.IsActivelyEmittingSamOrFcr(
                        r.IsOn.Value, r.Inoperable.Value, r.IsDestroyed, false, hasSamRole))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool HasPlausibleSamThreat(AirStrike strike)
        {
            var vehicles = strike._ownTaskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return false;

            Vector3 tgtPos = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            float maxSearchUnity = Mathf.Max(strike._airstrikeRadius, 120f * UnityPerNmi);
            float maxSearchSq = maxSearchUnity * maxSearchUnity;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle v = kv.Value;
                if (c == null || c.IsDestroyed || v == null || (!v.HasLiveTrack && v.IsDormant.Value) || !v.KnownUnityPosition.HasValue ||
                    c._taskforce == null || strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                    continue;

                if ((v.KnownUnityPosition.Value - tgtPos).sqrMagnitude > maxSearchSq)
                    continue;

                if (c is LandUnit && (c.HasRole(ObjectBaseParameters.UnitRoles.SAM) || c.HasRole(ObjectBaseParameters.UnitRoles.Radar)))
                    return true;
                if (c is Vessel && c.HasRole(ObjectBaseParameters.UnitRoles.AAW))
                    return true;
            }
            return false;
        }

        private static bool IsEnemyAirThreatPlausible(AirStrike strike)
        {
            if (strike._initialTargets != null)
            {
                for (int i = 0; i < strike._initialTargets.Count; i++)
                {
                    ObjectBase t = strike._initialTargets[i];
                    if (t == null) continue;
                    if (t.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                        t.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                        t.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                        t.HasRole(ObjectBaseParameters.UnitRoles.Airfield))
                    {
                        return true;
                    }
                }
            }

            var vehicles = strike._ownTaskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return false;

            Vector3 tgtPos = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            float maxSearchUnity = Mathf.Max(strike._airstrikeRadius, 180f * UnityPerNmi);
            float maxSearchSq = maxSearchUnity * maxSearchUnity;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle v = kv.Value;
                if (c == null || c.IsDestroyed || v == null || (!v.HasLiveTrack && v.IsDormant.Value) || !v.KnownUnityPosition.HasValue ||
                    c._taskforce == null || strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                    continue;

                if ((v.KnownUnityPosition.Value - tgtPos).sqrMagnitude > maxSearchSq)
                    continue;

                if (c is Aircraft ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.Carrier) ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.CVL) ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.CVS) ||
                    c.HasRole(ObjectBaseParameters.UnitRoles.Airfield))
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool HasOperableOffensiveJammer(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null)
                return false;

            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null)
                    continue;
                ECMParameters.ECMType t = e._ecm._ep._type;
                if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                    return true;
            }
            return false;
        }

        private static void ActivateOffensiveJamming(ObjectBase unit, ObjectBase emitter, GeoPosition targetGeo)
        {
            if (unit == null || unit._weaponStatus == ObjectBase.WeaponStatus.Hold)
                return;

            var ecms = unit._obp?._ecmSystems;
            if (ecms != null)
            {
                for (int i = 0; i < ecms.Count; i++)
                {
                    SensorSystemECM e = ecms[i];
                    if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null)
                        continue;
                    ECMParameters.ECMType t = e._ecm._ep._type;
                    if (t != ECMParameters.ECMType.Offensive && t != ECMParameters.ECMType.Universal)
                        continue;

                    if (!e.IsOn.Value)
                        e.IsOn.Value = true;
                    if (emitter != null && !emitter.IsDestroyed && e._associatedTarget == null && !e._geoPositionTargeted)
                    {
                        e._associatedTarget = emitter;
                        e.Jams.Value = true;
                    }
                }
            }

            if (unit.CurrentOrder?.Value == null || unit.CurrentOrder.Value.OrderType != Order.Type.Jam)
            {
                unit.setOrder(Order.Type.Jam, targetGeo, displayOrderText: false);
            }
        }

        private static bool HasAvailableArmLoadoutOnBases(AirStrike strike)
        {
            if (strike?._participatingAirBases == null)
                return false;
            for (int i = 0; i < strike._participatingAirBases.Count; i++)
            {
                ObjectBase ab = strike._participatingAirBases[i];
                FlightDeck deck = ab?._obp?._flightDeck;
                if (ab == null || ab.IsDestroyed || deck?._vehiclesOnBoard == null)
                    continue;
                deck.UpdateLoadoutsAvailability();
                for (int v = 0; v < deck._vehiclesOnBoard.Count; v++)
                {
                    VehicleTypeOnBoard vtob = deck._vehiclesOnBoard[v];
                    if (vtob == null || vtob._objectType != ObjectBase.ObjectType.Aircraft ||
                        vtob._type == VehicleType.Helicopter || vtob.Numbers < 1 || vtob.Loadouts == null)
                        continue;
                    if ((vtob._isVeryLarge && !strike._allowVeryLarge) ||
                        (vtob._isLarge && !strike._allowLarge) ||
                        (!vtob._isLarge && !strike._allowSmall))
                        continue;
                    if (vtob._permittedUsages != null && vtob._permittedUsages.Count > 0 &&
                        (vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.None) ||
                         (!vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.All) &&
                          !vtob._permittedUsages.Contains(VehicleTypeOnBoard.PermittedUsage.Airstrike))))
                        continue;
                    for (int l = 0; l < vtob.Loadouts.Count; l++)
                    {
                        Loadout ld = vtob.Loadouts[l];
                        if (ld != null && ld.Available.Value >= 1 &&
                            AirOpsCapAndAlertMath.IsSeadLoadoutCapable(ld._loadoutCapabilities._hasARM))
                            return true;
                    }
                }
            }
            return false;
        }

        private static Loadout SelectBestEscortLoadout(VehicleTypeOnBoard vtob, bool isDark)
        {
            Loadout best = null;
            float bestRange = -1f;
            bool bestPureAa = false;

            bool hasFighterRole = vtob._unitRoles != null && vtob._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Fighter);
            if (!hasFighterRole)
                return null;

            for (int i = 0; i < vtob.Loadouts.Count; i++)
            {
                Loadout l = vtob.Loadouts[i];
                if (l == null || l.Available.Value < 1 ||
                    !AirOpsCapAndAlertMath.IsPureFighterRoleAndLoadout(true, l.Name) ||
                    !l._loadoutCapabilities.HasAAM)
                    continue;

                if (isDark)
                {
                    IniHandler ini = l.OwnerIni ?? Utils.GetSOP("aircraft", vtob._fileName)?._ini;
                    if (!LoadoutSummary.HasNightCapableSensors(ini, l.Name, airTargets: true))
                        continue;
                }

                bool pureAa = !l._loadoutCapabilities.CanStrike;
                float range = l._loadoutCapabilities._totalAAMRange;
                if (best == null || (pureAa && !bestPureAa) || (pureAa == bestPureAa && range > bestRange))
                {
                    best = l;
                    bestPureAa = pureAa;
                    bestRange = range;
                }
            }
            return best;
        }

        private static Squadron FindAvailableSquadron(VehicleTypeOnBoard vtob)
        {
            if (vtob.Squadrons == null)
                return null;
            for (int i = 0; i < vtob.Squadrons.Count; i++)
            {
                Squadron sq = vtob.Squadrons[i];
                if (sq != null && sq.Numbers >= 1)
                    return sq;
            }
            return null;
        }

        private static void FindNearestHostileAirThreats(
            AirStrike strike,
            ObjectBase leader,
            float maxRangeNm,
            List<ObjectBase> into)
        {
            into.Clear();
            var vehicles = strike._ownTaskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return;

            float maxUnitySq = (maxRangeNm * UnityPerNmi) * (maxRangeNm * UnityPerNmi);
            Vector3 leaderPos = leader.transform.position;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle v = kv.Value;
                if (c == null || c.IsDestroyed || v == null || !v.HasLiveTrack || !v.KnownUnityPosition.HasValue ||
                    c._taskforce == null || strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                    continue;

                if (c._type != ObjectBase.ObjectType.Aircraft && c._type != ObjectBase.ObjectType.Helicopter)
                    continue;

                float dSq = (v.KnownUnityPosition.Value - leaderPos).sqrMagnitude;
                if (dSq <= maxUnitySq)
                    into.Add(c);
            }
        }

        private static int CountRemainingArms(ObjectBase unit, out string bestAmmoName)
        {
            return CountRemainingArms(unit, out bestAmmoName, out _);
        }

        private static int CountRemainingArms(ObjectBase unit, out string bestAmmoName, out float bestRangeNm)
        {
            bestAmmoName = null;
            bestRangeNm = 0f;
            float bestRange = -1f;
            int total = 0;
            if (unit?.AmmunitionAmountDictionary == null)
                return 0;

            foreach (KeyValuePair<string, int> kv in unit.AmmunitionAmountDictionary)
            {
                if (kv.Value <= 0)
                    continue;
                Ammunition ammo = unit.getAmmunitionByName(kv.Key);
                AmmunitionParameters ap = ammo?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;
                bool isArm = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                             ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                             ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                if (!isArm)
                    continue;

                total += kv.Value;
                if (ap._launchRangesInUnity.y > bestRange)
                {
                    bestRange = ap._launchRangesInUnity.y;
                    bestAmmoName = kv.Key;
                    bestRangeNm = bestRange * (1f / UnityPerNmi);
                }
            }
            return total;
        }

        private static bool HasPendingArmTask(ObjectBase unit)
        {
            if (unit?._currentEngageTasks == null)
                return false;
            for (int i = 0; i < unit._currentEngageTasks.Count; i++)
            {
                EngageTask task = unit._currentEngageTasks[i];
                if (task?._ammunition?._ap == null)
                    continue;
                AmmunitionParameters ap = task._ammunition._ap;
                if (ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                    ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                    ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming)
                {
                    return true;
                }
            }
            return false;
        }

        private static float GetMaxArmRangeNm(AirStrike strike, out string bestAmmo)
        {
            bestAmmo = null;
            float maxUnity = 0f;
            if (strike._attackAircraft == null)
                return 0f;

            for (int i = 0; i < strike._attackAircraft.Count; i++)
            {
                ObjectBase unit = strike._attackAircraft[i];
                if (unit == null || unit.IsDestroyed || unit.AmmunitionAmountDictionary == null)
                    continue;
                foreach (KeyValuePair<string, int> kv in unit.AmmunitionAmountDictionary)
                {
                    if (kv.Value <= 0)
                        continue;
                    AmmunitionParameters ap = unit.getAmmunitionByName(kv.Key)?._ap;
                    if (ap == null || ap._type != Ammunition.Type.Missile)
                        continue;
                    bool isArm = ap._guidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._landAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming ||
                                 ap._vesselAttackGuidanceType == AmmunitionParameters.GuidanceType.AntiRadiationHoming;
                    if (isArm && ap._launchRangesInUnity.y > maxUnity)
                    {
                        maxUnity = ap._launchRangesInUnity.y;
                        bestAmmo = kv.Key;
                    }
                }
            }
            return maxUnity * (1f / UnityPerNmi);
        }

        private static float EstimateTargetAreaSamWezNm(AirStrike strike)
        {
            float worstWezNm = AiSignatureAndDefenseMath.DefaultShipWezFallbackNm;
            var vehicles = strike._ownTaskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return worstWezNm;

            Vector3 tgtPos = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            float searchUnity = Mathf.Max(strike._airstrikeRadius, 60f * UnityPerNmi);
            float found = 0f;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle v = kv.Value;
                if (c == null || c.IsDestroyed || v == null || !v.HasLiveTrack || !v.KnownUnityPosition.HasValue ||
                    c._taskforce == null || strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                    continue;

                if (!(c is Vessel) && !(c is LandUnit))
                    continue;

                if (Vector3.Distance(v.KnownUnityPosition.Value, tgtPos) > searchUnity)
                    continue;

                float catNm = v.Identified.Value ? ReadStaticSamMaxRangeNm(c) : 0f;
                float est = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(v.Identified.Value, c is Vessel, catNm);
                if (est > found)
                    found = est;
            }
            return found > 0f ? found : worstWezNm;
        }

        internal static float ReadStaticSamMaxRangeNm(ObjectBase identifiedTarget)
        {
            if (identifiedTarget == null || (!(identifiedTarget is Vessel) && !(identifiedTarget is LandUnit)))
                return 0f;

            float maxNm = 0f;

            // 1. Static catalog ammo types present on the identified platform (keys only — never read live counts).
            if (identifiedTarget.AmmunitionAmountDictionary != null)
            {
                foreach (string ammoName in identifiedTarget.AmmunitionAmountDictionary.Keys)
                {
                    if (string.IsNullOrEmpty(ammoName))
                        continue;
                    AmmunitionParameters ap = identifiedTarget.getAmmunitionByName(ammoName)?._ap;
                    if (ap == null || ap._type != Ammunition.Type.Missile)
                        continue;
                    bool isSam = ap._targetType == Ammunition.Target.AAW ||
                                 (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
                    if (!isSam)
                        continue;
                    float rangeNm = (float.IsFinite(ap._maxLaunchRangeInMiles) && ap._maxLaunchRangeInMiles > 0f)
                        ? ap._maxLaunchRangeInMiles
                        : ap._launchRangesInUnity.y * (1f / UnityPerNmi);
                    // Exclude exo-atmospheric BMD/ABM interceptors (e.g., 1,500 nm SM-3) from air-defense SAM umbrellas.
                    if (!float.IsFinite(rangeNm) || ap._typicalTargetAlt > 120000f || rangeNm > 300f)
                        continue;
                    if (rangeNm > maxNm)
                        maxNm = rangeNm;
                }
            }

            if (maxNm > 0f)
                return maxNm;

            // 2. Fallback to preloaded launcher weapons (non-VLS rail/box launchers).
            var launchers = identifiedTarget._obp?._launcherWeapons;
            if (launchers == null)
                return 0f;

            for (int i = 0; i < launchers.Count; i++)
            {
                AmmunitionParameters ap = launchers[i]?._ammunitionOnWeapon?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;
                bool isSam = ap._targetType == Ammunition.Target.AAW ||
                             (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
                if (isSam && ap._typicalTargetAlt <= 120000f &&
                    float.IsFinite(ap._maxLaunchRangeInMiles) && ap._maxLaunchRangeInMiles <= 300f &&
                    ap._maxLaunchRangeInMiles > maxNm)
                    maxNm = ap._maxLaunchRangeInMiles;
            }
            return maxNm;
        }

        private static bool IsUnitLowFuelOrBingo(ObjectBase unit)
        {
            if (unit is Aircraft ac)
            {
                if (ac._unlimitedFuel)
                    return false;
                if (ac.RangeOnMap.Value < 0.1f)
                    return true;
                IState cur = ac.StateMachine?.CurrentState;
                return cur is BingoFuel;
            }
            return false;
        }

        private static float ComputeApproachHeadingDeg(AirStrike strike)
        {
            if (strike._participatingAirBases != null && strike._participatingAirBases.Count > 0 &&
                strike._participatingAirBases[0] != null)
            {
                return strike._participatingAirBases[0]._geoPosition.HeadingToPosition(strike._targetGeoPos);
            }
            if (strike._attackAircraft != null && strike._attackAircraft.Count > 0 &&
                strike._attackAircraft[0] != null)
            {
                return strike._attackAircraft[0]._geoPosition.HeadingToPosition(strike._targetGeoPos);
            }
            return 0f;
        }
    }
}
