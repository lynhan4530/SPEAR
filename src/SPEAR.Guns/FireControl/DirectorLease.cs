using System;
using System.Collections.Generic;

namespace SPEAR.Guns
{
    /// <summary>
    /// Deterministic canonical key for ordering consumers on a shared fire-control director.
    /// Numeric suffix of WeaponSystem&lt;N&gt; sorts numerically (4 &lt; 5 &lt; 10), then ordinal name.
    /// </summary>
    internal readonly struct DirectorConsumerKey : IComparable<DirectorConsumerKey>
    {
        internal readonly int SectionOrder;
        internal readonly string SectionName;

        internal DirectorConsumerKey(string? sectionName)
        {
            SectionName = sectionName ?? string.Empty;
            SectionOrder = ParseSectionOrder(SectionName);
        }

        internal static int ParseSectionOrder(string? sectionName)
        {
            if (string.IsNullOrEmpty(sectionName))
                return int.MaxValue;
            int end = sectionName!.Length - 1;
            int start = end;
            while (start >= 0 && sectionName[start] >= '0' && sectionName[start] <= '9')
                start--;
            start++;
            if (start > end)
                return int.MaxValue;
            int value = 0;
            for (int i = start; i <= end; i++)
            {
                int digit = sectionName[i] - '0';
                if (value > (int.MaxValue - digit) / 10)
                    return int.MaxValue;
                value = value * 10 + digit;
            }
            return value;
        }

        public int CompareTo(DirectorConsumerKey other)
        {
            int cmp = SectionOrder.CompareTo(other.SectionOrder);
            if (cmp != 0)
                return cmp;
            return string.Compare(SectionName, other.SectionName, StringComparison.Ordinal);
        }
    }

    internal struct LeaseSlot
    {
        internal object Consumer;
        internal DirectorConsumerKey Key;
        internal object Target;
        internal int Generation;
        internal bool InsertedNativeTarget;
        internal bool IsConventionalGun;
    }

    internal struct PendingIntent
    {
        internal object Consumer;
        internal DirectorConsumerKey Key;
        internal object Target;
        internal bool IsConventionalGun;
    }

    internal struct ReleaseOutcome
    {
        internal bool WasLeased;
        internal bool RemoveNativeTarget;
        internal object? NativeTargetToRemove;
        internal bool SafeToClearGuiding;
        internal bool HasSurvivingUsers;
        internal object? SurvivingTarget;
        internal bool ResetSolutionOnSwitch;
    }

    /// <summary>
    /// Tracks gun and CIWS leases on one physical fire-control director without touching
    /// native missile/target lists for CIWS-only consumers. Zero steady-state allocations.
    /// </summary>
    internal sealed class DirectorLease
    {
        internal bool IsSingleTargetManaged;

        private LeaseSlot[] _leases = new LeaseSlot[8];
        private int _leaseCount;
        private PendingIntent[] _pending = new PendingIntent[8];
        private int _pendingCount;
        private int _nextGeneration = 1;
        private long _lastWriterTick = -1;
        private object? _tickWriter;

        internal int ActiveCount => _leaseCount;

        internal object? ActiveTarget => _leaseCount > 0 ? _leases[0].Target : null;

        internal object? AuthorizedWriter
        {
            get
            {
                if (_leaseCount == 0)
                    return null;
                int best = 0;
                for (int i = 1; i < _leaseCount; i++)
                {
                    if (_leases[i].Key.CompareTo(_leases[best].Key) < 0)
                        best = i;
                }
                return _leases[best].Consumer;
            }
        }

        internal bool HasPendingIntents => _pendingCount > 0;

        internal bool IsLeasedBy(object consumer) => FindLeaseIndex(consumer) >= 0;

        internal int GetLeaseGeneration(object consumer)
        {
            int idx = FindLeaseIndex(consumer);
            return idx >= 0 ? _leases[idx].Generation : 0;
        }

        internal bool TryGetLeaseTarget(object consumer, out object? target)
        {
            int idx = FindLeaseIndex(consumer);
            if (idx >= 0)
            {
                target = _leases[idx].Target;
                return true;
            }
            target = null;
            return false;
        }

