#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Core;
using DynamicEwMod.Data;
using DynamicEwMod.State;
using HarmonyLib;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace DynamicEwMod.UI
{
    [HarmonyPatch(typeof(DM), "MenuWindow")]
    internal static class DmMenuButtonPatch
    {
        private static void Postfix()
        {
            if (GUI.Button(new Rect(111f, 295f, 92f, 20f), EwDebugOverlay.IsOpen ? "<color=lime>Dynamic EW</color>" : "Dynamic EW"))
            {
                EwDebugOverlay.ToggleOpen();
            }
        }
    }

    internal sealed class EwDebugOverlay : MonoBehaviour
    {
        private const int WindowId = OverlayWindowIds.EwDebug;
        private const float PreferredWidth = 540f;
        private const float PreferredHeight = 560f;

        private static EwDebugOverlay _instance;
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
                            new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight),
                            minWidth: 380f,
                            minHeight: 280f);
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

        internal static void ToggleOpen() => IsOpen = !IsOpen;

        private Rect _windowRect = new Rect(OverlayLayoutMath.F10ClearX, 60f, PreferredWidth, PreferredHeight);
        private Vector2 _scrollPos;
        private readonly List<TerminalMissileRecord> _terminalScratch = new List<TerminalMissileRecord>(16);
        private readonly List<DefensiveEcmAutoState> _autoEcmScratch = new List<DefensiveEcmAutoState>(16);
        private readonly List<UnitPodAndSurgeState> _podSurgeScratch = new List<UnitPodAndSurgeState>(16);
        private readonly List<ActiveJammedUplinkRecord> _uplinkScratch = new List<ActiveJammedUplinkRecord>(10);
        private readonly List<ActiveJammedPeerRecord> _peerJamScratch = new List<ActiveJammedPeerRecord>(10);
        private readonly List<TriangulatedFixRecord> _triFixScratch = new List<TriangulatedFixRecord>(10);
        private readonly List<RacetrackOverlaySummary> _racetrackScratch = new List<RacetrackOverlaySummary>(10);
        private readonly List<ShotCallerOverlaySummary> _shotCallerScratch = new List<ShotCallerOverlaySummary>(10);
        private readonly List<C2OverlayVictimEntry> _c2VictimScratch = new List<C2OverlayVictimEntry>(16);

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
            if (Globals._mainGameViewModel == null || !Singleton<ObjectsManager>.InstanceExists())
                return;

            if ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
                Input.GetKeyDown(KeyCode.F12))
            {
                ToggleOpen();
            }
        }

        private void OnGUI()
        {
            if (!IsOpen)
            {
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            if (EwGuiStyles.ShouldHideGui(respectHudHidden: false, out bool leftMission))
            {
                if (leftMission)
                    IsOpen = false;
                SpearOverlayUi.UnregisterWindow(WindowId);
                return;
            }

            EwGuiStyles.EnsureInitialized();
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 380f, 280f);
            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, $"SP_DynamicEW — Debug & Telemetry (v{EwPlugin.PluginVersion})");
            _windowRect = SpearOverlayUi.ClampToScreen(_windowRect, PreferredWidth, PreferredHeight, 380f, 280f);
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

            GUILayout.BeginArea(new Rect(8f, 24f, _windowRect.width - 16f, _windowRect.height - 30f));
            bool scrollStarted = false;
            try
            {
                GUILayout.BeginVertical();

            // Suite status
            GUILayout.Label(
                $"Tables: {EwTableDatabase.ReceiverCount} ESM | {EwTableDatabase.RadarEntryCount} Radars | {EwTableDatabase.EcmEntryCount} ECMs | {EwTableDatabase.MissileEntryCount} RF Missiles | Patch Errors: {EwPlugin.PatchErrors.Count}",
                EwGuiStyles.LabelAmber);

            GUILayout.Label(
                $"Fixes: Bands={EwTableDatabase.NormalizedBandFixCount} | Missing-AJB={EwTerminalState.NormalizedMissileBonusCount} | Outliers={EwTerminalState.ClampedMissileBonusCount} | SoftKills={EwTerminalState.TotalSoftKillsWideMiss} (EG:{EwTerminalState.TotalEgHybridSoftKills}) | ChaffSyn={EwTerminalState.TotalChaffSynergySpoofs} | AutoOff={EwTerminalState.TotalDefensiveAutoShutoffs}",
                EwGuiStyles.LabelMuted);

            GUILayout.Label(
                $"Networked EW: DL-Drops={EwDatalinkManager.TotalMissileUplinkDrops} | PeerJam={EwDatalinkManager.TotalPeerLinksJammed} | TriFixes={EwTriangulationManager.TotalTriangulatedFixesEmitted}",
                EwGuiStyles.LabelMuted);

            string egBridgeLabel;
            if (!ModCompat.HasExtendedGuidanceAssembly)
            {
                egBridgeLabel = "Not Installed";
            }
            else if (Compat.EgEwBridge.IsEgRuntimeFaulted)
            {
                egBridgeLabel = "Faulted (Vanilla Fallback)";
            }
            else if (!Compat.EgEwBridge.IsEgRuntimeActive)
            {
                egBridgeLabel = "Disabled (DLL Loaded)";
            }
            else if (Compat.EgEwBridge.IsHybridBridgeActive)
            {
                egBridgeLabel = $"Active (Chaff={YesNo(Compat.EgEwBridge.HasChaffSynergyHook)}, HOJ={YesNo(Compat.EgEwBridge.HasHojStateAccessor)}, DL={YesNo(Compat.EgEwBridge.HasRadioPathHook)})";
            }
            else
            {
                egBridgeLabel = "Standby (Bridge Off)";
            }
            string cecBridgeLabel = ModCompat.HasCecMod
                ? (Compat.CecEwBridge.IsActive ? $"Active (Reach={YesNo(Compat.CecEwBridge.HasReachPatch)})" : "Standby")
                : "Vanilla Fallback";
            GUILayout.Label(
                $"Compat: CEC={cecBridgeLabel} | DynRCS={YesNo(ModCompat.HasDynamicRcs)} | DynIR={YesNo(ModCompat.HasDynamicIr)} | DCM={Compat.DcmEwBridge.GetDiagnosticsSummary()} | EG={egBridgeLabel}",
                EwGuiStyles.LabelMuted);

            GUILayout.Space(4f);
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.ExpandHeight(true));
            scrollStarted = true;

            // Global feature toggles
            GUILayout.Label("Global Feature Toggles (Debug / Config)", EwGuiStyles.LabelHeader);
            bool prevMod = EwConfig.EnableMod;
            bool prevDir = EwConfig.EnableDirectionalJamming;
            bool prevBand = EwConfig.EnableFiniteBandPower;
            bool prevSsj = EwConfig.EnableSearchRadarSelfScreening;
            bool prevEmi = EwConfig.EnableFriendlyCoBandEmi;
            bool prevDl = EwConfig.EnableDatalinkJamming;
            bool prevTri = EwConfig.EnableStrobeTriangulation;
            bool prevTriLines = EwConfig.MapShowTriangulationStrobes;
            bool prevMap = EwConfig.EnableMapOverlay;

            EwConfig.EnableMod = GUILayout.Toggle(EwConfig.EnableMod, " Master Enable SP_DynamicEW");
            bool c2 = EwConfig.EnableC2Attack;
            bool external = EwConfig.EnableExternalEwProfiles;
            bool overrides = EwConfig.AllowExternalEwOverrides;
            EwConfig.EnableC2Attack = GUILayout.Toggle(c2, " C2 Attack");
            EwConfig.EnableExternalEwProfiles = GUILayout.Toggle(external, " External EW Profiles");
            EwConfig.AllowExternalEwOverrides = GUILayout.Toggle(overrides, " Allow external EW overrides of built-ins");
            if (c2 != EwConfig.EnableC2Attack) EwUnitStateManager.NotifyMapOverlayChanged();
            if (GUILayout.Button("Reload External Profiles") || external != EwConfig.EnableExternalEwProfiles ||
                overrides != EwConfig.AllowExternalEwOverrides) EwExternalProfileLoader.Reload();
            var profiles = EwExternalProfileLoader.Summary;
            GUILayout.Label(profiles.ToString(), EwGuiStyles.LabelMuted);
            for (int i = 0; i < profiles.Warnings.Count; i++)
                GUILayout.Label(profiles.Warnings[i], EwGuiStyles.LabelText);
            GUILayout.Label($"Comms Relay · {EwDatalinkRelayManager.ActiveRelayNodeCount} hubs · {EwDatalinkRelayManager.ActiveRelayedPeerCount} peers · {EwDatalinkRelayManager.ActiveRelayedUplinkCount} uplinks · {EwDatalinkRelayManager.TotalC2IsolationReliefs} C2 reliefs · {EwDatalinkRelayManager.TotalRelayEsmDetections} ESM hits · {EwConfig.MapRelayOverlayMode}", EwGuiStyles.LabelMuted);
            GUILayout.Label($"C2 Attack · {EwC2AttackManager.ActiveC2JammerCount} jammers · {EwC2AttackManager.TotalDisruptedUnits} disrupted · {EwC2AttackManager.TotalIsolatedUnits} isolated · {EwC2AttackManager.TotalBlockedOffboardTargets} off-board blocks · {EwC2AttackManager.TotalDelayedAiLaunches} launch delays · {EwC2AttackManager.TotalDeferredAlerts} deferred alerts", EwGuiStyles.LabelMuted);
            EwConfig.EnableDirectionalJamming = GUILayout.Toggle(EwConfig.EnableDirectionalJamming, " Directional Mainlobe vs. Sidelobe Attenuation");
            EwConfig.EnableFiniteBandPower = GUILayout.Toggle(EwConfig.EnableFiniteBandPower, " Finite Jammer Band Power Dilution");
            EwConfig.EnableSearchRadarSelfScreening = GUILayout.Toggle(EwConfig.EnableSearchRadarSelfScreening, " Search Radar Self-Screening (R^2 Burn-Through)");
            EwConfig.EnableFriendlyCoBandEmi = GUILayout.Toggle(EwConfig.EnableFriendlyCoBandEmi, " Friendly Co-Band EMI (ON by default)");
            EwConfig.EnableMissileBonusNormalization = GUILayout.Toggle(EwConfig.EnableMissileBonusNormalization, " Terminal: Normalize Missing AntiJammerBonus (RF/Cmd)");
            EwConfig.EnableTerminalMissileOverhaul = GUILayout.Toggle(EwConfig.EnableTerminalMissileOverhaul, " Terminal: Continuous Burn-Through & Wide-Miss Soft-Kill");
            EwConfig.EnableChaffJammerSynergy = GUILayout.Toggle(EwConfig.EnableChaffJammerSynergy, " Terminal: Jammer + Chaff/Decoy Seduction Synergy");
            EwConfig.EnableSloppyHoj = GUILayout.Toggle(EwConfig.EnableSloppyHoj, " Terminal: RTS-Friendly Sloppy HOJ Fallback");
            EwConfig.EnableStrictDefensiveEmcon = GUILayout.Toggle(EwConfig.EnableStrictDefensiveEmcon, " Terminal: Strict EMCON & Defensive ECM Auto-Shutoff");
            EwConfig.EnableEscortCoverBubbles = GUILayout.Toggle(EwConfig.EnableEscortCoverBubbles, " Escort: Escort Cover Bubbles (_coverRange)");
            EwConfig.EnableSmartMultiPodFocusing = GUILayout.Toggle(EwConfig.EnableSmartMultiPodFocusing, " Escort: Smart Multi-Pod & Threat-Band Focusing");
            EwConfig.EnableJammerSurge = GUILayout.Toggle(EwConfig.EnableJammerSurge, " Escort: Jammer Surge Thermal Cooldown");
            EwConfig.EnableDatalinkJamming = GUILayout.Toggle(EwConfig.EnableDatalinkJamming, " Networked: Datalink & Command-Uplink Jamming");
            EwConfig.EnableStrobeTriangulation = GUILayout.Toggle(EwConfig.EnableStrobeTriangulation, " Networked: Strobe Triangulation");
            EwConfig.MapShowTriangulationStrobes = GUILayout.Toggle(EwConfig.MapShowTriangulationStrobes, " Networked: Map Triangulation Strobe Lines");
            EwConfig.EnableAirbornePowerManagement = GUILayout.Toggle(EwConfig.EnableAirbornePowerManagement, " Airborne 3D: RAT, Fuel Drag, Shared Bus & Alt Cooling");
            EwConfig.Enable3DJammingVectors = GUILayout.Toggle(EwConfig.Enable3DJammingVectors, " Airborne 3D: Elevation Cones, 2D-vs-3D Separation & Bank Mask");
            EwConfig.EnableMultiBeamAndSalvoSaturation = GUILayout.Toggle(EwConfig.EnableMultiBeamAndSalvoSaturation, " Airborne 3D: MultiBeamAESA Splitting & DECM Salvo Saturation");
            EwConfig.EnableWorkshopErpClamping = GUILayout.Toggle(EwConfig.EnableWorkshopErpClamping, " Airborne 3D: Soft Workshop Jammer ERP Outlier Clamping");
            EwConfig.EnableRacetrackOrbit = GUILayout.Toggle(EwConfig.EnableRacetrackOrbit, " Tactical EW: Configurable Last-Waypoint Racetrack Orbit");
            EwConfig.EnableCooperativeShotCaller = GUILayout.Toggle(EwConfig.EnableCooperativeShotCaller, " Tactical EW: Cooperative Shot Caller (Air & Ship Groups)");
            EwConfig.EnableShipBacklobeEmiMitigation = GUILayout.Toggle(EwConfig.EnableShipBacklobeEmiMitigation, " Tactical EW: Ship Backlobe EMI Band-Split Mitigation");
            EwConfig.EnableOutOfPanelEmiWarnings = GUILayout.Toggle(EwConfig.EnableOutOfPanelEmiWarnings, " Tactical EW: Out-of-Panel Tight Formation EMI Alerts");
            EwConfig.EnableEnemyAiEwRacetrack = GUILayout.Toggle(EwConfig.EnableEnemyAiEwRacetrack, " Tactical EW: Enemy AI Stand-Off EW Racetrack");
            EwConfig.EnableCounterArmDoctrine = GUILayout.Toggle(EwConfig.EnableCounterArmDoctrine, " Counter-ARM: Land SAM/Radar Counter-ARM & Triage");
            EwConfig.EnableThreeGenArmSeeker = GUILayout.Toggle(EwConfig.EnableThreeGenArmSeeker, " Counter-ARM: 3-Gen ARM Seekers (No-Mem / INS / MMW)");
            EwConfig.EnableAiCounterArm = GUILayout.Toggle(EwConfig.EnableAiCounterArm, " Counter-ARM: AI Land SAM/Radar Counter-ARM & Blinking");
            EwConfig.EnableBandNormalization = GUILayout.Toggle(EwConfig.EnableBandNormalization, " Workshop Unrecognized Band Normalization");
            EwConfig.ShowLegacyBottomBar = GUILayout.Toggle(EwConfig.ShowLegacyBottomBar, " Show Legacy Floating Bottom Bar (Optional)");
            EwConfig.EnableMapOverlay = GUILayout.Toggle(EwConfig.EnableMapOverlay, " Tactical Map EW Overlay (Alt+E)");
            EwConfig.ShowMapToggleShortcut = GUILayout.Toggle(EwConfig.ShowMapToggleShortcut, " Show Bottom-Right EW MAP Shortcut Button");
            EwConfig.EnableEgBridge = GUILayout.Toggle(EwConfig.EnableEgBridge, " ExtendedGuidance Bridge");
            EwConfig.VerboseLogging = GUILayout.Toggle(EwConfig.VerboseLogging, " Verbose Diagnostics");

            if (prevMod != EwConfig.EnableMod ||
                prevDir != EwConfig.EnableDirectionalJamming ||
                prevBand != EwConfig.EnableFiniteBandPower ||
                prevSsj != EwConfig.EnableSearchRadarSelfScreening ||
                prevEmi != EwConfig.EnableFriendlyCoBandEmi ||
                prevDl != EwConfig.EnableDatalinkJamming ||
                prevTri != EwConfig.EnableStrobeTriangulation ||
                prevTriLines != EwConfig.MapShowTriangulationStrobes ||
                prevMap != EwConfig.EnableMapOverlay)
            {
                EwUnitStateManager.NotifyMapOverlayChanged();
            }

            GUILayout.Space(6f);
            GUILayout.Label($"Unit Status Tab: {EwUnitStatusTabPatch.DiagnosticStatus}", EwGuiStyles.LabelMuted);
            GUILayout.Label($"Active Registry Jammers: {EwJammerRegistry.ActiveJammers.Count} | Macro Radar: {EwUnitStateManager.MacroRadarMode} | Macro Jam: {EwUnitStateManager.MacroJammerMode}", EwGuiStyles.LabelText);
            GUILayout.Label($"Racetrack AimClick={EwRacetrackManager.IsAwaitingAimPointClick} | TightEmiAlert={EwShotCallerManager.HasActivePlayerTightFormationEmi}", EwGuiStyles.LabelMuted);
            GUILayout.Label($"Counter-ARM: Shutoffs={EwCounterArmManager.TotalCounterArmShutoffs} | Blinks={EwCounterArmManager.TotalBlinkHandoffs} | TriageHolds={EwCounterArmManager.TotalTriageHolds} | Umbrella={EwCounterArmManager.TotalUmbrellaHolds} | Gen1Miss={EwCounterArmManager.TotalGen1LockLossMisses} | BlinkSeduce={EwCounterArmManager.TotalBlinkSeductions} | Gen3MMW={EwCounterArmManager.TotalGen3MmwAcquisitions}", EwGuiStyles.LabelMuted);

            GUILayout.Label($"Auto-EW Crew  Active={EwAutoCrewManager.TotalActiveAutoCrewUnits}  Posture={EwAutoCrewManager.TotalPostureShifts}  Bands={EwAutoCrewManager.TotalBandShifts}  Pods={EwAutoCrewManager.TotalPodShifts}  Quiet={EwAutoCrewManager.TotalQuietJamToggles}  Surge={EwAutoCrewManager.TotalSurgeActivations}  Thermal cuts={EwAutoCrewManager.TotalSurgeThermalCutoffs}", EwGuiStyles.LabelMuted);

            // Selected unit diagnostics
            ObjectBase sel = GetSelectedUnit();
            if (sel != null && !sel.IsDestroyed)
            {
                GUILayout.Space(6f);
                GUILayout.Label($"Selected Unit: {sel.DisplayNameShort} (UID {sel.UniqueID})", EwGuiStyles.LabelHeader);
                if (EwAutoCrewManager.TryGetUnitView(sel, out var crew))
                    GUILayout.Label($"  • Auto-EW {(crew.Enabled ? "ON" : "OFF")}  Next={crew.SecondsToNextEval:0.0}s  C2 slowed={YesNo(crew.C2Slowed)}  Locks={crew.LockedKnobs}  Last={crew.LastAction}", EwGuiStyles.LabelText);
                if (sel._obp?._searchRadarSystems != null)
                {
                    for (int i = 0; i < sel._obp._searchRadarSystems.Count; i++)
                    {
                        DrawRadarDiag(sel, sel._obp._searchRadarSystems[i]);
                    }
                }
                if (sel._obp?._targetingRadarSystems != null)
                {
                    for (int i = 0; i < sel._obp._targetingRadarSystems.Count; i++)
                    {
                        DrawRadarDiag(sel, sel._obp._targetingRadarSystems[i]);
                    }
                }

                if (sel._obp?._ecmSystems != null)
                {
                    for (int i = 0; i < sel._obp._ecmSystems.Count; i++)
                    {
                        SensorSystemECM decm = sel._obp._ecmSystems[i];
                        ECMParameters dep = decm?._ecm?._ep;
                        if (dep == null) continue;
                        if (dep._type == ECMParameters.ECMType.Defensive || (dep._type == ECMParameters.ECMType.Universal && dep._jamChance > 0f))
                        {
                            CachedEcmMeta dMeta = EwUnitStateManager.GetOrCreateEcmMeta(dep);
                            EcmArchitecture dArch = dMeta != null ? dMeta.Profile.Architecture : EcmArchitecture.Deceptive;
                            int dSim = dMeta != null ? dMeta.Profile.SimultaneousBands : 1;
                            int defaultCap = Physics.AirborneAnd3DEwMath.ComputeDecmChannelCapacity(dArch, dSim);
                            EwTerminalState.GetUnitDecmChannelStatus(sel.UniqueID, GameTime.missionElapsedTime, out int activeM, out int cap, out bool sat);
                            int showCap = activeM > 0 ? cap : defaultCap;
                            string stStr = sat ? "SATURATED" : (activeM > 0 ? "Tracking" : "Ready");
                            GUILayout.Label($"  • DECM Channels ({decm.DisplayName.Value}): {activeM}/{showCap} ({stStr})", EwGuiStyles.LabelText);
                            break;
                        }
                    }
                }

                if (EwUnitStateManager.HasUnitC2AttackCapability(sel))
                {
                    AirborneEaMode selEaMode = EwUnitStateManager.GetEffectiveEaMode(sel);
                    bool selManual = EwUnitStateManager.HasManualEaModeOverride(sel);
                    EwC2AttackManager.GetJammerDisruptedSummary(sel, out int c2Tot, out int c2Iso);
                    GUILayout.Label(
                        $"  • EA Mission: {selEaMode} (Manual={YesNo(selManual)}) | Disrupting {c2Tot} ({c2Iso} isolated)",
                        EwGuiStyles.LabelText);

                    var ecmSlots = sel._obp?._ecmSystems;
                    if (ecmSlots != null)
                    {
                        for (int i = 0; i < ecmSlots.Count; i++)
                        {
                            SensorSystemECM slot = ecmSlots[i];
                            if (slot == null || slot.IsDestroyed || slot.Inoperable.Value || !slot.Jams.Value ||
                                slot._ecm?._ep == null || slot._ecm._ep._type == ECMParameters.ECMType.Defensive ||
                                !EwMultiPodAndSurgeManager.IsCanonicalArrayGroupJammer(slot, sel))
                                continue;

                            ObjectBase assoc = slot._associatedTarget;
                            if (assoc != null && !assoc.IsDestroyed)
                            {
                                Vector3 tgtPos = assoc.transform.position;
                                float tgtRangeNm = (tgtPos - sel.transform.position).magnitude / Physics.EscortAndSurgeMath.UnityPerNmi;
                                if (EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(slot, sel, tgtPos,
                                    out SensorSystemECM activeFace, out ECMParameters faceEp, out _, out _))
                                {
                                    float faceRangeNm = faceEp._maxRange / Physics.EscortAndSurgeMath.UnityPerNmi;
                                    GUILayout.Label(
                                        $"  • Active Face -> {assoc.DisplayNameShort} ({tgtRangeNm:0.0}nm): {faceEp._systemName} (P={faceEp._peakPower:0}kW G={faceEp._gainFactor:0} R={faceRangeNm:0}nm)",
                                        EwGuiStyles.LabelText);
                                }
                                else
                                {
                                    GUILayout.Label(
                                        $"  • Active Face -> {assoc.DisplayNameShort} ({tgtRangeNm:0.0}nm): OUT OF SECTOR/RANGE",
                                        EwGuiStyles.LabelAmber);
                                }
                            }
                            break;
                        }
                    }
                }

                if (EwC2AttackManager.TryGetVictimState(sel, out C2VictimSnapshot selC2))
                {
                    GUILayout.Label(
                        $"  • C2 Disrupted: {selC2.Level} (Load={selC2.C2Load:0.00}, Orient=x{selC2.OrientMult:0.00}, LocalPlot={YesNo(selC2.LocalPlotOnly)})",
                        selC2.LocalPlotOnly ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                }

                if (EwCounterArmManager.TryGetUnitView(sel, GameTime.missionElapsedTime, out CounterArmUnitView caView))
                {
                    GUILayout.Label($"  • Counter-ARM: Mode={caView.Mode} | Phase={caView.Phase} | Triage={caView.Triage} ({caView.RemainingSeconds:0.0}s)", EwGuiStyles.LabelText);
                }

                if (sel._ECMSystemsTryingToJamMe != null && sel._ECMSystemsTryingToJamMe.Count > 0)
                {
                    GUILayout.Label($"Attacking Jammers ({sel._ECMSystemsTryingToJamMe.Count}):", EwGuiStyles.LabelAmber);
                    for (int i = 0; i < sel._ECMSystemsTryingToJamMe.Count; i++)
                    {
                        SensorSystemECM j = sel._ECMSystemsTryingToJamMe[i];
                        if (j == null) continue;
                        string jHost = j._baseObject != null ? j._baseObject.DisplayNameShort : "?";
                        GUILayout.Label($"  • {jHost} [{j.DisplayName.Value}] On={j.IsOn.Value}", EwGuiStyles.LabelText);
                    }
                }
            }

            // Telemetry summary (Live evaluation works even while paused x0)
            GUILayout.Space(6f);
            GUILayout.Label("Live EW Telemetry (Jammed / EMI Units):", EwGuiStyles.LabelHeader);
            int shown = 0;
            var playerUnits = Singleton<ObjectsManager>.Instance?._listOfAllPlayerObjects;
            if (playerUnits != null)
            {
                int limit = Mathf.Min(playerUnits.Count, 16);
                for (int i = 0; i < limit; i++)
                {
                    ObjectBase u = playerUnits[i];
                    if (u == null || u.IsDestroyed || (!(u is Vessel) && !(u is Aircraft)))
                        continue;

                    SensorSystemRadar primary = null;
                    Data.RadarEwProfile prof = Data.RadarEwProfile.FromTier(Data.RadarEccmTier.Monopulse, 0f);
                    var sList = u._obp?._searchRadarSystems;
                    if (sList != null)
                    {
                        float best = -1f;
                        for (int k = 0; k < sList.Count; k++)
                        {
                            var sr = sList[k];
                            if (sr != null && EwUnitStateManager.IsSensorEffectivelyOn(sr) && !EwUnitStateManager.IsPointDefenseRadar(u, sr) && sr._radar?._rp != null)
                            {
                                if (sr._radar._rp._maxRange > best)
                                {
                                    best = sr._radar._rp._maxRange;
                                    primary = sr;
                                    var meta = EwUnitStateManager.GetOrCreateRadarMeta(sr._radar._rp, false);
                                    if (meta != null) prof = meta.Profile;
                                }
                            }
                        }
                    }

                    bool jammed = EwUnitStateManager.EvaluateLiveIncomingJammers(
                        u, primary, in prof, out int jCount, out _, out float jBrg, out _, out float jLoss);
                    bool emi = EwUnitStateManager.EvaluateLiveFriendlyEmi(
                        u, out string eSrc, out string eRad, out _, out _, out float eLoss);

                    if (!jammed && !emi)
                        continue;

                    shown++;
                    string msg = $"  • {u.DisplayNameShort}: ";
                    if (jammed)
                    {
                        int trueJamBrg = Mathf.RoundToInt(EwUnitStateManager.UnityYawToDisplayTrueBearing(jBrg, u.Position.Value)) % 360;
                        msg += $"JAM -{jLoss:0}% ({jCount}x @ {trueJamBrg:000}°) ";
                    }
                    if (emi)
                        msg += $"EMI -{eLoss:0}% ({eSrc} -> {eRad})";
                    GUILayout.Label(msg, EwGuiStyles.LabelText);
                }
            }
            if (shown == 0)
            {
                GUILayout.Label("  (None currently jammed or experiencing EMI)", EwGuiStyles.LabelMuted);
            }

            // Phase 2 Live Terminal Missile EW Telemetry
            GUILayout.Space(6f);
            GUILayout.Label($"Live Terminal Missile EW ({EwTerminalState.ActiveTrackedMissileCount} tracked | {EwTerminalState.AutoTriggeredEcmCount} auto-DECM):", EwGuiStyles.LabelHeader);
            EwTerminalState.CopyActiveRecordsForOverlay(_terminalScratch, 10);
            if (_terminalScratch.Count == 0)
            {
                GUILayout.Label("  (No active RF missiles in terminal EW engagement)", EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _terminalScratch.Count; i++)
                {
                    TerminalMissileRecord r = _terminalScratch[i];
                    string hojTag = r.InHojFallback ? " [HOJ]" : string.Empty;
                    GUILayout.Label(
                        $"  • {r.AmmoName} [{r.Tier}] {r.Stage} Pull={r.DeceptionPullLevel * 100f:0}% Noise={r.NoiseDegradationLevel * 100f:0}%{hojTag}",
                        EwGuiStyles.LabelText);
                }
            }

            EwTerminalState.CopyAutoEcmStatesForOverlay(_autoEcmScratch, 8);
            if (_autoEcmScratch.Count > 0)
            {
                double now = GameTime.missionElapsedTime;
                float delay = EwConfig.DefensiveEcmShutoffDelaySeconds;
                for (int i = 0; i < _autoEcmScratch.Count; i++)
                {
                    DefensiveEcmAutoState st = _autoEcmScratch[i];
                    if (st.HostUnit == null || st.Ecm == null)
                        continue;
                    float rem = Mathf.Max(0f, delay - (float)(now - st.LastThreatTime));
                    GUILayout.Label(
                        $"  • Auto-DECM: {st.HostUnit.DisplayNameShort} [{st.Ecm.DisplayName.Value}] shutoff in {rem:0.0}s",
                        EwGuiStyles.LabelMuted);
                }
            }

            // Phase 3 Live Escort, Multi-Pod & Surge Telemetry
            GUILayout.Space(6f);
            EwMultiPodAndSurgeManager.CopyActiveStatesForOverlay(_podSurgeScratch, 10);
            GUILayout.Label($"Live Escort & Surge ({_podSurgeScratch.Count} active):", EwGuiStyles.LabelHeader);
            if (_podSurgeScratch.Count == 0)
            {
                GUILayout.Label("  (No active escort jammers or thermal load)", EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _podSurgeScratch.Count; i++)
                {
                    UnitPodAndSurgeState st = _podSurgeScratch[i];
                    if (st.UnitRef == null) continue;
                    string surgeStr = st.IsOverheated ? "COOLING" : (st.IsSurging ? "SURGE" : "Norm");
                    string p5Tag = st.UnitRef is Aircraft
                        ? $" RAT={st.LiveRatPowerMult * 100f:0}% Fuel={st.LiveFuelDragMult:0.00}x Bank={st.LiveBankRollDeg:0}°({st.LiveBankMaskMult * 100f:0}%)"
                        : string.Empty;
                    string beamTag = st.PrimaryArchitecture == EcmArchitecture.MultiBeamAESA && st.ActiveVirtualBeamCount > 0
                        ? $" Beams={st.ActiveVirtualBeamCount}/3{(st.UncoveredThreatBearingCount > 0 ? "(SAT)" : string.Empty)}"
                        : string.Empty;
                    GUILayout.Label(
                        $"  • {st.UnitRef.DisplayNameShort}: Cov={st.EffectiveCoverRangeNm:0.0}nm (Scr={st.ScreenedFriendlyCount}) Pods={st.CorridorPodCount}+{st.SecondaryPodCount}/{st.TotalOffensivePods} {surgeStr} H={st.Heat * 100f:0}%{p5Tag}{beamTag}",
                        EwGuiStyles.LabelText);
                }
            }

            // Live C2 Attack Telemetry
            GUILayout.Space(6f);
            EwC2AttackManager.CopyOverlayVictims(_c2VictimScratch, 16);
            GUILayout.Label(
                $"Live C2 Attack Targets ({EwC2AttackManager.ActiveC2JammerCount} jammers | {EwC2AttackManager.TotalDisruptedUnits} disrupted | {EwC2AttackManager.TotalIsolatedUnits} isolated):",
                EwGuiStyles.LabelHeader);
            if (_c2VictimScratch.Count == 0)
            {
                GUILayout.Label("  (No units currently under C2 Attack disruption)", EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _c2VictimScratch.Count; i++)
                {
                    C2OverlayVictimEntry v = _c2VictimScratch[i];
                    GUILayout.Label(
                        $"  • {v.VictimName}: {v.Level} (Load={v.C2Load:0.00}) @ {v.RangeNm:0.0}nm via {v.DominantJammerName}[{v.DominantFaceName}] ({v.JammerMode})",
                        v.Level == C2DisruptionLevel.Severe ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                }
            }

            // Phase 4 Networked EW & Triangulation Telemetry
            GUILayout.Space(6f);
            EwDatalinkManager.CopyOverlayTelemetry(_uplinkScratch, _peerJamScratch, 8);
            EwTriangulationManager.CopyPlayerTelemetry(_triFixScratch, null, 8, 0);
            GUILayout.Label($"Live Networked EW (Uplinks={_uplinkScratch.Count}, Peers={_peerJamScratch.Count}, Fixes={_triFixScratch.Count}):", EwGuiStyles.LabelHeader);
            if (_uplinkScratch.Count == 0 && _peerJamScratch.Count == 0 && _triFixScratch.Count == 0)
            {
                GUILayout.Label("  (No active datalink jamming or triangulated jammer fixes)", EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _uplinkScratch.Count; i++)
                {
                    var u = _uplinkScratch[i];
                    GUILayout.Label(
                        $"  • Uplink: {u.AmmoName} ({u.GuiderName}) [{u.Tier}] Load={u.JamLoad:0.00} {(u.Dropped ? "DROPPED" : u.Relayed ? "RELAYED" : "STRESSED")}",
                        EwGuiStyles.LabelText);
                }
                for (int i = 0; i < _peerJamScratch.Count; i++)
                {
                    var p = _peerJamScratch[i];
                    GUILayout.Label(
                        $"  • PeerLink: {p.PairLabel} [{p.Tier}] Load={p.JamLoad:0.00} JAMMED",
                        EwGuiStyles.LabelText);
                }
                for (int i = 0; i < _triFixScratch.Count; i++)
                {
                    var f = _triFixScratch[i];
                    GUILayout.Label(
                        $"  • TriFix: {f.JamHostName} ({f.ReceiverCount}x Rx, Cross={f.MaxCrossAngleDeg:0}°, GDOP={f.Gdop:0.0}, ±{f.RangeErrorNm:0.0}nm)",
                        EwGuiStyles.LabelText);
                }
            }

            // Phase 6 Live Racetrack Orbits & Cooperative Shot Caller Telemetry
            GUILayout.Space(6f);
            EwRacetrackManager.CopyActiveRacetracksForOverlay(_racetrackScratch, 8);
            EwShotCallerManager.CopyActiveGroupsForOverlay(_shotCallerScratch, 8);
            GUILayout.Label($"Live Racetrack ({_racetrackScratch.Count}) & Shot Caller ({_shotCallerScratch.Count}):", EwGuiStyles.LabelHeader);
            if (_racetrackScratch.Count == 0 && _shotCallerScratch.Count == 0)
            {
                GUILayout.Label("  (No active racetrack orbits or coordinated EW groups)", EwGuiStyles.LabelMuted);
            }
            else
            {
                for (int i = 0; i < _racetrackScratch.Count; i++)
                {
                    var rt = _racetrackScratch[i];
                    string stateStr = rt.IsActive ? "ACTIVE" : "ARMED";
                    string anchorStr = rt.AnchorMode == RacetrackAnchorMode.FollowCarrier
                        ? $"Follow({rt.FollowStation})"
                        : (rt.AnchorMode == RacetrackAnchorMode.Standoff ? "Standoff" : "Fixed");
                    string altStr = rt.StaggerAlt ? "+AltStag" : string.Empty;
                    GUILayout.Label(
                        $"  • Orbit [{stateStr}]: {rt.LeaderName} ({rt.MemberCount} ac / {rt.SlotCount} slots) {rt.Preset} {rt.Pattern} {anchorStr} {altStr}",
                        EwGuiStyles.LabelText);
                }
                for (int i = 0; i < _shotCallerScratch.Count; i++)
                {
                    var sc = _shotCallerScratch[i];
                    string kind = sc.IsShipGroup ? "Ships" : "Air";
                    string emiStr = sc.HasTightEmi ? $" [TIGHT EMI -{sc.MaxRealEmiLossPct:0}%]" : string.Empty;
                    GUILayout.Label(
                        $"  • ShotCaller ({kind}): {sc.GroupName} ({sc.ActiveJammers}/{sc.MemberCount} coord){emiStr}",
                        sc.HasTightEmi ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelText);
                }
            }

            GUILayout.EndScrollView();
            scrollStarted = false;

            GUILayout.Space(4f);
            if (GUILayout.Button("Close (Ctrl+Shift+F12)", EwGuiStyles.BtnNormal))
            {
                IsOpen = false;
            }

            GUILayout.EndVertical();
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                GUILayout.EndArea();
            }
            SpearOverlayUi.DragTitleBar(_windowRect);
        }

        private static void DrawRadarDiag(ObjectBase unit, SensorSystemRadar r)
        {
            if (r == null || r._radar?._rp == null)
                return;

            RadarParameters rp = r._radar._rp;
            CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, r._type == SensorSystemRadar.RadarType.Targeting);
            RadarEwProfile prof = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, rp._jamResistance);
            RadarEnergyMode mode = EwUnitStateManager.GetEffectiveRadarMode(unit, r, in prof);
            string steer = prof.CanElectronicSteer ? mode.ToString() : "FIXED";
            string beamGeom = prof.Is3DPencilBeam ? $"3D({prof.VerticalBeamWidthDeg:0.#}°)" : $"2D({prof.VerticalBeamWidthDeg:0}°)";
            GUILayout.Label(
                $"  • {r.DisplayName.Value} [{rp._frequency}] Tier={prof.Tier} {beamGeom} JR={prof.BaseJamResistance:0.00} Mode={steer} On={r.IsOn.Value}",
                EwGuiStyles.LabelText);
        }

        private static ObjectBase GetSelectedUnit()
        {
            var sel = Globals._mainGameViewModel?.SelectedObject?.Value;
            return (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
        }

        private static string YesNo(bool v) => v ? "YES" : "NO";
    }
}
