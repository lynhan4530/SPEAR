#nullable disable
using System.Globalization;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.Patches
{
    /// <summary>
    /// Fixes vanilla's IRSignatureValues.getIRSignatureValue only matching 11 keyword strings,
    /// which silently converted decimal Workshop IRSignature values (e.g. LRASM 0.00001) to Medium (100.0).
    /// </summary>
    [HarmonyPatch(typeof(IRSignatureValues), nameof(IRSignatureValues.getIRSignatureValue))]
    internal static class IrSignatureParsingPatch
    {
        private static bool Prefix(string value, ref float __result)
        {
            if (!DynamicIrConfig.EnableNumericIrSignatureFix || string.IsNullOrWhiteSpace(value))
                return true;

            if (float.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
                && !float.IsNaN(parsed)
                && !float.IsInfinity(parsed)
                && parsed >= 0f)
            {
                __result = parsed <= 0f ? 0f : Mathf.Max(parsed, 0.0001f);
                return false;
            }

            return true;
        }
    }
}