        internal void GetLeaseSnapshot(int index, out object consumer, out object target, out bool isConventionalGun)
        {
            consumer = _leases[index].Consumer;
            target = _leases[index].Target;
            isConventionalGun = _leases[index].IsConventionalGun;
        }

        internal void MarkInsertedNativeTarget(object consumer, bool inserted)
        {
            int idx = FindLeaseIndex(consumer);
            if (idx >= 0 && inserted)
                _leases[idx].InsertedNativeTarget = true;
        }

        internal bool HasActiveGrant(object consumer, object? target, bool sensorUsable)
        {
            if (!sensorUsable || target == null)
                return false;
            int idx = FindLeaseIndex(consumer);
            if (idx < 0)
                return false;
            return ReferenceEquals(_leases[idx].Target, target);
        }

        internal bool CanAssistReadOnly(
            object consumer,
            object? target,
            bool sensorUsable,
            bool hasLiveWeapons,
            object? preLaunchTarget,
            int nativeTargetCount,
            Func<int, object?>? nativeTargetAt)
        {
            if (!sensorUsable || target == null)
                return false;
            if (!IsSingleTargetManaged)
                return true;

            int idx = FindLeaseIndex(consumer);
            if (idx >= 0)
                return ReferenceEquals(_leases[idx].Target, target);

            if (hasLiveWeapons)
            {
                // Live guided weapon occupies the single-target director unless tracking this exact target.
                if (nativeTargetCount > 0 && nativeTargetAt != null)
                {
                    for (int i = 0; i < nativeTargetCount; i++)
                    {
                        if (ReferenceEquals(nativeTargetAt(i), target))
                            return true;
                    }
                }
                return false;
            }

            if (preLaunchTarget != null && !ReferenceEquals(preLaunchTarget, target))
                return false;

            if (nativeTargetCount > 0 && nativeTargetAt != null)
            {
                for (int i = 0; i < nativeTargetCount; i++)
                {
                    var nt = nativeTargetAt(i);
                    if (nt != null && !ReferenceEquals(nt, target))
                        return false;
                }
            }

            if (_leaseCount > 0)
                return ReferenceEquals(ActiveTarget, target);

            return true;
        }

        internal bool CanWriteDirector(object consumer, long tick, bool sensorUsable)
        {
            if (!sensorUsable)
                return false;
            int idx = FindLeaseIndex(consumer);
            if (idx < 0)
                return false;
            if (IsSingleTargetManaged && !ReferenceEquals(_leases[idx].Target, ActiveTarget))
                return false;

            if (_lastWriterTick == tick && _tickWriter != null)
                return ReferenceEquals(_tickWriter, consumer);

            object? primary = AuthorizedWriter;
            if (!ReferenceEquals(primary, consumer))
                return false;

            _lastWriterTick = tick;
            _tickWriter = consumer;
            return true;
        }

        internal void ReconcileNative(
            bool sensorUsable,
            bool hasLiveWeapons,
            object? preLaunchTarget,
            int nativeTargetCount,
            Func<int, object?>? nativeTargetAt)
        {
            if (!sensorUsable)
            {
                Clear();
                return;
            }

            if (!IsSingleTargetManaged)
                return;

            // Never displace a missile, pre-launch target, or conflicting native target entry.
            object? nativeLockTarget = null;
            bool hasNativeConflict = false;

            if (preLaunchTarget != null)
                nativeLockTarget = preLaunchTarget;

            if (nativeTargetCount > 0 && nativeTargetAt != null)
            {
                for (int i = 0; i < nativeTargetCount; i++)
                {
                    var nt = nativeTargetAt(i);
                    if (nt == null)
                        continue;
                    if (nativeLockTarget == null)
                        nativeLockTarget = nt;
                    else if (!ReferenceEquals(nativeLockTarget, nt))
                        hasNativeConflict = true;
                }
            }

            if (hasNativeConflict || hasLiveWeapons)
            {
                // Drop only gun/CIWS leases that conflict with live native missile/multi-target state.
                for (int i = _leaseCount - 1; i >= 0; i--)
                {
                    bool matchesNative = false;
                    if (nativeTargetCount > 0 && nativeTargetAt != null)
                    {
                        for (int j = 0; j < nativeTargetCount; j++)
                        {
                            if (ReferenceEquals(nativeTargetAt(j), _leases[i].Target))
                            {
                                matchesNative = true;
                                break;
                            }
                        }
                    }
                    if (!matchesNative && !ReferenceEquals(_leases[i].Target, preLaunchTarget))
                        RemoveLeaseAt(i);
                }
                _pendingCount = 0;
                return;
            }

            if (nativeLockTarget != null)
            {
                for (int i = _leaseCount - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(_leases[i].Target, nativeLockTarget))
                        RemoveLeaseAt(i);
                }
                if (_pendingCount > 0)
                {
                    for (int i = _pendingCount - 1; i >= 0; i--)
                    {
                        if (!ReferenceEquals(_pending[i].Target, nativeLockTarget))
                            RemovePendingAt(i);
                    }
                }
            }
        }

