#nullable disable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Noesis;
using SeaPower;
using SPEAR.Core;

namespace SPEAR.Ai.Doctrine
{
    /// <summary>
    /// Public ViewModel for native Tactical Doctrine dropdown rows rendered by a single runtime
    /// Noesis DataTemplate inside TacticalDoctrineContentView.Resources.
    /// Public visibility is required for NoesisGUI property binding reflection.
    /// </summary>
    public sealed class SpearDoctrineDropdownItem : ITacticalDoctrineItem
    {
        private static readonly List<WeakReference<SpearDoctrineDropdownItem>> LocalizedItems =
            new List<WeakReference<SpearDoctrineDropdownItem>>();

        private readonly Func<bool> _getIsVisible;
        private readonly string _defaultOption;
        private readonly bool _preserveUnknownSelection;
        private readonly Action<string> _onResolvedChanged;
        private SpearDoctrineDropdownItem _parentSetting;
        private IReadOnlyList<string> _optionLabels;
        private bool _isSet;
        private string _selectedOption;
        private string _lastNotifiedResolved;

        public event PropertyChangedEventHandler PropertyChanged;

        private readonly string _label, _tooltip;
        public string Label => SpearText.Get(_label);
        public string Tooltip => SpearText.Get(_tooltip);
        public string OverrideLabel => SpearText.Get("Override");

        internal static void RefreshLocalizedDisplay()
        {
            for (int i = LocalizedItems.Count - 1; i >= 0; i--)
            {
                if (!LocalizedItems[i].TryGetTarget(out SpearDoctrineDropdownItem item))
                {
                    LocalizedItems.RemoveAt(i);
                    continue;
                }

                item.OnPropertyChanged(nameof(Label));
                item.OnPropertyChanged(nameof(Tooltip));
                item.OnPropertyChanged(nameof(OverrideLabel));
                item.OnPropertyChanged(nameof(DisplayOptions));
                // Reapply the selection after Noesis replaces the localized item source.
                item.OnPropertyChanged(nameof(DisplayIndex));
                item.OnPropertyChanged(nameof(DisplayValue));
            }
        }

        private static void TrackForLocalizedRefresh(SpearDoctrineDropdownItem item)
        {
            for (int i = LocalizedItems.Count - 1; i >= 0; i--)
                if (!LocalizedItems[i].TryGetTarget(out _))
                    LocalizedItems.RemoveAt(i);
            LocalizedItems.Add(new WeakReference<SpearDoctrineDropdownItem>(item));
        }

        public IReadOnlyList<string> OptionLabels
        {
            get => _optionLabels;
            set
            {
                if (!ReferenceEquals(_optionLabels, value))
                {
                    _optionLabels = value;
                    OnPropertyChanged();
                    EnsureValidSelection();
                }
            }
        }

