#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SPEAR.Game;
using SeaPower;
using MapVisualType = SeapowerUI.MapVisualType;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal struct AutoCrewUnitView
    {
        internal bool Enabled, C2Slowed;
        internal AutoEwKnob LockedKnobs;
        internal float SecondsToNextEval;
        internal string LastAction;
    }

    internal sealed class AutoCrewState
    {
        internal ObjectBase Unit;
        internal bool Player, TerminalBand, StartedSurge;
        internal AutoEwKnob LockedKnobs, Applied;
        internal RadarEnergyMode Posture;
        internal JammerEnergyMode Mode;
        internal JammerFocusBand Band;
        internal AirbornePodStrategy Pods;
        internal int Step;
        internal double NormalDue, UrgentDue, LastSurgeOrder = double.NegativeInfinity;
        internal float Orient;
        internal string LastAction = "Awaiting first review";
        internal readonly List<SensorSystemRadar> AutoDisabledNoseRadars = new(8);
    }

    internal static class EwAutoCrewManager
    {
        private static readonly Dictionary<int, AutoCrewState> Crews = new(512);
        private static readonly List<int> Retired = new(512);
        private static readonly List<(EwPassiveIntercepts.Contact Contact, bool Live)> Reports = new(256);
        private static double _lastTickTime = double.NegativeInfinity;
        internal static bool IsAutoCrewInternalOrder;
        internal static int PlayerRevision;
        internal static int TotalActiveAutoCrewUnits, TotalPostureShifts, TotalBandShifts, TotalPodShifts;
        internal static int TotalQuietJamToggles, TotalSurgeActivations, TotalSurgeThermalCutoffs;

        private static bool Enabled => EwConfig.EnableMod && EwConfig.EnableAutoEwCrew;

        private static bool EligiblePlatform(ObjectBase unit) =>
            unit != null && !unit.IsDestroyed && unit._obp != null &&
            (unit is Vessel || unit is Aircraft { _isInFlight: true } ||
             unit is Helicopter { _isInFlight: true } || unit is LandUnit);

        private static CachedRadarMeta Steerable(SensorSystemRadar radar)
        {
            if (radar == null || radar.IsDestroyed || radar.Inoperable.Value || radar._radar?._rp == null) return null;
            var meta = EwUnitStateManager.GetOrCreateRadarMeta(radar._radar._rp,
                radar._type == SensorSystemRadar.RadarType.Targeting);
            return meta?.Profile.CanElectronicSteer == true ? meta : null;
        }

        private static bool HasSteerable(List<SensorSystemRadar> radars)
        {
            if (radars != null)
                for (int i = 0; i < radars.Count; i++)
                    if (Steerable(radars[i]) != null) return true;
            return false;
        }

        private static int PodCount(ObjectBase unit)
        {
            var systems = unit._obp._ecmSystems;
            int count = 0;
            if (systems != null)
                for (int i = 0; i < systems.Count; i++)
                {
                    var e = systems[i];
                    if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null) continue;
                    var type = e._ecm._ep._type;
                    if (type == ECMParameters.ECMType.Offensive || type == ECMParameters.ECMType.Universal)
                        count++;
                }
            return count;
        }

        private static bool HasShipNoiseJammer(ObjectBase unit)
        {
            if (unit is not Vessel) return false;
            var systems = unit._obp._ecmSystems;
            if (systems == null) return false;
            for (int i = 0; i < systems.Count; i++)
            {
                var e = systems[i];
                if (e == null || e.IsDestroyed || e.Inoperable.Value || e._ecm?._ep == null) continue;
                if (e._ecm._ep._noiseJamPower > 0f) return true;
            }
            return false;
        }

        internal static bool IsEligibleUnit(ObjectBase unit) => EligiblePlatform(unit) &&
            (PodCount(unit) > 0 || HasShipNoiseJammer(unit) ||
             HasSteerable(unit._obp._searchRadarSystems) ||
             HasSteerable(unit._obp._targetingRadarSystems));

        private static bool Active(ObjectBase unit, out AutoCrewState st)
        {
            st = null;
            return unit != null && Crews.TryGetValue(unit.UniqueID, out st) && Enabled &&
                st.Unit == unit && st.Player == unit.IsPlayerObject && (st.Player || EwConfig.EnableAiAutoEwCrew);
        }

        // Crew orders sit above the existing overrides. Disengaging returns to the previous policy.
        internal static bool TryGetOrders(ObjectBase unit, AutoEwKnob knob, out AutoCrewState st) =>
            Active(unit, out st) && (st.Applied & knob) != 0 &&
            (knob != AutoEwKnob.JammerFocusAndMode || EwUnitStateManager.GetEffectiveEaMode(unit) != AirborneEaMode.C2Attack);

        internal static bool HoldBandOrder(ObjectBase unit, bool airLead)
        {
            if (!Active(unit, out var st)) return false;
            if (airLead || st.TerminalBand || (st.LockedKnobs & AutoEwKnob.JammerFocusAndMode) != 0)
                return true;
            st.Applied &= ~AutoEwKnob.JammerFocusAndMode;
            return false;
        }

        internal static bool TryGetUnitView(ObjectBase unit, out AutoCrewUnitView view)
        {
            view = default;
            if (!IsEligibleUnit(unit)) return false;
            view.Enabled = Active(unit, out var st);
            view.LastAction = view.Enabled ? st.LastAction : "Off";
            if (view.Enabled)
            {
                view.LockedKnobs = st.LockedKnobs;
                view.C2Slowed = st.Orient > 1f;
                view.SecondsToNextEval = (float)Math.Max(0, st.NormalDue - GameTime.missionElapsedTime);
            }
            return true;
        }

        private static float Orient(ObjectBase unit) =>
            EwC2AttackManager.TryGetVictimState(unit, out var victim) ? Mathf.Clamp(victim.OrientMult, 1f, 3.5f) : 1f;

        private static AutoCrewState Start(ObjectBase unit, double now)
        {
            int tier = CrewAdapter.GetSkillTierIndex(unit);
            var st = new AutoCrewState { Unit = unit, Player = unit.IsPlayerObject, Orient = Orient(unit) };
            st.NormalDue = now + AutoEwMath.ComputeDecisionIntervalSec(tier, unit.UniqueID, 0, st.Orient);
            st.UrgentDue = now + AutoEwMath.ComputeUrgentIntervalSec(tier, st.Orient);
            Crews[unit.UniqueID] = st;
            if (st.Player) PlayerRevision++;
            if (EwConfig.VerboseLogging)
                EwPlugin.Log?.LogInfo(
                    $"[DynamicEW][AutoEW] t={now:0.0}s Start {unit.DisplayNameShort} (UID {unit.UniqueID}, Player={st.Player}, Tier={tier}, Next={st.NormalDue - now:0.0}s, Orient=x{st.Orient:0.00})");
            return st;
        }

        internal static void SetUnitEnabled(ObjectBase unit, bool enabled)
        {
            if (unit == null || !unit.IsPlayerObject) return;
            if (enabled)
            {
                if (Enabled && IsEligibleUnit(unit) && !Active(unit, out _))
                    Start(unit, GameTime.missionElapsedTime);
            }
            else if (Crews.TryGetValue(unit.UniqueID, out var st))
            {
                Release(st);
                Crews.Remove(unit.UniqueID);
                PlayerRevision++;
            }
        }

        internal static void SetGroupEnabled(ObjectBase unit, bool enabled)
        {
            if (unit == null || !unit.IsPlayerObject) return;
            SetUnitEnabled(unit, enabled);
            var stations = unit.Formation?.Stations;
            if (stations == null) return;
            for (int i = 0; i < stations.Count; i++)
            {
                var member = stations[i]?.UnitObject;
                if (member != null && member != unit && member.Formation == unit.Formation)
                    SetUnitEnabled(member, enabled);
            }
        }

        internal static void ResetPolicy(ObjectBase unit)
        {
            ClearManualLocks(unit);
            if (!Active(unit, out var st)) return;
            st.Applied = AutoEwKnob.None;
            st.TerminalBand = false;
        }

        internal static void ClearManualLocks(ObjectBase unit)
        {
            if (Active(unit, out var st)) st.LockedKnobs = AutoEwKnob.None;
        }

        internal static void OnPlayerManualControl(ObjectBase unit, AutoEwKnob knob)
        {
            if (IsAutoCrewInternalOrder || !Active(unit, out var st) || !st.Player) return;
            bool hadBand = (st.Applied & AutoEwKnob.JammerFocusAndMode) != 0;
            st.LockedKnobs |= knob;
            st.Applied &= ~knob;
            if ((knob & AutoEwKnob.QuietJamming) != 0) st.AutoDisabledNoseRadars.Clear();
            if ((knob & AutoEwKnob.Surge) != 0) st.StartedSurge = false;
            if ((knob & AutoEwKnob.JammerFocusAndMode) != 0)
            {
                st.TerminalBand = false;
                // Preserve the other half of a paired mode/band choice on the first manual click.
                if (hadBand)
                {
                    EwUnitStateManager.SetPerUnitJammerOverride(unit, st.Mode);
                    EwUnitStateManager.SetPerUnitJammerFocusBand(unit, st.Band);
                }
            }
            if (EwConfig.VerboseLogging)
                EwPlugin.Log?.LogInfo(
                    $"[DynamicEW][AutoEW] ManualLock {unit.DisplayNameShort} (UID {unit.UniqueID}): +{knob} -> Locks={st.LockedKnobs}");
        }

        internal static void OnManualRadarOrder(SensorSystemRadar radar)
        {
            var unit = radar._baseObject;
            if (unit is Aircraft && unit.IsPlayerObject && Active(unit, out _) && PodCount(unit) > 0 &&
                EwUnitStateManager.ClassifyAirframeBusClass(unit) == AirframeEwBusClass.TacticalFighterBus &&
                radar.DisplayName != null && !EwUnitStateManager.IsPointDefenseRadar(unit, radar))
                OnPlayerManualControl(unit, AutoEwKnob.QuietJamming);
        }

        internal static void OnEmconEnabled(ObjectBase unit)
        {
            if (unit != null && Crews.TryGetValue(unit.UniqueID, out var st))
                st.AutoDisabledNoseRadars.Clear();
        }

        private static void Release(AutoCrewState st)
        {
            if (st.Unit == null || st.Unit.IsDestroyed) return;
            IsAutoCrewInternalOrder = true;
            try
            {
                if (st.StartedSurge) EwMultiPodAndSurgeManager.SetUnitSurge(st.Unit, false);
                if (st.AutoDisabledNoseRadars.Count > 0) SetQuiet(st, false);
            }
            finally { IsAutoCrewInternalOrder = false; }
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit != null) Crews.Remove(unit.UniqueID);
        }

        internal static void ClearAll(bool releaseOrders = false)
        {
            // Never send sensor orders into a rewound mission.
            if (releaseOrders)
                foreach (var pair in Crews) Release(pair.Value);
            Crews.Clear();
            Retired.Clear();
            PlayerRevision++;
            Reports.Clear();
            _lastTickTime = double.NegativeInfinity;
            TotalActiveAutoCrewUnits = TotalPostureShifts = TotalBandShifts = TotalPodShifts = 0;
            TotalQuietJamToggles = TotalSurgeActivations = TotalSurgeThermalCutoffs = 0;
        }

        internal static void Tick(double now)
        {
            if (now < _lastTickTime) ClearAll();
            if (GameTime.IsPaused() || now - _lastTickTime < 0.5) return;
            _lastTickTime = now;
            bool ai = Enabled && EwConfig.EnableAiAutoEwCrew;
            Retired.Clear();
            foreach (var pair in Crews)
            {
                var st = pair.Value;
                if (Enabled && (ai || st.Player) && IsEligibleUnit(st.Unit) && st.Unit.IsPlayerObject == st.Player)
                    continue;
                Release(st);
                Retired.Add(pair.Key);
                if (st.Player) PlayerRevision++;
            }
            for (int i = 0; i < Retired.Count; i++) Crews.Remove(Retired[i]);
            TotalActiveAutoCrewUnits = 0;
            if (!Enabled || (!ai && Crews.Count == 0)) return;

            // The object roster supplies crew owners only. All threat input comes from Observe.
            var all = EwCounterArmManager.GetAllObjects();
            if (all == null) return;
            for (int i = 0; i < all.Count; i++)
            {
                var unit = all[i];
                if (!EligiblePlatform(unit)) continue;
                if (!Crews.TryGetValue(unit.UniqueID, out var st))
                {
                    if (!ai || unit.IsPlayerObject || !IsEligibleUnit(unit)) continue;
                    st = Start(unit, now);
                }
                TotalActiveAutoCrewUnits++;
                float orient = Orient(unit);
                if (orient != st.Orient)
                {
                    // Scale only the unfinished portion of each countdown.
                    double remBefore = Math.Max(0, st.NormalDue - now);
                    st.NormalDue = now + remBefore * orient / st.Orient;
                    st.UrgentDue = now + Math.Max(0, st.UrgentDue - now) * orient / st.Orient;
                    if (EwConfig.VerboseLogging && Math.Abs(orient - st.Orient) >= 0.05f)
                        EwPlugin.Log?.LogInfo(
                            $"[DynamicEW][AutoEW] t={now:0.0}s C2Orient {unit.DisplayNameShort} (UID {unit.UniqueID}): x{st.Orient:0.00} -> x{orient:0.00} (Rem {remBefore:0.0}s -> {st.NormalDue - now:0.0}s)");
                    st.Orient = orient;
                }

                bool normal = now >= st.NormalDue;
                bool urgent = now >= st.UrgentDue;
                // The hot end of a short Surge can pass 85% and reach lockout between
                // two reviews. Check the cutoff alone once the urgent order cooldown expires.
                if (!normal && !urgent)
                {
                    if ((st.LockedKnobs & AutoEwKnob.Surge) == 0 && EwConfig.EnableJammerSurge &&
                        EwMultiPodAndSurgeManager.GetPodAndEscortSummary(unit, out var pod) &&
                        pod.IsSurging && pod.Heat >= AutoEwMath.ThermalCutoff &&
                        now - st.LastSurgeOrder >= AutoEwMath.ComputeUrgentIntervalSec(
                            CrewAdapter.GetSkillTierIndex(unit), orient))
                    {
                        IsAutoCrewInternalOrder = true;
                        try
                        {
                            OrderSurge(st, now, false, true);
                            if (st.Player) PlayerRevision++;
                        }
                        finally { IsAutoCrewInternalOrder = false; }
                    }
                    continue;
                }
                int tier = CrewAdapter.GetSkillTierIndex(unit);
                if (normal)
                    st.NormalDue = now + AutoEwMath.ComputeDecisionIntervalSec(tier, unit.UniqueID, ++st.Step, orient);
                if (urgent)
                    st.UrgentDue = now + AutoEwMath.ComputeUrgentIntervalSec(tier, orient);

                IsAutoCrewInternalOrder = true;
                try
                {
                    Evaluate(st, now, normal);
                    if (st.Player) PlayerRevision++;
                }
                finally { IsAutoCrewInternalOrder = false; }
            }
        }

        private struct Picture
        {
            internal bool Hostile, Warning, Jammed, Arm, OffAxis, FireControl, Burning, Emitting;
            internal bool Balanced, Stealth;
            internal float Loss, JamBearing, RadarRange, Air, Sam, Missile, FirstBearing;
            internal int Bearings;
        }

        private static void InspectRadars(ObjectBase unit, List<SensorSystemRadar> radars, ref Picture p)
        {
            if (radars == null) return;
            for (int i = 0; i < radars.Count; i++)
            {
                var radar = radars[i];
                if (!Ready(unit, radar)) continue;
                p.Emitting |= EwUnitStateManager.IsSensorEffectivelyOn(radar);
                var meta = Steerable(radar);
                if (meta == null) continue;
                p.RadarRange = Math.Max(p.RadarRange, (float)radar._radar._rp._maxRange / CounterArmMath.UnityPerNmi);
                var mode = EwUnitStateManager.GetEffectiveRadarMode(unit, radar, in meta.Profile);
                p.Burning |= mode == RadarEnergyMode.BurnThrough;
                p.Balanced |= mode == RadarEnergyMode.Balanced;
                p.Stealth |= mode == RadarEnergyMode.Lpi;
            }
        }

        private static Picture Observe(ObjectBase unit, double now)
        {
            var p = new Picture { Air = float.PositiveInfinity, Sam = float.PositiveInfinity,
                Missile = float.PositiveInfinity, Warning = unit._rwrBearings?.Count > 0 };
            InspectRadars(unit, unit._obp._searchRadarSystems, ref p);
            InspectRadars(unit, unit._obp._targetingRadarSystems, ref p);
            if (EwUnitStateManager.TryGetTelemetry(unit.UniqueID, out var tel) && tel.IsCurrentlyJammed(now))
            {
                p.Jammed = true;
                p.Loss = tel.WorstRangeLossPct;
                p.JamBearing = tel.DominantJammerBearingDeg;
            }
            bool isolated = EwC2AttackManager.TryGetVictimState(unit, out var victim) && victim.LocalPlotOnly;
            var plot = isolated ? unit.PlottingTable?.LocalVehicles : unit._taskforce?.PlottingTable?.LocalVehicles;
            if (plot == null) return p;
            EwPassiveIntercepts.GetForUnit(unit, Reports);
            for (int i = 0; i < Reports.Count; i++)
            {
                var report = Reports[i];
                var c = report.Contact;
                if (!report.Live || !c.Radar || c.Emitter?._baseObject == null ||
                    !plot.TryGetValue(c.Emitter._baseObject, out var track) || track == null ||
                    !track.HasLiveTrack || track.CurrentRelationship() != RelationsState.Hostile) continue;
                bool tracking = c.State == "TRACK" || c.State == "LOCK" || c.State == "LAUNCH";
                p.Warning |= c.WarningOnly || tracking;
                bool fcrEmitter = tracking || (c.Classified && c.Emitter is SensorSystemRadar radar &&
                    radar._type == SensorSystemRadar.RadarType.Targeting);
                p.FireControl |= fcrEmitter;
                if (fcrEmitter && track.KnownUnityPosition.HasValue)
                {
                    float eNm = (track.KnownUnityPosition.Value - unit.transform.position).magnitude / CounterArmMath.UnityPerNmi;
                    if (eNm > 0.001f) p.Sam = Math.Min(eNm, p.Sam);
                }
            }
            Reports.Clear();

            var origin = unit.transform.position;
            foreach (var pair in plot)
            {
                Vehicle track = pair.Value;
                if (track == null || !track.HasLiveTrack || track.CurrentRelationship() != RelationsState.Hostile)
                    continue;
                p.Hostile = true;
                var position = track.KnownUnityPosition;
                if (!position.HasValue) continue;
                Vector3 offset = position.Value - origin;
                float nm = offset.magnitude / CounterArmMath.UnityPerNmi;
                if (nm < 0.001f) continue;
                float bearing = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
                if (p.Jammed && nm <= p.RadarRange && Mathf.Abs(Mathf.DeltaAngle(bearing, p.JamBearing)) >= 45f)
                    p.OffAxis = true;

                // GetMapType consults the underlying platform, so only use it after positive ID.
                bool identified = track.Identified?.Value == true;
                var kind = identified ? track.GetMapType() : MapVisualType.Invisible;
                Vector3 velocity = track.UnityVelocityVector;
                float speedKt = velocity.magnitude * (3600f / CounterArmMath.UnityPerNmi);
                bool airborne = !identified && (speedKt > 100f || (position.Value.y > 1f && speedKt > 25f));
                if (airborne || kind == MapVisualType.Air || kind == MapVisualType.Helicopter)
                    p.Air = Math.Min(nm, p.Air);
                bool sam = kind == MapVisualType.SAM ||
                    (identified && pair.Key is Vessel v && v._obp != null && v._obp._aawCapability > 0);
                if (sam)
                {
                    p.Sam = Math.Min(nm, p.Sam);
                    p.FireControl |= nm <= 55f;
                }
                if (airborne || sam || kind == MapVisualType.Radar || kind == MapVisualType.Missile || kind == MapVisualType.Air)
                {
                    if (p.Bearings == 0) { p.FirstBearing = bearing; p.Bearings = 1; }
                    else if (Mathf.Abs(Mathf.DeltaAngle(p.FirstBearing, bearing)) >= 15f) p.Bearings = 2;
                }
                if (identified && kind != MapVisualType.Missile) continue;
                if (velocity.sqrMagnitude <= 1e-6f) continue;
                float angle = Vector3.Angle(velocity, -offset);
                if (angle > 25f) continue;
                Missile missile = identified ? pair.Key as Missile : null;
                bool warning = false;
                var alerts = unit._dangerousMissiles;
                if (alerts != null)
                    for (int i = 0; i < alerts.Count; i++)
                    {
                        var alert = alerts[i];
                        if (alert == null || alert != pair.Key) continue;
                        warning = alert.IsGivingRWRWarning(unit);
                        break;
                    }
                p.Warning |= warning;
                bool arm = missile != null && EwTerminalState.IsAntiRadiationOrDualModeArm(missile._ap);
                p.Arm |= CounterArmMath.ClassifyObservedMissileThreat(identified, arm, p.Emitting,
                    nm, angle, speedKt,
                    position.Value.y * CounterArmMath.UnityToFeet, warning) == ObservedMissileThreatKind.ProbableArm;
                if (warning || (missile != null && !arm && EwTerminalState.IsStrictRfAmmo(missile._ap)))
                    p.Missile = Math.Min(p.Missile, nm);
            }
            return p;
        }

        private static void Evaluate(AutoCrewState st, double now, bool normal)
        {
            var unit = st.Unit;
            var p = Observe(unit, now);
            var free = AutoEwKnob.All & ~st.LockedKnobs;
            bool terminal = p.Missile <= 15f;
            if (p.RadarRange > 0 && (free & AutoEwKnob.RadarPosture) != 0 &&
                (normal || (p.Arm && p.Burning)))
            {
                var posture = AutoEwMath.EvaluateRadarPosture(p.Hostile, p.Warning, p.Jammed, p.Loss,
                    p.Arm, p.OffAxis, EwUnitStateManager.IsRadarBurnThroughCappedByJamBus(unit));
                st.Posture = posture;
                st.Applied |= AutoEwKnob.RadarPosture;
                if ((p.Burning && posture != RadarEnergyMode.BurnThrough) ||
                    (p.Balanced && posture != RadarEnergyMode.Balanced) || (p.Stealth && posture != RadarEnergyMode.Lpi))
                {
                    TotalPostureShifts++;
                    st.LastAction = posture == RadarEnergyMode.Lpi ? "Stealth" :
                        posture == RadarEnergyMode.BurnThrough ? "Burn-Through" : "Balanced";
                    if (EwConfig.VerboseLogging)
                        EwPlugin.Log?.LogInfo(
                            $"[DynamicEW][AutoEW] t={now:0.0}s Posture {unit.DisplayNameShort} (UID {unit.UniqueID}, urgent={!normal}): -> {st.LastAction} (Hostile={p.Hostile}, Jam={p.Loss:0}%, Arm={p.Arm}, OffAxis={p.OffAxis})");
                }
            }

            bool air = unit is Aircraft || unit is Helicopter;
            if (!air && unit is not Vessel) return;
            int count = PodCount(unit);
            bool shipNoise = HasShipNoiseJammer(unit);
            if (count == 0 && !shipNoise)
            {
                if (normal && st.AutoDisabledNoseRadars.Count > 0) SetQuiet(st, false);
                st.Applied &= AutoEwKnob.RadarPosture;
                st.TerminalBand = false;
                return;
            }
            bool pure = EwUnitStateManager.GetEffectiveEaMode(unit) == AirborneEaMode.C2Attack;
            bool radiating = EwMultiPodAndSurgeManager.HasRadiatingCrewJammer(unit);
            bool inbound = !float.IsPositiveInfinity(p.Missile);
            EwMultiPodAndSurgeManager.GetPodAndEscortSummary(unit, out var pods);
            int screened = pods?.ScreenedFriendlyCount ?? 0;

            if ((free & AutoEwKnob.JammerFocusAndMode) != 0 && (normal || terminal || st.TerminalBand || pure))
            {
                bool coordinated = EwShotCallerManager.ControlsBand(unit);
                var focus = AutoEwMath.EvaluateJammerFocusAndMode(pure, coordinated, inbound, p.Missile,
                    p.FireControl, radiating);
                st.TerminalBand = !pure && p.Missile <= 12f;
                if (focus.noChange)
                    st.Applied &= ~AutoEwKnob.JammerFocusAndMode;
                else if (normal || terminal)
                {
                    bool change = EwUnitStateManager.GetEffectiveJammerMode(unit) != focus.mode ||
                        EwUnitStateManager.GetEffectiveJammerFocusBand(unit) != focus.band;
                    st.Mode = focus.mode;
                    st.Band = focus.band;
                    st.Applied |= AutoEwKnob.JammerFocusAndMode;
                    if (change)
                    {
                        TotalBandShifts++;
                        st.LastAction = st.Band == JammerFocusBand.Auto ? "Wide / Auto" :
                            st.Band == JammerFocusBand.FireControl ? "Spot / Fire Control" : "Spot / Seekers";
                        if (EwConfig.VerboseLogging)
                            EwPlugin.Log?.LogInfo(
                                $"[DynamicEW][AutoEW] t={now:0.0}s Band {unit.DisplayNameShort} (UID {unit.UniqueID}, urgent={!normal}): -> {st.LastAction} (Coord={coordinated}, Msl={(inbound ? p.Missile.ToString("0.0") + "nm" : "none")}, Fcr={p.FireControl})");
                    }
                }
            }

            if (count == 0)
            {
                if (normal && st.AutoDisabledNoseRadars.Count > 0) SetQuiet(st, false);
                st.Applied &= AutoEwKnob.RadarPosture | AutoEwKnob.JammerFocusAndMode;
                return;
            }

            if (air && normal && (free & AutoEwKnob.PodStrategy) != 0)
            {
                var strategy = AutoEwMath.EvaluatePodStrategy(radiating, p.Sam, screened, p.Bearings,
                    pods?.TotalOffensivePods ?? count);
                if (strategy != EwUnitStateManager.GetEffectivePodStrategy(unit))
                {
                    TotalPodShifts++;
                    if (pods != null) pods.ForceSenseDirty = true;
                    st.LastAction = strategy == AirbornePodStrategy.EcoLoiter ? "Eco Loiter" :
                        strategy == AirbornePodStrategy.AutoSplit ? "Auto Split" : "Full Corridor";
                    if (EwConfig.VerboseLogging)
                        EwPlugin.Log?.LogInfo(
                            $"[DynamicEW][AutoEW] t={now:0.0}s Pods {unit.DisplayNameShort} (UID {unit.UniqueID}): -> {st.LastAction} (Rad={radiating}, Sam={(float.IsPositiveInfinity(p.Sam) ? "none" : p.Sam.ToString("0.0") + "nm")}, Screened={screened}, Bearings={p.Bearings})");
                }
                st.Pods = strategy;
                st.Applied |= AutoEwKnob.PodStrategy;
            }

            if (air && normal && (free & AutoEwKnob.QuietJamming) != 0)
            {
                bool fighter = EwConfig.EnableAirbornePowerManagement &&
                    EwUnitStateManager.ClassifyAirframeBusClass(unit) == AirframeEwBusClass.TacticalFighterBus;
                bool? quiet = AutoEwMath.EvaluateQuietJamming(fighter, radiating, p.Air, StrictEmcon(unit));
                if (quiet.HasValue) SetQuiet(st, quiet.Value);
            }

            if ((free & AutoEwKnob.Surge) == 0 || !EwConfig.EnableJammerSurge) return;
            EwMultiPodAndSurgeManager.GetThermalState(unit, out float heat, out bool surging, out bool overheated);
            if (!surging) st.StartedSurge = false;
            bool thermal = surging && heat >= AutoEwMath.ThermalCutoff;
            if (!normal && !terminal && !thermal) return;
            bool surge = AutoEwMath.EvaluateJammerSurge(radiating, surging, overheated, heat, inbound,
                p.Missile, screened, p.Sam, pure);
            if (surge != surging) OrderSurge(st, now, surge, thermal);
        }

        private static void OrderSurge(AutoCrewState st, double now, bool surge, bool thermal)
        {
            if (EwMultiPodAndSurgeManager.SetUnitSurge(st.Unit, surge) != surge) return;
            st.LastSurgeOrder = now;
            st.StartedSurge = surge;
            if (surge) TotalSurgeActivations++;
            if (thermal) TotalSurgeThermalCutoffs++;
            st.LastAction = surge ? "Surge on" : thermal ? "Surge thermal cutoff" : "Surge off";
            if (EwConfig.VerboseLogging)
                EwPlugin.Log?.LogInfo(
                    $"[DynamicEW][AutoEW] t={now:0.0}s Surge {st.Unit.DisplayNameShort} (UID {st.Unit.UniqueID}): -> {st.LastAction}");
        }

        private static bool StrictEmcon(ObjectBase unit) =>
            unit._ai?._excludeFromAIRadarRoutine == true || unit.Emcon?.Value == true;

        private static bool Ready(ObjectBase unit, SensorSystemRadar r) =>
            r != null && r._baseObject == unit && !r.IsDestroyed && r._radar?._rp != null &&
            r.Inoperable?.Value == false && r.IsOn != null && r.DisplayName != null;

        private static void Silence(ObjectBase unit, List<SensorSystemRadar> list, List<SensorSystemRadar> snapshot)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!Ready(unit, r) || !EwUnitStateManager.IsSensorEffectivelyOn(r) ||
                    EwUnitStateManager.IsPointDefenseRadar(unit, r) || snapshot.Contains(r)) continue;
                r.Disable();
                if (!EwUnitStateManager.IsSensorEffectivelyOn(r)) snapshot.Add(r);
            }
        }

        private static void SetQuiet(AutoCrewState st, bool quiet)
        {
            ObjectBase unit = st.Unit;
            var snapshot = st.AutoDisabledNoseRadars;
            if ((st.LockedKnobs & AutoEwKnob.QuietJamming) != 0 || StrictEmcon(unit) || unit._obp == null)
                return;
            if (EwCounterArmManager.TryGetUnitView(unit, GameTime.missionElapsedTime, out var site) &&
                (site.Phase == CounterArmUnitPhase.Dark || site.Phase == CounterArmUnitPhase.WarmingUp ||
                 site.Phase == CounterArmUnitPhase.BlinkTransmit)) return;

            if (quiet)
            {
                int before = snapshot.Count;
                Silence(unit, unit._obp._searchRadarSystems, snapshot);
                Silence(unit, unit._obp._targetingRadarSystems, snapshot);
                if (before == snapshot.Count) return;
            }
            else
            {
                bool restored = false;
                for (int i = 0; i < snapshot.Count; i++)
                {
                    var r = snapshot[i];
                    if (!Ready(unit, r) || EwUnitStateManager.IsSensorEffectivelyOn(r) || StrictEmcon(unit)) continue;
                    r.Enable(allowMessage: false, turnOffAfterEngage: false);
                    restored = true;
                }
                snapshot.Clear();
                if (!restored) return;
            }
            TotalQuietJamToggles++;
            st.LastAction = quiet ? "Nose radar quiet" : "Nose radar restored";
            if (EwConfig.VerboseLogging)
                EwPlugin.Log?.LogInfo(
                    $"[DynamicEW][AutoEW] t={GameTime.missionElapsedTime:0.0}s Quiet {unit.DisplayNameShort} (UID {unit.UniqueID}): -> {st.LastAction}");
        }
    }
}