        internal bool Request(
            object consumer,
            DirectorConsumerKey key,
            object? target,
            bool isConventionalGun,
            bool sensorUsable,
            bool hasLiveWeapons,
            object? preLaunchTarget,
            int nativeTargetCount,
            Func<int, object?>? nativeTargetAt,
            bool hasUnvisitedOperationalSibling)
        {
            if (!sensorUsable || target == null)
                return false;

            int existing = FindLeaseIndex(consumer);
            if (existing >= 0)
            {
                if (ReferenceEquals(_leases[existing].Target, target))
                {
                    _leases[existing].Key = key;
                    return true;
                }
                // Switching targets requires releasing the old claim first if single-target managed.
                if (IsSingleTargetManaged)
                {
                    bool otherOnOld = false;
                    for (int i = 0; i < _leaseCount; i++)
                    {
                        if (i != existing && ReferenceEquals(_leases[i].Target, _leases[existing].Target))
                        {
                            otherOnOld = true;
                            break;
                        }
                    }
                    if (otherOnOld)
                        return false;
                    RemoveLeaseAt(existing);
                }
                else
                {
                    _leases[existing].Target = target;
                    _leases[existing].Key = key;
                    _leases[existing].Generation = _nextGeneration++;
                    return true;
                }
            }

            if (!IsSingleTargetManaged)
            {
                AddLease(consumer, key, target, isConventionalGun);
                return true;
            }

            // Never displace a missile or pre-launch target.
            if (hasLiveWeapons)
            {
                bool matchesNativeTarget = false;
                if (nativeTargetCount > 0 && nativeTargetAt != null)
                {
                    for (int i = 0; i < nativeTargetCount; i++)
                    {
                        if (ReferenceEquals(nativeTargetAt(i), target))
                        {
                            matchesNativeTarget = true;
                            break;
                        }
                    }
                }
                if (!matchesNativeTarget)
                    return false;
            }

            if (preLaunchTarget != null && !ReferenceEquals(preLaunchTarget, target))
                return false;

            bool matchesExistingNative = false;
            if (nativeTargetCount > 0 && nativeTargetAt != null)
            {
                for (int i = 0; i < nativeTargetCount; i++)
                {
                    var nt = nativeTargetAt(i);
                    if (nt == null)
                        continue;
                    if (ReferenceEquals(nt, target))
                        matchesExistingNative = true;
                    else
                        return false;
                }
            }

            // Incumbent lease already owns ActiveTarget: same-target sharing joins immediately.
            if (_leaseCount > 0)
            {
                if (ReferenceEquals(ActiveTarget, target))
                {
                    AddLease(consumer, key, target, isConventionalGun);
                    return true;
                }
                return false;
            }

            // Existing native target match always wins immediately without waiting.
            if (matchesExistingNative || ReferenceEquals(preLaunchTarget, target))
            {
                AddLease(consumer, key, target, isConventionalGun);
                return true;
            }

            // Idle director: if another operational sibling hasn't been visited this tick OR
            // another sibling already submitted a pending intent this tick, defer arbitration
            // until end-of-tick so reversed update order picks the exact same winner.
            if (hasUnvisitedOperationalSibling || _pendingCount > 0)
            {
                SubmitIntent(consumer, key, target, isConventionalGun);
                return false;
            }

            AddLease(consumer, key, target, isConventionalGun);
            return true;
        }

