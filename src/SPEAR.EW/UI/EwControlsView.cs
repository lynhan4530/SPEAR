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
    /// Panel 1 of the right-edge drawer: Hybrid Console EW control panel
    /// (square icon push-keys with top LED strips, labeled recessed mode trays,
    /// unified vanilla Sand active state, borderless LCD telemetry strips, and
    /// split per-card emitter mini-switches) plus the collapsible Gear Hub.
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
            internal EwEmitterSwitch Switch;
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
        private TextBlock _policyDot;
        private TextBlock _policyText;
        private EwSegButton _fleetStealthSeg;
        private EwSegButton _fleetBalSeg;
        private EwSegButton _fleetBurnSeg;
        private EwSegButton _fleetWideSeg;
        private EwSegButton _fleetSpotSeg;
        private Button _resetFleetBtn;

        private FrameworkElement _groupActionsRow;
        private Button _grpEmconBtn;
        private Button _grpStealthBtn;
        private Button _grpBalBtn;
        private Button _grpBurnBtn;

        private FrameworkElement _crewSection;
        private EwPushKey _crewToggleKey;
        private Button _crewApplyGrpBtn;
        private Button _crewUnlockBtn;
        private TextBlock _crewTipTitle;
        private TextBlock _crewTipBody;

        private FrameworkElement _shotCallerSection;
        private EwPushKey _scCoordKey;
        private Button _scRetUnitBtn;
        private Button _scRetGrpBtn;
        private TextBlock _scEmiText;
        private WrapPanel _scChipsWrap;
        private readonly ShotCallerChipSlot[] _scChipPool = new ShotCallerChipSlot[MaxShotCallerChips];

        private FrameworkElement _rosterSection;
        private TextBlock _tgRosterLabel;
        private WrapPanel _tgRosterWrap;
        private readonly RosterChipSlot[] _tgChipPool = new RosterChipSlot[MaxTaskGroupChips];
        private TextBlock _airRosterLabel;
        private WrapPanel _airRosterWrap;
        private readonly RosterChipSlot[] _airChipPool = new RosterChipSlot[MaxAirRosterChips];

        // DCM yield banner
        private readonly Border _dcmBanner;
        private readonly TextBlock _dcmFlagsText;
        private readonly TextBlock _dcmTipBody;

        // Jammers / Offensive EA card
        private readonly Border _jamCard;
        private TextBlock _jamCardTitle;
        private TextBlock _jamStatusDot;
        private TextBlock _jamStatusText;
        private FrameworkElement _offJamSection;
        private EwSegButton _jamWideSeg;
        private EwSegButton _jamSpotSeg;
        private FrameworkElement _podStratRow;
        private EwSegButton _stratSplitSeg;
        private EwSegButton _stratCorrSeg;
        private EwSegButton _stratEcoSeg;
        private EwPushKey _surgeKey;
        private TextBlock _surgeTipTitle;
        private TextBlock _surgeTipBody;

        private FrameworkElement _focusBandRow;
        private EwSegButton _focusAutoSeg;
        private EwSegButton _focusAirSeg;
        private EwSegButton _focusFcSeg;
        private EwSegButton _focusSeekSeg;

        private FrameworkElement _eaModeRow;
        private EwSegButton _eaRdrSeg;
        private EwSegButton _eaC2Seg;
        private EwSegButton _eaMixSeg;
        private TextBlock _eaDisruptText;

        private Grid _bandAirBar;
        private Border _bandAirFill;
        private TextBlock _bandAirText;
        private Grid _bandFcBar;
        private Border _bandFcFill;
        private TextBlock _bandFcText;
        private Grid _bandSeekBar;
        private Border _bandSeekFill;
        private TextBlock _bandSeekText;

        private Border _jamLcdStrip;
        private WrapPanel _jamLcdWrap;
        private TextBlock _lcdPodText;
        private TextBlock _lcdEscSep;
        private TextBlock _lcdEscText;
        private TextBlock _lcdSplitSep;
        private TextBlock _lcdSplitText;
        private TextBlock _lcdBeamSep;
        private TextBlock _lcdBeamText;
        private TextBlock _lcdThrSep;
        private TextBlock _lcdThrText;
        private TextBlock _lcdRatSep;
        private TextBlock _lcdRatText;
        private TextBlock _lcdBusSep;
        private TextBlock _lcdBusText;
        private TextBlock _lcdBankSep;
        private TextBlock _lcdBankText;
        private TextBlock _lcdDecmSep;
        private TextBlock _lcdDecmText;
        private TextBlock _lcdTipTitle;
        private TextBlock _lcdTipBody;

        private Border _jamEmittersDivider;
        private WrapPanel _jamEmittersWrap;

        // Radar & EMCON card
        private readonly Border _radarCard;
        private TextBlock _jamLossDot;
        private TextBlock _jamLossText;
        private TextBlock _jamLossTipBody;
        private TextBlock _dlSep;
        private TextBlock _dlText;
        private TextBlock _dlTipTitle;
        private TextBlock _dlTipBody;

        private Border _c2VictimBanner;
        private TextBlock _c2VictimText;
        private TextBlock _c2VictimTipBody;

        private EwPushKey _keyEmcon;
        private EwPushKey _keyAir;
        private EwPushKey _keySurf;
        private EwPushKey _keyRelay;
        private TextBlock _relayTipTitle;
        private TextBlock _relayTipBody;

        private EwSegButton _postureLpiSeg;
        private EwSegButton _postureBalSeg;
        private EwSegButton _postureBurnSeg;
        private TextBlock _postureSubText;
        private TextBlock _busCapNote;

        private Grid _corrBar;
        private Border _corrFill;
        private TextBlock _corrText;
        private Grid _flankBar;
        private Border _flankFill;
        private TextBlock _flankText;
        private Grid _esmBar;
        private Border _esmFill;
        private TextBlock _esmText;

        private Border _radarEmittersDivider;
        private WrapPanel _radarEmittersWrap;

        // Counter-ARM card (only shown when eligible)
        private readonly Border _carmCard;
        private TextBlock _carmDot;
        private TextBlock _carmStatusText;
        private TextBlock _carmTipBody;
        private Button _carmGrpBtn;
        private EwSegButton _carmOffSeg;
        private EwSegButton _carmShutoffSeg;
        private EwSegButton _carmBlinkSeg;

        // Compact inline ESM shortcut strip (no heavy card wrapper)
        private readonly Grid _esmStrip;
        private EwPushKey _esmShortcutKey;
        private TextBlock _esmShortcutText;
        private Noesis.Path _esmShortcutIcon;
        private TextBlock _esmTipBody;
        private EwPushKey _lookThroughKey;

        // Split emitter tracking
        private readonly List<EmitterChipEntry> _emitterEntries = new List<EmitterChipEntry>(16);
        private readonly HashSet<SensorSystem> _seenSensors = new HashSet<SensorSystem>();
        private readonly Dictionary<string, int> _nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _nameSeen = new Dictionary<string, int>(StringComparer.Ordinal);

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
        private string _lastLcdTip;
        private string _lastCrewTip;
        private string _lastEsmTip;
        private string _lastCarmTip;
        private float _lastDecmChancePct;
        private string _lastDecmName;
        private int _lastDecmBands;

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
            _gearPopover = BuildGearPopover();
            _gearPopover.Visibility = Visibility.Collapsed;
            _consoleStack.Children.Add(_gearPopover);

            // 2. DCM Yield Banner
            _dcmBanner = BuildDcmBanner(out _dcmFlagsText, out _dcmTipBody);
            _dcmBanner.Visibility = Visibility.Collapsed;
            _consoleStack.Children.Add(_dcmBanner);

            // 3. Jammers / EA Card (with split jammer emitter mini-switches)
            _jamCard = BuildJammerCard();
            _consoleStack.Children.Add(_jamCard);

            // 4. Radar & EMCON Card (4 square push-keys + recessed posture tray + split radar emitters)
            _radarCard = BuildRadarCard();
            _consoleStack.Children.Add(_radarCard);

            // 5. Counter-ARM Card (only shown when eligible)
            _carmCard = BuildCounterArmCard();
            _carmCard.Visibility = Visibility.Collapsed;
            _consoleStack.Children.Add(_carmCard);

            // 6. Compact inline ESM shortcut strip (no heavy card wrapper)
            _esmStrip = BuildEsmShortcutStrip();
            _consoleStack.Children.Add(_esmStrip);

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
                RebuildEmitterSwitches();
                _lastRelayLinks = int.MinValue;
                _lastJamLossTip = null;
                _lastDlTipTitle = null;
                _lastDlTipBody = null;
                _lastDcmTip = null;
                _lastLcdTip = null;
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
            RefreshCounterArmCard();
            RefreshEsmShortcutStrip();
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
            _nameCounts.Clear();
            _nameSeen.Clear();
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
            _lastDecmChancePct = 0f;
            _lastDecmName = "DECM";
            _lastDecmBands = 0;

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
                _surgeTipTitle.Text = $"Surge Overdrive (~{sDur:0}s)";
                _surgeTipBody.Text = $"+85% jam power & +20% missile deception until 100% heat (~{sDur:0}s), then cools at {oThrottle * 100f:0}% throttle (~{cDur:0}s) to 35%.\nCost: +36% enemy ESM range. Requires active jamming.";
            }

            if (_hasDefensiveEcm)
            {
                ECMParameters dep = _primaryDefensiveEcm._ecm._ep;
                _lastDecmName = _primaryDefensiveEcm.DisplayName.Value ?? dep._systemName ?? "DECM";
                _lastDecmBands = dep._frequencies != null ? dep._frequencies.Count : 0;
                _lastDecmChancePct = dep._jamChance * 100f;
            }
        }

        // =====================================================================
        // SECTION 1: GEAR HUB POPOVER
        // =====================================================================

        private Border BuildGearPopover()
        {
            Border card = EwUiPrimitives.MakeCard("HUB · FLEET & GROUP", EwIconKind.Gear, out StackPanel hdrRight, out StackPanel body);
            card.BorderBrush = EwTheme.SandBorder;

            StackPanel policyReadout = EwUiPrimitives.MakeStatusReadout("FLT", EwPillTone.Neutral, out _policyDot, out _policyText);
            EwUiPrimitives.AttachTooltip(policyReadout, "Unit Policy Source", "FLT = Fleet Default Policy, OVR = Custom Unit Override, AUTO-EW = Auto-EW Crew managed.");
            hdrRight.Children.Add(policyReadout);

            // Fleet Default Policy recessed trays
            _fleetStealthSeg = EwUiPrimitives.MakeSegButton("LPI", null, () => { EwUnitStateManager.SetMacroRadarMode(RadarEnergyMode.Lpi); TriggerImmediateRefresh(); },
                "Fleet Default: Stealth", "Sets Stealth (LPI) mode for all units following Fleet Default Policy.");
            _fleetBalSeg = EwUiPrimitives.MakeSegButton("BAL", null, () => { EwUnitStateManager.SetMacroRadarMode(RadarEnergyMode.Balanced); TriggerImmediateRefresh(); },
                "Fleet Default: Balanced", "Sets Balanced 360° search mode for all units following Fleet Default Policy.");
            _fleetBurnSeg = EwUiPrimitives.MakeSegButton("BURN", null, () => { EwUnitStateManager.SetMacroRadarMode(RadarEnergyMode.BurnThrough); TriggerImmediateRefresh(); },
                "Fleet Default: Burn-Through", "Sets Burn-Through mode for all steerable radars following Fleet Default Policy.");
            Grid fleetRdrRow = EwUiPrimitives.MakeLabeledTrayRow("FLT RDR", out _, _fleetStealthSeg, _fleetBalSeg, _fleetBurnSeg);
            fleetRdrRow.Margin = new Thickness(0f, 0f, 0f, 4f);
            body.Children.Add(fleetRdrRow);

            var fleetJamGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 5f) };
            fleetJamGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            fleetJamGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            fleetJamGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _fleetWideSeg = EwUiPrimitives.MakeSegButton("WIDE", null, () => { EwUnitStateManager.SetMacroJammerMode(JammerEnergyMode.Wide); TriggerImmediateRefresh(); },
                "Fleet Default: Wide", "Wide barrage jamming across all bands for units following Fleet Default Policy.");
            _fleetSpotSeg = EwUiPrimitives.MakeSegButton("SPOT", null, () => { EwUnitStateManager.SetMacroJammerMode(JammerEnergyMode.Spot); TriggerImmediateRefresh(); },
                "Fleet Default: Spot", "Concentrated spot jamming for units following Fleet Default Policy.");
            Grid fleetJamRow = EwUiPrimitives.MakeLabeledTrayRow("FLT JAM", out _, _fleetWideSeg, _fleetSpotSeg);
            Grid.SetColumn(fleetJamRow, 0);
            fleetJamGrid.Children.Add(fleetJamRow);

            _resetFleetBtn = EwUiPrimitives.MakeButton("RESET", null, () =>
            {
                if (_unit == null) return;
                EwAutoCrewManager.ResetPolicy(_unit);
                EwUnitStateManager.ClearAllUnitOverrides(_unit);
                TriggerImmediateRefresh();
            }, "Reset to Fleet Policy", "Clears custom unit overrides and Auto-EW manual locks. Crew resumes at its next review if enabled.");
            Grid.SetColumn(_resetFleetBtn, 2);
            fleetJamGrid.Children.Add(_resetFleetBtn);
            body.Children.Add(fleetJamGrid);

            // Group Quick Actions
            var grpStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            grpStack.Children.Add(MakeDivider());
            grpStack.Children.Add(MakeMicroLabel("GROUP QUICK ACTIONS"));
            var grpGrid = MakeEvenRow(3f,
                _grpEmconBtn = EwUiPrimitives.MakeButton("Grp EMCON", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationEmcon(_unit, true); TriggerImmediateRefresh(); } },
                    "Group EMCON", "Turns all radars and jammers OFF across every ship in this Task Group."),
                _grpStealthBtn = EwUiPrimitives.MakeButton("Grp LPI", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.Lpi, wakeFromEmcon: true); TriggerImmediateRefresh(); } },
                    "Group Stealth", "Wakes all ships in this Task Group and sets phased-array radars to Stealth (LPI)."),
                _grpBalBtn = EwUiPrimitives.MakeButton("Grp BAL", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.Balanced, wakeFromEmcon: true); TriggerImmediateRefresh(); } },
                    "Group Balanced", "Wakes all ships in this Task Group to Balanced 360° search."),
                _grpBurnBtn = EwUiPrimitives.MakeButton("Grp BURN", null, () => { if (_unit != null) { EwUnitStateManager.SetFormationRadarMode(_unit, RadarEnergyMode.BurnThrough, wakeFromEmcon: true); TriggerImmediateRefresh(); } },
                    "Group Burn-Through", "Wakes all ships in this Task Group and sets phased-array radars to Burn-Through."));
            grpGrid.Margin = new Thickness(0f, 3f, 0f, 0f);
            grpStack.Children.Add(grpGrid);
            _groupActionsRow = grpStack;
            body.Children.Add(grpStack);

            // Auto-EW Crew
            var crewStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            crewStack.Children.Add(MakeDivider());
            crewStack.Children.Add(MakeMicroLabel("AUTO-EW CREW"));
            _crewToggleKey = EwUiPrimitives.MakePushKey("AUTO: OFF", null, () =>
            {
                if (_unit != null && EwAutoCrewManager.TryGetUnitView(_unit, out var view))
                {
                    EwAutoCrewManager.SetUnitEnabled(_unit, !view.Enabled);
                    TriggerImmediateRefresh();
                }
            }, null, null, compact: true);
            AttachDynamicTooltip(_crewToggleKey.Button, out _crewTipTitle, out _crewTipBody);
            _crewApplyGrpBtn = EwUiPrimitives.MakeButton("Apply Grp", null, () =>
            {
                if (_unit != null && EwAutoCrewManager.TryGetUnitView(_unit, out var view))
                {
                    EwAutoCrewManager.SetGroupEnabled(_unit, view.Enabled);
                    TriggerImmediateRefresh();
                }
            }, "Apply Auto-EW to Group", "Copies this unit's Auto-EW ON/OFF setting to all eligible friendly units in this formation.");
            _crewUnlockBtn = EwUiPrimitives.MakeButton("Unlock", null, () =>
            {
                if (_unit != null)
                {
                    EwAutoCrewManager.ClearManualLocks(_unit);
                    TriggerImmediateRefresh();
                }
            }, "Release Manual Locks", "Clears manual knob locks so Auto-EW Crew resumes managing all controls at its next review.");
            var crewGrid = MakeEvenElements(3f, _crewToggleKey.Button, _crewApplyGrpBtn, _crewUnlockBtn);
            crewGrid.Margin = new Thickness(0f, 3f, 0f, 0f);
            crewStack.Children.Add(crewGrid);
            _crewSection = crewStack;
            body.Children.Add(crewStack);

            // Cooperative Shot Caller
            var scStack = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0f, 0f, 0f, 5f) };
            scStack.Children.Add(MakeDivider());
            var scHdr = new Grid { Margin = new Thickness(0f, 0f, 0f, 2f) };
            scHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            scHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            scHdr.Children.Add(MakeMicroLabel("SHOT CALLER"));
            _scEmiText = new TextBlock
            {
                FontSize = 9f,
                FontWeight = FontWeights.Bold,
                Foreground = EwTheme.RedFg,
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center
            };
            EwUiPrimitives.AttachTooltip(_scEmiText, "Tight-Formation Backlobe EMI", "Formation members are radiating inside each other's backlobe cone. Increase spacing or adjust jamming geometry.");
            Grid.SetColumn(_scEmiText, 1);
            scHdr.Children.Add(_scEmiText);
            scStack.Children.Add(scHdr);

            _scCoordKey = EwUiPrimitives.MakePushKey("COORD: ON", null, () =>
            {
                if (_unit == null) return;
                ShotCallerGroupState g = EwShotCallerManager.GetOrCreateGroupState(_unit);
                if (g != null)
                {
                    EwShotCallerManager.SetGroupCoordinationEnabled(_unit, !g.CoordinationEnabled);
                    TriggerImmediateRefresh();
                }
            }, "Cooperative Shot Caller", "Automatically splits radar bands across EW wingmen/consorts and warns against tight-formation backlobe EMI.", compact: true);
            _scRetUnitBtn = EwUiPrimitives.MakeButton("Unit Auto", null, () =>
            {
                if (_unit != null) { EwShotCallerManager.ReturnUnitToShotCaller(_unit); TriggerImmediateRefresh(); }
            }, "Return Unit to Auto", "Clears MANUAL override on this unit so Shot Caller resumes automatic assignment.");
            _scRetGrpBtn = EwUiPrimitives.MakeButton("Grp Auto", null, () =>
            {
                if (_unit != null) { EwShotCallerManager.ReturnGroupToShotCaller(_unit); TriggerImmediateRefresh(); }
            }, "Return Group to Auto", "Clears all MANUAL overrides across this flight or task group.");
            scStack.Children.Add(MakeEvenElements(3f, _scCoordKey.Button, _scRetUnitBtn, _scRetGrpBtn));

            _scChipsWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 3f, 0f, 0f) };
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
                    Background = EwTheme.RecessBg,
                    BorderBrush = EwTheme.BorderDim,
                    BorderThickness = new Thickness(1f),
                    CornerRadius = new CornerRadius(0f),
                    Padding = new Thickness(4f, 1f, 4f, 1f),
                    Margin = new Thickness(0f, 0f, 3f, 3f),
                    Visibility = Visibility.Collapsed,
                    Child = txt
                };
                _scChipPool[i] = new ShotCallerChipSlot { Root = border, Text = txt };
                _scChipsWrap.Children.Add(border);
            }
            scStack.Children.Add(_scChipsWrap);
            _shotCallerSection = scStack;
            body.Children.Add(scStack);

            // Quick-Jump Roster
            var rosStack = new StackPanel { Orientation = Orientation.Vertical };
            rosStack.Children.Add(MakeDivider());
            _tgRosterLabel = MakeMicroLabel("TASK GROUP");
            rosStack.Children.Add(_tgRosterLabel);
            _tgRosterWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 2f, 0f, 3f) };
            for (int i = 0; i < MaxTaskGroupChips; i++)
            {
                RosterChipSlot slot = CreateRosterChipSlot();
                _tgChipPool[i] = slot;
                _tgRosterWrap.Children.Add(slot.Button);
            }
            rosStack.Children.Add(_tgRosterWrap);

            _airRosterLabel = MakeMicroLabel("AIRBORNE EW");
            rosStack.Children.Add(_airRosterLabel);
            _airRosterWrap = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0f, 2f, 0f, 0f) };
            for (int i = 0; i < MaxAirRosterChips; i++)
            {
                RosterChipSlot slot = CreateRosterChipSlot();
                _airChipPool[i] = slot;
                _airRosterWrap.Children.Add(slot.Button);
            }
            rosStack.Children.Add(_airRosterWrap);
            _rosterSection = rosStack;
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

            bool custom = EwUnitStateManager.HasAnyUnitOverride(_unit);
            bool crewOn = EwConfig.EnableAutoEwCrew && EwAutoCrewManager.TryGetUnitView(_unit, out var crewView) && crewView.Enabled;
            if (crewOn)
                EwUiPrimitives.SetStatusReadout(_policyDot, _policyText, "AUTO-EW", EwPillTone.Ok);
            else if (custom)
                EwUiPrimitives.SetStatusReadout(_policyDot, _policyText, "OVERRIDE", EwPillTone.Warn);
            else
                EwUiPrimitives.SetStatusReadout(_policyDot, _policyText, "FLEET DEFAULT", EwPillTone.Neutral);

            RadarEnergyMode macroR = EwUnitStateManager.MacroRadarMode;
            EwUiPrimitives.SetSegButtonState(_fleetStealthSeg, macroR == RadarEnergyMode.Lpi);
            EwUiPrimitives.SetSegButtonState(_fleetBalSeg, macroR == RadarEnergyMode.Balanced);
            EwUiPrimitives.SetSegButtonState(_fleetBurnSeg, macroR == RadarEnergyMode.BurnThrough);

            JammerEnergyMode macroJ = EwUnitStateManager.MacroJammerMode;
            EwUiPrimitives.SetSegButtonState(_fleetWideSeg, macroJ == JammerEnergyMode.Wide);
            EwUiPrimitives.SetSegButtonState(_fleetSpotSeg, macroJ == JammerEnergyMode.Spot);

            bool canReset = custom || crewOn;
            _resetFleetBtn.IsEnabled = canReset;
            _resetFleetBtn.Opacity = canReset ? 1f : 0.4f;

            EwUnitStateManager.GetFormationShips(_unit, _tgRosterScratch, out string tgName);
            bool showGrpActions = _unit is Vessel && _tgRosterScratch.Count > 1;
            SetVisibility(_groupActionsRow, showGrpActions ? Visibility.Visible : Visibility.Collapsed);

            AutoCrewUnitView cv = default;
            bool showCrew = EwConfig.EnableAutoEwCrew && EwAutoCrewManager.IsEligibleUnit(_unit) &&
                            EwAutoCrewManager.TryGetUnitView(_unit, out cv);
            SetVisibility(_crewSection, showCrew ? Visibility.Visible : Visibility.Collapsed);
            if (showCrew)
            {
                EwUiPrimitives.SetPushKeyState(_crewToggleKey, cv.Enabled ? EwKeyTone.Active : EwKeyTone.Off, cv.Enabled ? "AUTO: ON" : "AUTO: OFF");
                bool hasMulti = (_unit.Formation?.Stations?.Count ?? 0) > 1;
                SetVisibility(_crewApplyGrpBtn, hasMulti ? Visibility.Visible : Visibility.Collapsed);
                bool hasLocks = cv.Enabled && cv.LockedKnobs != AutoEwKnob.None;
                _crewUnlockBtn.IsEnabled = hasLocks;
                _crewUnlockBtn.Opacity = hasLocks ? 1f : 0.4f;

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

            bool showSc = EwConfig.EnableCooperativeShotCaller && EwShotCallerManager.IsGroupShotCallerEligible(_unit);
            SetVisibility(_shotCallerSection, showSc ? Visibility.Visible : Visibility.Collapsed);
            if (showSc)
            {
                ShotCallerGroupState g = EwShotCallerManager.GetOrCreateGroupState(_unit);
                bool coordOn = g == null || g.CoordinationEnabled;
                EwUiPrimitives.SetPushKeyState(_scCoordKey, coordOn ? EwKeyTone.Active : EwKeyTone.Off, coordOn ? "COORD: ON" : "COORD: OFF");

                bool unitMan = EwShotCallerManager.HasUnitManualOverride(_unit);
                bool grpMan = EwShotCallerManager.HasAnyManualOverrideInGroup(_unit);
                _scRetUnitBtn.IsEnabled = unitMan;
                _scRetUnitBtn.Opacity = unitMan ? 1f : 0.4f;
                _scRetGrpBtn.IsEnabled = grpMan;
                _scRetGrpBtn.Opacity = grpMan ? 1f : 0.4f;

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
                                chip.Root.BorderBrush = EwTheme.RedFg;
                                chip.Text.Foreground = EwTheme.RedFg;
                            }
                            else if (tone == 2)
                            {
                                chip.Root.BorderBrush = EwTheme.SandBorder;
                                chip.Text.Foreground = EwTheme.CyanFg;
                            }
                            else if (tone == 1)
                            {
                                chip.Root.BorderBrush = EwTheme.SandBorder;
                                chip.Text.Foreground = EwTheme.SandActive;
                            }
                            else
                            {
                                chip.Root.BorderBrush = EwTheme.BorderDim;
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
                    SetVisibility(_scEmiText, Visibility.Visible);
                    SetText(_scEmiText, worstEmiPct >= 1f ? $"● EMI -{worstEmiPct:0}%" : "● EMI");
                }
                else
                {
                    SetVisibility(_scEmiText, Visibility.Collapsed);
                }
            }

            // Quick-Jump Roster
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
            slot.Button.Background = selected ? EwTheme.KeyActiveBg : EwTheme.BtnInactive;
            slot.Button.BorderBrush = selected ? EwTheme.SandBorder : EwTheme.BorderPrimary;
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
        // SECTION 3: JAMMERS / EA CARD
        // =====================================================================

        private Border BuildJammerCard()
        {
            Border card = EwUiPrimitives.MakeCard("JAMMERS / EA", EwIconKind.Jam, out StackPanel hdrRight, out StackPanel body);

            // Grab the title TextBlock so defensive-only ships can read DEFENSIVE ECM
            if (card.Child is StackPanel rs && rs.Children[0] is Border hb && hb.Child is Grid hg && hg.Children[0] is StackPanel hl && hl.Children.Count > 1 && hl.Children[1] is TextBlock tt)
                _jamCardTitle = tt;

            StackPanel statusReadout = EwUiPrimitives.MakeStatusReadout("STBY", EwPillTone.Neutral, out _jamStatusDot, out _jamStatusText);
            hdrRight.Children.Add(statusReadout);

            var offStack = new StackPanel { Orientation = Orientation.Vertical };

            // Top console row: Left = MODE & PODS recessed trays, Right = vertical SURGE push-key w/ LED & HEAT %
            var topGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70f, GridUnitType.Pixel) });

            var leftTrays = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };

            _jamWideSeg = EwUiPrimitives.MakeSegButton("WIDE", null, () => SetJammerMode(JammerEnergyMode.Wide),
                "Wide Barrage", "Spreads jammer energy across all threat bands simultaneously.");
            _jamSpotSeg = EwUiPrimitives.MakeSegButton("SPOT", null, () => SetJammerMode(JammerEnergyMode.Spot),
                "Spot Focus", "Concentrates 100% of jammer power into the selected priority band.");
            leftTrays.Children.Add(EwUiPrimitives.MakeLabeledTrayRow("MODE", out _, _jamWideSeg, _jamSpotSeg));

            _stratSplitSeg = EwUiPrimitives.MakeSegButton("SPLIT", null, () => SetPodStrategy(AirbornePodStrategy.AutoSplit),
                "Pod Strategy: Auto Split", "Allocates spare pods or Multi-Beam AESA virtual beams to off-axis SAM/FCR threats while holding primary corridor.");
            _stratCorrSeg = EwUiPrimitives.MakeSegButton("CORR", null, () => SetPodStrategy(AirbornePodStrategy.FullCorridor),
                "Pod Strategy: Full Corridor", "Locks all pods and beams onto the primary bearing for maximum burn-through suppression.");
            _stratEcoSeg = EwUiPrimitives.MakeSegButton("ECO", EwIconKind.Eco, () => SetPodStrategy(AirbornePodStrategy.EcoLoiter),
                "Pod Strategy: Eco Loiter", "Throttles output to 65% to cut pod drag (+3% fuel) and shrink passive ESM exposure during patrols.");
            Grid podRow = EwUiPrimitives.MakeLabeledTrayRow("PODS", out _, _stratSplitSeg, _stratCorrSeg, _stratEcoSeg);
            podRow.Margin = new Thickness(0f, 5f, 0f, 0f);
            _podStratRow = podRow;
            leftTrays.Children.Add(podRow);

            Grid.SetColumn(leftTrays, 0);
            topGrid.Children.Add(leftTrays);

            _surgeKey = EwUiPrimitives.MakePushKey(
                "SURGE",
                EwIconKind.Surge,
                () =>
                {
                    if (_unit == null) return;
                    EwAutoCrewManager.OnPlayerManualControl(_unit, AutoEwKnob.Surge);
                    EwMultiPodAndSurgeManager.TogglePlayerSurge(_unit);
                    TriggerImmediateRefresh();
                },
                null,
                null,
                initialSub: "HEAT 0%",
                compact: false);
            AttachDynamicTooltip(_surgeKey.Button, out _surgeTipTitle, out _surgeTipBody);
            Grid.SetColumn(_surgeKey.Button, 2);
            topGrid.Children.Add(_surgeKey.Button);
            offStack.Children.Add(topGrid);

            // Contextual FOCUS tray (active in Spot mode)
            _focusAutoSeg = EwUiPrimitives.MakeSegButton("AUTO", null, () => SetFocusBand(JammerFocusBand.Auto),
                "Focus: Auto", "Detects live enemy radar bands painting your package (FC/Seekers first) and splits multi-pod capacity.");
            _focusAirSeg = EwUiPrimitives.MakeSegButton("AIR", null, () => SetFocusBand(JammerFocusBand.AirSearch),
                "Focus: Air Search (VHF/UHF/L/S)", "Concentrates jammer power against long-range early warning & air search radars.");
            _focusFcSeg = EwUiPrimitives.MakeSegButton("FC", null, () => SetFocusBand(JammerFocusBand.FireControl),
                "Focus: Fire Control (C/X)", "Concentrates jammer power against SAM & ship fire-control tracking radars.");
            _focusSeekSeg = EwUiPrimitives.MakeSegButton("SEEK", null, () => SetFocusBand(JammerFocusBand.MissileSeekers),
                "Focus: Seekers (X/Ku/K/Ka)", "Concentrates jammer power against active radar missile seekers.");
            Grid focRow = EwUiPrimitives.MakeLabeledTrayRow("FOCUS", out _, _focusAutoSeg, _focusAirSeg, _focusFcSeg, _focusSeekSeg);
            focRow.Margin = new Thickness(0f, 0f, 0f, 6f);
            _focusBandRow = focRow;
            offStack.Children.Add(focRow);

            // Contextual EA Mission Mode tray (RDR | C2 | MIX)
            var eaGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            eaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            eaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            eaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _eaRdrSeg = EwUiPrimitives.MakeSegButton("RDR", null, () => SetEaMode(AirborneEaMode.RadarEa),
                "EA Mode: Radar EA", "100% Radar Jamming · 0% C2 Attack.");
            _eaC2Seg = EwUiPrimitives.MakeSegButton("C2", null, () => SetEaMode(AirborneEaMode.C2Attack),
                "EA Mode: C2 Attack", "0% Radar Jamming · 100% Hostile Comms / C2 Disruption.");
            _eaMixSeg = EwUiPrimitives.MakeSegButton("MIX", null, () => SetEaMode(AirborneEaMode.Hybrid),
                "EA Mode: Hybrid", "65% Radar Jamming · 65% Hostile Comms / C2 Disruption.");
            Grid eaTray = EwUiPrimitives.MakeLabeledTrayRow("EA MODE", out _, _eaRdrSeg, _eaC2Seg, _eaMixSeg);
            Grid.SetColumn(eaTray, 0);
            eaGrid.Children.Add(eaTray);
            _eaDisruptText = new TextBlock
            {
                Text = "0 C2",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_eaDisruptText, 2);
            eaGrid.Children.Add(_eaDisruptText);
            _eaModeRow = eaGrid;
            offStack.Children.Add(eaGrid);

            // 3 compact band power meters
            var bandsGrid = new Grid { Margin = new Thickness(0f, 0f, 0f, 6f) };
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7f, GridUnitType.Pixel) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7f, GridUnitType.Pixel) });
            bandsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            UIElement bAirEl = MakeCompactBar("AIR", out _bandAirBar, out _bandAirFill, out _, out _bandAirText);
            UIElement bFcEl = MakeCompactBar("FC", out _bandFcBar, out _bandFcFill, out _, out _bandFcText);
            UIElement bSeekEl = MakeCompactBar("SEEK", out _bandSeekBar, out _bandSeekFill, out _, out _bandSeekText);
            Grid.SetColumn(bAirEl, 0);
            Grid.SetColumn(bFcEl, 2);
            Grid.SetColumn(bSeekEl, 4);
            bandsGrid.Children.Add(bAirEl);
            bandsGrid.Children.Add(bFcEl);
            bandsGrid.Children.Add(bSeekEl);
            offStack.Children.Add(bandsGrid);

            _offJamSection = offStack;
            body.Children.Add(offStack);

            // Flat borderless LCD telemetry strip (hides dormant placeholders!)
            _jamLcdWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            _lcdPodText = MakeLcdText(EwTheme.TextLight);
            _lcdEscSep = MakeLcdSep(); _lcdEscText = MakeLcdText(EwTheme.GreenFg);
            _lcdSplitSep = MakeLcdSep(); _lcdSplitText = MakeLcdText(EwTheme.PurpleFg);
            _lcdBeamSep = MakeLcdSep(); _lcdBeamText = MakeLcdText(EwTheme.CyanFg);
            _lcdThrSep = MakeLcdSep(); _lcdThrText = MakeLcdText(EwTheme.PurpleFg);
            _lcdRatSep = MakeLcdSep(); _lcdRatText = MakeLcdText(EwTheme.TextLight);
            _lcdBusSep = MakeLcdSep(); _lcdBusText = MakeLcdText(EwTheme.GreenFg);
            _lcdBankSep = MakeLcdSep(); _lcdBankText = MakeLcdText(EwTheme.SandActive);
            _lcdDecmSep = MakeLcdSep(); _lcdDecmText = MakeLcdText(EwTheme.PurpleFg);

            _jamLcdWrap.Children.Add(_lcdPodText);
            _jamLcdWrap.Children.Add(_lcdEscSep); _jamLcdWrap.Children.Add(_lcdEscText);
            _jamLcdWrap.Children.Add(_lcdSplitSep); _jamLcdWrap.Children.Add(_lcdSplitText);
            _jamLcdWrap.Children.Add(_lcdBeamSep); _jamLcdWrap.Children.Add(_lcdBeamText);
            _jamLcdWrap.Children.Add(_lcdThrSep); _jamLcdWrap.Children.Add(_lcdThrText);
            _jamLcdWrap.Children.Add(_lcdRatSep); _jamLcdWrap.Children.Add(_lcdRatText);
            _jamLcdWrap.Children.Add(_lcdBusSep); _jamLcdWrap.Children.Add(_lcdBusText);
            _jamLcdWrap.Children.Add(_lcdBankSep); _jamLcdWrap.Children.Add(_lcdBankText);
            _jamLcdWrap.Children.Add(_lcdDecmSep); _jamLcdWrap.Children.Add(_lcdDecmText);

            _jamLcdStrip = EwUiPrimitives.MakeLcdStrip(_jamLcdWrap);
            AttachDynamicTooltip(_jamLcdStrip, out _lcdTipTitle, out _lcdTipBody);
            _lcdTipTitle.Text = "EA & Airframe Telemetry";
            body.Children.Add(_jamLcdStrip);

            // Split jammer emitter mini-switches
            _jamEmittersDivider = MakeDivider();
            _jamEmittersDivider.Margin = new Thickness(0f, 6f, 0f, 5f);
            _jamEmittersDivider.Visibility = Visibility.Collapsed;
            body.Children.Add(_jamEmittersDivider);

            _jamEmittersWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            body.Children.Add(_jamEmittersWrap);

            return card;
        }

        private void RefreshJammerCard()
        {
            bool show = _hasOffensiveEcm || _hasDefensiveEcm;
            SetVisibility(_jamCard, show ? Visibility.Visible : Visibility.Collapsed);
            if (!show)
                return;

            SetText(_jamCardTitle, _hasOffensiveEcm ? "JAMMERS / EA" : "DEFENSIVE ECM");
            SetVisibility(_offJamSection, _hasOffensiveEcm ? Visibility.Visible : Visibility.Collapsed);

            bool emcon = EwUnitStateManager.IsUnitEmconCommanded(_unit);
            bool hasPodState = false;
            UnitPodAndSurgeState st = default;
            bool isActivelyJamming = false;
            bool hasAnyLcdItem = false;
            _tmpSb.Clear();

            if (_hasOffensiveEcm)
            {
                hasPodState = EwMultiPodAndSurgeManager.GetPodAndEscortSummary(_unit, out st);
                EwMultiPodAndSurgeManager.GetThermalState(_unit, out float heat, out bool isSurging, out bool isOverheated);
                int heatPct = (int)Math.Round(Clamp01(heat) * 100f);
                string heatSub = isOverheated ? $"COOL {heatPct}%" : $"HEAT {heatPct}%";

                isActivelyJamming = hasPodState && st.PrimaryJammer != null;
                if (isOverheated)
                {
                    EwUiPrimitives.SetPushKeyState(_surgeKey, EwKeyTone.Alert, "COOL", heatSub, enabled: false);
                    EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, "COOLING", EwPillTone.Bad);
                }
                else if (isSurging)
                {
                    EwUiPrimitives.SetPushKeyState(_surgeKey, EwKeyTone.Active, "SURGE!", heatSub, enabled: true);
                    EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, "SURGING", EwPillTone.Warn);
                }
                else if (!isActivelyJamming)
                {
                    EwUiPrimitives.SetPushKeyState(_surgeKey, EwKeyTone.Off, "SURGE", heatSub, enabled: false);
                    EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, emcon ? "EMCON" : "STANDBY", emcon ? EwPillTone.Warn : EwPillTone.Neutral);
                }
                else
                {
                    EwUiPrimitives.SetPushKeyState(_surgeKey, EwKeyTone.Off, "SURGE", heatSub, enabled: true);
                    EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, "JAMMING", EwPillTone.Purple);
                }

                // Wide / Spot & Focus Band trays
                JammerEnergyMode jm = EwUnitStateManager.GetEffectiveJammerMode(_unit);
                JammerFocusBand fb = EwUnitStateManager.GetEffectiveJammerFocusBand(_unit);
                EwUiPrimitives.SetSegButtonState(_jamWideSeg, jm == JammerEnergyMode.Wide);
                EwUiPrimitives.SetSegButtonState(_jamSpotSeg, jm == JammerEnergyMode.Spot);

                SetVisibility(_focusBandRow, jm == JammerEnergyMode.Spot ? Visibility.Visible : Visibility.Collapsed);
                if (jm == JammerEnergyMode.Spot)
                {
                    EwUiPrimitives.SetSegButtonState(_focusAutoSeg, fb == JammerFocusBand.Auto);
                    EwUiPrimitives.SetSegButtonState(_focusAirSeg, fb == JammerFocusBand.AirSearch);
                    EwUiPrimitives.SetSegButtonState(_focusFcSeg, fb == JammerFocusBand.FireControl);
                    EwUiPrimitives.SetSegButtonState(_focusSeekSeg, fb == JammerFocusBand.MissileSeekers);
                }

                // Pod Strategy tray
                bool showStrat = _hasOffensiveOrUniEcm && (_isAirborneHost || _primaryEcmProfile.Architecture == EcmArchitecture.MultiBeamAESA);
                SetVisibility(_podStratRow, showStrat ? Visibility.Visible : Visibility.Collapsed);
                if (showStrat)
                {
                    AirbornePodStrategy ps = EwUnitStateManager.GetEffectivePodStrategy(_unit);
                    EwUiPrimitives.SetSegButtonState(_stratSplitSeg, ps == AirbornePodStrategy.AutoSplit);
                    EwUiPrimitives.SetSegButtonState(_stratCorrSeg, ps == AirbornePodStrategy.FullCorridor);
                    SetVisibility(_stratEcoSeg.Button, _isAirborneHost ? Visibility.Visible : Visibility.Collapsed);
                    if (_isAirborneHost)
                        EwUiPrimitives.SetSegButtonState(_stratEcoSeg, ps == AirbornePodStrategy.EcoLoiter);
                }

                // EA Mission Mode tray
                bool showEa = EwConfig.EnableC2Attack && EwUnitStateManager.HasUnitC2AttackCapability(_unit);
                SetVisibility(_eaModeRow, showEa ? Visibility.Visible : Visibility.Collapsed);
                if (showEa)
                {
                    AirborneEaMode eaMode = EwUnitStateManager.GetEffectiveEaMode(_unit);
                    EwUiPrimitives.SetSegButtonState(_eaRdrSeg, eaMode == AirborneEaMode.RadarEa);
                    EwUiPrimitives.SetSegButtonState(_eaC2Seg, eaMode == AirborneEaMode.C2Attack);
                    EwUiPrimitives.SetSegButtonState(_eaMixSeg, eaMode == AirborneEaMode.Hybrid);
                    EwC2AttackManager.GetJammerDisruptedSummary(_unit, out int totalC2, out int isoC2);
                    SetText(_eaDisruptText, isoC2 > 0 ? $"{totalC2} C2 · {isoC2} ISO" : $"{totalC2} C2");
                    _eaDisruptText.Foreground = isoC2 > 0 ? EwTheme.RedFg : (totalC2 > 0 ? EwTheme.SandActive : EwTheme.TextMuted);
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

                // LCD readout strip (hide dormant placeholders!)
                if (hasPodState)
                {
                    bool showPod = st.TotalOffensivePods > 0;
                    int activePods = st.CorridorPodCount + st.SecondaryPodCount;
                    SetVisibility(_lcdPodText, showPod ? Visibility.Visible : Visibility.Collapsed);
                    if (showPod)
                    {
                        SetText(_lcdPodText, isActivelyJamming ? $"POD {activePods}/{st.TotalOffensivePods}" : $"POD 0/{st.TotalOffensivePods}");
                        _lcdPodText.Foreground = isActivelyJamming ? EwTheme.TextLight : EwTheme.TextMuted;
                        hasAnyLcdItem = true;
                    }

                    bool showEsc = isActivelyJamming && st.EffectiveCoverRangeNm > 0.1f;
                    SetLcdSlot(_lcdEscSep, _lcdEscText, showEsc, hasAnyLcdItem,
                        $"ESC {st.EffectiveCoverRangeNm:0}nm ({st.ScreenedFriendlyCount})",
                        st.ScreenedFriendlyCount > 0 ? EwTheme.GreenFg : EwTheme.CyanFg);
                    if (showEsc) hasAnyLcdItem = true;

                    bool showSplit = isActivelyJamming && st.SecondaryPodCount > 0;
                    SetLcdSlot(_lcdSplitSep, _lcdSplitText, showSplit, hasAnyLcdItem,
                        $"COR {st.CorridorPodCount} / SEC {st.SecondaryPodCount}", EwTheme.PurpleFg);
                    if (showSplit) hasAnyLcdItem = true;

                    bool showBeam = isActivelyJamming && st.PrimaryArchitecture == EcmArchitecture.MultiBeamAESA;
                    if (showBeam)
                    {
                        int activeB = Math.Max(1, st.ActiveVirtualBeamCount);
                        string bTxt = st.UncoveredThreatBearingCount > 0
                            ? $"BM {activeB}/3 SAT+{st.UncoveredThreatBearingCount}"
                            : $"BM {activeB}/3";
                        SetLcdSlot(_lcdBeamSep, _lcdBeamText, true, hasAnyLcdItem, bTxt,
                            st.UncoveredThreatBearingCount > 0 ? EwTheme.SandActive : EwTheme.CyanFg);
                        hasAnyLcdItem = true;
                    }
                    else
                    {
                        SetLcdSlot(_lcdBeamSep, _lcdBeamText, false, hasAnyLcdItem, null, EwTheme.CyanFg);
                    }

                    string bands = isActivelyJamming ? EwBands.Format(st.FocusedBandMask) : string.Empty;
                    bool showThr = !string.IsNullOrEmpty(bands);
                    SetLcdSlot(_lcdThrSep, _lcdThrText, showThr, hasAnyLcdItem, $"THR {bands}", EwTheme.PurpleFg);
                    if (showThr) hasAnyLcdItem = true;

                    if (_unit is Aircraft ac)
                    {
                        float ratPct = st.LiveRatPowerMult * 100f;
                        SetLcdSlot(_lcdRatSep, _lcdRatText, true, hasAnyLcdItem, $"RAT {ratPct:0}%",
                            ratPct < 90f ? EwTheme.SandActive : EwTheme.TextLight);
                        hasAnyLcdItem = true;

                        string busLabel = st.LiveQuietJamming ? "QUIET BUS" : (st.BusClass == AirframeEwBusClass.HeavyApuBus ? "HVY APU" : "SHRD BUS");
                        SetLcdSlot(_lcdBusSep, _lcdBusText, true, hasAnyLcdItem, busLabel,
                            st.LiveQuietJamming ? EwTheme.GreenFg : (st.BusClass == AirframeEwBusClass.HeavyApuBus ? EwTheme.CyanFg : EwTheme.SandActive));
                        hasAnyLcdItem = true;

                        bool showBank = st.LiveBankRollDeg > 35f && st.LiveBankMaskMult < 0.98f;
                        if (showBank)
                        {
                            float maskDb = 10f * (float)Math.Log10(Math.Max(0.01f, st.LiveBankMaskMult));
                            SetLcdSlot(_lcdBankSep, _lcdBankText, true, hasAnyLcdItem, $"BNK {maskDb:0}dB",
                                st.LiveBankMaskMult < 0.70f ? EwTheme.RedFg : EwTheme.SandActive);
                        }
                        else
                        {
                            SetLcdSlot(_lcdBankSep, _lcdBankText, false, hasAnyLcdItem, null, EwTheme.SandActive);
                        }

                        float fuelPct = (st.LiveFuelDragMult - 1f) * 100f;
                        string altStr = st.LiveAltCoolPct >= 0f ? $"+{st.LiveAltCoolPct:0}%" : $"{st.LiveAltCoolPct:0}%";
                        _tmpSb.Append($"RAT {ratPct:0}% ({ac._velocityInKnots:0} kt) · Fuel drag +{fuelPct:0}% · Alt cool {altStr}\n")
                              .Append($"Bus: {busLabel} · Bank {st.LiveBankRollDeg:0}° (×{st.LiveBankMaskMult:0.00})");
                    }
                    else
                    {
                        SetLcdSlot(_lcdRatSep, _lcdRatText, false, hasAnyLcdItem, null, EwTheme.TextLight);
                        SetLcdSlot(_lcdBusSep, _lcdBusText, false, hasAnyLcdItem, null, EwTheme.GreenFg);
                        SetLcdSlot(_lcdBankSep, _lcdBankText, false, hasAnyLcdItem, null, EwTheme.SandActive);
                        _tmpSb.Append("Escort cover bubble protects ships inside jammer mainlobe/sidelobe geometry. THR lists active hostile bands.");
                    }
                }
                else
                {
                    SetVisibility(_lcdPodText, Visibility.Collapsed);
                    SetLcdSlot(_lcdEscSep, _lcdEscText, false, false, null, EwTheme.GreenFg);
                    SetLcdSlot(_lcdSplitSep, _lcdSplitText, false, false, null, EwTheme.PurpleFg);
                    SetLcdSlot(_lcdBeamSep, _lcdBeamText, false, false, null, EwTheme.CyanFg);
                    SetLcdSlot(_lcdThrSep, _lcdThrText, false, false, null, EwTheme.PurpleFg);
                    SetLcdSlot(_lcdRatSep, _lcdRatText, false, false, null, EwTheme.TextLight);
                    SetLcdSlot(_lcdBusSep, _lcdBusText, false, false, null, EwTheme.GreenFg);
                    SetLcdSlot(_lcdBankSep, _lcdBankText, false, false, null, EwTheme.SandActive);
                }
            }
            else
            {
                SetVisibility(_lcdPodText, Visibility.Collapsed);
                SetLcdSlot(_lcdEscSep, _lcdEscText, false, false, null, EwTheme.GreenFg);
                SetLcdSlot(_lcdSplitSep, _lcdSplitText, false, false, null, EwTheme.PurpleFg);
                SetLcdSlot(_lcdBeamSep, _lcdBeamText, false, false, null, EwTheme.CyanFg);
                SetLcdSlot(_lcdThrSep, _lcdThrText, false, false, null, EwTheme.PurpleFg);
                SetLcdSlot(_lcdRatSep, _lcdRatText, false, false, null, EwTheme.TextLight);
                SetLcdSlot(_lcdBusSep, _lcdBusText, false, false, null, EwTheme.GreenFg);
                SetLcdSlot(_lcdBankSep, _lcdBankText, false, false, null, EwTheme.SandActive);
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

                string decmLabel = emcon
                    ? $"DECM {_lastDecmChancePct:0}% · EMCON"
                    : (sat ? $"DECM {_lastDecmChancePct:0}% · {activeM}/{showCap} SAT"
                    : (activeM > 0 ? $"DECM {_lastDecmChancePct:0}% · {activeM}/{showCap} TRK"
                    : $"DECM {_lastDecmChancePct:0}% · 0/{showCap} RDY"));
                Brush decmBrush = emcon ? EwTheme.SandActive : (sat ? EwTheme.RedFg : (activeM > 0 ? EwTheme.GreenFg : EwTheme.PurpleFg));
                SetLcdSlot(_lcdDecmSep, _lcdDecmText, true, hasAnyLcdItem, decmLabel, decmBrush);
                hasAnyLcdItem = true;

                if (_tmpSb.Length > 0) _tmpSb.Append('\n');
                _tmpSb.Append($"{_lastDecmName}: {_lastDecmChancePct:0}% deception across {_lastDecmBands} RF band(s). Auto-wakes on inbound RF missiles outside EMCON.");

                if (!_hasOffensiveEcm)
                {
                    if (emcon)
                        EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, "EMCON", EwPillTone.Warn);
                    else if (EwUnitStateManager.IsSensorEffectivelyOn(_primaryDefensiveEcm))
                        EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, "ACTIVE", EwPillTone.Purple);
                    else
                        EwUiPrimitives.SetStatusReadout(_jamStatusDot, _jamStatusText, "STANDBY", EwPillTone.Ok);
                }
            }
            else
            {
                SetLcdSlot(_lcdDecmSep, _lcdDecmText, false, hasAnyLcdItem, null, EwTheme.PurpleFg);
            }

            SetVisibility(_jamLcdStrip, hasAnyLcdItem ? Visibility.Visible : Visibility.Collapsed);
            string nextLcdTip = _tmpSb.ToString();
            if (!string.Equals(_lastLcdTip, nextLcdTip, StringComparison.Ordinal))
            {
                _lastLcdTip = nextLcdTip;
                _lcdTipBody.Text = nextLcdTip;
            }

            RefreshEmitterSwitchStates(isJammer: true);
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

        private Border BuildRadarCard()
        {
            Border card = EwUiPrimitives.MakeCard("RADAR & EMCON", EwIconKind.Radar, out StackPanel hdrRight, out StackPanel body);

            // Borderless live spectrum & DL status readout
            StackPanel jamReadout = EwUiPrimitives.MakeStatusReadout("CLEAR", EwPillTone.Ok, out _jamLossDot, out _jamLossText);
            AttachDynamicTooltip(jamReadout, out TextBlock jamLossTipTitle, out _jamLossTipBody);
            jamLossTipTitle.Text = "Live Spectrum Status";
            hdrRight.Children.Add(jamReadout);

            _dlSep = MakeLcdSep();
            hdrRight.Children.Add(_dlSep);

            _dlText = new TextBlock
            {
                Text = "DL 0",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            AttachDynamicTooltip(_dlText, out _dlTipTitle, out _dlTipBody);
            _dlTipTitle.Text = "Datalink / CEC Peers";
            hdrRight.Children.Add(_dlText);

            // C2 victim banner (hidden unless enemy C2 jamming active)
            _c2VictimText = new TextBlock
            {
                Foreground = EwTheme.SandText,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold
            };
            _c2VictimBanner = new Border
            {
                Background = EwTheme.SandActive,
                BorderBrush = EwTheme.SandBorder,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(6f, 3f, 6f, 3f),
                Margin = new Thickness(0f, 0f, 0f, 6f),
                Visibility = Visibility.Collapsed,
                Child = _c2VictimText
            };
            AttachDynamicTooltip(_c2VictimBanner, out TextBlock c2TipTitle, out _c2VictimTipBody);
            c2TipTitle.Text = "Incoming C2 Disruption";
            body.Children.Add(_c2VictimBanner);

            // 4 Square Hardware Master Push-Keys (Icon over label + Top LED strip)
            _keyEmcon = EwUiPrimitives.MakePushKey("EMCON", EwIconKind.Power, () =>
            {
                if (_unit != null) { EwUnitStateManager.ToggleUnitEmcon(_unit); TriggerImmediateRefresh(); }
            }, "EMCON (Emission Control)", "Toggles all radars, jammers, and covert relay OFF on this unit, or restores them.");

            _keyAir = EwUiPrimitives.MakePushKey("AIR", EwIconKind.Air, () =>
            {
                if (_unit != null) { EwUnitStateManager.ToggleUnitAirSearchRadars(_unit); TriggerImmediateRefresh(); }
            }, "Air Search Radars", "Toggles all air-search radars ON or OFF together.");

            _keySurf = EwUiPrimitives.MakePushKey("SURF", EwIconKind.Surf, () =>
            {
                if (_unit != null) { EwUnitStateManager.ToggleUnitSurfaceSearchRadars(_unit); TriggerImmediateRefresh(); }
            }, "Surface Search Radars", "Toggles all surface-search radars ON or OFF together.");

            _keyRelay = EwUiPrimitives.MakePushKey("RELAY", EwIconKind.Relay, () =>
            {
                if (_unit != null) { EwDatalinkRelayManager.ToggleCommsRelay(_unit); TriggerImmediateRefresh(); }
            }, null, null);
            AttachDynamicTooltip(_keyRelay.Button, out _relayTipTitle, out _relayTipBody);

            Grid keysRow = MakeEvenElements(4f, _keyEmcon.Button, _keyAir.Button, _keySurf.Button, _keyRelay.Button);
            keysRow.Margin = new Thickness(0f, 0f, 0f, 7f);
            body.Children.Add(keysRow);

            // Recessed POSTURE tray (MAN / AUTO cleanly tucked under row label)
            _postureLpiSeg = EwUiPrimitives.MakeSegButton("LPI", null, () => SetRadarMode(RadarEnergyMode.Lpi),
                "Stealth Emissions (LPI)", "Reduces transmitter power to shrink enemy ESM detection range at the cost of shorter burn-through against jamming.");
            _postureBalSeg = EwUiPrimitives.MakeSegButton("BAL", null, () => SetRadarMode(RadarEnergyMode.Balanced),
                "Balanced 360°", "Standard full-coverage radar search posture.");
            _postureBurnSeg = EwUiPrimitives.MakeSegButton("BURN", null, () => SetRadarMode(RadarEnergyMode.BurnThrough),
                "Burn-Through", "Focuses array energy into jammed corridors (+34% range) at the cost of flank coverage loss and higher enemy ESM risk.");

            Grid postureRow = EwUiPrimitives.MakeLabeledTrayRow("POSTURE", out _postureSubText, _postureLpiSeg, _postureBalSeg, _postureBurnSeg);
            postureRow.Margin = new Thickness(0f, 0f, 0f, 6f);
            _postureSubText.Visibility = Visibility.Visible;
            _postureSubText.Text = "MANUAL";
            EwUiPrimitives.AttachTooltip(_postureSubText, "Control Mode", "FIXED = mechanically scanned radar (LPI & Burn-Through require PESA/AESA). AUTO-EW = Auto-EW Crew manages posture. LOCKED = player locked knob. MANUAL = manual control.");
            body.Children.Add(postureRow);

            _busCapNote = new TextBlock
            {
                Text = "▲ Shared bus caps Burn-Through at Balanced while jamming",
                Foreground = EwTheme.SandActive,
                FontSize = 8.5f,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0f, 0f, 0f, 5f),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(_busCapNote);

            // 3 compact spectrum impact bars
            var barsGrid = new Grid();
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7f, GridUnitType.Pixel) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(7f, GridUnitType.Pixel) });
            barsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            UIElement cEl = MakeCompactBar("CORR", out _corrBar, out _corrFill, out _, out _corrText);
            UIElement fEl = MakeCompactBar("FLANK", out _flankBar, out _flankFill, out _, out _flankText);
            UIElement eEl = MakeCompactBar("ESM RISK", out _esmBar, out _esmFill, out _, out _esmText);
            Grid.SetColumn(cEl, 0);
            Grid.SetColumn(fEl, 2);
            Grid.SetColumn(eEl, 4);
            barsGrid.Children.Add(cEl);
            barsGrid.Children.Add(fEl);
            barsGrid.Children.Add(eEl);
            body.Children.Add(barsGrid);

            // Split radar emitter mini-switches
            _radarEmittersDivider = MakeDivider();
            _radarEmittersDivider.Margin = new Thickness(0f, 6f, 0f, 5f);
            _radarEmittersDivider.Visibility = Visibility.Collapsed;
            body.Children.Add(_radarEmittersDivider);

            _radarEmittersWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            body.Children.Add(_radarEmittersWrap);

            return card;
        }

        private void RebuildEmitterSwitches()
        {
            _emitterEntries.Clear();
            _seenSensors.Clear();
            _jamEmittersWrap.Children.Clear();
            _radarEmittersWrap.Children.Clear();

            if (_unit?._obp == null)
            {
                SetVisibility(_jamEmittersDivider, Visibility.Collapsed);
                SetVisibility(_radarEmittersDivider, Visibility.Collapsed);
                return;
            }

            int radarCount = AddEmitterSwitches(_unit._obp._searchRadarSystems, isJammer: false, _radarEmittersWrap);
            int jammerCount = AddEmitterSwitches(_unit._obp._ecmSystems, isJammer: true, _jamEmittersWrap);

            SetVisibility(_radarEmittersDivider, radarCount > 0 ? Visibility.Visible : Visibility.Collapsed);
            SetVisibility(_jamEmittersDivider, jammerCount > 0 ? Visibility.Visible : Visibility.Collapsed);
        }

        private int AddEmitterSwitches<T>(List<T> list, bool isJammer, WrapPanel host) where T : SensorSystem
        {
            if (list == null || list.Count == 0)
                return 0;

            _nameCounts.Clear();
            _nameSeen.Clear();

            // First pass: count identical display names so duplicates get clean #1 / #2 suffixes
            for (int i = 0; i < list.Count; i++)
            {
                T sys = list[i];
                if (sys == null || sys.IsDestroyed)
                    continue;
                if (!isJammer && sys is SensorSystemRadar pdCheck && EwUnitStateManager.IsPointDefenseRadar(_unit, pdCheck))
                    continue;
                if (isJammer && sys is SensorSystemECM ecmCheck && ecmCheck._ecm?._ep == null)
                    continue;

                string baseName = CleanEmitterName(sys.DisplayName.Value ?? sys._systemName ?? "Sensor");
                _nameCounts.TryGetValue(baseName, out int c);
                _nameCounts[baseName] = c + 1;
            }

            int added = 0;
            for (int i = 0; i < list.Count; i++)
            {
                T sys = list[i];
                if (sys == null || sys.IsDestroyed || !_seenSensors.Add(sys))
                    continue;

                if (!isJammer && sys is SensorSystemRadar pdCheck && EwUnitStateManager.IsPointDefenseRadar(_unit, pdCheck))
                    continue;

                string fullName = sys.DisplayName.Value ?? sys._systemName ?? "Sensor";
                string baseName = CleanEmitterName(fullName);
                _nameSeen.TryGetValue(baseName, out int seenIdx);
                seenIdx++;
                _nameSeen[baseName] = seenIdx;

                string displayLabel = (_nameCounts.TryGetValue(baseName, out int total) && total > 1)
                    ? $"{baseName} #{seenIdx}"
                    : baseName;

                string tag = null;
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

                SensorSystem captured = sys;
                EwEmitterSwitch sw = EwUiPrimitives.MakeEmitterSwitch(
                    displayLabel,
                    tag,
                    isJammer,
                    () =>
                    {
                        if (_unit != null && captured != null && !captured.IsDestroyed)
                        {
                            EwUnitStateManager.ToggleSingleSensor(_unit, captured);
                            TriggerImmediateRefresh();
                        }
                    },
                    fullName,
                    tipBody);

                _emitterEntries.Add(new EmitterChipEntry
                {
                    Sensor = captured,
                    IsJammer = isJammer,
                    Switch = sw
                });
                host.Children.Add(sw.Button);
                added++;
            }

            return added;
        }

        private static string CleanEmitterName(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return "Sensor";
            string s = raw.Trim();
            string[] suffixes = { " Jammer", " OECM", " DECM", " ECM", " OE" };
            bool stripped = true;
            while (stripped)
            {
                stripped = false;
                for (int i = 0; i < suffixes.Length; i++)
                {
                    string suf = suffixes[i];
                    if (s.EndsWith(suf, StringComparison.OrdinalIgnoreCase) && s.Length > suf.Length)
                    {
                        s = s.Substring(0, s.Length - suf.Length).Trim();
                        stripped = true;
                        break;
                    }
                }
            }
            if (s.Length > 20)
                s = s.Substring(0, 20).Trim();
            return s;
        }

        private void RefreshEmitterSwitchStates(bool isJammer)
        {
            for (int i = 0; i < _emitterEntries.Count; i++)
            {
                EmitterChipEntry entry = _emitterEntries[i];
                if (entry.IsJammer != isJammer)
                    continue;
                if (entry.Sensor == null || entry.Sensor.IsDestroyed)
                {
                    SetVisibility(entry.Switch.Button, Visibility.Collapsed);
                    continue;
                }
                bool on = EwUnitStateManager.IsSensorCommandedOn(entry.Sensor) &&
                          !(entry.Sensor is SensorSystemECM ecmChip && CarrierLaunchStandby.IsSilent(ecmChip));
                if (!entry.LastValid || entry.LastOn != on)
                {
                    entry.LastValid = true;
                    entry.LastOn = on;
                    EwUiPrimitives.SetEmitterSwitchState(entry.Switch, on);
                }
            }
        }

        private void RefreshRadarCard()
        {
            bool show = _hasRadars || _hasRelay || _hasDatalink;
            SetVisibility(_radarCard, show ? Visibility.Visible : Visibility.Collapsed);
            if (!show)
                return;

            // Live jamming loss readout (borderless!)
            bool jammed = EwUnitStateManager.EvaluateLiveIncomingJammers(
                _unit, _primarySearchRadar, in _primaryProfile,
                out int jamCount, out _, out float jamBrg, out _, out float corrLossPct,
                out float jamElevDeg, out float lookUnderLossPct);

            bool hasEmi = EwUnitStateManager.EvaluateLiveFriendlyEmi(
                _unit, out string emiSrc, out string emiRadar, out float emiBrg, out float emiDistNm, out float emiLoss);

            string lossTip;
            if (jammed)
            {
                int trueBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(jamBrg, _unit.Position.Value)) % 360;
                EwUiPrimitives.SetStatusReadout(_jamLossDot, _jamLossText, $"JAM -{corrLossPct:0}%", EwPillTone.Bad);
                lossTip = jamElevDeg >= 3.0f
                    ? $"Hostile jamming @ {trueBrg:000}° ({jamCount} active, {jamElevDeg:0}° elev)\nCorridor loss: -{corrLossPct:0}% · Look-under loss: -{lookUnderLossPct:0}%"
                    : $"Hostile jamming @ {trueBrg:000}° ({jamCount} active)\nCorridor loss: -{corrLossPct:0}%";
            }
            else if (hasEmi)
            {
                int trueEmiBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(emiBrg, _unit.Position.Value)) % 360;
                EwUiPrimitives.SetStatusReadout(_jamLossDot, _jamLossText, $"EMI -{emiLoss:0}%", EwPillTone.Warn);
                lossTip = $"Friendly EMI @ {trueEmiBrg:000}°: {emiSrc} → {emiRadar} (-{emiLoss:0}%, {emiDistNm:0.0} nm)";
            }
            else
            {
                bool emconHdr = EwUnitStateManager.IsUnitEmconCommanded(_unit);
                EwUiPrimitives.SetStatusReadout(_jamLossDot, _jamLossText, emconHdr ? "EMCON" : "CLEAR", emconHdr ? EwPillTone.Warn : EwPillTone.Ok);
                lossTip = emconHdr
                    ? "Unit is in EMCON (radars and jammers silenced)."
                    : "No live hostile jamming or friendly EMI affecting active radars.";
            }
            if (!string.Equals(_lastJamLossTip, lossTip, StringComparison.Ordinal))
            {
                _lastJamLossTip = lossTip;
                _jamLossTipBody.Text = lossTip;
            }

            RefreshDatalinkReadout();

            // C2 victim banner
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

            // 4 Square Hardware Master Push-Keys (ALL unified vanilla Sand when active!)
            bool emconOn = EwUnitStateManager.IsUnitEmconCommanded(_unit);
            EwUiPrimitives.SetPushKeyState(_keyEmcon, emconOn ? EwKeyTone.Active : EwKeyTone.Off);

            bool airOn = HasAnyActiveNonPdRadar(_unit, _unit._obp?._airSearchRadars);
            EwUiPrimitives.SetPushKeyState(_keyAir, (_hasAirRadars && airOn) ? EwKeyTone.Active : EwKeyTone.Off, enabled: _hasAirRadars);

            bool surfOn = HasAnyActiveNonPdRadar(_unit, _unit._obp?._surfaceSearchRadars);
            EwUiPrimitives.SetPushKeyState(_keySurf, (_hasSurfRadars && surfOn) ? EwKeyTone.Active : EwKeyTone.Off, enabled: _hasSurfRadars);

            if (_hasRelay)
            {
                bool damaged = SPEAR.CEC.CecPlugin.IsLoaded && SPEAR.CEC.CecModuleSimulation.BlocksSender(_unit);
                bool relayEmcon = EwDatalinkRelayManager.IsRelayMutedByEmcon(_unit);
                bool manualOff = EwDatalinkRelayManager.IsManualRelayDisabled(_unit);
                EwDatalinkRelayManager.TryGetRelayHubStatus(_unit, out var hub);
                int links = (damaged || relayEmcon || manualOff) ? 0 : (hub.ActivePeerCount + hub.ActiveUplinkCount);
                string rSub = damaged ? "DMG" : (relayEmcon ? "EMC" : (manualOff ? "OFF" : $"{links}/{_relayMaxLinks}"));
                EwKeyTone rTone = damaged ? EwKeyTone.Alert : ((!relayEmcon && !manualOff) ? EwKeyTone.Active : EwKeyTone.Off);
                EwUiPrimitives.SetPushKeyState(_keyRelay, rTone, "RELAY", rSub, enabled: true);

                if (links != _lastRelayLinks)
                {
                    _lastRelayLinks = links;
                    string tierName = _relayMaxLinks == 10 ? "Tier A · Air Gateway" : (_relayMaxLinks == 6 ? "Tier B · Surface Ship" : "Tier C · Aircraft");
                    _relayTipTitle.Text = $"Covert Relay · {tierName}";
                    _relayTipBody.Text = $"{links}/{_relayMaxLinks} slots active. Forwarding works radar-silent without turning radars ON. EMCON mutes relay.";
                }
            }
            else
            {
                EwUiPrimitives.SetPushKeyState(_keyRelay, EwKeyTone.Off, "RELAY", "", enabled: false);
            }

            // Recessed POSTURE tray
            float activeRangeNm = GetActiveSearchRangeNm(_unit, out bool anyActiveSteer, out SensorSystemRadar activeSearch, out RadarEwProfile activeProfile);
            RadarEnergyMode effMode = anyActiveSteer
                ? EwUnitStateManager.GetEffectiveRadarMode(_unit, activeSearch, in activeProfile)
                : RadarEnergyMode.Balanced;

            bool busCapped = EwUnitStateManager.IsRadarBurnThroughCappedByJamBus(_unit);
            RadarEnergyMode unitEff = _anySteerable
                ? EwUnitStateManager.GetEffectiveRadarMode(_unit, _primarySearchRadar, in _primaryProfile)
                : RadarEnergyMode.Balanced;

            EwUiPrimitives.SetSegButtonState(_postureLpiSeg, unitEff == RadarEnergyMode.Lpi, enabled: _anySteerable);
            EwUiPrimitives.SetSegButtonState(_postureBalSeg, unitEff == RadarEnergyMode.Balanced, enabled: true);
            EwUiPrimitives.SetSegButtonState(_postureBurnSeg, unitEff == RadarEnergyMode.BurnThrough, enabled: _anySteerable && !busCapped);

            AutoCrewUnitView radarCrewView = default;
            bool crewActive = EwConfig.EnableAutoEwCrew && EwAutoCrewManager.TryGetUnitView(_unit, out radarCrewView) && radarCrewView.Enabled;
            bool radarLocked = crewActive && (radarCrewView.LockedKnobs & AutoEwKnob.RadarPosture) != 0;
            if (!_anySteerable)
            {
                SetText(_postureSubText, "FIXED");
                _postureSubText.Foreground = EwTheme.TextDim;
            }
            else if (crewActive && !radarLocked)
            {
                SetText(_postureSubText, "AUTO-EW");
                _postureSubText.Foreground = EwTheme.GreenFg;
            }
            else if (crewActive && radarLocked)
            {
                SetText(_postureSubText, "LOCKED");
                _postureSubText.Foreground = EwTheme.CyanFg;
            }
            else
            {
                SetText(_postureSubText, "MANUAL");
                _postureSubText.Foreground = EwTheme.TextDim;
            }

            // 3 compact spectrum impact bars
            if (activeRangeNm <= 0.5f)
            {
                SetBarRatio(_corrBar, _corrFill, 0f, EwTheme.BorderPrimary);
                SetText(_corrText, "OFF");
                SetBarRatio(_flankBar, _flankFill, 0f, EwTheme.BorderPrimary);
                SetText(_flankText, "OFF");
                SetBarRatio(_esmBar, _esmFill, 0f, EwTheme.GreenFg);
                SetText(_esmText, "0nm");
                SetVisibility(_busCapNote, Visibility.Collapsed);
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
                SetText(_esmText, esmGrowthPct > 1f ? $"+{esmGrowthPct:0}%" : (esmGrowthPct < -1f ? $"{esmGrowthPct:0}%" : $"{esmNm:0}nm"));

                SetVisibility(_busCapNote, busCapped ? Visibility.Visible : Visibility.Collapsed);
            }

            RefreshEmitterSwitchStates(isJammer: false);
        }

        private void RefreshDatalinkReadout()
        {
            EwDatalinkManager.EvaluateLiveUnitDatalinkStatus(
                _unit, out int dlJamPeers, out int dlTotalPeers, out _, out _,
                out int dlUplinks, out int dlTier1Jammed, out _, _dlPeerScratch, _dlUplinkScratch);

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

            if (simulatedOutage) { SetText(_dlText, "CEC OFF"); _dlText.Foreground = EwTheme.SandActive; }
            else if (noTactical && dlUplinks == 0) { SetText(_dlText, "DL --"); _dlText.Foreground = EwTheme.TextMuted; }
            else if (!available) { SetText(_dlText, "DL --"); _dlText.Foreground = EwTheme.TextMuted; }
            else if (dlTier1Jammed > 0 || dlJamPeers > 0) { SetText(_dlText, $"DL {dlJamPeers}/{dlTotalPeers}!"); _dlText.Foreground = EwTheme.RedFg; }
            else if (relayedPeers + relayedUplinks > 0) { SetText(_dlText, $"RLY {relayedPeers + relayedUplinks}"); _dlText.Foreground = EwTheme.CyanFg; }
            else if (dlUplinks > 0) { SetText(_dlText, $"UP {dlUplinks}!"); _dlText.Foreground = EwTheme.SandActive; }
            else if (dlTotalPeers > 0) { SetText(_dlText, $"DL {dlTotalPeers}"); _dlText.Foreground = EwTheme.GreenFg; }
            else { SetText(_dlText, "DL 0"); _dlText.Foreground = EwTheme.TextMuted; }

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
                if (rec.Jammed || rec.IsRelayed) continue;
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
                if (!rec.IsRelayed) continue;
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
                if (!rec.Jammed) continue;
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
        // SECTION 5: COUNTER-ARM CARD (ELIGIBLE UNITS ONLY)
        // =====================================================================

        private Border BuildCounterArmCard()
        {
            Border card = EwUiPrimitives.MakeCard("COUNTER-ARM DEFENSE", EwIconKind.Shield, out StackPanel hdrRight, out StackPanel body);

            StackPanel statusReadout = EwUiPrimitives.MakeStatusReadout("OFF", EwPillTone.Neutral, out _carmDot, out _carmStatusText);
            AttachDynamicTooltip(statusReadout, out TextBlock carmTipTitle, out _carmTipBody);
            carmTipTitle.Text = "Counter-ARM Status";
            hdrRight.Children.Add(statusReadout);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _carmOffSeg = EwUiPrimitives.MakeSegButton("OFF", null, () => SetCounterArmMode(CounterArmMode.Off),
                "Counter-ARM: Off", "Manual radar control only; no automatic ARM shutdown.");
            _carmShutoffSeg = EwUiPrimitives.MakeSegButton("SHUTOFF", null, () => SetCounterArmMode(CounterArmMode.AutoShutoff),
                "Counter-ARM: Auto-Shutoff", "Shuts down radars after a human CIC delay (4-10s) when an ARM is detected. Armed SAMs hold on to intercept when capable.");
            _carmBlinkSeg = EwUiPrimitives.MakeSegButton("BLINK", EwIconKind.Blink, () => SetCounterArmMode(CounterArmMode.Blinking),
                "Counter-ARM: 2-Site Blinking", "Alternates radar emissions every 14-18s with a nearby allied land radar site (0.25-8 nmi) to seduce legacy ARMs.");

            Grid doctrineTray = EwUiPrimitives.MakeLabeledTrayRow("DOCTRINE", out _, _carmOffSeg, _carmShutoffSeg, _carmBlinkSeg);
            Grid.SetColumn(doctrineTray, 0);
            row.Children.Add(doctrineTray);

            _carmGrpBtn = EwUiPrimitives.MakeButton("GRP", null, () =>
            {
                if (_unit != null) { EwCounterArmManager.SetGroupMode(_unit, EwCounterArmManager.GetMode(_unit)); TriggerImmediateRefresh(); }
            }, "Apply Nearby", "Applies this site's Counter-ARM mode to allied SAM sites and ground radars in the same formation or within 8 nmi.");
            Grid.SetColumn(_carmGrpBtn, 2);
            row.Children.Add(_carmGrpBtn);

            body.Children.Add(row);
            return card;
        }

        private void RefreshCounterArmCard()
        {
            bool showCarm = EwConfig.EnableCounterArmDoctrine && EwCounterArmManager.IsEligibleUnit(_unit);
            SetVisibility(_carmCard, showCarm ? Visibility.Visible : Visibility.Collapsed);
            if (!showCarm)
                return;

            bool hasPartners = EwCounterArmManager.HasGroupBlinkingOrEligiblePartners(_unit);
            SetVisibility(_carmGrpBtn, hasPartners ? Visibility.Visible : Visibility.Collapsed);
            EwCounterArmManager.TryGetUnitView(_unit, GameTime.missionElapsedTime, out CounterArmUnitView view);
            EwUiPrimitives.SetSegButtonState(_carmOffSeg, view.Mode == CounterArmMode.Off);
            EwUiPrimitives.SetSegButtonState(_carmShutoffSeg, view.Mode == CounterArmMode.AutoShutoff);
            EwUiPrimitives.SetSegButtonState(_carmBlinkSeg, view.Mode == CounterArmMode.Blinking);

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
                    phaseText = "ARMED";
                    phaseTone = EwPillTone.Ok;
                    tipDetail = view.Mode == CounterArmMode.Blinking ? "Standby — 2-Site Blinking armed." : "Standby — Auto-Shutoff armed.";
                    break;
                default:
                    phaseText = string.Equals(view.StatusDetail, "EMCON", StringComparison.OrdinalIgnoreCase) ? "EMCON" : "OFF";
                    phaseTone = EwPillTone.Neutral;
                    tipDetail = phaseText == "EMCON" ? "EMCON active." : "Manual control (Counter-ARM off).";
                    break;
            }
            EwUiPrimitives.SetStatusReadout(_carmDot, _carmStatusText, phaseText, phaseTone);
            if (!string.Equals(_lastCarmTip, tipDetail, StringComparison.Ordinal))
            {
                _lastCarmTip = tipDetail;
                _carmTipBody.Text = tipDetail;
            }
        }

        private void SetCounterArmMode(CounterArmMode mode)
        {
            if (_unit == null) return;
            EwCounterArmManager.SetMode(_unit, mode);
            TriggerImmediateRefresh();
        }

        // =====================================================================
        // SECTION 6: COMPACT INLINE ESM SHORTCUT STRIP
        // =====================================================================

        private Grid BuildEsmShortcutStrip()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4f, GridUnitType.Pixel) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _esmShortcutKey = EwUiPrimitives.MakePushKey(
                "ESM · 0 LIVE",
                EwIconKind.Listen,
                () => EwDrawerShell.OpenTab(EwDrawerTab.Elint, _unit),
                null,
                null,
                compact: true);
            _esmShortcutKey.Button.MinHeight = 30f;

            // Replace inner layout to right-align "OPEN ELINT ▸"
            if (_esmShortcutKey.Button.Content is Grid outer)
            {
                outer.Children.Clear();
                outer.Children.Add(_esmShortcutKey.Led);

                var row = new Grid { Margin = new Thickness(9f, 6f, 9f, 4f), IsHitTestVisible = false };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                _esmShortcutIcon = EwIcons.Create(EwIconKind.Listen, 12f, EwTheme.SandActive);
                _esmShortcutIcon.Margin = new Thickness(0f, 0f, 6f, 0f);
                left.Children.Add(_esmShortcutIcon);

                _esmShortcutText = new TextBlock
                {
                    Text = "ESM · 0 LIVE",
                    Foreground = EwTheme.TextLight,
                    FontSize = 10f,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                left.Children.Add(_esmShortcutText);
                Grid.SetColumn(left, 0);
                row.Children.Add(left);

                var rightHint = new TextBlock
                {
                    Text = "OPEN ELINT ▸",
                    Foreground = EwTheme.TextMuted,
                    FontSize = 9.5f,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(rightHint, 2);
                row.Children.Add(rightHint);

                outer.Children.Add(row);
                _esmShortcutKey.Icon = null;
                _esmShortcutKey.Label = null;
            }

            AttachDynamicTooltip(_esmShortcutKey.Button, out TextBlock esmTipTitle, out _esmTipBody);
            esmTipTitle.Text = "Live ESM / RWR Intercepts";
            Grid.SetColumn(_esmShortcutKey.Button, 0);
            grid.Children.Add(_esmShortcutKey.Button);

            _lookThroughKey = EwUiPrimitives.MakePushKey(
                "LT: AUTO",
                null,
                () =>
                {
                    if (_unit != null) { EwReceiverModel.Toggle(_unit); TriggerImmediateRefresh(); }
                },
                "Look-Through",
                "AUTO briefly pauses SPEAR jamming to listen on passive ESM receivers. CONT keeps jamming uninterrupted.",
                compact: true,
                minWidth: 68f);
            _lookThroughKey.Button.MinHeight = 30f;
            Grid.SetColumn(_lookThroughKey.Button, 2);
            grid.Children.Add(_lookThroughKey.Button);

            return grid;
        }

        private void RefreshEsmShortcutStrip()
        {
            bool hasRf = EwPassiveIntercepts.HasReceiver(_unit, out ReceiverTier tier, out float reception);
            bool hasMaws = MawsEquipmentResolver.HasMaws(_unit);
            bool showEsm = hasRf || hasMaws;
            SetVisibility(_esmStrip, showEsm ? Visibility.Visible : Visibility.Collapsed);
            if (!showEsm)
                return;

            bool passive = hasRf && EwPassiveIntercepts.HasPassiveReceiver(_unit);
            bool receiverActive = hasRf && EwPassiveIntercepts.GetForUnit(_unit, _interceptScratch);
            if (!hasRf)
                _interceptScratch.Clear();

            EwWarningManager.CopyLiveRadarWarnings(_unit, _radarWarnScratch);
            EwWarningManager.CopyLiveTracklessWarnings(_unit, _tracklessScratch);

            int locks = 0, launches = 0, pitbulls = 0, maws = 0, liveCount = 0;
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
                if (rw.State == WarningThreatState.Lock) locks++;
                else if (rw.State == WarningThreatState.Launch) launches++;
            }

            for (int i = 0; i < _tracklessScratch.Count; i++)
            {
                WarningThreatState st = _tracklessScratch[i].State;
                if (st == WarningThreatState.Pitbull) { pitbulls++; liveCount++; }
                else if (st == WarningThreatState.MawsPlume) { maws++; liveCount++; }
            }

            _tmpSb.Clear();
            if (!hasRf && hasMaws)
                _tmpSb.Append(maws > 0 ? $"{maws} MAWS" : "MAWS · 0 LIVE");
            else if (!receiverActive)
                _tmpSb.Append("RECEIVER OFF");
            else
            {
                if (locks > 0) _tmpSb.Append(locks).Append(" LOCK");
                if (launches > 0) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append(launches).Append(" LAUNCH"); }
                if (pitbulls > 0) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append(pitbulls).Append(" PITBULL"); }
                if (maws > 0) { if (_tmpSb.Length > 0) _tmpSb.Append(" · "); _tmpSb.Append(maws).Append(" MAWS"); }
                if (_tmpSb.Length == 0) _tmpSb.Append("ESM · ").Append(liveCount).Append(" LIVE");
            }

            SetText(_esmShortcutText, _tmpSb.ToString());
            bool critical = launches > 0 || pitbulls > 0 || maws > 0;
            EwKeyTone esmTone = critical ? EwKeyTone.Alert : (locks > 0 ? EwKeyTone.Active : EwKeyTone.Off);
            EwUiPrimitives.SetPushKeyState(_esmShortcutKey, esmTone);
            Brush esmFg = critical ? EwTheme.RedFg : (locks > 0 ? EwTheme.SandActive : EwTheme.TextLight);
            _esmShortcutText.Foreground = esmFg;
            _esmShortcutIcon.Fill = critical ? EwTheme.RedFg : EwTheme.SandActive;

            string tip = (!hasRf && hasMaws)
                ? "Click to open ELINT log (MAWS equipped)."
                : (receiverActive
                    ? $"{EwElintSummary.FormatSummary(tier, reception, liveCount, locks, launches, pitbulls, maws, EwWarningManager.HasLiveTracklessWarnings(_unit), _unit.ThreateningMissile != null)}\nClick to open ELINT panel."
                    : "Receiver inactive. Click to open ELINT history.");
            if (!string.Equals(_lastEsmTip, tip, StringComparison.Ordinal))
            {
                _lastEsmTip = tip;
                _esmTipBody.Text = tip;
            }

            bool showLt = passive &&
                          (tier != ReceiverTier.Wideband || EwPassiveIntercepts.NeedsListeningPause(_unit)) &&
                          (_unit._obp?._ecmSystems?.Count ?? 0) > 0;
            SetVisibility(_lookThroughKey.Button, showLt ? Visibility.Visible : Visibility.Collapsed);
            if (showLt)
            {
                bool auto = EwReceiverModel.Auto(_unit);
                EwUiPrimitives.SetPushKeyState(_lookThroughKey, auto ? EwKeyTone.Active : EwKeyTone.Off, auto ? "LT: AUTO" : "LT: CONT");
            }
        }

        private bool HasLiveInterceptForRadar(SensorSystemRadar radar)
        {
            if (radar == null) return false;
            for (int i = 0; i < _interceptScratch.Count; i++)
            {
                var item = _interceptScratch[i];
                if (item.Live && ReferenceEquals(item.Contact.Emitter, radar))
                    return true;
            }
            return false;
        }

        // =====================================================================
        // HELPERS
        // =====================================================================

        private static float GetActiveSearchRangeNm(
            ObjectBase unit, out bool anyActiveSteer, out SensorSystemRadar activeSearch, out RadarEwProfile activeProfile)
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
            if (list == null) return false;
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

        private static Grid MakeEvenElements(float gap, params FrameworkElement[] elements)
        {
            var grid = new Grid();
            for (int i = 0; i < elements.Length; i++)
            {
                if (i > 0)
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap, GridUnitType.Pixel) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
                Grid.SetColumn(elements[i], i * 2);
                grid.Children.Add(elements[i]);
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

        private static TextBlock MakeLcdText(Brush fg)
        {
            return new TextBlock
            {
                Foreground = fg,
                FontSize = 9.5f,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static TextBlock MakeLcdSep()
        {
            return new TextBlock
            {
                Text = " · ",
                Foreground = EwTheme.TextDim,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static void SetLcdSlot(TextBlock sep, TextBlock txt, bool visible, bool needSep, string value, Brush fg)
        {
            SetVisibility(sep, (visible && needSep) ? Visibility.Visible : Visibility.Collapsed);
            SetVisibility(txt, visible ? Visibility.Visible : Visibility.Collapsed);
            if (visible)
            {
                SetText(txt, value);
                if (!ReferenceEquals(txt.Foreground, fg))
                    txt.Foreground = fg;
            }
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
