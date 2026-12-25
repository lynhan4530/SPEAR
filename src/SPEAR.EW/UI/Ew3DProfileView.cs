#nullable disable
using System;
using System.Collections.Generic;
using Noesis;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Native Noesis view for the 3D EW elevation profile drawer tab.
    /// Wraps <see cref="Ew3DProfileRenderer"/> with a TextureSource-backed raster image,
    /// crisp vector/text Canvas overlay labels, range zoom slider, and 3-cell telemetry strip.
    /// </summary>
    internal sealed class Ew3DProfileView : IEwDrawerPanelView
    {
        private const float RefreshIntervalSeconds = 0.25f;
        private const float MinManualRangeNm = 25f;
        private const float MaxManualRangeNm = 300f;
        private const float RangeSnapStepNm = 5f;

        private readonly Ew3DProfileRenderer _renderer = new Ew3DProfileRenderer();
        private readonly Dictionary<uint, SolidColorBrush> _brushCache = new Dictionary<uint, SolidColorBrush>(12);

        private readonly Grid _root;
        private readonly TextBlock _badgeText;
        private readonly Image _plotImage;
        private readonly Canvas _overlayCanvas;

        // Pre-allocated overlay label pools (zero per-refresh allocation)
        private readonly TextBlock _lblLeftSide;
        private readonly TextBlock _lblRightSide;
        private readonly TextBlock[] _altTicks = new TextBlock[5];
        private readonly TextBlock[] _rangeTicks = new TextBlock[5];
        private readonly TextBlock _lblHorizon;
        private readonly TextBlock[] _entityLabels = new TextBlock[Ew3DProfileRenderer.MaxLabels];

        // Range controls
        private readonly Button _autoBtn;
        private readonly TextBlock _autoBtnLabel;
        private readonly Slider _rangeSlider;
        private readonly Border _rangePill;
        private readonly TextBlock _rangePillText;

        // 3-cell telemetry strip
        private readonly TextBlock _cell1Title;
        private readonly TextBlock _cell1Value;
        private readonly TextBlock _cell2Title;
        private readonly TextBlock _cell2Value;
        private readonly TextBlock _cell3Title;
        private readonly TextBlock _cell3Value;

        private TextureSource _textureSource;
        private Texture2D _boundTexture;
        private bool _updatingSlider;
        private bool _forceRedraw = true;
        private double _lastRefreshUnscaled = -10.0;
        private int _lastUnitId = int.MinValue;
        private ObjectBase _lastUnit;
        private bool _disposed;

        internal Ew3DProfileView()
        {
            EwTheme.EnsureInitialized();

            var mainStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(10f, 8f, 10f, 8f)
            };

            // Compact subtitle/badge bar for selected platform & radar geometry
            _badgeText = new TextBlock
            {
                Text = "No Unit Selected",
                Foreground = EwTheme.TextMuted,
                FontSize = 10f,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            var badgeStrip = EwUiPrimitives.MakeLcdStrip(_badgeText);
            badgeStrip.Margin = new Thickness(0f, 0f, 0f, 6f);
            mainStack.Children.Add(badgeStrip);

            // 620x188 plot canvas (1:1 at default 648px width; scales down smoothly if resized narrower)
            var plotLayer = new Grid
            {
                Width = Ew3DProfileRenderer.CanvasW,
                Height = Ew3DProfileRenderer.CanvasH,
                ClipToBounds = true
            };

            _plotImage = new Image
            {
                Width = Ew3DProfileRenderer.CanvasW,
                Height = Ew3DProfileRenderer.CanvasH,
                Stretch = Stretch.Fill,
                IsHitTestVisible = false
            };
            plotLayer.Children.Add(_plotImage);

            _overlayCanvas = new Canvas
            {
                Width = Ew3DProfileRenderer.CanvasW,
                Height = Ew3DProfileRenderer.CanvasH,
                ClipToBounds = true,
                IsHitTestVisible = false
            };

            _lblLeftSide = CreateCanvasLabel(bold: true);
            _lblRightSide = CreateCanvasLabel(bold: true);
            _overlayCanvas.Children.Add(_lblLeftSide);
            _overlayCanvas.Children.Add(_lblRightSide);

            for (int g = 0; g < _altTicks.Length; g++)
            {
                TextBlock tb = CreateCanvasLabel(bold: false);
                tb.Foreground = GetBrush(Ew3DProfileRenderer.ColTextMuted);
                _altTicks[g] = tb;
                _overlayCanvas.Children.Add(tb);
            }

            for (int r = 0; r < _rangeTicks.Length; r++)
            {
                TextBlock tb = CreateCanvasLabel(bold: false);
                tb.Foreground = GetBrush(Ew3DProfileRenderer.ColTextMuted);
                _rangeTicks[r] = tb;
                _overlayCanvas.Children.Add(tb);
            }

            _lblHorizon = CreateCanvasLabel(bold: false);
            _lblHorizon.Text = "Radar Horizon (4/3 Earth)";
            _lblHorizon.Foreground = GetBrush(Ew3DProfileRenderer.ColHorizonLine);
            _lblHorizon.Visibility = Visibility.Collapsed;
            _overlayCanvas.Children.Add(_lblHorizon);

            for (int i = 0; i < _entityLabels.Length; i++)
            {
                TextBlock tb = CreateCanvasLabel(bold: true);
                tb.Visibility = Visibility.Collapsed;
                _entityLabels[i] = tb;
                _overlayCanvas.Children.Add(tb);
            }

            plotLayer.Children.Add(_overlayCanvas);

            var plotViewbox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = plotLayer
            };

            var plotFrame = new Border
            {
                Background = GetBrush(Ew3DProfileRenderer.ColBg),
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Margin = new Thickness(0f, 0f, 0f, 7f),
                Child = plotViewbox
            };
            mainStack.Children.Add(plotFrame);

            // Range control bar: [AUTO] | RANGE | Slider (25-300 nm, 5 nm snap) | Range pill
            var controlsGrid = new Grid
            {
                Margin = new Thickness(0f, 0f, 0f, 8f)
            };
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            controlsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _autoBtn = EwUiPrimitives.MakeButton(
                "AUTO",
                null,
                OnAutoRangeClick,
                "Auto Range Scale",
                "Automatically fit the horizontal range axis to the selected radar coverage or active jamming geometry.",
                minWidth: 50f);
            _autoBtnLabel = ExtractLabel(_autoBtn);
            Grid.SetColumn(_autoBtn, 0);
            controlsGrid.Children.Add(_autoBtn);

            var rangeLabel = new TextBlock
            {
                Text = "RANGE",
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8f, 0f, 8f, 0f)
            };
            Grid.SetColumn(rangeLabel, 1);
            controlsGrid.Children.Add(rangeLabel);

            _rangeSlider = new Slider
            {
                Minimum = MinManualRangeNm,
                Maximum = MaxManualRangeNm,
                TickFrequency = RangeSnapStepNm,
                IsSnapToTickEnabled = true,
                SmallChange = RangeSnapStepNm,
                LargeChange = 25f,
                Value = _renderer.ManualRangeNm,
                VerticalAlignment = VerticalAlignment.Center,
                Focusable = false
            };
            _rangeSlider.ValueChanged += OnRangeSliderValueChanged;
            Grid.SetColumn(_rangeSlider, 2);
            controlsGrid.Children.Add(_rangeSlider);

            _rangePill = new Border
            {
                Background = EwTheme.RecessBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Padding = new Thickness(6f, 2f, 6f, 2f),
                MinWidth = 96f,
                Margin = new Thickness(8f, 0f, 0f, 0f),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = "AUTO · 40 nm",
                    Foreground = EwTheme.SandActive,
                    FontSize = 9.5f,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = Noesis.TextAlignment.Center
                }
            };
            _rangePillText = (TextBlock)_rangePill.Child;
            Grid.SetColumn(_rangePill, 3);
            controlsGrid.Children.Add(_rangePill);

            mainStack.Children.Add(controlsGrid);

            // 3-cell telemetry strip: STATUS, ENVELOPE, GEOMETRY
            var stripGrid = new Grid();
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6f, GridUnitType.Pixel) });
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            Border cell1 = MakeTelemetryCell("STATUS", out _cell1Title, out _cell1Value);
            Grid.SetColumn(cell1, 0);
            stripGrid.Children.Add(cell1);

            Border cell2 = MakeTelemetryCell("ENVELOPE", out _cell2Title, out _cell2Value);
            Grid.SetColumn(cell2, 2);
            stripGrid.Children.Add(cell2);

            Border cell3 = MakeTelemetryCell("GEOMETRY", out _cell3Title, out _cell3Value);
            Grid.SetColumn(cell3, 4);
            stripGrid.Children.Add(cell3);

            mainStack.Children.Add(stripGrid);

            _root = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top
            };
            _root.Children.Add(mainStack);

            EnsureTextureSource();
            SyncControlsAndOverlays();
        }

        public FrameworkElement Root => _root;
        public UIElement HeaderExtraTools => null;

        public void Refresh(ObjectBase unit, bool force)
        {
            if (_disposed || NoesisTeardown.InProgress || _root == null || _root.IsDisposed)
                return;

            EnsureTextureSource();

            bool friendlyActive = unit != null && !unit.IsDestroyed && unit.IsPlayerObject;
            ObjectBase effectiveUnit = friendlyActive ? unit : null;
            int nextId = friendlyActive ? unit.UniqueID : 0;
            double unscaledNow = Time.unscaledTimeAsDouble;

            bool needsRebuild = force
                || _forceRedraw
                || nextId != _lastUnitId
                || !ReferenceEquals(effectiveUnit, _lastUnit)
                || (unscaledNow - _lastRefreshUnscaled) >= RefreshIntervalSeconds
                || unscaledNow < _lastRefreshUnscaled;

            if (!needsRebuild)
                return;

            _forceRedraw = false;
            _lastUnit = effectiveUnit;
            _lastUnitId = nextId;
            _lastRefreshUnscaled = unscaledNow;

            _renderer.Rebuild(effectiveUnit);
            InvalidatePlotTexture();
            SyncControlsAndOverlays();
        }

        public void OnHiddenOrDetached()
        {
            _lastUnit = null;
            _lastUnitId = int.MinValue;
            _forceRedraw = true;
        }

        public void DisposeView()
        {
            if (_disposed)
                return;
            _disposed = true;

            _lastUnit = null;
            _lastUnitId = int.MinValue;

            if (!NoesisTeardown.InProgress)
            {
                if (IsAlive(_rangeSlider))
                    _rangeSlider.ValueChanged -= OnRangeSliderValueChanged;
                if (IsAlive(_plotImage))
                    _plotImage.Source = null;
            }

            DisposeTextureSource();
            _renderer.Dispose();
            _brushCache.Clear();
        }

        private void OnAutoRangeClick()
        {
            if (_disposed || NoesisTeardown.InProgress)
                return;

            _renderer.AutoRangeScale = true;
            _forceRedraw = true;
            Refresh(_lastUnit, force: true);
        }

        private void OnRangeSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<float> e)
        {
            if (_disposed || _updatingSlider || NoesisTeardown.InProgress)
                return;

            float snapped = Mathf.Clamp(
                Mathf.Round(e.NewValue / RangeSnapStepNm) * RangeSnapStepNm,
                MinManualRangeNm,
                MaxManualRangeNm);

            bool changed = _renderer.AutoRangeScale || Mathf.Abs(snapped - _renderer.ManualRangeNm) >= 1f;
            if (!changed)
                return;

            _renderer.AutoRangeScale = false;
            _renderer.ManualRangeNm = snapped;
            _forceRedraw = true;
            Refresh(_lastUnit, force: true);
        }

        private void EnsureTextureSource()
        {
            _renderer.EnsureCanvas();
            Texture2D tex = _renderer.Texture;
            if (tex == null)
                return;

            if (_textureSource == null || _textureSource.IsDisposed || !ReferenceEquals(_boundTexture, tex))
            {
                DisposeTextureSource();
                _textureSource = new TextureSource(tex);
                _boundTexture = tex;
                if (IsAlive(_plotImage))
                    _plotImage.Source = _textureSource;
            }
        }

        private void InvalidatePlotTexture()
        {
            if (_textureSource != null && !_textureSource.IsDisposed)
                _textureSource.Invalidate();
            if (IsAlive(_plotImage))
                _plotImage.InvalidateVisual();
        }

        private void DisposeTextureSource()
        {
            if (_textureSource != null)
            {
                if (!_textureSource.IsDisposed)
                {
                    try
                    {
                        _textureSource.Dispose();
                    }
                    catch
                    {
                        // Ignore during Unity/Noesis teardown.
                    }
                }
                _textureSource = null;
            }
            _boundTexture = null;
        }

        private void SyncControlsAndOverlays()
        {
            SetText(_badgeText, _renderer.BadgeText);

            // Side labels (Y-flip: Noesis Canvas.Top = CanvasH - 1 - texY)
            if (_renderer.IsPlayerUnit)
            {
                PlaceCanvasLabel(_lblLeftSide, Ew3DProfileRenderer.PlotLeft + 6f, Ew3DProfileRenderer.PlotTop - 2f, "HOSTILE", Ew3DProfileRenderer.ColRed, alignRight: false);
                PlaceCanvasLabel(_lblRightSide, Ew3DProfileRenderer.PlotRight - 4f, Ew3DProfileRenderer.PlotTop - 2f, "OWN", Ew3DProfileRenderer.ColCyan, alignRight: true);
            }
            else
            {
                PlaceCanvasLabel(_lblLeftSide, Ew3DProfileRenderer.PlotLeft + 6f, Ew3DProfileRenderer.PlotTop - 2f, "HOSTILE", Ew3DProfileRenderer.ColCyan, alignRight: false);
                PlaceCanvasLabel(_lblRightSide, Ew3DProfileRenderer.PlotRight - 4f, Ew3DProfileRenderer.PlotTop - 2f, "OWN", Ew3DProfileRenderer.ColRed, alignRight: true);
            }

            // Altitude ticks
            for (int g = 0; g <= 4; g++)
            {
                int texY = Ew3DProfileRenderer.PlotBottom + (int)((Ew3DProfileRenderer.PlotTop - Ew3DProfileRenderer.PlotBottom) * (g / 4f));
                string altLbl = g == 0 ? "Sea" : $"{(_renderer.AxisMaxFt * (g / 4f)) / 1000f:0}k";
                PlaceCanvasLabel(_altTicks[g], Ew3DProfileRenderer.PlotLeft - 6f, texY + 6f, altLbl, Ew3DProfileRenderer.ColTextMuted, alignRight: true, boxWidth: Ew3DProfileRenderer.PlotLeft - 6f);
            }

            // Range ticks
            for (int r = 0; r <= 4; r++)
            {
                int texX = Ew3DProfileRenderer.XZero - (int)(Ew3DProfileRenderer.PlotSpanX * (r / 4f));
                string nmLbl = $"{(_renderer.AxisMaxNm * (r / 4f)):0} nm";
                PlaceCanvasLabel(_rangeTicks[r], texX - 16f, Ew3DProfileRenderer.PlotBottom - 5f, nmLbl, Ew3DProfileRenderer.ColTextMuted, alignRight: false);
            }

            // Radar horizon label
            if (_renderer.HasHorizonLabel)
            {
                _lblHorizon.Visibility = Visibility.Visible;
                PlaceCanvasLabel(_lblHorizon, _renderer.HorizonLabelX, _renderer.HorizonLabelY, "Radar Horizon (4/3 Earth)", Ew3DProfileRenderer.ColHorizonLine, alignRight: false);
            }
            else
            {
                _lblHorizon.Visibility = Visibility.Collapsed;
            }

            // Dynamic anti-overlap entity tags
            Ew3DProfileRenderer.LabelPlacement[] labels = _renderer.Labels;
            int labelCount = _renderer.LabelCount;
            for (int i = 0; i < _entityLabels.Length; i++)
            {
                TextBlock tb = _entityLabels[i];
                if (i < labelCount && labels[i].Active)
                {
                    tb.Visibility = Visibility.Visible;
                    PlaceCanvasLabel(tb, labels[i].TexX, labels[i].TexY, labels[i].Text, labels[i].TextColor, labels[i].AlignRight);
                }
                else if (tb.Visibility != Visibility.Collapsed)
                {
                    tb.Visibility = Visibility.Collapsed;
                }
            }

            // Range controls
            bool isAuto = _renderer.AutoRangeScale;
            EwUiPrimitives.SetButtonState(_autoBtn, isAuto ? EwButtonTone.SandActive : EwButtonTone.Inactive, _autoBtnLabel);

            _updatingSlider = true;
            try
            {
                float targetSliderVal = Mathf.Clamp(_renderer.ManualRangeNm, MinManualRangeNm, MaxManualRangeNm);
                if (Mathf.Abs(_rangeSlider.Value - targetSliderVal) > 0.01f)
                    _rangeSlider.Value = targetSliderVal;
            }
            finally
            {
                _updatingSlider = false;
            }

            string pillText = isAuto ? $"AUTO · {_renderer.AxisMaxNm:0} nm" : $"{_renderer.AxisMaxNm:0} nm";
            SetText(_rangePillText, pillText);
            _rangePillText.Foreground = isAuto ? EwTheme.SandActive : EwTheme.TextLight;

            // 3-cell telemetry strip
            SetCell(_cell1Title, _cell1Value, "STATUS", _renderer.Cell1Label, _renderer.Cell1Value, _renderer.Cell1Color);
            SetCell(_cell2Title, _cell2Value, "ENVELOPE", _renderer.Cell2Label, _renderer.Cell2Value, _renderer.Cell2Color);
            SetCell(_cell3Title, _cell3Value, "GEOMETRY", _renderer.Cell3Label, _renderer.Cell3Value, _renderer.Cell3Color);
        }

        private void PlaceCanvasLabel(TextBlock tb, float texX, float texY, string text, Color32 col, bool alignRight, float boxWidth = 0f)
        {
            SetText(tb, text);
            tb.Foreground = GetBrush(col);
            float canvasTop = Ew3DProfileRenderer.CanvasH - 1 - texY;
            Canvas.SetTop(tb, canvasTop);
            if (alignRight)
            {
                float width = boxWidth > 0f ? boxWidth : 180f;
                float left = texX - width;
                if (left < 0f)
                    left = 0f;
                tb.Width = width;
                tb.TextAlignment = Noesis.TextAlignment.Right;
                Canvas.SetLeft(tb, left);
            }
            else
            {
                tb.Width = boxWidth > 0f ? boxWidth : 220f;
                tb.TextAlignment = Noesis.TextAlignment.Left;
                Canvas.SetLeft(tb, texX);
            }
        }

        private void SetCell(TextBlock titleTb, TextBlock valueTb, string category, string detail, string value, Color32 color)
        {
            string header = string.IsNullOrEmpty(detail) ? category : $"{category} · {detail}";
            SetText(titleTb, header);
            SetText(valueTb, value);
            valueTb.Foreground = GetBrush(color);
        }

        private SolidColorBrush GetBrush(Color32 c)
        {
            uint key = ((uint)c.a << 24) | ((uint)c.r << 16) | ((uint)c.g << 8) | c.b;
            if (_brushCache.TryGetValue(key, out SolidColorBrush cached) && cached != null && !cached.IsDisposed)
                return cached;

            var brush = new SolidColorBrush(Noesis.Color.FromArgb(c.a, c.r, c.g, c.b));
            _brushCache[key] = brush;
            return brush;
        }

        private static TextBlock CreateCanvasLabel(bool bold)
        {
            return new TextBlock
            {
                FontSize = 10f,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Height = 16f,
                IsHitTestVisible = false,
                TextWrapping = TextWrapping.NoWrap
            };
        }

        private static Border MakeTelemetryCell(string defaultTitle, out TextBlock titleTb, out TextBlock valueTb)
        {
            titleTb = new TextBlock
            {
                Text = defaultTitle,
                Foreground = EwTheme.TextMuted,
                FontSize = 9.5f,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var header = new Border
            {
                Background = EwTheme.HeaderBg,
                BorderBrush = EwTheme.BorderDim,
                BorderThickness = new Thickness(0f, 0f, 0f, 1f),
                Padding = new Thickness(7f, 3f, 7f, 3f),
                Child = titleTb
            };

            valueTb = new TextBlock
            {
                Text = "—",
                Foreground = EwTheme.TextLight,
                FontSize = 10.5f,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };

            var body = new Border
            {
                Padding = new Thickness(7f, 6f, 7f, 6f),
                Child = valueTb
            };

            var stack = new StackPanel { Orientation = Orientation.Vertical };
            stack.Children.Add(header);
            stack.Children.Add(body);

            return new Border
            {
                Background = EwTheme.CardBg,
                BorderBrush = EwTheme.BorderPrimary,
                BorderThickness = new Thickness(1f),
                CornerRadius = new CornerRadius(0f),
                Child = stack
            };
        }

        private static TextBlock ExtractLabel(Button btn)
        {
            if (btn?.Content is StackPanel stack)
            {
                int count = stack.Children.Count;
                for (int i = 0; i < count; i++)
                {
                    if (stack.Children[i] is TextBlock tb)
                        return tb;
                }
            }
            return null;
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
