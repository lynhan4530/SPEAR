#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.Patches
{
    [HarmonyPatch(typeof(ESM), "performESMCalculations")]
    internal static class EsmReadingPatch
    {
        // Let the game produce its pooled echo. Own only insertion into the passive scan list.
        private static void Prefix(ESM __instance, ObjectBase obj, ref bool addContact, out bool __state)
        {
            __state = addContact && EwConfig.EnableMod && EwPassiveIntercepts.IsPassiveReceiver(__instance)
                && obj != null && obj.isUnit();
            if (__state) addContact = false;
        }

        private static void Postfix(ESM __instance, bool __state, SensorEcho __result,
            List<SensorEcho> ____rawESMReadings)
        {
            if (!__state || __result == null || !EwPassiveIntercepts.AcceptEcho(__instance, __result)) return;
            for (int i = 0; i < ____rawESMReadings.Count; i++)
            {
                var other = ____rawESMReadings[i];
                if (Mathf.Abs(Mathf.DeltaAngle(other._toTargetAngleRad * Mathf.Rad2Deg,
                    __result._toTargetAngleRad * Mathf.Rad2Deg)) >= __instance._ep._angularResolutionDegrees * .5f ||
                    !EwReceiverModel.Overlaps(other, __result)) continue;
                if (__result._signalValue > other._signalValue) ____rawESMReadings[i] = __result;
                return;
            }
            ____rawESMReadings.Add(__result);
        }
    }
}
