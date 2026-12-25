#nullable disable
using System;
using System.Collections.Generic;
using System.Windows.Input;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using HarmonyLib;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI.ViewModels;
using UniRx;

namespace DynamicEwMod.UI
{
    [HarmonyPatch]
    internal static class RacetrackContextMenuPatch
    {
        private static readonly List<ObjectBase> _friendlyAnchorScratch = new List<ObjectBase>(16);

        [HarmonyPatch(typeof(ObjectBaseViewModel), "GetContextMenuItems")]
        [HarmonyPostfix]
        private static void GetContextMenuItemsPostfix(ObjectBaseViewModel __instance, ref TrulyObservableCollection<ContextMenuItem> __result)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableRacetrackOrbit || __instance == null || __result == null)
                return;

            if (!(__instance._objectBase is Aircraft ac) || ac.IsDestroyed || ac._taskforce != Globals._playerTaskforce || !ac.AcceptsOrdersFromPlayer)
                return;

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(ac);
            if (cfg == null)
                return;

            var items = new TrulyObservableCollection<ContextMenuItem>();

            int followDistInt = (int)Math.Round(cfg.FollowDistanceNm);
            int standoffDistInt = (int)Math.Round(cfg.StandoffRangeNm);
            bool isThisGroupPicking = EwRacetrackManager.AimPointGroupKey == cfg.GroupKey;
            RacetrackMapPickMode pickMode = isThisGroupPicking ? EwRacetrackManager.ActiveMapPickMode : RacetrackMapPickMode.None;

            // 1. Place & Aim (2-Click)
            items.Add(new ContextMenuItem(
                label: "Place & Aim on Map (2-Click)...",
                command: new DelegateCommand(_ => EwRacetrackManager.BeginPlaceAndAimSelection(ac)),
                isChecked: MakeBoolProp(pickMode == RacetrackMapPickMode.PlaceAndAim_Center || pickMode == RacetrackMapPickMode.PlaceAndAim_Aim),
                tooltip: "Click 1: place racetrack center on map (shows reach ring). Click 2: click direction to face (R-Click/Esc on Click 2 keeps Auto heading)."));

            // 2. Standoff Orbit from Point
            items.Add(new ContextMenuItem(
                label: "Standoff Orbit from Point (" + standoffDistInt + " nm)...",
                command: new DelegateCommand(_ => EwRacetrackManager.BeginStandoffFromPointSelection(ac)),
                isChecked: MakeBoolProp(pickMode == RacetrackMapPickMode.StandoffFromPoint),
                tooltip: "Click an enemy or map point to automatically place the racetrack " + standoffDistInt + " nm back facing it."));

