using System;
using System.Globalization;

namespace SPEAR.Guns
{
    internal readonly struct CiwsDischarge
    {
        // In round equivalents. Well below the actual error from three 0.0333333 s steps.
        private const double Noise = 1e-10;
        internal readonly double Grant, Carry, Cycle;
        internal readonly int Debit;
        internal readonly bool AtLimit;

        private CiwsDischarge(double grant, double carry, int debit, double cycle, bool atLimit)
        {
            Grant = grant;
            Carry = carry;
            Debit = debit;
            Cycle = cycle;
            AtLimit = atLimit;
        }

        internal static CiwsDischarge Calculate(int rpm, double seconds, int loaded, double carry,
            double cycle = 0, int limit = 0)
        {
            if (!(carry >= 0 && carry < 1)) carry = 0;
            if (rpm <= 0 || !(seconds > 0) || double.IsInfinity(seconds) || loaded <= 0 ||
                !(cycle >= 0) || double.IsInfinity(cycle))
                return new CiwsDischarge(0, carry, 0, cycle, false);

            if (limit > 0 && cycle >= limit)
                return new CiwsDischarge(0, carry, 0, cycle, true);

            double grant = Math.Min(rpm * seconds / 60, loaded - carry);
            if (limit > 0) grant = Math.Min(grant, Math.Max(0, limit - cycle));
            double total = carry + grant;
            double whole = Math.Round(total);
            if (Math.Abs(total - whole) <= Noise) total = whole;
            int debit = (int)total;
            double progress = limit > 0 ? cycle + grant : cycle;
            bool atLimit = limit > 0 && progress >= limit - Noise;
            if (atLimit) progress = Math.Max(limit, progress);
            return new CiwsDischarge(grant, total - debit, debit, progress, atLimit);
        }
    }

    // One instance per mount/load. Neither target changes nor magazine transfers reset the fraction.
    internal sealed class DischargeLedger
    {
        private long? _tick;
        internal double Carry { get; private set; }
        private double _cycle;

        internal bool Begin(long tick, bool paused, double seconds)
        {
            if (paused || !(seconds > 0) || double.IsInfinity(seconds) || _tick == tick) return false;
            _tick = tick;
            return true;
        }

        internal CiwsDischarge Charge(int rpm, double seconds, int loaded, float nativeCycle, int limit)
        {
            // Mirror the native float for UI and cooling, retaining double precision between resets.
            if ((float)_cycle != nativeCycle) _cycle = nativeCycle;
            var shot = CiwsDischarge.Calculate(rpm, seconds, loaded, Carry, _cycle, limit);
            _cycle = shot.Cycle;
            Carry = shot.Carry;
            return shot;
        }

        internal void Refill() => Carry = 0;

        internal string Save(string ammo) => ammo + "|" + Carry.ToString("R", CultureInfo.InvariantCulture);

        internal void Reset(string ammo, string? saved = null)
        {
            _tick = null;
            _cycle = Carry = 0;
            if (saved != null && saved.StartsWith(ammo + "|", StringComparison.Ordinal) &&
                double.TryParse(saved.Substring(ammo.Length + 1), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double carry) && carry >= 0 && carry < 1)
                Carry = carry;
        }
    }
}
