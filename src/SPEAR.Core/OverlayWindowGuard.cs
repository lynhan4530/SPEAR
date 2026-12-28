using System;

namespace SPEAR.Core
{
    public static class OverlayWindowIds
    {
        public const int CecDebug = 8899;
        public const int RcsDebug = 8942;
        public const int IrDebug = 8943;
        public const int EwDebug = 8944;
        public const int SpearSettings = 8945;
        public const int EwElint = 8946;
        public const int Ew3DProfile = 8947;
        public const int EwEnergyStrip = 8948;
        public const int RadarDebug = 8949;
        public const int SeekerDebug = 8950;
        public const int EwEnergyFlyout = 8951;
        public const int AiDebug = 8952;

        public static readonly int[] All =
        {
            CecDebug,
            RcsDebug,
            IrDebug,
            EwDebug,
            SpearSettings,
            EwElint,
            Ew3DProfile,
            EwEnergyStrip,
            RadarDebug,
            SeekerDebug,
            EwEnergyFlyout,
            AiDebug
        };
    }

    public readonly struct OverlayBox
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;

        public OverlayBox(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public bool Contains(float px, float py) =>
            Width > 0f && Height > 0f &&
            px >= X && px <= X + Width &&
            py >= Y && py <= Y + Height;
    }

    public static class OverlayLayoutMath
    {
        public const float F10ClearX = 630f;

        public static OverlayBox ClampToScreen(
            OverlayBox box,
            float preferredWidth,
            float preferredHeight,
            float screenWidth,
            float screenHeight,
            float minWidth = 300f,
            float minHeight = 160f,
            float marginX = 20f,
            float marginY = 40f)
        {
            float width = preferredWidth > 0f ? preferredWidth : box.Width;
            float height = preferredHeight > 0f ? preferredHeight : box.Height;

            if (screenWidth > 0f)
            {
                float maxAllowedW = Math.Max(1f, screenWidth - marginX);
                float clampedMinW = Math.Min(minWidth, maxAllowedW);
                width = Math.Max(clampedMinW, Math.Min(width, maxAllowedW));
            }

            if (screenHeight > 0f)
            {
                float maxAllowedH = Math.Max(1f, screenHeight - marginY);
                float clampedMinH = Math.Min(minHeight, maxAllowedH);
                height = Math.Max(clampedMinH, Math.Min(height, maxAllowedH));
            }

            float maxX = screenWidth > 0f ? Math.Max(0f, screenWidth - width) : float.MaxValue;
            float maxY = screenHeight > 0f ? Math.Max(0f, screenHeight - height) : float.MaxValue;

            float x = Math.Max(0f, Math.Min(box.X, maxX));
            float y = Math.Max(0f, Math.Min(box.Y, maxY));
            return new OverlayBox(x, y, width, height);
        }

        public static OverlayBox PlaceClearOfF10(
            OverlayBox defaultBox,
            float screenWidth,
            float screenHeight,
            bool f10Visible,
            float minWidth = 300f,
            float minHeight = 160f)
        {
            float x = defaultBox.X;
            if (f10Visible && x < F10ClearX && screenWidth >= F10ClearX + defaultBox.Width + 10f)
                x = F10ClearX;

            return ClampToScreen(
                new OverlayBox(x, defaultBox.Y, defaultBox.Width, defaultBox.Height),
                defaultBox.Width,
                defaultBox.Height,
                screenWidth,
                screenHeight,
                minWidth,
                minHeight);
        }
    }

    public sealed class OverlayPointerCaptureState
    {
        private struct Entry
        {
            public int WindowId;
            public OverlayBox Box;
            public int LastFrame;
        }

        private const int MaxEntries = 16;
        private readonly Entry[] _entries = new Entry[MaxEntries];
        private int _count;

        private bool _vanillaWantsCapture;
        private bool _spearWantsCapture;
        private bool _dragLatch;
        private bool _outsideDragActive;
        private bool _prevAnyMouseButtonDown;
        private bool _hasApplied;
        private bool _lastApplied;

