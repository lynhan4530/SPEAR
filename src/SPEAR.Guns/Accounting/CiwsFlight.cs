using System;

namespace SPEAR.Guns
{
    // Bounds the one native tracked stream. No sampling or ammunition changes here.
    internal sealed class CiwsFlight
    {
        private struct Interval { internal double Due, Remaining; }
        // Native tail window is 20 s. At 60 Hz even alternating fire/stop fits in 601 slots.
        private readonly Interval[] _bursts = new Interval[640];
        private int _head, _count;
        private long? _lastFire, _lastArrival;
        private object? _target;
        private double _clock;
        internal object? Target => _target;
        internal double Clock => _clock;
        internal double TrackStart, LastTracked;
        internal float Observed, HeldDraw;
        internal bool HasLaunchFc;
        internal int LaunchFcMode;
        internal float LaunchFcGain, LaunchFcSpotFactor;
        internal bool Active => _count != 0 && !Overflow;
        internal bool Due(double now) => Active && now >= _bursts[_head].Due;
        internal bool Arrived(long tick) => _lastArrival == tick;
        internal bool Overflow { get; private set; }

        internal bool Pending(object target) => _count != 0 && ReferenceEquals(target, _target);

        internal void Clear()
        {
            _target = null;
            _clock = 0;
            TrackStart = LastTracked = 0;
            Observed = HeldDraw = 0;
            HasLaunchFc = false;
            LaunchFcMode = 0;
            LaunchFcGain = LaunchFcSpotFactor = 0;
            _lastFire = _lastArrival = null;
            _head = _count = 0;
            Overflow = false;
        }

        internal void Track(object target, long tick, double now, double travel, double grant, double clock)
        {
            // A native clock reset (including loss of tracking) starts a new stream.
            if (!ReferenceEquals(target, _target) || clock != _clock)
            {
                Clear();
                _target = target;
                _clock = clock;
            }
            if (_lastFire == tick || !(grant > 0) || !(travel > 0) || Overflow) return;
            if (_count != 0 && _lastFire == tick - 1)
                _bursts[(_head + _count - 1) % _bursts.Length].Remaining += grant;
            else
            {
                if (_count == _bursts.Length)
                {
                    Overflow = true;
                    return;
                }
                _bursts[(_head + _count++) % _bursts.Length] =
                    new Interval { Due = Math.Max(clock, now + travel), Remaining = grant };
            }
            LastTracked = now;
            _lastFire = tick;
        }

        internal double Take(object target, long tick, double now, double step)
        {
            if (!Pending(target) || _lastArrival == tick || !(step > 0)) return 0;
            ref var first = ref _bursts[_head];
            if (now < first.Due) return 0;
            _lastArrival = tick;
            double amount = Math.Min(step, first.Remaining);
            first.Remaining -= amount;
            if (first.Remaining < 1e-10)
            {
                _head = (_head + 1) % _bursts.Length;
                _count--;
            }
            return amount;
        }
    }
}
