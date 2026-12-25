#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace DynamicEwMod.UI
{
    internal interface IEwDrawerPanelView
    {
        FrameworkElement Root { get; }
        UIElement HeaderExtraTools { get; }
        void Refresh(ObjectBase unit, bool force);
        void OnHiddenOrDetached();
        void DisposeView();
    }

    /// <summary>
    /// Right-edge 4-tab slide-out drawer shell hosted in MainGameView.OverlayCanvasNew
    /// with native SeapowerUI.Window pinning, viewport width clamping, and live rail indicators.
    /// </summary>
    internal static class EwDrawerShell
    {
        private const string DrawerRootName = "SpearEw_DrawerRoot";
        private const float RailWidth = 34f;
        private const float SafetyMargin = 16f;
        private const float DrawerTopMargin = 80f;
        private const float DrawerBottomMargin = 44f;
        private const float DockedElintHeight = 460f;
        private const float RefreshIntervalSeconds = 0.25f;
        private const float AnimationDurationSeconds = 0.16f;
        private const float ResizeHandleWidth = 10f;
        private const int TabCount = 4;

        private sealed class TabSlot
        {
            internal EwDrawerTab Tab;
            internal bool Registered;
            internal string Title;
            internal string RailLabel;
            internal EwIconKind Icon;
            internal IEwDrawerPanelView View;

            internal Button RailButton;
            internal Border RailAccent;
            internal Border RailDot;
            internal Noesis.Path RailIcon;
            internal TextBlock RailText;
            internal EwTabPlacement LastPlacement;
            internal bool LastEnabled;
            internal bool LastDotVisible;
            internal int LastDotTone; // 0=none, 1=green, 2=red
            internal bool RailHovered;
            internal bool VisualInitialized;

            internal SeapowerUI.Window PinnedWindow;
            internal ContentControl PinnedExtraHost;
            internal Noesis.EventHandler OnClosedHandler;
            internal bool ClosingPinned;
        }

        private static readonly EwDrawerState _state = new EwDrawerState();
        private static readonly TabSlot[] _slots = CreateSlots();

        private static readonly List<(EwPassiveIntercepts.Contact Contact, bool Live)> _dotIntercepts =
            new List<(EwPassiveIntercepts.Contact, bool)>(32);
        private static readonly List<RadarWarningSnapshot> _dotRadarWarnings =
            new List<RadarWarningSnapshot>(16);

        private static Grid _boundOverlay;
        private static IntPtr _boundOverlayPtr;
        private static Grid _drawerRoot;
        private static Border _drawerBorder;
        private static Grid _drawerContentGrid;
        private static Noesis.Path _drawerHeaderIcon;
        private static TextBlock _drawerHeaderTitle;
        private static ContentControl _drawerExtraHost;
        private static Border _railBorder;
        private static ContentControl _drawerContentHost;

        private static EwDrawerTab? _mountedDockedTab;
        private static float _currentDrawerWidth;
        private static float _lastTargetDrawerWidth;
        private static float _refreshAccumulator;
        private static ObjectBase _lastSelectedUnit;
        private static int _lastSelectedUnitId;
        private static bool _hasSelectionSnapshot;
        private static bool _wasHidden;
        private static bool _wasInMission;
        private static float _lastViewportWidth = 1920f;
        private static float _lastViewportHeight = 1080f;

        private static bool _diagInitialized;
        private static EwDrawerTab? _diagDocked;
        private static int _diagPinnedMask;
        private static bool _diagHidden;
        private static bool _diagAttached;
        private static string _diagnosticStatus = "Not attached";

        internal static string DiagnosticStatus => _diagnosticStatus;
        internal static EwDrawerState State => _state;

        private static TabSlot[] CreateSlots()
        {
            var slots = new TabSlot[TabCount];
            for (int i = 0; i < TabCount; i++)
            {
                var tab = (EwDrawerTab)i;
                slots[i] = new TabSlot
                {
                    Tab = tab,
                    Title = DefaultTitle(tab),
                    RailLabel = DefaultRailLabel(tab),
                    Icon = DefaultIcon(tab)
                };
            }
            slots[(int)EwDrawerTab.Ew].OnClosedHandler = OnEwWindowClosed;
            slots[(int)EwDrawerTab.Profile3D].OnClosedHandler = OnProfile3DWindowClosed;
            slots[(int)EwDrawerTab.Elint].OnClosedHandler = OnElintWindowClosed;
            slots[(int)EwDrawerTab.Orbit].OnClosedHandler = OnOrbitWindowClosed;
            return slots;
        }

        internal static void RegisterView(EwDrawerTab tab, string title, string railLabel, EwIconKind icon, IEwDrawerPanelView view)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            TabSlot slot = _slots[idx];
            IEwDrawerPanelView oldView = slot.View;
            if (oldView != null && !ReferenceEquals(oldView, view))
            {
                if (_state.IsPinned(tab) || slot.PinnedWindow != null)
                    DockTab(tab, openInDrawer: false);

                if (!NoesisTeardown.InProgress)
                {
                    if (_mountedDockedTab == tab)
                    {
                        UnmountDockedContentOnly(tab);
                        _mountedDockedTab = null;
                    }
                    DetachElement(oldView.Root);
                    DetachElement(oldView.HeaderExtraTools);
                }

                try
                {
                    oldView.OnHiddenOrDetached();
                }
                catch
                {
                    // Old view cleanup must not block registering the replacement view.
                }

                try
                {
                    oldView.DisposeView();
                }
                catch
                {
                    // Dispose best-effort when replacing a view.
                }
            }

            slot.Registered = view != null;
            if (!string.IsNullOrEmpty(title))
                slot.Title = title;
            if (!string.IsNullOrEmpty(railLabel))
                slot.RailLabel = railLabel;
            slot.Icon = icon;
            slot.View = view;

            if (!NoesisTeardown.InProgress && IsAlive(slot.RailText))
                slot.RailText.Text = slot.RailLabel;
            if (!NoesisTeardown.InProgress && IsAlive(slot.RailButton))
                EwUiPrimitives.AttachTooltip(slot.RailButton, slot.Title, GetRailTooltipBody(tab, true, false));
            slot.VisualInitialized = false;

            if (!NoesisTeardown.InProgress && _state.DockedTab == tab)
            {
                MountDockedTab(tab, forceRefresh: true);
            }
            UpdateDiagnosticStatus(force: true);
        }

        internal static void Tick(float unscaledDeltaSeconds)
        {
            if (NoesisTeardown.InProgress)
                return;

            bool shouldHide = EwGuiStyles.ShouldHideGui(respectHudHidden: true, out bool leftMission);
            if (leftMission || !EwConfig.EnableMod)
            {
                if (_wasInMission && leftMission)
                {
                    ResetMission();
                }
                else
                {
                    bool wasVisible = !_wasHidden || (IsAlive(_drawerRoot) && _drawerRoot.Visibility != Visibility.Collapsed);
                    if (IsAlive(_drawerRoot) && _drawerRoot.Visibility != Visibility.Collapsed)
                        _drawerRoot.Visibility = Visibility.Collapsed;
                    if (wasVisible)
                    {
                        SetPinnedWindowsVisibility(Visibility.Collapsed);
                        if (!NoesisTeardown.InProgress)
                            NotifyOpenViewsHidden();
                    }
                }
                _wasInMission = !leftMission;
                _wasHidden = true;
                UpdateDiagnosticStatus(force: false);
                return;
            }

            _wasInMission = true;

            MainGameView mainView = MainGameView.Instance;
            Grid overlay = mainView?.OverlayCanvasNew;
            if (!IsAlive(overlay))
            {
                if (_boundOverlay != null || _drawerRoot != null)
                    ClearOverlayRefs();
                UpdateDiagnosticStatus(force: false);
                return;
            }

            EnsureAttached(overlay);
            if (!IsAlive(_drawerRoot))
            {
                UpdateDiagnosticStatus(force: false);
                return;
            }

            if (shouldHide)
            {
                if (!_wasHidden)
                {
                    _drawerRoot.Visibility = Visibility.Collapsed;
                    SetPinnedWindowsVisibility(Visibility.Collapsed);
                    NotifyOpenViewsHidden();
                    _wasHidden = true;
                }
                UpdateDiagnosticStatus(force: false);
                return;
            }

            if (_wasHidden)
            {
                _drawerRoot.Visibility = Visibility.Visible;
                SetPinnedWindowsVisibility(Visibility.Visible);
                _wasHidden = false;
                _refreshAccumulator = RefreshIntervalSeconds;
            }
            else if (_drawerRoot.Visibility != Visibility.Visible)
            {
                _drawerRoot.Visibility = Visibility.Visible;
            }

            ReadViewportSize(overlay, out float viewportWidth, out float viewportHeight);
            _lastViewportWidth = viewportWidth;
            _lastViewportHeight = viewportHeight;

            ObjectBase selectedUnit = GetSelectedUnit();
            int selectedUnitId = selectedUnit != null ? selectedUnit.UniqueID : 0;
            bool isPlayerAircraft = IsPlayerAircraft(selectedUnit);
            bool selectionChanged = !_hasSelectionSnapshot || selectedUnitId != _lastSelectedUnitId || !ReferenceEquals(selectedUnit, _lastSelectedUnit);
            if (selectionChanged || (!isPlayerAircraft && _state.DockedTab == EwDrawerTab.Orbit))
            {
                if (selectionChanged)
                {
                    _hasSelectionSnapshot = true;
                    _lastSelectedUnit = selectedUnit;
                    _lastSelectedUnitId = selectedUnitId;
                }
                _state.OnSelectionChanged(isPlayerAircraft);
                _refreshAccumulator = RefreshIntervalSeconds;
            }

            SyncDockedMount();

            float targetWidth = _state.GetTargetDrawerWidth(viewportWidth, RailWidth, SafetyMargin);
            _lastTargetDrawerWidth = targetWidth;
            float nextWidth = _state.StepAnimation(_currentDrawerWidth, targetWidth, unscaledDeltaSeconds, AnimationDurationSeconds);
            ApplyDrawerWidth(nextWidth, targetWidth);

            _refreshAccumulator += unscaledDeltaSeconds > 0f ? unscaledDeltaSeconds : 0f;
            if (_refreshAccumulator >= RefreshIntervalSeconds)
            {
                _refreshAccumulator = 0f;
                RefreshOpenViewsAndDots(selectedUnit, force: selectionChanged);
            }

            SyncRailVisuals(selectedUnit);
            UpdateDiagnosticStatus(force: false);
        }

        internal static void OpenTab(EwDrawerTab tab, ObjectBase selectUnit = null)
        {
            if (NoesisTeardown.InProgress || !EwConfig.EnableMod)
                return;

            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            ObjectBase unit = (selectUnit != null && !selectUnit.IsDestroyed) ? selectUnit : GetSelectedUnit();
            if (selectUnit != null && !selectUnit.IsDestroyed)
            {
                _hasSelectionSnapshot = true;
                _lastSelectedUnit = selectUnit;
                _lastSelectedUnitId = selectUnit.UniqueID;
            }

            bool tabEnabled = IsTabEnabled(tab, unit);
            if (_state.IsPinned(tab))
            {
                TabSlot slot = _slots[idx];
                if (IsAlive(slot.PinnedWindow))
                {
                    slot.PinnedWindow.Visibility = Visibility.Visible;
                    slot.View?.Refresh(unit, force: true);
                }
                SyncRailVisuals(unit);
                UpdateDiagnosticStatus(force: true);
                return;
            }

            if (!tabEnabled)
                return;

            _state.OpenTab(tab, tabEnabled: true);
            MountDockedTab(tab, forceRefresh: true);
            if (IsAlive(_drawerRoot))
            {
                float target = _state.GetTargetDrawerWidth(_lastViewportWidth, RailWidth, SafetyMargin);
                _lastTargetDrawerWidth = target;
                ApplyDrawerWidth(_currentDrawerWidth, target);
            }
            _refreshAccumulator = 0f;
            SyncRailVisuals(unit);
            UpdateDiagnosticStatus(force: true);
        }

        internal static void JumpToUnitEwTab(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || unit == null || unit.IsDestroyed)
                return;

            MainGameViewModel mgvm = Globals._mainGameViewModel;
            if (mgvm?.Map != null)
            {
                Vehicle veh = Globals._playerTaskforce?.PlottingTable?.VehicleForObject(unit);
                ISelectableObject selectable = (ISelectableObject)veh ?? unit;
                if (mgvm.Map.SelectedObject.Value != selectable)
                    mgvm.Map.SelectedObject.Value = selectable;
                EwUnitStateManager.UiFocusedUnit = unit;
            }

            OpenTab(EwDrawerTab.Ew, unit);
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        internal static void PinTab(EwDrawerTab tab)
        {
            if (NoesisTeardown.InProgress || !EwConfig.EnableMod)
                return;

            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            TabSlot slot = _slots[idx];
            if (_state.IsPinned(tab) || slot.View == null)
                return;

            MainGameView mainView = MainGameView.Instance;
            if (mainView == null)
                return;

            if (_state.DockedTab == tab)
                _state.PinCurrentDrawer();
            else
                return;

            UnmountDockedContentOnly(tab);
            _mountedDockedTab = null;

            float vw = _lastViewportWidth > 0f ? _lastViewportWidth : 1920f;
            float vh = _lastViewportHeight > 0f ? _lastViewportHeight : 1080f;
            if (IsAlive(_boundOverlay))
                ReadViewportSize(_boundOverlay, out vw, out vh);

            float width = _state.GetPinnedWidth(tab, vw);
            float height = _state.GetPinnedHeight(tab, vh);

            SeapowerUI.Window win = BuildPinnedWindow(slot, mainView, width, height, vw, vh);
            slot.PinnedWindow = win;
            slot.ClosingPinned = false;

            bool openedInHost = false;
            try
            {
                WindowHostCommands.OpenWindowCommand.Execute(win, mainView);
                openedInHost = true;
                slot.View.Refresh(GetSelectedUnit(), force: true);
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogWarning($"[SPEAR][EW][UI] Failed to open pinned window for {tab}: {ex.Message}");
                if (openedInHost)
                {
                    try
                    {
                        WindowHostCommands.CloseWindowCommand.Execute(win, mainView);
                    }
                    catch
                    {
                        // WindowHost may already have been torn down.
                    }
                }
                DetachViewFromPinnedWindow(slot);
                _state.DockTab(tab, openInDrawer: true);
                MountDockedTab(tab, forceRefresh: true);
            }

            SyncRailVisuals(GetSelectedUnit());
            UpdateDiagnosticStatus(force: true);
        }

        internal static void DockTab(EwDrawerTab tab, bool openInDrawer)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            TabSlot slot = _slots[idx];
            if (slot.ClosingPinned)
                return;

            slot.ClosingPinned = true;
            try
            {
                SeapowerUI.Window win = slot.PinnedWindow;
                if (win != null)
                {
                    if (!NoesisTeardown.InProgress && IsAlive(win) && !win.Maximized)
                    {
                        float actualW = win.ActualWidth;
                        float actualH = win.ActualHeight;
                        float w = IsPositiveFinite(actualW) && actualW > 1f ? actualW : win.Width;
                        float h = IsPositiveFinite(actualH) && actualH > 1f ? actualH : win.Height;
                        if (IsPositiveFinite(w) && IsPositiveFinite(h))
                            _state.SavePinnedSize(tab, w, h);
                    }

                    DetachViewFromPinnedWindow(slot);

                    if (!NoesisTeardown.InProgress && MainGameView.Instance != null)
                    {
                        try
                        {
                            WindowHostCommands.CloseWindowCommand.Execute(win, MainGameView.Instance);
                        }
                        catch
                        {
                            // WindowHost may already have been torn down during mission exit.
                        }
                    }
                }

                ObjectBase unit = GetSelectedUnit();
                bool allowOpen = openInDrawer && !NoesisTeardown.InProgress && IsTabEnabled(tab, unit);
                _state.DockTab(tab, allowOpen);

                if (allowOpen)
                {
                    MountDockedTab(tab, forceRefresh: true);
                }
                else
                {
                    if (_mountedDockedTab == tab)
                    {
                        UnmountDockedContentOnly(tab);
                        _mountedDockedTab = null;
                    }
                    slot.View?.OnHiddenOrDetached();
                }

                if (!NoesisTeardown.InProgress)
                {
                    SyncRailVisuals(unit);
                    float target = _state.GetTargetDrawerWidth(_lastViewportWidth, RailWidth, SafetyMargin);
                    _lastTargetDrawerWidth = target;
                    ApplyDrawerWidth(_currentDrawerWidth, target);
                }
            }
            finally
            {
                slot.ClosingPinned = false;
            }

            UpdateDiagnosticStatus(force: true);
        }

        internal static void ResetMission()
        {
            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                if (slot.PinnedWindow != null)
                    DockTab(slot.Tab, openInDrawer: false);
            }

            if (!NoesisTeardown.InProgress)
            {
                UnmountAllDockedContent();
                if (IsAlive(_drawerRoot) && IsAlive(_boundOverlay))
                {
                    try
                    {
                        _boundOverlay.Children.Remove(_drawerRoot);
                    }
                    catch
                    {
                        // Ignore during teardown.
                    }
                }
            }

            for (int i = 0; i < TabCount; i++)
            {
                try
                {
                    _slots[i].View?.OnHiddenOrDetached();
                }
                catch
                {
                    // View cleanup must never block mission reset.
                }
            }

            _state.ResetMission();
            _mountedDockedTab = null;
            _currentDrawerWidth = 0f;
            _lastTargetDrawerWidth = 0f;
            _refreshAccumulator = 0f;
            _lastSelectedUnit = null;
            _lastSelectedUnitId = 0;
            _hasSelectionSnapshot = false;
            _wasHidden = false;
            _wasInMission = false;
            ClearOverlayRefs();
            UpdateDiagnosticStatus(force: true);
        }

        internal static void Shutdown()
        {
            ResetMission();

            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                try
                {
                    slot.View?.DisposeView();
                }
                catch
                {
                    // Dispose best-effort during unload.
                }
                slot.View = null;
                slot.Registered = false;
            }

            UpdateDiagnosticStatus(force: true);
        }

        private static void EnsureAttached(Grid overlay)
        {
            IntPtr ptr = BaseComponent.getCPtr(overlay).Handle;
            if (ptr == IntPtr.Zero)
                return;

            if (ReferenceEquals(_boundOverlay, overlay) &&
                _boundOverlayPtr == ptr &&
                IsAlive(_drawerRoot) &&
                ReferenceEquals(_drawerRoot.Parent, overlay))
            {
                return;
            }

            // Duplicate-name defense: remove any orphaned drawer root left on this overlay.
            try
            {
                for (int i = overlay.Children.Count - 1; i >= 0; i--)
                {
                    if (overlay.Children[i] is FrameworkElement fe &&
                        string.Equals(fe.Name, DrawerRootName, StringComparison.Ordinal))
                    {
                        overlay.Children.RemoveAt(i);
                    }
                }
            }
            catch
            {
                // Keep going if collection changed unexpectedly.
            }

            ClearOverlayRefs();
            BuildVisualTree();

            if (_drawerRoot == null)
                return;

            try
            {
                Grid.SetRow(_drawerRoot, 0);
                Grid.SetColumn(_drawerRoot, 0);
                Grid.SetRowSpan(_drawerRoot, Math.Max(1, overlay.RowDefinitions.Count));
                Grid.SetColumnSpan(_drawerRoot, Math.Max(1, overlay.ColumnDefinitions.Count));
                Panel.SetZIndex(_drawerRoot, 50);
                overlay.Children.Add(_drawerRoot);
                _boundOverlay = overlay;
                _boundOverlayPtr = ptr;
                _mountedDockedTab = null;
                _currentDrawerWidth = 0f;
                _lastTargetDrawerWidth = 0f;
                _wasHidden = false;
                SyncDockedMount();
                SyncRailVisuals(GetSelectedUnit());
                UpdateDiagnosticStatus(force: true);
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogWarning($"[SPEAR][EW][UI] Failed to attach {DrawerRootName} to OverlayCanvasNew: {ex.Message}");
                ClearOverlayRefs();
            }
        }

        private static void BuildVisualTree()
        {
            EwTheme.EnsureInitialized();

            _drawerRoot = new Grid
            {
                Name = DrawerRootName,
                Background = null,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch,
                ClipToBounds = false
            };
            _drawerRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _drawerRoot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RailWidth, GridUnitType.Pixel) });

            // Column 0: Animated slide-out drawer
            _drawerBorder = new Border
            {
                Background = EwTheme.PanelBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f, 1f, 0f, 1f),
                CornerRadius = new CornerRadius(0f),
                Margin = new Thickness(0f, DrawerTopMargin, 0f, DrawerBottomMargin),
                Width = 0f,
                ClipToBounds = true,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            _drawerContentGrid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top
            };
            _drawerContentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _drawerContentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1f, GridUnitType.Star) });

            Border headerStrip = BuildDrawerHeader();
            Grid.SetRow(headerStrip, 0);
            _drawerContentGrid.Children.Add(headerStrip);

            _drawerContentHost = new ContentControl
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch
            };
            Grid.SetRow(_drawerContentHost, 1);
            _drawerContentGrid.Children.Add(_drawerContentHost);

            _drawerBorder.Child = _drawerContentGrid;
            Grid.SetColumn(_drawerBorder, 0);
            _drawerRoot.Children.Add(_drawerBorder);

            // Column 1: Vertical 4-tab right-edge rail
            var railStack = new StackPanel
            {
                Orientation = Orientation.Vertical
            };

            for (int i = 0; i < TabCount; i++)
            {
                if (i > 0)
                {
                    railStack.Children.Add(new Border
                    {
                        Height = 1f,
                        Background = EwTheme.BorderDim
                    });
                }
                railStack.Children.Add(BuildRailButton(_slots[i]));
            }

            _railBorder = new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f, 1f, 0f, 1f),
                CornerRadius = new CornerRadius(0f),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsHitTestVisible = true,
                Child = railStack
            };
            Grid.SetColumn(_railBorder, 1);
            _drawerRoot.Children.Add(_railBorder);
        }

        private static Border BuildDrawerHeader()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            _drawerHeaderIcon = EwIcons.Create(EwIconKind.Sliders, 12f, EwTheme.SandActive);
            _drawerHeaderIcon.Margin = new Thickness(0f, 0f, 6f, 0f);
            titleStack.Children.Add(_drawerHeaderIcon);

            _drawerHeaderTitle = new TextBlock
            {
                Text = "ELECTRONIC WARFARE",
                Foreground = EwTheme.TextLight,
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(_drawerHeaderTitle);
            Grid.SetColumn(titleStack, 0);
            grid.Children.Add(titleStack);

            _drawerExtraHost = new ContentControl
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4f, 0f, 4f, 0f)
            };
            Grid.SetColumn(_drawerExtraHost, 1);
            grid.Children.Add(_drawerExtraHost);

            Button pinBtn = EwUiPrimitives.MakeButton(
                "POP OUT",
                EwIconKind.PopOut,
                OnDrawerPinClick,
                "Pop Out Window",
                "Detach this panel into a draggable, resizable floating window.");
            pinBtn.Margin = new Thickness(0f, 0f, 4f, 0f);
            Grid.SetColumn(pinBtn, 2);
            grid.Children.Add(pinBtn);

            Button closeBtn = EwUiPrimitives.MakeButton(
                "×",
                null,
                OnDrawerCloseClick,
                "Close Drawer",
                "Slide this drawer closed.");
            closeBtn.MinWidth = 22f;
            Grid.SetColumn(closeBtn, 3);
            grid.Children.Add(closeBtn);

            return new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(8f, 5f, 6f, 5f),
                Child = grid
            };
        }

        private static Button BuildRailButton(TabSlot slot)
        {
            var outerGrid = new Grid
            {
                Width = RailWidth - 1f,
                Height = 76f
            };

            slot.RailAccent = new Border
            {
                Width = 2f,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = null,
                IsHitTestVisible = false
            };
            outerGrid.Children.Add(slot.RailAccent);

            slot.RailDot = new Border
            {
                Width = 5f,
                Height = 5f,
                CornerRadius = new CornerRadius(2.5f),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0f, 5f, 5f, 0f),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            outerGrid.Children.Add(slot.RailDot);

            var content = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            slot.RailIcon = EwIcons.Create(slot.Icon, 12f, EwTheme.TextMuted);
            slot.RailIcon.Margin = new Thickness(0f, 0f, 0f, 6f);
            content.Children.Add(slot.RailIcon);

            slot.RailText = new TextBlock
            {
                Text = slot.RailLabel,
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                LayoutTransform = new RotateTransform(-90f)
            };
            content.Children.Add(slot.RailText);
            outerGrid.Children.Add(content);

            var btn = new Button
            {
                Content = outerGrid,
                Background = EwTheme.HeaderBg,
                BorderThickness = new Thickness(0f),
                Padding = new Thickness(0f),
                Focusable = false,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };

            switch (slot.Tab)
            {
                case EwDrawerTab.Ew:
                    btn.Click += OnRailEwClick;
                    btn.MouseEnter += OnRailEwEnter;
                    btn.MouseLeave += OnRailEwLeave;
                    break;
                case EwDrawerTab.Profile3D:
                    btn.Click += OnRailProfile3DClick;
                    btn.MouseEnter += OnRailProfile3DEnter;
                    btn.MouseLeave += OnRailProfile3DLeave;
                    break;
                case EwDrawerTab.Elint:
                    btn.Click += OnRailElintClick;
                    btn.MouseEnter += OnRailElintEnter;
                    btn.MouseLeave += OnRailElintLeave;
                    break;
                case EwDrawerTab.Orbit:
                    btn.Click += OnRailOrbitClick;
                    btn.MouseEnter += OnRailOrbitEnter;
                    btn.MouseLeave += OnRailOrbitLeave;
                    break;
            }

            slot.RailButton = btn;
            slot.VisualInitialized = false;
            return btn;
        }

        private static SeapowerUI.Window BuildPinnedWindow(TabSlot slot, MainGameView mainView, float width, float height, float vw, float vh)
        {
            EwTheme.EnsureInitialized();

            var win = new SeapowerUI.Window
            {
                CanResize = true,
                ResizeHandleWidth = ResizeHandleWidth,
                Draggable = true,
                Closable = true,
                MinWidth = _state.GetMinWidth(slot.Tab),
                MinHeight = _state.GetMinHeight(slot.Tab),
                Width = width,
                Height = height,
                Visibility = _wasHidden ? Visibility.Collapsed : Visibility.Visible
            };

            object styleRes = mainView.TryFindResource("WindowLayoutNoScroll")
                              ?? (_drawerRoot != null ? _drawerRoot.TryFindResource("WindowLayoutNoScroll") : null);
            if (styleRes is Style windowStyle && !windowStyle.IsDisposed)
            {
                win.Style = windowStyle;
            }
            else
            {
                win.Background = EwTheme.PanelBg;
                win.BorderBrush = EwTheme.BorderPrimary;
                win.BorderThickness = new Thickness(1f);
            }

            float x = vw - RailWidth - width - 20f - ((int)slot.Tab * 24f);
            float y = 72f + ((int)slot.Tab * 24f);
            if (x < 12f)
                x = 12f;
            float maxY = vh - height - 12f;
            if (maxY < 12f)
                maxY = 12f;
            if (y > maxY)
                y = maxY;
            win.X = x;
            win.Y = y;

            var headerGrid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Noesis.Path icon = EwIcons.Create(slot.Icon, 12f, EwTheme.SandActive);
            icon.Margin = new Thickness(0f, 0f, 6f, 0f);
            titleStack.Children.Add(icon);

            titleStack.Children.Add(new TextBlock
            {
                Text = slot.Title,
                Foreground = EwTheme.TextLight,
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            slot.PinnedExtraHost = new ContentControl
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4f, 0f, 4f, 0f)
            };
            if (IsAlive(slot.View?.HeaderExtraTools))
            {
                DetachElement(slot.View.HeaderExtraTools);
                slot.PinnedExtraHost.Content = slot.View.HeaderExtraTools;
            }
            Grid.SetColumn(slot.PinnedExtraHost, 1);
            headerGrid.Children.Add(slot.PinnedExtraHost);

            Button dockBtn = MakeDockButtonForTab(slot.Tab);
            dockBtn.Margin = new Thickness(0f, 0f, 4f, 0f);
            Grid.SetColumn(dockBtn, 2);
            headerGrid.Children.Add(dockBtn);

            win.Header = headerGrid;

            if (IsAlive(slot.View?.Root))
            {
                DetachElement(slot.View.Root);
                win.Content = slot.View.Root;
            }

            // Set DataContext to self so SeapowerUI.Window.CloseWindowNow removes the window cleanly from WindowHost.
            win.DataContext = win;
            win.CloseAction = new DelegateCommand(GetCloseCommandAction(slot.Tab));
            win.OnClosed += slot.OnClosedHandler;
            return win;
        }

        private static Button MakeDockButtonForTab(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew:
                    return EwUiPrimitives.MakeButton("↘ DOCK", EwIconKind.Dock, OnDockEwClick, "Dock Panel", "Return this window to the right-edge drawer.");
                case EwDrawerTab.Profile3D:
                    return EwUiPrimitives.MakeButton("↘ DOCK", EwIconKind.Dock, OnDockProfile3DClick, "Dock Panel", "Return this window to the right-edge drawer.");
                case EwDrawerTab.Elint:
                    return EwUiPrimitives.MakeButton("↘ DOCK", EwIconKind.Dock, OnDockElintClick, "Dock Panel", "Return this window to the right-edge drawer.");
                default:
                    return EwUiPrimitives.MakeButton("↘ DOCK", EwIconKind.Dock, OnDockOrbitClick, "Dock Panel", "Return this window to the right-edge drawer.");
            }
        }

        private static Action<object> GetCloseCommandAction(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return _ => DockTab(EwDrawerTab.Ew, openInDrawer: false);
                case EwDrawerTab.Profile3D: return _ => DockTab(EwDrawerTab.Profile3D, openInDrawer: false);
                case EwDrawerTab.Elint: return _ => DockTab(EwDrawerTab.Elint, openInDrawer: false);
                default: return _ => DockTab(EwDrawerTab.Orbit, openInDrawer: false);
            }
        }

        private static void DetachViewFromPinnedWindow(TabSlot slot)
        {
            SeapowerUI.Window win = slot.PinnedWindow;
            slot.PinnedWindow = null;

            if (win != null)
            {
                try
                {
                    win.OnClosed -= slot.OnClosedHandler;
                }
                catch
                {
                    // Ignore event removal errors on disposed windows.
                }

                if (!NoesisTeardown.InProgress && !win.IsDisposed)
                {
                    try
                    {
                        win.CloseAction = null;
                        win.Content = null;
                        if (slot.PinnedExtraHost != null && !slot.PinnedExtraHost.IsDisposed)
                            slot.PinnedExtraHost.Content = null;
                        win.Header = null;
                        win.DataContext = null;
                    }
                    catch
                    {
                        // Ignore during teardown.
                    }
                }
            }

            slot.PinnedExtraHost = null;
            if (!NoesisTeardown.InProgress)
            {
                DetachElement(slot.View?.Root);
                DetachElement(slot.View?.HeaderExtraTools);
            }
        }

        private static void SyncDockedMount()
        {
            EwDrawerTab? desired = _state.DockedTab;
            if (desired == _mountedDockedTab)
                return;

            if (_mountedDockedTab.HasValue)
            {
                EwDrawerTab oldTab = _mountedDockedTab.Value;
                UnmountDockedContentOnly(oldTab);
                if (!_state.IsPinned(oldTab))
                    _slots[(int)oldTab].View?.OnHiddenOrDetached();
                _mountedDockedTab = null;
            }

            if (desired.HasValue)
                MountDockedTab(desired.Value, forceRefresh: true);
        }

        private static void MountDockedTab(EwDrawerTab tab, bool forceRefresh)
        {
            if (NoesisTeardown.InProgress || !IsAlive(_drawerContentHost))
                return;

            TabSlot slot = _slots[(int)tab];
            if (_mountedDockedTab.HasValue && _mountedDockedTab.Value != tab)
            {
                EwDrawerTab prev = _mountedDockedTab.Value;
                UnmountDockedContentOnly(prev);
                if (!_state.IsPinned(prev))
                    _slots[(int)prev].View?.OnHiddenOrDetached();
            }

            if (IsAlive(_drawerHeaderTitle))
                _drawerHeaderTitle.Text = slot.Title;
            if (IsAlive(_drawerHeaderIcon) && _drawerHeaderIcon.Parent is StackPanel titleStack)
            {
                titleStack.Children.Remove(_drawerHeaderIcon);
                _drawerHeaderIcon = EwIcons.Create(slot.Icon, 12f, EwTheme.SandActive);
                _drawerHeaderIcon.Margin = new Thickness(0f, 0f, 6f, 0f);
                titleStack.Children.Insert(0, _drawerHeaderIcon);
            }

            if (IsAlive(_drawerExtraHost))
            {
                _drawerExtraHost.Content = null;
                if (IsAlive(slot.View?.HeaderExtraTools))
                {
                    DetachElement(slot.View.HeaderExtraTools);
                    _drawerExtraHost.Content = slot.View.HeaderExtraTools;
                }
            }

            _drawerContentHost.Content = null;
            if (IsAlive(slot.View?.Root))
            {
                DetachElement(slot.View.Root);
                _drawerContentHost.Content = slot.View.Root;
            }

            _mountedDockedTab = tab;
            if (forceRefresh)
                slot.View?.Refresh(GetSelectedUnit(), force: true);
        }

        private static void UnmountDockedContentOnly(EwDrawerTab tab)
        {
            if (NoesisTeardown.InProgress)
                return;

            if (IsAlive(_drawerContentHost))
                _drawerContentHost.Content = null;
            if (IsAlive(_drawerExtraHost))
                _drawerExtraHost.Content = null;

            TabSlot slot = _slots[(int)tab];
            if (!_state.IsPinned(tab))
            {
                DetachElement(slot.View?.Root);
                DetachElement(slot.View?.HeaderExtraTools);
            }
        }

        private static void UnmountAllDockedContent()
        {
            if (NoesisTeardown.InProgress)
                return;

            if (IsAlive(_drawerContentHost))
                _drawerContentHost.Content = null;
            if (IsAlive(_drawerExtraHost))
                _drawerExtraHost.Content = null;

            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                if (!_state.IsPinned(slot.Tab))
                {
                    DetachElement(slot.View?.Root);
                    DetachElement(slot.View?.HeaderExtraTools);
                }
            }
        }

        private static void ApplyDrawerWidth(float width, float targetWidth)
        {
            _currentDrawerWidth = width;
            if (!IsAlive(_drawerBorder))
                return;

            if (width <= 0.5f && targetWidth <= 0.5f)
            {
                _currentDrawerWidth = 0f;
                _drawerBorder.Width = 0f;
                if (_drawerBorder.Visibility != Visibility.Collapsed)
                    _drawerBorder.Visibility = Visibility.Collapsed;
                _drawerBorder.IsHitTestVisible = false;
                return;
            }

            if (_drawerBorder.Visibility != Visibility.Visible)
                _drawerBorder.Visibility = Visibility.Visible;
            _drawerBorder.IsHitTestVisible = true;
            _drawerBorder.Width = width;

            float maxAvail = Math.Max(220f, _lastViewportHeight - DrawerTopMargin - DrawerBottomMargin);
            _drawerBorder.MaxHeight = maxAvail;
            EwDrawerTab? dockedTab = _state.DockedTab;
            if (dockedTab == EwDrawerTab.Elint)
            {
                float targetH = Math.Min(DockedElintHeight, maxAvail);
                if (float.IsNaN(_drawerBorder.Height) || Math.Abs(_drawerBorder.Height - targetH) > 0.5f)
                    _drawerBorder.Height = targetH;
                if (IsAlive(_drawerContentGrid) && (float.IsNaN(_drawerContentGrid.Height) || Math.Abs(_drawerContentGrid.Height - targetH) > 0.5f))
                    _drawerContentGrid.Height = targetH;
            }
            else
            {
                if (!float.IsNaN(_drawerBorder.Height))
                    _drawerBorder.Height = float.NaN;
                if (IsAlive(_drawerContentGrid) && !float.IsNaN(_drawerContentGrid.Height))
                    _drawerContentGrid.Height = float.NaN;
            }

            // Keep inner content grid fixed at the target width while sliding to avoid text reflow jitter.
            float layoutWidth = targetWidth > 0.5f ? targetWidth : width;
            if (IsAlive(_drawerContentGrid) && (float.IsNaN(_drawerContentGrid.Width) || Math.Abs(_drawerContentGrid.Width - layoutWidth) > 0.5f))
                _drawerContentGrid.Width = layoutWidth;
        }

        private static void RefreshOpenViewsAndDots(ObjectBase unit, bool force)
        {
            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                EwTabPlacement placement = _state.GetPlacement(slot.Tab);
                if (placement != EwTabPlacement.Closed && slot.View != null)
                {
                    slot.View.Refresh(unit, force);
                }
            }

            UpdateStatusDots(unit);
        }

        private static void UpdateStatusDots(ObjectBase unit)
        {
            // EW dot: EMI warning red, else active offensive jamming green.
            int ewTone = 0;
            if (EwShotCallerManager.HasActivePlayerTightFormationEmi)
                ewTone = 2;
            else if (IsAlivePlayerUnit(unit) && EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(unit))
                ewTone = 1;
            ApplyDot(_slots[(int)EwDrawerTab.Ew], ewTone);

            // 3D Profile dot: unused.
            ApplyDot(_slots[(int)EwDrawerTab.Profile3D], 0);

            // ELINT dot: red on active lock/launch/pitbull/MAWS threat.
            int elintTone = HasActiveElintAlert(unit) ? 2 : 0;
            ApplyDot(_slots[(int)EwDrawerTab.Elint], elintTone);

            // Orbit dot: green while aircraft group is active in racetrack orbit.
            int orbitTone = 0;
            if (IsPlayerAircraft(unit) &&
                unit is Aircraft ac &&
                EwRacetrackManager.TryGetConfig(ac, out RacetrackGroupConfig cfg) &&
                cfg != null &&
                cfg.IsGroupActiveInRacetrack)
            {
                orbitTone = 1;
            }
            ApplyDot(_slots[(int)EwDrawerTab.Orbit], orbitTone);
        }

        private static bool HasActiveElintAlert(ObjectBase unit)
        {
            if (!IsAlivePlayerUnit(unit))
                return false;

            if (EwWarningManager.HasLiveTracklessWarnings(unit))
                return true;

            _dotRadarWarnings.Clear();
            EwWarningManager.CopyLiveRadarWarnings(unit, _dotRadarWarnings);
            for (int i = 0; i < _dotRadarWarnings.Count; i++)
            {
                if (_dotRadarWarnings[i].State >= WarningThreatState.Lock)
                    return true;
            }

            _dotIntercepts.Clear();
            if (EwPassiveIntercepts.GetForUnit(unit, _dotIntercepts))
            {
                for (int i = 0; i < _dotIntercepts.Count; i++)
                {
                    if (!_dotIntercepts[i].Live)
                        continue;
                    string state = _dotIntercepts[i].Contact.State;
                    if (string.Equals(state, "LOCK", StringComparison.Ordinal) ||
                        string.Equals(state, "LAUNCH", StringComparison.Ordinal) ||
                        string.Equals(state, "PITBULL", StringComparison.Ordinal) ||
                        string.Equals(state, "MAWS", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void ApplyDot(TabSlot slot, int tone)
        {
            if (!IsAlive(slot.RailDot))
                return;

            bool visible = tone != 0;
            if (slot.LastDotVisible == visible && slot.LastDotTone == tone)
                return;

            slot.LastDotVisible = visible;
            slot.LastDotTone = tone;
            slot.RailDot.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (tone == 2)
                slot.RailDot.Background = EwTheme.RedFg;
            else if (tone == 1)
                slot.RailDot.Background = EwTheme.GreenFg;
        }

        private static void SyncRailVisuals(ObjectBase unit)
        {
            EwTheme.EnsureInitialized();
            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                if (!IsAlive(slot.RailButton))
                    continue;

                EwTabPlacement placement = _state.GetPlacement(slot.Tab);
                bool enabled = IsTabEnabled(slot.Tab, unit);
                if (slot.VisualInitialized &&
                    slot.LastPlacement == placement &&
                    slot.LastEnabled == enabled)
                {
                    continue;
                }

                ApplyRailButtonVisual(slot, placement, enabled);
            }
        }

        private static void ApplyRailButtonVisual(TabSlot slot, EwTabPlacement placement, bool enabled)
        {
            slot.VisualInitialized = true;
            slot.LastPlacement = placement;
            slot.LastEnabled = enabled;

            Brush bg;
            Brush accent;
            Brush fg;

            if (placement == EwTabPlacement.Docked)
            {
                bg = EwTheme.CardBg;
                accent = EwTheme.SandActive;
                fg = EwTheme.SandActive;
            }
            else if (placement == EwTabPlacement.Pinned)
            {
                bg = EwTheme.CyanBg;
                accent = EwTheme.CyanFg;
                fg = EwTheme.CyanFg;
            }
            else
            {
                bg = (enabled && slot.RailHovered) ? EwTheme.BtnHover : EwTheme.HeaderBg;
                accent = null;
                fg = enabled ? EwTheme.TextMuted : EwTheme.BorderPrimary;
            }

            slot.RailButton.Background = bg;
            slot.RailButton.Opacity = (enabled || placement == EwTabPlacement.Pinned) ? 1f : 0.45f;
            if (IsAlive(slot.RailAccent))
                slot.RailAccent.Background = accent;
            if (IsAlive(slot.RailIcon))
                slot.RailIcon.Fill = fg;
            if (IsAlive(slot.RailText))
                slot.RailText.Foreground = fg;

            EwUiPrimitives.AttachTooltip(slot.RailButton, slot.Title, GetRailTooltipBody(slot.Tab, enabled, placement == EwTabPlacement.Pinned));
        }

        private static void NotifyOpenViewsHidden()
        {
            if (NoesisTeardown.InProgress)
                return;

            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                if (_state.GetPlacement(slot.Tab) == EwTabPlacement.Closed || slot.View == null)
                    continue;
                try
                {
                    slot.View.OnHiddenOrDetached();
                }
                catch
                {
                    // View cleanup must never block hiding the drawer.
                }
            }
        }

        private static bool IsPositiveFinite(float value)
        {
            return value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static void SetPinnedWindowsVisibility(Visibility visibility)
        {
            if (NoesisTeardown.InProgress)
                return;

            for (int i = 0; i < TabCount; i++)
            {
                SeapowerUI.Window win = _slots[i].PinnedWindow;
                if (IsAlive(win) && win.Visibility != visibility)
                    win.Visibility = visibility;
            }
        }

        private static void HandleRailClick(EwDrawerTab tab)
        {
            if (NoesisTeardown.InProgress)
                return;

            ObjectBase unit = GetSelectedUnit();
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            if (_state.IsPinned(tab))
            {
                DockTab(tab, IsTabEnabled(tab, unit));
                return;
            }

            _state.ClickRailTab(tab, IsTabEnabled(tab, unit));
            SyncDockedMount();
            float target = _state.GetTargetDrawerWidth(_lastViewportWidth, RailWidth, SafetyMargin);
            _lastTargetDrawerWidth = target;
            ApplyDrawerWidth(_currentDrawerWidth, target);
            _refreshAccumulator = 0f;
            SyncRailVisuals(unit);
            UpdateDiagnosticStatus(force: true);
        }

        private static void HandleRailHover(EwDrawerTab tab, bool hovered)
        {
            TabSlot slot = _slots[(int)tab];
            slot.RailHovered = hovered;
            if (!IsAlive(slot.RailButton))
                return;
            EwTabPlacement placement = _state.GetPlacement(tab);
            if (placement == EwTabPlacement.Closed && slot.LastEnabled)
                slot.RailButton.Background = hovered ? EwTheme.BtnHover : EwTheme.HeaderBg;
        }

        private static void OnRailEwClick(object sender, RoutedEventArgs e) => HandleRailClick(EwDrawerTab.Ew);
        private static void OnRailProfile3DClick(object sender, RoutedEventArgs e) => HandleRailClick(EwDrawerTab.Profile3D);
        private static void OnRailElintClick(object sender, RoutedEventArgs e) => HandleRailClick(EwDrawerTab.Elint);
        private static void OnRailOrbitClick(object sender, RoutedEventArgs e) => HandleRailClick(EwDrawerTab.Orbit);

        private static void OnRailEwEnter(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Ew, true);
        private static void OnRailEwLeave(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Ew, false);
        private static void OnRailProfile3DEnter(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Profile3D, true);
        private static void OnRailProfile3DLeave(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Profile3D, false);
        private static void OnRailElintEnter(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Elint, true);
        private static void OnRailElintLeave(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Elint, false);
        private static void OnRailOrbitEnter(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Orbit, true);
        private static void OnRailOrbitLeave(object sender, MouseEventArgs e) => HandleRailHover(EwDrawerTab.Orbit, false);

        private static void OnDrawerPinClick()
        {
            if (_state.DockedTab.HasValue)
                PinTab(_state.DockedTab.Value);
        }

        private static void OnDrawerCloseClick()
        {
            _state.CloseDrawer();
            SyncDockedMount();
            _lastTargetDrawerWidth = 0f;
            SyncRailVisuals(GetSelectedUnit());
            UpdateDiagnosticStatus(force: true);
        }

        private static void OnDockEwClick() => DockTab(EwDrawerTab.Ew, openInDrawer: true);
        private static void OnDockProfile3DClick() => DockTab(EwDrawerTab.Profile3D, openInDrawer: true);
        private static void OnDockElintClick() => DockTab(EwDrawerTab.Elint, openInDrawer: true);
        private static void OnDockOrbitClick() => DockTab(EwDrawerTab.Orbit, openInDrawer: true);

        private static void OnEwWindowClosed(object sender, Noesis.EventArgs e) => DockTab(EwDrawerTab.Ew, openInDrawer: false);
        private static void OnProfile3DWindowClosed(object sender, Noesis.EventArgs e) => DockTab(EwDrawerTab.Profile3D, openInDrawer: false);
        private static void OnElintWindowClosed(object sender, Noesis.EventArgs e) => DockTab(EwDrawerTab.Elint, openInDrawer: false);
        private static void OnOrbitWindowClosed(object sender, Noesis.EventArgs e) => DockTab(EwDrawerTab.Orbit, openInDrawer: false);

        private static void ReadViewportSize(Grid overlay, out float width, out float height)
        {
            if (IsAlive(overlay) && overlay.ActualWidth > 1f && overlay.ActualHeight > 1f)
            {
                width = overlay.ActualWidth;
                height = overlay.ActualHeight;
                return;
            }

            float uiScale = Singleton<OptionsManager>.InstanceExists() ? Singleton<OptionsManager>.Instance.UIScale : 1f;
            if (uiScale <= 0.01f)
                uiScale = 1f;
            float scale = uiScale * Screen.height / 1080f;
            if (scale <= 0.01f)
                scale = 1f;
            width = Screen.width / scale;
            height = Screen.height / scale;
        }

        private static ObjectBase GetSelectedUnit()
        {
            object sel = Globals._mainGameViewModel?.SelectedObject?.Value;
            ObjectBase unit = (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
            if (unit != null && unit.IsDestroyed)
                return null;
            return unit;
        }

        private static bool IsAlivePlayerUnit(ObjectBase unit)
        {
            return unit != null && !unit.IsDestroyed && unit._taskforce == Globals._playerTaskforce;
        }

        private static bool IsPlayerAircraft(ObjectBase unit)
        {
            return unit is Aircraft && IsAlivePlayerUnit(unit) && EwConfig.EnableRacetrackOrbit;
        }

        private static bool IsTabEnabled(EwDrawerTab tab, ObjectBase unit)
        {
            if (tab == EwDrawerTab.Orbit)
                return IsPlayerAircraft(unit);
            return true;
        }

        private static void DetachElement(UIElement element)
        {
            if (element == null || element.IsDisposed)
                return;

            if (element is FrameworkElement fe)
            {
                FrameworkElement parent = fe.Parent;
                if (parent is ContentControl cc)
                    cc.Content = null;
                else if (parent is Border b)
                    b.Child = null;
                else if (parent is Decorator d)
                    d.Child = null;
                else if (parent is Panel p)
                    p.Children.Remove(element);
            }
        }

        private static bool IsAlive(UIElement element)
        {
            return element != null && !element.IsDisposed && BaseComponent.getCPtr(element).Handle != IntPtr.Zero;
        }

        private static void ClearOverlayRefs()
        {
            _boundOverlay = null;
            _boundOverlayPtr = IntPtr.Zero;
            _drawerRoot = null;
            _drawerBorder = null;
            _drawerContentGrid = null;
            _drawerHeaderIcon = null;
            _drawerHeaderTitle = null;
            _drawerExtraHost = null;
            _railBorder = null;
            _drawerContentHost = null;
            _mountedDockedTab = null;

            for (int i = 0; i < TabCount; i++)
            {
                TabSlot slot = _slots[i];
                slot.RailButton = null;
                slot.RailAccent = null;
                slot.RailDot = null;
                slot.RailIcon = null;
                slot.RailText = null;
                slot.RailHovered = false;
                slot.VisualInitialized = false;
                slot.LastDotVisible = false;
                slot.LastDotTone = 0;
            }
        }

        private static void UpdateDiagnosticStatus(bool force)
        {
            bool attached = _boundOverlay != null && _drawerRoot != null;
            EwDrawerTab? docked = _state.DockedTab;
            int pinnedMask = 0;
            for (int i = 0; i < TabCount; i++)
            {
                if (_state.IsPinned((EwDrawerTab)i))
                    pinnedMask |= 1 << i;
            }

            if (!force &&
                _diagInitialized &&
                attached == _diagAttached &&
                docked == _diagDocked &&
                pinnedMask == _diagPinnedMask &&
                _wasHidden == _diagHidden)
            {
                return;
            }

            _diagInitialized = true;
            _diagAttached = attached;
            _diagDocked = docked;
            _diagPinnedMask = pinnedMask;
            _diagHidden = _wasHidden;

            string dockedLabel = docked.HasValue ? docked.Value.ToString() : "None";
            int pinnedCount = 0;
            for (int i = 0; i < TabCount; i++)
            {
                if ((pinnedMask & (1 << i)) != 0)
                    pinnedCount++;
            }

            _diagnosticStatus = attached
                ? $"Drawer attached (Dock={dockedLabel}, Pinned={pinnedCount}, Hidden={_wasHidden})"
                : $"Drawer detached (Pinned={pinnedCount})";
        }

        private static string DefaultTitle(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return "ELECTRONIC WARFARE";
                case EwDrawerTab.Profile3D: return "3D ELEVATION PROFILE";
                case EwDrawerTab.Elint: return "ELINT INTERCEPTS";
                case EwDrawerTab.Orbit: return "RACETRACK ORBIT";
                default: return "EW";
            }
        }

        private static string DefaultRailLabel(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return "EW";
                case EwDrawerTab.Profile3D: return "3D";
                case EwDrawerTab.Elint: return "ELINT";
                case EwDrawerTab.Orbit: return "ORBIT";
                default: return "EW";
            }
        }

        private static EwIconKind DefaultIcon(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return EwIconKind.Sliders;
                case EwDrawerTab.Profile3D: return EwIconKind.Scope;
                case EwDrawerTab.Elint: return EwIconKind.Elint;
                case EwDrawerTab.Orbit: return EwIconKind.Orbit;
                default: return EwIconKind.Sliders;
            }
        }

        private static string GetRailTooltipBody(EwDrawerTab tab, bool enabled, bool pinned)
        {
            if (pinned)
                return "Pinned floating window — click to re-dock.";
            if (tab == EwDrawerTab.Orbit && !enabled)
                return "Select a friendly aircraft to configure Racetrack Orbit.";
            return "Click to open or close docked panel.";
        }
    }
}
