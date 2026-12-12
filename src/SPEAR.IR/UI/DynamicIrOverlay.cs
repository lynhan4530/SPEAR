#nullable disable
using System;
using System.Collections.Generic;
using System.Text;
using DynamicIrMod.Thermal;
using SeaPower;
using UnityEngine;

namespace DynamicIrMod.UI
{
    /// <summary>
    /// Live F10 / Ctrl+Shift+F11 diagnostic overlay (Window ID 8943) displaying
    /// selected unit IR tier, dual-band breakdown, 3-aspect detection ranges,
    /// mounted IR sensors, and recent IRST calculation telemetry.
    /// </summary>
    internal sealed class DynamicIrOverlay : MonoBehaviour
    {
        private const int WindowId = 8943;
        private const int TelemetryCapacity = 16;

        internal struct TelemetryEntry
        {
            public string SensorName;
            public string TargetName;
            public float DistanceNM;
            public float MaxRangeNM;
            public float AspectDeg;
            public float Mach;
            public bool HotBurn;
            public bool IsFire;
            public bool IsLookDown;
            public bool IsSunGlare;
            public float SeekerScale;
        }

        private static readonly TelemetryEntry[] _telemetry = new TelemetryEntry[TelemetryCapacity];
        private static int _telemetryHead;
        private static int _telemetryCount;

        private static readonly IrSensorProfile _refModernIrst = new IrSensorProfile(
            IrSensorBandClass.ModernDualBand, 0.55f, 0.45f, 1.00f, 85f * ThermalPhysicsMath.NMToUnity);

        private static readonly IrSensorProfile _refOls27 = new IrSensorProfile(
            IrSensorBandClass.EarlyMwir, 0.85f, 0.15f, 0.60f, 55f * ThermalPhysicsMath.NMToUnity);

        private static readonly IrSeekerProfile _refAim9m = new IrSeekerProfile(
            IrSeekerGeneration.AllAspectCooledMwir, 0.80f, 0.20f, 0.55f, 1.85f);

        private static DynamicIrOverlay _instance;
        private Rect _windowRect = new Rect(40f, 80f, 600f, 560f);
        private Vector2 _scrollPos;
        private readonly StringBuilder _sb = new StringBuilder(1024);
        private double _nextEngageUiTime;
        private string _liveEngageGateText = string.Empty;

        private GUIStyle _richLabel;
        private GUIStyle _headerLabel;
        private GUIStyle _richToggle;
        private GUIStyle _tableBox;

        private void EnsureStyles()
        {
            if (_richLabel == null)
            {
                _richLabel = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    wordWrap = true
                };
            }

            if (_headerLabel == null)
            {
                _headerLabel = new GUIStyle(GUI.skin.label)
                {
                    richText = true,
                    fontStyle = FontStyle.Bold
                };
            }

            if (_richToggle == null)
            {
                _richToggle = new GUIStyle(GUI.skin.toggle)
                {
                    richText = true
                };
            }

            if (_tableBox == null)
            {
                _tableBox = new GUIStyle(GUI.skin.box)
                {
                    richText = true,
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = false
                };
            }
        }

        private bool StyledToggle(bool value, string text)
        {
            string colored = value
                ? $"<color=#A6FFA6>{text}</color>"
                : $"<color=#8E99A8>{text}</color>";
            return GUILayout.Toggle(value, colored, _richToggle);
        }

        public static bool IsVisible { get; set; }

        public static void EnsureHostExists()
        {
            if (_instance != null)
                return;

            var go = new GameObject("DynamicIrOverlayHost");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<DynamicIrOverlay>();
        }

        internal static void ReleaseHost()
        {
            if (_instance != null)
                Destroy(_instance.gameObject);
        }

        public static void ClearTelemetry()
        {
            _telemetryHead = 0;
            _telemetryCount = 0;
            if (_instance != null)
            {
                _instance._nextEngageUiTime = 0.0;
                _instance._liveEngageGateText = string.Empty;
            }
        }

