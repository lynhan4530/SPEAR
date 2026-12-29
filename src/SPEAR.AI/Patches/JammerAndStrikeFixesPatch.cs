#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AirStrikeStates;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Replaces JammerAttack's hardcoded 20 nmi suicide orbit and / (Count - 1) division bug
    /// with Wave 3B's shared standoff WEZ math; filters AssigningAircraft, BombingRun, and
    /// MissileAttack radius scans through PlottingTable.LocalVehicles (preserving _initialTargets);
    /// removes duplicate AutoAttackByClick in BombingRun.BeginAttack; fixes MissileAttack's
    /// MajorStdDev 4-sigma uncertainty check; and fixes GetClosestIntersectionDistance double-subtraction.
    /// Zero allocations on hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class JammerAndStrikeFixesPatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float FeetToUnityY = 0.00453571f;
        private const float JammerStandbyAltFt = 25000f;
        private const float MetersToNmiMagic = 0.0005399568f;
        private const float DefaultFallbackJammerMaxRangeNm = 60f;
        private const float StandoffToleranceNm = 8.0f;

        private static readonly AccessTools.FieldRef<JammerAttack, AirStrike> RefJammerAirStrike =
            CreateFieldRef<JammerAttack, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<JammerAttack, float> RefJammerArcSize =
            CreateFieldRef<JammerAttack, float>("_arcSize");
        private static readonly AccessTools.FieldRef<JammerAttack, float> RefJammerHeading =
            CreateFieldRef<JammerAttack, float>("_heading");

        private static readonly FieldInfo FieldAllObjects =
            AccessTools.Field(typeof(ObjectsManager), "_listOfAllObjects");
        private static readonly FieldInfo FieldPrepAirStrike =
            AccessTools.Field(typeof(PreparationStateBase), "_airStrike");
        private static readonly FieldInfo FieldBombAirStrike =
            AccessTools.Field(typeof(BombingRun), "_airStrike");
        private static readonly FieldInfo FieldMissileAirStrike =
            AccessTools.Field(typeof(MissileAttack), "_airStrike");
        private static readonly FieldInfo FieldMajorStdDev =
            AccessTools.Field(typeof(PositionEigpairs), nameof(PositionEigpairs.MajorStdDev));
        private static readonly MethodInfo MethodAutoAttackByClick =
            AccessTools.Method(typeof(AI), nameof(AI.AutoAttackByClick), new[]
            {
                typeof(ObjectBase), typeof(Ammunition.Type), typeof(bool), typeof(int), typeof(bool), typeof(bool)
            });
        private static readonly MethodInfo HelperGetPlottedObjects =
            AccessTools.Method(typeof(JammerAndStrikeFixesPatch), nameof(GetPlottedObjectsForStrike));
        private static readonly MethodInfo HelperEvalTmaNm =
            AccessTools.Method(typeof(JammerAndStrikeFixesPatch), nameof(EvaluateTmaUncertaintyNm));

        internal static bool FogOfWarAssigningMatched;
        internal static bool FogOfWarBombingMatched;
        internal static bool FogOfWarMissileMatched;
        internal static bool MissileTmaFormulaMatched;
        internal static int BombingDuplicateRemovedCount;

        private static readonly List<ObjectBase> _scratchPlottedObjects = new List<ObjectBase>(64);

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _scratchPlottedObjects.Clear();
        }

        // -----------------------------------------------------------------
        // 1. JammerAttack.UpdateAttack (standoff WEZ math + Count==1 fix)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(JammerAttack), "UpdateAttack")]
        [HarmonyPrefix]
        private static bool JammerUpdateAttackPrefix(JammerAttack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefJammerAirStrike == null)
                return true;

            AirStrike strike = RefJammerAirStrike(__instance);
            List<ObjectBase> jammers = __instance._jammerAircraft;
            if (strike == null || jammers == null)
                return true;

            for (int i = jammers.Count - 1; i >= 0; i--)
            {
                if (jammers[i] == null || jammers[i].IsDestroyed)
                    jammers.RemoveAt(i);
            }

            if (jammers.Count == 0)
            {
                strike.Finish();
                return false;
            }

            float arcSize = RefJammerArcSize != null ? RefJammerArcSize(__instance) : AiSupportAndStrikeMath.DefaultJammerArcWideDeg;
            float approachHeading = RefJammerHeading != null ? RefJammerHeading(__instance) : 0f;

            // Strict fog-of-war WEZ estimate from PlottingTable only.
            float estSamWezNm = EstimateWorstPlottedSamWezNm(strike, out bool hasLiveThreat, out ObjectBase closestThreat, out float threatDistFallbackNm);
            int count = jammers.Count;

            for (int i = 0; i < count; i++)
            {
                ObjectBase jammer = jammers[i];
                if (jammer == null || jammer.IsDestroyed || jammer._playerCommandOverride)
                    continue;

                float jammerMaxRangeNm = ReadPrimaryOffensiveEcmMaxRangeNm(jammer);
                bool hasRwrLock = false;
                if (jammer is Aircraft ac)
                {
                    if (ac.StateMachine?.CurrentState is AircraftStates.AdvancedMissileEvasion)
                        continue;
                    hasRwrLock = HasActiveRwrLockOrLaunch(ac);
                }

                float distToTargetNm = (float)jammer._geoPosition.GetDistance(strike._targetGeoPos) / UnityPerNmi;
                float evalDistNm = hasLiveThreat ? threatDistFallbackNm : distToTargetNm;
                if (closestThreat != null)
                {
                    Vehicle v = closestThreat.GetMapVehicle(strike._ownTaskforce);
                    if (v != null && v.HasLiveTrack && v.KnownUnityPosition.HasValue)
                    {
                        evalDistNm = Vector3.Distance(jammer.transform.position, v.KnownUnityPosition.Value) / UnityPerNmi;
                    }
                }

                EwStandoffDecision decision = AiSupportAndStrikeMath.ComputeJammerOrbitDecision(
                    hasRwrLock, evalDistNm, estSamWezNm, jammerMaxRangeNm);

                // Coordinate cleanly with EwStandoffAndAntiArmPatch: if already in an active racetrack
                // and safely outside WEZ (no emergency pullback), keep its racetrack undisturbed.
                if (jammer is Aircraft jamAc)
                {
                    if (EwRacetrackManager.TryGetConfig(jamAc, out RacetrackGroupConfig cfg) &&
                        cfg != null && cfg.IsGroupActiveInRacetrack &&
                        decision.Action == EwStandoffAction.Hold &&
                        !hasRwrLock &&
                        evalDistNm >= estSamWezNm + 4.0f)
                    {
                        jammer.CeaseFire(report: false);
                        jammer.setOrder(Order.Type.Jam, strike._targetGeoPos, displayOrderText: true);
                        continue;
                    }
                }

                // Safe bearing calculation (never divides by Count - 1 when Count == 1).
                float orbitBearingDeg = AiSupportAndStrikeMath.ComputeJammerArcBearingDeg(i, count, approachHeading, arcSize);
                GeoPosition orbitPos = strike._targetGeoPos.GeoOffsetByDistanceOnHeading(
                    decision.DesiredStandoffNm, orbitBearingDeg);
                orbitPos._height = JammerStandbyAltFt * FeetToUnityY;

                // Only replace waypoints if none exist, under RWR threat, or outside the desired standoff band.
                float distToOrbitNm = (float)jammer._geoPosition.GetDistance(orbitPos) / UnityPerNmi;
                if (jammer.GetNumberOfWaypoints() == 0 ||
                    decision.Action == EwStandoffAction.EmergencyPullback ||
                    distToOrbitNm > StandoffToleranceNm)
                {
                    jammer.RemoveWaypoints();
                    jammer.setWaypointTask(orbitPos, "WP_Transition_JammerWP");
                }

                jammer.CeaseFire(report: false);
                jammer.setOrder(Order.Type.Jam, strike._targetGeoPos, displayOrderText: true);
            }

            return false;
        }

        // -----------------------------------------------------------------
        // 2. Fog-of-war parity transpilers for AssigningAircraft, BombingRun, MissileAttack
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AssigningAircraft), nameof(AssigningAircraft.onEnter))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AssigningAircraftFogOfWarTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceAllObjectsScanList(instructions, FieldPrepAirStrike, "AssigningAircraft.onEnter", out FogOfWarAssigningMatched);
        }

        [HarmonyPatch(typeof(BombingRun), nameof(BombingRun.onUpdate))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> BombingRunFogOfWarTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceAllObjectsScanList(instructions, FieldBombAirStrike, "BombingRun.onUpdate", out FogOfWarBombingMatched);
        }

        [HarmonyPatch(typeof(MissileAttack), nameof(MissileAttack.onUpdate))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> MissileAttackTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = ReplaceAllObjectsScanList(instructions, FieldMissileAirStrike, "MissileAttack.onUpdate", out FogOfWarMissileMatched);

            // Fix MissileAttack's raw MajorStdDev * 0.0005399568f > 20f check to match BombingRun.cs (4-sigma * sqrt(KField)).
            bool patchedTma = false;
            for (int i = 0; i <= list.Count - 4; i++)
            {
                if (list[i].opcode == OpCodes.Ldfld && Equals(list[i].operand, FieldMajorStdDev) &&
                    list[i + 1].opcode == OpCodes.Conv_R4 &&
                    list[i + 2].opcode == OpCodes.Ldc_R4 &&
                    list[i + 2].operand is float f && Mathf.Abs(f - MetersToNmiMagic) < 1e-6f &&
                    list[i + 3].opcode == OpCodes.Mul)
                {
                    list[i + 1] = new CodeInstruction(OpCodes.Call, HelperEvalTmaNm);
                    list[i + 2] = new CodeInstruction(OpCodes.Nop);
                    list[i + 3] = new CodeInstruction(OpCodes.Nop);
                    patchedTma = true;
                    break;
                }
            }

            MissileTmaFormulaMatched = patchedTma;
            if (!patchedTma && AiPlugin.Log != null)
                AiPlugin.Log.LogWarning("[AI] MissileAttack.onUpdate transpiler: MajorStdDev pattern not matched; leaving vanilla check intact.");

            return list;
        }

        private static List<CodeInstruction> ReplaceAllObjectsScanList(
            IEnumerable<CodeInstruction> instructions,
            FieldInfo strikeField,
            string label,
            out bool replaced)
        {
            var list = new List<CodeInstruction>(instructions);
            replaced = false;
            if (FieldAllObjects == null || strikeField == null || HelperGetPlottedObjects == null)
                return list;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].opcode == OpCodes.Ldfld && Equals(list[i].operand, FieldAllObjects))
                {
                    // Replace ObjectsManager._listOfAllObjects with plotted-track list (zero-GC scratch buffer).
                    // Mutate in place so branch labels and exception blocks stay attached to this instruction.
                    list[i].opcode = OpCodes.Pop;
                    list[i].operand = null;
                    list.Insert(i + 1, new CodeInstruction(OpCodes.Ldarg_0));
                    list.Insert(i + 2, new CodeInstruction(OpCodes.Ldfld, strikeField));
                    list.Insert(i + 3, new CodeInstruction(OpCodes.Call, HelperGetPlottedObjects));
                    replaced = true;
                }
            }

            if (!replaced && AiPlugin.Log != null)
                AiPlugin.Log.LogWarning($"[AI] {label} transpiler: _listOfAllObjects pattern not matched.");

            return list;
        }

        private static List<ObjectBase> GetPlottedObjectsForStrike(AirStrike strike)
        {
            _scratchPlottedObjects.Clear();
            if (!AiPlugin.IsActive)
            {
                if (Singleton<ObjectsManager>.Instance?._listOfAllObjects != null)
                    _scratchPlottedObjects.AddRange(Singleton<ObjectsManager>.Instance._listOfAllObjects);
                return _scratchPlottedObjects;
            }

            var vehicles = strike?._ownTaskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return _scratchPlottedObjects;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase obj = kv.Key;
                Vehicle v = kv.Value;
                if (obj == null || obj.IsDestroyed || v == null || (!v.HasLiveTrack && v.IsDormant.Value))
                    continue;
                _scratchPlottedObjects.Add(obj);
            }
            return _scratchPlottedObjects;
        }

        private static float EvaluateTmaUncertaintyNm(double majorStdDev)
        {
            return AiSupportAndStrikeMath.EvaluateTmaPositionUncertaintyNm(majorStdDev, TMAContext.KField.Data);
        }

        // -----------------------------------------------------------------
        // 3. BombingRun.BeginAttack — remove duplicate AutoAttackByClick
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(BombingRun), "BeginAttack")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> BombingRunRemoveDuplicateAttackTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            if (MethodAutoAttackByClick == null)
                return list;

            FieldInfo labelsField = AccessTools.Field(typeof(CodeInstruction), "labels");
            int removedCount = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].opcode != OpCodes.Callvirt || !Equals(list[i].operand, MethodAutoAttackByClick))
                    continue;

                // Find the next callvirt AutoAttackByClick within a short window with no intervening branches/labels.
                int nextIdx = -1;
                bool hasControlFlow = false;
                for (int j = i + 1; j < list.Count && j <= i + 20; j++)
                {
                    int labelCount = (labelsField?.GetValue(list[j]) as System.Collections.ICollection)?.Count ?? 0;
                    if (labelCount > 0 || (list[j].opcode.FlowControl != FlowControl.Next && list[j].opcode.FlowControl != FlowControl.Call))
                    {
                        hasControlFlow = true;
                        break;
                    }
                    if (list[j].opcode == OpCodes.Callvirt && Equals(list[j].operand, MethodAutoAttackByClick))
                    {
                        nextIdx = j;
                        break;
                    }
                }

                if (!hasControlFlow && nextIdx > i)
                {
                    // NOP out the entire duplicate call statement (preserving stack balance and all branch labels).
                    for (int k = i + 1; k <= nextIdx; k++)
                    {
                        list[k].opcode = OpCodes.Nop;
                        list[k].operand = null;
                    }
                    removedCount++;
                    i = nextIdx;
                }
            }

            BombingDuplicateRemovedCount = removedCount;
            if (removedCount < 2 && AiPlugin.Log != null)
                AiPlugin.Log.LogWarning($"[AI] BombingRun.BeginAttack transpiler: expected 2 duplicate AutoAttackByClick removals, removed {removedCount}.");

            return list;
        }

        // -----------------------------------------------------------------
        // 4. GetClosestIntersectionDistance double-subtraction fixes
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), nameof(AI.GetClosestIntersectionDistance))]
        [HarmonyPrefix]
        private static bool AiGetClosestIntersectionDistancePrefix(
            Vector3 ownPosition,
            float heading,
            Vector3 threatPosition,
            float threatRadius,
            ref float __result)
        {
            if (!AiPlugin.IsActive)
                return true;

            __result = ComputeClosestIntersectionFixed(ownPosition, heading, threatPosition, threatRadius);
            return false;
        }

        [HarmonyPatch(typeof(Utils), nameof(Utils.GetClosestIntersectionDistance))]
        [HarmonyPrefix]
        private static bool UtilsGetClosestIntersectionDistancePrefix(
            Vector3 ownPosition,
            float heading,
            Vector3 threatPosition,
            float threatRadius,
            ref float __result)
        {
            if (!AiPlugin.IsActive)
                return true;

            __result = ComputeClosestIntersectionFixed(ownPosition, heading, threatPosition, threatRadius);
            return false;
        }

        private static float ComputeClosestIntersectionFixed(
            Vector3 ownPosition,
            float heading,
            Vector3 threatPosition,
            float threatRadius)
        {
            float rad = heading * (MathF.PI / 180f);
            Vector3 endPos = new Vector3(
                ownPosition.x + Mathf.Sin(rad) * 10000f,
                0f,
                ownPosition.z + Mathf.Cos(rad) * 10000f);

            int count = Utils.FindLineCircleIntersections(
                ownPosition, endPos, threatPosition, threatRadius,
                out Vector2 i1, out Vector2 i2, useOriginForIntersection: true);

            return AiSupportAndStrikeMath.ComputeClosestIntersectionDistance(count, i1.x, i1.y, i2.x, i2.y);
        }

        // -----------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------
        private static float EstimateWorstPlottedSamWezNm(
            AirStrike strike,
            out bool hasLiveThreat,
            out ObjectBase closestThreat,
            out float closestDistToTargetNm)
        {
            hasLiveThreat = false;
            closestThreat = null;
            closestDistToTargetNm = float.MaxValue;

            var vehicles = strike?._ownTaskforce?.PlottingTable?.LocalVehicles;
            if (vehicles == null)
                return AiSignatureAndDefenseMath.DefaultShipWezFallbackNm;

            Vector3 tgtPos = Utils.longLatToLocalV3(strike._targetGeoPos, Globals._currentCenterTile);
            float maxSearchUnity = Mathf.Max(strike._airstrikeRadius, 70f * UnityPerNmi);
            float worstWezNm = 0f;

            foreach (KeyValuePair<ObjectBase, Vehicle> kv in vehicles)
            {
                ObjectBase c = kv.Key;
                Vehicle v = kv.Value;
                if (c == null || c.IsDestroyed || v == null || !v.HasLiveTrack || !v.KnownUnityPosition.HasValue ||
                    c._taskforce == null || strike._ownTaskforce.RelationshipTo(c._taskforce) != RelationsState.Hostile)
                {
                    continue;
                }
                if (!(c is Vessel) && !(c is LandUnit))
                    continue;

                float dNm = Vector3.Distance(v.KnownUnityPosition.Value, tgtPos) / UnityPerNmi;
                if (dNm > maxSearchUnity / UnityPerNmi)
                    continue;

                hasLiveThreat = true;
                float catNm = v.Identified.Value ? ReadStaticSamMaxRangeNm(c) : 0f;
                float wezNm = AiSignatureAndDefenseMath.ComputeStandoffWezEstimateNm(v.Identified.Value, c is Vessel, catNm);
                if (wezNm > worstWezNm)
                    worstWezNm = wezNm;
                if (dNm < closestDistToTargetNm)
                {
                    closestDistToTargetNm = dNm;
                    closestThreat = c;
                }
            }

            return worstWezNm > 0f ? worstWezNm : AiSignatureAndDefenseMath.DefaultShipWezFallbackNm;
        }

        private static float ReadPrimaryOffensiveEcmMaxRangeNm(ObjectBase owner)
        {
            var ecms = owner?._obp?._ecmSystems;
            if (ecms == null)
                return DefaultFallbackJammerMaxRangeNm;

            float best = 0f;
            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null)
                    continue;
                var t = e._ecm._ep._type;
                if (t == ECMParameters.ECMType.Offensive || t == ECMParameters.ECMType.Universal)
                {
                    float nm = e._ecm._ep._maxRange * RacetrackAndShotCallerMath.UnityToNmi;
                    if (float.IsFinite(nm) && nm > best)
                        best = nm;
                }
            }
            return best > 0f ? best : DefaultFallbackJammerMaxRangeNm;
        }

        private static float ReadStaticSamMaxRangeNm(ObjectBase identifiedTarget)
        {
            var launchers = identifiedTarget?._obp?._launcherWeapons;
            if (launchers == null)
                return 0f;

            float maxNm = 0f;
            for (int i = 0; i < launchers.Count; i++)
            {
                AmmunitionParameters ap = launchers[i]?._ammunitionOnWeapon?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;
                bool isSam = ap._targetType == Ammunition.Target.AAW ||
                             (ap._hasSecondaryTargetType && ap._secondaryTargetType == Ammunition.Target.AAW);
                if (isSam && float.IsFinite(ap._maxLaunchRangeInMiles) && ap._maxLaunchRangeInMiles > maxNm)
                    maxNm = ap._maxLaunchRangeInMiles;
            }
            return maxNm;
        }

        private static bool HasActiveRwrLockOrLaunch(Aircraft ac)
        {
            if (!AiObservationHelper.IsEwWarningActive)
                return false;

            List<RadarWarningSnapshot> warnings = AiRuntimeState.ScratchRadarWarnings;
            warnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(ac, warnings);
            bool found = false;
            for (int i = 0; i < warnings.Count; i++)
            {
                WarningThreatState st = warnings[i].State;
                if (st == WarningThreatState.Lock || st == WarningThreatState.Launch || st == WarningThreatState.Pitbull)
                {
                    found = true;
                    break;
                }
            }
            warnings.Clear();
            return found;
        }
    }
}
