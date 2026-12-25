using System;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using DynamicEwMod.UI;

namespace EwCalibrationTest
{
    internal static class EwDrawerStateTests
    {
        internal static void RunAll()
        {
            CheckInitialState();
            CheckRailToggleAndSwitch();
            CheckOpenTabAndCloseDrawer();
            CheckPinMultipleAndRedock();
            CheckDockTabAndDockAll();
            CheckSelectionAndDisabledTab();
            CheckWidthClamping();
            CheckAnimationStep();
            CheckPinnedSizesAndMissionReset();
            CheckZeroGc();
            CheckElintSummary();
        }

        private static void CheckInitialState()
        {
            var state = new EwDrawerState();
            Program.Assert(state.DockedTab == null, "Drawer.Init.DockedNull", "Initial DockedTab is null");
            bool allClosed = true;
            foreach (EwDrawerTab tab in new[] { EwDrawerTab.Ew, EwDrawerTab.Profile3D, EwDrawerTab.Elint, EwDrawerTab.Orbit })
            {
                allClosed &= state.GetPlacement(tab) == EwTabPlacement.Closed
                    && !state.IsPinned(tab)
                    && !state.IsTabOpen(tab);
            }
            Program.Assert(allClosed, "Drawer.Init.AllClosed", "All 4 tabs start Closed");

            Program.Assert(
                state.GetDefaultWidth(EwDrawerTab.Ew) == 412f &&
                state.GetDefaultWidth(EwDrawerTab.Profile3D) == 648f &&
                state.GetDefaultWidth(EwDrawerTab.Elint) == 740f &&
                state.GetDefaultWidth(EwDrawerTab.Orbit) == 412f &&
                state.GetMinWidth(EwDrawerTab.Ew) == 380f &&
                state.GetMinWidth(EwDrawerTab.Profile3D) == 520f &&
                state.GetMinWidth(EwDrawerTab.Elint) == 520f &&
                state.GetMinWidth(EwDrawerTab.Orbit) == 380f,
                "Drawer.Widths", "Default and minimum widths match contract");
        }

