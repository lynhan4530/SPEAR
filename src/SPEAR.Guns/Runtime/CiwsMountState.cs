using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;

namespace SPEAR.Guns
{
    internal sealed class CiwsMountState
    {
        private static ConditionalWeakTable<WeaponSystemCIWS, CiwsMountState> _mounts = new();
        private readonly float _speed;
        private readonly WeaponMagazineSystem? _feed;
        private readonly int _rpm;
        private readonly CiwsReport _report = new();
        internal readonly DischargeLedger Ledger = new();
        internal readonly string Ammo;
        internal readonly bool Onboard;
        private bool _authorized, _endCycle, _cool;
        private double _seconds, _grant;
        internal CiwsFlight Flight { get; private set; } = new();
        // Six previous engagements plus the current mount stream. Allocate at qualification.
        private readonly CiwsFlight[] _tails = { new(), new(), new(), new(), new(), new() };
        private CiwsFlight? _resolving;
        private int _pending;
        private long? _completed;
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, float> Observed =
            Field<float>("_roundsObservedAtTarget");

        private static AccessTools.FieldRef<WeaponSystemCIWS, T> Field<T>(string name) =>
            AccessTools.FieldRefAccess<WeaponSystemCIWS, T>(name);
        private static T Bind<T>(string method) where T : Delegate =>
            (T)AccessTools.Method(typeof(WeaponSystemCIWS), method).CreateDelegate(typeof(T));

        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, float> Cycle = Field<float>("_cycleRoundsFired");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, bool> Volley = Field<bool>("_volleyActive");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> Until = Field<double>("_volleyCooldownUntil");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> Burst = Field<ObjectBase>("_burstTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> Engaged = Field<ObjectBase>("_engagementTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> Flying = Field<ObjectBase>("_roundsInFlightTarget");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> Clock = Field<double>("_roundsOnTargetTime");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> TrackStart = Field<double>("_trackStartTime");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, ObjectBase> Tracked = Field<ObjectBase>("_trackedTarget");
        private static readonly AccessTools.FieldRef<CIWS, List<CIWS.Tracer>> Tracers =
            AccessTools.FieldRefAccess<CIWS, List<CIWS.Tracer>>("_tracerPositions");
        private static readonly Func<WeaponSystemCIWS, ObjectBase, float> Range =
            Bind<Func<WeaponSystemCIWS, ObjectBase, float>>("EngagementRangeSqUnity");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, bool> Overkill = Field<bool>("_overkillActive");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, double> PauseTime = Field<double>("_firePauseSimTime");
        private static readonly AccessTools.FieldRef<WeaponSystemCIWS, float> Draw = Field<float>("_streamHeldDraw");
        private static readonly Func<WeaponSystemCIWS, ObjectBase, float, bool> InBand =
            Bind<Func<WeaponSystemCIWS, ObjectBase, float, bool>>("InVolleyBand");
        private static readonly Action<WeaponSystemCIWS> Cool = Bind<Action<WeaponSystemCIWS>>("StartVolleyCooldown");
        private static readonly Action<WeaponSystemCIWS, bool> Resolve = Bind<Action<WeaponSystemCIWS, bool>>("ResolveFireTick");

        internal static void VerifyBindings()
        {
            MountInit.VerifyBinding();
            _ = Resolve;
            CiwsReport.VerifyBinding();
        }

        private CiwsMountState(WeaponSystemCIWS gun)
        {
            Ammo = gun._ammoForEngage._ap._ammunitionFileName;
            _speed = gun._ammoForEngage._ap._muzzleVelocityInUnity;
            _feed = gun._vwp._associatedMagazine;
            _rpm = gun._fireRatePerMinute;
            Onboard = gun._vwp._associatedMagazine == null;
        }

        internal static void Clear() => _mounts = new();

        internal static CiwsMountState? Find(WeaponSystemCIWS gun)
        {
            if (!_mounts.TryGetValue(gun, out var state)) return null;
            // Explicit orders can assign another mount's Ammunition object for the same stock round.
            var ap = gun._ammoForEngage?._ap;
            if (ap == null) return state; // temporary invalid load is unavailable, not a new stock fit
            if (ap._ammunitionFileName == state.Ammo && ap._muzzleVelocityInUnity == state._speed &&
                gun._fireRatePerMinute == state._rpm && gun._vwp._associatedMagazine == state._feed &&
                (state._feed == null || state._feed._ammunitionList.Count == 1)) return state;
            _mounts.Remove(gun);
            return null;
        }

        internal static void Initialize(WeaponSystemCIWS gun, float currentSpeed)
        {
            try
            {
                if (!StockMount.Supported(gun))
                {
                    _mounts.Remove(gun);
                    return;
                }
                var state = Find(gun);
                if (state == null)
                {
                    state = new CiwsMountState(gun);
                    _mounts.Add(gun, state);
                }
                float speed = gun._ammoForEngage._ap._muzzleVelocityInUnity;
                if (CiwsFit.CorrectSpeed(state.Onboard, currentSpeed, speed)) gun._ciws.setMuzzleVelocity(speed);
            }
            catch (Exception ex)
            {
                _mounts.Remove(gun);
                GunsPlugin.Log?.LogWarning($"[Guns] Skipped {gun._sectionName}: {ex.Message}");
            }
        }

        private bool Available(WeaponSystemCIWS gun) => gun._ammoForEngage?._ap != null &&
            CiwsFit.Available(gun._isOffline,
            gun.Inoperable.Value || gun.IsDestroyed,
            gun._baseObject is Submarine sub && sub._divingInProgress, gun._isEmpty, gun._isReloading,
            gun.getLoadedAmmoCount(Ammo));

        private static void Stop(WeaponSystemCIWS gun)
        {
            if (gun._isFiring) gun.StopFire();
        }

        private static void FinishInterruptedVolley(WeaponSystemCIWS gun)
        {
            if (CiwsFit.CoolingDue(Volley(gun), gun._isFiring, GameTime.simulationTime - PauseTime(gun)))
                Cool(gun);
        }

        internal static bool CanStart(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            if (state == null) return true;
            if (GameTime.IsPaused() || !state.Available(gun) || !state._authorized) return false;
            FinishInterruptedVolley(gun);
            var target = gun._currentClosestTarget;
            return target != null && (!(target is WeaponBase || target.IsAirUnit) ||
                GameTime.missionElapsedTime >= Until(gun));
        }

        // Called after the base system update, before any attachment or target side effects.
        internal static bool Begin(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            if (state == null) return true;
            double seconds = GameTime.fixedDeltaTime;
            if (!state.Ledger.Begin(GameTime.simulationTick, GameTime.IsPaused(), seconds)) return false;
            state._seconds = seconds;
            state._grant = 0;
            state._authorized = state._endCycle = state._cool = false;
            if (gun._ammoForEngage?._ap == null)
            {
                Stop(gun);
                return false; // native range, tracer and depletion paths all dereference the round
            }
            if (gun._isFiring && (!state.Available(gun) || (!Overkill(gun) && !ReferenceEquals(gun._currentClosestTarget, Burst(gun))))) Stop(gun);
            FinishInterruptedVolley(gun);
            return true;
        }

        internal static bool CanEngage(WeaponSystemCIWS gun) => Find(gun)?.Available(gun) ?? true;

        // ProcessEngageTask owns cancellation and director release on complete depletion.
        // Its dry branch returns before it can assign a new target.
        internal static bool CanProcess(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            return state == null || state.Available(gun) ||
                (gun._executingEngageTask && !gun._isReloading && gun._ammoForEngage?._ap != null &&
                 gun.getLoadedAmmoCount(state.Ammo) == 0 && gun.getMagazineAmmoCount(state.Ammo) == 0);
        }

        // A ranging restart must not zero a live volley before the native 0.5 s stop test.
        internal static bool CanResetRanging(WeaponSystemCIWS gun) => Find(gun) == null || !Volley(gun);

        // Only this native branch has passed acquisition, arc, reaction, alignment AND range.
        internal static bool Aligned(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            if (state != null) state._authorized = true;
            return gun._isFiring;
        }

        // Commit before ResolveFireTick can end the engagement. Never resize its arrival interval.
        internal static bool Admit(WeaponSystemCIWS gun, out bool owned)
        {
            var state = Find(gun);
            owned = state != null;
            if (state == null) return gun._isFiring;
            bool authorized = state._authorized;
            state._authorized = false;
            if (!gun._isFiring) return false;
            ObjectBase target = Burst(gun);
            // Native post-kill fire continues the existing cycle after StopEngage clears its target.
            bool continuing = Overkill(gun);
            if (!state.Available(gun) || GameTime.IsPaused() ||
                (!continuing && (!authorized || target is null || !ReferenceEquals(target, gun._currentClosestTarget))))
            {
                Stop(gun);
                return false;
            }
            bool disciplined = (gun._volleyMaxRounds > 0 || gun._rangingBurstRounds > 0) &&
                (continuing || target is WeaponBase || target.IsAirUnit);
            bool volley = disciplined && (gun._rangingBurstRounds <= 0 ||
                (continuing ? Volley(gun) : InBand(gun, target, Range(gun, target))));
            int limit = !disciplined ? 0 : volley ? gun._volleyMaxRounds : gun._rangingBurstRounds;
            var shot = state.Ledger.Charge(state._rpm, state._seconds, gun.getLoadedAmmoCount(state.Ammo),
                Cycle(gun), limit);
            if (disciplined)
            {
                Cycle(gun) = (float)shot.Cycle;
                if (volley) Volley(gun) = true;
                state._endCycle = shot.AtLimit;
                state._cool = shot.AtLimit && volley;
            }
            if (shot.Debit > 0)
            {
                gun.decreaseLoadedAmmoCount(state.Ammo, shot.Debit);
                state._report.Record(gun, state.Ammo, shot.Debit);
            }
            state._grant = shot.Grant;
            if (shot.Grant > 0) return true;
            Finish(gun);
            Stop(gun);
            return false;
        }

        internal static void Finish(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            if (state == null || !state._endCycle) return;
            state._endCycle = false;
            Stop(gun);
            if (state._cool && Volley(gun)) Cool(gun);
        }

        private static bool OwnsEngagement(WeaponSystemCIWS gun, ObjectBase target) =>
            CiwsFit.CanArrive(target, gun._currentClosestTarget, Engaged(gun)) &&
            (!gun._executingEngageTask || gun._targetObject is null || ReferenceEquals(gun._targetObject, target));

        internal static bool AllowArrival(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            if (state == null) return true;
            var target = Burst(gun);
            // A remains in the native flight slot during B's reaction time. Never swap targets.
            return OwnsEngagement(gun, target) || (Engaged(gun) is null &&
                ReferenceEquals(Flying(gun), target) && state.Flight.Pending(target));
        }

        // After B dies both target fields can be empty. A late kill on A must not stop B's
        // ongoing post-kill cycle and start a new one with a fresh deadline.
        internal static bool CanEndEngagement(WeaponSystemCIWS gun, ObjectBase intercepted) =>
            Find(gun) == null || (!Overkill(gun) && OwnsEngagement(gun, intercepted));

        internal static float TrackAge(float age, WeaponSystemCIWS gun, ObjectBase target)
        {
            if (ReferenceEquals(Tracked(gun), target) || !ReferenceEquals(Burst(gun), target) ||
                !ReferenceEquals(Flying(gun), target)) return age;
            var state = Find(gun);
            return state != null && state.Flight.Pending(target)
                ? (float)Math.Max(0, GameTime.missionElapsedTime - state.Flight.TrackStart) : age;
        }

        // Called only after native validity, tracking and flight-clock initialization.
        internal static void TrackFire(WeaponSystemCIWS gun, bool tail, float travel)
        {
            if (tail) return;
            var state = Find(gun);
            if (state == null) return;
            var target = Flying(gun);
            double clock = Clock(gun);
            state.PreserveFlight(target, clock);
            bool overflow = state.Flight.Overflow;
            state.Flight.Track(target, GameTime.simulationTick, GameTime.simulationTime,
                travel, state._grant, clock);
            DirectorCoordinator.CopyBurstFcToFlight(gun, target, state.Flight);
            state.Flight.HeldDraw = Draw(gun);
            if (ReferenceEquals(Tracked(gun), target)) state.Flight.TrackStart = TrackStart(gun);
            if (!overflow && state.Flight.Overflow)
                GunsPlugin.Log?.LogWarning("[Guns] Arrival interval capacity exceeded. Leaving stream native.");
        }

        internal static bool PendingFire(WeaponSystemCIWS gun) =>
            Find(gun) is { } state && !state.Flight.Overflow && state.Flight.Pending(Burst(gun));

        // Replace only the arriving amount, after fresh logging and before any observation or random draw.
        internal static float ArrivalAmount(WeaponSystemCIWS gun, float native)
        {
            var state = Find(gun);
            if (state == null || state.Flight.Overflow) return native;
            return (float)state.Flight.Take(Flying(gun), GameTime.simulationTick,
                GameTime.simulationTime, state._rpm * state._seconds / 60);
        }

        internal void ClearFlights()
        {
            Flight.Clear();
            foreach (var tail in _tails) tail.Clear();
            _pending = 0;
            _completed = null;
            _resolving = null;
        }

        // Move only the ledger. Never substitute a target, clock or observation on the mount.
        // Preserve across both target switches and same-target native clock resets (>0.5 s gap).
        internal void PreserveFlight(ObjectBase? next, double? nextClock = null)
        {
            if (!Flight.Active) return;
            if (ReferenceEquals(next, Flight.Target) && (!nextClock.HasValue || nextClock.Value == Flight.Clock)) return;
            if (_pending == _tails.Length)
            {
                GunsPlugin.Log?.LogWarning("[Guns] Overlap capacity reached. Native replacement for newest stream.");
                Flight.Clear();
                return;
            }
            var available = _tails[_pending];
            _tails[_pending++] = Flight;
            Flight = available;
        }

        internal static CiwsFlight? Detached(WeaponSystemCIWS gun) => Find(gun)?._resolving;

        internal static float PriorAmount(WeaponSystemCIWS gun, CiwsFlight prior, float closingFactor)
        {
            var state = Find(gun);
            if (state == null || prior != state._resolving || prior.Target == null) return 0;
            var amount = (float)prior.Take(prior.Target, GameTime.simulationTick,
                GameTime.simulationTime, state._rpm * state._seconds / 60);
            prior.Observed += amount / Math.Max(closingFactor, 0.05f);
            return amount;
        }

        internal static float PriorAge(CiwsFlight prior) =>
            (float)Math.Max(0, GameTime.missionElapsedTime - prior.TrackStart);

        internal static void Settle(WeaponSystemCIWS gun)
        {
            var state = Find(gun);
            if (state == null || GameTime.IsPaused() || state._completed == GameTime.simulationTick ||
                gun._ammoForEngage?._ap == null || !(state._seconds > 0)) return;
            state._completed = GameTime.simulationTick;
            double now = GameTime.simulationTime;
            if (state.Flight.Active)
            {
                if (ReferenceEquals(Flying(gun), state.Flight.Target)) state.Flight.Observed = Observed(gun);
                var burst = Burst(gun);
                if (burst is not null)
                {
                    state.PreserveFlight(burst);
                }
                else
                {
                    var target = (ObjectBase)state.Flight.Target!;
                    if (now - state.Flight.LastTracked >= 20 ||
                        target is null || target.IsDestroyed || target._externalDestructionNotified)
                    {
                        state.Flight.Clear();
                    }
                    else if (state.Flight.Due(now) && !state.Flight.Arrived(GameTime.simulationTick))
                    {
                        state._resolving = state.Flight;
                        try { Resolve(gun, true); }
                        finally { state._resolving = null; }
                        if (ReferenceEquals(Flying(gun), target)) Observed(gun) = state.Flight.Observed;
                        if (!state.Flight.Active || target is null || target.IsDestroyed || target._externalDestructionNotified)
                            state.Flight.Clear();
                    }
                }
            }
            for (int i = state._pending - 1; i >= 0; --i)
            {
                var prior = state._tails[i];
                var target = (ObjectBase)prior.Target!;
                if (prior.Active && now - prior.LastTracked < 20 &&
                    target != null && !target.IsDestroyed && !target._externalDestructionNotified)
                {
                    if (!prior.Due(now)) continue;
                    state._resolving = prior;
                    try { Resolve(gun, true); }
                    finally { state._resolving = null; }
                    if (prior.Active && target != null && !target.IsDestroyed && !target._externalDestructionNotified) continue;
                }
                prior.Clear();
                state._tails[i] = state._tails[--state._pending];
                state._tails[state._pending] = prior;
            }
        }

        // Native damage cleanup returns before attachment.update and arrivals. Advance existing fire once.
        internal static void AfterDamage(WeaponSystemCIWS gun)
        {
            if (Find(gun) == null) return;
            if (Tracers(gun._ciws).Count != 0) gun._ciws.update();
            if (Burst(gun) != null && Flying(gun) == Burst(gun) && AllowArrival(gun) &&
                GameTime.missionElapsedTime - gun._firePauseStartTime < 20)
                Resolve(gun, true);
        }
    }
}
