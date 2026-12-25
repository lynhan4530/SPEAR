#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using Noesis;
using SeaPower;
using SPEAR.Core;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Panel 1 of the right-edge drawer: zero-prose hardware control console
    /// and collapsible Gear Hub (fleet policy, group actions, Auto-EW crew,
    /// Shot Caller coordination, and quick-jump rosters).
    /// </summary>
    internal sealed class EwControlsView : IEwDrawerPanelView
    {
        private const double UnityToNmi = 1.0 / 27.559496;
        private const int MaxShotCallerChips = 8;
        private const int MaxTaskGroupChips = 16;
        private const int MaxAirRosterChips = 12;
        private const int MaxDatalinkPeerLines = 10;
        private const int MaxDatalinkUplinkLines = 6;

        private sealed class EmitterChipEntry
        {
            internal SensorSystem Sensor;
            internal bool IsJammer;
            internal Button Button;
            internal Border Dot;
            internal TextBlock Label;
            internal bool LastValid;
            internal bool LastOn;
        }

        private sealed class RosterChipSlot
        {
            internal Button Button;
            internal Border Dot;
            internal TextBlock NameText;
            internal TextBlock TagText;
            internal ObjectBase Target;
            internal TextBlock TipTitle;
            internal TextBlock TipBody;
            internal int LastUnitId;
            internal int LastStateKey;
        }

        private sealed class ShotCallerChipSlot
        {
            internal Border Root;
            internal TextBlock Text;
            internal string LastText;
            internal int LastTone;
        }

        private readonly ScrollViewer _scrollViewer;
        private readonly StackPanel _mainStack;
        private readonly Border _placeholderCard;
        private readonly StackPanel _consoleStack;

        // Header extra tool (Gear toggle button)
        private readonly Button _gearBtn;
        private readonly TextBlock _gearBtnLabel;
        private readonly Noesis.Path _gearBtnIcon;
        private bool _gearOpen;

        // Gear hub popover
        private readonly Border _gearPopover;
        private readonly Border _policyPill;
        private readonly TextBlock _policyPillText;
        private readonly Button _fleetStealthBtn;
        private readonly Button _fleetBalBtn;
        private readonly Button _fleetBurnBtn;
        private readonly Button _fleetWideBtn;
        private readonly Button _fleetSpotBtn;
        private readonly Button _resetFleetBtn;

        private readonly FrameworkElement _groupActionsRow;
        private readonly Button _grpEmconBtn;
        private readonly Button _grpStealthBtn;
        private readonly Button _grpBalBtn;
        private readonly Button _grpBurnBtn;

        private readonly FrameworkElement _crewSection;
        private readonly Button _crewToggleBtn;
        private readonly TextBlock _crewToggleLabel;
        private readonly Button _crewApplyGrpBtn;
        private readonly Button _crewUnlockBtn;
        private readonly TextBlock _crewTipTitle;
        private readonly TextBlock _crewTipBody;

        private readonly FrameworkElement _shotCallerSection;
        private readonly Button _scCoordBtn;
        private readonly TextBlock _scCoordLabel;
        private readonly Button _scRetUnitBtn;
        private readonly Button _scRetGrpBtn;
        private readonly Border _scEmiBadge;
        private readonly TextBlock _scEmiBadgeText;
        private readonly WrapPanel _scChipsWrap;
        private readonly ShotCallerChipSlot[] _scChipPool = new ShotCallerChipSlot[MaxShotCallerChips];

        private readonly FrameworkElement _rosterSection;
        private readonly TextBlock _tgRosterLabel;
        private readonly WrapPanel _tgRosterWrap;
        private readonly RosterChipSlot[] _tgChipPool = new RosterChipSlot[MaxTaskGroupChips];
        private readonly TextBlock _airRosterLabel;
        private readonly WrapPanel _airRosterWrap;
        private readonly RosterChipSlot[] _airChipPool = new RosterChipSlot[MaxAirRosterChips];

        // DCM yield banner
        private readonly Border _dcmBanner;
        private readonly TextBlock _dcmFlagsText;
        private readonly TextBlock _dcmTipBody;

        // Jammers / Offensive EA card
        private readonly Border _jamCard;
        private readonly Border _jamStatusPill;
        private readonly TextBlock _jamStatusPillText;
        private readonly FrameworkElement _offJamSection;
        private readonly Grid _thermalBarGrid;
        private readonly Border _thermalBarFill;
        private readonly Border _thermalBarLoss;
        private readonly TextBlock _thermalPctText;
        private readonly Button _jamWideBtn;
        private readonly Button _jamSpotBtn;
        private readonly Button _surgeBtn;
        private readonly TextBlock _surgeBtnLabel;
        private readonly Noesis.Path _surgeBtnIcon;
        private readonly TextBlock _surgeTipTitle;
        private readonly TextBlock _surgeTipBody;
        private readonly TextBlock _thermalTipTitle;
        private readonly TextBlock _thermalTipBody;

        private readonly FrameworkElement _focusBandRow;
        private readonly Button _focusAutoBtn;
        private readonly Button _focusAirBtn;
        private readonly Button _focusFcBtn;
        private readonly Button _focusSeekBtn;

        private readonly Grid _bandAirBar;
        private readonly Border _bandAirFill;
        private readonly Border _bandAirLoss;
        private readonly TextBlock _bandAirText;
        private readonly Grid _bandFcBar;
        private readonly Border _bandFcFill;
        private readonly Border _bandFcLoss;
        private readonly TextBlock _bandFcText;
        private readonly Grid _bandSeekBar;
        private readonly Border _bandSeekFill;
        private readonly Border _bandSeekLoss;
        private readonly TextBlock _bandSeekText;

        private readonly FrameworkElement _podStratRow;
        private readonly Button _stratSplitBtn;
        private readonly Button _stratCorrBtn;
        private readonly Button _stratEcoBtn;
        private readonly Border _podCountPill;
        private readonly TextBlock _podCountPillText;
        private readonly Border _podSplitPill;
        private readonly TextBlock _podSplitPillText;
        private readonly Border _beamPill;
        private readonly TextBlock _beamPillText;

        private readonly FrameworkElement _eaModeRow;
        private readonly Button _eaRdrBtn;
        private readonly Button _eaC2Btn;
        private readonly Button _eaMixBtn;
        private readonly Border _eaDisruptPill;
        private readonly TextBlock _eaDisruptPillText;

        private readonly WrapPanel _jamTelemetryStrip;
        private readonly Border _escortPill;
        private readonly TextBlock _escortPillText;
        private readonly Border _ratPill;
        private readonly TextBlock _ratPillText;
        private readonly Border _busPill;
        private readonly TextBlock _busPillText;
        private readonly Border _bankPill;
        private readonly TextBlock _bankPillText;
        private readonly Border _threatBandsPill;
        private readonly TextBlock _threatBandsPillText;
        private readonly TextBlock _airTelemTipBody;

        private readonly FrameworkElement _decmSection;
        private readonly Border _decmStatePill;
        private readonly TextBlock _decmStatePillText;
        private readonly Border _decmSalvoPill;
        private readonly TextBlock _decmSalvoPillText;
        private readonly Border _decmChancePill;
        private readonly TextBlock _decmChancePillText;
        private readonly TextBlock _decmTipTitle;
        private readonly TextBlock _decmTipBody;

        // Radar & EMCON card
        private readonly Border _radarCard;
        private readonly Border _jamLossPill;
        private readonly TextBlock _jamLossPillText;
        private readonly TextBlock _jamLossTipBody;
        private readonly Border _dlPill;
        private readonly TextBlock _dlPillText;
        private readonly TextBlock _dlTipTitle;
        private readonly TextBlock _dlTipBody;

        private readonly Border _c2VictimBanner;
        private readonly TextBlock _c2VictimText;
        private readonly TextBlock _c2VictimTipBody;

        private readonly Grid _corrBar;
        private readonly Border _corrFill;
        private readonly Border _corrLoss;
        private readonly TextBlock _corrText;
        private readonly Grid _flankBar;
        private readonly Border _flankFill;
        private readonly Border _flankLoss;
        private readonly TextBlock _flankText;
        private readonly Grid _esmBar;
        private readonly Border _esmFill;
        private readonly Border _esmLoss;
        private readonly TextBlock _esmText;
        private readonly Border _busCapPill;
        private readonly TextBlock _busCapPillText;

        private readonly Button _btnEmcon;
        private readonly Button _btnAir;
        private readonly TextBlock _btnAirLabel;
        private readonly Button _btnSurf;
        private readonly TextBlock _btnSurfLabel;
        private readonly Button _btnRelay;
        private readonly TextBlock _btnRelayLabel;
        private readonly TextBlock _relayTipTitle;
        private readonly TextBlock _relayTipBody;

        private readonly Button _btnLpi;
        private readonly Button _btnBal;
        private readonly Button _btnBurn;
        private readonly Border _crewStatusPill;
        private readonly TextBlock _crewStatusPillText;

        private readonly Border _emittersDivider;
        private readonly WrapPanel _emittersWrap;
        private readonly List<EmitterChipEntry> _emitterEntries = new List<EmitterChipEntry>(16);
        private readonly HashSet<SensorSystem> _seenSensors = new HashSet<SensorSystem>();

        // Defense & Passive ESM card
        private readonly Border _defenseCard;
        private readonly FrameworkElement _counterArmRow;
        private readonly Button _carmGrpBtn;
        private readonly Button _carmOffBtn;
        private readonly Button _carmShutoffBtn;
        private readonly Button _carmBlinkBtn;
        private readonly Border _carmPhasePill;
        private readonly TextBlock _carmPhasePillText;
        private readonly TextBlock _carmTipBody;

        private readonly FrameworkElement _esmRow;
        private readonly Button _esmThreatBtn;
        private readonly TextBlock _esmThreatLabel;
        private readonly TextBlock _esmThreatTipBody;
        private readonly Button _lookThroughBtn;
        private readonly TextBlock _lookThroughLabel;

        // Tactical Map Overlay card
        private readonly Border _mapCard;
        private readonly Button _mapMasterBtn;
        private readonly TextBlock _mapMasterLabel;
        private readonly Button _mapScopeBtn;
        private readonly TextBlock _mapScopeLabel;
        private readonly Button _layerRdrBtn;
        private readonly Button _layerEsmBtn;
        private readonly Button _layerJamBtn;
        private readonly Button _layerEscBtn;
        private readonly Button _layerFixBtn;

        // Cached unit hardware snapshot
        private ObjectBase _unit;
        private int _unitId = int.MinValue;
        private bool _isFriendlyActive;
        private bool _hasRadars;
        private bool _hasAirRadars;
        private bool _hasSurfRadars;
        private bool _hasRelay;
        private int _relayMaxLinks;
        private bool _hasDatalink;
        private bool _anySteerable;
        private bool _hasOffensiveEcm;
        private bool _hasOffensiveOrUniEcm;
        private bool _hasDefensiveEcm;
        private bool _isAirborneHost;
        private SensorSystemRadar _primarySearchRadar;
        private RadarEwProfile _primaryProfile;
        private SensorSystemECM _primaryNoiseJammer;
        private EcmEwProfile _primaryEcmProfile;
        private int _primaryEcmTotalBands;
        private SensorSystemECM _primaryDefensiveEcm;
        private int _crewRevision = -1;
        private int _lastRelayLinks = int.MinValue;
        private string _lastJamLossTip;
        private string _lastDlTipTitle;
        private string _lastDlTipBody;
        private string _lastDcmTip;
        private string _lastAirTelemTip;
        private string _lastCrewTip;
        private string _lastEsmTip;
        private string _lastCarmTip;

        // Reusable zero-GC scratch buffers
        private readonly List<LivePeerLinkRecord> _dlPeerScratch = new List<LivePeerLinkRecord>(24);
        private readonly List<LiveUplinkSummary> _dlUplinkScratch = new List<LiveUplinkSummary>(12);
        private readonly StringBuilder _dlTipSb = new StringBuilder(512);
        private readonly StringBuilder _tmpSb = new StringBuilder(160);
        private readonly List<(EwPassiveIntercepts.Contact Contact, bool Live)> _interceptScratch =
            new List<(EwPassiveIntercepts.Contact, bool)>(32);
        private readonly List<RadarWarningSnapshot> _radarWarnScratch = new List<RadarWarningSnapshot>(16);
        private readonly List<TracklessWarningSnapshot> _tracklessScratch = new List<TracklessWarningSnapshot>(16);
        private readonly List<ShotCallerMemberView> _scScratch = new List<ShotCallerMemberView>(MaxShotCallerChips);
        private readonly List<ObjectBase> _tgRosterScratch = new List<ObjectBase>(MaxTaskGroupChips);
        private readonly List<ObjectBase> _airRosterScratch = new List<ObjectBase>(MaxAirRosterChips);

        private static readonly Comparison<LivePeerLinkRecord> PeerLinkSortComparison = ComparePeerLinks;

        public FrameworkElement Root => _scrollViewer;
        public UIElement HeaderExtraTools => _gearBtn;

        internal EwControlsView()
        {
            EwTheme.EnsureInitialized();

            // Header Gear toggle button
            _gearBtn = EwUiPrimitives.MakeButton(
                string.Empty,
                EwIconKind.Gear,
                OnToggleGearClick,
                "EW Hub & Policy",
                "Toggle Fleet Default Policy, Group Quick Actions, Auto-EW Crew, Shot Caller, and Quick-Jump Roster.",
                minWidth: 24f);
            _gearBtn.Padding = new Thickness(5f, 3f, 5f, 3f);
            ExtractButtonParts(_gearBtn, out _gearBtnLabel, out _gearBtnIcon);

            _mainStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(7f, 6f, 7f, 8f)
            };

            // Placeholder shown when null/destroyed/enemy
            _placeholderCard = new Border
            {
                Background = EwTheme.CardBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(12f, 18f, 12f, 18f),
                Margin = new Thickness(0f, 4f, 0f, 0f),
                Child = new TextBlock
                {
                    Text = "Select a friendly unit",
                    Foreground = EwTheme.TextMuted,
                    FontSize = 11f,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                }
            };
            _mainStack.Children.Add(_placeholderCard);

            _consoleStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Visibility = Visibility.Collapsed
            };
            _mainStack.Children.Add(_consoleStack);

            // 1. Gear Popover Hub (inline collapsible at top of console)
            _gearPopover = BuildGearPopover(
                out _policyPill, out _policyPillText,
                out _fleetStealthBtn, out _fleetBalBtn, out _fleetBurnBtn,
                out _fleetWideBtn, out _fleetSpotBtn, out _resetFleetBtn,
                out _groupActionsRow, out _grpEmconBtn, out _grpStealthBtn, out _grpBalBtn, out _grpBurnBtn,
                out _crewSection, out _crewToggleBtn, out _crewToggleLabel, out _crewApplyGrpBtn, out _crewUnlockBtn,
                out _crewTipTitle, out _crewTipBody,
                out _shotCallerSection, out _scCoordBtn, out _scCoordLabel, out _scRetUnitBtn, out _scRetGrpBtn,
                out _scEmiBadge, out _scEmiBadgeText, out _scChipsWrap,
                out _rosterSection, out _tgRosterLabel, out _tgRosterWrap, out _airRosterLabel, out _airRosterWrap);
            _gearPopover.Visibility = Visibility.Collapsed;
            _consoleStack.Children.Add(_gearPopover);

            // 2. DCM Yield Banner
            _dcmBanner = BuildDcmBanner(out _dcmFlagsText, out _dcmTipBody);
            _dcmBanner.Visibility = Visibility.Collapsed;
            _consoleStack.Children.Add(_dcmBanner);

            // 3. Jammers / Offensive EA Card
            _jamCard = BuildJammerCard(
                out _jamStatusPill, out _jamStatusPillText,
                out _offJamSection,
                out _thermalBarGrid, out _thermalBarFill, out _thermalBarLoss, out _thermalPctText,
                out _jamWideBtn, out _jamSpotBtn,
                out _surgeBtn, out _surgeBtnLabel, out _surgeBtnIcon,
                out _surgeTipTitle, out _surgeTipBody,
                out _thermalTipTitle, out _thermalTipBody,
                out _focusBandRow, out _focusAutoBtn, out _focusAirBtn, out _focusFcBtn, out _focusSeekBtn,
                out _bandAirBar, out _bandAirFill, out _bandAirLoss, out _bandAirText,
                out _bandFcBar, out _bandFcFill, out _bandFcLoss, out _bandFcText,
                out _bandSeekBar, out _bandSeekFill, out _bandSeekLoss, out _bandSeekText,
                out _podStratRow, out _stratSplitBtn, out _stratCorrBtn, out _stratEcoBtn,
                out _podCountPill, out _podCountPillText,
                out _podSplitPill, out _podSplitPillText,
                out _beamPill, out _beamPillText,
                out _eaModeRow, out _eaRdrBtn, out _eaC2Btn, out _eaMixBtn,
                out _eaDisruptPill, out _eaDisruptPillText,
                out _jamTelemetryStrip,
                out _escortPill, out _escortPillText,
                out _ratPill, out _ratPillText,
                out _busPill, out _busPillText,
                out _bankPill, out _bankPillText,
                out _threatBandsPill, out _threatBandsPillText,
                out _airTelemTipBody,
                out _decmSection, out _decmStatePill, out _decmStatePillText,
                out _decmSalvoPill, out _decmSalvoPillText,
                out _decmChancePill, out _decmChancePillText,
                out _decmTipTitle, out _decmTipBody);
            _consoleStack.Children.Add(_jamCard);

            // 4. Radar & EMCON Card
            _radarCard = BuildRadarCard(
                out _jamLossPill, out _jamLossPillText, out _jamLossTipBody,
                out _dlPill, out _dlPillText, out _dlTipTitle, out _dlTipBody,
                out _c2VictimBanner, out _c2VictimText, out _c2VictimTipBody,
                out _corrBar, out _corrFill, out _corrLoss, out _corrText,
                out _flankBar, out _flankFill, out _flankLoss, out _flankText,
                out _esmBar, out _esmFill, out _esmLoss, out _esmText,
                out _busCapPill, out _busCapPillText,
                out _btnEmcon, out _btnAir, out _btnAirLabel, out _btnSurf, out _btnSurfLabel,
                out _btnRelay, out _btnRelayLabel, out _relayTipTitle, out _relayTipBody,
                out _btnLpi, out _btnBal, out _btnBurn,
                out _crewStatusPill, out _crewStatusPillText,
                out _emittersDivider, out _emittersWrap);
            _consoleStack.Children.Add(_radarCard);

            // 5. Defense & Passive ESM Card
            _defenseCard = BuildDefenseCard(
                out _counterArmRow, out _carmGrpBtn, out _carmOffBtn, out _carmShutoffBtn, out _carmBlinkBtn,
                out _carmPhasePill, out _carmPhasePillText, out _carmTipBody,
                out _esmRow, out _esmThreatBtn, out _esmThreatLabel, out _esmThreatTipBody,
                out _lookThroughBtn, out _lookThroughLabel);
            _consoleStack.Children.Add(_defenseCard);

            // 6. Tactical Map Overlay Card
            _mapCard = BuildMapOverlayCard(
                out _mapMasterBtn, out _mapMasterLabel,
                out _mapScopeBtn, out _mapScopeLabel,
                out _layerRdrBtn, out _layerEsmBtn, out _layerJamBtn, out _layerEscBtn, out _layerFixBtn);
            _consoleStack.Children.Add(_mapCard);

            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = null,
                Content = _mainStack
            };
            _scrollViewer.PreviewMouseWheel += OnScrollPreviewMouseWheel;

            SyncGearButtonVisual();
        }

        public void Refresh(ObjectBase unit, bool force)
        {
            if (NoesisTeardown.InProgress || _scrollViewer == null || _scrollViewer.IsDisposed)
                return;

            bool friendlyActive = unit != null && !unit.IsDestroyed && unit.IsPlayerObject;
            int nextId = friendlyActive ? unit.UniqueID : 0;
            bool unitChanged = force || nextId != _unitId || !ReferenceEquals(unit, _unit) || friendlyActive != _isFriendlyActive;

            _unit = friendlyActive ? unit : null;
            _unitId = nextId;
            _isFriendlyActive = friendlyActive;

            if (!friendlyActive)
            {
                _gearOpen = false;
                SetVisibility(_gearBtn, Visibility.Collapsed);
                SetVisibility(_gearPopover, Visibility.Collapsed);
                SyncGearButtonVisual();
                SetVisibility(_placeholderCard, Visibility.Visible);
                SetVisibility(_consoleStack, Visibility.Collapsed);
                return;
            }

            SetVisibility(_gearBtn, Visibility.Visible);
            SetVisibility(_placeholderCard, Visibility.Collapsed);
            SetVisibility(_consoleStack, Visibility.Visible);

            if (unitChanged)
            {
                AnalyzeHardware(_unit);
                RebuildEmitterChips();
                _lastRelayLinks = int.MinValue;
                _lastJamLossTip = null;
                _lastDlTipTitle = null;
                _lastDlTipBody = null;
                _lastDcmTip = null;
                _lastAirTelemTip = null;
                _lastCrewTip = null;
                _lastEsmTip = null;
                _lastCarmTip = null;
            }

            if (_crewRevision != EwAutoCrewManager.PlayerRevision)
                _crewRevision = EwAutoCrewManager.PlayerRevision;

            RefreshGearHub();
            RefreshDcmBanner();
            RefreshJammerCard();
            RefreshRadarCard();
            RefreshDefenseCard();
            RefreshMapOverlayCard();
        }

        public void OnHiddenOrDetached()
        {
            _gearOpen = false;
            if (!NoesisTeardown.InProgress)
            {
                SetVisibility(_gearPopover, Visibility.Collapsed);
                SyncGearButtonVisual();
            }
            _unit = null;
            _unitId = int.MinValue;
            _isFriendlyActive = false;
        }

        public void DisposeView()
        {
            OnHiddenOrDetached();
            _emitterEntries.Clear();
            _seenSensors.Clear();
            _dlPeerScratch.Clear();
            _dlUplinkScratch.Clear();
            _interceptScratch.Clear();
            _radarWarnScratch.Clear();
            _tracklessScratch.Clear();
            _scScratch.Clear();
            _tgRosterScratch.Clear();
            _airRosterScratch.Clear();
        }

        private void OnScrollPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_scrollViewer == null || _scrollViewer.IsDisposed)
                return;
            _scrollViewer.ScrollToVerticalOffset(_scrollViewer.VerticalOffset - (e.Delta * 0.35f));
            e.Handled = true;
        }

        private void OnToggleGearClick()
        {
            _gearOpen = !_gearOpen;
            SetVisibility(_gearPopover, _gearOpen ? Visibility.Visible : Visibility.Collapsed);
            SyncGearButtonVisual();
            if (_gearOpen && _isFriendlyActive && _unit != null)
                RefreshGearHub();
        }

        private void SyncGearButtonVisual()
        {
            EwUiPrimitives.SetButtonState(
                _gearBtn,
                _gearOpen ? EwButtonTone.SandActive : EwButtonTone.Inactive,
                _gearBtnLabel,
                _gearBtnIcon);
        }

        private void TriggerImmediateRefresh()
        {
            if (_isFriendlyActive && _unit != null && !_unit.IsDestroyed)
                Refresh(_unit, force: false);
        }

        private void AnalyzeHardware(ObjectBase unit)
        {
            _primarySearchRadar = null;
            _primaryProfile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, 0f);
            _anySteerable = false;
            _primaryNoiseJammer = null;
            _primaryEcmProfile = default;
            _primaryEcmTotalBands = 1;
            _primaryDefensiveEcm = null;
            _hasRadars = false;
            _hasAirRadars = false;
            _hasSurfRadars = false;
            _hasOffensiveEcm = false;
            _hasOffensiveOrUniEcm = false;
            _hasDefensiveEcm = false;
            _isAirborneHost = unit is Aircraft || unit is Helicopter;

            EwRelayTier relayTier = EwDatalinkRelayManager.GetUnitRelayTier(unit);
            _relayMaxLinks = DatalinkRelayMath.GetMaxConcurrentLinks(relayTier);
            _hasRelay = _relayMaxLinks > 0;
            _hasDatalink = _hasRelay || EwDatalinkManager.CanEvaluatePeerStatus(unit);

            if (unit?._obp == null)
                return;

            _hasAirRadars = (unit._obp._airSearchRadars?.Count ?? 0) > 0;
            _hasSurfRadars = (unit._obp._surfaceSearchRadars?.Count ?? 0) > 0;

            float bestRange = -1f;
            List<SensorSystemRadar> search = unit._obp._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r == null || r._radar?._rp == null)
                        continue;
                    _hasRadars = true;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: false);
                    RadarEwProfile prof = meta != null
                        ? meta.Profile
                        : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, EwDbCompat.JamResistanceDbToLegacy(r._radar._rp._jamResistanceDb));
                    if (prof.CanElectronicSteer)
                        _anySteerable = true;
                    if (r._radar._rp._maxRange > bestRange)
                    {
                        bestRange = r._radar._rp._maxRange;
                        _primarySearchRadar = r;
                        _primaryProfile = prof;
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
                    _hasRadars = true;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: true);
                    RadarEwProfile prof = meta != null
                        ? meta.Profile
                        : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, EwDbCompat.JamResistanceDbToLegacy(r._radar._rp._jamResistanceDb));
                    if (prof.CanElectronicSteer)
                        _anySteerable = true;
                    if (_primarySearchRadar == null)
                    {
                        _primarySearchRadar = r;
                        _primaryProfile = prof;
                    }
                }
            }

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
                            _primaryNoiseJammer = e;
                            if (isOff)
                                foundOff = true;
                        }
                    }

                    bool isDedicatedDecm = ep._type == ECMParameters.ECMType.Defensive;
                    bool isUniversalDecm = ep._type == ECMParameters.ECMType.Universal && ep._jamChance > 0f;
                    if (isDedicatedDecm || isUniversalDecm)
                    {
                        if (_primaryDefensiveEcm == null || (isDedicatedDecm && !foundDedicatedDecm))
                        {
                            _primaryDefensiveEcm = e;
                            if (isDedicatedDecm)
                                foundDedicatedDecm = true;
                        }
                    }
                }
            }

            _hasOffensiveEcm = _primaryNoiseJammer?._ecm?._ep != null;
            _hasDefensiveEcm = _primaryDefensiveEcm?._ecm?._ep != null;

            if (_hasOffensiveEcm)
            {
                ECMParameters ep = _primaryNoiseJammer._ecm._ep;
                _hasOffensiveOrUniEcm = ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal;
                CachedEcmMeta meta = EwUnitStateManager.GetOrCreateEcmMeta(ep);
                _primaryEcmProfile = meta != null ? meta.Profile : EcmEwProfile.FromArchitecture(EcmArchitecture.Barrage, simultaneousBands: 1);
                _primaryEcmTotalBands = ep._frequencies != null && ep._frequencies.Count > 0 ? ep._frequencies.Count : 1;

                EscortAndSurgeMath.GetSurgeThermalProfile(_primaryEcmProfile.Architecture, out float sDur, out float cDur, out float oThrottle);
                string nextSurgeTitle = $"Surge Overdrive (~{sDur:0}s)";
                _surgeTipTitle.Text = nextSurgeTitle;
                _surgeTipBody.Text = $"+85% jam power & +20% missile deception until 100% heat (~{sDur:0}s), then cools at {oThrottle * 100f:0}% throttle (~{cDur:0}s) to 35%.\nCost: +36% enemy ESM range. Requires active jamming.";
                _thermalTipTitle.Text = $"Thermal Load (~{sDur:0}s)";
                _thermalTipBody.Text = $"Transmitter heat builds 0%→100% during Surge. Auto-throttles to {oThrottle * 100f:0}% cooling at 100% until heat drops below 35%.";
            }

            if (_hasDefensiveEcm)
            {
                ECMParameters dep = _primaryDefensiveEcm._ecm._ep;
                string name = _primaryDefensiveEcm.DisplayName.Value ?? dep._systemName ?? "DECM";
                int bands = dep._frequencies != null ? dep._frequencies.Count : 0;
                _decmTipTitle.Text = name;
                _decmTipBody.Text = $"Deception chance {dep._jamChance * 100f:0}% across {bands} RF band(s). Auto-wakes on inbound RF missiles outside EMCON (synergizes with chaff) and returns to standby when clear.";
                EwUiPrimitives.SetPill(_decmChancePill, _decmChancePillText, $"{dep._jamChance * 100f:0}%", EwPillTone.Purple);
            }
        }

        // =====================================================================
        // SECTION 1: GEAR HUB POPOVER
        // =====================================================================

        private Border BuildGearPopover(
            out Border policyPill, out TextBlock policyPillText,
            out Button fleetStealthBtn, out Button fleetBalBtn, out Button fleetBurnBtn,
            out Button fleetWideBtn, out Button fleetSpotBtn, out Button resetFleetBtn,
            out FrameworkElement groupActionsRow, out Button grpEmconBtn, out Button grpStealthBtn, out Button grpBalBtn, out Button grpBurnBtn,
            out FrameworkElement crewSection, out Button crewToggleBtn, out TextBlock crewToggleLabel, out Button crewApplyGrpBtn, out Button crewUnlockBtn,
            out TextBlock crewTipTitle, out TextBlock crewTipBody,
            out FrameworkElement shotCallerSection, out Button scCoordBtn, out TextBlock scCoordLabel, out Button scRetUnitBtn, out Button scRetGrpBtn,
            out Border scEmiBadge, out TextBlock scEmiBadgeText, out WrapPanel scChipsWrap,
            out FrameworkElement rosterSection, out TextBlock tgRosterLabel, out WrapPanel tgRosterWrap, out TextBlock airRosterLabel, out WrapPanel airRosterWrap)
        {
            Border card = EwUiPrimitives.MakeCard("HUB · FLEET & GROUP", EwIconKind.Gear, out StackPanel hdrRight, out StackPanel body);
            card.BorderBrush = EwTheme.SandBorder;

            policyPill = EwUiPrimitives.MakePill("FLT", EwPillTone.Neutral);
            policyPillText = (TextBlock)policyPill.Child;
            EwUiPrimitives.AttachTooltip(policyPill, "Unit Policy Source", "FLT = Fleet Default Policy, OVR = Custom Unit Override, CREW = Auto-EW Crew managed.");
            hdrRight.Children.Add(policyPill);

            // Row 1: Fleet Default Policy
            body.Children.Add(MakeMicroLabel("FLEET DEFAULT"));
            var fleetRow1 = MakeEvenRow(3f,
                fleetStealthBtn = EwUiPrimitives.MakeButton("Stealth", null, () => { EwUnitStateManager.SetMacroRadarMode(RadarEnergyMode.Lpi); TriggerImmediateRefresh(); },
                    "Fleet Default: Stealth", "Sets Stealth (LPI) mode for all units following Fleet Default Policy."),
                fleetBalBtn = EwUiPrimitives.MakeButton("Bal", null, () => { EwUnitStateManager.SetMacroRadarMode(RadarEnergyMode.Balanced); TriggerImmediateRefresh(); },
                    "Fleet Default: Balanced", "Sets Balanced 360° search mode for all units following Fleet Default Policy."),
                fleetBurnBtn = EwUiPrimitives.MakeButton("Burn", null, () => { EwUnitStateManager.SetMacroRadarMode(RadarEnergyMode.BurnThrough); TriggerImmediateRefresh(); },
                    "Fleet Default: Burn-Through", "Sets Burn-Through mode for all steerable radars following Fleet Default Policy."));
            fleetRow1.Margin = new Thickness(0f, 2f, 0f, 3f);
            body.Children.Add(fleetRow1);

            var fleetRow2 = MakeEvenRow(3f,
                fleetWideBtn = EwUiPrimitives.MakeButton("Wide", null, () => { EwUnitStateManager.SetMacroJammerMode(JammerEnergyMode.Wide); TriggerImmediateRefresh(); },
                    "Fleet Default: Wide", "Wide barrage jamming across all bands for units following Fleet Default Policy."),
                fleetSpotBtn = EwUiPrimitives.MakeButton("Spot", null, () => { EwUnitStateManager.SetMacroJammerMode(JammerEnergyMode.Spot); TriggerImmediateRefresh(); },
                    "Fleet Default: Spot", "Concentrated spot jamming for units following Fleet Default Policy."),
                resetFleetBtn = EwUiPrimitives.MakeButton("Reset", null, () =>
                {
                    if (_unit == null) return;
                    EwAutoCrewManager.ResetPolicy(_unit);
                    EwUnitStateManager.ClearAllUnitOverrides(_unit);
                    TriggerImmediateRefresh();
                },
                    "Reset to Fleet Policy", "Clears custom unit overrides and Auto-EW manual locks. Crew resumes at its next review if enabled."));
            fleetRow2.Margin = new Thickness(0f, 0f, 0f, 5f);
            body.Children.Add(fleetRow2);

            // Row 2: Group Quick Actions
            var grpStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            grpStack.Children.Add(MakeDivider());
            grpStack.Children.Add(MakeMicroLabel("GROUP QUICK ACTIONS"));
            var grpGrid = MakeEvenRow(3f,
                grpEmconBtn = EwUiPrimitives.MakeButton("Grp EMCON", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationEmcon(_unit, true); TriggerImmediateRefresh(); } },
                    "Group EMCON", "Turns all radars and jammers OFF across every ship in this Task Group."),
                grpStealthBtn = EwUiPrimitives.MakeButton("Grp Stealth", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.Lpi, wakeFromEmcon: true); TriggerImmediateRefresh(); } },
                    "Group Stealth", "Wakes all ships in this Task Group and sets phased-array radars to Stealth (LPI)."),
                grpBalBtn = EwUiPrimitives.MakeButton("Grp Bal", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.Balanced, wakeFromEmcon: true); TriggerImmediateRefresh(); } },
                    "Group Balanced", "Wakes all ships in this Task Group to Balanced 360° search."),
                grpBurnBtn = EwUiPrimitives.MakeButton("Grp Burn", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.BurnThrough, wakeFromEmcon: true); TriggerImmediateRefresh(); } },
                    "Group Burn-Through", "Wakes all ships in this Task Group and sets phased-array radars to Burn-Through."));
            grpGrid.Margin = new Thickness(0f, 2f, 0f, 0f);
            grpStack.Children.Add(grpGrid);
            groupActionsRow = grpStack;
            body.Children.Add(grpStack);

            // Row 3: Auto-EW Crew
            var crewStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            crewStack.Children.Add(MakeDivider());
            crewStack.Children.Add(MakeMicroLabel("AUTO-EW CREW"));
            var crewGrid = MakeEvenRow(3f,
                crewToggleBtn = EwUiPrimitives.MakeButton("AUTO: OFF", null, () =>
                {
                    if (_unit != null && EwAutoCrewManager.TryGetUnitView(_unit, out var view))
                    {
                        EwAutoCrewManager.SetUnitEnabled(_unit, !view.Enabled);
                        TriggerImmediateRefresh();
                    }
                }, null, null),
                crewApplyGrpBtn = EwUiPrimitives.MakeButton("Apply Grp", null, () =>
                {
                    if (_unit != null && EwAutoCrewManager.TryGetUnitView(_unit, out var view))
                    {
                        EwAutoCrewManager.SetGroupEnabled(_unit, view.Enabled);
                        TriggerImmediateRefresh();
                    }
                },
                    "Apply Auto-EW to Group", "Copies this unit's Auto-EW ON/OFF setting to all eligible friendly units in this formation."),
                crewUnlockBtn = EwUiPrimitives.MakeButton("Unlock", null, () =>
                {
                    if (_unit != null)
                    {
                        EwAutoCrewManager.ClearManualLocks(_unit);
                        TriggerImmediateRefresh();
                    }
                },
                    "Release Manual Locks", "Clears manual knob locks so Auto-EW Crew resumes managing all controls at its next review."));
            ExtractButtonParts(crewToggleBtn, out crewToggleLabel, out _);
            AttachDynamicTooltip(crewToggleBtn, out crewTipTitle, out crewTipBody);
            crewGrid.Margin = new Thickness(0f, 2f, 0f, 0f);
            crewStack.Children.Add(crewGrid);
            crewSection = crewStack;
            body.Children.Add(crewStack);

            // Row 4: Cooperative Shot Caller
            var scStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            scStack.Children.Add(MakeDivider());
            var scHdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            scHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            scHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            scHdr.Children.Add(MakeMicroLabel("SHOT CALLER"));
            scEmiBadge = EwUiPrimitives.MakePill("EMI", EwPillTone.Warn);
            scEmiBadgeText = (TextBlock)scEmiBadge.Child;
            scEmiBadge.Visibility = Visibility.Collapsed;
            EwUiPrimitives.AttachTooltip(scEmiBadge, "Tight-Formation Backlobe EMI", "Formation members are radiating inside each other's backlobe cone. Increase spacing or adjust jamming geometry.");
            Grid.SetColumn(scEmiBadge, 1);
            scHdr.Children.Add(scEmiBadge);
            scStack.Children.Add(scHdr);

            var scBtnRow = MakeEvenRow(3f,
                scCoordBtn = EwUiPrimitives.MakeButton("COORD: ON", null, () =>
                {
                    if (_unit == null) return;
                    ShotCallerGroupState g = EwShotCallerManager.GetOrCreateGroupState(_unit);
                    if (g != null)
                    {
                        EwShotCallerManager.SetGroupCoordinationEnabled(_unit, !g.CoordinationEnabled);
                        TriggerImmediateRefresh();
                    }
                },
                    "Cooperative Shot Caller", "Automatically splits radar bands across EW wingmen/consorts and warns against tight-formation backlobe EMI."),
                scRetUnitBtn = EwUiPrimitives.MakeButton("Unit Auto", null, () =>
                {
                    if (_unit != null) { EwShotCallerManager.ReturnUnitToShotCaller(_unit); TriggerImmediateRefresh(); }
                },
                    "Return Unit to Auto", "Clears MANUAL override on this unit so Shot Caller resumes automatic assignment."),
                scRetGrpBtn = EwUiPrimitives.MakeButton("Grp Auto", null, () =>
                {
                    if (_unit != null) { EwShotCallerManager.ReturnGroupToShotCaller(_unit); TriggerImmediateRefresh(); }
                },
                    "Return Group to Auto", "Clears all MANUAL overrides across this flight or task group."));
            ExtractButtonParts(scCoordBtn, out scCoordLabel, out _);
            scStack.Children.Add(scBtnRow);

            scChipsWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 3f, 0f, 0f) };
            for (int i = 0; i < MaxShotCallerChips; i++)
            {
                var txt = new TextBlock
                {
                    FontSize = 9f,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var border = new Border
                {
                    BorderThickness = new Thickness(1f),
                    CornerRadius = new CornerRadius(0f),
                    Padding = new Thickness(4f, 1f, 4f, 1f),
                    Margin = new Thickness(0f, 0f, 3f, 3f),
                    Visibility = Visibility.Collapsed,
                    Child = txt
                };
                _scChipPool[i] = new ShotCallerChipSlot { Root = border, Text = txt };
                scChipsWrap.Children.Add(border);
            }
            scStack.Children.Add(scChipsWrap);
            shotCallerSection = scStack;
            body.Children.Add(scStack);

            // Row 5: Quick-Jump Roster (Task Group Ships + Airborne EW)
            var rosStack = new StackPanel { Orientation = Orientation.Vertical };
            rosStack.Children.Add(MakeDivider());
            tgRosterLabel = MakeMicroLabel("TASK GROUP");
            rosStack.Children.Add(tgRosterLabel);
            tgRosterWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 2f, 0f, 3f) };
            for (int i = 0; i < MaxTaskGroupChips; i++)
            {
                RosterChipSlot slot = CreateRosterChipSlot();
                _tgChipPool[i] = slot;
                tgRosterWrap.Children.Add(slot.Button);
            }
            rosStack.Children.Add(tgRosterWrap);

            airRosterLabel = MakeMicroLabel("AIRBORNE EW");
            rosStack.Children.Add(airRosterLabel);
            airRosterWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 2f, 0f, 0f) };
            for (int i = 0; i < MaxAirRosterChips; i++)
            {
                RosterChipSlot slot = CreateRosterChipSlot();
                _airChipPool[i] = slot;
                airRosterWrap.Children.Add(slot.Button);
            }
            rosStack.Children.Add(airRosterWrap);

            rosterSection = rosStack;
            body.Children.Add(rosStack);

            return card;
        }

        private RosterChipSlot CreateRosterChipSlot()
        {
            var slot = new RosterChipSlot();
            var stack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            slot.Dot = new Border
            {
                Width = 5f,
                Height = 5f,
                CornerRadius = new CornerRadius(2.5f),
                Margin = new Thickness(0f, 0f, 4f, 0f),
                VerticalAlignment = VerticalAlignment.Center,
                Background = EwTheme.TextMuted
            };
            slot.NameText = new TextBlock
            {
                FontSize = 9.5f,
                FontWeight = FontWeights.SemiBold,
                Foreground = EwTheme.TextLight,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 4f, 0f)
            };
            slot.TagText = new TextBlock
            {
                FontSize = 8.5f,
                Foreground = EwTheme.TextMuted,
                VerticalAlignment = VerticalAlignment.Center
            };
            stack.Children.Add(slot.Dot);
            stack.Children.Add(slot.NameText);
            stack.Children.Add(slot.TagText);

            var btn = new Button
            {
                Content = stack,
                Background = EwTheme.BtnInactive,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                Padding = new Thickness(5f, 2f, 5f, 2f),
                Margin = new Thickness(0f, 0f, 3f, 3f),
                Focusable = false,
                Visibility = Visibility.Collapsed
            };
            btn.Click += (s, e) =>
            {
                ObjectBase t = slot.Target;
                if (t != null && !t.IsDestroyed)
                    EwDrawerShell.JumpToUnitEwTab(t);
            };
            AttachDynamicTooltip(btn, out slot.TipTitle, out slot.TipBody);
            slot.Button = btn;
            return slot;
        }

        private void RefreshGearHub()
        {
            if (!_gearOpen || _unit == null)
                return;

            // Policy pill
            bool custom = EwUnitStateManager.HasAnyUnitOverride(_unit);
            bool crewOn = EwConfig.EnableAutoEwCrew && EwAutoCrewManager.TryGetUnitView(_unit, out var crewView) && crewView.Enabled;
            if (crewOn)
                EwUiPrimitives.SetPill(_policyPill, _policyPillText, "CREW", EwPillTone.Cyan);
            else if (custom)
                EwUiPrimitives.SetPill(_policyPill, _policyPillText, "OVR", EwPillTone.Warn);
            else
                EwUiPrimitives.SetPill(_policyPill, _policyPillText, "FLT", EwPillTone.Neutral);

            // Fleet defaults
            RadarEnergyMode macroR = EwUnitStateManager.MacroRadarMode;
            EwUiPrimitives.SetButtonState(_fleetStealthBtn, macroR == RadarEnergyMode.Lpi ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_fleetBalBtn, macroR == RadarEnergyMode.Balanced ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_fleetBurnBtn, macroR == RadarEnergyMode.BurnThrough ? EwButtonTone.SandActive : EwButtonTone.Inactive);

            JammerEnergyMode macroJ = EwUnitStateManager.MacroJammerMode;
            EwUiPrimitives.SetButtonState(_fleetWideBtn, macroJ == JammerEnergyMode.Wide ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_fleetSpotBtn, macroJ == JammerEnergyMode.Spot ? EwButtonTone.SandActive : EwButtonTone.Inactive);

            bool canReset = custom || crewOn;
            _resetFleetBtn.IsEnabled = canReset;
            _resetFleetBtn.Opacity = canReset ? 1f : 0.45f;
            EwUiPrimitives.SetButtonState(_resetFleetBtn, canReset ? EwButtonTone.Cyan : EwButtonTone.Inactive);

            // Group Quick Actions (only meaningful on vessels in a formation)
            EwUnitStateManager.GetFormationShips(_unit, _tgRosterScratch, out string tgName);
            bool showGrpActions = _unit is Vessel && _tgRosterScratch.Count > 1;
            SetVisibility(_groupActionsRow, showGrpActions ? Visibility.Visible : Visibility.Collapsed);

            // Auto-EW Crew
            AutoCrewUnitView cv = default;
            bool showCrew = EwConfig.EnableAutoEwCrew && EwAutoCrewManager.IsEligibleUnit(_unit) &&
                            EwAutoCrewManager.TryGetUnitView(_unit, out cv);
            SetVisibility(_crewSection, showCrew ? Visibility.Visible : Visibility.Collapsed);
            if (showCrew)
            {
                SetText(_crewToggleLabel, cv.Enabled ? "AUTO: ON" : "AUTO: OFF");
                EwUiPrimitives.SetButtonState(_crewToggleBtn, cv.Enabled ? EwButtonTone.Green : EwButtonTone.Inactive, _crewToggleLabel);
                bool hasMulti = (_unit.Formation?.Stations?.Count ?? 0) > 1;
                SetVisibility(_crewApplyGrpBtn, hasMulti ? Visibility.Visible : Visibility.Collapsed);
                bool hasLocks = cv.Enabled && cv.LockedKnobs != AutoEwKnob.None;
                _crewUnlockBtn.IsEnabled = hasLocks;
                _crewUnlockBtn.Opacity = hasLocks ? 1f : 0.45f;
                EwUiPrimitives.SetButtonState(_crewUnlockBtn, hasLocks ? EwButtonTone.Cyan : EwButtonTone.Inactive);

                string tip = cv.Enabled
                    ? $"Next review: {cv.SecondsToNextEval:0.0}s" + (cv.C2Slowed ? " (C2 slowed)" : string.Empty) +
                      $"\nLast: {cv.LastAction}\nLocks: {cv.LockedKnobs}"
                    : "Delegates posture, jammer focus, airborne power, and Surge. Manual changes lock individual knobs.";
                if (!string.Equals(_lastCrewTip, tip, StringComparison.Ordinal))
                {
                    _lastCrewTip = tip;
                    _crewTipTitle.Text = cv.Enabled ? "Auto-EW Crew: ON" : "Auto-EW Crew: OFF";
                    _crewTipBody.Text = tip;
                }
            }

            // Shot Caller
            bool showSc = EwConfig.EnableCooperativeShotCaller && EwShotCallerManager.IsGroupShotCallerEligible(_unit);
            SetVisibility(_shotCallerSection, showSc ? Visibility.Visible : Visibility.Collapsed);
            if (showSc)
            {
                ShotCallerGroupState g = EwShotCallerManager.GetOrCreateGroupState(_unit);
                bool coordOn = g == null || g.CoordinationEnabled;
                SetText(_scCoordLabel, coordOn ? "COORD: ON" : "COORD: OFF");
                EwUiPrimitives.SetButtonState(_scCoordBtn, coordOn ? EwButtonTone.SandActive : EwButtonTone.Inactive, _scCoordLabel);

                bool unitMan = EwShotCallerManager.HasUnitManualOverride(_unit);
                bool grpMan = EwShotCallerManager.HasAnyManualOverrideInGroup(_unit);
                _scRetUnitBtn.IsEnabled = unitMan;
                _scRetUnitBtn.Opacity = unitMan ? 1f : 0.45f;
                EwUiPrimitives.SetButtonState(_scRetUnitBtn, unitMan ? EwButtonTone.Cyan : EwButtonTone.Inactive);
                _scRetGrpBtn.IsEnabled = grpMan;
                _scRetGrpBtn.Opacity = grpMan ? 1f : 0.45f;
                EwUiPrimitives.SetButtonState(_scRetGrpBtn, grpMan ? EwButtonTone.Cyan : EwButtonTone.Inactive);

                EwShotCallerManager.CopyGroupMembersStatus(_unit, _scScratch);
                bool anyEmiWarn = false;
                float worstEmiPct = 0f;
                for (int i = 0; i < MaxShotCallerChips; i++)
                {
                    ShotCallerChipSlot chip = _scChipPool[i];
                    if (coordOn && i < _scScratch.Count)
                    {
                        ShotCallerMemberView mv = _scScratch[i];
                        bool isSelf = mv.UnitId == _unit.UniqueID;
                        bool isWarn = mv.BacklobeStatus == ShotCallerBacklobeStatus.TightFormationWarning;
                        if (isWarn)
                        {
                            anyEmiWarn = true;
                            if (mv.RealEmiLossPct > worstEmiPct)
                                worstEmiPct = mv.RealEmiLossPct;
                        }

                        _tmpSb.Clear();
                        if (isWarn) _tmpSb.Append("▲ ");
                        else if (isSelf) _tmpSb.Append("▸ ");
                        string n = string.IsNullOrEmpty(mv.UnitName) ? "Unit" : mv.UnitName;
                        if (n.Length > 10) n = n.Substring(0, 10);
                        _tmpSb.Append(n).Append(' ');
                        if (mv.IsManualOverride)
                            _tmpSb.Append(string.Equals(mv.StatusNote, "EMCON", StringComparison.OrdinalIgnoreCase) ? "EMC" : "MAN");
                        else
                            _tmpSb.Append(ShortRoleCode(mv.Role));

                        string label = _tmpSb.ToString();
                        int tone = isWarn ? 3 : (mv.IsManualOverride ? 2 : (isSelf ? 1 : 0));
                        if (!string.Equals(chip.LastText, label, StringComparison.Ordinal) || chip.LastTone != tone)
                        {
                            chip.LastText = label;
                            chip.LastTone = tone;
                            chip.Text.Text = label;
                            if (tone == 3)
                            {
                                chip.Root.Background = EwTheme.RedBg;
                                chip.Root.BorderBrush = EwTheme.RedFg;
                                chip.Text.Foreground = EwTheme.RedFg;
                            }
                            else if (tone == 2)
                            {
                                chip.Root.Background = EwTheme.CyanBg;
                                chip.Root.BorderBrush = EwTheme.CyanFg;
                                chip.Text.Foreground = EwTheme.CyanFg;
                            }
                            else if (tone == 1)
                            {
                                chip.Root.Background = EwTheme.BtnHover;
                                chip.Root.BorderBrush = EwTheme.SandBorder;
                                chip.Text.Foreground = EwTheme.SandActive;
                            }
                            else
                            {
                                chip.Root.Background = EwTheme.BtnInactive;
                                chip.Root.BorderBrush = EwTheme.BorderPrimary;
                                chip.Text.Foreground = EwTheme.TextMuted;
                            }
                        }
                        SetVisibility(chip.Root, Visibility.Visible);
                    }
                    else
                    {
                        SetVisibility(chip.Root, Visibility.Collapsed);
                    }
                }

                if (anyEmiWarn)
                {
                    SetVisibility(_scEmiBadge, Visibility.Visible);
                    string badge = worstEmiPct >= 1f ? $"EMI -{worstEmiPct:0}%" : "EMI";
                    EwUiPrimitives.SetPill(_scEmiBadge, _scEmiBadgeText, badge, EwPillTone.Bad);
                }
                else
                {
                    SetVisibility(_scEmiBadge, Visibility.Collapsed);
                }
            }

            // Quick-Jump Roster: Task Group Ships + Airborne EW
            EwUnitStateManager.GetAirborneEwQuickRoster(_airRosterScratch);
            bool showTg = _tgRosterScratch.Count > 1;
            bool showAir = _airRosterScratch.Count > 0;
            SetVisibility(_rosterSection, (showTg || showAir) ? Visibility.Visible : Visibility.Collapsed);

            SetVisibility(_tgRosterLabel, showTg ? Visibility.Visible : Visibility.Collapsed);
            SetVisibility(_tgRosterWrap, showTg ? Visibility.Visible : Visibility.Collapsed);
            if (showTg)
            {
                string hdr = string.IsNullOrEmpty(tgName) ? $"TASK GROUP ({_tgRosterScratch.Count})" : $"{tgName.ToUpperInvariant()} ({_tgRosterScratch.Count})";
                SetText(_tgRosterLabel, hdr);
                for (int i = 0; i < MaxTaskGroupChips; i++)
                {
                    RosterChipSlot slot = _tgChipPool[i];
                    if (i < _tgRosterScratch.Count)
                    {
                        ObjectBase s = _tgRosterScratch[i];
                        bool isSelected = ReferenceEquals(s, _unit);
                        float shipRangeNm = GetActiveSearchRangeNm(s, out _, out SensorSystemRadar sRad, out RadarEwProfile sProf);
                        bool emcon = EwUnitStateManager.IsUnitEmconCommanded(s) || shipRangeNm <= 0.5f;
                        bool jammed = !emcon && EwUnitStateManager.EvaluateLiveIncomingJammers(
                            s, sRad, in sProf, out _, out _, out _, out _, out _);
                        string tag = jammed ? "JAM" : (emcon ? "EMC" : "OK");
                        int stateKey = (isSelected ? 1 : 0) | (emcon ? 2 : 0) | (jammed ? 4 : 0);
                        UpdateRosterChip(slot, s, tag,
                            jammed ? EwTheme.RedFg : (emcon ? EwTheme.SandActive : EwTheme.GreenFg),
                            isSelected, stateKey, "Click to select this ship and focus its EW panel.");
                        SetVisibility(slot.Button, Visibility.Visible);
                    }
                    else
                    {
                        slot.Target = null;
                        SetVisibility(slot.Button, Visibility.Collapsed);
                    }
                }
            }

            SetVisibility(_airRosterLabel, showAir ? Visibility.Visible : Visibility.Collapsed);
            SetVisibility(_airRosterWrap, showAir ? Visibility.Visible : Visibility.Collapsed);
            if (showAir)
            {
                SetText(_airRosterLabel, $"AIRBORNE EW ({_airRosterScratch.Count})");
                for (int i = 0; i < MaxAirRosterChips; i++)
                {
                    RosterChipSlot slot = _airChipPool[i];
                    if (i < _airRosterScratch.Count)
                    {
                        ObjectBase ac = _airRosterScratch[i];
                        bool isSelected = ReferenceEquals(ac, _unit);
                        bool emcon = EwUnitStateManager.IsUnitEmconCommanded(ac);
                        bool jamming = EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(ac);
                        AirbornePodStrategy ps = EwUnitStateManager.GetEffectivePodStrategy(ac);
                        string tag = jamming
                            ? (ps == AirbornePodStrategy.EcoLoiter ? "ECO" : (ps == AirbornePodStrategy.FullCorridor ? "COR" : "JAM"))
                            : (emcon ? "EMC" : "STB");
                        int stateKey = (isSelected ? 1 : 0) | (emcon ? 2 : 0) | (jamming ? 4 : 0) | ((int)ps << 4);
                        UpdateRosterChip(slot, ac, tag,
                            emcon ? EwTheme.SandActive : (jamming ? EwTheme.PurpleFg : EwTheme.GreenFg),
                            isSelected, stateKey, "Click to select this airborne EW platform and focus its EW panel.");
                        SetVisibility(slot.Button, Visibility.Visible);
                    }
                    else
                    {
                        slot.Target = null;
                        SetVisibility(slot.Button, Visibility.Collapsed);
                    }
                }
            }
        }

        private static void UpdateRosterChip(RosterChipSlot slot, ObjectBase target, string tag, Brush dotBrush, bool selected, int stateKey, string tipHint)
        {
            slot.Target = target;
            if (slot.LastUnitId == target.UniqueID && slot.LastStateKey == stateKey)
                return;

            slot.LastUnitId = target.UniqueID;
            slot.LastStateKey = stateKey;
            string name = !string.IsNullOrEmpty(target.DisplayNameShort) ? target.DisplayNameShort : (target.name ?? "Unit");
            string shortName = name.Length > 12 ? name.Substring(0, 12) : name;
            slot.NameText.Text = shortName;
            slot.TagText.Text = tag;
            slot.Dot.Background = dotBrush;
            slot.Button.Background = selected ? EwTheme.BtnHover : EwTheme.BtnInactive;
            slot.Button.BorderBrush = selected ? EwTheme.SandActive : EwTheme.BorderPrimary;
            slot.NameText.Foreground = selected ? EwTheme.SandActive : EwTheme.TextLight;
            slot.TipTitle.Text = name;
            slot.TipBody.Text = tipHint;
        }

        // =====================================================================
        // SECTION 2: DCM YIELD BANNER
        // =====================================================================

        private Border BuildDcmBanner(out TextBlock flagsText, out TextBlock tipBody)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Noesis.Path icon = EwIcons.Create(EwIconKind.Warn, 11f, EwTheme.SandText);
            icon.Margin = new Thickness(0f, 0f, 5f, 0f);
            grid.Children.Add(icon);

            var label = new TextBlock
            {
                Text = "DCM YIELD ACTIVE",
                Foreground = EwTheme.SandText,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(label, 1);
            grid.Children.Add(label);

            flagsText = new TextBlock
            {
                Text = string.Empty,
                Foreground = EwTheme.SandText,
                FontSize = 9f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(flagsText, 2);
            grid.Children.Add(flagsText);

            var banner = new Border
            {
                Background = EwTheme.SandActive,
                BorderBrush = EwTheme.SandBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(7f, 4f, 7f, 4f),
                Margin = new Thickness(0f, 0f, 0f, 6f),
                Child = grid
            };
            AttachDynamicTooltip(banner, out TextBlock tipTitle, out tipBody);
            tipTitle.Text = "DCM Jammer Control Yield";
            return banner;
        }

        private void RefreshDcmBanner()
        {
            bool yieldJam = DcmEwBridge.ShouldYieldJamControl(_unit);
            bool yieldPos = DcmEwBridge.ShouldYieldPositioning(_unit);
            bool yieldOrb = DcmEwBridge.ShouldYieldRacetrack(_unit);
            bool suppressSplit = DcmEwBridge.ShouldSuppressOffAxisSecondarySplit(_unit);

            bool show = yieldJam || yieldPos || yieldOrb || suppressSplit;
            SetVisibility(_dcmBanner, show ? Visibility.Visible : Visibility.Collapsed);
            if (!show)
                return;

            _tmpSb.Clear();
            if (yieldJam) _tmpSb.Append("JAM");
            if (yieldPos) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append("POS"); }
            if (yieldOrb) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append("ORB"); }
            if (suppressSplit) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append("SPLIT"); }
            string flags = _tmpSb.ToString();
            SetText(_dcmFlagsText, flags);

            if (!string.Equals(_lastDcmTip, flags, StringComparison.Ordinal))
            {
                _lastDcmTip = flags;
                _dcmTipBody.Text = $"Yielded to Dynamic Campaign Mod ({flags}). SPEAR keeps EW physics, band focus, Surge, C2 Attack, and passive ESM/ELINT active.\nStatus: {DcmEwBridge.GetDiagnosticsSummary()}";
            }
        }

        // =====================================================================
        // SECTION 3: JAMMERS / OFFENSIVE EA CARD
        // =====================================================================

        private Border BuildJammerCard(
            out Border jamStatusPill, out TextBlock jamStatusPillText,
            out FrameworkElement offJamSection,
            out Grid thermalBarGrid, out Border thermalBarFill, out Border thermalBarLoss, out TextBlock thermalPctText,
            out Button jamWideBtn, out Button jamSpotBtn,
            out Button surgeBtn, out TextBlock surgeBtnLabel, out Noesis.Path surgeBtnIcon,
            out TextBlock surgeTipTitle, out TextBlock surgeTipBody,
            out TextBlock thermalTipTitle, out TextBlock thermalTipBody,
            out FrameworkElement focusBandRow, out Button focusAutoBtn, out Button focusAirBtn, out Button focusFcBtn, out Button focusSeekBtn,
            out Grid bandAirBar, out Border bandAirFill, out Border bandAirLoss, out TextBlock bandAirText,
            out Grid bandFcBar, out Border bandFcFill, out Border bandFcLoss, out TextBlock bandFcText,
            out Grid bandSeekBar, out Border bandSeekFill, out Border bandSeekLoss, out TextBlock bandSeekText,
            out FrameworkElement podStratRow, out Button stratSplitBtn, out Button stratCorrBtn, out Button stratEcoBtn,
            out Border podCountPill, out TextBlock podCountPillText,
            out Border podSplitPill, out TextBlock podSplitPillText,
            out Border beamPill, out TextBlock beamPillText,
            out FrameworkElement eaModeRow, out Button eaRdrBtn, out Button eaC2Btn, out Button eaMixBtn,
            out Border eaDisruptPill, out TextBlock eaDisruptPillText,
            out WrapPanel jamTelemetryStrip,
            out Border escortPill, out TextBlock escortPillText,
            out Border ratPill, out TextBlock ratPillText,
            out Border busPill, out TextBlock busPillText,
            out Border bankPill, out TextBlock bankPillText,
            out Border threatBandsPill, out TextBlock threatBandsPillText,
            out TextBlock airTelemTipBody,
            out FrameworkElement decmSection, out Border decmStatePill, out TextBlock decmStatePillText,
            out Border decmSalvoPill, out TextBlock decmSalvoPillText,
            out Border decmChancePill, out TextBlock decmChancePillText,
            out TextBlock decmTipTitle, out TextBlock decmTipBody)
        {
            Border card = EwUiPrimitives.MakeCard("JAMMERS / EA", EwIconKind.Jam, out StackPanel hdrRight, out StackPanel body);

            jamStatusPill = EwUiPrimitives.MakePill("STBY", EwPillTone.Neutral);
            jamStatusPillText = (TextBlock)jamStatusPill.Child;
            hdrRight.Children.Add(jamStatusPill);

            // Offensive EA section
            var offStack = new StackPanel { Orientation = Orientation.Vertical };

            // Row 1: Thermal heat bar + WIDE | SPOT + SURGE
            var row1 = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Pixel) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var thermalBox = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
            var thHdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            thHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            thHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            thHdr.Children.Add(new TextBlock { Text = "HEAT", Foreground = EwTheme.TextMuted, FontSize = 8.5f, FontWeight = FontWeights.Bold });
            thermalPctText = new TextBlock { Text = "0%", Foreground = EwTheme.TextLight, FontSize = 8.5f, FontWeight = FontWeights.Bold };
            Grid.SetColumn(thermalPctText, 1);
            thHdr.Children.Add(thermalPctText);
            thermalBox.Children.Add(thHdr);
            thermalBarGrid = EwUiPrimitives.MakeRatioBar(out thermalBarFill, out thermalBarLoss, 7f);
            thermalBox.Children.Add(thermalBarGrid);
            AttachDynamicTooltip(thermalBox, out thermalTipTitle, out thermalTipBody);
            Grid.SetColumn(thermalBox, 0);
            row1.Children.Add(thermalBox);

            var modeWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            jamWideBtn = EwUiPrimitives.MakeButton("WIDE", null, () => SetJammerMode(JammerEnergyMode.Wide),
                "Wide Barrage", "Spreads jammer energy across all threat bands simultaneously.");
            jamWideBtn.Margin = new Thickness(0f, 0f, 2f, 0f);
            jamSpotBtn = EwUiPrimitives.MakeButton("SPOT", null, () => SetJammerMode(JammerEnergyMode.Spot),
                "Spot Focus", "Concentrates 100% of jammer power into the selected priority band.");
            modeWrap.Children.Add(jamWideBtn);
            modeWrap.Children.Add(jamSpotBtn);
            Grid.SetColumn(modeWrap, 2);
            row1.Children.Add(modeWrap);

            surgeBtn = EwUiPrimitives.MakeButton("SURGE", EwIconKind.Surge, () =>
            {
                if (_unit == null) return;
                EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.Surge);
                EwMultiPodAndSurgeManager.TogglePlayerSurge(_unit);
                TriggerImmediateRefresh();
            }, null, null, minWidth: 66f);
            ExtractButtonParts(surgeBtn, out surgeBtnLabel, out surgeBtnIcon);
            AttachDynamicTooltip(surgeBtn, out surgeTipTitle, out surgeTipBody);
            Grid.SetColumn(surgeBtn, 4);
            row1.Children.Add(surgeBtn);
            offStack.Children.Add(row1);

            // Row 2: Priority Focus Band (active in Spot mode)
            var focStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            focStack.Children.Add(MakeEvenRow(2f,
                focusAutoBtn = EwUiPrimitives.MakeButton("AUTO", null, () => SetFocusBand(JammerFocusBand.Auto),
                    "Focus: Auto", "Detects live enemy radar bands painting your package (FC/Seekers first) and splits multi-pod capacity."),
                focusAirBtn = EwUiPrimitives.MakeButton("AIR", null, () => SetFocusBand(JammerFocusBand.AirSearch),
                    "Focus: Air Search (VHF/UHF/L/S)", "Concentrates jammer power against long-range early warning & air search radars."),
                focusFcBtn = EwUiPrimitives.MakeButton("FC", null, () => SetFocusBand(JammerFocusBand.FireControl),
                    "Focus: Fire Control (C/X)", "Concentrates jammer power against SAM & ship fire-control tracking radars."),
                focusSeekBtn = EwUiPrimitives.MakeButton("SEEK", null, () => SetFocusBand(JammerFocusBand.MissileSeekers),
                    "Focus: Seekers (X/Ku/K/Ka)", "Concentrates jammer power against active radar missile seekers.")));
            focusBandRow = focStack;
            offStack.Children.Add(focStack);

            // Compact 3-row band power bars
            var bandsGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            UIElement bAirEl = MakeCompactBar("AIR", out bandAirBar, out bandAirFill, out bandAirLoss, out bandAirText);
            UIElement bFcEl = MakeCompactBar("FC", out bandFcBar, out bandFcFill, out bandFcLoss, out bandFcText);
            UIElement bSeekEl = MakeCompactBar("SEEK", out bandSeekBar, out bandSeekFill, out bandSeekLoss, out bandSeekText);
            Grid.SetColumn(bAirEl, 0);
            Grid.SetColumn(bFcEl, 2);
            Grid.SetColumn(bSeekEl, 4);
            bandsGrid.Children.Add(bAirEl);
            bandsGrid.Children.Add(bFcEl);
            bandsGrid.Children.Add(bSeekEl);
            offStack.Children.Add(bandsGrid);

            // Row 3: Pod Strategy + read-only multi-pod / beam status pills
            var stratStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            var stratBtns = MakeEvenRow(2f,
                stratSplitBtn = EwUiPrimitives.MakeButton("SPLIT", null, () => SetPodStrategy(AirbornePodStrategy.AutoSplit),
                    "Pod Strategy: Auto Split", "Allocates spare pods or Multi-Beam AESA virtual beams to off-axis SAM/FCR threats while holding primary corridor."),
                stratCorrBtn = EwUiPrimitives.MakeButton("CORR", null, () => SetPodStrategy(AirbornePodStrategy.FullCorridor),
                    "Pod Strategy: Full Corridor", "Locks all pods and beams onto the primary bearing for maximum burn-through suppression."),
                stratEcoBtn = EwUiPrimitives.MakeButton("ECO", EwIconKind.Eco, () => SetPodStrategy(AirbornePodStrategy.EcoLoiter),
                    "Pod Strategy: Eco Loiter", "Throttles output to 65% to cut pod drag (+3% fuel) and shrink passive ESM exposure during patrols."));
            stratStack.Children.Add(stratBtns);

            var podPills = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 3f, 0f, 0f) };
            podCountPill = EwUiPrimitives.MakePill("POD 0/0", EwPillTone.Neutral);
            podCountPillText = (TextBlock)podCountPill.Child;
            podCountPill.Margin = new Thickness(0f, 0f, 3f, 2f);
            podSplitPill = EwUiPrimitives.MakePill("CORR 0", EwPillTone.Cyan);
            podSplitPillText = (TextBlock)podSplitPill.Child;
            podSplitPill.Margin = new Thickness(0f, 0f, 3f, 2f);
            beamPill = EwUiPrimitives.MakePill("BEAM 1/3", EwPillTone.Cyan);
            beamPillText = (TextBlock)beamPill.Child;
            beamPill.Margin = new Thickness(0f, 0f, 3f, 2f);
            beamPill.Visibility = Visibility.Collapsed;
            podPills.Children.Add(podCountPill);
            podPills.Children.Add(podSplitPill);
            podPills.Children.Add(beamPill);
            stratStack.Children.Add(podPills);
            podStratRow = stratStack;
            offStack.Children.Add(stratStack);

            // Row 4: Airborne EA Mission Mode (RDR | C2 | MIX)
            var eaStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            var eaGrid = new Grid();
            eaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            eaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Pixel) });
            eaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var eaBtns = MakeEvenRow(2f,
                eaRdrBtn = EwUiPrimitives.MakeButton("RDR", null, () => SetEaMode(AirborneEaMode.RadarEa),
                    "EA Mode: Radar EA", "100% Radar Jamming · 0% C2 Attack."),
                eaC2Btn = EwUiPrimitives.MakeButton("C2", null, () => SetEaMode(AirborneEaMode.C2Attack),
                    "EA Mode: C2 Attack", "0% Radar Jamming · 100% Hostile Comms / C2 Disruption."),
                eaMixBtn = EwUiPrimitives.MakeButton("MIX", null, () => SetEaMode(AirborneEaMode.Hybrid),
                    "EA Mode: Hybrid", "65% Radar Jamming · 65% Hostile Comms / C2 Disruption."));
            Grid.SetColumn(eaBtns, 0);
            eaGrid.Children.Add(eaBtns);
            eaDisruptPill = EwUiPrimitives.MakePill("0 C2", EwPillTone.Neutral);
            eaDisruptPillText = (TextBlock)eaDisruptPill.Child;
            Grid.SetColumn(eaDisruptPill, 2);
            eaGrid.Children.Add(eaDisruptPill);
            eaStack.Children.Add(eaGrid);
            eaModeRow = eaStack;
            offStack.Children.Add(eaStack);

            // Row 5: Compact telemetry strip
            jamTelemetryStrip = new WrapPanel { Orientation = Orientation.Horizontal };
            escortPill = MakeStripPill("ESC --", EwPillTone.Neutral, out escortPillText);
            ratPill = MakeStripPill("RAT 100%", EwPillTone.Neutral, out ratPillText);
            busPill = MakeStripPill("BUS", EwPillTone.Neutral, out busPillText);
            bankPill = MakeStripPill("LVL", EwPillTone.Neutral, out bankPillText);
            threatBandsPill = MakeStripPill("THR --", EwPillTone.Neutral, out threatBandsPillText);
            jamTelemetryStrip.Children.Add(escortPill);
            jamTelemetryStrip.Children.Add(ratPill);
            jamTelemetryStrip.Children.Add(busPill);
            jamTelemetryStrip.Children.Add(bankPill);
            jamTelemetryStrip.Children.Add(threatBandsPill);
            AttachDynamicTooltip(jamTelemetryStrip, out TextBlock airTipTitle, out airTelemTipBody);
            airTipTitle.Text = "EA Telemetry & Airborne Power";
            offStack.Children.Add(jamTelemetryStrip);

            offJamSection = offStack;
            body.Children.Add(offStack);

            // Defensive ECM (DECM) / Salvo Saturation section
            var decmStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 5f, 0f, 0f) };
            decmStack.Children.Add(MakeDivider());
            var decmRow = new Grid { Margin = new Thickness(0f, 2f, 0f, 0f) };
            decmRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            decmRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            decmRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            decmRow.Children.Add(new TextBlock { Text = "DECM", Foreground = EwTheme.TextMuted, FontSize = 9f, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0f, 0f, 6f, 0f) });
            var decmPills = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            decmSalvoPill = MakeStripPill("0/1 RDY", EwPillTone.Neutral, out decmSalvoPillText);
            decmChancePill = MakeStripPill("0%", EwPillTone.Purple, out decmChancePillText);
            decmPills.Children.Add(decmSalvoPill);
            decmPills.Children.Add(decmChancePill);
            Grid.SetColumn(decmPills, 1);
            decmRow.Children.Add(decmPills);
            decmStatePill = EwUiPrimitives.MakePill("STBY", EwPillTone.Ok);
            decmStatePillText = (TextBlock)decmStatePill.Child;
            Grid.SetColumn(decmStatePill, 2);
            decmRow.Children.Add(decmStatePill);
            decmStack.Children.Add(decmRow);
            AttachDynamicTooltip(decmStack, out decmTipTitle, out decmTipBody);
            decmSection = decmStack;
            body.Children.Add(decmStack);

            return card;
        }

        private void RefreshJammerCard()
        {
            bool show = _hasOffensiveEcm || _hasDefensiveEcm;
            SetVisibility(_jamCard, show ? Visibility.Visible : Visibility.Collapsed);
            if (!show)
                return;

            SetVisibility(_offJamSection, _hasOffensiveEcm ? Visibility.Visible : Visibility.Collapsed);
            SetVisibility(_decmSection, _hasDefensiveEcm ? Visibility.Visible : Visibility.Collapsed);

            bool emcon = EwUnitStateManager.IsUnitEmconCommanded(_unit);
            if (_hasOffensiveEcm)
            {
                bool hasPodState = EwMultiPodAndSurgeManager.GetPodAndEscortSummary(_unit, out UnitPodAndSurgeState st);
                EwMultiPodAndSurgeManager.GetThermalState(_unit, out float heat, out bool isSurging, out bool isOverheated);
                float heat01 = Clamp01(heat);
                int heatPct = (int)Math.Round(heat01 * 100f);
                SetText(_thermalPctText, isOverheated ? $"COOL {heatPct}%" : $"{heatPct}%");
                Brush heatBrush = isOverheated ? EwTheme.RedFg : (isSurging ? EwTheme.SandActive : EwTheme.GreenFg);
                SetBarRatio(_thermalBarGrid, _thermalBarFill, heat01, heatBrush);

                bool isActivelyJamming = hasPodState && st.PrimaryJammer != null;
                if (isOverheated)
                {
                    SetText(_surgeBtnLabel, "COOL");
                    EwUiPrimitives.SetButtonState(_surgeBtn, EwButtonTone.Red, _surgeBtnLabel, _surgeBtnIcon);
                    _surgeBtn.IsEnabled = false;
                    _surgeBtn.Opacity = 1f;
                    EwUiPrimitives.SetPill(_jamStatusPill, _jamStatusPillText, "COOLING", EwPillTone.Bad);
                }
                else if (isSurging)
                {
                    SetText(_surgeBtnLabel, "SURGE!");
                    EwUiPrimitives.SetButtonState(_surgeBtn, EwButtonTone.SandActive, _surgeBtnLabel, _surgeBtnIcon);
                    _surgeBtn.IsEnabled = true;
                    _surgeBtn.Opacity = 1f;
                    EwUiPrimitives.SetPill(_jamStatusPill, _jamStatusPillText, "SURGING", EwPillTone.Warn);
                }
                else if (!isActivelyJamming)
                {
                    SetText(_surgeBtnLabel, "SURGE");
                    EwUiPrimitives.SetButtonState(_surgeBtn, EwButtonTone.Inactive, _surgeBtnLabel, _surgeBtnIcon);
                    _surgeBtn.IsEnabled = false;
                    _surgeBtn.Opacity = 0.45f;
                    EwUiPrimitives.SetPill(_jamStatusPill, _jamStatusPillText, emcon ? "EMCON" : "STBY", emcon ? EwPillTone.Warn : EwPillTone.Neutral);
                }
                else
                {
                    SetText(_surgeBtnLabel, "SURGE");
                    EwUiPrimitives.SetButtonState(_surgeBtn, EwButtonTone.Inactive, _surgeBtnLabel, _surgeBtnIcon);
                    _surgeBtn.IsEnabled = true;
                    _surgeBtn.Opacity = 1f;
                    EwUiPrimitives.SetPill(_jamStatusPill, _jamStatusPillText, "JAMMING", EwPillTone.Purple);
                }

                // Wide / Spot & Focus Band
                JammerEnergyMode jm = EwUnitStateManager.GetEffectiveJammerMode(_unit);
                JammerFocusBand fb = EwUnitStateManager.GetEffectiveJammerFocusBand(_unit);
                EwUiPrimitives.SetButtonState(_jamWideBtn, jm == JammerEnergyMode.Wide ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_jamSpotBtn, jm == JammerEnergyMode.Spot ? EwButtonTone.Purple : EwButtonTone.Inactive);

                SetVisibility(_focusBandRow, jm == JammerEnergyMode.Spot ? Visibility.Visible : Visibility.Collapsed);
                if (jm == JammerEnergyMode.Spot)
                {
                    EwUiPrimitives.SetButtonState(_focusAutoBtn, fb == JammerFocusBand.Auto ? EwButtonTone.Purple : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_focusAirBtn, fb == JammerFocusBand.AirSearch ? EwButtonTone.Purple : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_focusFcBtn, fb == JammerFocusBand.FireControl ? EwButtonTone.Purple : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_focusSeekBtn, fb == JammerFocusBand.MissileSeekers ? EwButtonTone.Purple : EwButtonTone.Inactive);
                }

                // Band Power Bars
                bool autoSearch = fb == JammerFocusBand.Auto && hasPodState &&
                    ((st.FocusedBandMask & (EwBands.Mask(Globals.Frequency.VHF_Band) | EwBands.Mask(Globals.Frequency.UHF_Band) | EwBands.Mask(Globals.Frequency.L_Band) | EwBands.Mask(Globals.Frequency.S_Band))) != 0u);
                bool autoFc = fb == JammerFocusBand.Auto && hasPodState &&
                    ((st.FocusedBandMask & (EwBands.Mask(Globals.Frequency.C_Band) | EwBands.Mask(Globals.Frequency.X_Band))) != 0u);
                bool autoSeeker = fb == JammerFocusBand.Auto && hasPodState &&
                    ((st.FocusedBandMask & (EwBands.Mask(Globals.Frequency.X_Band) | EwBands.Mask(Globals.Frequency.Ku_Band) | EwBands.Mask(Globals.Frequency.K_Band) | EwBands.Mask(Globals.Frequency.Ka_Band))) != 0u);

                int simBands = hasPodState ? Math.Max(_primaryEcmProfile.SimultaneousBands, st.CombinedSimultaneousBands) : _primaryEcmProfile.SimultaneousBands;
                int corrPods = hasPodState ? Math.Max(1, st.CorridorPodCount) : 1;
                int thrCount = hasPodState ? EscortAndSurgeMath.CountBits(st.FocusedBandMask) : 0;

                bool c2Only = EwUnitStateManager.GetEffectiveEaMode(_unit) == AirborneEaMode.C2Attack;
                int effTotalBands = _primaryEcmTotalBands;
                if (c2Only && _primaryNoiseJammer?._ecm?._ep?._frequencies != null)
                {
                    var freqs = _primaryNoiseJammer._ecm._ep._frequencies;
                    int c2Cnt = 0;
                    for (int bi = 0; bi < freqs.Count; bi++)
                    {
                        if (EwUnitStateManager.IsPrimaryC2Frequency(freqs[bi]))
                            c2Cnt++;
                    }
                    if (c2Cnt > 0)
                        effTotalBands = c2Cnt;
                }

                bool focAir = c2Only || fb == JammerFocusBand.AirSearch || autoSearch || (fb == JammerFocusBand.Auto && thrCount == 0);
                bool focFc = !c2Only && (fb == JammerFocusBand.FireControl || autoFc || (fb == JammerFocusBand.Auto && thrCount == 0));
                bool focSeek = !c2Only && (fb == JammerFocusBand.MissileSeekers || autoSeeker || (fb == JammerFocusBand.Auto && thrCount == 0));

                UpdateBandBar(_bandAirBar, _bandAirFill, _bandAirText,
                    EscortAndSurgeMath.ComputeSmartBandPowerFactor(effTotalBands, simBands, corrPods, in _primaryEcmProfile, jm, focAir, thrCount),
                    jm == JammerEnergyMode.Spot && focAir, jm);
                UpdateBandBar(_bandFcBar, _bandFcFill, _bandFcText,
                    c2Only ? 0f : EscortAndSurgeMath.ComputeSmartBandPowerFactor(effTotalBands, simBands, corrPods, in _primaryEcmProfile, jm, focFc, thrCount),
                    !c2Only && jm == JammerEnergyMode.Spot && focFc, jm);
                UpdateBandBar(_bandSeekBar, _bandSeekFill, _bandSeekText,
                    c2Only ? 0f : EscortAndSurgeMath.ComputeSmartBandPowerFactor(effTotalBands, simBands, corrPods, in _primaryEcmProfile, jm, focSeek, thrCount),
                    !c2Only && jm == JammerEnergyMode.Spot && focSeek, jm);

                // Pod Strategy & read-only status pills
                bool showStrat = _hasOffensiveOrUniEcm && (_isAirborneHost || _primaryEcmProfile.Architecture == EcmArchitecture.MultiBeamAESA);
                SetVisibility(_podStratRow, showStrat ? Visibility.Visible : Visibility.Collapsed);
                if (showStrat)
                {
                    AirbornePodStrategy ps = EwUnitStateManager.GetEffectivePodStrategy(_unit);
                    EwUiPrimitives.SetButtonState(_stratSplitBtn, ps == AirbornePodStrategy.AutoSplit ? EwButtonTone.Cyan : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_stratCorrBtn, ps == AirbornePodStrategy.FullCorridor ? EwButtonTone.Purple : EwButtonTone.Inactive);
                    SetVisibility(_stratEcoBtn, _isAirborneHost ? Visibility.Visible : Visibility.Collapsed);
                    if (_isAirborneHost)
                        EwUiPrimitives.SetButtonState(_stratEcoBtn, ps == AirbornePodStrategy.EcoLoiter ? EwButtonTone.Green : EwButtonTone.Inactive);

                    if (hasPodState)
                    {
                        int activePods = st.CorridorPodCount + st.SecondaryPodCount;
                        EwUiPrimitives.SetPill(_podCountPill, _podCountPillText,
                            isActivelyJamming ? $"POD {activePods}/{st.TotalOffensivePods}" : $"POD 0/{st.TotalOffensivePods}",
                            isActivelyJamming ? EwPillTone.Cyan : EwPillTone.Neutral);
                        EwUiPrimitives.SetPill(_podSplitPill, _podSplitPillText,
                            st.SecondaryPodCount > 0 ? $"COR {st.CorridorPodCount} · SEC {st.SecondaryPodCount}" : $"COR {st.CorridorPodCount}",
                            st.SecondaryPodCount > 0 ? EwPillTone.Purple : EwPillTone.Neutral);

                        bool showBeam = isActivelyJamming && st.PrimaryArchitecture == EcmArchitecture.MultiBeamAESA;
                        SetVisibility(_beamPill, showBeam ? Visibility.Visible : Visibility.Collapsed);
                        if (showBeam)
                        {
                            int activeB = Math.Max(1, st.ActiveVirtualBeamCount);
                            string bTxt = st.UncoveredThreatBearingCount > 0
                                ? $"BM {activeB}/3 SAT+{st.UncoveredThreatBearingCount}"
                                : $"BM {activeB}/3";
                            EwUiPrimitives.SetPill(_beamPill, _beamPillText, bTxt,
                                st.UncoveredThreatBearingCount > 0 ? EwPillTone.Warn : EwPillTone.Cyan);
                        }
                    }
                }

                // EA Mission Mode (RDR | C2 | MIX)
                bool showEa = EwConfig.EnableC2Attack && EwUnitStateManager.HasUnitC2AttackCapability(_unit);
                SetVisibility(_eaModeRow, showEa ? Visibility.Visible : Visibility.Collapsed);
                if (showEa)
                {
                    AirborneEaMode eaMode = EwUnitStateManager.GetEffectiveEaMode(_unit);
                    EwUiPrimitives.SetButtonState(_eaRdrBtn, eaMode == AirborneEaMode.RadarEa ? EwButtonTone.Cyan : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_eaC2Btn, eaMode == AirborneEaMode.C2Attack ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                    EwUiPrimitives.SetButtonState(_eaMixBtn, eaMode == AirborneEaMode.Hybrid ? EwButtonTone.Green : EwButtonTone.Inactive);
                    EwC2AttackManager.GetJammerDisruptedSummary(_unit, out int totalC2, out int isoC2);
                    string c2Str = isoC2 > 0 ? $"{totalC2} C2 · {isoC2} ISO" : $"{totalC2} C2";
                    EwUiPrimitives.SetPill(_eaDisruptPill, _eaDisruptPillText, c2Str,
                        isoC2 > 0 ? EwPillTone.Bad : (totalC2 > 0 ? EwPillTone.Warn : EwPillTone.Neutral));
                }

                // Telemetry strip
                if (hasPodState)
                {
                    if (isActivelyJamming && st.EffectiveCoverRangeNm > 0.1f)
                    {
                        EwUiPrimitives.SetPill(_escortPill, _escortPillText,
                            $"ESC {st.EffectiveCoverRangeNm:0}nm ({st.ScreenedFriendlyCount})",
                            st.ScreenedFriendlyCount > 0 ? EwPillTone.Ok : EwPillTone.Cyan);
                    }
                    else
                    {
                        EwUiPrimitives.SetPill(_escortPill, _escortPillText, "ESC STBY", EwPillTone.Neutral);
                    }

                    string bands = isActivelyJamming ? EwBands.Format(st.FocusedBandMask) : string.Empty;
                    EwUiPrimitives.SetPill(_threatBandsPill, _threatBandsPillText,
                        string.IsNullOrEmpty(bands) ? "THR --" : $"THR {bands}",
                        string.IsNullOrEmpty(bands) ? EwPillTone.Neutral : EwPillTone.Purple);

                    if (_unit is Aircraft ac)
                    {
                        SetVisibility(_ratPill, Visibility.Visible);
                        SetVisibility(_busPill, Visibility.Visible);
                        SetVisibility(_bankPill, Visibility.Visible);

                        float ratPct = st.LiveRatPowerMult * 100f;
                        EwUiPrimitives.SetPill(_ratPill, _ratPillText, $"RAT {ratPct:0}%",
                            ratPct < 90f ? EwPillTone.Warn : EwPillTone.Neutral);

                        string busLabel = st.LiveQuietJamming ? "QUIET BUS" : (st.BusClass == AirframeEwBusClass.HeavyApuBus ? "HVY APU" : "SHRD BUS");
                        EwUiPrimitives.SetPill(_busPill, _busPillText, busLabel,
                            st.LiveQuietJamming ? EwPillTone.Ok : (st.BusClass == AirframeEwBusClass.HeavyApuBus ? EwPillTone.Cyan : EwPillTone.Warn));

                        if (st.LiveBankRollDeg <= 35f || st.LiveBankMaskMult >= 0.98f)
                        {
                            EwUiPrimitives.SetPill(_bankPill, _bankPillText, st.LiveBankRollDeg <= 35f ? "LVL" : $"BNK {st.LiveBankRollDeg:0}°", EwPillTone.Neutral);
                        }
                        else
                        {
                            float maskDb = 10f * (float)Math.Log10(Math.Max(0.01f, st.LiveBankMaskMult));
                            EwUiPrimitives.SetPill(_bankPill, _bankPillText, $"BNK {maskDb:0}dB",
                                st.LiveBankMaskMult < 0.70f ? EwPillTone.Bad : EwPillTone.Warn);
                        }

                        float fuelPct = (st.LiveFuelDragMult - 1f) * 100f;
                        string altStr = st.LiveAltCoolPct >= 0f ? $"+{st.LiveAltCoolPct:0}%" : $"{st.LiveAltCoolPct:0}%";
                        string telemTip = $"RAT {ratPct:0}% ({ac._velocityInKnots:0} kt) · Fuel drag +{fuelPct:0}% · Alt cool {altStr}\n" +
                                          $"Bus: {busLabel} · Bank {st.LiveBankRollDeg:0}° (×{st.LiveBankMaskMult:0.00})";
                        if (!string.Equals(_lastAirTelemTip, telemTip, StringComparison.Ordinal))
                        {
                            _lastAirTelemTip = telemTip;
                            _airTelemTipBody.Text = telemTip;
                        }
                    }
                    else
                    {
                        SetVisibility(_ratPill, Visibility.Collapsed);
                        SetVisibility(_busPill, Visibility.Collapsed);
                        SetVisibility(_bankPill, Visibility.Collapsed);
                        const string shipTip = "Escort cover bubble protects ships inside the jammer mainlobe/sidelobe geometry. THR lists active hostile radar bands.";
                        if (!string.Equals(_lastAirTelemTip, shipTip, StringComparison.Ordinal))
                        {
                            _lastAirTelemTip = shipTip;
                            _airTelemTipBody.Text = shipTip;
                        }
                    }
                }
            }

            if (_hasDefensiveEcm)
            {
                ECMParameters dep = _primaryDefensiveEcm._ecm._ep;
                CachedEcmMeta dMeta = EwUnitStateManager.GetOrCreateEcmMeta(dep);
                EcmArchitecture dArch = dMeta != null ? dMeta.Profile.Architecture : EcmArchitecture.Deceptive;
                int dSim = dMeta != null ? dMeta.Profile.SimultaneousBands : 1;
                int defaultCap = AirborneAnd3DEwMath.ComputeDecmChannelCapacity(dArch, dSim);
                EwTerminalState.GetUnitDecmChannelStatus(_unit.UniqueID, GameTime.missionElapsedTime, out int activeM, out int cap, out bool sat);
                int showCap = activeM > 0 ? cap : defaultCap;

                string salvoTxt = sat ? $"{activeM}/{showCap} SAT" : (activeM > 0 ? $"{activeM}/{showCap} TRK" : $"0/{showCap} RDY");
                EwUiPrimitives.SetPill(_decmSalvoPill, _decmSalvoPillText, salvoTxt,
                    sat ? EwPillTone.Warn : (activeM > 0 ? EwPillTone.Ok : EwPillTone.Neutral));

                if (emcon)
                    EwUiPrimitives.SetPill(_decmStatePill, _decmStatePillText, "EMCON", EwPillTone.Warn);
                else if (EwUnitStateManager.IsSensorEffectivelyOn(_primaryDefensiveEcm))
                    EwUiPrimitives.SetPill(_decmStatePill, _decmStatePillText, "ACTIVE", EwPillTone.Purple);
                else
                    EwUiPrimitives.SetPill(_decmStatePill, _decmStatePillText, "STBY", EwPillTone.Ok);

                if (!_hasOffensiveEcm)
                    EwUiPrimitives.SetPill(_jamStatusPill, _jamStatusPillText, emcon ? "EMCON" : "DECM", emcon ? EwPillTone.Warn : EwPillTone.Purple);
            }
        }

        private void SetJammerMode(JammerEnergyMode mode)
        {
            if (_unit == null) return;
            EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.JammerFocusAndMode);
            EwUnitStateManager.SetPerUnitJammerOverride(_unit, mode);
            TriggerImmediateRefresh();
        }

        private void SetFocusBand(JammerFocusBand band)
        {
            if (_unit == null) return;
            EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.JammerFocusAndMode);
            EwUnitStateManager.SetPerUnitJammerFocusBand(_unit, band);
            TriggerImmediateRefresh();
        }

        private void SetPodStrategy(AirbornePodStrategy strategy)
        {
            if (_unit == null) return;
            EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.PodStrategy);
            EwUnitStateManager.SetPerUnitPodStrategy(_unit, strategy);
            TriggerImmediateRefresh();
        }

        private void SetEaMode(AirborneEaMode mode)
        {
            if (_unit == null) return;
            EwUnitStateManager.SetUnitEaMode(_unit, mode);
            TriggerImmediateRefresh();
        }

        // =====================================================================
        // SECTION 4: RADAR & EMCON CARD
        // =====================================================================

        private Border BuildRadarCard(
            out Border jamLossPill, out TextBlock jamLossPillText, out TextBlock jamLossTipBody,
            out Border dlPill, out TextBlock dlPillText, out TextBlock dlTipTitle, out TextBlock dlTipBody,
            out Border c2VictimBanner, out TextBlock c2VictimText, out TextBlock c2VictimTipBody,
            out Grid corrBar, out Border corrFill, out Border corrLoss, out TextBlock corrText,
            out Grid flankBar, out Border flankFill, out Border flankLoss, out TextBlock flankText,
            out Grid esmBar, out Border esmFill, out Border esmLoss, out TextBlock esmText,
            out Border busCapPill, out TextBlock busCapPillText,
            out Button btnEmcon, out Button btnAir, out TextBlock btnAirLabel, out Button btnSurf, out TextBlock btnSurfLabel,
            out Button btnRelay, out TextBlock btnRelayLabel, out TextBlock relayTipTitle, out TextBlock relayTipBody,
            out Button btnLpi, out Button btnBal, out Button btnBurn,
            out Border crewStatusPill, out TextBlock crewStatusPillText,
            out Border emittersDivider, out WrapPanel emittersWrap)
        {
            Border card = EwUiPrimitives.MakeCard("RADAR & EMCON", EwIconKind.Radar, out StackPanel hdrRight, out StackPanel body);

            jamLossPill = EwUiPrimitives.MakePill("CLEAR", EwPillTone.Ok);
            jamLossPillText = (TextBlock)jamLossPill.Child;
            jamLossPill.Margin = new Thickness(0f, 0f, 4f, 0f);
            AttachDynamicTooltip(jamLossPill, out TextBlock jamLossTipTitle, out jamLossTipBody);
            jamLossTipTitle.Text = "Live Spectrum Status";
            hdrRight.Children.Add(jamLossPill);

            dlPill = EwUiPrimitives.MakePill("DL --", EwPillTone.Neutral);
            dlPillText = (TextBlock)dlPill.Child;
            AttachDynamicTooltip(dlPill, out dlTipTitle, out dlTipBody);
            dlTipTitle.Text = "Datalink / CEC Peers";
            hdrRight.Children.Add(dlPill);

            // C2 victim banner (hidden unless enemy C2 jamming is affecting this unit)
            c2VictimText = new TextBlock
            {
                Foreground = EwTheme.SandText,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold
            };
            c2VictimBanner = new Border
            {
                Background = EwTheme.SandActive,
                BorderBrush = EwTheme.SandBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(6f, 3f, 6f, 3f),
                Margin = new Thickness(0f, 0f, 0f, 5f),
                Visibility = Visibility.Collapsed,
                Child = c2VictimText
            };
            AttachDynamicTooltip(c2VictimBanner, out TextBlock c2TipTitle, out c2VictimTipBody);
            c2TipTitle.Text = "Incoming C2 Disruption";
            body.Children.Add(c2VictimBanner);

            // 3-bar Corridor / Flank / ESM Risk impact readout
            var barsGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            UIElement cEl = MakeCompactBar("CORR", out corrBar, out corrFill, out corrLoss, out corrText);
            UIElement fEl = MakeCompactBar("FLANK", out flankBar, out flankFill, out flankLoss, out flankText);
            UIElement eEl = MakeCompactBar("ESM", out esmBar, out esmFill, out esmLoss, out esmText);
            Grid.SetColumn(cEl, 0);
            Grid.SetColumn(fEl, 2);
            Grid.SetColumn(eEl, 4);
            barsGrid.Children.Add(cEl);
            barsGrid.Children.Add(fEl);
            barsGrid.Children.Add(eEl);
            body.Children.Add(barsGrid);

            busCapPill = EwUiPrimitives.MakePill("BUS CAP: BURN → BAL", EwPillTone.Warn);
            busCapPillText = (TextBlock)busCapPill.Child;
            busCapPill.Margin = new Thickness(0f, 0f, 0f, 5f);
            busCapPill.HorizontalAlignment = HorizontalAlignment.Left;
            busCapPill.Visibility = Visibility.Collapsed;
            EwUiPrimitives.AttachTooltip(busCapPill, "Shared Electrical Bus", "Burn-Through is capped at Balanced while jamming pods are active on a shared airframe bus.");
            body.Children.Add(busCapPill);

            // Quick mode row 1: EMCON | AIR | SURF | RLY
            var powerRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 4f) };
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            powerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            btnEmcon = EwUiPrimitives.MakeButton("EMCON", EwIconKind.Power, () =>
            {
                if (_unit != null) { EwUnitStateManager.ToggleUnitEmcon(_unit); TriggerImmediateRefresh(); }
            }, "EMCON (Emission Control)", "Toggles all radars, jammers, and covert relay OFF on this unit, or restores them.");
            Grid.SetColumn(btnEmcon, 0);
            powerRow.Children.Add(btnEmcon);

            btnAir = EwUiPrimitives.MakeButton("AIR", null, () =>
            {
                if (_unit != null) { EwUnitStateManager.ToggleUnitAirSearchRadars(_unit); TriggerImmediateRefresh(); }
            }, "Air Search Radars", "Toggles all air-search radars ON or OFF together.");
            ExtractButtonParts(btnAir, out btnAirLabel, out _);
            Grid.SetColumn(btnAir, 2);
            powerRow.Children.Add(btnAir);

            btnSurf = EwUiPrimitives.MakeButton("SURF", null, () =>
            {
                if (_unit != null) { EwUnitStateManager.ToggleUnitSurfaceSearchRadars(_unit); TriggerImmediateRefresh(); }
            }, "Surface Search Radars", "Toggles all surface-search radars ON or OFF together.");
            ExtractButtonParts(btnSurf, out btnSurfLabel, out _);
            Grid.SetColumn(btnSurf, 4);
            powerRow.Children.Add(btnSurf);

            btnRelay = EwUiPrimitives.MakeButton("RLY", null, () =>
            {
                if (_unit != null) { EwDatalinkRelayManager.ToggleCommsRelay(_unit); TriggerImmediateRefresh(); }
            }, null, null);
            ExtractButtonParts(btnRelay, out btnRelayLabel, out _);
            AttachDynamicTooltip(btnRelay, out relayTipTitle, out relayTipBody);
            Grid.SetColumn(btnRelay, 6);
            powerRow.Children.Add(btnRelay);
            body.Children.Add(powerRow);

            // Quick mode row 2: LPI | BAL | BURN + AUTO/MAN pill
            var postureRow = new Grid();
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5f, GridUnitType.Pixel) });
            postureRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            btnLpi = EwUiPrimitives.MakeButton("LPI", null, () => SetRadarMode(RadarEnergyMode.Lpi),
                "Stealth Emissions (LPI)", "Reduces transmitter power to shrink enemy ESM detection range at the cost of shorter burn-through against jamming.");
            Grid.SetColumn(btnLpi, 0);
            postureRow.Children.Add(btnLpi);

            btnBal = EwUiPrimitives.MakeButton("BAL", null, () => SetRadarMode(RadarEnergyMode.Balanced),
                "Balanced 360°", "Standard full-coverage radar search posture.");
            Grid.SetColumn(btnBal, 2);
            postureRow.Children.Add(btnBal);

            btnBurn = EwUiPrimitives.MakeButton("BURN", null, () => SetRadarMode(RadarEnergyMode.BurnThrough),
                "Burn-Through", "Focuses array energy into jammed corridors (+34% range) at the cost of flank coverage loss and higher enemy ESM risk.");
            Grid.SetColumn(btnBurn, 4);
            postureRow.Children.Add(btnBurn);

            crewStatusPill = EwUiPrimitives.MakePill("MAN", EwPillTone.Neutral);
            crewStatusPillText = (TextBlock)crewStatusPill.Child;
            EwUiPrimitives.AttachTooltip(crewStatusPill, "Control Mode", "AUTO = Auto-EW Crew actively manages radar posture. MAN = Manual player control or locked knob.");
            Grid.SetColumn(crewStatusPill, 6);
            postureRow.Children.Add(crewStatusPill);
            body.Children.Add(postureRow);

            // Individual emitter ON/OFF chips
            emittersDivider = new Border
            {
                Height = 1f,
                Background = EwTheme.BorderDim,
                Margin = new Thickness(0f, 6f, 0f, 5f),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(emittersDivider);

            emittersWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            body.Children.Add(emittersWrap);

            return card;
        }

        private void RebuildEmitterChips()
        {
            _emitterEntries.Clear();
            _seenSensors.Clear();
            _emittersWrap.Children.Clear();

            if (_unit?._obp == null)
            {
                SetVisibility(_emittersDivider, Visibility.Collapsed);
                return;
            }

            AddEmitterChips(_unit._obp._searchRadarSystems, isJammer: false);
            AddEmitterChips(_unit._obp._ecmSystems, isJammer: true);

            SetVisibility(_emittersDivider, _emitterEntries.Count > 0 ? Visibility.Visible : Visibility.Collapsed);
        }

        private void AddEmitterChips<T>(List<T> list, bool isJammer) where T : SensorSystem
        {
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                T sys = list[i];
                if (sys == null || sys.IsDestroyed || !_seenSensors.Add(sys))
                    continue;

                if (!isJammer && sys is SensorSystemRadar pdCheck && EwUnitStateManager.IsPointDefenseRadar(_unit, pdCheck))
                    continue;

                string fullName = sys.DisplayName.Value ?? sys._systemName ?? "Sensor";
                string shortLabel = fullName.Length > 12 ? fullName.Substring(0, 12) : fullName;
                string tag = "ECM";
                string tipBody = "Click to toggle this emitter ON/OFF.";

                if (isJammer && sys is SensorSystemECM ecm)
                {
                    ECMParameters ep = ecm._ecm?._ep;
                    if (ep == null)
                        continue;
                    int bands = ep._frequencies != null ? ep._frequencies.Count : 0;
                    if (ep._type == ECMParameters.ECMType.Defensive && !ep.CanNoiseJam)
                    {
                        tag = "DECM";
                        tipBody = $"Defensive deception jammer ({ep._jamChance * 100f:0}% · {bands} band(s)). Auto-triggers outside EMCON. Click to toggle.";
                    }
                    else if (ep._type == ECMParameters.ECMType.Defensive)
                    {
                        tag = "SSJ";
                        tipBody = $"Self-screening/defensive jammer ({ep._noiseJamPower:0.#} kW · {ep._jamChance * 100f:0}%). Click to toggle.";
                    }
                    else
                    {
                        tag = "OECM";
                        tipBody = $"Offensive jammer ({ep._peakPower:0.#} kW · {bands} band(s)). Click to toggle.";
                    }
                }
                else if (!isJammer && sys is SensorSystemRadar r && r._radar?._rp != null)
                {
                    RadarParameters rp = r._radar._rp;
                    tag = rp._role == RadarParameters.Role.Surface ? "SRF" : "AIR";
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, r._type == SensorSystemRadar.RadarType.Targeting);
                    string tier = meta != null ? meta.Profile.Tier.ToString() : "Radar";
                    tipBody = $"{tier} · {rp._frequency} · Max {rp._maxRange * UnityToNmi:0} nm. Click to toggle ON/OFF.";
                }

                var dot = new Border
                {
                    Width = 5f,
                    Height = 5f,
                    CornerRadius = new CornerRadius(2.5f),
                    Margin = new Thickness(0f, 0f, 4f, 0f),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var label = new TextBlock
                {
                    Text = $"{shortLabel} [{tag}]",
                    FontSize = 9.5f,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var stack = new StackPanel { Orientation = Orientation.Horizontal };
                stack.Children.Add(dot);
                stack.Children.Add(label);

                SensorSystem captured = sys;
                var btn = new Button
                {
                    Content = stack,
                    BorderThickness = new Thickness(1f),
                    Padding = new Thickness(5f, 2f, 5f, 2f),
                    Margin = new Thickness(0f, 0f, 3f, 3f),
                    Focusable = false
                };
                btn.Click += (s, e) =>
                {
                    if (_unit != null && captured != null && !captured.IsDestroyed)
                    {
                        EwUnitStateManager.ToggleSingleSensor(_unit, captured);
                        TriggerImmediateRefresh();
                    }
                };
                EwUiPrimitives.AttachTooltip(btn, fullName, tipBody);

                _emitterEntries.Add(new EmitterChipEntry
                {
                    Sensor = captured,
                    IsJammer = isJammer,
                    Button = btn,
                    Dot = dot,
                    Label = label
                });
                _emittersWrap.Children.Add(btn);
            }
        }

        private void RefreshRadarCard()
        {
            bool show = _hasRadars || _hasRelay || _hasDatalink;
            SetVisibility(_radarCard, show ? Visibility.Visible : Visibility.Collapsed);
            if (!show)
                return;

            // Live jamming loss pill (live sources only!)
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

            string lossTip;
            if (jammed)
            {
                int trueBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(jamBrg, _unit.Position.Value)) % 360;
                EwUiPrimitives.SetPill(_jamLossPill, _jamLossPillText, $"-{corrLossPct:0}%", EwPillTone.Bad);
                lossTip = jamElevDeg >= 3.0f
                    ? $"Hostile jamming @ {trueBrg:000}° ({jamCount} active, {jamElevDeg:0}° elev)\nCorridor loss: -{corrLossPct:0}% · Look-under loss: -{lookUnderLossPct:0}%"
                    : $"Hostile jamming @ {trueBrg:000}° ({jamCount} active)\nCorridor loss: -{corrLossPct:0}%";
            }
            else if (hasEmi)
            {
                int trueEmiBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(emiBrg, _unit.Position.Value)) % 360;
                EwUiPrimitives.SetPill(_jamLossPill, _jamLossPillText, $"EMI -{emiLoss:0}%", EwPillTone.Warn);
                lossTip = $"Friendly EMI @ {trueEmiBrg:000}°: {emiSrc} → {emiRadar} (-{emiLoss:0}%, {emiDistNm:0.0} nm)";
            }
            else
            {
                EwUiPrimitives.SetPill(_jamLossPill, _jamLossPillText, "CLEAR", EwPillTone.Ok);
                lossTip = "No live hostile jamming or friendly EMI affecting active radars.";
            }
            if (!string.Equals(_lastJamLossTip, lossTip, StringComparison.Ordinal))
            {
                _lastJamLossTip = lossTip;
                _jamLossTipBody.Text = lossTip;
            }

            // Peer datalink pill + tooltip
            RefreshDatalinkPill();

            // C2 victim disruption banner
            if (EwC2AttackManager.TryGetVictimState(_unit, out var c2Snap))
            {
                SetVisibility(_c2VictimBanner, Visibility.Visible);
                _c2VictimBanner.Background = c2Snap.LocalPlotOnly ? EwTheme.RedBg : EwTheme.SandActive;
                _c2VictimBanner.BorderBrush = c2Snap.LocalPlotOnly ? EwTheme.RedFg : EwTheme.SandBorder;
                _c2VictimText.Foreground = c2Snap.LocalPlotOnly ? EwTheme.RedFg : EwTheme.SandText;
                SetText(_c2VictimText, c2Snap.RelayRelievedIsolation
                    ? $"C2 DISRUPTED · {c2Snap.Level} (RLY)"
                    : $"C2 DISRUPTED · {c2Snap.Level}");
                bool enabled = ReactionTime.EnabledFor(_unit);
                bool local = enabled && c2Snap.LocalPlotOnly && ReactionTime.OrientActive(_unit);
                string c2Tip = enabled
                    ? $"Orient ×{c2Snap.OrientMult:0.00} · Acq ×{C2AttackMath.ComputeAcquisitionMultiplier(c2Snap.C2Load, false):0.00}\nLocal plot: {(local ? "forced" : "normal")} · Deconflict: {(c2Snap.NoDeconflict ? "blocked" : "normal")}"
                    : "Reaction time disabled by difficulty setting.";
                if (c2Snap.RelayRelievedIsolation)
                    c2Tip += $"\nNetwork link via {c2Snap.ReliefRelayName}";
                _c2VictimTipBody.Text = c2Tip;
            }
            else
            {
                SetVisibility(_c2VictimBanner, Visibility.Collapsed);
            }

            // 3-bar Corridor / Flank / ESM Risk readout
            float activeRangeNm = GetActiveSearchRangeNm(_unit, out bool anyActiveSteer, out SensorSystemRadar activeSearch, out RadarEwProfile activeProfile);
            RadarEnergyMode effMode = anyActiveSteer
                ? EwUnitStateManager.GetEffectiveRadarMode(_unit, activeSearch, in activeProfile)
                : RadarEnergyMode.Balanced;

            if (activeRangeNm <= 0.5f)
            {
                SetBarRatio(_corrBar, _corrFill, 0f, EwTheme.BorderPrimary);
                SetText(_corrText, "OFF");
                SetBarRatio(_flankBar, _flankFill, 0f, EwTheme.BorderPrimary);
                SetText(_flankText, "OFF");
                SetBarRatio(_esmBar, _esmFill, 0f, EwTheme.GreenFg);
                SetText(_esmText, "0nm");
                SetVisibility(_busCapPill, Visibility.Collapsed);
            }
            else
            {
                EwPhysicsMath.ComputeRadarModeFactors(effMode, in activeProfile, targetInJamCorridor: true, out _, out _, out float esmMult);
                EwPhysicsMath.ComputeRadarModeFactors(effMode, in activeProfile, targetInJamCorridor: false, out _, out float flankMult, out _);

                bool liveEmiActive = EwUnitStateManager.EvaluateLiveFriendlyEmi(
                    _unit, out _, out _, out _, out _, out float liveEmiLossPct, onlyRadar: activeSearch);
                bool liveJamActive = EwUnitStateManager.EvaluateLiveIncomingJammers(
                    _unit, activeSearch, in activeProfile, out _, out _, out _, out _, out float liveCorrLossPct);

                float effLossPct = liveJamActive
                    ? Math.Max(liveCorrLossPct, liveEmiActive ? liveEmiLossPct : 0f)
                    : (liveEmiActive ? liveEmiLossPct : 0f);

                float corrNm;
                if (liveJamActive || liveEmiActive)
                    corrNm = Math.Max(4f, activeRangeNm * (1f - effLossPct / 100f));
                else
                {
                    float baseCorr = activeRangeNm * 0.35f;
                    corrNm = effMode == RadarEnergyMode.BurnThrough
                        ? Math.Min(activeRangeNm, baseCorr * 1.34f)
                        : (effMode == RadarEnergyMode.Lpi ? Math.Min(activeRangeNm, baseCorr * 0.78f) : baseCorr);
                }

                float flankNm = activeRangeNm * flankMult;
                float esmBaseNm = activeRangeNm * 1.35f;
                float esmNm = esmBaseNm * (float)Math.Sqrt(Math.Max(0.05f, esmMult));
                float esmGrowthPct = (float)((Math.Sqrt(Math.Max(0.05f, esmMult)) - 1.0) * 100.0);

                SetBarRatio(_corrBar, _corrFill, corrNm / Math.Max(1f, activeRangeNm),
                    effMode == RadarEnergyMode.BurnThrough ? EwTheme.SandActive : EwTheme.CyanFg);
                SetText(_corrText, $"{corrNm:0}nm");

                SetBarRatio(_flankBar, _flankFill, flankMult,
                    effMode == RadarEnergyMode.BurnThrough ? EwTheme.RedFg : EwTheme.CyanFg);
                SetText(_flankText, $"{flankMult * 100f:0}%");

                SetBarRatio(_esmBar, _esmFill, esmNm / Math.Max(1f, esmBaseNm * 1.75f),
                    effMode == RadarEnergyMode.BurnThrough ? EwTheme.RedFg : (effMode == RadarEnergyMode.Lpi ? EwTheme.GreenFg : EwTheme.SandActive));
                SetText(_esmText, esmGrowthPct > 1f ? $"+{esmGrowthPct:0}%" : (esmGrowthPct < -1f ? $"{esmGrowthPct:0}%" : "100%"));

                SetVisibility(_busCapPill, EwUnitStateManager.IsRadarBurnThroughCappedByJamBus(_unit) ? Visibility.Visible : Visibility.Collapsed);
            }

            // Quick mode row 1: EMCON | AIR | SURF | RLY
            bool emconOn = EwUnitStateManager.IsUnitEmconCommanded(_unit);
            EwUiPrimitives.SetButtonState(_btnEmcon, emconOn ? EwButtonTone.SandActive : EwButtonTone.Inactive);

            bool airOn = HasAnyActiveNonPdRadar(_unit, _unit._obp?._airSearchRadars);
            SetText(_btnAirLabel, _hasAirRadars ? (airOn ? "AIR ●" : "AIR") : "AIR --");
            _btnAir.IsEnabled = _hasAirRadars;
            _btnAir.Opacity = _hasAirRadars ? 1f : 0.4f;
            EwUiPrimitives.SetButtonState(_btnAir, (_hasAirRadars && airOn) ? EwButtonTone.Cyan : EwButtonTone.Inactive, _btnAirLabel);

            bool surfOn = HasAnyActiveNonPdRadar(_unit, _unit._obp?._surfaceSearchRadars);
            SetText(_btnSurfLabel, _hasSurfRadars ? (surfOn ? "SRF ●" : "SRF") : "SRF --");
            _btnSurf.IsEnabled = _hasSurfRadars;
            _btnSurf.Opacity = _hasSurfRadars ? 1f : 0.4f;
            EwUiPrimitives.SetButtonState(_btnSurf, (_hasSurfRadars && surfOn) ? EwButtonTone.Cyan : EwButtonTone.Inactive, _btnSurfLabel);

            SetVisibility(_btnRelay, _hasRelay ? Visibility.Visible : Visibility.Collapsed);
            if (_hasRelay)
            {
                bool damaged = SPEAR.CEC.CecPlugin.IsLoaded && SPEAR.CEC.CecModuleSimulation.BlocksSender(_unit);
                bool relayEmcon = EwDatalinkRelayManager.IsRelayMutedByEmcon(_unit);
                bool manualOff = EwDatalinkRelayManager.IsManualRelayDisabled(_unit);
                EwDatalinkRelayManager.TryGetRelayHubStatus(_unit, out var hub);
                int links = (damaged || relayEmcon || manualOff) ? 0 : (hub.ActivePeerCount + hub.ActiveUplinkCount);
                string rLbl = damaged ? "RLY DMG" : (relayEmcon ? "RLY EMC" : (manualOff ? "RLY OFF" : $"RLY {links}/{_relayMaxLinks}"));
                SetText(_btnRelayLabel, rLbl);
                EwButtonTone rTone = (damaged || relayEmcon) ? EwButtonTone.SandActive : (manualOff ? EwButtonTone.Inactive : (links > 0 ? EwButtonTone.Cyan : EwButtonTone.Inactive));
                EwUiPrimitives.SetButtonState(_btnRelay, rTone, _btnRelayLabel);

                if (links != _lastRelayLinks)
                {
                    _lastRelayLinks = links;
                    string tierName = _relayMaxLinks == 10 ? "Tier A · Air Gateway" : (_relayMaxLinks == 6 ? "Tier B · Surface Ship" : "Tier C · Aircraft");
                    _relayTipTitle.Text = $"Covert Relay · {tierName}";
                    _relayTipBody.Text = $"{links}/{_relayMaxLinks} slots active. Forwarding works radar-silent without turning radars ON. EMCON mutes relay.";
                }
            }

            // Quick mode row 2: LPI | BAL | BURN + AUTO/MAN pill
            bool busCapped = EwUnitStateManager.IsRadarBurnThroughCappedByJamBus(_unit);
            RadarEnergyMode unitEff = _anySteerable
                ? EwUnitStateManager.GetEffectiveRadarMode(_unit, _primarySearchRadar, in _primaryProfile)
                : RadarEnergyMode.Balanced;

            _btnLpi.IsEnabled = _anySteerable;
            _btnLpi.Opacity = _anySteerable ? 1f : 0.4f;
            _btnBal.IsEnabled = true;
            _btnBal.Opacity = 1f;
            _btnBurn.IsEnabled = _anySteerable && !busCapped;
            _btnBurn.Opacity = (_anySteerable && !busCapped) ? 1f : 0.4f;

            EwUiPrimitives.SetButtonState(_btnLpi, unitEff == RadarEnergyMode.Lpi ? EwButtonTone.Green : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_btnBal, unitEff == RadarEnergyMode.Balanced ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_btnBurn, unitEff == RadarEnergyMode.BurnThrough ? EwButtonTone.Red : EwButtonTone.Inactive);

            AutoCrewUnitView radarCrewView = default;
            bool crewActive = EwConfig.EnableAutoEwCrew && EwAutoCrewManager.TryGetUnitView(_unit, out radarCrewView) && radarCrewView.Enabled;
            bool radarLocked = crewActive && (radarCrewView.LockedKnobs & AutoEwKnob.RadarPosture) != 0;
            if (crewActive && !radarLocked)
                EwUiPrimitives.SetPill(_crewStatusPill, _crewStatusPillText, "AUTO", EwPillTone.Ok);
            else if (crewActive && radarLocked)
                EwUiPrimitives.SetPill(_crewStatusPill, _crewStatusPillText, "LOCK", EwPillTone.Cyan);
            else
                EwUiPrimitives.SetPill(_crewStatusPill, _crewStatusPillText, "MAN", EwPillTone.Neutral);

            // Individual emitter chips
            for (int i = 0; i < _emitterEntries.Count; i++)
            {
                EmitterChipEntry entry = _emitterEntries[i];
                if (entry.Sensor == null || entry.Sensor.IsDestroyed)
                {
                    SetVisibility(entry.Button, Visibility.Collapsed);
                    continue;
                }
                bool on = EwUnitStateManager.IsSensorCommandedOn(entry.Sensor) &&
                          !(entry.Sensor is SensorSystemECM ecmChip && CarrierLaunchStandby.IsSilent(ecmChip));
                if (!entry.LastValid || entry.LastOn != on)
                {
                    entry.LastValid = true;
                    entry.LastOn = on;
                    entry.Dot.Background = on ? (entry.IsJammer ? EwTheme.PurpleFg : EwTheme.GreenFg) : EwTheme.TextMuted;
                    entry.Button.Background = on ? EwTheme.CardBg : EwTheme.BtnInactive;
                    entry.Button.BorderBrush = on ? (entry.IsJammer ? EwTheme.PurpleFg : EwTheme.CyanFg) : EwTheme.BorderPrimary;
                    entry.Label.Foreground = on ? EwTheme.TextLight : EwTheme.TextMuted;
                    entry.Button.Opacity = on ? 1f : 0.65f;
                }
            }
        }

        private void RefreshDatalinkPill()
        {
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

            bool available = EwDatalinkManager.CanEvaluatePeerStatus(_unit);
            bool simulatedOutage = SPEAR.CEC.CecPlugin.IsLoaded && SPEAR.CEC.CecModuleSimulation.IsOffline(_unit);
            bool noTactical = false;
            if (SPEAR.CEC.CecPlugin.IsLoaded)
            {
                var cecProf = SPEAR.CEC.CecCapability.GetPlatformProfile(_unit);
                noTactical = cecProf.CecTier == SPEAR.CEC.CecTier.Tier0 || cecProf.Datalinks == SPEAR.CEC.DatalinkStandard.None;
            }

            int relayedPeers = 0;
            int relayedUplinks = 0;
            for (int i = 0; i < _dlPeerScratch.Count; i++)
                if (_dlPeerScratch[i].IsRelayed) relayedPeers++;
            for (int i = 0; i < _dlUplinkScratch.Count; i++)
                if (_dlUplinkScratch[i].Relayed) relayedUplinks++;

            if (simulatedOutage)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, "CEC OFF", EwPillTone.Warn);
            else if (noTactical && dlUplinks == 0)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, "DL --", EwPillTone.Neutral);
            else if (!available)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, "DL --", EwPillTone.Neutral);
            else if (dlTier1Jammed > 0 || dlJamPeers > 0)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, $"DL {dlJamPeers}/{dlTotalPeers}!", EwPillTone.Bad);
            else if (relayedPeers + relayedUplinks > 0)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, $"RLY {relayedPeers + relayedUplinks}", EwPillTone.Cyan);
            else if (dlUplinks > 0)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, $"UP {dlUplinks}!", EwPillTone.Warn);
            else if (dlTotalPeers > 0)
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, $"DL {dlTotalPeers}", EwPillTone.Ok);
            else
                EwUiPrimitives.SetPill(_dlPill, _dlPillText, "DL 0", EwPillTone.Neutral);

            // Build concise direct + 1-hop relayed peer tooltip
            string unitName = !string.IsNullOrEmpty(_unit.DisplayNameShort) ? _unit.DisplayNameShort : _unit.name;
            string nextTitle = simulatedOutage ? $"CEC Offline — {unitName}" : $"Datalink Peers — {unitName}";
            if (!string.Equals(_lastDlTipTitle, nextTitle, StringComparison.Ordinal))
            {
                _lastDlTipTitle = nextTitle;
                _dlTipTitle.Text = nextTitle;
            }

            if (_dlPeerScratch.Count > 1)
                _dlPeerScratch.Sort(PeerLinkSortComparison);

            _dlTipSb.Clear();
            int shown = 0;
            for (int i = 0; i < _dlPeerScratch.Count; i++)
            {
                LivePeerLinkRecord rec = _dlPeerScratch[i];
                if (rec.Jammed || rec.IsRelayed)
                    continue;
                if (++shown <= MaxDatalinkPeerLines)
                {
                    if (_dlTipSb.Length > 0) _dlTipSb.Append('\n');
                    _dlTipSb.Append("● ").Append(rec.PeerName).Append(" [")
                        .Append(EwDatalinkManager.FormatDatalinkStandardName(rec.LinkFlags, rec.Tier)).Append("] OK");
                }
            }
            for (int i = 0; i < _dlPeerScratch.Count; i++)
            {
                LivePeerLinkRecord rec = _dlPeerScratch[i];
                if (!rec.IsRelayed)
                    continue;
                if (++shown <= MaxDatalinkPeerLines * 2)
                {
                    if (_dlTipSb.Length > 0) _dlTipSb.Append('\n');
                    _dlTipSb.Append("⇄ ").Append(rec.PeerName).Append(" via ").Append(rec.RelayName)
                        .Append(rec.RelayKind == RelayReason.AntiJam ? " (AJ)" : " (OTH)");
                }
            }
            for (int i = 0; i < _dlPeerScratch.Count; i++)
            {
                LivePeerLinkRecord rec = _dlPeerScratch[i];
                if (!rec.Jammed)
                    continue;
                if (++shown <= MaxDatalinkPeerLines * 3)
                {
                    if (_dlTipSb.Length > 0) _dlTipSb.Append('\n');
                    _dlTipSb.Append("✕ ").Append(rec.PeerName).Append(" JAMMED");
                }
            }
            int upShown = 0;
            for (int i = 0; i < _dlUplinkScratch.Count && upShown < MaxDatalinkUplinkLines; i++)
            {
                LiveUplinkSummary up = _dlUplinkScratch[i];
                if (_dlTipSb.Length > 0) _dlTipSb.Append('\n');
                _dlTipSb.Append("• ").Append(up.AmmoName)
                    .Append(up.Relayed ? $" via {up.RelayName}" : (up.Dropped ? " dropped" : " degraded"));
                upShown++;
            }
            if (_dlTipSb.Length == 0)
            {
                _dlTipSb.Append(simulatedOutage
                    ? "Simulated CEC outage (radar damage)."
                    : (available ? "No peers evaluated." : "EW datalink assessment unavailable."));
            }

            string nextBody = _dlTipSb.ToString();
            if (!string.Equals(_lastDlTipBody, nextBody, StringComparison.Ordinal))
            {
                _lastDlTipBody = nextBody;
                _dlTipBody.Text = nextBody;
            }
        }

        private void SetRadarMode(RadarEnergyMode mode)
        {
            if (_unit == null || !_anySteerable)
                return;
            EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.RadarPosture);
            EwUnitStateManager.SetAllUnitRadarsOverride(_unit, mode);
            TriggerImmediateRefresh();
        }

        // =====================================================================
        // SECTION 5: DEFENSE & PASSIVE ESM CARD
        // =====================================================================

        private Border BuildDefenseCard(
            out FrameworkElement counterArmRow, out Button carmGrpBtn, out Button carmOffBtn, out Button carmShutoffBtn, out Button carmBlinkBtn,
            out Border carmPhasePill, out TextBlock carmPhasePillText, out TextBlock carmTipBody,
            out FrameworkElement esmRow, out Button esmThreatBtn, out TextBlock esmThreatLabel, out TextBlock esmThreatTipBody,
            out Button lookThroughBtn, out TextBlock lookThroughLabel)
        {
            Border card = EwUiPrimitives.MakeCard("DEFENSE & ESM", EwIconKind.Shield, out _, out StackPanel body);

            // Counter-ARM row
            var carmStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            var carmHdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            carmHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            carmHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            carmHdr.Children.Add(MakeMicroLabel("COUNTER-ARM"));
            carmPhasePill = EwUiPrimitives.MakePill("OFF", EwPillTone.Neutral);
            carmPhasePillText = (TextBlock)carmPhasePill.Child;
            AttachDynamicTooltip(carmPhasePill, out TextBlock carmTipTitle, out carmTipBody);
            carmTipTitle.Text = "Counter-ARM Status";
            Grid.SetColumn(carmPhasePill, 1);
            carmHdr.Children.Add(carmPhasePill);
            carmStack.Children.Add(carmHdr);

            var carmBtns = new Grid();
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2f, GridUnitType.Pixel) });
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2f, GridUnitType.Pixel) });
            carmBtns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            carmGrpBtn = EwUiPrimitives.MakeButton("GRP", null, () =>
            {
                if (_unit != null) { EwCounterArmManager.SetGroupMode(_unit, EwCounterArmManager.GetMode(_unit)); TriggerImmediateRefresh(); }
            }, "Apply Nearby", "Applies this site's Counter-ARM mode to allied SAM sites and ground radars in the same formation or within 8 nmi.");
            Grid.SetColumn(carmGrpBtn, 0);
            carmBtns.Children.Add(carmGrpBtn);

            carmOffBtn = EwUiPrimitives.MakeButton("Off", null, () => SetCounterArmMode(CounterArmMode.Off),
                "Counter-ARM: Off", "Manual radar control only; no automatic ARM shutdown.");
            Grid.SetColumn(carmOffBtn, 2);
            carmBtns.Children.Add(carmOffBtn);

            carmShutoffBtn = EwUiPrimitives.MakeButton("Shutoff", null, () => SetCounterArmMode(CounterArmMode.AutoShutoff),
                "Counter-ARM: Auto-Shutoff", "Shuts down radars after a human CIC delay (4-10s) when an ARM is detected. Armed SAMs hold on to intercept when capable.");
            Grid.SetColumn(carmShutoffBtn, 4);
            carmBtns.Children.Add(carmShutoffBtn);

            carmBlinkBtn = EwUiPrimitives.MakeButton("Blink", EwIconKind.Blink, () => SetCounterArmMode(CounterArmMode.Blinking),
                "Counter-ARM: 2-Site Blinking", "Alternates radar emissions every 14-18s with a nearby allied land radar site (0.25-8 nmi) to seduce legacy ARMs.");
            Grid.SetColumn(carmBlinkBtn, 6);
            carmBtns.Children.Add(carmBlinkBtn);

            carmStack.Children.Add(carmBtns);
            counterArmRow = carmStack;
            body.Children.Add(carmStack);

            // ESM row
            var esmGrid = new Grid();
            esmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            esmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            esmGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            esmThreatBtn = EwUiPrimitives.MakeButton("ESM →", EwIconKind.Listen, () =>
            {
                EwDrawerShell.OpenTab(EwDrawerTab.Elint, _unit);
            }, null, null);
            esmThreatBtn.HorizontalContentAlignment = HorizontalAlignment.Left;
            ExtractButtonParts(esmThreatBtn, out esmThreatLabel, out _);
            AttachDynamicTooltip(esmThreatBtn, out TextBlock esmTipTitle, out esmThreatTipBody);
            esmTipTitle.Text = "Live ESM / RWR Intercepts";
            Grid.SetColumn(esmThreatBtn, 0);
            esmGrid.Children.Add(esmThreatBtn);

            lookThroughBtn = EwUiPrimitives.MakeButton("LT: AUTO", null, () =>
            {
                if (_unit != null) { EwReceiverModel.Toggle(_unit); TriggerImmediateRefresh(); }
            }, "Look-Through", "AUTO briefly pauses SPEAR jamming to listen on passive ESM receivers. CONT keeps jamming uninterrupted.");
            ExtractButtonParts(lookThroughBtn, out lookThroughLabel, out _);
            Grid.SetColumn(lookThroughBtn, 2);
            esmGrid.Children.Add(lookThroughBtn);

            esmRow = esmGrid;
            body.Children.Add(esmGrid);

            return card;
        }

        private void RefreshDefenseCard()
        {
            bool showCarm = EwConfig.EnableCounterArmDoctrine && EwCounterArmManager.IsEligibleUnit(_unit);
            bool hasRf = EwPassiveIntercepts.HasReceiver(_unit, out ReceiverTier tier, out float reception);
            bool hasMaws = MawsEquipmentResolver.HasMaws(_unit);
            bool showEsm = hasRf || hasMaws;

            SetVisibility(_defenseCard, (showCarm || showEsm) ? Visibility.Visible : Visibility.Collapsed);
            if (!showCarm && !showEsm)
                return;

            SetVisibility(_counterArmRow, showCarm ? Visibility.Visible : Visibility.Collapsed);
            if (showCarm)
            {
                bool hasPartners = EwCounterArmManager.HasGroupBlinkingOrEligiblePartners(_unit);
                SetVisibility(_carmGrpBtn, hasPartners ? Visibility.Visible : Visibility.Collapsed);
                EwCounterArmManager.TryGetUnitView(_unit, GameTime.missionElapsedTime, out CounterArmUnitView view);
                EwUiPrimitives.SetButtonState(_carmOffBtn, view.Mode == CounterArmMode.Off ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_carmShutoffBtn, view.Mode == CounterArmMode.AutoShutoff ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_carmBlinkBtn, view.Mode == CounterArmMode.Blinking ? EwButtonTone.Cyan : EwButtonTone.Inactive);

                string phaseText;
                EwPillTone phaseTone;
                string tipDetail;
                switch (view.Phase)
                {
                    case CounterArmUnitPhase.Reacting:
                        phaseText = $"REACT {view.RemainingSeconds:0}s";
                        phaseTone = EwPillTone.Warn;
                        tipDetail = $"CIC reacting to {view.StatusDetail} ({view.NearestArmDistNm:0.0} nm) — dark in {view.RemainingSeconds:0.0}s.";
                        break;
                    case CounterArmUnitPhase.WarmingUp:
                        phaseText = $"WARM {view.RemainingSeconds:0}s";
                        phaseTone = EwPillTone.Warn;
                        tipDetail = $"Re-radiating in {view.RemainingSeconds:0.0}s.";
                        break;
                    case CounterArmUnitPhase.Dark:
                        phaseText = $"DARK {view.RemainingSeconds:0}s";
                        phaseTone = EwPillTone.Warn;
                        tipDetail = string.IsNullOrEmpty(view.PartnerName)
                            ? $"Dark (Counter-ARM) — {view.RemainingSeconds:0.0}s remaining."
                            : $"Dark (Blinking w/ {view.PartnerName}) — {view.RemainingSeconds:0.0}s remaining.";
                        break;
                    case CounterArmUnitPhase.BlinkTransmit:
                        phaseText = $"BLNK {view.RemainingSeconds:0}s";
                        phaseTone = EwPillTone.Cyan;
                        tipDetail = string.IsNullOrEmpty(view.PartnerName)
                            ? $"Blink transmitting — swap in {view.RemainingSeconds:0.0}s."
                            : $"Blink transmitting (w/ {view.PartnerName}) — swap in {view.RemainingSeconds:0.0}s.";
                        break;
                    case CounterArmUnitPhase.TriageHoldActive:
                        phaseText = "HOLD ON";
                        phaseTone = EwPillTone.Warn;
                        tipDetail = string.IsNullOrEmpty(view.StatusDetail) ? "Triage holding radars ON." : view.StatusDetail;
                        break;
                    case CounterArmUnitPhase.ManualOverride:
                        phaseText = "MAN OVR";
                        phaseTone = EwPillTone.Cyan;
                        tipDetail = "Manual radar override active — player priority.";
                        break;
                    case CounterArmUnitPhase.Standby:
                        phaseText = "STBY";
                        phaseTone = EwPillTone.Ok;
                        tipDetail = view.Mode == CounterArmMode.Blinking ? "Standby — 2-Site Blinking armed." : "Standby — Auto-Shutoff armed.";
                        break;
                    default:
                        phaseText = string.Equals(view.StatusDetail, "EMCON", StringComparison.OrdinalIgnoreCase) ? "EMCON" : "OFF";
                        phaseTone = EwPillTone.Neutral;
                        tipDetail = phaseText == "EMCON" ? "EMCON active." : "Manual control (Counter-ARM off).";
                        break;
                }
                EwUiPrimitives.SetPill(_carmPhasePill, _carmPhasePillText, phaseText, phaseTone);
                if (!string.Equals(_lastCarmTip, tipDetail, StringComparison.Ordinal))
                {
                    _lastCarmTip = tipDetail;
                    _carmTipBody.Text = tipDetail;
                }
            }

            SetVisibility(_esmRow, showEsm ? Visibility.Visible : Visibility.Collapsed);
            if (showEsm)
            {
                bool passive = hasRf && EwPassiveIntercepts.HasPassiveReceiver(_unit);
                bool receiverActive = hasRf && EwPassiveIntercepts.GetForUnit(_unit, _interceptScratch);
                if (!hasRf)
                    _interceptScratch.Clear();

                EwWarningManager.CopyLiveRadarWarnings(_unit, _radarWarnScratch);
                EwWarningManager.CopyLiveTracklessWarnings(_unit, _tracklessScratch);

                int locks = 0;
                int launches = 0;
                int pitbulls = 0;
                int maws = 0;
                int liveCount = 0;
                int extraRadars = 0;
                int extraLocks = 0;
                int extraLaunches = 0;
                int extraPitbulls = 0;
                int extraMaws = 0;

                for (int i = 0; i < _interceptScratch.Count; i++)
                {
                    var item = _interceptScratch[i];
                    if (!item.Live) continue;
                    liveCount++;
                    string s = item.Contact.State;
                    if (s == "LOCK") locks++;
                    else if (s == "LAUNCH") launches++;
                    else if (s == "PITBULL") pitbulls++;
                    else if (s == "MAWS") maws++;
                }

                for (int i = 0; i < _radarWarnScratch.Count; i++)
                {
                    RadarWarningSnapshot rw = _radarWarnScratch[i];
                    if (HasLiveInterceptForRadar(rw.SourceRadar))
                        continue;
                    liveCount++;
                    extraRadars++;
                    if (rw.State == WarningThreatState.Lock) { locks++; extraLocks++; }
                    else if (rw.State == WarningThreatState.Launch) { launches++; extraLaunches++; }
                }

                for (int i = 0; i < _tracklessScratch.Count; i++)
                {
                    WarningThreatState st = _tracklessScratch[i].State;
                    if (st == WarningThreatState.Pitbull) { pitbulls++; extraPitbulls++; liveCount++; }
                    else if (st == WarningThreatState.MawsPlume) { maws++; extraMaws++; liveCount++; }
                }

                _tmpSb.Clear();
                if (!hasRf && hasMaws)
                {
                    _tmpSb.Append(maws > 0 ? $"{maws} MAWS →" : "MAWS 0 →");
                }
                else if (!receiverActive)
                {
                    _tmpSb.Append("RCV OFF →");
                }
                else
                {
                    if (locks > 0) _tmpSb.Append(locks).Append(" LCK");
                    if (launches > 0) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append(launches).Append(" LCH"); }
                    if (pitbulls > 0) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append(pitbulls).Append(" PTB"); }
                    if (maws > 0) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append(maws).Append(" MAWS"); }
                    if (_tmpSb.Length == 0) _tmpSb.Append("ESM ").Append(liveCount);
                    _tmpSb.Append(" →");
                }

                string badge = _tmpSb.ToString();
                SetText(_esmThreatLabel, badge);
                EwButtonTone esmTone = (launches > 0 || pitbulls > 0 || maws > 0)
                    ? EwButtonTone.Red
                    : (locks > 0 ? EwButtonTone.SandActive : EwButtonTone.Inactive);
                EwUiPrimitives.SetButtonState(_esmThreatBtn, esmTone, _esmThreatLabel);

                string tip = (!hasRf && hasMaws)
                    ? "Click to open ELINT log (MAWS equipped)."
                    : (receiverActive
                        ? $"{EwElintWindow.Summary(_unit, tier, reception, _interceptScratch, extraPitbulls, extraMaws, extraRadars, extraLocks, extraLaunches)}\nClick to open ELINT panel."
                        : "Receiver inactive. Click to open ELINT history.");
                if (!string.Equals(_lastEsmTip, tip, StringComparison.Ordinal))
                {
                    _lastEsmTip = tip;
                    _esmThreatTipBody.Text = tip;
                }

                bool showLt = passive &&
                              (tier != ReceiverTier.Wideband || EwPassiveIntercepts.NeedsListeningPause(_unit)) &&
                              (_unit._obp?._ecmSystems?.Count ?? 0) > 0;
                SetVisibility(_lookThroughBtn, showLt ? Visibility.Visible : Visibility.Collapsed);
                if (showLt)
                {
                    bool auto = EwReceiverModel.Auto(_unit);
                    SetText(_lookThroughLabel, auto ? "LT: AUTO" : "LT: CONT");
                    EwUiPrimitives.SetButtonState(_lookThroughBtn, auto ? EwButtonTone.SandActive : EwButtonTone.Inactive, _lookThroughLabel);
                }
            }
        }

        private bool HasLiveInterceptForRadar(SensorSystemRadar radar)
        {
            if (radar == null)
                return false;
            for (int i = 0; i < _interceptScratch.Count; i++)
            {
                var item = _interceptScratch[i];
                if (item.Live && ReferenceEquals(item.Contact.Emitter, radar))
                    return true;
            }
            return false;
        }

        private void SetCounterArmMode(CounterArmMode mode)
        {
            if (_unit == null) return;
            EwCounterArmManager.SetMode(_unit, mode);
            TriggerImmediateRefresh();
        }

        // =====================================================================
        // SECTION 6: TACTICAL MAP OVERLAY CARD
        // =====================================================================

        private Border BuildMapOverlayCard(
            out Button masterBtn, out TextBlock masterLabel,
            out Button scopeBtn, out TextBlock scopeLabel,
            out Button layerRdrBtn, out Button layerEsmBtn, out Button layerJamBtn, out Button layerEscBtn, out Button layerFixBtn)
        {
            Border card = EwUiPrimitives.MakeCard("MAP OVERLAY", EwIconKind.Layers, out _, out StackPanel body);

            var topRow = new Grid { Margin = new Thickness(0f, 0f, 0f, 4f) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3f, GridUnitType.Pixel) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            masterBtn = EwUiPrimitives.MakeButton("ON", null, () =>
            {
                EwConfig.EnableMapOverlay = !EwConfig.EnableMapOverlay;
                EwUnitStateManager.NotifyMapOverlayChanged();
                TriggerImmediateRefresh();
            }, "Map Overlay Master", "Toggle all EW tactical map rings, corridors, and emitter strobes.");
            ExtractButtonParts(masterBtn, out masterLabel, out _);
            Grid.SetColumn(masterBtn, 0);
            topRow.Children.Add(masterBtn);

            scopeBtn = EwUiPrimitives.MakeButton("SHIP", null, () =>
            {
                EwConfig.MapOverlayScope = EwConfig.MapOverlayScope switch
                {
                    EwMapScope.Ship => EwMapScope.Group,
                    EwMapScope.Group => EwMapScope.Fleet,
                    _ => EwMapScope.Ship
                };
                EwUnitStateManager.NotifyMapOverlayChanged();
                TriggerImmediateRefresh();
            }, "Overlay Scope", "Cycle between selected SHIP, task GROUP, and entire FLEET (up to 16 units).");
            ExtractButtonParts(scopeBtn, out scopeLabel, out _);
            Grid.SetColumn(scopeBtn, 2);
            topRow.Children.Add(scopeBtn);
            body.Children.Add(topRow);

            var layersRow = MakeEvenRow(2f,
                layerRdrBtn = EwUiPrimitives.MakeButton("RDR", null, () =>
                {
                    EwConfig.MapShowRadarEnvelope = !EwConfig.MapShowRadarEnvelope;
                    EwUnitStateManager.NotifyMapOverlayChanged();
                    TriggerImmediateRefresh();
                }, "Radar Envelope Layer", "Effective radar range including jamming notches, Stealth pull-in, and Burn-Through wedges."),
                layerEsmBtn = EwUiPrimitives.MakeButton("ESM", null, () =>
                {
                    EwConfig.MapShowEsmExposure = !EwConfig.MapShowEsmExposure;
                    EwUnitStateManager.NotifyMapOverlayChanged();
                    TriggerImmediateRefresh();
                }, "ESM Exposure Layer", "Dashed ring showing how far hostile passive ESM receivers can detect your radar emissions."),
                layerJamBtn = EwUiPrimitives.MakeButton("JAM", null, () =>
                {
                    EwConfig.MapShowJammerBeams = !EwConfig.MapShowJammerBeams;
                    EwUnitStateManager.NotifyMapOverlayChanged();
                    TriggerImmediateRefresh();
                }, "Jammer Beams Layer", "Hostile standoff jammer corridors and friendly jammer halos/beams."),
                layerEscBtn = EwUiPrimitives.MakeButton("ESC", null, () =>
                {
                    EwConfig.MapShowEscortBubbles = !EwConfig.MapShowEscortBubbles;
                    EwUnitStateManager.NotifyMapOverlayChanged();
                    TriggerImmediateRefresh();
                }, "Escort Bubbles Layer", "Active escort jamming cover zones around friendly formations."),
                layerFixBtn = EwUiPrimitives.MakeButton("FIX", null, () =>
                {
                    EwConfig.MapShowTriangulationStrobes = !EwConfig.MapShowTriangulationStrobes;
                    EwUnitStateManager.NotifyMapOverlayChanged();
                    TriggerImmediateRefresh();
                }, "Triangulation Fixes Layer", "Passive ESM bearing strobes and cross-fix triangulation ellipses."));
            body.Children.Add(layersRow);

            return card;
        }

        private void RefreshMapOverlayCard()
        {
            bool masterOn = EwConfig.EnableMapOverlay;
            SetText(_mapMasterLabel, masterOn ? "MAP: ON" : "MAP: OFF");
            EwUiPrimitives.SetButtonState(_mapMasterBtn, masterOn ? EwButtonTone.SandActive : EwButtonTone.Inactive, _mapMasterLabel);

            string scopeLbl = EwConfig.MapOverlayScope switch
            {
                EwMapScope.Group => "GRP",
                EwMapScope.Fleet => "FLT",
                _ => "SHIP"
            };
            SetText(_mapScopeLabel, scopeLbl);
            EwUiPrimitives.SetButtonState(_mapScopeBtn, masterOn ? EwButtonTone.Cyan : EwButtonTone.Inactive, _mapScopeLabel);

            EwUiPrimitives.SetButtonState(_layerRdrBtn, (masterOn && EwConfig.MapShowRadarEnvelope) ? EwButtonTone.Cyan : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_layerEsmBtn, (masterOn && EwConfig.MapShowEsmExposure) ? EwButtonTone.SandActive : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_layerJamBtn, (masterOn && EwConfig.MapShowJammerBeams) ? EwButtonTone.Purple : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_layerEscBtn, (masterOn && EwConfig.MapShowEscortBubbles) ? EwButtonTone.Green : EwButtonTone.Inactive);
            EwUiPrimitives.SetButtonState(_layerFixBtn, (masterOn && EwConfig.MapShowTriangulationStrobes) ? EwButtonTone.SandActive : EwButtonTone.Inactive);
        }

        // =====================================================================
        // HELPERS
        // =====================================================================

        private static float GetActiveSearchRangeNm(
            ObjectBase unit,
            out bool anyActiveSteer,
            out SensorSystemRadar activeSearch,
            out RadarEwProfile activeProfile)
        {
            anyActiveSteer = false;
            activeSearch = null;
            activeProfile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, 0f);
            float bestRange = -1f;

            List<SensorSystemRadar> search = unit?._obp?._searchRadarSystems;
            if (search != null)
            {
                for (int i = 0; i < search.Count; i++)
                {
                    SensorSystemRadar r = search[i];
                    if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || r._radar?._rp == null)
                        continue;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: false);
                    RadarEwProfile prof = meta != null
                        ? meta.Profile
                        : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, EwDbCompat.JamResistanceDbToLegacy(r._radar._rp._jamResistanceDb));
                    if (prof.CanElectronicSteer)
                        anyActiveSteer = true;
                    if (r._radar._rp._maxRange > bestRange)
                    {
                        bestRange = r._radar._rp._maxRange;
                        activeSearch = r;
                        activeProfile = prof;
                    }
                }
            }
            return bestRange > 0f ? (float)(bestRange * UnityToNmi) : 0f;
        }

        private static bool HasAnyActiveNonPdRadar(ObjectBase unit, List<SensorSystemRadar> list)
        {
            if (list == null)
                return false;
            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r != null && !EwUnitStateManager.IsPointDefenseRadar(unit, r) && EwUnitStateManager.IsSensorCommandedOn(r))
                    return true;
            }
            return false;
        }

        private static int ComparePeerLinks(LivePeerLinkRecord a, LivePeerLinkRecord b)
        {
            int cmp = b.Jammed.CompareTo(a.Jammed);
            if (cmp != 0) return cmp;
            cmp = a.IsRelayed.CompareTo(b.IsRelayed);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.PeerName, b.PeerName);
        }

        private static string ShortRoleCode(ShotCallerRole role)
        {
            switch (role)
            {
                case ShotCallerRole.FlightLead: return "LD";
                case ShotCallerRole.FlankCover: return "FLK";
                case ShotCallerRole.BandSplitStack: return "SPL";
                case ShotCallerRole.OuterPicket: return "PKT";
                case ShotCallerRole.CloseEscort: return "ESC";
                case ShotCallerRole.ManualOverride: return "MAN";
                default: return "STB";
            }
        }

        private static Grid MakeEvenRow(float gap, params Button[] buttons)
        {
            var grid = new Grid();
            for (int i = 0; i < buttons.Length; i++)
            {
                if (i > 0)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap, GridUnitType.Pixel) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                Grid.SetColumn(buttons[i], i * 2);
                grid.Children.Add(buttons[i]);
            }
            return grid;
        }

        private static UIElement MakeCompactBar(string label, out Grid barGrid, out Border fill, out Border lossFill, out TextBlock valueText)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };
            var hdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.Children.Add(new TextBlock { Text = label, Foreground = EwTheme.TextMuted, FontSize = 8.5f, FontWeight = FontWeights.Bold });
            valueText = new TextBlock { Text = "--", Foreground = EwTheme.TextLight, FontSize = 8.5f, FontWeight = FontWeights.SemiBold };
            Grid.SetColumn(valueText, 1);
            hdr.Children.Add(valueText);
            stack.Children.Add(hdr);
            barGrid = EwUiPrimitives.MakeRatioBar(out fill, out lossFill, 5f);
            stack.Children.Add(barGrid);
            return stack;
        }

        private static void UpdateBandBar(Grid barGrid, Border fill, TextBlock valText, float factor, bool focused, JammerEnergyMode mode)
        {
            float ratio = Clamp01(factor / 1.5f);
            Brush brush = mode == JammerEnergyMode.Spot
                ? (focused ? EwTheme.PurpleFg : EwTheme.BorderPrimary)
                : EwTheme.CyanFg;
            SetBarRatio(barGrid, fill, ratio, brush);
            SetText(valText, $"{factor * 100f:0}%");
            valText.Foreground = (mode == JammerEnergyMode.Spot && focused) ? EwTheme.PurpleFg : EwTheme.TextLight;
        }

        private static void SetBarRatio(Grid barGrid, Border fill, float ratio01, Brush brush)
        {
            if (barGrid == null || fill == null)
                return;
            float clamped = Clamp01(ratio01);
            float trackW = barGrid.ActualWidth > 4f ? barGrid.ActualWidth - 2f : 90f;
            fill.Width = trackW * clamped;
            if (!ReferenceEquals(fill.Background, brush))
                fill.Background = brush;
        }

        private static Border MakeStripPill(string initial, EwPillTone tone, out TextBlock text)
        {
            Border pill = EwUiPrimitives.MakePill(initial, tone);
            pill.Margin = new Thickness(0f, 0f, 3f, 2f);
            text = (TextBlock)pill.Child;
            return pill;
        }

        private static TextBlock MakeMicroLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = EwTheme.TextMuted,
                FontSize = 8.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Border MakeDivider()
        {
            return new Border
            {
                Height = 1f,
                Background = EwTheme.BorderDim,
                Margin = new Thickness(0f, 0f, 0f, 4f)
            };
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
                MaxWidth = 300f
            };
            stack.Children.Add(title);
            stack.Children.Add(body);
            var tipBorder = new Border
            {
                Background = EwTheme.TipBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(8f, 6f, 8f, 6f),
                Child = stack
            };
            ToolTipService.SetToolTip(target, tipBorder);
            ToolTipService.SetShowDuration(target, int.MaxValue);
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

        private static void SetVisibility(UIElement el, Visibility vis)
        {
            if (el != null && el.Visibility != vis)
                el.Visibility = vis;
        }

        private static void SetText(TextBlock tb, string text)
        {
            string next = text ?? string.Empty;
            if (tb != null && !string.Equals(tb.Text, next, StringComparison.Ordinal))
                tb.Text = next;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f || float.IsNaN(v)) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
