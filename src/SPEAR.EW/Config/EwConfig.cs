#nullable disable
using BepInEx.Configuration;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.UI;

namespace DynamicEwMod.Config
{
    internal static class EwConfig
    {
        private static ConfigEntry<int> _interceptRetention;
        internal static int InterceptRetentionSeconds => System.Math.Clamp(_interceptRetention?.Value ?? 120, 1, 3600);
        private static ConfigEntry<bool> _enableMod;
        private static ConfigEntry<bool> _enableC2, _external, _overrides;
        private static bool _fallbackC2 = true, _fallbackExternal = true, _fallbackOverrides;

        internal static bool EnableC2Attack
        {
            get => _enableC2?.Value ?? _fallbackC2;
            set { if (_enableC2 != null) _enableC2.Value = value; else _fallbackC2 = value; }
        }

        internal static bool EnableExternalEwProfiles
        {
            get => _external?.Value ?? _fallbackExternal;
            set { if (_external != null) _external.Value = value; else _fallbackExternal = value; }
        }

        internal static bool AllowExternalEwOverrides
        {
            get => _overrides?.Value ?? _fallbackOverrides;
            set { if (_overrides != null) _overrides.Value = value; else _fallbackOverrides = value; }
        }

        private static ConfigEntry<bool> _enableDirectionalJamming;
        private static ConfigEntry<bool> _enableFiniteBandPower;
        private static ConfigEntry<bool> _enableSearchRadarSelfScreening;
        private static ConfigEntry<bool> _enableFriendlyCoBandEmi;
        private static ConfigEntry<bool> _enableBandNormalization;
        private static ConfigEntry<bool> _showLegacyBottomBar;
        private static ConfigEntry<bool> _enableEgBridge;
        private static ConfigEntry<bool> _yieldJammerControlToDcm;
        private static ConfigEntry<bool> _verboseLogging;
        private static ConfigEntry<bool> _enableMapOverlay;
        private static ConfigEntry<bool> _mapShowRadarEnvelope;
        private static ConfigEntry<bool> _mapShowEsmExposure;
        private static ConfigEntry<bool> _mapShowJammerBeams;
        private static ConfigEntry<EwMapScope> _mapOverlayScope;
        private static ConfigEntry<bool> _showMapToggleShortcut;
        private static ConfigEntry<EwRailDockEdge> _railDockEdge;
        private static ConfigEntry<float> _railPosX;
        private static ConfigEntry<float> _railPosY;
        private static ConfigEntry<bool> _enableMissileBonusNormalization;
        private static ConfigEntry<bool> _enableTerminalMissileOverhaul;
        private static ConfigEntry<bool> _enableChaffJammerSynergy;
        private static ConfigEntry<bool> _enableSloppyHoj;
        private static ConfigEntry<bool> _enableStrictDefensiveEmcon;
        private static ConfigEntry<float> _defensiveEcmShutoffDelaySeconds;
        private static ConfigEntry<bool> _enableEscortCoverBubbles;
        private static ConfigEntry<bool> _enableSmartMultiPodFocusing;
        private static ConfigEntry<bool> _enableJammerSurge;
        private static ConfigEntry<bool> _mapShowEscortBubbles;
        private static ConfigEntry<bool> _antiJam, _relaySignature;
        private static ConfigEntry<MapRelayOverlayMode> _relayMode;
        internal static bool EnableAntiJamRelay => _antiJam?.Value ?? true;
        internal static bool EnableRelayEsmSignature => _relaySignature?.Value ?? true;
        internal static MapRelayOverlayMode MapRelayOverlayMode => _relayMode?.Value ?? Physics.MapRelayOverlayMode.SelectedOnly;
        private static ConfigEntry<bool> _enableDatalinkJamming;
        private static ConfigEntry<bool> _enableStrobeTriangulation;
        private static ConfigEntry<bool> _mapShowTriangulationStrobes;
        private static ConfigEntry<bool> _enableAirbornePowerManagement;
        private static ConfigEntry<bool> _enable3DJammingVectors;
        private static ConfigEntry<bool> _enableMultiBeamAndSalvoSaturation;
        private static ConfigEntry<bool> _enableWorkshopErpClamping;
        private static ConfigEntry<bool> _enableRacetrackOrbit;
        private static ConfigEntry<RacetrackSizePreset> _defaultRacetrackPreset;
        private static ConfigEntry<RacetrackPattern> _defaultRacetrackPattern;
        private static ConfigEntry<float> _racetrackAltitudeStepFt;
        private static ConfigEntry<bool> _enableCooperativeShotCaller;
        private static ConfigEntry<bool> _enableShipBacklobeEmiMitigation;
        private static ConfigEntry<bool> _enableOutOfPanelEmiWarnings;
        private static ConfigEntry<bool> _enableEnemyAiEwRacetrack;
        private static ConfigEntry<bool> _enableAutoEwCrew;
        private static ConfigEntry<bool> _enableAiAutoEwCrew;
        internal static bool EnableAutoEwCrew => _enableAutoEwCrew?.Value ?? true;
        internal static bool EnableAiAutoEwCrew => _enableAiAutoEwCrew?.Value ?? true;
        private static ConfigEntry<bool> _enableCounterArmDoctrine;
        private static ConfigEntry<bool> _enableThreeGenArmSeeker;
        private static ConfigEntry<bool> _enableAiCounterArm;
        private static ConfigEntry<bool> _enableMapWarningWedges;
        private static ConfigEntry<bool> _enableRwrAudioTones;
        private static ConfigEntry<float> _rwrAudioVolume;
        private static ConfigEntry<bool> _enableNativeWarningVoice;

