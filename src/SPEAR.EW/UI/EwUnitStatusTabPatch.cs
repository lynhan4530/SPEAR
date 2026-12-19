#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using HarmonyLib;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;

namespace DynamicEwMod.UI
{
    [HarmonyPatch]
    internal static class EwUnitStatusTabPatch
    {
        internal const UnitStatusTab EwTabKind = (UnitStatusTab)99;
        internal static string DiagnosticStatus { get; private set; } = "Not initialized";

        private sealed class EwTabHost
        {
            internal UnitStatusTabViewModel EwTab;
            internal EwNoesisPanel Panel;
            internal ObjectBase CurrentUnit;
        }

        private sealed class ViewHostState
        {
            internal Border Host;
            internal Panel ParentPanel;
            internal FrameworkElement Sibling;
            internal int Tries;
            internal bool Failed;
        }

        private static readonly ConditionalWeakTable<UnitStatusViewModel, EwTabHost> _hosts =
            new ConditionalWeakTable<UnitStatusViewModel, EwTabHost>();

        private static readonly ConditionalWeakTable<object, ViewHostState> _viewStates =
            new ConditionalWeakTable<object, ViewHostState>();

        private static readonly List<WeakReference> _statusViews = new List<WeakReference>();
        private static bool _preserveEwTabOnNextSwitch;

        internal static void OpenEwTab(MainGameViewModel mgvm, ObjectBase fallbackUnit)
        {
            if (mgvm == null)
            {
                EwPlugin.Log?.LogWarning("[DynamicEW][UI] OpenEwTab: MainGameViewModel is null.");
                return;
            }

            UnitStatusViewModel vm = mgvm.UnitStatus;
            if (vm == null)
            {
                EwPlugin.Log?.LogWarning("[DynamicEW][UI] OpenEwTab: MainGameViewModel.UnitStatus is null.");
                return;
            }

            EwTabHost host = EnsureTabRegistered(vm, fallbackUnit);
            UpdateAvailability(host, host.CurrentUnit ?? fallbackUnit);

            EwPlugin.Log?.LogInfo(
                $"[DynamicEW][UI] OpenEwTab: HasUnit={vm.HasUnit}, EwTab.IsAvailable={host.EwTab.IsAvailable}, Tabs={vm.Tabs.Count}");

            mgvm.ShowUnitStatus(EwTabKind);
            if (host.EwTab.IsAvailable && host.Panel == null && (host.CurrentUnit ?? fallbackUnit) != null)
            {
                ObjectBase u = host.CurrentUnit ?? fallbackUnit;
                host.Panel = new EwNoesisPanel(vm, u);
                host.EwTab.Content = host.Panel.Root;
            }
            SyncVisualHost(vm, host);
        }

