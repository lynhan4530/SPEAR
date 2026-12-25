using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace SPEAR.QA
{
    internal sealed class ElintProbe
    {
        public string Action { get; set; }
        public string Unit { get; set; }
        public string Tab { get; set; }
        public ElintProbe() { }

        public object Run()
        {
            const BindingFlags flags = ProbeHelpers.AnyFlags;
            var unit = ProbeHelpers.FindUnitOrThrow(null, Unit, "ELINT");
            if (!unit.IsPlayerObject) throw new InvalidOperationException("Expected a friendly unit.");
            Assembly game = ProbeHelpers.FindSpearGameAssembly()
                ?? throw new InvalidOperationException("SPEAR.Game assembly is not loaded.");

            var shell = game.GetType("DynamicEwMod.UI.EwDrawerShell", false)
                ?? throw new InvalidOperationException("EwDrawerShell is unavailable.");
            var tabEnum = game.GetType("DynamicEwMod.UI.EwDrawerTab", false)
                ?? throw new InvalidOperationException("EwDrawerTab is unavailable.");
            var slots = shell.GetField("_slots", flags)?.GetValue(null) as Array;
            var state = shell.GetField("_state", flags)?.GetValue(null);
            if (slots == null || slots.Length < 3 || state == null)
                throw new InvalidOperationException("ELINT drawer shell state is unavailable.");

            object elintTab = Enum.ToObject(tabEnum, 2);   // EwDrawerTab.Elint
            object profileTab = Enum.ToObject(tabEnum, 1); // EwDrawerTab.Profile3D
            object elintSlot = slots.GetValue(2);
            object profileSlot = slots.GetValue(1);
            object elintView = ProbeHelpers.GetMember(elintSlot, "View")
                ?? throw new InvalidOperationException("ELINT drawer view is unavailable.");
            object profileView = ProbeHelpers.GetMember(profileSlot, "View");

            var stateType = state.GetType();
            bool IsTabOpen(object tab) => (bool)stateType.GetMethod("IsTabOpen", flags).Invoke(state, new[] { tab });
            bool IsPinned(object tab) => (bool)stateType.GetMethod("IsPinned", flags).Invoke(state, new[] { tab });
            void OpenTab(object tab, ObjectBase target) =>
                shell.GetMethod("OpenTab", flags).Invoke(null, new object[] { tab, target });
            void PinTab(object tab) =>
                shell.GetMethod("PinTab", flags).Invoke(null, new[] { tab });
            void DockTab(object tab, bool openInDrawer) =>
                shell.GetMethod("DockTab", flags).Invoke(null, new object[] { tab, openInDrawer });

            switch (Action)
            {
                case "toggle":
                    if (IsTabOpen(elintTab))
                    {
                        if (IsPinned(elintTab))
                            DockTab(elintTab, false);
                        else
                            shell.GetMethod("OnDrawerCloseClick", flags).Invoke(null, null);
                    }
                    else
                    {
                        OpenTab(elintTab, unit);
                    }
                    break;
                case "warnings":
                case "all":
                    var elintType = elintView.GetType();
                    elintType.GetField("_alertsOnly", flags)?.SetValue(elintView, Action == "warnings");
                    elintType.GetField("_forceRefresh", flags)?.SetValue(elintView, true);
                    elintType.GetMethod("Refresh", flags)?.Invoke(elintView, new object[] { unit, true });
                    break;
                case "both":
                    OpenTab(elintTab, unit);
                    if (profileView != null && !IsPinned(profileTab))
                    {
                        OpenTab(profileTab, unit);
                        PinTab(profileTab);
                        OpenTab(elintTab, unit);
                    }
                    break;
                case "single":
                    if (IsPinned(profileTab))
                        DockTab(profileTab, false);
                    else if (Equals(ProbeHelpers.GetMember(state, "DockedTab"), profileTab))
                        OpenTab(elintTab, unit);
                    break;
                case "open_tab":
                {
                    object targetTab = Enum.Parse(tabEnum, Tab ?? "Ew", ignoreCase: true);
                    OpenTab(targetTab, unit);
                    break;
                }
                case "pin_tab":
                {
                    object targetTab = Enum.Parse(tabEnum, Tab ?? "Profile3D", ignoreCase: true);
                    OpenTab(targetTab, unit);
                    PinTab(targetTab);
                    break;
                }
                case "close_drawer":
                    shell.GetMethod("OnDrawerCloseClick", flags).Invoke(null, null);
                    break;
                case "read":
                    break;
                default:
                    throw new ArgumentException("Unknown ELINT action");
            }

            object drawerBorder = shell.GetField("_drawerBorder", flags)?.GetValue(null);
            object dockedTab = ProbeHelpers.GetMember(state, "DockedTab");
            var elintRect = ReadBounds(elintSlot, Equals(dockedTab, elintTab), drawerBorder);
            var profileRect = ReadBounds(profileSlot, Equals(dockedTab, profileTab), drawerBorder);
            var rows = ReadRows(elintView);

            return new
            {
                screen = new[] { Screen.width, Screen.height },
                elintBounds = new[] { elintRect.x, elintRect.y, elintRect.width, elintRect.height },
                profileBounds = new[] { profileRect.x, profileRect.y, profileRect.width, profileRect.height },
                open = IsTabOpen(elintTab),
                follows = ReferenceEquals(ProbeHelpers.GetMember(elintView, "_lastUnit"), unit),
                title = ProbeHelpers.GetString(elintSlot, "Title"),
                summary = ProbeHelpers.GetString(ProbeHelpers.GetMember(elintView, "_summaryPillText"), "Text"),
                alertsOnly = ProbeHelpers.GetBool(elintView, "_alertsOnly"),
                profileOpen = IsTabOpen(profileTab),
                rows,
                onScreen = elintRect.width > 0f && elintRect.height > 0f &&
                           elintRect.x >= 0f && elintRect.y >= 0f &&
                           elintRect.xMax <= Screen.width && elintRect.yMax <= Screen.height
            };
        }

        private static Rect ReadBounds(object slot, bool isDocked, object drawerBorder)
        {
            object pinnedWin = ProbeHelpers.GetMember(slot, "PinnedWindow");
            if (pinnedWin != null && !ProbeHelpers.GetBool(pinnedWin, "IsDisposed"))
            {
                float w = ReadExtent(pinnedWin, "ActualWidth", "Width");
                float h = ReadExtent(pinnedWin, "ActualHeight", "Height");
                float x = ProbeHelpers.GetFloat(pinnedWin, "X");
                float y = ProbeHelpers.GetFloat(pinnedWin, "Y");
                return new Rect(x, y, w, h);
            }

            if (isDocked && drawerBorder != null && !ProbeHelpers.GetBool(drawerBorder, "IsDisposed"))
            {
                float w = ReadExtent(drawerBorder, "ActualWidth", "Width");
                float h = ReadExtent(drawerBorder, "ActualHeight", "Height");
                float x = Mathf.Max(0f, Screen.width - 34f - w);
                return new Rect(x, 44f, w, h);
            }

            return new Rect(0f, 0f, 0f, 0f);
        }

        private static float ReadExtent(object element, string actualName, string fallbackName)
        {
            float actual = ProbeHelpers.GetFloat(element, actualName);
            return actual > 1f && !float.IsNaN(actual) && !float.IsInfinity(actual)
                ? actual
                : ProbeHelpers.GetFloat(element, fallbackName);
        }

        private static string[][] ReadRows(object elintView)
        {
            if (!(ProbeHelpers.GetMember(elintView, "_entries") is IList entries))
                return Array.Empty<string[]>();

            var result = new List<string[]>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                object entry = entries[i];
                if (entry == null) continue;
                result.Add(new[]
                {
                    ProbeHelpers.GetString(entry, "Emitter"),
                    ProbeHelpers.GetString(entry, "IdText"),
                    ProbeHelpers.GetString(entry, "Bearing"),
                    ProbeHelpers.GetString(entry, "Band"),
                    ProbeHelpers.GetString(entry, "State"),
                    ProbeHelpers.GetString(entry, "Strength"),
                    ProbeHelpers.GetBool(entry, "SharedFix") ? "FIX" : "BRG",
                    ProbeHelpers.GetString(entry, "SubLine")
                });
            }
            return result.ToArray();
        }
    }
}
