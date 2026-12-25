#nullable disable
using System;
using Noesis;

namespace DynamicEwMod.UI
{
    internal enum EwIconKind
    {
        Sliders,
        Scope,
        Elint,
        Orbit,
        PopOut,
        Dock,
        Gear,
        Layers,
        Radar,
        Power,
        Jam,
        Surge,
        Target,
        Shield,
        Blink,
        Listen,
        Pin,
        Warn,
        Clock,
        Place,
        Anchor,
        Eco,
        Air,
        Surf,
        Relay,
        Escort
    }

    /// <summary>
    /// Crisp 16x16 vector icon factory backed by cached Noesis Path geometries.
    /// </summary>
    internal static class EwIcons
    {
        private static readonly int IconCount = Enum.GetValues(typeof(EwIconKind)).Length;
        private static readonly Geometry[] CachedGeometries = new Geometry[IconCount];

        internal static Noesis.Path Create(EwIconKind kind, float size = 12f, Brush brush = null)
        {
            EwTheme.EnsureInitialized();

            return new Noesis.Path
            {
                Data = GetGeometry(kind),
                Fill = brush ?? EwTheme.TextLight,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
        }

        private static Geometry GetGeometry(EwIconKind kind)
        {
            int idx = (int)kind;
            if ((uint)idx >= (uint)IconCount)
                return null;

            Geometry cached = CachedGeometries[idx];
            if (cached != null && !cached.IsDisposed)
                return cached;

            string data = GetPathData(kind);
            if (string.IsNullOrEmpty(data))
                return null;

            try
            {
                cached = Geometry.Parse(data);
                CachedGeometries[idx] = cached;
                return cached;
            }
            catch
            {
                return null;
            }
        }

        private static string GetPathData(EwIconKind kind)
        {
            switch (kind)
            {
                case EwIconKind.Sliders:
                    return "M1,3.5 H4 V4.5 H1 Z M8,3.5 H15 V4.5 H8 Z M4.5,2 H7.5 V6 H4.5 Z M1,7.5 H9 V8.5 H1 Z M13,7.5 H15 V8.5 H13 Z M9.5,6 H12.5 V10 H9.5 Z M1,11.5 H3 V12.5 H1 Z M7,11.5 H15 V12.5 H7 Z M3.5,10 H6.5 V14 H3.5 Z";
                case EwIconKind.Scope:
                    return "M1.5,2 H3 V13 H14.5 V14.5 H1.5 Z M4.5,11.5 L12.5,4.5 L13.5,5.8 L5.5,11.5 Z M4.5,7.5 A6.5,6.5 0 0 1 10,11.5 H8.5 A5,5 0 0 0 4.5,9 Z M11.5,3 H14 V5.5 H11.5 Z";
                case EwIconKind.Elint:
                    return "M1.5,10 H3.5 V14 H1.5 Z M4.5,5 H6.5 V14 H4.5 Z M7.5,2 H9.5 V14 H7.5 Z M10.5,7 H12.5 V14 H10.5 Z M13.5,4 H15 V14 H13.5 Z";
                case EwIconKind.Orbit:
                    return "M5.5,3.5 H10.5 A4.5,4.5 0 0 1 10.5,12.5 H5.5 A4.5,4.5 0 0 1 5.5,3.5 Z M5.5,5 H10.5 A3,3 0 0 1 10.5,11 H5.5 A3,3 0 0 1 5.5,5 Z M6.5,6.8 L10,8 L6.5,9.2 L7.4,8 Z";
                case EwIconKind.PopOut:
                    return "M2,4 H8 V5.5 H3.5 V12.5 H10.5 V8 H12 V14 H2 Z M9.5,2 H14 V6.5 H12.5 V4.5 L8.2,8.8 L7.2,7.8 L11.5,3.5 H9.5 Z";
                case EwIconKind.Dock:
                    return "M2,2 H14 V14 H2 Z M3.5,3.5 V12.5 H9.5 V3.5 Z M11,3.5 V12.5 H12.5 V3.5 Z M4.5,7.3 H6.9 L5.8,6.2 L6.7,5.3 L8.9,7.5 V8.5 L6.7,10.7 L5.8,9.8 L6.9,8.7 H4.5 Z";
                case EwIconKind.Gear:
                    return "M7,1.5 H9 L9.3,3.6 L10.4,4.1 L11.9,2.6 L13.4,4.1 L11.9,5.6 L12.4,6.7 L14.5,7 V9 L12.4,9.3 L11.9,10.4 L13.4,11.9 L11.9,13.4 L10.4,11.9 L9.3,12.4 L9,14.5 H7 L6.7,12.4 L5.6,11.9 L4.1,13.4 L2.6,11.9 L4.1,10.4 L3.6,9.3 L1.5,9 V7 L3.6,6.7 L4.1,5.6 L2.6,4.1 L4.1,2.6 L5.6,4.1 L6.7,3.6 Z M8,5.6 A2.4,2.4 0 1 0 8,10.4 A2.4,2.4 0 1 0 8,5.6 Z";
                case EwIconKind.Layers:
                    return "M8,2 L14.5,5.2 L8,8.4 L1.5,5.2 Z M1.5,8 L3,7.3 L8,9.8 L13,7.3 L14.5,8 L8,11.2 Z M1.5,10.8 L3,10.1 L8,12.6 L13,10.1 L14.5,10.8 L8,14 Z";
                case EwIconKind.Radar:
                    return "M7,9.5 A1.5,1.5 0 1 1 10,9.5 A1.5,1.5 0 1 1 7,9.5 Z M6.5,11.5 H10.5 L11.5,14 H5.5 Z M3.2,8.5 A5.5,5.5 0 0 1 13.8,8.5 L12.3,8.5 A4,4 0 0 0 4.7,8.5 Z M1,7.5 A8,8 0 0 1 15,7.5 L13.5,7.5 A6.5,6.5 0 0 0 2.5,7.5 Z";
                case EwIconKind.Power:
                    return "M7.2,2 H8.8 V8.5 H7.2 Z M5.25,3.74 L6,5.04 A4,4 0 1 0 10,5.04 L10.75,3.74 A5.5,5.5 0 1 1 5.25,3.74 Z";
                case EwIconKind.Jam:
                    return "M7.2,4 H8.8 V14 H7.2 Z M6.5,2 H9.5 V4 H6.5 Z M4.5,5 L2,7.5 L4,7.5 L2.2,10.5 L5.5,7 L3.7,7 Z M11.5,5 L14,7.5 L12,7.5 L13.8,10.5 L10.5,7 L12.3,7 Z";
                case EwIconKind.Surge:
                    return "M9.2,1.5 L3.5,9 H7.8 L6.5,14.5 L12.5,7 H8.2 Z";
                case EwIconKind.Target:
                    return "M8,3.2 A4.8,4.8 0 1 0 8,12.8 A4.8,4.8 0 1 0 8,3.2 Z M8,4.7 A3.3,3.3 0 1 1 8,11.3 A3.3,3.3 0 1 1 8,4.7 Z M7.3,1 H8.7 V2.7 H7.3 Z M7.3,13.3 H8.7 V15 H7.3 Z M1,7.3 H2.7 V8.7 H1 Z M13.3,7.3 H15 V8.7 H13.3 Z M7,7 H9 V9 H7 Z";
                case EwIconKind.Shield:
                    return "M8,1.5 L13.5,3.8 V8.2 C13.5,11.4 11.1,13.6 8,14.7 C4.9,13.6 2.5,11.4 2.5,8.2 V3.8 Z M8,3.2 L4,4.9 V8.2 C4,10.5 5.8,12.2 8,13.1 C10.2,12.2 12,10.5 12,8.2 V4.9 Z M7.2,5.5 H8.8 V10.5 H7.2 Z";
                case EwIconKind.Blink:
                    return "M7,1.5 L8.3,5.7 L12.5,7 L8.3,8.3 L7,12.5 L5.7,8.3 L1.5,7 L5.7,5.7 Z M12.5,10 L13.2,12 L15,12.7 L13.2,13.4 L12.5,15.2 L11.8,13.4 L10,12.7 L11.8,12 Z";
                case EwIconKind.Listen:
                    return "M3,8.5 A5,5 0 0 1 13,8.5 H14.2 A6.2,6.2 0 0 0 1.8,8.5 Z M2,8.6 H4.5 V13.5 H2 Z M11.5,8.6 H14 V13.5 H11.5 Z";
                case EwIconKind.Pin:
                    return "M9.5,2 L14,6.5 L12.8,7.7 L11.5,6.9 L9,9.4 L9.8,11.2 L8.6,12.4 L6.3,10.1 L2.5,13.9 L2.1,13.5 L5.9,9.7 L3.6,7.4 L4.8,6.2 L6.6,7 L9.1,4.5 L8.3,3.2 Z";
                case EwIconKind.Warn:
                    return "M8,2 L14.5,13.5 H1.5 Z M7.3,6 V10 H8.7 V6 Z M7.3,11 V12.3 H8.7 V11 Z";
                case EwIconKind.Clock:
                    return "M8,2 A6,6 0 1 0 8,14 A6,6 0 1 0 8,2 Z M8,3.5 A4.5,4.5 0 1 1 8,12.5 A4.5,4.5 0 1 1 8,3.5 Z M7.3,4.8 H8.7 V8.2 L10.8,9.8 L10,10.9 L7.3,8.9 Z";
                case EwIconKind.Place:
                    return "M8,1.5 A4.5,4.5 0 0 1 12.5,6 C12.5,9.5 8,14.5 8,14.5 C8,14.5 3.5,9.5 3.5,6 A4.5,4.5 0 0 1 8,1.5 Z M8,4.2 A1.8,1.8 0 1 0 8,7.8 A1.8,1.8 0 1 0 8,4.2 Z";
                case EwIconKind.Anchor:
                    return "M8,1.8 A1.4,1.4 0 1 0 8,4.6 A1.4,1.4 0 1 0 8,1.8 Z M8,2.5 A0.7,0.7 0 1 1 8,3.9 A0.7,0.7 0 1 1 8,2.5 Z M7.2,4.8 H8.8 V6.2 H11 V7.5 H8.8 V12.5 A3.9,3.9 0 0 0 12.2,9.8 H11 L13.2,7.5 L14.5,10.2 H13.4 A5.3,5.3 0 0 1 8,14.2 A5.3,5.3 0 0 1 2.6,10.2 H1.5 L2.8,7.5 L5,9.8 H3.8 A3.9,3.9 0 0 0 7.2,12.5 V7.5 H5 V6.2 H7.2 Z";
                case EwIconKind.Eco:
                    return "M13.5,2.5 C8,2.5 3.5,5.5 3.5,10.5 C3.5,11.6 3.8,12.5 4.2,13.2 L2.5,14.8 L3.6,15.5 L5.2,13.9 C6,14.3 6.9,14.5 8,14.5 C12.5,14.5 14,10 13.5,2.5 Z M5.4,12.2 C6.6,9.5 8.8,7.2 11.4,5.4 L10.6,4.5 C7.9,6.4 5.6,8.8 4.4,11.6 Z";
                case EwIconKind.Air:
                    return "M8,1.5 L9.5,6 L14,7.8 V9.2 L9.5,8.5 V11.7 L11.3,13 V14 L8,13 L4.7,14 V13 L6.5,11.7 V8.5 L2,9.2 V7.8 L6.5,6 Z";
                case EwIconKind.Surf:
                    return "M2,10.5 H14 L12.5,13 H3.5 Z M4,9 H12 L11,6 H5 Z M7,3.5 H9 V5.2 H7 Z";
                case EwIconKind.Relay:
                    return "M3,11 A1.6,1.6 0 1 0 3,14.2 A1.6,1.6 0 1 0 3,11 Z M13,11 A1.6,1.6 0 1 0 13,14.2 A1.6,1.6 0 1 0 13,11 Z M8,1.8 A1.6,1.6 0 1 0 8,5 A1.6,1.6 0 1 0 8,1.8 Z M6.7,4.9 L3.7,10.6 L5,11.3 L8,5.6 Z M9.3,4.9 L8,5.6 L11,11.3 L12.3,10.6 Z";
                case EwIconKind.Escort:
                    return "M8,2 A6,6 0 1 0 8,14 A6,6 0 1 0 8,2 Z M8,4 A4,4 0 1 1 8,12 A4,4 0 1 1 8,4 Z M8,6.5 A1.5,1.5 0 1 0 8,9.5 A1.5,1.5 0 1 0 8,6.5 Z";
                default:
                    return null;
            }
        }
    }
}
