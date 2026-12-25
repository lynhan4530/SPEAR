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

    /// <summary>
    /// Pure state machine governing the right-edge 4-tab drawer, pinned floating panels,
    /// viewport width clamping, and drawer slide animation.
    /// </summary>
    internal sealed class EwDrawerState
    {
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
            if (!DockedTab.HasValue || !IsFinite(viewportWidth))
                return 0f;

            float safeRail = IsFinite(railWidth) && railWidth > 0f ? railWidth : 0f;
            float safeMargin = IsFinite(safetyMargin) && safetyMargin > 0f ? safetyMargin : 0f;
            float available = viewportWidth - safeRail - safeMargin;
            if (available <= 0f)
                return 0f;

            float desired = GetDefaultWidth(DockedTab.Value);
            return desired <= available ? desired : available;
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