        internal void SubmitIntent(object consumer, DirectorConsumerKey key, object target, bool isConventionalGun)
        {
            for (int i = 0; i < _pendingCount; i++)
            {
                if (ReferenceEquals(_pending[i].Consumer, consumer))
                {
                    _pending[i].Key = key;
                    _pending[i].Target = target;
                    _pending[i].IsConventionalGun = isConventionalGun;
                    return;
                }
            }
            if (_pendingCount == _pending.Length)
                Array.Resize(ref _pending, _pending.Length * 2);
            _pending[_pendingCount++] = new PendingIntent
            {
                Consumer = consumer,
                Key = key,
                Target = target,
                IsConventionalGun = isConventionalGun
            };
        }

        internal bool ResolvePending(
            bool sensorUsable,
            bool hasLiveWeapons,
            object? preLaunchTarget,
            int nativeTargetCount,
            Func<int, object?>? nativeTargetAt,
            out object? winningTarget)
        {
            winningTarget = null;
            if (_pendingCount == 0)
                return false;

            if (!sensorUsable || !IsSingleTargetManaged)
            {
                _pendingCount = 0;
                return false;
            }

            if (_leaseCount > 0)
            {
                object currentTarget = ActiveTarget!;
                bool anyJoined = false;
                for (int i = 0; i < _pendingCount; i++)
                {
                    if (ReferenceEquals(_pending[i].Target, currentTarget))
                    {
                        AddLease(_pending[i].Consumer, _pending[i].Key, currentTarget, _pending[i].IsConventionalGun);
                        anyJoined = true;
                    }
                }
                _pendingCount = 0;
                winningTarget = anyJoined ? currentTarget : null;
                return anyJoined;
            }

            // Pick canonical winner:
            // 1. Existing native target match (if any)
            // 2. Lowest canonical DirectorConsumerKey (numeric section order, then ordinal name)
            int winnerIdx = -1;
            bool winnerMatchesNative = false;

            for (int i = 0; i < _pendingCount; i++)
            {
                object candidateTarget = _pending[i].Target;
                bool blockedByNative = false;
                bool matchesNative = ReferenceEquals(preLaunchTarget, candidateTarget);

                if (preLaunchTarget != null && !ReferenceEquals(preLaunchTarget, candidateTarget))
                    blockedByNative = true;

                if (!blockedByNative && nativeTargetCount > 0 && nativeTargetAt != null)
                {
                    for (int j = 0; j < nativeTargetCount; j++)
                    {
                        var nt = nativeTargetAt(j);
                        if (nt == null)
                            continue;
                        if (ReferenceEquals(nt, candidateTarget))
                            matchesNative = true;
                        else
                        {
                            blockedByNative = true;
                            break;
                        }
                    }
                }

                if (!blockedByNative && hasLiveWeapons && !matchesNative)
                    blockedByNative = true;

                if (blockedByNative)
                    continue;

                if (winnerIdx < 0 ||
                    (matchesNative && !winnerMatchesNative) ||
                    (matchesNative == winnerMatchesNative && _pending[i].Key.CompareTo(_pending[winnerIdx].Key) < 0))
                {
                    winnerIdx = i;
                    winnerMatchesNative = matchesNative;
                }
            }

            if (winnerIdx < 0)
            {
                _pendingCount = 0;
                return false;
            }

            winningTarget = _pending[winnerIdx].Target;
            for (int i = 0; i < _pendingCount; i++)
            {
                if (ReferenceEquals(_pending[i].Target, winningTarget))
                    AddLease(_pending[i].Consumer, _pending[i].Key, winningTarget, _pending[i].IsConventionalGun);
            }
            _pendingCount = 0;
            return true;
        }

