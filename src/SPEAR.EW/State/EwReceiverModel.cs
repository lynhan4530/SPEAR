#nullable disable
using System;
using System.Runtime.CompilerServices;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    // All multipliers and timing here are game balance estimates.
    internal static class EwReceiverModel
    {
        private sealed class Settings
        {
            internal bool Auto;
            internal bool Wideband;
            internal int Generation;
        }

        private static readonly ConditionalWeakTable<ObjectBase, Settings> Units = new();

        internal static void Register(ESM esm, ReceiverTier tier)
        {
            if (!EwPassiveIntercepts.IsPassiveReceiver(esm) || esm._homeObject == null)
                return;
            Settings settings = Units.GetValue(esm._homeObject, static _ => new Settings());
            if (settings.Generation != EwUnitStateManager.ProfileGeneration)
            {
                settings.Generation = EwUnitStateManager.ProfileGeneration;
                settings.Wideband = false;
            }
            settings.Wideband |= tier == ReceiverTier.Wideband;
        }

        internal static bool Auto(ObjectBase unit) =>
            unit != null && Units.TryGetValue(unit, out var mode) && mode.Auto;

        internal static void Toggle(ObjectBase unit)
        {
            if (unit != null && unit.IsPlayerObject && Units.TryGetValue(unit, out var mode))
                mode.Auto = !mode.Auto;
        }

        internal static bool InPause(SensorSystemECM jammer)
        {
            var unit = jammer?._baseObject;
            if (!EwConfig.EnableMod || unit == null || !Units.TryGetValue(unit, out var mode) ||
                !mode.Auto || mode.Wideband || !unit.IsPlayerObject)
                return false;
            if (!EwPassiveIntercepts.ListeningOnUnit(unit)) return false;
            return (GameTime.missionElapsedTime + unit.UniqueID % 12 + 12) % 12 < 1.5;
        }

        internal static float ReadingRate(ReceiverTier tier, SensorSystemRadar radar)
        {
            float rate = tier == ReceiverTier.Analog ? 0.85f : tier == ReceiverTier.Wideband ? 1.25f : 1f;
            if (radar?._radar?._rp == null || tier == ReceiverTier.Wideband)
                return rate;
            var profile = EwUnitStateManager.GetOrCreateRadarMeta(radar._radar._rp,
                radar._type == SensorSystemRadar.RadarType.Targeting);
            if (profile != null && (profile.Profile.Tier >= RadarEccmTier.AESA ||
                EwUnitStateManager.GetEffectiveRadarMode(radar._baseObject, radar, in profile.Profile) == RadarEnergyMode.Lpi))
                rate *= tier == ReceiverTier.Analog ? 0.4f : 0.75f;
            return rate;
        }

        internal static float Reception(ObjectBase unit, ReceiverTier tier, Globals.Frequency band)
        {
            if (band == Globals.Frequency.Undefined) return 1f;
            float result = 1f;
            var active = EwJammerRegistry.ActiveJammers;
            for (int i = 0; i < active.Count; i++)
            {
                var jammer = active[i];
                var host = jammer?._baseObject;
                if (host == null || host._taskforce != unit._taskforce || InPause(jammer) ||
                    !EwUnitStateManager.IsJammerRadiatingNoise(jammer)) continue;
                if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(jammer, host, unit.transform.position,
                    out _, out var ep, out _, out _)) continue;
                if (ep._type != ECMParameters.ECMType.Defensive &&
                    EwUnitStateManager.GetEffectiveEaMode(host) == AirborneEaMode.C2Attack &&
                    !EwUnitStateManager.IsPrimaryC2Frequency(band)) continue;
                if (ep._frequencies == null || !ep._frequencies.Contains(band) ||
                    !EwMultiPodAndSurgeManager.IsJammerFocusedOnBand(jammer, host, band)) continue;
                float penalty = EwUnitStateManager.GetEffectiveJammerMode(host) == JammerEnergyMode.Spot ? .45f : .75f;
                if (host != unit)
                {
                    if (!EwConfig.EnableFriendlyCoBandEmi) continue;
                    var pos = unit.transform.position;
                    float distance = (host.transform.position - pos).magnitude / EscortAndSurgeMath.UnityPerNmi;
                    if (distance >= 24f) continue;
                    float angle = EwMultiPodAndSurgeManager.GetBestBeamAngleDeg(jammer, host, pos, use3DAngle: true);
                    float extent = angle <= Mathf.Max(1f, ep._jamConeFov * .5f) ? 24f : 4f;
                    penalty *= Mathf.Clamp01(1f - distance / extent);
                }
                float scale = tier == ReceiverTier.Wideband ? .15f : tier == ReceiverTier.EarlyDigital ? .75f : 1f;
                result = Mathf.Min(result, 1f - penalty * scale);
            }
            return result;
        }

        internal static bool Overlaps(SensorEcho a, SensorEcho b)
        {
            var left = a._emittingSensorSystems;
            var right = b._emittingSensorSystems;
            if (left == null || right == null || left.Count == 0 || right.Count == 0)
                return false;
            // Only collapse equivalent single-band radar reports. Keep composite reports intact.
            if (left.Count != 1 || right.Count != 1 || !(left[0] is SensorSystemRadar x) ||
                !(right[0] is SensorSystemRadar y)) return false;
            var band = x._radar?._rp?._frequency;
            return band.HasValue && band != Globals.Frequency.Undefined && band == y._radar?._rp?._frequency;
        }
    }
}
