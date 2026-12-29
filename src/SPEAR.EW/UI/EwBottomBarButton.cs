#nullable disable
using System;
using DynamicEwMod.Config;
using DynamicEwMod.State;
using Noesis;
using SeaPower;
using SeapowerUI.ViewModels;

namespace DynamicEwMod.UI
{
    internal static class EwBottomBarButton
    {
        private static readonly Brush BrushOnBg = new SolidColorBrush(Color.FromArgb(255, 241, 201, 147));
        private static readonly Brush BrushOnBorder = new SolidColorBrush(Color.FromArgb(255, 216, 166, 77));
        private static readonly Brush BrushOnText = new SolidColorBrush(Color.FromArgb(255, 39, 37, 39));

        private static readonly Brush BrushOffBg = new SolidColorBrush(Color.FromArgb(255, 58, 62, 68));
        private static readonly Brush BrushOffBorder = new SolidColorBrush(Color.FromArgb(255, 90, 96, 105));
        private static readonly Brush BrushOffText = new SolidColorBrush(Color.FromArgb(255, 208, 212, 220));

        private static readonly Brush BrushEmiWarnBg = new SolidColorBrush(Color.FromArgb(255, 217, 140, 26));
        private static readonly Brush BrushEmiWarnBorder = new SolidColorBrush(Color.FromArgb(255, 255, 194, 82));
        private static readonly Brush BrushEmiWarnText = new SolidColorBrush(Color.FromArgb(255, 31, 25, 18));

        private const string ButtonName = "DynamicEw_BottomBarOverlayButton";

        private static FrameworkElement _boundRoot;
        private static Grid _boundGrid;
        private static IntPtr _boundGridPtr;
        private static Button _button;
        private static StackPanel _contentStack;
        private static TextBlock _label;
        private static bool _subscribed;
        private static bool _visualInitialized;
        private static bool _lastVisualOn;
        private static bool _lastVisualEmiWarn;
        private static string _lastVisualEmiSummary;
        private static Visibility _lastVisibility = Visibility.Visible;

        internal static void Reset()
        {
            _boundRoot = null;
            _boundGrid = null;
            _boundGridPtr = IntPtr.Zero;
            _button = null;
            _contentStack = null;
            _label = null;
            _visualInitialized = false;
            _lastVisualEmiSummary = null;
            _lastVisibility = Visibility.Visible;
        }

        internal static void Sync()
        {
            MainGameViewModel mgvm = Globals._mainGameViewModel;
            FrameworkElement root = mgvm?.RootControl;
            if (root == null || root.IsDisposed)
            {
                if (_boundRoot != null || _boundGrid != null || _button != null)
                    Reset();
                return;
            }

            if (!EwConfig.EnableMod || !EwConfig.ShowMapToggleShortcut)
            {
                if (_button != null && !_button.IsDisposed && _lastVisibility != Visibility.Collapsed)
                {
                    _button.Visibility = Visibility.Collapsed;
                    _lastVisibility = Visibility.Collapsed;
                }
                return;
            }

            bool needsAttach =
                !ReferenceEquals(_boundRoot, root) ||
                _boundGrid == null ||
                _boundGrid.IsDisposed ||
                _boundGridPtr == IntPtr.Zero ||
                _button == null ||
                _button.IsDisposed;

            if (needsAttach)
            {
                Grid displayAreaGrid = root.FindName("DisplayAreaGrid") as Grid;
                if (displayAreaGrid == null || displayAreaGrid.IsDisposed)
                    return;

                AttachOrRebind(root, displayAreaGrid);
            }

            if (_button != null && !_button.IsDisposed)
            {
                if (_lastVisibility != Visibility.Visible)
                {
                    _button.Visibility = Visibility.Visible;
                    _lastVisibility = Visibility.Visible;
                }
                UpdateVisual(force: false);
            }
        }

