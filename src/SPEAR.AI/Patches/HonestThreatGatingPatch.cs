#nullable disable
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AircraftStates;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Removes remaining omniscient peeks (CurrentTarget, CurrentIntendedTargetObject, _targetLost,
    /// ConnectionLostForever, ObjectsManager._listOfAllObjects) from threat selection, defensive
    /// auto-jamming, evasion entry/exit, AAW shoot-look-shoot, and CAP intercept priority.
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class HonestThreatGatingPatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float EvasionCoastSeconds = 4.0f;
        private const float AxisConeDeg = 20.0f;
        private const float AxisMaxLateralCpaUnity = 2.0f * UnityPerNmi;
        private const float DefensiveGeoJamDistKm = 50.0f;

        private static readonly AccessTools.FieldRef<ObjectBase, float> RefMissileCheckInterval =
            AccessTools.FieldRefAccess<ObjectBase, float>("_missileCheckInterval");
        private static readonly AccessTools.FieldRef<ObjectBase, double> RefMissileCheckTime =
            AccessTools.FieldRefAccess<ObjectBase, double>("_missileCheckTime");
        private static readonly System.Func<ObjectBase, Missile, bool> CallIgnoresMissile =
            CreateIgnoresMissileAccessor();

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, SensorSystemECM> RefAutoJamEcm =
            AccessTools.FieldRefAccess<AI, SensorSystemECM>("_autoJamEcm");
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAutoJamSetTarget =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_autoJamSetTarget");
        private static readonly AccessTools.FieldRef<AI, Missile> RefAutoJamDefMissile =
            AccessTools.FieldRefAccess<AI, Missile>("_autoJamDefMissile");
        private static readonly AccessTools.FieldRef<AI, float> RefDefensiveJamSeenTime =
            AccessTools.FieldRefAccess<AI, float>("_defensiveJamThreatSeenTime");

        private static readonly AccessTools.FieldRef<Aircraft, HashSet<Missile>> RefIgnoredMissiles =
            AccessTools.FieldRefAccess<Aircraft, HashSet<Missile>>("_ignoredMissiles");
        private static readonly AccessTools.FieldRef<AdvancedMissileEvasion, Missile> RefEvasionMissile =
            AccessTools.FieldRefAccess<AdvancedMissileEvasion, Missile>("_missileToEvade");

        private static readonly MethodInfo MethodGetCurrentTarget =
            AccessTools.PropertyGetter(typeof(WeaponBase), nameof(WeaponBase.CurrentTarget));
        private static readonly MethodInfo HelperIsObservableClosingOnHost =
            AccessTools.Method(typeof(HonestThreatGatingPatch), nameof(IsObservableClosingOnHost));
        private static readonly FieldInfo FieldMissileTargetLost =
            AccessTools.Field(typeof(WeaponBase), nameof(WeaponBase._targetLost));
        private static readonly FieldInfo FieldEvasionMissile =
            AccessTools.Field(typeof(AdvancedMissileEvasion), "_missileToEvade");
        private static readonly MethodInfo MethodSetIsFinished =
            AccessTools.PropertySetter(typeof(StateTemplate), nameof(StateTemplate.IsFinished));

        // -----------------------------------------------------------------
        // 1. ObjectBase.CheckForThreateningMissile (zero-GC, non-psychic)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.CheckForThreateningMissile))]
        [HarmonyPrefix]
        private static bool CheckForThreateningMissilePrefix(ObjectBase __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            double now = GameTime.missionElapsedTime;
            float interval = RefMissileCheckInterval != null ? RefMissileCheckInterval(__instance) : 0.5f;
            if (RefMissileCheckTime != null && now - RefMissileCheckTime(__instance) <= interval)
                return false;

            if (RefMissileCheckTime != null)
                RefMissileCheckTime(__instance) = now;

            List<Missile> dangerous = __instance._dangerousMissiles;
            if (dangerous == null)
            {
                __instance.ThreateningMissile = null;
                return false;
            }

            List<ObjectBase> threats = __instance._threats;
            for (int i = dangerous.Count - 1; i >= 0; i--)
            {
                Missile m = dangerous[i];
                if (m == null || m.IsDestroyed)
                {
                    dangerous.RemoveAt(i);
                    continue;
                }

                bool rwr = m.IsGivingRWRWarning(__instance);
                bool inThreats = threats != null && threats.Contains(m);
                if (!inThreats && !rwr)
                    dangerous.RemoveAt(i);
            }

            if (dangerous.Count == 0)
            {
                __instance.ThreateningMissile = null;
                return false;
            }

            Vector3 unitPos = __instance.transform.position;
            Missile best = null;
            int bestRank = int.MaxValue;
            float bestDistSq = float.PositiveInfinity;

            for (int i = 0; i < dangerous.Count; i++)
            {
                Missile m = dangerous[i];
                if (m == null || m.IsDestroyed)
                    continue;

                // Keep autonomous lost-link ARH/IR threats eligible when SPEAR.EW tracks them.
                if (m.ConnectionLostForever.Value &&
                    !(AiObservationHelper.IsEwWarningActive && EwWarningManager.IsEligibleAutonomousThreat(m)))
                {
                    continue;
                }

                if (!AiObservationHelper.IsMissileObservable(__instance, m))
                    continue;

                bool ignored = CallIgnoresMissile != null && CallIgnoresMissile(__instance, m);
                int rank = ignored ? 1 : 0;
                float distSq = (unitPos - m.transform.position).sqrMagnitude;

                if (best == null || rank < bestRank || (rank == bestRank && distSq < bestDistSq))
                {
                    best = m;
                    bestRank = rank;
                    bestDistSq = distSq;
                }
            }

            __instance.ThreateningMissile = best;
            return false;
        }

        // -----------------------------------------------------------------
        // 2. AI.TryStartDefensiveJam & IsDefensiveJamStillNeeded (RWR/MAWS + geo-jam)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "TryStartDefensiveJam")]
        [HarmonyPrefix]
        private static bool TryStartDefensiveJamPrefix(AI __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || host.IsDestroyed || host._obp?._ecmSystems == null)
                return false;

            double now = GameTime.missionElapsedTime;
            bool hasRfThreat = TryFindObservableRfThreat(
                host,
                out Missile threatMissile,
                out ObjectBase plottedEmitter,
                out float trueBearingDeg);

            if (!hasRfThreat)
            {
                AiRuntimeState.ClearDefensiveJamFirstSeen(host.UniqueID);
                if (RefDefensiveJamSeenTime != null)
                    RefDefensiveJamSeenTime(__instance) = -1f;
                return false;
            }

            double firstSeen = AiRuntimeState.GetOrSetDefensiveJamFirstSeen(host.UniqueID, now);
            if (RefDefensiveJamSeenTime != null)
                RefDefensiveJamSeenTime(__instance) = (float)firstSeen;

            if (!ReactionTime.SoftKillReadyAfter((float)(now - firstSeen), host))
                return false;

            List<SensorSystemECM> ecms = host._obp._ecmSystems;
            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM ecm = ecms[i];
                if (ecm == null || ecm.Inoperable.Value || ecm._ecm?._ep == null)
                    continue;

                ECMParameters.ECMType type = ecm._ecm._ep._type;
                if (type != ECMParameters.ECMType.Offensive && type != ECMParameters.ECMType.Universal)
                    continue;

                if (ecm._associatedTarget != null || ecm._geoPositionTargeted)
                    continue;

                ecm.IsOn.Value = true;
                if (plottedEmitter != null && !plottedEmitter.IsDestroyed)
                {
                    ecm._associatedTarget = plottedEmitter;
                    ecm._geoPositionTargeted = false;
                    if (RefAutoJamSetTarget != null) RefAutoJamSetTarget(__instance) = plottedEmitter;
                }
                else
                {
                    // Bearing-only geo-jamming along RWR bearing (never assigns an unplotted unit).
                    ecm._associatedTarget = null;
                    ecm._geoPositionTargeted = true;
                    ecm._associatedTargetPosition = host._geoPosition.OffsetByDistanceOnHeadingUnity(
                        DefensiveGeoJamDistKm, trueBearingDeg);
                    if (RefAutoJamSetTarget != null) RefAutoJamSetTarget(__instance) = null;
                }

                if (RefAutoJamEcm != null) RefAutoJamEcm(__instance) = ecm;
                if (RefAutoJamDefMissile != null) RefAutoJamDefMissile(__instance) = threatMissile;
                return false;
            }

            return false;
        }

        [HarmonyPatch(typeof(AI), "IsDefensiveJamStillNeeded")]
        [HarmonyPrefix]
        private static bool IsDefensiveJamStillNeededPrefix(AI __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || host.IsDestroyed)
            {
                __result = false;
                return false;
            }

            __result = TryFindObservableRfThreat(host, out _, out _, out _);
            return false;
        }

        private static bool TryFindObservableRfThreat(
            ObjectBase host,
            out Missile threatMissile,
            out ObjectBase plottedEmitter,
            out float trueBearingDeg)
        {
            threatMissile = null;
            plottedEmitter = null;
            trueBearingDeg = 0f;

            if (AiObservationHelper.IsEwWarningActive)
            {
                if (EwWarningManager.TryGetMostUrgentMissileThreat(
                        host, out Missile m, out WarningThreatState st, out float brg, out _))
                {
                    // MAWS plume alone is optical/IR — treat as RF only on Launch or Pitbull.
                    if (st == WarningThreatState.Pitbull || st == WarningThreatState.Launch)
                    {
                        threatMissile = m;
                        trueBearingDeg = brg;
                        if (m != null && m._launchPlatform != null && !m._launchPlatform.IsDestroyed &&
                            AiObservationHelper.TryGetPlottedPosition(host, m._launchPlatform, out _))
                        {
                            plottedEmitter = m._launchPlatform;
                        }
                        return true;
                    }
                }

                // Also honor live radar Launch warnings (e.g. SARH illumination / RC uplink beam).
                var warnings = AiRuntimeState.ScratchRadarWarnings;
                EwWarningManager.CopyLiveRadarWarnings(host, warnings);
                for (int i = 0; i < warnings.Count; i++)
                {
                    RadarWarningSnapshot snap = warnings[i];
                    if (snap.State != WarningThreatState.Launch)
                        continue;

                    trueBearingDeg = snap.TrueDisplayBearingDeg;
                    ObjectBase emitterHost = snap.SourceRadar?._baseObject;
                    if (emitterHost != null && !emitterHost.IsDestroyed &&
                        AiObservationHelper.TryGetPlottedPosition(host, emitterHost, out _))
                    {
                        plottedEmitter = emitterHost;
                    }
                    warnings.Clear();
                    return true;
                }
                warnings.Clear();
            }

            // Fallback when EW warnings are off: strictly own-taskforce plotted closing missile.
            List<ObjectBase> threats = host._threats;
            if (threats != null)
            {
                for (int i = 0; i < threats.Count; i++)
                {
                    if (threats[i] is not Missile m || m.IsDestroyed)
                        continue;
                    if (!AiObservationHelper.IsMissileObservable(host, m))
                        continue;

                    ThreatGuidanceClass g = AiObservationHelper.ClassifyMissileThreat(host, m);
                    if (g == ThreatGuidanceClass.Ir || g == ThreatGuidanceClass.OpticalOrArm)
                        continue;

                    threatMissile = m;
                    trueBearingDeg = host._geoPosition.HeadingRangeMeters(m._geoPosition).heading;
                    if (m._launchPlatform != null && !m._launchPlatform.IsDestroyed &&
                        AiObservationHelper.TryGetPlottedPosition(host, m._launchPlatform, out _))
                    {
                        plottedEmitter = m._launchPlatform;
                    }
                    return true;
                }
            }

            return false;
        }

        // -----------------------------------------------------------------
        // 3. Aircraft.ShouldEvadeMissile & unified AdvancedMissileEvasion.onFixedUpdate
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(Aircraft), "ShouldEvadeMissile")]
        [HarmonyPrefix]
        private static bool ShouldEvadeMissilePrefix(Aircraft __instance, ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            __result = false;
            if (AiSafetyMath.ShouldYieldEvasionToPlayerOverride(__instance._playerCommandOverride))
                return false;

            HashSet<Missile> ignored = RefIgnoredMissiles != null ? RefIgnoredMissiles(__instance) : null;
            if (ignored != null && ignored.Count > 0)
            {
                ignored.RemoveWhere(static m => m == null || m.IsDestroyed);
            }

            Missile threatening = __instance.ThreateningMissile;
            if (threatening == null || threatening.IsDestroyed)
                return false;

            if (ignored != null && ignored.Contains(threatening))
                return false;

            // Strict sensor gating: NEVER peek threatening.CurrentTarget.
            if (!AiObservationHelper.IsMissileObservable(__instance, threatening))
                return false;

            Vector3 rel = __instance.transform.position - threatening.transform.position;
            float dist = rel.magnitude;
            if (dist <= 1e-4f)
                return false;

            float closingSpeed = Vector3.Dot(threatening._velocityVecInUnity - __instance._velocityVecInUnity, rel / dist);
            if (closingSpeed < 0.5f)
                return false;

            float tti = dist / closingSpeed;
            float mSpeedUnity = (threatening.IsMotorBurning
                ? threatening._velocityInKnots
                : (threatening._velocityInKnots + threatening._ap.MinVelocity) * 0.5f) * 0.0076554087f;
            float acSpeedMs = __instance.MaxForwardSpeedInKnots * 0.514444f;
            float turnRateDeg = acSpeedMs > 0.1f ? __instance.Ap._maxG * 9.81f / acSpeedMs * 57.29578f : 30f;

            if (mSpeedUnity - __instance.MaxForwardSpeedInKnots * 0.0076554087f <= 2f || tti > 3f)
            {
                float off = Utils.AngleOffAroundAxis(
                    threatening.transform.position - __instance.transform.position,
                    __instance.transform.forward,
                    Vector3.up);
                float turnDeg = Mathf.Max(0f, 180f - Mathf.Abs(off));
                float turnSec = turnRateDeg > 0.1f ? turnDeg / (turnRateDeg * 0.6f) : 4f;
                __result = tti <= turnSec + 2f;
                return false;
            }

            float beamSec = turnRateDeg > 0.1f ? 90f / (turnRateDeg * 0.6f) : 3f;
            __result = tti <= beamSec + 5f;
            return false;
        }

        [HarmonyPatch(typeof(AdvancedMissileEvasion), "EnterIrDefence")]
        [HarmonyPrefix]
        private static bool AdvancedMissileEvasionEnterIrDefencePrefix(AdvancedMissileEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            // Suppress [stable]'s setTelegraph(MaxDryStep + 1) bug; AiEvasionController clamps dry/idle and syncs SpeedCommand.
            Missile missile = RefEvasionMissile != null ? RefEvasionMissile(__instance) : null;
            AiEvasionController.ApplyIrEntryGuard(__instance._aircraft, missile);
            return false;
        }

        [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onEnter))]
        [HarmonyPostfix]
        private static void AdvancedMissileEvasionOnEnterPostfix(AdvancedMissileEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return;

            Missile missile = RefEvasionMissile != null ? RefEvasionMissile(__instance) : null;
            AiEvasionController.InitializeOnEnter(__instance, missile);
        }

        [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onFixedUpdate))]
        [HarmonyPrefix]
        private static bool AdvancedMissileEvasionOnFixedUpdatePrefix(AdvancedMissileEvasion __instance)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            Aircraft aircraft = __instance._aircraft;
            if (aircraft == null || aircraft.Motioncontroller == null || RefEvasionMissile == null)
                return true;

            if (AiSafetyMath.ShouldYieldEvasionToPlayerOverride(aircraft._playerCommandOverride))
            {
                __instance.IsFinished = true;
                return false;
            }

            // Record last-seen timestamp for observable threats (non-psychic coast exit).
            Missile missile = RefEvasionMissile(__instance);
            Missile threatening = aircraft.ThreateningMissile;
            if (threatening != null && !threatening.IsDestroyed && AiObservationHelper.IsMissileObservable(aircraft, threatening))
            {
                missile = threatening;
                RefEvasionMissile(__instance) = missile;
            }

            if (missile != null && !missile.IsDestroyed && AiObservationHelper.IsMissileObservable(aircraft, missile))
                AiRuntimeState.RecordEvasionLastSeen(aircraft.UniqueID, GameTime.missionElapsedTime);

            if (ShouldExitEvasionNonPsychic(__instance))
            {
                __instance.IsFinished = true;
                return false;
            }

            AiEvasionController.Tick(__instance, missile);
            return false;
        }

        [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onFixedUpdate))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AdvancedMissileEvasionOnFixedUpdateTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int targetLostIdx = -1;
            for (int i = 2; i < codes.Count; i++)
            {
                if (FieldMissileTargetLost != null && codes[i].LoadsField(FieldMissileTargetLost))
                {
                    targetLostIdx = i;
                    break;
                }
            }

            if (targetLostIdx < 2)
            {
                AiPlugin.Log?.LogWarning("[AI] AdvancedMissileEvasion.onFixedUpdate _targetLost anchor not found; left unchanged.");
                return codes;
            }

            // Start of `if (_missileToEvade._targetLost || ...)` is the `ldarg.0` two instructions before `ldfld _targetLost`.
            int startIdx = targetLostIdx - 2;
            if (codes[startIdx].opcode != OpCodes.Ldarg_0 ||
                FieldEvasionMissile == null ||
                !codes[targetLostIdx - 1].LoadsField(FieldEvasionMissile))
            {
                AiPlugin.Log?.LogWarning("[AI] AdvancedMissileEvasion.onFixedUpdate _targetLost preamble mismatch; left unchanged.");
                return codes;
            }
            int endIdx = -1;
            for (int i = targetLostIdx + 1; i < codes.Count - 1; i++)
            {
                if (MethodSetIsFinished != null && codes[i].Calls(MethodSetIsFinished) && codes[i + 1].opcode == OpCodes.Ret)
                {
                    endIdx = i + 1;
                    break;
                }
            }

            if (endIdx < 0 || endIdx <= startIdx)
            {
                AiPlugin.Log?.LogWarning("[AI] AdvancedMissileEvasion.onFixedUpdate exit block end anchor not found; left unchanged.");
                return codes;
            }

            // Neutralize the omniscient early-exit block in place (prefix runs ShouldExitEvasionNonPsychic instead).
            // Keeping every instruction as NOP preserves upstream branch labels and avoids mscorlib/netstandard Label issues.
            for (int i = startIdx; i <= endIdx; i++)
            {
                codes[i].opcode = OpCodes.Nop;
                codes[i].operand = null;
            }
            return codes;
        }

        private static bool ShouldExitEvasionNonPsychic(AdvancedMissileEvasion instance)
        {
            if (instance == null || instance._aircraft == null || RefEvasionMissile == null)
                return true;

            Aircraft aircraft = instance._aircraft;
            Missile missile = RefEvasionMissile(instance);
            if (missile == null || missile.IsDestroyed)
                return true;

            double now = GameTime.missionElapsedTime;
            bool observable = AiObservationHelper.IsMissileObservable(aircraft, missile);
            if (observable)
                AiRuntimeState.RecordEvasionLastSeen(aircraft.UniqueID, now);

            double lastSeen = AiRuntimeState.TryGetEvasionLastSeen(aircraft.UniqueID, out double ls) ? ls : now;
            Vector3 rel = aircraft.transform.position - missile.transform.position;
            float dist = rel.magnitude;
            bool isClosing = dist > 1e-4f &&
                             Vector3.Dot(missile._velocityVecInUnity - aircraft._velocityVecInUnity, rel / dist) > 0.1f;

            return AiSafetyMath.EvaluateMissileTrackExit(
                destroyed: false,
                isObservableThreat: observable,
                isClosing: isClosing,
                secondsSinceLastObserved: now - lastSeen,
                maxCoastSeconds: EvasionCoastSeconds);
        }

        // -----------------------------------------------------------------
        // 4. Honest target-axis corridor for AAW SLS/SSL/SSS, CAP intercept & PD fallback
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "CanWaitForPlayerAawSalvoResolution")]
        [HarmonyPrefix]
        private static bool CanWaitForPlayerAawSalvoResolutionPrefix(
            AI __instance,
            Missile incomingMissile,
            ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || incomingMissile == null)
            {
                __result = false;
                return false;
            }

            SalvoFiringPolicy policy = ResolveSalvoPolicy(host, incomingMissile);
            float effectiveSamRange = host._ai != null ? host._ai.MaxRangeForObject(incomingMissile) : 0f;
            __result = CanWaitForAawSalvoResolution(host, incomingMissile, policy, effectiveSamRange);
            return false;
        }

        internal static SalvoFiringPolicy ResolveSalvoPolicy(ObjectBase host, ObjectBase target)
        {
            Doctrine.AwsDoctrineSnapshot doc = Doctrine.SpearAwsDoctrineManager.Resolve(host);
            bool isMissileOrWeapon = target != null && target.isWeapon();
            float speedKts = target != null ? target._velocityInKnots : 0f;
            float altFeet = target != null ? target.AltitudeOverClutter / 0.00453571f : 0f;
            AirThreatClass threatClass = AiAwsMath.ClassifyAirThreat(isMissileOrWeapon, speedKts, altFeet);
            return AiAwsMath.ResolveSalvoPolicyForThreat(
                threatClass,
                doc.FastSkimmerPolicy,
                doc.SubsonicAshmPolicy,
                doc.AircraftPolicy);
        }

        internal static bool CanWaitForAawSalvoResolution(
            ObjectBase host,
            ObjectBase target,
            SalvoFiringPolicy policy,
            float effectiveSamMaxRangeUnity)
        {
            if (policy == SalvoFiringPolicy.Sss || host?._taskforce == null ||
                target == null || target.IsDestroyed || !target.isAirTarget())
                return false;

            bool isMissile = target is Missile incomingMissile;
            if (isMissile)
            {
                Missile m = (Missile)target;
                if (m.IsDefeatedShot || !AiObservationHelper.IsMissileObservable(host, m))
                    return false;
            }

            // Require at least one live friendly surface interceptor already committed to this target.
            List<WeaponBase> incoming = target._incomingWeapons;
            if (incoming == null || incoming.Count == 0)
                return false;

            float maxResolutionSec = 0f;
            float nextFlyoutSec = 0f;
            bool hasLiveInterceptor = false;
            for (int i = 0; i < incoming.Count; i++)
            {
                WeaponBase wb = incoming[i];
                if (wb == null || wb.IsDestroyed || wb.IsDefeatedShot || wb._ap == null ||
                    wb._ap._type != Ammunition.Type.Missile || wb._launchPlatform == null ||
                    wb._launchPlatform.IsAirUnit || wb._launchPlatform._taskforce != host._taskforce)
                {
                    continue;
                }

                float interceptSpeed = wb._velocityInUnity > 1e-3f
                    ? wb._velocityInUnity
                    : wb._ap._maxVelocityInKnots * 0.0076554087f;
                float closing = interceptSpeed + Mathf.Max(0f, target._velocityInUnity);
                if (closing <= 1e-4f)
                    continue;

                float dist = Vector3.Distance(wb.transform.position, target.transform.position);
                float resTime = dist / closing;
                if (resTime > maxResolutionSec)
                    maxResolutionSec = resTime;

                float hostDist = Vector3.Distance(host.transform.position, target.transform.position);
                float flyEst = hostDist / closing;
                if (nextFlyoutSec <= 0f || flyEst < nextFlyoutSec)
                    nextFlyoutSec = flyEst;

                hasLiveInterceptor = true;
            }

            if (!hasLiveInterceptor)
                return false;

            // Estimate fastest ready time from host's operable SAM launchers (conservative fallback 3s).
            float fastestReadySec = 3.0f;
            if (host._obp?._launcherWeapons != null)
            {
                float best = float.PositiveInfinity;
                var launchers = host._obp._launcherWeapons;
                for (int i = 0; i < launchers.Count; i++)
                {
                    WeaponSystemLauncher wsl = launchers[i];
                    if (wsl == null || wsl.Inoperable.Value || wsl._isOffline || wsl._vwp == null)
                        continue;
                    float r = wsl._isReloading ? Mathf.Max(0f, wsl._remainingReloadTime) : 2.0f;
                    if (r < best)
                        best = r;
                }
                if (!float.IsInfinity(best))
                    fastestReadySec = best;
            }

            if (isMissile)
            {
                Missile m = (Missile)target;
                Vessel projectedTarget = FindClosestFriendlyVesselAlongAxis(host, m);
                ObjectBase axisVessel = projectedTarget != null ? (ObjectBase)projectedTarget : host;
                if (m._velocityInUnity <= 1e-5f)
                    return false;

                Vector3 toVessel = axisVessel.transform.position - m.transform.position;
                float dist = toVessel.magnitude;
                float closing = dist > 1e-4f
                    ? Vector3.Dot(m._velocityVecInUnity - axisVessel._velocityVecInUnity, toVessel / dist)
                    : 0f;
                if (closing <= 1e-5f)
                    return false;

                float tti = dist / closing;
                return AiAwsMath.ShouldHoldForClosingSalvoResolution(
                    policy,
                    hasLiveSurfaceInterceptor: true,
                    targetTtiSec: tti,
                    interceptResolutionSec: maxResolutionSec,
                    fastestLauncherReadySec: fastestReadySec,
                    nextFlyoutSec: nextFlyoutSec,
                    bufferSec: AiAwsMath.SalvoResolutionBufferSec);
            }

            // Hostile aircraft: closing uses TTI margin; non-closing/orbiting/receding checks 85% effective SAM max range.
            Vector3 toHost = host.transform.position - target.transform.position;
            float distToHost = toHost.magnitude;
            float closingToHost = distToHost > 1e-4f
                ? Vector3.Dot(target._velocityVecInUnity - host._velocityVecInUnity, toHost / distToHost)
                : 0f;

            if (closingToHost > 0.05f)
            {
                float tti = distToHost / closingToHost;
                return AiAwsMath.ShouldHoldForClosingSalvoResolution(
                    policy,
                    hasLiveSurfaceInterceptor: true,
                    targetTtiSec: tti,
                    interceptResolutionSec: maxResolutionSec,
                    fastestLauncherReadySec: fastestReadySec,
                    nextFlyoutSec: nextFlyoutSec,
                    bufferSec: AiAwsMath.SalvoResolutionBufferSec);
            }

            float assessmentWindowSec = maxResolutionSec + fastestReadySec + AiAwsMath.SalvoResolutionBufferSec;
            Vector3 projectedPos = target.transform.position + target._velocityVecInUnity * assessmentWindowSec;
            float projectedDistNm = Vector3.Distance(host.transform.position, projectedPos) / UnityPerNmi;
            float effMaxRangeNm = effectiveSamMaxRangeUnity / UnityPerNmi;
            return AiAwsMath.ShouldHoldForNonClosingAircraftResolution(
                policy,
                hasLiveSurfaceInterceptor: true,
                projectedDistAtResolutionNm: projectedDistNm,
                effectiveSamMaxRangeNm: effMaxRangeNm);
        }

        [HarmonyPatch(typeof(ObjectBase), "GetAamMissileInterceptPriority")]
        [HarmonyPrefix]
        private static bool GetAamMissileInterceptPriorityPrefix(
            ObjectBase __instance,
            Missile missile,
            float distanceInUnity,
            ref int __result)
        {
            if (!AiPlugin.IsActive || __instance == null)
                return true;

            if (missile == null || missile.IsDestroyed || !missile._isInterceptable ||
                !AiObservationHelper.IsMissileObservable(__instance, missile))
            {
                __result = 100;
                return false;
            }

            ObjectBase projectedTarget = FindClosestFriendlyVesselAlongAxis(__instance, missile);
            if (projectedTarget is not Vessel)
            {
                __result = 100;
                return false;
            }

            float distNm = distanceInUnity / UnityPerNmi;
            __result = Mathf.Clamp(Mathf.RoundToInt(distNm * 0.5f) + 1, 1, 99);
            return false;
        }

        [HarmonyPatch(typeof(AI), "AutoAttackOpponentInRange")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AutoAttackOpponentInRangeTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int patched = 0;
            for (int i = 0; i < codes.Count - 2; i++)
            {
                // Replace `missile.CurrentTarget == _baseObject` with observable closing-axis check.
                if (MethodGetCurrentTarget != null && codes[i].Calls(MethodGetCurrentTarget))
                {
                    // Find matching beq/bne/ceq pattern; keep patch conservative so we only rewrite equality check.
                    if (codes[i + 1].opcode == OpCodes.Ldarg_0 &&
                        i + 3 < codes.Count &&
                        codes[i + 2].opcode == OpCodes.Ldfld &&
                        codes[i + 2].operand is FieldInfo fi &&
                        fi.Name == "_baseObject" &&
                        codes[i + 3].Calls(AccessTools.Method(typeof(UnityEngine.Object), "op_Equality")))
                    {
                        // Stack order: [missile, host] -> call IsObservableClosingOnHost(missile, host) -> [bool]
                        codes[i].opcode = OpCodes.Nop;
                        codes[i].operand = null;
                        codes[i + 3].opcode = OpCodes.Call;
                        codes[i + 3].operand = HelperIsObservableClosingOnHost;
                        patched++;
                    }
                }
            }

            if (patched == 0)
                AiPlugin.Log?.LogWarning("[AI] AutoAttackOpponentInRange CurrentTarget anchor not found; left unchanged.");

            return codes;
        }

        private static bool IsObservableClosingOnHost(Missile missile, ObjectBase host)
        {
            if (missile == null || host == null || missile.IsDestroyed)
                return false;

            if (!AiObservationHelper.IsMissileObservable(host, missile))
                return false;

            Vector3 mPos = missile.transform.position;
            Vector3 mVel = missile._velocityVecInUnity;
            Vector3 hPos = host.transform.position;
            return AiSafetyMath.IsVesselAlongMissileAxis(
                mPos.x, mPos.z, mVel.x, mVel.z, hPos.x, hPos.z,
                AxisConeDeg, AxisMaxLateralCpaUnity);
        }

        internal static Vessel FindClosestFriendlyVesselAlongAxis(ObjectBase observer, Missile missile)
        {
            Taskforce tf = observer?._taskforce;
            if (tf?._taskforceUnits == null || missile == null)
                return null;

            Vector3 mPos = missile.transform.position;
            Vector3 mVel = missile._velocityVecInUnity;
            Vessel best = null;
            float bestDistSq = float.PositiveInfinity;

            var units = tf._taskforceUnits;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is not Vessel v || v.IsDestroyed)
                    continue;

                Vector3 vPos = v.transform.position;
                if (!AiSafetyMath.IsVesselAlongMissileAxis(
                        mPos.x, mPos.z, mVel.x, mVel.z, vPos.x, vPos.z,
                        AxisConeDeg, AxisMaxLateralCpaUnity))
                {
                    continue;
                }

                float dSq = (vPos - mPos).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = v;
                }
            }

            return best;
        }

        private static System.Func<ObjectBase, Missile, bool> CreateIgnoresMissileAccessor()
        {
            MethodInfo mi = AccessTools.Method(typeof(ObjectBase), "IgnoresMissile", new[] { typeof(Missile) });
            if (mi == null)
                return null;

            return AccessTools.MethodDelegate<System.Func<ObjectBase, Missile, bool>>(mi);
        }
    }
}
