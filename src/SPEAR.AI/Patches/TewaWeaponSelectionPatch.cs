#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Implements TEWA layered SAM selection in AI.SelectLauncherAmmoForAutoEngage (evaluating
    /// against currentDist, Keep-Out margin against the projected friendly vessel along the
    /// missile axis, zero-GC kinematic Pk escalation, and shortest-range adequate SAM preference)
    /// and fixes the ignoreAspect: true RCS burn-through bypass at RadarCalculator.createRadarEcho.
    /// Zero allocations on all hot paths; respects SPEAR.CEC EMCON LOR scope at default priority.
    /// </summary>
    [HarmonyPatch]
    internal static class TewaWeaponSelectionPatch
    {
        private const int MaxTewaCandidates = 16;
        private const float KnotsToUnityPerSec = 0.0076554087f;
        private const float UnityPerNmi = 27.559496f;
        private const float DefaultKeepOutDistUnity = 1.0f * UnityPerNmi;
        private const float SeaSkimmerAltFeetThreshold = 150f;
        private const float SeaSkimmerAltUnityThreshold = SeaSkimmerAltFeetThreshold * 0.00453571f;

        private static readonly AccessTools.FieldRef<AI, ObjectBase> RefAiBaseObject =
            AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");

        private static readonly Func<AI, Ammunition, ObjectBase, float> CallFastestLauncherReadyTime =
            CreateDelegate<Func<AI, Ammunition, ObjectBase, float>>(
                typeof(AI), "FastestLauncherReadyTime",
                new[] { typeof(Ammunition), typeof(ObjectBase) });

        private static readonly MethodInfo MethodCreateRadarEcho = FindCreateRadarEchoOverload();
        private static readonly FieldInfo FieldJamResistanceDb =
            AccessTools.Field(typeof(RadarParameters), nameof(RadarParameters._jamResistanceDb));
        private static readonly MethodInfo HelperShouldSkipForShorterRange =
            AccessTools.Method(typeof(TewaWeaponSelectionPatch), nameof(ShouldSkipForShorterRange));
        private static readonly MethodInfo HelperApplyCandidateOrRecordTewa =
            AccessTools.Method(typeof(TewaWeaponSelectionPatch), nameof(ApplyCandidateOrRecordTewa));

        private struct TewaScopeState
        {
            public bool PrevActive;
            public int PrevCount;
            public float PrevCurrentDist;
            public bool PrevPlanningOnly;
        }

        [ThreadStatic]
        private static bool _tewaActive;
        [ThreadStatic]
        private static int _tewaCount;
        [ThreadStatic]
        private static float _tewaCurrentDist;
        [ThreadStatic]
        private static bool _tewaPlanningOnly;
        [ThreadStatic]
        private static string[] _tewaAmmoNames;
        [ThreadStatic]
        private static TewaCandidateInput[] _tewaInputs;
        [ThreadStatic]
        private static TewaCandidateScore[] _tewaScores;

        private static void EnsureScratchBuffers()
        {
            if (_tewaAmmoNames == null)
            {
                _tewaAmmoNames = new string[MaxTewaCandidates];
                _tewaInputs = new TewaCandidateInput[MaxTewaCandidates];
                _tewaScores = new TewaCandidateScore[MaxTewaCandidates];
            }
        }

        [HarmonyPatch(typeof(AI), "SelectLauncherAmmoForAutoEngage")]
        [HarmonyPrefix]
        private static void SelectLauncherAmmoPrefix(
            AI __instance,
            ObjectBase targetObject,
            double dist,
            bool planningOnly,
            double currentDist,
            bool radarsOnly,
            out TewaScopeState __state)
        {
            EnsureScratchBuffers();
            __state = new TewaScopeState
            {
                PrevActive = _tewaActive,
                PrevCount = _tewaCount,
                PrevCurrentDist = _tewaCurrentDist,
                PrevPlanningOnly = _tewaPlanningOnly
            };

            _tewaActive = false;
            _tewaCount = 0;
            _tewaCurrentDist = (float)(currentDist >= 0.0 ? currentDist : dist);
            _tewaPlanningOnly = planningOnly;

            if (!AiPlugin.IsActive || radarsOnly || __instance == null || RefAiBaseObject == null)
                return;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host is Vessel && targetObject != null && targetObject.isAirTarget())
            {
                _tewaActive = true;
            }
        }

        [HarmonyPatch(typeof(AI), "SelectLauncherAmmoForAutoEngage")]
        [HarmonyPostfix]
        private static void SelectLauncherAmmoPostfix(
            AI __instance,
            ObjectBase targetObject,
            ref float reactionRange,
            ref string ammoForEngage)
        {
            if (!_tewaActive || _tewaCount <= 0 || __instance == null || RefAiBaseObject == null)
                return;

            ObjectBase host = RefAiBaseObject(__instance);
            if (host == null || targetObject == null)
                return;

            // Evaluate every usable AAW SAM candidate against currentDist (never lead-projected dist).
            TewaTargetInput targetInput = BuildTargetInput(host, targetObject, _tewaCurrentDist);
            float interceptFloor = Globals._missileInterceptChanceFloor;

            for (int i = 0; i < _tewaCount; i++)
            {
                _tewaScores[i] = AiEngagementMath.EvaluateTewaCandidate(
                    in _tewaInputs[i],
                    in targetInput,
                    minAdequatePk: 0.35f,
                    minRangeSafetyMarginUnity: 0f,
                    keepOutBufferSec: 0f);
            }

            // Note: keep interceptFloor aligned with game floor when available (EvaluateTewaCandidate uses 0.05f default).
            _ = interceptFloor;

            int winner = AiEngagementMath.SelectBestTewaCandidate(_tewaScores, _tewaInputs, _tewaCount);
            if (winner >= 0)
            {
                ammoForEngage = _tewaAmmoNames[winner];
                reactionRange = _tewaInputs[winner].MaxRangeUnity;
            }
        }

        [HarmonyPatch(typeof(AI), "SelectLauncherAmmoForAutoEngage")]
        [HarmonyFinalizer]
        private static Exception SelectLauncherAmmoFinalizer(TewaScopeState __state, Exception __exception)
        {
            if (_tewaAmmoNames != null)
            {
                for (int i = 0; i < _tewaCount; i++)
                    _tewaAmmoNames[i] = null;
            }

            _tewaActive = __state.PrevActive;
            _tewaCount = __state.PrevCount;
            _tewaCurrentDist = __state.PrevCurrentDist;
            _tewaPlanningOnly = __state.PrevPlanningOnly;
            return __exception;
        }

        [HarmonyPatch(typeof(AI), "SelectLauncherAmmoForAutoEngage")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> SelectLauncherAmmoTranspiler(
            IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int aspectPatched = PatchIgnoreAspectFalse(codes);
            int rangeSkipPatched = PatchShorterRangeSkip(codes);
            int candidatePatched = PatchCandidateAssignment(codes);

            if (aspectPatched == 0)
                AiPlugin.Log?.LogWarning("[AI] SelectLauncherAmmoForAutoEngage createRadarEcho ignoreAspect anchor not found.");
            if (rangeSkipPatched == 0)
                AiPlugin.Log?.LogWarning("[AI] SelectLauncherAmmoForAutoEngage shorter-range skip anchor not found.");
            if (candidatePatched == 0)
                AiPlugin.Log?.LogWarning("[AI] SelectLauncherAmmoForAutoEngage candidate assignment anchor not found.");

            return codes;
        }

        private static int PatchIgnoreAspectFalse(List<CodeInstruction> codes)
        {
            if (MethodCreateRadarEcho == null || FieldJamResistanceDb == null)
                return 0;

            int patched = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (!codes[i].Calls(MethodCreateRadarEcho))
                    continue;

                // Walk backward to `rp._jamResistanceDb`; the `ldc.i4.1` immediately preceding the
                // `rp` load is `ignoreAspect: true`.
                for (int k = i - 1; k >= Math.Max(0, i - 25); k--)
                {
                    if (!codes[k].LoadsField(FieldJamResistanceDb))
                        continue;

                    for (int m = k - 1; m >= Math.Max(0, k - 6); m--)
                    {
                        if (codes[m].opcode == OpCodes.Ldc_I4_1)
                        {
                            codes[m].opcode = OpCodes.Ldc_I4_0;
                            patched++;
                            break;
                        }
                    }
                    break;
                }
            }

            return patched;
        }

        private static int PatchShorterRangeSkip(List<CodeInstruction> codes)
        {
            // Replace `if (... && num5 < reactionRange)` comparison (`ldloc num5; ldarg reactionRange; ldind.r4; blt/bge`)
            // with `ShouldSkipForShorterRange(num5, *reactionRange)` so shorter PD-SAMs are still evaluated in TEWA mode.
            int patched = 0;
            for (int i = 2; i < codes.Count - 1; i++)
            {
                if (codes[i].opcode == OpCodes.Ldind_R4 &&
                    (codes[i + 1].opcode == OpCodes.Blt_Un || codes[i + 1].opcode == OpCodes.Blt_Un_S ||
                     codes[i + 1].opcode == OpCodes.Blt || codes[i + 1].opcode == OpCodes.Blt_S))
                {
                    // Guard against matching unrelated float comparisons: ensure previous op loads arg `reactionRange` (arg 5)
                    if (codes[i].opcode == OpCodes.Ldind_R4 && IsLdArgIndex(codes[i - 1], 5))
                    {
                        codes[i].opcode = OpCodes.Ldind_R4;
                        codes.Insert(i + 1, new CodeInstruction(OpCodes.Call, HelperShouldSkipForShorterRange));
                        codes[i + 2].opcode = (codes[i + 2].opcode == OpCodes.Blt || codes[i + 2].opcode == OpCodes.Blt_Un)
                            ? OpCodes.Brtrue
                            : OpCodes.Brtrue_S;
                        patched++;
                        break;
                    }
                }
            }
            return patched;
        }

        private static int PatchCandidateAssignment(List<CodeInstruction> codes)
        {
            // Anchor on the `!flag2` branch tail:
            //   reactionRange = num5;    (ldarg 5; ldloc num5; stind.r4)
            //   ammoForEngage = item;    (ldarg 6; ldloc item; stind.ref)
            //   type = ap._type;         (ldloc ap; ldfld _type; stloc type)
            for (int i = 0; i < codes.Count - 8; i++)
            {
                if (!IsLdArgIndex(codes[i], 5) ||
                    codes[i + 2].opcode != OpCodes.Stind_R4 ||
                    !IsLdArgIndex(codes[i + 3], 6) ||
                    codes[i + 5].opcode != OpCodes.Stind_Ref)
                {
                    continue;
                }

                // Locate `ap` local and `type` local right after `stind.ref`.
                int apLocal = -1;
                int typeLocal = -1;
                if (codes[i + 6].opcode == OpCodes.Ldloc || codes[i + 6].opcode == OpCodes.Ldloc_S ||
                    codes[i + 6].opcode == OpCodes.Ldloc_0 || codes[i + 6].opcode == OpCodes.Ldloc_1 ||
                    codes[i + 6].opcode == OpCodes.Ldloc_2 || codes[i + 6].opcode == OpCodes.Ldloc_3)
                {
                    if (codes[i + 7].opcode == OpCodes.Ldfld &&
                        codes[i + 7].operand is FieldInfo fi &&
                        fi.Name == "_type" &&
                        fi.DeclaringType == typeof(AmmunitionParameters))
                    {
                        apLocal = GetLocalIndex(codes[i + 6]);
                        typeLocal = GetLocalIndex(codes[i + 8]);
                    }
                }

                if (apLocal < 0 || typeLocal < 0)
                    continue;

                // Preserve branch labels targeting codes[i] by overwriting codes[i] in place
                // (avoids mscorlib System.Reflection.Emit.Label CS7069 in netstandard2.1).
                var num5Load = codes[i + 1].Clone();
                var itemLoad = codes[i + 4].Clone();
                var apLoad = codes[i + 6].Clone();
                var typeLoadAddr = MakeLdLoca(codes[i + 8]);

                // Replace 9 instructions (i .. i+8) with call to ApplyCandidateOrRecordTewa(
                //   this, targetObject, item, ap, num5, ref reactionRange, ref ammoForEngage, ref type)
                var replacement = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldarg_1),        // targetObject
                    itemLoad,                                    // item (string)
                    apLoad,                                      // ap (AmmunitionParameters)
                    num5Load,                                    // num5 (float)
                    new CodeInstruction(OpCodes.Ldarg_S, (byte)5), // ref reactionRange
                    new CodeInstruction(OpCodes.Ldarg_S, (byte)6), // ref ammoForEngage
                    typeLoadAddr,                                // ref type
                    new CodeInstruction(OpCodes.Call, HelperApplyCandidateOrRecordTewa)
                };

                codes[i].opcode = OpCodes.Ldarg_0; // this (AI), keeps original labels
                codes[i].operand = null;
                codes.RemoveRange(i + 1, 8);
                codes.InsertRange(i + 1, replacement);
                return 1;
            }

            return 0;
        }

        private static bool ShouldSkipForShorterRange(float candidateRange, float currentReactionRange)
        {
            if (_tewaActive)
                return false;

            return candidateRange < currentReactionRange;
        }

        private static void ApplyCandidateOrRecordTewa(
            AI ai,
            ObjectBase targetObject,
            string ammoName,
            AmmunitionParameters ap,
            float maxRangeUnity,
            ref float reactionRange,
            ref string ammoForEngage,
            ref Ammunition.Type type)
        {
            if (!_tewaActive || ap == null || ap._type != Ammunition.Type.Missile || ap._targetType != Ammunition.Target.AAW)
            {
                reactionRange = maxRangeUnity;
                ammoForEngage = ammoName;
                if (ap != null)
                    type = ap._type;
                return;
            }

            if (_tewaCount >= MaxTewaCandidates || ai == null || RefAiBaseObject == null)
                return;

            ObjectBase host = RefAiBaseObject(ai);
            if (host == null)
                return;

            Ammunition ammo = host.getAmmunitionByName(ammoName);
            float readySec = 2f;
            if (ammo != null && CallFastestLauncherReadyTime != null)
            {
                float r = CallFastestLauncherReadyTime(ai, ammo, targetObject);
                if (!float.IsNaN(r) && !float.IsInfinity(r) && r >= 0f)
                    readySec = r;
            }

            // Detect fastest launcher warm-up / reload metadata for tier classification.
            bool hasWarmUp = false;
            float magReload = 0f;
            bool hasFreeLauncher = false;
            List<WeaponSystem> systems = host.GetWeaponSystemsForAmmunition(ammoName, copyList: false);
            if (systems != null)
            {
                for (int i = 0; i < systems.Count; i++)
                {
                    WeaponSystem ws = systems[i];
                    if (ws == null || ws.Inoperable.Value || ws._isOffline)
                        continue;

                    if (!ws._executingEngageTask)
                        hasFreeLauncher = true;

                    if (ws._vwp != null)
                    {
                        if (!hasWarmUp && ws._vwp._hasWarmUp)
                            hasWarmUp = true;
                        if (magReload <= 0f || ws._vwp._magazineReloadTime < magReload)
                            magReload = ws._vwp._magazineReloadTime;
                    }
                }
            }

            // In planningOnly mode (or if all passed usability via interruptEngage), treat candidate as available.
            if (_tewaPlanningOnly)
                hasFreeLauncher = true;
            else if (!hasFreeLauncher && systems != null && systems.Count > 0)
                hasFreeLauncher = true; // already passed WeaponSelector.isWeaponSystemUsable

            int idx = _tewaCount++;
            _tewaAmmoNames[idx] = ammoName;
            _tewaInputs[idx] = new TewaCandidateInput
            {
                MaxRangeUnity = maxRangeUnity,
                MinRangeUnity = ap._launchRangesInUnity.x,
                MissileSpeedUnity = Math.Max(0.1f, ap._maxVelocityInKnots * KnotsToUnityPerSec),
                MaxAttackVelocityKnots = ap._maxAttackVelocity,
                SpeedPenaltyMultiplier = ap._speedPenaltyMultiplier,
                AttackAltMinUnity = ap._attackAltitudesInUnity.x,
                AttackAltMaxUnity = ap._attackAltitudesInUnity.y,
                OutOfAltitudePenalty = ap._outOfAltitudePenalty,
                BaseKillProbability = ap._killProbability,
                GuidanceSystemPenalty = ap._guidanceSystemPenalty,
                SizePenaltyMultiplier = ap._sizePenaltyMultiplier,
                HasWarmUp = hasWarmUp,
                MagazineReloadTime = magReload,
                LauncherReadySeconds = readySec,
                HasFreeLauncherAndDirector = hasFreeLauncher
            };
        }

        private static TewaTargetInput BuildTargetInput(ObjectBase host, ObjectBase target, float currentDistUnity)
        {
            Vector3 toHost = host.transform.position - target.transform.position;
            float hostLen = toHost.magnitude;
            float closingToHost = 0f;
            if (hostLen > 1e-4f)
            {
                closingToHost = Vector3.Dot(target._velocityVecInUnity - host._velocityVecInUnity, toHost / hostLen);
            }

            bool isMissile = target is Missile;
            float projDist = currentDistUnity;
            float projClosing = closingToHost;
            float keepOut = DefaultKeepOutDistUnity;

            if (isMissile)
            {
                Vessel projected = HonestThreatGatingPatch.FindClosestFriendlyVesselAlongAxis(host, (Missile)target);
                if (projected != null)
                {
                    Vector3 toProj = projected.transform.position - target.transform.position;
                    float projLen = toProj.magnitude;
                    if (projLen > 1e-4f)
                    {
                        projDist = projLen;
                        projClosing = Vector3.Dot(target._velocityVecInUnity - projected._velocityVecInUnity, toProj / projLen);
                    }
                }
            }

            float altUnity = target.AltitudeOverClutter;
            float targetSpeedKts = target._velocityInKnots;
            float samDefBonus = target is WeaponBase wb && wb._ap != null ? wb._ap._samDefenceBonus : 0f;
            bool isPoppingUp = target is Missile m && m._poppingUp;
            float sizeFactor = 0f;
            if (target is Aircraft ac && ac.Ap != null)
                sizeFactor = ac.Ap._isLarge ? -1.0f : 0.0f;
            else if (target.isWeapon())
                sizeFactor = 1.0f;

            return new TewaTargetInput
            {
                CurrentDistUnity = currentDistUnity,
                ClosingSpeedUnity = closingToHost,
                ProjectedFriendlyDistUnity = projDist,
                ProjectedClosingSpeedUnity = projClosing,
                KeepOutDistUnity = keepOut,
                TargetSpeedKnots = targetSpeedKts,
                TargetAltOverClutterUnity = altUnity,
                IsPoppingUp = isPoppingUp,
                IsSeaSkimmer = isMissile && altUnity <= SeaSkimmerAltUnityThreshold,
                IsMissile = isMissile,
                SamDefenceBonus = samDefBonus,
                TargetSizeFactor = sizeFactor,
                IsPlayerShooter = host.IsPlayerObject
            };
        }

        private static MethodInfo FindCreateRadarEchoOverload()
        {
            MethodInfo[] methods = typeof(RadarCalculator).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.Name != nameof(RadarCalculator.createRadarEcho))
                    continue;

                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length >= 14 && ps[2].ParameterType == typeof(float))
                    return m;
            }
            return null;
        }

        private static bool IsLdArgIndex(CodeInstruction ci, int argIndex)
        {
            if (argIndex == 0) return ci.opcode == OpCodes.Ldarg_0;
            if (argIndex == 1) return ci.opcode == OpCodes.Ldarg_1;
            if (argIndex == 2) return ci.opcode == OpCodes.Ldarg_2;
            if (argIndex == 3) return ci.opcode == OpCodes.Ldarg_3;
            if (ci.opcode == OpCodes.Ldarg_S || ci.opcode == OpCodes.Ldarg)
            {
                if (ci.operand is byte b) return b == argIndex;
                if (ci.operand is int i) return i == argIndex;
                if (ci.operand is sbyte sb) return sb == argIndex;
            }
            return false;
        }

        private static int GetLocalIndex(CodeInstruction ci)
        {
            if (ci.opcode == OpCodes.Ldloc_0 || ci.opcode == OpCodes.Stloc_0) return 0;
            if (ci.opcode == OpCodes.Ldloc_1 || ci.opcode == OpCodes.Stloc_1) return 1;
            if (ci.opcode == OpCodes.Ldloc_2 || ci.opcode == OpCodes.Stloc_2) return 2;
            if (ci.opcode == OpCodes.Ldloc_3 || ci.opcode == OpCodes.Stloc_3) return 3;
            if (ci.opcode == OpCodes.Ldloc_S || ci.opcode == OpCodes.Ldloc ||
                ci.opcode == OpCodes.Stloc_S || ci.opcode == OpCodes.Stloc)
            {
                if (ci.operand is LocalBuilder lb) return lb.LocalIndex;
                if (ci.operand is int idx) return idx;
                if (ci.operand is byte b) return b;
            }
            return -1;
        }

        private static CodeInstruction MakeLdLoca(CodeInstruction stloc)
        {
            if (stloc.operand is LocalBuilder lb)
                return new CodeInstruction(OpCodes.Ldloca_S, lb);
            int idx = GetLocalIndex(stloc);
            if (idx <= 255)
                return new CodeInstruction(OpCodes.Ldloca_S, (byte)idx);
            return new CodeInstruction(OpCodes.Ldloca, idx);
        }

        private static T CreateDelegate<T>(Type type, string methodName, Type[] argTypes) where T : Delegate
        {
            MethodInfo mi = AccessTools.Method(type, methodName, argTypes);
            return mi != null ? AccessTools.MethodDelegate<T>(mi) : null;
        }
    }
}
