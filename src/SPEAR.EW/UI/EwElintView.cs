#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using Noesis;
using SeaPower;
using UnityEngine;
using Report = DynamicEwMod.State.EwPassiveIntercepts.Contact;
using Record = DynamicEwMod.State.ElintJournalStore.Record;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Native Noesis view for the ELINT Intercepts &amp; Journal drawer tab.
    /// Provides icon+code filter controls, a receiver summary pill, a fixed-header
    /// 7-column scrollable table with pooled rows, and an expandable Timeline &amp; Notes
    /// details panel with keyboard-focus-guarded TextBox editors.
    /// </summary>
    internal sealed class EwElintView : IEwDrawerPanelView
    {
        private const float RefreshIntervalSeconds = 0.25f;

        private const float ColEmitterWidth = 176f;
        private const float ColIdWidth = 58f;
        private const float ColBearingWidth = 78f;
        private const float ColBandWidth = 84f;
        private const float ColStateWidth = 86f;
        private const float ColStrengthWidth = 92f;
        private const float ColFixWidth = 104f;
        private const float RowHorizontalPadding = 12f;
        private const float TableMinWidth =
            ColEmitterWidth + ColIdWidth + ColBearingWidth + ColBandWidth +
            ColStateWidth + ColStrengthWidth + ColFixWidth + RowHorizontalPadding;

        private struct RowEntry
        {
            internal int Key;
            internal bool Silent;
            internal string Emitter;
            internal string IdText;
            internal string Bearing;
            internal string Band;
            internal string State;
            internal string Strength;
            internal bool SharedFix;
            internal string FixLabel;
            internal bool HasMapTarget;
            internal GeoPosition MapTargetGeo;
            internal string SubLine;
        }

        private sealed class RowView
        {
            internal Border Container;
            internal TextBlock EmitterText;
            internal TextBlock SubLineText;
            internal TextBlock IdText;
            internal TextBlock BearingText;
            internal TextBlock BandText;
            internal Border StatePill;
            internal TextBlock StatePillText;
            internal Border[] SignalBars;
            internal TextBlock SignalText;
            internal Noesis.Path FixIcon;
            internal TextBlock FixText;

            internal int BoundKey;
            internal int BoundIndex;
            internal bool BoundInitialized;
            internal bool BoundSilent;
            internal bool BoundSelected;
            internal bool IsHovered;
            internal string BoundEmitter;
            internal string BoundSubLine;
            internal string BoundId;
            internal string BoundBearing;
            internal string BoundBand;
            internal string BoundState;
            internal EwPillTone BoundStateTone;
            internal string BoundStrength;
            internal int BoundBars;
            internal bool BoundSharedFix;
            internal string BoundFixLabel;
            internal bool BoundHasMapTarget;
            internal GeoPosition BoundMapTargetGeo;
            internal MouseButtonEventHandler ClickHandler;
            internal MouseEventHandler EnterHandler;
            internal MouseEventHandler LeaveHandler;
        }

        private const double DoubleClickWindowSeconds = 0.38;
        private int _lastClickKey;
        private double _lastClickTime = -10.0;

        private Brush _transparentBrush;
        private Brush _rowSelectedBg;
        private Brush _rowHoverBg;
        private Brush _rowAltBg;

        private readonly Grid _root;
        private readonly Grid _contentGrid;
        private readonly Border _placeholder;

        // Filter strip & summary pill
        private readonly Button _liveBtn;
        private readonly TextBlock _liveBtnLabel;
        private readonly Noesis.Path _liveBtnIcon;
        private readonly Button _histBtn;
        private readonly TextBlock _histBtnLabel;
        private readonly Noesis.Path _histBtnIcon;
        private readonly Button _allBtn;
        private readonly TextBlock _allBtnLabel;
        private readonly Noesis.Path _allBtnIcon;
        private readonly Button _alertBtn;
        private readonly TextBlock _alertBtnLabel;
        private readonly Noesis.Path _alertBtnIcon;
        private readonly Border _summaryPill;
        private readonly TextBlock _summaryPillText;

        // Table & pooled rows
        private readonly ScrollViewer _tableHScroll;
        private readonly ScrollViewer _tableVScroll;
        private readonly StackPanel _rowsHost;
        private readonly TextBlock _emptyText;
        private readonly List<RowView> _rowPool = new List<RowView>(32);

        // Expandable Timeline & Notes details panel
        private readonly Border _detailsPanel;
        private readonly Button _pinBtn;
        private readonly TextBlock _pinBtnLabel;
        private readonly Noesis.Path _pinBtnIcon;
        private readonly TextBlock _firstText;
        private readonly TextBlock _lastHeardText;
        private readonly TextBlock _reporterText;
        private readonly TextBlock _platformText;
        private readonly TextBox _labelBox;
        private readonly TextBox _noteBox;
        private readonly TextBlock[] _timelineRows = new TextBlock[ElintJournalStore.TimelineLimit];
        private readonly ScrollViewer _detailsScroll;

        // Reusable data buffers (zero steady-state list reallocations)
        private readonly List<(Report Contact, bool Live)> _reports = new List<(Report, bool)>(64);
        private readonly List<RadarWarningSnapshot> _radarWarnings = new List<RadarWarningSnapshot>(32);
        private readonly List<TracklessWarningSnapshot> _trackless = new List<TracklessWarningSnapshot>(16);
        private readonly List<Record> _history = new List<Record>(ElintJournalStore.Capacity);
        private readonly List<RowEntry> _entries = new List<RowEntry>(64);

        private JournalView _view = JournalView.Live;
        private bool _alertsOnly;
        private ElintJournalStore _journal;
        private ObjectBase _lastUnit;
        private int _lastUnitId = int.MinValue;
        private int _selectedKey;
        private int _detailsLoadedKey;
        private int _detailsLoadedUnitId;
        private double _lastRefreshUnscaled = -10.0;
        private bool _forceRefresh = true;
        private bool _suppressTextSync;
        private bool _disposed;

        internal EwElintView()
        {
            EwTheme.EnsureInitialized();
            EnsureBrushes();

            _root = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            // Friendly-only placeholder
            _placeholder = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Collapsed,
                Child = new TextBlock
                {
                    Text = "Select a friendly unit",
                    Foreground = EwTheme.TextMuted,
                    FontSize = 11f,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _root.Children.Add(_placeholder);

            // Main content grid
            _contentGrid = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(8f, 6f, 8f, 6f)
            };
            _contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Filter strip + summary
            _contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1f, GridUnitType.Star) }); // Table
            _contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Details panel

            // Top bar: Row 0 = filter buttons, Row 1 = summary pill
            var topStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0f, 0f, 0f, 6f)
            };

            var filterStrip = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 0f, 5f)
            };

            _liveBtn = EwUiPrimitives.MakeButton(
                "LIVE", EwIconKind.Listen, () => SetFilterMode(JournalView.Live),
                "Live Intercepts", "Show currently radiating emitters and active warning rows.", minWidth: 58f);
            ExtractButtonParts(_liveBtn, out _liveBtnLabel, out _liveBtnIcon);
            _liveBtn.Margin = new Thickness(0f, 0f, 3f, 0f);
            filterStrip.Children.Add(_liveBtn);

            _histBtn = EwUiPrimitives.MakeButton(
                "HIST", EwIconKind.Clock, () => SetFilterMode(JournalView.History),
                "History (Silent)", "Show previously heard emitters that are currently silent.", minWidth: 58f);
            ExtractButtonParts(_histBtn, out _histBtnLabel, out _histBtnIcon);
            _histBtn.Margin = new Thickness(0f, 0f, 3f, 0f);
            filterStrip.Children.Add(_histBtn);

            _allBtn = EwUiPrimitives.MakeButton(
                "ALL", EwIconKind.Layers, () => SetFilterMode(JournalView.All),
                "All Intercepts", "Show both live and silent emitter records.", minWidth: 54f);
            ExtractButtonParts(_allBtn, out _allBtnLabel, out _allBtnIcon);
            _allBtn.Margin = new Thickness(0f, 0f, 10f, 0f);
            filterStrip.Children.Add(_allBtn);

            filterStrip.Children.Add(new Border
            {
                Width = 1f,
                Height = 16f,
                Background = EwTheme.BorderPrimary,
                Margin = new Thickness(0f, 0f, 10f, 0f),
                VerticalAlignment = VerticalAlignment.Center
            });

            _alertBtn = EwUiPrimitives.MakeButton(
                "ALRT", EwIconKind.Warn, ToggleAlertsOnly,
                "Warnings Only", "Filter to LOCK, LAUNCH, PITBULL, and MAWS rows only.", minWidth: 58f);
            ExtractButtonParts(_alertBtn, out _alertBtnLabel, out _alertBtnIcon);
            filterStrip.Children.Add(_alertBtn);

            topStack.Children.Add(filterStrip);

            _summaryPill = EwUiPrimitives.MakeLcdStrip(new TextBlock
            {
                Text = "No receiver",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            _summaryPill.HorizontalAlignment = HorizontalAlignment.Stretch;
            _summaryPillText = (TextBlock)_summaryPill.Child;
            topStack.Children.Add(_summaryPill);

            Grid.SetRow(topStack, 0);
            _contentGrid.Children.Add(topStack);

            // Fixed-header 7-column scrollable table wrapped in horizontal ScrollViewer fallback
            var tableBorder = new Border
            {
                Background = EwTheme.CardBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f)
            };

            var tableInnerGrid = new Grid
            {
                MinWidth = TableMinWidth,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            tableInnerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tableInnerGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1f, GridUnitType.Star) });

            Border headerBar = BuildTableHeader();
            Grid.SetRow(headerBar, 0);
            tableInnerGrid.Children.Add(headerBar);

            var bodyHost = new StackPanel
            {
                Orientation = Orientation.Vertical
            };

            _emptyText = new TextBlock
            {
                Text = "No live reports",
                Foreground = EwTheme.TextMuted,
                FontSize = 10f,
                Margin = new Thickness(10f, 10f, 10f, 10f),
                Visibility = Visibility.Collapsed
            };
            bodyHost.Children.Add(_emptyText);

            _rowsHost = new StackPanel
            {
                Orientation = Orientation.Vertical
            };
            bodyHost.Children.Add(_rowsHost);

            _tableVScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = bodyHost
            };
            Grid.SetRow(_tableVScroll, 1);
            tableInnerGrid.Children.Add(_tableVScroll);

            _tableHScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = tableInnerGrid
            };
            tableBorder.Child = _tableHScroll;

            Grid.SetRow(tableBorder, 1);
            _contentGrid.Children.Add(tableBorder);

            // Expandable Timeline & Notes details panel
            _detailsPanel = BuildDetailsPanel(
                out _pinBtn, out _pinBtnLabel, out _pinBtnIcon,
                out _firstText, out _lastHeardText, out _reporterText, out _platformText,
                out _labelBox, out _noteBox, out _detailsScroll, _timelineRows);
            _detailsPanel.Visibility = Visibility.Collapsed;

            Grid.SetRow(_detailsPanel, 2);
            _contentGrid.Children.Add(_detailsPanel);

            _root.Children.Add(_contentGrid);

            SyncFilterButtons();
        }

        public FrameworkElement Root => _root;
        public UIElement HeaderExtraTools => null;

        public void Refresh(ObjectBase unit, bool force)
        {
            if (_disposed || NoesisTeardown.InProgress || !IsAlive(_root))
                return;

            EnsureBrushes();

            bool friendly = unit != null && !unit.IsDestroyed && unit.IsPlayerObject;
            if (!friendly)
            {
                if (_lastUnit != null || _placeholder.Visibility != Visibility.Visible)
                {
                    ReleaseTypingFocusIfOurs();
                    ClearDataBuffers();
                    _journal = null;
                    _lastUnit = null;
                    _lastUnitId = 0;
                    _selectedKey = 0;
                    _detailsLoadedKey = 0;
                    _detailsLoadedUnitId = 0;
                    if (IsAlive(_detailsPanel))
                        _detailsPanel.Visibility = Visibility.Collapsed;
                    _contentGrid.Visibility = Visibility.Collapsed;
                    _placeholder.Visibility = Visibility.Visible;
                }
                return;
            }

            if (_placeholder.Visibility != Visibility.Collapsed)
            {
                _placeholder.Visibility = Visibility.Collapsed;
                _contentGrid.Visibility = Visibility.Visible;
                force = true;
            }

            int unitId = unit.UniqueID;
            bool unitChanged = unitId != _lastUnitId || !ReferenceEquals(unit, _lastUnit);
            double unscaledNow = Time.unscaledTimeAsDouble;

            bool needsRefresh = force
                || _forceRefresh
                || unitChanged
                || (unscaledNow - _lastRefreshUnscaled) >= RefreshIntervalSeconds
                || unscaledNow < _lastRefreshUnscaled;

            if (!needsRefresh)
                return;

            _forceRefresh = false;
            _lastRefreshUnscaled = unscaledNow;

            if (unitChanged)
            {
                ReleaseTypingFocusIfOurs();
                _lastUnit = unit;
                _lastUnitId = unitId;
                _selectedKey = 0;
                _detailsLoadedKey = 0;
                _detailsLoadedUnitId = 0;
                ResetTableScroll();
            }

            double missionNow = GameTime.missionElapsedTime;
            _journal = EwPassiveIntercepts.SyncJournal(unit, missionNow);

            bool receiver = EwPassiveIntercepts.HasReceiver(unit, out ReceiverTier tier, out float reception);
            bool hasMaws = MawsEquipmentResolver.HasMaws(unit);
            bool active = receiver && EwPassiveIntercepts.GetForUnit(unit, _reports);
            if (!receiver)
                _reports.Clear();

            EwWarningManager.CopyLiveRadarWarnings(unit, _radarWarnings);
            int extraRadars = 0, extraLocks = 0, extraLaunches = 0;
            for (int i = 0; i < _radarWarnings.Count; i++)
            {
                var rw = _radarWarnings[i];
                if (HasLiveReportForRadar(rw.SourceRadar))
                    continue;
                extraRadars++;
                if (rw.State == WarningThreatState.Lock) extraLocks++;
                else if (rw.State == WarningThreatState.Launch) extraLaunches++;
            }

            EwWarningManager.CopyLiveTracklessWarnings(unit, _trackless);
            int pitbulls = 0, maws = 0;
            for (int i = 0; i < _trackless.Count; i++)
            {
                if (_trackless[i].State == WarningThreatState.Pitbull) pitbulls++;
                else if (_trackless[i].State == WarningThreatState.MawsPlume) maws++;
            }

            int liveCount = extraRadars + pitbulls + maws;
            int locks = extraLocks;
            int launches = extraLaunches;
            for (int i = 0; i < _reports.Count; i++)
            {
                var report = _reports[i];
                if (!report.Live) continue;
                liveCount++;
                string st = report.Contact.State;
                if (st == "LOCK") locks++;
                else if (st == "LAUNCH") launches++;
                else if (st == "PITBULL") pitbulls++;
                else if (st == "MAWS") maws++;
            }

            bool hasTrackless = pitbulls > 0 || maws > 0 || EwWarningManager.HasLiveTracklessWarnings(unit);
            bool hasNativeWarning = unit.ThreateningMissile != null;

            string summaryText;
            EwPillTone summaryTone;
            if (!receiver && hasMaws)
            {
                summaryText = maws > 0 ? $"MAWS active · {maws} MAWS" : "MAWS active · No plume";
                summaryTone = maws > 0 ? EwPillTone.Bad : EwPillTone.Ok;
            }
            else if (!receiver)
            {
                summaryText = "No receiver";
                summaryTone = EwPillTone.Neutral;
            }
            else if (!active)
            {
                summaryText = "Receiver inactive";
                summaryTone = EwPillTone.Neutral;
            }
            else
            {
                summaryText = EwElintSummary.FormatSummary(
                    tier, reception, liveCount, locks, launches, pitbulls, maws, hasTrackless, hasNativeWarning);
                if (launches > 0 || pitbulls > 0 || maws > 0)
                    summaryTone = EwPillTone.Bad;
                else if (locks > 0 || (!hasTrackless && hasNativeWarning))
                    summaryTone = EwPillTone.Warn;
                else
                    summaryTone = EwPillTone.Ok;
            }
            if (!string.Equals(_summaryPillText.Text, summaryText, StringComparison.Ordinal))
                _summaryPillText.Text = summaryText;
            _summaryPillText.Foreground = summaryTone switch
            {
                EwPillTone.Ok => EwTheme.GreenFg,
                EwPillTone.Warn => EwTheme.SandActive,
                EwPillTone.Bad => EwTheme.RedFg,
                EwPillTone.Cyan => EwTheme.CyanFg,
                EwPillTone.Purple => EwTheme.PurpleFg,
                _ => EwTheme.TextMuted
            };

            // Build visible row list
            _entries.Clear();
            int filterMode = (int)_view;

            if ((receiver || hasMaws) && _view != JournalView.History)
                AppendLiveEntries(unit, missionNow, filterMode);

            if (_journal != null && _view != JournalView.Live)
                AppendHistoryEntries(filterMode);

            PromotePinnedEntries();
            SyncRows();

            // Refresh details panel if a row is selected
            if (_selectedKey != 0)
            {
                Record selected = _journal?.Find(_selectedKey);
                if (selected == null)
                {
                    SelectRow(0);
                }
                else
                {
                    RefreshDetailsPanel(selected, missionNow, unitId);
                }
            }
            else if (IsAlive(_detailsPanel) && _detailsPanel.Visibility != Visibility.Collapsed)
            {
                ReleaseTypingFocusIfOurs();
                _detailsPanel.Visibility = Visibility.Collapsed;
            }
        }

        public void OnHiddenOrDetached()
        {
            ReleaseTypingFocusIfOurs();
            _lastUnit = null;
            _lastUnitId = int.MinValue;
            _lastClickKey = 0;
            _lastClickTime = -10.0;
            _forceRefresh = true;
        }

        public void DisposeView()
        {
            if (_disposed)
                return;
            _disposed = true;

            ReleaseTypingFocusIfOurs();

            if (!NoesisTeardown.InProgress)
            {
                if (IsAlive(_labelBox))
                {
                    _labelBox.GotKeyboardFocus -= OnInputGotKeyboardFocus;
                    _labelBox.LostKeyboardFocus -= OnInputLostKeyboardFocus;
                    _labelBox.TextChanged -= OnLabelTextChanged;
                }
                if (IsAlive(_noteBox))
                {
                    _noteBox.GotKeyboardFocus -= OnInputGotKeyboardFocus;
                    _noteBox.LostKeyboardFocus -= OnInputLostKeyboardFocus;
                    _noteBox.TextChanged -= OnNoteTextChanged;
                }
                for (int i = 0; i < _rowPool.Count; i++)
                {
                    RowView row = _rowPool[i];
                    if (IsAlive(row.Container))
                    {
                        if (row.ClickHandler != null)
                            row.Container.MouseLeftButtonDown -= row.ClickHandler;
                        if (row.EnterHandler != null)
                            row.Container.MouseEnter -= row.EnterHandler;
                        if (row.LeaveHandler != null)
                            row.Container.MouseLeave -= row.LeaveHandler;
                    }
                }
            }

            _rowPool.Clear();
            ClearDataBuffers();
            _transparentBrush = null;
            _rowSelectedBg = null;
            _rowHoverBg = null;
            _rowAltBg = null;
            _journal = null;
            _lastUnit = null;
            _lastUnitId = int.MinValue;
            _selectedKey = 0;
            _detailsLoadedKey = 0;
            _detailsLoadedUnitId = 0;
        }

        private void PromotePinnedEntries()
        {
            if (_journal == null || _entries.Count <= 1)
                return;

            // Stable zero-GC insertion pass: float pinned rows to the top of Live, History, and All
            // while preserving existing alert/bearing/recency ordering within pinned and unpinned groups.
            int writeIdx = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                Record rec = _journal.Find(_entries[i].Key);
                if (rec == null || !rec.Pinned)
                    continue;

                if (i != writeIdx)
                {
                    RowEntry pinned = _entries[i];
                    for (int j = i; j > writeIdx; j--)
                        _entries[j] = _entries[j - 1];
                    _entries[writeIdx] = pinned;
                }
                writeIdx++;
            }
        }

        private void ClearDataBuffers()
        {
            _reports.Clear();
            _radarWarnings.Clear();
            _trackless.Clear();
            _history.Clear();
            _entries.Clear();
        }

        private bool HasLiveReportForRadar(SensorSystemRadar radar)
        {
            if (radar == null) return false;
            for (int i = 0; i < _reports.Count; i++)
            {
                if (_reports[i].Live && ReferenceEquals(_reports[i].Contact.Emitter, radar))
                    return true;
            }
            return false;
        }

        private void AppendLiveEntries(ObjectBase unit, double missionNow, int filterMode)
        {
            _reports.Sort(static (a, b) =>
            {
                int rank = ElintJournalStore.Alert(b.Contact.State).CompareTo(ElintJournalStore.Alert(a.Contact.State));
                return rank != 0 ? rank : a.Contact.Bearing.CompareTo(b.Contact.Bearing);
            });

            for (int i = 0; i < _reports.Count; i++)
            {
                var report = _reports[i];
                if (!report.Live) continue;
                Report c = report.Contact;
                if (!EwElintSummary.ShouldShowRow(isLive: true, ElintJournalStore.Alert(c.State), filterMode, _alertsOnly))
                    continue;

                bool fix = !c.WarningOnly && EwTriangulationManager.HasFix(unit, c.Host);
                ResolveMapTarget(c.Host, fix, out string fixLabel, out int trackId, out bool hasMapTarget, out GeoPosition mapGeo);
                string idText = c.WarningOnly
                    ? "RWR"
                    : (c.Classified ? (trackId > 0 ? trackId.ToString() : "Known") : $"{(int)(100 * c.Progress)}%");
                string bearingText = $"{(int)Math.Round(c.Bearing) % 360:000}°";
                if (c.WarningOnly && c.Emitter is SensorSystemRadar wr &&
                    EwWarningManager.TryGetRadarWarning(unit, wr, out float qBrg, out float qRes, out _))
                {
                    bearingText = WarningPhysicsMath.FormatSectorBearing(qBrg, qRes);
                }

                _entries.Add(new RowEntry
                {
                    Key = c.EmitterKey,
                    Silent = false,
                    Emitter = c.Label,
                    IdText = idText,
                    Bearing = bearingText,
                    Band = EwElintJournal.Band(c.Band),
                    State = c.State,
                    Strength = EwElintJournal.Strength(c.Signal),
                    SharedFix = fix || hasMapTarget,
                    FixLabel = fixLabel,
                    HasMapTarget = hasMapTarget,
                    MapTargetGeo = mapGeo,
                    SubLine = BuildSubLine(c.EmitterKey, silent: false)
                });
            }

            // Live RWR/normalized radar warnings not already reported by passive ESM.
            for (int i = 0; i < _radarWarnings.Count; i++)
            {
                var rw = _radarWarnings[i];
                if (HasLiveReportForRadar(rw.SourceRadar))
                    continue;
                string stateLabel = WarningPhysicsMath.StateLabel(rw.State);
                if (!EwElintSummary.ShouldShowRow(isLive: true, ElintJournalStore.Alert(stateLabel), filterMode, _alertsOnly))
                    continue;

                int key = EwElintJournal.ObserveWarningRadar(unit, in rw, missionNow);
                string strengthLabel = rw.Strength >= 0.66f ? "Strong" : rw.Strength >= 0.33f ? "Medium" : "Weak";
                _entries.Add(new RowEntry
                {
                    Key = key,
                    Silent = false,
                    Emitter = "Unknown radar",
                    IdText = "RWR",
                    Bearing = WarningPhysicsMath.FormatSectorBearing(rw.TrueDisplayBearingDeg, rw.AngularResolutionDeg),
                    Band = EwElintJournal.Band(rw.Band),
                    State = stateLabel,
                    Strength = strengthLabel,
                    SharedFix = false,
                    SubLine = BuildSubLine(key, silent: false)
                });
            }

            for (int i = 0; i < _trackless.Count; i++)
            {
                var w = _trackless[i];
                string stateLabel = WarningPhysicsMath.StateLabel(w.State);
                if (!EwElintSummary.ShouldShowRow(isLive: true, ElintJournalStore.Alert(stateLabel), filterMode, _alertsOnly))
                    continue;

                int key = EwElintJournal.GetOrAllocateTracklessKey(w.SourceObject);
                string emitterName = w.SourceKind == WarningSourceKind.ActiveSeeker ? "Unknown seeker" : "IR/UV plume";
                string idLabel = w.SourceKind == WarningSourceKind.ActiveSeeker ? "RWR" : "MAWS";
                string bandLabel = w.SourceKind == WarningSourceKind.MawsPlume ? "IR/UV" : EwElintJournal.Band(w.Band);
                string strengthLabel = w.Strength >= 0.66f ? "Strong" : w.Strength >= 0.33f ? "Medium" : "Weak";

                _entries.Add(new RowEntry
                {
                    Key = key,
                    Silent = false,
                    Emitter = emitterName,
                    IdText = idLabel,
                    Bearing = WarningPhysicsMath.FormatSectorBearing(w.TrueDisplayBearingDeg, w.HalfErrorDeg * 2f),
                    Band = bandLabel,
                    State = stateLabel,
                    Strength = strengthLabel,
                    SharedFix = false,
                    SubLine = BuildSubLine(key, silent: false)
                });
            }
        }

        private void AppendHistoryEntries(int filterMode)
        {
            _journal.Query(JournalView.History, _alertsOnly, _history);
            _history.Sort(static (a, b) => a.Pinned != b.Pinned
                ? b.Pinned.CompareTo(a.Pinned)
                : b.LastHeard.CompareTo(a.LastHeard));

            for (int i = 0; i < _history.Count; i++)
            {
                Record record = _history[i];
                ElintObservation c = record.Snapshot;
                if (!EwElintSummary.ShouldShowRow(isLive: false, ElintJournalStore.Alert(c.State), filterMode, _alertsOnly))
                    continue;

                ObjectBase host = c.PlatformKey != 0 ? EwUnitStateManager.FindUnit(c.PlatformKey) : null;
                bool isShared = c.Source == SourceKind.SharedFix;
                ResolveMapTarget(host, isShared, out string fixLabel, out int trackId, out bool hasMapTarget, out GeoPosition mapGeo);
                string idText = c.Classified
                    ? (trackId > 0 ? trackId.ToString() : "Known")
                    : (c.WarningOnly ? "RWR" : $"{(int)(100 * c.Progress)}%");

                _entries.Add(new RowEntry
                {
                    Key = c.EmitterKey,
                    Silent = true,
                    Emitter = c.EmitterLabel,
                    IdText = idText,
                    Bearing = $"{c.BearingDeg:000}°",
                    Band = c.BandLabel,
                    State = c.State,
                    Strength = c.StrengthLabel,
                    SharedFix = isShared || hasMapTarget,
                    FixLabel = fixLabel,
                    HasMapTarget = hasMapTarget,
                    MapTargetGeo = mapGeo,
                    SubLine = BuildSubLine(c.EmitterKey, silent: true)
                });
            }
        }

        private string BuildSubLine(int key, bool silent)
        {
            if (_view == JournalView.Live)
                return null;

            Record record = _journal?.Find(key);
            string status = silent
                ? (record != null ? $"Silent · Last heard {FormatClock(record.LastHeard)} · Last report above" : "Silent")
                : "Live";
            if (record != null && record.Pinned)
                status += "   [PIN]";
            if (!string.IsNullOrEmpty(record?.PersonalLabel))
                status += "   My label · " + record.PersonalLabel;
            return status;
        }

        private void SyncRows()
        {
            if (_entries.Count == 0)
            {
                string msg = _alertsOnly
                    ? "No emitter-linked warnings"
                    : _view == JournalView.Live
                        ? "No live reports"
                        : _view == JournalView.History
                            ? "No silent reports"
                            : "No reports";
                SetText(_emptyText, msg);
                if (_emptyText.Visibility != Visibility.Visible)
                    _emptyText.Visibility = Visibility.Visible;
            }
            else if (_emptyText.Visibility != Visibility.Collapsed)
            {
                _emptyText.Visibility = Visibility.Collapsed;
            }

            while (_rowPool.Count < _entries.Count)
            {
                RowView created = CreatePooledRow(_rowPool.Count);
                _rowPool.Add(created);
                _rowsHost.Children.Add(created.Container);
            }

            for (int i = 0; i < _rowPool.Count; i++)
            {
                RowView row = _rowPool[i];
                if (i < _entries.Count)
                {
                    if (row.Container.Visibility != Visibility.Visible)
                        row.Container.Visibility = Visibility.Visible;
                    RowEntry entry = _entries[i];
                    BindRow(row, i, in entry);
                }
                else
                {
                    row.BoundKey = 0;
                    if (row.IsHovered)
                    {
                        row.IsHovered = false;
                        ApplyRowBackground(row, i);
                    }
                    if (row.Container.Visibility != Visibility.Collapsed)
                        row.Container.Visibility = Visibility.Collapsed;
                }
            }
        }

        private RowView CreatePooledRow(int index)
        {
            var row = new RowView
            {
                SignalBars = new Border[4]
            };

            var rowStack = new StackPanel
            {
                Orientation = Orientation.Vertical
            };

            var columns = new Grid
            {
                Margin = new Thickness(6f, 3f, 6f, 3f)
            };
            AddTableColumns(columns);

            row.EmitterText = new TextBlock
            {
                FontSize = 10f,
                FontWeight = FontWeights.SemiBold,
                Foreground = EwTheme.TextLight,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };
            Grid.SetColumn(row.EmitterText, 0);
            columns.Children.Add(row.EmitterText);

            row.IdText = new TextBlock
            {
                FontSize = 10f,
                Foreground = EwTheme.TextLight,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };
            Grid.SetColumn(row.IdText, 1);
            columns.Children.Add(row.IdText);

            row.BearingText = new TextBlock
            {
                FontSize = 10f,
                Foreground = EwTheme.TextLight,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };
            Grid.SetColumn(row.BearingText, 2);
            columns.Children.Add(row.BearingText);

            row.BandText = new TextBlock
            {
                FontSize = 10f,
                Foreground = EwTheme.TextLight,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };
            Grid.SetColumn(row.BandText, 3);
            columns.Children.Add(row.BandText);

            row.StatePill = EwUiPrimitives.MakePill("", EwPillTone.Neutral);
            row.StatePill.HorizontalAlignment = HorizontalAlignment.Left;
            row.StatePill.Margin = new Thickness(0f, 0f, 6f, 0f);
            row.StatePillText = (TextBlock)row.StatePill.Child;
            Grid.SetColumn(row.StatePill, 4);
            columns.Children.Add(row.StatePill);

            var sigStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };
            var meter = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Height = 12f,
                Margin = new Thickness(0f, 0f, 5f, 0f)
            };
            for (int b = 0; b < 4; b++)
            {
                var bar = new Border
                {
                    Width = 3f,
                    Height = 3f + (b * 3f),
                    CornerRadius = new CornerRadius(0f),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = b < 3 ? new Thickness(0f, 0f, 1.5f, 0f) : new Thickness(0f),
                    Background = EwTheme.BorderPrimary
                };
                row.SignalBars[b] = bar;
                meter.Children.Add(bar);
            }
            sigStack.Children.Add(meter);
            row.SignalText = new TextBlock
            {
                FontSize = 9.5f,
                Foreground = EwTheme.TextLight,
                VerticalAlignment = VerticalAlignment.Center
            };
            sigStack.Children.Add(row.SignalText);
            Grid.SetColumn(sigStack, 5);
            columns.Children.Add(sigStack);

            var fixStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.FixIcon = EwIcons.Create(EwIconKind.Target, 10f, EwTheme.GreenFg);
            row.FixIcon.Margin = new Thickness(0f, 0f, 4f, 0f);
            row.FixIcon.Visibility = Visibility.Collapsed;
            fixStack.Children.Add(row.FixIcon);
            row.FixText = new TextBlock
            {
                Text = "Bearing only",
                FontSize = 9.5f,
                Foreground = EwTheme.TextMuted,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            fixStack.Children.Add(row.FixText);
            Grid.SetColumn(fixStack, 6);
            columns.Children.Add(fixStack);

            rowStack.Children.Add(columns);

            row.SubLineText = new TextBlock
            {
                FontSize = 9f,
                Foreground = EwTheme.TextMuted,
                Margin = new Thickness(12f, 0f, 6f, 3f),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = Visibility.Collapsed
            };
            rowStack.Children.Add(row.SubLineText);

            var container = new Border
            {
                Background = (index & 1) == 1 ? _rowAltBg : _transparentBrush,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                CornerRadius = new CornerRadius(0f),
                Child = rowStack
            };
            row.Container = container;
            row.BoundIndex = index;

            row.ClickHandler = (s, e) =>
            {
                if (_disposed || NoesisTeardown.InProgress || row.BoundKey == 0)
                    return;

                double now = Time.unscaledTimeAsDouble;
                bool isDoubleClick = row.BoundKey == _lastClickKey && (now - _lastClickTime) <= DoubleClickWindowSeconds;
                _lastClickKey = row.BoundKey;
                _lastClickTime = now;

                if (isDoubleClick && row.BoundHasMapTarget)
                {
                    CenterMapOnElintTarget(row.BoundMapTargetGeo);
                    e.Handled = true;
                    return;
                }

                if (_journal?.Find(row.BoundKey) != null)
                {
                    SelectRow(_selectedKey == row.BoundKey ? 0 : row.BoundKey);
                    e.Handled = true;
                }
            };
            row.EnterHandler = (s, e) =>
            {
                row.IsHovered = true;
                ApplyRowBackground(row, index);
            };
            row.LeaveHandler = (s, e) =>
            {
                row.IsHovered = false;
                ApplyRowBackground(row, index);
            };

            container.MouseLeftButtonDown += row.ClickHandler;
            container.MouseEnter += row.EnterHandler;
            container.MouseLeave += row.LeaveHandler;

            return row;
        }

        private void BindRow(RowView row, int index, in RowEntry entry)
        {
            bool firstBind = !row.BoundInitialized;
            row.BoundInitialized = true;
            row.BoundKey = entry.Key;
            bool selected = _selectedKey != 0 && entry.Key == _selectedKey;

            bool silentChanged = firstBind || row.BoundSilent != entry.Silent;
            row.BoundSilent = entry.Silent;
            if (silentChanged)
            {
                row.Container.Opacity = entry.Silent ? 0.68f : 1f;
            }

            if (firstBind || row.BoundSelected != selected || silentChanged || row.BoundIndex != index)
            {
                row.BoundSelected = selected;
                row.BoundIndex = index;
                ApplyRowBackground(row, index);
            }

            bool isAlert = ElintJournalStore.Alert(entry.State);
            Brush textBrush = entry.Silent
                ? EwTheme.TextMuted
                : (isAlert ? EwTheme.SandActive : EwTheme.TextLight);

            if (silentChanged || !string.Equals(row.BoundEmitter, entry.Emitter, StringComparison.Ordinal))
            {
                row.BoundEmitter = entry.Emitter;
                SetText(row.EmitterText, entry.Emitter);
            }
            if (!ReferenceEquals(row.EmitterText.Foreground, textBrush))
                row.EmitterText.Foreground = textBrush;

            if (!string.Equals(row.BoundId, entry.IdText, StringComparison.Ordinal))
            {
                row.BoundId = entry.IdText;
                SetText(row.IdText, entry.IdText);
            }
            if (!ReferenceEquals(row.IdText.Foreground, textBrush))
                row.IdText.Foreground = textBrush;

            if (!string.Equals(row.BoundBearing, entry.Bearing, StringComparison.Ordinal))
            {
                row.BoundBearing = entry.Bearing;
                SetText(row.BearingText, entry.Bearing);
            }
            if (!ReferenceEquals(row.BearingText.Foreground, textBrush))
                row.BearingText.Foreground = textBrush;

            if (!string.Equals(row.BoundBand, entry.Band, StringComparison.Ordinal))
            {
                row.BoundBand = entry.Band;
                SetText(row.BandText, entry.Band);
            }
            if (!ReferenceEquals(row.BandText.Foreground, textBrush))
                row.BandText.Foreground = textBrush;

            EwPillTone stateTone = StatePillTone(entry.State, entry.Silent);
            if (!string.Equals(row.BoundState, entry.State, StringComparison.Ordinal) || row.BoundStateTone != stateTone)
            {
                row.BoundState = entry.State;
                row.BoundStateTone = stateTone;
                EwUiPrimitives.SetPill(row.StatePill, row.StatePillText, entry.State, stateTone);
            }

            int bars = EwElintSummary.StrengthBars(entry.Strength);
            if (!string.Equals(row.BoundStrength, entry.Strength, StringComparison.Ordinal) || row.BoundBars != bars)
            {
                row.BoundStrength = entry.Strength;
                row.BoundBars = bars;
                SetText(row.SignalText, entry.Strength ?? "—");
                Brush activeBrush = bars <= 1
                    ? EwTheme.RedFg
                    : (bars == 2 ? EwTheme.SandActive : EwTheme.GreenFg);
                for (int b = 0; b < 4; b++)
                    row.SignalBars[b].Background = b < bars ? activeBrush : EwTheme.BorderPrimary;
            }
            Brush sigBrush = entry.Silent ? EwTheme.TextMuted : EwTheme.TextLight;
            if (!ReferenceEquals(row.SignalText.Foreground, sigBrush))
                row.SignalText.Foreground = sigBrush;

            row.BoundHasMapTarget = entry.HasMapTarget;
            row.BoundMapTargetGeo = entry.MapTargetGeo;

            string nextFixLabel = string.IsNullOrEmpty(entry.FixLabel)
                ? (entry.SharedFix ? "Shared fix" : "Bearing only")
                : entry.FixLabel;

            if (firstBind || row.BoundSharedFix != entry.SharedFix || !string.Equals(row.BoundFixLabel, nextFixLabel, StringComparison.Ordinal) || silentChanged)
            {
                row.BoundSharedFix = entry.SharedFix;
                row.BoundFixLabel = nextFixLabel;
                if (entry.SharedFix)
                {
                    row.FixIcon.Visibility = Visibility.Visible;
                    SetText(row.FixText, nextFixLabel);
                    row.FixText.Foreground = EwTheme.GreenFg;
                }
                else
                {
                    row.FixIcon.Visibility = Visibility.Collapsed;
                    SetText(row.FixText, nextFixLabel);
                    row.FixText.Foreground = EwTheme.TextMuted;
                }
            }

            if (!string.Equals(row.BoundSubLine, entry.SubLine, StringComparison.Ordinal))
            {
                row.BoundSubLine = entry.SubLine;
                if (string.IsNullOrEmpty(entry.SubLine))
                {
                    row.SubLineText.Visibility = Visibility.Collapsed;
                }
                else
                {
                    SetText(row.SubLineText, entry.SubLine);
                    row.SubLineText.Visibility = Visibility.Visible;
                }
            }
        }

        private void ApplyRowBackground(RowView row, int index)
        {
            if (row == null || !IsAlive(row.Container))
                return;

            Brush bg = row.BoundSelected
                ? _rowSelectedBg
                : (row.IsHovered ? _rowHoverBg : ((index & 1) == 1 ? _rowAltBg : _transparentBrush));
            if (!ReferenceEquals(row.Container.Background, bg))
                row.Container.Background = bg;
        }

        private void EnsureBrushes()
        {
            if (!IsAlive(_transparentBrush))
                _transparentBrush = new SolidColorBrush(Noesis.Color.FromArgb(0, 0, 0, 0));
            if (!IsAlive(_rowSelectedBg))
                _rowSelectedBg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0x3D, 0x39, 0x33));
            if (!IsAlive(_rowHoverBg))
                _rowHoverBg = new SolidColorBrush(Noesis.Color.FromArgb(255, 0x35, 0x32, 0x33));
            if (!IsAlive(_rowAltBg))
                _rowAltBg = new SolidColorBrush(Noesis.Color.FromArgb(90, 0x1A, 0x19, 0x1A));
        }

        private void SelectRow(int key)
        {
            Record record = key == 0 ? null : _journal?.Find(key);
            int nextKey = record != null ? key : 0;

            if (nextKey == 0 && _selectedKey != 0)
                ReleaseTypingFocusIfOurs();

            _selectedKey = nextKey;

            if (record != null)
            {
                _detailsScroll?.ScrollToTop();
                RefreshDetailsPanel(record, GameTime.missionElapsedTime, _lastUnitId);
            }
            else if (IsAlive(_detailsPanel))
            {
                _detailsLoadedKey = 0;
                _detailsLoadedUnitId = 0;
                _detailsPanel.Visibility = Visibility.Collapsed;
            }

            // Refresh row selection highlights without rebuilding the table
            for (int i = 0; i < _entries.Count && i < _rowPool.Count; i++)
            {
                RowView row = _rowPool[i];
                bool sel = _selectedKey != 0 && row.BoundKey == _selectedKey;
                if (row.BoundSelected != sel)
                {
                    row.BoundSelected = sel;
                    ApplyRowBackground(row, i);
                }
            }
        }

        private void RefreshDetailsPanel(Record record, double missionNow, int unitId)
        {
            if (!IsAlive(_detailsPanel))
                return;

            if (_detailsPanel.Visibility != Visibility.Visible)
                _detailsPanel.Visibility = Visibility.Visible;

            ElintObservation c = record.Snapshot;
            string source = c.Source == SourceKind.SharedFix ? "Shared fix" : "Local";
            SetText(_firstText, $"First heard {FormatClock(record.FirstHeard)}  ·  {(_journal.IsLive(record) ? "Live" : "Silent")}");
            SetText(_lastHeardText, $"Last heard {FormatClock(record.LastHeard)}  ·  {FormatClock(missionNow - record.LastHeard)} ago");
            SetText(_reporterText, $"Reporter  {c.ReporterName}  ·  {source}");
            SetText(_platformText, "Platform  " + (c.PlatformLabel ?? "Unknown"));

            SetText(_pinBtnLabel, record.Pinned ? "UNPIN" : "PIN");
            EwUiPrimitives.SetButtonState(
                _pinBtn,
                record.Pinned ? EwButtonTone.SandActive : EwButtonTone.Inactive,
                _pinBtnLabel,
                _pinBtnIcon);

            // Push text only when switching records or when the TextBox does NOT have keyboard focus.
            bool recordSwitched = _detailsLoadedKey != _selectedKey || _detailsLoadedUnitId != unitId;
            _detailsLoadedKey = _selectedKey;
            _detailsLoadedUnitId = unitId;

            if (recordSwitched || !IsBoxFocused(_labelBox))
            {
                string wantLabel = record.PersonalLabel ?? string.Empty;
                if (!string.Equals(_labelBox.Text, wantLabel, StringComparison.Ordinal))
                {
                    _suppressTextSync = true;
                    try { _labelBox.Text = wantLabel; }
                    finally { _suppressTextSync = false; }
                }
            }

            if (recordSwitched || !IsBoxFocused(_noteBox))
            {
                string wantNote = record.Note ?? string.Empty;
                if (!string.Equals(_noteBox.Text, wantNote, StringComparison.Ordinal))
                {
                    _suppressTextSync = true;
                    try { _noteBox.Text = wantNote; }
                    finally { _suppressTextSync = false; }
                }
            }

            int eventCount = record.EventCount;
            for (int i = 0; i < _timelineRows.Length; i++)
            {
                TextBlock tb = _timelineRows[i];
                if (i < eventCount)
                {
                    var e = record.EventAt(eventCount - 1 - i);
                    string label = e.Kind switch
                    {
                        JournalEvent.StateChanged => e.State,
                        JournalEvent.SharedFix => "Shared fix",
                        JournalEvent.Detected => "Detected · " + e.State,
                        JournalEvent.Reacquired => "Reacquired · " + e.State,
                        _ => "Classified"
                    };
                    SetText(tb, $"{FormatClock(e.Time)}  {label}");
                    if (tb.Visibility != Visibility.Visible)
                        tb.Visibility = Visibility.Visible;
                }
                else if (tb.Visibility != Visibility.Collapsed)
                {
                    tb.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void SetFilterMode(JournalView mode)
        {
            if (_disposed || NoesisTeardown.InProgress || mode == _view)
                return;

            _view = mode;
            ResetTableScroll();
            SelectRow(0);
            SyncFilterButtons();
            _forceRefresh = true;
            Refresh(_lastUnit, force: true);
        }

        private void ToggleAlertsOnly()
        {
            if (_disposed || NoesisTeardown.InProgress)
                return;

            _alertsOnly = !_alertsOnly;
            ResetTableScroll();
            SelectRow(0);
            SyncFilterButtons();
            _forceRefresh = true;
            Refresh(_lastUnit, force: true);
        }

        private void OnPinClick()
        {
            if (_disposed || NoesisTeardown.InProgress || _selectedKey == 0)
                return;

            Record record = _journal?.Find(_selectedKey);
            if (record == null)
                return;

            record.Pinned = !record.Pinned;
            _forceRefresh = true;
            Refresh(_lastUnit, force: true);
        }

        private void SyncFilterButtons()
        {
            EwUiPrimitives.SetButtonState(_liveBtn, _view == JournalView.Live ? EwButtonTone.SandActive : EwButtonTone.Inactive, _liveBtnLabel, _liveBtnIcon);
            EwUiPrimitives.SetButtonState(_histBtn, _view == JournalView.History ? EwButtonTone.SandActive : EwButtonTone.Inactive, _histBtnLabel, _histBtnIcon);
            EwUiPrimitives.SetButtonState(_allBtn, _view == JournalView.All ? EwButtonTone.SandActive : EwButtonTone.Inactive, _allBtnLabel, _allBtnIcon);
            EwUiPrimitives.SetButtonState(_alertBtn, _alertsOnly ? EwButtonTone.Red : EwButtonTone.Inactive, _alertBtnLabel, _alertBtnIcon);
        }

        private void ResetTableScroll()
        {
            if (!NoesisTeardown.InProgress && IsAlive(_tableVScroll))
                _tableVScroll.ScrollToTop();
        }

        private void OnInputGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_disposed || NoesisTeardown.InProgress)
                return;

            if (sender is UIElement el && IsOurInput(el))
            {
                InputHandler input = Singleton<InputHandler>.Instance;
                if (input != null)
                {
                    input.typingActive = true;
                    input.typingElement = el;
                }
            }
        }

        private void OnInputLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (NoesisTeardown.InProgress)
                return;

            Visual newFocus = e?.NewFocus;
            if (newFocus != null && IsInsideOurInputs(newFocus))
                return;

            ReleaseTypingFocusIfOurs();
        }

        private void OnLabelTextChanged(object sender, RoutedEventArgs e)
        {
            if (_disposed || _suppressTextSync || NoesisTeardown.InProgress || _selectedKey == 0)
                return;

            Record record = _journal?.Find(_selectedKey);
            if (record != null)
                record.PersonalLabel = _labelBox.Text;
        }

        private void OnNoteTextChanged(object sender, RoutedEventArgs e)
        {
            if (_disposed || _suppressTextSync || NoesisTeardown.InProgress || _selectedKey == 0)
                return;

            Record record = _journal?.Find(_selectedKey);
            if (record != null)
                record.Note = _noteBox.Text;
        }

        private bool IsOurInput(UIElement el)
        {
            return el != null && (ReferenceEquals(el, _labelBox) || ReferenceEquals(el, _noteBox));
        }

        private bool IsInsideOurInputs(Visual visual)
        {
            if (visual == null)
                return false;
            if (IsAlive(_labelBox) && (ReferenceEquals(visual, _labelBox) || _labelBox.IsAncestorOf(visual)))
                return true;
            if (IsAlive(_noteBox) && (ReferenceEquals(visual, _noteBox) || _noteBox.IsAncestorOf(visual)))
                return true;
            return false;
        }

        private void ReleaseTypingFocusIfOurs()
        {
            if (NoesisTeardown.InProgress)
                return;

            InputHandler input = Singleton<InputHandler>.Instance;
            if (input != null && IsOurInput(input.typingElement))
            {
                input.typingActive = false;
                input.typingElement = null;
            }
        }

        private static bool IsBoxFocused(TextBox box)
        {
            return IsAlive(box) && box.IsKeyboardFocusWithin;
        }

        private static Border BuildTableHeader()
        {
            var grid = new Grid
            {
                Margin = new Thickness(6f, 4f, 6f, 4f)
            };
            AddTableColumns(grid);

            string[] headers = { "Emitter", "ID", "Brg", "Bnd", "St", "Sig", "Fix" };
            for (int i = 0; i < headers.Length; i++)
            {
                var tb = new TextBlock
                {
                    Text = headers[i],
                    Foreground = EwTheme.TextMuted,
                    FontSize = 9.5f,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(tb, i);
                grid.Children.Add(tb);
            }

            return new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                Child = grid
            };
        }

        private Border BuildDetailsPanel(
            out Button pinBtn,
            out TextBlock pinBtnLabel,
            out Noesis.Path pinBtnIcon,
            out TextBlock firstText,
            out TextBlock lastHeardText,
            out TextBlock reporterText,
            out TextBlock platformText,
            out TextBox labelBox,
            out TextBox noteBox,
            out ScrollViewer detailsScroll,
            TextBlock[] timelineRows)
        {
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Noesis.Path clockIcon = EwIcons.Create(EwIconKind.Clock, 11f, EwTheme.SandActive);
            clockIcon.Margin = new Thickness(0f, 0f, 5f, 0f);
            titleStack.Children.Add(clockIcon);
            titleStack.Children.Add(new TextBlock
            {
                Text = "Timeline & Notes",
                Foreground = EwTheme.TextLight,
                FontSize = 10.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            pinBtn = EwUiPrimitives.MakeButton(
                "PIN", EwIconKind.Pin, OnPinClick,
                "Pin Record", "Keep this emitter record pinned at the top of the table and protected from eviction.", minWidth: 58f);
            ExtractButtonParts(pinBtn, out pinBtnLabel, out pinBtnIcon);
            pinBtn.Margin = new Thickness(0f, 0f, 4f, 0f);
            Grid.SetColumn(pinBtn, 1);
            headerGrid.Children.Add(pinBtn);

            Button closeBtn = EwUiPrimitives.MakeButton(
                "CLOSE", null, () => SelectRow(0),
                "Close Details", "Collapse the Timeline & Notes panel.", minWidth: 52f);
            Grid.SetColumn(closeBtn, 2);
            headerGrid.Children.Add(closeBtn);

            var headerStrip = new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                Padding = new Thickness(7f, 4f, 6f, 4f),
                Child = headerGrid
            };

            var bodyGrid = new Grid
            {
                Margin = new Thickness(7f, 6f, 7f, 6f)
            };
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15f, GridUnitType.Star) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10f, GridUnitType.Pixel) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            var leftStack = new StackPanel { Orientation = Orientation.Vertical };
            firstText = MakeMetaText();
            lastHeardText = MakeMetaText();
            reporterText = MakeMetaText();
            platformText = MakeMetaText();
            leftStack.Children.Add(firstText);
            leftStack.Children.Add(lastHeardText);
            leftStack.Children.Add(reporterText);
            leftStack.Children.Add(platformText);

            var formGrid = new Grid { Margin = new Thickness(0f, 6f, 0f, 0f) };
            formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82f, GridUnitType.Pixel) });
            formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            formGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(4f, GridUnitType.Pixel) });
            formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lblLabel = new TextBlock
            {
                Text = "Personal label",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(lblLabel, 0);
            Grid.SetColumn(lblLabel, 0);
            formGrid.Children.Add(lblLabel);

            labelBox = MakeEditorBox(ElintJournalStore.LabelLimit);
            labelBox.GotKeyboardFocus += OnInputGotKeyboardFocus;
            labelBox.LostKeyboardFocus += OnInputLostKeyboardFocus;
            labelBox.TextChanged += OnLabelTextChanged;
            Grid.SetRow(labelBox, 0);
            Grid.SetColumn(labelBox, 1);
            formGrid.Children.Add(labelBox);

            var noteLabel = new TextBlock
            {
                Text = "My note",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(noteLabel, 2);
            Grid.SetColumn(noteLabel, 0);
            formGrid.Children.Add(noteLabel);

            noteBox = MakeEditorBox(ElintJournalStore.NoteLimit);
            noteBox.GotKeyboardFocus += OnInputGotKeyboardFocus;
            noteBox.LostKeyboardFocus += OnInputLostKeyboardFocus;
            noteBox.TextChanged += OnNoteTextChanged;
            Grid.SetRow(noteBox, 2);
            Grid.SetColumn(noteBox, 1);
            formGrid.Children.Add(noteBox);

            leftStack.Children.Add(formGrid);
            Grid.SetColumn(leftStack, 0);
            bodyGrid.Children.Add(leftStack);

            var timelineStack = new StackPanel { Orientation = Orientation.Vertical };
            for (int i = 0; i < timelineRows.Length; i++)
            {
                var tb = new TextBlock
                {
                    Foreground = EwTheme.TextLight,
                    FontSize = 9.5f,
                    Margin = new Thickness(0f, 0f, 0f, 2f),
                    TextWrapping = TextWrapping.Wrap,
                    Visibility = Visibility.Collapsed
                };
                timelineRows[i] = tb;
                timelineStack.Children.Add(tb);
            }
            Grid.SetColumn(timelineStack, 2);
            bodyGrid.Children.Add(timelineStack);

            detailsScroll = new ScrollViewer
            {
                MaxHeight = 148f,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = bodyGrid
            };

            var rootStack = new StackPanel { Orientation = Orientation.Vertical };
            rootStack.Children.Add(headerStrip);
            rootStack.Children.Add(detailsScroll);

            return new Border
            {
                Background = EwTheme.CardBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Margin = new Thickness(0f, 6f, 0f, 0f),
                Child = rootStack
            };
        }

        private static TextBox MakeEditorBox(int maxLength)
        {
            return new TextBox
            {
                MaxLength = maxLength,
                FontSize = 10f,
                Foreground = EwTheme.TextLight,
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CaretBrush = EwTheme.SandActive,
                SelectionBrush = EwTheme.SandActive,
                Padding = new Thickness(4f, 2f, 4f, 2f),
                MinHeight = 20f,
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        private static TextBlock MakeMetaText()
        {
            return new TextBlock
            {
                Foreground = EwTheme.TextLight,
                FontSize = 9.5f,
                Margin = new Thickness(0f, 0f, 0f, 2f),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        private static void AddTableColumns(Grid grid)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColEmitterWidth, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColIdWidth, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColBearingWidth, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColBandWidth, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColStateWidth, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColStrengthWidth, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColFixWidth, GridUnitType.Pixel) });
        }

        private static EwPillTone StatePillTone(string state, bool silent)
        {
            if (silent)
                return EwPillTone.Neutral;

            switch (state)
            {
                case "LAUNCH":
                case "PITBULL":
                case "MAWS":
                    return EwPillTone.Bad;
                case "LOCK":
                    return EwPillTone.Warn;
                case "JAM":
                    return EwPillTone.Purple;
                case "RELAY":
                    return EwPillTone.Cyan;
                default:
                    return EwPillTone.Neutral;
            }
        }

        private static string FormatClock(double seconds)
        {
            int t = (int)Math.Max(0, seconds);
            return $"{t / 3600:00}:{t / 60 % 60:00}:{t % 60:00}";
        }

        private static void ExtractButtonParts(Button btn, out TextBlock label, out Noesis.Path icon)
        {
            label = null;
            icon = null;
            if (btn?.Content is StackPanel stack)
            {
                int count = stack.Children.Count;
                for (int i = 0; i < count; i++)
                {
                    UIElement child = stack.Children[i];
                    if (label == null && child is TextBlock tb)
                        label = tb;
                    else if (icon == null && child is Noesis.Path p)
                        icon = p;
                }
            }
        }

        private static void ResolveMapTarget(
            ObjectBase host,
            bool hasSharedFix,
            out string fixLabel,
            out int trackId,
            out bool hasMapTarget,
            out GeoPosition mapGeo)
        {
            fixLabel = hasSharedFix ? "Shared fix" : "Bearing only";
            trackId = 0;
            hasMapTarget = false;
            mapGeo = default;

            if (host == null || host.IsDestroyed)
                return;

            // Fog-of-war safe: only use real player-held plotting-table tracks or triangulated fixes.
            // Never leak unlocalized enemy UniqueID, true ship name, or truth position.
            Vehicle veh = Globals._playerTaskforce?.PlottingTable?.VehicleForObject(host);
            if (veh != null && veh.PositionEstimate.HasValue)
            {
                trackId = veh.Id;
                mapGeo = veh.PositionEstimate.Value.Item1;
                hasMapTarget = true;
                fixLabel = hasSharedFix ? "Shared fix" : "Tracked";
                return;
            }

            if (EwTriangulationManager.TryGetPlayerFix(host.UniqueID, out TriangulatedFixRecord triFix))
            {
                mapGeo = triFix.FixGeo;
                hasMapTarget = true;
                fixLabel = "Shared fix";
            }
        }

        private static void CenterMapOnElintTarget(GeoPosition geo)
        {
            var map = Globals._mainGameViewModel?.Map;
            if (map?.DisplayMap != null)
                map.DisplayMap.Center = geo;
        }

        private static void SetText(TextBlock tb, string text)
        {
            string next = text ?? string.Empty;
            if (tb != null && !string.Equals(tb.Text, next, StringComparison.Ordinal))
                tb.Text = next;
        }

        private static bool IsAlive(BaseComponent comp)
        {
            return comp != null && !comp.IsDisposed;
        }
    }
}