        private static void AttachOrRebind(FrameworkElement root, Grid grid)
        {
            try
            {
                IntPtr gridPtr = BaseComponent.getCPtr(grid).Handle;
                if (gridPtr == IntPtr.Zero)
                    return;

                // Defense-in-depth: never add a second EW button or column if one already exists in DisplayAreaGrid.
                int existingCount = grid.Children.Count;
                for (int i = 0; i < existingCount; i++)
                {
                    if (grid.Children[i] is Button existingBtn &&
                        string.Equals(existingBtn.Name, ButtonName, StringComparison.Ordinal))
                    {
                        _boundRoot = root;
                        _boundGrid = grid;
                        _boundGridPtr = gridPtr;
                        _button = existingBtn;
                        if (existingBtn.Content is StackPanel sp)
                        {
                            _contentStack = sp;
                            _label = null;
                            for (int c = 0; c < sp.Children.Count; c++)
                            {
                                if (sp.Children[c] is TextBlock tb)
                                {
                                    _label = tb;
                                    break;
                                }
                            }
                        }
                        if (_contentStack == null || _label == null)
                        {
                            _contentStack = CreateContent(out _label);
                            existingBtn.Content = _contentStack;
                        }
                        _visualInitialized = false;
                        _lastVisibility = existingBtn.Visibility;
                        EnsureSubscribed();
                        UpdateVisual(force: true);
                        EwPlugin.Log?.LogInfo("[DynamicEW][UI] Rebound existing EW button in bottom-right DisplayAreaGrid.");
                        return;
                    }
                }

                int colCount = grid.ColumnDefinitions.Count;
                for (int i = 0; i < existingCount; i++)
                {
                    UIElement child = grid.Children[i];
                    if (child != null && Grid.GetColumnSpan(child) == colCount)
                    {
                        Grid.SetColumnSpan(child, colCount + 1);
                    }
                }

                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                _contentStack = CreateContent(out _label);

                _button = new Button
                {
                    Name = ButtonName,
                    Width = 48f,
                    Height = 28f,
                    Margin = new Thickness(4f, 0f, 0f, 0f),
                    Padding = new Thickness(4f, 0f, 4f, 0f),
                    BorderThickness = new Thickness(1f),
                    Focusable = false,
                    Content = _contentStack,
                    ToolTip = "EW Map Overlay (Alt+E)\nShows radar coverage, Burn-Through wedges, enemy ESM exposure rings, and active jammer beams."
                };
                _button.Click += OnButtonClick;

                Grid.SetRow(_button, 2);
                Grid.SetColumn(_button, colCount);
                grid.Children.Add(_button);

                _boundRoot = root;
                _boundGrid = grid;
                _boundGridPtr = gridPtr;
                _visualInitialized = false;
                _lastVisibility = Visibility.Visible;

                EnsureSubscribed();
                UpdateVisual(force: true);
                EwPlugin.Log?.LogInfo($"[DynamicEW][UI] Docked EW button into bottom-right DisplayAreaGrid (col={colCount}).");
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogWarning($"[DynamicEW][UI] Failed to dock EW button into DisplayAreaGrid: {ex.Message}");
            }
        }

        private static StackPanel CreateContent(out TextBlock label)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            FrameworkElement brand = SPEAR.Game.SpearBrandIcon.CreateNoesisColorIcon(11f);
            brand.Margin = new Thickness(0f, 0f, 3f, 0f);
            stack.Children.Add(brand);

            label = new TextBlock
            {
                Text = "EW",
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            stack.Children.Add(label);
            return stack;
        }

        private static void EnsureSubscribed()
        {
            if (!_subscribed)
            {
                _subscribed = true;
                EwUnitStateManager.MapOverlayChanged += OnMapOverlayChanged;
            }
        }

        private static void OnButtonClick(object sender, RoutedEventArgs e)
        {
            if (EwShotCallerManager.HasActivePlayerTightFormationEmi &&
                EwShotCallerManager.TryGetPrimaryTightEmiAlertUnit(out ObjectBase emiShip, out _))
            {
                EwDrawerShell.JumpToUnitEwTab(emiShip);
                return;
            }

            EwConfig.EnableMapOverlay = !EwConfig.EnableMapOverlay;
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        private static void OnMapOverlayChanged()
        {
            UpdateVisual(force: true);
        }

        private static void UpdateVisual(bool force)
        {
            if (_button == null || _button.IsDisposed || _label == null || _label.IsDisposed)
                return;

            bool emiWarn = EwShotCallerManager.HasActivePlayerTightFormationEmi;
            string emiSummary = emiWarn ? EwShotCallerManager.ActivePlayerEmiSummary : null;
            bool on = EwConfig.EnableMapOverlay;

            if (!force &&
                _visualInitialized &&
                emiWarn == _lastVisualEmiWarn &&
                on == _lastVisualOn &&
                string.Equals(emiSummary, _lastVisualEmiSummary, StringComparison.Ordinal))
            {
                return;
            }

            _visualInitialized = true;
            _lastVisualEmiWarn = emiWarn;
            _lastVisualOn = on;
            _lastVisualEmiSummary = emiSummary;

            if (emiWarn)
            {
                _button.Width = 56f;
                _label.Text = "EW !";
                _button.Background = BrushEmiWarnBg;
                _button.BorderBrush = BrushEmiWarnBorder;
                _label.Foreground = BrushEmiWarnText;
                _button.ToolTip = "TIGHT FORMATION EMI WARNING!\n" +
                    emiSummary +
                    "\nClick to jump to the affected ship's Electronic Warfare tab.";
                return;
            }

            _button.Width = 48f;
            _label.Text = "EW";
            _button.Background = on ? BrushOnBg : BrushOffBg;
            _button.BorderBrush = on ? BrushOnBorder : BrushOffBorder;
            _label.Foreground = on ? BrushOnText : BrushOffText;
            _button.ToolTip = "EW Map Overlay (Alt+E)\nShows radar coverage, Burn-Through wedges, enemy ESM exposure rings, and active jammer beams.";
        }
    }
}
