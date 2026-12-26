using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SeaPower;
using UnityEngine;
using static SPEAR.Guns.CheckedBody;
using static System.Reflection.Emit.OpCodes;

namespace SPEAR.Guns
{
    [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.OnFixedUpdate))]
    internal static class ShipDirectorStepPatch
    {
        private static void Prefix(ObjectBase __instance) => DirectorCoordinator.BeginShipStep(__instance);
        private static void Postfix(ObjectBase __instance) => DirectorCoordinator.EndShipStep(__instance);
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.alignToTarget),
        new[] { typeof(Vector3), typeof(bool), typeof(int), typeof(bool) })]
    internal static class CiwsDirectorAlignPatch
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
            MethodBase original, ILGenerator generator)
        {
            var body = Read(original, instructions);
            int guiding = Site(body, Stfld, "_isGuiding");
            int rot = Site(body, Callvirt, "set_rotation");
            // Pattern immediately before _isGuiding = true: ldloc.<radar>; ldc.i4.1; stfld _isGuiding
            Require(guiding >= 2 && body[guiding - 1].opcode == Ldc_I4_1 && rot > guiding);
            var radarLoad = body[guiding - 2];
            Require(radarLoad.opcode == Ldloc || radarLoad.opcode == Ldloc_S ||
                radarLoad.opcode == Ldloc_0 || radarLoad.opcode == Ldloc_1 ||
                radarLoad.opcode == Ldloc_2 || radarLoad.opcode == Ldloc_3);

            int afterRot = rot + 1;
            var skip = generator.DefineLabel();
            Labels(body[afterRot]).Add(skip);
            var canSteer = AccessTools.Method(typeof(DirectorCoordinator), nameof(DirectorCoordinator.CanSteerDirector));
            Before(body, guiding - 2,
                new CodeInstruction(radarLoad.opcode, radarLoad.operand),
                new CodeInstruction(Ldarg_0),
                new CodeInstruction(Call, canSteer),
                new CodeInstruction(Brfalse, skip));
            return body;
        }
    }

    [HarmonyPatch(typeof(FireControl), nameof(FireControl.Classify))]
    internal static class CiwsDirectorClassifyPatch
    {
        private static bool Prefix(
            FireControlMode? authored,
            List<SensorSystem> sensors,
            bool ignoreDamage,
            ref FireControlClass __result)
        {
            if (!DirectorCoordinator.TryClassifyActiveCiws(authored, sensors, ignoreDamage, out var fc))
                return true;
            __result = fc;
            return false;
        }
    }

    internal struct CiwsCallScopeState
    {
        internal CiwsResolveScope PrevScope;
        internal WeaponSystemCIWS? PrevCiws;
        internal ObjectBase? PrevTarget;
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "BeginEngagement")]
    internal static class CiwsBeginEngagementScopePatch
    {
        private static void Prefix(WeaponSystemCIWS __instance, ObjectBase target, out CiwsCallScopeState __state)
        {
            __state.PrevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.LiveBeginEngagement);
            DirectorCoordinator.EnterCiwsBurst(__instance, target, out __state.PrevCiws, out __state.PrevTarget);
        }

        private static Exception? Finalizer(CiwsCallScopeState __state, Exception? __exception)
        {
            DirectorCoordinator.ExitCiwsBurst(__state.PrevCiws, __state.PrevTarget);
            DirectorCoordinator.ExitCiwsScope(__state.PrevScope);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "ResolveFireTick")]
    internal static class CiwsResolveScopePatch
    {
        private static void Prefix(WeaponSystemCIWS __instance, bool arrivalsOnly, out CiwsCallScopeState __state)
        {
            __state.PrevScope = DirectorCoordinator.EnterCiwsScope(
                arrivalsOnly ? CiwsResolveScope.ArrivalsOnly : CiwsResolveScope.LiveFire);
            DirectorCoordinator.EnterCiwsBurst(
                __instance,
                DirectorCoordinator.GetActiveBurstTarget(__instance),
                out __state.PrevCiws,
                out __state.PrevTarget);
        }

        private static Exception? Finalizer(CiwsCallScopeState __state, Exception? __exception)
        {
            DirectorCoordinator.ExitCiwsBurst(__state.PrevCiws, __state.PrevTarget);
            DirectorCoordinator.ExitCiwsScope(__state.PrevScope);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), "CurrentHoldFireTargetRangeUnity")]
    internal static class CiwsHoldFirePreviewScopePatch
    {
        private static void Prefix(WeaponSystemCIWS __instance, ObjectBase target, out CiwsCallScopeState __state)
        {
            __state.PrevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.None);
            DirectorCoordinator.EnterCiwsBurst(__instance, target, out __state.PrevCiws, out __state.PrevTarget);
        }

        private static Exception? Finalizer(CiwsCallScopeState __state, Exception? __exception)
        {
            DirectorCoordinator.ExitCiwsBurst(__state.PrevCiws, __state.PrevTarget);
            DirectorCoordinator.ExitCiwsScope(__state.PrevScope);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.DebugAirGunState))]
    internal static class CiwsDebugPreviewScopePatch
    {
        private static void Prefix(WeaponSystemCIWS __instance, ObjectBase target, out CiwsCallScopeState __state)
        {
            __state.PrevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.None);
            DirectorCoordinator.EnterCiwsBurst(__instance, target, out __state.PrevCiws, out __state.PrevTarget);
        }

        private static Exception? Finalizer(CiwsCallScopeState __state, Exception? __exception)
        {
            DirectorCoordinator.ExitCiwsBurst(__state.PrevCiws, __state.PrevTarget);
            DirectorCoordinator.ExitCiwsScope(__state.PrevScope);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.GetPressFireTargetRangeUnity))]
    internal static class CiwsPressFirePreviewScopePatch
    {
        private static void Prefix(WeaponSystemCIWS __instance, ObjectBase target, out CiwsCallScopeState __state)
        {
            __state.PrevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.None);
            DirectorCoordinator.EnterCiwsBurst(__instance, target, out __state.PrevCiws, out __state.PrevTarget);
        }

        private static Exception? Finalizer(CiwsCallScopeState __state, Exception? __exception)
        {
            DirectorCoordinator.ExitCiwsBurst(__state.PrevCiws, __state.PrevTarget);
            DirectorCoordinator.ExitCiwsScope(__state.PrevScope);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemCIWS), nameof(WeaponSystemCIWS.PredictEngagementExpectedHits),
        new[]
        {
            typeof(ObjectBase), typeof(float), typeof(float), typeof(float), typeof(float),
            typeof(float), typeof(float), typeof(float)
        },
        new[]
        {
            ArgumentType.Normal, ArgumentType.Out, ArgumentType.Out, ArgumentType.Out, ArgumentType.Out,
            ArgumentType.Out, ArgumentType.Out, ArgumentType.Out
        })]
    internal static class CiwsPredictPreviewScopePatch
    {
        private static void Prefix(WeaponSystemCIWS __instance, ObjectBase target, out CiwsCallScopeState __state)
        {
            __state.PrevScope = DirectorCoordinator.EnterCiwsScope(CiwsResolveScope.None);
            DirectorCoordinator.EnterCiwsBurst(__instance, target, out __state.PrevCiws, out __state.PrevTarget);
        }

        private static Exception? Finalizer(CiwsCallScopeState __state, Exception? __exception)
        {
            DirectorCoordinator.ExitCiwsBurst(__state.PrevCiws, __state.PrevTarget);
            DirectorCoordinator.ExitCiwsScope(__state.PrevScope);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.activatePreLaunchGuidance))]
    internal static class GunActivateDirectorsPatch
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            // Locate the foreach (_vwp._associatedSensors) block right before return.
            int assoc = Site(body, Ldfld, "_associatedSensors");
            int start = assoc - 2; // ldarg.0; ldfld _vwp; ldfld _associatedSensors
            Require(start >= 0 && body[start].opcode == Ldarg_0 &&
                body[assoc - 1].LoadsField(AccessTools.Field(typeof(WeaponSystem), "_vwp")));
            int retIdx = body.Count - 1;
            Require(body[retIdx].opcode == Ret);

            var activateMethod = AccessTools.Method(typeof(DirectorCoordinator),
                nameof(DirectorCoordinator.ActivateGunDirectors));
            // Keep any labels attached to `start` (e.g. jump targets from shooting-mode branches).
            var savedLabels = new List<Label>(Labels(body[start]));
            body.RemoveRange(start, retIdx - start);
            var ldThis = new CodeInstruction(Ldarg_0);
            Labels(ldThis).AddRange(savedLabels);
            body.InsertRange(start, new[]
            {
                ldThis,
                new CodeInstruction(Ldarg_1),
                new CodeInstruction(Call, activateMethod)
            });
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.OnUpdate))]
    internal static class GunFixedUpdateDirectorPatch
    {
        private static void Postfix(WeaponSystemGun __instance) => DirectorCoordinator.AfterGunUpdate(__instance);

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions,
            MethodBase original, ILGenerator generator)
        {
            var body = Read(original, instructions);

            // 3. Naval _solution refresh block (right before _engageState = AligningLauncher).
            int checkSol = Site(body, Stfld, "_checkSolutionTime");
            int buildSol = Site(body, Call, "BuildSolution");
            int ifCount = -1;
            for (int i = checkSol + 1; i < buildSol; i++)
            {
                if (body[i].LoadsField(AccessTools.Field(typeof(WeaponParameters), "_associatedSensors")))
                {
                    ifCount = i - 2; // ldarg.0; ldfld _vwp; ldfld _associatedSensors
                    break;
                }
            }
            int endRefresh = buildSol + 1; // instruction immediately after BuildSolution(...)
            Require(ifCount > checkSol && endRefresh < body.Count && body[ifCount].opcode == Ldarg_0);

            // 2. Target-change block: _previousTargetObject = _targetObject; _targetAcquisitionStartTime = ...
            int acqStart = Site(body, Stfld, "_targetAcquisitionStartTime");
            int afterTargetChange = acqStart + 1;
            Require(afterTargetChange < checkSol);

            // 1. _pendingSplashes maturity block: body starts right after `ble.un` / `bgt` check on _pendingSplashes[0].x
            int getRoundTrack = Site(body, Call, "GetRoundTrackingSensor");
            int splashStart = getRoundTrack - 1; // ldarg.0; call GetRoundTrackingSensor
            int removeSplash = Site(body, Callvirt, "RemoveAt");
            int splashEnd = removeSplash + 1;
            Require(splashStart > 0 && body[splashStart].opcode == Ldarg_0 && splashEnd < afterTargetChange);

            // Apply edits in descending index order so anchors remain exact.
            var refreshMethod = AccessTools.Method(typeof(DirectorCoordinator),
                nameof(DirectorCoordinator.RefreshGunNavalSolution));
            var refreshLabels = new List<Label>(Labels(body[ifCount]));
            body.RemoveRange(ifCount, endRefresh - ifCount);
            var refreshCall0 = new CodeInstruction(Ldarg_0);
            Labels(refreshCall0).AddRange(refreshLabels);
            body.InsertRange(ifCount, new[]
            {
                refreshCall0,
                new CodeInstruction(Call, refreshMethod)
            });

            // Append AFTER stfld _targetAcquisitionStartTime WITHOUT moving labels from body[afterTargetChange]
            // (which is the brfalse target when _targetObject == _previousTargetObject!).
            var targetChangedMethod = AccessTools.Method(typeof(DirectorCoordinator),
                nameof(DirectorCoordinator.OnGunTargetChanged));
            Require(Labels(body[afterTargetChange]).Count > 0 && body[afterTargetChange].blocks.Count == 0);
            body.InsertRange(afterTargetChange, new[]
            {
                new CodeInstruction(Ldarg_0),
                new CodeInstruction(Call, targetChangedMethod)
            });

            var splashMethod = AccessTools.Method(typeof(DirectorCoordinator),
                nameof(DirectorCoordinator.ProcessGunSplash));
            var splashLabels = new List<Label>(Labels(body[splashStart]));
            body.RemoveRange(splashStart, splashEnd - splashStart);
            var splashCall0 = new CodeInstruction(Ldarg_0);
            Labels(splashCall0).AddRange(splashLabels);
            body.InsertRange(splashStart, new[]
            {
                splashCall0,
                new CodeInstruction(Call, splashMethod)
            });

            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.fire))]
    internal static class GunRecordSplashPatch
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var body = Read(original, instructions);
            int addIdx = Site(body, Callvirt, "Add");
            Require(addIdx > 0 && addIdx < body.Count - 1);
            var recordMethod = AccessTools.Method(typeof(DirectorCoordinator),
                nameof(DirectorCoordinator.RecordGunSplash));
            // Append AFTER _pendingSplashes.Add(...) WITHOUT moving labels from body[addIdx + 1]
            // (which is the branch target when _currentShootingMode != ShootingMode.Naval!).
            Require(Labels(body[addIdx + 1]).Count > 0 && body[addIdx + 1].blocks.Count == 0);
            body.InsertRange(addIdx + 1, new[]
            {
                new CodeInstruction(Ldarg_0),
                new CodeInstruction(Call, recordMethod)
            });
            return body;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.CleanData))]
    internal static class GunCleanDataDirectorPatch
    {
        private static void Postfix(WeaponSystemGun __instance) => DirectorCoordinator.OnGunCleanData(__instance);
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.GetFireControlSensor))]
    internal static class GunGetFireControlSensorPatch
    {
        private static bool Prefix(WeaponSystemGun __instance, ref SensorSystem? __result)
        {
            __result = DirectorCoordinator.ResolveGunDirector(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), "GetRoundTrackingSensor")]
    internal static class GunGetRoundTrackingSensorPatch
    {
        private static bool Prefix(WeaponSystemGun __instance, ref SensorSystem? __result)
        {
            __result = DirectorCoordinator.GetGunRoundTrackingSensor(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), "CanObserveFallOfShot")]
    internal static class GunCanObserveFallOfShotPatch
    {
        private static bool Prefix(WeaponSystemGun __instance, ref bool __result)
        {
            __result = DirectorCoordinator.CanGunObserveFallOfShot(__instance);
            return false;
        }
    }

    [HarmonyPatch(typeof(WeaponSystemGun), nameof(WeaponSystemGun.PredictCombinedKillChance))]
    internal static class GunPreviewScopePatch
    {
        private static void Prefix(ObjectBase target, ref ObjectBase? __state) =>
            __state = DirectorCoordinator.EnterGunPreview(target);

        private static Exception? Finalizer(ObjectBase? __state, Exception? __exception)
        {
            DirectorCoordinator.ExitGunPreview(__state);
            return __exception;
        }
    }
}