        private static bool _fallbackEnableMod = true;
        private static bool _fallbackDirectional = true;
        private static bool _fallbackFiniteBand = true;
        private static bool _fallbackSearchSsj = true;
        private static bool _fallbackFriendlyEmi = true;
        private static bool _fallbackBandNorm = true;
        private static bool _fallbackLegacyBottomBar = false;
        private static bool _fallbackEgBridge = true;
        private static bool _fallbackYieldJammerControlToDcm = true;
        private static bool _fallbackVerbose = false;
        private static bool _fallbackEnableMapOverlay = true;
        private static bool _fallbackMapShowRadarEnvelope = true;
        private static bool _fallbackMapShowEsmExposure = true;
        private static bool _fallbackMapShowJammerBeams = true;
        private static EwMapScope _fallbackMapOverlayScope = EwMapScope.Ship;
        private static bool _fallbackShowMapToggleShortcut = true;
        private static EwRailDockEdge _fallbackRailDockEdge = EwRailDockEdge.Right;
        private static float _fallbackRailPosX = -1f;
        private static float _fallbackRailPosY = EwDrawerState.DefaultRailTopY;
        private static bool _fallbackMissileBonusNorm = true;
        private static bool _fallbackTerminalOverhaul = true;
        private static bool _fallbackChaffSynergy = true;
        private static bool _fallbackSloppyHoj = true;
        private static bool _fallbackStrictDefensiveEmcon = true;
        private static float _fallbackDefensiveShutoffDelay = 6.0f;
        private static bool _fallbackEscortCoverBubbles = true;
        private static bool _fallbackSmartMultiPodFocusing = true;
        private static bool _fallbackJammerSurge = true;
        private static bool _fallbackMapShowEscortBubbles = true;
        private static bool _fallbackDatalinkJamming = true;
        private static bool _fallbackStrobeTriangulation = true;
        private static bool _fallbackMapShowTriangulationStrobes = true;
        private static bool _fallbackAirbornePowerManagement = true;
        private static bool _fallback3DJammingVectors = true;
        private static bool _fallbackMultiBeamAndSalvoSaturation = true;
        private static bool _fallbackWorkshopErpClamping = true;
        private static bool _fallbackRacetrackOrbit = true;
        private static RacetrackSizePreset _fallbackDefaultRacetrackPreset = RacetrackSizePreset.Standard;
        private static RacetrackPattern _fallbackDefaultRacetrackPattern = RacetrackPattern.Trail;
        private static float _fallbackRacetrackAltitudeStepFt = 2000f;
        private static bool _fallbackCooperativeShotCaller = true;
        private static bool _fallbackShipBacklobeEmiMitigation = true;
        private static bool _fallbackOutOfPanelEmiWarnings = true;
        private static bool _fallbackEnemyAiEwRacetrack = true;
        private static bool _fallbackCounterArmDoctrine = true;
        private static bool _fallbackThreeGenArmSeeker = true;
        private static bool _fallbackAiCounterArm = true;
        private static bool _fallbackEnableMapWarningWedges = true;
        private static bool _fallbackEnableRwrAudioTones = true;
        private static float _fallbackRwrAudioVolume = 0.35f;
        private static bool _fallbackEnableNativeWarningVoice = true;

        internal static bool EnableMod
        {
            get => _enableMod != null ? _enableMod.Value : _fallbackEnableMod;
            set { if (_enableMod != null) _enableMod.Value = value; else _fallbackEnableMod = value; }
        }

        internal static bool EnableDirectionalJamming
        {
            get => _enableDirectionalJamming != null ? _enableDirectionalJamming.Value : _fallbackDirectional;
            set { if (_enableDirectionalJamming != null) _enableDirectionalJamming.Value = value; else _fallbackDirectional = value; }
        }

        internal static bool EnableFiniteBandPower
        {
            get => _enableFiniteBandPower != null ? _enableFiniteBandPower.Value : _fallbackFiniteBand;
            set { if (_enableFiniteBandPower != null) _enableFiniteBandPower.Value = value; else _fallbackFiniteBand = value; }
        }

        internal static bool EnableSearchRadarSelfScreening
        {
            get => _enableSearchRadarSelfScreening != null ? _enableSearchRadarSelfScreening.Value : _fallbackSearchSsj;
            set { if (_enableSearchRadarSelfScreening != null) _enableSearchRadarSelfScreening.Value = value; else _fallbackSearchSsj = value; }
        }