        public static void RecordTelemetry(
            string sensorName,
            string targetName,
            float distanceNM,
            float maxRangeNM,
            float aspectDeg,
            float mach,
            bool hotBurn,
            float seekerScale,
            bool isFire = false,
            bool isLookDown = false,
            bool isSunGlare = false)
        {
            _telemetry[_telemetryHead] = new TelemetryEntry
            {
                SensorName = sensorName,
                TargetName = targetName,
                DistanceNM = distanceNM,
                MaxRangeNM = maxRangeNM,
                AspectDeg = aspectDeg,
                Mach = mach,
                HotBurn = hotBurn,
                IsFire = isFire,
                IsLookDown = isLookDown,
                IsSunGlare = isSunGlare,
                SeekerScale = seekerScale
            };
            _telemetryHead = (_telemetryHead + 1) % TelemetryCapacity;
            if (_telemetryCount < TelemetryCapacity)
                _telemetryCount++;
        }

        private void Update()
        {
            if (DynamicIrConfig.EnableOverlay)
            {
                bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (ctrl && shift && Input.GetKeyDown(KeyCode.F11))
                {
                    IsVisible = !IsVisible;
                }
            }

            UpdateEngageGateDiagnostics();
        }

        private void UpdateEngageGateDiagnostics()
        {
            double nowUnscaled = Time.unscaledTimeAsDouble;
            if (nowUnscaled < _nextEngageUiTime)
                return;

            _nextEngageUiTime = nowUnscaled + 1.0;

            if (!DynamicIrConfig.EnableDynamicIR || Singleton<RenderPosition>.Instance == null)
            {
                _liveEngageGateText = string.Empty;
                return;
            }

            try
            {
                if (!(Singleton<RenderPosition>.Instance.getSelectedObject() is Aircraft ac)
                    || !ac.IsPlayerObject
                    || ac._currentEngageTasks == null
                    || ac._currentEngageTasks.Count == 0)
                {
                    _liveEngageGateText = string.Empty;
                    return;
                }

                EngageTask irTask = null;
                for (int i = 0; i < ac._currentEngageTasks.Count; i++)
                {
                    EngageTask t = ac._currentEngageTasks[i];
                    if (t != null
                        && t._targetObject != null
                        && t._ammunition != null
                        && t._ammunition._ap != null
                        && t._ammunition._ap.GuidanceTypeForTarget(t._targetObject) == AmmunitionParameters.GuidanceType.IRHoming)
                    {
                        irTask = t;
                        break;
                    }
                }

                if (irTask == null)
                {
                    _liveEngageGateText = string.Empty;
                    return;
                }

                ObjectBase tgt = irTask._targetObject;
                Vector3 ownPos = ac.transform.position;
                Vector3 tgtPos = tgt.transform.position;
                float dist3d = Vector3.Distance(ownPos, tgtPos);
                float dx = tgtPos.x - ownPos.x;
                float dz = tgtPos.z - ownPos.z;
                float distFlat = Mathf.Sqrt(dx * dx + dz * dz);

                bool beyond = ac.EngageTaskBeyondShotRange(irTask);
                ObjectBase.EngagementRange rough = ac.GetMaxEngagementRanges(tgt, irTask._ammunition, requireOpenSensorChannel: false, shortCircuitTerrainCheck: true, usePreciseKinematics: false);
                ObjectBase.EngagementRange precise = ac.GetMaxEngagementRanges(tgt, irTask._ammunition, requireOpenSensorChannel: false, shortCircuitTerrainCheck: true, usePreciseKinematics: true);

                WeaponSystemHardpoint activeHp = null;
                if (ac._obp != null && ac._obp._weaponSystems != null)
                {
                    for (int i = 0; i < ac._obp._weaponSystems.Count; i++)
                    {
                        if (ac._obp._weaponSystems[i] is WeaponSystemHardpoint hp && hp._executingEngageTask)
                        {
                            activeHp = hp;
                            break;
                        }
                    }
                }

                string launcherName = ac.Name != null ? ac.Name.Value : ac.name;
                string targetName = tgt.Name != null ? tgt.Name.Value : tgt.name;
                string ammoName = irTask._ammunition._ap._ammunitionFileName ?? "?";
                string hpState = activeHp != null ? activeHp._engageState.ToString() : (beyond ? "BeyondShotRange" : "Queued");
                string limSensName = rough.SensorData.Sensor != null ? rough.SensorData.Sensor._systemName : "None";

                _liveEngageGateText =
                    $"Target={targetName} ({ammoName}) | Dist={Patches.UncagedIrSeekerPatch.FormatRangeNm(dist3d)} Flat={Patches.UncagedIrSeekerPatch.FormatRangeNm(distFlat)}\n" +
                    $"Gate={hpState} | Beyond={beyond} | KinRough={Patches.UncagedIrSeekerPatch.FormatRangeNm(rough.KinematicRange)} KinPrecise={Patches.UncagedIrSeekerPatch.FormatRangeNm(precise.KinematicRange)}\n" +
                    $"Sens={Patches.UncagedIrSeekerPatch.FormatRangeNm(rough.SensorRange)} WpnSeeker={Patches.UncagedIrSeekerPatch.FormatRangeNm(rough.SensorData.WeaponSensorLimit)} LimSens={limSensName}({Patches.UncagedIrSeekerPatch.FormatRangeNm(rough.SensorData.SensorData.Distance)}) | Uncaged={Patches.UncagedIrSeekerPatch.BypassCount}/{Patches.UncagedIrSeekerPatch.PassthroughCount}";
            }
            catch
            {
                _liveEngageGateText = string.Empty;
            }
        }

