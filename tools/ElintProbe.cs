using System;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace SeaPowerTestBridge
{
    // Compiled only into the temporary development bridge.
    internal sealed class ElintProbe
    {
        public string Action { get; set; }
        public string Unit { get; set; }
        public ElintProbe() {}

        public object Run()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Static | BindingFlags.Instance;
            var unit = CoreEngineHandlers.FindUnitOrThrow(null, Unit, "ELINT");
            if (!unit.IsPlayerObject) throw new InvalidOperationException("Expected a friendly unit.");
            var panel = Array.Find(AppDomain.CurrentDomain.GetAssemblies(),
                a => a.GetName().Name == "SPEAR.Game").GetType("DynamicEwMod.UI.EwElintWindow", true);
            // HideAndDontSave excludes the persistent UI host from Unity's scene search.
            var host = (GameObject)panel.Assembly.GetType("DynamicEwMod.EwPlugin", true)
                .GetField("_host", flags).GetValue(null);
            var window = host?.GetComponent(panel);
            if (window == null) throw new InvalidOperationException("ELINT component unavailable.");
            FieldInfo Field(string name) => panel.GetField(name, flags) ?? throw new MissingFieldException(name);
            var profile = panel.Assembly.GetType("DynamicEwMod.UI.Ew3DProfileWindow", true).GetField("IsOpen", flags);
            switch (Action)
            {
                case "toggle":
                    panel.GetMethod("Toggle", flags).Invoke(null, new object[] { unit });
                    break;
                case "warnings":
                case "all":
                    Field("_alertsOnly").SetValue(window, Action == "warnings");
                    Field("_next").SetValue(window, 0d);
                    break;
                case "both":
                case "single":
                    profile.SetValue(null, Action == "both");
                    break;
                case "read": break;
                default: throw new ArgumentException("Unknown ELINT action");
            }
            var rect = (Rect)Field("_rect").GetValue(window);
            var profileWindow = Field("ProfileWindow").GetValue(window);
            var other = (Rect)profileWindow.GetType().GetProperty("Bounds", flags).GetValue(profileWindow);
            return new {
                screen = new[] { Screen.width, Screen.height },
                elintBounds = new[] { rect.x, rect.y, rect.width, rect.height },
                profileBounds = new[] { other.x, other.y, other.width, other.height },
                open = (bool)Field("_open").GetValue(null),
                follows = ReferenceEquals(Field("_unit").GetValue(null), unit),
                title = Field("_title").GetValue(window),
                summary = Field("_summary").GetValue(window),
                alertsOnly = Field("_alertsOnly").GetValue(window),
                profileOpen = profile.GetValue(null),
                rows = ((List<string[]>)Field("_rows").GetValue(window)).ToArray(),
                onScreen = rect.x >= 0 && rect.y >= 0 && rect.xMax <= Screen.width && rect.yMax <= Screen.height
            };
        }
    }
}
