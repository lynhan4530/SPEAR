#nullable disable
using System;
using System.Collections.Generic;
using DynamicEwMod.Config;
using DynamicEwMod.Data;
using DynamicEwMod.Physics;
using SeaPower;
using UnityEngine;

namespace DynamicEwMod.State
{
    internal sealed class CounterArmUnitState
    {
        internal int UnitId;
        internal bool HasExplicitMode;
        internal CounterArmMode Mode = CounterArmMode.Off;
        internal CounterArmUnitPhase Phase = CounterArmUnitPhase.Inactive;
        internal CounterArmTriageDecision LastTriage = CounterArmTriageDecision.Standby;
        internal bool ManualOverrideLocked;
        internal bool ExplicitEmconActive;
        internal bool HasArm;
        internal int NearestArmUid;
        internal int LastArmUid;
        internal float NearestArmAngleDeg = 180f;
        internal Vector3 NearestArmDirUnity;
        internal Vector3 NearestArmPosUnity;
        internal string UmbrellaProtectorName;
        internal CounterArmTriageDecision PreviousTriage;
        internal double WarmupCompleteTime = -1.0;
        internal bool BlinkHandoffPending;
        internal bool SaturationAbort;
        internal double ReactionCompleteTime = -1.0;
        internal double DarkUntilTime = -1.0;
        internal double BlinkSwapTime = -1.0;
        internal double LastArmSeenTime = -1000.0;
        internal float NearestArmDistNm = 999f;
        internal ObjectBase BlinkPartner;
        internal string StatusDetail = string.Empty;
        internal readonly List<SensorSystemRadar> DisabledRadarsSnapshot = new List<SensorSystemRadar>(8);
    }

    internal sealed class ArmFlightState
    {
        internal int MissileUid;
        internal ArmGeneration Gen;
        internal bool EverLockedEmitter;
        internal double LastPassiveLockTime = -1.0;
        internal double LostLockTime = -1.0;
        internal int LastLockedTargetUid;
        internal int BlinkSwitchCount;
        internal Vector3 LastLockedPosUnity;
        internal Vector3 Gen1MissLateralDir;
        internal bool Gen1LossCounted;
        internal bool MmwTerminalActive;
        internal bool MmwCounted;

        internal void Reset(int missileUid, ArmGeneration gen)
        {
            MissileUid = missileUid;
            Gen = gen;
            EverLockedEmitter = false;
            LastPassiveLockTime = -1.0;
            LostLockTime = -1.0;
            LastLockedTargetUid = 0;
            BlinkSwitchCount = 0;
            LastLockedPosUnity = Vector3.zero;
            Gen1MissLateralDir = Vector3.zero;
            Gen1LossCounted = false;
            MmwTerminalActive = false;
            MmwCounted = false;
        }
    }

    internal struct CounterArmUnitView
    {
        internal CounterArmMode Mode;
        internal CounterArmUnitPhase Phase;
        internal CounterArmTriageDecision Triage;
        internal float RemainingSeconds;
        internal float NearestArmDistNm;
        internal string PartnerName;
        internal string StatusDetail;
        internal bool ManualOverrideLocked;
    }

    internal static class EwCounterArmManager
    {
        internal static bool IsCounterArmInternalSensorOrder;

        private static readonly Dictionary<int, CounterArmUnitState> _unitStates =
            new Dictionary<int, CounterArmUnitState>(64);

        private static readonly Dictionary<int, ArmFlightState> _armStates =
            new Dictionary<int, ArmFlightState>(32);

        private static readonly Stack<ArmFlightState> _armPool =
            new Stack<ArmFlightState>(32);

        private static readonly List<(ObjectBase Unit, CounterArmUnitPhase Phase)> _scratchUnits =
            new List<(ObjectBase, CounterArmUnitPhase)>(64);

        private static readonly List<ObjectBase> _groupSites = new List<ObjectBase>(32);

        private static double _lastTickTime = -1000.0;
        private static double _lastUiCountdownNotifyTime = -1000.0;
        private const string SaturationDetail = "Dual ARM saturation — going dark";

        internal static int TotalCounterArmShutoffs;
        internal static int TotalBlinkHandoffs;
        internal static int TotalTriageHolds;
        internal static int TotalUmbrellaHolds;
        internal static int TotalGen1LockLossMisses;
        internal static int TotalBlinkSeductions;
        internal static int TotalGen3MmwAcquisitions;

        internal static List<ObjectBase> GetAllObjects()
        {
            var manager = Singleton<ObjectsManager>.Instance;
            return manager == null ? null : manager._listOfAllObjects;
        }

        internal static bool IsEligibleUnit(ObjectBase unit)
        {
            if (unit == null || unit.IsDestroyed || unit._obp == null)
                return false;

            // Strictly Land SAM sites and Ground Radars only — never ships or aircraft.
            if (unit is not LandUnit)
                return false;

            int searchCount = unit._obp._searchRadarSystems?.Count ?? 0;
            int fcrCount = unit._obp._targetingRadarSystems?.Count ?? 0;
            return searchCount + fcrCount > 0;
        }

        // A null mode means an enabled AI site. It participates even before
        // we know whether its own effective mode is AutoShutoff or Blinking.
        private static CounterArmMode? GetLocalMode(ObjectBase unit)
        {
            if (_unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState st) && st.HasExplicitMode)
                return st.Mode;

            if (unit.IsPlayerObject || !EwConfig.EnableCounterArmDoctrine || !EwConfig.EnableAiCounterArm)
                return CounterArmMode.Off;

            return null;
        }

        internal static CounterArmMode GetMode(ObjectBase unit)
        {
            if (!IsEligibleUnit(unit))
                return CounterArmMode.Off;

            return GetLocalMode(unit) ?? (FindEligibleBlinkingPartner(unit) != null
                ? CounterArmMode.Blinking : CounterArmMode.AutoShutoff);
        }

        internal static void SetMode(ObjectBase unit, CounterArmMode mode, bool isPlayerAction = true)
        {
            if (IsCounterArmInternalSensorOrder || !IsEligibleUnit(unit))
                return;

            CounterArmUnitState st = GetOrCreateUnitState(unit);
            st.HasExplicitMode = true;
            st.Mode = mode;
            if (isPlayerAction)
                st.ManualOverrideLocked = false;

            if (mode == CounterArmMode.Off)
            {
                if (IsUnitInCounterArmDark(st))
                    RestoreRadars(unit, st);
                ResetPhase(st, CounterArmUnitPhase.Inactive, st.ExplicitEmconActive ? "EMCON" : string.Empty);
            }
            else if (!st.ExplicitEmconActive &&
                     (st.Phase == CounterArmUnitPhase.Inactive || st.Phase == CounterArmUnitPhase.ManualOverride))
            {
                ResetPhase(st, CounterArmUnitPhase.Standby, string.Empty);
            }

            EwUnitStateManager.NotifyStateChanged();
        }

        internal static void SetGroupMode(ObjectBase unit, CounterArmMode mode)
        {
            if (IsCounterArmInternalSensorOrder || !IsEligibleUnit(unit))
                return;

            _groupSites.Clear();
            _groupSites.Add(unit);
            CollectOtherSites(unit, _groupSites);
            for (int i = 0; i < _groupSites.Count; i++)
                SetMode(_groupSites[i], mode, isPlayerAction: true);
            _groupSites.Clear();
        }