        internal static void JumpToUnitEwTab(ObjectBase ship)
        {
            if (ship == null || ship.IsDestroyed)
                return;

            MainGameViewModel mgvm = Globals._mainGameViewModel;
            if (mgvm?.Map != null)
            {
                _preserveEwTabOnNextSwitch = true;
                try
                {
                    Vehicle veh = Globals._playerTaskforce?.PlottingTable?.VehicleForObject(ship);
                    ISelectableObject selectable = (ISelectableObject)veh ?? ship;
                    if (mgvm.Map.SelectedObject.Value != selectable)
                    {
                        mgvm.Map.SelectedObject.Value = selectable;
                    }
                    EwUnitStateManager.UiFocusedUnit = ship;
                }
                finally
                {
                    _preserveEwTabOnNextSwitch = false;
                }
            }
            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        internal static void FocusShipInTab(UnitStatusViewModel vm, ObjectBase ship)
        {
            if (vm == null || ship == null || ship.IsDestroyed)
                return;

            MainGameViewModel mgvm = Globals._mainGameViewModel;
            if (mgvm?.Map != null)
            {
                _preserveEwTabOnNextSwitch = true;
                try
                {
                    Vehicle veh = Globals._playerTaskforce?.PlottingTable?.VehicleForObject(ship);
                    ISelectableObject selectable = (ISelectableObject)veh ?? ship;
                    if (mgvm.Map.SelectedObject.Value != selectable)
                    {
                        mgvm.Map.SelectedObject.Value = selectable;
                    }
                }
                finally
                {
                    _preserveEwTabOnNextSwitch = false;
                }
            }

            if (!_hosts.TryGetValue(vm, out EwTabHost host))
                host = EnsureTabRegistered(vm, ship);

            EwUnitStateManager.UiFocusedUnit = ship;
            UpdateAvailability(host, ship);

            if (host.EwTab.IsAvailable)
            {
                if (!host.EwTab.IsSelected)
                {
                    for (int i = 0; i < vm.Tabs.Count; i++)
                        vm.Tabs[i].IsSelected = vm.Tabs[i] == host.EwTab;
                }
                DetachPanelFromBorder(host.Panel);
                host.Panel?.Dispose();
                host.Panel = new EwNoesisPanel(vm, ship);
                host.EwTab.Content = host.Panel.Root;
                SyncVisualHost(vm, host);
            }

            EwUnitStateManager.NotifyMapOverlayChanged();
        }

        private static EwTabHost EnsureTabRegistered(UnitStatusViewModel vm, ObjectBase unit)
        {
            if (_hosts.TryGetValue(vm, out EwTabHost existing))
            {
                if (unit != null)
                    existing.CurrentUnit = unit;
                return existing;
            }

            var ewTab = new UnitStatusTabViewModel(vm, EwTabKind, "Electronic Warfare");
            int insertIdx = vm.Tabs.IndexOf(vm.SensorsTab);
            if (insertIdx >= 0 && insertIdx + 1 <= vm.Tabs.Count)
                vm.Tabs.Insert(insertIdx + 1, ewTab);
            else
                vm.Tabs.Add(ewTab);

            var host = new EwTabHost
            {
                EwTab = ewTab,
                CurrentUnit = unit
            };
            _hosts.Add(vm, host);
            UpdateAvailability(host, unit);

            DiagnosticStatus = $"Tab registered (Avail={ewTab.IsAvailable})";
            EwPlugin.Log?.LogInfo($"[DynamicEW][UI] Registered 'Electronic Warfare' tab on UnitStatusViewModel (Tabs={vm.Tabs.Count}, Avail={ewTab.IsAvailable}).");
            return host;
        }

        private static void UpdateAvailability(EwTabHost host, ObjectBase unit)
        {
            if (host == null)
                return;

            host.CurrentUnit = unit;
            bool hasSensors = unit != null &&
                              unit._obp != null &&
                              ((unit._obp._searchRadarSystems?.Count ?? 0) +
                               (unit._obp._targetingRadarSystems?.Count ?? 0) +
                               (unit._obp._ecmSystems?.Count ?? 0) > 0);
            bool isPlayerAircraft = unit is Aircraft &&
                                    unit._taskforce == Globals._playerTaskforce &&
                                    EwConfig.EnableRacetrackOrbit;
            bool available = unit != null &&
                             !(unit is WeaponBase) &&
                             unit._obp != null &&
                             (hasSensors || isPlayerAircraft || EwPassiveIntercepts.HasReceiver(unit, out _, out _));

            host.EwTab.IsAvailable = available;
            DiagnosticStatus = $"Avail={available}, Sel={host.EwTab.IsSelected}, Views={_statusViews.Count}";
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), MethodType.Constructor, new[] { typeof(MainGameViewModel) })]
        [HarmonyPostfix]
        private static void CtorPostfix(UnitStatusViewModel __instance)
        {
            try
            {
                EnsureTabRegistered(__instance, null);
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogError($"[DynamicEW][UI] CtorPostfix failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "SwitchUnit")]
        [HarmonyPostfix]
        private static void SwitchUnitPostfix(UnitStatusViewModel __instance, ObjectBase ____unit)
        {
            try
            {
                EwUnitStateManager.UiFocusedUnit = null;
                EwTabHost host = EnsureTabRegistered(__instance, ____unit);
                UpdateAvailability(host, ____unit);

                if (_preserveEwTabOnNextSwitch && host.EwTab.IsAvailable)
                {
                    for (int i = 0; i < __instance.Tabs.Count; i++)
                        __instance.Tabs[i].IsSelected = __instance.Tabs[i] == host.EwTab;
                }

                if (host.EwTab.IsSelected && host.EwTab.IsAvailable && ____unit != null)
                {
                    DetachPanelFromBorder(host.Panel);
                    host.Panel?.Dispose();
                    host.Panel = new EwNoesisPanel(__instance, ____unit);
                    host.EwTab.Content = host.Panel.Root;
                    SyncVisualHost(__instance, host);
                }
                EwUnitStateManager.NotifyMapOverlayChanged();
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogError($"[DynamicEW][UI] SwitchUnitPostfix failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "EnsureContent")]
        [HarmonyPostfix]
        private static void EnsureContentPostfix(UnitStatusViewModel __instance, UnitStatusTabViewModel tab, ObjectBase ____unit)
        {
            try
            {
                if (tab == null || tab.Kind != EwTabKind || !tab.IsAvailable || ____unit == null)
                    return;

                EwTabHost host = EnsureTabRegistered(__instance, ____unit);
                if (tab.Content == null || host.Panel == null)
                {
                    host.Panel?.Dispose();
                    host.Panel = new EwNoesisPanel(__instance, ____unit);
                    tab.Content = host.Panel.Root;
                }
                SyncVisualHost(__instance, host);
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogError($"[DynamicEW][UI] EnsureContentPostfix failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "Refresh")]
        [HarmonyPostfix]
        private static void RefreshPostfix(UnitStatusViewModel __instance, bool windowOpen)
        {
            try
            {
                if (!windowOpen || !_hosts.TryGetValue(__instance, out EwTabHost host))
                    return;

                SyncVisualHost(__instance, host);
                if (host.EwTab.IsSelected && host.Panel != null)
                {
                    host.Panel.RefreshLiveStatus();
                }
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogError($"[DynamicEW][UI] RefreshPostfix failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "DisposeOwnedContent")]
        [HarmonyPostfix]
        private static void DisposeOwnedContentPostfix(UnitStatusViewModel __instance)
        {
            try
            {
                if (!_hosts.TryGetValue(__instance, out EwTabHost host))
                    return;

                DetachPanelFromBorder(host.Panel);
                host.Panel?.Dispose();
                host.Panel = null;
                host.EwTab.Content = null;
                SyncVisualHost(__instance, host);
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogError($"[DynamicEW][UI] DisposeOwnedContentPostfix failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(UnitStatusViewModel), "Dispose")]
        [HarmonyPostfix]
        private static void DisposePostfix(UnitStatusViewModel __instance)
        {
            try
            {
                if (!_hosts.TryGetValue(__instance, out EwTabHost host))
                    return;

                DetachPanelFromBorder(host.Panel);
                host.Panel?.Dispose();
                host.Panel = null;
                host.EwTab.Content = null;
            }
            catch (Exception ex)
            {
                EwPlugin.Log?.LogError($"[DynamicEW][UI] DisposePostfix failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(UnitStatusView), MethodType.Constructor)]
        [HarmonyPostfix]
        private static void UnitStatusViewCtorPostfix(UnitStatusView __instance)
        {
            if (__instance == null)
                return;

            lock (_statusViews)
            {
                _statusViews.RemoveAll(w => !w.IsAlive);
                _statusViews.Add(new WeakReference(__instance));
            }
            EwPlugin.Log?.LogInfo("[DynamicEW][UI] UnitStatusView instance tracked.");
        }

        private static void DetachPanelFromBorder(EwNoesisPanel panel)
        {
            if (panel?.Root == null)
                return;

            DependencyObject parent = VisualTreeHelper.GetParent(panel.Root);
            if (parent is Border border)
            {
                border.Child = null;
            }
        }

        private static void SyncVisualHost(UnitStatusViewModel vm, EwTabHost host)
        {
            bool showEw = host.EwTab.IsSelected && host.EwTab.IsAvailable && host.Panel != null;

            lock (_statusViews)
            {
                for (int i = _statusViews.Count - 1; i >= 0; i--)
                {
                    object target = _statusViews[i].Target;
                    if (target == null)
                    {
                        _statusViews.RemoveAt(i);
                        continue;
                    }

                    if (target is not FrameworkElement usv || !usv.IsVisible)
                        continue;

                    if (!ReferenceEquals(usv.DataContext, vm))
                        continue;

                    ViewHostState vs = _viewStates.GetOrCreateValue(usv);
                    if (vs.Failed)
                        continue;

                    Border hostBorder = vs.Host;
                    if (hostBorder == null || VisualTreeHelper.GetParent(hostBorder) == null)
                    {
                        if (!showEw)
                            continue;

                        hostBorder = MakeHost(vs, usv);
                        if (hostBorder == null)
                        {
                            if (++vs.Tries > 120)
                            {
                                vs.Failed = true;
                                DiagnosticStatus = "Visual host failed (no Panel found)";
                                EwPlugin.Log?.LogWarning("[DynamicEW][UI] Failed to find UnitStatusView tab content Panel after 120 tries.");
                            }
                            continue;
                        }
                        vs.Host = hostBorder;
                    }

                    if (showEw)
                    {
                        if (hostBorder.Child != host.Panel.Root)
                        {
                            DetachPanelFromBorder(host.Panel);
                            hostBorder.Child = host.Panel.Root;
                        }
                        if (hostBorder.Visibility != Visibility.Visible)
                            hostBorder.Visibility = Visibility.Visible;

                        DiagnosticStatus = $"Active ({host.CurrentUnit?.DisplayNameShort ?? "?"})";
                    }
                    else
                    {
                        if (hostBorder.Visibility != Visibility.Collapsed)
                            hostBorder.Visibility = Visibility.Collapsed;
                        if (host.Panel == null && hostBorder.Child != null)
                            hostBorder.Child = null;
                    }
                }
            }
        }

        private static Border MakeHost(ViewHostState vs, DependencyObject usv)
        {
            if (vs.ParentPanel != null && vs.Sibling != null && VisualTreeHelper.GetParent(vs.Sibling) != null)
                return AddHost(vs.ParentPanel, vs.Sibling);

            DependencyObject match = FindFirst(usv, el =>
            {
                if (el is not FrameworkElement)
                    return false;

                BindingExpression be = null;
                try
                {
                    be = BindingOperations.GetBindingExpression(el, UIElement.VisibilityProperty);
                }
                catch
                {
                }

                string path = be?.ParentBinding?.Path?.Path;
                return path != null && path.EndsWith("Tab.IsSelected", StringComparison.Ordinal);
            });

            if (match is not FrameworkElement refEl)
                return null;

            FrameworkElement directChild = refEl;
            DependencyObject parent = VisualTreeHelper.GetParent(directChild);
            while (parent != null && !(parent is Panel) && parent != usv)
            {
                if (parent is not FrameworkElement nextEl)
                    break;
                directChild = nextEl;
                parent = VisualTreeHelper.GetParent(directChild);
            }

            if (parent is not Panel panel || directChild == null)
                return null;

            vs.ParentPanel = panel;
            vs.Sibling = directChild;
            EwPlugin.Log?.LogInfo($"[DynamicEW][UI] Attached Electronic Warfare visual host into {panel.GetType().Name} next to {directChild.GetType().Name}.");
            return AddHost(panel, directChild);
        }

        private static Border AddHost(Panel panel, FrameworkElement refEl)
        {
            var border = new Border
            {
                Visibility = Visibility.Collapsed,
                Margin = refEl.Margin,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            Grid.SetRow(border, Grid.GetRow(refEl));
            Grid.SetColumn(border, Grid.GetColumn(refEl));
            Grid.SetRowSpan(border, Grid.GetRowSpan(refEl));
            Grid.SetColumnSpan(border, Grid.GetColumnSpan(refEl));

            int idx = panel.Children.IndexOf(refEl);
            panel.Children.Insert(idx < 0 ? panel.Children.Count : idx + 1, border);
            return border;
        }

        private static DependencyObject FindFirst(DependencyObject root, Func<DependencyObject, bool> predicate)
        {
            var stack = new Stack<DependencyObject>();
            stack.Push(root);
            int guard = 30000;

            while (stack.Count > 0 && --guard > 0)
            {
                DependencyObject node = stack.Pop();
                if (node != root && predicate(node))
                    return node;

                int count = VisualTreeHelper.GetChildrenCount(node);
                for (int i = count - 1; i >= 0; i--)
                {
                    DependencyObject child = VisualTreeHelper.GetChild(node, i);
                    if (child != null)
                        stack.Push(child);
                }
            }
            return null;
        }
    }

    internal sealed class EwNoesisPanel : IDisposable
    {
        private const double UnityToNmi = 1.0 / 27.559496;

        private static readonly Brush BrushBgInner = new SolidColorBrush(Color.FromArgb(255, 22, 25, 29));
        private static readonly Brush BrushCardBg = new SolidColorBrush(Color.FromArgb(255, 28, 31, 35));
        private static readonly Brush BrushCardBorder = new SolidColorBrush(Color.FromArgb(255, 58, 63, 70));
        private static readonly Brush BrushTrackBg = new SolidColorBrush(Color.FromArgb(255, 42, 46, 53));
        private static readonly Brush BrushBtnInactive = new SolidColorBrush(Color.FromArgb(255, 38, 42, 48));
        private static readonly Brush BrushBtnActive = new SolidColorBrush(Color.FromArgb(255, 216, 166, 77));
        private static readonly Brush BrushBtnActivePurple = new SolidColorBrush(Color.FromArgb(255, 168, 85, 247));
        private static readonly Brush BrushTextLight = new SolidColorBrush(Color.FromArgb(255, 228, 231, 236));
        private static readonly Brush BrushTextMuted = new SolidColorBrush(Color.FromArgb(255, 146, 152, 162));
        private static readonly Brush BrushTextAmber = new SolidColorBrush(Color.FromArgb(255, 216, 166, 77));
        private static readonly Brush BrushTextDark = new SolidColorBrush(Color.FromArgb(255, 18, 20, 23));
        private static readonly Brush BrushCyan = new SolidColorBrush(Color.FromArgb(255, 56, 189, 248));
        private static readonly Brush BrushTeal = new SolidColorBrush(Color.FromArgb(255, 45, 212, 191));
        private static readonly Brush BrushGreen = new SolidColorBrush(Color.FromArgb(255, 34, 197, 94));
        private static readonly Brush BrushRed = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68));
        private static readonly Brush BrushPurple = new SolidColorBrush(Color.FromArgb(255, 192, 132, 252));
        private static readonly Brush BrushTipBg = new SolidColorBrush(Color.FromArgb(245, 20, 23, 27));
        private static readonly Brush BrushTipBorder = new SolidColorBrush(Color.FromArgb(255, 74, 80, 90));
        private static readonly Brush BrushHitTransparent = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

        private readonly UnitStatusViewModel _ownerVm;
        private readonly ObjectBase _unit;
        private readonly List<Action> _refreshers = new List<Action>();
        private Action _refreshEmitterPower;

        private readonly TextBlock _policyBadgeText;
        private readonly Border _policyBadgeBorder;
        private readonly Button _resetFleetBtn;
        private readonly Button _crewToggle, _crewGroup, _crewUnlock;
        private readonly TextBlock _crewTip;
        private int _crewRevision;
        private readonly Button _profile3DBtn;
        private readonly Button _mapMasterBtn;

        private readonly TextBlock _emitterStatusPill;
        private readonly TextBlock _radarBaseRangeLabel;
        private readonly TextBlock _impactModePill;
        private readonly TextBlock _corridorValText;
        private readonly Border _corridorBarFill;
        private readonly TextBlock _flankValText;
        private readonly Border _flankBarFill;
        private readonly TextBlock _esmValText;
        private readonly Border _esmBarFill;
        private readonly TextBlock _btWarningText;

        private readonly Border _spectrumBadge;
        private readonly TextBlock _spectrumBadgeText;
        private readonly TextBlock _spectrumSourceText;
        private readonly TextBlock _receiverSummary;
        private readonly Button _lookThrough;
        private readonly Button _elint;
        private readonly Border _passiveInterceptCard;
        private readonly TextBlock _passiveInterceptText;
        private readonly TextBlock _passiveInterceptDetails;
        private readonly Button _passiveInterceptDetailsButton;
        private readonly List<(EwPassiveIntercepts.Contact Contact, bool Live)> _passiveIntercepts =
            new List<(EwPassiveIntercepts.Contact, bool)>();
        private readonly StringBuilder _passiveInterceptSummary = new StringBuilder();
        private readonly StringBuilder _passiveInterceptDetail = new StringBuilder();
        private readonly TextBlock _spectrumLossText;
        private readonly TextBlock _spectrumEmiText;
        private readonly TextBlock _spectrumDatalinkText;
        private readonly Border _spectrumDatalinkHost;
        private readonly Border _spectrumC2Host;
        private readonly TextBlock _spectrumC2Text, _spectrumC2Tip;
        private readonly StackPanel _eaMission;
        private readonly TextBlock _eaStatus;
        private readonly Button[] _eaButtons = new Button[3];
        private readonly TextBlock _dlTipTitleText;
        private readonly TextBlock _dlTipClearHdr;
        private readonly TextBlock _dlTipClearText;
        private readonly TextBlock _dlTipRelayHdr, _dlTipRelayText;
        private readonly TextBlock _dlTipDisruptedHdr;
        private readonly TextBlock _dlTipDisruptedText;
        private readonly TextBlock _dlTipUplinksText;
        private readonly TextBlock _dlTipEmptyText;

        private readonly List<LivePeerLinkRecord> _dlPeerScratch = new List<LivePeerLinkRecord>(16);
        private readonly List<LiveUplinkSummary> _dlUplinkScratch = new List<LiveUplinkSummary>(8);
        private readonly StringBuilder _dlTipSb = new StringBuilder(256);

        private static readonly Comparison<LivePeerLinkRecord> PeerLinkSortComparison = ComparePeerLinks;

        private readonly StackPanel _priorityBandRow;
        private readonly TextBlock _bandSearchVal;
        private readonly Border _bandSearchFill;
        private readonly TextBlock _bandFcVal;
        private readonly Border _bandFcFill;
        private readonly TextBlock _bandSeekerVal;
        private readonly Border _bandSeekerFill;
        private readonly Button _surgeBtn;
        private readonly TextBlock _thermalValText;
        private readonly Border _thermalBarFill;
        private readonly TextBlock _podSplitText;
        private readonly TextBlock _escortBubbleText;
        private readonly TextBlock _threatBandsText;
        private readonly TextBlock _airbornePowerTelemetryText;
        private readonly TextBlock _multiBeamStatusText;
        private readonly TextBlock _decmSalvoStatusText;

        private readonly RadarEwProfile _primaryProfile;
        private readonly string _primaryRadarName;
        private readonly float _baseSearchNm;
        private readonly bool _anySteerable;
        private readonly SensorSystemRadar _primarySearchRadar;
        private readonly SensorSystemECM _primaryNoiseJammer;
        private readonly SensorSystemECM _primaryDefensiveEcm;

        private double _lastStatusRefresh = -10.0;
        private bool _disposed;

        internal Grid Root { get; }

        internal EwNoesisPanel(UnitStatusViewModel ownerVm, ObjectBase unit)
        {
            _ownerVm = ownerVm;
            _unit = unit;
            AnalyzeUnitHardware(
                unit,
                out _primarySearchRadar,
                out _primaryRadarName,
                out _primaryProfile,
                out _baseSearchNm,
                out _anySteerable,
                out _primaryNoiseJammer,
                out _primaryDefensiveEcm);

            Root = new Grid { Margin = new Thickness(12f, 8f, 12f, 8f) };
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 0: Task Group Ship Roster
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 1: Header Strip
            Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1f, GridUnitType.Star) }); // Row 2: 2-Col Workspace
            Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Row 3: Fleet Default Footer

            // =====================================================================
            // ROW 0: Task Group Ship Roster (Vessels) or Airborne EW Quick-Roster (Aircraft)
            // =====================================================================
            var tgShips = new List<ObjectBase>(16);
            EwUnitStateManager.GetFormationShips(unit, tgShips, out string tgName);
            if (unit is Vessel && tgShips.Count >= 2)
            {
                Border tgCard = BuildTaskGroupRosterCard(tgName, tgShips);
                Grid.SetRow(tgCard, 0);
                Root.Children.Add(tgCard);
            }
            else if (unit is Aircraft || unit is Helicopter)
            {
                var airEwList = new List<ObjectBase>(16);
                EwUnitStateManager.GetAirborneEwQuickRoster(airEwList);
                if (airEwList.Count >= 2 || (airEwList.Count == 1 && _primaryNoiseJammer != null))
                {
                    Border airCard = BuildAirborneEwRosterCard(airEwList);
                    Grid.SetRow(airCard, 0);
                    Root.Children.Add(airCard);
                }
            }

            // =====================================================================
            // ROW 1: Compact Header Strip (Unit Hardware + Policy + Map Overlay)
            // =====================================================================
            var headerGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 8f) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var headerLeft = new StackPanel { Orientation = Orientation.Vertical };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 0f, 0f, 4f) };
            titleRow.Children.Add(new TextBlock
            {
                Text = unit.DisplayNameShort ?? "Unit",
                Foreground = BrushTextLight,
                FontSize = 14f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 8f, 0f)
            });

            string geomTag = _primaryProfile.Is3DPencilBeam
                ? $"3D Pencil {_primaryProfile.VerticalBeamWidthDeg:0.#}°"
                : $"2D Fan {_primaryProfile.VerticalBeamWidthDeg:0}°";
            var hwBadge = new Border
            {
                Background = BrushBtnInactive,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(2f),
                Padding = new Thickness(6f, 2f, 6f, 2f),
                Child = new TextBlock
                {
                    Text = $"{_primaryRadarName} · {FriendlyTierName(_primaryProfile.Tier)} · {geomTag}",
                    Foreground = BrushTextMuted,
                    FontSize = 11f
                }
            };
            titleRow.Children.Add(hwBadge);
            headerLeft.Children.Add(titleRow);

            var policyRow = new StackPanel { Orientation = Orientation.Horizontal };
            policyRow.Children.Add(new TextBlock
            {
                Text = "Policy: ",
                Foreground = BrushTextMuted,
                FontSize = 11f,
                VerticalAlignment = VerticalAlignment.Center
            });
            _policyBadgeText = new TextBlock { FontSize = 11f, FontWeight = FontWeights.SemiBold };
            _policyBadgeBorder = new Border
            {
                Background = BrushBtnInactive,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(2f),
                Padding = new Thickness(6f, 1f, 6f, 1f),
                Margin = new Thickness(0f, 0f, 8f, 0f),
                Child = _policyBadgeText
            };
            policyRow.Children.Add(_policyBadgeBorder);

            _resetFleetBtn = new Button
            {
                Content = "Reset to Fleet Policy",
                FontSize = 11f,
                Padding = new Thickness(6f, 1f, 6f, 1f),
                Background = BrushBtnInactive,
                Foreground = BrushCyan,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f)
            };
            _resetFleetBtn.Click += (s, e) =>
            {
                EwAutoCrewManager.ResetPolicy(_unit);
                EwUnitStateManager.ClearAllUnitOverrides(_unit);
                OnStateChanged();
            };
            AttachTooltip(_resetFleetBtn,
                "Reset to Fleet Policy",
                "Clears custom settings and crew locks. If Auto-EW is on, the crew resumes at its next decision.",
                "Scope: Returns to Fleet Default");
            policyRow.Children.Add(_resetFleetBtn);
            if (unit.IsPlayerObject && EwConfig.EnableAutoEwCrew && EwAutoCrewManager.IsEligibleUnit(unit))
            {
                _crewToggle = CrewButton("Auto-EW: OFF");
                _crewGroup = CrewButton("Apply Grp");
                _crewUnlock = CrewButton("Unlock");
                _crewToggle.Click += (s, e) =>
                {
                    if (EwAutoCrewManager.TryGetUnitView(_unit, out var view))
                        EwAutoCrewManager.SetUnitEnabled(_unit, !view.Enabled);
                    OnStateChanged();
                };
                _crewGroup.Click += (s, e) =>
                {
                    if (EwAutoCrewManager.TryGetUnitView(_unit, out var view))
                        EwAutoCrewManager.SetGroupEnabled(_unit, view.Enabled);
                    OnStateChanged();
                };
                _crewUnlock.Click += (s, e) =>
                {
                    EwAutoCrewManager.ClearManualLocks(_unit);
                    OnStateChanged();
                };
                _crewTip = new TextBlock { Foreground = BrushTextLight, FontSize = 11f,
                    MaxWidth = 280f, TextWrapping = TextWrapping.Wrap };
                ToolTipService.SetToolTip(_crewToggle, new Border
                {
                    Child = _crewTip, Background = BrushTipBg, BorderBrush = BrushTipBorder,
                    BorderThickness = new Thickness(1f), Padding = new Thickness(8f)
                });
                ToolTipService.SetShowDuration(_crewToggle, int.MaxValue);
                AttachTooltip(_crewGroup, "Apply Auto-EW to group",
                    "Copy this unit's ON or OFF setting to eligible player units in this formation.", "");
                AttachTooltip(_crewUnlock, "Release manual controls",
                    "Let the crew manage all controls again at its next review.", "");
                policyRow.Children.Add(_crewToggle);
                policyRow.Children.Add(_crewGroup);
                policyRow.Children.Add(_crewUnlock);
            }
            // Let the policy row use the entire header width below the hardware and map buttons.
            headerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            headerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(policyRow, 1);
            Grid.SetColumnSpan(policyRow, 2);
            headerGrid.Children.Add(policyRow);
            Grid.SetColumn(headerLeft, 0);
            headerGrid.Children.Add(headerLeft);

            var headerRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _profile3DBtn = new Button
            {
                Content = "3D Profile",
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(9f, 5f, 9f, 5f),
                Margin = new Thickness(0f, 0f, 6f, 0f),
                VerticalAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1f)
            };
            _profile3DBtn.Click += (s, e) =>
            {
                Ew3DProfileWindow.IsOpen = !Ew3DProfileWindow.IsOpen;
                EwUnitStateManager.NotifyMapOverlayChanged();
            };
            AttachTooltip(_profile3DBtn,
                "3D EW Elevation Profile (Pop-Out)",
                "Opens a compact side-view elevation window for the currently selected unit (Friendly on right, Enemy on left), showing 3D Pencil look-under vs. 2D Fan, up to 3 active beams/jammers, Escort Bubble, and Overhead Cone of Silence.",
                "Takes zero space in this tab when closed");
            headerRight.Children.Add(_profile3DBtn);
            _elint = MakeSegmentedButton("ELINT", () => EwElintWindow.Toggle(_unit), "Electronic intelligence",
                "Open live emitter reports and radar warnings for the selected unit.");
            _elint.Margin = new Thickness(0f, 0f, 6f, 0f);
            headerRight.Children.Add(_elint);

            _mapMasterBtn = new Button
            {
                Content = "Map Overlay: ON",
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(10f, 5f, 10f, 5f),
                VerticalAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1f)
            };
            _mapMasterBtn.Click += (s, e) =>
            {
                EwConfig.EnableMapOverlay = !EwConfig.EnableMapOverlay;
                EwUnitStateManager.NotifyMapOverlayChanged();
            };
            AttachTooltip(_mapMasterBtn,
                "Toggle Tactical Map EW Overlay",
                "Shows or hides radar envelopes, Burn-Through spotlight wedges, enemy passive ESM exposure rings, and active jammer beams directly on the tactical map.",
                "Shortcut: Alt+E or EW MAP button on screen");
            headerRight.Children.Add(_mapMasterBtn);

            Grid.SetColumn(headerRight, 1);
            headerGrid.Children.Add(headerRight);

            var headerWrap = new Border
            {
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                Margin = new Thickness(0f, 0f, 0f, 8f),
                Child = headerGrid
            };
            Grid.SetRow(headerWrap, 1);
            Root.Children.Add(headerWrap);

            // =====================================================================
            // ROW 2: 2-Column Tactical Workspace (7* Left | 5* Right)
            // =====================================================================
            var workspaceGrid = new Grid();
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7f, GridUnitType.Star) });
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10f, GridUnitType.Pixel) });
            workspaceGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Star) });

            // --- LEFT COLUMN: Emitter Power + Radar Posture + Live Impact + Spectrum ---
            var leftCol = new StackPanel { Orientation = Orientation.Vertical };

            // Option 1: Emitter Power Card (EMCON | Air Radar | Surface + Individual Chips)
            leftCol.Children.Add(BuildEmitterPowerCard(out _emitterStatusPill));

            var radarHeaderGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            radarHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            radarHeaderGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var radarHdrTitle = MakeSectionHeader("RADAR EMISSION POSTURE");
            radarHdrTitle.Margin = new Thickness(0f);
            Grid.SetColumn(radarHdrTitle, 0);
            radarHeaderGrid.Children.Add(radarHdrTitle);
            _radarBaseRangeLabel = new TextBlock
            {
                Text = _baseSearchNm > 0.5f ? $"Active Max: {_baseSearchNm:0} nm" : "No Search Radar",
                Foreground = BrushTextMuted,
                FontSize = 11f,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_radarBaseRangeLabel, 1);
            radarHeaderGrid.Children.Add(_radarBaseRangeLabel);
            leftCol.Children.Add(radarHeaderGrid);

            // 3-Button Row: Stealth | Balanced | Burn-Through (button-only, tooltips on hover)
            var postureGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 8f) };
            postureGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            postureGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            postureGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            postureGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            postureGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            Button stealthBtn = MakePostureButton(
                "Stealth",
                RadarEnergyMode.Lpi,
                BrushTeal,
                "Stealth Emissions (Low Detectability)",
                _anySteerable
                    ? "Reduces radiated power and spreads spectrum energy so enemy passive ESM and RWR struggle to detect your unit."
                    : "LOCKED: Mechanical rotating dishes cannot modulate waveform power for stealth emissions.",
                _anySteerable ? "Radar Range: -22% · Enemy ESM Risk: -70%" : "Requires Phased Array (PESA/AESA)");
            Grid.SetColumn(stealthBtn, 0);
            postureGrid.Children.Add(stealthBtn);

            Button balancedBtn = MakePostureButton(
                "Balanced",
                RadarEnergyMode.Balanced,
                BrushCyan,
                "Balanced Search (360° Standard)",
                "Normal full-horizon air and surface search with standard jamming resistance and passive signature.",
                "Corridor: 100% · Flanks: 100% · ESM: 100%");
            Grid.SetColumn(balancedBtn, 2);
            postureGrid.Children.Add(balancedBtn);

            Button burnBtn = MakePostureButton(
                "Burn-Through",
                RadarEnergyMode.BurnThrough,
                BrushTextAmber,
                "Burn-Through (Sector Dwell)",
                _anySteerable
                    ? "Concentrates array beam time into the hostile jamming corridor to push through noise, starving off-axis flanks and broadcasting loudly to enemy passive receivers."
                    : "LOCKED: Mechanical rotating dishes cannot electronically pause or dwell on a jamming bearing.",
                _anySteerable ? "Corridor: +34% · Flanks: -30% · Enemy ESM: +50%" : "Requires Phased Array (PESA/AESA)");
            Grid.SetColumn(burnBtn, 4);
            postureGrid.Children.Add(burnBtn);
            leftCol.Children.Add(postureGrid);

            // Live Radar & Signature Impact Card
            var impactStack = new StackPanel { Orientation = Orientation.Vertical };
            var impactHdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            impactHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            impactHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var impactTitle = new TextBlock { Text = "Live Radar & Signature Impact", Foreground = BrushTextLight, FontSize = 11f, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(impactTitle, 0);
            impactHdr.Children.Add(impactTitle);
            _impactModePill = new TextBlock { Foreground = BrushTextMuted, FontSize = 11f };
            Grid.SetColumn(_impactModePill, 1);
            impactHdr.Children.Add(_impactModePill);
            impactStack.Children.Add(impactHdr);

            impactStack.Children.Add(MakeBarRow("Jammed Corridor Detection", out _corridorValText, out _corridorBarFill));
            impactStack.Children.Add(MakeBarRow("Off-Axis Flank Search", out _flankValText, out _flankBarFill));
            impactStack.Children.Add(MakeBarRow("Enemy Passive ESM Risk", out _esmValText, out _esmBarFill));

            _btWarningText = new TextBlock
            {
                Foreground = BrushTextAmber,
                FontSize = 10.5f,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0f, 4f, 0f, 0f),
                Visibility = Visibility.Collapsed
            };
            impactStack.Children.Add(_btWarningText);
            leftCol.Children.Add(MakeCard(impactStack, marginBottom: 8f));

            // Incoming Spectrum Picture Card
            var specStack = new StackPanel { Orientation = Orientation.Vertical };
            var specHdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            specHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            specHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var specTitle = new TextBlock { Text = "Incoming Spectrum Picture", Foreground = BrushTextLight, FontSize = 11f, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(specTitle, 0);
            specHdr.Children.Add(specTitle);

            _spectrumBadgeText = new TextBlock { FontSize = 10.5f, FontWeight = FontWeights.Bold, Foreground = BrushTextDark };
            _spectrumBadge = new Border
            {
                CornerRadius = new CornerRadius(2f),
                Padding = new Thickness(6f, 2f, 6f, 2f),
                Child = _spectrumBadgeText
            };
            Grid.SetColumn(_spectrumBadge, 1);
            specHdr.Children.Add(_spectrumBadge);
            specStack.Children.Add(specHdr);

            _spectrumSourceText = new TextBlock { Foreground = BrushTextMuted, FontSize = 11f, Margin = new Thickness(0f, 0f, 0f, 2f) };
            _spectrumLossText = new TextBlock { Foreground = BrushTextLight, FontSize = 11f, Margin = new Thickness(0f, 0f, 0f, 2f) };
            _spectrumEmiText = new TextBlock { Foreground = BrushTextMuted, FontSize = 11f, Margin = new Thickness(0f, 0f, 0f, 2f) };
            _spectrumDatalinkText = new TextBlock { Foreground = BrushTextMuted, FontSize = 11f, TextWrapping = TextWrapping.Wrap };
            _spectrumDatalinkHost = new Border
            {
                Background = BrushHitTransparent,
                Padding = new Thickness(0f, 1f, 0f, 1f),
                Child = _spectrumDatalinkText
            };

            _dlTipTitleText = new TextBlock
            {
                Foreground = BrushTextLight,
                FontSize = 11.5f,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0f, 0f, 0f, 4f),
                TextWrapping = TextWrapping.Wrap
            };
            _dlTipClearHdr = new TextBlock
            {
                Text = "DIRECT CLEAR:",
                Foreground = BrushGreen,
                FontSize = 10f,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0f, 2f, 0f, 1f),
                Visibility = Visibility.Collapsed
            };
            _dlTipClearText = new TextBlock
            {
                Foreground = BrushTextLight,
                FontSize = 10.5f,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            _dlTipDisruptedHdr = new TextBlock
            {
                Text = "DISRUPTED:",
                Foreground = BrushRed,
                FontSize = 10f,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0f, 5f, 0f, 1f),
                Visibility = Visibility.Collapsed
            };
            _dlTipDisruptedText = new TextBlock
            {
                Foreground = BrushTextAmber,
                FontSize = 10.5f,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            _dlTipUplinksText = new TextBlock
            {
                Foreground = BrushTextAmber,
                FontSize = 10.5f,
                Margin = new Thickness(0f, 5f, 0f, 0f),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            _dlTipEmptyText = new TextBlock
            {
                Text = "No peers evaluated.",
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };

            var dlTipStack = new StackPanel { Orientation = Orientation.Vertical, MaxWidth = 340f };
            dlTipStack.Children.Add(_dlTipTitleText);
            dlTipStack.Children.Add(_dlTipClearHdr);
            dlTipStack.Children.Add(_dlTipClearText);
            _dlTipRelayHdr = new TextBlock { Text = "RELAYED (1-HOP):", Foreground = BrushCyan, FontSize = 10f,
                FontWeight = FontWeights.Bold, Margin = new Thickness(0f, 5f, 0f, 1f), Visibility = Visibility.Collapsed };
            _dlTipRelayText = new TextBlock { Foreground = BrushTextLight, FontSize = 10.5f,
                TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            dlTipStack.Children.Add(_dlTipRelayHdr);
            dlTipStack.Children.Add(_dlTipRelayText);
            dlTipStack.Children.Add(_dlTipDisruptedHdr);
            dlTipStack.Children.Add(_dlTipDisruptedText);
            dlTipStack.Children.Add(_dlTipUplinksText);
            dlTipStack.Children.Add(_dlTipEmptyText);
            var dlTipBorder = new Border
            {
                Background = BrushTipBg,
                BorderBrush = BrushTipBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(3f),
                Padding = new Thickness(8f, 6f, 8f, 6f),
                Child = dlTipStack
            };
            ToolTipService.SetToolTip(_spectrumDatalinkHost, dlTipBorder);
            ToolTipService.SetShowDuration(_spectrumDatalinkHost, int.MaxValue);

            specStack.Children.Add(_spectrumSourceText);
            specStack.Children.Add(_spectrumLossText);
            specStack.Children.Add(_spectrumEmiText);
            specStack.Children.Add(_spectrumDatalinkHost);
            _spectrumC2Text = new TextBlock { Foreground = BrushTextDark, FontSize = 11f, FontWeight = FontWeights.Bold };
            _spectrumC2Tip = new TextBlock { Foreground = BrushTextLight, FontSize = 11f };
            _spectrumC2Host = new Border
            {
                Visibility = Visibility.Collapsed, Padding = new Thickness(5f, 2f, 5f, 2f),
                Margin = new Thickness(0f, 3f, 0f, 0f), CornerRadius = new CornerRadius(3f), Child = _spectrumC2Text
            };
            ToolTipService.SetToolTip(_spectrumC2Host, new Border
            {
                Background = BrushBtnInactive, Padding = new Thickness(8f), Child = _spectrumC2Tip
            });
            specStack.Children.Add(_spectrumC2Host);

            bool isPlayerAircraft = unit is Aircraft acUnitCheck && acUnitCheck._taskforce == Globals._playerTaskforce;
            bool isOffensiveEwAircraft = isPlayerAircraft && EwRacetrackManager.IsEwAutoRacetrackEligible((Aircraft)unit);
            bool showRacetrackCard = EwConfig.EnableRacetrackOrbit && isPlayerAircraft;
            bool showShotCallerCard = EwConfig.EnableCooperativeShotCaller && EwShotCallerManager.IsGroupShotCallerEligible(unit);
            bool showCounterArmCard = EwConfig.EnableCounterArmDoctrine && EwCounterArmManager.IsEligibleUnit(unit);
            bool mountRacetrackInRightCol = showRacetrackCard && !isOffensiveEwAircraft;
            bool mountRacetrackInLeftCol = showRacetrackCard && isOffensiveEwAircraft;

            leftCol.Children.Add(MakeCard(specStack, marginBottom: 8f));

            var passiveStack = new StackPanel();
            passiveStack.Children.Add(new TextBlock
            {
                Text = "Passive intercepts", Foreground = BrushTextLight, FontSize = 11f,
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0f, 0f, 0f, 4f)
            });
            _receiverSummary = new TextBlock
            {
                Foreground = BrushTextLight, FontSize = 11f, TextWrapping = TextWrapping.Wrap
            };
            AttachTooltip(_receiverSummary, "Live electronic reports",
                "Shows receiver tier, lowest current look-through across monitored bands and live warning counts.",
                "Open ELINT beside 3D Profile for individual reports.");
            _lookThrough = MakeSegmentedButton("Look-through", () =>
            {
                EwReceiverModel.Toggle(_unit);
                RefreshPassiveIntercepts();
            }, "Look-through", "Continuous keeps jamming uninterrupted. Auto briefly pauses SPEAR jamming to listen. Wideband receivers use automatic processing.");
            _lookThrough.HorizontalAlignment = HorizontalAlignment.Left;
            passiveStack.Children.Add(_receiverSummary);
            passiveStack.Children.Add(_lookThrough);
            _passiveInterceptText = new TextBlock
            {
                Foreground = BrushTextLight, FontSize = 11f, TextWrapping = TextWrapping.Wrap
            };
            _passiveInterceptDetails = new TextBlock
            {
                Foreground = BrushTextMuted, FontSize = 10.5f, TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };
            _passiveInterceptDetailsButton = MakeSegmentedButton("Intercept details", () =>
            {
                _passiveInterceptDetails.Visibility = _passiveInterceptDetails.Visibility == Visibility.Visible
                    ? Visibility.Collapsed : Visibility.Visible;
            }, "Intercept details", "Shows the observation progress for each displayed jammer.");
            _passiveInterceptDetailsButton.HorizontalAlignment = HorizontalAlignment.Left;
            passiveStack.Children.Add(_passiveInterceptText);
            passiveStack.Children.Add(_passiveInterceptDetailsButton);
            passiveStack.Children.Add(_passiveInterceptDetails);
            _passiveInterceptCard = MakeCard(passiveStack, marginBottom: (mountRacetrackInLeftCol || showShotCallerCard || showCounterArmCard) ? 8f : 0f);
            leftCol.Children.Add(_passiveInterceptCard);

            if (mountRacetrackInLeftCol && unit is Aircraft acLeftUnit)
            {
                leftCol.Children.Add(BuildRacetrackSection(acLeftUnit, marginBottom: (showShotCallerCard || showCounterArmCard) ? 8f : 0f));
            }

            if (showShotCallerCard)
            {
                leftCol.Children.Add(BuildShotCallerSection(unit, marginBottom: showCounterArmCard ? 8f : 0f));
            }

            if (showCounterArmCard)
            {
                leftCol.Children.Add(BuildCounterArmSection(unit, marginBottom: 0f));
            }

            var leftScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = leftCol
            };
            Grid.SetColumn(leftScroll, 0);
            workspaceGrid.Children.Add(leftScroll);

            // --- RIGHT COLUMN: Jammer Power Split + Tactical Map Layers ---
            var rightCol = new StackPanel { Orientation = Orientation.Vertical };

            // Jammer Power Split Header
            var jamHdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            jamHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            jamHdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var jamHdrTitle = MakeSectionHeader("JAMMER POWER SPLIT");
            jamHdrTitle.Margin = new Thickness(0f);
            Grid.SetColumn(jamHdrTitle, 0);
            jamHdrGrid.Children.Add(jamHdrTitle);

            string jamRole = _primaryNoiseJammer != null
                ? (_primaryNoiseJammer._ecm._ep._type == ECMParameters.ECMType.Offensive ||
                   _primaryNoiseJammer._ecm._ep._type == ECMParameters.ECMType.Universal
                    ? "Standoff"
                    : "Self-Screen")
                : (_primaryDefensiveEcm != null ? "Defensive ECM" : "ESM Only");
            var jamRoleBadge = new Border
            {
                Background = BrushBtnInactive,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(2f),
                Padding = new Thickness(5f, 1f, 5f, 1f),
                Child = new TextBlock { Text = jamRole, Foreground = BrushTextMuted, FontSize = 10.5f }
            };
            Grid.SetColumn(jamRoleBadge, 1);
            jamHdrGrid.Children.Add(jamRoleBadge);
            rightCol.Children.Add(jamHdrGrid);

            var jamStack = new StackPanel { Orientation = Orientation.Vertical };
            if (_primaryNoiseJammer == null && _primaryDefensiveEcm == null)
            {
                jamStack.Children.Add(new TextBlock
                {
                    Text = "Passive ESM receiver only — no active noise or defensive jammer mounted on this unit.",
                    Foreground = BrushTextMuted,
                    FontSize = 11f,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            else if (_primaryNoiseJammer == null && _primaryDefensiveEcm != null)
            {
                jamStack.Children.Add(BuildDecmInfoBlock(_primaryDefensiveEcm, compact: false));
                _decmSalvoStatusText = new TextBlock
                {
                    Foreground = BrushTextMuted,
                    FontSize = 10.5f,
                    Margin = new Thickness(0f, 5f, 0f, 0f)
                };
                jamStack.Children.Add(_decmSalvoStatusText);
            }
            else
            {
                ECMParameters ep = _primaryNoiseJammer._ecm._ep;
                CachedEcmMeta ecmMeta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                EcmEwProfile ecmProfile = ecmMeta != null ? ecmMeta.Profile : new EcmEwProfile(EcmArchitecture.Barrage, 1);
                int totalBands = Math.Max(1, ep._frequencies != null ? ep._frequencies.Count : 3);

                EscortAndSurgeMath.GetSurgeThermalProfile(ecmProfile.Architecture, out float sDur, out float cDur, out float oThrottle);
                string archTag = ecmProfile.Architecture switch
                {
                    EcmArchitecture.Barrage => $"Tube Barrage (~{sDur:0}s Surge)",
                    EcmArchitecture.MultiBeamAESA => $"GaN AESA (~{sDur:0}s Surge)",
                    EcmArchitecture.Deceptive => $"Deceptive (~{sDur:0}s Surge)",
                    _ => $"Spot (~{sDur:0}s Surge)"
                };
                string jamDisplayTitle = _primaryNoiseJammer.DisplayName.Value ?? ep._systemName ?? "Jammer";
                jamStack.Children.Add(new TextBlock
                {
                    Text = $"{jamDisplayTitle} · {archTag}",
                    Foreground = BrushTextLight,
                    FontSize = 11.5f,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0f, 0f, 0f, 6f)
                });

                _eaMission = new StackPanel { Orientation = Orientation.Vertical, Visibility = Visibility.Collapsed };
                _eaMission.Children.Add(new TextBlock
                {
                    Text = "EA MISSION MODE", FontWeight = FontWeights.Bold, FontSize = 10.5f, Foreground = BrushTextMuted
                });
                var modeRow = new Grid { Margin = new Thickness(0f, 3f, 0f, 3f) };
                AddModeButton(modeRow, "C2 Attack", AirborneEaMode.C2Attack, 0);
                AddModeButton(modeRow, "Hybrid", AirborneEaMode.Hybrid, 1);
                AddModeButton(modeRow, "Radar EA", AirborneEaMode.RadarEa, 2);
                _eaMission.Children.Add(modeRow);
                _eaStatus = new TextBlock
                {
                    FontSize = 10f, Foreground = BrushTextLight, Margin = new Thickness(0f, 0f, 0f, 6f),
                    TextWrapping = TextWrapping.Wrap
                };
                _eaMission.Children.Add(_eaStatus);
                jamStack.Children.Add(_eaMission);

                // Phase 5: 3-Way Pod Strategy (Auto Split | Full Corridor | Eco Loiter)
                bool isAirborneHost = _unit is Aircraft || _unit is Helicopter;
                bool isOffOrUniStrat = ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal;
                if (isOffOrUniStrat && (isAirborneHost || ecmProfile.Architecture == EcmArchitecture.MultiBeamAESA))
                {
                    var stratGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
                    stratGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                    stratGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                    stratGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                    if (isAirborneHost)
                    {
                        stratGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                        stratGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                    }

                    Button bAutoSplit = MakePodStrategyButton("Auto Split", AirbornePodStrategy.AutoSplit, BrushCyan,
                        "Pod Strategy: Auto Split",
                        "Automatically allocates spare pods or Multi-Beam AESA virtual beams to off-axis SAM/FCR threats while holding the primary corridor.",
                        "Balanced fuel & multi-threat coverage");
                    Grid.SetColumn(bAutoSplit, 0);
                    stratGrid.Children.Add(bAutoSplit);

                    Button bFullCorr = MakePodStrategyButton("Full Corridor", AirbornePodStrategy.FullCorridor, BrushBtnActivePurple,
                        "Pod Strategy: Full Corridor",
                        "Locks all pods and beams onto the primary target bearing for maximum burn-through suppression.",
                        "100% single-corridor power");
                    Grid.SetColumn(bFullCorr, 2);
                    stratGrid.Children.Add(bFullCorr);

                    if (isAirborneHost)
                    {
                        Button bEco = MakePodStrategyButton("Eco Loiter", AirbornePodStrategy.EcoLoiter, BrushTeal,
                            "Pod Strategy: Eco Loiter",
                            "Throttles jammer output to 65% to minimize pod drag (+3% fuel) and shrink passive ESM exposure during long patrols.",
                            "65% Power · +3% Fuel · Quieter ESM");
                        Grid.SetColumn(bEco, 4);
                        stratGrid.Children.Add(bEco);
                    }

                    jamStack.Children.Add(stratGrid);
                }

                // Wide Coverage | Focused Band buttons
                var jamModeGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
                jamModeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                jamModeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
                jamModeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

                float wideFactor = EwPhysicsMath.ComputeBandPowerFactor(totalBands, in ecmProfile, JammerEnergyMode.Wide, isFocusedBand: false);
                float focusHigh = EwPhysicsMath.ComputeBandPowerFactor(totalBands, in ecmProfile, JammerEnergyMode.Spot, isFocusedBand: true);
                float focusLow = EwPhysicsMath.ComputeBandPowerFactor(totalBands, in ecmProfile, JammerEnergyMode.Spot, isFocusedBand: false);

                Button wideBtn = MakeJamModeButton(
                    "Wide Coverage",
                    JammerEnergyMode.Wide,
                    BrushCyan,
                    "Wide Coverage (All Bands)",
                    "Splits jammer transmitter power evenly across Search, Fire Control, and Missile Seeker bands at the same time.",
                    $"Power per band: ~{wideFactor * 100f:0}% everywhere");
                Grid.SetColumn(wideBtn, 0);
                jamModeGrid.Children.Add(wideBtn);

                Button focusBtn = MakeJamModeButton(
                    "Focused Band",
                    JammerEnergyMode.Spot,
                    BrushBtnActivePurple,
                    "Focused Band (Concentrated Power)",
                    "Dumps 2.2x concentrated power into your chosen priority band to defeat tough radars/seekers, dropping other bands to 25% residual.",
                    $"Priority Band: {focusHigh * 100f:0}% · Other Bands: {focusLow * 100f:0}%");
                Grid.SetColumn(focusBtn, 2);
                jamModeGrid.Children.Add(focusBtn);
                jamStack.Children.Add(jamModeGrid);

                // Priority Band Selector (only shown when Focused Band is active)
                _priorityBandRow = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 6f) };
                _priorityBandRow.Children.Add(new TextBlock
                {
                    Text = "Priority Band:",
                    Foreground = BrushTextMuted,
                    FontSize = 10.5f,
                    Margin = new Thickness(0f, 0f, 0f, 3f)
                });
                var priGrid = new Grid();
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                priGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

                Button bAuto = MakeFocusBandButton("Auto", JammerFocusBand.Auto, "Priority: Auto-Threat Sensing", "Automatically detects live enemy radar bands painting your package (SAM Fire Control / Seekers first, then Search) and splits multi-pod capacity across them.");
                Grid.SetColumn(bAuto, 0);
                priGrid.Children.Add(bAuto);

                Button bSearch = MakeFocusBandButton("Search", JammerFocusBand.AirSearch, "Priority: Air Search (VHF/UHF/L/S)", "Concentrates jammer power against long-range early warning & air search radars.");
                Grid.SetColumn(bSearch, 2);
                priGrid.Children.Add(bSearch);

                Button bFc = MakeFocusBandButton("Fire Ctrl", JammerFocusBand.FireControl, "Priority: Fire Control (C/X)", "Concentrates jammer power against ship & SAM fire-control tracking radars.");
                Grid.SetColumn(bFc, 4);
                priGrid.Children.Add(bFc);

                Button bSeeker = MakeFocusBandButton("Seekers", JammerFocusBand.MissileSeekers, "Priority: Missile Seekers (X/Ku/K/Ka)", "Concentrates jammer power against incoming active radar missile seekers.");
                Grid.SetColumn(bSeeker, 6);
                priGrid.Children.Add(bSeeker);

                _priorityBandRow.Children.Add(priGrid);
                jamStack.Children.Add(_priorityBandRow);

                // Band Power Bars
                var bandBarsWrap = new Border
                {
                    BorderBrush = BrushCardBorder,
                    BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                    Padding = new Thickness(0f, 6f, 0f, 0f)
                };
                var bandBarsStack = new StackPanel { Orientation = Orientation.Vertical };
                bandBarsStack.Children.Add(MakeBarRow("Air Search (Low/Mid)", out _bandSearchVal, out _bandSearchFill, barHeight: 5f));
                bandBarsStack.Children.Add(MakeBarRow("Fire Control (High)", out _bandFcVal, out _bandFcFill, barHeight: 5f));
                bandBarsStack.Children.Add(MakeBarRow("Missile Seekers (Ku/X)", out _bandSeekerVal, out _bandSeekerFill, barHeight: 5f));
                bandBarsWrap.Child = bandBarsStack;
                jamStack.Children.Add(bandBarsWrap);

                // Phase 3: Jammer Surge & Thermal Gauge
                var surgeWrap = new Border
                {
                    BorderBrush = BrushCardBorder,
                    BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                    Margin = new Thickness(0f, 4f, 0f, 0f),
                    Padding = new Thickness(0f, 6f, 0f, 0f)
                };
                var surgeGrid = new Grid();
                surgeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                surgeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8f, GridUnitType.Pixel) });
                surgeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

                _surgeBtn = new Button
                {
                    Content = "SURGE: OFF",
                    FontSize = 10.5f,
                    MinWidth = 102f,
                    Padding = new Thickness(6f, 4f, 6f, 4f),
                    BorderThickness = new Thickness(1f),
                    VerticalAlignment = VerticalAlignment.Center
                };
                _surgeBtn.Click += (s, e) =>
                {
                    EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.Surge);
                    EwMultiPodAndSurgeManager.TogglePlayerSurge(_unit);
                    RefreshSurgeAndEscortReadout();
                };
                AttachTooltip(
                    _surgeBtn,
                    $"Jammer Surge Overdrive (~{sDur:0}s)",
                    $"Overdrives transmitter duty cycle for +85% jamming power and +20% missile deception rate. Builds thermal heat up to 100% (~{sDur:0}s), then automatically steps down to {oThrottle * 100f:0}% cooling throttle (~{cDur:0}s) until heat drops to 35%.",
                    "Cost: +36% Enemy ESM Detection Range · Requires active jamming");
                Grid.SetColumn(_surgeBtn, 0);
                surgeGrid.Children.Add(_surgeBtn);

                var thermalCol = MakeBarRow($"Thermal Load (~{sDur:0}s)", out _thermalValText, out _thermalBarFill, barHeight: 6f);
                thermalCol.Margin = new Thickness(0f);
                var thermalHitWrap = new Border
                {
                    Background = new SolidColorBrush(Noesis.Color.FromArgb(1, 0, 0, 0)),
                    Padding = new Thickness(2f, 1f, 2f, 1f),
                    Child = thermalCol
                };
                AttachTooltip(
                    thermalHitWrap,
                    $"Jammer Thermal Load (~{sDur:0}s Overdrive)",
                    $"Tracks transmitter heat during Jammer Surge (0% -> 100% over ~{sDur:0}s). At 100%, the jammer automatically throttles down to {oThrottle * 100f:0}% cooling mode until heat drops below 35% (~{cDur:0}s).",
                    "Hover over SURGE button for overdrive stats");
                Grid.SetColumn(thermalHitWrap, 2);
                surgeGrid.Children.Add(thermalHitWrap);
                surgeWrap.Child = surgeGrid;
                jamStack.Children.Add(surgeWrap);

                // Phase 3: Multi-Pod & Escort Bubble Readout
                bool isOffOrUni = ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal;
                if (isOffOrUni)
                {
                    var escortInfoWrap = new Border
                    {
                        BorderBrush = BrushCardBorder,
                        BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                        Margin = new Thickness(0f, 6f, 0f, 0f),
                        Padding = new Thickness(0f, 5f, 0f, 0f)
                    };
                    var escortInfoStack = new StackPanel { Orientation = Orientation.Vertical };
                    _podSplitText = new TextBlock { Foreground = BrushTextLight, FontSize = 10.5f, Margin = new Thickness(0f, 0f, 0f, 2f) };
                    _multiBeamStatusText = new TextBlock { Foreground = BrushCyan, FontSize = 10.5f, Margin = new Thickness(0f, 0f, 0f, 2f), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
                    _escortBubbleText = new TextBlock { Foreground = BrushCyan, FontSize = 10.5f, Margin = new Thickness(0f, 0f, 0f, 2f) };
                    _threatBandsText = new TextBlock { Foreground = BrushTextMuted, FontSize = 10f, TextWrapping = TextWrapping.Wrap };
                    _airbornePowerTelemetryText = new TextBlock { Foreground = BrushTextMuted, FontSize = 10f, Margin = new Thickness(0f, 3f, 0f, 0f), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
                    AttachTooltip(
                        _airbornePowerTelemetryText,
                        "Airborne EW Power, Cooling & Bank Masking",
                        "RAT & Fuel:\nAirspeed spins pod turbines (75% <= 180 kt, 100% >= 350 kt); active pod drag increases fuel burn (+3% Eco, +8-12% normal, +22-25% Surge).\n\n" +
                        "Alt Cool:\nHigh altitude cools transmitters faster (+25% >= 25k ft); low altitude heats faster (-10% <= 5k ft).\n\n" +
                        "Electrical Bus:\n• Quiet Bus (Radar OFF): Cooler/longer Surge (-15% heat, +15% cool).\n• Shared Bus (Radar ON): Faster heat (+25%), slower cool (-10%), Burn-Through capped.\n• Heavy APU (Large airframes): Always cool with no radar-sharing penalty.\n\n" +
                        "Wing Bank:\nHard turns (> 35° roll) shadow the raised-wing side by -6 to -12 dB and recover wings-level.",
                        "Live Airborne EW Telemetry",
                        maxWidth: 340f);
                    escortInfoStack.Children.Add(_podSplitText);
                    escortInfoStack.Children.Add(_multiBeamStatusText);
                    escortInfoStack.Children.Add(_escortBubbleText);
                    escortInfoStack.Children.Add(_threatBandsText);
                    escortInfoStack.Children.Add(_airbornePowerTelemetryText);
                    escortInfoWrap.Child = escortInfoStack;
                    jamStack.Children.Add(escortInfoWrap);
                }

                if (_primaryDefensiveEcm != null)
                {
                    var decmStack = new StackPanel { Orientation = Orientation.Vertical };
                    decmStack.Children.Add(BuildDecmInfoBlock(_primaryDefensiveEcm, compact: true));
                    _decmSalvoStatusText = new TextBlock
                    {
                        Foreground = BrushTextMuted,
                        FontSize = 10f,
                        Margin = new Thickness(0f, 4f, 0f, 0f)
                    };
                    decmStack.Children.Add(_decmSalvoStatusText);
                    var decmSep = new Border
                    {
                        BorderBrush = BrushCardBorder,
                        BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                        Margin = new Thickness(0f, 6f, 0f, 0f),
                        Padding = new Thickness(0f, 6f, 0f, 0f),
                        Child = decmStack
                    };
                    jamStack.Children.Add(decmSep);
                }

                _refreshers.Add(() =>
                {
                    JammerEnergyMode jm = EwUnitStateManager.GetEffectiveJammerMode(_unit);
                    JammerFocusBand fb = EwUnitStateManager.GetEffectiveJammerFocusBand(_unit);
                    _priorityBandRow.Visibility = jm == JammerEnergyMode.Spot ? Visibility.Visible : Visibility.Collapsed;

                    bool hasAutoState = EwMultiPodAndSurgeManager.GetPodAndEscortSummary(_unit, out UnitPodAndSurgeState pSt);
                    bool autoSearch = fb == JammerFocusBand.Auto && hasAutoState &&
                        ((pSt.FocusedBandMask & ((1u << (int)Globals.Frequency.VHF_Band) | (1u << (int)Globals.Frequency.UHF_Band) | (1u << (int)Globals.Frequency.L_Band) | (1u << (int)Globals.Frequency.S_Band))) != 0u);
                    bool autoFc = fb == JammerFocusBand.Auto && hasAutoState &&
                        ((pSt.FocusedBandMask & ((1u << (int)Globals.Frequency.C_Band) | (1u << (int)Globals.Frequency.X_Band))) != 0u);
                    bool autoSeeker = fb == JammerFocusBand.Auto && hasAutoState &&
                        ((pSt.FocusedBandMask & ((1u << (int)Globals.Frequency.X_Band) | (1u << (int)Globals.Frequency.Ku_Band) | (1u << (int)Globals.Frequency.K_Band) | (1u << (int)Globals.Frequency.Ka_Band))) != 0u);

                    int simBands = hasAutoState ? Math.Max(ecmProfile.SimultaneousBands, pSt.CombinedSimultaneousBands) : ecmProfile.SimultaneousBands;
                    int corrPods = hasAutoState ? Math.Max(1, pSt.CorridorPodCount) : 1;
                    int thrCount = hasAutoState ? EscortAndSurgeMath.CountBits(pSt.FocusedBandMask) : 0;

                    bool c2Only = EwUnitStateManager.GetEffectiveEaMode(_unit) == AirborneEaMode.C2Attack;
                    int effectiveTotalBands = totalBands;
                    if (c2Only && ep._frequencies != null)
                    {
                        int c2Count = 0;
                        for (int bi = 0; bi < ep._frequencies.Count; bi++)
                        {
                            if (EwUnitStateManager.IsPrimaryC2Frequency(ep._frequencies[bi]))
                                c2Count++;
                        }
                        if (c2Count > 0)
                            effectiveTotalBands = c2Count;
                    }

                    bool focSearch = c2Only || fb == JammerFocusBand.AirSearch || autoSearch || (fb == JammerFocusBand.Auto && thrCount == 0);
                    bool focFc = !c2Only && (fb == JammerFocusBand.FireControl || autoFc || (fb == JammerFocusBand.Auto && thrCount == 0));
                    bool focSeeker = !c2Only && (fb == JammerFocusBand.MissileSeekers || autoSeeker || (fb == JammerFocusBand.Auto && thrCount == 0));

                    UpdateBandBar(_bandSearchVal, _bandSearchFill,
                        EscortAndSurgeMath.ComputeSmartBandPowerFactor(effectiveTotalBands, simBands, corrPods, in ecmProfile, jm, focSearch, thrCount),
                        jm == JammerEnergyMode.Spot && focSearch, jm);
                    UpdateBandBar(_bandFcVal, _bandFcFill,
                        c2Only ? 0f : EscortAndSurgeMath.ComputeSmartBandPowerFactor(effectiveTotalBands, simBands, corrPods, in ecmProfile, jm, focFc, thrCount),
                        !c2Only && jm == JammerEnergyMode.Spot && focFc, jm);
                    UpdateBandBar(_bandSeekerVal, _bandSeekerFill,
                        c2Only ? 0f : EscortAndSurgeMath.ComputeSmartBandPowerFactor(effectiveTotalBands, simBands, corrPods, in ecmProfile, jm, focSeeker, thrCount),
                        !c2Only && jm == JammerEnergyMode.Spot && focSeeker, jm);
                });
            }
            rightCol.Children.Add(MakeCard(jamStack, marginBottom: 8f));

            // Tactical Map Layers Card
            var mapLayerHdr = MakeSectionHeader("TACTICAL MAP LAYERS");
            mapLayerHdr.Margin = new Thickness(0f, 0f, 0f, 6f);
            rightCol.Children.Add(mapLayerHdr);

            var layersStack = new StackPanel { Orientation = Orientation.Vertical };
            layersStack.Children.Add(MakeLayerToggle(
                "Effective Radar Coverage",
                () => EwConfig.MapShowRadarEnvelope,
                v => { EwConfig.MapShowRadarEnvelope = v; EwUnitStateManager.NotifyMapOverlayChanged(); },
                "Draws your real radar envelope including jamming notches, Stealth pull-in, and Burn-Through wedges."));
            layersStack.Children.Add(MakeLayerToggle(
                "Enemy ESM Exposure Ring",
                () => EwConfig.MapShowEsmExposure,
                v => { EwConfig.MapShowEsmExposure = v; EwUnitStateManager.NotifyMapOverlayChanged(); },
                "Draws a dashed ring showing how far away enemy passive ESM receivers can detect your radar emissions."));
            layersStack.Children.Add(MakeLayerToggle(
                "Active Jammer Beams & Halo",
                () => EwConfig.MapShowJammerBeams,
                v => { EwConfig.MapShowJammerBeams = v; EwUnitStateManager.NotifyMapOverlayChanged(); },
                "Draws hostile standoff jammer corridors and your own jammer output (purple halo for ships, purple beam for standoff jammers)."));
            layersStack.Children.Add(MakeLayerToggle(
                "Escort Cover Bubbles",
                () => EwConfig.MapShowEscortBubbles,
                v => { EwConfig.MapShowEscortBubbles = v; EwUnitStateManager.NotifyMapOverlayChanged(); },
                "Shows escort screening zones. Tight formation (< 1.2 nm) or flying along the jamming radial grants full mainlobe cover against SAM FCRs; wider spacing inside the ring leaks through enemy radar sidelobes (effective against wide-beam search radars and older dishes, minimal against PESA/AESA)."));

            var scopeWrap = new Border
            {
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                Margin = new Thickness(0f, 4f, 0f, 0f),
                Padding = new Thickness(0f, 6f, 0f, 0f)
            };
            var scopeStack = new StackPanel { Orientation = Orientation.Vertical };
            scopeStack.Children.Add(new TextBlock
            {
                Text = "Map Overlay Scope:",
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                Margin = new Thickness(0f, 0f, 0f, 4f)
            });
            var scopeGrid = new Grid();
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            scopeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            Button bShip = MakeMapScopeButton("Ship", EwMapScope.Ship, "Scope: Selected Ship Only", "Shows EW map rings only for the currently selected unit.");
            Grid.SetColumn(bShip, 0);
            scopeGrid.Children.Add(bShip);

            Button bGroup = MakeMapScopeButton("Group", EwMapScope.Group, "Scope: This Task Group", "Shows EW map rings for every ship in this Task Group formation simultaneously.");
            Grid.SetColumn(bGroup, 2);
            scopeGrid.Children.Add(bGroup);

            Button bFleet = MakeMapScopeButton("Fleet", EwMapScope.Fleet, "Scope: Entire Fleet", "Shows EW map rings for up to 16 friendly ships & aircraft across all task forces.");
            Grid.SetColumn(bFleet, 4);
            scopeGrid.Children.Add(bFleet);

            scopeStack.Children.Add(scopeGrid);
            scopeWrap.Child = scopeStack;
            layersStack.Children.Add(scopeWrap);
            rightCol.Children.Add(MakeCard(layersStack, marginBottom: mountRacetrackInRightCol ? 8f : 0f));

            if (mountRacetrackInRightCol && unit is Aircraft acRightUnit)
            {
                rightCol.Children.Add(BuildRacetrackSection(acRightUnit, marginBottom: 0f));
            }

            var rightScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = rightCol
            };
            Grid.SetColumn(rightScroll, 2);
            workspaceGrid.Children.Add(rightScroll);

            Grid.SetRow(workspaceGrid, 2);
            Root.Children.Add(workspaceGrid);

            // =====================================================================
            // ROW 2: Docked Fleet Default Policy Footer
            // =====================================================================
            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var fleetRadarRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            fleetRadarRow.Children.Add(new TextBlock
            {
                Text = "Fleet Default: ",
                Foreground = BrushTextMuted,
                FontSize = 11f,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            });
            fleetRadarRow.Children.Add(MakeFleetRadarButton("Stealth", RadarEnergyMode.Lpi, "Fleet Default: Stealth Emissions", "Sets all units without a custom override to Stealth Emissions (-22% range, -70% enemy ESM risk)."));
            fleetRadarRow.Children.Add(MakeFleetRadarButton("Balanced", RadarEnergyMode.Balanced, "Fleet Default: Balanced Search", "Sets all units without a custom override to standard 360° Balanced Search."));
            fleetRadarRow.Children.Add(MakeFleetRadarButton("Burn-Through", RadarEnergyMode.BurnThrough, "Fleet Default: Burn-Through", "Sets all PESA/AESA units without a custom override to Burn-Through (+34% corridor, -30% flanks, +50% ESM)."));
            Grid.SetColumn(fleetRadarRow, 0);
            footerGrid.Children.Add(fleetRadarRow);

            var fleetJamRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            fleetJamRow.Children.Add(new TextBlock
            {
                Text = "Fleet Jammer: ",
                Foreground = BrushTextMuted,
                FontSize = 11f,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            });
            fleetJamRow.Children.Add(MakeFleetJamButton("Wide", JammerEnergyMode.Wide, "Fleet Jammer: Wide Coverage", "All fleet jammers split power evenly across all radar bands (~45% each)."));
            fleetJamRow.Children.Add(MakeFleetJamButton("Focused", JammerEnergyMode.Spot, "Fleet Jammer: Focused Band", "All fleet jammers concentrate 100% power into their priority band while leaving other bands at ~11%."));
            Grid.SetColumn(fleetJamRow, 1);
            footerGrid.Children.Add(fleetJamRow);

            var footerWrap = new Border
            {
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                Margin = new Thickness(0f, 8f, 0f, 0f),
                Padding = new Thickness(0f, 6f, 0f, 0f),
                Child = footerGrid
            };
            Grid.SetRow(footerWrap, 3);
            Root.Children.Add(footerWrap);

            // Global state refreshers
            _refreshers.Add(RefreshHeaderAndMeters);

            EwUnitStateManager.StateChanged += OnStateChanged;
            EwUnitStateManager.MapOverlayChanged += OnStateChanged;
            OnStateChanged();
            RefreshLiveStatus(force: true);
        }

        private StackPanel BuildRacetrackSection(Aircraft ac, float marginBottom)
        {
            var outer = new StackPanel { Orientation = Orientation.Vertical };

            // Outside Header Row: RACETRACK ORBIT  +  [STATUS PILL]
            var hdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hdrTitle = MakeSectionHeader("RACETRACK ORBIT");
            hdrTitle.Margin = new Thickness(0f);
            hdrTitle.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(hdrTitle, 0);
            hdrGrid.Children.Add(hdrTitle);

            var statusPillText = new TextBlock
            {
                Text = "STANDBY",
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                Foreground = BrushTextMuted
            };
            var statusPillBorder = new Border
            {
                Background = BrushBtnInactive,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(2f),
                Padding = new Thickness(6f, 1.5f, 6f, 1.5f),
                VerticalAlignment = VerticalAlignment.Center,
                Child = statusPillText
            };
            Grid.SetColumn(statusPillBorder, 1);
            hdrGrid.Children.Add(statusPillBorder);
            outer.Children.Add(hdrGrid);

            var stack = new StackPanel { Orientation = Orientation.Vertical };

            // 1-Line Live Geometry / Map-Pick Summary
            var summaryText = new TextBlock
            {
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                Margin = new Thickness(0f, 0f, 0f, 6f),
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(summaryText);

            // Row 1: Size Preset Segmented Bar (3 equal 1* cols)
            Button tightBtn = MakeSegmentedButton("Tight 12×4", () => { EwRacetrackManager.SetSizePreset(ac, RacetrackSizePreset.Tight); OnStateChanged(); },
                "Tight Racetrack (12 × 4 nm)", "Compact 12 nm hot leg × 4 nm track width for tight standoff corridors or short turns.");
            Button stdBtn = MakeSegmentedButton("Standard 20×5", () => { EwRacetrackManager.SetSizePreset(ac, RacetrackSizePreset.Standard); OnStateChanged(); },
                "Standard Racetrack (20 × 5 nm)", "Balanced 20 nm hot leg × 5 nm track width — ideal default for EW jamming and patrol orbits.");
            Button wideBtn = MakeSegmentedButton("Wide 35×8", () => { EwRacetrackManager.SetSizePreset(ac, RacetrackSizePreset.Wide); OnStateChanged(); },
                "Wide Racetrack (35 × 8 nm)", "Long 35 nm hot leg × 8 nm track width for high-speed CAP, AEW, or wide-area tanker tracks.");
            stack.Children.Add(MakeSegmentedRow(marginBottom: 5f, tightBtn, stdBtn, wideBtn));

            // Row 2a: Track Pattern (2 equal 1* cols)
            Button trailBtn = MakeSegmentedButton("Trail", () => { EwRacetrackManager.SetPattern(ac, RacetrackPattern.Trail); OnStateChanged(); },
                "Trail Pattern (Same Direction)", "All flight elements orbit the same direction evenly phased around the racetrack.");
            Button revertBtn = MakeSegmentedButton("Counter-Rotate", () => { EwRacetrackManager.SetPattern(ac, RacetrackPattern.CounterRotate); OnStateChanged(); },
                "Counter-Rotate Pattern", "Alternating elements fly opposite directions so one aircraft is always on the hot leg (auto-enables Alt Stagger).");
            stack.Children.Add(MakeSegmentedRow(marginBottom: 4f, trailBtn, revertBtn));

            // Row 2b: Behavioral Toggles (Alt Stagger | Last WP [| Eco])
            Button staggerAltBtn = MakeSegmentedButton("Alt Stagger", () => { EwRacetrackManager.ToggleStaggerAltitude(ac); OnStateChanged(); },
                "Stagger Altitude (±2,000 ft)", "Separates flight elements vertically by 2,000 ft steps to prevent mid-air stacking (auto-enabled on Counter-Rotate).");
            Button lastWpBtn = MakeSegmentedButton("Last WP", () =>
            {
                RacetrackGroupConfig c = EwRacetrackManager.GetOrCreateConfig(ac);
                if (c != null)
                {
                    EwRacetrackManager.SetEnabledAtLastWaypoint(ac, !c.EnabledAtLastWaypoint);
                    OnStateChanged();
                }
            }, "Auto-Enter at Last Waypoint", "When ON, this flight automatically enters the racetrack upon finishing its waypoint route.");

            Button ecoBtn = null;
            if (EwRacetrackManager.IsEwAutoRacetrackEligible(ac))
            {
                ecoBtn = MakeSegmentedButton("Eco", () => { EwRacetrackManager.ToggleEcoLoiter(ac); OnStateChanged(); },
                    "Eco Loiter Speed", "Drops EW flight to loiter speed to conserve fuel (reduces RAT-powered pod output below 355 kts).");
                stack.Children.Add(MakeSegmentedRow(marginBottom: 6f, staggerAltBtn, lastWpBtn, ecoBtn));
            }
            else
            {
                stack.Children.Add(MakeSegmentedRow(marginBottom: 6f, staggerAltBtn, lastWpBtn));
            }

            // Divider before Anchor Mode
            stack.Children.Add(new Border
            {
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                Margin = new Thickness(0f, 0f, 0f, 6f)
            });

            // Row 3: Unified 3-Way Anchor Mode Bar
            Button fixedAnchorBtn = MakeSegmentedButton("Fixed Map", () =>
            {
                EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FixedMapPoint);
                OnStateChanged();
            }, "Anchor: Fixed Map Point", "Anchors the orbit to your last waypoint, current position, or a 2-click map placement.");

            Button standoffAnchorBtn = MakeSegmentedButton("Standoff", () =>
            {
                EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.Standoff);
                OnStateChanged();
            }, "Anchor: Standoff From Point", "Places the racetrack at your chosen standoff distance back from a clicked target or map point, facing it.");

            Button followAnchorBtn = MakeSegmentedButton("Follow Carrier", () =>
            {
                RacetrackGroupConfig c = EwRacetrackManager.GetOrCreateConfig(ac);
                RacetrackFleetStation st = c != null ? c.FollowStation : RacetrackFleetStation.Ahead;
                ObjectBase anchor = EwRacetrackManager.FindBestFriendlyCarrierAnchor();
                EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, anchor != null ? anchor.UniqueID : 0, st);
                OnStateChanged();
            }, "Anchor: Follow Carrier / Flagship", "Tethers the racetrack to your friendly Carrier or Flagship so the orbit moves automatically with the fleet.");

            stack.Children.Add(MakeSegmentedRow(marginBottom: 5f, fixedAnchorBtn, standoffAnchorBtn, followAnchorBtn));

            // Row 4a (Contextual): Fixed Map sub-row
            Button placeAimBtn = MakeSegmentedButton("Place & Aim on Map (2-Click)", () =>
            {
                EwRacetrackManager.BeginPlaceAndAimSelection(ac);
                OnStateChanged();
            }, "Place & Aim on Map (2-Click)", "Click 1: place orbit center on the 2D map (shows reach ring). Click 2: click direction to face (R-Click/Esc on Click 2 keeps Auto heading).");
            var fixedSubRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            fixedSubRow.Children.Add(placeAimBtn);
            stack.Children.Add(fixedSubRow);

            // Row 4b (Contextual): Standoff sub-panel (Pick Target button + Range bar)
            var standoffSubPanel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            Button standoffPickBtn = MakeSegmentedButton("Pick Target / Point on Map", () =>
            {
                EwRacetrackManager.BeginStandoffFromPointSelection(ac);
                OnStateChanged();
            }, "Standoff From Point (1-Click)", "Click an enemy or map point on the 2D map to place the orbit at the chosen standoff range facing it.");
            standoffPickBtn.Margin = new Thickness(0f, 0f, 0f, 4f);
            standoffSubPanel.Children.Add(standoffPickBtn);

            float[] standoffDistValues = { 40f, 60f, 80f, 100f, 120f };
            var standoffDistBtns = new Button[standoffDistValues.Length];
            for (int i = 0; i < standoffDistValues.Length; i++)
            {
                float dNm = standoffDistValues[i];
                standoffDistBtns[i] = MakeSegmentedButton($"{(int)dNm}", () =>
                {
                    EwRacetrackManager.SetStandoffRangeNm(ac, dNm);
                    OnStateChanged();
                }, $"Standoff Range: {(int)dNm} nm", $"Positions the standoff orbit {(int)dNm} nm back from the target point.");
            }
            standoffSubPanel.Children.Add(MakeLabeledSegmentedRow("Range (nm):", 0f, standoffDistBtns));
            stack.Children.Add(standoffSubPanel);

            // Row 4c (Contextual): Follow Carrier sub-panel (Station bar + Distance bar)
            var followSubPanel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            Button stAhead = MakeSegmentedButton("Ahead", () => SetFollowStation(ac, RacetrackFleetStation.Ahead), "Station: Ahead", "Stations the orbit ahead of the flagship bow at the chosen Follow distance.");
            Button stPort = MakeSegmentedButton("Port", () => SetFollowStation(ac, RacetrackFleetStation.Port), "Station: Port Flank", "Stations the orbit on the port flank of the flagship at the chosen Follow distance.");
            Button stStbd = MakeSegmentedButton("Stbd", () => SetFollowStation(ac, RacetrackFleetStation.Starboard), "Station: Starboard Flank", "Stations the orbit on the starboard flank of the flagship at the chosen Follow distance.");
            Button stCustom = MakeSegmentedButton("Keep Offset", () => SetFollowStation(ac, RacetrackFleetStation.CustomLastWaypoint), "Station: Keep Current Offset", "Locks the orbit's current logical center offset relative to flagship heading.");
            followSubPanel.Children.Add(MakeSegmentedRow(marginBottom: 4f, stAhead, stPort, stStbd, stCustom));

            float[] followDistValues = { 15f, 25f, 40f, 60f, 80f };
            var followDistBtns = new Button[followDistValues.Length];
            for (int i = 0; i < followDistValues.Length; i++)
            {
                float dNm = followDistValues[i];
                followDistBtns[i] = MakeSegmentedButton($"{(int)dNm}", () =>
                {
                    EwRacetrackManager.SetFollowDistanceNm(ac, dNm);
                    OnStateChanged();
                }, $"Follow Distance: {(int)dNm} nm", $"Maintains the orbit {(int)dNm} nm from the tethered carrier/flagship.");
            }
            Grid followDistRow = MakeLabeledSegmentedRow("Dist (nm):", 0f, followDistBtns);
            followSubPanel.Children.Add(followDistRow);
            stack.Children.Add(followSubPanel);

            // Row 5: Heading Trim Strip
            Button rotL = MakeSegmentedButton("-15°", () => { EwRacetrackManager.RotateAxisDegrees(ac, -15f); OnStateChanged(); }, "Rotate Orbit -15°", "Rotates the racetrack hot leg counter-clockwise by 15 degrees.");
            Button autoOrientBtn = MakeSegmentedButton("Auto", () => { EwRacetrackManager.SetOrientationAuto(ac); OnStateChanged(); }, "Auto Heading", "Automatically aligns the hot leg perpendicular to the nearest threat or carrier course.");
            Button rotR = MakeSegmentedButton("+15°", () => { EwRacetrackManager.RotateAxisDegrees(ac, 15f); OnStateChanged(); }, "Rotate Orbit +15°", "Rotates the racetrack hot leg clockwise by 15 degrees.");
            Button faceBtn = MakeSegmentedButton("Face Pt", () => { EwRacetrackManager.BeginFaceMapPointSelection(ac); OnStateChanged(); }, "Face Map Point", "Click any point on the 2D map to orient the hot leg toward it (shows jammer/radar reach ring).");
            stack.Children.Add(MakeLabeledSegmentedRow("Hdg:", 6f, rotL, autoOrientBtn, rotR, faceBtn));

            // Row 6: Primary Action Footer (~70% Amber Start/Apply | ~30% Crimson Stop/Cancel)
            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7f, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Star) });

            Button commitBtn = MakeSegmentedButton("✓ Start Orbit", () =>
            {
                EwRacetrackManager.ApplyAndStartRacetrackNow(ac);
                OnStateChanged();
            }, "Start / Apply Racetrack Orbit", "Commits the selected size, pattern, and anchor mode immediately—routing the flight onto station or refreshing an active orbit.", height: 25f);
            Grid.SetColumn(commitBtn, 0);
            footerGrid.Children.Add(commitBtn);

            Button stopBtn = MakeSegmentedButton("✕ Stop", () =>
            {
                RacetrackGroupConfig c = EwRacetrackManager.GetOrCreateConfig(ac);
                bool isPickingThis = c != null && EwRacetrackManager.AimPointGroupKey == c.GroupKey && EwRacetrackManager.IsAwaitingMapClick;
                if (isPickingThis)
                    EwRacetrackManager.CancelMapClickSelection();
                else
                    EwRacetrackManager.CancelRacetrackNow(ac, clearArmedFlag: true);
                OnStateChanged();
            }, "Stop Racetrack / Cancel Map Pick", "Exits and disarms the racetrack orbit (or cancels active map point selection).", height: 25f);
            Grid.SetColumn(stopBtn, 2);
            footerGrid.Children.Add(stopBtn);
            stack.Children.Add(footerGrid);

            _refreshers.Add(() =>
            {
                RacetrackGroupConfig c = EwRacetrackManager.GetOrCreateConfig(ac);
                if (c == null)
                    return;

                bool isThisPicking = EwRacetrackManager.AimPointGroupKey == c.GroupKey;
                RacetrackMapPickMode pickMode = isThisPicking ? EwRacetrackManager.ActiveMapPickMode : RacetrackMapPickMode.None;
                bool pickingAny = pickMode != RacetrackMapPickMode.None;
                bool pickingPlace = pickMode == RacetrackMapPickMode.PlaceAndAim_Center || pickMode == RacetrackMapPickMode.PlaceAndAim_Aim;
                bool pickingStandoff = pickMode == RacetrackMapPickMode.StandoffFromPoint;
                bool pickingFace = pickMode == RacetrackMapPickMode.FaceMapPoint;

                // Outside Status Pill
                if (pickingAny)
                {
                    StyleStatusPill(statusPillBorder, statusPillText, "PICKING MAP", BrushBtnActive, BrushTextAmber, BrushTextDark);
                }
                else if (c.IsGroupActiveInRacetrack)
                {
                    int slots = Math.Max(1, c.ActiveSlotCount);
                    string slotLabel = slots == 1 ? "ACTIVE · 1 SLOT" : $"ACTIVE · {slots} SLOTS";
                    StyleStatusPill(statusPillBorder, statusPillText, slotLabel, BrushGreen, BrushGreen, BrushTextDark);
                }
                else if (c.EnabledAtLastWaypoint)
                {
                    StyleStatusPill(statusPillBorder, statusPillText, "ARMED · LAST WP", BrushBtnActive, BrushTextAmber, BrushTextDark);
                }
                else
                {
                    StyleStatusPill(statusPillBorder, statusPillText, "STANDBY", BrushBtnInactive, BrushCardBorder, BrushTextMuted);
                }

                // Segmented selection bars (Sky Blue = selected)
                StyleSegmentedButton(tightBtn, c.Preset == RacetrackSizePreset.Tight);
                StyleSegmentedButton(stdBtn, c.Preset == RacetrackSizePreset.Standard);
                StyleSegmentedButton(wideBtn, c.Preset == RacetrackSizePreset.Wide);

                StyleSegmentedButton(trailBtn, c.Pattern == RacetrackPattern.Trail);
                StyleSegmentedButton(revertBtn, c.Pattern == RacetrackPattern.CounterRotate);

                // Behavioral toggles (Amber = ON)
                StyleAmberToggleButton(staggerAltBtn, c.StaggerAltitude);
                StyleAmberToggleButton(lastWpBtn, c.EnabledAtLastWaypoint);
                if (ecoBtn != null)
                {
                    StyleAmberToggleButton(ecoBtn, c.EcoLoiter);
                }

                // Anchor Mode bar + strict contextual visibility
                bool isFollow = c.AnchorMode == RacetrackAnchorMode.FollowCarrier;
                bool isStandoff = c.AnchorMode == RacetrackAnchorMode.Standoff;
                bool isFixed = !isFollow && !isStandoff;

                StyleSegmentedButton(fixedAnchorBtn, isFixed);
                StyleSegmentedButton(standoffAnchorBtn, isStandoff);
                StyleSegmentedButton(followAnchorBtn, isFollow);

                fixedSubRow.Visibility = isFixed ? Visibility.Visible : Visibility.Collapsed;
                standoffSubPanel.Visibility = isStandoff ? Visibility.Visible : Visibility.Collapsed;
                followSubPanel.Visibility = isFollow ? Visibility.Visible : Visibility.Collapsed;

                if (isFixed)
                {
                    placeAimBtn.Content = pickMode == RacetrackMapPickMode.PlaceAndAim_Aim
                        ? "Click 2/2: Direction to Face..."
                        : (pickMode == RacetrackMapPickMode.PlaceAndAim_Center ? "Click 1/2: Orbit Center on Map..." : "Place & Aim on Map (2-Click)");
                    StyleAmberToggleButton(placeAimBtn, pickingPlace);
                }
                else if (isStandoff)
                {
                    standoffPickBtn.Content = pickingStandoff
                        ? "Click Target / Point on Map..."
                        : (c.HasAimPoint ? $"Re-Pick Target ({(int)Math.Round(c.StandoffRangeNm)} nm Set)" : "Pick Target / Point on Map");
                    StyleAmberToggleButton(standoffPickBtn, pickingStandoff);
                    for (int i = 0; i < standoffDistBtns.Length; i++)
                    {
                        StyleSegmentedButton(standoffDistBtns[i], Math.Abs(c.StandoffRangeNm - standoffDistValues[i]) < 2.5f);
                    }
                }
                else
                {
                    StyleSegmentedButton(stAhead, c.FollowStation == RacetrackFleetStation.Ahead);
                    StyleSegmentedButton(stPort, c.FollowStation == RacetrackFleetStation.Port);
                    StyleSegmentedButton(stStbd, c.FollowStation == RacetrackFleetStation.Starboard);
                    StyleSegmentedButton(stCustom, c.FollowStation == RacetrackFleetStation.CustomLastWaypoint);
                    bool showFollowDist = c.FollowStation != RacetrackFleetStation.CustomLastWaypoint;
                    followDistRow.Visibility = showFollowDist ? Visibility.Visible : Visibility.Collapsed;
                    if (showFollowDist)
                    {
                        for (int i = 0; i < followDistBtns.Length; i++)
                        {
                            StyleSegmentedButton(followDistBtns[i], Math.Abs(c.FollowDistanceNm - followDistValues[i]) < 2.5f);
                        }
                    }
                }

                // Heading trim strip
                StyleSegmentedButton(rotL, false);
                StyleSegmentedButton(rotR, false);
                StyleSegmentedButton(autoOrientBtn, c.OrientationMode == RacetrackOrientationMode.Auto && !pickingFace);
                if (pickingFace)
                {
                    faceBtn.Content = "Click Map...";
                    StyleAmberToggleButton(faceBtn, true);
                }
                else
                {
                    faceBtn.Content = "Face Pt";
                    StyleSegmentedButton(faceBtn, c.OrientationMode == RacetrackOrientationMode.AimPoint);
                }

                // Primary Footer CTA (Amber) + Stop/Cancel (Crimson outline when active/armed/picking)
                commitBtn.Content = c.IsGroupActiveInRacetrack ? "✓ Apply" : "✓ Start Orbit";
                StyleAmberToggleButton(commitBtn, true, isPrimaryCta: true);

                bool canStop = pickingAny || c.IsGroupActiveInRacetrack || c.EnabledAtLastWaypoint;
                stopBtn.Content = pickingAny ? "✕ Cancel Pick" : "✕ Stop";
                StyleDangerOutlineButton(stopBtn, canStop);

                // 1-Line Live Summary
                if (pickMode == RacetrackMapPickMode.PlaceAndAim_Center)
                {
                    summaryText.Foreground = BrushTextAmber;
                    summaryText.Text = "Click 1/2: Place ORBIT CENTER on map (R-Click/Esc cancels)";
                }
                else if (pickMode == RacetrackMapPickMode.PlaceAndAim_Aim)
                {
                    summaryText.Foreground = BrushTextAmber;
                    summaryText.Text = "Click 2/2: Click direction to FACE (R-Click/Esc = Auto Hdg)";
                }
                else if (pickMode == RacetrackMapPickMode.StandoffFromPoint)
                {
                    summaryText.Foreground = BrushTextAmber;
                    summaryText.Text = $"Click TARGET/POINT on map -> orbits {(int)Math.Round(c.StandoffRangeNm)} nm back";
                }
                else if (pickMode == RacetrackMapPickMode.FaceMapPoint)
                {
                    summaryText.Foreground = BrushTextAmber;
                    summaryText.Text = "Click map point to orient the hot leg (R-Click/Esc cancels)";
                }
                else
                {
                    summaryText.Foreground = BrushTextMuted;
                    string anchorStr = isFollow
                        ? (c.FollowStation == RacetrackFleetStation.CustomLastWaypoint
                            ? "Follow (Offset)"
                            : $"Follow {c.FollowStation} {(int)Math.Round(c.FollowDistanceNm)} nm")
                        : (isStandoff
                            ? (c.HasAimPoint ? $"Standoff {(int)Math.Round(c.StandoffRangeNm)} nm" : $"Standoff {(int)Math.Round(c.StandoffRangeNm)} nm (Pick Target)")
                            : "Fixed Map");
                    string orientStr = c.OrientationMode == RacetrackOrientationMode.ManualAngle
                        ? $"{(int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(c.ManualAxisDeg, ac.Position.Value)) % 360:000}° Manual"
                        : (c.OrientationMode == RacetrackOrientationMode.AimPoint ? "Facing Aim Pt" : "Auto Hdg");
                    string patStr = c.Pattern == RacetrackPattern.CounterRotate ? "Counter-Rotate" : "Trail";
                    summaryText.Text = $"{anchorStr} · {patStr} · {orientStr}";
                }
            });

            outer.Children.Add(MakeCard(stack, marginBottom: marginBottom));
            return outer;
        }

        private void SetFollowStation(Aircraft ac, RacetrackFleetStation station)
        {
            RacetrackGroupConfig c = EwRacetrackManager.GetOrCreateConfig(ac);
            int carrierId = (c != null && c.FollowCarrierId != 0) ? c.FollowCarrierId : (EwRacetrackManager.FindBestFriendlyCarrierAnchor()?.UniqueID ?? 0);
            EwRacetrackManager.SetAnchorMode(ac, RacetrackAnchorMode.FollowCarrier, carrierId, station);
            OnStateChanged();
        }

        private StackPanel BuildShotCallerSection(ObjectBase unit, float marginBottom)
        {
            var outer = new StackPanel { Orientation = Orientation.Vertical };

            // Outside Header Row: COOPERATIVE SHOT CALLER  +  [Coord: ON/OFF]
            var hdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hdrTitle = MakeSectionHeader("COOPERATIVE SHOT CALLER");
            hdrTitle.Margin = new Thickness(0f);
            hdrTitle.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(hdrTitle, 0);
            hdrGrid.Children.Add(hdrTitle);

            Button coordBtn = new Button
            {
                Content = "Coord: ON",
                FontSize = 10f,
                FontWeight = FontWeights.SemiBold,
                Height = 20f,
                Padding = new Thickness(8f, 1f, 8f, 1f),
                BorderThickness = new Thickness(1f),
                VerticalAlignment = VerticalAlignment.Center
            };
            coordBtn.Click += (s, e) =>
            {
                ShotCallerGroupState g = EwShotCallerManager.GetOrCreateGroupState(unit);
                if (g != null)
                {
                    EwShotCallerManager.SetGroupCoordinationEnabled(unit, !g.CoordinationEnabled);
                    OnStateChanged();
                }
            };
            AttachTooltip(coordBtn, "Cooperative Shot Caller",
                "Automatically splits radar bands across EW wingmen / ship consorts and warns against tight-formation backlobe EMI.",
                "Toggle ON / OFF for this formation");
            Grid.SetColumn(coordBtn, 1);
            hdrGrid.Children.Add(coordBtn);
            outer.Children.Add(hdrGrid);

            var stack = new StackPanel { Orientation = Orientation.Vertical };

            var statusText = new TextBlock
            {
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                Margin = new Thickness(0f, 0f, 0f, 5f),
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(statusText);

            var rosterStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 6f) };
            const int MaxRosterRows = 6;
            var rosterRows = new TextBlock[MaxRosterRows];
            for (int i = 0; i < MaxRosterRows; i++)
            {
                rosterRows[i] = new TextBlock
                {
                    Foreground = BrushTextMuted,
                    FontSize = 10.2f,
                    Margin = new Thickness(0f, 1f, 0f, 1f),
                    TextWrapping = TextWrapping.Wrap,
                    Visibility = Visibility.Collapsed
                };
                rosterStack.Children.Add(rosterRows[i]);
            }
            stack.Children.Add(rosterStack);

            var rosterScratch = new List<ShotCallerMemberView>(8);

            // Full-width 2-Column Override Reset Bar
            Button retUnitBtn = MakeSegmentedButton("Return Unit to Auto", () =>
            {
                EwShotCallerManager.ReturnUnitToShotCaller(unit);
                OnStateChanged();
            }, "Return Unit to Auto", "Clears any MANUAL override on this unit so Shot Caller coordinates its jamming automatically.");

            Button retGrpBtn = MakeSegmentedButton("Return Group to Auto", () =>
            {
                EwShotCallerManager.ReturnGroupToShotCaller(unit);
                OnStateChanged();
            }, "Return Group to Auto", "Clears all MANUAL overrides across this flight or task group.");

            stack.Children.Add(MakeSegmentedRow(marginBottom: 0f, retUnitBtn, retGrpBtn));

            _refreshers.Add(() =>
            {
                ShotCallerGroupState g = EwShotCallerManager.GetOrCreateGroupState(unit);
                bool coordOn = g == null || g.CoordinationEnabled;
                coordBtn.Content = coordOn ? "Coord: ON" : "Coord: OFF";
                StyleAmberToggleButton(coordBtn, coordOn);

                bool unitHasManual = EwShotCallerManager.HasUnitManualOverride(unit);
                bool groupHasManual = EwShotCallerManager.HasAnyManualOverrideInGroup(unit);
                StyleAmberToggleButton(retUnitBtn, unitHasManual);
                StyleAmberToggleButton(retGrpBtn, groupHasManual);

                if (!coordOn)
                {
                    statusText.Foreground = BrushTextMuted;
                    statusText.Text = "Coordination OFF — units jam independently";
                }
                else if (EwShotCallerManager.TryGetUnitState(unit, out ShotCallerUnitState ust) &&
                         (ust.Role != ShotCallerRole.None || ust.IsManualOverride || ust.BacklobeStatus == ShotCallerBacklobeStatus.TightFormationWarning))
                {
                    bool isWarn = ust.BacklobeStatus == ShotCallerBacklobeStatus.TightFormationWarning;
                    statusText.Foreground = isWarn ? BrushTextAmber : (ust.IsManualOverride ? BrushCyan : BrushTextLight);
                    string roleStr = FriendlyShotCallerRole(ust.Role);
                    string bandStr = FriendlyBandLabel(ust.AssignedBand);
                    string emiExtra = isWarn && ust.EstimatedEmiPenaltyPct >= 1f ? $" (-{ust.EstimatedEmiPenaltyPct:0}% EMI)" : string.Empty;
                    if (ust.IsManualOverride)
                    {
                        string tag = string.Equals(ust.StatusNote, "EMCON", StringComparison.OrdinalIgnoreCase) ? "EMCON" : "MANUAL";
                        statusText.Text = $"Override: [{tag}] · Click Return to resume Auto";
                    }
                    else if (!string.IsNullOrEmpty(ust.TargetName))
                    {
                        statusText.Text = $"{roleStr} · {bandStr} → {ust.TargetName}{emiExtra}";
                    }
                    else
                    {
                        statusText.Text = $"{roleStr} · {bandStr}{emiExtra}";
                    }
                }
                else
                {
                    statusText.Foreground = BrushTextMuted;
                    statusText.Text = "Standby — Waiting for Lead Jam Order";
                }

                EwShotCallerManager.CopyGroupMembersStatus(unit, rosterScratch);
                for (int i = 0; i < MaxRosterRows; i++)
                {
                    if (i < rosterScratch.Count && coordOn)
                    {
                        var mv = rosterScratch[i];
                        bool isSelf = mv.UnitId == unit.UniqueID;
                        bool isWarn = mv.BacklobeStatus == ShotCallerBacklobeStatus.TightFormationWarning;
                        string prefix = isWarn ? "▲ " : (isSelf ? "▸ " : "• ");
                        string name = string.IsNullOrEmpty(mv.UnitName) ? "Unit" : mv.UnitName;

                        if (isWarn)
                        {
                            string pct = mv.RealEmiLossPct >= 1f ? $" (-{mv.RealEmiLossPct:0}%)" : string.Empty;
                            rosterRows[i].Text = $"{prefix}{name} · Tight Backlobe EMI{pct}";
                            rosterRows[i].Foreground = BrushTextAmber;
                        }
                        else if (mv.IsManualOverride)
                        {
                            string tag = string.Equals(mv.StatusNote, "EMCON", StringComparison.OrdinalIgnoreCase) ? "EMCON" : "MANUAL";
                            rosterRows[i].Text = $"{prefix}{name} · [{tag}]";
                            rosterRows[i].Foreground = BrushCyan;
                        }
                        else if (mv.Role != ShotCallerRole.None)
                        {
                            string roleLbl = FriendlyShotCallerRole(mv.Role);
                            string bandLbl = FriendlyBandLabel(mv.AssignedBand);
                            string tgt = !string.IsNullOrEmpty(mv.TargetName) ? $" → {mv.TargetName}" : string.Empty;
                            rosterRows[i].Text = $"{prefix}{name} · {roleLbl} · {bandLbl}{tgt}";
                            rosterRows[i].Foreground = isSelf ? BrushTextLight : BrushTextMuted;
                        }
                        else
                        {
                            string idleNote = !string.IsNullOrEmpty(mv.StatusNote) ? mv.StatusNote : "Standby";
                            rosterRows[i].Text = $"{prefix}{name} · {idleNote}";
                            rosterRows[i].Foreground = BrushTextMuted;
                        }
                        rosterRows[i].Visibility = Visibility.Visible;
                    }
                    else
                    {
                        rosterRows[i].Visibility = Visibility.Collapsed;
                    }
                }
            });

            outer.Children.Add(MakeCard(stack, marginBottom: marginBottom));
            return outer;
        }

        private StackPanel BuildCounterArmSection(ObjectBase unit, float marginBottom)
        {
            var outer = new StackPanel { Orientation = Orientation.Vertical };

            var hdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hdrTitle = MakeSectionHeader("COUNTER-ARM DOCTRINE");
            hdrTitle.Margin = new Thickness(0f);
            hdrTitle.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(hdrTitle, 0);
            hdrGrid.Children.Add(hdrTitle);

            bool hasNearbySites = EwCounterArmManager.HasGroupBlinkingOrEligiblePartners(unit);
            Button groupBtn = new Button
            {
                Content = "Apply Nearby",
                FontSize = 10f,
                FontWeight = FontWeights.SemiBold,
                Height = 20f,
                Padding = new Thickness(8f, 1f, 8f, 1f),
                BorderThickness = new Thickness(1f),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = hasNearbySites ? Visibility.Visible : Visibility.Collapsed
            };
            groupBtn.Click += (s, e) =>
            {
                EwCounterArmManager.SetGroupMode(unit, EwCounterArmManager.GetMode(unit));
                OnStateChanged();
            };
            AttachTooltip(groupBtn, "Apply Counter-ARM Mode Nearby",
                "Applies this site's current Counter-ARM mode to all eligible allied SAM sites and ground radars in the same formation or within 8 nmi.",
                "Blinking partners must be 0.25–8 nmi apart.");
            Grid.SetColumn(groupBtn, 1);
            hdrGrid.Children.Add(groupBtn);
            outer.Children.Add(hdrGrid);

            var stack = new StackPanel { Orientation = Orientation.Vertical };

            Button offBtn = MakeSegmentedButton("Off", () =>
            {
                EwCounterArmManager.SetMode(unit, CounterArmMode.Off);
                OnStateChanged();
            }, "Counter-ARM: Off (Manual)",
                "Crew will not automatically shut down radars when an anti-radiation missile is detected.");

            Button shutoffBtn = MakeSegmentedButton("Auto-Shutoff", () =>
            {
                EwCounterArmManager.SetMode(unit, CounterArmMode.AutoShutoff);
                OnStateChanged();
            }, "Counter-ARM: Auto-Shutoff",
                "Crew reacts with a human CIC delay (4-10s) and shuts down search & FCR radars for 20-45s. Armed SAM sites hold radars ON to intercept ARMs (when capable) or defend against non-ARM strikes and close attackers.");

            Button blinkBtn = MakeSegmentedButton("Blinking", () =>
            {
                EwCounterArmManager.SetMode(unit, CounterArmMode.Blinking);
                OnStateChanged();
            }, "Counter-ARM: 2-Site Blinking",
                "Alternates radar emissions every 14-18s with a nearby allied land radar site (0.25-8 nm) to seduce legacy ARMs while maintaining intermittent coverage.");

            stack.Children.Add(MakeSegmentedRow(marginBottom: 5f, offBtn, shutoffBtn, blinkBtn));

            var statusText = new TextBlock
            {
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                TextWrapping = TextWrapping.Wrap
            };
            stack.Children.Add(statusText);

            _refreshers.Add(() =>
            {
                bool avail = EwConfig.EnableCounterArmDoctrine && EwCounterArmManager.IsEligibleUnit(unit);
                outer.Visibility = avail ? Visibility.Visible : Visibility.Collapsed;
                if (!avail)
                    return;

                groupBtn.Visibility = EwCounterArmManager.HasGroupBlinkingOrEligiblePartners(unit)
                    ? Visibility.Visible : Visibility.Collapsed;
                StyleAmberToggleButton(groupBtn, false);

                EwCounterArmManager.TryGetUnitView(unit, GameTime.missionElapsedTime, out CounterArmUnitView view);
                StyleAmberToggleButton(offBtn, view.Mode == CounterArmMode.Off);
                StyleAmberToggleButton(shutoffBtn, view.Mode == CounterArmMode.AutoShutoff);
                StyleAmberToggleButton(blinkBtn, view.Mode == CounterArmMode.Blinking);

                switch (view.Phase)
                {
                    case CounterArmUnitPhase.Reacting:
                        statusText.Foreground = BrushTextAmber;
                        statusText.Text = view.StatusDetail == "ARM inbound"
                            ? $"CIC reacting to ARM ({view.NearestArmDistNm:0.0} nm) — dark in {view.RemainingSeconds:0.0}s"
                            : $"{view.StatusDetail} — {view.RemainingSeconds:0.0}s";
                        break;
                    case CounterArmUnitPhase.WarmingUp:
                        statusText.Foreground = BrushTextAmber;
                        statusText.Text = $"Re-radiating — {view.RemainingSeconds:0.0}s";
                        break;
                    case CounterArmUnitPhase.Dark:
                        statusText.Foreground = BrushTextAmber;
                        statusText.Text = string.IsNullOrEmpty(view.PartnerName)
                            ? view.StatusDetail == "Dark"
                                ? $"DARK (Counter-ARM) — {view.RemainingSeconds:0.0}s remaining"
                                : $"{view.StatusDetail} — {view.RemainingSeconds:0.0}s"
                            : $"DARK (Blinking w/ {view.PartnerName}) — {view.RemainingSeconds:0.0}s";
                        break;
                    case CounterArmUnitPhase.BlinkTransmit:
                        statusText.Foreground = BrushCyan;
                        statusText.Text = string.IsNullOrEmpty(view.PartnerName)
                            ? $"Blink Transmitting — swap in {view.RemainingSeconds:0.0}s"
                            : $"Blink Transmitting (w/ {view.PartnerName}) — swap in {view.RemainingSeconds:0.0}s";
                        break;
                    case CounterArmUnitPhase.TriageHoldActive:
                        statusText.Foreground = BrushTextAmber;
                        statusText.Text = string.IsNullOrEmpty(view.StatusDetail)
                            ? "Triage: Holding radars ON"
                            : view.StatusDetail;
                        break;
                    case CounterArmUnitPhase.ManualOverride:
                        statusText.Foreground = BrushCyan;
                        statusText.Text = "Manual radar override — Player Priority active";
                        break;
                    case CounterArmUnitPhase.Standby:
                        statusText.Foreground = BrushTextLight;
                        statusText.Text = view.Mode == CounterArmMode.Blinking
                            ? "Standby — 2-Site Blinking armed"
                            : "Standby — Auto-Shutoff armed";
                        break;
                    default:
                        statusText.Foreground = BrushTextMuted;
                        statusText.Text = string.Equals(view.StatusDetail, "EMCON", StringComparison.OrdinalIgnoreCase)
                            ? "EMCON active"
                            : "Manual control (Counter-ARM Off)";
                        break;
                }
            });

            outer.Children.Add(MakeCard(stack, marginBottom: marginBottom));
            return outer;
        }

        private static string FriendlyShotCallerRole(ShotCallerRole role) => role switch
        {
            ShotCallerRole.FlightLead => "Lead",
            ShotCallerRole.FlankCover => "Flank Cover",
            ShotCallerRole.BandSplitStack => "Band Split",
            ShotCallerRole.OuterPicket => "Outer Picket",
            ShotCallerRole.CloseEscort => "Close Escort",
            ShotCallerRole.ManualOverride => "Manual",
            _ => "Standby"
        };

        private static string FriendlyBandLabel(JammerFocusBand band) => band switch
        {
            JammerFocusBand.AirSearch => "Search (S/L)",
            JammerFocusBand.FireControl => "FCR (X/Ku)",
            JammerFocusBand.MissileSeekers => "Seekers",
            _ => "Auto Band"
        };

        private Button MakeSegmentedButton(string label, Action onClick, string tipTitle, string tipBody, float height = 23f)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 10.5f,
                Height = height,
                Padding = new Thickness(4f, 1f, 4f, 1f),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1f),
                Background = BrushBtnInactive,
                BorderBrush = BrushCardBorder,
                Foreground = BrushTextLight
            };
            btn.Click += (s, e) => onClick();
            if (!string.IsNullOrEmpty(tipBody))
                AttachTooltip(btn, tipTitle, tipBody, "");
            return btn;
        }

        private static Grid MakeSegmentedRow(float marginBottom, params Button[] buttons)
        {
            var grid = new Grid { Margin = new Thickness(0f, 0f, 0f, marginBottom) };
            for (int i = 0; i < buttons.Length; i++)
            {
                if (i > 0)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                Grid.SetColumn(buttons[i], i * 2);
                grid.Children.Add(buttons[i]);
            }
            return grid;
        }

        private static Grid MakeLabeledSegmentedRow(string labelText, float marginBottom, params Button[] buttons)
        {
            var grid = new Grid { Margin = new Thickness(0f, 0f, 0f, marginBottom) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lbl = new TextBlock
            {
                Text = labelText,
                Foreground = BrushTextMuted,
                FontSize = 10f,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            for (int i = 0; i < buttons.Length; i++)
            {
                if (i > 0)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                Grid.SetColumn(buttons[i], 1 + i * 2);
                grid.Children.Add(buttons[i]);
            }
            return grid;
        }

        private static void StyleSegmentedButton(Button btn, bool selected)
        {
            if (selected)
            {
                btn.Background = BrushCyan;
                btn.BorderBrush = BrushCyan;
                btn.Foreground = BrushTextDark;
                btn.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                btn.Background = BrushBtnInactive;
                btn.BorderBrush = BrushCardBorder;
                btn.Foreground = BrushTextLight;
                btn.FontWeight = FontWeights.Normal;
            }
        }

        private static void StyleAmberToggleButton(Button btn, bool active, bool isPrimaryCta = false)
        {
            if (active)
            {
                btn.Background = BrushBtnActive;
                btn.BorderBrush = BrushTextAmber;
                btn.Foreground = BrushTextDark;
                btn.FontWeight = isPrimaryCta ? FontWeights.Bold : FontWeights.SemiBold;
            }
            else
            {
                btn.Background = BrushBtnInactive;
                btn.BorderBrush = BrushCardBorder;
                btn.Foreground = BrushTextMuted;
                btn.FontWeight = FontWeights.Normal;
            }
        }

        private static void StyleDangerOutlineButton(Button btn, bool enabled)
        {
            btn.IsEnabled = enabled;
            if (enabled)
            {
                btn.Background = BrushBgInner;
                btn.BorderBrush = BrushRed;
                btn.Foreground = BrushRed;
                btn.FontWeight = FontWeights.SemiBold;
                btn.Opacity = 1.0f;
            }
            else
            {
                btn.Background = BrushBtnInactive;
                btn.BorderBrush = BrushCardBorder;
                btn.Foreground = BrushTextMuted;
                btn.FontWeight = FontWeights.Normal;
                btn.Opacity = 0.45f;
            }
        }

        private static void StyleStatusPill(Border border, TextBlock text, string label, Brush bg, Brush borderBrush, Brush fg)
        {
            text.Text = label;
            text.Foreground = fg;
            border.Background = bg;
            border.BorderBrush = borderBrush;
        }

        private static Button CrewButton(string label) => new Button
        {
            Content = label, FontSize = 10.5f, Background = BrushBtnInactive, Foreground = BrushCyan,
            BorderBrush = BrushCardBorder, BorderThickness = new Thickness(1f),
            Padding = new Thickness(5f, 1f, 5f, 1f), Margin = new Thickness(5f, 0f, 0f, 0f)
        };

        private void RefreshCrew()
        {
            if (_crewToggle == null) return;
            if (!EwAutoCrewManager.TryGetUnitView(_unit, out var v) || !_unit.IsPlayerObject || !EwConfig.EnableAutoEwCrew)
            {
                _crewToggle.Visibility = _crewGroup.Visibility = _crewUnlock.Visibility = Visibility.Collapsed;
                return;
            }
            _crewToggle.Visibility = Visibility.Visible;
            _crewToggle.Content = v.Enabled ? "Auto-EW: ON" : "Auto-EW: OFF";
            StyleAmberToggleButton(_crewToggle, v.Enabled);
            _crewGroup.Visibility = _unit.Formation?.Stations?.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            _crewUnlock.Visibility = v.Enabled && v.LockedKnobs != AutoEwKnob.None ? Visibility.Visible : Visibility.Collapsed;
            if (v.Enabled)
            {
                _policyBadgeText.Text = "Crew";
                _resetFleetBtn.Visibility = Visibility.Visible;
            }
            _crewTip.Text = v.Enabled
                ? $"Auto-EW ON  ·  Next CIC review in {v.SecondsToNextEval:0.0} s" +
                  (v.C2Slowed ? "  ·  C2 disruption slows decisions" : "") +
                  $"\nLast action  {v.LastAction}\nManual locks  {v.LockedKnobs}"
                : "Auto-EW OFF\nDelegate posture, jammer focus, airborne power and Surge. Manual changes lock individual controls.";
        }

        private void RefreshHeaderAndMeters()
        {
            bool custom = EwUnitStateManager.HasAnyUnitOverride(_unit);
            _policyBadgeText.Text = custom ? "Custom Unit Override" : "Using Fleet Policy";
            _policyBadgeText.Foreground = custom ? BrushTextAmber : BrushTextLight;
            _policyBadgeBorder.BorderBrush = custom ? BrushTextAmber : BrushCardBorder;
            _resetFleetBtn.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            RefreshCrew();

            bool profOn = Ew3DProfileWindow.IsOpen;
            _profile3DBtn.Content = profOn ? "3D Profile: ON" : "3D Profile";
            _profile3DBtn.Background = profOn ? BrushCyan : BrushBtnInactive;
            _profile3DBtn.Foreground = profOn ? BrushTextDark : BrushTextLight;
            _profile3DBtn.BorderBrush = profOn ? BrushCyan : BrushCardBorder;

            bool mapOn = EwConfig.EnableMapOverlay;
            _mapMasterBtn.Content = mapOn ? "Map Overlay: ON" : "Map Overlay: OFF";
            _mapMasterBtn.Background = mapOn ? BrushBtnActive : BrushBtnInactive;
            _mapMasterBtn.Foreground = mapOn ? BrushTextDark : BrushTextLight;
            _mapMasterBtn.BorderBrush = mapOn ? BrushBtnActive : BrushCardBorder;

            float activeRangeNm = GetActiveSearchRangeNm(_unit, out bool anyActiveSteer, out SensorSystemRadar activeSearch, out RadarEwProfile activeProfile);
            _radarBaseRangeLabel.Text = activeRangeNm > 0.5f ? $"Active Max: {activeRangeNm:0} nm" : "EMCON (Radars OFF)";

            RadarEnergyMode effMode = anyActiveSteer
                ? EwUnitStateManager.GetEffectiveRadarMode(_unit, activeSearch, in activeProfile)
                : RadarEnergyMode.Balanced;

            EwPhysicsMath.ComputeRadarModeFactors(effMode, in activeProfile, targetInJamCorridor: true, out float _, out _, out float esmMult);
            EwPhysicsMath.ComputeRadarModeFactors(effMode, in activeProfile, targetInJamCorridor: false, out _, out float flankMult, out _);

            if (activeRangeNm <= 0.5f)
            {
                _impactModePill.Text = "EMCON Silent";
                _corridorValText.Text = "0 nm (Radar OFF)";
                SetBarWidth(_corridorBarFill, 0.04f, BrushTrackBg);
                _flankValText.Text = "0 nm (Radar OFF)";
                SetBarWidth(_flankBarFill, 0.04f, BrushTrackBg);
                _esmValText.Text = "0 nm (Silent)";
                SetBarWidth(_esmBarFill, 0.04f, BrushGreen);
                _btWarningText.Visibility = Visibility.Collapsed;
                return;
            }

            _impactModePill.Text = effMode switch
            {
                RadarEnergyMode.Lpi => "Stealth Emissions",
                RadarEnergyMode.BurnThrough => "Burn-Through",
                _ => "Balanced"
            };

            float baseSearch = activeRangeNm;
            float flankNm = baseSearch * flankMult;
            float esmBaseNm = baseSearch * 1.35f;
            float esmNm = esmBaseNm * (float)Math.Sqrt(Math.Max(0.05f, esmMult));

            bool liveJammed = EwUnitStateManager.EvaluateLiveIncomingJammers(
                _unit,
                activeSearch,
                in activeProfile,
                out _,
                out _,
                out _,
                out _,
                out float liveCorrLossPct);

            bool liveEmi = EwUnitStateManager.EvaluateLiveFriendlyEmi(
                _unit,
                out _,
                out _,
                out _,
                out _,
                out float liveEmiLossPct,
                onlyRadar: activeSearch);

            float effectiveLossPct = liveJammed
                ? Math.Max(liveCorrLossPct, liveEmi ? liveEmiLossPct : 0f)
                : (liveEmi ? liveEmiLossPct : 0f);

            float corridorNm;
            if (liveJammed || liveEmi)
            {
                corridorNm = Math.Max(4f, baseSearch * (1f - effectiveLossPct / 100f));
            }
            else
            {
                float fallbackBase = baseSearch * 0.35f;
                corridorNm = effMode == RadarEnergyMode.BurnThrough
                    ? Math.Min(baseSearch, fallbackBase * 1.34f)
                    : (effMode == RadarEnergyMode.Lpi ? Math.Min(baseSearch, fallbackBase * 0.78f) : fallbackBase);
            }

            string corrTag = effMode == RadarEnergyMode.BurnThrough
                ? " (+34%)"
                : (effMode == RadarEnergyMode.Lpi
                    ? " (-22%)"
                    : (liveJammed ? " (jammed)" : (liveEmi ? " (EMI)" : " (baseline)")));
            _corridorValText.Text = $"{corridorNm:0} nm{corrTag}";
            SetBarWidth(_corridorBarFill, corridorNm / Math.Max(1f, baseSearch), effMode == RadarEnergyMode.BurnThrough ? BrushTextAmber : BrushCyan);

            _flankValText.Text = $"{flankNm:0} nm ({flankMult * 100f:0}%)";
            SetBarWidth(_flankBarFill, flankMult, effMode == RadarEnergyMode.BurnThrough ? BrushRed : BrushCyan);

            float esmGrowthPct = (float)((Math.Sqrt(Math.Max(0.05f, esmMult)) - 1.0) * 100.0);
            string esmTag = effMode == RadarEnergyMode.BurnThrough
                ? $" (+{esmGrowthPct:0}% Risk!)"
                : (effMode == RadarEnergyMode.Lpi ? " (Stealthy)" : " (Normal)");
            _esmValText.Text = $"{esmNm:0} nm{esmTag}";
            SetBarWidth(_esmBarFill, Math.Clamp(esmNm / (esmBaseNm * 1.75f), 0f, 1f), effMode == RadarEnergyMode.BurnThrough ? BrushRed : (effMode == RadarEnergyMode.Lpi ? BrushGreen : BrushTextAmber));

            if (EwUnitStateManager.IsRadarBurnThroughCappedByJamBus(_unit))
            {
                _btWarningText.Visibility = Visibility.Visible;
                _btWarningText.Text = "Shared Electrical Bus: Burn-Through capped at Balanced while jamming pods are active.";
            }
            else if (effMode == RadarEnergyMode.BurnThrough)
            {
                _btWarningText.Visibility = Visibility.Visible;
                _btWarningText.Text = activeProfile.Tier == RadarEccmTier.AESA || activeProfile.Tier == RadarEccmTier.LPI
                    ? $"Cost: +{esmGrowthPct:0}% enemy ESM detection range & {(1f - flankMult) * 100f:0}% flank search loss."
                    : $"Cost: +{esmGrowthPct:0}% enemy ESM range, higher ARM lock risk, and {(1f - flankMult) * 100f:0}% PESA flank loss.";
            }
            else
            {
                _btWarningText.Visibility = Visibility.Collapsed;
            }
        }

        internal void RefreshLiveStatus(bool force = false)
        {
            if (_disposed || _unit == null || _unit.IsDestroyed)
                return;

            double unscaledNow = UnityEngine.Time.unscaledTime;
            if (!force && unscaledNow - _lastStatusRefresh < 0.35 && unscaledNow >= _lastStatusRefresh)
                return;

            _lastStatusRefresh = unscaledNow;
            if (_crewRevision != EwAutoCrewManager.PlayerRevision)
            {
                _crewRevision = EwAutoCrewManager.PlayerRevision;
                OnStateChanged();
            }
            else
            {
                RefreshCrew();
            }
            RefreshPassiveIntercepts();
            RefreshC2();

            bool jammed = EwUnitStateManager.EvaluateLiveIncomingJammers(
                _unit,
                _primarySearchRadar,
                in _primaryProfile,
                out int jamCount,
                out _,
                out float jamBrg,
                out _,
                out float corrLossPct,
                out float jamElevDeg,
                out float lookUnderLossPct);

            bool hasEmi = EwUnitStateManager.EvaluateLiveFriendlyEmi(
                _unit,
                out string emiSrc,
                out string emiRadar,
                out float emiBrg,
                out float emiDistNm,
                out float emiLoss);

            if (jammed)
            {
                int trueJamBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(jamBrg, _unit.Position.Value)) % 360;
                _spectrumBadge.Background = BrushRed;
                _spectrumBadgeText.Text = $"JAMMED @ {trueJamBrg:000}°";
                _spectrumBadgeText.Foreground = BrushTextLight;
                _spectrumSourceText.Text = $"Hostile jamming · Brg {trueJamBrg:000}° ({jamCount} active)";
                if (jamElevDeg >= 3.0f)
                {
                    string luVerdict = lookUnderLossPct < 15f
                        ? (_primaryProfile.Is3DPencilBeam ? "3D Pencil Clear" : "Clear")
                        : (lookUnderLossPct < 45f ? "Partial" : (_primaryProfile.Is3DPencilBeam ? "Degraded" : "2D Fan Blinded"));
                    _spectrumLossText.Text = $"Jam-Alt ({jamElevDeg:0}°) Loss: -{corrLossPct:0}%  ·  Sea-Level Look-Under: -{lookUnderLossPct:0}% ({luVerdict})";
                    _spectrumLossText.TextWrapping = TextWrapping.Wrap;
                }
                else
                {
                    _spectrumLossText.Text = $"Corridor Range Loss: -{corrLossPct:0}%";
                }
                _spectrumLossText.Foreground = BrushTextAmber;
            }
            else if (hasEmi)
            {
                int trueEmiBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(emiBrg, _unit.Position.Value)) % 360;
                _spectrumBadge.Background = BrushBtnActive;
                _spectrumBadgeText.Text = $"EMI @ {trueEmiBrg:000}°";
                _spectrumBadgeText.Foreground = BrushTextDark;
                _spectrumSourceText.Text = "Hostile Jamming: None in mainlobe/sidelobes";
                _spectrumLossText.Text = $"Corridor Range Loss (EMI): -{emiLoss:0}%";
                _spectrumLossText.Foreground = BrushTextAmber;
            }
            else
            {
                _spectrumBadge.Background = BrushGreen;
                _spectrumBadgeText.Text = "SPECTRUM CLEAR";
                _spectrumBadgeText.Foreground = BrushTextDark;
                _spectrumSourceText.Text = "Hostile Jamming: None in mainlobe/sidelobes";
                _spectrumLossText.Text = "Corridor Range Loss: 0%";
                _spectrumLossText.Foreground = BrushTextMuted;
            }

            if (hasEmi)
            {
                _spectrumEmiText.Text = emiDistNm > 0.1f
                    ? $"Friendly Interference: {emiSrc} -> {emiRadar} (-{emiLoss:0}%, {emiDistNm:0.0} nm)"
                    : $"Friendly Interference: {emiSrc} -> {emiRadar} (-{emiLoss:0}%)";
                _spectrumEmiText.Foreground = BrushTextAmber;
            }
            else
            {
                _spectrumEmiText.Text = "Friendly Interference: None";
                _spectrumEmiText.Foreground = BrushTextMuted;
            }

            EwDatalinkManager.EvaluateLiveUnitDatalinkStatus(
                _unit,
                out int dlJamPeers,
                out int dlTotalPeers,
                out _,
                out _,
                out int dlUplinks,
                out int dlTier1Jammed,
                out int dlTier1Total,
                _dlPeerScratch,
                _dlUplinkScratch);
            int legacyJammed = dlJamPeers - dlTier1Jammed;
            int legacyTotal = dlTotalPeers - dlTier1Total;
            string uplinkSuffix = dlUplinks > 0 ? $" · {dlUplinks} missile uplink(s) degraded" : string.Empty;

            string peerNoun = dlTotalPeers == 1 ? "peer" : "peers";
            bool available = EwDatalinkManager.CanEvaluatePeerStatus(_unit);
            bool simulatedOutage = SPEAR.CEC.CecPlugin.IsLoaded && SPEAR.CEC.CecModuleSimulation.IsOffline(_unit);
            bool noTacticalDatalink = false;
            if (SPEAR.CEC.CecPlugin.IsLoaded)
            {
                var cecProf = SPEAR.CEC.CecCapability.GetPlatformProfile(_unit);
                noTacticalDatalink = cecProf.CecTier == SPEAR.CEC.CecTier.Tier0 || cecProf.Datalinks == SPEAR.CEC.DatalinkStandard.None;
            }
            if (simulatedOutage)
            {
                _spectrumDatalinkText.Text = $"Datalink / CEC: Simulated CEC offline · radar damage{uplinkSuffix}";
                _spectrumDatalinkText.Foreground = BrushTextAmber;
            }
            else if (noTacticalDatalink && dlUplinks == 0)
            {
                _spectrumDatalinkText.Text = "Datalink / CEC: None equipped";
                _spectrumDatalinkText.Foreground = BrushTextMuted;
            }
            else if (!available)
            {
                _spectrumDatalinkText.Text = "Datalink / CEC: Unavailable";
                _spectrumDatalinkText.Foreground = BrushTextMuted;
            }
            else if (dlTier1Total > 0 && dlTier1Jammed == 0 && legacyJammed > 0)
            {
                _spectrumDatalinkText.Text = $"Datalink / CEC: CEC clear ({dlTier1Total} evaluated) · {legacyJammed}/{legacyTotal} legacy jammed{uplinkSuffix}  [hover]";
                _spectrumDatalinkText.Foreground = BrushTextAmber;
            }
            else if (dlTier1Jammed > 0)
            {
                _spectrumDatalinkText.Text = legacyTotal > 0
                    ? $"Datalink / CEC: JAMMED — CEC ({dlTier1Jammed}/{dlTier1Total}) · {legacyJammed}/{legacyTotal} legacy disrupted{uplinkSuffix}  [hover]"
                    : $"Datalink / CEC: JAMMED — CEC ({dlTier1Jammed}/{dlTier1Total}) disrupted{uplinkSuffix}  [hover]";
                _spectrumDatalinkText.Foreground = BrushRed;
            }
            else if (dlJamPeers > 0)
            {
                _spectrumDatalinkText.Text = $"Datalink / CEC: JAMMED — {dlJamPeers}/{dlTotalPeers} peers disrupted{uplinkSuffix}  [hover]";
                _spectrumDatalinkText.Foreground = BrushRed;
            }
            else if (dlUplinks > 0)
            {
                _spectrumDatalinkText.Text = $"Datalink / CEC: {dlTotalPeers} {peerNoun} evaluated{uplinkSuffix}  [hover]";
                _spectrumDatalinkText.Foreground = BrushTextAmber;
            }
            else if (dlTotalPeers > 0)
            {
                _spectrumDatalinkText.Text = $"Datalink / CEC: EW clear · {dlTotalPeers} {peerNoun} evaluated  [hover]";
                _spectrumDatalinkText.Foreground = BrushTextMuted;
            }
            else
            {
                _spectrumDatalinkText.Text = "Datalink / CEC: No peers evaluated";
                _spectrumDatalinkText.Foreground = BrushTextMuted;
            }

            int relayedPeers = 0, relayedUplinks = 0;
            for (int i = 0; i < _dlPeerScratch.Count; i++) if (_dlPeerScratch[i].IsRelayed) relayedPeers++;
            for (int i = 0; i < _dlUplinkScratch.Count; i++) if (_dlUplinkScratch[i].Relayed) relayedUplinks++;
            if (available && !simulatedOutage && (relayedPeers + relayedUplinks > 0))
            {
                string peerPart = relayedPeers > 0 ? $"{relayedPeers} {(relayedPeers == 1 ? "peer" : "peers")}" : string.Empty;
                string uplinkPart = relayedUplinks > 0 ? $"{relayedUplinks} {(relayedUplinks == 1 ? "uplink" : "uplinks")}" : string.Empty;
                string relaySummary = peerPart.Length > 0 && uplinkPart.Length > 0
                    ? $"{peerPart} · {uplinkPart} relayed"
                    : $"{peerPart}{uplinkPart} relayed";
                string statusPart = dlJamPeers > 0 ? $" · {dlJamPeers} disrupted" : " · EW clear";
                _spectrumDatalinkText.Text = $"Datalink / CEC: {relaySummary}{statusPart}{uplinkSuffix}  [hover]";
                _spectrumDatalinkText.Foreground = dlJamPeers > 0 ? BrushTextAmber : BrushCyan;
            }
            UpdateDatalinkTooltip(available, simulatedOutage);

            RefreshSurgeAndEscortReadout();
            _refreshEmitterPower?.Invoke();
            RefreshHeaderAndMeters();
        }

        private static string InterceptBand(EwPassiveIntercepts.Contact c) =>
            c.Band == Globals.Frequency.Undefined ? "Band unconfirmed" : c.Band.ToString().Replace("_", " ");

        private static string InterceptStatus(EwPassiveIntercepts.Contact c, bool live, double now)
        {
            int percent = (int)(c.Progress * 100f);
            if (live)
                return c.Classified ? "Emitter classified" : c.Progress > 0f ? $"Identifying {percent}%" : "Signal detected";
            string age = $"Last heard {Math.Max(0d, now - c.LastHeard):0} s ago";
            return c.Classified ? age : $"{age} · Paused {percent}%";
        }

        private void RefreshPassiveIntercepts()
        {
            bool available = EwPassiveIntercepts.HasReceiver(_unit, out var tier, out float reception);
            _elint.Visibility = _passiveInterceptCard.Visibility = EwConfig.EnableMod && available && _unit.IsPlayerObject
                ? Visibility.Visible : Visibility.Collapsed;
            if (_passiveInterceptCard.Visibility == Visibility.Collapsed) return;

            bool passive = EwPassiveIntercepts.HasPassiveReceiver(_unit);
            bool receiverActive = EwPassiveIntercepts.GetForUnit(_unit, _passiveIntercepts);
            bool listening = EwPassiveIntercepts.ListeningOnUnit(_unit);
            _receiverSummary.Text = receiverActive
                ? EwElintWindow.Summary(_unit, tier, reception, _passiveIntercepts)
                : "Receiver inactive";
            _lookThrough.Visibility = passive && tier != ReceiverTier.Wideband && (_unit._obp?._ecmSystems?.Count ?? 0) > 0
                ? Visibility.Visible : Visibility.Collapsed;
            bool auto = EwReceiverModel.Auto(_unit);
            _lookThrough.Content = auto ? "Look-through · Auto" : "Look-through · Continuous";
            StyleAmberToggleButton(_lookThrough, auto);
            // Keep the first-pass jammer list independent of the expanded live console.
            _passiveIntercepts.RemoveAll(static item => item.Contact.Radar || item.Contact.Relay);
            _passiveInterceptText.Visibility = passive ? Visibility.Visible : Visibility.Collapsed;
            _passiveInterceptDetailsButton.Visibility = _passiveIntercepts.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            if (_passiveIntercepts.Count == 0)
            {
                _passiveInterceptText.Text = listening ? "No jammer intercepts" : "Passive receiver inactive";
                _passiveInterceptDetails.Text = "";
                _passiveInterceptDetails.Visibility = Visibility.Collapsed;
                return;
            }

            _passiveIntercepts.Sort(static (a, b) =>
            {
                int byLive = b.Live.CompareTo(a.Live);
                return byLive != 0 ? byLive : b.Contact.LastHeard.CompareTo(a.Contact.LastHeard);
            });
            _passiveInterceptSummary.Clear();
            _passiveInterceptDetail.Clear();
            double now = GameTime.missionElapsedTime;
            if (!listening)
                _passiveInterceptSummary.Append("Passive receiver inactive");
            int groups = 0, otherLive = 0, otherSilent = 0;
            for (int i = 0; i < _passiveIntercepts.Count; i++)
            {
                var (first, live) = _passiveIntercepts[i];
                int previous = 0;
                while (previous < i && _passiveIntercepts[previous].Contact.Platform != first.Platform)
                    previous++;
                if (previous != i)
                    continue;
                if (++groups > 4)
                {
                    if (live) otherLive++;
                    else otherSilent++;
                    continue;
                }

                int emitters = 0;
                string platform = first.PlatformName;
                for (int j = i; j < _passiveIntercepts.Count; j++)
                {
                    var (c, current) = _passiveIntercepts[j];
                    if (c.Platform != first.Platform)
                        continue;
                    emitters++;
                    platform ??= c.PlatformName;
                    if (_passiveInterceptDetail.Length != 0)
                        _passiveInterceptDetail.AppendLine();
                    _passiveInterceptDetail.Append($"{groups}.{emitters} · {c.Bearing:000}° · ")
                        .Append(c.EmitterName ?? "Unknown jammer").Append(" · ")
                        .Append(InterceptStatus(c, current, now)).Append(" · ").Append(InterceptBand(c));
                }
                if (_passiveInterceptSummary.Length != 0)
                    _passiveInterceptSummary.AppendLine();
                _passiveInterceptSummary.Append($"{groups}. {first.EmitterName ?? "Unknown jammer"} · {first.Bearing:000}°");
                if (platform != null)
                    _passiveInterceptSummary.Append(" · ").Append(platform);
                else if (first.Classified)
                    _passiveInterceptSummary.Append(" · Platform unknown");
                if (emitters > 1)
                    _passiveInterceptSummary.Append($" (+{emitters - 1} more)");
                _passiveInterceptSummary.AppendLine().Append(InterceptStatus(first, live, now))
                    .Append(" · ").Append(InterceptBand(first));
            }
            if (otherLive > 0)
                _passiveInterceptSummary.AppendLine().Append($"+{otherLive} active");
            if (otherSilent > 0)
                _passiveInterceptSummary.AppendLine().Append($"+{otherSilent} earlier");
            _passiveInterceptText.Text = _passiveInterceptSummary.ToString();
            _passiveInterceptDetails.Text = _passiveInterceptDetail.ToString();
        }

        private void RefreshSurgeAndEscortReadout()
        {
            if (_unit == null)
                return;

            bool hasPodState = EwMultiPodAndSurgeManager.GetPodAndEscortSummary(_unit, out UnitPodAndSurgeState st);
            if (_surgeBtn != null)
            {
                EwMultiPodAndSurgeManager.GetThermalState(_unit, out float heat, out bool isSurging, out bool isOverheated);
                int heatPct = (int)Math.Round(Math.Clamp(heat, 0f, 1f) * 100f);
                _thermalValText.Text = isOverheated ? $"COOLING ({heatPct}%)" : $"{heatPct}%";
                _thermalBarFill.Width = 135f * Math.Max(0.05f, Math.Clamp(heat, 0f, 1f));
                _thermalBarFill.Background = isOverheated ? BrushRed : (isSurging ? BrushTextAmber : BrushGreen);

                bool isActivelyJamming = hasPodState && st.PrimaryJammer != null;

                if (isOverheated)
                {
                    _surgeBtn.Content = "COOLING";
                    _surgeBtn.Background = BrushRed;
                    _surgeBtn.Foreground = BrushTextLight;
                    _surgeBtn.BorderBrush = BrushRed;
                    _surgeBtn.Opacity = 1f;
                    _surgeBtn.IsEnabled = false;
                }
                else if (isSurging)
                {
                    _surgeBtn.Content = "SURGING!";
                    _surgeBtn.Background = BrushBtnActive;
                    _surgeBtn.Foreground = BrushTextDark;
                    _surgeBtn.BorderBrush = BrushBtnActive;
                    _surgeBtn.Opacity = 1f;
                    _surgeBtn.IsEnabled = true;
                }
                else if (!isActivelyJamming)
                {
                    _surgeBtn.Content = "SURGE (JAM FIRST)";
                    _surgeBtn.Background = BrushBtnInactive;
                    _surgeBtn.Foreground = BrushTextMuted;
                    _surgeBtn.BorderBrush = BrushCardBorder;
                    _surgeBtn.Opacity = 0.65f;
                    _surgeBtn.IsEnabled = false;
                }
                else
                {
                    _surgeBtn.Content = "SURGE: OFF";
                    _surgeBtn.Background = BrushBtnInactive;
                    _surgeBtn.Foreground = BrushTextLight;
                    _surgeBtn.BorderBrush = BrushCardBorder;
                    _surgeBtn.Opacity = 1f;
                    _surgeBtn.IsEnabled = true;
                }
            }

            if (_podSplitText != null && hasPodState)
            {
                if (st.PrimaryJammer != null)
                {
                    int activePods = st.CorridorPodCount + st.SecondaryPodCount;
                    _podSplitText.Text = st.SecondaryPodCount > 0
                        ? $"Pods: {activePods}/{st.TotalOffensivePods} active ({st.CorridorPodCount} Corridor · {st.SecondaryPodCount} Auto-Secondary)"
                        : $"Pods: {activePods}/{st.TotalOffensivePods} active ({st.CorridorPodCount} Corridor)";
                    _escortBubbleText.Text = st.EffectiveCoverRangeNm > 0.1f
                        ? $"Escort Bubble: {st.EffectiveCoverRangeNm:0.0} nm (Screening {st.ScreenedFriendlyCount} friendly)"
                        : "Escort Bubble: Inactive";
                    _escortBubbleText.Foreground = st.ScreenedFriendlyCount > 0 ? BrushGreen : BrushCyan;

                    string bands = FormatBandMask(st.FocusedBandMask);
                    _threatBandsText.Text = string.IsNullOrEmpty(bands)
                        ? "Active Threat Bands: None detected"
                        : $"Active Threat Bands: {bands}";

                    if (_multiBeamStatusText != null)
                    {
                        if (st.PrimaryArchitecture == EcmArchitecture.MultiBeamAESA)
                        {
                            _multiBeamStatusText.Visibility = Visibility.Visible;
                            int activeB = Math.Max(1, st.ActiveVirtualBeamCount);
                            float reachPct = (float)Math.Pow(AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(activeB), 0.25) * 100f;
                            if (st.UncoveredThreatBearingCount > 0)
                            {
                                _multiBeamStatusText.Text = $"Active Beams: {activeB}/3 ({reachPct:0}% reach) — SATURATED ({st.UncoveredThreatBearingCount} Threat(s) Uncovered)";
                                _multiBeamStatusText.Foreground = BrushTextAmber;
                            }
                            else
                            {
                                string targets = activeB == 3
                                    ? $" · Split: {st.VirtualBeam2Label}, {st.VirtualBeam3Label}"
                                    : (activeB == 2 ? $" · Split: {st.VirtualBeam2Label}" : string.Empty);
                                _multiBeamStatusText.Text = $"Active Beams: {activeB}/3 ({reachPct:0}% reach){targets}";
                                _multiBeamStatusText.Foreground = BrushCyan;
                            }
                        }
                        else
                        {
                            _multiBeamStatusText.Visibility = Visibility.Collapsed;
                        }
                    }
                }
                else
                {
                    _podSplitText.Text = $"Pods: {st.TotalOffensivePods} mounted (Standby — Issue Jam Order)";
                    _escortBubbleText.Text = "Escort Bubble: Standby (Requires active Jam order)";
                    _escortBubbleText.Foreground = BrushTextMuted;
                    _threatBandsText.Text = "Active Threat Bands: None";
                    if (_multiBeamStatusText != null)
                        _multiBeamStatusText.Visibility = Visibility.Collapsed;
                }
            }

            if (_airbornePowerTelemetryText != null)
            {
                if (_unit is Aircraft ac && hasPodState)
                {
                    _airbornePowerTelemetryText.Visibility = Visibility.Visible;
                    float ratPct = st.LiveRatPowerMult * 100f;
                    float fuelPct = (st.LiveFuelDragMult - 1f) * 100f;
                    string altStr = st.LiveAltCoolPct >= 0f ? $"+{st.LiveAltCoolPct:0}%" : $"{st.LiveAltCoolPct:0}%";
                    string busStr = st.LiveQuietJamming ? "Quiet Bus" : (st.BusClass == AirframeEwBusClass.HeavyApuBus ? "Heavy APU" : "Shared Bus");
                    string bankStr;
                    if (st.LiveBankRollDeg <= 35f)
                        bankStr = "Wings Lvl (100%)";
                    else if (st.LiveBankMaskMult >= 0.98f)
                        bankStr = $"Bank {st.LiveBankRollDeg:0}° (Clear 100%)";
                    else
                    {
                        float maskDb = 10f * (float)Math.Log10(Math.Max(0.01f, st.LiveBankMaskMult));
                        bankStr = $"Bank {st.LiveBankRollDeg:0}° (MASKED {maskDb:0.0} dB · {st.LiveBankMaskMult * 100f:0}%)";
                    }
                    _airbornePowerTelemetryText.Text = $"RAT {ratPct:0}% ({ac._velocityInKnots:0} kt) | Fuel +{fuelPct:0}% | Alt Cool {altStr} | {busStr} | {bankStr}";
                    _airbornePowerTelemetryText.Foreground = st.LiveBankMaskMult < 0.70f
                        ? BrushRed
                        : (st.LiveBankMaskMult < 0.98f || st.LiveRatPowerMult < 0.90f ? BrushTextAmber : BrushTextMuted);
                }
                else
                {
                    _airbornePowerTelemetryText.Visibility = Visibility.Collapsed;
                }
            }

            if (_decmSalvoStatusText != null && _primaryDefensiveEcm?._ecm?._ep != null)
            {
                CachedEcmMeta dMeta = EwUnitStateManager.GetOrCreateEcmMeta(_primaryDefensiveEcm._ecm._ep);
                EcmArchitecture dArch = dMeta != null ? dMeta.Profile.Architecture : EcmArchitecture.Deceptive;
                int dSim = dMeta != null ? dMeta.Profile.SimultaneousBands : 1;
                int defaultCap = AirborneAnd3DEwMath.ComputeDecmChannelCapacity(dArch, dSim);
                EwTerminalState.GetUnitDecmChannelStatus(_unit.UniqueID, GameTime.missionElapsedTime, out int activeM, out int cap, out bool sat);
                int showCap = activeM > 0 ? cap : defaultCap;
                if (sat)
                {
                    _decmSalvoStatusText.Text = $"DECM Channels: {activeM} / {showCap} (SATURATED)";
                    _decmSalvoStatusText.Foreground = BrushTextAmber;
                }
                else
                {
                    _decmSalvoStatusText.Text = activeM > 0
                        ? $"DECM Channels: {activeM} / {showCap} (Tracking)"
                        : $"DECM Channels: 0 / {showCap} (Ready)";
                    _decmSalvoStatusText.Foreground = activeM > 0 ? BrushGreen : BrushTextMuted;
                }
            }
        }

        private static string FormatBandMask(uint mask)
        {
            if (mask == 0u) return string.Empty;
            var list = new List<string>(9);
            if ((mask & (1u << (int)Globals.Frequency.VHF_Band)) != 0u) list.Add("VHF");
            if ((mask & (1u << (int)Globals.Frequency.UHF_Band)) != 0u) list.Add("UHF");
            if ((mask & (1u << (int)Globals.Frequency.L_Band)) != 0u) list.Add("L");
            if ((mask & (1u << (int)Globals.Frequency.S_Band)) != 0u) list.Add("S");
            if ((mask & (1u << (int)Globals.Frequency.C_Band)) != 0u) list.Add("C");
            if ((mask & (1u << (int)Globals.Frequency.X_Band)) != 0u) list.Add("X");
            if ((mask & (1u << (int)Globals.Frequency.Ku_Band)) != 0u) list.Add("Ku");
            if ((mask & (1u << (int)Globals.Frequency.K_Band)) != 0u) list.Add("K");
            if ((mask & (1u << (int)Globals.Frequency.Ka_Band)) != 0u) list.Add("Ka");
            return string.Join(", ", list);
        }

        private Button MakePostureButton(string label, RadarEnergyMode mode, Brush activeBrush, string tipTitle, string tipBody, string tipStats)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 11.5f,
                Padding = new Thickness(6f, 6f, 6f, 6f),
                BorderThickness = new Thickness(1f),
                IsEnabled = _anySteerable || mode == RadarEnergyMode.Balanced
            };
            btn.Click += (s, e) =>
            {
                if (_anySteerable)
                {
                    EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.RadarPosture);
                    EwUnitStateManager.SetAllUnitRadarsOverride(_unit, mode);
                }
            };
            AttachTooltip(btn, tipTitle, tipBody, tipStats);

            _refreshers.Add(() =>
            {
                bool busCapped = mode == RadarEnergyMode.BurnThrough && EwUnitStateManager.IsRadarBurnThroughCappedByJamBus(_unit);
                btn.IsEnabled = (_anySteerable && !busCapped) || mode == RadarEnergyMode.Balanced;

                RadarEnergyMode eff = _anySteerable
                    ? EwUnitStateManager.GetEffectiveRadarMode(_unit, _primarySearchRadar, in _primaryProfile)
                    : RadarEnergyMode.Balanced;
                bool active = eff == mode;
                btn.Background = active ? activeBrush : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? activeBrush : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
                btn.Opacity = (_anySteerable || mode == RadarEnergyMode.Balanced) ? 1f : 0.42f;
            });
            return btn;
        }

        private Button MakeJamModeButton(string label, JammerEnergyMode mode, Brush activeBrush, string tipTitle, string tipBody, string tipStats)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 11f,
                Padding = new Thickness(6f, 5f, 6f, 5f),
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) =>
            {
                EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.JammerFocusAndMode);
                EwUnitStateManager.SetPerUnitJammerOverride(_unit, mode);
            };
            AttachTooltip(btn, tipTitle, tipBody, tipStats);

            _refreshers.Add(() =>
            {
                bool active = EwUnitStateManager.GetEffectiveJammerMode(_unit) == mode;
                btn.Background = active ? activeBrush : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? activeBrush : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            });
            return btn;
        }

        private Button MakeFocusBandButton(string label, JammerFocusBand band, string tipTitle, string tipBody)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 10.5f,
                Padding = new Thickness(4f, 4f, 4f, 4f),
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) =>
            {
                EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.JammerFocusAndMode);
                EwUnitStateManager.SetPerUnitJammerFocusBand(_unit, band);
            };
            AttachTooltip(btn, tipTitle, tipBody, "Concentrates 100% of jammer power into this band");

            _refreshers.Add(() =>
            {
                bool active = EwUnitStateManager.GetEffectiveJammerFocusBand(_unit) == band;
                btn.Background = active ? BrushBtnActivePurple : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? BrushBtnActivePurple : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            });
            return btn;
        }

        private Button MakeFleetRadarButton(string label, RadarEnergyMode mode, string tipTitle, string tipBody)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 11f,
                Padding = new Thickness(8f, 3f, 8f, 3f),
                Margin = new Thickness(0f, 0f, 4f, 0f),
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) => EwUnitStateManager.SetMacroRadarMode(mode);
            AttachTooltip(btn, tipTitle, tipBody, "Applies to all units using Fleet Policy");

            _refreshers.Add(() =>
            {
                bool active = EwUnitStateManager.MacroRadarMode == mode;
                btn.Background = active ? BrushBtnActive : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? BrushBtnActive : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            });
            return btn;
        }

        private Button MakeFleetJamButton(string label, JammerEnergyMode mode, string tipTitle, string tipBody)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 11f,
                Padding = new Thickness(8f, 3f, 8f, 3f),
                Margin = new Thickness(0f, 0f, 4f, 0f),
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) => EwUnitStateManager.SetMacroJammerMode(mode);
            AttachTooltip(btn, tipTitle, tipBody, "Applies to all units using Fleet Policy");

            _refreshers.Add(() =>
            {
                bool active = EwUnitStateManager.MacroJammerMode == mode;
                btn.Background = active ? BrushBtnActive : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? BrushBtnActive : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            });
            return btn;
        }

        private Button MakeMapScopeButton(string label, EwMapScope scope, string tipTitle, string tipBody)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 10.5f,
                Padding = new Thickness(4f, 4f, 4f, 4f),
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) =>
            {
                EwConfig.MapOverlayScope = scope;
                EwUnitStateManager.NotifyMapOverlayChanged();
            };
            AttachTooltip(btn, tipTitle, tipBody, "Tactical Map Overlay Scope");

            _refreshers.Add(() =>
            {
                bool active = EwConfig.MapOverlayScope == scope;
                btn.Background = active ? BrushCyan : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? BrushCyan : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            });
            return btn;
        }

        private void AddModeButton(Grid row, string label, AirborneEaMode mode, int column)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            var button = new Button
            {
                Content = label, FontSize = 10.5f, Padding = new Thickness(4f), Margin = new Thickness(1f),
                BorderThickness = new Thickness(1f)
            };
            button.Click += (s, e) =>
            {
                EwUnitStateManager.SetUnitEaMode(_unit, mode);
                RefreshC2();
            };
            _eaButtons[(int)mode] = button;
            Grid.SetColumn(button, column);
            row.Children.Add(button);
        }

        private void RefreshC2()
        {
            if (EwC2AttackManager.TryGetVictimState(_unit, out var snap))
            {
                _spectrumC2Host.Visibility = Visibility.Visible;
                _spectrumC2Host.Background = snap.LocalPlotOnly ? BrushRed : BrushTextAmber;
                _spectrumC2Text.Text = $"C2 disruption · {snap.Level}" +
                    (snap.RelayRelievedIsolation ? " (Relay holding off-board link · local OODA slowed)" : "  [hover]");
                bool enabled = ReactionTime.EnabledFor(_unit);
                bool local = enabled && snap.LocalPlotOnly && ReactionTime.OrientActive(_unit);
                _spectrumC2Tip.Text = enabled
                    ? $"Orient ×{snap.OrientMult:0.00} · Acquisition ×{C2AttackMath.ComputeAcquisitionMultiplier(snap.C2Load, false):0.00}\n" +
                      $"Local plot only {(local ? "forced" : "unchanged")} · Deconfliction {(snap.NoDeconflict ? "blocked" : "unchanged")}"
                    : "Reaction time disabled by difficulty. Local plot and deconfliction unchanged.";
                if (snap.RelayRelievedIsolation) _spectrumC2Tip.Text += $"\nNetwork link via {snap.ReliefRelayName}";
            }
            else _spectrumC2Host.Visibility = Visibility.Collapsed;

            if (_eaMission == null) return;
            bool show = EwConfig.EnableC2Attack && EwUnitStateManager.HasUnitC2AttackCapability(_unit);
            _eaMission.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            var mode = EwUnitStateManager.GetEffectiveEaMode(_unit);
            Brush accent = mode == AirborneEaMode.C2Attack ? BrushTextAmber : mode == AirborneEaMode.Hybrid ? BrushTeal : BrushCyan;
            for (int i = 0; i < _eaButtons.Length; i++)
            {
                bool active = i == (int)mode;
                var button = _eaButtons[i];
                button.Background = active ? accent : BrushBtnInactive;
                button.Foreground = active ? BrushTextDark : BrushTextLight;
                button.BorderBrush = active ? accent : BrushCardBorder;
            }
            EwC2AttackManager.GetJammerDisruptedSummary(_unit, out int total, out int isolated);
            string split = mode == AirborneEaMode.C2Attack ? "C2 Attack (100% C2 · 0% Radar)" :
                mode == AirborneEaMode.Hybrid ? "Hybrid (65% C2 · 65% Radar)" : "Radar EA (0% C2 · 100% Radar)";
            _eaStatus.Text = $"{split} · Disrupting {total} hostile ({isolated} isolated)";
        }

        private Button MakePodStrategyButton(
            string label,
            AirbornePodStrategy strategy,
            Brush activeBrush,
            string tipTitle,
            string tipBody,
            string tipStats)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 10.5f,
                Padding = new Thickness(4f, 4f, 4f, 4f),
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) =>
            {
                EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.PodStrategy);
                EwUnitStateManager.SetPerUnitPodStrategy(_unit, strategy);
            };
            AttachTooltip(btn, tipTitle, tipBody, tipStats);

            _refreshers.Add(() =>
            {
                bool active = EwUnitStateManager.GetEffectivePodStrategy(_unit) == strategy;
                btn.Background = active ? activeBrush : BrushBtnInactive;
                btn.Foreground = active ? BrushTextDark : BrushTextLight;
                btn.BorderBrush = active ? activeBrush : BrushCardBorder;
                btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
            });
            return btn;
        }

        private Border BuildAirborneEwRosterCard(List<ObjectBase> aircraftList)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };
            var hdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            var title = new TextBlock
            {
                Text = $"Airborne EW Quick-Roster · {aircraftList.Count} Offensive EW",
                Foreground = BrushCyan,
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 0);
            hdrGrid.Children.Add(title);
            stack.Children.Add(hdrGrid);

            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < aircraftList.Count; i++)
            {
                wrap.Children.Add(MakeAirborneEwCard(aircraftList[i]));
            }

            var sv = new ScrollViewer
            {
                MaxHeight = 86f,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = wrap
            };
            sv.PreviewMouseWheel += (s, e) =>
            {
                sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.35f);
                e.Handled = true;
            };
            stack.Children.Add(sv);
            return MakeCard(stack, marginBottom: 8f);
        }

        private Button MakeAirborneEwCard(ObjectBase ac)
        {
            bool isSelected = ac == _unit;
            var cardStack = new StackPanel { Orientation = Orientation.Vertical };

            var topRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameTxt = new TextBlock
            {
                Text = ac.DisplayNameShort ?? "Aircraft",
                Foreground = BrushTextLight,
                FontSize = 11f,
                FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(nameTxt, 0);
            topRow.Children.Add(nameTxt);

            var dot = new Border
            {
                Width = 7f,
                Height = 7f,
                CornerRadius = new CornerRadius(4f),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4f, 0f, 0f, 0f)
            };
            Grid.SetColumn(dot, 1);
            topRow.Children.Add(dot);
            cardStack.Children.Add(topRow);

            var flightTxt = new TextBlock
            {
                Text = ac.Formation != null && !string.IsNullOrWhiteSpace(ac.Formation.Name) ? ac.Formation.Name : "Solo Flight",
                Foreground = BrushTextMuted,
                FontSize = 9.5f,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0f, 0f, 0f, 2f)
            };
            cardStack.Children.Add(flightTxt);

            var botRow = new Grid();
            botRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            botRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var stratTxt = new TextBlock { FontSize = 9.5f, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(stratTxt, 0);
            botRow.Children.Add(stratTxt);
            var ratTxt = new TextBlock { FontSize = 9.5f, Foreground = BrushTextMuted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(ratTxt, 1);
            botRow.Children.Add(ratTxt);
            cardStack.Children.Add(botRow);

            var btn = new Button
            {
                Width = 152f,
                Margin = new Thickness(0f, 0f, 5f, 5f),
                Padding = new Thickness(7f, 4f, 7f, 4f),
                BorderThickness = new Thickness(isSelected ? 1.5f : 1f),
                Background = isSelected ? BrushCardBg : BrushBtnInactive,
                BorderBrush = isSelected ? BrushCyan : BrushCardBorder,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = cardStack
            };
            btn.Click += (s, e) => EwUnitStatusTabPatch.FocusShipInTab(_ownerVm, ac);
            AttachTooltip(btn, ac.DisplayNameShort ?? "Aircraft", "Click to switch directly to this airborne EW platform.", "Airborne EW Quick-Roster");

            _refreshers.Add(() =>
            {
                if (ac == null || ac.IsDestroyed) return;
                bool jamming = EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(ac);
                bool emcon = ac.Emcon.Value;
                dot.Background = emcon ? BrushTextAmber : (jamming ? BrushPurple : BrushGreen);

                AirbornePodStrategy ps = EwUnitStateManager.GetEffectivePodStrategy(ac);
                stratTxt.Text = jamming
                    ? (ps == AirbornePodStrategy.EcoLoiter ? "ECO" : (ps == AirbornePodStrategy.FullCorridor ? "CORR" : "JAM"))
                    : (emcon ? "EMCON" : "STBY");
                stratTxt.Foreground = jamming ? BrushPurple : (emcon ? BrushTextAmber : BrushTextMuted);

                float spd = ac is Aircraft a ? a._velocityInKnots : 0f;
                ratTxt.Text = $"{spd:0} kt";
            });

            return btn;
        }

        private Border BuildTaskGroupRosterCard(string tgName, List<ObjectBase> ships)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };

            // Header row: Task Group title + Group Quick Actions
            var hdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = new TextBlock
            {
                Text = $"{tgName} · {ships.Count} Ships",
                Foreground = BrushCyan,
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(title, 0);
            hdrGrid.Children.Add(title);

            var grpRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            grpRow.Children.Add(new TextBlock
            {
                Text = "Group: ",
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 4f, 0f)
            });

            grpRow.Children.Add(MakeGroupQuickButton("EMCON", "Group EMCON", "Turns all radars and jammers OFF across every ship in THIS Task Group.", () => EwUnitStateManager.SetFormationEmcon(_unit, true)));
            grpRow.Children.Add(MakeGroupQuickButton("Stealth", "Group Stealth", "Wakes all ships in THIS Task Group and sets phased-array radars to Stealth Emissions.", () => EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.Lpi, wakeFromEmcon: true)));
            grpRow.Children.Add(MakeGroupQuickButton("Balanced", "Group Balanced", "Wakes all ships in THIS Task Group to Balanced 360° search.", () => EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.Balanced, wakeFromEmcon: true)));
            grpRow.Children.Add(MakeGroupQuickButton("Burn", "Group Burn-Through", "Wakes all ships in THIS Task Group and sets phased-array radars to Burn-Through.", () => EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.BurnThrough, wakeFromEmcon: true)));
            Grid.SetColumn(grpRow, 1);
            hdrGrid.Children.Add(grpRow);
            stack.Children.Add(hdrGrid);

            // Option A: Fixed 2-row max WrapPanel inside ScrollViewer with Mouse-Wheel support
            var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < ships.Count; i++)
            {
                ObjectBase ship = ships[i];
                wrap.Children.Add(MakeTaskGroupShipCard(ship));
            }

            var sv = new ScrollViewer
            {
                MaxHeight = 104f,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = wrap
            };
            sv.PreviewMouseWheel += (s, e) =>
            {
                sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta * 0.35f);
                e.Handled = true;
            };
            stack.Children.Add(sv);

            return MakeCard(stack, marginBottom: 8f);
        }

        private Button MakeGroupQuickButton(string label, string tipTitle, string tipBody, Action onClick)
        {
            var btn = new Button
            {
                Content = label,
                FontSize = 10.5f,
                Padding = new Thickness(6f, 2f, 6f, 2f),
                Margin = new Thickness(0f, 0f, 4f, 0f),
                Background = BrushBtnInactive,
                Foreground = BrushTextLight,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f)
            };
            btn.Click += (s, e) => onClick();
            AttachTooltip(btn, tipTitle, tipBody, "Applies only to ships in this Task Group");
            return btn;
        }

        private Button MakeTaskGroupShipCard(ObjectBase ship)
        {
            bool isSelected = ship == _unit;
            var cardStack = new StackPanel { Orientation = Orientation.Vertical };

            var topRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 3f) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameTxt = new TextBlock
            {
                Text = ship.DisplayNameShort ?? "Ship",
                Foreground = BrushTextLight,
                FontSize = 11f,
                FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(nameTxt, 0);
            topRow.Children.Add(nameTxt);

            var dot = new Border
            {
                Width = 7f,
                Height = 7f,
                CornerRadius = new CornerRadius(4f),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4f, 0f, 0f, 0f)
            };
            Grid.SetColumn(dot, 1);
            topRow.Children.Add(dot);
            cardStack.Children.Add(topRow);

            var botRow = new Grid();
            botRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            botRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var modeTxt = new TextBlock { FontSize = 10f, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(modeTxt, 0);
            botRow.Children.Add(modeTxt);

            var sensorsTxt = new TextBlock { FontSize = 10f, Foreground = BrushTextMuted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(sensorsTxt, 1);
            botRow.Children.Add(sensorsTxt);
            cardStack.Children.Add(botRow);

            var btn = new Button
            {
                Width = 148f,
                Margin = new Thickness(0f, 0f, 5f, 5f),
                Padding = new Thickness(7f, 5f, 7f, 5f),
                BorderThickness = new Thickness(isSelected ? 1.5f : 1f),
                Background = isSelected ? BrushCardBg : BrushBtnInactive,
                BorderBrush = isSelected ? BrushCyan : BrushCardBorder,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = cardStack
            };
            btn.Click += (s, e) => EwUnitStatusTabPatch.FocusShipInTab(_ownerVm, ship);
            AttachTooltip(btn, ship.DisplayNameShort ?? "Ship", "Click to configure this ship's radars, EMCON, and jammer posture.", "Task Group Ship");

            _refreshers.Add(() =>
            {
                if (ship == null || ship.IsDestroyed) return;
                float rng = GetActiveSearchRangeNm(ship, out bool steer, out SensorSystemRadar sRad, out RadarEwProfile sProf);
                bool emcon = ship.Emcon.Value || rng <= 0.5f;
                bool jammed = EwUnitStateManager.TryGetTelemetry(ship.UniqueID, out UnitEwTelemetry t) && t.IsCurrentlyJammed(GameTime.missionElapsedTime);

                dot.Background = emcon ? BrushTextAmber : (jammed ? BrushRed : BrushGreen);
                if (emcon)
                {
                    modeTxt.Text = "EMCON";
                    modeTxt.Foreground = BrushTextAmber;
                }
                else if (!steer)
                {
                    modeTxt.Text = "FIXED";
                    modeTxt.Foreground = BrushTextMuted;
                }
                else
                {
                    RadarEnergyMode rm = EwUnitStateManager.GetEffectiveRadarMode(ship, sRad, in sProf);
                    modeTxt.Text = rm == RadarEnergyMode.BurnThrough ? "BURN" : (rm == RadarEnergyMode.Lpi ? "STEALTH" : "BAL");
                    modeTxt.Foreground = rm == RadarEnergyMode.BurnThrough ? BrushTextAmber : (rm == RadarEnergyMode.Lpi ? BrushTeal : BrushCyan);
                }

                bool aOn = HasAnyActiveInList(ship._obp?._airSearchRadars);
                bool sOn = HasAnyActiveInList(ship._obp?._surfaceSearchRadars);
                bool jOn = HasAnyActiveJammer(ship);
                sensorsTxt.Text = $"{(aOn ? "A" : "·")} {(sOn ? "S" : "·")} {(jOn ? "J" : "·")}";
            });

            return btn;
        }

        private Border BuildEmitterPowerCard(out TextBlock statusPill)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };

            var hdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = MakeSectionHeader("EMITTER POWER");
            title.Margin = new Thickness(0f);
            Grid.SetColumn(title, 0);
            hdr.Children.Add(title);

            statusPill = new TextBlock { FontSize = 10.5f, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(statusPill, 1);
            hdr.Children.Add(statusPill);
            stack.Children.Add(hdr);

            // 3 Group Buttons: EMCON | Air Radar | Surface
            var grpGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Pixel) });
            grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Pixel) });
            grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            var btnEmcon = new Button { Content = "EMCON", FontSize = 10.5f, Padding = new Thickness(4f, 4f, 4f, 4f), BorderThickness = new Thickness(1f) };
            btnEmcon.Click += (s, e) => { EwUnitStateManager.ToggleUnitEmcon(_unit); OnStateChanged(); RefreshLiveStatus(force: true); };
            AttachTooltip(btnEmcon, "EMCON (Emission Control)", "Toggles all active radars and jammers OFF on this unit, or restores them.", "Silent unit = 0 radar & 0 jammer emissions");
            Grid.SetColumn(btnEmcon, 0);
            grpGrid.Children.Add(btnEmcon);

            bool hasAir = (_unit._obp?._airSearchRadars?.Count ?? 0) > 0;
            var btnAir = new Button { Content = "Air Radar", FontSize = 10.5f, Padding = new Thickness(4f, 4f, 4f, 4f), BorderThickness = new Thickness(1f), IsEnabled = hasAir };
            btnAir.Click += (s, e) => { EwUnitStateManager.ToggleUnitAirSearchRadars(_unit); OnStateChanged(); RefreshLiveStatus(force: true); };
            AttachTooltip(btnAir, "Air Search Radars", "Turns all Air-search radars on this unit ON or OFF together.", "Matches Radio Routine → Air search radar");
            Grid.SetColumn(btnAir, 2);
            grpGrid.Children.Add(btnAir);

            bool hasSurf = (_unit._obp?._surfaceSearchRadars?.Count ?? 0) > 0;
            var btnSurf = new Button { Content = hasSurf ? "Surface" : "No Surf", FontSize = 10.5f, Padding = new Thickness(4f, 4f, 4f, 4f), BorderThickness = new Thickness(1f), IsEnabled = hasSurf };
            btnSurf.Click += (s, e) => { EwUnitStateManager.ToggleUnitSurfaceSearchRadars(_unit); OnStateChanged(); RefreshLiveStatus(force: true); };
            AttachTooltip(btnSurf, "Surface Search Radars", "Turns all Surface-search radars on this unit ON or OFF together.", "Matches Radio Routine → Surface search radar");
            Grid.SetColumn(btnSurf, 4);
            grpGrid.Children.Add(btnSurf);

            var tier = EwDatalinkRelayManager.GetUnitRelayTier(_unit);
            int max = DatalinkRelayMath.GetMaxConcurrentLinks(tier);
            Button relay = null;
            int lastLinks = -1;
            if (max > 0)
            {
                grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Pixel) });
                grpGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                relay = new Button { Content = "Relay", FontSize = 9.5f, Padding = new Thickness(1f, 4f, 1f, 4f),
                    BorderThickness = new Thickness(1f), Background = BrushBtnInactive };
                relay.Click += (s, e) => { EwDatalinkRelayManager.ToggleCommsRelay(_unit); OnStateChanged(); RefreshLiveStatus(force: true); };
                Grid.SetColumn(relay, 6);
                grpGrid.Children.Add(relay);
            }

            TextBlock capturedPill = statusPill;
            Action refreshEmitterPower = () =>
            {
                bool emconOn = EwUnitStateManager.IsUnitEmconCommanded(_unit);
                btnEmcon.Background = emconOn ? BrushBtnActive : BrushBtnInactive;
                btnEmcon.Foreground = emconOn ? BrushTextDark : BrushTextLight;
                btnEmcon.BorderBrush = emconOn ? BrushBtnActive : BrushCardBorder;
                btnEmcon.FontWeight = emconOn ? FontWeights.Bold : FontWeights.SemiBold;

                bool airOn = HasAnyActiveNonPdRadar(_unit, _unit._obp?._airSearchRadars);
                btnAir.Content = hasAir ? (airOn ? "Air: ON" : "Air: OFF") : "No Air";
                btnAir.Background = (hasAir && airOn) ? BrushCardBg : BrushBtnInactive;
                btnAir.Foreground = (hasAir && airOn) ? BrushCyan : BrushTextMuted;
                btnAir.BorderBrush = (hasAir && airOn) ? BrushCyan : BrushCardBorder;
                btnAir.Opacity = hasAir ? 1f : 0.4f;

                bool surfOn = HasAnyActiveNonPdRadar(_unit, _unit._obp?._surfaceSearchRadars);
                btnSurf.Content = hasSurf ? (surfOn ? "Surf: ON" : "Surf: OFF") : "No Surf";
                btnSurf.Background = (hasSurf && surfOn) ? BrushCardBg : BrushBtnInactive;
                btnSurf.Foreground = (hasSurf && surfOn) ? BrushCyan : BrushTextMuted;
                btnSurf.BorderBrush = (hasSurf && surfOn) ? BrushCyan : BrushCardBorder;
                btnSurf.Opacity = hasSurf ? 1f : 0.4f;

                int activeCount = CountActiveRadars(_unit);
                capturedPill.Text = emconOn || activeCount == 0 ? "SILENT (EMCON)" : $"{activeCount} Radar(s) Active";
                capturedPill.Foreground = emconOn || activeCount == 0 ? BrushTextAmber : BrushGreen;
                if (relay == null) return;
                bool damaged = SPEAR.CEC.CecPlugin.IsLoaded && SPEAR.CEC.CecModuleSimulation.BlocksSender(_unit);
                bool relayEmcon = EwDatalinkRelayManager.IsRelayMutedByEmcon(_unit);
                bool manualOff = EwDatalinkRelayManager.IsManualRelayDisabled(_unit);
                EwDatalinkRelayManager.TryGetRelayHubStatus(_unit, out var hub);
                int links = damaged || relayEmcon || manualOff ? 0 : hub.ActivePeerCount + hub.ActiveUplinkCount;
                relay.Content = damaged ? "Relay: DMG" : relayEmcon ? "Relay: EMCON" : manualOff ? "Relay: OFF" :
                    links > 0 ? $"● Relay: ON ({links}/{max})" : $"Relay: ON (0/{max})";
                relay.Foreground = damaged || relayEmcon ? BrushTextAmber : manualOff ? BrushTextMuted :
                    links > 0 ? BrushCyan : BrushTextLight;
                relay.BorderBrush = links > 0 ? BrushCyan : BrushCardBorder;
                if (links > 0)
                {
                    capturedPill.Text = (activeCount == 0 ? "Radar quiet" : capturedPill.Text) + $" · Relaying {links}";
                    capturedPill.Foreground = BrushCyan;
                }
                else if (emconOn && !relayEmcon && !damaged && !manualOff)
                {
                    capturedPill.Text = "Radar quiet · Relay ON";
                    capturedPill.Foreground = BrushCyan;
                }
                if (links != lastLinks)
                {
                    lastLinks = links;
                    string role = max == 10 ? "Tier A · Air gateway" : max == 6 ? "Tier B · Surface ship" : "Tier C · Aircraft";
                    AttachTooltip(relay, $"Comms Relay · {role}", "Click to enable/disable forwarding (works radar-silent without turning radars ON). Clicking EMCON mutes all emitters including Relay.",
                        $"{links}/{max} slots active. Only active forwarding can be heard by hostile digital ESM.");
                }
            };
            _refreshEmitterPower = refreshEmitterPower;
            _refreshers.Add(refreshEmitterPower);
            stack.Children.Add(grpGrid);

            // Individual Emitter Chips WrapPanel
            var chipsWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            var addedSensors = new HashSet<SensorSystem>();
            AddEmitterChipsFromList(_unit._obp?._searchRadarSystems, addedSensors, chipsWrap, isJammer: false);
            AddEmitterChipsFromList(_unit._obp?._ecmSystems, addedSensors, chipsWrap, isJammer: true);

            if (chipsWrap.Children.Count > 0)
            {
                var chipsBorder = new Border
                {
                    BorderBrush = BrushCardBorder,
                    BorderThickness = new Thickness(0f, 1f, 0f, 0f),
                    Padding = new Thickness(0f, 5f, 0f, 0f),
                    Child = chipsWrap
                };
                stack.Children.Add(chipsBorder);
            }

            return MakeCard(stack, marginBottom: 8f);
        }

        private void AddEmitterChipsFromList<T>(List<T> list, HashSet<SensorSystem> seen, WrapPanel wrap, bool isJammer) where T : SensorSystem
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                T sys = list[i];
                if (sys == null || sys.IsDestroyed || !seen.Add(sys))
                    continue;

                if (!isJammer && sys is SensorSystemRadar pdCheck && EwUnitStateManager.IsPointDefenseRadar(_unit, pdCheck))
                    continue;

                string shortLabel = sys.DisplayName.Value ?? sys._systemName ?? "Sensor";
                if (shortLabel.Length > 14) shortLabel = shortLabel.Substring(0, 14);

                string tag = "Jam";
                string tipBody = "Click to toggle this jammer ON/OFF.";
                string tipStats = "ECM Jammer";
                if (isJammer && sys is SensorSystemECM ecm)
                {
                    ECMParameters ep = ecm._ecm?._ep;
                    if (ep == null)
                        continue;

                    int bandCount = ep._frequencies != null ? ep._frequencies.Count : 0;
                    if (ep._type == ECMParameters.ECMType.Defensive && !ep.CanNoiseJam)
                    {
                        tag = "DECM";
                        tipBody = "Defensive deception jammer (auto-triggers on inbound RF missiles outside EMCON; auto-shuts off after threat clears). Click to toggle ON/OFF.";
                        tipStats = $"Jam Chance: {ep._jamChance * 100f:0}% · {bandCount} band(s)";
                    }
                    else if (ep._type == ECMParameters.ECMType.Defensive)
                    {
                        tag = "SSJ/DECM";
                        tipBody = "Self-screening & defensive jammer. Radiates noise when ON. Click to toggle ON/OFF.";
                        tipStats = $"SSJ: {ep._noiseJamPower:0.#} kW · Jam: {ep._jamChance * 100f:0}%";
                    }
                    else
                    {
                        tag = "OECM";
                        tipBody = "Offensive/Universal jammer. Click to toggle ON/OFF.";
                        tipStats = $"Peak: {ep._peakPower:0.#} kW · {bandCount} band(s)";
                    }
                }
                else if (!isJammer && sys is SensorSystemRadar r && r._radar?._rp != null)
                {
                    RadarParameters rp = r._radar._rp;
                    tag = rp._role == RadarParameters.Role.Surface ? "Surf" : "Air";
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, r._type == SensorSystemRadar.RadarType.Targeting);
                    string tier = meta != null ? FriendlyTierName(meta.Profile.Tier) : "Radar";
                    string geom = meta != null
                        ? (meta.Profile.Is3DPencilBeam
                            ? $"3D Pencil {meta.Profile.VerticalBeamWidthDeg:0.#}°"
                            : $"2D Fan {meta.Profile.VerticalBeamWidthDeg:0}°")
                        : string.Empty;
                    tipBody = $"{tier} ({rp._frequency}). Click to toggle this exact radar ON/OFF.";
                    tipStats = string.IsNullOrEmpty(geom)
                        ? $"Max Range: {rp._maxRange * UnityToNmi:0} nm · {rp._frequency}"
                        : $"Max Range: {rp._maxRange * UnityToNmi:0} nm · {rp._frequency} · {geom}";
                }

                var dot = new Border { Width = 6f, Height = 6f, CornerRadius = new CornerRadius(3f), Margin = new Thickness(0f, 0f, 4f, 0f), VerticalAlignment = VerticalAlignment.Center };
                var txt = new TextBlock { Text = $"{shortLabel} ({tag})", FontSize = 10f, VerticalAlignment = VerticalAlignment.Center };
                var chipStack = new StackPanel { Orientation = Orientation.Horizontal };
                chipStack.Children.Add(dot);
                chipStack.Children.Add(txt);

                var btn = new Button
                {
                    Margin = new Thickness(0f, 0f, 4f, 4f),
                    Padding = new Thickness(5f, 2f, 6f, 2f),
                    BorderThickness = new Thickness(1f),
                    Content = chipStack
                };
                btn.Click += (s, e) => { EwUnitStateManager.ToggleSingleSensor(_unit, sys); OnStateChanged(); RefreshLiveStatus(force: true); };
                AttachTooltip(btn, sys.DisplayName.Value ?? shortLabel, tipBody, tipStats);

                _refreshers.Add(() =>
                {
                    bool on = EwUnitStateManager.IsSensorCommandedOn(sys) &&
                        !(sys is SensorSystemECM ecmChip && CarrierLaunchStandby.IsSilent(ecmChip));
                    dot.Background = on ? (isJammer ? BrushPurple : BrushGreen) : BrushTextMuted;
                    btn.Background = on ? BrushCardBg : BrushBtnInactive;
                    btn.BorderBrush = on ? (isJammer ? BrushBtnActivePurple : BrushCyan) : BrushCardBorder;
                    txt.Foreground = on ? BrushTextLight : BrushTextMuted;
                    btn.Opacity = on ? 1f : 0.65f;
                });

                wrap.Children.Add(btn);
            }
        }

        private static float GetActiveSearchRangeNm(
            ObjectBase unit,
            out bool anyActiveSteerable,
            out SensorSystemRadar activePrimaryRadar,
            out RadarEwProfile activePrimaryProfile)
        {
            anyActiveSteerable = false;
            activePrimaryRadar = null;
            activePrimaryProfile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, 0f);
            float bestRange = 0f;

            if (unit?._obp == null)
                return 0f;

            var search = unit._obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || r._radar?._rp == null)
                        continue;

                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: false);
                    RadarEwProfile prof = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, r._radar._rp._jamResistance);
                    if (prof.CanElectronicSteer)
                        anyActiveSteerable = true;

                    if (r._radar._rp._maxRange > bestRange)
                    {
                        bestRange = r._radar._rp._maxRange;
                        activePrimaryRadar = r;
                        activePrimaryProfile = prof;
                    }
                }
            }

            return (float)(bestRange * UnityToNmi);
        }

        private static int CountActiveRadars(ObjectBase unit)
        {
            int count = 0;
            var search = unit?._obp?._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r != null && !EwUnitStateManager.IsPointDefenseRadar(unit, r) && EwUnitStateManager.IsSensorCommandedOn(r))
                        count++;
                }
            }
            return count;
        }

        private static bool HasAnyActiveNonPdRadar(ObjectBase unit, List<SensorSystemRadar> list)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r != null && !EwUnitStateManager.IsPointDefenseRadar(unit, r) && EwUnitStateManager.IsSensorCommandedOn(r))
                    return true;
            }
            return false;
        }

        private static bool HasAnyActiveInList(List<SensorSystemRadar> list)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (EwUnitStateManager.IsSensorEffectivelyOn(list[i]))
                    return true;
            }
            return false;
        }

        private static bool HasAnyActiveJammer(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null) return false;
            for (int i = 0; i < ecms.Count; i++)
            {
                SensorSystemECM e = ecms[i];
                if (e != null && EwUnitStateManager.IsSensorEffectivelyOn(e) && !CarrierLaunchStandby.IsSilent(e) && e._ecm?._ep != null &&
                    (e._ecm._ep.CanNoiseJam || e._ecm._ep._type != ECMParameters.ECMType.Defensive))
                    return true;
            }
            return false;
        }

        private CheckBox MakeLayerToggle(string label, Func<bool> getter, Action<bool> setter, string tipBody)
        {
            var chk = new CheckBox
            {
                Content = label,
                IsChecked = getter(),
                Foreground = BrushTextLight,
                FontSize = 11f,
                Margin = new Thickness(0f, 0f, 0f, 4f)
            };
            chk.Checked += (s, e) => { if (!getter()) setter(true); };
            chk.Unchecked += (s, e) => { if (getter()) setter(false); };
            AttachTooltip(chk, label, tipBody, "Tactical Map Overlay Layer");

            _refreshers.Add(() =>
            {
                bool cur = getter();
                if (chk.IsChecked != cur)
                    chk.IsChecked = cur;
            });
            return chk;
        }

        private static StackPanel MakeBarRow(string label, out TextBlock valueText, out Border fillBorder, float barHeight = 6f)
        {
            var wrap = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            var hdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var lbl = new TextBlock { Text = label, Foreground = BrushTextMuted, FontSize = 10.5f };
            Grid.SetColumn(lbl, 0);
            hdr.Children.Add(lbl);

            valueText = new TextBlock { Foreground = BrushTextLight, FontSize = 10.5f, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(valueText, 1);
            hdr.Children.Add(valueText);
            wrap.Children.Add(hdr);

            var trackGrid = new Grid { Height = barHeight };
            trackGrid.Children.Add(new Border
            {
                Background = BrushTrackBg,
                CornerRadius = new CornerRadius(2f),
                Height = barHeight
            });
            fillBorder = new Border
            {
                Background = BrushCyan,
                CornerRadius = new CornerRadius(2f),
                Height = barHeight,
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 100f
            };
            trackGrid.Children.Add(fillBorder);
            wrap.Children.Add(trackGrid);
            return wrap;
        }

        private static void SetBarWidth(Border fill, float ratio01, Brush brush)
        {
            float clamped = Math.Max(0.04f, Math.Min(1.0f, ratio01));
            fill.Width = 240f * clamped;
            fill.Background = brush;
        }

        private static void UpdateBandBar(TextBlock valText, Border fill, float factor, bool isFocused, JammerEnergyMode jm)
        {
            if (factor <= 0.001f)
            {
                valText.Text = "0% (inactive)";
                valText.Foreground = BrushTextMuted;
                fill.Width = 0f;
                fill.Background = BrushTextMuted;
                return;
            }
            int pct = (int)Math.Round(Math.Clamp(factor, 0f, 1f) * 100f);
            valText.Text = $"{pct}% power";
            valText.Foreground = isFocused ? BrushPurple : (jm == JammerEnergyMode.Wide ? BrushTextLight : BrushTextMuted);
            fill.Width = 170f * Math.Max(0.05f, Math.Min(1.0f, factor));
            fill.Background = jm == JammerEnergyMode.Wide ? BrushCyan : (isFocused ? BrushBtnActivePurple : BrushTextMuted);
        }

        private static int ComparePeerLinks(LivePeerLinkRecord a, LivePeerLinkRecord b)
        {
            int tierCmp = ((int)a.Tier).CompareTo((int)b.Tier);
            if (tierCmp != 0)
                return tierCmp;
            return string.Compare(a.PeerName, b.PeerName, StringComparison.Ordinal);
        }

        private static void SetTooltipTextIfChanged(TextBlock tb, string text, Visibility visibility)
        {
            if (tb.Visibility != visibility)
                tb.Visibility = visibility;
            if (visibility == Visibility.Visible && !string.Equals(tb.Text, text, StringComparison.Ordinal))
                tb.Text = text;
        }

        private void UpdateDatalinkTooltip(bool available, bool simulatedOutage)
        {
            if (_dlTipTitleText == null || _unit == null)
                return;

            string unitName = !string.IsNullOrEmpty(_unit.DisplayNameShort) ? _unit.DisplayNameShort : _unit.name;
            string nextTitle = simulatedOutage
                ? $"Simulated CEC offline — {unitName}"
                : $"EW assessment — {unitName}";
            var availability = SPEAR.CEC.CecModuleSimulation.GetState(_unit);
            if (availability.Known)
                nextTitle += $"\nSPEAR simulation · Air-search {availability.Factor:P1}";
            if (!string.Equals(_dlTipTitleText.Text, nextTitle, StringComparison.Ordinal))
                _dlTipTitleText.Text = nextTitle;

            if (_dlPeerScratch.Count > 1)
                _dlPeerScratch.Sort(PeerLinkSortComparison);

            const int MaxDisplayPerSection = 10;
            int okShown = 0;
            int okExtra = 0;
            _dlTipSb.Clear();
            for (int i = 0; i < _dlPeerScratch.Count; i++)
            {
                LivePeerLinkRecord rec = _dlPeerScratch[i];
                if (rec.Jammed || rec.IsRelayed)
                    continue;
                if (okShown < MaxDisplayPerSection)
                {
                    if (okShown > 0)
                        _dlTipSb.Append('\n');
                    string std = EwDatalinkManager.FormatDatalinkStandardName(rec.LinkFlags, rec.Tier);
                    _dlTipSb.Append("● ").Append(rec.PeerName).Append(" [").Append(std).Append("] — EW clear");
                    okShown++;
                }
                else
                {
                    okExtra++;
                }
            }
            if (okExtra > 0)
                _dlTipSb.Append("\n+").Append(okExtra).Append(" more");

            Visibility okVis = okShown > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_dlTipClearHdr.Visibility != okVis)
                _dlTipClearHdr.Visibility = okVis;
            SetTooltipTextIfChanged(_dlTipClearText, okShown > 0 ? _dlTipSb.ToString() : string.Empty, okVis);

            _dlTipSb.Clear();
            int relays = 0;
            for (int i = 0; i < _dlPeerScratch.Count; i++)
            {
                var rec = _dlPeerScratch[i];
                if (!rec.IsRelayed || ++relays > MaxDisplayPerSection) continue;
                if (relays > 1) _dlTipSb.Append('\n');
                _dlTipSb.Append("⇄ ").Append(rec.PeerName).Append(" [")
                    .Append(EwDatalinkManager.FormatDatalinkStandardName(rec.LinkFlags, rec.Tier))
                    .Append("] — via ").Append(rec.RelayName);
                if (rec.RelayKind == RelayReason.AntiJam)
                    _dlTipSb.Append(" (Anti-Jam · load ").Append(rec.JamLoad.ToString("0.00")).Append(')');
                else _dlTipSb.Append(" (OTH · ").Append(rec.DistanceNm.ToString("0")).Append(" nmi)");
            }
            if (relays > MaxDisplayPerSection) _dlTipSb.Append("\n+").Append(relays - MaxDisplayPerSection).Append(" more");
            var relayVis = relays > 0 ? Visibility.Visible : Visibility.Collapsed;
            _dlTipRelayHdr.Visibility = relayVis;
            SetTooltipTextIfChanged(_dlTipRelayText, _dlTipSb.ToString(), relayVis);

            int jamShown = 0;
            int jamExtra = 0;
            _dlTipSb.Clear();
            for (int i = 0; i < _dlPeerScratch.Count; i++)
            {
                LivePeerLinkRecord rec = _dlPeerScratch[i];
                if (!rec.Jammed)
                    continue;
                if (jamShown < MaxDisplayPerSection)
                {
                    if (jamShown > 0)
                        _dlTipSb.Append('\n');
                    string std = EwDatalinkManager.FormatDatalinkStandardName(rec.LinkFlags, rec.Tier);
                    _dlTipSb.Append("✕ ").Append(rec.PeerName).Append(" [").Append(std).Append("] — JAMMED");
                    jamShown++;
                }
                else
                {
                    jamExtra++;
                }
            }
            if (jamExtra > 0)
                _dlTipSb.Append("\n+").Append(jamExtra).Append(" more");

            Visibility jamVis = jamShown > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_dlTipDisruptedHdr.Visibility != jamVis)
                _dlTipDisruptedHdr.Visibility = jamVis;
            SetTooltipTextIfChanged(_dlTipDisruptedText, jamShown > 0 ? _dlTipSb.ToString() : string.Empty, jamVis);

            Visibility uplinkVis = _dlUplinkScratch.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_dlUplinkScratch.Count > 0)
            {
                const int MaxUplinks = 6;
                _dlTipSb.Clear();
                _dlTipSb.Append("MISSILE UPLINKS:");
                int shown = 0;
                for (int i = 0; i < _dlUplinkScratch.Count && shown < MaxUplinks; i++)
                {
                    LiveUplinkSummary up = _dlUplinkScratch[i];
                    _dlTipSb.Append("\n• ").Append(up.AmmoName);
                    if (up.Relayed) _dlTipSb.Append(" — Relayed via ").Append(up.RelayName)
                        .Append(up.RelayKind == RelayReason.AntiJam ? " (Anti-Jam)" : " (OTH)");
                    else _dlTipSb.Append(up.Dropped ? " — packet loss" : " — degraded");
                    shown++;
                }
                if (_dlUplinkScratch.Count > MaxUplinks)
                    _dlTipSb.Append("\n+").Append(_dlUplinkScratch.Count - MaxUplinks).Append(" more");
                SetTooltipTextIfChanged(_dlTipUplinksText, _dlTipSb.ToString(), uplinkVis);
            }
            else
            {
                SetTooltipTextIfChanged(_dlTipUplinksText, string.Empty, Visibility.Collapsed);
            }

            Visibility emptyVis = (_dlPeerScratch.Count == 0 && _dlUplinkScratch.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;
            SetTooltipTextIfChanged(_dlTipEmptyText,
                simulatedOutage ? "SPEAR simulation: radar damage. Native link health unknown."
                : available ? "No peers evaluated." : "EW assessment unavailable.", emptyVis);
        }

        private static void AttachTooltip(FrameworkElement target, string title, string body, string stats, float maxWidth = 280f)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical, MaxWidth = maxWidth };
            stack.Children.Add(new TextBlock
            {
                Text = title,
                Foreground = BrushTextLight,
                FontSize = 11.5f,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0f, 0f, 0f, 3f),
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(new TextBlock
            {
                Text = body,
                Foreground = BrushTextMuted,
                FontSize = 11f,
                TextWrapping = TextWrapping.Wrap
            });
            if (!string.IsNullOrEmpty(stats))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = stats,
                    Foreground = BrushTextAmber,
                    FontSize = 10.5f,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0f, 4f, 0f, 0f),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var tipBorder = new Border
            {
                Background = BrushTipBg,
                BorderBrush = BrushTipBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(3f),
                Padding = new Thickness(8f, 6f, 8f, 6f),
                Child = stack
            };
            ToolTipService.SetToolTip(target, tipBorder);
            ToolTipService.SetShowDuration(target, int.MaxValue);
        }

        private static void AnalyzeUnitHardware(
            ObjectBase unit,
            out SensorSystemRadar primarySearchRadar,
            out string primaryRadarName,
            out RadarEwProfile primaryProfile,
            out float baseSearchNm,
            out bool anySteerable,
            out SensorSystemECM primaryNoiseJammer,
            out SensorSystemECM primaryDefensiveEcm)
        {
            primarySearchRadar = null;
            primaryRadarName = "Radar";
            primaryProfile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, 0f);
            baseSearchNm = 0f;
            anySteerable = false;
            primaryNoiseJammer = null;
            primaryDefensiveEcm = null;

            if (unit?._obp == null)
                return;

            float bestRange = -1f;
            List<SensorSystemRadar> search = unit._obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r == null || r._radar?._rp == null)
                        continue;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: false);
                    RadarEwProfile prof = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, r._radar._rp._jamResistance);
                    if (prof.CanElectronicSteer)
                        anySteerable = true;

                    if (r._radar._rp._maxRange > bestRange)
                    {
                        bestRange = r._radar._rp._maxRange;
                        primarySearchRadar = r;
                        primaryRadarName = r.DisplayName.Value ?? r._systemName ?? "Search Radar";
                        primaryProfile = prof;
                    }
                }
            }

            List<SensorSystemRadar> fcr = unit._obp._targetingRadarSystems;
            if (fcr != null)
            {
                for (int i = 0; i < fcr.Count; i++)
                {
                    SensorSystemRadar r = fcr[i];
                    if (r == null || r._radar?._rp == null)
                        continue;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: true);
                    RadarEwProfile prof = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, r._radar._rp._jamResistance);
                    if (prof.CanElectronicSteer)
                        anySteerable = true;

                    if (primarySearchRadar == null)
                    {
                        primarySearchRadar = r;
                        primaryRadarName = r.DisplayName.Value ?? r._systemName ?? "Fire Control Radar";
                        primaryProfile = prof;
                    }
                }
            }

            if (bestRange > 0f)
                baseSearchNm = (float)(bestRange * UnityToNmi);

            List<SensorSystemECM> ecms = unit._obp._ecmSystems;
            if (ecms != null)
            {
                bool foundOff = false;
                bool foundDedicatedDecm = false;
                for (int i = 0; i < ecms.Count; i++)
                {
                    SensorSystemECM e = ecms[i];
                    if (e == null || e._ecm?._ep == null)
                        continue;
                    ECMParameters ep = e._ecm._ep;
                    bool isOff = ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal;
                    if (ep.CanNoiseJam || isOff)
                    {
                        if (!foundOff)
                        {
                            primaryNoiseJammer = e;
                            if (isOff)
                                foundOff = true;
                        }
                    }
                    bool isDedicatedDecm = ep._type == ECMParameters.ECMType.Defensive;
                    bool isUniversalDecm = ep._type == ECMParameters.ECMType.Universal && ep._jamChance > 0f;
                    if (isDedicatedDecm || isUniversalDecm)
                    {
                        if (primaryDefensiveEcm == null || (isDedicatedDecm && !foundDedicatedDecm))
                        {
                            primaryDefensiveEcm = e;
                            if (isDedicatedDecm)
                                foundDedicatedDecm = true;
                        }
                    }
                }
            }
        }

        private StackPanel BuildDecmInfoBlock(SensorSystemECM decm, bool compact)
        {
            ECMParameters dep = decm._ecm._ep;
            string decmName = decm.DisplayName.Value ?? dep._systemName ?? "Defensive ECM";
            int bandCount = dep._frequencies != null ? dep._frequencies.Count : 0;

            var block = new StackPanel { Orientation = Orientation.Vertical };
            var hitWrap = new Border
            {
                Background = new SolidColorBrush(Noesis.Color.FromArgb(1, 0, 0, 0)),
                Child = block
            };

            var hdrGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 4f) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string titlePrefix = (compact && decm == _primaryNoiseJammer) ? "DECM Mode: " : (compact ? "DECM: " : string.Empty);
            var titleTxt = new TextBlock
            {
                Text = titlePrefix + decmName,
                Foreground = BrushTextLight,
                FontSize = compact ? 10.5f : 11.5f,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(titleTxt, 0);
            hdrGrid.Children.Add(titleTxt);

            var statusText = new TextBlock
            {
                FontSize = 10f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var statusPill = new Border
            {
                Background = BrushBtnInactive,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(2f),
                Padding = new Thickness(5f, 1f, 5f, 1f),
                Child = statusText
            };
            Grid.SetColumn(statusPill, 1);
            hdrGrid.Children.Add(statusPill);
            block.Children.Add(hdrGrid);

            block.Children.Add(new TextBlock
            {
                Text = $"Deception Chance: {dep._jamChance * 100f:0}%  ·  Auto-triggers on inbound RF missiles (Chaff synergy)",
                Foreground = BrushTextMuted,
                FontSize = 10f,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0f, 0f, 0f, 4f)
            });

            var bandsWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 0f, 0f, compact ? 0f : 4f) };
            if (bandCount > 0)
            {
                for (int i = 0; i < dep._frequencies.Count; i++)
                {
                    var badge = new Border
                    {
                        Background = BrushCardBg,
                        BorderBrush = BrushBtnActivePurple,
                        BorderThickness = new Thickness(1f),
                        CornerRadius = new CornerRadius(2f),
                        Padding = new Thickness(5f, 1f, 5f, 1f),
                        Margin = new Thickness(0f, 0f, 4f, 3f),
                        Child = new TextBlock
                        {
                            Text = dep._frequencies[i].ToString().Replace("_Band", ""),
                            Foreground = BrushPurple,
                            FontSize = 9.5f,
                            FontWeight = FontWeights.SemiBold
                        }
                    };
                    bandsWrap.Children.Add(badge);
                }
            }
            else
            {
                bandsWrap.Children.Add(new TextBlock { Text = "No RF bands configured", Foreground = BrushTextMuted, FontSize = 10f });
            }
            block.Children.Add(bandsWrap);

            if (!compact)
            {
                block.Children.Add(new TextBlock
                {
                    Text = "Outside EMCON, DECM wakes automatically when an RF missile locks on and shuts back off after the threat clears.",
                    Foreground = BrushTextMuted,
                    FontSize = 10f,
                    TextWrapping = TextWrapping.Wrap
                });
            }

            AttachTooltip(
                hitWrap,
                $"Defensive ECM: {decmName}",
                "Self-protection deception jammer against terminal RF missile seekers in the listed bands. Combines with Chaff for higher seduction probability and auto-shuts off when threats clear.",
                $"Deception Chance: {dep._jamChance * 100f:0}% · {bandCount} covered band(s)");

            SensorSystemECM capturedDecm = decm;
            _refreshers.Add(() =>
            {
                if (_unit.Emcon.Value)
                {
                    statusText.Text = "SILENT (EMCON)";
                    statusText.Foreground = BrushTextAmber;
                    statusPill.BorderBrush = BrushTextAmber;
                }
                else if (EwUnitStateManager.IsSensorEffectivelyOn(capturedDecm))
                {
                    statusText.Text = "ACTIVE";
                    statusText.Foreground = BrushPurple;
                    statusPill.BorderBrush = BrushBtnActivePurple;
                }
                else
                {
                    statusText.Text = "STANDBY";
                    statusText.Foreground = BrushGreen;
                    statusPill.BorderBrush = BrushGreen;
                }
            });

            var container = new StackPanel { Orientation = Orientation.Vertical };
            container.Children.Add(hitWrap);
            return container;
        }

        private static TextBlock MakeSectionHeader(string title)
        {
            return new TextBlock
            {
                Text = title,
                Foreground = BrushTextMuted,
                FontSize = 10.5f,
                FontWeight = FontWeights.Bold
            };
        }

        private static Border MakeCard(UIElement child, float marginBottom = 8f)
        {
            return new Border
            {
                Background = BrushBgInner,
                BorderBrush = BrushCardBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(3f),
                Padding = new Thickness(10f, 8f, 10f, 8f),
                Margin = new Thickness(0f, 0f, 0f, marginBottom),
                Child = child
            };
        }

        private static string FriendlyTierName(RadarEccmTier tier) => tier switch
        {
            RadarEccmTier.LegacyMechanical => "Mechanical Dish (Fixed)",
            RadarEccmTier.Monopulse => "Tracking Dish (Fixed)",
            RadarEccmTier.PESA => "Phased Array (PESA)",
            RadarEccmTier.AESA => "Active Phased Array (AESA)",
            RadarEccmTier.LPI => "Low-Signature Array (LPI)",
            _ => "Radar"
        };

        private void OnStateChanged()
        {
            if (_disposed)
                return;

            if (_unit == null || _unit.IsDestroyed)
            {
                Dispose();
                return;
            }

            for (int i = 0; i < _refreshers.Count; i++)
                _refreshers[i]();
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            EwUnitStateManager.StateChanged -= OnStateChanged;
            EwUnitStateManager.MapOverlayChanged -= OnStateChanged;
            _refreshers.Clear();
        }
    }
}
