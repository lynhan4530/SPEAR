using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using DynamicEwMod.UI;
using DynamicIrMod.UI;
using DynamicRcsMod.UI;
using HarmonyLib;
using SeaPower;
using SPEAR.Radar.UI;
using SPEAR.Seeker.UI;
using UnityEngine;

namespace SPEAR.Game
{
    public sealed partial class SpearPlugin
    {
        private const int SettingsWindowId = 8945;
        private readonly Dictionary<string, string> _pillarStatuses = new Dictionary<string, string>();
        private Harmony? _settingsHarmony;
        private bool _settingsOpen;
        private Rect _settingsWindow = new Rect(315f, 100f, 440f, 315f);

        private void InstallSettingsMenu()
        {
            var menu = AccessTools.Method(typeof(DM), "MenuWindow");
            if (menu == null)
                return;

            _settingsHarmony = new Harmony(Id + ".settings");
            _settingsHarmony.Patch(menu, postfix: new HarmonyMethod(typeof(SpearPlugin), nameof(DrawMenuButton)));
        }

        private static void DrawMenuButton()
        {
            if (_instance != null && GUI.Button(new Rect(207f, 295f, 92f, 20f), "SPEAR"))
                _instance._settingsOpen = !_instance._settingsOpen;
        }

        private void OnGUI()
        {
            if (_instance != this)
                return;

            Event current = Event.current;
            if (current.type == EventType.KeyDown && current.control && current.shift && !current.alt)
            {
                if (current.keyCode == KeyCode.F8)
                {
                    _settingsOpen = !_settingsOpen;
                    current.Use();
                }
            }

            if (_settingsOpen)
                _settingsWindow = GUILayout.Window(SettingsWindowId, _settingsWindow, DrawSettings, "SPEAR");
        }

        private void DrawSettings(int window)
        {
            GUILayout.Label("Pillar settings for the next game launch");
            DrawPillar(_rcsEnabled, DynamicRcsOverlay.ToggleOpen);
            DrawPillar(_irEnabled, () => DynamicIrOverlay.IsVisible = !DynamicIrOverlay.IsVisible);
            DrawPillar(_cecEnabled, SPEAR.CEC.CecDebugOverlay.ToggleOpen);
            DrawPillar(_ewEnabled, () => EwDebugOverlay.IsOpen = !EwDebugOverlay.IsOpen);
            DrawPillar(_radarEnabled, RadarDebugOverlay.ToggleOpen);
            DrawPillar(_seekerEnabled, SeekerDebugOverlay.ToggleOpen);
            DrawPillarToggleOnly(_cicEnabled);
            if (GUILayout.Button("Close"))
                _settingsOpen = false;

            GUI.DragWindow();
        }

        private bool IsPillarActive(ConfigEntry<bool> entry) =>
            _pillarStatuses.TryGetValue(entry.Definition.Section, out var status) && status == "Built-in active";

        private void DrawPillar(ConfigEntry<bool> entry, Action toggleDiagnostics)
        {
            string pillar = entry.Definition.Section;
            GUILayout.BeginHorizontal();
            bool enabled = GUILayout.Toggle(entry.Value, pillar, GUILayout.Width(110f));
            if (enabled != entry.Value)
                entry.Value = enabled;

            GUILayout.Label(_pillarStatuses.TryGetValue(pillar, out var status) ? status : "Starting",
                GUILayout.Width(140f));
            if (IsPillarActive(entry) && GUILayout.Button("Diagnostics", GUILayout.Width(95f)))
            {
                toggleDiagnostics();
                _settingsOpen = false;
            }
            GUILayout.EndHorizontal();
        }

        private void DrawPillarToggleOnly(ConfigEntry<bool> entry)
        {
            string pillar = entry.Definition.Section;
            GUILayout.BeginHorizontal();
            bool enabled = GUILayout.Toggle(entry.Value, pillar, GUILayout.Width(110f));
            if (enabled != entry.Value)
                entry.Value = enabled;

            GUILayout.Label(_pillarStatuses.TryGetValue(pillar, out var status) ? status : "Starting",
                GUILayout.Width(140f));
            GUILayout.EndHorizontal();
        }
    }
}
