#nullable disable
using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Radar.State;
using Unity.Entities;
using UnityEngine;

namespace SPEAR.Radar.Patches
{
    /// <summary>
    /// Enforces physical antenna scan periods, electronic single-sweep confirmation,
    /// EMCON/shutdown sweep-memory clears immune to 100x-3000x time compression,
    /// TrackComponent.MaxAge sync (strictly on SearchRadar), and AI PlotHoldWindow sync.
    /// </summary>
    internal static class RadarScanCadencePatch
    {
        private static readonly AccessTools.FieldRef<SearchRadar, double> RefNextPaintTime =
            AccessTools.FieldRefAccess<SearchRadar, double>("_nextPaintTime");

        private static readonly AccessTools.FieldRef<SearchRadar, bool> RefSweepGating =
            AccessTools.FieldRefAccess<SearchRadar, bool>("_sweepGating");

        private static readonly AccessTools.FieldRef<SearchRadar, HashSet<int>> RefPaintedLastSweep =
            AccessTools.FieldRefAccess<SearchRadar, HashSet<int>>("_paintedLastSweep");

        private static readonly AccessTools.FieldRef<SearchRadar, HashSet<int>> RefPaintedThisSweep =
            AccessTools.FieldRefAccess<SearchRadar, HashSet<int>>("_paintedThisSweep");

        private static float ResolvePeriod(SearchRadar sr)
        {
            SensorSystemRadar ssr = sr?._parentRadarSystem;
            if (ssr == null)
                return 0f;

            RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
            if (RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                return 0f;

            bool observeActive = ReactionTime.ObserveActive(sr._homeObject);
            float oodaScale = observeActive ? ReactionTime.ScaleFor(sr._homeObject) : 1f;
            return RadarAntennaMath.ResolveEffectiveSweepPeriod(
                in profile,
                ssr._type == SensorSystemRadar.RadarType.DirectedSearch,
                ssr.ScanPeriodSeconds,
                observeActive,
                oodaScale);
        }

        [HarmonyPatch(typeof(SearchRadar), "SweepPeriod")]
        internal static class SweepPeriodPatch
        {
            [HarmonyPostfix]
            private static void Postfix(SearchRadar __instance, ref float __result)
            {
                if (!RadarPlugin.IsActive || !RadarConfig.EnableAntennaScanCadence || __instance?._parentRadarSystem == null)
                    return;

                SensorSystemRadar ssr = __instance._parentRadarSystem;
                RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
                if (RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                    return;

                __result = ResolvePeriod(__instance);
            }
        }

        [HarmonyPatch(typeof(SearchRadar), nameof(SearchRadar.CalculateRawSensorContacts))]
        internal static class CalculateRawSensorContactsClampPatch
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(SearchRadar __instance)
            {
                if (!RadarPlugin.IsActive || !RadarConfig.EnableAntennaScanCadence ||
                    __instance?._parentRadarSystem == null || RefNextPaintTime == null)
                    return;

                float period = ResolvePeriod(__instance);
                if (period <= 0.01f)
                    return;

                ref double nextPaint = ref RefNextPaintTime(__instance);
                double now = GameTime.missionElapsedTime;
                // Forward future/NaN clamp only (never elapsed-time wipe, which breaks 100x-3000x compression).
                if (!double.IsNegativeInfinity(nextPaint) &&
                    (double.IsNaN(nextPaint) || nextPaint - now > period * 2.5))
                {
                    nextPaint = now + period;
                }
            }
        }

        [HarmonyPatch(typeof(SearchRadar), "createRadarEchoes")]
        internal static class ElectronicConfirmGatePatch
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.Low)]
            private static void Prefix(SearchRadar __instance)
            {
                if (!RadarPlugin.IsActive || !RadarConfig.EnableAntennaScanCadence ||
                    __instance?._parentRadarSystem == null || RefSweepGating == null)
                    return;

                SensorSystemRadar ssr = __instance._parentRadarSystem;
                RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
                if (RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                    return;

                bool observeActive = ReactionTime.ObserveActive(__instance._homeObject);
                bool needsTwo = RadarAntennaMath.RequiresTwoSweepConfirm(
                    in profile,
                    ssr._type == SensorSystemRadar.RadarType.DirectedSearch,
                    observeActive);
                if (!needsTwo)
                    RefSweepGating(__instance) = false;
            }
        }

