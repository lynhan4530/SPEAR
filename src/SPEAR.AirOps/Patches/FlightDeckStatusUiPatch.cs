#nullable disable
using System;
using System.Text;
using DynamicEwMod.UI;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.AirOps.Patches
{
    /// <summary>
    /// Injects a single compact native NoesisGUI takeoff/landing condition row
    /// inside Sea Power's FlightDeckContentView (using EwTheme brushes).
    /// Idempotent across repeated opens and disposed safely on scene unload/shutdown.
    /// </summary>
    [HarmonyPatch]
    internal static class FlightDeckStatusUiPatch
    {
        private const string RowName = "SpearAirOps_DeckStatusRow";
        private const string DeckBadgeName = "SpearAirOps_DeckBadge";
        private const string CaseBadgeName = "SpearAirOps_CaseBadge";
        private const string MetricsName = "SpearAirOps_Metrics";
        private const string StatusPillName = "SpearAirOps_StatusPill";
        private const string StatusTextName = "SpearAirOps_StatusText";
        private const string WindBtnName = "SpearAirOps_WindBtn";
        private const float RefreshIntervalSec = 0.25f;

        private static FlightDeckContentView _view;
        private static FlightDeckViewModel _viewModel;
        private static Border _rowBorder;
        private static TextBlock _deckBadgeText;
        private static TextBlock _caseBadgeText;
        private static TextBlock _metricsText;
        private static Border _statusPill;
        private static TextBlock _statusText;
        private static Button _windButton;
        private static SolidColorBrush _amberBg;
        private static SolidColorBrush _amberFg;

        private static string _lastSignature = string.Empty;
        private static string _lastTooltipSig = string.Empty;
        private static float _nextRefreshTime;
        private static readonly StringBuilder _sb = new StringBuilder(256);

        internal static void Reset()
        {
            _view = null;
            _viewModel = null;
            _rowBorder = null;
            _deckBadgeText = null;
            _caseBadgeText = null;
            _metricsText = null;
            _statusPill = null;
            _statusText = null;
            _windButton = null;
            _amberBg = null;
            _amberFg = null;
            _lastSignature = string.Empty;
            _lastTooltipSig = string.Empty;
            _nextRefreshTime = 0f;
        }

        [HarmonyPatch(typeof(FlightDeckContentView), "InitializeComponent")]
        [HarmonyPostfix]
        private static void InitializeComponentPostfix(FlightDeckContentView __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            _view = __instance;
            _nextRefreshTime = 0f;
            _lastSignature = string.Empty;
            TryEnsureInjected(__instance);
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_FlightDeckVisible")]
        [HarmonyPostfix]
        private static void SetFlightDeckVisiblePostfix(FlightDeckViewModel __instance, bool value)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            _viewModel = __instance;
            if (value)
            {
                _nextRefreshTime = 0f;
                _lastSignature = string.Empty;
                if (_view != null && !_view.IsDisposed)
                    TryEnsureInjected(_view);
                RefreshNow(force: true);
            }
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_FlightDeck")]
        [HarmonyPostfix]
        private static void SetFlightDeckPostfix(FlightDeckViewModel __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            _viewModel = __instance;
            _nextRefreshTime = 0f;
            _lastSignature = string.Empty;
            if (__instance.FlightDeckVisible)
                RefreshNow(force: true);
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_SelectedAircraftType")]
        [HarmonyPostfix]
        private static void SetSelectedAircraftTypePostfix(FlightDeckViewModel __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || !__instance.FlightDeckVisible)
                return;

            _viewModel = __instance;
            RefreshNow(force: true);
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_SelectedLoadout")]
        [HarmonyPostfix]
        private static void SetSelectedLoadoutPostfix(FlightDeckViewModel __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null || !__instance.FlightDeckVisible)
                return;

            _viewModel = __instance;
            RefreshNow(force: true);
        }

        /// <summary>
        /// Throttled refresh ticked from FlightDeck.OnUpdate (unscaled time so it updates while paused).
        /// </summary>
        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.OnUpdate))]
        [HarmonyPostfix]
        private static void FlightDeckUiTickPostfix(FlightDeck __instance)
        {
            if (!AirOpsPlugin.IsActive || _viewModel == null || !_viewModel.FlightDeckVisible)
                return;
            if (__instance == null || __instance != _viewModel.FlightDeck)
                return;

            float nowUnscaled = Time.unscaledTime;
            if (nowUnscaled < _nextRefreshTime)
                return;

            _nextRefreshTime = nowUnscaled + RefreshIntervalSec;
            RefreshNow(force: false);
        }

        private static void TryEnsureInjected(FlightDeckContentView view)
        {
            try
            {
                if (view == null || view.IsDisposed)
                    return;

                if (_rowBorder != null && !_rowBorder.IsDisposed && _rowBorder.Parent != null)
                    return;

                FrameworkElement root = view.Content as FrameworkElement;
                if (root == null)
                    return;

                Border existing = FindBorderByName(root, RowName);
                if (existing != null)
                {
                    RebindFromExisting(existing);
                    return;
                }

                // Unwrap a single outer Border if present.
                if (root is Border outerBorder && outerBorder.Child is FrameworkElement inner)
                    root = inner;

                Border bar = BuildBarElement();

                if (root is Noesis.Grid grid)
                {
                    if (grid.RowDefinitions.Count == 0)
                    {
                        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1f, GridUnitType.Star) });
                    }
                    else
                    {
                        grid.RowDefinitions.Insert(0, new RowDefinition { Height = GridLength.Auto });
                    }

                    for (int i = 0; i < grid.Children.Count; i++)
                    {
                        UIElement child = grid.Children[i];
                        if (child != null)
                        {
                            int curRow = Noesis.Grid.GetRow(child);
                            Noesis.Grid.SetRow(child, curRow + 1);
                        }
                    }

                    Noesis.Grid.SetRow(bar, 0);
                    Noesis.Grid.SetColumn(bar, 0);
                    int colSpan = grid.ColumnDefinitions.Count > 0 ? grid.ColumnDefinitions.Count : 1;
                    Noesis.Grid.SetColumnSpan(bar, colSpan);
                    grid.Children.Insert(0, bar);
                    _rowBorder = bar;
                }
                else if (root is StackPanel stack)
                {
                    stack.Children.Insert(0, bar);
                    _rowBorder = bar;
                }
                else if (root is DockPanel dock)
                {
                    DockPanel.SetDock(bar, Dock.Top);
                    dock.Children.Insert(0, bar);
                    _rowBorder = bar;
                }
            }
            catch (Exception ex)
            {
                AirOpsPlugin.Log?.LogWarning("[AirOps] FlightDeck status bar injection skipped: " + ex.Message);
            }
        }

        private static Border BuildBarElement()
        {
            EwTheme.EnsureInitialized();
            if (_amberBg == null || _amberBg.IsDisposed)
                _amberBg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0x5C, 0x44, 0x16));
            if (_amberFg == null || _amberFg.IsDisposed)
                _amberFg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0xF5, 0xC4, 0x51));

            var bar = new Border
            {
                Name = RowName,
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 0, 0, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _deckBadgeText = MakeLabel("CATOBAR", 11f, EwTheme.SandActive, FontWeights.SemiBold);
            _deckBadgeText.Name = DeckBadgeName;
            _deckBadgeText.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(_deckBadgeText);

            _caseBadgeText = MakeLabel("CASE I", 10.5f, EwTheme.CyanFg, FontWeights.SemiBold);
            _caseBadgeText.Name = CaseBadgeName;
            _caseBadgeText.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(_caseBadgeText);

            _metricsText = MakeLabel("WOD -- kt", 10.5f, EwTheme.TextLight, FontWeights.Normal);
            _metricsText.Name = MetricsName;
            _metricsText.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(_metricsText);

            _statusPill = new Border
            {
                Name = StatusPillName,
                Background = EwTheme.GreenBg,
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusText = MakeLabel("T/O OK · LND OK", 10f, EwTheme.GreenFg, FontWeights.SemiBold);
            _statusText.Name = StatusTextName;
            _statusPill.Child = _statusText;
            row.Children.Add(_statusPill);

            _windButton = new Button
            {
                Name = WindBtnName,
                Content = "↻ Wind",
                FontSize = 10.5f,
                Padding = new Thickness(6, 1, 6, 1),
                Background = EwTheme.BtnInactive,
                Foreground = EwTheme.TextLight,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Turn carrier into optimal launch/recovery wind heading"
            };
            _windButton.Click += OnWindButtonClick;
            row.Children.Add(_windButton);

            bar.Child = row;
            return bar;
        }

        private static TextBlock MakeLabel(string text, float size, Brush fg, FontWeight weight)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Foreground = fg,
                FontWeight = weight,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static void OnWindButtonClick(object sender, RoutedEventArgs e)
        {
            try
            {
                FlightDeck deck = _viewModel?.FlightDeck;
                if (deck?._baseObject is Vessel vessel && vessel.AcceptsOrdersFromPlayer)
                {
                    DeckWindTurnPatch.CommandExplicitTurnIntoWind(vessel);
                    _lastSignature = string.Empty;
                    RefreshNow(force: true);
                }
            }
            catch (Exception ex)
            {
                AirOpsPlugin.Log?.LogWarning("[AirOps] Turn-into-wind button error: " + ex.Message);
            }
        }

        private static void RefreshNow(bool force)
        {
            try
            {
                if (_rowBorder == null || _rowBorder.IsDisposed || _deckBadgeText == null || _caseBadgeText == null ||
                    _metricsText == null || _statusPill == null || _statusText == null || _windButton == null)
                    return;

                bool show = AirOpsPlugin.EnableFlightDeckStatusBar && _viewModel != null && _viewModel.FlightDeckVisible && _viewModel.FlightDeck != null;
                Visibility vis = show ? Visibility.Visible : Visibility.Collapsed;
                if (_rowBorder.Visibility != vis)
                    _rowBorder.Visibility = vis;
                if (!show)
                    return;

                FlightDeck deck = _viewModel.FlightDeck;
                AirOpsDeckGateSnapshot snap = AirOpsDeckGateService.Evaluate(deck);
                AirOpsDeckRuntimeState.TryGet(deck._baseObject, out DeckRuntimeEntry entry);
                AirOpsDeckGateService.ReadEnvironment(out int seaState, out float windOriginDeg, out float windSpeedKt, out _);

                string deckLabel = FormatDeckKind(snap.DeckKind);
                string caseLabel = FormatCase(snap.RecoveryCase);
                string rastLabel = entry != null && entry.RastSystem != AirOpsRastSystemKind.None ? " " + FormatRast(entry.RastSystem) : string.Empty;

                _sb.Clear();
                if (snap.DeckKind == AirOpsDeckKind.LandAirbase)
                {
                    _sb.Append("LAND · WIND ");
                    _sb.Append(windSpeedKt.ToString("0.0"));
                    _sb.Append(" kt");
                }
                else
                {
                    _sb.Append("WOD ");
                    _sb.Append(snap.BowWodKt.ToString("0.0"));
                    _sb.Append(" kt · XW ");
                    _sb.Append(Math.Abs(snap.BowCrosswindKt).ToString("0.0"));
                    _sb.Append(snap.BowCrosswindKt >= 0f ? "R" : "L");
                    _sb.Append(" · SS ");
                    _sb.Append(seaState);
                    _sb.Append('/');
                    _sb.Append(snap.EffectiveMaxSeaState);
                    _sb.Append(rastLabel);
                    if (Math.Abs(snap.SustainedListDeg) > 1.0f)
                    {
                        _sb.Append(" · LIST ");
                        _sb.Append(Math.Abs(snap.SustainedListDeg).ToString("0.0"));
                        _sb.Append('°');
                    }
                }
                string metrics = _sb.ToString();

                bool isPlayerVessel = deck._baseObject is Vessel && deck._baseObject.AcceptsOrdersFromPlayer && snap.DeckKind != AirOpsDeckKind.LandAirbase;
                string statusStr;
                Brush pillBg;
                Brush pillFg;

                if (snap.HasBlockingFire)
                {
                    statusStr = "LOCKED (FIRE)";
                    pillBg = EwTheme.RedBg;
                    pillFg = EwTheme.RedFg;
                }
                else if ((snap.ClosureFlags & AirOpsDeckClosureFlags.SustainedList) != 0)
                {
                    statusStr = "LOCKED (LIST)";
                    pillBg = EwTheme.RedBg;
                    pillFg = EwTheme.RedFg;
                }
                else if ((snap.ClosureFlags & AirOpsDeckClosureFlags.SeaStateRed) != 0)
                {
                    statusStr = "LOCKED (SEA)";
                    pillBg = EwTheme.RedBg;
                    pillFg = EwTheme.RedFg;
                }
                else if (!snap.IsOpen)
                {
                    statusStr = "CLOSED";
                    pillBg = EwTheme.RedBg;
                    pillFg = EwTheme.RedFg;
                }
                else if (snap.SeaStateTier == AirOpsSeaStateTier.Amber)
                {
                    statusStr = snap.IsLiveLaunchWodGreen ? "AMBER (SWELL)" : "AMBER · HOLD (WOD)";
                    pillBg = _amberBg;
                    pillFg = _amberFg;
                }
                else if (!snap.IsLiveLaunchWodGreen || !snap.IsLiveRecoveryWodGreen)
                {
                    statusStr = DeckGateEnforcementPatch.FormatClosureShort(snap.ClosureFlags);
                    statusStr = $"HOLD ({statusStr})";
                    pillBg = _amberBg;
                    pillFg = _amberFg;
                }
                else
                {
                    statusStr = "T/O OK · LND OK";
                    pillBg = EwTheme.GreenBg;
                    pillFg = EwTheme.GreenFg;
                }

                string sig = deckLabel + "|" + caseLabel + "|" + metrics + "|" + statusStr + "|" + (isPlayerVessel ? "1" : "0");
                if (force || !string.Equals(sig, _lastSignature, StringComparison.Ordinal))
                {
                    _lastSignature = sig;
                    _deckBadgeText.Text = deckLabel;
                    _caseBadgeText.Text = caseLabel;
                    _metricsText.Text = metrics;
                    _statusText.Text = statusStr;
                    _statusPill.Background = pillBg;
                    _statusText.Foreground = pillFg;
                    _windButton.Visibility = isPlayerVessel ? Visibility.Visible : Visibility.Collapsed;
                }

                // Update tooltip only when selected aircraft/loadout or key metrics change.
                VehicleTypeOnBoard selAc = _viewModel.SelectedAircraftType;
                Loadout selLd = _viewModel.SelectedLoadout;
                string tipSig = sig + "|" + (selAc?._fileName ?? "") + "|" + (selLd?.Name ?? "") + "|" + windOriginDeg.ToString("0");
                if (force || !string.Equals(tipSig, _lastTooltipSig, StringComparison.Ordinal))
                {
                    _lastTooltipSig = tipSig;
                    _rowBorder.ToolTip = BuildTooltip(deck, in snap, entry, windOriginDeg, windSpeedKt, selAc, selLd);
                }
            }
            catch
            {
                // Ignore transient disposed Noesis references during scene teardown.
            }
        }

        private static string BuildTooltip(
            FlightDeck deck,
            in AirOpsDeckGateSnapshot snap,
            DeckRuntimeEntry entry,
            float windOriginDeg,
            float windSpeedKt,
            VehicleTypeOnBoard selAc,
            Loadout selLd)
        {
            _sb.Clear();
            _sb.Append("Deck: ").Append(FormatDeckKind(snap.DeckKind))
               .Append("  |  ").Append(FormatCase(snap.RecoveryCase))
               .Append("  |  Sea Tier: ").Append(snap.SeaStateTier).Append('\n');
            _sb.Append("Wind From: ").Append(windOriginDeg.ToString("000")).Append("° @ ")
               .Append(windSpeedKt.ToString("0.0")).Append(" kt\n");

            if (snap.DeckKind != AirOpsDeckKind.LandAirbase)
            {
                _sb.Append("Bow WOD: ").Append(snap.BowWodKt.ToString("0.0")).Append(" kt  |  XWind: ")
                   .Append(Math.Abs(snap.BowCrosswindKt).ToString("0.0")).Append(snap.BowCrosswindKt >= 0f ? "R" : "L").Append('\n');
                _sb.Append("Recovery Axial WOD: ").Append(snap.AxialRecoveryWodKt.ToString("0.0")).Append(" kt  |  XWind: ")
                   .Append(Math.Abs(snap.AxialRecoveryCrosswindKt).ToString("0.0")).Append(snap.AxialRecoveryCrosswindKt >= 0f ? "R" : "L").Append('\n');

                if (entry != null && entry.RastSystem != AirOpsRastSystemKind.None)
                    _sb.Append("Recovery Assist: ").Append(FormatRast(entry.RastSystem)).Append(" (max SS ").Append(entry.RastCatalogMaxSs).Append(")\n");
                if (snap.SeaStateTier == AirOpsSeaStateTier.Amber)
                    _sb.Append("Amber Seas: tight into-swell XWind, ").Append(snap.CadenceMultiplier.ToString("0.0")).Append("x lull spacing, no heavy FW\n");
                if (entry != null && entry.PlayerManualOverride)
                    _sb.Append("Helm: Player manual override (click ↻ Wind to re-align)\n");
                else if (entry != null && entry.WindTurnActive)
                    _sb.Append("Helm: Auto-turning into wind → ").Append(entry.LastCommandedWindHeadingDeg.ToString("000"))
                       .Append("° @ ").Append(entry.LastCommandedWindSpeedKt.ToString("0.0")).Append(" kt\n");
            }

            if (selAc != null && selLd != null)
            {
                bool ok = AirOpsDeckGateService.EvaluateLoadoutLaunch(
                    deck, selAc, selLd, out AirOpsDeckClosureFlags ldFlags, out float reqWod, out AirOpsLoadoutWeightTier tier);
                _sb.Append("Selected: ").Append(selAc.DisplayName).Append(" / ").Append(selLd.Name)
                   .Append(" (").Append(tier).Append(", req WOD ").Append(reqWod.ToString("0")).Append(" kt) → ")
                   .Append(ok ? "CLEARED" : DeckGateEnforcementPatch.FormatClosureShort(ldFlags));
            }

            return _sb.ToString();
        }

        private static void RebindFromExisting(Border existing)
        {
            EwTheme.EnsureInitialized();
            if (_amberBg == null || _amberBg.IsDisposed)
                _amberBg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0x5C, 0x44, 0x16));
            if (_amberFg == null || _amberFg.IsDisposed)
                _amberFg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0xF5, 0xC4, 0x51));

            _rowBorder = existing;
            _deckBadgeText = FindElementByName<TextBlock>(existing, DeckBadgeName);
            _caseBadgeText = FindElementByName<TextBlock>(existing, CaseBadgeName);
            _metricsText = FindElementByName<TextBlock>(existing, MetricsName);
            _statusPill = FindElementByName<Border>(existing, StatusPillName);
            _statusText = FindElementByName<TextBlock>(existing, StatusTextName);
            _windButton = FindElementByName<Button>(existing, WindBtnName);
            if (_windButton != null)
            {
                _windButton.Click -= OnWindButtonClick;
                _windButton.Click += OnWindButtonClick;
            }
            _lastSignature = string.Empty;
            _lastTooltipSig = string.Empty;
        }

        private static T FindElementByName<T>(DependencyObject node, string targetName) where T : FrameworkElement
        {
            if (node == null)
                return null;
            if (node is T fe && fe.Name == targetName)
                return fe;

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(node, i);
                T found = FindElementByName<T>(child, targetName);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static Border FindBorderByName(DependencyObject node, string targetName)
        {
            if (node == null)
                return null;
            if (node is Border b && b.Name == targetName)
                return b;

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(node, i);
                Border found = FindBorderByName(child, targetName);
                if (found != null)
                    return found;
            }
            return null;
        }

        private static string FormatDeckKind(AirOpsDeckKind kind) => kind switch
        {
            AirOpsDeckKind.Catobar => "CATOBAR",
            AirOpsDeckKind.Stobar => "STOBAR",
            AirOpsDeckKind.Stovl => "STOVL",
            AirOpsDeckKind.HeloOnly => "HELO",
            AirOpsDeckKind.LandAirbase => "AIRBASE",
            _ => "DECK"
        };

        private static string FormatCase(AirOpsRecoveryCase c) => c switch
        {
            AirOpsRecoveryCase.CaseI => "CASE I",
            AirOpsRecoveryCase.CaseII => "CASE II",
            AirOpsRecoveryCase.CaseIII => "CASE III",
            _ => "CASE I"
        };

        private static string FormatRast(AirOpsRastSystemKind r) => r switch
        {
            AirOpsRastSystemKind.Rast => "RAST",
            AirOpsRastSystemKind.Beartrap => "BEARTRAP",
            AirOpsRastSystemKind.Asist => "ASIST",
            AirOpsRastSystemKind.HarpoonGrid => "GRID",
            _ => string.Empty
        };
    }
}