        private void OnGUI()
        {
            if (!IsVisible || !DynamicIrConfig.EnableOverlay)
                return;

            _windowRect = GUI.Window(WindowId, _windowRect, DrawWindow, $"SP_DynamicIR v{DynamicIrPlugin.PluginVersion} [Ctrl+Shift+F11]");
        }

        private void DrawWindow(int id)
        {
            EnsureStyles();
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, GUILayout.Width(580f), GUILayout.Height(520f));
            try
            {
                GUILayout.BeginHorizontal();
                string statusBanner = ExtendedGuidanceDetector.IsLoaded
                    ? (Patches.EgIrSeekerBridge.IsActive
                        ? "<color=#7CFF7C>ExtendedGuidance: DETECTED</color> <color=#B8C2CC>(Synergy + Seeker Sync ON, Flare yielded)</color>"
                        : "<color=#FFD166>ExtendedGuidance: DETECTED</color> <color=#B8C2CC>(Synergy ON, Flare hook yielded)</color>")
                    : "<color=#88D8FF>ExtendedGuidance: Not Loaded</color> <color=#B8C2CC>(Vanilla Synergy + Flare hook ON)</color>";
                GUILayout.Label(statusBanner, _richLabel);
                if (GUILayout.Button("Close", GUILayout.Width(60f)))
                    IsVisible = false;
                GUILayout.EndHorizontal();

                if (DynamicIrPlugin.PatchErrors.Count > 0)
                {
                    GUILayout.Label($"<color=#FF6B6B>Patch Errors ({DynamicIrPlugin.PatchErrors.Count}): {DynamicIrPlugin.PatchErrors[0]}</color>", _richLabel);
                }

                GUILayout.Space(4f);
                DynamicIrConfig.EnableDynamicIR = StyledToggle(DynamicIrConfig.EnableDynamicIR, "Master Enable Dynamic IR");
                GUILayout.BeginHorizontal();
                DynamicIrConfig.EnableIrstOverhaul = StyledToggle(DynamicIrConfig.EnableIrstOverhaul, "IRST/FLIR Overhaul");
                DynamicIrConfig.EnableSeekerSynergy = StyledToggle(DynamicIrConfig.EnableSeekerSynergy, "IR Seeker Synergy");
                DynamicIrConfig.EnableDynamicFlares = StyledToggle(DynamicIrConfig.EnableDynamicFlares, "Dynamic Flares");
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                DynamicIrConfig.EnableUncagedIrSeeker = StyledToggle(DynamicIrConfig.EnableUncagedIrSeeker, "Uncaged IR EMCON");
                DynamicIrConfig.EnablePhase2VesselsAndHelos = StyledToggle(DynamicIrConfig.EnablePhase2VesselsAndHelos, "Ships/Fires & Helos (P2)");
                DynamicIrConfig.EnableEnvironmentalEffects = StyledToggle(DynamicIrConfig.EnableEnvironmentalEffects, "Env Clutter & Sun (P4)");
                DynamicIrConfig.EnableSunSpoofing = StyledToggle(DynamicIrConfig.EnableSunSpoofing, "Chase the Sun");
                GUILayout.EndHorizontal();

                ObjectBase selected = Singleton<RenderPosition>.Instance != null
                    ? Singleton<RenderPosition>.Instance.getSelectedObject()
                    : null;
                Vector3 envSamplePos = selected != null
                    ? selected.getUnityPosition()
                    : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);

