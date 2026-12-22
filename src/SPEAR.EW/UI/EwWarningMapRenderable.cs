#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using MapControl;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Crisp vanilla-matched replacement MapRenderable for player RWR/ESM/MAWS bearing warning cones.
    /// Replaces Sea Power's hardcoded RadarIlluminationWarning red cone while preserving unit._rwrBearings
    /// for AI evasion and EwAutoCrewManager. Bound separately to Map.Sources and SecondMap.Sources so
    /// dual/PiP maps scale accurately to their own Zoom and Center latitude, completely independent of
    /// EwMapRenderable and EwConfig.EnableMapOverlay (Alt+E).
    /// </summary>
    internal sealed class EwWarningMapRenderable : MapRenderable
    {
        private const int SectorArcSegments = 16;
        private const int PulseSteps = 10;
        private const int PaletteSlots = 2 * (PulseSteps + 1);
        private const byte SectorArcLayer = 122;
        private const byte LockConeLayer = 123;
        private const byte LaunchConeLayer = 124;
        private const byte PitbullConeLayer = 125;

        private readonly byte _alwaysVisibleLayer = GizmoLayerManager.StoreLayer("ALWAYS_VISIBLE");
        private readonly List<MapWedgeSnapshot> _wedges = new(EwWarningManager.MaxTotalMapWedges);
        private readonly List<GeoPosition>[] _sectorArcBuffers = new List<GeoPosition>[EwWarningManager.MaxTotalMapWedges];
        private readonly bool[] _sectorArcActive = new bool[EwWarningManager.MaxTotalMapWedges];

        private float _lastZoom = float.NaN;
        private double _lastLat = double.NaN;
        private float _selectedRangeDeg;
        private float _fleetRangeDeg;
        private int _lastSelectedId = -1;
        private uint _lastDataVersion;
        private bool _hasSnapshot;
        private int _lastCount;
        private int _lastPulseSignature;
        private double _lastUpdateTime = -10.0;

        // Quantized palette cache (10 steps: 0..10 for alphaFactor in [0.0..1.0]).
        private readonly MapStroke[] _lockStroke = new MapStroke[2];
        private readonly MapFill[] _lockFill = new MapFill[2];
        private readonly MapStroke[] _lockArcStroke = new MapStroke[2];

        private readonly MapStroke[] _launchStroke = new MapStroke[PaletteSlots];
        private readonly MapFill[] _launchFill = new MapFill[PaletteSlots];
        private readonly MapStroke[] _launchArcStroke = new MapStroke[PaletteSlots];

        private readonly MapStroke[] _pitbullStroke = new MapStroke[PaletteSlots];
        private readonly MapFill[] _pitbullFill = new MapFill[PaletteSlots];
        private readonly MapStroke[] _pitbullArcStroke = new MapStroke[PaletteSlots];

        private readonly MapStroke[] _mawsStroke = new MapStroke[PaletteSlots];
        private readonly MapFill[] _mawsFill = new MapFill[PaletteSlots];
        private readonly MapStroke[] _mawsArcStroke = new MapStroke[PaletteSlots];

        internal EwWarningMapRenderable()
        {
            for (int i = 0; i < _sectorArcBuffers.Length; i++)
                _sectorArcBuffers[i] = new List<GeoPosition>(SectorArcSegments + 1);
            BuildPalette();
        }

        private void BuildPalette()
        {
            // Lock (steady: index 0 = fleet, index 1 = selected) — crisp amber-orange cone.
            for (int sel = 0; sel < 2; sel++)
            {
                float fillMult = sel == 1 ? 1.0f : 0.40f;
                float strokeMult = sel == 1 ? 1.0f : 0.55f;
                float thick = sel == 1 ? 1.8f : 1.1f;
                float arcThick = sel == 1 ? 1.2f : 1.0f;
                _lockStroke[sel] = MakeStroke(245, 217, 100, 10, 255, 251, 185, 45, thick, strokeMult);
                _lockFill[sel] = MakeFill(145, 234, 130, 15, 140, 245, 165, 30, fillMult);
                _lockArcStroke[sel] = MakeStroke(175, 217, 100, 10, 185, 251, 185, 45, arcThick, strokeMult);
            }

            // Pulsing states: index = sel * 11 + step (step 0..10 -> 0.0..1.0).
            for (int sel = 0; sel < 2; sel++)
            {
                float baseFillMult = sel == 1 ? 1.0f : 0.40f;
                float baseStrokeMult = sel == 1 ? 1.0f : 0.55f;
                float thick = sel == 1 ? 1.9f : 1.15f;
                float arcThick = sel == 1 ? 1.2f : 1.0f;
                for (int step = 0; step <= PulseSteps; step++)
                {
                    int idx = sel * (PulseSteps + 1) + step;
                    float mFill = baseFillMult * (step * 0.1f);
                    float mStroke = baseStrokeMult * (step * 0.1f);

                    // Launch: crisp vanilla-matched bright red cone.
                    _launchStroke[idx] = MakeStroke(255, 225, 30, 30, 255, 255, 75, 75, thick, mStroke);
                    _launchFill[idx] = MakeFill(175, 235, 40, 40, 175, 245, 50, 50, mFill);
                    _launchArcStroke[idx] = MakeStroke(180, 225, 30, 30, 190, 255, 75, 75, arcThick, mStroke);

                    // Pitbull: intense crimson-red cone.
                    _pitbullStroke[idx] = MakeStroke(255, 185, 15, 25, 255, 255, 45, 65, sel == 1 ? thick + 0.2f : thick + 0.05f, mStroke);
                    _pitbullFill[idx] = MakeFill(205, 235, 25, 35, 205, 255, 40, 55, mFill);
                    _pitbullArcStroke[idx] = MakeStroke(190, 185, 15, 25, 200, 255, 45, 65, arcThick, mStroke);

                    // MAWS plume: crisp orange-magenta cone.
                    _mawsStroke[idx] = MakeStroke(250, 200, 50, 15, 255, 245, 105, 175, thick, mStroke);
                    _mawsFill[idx] = MakeFill(165, 235, 80, 20, 165, 225, 65, 210, mFill);
                    _mawsArcStroke[idx] = MakeStroke(180, 200, 50, 15, 190, 245, 105, 175, arcThick, mStroke);
                }
            }
        }

        private static MapStroke MakeStroke(byte da, byte dr, byte dg, byte db, byte na, byte nr, byte ng, byte nb, float thickness, float alphaMult)
        {
            byte dA = (byte)Mathf.Clamp(Mathf.RoundToInt(da * alphaMult), 0, 255);
            byte nA = (byte)Mathf.Clamp(Mathf.RoundToInt(na * alphaMult), 0, 255);
            return MapStroke.From(
                Noesis.Color.FromArgb(dA, dr, dg, db),
                Noesis.Color.FromArgb(nA, nr, ng, nb),
                thickness);
        }

        private static MapFill MakeFill(byte da, byte dr, byte dg, byte db, byte na, byte nr, byte ng, byte nb, float alphaMult)
        {
            byte dA = (byte)Mathf.Clamp(Mathf.RoundToInt(da * alphaMult), 0, 255);
            byte nA = (byte)Mathf.Clamp(Mathf.RoundToInt(na * alphaMult), 0, 255);
            return MapFill.From(
                Noesis.Color.FromArgb(dA, dr, dg, db),
                Noesis.Color.FromArgb(nA, nr, ng, nb));
        }

        internal void UpdateForMap(SceneMapViewModel mapVm, ObjectBase selected, double unscaledTime)
        {
            if (mapVm == null || mapVm.DisplayMap == null || !EwConfig.EnableMod || !EwConfig.EnableMapWarningWedges)
            {
                ClearAndDirty();
                return;
            }

            float zoom = mapVm.DisplayMap.Zoom;
            double lat = mapVm.DisplayMap.Center._latitude;
            int selectedId = selected != null ? selected.UniqueID : -1;
            uint dataVersion = EwWarningManager.DataVersion;

            bool viewChanged = float.IsNaN(_lastZoom) || Math.Abs(zoom - _lastZoom) > 0.02f ||
                               double.IsNaN(_lastLat) || Math.Abs(lat - _lastLat) > 0.5;
            bool dataChanged = !_hasSnapshot || dataVersion != _lastDataVersion || selectedId != _lastSelectedId;

            bool hasPulsing = EwWarningManager.HasAnyActivePulsingWedge;
            double minInterval = hasPulsing ? 0.085 : 0.25; // ~11.8 Hz only when a pulsing cone exists
            if (!viewChanged && !dataChanged && unscaledTime >= _lastUpdateTime && unscaledTime - _lastUpdateTime < minInterval)
                return;

            _lastUpdateTime = unscaledTime;

            int pLaunch = Mathf.Clamp(Mathf.RoundToInt(WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.Launch, unscaledTime) * PulseSteps), 0, PulseSteps);
            int pPitbull = Mathf.Clamp(Mathf.RoundToInt(WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.Pitbull, unscaledTime) * PulseSteps), 0, PulseSteps);
            int pMaws = Mathf.Clamp(Mathf.RoundToInt(WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.MawsPlume, unscaledTime) * PulseSteps), 0, PulseSteps);
            int candidatePulseSig = hasPulsing ? (pLaunch | (pPitbull << 4) | (pMaws << 8)) : 0;

            if (!viewChanged && !dataChanged && candidatePulseSig == _lastPulseSignature)
                return;

            _lastZoom = zoom;
            _lastLat = lat;
            _lastSelectedId = selectedId;
            _lastDataVersion = dataVersion;
            _hasSnapshot = true;

            float selectedPx = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(zoom, isSelectedUnit: true);
            float fleetPx = WarningPhysicsMath.ComputeAdaptiveConeTargetPx(zoom, isSelectedUnit: false);
            _selectedRangeDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(zoom, lat, selectedPx);
            _fleetRangeDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(zoom, lat, fleetPx);

            EwWarningManager.CopyPlayerMapWedges(selected, _wedges, out bool actualPulsing);
            int pulseSig = actualPulsing ? (pLaunch | (pPitbull << 4) | (pMaws << 8)) : 0;

            if (_wedges.Count == 0 && _lastCount == 0)
            {
                _lastPulseSignature = 0;
                return;
            }

            if (_wedges.Count == 0)
            {
                _lastCount = 0;
                _lastPulseSignature = 0;
                MarkDirty();
                return;
            }

            // Always sync outer sector-error arc vertices with current cone origins before MarkDirty()
            // (never mutate inside Render) so MapSourceSet.Verify() always matches and fast units never drift.
            RebuildSectorArcBuffers();

            _lastCount = _wedges.Count;
            _lastPulseSignature = pulseSig;
            MarkDirty();
        }

        private void RebuildSectorArcBuffers()
        {
            for (int i = 0; i < _wedges.Count; i++)
            {
                MapWedgeSnapshot w = _wedges[i];
                if (!WarningPhysicsMath.ShouldShowSectorErrorArcAtZoom(w.HalfErrorDeg, _lastZoom))
                {
                    _sectorArcActive[i] = false;
                    continue;
                }

                float halfSpan = WarningPhysicsMath.ComputeSectorErrorHalfSpanDeg(w.HalfErrorDeg);
                float rangeDeg = w.IsSelectedUnit ? _selectedRangeDeg : _fleetRangeDeg;
                double startBrg = w.TrueDisplayBearingDeg - halfSpan;
                double stepDeg = (halfSpan * 2.0) / SectorArcSegments;

                List<GeoPosition> buf = _sectorArcBuffers[i];
                buf.Clear();
                for (int s = 0; s <= SectorArcSegments; s++)
                {
                    WarningPhysicsMath.ComputeSphericalArcPoint(
                        w.CenterLat,
                        w.CenterLon,
                        startBrg + stepDeg * s,
                        rangeDeg,
                        out double ptLat,
                        out double ptLon);
                    buf.Add(new GeoPosition(ptLat, ptLon));
                }
                _sectorArcActive[i] = true;
            }
        }

        internal void ClearAndDirty()
        {
            _hasSnapshot = false;
            if (_wedges.Count > 0 || _lastCount > 0)
            {
                _wedges.Clear();
                _lastCount = 0;
                _lastPulseSignature = 0;
                MarkDirty();
            }
        }

        protected override void Render(MapRenderContext ctx)
        {
            if (_wedges.Count == 0 || float.IsNaN(_lastZoom))
                return;

            int pLaunch = Mathf.Clamp(_lastPulseSignature & 0xF, 0, PulseSteps);
            int pPitbull = Mathf.Clamp((_lastPulseSignature >> 4) & 0xF, 0, PulseSteps);
            int pMaws = Mathf.Clamp((_lastPulseSignature >> 8) & 0xF, 0, PulseSteps);

            for (int i = 0; i < _wedges.Count; i++)
            {
                MapWedgeSnapshot w = _wedges[i];
                int sel = w.IsSelectedUnit ? 1 : 0;
                float rangeDeg = w.IsSelectedUnit ? _selectedRangeDeg : _fleetRangeDeg;
                float coneWidthDeg = WarningPhysicsMath.ComputeConeWidthDeg(w.HalfErrorDeg);

                PieGeometry pie = new PieGeometry
                {
                    CenterLat = w.CenterLat,
                    CenterLon = w.CenterLon,
                    Heading = w.TrueDisplayBearingDeg,
                    AngularWidth = coneWidthDeg,
                    RangeDegrees = rangeDeg
                };

                switch (w.State)
                {
                    case WarningThreatState.Pitbull:
                    {
                        int idx = sel * (PulseSteps + 1) + pPitbull;
                        if (_sectorArcActive[i])
                        {
                            ctx.Polyline(SectorArcLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                                .Stroke(in _pitbullArcStroke[idx]).Vertices(_sectorArcBuffers[i]);
                        }
                        ctx.Pie(PitbullConeLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _pitbullStroke[idx]).Fill(in _pitbullFill[idx]).Geometry(in pie);
                        break;
                    }
                    case WarningThreatState.MawsPlume:
                    {
                        int idx = sel * (PulseSteps + 1) + pMaws;
                        if (_sectorArcActive[i])
                        {
                            ctx.Polyline(SectorArcLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                                .Stroke(in _mawsArcStroke[idx]).Vertices(_sectorArcBuffers[i]);
                        }
                        ctx.Pie(LaunchConeLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _mawsStroke[idx]).Fill(in _mawsFill[idx]).Geometry(in pie);
                        break;
                    }
                    case WarningThreatState.Launch:
                    {
                        int idx = sel * (PulseSteps + 1) + pLaunch;
                        if (_sectorArcActive[i])
                        {
                            ctx.Polyline(SectorArcLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                                .Stroke(in _launchArcStroke[idx]).Vertices(_sectorArcBuffers[i]);
                        }
                        ctx.Pie(LaunchConeLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _launchStroke[idx]).Fill(in _launchFill[idx]).Geometry(in pie);
                        break;
                    }
                    case WarningThreatState.Lock:
                    {
                        if (_sectorArcActive[i])
                        {
                            ctx.Polyline(SectorArcLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                                .Stroke(in _lockArcStroke[sel]).Vertices(_sectorArcBuffers[i]);
                        }
                        ctx.Pie(LockConeLayer).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _lockStroke[sel]).Fill(in _lockFill[sel]).Geometry(in pie);
                        break;
                    }
                }
            }
        }
    }
}