        internal static bool EnableFriendlyCoBandEmi
        {
            get => _enableFriendlyCoBandEmi != null ? _enableFriendlyCoBandEmi.Value : _fallbackFriendlyEmi;
            set { if (_enableFriendlyCoBandEmi != null) _enableFriendlyCoBandEmi.Value = value; else _fallbackFriendlyEmi = value; }
        }

        internal static bool EnableBandNormalization
        {
            get => _enableBandNormalization != null ? _enableBandNormalization.Value : _fallbackBandNorm;
            set { if (_enableBandNormalization != null) _enableBandNormalization.Value = value; else _fallbackBandNorm = value; }
        }

        internal static bool ShowLegacyBottomBar
        {
            get => _showLegacyBottomBar != null ? _showLegacyBottomBar.Value : _fallbackLegacyBottomBar;
            set { if (_showLegacyBottomBar != null) _showLegacyBottomBar.Value = value; else _fallbackLegacyBottomBar = value; }
        }

        internal static bool EnableEnergyStripHud
        {
            get => ShowLegacyBottomBar;
            set => ShowLegacyBottomBar = value;
        }

        internal static bool EnableEgBridge
        {
            get => _enableEgBridge != null ? _enableEgBridge.Value : _fallbackEgBridge;
            set { if (_enableEgBridge != null) _enableEgBridge.Value = value; else _fallbackEgBridge = value; }
        }

        internal static bool YieldJammerControlToDcm
        {
            get => _yieldJammerControlToDcm != null ? _yieldJammerControlToDcm.Value : _fallbackYieldJammerControlToDcm;
            set { if (_yieldJammerControlToDcm != null) _yieldJammerControlToDcm.Value = value; else _fallbackYieldJammerControlToDcm = value; }
        }

        internal static bool VerboseLogging
        {
            get => _verboseLogging != null ? _verboseLogging.Value : _fallbackVerbose;
            set { if (_verboseLogging != null) _verboseLogging.Value = value; else _fallbackVerbose = value; }
        }

        internal static bool EnableMapOverlay
        {
            get => _enableMapOverlay != null ? _enableMapOverlay.Value : _fallbackEnableMapOverlay;
            set { if (_enableMapOverlay != null) _enableMapOverlay.Value = value; else _fallbackEnableMapOverlay = value; }
        }

        internal static bool MapShowRadarEnvelope
        {
            get => _mapShowRadarEnvelope != null ? _mapShowRadarEnvelope.Value : _fallbackMapShowRadarEnvelope;
            set { if (_mapShowRadarEnvelope != null) _mapShowRadarEnvelope.Value = value; else _fallbackMapShowRadarEnvelope = value; }
        }

        internal static bool MapShowEsmExposure
        {
            get => _mapShowEsmExposure != null ? _mapShowEsmExposure.Value : _fallbackMapShowEsmExposure;
            set { if (_mapShowEsmExposure != null) _mapShowEsmExposure.Value = value; else _fallbackMapShowEsmExposure = value; }
        }

        internal static bool MapShowJammerBeams
        {
            get => _mapShowJammerBeams != null ? _mapShowJammerBeams.Value : _fallbackMapShowJammerBeams;
            set { if (_mapShowJammerBeams != null) _mapShowJammerBeams.Value = value; else _fallbackMapShowJammerBeams = value; }
        }

        internal static EwMapScope MapOverlayScope
        {
            get => _mapOverlayScope != null ? _mapOverlayScope.Value : _fallbackMapOverlayScope;
            set { if (_mapOverlayScope != null) _mapOverlayScope.Value = value; else _fallbackMapOverlayScope = value; }
        }

        internal static bool MapSelectedUnitOnly
        {
            get => MapOverlayScope == EwMapScope.Ship;
            set => MapOverlayScope = value ? EwMapScope.Ship : EwMapScope.Group;
        }

        internal static bool ShowMapToggleShortcut
        {
            get => _showMapToggleShortcut != null ? _showMapToggleShortcut.Value : _fallbackShowMapToggleShortcut;
            set { if (_showMapToggleShortcut != null) _showMapToggleShortcut.Value = value; else _fallbackShowMapToggleShortcut = value; }
        }

        internal static EwRailDockEdge RailDockEdge
        {
            get
            {
                EwRailDockEdge edge = _railDockEdge != null ? _railDockEdge.Value : _fallbackRailDockEdge;
                return (edge == EwRailDockEdge.Right || edge == EwRailDockEdge.Left || edge == EwRailDockEdge.Floating)
                    ? edge
                    : EwRailDockEdge.Right;
            }
            set
            {
                EwRailDockEdge safe = (value == EwRailDockEdge.Right || value == EwRailDockEdge.Left || value == EwRailDockEdge.Floating)
                    ? value
                    : EwRailDockEdge.Right;
                if (_railDockEdge != null) _railDockEdge.Value = safe;
                else _fallbackRailDockEdge = safe;
            }
        }

        internal static float RailPosX
        {
            get
            {
                float v = _railPosX != null ? _railPosX.Value : _fallbackRailPosX;
                return (float.IsNaN(v) || float.IsInfinity(v) || v < 0f) ? -1f : v;
            }
            set
            {
                float safe = (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) ? -1f : value;
                if (_railPosX != null) _railPosX.Value = safe;
                else _fallbackRailPosX = safe;
            }
        }

