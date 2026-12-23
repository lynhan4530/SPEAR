#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.CEC;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.CIC.Patches
{
    /// <summary>
    /// Surfaces live CEC datalink status, EW C2 disruption, and separate surface/subsurface
    /// orient lane cards directly in Sea Power's native Engagement Board.
    /// Only runs when the board is open.
    /// </summary>
    [HarmonyPatch]
    internal static class CicBoardPatch
    {
        private const float MetersPerUnityUnit = 67.200066f;
        private const float MetersPerNm = 1852f;
        private const int SurfaceCardIdOffset = 900000000;

        private static readonly AccessTools.FieldRef<EngagementBoardViewModel, ObjectBase> BoardUnit =
            AccessTools.FieldRefAccess<EngagementBoardViewModel, ObjectBase>("_unit");

        private static readonly AccessTools.FieldRef<EngagementBoardViewModel, Dictionary<int, EngagementTrackViewModel>> BoardCardPool =
            AccessTools.FieldRefAccess<EngagementBoardViewModel, Dictionary<int, EngagementTrackViewModel>>("_cardPool");

        private static readonly List<CicSurfaceOrientLane.SurfaceBoardEntry> _activeScratch =
            new List<CicSurfaceOrientLane.SurfaceBoardEntry>(8);
        private static readonly List<CicSurfaceOrientLane.SurfaceBoardEntry> _queuedScratch =
            new List<CicSurfaceOrientLane.SurfaceBoardEntry>(16);

        [HarmonyPatch(typeof(EngagementBoardViewModel), "BuildDatalinkText")]
        [HarmonyPostfix]
        private static void EnrichDatalinkText(EngagementBoardViewModel __instance, ref string __result)
        {
            if (!CicPlugin.IsActive || __instance == null)
                return;

            ObjectBase unit = BoardUnit(__instance);
            if (unit == null)
                return;

            if (CecPlugin.IsLoaded && CecConfig.SimulateRadarDamage)
            {
                CecAvailability state = CecModuleSimulation.GetState(unit);
                if (state.Offline)
                    __result += " [CEC Offline]";
                else if (state.Reduced)
                    __result += state.Delay >= 12 ? " [CEC Heavy Damage]" : " [CEC Reduced]";
            }

            if (EwC2AttackManager.TryGetVictimState(unit, out C2VictimSnapshot snap))
            {
                C2DisruptionLevel shown = snap.Level != C2DisruptionLevel.None ? snap.Level : snap.LocalLevel;
                if (snap.RelayRelievedIsolation)
                    __result += $" [EW C2 Relieved {snap.C2Load:0.00}]";
                else if (shown == C2DisruptionLevel.Severe)
                    __result += $" [EW C2 Isolated {snap.C2Load:0.00}]";
                else if (shown == C2DisruptionLevel.Heavy)
                    __result += $" [EW C2 Heavy {snap.C2Load:0.00}]";
                else if (shown == C2DisruptionLevel.Light)
                    __result += $" [EW C2 Light {snap.C2Load:0.00}]";
            }

            if (CicSurfaceOrientLane.TryGetCounts(unit, out int active, out int queued))
            {
                __result += queued > 0
                    ? $" | Surface: {active} eval, {queued} queued"
                    : $" | Surface: {active} eval";
            }
        }

        [HarmonyPatch(typeof(EngagementBoardViewModel), "BuildLanes")]
        [HarmonyPostfix]
        private static void InjectSurfaceOrientCards(EngagementBoardViewModel __instance)
        {
            if (!CicPlugin.IsActive || __instance == null || __instance.Lanes == null || __instance.Lanes.Count < 2)
                return;

            ObjectBase unit = BoardUnit(__instance);
            if (unit == null || unit.IsDestroyed)
                return;

            CicSurfaceOrientLane.CopyBoardEntries(unit, _activeScratch, _queuedScratch);
            if (_activeScratch.Count == 0 && _queuedScratch.Count == 0)
                return;

            EngagementLaneViewModel orientLane = __instance.Lanes[1];
            Dictionary<int, EngagementTrackViewModel> pool = BoardCardPool(__instance);
            PlottingTable table = ReactionTime.UsesLocalPlotOnly(unit)
                ? unit.PlottingTable
                : (unit._taskforce?.PlottingTable ?? unit.PlottingTable);

            for (int i = 0; i < _activeScratch.Count; i++)
            {
                EngagementTrackViewModel card = BuildSurfaceCard(unit, table, pool, _activeScratch[i]);
                if (card != null)
                    orientLane.WorkedTracks.Add(card);
            }

            for (int i = 0; i < _queuedScratch.Count; i++)
            {
                EngagementTrackViewModel card = BuildSurfaceCard(unit, table, pool, _queuedScratch[i]);
                if (card != null)
                    orientLane.Tracks.Add(card);
            }

            orientLane.HasWorked = orientLane.WorkedTracks.Count > 0;
            orientLane.IsEmpty = orientLane.Tracks.Count == 0 && orientLane.WorkedTracks.Count == 0;
        }

        private static EngagementTrackViewModel BuildSurfaceCard(
            ObjectBase host,
            PlottingTable table,
            Dictionary<int, EngagementTrackViewModel> pool,
            in CicSurfaceOrientLane.SurfaceBoardEntry entry)
        {
            ObjectBase target = entry.Target;
            if (target == null || target.IsDestroyed)
                return null;

            Vehicle vehicle = null;
            table?.LocalVehicles?.TryGetValue(target, out vehicle);
            int displayTrackId = vehicle != null ? vehicle.Id : target.UniqueID;
            int poolKey = unchecked(SurfaceCardIdOffset + displayTrackId);

            EngagementTrackViewModel card = null;
            if (pool != null && pool.TryGetValue(poolKey, out EngagementTrackViewModel existing) && existing.Contact == target)
            {
                card = existing;
            }
            else
            {
                card = new EngagementTrackViewModel(target, displayTrackId);
                if (pool != null)
                    pool[poolKey] = card;
            }

            bool isTorpedo = target._type == ObjectBase.ObjectType.Torpedo;
            bool isSub = target.IsSubUnit;
            card.IsSurface = true;
            card.IsWorked = !entry.Queued;
            card.SurfaceTag = isTorpedo ? "TORPEDO" : (isSub ? "SUB" : "SURFACE");
            card.TrackLabel = displayTrackId.ToString();

            bool identified = vehicle != null && vehicle.Identified.Value;
            card.ContactLabel = identified
                ? target.DisplayNameShort
                : (isTorpedo ? "Torpedo contact" : (isSub ? "Submarine contact" : "Surface contact"));

            if (host.transform != null && target.transform != null)
            {
                Vector3 delta = target.transform.position - host.transform.position;
                float bearing = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
                if (bearing < 0f) bearing += 360f;
                float rangeNm = delta.magnitude * MetersPerUnityUnit / MetersPerNm;
                card.RangeText = $"{bearing:000} / {rangeNm:0} nm";
            }
            else
            {
                card.RangeText = "";
            }

            if (entry.Queued)
            {
                card.StatusText = isTorpedo ? "Queued (torpedo)" : (isSub ? "Queued (sub)" : "Queued (surface)");
                card.ClearClock();
            }
            else
            {
                card.StatusText = isTorpedo ? "Evaluating torpedo" : (isSub ? "Evaluating sub" : "Evaluating surface");
                card.SetClock(entry.EndTime, entry.Cost);
                card.UpdateClock(GameTime.missionElapsedTime);
            }

            card.Urgency = entry.SortKey;
            return card;
        }
    }
}