        internal static bool HasGroupBlinkingOrEligiblePartners(ObjectBase unit)
        {
            return IsEligibleUnit(unit) && CollectOtherSites(unit, null);
        }

        // A visibility query stops at the first match and never touches the click's scratch list.
        private static bool CollectOtherSites(ObjectBase unit, List<ObjectBase> sites)
        {
            var stations = unit.Formation?.Stations;
            if (stations != null)
            {
                for (int i = 0; i < stations.Count; i++)
                {
                    ObjectBase member = stations[i]?.UnitObject;
                    if (member == unit || !IsEligibleUnit(member) || member._taskforce != unit._taskforce)
                        continue;
                    if (sites == null)
                        return true;
                    if (!sites.Contains(member))
                        sites.Add(member);
                }
            }

            var units = unit._taskforce?._taskforceUnits;
            if (units != null)
            {
                Vector3 origin = unit.transform.position;
                const float radius = CounterArmMath.BlinkingPartnerMaxNm * CounterArmMath.UnityPerNmi;
                for (int i = 0; i < units.Count; i++)
                {
                    ObjectBase member = units[i];
                    if (member == unit || !IsEligibleUnit(member) || member._taskforce != unit._taskforce ||
                        (member.transform.position - origin).sqrMagnitude > radius * radius)
                        continue;
                    if (sites == null)
                        return true;
                    if (!sites.Contains(member))
                        sites.Add(member);
                }
            }
            return sites != null && sites.Count > 1;
        }

        internal static bool TryGetUnitView(ObjectBase unit, double now, out CounterArmUnitView view)
        {
            view = default;
            if (unit == null || !IsEligibleUnit(unit))
                return false;

            CounterArmMode mode = GetMode(unit);
            view.Mode = mode;

            if (!_unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState st))
            {
                view.Phase = mode == CounterArmMode.Off ? CounterArmUnitPhase.Inactive : CounterArmUnitPhase.Standby;
                view.Triage = CounterArmTriageDecision.Standby;
                return true;
            }

            if (st.ExplicitEmconActive)
            {
                view.Phase = CounterArmUnitPhase.Inactive;
                view.StatusDetail = "EMCON";
                return true;
            }

            view.Phase = mode == CounterArmMode.Off ? CounterArmUnitPhase.Inactive : st.Phase;
            view.Triage = st.LastTriage;
            view.NearestArmDistNm = st.NearestArmDistNm;
            view.PartnerName = st.BlinkPartner == null ? string.Empty : st.BlinkPartner.DisplayNameShort ?? "Partner";
            // Compose names only for consumers of the view, never in the simulation tick.
            view.StatusDetail = st.Phase == CounterArmUnitPhase.TriageHoldActive &&
                st.LastTriage == CounterArmTriageDecision.HoldProtectedByUmbrella &&
                !string.IsNullOrEmpty(st.UmbrellaProtectorName)
                ? $"Protected by {st.UmbrellaProtectorName} umbrella" : st.StatusDetail;
            view.ManualOverrideLocked = st.ManualOverrideLocked;

            if (st.Phase == CounterArmUnitPhase.Reacting && st.ReactionCompleteTime > now)
                view.RemainingSeconds = (float)(st.ReactionCompleteTime - now);
            else if (st.Phase == CounterArmUnitPhase.WarmingUp && st.WarmupCompleteTime > now)
                view.RemainingSeconds = (float)(st.WarmupCompleteTime - now);
            else if (st.Phase == CounterArmUnitPhase.Dark || st.Phase == CounterArmUnitPhase.BlinkTransmit)
            {
                double deadline = st.BlinkSwapTime > 0.0 ? st.BlinkSwapTime : st.DarkUntilTime;
                if (deadline > now)
                    view.RemainingSeconds = (float)(deadline - now);
            }

