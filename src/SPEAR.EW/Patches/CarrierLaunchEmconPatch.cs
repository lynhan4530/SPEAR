#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch]
    internal static class CarrierLaunchEmconPatch
    {
        private static readonly MethodBase LaunchConstructor = AccessTools.Constructor(typeof(LaunchTask),
            new[] { typeof(FlightDeck), typeof(VehicleTypeOnBoard), typeof(ObjectBase), typeof(Elevator), typeof(LaunchTaskParameters) });
        private static readonly MethodBase SpawnEnter = AccessTools.Method(typeof(Spawn), nameof(Spawn.onEnter));
        private static readonly MethodBase CalculateDeviation =
            AccessTools.Method(AccessTools.Inner(typeof(Missile), "TerminalApproach"), "CalculateDeviation");
        private static readonly MethodInfo SetEmcon =
            AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.setEMCON), new[] { typeof(bool), typeof(bool) });
        private static readonly FieldInfo SpawnTask = AccessTools.Field(typeof(Spawn), "_flightDeckTask");
        private static readonly FieldInfo TerminalMissile =
            AccessTools.Field(AccessTools.Inner(typeof(Missile), "State"), "_missile");

        private static bool _constructorPatched;
        private static bool _spawnPatched;
        private static bool _defensiveSelectionPatched;
        private static FlightDeckTask _currentLaunch;
        private static ObjectBase _currentReceiver;
        private static bool HooksReady => _constructorPatched && _spawnPatched && _defensiveSelectionPatched;

        private static bool Prepare()
        {
            if (LaunchConstructor != null && SpawnEnter != null && CalculateDeviation != null &&
                SetEmcon != null && SpawnTask != null && TerminalMissile != null)
                return true;

            EwPlugin.Log.LogWarning("[DynamicEW] Carrier launch ECM standby disabled: game methods or fields did not match.");
            return false;
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return LaunchConstructor;
            yield return SpawnEnter;
            yield return CalculateDeviation;
        }

        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = instructions.ToList();
            bool defensiveSelection = original == CalculateDeviation;
            bool spawn = original == SpawnEnter;
            int match = -1;
            int count = 0;
            for (int i = 0; i < code.Count; i++)
            {
                bool matches = defensiveSelection
                    ? code[i].opcode == OpCodes.Isinst && Equals(code[i].operand, typeof(SensorSystemECM))
                    : code[i].Calls(SetEmcon);
                if (!matches)
                    continue;

                match = i;
                count++;
            }

            bool wasReady = HooksReady;
            if (defensiveSelection)
                _defensiveSelectionPatched = count == 1;
            else if (spawn)
                _spawnPatched = count == 1;
            else
                _constructorPatched = count == 1;

            if (count != 1)
            {
                EwPlugin.Log.LogWarning($"[DynamicEW] Carrier launch ECM standby disabled: expected one match in {original.Name}, found {count}.");
                return code;
            }

            CodeInstruction replaced = code[match];
            // Keep any branch labels on the first instruction of the replacement.
            replaced.opcode = OpCodes.Ldarg_0;
            replaced.operand = null;
            if (defensiveSelection)
            {
                code.Insert(match + 1, new CodeInstruction(OpCodes.Ldfld, TerminalMissile));
                code.Insert(match + 2, CodeInstruction.Call(typeof(CarrierLaunchEmconPatch), nameof(SelectDefensiveCandidate)));
            }
            else
            {
                if (spawn)
                    code.Insert(++match, new CodeInstruction(OpCodes.Ldfld, SpawnTask));
                code.Insert(match + 1, CodeInstruction.Call(typeof(CarrierLaunchEmconPatch), nameof(ApplyInheritedEmcon)));
            }

            if (!wasReady && HooksReady)
                EwPlugin.Log.LogInfo("[DynamicEW] Carrier launch ECM standby hooks ready.");

            return code;
        }

        internal static bool IsInheritingEmcon(ObjectBase receiver) =>
            _currentLaunch != null && ReferenceEquals(receiver, _currentReceiver);

        internal static bool TryPreservePod(ObjectBase receiver, SensorSystemECM pod)
        {
            if (!IsInheritingEmcon(receiver) || pod._associatedTarget != null || pod._geoPositionTargeted || pod.Jams.Value ||
                !CarrierLaunchStandby.IsEligible(pod) ||
                (_currentLaunch._ltp._fromSave && !CarrierLaunchStandby.Contains(pod)))
                return false;

            CarrierLaunchStandby.Mark(pod);
            return true;
        }

        private static void ApplyInheritedEmcon(ObjectBase receiver, bool emcon, bool message, FlightDeckTask task)
        {
            if (!HooksReady ||
                !EwConfig.EnableMod || !EwConfig.EnableStrictDefensiveEmcon ||
                task is not LaunchTask || task._ltp == null || task._flightDeck?._baseObject is not Vessel ||
                !(receiver is Aircraft || receiver is Helicopter) || receiver._taskforce == null || !receiver.IsPlayerObject)
            {
                receiver.setEMCON(emcon, message);
                return;
            }

            FlightDeckTask previousLaunch = _currentLaunch;
            ObjectBase previousReceiver = _currentReceiver;
            _currentLaunch = task;
            _currentReceiver = receiver;
            try
            {
                receiver.setEMCON(emcon, message);
            }
            finally
            {
                _currentReceiver = previousReceiver;
                _currentLaunch = previousLaunch;
            }
        }

        private static SensorSystemECM SelectDefensiveCandidate(SensorSystem sensor, Missile missile)
        {
            var pod = sensor as SensorSystemECM;
            return CarrierLaunchStandby.IsSilent(pod) && missile != null && EwTerminalState.IsStrictRfMissile(missile)
                ? null
                : pod;
        }
    }
}
