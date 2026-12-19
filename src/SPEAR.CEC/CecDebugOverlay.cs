#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace SPEAR.CEC
{
    /// <summary>
    /// Interactive real-time diagnostic overlay and developer debug functions integrated
    /// with Sea Power's F10 Developer Menu (<see cref="SeaPower.DM"/>).
    /// </summary>
    public class CecDebugOverlay : MonoBehaviour
    {
        public static CecDebugOverlay Instance { get; private set; }

        public static bool IsOpen = false;
        private static bool _showEquipment;
        private static bool _showGameConfiguration;

        private static Rect _windowRect = new Rect(720f, 60f, 540f, 620f);
        private static Vector2 _scrollPos = Vector2.zero;
        private static bool _isMouseOverStatic;
        private static bool _bringToFrontPending;
        private static int _lastDmDrawFrame = -1;
        private static float _lastOverlayErrorLogTime = -10f;
        private static bool _showExternalWarnings = true;
        private static string _lastReloadStatus = string.Empty;

        private static Type _attackingStateType;
        private static System.Reflection.FieldInfo _attackingTargetItemField;
        private static System.Reflection.PropertyInfo _attackingAmmoProp;
        private static System.Reflection.PropertyInfo _attackingAmmoNameProp;

        private static ObjectBase _lastHoveredShooter;
        private static ObjectBase _lastHoveredTarget;
        private static Ammunition _lastHoveredAmmo;

        internal static void RecordAttackHover(ObjectBase shooter, ObjectBase target, Ammunition ammo)
        {
            _lastHoveredShooter = shooter;
            _lastHoveredTarget = target;
            _lastHoveredAmmo = ammo;
        }

        private static object GetActiveAttackingState()
        {
            object cur = Globals._mainGameViewModel?.StateManager?.CurrentState?.Value;
            if (cur == null)
                return null;

            Type curType = cur.GetType();
            if (_attackingStateType == null)
            {
                if (curType.Name != "AttackingState")
                    return null;
                _attackingStateType = curType;
                _attackingTargetItemField = AccessTools.Field(curType, "_targetItem");
                _attackingAmmoProp = AccessTools.Property(curType, "Ammo");
                _attackingAmmoNameProp = AccessTools.Property(curType, "Ammunition");
            }

            return curType == _attackingStateType ? cur : null;
        }

        internal static void EnsureHostExists()
        {
            if (Instance != null)
                return;

            var go = new GameObject("CecDebugHost")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<CecDebugOverlay>();
        }

        internal static void ToggleOpen()
        {
            IsOpen = !IsOpen;
            if (IsOpen)
            {
                _bringToFrontPending = true;
                EnsureHostExists();
            }
            else
            {
                SetMouseOverStatic(false);
            }
        }

        private void Awake()
        {
            Instance = this;
            try
            {
                // Ensure Sea Power's F10 Developer Menu hotkey is enabled
                DM._allowDMHotkey = true;
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] Could not set DM._allowDMHotkey: {ex.Message}");
            }
        }

        private static void SetMouseOverStatic(bool over)
        {
            if (!Singleton<MouseControlState>.InstanceExists())
            {
                _isMouseOverStatic = false;
                return;
            }

            if (over)
            {
                _isMouseOverStatic = true;
                Singleton<MouseControlState>.Instance.setMouseIsOverUIWindow(isOverUIWindow: true);
            }
            else if (_isMouseOverStatic)
            {
                _isMouseOverStatic = false;
                if (!DM._isMouseOver)
                {
                    Singleton<MouseControlState>.Instance.setMouseIsOverUIWindow(isOverUIWindow: false);
                }
            }
        }

        private void OnDisable()
        {
            SetMouseOverStatic(false);
        }

        private void OnDestroy()
        {
            SetMouseOverStatic(false);
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            // Keep F10 hotkey enabled in developer mode
            if (!DM._allowDMHotkey)
            {
                DM._allowDMHotkey = true;
            }

            if (!IsOpen && _isMouseOverStatic)
            {
                SetMouseOverStatic(false);
            }
        }

        private void OnGUI()
        {
            if (Mathf.Abs(Time.frameCount - _lastDmDrawFrame) > 2)
            {
                RenderOverlayGui(fromDmDrawAll: false);
            }
        }

        internal static void RenderOverlayGui(bool fromDmDrawAll)
        {
            if (fromDmDrawAll)
            {
                _lastDmDrawFrame = Time.frameCount;
            }

            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown && e.keyCode == KeyCode.F10 && (e.alt || e.control))
            {
                ToggleOpen();
                e.Use();
            }

            if (Singleton<InputHandler>.InstanceExists() && Singleton<InputHandler>.Instance.menuOpen)
            {
                SetMouseOverStatic(false);
                return;
            }

            if (!IsOpen)
            {
                SetMouseOverStatic(false);
                return;
            }

            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));
            _windowRect = GUI.Window(8899, _windowRect, DrawWindowStatic, "CEC Datalink & Engagement Diagnostics (Alt+F10 / Ctrl+F10)");
            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - _windowRect.height));

            if (_bringToFrontPending)
            {
                GUI.BringWindowToFront(8899);
                _bringToFrontPending = false;
            }

            bool over = IsOpen && Event.current != null && _windowRect.Contains(Event.current.mousePosition);
            SetMouseOverStatic(over);
        }

        private static void DrawWindowStatic(int windowId)
        {
            GUI.DragWindow(new Rect(0f, 0f, _windowRect.width - 30f, 25f));
            if (GUI.Button(new Rect(_windowRect.width - 25f, 3f, 20f, 20f), "X"))
            {
                IsOpen = false;
                SetMouseOverStatic(false);
                return;
            }

            bool areaStarted = false;
            bool scrollStarted = false;
            try
            {
                GUILayout.BeginArea(new Rect(10f, 25f, _windowRect.width - 20f, _windowRect.height - 35f));
                areaStarted = true;
                _scrollPos = GUILayout.BeginScrollView(_scrollPos);
                scrollStarted = true;

                if (CecPlugin.PatchErrors.Count > 0)
                {
                    GUILayout.Label("<color=red><b>=== HARMONY PATCH ERRORS ===</b></color>");
                    for (int i = 0; i < CecPlugin.PatchErrors.Count; i++)
                    {
                        GUILayout.Label($"<color=orange>• {CecPlugin.PatchErrors[i]}</color>");
                    }
                    GUILayout.Space(8f);
                }

                DrawExternalProfilesStatus();

                ObjectBase selected = Singleton<RenderPosition>.InstanceExists()
                    ? Singleton<RenderPosition>.Instance.getSelectedObject()
                    : null;

                // 1. Shooter Platform Telemetry
                GUILayout.Label("<color=cyan><b>=== SHOOTER (SELECTED PLATFORM) ===</b></color>");
                if (selected != null)
                {
                    string iniName = selected._obp?._objectIniName ?? "Unknown";
                    var profile = CecCapability.GetPlatformProfile(selected);
                    var profileSource = CecCapability.GetPlatformProfileSource(selected);
                    var network = CecCapability.GetPlatformNetwork(selected);

                    GUILayout.Label($"<b>Unit:</b> {selected.FullIDData()} ({iniName})");
                    var status = ObserveEquipment(selected);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"<b>Configured</b>\n{FormatProfileSource(profileSource)}\n{FormatTier(profile.CecTier)}\n{FormatDatalinks(profile.Datalinks)}", GUILayout.Width(240f));
                    GUILayout.Label($"<b>Observed</b>\n{status.Summary()}\nNative link health unknown", GUILayout.Width(240f));
                    GUILayout.EndHorizontal();
                    GUILayout.Label($"<b>Network:</b> {network}  |  <b>Gateway:</b> {(profile.IsGateway ? "<color=lime>YES</color>" : "No")}");
                    DrawModuleSimulation(selected);
                    DrawGameConfiguration(selected);
                    if (status.Known > 0)
                    {
                        if (GUILayout.Button(_showEquipment ? "Hide sensor details" : "Show sensor details"))
                            _showEquipment = !_showEquipment;
                        if (_showEquipment) DrawEquipment(selected);
                    }
                    
                    // Radars list
                    DrawRadarSummary(selected);
                }
                else
                {
                    GUILayout.Label("<color=grey>No platform currently selected.</color>");
                }

                GUILayout.Space(10f);

                // 2. Aimed / Hovered Target Telemetry
                GUILayout.Label("<color=cyan><b>=== TARGET EVALUATION ===</b></color>");
                ObjectBase target = GetAimedOrHoveredTarget(selected, out bool isFallbackContact);
                if (selected != null && target != null)
                {
                    float distNm = CecCapability.HorizontalDistance(selected.transform.position, target.transform.position) * 0.036285132f;
                    float altFt = target.transform.position.y * 220.47266f;
                    float mastY = CecCapability.DatalinkMastHeight(selected, requireRadarOn: false);
                    float horizonNm = RadarCalculator.getRadarHorizon(Mathf.Max(mastY, CecCapability.MinDatalinkMastUnity), target.VisibleAltitude, visual: false, 0f) * 0.036285132f;
                    
                    bool spottedLocally = selected._spottedObjects != null && selected._spottedObjects.Contains(target);
                    bool localSight = CecCapability.HasLocalRadarSight(selected, target);

                    GUILayout.Label($"<b>Target:</b> {target.FullIDData()}{(isFallbackContact ? " <color=grey>(Fallback: Nearest Air Contact)</color>" : "")}");
                    GUILayout.Label($"<b>Distance:</b> {distNm:F1} nmi  |  <b>Alt:</b> {altFt:F0} ft");
                    GUILayout.Label(mastY < 0f ? "<b>Radar Horizon:</b> Unknown (no mast data)"
                        : $"<b>Radar Horizon:</b> {horizonNm:F1} nmi (Fallback estimate, mast {Mathf.Max(mastY, CecCapability.MinDatalinkMastUnity) * 220.47266f:F0} ft)");
                    GUILayout.Label($"<b>Organic Spot:</b> {(spottedLocally ? "<color=lime>YES</color>" : "<color=yellow>NO (Consort Sighted)</color>")}");
                    GUILayout.Label($"<b>Local Radar Sight:</b> {(localSight ? "<color=lime>TRUE</color>" : "<color=yellow>FALSE (Cooperative Track Required)</color>")}");

                    GUILayout.Space(5f);

                    // 3. Best Cooperative Consort
                    GUILayout.Label("<color=cyan><b>=== COOPERATIVE CONSORT ===</b></color>");
                    ObjectBase consort = CecCapability.FindBestTrackingCooperator(selected, target, enforceReach: false);
                    if (consort != null)
                    {
                        var consortProf = CecCapability.GetPlatformProfile(consort);
                        var consortSource = CecCapability.GetPlatformProfileSource(consort);
                        var interaction = CecCapability.ResolveRoute(selected, consort, out _, out _, out _, out var relay);
                        float linkDist = CecCapability.HorizontalDistance(selected.transform.position, consort.transform.position);
                        float consortDistNm = linkDist * 0.036285132f;
                        bool inReach = CecConfig.RealisticDatalinkHorizon ? interaction != InteractionTier.Incompatible
                            : CecCapability.ArePlatformsInDatalinkReach(selected, consort, linkDist);
                        float maxReachNm = CecCapability.GetDatalinkMaxReachNm(selected, consort);
                        string maxReachStr = CecEquipmentStatus.ReachLabel(maxReachNm);
                        if (inReach && relay != null)
                            GUILayout.Label($"Relayed via {relay.DisplayNameShort} (OTH)");

                        GUILayout.Label($"<b>Consort:</b> {consort.FullIDData()} ({consort._obp?._objectIniName})");
                        GUILayout.Label($"<b>Consort Source:</b> {FormatProfileSource(consortSource)}");
                        GUILayout.Label($"<b>Consort Tier:</b> {FormatTier(consortProf.CecTier)}  |  <b>Link:</b> {FormatDatalinks(consortProf.Datalinks)}");
                        GUILayout.Label($"<b>Consort Range:</b> {consortDistNm:F1} nmi (Max: {maxReachStr})  |  <b>Horizon Reach:</b> {(inReach ? "<color=lime>IN REACH</color>" : "<color=red>OUT OF REACH</color>")}");
                        GUILayout.Label($"<b>Interaction:</b> <color=lime>{interaction}</color>");
                    }
                    else
                    {
                        GUILayout.Label("<color=red>No cooperative consort currently tracking this target.</color>");
                    }

                    GUILayout.Space(5f);

                    // 4. Weapon & Telemetry Tag
                    GUILayout.Label("<color=cyan><b>=== WEAPON GATING & HOVER TELEMETRY ===</b></color>");
                    Ammunition ammo = GetCurrentAmmunition(selected);
                    if (ammo?._ap != null)
                    {
                        var missileProf = CecCapability.GetMissileProfile(ammo._ap);
                        var missileSource = CecCapability.GetMissileProfileSource(ammo._ap);
                        bool canLaunchRemote = CecCapability.CanPerformLaunchOnRemote(selected, ammo._ap, target);
                        string hoverTag = CecCapability.GetHoverTelemetryTag(selected, ammo._ap, target);

                        GUILayout.Label($"<b>Ammo:</b> {ammo._ap._ammunitionFileName} ({missileProf.GuidanceFamily})  |  <b>Source:</b> {FormatProfileSource(missileSource)}");
                        GUILayout.Label($"<b>Launch on Remote:</b> {(canLaunchRemote ? "<color=lime>ALLOWED</color>" : "<color=red>BLOCKED</color>")}");
                        GUILayout.Label($"<b>Tooltip Tag:</b> {CleanTagForDisplay(hoverTag)}");
                    }
                    else
                    {
                        GUILayout.Label("<color=grey>No attack ammunition currently selected.</color>");
                    }

                    DrawWeaponStateSummary(selected, target, ammo);
                }
                else
                {
                    GUILayout.Label("<color=grey>Hover or select a contact in AttackingState to evaluate telemetry.</color>");
                    if (selected != null && FindDiagnosticWeaponSystem(selected, null, null) != null)
                    {
                        DrawWeaponStateSummary(selected, null, GetCurrentAmmunition(selected));
                    }
                }

                if (selected != null)
                {
                    GUILayout.Space(5f);
                    Ammunition diagAmmo = GetBestAawAmmoForDiagnostics(selected, target);
                    DrawAutoEngageDiagnostics(selected, target, diagAmmo);
                }

                GUILayout.Space(15f);

                // 5. Interactive Action Buttons
                GUILayout.Label("<color=cyan><b>=== ACTIONS ===</b></color>");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Log Snapshot to F10 Event Log"))
                {
                    SendSnapshotToDmLog(selected, target);
                }
                if (selected != null && GUILayout.Button("Toggle Ship EMCON"))
                {
                    ToggleShipEmcon(selected);
                }
                GUILayout.EndHorizontal();
                if (GUILayout.Button("Reload External Profiles"))
                {
                    ReloadExternalProfilesFromUi();
                }
                if (!string.IsNullOrEmpty(_lastReloadStatus))
                {
                    GUILayout.Label($"<color=grey>{_lastReloadStatus}</color>");
                }
            }
            catch (Exception ex)
            {
                if (areaStarted)
                {
                    GUILayout.Label($"<color=red><b>Overlay Error:</b> {ex.GetType().Name}: {ex.Message}</color>");
                }
                float now = Time.realtimeSinceStartup;
                if (now - _lastOverlayErrorLogTime >= 5f)
                {
                    _lastOverlayErrorLogTime = now;
                    CecPlugin.Log?.LogWarning($"[CEC] Overlay DrawWindow error: {ex}");
                }
            }
            finally
            {
                if (scrollStarted)
                    GUILayout.EndScrollView();
                if (areaStarted)
                    GUILayout.EndArea();
            }
        }

        private static void DrawModuleSimulation(ObjectBase unit)
        {
            var state = CecModuleSimulation.GetState(unit);
            if (!state.Known)
            {
                GUILayout.Label(CecConfig.SimulateRadarDamage
                    ? "<b>SPEAR simulation</b> · Air-search availability Unknown (unchanged)"
                    : "<b>SPEAR simulation</b> · Disabled");
                return;
            }
            var tier = CecCapability.GetPlatformProfile(unit).CecTier;
            var role = state.Role(tier);
            string label = role == CecRole.ReceiveOnly ? "Receive-Only" : role.ToString();
            GUILayout.Label($"<b>SPEAR simulation</b> · Air-search availability {state.Factor:P1} ({state.Intact}/{state.Total})");
            GUILayout.Label($"Configured {tier} → Effective {label}");
            if (role != CecRole.Offline)
                GUILayout.Label($"Peer resistance / range ×{state.Factor:0.###} · Track refresh +{state.Delay}s");
        }

        // Use the game's merged records, including Workshop overrides. These are
        // configuration values only. Never infer a connection from inherited system state.
        private static void DrawGameConfiguration(ObjectBase platform)
        {
            var data = platform._obp;
            var systems = data?._combatSystems;
            GUILayout.Label(CecEquipmentStatus.GameSummary(systems?.Count, data?._datalinkTier));
            if (systems == null || systems.Count == 0) return;

            if (GUILayout.Button(_showGameConfiguration ? "Hide game configuration" : "Show game configuration"))
                _showGameConfiguration = !_showGameConfiguration;
            if (!_showGameConfiguration) return;

            GUILayout.Label("Game tiers and SPEAR tiers use different scales. These entries describe configuration only.");
            for (int i = 0; i < systems.Count; i++)
            {
                var system = systems[i];
                string key = system?._systemName;
                string label = string.IsNullOrEmpty(key) ? "Unnamed" : key.Replace('<', '‹').Replace('>', '›');
                var record = string.IsNullOrEmpty(key) ? null : SystemLibraries.CombatSystems.Get(key);
                if (record == null)
                {
                    GUILayout.Label($"#{i + 1}   {label}   |   Record unknown");
                    continue;
                }

                string tier = record.IsAuthored("DatalinkTier") && record.DatalinkTier >= 0
                    ? record.DatalinkTier.ToString() : "Not specified";
                string source = record.IsAuthored("DatalinkSource")
                    ? (record.DatalinkSource ? "Yes" : "No") : "Default (not specified)";
                GUILayout.Label($"#{i + 1}   {label}   |   Game tier: {tier}   |   Source flag: {source}");
            }
        }

        private static CecEquipmentStatus ObserveEquipment(ObjectBase platform)
        {
            var status = new CecEquipmentStatus();
            var sensors = platform._obp?._sensorSystems;
            if (sensors == null) return status;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor == null) { status.Unknown++; continue; }
                status.Add(CecEquipmentStatus.Classify(sensor.IsOn.Value, sensor.Inoperable.Value, sensor.IsDestroyed));
            }
            return status;
        }

        private static void DrawEquipment(ObjectBase platform)
        {
            var sensors = platform._obp?._sensorSystems;
            if (sensors == null) return;
            for (int i = 0; i < sensors.Count; i++)
            {
                var sensor = sensors[i];
                if (sensor == null) { GUILayout.Label($"#{i + 1}   Unknown"); continue; }
                var state = CecEquipmentStatus.Classify(sensor.IsOn.Value, sensor.Inoperable.Value, sensor.IsDestroyed);
                string name = string.IsNullOrEmpty(sensor._systemName) ? "Unnamed" : sensor._systemName.Replace('<', '‹').Replace('>', '›');
                GUILayout.Label($"#{i + 1}   {name}   |   {state}");
            }
        }

        private static void DrawRadarSummary(ObjectBase platform)
        {
            var obp = platform?._obp;
            if (obp == null) return;

            int airOn = 0;
            if (obp._airSearchRadars != null)
            {
                for (int i = 0; i < obp._airSearchRadars.Count; i++)
                {
                    var r = obp._airSearchRadars[i];
                    if (r != null && r.IsOn.Value && !r.Inoperable.Value && !r.IsDestroyed) airOn++;
                }
            }

            int surfOn = 0;
            if (obp._surfaceSearchRadars != null)
            {
                for (int i = 0; i < obp._surfaceSearchRadars.Count; i++)
                {
                    var r = obp._surfaceSearchRadars[i];
                    if (r != null && r.IsOn.Value && !r.Inoperable.Value && !r.IsDestroyed) surfOn++;
                }
            }

            int fcrTotal = 0, fcrOn = 0;
            if (obp._sensorSystems != null)
            {
                for (int i = 0; i < obp._sensorSystems.Count; i++)
                {
                    if (obp._sensorSystems[i] is SensorSystemRadar r)
                    {
                        if (r._type == SensorSystemRadar.RadarType.Targeting || CecCapability.IsPureCwDishIlluminator(r._systemName))
                        {
                            fcrTotal++;
                            if (r.IsOn.Value && !r.Inoperable.Value && !r.IsDestroyed) fcrOn++;
                        }
                    }
                }
            }

            string airState = CecEquipmentStatus.ActivityLabel(obp._airSearchRadars?.Count, airOn);
            string surfaceState = CecEquipmentStatus.ActivityLabel(obp._surfaceSearchRadars?.Count, surfOn);
            string fcrState = CecEquipmentStatus.ActivityLabel(obp._sensorSystems == null ? (int?)null : fcrTotal, fcrOn);
            GUILayout.Label($"<b>Air Search:</b> {airState}  |  <b>Surface:</b> {surfaceState}  |  <b>FCR:</b> {fcrState}");

            if (obp._sensorSystems != null && obp._sensorSystems.Count > 0)
            {
                int builtInRadars = 0;
                int externalRadars = 0;
                int defaultRadars = 0;
                StringBuilder notable = null;
                HashSet<string> seenNames = null;

                for (int i = 0; i < obp._sensorSystems.Count; i++)
                {
                    if (!(obp._sensorSystems[i] is SensorSystemRadar r) || string.IsNullOrEmpty(r._systemName))
                        continue;

                    if (seenNames == null)
                        seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!seenNames.Add(r._systemName))
                        continue;

                    ProfileSourceInfo src = CecCapability.GetRadarProfileSource(r);
                    switch (src.Kind)
                    {
                        case ProfileSourceKind.External:
                            externalRadars++;
                            if (notable == null) notable = new StringBuilder();
                            if (notable.Length > 0) notable.Append(", ");
                            notable.Append($"{r._systemName} [{src.DisplayTag}]");
                            break;
                        case ProfileSourceKind.BuiltIn:
                            builtInRadars++;
                            break;
                        default:
                            defaultRadars++;
                            break;
                    }
                }

                if (builtInRadars + externalRadars + defaultRadars > 0)
                {
                    string summary = $"<b>Radar Profiles:</b> {builtInRadars} Built-in";
                    if (externalRadars > 0)
                        summary += $"  |  <color=#4FC3F7>{externalRadars} External</color>";
                    if (defaultRadars > 0)
                        summary += $"  |  <color=orange>{defaultRadars} Fallback (Default Tier 3)</color>";
                    GUILayout.Label(summary);

                    if (notable != null && notable.Length > 0)
                    {
                        GUILayout.Label($"<color=#4FC3F7><b>External Radars:</b> {notable}</color>");
                    }
                }
            }

            DrawMissileSummary(platform);
        }

        private static void DrawMissileSummary(ObjectBase platform)
        {
            var weaponSystems = platform?._obp?._weaponSystems;
            if (weaponSystems == null || weaponSystems.Count == 0) return;

            int builtInMissiles = 0;
            int externalMissiles = 0;
            int defaultMissiles = 0;
            StringBuilder notable = null;
            HashSet<string> seenIds = null;

            void InspectAmmo(AmmunitionParameters ap)
            {
                if (ap == null || ap._type != Ammunition.Type.Missile || string.IsNullOrEmpty(ap._ammunitionFileName))
                    return;

                if (seenIds == null)
                    seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!seenIds.Add(ap._ammunitionFileName))
                    return;

                ProfileSourceInfo src = CecCapability.GetMissileProfileSource(ap);
                switch (src.Kind)
                {
                    case ProfileSourceKind.External:
                        externalMissiles++;
                        if (notable == null) notable = new StringBuilder();
                        if (notable.Length > 0) notable.Append(", ");
                        notable.Append(ap._ammunitionFileName);
                        break;
                    case ProfileSourceKind.BuiltIn:
                        builtInMissiles++;
                        break;
                    default:
                        defaultMissiles++;
                        break;
                }
            }

            for (int i = 0; i < weaponSystems.Count; i++)
            {
                var ws = weaponSystems[i];
                if (ws == null) continue;
                InspectAmmo(ws._ammoForEngage?._ap);
                InspectAmmo(ws._ammunitionOnWeapon?._ap);

                var magList = ws._vwp?._associatedMagazine?._ammunitionList;
                if (magList != null)
                {
                    for (int j = 0; j < magList.Count; j++)
                        InspectAmmo(magList[j]?._ap);
                }

                if (ws is WeaponSystemHardpoint hp && hp._weapons != null)
                {
                    for (int j = 0; j < hp._weapons.Count; j++)
                        InspectAmmo(hp._weapons[j]?._ap);
                }
            }

            if (builtInMissiles + externalMissiles + defaultMissiles > 0)
            {
                string summary = $"<b>Missile Profiles:</b> {builtInMissiles} Built-in";
                if (externalMissiles > 0)
                    summary += $"  |  <color=#4FC3F7>{externalMissiles} External</color>";
                if (defaultMissiles > 0)
                    summary += $"  |  <color=orange>{defaultMissiles} Fallback (Default Tier 3)</color>";
                GUILayout.Label(summary);

                if (notable != null && notable.Length > 0)
                {
                    GUILayout.Label($"<color=#4FC3F7><b>External Missiles:</b> {notable}</color>");
                }
            }
        }

        private static void DrawExternalProfilesStatus()
        {
            ExternalProfileLoadSummary summary = CecExternalProfileLoader.GetSummary();
            string overridesStr = summary.AllowExternalOverrides ? "<color=yellow>Allowed</color>" : "<color=lime>Protected</color>";

            if (!summary.Enabled)
            {
                GUILayout.Label("<color=grey><b>External Profiles:</b> Disabled (EnableExternalProfiles=false)</color>");
                GUILayout.Space(4f);
                return;
            }

            int totalExt = summary.PlatformCount + summary.RadarCount + summary.MissileCount;
            string statusLine = !summary.Loaded
                ? "<color=yellow>Pending FileManager init</color>"
                : (totalExt > 0
                    ? $"<color=#4FC3F7>{summary.PlatformCount}P / {summary.RadarCount}R / {summary.MissileCount}M</color> ({summary.LoadedFileCount} file(s), {summary.LoadedModCount} mod(s))"
                    : $"<color=grey>0 loaded ({summary.ScannedModCount} mod(s) scanned)</color>");

            GUILayout.Label($"<b>External Profiles:</b> {statusLine}  |  <b>Built-ins:</b> {overridesStr}");

            if (summary.Warnings.Count > 0)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<color=orange><b>External Load Warnings ({summary.Warnings.Count}):</b></color>");
                if (GUILayout.Button(_showExternalWarnings ? "Hide" : "Show", GUILayout.Width(55f)))
                {
                    _showExternalWarnings = !_showExternalWarnings;
                }
                GUILayout.EndHorizontal();

                if (_showExternalWarnings)
                {
                    int maxDisplay = Math.Min(summary.Warnings.Count, 12);
                    for (int i = 0; i < maxDisplay; i++)
                    {
                        GUILayout.Label($"<color=orange>• {summary.Warnings[i]}</color>");
                    }
                    if (summary.Warnings.Count > maxDisplay)
                    {
                        GUILayout.Label($"<color=grey>... and {summary.Warnings.Count - maxDisplay} more (see BepInEx/LogOutput.log)</color>");
                    }
                }
            }

            GUILayout.Space(6f);
        }

        private static void ReloadExternalProfilesFromUi()
        {
            try
            {
                ExternalProfileLoadSummary s = CecExternalProfileLoader.Reload(reloadConfig: true);
                string msg = s.Enabled
                    ? $"Reloaded external profiles: {s.PlatformCount}P / {s.RadarCount}R / {s.MissileCount}M from {s.LoadedFileCount} file(s), {s.Warnings.Count} warning(s) (AllowExternalOverrides={s.AllowExternalOverrides})."
                    : "Reloaded config: External profiles are disabled (EnableExternalProfiles=false).";
                _lastReloadStatus = msg;
                LogToDm($"[CEC] {msg}", s.Warnings.Count > 0 ? "yellow" : "cyan");
            }
            catch (Exception ex)
            {
                _lastReloadStatus = $"Reload failed: {ex.Message}";
                LogToDm($"[CEC] Reload External Profiles failed: {ex.Message}", "red");
                CecPlugin.Log?.LogWarning($"[CEC] ReloadExternalProfilesFromUi error: {ex}");
            }
        }

        private static string FormatProfileSource(ProfileSourceInfo source)
        {
            switch (source.Kind)
            {
                case ProfileSourceKind.BuiltIn:
                    return "<color=lime>Built-in</color>";
                case ProfileSourceKind.External:
                    return $"<color=#4FC3F7>{source.DisplayTag}</color>";
                default:
                    return "<color=orange>Fallback (Default Tier 3)</color>";
            }
        }

        private static void ToggleShipEmcon(ObjectBase platform)
        {
            try
            {
                bool newEmcon = !platform.Emcon.Value;
                platform.setEMCON(newEmcon, message: true);
                LogToDm($"[CEC] Toggled EMCON for {platform.FullIDData()} -> {(newEmcon ? "ACTIVE (Radars Off)" : "INACTIVE (Radars On)")}", "yellow");
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] ToggleShipEmcon error: {ex.Message}");
            }
        }

        private static ObjectBase GetAimedOrHoveredTarget(ObjectBase selected, out bool isFallbackContact)
        {
            isFallbackContact = false;
            try
            {
                object att = GetActiveAttackingState();
                if (att != null)
                {
                    object targetItem = _attackingTargetItemField?.GetValue(att);
                    if (targetItem is SeapowerUI.MapUnitViewModel muvm
                        && muvm.Unit?.BaseObject != null
                        && !muvm.Unit.BaseObject.IsDestroyed)
                    {
                        return muvm.Unit.BaseObject;
                    }

                    if (_lastHoveredShooter == selected
                        && _lastHoveredTarget != null
                        && !_lastHoveredTarget.IsDestroyed)
                    {
                        return _lastHoveredTarget;
                    }
                }
            }
            catch {}

            var tasks = selected?._currentEngageTasks;
            if (tasks != null)
            {
                for (int i = 0; i < tasks.Count; i++)
                {
                    ObjectBase t = tasks[i]?._targetObject;
                    if (t != null && !t.IsDestroyed)
                        return t;
                }
            }

            var weaponSystems = selected?._obp?._weaponSystems;
            if (weaponSystems != null)
            {
                for (int i = 0; i < weaponSystems.Count; i++)
                {
                    WeaponSystem ws = weaponSystems[i];
                    if (ws != null && ws._executingEngageTask && ws._targetObject != null && !ws._targetObject.IsDestroyed)
                        return ws._targetObject;
                }
            }

            if (selected?._ai?._objectToAttack != null && !selected._ai._objectToAttack.IsDestroyed)
                return selected._ai._objectToAttack;

            var localVehicles = selected?._taskforce?.PlottingTable?.LocalVehicles;
            if (localVehicles != null)
            {
                ObjectBase bestHostile = null;
                float bestHostileDistSq = float.MaxValue;
                ObjectBase bestAny = null;
                float bestAnyDistSq = float.MaxValue;
                Vector3 shooterPos = selected.transform.position;

                foreach (var kvp in localVehicles)
                {
                    ObjectBase obj = kvp.Key;
                    Vehicle veh = kvp.Value;
                    if (obj == null || !obj || obj.transform == null || obj.IsDestroyed || !obj.isAirTarget() || obj._taskforce == selected._taskforce)
                        continue;

                    float distSq = (obj.transform.position - shooterPos).sqrMagnitude;
                    if (veh != null && veh.CurrentRelationship() == RelationsState.Hostile)
                    {
                        if (distSq < bestHostileDistSq)
                        {
                            bestHostileDistSq = distSq;
                            bestHostile = obj;
                        }
                    }
                    else if (distSq < bestAnyDistSq)
                    {
                        bestAnyDistSq = distSq;
                        bestAny = obj;
                    }
                }

                ObjectBase fallback = bestHostile ?? bestAny;
                if (fallback != null)
                {
                    isFallbackContact = true;
                    return fallback;
                }
            }

            return null;
        }

        private static Ammunition GetBestAawAmmoForDiagnostics(ObjectBase shooter, ObjectBase target)
        {
            Ammunition current = GetCurrentAmmunition(shooter);
            if (current?._ap != null)
                return current;

            if (shooter?.AmmunitionAmountDictionary == null || target == null || !target.isAirTarget())
                return null;

            float targetAlt = target.AltitudeOverClutter;
            Ammunition best = null;
            float bestRange = -1f;

            foreach (var kvp in shooter.AmmunitionAmountDictionary)
            {
                if (kvp.Value < 1)
                    continue;

                Ammunition ammo = shooter.getAmmunitionByName(kvp.Key);
                AmmunitionParameters ap = ammo?._ap;
                if (ap == null || ap._type != Ammunition.Type.Missile)
                    continue;
                if (ap._targetType != Ammunition.Target.AAW && ap._secondaryTargetType != Ammunition.Target.AAW)
                    continue;
                if (!ap._autoAttackOutsideAltitudes && targetAlt < ap._attackAltitudesInUnity.x)
                    continue;

                if (ap._launchRangesInUnity.y > bestRange)
                {
                    bestRange = ap._launchRangesInUnity.y;
                    best = ammo;
                }
            }

            return best;
        }

        private static string FormatRangeNm(float unityRange)
        {
            if (float.IsNaN(unityRange) || float.IsInfinity(unityRange) || unityRange >= 1e6f)
                return "Inf";
            if (unityRange < 0f)
                return $"{unityRange * 0.036285132f:F1}";
            return $"{unityRange * 0.036285132f:F1}";
        }

        private static bool IsTargetBeingProcessed(AI ai, ObjectBase target)
        {
            if (ai?._objectsBeingProcessed == null || target == null)
                return false;

            for (int i = 0; i < ai._objectsBeingProcessed.Count; i++)
            {
                if (ai._objectsBeingProcessed[i].obj == target)
                    return true;
            }
            return false;
        }

        private static void DrawAutoEngageDiagnostics(ObjectBase shooter, ObjectBase target, Ammunition diagAmmo)
        {
            GUILayout.Label("<color=cyan><b>=== AUTONOMOUS AI (WEAPONS FREE) ===</b></color>");
            if (shooter == null)
                return;

            try
            {
                AI ai = shooter._ai;
                string forceEmconStr = ai != null ? (ai._excludeFromAIRadarRoutine ? "<color=yellow>YES</color>" : "No") : "?";
                string ctrlStr = shooter.IsControllable ? "<color=lime>YES</color>" : "<color=red>NO</color>";
                string visMode = Singleton<OptionsManager>.InstanceExists()
                    ? Singleton<OptionsManager>.Instance.RequireVisionToEngage.ToString()
                    : "?";

                GUILayout.Label($"<b>WeaponStatus:</b> {shooter._weaponStatus}  |  <b>ForceEMCON:</b> {forceEmconStr}  |  <b>Ctrl:</b> {ctrlStr}  |  <b>VisionMode:</b> {visMode}");

                if (target == null)
                {
                    GUILayout.Label($"<b>Tasks:</b> {shooter._currentEngageTasks?.Count ?? 0}  |  <color=grey>No hostile/unknown air contact on taskforce plot.</color>");
                    return;
                }

                Vehicle veh = target.GetMapVehicle(shooter._taskforce);
                string relStr = veh != null ? veh.CurrentRelationship().ToString() : "None";
                string idStr = veh != null ? (veh.Identified.Value ? "<color=lime>YES</color>" : "<color=yellow>NO</color>") : "?";
                string liveStr = veh != null ? (veh.HasLiveTrack ? "<color=lime>YES</color>" : "<color=yellow>NO</color>") : "?";
                string tfRelStr = shooter._taskforce != null && target._taskforce != null
                    ? shooter._taskforce.RelationshipTo(target._taskforce).ToString()
                    : "?";
                GUILayout.Label($"<b>Contact Rel:</b> {relStr}  |  <b>ID:</b> {idStr}  |  <b>LiveTrack:</b> {liveStr}  |  <b>TF Rel:</b> {tfRelStr}");

                if (ai != null)
                {
                    bool processed = ai._processedObjects != null && ai._processedObjects.Contains(target);
                    bool orienting = IsTargetBeingProcessed(ai, target);
                    bool possible = ai._possibleTargetsWithPriorities != null && ai._possibleTargetsWithPriorities.ContainsKey(target);
                    int taskCount = shooter._currentEngageTasks?.Count ?? 0;

                    GUILayout.Label(
                        $"<b>AI Processed:</b> {(processed ? "<color=lime>YES</color>" : "<color=red>NO</color>")}  |  " +
                        $"<b>Orienting:</b> {(orienting ? "<color=yellow>YES</color>" : "No")}  |  " +
                        $"<b>In PossibleTargets:</b> {(possible ? "<color=lime>YES</color>" : "<color=red>NO</color>")}  |  " +
                        $"<b>Tasks:</b> {taskCount}");
                }

                if (diagAmmo?._ap != null)
                {
                    bool match = shooter.DoesAmmoMatchTarget(diagAmmo._ap, target, out _);
                    var ranges = shooter.GetMaxEngagementRanges(target, diagAmmo, requireOpenSensorChannel: false);
                    float distUnity = CecCapability.HorizontalDistance(shooter.transform.position, target.transform.position);

                    WeaponSystem ws = FindDiagnosticWeaponSystem(shooter, target, diagAmmo);
                    string freeGuideStr = "?";
                    string visMetStr = "?";
                    if (ws != null)
                    {
                        bool freeSensor = ws.HasFreeGuidingSensors(diagAmmo, target, canTurnOnSensor: false);
                        var opts = ObjectBase.HomeOnJamOptions(shooter, target, diagAmmo._ap);
                        bool visMet = ws.IsVisionRequirementMet(target, out _, opts, diagAmmo._ap);
                        freeGuideStr = freeSensor ? "<color=lime>YES</color>" : "<color=red>NO</color>";
                        visMetStr = visMet ? "<color=lime>YES</color>" : "<color=red>NO</color>";
                    }

                    GUILayout.Label(
                        $"<b>Ammo:</b> {diagAmmo._ap._ammunitionFileName}  |  " +
                        $"<b>Match:</b> {(match ? "<color=lime>YES</color>" : "<color=red>NO</color>")}  |  " +
                        $"<b>FreeGuide:</b> {freeGuideStr}  |  " +
                        $"<b>VisionMet:</b> {visMetStr}");
                    GUILayout.Label(
                        $"<b>Ranges (nmi):</b> Dist={distUnity * 0.036285132f:F1}  |  Kin={FormatRangeNm(ranges.KinematicRange)}  |  Sens={FormatRangeNm(ranges.SensorRange)}  |  Terr={FormatRangeNm(ranges.TerrainRange)}");
                }
            }
            catch (Exception ex)
            {
                GUILayout.Label($"<color=red>AI Diagnostics error: {ex.Message}</color>");
            }
        }

        private static Ammunition GetCurrentAmmunition(ObjectBase selected)
        {
            if (selected == null) return null;
            try
            {
                object att = GetActiveAttackingState();
                if (att != null)
                {
                    if (_attackingAmmoProp?.GetValue(att) is Ammunition directAmmo && directAmmo._ap != null)
                        return directAmmo;

                    string ammoName = _attackingAmmoNameProp?.GetValue(att) as string;
                    if (!string.IsNullOrEmpty(ammoName))
                    {
                        Ammunition byName = selected.getAmmunitionByName(ammoName);
                        if (byName != null)
                            return byName;
                    }

                    if (_lastHoveredShooter == selected && _lastHoveredAmmo != null)
                        return _lastHoveredAmmo;
                }
            }
            catch {}

            var tasks = selected._currentEngageTasks;
            if (tasks != null)
            {
                for (int i = 0; i < tasks.Count; i++)
                {
                    Ammunition taskAmmo = tasks[i]?._ammunition;
                    if (taskAmmo?._ap != null)
                        return taskAmmo;
                }
            }

            var weaponSystems = selected._obp?._weaponSystems;
            if (weaponSystems != null)
            {
                for (int i = 0; i < weaponSystems.Count; i++)
                {
                    WeaponSystem ws = weaponSystems[i];
                    if (ws != null && ws._executingEngageTask && ws._ammoForEngage?._ap != null)
                        return ws._ammoForEngage;
                }
            }

            return null;
        }

        private static void DrawWeaponStateSummary(ObjectBase shooter, ObjectBase target, Ammunition ammo)
        {
            WeaponSystem ws = FindDiagnosticWeaponSystem(shooter, target, ammo);
            if (ws == null)
                return;

            string section = ws._sectionName ?? ws._name ?? "Weapon";
            string sysName = ws._systemName ?? "?";
            GUILayout.Label($"<b>Weapon State:</b> {section} ({sysName}) -> {FormatEngageState(ws)}  |  <b>Exec:</b> {(ws._executingEngageTask ? "YES" : "No")}  |  <b>Aligned:</b> {(ws._sensorPreLaunchAligned ? "YES" : "No")}");

            if (target != null && !target.IsDestroyed)
            {
                try
                {
                    float relDeg = ComputeRelativeBearingDeg(shooter, target.transform.position);
                    bool inArc = ws.targetIsInFiringArc(target.transform.position);
                    string arcStr = FormatFiringArcs(ws._vwp);
                    GUILayout.Label($"<b>Target Bearing:</b> {relDeg:+0.0;-0.0;0.0}°  |  <b>Firing Arc:</b> {arcStr} ({(inArc ? "<color=lime>IN ARC</color>" : "<color=red>OUT OF ARC</color>")})");
                }
                catch (Exception ex)
                {
                    CecPlugin.Log?.LogDebug($"[CEC] DrawWeaponStateSummary arc check failed: {ex.Message}");
                }
            }
        }

        private static WeaponSystem FindDiagnosticWeaponSystem(ObjectBase shooter, ObjectBase target, Ammunition ammo)
        {
            var weaponSystems = shooter?._obp?._weaponSystems;
            if (weaponSystems == null)
                return null;

            WeaponSystem firstExecuting = null;
            for (int i = 0; i < weaponSystems.Count; i++)
            {
                WeaponSystem ws = weaponSystems[i];
                if (ws == null || !ws._executingEngageTask)
                    continue;

                if (target == null || ws._targetObject == target)
                    return ws;

                if (firstExecuting == null)
                    firstExecuting = ws;
            }

            if (firstExecuting != null)
                return firstExecuting;

            string ammoName = ammo?._ap?._ammunitionFileName;
            if (string.IsNullOrEmpty(ammoName))
                return null;

            for (int i = 0; i < weaponSystems.Count; i++)
            {
                WeaponSystem ws = weaponSystems[i];
                if (ws == null || ws.Inoperable.Value || ws._isOffline || ws._isEmpty)
                    continue;

                if (ws.getLoadedAmmoCount(ammoName) > 0 || ws.getMagazineAmmoCount(ammoName) > 0)
                    return ws;
            }

            return null;
        }

        private static float ComputeRelativeBearingDeg(ObjectBase shooter, Vector3 targetPos)
        {
            if (shooter.IsAirUnit)
            {
                Transform frame = shooter._obp?._visibleObjectsParent != null
                    ? shooter._obp._visibleObjectsParent.transform
                    : shooter.transform;
                Vector3 local = frame.InverseTransformDirection(targetPos - frame.position);
                return Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            }

            Vector3 delta = targetPos - shooter.transform.position;
            return Mathf.DeltaAngle(shooter.transform.eulerAngles.y, Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg);
        }

        private static string FormatFiringArcs(WeaponParameters vwp)
        {
            var arcs = vwp?._firingArcs;
            if (arcs == null || arcs.Count == 0 || arcs[0] == Vector2.zero)
                return "360°";

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < arcs.Count; i++)
            {
                if (arcs[i] == Vector2.zero)
                    continue;
                if (sb.Length > 0)
                    sb.Append(", ");
                sb.Append($"{arcs[i].x:0.#}°..{arcs[i].y:0.#}°");
            }
            return sb.Length > 0 ? sb.ToString() : "360°";
        }

        private static string FormatEngageState(WeaponSystem ws)
        {
            WeaponSystem.EngageState state = ws._engageState;
            if (!ws._executingEngageTask)
                return $"<color=grey>{state}</color>";

            switch (state)
            {
                case WeaponSystem.EngageState.Launch:
                case WeaponSystem.EngageState.LaunchingSalvo:
                case WeaponSystem.EngageState.Firing:
                    return $"<color=lime>{state}</color>";

                case WeaponSystem.EngageState.TargetIsNotInFiringArcs:
                case WeaponSystem.EngageState.TargetIsNotInVerticalArc:
                case WeaponSystem.EngageState.TargetTooFar:
                case WeaponSystem.EngageState.TargetTooFarToOpenSystem:
                case WeaponSystem.EngageState.NoLOSToTarget:
                case WeaponSystem.EngageState.TargetIsBeyondFCRHorizon:
                case WeaponSystem.EngageState.TargetIsNotDetectableByFCR:
                case WeaponSystem.EngageState.TargetIsNotDetectableBySearchSensor:
                case WeaponSystem.EngageState.MissileCanNotReachTarget:
                case WeaponSystem.EngageState.PrelaunchSensorAlignment:
                case WeaponSystem.EngageState.PrelaunchSensorCheck:
                case WeaponSystem.EngageState.LauncherTooLow:
                case WeaponSystem.EngageState.LauncherTooHigh:
                case WeaponSystem.EngageState.TargetTooClose:
                case WeaponSystem.EngageState.EngagementNotAllowed:
                case WeaponSystem.EngageState.NotInRearAspect:
                    return $"<color=red>{state}</color>";

                default:
                    return $"<color=yellow>{state}</color>";
            }
        }

        public static void LogToDm(string message, string color = "lime")
        {
            try
            {
                DM.Log(message, DM.EventLogFilters.General, color);
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] DM.Log error: {ex.Message}");
            }
        }

        private static void SendSnapshotToDmLog(ObjectBase shooter, ObjectBase target)
        {
            if (shooter == null)
            {
                LogToDm("[CEC] Snapshot: No shooter selected.", "red");
                return;
            }

            StringBuilder sb = new StringBuilder();
            var shooterProf = CecCapability.GetPlatformProfile(shooter);
            var shooterSrc = CecCapability.GetPlatformProfileSource(shooter);
            sb.Append($"[CEC Diagnostic] Shooter: {shooter.FullIDData()} | Tier: {shooterProf.CecTier} | Source: {shooterSrc.DisplayTag}");
            if (target != null)
            {
                bool localSight = CecCapability.HasLocalRadarSight(shooter, target);
                var consort = CecCapability.FindBestTrackingCooperator(shooter, target, enforceReach: false);
                sb.Append($" | Target: {target.FullIDData()} | LocalSight: {localSight}");
                if (consort != null)
                {
                    bool inReach = CecConfig.RealisticDatalinkHorizon
                        ? CecCapability.EvaluateInteraction(shooter, consort) != InteractionTier.Incompatible
                        : CecCapability.ArePlatformsInDatalinkReach(shooter, consort,
                            CecCapability.HorizontalDistance(shooter.transform.position, consort.transform.position));
                    sb.Append($" | Consort: {consort.FullIDData()} (InReach: {inReach})");
                }
                else
                {
                    sb.Append(" | Consort: None");
                }
            }

            var wpnAmmo = GetCurrentAmmunition(shooter);
            var ws = FindDiagnosticWeaponSystem(shooter, target, wpnAmmo);
            if (ws != null)
            {
                sb.Append($" | Wpn: {ws._sectionName ?? ws._name}={ws._engageState} (Exec:{ws._executingEngageTask}, Aligned:{ws._sensorPreLaunchAligned}");
                if (target != null && !target.IsDestroyed)
                {
                    try
                    {
                        bool inArc = ws.targetIsInFiringArc(target.transform.position);
                        sb.Append($", InArc:{inArc}");
                    }
                    catch {}
                }
                sb.Append(")");
            }

            try
            {
                AI ai = shooter._ai;
                sb.Append($" | AI[WS={shooter._weaponStatus}, ForceEMCON={(ai != null ? ai._excludeFromAIRadarRoutine.ToString() : "?")}");
                if (target != null && !target.IsDestroyed)
                {
                    Vehicle veh = target.GetMapVehicle(shooter._taskforce);
                    string rel = veh != null ? veh.CurrentRelationship().ToString() : "None";
                    string id = veh != null ? veh.Identified.Value.ToString() : "?";
                    string live = veh != null ? veh.HasLiveTrack.ToString() : "?";
                    bool proc = ai?._processedObjects != null && ai._processedObjects.Contains(target);
                    bool poss = ai?._possibleTargetsWithPriorities != null && ai._possibleTargetsWithPriorities.ContainsKey(target);
                    sb.Append($", Rel={rel}, ID={id}, Live={live}, Proc={proc}, Poss={poss}");

                    Ammunition diagAmmo = GetBestAawAmmoForDiagnostics(shooter, target);
                    if (diagAmmo?._ap != null)
                    {
                        bool match = shooter.DoesAmmoMatchTarget(diagAmmo._ap, target, out _);
                        var ranges = shooter.GetMaxEngagementRanges(target, diagAmmo, requireOpenSensorChannel: false);
                        sb.Append($", Ammo={diagAmmo._ap._ammunitionFileName}, Match={match}, Kin={FormatRangeNm(ranges.KinematicRange)}, Sens={FormatRangeNm(ranges.SensorRange)}");

                        WeaponSystem diagWs = FindDiagnosticWeaponSystem(shooter, target, diagAmmo);
                        if (diagWs != null)
                        {
                            bool freeGuide = diagWs.HasFreeGuidingSensors(diagAmmo, target, canTurnOnSensor: false);
                            var opts = ObjectBase.HomeOnJamOptions(shooter, target, diagAmmo._ap);
                            bool visMet = diagWs.IsVisionRequirementMet(target, out _, opts, diagAmmo._ap);
                            sb.Append($", Vis={visMet}, FreeGuide={freeGuide}");
                        }
                    }
                }
                sb.Append("]");
            }
            catch (Exception ex)
            {
                sb.Append($" | AI[Err:{ex.Message}]");
            }

            string logLine = sb.ToString();
            LogToDm(logLine, "cyan");
            CecPlugin.Log?.LogInfo(logLine);
        }

        private static string FormatTier(CecTier tier)
        {
            switch (tier)
            {
                case CecTier.Tier1: return "<color=lime>Tier 1 (Full CEC / NIFC-CA)</color>";
                case CecTier.Tier2: return "<color=yellow>Tier 2 (Cue Only / Handoff)</color>";
                case CecTier.Tier3: return "<color=orange>Tier 3 (Organic Only / Standalone)</color>";
                default: return "<color=grey>Tier 0 (No Datalink)</color>";
            }
        }

        private static string FormatDatalinks(DatalinkStandard links)
        {
            if (links == DatalinkStandard.None) return "None";
            List<string> names = new List<string>();
            foreach (DatalinkStandard s in CecDataTables.GetIndividualStandards(links))
            {
                names.Add(s.ToString());
            }
            return string.Join(", ", names);
        }

        private static string CleanTagForDisplay(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return "None";
            return tag.Replace("<LineBreak/>", " ")
                .Replace("<Run Foreground=\"#81C784\">", "[")
                .Replace("<Run Foreground=\"#FFF176\">", "[")
                .Replace("<Run Foreground=\"#4FC3F7\">", "[")
                .Replace("</Run>", "]");
        }
    }

    /// <summary>
    /// Patches Sea Power's Developer Menu (<see cref="SeaPower.DM"/>) to inject CEC options into F10 UI.
    /// </summary>
    [HarmonyPatch]
    public static class DmIntegrationPatches
    {
        [HarmonyPatch(typeof(DM), "MenuWindow")]
        [HarmonyPostfix]
        public static void MenuWindowPostfix()
        {
            try
            {
                // Sea Power MenuWindow grid layout:
                // num = 15f; num2 = 35f; num3 = 15f; num4 = 7f; num5 = 92f; num6 = 4f;
                // Row 7 (num4 = 7f) has Col 0 (Missile Test), Col 1 (Light AI Log), Col 2 (Map Labels), Col 3 (Airbases); Col 4 is empty.
                float num = 15f;
                float num2 = 35f;
                float num3 = 15f;
                float num4 = 7f;
                float num5 = 92f;
                float num6 = 4f;

                Rect cecBtnRect = new Rect(4f * (num5 + num6) + num, num3 + num2 * num4, num5, 20f);
                if (GUI.Button(cecBtnRect, CecDebugOverlay.IsOpen ? "<color=lime>CEC Datalink</color>" : "CEC Datalink"))
                {
                    CecDebugOverlay.ToggleOpen();
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] MenuWindowPostfix error: {ex.Message}");
            }
        }

        [HarmonyPatch(typeof(DM), "DoToolbarWindow")]
        [HarmonyPrefix]
        public static void DoToolbarWindowPrefix()
        {
            try
            {
                if (!DM._showToolbar)
                    return;

                // Top developer toolbar: place compact CEC toggle in the empty slot below the "All"/"UI" state label
                // (after Obj at x=502..532, left of the control-buttons toggle at x=585), before GUI.DragWindow runs.
                Rect btnRect = new Rect(535f, 25f, 46f, 20f);
                if (GUI.Button(btnRect, CecDebugOverlay.IsOpen ? "<color=lime>CEC</color>" : "CEC"))
                {
                    CecDebugOverlay.ToggleOpen();
                }
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] DoToolbarWindowPrefix error: {ex.Message}");
            }
        }

        [HarmonyPatch(typeof(DM), "drawAll")]
        [HarmonyPostfix]
        public static void DrawAllPostfix()
        {
            try
            {
                CecDebugOverlay.RenderOverlayGui(fromDmDrawAll: true);
            }
            catch (Exception ex)
            {
                CecPlugin.Log?.LogWarning($"[CEC] DrawAllPostfix error: {ex.Message}");
            }
        }
    }
}
