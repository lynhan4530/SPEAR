#nullable disable
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using AircraftStates;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.Ai.Patches
{
    /// <summary>
    /// Enforces player-order safety (course/rudder and manual waypoint preemption of evasion,
    /// CeaseFire abort on legacy EvadeMissile, AllowCombatSpeedControl with full SpeedRequest
    /// snapshot preservation), blocks state-entry EMCON radar leaks, fixes air-search radar
    /// scan shutoff timestamps &amp; rotation, and cleans up per-unit AI runtime state on destroy.
    /// </summary>
    [HarmonyPatch]
    internal static class PlayerSafetyAndEmconPatch
    {
        private static readonly MethodInfo MethodSensorEnable =
            AccessTools.Method(typeof(SensorSystem), nameof(SensorSystem.Enable), new[] { typeof(bool), typeof(bool) });
        private static readonly MethodInfo MethodEnableAirSearchRadars =
            AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.EnableAirSearchRadars), new[] { typeof(bool), typeof(bool) });
        private static readonly MethodInfo MethodSetTelegraph =
            AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.setTelegraph), new[] { typeof(int) });
        private static readonly FieldInfo FieldTurnOffAirSearchRadarsTime =
            AccessTools.Field(typeof(AI), nameof(AI._turnOffAirSearchRadarsTime));
        private static readonly AccessTools.FieldRef<UnitFormation, Station> RefLastRadarStation =
            AccessTools.FieldRefAccess<UnitFormation, Station>("_lastRadarStation");

        private static readonly AccessTools.FieldRef<Aircraft, AdvancedMissileEvasion> RefAdvancedEvasion =
            AccessTools.FieldRefAccess<Aircraft, AdvancedMissileEvasion>("_state_advancedMissileEvasion");
        private static readonly AccessTools.FieldRef<Aircraft, HashSet<Missile>> RefIgnoredMissiles =
            AccessTools.FieldRefAccess<Aircraft, HashSet<Missile>>("_ignoredMissiles");

        private static readonly MethodInfo HelperGuardSensorEnable =
            AccessTools.Method(typeof(PlayerSafetyAndEmconPatch), nameof(GuardSensorEnable));
        private static readonly MethodInfo HelperGuardEnableAirSearchRadars =
            AccessTools.Method(typeof(PlayerSafetyAndEmconPatch), nameof(GuardEnableAirSearchRadars));
        private static readonly MethodInfo HelperGuardSetTelegraph =
            AccessTools.Method(typeof(PlayerSafetyAndEmconPatch), nameof(GuardSetTelegraph));
        private static readonly MethodInfo HelperGuardSetSpeedMach =
            AccessTools.Method(typeof(PlayerSafetyAndEmconPatch), nameof(GuardSetSpeedMach));
        private static readonly MethodInfo HelperGuardRestoreSpeed =
            AccessTools.Method(typeof(PlayerSafetyAndEmconPatch), nameof(GuardRestoreSpeed));
        private static readonly MethodInfo HelperGetAirScanShutoffTime =
            AccessTools.Method(typeof(PlayerSafetyAndEmconPatch), nameof(GetAirScanShutoffTime));

        // -----------------------------------------------------------------
        // 1. Unit lifecycle cleanup
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), "OnDestroy")]
        [HarmonyPrefix]
        private static void ObjectBaseOnDestroyPrefix(ObjectBase __instance)
        {
            AiRuntimeState.RemoveUnit(__instance);
            AiAswRuntimeState.RemoveUnit(__instance);
            if (__instance != null)
            {
                SignatureDisciplinePatch.RemoveUnit(__instance.UniqueID);
                EwStandoffAndAntiArmPatch.RemoveUnit(__instance.UniqueID);
                LaserGuardAndBuddyPatch.RemoveUnit(__instance.UniqueID);
                SupportSelfDefensePatch.RemoveUnit(__instance.UniqueID);
            }
        }

        // -----------------------------------------------------------------
        // 2. Manual waypoint preemption & CeaseFire abort for legacy EvadeMissile
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.setWaypointTask),
            new[] { typeof(GeoPosition), typeof(string), typeof(WaypointData.WaypointHeightState) })]
        [HarmonyPostfix]
        private static void SetWaypointTaskGeoPostfix(ObjectBase __instance, string name)
        {
            if (__instance is not Aircraft aircraft || !aircraft.IsPlayerObject)
                return;

            // Ignore internal AI/strike/EW temporary waypoints.
            if (!string.IsNullOrEmpty(name) &&
                (name == "EwAiStandoffShift" || name == "tmp" || name.StartsWith("WP_", System.StringComparison.Ordinal)))
            {
                return;
            }

            PreemptActiveEvasion(aircraft);
        }

        [HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.SetWaypointTask), new[] { typeof(WaypointData) })]
        [HarmonyPostfix]
        private static void SetWaypointTaskDataPostfix(ObjectBase __instance)
        {
            if (__instance is not Aircraft aircraft || !aircraft.IsPlayerObject)
                return;

            PreemptActiveEvasion(aircraft);
        }

        internal static void PreemptActiveEvasion(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.StateMachine == null)
                return;

            IState current = aircraft.StateMachine.CurrentState;
            AdvancedMissileEvasion adv = RefAdvancedEvasion != null ? RefAdvancedEvasion(aircraft) : null;
            if (adv != null && current == adv)
            {
                Missile m = adv.MissileToEvade;
                if (m != null && !m.IsDestroyed && RefIgnoredMissiles != null)
                    RefIgnoredMissiles(aircraft)?.Add(m);
                adv.IsFinished = true;
                AiRuntimeState.ClearEvasion(aircraft.UniqueID);
            }
        }

        // -----------------------------------------------------------------
        // 3. Speed-lock (AllowCombatSpeedControl) + full SpeedRequest snapshots
        //    on AdvancedMissileEvasion
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(AdvancedMissileEvasion), "DetermineStrategy")]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AdvancedEvasionDetermineStrategyTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceSetSpeedCommandMach(instructions);
        }

        [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onEnter))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AdvancedEvasionOnEnterTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceSetSpeedCommandMach(instructions);
        }

        [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onExit))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> AdvancedEvasionOnExitTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceSetSpeedCommandRestore(instructions);
        }

        private static IEnumerable<CodeInstruction> ReplaceSetSpeedCommandMach(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int patched = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if ((codes[i].opcode == OpCodes.Call || codes[i].opcode == OpCodes.Callvirt) &&
                    codes[i].operand is MethodInfo mi &&
                    mi.Name == "SetSpeedCommand" &&
                    mi.IsGenericMethod &&
                    mi.GetGenericArguments().Length == 1 &&
                    mi.GetGenericArguments()[0] == typeof(ConstantMach))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = HelperGuardSetSpeedMach;
                    patched++;
                }
            }
            if (patched > 0)
                AiPlugin.Log?.LogInfo($"[AI] Guarded {patched} AdvancedMissileEvasion ConstantMach call(s).");
            return codes;
        }

        private static IEnumerable<CodeInstruction> ReplaceSetSpeedCommandRestore(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            for (int i = 0; i < codes.Count; i++)
            {
                if ((codes[i].opcode == OpCodes.Call || codes[i].opcode == OpCodes.Callvirt) &&
                    codes[i].operand is MethodInfo mi &&
                    mi.Name == "SetSpeedCommand" &&
                    mi.IsGenericMethod &&
                    mi.GetGenericArguments().Length == 1 &&
                    mi.GetGenericArguments()[0] == typeof(ConstantSpeed))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = HelperGuardRestoreSpeed;
                }
            }
            return codes;
        }

        private static void GuardSetSpeedMach(ObjectBase host, in ConstantMach order)
        {
            if (host == null)
                return;

            SpeedRequest original = host.Speed != null ? host.Speed.Request : default;
            int originalTelegraph = host is Aircraft acBefore ? acBefore._telegraph : 0;
            if (!AiSafetyMath.ShouldAllowStateSpeedChange(host.IsPlayerObject, !host.AllowCombatSpeedControl))
            {
                AiRuntimeState.CaptureEvasionSpeed(
                    host.UniqueID, overrodeSpeed: false, in original, in original,
                    originalTelegraph, originalTelegraph, overrodeTelegraph: false);
                return;
            }

            SpeedRequest commanded = order.ToRequest();
            host.SetSpeedCommand(in commanded);
            int commandedTelegraph = host is Aircraft acAfter ? acAfter._telegraph : originalTelegraph;
            AiRuntimeState.CaptureEvasionSpeed(
                host.UniqueID, overrodeSpeed: true, in original, in commanded,
                originalTelegraph, commandedTelegraph, overrodeTelegraph: false);
        }

        private static void GuardRestoreSpeed(ObjectBase host, in ConstantSpeed fallbackOrder)
        {
            if (host == null)
                return;

            AiRuntimeState.ClearEvasion(host.UniqueID);
            SpeedRequest current = host.Speed != null ? host.Speed.Request : default;
            if (AiRuntimeState.TryConsumeEvasionSpeedRestore(
                    host.UniqueID, in current, out SpeedRequest original, out bool restoreTelegraph, out int originalTelegraph))
            {
                if (!AiSafetyMath.ShouldAllowStateSpeedChange(host.IsPlayerObject, !host.AllowCombatSpeedControl))
                    return;

                if (original.Kind != SpeedKind.None)
                    host.SetSpeedCommand(in original);
                else
                    host.SetSpeedCommand(in fallbackOrder);

                if (restoreTelegraph && host is Aircraft ac)
                    ac._telegraph = originalTelegraph;
            }
        }

        // -----------------------------------------------------------------
        // 4. EMCON radar-enable & speed-lock guards on CAP / CombatAirPatrol / EngageAirContact
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(CAP), nameof(CAP.onEnter))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CapOnEnterTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return GuardRadarAndTelegraph(instructions);
        }

        [HarmonyPatch(typeof(CAP), nameof(CAP.onUpdate))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CapOnUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return GuardRadarAndTelegraph(instructions);
        }

        [HarmonyPatch(typeof(CAP), nameof(CAP.onExit))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CapOnExitTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return GuardRadarAndTelegraph(instructions);
        }

        [HarmonyPatch(typeof(CombatAirPatrol), nameof(CombatAirPatrol.onEnter))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CombatAirPatrolOnEnterTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return GuardRadarAndTelegraph(instructions);
        }

        [HarmonyPatch(typeof(EngageAirContact), nameof(EngageAirContact.onEnter))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> EngageAirContactOnEnterTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            return GuardRadarAndTelegraph(instructions);
        }

        private static IEnumerable<CodeInstruction> GuardRadarAndTelegraph(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].Calls(MethodSensorEnable))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = HelperGuardSensorEnable;
                }
                else if (codes[i].Calls(MethodEnableAirSearchRadars))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = HelperGuardEnableAirSearchRadars;
                }
                else if (codes[i].Calls(MethodSetTelegraph))
                {
                    codes[i].opcode = OpCodes.Call;
                    codes[i].operand = HelperGuardSetTelegraph;
                }
            }
            return codes;
        }

        private static void GuardSensorEnable(SensorSystem sensor, bool allowMessage, bool turnOffAfterEngage)
        {
            if (sensor == null)
                return;

            ObjectBase host = sensor._baseObject;
            if (host != null)
            {
                bool emcon = host.Emcon.Value;
                bool exclude = host._ai != null && host._ai._excludeFromAIRadarRoutine;
                if (!AiSafetyMath.ShouldAllowStateRadarEnable(emcon, exclude))
                    return;
            }

            sensor.Enable(allowMessage, turnOffAfterEngage);
        }

        private static void GuardEnableAirSearchRadars(ObjectBase host, bool setTimer, bool formationCheck)
        {
            if (host == null)
                return;

            bool emcon = host.Emcon.Value;
            bool exclude = host._ai != null && host._ai._excludeFromAIRadarRoutine;
            if (!AiSafetyMath.ShouldAllowStateRadarEnable(emcon, exclude))
                return;

            host.EnableAirSearchRadars(setTimer, formationCheck);
        }

        private static void GuardSetTelegraph(ObjectBase host, int telegraph)
        {
            if (host == null)
                return;

            if (!AiSafetyMath.ShouldAllowStateSpeedChange(host.IsPlayerObject, !host.AllowCombatSpeedControl))
                return;

            host.setTelegraph(telegraph);
        }

        // -----------------------------------------------------------------
        // 5. UnitFormation.CheckForRadarScan timer & _lastRadarStation rotation fix
        // -----------------------------------------------------------------
        [HarmonyPatch(typeof(UnitFormation), nameof(UnitFormation.CheckForRadarScan))]
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> CheckForRadarScanTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int patched = 0;
            for (int i = 0; i < codes.Count - 1; i++)
            {
                if (codes[i].opcode == OpCodes.Ldc_R8 &&
                    codes[i].operand is double d &&
                    d == 3.0 &&
                    FieldTurnOffAirSearchRadarsTime != null &&
                    codes[i + 1].StoresField(FieldTurnOffAirSearchRadarsTime))
                {
                    codes[i] = new CodeInstruction(OpCodes.Call, HelperGetAirScanShutoffTime);
                    patched++;
                }
            }

            if (patched == 0)
                AiPlugin.Log?.LogWarning("[AI] CheckForRadarScan air-search timer anchor not found; shutoff fix skipped.");

            return codes;
        }

        private static double GetAirScanShutoffTime()
        {
            return AiSafetyMath.ResolveAirScanShutoffTime(GameTime.missionElapsedTime, 3.0);
        }

        [HarmonyPatch(typeof(UnitFormation), "GetStationForRadar")]
        [HarmonyPostfix]
        private static void GetStationForRadarPostfix(UnitFormation __instance, Station __result)
        {
            if (__instance != null && __result != null && RefLastRadarStation != null)
            {
                RefLastRadarStation(__instance) = __result;
            }
        }
    }
}
