using System;

namespace DynamicEwMod.State
{
    // One clock per receiver/emitter pair. A missed scan breaks continuity.
    internal struct InterceptProgress
    {
        private float _seconds;
        internal ulong Scan { get; private set; }
        internal double LastHeard { get; private set; }
        internal float Fraction { get; private set; }

        internal bool Expired(double now, int retention) =>
            now < LastHeard || now - LastHeard >= retention;

        internal bool Observe(ulong scan, double now, float elapsed, float required)
        {
            if (Scan == scan)
                return false;
            if (Scan != 0 && Scan + 1 == scan && Fraction < 1f && now > LastHeard)
            {
                _seconds += Math.Max(0f, elapsed);
                if (_seconds > 0f)
                    Fraction = Math.Min(1f, _seconds / Math.Max(float.Epsilon, required));
            }
            Scan = scan;
            LastHeard = now;
            return true;
        }
    }
}
