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
    /// Dedicated lightweight MapRenderable for player RWR/ESM/MAWS bearing warning wedges.
    /// Bound separately to Map.Sources and SecondMap.Sources so dual/PiP maps scale accurately
    /// to their own Zoom and Center latitude, and kept completely independent of EwMapRenderable
    /// and EwConfig.EnableMapOverlay (Alt+E).
    /// </summary>
    internal sealed class EwWarningMapRenderable : MapRenderable
    {
        private readonly byte _alwaysVisibleLayer = GizmoLayerManager.StoreLayer("ALWAYS_VISIBLE");
        private readonly List<MapWedgeSnapshot> _wedges = new(EwWarningManager.MaxTotalMapWedges);
        private float _lastZoom = float.NaN;
        private double _lastLat = double.NaN;
        private int _lastCount;
        private int _lastPulseSignature;
        private double _lastUpdateTime = -10.0;

        // Quantized palette cache (10 steps: 0..10 for alphaFactor in [0.0..1.0]).
        private readonly MapStroke[] _lockStroke = new MapStroke[2];
        private readonly MapFill[] _lockFill = new MapFill[2];
        private readonly MapStroke[] _launchStroke = new MapStroke[22];
        private readonly MapFill[] _launchFill = new MapFill[22];
        private readonly MapStroke[] _pitbullStroke = new MapStroke[22];
        private readonly MapFill[] _pitbullFill = new MapFill[22];
        private readonly MapStroke[] _mawsStroke = new MapStroke[22];
        private readonly MapFill[] _mawsFill = new MapFill[22];

        internal EwWarningMapRenderable()
        {
            BuildPalette();
        }

        private void BuildPalette()
        {
            // Lock (steady: index 0 = fleet 0.60x, index 1 = selected 1.0x)
            for (int sel = 0; sel < 2; sel++)
            {
                float mult = sel == 1 ? 1.0f : 0.60f;
                _lockStroke[sel] = MakeStroke(220, 217, 119, 6, 235, 251, 191, 36, sel == 1 ? 2.0f : 1.5f, mult);
                _lockFill[sel] = MakeFill(60, 217, 119, 6, 65, 251, 191, 36, mult);
            }

            // Pulsing states: index = sel * 11 + step (step 0..10 -> 0.0..1.0)
            for (int sel = 0; sel < 2; sel++)
            {
                float baseMult = sel == 1 ? 1.0f : 0.60f;
                float thick = sel == 1 ? 2.2f : 1.6f;
                for (int step = 0; step <= 10; step++)
                {
                    int idx = sel * 11 + step;
                    float m = baseMult * (step * 0.1f);
                    _launchStroke[idx] = MakeStroke(235, 220, 38, 38, 245, 248, 113, 113, thick, m);
                    _launchFill[idx] = MakeFill(75, 220, 38, 38, 80, 239, 68, 68, m);

                    _pitbullStroke[idx] = MakeStroke(250, 185, 28, 28, 255, 255, 80, 80, thick + 0.3f, m);
                    _pitbullFill[idx] = MakeFill(95, 239, 68, 68, 100, 255, 60, 60, m);

                    _mawsStroke[idx] = MakeStroke(235, 194, 65, 12, 245, 244, 114, 182, thick, m);
                    _mawsFill[idx] = MakeFill(75, 234, 88, 12, 80, 217, 70, 239, m);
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
                if (_lastCount > 0)
                {
                    _wedges.Clear();
                    _lastCount = 0;
                    _lastPulseSignature = 0;
                    MarkDirty();
                }
                return;
            }

            float zoom = mapVm.DisplayMap.Zoom;
            double lat = mapVm.DisplayMap.Center._latitude;
            bool viewChanged = float.IsNaN(_lastZoom) || Math.Abs(zoom - _lastZoom) > 0.02f ||
                               double.IsNaN(_lastLat) || Math.Abs(lat - _lastLat) > 0.5;

            bool hasPulsing = EwWarningManager.HasAnyActivePulsingWedge;
            double minInterval = hasPulsing ? 0.085 : 0.25; // ~11.8 Hz only when a pulsing wedge exists
            if (!viewChanged && unscaledTime >= _lastUpdateTime && unscaledTime - _lastUpdateTime < minInterval)
                return;

            _lastUpdateTime = unscaledTime;
            _lastZoom = zoom;
            _lastLat = lat;

            EwWarningManager.CopyPlayerMapWedges(selected, _wedges, out bool actualPulsing);

            int pLaunch = Mathf.Clamp(Mathf.RoundToInt(WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.Launch, unscaledTime) * 10f), 0, 10);
            int pPitbull = Mathf.Clamp(Mathf.RoundToInt(WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.Pitbull, unscaledTime) * 10f), 0, 10);
            int pMaws = Mathf.Clamp(Mathf.RoundToInt(WarningPhysicsMath.ComputePulseAlphaFactor(WarningThreatState.MawsPlume, unscaledTime) * 10f), 0, 10);
            int pulseSig = actualPulsing ? (pLaunch | (pPitbull << 4) | (pMaws << 8)) : 0;

            if (_wedges.Count == 0 && _lastCount == 0)
                return;

            if (_wedges.Count == _lastCount && !viewChanged && !actualPulsing && pulseSig == _lastPulseSignature)
            {
                // Still refresh when warning data updates (positions/bearings change at 0.3 s tick).
            }

            _lastCount = _wedges.Count;
            _lastPulseSignature = pulseSig;
            MarkDirty();
        }

        internal void ClearAndDirty()
        {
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

            float selectedRangeDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(_lastZoom, _lastLat, 48f);
            float fleetRangeDeg = WarningPhysicsMath.ComputeAdaptiveWedgeRangeDeg(_lastZoom, _lastLat, 36f);

            int pLaunch = Mathf.Clamp(Mathf.RoundToInt((_lastPulseSignature & 0xF)), 0, 10);
            int pPitbull = Mathf.Clamp(Mathf.RoundToInt((_lastPulseSignature >> 4) & 0xF), 0, 10);
            int pMaws = Mathf.Clamp(Mathf.RoundToInt((_lastPulseSignature >> 8) & 0xF), 0, 10);

            for (int i = 0; i < _wedges.Count; i++)
            {
                MapWedgeSnapshot w = _wedges[i];
                int sel = w.IsSelectedUnit ? 1 : 0;
                float rangeDeg = w.IsSelectedUnit ? selectedRangeDeg : fleetRangeDeg;
                float widthDeg = Math.Max(4.0f, w.HalfErrorDeg * 2.0f);

                PieGeometry pie = new PieGeometry
                {
                    CenterLat = w.CenterLat,
                    CenterLon = w.CenterLon,
                    Heading = w.TrueDisplayBearingDeg,
                    AngularWidth = widthDeg,
                    RangeDegrees = rangeDeg
                };

                switch (w.State)
                {
                    case WarningThreatState.Pitbull:
                    {
                        int idx = sel * 11 + pPitbull;
                        ctx.Pie(131).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _pitbullStroke[idx]).Fill(in _pitbullFill[idx]).Geometry(in pie);
                        break;
                    }
                    case WarningThreatState.MawsPlume:
                    {
                        int idx = sel * 11 + pMaws;
                        ctx.Pie(130).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _mawsStroke[idx]).Fill(in _mawsFill[idx]).Geometry(in pie);
                        break;
                    }
                    case WarningThreatState.Launch:
                    {
                        int idx = sel * 11 + pLaunch;
                        ctx.Pie(130).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _launchStroke[idx]).Fill(in _launchFill[idx]).Geometry(in pie);
                        break;
                    }
                    case WarningThreatState.Lock:
                    {
                        ctx.Pie(129).GizmoLayer(_alwaysVisibleLayer).Pickable(false)
                            .Stroke(in _lockStroke[sel]).Fill(in _lockFill[sel]).Geometry(in pie);
                        break;
                    }
                }
            }
        }
    }
}
