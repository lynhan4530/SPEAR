#nullable disable
using System.Collections.Generic;
using SPEAR.Core;
using SPEAR.Game;
using SPEAR.Game.Chaff;
using SPEAR.Seeker.Data;
using SPEAR.Seeker.State;
using UnityEngine;

namespace SPEAR.Seeker.UI
{
    internal sealed class SeekerDebugOverlay : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.SeekerDebug;
        private const float PreferredWidth = 1160f;
        private const float PreferredHeight = 640f;

        private static SeekerDebugOverlay _instance;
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
                            new Rect(40f, 80f, PreferredWidth, PreferredHeight),
                            minWidth: 520f,
                            minHeight: 320f);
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

        private Rect _windowRect = new Rect(40f, 80f, PreferredWidth, PreferredHeight);
        private Vector2 _scrollPos;
        private readonly List<SeekerTelemetryRecord> _activeBuffer = new List<SeekerTelemetryRecord>(32);
        private readonly List<SeekerStateManager.IrMissileRecord> _activeIrBuffer = new List<SeekerStateManager.IrMissileRecord>(32);
        private readonly List<SeekerStateManager.OpticalWeaponRecord> _activeOpticalBuffer = new List<SeekerStateManager.OpticalWeaponRecord>(32);
        private readonly List<SeekerStateManager.WaveHazardRecord> _activeWaveBuffer = new List<SeekerStateManager.WaveHazardRecord>(32);
        private readonly List<SeekerStateManager.LandAttackNavRecord> _activeLandNavBuffer = new List<SeekerStateManager.LandAttackNavRecord>(16);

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
            if (Input.GetKeyDown(KeyCode.F7)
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

            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 320f);
            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, "SPEAR Seeker Diagnostics (Ctrl+Shift+F7)");
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 520f, 320f);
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
                _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));
                scrollStarted = true;
            EnvironmentSnapshot env = SeekerStateManager.CaptureEnvironmentSnapshot(forceRefresh: true);
            GUILayout.Label(
                $"Status: {(SeekerPlugin.IsActive ? "Active" : "Inactive")} | " +
                $"SeaState {env.SeaState} (Hs={env.SignificantWaveHeightMeters:F2}m, Tp={env.WavePeriodSeconds:F1}s) | " +
                $"Wind: {env.WindSpeedKnots:F0}kt | Clouds: {env.Clouds} | Classified RF: {SeekerStateManager.TotalClassifiedCount}");

            GUILayout.Label(
                $"Active RF: {SeekerStateManager.ActiveTrackedCount} | " +
                $"Look-Down: {SeekerStateManager.LookdownEvents} | " +
                $"Notch: {SeekerStateManager.DopplerNotchEvents} | " +
                $"Multipath: {SeekerStateManager.MultipathEvents} | " +
                $"Wave Shadow: {SeekerStateManager.WaveShadowEvents} | " +
                $"LowAlt Replaced: {SeekerStateManager.StaticLowAltReplacements}");

            GUILayout.Label(
                $"Kinematics & Salvo — Gimbal Lim: {SeekerStateManager.GimbalLimitEvents} | " +
                $"AESA Scan Loss: {SeekerStateManager.AesaScanLossEvents} | " +
                $"INS Coast: {SeekerStateManager.InsCoastEvents} | " +
                $"DL Cue: {SeekerStateManager.DatalinkCueEvents} | " +
                $"Reacq: {SeekerStateManager.ReacquireSuccessEvents} | " +
                $"BOL/Swarm Gate: {SeekerStateManager.BolGateEvents}");

            GUILayout.Label(
                $"Physical Chaff — Active Clouds: {ChaffCloudManager.ActiveCloudCount} (passive={ChaffCloudRegistry.PassiveSnapshotCount}) | " +
                $"Chaff Cap: {SeekerStateManager.ChaffCaptureEvents} | " +
                $"RF Decoy Cap: {SeekerStateManager.ActiveRepeaterCaptureEvents} | " +
                $"EW+Chaff: {SeekerStateManager.EwAssistedChaffEvents} | " +
                $"Centroid Pull: {SeekerStateManager.CentroidPullEvents} | " +
                $"ACB Norm: {SeekerStateManager.NormalizedAntiChaffCount}");

            GUILayout.Label(
                $"IR / IIR — Tracked: {SeekerStateManager.ActiveIrTrackedCount} | " +
                $"Flares: {SeekerStateManager.FlareCaptureEvents} | " +
                $"Ship Decoys: {SeekerStateManager.AsuwDecoyCaptureEvents} | " +
                $"Centroid: {SeekerStateManager.IrCentroidPullEvents} | " +
                $"DIRCM: {SeekerStateManager.DircmBreakEvents} | " +
                $"Sun: {SeekerStateManager.SunSpoofEvents} | " +
                $"AntiCM Norm: {SeekerStateManager.IrNormalizedAntiCmCount} | " +
                $"Excluded: {SeekerStateManager.IrExcludedNonThermalCount}");

            GUILayout.Label(
                $"Optical / Laser & TV — Tracked: {SeekerStateManager.ActiveOpticalTrackedCount} | " +
                $"Laser Cloud: {SeekerStateManager.LaserCloudBlockedEvents} | " +
                $"Laser Wx: {SeekerStateManager.LaserWeatherBlockedEvents} | " +
                $"Masked: {SeekerStateManager.LaserPodMaskedEvents} | " +
                $"Day-Only: {SeekerStateManager.LaserDayOnlyBlockedEvents} (Aud {SeekerStateManager.LaserDayOnlyPodAuditedCount}) | " +
                $"TV Cloud: {SeekerStateManager.TvCloudBlockedEvents} | " +
                $"Glare: {SeekerStateManager.TvSunGlareEvents} | " +
                $"LowCtrl: {SeekerStateManager.TvLowContrastEvents} | " +
                $"Gimbal: {SeekerStateManager.OpticalGimbalLimitEvents} | " +
                $"Coast: {SeekerStateManager.OpticalCoastEvents} | " +
                $"Reacq: {SeekerStateManager.OpticalReacquireEvents}");

            GUILayout.Label(
                $"Wave-Crest Risk — Active: {SeekerStateManager.ActiveWaveHazardCount} | " +
                $"At Risk: {SeekerStateManager.WaveCrestRiskEvents} | " +
                $"Strikes: {SeekerStateManager.WaveCrestStrikeEvents} | " +
                $"RADALT Lifts: {SeekerStateManager.AdaptiveRadaltLiftEvents}");

            GUILayout.Label(
                $"Land-Attack Nav — Active: {SeekerStateManager.ActiveLandNavCount} | " +
                $"GNSS Jam: {SeekerStateManager.GnssJammedEvents} | " +
                $"TERCOM Fix: {SeekerStateManager.TercomFixEvents} (Flat: {SeekerStateManager.TercomFlatDeniedEvents}) | " +
                $"DSMAC Lock: {SeekerStateManager.DsmacLockEvents} (Wx: {SeekerStateManager.DsmacWeatherDegradedEvents})");

            GUILayout.BeginHorizontal();
            GUILayout.Label(SeekerExternalProfileLoader.Status);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Reload Profiles", GUILayout.Width(120f)))
                SeekerExternalProfileLoader.Reload();
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            DrawToggle(SeekerConfig.EnableNativeSeekerUiBadgesEntry, "Native Badges");
            DrawToggle(SeekerConfig.VerboseLoggingEntry, "Verbose Logging");
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            SeekerStateManager.CopyActiveRecords(_activeBuffer);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Missile", GUILayout.Width(125f));
            GUILayout.Label("Mode/Tier", GUILayout.Width(120f));
            GUILayout.Label("Gimbal/IMU", GUILayout.Width(120f));
            GUILayout.Label("Kin/State", GUILayout.Width(125f));
            GUILayout.Label("Target", GUILayout.Width(100f));
            GUILayout.Label("Rng/Alt", GUILayout.Width(90f));
            GUILayout.Label("LD/Notch", GUILayout.Width(135f));
            GUILayout.Label("MP/Glint", GUILayout.Width(145f));
            GUILayout.Label("Retain", GUILayout.Width(65f));
            GUILayout.EndHorizontal();

            if (_activeBuffer.Count == 0)
            {
                GUILayout.Label("No active RF missiles currently tracked.");
            }
            else
            {
                for (int i = 0; i < _activeBuffer.Count; i++)
                {
                    SeekerTelemetryRecord rec = _activeBuffer[i];
                    var eval = rec.LastEval;
                    float notchGateKt = rec.Profile.NotchHalfWidthKt;
                    float liveVrKt = rec.LastEvalTime > 0.0 && eval.Lookdown.RadialVelocityKt > 0.01f
                        ? eval.Lookdown.RadialVelocityKt
                        : rec.LiveRadialVelocityKt;
                    string ldText;
                    if (eval.Lookdown.IsNotched)
                    {
                        ldText = notchGateKt > 0.1f
                            ? $"NOTCH {liveVrKt:F0}/{notchGateKt:F0}kt"
                            : $"NOTCH {liveVrKt:F0}kt";
                    }
                    else if (rec.TargetIsAirborne && rec.Profile.HasDoppler && notchGateKt > 0.1f)
                    {
                        if (eval.Lookdown.InLookdown)
                            ldText = $"LD x{eval.Lookdown.RangeMultiplier:F2} {liveVrKt:F0}/{notchGateKt:F0}kt";
                        else if (liveVrKt <= notchGateKt)
                            ldText = $"BEAM {liveVrKt:F0}/{notchGateKt:F0}kt";
                        else
                            ldText = $"Up {liveVrKt:F0}/{notchGateKt:F0}kt";
                    }
                    else
                    {
                        ldText = eval.Lookdown.InLookdown
                            ? $"LD x{eval.Lookdown.RangeMultiplier:F2}"
                            : "Look-Up";
                    }
                    string mpText = rec.ActiveLockBlocked
                        ? "WAVE SHADOW"
                        : (eval.Multipath.IsMultipathDegraded
                            ? $"x{eval.Multipath.SignalFadeMultiplier:F2} {eval.Multipath.ElevationGlintMeters:F1}m"
                            : "Clear");
                    if (rec.IllumChaffAttenDb > 0.05f)
                        mpText = mpText == "Clear"
                            ? $"Illum -{rec.IllumChaffAttenDb:F1}dB"
                            : $"{mpText} -{rec.IllumChaffAttenDb:F1}dB";

                    string kinText;
                    if (rec.BallisticAbortActive)
                        kinText = "BALLISTIC";
                    else if (rec.LockedCountermeasureActive)
                        kinText = rec.LockedCountermeasureEwAssisted
                            ? "JAM+CHAFF"
                            : (rec.LockedCountermeasureIsRepeater ? "DECOY" : "CHAFF");
                    else if (rec.CentroidActive)
                        kinText = "CENTROID";
                    else if (rec.IsEwJammed)
                        kinText = $"EW JAM {rec.LastOffBoresightDeg:F0}°";
                    else if (rec.IsGimbalLimited)
                        kinText = $"GIMBAL {rec.LastOffBoresightDeg:F0}°";
                    else if (rec.Coast.IsCoasting && rec.Coast.DatalinkCued)
                        kinText = "DL CUE";
                    else if (rec.Coast.IsCoasting)
                        kinText = $"COAST {rec.Coast.LastCoastElapsedSec:F1}s";
                    else if (!rec.IsSeekerActive)
                        kinText = rec.Coast.MidCourseFrozen ? "MC INS" : "MIDCOURSE";
                    else if (rec.Profile.Antenna == AntennaKind.ElectronicallySteered && rec.LastAesaScanLossMult < 0.99f)
                        kinText = $"AESA x{rec.LastAesaScanLossMult:F2}";
                    else if (rec.BolGateApplied)
                        kinText = rec.Profile.HasCollaborativeSwarm ? "SWARM" : $"BOL #{rec.SalvoSlotIndex % 5}";
                    else
                        kinText = $"OffBore {rec.LastOffBoresightDeg:F0}°";

                    string gimbalImuText =
                        $"±{rec.Profile.EffectiveGimbalHalfDeg:F0}°{SeekerStateManager.ShortSourceLabel(rec.Profile.GimbalProvenance)}/{SeekerStateManager.ShortSourceLabel(rec.Profile.ImuProvenance)}";

                    GUILayout.BeginHorizontal();
                    GUILayout.Label(rec.AmmoName, GUILayout.Width(125f));
                    GUILayout.Label($"{rec.GuidanceLabel}/{RfSeekerProfile.ToShortBadge(in rec.Profile)}", GUILayout.Width(120f));
                    GUILayout.Label(gimbalImuText, GUILayout.Width(120f));
                    GUILayout.Label(kinText, GUILayout.Width(125f));
                    GUILayout.Label(rec.TargetName, GUILayout.Width(100f));
                    GUILayout.Label($"{rec.SlantRangeNm:F1}nm/{rec.TargetAltMeters:F0}m", GUILayout.Width(90f));
                    GUILayout.Label(ldText, GUILayout.Width(135f));
                    GUILayout.Label(mpText, GUILayout.Width(145f));
                    GUILayout.Label($"{(eval.EffectiveHitRetention > 0f ? eval.EffectiveHitRetention : 1f) * 100f:F0}%", GUILayout.Width(65f));
                    GUILayout.EndHorizontal();
                }
            }

            SeekerStateManager.CopyActiveIrRecords(_activeIrBuffer);
            GUILayout.Space(4f);
            GUILayout.Label($"Active IR / IIR Seekers ({_activeIrBuffer.Count}):");
            GUILayout.BeginHorizontal();
            GUILayout.Label("Missile", GUILayout.Width(130f));
            GUILayout.Label("Gen/Role", GUILayout.Width(115f));
            GUILayout.Label("Band", GUILayout.Width(85f));
            GUILayout.Label("State/CM", GUILayout.Width(135f));
            GUILayout.Label("Target", GUILayout.Width(110f));
            GUILayout.Label("DIRCM", GUILayout.Width(120f));
            GUILayout.Label("Sun°", GUILayout.Width(75f));
            GUILayout.Label("Wx/Sea", GUILayout.Width(105f));
            GUILayout.Label("Rng/OffB", GUILayout.Width(105f));
            GUILayout.EndHorizontal();

            if (_activeIrBuffer.Count == 0)
            {
                GUILayout.Label("No active IR/IIR missiles currently tracked.");
            }
            else
            {
                for (int i = 0; i < _activeIrBuffer.Count; i++)
                {
                    var ir = _activeIrBuffer[i];
                    string stateTxt;
                    if (ir.Profile.IsExcludedNonThermal) stateTxt = "EXCLUDED";
                    else if (ir.IsDircmBroken) stateTxt = "DIRCM BREAK";
                    else if (ir.IsChasingSun) stateTxt = "SUN LOCK";
                    else if (ir.DecoyCaptured) stateTxt = ir.DecoyIsShip ? "IR DECOY" : "FLARE";
                    else if (ir.CentroidActive) stateTxt = $"CENT {ir.CentroidWeight * 100f:F0}%";
                    else if (ir.GimbalLimited) stateTxt = "GIMBAL LIM";
                    else if (ir.Coast.IsCoasting) stateTxt = $"INS {ir.Coast.LastCoastElapsedSec:F1}s";
                    else if (ir.BallisticCoastActive) stateTxt = "BALLISTIC";
                    else stateTxt = "TRACK";

                    string dircmTxt = string.IsNullOrEmpty(ir.ActiveDircmSuite)
                        ? "-"
                        : (ir.DircmSaturated ? "SATURATED" : $"{ir.DircmProgress * 100f:F0}%");
                    string sunTxt = ir.Profile.SunCaptureConeDeg <= 0.01f
                        ? "Immune"
                        : $"{ir.LastSunOffLookDeg:F0}°";
                    string wxTxt = ir.UsingPassiveRfMode
                        ? "ESM"
                        : $"w{ir.WeatherFactor:F2}/s{ir.SeaClutterFactor:F2}";

                    GUILayout.BeginHorizontal();
                    GUILayout.Label(ir.AmmoName, GUILayout.Width(130f));
                    GUILayout.Label(IrSeekerProfile.ToShortBadge(in ir.Profile), GUILayout.Width(115f));
                    GUILayout.Label(IrSeekerProfile.ToBandLabel(in ir.Profile), GUILayout.Width(85f));
                    GUILayout.Label(stateTxt, GUILayout.Width(135f));
                    GUILayout.Label(ir.TargetName, GUILayout.Width(110f));
                    GUILayout.Label(dircmTxt, GUILayout.Width(120f));
                    GUILayout.Label(sunTxt, GUILayout.Width(75f));
                    GUILayout.Label(wxTxt, GUILayout.Width(105f));
                    GUILayout.Label($"{ir.SlantRangeNm:F1}nm/{ir.OffBoresightDeg:F0}°", GUILayout.Width(105f));
                    GUILayout.EndHorizontal();
                }
            }

            SeekerStateManager.CopyActiveOpticalRecords(_activeOpticalBuffer);
            GUILayout.Space(4f);
            GUILayout.Label($"Active Optical / Laser Seekers ({_activeOpticalBuffer.Count}):");
            if (_activeOpticalBuffer.Count == 0)
            {
                GUILayout.Label("No active optical/laser seekers currently tracked.");
            }
            else
            {
                for (int i = 0; i < _activeOpticalBuffer.Count; i++)
                {
                    var opt = _activeOpticalBuffer[i];
                    string state = opt.Coasting
                        ? "COASTING"
                        : (opt.LastBlocked ? "BLOCKED" : "LOCKED");
                    string badge = OpticalSeekerPhysicsMath.FormatStatusBadge(opt.Flags).Trim();
                    string sunInfo = opt.HasSunTelemetry
                        ? $" | sun={opt.LastSunAngleDeg:F0}° glint={opt.LastGlintAngleDeg:F0}° light={opt.LastSunlight:F2}"
                        : string.Empty;
                    GUILayout.Label(
                        $"{opt.AmmoName} ({OpticalSeekerProfile.ToShortBadge(in opt.Profile)}) | " +
                        $"Src: {opt.SourceName} -> {opt.TargetName} | " +
                        $"{opt.SlantRangeNm:F1}nm OffB {opt.OffBoresightDeg:F0}° | T={opt.Transmittance:F2}{sunInfo} | {state} {badge}");
                }
            }

            SeekerStateManager.CopyActiveWaveHazardRecords(_activeWaveBuffer);
            if (_activeWaveBuffer.Count > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label($"Active Sea-Skimmers ({_activeWaveBuffer.Count}):");
                for (int i = 0; i < _activeWaveBuffer.Count; i++)
                {
                    var w = _activeWaveBuffer[i];
                    GUILayout.Label(
                        $"{w.AmmoName} ({w.RadaltTier}) | Alt {w.LastAltMeters:F1}m | " +
                        $"Hs {w.LastEval.SignificantWaveHeightMeters:F2}m | P10s={w.LastEval.TenSecStrikeProb * 100f:F1}% | " +
                        $"Acc={w.State.HazardAccum:F2}/{w.State.SurvivalBudget:F2}" +
                        (w.State.AdaptiveFloorApplied ? $" | Lift>={w.LastEval.AdaptiveFloorMeters:F1}m" : string.Empty));
                }
            }

            SeekerStateManager.CopyActiveLandNavRecords(_activeLandNavBuffer);
            if (_activeLandNavBuffer.Count > 0)
            {
                GUILayout.Space(4f);
                GUILayout.Label($"Active Land-Attack Nav ({_activeLandNavBuffer.Count}):");
                for (int i = 0; i < _activeLandNavBuffer.Count; i++)
                {
                    var n = _activeLandNavBuffer[i];
                    string navBadge = LandAttackNavMath.FormatStatusBadge(n.State.Flags, n.State.PositionErrorMeters).Trim();
                    GUILayout.Label(
                        $"{n.AmmoName} ({LandAttackNavProfile.ToShortBadge(in n.Profile)}) -> {n.TargetName} | " +
                        $"CEP={n.State.PositionErrorMeters:F0}m Off={n.State.AppliedOffsetMeters:F0}m | " +
                        $"Relief={n.State.TercomReliefMeters:F0}m | DSMAC={n.State.DsmacQuality:F2} | {navBadge}");
                }
            }

            GUILayout.EndScrollView();
            scrollStarted = false;

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset Counters", GUILayout.Width(120f)))
                SeekerStateManager.ClearAll();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(80f)))
                IsOpen = false;
            GUILayout.EndHorizontal();
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                GUILayout.EndArea();
            }

            SpearOverlayUi.DragTitleBar(_windowRect);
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
