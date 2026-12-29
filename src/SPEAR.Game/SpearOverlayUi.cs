using System;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using UnityEngine;

namespace SPEAR.Game
{
    /// <summary>
    /// Shared IMGUI coordinator for all SPEAR debug and tactical overlays.
    /// Guarantees fullscreen tactical map (NoesisView) and 3D camera mouse isolation,
    /// drag-latch continuity, screen-clamping, F10 clearance, top-right close buttons,
    /// and clean Z-order bring-to-front without fighting Sea Power's native <see cref="DM"/>.
    /// </summary>
    internal static class SpearOverlayUi
    {
        private static readonly OverlayPointerCaptureState _capture = new OverlayPointerCaptureState();
        private static Harmony? _harmony;
        private static bool _applyingFromGuard;
        private static MainGameViewModel? _lastViewModel;
        private static NoesisView? _cachedNoesisView;

        internal static bool IsPointerCaptured => _capture.SpearWantsCapture;

        internal static void Install(string ownerId)
        {
            if (_harmony != null)
                return;

            var setOver = AccessTools.Method(typeof(MouseControlState), nameof(MouseControlState.setMouseIsOverUIWindow),
                new[] { typeof(bool) });
            if (setOver == null)
                return;

            _harmony = new Harmony(ownerId);
            _harmony.Patch(setOver, prefix: new HarmonyMethod(typeof(SpearOverlayUi), nameof(SetMouseIsOverUIWindowPrefix)));
        }

        internal static void Uninstall()
        {
            try
            {
                ReleaseAllCapture();
            }
            catch
            {
                // Ignore teardown races when quitting.
            }

            _harmony?.UnpatchSelf();
            _harmony = null;
            _lastViewModel = null;
            _cachedNoesisView = null;
            _capture.ResetAll();
            SpearBrandIcon.Cleanup();
        }

        internal static bool ShouldHideDebugOverlay()
        {
            return Singleton<InputHandler>.InstanceExists() && Singleton<InputHandler>.Instance.menuOpen;
        }

        internal static void RegisterWindow(int windowId, Rect rect)
        {
            _capture.Register(windowId, new OverlayBox(rect.x, rect.y, rect.width, rect.height), Time.frameCount);
            TickPointerCapture(fromOnGui: true);
        }

        internal static void UnregisterWindow(int windowId)
        {
            _capture.Unregister(windowId);
            TickPointerCapture(fromOnGui: false);
        }

        internal static void TickPointerCapture(bool fromOnGui = false)
        {
            SyncViewModelSession();

            if (!Singleton<MouseControlState>.InstanceExists())
            {
                if (_capture.ActiveWindowCount > 0)
                    _capture.PruneStale(Time.frameCount);
                return;
            }

            bool blocked = ShouldHideDebugOverlay();
            Vector3 raw = Input.mousePosition;
            Vector2 guiMouse = new Vector2(raw.x, Screen.height - raw.y);

            bool anyMouseDown = Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2);
            bool hotControlActive = fromOnGui && GUIUtility.hotControl != 0;

            _capture.Evaluate(
                guiMouse.x,
                guiMouse.y,
                anyMouseDown,
                hotControlActive,
                blocked,
                Time.frameCount,
                out bool effectiveCapture,
                out bool stateChanged);

            bool drifted = _cachedNoesisView != null && _cachedNoesisView.EnableMouse == effectiveCapture;
            if (stateChanged || drifted)
            {
                ApplyToMouseControlState(effectiveCapture);
            }
        }

        internal static Rect ClampToScreen(
            Rect rect,
            float preferredWidth,
            float preferredHeight,
            float minWidth = 300f,
            float minHeight = 160f)
        {
            var clamped = OverlayLayoutMath.ClampToScreen(
                new OverlayBox(rect.x, rect.y, rect.width, rect.height),
                preferredWidth,
                preferredHeight,
                Screen.width,
                Screen.height,
                minWidth,
                minHeight);
            return new Rect(clamped.X, clamped.Y, clamped.Width, clamped.Height);
        }

        internal static Rect PlaceClearOfF10(
            Rect defaultRect,
            float minWidth = 300f,
            float minHeight = 160f)
        {
            bool f10Visible = DM._showDM && DM._showToolbar;
            var placed = OverlayLayoutMath.PlaceClearOfF10(
                new OverlayBox(defaultRect.x, defaultRect.y, defaultRect.width, defaultRect.height),
                Screen.width,
                Screen.height,
                f10Visible,
                minWidth,
                minHeight);
            return new Rect(placed.X, placed.Y, placed.Width, placed.Height);
        }

        internal static bool DrawTitleBarCloseButton(Rect windowRect)
        {
            SpearBrandIcon.DrawImGuiIcon(new Rect(5f, 3f, 15f, 15f), color: true);
            return GUI.Button(new Rect(windowRect.width - 26f, 2f, 22f, 19f), "X");
        }

        internal static void DragTitleBar(Rect windowRect)
        {
            GUI.DragWindow(new Rect(0f, 0f, Mathf.Max(40f, windowRect.width - 30f), 24f));
        }

        internal static void ApplyBringToFront(int windowId, ref int bringToFrontFrames)
        {
            if (bringToFrontFrames <= 0)
                return;

            GUI.BringWindowToFront(windowId);
            GUI.FocusWindow(windowId);
            if (Event.current != null && Event.current.type == EventType.Repaint)
                bringToFrontFrames--;
        }

        private static void SyncViewModelSession()
        {
            MainGameViewModel? current = Globals._mainGameViewModel;
            if (!ReferenceEquals(current, _lastViewModel))
            {
                _lastViewModel = current;
                _cachedNoesisView = current != null ? current.GetComponent<NoesisView>() : null;
                _capture.ResetAll();
            }
            else if (_lastViewModel != null && _cachedNoesisView == null)
            {
                _cachedNoesisView = _lastViewModel.GetComponent<NoesisView>();
            }
        }

        private static void ApplyToMouseControlState(bool isOverUiWindow)
        {
            if (!Singleton<MouseControlState>.InstanceExists())
                return;

            if (!isOverUiWindow && DM._isMouseOver)
                isOverUiWindow = true;

            _capture.MarkApplied(isOverUiWindow);
            _applyingFromGuard = true;
            try
            {
                Singleton<MouseControlState>.Instance.setMouseIsOverUIWindow(isOverUiWindow);
            }
            finally
            {
                _applyingFromGuard = false;
            }
        }

        private static void ReleaseAllCapture()
        {
            bool wasCaptured = _capture.SpearWantsCapture;
            _capture.ClearWindows();
            if (wasCaptured && Singleton<MouseControlState>.InstanceExists())
            {
                ApplyToMouseControlState(_capture.VanillaWantsCapture);
            }
        }

        private static bool SetMouseIsOverUIWindowPrefix(ref bool isOverUIWindow)
        {
            if (_applyingFromGuard)
                return true;

            SyncViewModelSession();
            _capture.OnVanillaRequest(isOverUIWindow, out bool effectiveCapture, out bool shouldInvokeVanilla);
            isOverUIWindow = effectiveCapture;

            if (!shouldInvokeVanilla && _cachedNoesisView != null && _cachedNoesisView.EnableMouse == !effectiveCapture)
                return false;

            return true;
        }
    }
}
