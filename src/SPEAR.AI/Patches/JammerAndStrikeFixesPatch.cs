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
using SPEAR.AirOps;
using SPEAR.Core;
using SPEAR.Game;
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
        private const float MinFriendlyBearingDistNm = 0.5f;
        private const int MaxFriendlyBearingSamples = 64;

        private static readonly AccessTools.FieldRef<JammerAttack, AirStrike> RefJammerAirStrike =
            CreateFieldRef<JammerAttack, AirStrike>("_airStrike");
        private static readonly AccessTools.FieldRef<JammerAttack, float> RefJammerHeading =
            CreateFieldRef<JammerAttack, float>("_heading");
        private static readonly AccessTools.FieldRef<JammerAttack, double> RefJammerEndTime =
            CreateFieldRef<JammerAttack, double>("_endTime");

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
        private static readonly float[] _scratchFriendlyBearings = new float[MaxFriendlyBearingSamples];
        private static readonly int[] _scratchFriendlyUids = new int[MaxFriendlyBearingSamples];
        private static readonly List<int> _scratchProcessedGroupKeys = new List<int>(8);
        private static readonly List<int> _scratchGroupAxisIndices = new List<int>(8);
        private static readonly List<ObjectBase> _scratchGroupLeads = new List<ObjectBase>(8);
        private static readonly List<ObjectBase> _scratchAxis0 = new List<ObjectBase>(8);
        private static readonly List<ObjectBase> _scratchAxis1 = new List<ObjectBase>(8);
        private static readonly List<Aircraft> _scratchGroupMembers = new List<Aircraft>(8);
        private static readonly Dictionary<int, int> _unitAxisIndex = new Dictionary<int, int>(32);
        private static double _lastGlobalTime = -1.0;

        private static AccessTools.FieldRef<T, TField> CreateFieldRef<T, TField>(string name)
        {
            FieldInfo fi = AccessTools.Field(typeof(T), name);
            return fi != null ? AccessTools.FieldRefAccess<T, TField>(fi) : null;
        }

        internal static void Reset()
        {
            _scratchPlottedObjects.Clear();
            _scratchProcessedGroupKeys.Clear();
            _scratchGroupAxisIndices.Clear();
            _scratchGroupLeads.Clear();
            _scratchAxis0.Clear();
            _scratchAxis1.Clear();
            _scratchGroupMembers.Clear();
            _unitAxisIndex.Clear();
            _lastGlobalTime = -1.0;
        }

        internal static void SyncMissionClockWithoutReset(double now)
        {
            if (!double.IsNaN(now) && !double.IsInfinity(now))
                _lastGlobalTime = now;
        }

        private static void CheckClockReset(double now)
        {
            if (now < _lastGlobalTime)
                Reset();
            _lastGlobalTime = now;
        }

        // -----------------------------------------------------------------
        // 1. JammerAttack.onEnter (axis-driven pairing, no blind Disband)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(JammerAttack), nameof(JammerAttack.onEnter))]
        [HarmonyPrefix]
        private static bool JammerOnEnterPrefix(JammerAttack __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefJammerAirStrike == null)
                return true;

            AirStrike strike = RefJammerAirStrike(__instance);
            if (strike == null)
                return true;

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            List<ObjectBase> jammers = __instance._jammerAircraft;
            if (jammers == null)
            {
                jammers = new List<ObjectBase>(4);
                __instance._jammerAircraft = jammers;
            }
            jammers.Clear();
            if (strike._attackAircraft != null)
            {
                for (int i = 0; i < strike._attackAircraft.Count; i++)
                {
                    ObjectBase obj = strike._attackAircraft[i];
                    if (obj != null && !obj.IsDestroyed)
                        jammers.Add(obj);
                }
            }

            if (strike._loadedFromSave)
            {
                strike._loadedFromSave = false;
                RestoreAxisAssignmentsFromLiveFormations(jammers);
                return false;
            }

            if (RefJammerEndTime != null)
                RefJammerEndTime(__instance) = now + strike._jamAttackDuration;

            float heading = 0f;
            if (jammers.Count > 0 && jammers[0] != null)
                heading = jammers[0]._geoPosition.HeadingToPosition(strike._targetGeoPos);
            else if (strike._participatingAirBases != null && strike._participatingAirBases.Count > 0 && strike._participatingAirBases[0] != null)
                heading = strike._participatingAirBases[0]._geoPosition.HeadingToPosition(strike._targetGeoPos);

            if (RefJammerHeading != null)
                RefJammerHeading(__instance) = heading;

            if (jammers.Count == 0)
                return false;

            if (strike._ownTaskforce == Globals._playerTaskforce)
            {
                if (strike._attackFormation != null && !strike._attackFormation._isDisbanded)
                    strike._attackFormation.Disband();
                return false;
            }

            bool isMultiAxisOrHeavySam = IsMultiAxisOrHeavySamStrike(strike);
            AiSupportAndStrikeMath.ComputeEwAxisPairingLayout(
                jammers.Count,
                isMultiAxisOrHeavySam,
                out int axisCount,
                out int firstAxisSize,
                out int secondAxisSize,
                out bool firstAxisPaired,
                out bool secondAxisPaired);

            PartitionAndFormAxisGroups(
                strike,
                jammers,
                axisCount,
                firstAxisSize,
                secondAxisSize,
                firstAxisPaired,
                secondAxisPaired);

            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty);
            string actorName = jammers[0].DisplayNameShort ?? jammers[0].name ?? $"Strike_{strike._id}";
            string code = axisCount >= 2
                ? "EW_AXIS_SPLIT_PAIR"
                : (firstAxisPaired ? "EW_AXIS_KEEP_PAIR" : "EW_AXIS_SOLO");
            AiEfficiencyTelemetry.RecordOperationalDecision(
                strike._ownTaskforce,
                actorName,
                AiDecisionDomain.EwPositioning,
                code,
                actualLatencySec: -1.0,
                targetBudgetSec: cadenceSec,
                Globals._currentDificulty,
                $"count={jammers.Count}, axes={axisCount} ({firstAxisSize}+{secondAxisSize}), paired=({firstAxisPaired},{secondAxisPaired}), heavyOrMulti={isMultiAxisOrHeavySam}");

            return false;
        }

        // -----------------------------------------------------------------
        // 2. JammerAttack.UpdateAttack (single-authority friendly-span WEZ)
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

            double now = GameTime.missionElapsedTime;
            CheckClockReset(now);

            for (int i = jammers.Count - 1; i >= 0; i--)
            {
                ObjectBase j = jammers[i];
                if (j == null || j.IsDestroyed)
                {
                    if (j != null)
                        _unitAxisIndex.Remove(j.UniqueID);
                    jammers.RemoveAt(i);
                }
            }

            if (jammers.Count == 0)
            {
                strike.Finish();
                return false;
            }

            float approachHeading = RefJammerHeading != null ? RefJammerHeading(__instance) : 0f;

            // Strict fog-of-war WEZ estimate from PlottingTable only.
            float estSamWezNm = EstimateWorstPlottedSamWezNm(strike, out bool hasLiveThreat, out ObjectBase closestThreat, out float threatDistFallbackNm);
            Vector3 closestThreatKnownPos = Vector3.zero;
            bool hasClosestThreatPos = false;
            if (closestThreat != null)
            {
                Vehicle threatPlot = closestThreat.GetMapVehicle(strike._ownTaskforce);
                if (threatPlot != null && threatPlot.HasLiveTrack && threatPlot.KnownUnityPosition.HasValue)
                {
                    closestThreatKnownPos = threatPlot.KnownUnityPosition.Value;
                    hasClosestThreatPos = true;
                }
            }

            // Collect unique live axis groups so paired UnitFormations are positioned once on their lead.
            _scratchProcessedGroupKeys.Clear();
            _scratchGroupAxisIndices.Clear();
            _scratchGroupLeads.Clear();

            for (int i = 0; i < jammers.Count; i++)
            {
                ObjectBase obj = jammers[i];
                int groupKey = GetJammerGroupKey(obj);
                int existingIdx = FindIntIndex(_scratchProcessedGroupKeys, groupKey);
                if (existingIdx < 0)
                {
                    _scratchProcessedGroupKeys.Add(groupKey);
                    int mappedAxis = _unitAxisIndex.TryGetValue(obj.UniqueID, out int storedAxis) ? storedAxis : -1;
                    _scratchGroupAxisIndices.Add(mappedAxis);
                    _scratchGroupLeads.Add(obj);
                }
                else
                {
                    ObjectBase curLead = _scratchGroupLeads[existingIdx];
                    if (obj.Formation != null && !obj.Formation._isDisbanded &&
                        obj.Formation.LeaderStation?.UnitObject == obj && curLead != obj)
                    {
                        _scratchGroupLeads[existingIdx] = obj;
                    }
                    if (_scratchGroupAxisIndices[existingIdx] < 0 &&
                        _unitAxisIndex.TryGetValue(obj.UniqueID, out int memberAxis))
                    {
                        _scratchGroupAxisIndices[existingIdx] = memberAxis;
                    }
                }
            }

            int groupCount = _scratchProcessedGroupKeys.Count;
            int axisCount = groupCount >= 2 ? 2 : 1;
            ResolveGroupAxisIndices(groupCount);

            // Live friendly-span azimuth calculation from strictly own-side positions (zero FoW leak, zero GC).
            int friendlyCount = CollectLiveFriendlyBearingsFromTarget(strike, _scratchFriendlyBearings, _scratchFriendlyUids);
            AiSupportAndStrikeMath.ComputeFriendlySpanAxisBearings(
                new ReadOnlySpan<float>(_scratchFriendlyBearings, 0, friendlyCount),
                approachHeading,
                axisCount,
                out float axis0BearingDeg,
                out float axis1BearingDeg);

            float cadenceSec = AirOpsTotAndMarshalMath.ComputeOperationalCadenceSec(Globals._currentDificulty);
            bool hasValidTargetGeo = !strike._targetGeoPos.IsInvalid();

            for (int g = 0; g < groupCount; g++)
            {
                int groupKey = _scratchProcessedGroupKeys[g];
                int groupAxisIdx = _scratchGroupAxisIndices[g];
                ObjectBase leadObj = _scratchGroupLeads[g];
                if (leadObj == null || leadObj.IsDestroyed)
                    continue;

                if (leadObj._playerCommandOverride)
                    continue;

                bool leadEvading = leadObj is Aircraft leadEvAc &&
                    leadEvAc.StateMachine?.CurrentState is AircraftStates.AdvancedMissileEvasion;
                bool hasRwrLock = false;
                float minEvalDistNm = float.MaxValue;

                for (int i = 0; i < jammers.Count; i++)
                {
                    ObjectBase member = jammers[i];
                    if (GetJammerGroupKey(member) != groupKey)
                        continue;

                    if (member is Aircraft memberAc && HasActiveRwrLockOrLaunch(memberAc))
                        hasRwrLock = true;

                    if (strike._ownTaskforce != Globals._playerTaskforce &&
                        strike._type == AirStrike.Type.Jam)
                    {
                        SeadAndEscortPatch.TryFireOpportunisticArmFromEwOrbit(strike, member);
                    }

                    float memberDistNm = hasClosestThreatPos
                        ? Vector3.Distance(member.transform.position, closestThreatKnownPos) / UnityPerNmi
                        : (hasLiveThreat
                            ? threatDistFallbackNm
                            : (hasValidTargetGeo ? (float)member._geoPosition.GetDistance(strike._targetGeoPos) / UnityPerNmi : float.MaxValue));
                    if (memberDistNm < minEvalDistNm)
                        minEvalDistNm = memberDistNm;
                }

                float evalDistNm = minEvalDistNm < float.MaxValue ? minEvalDistNm : estSamWezNm;
                AiEfficiencyTelemetry.RecordEwWezSample(strike._ownTaskforce, evalDistNm >= estSamWezNm);

                if (leadEvading || !hasValidTargetGeo)
                {
                    ApplyJamOrderToGroup(jammers, groupKey, strike._targetGeoPos);
                    continue;
                }

                float jammerMaxRangeNm = ReadPrimaryOffensiveEcmMaxRangeNm(leadObj);
                EwStandoffDecision decision = AiSupportAndStrikeMath.ComputeJammerOrbitDecision(
                    hasRwrLock, evalDistNm, estSamWezNm, jammerMaxRangeNm);

                float desiredBearingDeg = (axisCount >= 2 && groupAxisIdx == 1) ? axis1BearingDeg : axis0BearingDeg;
                // Keep each jammer group on its own launch/current hemisphere (|DeltaAngle| <= 90 deg)
                // so a NE carrier jammer never crosses the enemy fleet to cover a SW bomber wave.
                if (hasValidTargetGeo)
                {
                    float leadOwnBearingFromTargetDeg = strike._targetGeoPos.HeadingToPosition(leadObj._geoPosition);
                    desiredBearingDeg = AirOpsThreatRoutingMath.ResolveJammerCorridorBearingDeg(
                        leadOwnBearingFromTargetDeg,
                        desiredBearingDeg,
                        hasCandidateMainWing: true,
                        maxHemisphereOffsetDeg: 90f);
                }
                GeoPosition orbitPos = strike._targetGeoPos.GeoOffsetByDistanceOnHeading(
                    decision.DesiredStandoffNm, desiredBearingDeg);
                orbitPos._height = JammerStandbyAltFt * FeetToUnityY;

                Vector3 desiredAnchorUnity = Utils.longLatToLocalV3(orbitPos, Globals._currentCenterTile);
                desiredAnchorUnity.y = (float)orbitPos._height;

                if (leadObj is Aircraft leadAc)
                {
                    if (EwRacetrackManager.TryGetRuntime(leadAc, out AircraftRacetrackRuntime leadRt) &&
                        leadRt != null && leadRt.IsPairedWingman)
                    {
                        leadRt.IsPairedWingman = false;
                        leadRt.PairedLeaderId = 0;
                        if (!leadRt.IsInOrbitState)
                            leadRt.IsInRacetrack = false;
                        EwRacetrackManager.RefreshGroupActiveFlag(leadRt.GroupKey);
                    }

                    RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(leadAc);
                    bool isActiveInRacetrack = cfg != null && cfg.IsGroupActiveInRacetrack && cfg.HasLiveCenter;
                    float currentCenterDistNm = 0f;
                    float currentBearingErrorDeg = 0f;
                    if (cfg != null && cfg.HasLiveCenter)
                    {
                        float dx = cfg.CenterUnity.x - desiredAnchorUnity.x;
                        float dz = cfg.CenterUnity.z - desiredAnchorUnity.z;
                        currentCenterDistNm = Mathf.Sqrt(dx * dx + dz * dz) * RacetrackAndShotCallerMath.UnityToNmi;

                        GeoPosition currentCenterGeo = Utils.worldPositionFromUnityToLongLat(cfg.CenterUnity, Globals._currentCenterTile);
                        float currentBearingDeg = strike._targetGeoPos.HeadingToPosition(currentCenterGeo);
                        currentBearingErrorDeg = AiSignatureAndDefenseMath.WrapDelta180(currentBearingDeg - desiredBearingDeg);
                    }

                    bool keepActiveRacetrack = AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(
                        isActiveInRacetrack,
                        hasRwrLock,
                        evalDistNm,
                        estSamWezNm,
                        currentCenterDistNm,
                        currentBearingErrorDeg);

                    if (keepActiveRacetrack)
                    {
                        ApplyJamOrderToGroup(jammers, groupKey, strike._targetGeoPos);
                        continue;
                    }

                    // Preserve an in-progress transit waypoint when still within hysteresis so jets don't thrash en route.
                    bool hadWaypoints = leadAc.GetNumberOfWaypoints() > 0;
                    bool keepTransitWaypoint = !isActiveInRacetrack &&
                        hadWaypoints &&
                        cfg != null &&
                        cfg.HasLiveCenter &&
                        decision.Action != EwStandoffAction.EmergencyPullback &&
                        AiSupportAndStrikeMath.ShouldKeepExistingEwRacetrack(
                            isActiveInRacetrack: true,
                            hasRwrLock,
                            evalDistNm,
                            estSamWezNm,
                            currentCenterDistNm,
                            currentBearingErrorDeg);

                    if (keepTransitWaypoint)
                    {
                        ApplyJamOrderToGroup(jammers, groupKey, strike._targetGeoPos);
                        continue;
                    }

                    bool wasActiveInRacetrack = cfg != null && cfg.IsGroupActiveInRacetrack;
                    if (cfg != null)
                    {
                        cfg.EnabledAtLastWaypoint = true;
                        cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
                        cfg.FollowCarrierId = 0;
                        cfg.IsStandoffAnchored = false;
                        cfg.OrientationMode = RacetrackOrientationMode.AimPoint;
                        cfg.AimPointGeo = strike._targetGeoPos;
                        cfg.HasAimPoint = true;
                        cfg.Preset = decision.UseTightPreset ? RacetrackSizePreset.Tight : RacetrackSizePreset.Standard;
                        cfg.CenterUnity = desiredAnchorUnity;
                        cfg.AnchorAltitudeUnity = desiredAnchorUnity.y;
                        cfg.HasLiveCenter = true;
                    }

                    if (wasActiveInRacetrack)
                    {
                        EwRacetrackManager.CollectGroupMembers(leadAc, _scratchGroupMembers);
                        for (int m = 0; m < _scratchGroupMembers.Count; m++)
                            EwRacetrackManager.OnExitRacetrack(_scratchGroupMembers[m], isPermanentExit: false);
                        _scratchGroupMembers.Clear();
                        if (cfg != null)
                        {
                            cfg.IsGroupActiveInRacetrack = false;
                            cfg.ActiveSlotCount = 0;
                        }
                    }

                    leadAc.RemoveWaypoints();
                    leadAc.setWaypointTask(orbitPos, "WP_Transition_JammerWP");
                    EnsureGroupWingmenInFormation(leadAc);

                    AiEfficiencyTelemetry.RecordOrderIssued(
                        strike._ownTaskforce,
                        leadAc.UniqueID,
                        now,
                        isReplacementOrCancel: wasActiveInRacetrack || hadWaypoints);

                    if (wasActiveInRacetrack ||
                        decision.Action == EwStandoffAction.EmergencyPullback ||
                        currentCenterDistNm >= AiSupportAndStrikeMath.DefaultEwRacetrackMaxCenterDriftNm)
                    {
                        AiEfficiencyTelemetry.RecordOperationalDecision(
                            strike._ownTaskforce,
                            leadAc.DisplayNameShort ?? leadAc.name ?? $"Strike_{strike._id}",
                            AiDecisionDomain.EwPositioning,
                            decision.Action == EwStandoffAction.EmergencyPullback ? "EW_EMERGENCY_PULLBACK" : "EW_AXIS_REPOSITION",
                            actualLatencySec: -1.0,
                            targetBudgetSec: cadenceSec,
                            Globals._currentDificulty,
                            $"axis={groupAxisIdx}/{axisCount}, brg={desiredBearingDeg:0.#}, standoff={decision.DesiredStandoffNm:0.#}nm, drift={currentCenterDistNm:0.#}nm, brgErr={currentBearingErrorDeg:0.#}deg, rwr={hasRwrLock}");
                    }
                }
                else
                {
                    bool hadWaypoints = leadObj.GetNumberOfWaypoints() > 0;
                    if (!hadWaypoints || decision.Action == EwStandoffAction.EmergencyPullback)
                    {
                        leadObj.RemoveWaypoints();
                        leadObj.setWaypointTask(orbitPos, "WP_Transition_JammerWP");
                        AiEfficiencyTelemetry.RecordOrderIssued(
                            strike._ownTaskforce,
                            leadObj.UniqueID,
                            now,
                            isReplacementOrCancel: hadWaypoints);
                    }
                }

                ApplyJamOrderToGroup(jammers, groupKey, strike._targetGeoPos);
            }

            _scratchProcessedGroupKeys.Clear();
            _scratchGroupAxisIndices.Clear();
            _scratchGroupLeads.Clear();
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
        // Helpers (zero-GC)
        // -----------------------------------------------------------------
        private static int GetJammerGroupKey(ObjectBase obj)
        {
            if (obj is Aircraft ac)
            {
                int key = EwRacetrackManager.GetGroupKey(ac);
                if (key != 0)
                    return key;
            }
            return obj != null ? obj.UniqueID : 0;
        }

        private static int FindIntIndex(List<int> list, int value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] == value)
                    return i;
            }
            return -1;
        }

        private static bool IsMultiAxisOrHeavySamStrike(AirStrike strike)
        {
            if (strike == null)
                return false;

            AtoPackageState pkg = null;
            if (AirOpsRuntimeState.HasValidStrikeId(strike))
                AirOpsRuntimeState.TryGetPackageForStrike(strike, out pkg);

            if (pkg == null && strike._parentAirStrike != null && AirOpsRuntimeState.HasValidStrikeId(strike._parentAirStrike))
                AirOpsRuntimeState.TryGetPackageForStrike(strike._parentAirStrike, out pkg);

            if (pkg != null)
            {
                if (pkg.SamTier == AirOpsSamThreatTier.HeavyAreaSam)
                    return true;
                if (pkg.MainWingStrikeIds.Count >= 2)
                    return true;
            }

            return false;
        }

        private static void PartitionAndFormAxisGroups(
            AirStrike strike,
            List<ObjectBase> jammers,
            int axisCount,
            int firstAxisSize,
            int secondAxisSize,
            bool firstAxisPaired,
            bool secondAxisPaired)
        {
            _scratchAxis0.Clear();
            _scratchAxis1.Clear();

            if (axisCount == 1 && !firstAxisPaired)
            {
                if (jammers[0] is Aircraft soloAc)
                    EwRacetrackManager.OnExitRacetrack(soloAc, isPermanentExit: false);
                if (strike._attackFormation != null && !strike._attackFormation._isDisbanded)
                    strike._attackFormation.Disband();
                DetachFromAnyFormation(jammers[0]);
                _unitAxisIndex[jammers[0].UniqueID] = 0;
                if (jammers[0] is Aircraft soloCfgAc)
                    PrepareAxisConfigForFirstUpdate(soloCfgAc, strike._targetGeoPos, keepPaired: false);
                return;
            }

            if (axisCount == 2 && !firstAxisPaired && !secondAxisPaired)
            {
                for (int i = 0; i < jammers.Count; i++)
                {
                    if (jammers[i] is Aircraft ac)
                        EwRacetrackManager.OnExitRacetrack(ac, isPermanentExit: false);
                }
                if (strike._attackFormation != null && !strike._attackFormation._isDisbanded)
                    strike._attackFormation.Disband();
                for (int i = 0; i < jammers.Count; i++)
                {
                    DetachFromAnyFormation(jammers[i]);
                    _unitAxisIndex[jammers[i].UniqueID] = i == 0 ? 0 : 1;
                    if (jammers[i] is Aircraft soloAc)
                        PrepareAxisConfigForFirstUpdate(soloAc, strike._targetGeoPos, keepPaired: false);
                }
                return;
            }

            // Keep existing _attackFormation leader in axis 0 so splitting never forces a leader swap on axis 0.
            ObjectBase preferredLead = strike._attackFormation != null && !strike._attackFormation._isDisbanded
                ? strike._attackFormation.LeaderStation?.UnitObject
                : null;
            int preferredLeadIdx = -1;
            if (preferredLead != null)
            {
                for (int i = 0; i < jammers.Count; i++)
                {
                    if (jammers[i] == preferredLead)
                    {
                        preferredLeadIdx = i;
                        _scratchAxis0.Add(preferredLead);
                        break;
                    }
                }
            }

            for (int i = 0; i < jammers.Count; i++)
            {
                if (i == preferredLeadIdx)
                    continue;
                if (_scratchAxis0.Count < firstAxisSize)
                    _scratchAxis0.Add(jammers[i]);
                else if (_scratchAxis1.Count < secondAxisSize)
                    _scratchAxis1.Add(jammers[i]);
            }

            // Detach axis 1 members before modifying axis 0 so no stale relative waypoints survive.
            for (int i = 0; i < _scratchAxis1.Count; i++)
            {
                ObjectBase jet = _scratchAxis1[i];
                if (jet is Aircraft ac1)
                    EwRacetrackManager.OnExitRacetrack(ac1, isPermanentExit: false);
                DetachFromAnyFormation(jet);
                jet.RemoveWaypoints();
            }

            UnitFormation axis0Form = EnsureAxisVicFormation(_scratchAxis0, strike._attackFormation);
            if (axis0Form != null)
                strike._attackFormation = axis0Form;

            for (int i = 0; i < _scratchAxis0.Count; i++)
                _unitAxisIndex[_scratchAxis0[i].UniqueID] = 0;

            if (axis0Form?.LeaderStation?.UnitObject is Aircraft lead0)
            {
                PrepareAxisConfigForFirstUpdate(lead0, strike._targetGeoPos, keepPaired: firstAxisPaired);
            }

            if (_scratchAxis1.Count == 1)
            {
                ObjectBase solo1Obj = _scratchAxis1[0];
                _unitAxisIndex[solo1Obj.UniqueID] = 1;
                if (solo1Obj is Aircraft solo1Ac)
                {
                    PrepareAxisConfigForFirstUpdate(solo1Ac, strike._targetGeoPos, keepPaired: false);
                }
            }
            else if (_scratchAxis1.Count >= 2)
            {
                UnitFormation axis1Form = EnsureAxisVicFormation(_scratchAxis1, preferred: null);
                for (int i = 0; i < _scratchAxis1.Count; i++)
                    _unitAxisIndex[_scratchAxis1[i].UniqueID] = 1;

                if (axis1Form?.LeaderStation?.UnitObject is Aircraft lead1)
                {
                    PrepareAxisConfigForFirstUpdate(lead1, strike._targetGeoPos, keepPaired: secondAxisPaired);
                }
            }

            _scratchAxis0.Clear();
            _scratchAxis1.Clear();
        }

        private static void PrepareAxisConfigForFirstUpdate(Aircraft lead, GeoPosition targetGeoPos, bool keepPaired)
        {
            if (lead == null || lead.IsDestroyed)
                return;

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(lead);
            if (cfg == null)
                return;

            cfg.KeepPairedAxisFormation = keepPaired;
            cfg.AnchorMode = RacetrackAnchorMode.FixedMapPoint;
            cfg.FollowCarrierId = 0;
            cfg.IsStandoffAnchored = false;
            cfg.OrientationMode = RacetrackOrientationMode.AimPoint;
            cfg.AimPointGeo = targetGeoPos;
            cfg.HasAimPoint = !targetGeoPos.IsInvalid();
            cfg.HasLiveCenter = false;
            cfg.EnabledAtLastWaypoint = false;
        }

        private static void DetachFromAnyFormation(ObjectBase unit)
        {
            if (unit?.Formation == null || unit.Formation._isDisbanded)
                return;

            if (unit.Formation.LeaderStation?.UnitObject == unit)
                unit.Formation.Disband();
            else
                unit.Formation.DetachUnit(unit);
        }

        private static UnitFormation EnsureAxisVicFormation(List<ObjectBase> members, UnitFormation preferred)
        {
            if (members == null || members.Count == 0)
                return null;

            ObjectBase lead = members[0];
            UnitFormation form;
            if (preferred != null && !preferred._isDisbanded && preferred.LeaderStation?.UnitObject == lead)
            {
                form = preferred;
            }
            else
            {
                string callsign = lead.DisplayNameShort ?? lead.name ?? "EW";
                string formName = Singleton<LanguageResourceHandler>.Instance != null
                    ? Singleton<LanguageResourceHandler>.Instance.getText("Formation", "FormationName")
                        .Replace("${Callsign}", callsign)
                    : callsign;
                form = new UnitFormation(new UnitFormationParameters(lead._type == ObjectBase.ObjectType.Aircraft)
                {
                    _name = formName,
                    _leaderObject = lead,
                    _pattern = UnitFormation.FormationPattern.Vic
                });
            }

            for (int i = 1; i < members.Count; i++)
            {
                ObjectBase member = members[i];
                if (member == null || member.IsDestroyed)
                    continue;

                Station existing = form.GetStationForUnit(member);
                if (existing == null)
                {
                    form.AddUnit(member);
                }
                else if (existing != form.LeaderStation && existing.UnitActsIndependently.Value &&
                         member is Aircraft memberAc && EwRacetrackManager.CanSafelyReturnToFormation(memberAc))
                {
                    form.ReturnToFormation(member, message: false);
                }
            }

            return form;
        }

        private static void RestoreAxisAssignmentsFromLiveFormations(List<ObjectBase> jammers)
        {
            _scratchProcessedGroupKeys.Clear();
            _scratchGroupAxisIndices.Clear();

            for (int i = 0; i < jammers.Count; i++)
            {
                ObjectBase obj = jammers[i];
                if (obj == null || obj.IsDestroyed)
                    continue;

                int groupKey = GetJammerGroupKey(obj);
                int idx = FindIntIndex(_scratchProcessedGroupKeys, groupKey);
                if (idx < 0)
                {
                    idx = _scratchProcessedGroupKeys.Count;
                    _scratchProcessedGroupKeys.Add(groupKey);
                    _scratchGroupAxisIndices.Add(1);
                }
                else
                {
                    _scratchGroupAxisIndices[idx] = _scratchGroupAxisIndices[idx] + 1;
                }

                _unitAxisIndex[obj.UniqueID] = idx >= 2 ? (idx & 1) : idx;
            }

            for (int i = 0; i < jammers.Count; i++)
            {
                if (jammers[i] is Aircraft ac && !ac.IsDestroyed)
                {
                    int groupKey = GetJammerGroupKey(ac);
                    int idx = FindIntIndex(_scratchProcessedGroupKeys, groupKey);
                    if (idx >= 0)
                    {
                        RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(ac);
                        if (cfg != null)
                            cfg.KeepPairedAxisFormation = _scratchGroupAxisIndices[idx] >= 2;
                    }
                }
            }

            _scratchProcessedGroupKeys.Clear();
            _scratchGroupAxisIndices.Clear();
        }

        private static void ResolveGroupAxisIndices(int groupCount)
        {
            if (groupCount <= 0)
                return;

            if (groupCount == 1)
            {
                _scratchGroupAxisIndices[0] = 0;
                return;
            }

            int a0 = _scratchGroupAxisIndices[0];
            int a1 = _scratchGroupAxisIndices[1];
            if (a0 < 0 && a1 < 0)
            {
                _scratchGroupAxisIndices[0] = 0;
                _scratchGroupAxisIndices[1] = 1;
            }
            else if (a0 < 0)
            {
                _scratchGroupAxisIndices[0] = a1 == 0 ? 1 : 0;
                _scratchGroupAxisIndices[1] = a1 == 0 ? 0 : 1;
            }
            else if (a1 < 0)
            {
                _scratchGroupAxisIndices[0] = a0 == 1 ? 1 : 0;
                _scratchGroupAxisIndices[1] = a0 == 1 ? 0 : 1;
            }
            else if (a0 == a1)
            {
                int first = a0 == 1 ? 1 : 0;
                _scratchGroupAxisIndices[0] = first;
                _scratchGroupAxisIndices[1] = 1 - first;
            }

            for (int g = 2; g < groupCount; g++)
            {
                int stored = _scratchGroupAxisIndices[g];
                _scratchGroupAxisIndices[g] = (stored == 0 || stored == 1) ? stored : (g & 1);
            }
        }

        private static void EnsureGroupWingmenInFormation(Aircraft leadAc)
        {
            if (leadAc?.Formation == null || leadAc.Formation._isDisbanded ||
                leadAc.Formation.LeaderStation?.UnitObject != leadAc)
                return;

            var stations = leadAc.Formation.Stations;
            if (stations == null)
                return;

            for (int i = 0; i < stations.Count; i++)
            {
                Station st = stations[i];
                if (st == null || st == leadAc.Formation.LeaderStation)
                    continue;
                if (st.UnitObject is Aircraft wing && st.UnitActsIndependently.Value &&
                    EwRacetrackManager.CanSafelyReturnToFormation(wing))
                {
                    leadAc.Formation.ReturnToFormation(wing, message: false);
                }
            }
        }

        private static void ApplyJamOrderToGroup(List<ObjectBase> jammers, int groupKey, GeoPosition targetGeoPos)
        {
            for (int i = 0; i < jammers.Count; i++)
            {
                ObjectBase member = jammers[i];
                if (member == null || member.IsDestroyed || member._playerCommandOverride)
                    continue;
                if (GetJammerGroupKey(member) != groupKey)
                    continue;
                if (member is Aircraft ac && ac.StateMachine?.CurrentState is AircraftStates.AdvancedMissileEvasion)
                    continue;

                member.CeaseFire(report: false);
                member.setOrder(Order.Type.Jam, targetGeoPos, displayOrderText: true);
            }
        }

        /// <summary>
        /// Collects own-side friendly bearings relative to targetGeoPos from the parent strike,
        /// linked sibling package main wings, sibling SEAD strikes, and escort fighters.
        /// Strictly own-side only: never reads _listOfAllObjects or unplotted enemy positions.
        /// </summary>
        private static int CollectLiveFriendlyBearingsFromTarget(AirStrike strike, float[] outBearings, int[] outUids)
        {
            if (strike == null || strike._ownTaskforce == null || strike._targetGeoPos.IsInvalid())
                return 0;

            int count = 0;
            Taskforce ownTf = strike._ownTaskforce;
            GeoPosition targetGeo = strike._targetGeoPos;

            AppendFriendlyListBearings(strike._escortFighters, ownTf, targetGeo, outBearings, outUids, ref count);

            AirStrike parent = strike._parentAirStrike;
            if (parent != null && !parent._isFinished)
            {
                AppendFriendlyListBearings(parent._attackAircraft, ownTf, targetGeo, outBearings, outUids, ref count);
                AppendFriendlyListBearings(parent._escortFighters, ownTf, targetGeo, outBearings, outUids, ref count);
                if (parent._supportingAirstrikes != null)
                {
                    for (int i = 0; i < parent._supportingAirstrikes.Count; i++)
                    {
                        AirStrike sup = parent._supportingAirstrikes[i];
                        if (sup == null || sup._isFinished || sup == strike || sup._type != AirStrike.Type.SEAD)
                            continue;
                        AppendFriendlyListBearings(sup._attackAircraft, ownTf, targetGeo, outBearings, outUids, ref count);
                        AppendFriendlyListBearings(sup._escortFighters, ownTf, targetGeo, outBearings, outUids, ref count);
                    }
                }
            }

            AtoPackageState pkg = null;
            if (AirOpsRuntimeState.HasValidStrikeId(strike))
                AirOpsRuntimeState.TryGetPackageForStrike(strike, out pkg);
            if (pkg == null && parent != null && AirOpsRuntimeState.HasValidStrikeId(parent))
                AirOpsRuntimeState.TryGetPackageForStrike(parent, out pkg);

            if (pkg != null)
            {
                for (int i = 0; i < pkg.MainWingStrikeIds.Count; i++)
                {
                    int wingId = pkg.MainWingStrikeIds[i];
                    if (AirOpsRuntimeState.TryGetStrikeById(wingId, out AirStrike wing) && wing != null && !wing._isFinished)
                    {
                        AppendFriendlyListBearings(wing._attackAircraft, ownTf, targetGeo, outBearings, outUids, ref count);
                        AppendFriendlyListBearings(wing._escortFighters, ownTf, targetGeo, outBearings, outUids, ref count);
                    }
                }

                for (int i = 0; i < pkg.SupportStrikeIds.Count; i++)
                {
                    int supId = pkg.SupportStrikeIds[i];
                    if (AirOpsRuntimeState.TryGetStrikeById(supId, out AirStrike sup) &&
                        sup != null && !sup._isFinished && sup != strike && sup._type == AirStrike.Type.SEAD)
                    {
                        AppendFriendlyListBearings(sup._attackAircraft, ownTf, targetGeo, outBearings, outUids, ref count);
                        AppendFriendlyListBearings(sup._escortFighters, ownTf, targetGeo, outBearings, outUids, ref count);
                    }
                }
            }

            return count;
        }

        private static void AppendFriendlyListBearings(
            List<ObjectBase> units,
            Taskforce ownTf,
            GeoPosition targetGeo,
            float[] outBearings,
            int[] outUids,
            ref int count)
        {
            if (units == null || count >= outBearings.Length)
                return;

            for (int i = 0; i < units.Count && count < outBearings.Length; i++)
            {
                ObjectBase unit = units[i];
                if (unit == null || unit.IsDestroyed || unit._taskforce != ownTf)
                    continue;
                if (unit is Aircraft ac && !ac._isInFlight)
                    continue;
                var order = unit.CurrentOrder?.Value;
                if (order != null && order.OrderType == Order.Type.ReturnToBase)
                    continue;

                int uid = unit.UniqueID;
                bool duplicate = false;
                for (int j = 0; j < count; j++)
                {
                    if (outUids[j] == uid)
                    {
                        duplicate = true;
                        break;
                    }
                }
                if (duplicate)
                    continue;

                float distNm = (float)targetGeo.GetDistance(unit._geoPosition) / UnityPerNmi;
                if (!float.IsFinite(distNm) || distNm < MinFriendlyBearingDistNm)
                    continue;

                float bearingDeg = targetGeo.HeadingToPosition(unit._geoPosition);
                if (!float.IsFinite(bearingDeg))
                    continue;

                outUids[count] = uid;
                outBearings[count] = bearingDeg;
                count++;
            }
        }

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
            return SeadAndEscortPatch.ReadStaticSamMaxRangeNm(identifiedTarget);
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