        internal static float RailPosY
        {
            get
            {
                float v = _railPosY != null ? _railPosY.Value : _fallbackRailPosY;
                if (float.IsNaN(v) || float.IsInfinity(v))
                    return EwDrawerState.DefaultRailTopY;
                return v < 0f ? 0f : v;
            }
            set
            {
                float safe = (float.IsNaN(value) || float.IsInfinity(value))
                    ? EwDrawerState.DefaultRailTopY
                    : (value < 0f ? 0f : value);
                if (_railPosY != null) _railPosY.Value = safe;
                else _fallbackRailPosY = safe;
            }
        }

        internal static bool EnableMissileBonusNormalization
        {
            get => _enableMissileBonusNormalization != null ? _enableMissileBonusNormalization.Value : _fallbackMissileBonusNorm;
            set { if (_enableMissileBonusNormalization != null) _enableMissileBonusNormalization.Value = value; else _fallbackMissileBonusNorm = value; }
        }

        internal static bool EnableTerminalMissileOverhaul
        {
            get => _enableTerminalMissileOverhaul != null ? _enableTerminalMissileOverhaul.Value : _fallbackTerminalOverhaul;
            set { if (_enableTerminalMissileOverhaul != null) _enableTerminalMissileOverhaul.Value = value; else _fallbackTerminalOverhaul = value; }
        }

        internal static bool EnableChaffJammerSynergy
        {
            get => _enableChaffJammerSynergy != null ? _enableChaffJammerSynergy.Value : _fallbackChaffSynergy;
            set { if (_enableChaffJammerSynergy != null) _enableChaffJammerSynergy.Value = value; else _fallbackChaffSynergy = value; }
        }

        internal static bool EnableSloppyHoj
        {
            get => _enableSloppyHoj != null ? _enableSloppyHoj.Value : _fallbackSloppyHoj;
            set { if (_enableSloppyHoj != null) _enableSloppyHoj.Value = value; else _fallbackSloppyHoj = value; }
        }

        internal static bool EnableStrictDefensiveEmcon
        {
            get => _enableStrictDefensiveEmcon != null ? _enableStrictDefensiveEmcon.Value : _fallbackStrictDefensiveEmcon;
            set { if (_enableStrictDefensiveEmcon != null) _enableStrictDefensiveEmcon.Value = value; else _fallbackStrictDefensiveEmcon = value; }
        }

        internal static float DefensiveEcmShutoffDelaySeconds
        {
            get => _defensiveEcmShutoffDelaySeconds != null ? _defensiveEcmShutoffDelaySeconds.Value : _fallbackDefensiveShutoffDelay;
            set { if (_defensiveEcmShutoffDelaySeconds != null) _defensiveEcmShutoffDelaySeconds.Value = value; else _fallbackDefensiveShutoffDelay = value; }
        }

        internal static bool EnableEscortCoverBubbles
        {
            get => _enableEscortCoverBubbles != null ? _enableEscortCoverBubbles.Value : _fallbackEscortCoverBubbles;
            set { if (_enableEscortCoverBubbles != null) _enableEscortCoverBubbles.Value = value; else _fallbackEscortCoverBubbles = value; }
        }

        internal static bool EnableSmartMultiPodFocusing
        {
            get => _enableSmartMultiPodFocusing != null ? _enableSmartMultiPodFocusing.Value : _fallbackSmartMultiPodFocusing;
            set { if (_enableSmartMultiPodFocusing != null) _enableSmartMultiPodFocusing.Value = value; else _fallbackSmartMultiPodFocusing = value; }
        }

        internal static bool EnableJammerSurge
        {
            get => _enableJammerSurge != null ? _enableJammerSurge.Value : _fallbackJammerSurge;
            set { if (_enableJammerSurge != null) _enableJammerSurge.Value = value; else _fallbackJammerSurge = value; }
        }

        internal static bool MapShowEscortBubbles
        {
            get => _mapShowEscortBubbles != null ? _mapShowEscortBubbles.Value : _fallbackMapShowEscortBubbles;
            set { if (_mapShowEscortBubbles != null) _mapShowEscortBubbles.Value = value; else _fallbackMapShowEscortBubbles = value; }
        }

        internal static bool EnableDatalinkJamming
        {
            get => _enableDatalinkJamming != null ? _enableDatalinkJamming.Value : _fallbackDatalinkJamming;
            set { if (_enableDatalinkJamming != null) _enableDatalinkJamming.Value = value; else _fallbackDatalinkJamming = value; }
        }

        internal static bool EnableStrobeTriangulation
        {
            get => _enableStrobeTriangulation != null ? _enableStrobeTriangulation.Value : _fallbackStrobeTriangulation;
            set { if (_enableStrobeTriangulation != null) _enableStrobeTriangulation.Value = value; else _fallbackStrobeTriangulation = value; }
        }