        [HarmonyPatch(typeof(SeaPower.Radar), nameof(SeaPower.Radar.setActive))]
        internal static class ClearSweepMemoryOnShutdownPatch
        {
            [HarmonyPrefix]
            [HarmonyPriority(Priority.First)]
            private static void Prefix(SeaPower.Radar __instance, bool active)
            {
                // O(1) transition guard: OnUpdate calls setActive(false) every frame while OFF.
                if (active || __instance == null || !__instance._isActive)
                    return;

                if (!(__instance is SearchRadar sr))
                    return;

                if (RefPaintedLastSweep != null)
                {
                    HashSet<int> last = RefPaintedLastSweep(sr);
                    if (last != null && last.Count > 0)
                        last.Clear();
                }

                if (RefPaintedThisSweep != null)
                {
                    HashSet<int> current = RefPaintedThisSweep(sr);
                    if (current != null && current.Count > 0)
                        current.Clear();
                }
            }
        }

        [HarmonyPatch(typeof(SeaPower.Radar), "CreateRadarTrack")]
        internal static class SearchTrackMaxAgePatch
        {
            [HarmonyPostfix]
            private static void Postfix(SeaPower.Radar __instance, ref Entity __result)
            {
                if (!RadarPlugin.IsActive || !RadarConfig.EnableAntennaScanCadence)
                    return;

                // Strictly SearchRadar — never delay FireControlRadar track drops after coast expires!
                if (!(__instance is SearchRadar sr) || __result == Entity.Null || sr._parentRadarSystem == null)
                    return;

                float effectivePeriod = ResolvePeriod(sr);
                if (effectivePeriod <= 0.01f)
                    return;

                Unity.Entities.World world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
                if (world == null)
                    return;

                EntityManager em = world.EntityManager;
                if (!em.Exists(__result) || !em.HasComponent<TrackComponent>(__result))
                    return;

                TrackComponent tc = em.GetComponentData<TrackComponent>(__result);
                float minAge = effectivePeriod * 1.6f + 0.5f;
                if (minAge > tc.MaxAge)
                {
                    tc.MaxAge = minAge;
                    em.SetComponentData(__result, tc);
                }
            }
        }

        [HarmonyPatch(typeof(ReactionTime), nameof(ReactionTime.PlotHoldWindow))]
        internal static class PlotHoldWindowSyncPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ObjectBase unit, ref float __result)
            {
                if (!RadarPlugin.IsActive || !RadarConfig.EnableAntennaScanCadence)
                    return;

                var searchRadars = unit?._obp?._searchRadarSystems;
                if (searchRadars == null || searchRadars.Count == 0)
                    return;

                float maxPeriod = 0f;
                bool observeActive = ReactionTime.ObserveActive(unit);
                float oodaScale = observeActive ? ReactionTime.ScaleFor(unit) : 1f;

                for (int i = 0; i < searchRadars.Count; i++)
                {
                    SensorSystemRadar ssr = searchRadars[i];
                    if (ssr == null)
                        continue;
                    RadarProfile profile = RadarStateManager.ResolveProfile(ssr);
                    if (RadarPropagationPatch.ShouldBypassRadar(ssr, in profile))
                        continue;

                    float period = RadarAntennaMath.ResolveEffectiveSweepPeriod(
                        in profile,
                        ssr._type == SensorSystemRadar.RadarType.DirectedSearch,
                        ssr.ScanPeriodSeconds,
                        observeActive,
                        oodaScale);
                    if (period > maxPeriod)
                        maxPeriod = period;
                }

                float floorWindow = maxPeriod * 1.6f;
                if (floorWindow > __result)
                    __result = floorWindow;
            }
        }
    }
}
