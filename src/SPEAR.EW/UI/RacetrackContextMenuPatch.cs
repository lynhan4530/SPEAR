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

            // 0. Direct Commit / Start / Apply
            items.Add(new ContextMenuItem(
                label: cfg.IsGroupActiveInRacetrack ? "✓ Apply Racetrack Changes Now" : "✓ Start / Apply Racetrack Now",
                command: new DelegateCommand(_ => EwRacetrackManager.ApplyAndStartRacetrackNow(ac)),
                tooltip: "Immediately start or refresh the racetrack orbit using the current size, pattern, and anchor mode."));

            // 1. Direct Map Placement (2-Click Place & Aim, plus Standoff Orbit from Target/Point)
            items.Add(new ContextMenuItem(
                label: "Place & Aim on Map (2-Click)...",
                command: new DelegateCommand(_ => EwRacetrackManager.BeginPlaceAndAimSelection(ac)),
                isChecked: MakeBoolProp(pickMode == RacetrackMapPickMode.PlaceAndAim_Center || pickMode == RacetrackMapPickMode.PlaceAndAim_Aim),
                tooltip: "Click 1: place racetrack center on map (shows reach ring). Click 2: click direction to face (R-Click/Esc on Click 2 keeps Auto heading)."));

            items.Add(new ContextMenuItem(
                label: "Standoff Orbit from Point (" + standoffDistInt + " nm)...",
                command: new DelegateCommand(_ => EwRacetrackManager.BeginStandoffFromPointSelection(ac)),
                isChecked: MakeBoolProp(pickMode == RacetrackMapPickMode.StandoffFromPoint),
                tooltip: "Click an enemy or map point to automatically place the racetrack " + standoffDistInt + " nm back facing it."));

            var standoffDistItems = new TrulyObservableCollection<ContextMenuItem>();
            float[] standoffPresets = { 40f, 60f, 80f, 100f, 120f };
            for (int i = 0; i < standoffPresets.Length; i++)
            {
                float dNm = standoffPresets[i];
                int dInt = (int)dNm;
                standoffDistItems.Add(new ContextMenuItem(
                    label: dInt + " nm",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetStandoffRangeNm(ac, dNm)),
                    isChecked: MakeBoolProp(Math.Abs(cfg.StandoffRangeNm - dNm) < 2.5f)));
            }
            items.Add(new ContextMenuItem(
                label: "Standoff Range (" + standoffDistInt + " nm)",
                items: standoffDistItems,
                tooltip: "Distance back from clicked target/point for Standoff Orbit (live-shifts active standoff orbits)."));

            // 1. Enable at Last Waypoint
            items.Add(new ContextMenuItem(
                label: "Enable at Last Waypoint",
                command: new DelegateCommand(_ => EwRacetrackManager.SetEnabledAtLastWaypoint(ac, !cfg.EnabledAtLastWaypoint)),
                isChecked: MakeBoolProp(cfg.EnabledAtLastWaypoint),
                tooltip: "Automatically enter a staggered racetrack orbit when this flight reaches its last waypoint."));

            // 2. Anchor Mode
            var anchorItems = new TrulyObservableCollection<ContextMenuItem>();
            anchorItems.Add(new ContextMenuItem(
                label: "Fixed Map Point (Last Waypoint)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FixedMapPoint)),
                isChecked: MakeBoolProp(cfg.AnchorMode == RacetrackAnchorMode.FixedMapPoint)));
            anchorItems.Add(new ContextMenuItem(
                label: "Standoff From Point (" + standoffDistInt + " nm)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.Standoff, commitImmediately: true)),
                isChecked: MakeBoolProp(cfg.AnchorMode == RacetrackAnchorMode.Standoff)));

            var followDistItems = new TrulyObservableCollection<ContextMenuItem>();
            float[] followPresets = { 15f, 25f, 40f, 60f, 80f };
            for (int i = 0; i < followPresets.Length; i++)
            {
                float dNm = followPresets[i];
                int dInt = (int)dNm;
                followDistItems.Add(new ContextMenuItem(
                    label: dInt + " nm",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetFollowDistanceNm(ac, dNm)),
                    isChecked: MakeBoolProp(Math.Abs(cfg.FollowDistanceNm - dNm) < 2.5f)));
            }
            anchorItems.Add(new ContextMenuItem(
                label: "Follow Distance (" + followDistInt + " nm)",
                items: followDistItems,
                tooltip: "Adjustable standoff distance ahead or on the flank of your Carrier / Flagship."));

            CollectFriendlyCarrierAnchors(_friendlyAnchorScratch);
            for (int i = 0; i < _friendlyAnchorScratch.Count; i++)
            {
                ObjectBase ship = _friendlyAnchorScratch[i];
                int shipId = ship.UniqueID;
                string shipName = ship.DisplayNameShort;
                bool isThisShip = cfg.AnchorMode == RacetrackAnchorMode.FollowCarrier && cfg.FollowCarrierId == shipId;

                anchorItems.Add(new ContextMenuItem(
                    label: "Follow " + shipName + " (Ahead " + followDistInt + " nm)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.Ahead, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.Ahead)));

                anchorItems.Add(new ContextMenuItem(
                    label: "Follow " + shipName + " (Port " + followDistInt + " nm)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.Port, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.Port)));

                anchorItems.Add(new ContextMenuItem(
                    label: "Follow " + shipName + " (Stbd " + followDistInt + " nm)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.Starboard, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.Starboard)));

                anchorItems.Add(new ContextMenuItem(
                    label: "Follow " + shipName + " (Keep Current Offset)",
                    command: new DelegateCommand(_ => EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, shipId, RacetrackFleetStation.CustomLastWaypoint, commitImmediately: true)),
                    isChecked: MakeBoolProp(isThisShip && cfg.FollowStation == RacetrackFleetStation.CustomLastWaypoint)));
            }

            items.Add(new ContextMenuItem(
                label: "Anchor Mode",
                items: anchorItems,
                tooltip: "Lock orbit to the last waypoint on the map or tether it to a friendly ship/carrier."));

            // 3. Orbit Size
            var sizeItems = new TrulyObservableCollection<ContextMenuItem>();
            sizeItems.Add(new ContextMenuItem(
                label: "Tight (12 x 4 nm)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetSizePreset(ac, RacetrackSizePreset.Tight)),
                isChecked: MakeBoolProp(cfg.Preset == RacetrackSizePreset.Tight)));
            sizeItems.Add(new ContextMenuItem(
                label: "Standard (20 x 5 nm)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetSizePreset(ac, RacetrackSizePreset.Standard)),
                isChecked: MakeBoolProp(cfg.Preset == RacetrackSizePreset.Standard)));
            sizeItems.Add(new ContextMenuItem(
                label: "Wide (35 x 8 nm)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetSizePreset(ac, RacetrackSizePreset.Wide)),
                isChecked: MakeBoolProp(cfg.Preset == RacetrackSizePreset.Wide)));

            items.Add(new ContextMenuItem(
                label: "Orbit Size",
                items: sizeItems));

            // 4. Track Pattern
            var patternItems = new TrulyObservableCollection<ContextMenuItem>();
            patternItems.Add(new ContextMenuItem(
                label: "Trail (Same Direction)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetPattern(ac, RacetrackPattern.Trail)),
                isChecked: MakeBoolProp(cfg.Pattern == RacetrackPattern.Trail)));
            patternItems.Add(new ContextMenuItem(
                label: "Counter-Rotate (Revert)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetPattern(ac, RacetrackPattern.CounterRotate)),
                isChecked: MakeBoolProp(cfg.Pattern == RacetrackPattern.CounterRotate)));

            items.Add(new ContextMenuItem(
                label: "Track Pattern",
                items: patternItems));

            // 5. Stagger Altitude
            items.Add(new ContextMenuItem(
                label: "Stagger Altitude (+/- 2,000 ft)",
                command: new DelegateCommand(_ => EwRacetrackManager.ToggleStaggerAltitude(ac)),
                isChecked: MakeBoolProp(cfg.StaggerAltitude),
                tooltip: "Vertically separate flight elements by 2,000 ft steps (auto-enabled on Counter-Rotate)."));

            if (EwRacetrackManager.IsEwAutoRacetrackEligible(ac))
            {
                items.Add(new ContextMenuItem(
                    label: "Eco Loiter (Save Fuel / Lower RAT)",
                    command: new DelegateCommand(_ => EwRacetrackManager.ToggleEcoLoiter(ac)),
                    isChecked: MakeBoolProp(cfg.EcoLoiter),
                    tooltip: "Drop to loiter speed to save fuel (reduces RAT-powered EW pod output below 355 kts)."));
            }

            // 6. Orientation
            var orientItems = new TrulyObservableCollection<ContextMenuItem>();
            orientItems.Add(new ContextMenuItem(
                label: "Auto (Threat / Course)",
                command: new DelegateCommand(_ => EwRacetrackManager.SetOrientationAuto(ac)),
                isChecked: MakeBoolProp(cfg.OrientationMode == RacetrackOrientationMode.Auto)));
            orientItems.Add(new ContextMenuItem(
                label: "Face Map Point...",
                command: new DelegateCommand(_ => EwRacetrackManager.BeginFaceMapPointSelection(ac)),
                isChecked: MakeBoolProp(cfg.OrientationMode == RacetrackOrientationMode.AimPoint)));
            orientItems.Add(new ContextMenuItem(
                label: "Rotate +15 deg",
                command: new DelegateCommand(_ => EwRacetrackManager.RotateAxisDegrees(ac, 15f))));
            orientItems.Add(new ContextMenuItem(
                label: "Rotate -15 deg",
                command: new DelegateCommand(_ => EwRacetrackManager.RotateAxisDegrees(ac, -15f))));

            items.Add(new ContextMenuItem(
                label: "Orientation",
                items: orientItems));

            // 7. Cancel Racetrack Now
            if (cfg.EnabledAtLastWaypoint || cfg.IsGroupActiveInRacetrack)
            {
                items.Add(new ContextMenuItem(
                    label: "Cancel Racetrack Now",
                    command: new DelegateCommand(_ => EwRacetrackManager.CancelRacetrackNow(ac, clearArmedFlag: true))));
            }

            __result.Add(new ContextMenuItem(
                label: "Racetrack Orbit",
                items: items,
                tooltip: "Configure automated last-waypoint EW / patrol racetrack orbit."));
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

        private static void CollectFriendlyCarrierAnchors(List<ObjectBase> into)
        {
            into.Clear();
            List<ObjectBase> all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null)
                return;

            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase obj = all[i];
                if (obj == null || obj.IsDestroyed || obj._taskforce != Globals._playerTaskforce)
                    continue;
                if (!(obj is Vessel))
                    continue;

                // Include formation leaders or carriers/major escorts (max 6 entries to keep menu crisp)
                if (obj.IsFormationLeader || obj.HasRole(ObjectBaseParameters.UnitRoles.Carrier) || obj.HasRole(ObjectBaseParameters.UnitRoles.CVS) || obj.HasRole(ObjectBaseParameters.UnitRoles.CVL))
                {
                    into.Add(obj);
                    if (into.Count >= 6)
                        break;
                }
            }
        }
    }
}