        internal static bool MapShowTriangulationStrobes
        {
            get => _mapShowTriangulationStrobes != null ? _mapShowTriangulationStrobes.Value : _fallbackMapShowTriangulationStrobes;
            set { if (_mapShowTriangulationStrobes != null) _mapShowTriangulationStrobes.Value = value; else _fallbackMapShowTriangulationStrobes = value; }
        }

        internal static bool EnableAirbornePowerManagement
        {
            get => _enableAirbornePowerManagement != null ? _enableAirbornePowerManagement.Value : _fallbackAirbornePowerManagement;
            set { if (_enableAirbornePowerManagement != null) _enableAirbornePowerManagement.Value = value; else _fallbackAirbornePowerManagement = value; }
        }

        internal static bool Enable3DJammingVectors
        {
            get => _enable3DJammingVectors != null ? _enable3DJammingVectors.Value : _fallback3DJammingVectors;
            set { if (_enable3DJammingVectors != null) _enable3DJammingVectors.Value = value; else _fallback3DJammingVectors = value; }
        }

        internal static bool EnableMultiBeamAndSalvoSaturation
        {
            get => _enableMultiBeamAndSalvoSaturation != null ? _enableMultiBeamAndSalvoSaturation.Value : _fallbackMultiBeamAndSalvoSaturation;
            set { if (_enableMultiBeamAndSalvoSaturation != null) _enableMultiBeamAndSalvoSaturation.Value = value; else _fallbackMultiBeamAndSalvoSaturation = value; }
        }

        internal static bool EnableWorkshopErpClamping
        {
            get => _enableWorkshopErpClamping != null ? _enableWorkshopErpClamping.Value : _fallbackWorkshopErpClamping;
            set { if (_enableWorkshopErpClamping != null) _enableWorkshopErpClamping.Value = value; else _fallbackWorkshopErpClamping = value; }
        }

        internal static bool EnableRacetrackOrbit
        {
            get => _enableRacetrackOrbit != null ? _enableRacetrackOrbit.Value : _fallbackRacetrackOrbit;
            set { if (_enableRacetrackOrbit != null) _enableRacetrackOrbit.Value = value; else _fallbackRacetrackOrbit = value; }
        }

        internal static RacetrackSizePreset DefaultRacetrackPreset
        {
            get => _defaultRacetrackPreset != null ? _defaultRacetrackPreset.Value : _fallbackDefaultRacetrackPreset;
            set { if (_defaultRacetrackPreset != null) _defaultRacetrackPreset.Value = value; else _fallbackDefaultRacetrackPreset = value; }
        }

        internal static RacetrackPattern DefaultRacetrackPattern
        {
            get => _defaultRacetrackPattern != null ? _defaultRacetrackPattern.Value : _fallbackDefaultRacetrackPattern;
            set { if (_defaultRacetrackPattern != null) _defaultRacetrackPattern.Value = value; else _fallbackDefaultRacetrackPattern = value; }
        }

        internal static float RacetrackAltitudeStepFt
        {
            get
            {
                float v = _racetrackAltitudeStepFt != null ? _racetrackAltitudeStepFt.Value : _fallbackRacetrackAltitudeStepFt;
                if (v < 1000f) return 1000f;
                if (v > 4000f) return 4000f;
                return v;
            }
            set
            {
                float clamped = value < 1000f ? 1000f : (value > 4000f ? 4000f : value);
                if (_racetrackAltitudeStepFt != null) _racetrackAltitudeStepFt.Value = clamped;
                else _fallbackRacetrackAltitudeStepFt = clamped;
            }
        }

        internal static bool EnableCooperativeShotCaller
        {
            get => _enableCooperativeShotCaller != null ? _enableCooperativeShotCaller.Value : _fallbackCooperativeShotCaller;
            set { if (_enableCooperativeShotCaller != null) _enableCooperativeShotCaller.Value = value; else _fallbackCooperativeShotCaller = value; }
        }

        internal static bool EnableShipBacklobeEmiMitigation
        {
            get => _enableShipBacklobeEmiMitigation != null ? _enableShipBacklobeEmiMitigation.Value : _fallbackShipBacklobeEmiMitigation;
            set { if (_enableShipBacklobeEmiMitigation != null) _enableShipBacklobeEmiMitigation.Value = value; else _fallbackShipBacklobeEmiMitigation = value; }
        }

        internal static bool EnableOutOfPanelEmiWarnings
        {
            get => _enableOutOfPanelEmiWarnings != null ? _enableOutOfPanelEmiWarnings.Value : _fallbackOutOfPanelEmiWarnings;
            set { if (_enableOutOfPanelEmiWarnings != null) _enableOutOfPanelEmiWarnings.Value = value; else _fallbackOutOfPanelEmiWarnings = value; }
        }

        internal static bool EnableEnemyAiEwRacetrack
        {
            get => _enableEnemyAiEwRacetrack != null ? _enableEnemyAiEwRacetrack.Value : _fallbackEnemyAiEwRacetrack;
            set { if (_enableEnemyAiEwRacetrack != null) _enableEnemyAiEwRacetrack.Value = value; else _fallbackEnemyAiEwRacetrack = value; }
        }

