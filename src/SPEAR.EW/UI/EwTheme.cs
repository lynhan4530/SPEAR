#nullable disable
using System;
using Noesis;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Cached vanilla Sea Power charcoal and sand-gold palette resolved from
    /// Noesis application resources when available, with exact fallback brushes.
    /// </summary>
    internal static class EwTheme
    {
        private static bool _appResourcesResolved;

        internal static Brush PanelBg { get; private set; }
        internal static Brush HeaderBg { get; private set; }
        internal static Brush CardBg { get; private set; }
        internal static Brush BtnInactive { get; private set; }
        internal static Brush BtnHover { get; private set; }
        internal static Brush SandActive { get; private set; }
        internal static Brush SandBorder { get; private set; }
        internal static Brush SandText { get; private set; }
        internal static Brush TextLight { get; private set; }
        internal static Brush TextMuted { get; private set; }
        internal static Brush BorderPrimary { get; private set; }
        internal static Brush BorderDim { get; private set; }
        internal static Brush GreenBg { get; private set; }
        internal static Brush GreenFg { get; private set; }
        internal static Brush RedBg { get; private set; }
        internal static Brush RedFg { get; private set; }
        internal static Brush CyanBg { get; private set; }
        internal static Brush CyanFg { get; private set; }
        internal static Brush PurpleBg { get; private set; }
        internal static Brush PurpleFg { get; private set; }
        internal static Brush TipBg { get; private set; }

        static EwTheme()
        {
            InitializeFallbacks();
        }

        internal static void EnsureInitialized()
        {
            if (IsAnyFallbackDisposed())
            {
                InitializeFallbacks();
                _appResourcesResolved = false;
            }

            bool panelDisposed = IsDisposed(PanelBg);
            bool headerDisposed = IsDisposed(HeaderBg);
            bool sandDisposed = IsDisposed(SandActive);
            if (panelDisposed)
                PanelBg = MakeBrush(245, 0x24, 0x22, 0x23);
            if (headerDisposed)
                HeaderBg = MakeBrush(255, 0x1A, 0x19, 0x1A);
            if (sandDisposed)
                SandActive = MakeBrush(255, 0xEC, 0xC5, 0x89);
            if (panelDisposed || headerDisposed || sandDisposed)
                _appResourcesResolved = false;

            if (_appResourcesResolved)
                return;

            ResourceDictionary appResources = null;
            try
            {
                appResources = GUI.GetApplicationResources();
            }
            catch
            {
                appResources = null;
            }

            if (appResources == null)
                return;

            Brush resolvedPanel = TryResolveBrush(appResources, "Brush.Window.Background");
            Brush resolvedHeader = TryResolveBrush(appResources, "Brush.Window.BackgroundDark");
            Brush resolvedSand = TryResolveBrush(appResources, "Brush.Glyph.Highlight");
            if (resolvedPanel != null)
                PanelBg = resolvedPanel;
            if (resolvedHeader != null)
                HeaderBg = resolvedHeader;
            if (resolvedSand != null)
                SandActive = resolvedSand;

            _appResourcesResolved = resolvedPanel != null || resolvedHeader != null || resolvedSand != null;
        }

        private static void InitializeFallbacks()
        {
            PanelBg = MakeBrush(245, 0x24, 0x22, 0x23);
            HeaderBg = MakeBrush(255, 0x1A, 0x19, 0x1A);
            CardBg = MakeBrush(255, 0x2C, 0x2A, 0x2B);
            BtnInactive = MakeBrush(255, 0x34, 0x32, 0x33);
            BtnHover = MakeBrush(255, 0x43, 0x40, 0x41);
            SandActive = MakeBrush(255, 0xEC, 0xC5, 0x89);
            SandBorder = MakeBrush(255, 0xC9, 0x9E, 0x5B);
            SandText = MakeBrush(255, 0x1F, 0x1D, 0x1E);
            TextLight = MakeBrush(255, 0xE4, 0xDE, 0xD4);
            TextMuted = MakeBrush(255, 0x9E, 0x98, 0x8F);
            BorderPrimary = MakeBrush(255, 0x47, 0x44, 0x45);
            BorderDim = MakeBrush(255, 0x35, 0x32, 0x33);
            GreenBg = MakeBrush(255, 0x26, 0x54, 0x32);
            GreenFg = MakeBrush(255, 0x8B, 0xE0, 0x9C);
            RedBg = MakeBrush(255, 0x7A, 0x2C, 0x27);
            RedFg = MakeBrush(255, 0xF2, 0x8D, 0x85);
            CyanBg = MakeBrush(255, 0x23, 0x4D, 0x5E);
            CyanFg = MakeBrush(255, 0x8A, 0xD3, 0xEB);
            PurpleBg = MakeBrush(255, 0x4A, 0x32, 0x66);
            PurpleFg = MakeBrush(255, 0xE2, 0xCE, 0xF7);
            TipBg = MakeBrush(245, 0x14, 0x13, 0x14);
        }

        private static bool IsAnyFallbackDisposed()
        {
            return IsDisposed(CardBg)
                || IsDisposed(BtnInactive)
                || IsDisposed(BtnHover)
                || IsDisposed(SandBorder)
                || IsDisposed(SandText)
                || IsDisposed(TextLight)
                || IsDisposed(TextMuted)
                || IsDisposed(BorderPrimary)
                || IsDisposed(BorderDim)
                || IsDisposed(GreenBg)
                || IsDisposed(GreenFg)
                || IsDisposed(RedBg)
                || IsDisposed(RedFg)
                || IsDisposed(CyanBg)
                || IsDisposed(CyanFg)
                || IsDisposed(PurpleBg)
                || IsDisposed(PurpleFg)
                || IsDisposed(TipBg);
        }

        private static bool IsDisposed(Brush brush)
        {
            return brush == null || brush.IsDisposed;
        }

        private static Brush TryResolveBrush(ResourceDictionary appResources, string key)
        {
            try
            {
                if (appResources != null && appResources.Contains(key) && appResources[key] is Brush brush && !brush.IsDisposed)
                    return brush;
            }
            catch
            {
                // Ignore missing or incompatible theme resource keys and keep fallback.
            }

            return null;
        }

        private static SolidColorBrush MakeBrush(byte a, byte r, byte g, byte b)
        {
            return new SolidColorBrush(Color.FromArgb(a, r, g, b));
        }
    }
}
