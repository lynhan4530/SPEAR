using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using DynamicEwMod.UI;
using DynamicIrMod.UI;
using DynamicRcsMod.UI;
using HarmonyLib;
using SeaPower;
using SPEAR.Core;
using SPEAR.Radar.UI;
using SPEAR.Seeker.UI;
using UnityEngine;

namespace SPEAR.Game
{
    public sealed partial class SpearPlugin
    {
        private const int SettingsWindowId = OverlayWindowIds.SpearSettings;
        private const float SettingsWidth = 440f;
        private const float SettingsHeight = 436f;

        private readonly Dictionary<string, string> _pillarStatuses = new Dictionary<string, string>();
        private Harmony? _settingsHarmony;
        private bool _settingsOpen;
        private bool _settingsPositioned;
        private int _settingsBringToFrontFrames;
        private Rect _settingsWindow = new Rect(OverlayLayoutMath.F10ClearX, 55f, SettingsWidth, SettingsHeight);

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
            if (_instance == null)
                return;

            // Row 3 Col 5 in DM.MenuWindow (Col 0..3 vanilla: TF Sensors, Contact Info, Local PTable, TMA).
            // Avoids Row 7 Col 4, which collides with Map Loading on Sea Power stable.
            string label = _instance._settingsOpen ? "   <color=lime>SPEAR</color>" : "   SPEAR";
            var btnRect = new Rect(495f, 120f, 92f, 20f);
            bool clicked = GUI.Button(btnRect, label);
            SpearBrandIcon.DrawImGuiIcon(new Rect(btnRect.x + 8f, btnRect.y + 3f, 14f, 14f), color: true);
            if (clicked)
                _instance.ToggleSettingsOpen();
        }

        private void ToggleSettingsOpen()
        {
            _settingsOpen = !_settingsOpen;
            if (_settingsOpen)
            {
                if (!_settingsPositioned)
                {
                    _settingsWindow = SpearOverlayUi.PlaceClearOfF10(
                        new Rect(OverlayLayoutMath.F10ClearX, 55f, SettingsWidth, SettingsHeight),
                        minWidth: 360f,
                        minHeight: 260f);
                    _settingsPositioned = true;
                }
                _settingsBringToFrontFrames = 2;
            }
            else
            {
                SpearOverlayUi.UnregisterWindow(SettingsWindowId);
            }
        }

        private void Update()
        {
            if (_instance != this)
                return;

            if (Input.GetKeyDown(KeyCode.F8)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
            {
                ToggleSettingsOpen();
            }

            SpearOverlayUi.TickPointerCapture();
        }

        private void LateUpdate()
        {
            if (_instance != this)
                return;

            SpearOverlayUi.TickPointerCapture();
        }

        private void OnGUI()
        {
            if (_instance != this)
                return;

            if (!_settingsOpen || SpearOverlayUi.ShouldHideDebugOverlay())
            {
                SpearOverlayUi.UnregisterWindow(SettingsWindowId);
                return;
            }

            _settingsWindow = SpearOverlayUi.ClampToScreen(_settingsWindow, SettingsWidth, SettingsHeight, 360f, 260f);
            _settingsWindow = GUI.Window(SettingsWindowId, _settingsWindow, DrawSettings, "SPEAR (Ctrl+Shift+F8)");
            _settingsWindow = SpearOverlayUi.ClampToScreen(_settingsWindow, SettingsWidth, SettingsHeight, 360f, 260f);
            SpearOverlayUi.ApplyBringToFront(SettingsWindowId, ref _settingsBringToFrontFrames);
            SpearOverlayUi.RegisterWindow(SettingsWindowId, _settingsWindow);
        }

        private void DrawSettings(int window)
        {
            if (SpearOverlayUi.DrawTitleBarCloseButton(_settingsWindow))
            {
                _settingsOpen = false;
                SpearOverlayUi.UnregisterWindow(SettingsWindowId);
                return;
            }

            GUILayout.BeginArea(new Rect(10f, 26f, _settingsWindow.width - 20f, _settingsWindow.height - 34f));
            try
            {
                GUILayout.Label("Pillar settings for the next game launch");
                GUILayout.Space(4f);
                DrawPillar(_rcsEnabled, DynamicRcsOverlay.ToggleOpen);
                DrawPillar(_irEnabled, DynamicIrOverlay.ToggleOpen);
                DrawPillar(_cecEnabled, SPEAR.CEC.CecDebugOverlay.ToggleOpen);
                DrawPillar(_ewEnabled, EwDebugOverlay.ToggleOpen);
                DrawPillar(_radarEnabled, RadarDebugOverlay.ToggleOpen);
                DrawPillar(_seekerEnabled, SeekerDebugOverlay.ToggleOpen);
                DrawPillarToggleOnly(_gunsEnabled);
                DrawPillarToggleOnly(_cicEnabled);
                DrawPillarToggleOnly(_aiEnabled);
                DrawPillarToggleOnly(_airOpsEnabled);
                GUILayout.Space(4f);
                bool urEnabled = UnitReference.UnitReferencePlugin.IsEnabled;
                bool urNext = GUILayout.Toggle(urEnabled, "Unit Reference & Sensor Info cards");
                if (urNext != urEnabled)
                    UnitReference.UnitReferencePlugin.SetEnabled(urNext);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Close"))
                {
                    _settingsOpen = false;
                    SpearOverlayUi.UnregisterWindow(SettingsWindowId);
                }
            }
            finally
            {
                GUILayout.EndArea();
            }

            SpearOverlayUi.DragTitleBar(_settingsWindow);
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
                SpearOverlayUi.UnregisterWindow(SettingsWindowId);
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