        internal static bool EnableCounterArmDoctrine
        {
            get => _enableCounterArmDoctrine != null ? _enableCounterArmDoctrine.Value : _fallbackCounterArmDoctrine;
            set { if (_enableCounterArmDoctrine != null) _enableCounterArmDoctrine.Value = value; else _fallbackCounterArmDoctrine = value; }
        }

        internal static bool EnableThreeGenArmSeeker
        {
            get => _enableThreeGenArmSeeker != null ? _enableThreeGenArmSeeker.Value : _fallbackThreeGenArmSeeker;
            set { if (_enableThreeGenArmSeeker != null) _enableThreeGenArmSeeker.Value = value; else _fallbackThreeGenArmSeeker = value; }
        }

        internal static bool EnableAiCounterArm
        {
            get => _enableAiCounterArm != null ? _enableAiCounterArm.Value : _fallbackAiCounterArm;
            set { if (_enableAiCounterArm != null) _enableAiCounterArm.Value = value; else _fallbackAiCounterArm = value; }
        }

        internal static bool EnableMapWarningWedges
        {
            get => _enableMapWarningWedges != null ? _enableMapWarningWedges.Value : _fallbackEnableMapWarningWedges;
            set { if (_enableMapWarningWedges != null) _enableMapWarningWedges.Value = value; else _fallbackEnableMapWarningWedges = value; }
        }

        internal static bool EnableRwrAudioTones
        {
            get => _enableRwrAudioTones != null ? _enableRwrAudioTones.Value : _fallbackEnableRwrAudioTones;
            set { if (_enableRwrAudioTones != null) _enableRwrAudioTones.Value = value; else _fallbackEnableRwrAudioTones = value; }
        }

        internal static float RwrAudioVolume
        {
            get
            {
                float v = _rwrAudioVolume != null ? _rwrAudioVolume.Value : _fallbackRwrAudioVolume;
                if (float.IsNaN(v) || float.IsInfinity(v)) return 0.35f;
                return v < 0f ? 0f : (v > 1f ? 1f : v);
            }
            set
            {
                float clamped = float.IsNaN(value) || float.IsInfinity(value) ? 0.35f : (value < 0f ? 0f : (value > 1f ? 1f : value));
                if (_rwrAudioVolume != null) _rwrAudioVolume.Value = clamped;
                else _fallbackRwrAudioVolume = clamped;
            }
        }

        internal static bool EnableNativeWarningVoice
        {
            get => _enableNativeWarningVoice != null ? _enableNativeWarningVoice.Value : _fallbackEnableNativeWarningVoice;
            set { if (_enableNativeWarningVoice != null) _enableNativeWarningVoice.Value = value; else _fallbackEnableNativeWarningVoice = value; }
        }

