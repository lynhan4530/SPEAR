#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace DynamicEwMod.UI
{
    internal sealed class EwMapOverlayManager : MonoBehaviour
    {
        private EwMapRenderable _renderable;
        private EwWarningMapRenderable _warningPrimary;
        private EwWarningMapRenderable _warningSecondary;
        private MapSourceSet _boundPrimary;
        private MapSourceSet _boundSecondary;
        private double _lastRebuildTime = -10.0;
        private int _lastSelectedId = -1;
        private bool _forceDirty = true;

        private void OnEnable()
        {
            EwUnitStateManager.StateChanged += OnEwChanged;
            EwUnitStateManager.MapOverlayChanged += OnEwChanged;
        }

        private void OnDisable()
        {
            EwUnitStateManager.StateChanged -= OnEwChanged;
            EwUnitStateManager.MapOverlayChanged -= OnEwChanged;
            DetachAll();
        }

        private void OnDestroy()
        {
            DetachAll();
        }

        private void OnEwChanged()
        {
            _forceDirty = true;
        }

        private void Update()
        {
            if (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))
            {
                if (Input.GetKeyDown(KeyCode.E))
                {
                    EwConfig.EnableMapOverlay = !EwConfig.EnableMapOverlay;
                    EwUnitStateManager.NotifyMapOverlayChanged();
                }
            }

            if (EwRacetrackManager.IsAwaitingMapClick && Input.GetKeyDown(KeyCode.Escape))
            {
                EwRacetrackManager.CancelMapClickSelection();
            }

            MainGameViewModel mgvm = Globals._mainGameViewModel;
            if (mgvm == null || Singleton<ObjectsManager>.Instance == null)
            {
                DetachAll();
                return;
            }

            EwShotCallerManager.Tick((float)GameTime.missionElapsedTime);
            EwCounterArmManager.Tick(GameTime.missionElapsedTime);
            EwDatalinkRelayManager.Tick(GameTime.missionElapsedTime);
            EwC2AttackManager.Tick(GameTime.missionElapsedTime);
            EwAutoCrewManager.Tick(GameTime.missionElapsedTime);
            EwWarningManager.Tick(GameTime.missionElapsedTime, UnityEngine.Time.unscaledTime);

            if (_renderable == null)
                _renderable = new EwMapRenderable();
            if (_warningPrimary == null)
                _warningPrimary = new EwWarningMapRenderable();
            if (_warningSecondary == null)
                _warningSecondary = new EwWarningMapRenderable();

            MapSourceSet primary = mgvm.Map?.Sources;
            MapSourceSet secondary = mgvm.SecondMap?.Sources;
            SyncSourceBindings(primary, secondary);

            EwBottomBarButton.Sync();

            ObjectBase selectedAny = GetSelectedAnyUnit(mgvm);
            ObjectBase selectedContact = (selectedAny != null && !selectedAny.IsPlayerObject) ? selectedAny : null;

            ObjectBase selected = EwUnitStateManager.UiFocusedUnit;
            if (selected == null || selected.IsDestroyed)
                selected = (selectedAny != null && selectedAny.IsPlayerObject) ? selectedAny : null;

            var relaySelection = (selectedAny != null && selectedAny.IsPlayerObject) ? selectedAny : null;
            _warningPrimary.UpdateForMap(mgvm.Map, relaySelection, UnityEngine.Time.unscaledTime);
            _warningSecondary.UpdateForMap(mgvm.SecondMap, relaySelection, UnityEngine.Time.unscaledTime);
            int relayId = relaySelection?.UniqueID ?? -1;
            if (_relaySelection != relayId) { _forceDirty = true; _relaySelection = relayId; }
            int selId = selected != null ? selected.UniqueID : -1;
            if (selId != _lastSelectedId)
            {
                _lastSelectedId = selId;
                _forceDirty = true;
            }
            int selContactId = selectedContact != null ? selectedContact.UniqueID : -1;
            if (selContactId != _lastSelectedContactId)
            {
                _lastSelectedContactId = selContactId;
                _forceDirty = true;
            }

            float mapZoom = mgvm.Map?.DisplayMap != null ? mgvm.Map.DisplayMap.Zoom : 6f;
            double mapLat = mgvm.Map?.DisplayMap != null ? mgvm.Map.DisplayMap.Center._latitude : 0.0;
            if (float.IsNaN(_lastMapZoom) || Math.Abs(mapZoom - _lastMapZoom) > 0.08f ||
                double.IsNaN(_lastMapLat) || Math.Abs(mapLat - _lastMapLat) > 0.5)
            {
                _lastMapZoom = mapZoom;
                _lastMapLat = mapLat;
                _forceDirty = true;
            }

            double now = UnityEngine.Time.unscaledTime;
            EwTriangulationManager.Tick(GameTime.missionElapsedTime);
            if (_forceDirty || now - _lastRebuildTime >= 0.25 || now < _lastRebuildTime)
            {
                _lastRebuildTime = now;
                _forceDirty = false;
                _renderable.Rebuild(selected, GameTime.missionElapsedTime, relaySelection, selectedContact, mapZoom, mapLat);
            }
        }

        private void SyncSourceBindings(MapSourceSet primary, MapSourceSet secondary)
        {
            if (!ReferenceEquals(_boundPrimary, primary))
            {
                if (_boundPrimary != null)
                {
                    if (_renderable != null) _boundPrimary.Remove(_renderable);
                    if (_warningPrimary != null) _boundPrimary.Remove(_warningPrimary);
                }
                _boundPrimary = primary;
                if (_boundPrimary != null)
                {
                    if (_renderable != null) _boundPrimary.Add(_renderable);
                    if (_warningPrimary != null) _boundPrimary.Add(_warningPrimary);
                    _forceDirty = true;
                }
            }

            if (!ReferenceEquals(_boundSecondary, secondary))
            {
                if (_boundSecondary != null)
                {
                    if (_renderable != null) _boundSecondary.Remove(_renderable);
                    if (_warningSecondary != null) _boundSecondary.Remove(_warningSecondary);
                }
                _boundSecondary = secondary;
                if (_boundSecondary != null)
                {
                    if (_renderable != null) _boundSecondary.Add(_renderable);
                    if (_warningSecondary != null) _boundSecondary.Add(_warningSecondary);
                    _forceDirty = true;
                }
            }
        }

        private void DetachAll()
        {
            if (_boundPrimary != null)
            {
                if (_renderable != null) _boundPrimary.Remove(_renderable);
                if (_warningPrimary != null) _boundPrimary.Remove(_warningPrimary);
            }
            if (_boundSecondary != null)
            {
                if (_renderable != null) _boundSecondary.Remove(_renderable);
                if (_warningSecondary != null) _boundSecondary.Remove(_warningSecondary);
            }
            _warningPrimary?.ClearAndDirty();
            _warningSecondary?.ClearAndDirty();
            EwTriangulationEllipseStyle.Reset();
            _boundPrimary = null;
            _boundSecondary = null;
            EwBottomBarButton.Reset();
        }

        private int _relaySelection = -1;
        private int _lastSelectedContactId = -1;
        private float _lastMapZoom = float.NaN;
        private double _lastMapLat = double.NaN;

        private static ObjectBase GetSelectedAnyUnit(MainGameViewModel mgvm)
        {
            var sel = mgvm?.SelectedObject?.Value;
            ObjectBase obj = (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
            if (obj == null || obj.IsDestroyed)
                return null;
            return obj;
        }
    }

    internal sealed class EwMapRenderable : MapRenderable
    {
        private const int MaxUnits = 16;
        private const int MaxRelayOverlayLines = 8;
        private readonly List<ObjectBase> _groupScratch = new(64);
        private readonly RelayHop[] _relayHops = new RelayHop[MaxRelayOverlayLines];
        private readonly List<GeoPosition>[] _relayPoints = new List<GeoPosition>[MaxRelayOverlayLines];
        private readonly ObjectBase[] _lineEnds = new ObjectBase[MaxRelayOverlayLines];
        private readonly ObjectBase[] _lineHubs = new ObjectBase[MaxRelayOverlayLines];
        private readonly RelayReason[] _relayReasons = new RelayReason[MaxRelayOverlayLines];
        private readonly List<GeoPosition> _hubDiamond = new(5);
        private int _relayLineCount;
        private static readonly MapStroke StrokeOth = new MapStroke
        {
            R = 79/255f, G = 209/255f, B = 197/255f, A = .57f,
            NightR = 79/255f, NightG = 209/255f, NightB = 197/255f, NightA = .57f,
            Thickness = 1.5f, DashLength = 7f, GapLength = 5f
        };
        private static readonly MapStroke StrokeBypass = new MapStroke
        {
            R = 56/255f, G = 189/255f, B = 248/255f, A = .82f,
            NightR = 56/255f, NightG = 189/255f, NightB = 248/255f, NightA = .82f,
            Thickness = 2f, DashLength = 7f, GapLength = 4f
        };

        private const int MaxTriangulationFixes = 24;
        private const int MaxRawStrobes = 192;
        private const int MaxTriangulationLines = 32;
        private const int MaxTriangulationTicks = 64;
        private const int MaxTriangulationBrackets = 32;
        private const int CepRingSegments = 32;
        private const int MaxFollowTethers = 16;
        private const int CircleSegments = 72;
        private const double UnityToDegrees = 0.0006047522103382444;
        private const float NmiToUnity = 27.559496f;
        private const float RadToDeg = 57.29578f;

        private sealed class UnitVisualSlot
        {
            internal bool Active;
            internal bool ShowRadarEnvelope;
            internal bool ShowBaselineDash;
            internal bool ShowBurnThroughPie;
            internal bool ShowEsmRing;
            internal bool ShowHostileJamPie;
            internal bool ShowOwnSojPie;
            internal bool ShowSecondarySojPie;
            internal bool ShowVirtualBeam2Pie;
            internal bool ShowVirtualBeam3Pie;
            internal bool ShowOwnSsjHalo;
            internal bool ShowEscortBubble;

            internal RadarEnergyMode RadarMode;
            internal JammerEnergyMode JammerMode;
            internal AirborneEaMode EaMode;
            internal bool IsSurging;

            internal readonly List<GeoPosition> RadarEnvelope = new List<GeoPosition>(CircleSegments);
            internal readonly List<GeoPosition> BaselineRing = new List<GeoPosition>(CircleSegments);
            internal readonly List<GeoPosition> EsmRing = new List<GeoPosition>(CircleSegments);
            internal readonly List<GeoPosition> SsjHaloRing = new List<GeoPosition>(CircleSegments);
            internal readonly List<GeoPosition> EscortBubbleRing = new List<GeoPosition>(CircleSegments);

            internal PieGeometry BurnThroughPie;
            internal PieGeometry HostileJamPie;
            internal PieGeometry OwnSojPie;
            internal PieGeometry SecondarySojPie;
            internal PieGeometry VirtualBeam2Pie;
            internal PieGeometry VirtualBeam3Pie;
        }

        private struct TriangulationFixRenderMeta
        {
            internal TriangulationDisplayMode Mode;
            internal TriangulationFilterInput Filter;
            internal GeoPosition CenterGeo;
            internal float VisualRadiusDeg;
            internal TriangulationSourceKind SourceKind;
        }

        private readonly UnitVisualSlot[] _slots;
        private readonly List<ObjectBase> _candidateUnits = new List<ObjectBase>(16);
        private readonly List<TriangulatedFixRecord> _fixScratch = new List<TriangulatedFixRecord>(MaxTriangulationFixes);
        private readonly List<TriangulationStrobeLine> _strobeScratch = new List<TriangulationStrobeLine>(MaxRawStrobes);
        private readonly HashSet<int> _triScopeIds = new HashSet<int>(64);
        private readonly HashSet<int> _linkedHostIds = new HashSet<int>(MaxTriangulationFixes);
        private readonly Dictionary<int, Vehicle> _vehicleByHostId = new Dictionary<int, Vehicle>(64);
        private readonly Dictionary<int, TriangulationFixRenderMeta> _fixMetaByHostId = new Dictionary<int, TriangulationFixRenderMeta>(MaxTriangulationFixes);
        private readonly List<GeoPosition>[] _strobePoints;
        private readonly TriangulationSourceKind[] _strobeKinds = new TriangulationSourceKind[MaxTriangulationLines];
        private int _activeStrobeLineCount;
        private readonly List<GeoPosition>[] _tickPoints;
        private readonly TriangulationSourceKind[] _tickKinds = new TriangulationSourceKind[MaxTriangulationTicks];
        private readonly bool[] _tickIsReceiverStub = new bool[MaxTriangulationTicks];
        private int _activeTickCount;
        private readonly List<GeoPosition>[] _bracketPoints;
        private readonly TriangulationSourceKind[] _bracketKinds = new TriangulationSourceKind[MaxTriangulationBrackets];
        private int _activeBracketCount;
        private readonly List<GeoPosition>[] _fallbackCepRings;
        private readonly TriangulationSourceKind[] _fallbackCepKinds = new TriangulationSourceKind[MaxTriangulationFixes];
        private readonly bool[] _fallbackCepExpanded = new bool[MaxTriangulationFixes];
        private int _activeFallbackCepCount;
        private readonly List<FollowTetherRenderData> _followTetherScratch = new List<FollowTetherRenderData>(MaxFollowTethers);
        private readonly List<GeoPosition>[] _followTetherPoints;
        private readonly List<GeoPosition>[] _followAnchorRings;
        private int _activeFollowTetherCount;
        private readonly List<GeoPosition> _aimPreviewRing = new List<GeoPosition>(CircleSegments);
        private readonly List<GeoPosition> _aimPreviewCenterRing = new List<GeoPosition>(16);
        private bool _showAimPreviewRing;
        private bool _showAimPreviewCenterRing;
        private readonly byte _alwaysVisibleLayer = GizmoLayerManager.StoreLayer("ALWAYS_VISIBLE");

        private static readonly MapStroke StrokeRadarBalanced = MapStroke.From(
            Noesis.Color.FromArgb(220, 56, 189, 248), Noesis.Color.FromArgb(220, 56, 189, 248), 1.8f);
        private static readonly MapFill FillRadarBalanced = MapFill.From(
            Noesis.Color.FromArgb(24, 56, 189, 248), Noesis.Color.FromArgb(28, 56, 189, 248));

        private static readonly MapStroke StrokeRadarStealth = MapStroke.From(
            Noesis.Color.FromArgb(220, 45, 212, 191), Noesis.Color.FromArgb(220, 45, 212, 191), 1.8f);
        private static readonly MapFill FillRadarStealth = MapFill.From(
            Noesis.Color.FromArgb(24, 45, 212, 191), Noesis.Color.FromArgb(28, 45, 212, 191));

        private static readonly MapStroke StrokeBaselineDash = new MapStroke
        {
            R = 0.58f, G = 0.64f, B = 0.72f, A = 0.35f,
            NightR = 0.58f, NightG = 0.64f, NightB = 0.72f, NightA = 0.35f,
            Thickness = 1.2f,
            DashLength = 6f,
            GapLength = 6f
        };

        private static readonly MapStroke StrokeFollowTether = new MapStroke
        {
            R = 0.35f, G = 0.78f, B = 0.98f, A = 0.80f,
            NightR = 0.35f, NightG = 0.78f, NightB = 0.98f, NightA = 0.80f,
            Thickness = 1.6f,
            DashLength = 8f,
            GapLength = 6f
        };

        private static readonly MapStroke StrokeAimRangePreview = new MapStroke
        {
            R = 0.22f, G = 0.88f, B = 0.98f, A = 0.90f,
            NightR = 0.22f, NightG = 0.88f, NightB = 0.98f, NightA = 0.90f,
            Thickness = 1.8f,
            DashLength = 10f,
            GapLength = 6f
        };
        private static readonly MapFill FillAimRangePreview = MapFill.From(
            Noesis.Color.FromArgb(18, 56, 189, 248), Noesis.Color.FromArgb(22, 56, 189, 248));

        private static readonly MapStroke StrokeBurnThrough = MapStroke.From(
            Noesis.Color.FromArgb(245, 251, 191, 36), Noesis.Color.FromArgb(245, 251, 191, 36), 2.2f);
        private static readonly MapFill FillBurnThrough = MapFill.From(
            Noesis.Color.FromArgb(52, 251, 191, 36), Noesis.Color.FromArgb(58, 251, 191, 36));

        private static readonly MapStroke StrokeEsmStealth = new MapStroke
        {
            R = 0.13f, G = 0.77f, B = 0.37f, A = 0.75f,
            NightR = 0.29f, NightG = 0.87f, NightB = 0.50f, NightA = 0.75f,
            Thickness = 1.5f, DashLength = 9f, GapLength = 6f
        };
        private static readonly MapStroke StrokeEsmBalanced = new MapStroke
        {
            R = 0.96f, G = 0.62f, B = 0.04f, A = 0.62f,
            NightR = 0.98f, NightG = 0.75f, NightB = 0.14f, NightA = 0.62f,
            Thickness = 1.5f, DashLength = 9f, GapLength = 6f
        };
        private static readonly MapStroke StrokeEsmBurn = new MapStroke
        {
            R = 0.98f, G = 0.45f, B = 0.09f, A = 0.92f,
            NightR = 0.98f, NightG = 0.57f, NightB = 0.24f, NightA = 0.92f,
            Thickness = 2.2f, DashLength = 9f, GapLength = 6f
        };

        private static readonly MapStroke StrokeHostileJam = MapStroke.From(
            Noesis.Color.FromArgb(180, 244, 63, 94), Noesis.Color.FromArgb(180, 244, 63, 94), 1.4f);
        private static readonly MapFill FillHostileJam = MapFill.From(
            Noesis.Color.FromArgb(28, 244, 63, 94), Noesis.Color.FromArgb(34, 244, 63, 94));

        private static readonly MapStroke StrokeOwnJamWide = MapStroke.From(
            Noesis.Color.FromArgb(165, 168, 85, 247), Noesis.Color.FromArgb(165, 168, 85, 247), 1.4f);
        private static readonly MapFill FillOwnJamWide = MapFill.From(
            Noesis.Color.FromArgb(24, 168, 85, 247), Noesis.Color.FromArgb(28, 168, 85, 247));

        private static readonly MapStroke StrokeOwnJamFocused = MapStroke.From(
            Noesis.Color.FromArgb(245, 192, 132, 252), Noesis.Color.FromArgb(245, 192, 132, 252), 2.3f);
        private static readonly MapFill FillOwnJamFocused = MapFill.From(
            Noesis.Color.FromArgb(52, 168, 85, 247), Noesis.Color.FromArgb(60, 168, 85, 247));

        private static readonly MapStroke StrokeC2 = MapStroke.From(
            Noesis.Color.FromArgb(235, 251, 191, 36), Noesis.Color.FromArgb(240, 251, 191, 36), 2f);
        private static readonly MapFill FillC2 = MapFill.From(
            Noesis.Color.FromArgb(54, 168, 85, 247), Noesis.Color.FromArgb(64, 168, 85, 247));
        private static readonly MapStroke StrokeHybrid = MapStroke.From(
            Noesis.Color.FromArgb(235, 45, 212, 191), Noesis.Color.FromArgb(240, 45, 212, 191), 2f);
        private static readonly MapFill FillHybrid = MapFill.From(
            Noesis.Color.FromArgb(42, 251, 191, 36), Noesis.Color.FromArgb(50, 251, 191, 36));

        private static readonly MapStroke StrokeOwnJamSurge = MapStroke.From(
            Noesis.Color.FromArgb(250, 251, 146, 60), Noesis.Color.FromArgb(250, 251, 146, 60), 2.6f);
        private static readonly MapFill FillOwnJamSurge = MapFill.From(
            Noesis.Color.FromArgb(64, 249, 115, 22), Noesis.Color.FromArgb(72, 249, 115, 22));

        private static readonly MapStroke StrokeSecondaryJam = new MapStroke
        {
            R = 0.91f, G = 0.47f, B = 0.98f, A = 0.95f,
            NightR = 0.91f, NightG = 0.47f, NightB = 0.98f, NightA = 0.95f,
            Thickness = 2.0f, DashLength = 10f, GapLength = 5f
        };
        private static readonly MapFill FillSecondaryJam = MapFill.From(
            Noesis.Color.FromArgb(44, 217, 70, 239), Noesis.Color.FromArgb(50, 217, 70, 239));

        private static readonly MapStroke StrokeSecondaryJamSurge = new MapStroke
        {
            R = 0.98f, G = 0.57f, B = 0.24f, A = 0.98f,
            NightR = 0.98f, NightG = 0.57f, NightB = 0.24f, NightA = 0.98f,
            Thickness = 2.2f, DashLength = 10f, GapLength = 5f
        };

        private static readonly MapStroke StrokeEscortBubble = new MapStroke
        {
            R = 0.22f, G = 0.74f, B = 0.97f, A = 0.85f,
            NightR = 0.22f, NightG = 0.74f, NightB = 0.97f, NightA = 0.85f,
            Thickness = 1.8f, DashLength = 10f, GapLength = 5f
        };
        private static readonly MapFill FillEscortBubble = MapFill.From(
            Noesis.Color.FromArgb(22, 56, 189, 248), Noesis.Color.FromArgb(26, 56, 189, 248));

        // Emitter-type palette for EW triangulation (Option A):
        //   Jammer (amber-orange), DatalinkRelay (teal/cyan), RadarEsm (muted slate-silver).
        private static readonly MapStroke StrokeTriJammerChord = new MapStroke
        {
            R = 0.85f, G = 0.36f, B = 0.06f, A = 0.56f,
            NightR = 0.98f, NightG = 0.52f, NightB = 0.16f, NightA = 0.62f,
            Thickness = 1.25f, DashLength = 7f, GapLength = 5f
        };
        private static readonly MapStroke StrokeTriRelayChord = new MapStroke
        {
            R = 0.06f, G = 0.55f, B = 0.50f, A = 0.56f,
            NightR = 0.18f, NightG = 0.83f, NightB = 0.75f, NightA = 0.62f,
            Thickness = 1.25f, DashLength = 5f, GapLength = 4f
        };
        private static readonly MapStroke StrokeTriRadarChord = new MapStroke
        {
            R = 0.25f, G = 0.33f, B = 0.44f, A = 0.50f,
            NightR = 0.78f, NightG = 0.84f, NightB = 0.90f, NightA = 0.52f,
            Thickness = 1.15f, DashLength = 4f, GapLength = 5f
        };

        private static readonly MapStroke StrokeTriJammerTick = new MapStroke
        {
            R = 0.85f, G = 0.36f, B = 0.06f, A = 0.82f,
            NightR = 0.98f, NightG = 0.55f, NightB = 0.20f, NightA = 0.86f,
            Thickness = 1.5f
        };
        private static readonly MapStroke StrokeTriRelayTick = new MapStroke
        {
            R = 0.06f, G = 0.55f, B = 0.50f, A = 0.82f,
            NightR = 0.18f, NightG = 0.83f, NightB = 0.75f, NightA = 0.86f,
            Thickness = 1.5f
        };
        private static readonly MapStroke StrokeTriRadarTick = new MapStroke
        {
            R = 0.25f, G = 0.33f, B = 0.44f, A = 0.72f,
            NightR = 0.80f, NightG = 0.85f, NightB = 0.92f, NightA = 0.78f,
            Thickness = 1.4f
        };

        private static readonly MapStroke StrokeTriJammerRxTick = new MapStroke
        {
            R = 0.85f, G = 0.36f, B = 0.06f, A = 0.36f,
            NightR = 0.98f, NightG = 0.55f, NightB = 0.20f, NightA = 0.40f,
            Thickness = 1.2f
        };
        private static readonly MapStroke StrokeTriRelayRxTick = new MapStroke
        {
            R = 0.06f, G = 0.55f, B = 0.50f, A = 0.36f,
            NightR = 0.18f, NightG = 0.83f, NightB = 0.75f, NightA = 0.40f,
            Thickness = 1.2f
        };
        private static readonly MapStroke StrokeTriRadarRxTick = new MapStroke
        {
            R = 0.25f, G = 0.33f, B = 0.44f, A = 0.30f,
            NightR = 0.80f, NightG = 0.85f, NightB = 0.92f, NightA = 0.34f,
            Thickness = 1.1f
        };

        private static readonly MapStroke StrokeTriJammerEllipseIdle = new MapStroke
        {
            R = 0.85f, G = 0.36f, B = 0.06f, A = 0.68f,
            NightR = 0.98f, NightG = 0.52f, NightB = 0.16f, NightA = 0.72f,
            Thickness = 1.2f, DashLength = 5f, GapLength = 4f
        };
        private static readonly MapStroke StrokeTriJammerEllipseExp = new MapStroke
        {
            R = 0.85f, G = 0.36f, B = 0.06f, A = 0.92f,
            NightR = 0.98f, NightG = 0.52f, NightB = 0.16f, NightA = 0.94f,
            Thickness = 1.6f, DashLength = 5f, GapLength = 4f
        };
        private static readonly MapFill FillTriJammer = MapFill.From(
            Noesis.Color.FromArgb(24, 249, 115, 22), Noesis.Color.FromArgb(34, 249, 115, 22));

        private static readonly MapStroke StrokeTriRelayEllipseIdle = new MapStroke
        {
            R = 0.06f, G = 0.55f, B = 0.50f, A = 0.68f,
            NightR = 0.18f, NightG = 0.83f, NightB = 0.75f, NightA = 0.72f,
            Thickness = 1.2f, DashLength = 5f, GapLength = 4f
        };
        private static readonly MapStroke StrokeTriRelayEllipseExp = new MapStroke
        {
            R = 0.06f, G = 0.55f, B = 0.50f, A = 0.92f,
            NightR = 0.18f, NightG = 0.83f, NightB = 0.75f, NightA = 0.94f,
            Thickness = 1.6f, DashLength = 5f, GapLength = 4f
        };
        private static readonly MapFill FillTriRelay = MapFill.From(
            Noesis.Color.FromArgb(22, 45, 212, 191), Noesis.Color.FromArgb(32, 45, 212, 191));

        private static readonly MapStroke StrokeTriRadarEllipseIdle = new MapStroke
        {
            R = 0.25f, G = 0.33f, B = 0.44f, A = 0.58f,
            NightR = 0.78f, NightG = 0.84f, NightB = 0.90f, NightA = 0.64f,
            Thickness = 1.15f, DashLength = 4f, GapLength = 4f
        };
        private static readonly MapStroke StrokeTriRadarEllipseExp = new MapStroke
        {
            R = 0.25f, G = 0.33f, B = 0.44f, A = 0.88f,
            NightR = 0.78f, NightG = 0.84f, NightB = 0.90f, NightA = 0.90f,
            Thickness = 1.55f, DashLength = 4f, GapLength = 4f
        };
        private static readonly MapFill FillTriRadar = MapFill.From(
            Noesis.Color.FromArgb(18, 148, 163, 184), Noesis.Color.FromArgb(26, 148, 163, 184));

        internal EwMapRenderable()
        {
            _slots = new UnitVisualSlot[MaxUnits];
            for (int i = 0; i < MaxUnits; i++)
                _slots[i] = new UnitVisualSlot();

            for (int i = 0; i < MaxRelayOverlayLines; i++) _relayPoints[i] = new List<GeoPosition>(2);
            _strobePoints = new List<GeoPosition>[MaxTriangulationLines];
            for (int i = 0; i < MaxTriangulationLines; i++)
                _strobePoints[i] = new List<GeoPosition>(2);
            _tickPoints = new List<GeoPosition>[MaxTriangulationTicks];
            for (int i = 0; i < MaxTriangulationTicks; i++)
                _tickPoints[i] = new List<GeoPosition>(2);
            _bracketPoints = new List<GeoPosition>[MaxTriangulationBrackets];
            for (int i = 0; i < MaxTriangulationBrackets; i++)
                _bracketPoints[i] = new List<GeoPosition>(3);
            _fallbackCepRings = new List<GeoPosition>[MaxTriangulationFixes];
            for (int i = 0; i < MaxTriangulationFixes; i++)
                _fallbackCepRings[i] = new List<GeoPosition>(CepRingSegments);

            _followTetherPoints = new List<GeoPosition>[MaxFollowTethers];
            _followAnchorRings = new List<GeoPosition>[MaxFollowTethers];
            for (int i = 0; i < MaxFollowTethers; i++)
            {
                _followTetherPoints[i] = new List<GeoPosition>(2);
                _followAnchorRings[i] = new List<GeoPosition>(16);
            }
        }

        private bool HasSpoke(ObjectBase end, ObjectBase hub)
        {
            for (int i = 0; i < _relayLineCount; i++)
                if (_lineEnds[i] == end && _lineHubs[i] == hub) return true;
            return false;
        }

        private void AddSpoke(ObjectBase end, in RelayHop hop)
        {
            if (end == hop.Hub || end == null || end.IsDestroyed || _relayLineCount == MaxRelayOverlayLines) return;
            for (int i = 0; i < _relayLineCount; i++)
                if (_lineEnds[i] == end && _lineHubs[i] == hop.Hub)
                {
                    if (hop.Reason == RelayReason.AntiJam) _relayReasons[i] = hop.Reason;
                    return;
                }
            int index = _relayLineCount++;
            _lineEnds[index] = end;
            _lineHubs[index] = hop.Hub;
            _relayReasons[index] = hop.Reason;
            var line = _relayPoints[index];
            line.Clear();
            line.Add(end.Position.Value);
            line.Add(hop.Hub.Position.Value);
        }

        private void RebuildRelayLines(ObjectBase selected)
        {
            // The actual selection is independent of the focused EW tab and group/fleet scope.
            int count = EwDatalinkRelayManager.CopyRelayHopsForSelectedUnit(selected, _relayHops, EwConfig.MapRelayOverlayMode);
            if (count == 0) return;
            bool hub = selected == _relayHops[0].Hub;
            for (int i = 0; i < count; i++)
            {
                ref var h = ref _relayHops[i];
                // Keep endpoint routes complete when several different hubs share the pool.
                int before = _relayLineCount;
                AddSpoke(h.A, in h);
                if (!hub && _relayLineCount == MaxRelayOverlayLines && h.B != h.Hub && !HasSpoke(h.B, h.Hub))
                {
                    _relayLineCount = before;
                    continue;
                }
                AddSpoke(h.B, in h);
            }
            if (_relayLineCount == 0) return;
            var center = _relayHops[0].Hub.transform.position;
            for (int i = 0; i < 5; i++)
            {
                float angle = (i % 4) * Mathf.PI * .5f;
                var offset = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (.6f * NmiToUnity);
                _hubDiamond.Add(Utils.worldPositionFromUnityToLongLat(center + offset, Globals._currentCenterTile));
            }
        }

        private void RebuildRacetrackMapExtras()
        {
            _activeFollowTetherCount = 0;
            _showAimPreviewRing = false;
            _showAimPreviewCenterRing = false;

            if (!EwConfig.EnableRacetrackOrbit)
                return;

            EwRacetrackManager.CopyFollowTethersForMap(_followTetherScratch);
            for (int i = 0; i < _followTetherScratch.Count && i < MaxFollowTethers; i++)
            {
                GeoPosition carrierGeo = Utils.worldPositionFromUnityToLongLat(_followTetherScratch[i].CarrierPosUnity, Globals._currentCenterTile);
                GeoPosition anchorGeo = Utils.worldPositionFromUnityToLongLat(_followTetherScratch[i].AnchorPosUnity, Globals._currentCenterTile);
                _followTetherPoints[i].Clear();
                _followTetherPoints[i].Add(carrierGeo);
                _followTetherPoints[i].Add(anchorGeo);
                anchorGeo.GridCircle(0.65f * NmiToUnity, _followAnchorRings[i], 16);
                _activeFollowTetherCount++;
            }

            if (EwRacetrackManager.TryGetMapPickPreview(out GeoPosition aimOrigin, out float ringRangeNm, out bool showCenterMarker, out _))
            {
                aimOrigin.GridCircle(ringRangeNm * NmiToUnity, _aimPreviewRing, CircleSegments);
                _showAimPreviewRing = _aimPreviewRing.Count > 2;
                if (showCenterMarker)
                {
                    aimOrigin.GridCircle(0.85f * NmiToUnity, _aimPreviewCenterRing, 16);
                    _showAimPreviewCenterRing = _aimPreviewCenterRing.Count > 2;
                }
            }
        }

        internal void Rebuild(ObjectBase selected, double now, ObjectBase relaySelection, ObjectBase selectedContact = null, float mapZoom = 6f, double mapLat = 0.0)
        {
            for (int i = 0; i < MaxUnits; i++)
                _slots[i].Active = false;
            _relayLineCount = 0;
            _hubDiamond.Clear();
            _activeStrobeLineCount = 0;
            _activeTickCount = 0;
            _activeBracketCount = 0;
            _activeFallbackCepCount = 0;
            _activeFollowTetherCount = 0;
            _showAimPreviewRing = false;
            _showAimPreviewCenterRing = false;
            EwTriangulationEllipseStyle.BeginSync();

            if (!EwConfig.EnableMod || !EwConfig.EnableMapOverlay)
            {
                EwTriangulationEllipseStyle.CommitSync();
                RebuildRacetrackMapExtras();
                MarkDirty();
                return;
            }

            RebuildRelayLines(relaySelection);
            _candidateUnits.Clear();
            EwMapScope scope = EwConfig.MapOverlayScope;
            if (scope == EwMapScope.Ship)
            {
                if (selected != null && !selected.IsDestroyed && !(selected is WeaponBase))
                    _candidateUnits.Add(selected);
            }
            else if (scope == EwMapScope.Group)
            {
                if (selected != null && !selected.IsDestroyed && !(selected is WeaponBase))
                {
                    _candidateUnits.Add(selected);
                    if (selected is Vessel && selected.Formation != null)
                    {
                        var groupShips = _groupScratch;
                        groupShips.Clear();
                        EwUnitStateManager.GetFormationShips(selected, groupShips, out _);
                        for (int i = 0; i < groupShips.Count && _candidateUnits.Count < MaxUnits; i++)
                        {
                            ObjectBase gs = groupShips[i];
                            if (gs != null && gs != selected && !_candidateUnits.Contains(gs))
                                _candidateUnits.Add(gs);
                        }
                    }
                    else if ((selected is Aircraft || selected is Helicopter) && selected.Formation != null)
                    {
                        var groupAir = _groupScratch;
                        groupAir.Clear();
                        EwUnitStateManager.GetAirFormationMembers(selected, groupAir, out _);
                        for (int i = 0; i < groupAir.Count && _candidateUnits.Count < MaxUnits; i++)
                        {
                            ObjectBase ga = groupAir[i];
                            if (ga != null && ga != selected && !_candidateUnits.Contains(ga))
                                _candidateUnits.Add(ga);
                        }
                    }
                }
            }
            else
            {
                if (selected != null && !selected.IsDestroyed && !(selected is WeaponBase))
                    _candidateUnits.Add(selected);

                var allUnits = Singleton<ObjectsManager>.Instance?._listOfAllPlayerObjects;
                if (allUnits != null)
                {
                    for (int i = 0; i < allUnits.Count && _candidateUnits.Count < MaxUnits; i++)
                    {
                        ObjectBase u = allUnits[i];
                        if (u == null || u.IsDestroyed || u is WeaponBase || u == selected)
                            continue;
                        if (u._obp == null)
                            continue;
                        int sensorCount = (u._obp._searchRadarSystems?.Count ?? 0) + (u._obp._ecmSystems?.Count ?? 0);
                        if (sensorCount > 0)
                            _candidateUnits.Add(u);
                    }
                }
            }

            int slotIdx = 0;
            for (int i = 0; i < _candidateUnits.Count && slotIdx < MaxUnits; i++)
            {
                if (BuildSlot(_slots[slotIdx], _candidateUnits[i], now))
                    slotIdx++;
            }

            if (EwConfig.EnableStrobeTriangulation && EwConfig.MapShowTriangulationStrobes)
            {
                RebuildTriangulationOverlay(selected, selectedContact, scope, mapZoom, mapLat);
            }
            EwTriangulationEllipseStyle.CommitSync();

            RebuildRacetrackMapExtras();

            MarkDirty();
        }

        private void RebuildTriangulationOverlay(
            ObjectBase selectedFriendly,
            ObjectBase selectedContact,
            EwMapScope scope,
            float mapZoom,
            double mapLat)
        {
            EwTriangulationManager.CopyPlayerTelemetry(_fixScratch, _strobeScratch, MaxTriangulationFixes, MaxRawStrobes);
            if (_fixScratch.Count == 0)
                return;

            // Build FOW-safe hostId -> player Vehicle lookup (only contacts on the player's plotting table).
            _vehicleByHostId.Clear();
            var vehicles = Globals._playerTaskforce?.PlottingTable?.Vehicles;
            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    Vehicle v = vehicles[i];
                    ObjectBase obj = v?.Object;
                    if (obj != null && !obj.IsDestroyed)
                        _vehicleByHostId[obj.UniqueID] = v;
                }
            }

            bool hasSelContact = selectedContact != null && !selectedContact.IsDestroyed && !selectedContact.IsPlayerObject;
            int selContactId = hasSelContact ? selectedContact.UniqueID : -1;

            // Build selected friendly scope set (Ship = self, Group = formation, Fleet = self for highlight).
            // Explicit contact selection takes priority over a lingering UiFocusedUnit so clicking a contact
            // always reveals all receivers triangulating that contact cleanly.
            _triScopeIds.Clear();
            bool hasSelFriendly = !hasSelContact && selectedFriendly != null && !selectedFriendly.IsDestroyed && selectedFriendly.IsPlayerObject;
            if (hasSelFriendly)
            {
                _triScopeIds.Add(selectedFriendly.UniqueID);
                if (scope == EwMapScope.Group && selectedFriendly.Formation != null)
                {
                    _groupScratch.Clear();
                    if (selectedFriendly is Vessel)
                        EwUnitStateManager.GetFormationShips(selectedFriendly, _groupScratch, out _);
                    else if (selectedFriendly is Aircraft || selectedFriendly is Helicopter)
                        EwUnitStateManager.GetAirFormationMembers(selectedFriendly, _groupScratch, out _);

                    for (int i = 0; i < _groupScratch.Count; i++)
                    {
                        ObjectBase member = _groupScratch[i];
                        if (member != null && !member.IsDestroyed)
                            _triScopeIds.Add(member.UniqueID);
                    }
                }
            }

            _linkedHostIds.Clear();
            if (hasSelFriendly)
            {
                for (int i = 0; i < _strobeScratch.Count; i++)
                {
                    if (_triScopeIds.Contains(_strobeScratch[i].ReceiverId))
                        _linkedHostIds.Add(_strobeScratch[i].HostId);
                }
            }

            TriangulationScope triScope = scope switch
            {
                EwMapScope.Group => TriangulationScope.Group,
                EwMapScope.Fleet => TriangulationScope.Fleet,
                _ => TriangulationScope.Ship
            };

            float safeZoom = float.IsNaN(mapZoom) || float.IsInfinity(mapZoom) ? 6f : mapZoom;
            _fixMetaByHostId.Clear();

            for (int i = 0; i < _fixScratch.Count; i++)
            {
                TriangulatedFixRecord fix = _fixScratch[i];
                int hostId = fix.JamHostId;
                _vehicleByHostId.TryGetValue(hostId, out Vehicle veh);

                TriangulationRelation relation = TriangulationRelation.Unknown;
                bool hasActiveRadar = false;
                if (veh != null)
                {
                    RelationsState rel = veh.CurrentRelationship();
                    relation = rel switch
                    {
                        RelationsState.Hostile => TriangulationRelation.Hostile,
                        RelationsState.Neutral => TriangulationRelation.Neutral,
                        RelationsState.Friendly => TriangulationRelation.Friendly,
                        _ => TriangulationRelation.Unknown
                    };
                    const SensorSystem.SensorTypeSet ActiveRadarMask =
                        SensorSystem.SensorTypeSet.SearchRadar |
                        SensorSystem.SensorTypeSet.FCR |
                        SensorSystem.SensorTypeSet.ARS;
                    hasActiveRadar = (veh.DetectingSensors & ActiveRadarMask) != 0;
                }

                TriangulationFilterInput filter = new TriangulationFilterInput
                {
                    FixLayerEnabled = true,
                    HideNeutralOrFriendly = true,
                    HideRadarTracked = true,
                    Scope = triScope,
                    SourceKind = fix.SourceKind,
                    Relation = relation,
                    HasActiveRadarTrack = hasActiveRadar,
                    HasSelectedFriendly = hasSelFriendly,
                    HasSelectedContact = hasSelContact,
                    IsSelectedContact = hasSelContact && hostId == selContactId,
                    LinkedToSelectedFriendlyScope = _linkedHostIds.Contains(hostId)
                };

                TriangulationDisplayMode mode = TriangulationOverlayLogic.EvaluateDisplayMode(in filter);
                if (mode == TriangulationDisplayMode.Hidden)
                    continue;

                bool expanded = mode == TriangulationDisplayMode.Expanded;
                GeoPosition centerGeo = (veh != null && veh.PositionEstimate.HasValue)
                    ? veh.PositionEstimate.Value.Item1
                    : fix.FixGeo;

                double refLat = Math.Abs(centerGeo._latitude) > 0.001 ? centerGeo._latitude : mapLat;
                float minClearDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 18f, 0.003f, 2.0f);
                float bracketPadDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 5f, 0.001f, 0.6f);
                float bracketArmDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 7f, 0.002f, 0.8f);

                GetTriangulationEllipseStyle(fix.SourceKind, expanded, out MapStroke ellipseStroke, out MapFill ellipseFill);

                float visualRadiusDeg;
                ErrorEllipseViewModel vanillaEllipse = veh?.ErrorEllipse;
                if (vanillaEllipse != null && vanillaEllipse.SemiMajorAxis > 0f)
                {
                    // Selectively restyle vanilla's exact covariance ellipse (zero double-draw).
                    EwTriangulationEllipseStyle.Register(hostId, vanillaEllipse, in ellipseStroke, in ellipseFill, expanded, fix.SourceKind);
                    visualRadiusDeg = Math.Max(vanillaEllipse.SemiMajorAxis, minClearDeg);
                }
                else
                {
                    // No native ErrorEllipse yet: draw our own clamped dashed CEP circle.
                    visualRadiusDeg = TriangulationOverlayLogic.ClampCepDisplayRadiusDeg(fix.RangeErrorNm, minClearDeg);
                    if (_activeFallbackCepCount < MaxTriangulationFixes)
                    {
                        int slot = _activeFallbackCepCount++;
                        BuildCepCircle(centerGeo, visualRadiusDeg, _fallbackCepRings[slot]);
                        _fallbackCepKinds[slot] = fix.SourceKind;
                        _fallbackCepExpanded[slot] = expanded;
                    }
                }

                // Subtle outer corner brackets on expanded (selected) fixes — never overlaps contact icon.
                if (expanded && _activeBracketCount + 4 <= MaxTriangulationBrackets)
                {
                    double halfSize = visualRadiusDeg + bracketPadDeg;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        if (TriangulationOverlayLogic.ComputeCornerBracket(
                            centerGeo._latitude, centerGeo._longitude, halfSize, bracketArmDeg, corner,
                            out double l0, out double o0, out double l1, out double o1, out double l2, out double o2))
                        {
                            var buf = _bracketPoints[_activeBracketCount];
                            buf.Clear();
                            buf.Add(new GeoPosition(l0, o0));
                            buf.Add(new GeoPosition(l1, o1));
                            buf.Add(new GeoPosition(l2, o2));
                            _bracketKinds[_activeBracketCount] = fix.SourceKind;
                            _activeBracketCount++;
                        }
                    }
                }

                _fixMetaByHostId[hostId] = new TriangulationFixRenderMeta
                {
                    Mode = mode,
                    Filter = filter,
                    CenterGeo = centerGeo,
                    VisualRadiusDeg = visualRadiusDeg,
                    SourceKind = fix.SourceKind
                };
            }

            // Emit either short bearing ticks (Option A idle) or full chords (selected).
            for (int i = 0; i < _strobeScratch.Count; i++)
            {
                TriangulationStrobeLine s = _strobeScratch[i];
                if (!_fixMetaByHostId.TryGetValue(s.HostId, out TriangulationFixRenderMeta meta))
                    continue;

                if (meta.Mode == TriangulationDisplayMode.Expanded)
                {
                    bool rxInScope = _triScopeIds.Contains(s.ReceiverId);
                    if (!TriangulationOverlayLogic.ShouldExpandChordForReceiver(in meta.Filter, rxInScope))
                        continue;

                    if (_activeStrobeLineCount < MaxTriangulationLines)
                    {
                        var pts = _strobePoints[_activeStrobeLineCount];
                        pts.Clear();
                        pts.Add(s.ReceiverGeo);
                        pts.Add(meta.CenterGeo);
                        _strobeKinds[_activeStrobeLineCount] = meta.SourceKind;
                        _activeStrobeLineCount++;
                    }
                }
                else
                {
                    double refLat = Math.Abs(meta.CenterGeo._latitude) > 0.001 ? meta.CenterGeo._latitude : mapLat;
                    float tickLenDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 20f, 0.004f, 2.5f);
                    float gapDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 3f, 0.001f, 0.4f);

                    if (_activeTickCount < MaxTriangulationTicks &&
                        TriangulationOverlayLogic.ComputeBearingTick(
                            meta.CenterGeo._latitude, meta.CenterGeo._longitude,
                            s.ReceiverGeo._latitude, s.ReceiverGeo._longitude,
                            meta.VisualRadiusDeg + gapDeg, tickLenDeg,
                            out double fl0, out double fo0, out double fl1, out double fo1))
                    {
                        var buf = _tickPoints[_activeTickCount];
                        buf.Clear();
                        buf.Add(new GeoPosition(fl0, fo0));
                        buf.Add(new GeoPosition(fl1, fo1));
                        _tickKinds[_activeTickCount] = meta.SourceKind;
                        _tickIsReceiverStub[_activeTickCount] = false;
                        _activeTickCount++;
                    }

                    // Subtle receiver-side stub pointing toward the fix.
                    float rxStartDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 12f, 0.003f, 1.5f);
                    float rxLenDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(safeZoom, refLat, 14f, 0.003f, 1.5f);
                    if (_activeTickCount < MaxTriangulationTicks &&
                        TriangulationOverlayLogic.ComputeBearingTick(
                            s.ReceiverGeo._latitude, s.ReceiverGeo._longitude,
                            meta.CenterGeo._latitude, meta.CenterGeo._longitude,
                            rxStartDeg, rxLenDeg,
                            out double rl0, out double ro0, out double rl1, out double ro1))
                    {
                        var buf = _tickPoints[_activeTickCount];
                        buf.Clear();
                        buf.Add(new GeoPosition(rl0, ro0));
                        buf.Add(new GeoPosition(rl1, ro1));
                        _tickKinds[_activeTickCount] = meta.SourceKind;
                        _tickIsReceiverStub[_activeTickCount] = true;
                        _activeTickCount++;
                    }
                }
            }
        }

        private static void BuildCepCircle(GeoPosition center, float radiusDeg, List<GeoPosition> into)
        {
            into.Clear();
            double step = 360.0 / CepRingSegments;
            for (int i = 0; i < CepRingSegments; i++)
            {
                WarningPhysicsMath.ComputeSphericalArcPoint(
                    center._latitude, center._longitude, i * step, radiusDeg,
                    out double lat, out double lon);
                into.Add(new GeoPosition(lat, lon));
            }
        }

        private static void GetTriangulationEllipseStyle(
            TriangulationSourceKind kind,
            bool expanded,
            out MapStroke stroke,
            out MapFill fill)
        {
            switch (kind)
            {
                case TriangulationSourceKind.Jammer:
                    stroke = expanded ? StrokeTriJammerEllipseExp : StrokeTriJammerEllipseIdle;
                    fill = FillTriJammer;
                    break;
                case TriangulationSourceKind.DatalinkRelay:
                    stroke = expanded ? StrokeTriRelayEllipseExp : StrokeTriRelayEllipseIdle;
                    fill = FillTriRelay;
                    break;
                default:
                    stroke = expanded ? StrokeTriRadarEllipseExp : StrokeTriRadarEllipseIdle;
                    fill = FillTriRadar;
                    break;
            }
        }

        private static ref readonly MapStroke GetTriangulationChordStroke(TriangulationSourceKind kind)
        {
            switch (kind)
            {
                case TriangulationSourceKind.Jammer: return ref StrokeTriJammerChord;
                case TriangulationSourceKind.DatalinkRelay: return ref StrokeTriRelayChord;
                default: return ref StrokeTriRadarChord;
            }
        }

        private static ref readonly MapStroke GetTriangulationTickStroke(TriangulationSourceKind kind, bool isReceiverStub)
        {
            if (isReceiverStub)
            {
                switch (kind)
                {
                    case TriangulationSourceKind.Jammer: return ref StrokeTriJammerRxTick;
                    case TriangulationSourceKind.DatalinkRelay: return ref StrokeTriRelayRxTick;
                    default: return ref StrokeTriRadarRxTick;
                }
            }
            switch (kind)
            {
                case TriangulationSourceKind.Jammer: return ref StrokeTriJammerTick;
                case TriangulationSourceKind.DatalinkRelay: return ref StrokeTriRelayTick;
                default: return ref StrokeTriRadarTick;
            }
        }

        private static bool BuildSlot(UnitVisualSlot slot, ObjectBase unit, double now)
        {
            slot.ShowRadarEnvelope = false;
            slot.ShowBaselineDash = false;
            slot.ShowBurnThroughPie = false;
            slot.ShowEsmRing = false;
            slot.ShowHostileJamPie = false;
            slot.ShowOwnSojPie = false;
            slot.ShowSecondarySojPie = false;
            slot.ShowVirtualBeam2Pie = false;
            slot.ShowVirtualBeam3Pie = false;
            slot.ShowOwnSsjHalo = false;
            slot.ShowEscortBubble = false;
            slot.IsSurging = false;

            if (unit == null || unit.IsDestroyed || unit._obp == null)
                return false;

            GeoPosition pos = unit.Position.Value;
            if (pos.IsInvalid())
                return false;

            SensorSystemRadar activeSearch = FindLongestActiveSearchRadar(unit, out RadarEwProfile radarProfile);
            bool hasActiveRadar = activeSearch != null && activeSearch._radar?._rp != null && activeSearch._radar._rp._maxRange > 0f;

            bool isJammed = EwUnitStateManager.EvaluateLiveIncomingJammers(
                unit,
                activeSearch,
                in radarProfile,
                out _,
                out _,
                out float jamBearingDeg,
                out _,
                out float corrLossPct);

            float emiBrgDeg = 0f;
            float emiLossPct = 0f;
            bool hasEmi = hasActiveRadar && EwUnitStateManager.EvaluateLiveFriendlyEmi(
                unit,
                out _,
                out _,
                out emiBrgDeg,
                out _,
                out emiLossPct,
                onlyRadar: activeSearch);

            bool hasNotch = isJammed || hasEmi;
            float notchBrg = isJammed && (!hasEmi || corrLossPct >= emiLossPct) ? jamBearingDeg : emiBrgDeg;
            float notchLossPct = isJammed && (!hasEmi || corrLossPct >= emiLossPct) ? corrLossPct : emiLossPct;

            if (hasActiveRadar)
            {
                float baseRange = activeSearch._radar._rp._maxRange;
                RadarEnergyMode rMode = EwUnitStateManager.GetEffectiveRadarMode(unit, activeSearch, in radarProfile);
                slot.RadarMode = rMode;

                EwPhysicsMath.ComputeRadarModeFactors(rMode, in radarProfile, targetInJamCorridor: false, out _, out float flankMult, out float esmMult);
                float flankRange = baseRange * flankMult;

                if (EwConfig.MapShowRadarEnvelope)
                {
                    slot.ShowRadarEnvelope = true;
                    float corridorRange = flankRange;
                    if (hasNotch)
                    {
                        corridorRange = baseRange * Mathf.Clamp(1f - notchLossPct / 100f, 0.03f, 1.0f);
                    }

                    BuildNotchedEnvelope(pos, flankRange, corridorRange, hasNotch, notchBrg, slot.RadarEnvelope);

                    if (rMode != RadarEnergyMode.Balanced)
                    {
                        slot.ShowBaselineDash = true;
                        pos.GridCircle(baseRange, slot.BaselineRing, CircleSegments);
                    }

                    if (rMode == RadarEnergyMode.BurnThrough)
                    {
                        slot.ShowBurnThroughPie = true;
                        float wedgeHeading = isJammed
                            ? Utils.UnityYawToTrueHeading(jamBearingDeg, pos)
                            : Utils.UnityYawToTrueHeading(unit.transform.eulerAngles.y, pos);
                        slot.BurnThroughPie = new PieGeometry
                        {
                            CenterLat = pos._latitude,
                            CenterLon = pos._longitude,
                            Heading = wedgeHeading,
                            AngularWidth = 32f,
                            RangeDegrees = (float)(corridorRange * UnityToDegrees)
                        };
                    }
                }

                if (EwConfig.MapShowEsmExposure)
                {
                    slot.ShowEsmRing = true;
                    float esmRange = baseRange * 1.35f * Mathf.Sqrt(Mathf.Max(0.05f, esmMult));
                    pos.GridCircle(esmRange, slot.EsmRing, CircleSegments);
                }

                if (EwConfig.MapShowJammerBeams && isJammed)
                {
                    slot.ShowHostileJamPie = true;
                    slot.HostileJamPie = new PieGeometry
                    {
                        CenterLat = pos._latitude,
                        CenterLon = pos._longitude,
                        Heading = Utils.UnityYawToTrueHeading(jamBearingDeg, pos),
                        AngularWidth = 30f,
                        RangeDegrees = (float)(baseRange * 1.05f * UnityToDegrees)
                    };
                }
            }

            if (EwConfig.MapShowJammerBeams && unit._obp._ecmSystems != null)
            {
                JammerEnergyMode jMode = EwUnitStateManager.GetEffectiveJammerMode(unit);
                slot.JammerMode = jMode;
                slot.EaMode = EwUnitStateManager.GetEffectiveEaMode(unit);
                EwMultiPodAndSurgeManager.GetThermalState(unit, out _, out bool isSurging, out _);
                slot.IsSurging = isSurging;
                List<SensorSystemECM> ecms = unit._obp._ecmSystems;

                for (int i = 0; i < ecms.Count; i++)
                {
                    SensorSystemECM ecm = ecms[i];
                    if (ecm == null || !EwUnitStateManager.IsSensorEffectivelyOn(ecm) || ecm._ecm?._ep == null)
                        continue;
                    if (!EwMultiPodAndSurgeManager.IsCanonicalArrayGroupJammer(ecm, unit)) continue;

                    ECMParameters ep = ecm._ecm._ep;
                    bool isOff = (ecm.Jams.Value || ecm._associatedTarget != null || ecm._geoPositionTargeted) &&
                        (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal);

                    if (isOff)
                    {
                        if (EwUnitStateManager.GetOrCreateEcmMeta(ep).Profile.HasArrayGroup)
                        {
                            Vector3 aim = EwMultiPodAndSurgeManager.GetJammerAimDir3D(ecm, unit);
                            if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(ecm, unit,
                                unit.transform.position + aim, out _, out ep, out _, out _)) continue;
                        }
                        float rangeMult = jMode == JammerEnergyMode.Spot ? 1.15f : 1.00f;
                        if (isSurging) rangeMult *= 1.18f;
                        if (EwUnitStateManager.GetEffectivePodStrategy(unit) == AirbornePodStrategy.EcoLoiter &&
                            (unit is Aircraft || unit is Helicopter))
                        {
                            rangeMult *= 0.78f;
                        }
                        float fov = ep._jamConeFov > 1f ? ep._jamConeFov : 30f;
                        if (jMode == JammerEnergyMode.Spot)
                            fov = Mathf.Max(14f, fov * 0.65f);

                        bool hasState = EwMultiPodAndSurgeManager.GetPodAndEscortSummary(unit, out UnitPodAndSurgeState pSt);
                        if (EwMultiPodAndSurgeManager.IsManagedSecondaryPod(ecm))
                        {
                            if (!slot.ShowSecondarySojPie)
                            {
                                float secReachScale = 1.0f;
                                if (hasState && unit is Aircraft ac)
                                {
                                    Vector3 secAim = EwMultiPodAndSurgeManager.GetJammerAimDir3D(ecm, ac);
                                    float secBankMask = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(
                                        ac.transform.up.y, ac.transform.right.x, ac.transform.right.y, ac.transform.right.z,
                                        secAim.x, secAim.y, secAim.z,
                                        pSt.PrimaryArchitecture);
                                    secReachScale = Mathf.Pow(Mathf.Clamp(secBankMask, 0.05f, 1.0f), 0.25f) *
                                                    Mathf.Pow(Mathf.Clamp(pSt.LiveRatPowerMult, 0.50f, 1.0f), 0.25f);
                                }

                                slot.ShowSecondarySojPie = true;
                                slot.SecondarySojPie = new PieGeometry
                                {
                                    CenterLat = pos._latitude,
                                    CenterLon = pos._longitude,
                                    Heading = Utils.UnityYawToTrueHeading(ecm.HeadingOfJam.Value, pos),
                                    AngularWidth = fov,
                                    RangeDegrees = (float)(ep._maxRange * rangeMult * secReachScale * UnityToDegrees)
                                };
                            }
                        }
                        else if (!slot.ShowOwnSojPie)
                        {
                            float beamReachScale = 1.0f;
                            bool hasVirtualBeams = hasState &&
                                pSt.PrimaryJammer == ecm &&
                                pSt.ActiveVirtualBeamCount >= 2;
                            if (hasVirtualBeams)
                            {
                                beamReachScale = Mathf.Pow(AirborneAnd3DEwMath.ComputeMultiBeamPowerFactor(pSt.ActiveVirtualBeamCount), 0.25f);
                            }
                            float primAirScale = 1.0f;
                            float ratAirScale = 1.0f;
                            if (hasState && unit is Aircraft)
                            {
                                ratAirScale = Mathf.Pow(Mathf.Clamp(pSt.LiveRatPowerMult, 0.50f, 1.0f), 0.25f);
                                primAirScale = Mathf.Pow(Mathf.Clamp(pSt.LiveBankMaskMult, 0.05f, 1.0f), 0.25f) * ratAirScale;
                            }

                            slot.ShowOwnSojPie = true;
                            slot.OwnSojPie = new PieGeometry
                            {
                                CenterLat = pos._latitude,
                                CenterLon = pos._longitude,
                                Heading = Utils.UnityYawToTrueHeading(ecm.HeadingOfJam.Value, pos),
                                AngularWidth = fov,
                                RangeDegrees = (float)(ep._maxRange * rangeMult * beamReachScale * primAirScale * UnityToDegrees)
                            };

                            if (hasVirtualBeams && pSt.VirtualBeam2Target != null &&
                                EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(ecm, unit, pSt.VirtualBeam2Target.transform.position,
                                    out _, out var beam2, out _, out _))
                            {
                                float b2AirScale = ratAirScale;
                                if (unit is Aircraft ac2)
                                {
                                    float b2Mask = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(
                                        ac2.transform.up.y, ac2.transform.right.x, ac2.transform.right.y, ac2.transform.right.z,
                                        pSt.VirtualBeam2Dir3D.x, pSt.VirtualBeam2Dir3D.y, pSt.VirtualBeam2Dir3D.z,
                                        hasState ? pSt.PrimaryArchitecture : EcmArchitecture.Barrage);
                                    b2AirScale *= Mathf.Pow(Mathf.Clamp(b2Mask, 0.05f, 1.0f), 0.25f);
                                }
                                slot.ShowVirtualBeam2Pie = true;
                                slot.VirtualBeam2Pie = new PieGeometry
                                {
                                    CenterLat = pos._latitude,
                                    CenterLon = pos._longitude,
                                    Heading = Utils.UnityYawToTrueHeading(pSt.VirtualBeam2HeadingDeg, pos),
                                    AngularWidth = fov,
                                    RangeDegrees = (float)(beam2._maxRange * rangeMult * beamReachScale * b2AirScale * UnityToDegrees)
                                };
                            }
                            if (hasVirtualBeams && pSt.ActiveVirtualBeamCount >= 3 && pSt.VirtualBeam3Target != null &&
                                EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(ecm, unit, pSt.VirtualBeam3Target.transform.position,
                                    out _, out var beam3, out _, out _))
                            {
                                float b3AirScale = ratAirScale;
                                if (unit is Aircraft ac3)
                                {
                                    float b3Mask = AirborneAnd3DEwMath.ComputeAirframeBankMaskingFactor(
                                        ac3.transform.up.y, ac3.transform.right.x, ac3.transform.right.y, ac3.transform.right.z,
                                        pSt.VirtualBeam3Dir3D.x, pSt.VirtualBeam3Dir3D.y, pSt.VirtualBeam3Dir3D.z,
                                        hasState ? pSt.PrimaryArchitecture : EcmArchitecture.Barrage);
                                    b3AirScale *= Mathf.Pow(Mathf.Clamp(b3Mask, 0.05f, 1.0f), 0.25f);
                                }
                                slot.ShowVirtualBeam3Pie = true;
                                slot.VirtualBeam3Pie = new PieGeometry
                                {
                                    CenterLat = pos._latitude,
                                    CenterLon = pos._longitude,
                                    Heading = Utils.UnityYawToTrueHeading(pSt.VirtualBeam3HeadingDeg, pos),
                                    AngularWidth = fov,
                                    RangeDegrees = (float)(beam3._maxRange * rangeMult * beamReachScale * b3AirScale * UnityToDegrees)
                                };
                            }

                            if (EwConfig.MapShowEscortBubbles &&
                                EwMultiPodAndSurgeManager.TryGetEscortBubbleInfo(ecm, out float coverNm))
                            {
                                slot.ShowEscortBubble = true;
                                pos.GridCircle(coverNm * NmiToUnity, slot.EscortBubbleRing, CircleSegments);
                            }
                        }
                    }
                    else if (ep._noiseJamPower > 0f && !CarrierLaunchStandby.IsSilent(ecm) && !slot.ShowOwnSsjHalo &&
                        (slot.EaMode != AirborneEaMode.C2Attack || ep._type == ECMParameters.ECMType.Defensive))
                    {
                        slot.ShowOwnSsjHalo = true;
                        float haloRadiusUnity = (jMode == JammerEnergyMode.Spot ? 52f : 30f) * NmiToUnity;
                        pos.GridCircle(haloRadiusUnity, slot.SsjHaloRing, CircleSegments);
                    }
                }
            }

            slot.Active = slot.ShowRadarEnvelope || slot.ShowEsmRing || slot.ShowHostileJamPie || slot.ShowOwnSojPie || slot.ShowSecondarySojPie || slot.ShowVirtualBeam2Pie || slot.ShowVirtualBeam3Pie || slot.ShowOwnSsjHalo || slot.ShowEscortBubble;
            return slot.Active;
        }

        private static void BuildNotchedEnvelope(
            GeoPosition center,
            float flankRangeUnity,
            float corridorRangeUnity,
            bool hasNotch,
            float notchBearingDeg,
            List<GeoPosition> into)
        {
            into.Clear();
            Vector2 localCenter = Utils.longLatToLocal(center, Globals._currentCenterTile);
            for (int i = 0; i < CircleSegments; i++)
            {
                float bearingDeg = 360f * i / CircleSegments;
                float r = flankRangeUnity;
                if (hasNotch)
                {
                    float delta = Mathf.Abs(Mathf.DeltaAngle(bearingDeg, notchBearingDeg));
                    if (delta < 20f)
                    {
                        float t = Mathf.Clamp01((delta - 12f) / 8f);
                        r = Mathf.Lerp(corridorRangeUnity, flankRangeUnity, t);
                    }
                }

                float rad = bearingDeg / RadToDeg;
                GeoPosition pt = Utils.worldPositionFromUnityToLongLat(
                    new Vector3(localCenter.x + r * Mathf.Sin(rad), 0f, localCenter.y + r * Mathf.Cos(rad)),
                    Globals._currentCenterTile);
                pt._height = center._height;
                into.Add(pt);
            }
        }

        private static SensorSystemRadar FindLongestActiveSearchRadar(ObjectBase unit, out RadarEwProfile profile)
        {
            profile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, 0f);
            SensorSystemRadar best = null;
            float bestRange = -1f;
            List<SensorSystemRadar> search = unit._obp._searchRadarSystems;
            if (search == null)
                return null;

            for (int i = 0; i < search.Count; i++)
            {
                SensorSystemRadar r = search[i];
                if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || r._radar?._rp == null)
                    continue;

                if (r._radar._rp._maxRange > bestRange)
                {
                    bestRange = r._radar._rp._maxRange;
                    best = r;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, isTargetingRadar: false);
                    profile = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(r._radar._rp._jamResistanceDb));
                }
            }
            return best;
        }

        protected override void Render(MapRenderContext ctx)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                UnitVisualSlot s = _slots[i];
                if (!s.Active)
                    continue;

                if (s.ShowHostileJamPie)
                {
                    ctx.Pie(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in StrokeHostileJam).Fill(in FillHostileJam).Geometry(in s.HostileJamPie);
                }

                bool c2 = !s.IsSurging && s.EaMode == AirborneEaMode.C2Attack;
                bool hybrid = !s.IsSurging && s.EaMode == AirborneEaMode.Hybrid;
                if (s.ShowOwnSojPie)
                {
                    bool focused = s.JammerMode == JammerEnergyMode.Spot;
                    ref readonly MapStroke st = ref (c2 ? ref StrokeC2 : ref (hybrid ? ref StrokeHybrid :
                        ref (s.IsSurging ? ref StrokeOwnJamSurge : ref (focused ? ref StrokeOwnJamFocused : ref StrokeOwnJamWide))));
                    ref readonly MapFill fl = ref (c2 ? ref FillC2 : ref (hybrid ? ref FillHybrid :
                        ref (s.IsSurging ? ref FillOwnJamSurge : ref (focused ? ref FillOwnJamFocused : ref FillOwnJamWide))));
                    ctx.Pie(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in st)
                        .Fill(in fl)
                        .Geometry(in s.OwnSojPie);
                }

                if (s.ShowSecondarySojPie || s.ShowVirtualBeam2Pie || s.ShowVirtualBeam3Pie)
                {
                    ref readonly MapStroke st = ref (c2 ? ref StrokeC2 : ref (hybrid ? ref StrokeHybrid :
                        ref (s.IsSurging ? ref StrokeSecondaryJamSurge : ref StrokeSecondaryJam)));
                    ref readonly MapFill fl = ref (c2 ? ref FillC2 : ref (hybrid ? ref FillHybrid :
                        ref (s.IsSurging ? ref FillOwnJamSurge : ref FillSecondaryJam)));
                    if (s.ShowSecondarySojPie)
                        ctx.Pie(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in st).Fill(in fl).Geometry(in s.SecondarySojPie);
                    if (s.ShowVirtualBeam2Pie)
                        ctx.Pie(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in st).Fill(in fl).Geometry(in s.VirtualBeam2Pie);
                    if (s.ShowVirtualBeam3Pie)
                        ctx.Pie(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in st).Fill(in fl).Geometry(in s.VirtualBeam3Pie);
                }

                if (s.ShowEscortBubble && s.EscortBubbleRing.Count > 0)
                {
                    ctx.Polygon(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in StrokeEscortBubble)
                        .Fill(in FillEscortBubble)
                        .Vertices(s.EscortBubbleRing);
                }

                if (s.ShowOwnSsjHalo && s.SsjHaloRing.Count > 0)
                {
                    bool focused = s.JammerMode == JammerEnergyMode.Spot;
                    ref readonly MapStroke st = ref (focused ? ref StrokeOwnJamFocused : ref StrokeOwnJamWide);
                    ref readonly MapFill fl = ref (focused ? ref FillOwnJamFocused : ref FillOwnJamWide);
                    ctx.Polygon(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in st)
                        .Fill(in fl)
                        .Vertices(s.SsjHaloRing);
                }

                if (s.ShowBaselineDash && s.BaselineRing.Count > 0)
                {
                    ctx.Polygon(127).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in StrokeBaselineDash).Vertices(s.BaselineRing);
                }

                if (s.ShowRadarEnvelope && s.RadarEnvelope.Count > 0)
                {
                    bool stealth = s.RadarMode == RadarEnergyMode.Lpi;
                    ref readonly MapStroke st = ref (stealth ? ref StrokeRadarStealth : ref StrokeRadarBalanced);
                    ref readonly MapFill fl = ref (stealth ? ref FillRadarStealth : ref FillRadarBalanced);
                    ctx.Polygon(127).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in st)
                        .Fill(in fl)
                        .Vertices(s.RadarEnvelope);
                }

                if (s.ShowBurnThroughPie)
                {
                    ctx.Pie(128).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in StrokeBurnThrough).Fill(in FillBurnThrough).Geometry(in s.BurnThroughPie);
                }

                if (s.ShowEsmRing && s.EsmRing.Count > 0)
                {
                    MapStroke esmStroke = s.RadarMode switch
                    {
                        RadarEnergyMode.Lpi => StrokeEsmStealth,
                        RadarEnergyMode.BurnThrough => StrokeEsmBurn,
                        _ => StrokeEsmBalanced
                    };
                    ctx.Polygon(128).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in esmStroke).Vertices(s.EsmRing);
                }
            }

            for (int i = 0; i < _relayLineCount; i++)
            {
                ref readonly MapStroke stroke = ref (_relayReasons[i] == RelayReason.AntiJam ? ref StrokeBypass : ref StrokeOth);
                ctx.Polyline(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false).Stroke(in stroke).Vertices(_relayPoints[i]);
            }
            if (_hubDiamond.Count == 5)
                ctx.Polyline(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false).Stroke(in StrokeBypass).Vertices(_hubDiamond);

            for (int i = 0; i < _activeFallbackCepCount; i++)
            {
                if (_fallbackCepRings[i].Count > 2)
                {
                    GetTriangulationEllipseStyle(_fallbackCepKinds[i], _fallbackCepExpanded[i], out MapStroke cepStroke, out MapFill cepFill);
                    ctx.Polygon(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in cepStroke).Fill(in cepFill)
                        .Vertices(_fallbackCepRings[i]);
                }
            }

            for (int i = 0; i < _activeBracketCount; i++)
            {
                if (_bracketPoints[i].Count == 3)
                {
                    ref readonly MapStroke brStroke = ref GetTriangulationTickStroke(_bracketKinds[i], false);
                    ctx.Polyline(127).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in brStroke)
                        .Vertices(_bracketPoints[i]);
                }
            }

            for (int i = 0; i < _activeTickCount; i++)
            {
                if (_tickPoints[i].Count == 2)
                {
                    ref readonly MapStroke tkStroke = ref GetTriangulationTickStroke(_tickKinds[i], _tickIsReceiverStub[i]);
                    ctx.Polyline(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in tkStroke)
                        .Vertices(_tickPoints[i]);
                }
            }

            for (int i = 0; i < _activeStrobeLineCount; i++)
            {
                if (_strobePoints[i].Count == 2)
                {
                    ref readonly MapStroke chStroke = ref GetTriangulationChordStroke(_strobeKinds[i]);
                    ctx.Polyline(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in chStroke)
                        .Vertices(_strobePoints[i]);
                }
            }

            for (int i = 0; i < _activeFollowTetherCount; i++)
            {
                if (_followTetherPoints[i].Count == 2)
                {
                    ctx.Polyline(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in StrokeFollowTether)
                        .Vertices(_followTetherPoints[i]);
                }
                if (_followAnchorRings[i].Count > 2)
                {
                    ctx.Polygon(126).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                        .Stroke(in StrokeFollowTether)
                        .Vertices(_followAnchorRings[i]);
                }
            }

            if (_showAimPreviewRing && _aimPreviewRing.Count > 2)
            {
                ctx.Polygon(128).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                    .Stroke(in StrokeAimRangePreview)
                    .Fill(in FillAimRangePreview)
                    .Vertices(_aimPreviewRing);
            }
            if (_showAimPreviewCenterRing && _aimPreviewCenterRing.Count > 2)
            {
                ctx.Polygon(129).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                    .Stroke(in StrokeAimRangePreview)
                    .Vertices(_aimPreviewCenterRing);
            }
        }
    }
}
