#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using SPEAR.Ai.Doctrine;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Implements Wave 2B Air Defense / AWS runtime doctrine:
    /// 1. Auto-Special / Auto-SM Tier 4-5 Act-phase hesitation reduction:
    ///    - 0.5x ReactionTime.Acquisition (Priority.High so SPEAR.EW jamming penalty still applies after)
    ///    - 0.25x (floor 0.5 s) ObjectBase.HandleEngageTasks _engageDelay
    /// 2. Manual mode disables autonomous AAW SAM prep &amp; launch (AShMs, guns, CIWS unaffected).
    /// 3. Auto-Semi-Auto &amp; Auto-SM (aircraft) auto-prep/slew + rate-limited tactical alert + hold
    ///    until manual order or persistent Ctrl+Shift+A TAO target clearance.
    /// 4. Friendly-fighter corridor safety guard (all modes, SARH/ARH vs hostile aircraft, vampires exempt).
    /// 5. FEZ / MEZ airspace deconfliction (ship-side hold + CAP exclusion inside effective MEZ union).
    /// 6. Area-AAW Coordinator soft target assignment yield (with self-defense &amp; leaker override).
    /// Zero allocations on all hot paths.
    /// </summary>
    [HarmonyPatch]
    internal static class AwsModeAndDeconflictionPatch
    {
        private const float UnityPerNmi = 27.559496f;
        private const float CapCoverMaxRangeNm = 60.0f;

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");

        private static readonly Func<AI, ObjectBase, bool> CallIsOrderedTarget =
            CreateDelegate<Func<AI, ObjectBase, bool>>(typeof(AI), nameof(AI.IsOrderedTarget), new[] { typeof(ObjectBase) });

        private static readonly MethodInfo MethodInsertEngageTask =
            AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.InsertEngageTask));

        private static readonly MethodInfo MethodListAddObject =
            AccessTools.Method(typeof(List<ObjectBase>), nameof(List<ObjectBase>.Add), new[] { typeof(ObjectBase) });

        private static readonly FieldInfo FieldAutoAcquiredTargets =
            AccessTools.Field(typeof(AI), "_autoAcquiredTargets");

        private static readonly FieldInfo FieldEngageDelay =
            AccessTools.Field(typeof(WeaponSystem), nameof(WeaponSystem._engageDelay));

        private static readonly FieldInfo FieldVwp =
            AccessTools.Field(typeof(WeaponSystem), nameof(WeaponSystem._vwp));

        private static readonly MethodInfo MethodListWsGetItem =
            AccessTools.PropertyGetter(typeof(List<WeaponSystem>), "Item");

        private static readonly MethodInfo HelperAdjustEngageDelay =
            AccessTools.Method(typeof(AwsModeAndDeconflictionPatch), nameof(AdjustEngageDelayForAws));

        private static readonly MethodInfo HelperFilterShotsForAwsLaunch =
            AccessTools.Method(typeof(AwsModeAndDeconflictionPatch), nameof(FilterShotsForAwsLaunch));

        private static readonly MethodInfo HelperShouldSkipCapAutoAcquire =
            AccessTools.Method(typeof(AwsModeAndDeconflictionPatch), nameof(ShouldSkipCapAutoAcquire));

        private static readonly List<WeaponSystem> PrepSystemsScratch = new List<WeaponSystem>(16);

        // -----------------------------------------------------------------
        // 1. Auto-Special / Auto-SM Tier 4-5 Acquisition discount
        //    Runs at Priority.High so it executes BEFORE SPEAR.EW's jamming penalty!
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.Acquisition))]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void AcquisitionAutoSpecialDiscount(ObjectBase unit, ObjectBase target, ref float __result)
        {
            if (!AiPlugin.IsActive || __result <= 0f || unit == null || target == null)
                return;

            if (!(unit is Vessel) && !(unit is LandUnit))
                return;

            if (!target.isAirTarget())
                return;

            AwsDoctrineSnapshot doc = SpearAwsDoctrineManager.Resolve(unit);
            int tier = ReactionTime.DatalinkTier(unit);
            bool c2Isolated = AiAawcCoordinator.IsUnitC2Isolated(unit);
            bool isMissile = target.isWeapon();

            __result = AiAwsMath.ComputeAutoSpecialAcquisition(
                __result,
                doc.AwsMode,
                tier,
                c2Isolated,
                isAirTarget: true,
                isMissileTarget: isMissile);
        }

        // -----------------------------------------------------------------
        // 2. Auto-Special / Auto-SM Tier 4-5 _engageDelay discount (0.25x, floor 0.5s)
        //    Applied strictly to the exact WeaponSystemLauncher executing an autonomous AAW SAM task.
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.HandleEngageTasks))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> HandleEngageTasksAwsDelayTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            if (FieldEngageDelay == null || FieldVwp == null || HelperAdjustEngageDelay == null)
                return codes;

            int patched = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (!codes[i].StoresField(FieldEngageDelay))
                    continue;

                // Only patch randomized `ws._engageDelay = rnd.NextDouble() * ws._vwp._maxReactiontime` stores
                // (never copy stores like `item7._engageDelay = value[0]._engageDelay`).
                if (i >= 2 && codes[i - 1].opcode == OpCodes.Mul)
                {
                    CodeInstruction wsLoad = null;
                    CodeInstruction wsIndexLoad = null;
                    bool isArrayElemZero = false;
                    for (int k = i - 2; k >= Math.Max(0, i - 18); k--)
                    {
                        if (codes[k].LoadsField(FieldVwp) && k >= 1)
                        {
                            wsLoad = codes[k - 1].Clone();
                            if (k >= 3 && codes[k - 1].opcode == OpCodes.Callvirt &&
                                codes[k - 1].operand is MethodInfo gm && gm.Name == "get_Item")
                            {
                                wsLoad = codes[k - 3].Clone();
                                wsIndexLoad = codes[k - 2].Clone();
                                isArrayElemZero = true;
                            }
                            break;
                        }
                    }

                    if (wsLoad == null)
                        continue;

                    var origStore = new CodeInstruction(codes[i].opcode, codes[i].operand);
                    codes[i].opcode = OpCodes.Ldarg_0;
                    codes[i].operand = null;
                    if (isArrayElemZero && MethodListWsGetItem != null)
                    {
                        codes.InsertRange(i + 1, new[]
                        {
                            wsLoad,
                            wsIndexLoad,
                            new CodeInstruction(OpCodes.Callvirt, MethodListWsGetItem),
                            new CodeInstruction(OpCodes.Call, HelperAdjustEngageDelay),
                            origStore
                        });
                        i += 4;
                    }
                    else
                    {
                        codes.InsertRange(i + 1, new[]
                        {
                            wsLoad,
                            new CodeInstruction(OpCodes.Call, HelperAdjustEngageDelay),
                            origStore
                        });
                        i += 3;
                    }
                    patched++;
                }
            }

            if (patched == 0)
                AiPlugin.Log?.LogWarning("[AI] HandleEngageTasks _engageDelay anchor not found; AWS delay discount skipped.");

            return codes;
        }

        private static float AdjustEngageDelayForAws(float rawDelay, ObjectBase host, WeaponSystem ws)
        {
            if (!AiPlugin.IsActive || rawDelay <= 0f || host == null || ws == null)
                return rawDelay;

            // Read _takenEngageTask (set BEFORE _engageDelay in both value[0] and linked item6 paths;
            // _isAutoEngaging and _targetObject are assigned AFTER _engageDelay on vanilla [stable]).
            if (!(ws is WeaponSystemLauncher))
                return rawDelay;

            EngageTask task = ws._takenEngageTask;
            if (task == null || !task._isAutoAttack || task._ammunition?._ap == null || task._targetObject == null)
                return rawDelay;

            AmmunitionParameters ap = task._ammunition._ap;
            if (ap._type != Ammunition.Type.Missile || ap._targetType != Ammunition.Target.AAW)
                return rawDelay;

            if (!task._targetObject.isAirTarget())
                return rawDelay;

            if (!(host is Vessel) && !(host is LandUnit))
                return rawDelay;

            AwsDoctrineSnapshot doc = SpearAwsDoctrineManager.Resolve(host);
            int tier = ReactionTime.DatalinkTier(host);
            if (tier < 4)
                return rawDelay;

            bool c2Isolated = AiAawcCoordinator.IsUnitC2Isolated(host);
            return AiAwsMath.ComputeAutoSpecialEngageDelay(
                rawDelay,
                doc.AwsMode,
                tier,
                isC2Isolated: c2Isolated,
                isAirTarget: true,
                isMissileTarget: task._targetObject.isWeapon());
        }

        // -----------------------------------------------------------------
        // 3. Manual mode disables autonomous AAW SAM prep/slew
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "PrepareLaunchersForClosingThreats")]
        [HarmonyPrefix]
        private static bool PrepareLaunchersManualPrefix(AI __instance)
        {
            if (!AiPlugin.IsActive || __instance == null || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || (!(host is Vessel) && !(host is LandUnit)))
                return true;

            AwsDoctrineSnapshot doc = SpearAwsDoctrineManager.Resolve(host);
            return AiAwsMath.ShouldAutoPrepSam(doc.AwsMode, isAawSam: true);
        }

        // -----------------------------------------------------------------
        // 4. AI.AutoAttackOpponentInRange: CAP MEZ exclusion + AWS / Semi-Auto /
        //    Corridor / FEZ-MEZ / AAWC launch gates
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AI), "AutoAttackOpponentInRange")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AutoAttackOpponentInRangeAwsTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int capPatched = PatchCapAutoAcquireMezExclusion(codes);
            int launchPatched = PatchInsertEngageTaskGate(codes);

            if (capPatched == 0)
                AiPlugin.Log?.LogWarning("[AI] AutoAttackOpponentInRange CAP MEZ exclusion anchor not found.");
            if (launchPatched == 0)
                AiPlugin.Log?.LogWarning("[AI] AutoAttackOpponentInRange InsertEngageTask AWS gate anchor not found.");

            return codes;
        }

        private static int PatchCapAutoAcquireMezExclusion(List<CodeInstruction> codes)
        {
            // Anchor on `_autoAcquiredTargets.Add(key);` inside the `if (_baseObject is Aircraft)` loop.
            // Just before `_objectsToDestroyList.Add(key); _autoAcquiredTargets.Add(key);`
            // we skip the iteration by wrapping both Add calls via a conditional branch.
            if (FieldAutoAcquiredTargets == null || MethodListAddObject == null || HelperShouldSkipCapAutoAcquire == null)
                return 0;

            for (int i = 2; i < codes.Count - 2; i++)
            {
                if (!codes[i].LoadsField(FieldAutoAcquiredTargets))
                    continue;

                // Walk back to `_objectsToDestroyList.Add(key)`
                int firstAddCallIdx = -1;
                for (int k = i - 1; k >= Math.Max(0, i - 10); k--)
                {
                    if (codes[k].Calls(MethodListAddObject))
                    {
                        firstAddCallIdx = k;
                        break;
                    }
                }
                if (firstAddCallIdx < 2)
                    continue;

                // Find start of `_objectsToDestroyList.Add(key)`: `ldarg.0; ldfld _objectsToDestroyList; ldloc key; callvirt Add`
                int blockStart = firstAddCallIdx - 3;
                if (blockStart < 0 || codes[blockStart].opcode != OpCodes.Ldarg_0)
                    continue;

                CodeInstruction keyLoad = codes[firstAddCallIdx - 1].Clone();

                // Find the `callvirt HashSet<ObjectBase>.Add` after `_autoAcquiredTargets`
                int blockEnd = -1;
                for (int k = i + 1; k < Math.Min(codes.Count, i + 6); k++)
                {
                    if (codes[k].opcode == OpCodes.Pop)
                    {
                        blockEnd = k;
                        break;
                    }
                }
                if (blockEnd < 0 || blockEnd + 1 >= codes.Count)
                    continue;

                // Find the existing loop-continue target from an earlier `brtrue` right before `blockStart`
                object continueOperand = null;
                for (int k = blockStart - 1; k >= Math.Max(0, blockStart - 25); k--)
                {
                    if ((codes[k].opcode == OpCodes.Bge || codes[k].opcode == OpCodes.Bge_S ||
                         codes[k].opcode == OpCodes.Bge_Un || codes[k].opcode == OpCodes.Bge_Un_S ||
                         codes[k].opcode == OpCodes.Brfalse || codes[k].opcode == OpCodes.Brfalse_S) &&
                        codes[k].operand != null)
                    {
                        continueOperand = codes[k].operand;
                        break;
                    }
                }
                if (continueOperand == null)
                    continue;

                // Overwrite codes[blockStart] in place to preserve any branch labels targeting it.
                var origStart = new CodeInstruction(codes[blockStart].opcode, codes[blockStart].operand);
                codes[blockStart].opcode = OpCodes.Ldarg_0;
                codes[blockStart].operand = null;
                codes.InsertRange(blockStart + 1, new[]
                {
                    keyLoad,
                    new CodeInstruction(OpCodes.Call, HelperShouldSkipCapAutoAcquire),
                    new CodeInstruction(OpCodes.Brtrue, continueOperand),
                    origStart
                });
                return 1;
            }

            return 0;
        }

        private static int PatchInsertEngageTaskGate(List<CodeInstruction> codes)
        {
            // Anchor on `if (num8 > 0)` emitted on [stable] inside `using (CollectionPool<...>)` as:
            //   ldloc.s num8; ldc.i4.0; bgt.s <insertBlock>; leave <loopContinue>
            //   ... ldloc ammoForEngage2; ldloc key2; call Vector3.get_zero; ... callvirt InsertEngageTask
            // Rewrite `ldloc.s num8` in place -> FilterShotsForAwsLaunch(this, key2, ammoForEngage2, num8)
            // so the existing try/finally `leave` and all branch labels stay 100% intact with zero new Labels.
            if (MethodInsertEngageTask == null || HelperFilterShotsForAwsLaunch == null)
                return 0;

            for (int i = 0; i < codes.Count; i++)
            {
                if (!codes[i].Calls(MethodInsertEngageTask))
                    continue;

                // Walk backward to locate `ldloc num8; ldc.i4.0; bgt(.s) <insertBlock>; leave <loopContinue>`
                // (also accept `ble(.s)` as a conservative fallback).
                int num8LoadIdx = -1;
                int branchIdx = -1;
                for (int k = i - 1; k >= Math.Max(0, i - 25); k--)
                {
                    if ((codes[k].opcode == OpCodes.Bgt || codes[k].opcode == OpCodes.Bgt_S ||
                         codes[k].opcode == OpCodes.Ble || codes[k].opcode == OpCodes.Ble_S ||
                         codes[k].opcode == OpCodes.Ble_Un || codes[k].opcode == OpCodes.Ble_Un_S) &&
                        codes[k].operand != null &&
                        k >= 2 && codes[k - 1].opcode == OpCodes.Ldc_I4_0)
                    {
                        branchIdx = k;
                        num8LoadIdx = k - 2;
                        break;
                    }
                }
                if (num8LoadIdx < 0 || branchIdx < 0)
                    continue;

                // Capture exact operand loads for `key2` and `ammoForEngage2` before `Vector3.get_zero()`.
                int ammoIdx = -1;
                int keyIdx = -1;
                for (int k = branchIdx + 1; k < i; k++)
                {
                    if (codes[k].opcode == OpCodes.Call &&
                        codes[k].operand is MethodInfo mi &&
                        mi.DeclaringType == typeof(Vector3) &&
                        mi.Name == "get_zero" &&
                        k >= 2)
                    {
                        keyIdx = k - 1;
                        ammoIdx = k - 2;
                        break;
                    }
                }
                if (ammoIdx < 0 || keyIdx < 0)
                    continue;

                CodeInstruction num8Load = codes[num8LoadIdx].Clone();
                CodeInstruction keyLoad = codes[keyIdx].Clone();
                CodeInstruction ammoLoad = codes[ammoIdx].Clone();

                // Overwrite `ldloc.s num8` in place to preserve any branch label targeting it.
                codes[num8LoadIdx].opcode = OpCodes.Ldarg_0;
                codes[num8LoadIdx].operand = null;
                codes.InsertRange(num8LoadIdx + 1, new[]
                {
                    keyLoad,
                    ammoLoad,
                    num8Load,
                    new CodeInstruction(OpCodes.Call, HelperFilterShotsForAwsLaunch)
                });
                return 1;
            }

            return 0;
        }

        private static int FilterShotsForAwsLaunch(AI ai, ObjectBase target, string ammoName, int shots)
        {
            if (shots <= 0)
                return shots;

            return AllowAutoEngageLaunch(ai, target, ammoName) ? shots : 0;
        }

        private static bool ShouldSkipCapAutoAcquire(AI ai, ObjectBase target)
        {
            if (!AiPlugin.IsActive || ai == null || target == null || RefAiBaseObject == null)
                return false;

            ObjectBase host = RefAiBaseObject(ai);
            if (!(host is Aircraft) || host._taskforce == null || !target.isAirTarget() || target.isWeapon())
                return false;

            bool isManualOrder = CallIsOrderedTarget != null && CallIsOrderedTarget(ai, target);
            if (isManualOrder)
                return false;

            bool isSelfDefense = IsAircraftSelfDefense(host, target);
            if (isSelfDefense)
                return false;

            return AiAawcCoordinator.IsTargetInsideAnyActiveMezUnion(host._taskforce, target.transform.position);
        }

        private static bool AllowAutoEngageLaunch(AI ai, ObjectBase target, string ammoName)
        {
            if (!AiPlugin.IsActive || ai == null || target == null || string.IsNullOrEmpty(ammoName) || RefAiBaseObject == null)
                return true;

            ObjectBase host = RefAiBaseObject(ai);
            if (host == null || host.IsDestroyed)
                return true;

            // Aircraft CAP exclusion safety check right before firing (exempts manual orders & self-defense).
            if (host is Aircraft)
            {
                if (!target.isAirTarget() || target.isWeapon())
                    return true;
                if (CallIsOrderedTarget != null && CallIsOrderedTarget(ai, target))
                    return true;
                if (IsAircraftSelfDefense(host, target))
                    return true;
                return !AiAawcCoordinator.IsTargetInsideAnyActiveMezUnion(host._taskforce, target.transform.position);
            }

            // Surface vessels & land SAMs only for AWS Doctrine Mode / FEZ-MEZ / Corridor / AAWC.
            if (!(host is Vessel) && !(host is LandUnit))
                return true;

            if (!target.isAirTarget())
                return true;

            Ammunition ammo = host.getAmmunitionByName(ammoName);
            AmmunitionParameters ap = ammo?._ap;
            if (ap == null || ap._type != Ammunition.Type.Missile || ap._targetType != Ammunition.Target.AAW)
                return true; // Non-AAW-SAM weapons (AShMs, guns, CIWS, torpedoes) stay on vanilla WRA / WeaponStatus.

            bool isMissile = target.isWeapon();
            AwsDoctrineSnapshot doc = SpearAwsDoctrineManager.Resolve(host);

            // 1. AWS Doctrine Mode release gate (Manual / Auto-Semi-Auto / Auto-SM / Auto-Special)
            bool hasClearance = AiAwsRuntimeState.HasTaoClearance(host.UniqueID, target.UniqueID);
            if (!AiAwsMath.ShouldAutoLaunchSam(doc.AwsMode, isAawSam: true, isMissile, hasClearance, out bool holdForSemiAuto))
            {
                if (holdForSemiAuto)
                {
                    PrepAndAlignForSemiAuto(host, target, ammo, ammoName);
                    AiAwsRuntimeState.RecordPendingAndAlert(host, target, ap._displayedName);
                }
                return false;
            }

            // 2. Friendly-fighter corridor safety guard (all modes, SARH/ARH vs hostile aircraft; vampires always exempt)
            bool isRadarGuided = ap._requiresGuidance ||
                                 ap._guidanceType == AmmunitionParameters.GuidanceType.SemiActiveRadarHoming ||
                                 ap._guidanceType == AmmunitionParameters.GuidanceType.ActiveRadarHoming;
            if (!isMissile && isRadarGuided && HasFriendlyAircraftInCorridor(host, target))
                return false;

            // 3. FEZ / MEZ airspace deconfliction (ship side; vampires always exempt)
            if (!isMissile && AiAawcCoordinator.TryGetMezAnchorAndConfig(host, out Vector3 anchorPos, out int mezRadiusNm, out FezMezMode fezMode))
            {
                float dx = target.transform.position.x - anchorPos.x;
                float dz = target.transform.position.z - anchorPos.z;
                float distFromAnchorNm = Mathf.Sqrt(dx * dx + dz * dz) / UnityPerNmi;
                bool hasCapCover = fezMode == FezMezMode.MezFezSplit && IsFriendlyCapCoveringTarget(host._taskforce, target);
                if (AiAwsMath.ShouldShipHoldAircraftForFezMez(fezMode, isMissileOrWeapon: false, distFromAnchorNm, mezRadiusNm, hasCapCover))
                    return false;
            }

            // 4. Area-AAW Coordinator soft target assignment (Tier 4-5 only; self-defense & leakers override)
            if (AiAawcCoordinator.ShouldYieldToAawc(host, target))
                return false;

            return true;
        }

        private static void PrepAndAlignForSemiAuto(ObjectBase host, ObjectBase target, Ammunition ammo, string ammoName)
        {
            if (host == null || target == null || ammo == null)
                return;

            PrepSystemsScratch.Clear();
            if (WeaponSelector.GetWeaponSystemsForAmmunition(host, target.transform.position, ammoName, target, PrepSystemsScratch))
            {
                WeaponSystemLauncher primary = null;
                for (int i = 0; i < PrepSystemsScratch.Count; i++)
                {
                    if (PrepSystemsScratch[i] is WeaponSystemLauncher wsl && !wsl.Inoperable.Value && !wsl._executingEngageTask)
                    {
                        wsl.RequestPrep(target, ammo);
                        if (primary == null)
                            primary = wsl;
                    }
                }
                if (primary != null)
                    host.EnsurePrepAlignment(target, ammo, primary, holdInRange: true);
            }
            PrepSystemsScratch.Clear();
        }

        private static bool HasFriendlyAircraftInCorridor(ObjectBase host, ObjectBase target)
        {
            Taskforce tf = host?._taskforce;
            if (tf?._taskforceUnits == null || target == null)
                return false;

            Vector3 sPos = host.transform.position;
            float tX = (target.transform.position.x - sPos.x) / UnityPerNmi;
            float tZ = (target.transform.position.z - sPos.z) / UnityPerNmi;

            var units = tf._taskforceUnits;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase u = units[i];
                if (u == null || u.IsDestroyed || !u.IsAirUnit)
                    continue;

                float fX = (u.transform.position.x - sPos.x) / UnityPerNmi;
                float fZ = (u.transform.position.z - sPos.z) / UnityPerNmi;
                if (AiAwsMath.IsFriendlyAircraftInSamCorridor(
                        isMissileOrWeapon: false,
                        isRadarGuidedSam: true,
                        tX, tZ, fX, fZ))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsFriendlyCapCoveringTarget(Taskforce tf, ObjectBase target)
        {
            if (tf?._taskforceUnits == null || target == null)
                return false;

            // 1. Check friendly fighter AAMs already in flight toward the target.
            if (target._incomingWeapons != null)
            {
                List<WeaponBase> incoming = target._incomingWeapons;
                for (int i = 0; i < incoming.Count; i++)
                {
                    WeaponBase wb = incoming[i];
                    if (wb == null || wb.IsDestroyed || wb.IsDefeatedShot || wb._launchPlatform == null)
                        continue;
                    if (wb._launchPlatform.IsAirUnit && ReferenceEquals(wb._launchPlatform._taskforce, tf))
                        return true;
                }
            }

            // 2. Check friendly fighters assigned to or closing inside intercept geometry.
            Vector3 tPos = target.transform.position;
            var units = tf._taskforceUnits;
            for (int i = 0; i < units.Count; i++)
            {
                if (units[i] is not Aircraft ac || ac.IsDestroyed || ac._ai == null)
                    continue;

                if (ReferenceEquals(ac._ai._objectToDestroy, target))
                    return true;

                if (ac._currentEngageTasks != null)
                {
                    for (int t = 0; t < ac._currentEngageTasks.Count; t++)
                    {
                        if (ReferenceEquals(ac._currentEngageTasks[t]?._targetObject, target))
                            return true;
                    }
                }

                // Closing inside intercept geometry within reasonable CAP range.
                Vector3 toTarget = tPos - ac.transform.position;
                float distUnity = toTarget.magnitude;
                float distNm = distUnity / UnityPerNmi;
                if (distNm <= CapCoverMaxRangeNm && distUnity > 1e-3f)
                {
                    float closing = Vector3.Dot(ac._velocityVecInUnity - target._velocityVecInUnity, toTarget / distUnity);
                    if (closing > 0.1f && ac._ai.MaxRangeForObject(target) * 1.5f >= distUnity)
                        return true;
                }
            }

            return false;
        }

        private static bool IsAircraftSelfDefense(ObjectBase aircraft, ObjectBase target)
        {
            if (aircraft == null || target == null)
                return false;

            float distNm = Vector3.Distance(aircraft.transform.position, target.transform.position) / UnityPerNmi;
            if (distNm <= AiAwsMath.CapSelfDefenseRangeNm)
                return true;

            // Threat actively targeting our fighter.
            if (target._ai != null && ReferenceEquals(target._ai._objectToDestroy, aircraft))
                return true;

            return false;
        }

        private static T CreateDelegate<T>(Type type, string methodName, Type[] argTypes) where T : Delegate
        {
            MethodInfo mi = AccessTools.Method(type, methodName, argTypes);
            return mi != null ? AccessTools.MethodDelegate<T>(mi) : null;
        }
    }
}
