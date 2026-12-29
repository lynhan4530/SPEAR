#nullable disable
using Noesis;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Game
{
    /// <summary>
    /// Shared Unity IMGUI (<see cref="Texture2D"/>) and Noesis vector (<see cref="Noesis.Path"/>)
    /// factory for the canonical SPEAR brand icon across all SPEAR-owned chrome and injected
    /// native-panel sections.
    /// </summary>
    internal static class SpearBrandIcon
    {
        private const int ImGuiIconResolution = 32;

        // IMGUI textures (lazily generated from SpearBrandMark supersampled RGBA32 buffer)
        private static Texture2D _texColor;
        private static Texture2D _texMono;

        // Noesis cached vector geometries and brand brushes
        private static Geometry _geoOuter;
        private static Geometry _geoInner;
        private static Geometry _geoMono;
        private static Brush _brushBrandRed;
        private static Brush _brushDartWhite;

        internal static Texture2D ColorTexture
        {
            get
            {
                if (_texColor == null)
                    _texColor = BuildTexture(colorVariant: true);
                return _texColor;
            }
        }

        internal static Texture2D MonoTexture
        {
            get
            {
                if (_texMono == null)
                    _texMono = BuildTexture(colorVariant: false);
                return _texMono;
            }
        }

        internal static void DrawImGuiIcon(UnityEngine.Rect rect, bool color = true, UnityEngine.Color? tint = null)
        {
            Texture2D tex = color ? ColorTexture : MonoTexture;
            if (tex == null)
                return;

            if (tint.HasValue)
            {
                UnityEngine.Color prev = UnityEngine.GUI.color;
                UnityEngine.GUI.color = tint.Value;
                UnityEngine.GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit, alphaBlend: true);
                UnityEngine.GUI.color = prev;
            }
            else
            {
                UnityEngine.GUI.DrawTexture(rect, tex, ScaleMode.ScaleToFit, alphaBlend: true);
            }
        }

        internal static FrameworkElement CreateNoesisColorIcon(float size = 12f, string tooltip = null)
        {
            EnsureNoesisResources();

            var canvas = new Canvas
            {
                Width = SpearBrandMark.ViewBoxSize,
                Height = SpearBrandMark.ViewBoxSize,
                IsHitTestVisible = false
            };

            canvas.Children.Add(new Noesis.Path
            {
                Data = _geoOuter,
                Fill = _brushBrandRed,
                IsHitTestVisible = false
            });
            canvas.Children.Add(new Noesis.Path
            {
                Data = _geoInner,
                Fill = _brushDartWhite,
                IsHitTestVisible = false
            });

            var box = new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = !string.IsNullOrEmpty(tooltip),
                Child = canvas
            };

            if (!string.IsNullOrEmpty(tooltip))
                box.ToolTip = tooltip;

            return box;
        }

        internal static Noesis.Path CreateNoesisMonoIcon(float size = 11f, Brush brush = null, float opacity = 1f, string tooltip = null)
        {
            EnsureNoesisResources();

            var path = new Noesis.Path
            {
                Data = _geoMono,
                Fill = brush ?? _brushDartWhite,
                Opacity = opacity,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = !string.IsNullOrEmpty(tooltip)
            };

            if (!string.IsNullOrEmpty(tooltip))
                path.ToolTip = tooltip;

            return path;
        }

        internal static Grid CreateNoesisDividerBadge(string label, Brush foreground = null, float iconSize = 10f, float fontSize = 9.5f)
        {
            EnsureNoesisResources();
            Brush textBrush = foreground ?? _brushDartWhite;

            var grid = new Grid
            {
                Margin = new Thickness(0f, 6f, 0f, 3f),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsHitTestVisible = false
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1f, GridUnitType.Star) });

            var badge = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0f, 0f, 6f, 0f)
            };

            Noesis.Path icon = CreateNoesisMonoIcon(iconSize, textBrush, opacity: 0.85f);
            icon.Margin = new Thickness(0f, 0f, 4f, 0f);
            badge.Children.Add(icon);

            badge.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = textBrush,
                Opacity = 0.85f,
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });

            Grid.SetColumn(badge, 0);
            grid.Children.Add(badge);

            var rule = new Border
            {
                Height = 1f,
                Background = textBrush,
                Opacity = 0.30f,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(rule, 1);
            grid.Children.Add(rule);

            return grid;
        }

        internal static void Cleanup()
        {
            if (_texColor != null)
            {
                UnityEngine.Object.Destroy(_texColor);
                _texColor = null;
            }
            if (_texMono != null)
            {
                UnityEngine.Object.Destroy(_texMono);
                _texMono = null;
            }
            _geoOuter = null;
            _geoInner = null;
            _geoMono = null;
            _brushBrandRed = null;
            _brushDartWhite = null;
        }

        private static Texture2D BuildTexture(bool colorVariant)
        {
            byte[] rgba = SpearBrandMark.RasterizeRgba32(ImGuiIconResolution, colorVariant);
            var tex = new Texture2D(ImGuiIconResolution, ImGuiIconResolution, UnityEngine.TextureFormat.RGBA32, mipChain: false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.LoadRawTextureData(rgba);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }

        private static void EnsureNoesisResources()
        {
            if (_geoOuter == null || _geoOuter.IsDisposed)
                _geoOuter = Geometry.Parse(SpearBrandMark.OuterChevronPathData);
            if (_geoInner == null || _geoInner.IsDisposed)
                _geoInner = Geometry.Parse(SpearBrandMark.InnerDartPathData);
            if (_geoMono == null || _geoMono.IsDisposed)
                _geoMono = Geometry.Parse(SpearBrandMark.CombinedMonoPathData);
            if (_brushBrandRed == null || _brushBrandRed.IsDisposed)
                _brushBrandRed = new SolidColorBrush(Noesis.Color.FromArgb(255, SpearBrandMark.BrandRedR, SpearBrandMark.BrandRedG, SpearBrandMark.BrandRedB));
            if (_brushDartWhite == null || _brushDartWhite.IsDisposed)
                _brushDartWhite = new SolidColorBrush(Noesis.Color.FromArgb(255, SpearBrandMark.DartWhiteR, SpearBrandMark.DartWhiteG, SpearBrandMark.DartWhiteB));
        }
    }
}
