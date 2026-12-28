using System;

namespace DynamicEwMod.UI
{
    internal enum EwDrawerTab
    {
        Ew = 0,
        Profile3D = 1,
        Elint = 2,
        Orbit = 3
    }

    internal enum EwTabPlacement
    {
        Closed = 0,
        Docked = 1,
        Pinned = 2
    }

    internal enum EwRailDockEdge
    {
        Right = 0,
        Left = 1,
        Floating = 2
    }

    internal readonly struct EwRailLayout
    {
        public readonly EwRailDockEdge DockEdge;
        public readonly float RailX;
        public readonly float RailY;
        public readonly float DrawerX;
        public readonly float DrawerY;
        public readonly float DrawerMaxHeight;
        public readonly bool DrawerOpensLeft;

        public EwRailLayout(
            EwRailDockEdge dockEdge,
            float railX,
            float railY,
            float drawerX,
            float drawerY,
            float drawerMaxHeight,
            bool drawerOpensLeft)
        {
            DockEdge = dockEdge;
            RailX = railX;
            RailY = railY;
            DrawerX = drawerX;
            DrawerY = drawerY;
            DrawerMaxHeight = drawerMaxHeight;
            DrawerOpensLeft = drawerOpensLeft;
        }
    }

    /// <summary>
    /// Pure state machine governing the dockable 4-tab drawer, pinned floating panels,
    /// viewport width clamping, and drawer slide animation.
    /// </summary>
    internal sealed class EwDrawerState
    {
        internal const float DefaultRailTopY = 80f;
        internal const float RailSnapThreshold = 28f;
        internal const float RailDetachThreshold = 36f;
        internal const float RailVerticalClampMargin = 4f;
        internal const float RailGripHeight = 18f;
        internal const float DefaultRailHeight = 328f;

        private const int TabCount = 4;
        private const float ViewportPinnedMargin = 24f;
        private const float SnapEpsilon = 0.5f;

        private readonly bool[] _pinned = new bool[TabCount];
        private readonly float[] _pinnedWidths = new float[TabCount];
        private readonly float[] _pinnedHeights = new float[TabCount];

        public EwDrawerState()
        {
            for (int i = 0; i < TabCount; i++)
            {
                var tab = (EwDrawerTab)i;
                _pinnedWidths[i] = GetDefaultWidth(tab);
                _pinnedHeights[i] = GetDefaultHeight(tab);
            }
        }

        public EwDrawerTab? DockedTab { get; private set; }

        public EwTabPlacement GetPlacement(EwDrawerTab tab)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return EwTabPlacement.Closed;
            if (_pinned[idx])
                return EwTabPlacement.Pinned;
            if (DockedTab == tab)
                return EwTabPlacement.Docked;
            return EwTabPlacement.Closed;
        }

        public bool IsPinned(EwDrawerTab tab)
        {
            int idx = (int)tab;
            return (uint)idx < TabCount && _pinned[idx];
        }

        public bool IsTabOpen(EwDrawerTab tab)
        {
            return GetPlacement(tab) != EwTabPlacement.Closed;
        }

