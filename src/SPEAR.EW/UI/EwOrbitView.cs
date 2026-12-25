#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using Noesis;
using SeaPower;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Native Noesis drawer view for configuring automated aircraft racetrack orbits
    /// for any friendly player-controlled aircraft.
    /// </summary>
    internal sealed class EwOrbitView : IEwDrawerPanelView
    {
        private static readonly float[] StandoffRangePresets = { 40f, 60f, 80f, 100f, 120f };
        private static readonly float[] FollowDistancePresets = { 15f, 25f, 40f, 60f, 80f };

        private readonly Grid _root;
        private readonly Border _placeholder;
        private readonly TextBlock _placeholderText;
        private readonly ScrollViewer _scrollViewer;
        private readonly StackPanel _contentStack;

        // Header status strip
        private readonly TextBlock _flightTitleText;
        private readonly Border _statusPill;
        private readonly TextBlock _statusPillText;
        private readonly TextBlock _summaryText;

        // Read-only DCM yield banner
        private readonly Border _dcmBanner;

        // Primary action bar
        private readonly Button _placeAimBtn;
        private readonly TextBlock _placeAimLabel;
        private readonly Noesis.Path _placeAimIcon;
        private readonly Button _startBtn;
        private readonly TextBlock _startLabel;
        private readonly Noesis.Path _startIcon;
        private readonly Button _cancelBtn;
        private readonly TextBlock _cancelTipTitle;
        private readonly TextBlock _cancelTipBody;

        // Anchor section
        private readonly Button _anchorMapBtn;
        private readonly Button _anchorStandoffBtn;
        private readonly Button _anchorCvBtn;

        private readonly StackPanel _standoffPanel;
        private readonly Button _pickTargetBtn;
        private readonly TextBlock _pickTargetLabel;
        private readonly Button[] _standoffRangeBtns = new Button[5];

        private readonly StackPanel _followPanel;
        private readonly Button _carrierPrevBtn;
        private readonly Button _carrierCycleBtn;
        private readonly TextBlock _carrierNameText;
        private readonly TextBlock _carrierIndexText;
        private readonly Button _carrierNextBtn;
        private readonly Button _stationAheadBtn;
        private readonly Button _stationPortBtn;
        private readonly Button _stationStbdBtn;
        private readonly Button _stationOffsetBtn;
        private readonly Grid _followDistRow;
        private readonly Button[] _followDistBtns = new Button[5];

        // Geometry & options section
        private readonly Button _sizeTightBtn;
        private readonly Button _sizeStdBtn;
        private readonly Button _sizeWideBtn;

        private readonly Button _patternTrailBtn;
        private readonly Button _patternCounterBtn;

        private readonly Button _hdgMinusBtn;
        private readonly Button _hdgAutoBtn;
        private readonly Button _hdgPlusBtn;
        private readonly Button _hdgFaceBtn;
        private readonly TextBlock _hdgFaceLabel;

        private readonly ColumnDefinition _ecoGapCol;
        private readonly ColumnDefinition _ecoCol;
        private readonly Button _altStaggerBtn;
        private readonly Button _lastWpBtn;
        private readonly Button _ecoBtn;

        // Reusable scratch buffers
        private readonly List<ObjectBase> _carrierScratch = new List<ObjectBase>(16);
        private readonly List<Aircraft> _memberScratch = new List<Aircraft>(8);
        private readonly StringBuilder _tmpSb = new StringBuilder(96);

        private Aircraft _aircraft;
        private bool _disposed;
        private bool _stateInitialized;
        private int _lastUnitId;
        private int _lastGroupKey;
        private string _lastBaseFlightName;
        private int _lastMemberCount = -1;
        private string _lastFlightTitle;
        private bool _lastPlaceholderVisible;
        private string _lastPlaceholderMsg;
        private string _lastStatusText;
        private EwPillTone _lastStatusTone;
        private string _lastSummaryText;
        private bool _lastSummaryAmber;
        private bool _lastDcmYield;
        private RacetrackMapPickMode _lastPickMode;
        private bool _lastActive;
        private int _lastSlotCount;
        private bool _lastArmed;
        private RacetrackAnchorMode _lastAnchorMode;
        private RacetrackFleetStation _lastFollowStation;
        private int _lastFollowDistInt;
        private int _lastStandoffDistInt;
        private bool _lastHasAimPoint;
        private int _lastCarrierId;
        private int _lastCarrierCount;
        private int _lastCarrierIndex;
        private string _lastCarrierDisplayName;
        private RacetrackSizePreset _lastPreset;
        private RacetrackPattern _lastPattern;
        private RacetrackOrientationMode _lastOrientMode;
        private int _lastManualDegInt;
        private bool _lastStaggerAlt;
        private bool _lastEcoEligible;
        private bool _lastEcoLoiter;

        internal EwOrbitView()
        {
            EwTheme.EnsureInitialized();

            _root = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };

            _placeholderText = new TextBlock
            {
                Text = "Select a friendly aircraft",
                Foreground = EwTheme.TextMuted,
                FontSize = 11f,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(16f)
            };
            _placeholder = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Collapsed,
                Child = _placeholderText
            };
            _root.Children.Add(_placeholder);

            _contentStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(8f, 6f, 8f, 8f)
            };

            // -----------------------------------------------------------------
            // 1. Flight header + live status pill + compact telemetry line
            // -----------------------------------------------------------------
            var headerCardBody = new StackPanel { Orientation = Orientation.Vertical };

            var titleRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 3f) };
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _flightTitleText = new TextBlock
            {
                Text = "—",
                Foreground = EwTheme.TextLight,
                FontSize = 11f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_flightTitleText, 0);
            titleRow.Children.Add(_flightTitleText);

            _statusPill = EwUiPrimitives.MakePill("STANDBY", EwPillTone.Neutral);
            _statusPillText = (TextBlock)_statusPill.Child;
            _statusPill.Margin = new Thickness(6f, 0f, 0f, 0f);
            Grid.SetColumn(_statusPill, 1);
            titleRow.Children.Add(_statusPill);
            headerCardBody.Children.Add(titleRow);

            _summaryText = new TextBlock
            {
                Text = "MAP · TRAIL · AUTO",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            headerCardBody.Children.Add(_summaryText);

            _contentStack.Children.Add(new Border
            {
                Background = EwTheme.RecessBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(8f, 6f, 8f, 6f),
                Margin = new Thickness(0f, 0f, 0f, 6f),
                Child = headerCardBody
            });

            // -----------------------------------------------------------------
            // 2. Read-only DCM yield banner (collapsed unless yielding)
            // -----------------------------------------------------------------
            var dcmGrid = new Grid();
            dcmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dcmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            dcmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Noesis.Path dcmIcon = EwIcons.Create(EwIconKind.Warn, 11f, EwTheme.SandText);
            dcmIcon.Margin = new Thickness(0f, 0f, 5f, 0f);
            Grid.SetColumn(dcmIcon, 0);
            dcmGrid.Children.Add(dcmIcon);

            var dcmLabel = new TextBlock
            {
                Text = "DCM",
                Foreground = EwTheme.SandText,
                FontSize = 10f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dcmLabel, 1);
            dcmGrid.Children.Add(dcmLabel);

            var dcmFlag = new TextBlock
            {
                Text = "ORBIT YIELD",
                Foreground = EwTheme.SandText,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dcmFlag, 2);
            dcmGrid.Children.Add(dcmFlag);

            _dcmBanner = new Border
            {
                Background = EwTheme.SandActive,
                BorderBrush = EwTheme.SandBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(7f, 4f, 7f, 4f),
                Margin = new Thickness(0f, 0f, 0f, 6f),
                Visibility = Visibility.Collapsed,
                Child = dcmGrid
            };
            EwUiPrimitives.AttachTooltip(
                _dcmBanner,
                "DCM Positioning Active",
                "Dynamic Campaign Mod currently controls this flight's racetrack positioning. SPEAR pauses automated orbit waypoints while keeping EW physics and passive ESM active.");
            _contentStack.Children.Add(_dcmBanner);

            // -----------------------------------------------------------------
            // 3. Action bar: [PLACE & AIM] [START / ACTIVE] [Power]
            // -----------------------------------------------------------------
            var actionGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _placeAimBtn = EwUiPrimitives.MakeButton(
                "PLACE & AIM",
                EwIconKind.Place,
                OnPlaceAimClick,
                "Place & Aim on Map (2-Click)",
                "Click 1: place orbit center on the map (shows reach ring). Click 2: click direction to face (right-click or Esc keeps Auto heading).");
            _placeAimBtn.MinHeight = 26f;
            ExtractButtonParts(_placeAimBtn, out _placeAimLabel, out _placeAimIcon);
            Grid.SetColumn(_placeAimBtn, 0);
            actionGrid.Children.Add(_placeAimBtn);

            _startBtn = EwUiPrimitives.MakeButton(
                "START",
                EwIconKind.Orbit,
                OnStartApplyClick,
                "Start / Apply Orbit",
                "Immediately starts or refreshes the racetrack orbit using the current anchor, size, pattern, and heading settings.");
            _startBtn.MinHeight = 26f;
            ExtractButtonParts(_startBtn, out _startLabel, out _startIcon);
            Grid.SetColumn(_startBtn, 2);
            actionGrid.Children.Add(_startBtn);

            _cancelBtn = EwUiPrimitives.MakeButton(
                null,
                EwIconKind.Power,
                OnCancelClick,
                null,
                null,
                minWidth: 30f);
            _cancelBtn.MinHeight = 26f;
            AttachDynamicTooltip(_cancelBtn, out _cancelTipTitle, out _cancelTipBody);
            _cancelTipTitle.Text = "Stop / Cancel Orbit";
            _cancelTipBody.Text = "Stops and disarms the racetrack orbit, or cancels an active map-click selection.";
            Grid.SetColumn(_cancelBtn, 4);
            actionGrid.Children.Add(_cancelBtn);

            _contentStack.Children.Add(actionGrid);

            // -----------------------------------------------------------------
            // 4. ANCHOR card
            // -----------------------------------------------------------------
            Border anchorCard = EwUiPrimitives.MakeCard("ANCHOR", EwIconKind.Anchor, out _, out StackPanel anchorBody);

            _anchorMapBtn = EwUiPrimitives.MakeButton(
                "MAP", null, OnAnchorMapClick,
                "Fixed Map Point",
                "Anchors the orbit to the last waypoint, current position, or a 2-click map placement.");
            _anchorStandoffBtn = EwUiPrimitives.MakeButton(
                "STANDOFF", null, OnAnchorStandoffClick,
                "Standoff From Point",
                "Places the orbit back from a clicked target or map point at the selected range, facing it.");
            _anchorCvBtn = EwUiPrimitives.MakeButton(
                "CV", null, OnAnchorFollowClick,
                "Follow Carrier / Flagship",
                "Tethers the orbit to a friendly carrier or formation leader so it moves with the fleet.");
            anchorBody.Children.Add(MakeEqualRow(0f, _anchorMapBtn, _anchorStandoffBtn, _anchorCvBtn));

            // Contextual: Standoff sub-row
            _standoffPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0f, 5f, 0f, 0f),
                Visibility = Visibility.Collapsed
            };
            _pickTargetBtn = EwUiPrimitives.MakeButton(
                "Pick Target",
                EwIconKind.Target,
                OnPickStandoffTargetClick,
                "Pick Standoff Target (1-Click)",
                "Click a target or map point to place the racetrack at the chosen standoff distance facing it.");
            _pickTargetBtn.Margin = new Thickness(0f, 0f, 0f, 4f);
            ExtractButtonParts(_pickTargetBtn, out _pickTargetLabel, out _);
            _standoffPanel.Children.Add(_pickTargetBtn);

            for (int i = 0; i < StandoffRangePresets.Length; i++)
            {
                int idx = i;
                int dist = (int)StandoffRangePresets[i];
                _standoffRangeBtns[i] = EwUiPrimitives.MakeButton(
                    dist.ToString(),
                    null,
                    () => OnStandoffRangeClick(idx),
                    $"Standoff Range: {dist} nm",
                    $"Positions the standoff orbit {dist} nm back from the target point.");
            }
            _standoffPanel.Children.Add(MakeLabeledEqualRow("NM", 0f, _standoffRangeBtns));
            anchorBody.Children.Add(_standoffPanel);

            // Contextual: Follow Carrier sub-row
            _followPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0f, 5f, 0f, 0f),
                Visibility = Visibility.Collapsed
            };

            var carrierRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 4f) };
            carrierRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            carrierRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            carrierRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            carrierRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            carrierRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _carrierPrevBtn = EwUiPrimitives.MakeButton(
                "‹", null, OnCarrierPrevClick,
                "Previous Anchor Ship",
                "Cycle to the previous friendly carrier or formation leader.", minWidth: 24f);
            Grid.SetColumn(_carrierPrevBtn, 0);
            carrierRow.Children.Add(_carrierPrevBtn);

            var carrierCenterGrid = new Grid();
            carrierCenterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            carrierCenterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _carrierNameText = new TextBlock
            {
                Text = "NO CV/LEAD",
                Foreground = EwTheme.TextLight,
                FontSize = 10f,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(_carrierNameText, 0);
            carrierCenterGrid.Children.Add(_carrierNameText);

            _carrierIndexText = new TextBlock
            {
                Text = "0/0",
                Foreground = EwTheme.TextMuted,
                FontSize = 9f,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6f, 0f, 0f, 0f)
            };
            Grid.SetColumn(_carrierIndexText, 1);
            carrierCenterGrid.Children.Add(_carrierIndexText);

            _carrierCycleBtn = new Button
            {
                Content = carrierCenterGrid,
                Background = EwTheme.BtnInactive,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                Padding = new Thickness(6f, 3f, 6f, 3f),
                MinHeight = 22f,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
                Focusable = false
            };
            _carrierCycleBtn.Click += (s, e) => OnCarrierNextClick();
            _carrierCycleBtn.MouseEnter += (s, e) =>
            {
                if (ReferenceEquals(_carrierCycleBtn.Background, EwTheme.BtnInactive))
                    _carrierCycleBtn.Background = EwTheme.BtnHover;
            };
            _carrierCycleBtn.MouseLeave += (s, e) =>
            {
                if (ReferenceEquals(_carrierCycleBtn.Background, EwTheme.BtnHover))
                    _carrierCycleBtn.Background = EwTheme.BtnInactive;
            };
            EwUiPrimitives.AttachTooltip(
                _carrierCycleBtn,
                "Anchor Carrier / Flagship",
                "Click to cycle friendly carriers and formation leaders to tether this orbit to.");
            Grid.SetColumn(_carrierCycleBtn, 2);
            carrierRow.Children.Add(_carrierCycleBtn);

            _carrierNextBtn = EwUiPrimitives.MakeButton(
                "›", null, OnCarrierNextClick,
                "Next Anchor Ship",
                "Cycle to the next friendly carrier or formation leader.", minWidth: 24f);
            Grid.SetColumn(_carrierNextBtn, 4);
            carrierRow.Children.Add(_carrierNextBtn);

            _followPanel.Children.Add(carrierRow);

            _stationAheadBtn = EwUiPrimitives.MakeButton(
                "AHEAD", null, () => OnFollowStationClick(RacetrackFleetStation.Ahead),
                "Station: Ahead", "Tethers the orbit ahead of the flagship bow at the selected distance.");
            _stationPortBtn = EwUiPrimitives.MakeButton(
                "PORT", null, () => OnFollowStationClick(RacetrackFleetStation.Port),
                "Station: Port Flank", "Tethers the orbit on the port flank of the flagship.");
            _stationStbdBtn = EwUiPrimitives.MakeButton(
                "STBD", null, () => OnFollowStationClick(RacetrackFleetStation.Starboard),
                "Station: Starboard Flank", "Tethers the orbit on the starboard flank of the flagship.");
            _stationOffsetBtn = EwUiPrimitives.MakeButton(
                "OFFSET", null, () => OnFollowStationClick(RacetrackFleetStation.CustomLastWaypoint),
                "Station: Keep Offset", "Locks the orbit's current logical center offset relative to flagship heading.");
            _followPanel.Children.Add(MakeEqualRow(4f, _stationAheadBtn, _stationPortBtn, _stationStbdBtn, _stationOffsetBtn));

            for (int i = 0; i < FollowDistancePresets.Length; i++)
            {
                int idx = i;
                int dist = (int)FollowDistancePresets[i];
                _followDistBtns[i] = EwUiPrimitives.MakeButton(
                    dist.ToString(),
                    null,
                    () => OnFollowDistClick(idx),
                    $"Follow Distance: {dist} nm",
                    $"Maintains the orbit {dist} nm from the tethered carrier or flagship.");
            }
            _followDistRow = MakeLabeledEqualRow("NM", 0f, _followDistBtns);
            _followPanel.Children.Add(_followDistRow);
            anchorBody.Children.Add(_followPanel);

            _contentStack.Children.Add(anchorCard);

            // -----------------------------------------------------------------
            // 5. GEOMETRY card: Size, Pattern, Heading, Options
            // -----------------------------------------------------------------
            Border geomCard = EwUiPrimitives.MakeCard("GEOMETRY", EwIconKind.Orbit, out _, out StackPanel geomBody);

            _sizeTightBtn = EwUiPrimitives.MakeButton(
                "12×4", null, () => OnSizeClick(RacetrackSizePreset.Tight),
                "Tight (12 × 4 nm)", "Compact 12 nm hot leg × 4 nm width for narrow standoff corridors.");
            _sizeStdBtn = EwUiPrimitives.MakeButton(
                "20×5", null, () => OnSizeClick(RacetrackSizePreset.Standard),
                "Standard (20 × 5 nm)", "Balanced 20 nm hot leg × 5 nm width for EW jamming and patrol orbits.");
            _sizeWideBtn = EwUiPrimitives.MakeButton(
                "35×8", null, () => OnSizeClick(RacetrackSizePreset.Wide),
                "Wide (35 × 8 nm)", "Wide 35 nm hot leg × 8 nm width for high-speed CAP, AEW, or tanker tracks.");
            geomBody.Children.Add(MakeLabeledEqualRow("SIZE", 5f, _sizeTightBtn, _sizeStdBtn, _sizeWideBtn));

            _patternTrailBtn = EwUiPrimitives.MakeButton(
                "TRAIL", null, () => OnPatternClick(RacetrackPattern.Trail),
                "Trail (Same Direction)", "All flight elements orbit the same direction evenly spaced around the racetrack.");
            _patternCounterBtn = EwUiPrimitives.MakeButton(
                "COUNTER", null, () => OnPatternClick(RacetrackPattern.CounterRotate),
                "Counter-Rotate", "Alternating elements fly opposite directions so one aircraft stays on the hot leg (auto-enables ALT±).");
            geomBody.Children.Add(MakeLabeledEqualRow("PAT", 5f, _patternTrailBtn, _patternCounterBtn));

            _hdgMinusBtn = EwUiPrimitives.MakeButton(
                "-15°", null, () => OnRotateClick(-15f),
                "Rotate -15°", "Rotates the racetrack hot leg counter-clockwise by 15 degrees.");
            _hdgAutoBtn = EwUiPrimitives.MakeButton(
                "AUTO", null, OnHdgAutoClick,
                "Auto Heading", "Automatically aligns the hot leg perpendicular to the nearest threat or carrier course.");
            _hdgPlusBtn = EwUiPrimitives.MakeButton(
                "+15°", null, () => OnRotateClick(15f),
                "Rotate +15°", "Rotates the racetrack hot leg clockwise by 15 degrees.");
            _hdgFaceBtn = EwUiPrimitives.MakeButton(
                "FACE PT", null, OnFacePointClick,
                "Face Map Point", "Click any map point to orient the hot leg toward it.");
            ExtractButtonParts(_hdgFaceBtn, out _hdgFaceLabel, out _);
            geomBody.Children.Add(MakeLabeledEqualRow("HDG", 5f, _hdgMinusBtn, _hdgAutoBtn, _hdgPlusBtn, _hdgFaceBtn));

            // Options row: [ALT±] [WP] [ECO (EW-eligible only)]
            var optRowGrid = new Grid();
            optRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36f, GridUnitType.Pixel) });
            optRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            optRowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            var optLabel = new TextBlock
            {
                Text = "OPT",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(optLabel, 0);
            optRowGrid.Children.Add(optLabel);

            var optBtnGrid = new Grid();
            optBtnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            optBtnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            optBtnGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            _ecoGapCol = new ColumnDefinition { Width = new GridLength(0f, GridUnitType.Pixel) };
            _ecoCol = new ColumnDefinition { Width = new GridLength(0f, GridUnitType.Pixel) };
            optBtnGrid.ColumnDefinitions.Add(_ecoGapCol);
            optBtnGrid.ColumnDefinitions.Add(_ecoCol);

            _altStaggerBtn = EwUiPrimitives.MakeButton(
                "ALT±", null, OnToggleStaggerAltClick,
                "Altitude Stagger (±2,000 ft)",
                "Vertically separates flight elements by 2,000 ft steps to prevent stacking (auto-enabled on Counter-Rotate).");
            Grid.SetColumn(_altStaggerBtn, 0);
            optBtnGrid.Children.Add(_altStaggerBtn);

            _lastWpBtn = EwUiPrimitives.MakeButton(
                "WP", null, OnToggleLastWpClick,
                "Auto-Enter at Last Waypoint",
                "Automatically enters this racetrack orbit when the flight reaches its last waypoint.");
            Grid.SetColumn(_lastWpBtn, 2);
            optBtnGrid.Children.Add(_lastWpBtn);

            _ecoBtn = EwUiPrimitives.MakeButton(
                "ECO", EwIconKind.Eco, OnToggleEcoClick,
                "Eco Loiter Speed",
                "Drops EW flight to loiter speed to conserve fuel (reduces RAT-powered pod output below 355 kts).");
            _ecoBtn.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_ecoBtn, 4);
            optBtnGrid.Children.Add(_ecoBtn);

            Grid.SetColumn(optBtnGrid, 2);
            optRowGrid.Children.Add(optBtnGrid);
            geomBody.Children.Add(optRowGrid);

            _contentStack.Children.Add(geomCard);

            _scrollViewer = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Focusable = false,
                Content = _contentStack
            };
            _root.Children.Add(_scrollViewer);
        }

        public FrameworkElement Root => _root;
        public UIElement HeaderExtraTools => null;

        public void Refresh(ObjectBase unit, bool force)
        {
            if (_disposed || NoesisTeardown.InProgress || !IsAlive(_root))
                return;

            if (!EwConfig.EnableRacetrackOrbit)
            {
                _aircraft = null;
                ShowPlaceholder("Racetrack Orbit disabled in settings");
                return;
            }

            if (!(unit is Aircraft ac) || ac.IsDestroyed || ac._taskforce != Globals._playerTaskforce || !ac.AcceptsOrdersFromPlayer)
            {
                _aircraft = null;
                ShowPlaceholder("Select a friendly aircraft");
                return;
            }

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(ac);
            if (cfg == null)
            {
                _aircraft = null;
                ShowPlaceholder("Select a friendly aircraft");
                return;
            }

            HidePlaceholder();

            int unitId = ac.UniqueID;
            bool unitChanged = unitId != _lastUnitId || cfg.GroupKey != _lastGroupKey || !ReferenceEquals(_aircraft, ac);
            _aircraft = ac;
            if (unitChanged)
            {
                _lastUnitId = unitId;
                _lastGroupKey = cfg.GroupKey;
                force = true;
            }

            // Flight header
            EwRacetrackManager.CollectGroupMembers(ac, _memberScratch);
            int memberCount = _memberScratch.Count;
            string flightTitle = BuildFlightTitle(ac, memberCount);
            if (force || !string.Equals(flightTitle, _lastFlightTitle, StringComparison.Ordinal))
            {
                _lastFlightTitle = flightTitle;
                SetText(_flightTitleText, flightTitle);
            }

            // Pick mode & status pill
            bool isThisPicking = EwRacetrackManager.AimPointGroupKey == cfg.GroupKey;
            RacetrackMapPickMode pickMode = isThisPicking ? EwRacetrackManager.ActiveMapPickMode : RacetrackMapPickMode.None;
            bool pickingAny = pickMode != RacetrackMapPickMode.None;
            bool active = cfg.IsGroupActiveInRacetrack;
            int slots = active ? Math.Max(1, cfg.ActiveSlotCount) : 0;
            bool armed = cfg.EnabledAtLastWaypoint;

            if (force || !_stateInitialized || pickMode != _lastPickMode || active != _lastActive || slots != _lastSlotCount || armed != _lastArmed)
            {
                string statusLabel;
                EwPillTone statusTone;
                if (pickingAny)
                {
                    statusLabel = "PICK MAP";
                    statusTone = EwPillTone.Warn;
                }
                else if (active)
                {
                    statusLabel = slots == 1 ? "ACTIVE · 1" : $"ACTIVE · {slots}";
                    statusTone = EwPillTone.Ok;
                }
                else if (armed)
                {
                    statusLabel = "ARMED · WP";
                    statusTone = EwPillTone.Warn;
                }
                else
                {
                    statusLabel = "STANDBY";
                    statusTone = EwPillTone.Neutral;
                }

                if (force || !string.Equals(statusLabel, _lastStatusText, StringComparison.Ordinal) || statusTone != _lastStatusTone)
                {
                    _lastStatusText = statusLabel;
                    _lastStatusTone = statusTone;
                    EwUiPrimitives.SetPill(_statusPill, _statusPillText, statusLabel, statusTone);
                }

                // Action bar buttons
                string placeLabel = pickMode == RacetrackMapPickMode.PlaceAndAim_Aim
                    ? "CLK 2/2"
                    : (pickMode == RacetrackMapPickMode.PlaceAndAim_Center ? "CLK 1/2" : "PLACE & AIM");
                SetText(_placeAimLabel, placeLabel);
                bool pickingPlace = pickMode == RacetrackMapPickMode.PlaceAndAim_Center || pickMode == RacetrackMapPickMode.PlaceAndAim_Aim;
                EwUiPrimitives.SetButtonState(_placeAimBtn, pickingPlace ? EwButtonTone.SandActive : EwButtonTone.Inactive, _placeAimLabel, _placeAimIcon);

                SetText(_startLabel, active ? "ACTIVE" : "START");
                EwUiPrimitives.SetButtonState(_startBtn, active ? EwButtonTone.SandActive : EwButtonTone.Inactive, _startLabel, _startIcon);

                bool canCancel = pickingAny || active || armed;
                _cancelBtn.IsEnabled = canCancel;
                _cancelBtn.Opacity = canCancel ? 1f : 0.36f;
                EwUiPrimitives.SetButtonState(_cancelBtn, canCancel ? EwButtonTone.Red : EwButtonTone.Inactive);
                if (pickingAny)
                {
                    SetText(_cancelTipTitle, "Cancel Map Pick");
                    SetText(_cancelTipBody, "Cancels active map point selection without stopping an existing orbit.");
                }
                else
                {
                    SetText(_cancelTipTitle, "Stop / Cancel Orbit");
                    SetText(_cancelTipBody, "Stops and disarms the racetrack orbit for this flight.");
                }
            }

            // DCM yield notice (read-only)
            bool dcmYield = DcmEwBridge.ShouldYieldRacetrack(ac);
            if (force || !_stateInitialized || dcmYield != _lastDcmYield)
            {
                _lastDcmYield = dcmYield;
                SetVisibility(_dcmBanner, dcmYield ? Visibility.Visible : Visibility.Collapsed);
            }

            // Anchor mode & contextual sub-rows
            RacetrackAnchorMode anchor = cfg.AnchorMode;
            bool isFollow = anchor == RacetrackAnchorMode.FollowCarrier;
            bool isStandoff = anchor == RacetrackAnchorMode.Standoff;
            bool isMap = !isFollow && !isStandoff;
            int standoffDistInt = (int)Math.Round(cfg.StandoffRangeNm);
            int followDistInt = (int)Math.Round(cfg.FollowDistanceNm);
            bool hasAimPoint = cfg.HasAimPoint;

            if (force || !_stateInitialized || anchor != _lastAnchorMode || pickMode != _lastPickMode ||
                standoffDistInt != _lastStandoffDistInt || hasAimPoint != _lastHasAimPoint)
            {
                EwUiPrimitives.SetButtonState(_anchorMapBtn, isMap ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_anchorStandoffBtn, isStandoff ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_anchorCvBtn, isFollow ? EwButtonTone.SandActive : EwButtonTone.Inactive);

                SetVisibility(_standoffPanel, isStandoff ? Visibility.Visible : Visibility.Collapsed);
                SetVisibility(_followPanel, isFollow ? Visibility.Visible : Visibility.Collapsed);

                if (isStandoff)
                {
                    bool pickingStandoff = pickMode == RacetrackMapPickMode.StandoffFromPoint;
                    string pickText = pickingStandoff
                        ? "Click Map..."
                        : (hasAimPoint ? $"Re-Pick · {standoffDistInt} nm" : "Pick Target");
                    SetText(_pickTargetLabel, pickText);
                    EwUiPrimitives.SetButtonState(_pickTargetBtn, pickingStandoff ? EwButtonTone.SandActive : EwButtonTone.Inactive, _pickTargetLabel);

                    for (int i = 0; i < StandoffRangePresets.Length; i++)
                    {
                        bool sel = Math.Abs(cfg.StandoffRangeNm - StandoffRangePresets[i]) < 2.5f;
                        EwUiPrimitives.SetButtonState(_standoffRangeBtns[i], sel ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                    }
                }
            }

            if (isFollow)
            {
                RacetrackContextMenuPatch.CollectFriendlyCarrierAnchors(_carrierScratch, maxCount: 16);
                int carrierCount = _carrierScratch.Count;
                int carrierIdx = -1;
                for (int i = 0; i < carrierCount; i++)
                {
                    if (_carrierScratch[i].UniqueID == cfg.FollowCarrierId)
                    {
                        carrierIdx = i;
                        break;
                    }
                }
                if (carrierIdx < 0 && carrierCount > 0)
                    carrierIdx = 0;

                string carrierName = carrierIdx >= 0 ? _carrierScratch[carrierIdx].DisplayNameShort : "NO CV/LEAD";
                int effectiveCarrierId = carrierIdx >= 0 ? _carrierScratch[carrierIdx].UniqueID : 0;

                if (force || !_stateInitialized ||
                    effectiveCarrierId != _lastCarrierId ||
                    carrierCount != _lastCarrierCount ||
                    carrierIdx != _lastCarrierIndex ||
                    !string.Equals(carrierName, _lastCarrierDisplayName, StringComparison.Ordinal))
                {
                    _lastCarrierId = effectiveCarrierId;
                    _lastCarrierCount = carrierCount;
                    _lastCarrierIndex = carrierIdx;
                    _lastCarrierDisplayName = carrierName;

                    SetText(_carrierNameText, carrierName);
                    SetText(_carrierIndexText, carrierCount > 0 ? $"{carrierIdx + 1}/{carrierCount}" : "0/0");
                    bool canCycle = carrierCount > 1;
                    _carrierPrevBtn.IsEnabled = canCycle;
                    _carrierNextBtn.IsEnabled = canCycle;
                    _carrierCycleBtn.IsEnabled = carrierCount > 0;
                }

                RacetrackFleetStation station = cfg.FollowStation;
                if (force || !_stateInitialized || station != _lastFollowStation || followDistInt != _lastFollowDistInt || anchor != _lastAnchorMode)
                {
                    EwUiPrimitives.SetButtonState(_stationAheadBtn, station == RacetrackFleetStation.Ahead ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_stationPortBtn, station == RacetrackFleetStation.Port ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_stationStbdBtn, station == RacetrackFleetStation.Starboard ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_stationOffsetBtn, station == RacetrackFleetStation.CustomLastWaypoint ? EwButtonTone.SandActive : EwButtonTone.Inactive);

                    bool showDist = station != RacetrackFleetStation.CustomLastWaypoint;
                    SetVisibility(_followDistRow, showDist ? Visibility.Visible : Visibility.Collapsed);
                    if (showDist)
                    {
                        for (int i = 0; i < FollowDistancePresets.Length; i++)
                        {
                            bool sel = Math.Abs(cfg.FollowDistanceNm - FollowDistancePresets[i]) < 2.5f;
                            EwUiPrimitives.SetButtonState(_followDistBtns[i], sel ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                        }
                    }
                }
            }

            // Size & Pattern
            RacetrackSizePreset preset = cfg.Preset;
            if (force || !_stateInitialized || preset != _lastPreset)
            {
                _lastPreset = preset;
                EwUiPrimitives.SetButtonState(_sizeTightBtn, preset == RacetrackSizePreset.Tight ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_sizeStdBtn, preset == RacetrackSizePreset.Standard ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_sizeWideBtn, preset == RacetrackSizePreset.Wide ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            }

            RacetrackPattern pattern = cfg.Pattern;
            if (force || !_stateInitialized || pattern != _lastPattern)
            {
                _lastPattern = pattern;
                EwUiPrimitives.SetButtonState(_patternTrailBtn, pattern == RacetrackPattern.Trail ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_patternCounterBtn, pattern == RacetrackPattern.CounterRotate ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            }

            // Heading trim
            RacetrackOrientationMode orientMode = cfg.OrientationMode;
            int manualDegInt = orientMode == RacetrackOrientationMode.ManualAngle
                ? NormalizeHeadingDeg(EwUnitStateManager.UnityYawToDisplayTrueBearing(cfg.ManualAxisDeg, ac.Position.Value))
                : 0;
            bool pickingFace = pickMode == RacetrackMapPickMode.FaceMapPoint;
            if (force || !_stateInitialized || orientMode != _lastOrientMode || pickMode != _lastPickMode)
            {
                EwUiPrimitives.SetButtonState(_hdgAutoBtn, (orientMode == RacetrackOrientationMode.Auto && !pickingFace) ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                SetText(_hdgFaceLabel, pickingFace ? "CLICK..." : "FACE PT");
                EwUiPrimitives.SetButtonState(
                    _hdgFaceBtn,
                    (pickingFace || orientMode == RacetrackOrientationMode.AimPoint) ? EwButtonTone.SandActive : EwButtonTone.Inactive,
                    _hdgFaceLabel);
            }

            // Options row
            bool staggerAlt = cfg.StaggerAltitude;
            bool ecoEligible = EwRacetrackManager.IsEwAutoRacetrackEligible(ac);
            bool ecoLoiter = cfg.EcoLoiter;
            if (force || !_stateInitialized || staggerAlt != _lastStaggerAlt || armed != _lastArmed || ecoEligible != _lastEcoEligible || ecoLoiter != _lastEcoLoiter)
            {
                _lastStaggerAlt = staggerAlt;
                _lastEcoEligible = ecoEligible;
                _lastEcoLoiter = ecoLoiter;

                EwUiPrimitives.SetButtonState(_altStaggerBtn, staggerAlt ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_lastWpBtn, armed ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                SetVisibility(_ecoBtn, ecoEligible ? Visibility.Visible : Visibility.Collapsed);
                _ecoGapCol.Width = ecoEligible ? new GridLength(4f, GridUnitType.Pixel) : new GridLength(0f, GridUnitType.Pixel);
                _ecoCol.Width = ecoEligible ? new GridLength(1f, GridUnitType.Star) : new GridLength(0f, GridUnitType.Pixel);
                if (ecoEligible)
                    EwUiPrimitives.SetButtonState(_ecoBtn, ecoLoiter ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            }

            // Summary telemetry line
            if (force || !_stateInitialized || pickMode != _lastPickMode || anchor != _lastAnchorMode ||
                cfg.FollowStation != _lastFollowStation || followDistInt != _lastFollowDistInt ||
                standoffDistInt != _lastStandoffDistInt || hasAimPoint != _lastHasAimPoint ||
                orientMode != _lastOrientMode || manualDegInt != _lastManualDegInt || pattern != _lastPattern)
            {
                bool amber;
                string summary = BuildSummaryLine(pickMode, isFollow, isStandoff, cfg.FollowStation, followDistInt, standoffDistInt, hasAimPoint, pattern, orientMode, manualDegInt, out amber);
                if (force || !string.Equals(summary, _lastSummaryText, StringComparison.Ordinal) || amber != _lastSummaryAmber)
                {
                    _lastSummaryText = summary;
                    _lastSummaryAmber = amber;
                    SetText(_summaryText, summary);
                    _summaryText.Foreground = amber ? EwTheme.SandActive : EwTheme.TextMuted;
                }
            }

            _lastPickMode = pickMode;
            _lastActive = active;
            _lastSlotCount = slots;
            _lastArmed = armed;
            _lastAnchorMode = anchor;
            _lastFollowStation = cfg.FollowStation;
            _lastFollowDistInt = followDistInt;
            _lastStandoffDistInt = standoffDistInt;
            _lastHasAimPoint = hasAimPoint;
            _lastOrientMode = orientMode;
            _lastManualDegInt = manualDegInt;
            _stateInitialized = true;
        }

        public void OnHiddenOrDetached()
        {
            _aircraft = null;
            _carrierScratch.Clear();
            _memberScratch.Clear();
            _stateInitialized = false;
            _lastUnitId = 0;
            _lastGroupKey = 0;
        }

        public void DisposeView()
        {
            _disposed = true;
            _aircraft = null;
            _carrierScratch.Clear();
            _memberScratch.Clear();
            _stateInitialized = false;
        }

        private void ShowPlaceholder(string message)
        {
            if (!_lastPlaceholderVisible || !string.Equals(_lastPlaceholderMsg, message, StringComparison.Ordinal))
            {
                _lastPlaceholderVisible = true;
                _lastPlaceholderMsg = message;
                SetText(_placeholderText, message);
                SetVisibility(_placeholder, Visibility.Visible);
                SetVisibility(_scrollViewer, Visibility.Collapsed);
            }
            _stateInitialized = false;
        }

        private void HidePlaceholder()
        {
            if (_lastPlaceholderVisible)
            {
                _lastPlaceholderVisible = false;
                SetVisibility(_placeholder, Visibility.Collapsed);
                SetVisibility(_scrollViewer, Visibility.Visible);
            }
        }

        private string BuildFlightTitle(Aircraft ac, int memberCount)
        {
            string name = ac.DisplayNameShort ?? "AIRCRAFT";
            if (memberCount == _lastMemberCount &&
                string.Equals(name, _lastBaseFlightName, StringComparison.Ordinal) &&
                _lastFlightTitle != null)
            {
                return _lastFlightTitle;
            }

            _lastBaseFlightName = name;
            _lastMemberCount = memberCount;
            if (memberCount > 1)
            {
                _tmpSb.Clear();
                _tmpSb.Append(name);
                _tmpSb.Append(" ×");
                _tmpSb.Append(memberCount);
                return _tmpSb.ToString();
            }
            return name;
        }

        private string BuildSummaryLine(
            RacetrackMapPickMode pickMode,
            bool isFollow,
            bool isStandoff,
            RacetrackFleetStation station,
            int followDistInt,
            int standoffDistInt,
            bool hasAimPoint,
            RacetrackPattern pattern,
            RacetrackOrientationMode orientMode,
            int manualDegInt,
            out bool amber)
        {
            if (pickMode == RacetrackMapPickMode.PlaceAndAim_Center)
            {
                amber = true;
                return "CLICK 1/2: CENTER (R-CLK/ESC CANCEL)";
            }
            if (pickMode == RacetrackMapPickMode.PlaceAndAim_Aim)
            {
                amber = true;
                return "CLICK 2/2: FACE DIR (R-CLK/ESC AUTO)";
            }
            if (pickMode == RacetrackMapPickMode.StandoffFromPoint)
            {
                amber = true;
                _tmpSb.Clear();
                _tmpSb.Append("CLICK TARGET -> ");
                _tmpSb.Append(standoffDistInt);
                _tmpSb.Append(" nm BACK");
                return _tmpSb.ToString();
            }
            if (pickMode == RacetrackMapPickMode.FaceMapPoint)
            {
                amber = true;
                return "CLICK MAP POINT TO FACE (R-CLK/ESC CANCEL)";
            }

            amber = false;
            _tmpSb.Clear();
            if (isFollow)
            {
                switch (station)
                {
                    case RacetrackFleetStation.Ahead: _tmpSb.Append("CV AHEAD "); _tmpSb.Append(followDistInt); _tmpSb.Append("nm"); break;
                    case RacetrackFleetStation.Port: _tmpSb.Append("CV PORT "); _tmpSb.Append(followDistInt); _tmpSb.Append("nm"); break;
                    case RacetrackFleetStation.Starboard: _tmpSb.Append("CV STBD "); _tmpSb.Append(followDistInt); _tmpSb.Append("nm"); break;
                    default: _tmpSb.Append("CV OFFSET"); break;
                }
            }
            else if (isStandoff)
            {
                _tmpSb.Append("STANDOFF ");
                _tmpSb.Append(standoffDistInt);
                _tmpSb.Append(hasAimPoint ? "nm" : "nm · PICK");
            }
            else
            {
                _tmpSb.Append("MAP");
            }

            _tmpSb.Append(pattern == RacetrackPattern.CounterRotate ? " · COUNTER · " : " · TRAIL · ");

            if (orientMode == RacetrackOrientationMode.ManualAngle)
            {
                _tmpSb.Append(manualDegInt.ToString("000"));
                _tmpSb.Append('°');
            }
            else if (orientMode == RacetrackOrientationMode.AimPoint)
            {
                _tmpSb.Append("AIM PT");
            }
            else
            {
                _tmpSb.Append("AUTO");
            }

            return _tmpSb.ToString();
        }

        private void TriggerImmediateRefresh()
        {
            if (_aircraft != null)
                Refresh(_aircraft, force: true);
        }

        private void OnPlaceAimClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.BeginPlaceAndAimSelection(_aircraft);
            TriggerImmediateRefresh();
        }

        private void OnStartApplyClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.ApplyAndStartRacetrackNow(_aircraft);
            TriggerImmediateRefresh();
        }

        private void OnCancelClick()
        {
            if (_aircraft == null) return;
            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(_aircraft);
            bool pickingThis = cfg != null && EwRacetrackManager.AimPointGroupKey == cfg.GroupKey && EwRacetrackManager.IsAwaitingMapClick;
            if (pickingThis)
                EwRacetrackManager.CancelMapClickSelection();
            else
                EwRacetrackManager.CancelRacetrackNow(_aircraft, clearArmedFlag: true);
            TriggerImmediateRefresh();
        }

        private void OnAnchorMapClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.SetAnchorMode(_aircraft, RacetrackAnchorMode.FixedMapPoint);
            TriggerImmediateRefresh();
        }

        private void OnAnchorStandoffClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.SetAnchorMode(_aircraft, RacetrackAnchorMode.Standoff);
            TriggerImmediateRefresh();
        }

        private void OnAnchorFollowClick()
        {
            if (_aircraft == null) return;
            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(_aircraft);
            RacetrackFleetStation station = cfg != null ? cfg.FollowStation : RacetrackFleetStation.Ahead;
            int carrierId = cfg != null ? cfg.FollowCarrierId : 0;
            if (carrierId == 0)
            {
                ObjectBase best = EwRacetrackManager.FindBestFriendlyCarrierAnchor();
                if (best != null)
                    carrierId = best.UniqueID;
            }
            EwRacetrackManager.SetAnchorMode(_aircraft, RacetrackAnchorMode.FollowCarrier, carrierId, station);
            TriggerImmediateRefresh();
        }

        private void OnPickStandoffTargetClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.BeginStandoffFromPointSelection(_aircraft);
            TriggerImmediateRefresh();
        }

        private void OnStandoffRangeClick(int index)
        {
            if (_aircraft == null || (uint)index >= (uint)StandoffRangePresets.Length) return;
            EwRacetrackManager.SetStandoffRangeNm(_aircraft, StandoffRangePresets[index]);
            TriggerImmediateRefresh();
        }

        private void OnCarrierPrevClick() => CycleCarrier(-1);
        private void OnCarrierNextClick() => CycleCarrier(1);

        private void CycleCarrier(int delta)
        {
            if (_aircraft == null) return;
            RacetrackContextMenuPatch.CollectFriendlyCarrierAnchors(_carrierScratch, maxCount: 16);
            int count = _carrierScratch.Count;
            if (count == 0) return;

            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(_aircraft);
            if (cfg == null) return;

            int currentIdx = 0;
            for (int i = 0; i < count; i++)
            {
                if (_carrierScratch[i].UniqueID == cfg.FollowCarrierId)
                {
                    currentIdx = i;
                    break;
                }
            }

            int nextIdx = (currentIdx + delta) % count;
            if (nextIdx < 0)
                nextIdx += count;

            ObjectBase nextCarrier = _carrierScratch[nextIdx];
            EwRacetrackManager.SetAnchorMode(_aircraft, RacetrackAnchorMode.FollowCarrier, nextCarrier.UniqueID, cfg.FollowStation);
            TriggerImmediateRefresh();
        }

        private void OnFollowStationClick(RacetrackFleetStation station)
        {
            if (_aircraft == null) return;
            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(_aircraft);
            int carrierId = (cfg != null && cfg.FollowCarrierId != 0)
                ? cfg.FollowCarrierId
                : (EwRacetrackManager.FindBestFriendlyCarrierAnchor()?.UniqueID ?? 0);
            EwRacetrackManager.SetAnchorMode(_aircraft, RacetrackAnchorMode.FollowCarrier, carrierId, station);
            TriggerImmediateRefresh();
        }

        private void OnFollowDistClick(int index)
        {
            if (_aircraft == null || (uint)index >= (uint)FollowDistancePresets.Length) return;
            EwRacetrackManager.SetFollowDistanceNm(_aircraft, FollowDistancePresets[index]);
            TriggerImmediateRefresh();
        }

        private void OnSizeClick(RacetrackSizePreset preset)
        {
            if (_aircraft == null) return;
            EwRacetrackManager.SetSizePreset(_aircraft, preset);
            TriggerImmediateRefresh();
        }

        private void OnPatternClick(RacetrackPattern pattern)
        {
            if (_aircraft == null) return;
            EwRacetrackManager.SetPattern(_aircraft, pattern);
            TriggerImmediateRefresh();
        }

        private void OnRotateClick(float deltaDeg)
        {
            if (_aircraft == null) return;
            EwRacetrackManager.RotateAxisDegrees(_aircraft, deltaDeg);
            TriggerImmediateRefresh();
        }

        private void OnHdgAutoClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.SetOrientationAuto(_aircraft);
            TriggerImmediateRefresh();
        }

        private void OnFacePointClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.BeginFaceMapPointSelection(_aircraft);
            TriggerImmediateRefresh();
        }

        private void OnToggleStaggerAltClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.ToggleStaggerAltitude(_aircraft);
            TriggerImmediateRefresh();
        }

        private void OnToggleLastWpClick()
        {
            if (_aircraft == null) return;
            RacetrackGroupConfig cfg = EwRacetrackManager.GetOrCreateConfig(_aircraft);
            if (cfg == null) return;
            EwRacetrackManager.SetEnabledAtLastWaypoint(_aircraft, !cfg.EnabledAtLastWaypoint);
            TriggerImmediateRefresh();
        }

        private void OnToggleEcoClick()
        {
            if (_aircraft == null) return;
            EwRacetrackManager.ToggleEcoLoiter(_aircraft);
            TriggerImmediateRefresh();
        }

        private static Grid MakeEqualRow(float marginBottom, params Button[] buttons)
        {
            var grid = new Grid { Margin = new Thickness(0f, 0f, 0f, marginBottom) };
            for (int i = 0; i < buttons.Length; i++)
            {
                if (i > 0)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                Grid.SetColumn(buttons[i], i * 2);
                grid.Children.Add(buttons[i]);
            }
            return grid;
        }

        private static Grid MakeLabeledEqualRow(string label, float marginBottom, params Button[] buttons)
        {
            var outer = new Grid { Margin = new Thickness(0f, 0f, 0f, marginBottom) };
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36f, GridUnitType.Pixel) });
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            var tb = new TextBlock
            {
                Text = label,
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(tb, 0);
            outer.Children.Add(tb);

            Grid inner = MakeEqualRow(0f, buttons);
            Grid.SetColumn(inner, 2);
            outer.Children.Add(inner);
            return outer;
        }

        private static void ExtractButtonParts(Button btn, out TextBlock label, out Noesis.Path icon)
        {
            label = null;
            icon = null;
            if (btn?.Content is StackPanel stack)
            {
                for (int i = 0; i < stack.Children.Count; i++)
                {
                    if (label == null && stack.Children[i] is TextBlock tb)
                        label = tb;
                    else if (icon == null && stack.Children[i] is Noesis.Path p)
                        icon = p;
                }
            }
        }

        private static void AttachDynamicTooltip(FrameworkElement target, out TextBlock title, out TextBlock body)
        {
            title = new TextBlock
            {
                Foreground = EwTheme.SandActive,
                FontSize = 10.5f,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0f, 0f, 0f, 3f),
                TextWrapping = TextWrapping.Wrap
            };
            body = new TextBlock
            {
                Foreground = EwTheme.TextLight,
                FontSize = 10f,
                TextWrapping = TextWrapping.Wrap
            };

            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                MaxWidth = 260f
            };
            stack.Children.Add(title);
            stack.Children.Add(body);

            var border = new Border
            {
                Background = EwTheme.TipBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(8f, 6f, 8f, 6f),
                Child = stack
            };
            ToolTipService.SetToolTip(target, border);
            ToolTipService.SetShowDuration(target, int.MaxValue);
        }

        private static int NormalizeHeadingDeg(float deg)
        {
            int rounded = (int)Math.Round(deg) % 360;
            return rounded < 0 ? rounded + 360 : rounded;
        }

        private static void SetText(TextBlock tb, string text)
        {
            if (tb == null) return;
            string next = text ?? string.Empty;
            if (!string.Equals(tb.Text, next, StringComparison.Ordinal))
                tb.Text = next;
        }

        private static void SetVisibility(UIElement el, Visibility vis)
        {
            if (el != null && el.Visibility != vis)
                el.Visibility = vis;
        }

        private static bool IsAlive(UIElement el)
        {
            return el != null && !el.IsDisposed && BaseComponent.getCPtr(el).Handle != IntPtr.Zero;
        }
    }
}