            return true;
        }

        internal static bool ShouldSuppressRaiseAlertRadarEnable(ObjectBase unit)
        {
            if (!EwConfig.EnableMod || !EwConfig.EnableCounterArmDoctrine ||
                IsCounterArmInternalSensorOrder || !IsEligibleUnit(unit))
                return false;

            if (_unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState st))
            {
                if (IsUnitInCounterArmDark(st) || st.Phase == CounterArmUnitPhase.Reacting)
                    return true;
            }

            if (!unit.IsPlayerObject && EwConfig.EnableAiCounterArm)
            {
                CounterArmTriageDecision triage = ComputeCurrentTriage(unit, out _, out _, out _, out _, out _, out _, out _);
                if (triage == CounterArmTriageDecision.GoDark)
                    return true;
            }

            return false;
        }

        internal static void OnManualRadarCommand(ObjectBase unit)
        {
            if (IsCounterArmInternalSensorOrder || unit == null || unit is not LandUnit || unit.IsDestroyed)
                return;

            if (!_unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState st))
                return;

            if (st.ExplicitEmconActive)
                OnEmconChanged(unit, false);

            if (IsUnitInCounterArmDark(st) ||
                st.Phase == CounterArmUnitPhase.Reacting ||
                st.Phase == CounterArmUnitPhase.BlinkTransmit)
            {
                st.ManualOverrideLocked = true;
                st.DisabledRadarsSnapshot.Clear();
                ResetPhase(st, CounterArmUnitPhase.ManualOverride, "Manual radar override");
                EwUnitStateManager.NotifyStateChanged();
            }
        }

        private static void ResetPhase(CounterArmUnitState st, CounterArmUnitPhase phase, string detail)
        {
            st.Phase = phase;
            st.SaturationAbort = false;
            st.WarmupCompleteTime = -1.0;
            st.ReactionCompleteTime = -1.0;
            st.DarkUntilTime = -1.0;
            ClearBlink(st);
            st.StatusDetail = detail;
        }

        private static bool IsUnitInCounterArmDark(CounterArmUnitState st)
        {
            return st != null && (st.Phase == CounterArmUnitPhase.Dark ||
                                  st.Phase == CounterArmUnitPhase.WarmingUp);
        }

        private static bool IsExplicitEmcon(ObjectBase unit)
        {
            // CheckEMCON also marks a site silent when we disable its last radar.
            // Only setEMCON orders can cancel a pending Counter-ARM restoration.
            _unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState st);
            return st?.ExplicitEmconActive == true ||
                   (!IsUnitInCounterArmDark(st) && unit._ai != null && unit._ai._excludeFromAIRadarRoutine);
        }

        internal static void OnEmconChanged(ObjectBase unit, bool emcon)
        {
            if (IsCounterArmInternalSensorOrder || unit == null || unit is not LandUnit || unit.IsDestroyed)
                return;

            if (emcon)
            {
                CounterArmUnitState st = GetOrCreateUnitState(unit);
                st.ExplicitEmconActive = true;
                st.DisabledRadarsSnapshot.Clear();
                st.LastArmSeenTime = -1000.0;
                st.LastArmUid = 0;
                ResetPhase(st, CounterArmUnitPhase.Inactive, "EMCON");
            }
            else
            {
                if (!_unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState st))
                    return;
                st.ExplicitEmconActive = false;
                if (st.StatusDetail == "EMCON")
                    st.StatusDetail = string.Empty;
                if (st.Phase == CounterArmUnitPhase.Inactive && GetLocalMode(unit) != CounterArmMode.Off)
                    st.Phase = CounterArmUnitPhase.Standby;
            }
            EwUnitStateManager.NotifyStateChanged();
        }

        internal static ArmFlightState GetOrCreateArmState(Missile missile)
        {
            if (missile == null || missile.IsDestroyed || missile._ap == null)
                return null;

            int uid = missile.UniqueID;
            if (_armStates.TryGetValue(uid, out ArmFlightState existing))
                return existing;

            ArmGeneration gen = EwTerminalState.GetArmGeneration(missile._ap);
            ArmFlightState state = _armPool.Count > 0 ? _armPool.Pop() : new ArmFlightState();
            state.Reset(uid, gen);
            _armStates[uid] = state;
            return state;
        }

        internal static bool TryGetArmState(int missileUid, out ArmFlightState state)
        {
            return _armStates.TryGetValue(missileUid, out state);
        }

        internal static void OnUnitDestroyed(ObjectBase unit)
        {
            if (unit == null)
                return;

            int uid = unit.UniqueID;
            _unitStates.Remove(uid);
            if (_armStates.TryGetValue(uid, out ArmFlightState arm))
            {
                _armStates.Remove(uid);
                _armPool.Push(arm);
            }
        }

        internal static void ClearAll()
        {
            _unitStates.Clear();
            foreach (KeyValuePair<int, ArmFlightState> kv in _armStates)
            {
                _armPool.Push(kv.Value);
            }
            _armStates.Clear();
            _scratchUnits.Clear();
            _lastTickTime = -1000.0;
            _lastUiCountdownNotifyTime = -1000.0;
        }

        internal static void Tick(double now)
        {
            // Enable/Disable may synchronously invoke Harmony hooks. Neither
            // order path may start another update or mutate a partner snapshot.
            if (IsCounterArmInternalSensorOrder)
                return;

            if (now < _lastTickTime)
            {
                ClearAll();
            }

            if (!EwConfig.EnableMod || !EwConfig.EnableCounterArmDoctrine)
                return;

            if (GameTime.IsPaused())
                return;

            if (now - _lastTickTime < 0.25)
                return;
            _lastTickTime = now;

            List<ObjectBase> all = GetAllObjects();
            if (all == null)
                return;

            bool notify = false;
            _scratchUnits.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                ObjectBase u = all[i];
                if (!IsEligibleUnit(u))
                    continue;

                // Sample both sites before either can change the other's phase.
                _unitStates.TryGetValue(u.UniqueID, out CounterArmUnitState st);
                _scratchUnits.Add((u, st?.Phase ?? CounterArmUnitPhase.Inactive));
                if (GetLocalMode(u) != CounterArmMode.Off && !IsExplicitEmcon(u))
                {
                    st ??= GetOrCreateUnitState(u);
                    string previousProtector = st.UmbrellaProtectorName;
                    st.PreviousTriage = st.LastTriage;
                    st.LastTriage = ComputeCurrentTriage(u, out st.HasArm, out st.NearestArmDistNm,
                        out st.NearestArmUid, out st.NearestArmPosUnity, out st.NearestArmAngleDeg,
                        out st.NearestArmDirUnity, out st.UmbrellaProtectorName);
                    if (u.IsPlayerObject && st.Phase == CounterArmUnitPhase.TriageHoldActive &&
                        (st.PreviousTriage != st.LastTriage || previousProtector != st.UmbrellaProtectorName))
                        notify = true;
                    if (st.HasArm)
                    {
                        st.LastArmSeenTime = now;
                        st.LastArmUid = st.NearestArmUid;
                    }
                }
            }

            for (int i = 0; i < _scratchUnits.Count; i++)
                UpdateUnit(_scratchUnits[i].Unit, now);

            // A partner can advance a site that was already visited in this tick.
            for (int i = 0; !notify && i < _scratchUnits.Count; i++)
            {
                var entry = _scratchUnits[i];
                if (entry.Unit.IsPlayerObject && _unitStates.TryGetValue(entry.Unit.UniqueID, out var st) &&
                    entry.Phase != st.Phase)
                    notify = true;
            }

            ObjectBase focused = EwUnitStateManager.UiFocusedUnit;
            if (now - _lastUiCountdownNotifyTime >= 0.5 && IsEligibleUnit(focused) &&
                _unitStates.TryGetValue(focused.UniqueID, out var focusedState) &&
                (IsUnitInCounterArmDark(focusedState) || focusedState.Phase == CounterArmUnitPhase.Reacting ||
                 focusedState.Phase == CounterArmUnitPhase.BlinkTransmit))
            {
                _lastUiCountdownNotifyTime = now;
                notify = true;
            }
            if (notify)
                EwUnitStateManager.NotifyStateChanged();
        }

        private static CounterArmTriageDecision ComputeCurrentTriage(
            ObjectBase unit, out bool hasArm, out float nearestArmNm,
            out int nearestArmUid, out Vector3 nearestArmPosUnity, out float nearestArmAngleDeg,
            out Vector3 nearestArmDirUnity, out string protectorName)
        {
            ScanObservedThreats(
                unit,
                out hasArm,
                out nearestArmNm,
                out nearestArmUid,
                out nearestArmPosUnity,
                out nearestArmAngleDeg,
                out nearestArmDirUnity,
                out bool hasNonArmStrike,
                out bool hasCloseAttacker);

            InspectSiteWeapons(
                unit,
                out bool hasAawAmmo,
                out bool canInterceptArm,
                out float samMaxRangeNm);

            InspectActiveGuidance(
                unit,
                out bool hasImminentOutgoingSam,
                out bool isGuidingAgainstArm);

            bool weaponsFreeOrTight = unit._weaponStatus != ObjectBase.WeaponStatus.Hold;

            protectorName = null;
            bool covered = hasArm && !isGuidingAgainstArm &&
                FindLandAntiArmUmbrellaProtector(unit, hasArm, nearestArmNm, nearestArmPosUnity,
                    out _, out protectorName);
            return CounterArmMath.EvaluateLandSiteTriage(
                hasArm,
                nearestArmNm,
                hasAawAmmo,
                weaponsFreeOrTight,
                canInterceptArm,
                samMaxRangeNm,
                hasNonArmStrike,
                hasCloseAttacker,
                hasImminentOutgoingSam,
                isGuidingAgainstArm,
                covered);
        }

        private static void UpdateUnit(ObjectBase unit, double now)
        {
            if (!IsEligibleUnit(unit))
                return;

            CounterArmMode? localMode = GetLocalMode(unit);
            if (localMode == CounterArmMode.Off)
            {
                if (_unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState offSt) &&
                    IsUnitInCounterArmDark(offSt))
                {
                    RestoreRadars(unit, offSt);
                    ResetPhase(offSt, CounterArmUnitPhase.Inactive, string.Empty);
                }
                return;
            }

            CounterArmUnitState st = GetOrCreateUnitState(unit);
            if (IsExplicitEmcon(unit))
            {
                st.DisabledRadarsSnapshot.Clear();
                ResetPhase(st, CounterArmUnitPhase.Inactive, "EMCON");
                return;
            }

            CounterArmTriageDecision triage = st.LastTriage;
            bool hasArm = st.HasArm;
            float nearestArmNm = st.NearestArmDistNm;

            if (st.ManualOverrideLocked)
            {
                if (!hasArm && (now - st.LastArmSeenTime) > 10.0)
                {
                    st.ManualOverrideLocked = false;
                    st.Phase = CounterArmUnitPhase.Standby;
                    st.StatusDetail = string.Empty;
                }
                else
                {
                    st.Phase = CounterArmUnitPhase.ManualOverride;
                    return;
                }
            }

            int crewTier = GetCrewSkillTier(unit);
            int seed = unit.UniqueID;

            if (st.Phase == CounterArmUnitPhase.Inactive || st.Phase == CounterArmUnitPhase.ManualOverride)
                ResetPhase(st, CounterArmUnitPhase.Standby, string.Empty);

            bool holdActive = IsHoldDecision(triage);

            if (st.Phase == CounterArmUnitPhase.Standby || st.Phase == CounterArmUnitPhase.TriageHoldActive)
            {
                if (holdActive)
                {
                    EnterHold(st);
                    return;
                }

                if (triage == CounterArmTriageDecision.GoDark && HasAnyActiveNonPdRadar(unit))
                {
                    bool leaker = st.Phase == CounterArmUnitPhase.TriageHoldActive &&
                                  st.PreviousTriage == CounterArmTriageDecision.HoldProtectedByUmbrella;
                    float penalty = CounterArmMath.ComputeJammedReactionPenaltySec(GetWorstRadarJammingLossPct(unit));
                    st.Phase = CounterArmUnitPhase.Reacting;
                    st.ReactionCompleteTime = now + CounterArmMath.ComputeReactionDelaySec(crewTier, seed) + penalty + C2Delay(unit);
                    st.StatusDetail = leaker ? "Umbrella leaker — going dark" :
                        penalty >= 1f ? "ARM inbound (jammed)" : "ARM inbound";
                }
                else if (st.Phase == CounterArmUnitPhase.TriageHoldActive && !hasArm)
                    ResetPhase(st, CounterArmUnitPhase.Standby, string.Empty);
                return;
            }

            if (st.Phase == CounterArmUnitPhase.Reacting)
            {
                if (holdActive)
                {
                    EnterHold(st);
                    return;
                }

                if (!hasArm && now - st.LastArmSeenTime > 3.0)
                {
                    ResetPhase(st, CounterArmUnitPhase.Standby, string.Empty);
                    return;
                }

                if (now >= st.ReactionCompleteTime)
                {
                    string abortDetail = st.SaturationAbort ? st.StatusDetail : null;
                    ObjectBase partner = null;
                    if (!st.SaturationAbort && localMode != CounterArmMode.AutoShutoff)
                    {
                        partner = FindEligibleBlinkingPartner(unit, st);
                        if (partner == null && HasAnySaturatedBlinkingPartner(unit, st))
                            abortDetail = SaturationDetail;
                    }
                    CounterArmUnitState other = partner == null ? null : GetOrCreateUnitState(partner);

                    GoDark(unit, st, crewTier, now);
                    if (abortDetail != null)
                        st.StatusDetail = abortDetail;
                    else if (other != null && !IsUnitInCounterArmDark(other))
                        SetBlinkPair(unit, st, partner, other, now, seed);
                }
                return;
            }

            if (!IsUnitInCounterArmDark(st) && st.Phase != CounterArmUnitPhase.BlinkTransmit)
                return;

            if (st.BlinkSwapTime > 0.0)
            {
                ObjectBase partner = st.BlinkPartner;
                if (!holdActive && localMode != CounterArmMode.AutoShutoff && IsEligibleUnit(partner) &&
                    partner._taskforce == unit._taskforce && !IsExplicitEmcon(partner) &&
                    GetLocalMode(partner) is not (CounterArmMode.AutoShutoff or CounterArmMode.Off) &&
                    HasAnyOperationalNonPdRadar(unit) && HasAnyOperationalNonPdRadar(partner) &&
                    _unitStates.TryGetValue(partner.UniqueID, out CounterArmUnitState other) &&
                    other.BlinkPartner == unit && !IsHoldDecision(other.LastTriage) &&
                    ((IsUnitInCounterArmDark(st) && other.Phase == CounterArmUnitPhase.BlinkTransmit) ||
                     (st.Phase == CounterArmUnitPhase.BlinkTransmit && IsUnitInCounterArmDark(other))))
                {
                    // Only the dark site advances the pair, including a pending warm-up.
                    if (IsUnitInCounterArmDark(st))
                        UpdateBlinkPair(unit, st, partner, other, now);
                    return;
                }

                ClearBlink(st);
            }

            if (st.Phase == CounterArmUnitPhase.BlinkTransmit)
            {
                if (holdActive)
                    EnterHold(st);
                else
                    ResetPhase(st, CounterArmUnitPhase.Standby, string.Empty);
                return;
            }

            if (st.Phase == CounterArmUnitPhase.WarmingUp)
            {
                if (triage == CounterArmTriageDecision.GoDark)
                {
                    // Already disabled. Reusing GoDark would erase the original snapshot.
                    ResetPhase(st, CounterArmUnitPhase.Dark, "Dark");
                    st.DarkUntilTime = now + CounterArmMath.ComputeDarkWindowSec(crewTier, seed);
                }
                else if (now >= st.WarmupCompleteTime)
                {
                    RestoreRadars(unit, st);
                    if (holdActive)
                        EnterHold(st);
                    else
                        ResetPhase(st, CounterArmUnitPhase.Standby, string.Empty);
                }
                return;
            }

            if (hasArm && nearestArmNm < 15.0f && now >= st.DarkUntilTime - 2.0)
                st.DarkUntilTime = now + 6.0;

            if ((holdActive && triage != CounterArmTriageDecision.HoldActiveSamCompletion) ||
                ShouldEndDark(st, now, hasArm, nearestArmNm, st.LastArmSeenTime))
                StartWarmup(unit, st, now, false);
        }

        private static void StartWarmup(ObjectBase unit, CounterArmUnitState st, double now, bool handoff)
        {
            ResolveSiteRadarEra(unit, st, out RadarEccmTier tier, out float jr);
            st.Phase = CounterArmUnitPhase.WarmingUp;
            st.WarmupCompleteTime = now + CounterArmMath.ComputeRadarWarmupDelaySec(
                tier, jr, GetCrewSkillTier(unit), unit.UniqueID) + (handoff ? C2Delay(unit) : 0f);
            st.BlinkHandoffPending = handoff;
            st.StatusDetail = "Re-radiating";
        }

        private static bool ShouldEndDark(CounterArmUnitState st, double now, bool hasArm,
            float nearestArmNm, double lastSeen)
        {
            return (!hasArm && now - lastSeen >= 4.0) ||
                   (now >= st.DarkUntilTime && (!hasArm || nearestArmNm >= 25.0f));
        }

        private static float ComputeArmAngleToPositionDeg(Vector3 armPos, Vector3 dir, Vector3 position)
        {
            Vector3 delta = position - armPos;
            return dir.sqrMagnitude < 1e-4f || delta.sqrMagnitude < 1e-4f
                ? 180f : Vector3.Angle(dir, delta);
        }

        private static bool IsSaturated(ObjectBase a, CounterArmUnitState stA, ObjectBase b, CounterArmUnitState stB)
        {
            if (!stA.HasArm || stB == null || !stB.HasArm || stA.NearestArmUid == stB.NearestArmUid)
                return false;

            float armAAngleToBDeg = ComputeArmAngleToPositionDeg(
                stA.NearestArmPosUnity, stA.NearestArmDirUnity, b.transform.position);
            float armBAngleToADeg = ComputeArmAngleToPositionDeg(
                stB.NearestArmPosUnity, stB.NearestArmDirUnity, a.transform.position);
            return CounterArmMath.IsBlinkPairSaturatedByDualArms(
                stA.HasArm, stA.NearestArmUid, stA.NearestArmAngleDeg, armAAngleToBDeg,
                stB.HasArm, stB.NearestArmUid, stB.NearestArmAngleDeg, armBAngleToADeg);
        }

        private static void ClearBlink(CounterArmUnitState st)
        {
            st.BlinkPartner = null;
            st.BlinkSwapTime = -1.0;
            st.BlinkHandoffPending = false;
        }

        private static void SetBlinkPair(ObjectBase dark, CounterArmUnitState darkState,
            ObjectBase transmitter, CounterArmUnitState txState, double now, int seed)
        {
            float linkDistance = Vector3.Distance(dark.transform.position, transmitter.transform.position);
            bool jammed = !HasHealthyLink(dark, transmitter, linkDistance);
            double swapTime = now + CounterArmMath.ComputeBlinkTransmitSec(seed) +
                CounterArmMath.ComputeDatalinkJammedBlinkPenaltySec(jammed, seed);
            darkState.BlinkPartner = transmitter;
            darkState.BlinkSwapTime = swapTime;
            ResetPhase(txState, CounterArmUnitPhase.BlinkTransmit, "Blinking");
            txState.BlinkPartner = dark;
            txState.BlinkSwapTime = swapTime;
        }

        private static void BeginBlinkAbort(ObjectBase transmitter, CounterArmUnitState txState, double now, string detail)
        {
            ResetPhase(txState, CounterArmUnitPhase.Reacting, detail);
            txState.SaturationAbort = true;
            txState.ReactionCompleteTime = now + CounterArmMath.ComputeDualArmSaturationDelaySec(
                GetCrewSkillTier(transmitter), transmitter.UniqueID) + C2Delay(transmitter);
        }

        private static void UpdateBlinkPair(ObjectBase dark, CounterArmUnitState darkState,
            ObjectBase transmitter, CounterArmUnitState txState, double now)
        {
            if (IsSaturated(dark, darkState, transmitter, txState))
            {
                ClearBlink(darkState);
                darkState.Phase = CounterArmUnitPhase.Dark;
                darkState.WarmupCompleteTime = -1.0;
                darkState.StatusDetail = "Dark";
                BeginBlinkAbort(transmitter, txState, now, SaturationDetail);
                return;
            }

            // Either site can keep the pair active until the transmitter check below.
            bool hasArm = darkState.HasArm || txState.HasArm;
            if (ShouldEndDark(darkState, now, hasArm,
                Math.Min(darkState.NearestArmDistNm, txState.NearestArmDistNm),
                Math.Max(darkState.LastArmSeenTime, txState.LastArmSeenTime)))
            {
                ClearBlink(darkState);
                ResetPhase(txState, CounterArmUnitPhase.Standby, string.Empty);
                if (darkState.Phase != CounterArmUnitPhase.WarmingUp)
                    StartWarmup(dark, darkState, now, false);
                return;
            }

            BlinkTransmitterThreatAction action = CounterArmMath.EvaluateBlinkTransmitterThreat(
                txState.HasArm, txState.NearestArmDistNm, txState.NearestArmUid,
                darkState.LastArmUid, darkState.BlinkHandoffPending);
            if (action == BlinkTransmitterThreatAction.EmergencyAbortToDark)
            {
                // Detach without resetting a solo warm-up already in progress.
                ClearBlink(darkState);
                BeginBlinkAbort(transmitter, txState, now, "ARM inbound on blinker — going dark");
                return;
            }

            if (!darkState.BlinkHandoffPending)
            {
                if (action == BlinkTransmitterThreatAction.EarlyHandoff || (hasArm && now >= darkState.BlinkSwapTime))
                {
                    StartWarmup(dark, darkState, now, handoff: true);
                    txState.BlinkSwapTime = darkState.BlinkSwapTime = darkState.WarmupCompleteTime;
                }
                return;
            }

            if (now < darkState.WarmupCompleteTime)
                return;

            RestoreRadars(dark, darkState);
            GoDark(transmitter, txState, GetCrewSkillTier(transmitter), now);
            SetBlinkPair(transmitter, txState, dark, darkState, now, dark.UniqueID);
            TotalBlinkHandoffs++;
        }

        private static void EnterHold(CounterArmUnitState st)
        {
            bool entering = st.Phase != CounterArmUnitPhase.TriageHoldActive;
            if (!entering && st.PreviousTriage == st.LastTriage)
                return;
            if (entering)
                TotalTriageHolds++;
            if (st.LastTriage == CounterArmTriageDecision.HoldProtectedByUmbrella)
                TotalUmbrellaHolds++;
            ResetPhase(st, CounterArmUnitPhase.TriageHoldActive, FormatTriageHoldText(st.LastTriage));
        }

        private static bool IsHoldDecision(CounterArmTriageDecision d)
        {
            return d == CounterArmTriageDecision.HoldProtectedByUmbrella ||
                   d == CounterArmTriageDecision.HoldActiveSamCompletion ||
                   d == CounterArmTriageDecision.HoldActiveArmIntercept ||
                   d == CounterArmTriageDecision.HoldActiveSelfDefense;
        }

        private static string FormatTriageHoldText(CounterArmTriageDecision d)
        {
            switch (d)
            {
                case CounterArmTriageDecision.HoldProtectedByUmbrella:
                    return "Covered by SAM umbrella — holding radars ON";
                case CounterArmTriageDecision.HoldActiveArmIntercept:
                    return "Defending: intercepting inbound ARM";
                case CounterArmTriageDecision.HoldActiveSelfDefense:
                    return "Defending: holding radars ON vs strike";
                case CounterArmTriageDecision.HoldActiveSamCompletion:
                    return "SAM terminal — holding radars ON";
                default:
                    return "Holding radars ON";
            }
        }

        private static void GoDark(ObjectBase unit, CounterArmUnitState st, int crewTier, double now)
        {
            st.DisabledRadarsSnapshot.Clear();
            IsCounterArmInternalSensorOrder = true;
            try
            {
                DisableRadarList(unit, unit._obp?._searchRadarSystems, st.DisabledRadarsSnapshot);
                DisableRadarList(unit, unit._obp?._targetingRadarSystems, st.DisabledRadarsSnapshot);
            }
            finally
            {
                IsCounterArmInternalSensorOrder = false;
            }

            ResetPhase(st, CounterArmUnitPhase.Dark, "Dark");
            st.DarkUntilTime = now + CounterArmMath.ComputeDarkWindowSec(crewTier, unit.UniqueID);
            TotalCounterArmShutoffs++;
        }

        private static void DisableRadarList(
            ObjectBase unit,
            List<SensorSystemRadar> radars,
            List<SensorSystemRadar> snapshot)
        {
            if (radars == null)
                return;

            for (int i = 0; i < radars.Count; i++)
            {
                SensorSystemRadar r = radars[i];
                if (!IsRadarReady(r))
                    continue;
                if (!EwUnitStateManager.IsSensorEffectivelyOn(r))
                    continue;
                if (EwUnitStateManager.IsPointDefenseRadar(unit, r))
                    continue;

                snapshot.Add(r);
                r.Disable();
            }
        }

        private static void RestoreRadars(ObjectBase unit, CounterArmUnitState st)
        {
            if (st.DisabledRadarsSnapshot.Count == 0 || unit == null || unit.IsDestroyed || IsExplicitEmcon(unit))
            {
                st.DisabledRadarsSnapshot.Clear();
                return;
            }

            IsCounterArmInternalSensorOrder = true;
            try
            {
                for (int i = 0; i < st.DisabledRadarsSnapshot.Count; i++)
                {
                    SensorSystemRadar r = st.DisabledRadarsSnapshot[i];
                    if (IsRadarReady(r))
                        r.Enable(allowMessage: false, turnOffAfterEngage: false);
                }
            }
            finally
            {
                IsCounterArmInternalSensorOrder = false;
                st.DisabledRadarsSnapshot.Clear();
            }
        }

        // The shared sensor helpers read IsOn.Value and DisplayName.Value.
        private static bool IsRadarReady(SensorSystemRadar radar)
        {
            return radar != null && radar._baseObject != null && !radar.IsDestroyed &&
                   radar._radar?._rp != null && radar.Inoperable?.Value == false &&
                   radar.IsOn != null && radar.DisplayName != null;
        }

        private static bool HasAnyActiveNonPdRadar(ObjectBase unit)
        {
            return ListHasNonPdRadar(unit, unit._obp?._searchRadarSystems, true) ||
                   ListHasNonPdRadar(unit, unit._obp?._targetingRadarSystems, true);
        }

        private static bool HasAnyOperationalNonPdRadar(ObjectBase unit)
        {
            return ListHasNonPdRadar(unit, unit._obp?._searchRadarSystems, false) ||
                   ListHasNonPdRadar(unit, unit._obp?._targetingRadarSystems, false);
        }

        private static bool ListHasNonPdRadar(ObjectBase unit, List<SensorSystemRadar> list, bool requireActive)
        {
            if (list == null)
                return false;
            for (int i = 0; i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (IsRadarReady(r) && (!requireActive || EwUnitStateManager.IsSensorEffectivelyOn(r)) &&
                    !EwUnitStateManager.IsPointDefenseRadar(unit, r))
                    return true;
            }
            return false;
        }

        private static void ResolveSiteRadarEra(ObjectBase unit, CounterArmUnitState st,
            out RadarEccmTier bestTier, out float bestJr)
        {
            bestTier = RadarEccmTier.LegacyMechanical;
            bestJr = 0f;
            if (InspectRadarEra(st.DisabledRadarsSnapshot, ref bestTier, ref bestJr))
                return;
            InspectRadarEra(unit._obp?._searchRadarSystems, ref bestTier, ref bestJr);
            InspectRadarEra(unit._obp?._targetingRadarSystems, ref bestTier, ref bestJr);
        }

        private static bool InspectRadarEra(List<SensorSystemRadar> list, ref RadarEccmTier bestTier, ref float bestJr)
        {
            bool found = false;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (!IsRadarReady(r))
                    continue;
                var rp = r._radar._rp;
                var meta = EwUnitStateManager.GetOrCreateRadarMeta(rp, r._type == SensorSystemRadar.RadarType.Targeting);
                float jr = Math.Max(rp._jamResistance, meta.Profile.BaseJamResistance);
                if (meta.Profile.Tier > bestTier || (meta.Profile.Tier == bestTier && jr > bestJr))
                {
                    bestTier = meta.Profile.Tier;
                    bestJr = jr;
                }
                found = true;
            }
            return found;
        }

        private static float GetWorstRadarJammingLossPct(ObjectBase unit)
        {
            return Math.Max(GetRadarLossPct(unit, unit._obp?._searchRadarSystems),
                            GetRadarLossPct(unit, unit._obp?._targetingRadarSystems));
        }

        private static float GetRadarLossPct(ObjectBase unit, List<SensorSystemRadar> list)
        {
            float worst = 0f;
            for (int i = 0; list != null && i < list.Count; i++)
            {
                SensorSystemRadar r = list[i];
                if (!IsRadarReady(r) || !EwUnitStateManager.IsSensorEffectivelyOn(r))
                    continue;
                var profile = EwUnitStateManager.GetOrCreateRadarMeta(r._radar._rp,
                    r._type == SensorSystemRadar.RadarType.Targeting).Profile;
                EwUnitStateManager.EvaluateLiveIncomingJammers(unit, r, in profile,
                    out _, out _, out _, out _, out float lossPct);
                worst = Math.Max(worst, lossPct);
            }
            return worst;
        }

        private static void InspectSiteWeapons(
            ObjectBase unit,
            out bool hasAawAmmo,
            out bool canInterceptArm,
            out float samMaxRangeNm)
        {
            hasAawAmmo = false;
            canInterceptArm = false;
            samMaxRangeNm = 0f;

            if (unit?._allAvailableAmmo == null || unit.AmmunitionNameToAmmunitionDictionary == null)
                return;

            foreach (KeyValuePair<string, int> kv in unit._allAvailableAmmo)
            {
                if (kv.Value <= 0)
                    continue;

                if (!unit.AmmunitionNameToAmmunitionDictionary.TryGetValue(kv.Key, out Ammunition ammo) || ammo?._ap == null)
                    continue;

                AmmunitionParameters ap = ammo._ap;
                if (ap._targetType != Ammunition.Target.AAW && ap._secondaryTargetType != Ammunition.Target.AAW)
                    continue;

                if (ap._type != Ammunition.Type.Missile && ap._type != Ammunition.Type.Projectile)
                    continue;

                hasAawAmmo = true;
                if (ap._type == Ammunition.Type.Missile &&
                    ap._maxAttackVelocity >= CounterArmMath.AntiMissileSamMinVelocityKt &&
                    ap._maxAttackVelocity < 100000f)
                {
                    canInterceptArm = true;
                    float rangeNm = ap._launchRangesInUnity.y / CounterArmMath.UnityPerNmi;
                    if (rangeNm > samMaxRangeNm)
                        samMaxRangeNm = rangeNm;
                }
            }
        }

        private static void ScanObservedThreats(
            ObjectBase unit,
            out bool hasArm,
            out float nearestArmNm,
            out int nearestArmUid,
            out Vector3 nearestArmPosUnity,
            out float nearestArmAngleDeg,
            out Vector3 nearestArmDirUnity,
            out bool hasNonArmStrike,
            out bool hasCloseAttacker)
        {
            hasArm = false;
            nearestArmNm = 999f;
            nearestArmUid = 0;
            nearestArmPosUnity = default;
            nearestArmAngleDeg = 180f;
            nearestArmDirUnity = default;
            hasNonArmStrike = false;
            hasCloseAttacker = false;

            Dictionary<ObjectBase, Vehicle> localVehicles =
                unit._taskforce?.PlottingTable?.LocalVehicles ?? unit.PlottingTable?.LocalVehicles;
            if (localVehicles == null || localVehicles.Count == 0)
                return;

            bool siteEmittingOrDarkFromArm = HasAnyActiveNonPdRadar(unit);
            if (!siteEmittingOrDarkFromArm &&
                _unitStates.TryGetValue(unit.UniqueID, out CounterArmUnitState existingSt) &&
                (IsUnitInCounterArmDark(existingSt) ||
                 existingSt.Phase == CounterArmUnitPhase.Reacting ||
                 existingSt.Phase == CounterArmUnitPhase.BlinkTransmit))
            {
                siteEmittingOrDarkFromArm = true;
            }

            Vector3 unitPos = unit.transform.position;
            foreach (KeyValuePair<ObjectBase, Vehicle> kv in localVehicles)
            {
                ObjectBase obj = kv.Key;
                if (obj == null || obj.IsDestroyed || obj._taskforce == unit._taskforce)
                    continue;

                bool isIdentified = kv.Value?.Identified?.Value == true;

                if (obj is Missile m)
                {
                    Vector3 delta = unitPos - m.transform.position;
                    float distUnity = delta.magnitude;
                    if (distUnity < 0.01f)
                        continue;

                    float distNm = distUnity / CounterArmMath.UnityPerNmi;
                    Vector3 vel = m.UnityVelocityVector;
                    Vector3 dir = vel.sqrMagnitude > 1e-4f ? vel.normalized : m.transform.forward;
                    float angleDeg = Vector3.Angle(dir, delta / distUnity);

                    bool identifiedIsArm = isIdentified && m._ap != null && EwTerminalState.IsAntiRadiationOrDualModeArm(m._ap);
                    float speedKnots = m._velocityInKnots;
                    float altitudeFeet = m.transform.position.y * CounterArmMath.UnityToFeet;
                    bool activeSeekerEmitting = m._seeker != null && m.IsGivingRWRWarning(unit);

                    ObservedMissileThreatKind kind = CounterArmMath.ClassifyObservedMissileThreat(
                        isIdentified,
                        identifiedIsArm,
                        siteEmittingOrDarkFromArm,
                        distNm,
                        angleDeg,
                        speedKnots,
                        altitudeFeet,
                        activeSeekerEmitting);

                    if (kind == ObservedMissileThreatKind.ProbableArm)
                    {
                        hasArm = true;
                        if (distNm < nearestArmNm)
                        {
                            nearestArmNm = distNm;
                            nearestArmUid = m.UniqueID;
                            nearestArmPosUnity = m.transform.position;
                            nearestArmAngleDeg = angleDeg;
                            nearestArmDirUnity = dir;
                        }
                    }
                    else if (kind == ObservedMissileThreatKind.NonArmStrike)
                    {
                        hasNonArmStrike = true;
                    }
                }
                else if (obj is Bomb b)
                {
                    Vector3 delta = unitPos - b.transform.position;
                    float distUnity = delta.magnitude;
                    if (distUnity > 0.01f && distUnity / CounterArmMath.UnityPerNmi <= 15f)
                    {
                        Vector3 vel = b.UnityVelocityVector;
                        Vector3 dir = vel.sqrMagnitude > 1e-4f ? vel.normalized : b.transform.forward;
                        if (Vector3.Angle(dir, delta / distUnity) <= 30f)
                            hasNonArmStrike = true;
                    }
                }
                else if (obj is Aircraft ac)
                {
                    Vector3 delta = unitPos - ac.transform.position;
                    float distUnity = delta.magnitude;
                    if (distUnity > 0.01f &&
                        distUnity / CounterArmMath.UnityPerNmi <= CounterArmMath.CloseAttackerDefenseRangeNm)
                    {
                        Vector3 vel = ac.UnityVelocityVector;
                        Vector3 dir = vel.sqrMagnitude > 1e-4f ? vel.normalized : ac.transform.forward;
                        if (Vector3.Angle(dir, delta / distUnity) <= 35f)
                            hasCloseAttacker = true;
                    }
                }
            }
        }

        private static void InspectActiveGuidance(
            ObjectBase unit,
            out bool hasImminentOutgoingSam,
            out bool isGuidingAgainstArm)
        {
            hasImminentOutgoingSam = false;
            isGuidingAgainstArm = false;

            InspectGuidanceList(unit, unit._obp?._targetingRadarSystems, ref hasImminentOutgoingSam, ref isGuidingAgainstArm);
            InspectGuidanceList(unit, unit._obp?._searchRadarSystems, ref hasImminentOutgoingSam, ref isGuidingAgainstArm);
        }

        private static void InspectGuidanceList(
            ObjectBase unit,
            List<SensorSystemRadar> radars,
            ref bool hasImminentOutgoingSam,
            ref bool isGuidingAgainstArm)
        {
            if (radars == null)
                return;

            Dictionary<ObjectBase, Vehicle> localVehicles =
                unit._taskforce?.PlottingTable?.LocalVehicles ?? unit.PlottingTable?.LocalVehicles;
            Vector3 unitPos = unit.transform.position;

            for (int i = 0; i < radars.Count; i++)
            {
                SensorSystemRadar r = radars[i];
                if (!IsRadarReady(r) || !r._isGuiding || r._targetObject == null || r._targetObject.IsDestroyed)
                    continue;

                hasImminentOutgoingSam = true;
                if (r._targetObject is Missile tm)
                {
                    bool isIdentified = localVehicles != null &&
                                        localVehicles.TryGetValue(tm, out Vehicle v) &&
                                        v?.Identified?.Value == true;
                    Vector3 delta = unitPos - tm.transform.position;
                    float distUnity = delta.magnitude;
                    if (distUnity > 0.01f)
                    {
                        Vector3 vel = tm.UnityVelocityVector;
                        Vector3 dir = vel.sqrMagnitude > 1e-4f ? vel.normalized : tm.transform.forward;
                        float angleDeg = Vector3.Angle(dir, delta / distUnity);
                        ObservedMissileThreatKind kind = CounterArmMath.ClassifyObservedMissileThreat(
                            isIdentified,
                            isIdentified && tm._ap != null && EwTerminalState.IsAntiRadiationOrDualModeArm(tm._ap),
                            siteCurrentlyEmittingOrDarkFromArm: true,
                            distUnity / CounterArmMath.UnityPerNmi,
                            angleDeg,
                            tm._velocityInKnots,
                            tm.transform.position.y * CounterArmMath.UnityToFeet,
                            tm._seeker != null && tm.IsGivingRWRWarning(unit));
                        if (kind == ObservedMissileThreatKind.ProbableArm)
                            isGuidingAgainstArm = true;
                    }
                }
            }
        }

        private static float C2Delay(ObjectBase site) =>
            EwC2AttackManager.TryGetVictimState(site, out var snap) ? C2AttackMath.ComputeCounterArmC2DelaySec(snap.C2Load) : 0f;

        private static bool Disrupted(ObjectBase site) =>
            EwC2AttackManager.TryGetVictimState(site, out var snap) && snap.Level >= C2DisruptionLevel.Heavy;

        private static bool HasHealthyLink(ObjectBase unit, ObjectBase cand, float linkDistUnity)
        {
            return linkDistUnity / CounterArmMath.UnityPerNmi <= CounterArmMath.UmbrellaHardwiredRangeNm ||
                (!Disrupted(unit) && !Disrupted(cand) && !EwDatalinkManager.IsPeerDatalinkJammed(unit, cand, linkDistUnity));
        }

        private static bool HasFreeGuidanceChannel(ObjectBase unit)
        {
            int totalChannels = 0;
            int activeGuiding = 0;
            CountGuidanceChannels(unit._obp?._targetingRadarSystems, requireWeaponChannels: false, ref totalChannels, ref activeGuiding);
            // Phased-array SAMs like SA-10 (Big_Bird/Flap Lid) are typed as Search radars with WeaponChannels > 0.
            CountGuidanceChannels(unit._obp?._searchRadarSystems, requireWeaponChannels: true, ref totalChannels, ref activeGuiding);
            return totalChannels == 0 ? HasAnyActiveNonPdRadar(unit) : activeGuiding < totalChannels;
        }

        private static void CountGuidanceChannels(
            List<SensorSystemRadar> radars,
            bool requireWeaponChannels,
            ref int totalChannels,
            ref int activeGuiding)
        {
            if (radars == null)
                return;
            for (int i = 0; i < radars.Count; i++)
            {
                SensorSystemRadar r = radars[i];
                if (!IsRadarReady(r))
                    continue;
                if (requireWeaponChannels && r._weaponChannels <= 0 && !r._isGuiding)
                    continue;
                totalChannels += Math.Max(1, r._weaponChannels);
                if (r._isGuiding)
                    activeGuiding++;
            }
        }

        private static bool FindLandAntiArmUmbrellaProtector(ObjectBase unit, bool hasArm,
            float nearestArmDistNm, Vector3 nearestArmPosUnity, out bool protectorGuidingArm, out string protectorName)
        {
            protectorGuidingArm = false;
            protectorName = null;
            if (!hasArm || unit is not LandUnit || nearestArmDistNm <= CounterArmMath.UmbrellaLeakerAbortGuidedNm)
                return false;

            var units = unit._taskforce?._taskforceUnits;
            if (units == null)
                return false;

            ObjectBase best = null;
            float bestDistance = float.MaxValue;
            Vector3 origin = unit.transform.position;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase cand = units[i];
                if (cand == unit || !IsEligibleUnit(cand) || cand._taskforce != unit._taskforce ||
                    cand._weaponStatus == ObjectBase.WeaponStatus.Hold || IsExplicitEmcon(cand) ||
                    (_unitStates.TryGetValue(cand.UniqueID, out var state) && IsUnitInCounterArmDark(state)) ||
                    !HasAnyActiveNonPdRadar(cand))
                    continue;

                InspectSiteWeapons(cand, out _, out bool canInterceptArm, out float samMaxRangeNm);
                if (!canInterceptArm)
                    continue;
                Vector3 pos = cand.transform.position;
                float distToArmNm = Vector3.Distance(pos, nearestArmPosUnity) / CounterArmMath.UnityPerNmi;
                if (distToArmNm < CounterArmMath.ArmInterceptMinRangeNm ||
                    distToArmNm > Math.Min(samMaxRangeNm, CounterArmMath.ArmInterceptMaxRangeCapNm))
                    continue;

                InspectActiveGuidance(cand, out _, out bool guidingArm);
                if (!guidingArm && (protectorGuidingArm || !HasFreeGuidanceChannel(cand)))
                    continue;
                float linkDistUnity = Vector3.Distance(origin, pos);
                if (guidingArm == protectorGuidingArm && linkDistUnity >= bestDistance)
                    continue;
                bool linkHealthy = HasHealthyLink(unit, cand, linkDistUnity);
                if (!CounterArmMath.EvaluateUmbrellaCoverage(hasArm, nearestArmDistNm, true, guidingArm, linkHealthy))
                    continue;

                best = cand;
                bestDistance = linkDistUnity;
                protectorGuidingArm = guidingArm;
            }
            if (best == null)
                return false;
            protectorName = best.DisplayNameShort;
            return true;
        }

        private static bool TryGetBlinkingSite(ObjectBase unit, Vector3 unitPos, ObjectBase cand,
            out CounterArmUnitState other, out float distNm)
        {
            other = null;
            distNm = 0f;
            if (cand == unit || !IsEligibleUnit(cand) || cand._taskforce != unit._taskforce ||
                IsExplicitEmcon(cand) || !HasAnyOperationalNonPdRadar(cand))
                return false;

            // Never resolve a candidate's partners. A and B can both be default AI sites.
            CounterArmMode? mode = GetLocalMode(cand);
            if (mode == CounterArmMode.Off || mode == CounterArmMode.AutoShutoff)
                return false;
            if (_unitStates.TryGetValue(cand.UniqueID, out other) &&
                (other.ManualOverrideLocked || other.Phase == CounterArmUnitPhase.TriageHoldActive ||
                 IsHoldDecision(other.LastTriage)))
                return false;

            distNm = Vector3.Distance(unitPos, cand.transform.position) / CounterArmMath.UnityPerNmi;
            return distNm >= CounterArmMath.BlinkingPartnerMinNm && distNm <= CounterArmMath.BlinkingPartnerMaxNm;
        }

        private static ObjectBase FindEligibleBlinkingPartner(ObjectBase unit, CounterArmUnitState unitState = null)
        {
            var units = unit._taskforce?._taskforceUnits;
            if (units == null || !HasAnyOperationalNonPdRadar(unit))
                return null;

            Vector3 unitPos = unit.transform.position;
            ObjectBase partner = null;
            bool bestHasArm = true;
            float bestDistNm = float.MaxValue;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase cand = units[i];
                if (!TryGetBlinkingSite(unit, unitPos, cand, out var other, out float distNm))
                    continue;
                if (other != null && (other.SaturationAbort ||
                    (IsUnitInCounterArmDark(other) && other.BlinkPartner != unit) ||
                    (other.BlinkPartner != null && other.BlinkPartner != unit)))
                    continue;

                bool hasArm = other?.HasArm == true;
                if ((hasArm && !bestHasArm) || (hasArm == bestHasArm && distNm >= bestDistNm))
                    continue;
                if (unitState != null && IsSaturated(unit, unitState, cand, other))
                    continue;

                bestHasArm = hasArm;
                bestDistNm = distNm;
                partner = cand;
            }

            return partner;
        }

        private static bool HasAnySaturatedBlinkingPartner(ObjectBase unit, CounterArmUnitState unitState)
        {
            var units = unit._taskforce?._taskforceUnits;
            if (!unitState.HasArm || units == null || !HasAnyOperationalNonPdRadar(unit))
                return false;

            // A saturated neighbor may already have gone dark or paired earlier this tick.
            Vector3 unitPos = unit.transform.position;
            for (int i = 0; i < units.Count; i++)
            {
                ObjectBase cand = units[i];
                if (TryGetBlinkingSite(unit, unitPos, cand, out var other, out _) &&
                    IsSaturated(unit, unitState, cand, other))
                    return true;
            }

            return false;
        }

        internal static int GetCrewSkillTier(ObjectBase unit)
        {
            if (unit?._crew == null)
                return 1;

            return unit._crew.OverallSkill switch
            {
                ObjectBase.CrewSkill.Green => 0,
                ObjectBase.CrewSkill.Trained => 1,
                ObjectBase.CrewSkill.Seasoned => 2,
                ObjectBase.CrewSkill.Veterans => 3,
                ObjectBase.CrewSkill.Ultra => 4,
                _ => 1
            };
        }

        private static CounterArmUnitState GetOrCreateUnitState(ObjectBase unit)
        {
            int uid = unit.UniqueID;
            if (!_unitStates.TryGetValue(uid, out CounterArmUnitState st))
            {
                st = new CounterArmUnitState { UnitId = uid };
                _unitStates[uid] = st;
            }
            return st;
        }
    }
}