        public float GetDefaultWidth(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return 412f;
                case EwDrawerTab.Profile3D: return 648f;
                case EwDrawerTab.Elint: return 740f;
                case EwDrawerTab.Orbit: return 412f;
                default: return 412f;
            }
        }

        public float GetMinWidth(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return 380f;
                case EwDrawerTab.Profile3D: return 520f;
                case EwDrawerTab.Elint: return 520f;
                case EwDrawerTab.Orbit: return 380f;
                default: return 380f;
            }
        }

        public float GetDefaultHeight(EwDrawerTab tab)
        {
            switch (tab)
            {
                case EwDrawerTab.Ew: return 540f;
                case EwDrawerTab.Profile3D: return 360f;
                case EwDrawerTab.Elint: return 400f;
                case EwDrawerTab.Orbit: return 480f;
                default: return 400f;
            }
        }

        public float GetMinHeight(EwDrawerTab tab)
        {
            return 240f;
        }

        public float GetTargetDrawerWidth(float viewportWidth, float railWidth = 34f, float safetyMargin = 16f)
        {
            float safeRail = IsFinite(railWidth) && railWidth > 0f ? railWidth : 0f;
            float railX = IsFinite(viewportWidth) ? viewportWidth - safeRail : 0f;
            return GetTargetDrawerWidth(viewportWidth, railWidth, safetyMargin, railX, drawerOpensLeft: true);
        }

        public float GetTargetDrawerWidth(
            float viewportWidth,
            float railWidth,
            float safetyMargin,
            float railX,
            bool drawerOpensLeft)
        {
            if (!DockedTab.HasValue || !IsFinite(viewportWidth))
                return 0f;

            float safeRail = IsFinite(railWidth) && railWidth > 0f ? railWidth : 0f;
            float safeMargin = IsFinite(safetyMargin) && safetyMargin > 0f ? safetyMargin : 0f;
            float safeRailX = IsFinite(railX) ? railX : (drawerOpensLeft ? viewportWidth - safeRail : 0f);
            float available = drawerOpensLeft
                ? safeRailX - safeMargin
                : viewportWidth - (safeRailX + safeRail) - safeMargin;
            if (available <= 0f)
                return 0f;

            float desired = GetDefaultWidth(DockedTab.Value);
            return desired <= available ? desired : available;
        }

        /// <summary>
        /// Updates rail dock edge and position with magnetic edge snapping and breakaway hysteresis.
        /// Keeps dragging smooth along Y while docked and pops free when pulled horizontally past the detach threshold.
        /// </summary>
        public static void StepRailDrag(
            EwRailDockEdge currentEdge,
            float rawX,
            float rawY,
            float railWidth,
            float railHeight,
            float viewportWidth,
            float viewportHeight,
            out EwRailDockEdge nextEdge,
            out float nextX,
            out float nextY)
        {
            float safeRailW = IsFinite(railWidth) && railWidth > 0f ? railWidth : 34f;
            float safeRailH = IsFinite(railHeight) && railHeight > 0f ? railHeight : DefaultRailHeight;
            float safeVw = IsFinite(viewportWidth) && viewportWidth > 0f ? viewportWidth : 1920f;
            float safeVh = IsFinite(viewportHeight) && viewportHeight > 0f ? viewportHeight : 1080f;

            float maxX = Math.Max(0f, safeVw - safeRailW);
            ComputeVerticalBounds(safeVh, safeRailH, out float minY, out float maxY);

            float clampedY = Clamp(IsFinite(rawY) ? rawY : DefaultRailTopY, minY, maxY);
            float clampedX = Clamp(IsFinite(rawX) ? rawX : maxX, 0f, maxX);
            nextY = clampedY;

            // Very narrow viewport: always snap to whichever edge is closer rather than trapping in a tiny gap.
            if (maxX <= RailSnapThreshold * 2f)
            {
                if (clampedX >= maxX * 0.5f)
                {
                    nextEdge = EwRailDockEdge.Right;
                    nextX = maxX;
                }
                else
                {
                    nextEdge = EwRailDockEdge.Left;
                    nextX = 0f;
                }
                return;
            }

            if (currentEdge == EwRailDockEdge.Right)
            {
                if (clampedX >= maxX - RailDetachThreshold)
                {
                    nextEdge = EwRailDockEdge.Right;
                    nextX = maxX;
                }
                else if (clampedX <= RailSnapThreshold)
                {
                    nextEdge = EwRailDockEdge.Left;
                    nextX = 0f;
                }
                else
                {
                    nextEdge = EwRailDockEdge.Floating;
                    nextX = clampedX;
                }
                return;
            }

            if (currentEdge == EwRailDockEdge.Left)
            {
                if (clampedX <= RailDetachThreshold)
                {
                    nextEdge = EwRailDockEdge.Left;
                    nextX = 0f;
                }
                else if (clampedX >= maxX - RailSnapThreshold)
                {
                    nextEdge = EwRailDockEdge.Right;
                    nextX = maxX;
                }
                else
                {
                    nextEdge = EwRailDockEdge.Floating;
                    nextX = clampedX;
                }
                return;
            }

            // Floating -> magnetically snap to Left or Right edge when dragged within snap threshold.
            if (clampedX <= RailSnapThreshold)
            {
                nextEdge = EwRailDockEdge.Left;
                nextX = 0f;
            }
            else if (clampedX >= maxX - RailSnapThreshold)
            {
                nextEdge = EwRailDockEdge.Right;
                nextX = maxX;
            }
            else
            {
                nextEdge = EwRailDockEdge.Floating;
                nextX = clampedX;
            }
        }

        /// <summary>
        /// Computes clamped screen-space coordinates for the EW rail and its attached slide-out drawer.
        /// Keeps the drawer below <paramref name="drawerTopMargin"/> and nudges it up if the rail sits near the bottom.
        /// </summary>
        public static EwRailLayout ComputeRailAndDrawerLayout(
            EwRailDockEdge dockEdge,
            float storedX,
            float storedY,
            float railWidth,
            float railHeight,
            float drawerWidth,
            float targetDrawerHeight,
            float viewportWidth,
            float viewportHeight,
            float drawerTopMargin,
            float drawerBottomMargin,
            float minDrawerHeight)
        {
            float safeRailW = IsFinite(railWidth) && railWidth > 0f ? railWidth : 34f;
            float safeRailH = IsFinite(railHeight) && railHeight > 0f ? railHeight : DefaultRailHeight;
            float safeVw = IsFinite(viewportWidth) && viewportWidth > 0f ? viewportWidth : 1920f;
            float safeVh = IsFinite(viewportHeight) && viewportHeight > 0f ? viewportHeight : 1080f;
            float safeDrawerW = IsFinite(drawerWidth) && drawerWidth > 0f ? drawerWidth : 0f;
            float safeTopMargin = IsFinite(drawerTopMargin) && drawerTopMargin >= 0f ? drawerTopMargin : DefaultRailTopY;
            float safeBottomMargin = IsFinite(drawerBottomMargin) && drawerBottomMargin >= 0f ? drawerBottomMargin : 44f;
            float safeMinDrawerH = IsFinite(minDrawerHeight) && minDrawerHeight > 0f ? minDrawerHeight : 220f;

            float maxRailX = Math.Max(0f, safeVw - safeRailW);
            ComputeVerticalBounds(safeVh, safeRailH, out float minRailY, out float maxRailY);
            float railY = Clamp(IsFinite(storedY) ? storedY : DefaultRailTopY, minRailY, maxRailY);

            EwRailDockEdge resolvedEdge = dockEdge;
            if (resolvedEdge != EwRailDockEdge.Right &&
                resolvedEdge != EwRailDockEdge.Left &&
                resolvedEdge != EwRailDockEdge.Floating)
            {
                resolvedEdge = EwRailDockEdge.Right;
            }

            float railX;
            if (resolvedEdge == EwRailDockEdge.Right)
            {
                railX = maxRailX;
            }
            else if (resolvedEdge == EwRailDockEdge.Left)
            {
                railX = 0f;
            }
            else
            {
                if (!IsFinite(storedX) || storedX < 0f)
                {
                    resolvedEdge = EwRailDockEdge.Right;
                    railX = maxRailX;
                }
                else
                {
                    railX = Clamp(storedX, 0f, maxRailX);
                }
            }

            bool drawerOpensLeft;
            if (resolvedEdge == EwRailDockEdge.Right)
                drawerOpensLeft = true;
            else if (resolvedEdge == EwRailDockEdge.Left)
                drawerOpensLeft = false;
            else
                drawerOpensLeft = (railX + safeRailW * 0.5f) >= (safeVw * 0.5f);

            float drawerX;
            if (drawerOpensLeft)
                drawerX = Math.Max(0f, railX - safeDrawerW);
            else
                drawerX = Math.Min(Math.Max(0f, safeVw - safeDrawerW), railX + safeRailW);

            float maxBottom = Math.Max(safeTopMargin, safeVh - safeBottomMargin);
            float maxAvail = Math.Max(safeMinDrawerH, maxBottom - safeTopMargin);
            float desiredH = IsFinite(targetDrawerHeight) && targetDrawerHeight > 0f
                ? Math.Min(targetDrawerHeight, maxAvail)
                : maxAvail;
            float maxDrawerY = Math.Max(safeTopMargin, maxBottom - desiredH);
            float drawerY = Clamp(railY, safeTopMargin, maxDrawerY);
            float drawerMaxHeight = Math.Max(safeMinDrawerH, maxBottom - drawerY);

            return new EwRailLayout(
                resolvedEdge,
                railX,
                railY,
                drawerX,
                drawerY,
                drawerMaxHeight,
                drawerOpensLeft);
        }

        private static void ComputeVerticalBounds(float viewportHeight, float railHeight, out float minY, out float maxY)
        {
            if (viewportHeight <= railHeight + RailVerticalClampMargin * 2f)
            {
                minY = 0f;
                maxY = Math.Max(0f, viewportHeight - railHeight);
                return;
            }

            minY = RailVerticalClampMargin;
            maxY = viewportHeight - railHeight - RailVerticalClampMargin;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min)
                return min;
            if (value > max)
                return max;
            return value;
        }

        public float StepAnimation(float currentWidth, float targetWidth, float unscaledDeltaSeconds, float durationSeconds = 0.16f)
        {
            float safeTarget = IsFinite(targetWidth) && targetWidth > 0f ? targetWidth : 0f;
            float safeCurrent = IsFinite(currentWidth) && currentWidth > 0f ? currentWidth : 0f;

            if (Math.Abs(safeTarget - safeCurrent) <= SnapEpsilon)
                return safeTarget;

            if (!IsFinite(durationSeconds) || durationSeconds <= 0f)
                return safeTarget;

            if (!IsFinite(unscaledDeltaSeconds) || unscaledDeltaSeconds <= 0f)
                return safeCurrent;

            double t = 1.0 - Math.Exp(-8.0 * unscaledDeltaSeconds / durationSeconds);
            if (t >= 1.0)
                return safeTarget;

            float next = safeCurrent + (float)((safeTarget - safeCurrent) * t);
            if (Math.Abs(safeTarget - next) <= SnapEpsilon)
                return safeTarget;

            return next;
        }

        public void ClickRailTab(EwDrawerTab tab, bool tabEnabled)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            if (_pinned[idx])
            {
                _pinned[idx] = false;
                if (tabEnabled)
                    DockedTab = tab;
                else if (DockedTab == tab)
                    DockedTab = null;
                return;
            }

            if (DockedTab == tab)
            {
                DockedTab = null;
                return;
            }

            if (tabEnabled)
                DockedTab = tab;
        }

        public void OpenTab(EwDrawerTab tab, bool tabEnabled)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount || !tabEnabled)
                return;

            if (_pinned[idx])
                return;

            DockedTab = tab;
        }

        public void CloseDrawer()
        {
            DockedTab = null;
        }

        public void PinCurrentDrawer()
        {
            if (!DockedTab.HasValue)
                return;

            int idx = (int)DockedTab.Value;
            if ((uint)idx < TabCount)
                _pinned[idx] = true;

            DockedTab = null;
        }

        public void DockTab(EwDrawerTab tab, bool openInDrawer)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            _pinned[idx] = false;
            if (openInDrawer)
            {
                DockedTab = tab;
            }
            else if (DockedTab == tab)
            {
                DockedTab = null;
            }
        }

        public void DockAll()
        {
            for (int i = 0; i < TabCount; i++)
                _pinned[i] = false;
        }

        public void OnSelectionChanged(bool isPlayerAircraft)
        {
            if (!isPlayerAircraft && DockedTab == EwDrawerTab.Orbit)
                DockedTab = null;
        }

        public float GetPinnedWidth(EwDrawerTab tab, float viewportWidth)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return 0f;

            return ClampToViewport(_pinnedWidths[idx], GetMinWidth(tab), viewportWidth);
        }

        public float GetPinnedHeight(EwDrawerTab tab, float viewportHeight)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return 0f;

            return ClampToViewport(_pinnedHeights[idx], GetMinHeight(tab), viewportHeight);
        }

        public void SavePinnedSize(EwDrawerTab tab, float width, float height)
        {
            int idx = (int)tab;
            if ((uint)idx >= TabCount)
                return;

            if (IsFinite(width) && width > 0f)
            {
                float minW = GetMinWidth(tab);
                _pinnedWidths[idx] = width < minW ? minW : width;
            }

            if (IsFinite(height) && height > 0f)
            {
                float minH = GetMinHeight(tab);
                _pinnedHeights[idx] = height < minH ? minH : height;
            }
        }

        public void ResetMission()
        {
            DockedTab = null;
            for (int i = 0; i < TabCount; i++)
                _pinned[i] = false;
        }

        private static float ClampToViewport(float desired, float minSize, float viewportExtent)
        {
            if (!IsFinite(viewportExtent) || viewportExtent <= 0f)
                return 0f;

            float maxExtent = viewportExtent - ViewportPinnedMargin;
            if (maxExtent <= 0f)
                return 0f;

            float effectiveMin = minSize <= maxExtent ? minSize : maxExtent;
            if (desired < effectiveMin)
                return effectiveMin;
            if (desired > maxExtent)
                return maxExtent;
            return desired;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