        public int ActiveWindowCount => _count;
        public bool SpearWantsCapture => _spearWantsCapture;
        public bool VanillaWantsCapture => _vanillaWantsCapture;
        public bool EffectiveCapture => _vanillaWantsCapture || _spearWantsCapture;
        public bool IsDragLatched => _dragLatch;

        public void Register(int windowId, OverlayBox box, int frameCount)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].WindowId == windowId)
                {
                    _entries[i].Box = box;
                    _entries[i].LastFrame = frameCount;
                    return;
                }
            }

            if (_count < MaxEntries)
            {
                _entries[_count++] = new Entry
                {
                    WindowId = windowId,
                    Box = box,
                    LastFrame = frameCount
                };
            }
        }

        public void Unregister(int windowId)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].WindowId == windowId)
                {
                    _count--;
                    if (i < _count)
                        _entries[i] = _entries[_count];
                    _entries[_count] = default;
                    return;
                }
            }
        }

        public void PruneStale(int currentFrame, int maxFrameAge = 2)
        {
            int i = 0;
            while (i < _count)
            {
                int age = currentFrame - _entries[i].LastFrame;
                if (age > maxFrameAge || age < -maxFrameAge)
                {
                    _count--;
                    if (i < _count)
                        _entries[i] = _entries[_count];
                    _entries[_count] = default;
                }
                else
                {
                    i++;
                }
            }
        }

        public void ClearWindows()
        {
            for (int i = 0; i < _count; i++)
                _entries[i] = default;
            _count = 0;
            _dragLatch = false;
            _outsideDragActive = false;
            _spearWantsCapture = false;
        }

        public void ResetAll()
        {
            ClearWindows();
            _vanillaWantsCapture = false;
            _prevAnyMouseButtonDown = false;
            _hasApplied = false;
            _lastApplied = false;
        }

        public void InvalidateApplied()
        {
            _hasApplied = false;
        }

        public bool IsPointInsideAny(float mouseX, float mouseY)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].Box.Contains(mouseX, mouseY))
                    return true;
            }
            return false;
        }

        public bool Evaluate(
            float mouseX,
            float mouseY,
            bool anyMouseButtonDown,
            bool hotControlActive,
            bool blockedByPauseMenu,
            int currentFrame,
            out bool effectiveCapture,
            out bool stateChanged)
        {
            PruneStale(currentFrame);

            if (blockedByPauseMenu || _count == 0)
            {
                _dragLatch = false;
                _outsideDragActive = false;
                _spearWantsCapture = false;
                _prevAnyMouseButtonDown = anyMouseButtonDown;
            }
            else
            {
                bool hovered = IsPointInsideAny(mouseX, mouseY);
                if (!anyMouseButtonDown)
                {
                    _dragLatch = false;
                    _outsideDragActive = false;
                }
                else
                {
                    if (!_prevAnyMouseButtonDown)
                    {
                        if (hovered)
                        {
                            _dragLatch = true;
                            _outsideDragActive = false;
                        }
                        else
                        {
                            _outsideDragActive = true;
                        }
                    }
                    else if (_spearWantsCapture && hotControlActive)
                    {
                        _dragLatch = true;
                        _outsideDragActive = false;
                    }
                }

                _prevAnyMouseButtonDown = anyMouseButtonDown;
                _spearWantsCapture = _dragLatch || (hovered && !_outsideDragActive);
            }

            effectiveCapture = _vanillaWantsCapture || _spearWantsCapture;
            stateChanged = !_hasApplied || _lastApplied != effectiveCapture;
            return _spearWantsCapture;
        }

        public void MarkApplied(bool appliedCapture)
        {
            _hasApplied = true;
            _lastApplied = appliedCapture;
        }

        public void OnVanillaRequest(bool vanillaWantsCapture, out bool effectiveCapture, out bool shouldInvokeVanilla)
        {
            _vanillaWantsCapture = vanillaWantsCapture;
            effectiveCapture = _vanillaWantsCapture || _spearWantsCapture;
            shouldInvokeVanilla = !_hasApplied || _lastApplied != effectiveCapture;
            if (shouldInvokeVanilla)
            {
                _hasApplied = true;
                _lastApplied = effectiveCapture;
            }
        }
    }
}