        private static void CheckRailToggleAndSwitch()
        {
            var state = new EwDrawerState();
            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);
            Program.Assert(
                state.DockedTab == EwDrawerTab.Ew &&
                state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Docked &&
                state.IsTabOpen(EwDrawerTab.Ew),
                "Drawer.ClickOpen", "ClickRailTab(Ew) docks Ew");

            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);
            Program.Assert(
                state.DockedTab == null &&
                state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Closed &&
                !state.IsTabOpen(EwDrawerTab.Ew),
                "Drawer.ClickToggleOff", "Clicking active docked tab closes drawer");

            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);
            state.ClickRailTab(EwDrawerTab.Elint, tabEnabled: true);
            Program.Assert(
                state.DockedTab == EwDrawerTab.Elint &&
                state.GetPlacement(EwDrawerTab.Elint) == EwTabPlacement.Docked &&
                state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Closed,
                "Drawer.ClickSwitch", "Clicking Elint switches DockedTab and closes Ew");
        }

        private static void CheckOpenTabAndCloseDrawer()
        {
            var state = new EwDrawerState();
            state.OpenTab(EwDrawerTab.Ew, tabEnabled: true);
            state.OpenTab(EwDrawerTab.Ew, tabEnabled: true);
            Program.Assert(state.DockedTab == EwDrawerTab.Ew,
                "Drawer.OpenIdempotent", "OpenTab keeps Ew docked instead of toggling closed");

            state.CloseDrawer();
            Program.Assert(state.DockedTab == null && state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Closed,
                "Drawer.CloseDrawer", "CloseDrawer clears DockedTab");
        }

        private static void CheckPinMultipleAndRedock()
        {
            var state = new EwDrawerState();
            state.PinCurrentDrawer();
            Program.Assert(state.DockedTab == null, "Drawer.PinEmptyNoOp", "PinCurrentDrawer on closed drawer is no-op");

            state.ClickRailTab(EwDrawerTab.Profile3D, tabEnabled: true);
            state.PinCurrentDrawer();
            Program.Assert(
                state.DockedTab == null &&
                state.IsPinned(EwDrawerTab.Profile3D) &&
                state.GetPlacement(EwDrawerTab.Profile3D) == EwTabPlacement.Pinned &&
                state.IsTabOpen(EwDrawerTab.Profile3D),
                "Drawer.PinFirst", "PinCurrentDrawer moves Profile3D to Pinned and clears DockedTab");

            state.ClickRailTab(EwDrawerTab.Elint, tabEnabled: true);
            state.PinCurrentDrawer();
            Program.Assert(
                state.DockedTab == null &&
                state.IsPinned(EwDrawerTab.Profile3D) &&
                state.IsPinned(EwDrawerTab.Elint),
                "Drawer.PinMultiple", "Multiple tabs can be Pinned simultaneously");

            state.OpenTab(EwDrawerTab.Profile3D, tabEnabled: true);
            Program.Assert(state.IsPinned(EwDrawerTab.Profile3D) && state.DockedTab == null,
                "Drawer.OpenPinnedStaysPinned", "OpenTab preserves already-pinned tab");

            state.ClickRailTab(EwDrawerTab.Profile3D, tabEnabled: true);
            Program.Assert(
                state.DockedTab == EwDrawerTab.Profile3D &&
                !state.IsPinned(EwDrawerTab.Profile3D) &&
                state.GetPlacement(EwDrawerTab.Profile3D) == EwTabPlacement.Docked &&
                state.IsPinned(EwDrawerTab.Elint),
                "Drawer.ClickPinnedDocks", "Clicking pinned Profile3D docks it without disturbing Elint");
        }

        private static void CheckDockTabAndDockAll()
        {
            var state = new EwDrawerState();
            state.ClickRailTab(EwDrawerTab.Profile3D, tabEnabled: true);
            state.PinCurrentDrawer();
            state.ClickRailTab(EwDrawerTab.Elint, tabEnabled: true);
            state.PinCurrentDrawer();
            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);

            state.DockTab(EwDrawerTab.Elint, openInDrawer: false);
            Program.Assert(
                state.GetPlacement(EwDrawerTab.Elint) == EwTabPlacement.Closed &&
                state.IsPinned(EwDrawerTab.Profile3D) &&
                state.DockedTab == EwDrawerTab.Ew,
                "Drawer.DockTabClosed", "DockTab(Elint, false) closes Elint without disturbing other tabs");

            state.DockTab(EwDrawerTab.Profile3D, openInDrawer: true);
            Program.Assert(
                state.DockedTab == EwDrawerTab.Profile3D &&
                !state.IsPinned(EwDrawerTab.Profile3D) &&
                state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Closed,
                "Drawer.DockTabOpen", "DockTab(Profile3D, true) opens it in drawer");

            state.PinCurrentDrawer();
            state.ClickRailTab(EwDrawerTab.Elint, tabEnabled: true);
            state.PinCurrentDrawer();
            state.DockAll();
            Program.Assert(!state.IsPinned(EwDrawerTab.Profile3D) && !state.IsPinned(EwDrawerTab.Elint),
                "Drawer.DockAll", "DockAll unpins all floating tabs");
        }

        private static void CheckSelectionAndDisabledTab()
        {
            var state = new EwDrawerState();
            state.ClickRailTab(EwDrawerTab.Orbit, tabEnabled: false);
            state.OpenTab(EwDrawerTab.Orbit, tabEnabled: false);
            Program.Assert(state.DockedTab == null && state.GetPlacement(EwDrawerTab.Orbit) == EwTabPlacement.Closed,
                "Drawer.DisabledNoOp", "Disabled Orbit stays Closed on click or OpenTab");

            state.ClickRailTab(EwDrawerTab.Orbit, tabEnabled: true);
            state.OnSelectionChanged(isPlayerAircraft: false);
            Program.Assert(state.DockedTab == null && state.GetPlacement(EwDrawerTab.Orbit) == EwTabPlacement.Closed,
                "Drawer.SelectionClosesDockedOrbit", "Non-aircraft selection auto-closes docked Orbit");

            state.ClickRailTab(EwDrawerTab.Orbit, tabEnabled: true);
            state.PinCurrentDrawer();
            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);
            state.OnSelectionChanged(isPlayerAircraft: false);
            Program.Assert(state.IsPinned(EwDrawerTab.Orbit) && state.DockedTab == EwDrawerTab.Ew,
                "Drawer.SelectionKeepsPinnedOrbitAndEw", "Non-aircraft selection preserves pinned Orbit and docked Ew");
        }

        private static void CheckWidthClamping()
        {
            var state = new EwDrawerState();
            Program.Assert(state.GetTargetDrawerWidth(1920f) == 0f,
                "Drawer.TargetWidthClosed", "Closed drawer targets 0 width");

            state.ClickRailTab(EwDrawerTab.Elint, tabEnabled: true);
            Program.Assert(
                state.GetTargetDrawerWidth(1920f) == 740f &&
                state.GetTargetDrawerWidth(640f) == 590f &&
                state.GetTargetDrawerWidth(30f) == 0f &&
                state.GetTargetDrawerWidth(float.NaN) == 0f,
                "Drawer.TargetWidthClamp", "Elint width respects viewport clamp and never returns negative");
        }

        private static void CheckAnimationStep()
        {
            var state = new EwDrawerState();
            float w = 0f;
            bool monotonic = true;
            for (int i = 0; i < 20; i++)
            {
                float next = state.StepAnimation(w, 412f, 0.016f);
                if (next < w || next > 412f)
                    monotonic = false;
                w = next;
            }
            Program.Assert(monotonic && w == 412f,
                "Drawer.AnimOpen", $"Monotonic open converged to {w:0.##}");

            float snap = state.StepAnimation(411.6f, 412f, 0.001f);
            float instant = state.StepAnimation(0f, 740f, 0.016f, durationSeconds: 0f);
            float zeroDt = state.StepAnimation(120f, 740f, 0f);
            Program.Assert(snap == 412f && instant == 740f && zeroDt == 120f,
                "Drawer.AnimSnapAndEdge", "Snaps within 0.5px or duration<=0; holds on dt<=0");
        }

        private static void CheckPinnedSizesAndMissionReset()
        {
            var state = new EwDrawerState();
            state.SavePinnedSize(EwDrawerTab.Elint, 610f, 480f);
            Program.Assert(
                state.GetPinnedWidth(EwDrawerTab.Elint, 1920f) == 610f &&
                state.GetPinnedHeight(EwDrawerTab.Elint, 1080f) == 480f,
                "Drawer.PinnedSaveRecall", "Session pinned width and height remembered");

            state.SavePinnedSize(EwDrawerTab.Elint, 200f, 100f);
            Program.Assert(
                state.GetPinnedWidth(EwDrawerTab.Elint, 1920f) == 520f &&
                state.GetPinnedHeight(EwDrawerTab.Elint, 1080f) >= 200f,
                "Drawer.PinnedMinClamp", "Pinned size clamped up to minimum");

            state.SavePinnedSize(EwDrawerTab.Elint, 3000f, 2000f);
            Program.Assert(
                state.GetPinnedWidth(EwDrawerTab.Elint, 1920f) == 1896f &&
                state.GetPinnedHeight(EwDrawerTab.Elint, 1080f) == 1056f,
                "Drawer.PinnedViewportClamp", "Pinned size clamped to viewport - 24");

            state.SavePinnedSize(EwDrawerTab.Elint, float.NaN, -5f);
            Program.Assert(
                state.GetPinnedWidth(EwDrawerTab.Elint, 1920f) == 1896f,
                "Drawer.PinnedInvalidIgnored", "Invalid NaN/negative size update ignored");

            state.SavePinnedSize(EwDrawerTab.Ew, 430f, 540f);
            state.ClickRailTab(EwDrawerTab.Profile3D, tabEnabled: true);
            state.PinCurrentDrawer();
            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);
            state.ResetMission();

            Program.Assert(
                state.DockedTab == null &&
                state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Closed &&
                state.GetPlacement(EwDrawerTab.Profile3D) == EwTabPlacement.Closed &&
                state.GetPinnedWidth(EwDrawerTab.Ew, 1920f) == 430f &&
                state.GetPinnedHeight(EwDrawerTab.Ew, 1080f) == 540f,
                "Drawer.ResetMission", "ResetMission closes all tabs while preserving remembered sizes");
        }

        private static void CheckZeroGc()
        {
            var state = new EwDrawerState();
            state.ClickRailTab(EwDrawerTab.Ew, tabEnabled: true);
            float sink = state.StepAnimation(0f, state.GetTargetDrawerWidth(1920f), 0.016f);
            state.OnSelectionChanged(false);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++)
            {
                float target = state.GetTargetDrawerWidth(1920f);
                sink += state.StepAnimation(100f, target, 0.016f);
                if (state.GetPlacement(EwDrawerTab.Ew) == EwTabPlacement.Docked)
                    sink += 1f;
                if (state.IsPinned(EwDrawerTab.Elint))
                    sink += 1f;
                state.OnSelectionChanged((i & 1) == 0);
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
            Program.Assert(alloc == 0 && sink > 0f, "Drawer.ZeroGC", $"allocated={alloc} bytes over 10,000 iterations");
        }

        private static void CheckElintSummary()
        {
            string sNative = EwElintSummary.FormatSummary(
                ReceiverTier.EarlyDigital, 0.75f, 3, 1, 0, 0, 0, hasTrackless: false, hasNativeWarning: true);
            Program.Assert(
                sNative == "Early digital · Look-through 75% · 3 live · 1 LOCK · 0 LAUNCH · Native warning",
                "ElintSummary.EarlyDigitalAndNative", sNative);

            string sNoNativeTrackless = EwElintSummary.FormatSummary(
                ReceiverTier.Wideband, 1.0f, 4, 1, 0, 0, 0, hasTrackless: true, hasNativeWarning: true);
            Program.Assert(
                sNoNativeTrackless == "Wideband · Look-through 100% · 4 live · 1 LOCK · 0 LAUNCH",
                "ElintSummary.SuppressNativeOnTrackless", sNoNativeTrackless);

            string sNoNativeLaunch = EwElintSummary.FormatSummary(
                ReceiverTier.Analog, 0.25f, 2, 0, 1, 0, 0, hasTrackless: false, hasNativeWarning: true);
            Program.Assert(
                sNoNativeLaunch == "Analog · Look-through 25% · 2 live · 0 LOCK · 1 LAUNCH",
                "ElintSummary.SuppressNativeOnLaunch", sNoNativeLaunch);

            string sExtra = EwElintSummary.FormatSummary(
                ReceiverTier.Wideband, 0.9f, 5, 1, 1, 2, 1, hasTrackless: true, hasNativeWarning: true);
            Program.Assert(
                sExtra == "Wideband · Look-through 90% · 5 live · 1 LOCK · 1 LAUNCH · 2 PITBULL · 1 MAWS",
                "ElintSummary.PitbullAndMaws", sExtra);

            string sImplicitTrackless = EwElintSummary.FormatSummary(
                ReceiverTier.Analog, 0.5f, 1, 0, 0, 1, 0, hasTrackless: false, hasNativeWarning: true);
            Program.Assert(
                sImplicitTrackless == "Analog · Look-through 50% · 1 live · 0 LOCK · 0 LAUNCH · 1 PITBULL",
                "ElintSummary.SuppressNativeOnPitbull", sImplicitTrackless);

            Program.Assert(
                EwElintSummary.StrengthBars("Strong") == 4 &&
                EwElintSummary.StrengthBars("Medium") == 3 &&
                EwElintSummary.StrengthBars("Weak") == 2 &&
                EwElintSummary.StrengthBars("—") == 1 &&
                EwElintSummary.StrengthBars(null) == 1 &&
                EwElintSummary.StrengthBars("Unknown") == 1,
                "ElintSummary.StrengthBars", "Strong=4, Medium=3, Weak=2, other=1");

            int live = (int)JournalView.Live;
            int hist = (int)JournalView.History;
            int all = (int)JournalView.All;
            Program.Assert(
                EwElintSummary.ShouldShowRow(true, false, live, false) &&
                !EwElintSummary.ShouldShowRow(false, true, live, false) &&
                EwElintSummary.ShouldShowRow(true, true, live, true) &&
                !EwElintSummary.ShouldShowRow(true, false, live, true) &&
                EwElintSummary.ShouldShowRow(false, false, hist, false) &&
                !EwElintSummary.ShouldShowRow(true, true, hist, false) &&
                EwElintSummary.ShouldShowRow(false, true, hist, true) &&
                !EwElintSummary.ShouldShowRow(false, false, hist, true) &&
                EwElintSummary.ShouldShowRow(true, false, all, false) &&
                EwElintSummary.ShouldShowRow(false, false, all, false) &&
                EwElintSummary.ShouldShowRow(true, true, all, true) &&
                EwElintSummary.ShouldShowRow(false, true, all, true) &&
                !EwElintSummary.ShouldShowRow(true, false, all, true) &&
                !EwElintSummary.ShouldShowRow(false, false, all, true) &&
                !EwElintSummary.ShouldShowRow(true, true, 99, false),
                "ElintSummary.ShouldShowRow", "Live/History/All + alertsOnly filtering accurate");
        }
    }
}
