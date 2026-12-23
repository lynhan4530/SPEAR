#nullable disable
using System.Collections.Generic;
using SeaPower;
using SPEAR.Core;
using SPEAR.Game;
using SPEAR.Game.Chaff;
using SPEAR.Radar.Data;
using SPEAR.Radar.Patches;
using SPEAR.Radar.State;
using UnityEngine;

namespace SPEAR.Radar.UI
{
    internal sealed class RadarDebugOverlay : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.RadarDebug;
        private const float PreferredWidth = 1360f;
        private const float PreferredHeight = 560f;

        private static RadarDebugOverlay _instance;
        private static bool _isOpen;
        private static bool _positioned;
        private static int _bringToFrontFrames;

        internal static bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (_isOpen == value)
                    return;
                _isOpen = value;
                if (_isOpen)
                {
                    if (_instance != null && !_positioned)
                    {
                        _instance._windowRect = SpearOverlayUi.PlaceClearOfF10(
                            new Rect(30f, 90f, PreferredWidth, PreferredHeight),
                            minWidth: 520f,
                            minHeight: 300f);
                        _positioned = true;
                    }
                    _bringToFrontFrames = 2;
                }
                else
                {
                    SpearOverlayUi.UnregisterWindow(WindowId);
                }
            }
        }

        private Rect _windowRect = new Rect(30f, 90f, PreferredWidth, PreferredHeight);
        private Vector2 _scrollPos;
        private readonly List<RadarContactRecord> _contactBuffer = new List<RadarContactRecord>(64);

        internal static void ToggleOpen() => IsOpen = !IsOpen;

        private void Awake()
        {
            _instance = this;
        }

        private void OnDisable()
        {
            SpearOverlayUi.UnregisterWindow(WindowId);
        }

        private void OnDestroy()
        {
            SpearOverlayUi.UnregisterWindow(WindowId);
            if (_instance == this)
                _instance = null;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F6)
                && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                && !Input.GetKey(KeyCode.LeftAlt) && !Input.GetKey(KeyCode.RightAlt))
            {
                ToggleOpen();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen || SpearOverlayUi.ShouldHideDebugOverlay())
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 300f);
            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, "SPEAR Radar Diagnostics (Ctrl+Shift+F6)");
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 300f);
            SpearOverlayUi.ApplyBringToFront(WindowId, ref _bringToFrontFrames);
            SpearOverlayUi.RegisterWindow(WindowId, _windowRect);
        }

        private void DrawWindow(int id)
        {
            if (SpearOverlayUi.DrawTitleBarCloseButton(_windowRect))
            {
                IsOpen = false;
                return;
            }

            GUILayout.BeginArea(new Rect(10f, 24f, _windowRect.width - 20f, _windowRect.height - 32f));
            bool scrollStarted = false;
            try
            {
            EnvironmentSnapshot env = RadarStateManager.CaptureEnvironmentSnapshot(forceRefresh: true);
            GUILayout.Label(
                $"Status: {(RadarPlugin.IsActive ? "Active" : "Inactive")} | " +
                $"SeaState {env.SeaState} (Hs={env.SignificantWaveHeightMeters:F2}m, Tp={env.WavePeriodSeconds:F1}s) | " +
                $"Rain={env.IsRaining} Snow={env.IsSnowing} Fog={env.IsFog} Clouds={env.Clouds} Top={env.CloudTopMeters:F0}m | " +
                $"Catalog: {RadarStateManager.Catalog.BaseCount} | Registered: {RadarStateManager.RegisteredRadarCount}");

            GUILayout.Label(
                $"Look-Down: {RadarStateManager.LookdownEvents} | " +
                $"Notch: {RadarStateManager.DopplerNotchEvents} | " +
                $"Multipath: {RadarStateManager.MultipathEvents} | " +
                $"Wave Shadow: {RadarStateManager.WaveShadowEvents} | " +
                $"Surface Clutter: {RadarStateManager.SurfaceSeaClutterEvents} | " +
                $"Weather: {RadarStateManager.WeatherAttenEvents} | " +
                $"Chaff: {(ChaffCloudRegistry.EnableChaffClutter ? RadarStateManager.ChaffClutterEvents.ToString() : "OFF")} (clouds={ChaffCloudRegistry.PassiveSnapshotCount}) | " +
                $"Scan Loss: {RadarStateManager.ScanLossEvents} | " +
                $"Zenith Blind: {RadarStateManager.ZenithBlindEvents} | " +
                $"FCR Coast: {RadarStateManager.FcrCoastEvents} | Break: {RadarStateManager.FcrBreakEvents} | " +
                $"2D Alt: {RadarStateManager.Altitude2DMaskedEvents} | Tight: {RadarStateManager.FcrTightLockEvents} | DL Cue: {RadarStateManager.DatalinkCueUncertaintyEvents}");

            GUILayout.BeginHorizontal();
            GUILayout.Label($"External Profiles: {RadarExternalProfileLoader.Status}", GUILayout.ExpandWidth(true));
            if (GUILayout.Button("Reload Profiles", GUILayout.Width(130f)))
                RadarExternalProfileLoader.Reload();
            if (GUILayout.Button("Close", GUILayout.Width(80f)))
                IsOpen = false;
            GUILayout.EndHorizontal();

            ObjectBase selected = Singleton<RenderPosition>.InstanceExists()
                ? Singleton<RenderPosition>.Instance.getSelectedObject()
                : null;

            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));
            scrollStarted = true;

            if (selected?._obp?._sensorSystems != null)
            {
                GUILayout.Label($"Selected Unit: {selected.DisplayNameShort} — Equipped Radars:");
                for (int i = 0; i < selected._obp._sensorSystems.Count; i++)
                {
                    if (selected._obp._sensorSystems[i] is SensorSystemRadar ssr && ssr._radar?._rp != null)
                    {
                        RadarProfile p = RadarStateManager.ResolveProfile(ssr);
                        if (!p.IsSlavedIlluminator && RadarPropagationPatch.ShouldBypassRadar(ssr, in p))
                            continue;
                        bool isDir = ssr._type == SensorSystemRadar.RadarType.DirectedSearch;
                        bool obs = ReactionTime.ObserveActive(selected);
                        float scale = obs ? ReactionTime.ScaleFor(selected) : 1f;
                        float sweepSec = RadarAntennaMath.ResolveEffectiveSweepPeriod(in p, isDir, ssr.ScanPeriodSeconds, obs, scale);
                        bool twoSweep = RadarAntennaMath.RequiresTwoSweepConfirm(in p, isDir, obs);
                        GUILayout.BeginHorizontal();
                        GUILayout.Label($"  {Trim(ssr._systemName, 22)}", GUILayout.Width(175f));
                        GUILayout.Label(p.ToShortBadge(), GUILayout.Width(160f));
                        GUILayout.Label($"Topo={p.ToShortTopologyLabel()}", GUILayout.Width(90f));
                        GUILayout.Label(ssr._type == SensorSystemRadar.RadarType.Targeting ? "FCR" : $"Sweep={sweepSec:F1}s/{(twoSweep ? "2h" : "1h")}", GUILayout.Width(115f));
                        GUILayout.Label($"Band={p.Band}", GUILayout.Width(82f));
                        GUILayout.Label($"wl={p.WavelengthMeters:F3}m", GUILayout.Width(86f));
                        GUILayout.Label($"Notch={p.NotchHalfWidthKt:F0}kt", GUILayout.Width(90f));
                        GUILayout.Label($"Coast={p.FcrCoastSeconds:F1}s", GUILayout.Width(80f));
                        GUILayout.Label($"On={ssr.IsOn.Value}", GUILayout.Width(68f));
                        GUILayout.Label($"Src={p.Provenance}", GUILayout.ExpandWidth(true));
                        GUILayout.EndHorizontal();
                    }
                }
            }
            else
            {
                GUILayout.Label("Select a unit to inspect its radar profiles and live per-contact propagation.");
            }

            GUILayout.Space(8f);
            int selectedUid = selected != null ? selected.UniqueID : 0;
            RadarStateManager.CopySelectedContacts(selectedUid, _contactBuffer);
            GUILayout.Label($"Recent Contact Evaluations ({_contactBuffer.Count}):");

            GUILayout.BeginHorizontal();
            GUILayout.Label("Radar", GUILayout.Width(140f));
            GUILayout.Label("Target", GUILayout.Width(165f));
            GUILayout.Label("Domain", GUILayout.Width(76f));
            GUILayout.Label("Dist", GUILayout.Width(48f));
            GUILayout.Label("R0", GUILayout.Width(52f));
            GUILayout.Label("Rjam", GUILayout.Width(52f));
            GUILayout.Label("Clut", GUILayout.Width(44f));
            GUILayout.Label("MP", GUILayout.Width(42f));
            GUILayout.Label("Rain", GUILayout.Width(44f));
            GUILayout.Label("Wave", GUILayout.Width(44f));
            GUILayout.Label("Scan", GUILayout.Width(54f));
            GUILayout.Label("El°", GUILayout.Width(48f));
            GUILayout.Label("Vr(kt)", GUILayout.Width(48f));
            GUILayout.Label("σBrg/Rng", GUILayout.Width(86f));
            GUILayout.Label("Alt", GUILayout.Width(32f));
            GUILayout.Label("Final", GUILayout.Width(52f));
            GUILayout.Label("Flags", GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            for (int i = 0; i < _contactBuffer.Count; i++)
            {
                RadarContactRecord r = _contactBuffer[i];
                string flags = string.Empty;
                if (r.IsNotched) flags += "[NOTCH]";
                if (r.IsWaveShadowed) flags += "[WAVE]";
                if (r.IsFcrCoasting) flags += "[COAST]";
                if (r.IsZenithBlind) flags += "[ZENITH]";
                else if (r.IsForeAftBlind) flags += "[BLIND]";
                else if (r.IsScanLossDegraded) flags += "[SCAN]";
                if (r.IsChaffDegraded)
                {
                    bool hasClut = r.ChaffClutterMult < 0.985f;
                    bool hasAtt = r.ChaffAttenDb > 0.05f;
                    if (hasClut && hasAtt)
                        flags += $"[CHAFF x{r.ChaffClutterMult:F2} -{r.ChaffAttenDb:F1}dB]";
                    else if (hasClut)
                        flags += $"[CHAFF x{r.ChaffClutterMult:F2}]";
                    else if (hasAtt)
                        flags += $"[CHAFF -{r.ChaffAttenDb:F1}dB]";
                    else
                        flags += "[CHAFF]";
                }
                string targetLabel = r.Domain == RadarTargetDomain.Airborne
                    ? $"{Trim(r.TargetName, 12)} ({r.TargetAltFt}ft)"
                    : $"{Trim(r.TargetName, 12)} #{r.TargetUid}";
                string domainLabel = r.Domain switch
                {
                    RadarTargetDomain.SurfaceVessel => "Surface",
                    RadarTargetDomain.SubmarinePeriscope => "Periscope",
                    RadarTargetDomain.LandUnit => "Land",
                    _ => "Airborne"
                };
                string scanLabel = (r.IsZenithBlind || r.IsForeAftBlind) ? "BLIND" : $"{r.ScanMult:F2}";

                GUILayout.BeginHorizontal();
                GUILayout.Label(Trim(r.RadarName, 18), GUILayout.Width(140f));
                GUILayout.Label(targetLabel, GUILayout.Width(165f));
                GUILayout.Label(domainLabel, GUILayout.Width(76f));
                GUILayout.Label($"{r.DistNm:F1}", GUILayout.Width(48f));
                GUILayout.Label($"{r.R0Nm:F1}", GUILayout.Width(52f));
                GUILayout.Label($"{r.RJamNm:F1}", GUILayout.Width(52f));
                GUILayout.Label($"{r.ClutterMult:F2}", GUILayout.Width(44f));
                GUILayout.Label($"{r.MultipathMult:F2}", GUILayout.Width(42f));
                GUILayout.Label($"{r.WeatherMult:F2}", GUILayout.Width(44f));
                GUILayout.Label($"{r.WaveFactor:F2}", GUILayout.Width(44f));
                GUILayout.Label(scanLabel, GUILayout.Width(54f));
                GUILayout.Label($"{r.ElevationDeg:+0;-0;0}°", GUILayout.Width(48f));
                GUILayout.Label($"{r.RadialKt:F0}", GUILayout.Width(48f));
                GUILayout.Label(r.SigmaBrgDeg > 0f ? $"{r.SigmaBrgDeg:F2}°/{r.SigmaRngM:F0}m" : "—", GUILayout.Width(86f));
                GUILayout.Label(r.Domain == RadarTargetDomain.Airborne ? (r.Has3DAltitude ? "3D" : "2D") : "—", GUILayout.Width(32f));
                GUILayout.Label($"{r.FinalNm:F1}", GUILayout.Width(52f));
                GUILayout.Label(flags, GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();
            scrollStarted = false;
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                GUILayout.EndArea();
            }
            SpearOverlayUi.DragTitleBar(_windowRect);
        }

        private static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max);
        }
    }
}