        internal static void Bind(ConfigFile config)
        {
            if (config == null)
                return;

            var settings = new SPEAR.Game.PillarSettings(config, "EW", "com.dynamicew.seapower");
            _enableC2 = config.Bind("EW", "EnableC2Attack", true, "Enable airborne C2 attack modes and disruption.");
            _external = config.Bind("EW", "EnableExternalEwProfiles", true, "Read EW profiles from checked mods.");
            _overrides = config.Bind("EW", "AllowExternalEwOverrides", false, "Allow INI replacement of built-in EW entries.");
            _enableMod = settings.Bind("General", "EnableMod", true, "Master enable for SP_DynamicEW.");
            _enableDirectionalJamming = settings.Bind("Physics", "EnableDirectionalJamming", true, "Enable mainlobe vs. sidelobe angular jamming attenuation.");
            _enableFiniteBandPower = settings.Bind("Physics", "EnableFiniteBandPower", true, "Divide jammer power across active frequency bands (with MultiBeamAESA exceptions).");
            _enableSearchRadarSelfScreening = settings.Bind("Physics", "EnableSearchRadarSelfScreening", true, "Allow active self-screening jammers to degrade Search Radars.");
            _enableFriendlyCoBandEmi = settings.Bind("Physics", "EnableFriendlyCoBandEmi", true, "Enable friendly co-band electromagnetic interference (EMI).");
            _enableMissileBonusNormalization = settings.Bind("TerminalEW", "EnableMissileBonusNormalization", true, "Normalize missing AntiJammerBonus (1.0 default immunity) on RF/RadioCommand missiles to era-appropriate ECCM values at runtime.");
            _enableTerminalMissileOverhaul = settings.Bind("TerminalEW", "EnableTerminalMissileOverhaul", true, "Replace 3.0 nmi instant sea-dive with continuous SSJ burn-through and deceptive RGPO/VGPO/Cross-Eye wide-miss vector steering.");
            _enableChaffJammerSynergy = settings.Bind("TerminalEW", "EnableChaffJammerSynergy", true, "Active deceptive jamming pulling an RF seeker gate boosts seduction odds of nearby chaff, Nulka, and towed decoys.");
            _enableSloppyHoj = settings.Bind("TerminalEW", "EnableSloppyHoj", true, "Keep passive Home-on-Jam (HOJ) guidance noticeably sloppy/inaccurate until radar burn-through.");
            _enableStrictDefensiveEmcon = settings.Bind("TerminalEW", "EnableStrictDefensiveEmcon", true, "Block auto-enabling ECM in EMCON and automatically turn OFF auto-triggered defensive ECM after RF missile threats pass.");
            _defensiveEcmShutoffDelaySeconds = settings.Bind("TerminalEW", "DefensiveEcmShutoffDelaySeconds", 6.0f, "Seconds after the last inbound RF missile threat clears before auto-triggered defensive ECM turns back OFF.");
            _enableEscortCoverBubbles = settings.Bind("EscortEW", "EnableEscortCoverBubbles", true, "Activate EcmRecord.CoverRange escort screening bubbles for actively jamming Offensive/Universal escorts.");
            _enableSmartMultiPodFocusing = settings.Bind("EscortEW", "EnableSmartMultiPodFocusing", true, "Allow multi-pod EW aircraft/ships to stack simultaneous band capacity and steer spare pods onto secondary threat bearings.");
            _enableJammerSurge = settings.Bind("EscortEW", "EnableJammerSurge", true, "Enable 45-second Jammer Surge overdrive (+85% power) with automatic thermal cooldown.");
            _antiJam = settings.Bind("CommsRelay", "EnableAntiJamRelay", true, "Allow a single relay for disrupted links and network isolation.");
            _relaySignature = settings.Bind("CommsRelay", "EnableRelayEsmSignature", true, "Active relays can be heard by digital passive receivers.");
            _relayMode = settings.Bind("CommsRelay", "MapRelayOverlayMode", Physics.MapRelayOverlayMode.SelectedOnly, "Show selected unit relay paths, anti-jam paths only, or none.");
            _enableDatalinkJamming = settings.Bind("NetworkEW", "EnableDatalinkJamming", true, "Enable CecMod Tier 1-3 datalink and RadioCommand uplink jamming.");
            _interceptRetention = settings.Bind("ESM", "InterceptRetentionSeconds", 120,
                "Mission seconds to keep silent jammer intercepts and paused progress (1-3600).");
            _enableStrobeTriangulation = settings.Bind("NetworkEW", "EnableStrobeTriangulation", true, "Share passive radar and jammer reports as approximate map tracks between connected units.");
            _enableAirbornePowerManagement = settings.Bind("AirborneEW", "EnableAirbornePowerManagement", true, "Enable airborne RAT airspeed-to-power, pod fuel drag, shared electrical/cooling bus, and altitude cooling.");
            _enable3DJammingVectors = settings.Bind("Physics", "Enable3DJammingVectors", true, "Enable 3D jammer elevation cones, 2D fan vs 3D pencil radar altitude separation, and gentle airframe bank masking.");
            _enableMultiBeamAndSalvoSaturation = settings.Bind("EscortEW", "EnableMultiBeamAndSalvoSaturation", true, "Enable single-pod MultiBeamAESA beam splitting (up to 3 beams) and DECM missile salvo saturation.");
            _enableWorkshopErpClamping = settings.Bind("Compatibility", "EnableWorkshopErpClamping", true, "Soft-clamp extreme Workshop ship/air jammer ERP outliers without modifying .ini files.");
            _enableBandNormalization = settings.Bind("Compatibility", "EnableBandNormalization", true, "Normalize unrecognized Workshop radar/ECM frequency strings at runtime.");
            _showLegacyBottomBar = settings.Bind("UI", "ShowLegacyBottomBar", false, "Show the legacy floating Bottom-Bar EW Energy Strip (disabled by default in favor of Unit Status -> Electronic Warfare tab).");
            _enableMapOverlay = settings.Bind("UI", "EnableMapOverlay", true, "Show R.A.T.S.-style EW radar envelopes, Burn-Through wedges, ESM exposure rings, and jammer beams on the tactical map.");
            _mapShowRadarEnvelope = settings.Bind("UI", "MapShowRadarEnvelope", true, "Draw effective radar coverage envelope and Burn-Through wedge on the tactical map.");
            _mapShowEsmExposure = settings.Bind("UI", "MapShowEsmExposure", true, "Draw dashed Enemy ESM Exposure Ring on the tactical map.");
            _mapShowJammerBeams = settings.Bind("UI", "MapShowJammerBeams", true, "Draw active jammer corridors and self-screening halos on the tactical map.");
            _mapShowEscortBubbles = settings.Bind("UI", "MapShowEscortBubbles", true, "Draw active escort cover bubbles on the tactical map.");
            _mapShowTriangulationStrobes = settings.Bind("UI", "MapShowTriangulationStrobes", true, "Draw filtered EW triangulation CEP rings, bearing ticks, and selected-unit cross-fix lines (restyles vanilla uncertainty ellipses when active).");
            _mapOverlayScope = settings.Bind("UI", "MapOverlayScope", EwMapScope.Ship, "Which friendly units render on the EW tactical map overlay: Ship, Group (Task Group), or Fleet.");
            _showMapToggleShortcut = settings.Bind("UI", "ShowMapToggleShortcut", true, "Show the docked EW map toggle button in Sea Power's bottom-right icon bar (Alt+E).");
            _railDockEdge = settings.Bind("UI", "RailDockEdge", EwRailDockEdge.Right, "EW side rail dock state: Right, Left, or Floating. Drag the grip strip at the top of the rail to move, detach, or snap to either screen edge.");
            _railPosX = settings.Bind("UI", "RailPosX", -1f, "Saved logical X position of the floating EW side rail (-1 when docked to Left or Right edge).");
            _railPosY = settings.Bind("UI", "RailPosY", EwDrawerState.DefaultRailTopY, "Saved logical Y position of the EW side rail (defaults to 80 to clear the top clock bar and mid-screen popups).");
            _enableEgBridge = settings.Bind("Compatibility", "EnableEgBridge", true, "Synchronize ExtendedGuidance noise emitters with SP_DynamicEW rules.");
            _yieldJammerControlToDcm = settings.Bind("Compatibility", "YieldJammerControlToDcm", true, "Yield jammer positioning, racetrack orbit, and ON/OFF control on Dynamic Campaign Mod (DCM / Pacific 2027 / Ninesix) managed jammers while keeping SPEAR EW physics and band tuning active.");
            _enableRacetrackOrbit = settings.Bind("Racetrack", "EnableRacetrackOrbit", true, "Enable configurable last-waypoint Racetrack Orbits (EwRacetrackOrbit) for Player & AI aircraft.");
            _defaultRacetrackPreset = settings.Bind("Racetrack", "DefaultRacetrackPreset", RacetrackSizePreset.Standard, "Default racetrack dimensions: Tight (12x4 nm), Standard (20x5 nm), Wide (35x8 nm).");
            _defaultRacetrackPattern = settings.Bind("Racetrack", "DefaultRacetrackPattern", RacetrackPattern.Trail, "Default 2+ aircraft racetrack pattern: Trail (same direction) or CounterRotate (opposite directions).");
            _racetrackAltitudeStepFt = settings.Bind("Racetrack", "RacetrackAltitudeStepFt", 2000f, "Vertical altitude stagger step in feet (clamped 1000-4000 ft) when Stagger Altitude is enabled.");
            _enableCooperativeShotCaller = settings.Bind("ShotCaller", "EnableCooperativeShotCaller", true, "Enable symmetrical Cooperative Shot Caller EW target & band assignment for Air Flights and Ship Task Groups.");
            _enableShipBacklobeEmiMitigation = settings.Bind("ShotCaller", "EnableShipBacklobeEmiMitigation", true, "Prefer outer pickets for S-Band search jamming and shift close escorts to X-Band without moving ships.");
            _enableOutOfPanelEmiWarnings = settings.Bind("ShotCaller", "EnableOutOfPanelEmiWarnings", true, "Play BeingJammed voiceover, RaiseAlert toast, and amber EW ! badge when tight ship formations experience friendly backlobe EMI.");
            _enableEnemyAiEwRacetrack = settings.Bind("Racetrack", "EnableEnemyAiEwRacetrack", true, "Symmetrically replace Enemy AI EW aircraft circular JammerHold with dynamic broadside racetracks.");
            _enableAutoEwCrew = settings.Bind("AutoEwCrew", "EnableAutoEwCrew", true, "Allow crew-paced EW automation. Player units opt in individually.");
            _enableAiAutoEwCrew = settings.Bind("AutoEwCrew", "EnableAiAutoEwCrew", true, "Enable the EW commander on eligible non-player units.");
            _enableCounterArmDoctrine = settings.Bind("CounterARM", "EnableCounterArmDoctrine", true, "Enable crew-delayed Counter-ARM radar shutoff, 2-site blinking, and SAM self-defense triage for land SAM sites and ground radars.");
            _enableThreeGenArmSeeker = settings.Bind("CounterARM", "EnableThreeGenArmSeeker", true, "Enable 3-generation ARM seeker physics (Gen 1 no-memory/blinking, Gen 2 INS coast, Gen 3 terminal MMW radar).");
            _enableAiCounterArm = settings.Bind("CounterARM", "EnableAiCounterArm", true, "Allow AI land SAM batteries and ground radars to use symmetrical crew-delayed Counter-ARM shutoff and blinking.");
            _enableMapWarningWedges = settings.Bind("Warnings", "EnableMapWarningWedges", true, "Show crisp custom RWR/ESM/MAWS bearing warning cones (replaces vanilla red cone) on the 2D tactical map for friendly units, independent of Alt+E overlay.");
            _enableRwrAudioTones = settings.Bind("Warnings", "EnableRwrAudioTones", true, "Play subtle procedural RWR/MAWS audio tones for the currently selected friendly unit.");
            _rwrAudioVolume = settings.Bind("Warnings", "RwrAudioVolume", 0.35f, "Volume multiplier for procedural selected-unit RWR/MAWS tones (0..1).");
            _enableNativeWarningVoice = settings.Bind("Warnings", "EnableNativeWarningVoice", true, "Allow native Sea Power spoken voice callouts for lock, launch, Pitbull, and MAWS warnings.");
            _verboseLogging = settings.Bind("Debug", "VerboseLogging", false, "Log detailed EW diagnostics.");
        }
    }
}
