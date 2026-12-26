namespace SPEAR.Guns
{
    /// <summary>
    /// Fixed-capacity ring buffer paired 1:1 with WeaponSystemGun._pendingSplashes.
    /// Ensures delayed spotting credit matches the originating target, engagement generation,
    /// and director. Zero steady-state allocations.
    /// </summary>
    internal sealed class GunSplashLedger
    {
        private struct Entry
        {
            internal object? Target;
            internal int Generation;
            internal object? SupportingDirector;
            internal bool RoundTracking;
        }

        private readonly Entry[] _entries;
        private int _head;
        private int _count;
        private int _generation = 1;

        internal int Generation => _generation;
        internal int Count => _count;

        internal GunSplashLedger(int capacity = 64)
        {
            _entries = new Entry[capacity > 0 ? capacity : 64];
        }

        internal void BumpGeneration()
        {
            _generation++;
            if (_generation <= 0)
                _generation = 1;
        }

        internal void Enqueue(object? target, object? supportingDirector, bool roundTracking)
        {
            int idx;
            if (_count == _entries.Length)
            {
                // Drop oldest slot if ring fills (keeps parity with runaway pending list).
                idx = _head;
                _head = (_head + 1) % _entries.Length;
            }
            else
            {
                idx = (_head + _count) % _entries.Length;
                _count++;
            }

            _entries[idx] = new Entry
            {
                Target = target,
                Generation = _generation,
                SupportingDirector = supportingDirector,
                RoundTracking = roundTracking
            };
        }

        internal bool TryDequeueValid(object? currentTarget, out object? supportingDirector, out bool roundTracking)
        {
            supportingDirector = null;
            roundTracking = false;
            if (_count == 0)
                return false;

            Entry entry = _entries[_head];
            _entries[_head] = default;
            _head = (_head + 1) % _entries.Length;
            _count--;

            if (currentTarget == null || entry.Target == null)
                return false;
            if (!ReferenceEquals(entry.Target, currentTarget) || entry.Generation != _generation)
                return false;

            supportingDirector = entry.SupportingDirector;
            roundTracking = entry.RoundTracking;
            return true;
        }

        internal void Clear()
        {
            for (int i = 0; i < _entries.Length; i++)
                _entries[i] = default;
            _head = 0;
            _count = 0;
            BumpGeneration();
        }
    }
}
