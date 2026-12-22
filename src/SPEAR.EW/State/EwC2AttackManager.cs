#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Compat;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SPEAR.Game;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal readonly struct C2OverlayVictimEntry
    {
        internal readonly int VictimId;
        internal readonly string VictimName;
        internal readonly float C2Load;
        internal readonly C2DisruptionLevel Level;
        internal readonly string DominantJammerName;
        internal readonly string DominantFaceName;
        internal readonly float RangeNm;
        internal readonly AirborneEaMode JammerMode;

        internal C2OverlayVictimEntry(
            int victimId,
            string victimName,
            float c2Load,
            C2DisruptionLevel level,
            string dominantJammerName,
            string dominantFaceName,
            float rangeNm,
            AirborneEaMode jammerMode)
        {
            VictimId = victimId;
            VictimName = victimName;
            C2Load = c2Load;
            Level = level;
            DominantJammerName = dominantJammerName;
            DominantFaceName = dominantFaceName;
            RangeNm = rangeNm;
            JammerMode = jammerMode;
        }
    }

    internal static class EwC2AttackManager
    {
        private static readonly Dictionary<int, C2VictimSnapshot> _victimSnapshots = new(512);
        private static readonly List<C2OverlayVictimEntry> _overlayVictims = new(64);
        private static readonly Dictionary<int, (C2DisruptionLevel Level, string FaceName, AirborneEaMode Mode)> _lastLoggedVictims = new(64);
        private static readonly Dictionary<int, (int Total, int Isolated)> _jammerDisruptedCounts = new(64);
        // CAP and strike checks can run back-to-back. Each needs its own release opportunity.
        private static readonly Dictionary<int, (double Cap, double Strike)> _aiLaunchGateUntil = new(128);
        private static readonly Dictionary<int, double> _pendingAlertSensorUntil = new(256);
        private static readonly Dictionary<int, ObjectBase> _pendingAlertUnits = new(256);
        private static readonly Dictionary<int, double> _aiModeNextEvalTime = new(64);
        private static readonly Dictionary<int, double> _lastOffboardLogTime = new(64);
        private static readonly List<int> _expired = new(256);
        private static readonly List<(ObjectBase Unit, int Index, int Start, int End)> Severe = new(256);
        private static readonly List<int> SevereContributors = new(512);
        private static readonly Func<ObjectBase, bool> RawIsolated = IsRawIsolated;

        private static bool IsRawIsolated(ObjectBase unit) =>
            _victimSnapshots.TryGetValue(unit.UniqueID, out var state) && state.LocalLevel == C2DisruptionLevel.Severe;

        private static readonly List<int> _contributors = new(64);
        private static readonly List<ObjectBase> _offboardScratch = new(32);
        private static readonly List<SensorSystemECM> _jammers = new(64);
        private static double _last = double.NegativeInfinity;
        private static double _lastVerboseLogTime = double.NegativeInfinity;
        private static int _lastLoggedJammerCount = -1, _lastLoggedVictimCount = -1, _lastLoggedIsolatedCount = -1;
        private static bool Enabled => EwConfig.EnableMod && EwConfig.EnableC2Attack;

        internal static int ActiveC2JammerCount => _jammers.Count;
        internal static int TotalDisruptedUnits => _victimSnapshots.Count;
        internal static int TotalIsolatedUnits, TotalDelayedAiLaunches, TotalDeferredAlerts, TotalBlockedOffboardTargets;

        internal static void CopyOverlayVictims(List<C2OverlayVictimEntry> dst, int maxCount)
        {
            dst.Clear();
            if (!Enabled || _overlayVictims.Count == 0 || maxCount <= 0) return;
            int count = _overlayVictims.Count < maxCount ? _overlayVictims.Count : maxCount;
            for (int i = 0; i < count; i++)
                dst.Add(_overlayVictims[i]);
        }

        internal static bool TryGetVictimState(ObjectBase unit, out C2VictimSnapshot snap)
        {
            snap = default;
            return Enabled && unit != null && _victimSnapshots.TryGetValue(unit.UniqueID, out snap);
        }

        internal static float GetLoad(int id) =>
            Enabled && _victimSnapshots.TryGetValue(id, out var snap) ? snap.C2Load : 0f;

        internal static void GetJammerDisruptedSummary(ObjectBase unit, out int total, out int isolated)
        {
            _jammerDisruptedCounts.TryGetValue(unit.UniqueID, out var count);
            total = count.Total;
            isolated = count.Isolated;
        }

        internal static void Tick(double now)
        {
            if (!Enabled)
            {
                if (_last != double.NegativeInfinity)
                {
                    FlushAlerts(now);
                    ClearAll();
                }
                return;
            }
            if (GameTime.IsPaused()) return;
            if (now < _last)
            {
                ClearAll();
                EwUnitStateManager.ClearEaModes();
            }
            if (now - _last < .5) return;
            _last = now;
            _jammers.Clear();
            Severe.Clear();
            SevereContributors.Clear();
            _victimSnapshots.Clear();
            _overlayVictims.Clear();
            _jammerDisruptedCounts.Clear();
            TotalIsolatedUnits = 0;
            var all = Singleton<ObjectsManager>.Instance?._listOfAllObjects;
            if (all == null) return;
            var active = EwJammerRegistry.ActiveJammers;
            for (int i = 0; i < active.Count; i++)
            {
                var jammer = active[i];
                var host = jammer?._baseObject;
                if (host == null || host.IsDestroyed || host._taskforce == null ||
                    !EwUnitStateManager.IsJammerRadiatingNoise(jammer) || !jammer.Jams.Value ||
                    jammer._ecm._ep._type == ECMParameters.ECMType.Defensive || EwReceiverModel.InPause(jammer) ||
                    !EwMultiPodAndSurgeManager.IsCanonicalArrayGroupJammer(jammer, host) ||
                    !EwUnitStateManager.HasUnitC2AttackCapability(host)) continue;
                EvaluateAiMode(host, jammer, all, now);
                if (EwUnitStateManager.GetEffectiveEaMode(host) != AirborneEaMode.RadarEa) _jammers.Add(jammer);
            }

            if (_jammers.Count != 0)
                for (int i = 0; i < all.Count; i++)
                {
                    var unit = all[i];
                    if (unit == null || unit.IsDestroyed || unit is Missile || unit._obp == null ||
                        unit is Aircraft { _isInFlight: false } || unit is Helicopter { _isInFlight: false } ||
                        unit._taskforce == null || unit.isSubmerged() || unit._type == ObjectBase.ObjectType.Decoy ||
                        unit._type == ObjectBase.ObjectType.Chaff ||
                        unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.Deco) ||
                        unit._obp._unitRoles.Contains(ObjectBaseParameters.UnitRoles.SeaMine)) continue;
                    EvaluateVictim(unit);
                }
            // LocalLevel remains raw throughout this pass, so relief cannot cascade.
            for (int i = 0; i < Severe.Count; i++)
            {
                var entry = Severe[i];
                if (!EwDatalinkRelayManager.TryFindC2IsolationReliefRelay(entry.Unit, RawIsolated, out var relay)) continue;
                var e = _overlayVictims[entry.Index];
                var relieved = new C2VictimSnapshot(e.C2Load, relay.DisplayNameShort ?? "?");
                _victimSnapshots[e.VictimId] = relieved;
                _overlayVictims[entry.Index] = new C2OverlayVictimEntry(e.VictimId, e.VictimName, relieved.C2Load,
                    relieved.Level, e.DominantJammerName, e.DominantFaceName, e.RangeNm, e.JammerMode);
                TotalIsolatedUnits--;
                for (int j = entry.Start; j < entry.End; j++)
                {
                    int id = SevereContributors[j];
                    var count = _jammerDisruptedCounts[id];
                    _jammerDisruptedCounts[id] = (count.Total, count.Isolated - 1);
                }
            }
            FlushAlerts(now);
            EmitVerboseTelemetry(now);
            _expired.Clear();
            foreach (var pair in _aiLaunchGateUntil)
                if (GetLoad(pair.Key) < C2AttackMath.HeavyThreshold) _expired.Add(pair.Key);
            for (int i = 0; i < _expired.Count; i++) _aiLaunchGateUntil.Remove(_expired[i]);
        }

        private static bool HasFriendlyAircraftNearTarget(ObjectBase host, Vector3 targetPos, List<ObjectBase> all, float radiusSq)
        {
            for (int i = 0; i < all.Count; i++)
            {
                var friend = all[i];
                if (friend == null || friend == host || friend.IsDestroyed || friend is not Aircraft ||
                    friend._taskforce == null || (friend._taskforce != host._taskforce &&
                    host._taskforce.RelationshipTo(friend._taskforce) != RelationsState.Friendly)) continue;
                if ((friend.transform.position - targetPos).sqrMagnitude <= radiusSq)
                    return true;
            }
            return false;
        }

        private static void EvaluateAiMode(ObjectBase host, SensorSystemECM jammer, List<ObjectBase> all, double now)
        {
            if (host.IsPlayerObject || EwUnitStateManager.HasManualEaModeOverride(host) ||
                (_aiModeNextEvalTime.TryGetValue(host.UniqueID, out double next) && now < next)) return;
            _aiModeNextEvalTime[host.UniqueID] = now + 20;
            float radius = 40f * EscortAndSurgeMath.UnityPerNmi;
            float radiusSq = radius * radius;
            var target = jammer._associatedTarget;
            var mode = AirborneEaMode.C2Attack;
            if (target != null && !target.IsDestroyed && target._obp != null && target._obp._aawCapability > 0)
            {
                if (HasFriendlyAircraftNearTarget(host, target.transform.position, all, radiusSq))
                    mode = AirborneEaMode.Hybrid;
            }
            else if (jammer._geoPositionTargeted)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    var cand = all[i];
                    if (cand == null || cand.IsDestroyed || cand._obp == null || cand._obp._aawCapability <= 0 ||
                        cand._taskforce == null || cand._taskforce == host._taskforce ||
                        host._taskforce.RelationshipTo(cand._taskforce) != RelationsState.Hostile) continue;
                    Vector3 candPos = cand.transform.position;
                    if (!EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(jammer, host, candPos,
                        out _, out var faceEp, out _, out _)) continue;
                    float halfFov = (faceEp._jamConeFov > 1f ? faceEp._jamConeFov : 30f) * 0.5f;
                    if (!EwMultiPodAndSurgeManager.TryMatchAnyBeamForVictim(jammer, host, candPos, halfFov, out _, out _))
                        continue;
                    if (HasFriendlyAircraftNearTarget(host, candPos, all, radiusSq))
                    {
                        mode = AirborneEaMode.Hybrid;
                        break;
                    }
                }
            }
            if (EwUnitStateManager.GetEffectiveEaMode(host) != mode)
                EwUnitStateManager.SetUnitEaMode(host, mode, false);
        }

        private static DatalinkJamTier Tier(ObjectBase unit)
        {
            if (CecEwBridge.TryGetPlatformDatalinkInfo(unit, out var flags, out int tier) && flags != EwDatalinkFlags.None)
                return DatalinkEwProfile.FromDatalinkStandard(flags, tier).Tier;
            // Native 0..5 increases with sophistication. Only explicit SATCOM gets the ceiling.
            return ReactionTime.DatalinkTier(unit) switch
            {
                >= 5 => DatalinkJamTier.Tier1_DirectionalLpi,
                >= 2 => DatalinkJamTier.Tier2_FhssTactical,
                _ => DatalinkJamTier.Tier3_LegacyNarrowband
            };
        }

        private static void EvaluateVictim(ObjectBase victim)
        {
            _contributors.Clear();
            Vector3 pos = victim.transform.position;
            float total = 0, resilience = 0, bestLoad = 0f, bestDistUnity = 0f;
            bool satcom = false;
            ObjectBase bestHost = null;
            SensorSystemECM bestFace = null;
            AirborneEaMode bestMode = AirborneEaMode.C2Attack;
            for (int i = 0; i < _jammers.Count; i++)
            {
                var jammer = _jammers[i];
                var host = jammer._baseObject;
                if (host._taskforce == victim._taskforce ||
                    host._taskforce.RelationshipTo(victim._taskforce) != RelationsState.Hostile ||
                    !EwMultiPodAndSurgeManager.TryResolveEffectiveArrayFace(jammer, host, pos,
                        out var face, out var ep, out var profile, out _)) continue;

                Vector3 origin = face.SensorPosition;
                float dist = (pos - origin).magnitude;
                if (dist > RadarCalculator.getRadarHorizon(origin.y, pos.y, false, Utils.TerrainAltForHorizon(host, victim))) continue;
                var los = TerrainUtils.IsLineOfSightBetween(host, victim, origin.y);
                if (!los._isValid || !los._los) continue;

                float best = 0f;
                var bands = ep._frequencies;
                for (int j = 0; bands != null && j < bands.Count; j++)
                {
                    var freq = bands[j];
                    float factor = C2AttackMath.GetC2BandWeight(EwUnitStateManager.ClassifyC2Band(freq));
                    if (EwConfig.EnableFiniteBandPower)
                        factor *= EwMultiPodAndSurgeManager.GetBandPowerFactorForJammer(face, host, freq, in profile);
                    if (factor > best) best = factor;
                }
                if (best <= 0f) continue;
                if (resilience == 0)
                {
                    var tier = Tier(victim);
                    satcom = tier == DatalinkJamTier.Tier0_SatcomImmune;
                    resilience = C2AttackMath.ComputeVictimResilience(tier, CrewAdapter.GetSkillTierIndex(victim),
                        SPEAR.CEC.CecModuleSimulation.GetState(victim).Factor);
                }
                AirborneEaMode hostMode = EwUnitStateManager.GetEffectiveEaMode(host);
                float angle = EwMultiPodAndSurgeManager.GetBestBeamAngleDeg(jammer, host, pos, true);
                float half = (ep._jamConeFov > 1 ? ep._jamConeFov : 30f) * .5f;
                float emission = EwPhysicsMath.ComputeJammerOffBoresightEmission(angle, half, profile.Architecture);
                float combined = EwMultiPodAndSurgeManager.GetUnitCombinedPowerMult(face, host, in profile, pos, true, out float peak);
                float load = C2AttackMath.ComputeJammerC2Contribution(peak, ep._gainFactor, profile.C2PowerScale,
                    C2AttackMath.GetC2AttackModeMultiplier(hostMode),
                    best, 1f, combined, emission, dist * (float)(EwPhysicsMath.UnityToMeters / 1000), resilience);
                if (load <= 0) continue;
                total += load;
                if (load > bestLoad)
                {
                    bestLoad = load;
                    bestHost = host;
                    bestFace = face;
                    bestDistUnity = dist;
                    bestMode = hostMode;
                }
                if (!_contributors.Contains(host.UniqueID)) _contributors.Add(host.UniqueID);
            }
            total = C2AttackMath.ClampVictimC2Load(total, satcom);
            if (total < C2AttackMath.LightThreshold) return;
            var snap = new C2VictimSnapshot(total);
            _victimSnapshots[victim.UniqueID] = snap;
            string faceLabel = bestFace?._ecm?._ep?._systemName ?? bestFace?.DisplayName.Value ?? "?";
            _overlayVictims.Add(new C2OverlayVictimEntry(
                victim.UniqueID,
                victim.DisplayNameShort ?? victim.name ?? "?",
                snap.C2Load,
                snap.Level,
                bestHost?.DisplayNameShort ?? "?",
                faceLabel,
                bestDistUnity / EscortAndSurgeMath.UnityPerNmi,
                bestMode));
            int isolated = snap.LocalPlotOnly ? 1 : 0;
            if (snap.LocalPlotOnly)
            {
                int start = SevereContributors.Count;
                for (int i = 0; i < _contributors.Count; i++) SevereContributors.Add(_contributors[i]);
                Severe.Add((victim, _overlayVictims.Count - 1, start, SevereContributors.Count));
            }
            TotalIsolatedUnits += isolated;
            for (int i = 0; i < _contributors.Count; i++)
            {
                int id = _contributors[i];
                _jammerDisruptedCounts.TryGetValue(id, out var count);
                _jammerDisruptedCounts[id] = (count.Total + 1, count.Isolated + isolated);
            }
        }

        private static void EmitVerboseTelemetry(double now)
        {
            if (!EwConfig.VerboseLogging || EwPlugin.Log == null) return;

            bool changed = _jammers.Count != _lastLoggedJammerCount ||
                _overlayVictims.Count != _lastLoggedVictimCount ||
                TotalIsolatedUnits != _lastLoggedIsolatedCount;

            if (!changed)
            {
                for (int i = 0; i < _overlayVictims.Count; i++)
                {
                    var e = _overlayVictims[i];
                    if (!_lastLoggedVictims.TryGetValue(e.VictimId, out var prev) ||
                        prev.Level != e.Level ||
                        prev.Mode != e.JammerMode ||
                        !string.Equals(prev.FaceName, e.DominantFaceName, StringComparison.Ordinal))
                    {
                        changed = true;
                        break;
                    }
                }
            }

            bool periodic = (_overlayVictims.Count > 0 || _jammers.Count > 0) && now - _lastVerboseLogTime >= 10.0;
            if (!changed && !periodic) return;

            _lastVerboseLogTime = now;
            _lastLoggedJammerCount = _jammers.Count;
            _lastLoggedVictimCount = _overlayVictims.Count;
            _lastLoggedIsolatedCount = TotalIsolatedUnits;
            _lastLoggedVictims.Clear();

            EwPlugin.Log.LogInfo(
                $"[DynamicEW][C2] t={now:0.0}s jammers={_jammers.Count} disrupted={_overlayVictims.Count} isolated={TotalIsolatedUnits}");
            int limit = _overlayVictims.Count < 16 ? _overlayVictims.Count : 16;
            for (int i = 0; i < limit; i++)
            {
                var e = _overlayVictims[i];
                _lastLoggedVictims[e.VictimId] = (e.Level, e.DominantFaceName, e.JammerMode);
                EwPlugin.Log.LogInfo(
                    $"[DynamicEW][C2]   victim={e.VictimName} load={e.C2Load:0.00} ({e.Level}) range={e.RangeNm:0.0}nm via {e.DominantJammerName}[{e.DominantFaceName}] mode={e.JammerMode}");
            }
        }

        internal static bool ShouldThrottleAiAirLaunch(ObjectBase host, bool strike = false)
        {
            if (!TryGetVictimState(host, out var snap) || host.IsPlayerObject) return false;
            float delay = C2AttackMath.ComputeAiLaunchThrottleSec(snap.LocalLevel);
            if (delay <= 0f) return false;
            int id = host.UniqueID;
            double now = GameTime.missionElapsedTime;
            _aiLaunchGateUntil.TryGetValue(id, out var gates);
            double until = strike ? gates.Strike : gates.Cap;
            if (until > now) return true;
            bool permit = until > 0;
            double next = permit ? 0 : now + delay;
            _aiLaunchGateUntil[id] = strike ? (gates.Cap, next) : (next, gates.Strike);
            if (permit) return false;
            TotalDelayedAiLaunches++;
            return true;
        }

        internal static bool TryDeferAiRaiseAlertSensor(ObjectBase unit)
        {
            if (!TryGetVictimState(unit, out var snap) || !snap.LocalPlotOnly || unit.IsPlayerObject ||
                unit.IsDestroyed || unit.Emcon.Value || unit.HasObservedIdentifiedInboundWeapon()) return false;
            int id = unit.UniqueID;
            if (_pendingAlertSensorUntil.ContainsKey(id)) return true;
            _pendingAlertSensorUntil[id] = GameTime.missionElapsedTime +
                C2AttackMath.ComputeRaiseAlertDeferralSec(CrewAdapter.GetSkillTierIndex(unit));
            _pendingAlertUnits[id] = unit;
            TotalDeferredAlerts++;
            return true;
        }

        private static void FlushAlerts(double now)
        {
            _expired.Clear();
            foreach (var pair in _pendingAlertUnits)
            {
                var unit = pair.Value;
                if (unit == null || unit.IsDestroyed || now >= _pendingAlertSensorUntil[pair.Key] ||
                    !TryGetVictimState(unit, out var snapshot) || !snapshot.LocalPlotOnly || unit.HasObservedIdentifiedInboundWeapon())
                    _expired.Add(pair.Key);
            }
            for (int i = 0; i < _expired.Count; i++)
            {
                int id = _expired[i];
                if (!_pendingAlertUnits.TryGetValue(id, out var unit)) continue;
                _pendingAlertUnits.Remove(id);
                _pendingAlertSensorUntil.Remove(id);
                if (unit != null && !unit.IsDestroyed && !unit.Emcon.Value &&
                    !EwCounterArmManager.ShouldSuppressRaiseAlertRadarEnable(unit)) unit.EnableAllActiveSensors(false);
            }
        }

        internal static void ClearTaskforceCuedTargetsIfIsolated(AI ai, ObjectBase unit)
        {
            if (!Enabled || ai == null || unit == null || ai._taskforceCuedMissileTargets == null ||
                ai._taskforceCuedMissileTargets.Count == 0) return;
            if (!TryGetVictimState(unit, out var snap) || !snap.LocalPlotOnly) return;
            int cleared = ai._taskforceCuedMissileTargets.Count;
            ai._taskforceCuedMissileTargets.Clear();
            TotalBlockedOffboardTargets += cleared;
            if (EwConfig.VerboseLogging)
            {
                EwPlugin.Log?.LogInfo(
                    $"[DynamicEW][C2] Blocked {cleared} taskforce-cued missile target(s) on {unit.DisplayNameShort} (Severe isolation).");
            }
        }

        internal static void StripOffboardTargetsIfIsolated(AI ai, ObjectBase unit)
        {
            if (!Enabled || ai == null || unit == null) return;
            var targets = ai._possibleTargetsWithPriorities;
            if (targets == null || targets.Count == 0) return;
            if (!TryGetVictimState(unit, out var snap) || !snap.LocalPlotOnly) return;
            PlottingTable localTable = unit.PlottingTable;
            if (localTable == null || ReferenceEquals(localTable, unit._taskforce?.PlottingTable)) return;
            var localVehicles = localTable.LocalVehicles;
            if (localVehicles == null) return;

            ObjectBase playerManualOrder = unit.IsPlayerObject ? ai._objectToDestroy : null;
            _offboardScratch.Clear();
            foreach (var pair in targets)
            {
                ObjectBase cand = pair.Key;
                if (cand == null || cand._taskforce == unit._taskforce || cand == playerManualOrder) continue;
                if (!localVehicles.ContainsKey(cand))
                    _offboardScratch.Add(cand);
            }
            if (_offboardScratch.Count == 0) return;
            for (int i = 0; i < _offboardScratch.Count; i++)
                targets.Remove(_offboardScratch[i]);
            TotalBlockedOffboardTargets += _offboardScratch.Count;
            if (EwConfig.VerboseLogging)
            {
                double now = GameTime.missionElapsedTime;
                if (!_lastOffboardLogTime.TryGetValue(unit.UniqueID, out double lastLog) || now - lastLog >= 10.0)
                {
                    _lastOffboardLogTime[unit.UniqueID] = now;
                    EwPlugin.Log?.LogInfo(
                        $"[DynamicEW][C2] Stripped {_offboardScratch.Count} off-board AI target(s) on {unit.DisplayNameShort} (Severe local-plot isolation).");
                }
            }
            _offboardScratch.Clear();
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null) return;
            int id = unit.UniqueID;
            if (_victimSnapshots.TryGetValue(id, out var snap) && snap.LocalPlotOnly) TotalIsolatedUnits--;
            _victimSnapshots.Remove(id);
            _lastLoggedVictims.Remove(id);
            for (int i = _overlayVictims.Count - 1; i >= 0; i--)
                if (_overlayVictims[i].VictimId == id) _overlayVictims.RemoveAt(i);
            _jammerDisruptedCounts.Remove(id);
            _aiLaunchGateUntil.Remove(id);
            _pendingAlertSensorUntil.Remove(id);
            _pendingAlertUnits.Remove(id);
            _aiModeNextEvalTime.Remove(id);
            _lastOffboardLogTime.Remove(id);
            for (int i = _jammers.Count - 1; i >= 0; i--)
                if (_jammers[i] == null || _jammers[i]._baseObject == unit) _jammers.RemoveAt(i);
        }

        internal static void ClearAll()
        {
            _last = double.NegativeInfinity;
            _lastVerboseLogTime = double.NegativeInfinity;
            _lastLoggedJammerCount = _lastLoggedVictimCount = _lastLoggedIsolatedCount = -1;
            Severe.Clear();
            SevereContributors.Clear();
            _victimSnapshots.Clear();
            _overlayVictims.Clear();
            _lastLoggedVictims.Clear();
            _jammerDisruptedCounts.Clear();
            _aiLaunchGateUntil.Clear();
            _pendingAlertSensorUntil.Clear();
            _pendingAlertUnits.Clear();
            _aiModeNextEvalTime.Clear();
            _lastOffboardLogTime.Clear();
            _jammers.Clear();
            _contributors.Clear();
            _offboardScratch.Clear();
            _expired.Clear();
            TotalIsolatedUnits = TotalDelayedAiLaunches = TotalDeferredAlerts = TotalBlockedOffboardTargets = 0;
        }
    }
}
