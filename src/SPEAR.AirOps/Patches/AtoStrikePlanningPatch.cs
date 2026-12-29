#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using AirStrikeStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// AI-only ATO strike planning hooks:
    /// - Replaces AI.CheckAirstrikeLaunch() hardcoded 300 nmi cap, line 1851 break bug, and flat Bomb/2400s logic.
    /// - Tags mission-scripted Trigger.CreateAirStrike raids and persists IsScripted/IsAtoPlanned across save/load.
    /// - Fixes AirStrike.GetMaxAirDefenseRangeCoveringTargetNM() FoW leak (_listOfAllObjects -> PlottingTable.LocalVehicles).
    /// </summary>
    [HarmonyPatch]
    internal static class AtoStrikePlanningPatch
    {
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            CreateFieldRef<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, double> RefAirstrikeAllowedTime =
            CreateFieldRef<AI, double>("_airstrikeAllowedTime");
        private static readonly AccessTools.FieldRef<AssembleAndDepart, AirStrike> RefAssembleAirStrike =
            CreateFieldRef<AssembleAndDepart, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<AssigningAircraft, AirStrike> RefAssigningAirStrike =
            CreateFieldRef<AssigningAircraft, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<WaitForSupportStrike, AirStrike> RefWaitSupportAirStrike =
            CreateFieldRef<WaitForSupportStrike, AirStrike>("_airStrike");

        private static bool _inScriptedTriggerCreate;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        [HarmonyPatch(typeof(AI), "CheckAirstrikeLaunch")]
        [HarmonyPrefix]
        private static bool CheckAirstrikeLaunchPrefix(AI __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAiBaseObject == null || RefAirstrikeAllowedTime == null)
                return true;

            ObjectBase airbase = RefAiBaseObject(__instance);
            if (airbase == null || airbase.IsDestroyed || airbase._taskforce == null || airbase._obp?._flightDeck == null)
                return true;

            // Never override player-controlled carriers/airbases.
            if (airbase._taskforce == Globals._playerTaskforce)
                return true;

            double now = GameTime.missionElapsedTime;
            if (now < RefAirstrikeAllowedTime(__instance))
                return false;

            if (AirOpsAtoCoordinator.EvaluateAndPlanStrike(airbase, out double nextAllowedTime))
            {
                RefAirstrikeAllowedTime(__instance) = nextAllowedTime;
                return false;
            }

            return true;
        }

        [HarmonyPatch(typeof(Trigger), "CreateAirStrike", new[] { typeof(List<ObjectBase>) })]
        [HarmonyPrefix]
        private static void TriggerCreateAirStrikePrefix()
        {
            if (AirOpsPlugin.IsActive)
                _inScriptedTriggerCreate = true;
        }

        [HarmonyPatch(typeof(Trigger), "CreateAirStrike", new[] { typeof(List<ObjectBase>) })]
        [HarmonyFinalizer]
        private static Exception TriggerCreateAirStrikeFinalizer(Exception __exception)
        {
            _inScriptedTriggerCreate = false;
            return __exception;
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.init))]
        [HarmonyPrefix]
        private static void AirStrikeInitPrefix(AirStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            if (_inScriptedTriggerCreate || AirOpsRuntimeState.IsScriptedStrike(__instance))
                AirOpsRuntimeState.MarkScripted(__instance);
        }

        [HarmonyPatch(typeof(AirStrike), "GetMaxAirDefenseRangeCoveringTargetNM")]
        [HarmonyPrefix]
        private static bool GetMaxAirDefenseRangeCoveringTargetNMPrefix(AirStrike __instance, ref float __result)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return true;

            // Apply FoW plotting-table scan to dynamic non-scripted AI strikes only.
            if (__instance._ownTaskforce == null || __instance._ownTaskforce == Globals._playerTaskforce ||
                AirOpsRuntimeState.IsScriptedStrike(__instance))
            {
                return true;
            }

            PlottingTable table = __instance._ownTaskforce.PlottingTable;
            if (table?.LocalVehicles == null)
            {
                __result = 0f;
                return false;
            }

            float maxSamNm = 0f;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null || track.IsDormant.Value || !track.IsClassified)
                    continue;
                if (candidate._taskforce == null || candidate._taskforce == __instance._ownTaskforce ||
                    __instance._ownTaskforce.RelationshipTo(candidate._taskforce) != RelationsState.Hostile)
                    continue;

                float rangeNm = 0f;
                if (track.Identified.Value)
                {
                    rangeNm = ReadMaxAirDefenseRangeNM(candidate);
                }
                else if (candidate is LandUnit || (candidate is Vessel v && !(v.VP != null && v.VP._isCivilian)))
                {
                    // Conservative FoW estimate for unidentified hostile warships/land installations.
                    rangeNm = AirOpsStrikePlanMath.MediumSamFallbackRangeNm;
                }

                if (rangeNm <= 0f)
                    continue;

                float distNm = (float)candidate._geoPosition.GetDistance(__instance._targetGeoPos) * AirOpsReachMath.NmiPerUnity;
                if (distNm <= rangeNm && rangeNm > maxSamNm)
                    maxSamNm = rangeNm;
            }

            __result = maxSamNm;
            return false;
        }

        [HarmonyPatch(typeof(WaitForSupportStrike), nameof(WaitForSupportStrike.onEnter))]
        [HarmonyPostfix]
        private static void WaitForSupportStrikeOnEnterPostfix(WaitForSupportStrike __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefWaitSupportAirStrike == null)
                return;

            AirStrike strike = RefWaitSupportAirStrike(__instance);
            if (strike == null || strike._loadedFromSave || strike._isSupportingAirstrike)
                return;
            if (strike._type != AirStrike.Type.SEAD)
                return;
            if (strike._ownTaskforce == null || strike._ownTaskforce == Globals._playerTaskforce ||
                AirOpsRuntimeState.IsScriptedStrike(strike))
            {
                return;
            }

            if (strike._supportingAirstrikes != null)
            {
                for (int i = 0; i < strike._supportingAirstrikes.Count; i++)
                {
                    if (strike._supportingAirstrikes[i]?._type == AirStrike.Type.Jam)
                        return;
                }
            }

            if (!HasPlausibleAreaSamThreat(strike))
                return;

            int availableEw = CountAvailableEwAircraftOnBases(strike);
            if (availableEw < 1)
                return;

            int additional = availableEw >= 2 ? 1 : 0;
            __instance.CreateSupportAirStrike(AirStrike.Type.Jam, additional);
            AirOpsPlugin.Log?.LogInfo(
                $"[AirOps] AirStrike {strike._id} (SEAD): attaching Type.Jam support ({additional + 1} EW aircraft requested, {availableEw} available).");
        }

        [HarmonyPatch(typeof(AssigningAircraft), nameof(AssigningAircraft.onEnter))]
        [HarmonyPostfix]
        private static void AssigningAircraftOnEnterPostfix(AssigningAircraft __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssigningAirStrike == null)
                return;

            AirStrike strike = RefAssigningAirStrike(__instance);
            if (strike == null || strike._loadedFromSave)
                return;

            if (strike._type == AirStrike.Type.SEAD)
            {
                if (AirOpsRuntimeState.TryGetRequestedSeadAircraft(strike, out int requested) &&
                    requested > strike._airstrikeVehiclesToLaunch)
                {
                    int capped = requested <= strike._maxVehicles ? requested : strike._maxVehicles;
                    if (capped > strike._airstrikeVehiclesToLaunch)
                        strike._airstrikeVehiclesToLaunch = capped;
                }
            }
            else if (strike._type == AirStrike.Type.Jam && strike._parentAirStrike?._type == AirStrike.Type.SEAD)
            {
                int availableEw = CountAvailableEwAircraftOnBases(strike);
                if (availableEw >= 1 && strike._airstrikeVehiclesToLaunch > availableEw)
                    strike._airstrikeVehiclesToLaunch = availableEw;
            }
        }

        [HarmonyPatch(typeof(AssembleAndDepart), nameof(AssembleAndDepart.onExit))]
        [HarmonyPostfix]
        private static void AssembleAndDepartOnExitPostfix(AssembleAndDepart __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || RefAssembleAirStrike == null)
                return;

            AirStrike strike = RefAssembleAirStrike(__instance);
            if (strike != null && AirOpsRuntimeState.StrikeRequiresTanker(strike))
                AirOpsAtoCoordinator.EnableTankerRelianceOnStrike(strike);
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.SaveStateToFile))]
        [HarmonyPostfix]
        private static void SaveStateToFilePostfix(AirStrike __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null)
                return;

            bool isScripted = AirOpsRuntimeState.IsScriptedStrike(__instance);
            bool isAtoPlanned = !isScripted && AirOpsRuntimeState.IsAtoPlannedStrike(__instance);
            bool requiresTanker = isAtoPlanned && AirOpsRuntimeState.StrikeRequiresTanker(__instance);
            if (isScripted)
                ini.writeValue(sectionName, "AirOpsIsScripted", true);
            if (isAtoPlanned)
                ini.writeValue(sectionName, "AirOpsIsAtoPlanned", true);
            if (requiresTanker)
                ini.writeValue(sectionName, "AirOpsRequiresTanker", true);
        }

        [HarmonyPatch(typeof(AirStrike), nameof(AirStrike.LoadStateFromFile))]
        [HarmonyPostfix]
        private static void LoadStateFromFilePostfix(AirStrike __instance, IniHandler ini, string sectionName)
        {
            if (__instance == null || ini == null)
                return;

            bool isScripted = ini.readValue(sectionName, "AirOpsIsScripted", false);
            bool isAtoPlanned = ini.readValue(sectionName, "AirOpsIsAtoPlanned", false);
            bool requiresTanker = ini.readValue(sectionName, "AirOpsRequiresTanker", false);
            if (isScripted || AirOpsRuntimeState.IsScriptedStrike(__instance))
                AirOpsRuntimeState.MarkScripted(__instance);
            else if (isAtoPlanned)
                AirOpsRuntimeState.MarkAtoPlanned(__instance, requiresTanker, reason: "loaded");
        }

        private static bool HasPlausibleAreaSamThreat(AirStrike strike)
        {
            PlottingTable table = strike?._ownTaskforce?.PlottingTable;
            if (table?.LocalVehicles == null)
                return false;

            float searchRangeUnity = Math.Max(strike._airstrikeRadius, 120f * AirOpsReachMath.UnityPerNmi);
            float searchRangeSq = searchRangeUnity * searchRangeUnity;
            UnityEngine.Vector3 tgtUnity = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in table.LocalVehicles)
            {
                ObjectBase candidate = kv.Key;
                Vehicle track = kv.Value;
                if (candidate == null || candidate.IsDestroyed || track == null || track.IsDormant.Value || !track.IsClassified ||
                    !track.KnownUnityPosition.HasValue)
                    continue;
                if (candidate._taskforce == null || candidate._taskforce == strike._ownTaskforce ||
                    strike._ownTaskforce.RelationshipTo(candidate._taskforce) != RelationsState.Hostile)
                    continue;

                if ((track.KnownUnityPosition.Value - tgtUnity).sqrMagnitude > searchRangeSq)
                    continue;

                AirOpsSamThreatTier tier;
                if (track.Identified.Value)
                {
                    float rangeNm = ReadMaxAirDefenseRangeNM(candidate);
                    tier = AirOpsStrikePlanMath.ClassifySamRangeNm(rangeNm);
                }
                else
                {
                    bool isCivilian = candidate is Vessel v && v.VP != null && v.VP._isCivilian;
                    tier = AirOpsStrikePlanMath.ClassifyContactSamTier(
                        isIdentified: false, isClassified: true, isCivilianOrAuxiliary: isCivilian, identifiedMaxSamRangeNm: 0f);
                }

                if (tier >= AirOpsSamThreatTier.MediumAreaSam)
                    return true;
            }
            return false;
        }

        private static int CountAvailableEwAircraftOnBases(AirStrike strike)
        {
            if (strike?._participatingAirBases == null)
                return 0;

            int total = 0;
            for (int i = 0; i < strike._participatingAirBases.Count; i++)
            {
                ObjectBase ab = strike._participatingAirBases[i];
                if (ab == null || ab.IsDestroyed)
                    continue;
                List<(VehicleTypeOnBoard, int)> list = ab.FlightDeckGetUnitAndNumberForLoadout(
                    "EW", VehicleTypeOnBoard.PermittedUsage.Airstrike,
                    strike._allowLarge, strike._allowSmall, strike._allowVeryLarge);
                if (list == null)
                    continue;
                for (int j = 0; j < list.Count; j++)
                {
                    if (list[j].Item2 > 0)
                        total += list[j].Item2;
                }
            }
            return total;
        }

        private static float ReadMaxAirDefenseRangeNM(ObjectBase obj)
        {
            if (obj?.AmmunitionAmountDictionary == null)
                return 0f;

            float maxUnity = 0f;
            foreach (KeyValuePair<string, int> kv in obj.AmmunitionAmountDictionary)
            {
                if (kv.Value < 1)
                    continue;
                Ammunition ammo = obj.getAmmunitionByName(kv.Key);
                if (ammo?._ap != null && ammo._ap._type == Ammunition.Type.Missile &&
                    (ammo._ap._targetType == Ammunition.Target.AAW || ammo._ap._secondaryTargetType == Ammunition.Target.AAW) &&
                    ammo._ap._launchRangesInUnity.y > maxUnity)
                {
                    maxUnity = ammo._ap._launchRangesInUnity.y;
                }
            }
            return maxUnity * AirOpsReachMath.NmiPerUnity;
        }
    }
}
