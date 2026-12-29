#nullable disable
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;
using SeapowerUI.ViewModels;
using SPEAR.Core;
using SPEAR.Game;
using UnityEngine;

namespace DynamicEwMod.UI
{
    internal sealed class EwEnergyStripHud : MonoBehaviour
    {
        private bool _flyoutOpen;
        private int _jammedCycleIndex;
        private double _lastRefreshTime = -10.0;
        private readonly List<ObjectBase> _jammedUnits = new List<ObjectBase>(16);

        private void OnDisable()
        {
            SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyStrip);
            SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyFlyout);
        }

        private void OnDestroy()
        {
            SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyStrip);
            SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyFlyout);
        }

        private void OnGUI()
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableEnergyStripHud)
            {
                SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyStrip);
                SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyFlyout);
                return;
            }

            if (EwGuiStyles.ShouldHideGui(respectHudHidden: true, out bool leftMission))
            {
                if (leftMission)
                    _flyoutOpen = false;
                SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyStrip);
                SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyFlyout);
                return;
            }

            EwGuiStyles.EnsureInitialized();

            double now = GameTime.missionElapsedTime;
            if (now - _lastRefreshTime >= 0.25 || now < _lastRefreshTime)
            {
                _lastRefreshTime = now;
                EwUnitStateManager.GetJammedOrEmiPlayerUnits(_jammedUnits, now);
            }

            ObjectBase selected = GetSelectedPlayerUnit();
            DrawBottomBarStrip(selected, now);

            if (_flyoutOpen)
            {
                DrawSlimFlyout(selected, now);
            }
            else
            {
                SpearOverlayUi.UnregisterWindow(OverlayWindowIds.EwEnergyFlyout);
            }
        }

        private void DrawBottomBarStrip(ObjectBase selected, double now)
        {
            const float stripW = 588f;
            const float stripH = 28f;
            float stripX = (Screen.width - stripW) * 0.5f;
            float stripY = Screen.height - 32f;

            Rect stripRect = new Rect(stripX, stripY, stripW, stripH);
            SpearOverlayUi.RegisterWindow(OverlayWindowIds.EwEnergyStrip, stripRect);
            GUI.DrawTexture(stripRect, EwGuiStyles.TexPanelBg);
            EwGuiStyles.DrawBorder(stripRect);

            SPEAR.Game.SpearBrandIcon.DrawImGuiIcon(new Rect(stripX + 6f, stripY + 7f, 14f, 14f), color: true);
            float x = stripX + 26f;
            float y = stripY + 3f;
            float h = 22f;

            // Cell 1: FLEET macro radar mode
            string macroLabel = $"FLEET: [{ShortMode(EwUnitStateManager.MacroRadarMode)}]";
            GUIStyle macroStyle = EwUnitStateManager.MacroRadarMode == RadarEnergyMode.Balanced
                ? EwGuiStyles.BtnNormal
                : EwGuiStyles.BtnActiveAmber;
            if (GUI.Button(new Rect(x, y, 114f, h), macroLabel, macroStyle))
            {
                EwUnitStateManager.CycleMacroRadarMode();
            }
            x += 118f;

            // Cell 2: Selected unit + flyout toggle
            string unitCellText;
            GUIStyle unitStyle = EwGuiStyles.BtnNormal;
            if (selected == null)
            {
                unitCellText = "UNIT: [NONE]";
                unitStyle = EwGuiStyles.BtnMuted;
            }
            else
            {
                string unitName = Truncate(selected.DisplayNameShort ?? "UNIT", 10);
                RadarEnergyMode domMode = GetDominantSteerableMode(selected, out bool anySteerable);
                string modeStr = anySteerable ? LongMode(domMode) : "FIXED";
                string arrow = _flyoutOpen ? "▼" : "▲";
                unitCellText = $"{unitName}: [{modeStr} {arrow}]";
                if (anySteerable && domMode != RadarEnergyMode.Balanced)
                    unitStyle = EwGuiStyles.BtnActiveAmber;
            }
            if (GUI.Button(new Rect(x, y, 210f, h), unitCellText, unitStyle))
            {
                _flyoutOpen = !_flyoutOpen;
            }
            x += 214f;

            // Cell 3: JAM mode
            JammerEnergyMode jamMode = selected != null
                ? EwUnitStateManager.GetEffectiveJammerMode(selected)
                : EwUnitStateManager.MacroJammerMode;
            string jamLabel = $"JAM: [{(jamMode == JammerEnergyMode.Wide ? "WIDE" : "SPOT")}]";
            GUIStyle jamStyle = jamMode == JammerEnergyMode.Spot ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal;
            if (GUI.Button(new Rect(x, y, 108f, h), jamLabel, jamStyle))
            {
                if (selected != null)
                {
                    EwAutoCrewManager.OnPlayerManualControl(selected, AutoEwKnob.JammerFocusAndMode);
                    EwUnitStateManager.SetPerUnitJammerOverride(
                        selected,
                        jamMode == JammerEnergyMode.Wide ? JammerEnergyMode.Spot : JammerEnergyMode.Wide);
                }
                else
                {
                    EwUnitStateManager.ToggleMacroJammerMode();
                }
            }
            x += 112f;

            // Cell 4: [! N JAMMED] alert button
            int jamCount = _jammedUnits.Count;
            bool hasAnyEmi = selected != null &&
                EwUnitStateManager.TryGetTelemetry(selected.UniqueID, out UnitEwTelemetry selTel) &&
                selTel.HasCurrentEmi(now);

            string alertLabel = jamCount > 0
                ? $"[! {jamCount} JAMMED]"
                : (hasAnyEmi ? "[! EMI WARN]" : "[EW CLEAR]");
            GUIStyle alertStyle = (jamCount > 0 || hasAnyEmi) ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnMuted;
            if (GUI.Button(new Rect(x, y, 112f, h), alertLabel, alertStyle))
            {
                _flyoutOpen = true;
                if (jamCount > 0)
                {
                    CycleJammedUnit(+1);
                }
            }
        }

        private void DrawSlimFlyout(ObjectBase selected, double now)
        {
            const float flyW = 286f;
            float stripX = (Screen.width - 588f) * 0.5f;
            float flyX = stripX + 144f; // Directly above the selected-unit cell

            int radarRows = 0;
            bool hasJammer = false;
            bool hasEmi = false;
            UnitEwTelemetry selTel = null;

            if (selected != null && selected._obp != null)
            {
                radarRows = (selected._obp._searchRadarSystems?.Count ?? 0) +
                            (selected._obp._targetingRadarSystems?.Count ?? 0);
                if (radarRows > 6) radarRows = 6;
                hasJammer = selected._obp._ecmSystems != null && selected._obp._ecmSystems.Count > 0;
                hasEmi = EwUnitStateManager.TryGetTelemetry(selected.UniqueID, out selTel) && selTel.HasCurrentEmi(now);
            }

            float flyH = 34f + (selected == null ? 24f : (radarRows * 24f + (hasJammer ? 26f : 0f) + (hasEmi ? 20f : 0f) + 26f));
            float flyY = Screen.height - 34f - flyH;

            Rect flyRect = new Rect(flyX, flyY, flyW, flyH);
            SpearOverlayUi.RegisterWindow(OverlayWindowIds.EwEnergyFlyout, flyRect);
            GUI.DrawTexture(flyRect, EwGuiStyles.TexPanelBg);
            EwGuiStyles.DrawBorder(flyRect);

            // Header bar
            Rect hdrRect = new Rect(flyX + 1f, flyY + 1f, flyW - 2f, 24f);
            GUI.DrawTexture(hdrRect, EwGuiStyles.TexHeaderBg);

            SPEAR.Game.SpearBrandIcon.DrawImGuiIcon(new Rect(flyX + 6f, flyY + 5f, 14f, 14f), color: true);
            string hdrTitle = selected != null ? Truncate(selected.DisplayNameShort ?? "UNIT", 16) : "NO PLAYER UNIT";
            GUI.Label(new Rect(flyX + 24f, flyY + 2f, 154f, 22f), hdrTitle, EwGuiStyles.LabelHeader);

            // [< N! >] jammed-unit quick-picker
            int jCount = _jammedUnits.Count;
            GUIStyle pickerStyle = jCount > 0 ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnMuted;
            if (GUI.Button(new Rect(flyX + flyW - 96f, flyY + 3f, 22f, 18f), "<", EwGuiStyles.BtnNormal) && jCount > 0)
            {
                CycleJammedUnit(-1);
            }
            GUI.Label(new Rect(flyX + flyW - 72f, flyY + 3f, 44f, 18f), $"{jCount}!", jCount > 0 ? EwGuiStyles.LabelAmber : EwGuiStyles.LabelMuted);
            if (GUI.Button(new Rect(flyX + flyW - 28f, flyY + 3f, 22f, 18f), ">", pickerStyle) && jCount > 0)
            {
                CycleJammedUnit(+1);
            }

            float curY = flyY + 29f;
            if (selected == null || selected._obp == null)
            {
                GUI.Label(new Rect(flyX + 8f, curY, flyW - 16f, 20f), "Select a friendly ship or aircraft.", EwGuiStyles.LabelMuted);
                return;
            }

            int drawn = 0;
            if (selected._obp._searchRadarSystems != null)
            {
                for (int i = 0; i < selected._obp._searchRadarSystems.Count && drawn < 6; i++)
                {
                    DrawPerRadarRow(selected, selected._obp._searchRadarSystems[i], flyX, ref curY, flyW);
                    drawn++;
                }
            }
            if (selected._obp._targetingRadarSystems != null)
            {
                for (int i = 0; i < selected._obp._targetingRadarSystems.Count && drawn < 6; i++)
                {
                    DrawPerRadarRow(selected, selected._obp._targetingRadarSystems[i], flyX, ref curY, flyW);
                    drawn++;
                }
            }

            if (hasJammer)
            {
                JammerEnergyMode jMode = EwUnitStateManager.GetEffectiveJammerMode(selected);
                EwMultiPodAndSurgeManager.GetThermalState(selected, out float heat, out bool isSurging, out bool isOverheated);
                GUI.Label(new Rect(flyX + 8f, curY, 64f, 20f), "JAMMER:", EwGuiStyles.LabelText);
                if (GUI.Button(new Rect(flyX + 74f, curY, 54f, 20f), "WIDE", jMode == JammerEnergyMode.Wide ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal))
                {
                    EwAutoCrewManager.OnPlayerManualControl(selected, AutoEwKnob.JammerFocusAndMode);
                    EwUnitStateManager.SetPerUnitJammerOverride(selected, JammerEnergyMode.Wide);
                }
                if (GUI.Button(new Rect(flyX + 131f, curY, 54f, 20f), "SPOT", jMode == JammerEnergyMode.Spot ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal))
                {
                    EwAutoCrewManager.OnPlayerManualControl(selected, AutoEwKnob.JammerFocusAndMode);
                    EwUnitStateManager.SetPerUnitJammerOverride(selected, JammerEnergyMode.Spot);
                }
                string surgeTxt = isOverheated ? $"COOL {(int)(heat * 100f)}%" : (isSurging ? $"SRG {(int)(heat * 100f)}%" : "SURGE");
                GUIStyle surgeStyle = isSurging ? EwGuiStyles.BtnActiveAmber : (isOverheated ? EwGuiStyles.BtnMuted : EwGuiStyles.BtnNormal);
                if (GUI.Button(new Rect(flyX + 188f, curY, 90f, 20f), surgeTxt, surgeStyle) && !isOverheated)
                {
                    EwAutoCrewManager.OnPlayerManualControl(selected, AutoEwKnob.Surge);
                    EwMultiPodAndSurgeManager.TogglePlayerSurge(selected);
                }
                curY += 25f;
            }

            if (hasEmi && selTel != null)
            {
                GUI.Label(
                    new Rect(flyX + 8f, curY, flyW - 16f, 18f),
                    $"EMI: {Truncate(selTel.EmiSourceName, 12)} -> {Truncate(selTel.EmiVictimRadarName, 10)} (-{selTel.WorstEmiLossPct:0}%)",
                    EwGuiStyles.LabelAmber);
                curY += 20f;
            }

            // Trade-off readout footer
            RadarEnergyMode domMode = GetDominantSteerableMode(selected, out bool anySteer);
            string readout = !anySteer
                ? "FIXED MECHANICAL DISH (NO STEER)"
                : domMode switch
                {
                    RadarEnergyMode.BurnThrough => "+34% BURN | -30% FLANK | +50% ESM",
                    RadarEnergyMode.Lpi => "-22% RANGE | -45% ESM",
                    _ => "BALANCED: NOMINAL 100%"
                };
            GUI.Label(new Rect(flyX + 8f, curY, flyW - 16f, 20f), readout, EwGuiStyles.LabelAmber);
        }

        private static void DrawPerRadarRow(ObjectBase unit, SensorSystemRadar radar, float flyX, ref float curY, float flyW)
        {
            if (radar == null || radar._radar?._rp == null)
                return;

            CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(
                radar._radar._rp,
                radar._type == SensorSystemRadar.RadarType.Targeting);
            RadarEwProfile profile = meta != null
                ? meta.Profile
                : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(radar._radar._rp._jamResistanceDb));

            string rName = Truncate(radar.DisplayName.Value ?? radar._systemName ?? "RADAR", 13);
            GUI.Label(new Rect(flyX + 8f, curY, 100f, 20f), rName, EwGuiStyles.LabelText);

            if (!profile.CanElectronicSteer)
            {
                GUI.Label(new Rect(flyX + 110f, curY, 166f, 20f), $"[FIXED {profile.Tier}]", EwGuiStyles.LabelMuted);
            }
            else
            {
                RadarEnergyMode mode = EwUnitStateManager.GetEffectiveRadarMode(unit, radar, in profile);
                if (GUI.Button(new Rect(flyX + 110f, curY, 52f, 20f), "LPI", mode == RadarEnergyMode.Lpi ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal))
                {
                    EwAutoCrewManager.OnPlayerManualControl(unit, AutoEwKnob.RadarPosture);
                    EwUnitStateManager.SetPerRadarOverride(unit, radar, RadarEnergyMode.Lpi);
                }

                if (GUI.Button(new Rect(flyX + 165f, curY, 52f, 20f), "BAL", mode == RadarEnergyMode.Balanced ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal))
                {
                    EwAutoCrewManager.OnPlayerManualControl(unit, AutoEwKnob.RadarPosture);
                    EwUnitStateManager.SetPerRadarOverride(unit, radar, RadarEnergyMode.Balanced);
                }

                if (GUI.Button(new Rect(flyX + 220f, curY, 56f, 20f), "BURN", mode == RadarEnergyMode.BurnThrough ? EwGuiStyles.BtnActiveAmber : EwGuiStyles.BtnNormal))
                {
                    EwAutoCrewManager.OnPlayerManualControl(unit, AutoEwKnob.RadarPosture);
                    EwUnitStateManager.SetPerRadarOverride(unit, radar, RadarEnergyMode.BurnThrough);
                }
            }

            curY += 24f;
        }

        private void CycleJammedUnit(int delta)
        {
            if (_jammedUnits.Count == 0)
                return;

            _jammedCycleIndex = (_jammedCycleIndex + delta) % _jammedUnits.Count;
            if (_jammedCycleIndex < 0)
                _jammedCycleIndex += _jammedUnits.Count;

            ObjectBase target = _jammedUnits[_jammedCycleIndex];
            if (target != null && !target.IsDestroyed)
            {
                Singleton<RenderPosition>.Instance?.switchToObject(target, performSmoothMove: false, keepCamRotation: false, checkAirLeader: false);
            }
        }

        private static RadarEnergyMode GetDominantSteerableMode(ObjectBase unit, out bool anySteerable)
        {
            anySteerable = false;
            RadarEnergyMode dominant = RadarEnergyMode.Balanced;

            if (unit?._obp == null)
                return dominant;

            CheckRadarList(unit, unit._obp._searchRadarSystems, ref anySteerable, ref dominant);
            CheckRadarList(unit, unit._obp._targetingRadarSystems, ref anySteerable, ref dominant);
            return dominant;
        }

        private static void CheckRadarList(ObjectBase unit, List<SensorSystemRadar> list, ref bool anySteerable, ref RadarEnergyMode dominant)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null || r._radar?._rp == null) continue;
                CachedRadarMeta meta = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp, r._type == SensorSystemRadar.RadarType.Targeting);
                RadarEwProfile prof = meta != null ? meta.Profile : RadarEwProfile.FromTier(RadarEccmTier.Monopulse, SPEAR.Core.EwDbCompat.JamResistanceDbToLegacy(r._radar._rp._jamResistanceDb));
                if (!prof.CanElectronicSteer) continue;
                anySteerable = true;
                RadarEnergyMode m = EwUnitStateManager.GetEffectiveRadarMode(unit, r, in prof);
                if (m == RadarEnergyMode.BurnThrough)
                    dominant = RadarEnergyMode.BurnThrough;
                else if (m == RadarEnergyMode.Lpi && dominant != RadarEnergyMode.BurnThrough)
                    dominant = RadarEnergyMode.Lpi;
            }
        }

        private static ObjectBase GetSelectedPlayerUnit()
        {
            var sel = Globals._mainGameViewModel?.SelectedObject?.Value;
            ObjectBase obj = (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
            if (obj == null || obj.IsDestroyed || !obj.IsPlayerObject)
                return null;
            return obj;
        }

        private static string ShortMode(RadarEnergyMode m) => m switch
        {
            RadarEnergyMode.Lpi => "LPI",
            RadarEnergyMode.BurnThrough => "BURN",
            _ => "BAL"
        };

        private static string LongMode(RadarEnergyMode m) => m switch
        {
            RadarEnergyMode.Lpi => "LPI",
            RadarEnergyMode.BurnThrough => "BURN-THRU",
            _ => "BALANCED"
        };

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= maxLen ? s : s.Substring(0, maxLen);
        }
    }
}