            // 3. Follow top friendly carrier/leader (Ahead / Port / Stbd)
            CollectFriendlyCarrierAnchors(_friendlyAnchorScratch, maxCount: 1);
            if (_friendlyAnchorScratch.Count > 0)
            {
                ObjectBase topShip = _friendlyAnchorScratch[0];
                int shipId = topShip.UniqueID;
                string shipName = topShip.DisplayNameShort;
                bool isThisShip = cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && cfg.FollowCarrierId == shipId;

                var followItems = new TrulyObservableCollection<ContextMenuItem>();
                followItems.Add(new ContextMenuItem(
                    label: "Ahead (" + followDistInt + " nm)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.Ahead, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.Ahead)));
                followItems.Add(new ContextMenuItem(
                    label: "Port (" + followDistInt + " nm)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.Port, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.Port)));
                followItems.Add(new ContextMenuItem(
                    label: "Stbd (" + followDistInt + " nm)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.Starboard, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.Starboard)));

                items.Add(new ContextMenuItem(
                    label: "Follow " + shipName,
                    items: followItems,
                    tooltip: "Tether this racetrack orbit to " + shipName + " (Ahead, Port, or Starboard)."));
            }

            // 4. Open Orbit drawer tab for full geometry & anchor settings
            items.Add(new ContextMenuItem(
                label: "Orbit Settings...",
                command: new DelegateCommand(_ => EwDrawerShell.OpenTab(EwDrawerTab.Orbit, ac)),
                tooltip: "Open the ORBIT drawer panel for anchor, range, size, pattern, heading, and options."));

            // 5. Cancel Racetrack Now (when armed or active)
            if (cfg.EnabledAtLastWaypoint || cfg.IsGroupActiveInRacetrack)
            {
                items.Add(new ContextMenuItem(
                    label: "Cancel Racetrack Now",
                    command: new DelegateCommand(_ => EwRacetrackManager.CancelRacetrackNow(ac, clearArmedFlag: true))));
            }

            __result.Add(new ContextMenuItem(
                label: "Racetrack Orbit",
                items: items,
                tooltip: "Quick orders for automated EW / patrol racetrack orbits."));
        }

        [HarmonyPatch]
        private static class UnitSelectedMouseActionPatch
        {
            private static System.Reflection.MethodBase TargetMethod()
            {
                Type t = AccessTools.TypeByName("SeapowerUI.ViewModels.UnitSelectedState");
                return t != null ? AccessTools.Method(t, "MouseAction") : null;
            }

            [HarmonyPrefix]
            private static bool Prefix(
                RoutedEventArgs args,
                GeoPosition mousePosition,
                ref bool handled,
                ref HitTestResultBehavior __result)
            {
                return HandleAimPointMouseAction(args, mousePosition, ref handled, ref __result);
            }
        }

        [HarmonyPatch]
        private static class DefaultInteractionMouseActionPatch
        {
            private static System.Reflection.MethodBase TargetMethod()
            {
                Type t = AccessTools.TypeByName("SeapowerUI.ViewModels.DefaultInteractionState");
                return t != null ? AccessTools.Method(t, "MouseAction") : null;
            }

            [HarmonyPrefix]
            private static bool Prefix(
                RoutedEventArgs args,
                GeoPosition mousePosition,
                ref bool handled,
                ref HitTestResultBehavior __result)
            {
                return HandleAimPointMouseAction(args, mousePosition, ref handled, ref __result);
            }
        }

        private static bool HandleAimPointMouseAction(
            RoutedEventArgs args,
            GeoPosition mousePosition,
            ref bool handled,
            ref HitTestResultBehavior result)
        {
            if (!EwRacetrackManager.IsAwaitingMapClick)
                return true;

            if (args is MouseButtonEventArgs mbea)
            {
                if (mbea.LeftButton == MouseButtonState.Pressed)
                {
                    EwRacetrackManager.CompleteMapClickSelection(mousePosition);
                    handled = true;
                    result = HitTestResultBehavior.Stop;
                    return false;
                }
                if (mbea.RightButton == MouseButtonState.Pressed)
                {
                    EwRacetrackManager.CancelMapClickSelection();
                    handled = true;
                    result = HitTestResultBehavior.Stop;
                    return false;
                }
            }

            return true;
        }

        private static ReadOnlyReactiveProperty<bool> MakeBoolProp(bool val)
        {
            return new ReactiveProperty<bool>(val).ToReadOnlyReactiveProperty();
        }

        internal static void CollectFriendlyCarrierAnchors(List<ObjectBase> into, int maxCount = 6)
        {
            into.Clear();
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null || maxCount <= 0)
                return;

            // Pass 1: prefer carriers (CV/CVN/CVS/CVL)
            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase obj = all[i];
                if (obj == null || obj.IsDestroyed || obj._taskforce != Globals._playerTaskforce)
                    continue;
                if (!(obj is Vessel))
                    continue;

                if (obj.HasRole(ObjectBaseParameters.UnitRoles.Carrier) || obj.HasRole(ObjectBaseParameters.UnitRoles.CVS) || obj.HasRole(ObjectBaseParameters.UnitRoles.CVL))
                {
                    into.Add(obj);
                    if (into.Count >= maxCount)
                        return;
                }
            }

            // Pass 2: remaining friendly formation leaders
            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase obj = all[i];
                if (obj == null || obj.IsDestroyed || obj._taskforce != Globals._playerTaskforce)
                    continue;
                if (!(obj is Vessel) || !obj.IsFormationLeader)
                    continue;
                if (obj.HasRole(ObjectBaseParameters.UnitRoles.Carrier) || obj.HasRole(ObjectBaseParameters.UnitRoles.CVS) || obj.HasRole(ObjectBaseParameters.UnitRoles.CVL))
                    continue;

                into.Add(obj);
                if (into.Count >= maxCount)
                    return;
            }
        }
    }
}