        internal ReleaseOutcome Release(
            object consumer,
            int expectedGeneration,
            bool hasLiveWeapons,
            object? preLaunchTarget,
            int nativeTargetCount,
            Func<int, object?>? nativeTargetAt,
            Func<object, bool>? targetUsedByNativeWeapon)
        {
            var outcome = new ReleaseOutcome();
            int idx = FindLeaseIndex(consumer);
            if (idx < 0)
                return outcome;

            if (expectedGeneration > 0 && _leases[idx].Generation != expectedGeneration)
                return outcome;

            LeaseSlot departing = _leases[idx];
            outcome.WasLeased = true;
            RemoveLeaseAt(idx);

            if (ReferenceEquals(_tickWriter, consumer))
                _tickWriter = null;

            bool targetInUseByMissile = targetUsedByNativeWeapon != null && targetUsedByNativeWeapon(departing.Target);
            bool targetInUseByPreLaunch = preLaunchTarget != null && ReferenceEquals(preLaunchTarget, departing.Target);

            int firstSameTargetSurvivor = -1;
            int firstSameTargetGunSurvivor = -1;
            for (int i = 0; i < _leaseCount; i++)
            {
                if (ReferenceEquals(_leases[i].Target, departing.Target))
                {
                    if (firstSameTargetSurvivor < 0)
                        firstSameTargetSurvivor = i;
                    if (firstSameTargetGunSurvivor < 0 && _leases[i].IsConventionalGun)
                        firstSameTargetGunSurvivor = i;
                }
            }

            if (firstSameTargetSurvivor >= 0)
            {
                if (departing.InsertedNativeTarget)
                {
                    if (firstSameTargetGunSurvivor >= 0)
                    {
                        _leases[firstSameTargetGunSurvivor].InsertedNativeTarget = true;
                    }
                    else if (!targetInUseByMissile && !targetInUseByPreLaunch)
                    {
                        // Only CIWS remains on this target; drop the stale gun entry from _associatedTargets
                        // so Radar/EW do not keep broadcasting a departed gun's target track.
                        outcome.RemoveNativeTarget = true;
                        outcome.NativeTargetToRemove = departing.Target;
                    }
                }
                outcome.HasSurvivingUsers = true;
                outcome.SurvivingTarget = departing.Target;
                outcome.SafeToClearGuiding = false;
                return outcome;
            }

            if (departing.InsertedNativeTarget && !targetInUseByMissile && !targetInUseByPreLaunch)
            {
                outcome.RemoveNativeTarget = true;
                outcome.NativeTargetToRemove = departing.Target;
            }

            if (_leaseCount > 0)
            {
                outcome.HasSurvivingUsers = true;
                outcome.SurvivingTarget = _leases[0].Target;
                outcome.ResetSolutionOnSwitch = !ReferenceEquals(_leases[0].Target, departing.Target);
                outcome.SafeToClearGuiding = false;
                return outcome;
            }

            bool hasOtherNativeTargets = false;
            if (nativeTargetCount > 0 && nativeTargetAt != null)
            {
                for (int i = 0; i < nativeTargetCount; i++)
                {
                    var nt = nativeTargetAt(i);
                    if (nt == null)
                        continue;
                    if (outcome.RemoveNativeTarget && ReferenceEquals(nt, outcome.NativeTargetToRemove))
                        continue;
                    hasOtherNativeTargets = true;
                    break;
                }
            }

            outcome.SafeToClearGuiding = !hasLiveWeapons && preLaunchTarget == null && !hasOtherNativeTargets;
            return outcome;
        }

        internal void Clear()
        {
            for (int i = 0; i < _leaseCount; i++)
                _leases[i] = default;
            _leaseCount = 0;
            for (int i = 0; i < _pendingCount; i++)
                _pending[i] = default;
            _pendingCount = 0;
            _lastWriterTick = -1;
            _tickWriter = null;
        }

        private int FindLeaseIndex(object consumer)
        {
            for (int i = 0; i < _leaseCount; i++)
            {
                if (ReferenceEquals(_leases[i].Consumer, consumer))
                    return i;
            }
            return -1;
        }

        private void AddLease(object consumer, DirectorConsumerKey key, object target, bool isConventionalGun)
        {
            if (_leaseCount == _leases.Length)
                Array.Resize(ref _leases, _leases.Length * 2);
            _leases[_leaseCount++] = new LeaseSlot
            {
                Consumer = consumer,
                Key = key,
                Target = target,
                Generation = _nextGeneration++,
                InsertedNativeTarget = false,
                IsConventionalGun = isConventionalGun
            };
        }

        private void RemoveLeaseAt(int index)
        {
            int last = --_leaseCount;
            if (index < last)
                _leases[index] = _leases[last];
            _leases[last] = default;
        }

        private void RemovePendingAt(int index)
        {
            int last = --_pendingCount;
            if (index < last)
                _pending[index] = _pending[last];
            _pending[last] = default;
        }
    }
}
