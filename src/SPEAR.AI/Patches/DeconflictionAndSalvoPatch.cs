#nullable disable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Reflection.Emit;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Fixes ReactionTime.CanDeconflictTargets (removes formation-mate Tier-4 leak and checks
    /// SPEAR.EW C2 isolation), AI.CheckIfAlreadyHandled (deduplicates own weapons, filters
    /// _incomingWeapons by taskforce ownership, removes 0.01f seed, accounts for _salvoFireAmount),
    /// residual salvo sizing for Player + AI air/missile and surface AShM engagements (strictly
    /// honoring explicit WRA overrides), and linked-fire shot limiting for surface AShMs.
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class DeconflictionAndSalvoPatch
    {
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefLastSatTarget =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_lastSaturationCheckTarget");
        private static readonly AccessTools.FieldRef<AI, int> RefLastSatCommitted =
            AccessTools.FieldRefAccess<AI, int>("_lastSaturationCheckCommitted");
        private static readonly AccessTools.FieldRef<WeaponSystemLauncher, int> RefCurrentShotInSalvo =
            AccessTools.FieldRefAccess<WeaponSystemLauncher, int>("_currentShotInSalvo");

        private static readonly Func<AI, Dictionary<ObjectBase, (double launchTime, double hitTime)>, ObjectBase, float, bool> CallCheckTimers =
            CreateDelegate<Func<AI, Dictionary<ObjectBase, (double launchTime, double hitTime)>, ObjectBase, float, bool>>(
                typeof(AI), "CheckTimers",
                new[] { typeof(Dictionary<ObjectBase, (double launchTime, double hitTime)>), typeof(ObjectBase), typeof(float) });

        private static readonly Func<AI, string, AmmunitionParameters, int> CallGuidedSalvoPerTarget =
            CreateDelegate<Func<AI, string, AmmunitionParameters, int>>(
                typeof(AI), "GuidedSalvoPerTarget",
                new[] { typeof(string), typeof(AmmunitionParameters) });

        private static readonly Func<AI, Missile, bool> CallCanWaitForAawSalvo =
            CreateDelegate<Func<AI, Missile, bool>>(
                typeof(AI), "CanWaitForPlayerAawSalvoResolution",
                new[] { typeof(Missile) });

        private static readonly Func<ObjectBase, ObjectBase, float> CallClosingSpeedTowards =
            CreateStaticDelegate<Func<ObjectBase, ObjectBase, float>>(
                typeof(AI), "ClosingSpeedTowards",
                new[] { typeof(ObjectBase), typeof(ObjectBase) });

        private static readonly MethodInfo MethodSaturationSalvo =
            AccessTools.Method(typeof(AutoEngageRules), nameof(AutoEngageRules.SaturationSalvo));
        private static readonly MethodInfo HelperResolveSaturationOrDefault =
            AccessTools.Method(typeof(DeconflictionAndSalvoPatch), nameof(ResolveSaturationOrDefaultSalvo));
        private static readonly MethodInfo HelperComputeLinkedFireFlag =
            AccessTools.Method(typeof(DeconflictionAndSalvoPatch), nameof(ComputeLinkedFireFlagByIndex));
        private static readonly FieldInfo FieldLinkedFire =
            AccessTools.Field(typeof(WeaponParameters), nameof(WeaponParameters._linkedFire));
        private static readonly FieldInfo FieldShotsToFire =
            AccessTools.Field(typeof(EngageTask), nameof(EngageTask._shotsToFire));

        // Main-thread reusable scratch set for weapon deduplication across _incomingWeapons & _launchedWeapons.
        private static readonly HashSet<int> _countedWeaponIds = new HashSet<int>(64);

        // -----------------------------------------------------------------
        // 1. ReactionTime.CanDeconflictTargets (remove formation-mate leak)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.CanDeconflictTargets))]
        [HarmonyPrefix]
        private static bool CanDeconflictTargetsPrefix(ObjectBase unit, ref bool __result)
        {
            if (!AiPlugin.IsActive)
                return true;

            bool isVessel = unit is Vessel;
            bool alwaysAllow = Globals._alwaysAllowDeconfliction;
            bool enabled = unit != null && ReactionTime.EnabledFor(unit);
            int minTier = Globals._deconflictionMinDatalinkTier;

            if (!isVessel || alwaysAllow || !enabled || minTier <= 0)
            {
                __result = true;
                return false;
            }

            int ownTier = ReactionTime.DatalinkTier(unit);
            bool c2Isolated = EwC2AttackManager.TryGetVictimState(unit, out var snap) &&
                              (snap.LocalPlotOnly || snap.NoDeconflict);

            __result = AiEngagementMath.CanUnitDeconflict(
                isVessel,
                alwaysAllow,
                enabled,
                minTier,
                ownTier,
                c2Isolated);
            return false;
        }

        // -----------------------------------------------------------------
        // 2. AI.CheckIfAlreadyHandled (dedup, taskforce filter, 0f seed, _salvoFireAmount)
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "CheckIfAlreadyHandled")]
        [HarmonyPrefix]
        private static bool CheckIfAlreadyHandledPrefix(
            AI __instance,
            ObjectBase targetObject,
            float missileOffset,
            float torpedoOffset,
            bool shareWeaponsLink,
            bool onlyUsePD,
            bool ignoreAutomatic,
            ref bool __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || host._taskforce == null || host._taskforce._taskforceUnits == null)
            {
                __result = true;
                return false;
            }

            if (targetObject == null)
            {
                __result = true;
                return false;
            }

            Taskforce hostTf = host._taskforce;
            bool cannotDeconflict = shareWeaponsLink && ReactionTime.AppliesTo(targetObject) && !ReactionTime.CanDeconflictTargets(host);
            if (cannotDeconflict)
                shareWeaponsLink = false;

            if (shareWeaponsLink && targetObject.isUnit() && !targetObject.IsAirUnit && CallCheckTimers != null)
            {
                const float attackBracket = 20f;
                if (CallCheckTimers(__instance, hostTf._taskforceMissileTargets, targetObject, attackBracket) ||
                    CallCheckTimers(__instance, hostTf._taskforceTorpedoTargets, targetObject, attackBracket))
                {
                    __result = true;
                    return false;
                }
            }

            _countedWeaponIds.Clear();
            float rawMissileValue = 0f;
            float rawTorpedoValue = 0f;
            int missileCount = 0;
            int ashmCount = 0;
            int committedRounds = Mathf.RoundToInt(missileOffset + torpedoOffset);
            bool recordNormal = !onlyUsePD && !ignoreAutomatic;
            bool targetIsAir = targetObject.isAirTarget();
            bool hostIsAir = host.IsAirUnit;
            Doctrine.AwsDoctrineSnapshot hostAwsDoc = Doctrine.SpearAwsDoctrineManager.Resolve(host);
            bool countFriendlyAams = !hostIsAir && targetIsAir &&
                                     AiAwsMath.ShouldCountFriendlyAamInJointMode(hostAwsDoc.FezMezMode, !cannotDeconflict);

            AutoEngageRules.SaturationGoal goal = default;
            bool goalReady = false;

            if ((shareWeaponsLink || cannotDeconflict) && targetObject._incomingWeapons != null)
            {
                List<WeaponBase> incoming = targetObject._incomingWeapons;
                for (int i = 0; i < incoming.Count; i++)
                {
                    WeaponBase wb = incoming[i];
                    if (wb == null || wb.IsDestroyed || wb.IsDefeatedShot || wb._ap == null)
                        continue;

                    // Taskforce ownership filter: ignore weapons belonging to other taskforces.
                    Taskforce weaponTf = wb._launchPlatform?._taskforce ?? wb._taskforce;
                    if (weaponTf == null || !ReferenceEquals(weaponTf, hostTf))
                        continue;

                    if (cannotDeconflict && wb._launchPlatform != host)
                        continue;
                    if (ignoreAutomatic && wb._weaponSystem?._vwp != null && wb._weaponSystem._vwp._automatic)
                        continue;
                    if (!hostIsAir && targetIsAir && !countFriendlyAams && wb._launchPlatform != null && wb._launchPlatform.IsAirUnit)
                        continue;

                    if (wb is RBU)
                    {
                        _countedWeaponIds.Clear();
                        __result = true;
                        return false;
                    }

                    if (wb.UniqueID != 0)
                        _countedWeaponIds.Add(wb.UniqueID);

                    committedRounds++;
                    if (wb is Torpedo || wb is ASROC)
                    {
                        rawTorpedoValue += wb._ap._saturationValue;
                    }
                    else
                    {
                        rawMissileValue += wb._ap._saturationValue;
                        if (wb._ap._type == Ammunition.Type.Missile)
                        {
                            missileCount++;
                            if (!targetIsAir)
                                ashmCount++;
                        }
                    }
                }

                if (EvaluateTargetSaturated(
                        __instance, host, targetObject,
                        rawMissileValue, missileOffset, missileCount,
                        rawTorpedoValue, torpedoOffset,
                        committedRounds, ashmCount, !shareWeaponsLink, recordNormal,
                        ref goal, ref goalReady))
                {
                    _countedWeaponIds.Clear();
                    __result = true;
                    return false;
                }
            }

            float hostDist = (targetObject.transform.position - host.transform.position).magnitude;
            float hostMaxRange = __instance.MaxRangeForObject(targetObject);
            float hostEta = -1f;
            if (hostDist > hostMaxRange)
            {
                float hostSpeed = host._velocityInUnity;
                hostEta = hostSpeed > 0.001f ? (hostDist - hostMaxRange) / hostSpeed : float.MaxValue;
            }

            ObservableCollection<ObjectBase> units = hostTf._taskforceUnits;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase unit = units[i];
                if (unit == null || unit.IsDestroyed || unit.transform == null)
                    continue;
                if (!hostIsAir && unit.IsAirUnit && targetIsAir && !countFriendlyAams)
                    continue;
                if (!shareWeaponsLink && unit != host)
                    continue;

                // Queued engage tasks
                List<EngageTask> tasks = unit._currentEngageTasks;
                if (tasks != null)
                {
                    for (int t = 0; t < tasks.Count; t++)
                    {
                        EngageTask task = tasks[t];
                        if (task == null || task._targetObject != targetObject || task._ammunition?._ap == null)
                            continue;
                        if (ignoreAutomatic && unit.IsAutomaticEngagement(task))
                            continue;

                        AmmunitionParameters ap = task._ammunition._ap;
                        if (ap._type == Ammunition.Type.Projectile)
                            continue;

                        if (!IsUnitInContributionWindow(unit, host, targetObject, task._ammunition, hostEta))
                            continue;

                        if (ap._type == Ammunition.Type.RBU)
                        {
                            _countedWeaponIds.Clear();
                            __result = true;
                            return false;
                        }

                        int shots = task._shotsToFire > 0 ? task._shotsToFire : 1;
                        committedRounds += shots;
                        if (ap._type == Ammunition.Type.Torpedo || ap._type == Ammunition.Type.ASROC)
                        {
                            rawTorpedoValue += ap._saturationValue * shots;
                        }
                        else
                        {
                            rawMissileValue += ap._saturationValue * shots;
                            if (ap._type == Ammunition.Type.Missile)
                            {
                                missileCount += shots;
                                if (!targetIsAir)
                                    ashmCount += shots;
                            }
                        }
                    }
                }

                // Active weapon systems
                List<WeaponSystem> weaponSystems = unit._obp?._weaponSystems;
                if (weaponSystems != null)
                {
                    for (int w = 0; w < weaponSystems.Count; w++)
                    {
                        WeaponSystem ws = weaponSystems[w];
                        if (ws == null || ws.Inoperable.Value)
                            continue;
                        if (ignoreAutomatic && ws._vwp != null && ws._vwp._automatic)
                            continue;

                        WeaponSystemLauncher wsl = ws as WeaponSystemLauncher;
                        bool isHardpoint = ws.GetType() == typeof(WeaponSystemHardpoint);
                        if (wsl == null && !isHardpoint)
                            continue;

                        if (ws._isReloading && ws._remainingReloadTime > 15f &&
                            (!ws._executingEngageTask || ws._targetObject != targetObject || ws._ammoForEngage == null ||
                             (ws.getLoadedAmmoCount(ws._ammoForEngage) <= 0 && (wsl == null || !wsl.IsAwaitingReloadCycle))))
                        {
                            continue;
                        }

                        if (!shareWeaponsLink)
                        {
                            if (!(onlyUsePD && ws._vwp != null && ws._vwp._hasWarmUp && ws._vwp._magazineReloadTime > 15f) &&
                                ws._launchedWeapons != null)
                            {
                                List<WeaponBase> launched = ws._launchedWeapons;
                                for (int l = 0; l < launched.Count; l++)
                                {
                                    WeaponBase lw = launched[l];
                                    if (lw == null || lw.IsDestroyed || lw.IsDefeatedShot || lw._ap == null)
                                        continue;
                                    if (lw.CurrentIntendedTargetObject != targetObject)
                                        continue;

                                    // Deduplicate against _incomingWeapons when !CanDeconflictTargets already counted this weapon.
                                    if (lw.UniqueID != 0 && !_countedWeaponIds.Add(lw.UniqueID))
                                        continue;

                                    if (lw is RBU)
                                    {
                                        _countedWeaponIds.Clear();
                                        __result = true;
                                        return false;
                                    }

                                    committedRounds++;
                                    if (lw is Torpedo || lw is ASROC)
                                    {
                                        rawTorpedoValue += lw._ap._saturationValue;
                                    }
                                    else
                                    {
                                        rawMissileValue += lw._ap._saturationValue;
                                        if (lw._ap._type == Ammunition.Type.Missile)
                                        {
                                            missileCount++;
                                            if (!targetIsAir)
                                                ashmCount++;
                                        }
                                    }
                                }
                            }
                        }

                        if (!ws._executingEngageTask || ws._targetObject != targetObject || ws._ammoForEngage?._ap == null)
                            continue;

                        AmmunitionParameters wsAp = ws._ammoForEngage._ap;
                        if (wsAp._type == Ammunition.Type.Projectile)
                            continue;

                        if (wsAp._requiresGuidance && ws._vwp?._associatedSensors != null &&
                            ws._vwp._associatedSensors.Count > 0 && !ws._vwp._autoEnableSensor)
                        {
                            bool sensorOn = false;
                            List<SensorSystem> sensors = ws._vwp._associatedSensors;
                            for (int s = 0; s < sensors.Count; s++)
                            {
                                if (sensors[s] != null && sensors[s].IsOn.Value)
                                {
                                    sensorOn = true;
                                    break;
                                }
                            }
                            if (!sensorOn)
                                continue;
                        }

                        if (!IsUnitInContributionWindow(unit, host, targetObject, ws._ammoForEngage, hostEta))
                            continue;

                        if (wsAp._type == Ammunition.Type.RBU)
                        {
                            _countedWeaponIds.Clear();
                            __result = true;
                            return false;
                        }

                        int remainingShots = (wsl != null && wsl._vwp != null && RefCurrentShotInSalvo != null)
                            ? AiEngagementMath.RemainingLauncherSalvoShots(wsl._vwp._salvoFireAmount, RefCurrentShotInSalvo(wsl))
                            : 1;

                        committedRounds += remainingShots;
                        if (wsAp._type == Ammunition.Type.Torpedo || wsAp._type == Ammunition.Type.ASROC)
                        {
                            rawTorpedoValue += wsAp._saturationValue * remainingShots;
                        }
                        else
                        {
                            rawMissileValue += wsAp._saturationValue * remainingShots;
                            if (wsAp._type == Ammunition.Type.Missile)
                            {
                                missileCount += remainingShots;
                                if (!targetIsAir)
                                    ashmCount += remainingShots;
                            }
                        }
                    }
                }

                if (EvaluateTargetSaturated(
                        __instance, host, targetObject,
                        rawMissileValue, missileOffset, missileCount,
                        rawTorpedoValue, torpedoOffset,
                        committedRounds, ashmCount, !shareWeaponsLink, recordNormal,
                        ref goal, ref goalReady))
                {
                    _countedWeaponIds.Clear();
                    __result = true;
                    return false;
                }

                if (!shareWeaponsLink)
                    break;
            }

            _countedWeaponIds.Clear();
            __result = false;
            return false;
        }

        private static bool EvaluateTargetSaturated(
            AI ai,
            ObjectBase host,
            ObjectBase targetObject,
            float rawMissileValue,
            float missileOffset,
            int missileCount,
            float rawTorpedoValue,
            float torpedoOffset,
            int committedRounds,
            int ashmCount,
            bool ownShotsOnly,
            bool recordNormal,
            ref AutoEngageRules.SaturationGoal goal,
            ref bool goalReady)
        {
            if (RefLastSatTarget != null) RefLastSatTarget(ai) = targetObject;
            if (RefLastSatCommitted != null) RefLastSatCommitted(ai) = committedRounds;

            if (recordNormal)
            {
                AiRuntimeState.RecordLastSaturation(
                    host.UniqueID,
                    targetObject.UniqueID,
                    committedRounds,
                    rawMissileValue,
                    rawTorpedoValue,
                    ashmCount);
            }

            if (!goalReady)
            {
                goal = AutoEngageRules.GetSaturationGoal(host, targetObject);
                goalReady = true;
            }

            if (goal.IsSet)
            {
                bool goalMet = AutoEngageRules.SaturationGoalMet(in goal, host, targetObject, committedRounds, ownShotsOnly);
                if (goalMet)
                    return true;

                // Honor SLS/SSL/SSS wave cadence while committed shots are in flight below the WRA saturation ceiling.
                // SLS waits after 1 round; SSL waits after 2 rounds; SSS never waits.
                if (committedRounds > 0 && host is Vessel && targetObject.isAirTarget())
                {
                    SalvoFiringPolicy wraPolicy = HonestThreatGatingPatch.ResolveSalvoPolicy(host, targetObject);
                    if (AiAwsMath.HasCompletedSalvoWave(wraPolicy, committedRounds) &&
                        HonestThreatGatingPatch.CanWaitForAawSalvoResolution(
                            host, targetObject, wraPolicy, ai.MaxRangeForObject(targetObject)))
                    {
                        return true;
                    }
                }
                return false;
            }

            bool missileHandled = AiEngagementMath.IsSaturationMet(rawMissileValue, missileOffset, targetObject.MissilesToSaturateValue);
            if (!missileHandled && host is Vessel && targetObject.isAirTarget())
            {
                SalvoFiringPolicy policy = HonestThreatGatingPatch.ResolveSalvoPolicy(host, targetObject);
                if (AiAwsMath.HasCompletedSalvoWave(policy, committedRounds))
                {
                    missileHandled = HonestThreatGatingPatch.CanWaitForAawSalvoResolution(
                        host, targetObject, policy, ai.MaxRangeForObject(targetObject));
                }
            }

            if (missileHandled)
                return true;

            return AiEngagementMath.IsSaturationMet(rawTorpedoValue, torpedoOffset, targetObject.TorpedoesToSaturateValue);
        }

        private static bool IsUnitInContributionWindow(
            ObjectBase unit,
            ObjectBase host,
            ObjectBase target,
            Ammunition ammo,
            float hostEta)
        {
            if (unit == host)
                return true;

            float dist = (target.transform.position - unit.transform.position).magnitude;
            float maxRange = unit.GetMaxRangeForAmmo(ammo, target);
            if (dist <= maxRange)
                return true;

            if (unit is Vessel || unit is Submarine)
            {
                float closing = CallClosingSpeedTowards != null ? CallClosingSpeedTowards(unit, target) : 0f;
                if (closing < 0.001f)
                    return false;

                float eta = (dist - maxRange) / closing;
                if (target is Vessel || target is Submarine)
                    return eta <= 240f;
                if (target is Aircraft || target is Helicopter)
                    return eta <= 60f;
                if (target.isWeapon())
                    return eta <= 10f;
                return true;
            }

            if (unit is Aircraft || unit is Helicopter)
            {
                float speed = unit._velocityInUnity;
                float eta = speed > 0.001f ? (dist - maxRange) / speed : float.MaxValue;
                if (eta > 60f && eta - hostEta > 20f)
                    return false;
            }

            return true;
        }

        // -----------------------------------------------------------------
        // 3. Residual salvo math (Player + AI parity) & surface AShM salvos
        //    Strictly honors explicit WRA Count/HitProbability overrides.
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "AutoAttackOpponentInRange")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AutoAttackOpponentInRangeSalvoTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int patched = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (MethodSaturationSalvo != null && codes[i].Calls(MethodSaturationSalvo))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = HelperResolveSaturationOrDefault;
                    patched++;
                }
            }

            if (patched == 0)
                AiPlugin.Log?.LogWarning("[AI] AutoAttackOpponentInRange SaturationSalvo anchor not found; residual salvo hook skipped.");

            return codes;
        }

        [HarmonyPatch(typeof(AI), "RuleShotSize")]
        [HarmonyPostfix]
        private static void RuleShotSizeWaveCapPostfix(
            AI __instance,
            ObjectBase targetObject,
            Ammunition ammo,
            string ammoName,
            ref int __result)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null ||
                targetObject == null || ammo?._ap == null || __result <= 0)
                return;

            ObjectBase host = RefAiBaseObject(__instance);
            if (!(host is Vessel) || !targetObject.isAirTarget() || ammo._ap._type != Ammunition.Type.Missile)
                return;

            SalvoFiringPolicy policy = HonestThreatGatingPatch.ResolveSalvoPolicy(host, targetObject);
            int readyAmmo = host.getAmmunitionAmountByName(ammoName);
            int channelCap = readyAmmo;
            if (ammo._ap._requiresGuidance && CallGuidedSalvoPerTarget != null)
                channelCap = Math.Max(1, CallGuidedSalvoPerTarget(__instance, ammoName, ammo._ap));

            int desiredCeiling = Math.Max(1, Mathf.CeilToInt(targetObject.MissilesToSaturateValue));
            if (policy == SalvoFiringPolicy.Sss)
            {
                __result = AiAwsMath.ComputeWaveShotCap(policy, Math.Max(__result, Math.Min(desiredCeiling, readyAmmo)), channelCap);
            }
            else
            {
                __result = AiAwsMath.ComputeWaveShotCap(policy, Math.Max(__result, desiredCeiling), channelCap);
            }
        }

        private static int? ResolveSaturationOrDefaultSalvo(
            ObjectBase shooter,
            AmmunitionParameters ap,
            ObjectBase target,
            int maxShot,
            int committedRounds)
        {
            int? wraSalvo = AutoEngageRules.SaturationSalvo(shooter, ap, target, maxShot, committedRounds);
            if (!AiPlugin.IsActive || wraSalvo.HasValue)
                return wraSalvo;

            if (shooter is Vessel && target != null && ap != null && ap._type == Ammunition.Type.Missile)
            {
                int readyAmmo = shooter.getAmmunitionAmountByName(ap._ammunitionFileName);
                bool hasSnapshot = AiRuntimeState.TryGetLastSaturation(shooter.UniqueID, target.UniqueID, out var snap);

                if (target.isAirTarget())
                {
                    float committedVal = hasSnapshot ? snap.CommittedMissileValue : Math.Max(0, committedRounds);
                    int channelCap = readyAmmo;
                    if (ap._requiresGuidance && shooter._ai != null && CallGuidedSalvoPerTarget != null)
                        channelCap = Math.Max(1, CallGuidedSalvoPerTarget(shooter._ai, ap._ammunitionFileName, ap));

                    int residual = AiEngagementMath.ComputeDefaultAirResidualSalvo(
                        target.MissilesToSaturateValue,
                        committedVal,
                        channelCap,
                        readyAmmo);
                    if (residual <= 0)
                        return 0;

                    SalvoFiringPolicy policy = HonestThreatGatingPatch.ResolveSalvoPolicy(shooter, target);
                    return AiAwsMath.ComputeWaveShotCap(policy, residual, channelCap);
                }

                // Dedicated primary ASuW missiles only: never dump secondary-mode AAW SAMs (e.g. SA-N-6)
                // or ASW missiles at full AShM saturation levels.
                if (target is Vessel || target is LandUnit)
                {
                    if (ap._targetType != Ammunition.Target.ASuW)
                        return Math.Min(1, Math.Max(0, readyAmmo));

                    int queuedOwnRounds = CountQueuedRoundsForAmmo(shooter, ap._ammunitionFileName);
                    int uncommittedReady = Math.Max(0, readyAmmo - queuedOwnRounds);
                    float committedSat = hasSnapshot ? snap.CommittedMissileValue : Math.Max(0, committedRounds);
                    float perRoundSat = ap._saturationValue > 0.1f ? ap._saturationValue : 1f;

                    return AiEngagementMath.ComputeDefaultAshmResidualSalvo(
                        target.MissilesToSaturateValue,
                        perRoundSat,
                        committedSat,
                        uncommittedReady,
                        maxPerShipSalvo: 4,
                        maxTotalRounds: AutoEngageRules.MaxSaturationRounds);
                }
            }

            return null;
        }

        // -----------------------------------------------------------------
        // 4. ObjectBase.HandleEngageTasks: include surface AShMs in linked-fire limit
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.HandleEngageTasks))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> HandleEngageTasksLinkedFireTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int linkedIdx = -1;
            for (int i = 2; i < codes.Count - 4; i++)
            {
                if (FieldLinkedFire != null && codes[i].LoadsField(FieldLinkedFire) &&
                    (codes[i + 1].opcode == OpCodes.Brfalse || codes[i + 1].opcode == OpCodes.Brfalse_S))
                {
                    linkedIdx = i;
                    break;
                }
            }

            if (linkedIdx < 0)
            {
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks _linkedFire anchor not found; AShM linked-fire fix skipped.");
                return codes;
            }

            // Locate flag6 local instruction from `int num7 = (flag6 ? (_currentEngageTasks[i]._shotsToFire - num6) : int.MaxValue);`
            CodeInstruction flag6LoadInstr = null;
            for (int j = linkedIdx + 2; j < Math.Min(codes.Count, linkedIdx + 12); j++)
            {
                if (GetLdLocIndex(codes[j]) >= 0 && j + 1 < codes.Count &&
                    (codes[j + 1].opcode == OpCodes.Brtrue || codes[j + 1].opcode == OpCodes.Brtrue_S ||
                     codes[j + 1].opcode == OpCodes.Brfalse || codes[j + 1].opcode == OpCodes.Brfalse_S))
                {
                    flag6LoadInstr = codes[j].Clone();
                    break;
                }
            }

            // Find the enclosing `ldloc <i>` used to load `_currentEngageTasks[i]`
            // inside `if (!flag5 && value[0]._vwp._linkedFire)`.
            CodeInstruction iLoadInstr = null;
            for (int j = linkedIdx + 2; j < Math.Min(codes.Count, linkedIdx + 25); j++)
            {
                if (FieldShotsToFire != null && codes[j].LoadsField(FieldShotsToFire))
                {
                    for (int k = j - 1; k >= linkedIdx && k >= j - 6; k--)
                    {
                        if (codes[k].opcode == OpCodes.Callvirt && codes[k].operand is MethodInfo mi && mi.Name == "get_Item" &&
                            k >= 1 && GetLdLocIndex(codes[k - 1]) >= 0)
                        {
                            iLoadInstr = codes[k - 1].Clone();
                            break;
                        }
                    }
                    break;
                }
            }

            // Find `ap` local instruction from the preceding `bool flag6 = ap._type == Torpedo` check right before `_linkedFire`.
            CodeInstruction apLoadInstr = null;
            for (int j = linkedIdx - 1; j >= Math.Max(0, linkedIdx - 40); j--)
            {
                if (codes[j].opcode == OpCodes.Ldfld && codes[j].operand is FieldInfo fi && fi.Name == "_type" &&
                    fi.DeclaringType == typeof(AmmunitionParameters) && j >= 1 && GetLdLocIndex(codes[j - 1]) >= 0)
                {
                    apLoadInstr = codes[j - 1].Clone();
                    break;
                }
            }

            if (flag6LoadInstr == null || iLoadInstr == null || apLoadInstr == null)
            {
                AiPlugin.Log?.LogWarning($"[AI] HandleEngageTasks linked-fire locals not resolved (flag6={flag6LoadInstr != null}, i={iLoadInstr != null}, ap={apLoadInstr != null}); skipped.");
                return codes;
            }

            // Find the start of `if (!flag5 && value[0]._vwp._linkedFire)`: walk back from `linkedIdx` to `ldloc flag5`.
            int insertAt = -1;
            for (int j = linkedIdx - 1; j >= Math.Max(0, linkedIdx - 16); j--)
            {
                if (codes[j].opcode == OpCodes.Brtrue || codes[j].opcode == OpCodes.Brtrue_S)
                {
                    insertAt = j - 1;
                    break;
                }
            }

            if (insertAt < 0)
            {
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks _linkedFire insert point not found; skipped.");
                return codes;
            }

            // 1. Guard against Mono/HarmonyX nested-leave fallthrough from the `foreach (_launcherWeapons)`
            //    block immediately preceding `DM.Log("Engages...")` (IL_109d: leave IL_2192 -> endfinally -> IL_10b0):
            //    on Sea Power [stable] with DMD transpiling, exiting two nested try/finally blocks at once
            //    can fall through into `DM.Log("Engages...")` + `value[0]` after `value` is empty (count=0).
            //    Redirect the nested leave to `IL_2182` (the existing outer `leave.s IL_2192`) and add a
            //    `value.Count == 0` guard right at `IL_10b0` reusing `IL_2182`.
            ApplyWeaponBaseLeaveGuard(codes);

            // 2. Build exact matching stloc instruction reusing original LocalBuilder operand.
            CodeInstruction flag6StoreInstr = MakeMatchingStLoc(flag6LoadInstr);

            // Inject: flag6 = ComputeLinkedFireFlagByIndex(this, i, ap, flag6);
            // Passing `i` directly avoids injecting List<EngageTask>.get_Item calls and guards bounds safely.
            var inject = new List<CodeInstruction>
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                iLoadInstr,
                apLoadInstr,
                flag6LoadInstr,
                new CodeInstruction(OpCodes.Call, HelperComputeLinkedFireFlag),
                flag6StoreInstr
            };

            // Preserve any branch label targeting insertAt by keeping codes[insertAt] in place
            // and moving its original opcode/operand after the injected block (avoids mscorlib Label CS7069).
            var origStart = new CodeInstruction(codes[insertAt].opcode, codes[insertAt].operand);
            codes[insertAt].opcode = inject[0].opcode;
            codes[insertAt].operand = inject[0].operand;
            inject.RemoveAt(0);
            inject.Add(origStart);
            codes.InsertRange(insertAt + 1, inject);
            return codes;
        }

        private static void ApplyWeaponBaseLeaveGuard(List<CodeInstruction> codes)
        {
            MethodInfo listCountGetter = AccessTools.PropertyGetter(typeof(List<WeaponSystem>), nameof(List<WeaponSystem>.Count));
            if (listCountGetter == null)
                return;

            // Locate `if (!(_currentEngageTasks[i]._targetObject is WeaponBase)) continue;` -> `brfalse IL_2182`.
            int weaponBaseCheckIdx = -1;
            object outerLeaveOperand = null;
            for (int k = 0; k < codes.Count - 2; k++)
            {
                if (codes[k].opcode == OpCodes.Isinst &&
                    codes[k].operand is Type t && t == typeof(WeaponBase) &&
                    (codes[k + 1].opcode == OpCodes.Brfalse || codes[k + 1].opcode == OpCodes.Brfalse_S) &&
                    codes[k + 1].operand != null)
                {
                    weaponBaseCheckIdx = k;
                    outerLeaveOperand = codes[k + 1].operand;
                    break;
                }
            }

            if (weaponBaseCheckIdx < 0 || outerLeaveOperand == null)
            {
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks WeaponBase leave-guard anchor not found.");
                return;
            }

            // Find the end of the `foreach (WeaponSystemLauncher)` loop (`leave IL_2192` followed by `endfinally` and `IL_10b0`).
            int endFinallyIdx = -1;
            for (int k = weaponBaseCheckIdx + 2; k < Math.Min(codes.Count - 3, weaponBaseCheckIdx + 80); k++)
            {
                if (codes[k].opcode == OpCodes.Endfinally)
                {
                    endFinallyIdx = k;
                    break;
                }
            }

            if (endFinallyIdx < 0)
            {
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks WeaponBase endfinally anchor not found.");
                return;
            }

            // Redirect nested `leave IL_2192` inside the foreach block to `outerLeaveOperand` (IL_2182).
            for (int k = endFinallyIdx - 1; k >= Math.Max(weaponBaseCheckIdx, endFinallyIdx - 10); k--)
            {
                if (codes[k].opcode == OpCodes.Leave || codes[k].opcode == OpCodes.Leave_S)
                {
                    codes[k].operand = outerLeaveOperand;
                    break;
                }
            }

            // Locate `ldloc value` from the preceding `if (value.Count == 0)` check (`callvirt List<WeaponSystem>::get_Count`).
            CodeInstruction valueLoadInstr = null;
            for (int k = weaponBaseCheckIdx - 1; k >= Math.Max(0, weaponBaseCheckIdx - 200); k--)
            {
                if (codes[k].Calls(listCountGetter) && k >= 1 && GetLdLocIndex(codes[k - 1]) >= 0)
                {
                    valueLoadInstr = codes[k - 1].Clone();
                    break;
                }
            }

            int engagesStartIdx = endFinallyIdx + 1;
            if (valueLoadInstr == null || engagesStartIdx >= codes.Count)
                return;

            // Preserve any branch label targeting IL_10b0 (`engagesStartIdx`) by overwriting in place.
            var origEngagesStart = new CodeInstruction(codes[engagesStartIdx].opcode, codes[engagesStartIdx].operand);
            codes[engagesStartIdx].opcode = valueLoadInstr.opcode;
            codes[engagesStartIdx].operand = valueLoadInstr.operand;
            codes.InsertRange(engagesStartIdx + 1, new[]
            {
                new CodeInstruction(OpCodes.Callvirt, listCountGetter),
                new CodeInstruction(OpCodes.Brfalse, outerLeaveOperand),
                origEngagesStart
            });
        }

        private static int CountQueuedRoundsForAmmo(ObjectBase shooter, string ammoId)
        {
            if (shooter?._currentEngageTasks == null || string.IsNullOrEmpty(ammoId))
                return 0;

            int total = 0;
            List<EngageTask> tasks = shooter._currentEngageTasks;
            for (int i = 0; i < tasks.Count; i++)
            {
                EngageTask task = tasks[i];
                if (task != null && task._ammoId == ammoId && task._shotsToFire > 0)
                    total += task._shotsToFire;
            }
            return total;
        }

        private static bool ComputeLinkedFireFlagByIndex(
            ObjectBase host,
            int taskIndex,
            AmmunitionParameters ap,
            bool vanillaFlag)
        {
            if (!AiPlugin.IsActive || host?._currentEngageTasks == null || ap == null)
                return vanillaFlag;
            if (taskIndex < 0 || taskIndex >= host._currentEngageTasks.Count)
                return vanillaFlag;

            EngageTask task = host._currentEngageTasks[taskIndex];
            if (task == null)
                return vanillaFlag;

            bool isTorpedo = ap._type == Ammunition.Type.Torpedo;
            bool isVessel = host is Vessel;
            bool isMissile = ap._type == Ammunition.Type.Missile;
            bool isAutoAttack = task._isAutoAttack;
            bool isAirTarget = task._targetObject != null && task._targetObject.isAirTarget();
            return AiEngagementMath.ShouldIncludeInLinkedFireShotLimit(
                isTorpedo, isVessel, isMissile, isAutoAttack, isAirTarget);
        }

        private static int GetLdLocIndex(CodeInstruction ci)
        {
            if (ci.opcode == OpCodes.Ldloc_0) return 0;
            if (ci.opcode == OpCodes.Ldloc_1) return 1;
            if (ci.opcode == OpCodes.Ldloc_2) return 2;
            if (ci.opcode == OpCodes.Ldloc_3) return 3;
            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc)
            {
                if (ci.operand is LocalBuilder lb) return lb.LocalIndex;
                if (ci.operand is int idx) return idx;
                if (ci.operand is byte b) return b;
            }
            return -1;
        }

        private static CodeInstruction MakeMatchingStLoc(CodeInstruction ldloc)
        {
            if (ldloc.opcode == OpCodes.Ldloc_0) return new CodeInstruction(OpCodes.Stloc_0);
            if (ldloc.opcode == OpCodes.Ldloc_1) return new CodeInstruction(OpCodes.Stloc_1);
            if (ldloc.opcode == OpCodes.Ldloc_2) return new CodeInstruction(OpCodes.Stloc_2);
            if (ldloc.opcode == OpCodes.Ldloc_3) return new CodeInstruction(OpCodes.Stloc_3);
            if (ldloc.opcode == OpCodes.Ldloc_S) return new CodeInstruction(OpCodes.Stloc_S, ldloc.operand);
            return new CodeInstruction(OpCodes.Stloc, ldloc.operand);
        }

        private static T CreateDelegate<T>(Type type, string methodName, Type[] argTypes) where T : Delegate
        {
            MethodInfo mi = AccessTools.Method(type, methodName, argTypes);
            return mi != null ? AccessTools.MethodDelegate<T>(mi) : null;
        }

        private static T CreateStaticDelegate<T>(Type type, string methodName, Type[] argTypes) where T : Delegate
        {
            MethodInfo mi = AccessTools.Method(type, methodName, argTypes);
            return mi != null ? (T)Delegate.CreateDelegate(typeof(T), mi) : null;
        }
    }
}