                string clouds = Singleton<SeaPower.Environment>.Instance != null
                    ? (Singleton<SeaPower.Environment>.Instance.CloudsCoverage ?? "clear")
                    : "clear";
                string envStatus;
                DynamicSky sky = Singleton<DynamicSky>.Instance;
                if (TargetThermalEngine.TryGetSunAngles(envSamplePos, out float sunAz, out float sunEl, out float sunInt, out float sunVis))
                {
                    string visTag = sunVis > 0.50f
                        ? "<color=#FFD166>[Clear]</color>"
                        : (sunVis > 0.10f ? "<color=#FFB347>[Hazy]</color>" : "<color=#A8B2C1>[Cloud-Blocked]</color>");
                    envStatus = $"<color=#FFD166>Env: Day</color> (Sun <color=#FFE066>{sunInt * 100f:F0}%</color>, Az {sunAz:F0}° El {sunEl:F0}° {visTag}) | Clouds: <color=#CFE2FF>{clouds}</color>";
                }
                else if (TargetThermalEngine.IsSkyReady(sky))
                {
                    float envSun = Mathf.Clamp01(sky.getSunlightIntensity());
                    envStatus = sky.IsDayTime()
                        ? $"<color=#FFD166>Env: Day</color> (Sun {envSun * 100f:F0}%) | Clouds: <color=#CFE2FF>{clouds}</color>"
                        : $"<color=#9EC5FF>Env: Night (+IR Contrast</color>, Sun {envSun * 100f:F0}%) | Clouds: <color=#CFE2FF>{clouds}</color>";
                }
                else
                {
                    envStatus = $"<color=#A8B2C1>Env: Loading sky...</color> | Clouds: <color=#CFE2FF>{clouds}</color>";
                }
                GUILayout.Label(envStatus, _richLabel);
                if (Patches.SunSeekerSpoofPatch.TotalSunSpoofs > 0)
                {
                    GUILayout.Label($"<color=#FFD93D><b>Sun Spoofs: {Patches.SunSeekerSpoofPatch.TotalSunSpoofs}</b></color> | <color=#FFE89E>{Patches.SunSeekerSpoofPatch.LastSunSpoofSummary}</color>", _richLabel);
                }

                GUILayout.Space(8f);

                if (selected == null)
                {
                    GUILayout.Label("Selected Unit: <None> — Click any aircraft, missile, ship, or helicopter.");
                }
                else
                {
                    DrawSelectedUnitSection(selected);
                }

