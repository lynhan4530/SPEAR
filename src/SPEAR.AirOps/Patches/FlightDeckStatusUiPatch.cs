#nullable disable
using System;
using System.Collections.Generic;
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
    /// inside Sea Power's FlightDeckContentView (hosted by UnitStatusViewModel.FlightDeckTab).
    /// Tracks each view instance independently, derives visibility from UnitStatus,
    /// and disposes safely on scene unload/shutdown.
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

        private sealed class ViewBarState
        {
            public FlightDeckContentView View;
            public Border RowBorder;
            public TextBlock DeckBadgeText;
            public TextBlock CaseBadgeText;
            public TextBlock MetricsText;
            public Border StatusPill;
            public TextBlock StatusText;
            public Button WindButton;
            public string RootType = string.Empty;
            public string ParentType = string.Empty;
            public int RowDefCount;
            public int ChildCount;
            public string LastSignature = string.Empty;
            public string LastTooltipSig = string.Empty;
            public bool LoggedLayout;
        }

        private static readonly List<ViewBarState> _views = new List<ViewBarState>();
        private static FlightDeckViewModel _legacyViewModel;
        private static SolidColorBrush _amberBg;
        private static SolidColorBrush _amberFg;

        private static int _initCallCount;
        private static int _injectSuccessCount;
        private static string _lastInjectError = string.Empty;
        private static float _nextRefreshTime;
        private static readonly StringBuilder _sb = new StringBuilder(256);

        internal static void Reset()
        {
            for (int i = 0; i < _views.Count; i++)
            {
                ViewBarState s = _views[i];
                if (s?.View != null && !s.View.IsDisposed)
                {
                    s.View.Loaded -= OnViewLoaded;
                    s.View.Unloaded -= OnViewUnloaded;
                    s.View.DataContextChanged -= OnViewDataContextChanged;
                }
                if (s?.WindButton != null && !s.WindButton.IsDisposed)
                    s.WindButton.Click -= OnWindButtonClick;
            }
            _views.Clear();
            _legacyViewModel = null;
            _amberBg = null;
            _amberFg = null;
            _initCallCount = 0;
            _injectSuccessCount = 0;
            _lastInjectError = string.Empty;
            _nextRefreshTime = 0f;
        }

        [HarmonyPatch(typeof(FlightDeckContentView), "InitializeComponent")]
        [HarmonyPostfix]
        private static void InitializeComponentPostfix(FlightDeckContentView __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            _initCallCount++;
            __instance.Loaded -= OnViewLoaded;
            __instance.Loaded += OnViewLoaded;
            __instance.Unloaded -= OnViewUnloaded;
            __instance.Unloaded += OnViewUnloaded;
            __instance.DataContextChanged -= OnViewDataContextChanged;
            __instance.DataContextChanged += OnViewDataContextChanged;

            _nextRefreshTime = 0f;
            TryEnsureInjected(__instance);
            RefreshNow(force: true);
        }

        private static void OnViewLoaded(object sender, RoutedEventArgs e)
        {
            if (!AirOpsPlugin.IsActive || !(sender is FlightDeckContentView view) || view.IsDisposed)
                return;

            _nextRefreshTime = 0f;
            TryEnsureInjected(view);
            RefreshNow(force: true);
        }

        private static void OnViewUnloaded(object sender, RoutedEventArgs e)
        {
            if (!(sender is FlightDeckContentView view))
                return;

            for (int i = _views.Count - 1; i >= 0; i--)
            {
                ViewBarState s = _views[i];
                if (s == null || s.View == null || s.View.IsDisposed || ReferenceEquals(s.View, view))
                {
                    if (s?.WindButton != null && !s.WindButton.IsDisposed)
                        s.WindButton.Click -= OnWindButtonClick;
                    _views.RemoveAt(i);
                }
            }
        }

        private static void OnViewDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (!AirOpsPlugin.IsActive || !(sender is FlightDeckContentView view) || view.IsDisposed)
                return;

            _nextRefreshTime = 0f;
            TryEnsureInjected(view);
            RefreshNow(force: true);
        }

        [HarmonyPatch(typeof(MainGameViewModel), "set_UnitStatusVisible")]
        [HarmonyPostfix]
        private static void SetUnitStatusVisiblePostfix(bool value)
        {
            if (!AirOpsPlugin.IsActive)
                return;

            if (value)
            {
                _nextRefreshTime = 0f;
                EnsureAllViewsInjected();
                RefreshNow(force: true);
            }
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "OnTabSelected")]
        [HarmonyPostfix]
        private static void UnitStatusOnTabSelectedPostfix(UnitStatusTabViewModel tab)
        {
            if (!AirOpsPlugin.IsActive || tab == null || tab.Kind != UnitStatusTab.FlightDeck)
                return;

            _nextRefreshTime = 0f;
            EnsureAllViewsInjected();
            RefreshNow(force: true);
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "RepointFlightDeck")]
        [HarmonyPostfix]
        private static void UnitStatusRepointFlightDeckPostfix()
        {
            if (!AirOpsPlugin.IsActive)
                return;

            _nextRefreshTime = 0f;
            EnsureAllViewsInjected();
            RefreshNow(force: true);
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_FlightDeckVisible")]
        [HarmonyPostfix]
        private static void SetFlightDeckVisiblePostfix(FlightDeckViewModel __instance, bool value)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            _legacyViewModel = __instance;
            if (value)
            {
                _nextRefreshTime = 0f;
                EnsureAllViewsInjected();
                RefreshNow(force: true);
            }
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_FlightDeck")]
        [HarmonyPostfix]
        private static void SetFlightDeckPostfix(FlightDeckViewModel __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            _legacyViewModel = __instance;
            if (ResolveActiveViewModel() == __instance)
            {
                _nextRefreshTime = 0f;
                RefreshNow(force: true);
            }
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_SelectedAircraftType")]
        [HarmonyPostfix]
        private static void SetSelectedAircraftTypePostfix(FlightDeckViewModel __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            if (ResolveActiveViewModel() == __instance)
                RefreshNow(force: true);
        }

        [HarmonyPatch(typeof(FlightDeckViewModel), "set_SelectedLoadout")]
        [HarmonyPostfix]
        private static void SetSelectedLoadoutPostfix(FlightDeckViewModel __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            if (ResolveActiveViewModel() == __instance)
                RefreshNow(force: true);
        }

        /// <summary>
        /// Throttled refresh ticked from FlightDeck.OnUpdate (unscaled time so it updates while paused).
        /// </summary>
        [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.OnUpdate))]
        [HarmonyPostfix]
        private static void FlightDeckUiTickPostfix(FlightDeck __instance)
        {
            if (!AirOpsPlugin.IsActive || __instance == null)
                return;

            FlightDeckViewModel activeVm = ResolveActiveViewModel();
            if (activeVm == null || __instance != activeVm.FlightDeck)
                return;

            float nowUnscaled = Time.unscaledTime;
            if (nowUnscaled < _nextRefreshTime)
                return;

            _nextRefreshTime = nowUnscaled + RefreshIntervalSec;
            RefreshNow(force: false);
        }

        private static FlightDeckViewModel ResolveActiveViewModel()
        {
            MainGameViewModel mgvm = Globals._mainGameViewModel;
            if (mgvm != null && mgvm.UnitStatusVisible && mgvm.UnitStatus != null)
            {
                UnitStatusTabViewModel fdTab = mgvm.UnitStatus.FlightDeckTab;
                if (fdTab != null && fdTab.IsSelected && fdTab.Content is FlightDeckViewModel unitStatusFd)
                    return unitStatusFd;
            }

            if (_legacyViewModel != null && _legacyViewModel.FlightDeckVisible)
                return _legacyViewModel;

            return null;
        }

        private static void EnsureAllViewsInjected()
        {
            for (int i = _views.Count - 1; i >= 0; i--)
            {
                ViewBarState s = _views[i];
                if (s?.View == null || s.View.IsDisposed)
                {
                    _views.RemoveAt(i);
                    continue;
                }
                if (s.RowBorder == null || s.RowBorder.IsDisposed || s.RowBorder.Parent == null)
                    TryEnsureInjected(s.View);
            }
        }

        private static ViewBarState FindOrCreateViewState(FlightDeckContentView view)
        {
            for (int i = _views.Count - 1; i >= 0; i--)
            {
                ViewBarState s = _views[i];
                if (s?.View == null || s.View.IsDisposed)
                {
                    _views.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(s.View, view))
                    return s;
            }

            var created = new ViewBarState { View = view };
            _views.Add(created);
            return created;
        }

        private static void TryEnsureInjected(FlightDeckContentView view)
        {
            try
            {
                if (view == null || view.IsDisposed)
                    return;

                ViewBarState state = FindOrCreateViewState(view);
                if (state.RowBorder != null && !state.RowBorder.IsDisposed && state.RowBorder.Parent != null)
                    return;

                FrameworkElement root = view.Content as FrameworkElement;
                if (root == null)
                    return;

                Border existing = FindBorderByName(root, RowName);
                if (existing != null)
                {
                    RebindFromExisting(state, existing);
                    return;
                }

                // Unwrap outer single-child wrappers (Border / ScrollViewer / ContentControl).
                FrameworkElement host = root;
                int unwrap = 0;
                while (unwrap < 4)
                {
                    if (host is Border outerBorder && outerBorder.Child is FrameworkElement bInner)
                    {
                        host = bInner;
                        unwrap++;
                        continue;
                    }
                    if (host is ScrollViewer sv && sv.Content is FrameworkElement svInner)
                    {
                        host = svInner;
                        unwrap++;
                        continue;
                    }
                    break;
                }

                state.RootType = host.GetType().FullName ?? host.GetType().Name;
                BuildBarElement(state);
                Border bar = state.RowBorder;

                bool injected = false;
                if (host is Noesis.Grid grid)
                {
                    int rowDefsBefore = grid.RowDefinitions.Count;
                    int childrenBefore = grid.Children.Count;

                    if (rowDefsBefore == 0)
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
                    Noesis.Panel.SetZIndex(bar, 100);
                    grid.Children.Insert(0, bar);

                    state.RowDefCount = grid.RowDefinitions.Count;
                    state.ChildCount = grid.Children.Count;
                    state.ParentType = bar.Parent?.GetType().Name ?? "null";
                    injected = true;

                    if (!state.LoggedLayout)
                    {
                        state.LoggedLayout = true;
                        AirOpsPlugin.Log?.LogDebug(
                            $"[AirOps][UI] Injected status row into Grid (view=#{view.GetHashCode()}, rowDefs={rowDefsBefore}->{state.RowDefCount}, children={childrenBefore}->{state.ChildCount}, colSpan={colSpan}, loaded={view.IsLoaded}, vis={view.Visibility}).");
                    }
                }
                else if (host is StackPanel stack)
                {
                    int childrenBefore = stack.Children.Count;
                    stack.Children.Insert(0, bar);
                    state.ChildCount = stack.Children.Count;
                    state.ParentType = bar.Parent?.GetType().Name ?? "null";
                    injected = true;

                    if (!state.LoggedLayout)
                    {
                        state.LoggedLayout = true;
                        AirOpsPlugin.Log?.LogDebug(
                            $"[AirOps][UI] Injected status row into StackPanel (view=#{view.GetHashCode()}, children={childrenBefore}->{state.ChildCount}, loaded={view.IsLoaded}, vis={view.Visibility}).");
                    }
                }
                else if (host is DockPanel dock)
                {
                    int childrenBefore = dock.Children.Count;
                    DockPanel.SetDock(bar, Dock.Top);
                    dock.Children.Insert(0, bar);
                    state.ChildCount = dock.Children.Count;
                    state.ParentType = bar.Parent?.GetType().Name ?? "null";
                    injected = true;

                    if (!state.LoggedLayout)
                    {
                        state.LoggedLayout = true;
                        AirOpsPlugin.Log?.LogDebug(
                            $"[AirOps][UI] Injected status row into DockPanel (view=#{view.GetHashCode()}, children={childrenBefore}->{state.ChildCount}, loaded={view.IsLoaded}, vis={view.Visibility}).");
                    }
                }
                else
                {
                    _lastInjectError = "Unsupported root type: " + state.RootType;
                    state.RowBorder = null;
                    AirOpsPlugin.Log?.LogWarning("[AirOps][UI] FlightDeck status bar skipped; " + _lastInjectError);
                }

                if (injected)
                    _injectSuccessCount++;
            }
            catch (Exception ex)
            {
                _lastInjectError = ex.Message;
                AirOpsPlugin.Log?.LogWarning("[AirOps][UI] FlightDeck status bar injection skipped: " + ex.Message);
            }
        }

        private static void BuildBarElement(ViewBarState state)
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
                Margin = new Thickness(0, 0, 0, 4),
                MinHeight = 22f,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top
            };

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            var deckBadgeText = MakeLabel("DECK", 11f, EwTheme.SandActive, FontWeights.SemiBold);
            deckBadgeText.Name = DeckBadgeName;
            deckBadgeText.Margin = new Thickness(0, 0, 6, 0);
            row.Children.Add(deckBadgeText);

            var caseBadgeText = MakeLabel("CASE I", 10.5f, EwTheme.CyanFg, FontWeights.SemiBold);
            caseBadgeText.Name = CaseBadgeName;
            caseBadgeText.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(caseBadgeText);

            var metricsText = MakeLabel("WOD -- kt", 10.5f, EwTheme.TextLight, FontWeights.Normal);
            metricsText.Name = MetricsName;
            metricsText.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(metricsText);

            var statusPill = new Border
            {
                Name = StatusPillName,
                Background = EwTheme.GreenBg,
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusText = MakeLabel("T/O OK · LND OK", 10f, EwTheme.GreenFg, FontWeights.SemiBold);
            statusText.Name = StatusTextName;
            statusPill.Child = statusText;
            row.Children.Add(statusPill);

            var windButton = new Button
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
            windButton.Click += OnWindButtonClick;
            row.Children.Add(windButton);

            bar.Child = row;

            state.RowBorder = bar;
            state.DeckBadgeText = deckBadgeText;
            state.CaseBadgeText = caseBadgeText;
            state.MetricsText = metricsText;
            state.StatusPill = statusPill;
            state.StatusText = statusText;
            state.WindButton = windButton;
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
                FlightDeckViewModel vm = ResolveActiveViewModel();
                FlightDeck deck = vm?.FlightDeck;
                if (deck?._baseObject is Vessel vessel && vessel.AcceptsOrdersFromPlayer)
                {
                    DeckWindTurnPatch.CommandExplicitTurnIntoWind(vessel);
                    for (int i = 0; i < _views.Count; i++)
                        _views[i].LastSignature = string.Empty;
                    RefreshNow(force: true);
                }
            }
            catch (Exception ex)
            {
                AirOpsPlugin.Log?.LogWarning("[AirOps][UI] Turn-into-wind button error: " + ex.Message);
            }
        }

        private static void RefreshNow(bool force)
        {
            try
            {
                if (_views.Count == 0)
                    return;

                FlightDeckViewModel activeVm = ResolveActiveViewModel();
                bool showGlobal = AirOpsPlugin.EnableFlightDeckStatusBar && activeVm != null && activeVm.FlightDeck != null;

                for (int i = _views.Count - 1; i >= 0; i--)
                {
                    ViewBarState state = _views[i];
                    if (state?.View == null || state.View.IsDisposed || state.RowBorder == null || state.RowBorder.IsDisposed)
                    {
                        _views.RemoveAt(i);
                        continue;
                    }

                    FlightDeckViewModel vm = activeVm;
                    if (vm == null && state.View.DataContext is FlightDeckViewModel dcVm && dcVm.FlightDeck != null)
                        vm = dcVm;

                    bool show = AirOpsPlugin.EnableFlightDeckStatusBar && vm != null && vm.FlightDeck != null && (showGlobal || state.View.IsVisible);
                    Visibility vis = show ? Visibility.Visible : Visibility.Collapsed;
                    if (state.RowBorder.Visibility != vis)
                        state.RowBorder.Visibility = vis;
                    if (!show)
                        continue;

                    UpdateViewState(state, vm, force);
                }
            }
            catch
            {
                // Ignore transient disposed Noesis references during scene teardown.
            }
        }

        private static void UpdateViewState(ViewBarState state, FlightDeckViewModel vm, bool force)
        {
            if (state.DeckBadgeText == null || state.CaseBadgeText == null || state.MetricsText == null ||
                state.StatusPill == null || state.StatusText == null || state.WindButton == null)
                return;

            FlightDeck deck = vm.FlightDeck;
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
            if (force || !string.Equals(sig, state.LastSignature, StringComparison.Ordinal))
            {
                state.LastSignature = sig;
                state.DeckBadgeText.Text = deckLabel;
                state.CaseBadgeText.Text = caseLabel;
                state.MetricsText.Text = metrics;
                state.StatusText.Text = statusStr;
                state.StatusPill.Background = pillBg;
                state.StatusText.Foreground = pillFg;
                state.WindButton.Visibility = isPlayerVessel ? Visibility.Visible : Visibility.Collapsed;
            }

            VehicleTypeOnBoard selAc = vm.SelectedAircraftType;
            Loadout selLd = vm.SelectedLoadout;
            string tipSig = sig + "|" + (selAc?._fileName ?? "") + "|" + (selLd?.Name ?? "") + "|" + windOriginDeg.ToString("0");
            if (force || !string.Equals(tipSig, state.LastTooltipSig, StringComparison.Ordinal))
            {
                state.LastTooltipSig = tipSig;
                state.RowBorder.ToolTip = BuildTooltip(deck, in snap, entry, windOriginDeg, windSpeedKt, selAc, selLd);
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
                if (entry != null && entry.LastCadenceLaunchSec > 0f)
                    _sb.Append("Cadence: Launch ").Append(entry.LastCadenceLaunchSec.ToString("0.#"))
                       .Append("s · Recovery ").Append(entry.LastCadenceRecoverySec.ToString("0.#")).Append("s\n");
                AirOpsDeckConflictMatrix matrix = AirOpsDeckGateService.GetConflictMatrix(deck);
                if (matrix != null && matrix.HasAnySimultaneousRecoveryCatapult)
                    _sb.Append("Simultaneous Ops: Starboard bow cat cleared during recovery\n");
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
                   .Append(" (").Append(tier).Append(", req WOD ").Append(reqWod.ToString("0")).Append(" kt");
                if (snap.DeckKind == AirOpsDeckKind.Stovl && selAc._type == VehicleType.VTOL)
                {
                    AirOpsDeckGateService.EvaluateStovlRunGate(deck, selAc, selLd, Math.Max(0f, snap.BowWodKt), out float reqRunFt, out float maxRunFt, out _);
                    _sb.Append(", run ").Append(reqRunFt.ToString("0")).Append('/').Append(maxRunFt.ToString("0")).Append(" ft");
                }
                _sb.Append(") → ").Append(ok ? "CLEARED" : DeckGateEnforcementPatch.FormatClosureShort(ldFlags));
            }

            return _sb.ToString();
        }

        private static void RebindFromExisting(ViewBarState state, Border existing)
        {
            EwTheme.EnsureInitialized();
            if (_amberBg == null || _amberBg.IsDisposed)
                _amberBg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0x5C, 0x44, 0x16));
            if (_amberFg == null || _amberFg.IsDisposed)
                _amberFg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0xF5, 0xC4, 0x51));

            state.RowBorder = existing;
            state.DeckBadgeText = FindElementByName<TextBlock>(existing, DeckBadgeName);
            state.CaseBadgeText = FindElementByName<TextBlock>(existing, CaseBadgeName);
            state.MetricsText = FindElementByName<TextBlock>(existing, MetricsName);
            state.StatusPill = FindElementByName<Border>(existing, StatusPillName);
            state.StatusText = FindElementByName<TextBlock>(existing, StatusTextName);
            state.WindButton = FindElementByName<Button>(existing, WindBtnName);
            if (state.WindButton != null)
            {
                state.WindButton.Click -= OnWindButtonClick;
                state.WindButton.Click += OnWindButtonClick;
            }
            state.LastSignature = string.Empty;
            state.LastTooltipSig = string.Empty;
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
