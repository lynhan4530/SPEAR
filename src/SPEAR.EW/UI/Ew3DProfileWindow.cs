#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace DynamicEwMod.UI
{
    internal sealed class Ew3DProfileWindow : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.Ew3DProfile;
        private const int CanvasW = 620;
        private const int CanvasH = 188;
        private const int PlotLeft = 46;
        private const int PlotRight = CanvasW - 18;
        private const int PlotBottom = 26; // Texture2D y=0 is bottom
        private const int PlotTop = CanvasH - 14;
        private const int XZero = PlotRight - 14;
        private const int PlotSpanX = PlotRight - PlotLeft - 24;
        private const int ElevSampleCount = 129; // 0.0° .. 64.0° at 0.5° step
        private const float ElevStepDeg = 0.5f;
        private const float RadToDeg = 57.29578f;

        private static bool _isOpen;
        private static int _bringToFrontFrames;

        internal static bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (_isOpen == value)
                    return;
                _isOpen = value;
                if (_isOpen)
                    _bringToFrontFrames = 2;
                else
                    SpearOverlayUi.UnregisterWindow(WindowId);
            }
        }

        private struct EnemyPoint
        {
            internal bool Active;
            internal string Text;
            internal float RangeNm;
            internal float AltFeet;
            internal float BearingDeg;
            internal int StyleKind; // 0=solid, 1=dashed, 2=dotted
        }

        private struct LabelPlacement
        {
            internal bool Active;
            internal float TexX;
            internal float TexY;
            internal float MarkerTexY;
            internal string Text;
            internal Color32 TextColor;
            internal bool AlignRight;
            internal bool IsOwnUnit;
        }

        private Rect _windowRect = new Rect(64f, 110f, 648f, 332f);
        internal Rect Bounds { get => _windowRect; set => _windowRect = value; }
        private Texture2D _tex;
        private Color32[] _pixels;
        private Color32[] _basePixels;

        private readonly EwUnitStateManager.IncomingJammerSnapshot[] _jamSnaps = new EwUnitStateManager.IncomingJammerSnapshot[3];
        private readonly float[] _elevRangeNm = new float[ElevSampleCount];
        private readonly EnemyPoint[] _points = new EnemyPoint[3];
        private readonly LabelPlacement[] _labels = new LabelPlacement[4];
        private int _pointCount;
        private int _labelCount;

        private double _lastRefreshUnscaled = -10.0;
        private int _lastUnitId;
        private float _axisMaxNm = 40f;
        private float _axisMaxFt = 40000f;
        private bool _isAircraftMode;
        private bool _autoRangeScale = true;
        private float _manualRangeNm = 160f;
        private bool _forceRedraw;
        private bool _isPlayerUnit = true;
        private bool _hasHorizonLabel;
        private float _horizonLabelTexX;
        private float _horizonLabelTexY;

        private string _badgeText = "No Unit Selected";
        private string _cell1Lbl = "Status";
        private string _cell1Val = "Standby";
        private string _cell2Lbl = "Coverage";
        private string _cell2Val = "None";
        private string _cell3Lbl = "3D Geometry";
        private string _cell3Val = "Nominal";
        private Color _cell1Col = new Color(0.85f, 0.87f, 0.90f);
        private Color _cell2Col = new Color(0.22f, 0.74f, 0.97f);
        private Color _cell3Col = new Color(0.13f, 0.77f, 0.37f);

        private GUIStyle _lblTiny;
        private GUIStyle _lblTinyBold;
        private GUIStyle _lblBadge;

        // Pre-allocated palette colors (zero per-frame allocations)
        private static readonly Color32 ColBg = new Color32(20, 22, 26, 255);
        private static readonly Color32 ColSeaFill = new Color32(24, 52, 76, 255);
        private static readonly Color32 ColSeaLine = new Color32(56, 189, 248, 220);
        private static readonly Color32 ColGrid = new Color32(44, 49, 57, 255);
        private static readonly Color32 ColTextMuted = new Color32(146, 152, 162, 255);
        private static readonly Color32 ColTextLight = new Color32(228, 231, 236, 255);
        private static readonly Color32 ColCyan = new Color32(56, 189, 248, 255);
        private static readonly Color32 ColGreen = new Color32(34, 197, 94, 255);
        private static readonly Color32 ColAmber = new Color32(216, 166, 77, 255);
        private static readonly Color32 ColRed = new Color32(239, 68, 68, 255);
        private static readonly Color32 ColPurple = new Color32(168, 85, 247, 255);
        private static readonly Color32 ColMagenta = new Color32(217, 70, 239, 255);
        private static readonly Color32 ColLeader = new Color32(115, 122, 134, 200);
        private static readonly Color32 ColHorizonFill = new Color32(10, 18, 29, 175);
        private static readonly Color32 ColHorizonLine = new Color32(100, 152, 198, 225);
        private static readonly Color32 ColRadarFill = new Color32(56, 189, 248, 38);
        private static readonly Color32 ColRadarEdge = new Color32(56, 189, 248, 220);
        private static readonly Color32 ColRadarClearArc = new Color32(56, 189, 248, 95);
        private static readonly Color32 ColNotchFill = new Color32(239, 68, 68, 46);
        private static readonly Color32 ColNotchEdge = new Color32(245, 130, 65, 225);

        private void OnDisable()
        {
            SpearOverlayUi.UnregisterWindow(WindowId);
        }

        private void OnDestroy()
        {
            SpearOverlayUi.UnregisterWindow(WindowId);
            IsOpen = false;
            if (_tex != null)
            {
                Destroy(_tex);
                _tex = null;
            }
        }

        internal void RenderWindow()
        {
            if (!IsOpen)
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            if (EwGuiStyles.ShouldHideGui(respectHudHidden: true, out bool leftMission))
            {
                if (leftMission)
                    IsOpen = false;
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            EwGuiStyles.EnsureInitialized();
            EnsureStyles();
            EnsureCanvas();

            ObjectBase sel = GetSelectedUnit();
            int selId = (sel != null && !sel.IsDestroyed) ? sel.UniqueID : 0;
            double unscaledNow = Time.unscaledTimeAsDouble;
            if (_forceRedraw || selId != _lastUnitId || unscaledNow - _lastRefreshUnscaled >= 0.25 || unscaledNow < _lastRefreshUnscaled)
            {
                _forceRedraw = false;
                _lastUnitId = selId;
                _lastRefreshUnscaled = unscaledNow;
                RebuildPlot(sel);
            }

            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, string.Empty, GUIStyle.none);
            SpearOverlayUi.ApplyBringToFront(WindowId, ref _bringToFrontFrames);
            SpearOverlayUi.RegisterWindow(WindowId, _windowRect);
        }

        private void EnsureStyles()
        {
            if (_lblTiny != null)
                return;

            _lblTiny = new GUIStyle(EwGuiStyles.LabelMuted)
            {
                fontSize = 10,
                clipping = TextClipping.Overflow,
                wordWrap = false
            };
            _lblTinyBold = new GUIStyle(EwGuiStyles.LabelText)
            {
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Overflow,
                wordWrap = false
            };
            _lblBadge = new GUIStyle(EwGuiStyles.LabelMuted)
            {
                fontSize = 11,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
        }

        private void EnsureCanvas()
        {
            if (_tex != null)
                return;

            _tex = new Texture2D(CanvasW, CanvasH, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            _pixels = new Color32[CanvasW * CanvasH];
            _basePixels = new Color32[CanvasW * CanvasH];

            for (int i = 0; i < _basePixels.Length; i++)
                _basePixels[i] = ColBg;

            // Sea band & horizon line
            FillRectRaw(_basePixels, PlotLeft, 2, PlotRight - PlotLeft, PlotBottom - 2, ColSeaFill);
            DrawLineRaw(_basePixels, PlotLeft, PlotBottom, PlotRight, PlotBottom, ColSeaLine, 0);

            // Altitude gridlines (0..40k / 50k divided in 4 bands)
            for (int g = 1; g <= 4; g++)
            {
                int gy = PlotBottom + (int)((PlotTop - PlotBottom) * (g / 4f));
                DrawLineRaw(_basePixels, PlotLeft, gy, PlotRight, gy, ColGrid, 2);
            }

            // Range vertical gridlines (4 divisions)
            for (int r = 0; r <= 4; r++)
            {
                int gx = PlotRight - 14 - (int)((PlotRight - PlotLeft - 24) * (r / 4f));
                DrawLineRaw(_basePixels, gx, PlotBottom, gx, PlotTop, ColGrid, 2);
            }

            Array.Copy(_basePixels, _pixels, _pixels.Length);
            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
        }

        private void DrawWindow(int id)
        {
            GUI.Box(new Rect(0f, 0f, _windowRect.width, _windowRect.height), GUIContent.none, EwGuiStyles.BoxPanel);
            EwGuiStyles.DrawBorder(new Rect(0f, 0f, _windowRect.width, _windowRect.height));

            // Header bar
            GUI.DrawTexture(new Rect(1f, 1f, _windowRect.width - 2f, 26f), EwGuiStyles.TexHeaderBg);
            GUI.Label(new Rect(10f, 3f, 195f, 22f), "3D EW Elevation Profile", EwGuiStyles.LabelHeader);
            GUI.Label(new Rect(206f, 4f, _windowRect.width - 242f, 20f), _badgeText, _lblBadge);

            if (GUI.Button(new Rect(_windowRect.width - 26f, 4f, 20f, 18f), "×", EwGuiStyles.BtnNormal))
            {
                IsOpen = false;
                EwUnitStateManager.NotifyMapOverlayChanged();
            }

            // Pixel plot canvas
            Rect canvasRect = new Rect(14f, 32f, CanvasW, CanvasH);
            GUI.DrawTexture(canvasRect, _tex);
            EwGuiStyles.DrawBorder(canvasRect);

            // Axis & side labels (IMGUI top-down Y = canvasRect.y + (CanvasH - 1 - texY))
            if (_isPlayerUnit)
            {
                DrawCanvasText(canvasRect, 4f, PlotTop - 2, "ENEMY", ColRed, alignRight: false, bold: true);
                DrawCanvasText(canvasRect, PlotRight - 4f, PlotTop - 2, "FRIENDLY", ColCyan, alignRight: true, bold: true);
            }
            else
            {
                DrawCanvasText(canvasRect, 4f, PlotTop - 2, "OPPOSING", ColCyan, alignRight: false, bold: true);
                DrawCanvasText(canvasRect, PlotRight - 4f, PlotTop - 2, "SELECTED", ColRed, alignRight: true, bold: true);
            }

            for (int g = 0; g <= 4; g++)
            {
                int texY = PlotBottom + (int)((PlotTop - PlotBottom) * (g / 4f));
                string altLbl = g == 0 ? "Sea" : $"{(_axisMaxFt * (g / 4f)) / 1000f:0}k";
                DrawCanvasText(canvasRect, PlotLeft - 5f, texY + 6f, altLbl, ColTextMuted, alignRight: true, bold: false);
            }

            for (int r = 0; r <= 4; r++)
            {
                int texX = XZero - (int)(PlotSpanX * (r / 4f));
                string nmLbl = $"{(_axisMaxNm * (r / 4f)):0} nm";
                DrawCanvasText(canvasRect, texX - 16f, PlotBottom - 5f, nmLbl, ColTextMuted, alignRight: false, bold: false);
            }

            if (_hasHorizonLabel)
            {
                DrawCanvasText(canvasRect, _horizonLabelTexX, _horizonLabelTexY, "Radar Horizon (4/3 Earth)", ColHorizonLine, alignRight: false, bold: false);
            }

            // Dynamic anti-overlap entity labels
            for (int i = 0; i < _labelCount; i++)
            {
                LabelPlacement lp = _labels[i];
                if (!lp.Active)
                    continue;

                DrawCanvasText(canvasRect, lp.TexX, lp.TexY, lp.Text, lp.TextColor, lp.AlignRight, bold: true);
            }

            // Range Zoom control bar
            float barY = canvasRect.yMax + 6f;
            GUIStyle autoStyle = _autoRangeScale ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal;
            if (GUI.Button(new Rect(14f, barY, 50f, 20f), "Auto", autoStyle))
            {
                _autoRangeScale = true;
                _forceRedraw = true;
            }
            GUI.Label(new Rect(70f, barY + 2f, 44f, 18f), "Range:", _lblTiny);
            float newSlider = GUI.HorizontalSlider(new Rect(116f, barY + 4f, 382f, 16f), _manualRangeNm, 25f, 300f);
            float snapped = Mathf.Round(newSlider / 5f) * 5f;
            if (Mathf.Abs(snapped - _manualRangeNm) >= 1f)
            {
                _autoRangeScale = false;
                _manualRangeNm = Mathf.Clamp(snapped, 25f, 300f);
                _forceRedraw = true;
            }
            string scaleLbl = _autoRangeScale ? $"Auto ({_axisMaxNm:0} nm)" : $"Manual: {_axisMaxNm:0} nm";
            GUI.Label(new Rect(504f, barY + 2f, 130f, 18f), scaleLbl, _lblTiny);

            // Bottom 3-cell summary strip
            float stripY = barY + 26f;
            float cellW = (_windowRect.width - 28f) / 3f;
            DrawSummaryCell(new Rect(14f, stripY, cellW - 4f, 62f), _cell1Lbl, _cell1Val, _cell1Col);
            DrawSummaryCell(new Rect(14f + cellW, stripY, cellW - 4f, 62f), _cell2Lbl, _cell2Val, _cell2Col);
            DrawSummaryCell(new Rect(14f + cellW * 2f, stripY, cellW, 62f), _cell3Lbl, _cell3Val, _cell3Col);

            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width - 30f, 28f));
        }

        private void DrawSummaryCell(Rect r, string label, string value, Color valCol)
        {
            GUI.DrawTexture(r, EwGuiStyles.TexHeaderBg);
            EwGuiStyles.DrawBorder(r);
            GUI.Label(new Rect(r.x + 8f, r.y + 6f, r.width - 16f, 18f), label, _lblTiny);
            Color prev = GUI.color;
            GUI.color = valCol;
            GUI.Label(new Rect(r.x + 8f, r.y + 26f, r.width - 16f, 24f), value, EwGuiStyles.LabelText);
            GUI.color = prev;
        }

        private void DrawCanvasText(Rect canvasRect, float texX, float texY, string text, Color32 col, bool alignRight, bool bold)
        {
            GUIStyle st = bold ? _lblTinyBold : _lblTiny;
            float guiY = canvasRect.y + (CanvasH - 1 - texY);
            Color prev = GUI.color;
            GUI.color = col;
            if (alignRight)
            {
                st.alignment = TextAnchor.UpperRight;
                GUI.Label(new Rect(canvasRect.x + texX - 180f, guiY, 180f, 16f), text, st);
            }
            else
            {
                st.alignment = TextAnchor.UpperLeft;
                GUI.Label(new Rect(canvasRect.x + texX, guiY, 220f, 16f), text, st);
            }
            st.alignment = TextAnchor.MiddleLeft;
            GUI.color = prev;
        }

        private void RebuildPlot(ObjectBase unit)
        {
            Array.Copy(_basePixels, _pixels, _pixels.Length);
            _pointCount = 0;
            _labelCount = 0;
            _hasHorizonLabel = false;

            if (unit == null || unit.IsDestroyed)
            {
                _isPlayerUnit = true;
                _badgeText = "No Unit Selected";
                _cell1Lbl = "Status"; _cell1Val = "Select a friendly ship or EW aircraft"; _cell1Col = ColTextMuted;
                _cell2Lbl = "Coverage"; _cell2Val = "—"; _cell2Col = ColTextMuted;
                _cell3Lbl = "3D Geometry"; _cell3Val = "—"; _cell3Col = ColTextMuted;
                _tex.SetPixels32(_pixels);
                _tex.Apply(false);
                return;
            }

            _isPlayerUnit = unit.IsPlayerObject;
            bool hasOffJam = EwMultiPodAndSurgeManager.IsUnitActivelyOffensivelyJamming(unit);
            bool hasOffHardware = HasOffensiveEcmHardware(unit);
            _isAircraftMode = (unit is Aircraft || unit is Helicopter) && (hasOffJam || hasOffHardware);

            if (_isAircraftMode)
            {
                BuildAircraftPlot(unit);
            }
            else
            {
                BuildShipRadarPlot(unit);
            }

            ResolveLabelOverlapsAndDrawLeaders();
            _tex.SetPixels32(_pixels);
            _tex.Apply(false);
        }

        private void BuildAircraftPlot(ObjectBase unit)
        {
            float ownAltFt = Mathf.Max(0f, unit.getHeightInFeet());
            EwMultiPodAndSurgeManager.GetPodAndEscortSummary(unit, out UnitPodAndSurgeState st);

            _pointCount = 0;
            float maxTargetNm = 20f;
            float maxAlt = Math.Max(40000f, ownAltFt + 5000f);

            if (st != null && st.PrimaryJammer != null)
            {
                Vector3 ownPos = unit.transform.position;
                GeoPosition ownGeo = unit.Position.Value;
                AddBeamTargetPoint(st.PrimaryJammer, ownPos, ownGeo, "B1", 0, ref maxTargetNm, ref maxAlt);

                if (st.SecondaryJammer != null && !st.SecondaryJammer.IsDestroyed)
                {
                    AddBeamTargetPoint(st.SecondaryJammer, ownPos, ownGeo, "Pod", 1, ref maxTargetNm, ref maxAlt);
                }
                else if (st.ActiveVirtualBeamCount >= 2 && st.VirtualBeam2Target != null && !st.VirtualBeam2Target.IsDestroyed)
                {
                    AddObjectTargetPoint(unit, st.VirtualBeam2Target, ownPos, ownGeo, "B2", 1, ref maxTargetNm, ref maxAlt);
                }

                if (st.ActiveVirtualBeamCount >= 3 && st.VirtualBeam3Target != null && !st.VirtualBeam3Target.IsDestroyed)
                {
                    AddObjectTargetPoint(unit, st.VirtualBeam3Target, ownPos, ownGeo, "B3", 2, ref maxTargetNm, ref maxAlt);
                }
            }

            if (_autoRangeScale)
            {
                _axisMaxNm = ChooseNiceRangeNm(Mathf.Max(maxTargetNm * 1.15f, (st != null ? st.EffectiveCoverRangeNm * 2.2f : 25f)));
                _manualRangeNm = _axisMaxNm;
            }
            else
            {
                _axisMaxNm = Mathf.Clamp(_manualRangeNm, 25f, 300f);
            }
            _axisMaxFt = maxAlt > 40000f ? 50000f : 40000f;

            bool isNgj = st != null && st.PrimaryArchitecture == EcmArchitecture.MultiBeamAESA;
            float coneCutoffDeg = isNgj ? 60f : 40f;
            float altNm = ownAltFt / 6076.12f;
            float deadZoneNm = altNm > 0.05f ? altNm / Mathf.Tan(coneCutoffDeg * Mathf.Deg2Rad) : 0f;

            // Place own aircraft cleanly on the RIGHT side (inset enough to show Escort Bubble)
            float ownOffsetNm = Math.Max(2f, _axisMaxNm * 0.12f);
            int ax = XFromDistNm(ownOffsetNm);
            int ay = YFromAltFt(ownAltFt);

            // 0) Exact 4/3-Earth Radar Horizon shadow & curve
            DrawEarthHorizon(ownAltFt * 0.3048f, ownOffsetNm);

            // 1) Escort Screen Bubble (zero other friendly units)
            float coverNm = st != null ? st.EffectiveCoverRangeNm : 0f;
            if (coverNm > 0.2f)
            {
                int rx = Mathf.Max(8, (int)((coverNm / _axisMaxNm) * PlotSpanX));
                int ry = Mathf.Max(8, (int)((coverNm * 6076.12f / _axisMaxFt) * (PlotTop - PlotBottom) * 0.35f));
                FillEllipse(ax, ay, rx, ry, new Color32(56, 189, 248, 28));
                DrawEllipseOutline(ax, ay, rx, ry, ColCyan, dashed: true);
            }

            // 2) Overhead Cone of Silence down to sea level
            if (deadZoneNm > 0.2f && ay > PlotBottom + 4)
            {
                int dzL = XFromDistNm(ownOffsetNm + deadZoneNm);
                int dzR = XFromDistNm(Mathf.Max(0f, ownOffsetNm - deadZoneNm));
                FillTriangle(ax, ay, dzL, PlotBottom, dzR, PlotBottom, new Color32(34, 197, 94, 42));
                DrawLineRaw(_pixels, ax, ay, dzL, PlotBottom, ColGreen, 1);
                DrawLineRaw(_pixels, ax, ay, dzR, PlotBottom, ColGreen, 1);
            }

            // 3) Up to 3 Active Beams projecting LEFT toward Enemy targets
            float maxVisNm = Math.Max(0.5f, _axisMaxNm - ownOffsetNm);
            for (int i = 0; i < _pointCount; i++)
            {
                EnemyPoint ep = _points[i];
                bool clippedLeft = ep.RangeNm > maxVisNm;
                int tx = clippedLeft ? PlotLeft : XFromDistNm(ownOffsetNm + ep.RangeNm);
                float drawAltFt = clippedLeft
                    ? ownAltFt + (ep.AltFeet - ownAltFt) * (maxVisNm / Math.Max(0.5f, ep.RangeNm))
                    : ep.AltFeet;
                int ty = YFromAltFt(drawAltFt);

                Color32 bCol = ep.StyleKind == 0 ? ColPurple : (ep.StyleKind == 1 ? ColMagenta : ColCyan);
                Color32 bFill = ep.StyleKind == 0 ? new Color32(168, 85, 247, 52) : (ep.StyleKind == 1 ? new Color32(217, 70, 239, 34) : new Color32(56, 189, 248, 30));

                if (ep.StyleKind == 0)
                {
                    int spread = Mathf.Max(8, (ty <= PlotBottom + 6 ? 12 : 10));
                    FillTriangle(ax, ay, tx, Math.Max(PlotBottom, ty - spread), tx, Math.Min(PlotTop, ty + spread), bFill);
                }
                DrawLineRaw(_pixels, ax, ay, tx, ty, bCol, ep.StyleKind);
                FillCircle(clippedLeft ? PlotLeft + 3 : tx, ty, 4, ColRed);
                string lbl = clippedLeft ? ("<- " + ep.Text) : ep.Text;
                AddLabel(clippedLeft ? PlotLeft + 4f : tx, ty + 14f, ty, lbl, ColRed, alignRight: false);
            }

            FillCircle(ax, ay, 5, ColCyan);
            AddLabel(ax - 10f, ay + 12f, ay, $"{unit.DisplayNameShort} ({ownAltFt / 1000f:0.#}k ft)", ColTextLight, alignRight: true, isOwnUnit: true);

            // Badge & 3-cell summary
            string archLabel = isNgj ? "MultiBeam AESA" : (st != null ? st.PrimaryArchitecture.ToString() : "Standby");
            _badgeText = $"{unit.DisplayNameShort} · {archLabel} ({ownAltFt:0} ft)";

            if (_pointCount > 0)
            {
                EnemyPoint p0 = _points[0];
                float depDeg = Mathf.Atan2(Mathf.Max(0f, altNm - p0.AltFeet / 6076.12f), Mathf.Max(0.2f, p0.RangeNm)) * RadToDeg;
                float elev3D = AirborneAnd3DEwMath.ComputeJammer3DElevationFactor(p0.RangeNm, -(altNm - p0.AltFeet / 6076.12f), 0f, true, st != null ? st.PrimaryArchitecture : EcmArchitecture.Spot);
                float rollDb = elev3D < 0.99f ? 10f * Mathf.Log10(Mathf.Max(0.01f, elev3D)) : 0f;
                _cell1Lbl = $"Primary Look-Down ({p0.BearingDeg:000}°)";
                _cell1Val = rollDb < -0.2f
                    ? $"-{depDeg:0}° ({rollDb:0.0} dB Belly Roll-Off)"
                    : $"-{depDeg:0}° (Optimal 100% ERP)";
                _cell1Col = rollDb < -6f ? ColRed : (rollDb < -0.2f ? ColAmber : ColGreen);
            }
            else
            {
                _cell1Lbl = "Primary Jamming";
                _cell1Val = "Standby (Issue Jam Order)";
                _cell1Col = ColTextMuted;
            }

            _cell2Lbl = "Escort Screen Bubble";
            _cell2Val = coverNm > 0.1f ? $"{coverNm:0.0} nm Sphere (Self + Escorts)" : "Inactive (Standby)";
            _cell2Col = coverNm > 0.1f ? ColCyan : ColTextMuted;

            _cell3Lbl = $"Belly Cone of Silence (-{coneCutoffDeg:0}°)";
            _cell3Val = deadZoneNm > 0.1f ? $"{deadZoneNm:0.0} nm Ground Radius (0% EMI)" : "Low Altitude (<1k ft)";
            _cell3Col = ColGreen;
        }

        private void BuildShipRadarPlot(ObjectBase unit)
        {
            SensorSystemRadar primary = FindPrimarySearchRadar(unit, out RadarEwProfile prof);
            EwUnitStateManager.CollectIncomingJammersAndAltSlices(
                unit, primary, in prof, _jamSnaps, out int jCount, out float baseRangeNm,
                out float highLoss, out float midLoss, out float seaLoss, _elevRangeNm, ElevStepDeg);

            float ownRadarAltM = 22f;
            if (unit is Aircraft acUnit)
            {
                ownRadarAltM = Math.Max(10f, acUnit.getHeightInFeet() * 0.3048f);
            }
            else if (primary != null)
            {
                ownRadarAltM = Mathf.Clamp(primary.SensorPosition.y * (float)EwPhysicsMath.UnityToMeters, 18f, 90f);
            }
            float ownAltFt = ownRadarAltM * 3.28084f;

            _pointCount = jCount;
            float farthestJammerNm = 0f;
            float maxAlt = Math.Max(40000f, ownAltFt + 5000f);
            for (int i = 0; i < jCount; i++)
            {
                if (_jamSnaps[i].RangeNm > farthestJammerNm) farthestJammerNm = _jamSnaps[i].RangeNm;
                if (_jamSnaps[i].AltFeet + 5000f > maxAlt) maxAlt = _jamSnaps[i].AltFeet + 5000f;
            }

            float autoRawNm = baseRangeNm > 1f
                ? Mathf.Max(baseRangeNm * 1.06f, farthestJammerNm * 1.15f)
                : Mathf.Max(45f, farthestJammerNm * 1.15f);

            if (_autoRangeScale)
            {
                _axisMaxNm = ChooseNiceRangeNm(autoRawNm);
                _manualRangeNm = _axisMaxNm;
            }
            else
            {
                _axisMaxNm = Mathf.Clamp(_manualRangeNm, 25f, 300f);
            }
            _axisMaxFt = maxAlt > 40000f ? 50000f : 40000f;

            int fx = XFromDistNm(0f);
            int fy = YFromAltFt(ownAltFt);

            // 1) True continuous vertical Radar Coverage Volume + carved Jammed Notch
            if (primary != null && baseRangeNm > 1f)
            {
                float maxElevDeg = prof.Is3DPencilBeam ? 64f : Mathf.Clamp(prof.VerticalBeamWidthDeg, 15f, 64f);
                float tanMaxElev = Mathf.Tan(maxElevDeg * Mathf.Deg2Rad);

                for (int px = PlotLeft; px <= fx; px++)
                {
                    float dNm = DistNmFromX(px);
                    if (dNm > baseRangeNm)
                        continue;

                    int horizY = YFromAltFtUnclamped(ComputeHorizonFloorFeet(dNm, ownRadarAltM));
                    int yStart = Math.Max(PlotBottom + 1, horizY);
                    if (yStart > PlotTop)
                        continue;

                    float maxAltSlantFt = ownAltFt + Mathf.Sqrt(Math.Max(0f, baseRangeNm * baseRangeNm - dNm * dNm)) * 6076.12f;
                    float maxAltElevFt = ownAltFt + dNm * 6076.12f * tanMaxElev;
                    int yEnd = Math.Min(PlotTop, YFromAltFtUnclamped(Math.Min(maxAltSlantFt, maxAltElevFt)));

                    for (int py = yStart; py <= yEnd; py++)
                    {
                        float altFt = AltFtFromY(py);
                        float deltaAltNm = Math.Max(0f, (altFt - ownAltFt) / 6076.12f);
                        float slantNm = Mathf.Sqrt(dNm * dNm + deltaAltNm * deltaAltNm);
                        if (slantNm > baseRangeNm)
                            continue;

                        float elevDeg = Mathf.Atan2(deltaAltNm, Math.Max(0.05f, dNm)) * RadToDeg;
                        if (elevDeg > maxElevDeg)
                            continue;

                        float effNm = SampleElevRangeNm(elevDeg, maxElevDeg);
                        BlendPixel(_pixels, px, py, slantNm <= effNm ? ColRadarFill : ColNotchFill);
                    }
                }

                // Upper elevation boundary ray
                float topEffNm = SampleElevRangeNm(maxElevDeg, maxElevDeg);
                float topRad = maxElevDeg * Mathf.Deg2Rad;
                float topDistNm = topEffNm * Mathf.Cos(topRad);
                float topAltFt = ownAltFt + topEffNm * Mathf.Sin(topRad) * 6076.12f;
                int topX = Math.Max(PlotLeft, XFromDistNm(Math.Min(_axisMaxNm, topDistNm)));
                int topY = Math.Min(PlotTop, YFromAltFtUnclamped(topAltFt));
                DrawLineRaw(_pixels, fx, fy, topX, topY, ColRadarEdge, 0);

                // Envelope contour along effRangeNm(elev) + unjammed reference arc when notched
                int prevBx = -1;
                int prevBy = -1;
                int prevCx = -1;
                int prevCy = -1;
                int maxIdx = Math.Min(ElevSampleCount - 1, (int)(maxElevDeg / ElevStepDeg));
                for (int e = 0; e <= maxIdx; e++)
                {
                    float deg = e * ElevStepDeg;
                    float rad = deg * Mathf.Deg2Rad;
                    float cosR = Mathf.Cos(rad);
                    float sinR = Mathf.Sin(rad);
                    float effNm = _elevRangeNm[e];

                    float bDist = effNm * cosR;
                    float bAltFt = ownAltFt + effNm * sinR * 6076.12f;
                    float hFloorFt = ComputeHorizonFloorFeet(bDist, ownRadarAltM);

                    if (bDist <= _axisMaxNm && bAltFt >= hFloorFt - 50f && bAltFt <= _axisMaxFt + 200f)
                    {
                        int bx = Mathf.Clamp(XFromDistNm(bDist), PlotLeft, fx);
                        int by = Mathf.Clamp(YFromAltFtUnclamped(bAltFt), PlotBottom + 1, PlotTop);
                        bool jammedHere = jCount > 0 && effNm < baseRangeNm * 0.92f;
                        if (prevBx >= 0)
                        {
                            DrawLineRaw(_pixels, prevBx, prevBy, bx, by, jammedHere ? ColNotchEdge : ColRadarEdge, 0);
                        }
                        prevBx = bx;
                        prevBy = by;

                        if (jammedHere)
                        {
                            float cDist = baseRangeNm * cosR;
                            float cAltFt = ownAltFt + baseRangeNm * sinR * 6076.12f;
                            if (cDist <= _axisMaxNm && cAltFt >= ComputeHorizonFloorFeet(cDist, ownRadarAltM) && cAltFt <= _axisMaxFt)
                            {
                                int cx = Mathf.Clamp(XFromDistNm(cDist), PlotLeft, fx);
                                int cy = Mathf.Clamp(YFromAltFtUnclamped(cAltFt), PlotBottom + 1, PlotTop);
                                if (prevCx >= 0)
                                    DrawLineRaw(_pixels, prevCx, prevCy, cx, cy, ColRadarClearArc, 1);
                                prevCx = cx;
                                prevCy = cy;
                            }
                            else
                            {
                                prevCx = -1;
                            }
                        }
                        else
                        {
                            prevCx = -1;
                        }
                    }
                    else
                    {
                        prevBx = -1;
                        prevCx = -1;
                    }
                }
            }

            // 2) Exact 4/3-Earth Radar Horizon shadow & dashed curve
            DrawEarthHorizon(ownRadarAltM, 0f);

            // 3) Draw up to 3 Hostile Jammers on LEFT projecting RIGHT
            for (int i = 0; i < jCount; i++)
            {
                EwUnitStateManager.IncomingJammerSnapshot js = _jamSnaps[i];
                bool clippedLeft = js.RangeNm > _axisMaxNm;
                int jx = clippedLeft ? PlotLeft : XFromDistNm(js.RangeNm);
                float drawAltFt = clippedLeft
                    ? ownAltFt + _axisMaxNm * 6076.12f * Mathf.Tan(Mathf.Clamp(js.ElevDeg, 0f, 80f) * Mathf.Deg2Rad)
                    : js.AltFeet;
                int jy = YFromAltFt(drawAltFt);

                if (i == 0)
                {
                    FillTriangle(jx, jy, fx, Math.Max(PlotBottom, fy - 24), fx, Math.Min(PlotTop, fy + 28), new Color32(239, 68, 68, 38));
                    DrawLineRaw(_pixels, jx, jy, fx, fy, ColRed, 0);
                }
                else
                {
                    DrawLineRaw(_pixels, jx, jy, fx, fy, ColRed, i == 1 ? 1 : 2);
                }
                FillCircle(clippedLeft ? PlotLeft + 3 : jx, jy, 4, ColRed);
                int trueJamBrg = (int)Math.Round(EwUnitStateManager.UnityYawToDisplayTrueBearing(js.BearingDeg, unit.Position.Value)) % 360;
                string lbl = $"#{i + 1}: {js.SourceName} ({trueJamBrg:000}° · {js.RangeNm:0} nm)";
                if (clippedLeft) lbl = "<- " + lbl;
                AddLabel(clippedLeft ? PlotLeft + 4f : jx, jy + 14f, jy, lbl, ColRed, alignRight: false);
            }

            FillCircle(fx, fy, 5, ColCyan);
            AddLabel(fx - 10f, fy + 14f, fy, unit.DisplayNameShort ?? "Unit", ColTextLight, alignRight: true, isOwnUnit: true);

            string radName = primary?.DisplayName.Value ?? "Radar";
            string geomStr = prof.Is3DPencilBeam ? $"3D Pencil {prof.VerticalBeamWidthDeg:0.#}°" : $"2D Fan {prof.VerticalBeamWidthDeg:0}°";
            _badgeText = $"{unit.DisplayNameShort} · {radName} ({geomStr})";

            if (jCount > 0 && baseRangeNm > 1f)
            {
                float hNm = Math.Max(2f, baseRangeNm * (1f - highLoss / 100f));
                float mNm = Math.Max(2f, baseRangeNm * (1f - midLoss / 100f));
                float sNm = Math.Max(2f, baseRangeNm * (1f - seaLoss / 100f));

                _cell1Lbl = "High Air (30k ft)";
                _cell1Val = $"{hNm:0} nm (-{highLoss:0}% Jammed)";
                _cell1Col = highLoss >= 45f ? ColRed : (highLoss >= 15f ? ColAmber : ColGreen);

                _cell2Lbl = "Mid Air (10k ft)";
                _cell2Val = $"{mNm:0} nm (-{midLoss:0}%)";
                _cell2Col = midLoss >= 45f ? ColRed : (midLoss >= 15f ? ColAmber : ColGreen);

                _cell3Lbl = "Sea Level Look-Under";
                _cell3Val = seaLoss < 15f
                    ? $"{sNm:0} nm (-{seaLoss:0}% · Clear)"
                    : $"{sNm:0} nm (-{seaLoss:0}% · {(prof.Is3DPencilBeam ? "Degraded" : "2D Blinded")})";
                _cell3Col = seaLoss < 15f ? ColGreen : (seaLoss < 45f ? ColAmber : ColRed);
            }
            else
            {
                _cell1Lbl = "Spectrum Status";
                _cell1Val = primary != null ? "No Jamming/Interference" : "Radars OFF / EMCON";
                _cell1Col = primary != null ? ColGreen : ColAmber;

                _cell2Lbl = "Beam Geometry";
                _cell2Val = geomStr;
                _cell2Col = ColCyan;

                _cell3Lbl = "Radar Max / Sea Horizon";
                _cell3Val = baseRangeNm > 1f
                    ? $"{baseRangeNm:0} nm · Sea Hzn {ComputeSeaHorizonNm(ownRadarAltM):0.0} nm"
                    : "—";
                _cell3Col = ColGreen;
            }
        }

        private void AddBeamTargetPoint(SensorSystemECM ecm, Vector3 ownPos, GeoPosition ownGeo, string prefix, int styleKind, ref float maxNm, ref float maxAlt)
        {
            if (ecm == null)
                return;

            Vector3 tgtPos;
            string tgtName;
            if (ecm._associatedTarget != null && !ecm._associatedTarget.IsDestroyed)
            {
                if (!EwShotCallerManager.TryTrackPosition(ecm._baseObject, ecm._associatedTarget, out tgtPos)) return;
                tgtName = EwShotCallerManager.ContactLabel(ecm._baseObject, ecm._associatedTarget);
            }
            else if (ecm._geoPositionTargeted)
            {
                tgtPos = ecm._associatedTargetPosition.ToUnity();
                tgtName = "Corridor";
            }
            else
            {
                return;
            }

            AddWorldPoint(ownPos, ownGeo, tgtPos, tgtName, prefix, styleKind, ref maxNm, ref maxAlt);
        }

        private void AddObjectTargetPoint(ObjectBase observer, ObjectBase tgt, Vector3 ownPos, GeoPosition ownGeo, string prefix, int styleKind, ref float maxNm, ref float maxAlt)
        {
            if (tgt == null || tgt.IsDestroyed)
                return;
            if (!EwShotCallerManager.TryTrackPosition(observer, tgt, out var position)) return;
            AddWorldPoint(ownPos, ownGeo, position, EwShotCallerManager.ContactLabel(observer, tgt), prefix, styleKind, ref maxNm, ref maxAlt);
        }

        private void AddWorldPoint(Vector3 ownPos, GeoPosition ownGeo, Vector3 tgtPos, string name, string prefix, int styleKind, ref float maxNm, ref float maxAlt)
        {
            if (_pointCount >= _points.Length)
                return;

            Vector3 delta = tgtPos - ownPos;
            float horiz = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
            float rangeNm = horiz * (float)EwPhysicsMath.UnityToMeters / 1852f;
            float altFt = Mathf.Max(0f, tgtPos.y * (float)EwPhysicsMath.UnityToMeters / 0.3048f);
            float unityBrg = Mathf.Atan2(delta.x, delta.z) * RadToDeg;
            float trueBrg = EwUnitStateManager.UnityYawToDisplayTrueBearing(unityBrg, ownGeo);
            int displayBrg = (int)Math.Round(trueBrg) % 360;

            if (rangeNm > maxNm) maxNm = rangeNm;
            if (altFt + 5000f > maxAlt) maxAlt = altFt + 5000f;

            _points[_pointCount++] = new EnemyPoint
            {
                Active = true,
                RangeNm = rangeNm,
                AltFeet = altFt,
                BearingDeg = displayBrg,
                StyleKind = styleKind,
                Text = $"{prefix}: {name} ({displayBrg:000}° · {rangeNm:0} nm)"
            };
        }

        private void AddLabel(float markerTexX, float texY, float markerTexY, string text, Color32 col, bool alignRight, bool isOwnUnit = false)
        {
            if (_labelCount >= _labels.Length)
                return;

            float texX = markerTexX;
            if (!isOwnUnit)
            {
                if (!alignRight && markerTexX > PlotRight - 195f)
                {
                    alignRight = true;
                    texX = markerTexX - 8f;
                }
                else if (!alignRight)
                {
                    texX = markerTexX + 6f;
                }
            }

            _labels[_labelCount++] = new LabelPlacement
            {
                Active = true,
                TexX = Mathf.Clamp(texX, PlotLeft + 4f, PlotRight - 4f),
                TexY = Mathf.Clamp(texY, PlotBottom + 14f, PlotTop - 2f),
                MarkerTexY = markerTexY,
                Text = text,
                TextColor = col,
                AlignRight = alignRight,
                IsOwnUnit = isOwnUnit
            };
        }

        private void ResolveLabelOverlapsAndDrawLeaders()
        {
            for (int i = 0; i < _labelCount; i++)
            {
                if (_labels[i].IsOwnUnit)
                    continue;

                for (int j = 0; j < i; j++)
                {
                    if (_labels[j].IsOwnUnit)
                        continue;

                    if (Mathf.Abs(_labels[i].TexX - _labels[j].TexX) < 150f &&
                        Mathf.Abs(_labels[i].TexY - _labels[j].TexY) < 17f)
                    {
                        float bumped = _labels[j].TexY + 17f;
                        if (bumped > PlotTop - 2f)
                            bumped = Math.Max(PlotBottom + 14f, _labels[j].TexY - 17f);
                        _labels[i].TexY = bumped;
                    }
                }

                float dy = Mathf.Abs(_labels[i].TexY - 8f - _labels[i].MarkerTexY);
                if (dy > 12f)
                {
                    int lx = (int)(_labels[i].AlignRight ? _labels[i].TexX + 2f : _labels[i].TexX - 2f);
                    DrawLineRaw(_pixels, lx, (int)_labels[i].MarkerTexY, lx, (int)_labels[i].TexY - 10, ColLeader, 0);
                }
            }
        }

        private int XFromDistNm(float nm)
        {
            float t = Mathf.Clamp01(nm / Math.Max(1f, _axisMaxNm));
            return XZero - (int)(PlotSpanX * t);
        }

        private float DistNmFromX(int px)
        {
            return Math.Max(0f, (XZero - px) * (_axisMaxNm / Math.Max(1f, (float)PlotSpanX)));
        }

        private int YFromAltFt(float ft)
        {
            float t = Mathf.Clamp01(ft / Math.Max(1000f, _axisMaxFt));
            return PlotBottom + (int)((PlotTop - PlotBottom) * t);
        }

        private int YFromAltFtUnclamped(float ft)
        {
            return PlotBottom + (int)((PlotTop - PlotBottom) * (ft / Math.Max(1000f, _axisMaxFt)));
        }

        private float AltFtFromY(int py)
        {
            return Math.Max(0f, (py - PlotBottom) * (_axisMaxFt / Math.Max(1f, (float)(PlotTop - PlotBottom))));
        }

        private float SampleElevRangeNm(float elevDeg, float maxElevDeg)
        {
            if (elevDeg < 0f || elevDeg > maxElevDeg)
                return 0f;
            float fIdx = elevDeg / ElevStepDeg;
            int i0 = Mathf.Clamp((int)fIdx, 0, ElevSampleCount - 1);
            int i1 = Math.Min(ElevSampleCount - 1, i0 + 1);
            float frac = fIdx - i0;
            return Mathf.Lerp(_elevRangeNm[i0], _elevRangeNm[i1], frac);
        }

        // Exact 4/3-Earth radar horizon formula matching RadarCalculator.getRadarHorizon
        private static float ComputeHorizonFloorFeet(float distNm, float ownAltMeters)
        {
            float distKm = Math.Max(0f, distNm) * 1.852f;
            float ownKm = Math.Max(0f, ownAltMeters) * 0.001f;
            float ownHorizKm = Mathf.Sqrt(16989.357f * ownKm);
            if (distKm <= ownHorizKm)
                return 0f;
            float remKm = distKm - ownHorizKm;
            return ((remKm * remKm) / 16989.357f) * 3280.84f;
        }

        private static float ComputeSeaHorizonNm(float ownAltMeters)
        {
            return Mathf.Sqrt(16989.357f * Math.Max(0f, ownAltMeters) * 0.001f) / 1.852f;
        }

        private void DrawEarthHorizon(float ownAltMeters, float originOffsetNm)
        {
            int xOrig = XFromDistNm(originOffsetNm);
            bool pickedLabel = false;
            for (int px = PlotLeft; px <= xOrig; px++)
            {
                float dNm = Math.Max(0f, DistNmFromX(px) - originOffsetNm);
                float hFt = ComputeHorizonFloorFeet(dNm, ownAltMeters);
                int hY = YFromAltFtUnclamped(hFt);
                if (hY <= PlotBottom)
                    continue;

                int yMax = Math.Min(PlotTop, hY);
                for (int py = PlotBottom + 1; py <= yMax; py++)
                    BlendPixel(_pixels, px, py, ColHorizonFill);

                if (hY <= PlotTop && ((px & 7) < 5))
                {
                    BlendPixel(_pixels, px, hY, ColHorizonLine);
                    if (hY + 1 <= PlotTop)
                        BlendPixel(_pixels, px, hY + 1, ColHorizonLine);
                }

                if (!pickedLabel && hY >= PlotBottom + 18 && hY <= PlotTop - 16 && px >= PlotLeft + 10 && px <= xOrig - 130)
                {
                    _hasHorizonLabel = true;
                    _horizonLabelTexX = px;
                    _horizonLabelTexY = hY + 14f;
                    pickedLabel = true;
                }
            }

            if (!pickedLabel)
            {
                float edgeAlt = ComputeHorizonFloorFeet(Math.Max(0f, _axisMaxNm - originOffsetNm), ownAltMeters);
                int edgeY = YFromAltFtUnclamped(edgeAlt);
                if (edgeY >= PlotBottom + 16 && edgeY <= PlotTop - 14)
                {
                    _hasHorizonLabel = true;
                    _horizonLabelTexX = PlotLeft + 8f;
                    _horizonLabelTexY = edgeY + 14f;
                }
            }
        }

        private static float ChooseNiceRangeNm(float rawNm)
        {
            if (rawNm <= 24f) return 24f;
            if (rawNm <= 40f) return 40f;
            if (rawNm <= 60f) return 60f;
            if (rawNm <= 80f) return 80f;
            if (rawNm <= 100f) return 100f;
            if (rawNm <= 120f) return 120f;
            if (rawNm <= 140f) return 140f;
            if (rawNm <= 180f) return 180f;
            if (rawNm <= 220f) return 220f;
            if (rawNm <= 260f) return 260f;
            return 300f;
        }

        private static bool HasOffensiveEcmHardware(ObjectBase unit)
        {
            var ecms = unit?._obp?._ecmSystems;
            if (ecms == null) return false;
            for (int i = 0; i < ecms.Count; i++)
            {
                ECMParameters ep = ecms[i]?._ecm?._ep;
                if (ep != null && (ep._type == ECMParameters.ECMType.Offensive || ep._type == ECMParameters.ECMType.Universal))
                    return true;
            }
            return false;
        }

        private static SensorSystemRadar FindPrimarySearchRadar(ObjectBase unit, out RadarEwProfile profile)
        {
            profile = RadarEwProfile.FromTier(RadarEccmTier.Monopulse, 0f);
            var list = unit?._obp?._searchRadarSystems;
            if (list == null)
                return null;

            SensorSystemRadar best = null;
            float bestRng = -1f;
            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (r == null || !EwUnitStateManager.IsSensorEffectivelyOn(r) || EwUnitStateManager.IsPointDefenseRadar(unit, r) || r._radar?._rp == null)
                    continue;
                if (r._radar._rp._maxRange > bestRng)
                {
                    bestRng = r._radar._rp._maxRange;
                    best = r;
                    CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, false);
                    if (meta != null) profile = meta.Profile;
                }
            }
            return best;
        }

        private static ObjectBase GetSelectedUnit()
        {
            var sel = Globals._mainGameViewModel?.SelectedObject?.Value;
            var unit = (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
            return unit != null && unit.IsPlayerObject ? unit : null;
        }

        // =========================================================================
        // Zero-GC Software Rasterizer Primitives on _pixels
        // =========================================================================
        private static void FillRectRaw(Color32[] buf, int x, int y, int w, int h, Color32 c)
        {
            int x0 = Math.Max(0, x);
            int y0 = Math.Max(0, y);
            int x1 = Math.Min(CanvasW, x + w);
            int y1 = Math.Min(CanvasH, y + h);
            for (int py = y0; py < y1; py++)
            {
                int row = py * CanvasW;
                for (int px = x0; px < x1; px++)
                    buf[row + px] = c;
            }
        }

        private static void BlendPixel(Color32[] buf, int x, int y, Color32 src)
        {
            if (x < 0 || x >= CanvasW || y < 0 || y >= CanvasH)
                return;
            int idx = y * CanvasW + x;
            int a = src.a;
            if (a >= 254)
            {
                buf[idx] = src;
                return;
            }
            Color32 dst = buf[idx];
            int inv = 255 - a;
            buf[idx] = new Color32(
                (byte)((src.r * a + dst.r * inv) / 255),
                (byte)((src.g * a + dst.g * inv) / 255),
                (byte)((src.b * a + dst.b * inv) / 255),
                255);
        }

        private static void DrawLineRaw(Color32[] buf, int x0, int y0, int x1, int y1, Color32 c, int style)
        {
            int dx = Math.Abs(x1 - x0);
            int dy = Math.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            int step = 0;
            while (true)
            {
                bool draw = style == 0 || (style == 1 ? ((step % 10) < 6) : ((step % 6) < 2));
                if (draw)
                    BlendPixel(buf, x0, y0, c);
                if (x0 == x1 && y0 == y1)
                    break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
                step++;
            }
        }

        private void FillTriangle(int x0, int y0, int x1, int y1, int x2, int y2, Color32 c)
        {
            int minX = Math.Max(PlotLeft, Math.Min(x0, Math.Min(x1, x2)));
            int maxX = Math.Min(PlotRight, Math.Max(x0, Math.Max(x1, x2)));
            int minY = Math.Max(PlotBottom, Math.Min(y0, Math.Min(y1, y2)));
            int maxY = Math.Min(PlotTop, Math.Max(y0, Math.Max(y1, y2)));

            long area = (long)(x1 - x0) * (y2 - y0) - (long)(y1 - y0) * (x2 - x0);
            if (area == 0) return;

            for (int py = minY; py <= maxY; py++)
            {
                for (int px = minX; px <= maxX; px++)
                {
                    long w0 = (long)(x1 - x0) * (py - y0) - (long)(y1 - y0) * (px - x0);
                    long w1 = (long)(x2 - x1) * (py - y1) - (long)(y2 - y1) * (px - x1);
                    long w2 = (long)(x0 - x2) * (py - y2) - (long)(y0 - y2) * (px - x2);
                    if ((area > 0 && w0 >= 0 && w1 >= 0 && w2 >= 0) ||
                        (area < 0 && w0 <= 0 && w1 <= 0 && w2 <= 0))
                    {
                        BlendPixel(_pixels, px, py, c);
                    }
                }
            }
        }

        private void FillCircle(int cx, int cy, int r, Color32 c)
        {
            int r2 = r * r;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy <= r2)
                        BlendPixel(_pixels, cx + dx, cy + dy, c);
                }
            }
        }

        private void FillEllipse(int cx, int cy, int rx, int ry, Color32 c)
        {
            int x0 = Math.Max(PlotLeft, cx - rx);
            int x1 = Math.Min(PlotRight, cx + rx);
            int y0 = Math.Max(PlotBottom, cy - ry);
            int y1 = Math.Min(PlotTop, cy + ry);
            float invRx2 = 1f / Math.Max(1, rx * rx);
            float invRy2 = 1f / Math.Max(1, ry * ry);
            for (int py = y0; py <= y1; py++)
            {
                float dy = py - cy;
                float ny = dy * dy * invRy2;
                for (int px = x0; px <= x1; px++)
                {
                    float dx = px - cx;
                    if (dx * dx * invRx2 + ny <= 1.0f)
                        BlendPixel(_pixels, px, py, c);
                }
            }
        }

        private void DrawEllipseOutline(int cx, int cy, int rx, int ry, Color32 c, bool dashed)
        {
            const int Segs = 64;
            int prevX = cx + rx;
            int prevY = cy;
            for (int i = 1; i <= Segs; i++)
            {
                float a = (i / (float)Segs) * (Mathf.PI * 2f);
                int nx = cx + (int)(Mathf.Cos(a) * rx);
                int ny = cy + (int)(Mathf.Sin(a) * ry);
                if (!dashed || (i % 2 == 1))
                    DrawLineRaw(_pixels, Mathf.Clamp(prevX, PlotLeft, PlotRight), Mathf.Clamp(prevY, PlotBottom, PlotTop),
                        Mathf.Clamp(nx, PlotLeft, PlotRight), Mathf.Clamp(ny, PlotBottom, PlotTop), c, 0);
                prevX = nx;
                prevY = ny;
            }
        }
    }
}
