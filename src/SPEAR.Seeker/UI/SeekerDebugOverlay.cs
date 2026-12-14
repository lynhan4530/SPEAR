#nullable disable
using System.Collections.Generic;
using SPEAR.Core;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.UI
{
    internal sealed class SeekerDebugOverlay : MonoBehaviour
    {
        private const int WindowId = 8946;
        internal static bool IsOpen;

        private Rect _windowRect = new Rect(60f, 90f, 760f, 430f);
        private Vector2 _scrollPos;
        private readonly List<SeekerTelemetryRecord> _activeBuffer = new List<SeekerTelemetryRecord>(32);

        internal static void ToggleOpen() => IsOpen = !IsOpen;

        private void OnGUI()
        {
            Event current = Event.current;
            if (current != null && current.type == EventType.KeyDown &&
                current.control && current.shift && !current.alt &&
                current.keyCode == KeyCode.F7)
            {
                IsOpen = !IsOpen;
                current.Use();
            }

            if (!IsOpen)
                return;

            _windowRect = GUILayout.Window(WindowId, _windowRect, DrawWindow, "SPEAR Seeker Diagnostics (Ctrl+Shift+F7)");
        }

        private void DrawWindow(int id)
        {
            EnvironmentSnapshot env = SeekerStateManager.LastEnvironment;
            GUILayout.Label(
                $"Status: {(SeekerPlugin.IsActive ? "Active" : "Inactive")} | " +
                $"SeaState {env.SeaState} (Hs={env.SignificantWaveHeightMeters:F2}m, sigma={env.WaveRmsHeightMeters:F2}m, Tp={env.WavePeriodSeconds:F1}s) | " +
                $"Clouds: {env.Clouds} | Classified RF: {SeekerStateManager.TotalClassifiedCount}");

            GUILayout.Label(
                $"Active RF: {SeekerStateManager.ActiveTrackedCount} | " +
                $"Look-Down: {SeekerStateManager.LookdownEvents} | " +
                $"Notch: {SeekerStateManager.DopplerNotchEvents} | " +
                $"Multipath: {SeekerStateManager.MultipathEvents} | " +
                $"Wave Shadow: {SeekerStateManager.WaveShadowEvents} | " +
                $"LowAlt Replaced: {SeekerStateManager.StaticLowAltReplacements}");

            GUILayout.BeginHorizontal();
            DrawToggle(SeekerConfig.EnableLookdownAndDopplerEntry, "Look-Down/Doppler");
            DrawToggle(SeekerConfig.EnableSeaSkimmerMultipathEntry, "Multipath");
            DrawToggle(SeekerConfig.EnableWaveShadowingEntry, "Wave Shadow");
            DrawToggle(SeekerConfig.ReplaceStaticLowAltPenaltyEntry, "Replace Static LowAlt");
            DrawToggle(SeekerConfig.EnableNativeSeekerUiBadgesEntry, "Native Badges");
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            SeekerStateManager.CopyActiveRecords(_activeBuffer);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Missile", GUILayout.Width(130f));
            GUILayout.Label("Mode/Tier", GUILayout.Width(95f));
            GUILayout.Label("Target", GUILayout.Width(105f));
            GUILayout.Label("Rng/Alt", GUILayout.Width(95f));
            GUILayout.Label("LD/Notch", GUILayout.Width(105f));
            GUILayout.Label("MP/Glint", GUILayout.Width(105f));
            GUILayout.Label("Retain", GUILayout.Width(75f));
            GUILayout.EndHorizontal();

            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.Height(250f));
            if (_activeBuffer.Count == 0)
            {
                GUILayout.Label("No active RF missiles currently tracked against airborne targets.");
            }
            else
            {
                for (int i = 0; i < _activeBuffer.Count; i++)
                {
                    SeekerTelemetryRecord rec = _activeBuffer[i];
                    var eval = rec.LastEval;
                    string ldText = eval.Lookdown.IsNotched
                        ? $"NOTCH {eval.Lookdown.RadialVelocityKt:F0}kt"
                        : (eval.Lookdown.InLookdown ? $"LD x{eval.Lookdown.RangeMultiplier:F2}" : "Look-Up");
                    string mpText = rec.ActiveLockBlocked
                        ? "WAVE SHADOW"
                        : (eval.Multipath.IsMultipathDegraded
                            ? $"x{eval.Multipath.SignalFadeMultiplier:F2} {eval.Multipath.ElevationGlintMeters:F1}m"
                            : "Clear");

                    GUILayout.BeginHorizontal();
                    GUILayout.Label(rec.AmmoName, GUILayout.Width(130f));
                    GUILayout.Label($"{rec.GuidanceLabel}/{RfSeekerProfile.ToShortBadge(rec.Profile.Generation)}", GUILayout.Width(95f));
                    GUILayout.Label(rec.TargetName, GUILayout.Width(105f));
                    GUILayout.Label($"{rec.SlantRangeNm:F1}nm/{rec.TargetAltMeters:F0}m", GUILayout.Width(95f));
                    GUILayout.Label(ldText, GUILayout.Width(105f));
                    GUILayout.Label(mpText, GUILayout.Width(105f));
                    GUILayout.Label($"{eval.EffectiveHitRetention * 100f:F0}%", GUILayout.Width(75f));
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset Counters", GUILayout.Width(120f)))
                SeekerStateManager.ClearAll();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(80f)))
                IsOpen = false;
            GUILayout.EndHorizontal();

            GUI.DragWindow();
        }

        private static void DrawToggle(BepInEx.Configuration.ConfigEntry<bool> entry, string label)
        {
            if (entry == null) return;
            bool next = GUILayout.Toggle(entry.Value, label);
            if (next != entry.Value)
                entry.Value = next;
        }
    }
}