                GUILayout.Space(8f);
                DrawTelemetrySection();
            }
            finally
            {
                GUILayout.EndScrollView();
            }
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
        }

        private void DrawSelectedUnitSection(ObjectBase selected)
        {
            string unitName = selected.Name != null ? selected.Name.Value : selected.name;
            string iniName = selected._obp != null ? selected._obp._objectIniName : "?";
            float irSig = selected._sensorData != null ? selected._sensorData._irSignatureValue : -1f;
            float altM = Mathf.Max(0f, selected.getUnityPosition().y * ThermalPhysicsMath.UnityToMeters);
            float altFt = altM * 3.28084f;
            float speedMps = TargetThermalEngine.ResolveSpeedMps(selected);
            float mach = speedMps / Mathf.Max(280f, Atmosphere.SpeedOfSound(Mathf.Min(altM, 32000f)));

            GUILayout.Label($"<color=#66E0FF>=== Selected: {unitName} ({selected._type}) ===</color>", _headerLabel);
            GUILayout.Label($"<color=#D0DAE5>INI: {iniName} | Alt: {altFt:F0} ft | Speed: {selected._velocityInKnots:F0} kn (M{mach:F2}) | IRSignature: {irSig:G4}</color>", _richLabel);

            if (selected is Aircraft || selected is Helicopter)
            {
                string dircmSuite = DircmEquipmentCatalog.GetSuiteName(selected.getObjectIniName());
                GUILayout.Label(dircmSuite != null
                    ? $"EO/IR DIRCM (equipment): <color=#7CFF7C>{dircmSuite}</color>"
                    : "EO/IR DIRCM (equipment): <color=#A8B2C1>No catalog entry</color>", _richLabel);
            }

            if (ThermalProfileCatalog.IsCoveredTarget(selected))
            {
                TargetThermalProfile profile = ThermalProfileCatalog.GetOrCreateUnitProfile(selected);
                TargetThermalEngine.AircraftThermalState acState = default;
                float shipFireUnits = 0f;
                string propulsionLine;
                if (selected is Aircraft ac)
                {
                    acState = TargetThermalEngine.GetOrUpdateAircraftThermalState(ac, in profile);
                    float effPct = (acState.SmoothedDry + 0.50f * acState.AbPlume) * 100f;
                    bool targetAb = TargetThermalEngine.IsAircraftAfterburner(ac, in profile);
                    string abStatus = targetAb
                        ? (acState.AbPlume >= 0.92f
                            ? "<color=#FF6B4A><b>FULL</b></color>"
                            : $"<color=#FF8C42>Spooling {acState.AbPlume * 100f:F0}%</color>")
                        : (acState.NozzleHeat > 0.05f
                            ? $"<color=#FFB347>Cooling {acState.NozzleHeat * 100f:F0}%</color>"
                            : "<color=#A8B2C1>OFF</color>");
                    propulsionLine = $"EngineOn={ac.engineOn} | Thrust={effPct:F0}% | AB={abStatus}";
                }
                else if (selected is Missile ms)
                {
                    string sunTag = string.Empty;
                    if (Patches.SunSeekerSpoofPatch.TryGetMissileSunDebug(ms.UniqueID, out bool chasingSun, out float prog, out float offSunDeg))
                    {
                        sunTag = chasingSun
                            ? " | <color=#FFD93D><b>[CHASING SUN!]</b></color>"
                            : $" | <color=#FFE066>Sun {offSunDeg:F1}° ({prog * 100f:F0}%)</color>";
                    }
                    string burnText = ms.IsMotorBurning
                        ? "<color=#FF6B4A><b>True</b></color>"
                        : "<color=#A8B2C1>False</color>";
                    propulsionLine = $"MotorBurning={burnText} | Stage={ms._flightStage}{sunTag}";
                }
                else if (selected is Helicopter helo)
                {
                    propulsionLine = $"InFlight={helo._isInFlight} | Speed={helo._velocityInKnots:F0} kn";
                }
                else
                {
                    int tele = selected is Vessel vs ? vs._telegraph : 2;
                    shipFireUnits = TargetThermalEngine.ComputeShipFireUnits(selected, out int minorF, out int modF, out int sevF);
                    string fireText = shipFireUnits >= 0.25f
                        ? $"<color=#FF5C5C><b>{minorF}m/{modF}M/{sevF}S (+{shipFireUnits:F2})</b></color>"
                        : $"<color=#A8B2C1>{minorF}m/{modF}M/{sevF}S (+{shipFireUnits:F2})</color>";
                    propulsionLine = $"Plant={profile.PlantClass} | Telegraph={tele} | Fires={fireText}";
                }

                string tierColor = profile.StealthTier switch
                {
                    IrStealthTier.Stealth5thGen or IrStealthTier.FlyingWingDorsal or IrStealthTier.VesselStealthIr or IrStealthTier.HelicopterHirss or IrStealthTier.MissileStealthCruise => "#5CE1E6",
                    IrStealthTier.ReducedIr45Gen => "#9EC5FF",
                    _ => "#E2E8F0"
                };
                GUILayout.Label($"Tier: <color={tierColor}><b>{profile.StealthTier}</b></color> | {propulsionLine}", _richLabel);

                _sb.Clear();
                bool isShip = selected is Vessel || selected is Submarine;
                _sb.AppendLine(isShip
                    ? "<color=#88D8FF><b>Aspect  | MWIR  | LWIR  | Seeker | Modern IRST | OLS-27</b></color>"
                    : "<color=#88D8FF><b>Aspect  | MWIR  | LWIR  | Seeker | Modern IRST | OLS-27   | AIM-9M</b></color>");
                AppendAspectRow(_sb, isShip ? "Bow 0°  " : "Nose 0° ", selected, in profile, in acState, shipFireUnits, mach, altM, 1.0f, isShip);
                AppendAspectRow(_sb, "Beam 90°", selected, in profile, in acState, shipFireUnits, mach, altM, 0.0f, isShip);
                AppendAspectRow(_sb, isShip ? "Stern180" : "Tail 180", selected, in profile, in acState, shipFireUnits, mach, altM, -1.0f, isShip);
                GUILayout.Label(_sb.ToString().TrimEnd(), _tableBox);
            }
            else
            {
                GUILayout.Label("<color=#A8B2C1>Platform using Vanilla 1.0x (submerged or Phase 2 disabled)</color>", _richLabel);
            }

            if (selected._obp != null && selected._obp._visualSensors != null)
            {
                int irCount = 0;
                List<SensorSystemVisual> list = selected._obp._visualSensors;
                for (int i = 0; i < list.Count; i++)
                {
                    SensorSystemVisual s = list[i];
                    if (s == null || s._systemType != BaseSystem.SystemType.SensorInfrared)
                        continue;

                    if (irCount == 0)
                        GUILayout.Label("<color=#66E0FF>--- Mounted IRST / FLIR Sensors ---</color>", _headerLabel);
                    irCount++;

                    IrSensorProfile sp = ThermalProfileCatalog.GetOrCreateSensorProfile(s);
                    float capNM = sp.LiftedMaxRangeUnity * ThermalPhysicsMath.UnityToNM;
                    int contacts = s._detectedObjects != null ? s._detectedObjects.Count : 0;
                    string trackTag = contacts > 0 ? $"<color=#7CFF7C><b>{contacts}</b></color>" : "0";
                    GUILayout.Label($"• <color=#FFFFFF>{s._systemName}</color> <color=#88D8FF>[{sp.BandClass}]</color> Sens={sp.SensitivityFactor:F2} Cap={capNM:F0}nmi Tracks={trackTag}", _richLabel);
                }
            }

            if (selected is Aircraft
                && (!string.IsNullOrEmpty(_liveEngageGateText)
                    || !string.IsNullOrEmpty(Patches.UncagedIrSeekerPatch.LastGateSummary)
                    || Patches.UncagedIrSeekerPatch.BypassCount + Patches.UncagedIrSeekerPatch.PassthroughCount > 0))
            {
                GUILayout.Label("<color=#66E0FF>--- IR Missile Launch Gate ---</color>", _headerLabel);
                if (!string.IsNullOrEmpty(_liveEngageGateText))
                {
                    GUILayout.Label(_liveEngageGateText, _richLabel);
                }
                if (!string.IsNullOrEmpty(Patches.UncagedIrSeekerPatch.LastGateSummary))
                {
                    GUILayout.Label(Patches.UncagedIrSeekerPatch.LastGateSummary, _richLabel);
                }
                else if (string.IsNullOrEmpty(_liveEngageGateText))
                {
                    GUILayout.Label($"Uncaged IR EMCON Checks: <color=#7CFF7C>Bypass={Patches.UncagedIrSeekerPatch.BypassCount}</color>, Passthrough={Patches.UncagedIrSeekerPatch.PassthroughCount}", _richLabel);
                }
            }
        }

        private static void AppendAspectRow(
            StringBuilder sb,
            string label,
            ObjectBase obj,
            in TargetThermalProfile profile,
            in TargetThermalEngine.AircraftThermalState acState,
            float shipFireUnits,
            float mach,
            float altM,
            float cosAspect,
            bool isShip)
        {
            ThermalBreakdown b;
            if (obj is Aircraft ac)
            {
                float thrustPct = acState.SmoothedDry + 0.50f * acState.AbPlume;
                b = ThermalPhysicsMath.EvaluateAircraft(
                    in profile,
                    mach,
                    altM,
                    thrustPct,
                    acState.AbPlume > 0.10f,
                    ac.engineOn,
                    cosAspect,
                    0f,
                    acState.AbPlume,
                    acState.NozzleHeat);
            }
            else if (obj is Missile ms)
            {
                bool isRocket = (ms._ap != null && ms._ap._maxVelocityInKnots >= 680f)
                             || ms._flightStage == Missile.FlightStage.Launch;
                b = ThermalPhysicsMath.EvaluateMissile(in profile, mach, altM, ms.IsMotorBurning, isRocket, cosAspect, 0f);
            }
            else if (obj is Helicopter helo)
            {
                b = ThermalPhysicsMath.EvaluateHelicopter(in profile, Mathf.Abs(helo._velocityInKnots), helo._maxSpeedSeaLevel, helo._isInFlight, cosAspect, 0f);
            }
            else
            {
                int tele = obj is Vessel vs ? vs._telegraph : 2;
                b = ThermalPhysicsMath.EvaluateVessel(in profile, obj._velocityInKnots, tele, shipFireUnits, cosAspect, 0f);
            }

            float modNM = ThermalPhysicsMath.ComputeIrstRangeNM(in _refModernIrst, in b, altM, altM);
            float olsNM = ThermalPhysicsMath.ComputeIrstRangeNM(in _refOls27, in b, altM, altM);
            if (isShip)
            {
                sb.AppendFormat("{0} | {1,5:F2} | {2,5:F2} | {3,5:F2}x | {4,6:F1} nmi  | {5,5:F1} nmi\n",
                    label, b.MwirIntensity, b.LwirIntensity, b.SeekerScaling, modNM, olsNM);
            }
            else
            {
                float aim9mNM = ThermalPhysicsMath.ComputeIrSeekerRangeNM(in _refAim9m, in b, 5.0f, 10.0f, altM, altM, 5000f);
                sb.AppendFormat("{0} | {1,5:F2} | {2,5:F2} | {3,5:F2}x | {4,6:F1} nmi  | {5,5:F1} nmi | {6,4:F2} nm\n",
                    label, b.MwirIntensity, b.LwirIntensity, b.SeekerScaling, modNM, olsNM, aim9mNM);
            }
        }

        private void DrawTelemetrySection()
        {
            GUILayout.Label($"<color=#66E0FF>=== Recent IRST Evaluations ({_telemetryCount}) ===</color>", _headerLabel);
            if (_telemetryCount == 0)
            {
                GUILayout.Label("<color=#A8B2C1>No active IRST target evaluations captured yet.</color>", _richLabel);
                return;
            }

            _sb.Clear();
            int start = (_telemetryHead - _telemetryCount + TelemetryCapacity) % TelemetryCapacity;
            for (int i = 0; i < _telemetryCount; i++)
            {
                int idx = (start + _telemetryCount - 1 - i) % TelemetryCapacity;
                ref readonly TelemetryEntry e = ref _telemetry[idx];
                string rangeColor = e.DistanceNM <= e.MaxRangeNM ? "#7CFF7C" : "#B8C2CC";
                string hotTag = e.IsFire
                    ? " <color=#FF4D4D><b>FIRE</b></color>"
                    : (e.HotBurn ? " <color=#FF6B4A><b>HOT</b></color>" : "");
                string envTag = (e.IsLookDown ? " <color=#7EC8E3>LD</color>" : "")
                              + (e.IsSunGlare ? " <color=#FFD93D><b>SUN</b></color>" : "");
                _sb.AppendFormat("{0} -> {1}: <color={2}>{3:F1}/{4:F1}nmi</color> | Asp {5:F0}° M{6:F2}{7}{8} | x{9:F2}\n",
                    e.SensorName, e.TargetName, rangeColor, e.DistanceNM, e.MaxRangeNM, e.AspectDeg, e.Mach, hotTag, envTag, e.SeekerScale);
            }
            GUILayout.Label(_sb.ToString().TrimEnd(), _tableBox);
        }
    }
}