        public SpearDoctrineDropdownItem ParentSetting
        {
            get => _parentSetting;
            set
            {
                if (!ReferenceEquals(_parentSetting, value))
                {
                    if (_parentSetting != null)
                        _parentSetting.PropertyChanged -= OnParentChanged;
                    _parentSetting = value;
                    if (_parentSetting != null)
                        _parentSetting.PropertyChanged += OnParentChanged;

                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsOverrideable));
                    OnPropertyChanged(nameof(OverrideVisibility));
                    Refresh();
                }
            }
        }

        public bool IsSet
        {
            get => _isSet;
            set
            {
                if (_isSet != value)
                {
                    _isSet = value;
                    OnPropertyChanged();
                    Refresh();
                }
            }
        }

        public string SelectedOption
        {
            get => _selectedOption;
            set
            {
                if (!string.Equals(_selectedOption, value, StringComparison.Ordinal) && value != null)
                {
                    _selectedOption = value;
                    OnPropertyChanged();
                    Refresh();
                }
            }
        }

        public string ResolvedOption
        {
            get
            {
                if (IsSet)
                    return _selectedOption ?? _defaultOption;
                if (_parentSetting != null)
                    return _parentSetting.ResolvedOption;
                return _selectedOption ?? _defaultOption;
            }
        }

        // The coordinator list includes player-provided names after its first two choices.
        private string DisplayOption(int index) => _preserveUnknownSelection && index >= 2
            ? _optionLabels[index] : SpearText.Get(_optionLabels[index]);

        public IReadOnlyList<string> DisplayOptions
        {
            get
            {
                if (UiLocale.IsEnglish || _optionLabels == null) return _optionLabels;
                var labels = new string[_optionLabels.Count];
                for (int i = 0; i < labels.Length; i++) labels[i] = DisplayOption(i);
                return labels;
            }
        }

        // Bind by index so translated labels never enter doctrine settings or save files.
        public int DisplayIndex
        {
            get
            {
                if (_optionLabels == null) return -1;
                for (int i = 0; i < _optionLabels.Count; i++)
                    if (_optionLabels[i] == SelectedOption) return i;
                return -1;
            }
            set
            {
                if (_optionLabels != null && value >= 0 && value < _optionLabels.Count) SelectedOption = _optionLabels[value];
            }
        }

        public string DisplayValue
        {
            get
            {
                string value = ResolvedOption;
                // A saved or inherited ship name may not be in this unit's list yet.
                if (_preserveUnknownSelection && value != AiAwsMath.CoordinatorAutoValue
                    && value != AiAwsMath.CoordinatorOffValue)
                    return value;
                return SpearText.Get(value);
            }
        }

        public bool IsVisible => _getIsVisible == null || _getIsVisible();

        public bool IsOverrideable => _parentSetting != null;

        public Visibility OverrideVisibility => IsOverrideable ? Visibility.Visible : Visibility.Collapsed;

        public bool IsEnabled => _parentSetting == null || IsSet;

        public SpearDoctrineDropdownItem(
            SpearDoctrineDropdownItem parentSetting,
            string label,
            string tooltip,
            IReadOnlyList<string> optionLabels,
            string defaultOption,
            bool isRoot,
            Func<bool> getIsVisible = null,
            bool preserveUnknownSelection = false,
            Action<string> onResolvedChanged = null)
        {
            _label = label;
            _tooltip = tooltip;
            _optionLabels = optionLabels;
            _defaultOption = defaultOption;
            _getIsVisible = getIsVisible;
            _preserveUnknownSelection = preserveUnknownSelection;
            _onResolvedChanged = onResolvedChanged;
            _selectedOption = defaultOption;
            _isSet = isRoot;
            TrackForLocalizedRefresh(this);
            ParentSetting = parentSetting;
            Refresh();
        }

        private void OnParentChanged(object sender, PropertyChangedEventArgs e)
        {
            Refresh();
        }

        private void EnsureValidSelection()
        {
            if (_optionLabels == null || _optionLabels.Count == 0)
                return;

            for (int i = 0; i < _optionLabels.Count; i++)
            {
                if (string.Equals(_optionLabels[i], _selectedOption, StringComparison.Ordinal))
                    return;
            }

            if (_preserveUnknownSelection && !string.IsNullOrEmpty(_selectedOption))
            {
                // Preserve loaded/saved ship coordinator name across reloads even if the ship list hasn't populated yet.
                var extended = new List<string>(_optionLabels.Count + 1);
                for (int i = 0; i < _optionLabels.Count; i++)
                    extended.Add(_optionLabels[i]);
                extended.Add(_selectedOption);
                _optionLabels = extended;
                OnPropertyChanged(nameof(OptionLabels));
                return;
            }

            _selectedOption = _optionLabels[0];
            OnPropertyChanged(nameof(SelectedOption));
            OnPropertyChanged(nameof(DisplayValue));
            NotifyResolvedChanged();
        }

        public void ResetToDefault()
        {
            if (IsOverrideable)
            {
                ClearOverride();
                return;
            }

            _selectedOption = _defaultOption;
            Refresh();
        }

        public void ClearOverride()
        {
            if (IsOverrideable)
            {
                IsSet = false;
                Refresh();
            }
        }

        public void Refresh()
        {
            if (!IsSet && _parentSetting != null)
            {
                string parentVal = _parentSetting.ResolvedOption;
                if (!string.Equals(_selectedOption, parentVal, StringComparison.Ordinal))
                {
                    _selectedOption = parentVal;
                    OnPropertyChanged(nameof(SelectedOption));
                }
            }

            NotifyResolvedChanged();
            OnPropertyChanged(nameof(IsSet));
            OnPropertyChanged(nameof(IsVisible));
            OnPropertyChanged(nameof(IsOverrideable));
            OnPropertyChanged(nameof(OverrideVisibility));
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(ResolvedOption));
            OnPropertyChanged(nameof(DisplayValue));
        }

        public void SaveOverrideToFile(IniHandler ini, string sectionName, string key)
        {
            if (ini != null && !string.IsNullOrEmpty(sectionName) && !string.IsNullOrEmpty(key))
                ini.writeValue(sectionName, key, SelectedOption ?? _defaultOption);
        }

        public void LoadOverrideFromFile(IniHandler ini, string sectionName, string key)
        {
            if (ini == null || string.IsNullOrEmpty(sectionName) || string.IsNullOrEmpty(key))
                return;

            string loaded = ini.readValue(sectionName, key, _defaultOption, performLogging: false);
            if (!string.IsNullOrEmpty(loaded))
            {
                IsSet = true;
                SelectedOption = loaded;
                EnsureValidSelection();
            }
        }

        private void NotifyResolvedChanged()
        {
            string resolved = ResolvedOption;
            if (!string.Equals(_lastNotifiedResolved, resolved, StringComparison.Ordinal))
            {
                _lastNotifiedResolved = resolved;
                _onResolvedChanged?.Invoke(resolved);
            }
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            if (propertyName == nameof(OptionLabels))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayOptions)));
            if (propertyName == nameof(OptionLabels) || propertyName == nameof(SelectedOption))
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayIndex)));
        }
    }

    internal struct AwsDoctrineSnapshot
    {
        public AwsDoctrineMode AwsMode;
        public SalvoFiringPolicy FastSkimmerPolicy;
        public SalvoFiringPolicy SubsonicAshmPolicy;
        public SalvoFiringPolicy AircraftPolicy;
        public FezMezMode FezMezMode;
        public int MezRadiusNm;
        public string CoordinatorSetting;
        public bool IsCoordinatorOverrideSet;
        public SupportSelfDefenseMode SupportSelfDefense;

        public static AwsDoctrineSnapshot Defaults => new AwsDoctrineSnapshot
        {
            AwsMode = AwsDoctrineMode.AutoSpecial,
            FastSkimmerPolicy = SalvoFiringPolicy.Ssl,
            SubsonicAshmPolicy = SalvoFiringPolicy.Sls,
            AircraftPolicy = SalvoFiringPolicy.Sls,
            FezMezMode = FezMezMode.MezFezSplit,
            MezRadiusNm = AiAwsMath.MezRadiusDefaultNm,
            CoordinatorSetting = AiAwsMath.CoordinatorAutoValue,
            IsCoordinatorOverrideSet = false,
            SupportSelfDefense = SupportSelfDefenseMode.AutoSupport
        };
    }

    internal sealed class SpearAwsDoctrineBag
    {
        internal const string KeyAwsMode = "SpearAwsMode";
        internal const string KeyFastSkimmerSalvo = "SpearFastSkimmerSalvo";
        internal const string KeySubsonicAshmSalvo = "SpearSubsonicAshmSalvo";
        internal const string KeyAircraftSalvo = "SpearAircraftSalvo";
        internal const string KeyFezMezMode = "SpearFezMezMode";
        internal const string KeyMezRadiusNm = "SpearMezRadiusNm";
        internal const string KeyAawCoordinator = "SpearAawCoordinator";
        internal const string KeySupportSelfDefense = "SpearSupportSelfDefense";

        internal static readonly string[] SupportSelfDefenseOptions =
        {
            AiSupportSelfDefenseMath.OptionAutoSupport,
            AiSupportSelfDefenseMath.OptionAlwaysOn,
            AiSupportSelfDefenseMath.OptionOff
        };

        internal static readonly string[] AwsModeOptions =
        {
            "Auto-Special",
            "Auto-Semi-Auto",
            "Auto-SM",
            "Manual"
        };

        internal static readonly string[] SalvoPolicyOptions =
        {
            "SLS",
            "SSL",
            "SSS"
        };

        internal static readonly string[] FezMezModeOptions =
        {
            "Joint (Free)",
            "MEZ / FEZ Split",
            "Hold Outside MEZ"
        };

        internal readonly TacticalDoctrine OwnerDoctrine;
        internal readonly bool IsRoot;
        internal readonly bool IsPlayer;
        internal readonly SpearDoctrineDropdownItem AwsMode;
        internal readonly SpearDoctrineDropdownItem FastSkimmerPolicy;
        internal readonly SpearDoctrineDropdownItem SubsonicAshmPolicy;
        internal readonly SpearDoctrineDropdownItem AircraftPolicy;
        internal readonly SpearDoctrineDropdownItem FezMezMode;
        internal readonly TacticalDoctrineValueViewModel MezRadiusNm;
        internal readonly SpearDoctrineDropdownItem AawCoordinator;
        internal readonly SpearDoctrineDropdownItem SupportSelfDefense;
        internal readonly List<ITacticalDoctrineItem> AllItems;

        // Cached enum snapshot for zero-GC hot-path reads.
        private AwsDoctrineMode _cachedAwsMode = AwsDoctrineMode.AutoSpecial;
        private SalvoFiringPolicy _cachedFastSkimmer = SalvoFiringPolicy.Ssl;
        private SalvoFiringPolicy _cachedSubsonicAshm = SalvoFiringPolicy.Sls;
        private SalvoFiringPolicy _cachedAircraft = SalvoFiringPolicy.Sls;
        private FezMezMode _cachedFezMezMode = Core.FezMezMode.MezFezSplit;
        private string _cachedCoordinator = AiAwsMath.CoordinatorAutoValue;
        private SupportSelfDefenseMode _cachedSupportSelfDefense = SupportSelfDefenseMode.AutoSupport;

        internal SpearAwsDoctrineBag(
            TacticalDoctrine ownerDoctrine,
            SpearAwsDoctrineBag parent,
            bool isRoot,
            bool isPlayer,
            Func<bool> vis,
            Func<bool> aircraftVis)
        {
            OwnerDoctrine = ownerDoctrine;
            IsRoot = isRoot;
            IsPlayer = isPlayer;

            string defaultAwsMode = "Auto-Special";
            string defaultFastSkimmer = "SSL";
            string defaultSubsonic = "SLS";
            string defaultAircraft = "SLS";
            string defaultFezMez = "MEZ / FEZ Split";
            int defaultMezRadius = AiAwsMath.MezRadiusDefaultNm;
            string defaultCoordinator = AiAwsMath.CoordinatorAutoValue;
            string defaultSupportSelfDefense = AiSupportSelfDefenseMath.OptionAutoSupport;

            if (isRoot && isPlayer)
            {
                IniHandler opts = GetOptionsIni();
                if (opts != null)
                {
                    defaultAwsMode = AiAwsMath.FormatAwsMode(
                        AiAwsMath.ParseAwsMode(opts.readValue("Tactics", KeyAwsMode, defaultAwsMode, performLogging: false)));
                    defaultFastSkimmer = AiAwsMath.FormatSalvoPolicy(
                        AiAwsMath.ParseSalvoPolicy(opts.readValue("Tactics", KeyFastSkimmerSalvo, defaultFastSkimmer, performLogging: false), SalvoFiringPolicy.Ssl));
                    defaultSubsonic = AiAwsMath.FormatSalvoPolicy(
                        AiAwsMath.ParseSalvoPolicy(opts.readValue("Tactics", KeySubsonicAshmSalvo, defaultSubsonic, performLogging: false), SalvoFiringPolicy.Sls));
                    defaultAircraft = AiAwsMath.FormatSalvoPolicy(
                        AiAwsMath.ParseSalvoPolicy(opts.readValue("Tactics", KeyAircraftSalvo, defaultAircraft, performLogging: false), SalvoFiringPolicy.Sls));
                    defaultFezMez = AiAwsMath.FormatFezMezMode(
                        AiAwsMath.ParseFezMezMode(opts.readValue("Tactics", KeyFezMezMode, defaultFezMez, performLogging: false)));
                    defaultMezRadius = AiAwsMath.ClampMezRadiusNm(
                        opts.readValue("Tactics", KeyMezRadiusNm, defaultMezRadius, performLogging: false));
                    string savedCoord = opts.readValue("Tactics", KeyAawCoordinator, defaultCoordinator, performLogging: false);
                    if (!string.IsNullOrEmpty(savedCoord))
                        defaultCoordinator = savedCoord;
                    defaultSupportSelfDefense = AiSupportSelfDefenseMath.FormatSupportSelfDefenseMode(
                        AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode(
                            opts.readValue("Tactics", KeySupportSelfDefense, defaultSupportSelfDefense, performLogging: false)));
                }
            }

            AwsMode = new SpearDoctrineDropdownItem(
                parent?.AwsMode,
                "AWS Doctrine Mode",
                "Controls automated AAW SAM release authority: Auto-Special (full auto; Tier 4-5 CMS 0.5x acq / 0.25x delay), Auto-Semi-Auto (prep & alert; Ctrl+Shift+A to authorize), Auto-SM (auto vs missiles only), or Manual.",
                AwsModeOptions,
                defaultAwsMode,
                isRoot,
                vis,
                preserveUnknownSelection: false,
                onResolvedChanged: v => _cachedAwsMode = AiAwsMath.ParseAwsMode(v));

            FastSkimmerPolicy = new SpearDoctrineDropdownItem(
                parent?.FastSkimmerPolicy,
                "Fast / Sea-Skimmer Salvo",
                "Wave cadence vs incoming missiles >= Mach 1.5 or <= 150 ft. WRA Count / HitProbability still controls total saturation ceiling.",
                SalvoPolicyOptions,
                defaultFastSkimmer,
                isRoot,
                vis,
                preserveUnknownSelection: false,
                onResolvedChanged: v => _cachedFastSkimmer = AiAwsMath.ParseSalvoPolicy(v, SalvoFiringPolicy.Ssl));

            SubsonicAshmPolicy = new SpearDoctrineDropdownItem(
                parent?.SubsonicAshmPolicy,
                "Subsonic AShM Salvo",
                "Wave cadence vs subsonic anti-ship missiles above 150 ft. WRA Count / HitProbability still controls total saturation ceiling.",
                SalvoPolicyOptions,
                defaultSubsonic,
                isRoot,
                vis,
                preserveUnknownSelection: false,
                onResolvedChanged: v => _cachedSubsonicAshm = AiAwsMath.ParseSalvoPolicy(v, SalvoFiringPolicy.Sls));

            AircraftPolicy = new SpearDoctrineDropdownItem(
                parent?.AircraftPolicy,
                "Hostile Aircraft Salvo",
                "Wave cadence vs hostile aircraft and helicopters. WRA Count / HitProbability still controls total saturation ceiling.",
                SalvoPolicyOptions,
                defaultAircraft,
                isRoot,
                vis,
                preserveUnknownSelection: false,
                onResolvedChanged: v => _cachedAircraft = AiAwsMath.ParseSalvoPolicy(v, SalvoFiringPolicy.Sls));

            FezMezMode = new SpearDoctrineDropdownItem(
                parent?.FezMezMode,
                "FEZ / MEZ Deconfliction",
                "Coordinates surface SAM engagement zone (MEZ) with friendly CAP fighter engagement zone (FEZ). Incoming missiles are always exempt.",
                FezMezModeOptions,
                defaultFezMez,
                isRoot,
                vis,
                preserveUnknownSelection: false,
                onResolvedChanged: v => _cachedFezMezMode = AiAwsMath.ParseFezMezMode(v));

            MezRadiusNm = new TacticalDoctrineValueViewModel(
                parent?.MezRadiusNm,
                KeyMezRadiusNm,
                "Doctrine" + KeyMezRadiusNm,
                defaultMezRadius,
                isRoot,
                vis);

            AawCoordinator = new SpearDoctrineDropdownItem(
                parent?.AawCoordinator,
                "Area-AAW Coordinator",
                "Elects the Area Air Warfare Coordinator (AAWC) allocating tracks across linked Tier 4-5 surface escorts.",
                BuildCoordinatorOptions(ownerDoctrine),
                defaultCoordinator,
                isRoot,
                vis,
                preserveUnknownSelection: true,
                onResolvedChanged: v => _cachedCoordinator = string.IsNullOrEmpty(v) ? AiAwsMath.CoordinatorAutoValue : v);

            SupportSelfDefense = new SpearDoctrineDropdownItem(
                parent?.SupportSelfDefense,
                "Support Aircraft ROE",
                "Controls self-defense posture for tankers, EW jammers, and support aircraft: Auto (Support) restricts support airframes to observed Hostile Act/Intent self-defense (with safe-orbit reactive SEAD ARMs for EW); Self-Defense Only enforces it on all aircraft; Standard uses vanilla targeting.",
                SupportSelfDefenseOptions,
                defaultSupportSelfDefense,
                isRoot,
                aircraftVis,
                preserveUnknownSelection: false,
                onResolvedChanged: v => _cachedSupportSelfDefense = AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode(v));

            AllItems = new List<ITacticalDoctrineItem>(8)
            {
                AwsMode,
                FastSkimmerPolicy,
                SubsonicAshmPolicy,
                AircraftPolicy,
                FezMezMode,
                MezRadiusNm,
                AawCoordinator,
                SupportSelfDefense
            };

            SyncCaches();
        }

        private void SyncCaches()
        {
            _cachedAwsMode = AiAwsMath.ParseAwsMode(AwsMode.ResolvedOption);
            _cachedFastSkimmer = AiAwsMath.ParseSalvoPolicy(FastSkimmerPolicy.ResolvedOption, SalvoFiringPolicy.Ssl);
            _cachedSubsonicAshm = AiAwsMath.ParseSalvoPolicy(SubsonicAshmPolicy.ResolvedOption, SalvoFiringPolicy.Sls);
            _cachedAircraft = AiAwsMath.ParseSalvoPolicy(AircraftPolicy.ResolvedOption, SalvoFiringPolicy.Sls);
            _cachedFezMezMode = AiAwsMath.ParseFezMezMode(FezMezMode.ResolvedOption);
            _cachedCoordinator = string.IsNullOrEmpty(AawCoordinator.ResolvedOption)
                ? AiAwsMath.CoordinatorAutoValue
                : AawCoordinator.ResolvedOption;
            _cachedSupportSelfDefense = AiSupportSelfDefenseMath.ParseSupportSelfDefenseMode(SupportSelfDefense.ResolvedOption);
        }

        internal AwsDoctrineSnapshot GetSnapshot()
        {
            return new AwsDoctrineSnapshot
            {
                AwsMode = _cachedAwsMode,
                FastSkimmerPolicy = _cachedFastSkimmer,
                SubsonicAshmPolicy = _cachedSubsonicAshm,
                AircraftPolicy = _cachedAircraft,
                FezMezMode = _cachedFezMezMode,
                MezRadiusNm = AiAwsMath.ClampMezRadiusNm(MezRadiusNm.ResolvedValue),
                CoordinatorSetting = _cachedCoordinator,
                IsCoordinatorOverrideSet = AawCoordinator.IsSet,
                SupportSelfDefense = _cachedSupportSelfDefense
            };
        }

        internal void SetParent(SpearAwsDoctrineBag parent)
        {
            AwsMode.ParentSetting = parent?.AwsMode;
            FastSkimmerPolicy.ParentSetting = parent?.FastSkimmerPolicy;
            SubsonicAshmPolicy.ParentSetting = parent?.SubsonicAshmPolicy;
            AircraftPolicy.ParentSetting = parent?.AircraftPolicy;
            FezMezMode.ParentSetting = parent?.FezMezMode;
            MezRadiusNm.ParentSetting = parent?.MezRadiusNm;
            AawCoordinator.ParentSetting = parent?.AawCoordinator;
            SupportSelfDefense.ParentSetting = parent?.SupportSelfDefense;
            SyncCaches();
        }

        internal void RefreshCoordinatorOptions(TacticalDoctrine ownerDoctrine)
        {
            AawCoordinator.OptionLabels = BuildCoordinatorOptions(ownerDoctrine);
        }

        internal void ResetToDefaults()
        {
            if (IsRoot)
            {
                if (!IsPlayer)
                    return;

                AwsMode.SelectedOption = "Auto-Special";
                FastSkimmerPolicy.SelectedOption = "SSL";
                SubsonicAshmPolicy.SelectedOption = "SLS";
                AircraftPolicy.SelectedOption = "SLS";
                FezMezMode.SelectedOption = "MEZ / FEZ Split";
                MezRadiusNm.Value = AiAwsMath.MezRadiusDefaultNm;
                AawCoordinator.SelectedOption = AiAwsMath.CoordinatorAutoValue;
                SupportSelfDefense.SelectedOption = AiSupportSelfDefenseMath.OptionAutoSupport;
                AwsMode.Refresh();
                FastSkimmerPolicy.Refresh();
                SubsonicAshmPolicy.Refresh();
                AircraftPolicy.Refresh();
                FezMezMode.Refresh();
                MezRadiusNm.Refresh();
                AawCoordinator.Refresh();
                SupportSelfDefense.Refresh();
            }
            else
            {
                AwsMode.ClearOverride();
                FastSkimmerPolicy.ClearOverride();
                SubsonicAshmPolicy.ClearOverride();
                AircraftPolicy.ClearOverride();
                FezMezMode.ClearOverride();
                MezRadiusNm.ClearOverride();
                AawCoordinator.ClearOverride();
                SupportSelfDefense.ClearOverride();
            }
            SyncCaches();
        }

        internal void SaveGlobalToOptions(IniHandler optionsIni)
        {
            if (!IsRoot || !IsPlayer || optionsIni == null)
                return;

            optionsIni.writeValue("Tactics", KeyAwsMode, AiAwsMath.FormatAwsMode(_cachedAwsMode));
            optionsIni.writeValue("Tactics", KeyFastSkimmerSalvo, AiAwsMath.FormatSalvoPolicy(_cachedFastSkimmer));
            optionsIni.writeValue("Tactics", KeySubsonicAshmSalvo, AiAwsMath.FormatSalvoPolicy(_cachedSubsonicAshm));
            optionsIni.writeValue("Tactics", KeyAircraftSalvo, AiAwsMath.FormatSalvoPolicy(_cachedAircraft));
            optionsIni.writeValue("Tactics", KeyFezMezMode, AiAwsMath.FormatFezMezMode(_cachedFezMezMode));
            optionsIni.writeValue("Tactics", KeyMezRadiusNm, AiAwsMath.ClampMezRadiusNm(MezRadiusNm.Value));
            optionsIni.writeValue("Tactics", KeyAawCoordinator, AawCoordinator.SelectedOption ?? AiAwsMath.CoordinatorAutoValue);
            optionsIni.writeValue("Tactics", KeySupportSelfDefense, AiSupportSelfDefenseMath.FormatSupportSelfDefenseMode(_cachedSupportSelfDefense));
        }

        internal void SaveOverridesToFile(IniHandler ini, string sectionName)
        {
            if (IsRoot || ini == null || string.IsNullOrEmpty(sectionName))
                return;

            if (AwsMode.IsSet) AwsMode.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeyAwsMode);
            if (FastSkimmerPolicy.IsSet) FastSkimmerPolicy.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeyFastSkimmerSalvo);
            if (SubsonicAshmPolicy.IsSet) SubsonicAshmPolicy.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeySubsonicAshmSalvo);
            if (AircraftPolicy.IsSet) AircraftPolicy.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeyAircraftSalvo);
            if (FezMezMode.IsSet) FezMezMode.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeyFezMezMode);
            if (MezRadiusNm.IsSet) MezRadiusNm.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeyMezRadiusNm);
            if (AawCoordinator.IsSet) AawCoordinator.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeyAawCoordinator);
            if (SupportSelfDefense.IsSet) SupportSelfDefense.SaveOverrideToFile(ini, sectionName, "TacticalDoctrine_" + KeySupportSelfDefense);
        }

        internal void LoadOverridesFromFile(IniHandler ini, string sectionName)
        {
            if (IsRoot || ini == null || string.IsNullOrEmpty(sectionName))
                return;

            LoadDropdownIfPresent(ini, sectionName, KeyAwsMode, AwsMode);
            LoadDropdownIfPresent(ini, sectionName, KeyFastSkimmerSalvo, FastSkimmerPolicy);
            LoadDropdownIfPresent(ini, sectionName, KeySubsonicAshmSalvo, SubsonicAshmPolicy);
            LoadDropdownIfPresent(ini, sectionName, KeyAircraftSalvo, AircraftPolicy);
            LoadDropdownIfPresent(ini, sectionName, KeyFezMezMode, FezMezMode);

            string mezKey = "TacticalDoctrine_" + KeyMezRadiusNm;
            if (ini.doesKeyExist(sectionName, mezKey))
            {
                MezRadiusNm.LoadOverrideFromFile(ini, sectionName, mezKey);
                MezRadiusNm.Value = AiAwsMath.ClampMezRadiusNm(MezRadiusNm.Value);
            }

            LoadDropdownIfPresent(ini, sectionName, KeyAawCoordinator, AawCoordinator);
            LoadDropdownIfPresent(ini, sectionName, KeySupportSelfDefense, SupportSelfDefense);
            SyncCaches();
        }

        private static void LoadDropdownIfPresent(IniHandler ini, string sectionName, string shortKey, SpearDoctrineDropdownItem item)
        {
            string fullKey = "TacticalDoctrine_" + shortKey;
            if (ini.doesKeyExist(sectionName, fullKey))
                item.LoadOverrideFromFile(ini, sectionName, fullKey);
        }

        private static IniHandler GetOptionsIni()
        {
            OptionsManager opts = Singleton<OptionsManager>.Instance;
            if (opts == null)
                return null;
            if (opts.OptionsIni == null)
                opts.ReadOptions();
            return opts.OptionsIni;
        }

        private static IReadOnlyList<string> BuildCoordinatorOptions(TacticalDoctrine doctrine)
        {
            var options = new List<string>
            {
                AiAwsMath.CoordinatorAutoValue,
                AiAwsMath.CoordinatorOffValue
            };

            object owner = SpearAwsDoctrineManager.GetDoctrineOwner(doctrine);
            if (owner is UnitFormation formation && formation.Stations != null)
            {
                for (int i = 0; i < formation.Stations.Count; i++)
                {
                    ObjectBase u = formation.Stations[i]?.UnitObject;
                    AddCandidateVessel(options, u);
                }
            }
            else if (owner is Taskforce tf && tf._taskforceUnits != null)
            {
                for (int i = 0; i < tf._taskforceUnits.Count; i++)
                    AddCandidateVessel(options, tf._taskforceUnits[i]);
            }
            else if (owner is ObjectBase unit && unit._taskforce?._taskforceUnits != null)
            {
                for (int i = 0; i < unit._taskforce._taskforceUnits.Count; i++)
                    AddCandidateVessel(options, unit._taskforce._taskforceUnits[i]);
            }

            return options;
        }

        private static void AddCandidateVessel(List<string> options, ObjectBase unit)
        {
            if (unit is not Vessel || unit.IsDestroyed)
                return;

            string name = unit.DisplayNameFull;
            if (string.IsNullOrEmpty(name))
                return;

            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i], name, StringComparison.Ordinal))
                    return;
            }
            options.Add(name);
        }
    }

    /// <summary>
    /// Central registry mapping TacticalDoctrine instances to SpearAwsDoctrineBag instances.
    /// Zero-GC lookup on hot paths; honors mission-authored overrides on both player and AI taskforces.
    /// </summary>
    internal static class SpearAwsDoctrineManager
    {
        private static readonly AccessTools.FieldRef<TacticalDoctrine, object> RefDoctrineOwner =
            AccessTools.FieldRefAccess<TacticalDoctrine, object>("_ownerObject");

        private static readonly AccessTools.FieldRef<TacticalDoctrine, bool> RefDoctrineIsRoot =
            AccessTools.FieldRefAccess<TacticalDoctrine, bool>("_isRoot");

        private static readonly ConditionalWeakTable<TacticalDoctrine, SpearAwsDoctrineBag> Bags =
            new ConditionalWeakTable<TacticalDoctrine, SpearAwsDoctrineBag>();

        internal static object GetDoctrineOwner(TacticalDoctrine doctrine)
        {
            return doctrine != null && RefDoctrineOwner != null ? RefDoctrineOwner(doctrine) : null;
        }

        internal static SpearAwsDoctrineBag TryGetBag(TacticalDoctrine doctrine)
        {
            if (doctrine == null)
                return null;
            return Bags.TryGetValue(doctrine, out SpearAwsDoctrineBag bag) ? bag : null;
        }

        internal static SpearAwsDoctrineBag GetOrCreateBag(TacticalDoctrine doctrine)
        {
            if (doctrine == null)
                return null;

            if (Bags.TryGetValue(doctrine, out SpearAwsDoctrineBag existing))
                return existing;

            bool isRoot = RefDoctrineIsRoot != null && RefDoctrineIsRoot(doctrine);
            object owner = GetDoctrineOwner(doctrine);
            bool isPlayer = IsPlayerOwned(owner);
            SpearAwsDoctrineBag parentBag = doctrine.ParentDoctrine != null
                ? GetOrCreateBag(doctrine.ParentDoctrine)
                : null;

            var bag = new SpearAwsDoctrineBag(
                doctrine,
                parentBag,
                isRoot,
                isPlayer,
                BuildVisibility(owner),
                BuildAircraftVisibility(owner));
            Bags.Add(doctrine, bag);
            return bag;
        }

        internal static AwsDoctrineSnapshot Resolve(ObjectBase unit)
        {
            TacticalDoctrine doctrine = unit?.TacticalDoctrine;
            if (doctrine == null)
                return AwsDoctrineSnapshot.Defaults;

            // Fast zero-GC path if already created; create once if missing so options.ini player defaults apply.
            SpearAwsDoctrineBag bag = GetOrCreateBag(doctrine);
            return bag != null ? bag.GetSnapshot() : AwsDoctrineSnapshot.Defaults;
        }

        internal static AwsDoctrineSnapshot Resolve(UnitFormation formation)
        {
            TacticalDoctrine doctrine = formation?.TacticalDoctrine;
            if (doctrine == null)
                return AwsDoctrineSnapshot.Defaults;

            SpearAwsDoctrineBag bag = GetOrCreateBag(doctrine);
            return bag != null ? bag.GetSnapshot() : AwsDoctrineSnapshot.Defaults;
        }

        internal static AwsDoctrineSnapshot Resolve(Taskforce tf)
        {
            TacticalDoctrine doctrine = tf?.TacticalDoctrine;
            if (doctrine == null)
                return AwsDoctrineSnapshot.Defaults;

            SpearAwsDoctrineBag bag = GetOrCreateBag(doctrine);
            return bag != null ? bag.GetSnapshot() : AwsDoctrineSnapshot.Defaults;
        }

        private static bool IsPlayerOwned(object owner)
        {
            if (owner is Taskforce tf)
                return tf.Side == Taskforce.TfType.Player;
            if (owner is UnitFormation fm)
                return fm._taskforce != null && fm._taskforce.Side == Taskforce.TfType.Player;
            if (owner is ObjectBase ob)
                return ob._taskforce != null && ob._taskforce.Side == Taskforce.TfType.Player;
            return false;
        }

        private static Func<bool> BuildVisibility(object owner)
        {
            if (owner is ObjectBase unit)
                return () => unit is Vessel || unit is LandUnit || unit is Aircraft;
            return () => true;
        }

        private static Func<bool> BuildAircraftVisibility(object owner)
        {
            if (owner is ObjectBase unit)
                return () => unit is Aircraft;
            return () => true;
        }
    }
}
